#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The MODEL-BASED explorer of the redirect saga: for many seeds, random interleavings of {settle answer, commit answer (ok / each refusal / unknown), abort answer, close answer, client gone (event, or only a vanished connection), resolution
    /// (right id, wrong id, empty, each kind, duplicates, late), time}. After EVERY action the invariants of <see cref="SagaRig.Violations"/> are checked; at the end every pending answer is completed and time runs until the saga must have reached its one terminal state.
    /// The seed is printed on failure. Set SM_GLUE_SEEDS to run more (default: modest, the machine is shared).
    /// </summary>
    public class ClusterGlueSagaExplorerTests
    {
        private static int SeedCount()
        {
            string s = Environment.GetEnvironmentVariable("SM_GLUE_SEEDS");
            return int.TryParse(s, out int n) && n > 0 ? n : 600;
        }

        /// <summary>Runs one seed; returns the first violation (with the action trace) or null.</summary>
        internal static string Explore(int seed, GlueMutations mutations, out SagaRig rigOut)
        {
            var rnd = new Random(seed);
            var rig = new SagaRig(manual: true, mutations: mutations);
            rigOut = rig;
            string tid = Ids.New();
            var actions = new List<string>();
            RemoteTravelRequest req = rnd.Next(4) == 0 ? SagaRig.ToCity() : SagaRig.ToDungeon("run:" + rnd.Next(1000).ToString());
            if (!rig.Begin(req))
                return "Begin was refused: " + rig.LastRefusal;
            actions.Add("begin");
            int steps = rnd.Next(4, 70);
            for (int i = 0; i < steps; i++)
            {
                int roll = rnd.Next(100);
                string what;
                if (roll < 40 && rig.Sessions.Pending.Count > 0)
                    what = CompleteRandom(rnd, rig, tid);
                else if (roll < 52)
                {
                    bool withEvent = rnd.Next(10) < 7;
                    rig.Host.Connected.Remove(SagaRig.Conn);
                    if (withEvent)
                        rig.Saga.OnClientGone();
                    what = withEvent ? "gone(event)" : "gone(silent)";
                }
                else if (roll < 66)
                {
                    int idRoll = rnd.Next(10);
                    string id = idRoll < 7 ? tid : idRoll < 9 ? Ids.New() : "";
                    if (rig.Saga.State == SagaState.Committing && id != tid && id.Length > 0)
                        id = tid; // (a foreign id during the commit is ambiguous with an unknown outcome: the scripted tests cover it)
                    TransferResolution kind = rnd.Next(3) == 0 ? TransferResolution.Accepted : rnd.Next(2) == 0 ? TransferResolution.Aborted : TransferResolution.Expired;
                    rig.Deliver(id, kind, tid);
                    what = "resolve(" + kind + (id == tid ? ",right" : id.Length == 0 ? ",empty" : ",wrong") + ")";
                }
                else
                {
                    long dt = rnd.Next(6) == 0 ? rnd.Next(10_000, 60_000) : rnd.Next(0, 4_000);
                    rig.Clock.Advance(dt);
                    rig.Saga.Tick();
                    what = "tick(+" + dt + ")";
                }
                actions.Add(what);
                List<string> v = rig.Violations();
                if (v.Count > 0)
                    return string.Join("; ", v) + " | seed " + seed + " | actions: " + string.Join(" ", actions) + " | trace: " + string.Join(" ", rig.Trace);
            }
            // drain: everything pending is answered Ok, time runs: the saga must reach its terminal state
            for (int round = 0; round < 400 && !(rig.Saga.IsTerminal && rig.Sessions.Pending.Count == 0); round++)
            {
                foreach (SessionOp op in rig.Sessions.Pending.ToList())
                    CompleteOk(rig, op, tid);
                rig.Clock.Advance(15_000);
                rig.Saga.Tick();
                actions.Add("drain");
                List<string> v = rig.Violations();
                if (v.Count > 0)
                    return string.Join("; ", v) + " | seed " + seed + " | actions: " + string.Join(" ", actions) + " | trace: " + string.Join(" ", rig.Trace);
            }
            if (!rig.Saga.IsTerminal)
                return "the saga never reached a terminal state (" + rig.Saga.State + ") | seed " + seed + " | actions: " + string.Join(" ", actions) + " | trace: " + string.Join(" ", rig.Trace);
            return null;
        }

        private static string CompleteRandom(Random rnd, SagaRig rig, string tid)
        {
            SessionOp op = rig.Sessions.Pending[rnd.Next(rig.Sessions.Pending.Count)];
            switch (op.Kind)
            {
                case "settle":
                    bool ok = rnd.Next(10) < 8;
                    rig.Sessions.CompleteSettle(op, ok);
                    return "settle=" + ok;
                case "begin":
                    int b = rnd.Next(100);
                    BeginTransferResult r;
                    if (b < 55)
                        r = BeginTransferResult.Ok(tid, rnd.Next(1000, 30_000));
                    else if (b < 80)
                    {
                        var statuses = Enum.GetValues(typeof(DbStatus)).Cast<DbStatus>().Where(s => s != DbStatus.Ok).ToArray();
                        r = BeginTransferResult.Fail(statuses[rnd.Next(statuses.Length)]);
                    }
                    else
                        r = BeginTransferResult.Fail(DbStatus.Unavailable, "", unknown: true);
                    rig.Sessions.CompleteBegin(op, r);
                    return "begin=" + (r.IsOk ? "ok" : r.OutcomeUnknown ? "unknown" : r.Status.ToString());
                case "abort":
                    int a = rnd.Next(100);
                    DbStatus st = a < 50 ? DbStatus.Ok : a < 70 ? DbStatus.Unavailable : a < 80 ? DbStatus.Throttled : a < 85 ? DbStatus.Invalid : a < 95 ? DbStatus.Fenced : DbStatus.NotFound;
                    rig.Sessions.CompleteAbort(op, new TransferOutcome { Status = st });
                    return "abort=" + st;
                default:
                    int c = rnd.Next(100);
                    var so = c < 70 ? new SaveOutcome { Status = DbStatus.Ok } : c < 80 ? new SaveOutcome { Status = DbStatus.Ok, Queued = true } : new SaveOutcome { Status = DbStatus.Unavailable };
                    rig.Sessions.CompleteClose(op, so);
                    return op.Kind + "=" + so.Status;
            }
        }

        private static void CompleteOk(SagaRig rig, SessionOp op, string tid)
        {
            switch (op.Kind)
            {
                case "settle": rig.Sessions.CompleteSettle(op, true); break;
                case "begin": rig.Sessions.CompleteBegin(op, BeginTransferResult.Ok(tid, 10_000)); break;
                case "abort": rig.Sessions.CompleteAbort(op, new TransferOutcome { Status = DbStatus.Ok }); break;
                default: rig.Sessions.CompleteClose(op, new SaveOutcome { Status = DbStatus.Ok }); break;
            }
        }

        [Test]
        public void Explorer_ManySeeds_NoInvariantIsEverViolated()
        {
            int n = SeedCount();
            var terminals = new Dictionary<SagaState, int>();
            for (int seed = 1; seed <= n; seed++)
            {
                string bad = Explore(seed, GlueMutations.None, out SagaRig rig);
                if (bad != null)
                    Assert.Fail("seed " + seed + ": " + bad);
                terminals.TryGetValue(rig.Saga.State, out int c);
                terminals[rig.Saga.State] = c + 1;
            }
            TestContext.WriteLine("explorer: " + n + " seeds; terminal states reached: " + string.Join(", ", terminals.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));
            // the exploration is worthless if it only ever fails early: every terminal state must have been reached by some seed
            foreach (SagaState s in new[] { SagaState.Accepted, SagaState.Aborted, SagaState.Expired, SagaState.Failed })
                Assert.Greater(terminals.TryGetValue(s, out int k) ? k : 0, 0, "no seed reached " + s);
        }

        [Test]
        public void Explorer_IsDeterministic_ForASeed()
        {
            string a = Explore(1234, GlueMutations.None, out SagaRig r1) ?? "ok";
            string b = Explore(1234, GlueMutations.None, out SagaRig r2) ?? "ok";
            Assert.AreEqual(a, b);
            CollectionAssert.AreEqual(r1.Trace, r2.Trace);
            Assert.AreEqual(r1.Saga.State, r2.Saga.State);
        }

        [Test]
        public void Explorer_Hostile_ARealSessionStyleFake_ThatCompletesReentrantly_StaysConsistent()
        {
            // synchronous completion from inside the call (Auto mode) with random failures: the machine must be re-entrancy safe
            for (int seed = 1; seed <= 300; seed++)
            {
                var rnd = new Random(seed);
                var rig = new SagaRig(manual: false);
                string tid = Ids.New();
                rig.Sessions.SettleOk = () => rnd.Next(5) != 0;
                rig.Sessions.BeginResult = op => rnd.Next(4) == 0 ? BeginTransferResult.Fail((DbStatus)rnd.Next(1, 16), "x", unknown: rnd.Next(5) == 0) : BeginTransferResult.Ok(tid, 5_000);
                rig.Sessions.AbortResult = op => new TransferOutcome { Status = rnd.Next(3) == 0 ? DbStatus.Unavailable : DbStatus.Ok };
                rig.Sessions.CloseResult = op => new SaveOutcome { Status = rnd.Next(4) == 0 ? DbStatus.Unavailable : DbStatus.Ok };
                rig.Begin();
                for (int i = 0; i < 40 && !rig.Saga.IsTerminal; i++)
                {
                    switch (rnd.Next(4))
                    {
                        case 0: rig.GoneEvent(); break;
                        case 1:
                            string rid = rnd.Next(2) == 0 || rig.Saga.State == SagaState.Committing ? tid : Ids.New();
                            rig.Deliver(rid, (TransferResolution)(1 + rnd.Next(3)), tid);
                            break;
                        default: rig.Clock.Advance(rnd.Next(0, 9_000)); rig.Saga.Tick(); break;
                    }
                    List<string> v = rig.Violations();
                    Assert.IsEmpty(v, "seed " + seed + ": " + string.Join("; ", v) + " | " + string.Join(" ", rig.Trace));
                }
                for (int i = 0; i < 200 && !rig.Saga.IsTerminal; i++)
                {
                    rig.Clock.Advance(10_000);
                    rig.Saga.Tick();
                }
                Assert.IsTrue(rig.Saga.IsTerminal, "seed " + seed + " " + rig.Saga.State);
                rig.AssertClean();
            }
        }
    }

    /// <summary>
    /// MUTATION CHECKS of the saga: each test switches ONE known defect on (the internal test seam <see cref="GlueMutations"/>) and shows that the checks notice it: a deterministic scenario AND the explorer. The mutant tests also prove the clean saga passes the very same scenario.
    /// </summary>
    public class ClusterGlueSagaMutantTests
    {
        private static string FirstViolation(GlueMutations m, int seeds = 800)
        {
            for (int seed = 1; seed <= seeds; seed++)
            {
                string bad = ClusterGlueSagaExplorerTests.Explore(seed, m, out SagaRig _);
                if (bad != null)
                    return bad;
            }
            return null;
        }

        private static void CaughtBoth(GlueMutations m, Action<SagaRig> scenario, string expectedFragment)
        {
            var clean = new SagaRig(mutations: GlueMutations.None);
            scenario(clean);
            Assert.IsEmpty(clean.Violations(), "the clean saga must pass the scenario");
            var mutant = new SagaRig(mutations: m);
            scenario(mutant);
            List<string> v = mutant.Violations();
            Assert.IsNotEmpty(v, "the scenario did not notice " + m);
            StringAssert.Contains(expectedFragment, string.Join(";", v));
            string found = FirstViolation(m);
            Assert.IsNotNull(found, "the explorer did not notice " + m + " in 800 seeds");
        }

        [Test]
        public void Mutant_CloseAbortsParkedRedirect_IsCaught()
        {
            CaughtBoth(GlueMutations.SagaCloseAbortsParked, rig =>
            {
                rig.Sessions.BeginResult = op => BeginTransferResult.Ok(Ids.New(), 20_000);
                rig.Begin();
                rig.GoneEvent(); // the player leaves: the hand-off must be PARKED, not taken back
            }, "aborted before resolution or deadline");
        }

        [Test]
        public void Mutant_InertEnteredAfterBeginReturns_IsCaught()
        {
            CaughtBoth(GlueMutations.SagaInertAfterBegin, rig => rig.Begin(), "before the character was inert");
        }

        [Test]
        public void Mutant_DetachAndAbortBoth_IsCaught()
        {
            CaughtBoth(GlueMutations.SagaDetachAndAbort, rig =>
            {
                string tid = Ids.New();
                rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid, 20_000);
                rig.Begin();
                rig.Resolve(tid, TransferResolution.Accepted);
            }, "both Detach and AbortTransfer");
        }

        [Test]
        public void Mutant_SecondSaveOnDespawn_IsCaught()
        {
            CaughtBoth(GlueMutations.SagaSecondSaveOnDespawn, rig =>
            {
                rig.Begin();
                rig.GoneEvent(); // the departure path writes a second final capture
            }, "final capture was written after the hand-off began");
        }

        [Test]
        public void Mutant_DeadlineIgnored_IsCaught()
        {
            Action<SagaRig> scenario = rig =>
            {
                rig.Begin();
                rig.GoneEvent();
                rig.Clock.Advance(rig.Options.TicketTtlMs + rig.Options.ParkGraceMs + 1);
                rig.Saga.Tick();
            };
            var clean = new SagaRig();
            scenario(clean);
            Assert.AreEqual(SagaState.Expired, clean.Saga.State, "the clean saga gives the hand-off up at the deadline");
            var mutant = new SagaRig(mutations: GlueMutations.SagaDeadlineIgnored);
            scenario(mutant);
            Assert.AreEqual(SagaState.Parked, mutant.Saga.State, "the mutant waits forever (a leaked, frozen character)");
            string found = FirstViolation(GlueMutations.SagaDeadlineIgnored);
            Assert.IsNotNull(found, "the explorer's liveness check must notice a saga that never ends");
            StringAssert.Contains("never reached a terminal state", found);
        }
    }
}
#endif
