#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Capacity;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class CapacityGovernorTests
    {
        private static readonly CapacityDimension Players = CapacityKit.PlayersNode();

        private static double E(double configured, IReadOnlyList<CapacityLimit> limits, double margin = 0.2) => CapacityGovernor.Effective(Players, configured, limits, margin);

        private static readonly IReadOnlyList<CapacityLimit> None = new CapacityLimit[0];

        // ------------------------------------------------------------------------------------------------ worked examples

        [Test]
        public void WithoutAReportTheEffectiveValueNeverExceedsThePlaceholder()
        {
            Assert.AreEqual(16, E(32, None));
            Assert.AreEqual(16, E(16, None));
            Assert.AreEqual(8, E(8, None), "clamp-only: it keeps a lower configured value");
            Assert.AreEqual(16, E(double.NaN, None), "nothing configured: the ceiling");
            Assert.AreEqual(16, E(double.PositiveInfinity, None));
            Assert.AreEqual(0, E(-4, None));
            Assert.AreEqual(0, E(double.NegativeInfinity, None));
            Assert.AreEqual(16, E(1e300, null), "null limits are no limits");
        }

        [Test]
        public void TheOtherPlaceholdersAreHonoured()
        {
            var runs = new CapacityDimension(CapacityUnit.Runs, CapacityScope.Node, CapacityKit.Class);
            var queue = new CapacityDimension(CapacityUnit.Queue, CapacityScope.Node, CapacityKit.Class);
            Assert.AreEqual(1, CapacityGovernor.Effective(runs, 10, None, 0.2));
            Assert.AreEqual(0, CapacityGovernor.Effective(queue, 10, None, 0.2));
        }

        [Test]
        public void AValidReportMayRaiseAboveThePlaceholderButNeverAboveTheValueLessTheMargin()
        {
            IReadOnlyList<CapacityLimit> l = new[] { CapacityKit.ReportLimit(40) };
            Assert.AreEqual(32, E(64, l), "40 x (1 - 0.2)");
            Assert.AreEqual(20, E(20, l), "never above the configured value");
            Assert.AreEqual(36, E(64, l, 0.1));
            Assert.AreEqual(10, E(64, l, 0.75), "a bigger margin lowers it (0.75 is exact in binary)");
            Assert.That(E(64, l, 0.8), Is.InRange(7, 8), "a decimal margin may round the product one whole place DOWN (binary floating point), never up");
            Assert.AreEqual(0, E(64, l, 1.0));
            Assert.AreEqual(0, E(64, l, 5.0), "a margin above 1 is clamped to 1");
        }

        [Test]
        public void AValidReportCanAlsoLowerBelowThePlaceholder()
        {
            Assert.AreEqual(8, E(32, new[] { CapacityKit.ReportLimit(10) }), "10 x 0.8");
            Assert.AreEqual(8, E(16, new[] { CapacityKit.ReportLimit(10) }));
        }

        [Test]
        public void ALowerBoundGivesAtMostTheMeasuredValueLessTheMargin_AKnownBoundTheSame()
        {
            Assert.AreEqual(16, E(100, new[] { CapacityKit.ReportLimit(20, bound: BoundKind.Lower) }));
            Assert.AreEqual(16, E(100, new[] { CapacityKit.ReportLimit(20, bound: BoundKind.Known) }));
            CapacityDecision d = CapacityGovernor.Decide(Players, 100, new[] { CapacityKit.ReportLimit(20, bound: BoundKind.Lower) }, 0.2);
            Assert.AreEqual(BoundKind.Lower, d.ValidatedBound);
            Assert.AreEqual(CapacityBasis.Report, d.Binding);
            Assert.IsTrue(d.Validated);
            StringAssert.Contains("lower bound", d.Why);
        }

        [Test]
        public void AnInvalidOrUnvalidatedOrOtherClassReportChangesNothing()
        {
            Assert.AreEqual(16, E(64, new[] { CapacityKit.ReportLimit(1000, validated: false) }));
            Assert.AreEqual(16, E(64, new[] { CapacityKit.ReportLimit(1000, cls: "other-class") }));
            Assert.AreEqual(16, E(64, new[] { CapacityKit.ReportLimit(1000, reportId: "") }), "a report limit that names no report");
            Assert.AreEqual(16, E(64, new[] { CapacityKit.ReportLimit(10, cls: "other-class") }), "an other-class report does not even LOWER");
            var noClass = new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, "");
            Assert.AreEqual(16, CapacityGovernor.Effective(noClass, 64, new[] { new CapacityLimit(noClass, 1000, CapacitySource.Report, true, "r", "", "") }, 0.2), "no target class: no report can apply");
        }

        [Test]
        public void OperatorAndLiveAndPlaceholderLimitsCanOnlyLower()
        {
            var op = new CapacityLimit(Players, 4, CapacitySource.Operator, false, "", "", "");
            var opHigh = new CapacityLimit(Players, 500, CapacitySource.Operator, false, "", "", "");
            var live = new CapacityLimit(Players, 7, CapacitySource.Live, false, "", "", "");
            var ph = new CapacityLimit(Players, 500, CapacitySource.Placeholder, false, "", "", "");
            Assert.AreEqual(4, E(64, new[] { op }));
            Assert.AreEqual(16, E(64, new[] { opHigh, ph }), "a high operator or placeholder limit raises nothing");
            Assert.AreEqual(7, E(64, new[] { live }));
            Assert.AreEqual(4, E(64, new[] { op, live }));
            Assert.AreEqual(4, E(64, new[] { CapacityKit.ReportLimit(1000), op }), "an operator limit lowers a validated one too");
            CapacityDecision d = CapacityGovernor.Decide(Players, 64, new[] { op, live }, 0.2);
            Assert.AreEqual(CapacityBasis.Operator, d.Binding);
            Assert.AreEqual(4, d.OperatorLimit);
            Assert.AreEqual(7, d.LiveLimit);
        }

        [Test]
        public void AnOperatorLimitForAnotherClassIsIgnoredButOneWithoutAClassApplies()
        {
            Assert.AreEqual(16, E(64, new[] { new CapacityLimit(CapacityKit.PlayersNode("other"), 2, CapacitySource.Operator, false, "", "", "") }));
            Assert.AreEqual(2, E(64, new[] { new CapacityLimit(CapacityKit.PlayersNode(""), 2, CapacitySource.Operator, false, "", "", "") }));
        }

        [Test]
        public void CountUnitsAreRoundedDown()
        {
            Assert.AreEqual(12, E(64, new[] { CapacityKit.ReportLimit(15.9) }), "15.9 x 0.8 = 12.72");
            Assert.AreEqual(3, E(3.99, None));
            var bps = new CapacityDimension(CapacityUnit.BytesPerSecond, CapacityScope.Node, CapacityKit.Class);
            Assert.IsFalse(CapacityPlaceholders.IsKnown(bps.Unit, bps.Scope));
            Assert.AreEqual(3.5, CapacityGovernor.Effective(bps, 3.5, None, 0.2), "an unknown dimension passes the configured value through");
            Assert.AreEqual(CapacityBasis.Unknown, CapacityGovernor.Decide(bps, 3.5, None, 0.2).Binding);
        }

        [Test]
        public void TheMarginIsClampedAndNaNMeansTheDefault()
        {
            Assert.AreEqual(CapacityGovernor.DefaultMarginFraction, CapacityGovernor.ClampMargin(double.NaN));
            Assert.AreEqual(CapacityGovernor.MinMarginFraction, CapacityGovernor.ClampMargin(0));
            Assert.AreEqual(CapacityGovernor.MinMarginFraction, CapacityGovernor.ClampMargin(-3));
            Assert.AreEqual(1, CapacityGovernor.ClampMargin(7));
            Assert.AreEqual(0.3, CapacityGovernor.ClampMargin(0.3));
            Assert.AreEqual(0.2, CapacityGovernor.DefaultMarginFraction);
            Assert.AreEqual(0.05, CapacityGovernor.MinMarginFraction);
            Assert.AreEqual(38, E(64, new[] { CapacityKit.ReportLimit(40) }, 0), "40 x (1 - 0.05): a zero margin is raised to the minimum");
        }

        [Test]
        public void UnusableLimitValuesAreIgnoredWithAWarning()
        {
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1 })
            {
                CapacityDecision d = CapacityGovernor.Decide(Players, 64, new[] { CapacityKit.ReportLimit(bad) }, 0.2);
                Assert.AreEqual(16, d.Effective, "bad value " + bad);
                Assert.IsNotEmpty(d.Warnings);
            }
        }

        [Test]
        public void TheDecisionSaysWhy()
        {
            CapacityDecision placeholder = CapacityGovernor.Decide(Players, 64, None, 0.2);
            Assert.AreEqual(CapacityBasis.Placeholder, placeholder.Binding);
            StringAssert.Contains("placeholder", placeholder.Why);
            StringAssert.Contains("not a measurement", placeholder.Why);
            Assert.IsFalse(placeholder.Validated);
            CapacityDecision configured = CapacityGovernor.Decide(Players, 8, None, 0.2);
            Assert.AreEqual(CapacityBasis.Configured, configured.Binding);
            CapacityDecision report = CapacityGovernor.Decide(Players, 64, new[] { CapacityKit.ReportLimit(40, reportId: "rep-9") }, 0.2);
            StringAssert.Contains("rep-9", report.Why);
            StringAssert.Contains("20 %", report.Why);
            Assert.AreEqual(40, report.ValidatedLimit);
            Assert.AreEqual("rep-9", report.ReportId);
        }

        [Test]
        public void WhenSeveralValidReportLimitsApplyTheLowestWins()
        {
            Assert.AreEqual(8, E(64, new[] { CapacityKit.ReportLimit(40, reportId: "a"), CapacityKit.ReportLimit(10, reportId: "b") }));
            Assert.AreEqual(8, E(64, new[] { CapacityKit.ReportLimit(10, reportId: "b"), CapacityKit.ReportLimit(40, reportId: "a") }));
        }

        // ------------------------------------------------------------------------------------------------ Evaluate (all dimensions, warnings)

        [Test]
        public void EvaluateCoversEveryKnownDimension_AndIgnoresTheUnknownWithAWarning()
        {
            var configured = new[]
            {
                new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, 64),
                new ConfiguredCapacity(CapacityUnit.Runs, CapacityScope.Node, 4),
                new ConfiguredCapacity(CapacityUnit.Connections, CapacityScope.Hub, 5000),
            };
            var limits = new[]
            {
                CapacityKit.ReportLimit(40),
                new CapacityLimit(new CapacityDimension(CapacityUnit.Connections, CapacityScope.Hub, CapacityKit.Class), 1, CapacitySource.Operator, false, "", "", ""),
            };
            CapacityEvaluation ev = CapacityGovernor.Evaluate(CapacityKit.Class, configured, limits, 0.2);
            Assert.AreEqual(3, ev.Decisions.Count);
            Assert.AreEqual(32, ev.Effective(CapacityUnit.Players, CapacityScope.Node));
            Assert.AreEqual(1, ev.Effective(CapacityUnit.Runs, CapacityScope.Node));
            Assert.AreEqual(0, ev.Effective(CapacityUnit.Queue, CapacityScope.Node));
            Assert.IsTrue(double.IsNaN(ev.Effective(CapacityUnit.Connections, CapacityScope.Hub)));
            Assert.AreEqual(2, ev.Warnings.Count(w => w.Contains("unknown dimension")), string.Join(" | ", ev.Warnings));
        }

        [Test]
        public void EvaluateWithNothingGivenIsTheCeilings_AndAnInvalidClassEvaluatesNothing()
        {
            CapacityEvaluation ev = CapacityGovernor.Evaluate(CapacityKit.Class, null, null, double.NaN);
            Assert.AreEqual(16, ev.Effective(CapacityUnit.Players, CapacityScope.Node));
            Assert.AreEqual(0, CapacityGovernor.Evaluate("bad\nclass", null, null, 0.2).Decisions.Count);
            Assert.AreEqual(16, CapacityGovernor.Evaluate(null, null, null, 0.2).Effective(CapacityUnit.Players, CapacityScope.Node));
        }

        [Test]
        public void ALimitOfAnotherClassWarnsInTheEvaluation()
        {
            CapacityEvaluation ev = CapacityGovernor.Evaluate(CapacityKit.Class, null, new[] { CapacityKit.ReportLimit(1000, cls: "other-class") }, 0.2);
            Assert.AreEqual(16, ev.Effective(CapacityUnit.Players, CapacityScope.Node));
            Assert.IsTrue(ev.Warnings.Any(w => w.Contains("another machine class")));
        }

        // ------------------------------------------------------------------------------------------------ property tests (seeded, many cases)

        private static readonly double[] Interesting = { 0, 1, 2, 7, 15, 16, 17, 20, 31.5, 64, 1000, 1e9, 1e300, double.MaxValue, double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1, -1e300, 0.5, 1e-300 };

        private static double RandValue(Random r)
        {
            switch (r.Next(4))
            {
                case 0: return Interesting[r.Next(Interesting.Length)];
                case 1: return r.Next(0, 200);
                case 2: return r.NextDouble() * 100;
                default: return Math.Pow(10, r.Next(-5, 300)) * (r.Next(8) == 0 ? -1 : 1);
            }
        }

        private static CapacityDimension RandDim(Random r)
        {
            CapacityUnit[] units = { CapacityUnit.Players, CapacityUnit.Runs, CapacityUnit.Queue, CapacityUnit.Players, CapacityUnit.Connections };
            CapacityScope[] scopes = { CapacityScope.Node, CapacityScope.Node, CapacityScope.Hub, CapacityScope.Run };
            string[] classes = { CapacityKit.Class, CapacityKit.Class, "other-class", "" };
            return new CapacityDimension(units[r.Next(units.Length)], r.Next(5) == 0 ? scopes[r.Next(scopes.Length)] : CapacityScope.Node, classes[r.Next(classes.Length)]);
        }

        private static List<CapacityLimit> RandLimits(Random r, CapacityDimension target)
        {
            var list = new List<CapacityLimit>();
            int n = r.Next(0, 6);
            for (int i = 0; i < n; i++)
            {
                CapacityDimension d = r.Next(3) == 0 ? RandDim(r) : new CapacityDimension(target.Unit, target.Scope, r.Next(4) == 0 ? "other-class" : target.Class);
                var src = (CapacitySource)r.Next(4);
                list.Add(new CapacityLimit(d, RandValue(r), src, r.Next(3) != 0, r.Next(5) == 0 ? "" : "rep-" + r.Next(3), "", "", (BoundKind)r.Next(2)));
            }
            if (r.Next(10) == 0)
                list.Add(null);
            return list;
        }

        private static bool Applies(CapacityLimit l, CapacityDimension d) =>
            l != null && l.Source == CapacitySource.Report && l.Validated && !string.IsNullOrEmpty(l.ReportId) && l.Dimension.Equals(d) && d.Class.Length > 0 && !double.IsNaN(l.Value) && !double.IsInfinity(l.Value) && l.Value >= 0;

        [Test]
        public void Property_EffectiveIsNeverAboveConfigured_NeverAboveThePlaceholderWithoutAValidAppliedReport_AndAlwaysASaneNumber()
        {
            var rnd = new Random(20261127);
            int raised = 0;
            for (int i = 0; i < 30000; i++)
            {
                CapacityDimension dim = RandDim(rnd);
                double cfg = RandValue(rnd);
                List<CapacityLimit> limits = RandLimits(rnd, dim);
                double margin = rnd.Next(6) == 0 ? RandValue(rnd) : rnd.NextDouble();
                CapacityDecision d = CapacityGovernor.Decide(dim, cfg, limits, margin);
                double eff = d.Effective;
                string ctx = "case " + i + " dim=" + dim + " cfg=" + cfg + " margin=" + margin + " limits=[" + string.Join("; ", limits.Select(l => l == null ? "null" : l.ToString())) + "] eff=" + eff;

                Assert.IsFalse(double.IsNaN(eff) || double.IsInfinity(eff), ctx);
                Assert.GreaterOrEqual(eff, 0, ctx);
                Assert.LessOrEqual(d.EffectiveInt, int.MaxValue);
                if (dim.IsCount)
                    Assert.AreEqual(Math.Floor(eff), eff, ctx);
                bool known = CapacityPlaceholders.TryGet(dim.Unit, dim.Scope, out double ph);
                double cfgClamped = double.IsNaN(cfg) ? double.PositiveInfinity : Math.Max(0, cfg);
                if (known)
                {
                    Assert.LessOrEqual(eff, cfgClamped, ctx); // clamp-only
                    bool anyReport = limits.Any(l => Applies(l, dim));
                    if (!anyReport)
                        Assert.LessOrEqual(eff, ph, ctx);
                    else if (eff > ph)
                        raised++;
                    Assert.AreEqual(anyReport, d.Validated, ctx);
                    // an operator or live limit that applies is never exceeded
                    foreach (CapacityLimit l in limits)
                        if (l != null && l.Source != CapacitySource.Report && l.Dimension.SameKind(dim) && (l.Dimension.Equals(dim) || l.Dimension.Class.Length == 0) && !double.IsNaN(l.Value) && !double.IsInfinity(l.Value) && l.Value >= 0)
                            Assert.LessOrEqual(eff, l.Value, ctx);
                    // every applicable valid report: eff <= value x (1 - clamped margin)
                    double m = CapacityGovernor.ClampMargin(margin);
                    foreach (CapacityLimit l in limits)
                        if (Applies(l, dim))
                            Assert.LessOrEqual(eff, l.Value * (1 - m) + 0.0, ctx);
                }
                else
                    Assert.AreEqual(CapacityBasis.Unknown, d.Binding, ctx);
            }
            Assert.Greater(raised, 100, "the generator must exercise the raising path (a valid applied report above the placeholder)");
        }

        [Test]
        public void Property_EffectiveIsMonotoneInTheLimit_AndAntitoneInTheMargin()
        {
            var rnd = new Random(31);
            for (int i = 0; i < 20000; i++)
            {
                double cfg = rnd.Next(4) == 0 ? double.NaN : rnd.Next(0, 300);
                double a = rnd.NextDouble() * 200, b = a + rnd.NextDouble() * 200;
                double m1 = rnd.NextDouble(), m2 = m1 + rnd.NextDouble() * (1 - m1);
                var extra = new List<CapacityLimit>();
                if (rnd.Next(3) == 0)
                    extra.Add(new CapacityLimit(Players, rnd.Next(0, 100), CapacitySource.Operator, false, "", "", ""));
                Func<double, List<CapacityLimit>> with = v => new List<CapacityLimit>(extra) { CapacityKit.ReportLimit(v) };
                double lo = E(cfg, with(a), m1), hi = E(cfg, with(b), m1);
                Assert.LessOrEqual(lo, hi, "monotone in the limit: " + a + " vs " + b + " cfg=" + cfg + " m=" + m1);
                double small = E(cfg, with(b), m1), big = E(cfg, with(b), m2);
                Assert.GreaterOrEqual(small, big, "antitone in the margin: " + m1 + " vs " + m2);
            }
        }

        [Test]
        public void Property_AnInvalidOrOtherClassReportChangesNothing()
        {
            var rnd = new Random(5);
            for (int i = 0; i < 10000; i++)
            {
                double cfg = RandValue(rnd);
                double margin = rnd.NextDouble();
                List<CapacityLimit> baseLimits = RandLimits(rnd, Players);
                double before = E(cfg, baseLimits, margin);
                var more = new List<CapacityLimit>(baseLimits);
                more.Add(CapacityKit.ReportLimit(RandValue(rnd), validated: false));
                more.Add(CapacityKit.ReportLimit(RandValue(rnd), cls: "yet-another-class"));
                more.Add(CapacityKit.ReportLimit(RandValue(rnd), reportId: ""));
                Assert.AreEqual(before, E(cfg, more, margin), "case " + i);
            }
        }

        [Test]
        public void Property_OperatorAndLiveLimitsNeverRaise()
        {
            var rnd = new Random(77);
            for (int i = 0; i < 10000; i++)
            {
                double cfg = RandValue(rnd);
                double margin = rnd.NextDouble();
                List<CapacityLimit> baseLimits = RandLimits(rnd, Players);
                double before = E(cfg, baseLimits, margin);
                var more = new List<CapacityLimit>(baseLimits)
                {
                    new CapacityLimit(Players, RandValue(rnd), (CapacitySource)rnd.Next(2, 4), true, "x", "", ""),
                    new CapacityLimit(Players, RandValue(rnd), CapacitySource.Placeholder, true, "x", "", ""),
                };
                Assert.LessOrEqual(E(cfg, more, margin), before, "case " + i);
            }
        }

        [Test]
        public void Property_IdempotentAndOrderIndependent()
        {
            var rnd = new Random(11);
            for (int i = 0; i < 10000; i++)
            {
                CapacityDimension dim = RandDim(rnd);
                double cfg = RandValue(rnd);
                double margin = rnd.NextDouble();
                List<CapacityLimit> limits = RandLimits(rnd, dim);
                double e1 = CapacityGovernor.Effective(dim, cfg, limits, margin);
                Assert.AreEqual(e1, CapacityGovernor.Effective(dim, e1, limits, margin), "idempotent: feeding the effective value back in changes nothing (case " + i + ")");
                Assert.AreEqual(e1, CapacityGovernor.Effective(dim, cfg, limits, margin), "pure: the same inputs give the same output");
                var shuffled = limits.OrderBy(_ => rnd.Next()).ToList();
                Assert.AreEqual(e1, CapacityGovernor.Effective(dim, cfg, shuffled, margin), "order of the limits does not matter (case " + i + ")");
            }
        }

        [Test]
        public void Property_EvaluateNeverThrows_AndEveryDecisionIsSane()
        {
            var rnd = new Random(1234);
            for (int i = 0; i < 5000; i++)
            {
                var configured = new List<ConfiguredCapacity>();
                for (int k = 0; k < rnd.Next(0, 5); k++)
                    configured.Add(rnd.Next(10) == 0 ? null : new ConfiguredCapacity((CapacityUnit)rnd.Next(5), (CapacityScope)rnd.Next(3), RandValue(rnd)));
                var limits = new List<CapacityLimit>();
                for (int k = 0; k < rnd.Next(0, 6); k++)
                    limits.Add(rnd.Next(10) == 0 ? null : new CapacityLimit(RandDim(rnd), RandValue(rnd), (CapacitySource)rnd.Next(4), rnd.Next(2) == 0, "r", "", ""));
                CapacityEvaluation ev = null;
                Assert.DoesNotThrow(() => ev = CapacityGovernor.Evaluate(rnd.Next(5) == 0 ? "" : CapacityKit.Class, configured, limits, RandValue(rnd)));
                foreach (CapacityDecision d in ev.Decisions)
                {
                    Assert.IsFalse(double.IsNaN(d.Effective) || double.IsInfinity(d.Effective) || d.Effective < 0);
                    Assert.IsNotEmpty(d.Why);
                }
                Assert.LessOrEqual(ev.Warnings.Count, 32);
            }
        }

        [Test]
        public void TheEffectiveIntIsClamped()
        {
            var bigDim = new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, CapacityKit.Class);
            CapacityDecision d = CapacityGovernor.Decide(bigDim, 1e300, new[] { CapacityKit.ReportLimit(double.MaxValue) }, 0.05);
            Assert.AreEqual(int.MaxValue, d.EffectiveInt);
            Assert.IsFalse(double.IsInfinity(d.Effective));
        }

        [Test]
        public void ANullDimensionIsAProgrammingError()
        {
            Assert.Throws<ArgumentNullException>(() => CapacityGovernor.Decide(null, 1, None, 0.2));
        }
    }
}
#endif
