#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Many threads at once: exact counts, exactly-once actions, caps that hold under races, no deadlocks, and no allocation on the hot paths.</summary>
    public class AntiCheatConcurrencyTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(60_000_000);

        private static void RunAll(int threads, Action<int> body, int timeoutMs = 120_000)
        {
            var tasks = new Task[threads];
            var gate = new ManualResetEventSlim(false);
            for (int t = 0; t < threads; t++)
            {
                int id = t;
                tasks[t] = Task.Factory.StartNew(() =>
                {
                    gate.Wait();
                    body(id);
                }, TaskCreationOptions.LongRunning);
            }
            gate.Set();
            Assert.IsTrue(Task.WaitAll(tasks, timeoutMs), "a deadlock or a hang: the threads did not finish");
        }

        [Test]
        public void SixteenThreads_AllEventTypes_ExactCounts_NoErrors_BoundedState()
        {
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.MaxSubjects = 512;
            s.Shards = 8;
            var sink = new AcSink();
            var m = new AcMetrics();
            AntiCheatEngine e = AcKit.Engine(clock, s, new AcEnforcement(), sink, m);
            const int perThread = 60_000;
            RunAll(16, id =>
            {
                var rng = new SimRandom((ulong)id + 1);
                for (int i = 0; i < perThread; i++)
                {
                    string who = "s" + rng.NextInt(300); // shared subjects: the threads collide on purpose
                    switch (rng.NextInt(8))
                    {
                        case 0: e.Report(AcKit.Impossible(who, id)); break;
                        case 1: e.Report(new InputSampleEvent(who, i, 1 + rng.NextInt(3), rng.NextInt(50), id)); break;
                        case 2: e.Report(new ViewClaimEvent(who, rng.Range(0, 400), rng.Range(10, 200), id)); break;
                        case 3: e.Report(new AimSampleEvent(who, rng.Range(0, 9000), rng.Range(0, 80), rng.Chance(0.5), rng.Range(30, 400), id)); break;
                        case 4: e.Report(new ValueCreatedEvent("src", "gold", 1 + rng.NextInt(500), who)); break;
                        case 5: e.Report(new ValueBalanceEvent(who, "gold", rng.NextInt(100_000))); break;
                        case 6: e.Report(new TransferEvent(who, "s" + rng.NextInt(300), "gold", 1 + rng.NextInt(5000))); break;
                        default: e.Report(new LoginEvent(who, "a" + rng.NextInt(50), rng.NextInt(100_000), id)); break;
                    }
                    if (i % 5000 == 0)
                    {
                        clock.Advance(1000);
                        e.GetSubject(who);
                        e.GetEvidence(who);
                        e.Top(5);
                        e.Stats.ToString();
                    }
                }
            });
            Assert.AreEqual(0, e.InternalErrors);
            Assert.AreEqual(16L * perThread, e.Stats.Events, "every report was counted exactly once: no lost update");
            Assert.LessOrEqual(e.TrackedSubjects, 512);
            Assert.AreEqual(16L * perThread, m.Sum("sm_anticheat_events_total"), "the metric agrees with the statistics");
            foreach (EvidenceRecord r in sink.Snapshot().GetRange(0, Math.Min(200, sink.Count)))
                Assert.IsTrue(AcJson.TryParse(r.Json, out _, out string err), err);
        }

        [Test]
        public void AKickThatSeveralThreadsEarnAtTheSameInstant_HappensExactlyOnce()
        {
            for (int round = 0; round < 150; round++)
            {
                var local = new AntiCheatClock(1_000_000);
                var enf = new AcEnforcement();
                AntiCheatEngine e = AcKit.Engine(local, AcKit.Settings(AntiCheatMode.Enforce), enf);
                for (int i = 0; i < 4; i++) // just below the kick score
                {
                    local.Advance(5000);
                    e.Report(AcKit.Impossible("race", 55));
                }
                local.Advance(5000);
                var start = new Barrier(8);
                RunAll(8, id =>
                {
                    start.SignalAndWait();
                    e.Report(AcKit.Impossible("race", 55));
                });
                Assert.AreEqual(1, enf.KickCount, "round " + round + ": the decision is taken under the subject's lock, so only one thread gets the kick");
                Assert.AreEqual(0, enf.BanCount);
            }
        }

        [Test]
        public void TheHourlyCaps_HoldExactly_WhenManyThreadsRaceForThem()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.RequireKickBeforeBan = false;
            s.SubjectActionCooldownMs = 0;
            s.KickCooldownMs = 0;
            s.BanCooldownMs = 0;
            s.FlagCooldownMs = 0;
            s.InvalidMaxPointsPerMinute = 100_000; // so that every subject can reach its ban at once
            s.MaxAutoBansPerHour = 3;
            s.MaxAutoKicksPerHour = 5;
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            RunAll(32, id =>
            {
                for (int k = 0; k < 40; k++)
                    e.Report(AcKit.Impossible("racer-" + id, 1000 + id)); // 80 points each, all at the same virtual instant
            });
            Assert.LessOrEqual(enf.BanCount, 3, "never more than the cap, whatever the interleaving");
            Assert.LessOrEqual(enf.KickCount, 5);
            Assert.IsTrue(e.BreakerOpen);
            Assert.AreEqual(0, e.InternalErrors);
            Assert.AreEqual(enf.BanCount, e.AutoBansLastHour);
            Assert.AreEqual(enf.KickCount, e.AutoKicksLastHour);
        }

        [Test]
        public void TogglingTheMode_WhileReporting_IsHarmless()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Shadow), enf);
            var stop = new ManualResetEventSlim(false);
            var toggler = Task.Run(() =>
            {
                var rng = new SimRandom(3);
                while (!stop.IsSet)
                {
                    e.Mode = (AntiCheatMode)rng.NextInt(3);
                    Thread.Yield();
                }
            });
            RunAll(8, id =>
            {
                for (int i = 0; i < 40_000; i++)
                    e.Report(AcKit.Impossible("t" + (i % 40), id));
            });
            stop.Set();
            Assert.IsTrue(toggler.Wait(10_000));
            Assert.AreEqual(0, e.InternalErrors);
        }

        [Test]
        public void EightNodesReportingToOneHub_KeepExactPerNodeCounts()
        {
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.NodeEventsPerSecond = 1_000_000;
            var agg = new AntiCheatAggregator(s, null, null, null, null, clock.Source, () => 1_700_000_000_000L, null, true);
            RunAll(8, id =>
            {
                IAntiCheatReporter node = agg.ForNode("node-" + id);
                for (int i = 0; i < 50_000; i++)
                    node.Report(new InputSampleEvent("p" + ((i + id) % 64), i, 1, 0, id));
            });
            for (int id = 0; id < 8; id++)
                Assert.AreEqual(50_000, agg.GetNodeStats("node-" + id).Accepted, "node " + id);
            Assert.AreEqual(8 * 50_000, agg.Engine.Stats.Events);
            Assert.AreEqual(0, agg.Engine.InternalErrors);
        }

        // ============================================================================================ allocation and speed

        private static long Alloc(Action warm, Action body)
        {
            warm();
            long before = AcKit.AllocatedBytes();
            body();
            long after = AcKit.AllocatedBytes();
            return before < 0 ? -1 : after - before;
        }

        [Test]
        public void TheHotPaths_AllocateNothing_AfterWarmUp()
        {
            if (AcKit.AllocatedBytes() < 0)
                Assert.Ignore("this runtime cannot measure per-thread allocation");
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            AntiCheatEngine e = AcKit.Engine(clock, s, new AcEnforcement(), new AcSink(), new AcMetrics());
            const int n = 500_000;

            long tick = 1;
            long a = Alloc(() => { for (int i = 0; i < 1000; i++) e.Report(new InputSampleEvent("hot", tick++, 1, 0, 1)); }, () =>
            {
                for (int i = 0; i < n; i++)
                {
                    clock.Advance(33);
                    e.Report(new InputSampleEvent("hot", tick++, 1, i % 3 == 0 ? 1 : 0, 1));
                }
            });
            Assert.AreEqual(0, a, "InputSample, no finding");

            a = Alloc(() => { for (int i = 0; i < 100; i++) e.Report(new ViewClaimEvent("hot", 60, 40, 1)); }, () =>
            {
                for (int i = 0; i < n; i++)
                    e.Report(new ViewClaimEvent("hot", 60 + i % 10, 40, 1));
            });
            Assert.AreEqual(0, a, "ViewClaim, window full, no finding");

            a = Alloc(() => { for (int i = 0; i < 100; i++) e.Report(new AimSampleEvent("hot", 400, 15, i % 2 == 0, 250, 1)); }, () =>
            {
                for (int i = 0; i < n; i++)
                    e.Report(new AimSampleEvent("hot", 400, 5 + i % 60, i % 2 == 0, 250, 1));
            });
            Assert.AreEqual(0, a, "AimSample, no finding");

            a = Alloc(() => { for (int i = 0; i < 100; i++) e.Report(new InvalidRequestEvent("hot", "x", InvalidRequestTier.Impossible, 9, 9)); }, () =>
            {
                for (int i = 0; i < n; i++)
                    e.Report(new InvalidRequestEvent("hot", "x", InvalidRequestTier.Impossible, 9, 9)); // version skew: ignored
            });
            Assert.AreEqual(0, a, "InvalidRequest of another version");

            long bal = 1000;
            e.Report(new ValueBalanceEvent("hot", "gold", bal));
            a = Alloc(() => { for (int i = 0; i < 100; i++) { e.Report(new ValueCreatedEvent("loot", "gold", 5, "hot")); bal += 5; e.Report(new ValueBalanceEvent("hot", "gold", bal)); } }, () =>
            {
                for (int i = 0; i < n; i++)
                {
                    e.Report(new ValueCreatedEvent("loot", "gold", 5, "hot"));
                    bal += 5;
                    e.Report(new ValueBalanceEvent("hot", "gold", bal)); // reconciled
                }
            });
            Assert.AreEqual(0, a, "ValueCreated + ValueBalance that reconcile");

            a = Alloc(() => { for (int i = 0; i < 100; i++) e.Report(new TransferEvent("giverA", "takerB", "gold", 5)); }, () =>
            {
                for (int i = 0; i < n; i++)
                    e.Report(new TransferEvent("giverA", "takerB", "gold", 5)); // the same pair over and over: no new peer, no finding
            });
            Assert.AreEqual(0, a, "Transfer between known peers");

            // a flood of the SAME impossible finding: merged into one evidence entry, no new objects
            e.Report(AcKit.Impossible("flood", 3, "x"));
            a = Alloc(() => { for (int i = 0; i < 1000; i++) e.Report(AcKit.Impossible("flood", 3, "x")); }, () =>
            {
                for (int i = 0; i < n; i++)
                {
                    clock.Advance(1);
                    e.Report(AcKit.Impossible("flood", 3, "x"));
                }
            });
            Assert.AreEqual(0, a, "a repeated finding is merged into the same evidence entry");
        }

        [Test]
        public void MemoryUse_StaysBounded_UnderAMillionInventedSubjectsOfEveryKind()
        {
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.MaxSubjects = 4096; // the bound is the configured size (the default is larger since a hub must hold its whole population): memory is proportional to it
            s.MaxMuleNodes = 4096;
            AntiCheatEngine e = AcKit.Engine(clock, s, null, new AcSink(), new AcMetrics());
            for (int i = 0; i < 20_000; i++)
                e.Report(new InvalidRequestEvent("warm" + i, "x", InvalidRequestTier.Impossible, 1, 1, i));
            long before = GC.GetTotalMemory(true);
            for (int i = 0; i < 1_000_000; i++)
            {
                string who = "k" + i;
                switch (i % 6)
                {
                    case 0: e.Report(AcKit.Impossible(who, i)); break;
                    case 1: e.Report(new InputSampleEvent(who, 1, 1, 0, i)); break;
                    case 2: e.Report(new ViewClaimEvent(who, 100, 50, i)); break;
                    case 3: e.Report(new AimSampleEvent(who, 100, 10, true, 250, i)); break;
                    case 4: e.Report(new ValueBalanceEvent(who, "gold", i)); break;
                    default: e.Report(new TransferEvent(who, "t" + i, "gold", 5)); break;
                }
            }
            long after = GC.GetTotalMemory(true);
            Assert.Less(after - before, 40L * 1024 * 1024, "a million invented subjects cost a bounded amount (growth " + (after - before) / 1024 + " KiB)");
            Assert.LessOrEqual(e.TrackedSubjects, 4096);
        }

        [Test]
        public void Throughput_IsReportedHonestly_AndIsAtLeastHighEnoughForAServerNode()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), new AcEnforcement(), new AcSink(), new AcMetrics());
            const int players = 64;
            string[] names = new string[players];
            for (int i = 0; i < players; i++)
                names[i] = "acc-" + i;
            for (int i = 0; i < 200_000; i++)
                e.Report(new InputSampleEvent(names[i % players], i / players, 1, 0, i % players));
            var sw = Stopwatch.StartNew();
            const int n = 4_000_000;
            for (int i = 0; i < n; i++)
                e.Report(new InputSampleEvent(names[i % players], 10_000 + i / players, 1, 0, i % players));
            sw.Stop();
            double perSecond = n / sw.Elapsed.TotalSeconds;
            TestContext.Progress.WriteLine("InputSample reports: " + perSecond.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " per second, " +
                                           (sw.Elapsed.TotalMilliseconds * 1e6 / n).ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " ns each (4-core shared container, .NET JIT, single thread)");
            // a node serves at most a few dozen players at 30 ticks a second: about a thousand samples per second
            Assert.Greater(perSecond, 100_000, "even a very noisy shared machine must be far above what a node needs");
        }
    }
}
#endif
