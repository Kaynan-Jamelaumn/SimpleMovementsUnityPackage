using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>The small bounded structures the hub core is made of: token buckets, strike windows, the client table, the database breaker, pseudonyms and scoped share keys.</summary>
    [TestFixture]
    public class CorePrimitivesTests
    {
        // ====================================================================== TokenBucket
        [Test]
        public void TokenBucket_RefillsWithTheInjectedClock_AndNeverGoesAboveItsCapacity()
        {
            long now = 0;
            var b = new TokenBucket(5, 10, () => now);
            for (int i = 0; i < 5; i++)
                Assert.IsTrue(b.TryTake());
            Assert.IsFalse(b.TryTake(), "empty");
            now += 100; // 10 per second: one token
            Assert.IsTrue(b.TryTake());
            Assert.IsFalse(b.TryTake());
            now += 10_000; // far more than it can hold
            Assert.AreEqual(5.0, b.Available, 1e-9);
            Assert.IsFalse(b.TryTake(6), "more than the bucket holds is never granted");
        }

        [Test]
        public void TokenBucket_AClockThatGoesBackwardsAddsNothingAndTakesNothingAway()
        {
            long now = 10_000;
            var b = new TokenBucket(3, 1, () => now);
            Assert.IsTrue(b.TryTake(3));
            now = 5_000;
            Assert.IsFalse(b.TryTake(), "a clock that went back must not refill");
            now = 10_000;
            Assert.IsFalse(b.TryTake(), "and the lost time is not paid twice");
            now = 11_000;
            Assert.IsTrue(b.TryTake());
        }

        [Test]
        public void TokenBucket_RefundGivesBackWhatWasTaken_NeverAboveTheCapacity_AndIgnoresNonsense()
        {
            long now = 0;
            var b = new TokenBucket(4, 0, () => now);
            Assert.IsTrue(b.TryTake(3));
            b.Refund(2);
            Assert.AreEqual(3.0, b.Available, 1e-9);
            b.Refund(); // the default is one token
            Assert.AreEqual(4.0, b.Available, 1e-9);
            b.Refund(100);
            Assert.AreEqual(4.0, b.Available, 1e-9, "never above the capacity");
            Assert.IsTrue(b.TryTake(4));
            b.Refund(-3);
            b.Refund(0);
            b.Refund(double.NaN);
            Assert.AreEqual(0.0, b.Available, 1e-9, "a negative, zero or NaN amount does nothing");
        }

        [Test]
        public void TokenBucket_IsExactUnderConcurrency()
        {
            var b = new TokenBucket(1000, 0, () => 0);
            int taken = 0;
            var threads = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
            {
                for (int i = 0; i < 500; i++)
                    if (b.TryTake())
                        Interlocked.Increment(ref taken);
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => Assert.IsTrue(t.Join(30_000)));
            Assert.AreEqual(1000, taken, "exactly the capacity, never more");
        }

        // ====================================================================== StrikeWindow
        [Test]
        public void StrikeWindow_TripsOnlyWhenTheThresholdHappensWithinTheWindow()
        {
            var w = new StrikeWindow(5, 60_000);
            for (int i = 0; i < 4; i++)
                Assert.IsFalse(w.Strike(i * 1000));
            Assert.IsTrue(w.Strike(4_000), "five within a minute");
            var spread = new StrikeWindow(5, 60_000);
            for (int i = 0; i < 20; i++)
                Assert.IsFalse(spread.Strike(i * 30_000L), "one every half minute never reaches five within a minute");
        }

        [Test]
        public void StrikeWindow_Clear_StartsAgain_AndTheWindowIsBounded()
        {
            var w = new StrikeWindow(3, 1_000);
            w.Strike(0);
            w.Strike(1);
            Assert.IsTrue(w.Strike(2));
            w.Clear();
            Assert.IsFalse(w.Strike(3));
            Assert.IsFalse(w.Strike(4));
            Assert.IsTrue(w.Strike(5));
            Assert.Throws<ArgumentOutOfRangeException>(() => new StrikeWindow(0, 1));
        }

        // ====================================================================== ClientTable
        private static ClientTable Table(int max = 4, int unknown = 3, double fps = 10, double bps = 20_000, Func<long> clock = null) => new ClientTable(max, unknown, fps, bps, clock ?? (() => 0));

        [Test]
        public void ClientTable_ConnectionKeysMustStrictlyIncrease_AReusedKeyIsRefused()
        {
            ClientTable t = Table();
            Assert.AreEqual(ClientOpenResult.Ok, t.TryOpen(5));
            Assert.AreEqual(ClientOpenResult.Reused, t.TryOpen(5), "the same key twice");
            Assert.AreEqual(ClientOpenResult.Reused, t.TryOpen(3), "a lower key: never reused in the node's life");
            Assert.AreEqual(ClientOpenResult.Ok, t.TryOpen(6));
            Assert.IsTrue(t.Close(5));
            Assert.AreEqual(ClientOpenResult.Reused, t.TryOpen(5), "closing frees a slot, never a key");
        }

        [Test]
        public void ClientTable_IsBoundedInCount_AndARefusedKeyIsStillUsedUp()
        {
            ClientTable t = Table(max: 3);
            for (int i = 1; i <= 3; i++)
                Assert.AreEqual(ClientOpenResult.Ok, t.TryOpen(i));
            Assert.AreEqual(ClientOpenResult.TooMany, t.TryOpen(4));
            Assert.AreEqual(3, t.Count);
            Assert.IsFalse(t.IsOpen(4));
            Assert.AreEqual(ClientOpenResult.Reused, t.TryOpen(4), "a refused key can never be opened later");
            t.Close(1);
            Assert.AreEqual(ClientOpenResult.Ok, t.TryOpen(5));
        }

        [Test]
        public void ClientTable_FramesAndBytesAreBoundedPerSecond()
        {
            long now = 0;
            ClientTable t = Table(fps: 10, bps: 16_384, clock: () => now);
            int ok = 0;
            for (int i = 0; i < 100; i++)
                if (t.TryTakeFrame(10))
                    ok++;
            Assert.AreEqual(20, ok, "a bucket of twice the per-second rate");
            now += 1_000;
            ok = 0;
            for (int i = 0; i < 100; i++)
                if (t.TryTakeFrame(10))
                    ok++;
            Assert.AreEqual(10, ok, "refilled at the rate");
            // bytes: big frames drain the byte bucket (32 KiB) long before the frame bucket
            ClientTable b = Table(fps: 1000, bps: 16_384, clock: () => now);
            int big = 0;
            for (int i = 0; i < 100; i++)
                if (b.TryTakeFrame(8192))
                    big++;
            Assert.AreEqual(4, big, "32 KiB of bytes, 8 KiB a frame");
        }

        [Test]
        public void ClientTable_MessagesAboutUnknownConnections_TripAfterTheBound()
        {
            ClientTable t = Table(unknown: 3);
            Assert.IsFalse(t.NoteUnknown());
            Assert.IsFalse(t.NoteUnknown());
            Assert.IsFalse(t.NoteUnknown());
            Assert.IsTrue(t.NoteUnknown(), "the fourth: the handler closes the link");
        }

        [Test]
        public void ClientTable_ANodeThatInventsAMillionConnections_CannotGrowIt()
        {
            ClientTable t = Table(max: 64, fps: 1, bps: 1024);
            int ok = 0, tooMany = 0;
            for (long k = 1; k <= 1_000_000; k++)
            {
                ClientOpenResult r = t.TryOpen(k);
                if (r == ClientOpenResult.Ok)
                    ok++;
                else if (r == ClientOpenResult.TooMany)
                    tooMany++;
                Assert.LessOrEqual(t.Count, 64);
            }
            Assert.AreEqual(64, ok);
            Assert.AreEqual(1_000_000 - 64, tooMany);
            Assert.AreEqual(64, t.Snapshot().Count);
        }

        // ====================================================================== DbBreaker
        [Test]
        public void Breaker_OpensAfterTheThreshold_FailsFast_AndOneProbeDecides()
        {
            long now = 0;
            var states = new List<bool>();
            var b = new DbBreaker(3, 1_000, 0, () => now, open => states.Add(open));
            Assert.IsTrue(b.TryEnter(out bool probe));
            Assert.IsFalse(probe);
            b.Failure();
            b.Failure();
            Assert.IsFalse(b.IsOpen, "two failures: still closed");
            b.Success(); // a success resets the count: a database that answers is not down
            b.Failure();
            b.Failure();
            Assert.IsFalse(b.IsOpen);
            b.Failure();
            Assert.IsTrue(b.IsOpen);
            Assert.AreEqual(1, b.Opens);
            Assert.IsFalse(b.TryEnter(out _), "open: nothing is sent to the database");
            now += 999;
            Assert.IsFalse(b.TryEnter(out _), "still cooling down");
            now += 2;
            Assert.IsTrue(b.TryEnter(out probe));
            Assert.IsTrue(probe, "the first call after the cool-down is the probe");
            Assert.IsFalse(b.TryEnter(out _), "only ONE probe at a time");
            b.Failure(); // the probe failed: open again for a full cool-down
            Assert.IsFalse(b.TryEnter(out _));
            now += 1_001;
            Assert.IsTrue(b.TryEnter(out probe));
            Assert.IsTrue(probe);
            b.Success();
            Assert.IsFalse(b.IsOpen);
            Assert.IsTrue(b.TryEnter(out probe));
            Assert.IsFalse(probe);
            CollectionAssert.AreEqual(new[] { true, false }, states, "the change callback: opened once, closed once");
        }

        [Test]
        public void Breaker_AProbeThatNeverTouchedTheDatabase_LetsTheNextCallBeTheProbe()
        {
            long now = 0;
            var b = new DbBreaker(1, 100, 0, () => now);
            b.Failure();
            now += 101;
            Assert.IsTrue(b.TryEnter(out bool probe));
            Assert.IsTrue(probe);
            b.CancelProbe();
            Assert.IsTrue(b.TryEnter(out probe), "the cancelled probe must not wedge the breaker");
            Assert.IsTrue(probe);
        }

        [Test]
        public void Breaker_ExactlyOneThreadGetsTheProbe()
        {
            long now = 0;
            var b = new DbBreaker(1, 10, 0, () => Interlocked.Read(ref now));
            b.Failure();
            Interlocked.Add(ref now, 11);
            int probes = 0, entered = 0;
            var threads = Enumerable.Range(0, 16).Select(_ => new Thread(() =>
            {
                if (b.TryEnter(out bool p))
                {
                    Interlocked.Increment(ref entered);
                    if (p)
                        Interlocked.Increment(ref probes);
                }
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => Assert.IsTrue(t.Join(10_000)));
            Assert.AreEqual(1, probes);
            Assert.AreEqual(1, entered, "while the probe is out nobody else is let through");
        }

        // ====================================================================== PseudonymService
        [Test]
        public void Pseudonyms_AreStable_PerNodeAndAccount_AndUnlinkableAcrossNodes()
        {
            var key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
            var p = new PseudonymService(key);
            string a = p.For("city-1", "acct-1");
            Assert.AreEqual(32, a.Length);
            Assert.IsTrue(a.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')));
            Assert.AreEqual(a, p.For("city-1", "acct-1"), "stable");
            Assert.AreEqual(a, new PseudonymService(key).For("city-1", "acct-1"), "stable across hub restarts (the key is the hub's)");
            Assert.AreNotEqual(a, p.For("city-2", "acct-1"), "another node sees another pseudonym for the same account: nodes cannot link them");
            Assert.AreNotEqual(a, p.For("city-1", "acct-2"));
            Assert.AreNotEqual(a, PseudonymService.CreateRandom().For("city-1", "acct-1"), "another key, another pseudonym");
            Assert.AreNotEqual(p.For("ab", "c"), p.For("a", "bc"), "the fields are length-prefixed: concatenation cannot collide");
            Assert.AreEqual("PseudonymService(key redacted)", p.ToString());
            StringAssert.DoesNotContain(Convert.ToBase64String(key), p.ToString());
        }

        [Test]
        public void Pseudonyms_RefuseABadKeyAndEmptyIds()
        {
            Assert.Throws<ArgumentException>(() => new PseudonymService(new byte[31]));
            Assert.Throws<ArgumentException>(() => new PseudonymService(null));
            var p = PseudonymService.CreateRandom();
            Assert.Throws<ArgumentException>(() => p.For("", "a"));
            Assert.Throws<ArgumentException>(() => p.For("n", null));
        }

        // ====================================================================== RunKeys
        [Test]
        public void ScopedShareKeys_AreOneNodeOnly_StableAndOneWay()
        {
            string a = RunKeys.Scope("city-1", RealmIds.City, "party-abc");
            Assert.AreEqual(32, a.Length);
            Assert.AreEqual(a, RunKeys.Scope("city-1", RealmIds.City, "party-abc"));
            Assert.AreNotEqual(a, RunKeys.Scope("city-2", RealmIds.City, "party-abc"), "the same text on another city is another key: a node cannot reach another city's run by naming its key");
            Assert.AreNotEqual(a, RunKeys.Scope("city-1", RealmIds.World, "party-abc"));
            Assert.AreNotEqual(a, RunKeys.Scope("city-1", RealmIds.City, "party-abd"));
            StringAssert.DoesNotContain("party", a);
            Assert.AreNotEqual(RunKeys.Scope("ab", "c", "d"), RunKeys.Scope("a", "bc", "d"), "length-prefixed fields");
            Assert.Throws<ArgumentException>(() => RunKeys.Scope("", "city", "k"));
            Assert.Throws<ArgumentException>(() => RunKeys.Scope("city-1", "city", ""));
        }

        // ====================================================================== HubMetrics
        [Test]
        public void HubMetrics_UseOnlyTheNamesAndLabelValuesOfTheSpec_AndAllAreInTheCatalog()
        {
            var inner = new CapturingMetrics();
            var checkedMetrics = new GameNet.Telemetry.CatalogCheckedMetrics(inner);
            var m = new HubMetrics(checkedMetrics);
            foreach (RpcOpInfo row in RpcOps.Rows)
            {
                foreach (DbStatus s in Enum.GetValues(typeof(DbStatus)))
                    m.CountRpc(row.Op, RpcOutcome.Executed, s);
                foreach (RpcOutcome o in new[] { RpcOutcome.NotExecuted, RpcOutcome.InFlight, RpcOutcome.Expired, RpcOutcome.Busy, RpcOutcome.Refused })
                    m.CountRpc(row.Op, o, DbStatus.Ok);
                m.ObserveRpcSeconds(row.Op, 0.01);
            }
            m.SetNodes(1, 2, 3);
            m.Alarm("node_frozen");
            m.ClientRefusedCount("rate");
            m.Redirect("begun");
            m.Takeover("released");
            m.SetRuns("open", 2);
            m.Expired.Inc();
            m.AuditDropped.Inc();
            m.RpcQueueDepth.Set(1);
            m.DedupeEntries.Set(1);
            m.GrantsOutstanding.Set(1);
            m.DbBreakerOpen.Set(1);
            m.FrozenNodes.Set(1);
            Assert.AreEqual(0, checkedMetrics.UnknownNames, string.Join("\n", checkedMetrics.Violations));
            Assert.AreEqual(0, checkedMetrics.UnknownLabels, string.Join("\n", checkedMetrics.Violations));
            Assert.AreEqual(0, checkedMetrics.KindMismatches, string.Join("\n", checkedMetrics.Violations));
            Assert.AreEqual(0, checkedMetrics.MalformedNames, string.Join("\n", checkedMetrics.Violations));
            string[] names = inner.Names().ToArray();
            foreach (string required in new[]
            {
                "sm_hub_nodes{state=\"live\"}", "sm_hub_nodes{state=\"suspect\"}", "sm_hub_nodes{state=\"dead\"}", "sm_hub_rpc_queue_depth", "sm_hub_dedupe_entries", "sm_hub_expired_total", "sm_hub_grants_outstanding",
                "sm_hub_db_breaker_open", "sm_hub_frozen_nodes", "sm_hub_redirects_total{result=\"begun\"}", "sm_hub_takeovers_total{result=\"released\"}", "sm_hub_runs{state=\"open\"}",
                "sm_hub_rpc_total{op=\"save\",result=\"conflict\"}", "sm_hub_rpc_total{op=\"acquirelease\",result=\"not_executed\"}", "sm_hub_rpc_seconds{op=\"renewlease\"}",
            })
                Assert.Contains(required, names, "missing metric " + required);
            // closed label sets: the series count is bounded by ops x (statuses + outcomes), never by what a node sends
            Assert.LessOrEqual(names.Count(n => n.StartsWith("sm_hub_rpc_total", StringComparison.Ordinal)), RpcOps.Rows.Count * (Enum.GetValues(typeof(DbStatus)).Length + HubMetrics.OutcomeLabels.Length));
        }

        [Test]
        public void HubMetrics_ALabelCanNeverCarryAnIdOrFreeText()
        {
            var inner = new CapturingMetrics();
            var m = new HubMetrics(inner);
            m.Alarm("city-1 \"; drop table");
            m.ClientRefusedCount("0123456789abcdef0123456789abcdef0123456789abcdef");
            foreach (string n in inner.Names())
            {
                int open = n.IndexOf('{');
                if (open < 0)
                    continue;
                string labels = n.Substring(open);
                StringAssert.DoesNotContain(" ", labels);
                StringAssert.DoesNotContain(";", labels);
                Assert.LessOrEqual(labels.Length, 80, "a label value is cut to 32 characters of lower case, digits and underscore");
            }
        }
    }
}
