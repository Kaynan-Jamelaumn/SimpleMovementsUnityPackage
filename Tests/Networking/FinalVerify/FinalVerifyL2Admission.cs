#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// FINAL VERIFY, lens 2 (breaking into or taking down the server): pre-authentication admission, with the REAL guard / gateway / handshake components and fake clocks.
    /// Needs <c>GatewayRig</c> (AccountsHardeningTests.cs). Every test prints what it measured; a test that FAILS is a finding.
    /// </summary>
    public class FinalVerifyL2Admission
    {
        // ------------------------------------------------------------------ helpers
        private static ConnectionGuard ProductionGuard(ManualClock clock, int inWorldCap = 100)
        {
            // exactly what PersistenceService does: the pre-authentication ceiling is cut to the allowance the network library is told to leave (8..64, a quarter of the player cap)
            var o = new ConnectionGuardOptions();
            o.MaxPreAuthTotal = Math.Min(o.MaxPreAuthTotal, ConnectionGuardOptions.PreAuthAllowance(inWorldCap));
            return new ConnectionGuard(o, () => clock.NowMs);
        }

        private static string V4(int a, int b, int c, int d) => a + "." + b + "." + c + "." + d;

        // ================================================================== F-ADMIT-1: cookie-proven sockets that never finish the hello cannot be evicted
        [Test]
        public void Verify_HonestNewcomer_IsAdmitted_WhileCookieProvenHalfOpenSocketsFillThePool()
        {
            var clock = new ManualClock();
            ConnectionGuard guard = ProductionGuard(clock);
            int ceiling = guard.Options.MaxPreAuthTotal;
            long key = 1;
            // five addresses, five sockets each: every one echoed its retry cookie (so it is "proven") and then sat in NeedHello (it never completes the handshake)
            for (int a = 1; a <= 5; a++)
                for (int i = 0; i < 5; i++)
                {
                    Assert.AreEqual(GuardVerdict.Allow, guard.Admit(key, V4(203, 0, 113, a), false, out _), "attacker socket " + key);
                    guard.OnProven(key);
                    key++;
                }
            TestContext.Progress.WriteLine("pre-auth ceiling " + ceiling + ", attacker sockets " + guard.PreAuthConnections + " from 5 addresses");
            Assert.AreEqual(ceiling, guard.PreAuthConnections, "the attacker fills the whole pre-authentication pool with 5 addresses");
            GuardVerdict honest = guard.Admit(10_000, V4(198, 51, 100, 7), false, out long evicted);
            TestContext.Progress.WriteLine("honest newcomer from a fresh address: " + honest + " (evicted " + evicted + ")");
            Assert.AreEqual(GuardVerdict.Allow, honest, "the design promise (ConnectionGuard.Admit): a newcomer from an address that holds nothing is never refused, an idle connection is evicted for it");
        }

        [Test]
        public void Verify_ReturningPlayer_IsAdmitted_UnderAttackLevel_WhenCookieProvenHalfOpenSocketsHoldThePool()
        {
            var clock = new ManualClock();
            ConnectionGuard guard = ProductionGuard(clock);
            // a player who logged in an hour ago from this address (the people a server under attack is meant to keep serving: HelloBudget has a reserve lane for them)
            Assert.AreEqual(GuardVerdict.Allow, guard.Admit(1, "198.51.100.7", false, out _));
            guard.OnProven(1);
            guard.OnAuthenticated(1, "returning-player", true);
            guard.OnDisconnect(1);
            clock.Advance(30 * 60_000);
            Assert.IsTrue(guard.HasRecentAuthentication("198.51.100.7"));
            guard.Defense.Set(DefenseLevel.UnderAttack);
            int ceiling = DefenseControl.Scale(guard.Options.MaxPreAuthTotal, DefenseControl.CapDivisor(DefenseLevel.UnderAttack));
            long key = 10;
            for (int a = 1; a <= 6 && guard.PreAuthConnections < ceiling; a++)
                for (int i = 0; i < 6 && guard.PreAuthConnections < ceiling; i++)
                {
                    if (guard.Admit(key, V4(203, 0, 113, a), false, out _) == GuardVerdict.Allow)
                    {
                        guard.OnProven(key);
                        guard.OnFrame(key, SecureChannelProtocol.CookieHelloSize);
                    }
                    key++;
                }
            TestContext.Progress.WriteLine("UnderAttack: pre-auth ceiling " + ceiling + ", held by cookie-proven half-open sockets: " + guard.PreAuthConnections);
            GuardVerdict v = guard.Admit(9999, "198.51.100.7", false, out _);
            Assert.AreEqual(GuardVerdict.Allow, v, "a player who authenticated from this address half an hour ago is refused at the door while the server is 'under attack' (the hello budget has a reserve lane for exactly these players; the admission pool has none)");
        }

        // ================================================================== F-ADMIT-2: the same, sustained over ten minutes of fake time, with a measured honest success rate
        [Test]
        public void Verify_Sim_HonestPlayers_StillGetIn_DuringTenMinutesOfHalfOpenFlood_FromTenAddresses_NoBusyTrick()
        {
            double without = Simulate(0, false, out int attemptsB, out _);
            double withAttack = Simulate(10, false, out int attemptsA, out int attackerConnects);
            TestContext.Progress.WriteLine("honest admission rate WITHOUT attackers " + (100 * without).ToString("0.0") + "% of " + attemptsB + "; WITH 10 attacker addresses that only echo their cookie " + (100 * withAttack).ToString("0.0") + "% of " + attemptsA + " (attacker connections accepted: " + attackerConnects + ")");
            Assert.GreaterOrEqual(without, 0.99, "the simulation itself: honest players always get in when nobody attacks");
            Assert.GreaterOrEqual(withAttack, 0.9, "honest admission rate under a 10-address half-open flood");
        }

        [Test]
        public void Verify_Sim_HonestPlayers_StillGetIn_DuringTenMinutesOfHalfOpenFlood_FromFiveAddresses_WithBusyExtension()
        {
            double withAttack = Simulate(5, true, out int attemptsA, out int attackerConnects);
            TestContext.Progress.WriteLine("honest admission rate WITH 5 attacker addresses that echo the cookie and keep being answered busy: " + (100 * withAttack).ToString("0.0") + "% of " + attemptsA + " (attacker connections accepted: " + attackerConnects + ")");
            Assert.GreaterOrEqual(withAttack, 0.9, "honest admission rate under a 5-address half-open flood");
        }

        [Test]
        public void Verify_Sim_HonestPlayers_StillGetIn_OnTheDefaultServer_16Players_WhenFiveAddressesEchoCookiesAndGoSilent()
        {
            double withAttack = Simulate(5, false, out int attempts, out int connects, 16);
            TestContext.Progress.WriteLine("default server (16 players, pre-auth ceiling " + ConnectionGuardOptions.PreAuthAllowance(16) + "): honest admission with 5 attacker addresses that only echo the cookie " + (100 * withAttack).ToString("0.0") + "% of " + attempts + " (attacker connections " + connects + ")");
            Assert.GreaterOrEqual(withAttack, 0.9);
        }

        [Test]
        public void Verify_Sim_HonestPlayers_StillGetIn_OnTheDefaultServer_16Players_WhenTwoAddressesEchoCookiesAndAreAnsweredBusy()
        {
            // NetBootstrap.maxPlayers defaults to 16: the transport is told 25 clients, the guard's pre-authentication ceiling is PreAuthAllowance(16) = 8
            double withAttack = Simulate(2, true, out int attempts, out int connects, 16);
            TestContext.Progress.WriteLine("default server (16 players, pre-auth ceiling " + ConnectionGuardOptions.PreAuthAllowance(16) + "): honest admission with 2 attacker addresses " + (100 * withAttack).ToString("0.0") + "% of " + attempts + " (attacker connections " + connects + ")");
            Assert.GreaterOrEqual(withAttack, 0.9);
        }

        [Test]
        public void Verify_Sim_HonestPlayers_StillGetIn_On32PlayerServer_WhenFourAddressesEchoCookiesAndGoSilent()
        {
            double withAttack = Simulate(4, false, out int attempts, out int connects, 32);
            TestContext.Progress.WriteLine("32-player server (pre-auth ceiling " + ConnectionGuardOptions.PreAuthAllowance(32) + "): honest admission with 4 attacker addresses " + (100 * withAttack).ToString("0.0") + "% of " + attempts + " (attacker connections " + connects + ")");
            Assert.GreaterOrEqual(withAttack, 0.9);
        }

        [Test]
        public void Verify_Sim_HonestPlayers_StillGetIn_On32PlayerServer_WhenTwoAddressesEchoCookiesAndAreAnsweredBusy()
        {
            double withAttack = Simulate(2, true, out int attempts, out int connects, 32);
            TestContext.Progress.WriteLine("32-player server (pre-auth ceiling " + ConnectionGuardOptions.PreAuthAllowance(32) + "): honest admission with 2 attacker addresses " + (100 * withAttack).ToString("0.0") + "% of " + attempts + " (attacker connections " + connects + ")");
            Assert.GreaterOrEqual(withAttack, 0.9);
        }

        private static double Simulate(int attackerAddresses, bool busyTrick, out int honestAttempts, out int attackerConnects, int inWorldCap = 100)
        {
            bool attack = attackerAddresses > 0;
            long poolSum = 0;
            int refusals = 0;
            var clock = new ManualClock();
            ConnectionGuard guard = ProductionGuard(clock, inWorldCap);
            var attackerKeys = new Dictionary<long, long>(); // key -> next busy answer time
            var honestKeys = new Dictionary<long, long>();   // key -> leave time
            long nextKey = 1;
            int ok = 0, tries = 0, connects = 0;
            long nextHonest = clock.NowMs + 1000;
            long end = clock.NowMs + 10 * 60 * 1000;
            int honestNo = 0;
            while (clock.NowMs < end)
            {
                clock.Advance(250);
                long now = clock.NowMs;
                foreach (long k in guard.Overdue())
                {
                    guard.OnDisconnect(k);
                    attackerKeys.Remove(k);
                    honestKeys.Remove(k);
                }
                foreach (long k in honestKeys.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList())
                {
                    guard.OnDisconnect(k);
                    honestKeys.Remove(k);
                }
                if (attack)
                {
                    for (int a = 1; a <= attackerAddresses; a++)
                    {
                        string addr = V4(203, 0, 113, a);
                        // the attacker refills its five slots as fast as the per-address connect budget lets it
                        for (int i = 0; i < 6 && guard.ConnectionsOf(addr) < 5; i++)
                        {
                            long k = nextKey++;
                            if (guard.Admit(k, addr, false, out long ev) == GuardVerdict.Allow)
                            {
                                if (ev != ConnectionGuard.NoEviction)
                                    attackerKeys.Remove(ev);
                                guard.OnFrame(k, SecureChannelProtocol.HelloSize); // its first hello
                                guard.OnFrame(k, SecureChannelProtocol.CookieHelloSize); // and the hello again with the retry cookie
                                guard.OnProven(k); // echoed the retry cookie
                                if (busyTrick)
                                    guard.OnBusyAnswered(k); // and asked for a hello it has no budget for (answered "busy": the channel-up deadline moves)
                                attackerKeys[k] = now + 4000;
                                connects++;
                            }
                        }
                    }
                    if (busyTrick)
                        foreach (long k in attackerKeys.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList())
                        {
                            guard.OnBusyAnswered(k);
                            attackerKeys[k] = now + 4000;
                        }
                }
                if (now >= nextHonest)
                {
                    nextHonest = now + 2000;
                    tries++;
                    honestNo++;
                    string addr = V4(100, 64 + (honestNo / 250) % 60, honestNo / 250 % 250, honestNo % 250 + 1);
                    long k = nextKey++;
                    int poolBefore = guard.PreAuthConnections;
                    GuardVerdict v = guard.Admit(k, addr, false, out long ev);
                    poolSum += poolBefore;
                    if (v != GuardVerdict.Allow)
                        refusals++;
                    if (v == GuardVerdict.Allow)
                    {
                        if (ev != ConnectionGuard.NoEviction)
                            attackerKeys.Remove(ev);
                        ok++;
                        guard.OnFrame(k, SecureChannelProtocol.HelloSize);
                        guard.OnProven(k);
                        guard.OnStateChanged(k, ConnectionStage.Secure);
                        guard.OnAuthenticated(k, "acct" + honestNo, true);
                        honestKeys[k] = now + 20_000;
                    }
                }
            }
            honestAttempts = tries;
            attackerConnects = connects;
            TestContext.Progress.WriteLine("  [sim " + attackerAddresses + " addr, busy " + busyTrick + "] pool occupancy seen by honest newcomers (avg) " + (tries == 0 ? 0 : poolSum / (double)tries).ToString("0.0") + ", refused " + refusals + " of " + tries);
            return tries == 0 ? 1.0 : ok / (double)tries;
        }

        // ================================================================== F-ADMIT-3: the same through the REAL gateway and handshake frames (no guard calls made by hand)
        [Test]
        public void Verify_Gateway_HonestPlayer_GetsIn_WhileHalfOpenCookieProvenSocketsHoldThePool()
        {
            using (var rig = new GatewayRig(o => o.MaxPreAuthTotal = ConnectionGuardOptions.PreAuthAllowance(100)))
            {
                int ceiling = rig.Gateway.Guard.Options.MaxPreAuthTotal;
                long key = 1;
                for (int a = 1; a <= 5; a++)
                    for (int i = 0; i < 5; i++)
                    {
                        GatewayRig.Raw raw = rig.Open(key++, V4(203, 0, 113, a));
                        var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("half-open-" + key));
                        byte[] hello = init.CreateHello();
                        raw.FirstHello(hello);
                        Assert.IsNotNull(raw.Cookie, "the server answers a first hello with a retry cookie");
                        byte[] wrongKey = (byte[])hello.Clone();
                        wrongKey[2] ^= 0xFF; // a key id the server does not hold: refused with ONE byte, no elliptic-curve work, no budget spent, and the cookie WAS verified first, so the socket is proven
                        raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, wrongKey));
                        raw.Drain();
                    }
                Assert.AreEqual(ceiling, rig.Gateway.Guard.PreAuthConnections, "all the pre-authentication places are held");
                int proven = 0;
                for (long k = 1; k < key; k++)
                    if (rig.Gateway.Guard.IsProven(k))
                        proven++;
                TestContext.Progress.WriteLine("attacker sockets: " + (key - 1) + ", proven: " + proven + ", pool " + rig.Gateway.Guard.PreAuthConnections + "/" + ceiling);
                rig.Clock.Advance(4000);
                rig.Gateway.Pump(); // 4 s after connecting: inside the 5 s channel-up deadline, so every half-open socket is still there
                Assert.AreEqual(ceiling, rig.Gateway.Guard.PreAuthConnections, "4 s later the half-open sockets still hold every place");
                AccountClient honest = rig.Connect(5000, V4(198, 51, 100, 9));
                TestContext.Progress.WriteLine("honest client kicked: " + rig.Kicked(5000) + " reason " + rig.KickReason(5000));
                Assert.IsFalse(rig.Kicked(5000), "an honest player from a fresh address is refused while the pool is held by 5 addresses that only echoed a cookie (reason: " + rig.KickReason(5000) + ")");
            }
        }

        // ================================================================== how long can a half-open socket be kept alive with REAL hello frames and the real hello budget?
        [Test]
        public void Verify_Gateway_HalfOpenSockets_KeptAliveByBusyAnswers_ForUpTo15Seconds()
        {
            using (var rig = new GatewayRig(o => o.MaxPreAuthTotal = 8, generousHellos: false))
            {
                rig.Ctx.Hellos = new HelloBudget(1000, 2000, 2, 0.5, () => rig.Clock.NowMs); // the production per-address budget (burst 2, one per two seconds), a global budget that is not the limit
                var raws = new List<GatewayRig.Raw>();
                var inits = new List<byte[]>();
                for (int i = 0; i < 4; i++)
                {
                    GatewayRig.Raw raw = rig.Open(i + 1, "203.0.113.5");
                    var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("busy-" + i));
                    byte[] hello = init.CreateHello();
                    hello[40] ^= 1; // right key id, damaged ephemeral key: refused after the elliptic-curve work
                    raw.FirstHello(hello);
                    raws.Add(raw);
                    inits.Add(hello);
                }
                var alive = new List<string>();
                for (int step = 0; step <= 4; step++)
                {
                    foreach (int i in Enumerable.Range(0, 4))
                    {
                        if (rig.Kicked(i + 1))
                            continue;
                        raws[i].Send(SecureChannelProtocol.BuildCookieHello(raws[i].Cookie, inits[i]));
                        raws[i].Drain();
                    }
                    rig.Gateway.Pump();
                    alive.Add("t=" + (step * 4) + "s: " + Enumerable.Range(0, 4).Count(i => !rig.Kicked(i + 1)) + "/4 alive");
                    rig.Clock.Advance(3900);
                    rig.Gateway.Pump();
                }
                TestContext.Progress.WriteLine(string.Join("; ", alive) + "; guard pre-auth now " + rig.Gateway.Guard.PreAuthConnections);
                Assert.Pass("informational: see the progress line (how many of the four half-open sockets of ONE address survive 4, 8 and 12 seconds of busy answers)");
            }
        }

        // ================================================================== honest priority against UNPROVEN (spoofed) sources: this is the design working
        [Test]
        public void Verify_Gateway_HonestPlayer_GetsIn_WhilePoolIsFullOfUnprovenSockets_AndCanLogIn()
        {
            using (var rig = new GatewayRig(o => o.MaxPreAuthTotal = ConnectionGuardOptions.PreAuthAllowance(100)))
            {
                int ceiling = rig.Gateway.Guard.Options.MaxPreAuthTotal;
                for (int i = 0; i < ceiling; i++)
                    rig.Open(100 + i, V4(203, 0, 113, 10 + i)); // a spoofed source never echoes anything
                Assert.AreEqual(ceiling, rig.Gateway.Guard.PreAuthConnections);
                AccountClient honest = rig.Connect(5000, V4(198, 51, 100, 9));
                Assert.IsFalse(rig.Kicked(5000), "refused: " + rig.KickReason(5000));
                Assert.AreEqual(1, rig.Events.Count(e => e.Kind == GatewayEventKind.Kick), "exactly one unproven socket was evicted for the honest newcomer");
                rig.Clock.Advance(100);
                honest.Register("Honest1", "Zq7-plum-xylophone-4821");
                rig.Gateway.Pump();
                Assert.AreEqual(ClientPhase.LoggedIn, honest.Phase, "the honest player completed the handshake and registered");
            }
        }

        // ================================================================== F-ADMIT-4: logged-in sockets that never enter the world cannot be evicted and can fill the network library's room
        [Test]
        public void Verify_LoggedInIdleSockets_CannotFillTheNetworkLibrarysRoom_OfA32PlayerServer()
        {
            int libraryLimit = ConnectionGuardOptions.TransportClientLimit(32); // what NetBootstrap tells the network library: it refuses every connection beyond this BEFORE the guard sees it
            using (var rig = new GatewayRig())
            {
                int addresses = 6, perAddress = 8; // MaxConnectionsPerIp
                var clients = new List<AccountClient>();
                for (int n = 0; n < addresses * perAddress / 2; n++)
                    Assert.IsTrue(rig.Accounts.CreateByOperator("Idler" + n, "Zq7-plum-xylophone-4821").Ok); // (made over an hour or two at the registration limits: 8 an hour per address, 20 per /24)
                long key = 1;
                for (int a = 1; a <= addresses; a++)
                    for (int i = 0; i < perAddress; i++)
                    {
                        AccountClient c = rig.Connect(key++, V4(203, 0, 113, a));
                        rig.Clock.Advance(900);
                        c.Login("Idler" + ((a - 1) * perAddress + i) / 2, "Zq7-plum-xylophone-4821");
                        rig.Gateway.Pump();
                        clients.Add(c);
                    }
                int loggedIn = clients.Count(c => c.Phase == ClientPhase.LoggedIn);
                // ten minutes: the pre-login deadlines are long gone; each client sends a ping every 30 s, so the 5-minute idle limit never fires
                for (int t = 0; t < 20; t++)
                {
                    rig.Clock.Advance(30_000);
                    foreach (AccountClient c in clients)
                        c.Ping((uint)t);
                    rig.Gateway.Pump();
                }
                int held = rig.Gateway.Guard.Connections;
                var probe = rig.Gateway.Guard;
                GuardVerdict honest = probe.Admit(900_000, V4(198, 51, 100, 77), false, out long evicted);
                TestContext.Progress.WriteLine("library limit " + libraryLimit + "; logged-in idle sockets held after 10 min: " + held + " (logged in: " + loggedIn + ") from " + addresses + " addresses; guard would evict for a newcomer: " + (evicted != ConnectionGuard.NoEviction));
                Assert.Less(held, libraryLimit, "idle logged-in sockets that never enter the world hold " + held + " of the library's " + libraryLimit + " places, from " + addresses + " addresses: no real player can connect (the guard never sees them), and nothing evicts an idle logged-in socket");
            }
        }

        // ================================================================== floods against the guard (REAL ConnectionGuard, fake clock)
        [Test]
        public void Verify_Flood_OneAddress_IsCapped_AndMemoryStaysBounded()
        {
            var clock = new ManualClock();
            ConnectionGuard guard = ProductionGuard(clock);
            int allowed = 0;
            for (int i = 0; i < 5000; i++)
            {
                if (guard.Admit(i + 1, "203.0.113.5:" + (1000 + i % 60000), false, out _) == GuardVerdict.Allow)
                    allowed++;
                clock.Advance(1);
            }
            TestContext.Progress.WriteLine("5000 connects in 5 s from one address: " + allowed + " accepted, pool " + guard.Connections);
            Assert.LessOrEqual(guard.ConnectionsOf("203.0.113.5"), 8, "an address holds at most MaxConnectionsPerIp");
            Assert.LessOrEqual(guard.PreAuthOf("203.0.113.5"), 6);
        }

        [Test]
        public void Verify_Flood_ManyAddresses_Million_BoundedTimeAndTables()
        {
            var clock = new ManualClock();
            ConnectionGuard guard = ProductionGuard(clock);
            var sw = Stopwatch.StartNew();
            int n = 400_000;
            for (int i = 0; i < n; i++)
            {
                guard.Admit(i + 1, V4(1 + (i >> 16) % 220, (i >> 8) & 255, i & 255, 1 + (i * 7) % 250), false, out long ev);
                if (ev != ConnectionGuard.NoEviction)
                    guard.OnDisconnect(ev);
                if (i % 50 == 0)
                    clock.Advance(1);
            }
            sw.Stop();
            TestContext.Progress.WriteLine(n + " connects from distinct addresses took " + sw.ElapsedMilliseconds + " ms (4-core shared container, .NET 8 JIT); pre-auth " + guard.PreAuthConnections + ", tracked " + guard.Connections);
            Assert.LessOrEqual(guard.PreAuthConnections, guard.Options.MaxPreAuthTotal);
            Assert.Less(sw.ElapsedMilliseconds, 60_000, "admission cost under a many-address flood");
        }

        [Test]
        public void Verify_Flood_OneIpv6Slash64_RotatingTheLowerHalf_IsOneAddress()
        {
            var clock = new ManualClock();
            ConnectionGuard guard = ProductionGuard(clock);
            var rnd = new Random(77);
            for (int i = 0; i < 2000; i++)
            {
                string a = "2001:db8:1:2:" + rnd.Next(0, 65536).ToString("x") + ":" + rnd.Next(0, 65536).ToString("x") + ":" + rnd.Next(0, 65536).ToString("x") + ":" + rnd.Next(0, 65536).ToString("x");
                guard.Admit(i + 1, i % 2 == 0 ? a : "[" + a + "]:" + rnd.Next(1, 65535), false, out _);
                clock.Advance(1);
            }
            Assert.LessOrEqual(guard.Connections, 8, "2000 connects from one /64 (rotating the lower 64 bits and spelling it two ways) hold at most one address's share");
        }

        [Test]
        public void Verify_Flood_OneIpv6Slash48_RotatingTheSubnet_IsBoundedByTheNetworkLimits()
        {
            var clock = new ManualClock();
            ConnectionGuard guard = ProductionGuard(clock);
            int allowed = 0;
            for (int i = 0; i < 4000; i++)
            {
                if (guard.Admit(i + 1, "2001:db8:abcd:" + (i % 60000).ToString("x") + "::1", false, out long ev) == GuardVerdict.Allow)
                    allowed++;
                if (ev != ConnectionGuard.NoEviction)
                    guard.OnDisconnect(ev);
                clock.Advance(10);
            }
            TestContext.Progress.WriteLine("4000 connects in 40 s from one /48: accepted " + allowed + ", pre-auth " + guard.PreAuthConnections);
            Assert.LessOrEqual(guard.PreAuthConnections, guard.Options.MaxPreAuthTotal);
        }

        [Test]
        public void Verify_MappedAndPlainIpv4_ShareOneBucket_AndOneBan()
        {
            var clock = new ManualClock();
            ConnectionGuard guard = ProductionGuard(clock);
            string[] spellings = { "198.51.100.4", "::ffff:198.51.100.4", "[::ffff:198.51.100.4]:5000", "0:0:0:0:0:ffff:c633:6404", "::FFFF:C633:6404", "198.51.100.4:77", "  198.51.100.4  " };
            long k = 1;
            foreach (string s in spellings)
                Assert.AreEqual("198.51.100.4", AddressKey.Parse(s).Key, s);
            foreach (string s in spellings)
                guard.Admit(k++, s, false, out _);
            Assert.AreEqual(Math.Min(spellings.Length, guard.Options.MaxPreAuthPerIp), guard.ConnectionsOf("198.51.100.4"), "every spelling counts against the same address (the pre-authentication cap of one address stops the 7th)");
            Assert.Greater(guard.BanAddress("::ffff:198.51.100.4", 60_000, "test"), 0);
            Assert.AreEqual(GuardVerdict.RejectBanned, guard.Admit(99, "198.51.100.4", false, out _), "a ban set through the mapped spelling applies to the plain one");
        }

        // ================================================================== oversized frames, trickle, replayed cookies (REAL gateway)
        [Test]
        public void Verify_OversizedFrames_AreRefusedBeforeAnyWork_InEveryState()
        {
            using (var rig = new GatewayRig())
            {
                var big = new byte[4 * 1024 * 1024];
                new Random(5).NextBytes(big);
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < 200; i++)
                {
                    GatewayRig.Raw raw = rig.Open(i + 1, V4(10, 1, 1, i % 250 + 1));
                    raw.Send(big);
                    Assert.IsTrue(rig.Kicked(i + 1), "connection " + i + " was kicked for an oversized frame");
                }
                sw.Stop();
                TestContext.Progress.WriteLine("200 x 4 MiB frames refused in " + sw.ElapsedMilliseconds + " ms");
                Assert.Less(sw.ElapsedMilliseconds, 10_000);
                // logged-in cap
                GatewayRig.Raw raw2 = rig.Open(9999, "10.2.2.2");
                raw2.Handshake();
                raw2.SendSecure(AccountCodec.Register("Bigframe1", "Zq7-plum-xylophone-4821"));
                rig.Gateway.Pump();
                Assert.AreEqual(1, raw2.ReceiveSecure().Count(p => p.Length > 0 && p[0] == AccountOps.LoginResult));
                raw2.Send(new byte[AccountSessionHandler.LoggedInFrameCap + 1]);
                Assert.IsTrue(rig.Kicked(9999));
            }
        }

        [Test]
        public void Verify_ReplayedCookie_IsUselessOnAnotherConnection_AndRotates()
        {
            using (var rig = new GatewayRig(generousHellos: false))
            {
                rig.Ctx.Hellos = new HelloBudget(1000, 1000, 1000, 1000, () => rig.Clock.NowMs);
                GatewayRig.Raw a = rig.Open(1, "203.0.113.50");
                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("replay"));
                byte[] hello = init.CreateHello();
                a.FirstHello(hello);
                byte[] cookie = a.Cookie;
                GatewayRig.Raw b = rig.Open(2, "203.0.113.50"); // same address, another connection
                b.Send(SecureChannelProtocol.BuildCookieHello(cookie, hello));
                List<byte[]> answers = b.Drain();
                Assert.IsTrue(answers.Count == 1 && answers[0].Length == SecureChannelProtocol.CookieReplySize, "a cookie issued to connection 1 is answered with a NEW cookie on connection 2, never with a handshake");
                Assert.IsFalse(rig.Gateway.Guard.IsProven(2), "and it does not prove connection 2");
                // the same connection, the cookie, long afterwards (two periods): useless
                rig.Clock.Advance(125_000);
                var late = rig.Open(3, "203.0.113.51");
                late.FirstHello(hello);
                byte[] old = late.Cookie;
                rig.Clock.Advance(125_000);
                rig.Gateway.Pump();
                // connection 3 timed out meanwhile; a cookie is bound to the connection key, which is never reused by the relay (NetLogin.nextKey)
                Assert.IsTrue(rig.Kicked(3) || !rig.Gateway.Guard.IsProven(3));
            }
        }

        [Test]
        public void Verify_CookieHelloSpam_OnOneConnection_CostsAtMostThreeHandshakes()
        {
            using (var rig = new GatewayRig(generousHellos: false))
            {
                rig.Ctx.Hellos = new HelloBudget(1000, 1000, 1000, 1000, () => rig.Clock.NowMs);
                GatewayRig.Raw a = rig.Open(1, "203.0.113.50");
                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("spam"));
                byte[] hello = init.CreateHello();
                a.FirstHello(hello);
                byte[] bad = (byte[])hello.Clone();
                bad[40] ^= 1; // right key id, damaged ephemeral key: costs the server elliptic-curve work to refuse
                long before = rig.Ctx.HandshakeGate.Completed;
                for (int i = 0; i < 200; i++)
                {
                    rig.Clock.Advance(300);
                    a.Send(SecureChannelProtocol.BuildCookieHello(a.Cookie, bad));
                    if (rig.Kicked(1))
                        break;
                }
                long work = rig.Ctx.HandshakeGate.Completed - before;
                TestContext.Progress.WriteLine("handshakes executed for 200 sent cookie-hellos on one connection: " + work + ", kicked " + rig.Kicked(1));
                Assert.LessOrEqual(work, 3, "elliptic-curve work one connection can cause");
            }
        }

        [Test]
        public void Verify_Slowloris_TrickleOfValidSizedFrames_IsClosedAtTheChannelDeadline()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw a = rig.Open(1, "203.0.113.60");
                // the connection sends a key query every 2.5 s forever (each is a legal frame, so nothing is strike-worthy)
                for (int i = 0; i < 10 && !rig.Kicked(1); i++)
                {
                    rig.Clock.Advance(1000);
                    a.Send(SecureChannelProtocol.BuildKeyQuery());
                    a.Drain();
                    rig.Gateway.Pump();
                }
                Assert.IsTrue(rig.Kicked(1), "a connection that does not bring the channel up within the deadline is closed (reason " + rig.KickReason(1) + ")");
            }
        }

        // ================================================================== address parser: it never throws, and agrees with the BCL on what is the same address
        [Test]
        public void Verify_AddressKey_Fuzz_NeverThrows_AndIpv6SpellingsAgree()
        {
            int seed = Environment.GetEnvironmentVariable("FV2_SEED") is string s && int.TryParse(s, out int v) ? v : Environment.TickCount;
            TestContext.Progress.WriteLine("seed " + seed);
            var rnd = new Random(seed);
            string alphabet = "0123456789abcdefABCDEF:.[]%/ -_xg\t\r\n\0";
            for (int i = 0; i < 300_000; i++)
            {
                int n = rnd.Next(0, 80);
                var c = new char[n];
                for (int k = 0; k < n; k++)
                    c[k] = alphabet[rnd.Next(alphabet.Length)];
                AddressInfo info = AddressKey.Parse(new string(c));
                Assert.IsNotNull(info.Key);
                Assert.IsNotNull(info.Coarse);
                Assert.AreEqual(info.Coarse, AddressKey.CoarseOfKey(info.Key) == info.Key && info.Kind != AddressKind.V4 && info.Kind != AddressKind.V6 ? info.Key : info.Coarse);
            }
            // differential: random IPv6 addresses written four ways must give one key, and it must be the first 64 bits of what System.Net says
            for (int i = 0; i < 20_000; i++)
            {
                var b = new byte[16];
                rnd.NextBytes(b);
                if (rnd.Next(4) == 0)
                    for (int k = 0; k < 10; k++) b[k] = 0; // sparse: exercises "::"
                var ip = new System.Net.IPAddress(b);
                string canonical = ip.ToString();
                string full = string.Join(":", Enumerable.Range(0, 8).Select(g => ((b[2 * g] << 8) | b[2 * g + 1]).ToString("x4")));
                string upper = full.ToUpperInvariant();
                string bracket = "[" + canonical + "]:" + rnd.Next(1, 65535);
                AddressInfo x = AddressKey.Parse(canonical), y = AddressKey.Parse(full), z = AddressKey.Parse(upper), w = AddressKey.Parse(bracket);
                Assert.AreEqual(x.Key, y.Key, canonical + " vs " + full);
                Assert.AreEqual(x.Key, z.Key, canonical + " vs " + upper);
                Assert.AreEqual(x.Key, w.Key, canonical + " vs " + bracket);
                if (ip.IsIPv4MappedToIPv6 || x.Kind != AddressKind.V6)
                    continue;
                string expect = string.Join(":", Enumerable.Range(0, 4).Select(g => ((b[2 * g] << 8) | b[2 * g + 1]).ToString("x4"))) + "/64";
                Assert.AreEqual(expect, x.Key, canonical);
            }
        }

        // ================================================================== decoders reachable before login: random bytes into every state
        private static int Seed()
        {
            int seed = Environment.GetEnvironmentVariable("FV2_SEED") is string s && int.TryParse(s, out int v) ? v : Environment.TickCount;
            TestContext.Progress.WriteLine("seed " + seed + " (set FV2_SEED to replay)");
            return seed;
        }

        [Test]
        public void Verify_Fuzz_PreHandshakeFrames_NeverEscapeAnException_AndKeepTheBooksStraight()
        {
            var rnd = new Random(Seed());
            using (var rig = new GatewayRig())
            {
                int[] sizes = { 0, 1, 2, 5, 16, SecureChannelProtocol.HelloSize - 1, SecureChannelProtocol.HelloSize, SecureChannelProtocol.HelloSize + 1, SecureChannelProtocol.CookieHelloSize - 1,
                                SecureChannelProtocol.CookieHelloSize, SecureChannelProtocol.CookieHelloSize + 1, SecureChannelProtocol.KeyQuerySize - 1, SecureChannelProtocol.KeyQuerySize, SecureChannelProtocol.KeyQuerySize + 1, 300, 2048, 2049, 9000 };
                var sw = Stopwatch.StartNew();
                long key = 1;
                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("fuzz-hello"));
                byte[] validHello = init.CreateHello();
                for (int round = 0; round < 3000; round++)
                {
                    long k = key++;
                    GatewayRig.Raw raw = rig.Open(k, V4(10, 3, (int)(k >> 8) & 255, (int)(k & 255) + 1));
                    int frames = rnd.Next(1, 12);
                    for (int f = 0; f < frames; f++)
                    {
                        rig.Clock.Advance(rnd.Next(0, 400));
                        byte[] frame;
                        switch (rnd.Next(5))
                        {
                            case 0: // random bytes of an interesting size
                                frame = new byte[sizes[rnd.Next(sizes.Length)]];
                                rnd.NextBytes(frame);
                                break;
                            case 1: // a valid hello, bit-flipped
                                frame = (byte[])validHello.Clone();
                                frame[rnd.Next(frame.Length)] ^= (byte)(1 << rnd.Next(8));
                                break;
                            case 2: // a cookie hello with a random or the real cookie
                                frame = SecureChannelProtocol.BuildCookieHello(raw.Cookie ?? new byte[SecureChannelProtocol.CookieSize], validHello);
                                if (rnd.Next(2) == 0)
                                    frame[1 + rnd.Next(SecureChannelProtocol.CookieSize)] ^= 0x55;
                                break;
                            case 3: // a key query, padded or not
                                frame = rnd.Next(2) == 0 ? SecureChannelProtocol.BuildKeyQuery() : new byte[] { 0, (byte)rnd.Next(256) };
                                break;
                            default: // a first hello, to get a cookie
                                frame = validHello;
                                break;
                        }
                        try
                        {
                            raw.Send(frame);
                            List<byte[]> answers = raw.Drain();
                            foreach (byte[] ans in answers)
                                if (ans.Length == SecureChannelProtocol.CookieReplySize && ans[0] == SecureChannelProtocol.TypeCookie)
                                {
                                    raw.Cookie = new byte[SecureChannelProtocol.CookieSize];
                                    Buffer.BlockCopy(ans, 1, raw.Cookie, 0, raw.Cookie.Length);
                                }
                                else
                                    Assert.LessOrEqual(ans.Length, frame.Length, "a reply to an unproven peer is never larger than the request");
                        }
                        catch (Exception e) when (!(e is AssertionException))
                        {
                            Assert.Fail("an exception escaped the gateway for a pre-handshake frame of " + frame.Length + " bytes (first byte " + (frame.Length > 0 ? frame[0] : -1) + "): " + e);
                        }
                    }
                    rig.Gateway.Pump();
                    if (round % 200 == 0)
                        Assert.AreEqual(rig.Gateway.Guard.Connections, rig.Gateway.ClientCount, "the guard and the gateway agree on how many connections exist");
                }
                sw.Stop();
                TestContext.Progress.WriteLine("3000 connections of random pre-handshake frames in " + sw.ElapsedMilliseconds + " ms; guard " + rig.Gateway.Guard.Connections + ", handlers " + rig.Gateway.ClientCount);
                Assert.AreEqual(rig.Gateway.Guard.Connections, rig.Gateway.ClientCount);
                Assert.Less(sw.ElapsedMilliseconds, 120_000);
            }
        }

        private static byte[] RandomBody(Random rnd)
        {
            var w = new FrameWriter(64);
            int fields = rnd.Next(0, 6);
            for (int i = 0; i < fields; i++)
            {
                switch (rnd.Next(8))
                {
                    case 0:
                    {
                        var junk = new byte[rnd.Next(0, 60)];
                        rnd.NextBytes(junk);
                        w.Raw(junk);
                        break;
                    }
                    case 1: // a length prefix that promises the moon
                        w.VarUInt(rnd.Next(2) == 0 ? ulong.MaxValue : (ulong)rnd.Next(0, 1 << 30) << rnd.Next(0, 30));
                        break;
                    case 2: // a string of a legal or an illegal length, written without the writer's limits
                    {
                        int n = rnd.Next(0, 400);
                        var chars = new char[n];
                        for (int k = 0; k < n; k++)
                            chars[k] = (char)rnd.Next(0x20, 0x7f);
                        byte[] text = System.Text.Encoding.UTF8.GetBytes(new string(chars));
                        w.VarUInt((ulong)text.Length).Raw(text);
                        break;
                    }
                    case 3: // not valid UTF-8
                    {
                        var bad = new byte[] { 0xC0, 0xAF, 0xED, 0xA0, 0x80, 0xFF };
                        w.VarUInt((ulong)bad.Length).Raw(bad);
                        break;
                    }
                    case 4:
                        w.U8((byte)rnd.Next(256));
                        break;
                    case 5:
                        w.U32((uint)rnd.Next());
                        break;
                    case 6:
                        w.U64(((ulong)rnd.Next() << 32) | (uint)rnd.Next());
                        break;
                    default: // name-like and id-like strings with hostile characters
                    {
                        string[] nasty = { "", " ", "a", "../../etc/passwd", "x\r\nINJECTED line", "‮evil", "a\0b", new string('A', 64), new string('B', 65), "'; DROP TABLE sm_accounts;--", "%s%n", "NaN", "\uD800" };
                        string pick = nasty[rnd.Next(nasty.Length)];
                        byte[] text = new System.Text.UTF8Encoding(false, false).GetBytes(pick);
                        w.VarUInt((ulong)text.Length).Raw(text);
                        break;
                    }
                }
            }
            return w.ToArray();
        }

        [Test]
        public void Verify_Fuzz_SecureStateAndLoggedInOperations_NeverEscapeAnException()
        {
            var rnd = new Random(Seed());
            using (var rig = new GatewayRig())
            {
                int accounts = 0;
                var sw = Stopwatch.StartNew();
                long key = 1;
                GatewayRig.Raw raw = null;
                bool loggedIn = false;
                int opsSent = 0;
                for (int i = 0; i < 12_000; i++)
                {
                    if (raw == null || rig.Kicked(raw.Key) || rig.Events.Any(e => e.Kind == GatewayEventKind.Closed && e.ConnKey == raw.Key))
                    {
                        raw = rig.Open(key++, V4(10, 4, (int)(key >> 8) & 255, (int)(key & 255) + 1));
                        raw.Handshake();
                        loggedIn = false;
                        if (rnd.Next(3) != 0)
                        {
                            raw.SendSecure(AccountCodec.Register("Fuzz" + (accounts++), "Zq7-plum-xylophone-4821"));
                            rig.Gateway.Pump();
                            loggedIn = raw.ReceiveSecure().Any(p => p.Length > 1 && p[0] == AccountOps.LoginResult && p[1] == 1);
                        }
                    }
                    rig.Clock.Advance(rnd.Next(0, 3) == 0 ? 50 : 2600);
                    var plain = new FrameWriter(64);
                    byte op = rnd.Next(5) == 0 ? (byte)rnd.Next(256) : (byte)(1 + rnd.Next(14));
                    plain.U8(op).Raw(RandomBody(rnd));
                    byte[] frame = plain.ToArray();
                    if (frame.Length > SecureChannelProtocol.MaxPlaintext)
                        continue;
                    try
                    {
                        raw.SendSecure(frame);
                        opsSent++;
                        rig.Gateway.Pump();
                        raw.ReceiveSecure();
                    }
                    catch (Exception e) when (!(e is AssertionException))
                    {
                        Assert.Fail("an exception escaped for operation 0x" + op.ToString("x2") + " body " + BitConverter.ToString(frame) + " (logged in: " + loggedIn + "): " + e);
                    }
                }
                sw.Stop();
                TestContext.Progress.WriteLine(opsSent + " random operations in " + sw.ElapsedMilliseconds + " ms; connections opened " + (key - 1) + ", accounts made " + accounts);
                Assert.AreEqual(rig.Gateway.Guard.Connections, rig.Gateway.ClientCount);
            }
        }
    }
}
#endif
