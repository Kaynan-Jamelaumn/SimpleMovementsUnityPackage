#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Runtime.CompilerServices;
using System.IO;
using System.Text.RegularExpressions;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the pre-authentication transport (connection guard, address identity, hello and cookie protocol, frame caps, work queue). Every test is an attack or an honest-player scenario run on a
    /// manual clock (nothing sleeps for a rate limit). Tests in category <c>VerifyDefect</c> FAIL today: each one demonstrates a defect that is described in its comment; the others document attacks that hold.
    /// Plain C#, no Unity API.
    /// </summary>
    public class SecurityVerifyTransportTests
    {
        private const string Defect = "VerifyDefect";

        /// <summary>Bytes allocated by this thread so far, or -1 when the runtime cannot say (GC.GetAllocatedBytesForCurrentThread is not in .NET Standard 2.1, so it is reached by reflection).</summary>
        internal static long AllocatedBytes()
        {
            System.Reflection.MethodInfo m = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
            return m == null ? -1 : (long)m.Invoke(null, null);
        }

        private static string ThisFile([CallerFilePath] string file = "") => file;

        private sealed class Clock
        {
            public long Now = 50_000_000;
            public long Read() => Now;
        }

        // ================================================================== A2 AddressKey: fuzz
        [Test]
        public void Verify_AddressKey_NoInputThrows_AndEveryKeyIsCanonical()
        {
            var rng = new Random(12345);
            string[] seeds =
            {
                "1.2.3.4", "1.2.3.4:5000", "[2001:db8::1]:80", "2001:db8::1", "::ffff:1.2.3.4", "::1", "127.0.0.1", "fe80::1%eth0", "[::ffff:10.0.0.1]:1", "::", "0.0.0.0", "255.255.255.255",
                "2001:0db8:0000:0000:0000:ff00:0042:8329", "1:2:3:4:5:6:7:8", "1:2:3:4:5:6:1.2.3.4", "::1.2.3.4", "[::1]", "", " ", "localhost", "local", "?", "loopback",
            };
            string alphabet = "0123456789abcdefABCDEF:.[]%/ \t\r\n-_xX" + (char)0xe9 + (char)0x661 + (char)0xff11 + (char)0x2028;
            int checkedKeys = 0;
            for (int i = 0; i < 60_000; i++)
            {
                string s;
                int mode = rng.Next(3);
                if (mode == 0)
                {
                    var sb = new StringBuilder();
                    int len = rng.Next(0, 80);
                    for (int k = 0; k < len; k++)
                        sb.Append(alphabet[rng.Next(alphabet.Length)]);
                    s = sb.ToString();
                }
                else
                {
                    var sb = new StringBuilder(seeds[rng.Next(seeds.Length)]);
                    int edits = rng.Next(1, 4);
                    for (int e = 0; e < edits && sb.Length > 0; e++)
                    {
                        int p = rng.Next(sb.Length);
                        switch (rng.Next(3))
                        {
                            case 0: sb[p] = alphabet[rng.Next(alphabet.Length)]; break;
                            case 1: sb.Insert(p, alphabet[rng.Next(alphabet.Length)]); break;
                            default: sb.Remove(p, 1); break;
                        }
                    }
                    s = sb.ToString();
                }
                AddressInfo info = null_;
                Assert.DoesNotThrow(() => info = AddressKey.Parse(s), "input: " + Escape(s));
                Assert.IsNotNull(info.Key);
                Assert.IsNotNull(info.Coarse);
                if (info.Kind == AddressKind.V4)
                {
                    Assert.AreEqual(info.Key, AddressKey.Parse(info.Key).Key, "an IPv4 key parses to itself: " + Escape(s));
                    Assert.AreEqual(info.Coarse, AddressKey.CoarseOfKey(info.Key), "CoarseOfKey agrees with Parse: " + Escape(s));
                    checkedKeys++;
                }
                else if (info.Kind == AddressKind.V6)
                {
                    Assert.IsTrue(info.Key.EndsWith("/64") && info.Key.Length == 4 * 4 + 3 + 3, "canonical /64 key: " + info.Key);
                    Assert.AreEqual(info.Coarse, AddressKey.CoarseOfKey(info.Key), "CoarseOfKey agrees with Parse: " + Escape(s));
                    checkedKeys++;
                }
                else
                {
                    Assert.IsTrue(info.Key == AddressKey.UnknownKey || info.Key == AddressKey.LoopbackKey, "the special keys are the only others: " + info.Key);
                }
            }
            Assert.Greater(checkedKeys, 1000, "the fuzzer must actually reach valid addresses");
        }

        private static readonly AddressInfo null_ = default(AddressInfo);

        private static string Escape(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
                sb.Append(c < 0x20 || c > 0x7e ? "\\u" + ((int)c).ToString("x4") : c.ToString());
            return sb.ToString();
        }

        [Test]
        public void Verify_AddressKey_EveryTextFormOfOneIpv4_IsOneKey()
        {
            string[] forms = { "203.0.113.9", " 203.0.113.9 ", "203.0.113.9:1234", "::ffff:203.0.113.9", "[::ffff:203.0.113.9]:77", "::FFFF:203.0.113.9", "::ffff:cb00:7109", "0:0:0:0:0:ffff:203.0.113.9" };
            foreach (string f in forms)
                Assert.AreEqual("203.0.113.9", AddressKey.Parse(f).Key, f);
            string[] notThat = { "203.0.113", "203.0.113.9.1", "0313.0.113.9", "203.0.113.09", "0xcb.0.113.9", "3405803785", "203.0.113.9%eth0", "203.0.113.9:", "203.0.113.9:99999" };
            foreach (string f in notThat)
                Assert.AreEqual(AddressKind.Unknown, AddressKey.Parse(f).Kind, f + " must not be read as an address");
        }

        // ================================================================== A3: floods against the guard
        [Test]
        public void Verify_Flood_OneIpv6Subscriber_RotatingEverythingBelow64Bits_IsOneAddress_AndTheTableDoesNotGrow()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            int admitted = 0;
            for (int i = 0; i < 20_000; i++)
            {
                clock.Now += 3; // 333 connects a second
                string addr = "2001:db8:1:2:" + (i & 0xffff).ToString("x") + ":" + ((i * 7) & 0xffff).ToString("x") + ":" + (i >> 3).ToString("x") + ":1";
                if (g.OnConnect(i, addr) == GuardVerdict.Allow)
                    admitted++;
                if (i % 5 == 0)
                    foreach (long k in g.Overdue())
                        g.OnDisconnect(k);
            }
            Assert.LessOrEqual(g.PreAuthOf("2001:0db8:0001:0002/64"), new ConnectionGuardOptions().MaxPreAuthPerIp, "(finding V8: the pre-authentication cap of an address is six now, it was three)");
            Assert.LessOrEqual(g.Connections, 8);
            Assert.Less(admitted, 20_000 / 10, "one /64 is bounded by its own connect bucket and caps");
        }

        [Test]
        public void Verify_Flood_ManyDifferentIpv4Addresses_InOneSlash24_AreBoundedByTheNetworkBucketAndPool()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            int admitted = 0;
            for (int i = 0; i < 2000; i++)
            {
                clock.Now += 10; // 100 a second, each from another host of 198.51.100.0/24
                if (g.OnConnect(i, "198.51.100." + (i % 250 + 1)) == GuardVerdict.Allow)
                    admitted++;
            }
            Assert.LessOrEqual(g.PreAuthConnections, new ConnectionGuardOptions().MaxPreAuthPerCoarse, "the network's pre-auth aggregate cap holds");
            Assert.Less(admitted, 400, "40 burst + 10 per second for 20 s = 240 at most");
        }

        [Test]
        public void Verify_Flood_TheUnknownAddress_IsAPoolWithItsOwnSmallLimits_AndIsCounted()
        {
            var clock = new Clock();
            var metrics = new TestMetricsRegistry();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read, null, null, metrics);
            int admitted = 0;
            string[] garbage = { "", "   ", null, "garbage", "999.1.1.1", "1", "127.1", "::ffff:", new string('1', 200) };
            for (int i = 0; i < 1000; i++)
            {
                clock.Now += 5;
                if (g.OnConnect(i, garbage[i % garbage.Length]) == GuardVerdict.Allow)
                    admitted++;
            }
            Assert.LessOrEqual(g.PreAuthConnections, new ConnectionGuardOptions().MaxPreAuthUnknownAddress);
            Assert.LessOrEqual(admitted, 40 + 10 * 5 + 5, "the pool's connect bucket bounds the rate too");
            Assert.AreEqual(1000, metrics.Value("sm_guard_unknown_address_total"), "every one is counted, loudly");
        }

        // ------------------------------------------------------------------ spoofing: a source that never completes a round trip
        [Test]
        public void Verify_SpoofedConnects_NeverGetAVictimBanned_NoMatterHowMuchTheyMisbehave()
        {
            var clock = new Clock();
            var bans = new IpBanList(clock.Read);
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read, bans);
            for (int round = 0; round < 200; round++)
            {
                clock.Now += 2500;
                long key = 1000 + round;
                if (g.OnConnect(key, "198.51.100.77") != GuardVerdict.Allow)
                    continue;
                for (int k = 0; k < 20; k++)
                {
                    g.Strike(key, "garbage", 5);
                    g.OnHandshakeAttempt(key);
                    g.OnCookieRequest(key);
                }
                g.OnKicked(key, "abuse");
                g.OnDisconnect(key);
            }
            Assert.IsFalse(bans.IsBanned("198.51.100.77", out _), "unproven connections can only ever kick themselves");
        }

        [Test]
        public void Verify_ProvenAbuse_DoesBanTheAddress_ButNeverAnAddressThatIsShared()
        {
            var clock = new Clock();
            var bans = new IpBanList(clock.Read);
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read, bans);
            for (int round = 0; round < 6; round++)
            {
                clock.Now += 2500;
                long key = 2000 + round;
                if (g.OnConnect(key, "198.51.100.88") != GuardVerdict.Allow)
                    continue;
                g.OnProven(key);
                g.Strike(key, "abuse", 100);
                g.OnDisconnect(key);
            }
            Assert.IsTrue(bans.IsBanned("198.51.100.88", out _), "a proven abuser is banned (a short time)");
            clock.Now += 11 * 60_000;
            Assert.IsFalse(bans.IsBanned("198.51.100.88", out _), "and the ban is over after ten minutes");
        }

        // ------------------------------------------------------------------ eviction fairness
        [Test]
        public void Verify_Eviction_AFullPool_DoesNotRefuseAnHonestNewcomer_AndNeverEvictsAProvenOrLoggedInConnection()
        {
            var clock = new Clock();
            var o = new ConnectionGuardOptions { MaxPreAuthTotal = 20, MaxPreAuthPerCoarse = 1000 };
            var g = new ConnectionGuard(o, clock.Read);
            var honestProven = new List<long>();
            for (int i = 0; i < 5; i++)
            {
                clock.Now += 2100;
                Assert.AreEqual(GuardVerdict.Allow, g.Admit(i, "203.0." + i + ".1", false, out _));
                g.OnProven(i);
                honestProven.Add(i);
            }
            // the attacker fills the rest of the pool with idle, unproven connections from a handful of addresses
            long next = 100;
            for (int a = 0; a < 5; a++)
                for (int c = 0; c < 3; c++)
                {
                    clock.Now += 2100;
                    Assert.AreEqual(GuardVerdict.Allow, g.Admit(next++, "192.0.2." + (a + 1), false, out _));
                }
            Assert.AreEqual(20, g.PreAuthConnections);
            // an honest newcomer from an address with nothing here yet
            clock.Now += 2100;
            GuardVerdict v = g.Admit(5000, "198.18.7.7", false, out long evicted);
            Assert.AreEqual(GuardVerdict.Allow, v, "a newcomer whose address has no live connection is let in");
            Assert.AreNotEqual(ConnectionGuard.NoEviction, evicted);
            Assert.GreaterOrEqual(evicted, 100, "the victim is one of the attacker's idle, unproven connections");
            foreach (long p in honestProven)
                Assert.IsNotNull(g.AddressOf(p), "a proven connection is never evicted by an unproven newcomer");
            Assert.AreEqual(20, g.PreAuthConnections);
        }

        [Test]
        public void Verify_Eviction_WhenEveryConnectionInThePoolIsProvenButHalfOpen_ANewcomerIsAdmitted_AtTheCostOfTheOldestHalfOpenSocket()
        {
            var clock = new Clock();
            var o = new ConnectionGuardOptions { MaxPreAuthTotal = 6, MaxPreAuthPerCoarse = 1000 };
            var g = new ConnectionGuard(o, clock.Read);
            for (int i = 0; i < 6; i++)
            {
                clock.Now += 2100;
                Assert.AreEqual(GuardVerdict.Allow, g.Admit(i, "203.0." + i + ".1", false, out _));
                g.OnProven(i);
            }
            clock.Now += 2100;
            GuardVerdict v = g.Admit(99, "198.18.7.7", false, out long evicted);
            // (final verify F1: these six are proven but none finished its hello: half-open sockets cost an attacker nothing, so a newcomer from an address that holds nothing is let in at the cost of the oldest of them.
            // A proven connection that is further along (logged in) is never a victim: see AFullPool_OfProvenIdleConnections_...)
            Assert.AreEqual(GuardVerdict.Allow, v);
            Assert.AreEqual(0, evicted);
            Assert.AreEqual(6, g.PreAuthConnections);
        }

        // DEFECT. F3(d) / F20: blind (spoofed-source) connections "only consume the unproven pool and are evicted first". They also consume the VICTIM ADDRESS'S OWN connect bucket and per-address caps, and
        // eviction is only tried for the shared pools, never for the victim's own address: one blind connect a second keeps the bucket (burst 4, 0.5/s) empty for ever, so the REAL client at that address is refused
        // "connect rate" for as long as the attacker keeps it up. (Only matters where a transport lets a blind source create a connection: unverified for Tugboat/LiteNetLib.)
        [Test, Category(Defect)]
        public void Verify_BlindConnectsClaimingAVictimsAddress_CannotLockTheRealClientOutOfItsOwnAddress()
        {
            using (var rig = new GatewayRig())
            {
                const string victim = "198.51.100.7";
                long k = 10_000;
                int victimAdmitted = 0, victimTried = 0;
                for (int second = 0; second < 130; second++)
                {
                    rig.Gateway.OpenClient(k++, victim, false); // blind: it never says a word
                    rig.Clock.Advance(500);
                    if (second >= 30) // after the burst is spent: the real client retries once a second, between two of the attacker's attempts
                    {
                        long mine = 500_000 + second;
                        victimTried++;
                        rig.Gateway.OpenClient(mine, victim, false);
                        if (!rig.Kicked(mine))
                        {
                            victimAdmitted++;
                            rig.Gateway.CloseClient(mine);
                        }
                    }
                    rig.Clock.Advance(500);
                    rig.Gateway.Pump();
                }
                Assert.Greater(victimAdmitted, 0, "the real client at " + victim + " tried " + victimTried + " times in 100 seconds and was refused every time");
            }
        }

        // DEFECT (blocker for availability). The pre-authentication pool (200 in all, 3 per address, 64 per /24) is protected against idle UNPROVEN sockets by eviction, and a PROVEN connection is never evicted by a
        // newcomer. But a proven connection costs an attacker nothing (it echoes the cookie, completes the handshake and then says nothing, until the 60 s login deadline, then reconnects), and "proven" is exactly what a
        // few dozen real hosts can be. 67 hosts x 3 connections fill the pool; from then on every newcomer whose address holds no connection is refused (nobody is evictable) and nobody gets in, for as long as the
        // attacker keeps it up, however long ago a returning player authenticated. (The hello budget has a reserve lane for such players: the pool has none.)
        [Test, Category(Defect)]
        public void Verify_SeventyHostsHoldingProvenButIdleConnections_CannotShutOutEveryNewcomer_NotEvenAReturningPlayer()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            // a returning player who authenticated earlier from the address that will try again
            g.OnConnect(1, "203.0.113.250");
            g.OnProven(1);
            g.OnAuthenticated(1, "acct-returning");
            g.OnDisconnect(1);

            long nextKey = 1000;
            var botConn = new Dictionary<int, long>();
            Action<int> botConnect = bot =>
            {
                string addr = "198.51." + (100 + bot / 14) + "." + (bot % 14 + 1);
                for (int c = 0; c < 3; c++)
                {
                    long key = nextKey++;
                    if (g.Admit(key, addr, false, out long evicted) == GuardVerdict.Allow)
                    {
                        g.OnProven(key); // a real round trip: the cookie came back
                        g.OnStateChanged(key, ConnectionStage.Secure);
                        botConn[bot * 3 + c] = key;
                    }
                }
            };
            for (int bot = 0; bot < 70; bot++)
            {
                clock.Now += 300;
                botConnect(bot);
            }
            Assert.GreaterOrEqual(g.PreAuthConnections, 190, "the pool is full of the attacker's idle connections");

            int honestAdmitted = 0, honestTried = 0;
            long honestKey = 900_000;
            GuardVerdict lastVerdict = GuardVerdict.Allow;
            for (int second = 0; second < 600; second++)
            {
                clock.Now += 1000;
                foreach (long dead in g.Overdue())
                    g.OnDisconnect(dead);
                // each bot reconnects the moment its connection was ended (the pool is then free for a moment: whoever asks first gets it)
                for (int bot = 0; bot < 70; bot++)
                    if (botConn.Keys.Any(k => k / 3 == bot && g.AddressOf(botConn[k]) == null))
                    {
                        foreach (int k in botConn.Keys.Where(k => k / 3 == bot).ToList())
                            botConn.Remove(k);
                        botConnect(bot);
                    }
                if (second % 5 == 2 && second > 70) // the returning player tries every five seconds from the minute the attack is well under way
                {
                    honestTried++;
                    long key = honestKey++;
                    lastVerdict = g.Admit(key, "203.0.113.250", false, out _);
                    if (lastVerdict == GuardVerdict.Allow)
                    {
                        honestAdmitted++;
                        g.OnDisconnect(key);
                    }
                }
            }
            Assert.Greater(honestAdmitted, honestTried / 4, "the returning player was admitted " + honestAdmitted + " times in " + honestTried + " tries (last verdict " + lastVerdict + ", pre-auth pool " + g.PreAuthConnections + "/200) while 70 hosts held proven idle connections");
        }

        // DEFECT (blocker for the default deployment; Unity glue, so the check is a static one). Everything above (caps, eviction, the pre-auth pool) works on connections the guard HEARS about, and the guard hears about a
        // connection only when the network library has accepted it. NetBootstrap gives the transport maxPlayers (16) as its maximum number of clients, in-world players and strangers together: sixteen idle sockets from
        // six addresses (3 per address) fill it, and the 17th client is refused by the transport before OpenClient is ever called, so no limit, deadline or eviction of this module can act. (design F15(1): "transport cap
        // = inWorld + preAuth"). Fix: SetMaximumClients(maxPlayers + a pre-authentication allowance), with the guard enforcing both.
        [Test, Category(Defect)]
        public void Verify_TheTransportsClientLimit_LeavesRoomForUnauthenticatedConnections_SoTheGuardCanActOnThem()
        {
            string thisFile = ThisFile();
            string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile) ?? "", "..", "..", ".."));
            string path = Path.Combine(root, "Networking", "Runtime", "NetBootstrap.cs");
            if (!File.Exists(path))
                Assert.Ignore("NetBootstrap.cs not found from " + thisFile);
            string text = File.ReadAllText(path);
            Match m = Regex.Match(text, @"SetMaximumClients\(([^;]*)\);");
            Assert.IsTrue(m.Success, "the transport's client limit is set somewhere");
            string argument = m.Groups[1].Value.Trim();
            Assert.AreNotEqual("maxPlayers", argument, "the transport is told to accept exactly the in-world player cap (" + argument + "): the first N idle sockets lock every real player out before the guard sees them");
        }

        // DEFECT (minor). The default registration budget (five accounts an hour from one address) is applied to the address as the SERVER sees it: a household of six, a classroom, or every player behind one carrier
        // address or one hiding proxy shares it. The sixth family member is told "try again in 60 seconds" and the real wait is about twelve minutes (the bucket refills one token per 12 minutes).
        [Test, Category(Defect)]
        public void Verify_AHouseholdOfSix_MakingAccountsWithinTenMinutes_CanAllRegister()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var svc = new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations });
                int created = 0;
                for (int i = 0; i < 6; i++)
                {
                    clock.Advance(60_000);
                    if (svc.Register("family" + i + "member", "a good password " + i, "203.0.113.77").Ok)
                        created++;
                }
                Assert.AreEqual(6, created, "only " + created + " of 6 family members could make an account");
            }
        }

        // ------------------------------------------------------------------ shared addresses
        // DEFECT. F3(5): "shared" is decided by how many DISTINCT accounts authenticated from an address. An attacker makes three throwaway accounts from its own address (the registration limit allows five an hour) and
        // the address becomes "shared": four times the connections, twice the pre-auth slots, a quarter of the hello and byte cost, and it can NEVER be banned. The most valuable address penalty is thereby something an
        // attacker grants itself in three requests.
        [Test, Category(Defect)]
        public void Verify_AnAttacker_CannotMakeItsOwnAddressSharedAndBanImmune_WithThreeThrowawayAccounts()
        {
            var clock = new Clock();
            var bans = new IpBanList(clock.Read);
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read, bans);
            const string attacker = "198.51.100.200";
            for (int i = 0; i < 3; i++)
            {
                clock.Now += 2100;
                Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(i, attacker));
                g.OnAuthenticated(i, "throwaway-account-" + i);
            }
            Assert.IsFalse(g.IsShared("198.51.100.200"), "three accounts made by the same visitor in a minute are one visitor, not a household");
            for (int round = 0; round < 8; round++)
            {
                clock.Now += 2100;
                long key = 100 + round;
                if (g.OnConnect(key, attacker) != GuardVerdict.Allow)
                    continue;
                g.OnProven(key);
                g.Strike(key, "flood", 100);
                g.OnDisconnect(key);
            }
            Assert.IsTrue(bans.IsBanned("198.51.100.200", out _), "a proven flooder is banned however many accounts it made");
        }

        // DEFECT (minor). The connect-rate bucket is the one limit that is NOT raised for a shared address, so a hiding proxy / carrier NAT that the guard has already recognised as shared (thirty honest players behind it)
        // is still held to a burst of four and then ONE new connection every two seconds for all of them together (a busy evening on a carrier address is one new player a second).
        [Test, Category(Defect)]
        public void Verify_ASharedAddress_BehindWhichThirtyHonestPlayersLogInOneASecond_IsNotRefused()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            const string nat = "100.64.1.1";
            int refused = 0;
            for (int i = 0; i < 30; i++)
            {
                clock.Now += 1000; // one honest player a second behind the same address; each logs in within a second and the connection stays open
                if (g.OnConnect(i, nat) != GuardVerdict.Allow)
                {
                    refused++;
                    continue;
                }
                g.OnProven(i);
                g.OnAuthenticated(i, "player-" + i);
            }
            Assert.LessOrEqual(refused, 3, "refused " + refused + " of 30 honest players because the address is shared");
        }

        // DEFECT (minor). A household of six that starts the game together: the unauthenticated cap is 3 (shared detection needs three accounts to have LOGGED IN first), and the connect bucket's burst is 4.
        [Test, Category(Defect)]
        public void Verify_AHouseholdOfSixPlayers_PressingPlayWithinTenSeconds_AreAllAdmitted()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            int refused = 0;
            for (int i = 0; i < 6; i++)
            {
                clock.Now += 1500;
                if (g.OnConnect(i, "203.0.113.50") != GuardVerdict.Allow)
                    refused++;
                // each player takes about twenty seconds to type a password: nobody has logged in yet when the next one connects
            }
            Assert.AreEqual(0, refused, refused + " of 6 household members were refused their first connection attempt");
        }

        // ------------------------------------------------------------------ strikes
        // DEFECT (minor). A strike weight of NaN (or any value a relay computes from data) poisons the connection's score for good: Math.Max(0, NaN) is NaN, so the score is NaN for ever and "score >= KickScore" is never true.
        [Test, Category(Defect)]
        public void Verify_ANotANumberStrikeWeight_DoesNotMakeAConnectionUnkickable()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            g.OnConnect(1, "198.51.100.1");
            g.Strike(1, "relay bug", double.NaN);
            GuardVerdict last = GuardVerdict.Allow;
            for (int i = 0; i < 100; i++)
                last = g.Strike(1, "real abuse", 1);
            Assert.AreEqual(GuardVerdict.Kick, last, "100 real strikes after a NaN one must still kick");
        }

        [Test]
        public void Verify_RateLimitDrops_AreNeverAStrike_UntilTheLimitHasBeenHitFor2Seconds_ThenFractional()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            g.OnConnect(1, "198.51.100.1");
            g.OnStateChanged(1, ConnectionStage.LoggedIn);
            for (int i = 0; i < 400; i++)
                Assert.That(g.OnFrame(1) != GuardVerdict.Kick, "a one-instant burst of 400 frames after a stall is not abuse");
            int frames = 0;
            GuardVerdict v = GuardVerdict.Allow;
            for (int ms = 0; ms < 60_000 && v != GuardVerdict.Kick; ms += 10)
            {
                clock.Now += 10;
                v = g.OnFrame(1);
                frames++;
            }
            Assert.AreEqual(GuardVerdict.Kick, v, "100 frames a second for a minute is a flood");
            Assert.Less(frames * 10, 12_000, "...and it is ended within seconds, not after a minute");
        }

        // ================================================================== oversize: no allocation before the cap check
        [Test]
        public void Verify_AnOversizedFrame_IsRefusedByLengthAlone_WithoutCopyingOrAllocating()
        {
            using (var rig = new GatewayRig())
            {
                var big = new byte[40 * 1024 * 1024];
                big[0] = SecureChannelProtocol.TypeData;
                var raw = rig.Open(1, "198.51.100.9");
                raw.Handshake();
                GC.Collect();
                long before = AllocatedBytes();
                rig.Gateway.OnClientFrame(1, big);
                long allocated = AllocatedBytes() - before;
                if (before >= 0)
                    Assert.Less(allocated, 256 * 1024, "a 40 MiB frame must cost no copy: allocated " + allocated);
                Assert.IsTrue(rig.Kicked(1), "oversized = strike 5 and a kick");
            }
        }

        [Test]
        public void Verify_EveryFrameSize_ThatTheCurrentStateDoesNotAllow_IsAKick_AndNeverReachesTheHandler()
        {
            using (var rig = new GatewayRig())
            {
                int[] sizes = { 1, 2, 31, 85, 87, 102, 104, 129, 131, 1000, 8192, 100_000 };
                long key = 1;
                foreach (int size in sizes)
                {
                    var r = rig.Open(key, "198.51." + (key % 200) + ".9");
                    var frame = new byte[size];
                    frame[0] = SecureChannelProtocol.TypeKeyQuery;
                    int before = rig.ToClient.Count;
                    r.Send(frame);
                    if (size <= SecureChannelProtocol.KeyQuerySize)
                    {
                        // (finding V3) a key query of another length is an older client's: told "outdated" with one byte, not struck
                        Assert.IsFalse(rig.Kicked(key), "a " + size + " byte key query is an older client's, not an attack");
                        Assert.AreEqual(before + 1, rig.ToClient.Count, "it is told to update (" + size + ")");
                    }
                    else
                    {
                        Assert.IsTrue(rig.Kicked(key), "a " + size + " byte first frame is none of the three sizes and longer than any honest one");
                        Assert.AreEqual(before, rig.ToClient.Count, "and nothing at all is sent back to it (" + size + ")");
                    }
                    key++;
                    rig.Clock.Advance(2100);
                }
            }
        }

        // ================================================================== A4: hellos, cookies, amplification
        private static byte[] ValidLookingHello(Random rng, byte[] serverPublic)
        {
            var hello = new byte[SecureChannelProtocol.HelloSize];
            rng.NextBytes(hello);
            hello[0] = SecureChannelProtocol.TypeHello;
            hello[1] = SecureChannelProtocol.VersionByte;
            Buffer.BlockCopy(SecureChannelProtocol.KeyId(serverPublic), 0, hello, 2, SecureChannelProtocol.KeyIdSize);
            return hello;
        }

        [Test]
        public void Verify_FirstHelloFlood_CostsNoEllipticCurveWork_AndEveryReplyIsSmallerThanTheRequest()
        {
            using (var rig = new GatewayRig(generousHellos: false))
            {
                var rng = new Random(7);
                for (int c = 0; c < 400; c++)
                {
                    rig.Clock.Advance(500);
                    var raw = rig.Open(c, "10." + (c / 250) + "." + (c % 250) + ".1");
                    for (int h = 0; h < 8; h++)
                    {
                        byte[] hello = ValidLookingHello(rng, rig.Identity.Current.Public);
                        raw.Send(hello);
                    }
                    foreach (byte[] reply in raw.Drain())
                        Assert.LessOrEqual(reply.Length, SecureChannelProtocol.HelloSize, "an unproven peer must never receive more than it sent");
                }
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_hello_total{result=\"accepted\"}"), "no handshake without the cookie");
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_hello_total{result=\"refused\"}"), "no Diffie-Hellman was even attempted (each refused hello with a held key would cost one)");
            }
        }

        [Test]
        public void Verify_ForgedAndReplayedCookies_NeverReachTheEllipticCurveWork()
        {
            using (var rig = new GatewayRig(generousHellos: false))
            {
                var rng = new Random(11);
                // a real cookie of connection 1
                var victim = rig.Open(1, "198.51.100.1");
                byte[] hello1 = ValidLookingHello(rng, rig.Identity.Current.Public);
                victim.FirstHello(hello1);
                byte[] cookie = victim.Cookie;
                Assert.IsNotNull(cookie);
                // replayed on other connections (other connection keys, same address and other addresses), and random cookies
                for (int c = 2; c < 120; c++)
                {
                    rig.Clock.Advance(2100);
                    var raw = rig.Open(c, c % 2 == 0 ? "198.51.100.1" : "198.51.100." + c);
                    byte[] use = c % 3 == 0 ? cookie : Enumerable.Range(0, SecureChannelProtocol.CookieSize).Select(i => (byte)rng.Next(256)).ToArray();
                    raw.Send(SecureChannelProtocol.BuildCookieHello(use, ValidLookingHello(rng, rig.Identity.Current.Public)));
                    foreach (byte[] reply in raw.Drain())
                        Assert.LessOrEqual(reply.Length, SecureChannelProtocol.CookieHelloSize);
                }
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_hello_total{result=\"accepted\"}"));
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_hello_total{result=\"refused\"}"), "a cookie that is not ours costs one HMAC and nothing more");
            }
        }

        [Test]
        public void Verify_AHolderOfValidCookies_OneAddress_ObtainsAtMostItsHelloBudget_OfEllipticCurveWork()
        {
            using (var rig = new GatewayRig(generousHellos: false))
            {
                var rng = new Random(3);
                long key = 1;
                for (int second = 0; second < 120; second += 3)
                {
                    rig.Clock.Advance(3000);
                    var raw = rig.Open(key, "198.51.100.99");
                    byte[] first = ValidLookingHello(rng, rig.Identity.Current.Public);
                    raw.FirstHello(first);
                    for (int h = 0; h < 3; h++) // the most a connection may try
                        raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, ValidLookingHello(rng, rig.Identity.Current.Public)));
                    raw.Drain();
                    rig.Gateway.CloseClient(key);
                    key++;
                }
                double ecOps = rig.Metrics.Value("sm_account_hello_total{result=\"refused\"}") + 3 * rig.Metrics.Value("sm_account_hello_total{result=\"accepted\"}");
                Assert.Greater(ecOps, 0, "the attacker did get its share");
                // one X25519 per refused hello (the static key's agreement is done before the tag is checked): 2 in the burst + one per 2 s for 120 s
                Assert.LessOrEqual(ecOps, 2 + 120 / 2 + 2, "one address obtained " + ecOps + " elliptic-curve operations in two minutes");
            }
        }

        [Test]
        public void Verify_UnderAttack_StrangersAreStarved_ButAnAddressThatLoggedInRecentlyKeepsGettingHandshakes()
        {
            var clock = new Clock();
            var budget = new HelloBudget(20, 40, 2, 0.5, clock.Read);
            int trustedOk = 0, strangersOk = 0;
            for (int ms = 0; ms < 120_000; ms += 20)
            {
                clock.Now += 20;
                // 300 different strangers a second, and one trusted address that asks every two seconds
                for (int i = 0; i < 6; i++)
                    if (budget.TryAcquire("198.18." + (ms / 20 % 250) + "." + i, false, false, DefenseLevel.UnderAttack) == HelloVerdict.Allow)
                        strangersOk++;
                if (ms % 2000 == 0 && budget.TryAcquire("203.0.113.1", true, false, DefenseLevel.UnderAttack) == HelloVerdict.Allow)
                    trustedOk++;
            }
            Assert.GreaterOrEqual(trustedOk, 55, "the trusted address got " + trustedOk + " of 60");
            Assert.LessOrEqual(strangersOk, (int)(120 * 20 / 4.0 + 40) + 1, "strangers get at most the quartered budget");
        }

        [Test]
        public void Verify_ACookieIsSingleConnectionAndShortLived_ButAnHonestClientSurvivesTheRotation()
        {
            using (var rig = new GatewayRig())
            {
                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("cookie-life"));
                byte[] hello = init.CreateHello();
                var raw = rig.Open(1, "198.51.100.1");
                raw.FirstHello(hello);
                rig.Clock.Advance(61_000); // the secret rotated once while the cookie was on its way: the previous one is still accepted
                raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                List<byte[]> answers = raw.Drain();
                Assert.AreEqual(SecureChannelProtocol.TypeReply, answers[0][0], "a cookie lives between one and two periods");

                var init2 = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("cookie-life-2"));
                byte[] hello2 = init2.CreateHello();
                var raw2 = rig.Open(2, "198.51.100.2");
                raw2.FirstHello(hello2);
                rig.Clock.Advance(121_000); // two periods: gone
                raw2.Send(SecureChannelProtocol.BuildCookieHello(raw2.Cookie, hello2));
                foreach (byte[] a in raw2.Drain())
                    Assert.AreNotEqual(SecureChannelProtocol.TypeReply, a[0], "an expired cookie never reaches the handshake");
            }
        }

        [Test]
        public void Verify_TheHelloBudget_OneAddressCannotSpendMoreThanItsShare_OfTheServersHandshakes()
        {
            var clock = new Clock();
            var budget = new HelloBudget(50, 100, 2, 0.5, clock.Read);
            int allowedByOneAttacker = 0;
            for (int ms = 0; ms < 60_000; ms += 10)
            {
                clock.Now += 10;
                if (budget.TryAcquire("198.51.100.1", false, false, DefenseLevel.Normal) == HelloVerdict.Allow)
                    allowedByOneAttacker++;
            }
            Assert.LessOrEqual(allowedByOneAttacker, 2 + 60 / 2 + 1, "burst 2, then one per two seconds");
            // everybody else still has the whole global budget
            int honest = 0;
            for (int i = 0; i < 100; i++)
                if (budget.TryAcquire("203.0.113." + i, false, false, DefenseLevel.Normal) == HelloVerdict.Allow)
                    honest++;
            Assert.AreEqual(100, honest);
        }

        // ================================================================== A5: the work queue
        [Test]
        public void Verify_TheWorkQueue_UnderAFlood_NeverGrowsItsThreadsOrItsQueue_AndNeverBlocksTheCaller()
        {
            using (var queue = new AccountWorkQueue(false, 2, 2))
            {
                var release = new ManualResetEventSlim(false);
                int accepted = 0, busy = 0;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 5000; i++)
                {
                    try
                    {
                        queue.Run(() => { release.Wait(5000); return 1; }, r => { });
                        accepted++;
                    }
                    catch (BusyException)
                    {
                        busy++;
                    }
                }
                watch.Stop();
                release.Set();
                Assert.LessOrEqual(accepted, 2 + 2 + 2, "two running plus two waiting (a worker may have taken one more while we looped)");
                Assert.GreaterOrEqual(busy, 5000 - 6);
                Assert.Less(watch.ElapsedMilliseconds, 2000, "Run never waits for a worker");
            }
        }

        [Test]
        public void Verify_ThePump_HasABudgetPerCall_AndTheRestWaitsForTheNextCall()
        {
            // Since the work queue counts finished-but-not-pumped work as pending (AccountWorkQueue.Enqueue; AccountsHardeningTests and AccountsP3FixTests pin it: "a stalled pump holds the places"), a queue of two
            // places cannot hold 200 finished completions, and the old form of this test (retry Run on BusyException WITHOUT pumping) spun for ever. What the test protects is unchanged: a pump applies at most its
            // budget per call (a count, and milliseconds), and what is left waits for the next call, nothing lost. So the queue is made with room for all 200 completions, and every wait and retry is bounded.
            const int Total = 200;
            long now = 0;
            using (var queue = new AccountWorkQueue(false, 1, Total, () => now))
            {
                int applied = 0;
                int busy = 0;
                for (int i = 0; i < Total; i++)
                {
                    int tries = 0;
                    while (true)
                    {
                        try
                        {
                            queue.Run(() => 1, r =>
                            {
                                Interlocked.Increment(ref applied);
                                Interlocked.Increment(ref now);   // every completion costs one "millisecond" of the pump's clock
                            });
                            break;
                        }
                        catch (BusyException)
                        {
                            busy++;
                            if (++tries > 10_000)
                                Assert.Fail("work " + i + " of " + Total + " was still refused after " + tries + " tries (pending " + queue.Pending + ", ready " + queue.Ready + "): the queue never made room");
                            queue.Pump(64, 0);   // finished work holds its place until it is pumped: a retry that does not pump can never succeed
                            Thread.Sleep(0);
                        }
                    }
                }
                Assert.AreEqual(0, busy, "the queue has room for every completion: no pump was needed to accept them, so nothing was applied yet");
                Assert.IsTrue(SpinWait.SpinUntil(() => queue.Ready == Total, 10_000), "every piece of work finishes: ready " + queue.Ready + " of " + Total);
                Assert.AreEqual(0, Volatile.Read(ref applied), "nothing is applied before a pump");
                Assert.AreEqual(Total, queue.Pending, "finished work still counts until it is pumped");

                // the count budget: at most what was asked for, the rest waits
                int first = queue.Pump(10, 0);
                Assert.AreEqual(10, first, "exactly the count asked for (200 are waiting)");
                Assert.AreEqual(10, Volatile.Read(ref applied));
                Assert.AreEqual(Total - 10, queue.Ready, "the rest waits for the next call");
                Assert.AreEqual(Total - 10, queue.Pending);

                // the time budget: a completion costs one millisecond, so a budget of five stops after five
                int timed = queue.Pump(1000, 5);
                Assert.AreEqual(5, timed, "the pump stops when its milliseconds are used up");
                Assert.AreEqual(15, Volatile.Read(ref applied));

                // the next calls drain it; the loop is bounded, a pump that applies nothing fails the test instead of hanging it
                int calls = 0;
                while (queue.Pending > 0)
                {
                    if (++calls > 1000)
                        Assert.Fail("the pump did not drain the queue in " + calls + " calls: pending " + queue.Pending + ", ready " + queue.Ready + ", applied " + applied);
                    Assert.LessOrEqual(queue.Pump(64, 0), 64, "never more than the budget of a call");
                }
                Assert.AreEqual(Total, Volatile.Read(ref applied), "nothing is lost");
                Assert.AreEqual(0, queue.Ready);
            }
        }
    }
}
#endif
