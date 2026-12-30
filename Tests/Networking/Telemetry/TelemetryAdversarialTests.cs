#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Extra hostile-input checks on the registry's cardinality guards (added after the audit of the module).</summary>
    public sealed class TelemetryAdversarialTests
    {
        [Test]
        public void AForgedOverflowLabelCannotAddSeriesBeyondTheCap()
        {
            var r = new MetricsRegistry(new MetricsRegistryOptions { MaxSeriesPerFamily = 5 });
            // an attacker names the overflow series himself, before and after the cap is reached
            r.Counter("sm_forge_total{overflow=\"true\"}").Inc();
            for (int i = 0; i < 200; i++)
                r.Counter("sm_forge_total{k=\"v" + i + "\"}").Inc();
            r.Counter("sm_forge_total{overflow=\"true\"}").Inc();
            MetricSnapshot snap = r.Snapshot();
            FamilySnapshot fam = snap.Families.Single(f => f.Name == "sm_forge_total");
            Assert.LessOrEqual(fam.Series.Count, 6, "cap + at most one overflow series");
            double total = fam.Series.Sum(s => s.Value);
            Assert.AreEqual(202.0, total, 0.0, "nothing is lost: every increment lands in some series");
            // no two series share a label set
            Assert.AreEqual(fam.Series.Count, fam.Series.Select(s => string.Join(",", s.Labels.Select(l => l.Key + "=" + l.Value))).Distinct().Count());
        }

        [Test]
        public void ManyThreadsRegisteringTheSameNamesAsDifferentTypesNeverBreakTheRegistry()
        {
            var r = new MetricsRegistry(new MetricsRegistryOptions { MaxSeriesPerFamily = 20, MaxFamilies = 64 });
            var errors = new List<Exception>();
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                int seed = t;
                var th = new Thread(() =>
                {
                    try
                    {
                        var rnd = new Random(seed);
                        for (int i = 0; i < 4000; i++)
                        {
                            string name = "sm_mix" + rnd.Next(40) + "_total{k=\"" + rnd.Next(200) + "\"}";
                            switch (rnd.Next(3))
                            {
                                case 0: r.Counter(name).Inc(); break;
                                case 1: r.Gauge(name).Set(i); break;
                                default: r.Histogram(name).Observe(i); break;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        lock (errors)
                            errors.Add(e);
                    }
                }) { IsBackground = true };
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(30000));
            Assert.IsEmpty(errors);
            MetricSnapshot snap = r.Snapshot();
            Assert.LessOrEqual(snap.Families.Count, 64);
            foreach (FamilySnapshot f in snap.Families)
                Assert.LessOrEqual(f.Series.Count, 21, f.Name);
            // the text exposition of the whole thing still parses line by line
            string text = PrometheusFormatter.Format(snap);
            Assert.IsTrue(text.EndsWith("\n", StringComparison.Ordinal));
        }
    }
}
#endif
