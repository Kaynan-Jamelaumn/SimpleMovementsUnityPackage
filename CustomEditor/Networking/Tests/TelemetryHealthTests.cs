#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Liveness, readiness and the redacted status report.</summary>
    public class TelemetryHealthTests
    {
        private long now;

        private HealthModel Make(long staleMs = 30_000, long evalMs = 250)
        {
            now = 100_000;
            return new HealthModel(() => Interlocked.Read(ref now), staleMs, evalMs);
        }

        [Test]
        public void LivenessIsTrueUntilTheSamplerHasBeenSeenAndThenFollowsItsHeartbeat()
        {
            HealthModel h = Make(staleMs: 30_000);
            Assert.IsTrue(h.IsAlive, "no sampler at all: nothing to judge by");
            h.Beat();
            Assert.IsTrue(h.IsAlive);
            now += 29_000;
            Assert.IsTrue(h.IsAlive, "a late beat is still a beat");
            now += 2_000;
            Assert.IsFalse(h.IsAlive, "31 s without a beat: every thread of the process is starved or hung");
            h.Beat();
            Assert.IsTrue(h.IsAlive);
            now += 60_000;
            Assert.IsFalse(h.IsAlive);
            h.BeatsStopped();
            Assert.IsTrue(h.IsAlive, "a sampler that was stopped on purpose is not a hung process");
        }

        [Test]
        public void LivenessDoesNotDependOnReadiness()
        {
            HealthModel h = Make();
            h.SetCheck("database_reachable", false, "no_connection");
            h.SetDraining(true);
            Assert.IsFalse(h.Readiness().Ready);
            Assert.IsTrue(h.IsAlive, "a database blip must never make an orchestrator restart the process");
        }

        [Test]
        public void ReadyMeansNoFailingCheckAndNotDraining()
        {
            HealthModel h = Make(evalMs: 0);
            Assert.IsTrue(h.Readiness().Ready, "no checks: nothing is failing");
            h.SetCheck("server_key_loaded", true);
            h.SetCheck("database_reachable", false, "no_connection");
            h.SetCheck("hub_linked", true);
            ReadinessReport r = h.Readiness();
            Assert.IsFalse(r.Ready);
            Assert.AreEqual("database_reachable", r.FailingNames);
            CollectionAssert.AreEqual(new[] { "database_reachable", "hub_linked", "server_key_loaded" }, r.Checks.Select(c => c.Name).ToArray(), "sorted by name");
            Assert.AreEqual("no_connection", r.Checks.Single(c => c.Name == "database_reachable").Reason);
            h.SetCheck("database_reachable", true);
            Assert.IsTrue(h.Readiness().Ready);
            h.SetDraining(true);
            ReadinessReport d = h.Readiness();
            Assert.IsFalse(d.Ready);
            Assert.IsTrue(d.Draining);
            Assert.AreEqual("draining", d.FailingNames);
            h.SetDraining(false);
            Assert.IsTrue(h.Readiness().Ready);
            h.RemoveCheck("hub_linked");
            Assert.AreEqual(2, h.Readiness().Checks.Count);
        }

        [Test]
        public void APullCheckIsAskedAtMostOncePerInterval_AndAPushInvalidatesAtOnce()
        {
            HealthModel h = Make(evalMs: 250);
            int calls = 0;
            bool up = true;
            h.AddCheck("database_reachable", () =>
            {
                calls++;
                return HealthCheckResult.From(up, "no_connection");
            });
            for (int i = 0; i < 100; i++)
                Assert.IsTrue(h.Readiness().Ready);
            Assert.AreEqual(1, calls, "a probe flood does not hammer the check");
            up = false;
            now += 100;
            Assert.IsTrue(h.Readiness().Ready, "the answer is up to 250 ms old");
            now += 200;
            Assert.IsFalse(h.Readiness().Ready);
            Assert.AreEqual(2, calls);
            up = true;
            h.SetDraining(true); // any change is seen at once, without waiting for the interval
            Assert.IsFalse(h.Readiness().Ready);
            Assert.AreEqual(3, calls);
        }

        [Test]
        public void ACheckThatThrowsOrAnswersNothingIsAFailingCheck()
        {
            HealthModel h = Make(evalMs: 0);
            h.AddCheck("throws", () => throw new InvalidOperationException("connection string Password=hunter2 failed for bob@example.com at 10.1.2.3"));
            h.AddCheck("nothing", () => null);
            ReadinessReport r = h.Readiness();
            Assert.IsFalse(r.Ready);
            Assert.AreEqual("check_threw", r.Checks.Single(c => c.Name == "throws").Reason, "the exception text never reaches the report");
            Assert.AreEqual("no_answer", r.Checks.Single(c => c.Name == "nothing").Reason);
        }

        [Test]
        public void ReasonsAreCodes_AFreeTextReasonBecomesUnspecified()
        {
            Assert.AreEqual("no_connection", HealthCheckResult.Fail("no_connection").Reason);
            foreach (string bad in new[] { "no route to 10.1.2.3", "10.1.2.3", "Bob", "Password=x", "UPPER", "1starts_with_digit", "", null, new string('a', 41), "has-dash", "" + (char)0xFC + "n" + (char)0xEF, "a@b.c" })
                Assert.AreEqual("unspecified", HealthCheckResult.Fail(bad).Reason, bad);
            Assert.AreEqual("unspecified", HealthModel.SafeCode(null));
            Assert.IsTrue(HealthModel.IsCode("a"));
            Assert.IsTrue(HealthModel.IsCode(new string('a', 40)));
            Assert.IsFalse(HealthModel.IsCode(new string('a', 41)));
        }

        [Test]
        public void CheckNamesAreValidatedAndBounded()
        {
            HealthModel h = Make();
            foreach (string bad in new[] { "", null, "Has Space", "UPPER", "bob@example.com", "10.1.2.3", "1abc", "a-b", new string('a', 41) })
            {
                Assert.Throws<ArgumentException>(() => h.SetCheck(bad, true), "SetCheck " + bad);
                Assert.Throws<ArgumentException>(() => h.AddCheck(bad, () => HealthCheckResult.Healthy), "AddCheck " + bad);
            }
            Assert.Throws<ArgumentNullException>(() => h.AddCheck("ok_name", null));
            for (int i = 0; i < HealthModel.MaxChecks; i++)
                h.SetCheck("check_" + i, true);
            Assert.Throws<InvalidOperationException>(() => h.SetCheck("one_too_many", true));
            Assert.DoesNotThrow(() => h.SetCheck("check_3", false), "an existing name can be replaced");
            Assert.DoesNotThrow(() => h.RemoveCheck(null));
        }

        [Test]
        public void ASlowCheckIsNeverRunByTwoThreadsAtOnce_AndProbesDoNotPileUp()
        {
            // real clock: this is about threads
            var h = new HealthModel(null, 30_000, 50);
            int running = 0;
            int maxRunning = 0;
            int calls = 0;
            h.AddCheck("slow_check", () =>
            {
                int now1 = Interlocked.Increment(ref running);
                int seen;
                while ((seen = Volatile.Read(ref maxRunning)) < now1 && Interlocked.CompareExchange(ref maxRunning, now1, seen) != seen)
                {
                }
                Interlocked.Increment(ref calls);
                Thread.Sleep(120);
                Interlocked.Decrement(ref running);
                return HealthCheckResult.Healthy;
            });
            h.Readiness(); // the first answer exists
            var stop = new ManualResetEventSlim(false);
            long probes = 0;
            long notReady = 0;
            var threads = new List<Thread>();
            for (int t = 0; t < 12; t++)
            {
                var th = new Thread(() =>
                {
                    while (!stop.IsSet)
                    {
                        if (!h.Readiness().Ready)
                            Interlocked.Increment(ref notReady);
                        Interlocked.Increment(ref probes);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            Thread.Sleep(800);
            stop.Set();
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(10_000));
            Assert.AreEqual(1, maxRunning, "one evaluation at a time");
            Assert.AreEqual(0, Interlocked.Read(ref notReady));
            Assert.Greater(Interlocked.Read(ref probes), 1000, "the probes were answered from the previous result while one evaluation ran");
            Assert.LessOrEqual(calls, 10, "about one evaluation per interval and per 120 ms of work, not one per probe");
        }

        [Test]
        public void ConcurrentSettersAndReadersAreSafe()
        {
            var h = new HealthModel(null, 30_000, 0);
            var stop = new ManualResetEventSlim(false);
            var errors = new List<Exception>();
            var threads = new List<Thread>();
            for (int t = 0; t < 6; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    try
                    {
                        var rnd = new Random(id);
                        while (!stop.IsSet)
                        {
                            string name = "check_" + rnd.Next(10);
                            switch (rnd.Next(5))
                            {
                                case 0: h.SetCheck(name, rnd.Next(2) == 0, "no_connection"); break;
                                case 1: h.AddCheck(name, () => HealthCheckResult.From((Environment.TickCount & 1) == 0)); break;
                                case 2: h.RemoveCheck(name); break;
                                case 3: h.Beat(); break;
                                default: h.Readiness(); h.IsAlive.ToString(); break;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        lock (errors)
                            errors.Add(e);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            Thread.Sleep(500);
            stop.Set();
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(10_000));
            Assert.IsEmpty(errors);
        }

        [Test]
        public void PublishWritesReadinessAsGauges()
        {
            HealthModel h = Make(evalMs: 0);
            h.SetCheck("database_reachable", false, "no_connection");
            h.SetCheck("hub_linked", true);
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            h.Publish(r);
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_ready"));
            Assert.AreEqual(0, TelemetryTestKit.Value(r, "sm_health_check_ok", "check", "database_reachable"));
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_health_check_ok", "check", "hub_linked"));
            h.SetCheck("database_reachable", true);
            h.Publish(r);
            Assert.AreEqual(1, TelemetryTestKit.Value(r, "sm_ready"));
            Assert.DoesNotThrow(() => h.Publish(null));
            Assert.DoesNotThrow(() => h.Publish(NullMetrics.Instance));
        }

        // ---- the status report ----

        [Test]
        public void TheStatusReportMatchesTheGoldenJson()
        {
            HealthModel h = Make(evalMs: 0);
            h.SetCheck("database_reachable", false, "no_connection");
            h.SetCheck("server_key_loaded", true);
            var snap = new MetricSnapshot(5000, 90_000, 0, new[]
            {
                new FamilySnapshot("sm_process_cpu_ratio", MetricKind.Gauge, "", new[] { SeriesSnapshot.ForValue(null, 0.5) }),
                new FamilySnapshot("sm_process_threads", MetricKind.Gauge, "", new[] { SeriesSnapshot.ForValue(null, 31) }),
                new FamilySnapshot("sm_login_total", MetricKind.Counter, "", new[] { SeriesSnapshot.ForValue(new[] { new KeyValuePair<string, string>("result", "ok") }, 9) }),
            });
            StatusReport s = StatusReport.Build(h, snap, new StatusOptions { BuildId = "1.2.3-rc1", SloEvaluated = 7, SloFailing = new[] { "fenced_writes_zero" }, SloNoData = new[] { "db_up" } });
            Assert.AreEqual(
                "{\"schema\":\"sm-status/1\",\"live\":true,\"ready\":false,\"draining\":false,\"uptime_s\":90,\"build\":\"1.2.3-rc1\"," +
                "\"checks\":[{\"name\":\"database_reachable\",\"ok\":false,\"reason\":\"no_connection\"},{\"name\":\"server_key_loaded\",\"ok\":true}]," +
                "\"metrics\":{\"sm_process_cpu_ratio\":0.5,\"sm_process_threads\":31},\"slo\":{\"evaluated\":7,\"failing\":[\"fenced_writes_zero\"],\"no_data\":[\"db_up\"]}}",
                s.ToJson());
        }

        [Test]
        public void TheStatusReportCarriesNoNamesNoAddressesNoSecrets()
        {
            // canaries: everything a hostile or careless caller could try to smuggle into a status page
            const string Name = "bob_the_player";
            const string Ip = "203.0.113.77";
            const string Secret = "p4ssw0rd-canary-7f3a";
            HealthModel h = Make(evalMs: 0);
            h.SetCheck("database_reachable", false, "no route to " + Ip + " for " + Name + " " + Secret);
            h.AddCheck("pulled_check", () => throw new InvalidOperationException(Secret + Name + Ip));
            MetricsRegistry r = TelemetryTestKit.NewRegistry();
            r.Counter("sm_login_total{result=\"" + Name + "\",ip=\"" + Ip + "\",account=\"" + Name + "\"}", "help " + Secret).Inc();
            r.Gauge("sm_process_threads{who=\"" + Name + "\"}", Secret).Set(3);   // a labelled series of a shown family is not shown
            r.Gauge("sm_guard_connections", "help " + Secret).Set(4);
            StatusReport s = StatusReport.Build(h, r.Snapshot(), new StatusOptions
            {
                BuildId = "build " + Name + " " + Ip,
                SloFailing = new[] { Ip, Secret, "Upper", "fenced_writes_zero" },
            });
            string json = s.ToJson();
            foreach (string canary in new[] { Name, Ip, Secret, "203.0", "hunter", "bob" })
                StringAssert.DoesNotContain(canary, json);
            JsonValue doc = MiniJson.Parse(json);
            Assert.AreEqual("unknown", doc.Get("build").String);
            Assert.AreEqual(4, doc.Get("metrics").Get("sm_guard_connections").Number);
            Assert.IsNull(doc.Get("metrics").Get("sm_login_total"), "only the fixed allow-list of unlabelled families is shown");
            Assert.IsNull(doc.Get("metrics").Get("sm_process_threads"));
            CollectionAssert.AreEqual(new[] { "fenced_writes_zero" }, doc.Get("slo").Get("failing").Items.Select(x => x.String).ToArray());
            Assert.AreEqual("unspecified", doc.Get("checks").Items.Single(c => c.Get("name").String == "database_reachable").Get("reason").String);
            Assert.AreEqual("check_threw", doc.Get("checks").Items.Single(c => c.Get("name").String == "pulled_check").Get("reason").String);
        }

        [Test]
        public void EveryMetricTheStatusReportMayShowIsAnUnlabelledCataloguedFamily()
        {
            foreach (string name in StatusReport.ShownMetrics)
            {
                MetricInfo info = MetricCatalog.Default.Find(name);
                Assert.IsNotNull(info, name);
                Assert.AreEqual(0, info.LabelKeys.Count, name + " must have no labels");
                Assert.AreNotEqual(MetricKind.Histogram, info.Kind, name);
            }
        }

        [Test]
        public void StatusWithoutMetricsOrOptionsStillWorks()
        {
            HealthModel h = Make();
            StatusReport s = StatusReport.Build(h, null);
            JsonValue doc = MiniJson.Parse(s.ToJson());
            Assert.IsTrue(doc.Get("live").Bool);
            Assert.IsTrue(doc.Get("ready").Bool);
            Assert.AreEqual("unknown", doc.Get("build").String);
            Assert.AreEqual(0, doc.Get("metrics").Members.Count);
            Assert.Throws<ArgumentNullException>(() => StatusReport.Build(null, null));
        }
    }
}
#endif
