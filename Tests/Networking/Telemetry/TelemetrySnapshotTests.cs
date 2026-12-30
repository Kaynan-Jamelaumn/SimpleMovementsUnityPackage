#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The frozen copy of the metrics (<see cref="MetricSnapshot"/>, <see cref="FamilySnapshot"/>, <see cref="SeriesSnapshot"/>) that the formatters, the status report and the SLO evaluator read.</summary>
    public class TelemetrySnapshotTests
    {
        private static KeyValuePair<string, string>[] L(params string[] kv)
        {
            var list = new List<KeyValuePair<string, string>>();
            for (int i = 0; i + 1 < kv.Length; i += 2)
                list.Add(new KeyValuePair<string, string>(kv[i], kv[i + 1]));
            return list.ToArray();
        }

        [Test]
        public void AHistogramSeriesNeedsOneMoreCountThanBounds()
        {
            Assert.Throws<ArgumentNullException>(() => SeriesSnapshot.ForHistogram(L(), null, new long[] { 1 }, 0));
            Assert.Throws<ArgumentException>(() => SeriesSnapshot.ForHistogram(L(), new[] { 1.0, 2.0 }, null, 0));
            Assert.Throws<ArgumentException>(() => SeriesSnapshot.ForHistogram(L(), new[] { 1.0, 2.0 }, new long[] { 1, 2 }, 0), "the +Inf bucket is missing");
            Assert.Throws<ArgumentException>(() => SeriesSnapshot.ForHistogram(L(), new[] { 1.0, 2.0 }, new long[] { 1, 2, 3, 4 }, 0), "one too many");
            SeriesSnapshot ok = SeriesSnapshot.ForHistogram(L(), new[] { 1.0, 2.0 }, new long[] { 1, 2, 3 }, 7.5);
            Assert.IsTrue(ok.IsHistogram);
            Assert.AreEqual(6, ok.Count);
            Assert.AreEqual(7.5, ok.Sum);
            Assert.IsFalse(SeriesSnapshot.ForValue(L(), 1).IsHistogram);
        }

        [Test]
        public void ANegativeBucketCountIsNeverAnObservation()
        {
            SeriesSnapshot s = SeriesSnapshot.ForHistogram(L(), new[] { 1.0 }, new long[] { -5, 3 }, 0);
            Assert.AreEqual(3, s.Count, "a corrupt negative count does not subtract from the total");
        }

        [Test]
        public void LabelsAreSortedByKeyWhateverTheOrderTheyWereGivenIn()
        {
            SeriesSnapshot s = SeriesSnapshot.ForValue(L("op", "save", "Zone", "x", "result", "ok", "a", "1"), 1);
            CollectionAssert.AreEqual(new[] { "Zone", "a", "op", "result" }, s.Labels.Select(l => l.Key).ToArray(), "ordinal order: upper case before lower case");
            Assert.AreEqual("save", s.LabelValue("op"));
            Assert.IsNull(s.LabelValue("missing"));
            Assert.IsNull(s.LabelValue("OP"), "label keys are case sensitive");
            Assert.AreEqual(0, SeriesSnapshot.ForValue(null, 1).Labels.Length);
        }

        [Test]
        public void MatchesIsAnExactTestOfEveryFilterPair_ExtraLabelsOnTheSeriesAreFine()
        {
            SeriesSnapshot s = SeriesSnapshot.ForValue(L("node", "a", "role", "city"), 1);
            Assert.IsTrue(s.Matches(null));
            Assert.IsTrue(s.Matches(L()));
            Assert.IsTrue(s.Matches(L("role", "city")));
            Assert.IsTrue(s.Matches(L("node", "a", "role", "city")));
            Assert.IsFalse(s.Matches(L("role", "dungeon")));
            Assert.IsFalse(s.Matches(L("role", "City")), "values are case sensitive");
            Assert.IsFalse(s.Matches(L("zone", "x")), "a label the series does not have never matches");
            Assert.IsFalse(s.Matches(L("role", "city", "zone", "x")));
            Assert.IsTrue(SeriesSnapshot.ForValue(L(), 1).Matches(null));
            Assert.IsFalse(SeriesSnapshot.ForValue(L(), 1).Matches(L("role", "city")));
        }

        [Test]
        public void FamiliesAreSortedByName_AndSeriesByTheirLabels()
        {
            var snap = new MetricSnapshot(1, 2, 3, new[]
            {
                new FamilySnapshot("sm_b", MetricKind.Counter, "", new[]
                {
                    SeriesSnapshot.ForValue(L("a", "2"), 1),
                    SeriesSnapshot.ForValue(L("a", "1", "b", "1"), 2),
                    SeriesSnapshot.ForValue(L("a", "1"), 3),
                    SeriesSnapshot.ForValue(L(), 4),
                }),
                new FamilySnapshot("sm_a", MetricKind.Gauge, "", new[] { SeriesSnapshot.ForValue(L(), 5) }),
                new FamilySnapshot("Sm_c", MetricKind.Gauge, "", new SeriesSnapshot[0]),
            });
            CollectionAssert.AreEqual(new[] { "Sm_c", "sm_a", "sm_b" }, snap.Families.Select(f => f.Name).ToArray(), "ordinal order");
            FamilySnapshot b = snap.Find("sm_b");
            CollectionAssert.AreEqual(new double[] { 4, 3, 2, 1 }, b.Series.Select(s => s.Value).ToArray(), "no labels first, then {a=1}, {a=1,b=1}, {a=2}");
            Assert.AreEqual(5, snap.SeriesCount);
            Assert.IsNull(snap.Find("sm_nope"));
            Assert.IsNull(snap.Find(null));
            Assert.AreEqual(1, snap.TakenAtMs);
            Assert.AreEqual(2, snap.UptimeMs);
            Assert.AreEqual(3, snap.UnixTimeMs);
        }

        [Test]
        public void ValueOfFindsTheSeriesWithExactlyTheseLabels()
        {
            var snap = new MetricSnapshot(0, 0, 0, new[]
            {
                new FamilySnapshot("sm_x", MetricKind.Counter, "", new[]
                {
                    SeriesSnapshot.ForValue(L(), 10),
                    SeriesSnapshot.ForValue(L("a", "1"), 20),
                    SeriesSnapshot.ForValue(L("a", "1", "b", "2"), 30),
                }),
            });
            Assert.AreEqual(10, snap.ValueOf("sm_x"));
            Assert.AreEqual(20, snap.ValueOf("sm_x", "a", "1"));
            Assert.AreEqual(30, snap.ValueOf("sm_x", "b", "2", "a", "1"), "the order of the pairs does not matter");
            Assert.IsTrue(double.IsNaN(snap.ValueOf("sm_x", "a", "2")));
            Assert.IsTrue(double.IsNaN(snap.ValueOf("sm_x", "b", "2")), "exactly these labels: {b=2} alone is no series");
            Assert.IsTrue(double.IsNaN(snap.ValueOf("sm_nope")));
            Assert.IsTrue(double.IsNaN(snap.ValueOf(null)));
        }

        [Test]
        public void AFamilyNeedsANameButNotHelpOrSeries()
        {
            Assert.Throws<ArgumentNullException>(() => new FamilySnapshot(null, MetricKind.Counter, "", new SeriesSnapshot[0]));
            var f = new FamilySnapshot("sm_x", MetricKind.Gauge, null, null);
            Assert.AreEqual("", f.Help);
            Assert.AreEqual(0, f.Series.Count);
            var snap = new MetricSnapshot(0, 0, 0, null);
            Assert.AreEqual(0, snap.Families.Count);
            Assert.AreEqual(0, snap.SeriesCount);
        }

        [Test]
        public void AnEmptySnapshotFormatsToNothing_AndANullOneToo()
        {
            Assert.AreEqual("", PrometheusFormatter.Format(MetricSnapshot.Empty));
            Assert.AreEqual("", PrometheusFormatter.Format(null));
            string json = JsonSnapshot.Format(MetricSnapshot.Empty);
            Assert.AreEqual(0, MiniJson.Parse(json).Get("families").Items.Count);
            Assert.AreEqual(json, JsonSnapshot.Format(null));
            Assert.IsFalse(MiniJson.Parse(json).Get("truncated").Bool);
        }

        [Test]
        public void SeriesAreIndependentOfTheArraysTheCallerHandedOver()
        {
            KeyValuePair<string, string>[] labels = L("b", "2", "a", "1");
            SeriesSnapshot s = SeriesSnapshot.ForValue(labels, 1);
            labels[0] = new KeyValuePair<string, string>("changed", "x");
            Assert.AreEqual("a", s.Labels[0].Key, "the public factories copy and sort the labels");
            Assert.AreEqual("1", s.LabelValue("a"));
            Assert.IsNull(s.LabelValue("changed"));
        }
    }
}
#endif
