// This file needs the Telemetry module as well as the anti-cheat module. The Unity assembly has both, so it always compiles there; the narrow container harnesses that
// compile only Networking/Core/Diagnostics + Networking/Core/AntiCheat leave SM_ACHEAT_TELEMETRY undefined and skip it (DEFINES="SM_ACHEAT_TELEMETRY" with the Telemetry folder added runs it).
#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_ACHEAT_TELEMETRY
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using GameNet.Diagnostics;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The anti-cheat metrics against the REAL registry and the REAL catalog (the telemetry module's): every name the engine and the aggregator register is in the catalog with the same type and the same
    /// label keys, the registry refuses nothing, and no label ever carries a subject, an account, an address or a node (the number of series does not grow with the number of players).
    /// </summary>
    public class AntiCheatTelemetryContractTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(40_000_000);

        private static string Family(string name)
        {
            int brace = name.IndexOf('{');
            return brace < 0 ? name : name.Substring(0, brace);
        }

        [Test]
        public void EveryAntiCheatMetric_IsInTheTelemetryCatalog_WithTheSameTypeAndLabelKeys()
        {
            foreach (AntiCheatMetricInfo mine in AntiCheatCatalog.Metrics)
            {
                GameNet.Telemetry.MetricInfo theirs = MetricCatalog.Default.Find(mine.Name);
                Assert.IsNotNull(theirs, mine.Name + " is missing from the telemetry catalog");
                Assert.AreEqual(mine.Type == "counter" ? MetricKind.Counter : MetricKind.Gauge, theirs.Kind, mine.Name);
                var a = new List<string>(mine.LabelKeys);
                var b = new List<string>(theirs.LabelKeys);
                a.Sort(StringComparer.Ordinal);
                b.Sort(StringComparer.Ordinal);
                CollectionAssert.AreEqual(b, a, mine.Name + ": label keys");
            }
            foreach (GameNet.Telemetry.MetricInfo theirs in MetricCatalog.Default.All)
            {
                if (!theirs.Name.StartsWith("sm_anticheat_", StringComparison.Ordinal))
                    continue;
                bool found = false;
                foreach (AntiCheatMetricInfo mine in AntiCheatCatalog.Metrics)
                    found |= mine.Name == theirs.Name;
                Assert.IsTrue(found, theirs.Name + " is in the telemetry catalog but the anti-cheat module does not publish it");
            }
        }

        private sealed class Wired
        {
            public MetricsRegistry Registry;
            public CatalogCheckedMetrics Checked;
            public AntiCheatEngine Engine;
            public AntiCheatAggregator Hub;
            public AcEnforcement Enf = new AcEnforcement();
            public AcSink Sink = new AcSink();
        }

        private Wired Wire(AntiCheatSettings s)
        {
            var w = new Wired();
            w.Registry = new MetricsRegistry();
            w.Checked = new CatalogCheckedMetrics(w.Registry);
            w.Engine = AcKit.Engine(clock, s, w.Enf, w.Sink, w.Checked);
            w.Hub = new AntiCheatAggregator(s, w.Enf, w.Sink, w.Checked, null, clock.Source, () => 1_700_000_000_000L + clock.NowMs, null, true);
            return w;
        }

        private void Exercise(AntiCheatEngine engine, string who, int n)
        {
            // every kind of event and every kind of decision
            engine.Report(new LoginEvent(who, "addr-" + who, 86_400L * 30, 11));
            for (int i = 0; i < n; i++)
            {
                clock.Advance(7_000);
                engine.Report(AcKit.Impossible(who, 11));
                engine.Report(AcKit.Possible(who, 11));
                engine.Report(new InputSampleEvent(who, i * 2, 3, 80, 11));
                engine.Report(new ViewClaimEvent(who, 350, 40, 11));
                engine.Report(new AimSampleEvent(who, 9000, 30, true, 50, 11));
                engine.Report(new ValueCreatedEvent("loot.mob", "gold", 10, who));
                engine.Report(new ValueBalanceEvent(who, "gold", 1000L + i * 1_000_000L));
                engine.Report(new TransferEvent(who, "other-" + (i % 3), "gold", 50));
                engine.Report(new InvalidRequestEvent(who, "x", InvalidRequestTier.Impossible, 99, 1, 11)); // skew
            }
        }

        [Test]
        public void TheRealRegistryAndCatalog_AcceptEveryMetricTheEngineAndTheHubPublish()
        {
            AntiCheatSettings s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxAutoBansPerHour = 1;
            s.NodeMaxAutoBansPerHour = 1;
            Wired w = Wire(s);
            Exercise(w.Engine, "p1", 200); // long enough for a kick and then (after the 10 minute subject cooldown) a ban
            Exercise(w.Engine, "p2", 200); // the second ban of the hour trips the breaker
            // the hub: a node that asks for more bans than its cap, a node that is rate limited, a bad node id
            for (int i = 0; i < 4; i++)
            {
                string who = "hub-" + i;
                for (int k = 0; k < 140; k++)
                {
                    clock.Advance(5_000);
                    w.Hub.Report("node-a", AcKit.Impossible(who, 100 + i));
                }
            }
            w.Hub.Report("", AcKit.Impossible("nobody", 1));

            // the run really reached the interesting metrics (a clean result for an idle engine would prove nothing)
            MetricSnapshot snap = w.Registry.Snapshot();
            Assert.Greater(snap.ValueOf("sm_anticheat_events_total", "detector", "invalid_request"), 100);
            Assert.Greater(snap.ValueOf("sm_anticheat_actions_total", "action", "kick", "detector", "invalid_request", "mode", "enforce"), 0);
            Assert.Greater(snap.ValueOf("sm_anticheat_actions_total", "action", "temp_ban", "detector", "invalid_request", "mode", "enforce"), 0);
            Assert.Greater(snap.ValueOf("sm_anticheat_breaker_trips_total"), 0, "the process cap was exceeded and the alarm counter moved");
            Assert.Greater(snap.ValueOf("sm_anticheat_node_trips_total"), 0, "a node exceeded its own cap");
            Assert.Greater(snap.ValueOf("sm_anticheat_version_skew_total"), 0);
            Assert.Greater(snap.ValueOf("sm_anticheat_evidence_written_total"), 0);
            Assert.Greater(snap.ValueOf("sm_anticheat_node_events_dropped_total", "reason", "bad_node"), 0);
            Assert.AreEqual(2.0, snap.ValueOf("sm_anticheat_mode"), "enforce with an enforcement attached");

            Assert.AreEqual(0, w.Checked.UnknownNames, string.Join("; ", w.Checked.Violations));
            Assert.AreEqual(0, w.Checked.UnknownLabels, string.Join("; ", w.Checked.Violations));
            Assert.AreEqual(0, w.Checked.KindMismatches, string.Join("; ", w.Checked.Violations));
            Assert.AreEqual(0, w.Checked.MalformedNames, string.Join("; ", w.Checked.Violations));
            Assert.AreEqual(0, w.Registry.RejectedNames);
            Assert.AreEqual(0, w.Registry.RejectedLabels, "no label key named a person, a connection or a node");
            Assert.AreEqual(0, w.Registry.SeriesOverflows);
            Assert.AreEqual(0, w.Registry.FamilyOverflows);
            Assert.AreEqual(0, w.Registry.InvalidValues);
            Assert.AreEqual(0, w.Engine.InternalErrors);
        }

        [Test]
        public void TheNumberOfSeries_DoesNotGrowWithThePlayers()
        {
            AntiCheatSettings s = AcKit.Settings(AntiCheatMode.Enforce);
            Wired w = Wire(s);
            Exercise(w.Engine, "warm", 40);
            int series = w.Registry.SeriesCount;
            int families = w.Registry.FamilyCount;
            for (int i = 0; i < 3000; i++)
                Exercise(w.Engine, "player-" + i, 2);
            for (int i = 0; i < 300; i++)
                w.Hub.Report("node-" + i, AcKit.Impossible("hub-player-" + i, i + 1));
            // series are created at registration time, from fixed enumerations: the hub adds its three drop-reason series and nothing else
            Assert.LessOrEqual(w.Registry.SeriesCount, series + 6, "series do not depend on how many subjects, accounts or nodes were seen");
            Assert.LessOrEqual(w.Registry.FamilyCount, families + 2);
            Assert.AreEqual(0, w.Registry.RejectedLabels);
        }

        [Test]
        public void TheMetricsText_IsTheSameUnderTurkishAndBrazilianCultures()
        {
            string Render()
            {
                clock = new AntiCheatClock(40_000_000);
                Wired w = Wire(AcKit.Settings(AntiCheatMode.Enforce));
                Exercise(w.Engine, "p", 12);
                // the real Prometheus text and JSON of the whole registry, restricted to the anti-cheat families (timestamps and uptime are not part of the comparison)
                var lines = new List<string>();
                foreach (FamilySnapshot fam in w.Registry.Snapshot().Families)
                    if (fam.Name.StartsWith("sm_anticheat_", StringComparison.Ordinal))
                        foreach (SeriesSnapshot ser in fam.Series)
                            lines.Add(fam.Name + "|" + NumberText.Prometheus(ser.Value) + "|" + NumberText.Json(ser.Value));
                lines.Sort(StringComparer.Ordinal);
                string text = PrometheusFormatter.Format(w.Registry.Snapshot());
                Assert.IsTrue(text.Contains("sm_anticheat_actions_total"), "the family is rendered");
                return string.Join("\n", lines);
            }
            string baseline = Render();
            foreach (string culture in new[] { "tr-TR", "pt-BR" })
                AcKit.WithCulture(culture, () => Assert.AreEqual(baseline, Render(), culture));
        }
    }
}
#endif
