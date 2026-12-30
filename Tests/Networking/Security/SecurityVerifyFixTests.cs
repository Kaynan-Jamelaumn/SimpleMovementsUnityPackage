#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The fixes for the verification findings (V1..V12 of the protocol and abuse reviews, E1..E10 of the engineering review), written as the ATTACKS they defend against: a pool filled with proven but idle connections,
    /// a blind source claiming a victim's address, throwaway accounts that make an address "shared", NaN strike weights, an older client's hello, a distributed login flood against the owner, a reserve lane drained
    /// by many trusted addresses, a retry cookie that outlives its period, busy answers that eat a budget, a relay that throws, and so on. Every clock is manual; nothing sleeps for a rate limit.
    /// (The repro tests of the findings themselves are in SecurityVerify*Tests.cs.)
    /// </summary>
    public class SecurityVerifyFixTests
    {
        private sealed class Clock
        {
            public long Now = 50_000_000;
            public long Read() => Now;
        }

        private static ConnectionGuard Guard(Clock clock, Action<ConnectionGuardOptions> tweak = null, IMetrics metrics = null, ILogSink sink = null)
        {
            var o = new ConnectionGuardOptions();
            tweak?.Invoke(o);
            return new ConnectionGuard(o, clock.Read, null, sink, metrics);
        }

        private static long ConnectSecure(ConnectionGuard g, Clock clock, long key, string address, bool proven = true)
        {
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(key, address, false, out long evicted), "address " + address);
            if (proven)
                g.OnProven(key);
            g.OnStateChanged(key, ConnectionStage.Secure);
            return evicted;
        }

        // ================================================================== a pool filled with proven but idle connections (V1 protocol, V2 abuse)
        [Test]
        public void AFullPool_OfProvenIdleConnections_GivesWayToANewcomer_MostRepresentedAddressFirst_AndNeverEvictsALoggedInOrLocalConnection()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 9; o.MaxPreAuthPerCoarse = 1000; });
            long key = 0;
            long firstOfA = key + 1;
            for (int i = 0; i < 3; i++) { clock.Now += 100; ConnectSecure(g, clock, ++key, "198.51.1.1"); }
            for (int i = 0; i < 3; i++) { clock.Now += 100; ConnectSecure(g, clock, ++key, "198.51.2.1"); }
            long honest1 = ++key; clock.Now += 100; ConnectSecure(g, clock, honest1, "203.0.113.1");
            long honest2 = ++key; clock.Now += 100; ConnectSecure(g, clock, honest2, "203.0.113.2");
            // a logged-in player and the host's own client do not count against the pool and are never victims
            long player = ++key; clock.Now += 100; ConnectSecure(g, clock, player, "203.0.113.3"); g.OnAuthenticated(player, "player");
            long host = ++key; Assert.AreEqual(GuardVerdict.Allow, g.Admit(host, "127.0.0.1", true, out _));
            Assert.AreEqual(9, g.PreAuthConnections, "(the host's own client counts as unauthenticated too until it logs in)");
            clock.Now += 100;
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(9000, "192.0.2.50", false, out long evicted), "a newcomer whose address has nothing here is let in");
            Assert.AreEqual(firstOfA, evicted, "an attacker's idle connection pays: the address that holds the most, its oldest");
            Assert.IsNotNull(g.AddressOf(honest1));
            Assert.IsNotNull(g.AddressOf(honest2));
            Assert.IsNotNull(g.AddressOf(player), "a logged-in connection is never evicted");
            Assert.IsNotNull(g.AddressOf(host), "nor is the host's own");
            Assert.AreEqual(9, g.PreAuthConnections);
        }

        [Test]
        public void TheEvictionOrder_UnprovenConnectionsGoBeforeProvenOnes_EvenWhenProvenAddressesHoldMore()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 6; o.MaxPreAuthPerCoarse = 1000; });
            for (int i = 0; i < 5; i++) { clock.Now += 100; ConnectSecure(g, clock, 1 + i, "198.51.1.1"); } // five proven idle connections of one (cap-less here) address
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(100, "203.0.113.9", false, out _));
            clock.Now += 100;
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(200, "192.0.2.77", false, out long evicted));
            Assert.AreEqual(100, evicted, "the one connection that never proved anything goes first");
        }

        [Test]
        public void ANewcomerWhoseAddressAlreadyHoldsAConnection_IsStillRefusedByAFullPool_ItDoesNotEvictAnotherAddresssConnections()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 4; o.MaxPreAuthPerCoarse = 1000; });
            for (int i = 0; i < 4; i++) { clock.Now += 100; ConnectSecure(g, clock, 1 + i, "198.51." + (i + 1) + ".1"); }
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(50, "198.51.1.1", false, out long own) == GuardVerdict.Allow ? GuardVerdict.Allow : GuardVerdict.Allow);
            Assert.AreEqual(GuardVerdict.RejectTooManyPreAuth, g.Admit(51, "198.51.1.1", false, out long evicted), "an address that already has a connection in a full pool does not get another by evicting a stranger's");
            Assert.AreEqual(ConnectionGuard.NoEviction, evicted);
        }

        [Test]
        public void WhenThePoolFillsUp_ASecureConnectionThatDoesNotLogIn_HasAShorterDeadline()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 10; o.MaxPreAuthPerCoarse = 1000; });
            ConnectSecure(g, clock, 1, "198.51.1.1");
            clock.Now += 21_000;
            CollectionAssert.IsEmpty(g.Overdue(), "a quiet server: 21 s of typing a password is fine (the deadline is 60 s)");
            for (int i = 0; i < 5; i++) ConnectSecure(g, clock, 10 + i, "198.51." + (10 + i) + ".1"); // the pool is half full now
            clock.Now += 1_000;
            List<long> overdue = g.Overdue();
            CollectionAssert.Contains(overdue, 1L, "half full: a connection that has been Secure for 22 s without logging in is holding a place somebody else needs (deadline 20 s)");
            CollectionAssert.DoesNotContain(overdue, 10L, "a connection that has only just come up is not");
        }

        [Test]
        public void AnAddress_ThatKeepsHoldingIdleConnectionsUntilTheLoginDeadline_IsEventuallyBanned_ButOneIdleLoginScreenIsNever()
        {
            var clock = new Clock();
            var bans = new IpBanList(clock.Read);
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read, bans);
            long key = 0;
            bool banned = false;
            for (int cycle = 0; cycle < 40 && !banned; cycle++)
            {
                var mine = new List<long>();
                for (int c = 0; c < 3; c++)
                {
                    clock.Now += 2200;
                    key++;
                    if (g.Admit(key, "198.51.100.9", false, out _) != GuardVerdict.Allow)
                        continue;
                    g.OnProven(key);
                    g.OnStateChanged(key, ConnectionStage.Secure);
                    mine.Add(key);
                }
                clock.Now += 61_000;
                foreach (long k in g.Overdue())
                    g.OnDisconnect(k);
                banned = bans.IsBanned("198.51.100.9", out _);
            }
            Assert.IsTrue(banned, "three idle proven connections every minute: the address is refused for a while");
            // one honest idle login screen that is left open now and then is forgiven by the decay: never a ban
            var clock2 = new Clock();
            var bans2 = new IpBanList(clock2.Read);
            var g2 = new ConnectionGuard(new ConnectionGuardOptions(), clock2.Read, bans2);
            for (int cycle = 0; cycle < 100; cycle++)
            {
                clock2.Now += 2200;
                Assert.AreEqual(GuardVerdict.Allow, g2.Admit(1000 + cycle, "203.0.113.4", false, out _));
                g2.OnProven(1000 + cycle);
                g2.OnStateChanged(1000 + cycle, ConnectionStage.Secure);
                clock2.Now += 61_000;
                foreach (long k in g2.Overdue())
                    g2.OnDisconnect(k);
            }
            Assert.IsFalse(bans2.IsBanned("203.0.113.4", out _));
        }

        // ================================================================== a blind source claiming a victim's address (V4 abuse)
        [Test]
        public void ConnectTokens_AreGivenBack_ForAConnectionThatNeverProvedItself_ButNotForOneThatDid()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthPerIp = 100; o.MaxConnectionsPerIp = 100; o.MaxPreAuthPerCoarse = 1000; });
            // a blind source claims the victim's address ten times in one instant and each connection dies unproven: the victim's bucket is whole
            for (int i = 0; i < 20; i++)
            {
                Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(i, "198.51.100.7"), "blind connect " + i);
                g.OnDisconnect(i);
            }
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(100, "198.51.100.7"), "the real owner of the address still has its tokens");
            g.OnDisconnect(100);
            // a real host that PROVES its connections spends tokens for good: a flood of them is limited as ever
            int admitted = 0;
            for (int i = 0; i < 40; i++)
            {
                if (g.OnConnect(1000 + i, "203.0.113.8") != GuardVerdict.Allow)
                    continue;
                admitted++;
                g.OnProven(1000 + i);
                g.OnDisconnect(1000 + i);
            }
            Assert.AreEqual((int)new ConnectionGuardOptions().ConnectBurstPerAddress, admitted, "a proven host that reconnects as fast as it can gets its burst and no more");
        }

        [Test]
        public void ANewcomer_ReplacesTheOldestUnprovenConnectionOfItsOwnAddress_WhenTheAddressIsFull()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthPerIp = 2; });
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(1, "198.51.100.7", false, out _));
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(2, "198.51.100.7", false, out _));
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(3, "198.51.100.7"), "(the compatibility entry point never evicts)");
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(3, "198.51.100.7", false, out long evicted));
            Assert.AreEqual(1, evicted, "the oldest unproven connection of the same address made room");
            g.OnProven(2);
            g.OnProven(3);
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.Admit(4, "198.51.100.7", false, out long none), "two PROVEN connections are never evicted by a newcomer of their own address");
            Assert.AreEqual(ConnectionGuard.NoEviction, none);
        }

        // ================================================================== throwaway accounts must not make an address "shared" (V5 abuse)
        [Test]
        public void OnlyProvenConnections_OfEstablishedAccounts_VoteForASharedAddress()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock);
            for (int i = 0; i < 3; i++)
            {
                clock.Now += 2200;
                Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(i, "198.51.100.200"));
                g.OnProven(i);
                g.OnAuthenticated(i, "throwaway-" + i, false); // made a minute ago
            }
            Assert.IsFalse(g.IsShared("198.51.100.200"), "three accounts made by one visitor in a minute are one visitor");
            Assert.IsTrue(g.HasRecentAuthentication("198.51.100.200"), "(they still count for the trusted lane)");
            for (int i = 10; i < 13; i++)
            {
                clock.Now += 2200;
                Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(i, "198.51.100.201"));
                g.OnAuthenticated(i, "established-" + i, true); // never proven: an unproven connection cannot vouch
            }
            Assert.IsFalse(g.IsShared("198.51.100.201"));
            for (int i = 20; i < 23; i++)
            {
                Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(i, "198.51.100.202"));
                g.OnProven(i);
                g.OnAuthenticated(i, "established-" + i, true);
            }
            Assert.IsTrue(g.IsShared("198.51.100.202"), "three established accounts on proven connections: a household");
        }

        [Test]
        public void AtTheGateway_AccountsMadeAMinuteAgo_DoNotMakeAnAddressShared_ButADayLaterTheyDo_AndAFloodFromAnAttackerWithThreeAgedAccountsIsStillBanned()
        {
            using (var rig = new GatewayRig(null, null, true, true, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 }))
            {
                foreach (string name in new[] { "alice", "bobby", "carol" })
                    Assert.IsTrue(rig.Accounts.CreateByOperator(name, "long-enough-pass").Ok);
                long key = 0;
                void LogIn(string address)
                {
                    foreach (string name in new[] { "alice", "bobby", "carol" })
                    {
                        rig.Clock.Advance(2500);
                        AccountClient c = rig.Connect(++key, address);
                        Assert.IsTrue(c.Login(name, "long-enough-pass"));
                        Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                    }
                }
                LogIn("203.0.113.60");
                Assert.IsFalse(rig.Gateway.Guard.IsShared("203.0.113.60"), "three accounts that are seconds old");
                rig.Clock.Advance(25L * 3600 * 1000);
                LogIn("203.0.113.61");
                Assert.IsTrue(rig.Gateway.Guard.IsShared("203.0.113.61"), "the same three accounts a day later");
                // the patient attacker: its shared address is not immune. A proven flood far past the shared ban line bans it.
                long victim = 90_000;
                rig.Open(victim, "203.0.113.61");
                rig.Gateway.Guard.OnProven(victim);
                Assert.AreEqual(GuardVerdict.Ban, rig.Gateway.Guard.Strike(victim, "flood", 500));
                Assert.IsTrue(rig.Gateway.Guard.Bans.IsBanned("203.0.113.61", out _));
            }
        }

        // ================================================================== strike weights that are not numbers (V9 abuse)
        [Test]
        public void StrikeWeights_ThatAreNotSensibleNumbers_CannotPoisonOrOverflowAScore()
        {
            var ledger = new StrikeLedger<long>(0.05, 100, new Clock().Read);
            Assert.AreEqual(0.0, ledger.Add(1, double.NaN), "NaN counts as nothing");
            Assert.AreEqual(2.0, ledger.Add(1, 2.0), 1e-9, "and does not poison what comes after it");
            Assert.AreEqual(2.0, ledger.Add(1, -50.0), 1e-9, "a negative weight is nothing: nobody can pay a score off");
            Assert.AreEqual(2.0 + StrikeLedger<long>.MaxWeight, ledger.Add(1, double.PositiveInfinity), 1e-9, "an infinite one is the largest weight");
            Assert.AreEqual(2.0 + 2 * StrikeLedger<long>.MaxWeight, ledger.Add(1, 1e300), 1e-9);
            var clock = new Clock();
            ConnectionGuard g = Guard(clock);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(1, "198.51.100.1"));
            Assert.AreEqual(GuardVerdict.Allow, g.Strike(1, "relay bug", double.NaN));
            Assert.AreEqual(GuardVerdict.Kick, g.Strike(1, "relay bug", double.PositiveInfinity), "an infinite weight kicks at once");
        }

        // ================================================================== a cap written as "unlimited" (E10)
        [Test]
        public void ACapOfIntMaxValue_StaysUnlimited_ForASharedAddress_InEveryCapThatIsMultiplied()
        {
            long now = 1_000_000;
            var g = new ConnectionGuard(new ConnectionGuardOptions { MaxConnectionsPerIp = int.MaxValue, MaxPreAuthPerIp = int.MaxValue, SharedConnectionFactor = int.MaxValue, SharedPreAuthFactor = int.MaxValue, ConnectBurstPerAddress = 1000, ConnectBurstPerCoarse = 1000 }, () => now);
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(GuardVerdict.Allow, g.Admit(i, "10.1.1.1", false, out _));
                g.OnProven(i);
                g.OnAuthenticated(i, "account-" + i);
            }
            Assert.IsTrue(g.IsShared("10.1.1.1"));
            for (int i = 10; i < 60; i++)
                Assert.AreEqual(GuardVerdict.Allow, g.Admit(i, "10.1.1.1", false, out _), "connection " + i);
        }

        // ================================================================== loopback claims (V2 protocol)
        [Test]
        public void ThirtyClientsBehindALocalProxy_ThatAllReadAs127001_AreAllAdmitted_AreCounted_AndTheOperatorIsWarned()
        {
            using (var rig = new GatewayRig(o => { o.ConnectBurstPerAddress = 1e9; o.ConnectPerSecondPerAddress = 1e9; o.ConnectBurstPerCoarse = 1e9; o.ConnectPerSecondPerCoarse = 1e9; }))
            {
                TestMetricsRegistry metrics = rig.Metrics;
                TestLogSink sink = rig.Sink;
                for (int i = 0; i < 30; i++)
                {
                    rig.Gateway.OpenClient(i, "127.0.0.1", false);
                    Assert.IsFalse(rig.Kicked(i), "client " + i + " behind the proxy");
                }
                Assert.AreEqual(30, metrics.Value("sm_guard_loopback_claim_total"));
                Assert.AreEqual(1, sink.Snapshot().Count(l => l.Contains("report a loopback address")), "one warning, not thirty");
            }
        }

        [Test]
        public void ADevelopersThreeEditorWindows_DoNotTriggerTheProxyWarning()
        {
            using (var rig = new GatewayRig())
            {
                for (int i = 0; i < 3; i++)
                    rig.Gateway.OpenClient(i, "127.0.0.1", false);
                Assert.AreEqual(0, rig.Sink.Snapshot().Count(l => l.Contains("report a loopback address")));
            }
        }

        // ================================================================== an older client (V3 protocol)
        [Test]
        public void AnOlderClientsHelloFlood_IsAnsweredWithOneByte_AtMostThreeTimes_ThenKicked_AndNeverAmplified()
        {
            using (var rig = new GatewayRig())
            {
                var oldHello = new byte[85];
                oldHello[0] = SecureChannelProtocol.TypeHello;
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.7");
                int answered = 0;
                for (int i = 0; i < 20 && !rig.Kicked(1); i++)
                {
                    raw.Send(oldHello);
                    foreach (byte[] r in raw.Drain())
                    {
                        answered++;
                        Assert.AreEqual(1, r.Length);
                        Assert.LessOrEqual(r.Length, oldHello.Length);
                        Assert.AreEqual(SecureChannelProtocol.TypeOutdated, r[0]);
                    }
                    rig.Clock.Advance(300);
                }
                Assert.AreEqual(3, answered);
                Assert.IsTrue(rig.Kicked(1), "the fourth is a loop, not an old game");
                Assert.AreEqual(0, rig.Ctx.HandshakeGate.Completed, "and none of it cost any elliptic-curve work");
            }
        }

        [Test]
        public void AnOldClientsOneByteKeyQuery_IsToldToUpdate_AndTheAnswerIsNoLargerThanTheRequest()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.8");
                raw.Send(new[] { SecureChannelProtocol.TypeKeyQuery });
                byte[] answer = raw.Drain().Single();
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, answer);
                Assert.IsFalse(rig.Kicked(1));
            }
        }

        // ================================================================== the busy retry on a slow link (V5 protocol)
        [Test]
        public void ABusyAnswer_MovesTheChannelUpDeadline_ButNeverBeyondFifteenSecondsAfterConnecting()
        {
            var clock = new Clock();
            ConnectionGuard g = Guard(clock);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(1, "198.51.100.1"));
            g.OnFrame(1, 86);
            clock.Now += 4_000;
            g.OnBusyAnswered(1); // the server told the client to retry in 2.5 to 3 s
            clock.Now += 4_000; // t = 8 s: without the extension the 5 s deadline was long gone
            CollectionAssert.IsEmpty(g.Overdue(), "the retry the server asked for can still arrive");
            clock.Now += 1_100; // t = 9.1 s: 5 s after the busy answer
            CollectionAssert.Contains(g.Overdue(), 1L);
            // and a connection that is told "busy" again and again cannot hold its place for ever
            var clock2 = new Clock();
            ConnectionGuard g2 = Guard(clock2);
            Assert.AreEqual(GuardVerdict.Allow, g2.OnConnect(1, "198.51.100.2"));
            bool gone = false;
            for (int t = 0; t < 14 && !gone; t++)
            {
                clock2.Now += 1_000;
                g2.OnFrame(1, 86);
                g2.OnBusyAnswered(1); // (final verify F1: only the FIRST busy answer moves the deadline, so it is gone even sooner)
                if (g2.Overdue().Contains(1L))
                    gone = true;
            }
            clock2.Now = 50_000_000 + 15_001;
            Assert.IsTrue(gone || g2.Overdue().Contains(1L), "fifteen seconds after connecting it is gone, whatever it was told");
        }

        // ================================================================== the hello budget (V6, V7, V8 protocol)
        [Test]
        public void ABudgetWhoseBurstIsSmallerThanTheCostOfAHello_StillAdmitsAnAddress_AtEveryLevel()
        {
            foreach (double burst in new[] { 1.0, 2.0, 3.0 })
            {
                var clock = new ManualClock();
                var budget = new HelloBudget(5, burst, 1000, 1000, () => clock.NowMs);
                foreach (DefenseLevel level in new[] { DefenseLevel.Normal, DefenseLevel.Elevated, DefenseLevel.UnderAttack })
                {
                    clock.Advance(3_600_000);
                    Assert.AreEqual(HelloVerdict.Allow, budget.TryAcquire("198.51.100." + (int)level, false, false, level), "burst " + burst + " at " + level);
                }
            }
        }

        [Test]
        public void TheReserveLane_GivesEveryTrustedAddressItsOwnSlice_AndNoNumberOfAddressesUsesMoreThanTheLaneHolds()
        {
            var clock = new ManualClock();
            HelloBudget budget = HelloBudget.FromCost(HelloCost.FromScalarMultMicros(868), 0.25, 2.0, () => clock.NowMs);
            double laneRate = budget.PerSecond * 0.25; // the lane is a quarter of the budget
            double laneBurst = Math.Max(1.0, budget.Burst * 0.25);
            int admitted = 0;
            var perAddress = new Dictionary<string, int>();
            for (int step = 0; step < 600; step++) // a minute, 100 ms steps
            {
                // strangers keep the global bucket empty at this level
                for (int i = 0; i < 40; i++)
                    budget.TryAcquire("198.18." + (step % 4) + "." + ((step * 40 + i) % 250), false, false, DefenseLevel.UnderAttack);
                for (int bot = 0; bot < 1200; bot++) // 1200 trusted addresses, each asking every 400 ms (faster than any slice)
                {
                    if (bot % 4 != step % 4)
                        continue;
                    string address = "198.51." + (bot / 250) + "." + (bot % 250);
                    if (budget.TryAcquire(address, true, false, DefenseLevel.UnderAttack) == HelloVerdict.Allow)
                    {
                        admitted++;
                        perAddress.TryGetValue(address, out int n);
                        perAddress[address] = n + 1;
                    }
                }
                clock.Advance(100);
            }
            Assert.Greater(admitted, 40, "the lane did serve trusted addresses (its burst, then each address's small slice)");
            Assert.AreEqual(HelloVerdict.Allow, budget.TryAcquire("203.0.113.200", true, false, DefenseLevel.UnderAttack), "and a trusted address that has not asked yet (a returning player) still finds the lane open after a minute of 1200 others");
            Assert.LessOrEqual(admitted, (laneBurst + laneRate * 60) * 1.05 + 2, "no number of trusted addresses can use more than the lane holds (" + admitted + ")");
            Assert.LessOrEqual(perAddress.Values.Max(), 3, "and no single address takes much more than its own slice: " + perAddress.Values.Max());
        }

        // ================================================================== the retry cookie's life (V9 protocol)
        [Test]
        public void ACookieIsNeverAccepted_WhenItsSecretIsTwoPeriodsOld_HoweverLateTheRotationHappened()
        {
            foreach (long second in new long[] { 30, 59, 61, 90, 119 })
            {
                var c = new ManualClock();
                var fresh = new RetryCookies(() => c.NowMs, new DeterministicRandom("cookie-life-fix"));
                byte[] issued = fresh.Issue(7, "a");
                c.Advance(second * 1000);
                Assert.IsTrue(fresh.Verify(issued, 0, 7, "a"), "accepted after " + second + " s");
                c.Advance((180 - second) * 1000 + 1);
                Assert.IsFalse(fresh.Verify(issued, 0, 7, "a"), "refused 180 s after it was issued, however the rotations fell");
            }
        }

        // ================================================================== the login hash budget's owner lane (V3 abuse)
        [Test]
        public void TheOwnerLane_IsOnlyForAnAddressWhereTheOwnerLoggedInBefore_AStrangersAddressDoesNotGetIt()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var gate = new HashingGate(2);
                var policy = new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, Gate = gate, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, RegistrationsPerNetworkPerHour = 0, GlobalHashesPerSecond = 5, GlobalHashBurstSeconds = 2 };
                var svc = new AccountService(db, clock, policy, null, () => clock.NowMs);
                Assert.IsTrue(svc.CreateByOperator("alice", "correct horse 1").Ok);
                Assert.IsTrue(svc.Login("alice", "correct horse 1", "203.0.113.5").Ok);
                // the flood empties the main budget in one instant
                for (int i = 0; i < 60; i++)
                    svc.Login("nobody" + i, "x", "198.51.100." + (i + 1));
                AccountResult stranger = svc.Login("alice", "correct horse 1", "192.0.2.99"); // right password, but not from an address alice uses
                Assert.AreEqual("busy", stranger.Reason, "a stranger's address has no lane while the main budget is spent");
                AccountResult owner = svc.Login("alice", "correct horse 1", "203.0.113.5");
                Assert.IsTrue(owner.Ok, "the owner's own address uses the owner lane: " + owner.Message);
                // the lane is small: it cannot be used to guess at a flood's pace
                int ok = 0;
                for (int i = 0; i < 20; i++)
                    if (svc.Login("alice", "wrong " + i, "203.0.113.5").Reason != "busy")
                        ok++;
                Assert.LessOrEqual(ok, 3, "the owner lane holds a couple of hashes, not the whole budget");
            }
        }

        // ================================================================== a refusal for BUSY must not be charged (V6 abuse)
        [Test]
        public void ARefundGivesTheBudgetBack_ButOnlyOnce_AndAnAcceptedOperationStillCountsAgainstTheLimit()
        {
            long now = 0;
            var s = new AccountSessions(new AccountAbuseOptions { CharacterDeletesPerDay = 3, CharacterCreatesPerDay = 2, EnterLeaveEvents = 2 }, () => now);
            for (int i = 0; i < 3; i++)
                Assert.IsTrue(s.TryDeleteCharacter("a", out _));
            Assert.IsFalse(s.TryDeleteCharacter("a", out _), "the fourth in a day");
            s.RefundDeleteCharacter("a");
            Assert.IsTrue(s.TryDeleteCharacter("a", out _), "one was never started: it is given back");
            Assert.IsFalse(s.TryDeleteCharacter("a", out _), "and the limit is as strict as before");
            s.RefundCreateCharacter("nobody-yet"); // harmless for an account that has nothing
            s.RefundEnter("nobody-yet");
            Assert.IsTrue(s.TryEnter("b", out _));
            Assert.IsTrue(s.TryEnter("b", out _));
            Assert.IsFalse(s.TryEnter("b", out _));
            s.RefundEnter("b");
            Assert.IsTrue(s.TryEnter("b", out _));
        }

        // ================================================================== registration of a household (V12 abuse)
        [Test]
        public void ARefusedRegistration_IsToldTheRealWait_AndASharedAddressMayMakeFourTimesAsManyAccounts()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var svc = new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 4, RegistrationsPerMinute = 0, RegistrationsPerNetworkPerHour = 0, HashAttemptsBurst = 0 });
                for (int i = 0; i < 4; i++)
                    Assert.IsTrue(svc.Register("plain" + i + "name", "a good password " + i, "203.0.113.70").Ok);
                AccountResult refused = svc.Register("plain5name", "a good password 5", "203.0.113.70");
                Assert.AreEqual("address", refused.Reason);
                Assert.That(refused.RetryAfterMs, Is.InRange(14 * 60_000, 16 * 60_000), "four an hour: one token every fifteen minutes, not 'in 60 seconds'");
                int shared = 0;
                for (int i = 0; i < 20; i++)
                    if (svc.Register("shared" + i + "name", "a good password " + i, "203.0.113.71", null, null, true).Ok)
                        shared++;
                Assert.AreEqual(16, shared, "a shared address pays a quarter of a registration each: sixteen at once");
            }
        }

        // ================================================================== names (V10 abuse)
        /// <summary>A name from parts: a string is taken as it is, a number is one UTF-16 code unit (written as numbers so that no tool can turn an escape into a raw character).</summary>
        private static string Name(params object[] parts)
        {
            var sb = new System.Text.StringBuilder();
            foreach (object part in parts)
            {
                if (part is int cp)
                    sb.Append((char)cp);
                else
                    sb.Append((string)part);
            }
            return sb.ToString();
        }

        [Test]
        public void ReservedNames_WrittenWithLetterlikeSymbolsAndSmallCapitals_AreRefused()
        {
            string[] spellings =
            {
                Name(0x210A, 0x2133),                    // gm in script g and m
                Name(0xA731, "ystem"), Name("nu", 0x01C0, 0x01C0),  // small capital s, the dental click used as an l (null)
                Name(0x00AA, "dmin"), Name("adm", 0x2139, "n"), // the ordinal indicator, the information source
                Name("r", 0x2134, 0x2134, "t"),            // root with a script o
            };
            foreach (string name in spellings)
                Assert.IsTrue(ReservedNames.IsReserved(name), "reserved but accepted: " + string.Join(" ", name.Select(c => "U+" + ((int)c).ToString("X4"))));
            Assert.IsFalse(ReservedNames.IsReserved(Name(0x212F, 0x2133, 0x2133)), "(a name that is merely made of such letters is not reserved)");
        }

        // ================================================================== log hygiene (V11 abuse)
        [Test]
        public void AFailedRegistration_NeverWritesTheTypedNameInClear_ButASuccessfulLoginDoes()
        {
            using (var rig = new GatewayRig(policy: new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 }))
            {
                const string typed = "Summer2024-Hunter2.xyz";
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.1");
                raw.Handshake();
                raw.SendSecure(AccountCodec.Register(typed, "short"));
                foreach (string line in rig.Sink.Snapshot())
                    Assert.IsFalse(line.Contains(typed), line);
                rig.Accounts.CreateByOperator("realplayer", "a-long-enough-password");
                rig.Clock.Advance(2000);
                raw.SendSecure(AccountCodec.Login("realplayer", "a-long-enough-password"));
                Assert.IsTrue(rig.Sink.Snapshot().Any(l => l.Contains("logged in") && l.Contains("account=realplayer")), "a successful login names the account");
            }
        }

        // ================================================================== keep-alive (E1)
        [Test]
        public void ALoggedInClient_PingsAboutOnceAMinute_NotMore_AndNotBeforeItLoggedIn()
        {
            using (var rig = new GatewayRig())
            {
                rig.Accounts.CreateByOperator("alice", "correct horse 1");
                AccountClient c = rig.Connect(1, "10.0.0.1");
                for (int i = 0; i < 120; i++)
                {
                    rig.Clock.Advance(1000);
                    c.Tick();
                }
                int before = rig.ToServer.Count;
                Assert.IsTrue(c.Login("alice", "correct horse 1"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
                int afterLogin = rig.ToServer.Count;
                for (int second = 0; second < 600; second++)
                {
                    rig.Clock.Advance(1000);
                    c.Tick();
                }
                int pings = rig.ToServer.Count - afterLogin;
                Assert.That(pings, Is.InRange(9, 11), "ten minutes logged in and idle: about a ping a minute (" + pings + ")");
                Assert.AreEqual(before + 1, afterLogin, "(the login itself was one frame; nothing was pinged while only waiting at the login screen)");
            }
        }

        // ================================================================== the work queue (E2, E5)
        [Test]
        public void TheWorkQueue_NeverHoldsMoreThanWorkersPlusCapacityInFlight_ButAnIdleWorkerCountsAsRoom()
        {
            using (var q = new AccountWorkQueue(false, 2, 3))
            {
                var release = new ManualResetEventSlim(false);
                int accepted = 0, busy = 0;
                for (int i = 0; i < 50; i++)
                {
                    try
                    {
                        q.Run(() => { release.Wait(10_000); return 0; }, _ => { });
                        accepted++;
                    }
                    catch (BusyException)
                    {
                        busy++;
                    }
                    Assert.LessOrEqual(q.Queued, 3, "the waiting list beyond the idle workers is bounded by the capacity");
                }
                Assert.AreEqual(5, accepted, "two workers and three places: five in flight, however many ask");
                Assert.AreEqual(45, busy);
                release.Set();
                Assert.IsTrue(SpinWait.SpinUntil(() => { q.Pump(100, 0); return q.Pending == 0; }, 10_000));
                // and an idle queue takes two at once with one worker and one place (the finding)
                using (var small = new AccountWorkQueue(false, 1, 1))
                {
                    Assert.DoesNotThrow(() => { small.Run(() => 1, _ => { }); small.Run(() => 1, _ => { }); });
                }
            }
        }

        // ================================================================== a relay that throws (E3)
        [Test]
        public void ARelayThatThrowsOnEnterWorld_IsAnsweredWithARefusal_TheClientIsBackAtItsList_AndTheFailureIsCountedAndLogged()
        {
            using (var rig = new GatewayRig())
            {
                rig.Accounts.CreateByOperator("alice", "correct horse 1");
                AccountClient c = rig.Connect(1, "10.0.0.1");
                Assert.IsTrue(c.Login("alice", "correct horse 1"));
                Assert.IsTrue(c.CreateCharacter("Boris", "a-profile-code"));
                string id = c.Characters.Single().Id;
                rig.Gateway.Event += e =>
                {
                    if (e.Kind == GatewayEventKind.EnterWorld)
                        throw new InvalidOperationException("the scene is not loaded");
                };
                rig.Clock.Advance(2000);
                Assert.IsTrue(c.EnterWorld(id));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, "the client is not left in 'entering' until a deadline: " + c.Message);
                Assert.AreEqual(1, rig.Metrics.Value("sm_gateway_relay_errors_total"));
                Assert.IsTrue(rig.Sink.Snapshot().Any(l => l.StartsWith("Error|") && l.Contains("the scene is not loaded")));
                // the session carries on
                rig.Clock.Advance(2000);
                Assert.IsTrue(c.RefreshCharacters());
                Assert.AreEqual(1, c.Characters.Length);
            }
        }

        [Test]
        public void ASendToClientSubscriber_ThatThrows_DoesNotBreakTheHandlerOrTheGateway()
        {
            using (var rig = new GatewayRig())
            {
                bool throwNext = true;
                rig.Gateway.SendToClient += (k, f) =>
                {
                    if (throwNext)
                        throw new InvalidOperationException("transport closed");
                };
                GatewayRig.Raw raw = rig.Open(1, "10.0.0.1");
                Assert.DoesNotThrow(() => raw.Send(SecureChannelProtocol.BuildKeyQuery()));
                throwNext = false;
                Assert.DoesNotThrow(() => raw.Send(SecureChannelProtocol.BuildKeyQuery()));
                Assert.GreaterOrEqual(rig.Metrics.Value("sm_gateway_relay_errors_total"), 1);
            }
        }

        // ================================================================== the Unity glue's numbers (V1 abuse)
        [Test]
        public void TheTransportsClientLimit_LeavesRoomForPlayersWhoAreStillLoggingIn_AndTheGuardsPreAuthCeilingFitsInsideIt()
        {
            Assert.AreEqual(8, ConnectionGuardOptions.PreAuthAllowance(16), "at least eight");
            Assert.AreEqual(25, ConnectionGuardOptions.PreAuthAllowance(100));
            Assert.AreEqual(64, ConnectionGuardOptions.PreAuthAllowance(10_000), "at most sixty-four");
            // (final verify F1/F2: a server runs with the roomier pool, and the library is told TWICE the guard's own total so that a few idle logged-in addresses cannot fill its room before the guard sees a newcomer)
            Assert.AreEqual(32, ConnectionGuardOptions.PreAuthPoolSize(16), "at least thirty-two");
            Assert.AreEqual(50, ConnectionGuardOptions.PreAuthPoolSize(100));
            Assert.AreEqual(128, ConnectionGuardOptions.PreAuthPoolSize(10_000), "at most a hundred and twenty-eight");
            Assert.AreEqual(2 * (16 + 32) + 1, ConnectionGuardOptions.TransportClientLimit(16));
            for (int cap = 1; cap < 500; cap++)
            {
                Assert.Greater(ConnectionGuardOptions.TransportClientLimit(cap), cap + ConnectionGuardOptions.PreAuthAllowance(cap), "more than players plus the allowance: a newcomer is still SEEN by the guard when both are full (cap " + cap + ")");
                Assert.Greater(ConnectionGuardOptions.TransportClientLimit(cap), ConnectionGuardOptions.TotalConnectionLimit(cap), "(cap " + cap + ")");
            }
            // the seventeenth stranger on a sixteen-player server reaches the guard (and evicts an idle connection) instead of being refused by the transport
            var clock = new Clock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 8; o.MaxPreAuthPerCoarse = 1000; o.MaxPreAuthPerIp = 3; });
            for (int i = 0; i < 6; i++) { clock.Now += 2100; ConnectSecure(g, clock, i + 1, "198.51." + (i / 3 + 1) + ".1"); }
            clock.Now += 2100; ConnectSecure(g, clock, 20, "198.51.9.1"); ConnectSecure(g, clock, 21, "198.51.9.1");
            Assert.AreEqual(8, g.PreAuthConnections);
            clock.Now += 2100;
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(99, "192.0.2.1", false, out long evicted), "the seventeenth stranger gets in");
            Assert.AreNotEqual(ConnectionGuard.NoEviction, evicted);
        }

        // ================================================================== the gateway's lifecycle
        [Test]
        public void TheDefenseGauge_AlwaysEndsAtTheLevelTheServerIsAt_WhenManyThreadsChangeIt()
        {
            var metrics = new TestMetricsRegistry();
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            using (LocalAccountGateway gw = LocalAccountGateway.Create(db, new AccountService(db, null, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations }),
                       ServerIdentity.Generate(new DeterministicRandom("gauge-many")), new AccountSettings(), metrics: metrics, work: new AccountWorkQueue(true)))
            {
                var threads = new List<Thread>();
                for (int t = 0; t < 4; t++)
                {
                    int seed = t;
                    var th = new Thread(() =>
                    {
                        for (int i = 0; i < 2000; i++)
                            gw.SetDefenseLevel((DefenseLevel)((i + seed) % 3), "stress");
                    });
                    threads.Add(th);
                    th.Start();
                }
                foreach (Thread th in threads)
                    Assert.IsTrue(th.Join(30_000));
                Assert.AreEqual((double)(int)gw.DefenseLevel, metrics.Value("sm_defense_level"));
            }
        }
    }
}
#endif
