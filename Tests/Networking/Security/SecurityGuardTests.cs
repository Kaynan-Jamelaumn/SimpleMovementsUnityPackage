#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The connection guard under attack: a flood from an address, from a whole /64, from addresses nobody can read, from spoofed sources framing a victim, from a household that shares one address, and from
    /// honest clients that merely stalled. Everything runs on an injected clock (nothing sleeps). Plain C#.
    /// </summary>
    public class SecurityGuardTests
    {
        private sealed class Clock
        {
            public long Now = 10_000_000;
            public long Read() => Now;
        }

        /// <summary>A registry that remembers every metric name and value (the real one lives in the telemetry module).</summary>
        private sealed class TestMetrics : IMetrics
        {
            private sealed class Cell : ICounter, IGauge, IHistogram
            {
                public double Value;
                public void Inc(double by = 1.0) => Value += by;
                public void Set(double value) => Value = value;
                public void Add(double delta) => Value += delta;
                public void Observe(double value) => Value += value;
            }

            private readonly Dictionary<string, Cell> all = new Dictionary<string, Cell>();

            private Cell Get(string name)
            {
                lock (all)
                {
                    if (!all.TryGetValue(name, out Cell c))
                        all[name] = c = new Cell();
                    return c;
                }
            }

            public ICounter Counter(string name, string help = "") => Get(name);
            public IGauge Gauge(string name, string help = "") => Get(name);
            public IHistogram Histogram(string name, string help = "", double[] bounds = null) => Get(name);

            public double Value(string name)
            {
                lock (all)
                    return all.TryGetValue(name, out Cell c) ? c.Value : 0;
            }

            public List<string> Names()
            {
                lock (all)
                    return all.Keys.ToList();
            }
        }

        private sealed class ListSink : ILogSink
        {
            public readonly List<string> Lines = new List<string>();

            public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
            {
                lock (Lines)
                    Lines.Add(level + "|" + category + "|" + message + "|" + string.Join(",", fields.Select(f => f.Key + "=" + f.Value)));
            }

            public int Count
            {
                get
                {
                    lock (Lines)
                        return Lines.Count;
                }
            }
        }

        private static ConnectionGuardOptions Relaxed(Action<ConnectionGuardOptions> tweak = null)
        {
            // the connect-rate buckets and the per-network cap are switched off unless a test is about them
            var o = new ConnectionGuardOptions
            {
                ConnectBurstPerAddress = 1e9, ConnectPerSecondPerAddress = 1e9, ConnectBurstPerCoarse = 1e9, ConnectPerSecondPerCoarse = 1e9, MaxPreAuthPerCoarse = 1_000_000,
            };
            tweak?.Invoke(o);
            return o;
        }

        private static ConnectionGuard Guard(Clock clock, Action<ConnectionGuardOptions> tweak = null, TestMetrics metrics = null, ILogSink sink = null, bool relaxed = true)
        {
            ConnectionGuardOptions o = relaxed ? Relaxed(tweak) : new ConnectionGuardOptions();
            if (!relaxed)
                tweak?.Invoke(o);
            return new ConnectionGuard(o, clock.Read, null, sink, metrics);
        }

        // ================================================================== the unreadable address: fail CLOSED and loud
        [Test]
        public void UnreadableAddresses_ShareOnePool_AreNotExempt_AreCountedLoudly_AndLoggedOncePerMinute()
        {
            var clock = new Clock();
            var metrics = new TestMetrics();
            var sink = new ListSink();
            ConnectionGuard g = Guard(clock, o => { o.MaxConnectionsUnknownAddress = 5; o.MaxPreAuthUnknownAddress = 3; o.MaxConnectionsPerIp = 100; o.MaxPreAuthPerIp = 100; }, metrics, sink);
            int admitted = 0;
            foreach (string unreadable in new[] { "", null, "garbage", " ", "1", "127.1", "0.0.0.0", "::" })
                if (g.OnConnect(100 + admitted * 10 + (unreadable ?? "n").Length, unreadable) == GuardVerdict.Allow)
                    admitted++;
            Assert.AreEqual(3, admitted, "three unauthenticated connections for ALL unreadable addresses together: they are everybody, not nobody");
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(500, ""), "and an empty address is no longer exempt (it used to be treated as loopback)");
            Assert.AreEqual(8 + 1, metrics.Value("sm_guard_unknown_address_total"), "every one of them is counted by a loud metric");
            int warnings = sink.Lines.Count(l => l.StartsWith("Warn|guard|a connection's address could not be read"));
            Assert.AreEqual(1, warnings, "one log line, not one per connection");
            clock.Now += 61_000;
            g.OnConnect(501, "");
            Assert.AreEqual(2, sink.Lines.Count(l => l.StartsWith("Warn|guard|a connection's address could not be read")), "and once more a minute later");
            // an operator cannot ban 'everybody who is unreadable'
            Assert.AreEqual(0, g.BanAddress("", 60_000, "x"));
            Assert.AreEqual(0, g.Bans.BanFixed(AddressKey.UnknownKey, 60_000, "x"));
            Assert.IsFalse(g.Bans.IsBanned("?", out _));
        }

        [Test]
        public void ARemoteClaimOfLoopback_IsAPooledClient_AndOnlyTheLocalFlagIsExempt_AndLocalClientsDoNotUseUpLoopbacksQuota()
        {
            // CHANGED ON PURPOSE (verification finding V2). A connection that merely CLAIMS to be loopback and is not the host's own client is every client behind a local reverse proxy, a TLS terminator or a tunnel:
            // filing it under the ordinary per-address caps (three unauthenticated connections for the whole server) made such a deployment unusable. It now shares the pooled limits of the unreadable addresses
            // (MaxConnectionsUnknownAddress / MaxPreAuthUnknownAddress), exactly like the hello budget already treated it. It is still never exempt: only the local FLAG is.
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxConnectionsPerIp = 2; o.MaxPreAuthPerIp = 2; o.MaxConnectionsUnknownAddress = 3; o.MaxPreAuthUnknownAddress = 3; });
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(1, "127.0.0.1"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(2, "::1"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(3, "127.5.5.5"), "the pooled limit (three here) applies, not the per-address cap of two");
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(4, "127.5.5.6"), "all loopback addresses are one key, 'loopback', and its pool is full");
            for (int i = 0; i < 50; i++)
                Assert.AreEqual(GuardVerdict.Allow, g.Admit(1000 + i, "10.9.9.9", true, out long evict), "the local flag: exempt whatever the address says");
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(5, "127.0.0.1"), "50 local clients did not make room");
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(6, "10.9.9.9"), "nor did they use up the quota of the address they reported");
            Assert.AreEqual(3, g.ConnectionsOf("loopback"));
            Assert.AreEqual(50, g.ConnectionsOf("local"));
        }

        // ================================================================== one key per subscriber, one ban for every spelling
        [Test]
        public void AnIpv6Attacker_RotatingItsLowerHalf_IsOneAddress_AndAMappedIpv4AddressSharesItsQuotaAndBan()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthPerIp = 3; o.MaxConnectionsPerIp = 8; });
            var rng = new DeterministicRandom("v6-rotate");
            var low = new byte[8];
            int admitted = 0;
            for (int i = 0; i < 1000; i++)
            {
                rng.GetBytes(low);
                string address = "2001:db8:aaaa:bbbb:" + ((low[0] << 8) | low[1]).ToString("x") + ":" + ((low[2] << 8) | low[3]).ToString("x") + ":" + ((low[4] << 8) | low[5]).ToString("x") + ":" + ((low[6] << 8) | low[7]).ToString("x");
                if (g.OnConnect(i, address) == GuardVerdict.Allow)
                    admitted++;
            }
            Assert.AreEqual(3, admitted, "a thousand addresses of ONE /64 hold three unauthenticated connections between them (exact-address keys gave the attacker 2^64 quotas)");
            Assert.AreEqual(3, g.PreAuthOf("2001:0db8:aaaa:bbbb/64"));

            // one IPv4 address, spelled two ways, has one quota and one ban
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(2000, "1.2.3.4"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(2001, "::ffff:1.2.3.4"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(2002, "[::ffff:1.2.3.4]:5555"));
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(2003, "1.2.3.4:6000"), "four spellings, one address: three connections, not twelve");
            g.Bans.BanFixed(AddressKey.Parse("::ffff:5.6.7.8").Key, 60_000, "test");
            Assert.AreEqual(GuardVerdict.RejectBanned, g.OnConnect(2010, "5.6.7.8"), "a ban of the mapped form is a ban of the address");
            Assert.AreEqual(GuardVerdict.RejectBanned, g.OnConnect(2011, "5.6.7.8:1000"));
            g.Bans.BanFixed(AddressKey.Parse("2001:db8:1:2::9").Key, 60_000, "test");
            Assert.AreEqual(GuardVerdict.RejectBanned, g.OnConnect(2012, "2001:db8:1:2:ffff:eeee:dddd:cccc"), "a ban of one address of a /64 bans the /64");
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(2013, "2001:db8:1:3::9"), "the next /64 is another subscriber");
        }

        [Test]
        public void ConnectRate_PerAddress_IsBurstSixThenOneEveryTwoSeconds()
        {
            var clock = new Clock();
            var metrics = new TestMetrics();
            ConnectionGuard g = Guard(clock, null, metrics, null, false);
            // other limits out of the way
            g.Options.MaxConnectionsPerIp = 1000;
            g.Options.MaxPreAuthPerIp = 1000;
            g.Options.MaxPreAuthPerCoarse = 1000;
            int ok = 0;
            for (int i = 0; i < 20; i++)
                if (g.OnConnect(i, "5.5.5.5") == GuardVerdict.Allow)
                    ok++;
            // CHANGED ON PURPOSE (verification finding V8): the burst is six (a household of six that presses Play together), it was four.
            Assert.AreEqual(6, ok, "a burst of six");
            Assert.AreEqual(GuardVerdict.RejectConnectRate, g.OnConnect(100, "5.5.5.5"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(101, "5.5.5.6"), "another address of the same /24 has its own bucket");
            clock.Now += 1999;
            Assert.AreEqual(GuardVerdict.RejectConnectRate, g.OnConnect(102, "5.5.5.5"), "not yet: one token per two seconds");
            clock.Now += 1;
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(103, "5.5.5.5"), "two seconds");
            Assert.AreEqual(GuardVerdict.RejectConnectRate, g.OnConnect(104, "5.5.5.5"));
            clock.Now += 4000;
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(105, "5.5.5.5"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(106, "5.5.5.5"));
            Assert.AreEqual(GuardVerdict.RejectConnectRate, g.OnConnect(107, "5.5.5.5"));
            Assert.AreEqual(18, metrics.Value("sm_guard_rejected_total{reason=\"connect_rate_address\"}"), "14 + 4 refusals, every one counted");
            // however fast an address knocks, over a minute it gets in about once per two seconds
            clock.Now += 100_000;
            int admitted = 0;
            for (int i = 0; i < 600; i++)
            {
                clock.Now += 100;
                if (g.OnConnect(1000 + i, "6.6.6.6") == GuardVerdict.Allow)
                    admitted++;
            }
            Assert.That(admitted, Is.InRange(6 + 29, 6 + 31), "six from the burst, then one every two seconds for a minute");
        }

        [Test]
        public void ConnectRate_PerNetwork_IsBurstFortyThenTenPerSecond_AcrossAllAddressesOfASlash24()
        {
            var clock = new Clock();
            var metrics = new TestMetrics();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 100_000; o.MaxPreAuthPerCoarse = 100_000; o.MaxConnectionsPerIp = 100; o.MaxPreAuthPerIp = 100; }, metrics, null, false);
            int ok = 0;
            for (int i = 0; i < 200; i++) // 200 DIFFERENT addresses of one /24, each connecting once: no per-address bucket is touched
                if (g.OnConnect(i, "7.7.7." + i) == GuardVerdict.Allow)
                    ok++;
            Assert.AreEqual(40, ok, "a /24 may open forty connections in a burst");
            clock.Now += 1000;
            ok = 0;
            for (int i = 0; i < 200; i++)
                if (g.OnConnect(1000 + i, "7.7.7." + (i % 200)) == GuardVerdict.Allow)
                    ok++;
            Assert.AreEqual(10, ok, "and ten more a second later");
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(5000, "7.7.8.1"), "another /24 is untouched");
            Assert.Greater(metrics.Value("sm_guard_rejected_total{reason=\"connect_rate_network\"}"), 100);
        }

        // ================================================================== the pre-authentication pool: evict, never lock out
        [Test]
        public void WhenThePreAuthPoolIsFull_ANewcomerWithNoConnectionsEvictsTheOldestUnprovenOfTheMostRepresentedAddress()
        {
            var clock = new Clock();
            var metrics = new TestMetrics();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 6; o.MaxPreAuthPerIp = 3; o.MaxConnectionsPerIp = 10; }, metrics);
            // A holds 3, B holds 2, C holds 1: the pool is full; A is the most represented and its OLDEST connection is key 1
            long[] keys = { 1, 2, 3, 4, 5, 6 };
            string[] from = { "10.0.0.1", "10.0.0.2", "10.0.0.1", "10.0.0.2", "10.0.0.1", "10.0.0.3" };
            for (int i = 0; i < keys.Length; i++)
                Assert.AreEqual(GuardVerdict.Allow, g.Admit(keys[i], from[i], false, out long none), "setup " + i);
            Assert.AreEqual(6, g.PreAuthConnections);

            // a newcomer from an address that already has a connection is refused (its own address is the problem)
            Assert.AreEqual(GuardVerdict.RejectTooManyPreAuth, g.Admit(10, "10.0.0.2", false, out long e1));
            Assert.AreEqual(ConnectionGuard.NoEviction, e1);
            // the old, non-evicting entry point refuses as well
            Assert.AreEqual(GuardVerdict.RejectTooManyPreAuth, g.OnConnect(11, "10.0.0.9"));
            Assert.AreEqual(6, g.PreAuthConnections, "a refusal changes nothing");

            // a newcomer from an address with NO live connection gets in, and the most represented address pays
            GuardVerdict v = g.Admit(20, "10.0.0.9", false, out long evicted);
            Assert.AreEqual(GuardVerdict.Allow, v);
            Assert.AreEqual(1, evicted, "the oldest unproven connection of address A (3 connections)");
            Assert.AreEqual(6, g.PreAuthConnections, "one in, one out");
            Assert.AreEqual(2, g.PreAuthOf("10.0.0.1"));
            Assert.AreEqual(GuardVerdict.UnknownConnection, g.OnFrame(1), "the evicted connection is gone from the guard (the gateway disconnects it)");
            g.OnDisconnect(1); // the relay's late notification is harmless
            Assert.AreEqual(6, g.PreAuthConnections);
            Assert.AreEqual(1, metrics.Value("sm_guard_evicted_total"));

            // next newcomer: B and A both have 2; A's oldest remaining (key 3, seq 3) is older than B's (key 2, seq 2)? B's oldest is key 2 -> older: B pays
            v = g.Admit(21, "10.0.0.10", false, out evicted);
            Assert.AreEqual(GuardVerdict.Allow, v);
            Assert.AreEqual(2, evicted, "a tie goes to the address whose oldest connection is older");
        }

        [Test]
        public void AProvenConnection_IsNeverEvictedByAnUnprovenNewcomer_AndAFullPoolOfProvenHalfOpenOnesGivesWayToTheNewcomer()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 4; o.MaxPreAuthPerIp = 4; o.MaxConnectionsPerIp = 10; });
            for (int i = 1; i <= 3; i++)
            {
                g.Admit(i, "10.0.0.1", false, out _);
                g.OnProven(i); // A is the most represented address, but its connections are PROVEN
            }
            g.Admit(4, "10.0.0.2", false, out _); // B: one unproven connection; the pool (4) is full
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(5, "10.0.0.3", false, out long evicted));
            Assert.AreEqual(4, evicted, "the only unproven connection pays, although A has more connections");
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(6, "10.0.0.4", false, out evicted));
            Assert.AreEqual(5, evicted, "the next newcomer pays with the previous newcomer (unproven too), never with A");
            g.OnProven(6);
            // (final verify F1: proof of address is not proof of honesty. Every connection in the pool is proven now, but none of them has finished its hello: an address that holds nothing is still let in, at the cost of
            // the oldest half-open socket of the address that holds the most; the pool used to be pinnable for ever by a few real addresses that echo a cookie and go silent)
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(7, "10.0.0.5", false, out evicted), "every connection in the pool is proven now, but half-open: the newcomer is not refused");
            Assert.AreEqual(1, evicted, "the oldest half-open socket of the address that holds the most (A) gives way");
            Assert.AreEqual(4, g.PreAuthConnections);
            Assert.AreEqual(2, g.PreAuthOf("10.0.0.1"));
        }

        [Test]
        public void TheNetworkPool_EvictsWithinTheNetwork_AndLeavesOtherNetworksAlone()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthPerCoarse = 4; o.MaxPreAuthPerIp = 4; o.MaxPreAuthTotal = 1000; o.MaxConnectionsPerIp = 10; });
            g.Admit(1, "20.0.0.1", false, out _);
            g.Admit(2, "20.0.0.2", false, out _);
            g.Admit(3, "20.0.0.2", false, out _);
            g.Admit(4, "20.0.0.3", false, out _);
            // another network whose address holds MORE unproven connections than any address of the full /24 (three against two): were the victim chosen among all of them, it would pay for the /24's newcomer
            g.Admit(50, "30.0.0.1", false, out _);
            g.Admit(51, "30.0.0.1", false, out _);
            g.Admit(52, "30.0.0.1", false, out _);
            Assert.AreEqual(GuardVerdict.RejectTooManyPreAuth, g.OnConnect(5, "20.0.0.4"), "the /24 pool is full: the plain entry point refuses");
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(5, "20.0.0.4", false, out long evicted));
            Assert.AreEqual(2, evicted, "inside the /24: the address with the most connections (20.0.0.2) pays with its oldest, although another network has an address with more");
            Assert.AreEqual(3, g.PreAuthOf("30.0.0.1"), "the other network was not touched");
            // an address of the /24 that already has a connection cannot push anybody out
            Assert.AreEqual(GuardVerdict.RejectTooManyPreAuth, g.Admit(6, "20.0.0.1", false, out evicted));
        }

        [Test]
        public void AFloodOfIdleSockets_CannotLockOutAnAddressWithNothingHere_UnderTheDefaultCaps()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 200; });
            // 70 attacker addresses hold 3 idle connections each: the pool (200) is full
            long key = 0;
            for (int a = 0; a < 70; a++)
                for (int c = 0; c < 3; c++)
                {
                    GuardVerdict v = g.Admit(key++, "198.51.100." + (a + 1), false, out _);
                    if (a * 3 + c < 200)
                        Assert.AreEqual(GuardVerdict.Allow, v);
                }
            Assert.AreEqual(200, g.PreAuthConnections);
            // honest players arrive, one per address: all of them get in
            for (int h = 0; h < 40; h++)
            {
                Assert.AreEqual(GuardVerdict.Allow, g.Admit(10_000 + h, "203.0.113." + (h + 1), false, out long evicted), "honest player " + h);
                Assert.AreNotEqual(ConnectionGuard.NoEviction, evicted);
                Assert.Less(evicted, 10_000, "an attacker's connection paid, never another honest one");
            }
            Assert.AreEqual(200, g.PreAuthConnections);
        }

        // ================================================================== shared addresses
        [Test]
        public void ThreeDistinctAccountsFromOneAddress_MakeItShared_RaiseItsCaps_AndBanItOnlyForAFloodFourTimesLarger_UntilTheHourPasses()
        {
            // CHANGED ON PURPOSE (verification finding V5). Authentication implies a proven connection, so the votes for "shared" now come from PROVEN connections only (an unproven one that "authenticated" cannot vouch for
            // an address), and a shared address is no longer immune from a ban: it is banned by a flood SharedBanFactor (4) times larger than an ordinary address needs. An attacker who makes three accounts must not
            // thereby make its own address unbannable.
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxConnectionsPerIp = 2; o.MaxPreAuthPerIp = 1; o.KickScore = 4; o.BanScore = 8; o.AddressKickWeight = 5; o.AddressBanScore = 5; });
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(1, "9.9.9.9"));
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(2, "9.9.9.9"), "one unauthenticated connection per address at first");
            g.OnProven(1);
            g.OnAuthenticated(1, "account-a");
            g.OnAuthenticated(1, "account-a"); // the same account again does not count twice
            Assert.IsFalse(g.IsShared("9.9.9.9"));
            Assert.IsTrue(g.HasRecentAuthentication("9.9.9.9"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(2, "9.9.9.9"));
            g.OnProven(2);
            g.OnAuthenticated(2, "account-b");
            Assert.IsFalse(g.IsShared("9.9.9.9"), "two accounts are a household, not a shared address");
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(3, "9.9.9.9"), "two connections per address");
            g.OnDisconnect(1);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(3, "9.9.9.9"));
            g.OnProven(3);
            g.OnAuthenticated(3, "account-c");
            Assert.IsTrue(g.IsShared("9.9.9.9"), "three distinct accounts within an hour");
            // x4 connections (8), x2 unauthenticated (2)
            int admitted = 0;
            for (int i = 0; i < 20; i++)
                if (g.OnConnect(100 + i, "9.9.9.9") == GuardVerdict.Allow)
                    admitted++;
            Assert.AreEqual(2, admitted, "two more unauthenticated (x2): eight connections in total is the cap (x4), and the pre-auth cap is two");

            // abuse by a PROVEN connection of a shared address is a kick; a ban needs a flood four times larger than the ordinary ban score (8 here: 32)
            long victim = 100;
            g.OnProven(victim);
            Assert.AreEqual(GuardVerdict.Kick, g.Strike(victim, "abuse", 5), "kicked");
            Assert.AreEqual(GuardVerdict.Kick, g.Strike(victim, "abuse", 20), "score 25: far past the ordinary ban score (8), still below the shared address's (32)");
            Assert.IsFalse(g.Bans.IsBanned("9.9.9.9", out _), "the penalty goes to the connection");
            Assert.AreEqual(GuardVerdict.Allow, g.OnKicked(victim, "abuse"), "a reported kick of a shared address adds one kick to its score, far from the shared ban line (20)");
            Assert.IsFalse(g.Bans.IsBanned("9.9.9.9", out _));
            Assert.AreEqual(GuardVerdict.Ban, g.Strike(victim, "abuse", 50), "a flood several times larger than an ordinary ban: a shared address is not immune");
            Assert.IsTrue(g.Bans.IsBanned("9.9.9.9", out _));
            g.Bans.Unban("9.9.9.9");
            // the hour passes: not shared any more (and the guard forgot who they were)
            clock.Now += 3_600_001;
            Assert.IsFalse(g.IsShared("9.9.9.9"));
            Assert.IsFalse(g.HasRecentAuthentication("9.9.9.9"));
        }

        [Test]
        public void TheAccountsOfASharedAddress_AreRememberedAsHashes_AndTheTableIsBounded()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxTrackedKeys = 1000; o.MaxConnectionsPerIp = 100; o.MaxPreAuthPerIp = 100; });
            for (int i = 0; i < 50_000; i++)
            {
                Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(i, "70." + (i / 65536 % 256) + "." + (i / 256 % 256) + "." + (i % 256)));
                g.OnAuthenticated(i, "acc-" + i);
                g.OnDisconnect(i);
                clock.Now += 10;
            }
            // the guard did not keep 50,000 rows (it keeps at most MaxTrackedKeys, dropping the least recent)
            object accounts = typeof(ConnectionGuard).GetField("accounts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(g);
            object table = accounts.GetType().GetField("byAddress", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(accounts);
            int rows = (int)table.GetType().GetProperty("Count").GetValue(table);
            Assert.LessOrEqual(rows, 1000);
        }

        // ================================================================== attribution: a spoofed source cannot frame a victim
        [Test]
        public void StrikesOfAnUnprovenConnection_NeverReachTheAddress_SoASpoofedSourceCannotGetAVictimBanned()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.KickScore = 3; o.BanScore = 6; o.AddressKickWeight = 3; o.AddressBanScore = 3; o.MaxPreAuthPerIp = 1000; o.MaxConnectionsPerIp = 1000; o.MaxPreAuthTotal = 100_000; });
            // the attacker opens connections that CLAIM the victim's address (it cannot complete a round trip: they stay unproven) and misbehaves on each
            for (int i = 0; i < 50; i++)
            {
                Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(i, "198.51.100.7"));
                Assert.AreEqual(GuardVerdict.Kick, g.Strike(i, "bad frame", 100), "kicked: that connection is the one that misbehaved");
                Assert.AreEqual(GuardVerdict.Allow, g.OnKicked(i, "abuse"), "an unproven connection's kick is not counted against the address");
            }
            Assert.IsFalse(g.Bans.IsBanned("198.51.100.7", out _), "the victim is NOT banned");
            g.OnDisconnect(0);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(1000, "198.51.100.7"), "and can connect");
            // the same behaviour from a PROVEN connection (a real round trip: the address is the sender's) is attributed
            g.OnProven(1000);
            Assert.AreEqual(GuardVerdict.Ban, g.Strike(1000, "bad frame", 100), "proven, not shared, not logged in: banned");
            Assert.IsTrue(g.Bans.IsBanned("198.51.100.7", out _));
        }

        [Test]
        public void ABan_IsShort_IsFixed_NeverDoubles_AndOnlyHitsProvenPreAuthAddresses()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.KickScore = 3; o.BanScore = 6; });
            Assert.AreEqual(10 * 60_000, g.Options.BanMs);
            Assert.IsFalse(g.Options.BanDoubling);
            for (int round = 0; round < 4; round++)
            {
                Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(round, "198.51.100.8"));
                g.OnProven(round);
                Assert.AreEqual(GuardVerdict.Ban, g.Strike(round, "abuse", 7));
                Assert.IsTrue(g.Bans.IsBanned("198.51.100.8", out _));
                clock.Now += 10 * 60_000 - 1;
                Assert.IsTrue(g.Bans.IsBanned("198.51.100.8", out _), "still banned a millisecond before ten minutes");
                clock.Now += 2;
                Assert.IsFalse(g.Bans.IsBanned("198.51.100.8", out _), "and free after ten minutes: round " + round + " (a repeat offender does NOT wait longer)");
                g.OnDisconnect(round);
            }
            // a CONNECTION that logged in is never the reason for an address ban, whatever it does afterwards
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(100, "198.51.100.9"));
            g.OnProven(100);
            g.OnAuthenticated(100, "account-x");
            g.OnStateChanged(100, ConnectionStage.LoggedIn);
            Assert.AreEqual(GuardVerdict.Kick, g.Strike(100, "abuse", 1000), "an authenticated connection can be kicked");
            g.OnStateChanged(100, ConnectionStage.InWorld);
            Assert.AreEqual(GuardVerdict.Kick, g.Strike(100, "in-world abuse", 1000), "in-world abuse never bans an address");
            Assert.IsFalse(g.Bans.IsBanned("198.51.100.9", out _));
            // loopback and unreadable addresses are never banned either, proven or not
            long key = 200;
            foreach (string special in new[] { "127.0.0.1", "", "garbage" })
            {
                g.OnConnect(key, special);
                g.OnProven(key);
                Assert.AreEqual(GuardVerdict.Kick, g.Strike(key, "abuse", 1000), "'" + special + "' is kicked, not banned");
                g.OnDisconnect(key++);
            }
            Assert.IsFalse(g.Bans.IsBanned("loopback", out _));
            Assert.IsFalse(g.Bans.IsBanned("?", out _));
            Assert.IsFalse(g.Bans.IsBanned("", out _));
            // an operator may ban an address in any spelling (and a /64 by one of its addresses) for a fixed time, and cannot ban what is not an address
            Assert.AreEqual(60_000, g.BanAddress("[2001:db8:5:6::1]:80", 60_000, "operator"));
            Assert.IsTrue(g.Bans.IsBanned("2001:0db8:0005:0006/64", out _));
            Assert.AreEqual(0, g.BanAddress("127.0.0.1", 60_000, "operator"));
            Assert.AreEqual(0, g.BanAddress("not an address", 60_000, "operator"));
        }

        [Test]
        public void KicksOfAProvenAddress_AddUp_AcrossConnections_AndTheHandlerReportsItsKicksThroughOnKicked()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.AddressKickWeight = 3; o.AddressBanScore = 9; o.AddressDecayPerSecond = 0; });
            for (int i = 0; i < 3; i++)
            {
                g.OnConnect(i, "198.51.100.10");
                g.OnProven(i);
                GuardVerdict v = g.OnKicked(i, "too many invalid requests");
                Assert.AreEqual(i < 2 ? GuardVerdict.Allow : GuardVerdict.Ban, v, "round " + i + ": the third kick of a proven address bans it");
                g.OnDisconnect(i);
            }
            Assert.IsTrue(g.Bans.IsBanned("198.51.100.10", out _));
            // an unproven address collects nothing, however often it is kicked
            for (int i = 0; i < 10; i++)
            {
                g.OnConnect(100 + i, "198.51.100.11");
                Assert.AreEqual(GuardVerdict.Allow, g.OnKicked(100 + i, "abuse"));
                g.OnDisconnect(100 + i);
            }
            Assert.IsFalse(g.Bans.IsBanned("198.51.100.11", out _));
        }

        // ================================================================== rate limits: an honest stall is not abuse, a flood is
        [Test]
        public void AnHonestClientThatStalledAndSendsEverythingItQueuedAtOnce_IsNotPunished_AtAllHowBigTheBurst()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.PreLoginFrameBurst = 8; o.PreLoginFramesPerSecond = 4; });
            g.OnConnect(1, "198.51.100.20");
            g.OnProven(1);
            for (int burst = 0; burst < 20; burst++)
            {
                for (int i = 0; i < 500; i++) // hundreds of queued frames in the same instant
                {
                    GuardVerdict v = g.OnFrame(1);
                    Assert.That(v == GuardVerdict.Allow || v == GuardVerdict.RateLimited, "burst " + burst + " frame " + i + ": " + v);
                }
                clock.Now += 30_000; // a stall of thirty seconds, and again
            }
            Assert.IsFalse(g.Bans.IsBanned("198.51.100.20", out _));
        }

        [Test]
        public void SustainedFlooding_IsAFractionalStrike_NotARoundedUpOne()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.PreLoginFrameBurst = 1; o.PreLoginFramesPerSecond = 0.0001; o.SustainedMs = 1000; o.DropRunGapMs = 500; o.RateLimitedStrike = 0.25; o.KickScore = 1.0; o.StrikeDecayPerSecond = 0; });
            g.OnConnect(1, "198.51.100.21");
            Assert.AreEqual(GuardVerdict.Allow, g.OnFrame(1));
            Assert.AreEqual(GuardVerdict.RateLimited, g.OnFrame(1), "t=0: the run starts, not a strike");
            clock.Now += 400;
            Assert.AreEqual(GuardVerdict.RateLimited, g.OnFrame(1), "t=400");
            clock.Now += 400;
            Assert.AreEqual(GuardVerdict.RateLimited, g.OnFrame(1), "t=800: still under a second");
            clock.Now += 400;
            Assert.AreEqual(GuardVerdict.RateLimited, g.OnFrame(1), "t=1200: sustained, a quarter of a point (0.25)");
            clock.Now += 400;
            Assert.AreEqual(GuardVerdict.RateLimited, g.OnFrame(1), "t=1600: 0.50");
            clock.Now += 400;
            Assert.AreEqual(GuardVerdict.RateLimited, g.OnFrame(1), "t=2000: 0.75 (three quarters are NOT rounded up to a whole point and a kick)");
            clock.Now += 400;
            Assert.AreEqual(GuardVerdict.Kick, g.OnFrame(1), "t=2400: 1.00 is the kick score");
        }

        [Test]
        public void ARunOfDropsThatPausesLongerThanTheGap_StartsOver()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.PreLoginFrameBurst = 1; o.PreLoginFramesPerSecond = 0.0001; o.SustainedMs = 2000; o.DropRunGapMs = 1000; o.RateLimitedStrike = 10; o.KickScore = 5; });
            g.OnConnect(1, "198.51.100.22");
            g.OnFrame(1);
            for (int i = 0; i < 100; i++)
            {
                Assert.AreEqual(GuardVerdict.RateLimited, g.OnFrame(1), "a drop after every pause longer than the gap is the start of a new run: no strike");
                clock.Now += 1500;
            }
            // without pauses the same pacing IS sustained
            for (int i = 0; i < 3; i++)
            {
                g.OnFrame(1);
                clock.Now += 900;
            }
            Assert.AreEqual(GuardVerdict.Kick, g.OnFrame(1));
        }

        [Test]
        public void ByteBuckets_LimitWhatAConnectionMaySend_BeforeAndAfterLogin_AndAnAddressBeforeLogin()
        {
            var clock = new Clock();
            var metrics = new TestMetrics();
            ConnectionGuard g = Guard(clock, o =>
            {
                o.PreLoginBytesBurst = 8192; o.PreLoginBytesPerSecond = 4096; o.PreLoginFrameBurst = 1000; o.PreLoginFramesPerSecond = 1000;
                o.BytesBurst = 65536; o.BytesPerSecond = 32768; o.FrameBurst = 1000; o.FramesPerSecond = 1000;
                o.PreAuthBytesBurstPerAddress = 32768; o.PreAuthBytesPerSecondPerAddress = 16384; o.SustainedMs = 1_000_000;
                o.MaxPreAuthPerIp = 10; o.MaxConnectionsPerIp = 10;
            }, metrics);
            // before login: 8 KiB burst, then 4 KiB a second
            g.OnConnect(1, "198.51.100.30");
            int passed = 0;
            for (int i = 0; i < 20; i++)
                if (g.OnFrame(1, 1024) == GuardVerdict.Allow)
                    passed++;
            Assert.AreEqual(8, passed, "eight 1 KiB frames in the burst");
            clock.Now += 1000;
            passed = 0;
            for (int i = 0; i < 20; i++)
                if (g.OnFrame(1, 1024) == GuardVerdict.Allow)
                    passed++;
            Assert.AreEqual(4, passed, "4 KiB more a second later");
            Assert.Greater(metrics.Value("sm_guard_frames_dropped_total{reason=\"bytes\"}"), 20);

            // once logged in the limits are wider: 64 KiB burst, 32 KiB a second
            g.OnConnect(2, "198.51.100.31");
            g.OnAuthenticated(2, "someone");
            g.OnStateChanged(2, ConnectionStage.LoggedIn);
            passed = 0;
            for (int i = 0; i < 100; i++)
                if (g.OnFrame(2, 1024) == GuardVerdict.Allow)
                    passed++;
            Assert.AreEqual(64, passed, "sixty-four 1 KiB frames after login");

            // an address's unauthenticated connections together: 32 KiB burst, 16 KiB a second (each connection alone would be allowed 8 KiB)
            var conns = new List<long>();
            for (int c = 0; c < 6; c++)
            {
                g.OnConnect(100 + c, "198.51.100.32");
                conns.Add(100 + c);
            }
            passed = 0;
            for (int i = 0; i < 8; i++)
                foreach (long c in conns)
                    if (g.OnFrame(c, 1024) == GuardVerdict.Allow)
                        passed++;
            Assert.AreEqual(32, passed, "six connections of one address share 32 KiB, not 6 x 8 KiB");
            Assert.Greater(metrics.Value("sm_guard_frames_dropped_total{reason=\"address_bytes\"}"), 0);
        }

        // ================================================================== deadlines
        [Test]
        public void Deadlines_AreOnePerStage_AndEachConnectionIsReportedOncePerStage()
        {
            var clock = new Clock();
            var metrics = new TestMetrics();
            ConnectionGuard g = Guard(clock, null, metrics);
            Assert.AreEqual(3000, g.Options.FirstFrameDeadlineMs);
            Assert.AreEqual(5000, g.Options.ChannelUpDeadlineMs);
            Assert.AreEqual(60_000, g.Options.LoginDeadlineMs);
            Assert.AreEqual(300_000, g.Options.LoggedInIdleMs);
            Assert.AreEqual(45_000, g.Options.EnteringDeadlineMs);

            // first frame: 3 s
            g.OnConnect(1, "198.51.100.40");
            clock.Now += 3000;
            CollectionAssert.IsEmpty(g.Overdue());
            clock.Now += 1;
            CollectionAssert.AreEqual(new long[] { 1 }, g.Overdue());
            CollectionAssert.IsEmpty(g.Overdue(), "reported once");
            g.OnDisconnect(1);

            // channel up: 5 s after connecting (it sent a frame, so the first-frame deadline is met)
            g.OnConnect(2, "198.51.100.41");
            g.OnFrame(2);
            clock.Now += 5000;
            CollectionAssert.IsEmpty(g.Overdue());
            clock.Now += 1;
            CollectionAssert.AreEqual(new long[] { 2 }, g.Overdue());
            g.OnDisconnect(2);

            // login: 60 s from the moment the channel came up
            g.OnConnect(3, "198.51.100.42");
            g.OnFrame(3);
            clock.Now += 4000;
            g.OnProven(3);
            g.OnStateChanged(3, ConnectionStage.Secure);
            clock.Now += 59_999;
            CollectionAssert.IsEmpty(g.Overdue());
            clock.Now += 2;
            CollectionAssert.AreEqual(new long[] { 3 }, g.Overdue());
            g.OnDisconnect(3);

            // logged in: idle 300 s (a frame of any kind resets it)
            g.OnConnect(4, "198.51.100.43");
            g.OnAuthenticated(4, "x");
            g.OnStateChanged(4, ConnectionStage.LoggedIn);
            clock.Now += 299_000;
            g.OnFrame(4, 10);
            clock.Now += 299_000;
            CollectionAssert.IsEmpty(g.Overdue(), "598 s since login but 299 s since the last frame");
            clock.Now += 2000;
            CollectionAssert.AreEqual(new long[] { 4 }, g.Overdue());
            g.OnDisconnect(4);

            // entering: 45 s in that stage, whatever the client says meanwhile
            g.OnConnect(5, "198.51.100.44");
            g.OnAuthenticated(5, "x");
            g.OnStateChanged(5, ConnectionStage.Entering);
            clock.Now += 30_000;
            g.OnFrame(5, 10);
            clock.Now += 15_001;
            CollectionAssert.AreEqual(new long[] { 5 }, g.Overdue());
            g.OnDisconnect(5);

            // in the world: no deadline at all; redirecting: 30 s
            g.OnConnect(6, "198.51.100.45");
            g.OnAuthenticated(6, "x");
            g.OnStateChanged(6, ConnectionStage.InWorld);
            g.OnConnect(7, "198.51.100.46");
            g.OnAuthenticated(7, "x");
            g.OnStateChanged(7, ConnectionStage.Redirecting);
            clock.Now += 3_000_000;
            CollectionAssert.AreEqual(new long[] { 7 }, g.Overdue());
            Assert.AreEqual(1, metrics.Value("sm_guard_deadline_total{reason=\"first_frame\"}"));
            Assert.AreEqual(1, metrics.Value("sm_guard_deadline_total{reason=\"channel_up\"}"));
            Assert.AreEqual(1, metrics.Value("sm_guard_deadline_total{reason=\"login\"}"));
            Assert.AreEqual(1, metrics.Value("sm_guard_deadline_total{reason=\"idle\"}"));
            Assert.AreEqual(1, metrics.Value("sm_guard_deadline_total{reason=\"entering\"}"));
            Assert.AreEqual(1, metrics.Value("sm_guard_deadline_total{reason=\"redirecting\"}"));
        }

        [Test]
        public void TheHostsOwnClient_GetsRoomyDeadlines_SoAnEditorThatFreezesForAFewSecondsStillLogsIn()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock);
            g.Admit(1, "127.0.0.1", true, out _);
            g.Admit(2, "127.0.0.1", false, out _);
            clock.Now += 10_000;
            CollectionAssert.AreEqual(new long[] { 2 }, g.Overdue(), "a remote loopback claim gets no such grace; the local client has ten times the time");
            clock.Now += 25_000;
            CollectionAssert.AreEqual(new long[] { 1 }, g.Overdue());
        }

        // ================================================================== defence levels
        [Test]
        public void ElevatedHalvesTheCaps_UnderAttackQuartersTheUnknownPool_AndANormalLevelRestoresThem()
        {
            var clock = new Clock();
            // per-address caps: a fresh guard at each level, one address, authenticating each connection so the pre-auth cap and the connection cap can be told apart
            int Preauth(DefenseLevel level)
            {
                ConnectionGuard g = Guard(clock, o => { o.MaxConnectionsPerIp = 8; o.MaxPreAuthPerIp = 4; o.MaxPreAuthTotal = 1000; });
                g.Defense.Set(level);
                int n = 0;
                for (int i = 0; i < 50; i++)
                    if (g.OnConnect(i, "10.1.1.1") == GuardVerdict.Allow)
                        n++;
                return n;
            }
            int Total(DefenseLevel level)
            {
                ConnectionGuard g = Guard(clock, o => { o.MaxConnectionsPerIp = 8; o.MaxPreAuthPerIp = 4; o.MaxPreAuthTotal = 1000; });
                g.Defense.Set(level);
                int n = 0;
                for (int i = 0; i < 50; i++)
                    if (g.OnConnect(i, "10.1.1.1") == GuardVerdict.Allow)
                    {
                        n++;
                        g.OnAuthenticated(i, "the-same-account"); // ONE account: the address does not become 'shared' (that would raise its caps)
                    }
                return n;
            }
            Assert.AreEqual(4, Preauth(DefenseLevel.Normal));
            Assert.AreEqual(2, Preauth(DefenseLevel.Elevated), "elevated: halved");
            Assert.AreEqual(2, Preauth(DefenseLevel.UnderAttack), "under attack: the general caps stay halved");
            Assert.AreEqual(8, Total(DefenseLevel.Normal));
            Assert.AreEqual(4, Total(DefenseLevel.Elevated));
            Assert.AreEqual(4, Total(DefenseLevel.UnderAttack));

            // the pool shared by unreadable addresses: 40 normally, 20 elevated, 10 under attack
            int Unknown(DefenseLevel level)
            {
                ConnectionGuard h = Guard(clock, o => { o.MaxConnectionsUnknownAddress = 64; o.MaxPreAuthUnknownAddress = 40; o.MaxPreAuthTotal = 1000; });
                h.Defense.Set(level);
                int n = 0;
                for (int i = 0; i < 100; i++)
                    if (h.OnConnect(i, "") == GuardVerdict.Allow)
                        n++;
                return n;
            }
            Assert.AreEqual(40, Unknown(DefenseLevel.Normal));
            Assert.AreEqual(20, Unknown(DefenseLevel.Elevated));
            Assert.AreEqual(10, Unknown(DefenseLevel.UnderAttack), "under attack: a quarter");

            // the level can change while connections are open: nobody already in is thrown out, and going back to normal restores the room
            ConnectionGuard live = Guard(clock, o => { o.MaxConnectionsUnknownAddress = 64; o.MaxPreAuthUnknownAddress = 40; o.MaxPreAuthTotal = 1000; });
            for (int i = 0; i < 40; i++)
                Assert.AreEqual(GuardVerdict.Allow, live.OnConnect(i, ""));
            live.Defense.Set(DefenseLevel.UnderAttack);
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, live.OnConnect(100, ""), "40 are in: a pool quartered to ten admits nobody new");
            Assert.AreEqual(40, live.Connections, "and nobody is thrown out");
            live.Defense.Set(DefenseLevel.Normal);
            live.OnDisconnect(0);
            Assert.AreEqual(GuardVerdict.Allow, live.OnConnect(101, ""));
        }

        [Test]
        public void TheSameConnectionTwice_IsOne_AndDisconnectingTwice_DoesNotCorruptTheCounts()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock);
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(1, "198.51.100.50", false, out _));
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(1, "198.51.100.50", false, out _));
            Assert.AreEqual(1, g.Connections);
            Assert.AreEqual(1, g.ConnectionsOf("198.51.100.50"));
            g.OnDisconnect(1);
            g.OnDisconnect(1);
            g.OnAuthenticated(1, "x");
            g.OnProven(1);
            g.OnStateChanged(1, ConnectionStage.InWorld);
            Assert.AreEqual(0, g.Connections);
            Assert.AreEqual(0, g.PreAuthConnections);
            Assert.AreEqual(0, g.PreAuthOf("198.51.100.50"));
            Assert.AreEqual(GuardVerdict.UnknownConnection, g.OnFrame(1));
            Assert.AreEqual(GuardVerdict.UnknownConnection, g.Strike(1, "x"));
            Assert.AreEqual(GuardVerdict.UnknownConnection, g.OnCookieRequest(1));
            Assert.AreEqual(GuardVerdict.UnknownConnection, g.OnHandshakeAttempt(1));
            Assert.IsNull(g.AddressOf(1));
        }

        [Test]
        public void EveryMetricLabel_ComesFromAFixedSet_NeverFromAnAddressOrAnAccount()
        {
            var clock = new Clock();
            var metrics = new TestMetrics();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthPerIp = 1; o.MaxConnectionsPerIp = 2; o.MaxPreAuthTotal = 5; }, metrics, null, false);
            var rng = new DeterministicRandom("labels");
            var b = new byte[4];
            for (int i = 0; i < 3000; i++)
            {
                rng.GetBytes(b);
                string address = i % 5 == 0 ? "" : i % 7 == 0 ? "2001:db8:" + b[0] + ":" + b[1] + "::" + b[2] : b[0] + "." + b[1] + "." + b[2] + "." + b[3];
                g.OnConnect(i, address);
                g.OnFrame(i, b[3] * 20);
                g.Strike(i, "reason " + b[1] + " for " + address, 0.3);
                if (i % 3 == 0)
                    g.OnAuthenticated(i, "account-" + b[2]);
                clock.Now += b[0];
            }
            g.Overdue();
            var allowed = new Regex(@"^sm_guard_(rejected_total\{reason=""(banned|per_address|preauth_per_address|preauth_per_network|preauth_total|total_connections|connect_rate_address|connect_rate_network)""\}|deadline_total\{reason=""(first_frame|channel_up|login|idle|entering|redirecting)""\}|frames_dropped_total\{reason=""(rate|bytes|address_bytes)""\}|kicks_total|bans_total|evicted_total|unknown_address_total|loopback_claim_total|connections|preauth_connections)$");
            foreach (string name in metrics.Names())
                Assert.IsTrue(allowed.IsMatch(name), "a metric name outside the fixed set: " + name);
            Assert.Greater(metrics.Names().Count, 8);
        }

        [Test]
        public void ARefusalFlood_BecomesAFewLogLinesAndACounter_NotAWallOfText()
        {
            var clock = new Clock();
            var sink = new ListSink();
            var metrics = new TestMetrics();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthPerIp = 1; }, metrics, sink);
            g.OnConnect(1, "198.51.100.60");
            for (int i = 0; i < 20_000; i++)
                g.OnConnect(100 + i, "198.51.100.60");
            int lines = sink.Lines.Count(l => l.Contains("connection refused"));
            Assert.LessOrEqual(lines, 5, "five lines in a second, whatever the flood");
            Assert.AreEqual(20_000, metrics.Value("sm_guard_rejected_total{reason=\"preauth_per_address\"}"), "but every refusal is counted");
            clock.Now += 61_000;
            g.OnConnect(999_999, "198.51.100.60");
            Assert.IsTrue(sink.Lines.Any(l => l.Contains("left out of the log") && l.Contains("preauth_per_address")), "and a summary says how many were left out");
        }

        // ================================================================== memory and threads
        [Test]
        public void TheGuardsTablesAreBounded_WhateverAddressesAnAttackerInvents()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxTrackedKeys = 1000; o.MaxPreAuthPerIp = 1000; o.MaxConnectionsPerIp = 1000; o.MaxPreAuthTotal = 1_000_000; o.MaxPreAuthPerCoarse = 1_000_000; });
            var rng = new DeterministicRandom("memory");
            var b = new byte[8];
            for (int i = 0; i < 100_000; i++)
            {
                rng.GetBytes(b);
                string address = i % 2 == 0 ? b[0] + "." + b[1] + "." + b[2] + "." + b[3] : "2001:db8:" + (b[0] << 8 | b[1]).ToString("x") + ":" + (b[2] << 8 | b[3]).ToString("x") + "::1";
                g.OnConnect(i, address);
                g.Strike(i, "x", 0.01);
                g.OnDisconnect(i);
                clock.Now += 1;
            }
            foreach (string field in new[] { "connectPerAddress", "connectPerNetwork", "preAuthBytes" })
            {
                object limiter = typeof(ConnectionGuard).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(g);
                int rows = (int)limiter.GetType().GetProperty("Count").GetValue(limiter);
                Assert.LessOrEqual(rows, 1000, field);
            }
            Assert.AreEqual(0, g.Connections);
            Assert.AreEqual(0, g.PreAuthConnections);
        }

        [Test]
        public void ManyThreadsAdmittingAuthenticatingStrikingAndDisconnecting_LeaveTheCountsExact()
        {
            ConnectionGuard g = new ConnectionGuard(Relaxed(o => { o.MaxPreAuthTotal = 64; o.MaxPreAuthPerIp = 8; o.MaxConnectionsPerIp = 16; }));
            long nextKey = 0;
            int errors = 0;
            var threads = new List<Thread>();
            for (int t = 0; t < 6; t++)
            {
                int seed = t;
                var th = new Thread(() =>
                {
                    var rng = new Random(seed * 7919 + 1);
                    try
                    {
                        for (int i = 0; i < 4000; i++)
                        {
                            long key = Interlocked.Increment(ref nextKey);
                            string address = "198.51.100." + rng.Next(1, 30);
                            GuardVerdict v = g.Admit(key, address, false, out long evicted);
                            if (evicted != ConnectionGuard.NoEviction)
                                g.OnDisconnect(evicted);
                            if (v != GuardVerdict.Allow)
                                continue;
                            switch (rng.Next(5))
                            {
                                case 0: g.OnProven(key); break;
                                case 1: g.OnAuthenticated(key, "acc" + rng.Next(40)); break;
                                case 2: g.Strike(key, "x", 0.5); break;
                                case 3: g.OnFrame(key, rng.Next(2000)); break;
                                default: g.OnStateChanged(key, ConnectionStage.Secure); break;
                            }
                            if (rng.Next(3) > 0)
                                g.OnDisconnect(key);
                        }
                    }
                    catch (Exception)
                    {
                        Interlocked.Increment(ref errors);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000));
            Assert.AreEqual(0, errors);
            Assert.GreaterOrEqual(g.PreAuthConnections, 0);
            Assert.LessOrEqual(g.PreAuthConnections, 64);
            // disconnect whatever is left: every counter returns to zero
            for (long k = 1; k <= Interlocked.Read(ref nextKey); k++)
                g.OnDisconnect(k);
            Assert.AreEqual(0, g.Connections);
            Assert.AreEqual(0, g.PreAuthConnections);
            for (int a = 1; a < 30; a++)
            {
                Assert.AreEqual(0, g.PreAuthOf("198.51.100." + a));
                Assert.AreEqual(0, g.ConnectionsOf("198.51.100." + a));
            }
        }
    }
}
#endif
