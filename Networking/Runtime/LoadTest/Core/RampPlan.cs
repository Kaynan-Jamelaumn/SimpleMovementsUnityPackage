#if SM_LOADTEST
using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Capacity;

namespace GameNet.LoadTest
{
    public enum PlanRole
    {
        /// <summary>A step of the stepped ramp (N/4, N/2, N, 2N), run once, in ascending order, until an objective breaks.</summary>
        Ascend = 0,
        /// <summary>A repeat at the claimed load: the first one after a break is the RECOVERY run; the others are the repeats the validator needs.</summary>
        Confirm = 1,
    }

    public sealed class PlannedRun
    {
        public int Load { get; }
        public PlanRole Role { get; }
        /// <summary>1-based number of this run in the session.</summary>
        public int Number { get; }

        public PlannedRun(int load, PlanRole role, int number)
        {
            Load = load;
            Role = role;
            Number = number;
        }
    }

    /// <summary>What a finished run tells the plan. A run is BROKEN when at least one objective failed; it is PROVEN when none failed and at least one passed. A run that is invalid or failed does not count for anything.</summary>
    public struct RunVerdict
    {
        public bool Broke;
        public bool Proven;
        public bool Invalid;

        public static RunVerdict Of(bool broke, bool anyPass, bool invalid) => new RunVerdict { Broke = broke, Proven = !broke && anyPass && !invalid, Invalid = invalid };
    }

    public enum RampOutcome
    {
        /// <summary>Still running.</summary>
        InProgress = 0,
        /// <summary>The smallest step already broke an objective (or was invalid): no load is shown to hold, so nothing is claimed.</summary>
        NothingHolds = 1,
        /// <summary>The ramp reached its top (or the generator could not go higher) without a break: the claim is a LOWER BOUND ("holds at least this much").</summary>
        LowerBound = 2,
        /// <summary>An objective broke above the claimed load and held again at it (the recovery run passed): the knee lies between the claim and the break. Marked KNOWN.</summary>
        Known = 3,
        /// <summary>A repeat at the claimed load did not hold (an objective broke, the run was invalid or proved nothing), whether or not something broke above it: the claimed load is not repeatable. Its claim stays a lower bound and the report will be refused by the validator.</summary>
        NotRecovered = 4,
    }

    /// <summary>
    /// The stepped ramp and the rule for marking a claim KNOWN. Pure and deterministic: the runner asks <see cref="TryNext"/> for the next run and tells the result with <see cref="Record"/>.
    /// <list type="number">
    /// <item><b>Ascend</b>: one run at each step of {ceil(N/4), ceil(N/2), N, 2N} (distinct, capped at <see cref="LoadTestOptions.MaxBots"/>), smallest first, STOPPING at the first step whose objectives break (or whose run is invalid: a starved generator is a limit of the kit, not of the server).</item>
    /// <item>The CLAIM is the largest step that held before the stop. With no break the claim is a lower bound: more may hold, the kit did not look.</item>
    /// <item><b>Confirm</b>: repeats at the claimed load until the session has <c>headlineRuns</c> runs at exactly that load (the validator needs 3). If something broke above it, the FIRST confirm run is the recovery check, and there is always at least one.</item>
    /// <item><b>Known</b> only when an objective broke above the claim and the recovery run held. That is stricter than the validator, which only wants a breach above the claim.</item>
    /// </list>
    /// The numbers in this class are POLICY (the shape of the ramp), not measurements.
    /// </summary>
    public sealed class RampPlan
    {
        private readonly int[] steps;
        private readonly int headlineRuns;
        private int ascendIndex;
        private int number;
        private bool ascendDone;
        private int firstBreakLoad = -1;
        private int claim;
        private int confirmsTotal;
        private int confirmsDone;
        private bool recoveryChecked;
        private bool recovered;
        private bool failedConfirm;
        private bool confirmBroke;
        private bool outcomeFixed;
        private readonly List<int> passedSteps = new List<int>();

        public IReadOnlyList<int> Steps => steps;
        public RampOutcome Outcome { get; private set; } = RampOutcome.InProgress;
        /// <summary>The load the report claims (0 while there is none).</summary>
        public int ClaimLoad { get; private set; }
        public BoundKind Bound => Outcome == RampOutcome.Known ? BoundKind.Known : BoundKind.Lower;
        /// <summary>The first load at which an objective broke (-1 when none did).</summary>
        public int BreakLoad => firstBreakLoad;
        public string Explanation { get; private set; } = "";
        public int RunsPlannedAtMost => steps.Length + headlineRuns;

        public RampPlan(int bots, int headlineRuns)
        {
            bots = Math.Max(1, Math.Min(LoadTestOptions.MaxBots, bots));
            this.headlineRuns = Math.Max(1, Math.Min(LoadTestOptions.MaxRuns, headlineRuns));
            steps = BuildSteps(bots);
        }

        public static int[] BuildSteps(int n)
        {
            n = Math.Max(1, Math.Min(LoadTestOptions.MaxBots, n));
            var list = new List<int>();
            void Add(int v)
            {
                v = Math.Max(1, Math.Min(LoadTestOptions.MaxBots, v));
                if (!list.Contains(v))
                    list.Add(v);
            }
            Add((n + 3) / 4);
            Add((n + 1) / 2);
            Add(n);
            Add(n * 2);
            list.Sort();
            return list.ToArray();
        }

        /// <summary>The next run to make, or false when the session is over.</summary>
        public bool TryNext(out PlannedRun run)
        {
            run = null;
            if (Outcome != RampOutcome.InProgress)
                return false;
            if (!ascendDone)
            {
                run = new PlannedRun(steps[ascendIndex], PlanRole.Ascend, ++number);
                return true;
            }
            if (confirmsDone >= confirmsTotal || failedConfirm)
            {
                Finish();
                return false;
            }
            run = new PlannedRun(claim, PlanRole.Confirm, ++number);
            return true;
        }

        /// <summary>Tells the plan how the run that <see cref="TryNext"/> returned ended.</summary>
        public void Record(PlannedRun run, RunVerdict verdict)
        {
            if (run == null || Outcome != RampOutcome.InProgress)
                return;
            if (run.Role == PlanRole.Ascend)
            {
                if (verdict.Invalid)
                {
                    ascendDone = true; // the generator (or the machine) gave out: not a break of the server
                    EndAscend("the run at " + Load(run.Load) + " was invalid, so the ramp stopped there (a limit of the kit or of the machine, not shown to be a limit of the server)");
                    return;
                }
                if (verdict.Broke)
                {
                    firstBreakLoad = run.Load;
                    ascendDone = true;
                    EndAscend("an objective broke at " + Load(run.Load));
                    return;
                }
                if (verdict.Proven)
                {
                    passedSteps.Add(run.Load);
                    if (run.Load == steps[steps.Length - 1] || ascendIndex + 1 >= steps.Length)
                    {
                        ascendDone = true;
                        EndAscend("the ramp reached its top (" + Load(run.Load) + ") without an objective breaking");
                        return;
                    }
                    ascendIndex++;
                    return;
                }
                // not broken, not proven: nothing measured the objectives (all no-data). Nothing is shown to hold.
                ascendDone = true;
                EndAscend("the run at " + Load(run.Load) + " had no objective with data, so it proves nothing");
                return;
            }

            // a confirm run at the claimed load
            confirmsDone++;
            bool first = !recoveryChecked;
            recoveryChecked = true;
            if (verdict.Invalid || verdict.Broke || !verdict.Proven)
            {
                failedConfirm = true;
                if (verdict.Broke && !verdict.Invalid)
                    confirmBroke = true;
                if (first && firstBreakLoad >= 0)
                    recovered = false;
                Explanation += " The repeat at " + Load(run.Load) + " " + (verdict.Invalid ? "was invalid" : verdict.Broke ? "broke an objective" : "proved nothing") + ": the claimed load is not repeatable.";
                return;
            }
            if (first && firstBreakLoad >= 0)
                recovered = true;
        }

        private void EndAscend(string why)
        {
            Explanation = why + ".";
            if (passedSteps.Count == 0)
            {
                Outcome = RampOutcome.NothingHolds;
                ClaimLoad = 0;
                Explanation += " No load is shown to hold, so nothing is claimed.";
                outcomeFixed = true;
                return;
            }
            claim = passedSteps[passedSteps.Count - 1];
            ClaimLoad = claim;
            // the ascend run at this load is the first headline run; the repeats bring the session to <headlineRuns> runs at exactly this load, and after a break there is always at least one (the recovery run). Fixed here, once.
            confirmsTotal = Math.Max(headlineRuns - 1, firstBreakLoad >= 0 ? 1 : 0);
        }

        private void Finish()
        {
            if (outcomeFixed)
                return;
            outcomeFixed = true;
            if (confirmBroke)
            {
                // a repeat at the claimed load BROKE an objective: whatever happened above it, the claimed load is not repeatable. That is not "more may hold".
                Outcome = RampOutcome.NotRecovered;
                Explanation += firstBreakLoad >= 0
                    ? " It did not hold again at " + Load(claim) + ", so the claim is only a lower bound and is not repeatable."
                    : " The claimed load of " + Load(claim) + " is not repeatable: the report will be refused and nothing more is claimed.";
            }
            else if (firstBreakLoad >= 0)
            {
                if (recovered && !failedConfirm)
                {
                    Outcome = RampOutcome.Known;
                    Explanation += " The objective broke at " + Load(firstBreakLoad) + " and held again at " + Load(claim) + ": the knee lies between them.";
                }
                else
                {
                    Outcome = RampOutcome.NotRecovered;
                    Explanation += " It did not hold again at " + Load(claim) + ", so the claim is only a lower bound and is not repeatable.";
                }
            }
            else
            {
                Outcome = RampOutcome.LowerBound;
                Explanation += failedConfirm
                    ? " This is a LOWER BOUND (the kit did not find the knee), but a repeat did not complete cleanly, so the claimed load is not shown to be repeatable and the report will be refused."
                    : " This is a LOWER BOUND: more may hold, the kit did not find the knee.";
            }
        }

        private static string Load(int n) => n.ToString(CultureInfo.InvariantCulture);
    }
}
#endif
