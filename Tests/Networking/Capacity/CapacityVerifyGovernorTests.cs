#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Capacity;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Bytes allocated by the calling thread so far where the runtime can say (.NET Core 3+), else the managed heap size: an approximation in Unity. Reflection keeps the file compiling on .NET Standard 2.1.</summary>
    internal static class VerifyAlloc
    {
        private static readonly System.Reflection.MethodInfo Method = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);

        public static long Now() => Method != null ? (long)Method.Invoke(null, null) : GC.GetTotalMemory(false);
    }

    /// <summary>
    /// ADVERSARIAL verification of the clamp-only guarantee of <see cref="CapacityGovernor"/> and <see cref="LiveGuard"/>. Every number here is a TEST number. The oracle below is an independent re-statement of the documented rule:
    /// effective = floor( min(configured, ceiling, operator limits, live limits) ), the ceiling being the Stage 1 placeholder unless a same-class, validated, finite, non-negative Report limit exists (then the smallest of value x (1 - clamped margin)).
    /// </summary>
    public class CapacityVerifyGovernorTests
    {
        private const int Seed = 20260527;

        private static readonly double[] Specials =
        {
            double.NaN, double.PositiveInfinity, double.NegativeInfinity, 0.0, -0.0, double.Epsilon, -double.Epsilon, 1e-310, 1, 3, 15, 16, 17, 40, 100, 1e6, 2147483647.0, 2147483648.0, 4294967296.0, 1e15, 1e300, double.MaxValue, -double.MaxValue, -1, -16,
        };

        private static readonly double[] Margins = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1, 0, -0.0, 1e-300, 0.04999999, 0.05, 0.2, 0.5, 0.999, 1, 1.0000001, 2, double.MaxValue };

        private static double Pick(Random r, double[] a) => a[r.Next(a.Length)];

        private static double Number(Random r) => r.Next(3) == 0 ? Pick(r, Specials) : r.Next(2) == 0 ? r.NextDouble() * 200 : Math.Floor(r.NextDouble() * 64);

        private static string Class(Random r, string own) => r.Next(3) == 0 ? "" : r.Next(3) == 0 ? "other-class" : own;

        private static CapacityLimit RandomLimit(Random r, string own)
        {
            CapacityUnit unit = r.Next(5) == 0 ? (CapacityUnit)r.Next(5) : CapacityUnit.Players;
            CapacityScope scope = r.Next(5) == 0 ? (CapacityScope)r.Next(3) : CapacityScope.Node;
            CapacityDimension.TryCreate(unit, scope, Class(r, own), out CapacityDimension dim);
            var source = (CapacitySource)r.Next(4);
            return new CapacityLimit(dim, Number(r), source, r.Next(2) == 0, r.Next(4) == 0 ? "" : "rep-" + r.Next(3).ToString(CultureInfo.InvariantCulture), "2026-01-01T00:00:00Z", "fuzz", r.Next(2) == 0 ? BoundKind.Lower : BoundKind.Known);
        }

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        // independent statement of the documented rule
        private static double Oracle(CapacityDimension dim, double configured, IReadOnlyList<CapacityLimit> limits, double marginIn, out bool haveValidReport)
        {
            double margin = double.IsNaN(marginIn) ? 0.20 : marginIn;
            if (margin < 0.05)
                margin = 0.05;
            if (margin > 1)
                margin = 1;
            double cfg = double.IsNaN(configured) ? double.PositiveInfinity : configured < 0 ? 0 : configured;
            double ceiling = 16; // PLACEHOLDER of players/node
            double reportCeiling = double.PositiveInfinity;
            double lower = double.PositiveInfinity;
            haveValidReport = false;
            foreach (CapacityLimit l in limits)
            {
                if (l.Dimension.Unit != dim.Unit || l.Dimension.Scope != dim.Scope)
                    continue;
                if (!Finite(l.Value) || l.Value < 0)
                    continue;
                bool sameClass = string.Equals(l.Dimension.Class, dim.Class, StringComparison.Ordinal);
                if (l.Source == CapacitySource.Report)
                {
                    if (sameClass && dim.Class.Length > 0 && l.Validated && !string.IsNullOrEmpty(l.ReportId))
                    {
                        haveValidReport = true;
                        reportCeiling = Math.Min(reportCeiling, l.Value * (1.0 - margin));
                    }
                    continue;
                }
                if (!sameClass && l.Dimension.Class.Length != 0)
                    continue;
                lower = Math.Min(lower, l.Value);
            }
            if (haveValidReport)
                ceiling = reportCeiling;
            double best = Math.Min(cfg, Math.Min(ceiling, lower));
            if (double.IsNaN(best) || best <= 0)
                return 0;
            return Math.Floor(best);
        }

        [Test]
        public void Verify_Governor_Fuzz_EffectiveEqualsTheDocumentedRule_NeverAboveAnyUpperTerm()
        {
            var r = new Random(Seed);
            TestContext.WriteLine("seed " + Seed);
            int validReportCases = 0, aboveCases = 0;
            for (int i = 0; i < 200000; i++)
            {
                string cls = r.Next(4) == 0 ? "" : "test-class-8c-dedicated";
                CapacityDimension.TryCreate(CapacityUnit.Players, CapacityScope.Node, cls, out CapacityDimension dim);
                var limits = new List<CapacityLimit>();
                int n = r.Next(7);
                for (int k = 0; k < n; k++)
                    limits.Add(RandomLimit(r, "test-class-8c-dedicated"));
                double configured = Number(r);
                double margin = Pick(r, Margins);
                CapacityDecision d = CapacityGovernor.Decide(dim, configured, limits, margin);
                double expect = Oracle(dim, configured, limits, margin, out bool valid);
                string ctx = "case " + i.ToString(CultureInfo.InvariantCulture) + " configured=" + configured.ToString("R", CultureInfo.InvariantCulture) + " margin=" + margin.ToString("R", CultureInfo.InvariantCulture) + " class='" + cls + "' limits=" + string.Join(" | ", limits);
                Assert.IsFalse(double.IsNaN(d.Effective) || double.IsInfinity(d.Effective), "effective not finite: " + ctx);
                Assert.GreaterOrEqual(d.Effective, 0, ctx);
                Assert.AreEqual(Math.Floor(d.Effective), d.Effective, ctx);
                Assert.AreEqual(expect, d.Effective, ctx);
                if (valid)
                    validReportCases++;
                else
                    Assert.LessOrEqual(d.Effective, 16, "without a valid same-class validated report the effective value may never exceed the placeholder: " + ctx);
                if (d.Effective > 16)
                    aboveCases++;
                if (Finite(configured) && configured >= 0)
                    Assert.LessOrEqual(d.Effective, Math.Floor(configured), "never above the configured number: " + ctx);
                Assert.GreaterOrEqual(d.EffectiveInt, 0);
                Assert.LessOrEqual(d.EffectiveInt, int.MaxValue);
            }
            TestContext.WriteLine("cases with a valid report: " + validReportCases + ", cases above the placeholder: " + aboveCases);
            Assert.Greater(validReportCases, 1000, "the fuzz must exercise the report path");
            Assert.Greater(aboveCases, 100, "the fuzz must exercise values above the placeholder, otherwise it proves nothing");
        }

        [Test]
        public void Verify_Governor_Fuzz_AddingOrReorderingLoweringLimitsNeverRaises()
        {
            var r = new Random(Seed + 1);
            TestContext.WriteLine("seed " + (Seed + 1));
            const string cls = "test-class-8c-dedicated";
            CapacityDimension dim = CapacityKit.PlayersNode(cls);
            for (int i = 0; i < 50000; i++)
            {
                var limits = new List<CapacityLimit>();
                int n = r.Next(5);
                for (int k = 0; k < n; k++)
                    limits.Add(RandomLimit(r, cls));
                double configured = Number(r);
                double margin = Pick(r, Margins);
                double before = CapacityGovernor.Effective(dim, configured, limits, margin);
                // extra operator / live / placeholder limit: can only lower
                foreach (CapacitySource s in new[] { CapacitySource.Operator, CapacitySource.Live, CapacitySource.Placeholder })
                {
                    var more = new List<CapacityLimit>(limits) { new CapacityLimit(dim, Number(r), s, r.Next(2) == 0, "rep-1", "t", "t") };
                    double after = CapacityGovernor.Effective(dim, configured, more, margin);
                    Assert.LessOrEqual(after, before, "an extra " + s + " limit raised the effective value (configured " + configured + ", margin " + margin + ")");
                }
                // order independence
                var shuffled = new List<CapacityLimit>(limits);
                for (int k = shuffled.Count - 1; k > 0; k--)
                {
                    int j = r.Next(k + 1);
                    CapacityLimit t = shuffled[k];
                    shuffled[k] = shuffled[j];
                    shuffled[j] = t;
                }
                Assert.AreEqual(before, CapacityGovernor.Effective(dim, configured, shuffled, margin), "the order of the limits changed the result");
            }
        }

        [Test]
        public void Verify_Governor_AnInvalidReportLimitInAnyOfItsWaysChangesNothing()
        {
            const string cls = "test-class-8c-dedicated";
            CapacityDimension dim = CapacityKit.PlayersNode(cls);
            double baseline = CapacityGovernor.Effective(dim, 1000, new CapacityLimit[0], 0.2);
            Assert.AreEqual(16, baseline);
            var bad = new List<CapacityLimit>
            {
                CapacityKit.ReportLimit(500, cls, validated: false),                                  // not validated
                CapacityKit.ReportLimit(500, "another-class"),                                       // another machine class
                CapacityKit.ReportLimit(500, ""),                                                    // no class at all
                CapacityKit.ReportLimit(500, cls, true, reportId: ""),                               // names no report
                CapacityKit.ReportLimit(double.NaN),
                CapacityKit.ReportLimit(double.PositiveInfinity),
                CapacityKit.ReportLimit(-5),
                new CapacityLimit(new CapacityDimension(CapacityUnit.Players, CapacityScope.Hub, cls), 500, CapacitySource.Report, true, "rep-1", "t", "t"),   // hub scope for a node dimension
                new CapacityLimit(new CapacityDimension(CapacityUnit.Runs, CapacityScope.Node, cls), 500, CapacitySource.Report, true, "rep-1", "t", "t"),    // another unit
                new CapacityLimit(new CapacityDimension(CapacityUnit.Connections, CapacityScope.Node, cls), 500, CapacitySource.Report, true, "rep-1", "t", "t"),
                new CapacityLimit(CapacityKit.PlayersNode(cls), 500, CapacitySource.Operator, true, "rep-1", "t", "t"),                                          // an operator limit never raises
                new CapacityLimit(CapacityKit.PlayersNode(cls), 500, CapacitySource.Live, true, "rep-1", "t", "t"),
                new CapacityLimit(CapacityKit.PlayersNode(cls), 500, CapacitySource.Placeholder, true, "rep-1", "t", "t"),
            };
            foreach (CapacityLimit l in bad)
                Assert.AreEqual(baseline, CapacityGovernor.Effective(dim, 1000, new[] { l }, 0.2), "a limit that must be ignored raised the effective value: " + l);
            Assert.AreEqual(baseline, CapacityGovernor.Effective(dim, 1000, bad, 0.2), "all of them together");
            // with no target class at all, even a perfect report limit must not apply
            Assert.AreEqual(16, CapacityGovernor.Effective(new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, ""), 1000, new[] { CapacityKit.ReportLimit(500, "") }, 0.2));
            // sanity: a good one DOES raise (so the cases above are not vacuous)
            Assert.AreEqual(400, CapacityGovernor.Effective(dim, 1000, new[] { CapacityKit.ReportLimit(500, cls) }, 0.2));
        }

        [Test]
        public void Verify_Governor_MarginsAndHugeNumbers_NeverOverflowOrExceedTheTerms()
        {
            const string cls = "test-class-8c-dedicated";
            CapacityDimension dim = CapacityKit.PlayersNode(cls);
            foreach (double m in Margins)
            {
                foreach (double v in new[] { 1.0, 40.0, 2147483647.0, 4294967296.0, 1e300, double.MaxValue, double.Epsilon, 1e-310 })
                {
                    CapacityDecision d = CapacityGovernor.Decide(dim, double.PositiveInfinity, new[] { CapacityKit.ReportLimit(v, cls) }, m);
                    Assert.IsFalse(double.IsNaN(d.Effective) || double.IsInfinity(d.Effective), "margin " + m + " value " + v);
                    Assert.LessOrEqual(d.Effective, v, "never above the measured number: margin " + m + " value " + v);
                    Assert.LessOrEqual(d.Effective, v * (1.0 - CapacityGovernor.ClampMargin(m)) + 0.0, "margin " + m + " value " + v);
                    Assert.GreaterOrEqual(d.EffectiveInt, 0);
                }
            }
            // a margin of 1 (or more) leaves nothing
            Assert.AreEqual(0, CapacityGovernor.Effective(dim, 100, new[] { CapacityKit.ReportLimit(500, cls) }, 1));
            Assert.AreEqual(0, CapacityGovernor.Effective(dim, 100, new[] { CapacityKit.ReportLimit(500, cls) }, 7));
            // a tiny, negative or NaN margin is raised to the minimum (never "no margin")
            Assert.AreEqual(475, CapacityGovernor.Effective(dim, 1000, new[] { CapacityKit.ReportLimit(500, cls) }, 0));
            Assert.AreEqual(475, CapacityGovernor.Effective(dim, 1000, new[] { CapacityKit.ReportLimit(500, cls) }, -3));
            Assert.AreEqual(400, CapacityGovernor.Effective(dim, 1000, new[] { CapacityKit.ReportLimit(500, cls) }, double.NaN));
            // +/- infinity as a margin: -inf -> minimum margin, +inf -> everything
            Assert.AreEqual(475, CapacityGovernor.Effective(dim, 1000, new[] { CapacityKit.ReportLimit(500, cls) }, double.NegativeInfinity));
            Assert.AreEqual(0, CapacityGovernor.Effective(dim, 1000, new[] { CapacityKit.ReportLimit(500, cls) }, double.PositiveInfinity));
            // EffectiveInt clamps the int range
            Assert.AreEqual(int.MaxValue, CapacityGovernor.Decide(dim, double.PositiveInfinity, new[] { CapacityKit.ReportLimit(1e300, cls) }, 0.2).EffectiveInt);
        }

        [Test]
        public void Verify_Governor_AnUnknownDimensionIsLeftAloneAndNeverTurnsUnlimitedIntoZero()
        {
            // doc of CapacityDecision / Decide: "the configured number is passed through unchanged" for a dimension the governor does not know.
            var hub = new CapacityDimension(CapacityUnit.Connections, CapacityScope.Hub, "test-class-8c-dedicated");
            Assert.AreEqual(500, CapacityGovernor.Effective(hub, 500, null, 0.2));
            // "not configured" / "unlimited" must not become ZERO (a caller that uses this number as a cap would refuse every connection)
            CapacityDecision unlimited = CapacityGovernor.Decide(hub, double.PositiveInfinity, null, 0.2);
            CapacityDecision unset = CapacityGovernor.Decide(hub, double.NaN, null, 0.2);
            Assert.AreEqual(CapacityBasis.Unknown, unlimited.Binding);
            Assert.AreNotEqual(0, unlimited.Effective, "an unlimited configured value for an unknown dimension became 0 (documented as passed through unchanged)");
            Assert.AreNotEqual(0, unset.Effective, "an unset value for an unknown dimension became 0 (documented as passed through unchanged)");
        }

        [Test]
        public void Verify_Governor_EvaluateWarnsAboutAndIgnoresEveryUnknownOrForeignThing()
        {
            const string cls = "test-class-8c-dedicated";
            var limits = new List<CapacityLimit>
            {
                new CapacityLimit(new CapacityDimension(CapacityUnit.Connections, CapacityScope.Hub, cls), 9999, CapacitySource.Report, true, "rep-1", "t", "t"),
                new CapacityLimit(new CapacityDimension(CapacityUnit.Players, CapacityScope.Hub, cls), 9999, CapacitySource.Report, true, "rep-1", "t", "t"),
                new CapacityLimit(new CapacityDimension(CapacityUnit.Players, CapacityScope.Run, cls), 9999, CapacitySource.Report, true, "rep-1", "t", "t"),
                new CapacityLimit(new CapacityDimension(CapacityUnit.BytesPerSecond, CapacityScope.Node, cls), 9999, CapacitySource.Report, true, "rep-1", "t", "t"),
            };
            var cfg = new List<ConfiguredCapacity> { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, 1000), new ConfiguredCapacity(CapacityUnit.Runs, CapacityScope.Node, 50), new ConfiguredCapacity(CapacityUnit.Queue, CapacityScope.Node, 50) };
            CapacityEvaluation e = CapacityGovernor.Evaluate(cls, cfg, limits, 0.2);
            Assert.AreEqual(16, e.Effective(CapacityUnit.Players, CapacityScope.Node));
            Assert.AreEqual(1, e.Effective(CapacityUnit.Runs, CapacityScope.Node));
            Assert.AreEqual(0, e.Effective(CapacityUnit.Queue, CapacityScope.Node));
            Assert.Greater(e.Warnings.Count, 0);
            // a malformed target class: nothing is evaluated, nothing is raised
            CapacityEvaluation bad = CapacityGovernor.Evaluate("bad\nclass", cfg, limits, 0.2);
            Assert.AreEqual(0, bad.Decisions.Count);
        }

        // ------------------------------------------------------------------------------------------------ live guard

        [Test]
        public void Verify_LiveGuard_Fuzz_TheFactorAndTheLimitCanOnlyGoDown()
        {
            var r = new Random(Seed + 2);
            TestContext.WriteLine("seed " + (Seed + 2));
            const string cls = "test-class-8c-dedicated";
            CapacityDimension dim = CapacityKit.PlayersNode(cls);
            for (int i = 0; i < 40000; i++)
            {
                var verdicts = new List<LoadSloVerdict>();
                int n = r.Next(6);
                for (int k = 0; k < n; k++)
                    verdicts.Add(r.Next(10) == 0 ? null : new LoadSloVerdict(r.Next(5) == 0 ? "capacity_validated" : r.Next(7) == 0 ? "" : "obj" + r.Next(3).ToString(CultureInfo.InvariantCulture), (LoadVerdictOutcome)r.Next(3), r.NextDouble()));
                double cur = r.Next(4) == 0 ? Pick(r, Specials) : r.NextDouble() * 1.5;
                LiveGuardResult g = LiveGuard.Evaluate(verdicts, cur, null);
                double input = double.IsNaN(cur) || cur > 1 ? 1.0 : cur < 0 ? 0 : cur;
                Assert.LessOrEqual(g.Factor, input, "factor went up: input " + cur);
                Assert.GreaterOrEqual(g.Factor, 0);
                // a clean reading never restores anything: with the ratchet fed back, the factor is non-increasing
                LiveGuardResult clean = LiveGuard.Evaluate(new List<LoadSloVerdict>(), g.Factor, null);
                Assert.LessOrEqual(clean.Factor, g.Factor);
                double eff = r.Next(200) + r.NextDouble();
                Assert.LessOrEqual(LiveGuard.Apply(eff, g), eff);
                CapacityDecision dec = CapacityGovernor.Decide(dim, 1000, new[] { CapacityKit.ReportLimit(500, cls) }, 0.2);
                CapacityLimit live = LiveGuard.ToLimit(dec, g, "t");
                if (live != null)
                {
                    Assert.LessOrEqual(live.Value, dec.Effective);
                    Assert.AreEqual(CapacitySource.Live, live.Source);
                    double after = CapacityGovernor.Effective(dim, 1000, new[] { CapacityKit.ReportLimit(500, cls), live }, 0.2);
                    Assert.LessOrEqual(after, dec.Effective);
                }
            }
            // the capacity objective is never fed back
#pragma warning disable CS0618 // the obsolete one-shot overload, checked on purpose
            LiveGuardResult ignored = LiveGuard.Evaluate(new[] { new LoadSloVerdict("capacity_validated", LoadVerdictOutcome.Fail) });
#pragma warning restore CS0618
            Assert.IsFalse(ignored.Breached);
        }
    }
}
#endif
