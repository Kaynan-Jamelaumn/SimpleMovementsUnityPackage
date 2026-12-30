#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GameNet.Capacity;
using NUnit.Framework;
using TestCompat = SimpleMovements.TestSupport.TestCompat;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL verification of the report validator, the capacity file, the doctor and the JSON reader (hostile input). All numbers are TEST numbers; nothing here is a measurement.
    /// Tests named Verify_* that FAIL are findings: the assertion states what the documentation promises.
    /// </summary>
    public class CapacityVerifyReportTests
    {
        private const int Seed = 20260527;
        private const string Cls = CapacityKit.Class;

        private static IReadOnlyList<string> Validate(LoadReport r, ValidationOptions o = null, MachineClassSpec spec = null) =>
            LoadReportValidator.Validate(r, CapacityKit.Build, spec ?? CapacityKit.Dedicated, o);

        private static string Codes(IReadOnlyList<string> reasons) => reasons.Count == 0 ? "(valid)" : string.Join(" | ", reasons);

        private static LoadReport Mut(Action<LoadReport> m)
        {
            LoadReport r = CapacityKit.Report();
            m(r);
            return r;
        }

        // ------------------------------------------------------------------------------------------------ boundaries

        [Test]
        public void Verify_Validator_PolicyBoundariesAreExactlyWhereTheyAreDocumented()
        {
            Assert.AreEqual(0, Validate(CapacityKit.Report()).Count, "baseline");
            TestCompat.Multiple(() =>
            {
                // coefficient of variation of the tick p99 over the headline runs: values m-d, m, m+d have a sample sd of exactly d
                LoadReport ok = Mut(r => { r.Runs[0].Tick = Tick(10 - 1.499); r.Runs[1].Tick = Tick(10); r.Runs[2].Tick = Tick(10 + 1.499); });
                LoadReport bad = Mut(r => { r.Runs[0].Tick = Tick(10 - 1.501); r.Runs[1].Tick = Tick(10); r.Runs[2].Tick = Tick(10 + 1.501); });
                Assert.AreEqual(0, Validate(ok).Count, "cv 14.99 % must pass: " + Codes(Validate(ok)));
                Assert.IsTrue(ReportReasons.Has(Validate(bad), ReportReasons.Cv), "cv 15.01 % must be refused: " + Codes(Validate(bad)));

                // generator share
                Assert.AreEqual(0, Validate(Mut(r => r.GeneratorCpuShare = 0.7)).Count, "0.70 passes");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.GeneratorCpuShare = 0.7000000001)), ReportReasons.GeneratorCpu), "0.7000000001 refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.GeneratorCpuShare = 1.0000001)), ReportReasons.GeneratorCpu));
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.GeneratorCpuShare = double.NaN)), ReportReasons.GeneratorCpu), "NaN refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.GeneratorCpuShare = -0.0000001)), ReportReasons.GeneratorCpu), "negative refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.GeneratorCpuShare = double.PositiveInfinity)), ReportReasons.GeneratorCpu));

                // load average at the start: 8 cores -> at most 4.0
                Assert.AreEqual(0, Validate(Mut(r => r.LoadAverageAtStart = 4.0)).Count, "4.0 on 8 cores passes");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.LoadAverageAtStart = 4.0000001)), ReportReasons.LoadAverage), "4.0000001 refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.LoadAverageAtStart = -1)), ReportReasons.LoadAverage), "not measured refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.LoadAverageAtStart = double.NaN)), ReportReasons.LoadAverage), "NaN refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.LoadAverageAtStart = double.PositiveInfinity)), ReportReasons.LoadAverage), "inf refused");

                // calibration
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.CalibrationMs = 0)), ReportReasons.Calibration), "zero refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.CalibrationMs = -0.0)), ReportReasons.Calibration), "-0 refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.CalibrationMs = double.NaN)), ReportReasons.Calibration), "NaN refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.CalibrationMs = double.PositiveInfinity)), ReportReasons.Calibration), "inf refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.CalibrationMs = -5)), ReportReasons.Calibration) || ReportReasons.Has(Validate(Mut(r => r.CalibrationMs = -5)), ReportReasons.Numbers), "negative refused");

                // number of runs
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Runs.RemoveAt(2))), ReportReasons.HeadlineRuns), "only 2 headline runs refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => { r.Runs.RemoveAt(3); r.Runs.RemoveAt(2); })), ReportReasons.Runs), "only 2 runs refused");
                // 3 runs in total but only 2 at the claimed load
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => { r.Runs.RemoveAt(3); r.Runs[2].Load = 10; })), ReportReasons.HeadlineRuns), "3 runs, 2 at the claimed load: refused");
                // duration
                Assert.AreEqual(0, Validate(Mut(r => r.Runs[1].DurationSeconds = 60)).Count, "60 s passes");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Runs[1].DurationSeconds = 59.999)), ReportReasons.Duration), "59.999 s refused");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Runs[3].DurationSeconds = 5)), ReportReasons.Duration), "even the knee run must last 60 s");
                // flagged runs
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Runs[0].Invalid = true)), ReportReasons.RunFlagged));
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Runs[3].Failures.Add("crash"))), ReportReasons.RunFlagged));
                // headline must be proven: a failing, or no-data-only, headline run
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Runs[0].Verdicts[0].Outcome = LoadVerdictOutcome.Fail)), ReportReasons.Headline));
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Runs[0].Verdicts.Clear())), ReportReasons.Headline), "no verdict at all is not a pass");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => { foreach (LoadSloVerdict v in r.Runs[0].Verdicts) v.Outcome = LoadVerdictOutcome.NoData; })), ReportReasons.Headline), "noData is not a pass");
                // other build, other class, container on a dedicated class, blank things
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.BuildId = "build-test-2")), ReportReasons.BuildId));
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.BuildId = "BUILD-TEST-1")), ReportReasons.BuildId), "build ids are compared exactly");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Environment.MachineClass = "other")), ReportReasons.MachineClass));
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Environment.MachineClass = Cls.ToUpperInvariant())), ReportReasons.MachineClass), "classes are compared exactly");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Environment.ContainerOrVm = true)), ReportReasons.Container));
                Assert.AreEqual(0, Validate(Mut(r => r.Environment.ContainerOrVm = true), null, MachineClassSpec.Shared(Cls)).Count, "a SHARED class may be measured in a VM (documented)");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Environment.UnityVersion = "")), ReportReasons.Environment), "a node claim needs the Unity version");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Environment.ScriptingBackend = " ")), ReportReasons.Environment));
                Assert.IsTrue(ReportReasons.Has(LoadReportValidator.Validate(CapacityKit.Report(), CapacityKit.Build, ""), ReportReasons.MachineClass), "no target class given");
                Assert.IsTrue(ReportReasons.Has(LoadReportValidator.Validate(CapacityKit.Report(), "", CapacityKit.Class), ReportReasons.BuildId), "no expected build given");
                // claims
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Claims.Clear())), ReportReasons.Claims));
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.Claims.Add(new LoadClaim { Unit = CapacityUnit.Players, Scope = CapacityScope.Node, Value = 30, Profile = "mixed" }))), ReportReasons.Claims), "two claims about the same dimension");
                foreach (double bad2 in new[] { 0.0, -0.0, -1.0, double.NaN, double.PositiveInfinity })
                    Assert.IsFalse(Validate(Mut(r => r.Claims[0].Value = bad2)).Count == 0, "claim value " + bad2);
                // known without a knee
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => { r.Claims[0].Bound = BoundKind.Known; r.Runs.RemoveAt(3); r.Runs.Add(CapacityKit.Run("mixed", 10, 5)); })), ReportReasons.Bound), "known needs a breach above the claim");
                Assert.AreEqual(0, Validate(Mut(r => r.Claims[0].Bound = BoundKind.Known)).Count, "known WITH the failing run at 30 is fine");
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => { r.Claims[0].Bound = BoundKind.Lower; }), new ValidationOptions { RequiredBound = BoundKind.Known }), ReportReasons.Bound));
                // calibration drift: only when the caller gives the calibration of the machine that runs the game now
                Assert.IsTrue(ReportReasons.Has(Validate(CapacityKit.Report(), new ValidationOptions { CurrentCalibrationMs = 151 }), ReportReasons.CalibrationDrift));
                Assert.AreEqual(0, Validate(CapacityKit.Report(), new ValidationOptions { CurrentCalibrationMs = 149 }).Count);
                Assert.AreEqual(0, Validate(CapacityKit.Report(), new ValidationOptions { CurrentCalibrationMs = 0 }).Count, "0 = not checked (documented)");
            });
        }

        [Test]
        public void Verify_Validator_HeadlineRunsAreAtExactlyTheClaimedLoad_NotNear()
        {
            // found by a mutation run (headline tolerance 1e-9 -> 1.0 survived the builder's suite): runs at 19.5, 20 and 20.5 are not three runs "at exactly the claimed load of 20"
            LoadReport near = Mut(r => { r.Runs[0].Load = 19.5; r.Runs[2].Load = 20.5; });
            Assert.IsTrue(ReportReasons.Has(Validate(near), ReportReasons.HeadlineRuns), Codes(Validate(near)));
        }

        private static TickStats Tick(double p99) => new TickStats { P50Ms = p99 / 4, P95Ms = p99 / 2, P99Ms = p99, MaxMs = p99 * 2 };

        [Test]
        public void Verify_Validator_ACalibrationBelowTheBenchmarksOwnFloorIsRefused()
        {
            // CalibrationBenchmark.Run() floors every repetition at 1e-6 ms ("always > 0"): a smaller number cannot have come from it,
            // and "ran 6 million iterations in 0.0000001 ms" is not a machine. The validator only refuses 0, NaN, inf and negative.
            foreach (double tiny in new[] { double.Epsilon, 1e-300, 1e-310, 1e-9, 1e-7 })
                Assert.IsTrue(ReportReasons.Has(Validate(Mut(r => r.CalibrationMs = tiny)), ReportReasons.Calibration), "calibration " + tiny.ToString("R", CultureInfo.InvariantCulture) + " ms was accepted: " + Codes(Validate(Mut(r => r.CalibrationMs = tiny))));
        }

        [Test]
        public void Verify_Validator_ANodeClaimFromAHubOnlyToolIsRefused()
        {
            // The validator doc: "A number measured in a container or a hub-only (.NET) tool is a measurement of THAT, never of the Unity game server: the validator requires the Unity environment fields for node and run scoped claims."
            // The "requirement" is two non-blank strings. A hub load tool that writes "none" into them gets a node claim through.
            LoadReport hubTool = Mut(r =>
            {
                r.Environment.UnityVersion = "none";
                r.Environment.ScriptingBackend = ".NET 8 JIT";
                foreach (LoadRun run in r.Runs)
                    run.Profile = "hub-login-save-mix";
                r.Claims[0].Profile = "hub-login-save-mix";
            });
            Assert.IsFalse(Validate(hubTool).Count == 0, "a report from a hub-only tool (profile 'hub-login-save-mix', unityVersion 'none') was accepted as a Unity NODE capacity claim");
        }

        [Test]
        public void Verify_Validator_AClaimOfTwoBillionPlayersIsNotAcceptedAsMeasured()
        {
            // a well-formed forged report: three runs "at" 2e9 players, 3 headline runs, quiet machine, all passing
            LoadReport forged = Mut(r =>
            {
                foreach (LoadRun run in r.Runs)
                    run.Load = run.Load == 20 ? 2e9 : 2e9 + 10;
                r.Claims[0].Value = 2e9;
            });
            IReadOnlyList<string> reasons = Validate(forged);
            if (reasons.Count == 0)
            {
                CapacityApplyResult applied = CapacityFile.Empty.Apply(forged, CapacityKit.Context(), "t", "t");
                Assert.IsTrue(applied.Ok);
                CapacityDecision d = CapacityGovernor.Decide(CapacityKit.PlayersNode(), double.NaN, applied.File.Limits, 0.2);
                Assert.Fail("a claim of 2,000,000,000 players per node is VALID and the governor allows " + d.Effective.ToString("R", CultureInfo.InvariantCulture) + " (EffectiveInt " + d.EffectiveInt + ") when nothing is configured");
            }
        }

        // ------------------------------------------------------------------------------------------------ differential fuzz validator vs oracle

        private static bool IsLabel(string s, int max)
        {
            if (s == null || s.Length == 0 || s.Length > max || s[0] == ' ' || s[s.Length - 1] == ' ')
                return false;
            foreach (char c in s)
                if (c < 0x20 || c > 0x7e)
                    return false;
            return true;
        }

        private static bool Fin(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>An independent statement of every condition the documentation lists for a VALID report (dedicated target). Returns the violated conditions.</summary>
        private static List<string> Violations(LoadReport r, string build, string target, bool dedicated)
        {
            var v = new List<string>();
            if (r.Schema != 1) v.Add("schema");
            if (!IsLabel(r.ReportId, 64)) v.Add("reportId");
            if (string.IsNullOrWhiteSpace(r.BuildId) || r.BuildId != build) v.Add("build");
            EnvironmentDescriptor e = r.Environment ?? new EnvironmentDescriptor();
            bool needsUnity = r.Claims.Any(c => c != null && c.Scope != CapacityScope.Hub);
            if (string.IsNullOrWhiteSpace(e.Os) || string.IsNullOrWhiteSpace(e.CpuModel) || e.LogicalCores < 1 || e.RamMb < 1 || string.IsNullOrWhiteSpace(e.MachineClass)) v.Add("env");
            if (needsUnity && (string.IsNullOrWhiteSpace(e.UnityVersion) || string.IsNullOrWhiteSpace(e.ScriptingBackend))) v.Add("envUnity");
            if (e.MachineClass != target) v.Add("class");
            if (dedicated && e.ContainerOrVm) v.Add("container");
            if (!(r.CalibrationMs > 0) || !Fin(r.CalibrationMs)) v.Add("calibration");
            if (r.Runs.Count < 3) v.Add("runs");
            double minDur = double.MaxValue;
            foreach (LoadRun run in r.Runs)
            {
                if (run == null) { v.Add("nullRun"); continue; }
                if (run.Invalid || run.Failures.Count > 0) v.Add("flagged");
                minDur = Math.Min(minDur, Fin(run.DurationSeconds) ? run.DurationSeconds : 0);
                foreach (double n in new[] { run.Load, run.DurationSeconds, run.GcAllocBytesPerTick, run.MemoryMbStart, run.MemoryMbEnd, run.MemoryMbPeak, run.BytesPerSecondUpPerPlayer, run.BytesPerSecondDownPerPlayer, run.BytesPerSecondUpTotal, run.BytesPerSecondDownTotal })
                    if (!Fin(n) || n < 0) v.Add("number");
                if (Fin(run.MemoryMbPeak) && Fin(run.MemoryMbStart) && Fin(run.MemoryMbEnd) && run.MemoryMbPeak < Math.Max(run.MemoryMbStart, run.MemoryMbEnd)) v.Add("memoryOrder");
                TickStats t = run.Tick;
                if (t == null) { v.Add("tickMissing"); continue; }
                foreach (double n in new[] { t.P50Ms, t.P95Ms, t.P99Ms, t.MaxMs })
                    if (!Fin(n) || n < 0) v.Add("tickNumber");
                if (Fin(t.P50Ms) && Fin(t.P95Ms) && Fin(t.P99Ms) && Fin(t.MaxMs) && !(t.P50Ms <= t.P95Ms && t.P95Ms <= t.P99Ms && t.P99Ms <= t.MaxMs)) v.Add("tickOrder");
            }
            if (r.Runs.Count > 0 && minDur < 60) v.Add("duration");
            if (!Fin(r.CalibrationMs) || r.CalibrationMs < 0) v.Add("calibrationNumber");
            if (!Fin(r.GeneratorCpuShare) || r.GeneratorCpuShare < 0 || r.GeneratorCpuShare > 0.7) v.Add("generator");
            if (!Fin(r.LoadAverageAtStart) || r.LoadAverageAtStart < 0) v.Add("loadavgMissing");
            else if (e.LogicalCores >= 1 && r.LoadAverageAtStart > e.LogicalCores * 0.5) v.Add("loadavg");
            if (r.Claims.Count == 0) v.Add("noClaims");
            var seen = new HashSet<string>();
            foreach (LoadClaim c in r.Claims)
            {
                if (c == null) { v.Add("nullClaim"); continue; }
                if (!seen.Add(c.Unit + "/" + c.Scope)) v.Add("dupClaim");
                if (!(c.Value > 0) || !Fin(c.Value)) v.Add("claimValue");
                if (!IsLabel(c.Profile, 64)) v.Add("claimProfile");
                var head = r.Runs.Where(x => x != null && x.Profile == c.Profile && x.Unit == c.Unit && x.Scope == c.Scope && Fin(x.Load) && Math.Abs(x.Load - c.Value) < 1e-9).ToList();
                if (head.Count < 3) v.Add("headlineRuns");
                else
                {
                    double[] ticks = head.Select(x => x.Tick != null && Fin(x.Tick.P99Ms) ? x.Tick.P99Ms : 0).ToArray();
                    double mean = ticks.Average();
                    if (!(mean > 0)) v.Add("cvUndefined");
                    else
                    {
                        double sd = Math.Sqrt(ticks.Sum(t => (t - mean) * (t - mean)) / (ticks.Length - 1));
                        if (sd / mean > 0.15) v.Add("cv");
                    }
                }
                foreach (LoadRun h in head)
                    if (h.Verdicts.Any(x => x.Outcome == LoadVerdictOutcome.Fail) || !h.Verdicts.Any(x => x.Outcome == LoadVerdictOutcome.Pass)) v.Add("unproven");
                if (c.Bound == BoundKind.Known && !r.Runs.Any(x => x != null && x.Profile == c.Profile && x.Unit == c.Unit && x.Scope == c.Scope && Fin(x.Load) && x.Load > c.Value && x.Verdicts.Any(y => y.Outcome == LoadVerdictOutcome.Fail))) v.Add("knee");
            }
            return v;
        }

        private static readonly double[] Specials = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 0.0, -0.0, double.Epsilon, 1e-310, -1, 1, 4.0, 4.0000001, 3.9999999, 0.7, 0.7000000001, 0.6999999, 59.999, 60, 20, 20.0000000001, 19.9999999, 21, 30, 1e300, double.MaxValue, 0.15, 0.1501 };

        private static string[] Strings(Random r) => new[] { "", null, " ", " x", "x ", "x", "other", "mixed", "build-test-1", Cls, "a" + (char)10 + "b", new string('x', 64), new string('x', 65), "é" };

        private static void Mutate(LoadReport r, Random rnd)
        {
            int kind = rnd.Next(30);
            double sp() => Specials[rnd.Next(Specials.Length)];
            string[] strs = Strings(rnd);
            string st() => strs[rnd.Next(strs.Length)];
            LoadRun run() => r.Runs.Count == 0 ? null : r.Runs[rnd.Next(r.Runs.Count)];
            switch (kind)
            {
                case 0: r.Schema = new[] { 0, 1, 2, -1, int.MaxValue }[rnd.Next(5)]; break;
                case 1: r.ReportId = st(); break;
                case 2: r.BuildId = st(); break;
                case 3: r.Environment.Os = st(); break;
                case 4: r.Environment.CpuModel = st(); break;
                case 5: r.Environment.UnityVersion = st(); break;
                case 6: r.Environment.ScriptingBackend = st(); break;
                case 7: r.Environment.MachineClass = st(); break;
                case 8: r.Environment.LogicalCores = new[] { -1, 0, 1, 2, 8, 16, int.MaxValue }[rnd.Next(7)]; break;
                case 9: r.Environment.RamMb = new long[] { -1, 0, 1, 32768, long.MaxValue }[rnd.Next(5)]; break;
                case 10: r.Environment.ContainerOrVm = !r.Environment.ContainerOrVm; break;
                case 11: r.CalibrationMs = sp(); break;
                case 12: r.GeneratorCpuShare = sp(); break;
                case 13: r.LoadAverageAtStart = sp(); break;
                case 14: if (r.Runs.Count > 0) r.Runs.RemoveAt(rnd.Next(r.Runs.Count)); break;
                case 15: if (run() is LoadRun a) r.Runs.Add(Clone(a)); break;
                case 16: if (run() is LoadRun b) b.DurationSeconds = sp(); break;
                case 17: if (run() is LoadRun c) c.Load = sp(); break;
                case 18: if (run() is LoadRun d) { double x = sp(); switch (rnd.Next(4)) { case 0: d.Tick.P50Ms = x; break; case 1: d.Tick.P95Ms = x; break; case 2: d.Tick.P99Ms = x; break; default: d.Tick.MaxMs = x; break; } } break;
                case 19: if (run() is LoadRun e) { switch (rnd.Next(3)) { case 0: e.Verdicts.Clear(); break; case 1: foreach (LoadSloVerdict v in e.Verdicts) v.Outcome = (LoadVerdictOutcome)rnd.Next(3); break; default: e.Verdicts.Add(new LoadSloVerdict("x", (LoadVerdictOutcome)rnd.Next(3))); break; } } break;
                case 20: if (run() is LoadRun f) f.Invalid = !f.Invalid; break;
                case 21: if (run() is LoadRun g) g.Failures.Add("boom"); break;
                case 22: if (run() is LoadRun h) h.Profile = st(); break;
                case 23: if (run() is LoadRun i) { i.Unit = (CapacityUnit)rnd.Next(5); i.Scope = (CapacityScope)rnd.Next(3); } break;
                case 24: if (r.Claims.Count > 0) r.Claims[rnd.Next(r.Claims.Count)].Value = sp(); break;
                case 25: if (r.Claims.Count > 0) { LoadClaim cl = r.Claims[rnd.Next(r.Claims.Count)]; cl.Bound = cl.Bound == BoundKind.Lower ? BoundKind.Known : BoundKind.Lower; } break;
                case 26: if (r.Claims.Count > 0) r.Claims[rnd.Next(r.Claims.Count)].Profile = st(); break;
                case 27: if (r.Claims.Count > 0) { LoadClaim cl = r.Claims[rnd.Next(r.Claims.Count)]; cl.Unit = (CapacityUnit)rnd.Next(5); cl.Scope = (CapacityScope)rnd.Next(3); } break;
                case 28: r.Claims.Add(new LoadClaim { Unit = (CapacityUnit)rnd.Next(5), Scope = (CapacityScope)rnd.Next(3), Value = sp(), Profile = "mixed", Bound = (BoundKind)rnd.Next(2) }); break;
                default: if (run() is LoadRun j) { switch (rnd.Next(3)) { case 0: j.MemoryMbPeak = sp(); break; case 1: j.GcAllocBytesPerTick = sp(); break; default: j.BytesPerSecondUpTotal = sp(); break; } } break;
            }
        }

        private static LoadRun Clone(LoadRun a)
        {
            var c = CapacityKit.Run(a.Profile, a.Load, a.Tick.P99Ms, true, a.DurationSeconds);
            c.Unit = a.Unit; c.Scope = a.Scope; c.Invalid = a.Invalid;
            c.Verdicts = a.Verdicts.Select(v => new LoadSloVerdict(v.Id, v.Outcome, v.Observed)).ToList();
            c.Failures = new List<string>(a.Failures);
            c.Tick = new TickStats { P50Ms = a.Tick.P50Ms, P95Ms = a.Tick.P95Ms, P99Ms = a.Tick.P99Ms, MaxMs = a.Tick.MaxMs };
            return c;
        }

        [Test]
        public void Verify_Validator_Fuzz_NoReportThatBreaksADocumentedConditionIsEverValid()
        {
            var rnd = new Random(Seed);
            TestContext.WriteLine("seed " + Seed);
            int valid = 0, refused = 0, oracleStricter = 0;
            var dangerous = new List<string>();
            var stricter = new List<string>();
            for (int i = 0; i < 120000; i++)
            {
                LoadReport r = CapacityKit.Report();
                int n = 1 + rnd.Next(3);
                for (int k = 0; k < n; k++)
                    Mutate(r, rnd);
                IReadOnlyList<string> reasons = Validate(r);
                List<string> viol = Violations(r, CapacityKit.Build, Cls, true);
                if (reasons.Count == 0)
                {
                    valid++;
                    if (viol.Count > 0 && dangerous.Count < 12)
                        dangerous.Add("VALID but breaks [" + string.Join(",", viol.Distinct()) + "] case " + i + ": " + Describe(r));
                }
                else
                {
                    refused++;
                    if (viol.Count == 0)
                    {
                        oracleStricter++;
                        if (stricter.Count < 6)
                            stricter.Add("REFUSED though the oracle sees no violation (" + Codes(reasons) + ") case " + i);
                    }
                }
            }
            TestContext.WriteLine("valid " + valid + ", refused " + refused + ", validator stricter than the oracle " + oracleStricter + " (text rules the oracle does not model): " + string.Join("\n", stricter));
            Assert.Greater(valid, 2000, "the fuzz must produce valid reports too, otherwise it proves nothing");
            Assert.IsEmpty(dangerous, string.Join("\n", dangerous));
        }

        private static string Describe(LoadReport r) =>
            "build=" + r.BuildId + " class=" + r.Environment.MachineClass + " ctr=" + r.Environment.ContainerOrVm + " cal=" + r.CalibrationMs.ToString("R", CultureInfo.InvariantCulture) + " gen=" + r.GeneratorCpuShare.ToString("R", CultureInfo.InvariantCulture) + " la=" + r.LoadAverageAtStart.ToString("R", CultureInfo.InvariantCulture)
            + " runs=" + string.Join(";", r.Runs.Select(x => x == null ? "null" : x.Profile + "@" + x.Load.ToString("R", CultureInfo.InvariantCulture) + "/" + x.DurationSeconds.ToString("R", CultureInfo.InvariantCulture) + "/p99=" + (x.Tick == null ? "null" : x.Tick.P99Ms.ToString("R", CultureInfo.InvariantCulture))))
            + " claims=" + string.Join(";", r.Claims.Select(x => x == null ? "null" : x.Unit + "/" + x.Scope + "=" + x.Value.ToString("R", CultureInfo.InvariantCulture) + "/" + x.Bound + "/" + x.Profile));

        // ------------------------------------------------------------------------------------------------ the capacity file

        [Test]
        public void Verify_File_AReportOfAnotherProfileDoesNotSilentlyReplaceTheStricterMeasurement()
        {
            // The limit does not know which load profile it came from. A cheap profile (bots that only walk) re-applied later REPLACES the limit that a realistic profile (mixed) gave: the strictest measurement is dropped.
            LoadReport mixed = CapacityKit.Report("rep-mixed", BoundKind.Lower, 40);
            foreach (LoadRun run in mixed.Runs) run.Profile = "bots-mixed";
            mixed.Claims[0].Profile = "bots-mixed";
            LoadReport walk = CapacityKit.Report("rep-walk", BoundKind.Lower, 200);
            foreach (LoadRun run in walk.Runs) run.Profile = "bots-movement";
            walk.Claims[0].Profile = "bots-movement";

            CapacityFile file = CapacityKit.AppliedFile(mixed);
            CapacityApplyResult second = file.Apply(walk, CapacityKit.Context(), "2026-02-01T00:00:00Z", "t");
            Assert.IsTrue(second.Ok, Codes(second.Reasons));
            double afterMixed = CapacityGovernor.Effective(CapacityKit.PlayersNode(), 1000, file.Limits, 0.2);
            double afterBoth = CapacityGovernor.Effective(CapacityKit.PlayersNode(), 1000, second.File.Limits, 0.2);
            Assert.AreEqual(32, afterMixed);
            Assert.LessOrEqual(afterBoth, afterMixed, "applying a movement-only report (200 bots) after a mixed report (40 bots) RAISED the players-per-node ceiling from " + afterMixed + " to " + afterBoth);
        }

        [Test]
        public void Verify_Doctor_TheLimitNamesTheLoadProfileThatEarnedIt()
        {
            LoadReport rep = CapacityKit.Report("rep-walk", BoundKind.Lower, 200);
            foreach (LoadRun run in rep.Runs) run.Profile = "bots-movement";
            rep.Claims[0].Profile = "bots-movement";
            CapacityFile file = CapacityKit.AppliedFile(rep);
            CapacityEvaluation ev = CapacityGovernor.Evaluate(Cls, new[] { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, 1000) }, file.Limits, 0.2);
            CapacityFileLoadResult loaded = CapacityFile.Parse(file.ToJson(), CapacityKit.Context());
            string doctor = CapacityDoctor.Print(ev, loaded);
            TestContext.WriteLine(doctor);
            StringAssert.Contains("160", doctor, "the doctor must show the effective number");
            StringAssert.Contains("bots-movement", doctor, "the doctor prints a 160-player limit without saying it came from a movement-only run of server-side bots");
        }

        [Test]
        public void Verify_File_ApplyNeverWritesAFileThatParseRefuses()
        {
            // 17 machine classes (a team whose developers each label their laptop: the Editor menu builds the label from cores and memory)
            CapacityFile file = CapacityFile.Empty;
            for (int i = 0; i < 17; i++)
            {
                string cls = "editor-" + i.ToString(CultureInfo.InvariantCulture) + "core-16gb";
                LoadReport rep = CapacityKit.Report("rep-" + i.ToString(CultureInfo.InvariantCulture));
                rep.Environment.MachineClass = cls;
                CapacityApplyResult r = file.Apply(rep, new CapacityFileContext(CapacityKit.Build, MachineClassSpec.Dedicated(cls)), "2026-01-01T00:00:00Z", "t");
                Assert.IsTrue(r.Ok, Codes(r.Reasons));
                file = r.File;
            }
            string json = file.ToJson();
            CapacityFileLoadResult back = CapacityFile.Parse(json, new CapacityFileContext(CapacityKit.Build, MachineClassSpec.Dedicated("editor-3core-16gb")));
            Assert.AreEqual(CapacityFileState.Loaded, back.State, "Apply accepted the 17th report (" + file.Reports.Count + " reports, " + file.Limits.Count + " limits), but Parse refuses a file with more than " + CapacityFile.MaxReports + " reports as a whole: " + string.Join("; ", back.Errors));
        }

        private static string Applied => CapacityKit.AppliedFile().ToJson();

        private static CapacityFileLoadResult Parse(string json, CapacityFileContext ctx = null) => CapacityFile.Parse(json, ctx ?? CapacityKit.Context());

        private static double Effective(CapacityFileLoadResult f) => CapacityGovernor.Effective(CapacityKit.PlayersNode(), double.PositiveInfinity, f.File.Limits, 0.2);

        [Test]
        public void Verify_File_Tampering_IsRefusedOrIgnored_NeverRaisesTheLimit()
        {
            string json = Applied;
            Assert.AreEqual(CapacityFileState.Loaded, Parse(json).State, "baseline: " + string.Join("; ", Parse(json).Errors));
            Assert.AreEqual(16, Effective(Parse(json)), "baseline effective (20 x 0.8)");
            Assert.IsTrue(json.Contains("\"value\":20,\"source\":\"report\",\"validated\":true,"), json);

            void Refused(string what, string text)
            {
                CapacityFileLoadResult f = Parse(text);
                Assert.AreEqual(CapacityFileState.Refused, f.State, what + " was NOT refused as a whole (" + f.State + ", effective " + Effective(f) + ")");
                Assert.AreEqual(0, f.File.Limits.Count, what);
            }

            void NoRaise(string what, string text)
            {
                CapacityFileLoadResult f = Parse(text);
                Assert.LessOrEqual(Effective(f), 16, what + " raised the effective limit (state " + f.State + ")");
            }

            TestCompat.Multiple(() =>
            {
                Refused("limit value edited to 2000", json.Replace("\"value\":20,\"source\":\"report\",\"validated\":true,", "\"value\":2000,\"source\":\"report\",\"validated\":true,"));
                Refused("limit bound edited lower->known (summary left alone)", json.Replace("\"validated\":true,\"reportId\":\"rep-1\",\"appliedAtUtc\":\"2026-01-01T00:00:00Z\",\"note\":\"test\",\"bound\":\"lower\"", "\"validated\":true,\"reportId\":\"rep-1\",\"appliedAtUtc\":\"2026-01-01T00:00:00Z\",\"note\":\"test\",\"bound\":\"known\""));
                Refused("limit class edited", json.Replace("\"class\":\"" + Cls + "\",\"value\":20", "\"class\":\"other\",\"value\":20"));
                Refused("limit names a report that is not in the file", json.Replace("\"validated\":true,\"reportId\":\"rep-1\",\"appliedAtUtc\"", "\"validated\":true,\"reportId\":\"rep-9\",\"appliedAtUtc\""));
                Refused("claim value edited in the summary (digest stale)", ReplaceFirstAfter(json, "\"claims\":[{", "\"value\":20,", "\"value\":2000,"));
            });
            TestCompat.Multiple(() =>
            {
                Refused("runCount edited 3->30 (digest stale)", ReplaceOnce(json, "\"runCount\":4", "\"runCount\":40"));
                Refused("summaryDigest blanked", Regex("\"summaryDigest\":\"[0-9a-f]{64}\"", json, "\"summaryDigest\":\"\""));
                Refused("summaryDigest with the wrong digits", Regex("\"summaryDigest\":\"[0-9a-f]{64}\"", json, "\"summaryDigest\":\"" + new string('0', 64) + "\""));
                Refused("duplicate member 'value'", json.Replace("\"value\":20,\"source\"", "\"value\":20,\"value\":2000,\"source\""));
                Refused("number as a string", json.Replace("\"value\":20,\"source\"", "\"value\":\"2000\",\"source\""));
                Refused("number out of range", json.Replace("\"value\":20,\"source\"", "\"value\":1e999,\"source\""));
                Refused("nested value", json.Replace("\"value\":20,\"source\"", "\"value\":{\"v\":2000},\"source\""));
                Refused("truncated file", json.Substring(0, json.Length - 7));
                Refused("not json", "capacity=2000");
                Refused("an array", "[]");
                Refused("negative limit", json.Replace("\"value\":20,\"source\"", "\"value\":-20,\"source\""));
                Refused("operator limit claiming to be validated", json.Replace("\"source\":\"report\",\"validated\":true", "\"source\":\"operator\",\"validated\":true"));
                Refused("schema 2", json.Replace("{\"schema\":1,\"reports\"", "{\"schema\":2,\"reports\""));
                Refused("deeply nested", "{\"schema\":1,\"reports\":" + new string('[', 40) + new string(']', 40) + ",\"limits\":[]}");
                NoRaise("validated flag cleared", json.Replace("\"source\":\"report\",\"validated\":true", "\"source\":\"report\",\"validated\":false"));
                NoRaise("source placeholder", json.Replace("\"source\":\"report\",\"validated\":true", "\"source\":\"placeholder\",\"validated\":true"));
                NoRaise("source live", json.Replace("\"source\":\"report\",\"validated\":true", "\"source\":\"live\",\"validated\":true"));
                NoRaise("hub scope limit", json.Replace("\"unit\":\"players\",\"scope\":\"node\",\"class\"", "\"unit\":\"players\",\"scope\":\"hub\",\"class\""));
                NoRaise("run scope limit", json.Replace("\"unit\":\"players\",\"scope\":\"node\",\"class\"", "\"unit\":\"players\",\"scope\":\"run\",\"class\""));
                NoRaise("unit connections", json.Replace("\"unit\":\"players\",\"scope\":\"node\",\"class\"", "\"unit\":\"connections\",\"scope\":\"node\",\"class\""));
                NoRaise("unit runs", json.Replace("\"unit\":\"players\",\"scope\":\"node\",\"class\"", "\"unit\":\"runs\",\"scope\":\"node\",\"class\""));
            });
            // the same file judged for ANOTHER build or class: the report no longer counts and the limit is dropped (a warning, not a raise)
            CapacityFileLoadResult otherBuild = Parse(json, new CapacityFileContext("build-test-2", CapacityKit.Dedicated));
            Assert.AreEqual(CapacityFileState.Loaded, otherBuild.State);
            Assert.AreEqual(16, Effective(otherBuild));
            Assert.AreEqual(0, otherBuild.File.Limits.Count);
            Assert.IsTrue(otherBuild.Warnings.Any(w => w.Contains("no longer counts")), string.Join("; ", otherBuild.Warnings));
            CapacityFileLoadResult otherClass = Parse(json, new CapacityFileContext(CapacityKit.Build, MachineClassSpec.Dedicated("other-class")));
            Assert.AreEqual(0, otherClass.File.Limits.Count);
            CapacityFileLoadResult noClass = Parse(json, new CapacityFileContext(CapacityKit.Build, MachineClassSpec.Dedicated("")));
            Assert.AreEqual(0, noClass.File.Limits.Count);
        }

        private static string ReplaceOnce(string text, string a, string b)
        {
            int i = text.IndexOf(a, StringComparison.Ordinal);
            Assert.GreaterOrEqual(i, 0, "fixture text not found: " + a + " in " + text);
            return text.Substring(0, i) + b + text.Substring(i + a.Length);
        }

        private static string ReplaceFirstAfter(string text, string anchor, string a, string b)
        {
            int k = text.IndexOf(anchor, StringComparison.Ordinal);
            Assert.GreaterOrEqual(k, 0, anchor);
            int i = text.IndexOf(a, k, StringComparison.Ordinal);
            Assert.GreaterOrEqual(i, 0, a);
            return text.Substring(0, i) + b + text.Substring(i + a.Length);
        }

        private static string Regex(string pattern, string text, string replacement)
        {
            var re = new System.Text.RegularExpressions.Regex(pattern);
            Assert.IsTrue(re.IsMatch(text), pattern);
            return re.Replace(text, replacement, 1);
        }

        [Test]
        public void Verify_File_AResignedSummaryIsAccepted_ThisIsTheDocumentedResidual()
        {
            // The honest statement of CapacityFile: "The digests are checksums, not signatures ... They do NOT stop somebody with write access who recomputes them."
            CapacityFile file = CapacityKit.AppliedFile();
            LoadReportSummary original = file.Reports[0];
            string originalJson = original.ToJson(true);
            LoadReportSummary forged = LoadReportSummary.From(CapacityKit.Report());
            forged.Claims[0].Value = 2000;
            forged.Seal();
            string json = file.ToJson();
            string tampered = ReplaceOnce(json, originalJson, forged.ToJson(true));
            tampered = ReplaceOnce(tampered, "\"value\":20,\"source\":\"report\"", "\"value\":2000,\"source\":\"report\"");
            CapacityFileLoadResult f = Parse(tampered);
            Assert.AreEqual(CapacityFileState.Loaded, f.State, string.Join("; ", f.Errors));
            Assert.AreEqual(1600, Effective(f), "pins the documented limitation: a re-signed forgery is accepted (trust in the file is trust in the operator)");
            // VerifyAgainst, with the ORIGINAL report at hand, catches it
            Assert.IsNotEmpty(f.File.VerifyAgainst(CapacityKit.Report()));
        }

        [Test]
        public void Verify_File_ScopeAndUnitConfusionNeverReachesThePlayerLimit()
        {
            // a valid report that claims only the number of concurrent RUNS must not move the players limit, and a hub-scope claim must not move a node dimension
            LoadReport runs = CapacityKit.Report("rep-runs", BoundKind.Lower, 5);
            foreach (LoadRun run in runs.Runs) run.Unit = CapacityUnit.Runs;
            runs.Claims[0].Unit = CapacityUnit.Runs;
            CapacityApplyResult a = CapacityFile.Empty.Apply(runs, CapacityKit.Context(), "t", "t");
            Assert.IsTrue(a.Ok, Codes(a.Reasons));
            Assert.AreEqual(16, CapacityGovernor.Effective(CapacityKit.PlayersNode(), 1000, a.File.Limits, 0.2));
            Assert.AreEqual(4, CapacityGovernor.Effective(new CapacityDimension(CapacityUnit.Runs, CapacityScope.Node, Cls), 1000, a.File.Limits, 0.2));

            LoadReport hub = CapacityKit.Report("rep-hub", BoundKind.Lower, 500);
            foreach (LoadRun run in hub.Runs) run.Scope = CapacityScope.Hub;
            hub.Claims[0].Scope = CapacityScope.Hub;
            hub.Environment.UnityVersion = "";
            hub.Environment.ScriptingBackend = "";
            CapacityApplyResult h = CapacityFile.Empty.Apply(hub, CapacityKit.Context(), "t", "t");
            Assert.AreEqual(16, CapacityGovernor.Effective(CapacityKit.PlayersNode(), 1000, h.Ok ? h.File.Limits : new CapacityLimit[0], 0.2), "a hub-scope claim moved the node limit");
        }

        [Test]
        public void Verify_File_ManyReportsSameDimensionTheSmallestCeilingWins()
        {
            // two valid reports of the same class and dimension that are both present in a file (as a hand-merged file can hold): the governor takes the smaller ceiling
            CapacityFile a = CapacityKit.AppliedFile(CapacityKit.Report("rep-a", BoundKind.Lower, 20));
            LoadLimitCount(a);
            var limits = new List<CapacityLimit>(a.Limits) { CapacityKit.ReportLimit(200, Cls, true, "rep-b") };
            Assert.AreEqual(16, CapacityGovernor.Effective(CapacityKit.PlayersNode(), 1000, limits, 0.2));
        }

        private static void LoadLimitCount(CapacityFile f) => Assert.AreEqual(1, f.Limits.Count);

        [Test]
        public void Verify_Menu_TheNumberTheApplyDialogPromisesIsTheNumberTheGovernorGives()
        {
            // LoadTestMenu.ApplyReport shows "the governor would allow at most Math.Floor(value * (1 - 0.2) + 1e-9)": the same formula must give the governor's own number for every whole claim.
            CapacityDimension dim = CapacityKit.PlayersNode();
            int worse = 0;
            string first = "";
            for (int v = 1; v <= 300000; v++)
            {
                double dialog = Math.Floor(v * (1.0 - CapacityGovernor.DefaultMarginFraction) + 1e-9);
                double governor = CapacityGovernor.Effective(dim, double.PositiveInfinity, new[] { CapacityKit.ReportLimit(v) }, CapacityGovernor.DefaultMarginFraction);
                if (dialog != governor)
                {
                    worse++;
                    if (first.Length == 0) first = "claim " + v + ": dialog says " + dialog + ", governor gives " + governor;
                }
            }
            Assert.AreEqual(0, worse, first);
        }

        // ------------------------------------------------------------------------------------------------ doctor

        [Test]
        public void Verify_Doctor_IsTruthfulAboutPlaceholdersRefusedFilesAndReports()
        {
            // 1 nothing applied
            CapacityEvaluation none = CapacityGovernor.Evaluate(Cls, new[] { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, 1000) }, new CapacityLimit[0], 0.2);
            string d0 = CapacityDoctor.Print(none, CapacityFile.Parse("not json", CapacityKit.Context()));
            StringAssert.Contains("REFUSED", d0);
            StringAssert.Contains("placeholder", d0);
            StringAssert.DoesNotContain("validated 1", d0);
            Assert.AreEqual(16, none.Effective(CapacityUnit.Players, CapacityScope.Node));
            // 2 a good report applied, configured above it
            CapacityFileLoadResult f = Parse(Applied);
            CapacityEvaluation ev = CapacityGovernor.Evaluate(Cls, new[] { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, 1000) }, f.File.Limits, 0.2);
            string d1 = CapacityDoctor.Print(ev, f);
            TestContext.WriteLine(d1);
            StringAssert.Contains("lower", d1);
            StringAssert.Contains("not a measurement", d1);
            StringAssert.Contains("never raises a limit by itself", d1);
            StringAssert.Contains("16", d1);
            // 3 a target class that nobody set: no report can apply, and the doctor says so
            CapacityEvaluation noTarget = CapacityGovernor.Evaluate("", null, f.File.Limits, 0.2);
            Assert.AreEqual(16, noTarget.Effective(CapacityUnit.Players, CapacityScope.Node), "with no target class even a perfect applied report must not apply");
            Assert.IsFalse(noTarget.Find(CapacityUnit.Players, CapacityScope.Node).Validated);
            StringAssert.Contains("(none set: no report can apply)", CapacityDoctor.Print(noTarget, f));
            // 4 the doctor must say that the number is not a promise
            StringAssert.Contains("promise", d1);
        }

        [Test]
        public void Verify_Doctor_NeverPrintsAControlCharacterFromAHostileFile()
        {
            string name = "x" + "\\n" + "\\u001b[31mFORGED-LINE" + new string('A', 5000);
            string hostile = "{\"schema\":1,\"reports\":[],\"limits\":[],\"" + name + "\":1,\"" + name + "\":2}";
            CapacityFileLoadResult f = Parse(hostile);
            Assert.AreEqual(CapacityFileState.Refused, f.State);
            CapacityEvaluation ev = CapacityGovernor.Evaluate(Cls, null, new CapacityLimit[0], 0.2);
            string doctor = CapacityDoctor.Print(ev, f);
            foreach (char c in doctor)
                Assert.IsFalse((c < 0x20 && c != '\n') || c == 0x7f, "control character U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture) + " in the doctor text");
            Assert.Less(doctor.Length, 6000, "the doctor printed " + doctor.Length + " characters for a 10 000 character hostile name");
        }

        // ------------------------------------------------------------------------------------------------ hostile reader input

        [Test]
        public void Verify_Reader_ErrorTextOfAHostileDuplicateKeyIsBoundedAndPrintable()
        {
            // LoadReportJson.Read / CapacityFile.Parse put the parser's message into Errors; the Editor menu shows Errors in a dialog (LoadTestMenu.Join) WITHOUT cleaning them (only the doctor cleans).
            string name = "x" + "\\n" + "\\u001b[31mFORGED-LINE" + new string('A', 100000);
            string json = "{\"" + name + "\":1,\"" + name + "\":2}";
            Assert.Less(json.Length, 262144);
            LoadReportReadResult read = LoadReportJson.Read(json);
            Assert.IsFalse(read.Ok);
            string e0 = read.Errors[0];
            CapacityFileLoadResult file = Parse(json);
            TestCompat.Multiple(() =>
            {
                Assert.Less(e0.Length, 1000, "the report error text of a hostile duplicate member name is " + e0.Length + " characters long");
                Assert.IsFalse(e0.Any(c => c < 0x20 || c == 0x7f), "the report error text carries a control character (U+" + (e0.FirstOrDefault(c => c < 0x20 || c == 0x7f) + 0).ToString("X4", CultureInfo.InvariantCulture) + ") from the hostile file: log / dialog injection");
                Assert.Less(file.Errors[0].Length, 1000, "capacity file error text length " + file.Errors[0].Length);
                Assert.IsFalse(file.Errors[0].Any(c => c < 0x20 || c == 0x7f), "the capacity file error text carries a control character from the hostile file");
            });
        }

        private static readonly string[] Tokens = { "null", "true", "false", "0", "-0", "1e999", "-1e999", "1e-400", "[", "]", "{", "}", ",", ":", "\"", "\\", "\\u0000", "\\ud800", "\"x\":1", "{\"a\":{\"a\":{}}}", "[[[[[[[[[[[[[[[[[[[[]]]]]]]]]]]]]]]]]]]]", "0.15", "9007199254740993", "\"players\"", "\"known\"", "\"report\"", "\n", "\t", "é", "\uFEFF" };

        private static string MutateText(string s, Random r)
        {
            var sb = new StringBuilder(s);
            int n = 1 + r.Next(4);
            for (int k = 0; k < n && sb.Length > 0; k++)
            {
                int pos = r.Next(sb.Length);
                switch (r.Next(6))
                {
                    case 0: sb.Remove(pos, Math.Min(sb.Length - pos, 1 + r.Next(30))); break;
                    case 1: sb.Insert(pos, Tokens[r.Next(Tokens.Length)]); break;
                    case 2: sb[pos] = (char)(32 + r.Next(95)); break;
                    case 3: { int len = Math.Min(sb.Length - pos, 1 + r.Next(40)); sb.Insert(pos, sb.ToString(pos, len)); break; }
                    case 4: sb.Length = pos; break;
                    default: sb[pos] = Tokens[r.Next(Tokens.Length)][0]; break;
                }
            }
            return sb.ToString();
        }

        [Test]
        public void Verify_Reader_Fuzz_NoExceptionEscapesAndNothingInvalidBecomesApplied()
        {
            var rnd = new Random(Seed + 5);
            TestContext.WriteLine("seed " + (Seed + 5));
            string reportJson = LoadReportJson.Write(CapacityKit.Report());
            string fileJson = Applied;
            var sw = Stopwatch.StartNew();
            int readOk = 0, parsedLoaded = 0, validApplied = 0;
            var crashes = new List<string>();
            long worstTicks = 0;
            for (int i = 0; i < 40000; i++)
            {
                string t = MutateText(i % 2 == 0 ? reportJson : fileJson, rnd);
                long t0 = Stopwatch.GetTimestamp();
                try
                {
                    if (i % 2 == 0)
                    {
                        LoadReportReadResult rr = LoadReportJson.Read(t);
                        if (rr.Ok)
                        {
                            readOk++;
                            IReadOnlyList<string> reasons = Validate(rr.Report);
                            string again = LoadReportJson.Write(rr.Report);
                            LoadReportReadResult rr2 = LoadReportJson.Read(again);
                            if (!rr2.Ok || rr2.Report.ComputeDigest() != rr.Report.ComputeDigest())
                                crashes.Add("round trip differs at case " + i + ": " + t);
                            if (reasons.Count == 0)
                            {
                                CapacityApplyResult ap = CapacityFile.Empty.Apply(rr.Report, CapacityKit.Context(), "t", "t");
                                if (!ap.Ok)
                                    crashes.Add("valid report refused by Apply at case " + i + ": " + Codes(ap.Reasons));
                                else
                                {
                                    validApplied++;
                                    CapacityFileLoadResult back = CapacityFile.Parse(ap.File.ToJson(), CapacityKit.Context());
                                    if (back.State != CapacityFileState.Loaded)
                                        crashes.Add("file written by Apply refused by Parse at case " + i + ": " + string.Join("; ", back.Errors));
                                    else if (CapacityGovernor.Effective(CapacityKit.PlayersNode(), double.PositiveInfinity, back.File.Limits, 0.2) > Math.Floor(rr.Report.Claims.Where(c => c.Unit == CapacityUnit.Players && c.Scope == CapacityScope.Node).Select(c => c.Value).DefaultIfEmpty(0).Max() * 0.8 + 1e-9))
                                        crashes.Add("effective above claim x 0.8 at case " + i);
                                }
                            }
                        }
                    }
                    else
                    {
                        CapacityFileLoadResult f = CapacityFile.Parse(t, CapacityKit.Context());
                        if (f.State == CapacityFileState.Loaded)
                        {
                            parsedLoaded++;
                            double eff = CapacityGovernor.Effective(CapacityKit.PlayersNode(), 1000, f.File.Limits, 0.2);
                            // whatever a mutated file says, the effective value may only exceed 16 when a limit with a matching, digest-checked, policy-valid summary backs it
                            if (eff > 16 && !f.File.Limits.Any(l => l.Source == CapacitySource.Report && l.Validated))
                                crashes.Add("effective " + eff + " above the placeholder without a validated report limit at case " + i);
                            string again = f.File.ToJson();
                            CapacityFileLoadResult f2 = CapacityFile.Parse(again, CapacityKit.Context());
                            if (f2.State != CapacityFileState.Loaded || f2.File.ToJson() != again)
                                crashes.Add("file round trip is not stable at case " + i);
                        }
                    }
                }
                catch (Exception e)
                {
                    if (crashes.Count < 10)
                        crashes.Add("EXCEPTION at case " + i + ": " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace + "\ninput: " + t);
                }
                worstTicks = Math.Max(worstTicks, Stopwatch.GetTimestamp() - t0);
            }
            TestContext.WriteLine("reports read ok " + readOk + ", files loaded " + parsedLoaded + ", valid reports applied " + validApplied + ", total " + sw.ElapsedMilliseconds + " ms, worst single case " + worstTicks * 1000 / Stopwatch.Frequency + " ms");
            Assert.IsEmpty(crashes, string.Join("\n---\n", crashes.Take(6)));
            Assert.Greater(readOk, 200, "the fuzz must read some mutated reports, otherwise it proves nothing");
            Assert.Greater(parsedLoaded, 200, "the fuzz must load some mutated files");
        }

        [Test]
        public void Verify_Reader_HostileShapes_BoundedTimeAndMemory()
        {
            var shapes = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("100000 open brackets", new string('[', 100000)),
                new KeyValuePair<string, string>("nested objects 100000 deep", string.Concat(Enumerable.Repeat("{\"a\":", 20000)) + "1" + new string('}', 20000)),
                new KeyValuePair<string, string>("15000 members", "{" + string.Concat(Enumerable.Range(0, 15000).Select(i => "\"k" + i.ToString(CultureInfo.InvariantCulture) + "\":1,")) + "\"schema\":1}"),
                new KeyValuePair<string, string>("array of 19990 numbers in runs", "{\"schema\":1,\"runs\":[" + string.Join(",", Enumerable.Repeat("1", 19990)) + "],\"claims\":[]}"),
                new KeyValuePair<string, string>("250000 character string", "{\"reportId\":\"" + new string('a', 250000) + "\"}"),
                new KeyValuePair<string, string>("lone surrogate escapes", "{\"reportId\":\"" + string.Concat(Enumerable.Repeat("\\ud800", 30000)) + "\"}"),
                new KeyValuePair<string, string>("numbers 1e-400 -0 1e999", "{\"schema\":1,\"calibrationMs\":1e-400,\"generatorCpuShare\":-0,\"loadAverageAtStart\":1e999}"),
                new KeyValuePair<string, string>("BOM and nothing", "\uFEFF"),
                new KeyValuePair<string, string>("empty", ""),
                new KeyValuePair<string, string>("only whitespace", new string(' ', 200000)),
            };
            foreach (KeyValuePair<string, string> s in shapes)
            {
                long a0 = VerifyAlloc.Now();
                var sw = Stopwatch.StartNew();
                LoadReportReadResult r = null;
                CapacityFileLoadResult f = null;
                Assert.DoesNotThrow(() => { r = LoadReportJson.Read(s.Value); f = CapacityFile.Parse(s.Value, CapacityKit.Context()); }, s.Key);
                sw.Stop();
                long alloc = VerifyAlloc.Now() - a0;
                TestContext.WriteLine(s.Key + ": " + sw.ElapsedMilliseconds + " ms, " + alloc / 1024 + " KB allocated, report ok " + r.Ok + ", file " + f.State);
                Assert.Less(sw.ElapsedMilliseconds, 3000, s.Key + " took too long");
                Assert.Less(alloc, 200L * 1024 * 1024, s.Key + " allocated too much");
                Assert.IsFalse(r.Ok, s.Key);
                Assert.AreEqual(0, f.File.Limits.Count, s.Key);
            }
        }

        [Test]
        public void Verify_Reader_TenMegabytesOfHostileInput_RefusedWithoutBeingReadOrParsed()
        {
            string big = new string(' ', 10 * 1024 * 1024);
            var sw = Stopwatch.StartNew();
            long a0 = VerifyAlloc.Now();
            LoadReportReadResult r = LoadReportJson.Read(big);
            CapacityFileLoadResult f = CapacityFile.Parse(big, CapacityKit.Context());
            long allocText = VerifyAlloc.Now() - a0;
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(CapacityFileState.Refused, f.State);
            Assert.Less(sw.ElapsedMilliseconds, 500);
            Assert.Less(allocText, 1024 * 1024, "reading a 10 MB string allocated " + allocText / 1024 + " KB");

            string path = Path.Combine(Path.GetTempPath(), "capverify-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Create))
                {
                    byte[] chunk = new byte[1024 * 1024];
                    for (int i = 0; i < chunk.Length; i++) chunk[i] = (byte)' ';
                    for (int i = 0; i < 10; i++) fs.Write(chunk, 0, chunk.Length);
                }
                long b0 = VerifyAlloc.Now();
                sw.Restart();
                LoadReportReadResult rf = LoadReportJson.ReadFile(path);
                CapacityFileLoadResult ff = CapacityFile.ReadFile(path, CapacityKit.Context());
                long allocFile = VerifyAlloc.Now() - b0;
                Assert.IsFalse(rf.Ok);
                StringAssert.Contains("refused without reading it", rf.Errors[0]);
                Assert.AreEqual(CapacityFileState.Refused, ff.State);
                Assert.Less(allocFile, 2 * 1024 * 1024, "ReadFile of a 10 MB file allocated " + allocFile / 1024 + " KB");
                Assert.Less(sw.ElapsedMilliseconds, 500);
                // a missing file is Absent (placeholders), a directory is not a capacity file
                Assert.AreEqual(CapacityFileState.Absent, CapacityFile.ReadFile(path + ".missing", CapacityKit.Context()).State);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void Verify_Reader_AZeroLengthDeviceIsRefusedNotReadForever()
        {
            // /dev/zero reports Length 0: the bounded reader must still stop at its limit
            if (!File.Exists("/dev/zero"))
                Assert.Ignore("no /dev/zero");
            var sw = Stopwatch.StartNew();
            LoadReportReadResult r = LoadReportJson.ReadFile("/dev/zero");
            Assert.IsFalse(r.Ok);
            Assert.Less(sw.ElapsedMilliseconds, 2000);
        }
    }
}
#endif
