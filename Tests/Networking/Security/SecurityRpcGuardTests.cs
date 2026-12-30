#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Diagnostics;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The gate every client-callable server handler passes: login first, then payload size, then a per-call rate; strikes for sustained abuse, a bound on everything it remembers.</summary>
    public class SecurityRpcGuardTests
    {
        private long now;

        private RpcGuardCore Make(RpcGuardOptions options = null, IMetrics metrics = null)
        {
            now = 10_000;
            return new RpcGuardCore(() => now, options, metrics);
        }

        private sealed class CountingMetrics : IMetrics
        {
            public readonly Dictionary<string, double> Counters = new Dictionary<string, double>();

            private sealed class C : ICounter
            {
                private readonly CountingMetrics owner;
                private readonly string name;
                public C(CountingMetrics owner, string name) { this.owner = owner; this.name = name; }
                public void Inc(double by = 1.0)
                {
                    lock (owner.Counters)
                    {
                        owner.Counters.TryGetValue(name, out double v);
                        owner.Counters[name] = v + by;
                    }
                }
            }

            private sealed class Nothing : IGauge, IHistogram
            {
                public void Set(double value) { }
                public void Add(double delta) { }
                public void Observe(double value) { }
            }

            public ICounter Counter(string name, string help = "") => new C(this, name);
            public IGauge Gauge(string name, string help = "") => new Nothing();
            public IHistogram Histogram(string name, string help = "", double[] bounds = null) => new Nothing();
        }

        [Test]
        public void ACallBeforeLoginIsDropped_AndRepeatingItGetsTheConnectionKicked()
        {
            RpcGuardCore g = Make();
            RpcDefinition move = g.Define("inventory.move", 100, 100);
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, move, authenticated: false));
            RpcVerdict last = RpcVerdict.Drop;
            for (int i = 0; i < 10 && last != RpcVerdict.Kick; i++)
                last = g.Enter(1, move, authenticated: false);
            Assert.AreEqual(RpcVerdict.Kick, last, "a stranger that keeps calling the game must be disconnected");
            Assert.AreEqual(0, move.Allowed, "not one call reached a handler");
            Assert.AreEqual(1, g.Kicks, "the kick is counted (the server's status line)");
        }

        [Test]
        public void TheLoginRelaysOwnCallsAreTheOnlyOnesAllowedBeforeLogin()
        {
            RpcGuardCore g = Make();
            RpcDefinition hello = g.Define("login.hello", 4, 1, requiresLogin: false);
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(7, hello, authenticated: false));
        }

        [Test]
        public void ABurstIsAllowed_ThenDropped_ThenRefills()
        {
            RpcGuardCore g = Make();
            RpcDefinition d = g.Define("trade.offer", burst: 3, perSecond: 1);
            for (int i = 0; i < 3; i++)
                Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, d, true), "burst call " + i);
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true));
            now += 1000;
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, d, true), "one token came back after a second");
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true));
        }

        [Test]
        public void AnHonestStallAndBurstIsNotAStrike_ButSustainedSpamIsKicked()
        {
            RpcGuardCore g = Make();
            RpcDefinition d = g.Define("weapon.aim", burst: 5, perSecond: 5);
            // an honest client stalls, then 40 queued calls arrive in the same instant
            int dropped = 0;
            for (int i = 0; i < 40; i++)
            {
                RpcVerdict v = g.Enter(1, d, true);
                Assert.AreNotEqual(RpcVerdict.Kick, v, "a burst after a stall must not kick an honest client");
                if (v == RpcVerdict.Drop)
                    dropped++;
            }
            Assert.AreEqual(35, dropped);
            // a bot that keeps calling 20 times a second for a long time
            RpcVerdict last = RpcVerdict.Drop;
            for (int i = 0; i < 2000 && last != RpcVerdict.Kick; i++)
            {
                now += 50;
                last = g.Enter(1, d, true);
            }
            Assert.AreEqual(RpcVerdict.Kick, last);
        }

        /// <summary>Drives one connection for <paramref name="durationMs"/> milliseconds: <paramref name="callsInMs"/> says how many calls arrive in each millisecond. Returns the millisecond of the kick, or -1.</summary>
        private long Drive(RpcGuardCore g, RpcDefinition d, long durationMs, Func<long, int> callsInMs, int conn = 1)
        {
            long start = now;
            for (long t = 0; t < durationMs; t++)
            {
                now = start + t;
                int n = callsInMs(t);
                for (int i = 0; i < n; i++)
                    if (g.Enter(conn, d, true) == RpcVerdict.Kick)
                        return t;
            }
            return -1;
        }

        private static Func<long, int> Pulses(long onMs, long offMs, int callsPerMs) => t => t % (onMs + offMs) < onMs ? callsPerMs : 0;

        private static Func<long, int> Flushes(long everyMs, int calls) => t => t > 0 && t % everyMs == 0 ? calls : 0;

        private static Func<long, int> Steady(double perSecond)
        {
            double carry = 0;
            return t =>
            {
                carry += perSecond / 1000.0;
                int n = (int)carry;
                carry -= n;
                return n;
            };
        }

        [Test]
        public void AFloodThatPulsesWithRestsJustOverASecondIsKickedToo()
        {
            // 1.9 seconds of 5000 calls a second, then 1.1 seconds of silence, again and again: an unbroken-run rule restarted at every rest and never struck it (947,599 calls dropped in 5 minutes, no kick).
            foreach (long off in new long[] { 1100, 1050, 1500, 2000 })
            {
                RpcGuardCore g = Make();
                RpcDefinition d = g.Define("weapon.aim", burst: 10, perSecond: 8);
                long kickedAt = Drive(g, d, 300_000, Pulses(1900, off, 5));
                Assert.GreaterOrEqual(kickedAt, 0, "rests of " + off + " ms must not make a flood free");
                Assert.Less(kickedAt, 12_000, "kicked within a few rounds (rest " + off + " ms)");
                Assert.Less(d.Dropped, 60_000, "and not after hundreds of thousands of calls");
            }
        }

        [Test]
        public void ShortAndSlowPulsesAreKickedToo_AndSoIsAFloodSpreadOverManyCalls()
        {
            foreach (var (on, off) in new[] { (1000L, 2000L), (500L, 2500L), (200L, 1800L) })
            {
                RpcGuardCore g = Make();
                RpcDefinition d = g.Define("x", burst: 10, perSecond: 8);
                Assert.GreaterOrEqual(Drive(g, d, 300_000, Pulses(on, off, 5)), 0, "pulses of " + on + " ms every " + (on + off) + " ms");
            }
            // 10 call kinds, each a little over its own rate: no single kind is flooded, the connection as a whole is
            RpcGuardCore many = Make();
            var kinds = new List<RpcDefinition>();
            for (int k = 0; k < 10; k++)
                kinds.Add(many.Define("k" + k, burst: 10, perSecond: 8));
            long start = now;
            bool kicked = false;
            for (long t = 0; t < 120_000 && !kicked; t += 50)
            {
                now = start + t;
                foreach (RpcDefinition kind in kinds)
                    for (int i = 0; i < 2; i++) // 40 calls a second of each kind against 8
                        kicked |= many.Enter(1, kind, true) == RpcVerdict.Kick;
            }
            Assert.IsTrue(kicked);
        }

        [Test]
        public void HonestStallsAndFlushesAreNeverKicked_HoweverLargeTheFlush()
        {
            // calls queued during a hitch arrive together: that is one second with drops in it
            RpcGuardCore a = Make();
            Assert.AreEqual(-1, Drive(a, a.Define("x", 10, 8), 600_000, Flushes(5000, 150)), "150 queued calls every 5 seconds");
            RpcGuardCore b = Make();
            Assert.AreEqual(-1, Drive(b, b.Define("x", 10, 8), 900_000, Flushes(30_000, 120)), "a 120-call burst after a stall every 30 seconds");
            RpcGuardCore c = Make();
            Assert.AreEqual(-1, Drive(c, c.Define("x", 10, 8), 60_000, Flushes(20_000, 5000)), "even five thousand queued calls in one instant");
            RpcGuardCore e = Make();
            Assert.AreEqual(-1, Drive(e, e.Define("x", 40, 40), 600_000, Steady(30)), "30 a second on a limit of 40");
        }

        [Test]
        public void ASenderThatIsAFewPerCentOverItsRateIsDroppedButNeverKicked()
        {
            RpcGuardCore g = Make();
            RpcDefinition d = g.Define("x", burst: 10, perSecond: 8);
            Assert.AreEqual(-1, Drive(g, d, 600_000, Steady(9)), "12% over: about one drop a second");
            Assert.Greater(d.Dropped, 0, "the excess itself is still dropped");
        }

        [Test]
        public void WithRateStrikesOff_AFloodIsDroppedButNeverKicked_WhileALoginOrPayloadStrikeStillIs()
        {
            RpcGuardCore g = Make(new RpcGuardOptions { RateStrikes = false });
            RpcDefinition d = g.Define("x", burst: 10, perSecond: 8, maxPayloadBytes: 100);
            Assert.AreEqual(-1, Drive(g, d, 60_000, Steady(5000)), "a flood of 5000 a second for a minute");
            Assert.Greater(d.Dropped, 100_000, "everything over the rate was dropped");
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(2, d, true, 101));
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(2, d, true, 101));
            Assert.AreEqual(RpcVerdict.Kick, g.Enter(2, d, true, 101), "an oversized payload still strikes");
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(3, d, false));
            g.RateStrikes = true;
            Assert.GreaterOrEqual(Drive(g, d, 60_000, Steady(5000), conn: 4), 0, "switched on at run time, the same flood is kicked");
        }

        [Test]
        public void ARateStrikeIsNotCarriedFromOneConnectionToAnother_AndForgetAllReleasesEverything()
        {
            RpcGuardCore g = Make();
            RpcDefinition d = g.Define("x", burst: 5, perSecond: 5, maxPayloadBytes: 10);
            g.Enter(1, d, true, 11);
            g.Enter(1, d, true, 11);
            g.Enter(2, d, true);
            Assert.AreEqual(2, g.TrackedConnections);
            g.ForgetAll();
            Assert.AreEqual(0, g.TrackedConnections);
            // the same connection id after a restart of the session starts clean: three oversized calls are needed again, not one
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true, 11));
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true, 11));
            Assert.AreEqual(RpcVerdict.Kick, g.Enter(1, d, true, 11));
        }

        [Test]
        public void AnOversizedPayloadIsDroppedAndStruck()
        {
            RpcGuardCore g = Make();
            RpcDefinition d = g.Define("housing.request", 10, 10, maxPayloadBytes: 1024);
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, d, true, payloadBytes: 1024));
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true, payloadBytes: 1025));
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true, payloadBytes: 50_000));
            Assert.AreEqual(RpcVerdict.Kick, g.Enter(1, d, true, payloadBytes: 10_000_000), "three oversized calls are 6 strike points");
        }

        [Test]
        public void ConnectionsDoNotShareBuckets()
        {
            RpcGuardCore g = Make();
            RpcDefinition d = g.Define("x", 2, 0.1);
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, d, true));
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, d, true));
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true));
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(2, d, true), "another connection has its own bucket");
        }

        [Test]
        public void CallsOfDifferentKindsDoNotShareBuckets()
        {
            RpcGuardCore g = Make();
            RpcDefinition a = g.Define("a", 1, 0.1);
            RpcDefinition b = g.Define("b", 1, 0.1);
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, a, true));
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, a, true));
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, b, true));
        }

        [Test]
        public void AFloodingConnectionStaysLimitedWhileOthersComeAndGo_NoTableEverResetsItself()
        {
            RpcGuardCore g = Make();
            RpcDefinition d = g.Define("carcass.result", 2, 0.1);
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, d, true));
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, d, true));
            for (int other = 100; other < 400; other++)
            {
                g.Enter(other, d, true);
                if (other % 50 == 0)
                    Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true), "the limiter state of a busy attacker is not wiped by traffic of others");
            }
        }

        [Test]
        public void TheTableIsBounded_AndForgetReleasesAConnection()
        {
            RpcGuardCore g = Make(new RpcGuardOptions { MaxConnections = 50 });
            RpcDefinition d = g.Define("x", 5, 5);
            for (int i = 0; i < 5000; i++)
            {
                now += 1;
                g.Enter(i, d, true);
                Assert.LessOrEqual(g.TrackedConnections, 50);
            }
            g.Forget(4999);
            Assert.LessOrEqual(g.TrackedConnections, 50);
        }

        [Test]
        public void StrikesDecay()
        {
            RpcGuardCore g = Make();
            RpcDefinition d = g.Define("x", 5, 5, maxPayloadBytes: 10);
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true, 11)); // 2
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true, 11)); // 4
            now += 100_000; // forgiven (0.1 point a second)
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true, 11)); // back to 2, not a kick
            Assert.AreEqual(RpcVerdict.Drop, g.Enter(1, d, true, 11)); // 4
            Assert.AreEqual(RpcVerdict.Kick, g.Enter(1, d, true, 11)); // 6
        }

        [Test]
        public void ReportOnlyAllowsEverythingButCountsWhatWouldHaveBeenDropped()
        {
            RpcGuardCore g = Make(new RpcGuardOptions { Mode = RpcGuardMode.ReportOnly });
            RpcDefinition d = g.Define("x", 1, 0.1);
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, d, true));
            for (int i = 0; i < 100; i++)
                Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, d, true));
            Assert.AreEqual(100, d.WouldDrop);
            Assert.AreEqual(RpcVerdict.Allow, g.Enter(2, d, authenticated: false));
        }

        [Test]
        public void OffAllowsEverything()
        {
            RpcGuardCore g = Make(new RpcGuardOptions { Mode = RpcGuardMode.Off });
            RpcDefinition d = g.Define("x", 1, 0.1);
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(RpcVerdict.Allow, g.Enter(1, d, false));
        }

        [Test]
        public void DefineIsIdempotentAndRejectsNonsense()
        {
            RpcGuardCore g = Make();
            RpcDefinition a = g.Define("same", 3, 1);
            RpcDefinition b = g.Define("same", 99, 99);
            Assert.AreSame(a, b);
            Assert.AreEqual(3, b.Burst, "the first limits stand");
            Assert.Throws<ArgumentException>(() => g.Define("", 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => g.Define("bad", 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => g.Define("bad2", 1, -1));
        }

        [Test]
        public void MetricsCarryAFixedSanitizedLabel()
        {
            var m = new CountingMetrics();
            RpcGuardCore g = Make(null, m);
            RpcDefinition d = g.Define("inv.move\"} evil{x=\"", 1, 0.1);
            g.Enter(1, d, true);
            g.Enter(1, d, true);
            string key = null;
            foreach (string k in m.Counters.Keys)
                if (k.StartsWith("sm_rpc_dropped_total{", StringComparison.Ordinal))
                    key = k;
            Assert.IsNotNull(key);
            Assert.AreEqual(1, m.Counters[key]);
            StringAssert.DoesNotContain("evil{", key.Substring(key.IndexOf('{') + 6));
            Assert.AreEqual(1, key.Split('"').Length - 1 - 1, "exactly one quoted label value, nothing injected");
        }

        [Test]
        public void CountersMoveToARegistryInstalledAfterTheCallsWereDefined()
        {
            RpcGuardCore g = Make(); // made with no registry at all, as the static guard is before telemetry starts
            RpcDefinition d = g.Define("inventory.move", 1, 0.1);
            g.Enter(1, d, true);
            g.Enter(1, d, true); // dropped before the registry exists: not counted anywhere
            var late = new CountingMetrics();
            g.SetMetrics(late);
            g.Enter(1, d, true); // dropped
            g.Enter(2, d, authenticated: false); // not logged in
            Assert.AreEqual(2, late.Counters["sm_rpc_dropped_total{rpc=\"inventory.move\"}"], "the per-call counter of a definition made earlier reports to the new registry (the rate drop and the call before login)");
            Assert.AreEqual(1, late.Counters["sm_rpc_not_logged_in_total"]);
            RpcVerdict last = RpcVerdict.Drop;
            for (int i = 0; i < 10 && last != RpcVerdict.Kick; i++)
                last = g.Enter(2, d, authenticated: false);
            Assert.AreEqual(RpcVerdict.Kick, last);
            Assert.AreEqual(1, late.Counters["sm_rpc_kicks_total"]);
            g.SetMetrics(null);
            Assert.DoesNotThrow(() => g.Enter(3, d, true), "a null registry means no registry");
        }

        [Test]
        public void ManyThreadsCountExactly()
        {
            RpcGuardCore g = Make();
            RpcDefinition d = g.Define("busy", burst: 1000, perSecond: 0);
            int threads = 8, per = 500;
            var tasks = new List<Task>();
            for (int t = 0; t < threads; t++)
            {
                int key = t;
                tasks.Add(Task.Run(() =>
                {
                    for (int i = 0; i < per; i++)
                        g.Enter(key % 4, d, true);
                }));
            }
            Task.WaitAll(tasks.ToArray());
            Assert.AreEqual(threads * per, d.Allowed + d.Dropped);
            Assert.LessOrEqual(g.TrackedConnections, 4);
            Assert.AreEqual(4 * 1000, d.Allowed, "four connections with a burst of a thousand each");
        }
    }
}
#endif
