#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Task B, account-level abuse controls: registration order and cost (B1), per-account budgets and sessions (B3), strike calibration (B4), log hygiene and fixed client texts (B5), takeover and stale-session
    /// races (B6). Every limit is driven by an injected manual clock: nothing here sleeps to see a limit refill. (B2, the name rules, is in AccountsNamesTests.)
    /// </summary>
    public class AccountsAbuseTests
    {
        private const string Password = "long-enough-pass";

        // ================================================================== a bare account service
        private sealed class Svc : IDisposable
        {
            public readonly ManualClock Clock = new ManualClock();
            public readonly ICharacterDatabase Db = LocalFileDatabase.OpenInMemory();
            public readonly AccountService Accounts;

            public Svc(Action<AccountPolicy> tweak = null)
            {
                // every limit OFF unless a test turns one on (0 = unlimited), cheap hashes
                var p = new AccountPolicy
                {
                    PasswordIterations = PasswordHasher.MinIterations,
                    HashAttemptsBurst = 0,
                    RegistrationsPerAddressPerHour = 0,
                    RegistrationsPerMinute = 0,
                    RegistrationsPerNetworkPerHour = 0,
                };
                tweak?.Invoke(p);
                Accounts = new AccountService(Db, Clock, p);
            }

            public long Hashes => Accounts.Policy.Gate.Completed;

            public void Dispose() => Db.Dispose();
        }

        private static string Key(string raw) => AddressKey.Parse(raw).Key;

        // ================================================================== B1: the name is looked up BEFORE anything is hashed
        [Test]
        public void ATakenName_IsAnsweredWithoutAHash_WithTheSameText_AndStillChargesTheAddress()
        {
            using (var s = new Svc(p => p.RegistrationsPerAddressPerHour = 3))
            {
                Assert.IsTrue(s.Accounts.Register("alice", Password, "1.1.1.1").Ok);
                long hashes = s.Hashes;
                AccountResult first = s.Accounts.Register("alice", Password, "2.2.2.2");
                Assert.IsFalse(first.Ok);
                Assert.AreEqual("That account name is taken.", first.Message);
                Assert.AreEqual(hashes, s.Hashes, "a taken name costs no hash: one indexed lookup");
                // the SAME text as before the change, and the same text as a race lost at creation
                Assert.AreEqual("taken", first.Reason);
                // the probe spent the address's registration budget: three probes, then the address is shut, FREE name or not
                Assert.IsFalse(s.Accounts.Register("alice", Password, "2.2.2.2").Ok);
                Assert.IsFalse(s.Accounts.Register("alice", Password, "2.2.2.2").Ok);
                AccountResult shut = s.Accounts.Register("a-free-name", Password, "2.2.2.2");
                Assert.IsFalse(shut.Ok, "the name oracle is not free: after three probes this address registers nothing");
                Assert.AreEqual("address", shut.Reason);
                Assert.AreEqual(hashes, s.Hashes, "and still no hash");
                Assert.IsTrue(s.Accounts.Register("a-free-name", Password, "3.3.3.3").Ok, "another address is unaffected");
            }
        }

        [Test]
        public void ATakenName_DoesNotUseTheServerWideCeiling()
        {
            using (var s = new Svc(p => { p.RegistrationsPerMinute = 2; p.RegistrationReservedShare = 0; }))
            {
                Assert.IsTrue(s.Accounts.CreateByOperator("taken-one", Password).Ok);
                for (int i = 0; i < 20; i++)
                    Assert.AreEqual("taken", s.Accounts.Register("taken-one", Password, "9.9.9." + i).Reason);
                Assert.IsTrue(s.Accounts.Register("real-one", Password, "8.8.8.1").Ok, "twenty probes for a taken name left the ceiling alone");
                Assert.IsTrue(s.Accounts.Register("real-two", Password, "8.8.8.2").Ok);
                AccountResult over = s.Accounts.Register("real-three", Password, "8.8.8.3");
                Assert.IsFalse(over.Ok);
                Assert.AreEqual("ceiling", over.Reason);
            }
        }

        [Test]
        public void ARegistrationRefusedForBudgetOrBusy_ReturnsBusy_AndNeverStartsAHash()
        {
            using (var s = new Svc(p => p.GlobalHashesPerSecond = 0.001))
            {
                // the global hash budget holds two hashes (its floor): spend them
                Assert.IsTrue(s.Accounts.Register("one-account", Password, "1.1.1.1").Ok);
                Assert.IsTrue(s.Accounts.Register("two-account", Password, "1.1.1.2").Ok);
                long hashes = s.Hashes;
                long rejected = s.Accounts.Policy.Gate.Rejected;
                AccountResult r = s.Accounts.Register("three-account", Password, "1.1.1.3");
                Assert.IsFalse(r.Ok);
                Assert.AreEqual("busy", r.Reason);
                Assert.AreEqual("The server is busy: try again in a moment.", r.Message);
                Assert.Greater(r.RetryAfterMs, 0);
                Assert.AreEqual(hashes, s.Hashes, "refused for budget: the hash never ran");
                Assert.IsNull(s.Db.FindAccountByName("three-account"), "and no account was made");
                // a login is the same: right password, no budget, no hash, "busy" (not "wrong password": the throttle must not count it)
                AccountResult login = s.Accounts.Login("one-account", Password, "1.1.1.9"); // (an address the owner is not known at: the reserved owner lane is for addresses the password was used from)
                Assert.IsFalse(login.Ok);
                Assert.AreEqual("busy", login.Reason);
                Assert.AreEqual(hashes, s.Hashes);
                Assert.AreEqual(0, s.Accounts.Throttle.RetryAfterMs("one-account", "1.1.1.9"), "a busy answer is not a wrong password");
            }
        }

        [Test]
        public void ARegistrationThatFindsEveryHashingSlotTaken_IsBusy_AndNeverWaits()
        {
            using (var s = new Svc())
            {
                HashingGate gate = s.Accounts.Policy.Gate;
                int slots = gate.Capacity;
                var release = new ManualResetEventSlim(false);
                var holding = new CountdownEvent(slots);
                var holders = new List<Task>();
                for (int i = 0; i < slots; i++)
                    holders.Add(Task.Run(() => gate.RunBlocking(() =>
                    {
                        holding.Signal();
                        release.Wait(10_000);
                        return 1;
                    })));
                try
                {
                    Assert.IsTrue(holding.Wait(5000), "every slot is held");
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    AccountResult r = s.Accounts.Register("blocked-one", Password, "4.4.4.4");
                    watch.Stop();
                    Assert.IsFalse(r.Ok);
                    Assert.AreEqual("busy", r.Reason);
                    Assert.Less(watch.ElapsedMilliseconds, 1000, "busy at once: a request never parks a thread for a slot");
                    Assert.IsNull(s.Db.FindAccountByName("blocked-one"));
                }
                finally
                {
                    release.Set();
                    Task.WaitAll(holders.ToArray(), 10_000);
                }
                Assert.IsTrue(s.Accounts.Register("blocked-one", Password, "4.4.4.4").Ok, "and when a slot is free again it works");
            }
        }

        // ================================================================== B1: the ceiling is split
        [Test]
        public void TheRegistrationCeiling_IsSplit_AFloodFromABusyNetworkCannotStarveInvitedOrQuietPeople()
        {
            using (var s = new Svc(p => { p.RegistrationsPerMinute = 20; p.RegistrationReservedShare = 0.4; }))
            {
                var c = new RegistrationCeiling(20, 0.4, () => s.Clock.NowMs);
                Assert.AreEqual(8, c.ReservedPerMinute);
                Assert.AreEqual(12, c.BestEffortPerMinute);
                // the flood: one network, a new address every time (so no per-address limit helps), 300 attempts
                int floodOk = 0;
                for (int i = 0; i < 300; i++)
                    if (s.Accounts.Register("flood" + i, Password, "7.7.7." + (i % 250 + 1)).Ok)
                        floodOk++;
                Assert.AreEqual(3 + 12, floodOk, "the first three attempts of a network are quiet (they use the reserved share); after that only the twelve best-effort places");
                // a real player from another, quiet network still gets in: the reserved share is not gone
                Assert.IsTrue(s.Accounts.Register("real-player", Password, "50.60.70.80").Ok);
                // the holder of an invitation code is in good standing even from the network that is flooding
                var book = new InviteCodeBook();
                book.Add("LAUNCH-2026");
                AccountResult invited = s.Accounts.Register("invited-one", Password, "7.7.7.200", "launch-2026", book);
                Assert.IsTrue(invited.Ok, invited.Message);
                // the same address WITHOUT a code is refused: the flood stays starved
                AccountResult plain = s.Accounts.Register("plain-one", Password, "7.7.7.201");
                Assert.IsFalse(plain.Ok);
                Assert.AreEqual("ceiling", plain.Reason);
                // a minute later the best-effort share has refilled
                s.Clock.Advance(61_000);
                Assert.IsTrue(s.Accounts.Register("after-a-minute", Password, "7.7.7.99").Ok);
            }
        }

        [Test]
        public void ARegistrationCeiling_WithNoReservedShare_IsOnePlainBucket_AndAllReservedIsFine()
        {
            var clock = new ManualClock();
            var plain = new RegistrationCeiling(5, 0.0, () => clock.NowMs);
            for (int i = 0; i < 5; i++)
                Assert.IsTrue(plain.TryTake(false));
            Assert.IsFalse(plain.TryTake(false));
            Assert.IsFalse(plain.TryTake(true));
            var all = new RegistrationCeiling(5, 1.0, () => clock.NowMs);
            Assert.IsFalse(all.TryTake(false), "a ceiling that is all reserved lets nobody else in");
            Assert.IsTrue(all.TryTake(true));
        }

        [Test]
        public void ABotnetOverManyNetworks_LooksLikeQuietStrangers_ThisIsADocumentedLimit()
        {
            // PINNED, not praised: one attempt from each of many networks is not told from a crowd of honest strangers by this mechanism. The proof of work bound to the secure session (design F2) closes it.
            using (var s = new Svc(p => { p.RegistrationsPerMinute = 10; p.RegistrationReservedShare = 0.4; }))
            {
                int ok = 0;
                for (int i = 0; i < 100; i++)
                    if (s.Accounts.Register("bot" + i, Password, (i + 10) + "." + (i + 20) + ".30.40").Ok)
                        ok++;
                Assert.AreEqual(10, ok, "the whole ceiling (reserved and best-effort) is what a botnet of single attempts can take: it is still a CEILING, not unbounded");
            }
        }

        // ================================================================== B1: per-/24 and per-/48 buckets
        [Test]
        public void RegistrationsPerNetwork_AnIPv4Slash24_IsOneNetwork()
        {
            using (var s = new Svc(p => { p.RegistrationsPerNetworkPerHour = 20; p.RegistrationsPerAddressPerHour = 5; }))
            {
                for (int i = 0; i < 20; i++)
                    Assert.IsTrue(s.Accounts.Register("net-a-" + i, Password, Key("10.1.2." + (i + 1))).Ok, "address " + i);
                AccountResult r = s.Accounts.Register("net-a-over", Password, Key("10.1.2.99"));
                Assert.IsFalse(r.Ok);
                Assert.AreEqual("network", r.Reason);
                Assert.IsTrue(s.Accounts.Register("net-b-0", Password, Key("10.1.3.1")).Ok, "the next /24 is another network");
                s.Clock.Advance(3 * 60 * 1000); // refill: 20 an hour is one every three minutes
                Assert.IsTrue(s.Accounts.Register("net-a-later", Password, Key("10.1.2.98")).Ok);
            }
        }

        [Test]
        public void RegistrationsPerNetwork_AnIPv6Slash48_IsOneNetwork_AndOneSlash64IsOneAddress()
        {
            using (var s = new Svc(p => { p.RegistrationsPerNetworkPerHour = 20; p.RegistrationsPerAddressPerHour = 5; }))
            {
                // 20 different /64s of one /48 (what a subscriber who rotates addresses can do)
                for (int i = 0; i < 20; i++)
                    Assert.IsTrue(s.Accounts.Register("v6-" + i, Password, Key("2001:db8:aaaa:" + (i + 1).ToString("x") + "::1")).Ok);
                AccountResult over = s.Accounts.Register("v6-over", Password, Key("2001:db8:aaaa:ffff::1"));
                Assert.AreEqual("network", over.Reason);
                Assert.IsTrue(s.Accounts.Register("v6-other-net", Password, Key("2001:db8:bbbb:1::1")).Ok);
                // and ONE /64 (any interface id in it) is one ADDRESS: five an hour
                using (var t = new Svc(p => { p.RegistrationsPerNetworkPerHour = 100; p.RegistrationsPerAddressPerHour = 5; }))
                {
                    for (int i = 0; i < 5; i++)
                        Assert.IsTrue(t.Accounts.Register("one64-" + i, Password, Key("2001:db8:cccc:1::" + (i + 1).ToString("x"))).Ok);
                    Assert.AreEqual("address", t.Accounts.Register("one64-over", Password, Key("2001:db8:cccc:1:ffff::9")).Reason);
                }
            }
        }

        [Test]
        public void TheCoarseNetworkOfAKey_IsTheSameTextTheAddressParserGives()
        {
            foreach (string raw in new[] { "1.2.3.4", "1.2.3.4:5555", "::ffff:9.8.7.6", "2001:db8:1:2:3:4:5:6", "[2001:db8:ff:1::1]:4000", "fe80::1%eth0" })
            {
                AddressInfo info = AddressKey.Parse(raw);
                Assert.AreEqual(info.Coarse, AddressKey.CoarseOfKey(info.Key), raw);
            }
            foreach (string special in new[] { AddressKey.UnknownKey, AddressKey.LoopbackKey, AddressKey.LocalKey })
                Assert.AreEqual(special, AddressKey.CoarseOfKey(special));
            Assert.AreEqual(AddressKey.UnknownKey, AddressKey.CoarseOfKey(null));
            Assert.AreEqual(AddressKey.UnknownKey, AddressKey.CoarseOfKey(""));
            Assert.AreEqual("not-a-key", AddressKey.CoarseOfKey("not-a-key"), "text that is not a key of this class is a network of its own");
            Assert.AreEqual("1.2.3", AddressKey.CoarseOfKey("1.2.3"));
            Assert.DoesNotThrow(() => AddressKey.CoarseOfKey(new string('x', 10_000)));
        }

        // ================================================================== B1: invitation codes
        [Test]
        public void InviteCodes_AreCheckedInConstantTime_AreCaseAndSpaceInsensitive_AndNothingIsStoredInTheClear()
        {
            var book = new InviteCodeBook();
            string code = InviteCodeBook.NewCode();
            Assert.AreEqual(23, code.Length);
            Assert.IsTrue(book.Add(code));
            Assert.IsFalse(book.Add(code.ToLowerInvariant()), "the same code in another case is the same code");
            Assert.IsTrue(book.IsValid(code));
            Assert.IsTrue(book.IsValid(code.ToLowerInvariant()));
            Assert.IsTrue(book.IsValid(" " + code.Replace("-", " ") + " "));
            Assert.IsFalse(book.IsValid(code.Substring(0, code.Length - 1)), "a prefix is not the code");
            Assert.IsFalse(book.IsValid(code + "A"));
            Assert.IsFalse(book.IsValid(null));
            Assert.IsFalse(book.IsValid(""));
            Assert.IsFalse(book.IsValid(new string('A', 5000)), "text of any length is refused without being hashed");
            Assert.IsFalse(book.IsValid("ABC\u0000DEF"));
            // 1000 codes: a wrong code of the same shape is refused, and a right one found among them
            for (int i = 0; i < 1000; i++)
                book.Add(InviteCodeBook.NewCode());
            Assert.AreEqual(1001, book.Count);
            Assert.IsTrue(book.IsValid(code));
            Assert.IsFalse(book.IsValid(InviteCodeBook.NewCode()));
            // nothing readable is kept: no field of the book holds the text of the code
            string needle = code.Replace("-", "");
            foreach (FieldInfo f in typeof(InviteCodeBook).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
            {
                object v = f.GetValue(book);
                if (v is string str)
                    StringAssert.DoesNotContain(needle, str.ToUpperInvariant());
                if (v is System.Collections.IEnumerable list && !(v is string))
                    foreach (object e in list)
                        foreach (FieldInfo ef in e.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                        {
                            object ev = ef.GetValue(e);
                            if (ev is string es)
                                StringAssert.DoesNotContain(needle, es.ToUpperInvariant());
                            if (ev is byte[] eb)
                                Assert.AreNotEqual(Encoding.UTF8.GetBytes(needle), eb, "only a keyed hash is kept");
                        }
            }
            Assert.IsTrue(book.Remove(code));
            Assert.IsFalse(book.IsValid(code));
        }

        [Test]
        public void InviteCodes_UsesAreTaken_AndGivenBackWhenTheRegistrationDoesNotHappen()
        {
            using (var s = new Svc())
            {
                var book = new InviteCodeBook();
                book.Add("ONE-SHOT", 1);
                Assert.IsTrue(s.Accounts.CreateByOperator("already-there", Password).Ok);
                AccountResult taken = s.Accounts.Register("already-there", Password, "1.1.1.1", "one-shot", book);
                Assert.AreEqual("taken", taken.Reason);
                Assert.IsTrue(book.IsValid("ONE-SHOT"), "the code was not used up by a registration that did not happen");
                Assert.IsTrue(s.Accounts.Register("first-use", Password, "1.1.1.2", "ONE-SHOT", book).Ok);
                AccountResult second = s.Accounts.Register("second-use", Password, "1.1.1.3", "ONE-SHOT", book);
                Assert.IsFalse(second.Ok);
                Assert.AreEqual("invite", second.Reason);
                Assert.AreEqual("A valid invitation code is needed to make an account here.", second.Message);
                Assert.IsNull(s.Db.FindAccountByName("second-use"));
            }
        }

        [Test]
        public void WhileInviteCodesAreRequired_NoCodeOrAWrongOne_IsRefused_AnEmptyBookFailsClosed_AndGuessingIsNotFree()
        {
            using (var s = new Svc(p => p.RegistrationsPerAddressPerHour = 4))
            {
                var book = new InviteCodeBook();
                book.Add("RIGHT-CODE");
                Assert.AreEqual("invite", s.Accounts.Register("no-code", Password, "5.5.5.5", null, book).Reason);
                Assert.AreEqual("invite", s.Accounts.Register("wrong-code", Password, "5.5.5.5", "WRONG-CODE", book).Reason);
                Assert.AreEqual("invite", s.Accounts.Register("close-code", Password, "5.5.5.5", "RIGHT-COD", book).Reason);
                long hashes = s.Hashes;
                Assert.AreEqual(0, hashes, "a refused code never reaches the hash");
                Assert.AreEqual("invite", s.Accounts.Register("empty-book", Password, "6.6.6.6", "RIGHT-CODE", new InviteCodeBook()).Reason, "required but no codes: nobody gets in");
                Assert.IsTrue(s.Accounts.Register("right-code", Password, "5.5.5.5", "right-code", book).Ok, "the fourth try of this address, and the right one");
                // guessing costs the per-address budget: the fifth try is refused whatever the code
                Assert.AreEqual("address", s.Accounts.Register("one-more", Password, "5.5.5.5", "RIGHT-CODE", book).Reason, "a guess that is right is still refused once the address is spent");
            }
        }

        [Test]
        public void InviteCodes_OverTheWire_TheServerAsksForOne_AndTheFrameWithoutOneIsTheOldFrame()
        {
            using (var rig = new GatewayRig())
            {
                rig.Settings.InviteCodeRequired = true;
                rig.Settings.InviteCodes.Add("BETA-KEY-1");
                AccountClient c = rig.Connect(1, "10.0.0.1");
                Assert.IsTrue(c.Info.InviteRequired, "the client is told, and can ask the player");
                Assert.IsTrue(c.Register("newcomer", Password));
                Assert.AreEqual(ClientPhase.Secure, c.Phase);
                StringAssert.Contains("invitation code", c.Message);
                rig.Clock.Advance(2000);
                Assert.IsTrue(c.Register("newcomer", Password, "wrong"));
                Assert.AreEqual(ClientPhase.Secure, c.Phase);
                rig.Clock.Advance(2000);
                Assert.IsTrue(c.Register("newcomer", Password, "beta-key-1"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                // login is never gated by the code
                AccountClient again = rig.Connect(2, "10.0.0.2");
                Assert.IsTrue(again.Login("newcomer", Password));
                Assert.AreEqual(ClientPhase.LoggedIn, again.Phase, again.Message);
                Assert.AreEqual(AccountCodec.Register("a", "b").Length, AccountCodec.Register("a", "b", "").Length, "no code: no extra bytes on the wire");
                CollectionAssert.AreNotEqual(AccountCodec.Register("a", "b"), AccountCodec.Register("a", "b", "c"), "a code is on the wire when there is one (both frames are padded to the same size: L1-F18)");
                // an open server does not ask
                using (var open = new GatewayRig())
                    Assert.IsFalse(open.Connect(1, "10.0.0.1").Info.InviteRequired);
            }
        }

        // ================================================================== a session of one account at a time (B3)
        private static AccountClient Join(GatewayRig rig, long key, string ip, string account = "alice", bool register = false)
        {
            AccountClient c = rig.Connect(key, ip);
            Assert.AreEqual(ClientPhase.Secure, c.Phase, c.FailureReason);
            Assert.IsTrue(register ? c.Register(account, Password) : c.Login(account, Password));
            Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
            return c;
        }

        private static string MakeCharacter(GatewayRig rig, AccountClient c, string name)
        {
            rig.Clock.Advance(1100);
            Assert.IsTrue(c.CreateCharacter(name, "{\"race\":\"elf\"}"));
            Assert.AreEqual("Character created.", c.Message, name);
            return c.Characters.First(e => e.Name == name).Id;
        }

        private static void EnterAndSettle(GatewayRig rig, long key, AccountClient c, string id)
        {
            rig.Clock.Advance(1100);
            Assert.IsTrue(c.EnterWorld(id));
            rig.Gateway.ReportEnter(key, true, "");
            Assert.AreEqual(ClientPhase.InWorld, c.Phase, c.Message);
        }

        private static void Leave(GatewayRig rig, long key, AccountClient c)
        {
            rig.Clock.Advance(1100);
            Assert.IsTrue(c.LeaveWorld());
            rig.Gateway.ReportWorldLeft(key);
            Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
        }

        [Test]
        public void ATwoSessionCap_AThirdLoginEndsTheOldest_WithANotice_AndTheRelayIsToldToDisconnectIt()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                AccountClient b = Join(rig, 2, "10.0.0.2");
                AccountClient other = Join(rig, 20, "10.0.0.20", "bob", register: true);
                Assert.AreEqual(2, rig.Ctx.Sessions.SessionCount(rig.Db.FindAccountByName("alice").Id));
                Assert.IsFalse(rig.Kicked(1));
                AccountClient c = Join(rig, 3, "10.0.0.3");
                Assert.AreEqual(ClientPhase.Closed, a.Phase, "the oldest is gone");
                Assert.AreEqual(AccountSessions.AnotherLoginText, a.FailureReason, "a fixed sentence, not something a relay chose");
                Assert.IsTrue(rig.Kicked(1), "the relay gets the Kick event and disconnects the connection");
                GatewayEvent kick = rig.Events.First(e => e.Kind == GatewayEventKind.Kick && e.ConnKey == 1);
                Assert.AreEqual(rig.Db.FindAccountByName("alice").Id, kick.AccountId);
                Assert.AreEqual(ClientPhase.LoggedIn, b.Phase);
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
                Assert.AreEqual(ClientPhase.LoggedIn, other.Phase, "another account is untouched");
                Assert.AreEqual(3, rig.Gateway.ClientCount);
                Assert.AreEqual(new long[] { 2, 3 }, rig.Ctx.Sessions.SessionsOf(rig.Db.FindAccountByName("alice").Id));
                AccountClient d = Join(rig, 4, "10.0.0.4");
                Assert.AreEqual(ClientPhase.Closed, b.Phase, "then the next oldest");
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
                Assert.AreEqual(ClientPhase.LoggedIn, d.Phase);
                Assert.AreEqual(2.0, rig.Metrics.Value("sm_account_sessions_ended_total{reason=\"another_login\"}"), "two sessions were ended on purpose");
            }
        }

        [Test]
        public void AFailedLogin_NeverEndsAnotherSession_AndALoginAfterALogoutDoesNotCountTheOldOne()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                AccountClient b = Join(rig, 2, "10.0.0.2");
                AccountClient attacker = rig.Connect(3, "10.0.0.3");
                Assert.IsTrue(attacker.Login("alice", "not-the-password-at-all"));
                Assert.AreEqual(ClientPhase.Secure, attacker.Phase);
                Assert.AreEqual(ClientPhase.LoggedIn, a.Phase, "somebody guessing the password cannot log the owner out");
                Assert.AreEqual(ClientPhase.LoggedIn, b.Phase);
                a.Logout();
                Assert.IsFalse(rig.Ctx.Sessions.IsRegistered(1));
                AccountClient c = Join(rig, 4, "10.0.0.4");
                Assert.AreEqual(ClientPhase.LoggedIn, b.Phase, "the logout freed a place: nobody was ended");
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
            }
        }

        [Test]
        public void TheKickedSession_WasInWorld_TheRelayStillLearnsWhichCharacterToStore()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                string id = MakeCharacter(rig, a, "Aria");
                EnterAndSettle(rig, 1, a, id);
                Join(rig, 2, "10.0.0.2");
                Join(rig, 3, "10.0.0.3");
                Assert.AreEqual(ClientPhase.Closed, a.Phase);
                GatewayEvent closed = rig.Events.Last(e => e.Kind == GatewayEventKind.Closed && e.ConnKey == 1);
                Assert.AreEqual(id, closed.CharacterId, "the relay despawns and stores the character that was in the world");
                Assert.IsFalse(closed.ByRelay);
                Assert.IsTrue(rig.Kicked(1));
                // the relay's late answers for a session that no longer exists are ignored
                Assert.DoesNotThrow(() => rig.Gateway.ReportWorldLeft(1));
                Assert.DoesNotThrow(() => rig.Gateway.ReportEnter(1, true, ""));
            }
        }

        // ================================================================== enter and leave budgets (B3)
        [Test]
        public void EnterAndLeave_ArePerAccount_SixAMinute_AndTheyAreSharedByEveryConnectionOfTheAccount()
        {
            using (var rig = new GatewayRig(tweak: c => c.Abuse = new AccountAbuseOptions { LeaveCooldownMs = 0 }))
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                string id = MakeCharacter(rig, a, "Aria");
                for (int i = 0; i < 3; i++)
                {
                    EnterAndSettle(rig, 1, a, id);   // an enter
                    Leave(rig, 1, a);                // and a leave: six events in all
                }
                rig.Clock.Advance(1100);
                Assert.IsTrue(a.EnterWorld(id));
                Assert.AreEqual(ClientPhase.LoggedIn, a.Phase, "the seventh event is refused");
                StringAssert.Contains("too quickly", a.Message);
                Assert.IsFalse(rig.Kicked(1), "a budget is not a violation");
                // a SECOND connection of the same account shares the budget (the budget is per account, not per session)
                AccountClient b = Join(rig, 2, "10.0.0.2");
                rig.Clock.Advance(1100);
                Assert.IsTrue(b.EnterWorld(id));
                StringAssert.Contains("too quickly", b.Message);
                // reconnecting does not reset it
                b.Logout();
                AccountClient c = Join(rig, 3, "10.0.0.3");
                rig.Clock.Advance(1100);
                Assert.IsTrue(c.EnterWorld(id));
                StringAssert.Contains("too quickly", c.Message);
                // a minute after the first event the window has moved on
                rig.Clock.Advance(61_000);
                Assert.IsTrue(c.EnterWorld(id));
                Assert.AreEqual(ClientPhase.Entering, c.Phase, c.Message);
                Assert.AreEqual(0, rig.Events.Count(e => e.Kind == GatewayEventKind.Kick && (e.ConnKey == 1 || e.ConnKey == 3)));
            }
        }

        [Test]
        public void AfterALeave_TheAccountWaitsTenSecondsBeforeEnteringAgain()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                string id = MakeCharacter(rig, a, "Aria");
                EnterAndSettle(rig, 1, a, id);
                Leave(rig, 1, a);
                rig.Clock.Advance(1100);
                Assert.IsTrue(a.EnterWorld(id));
                Assert.AreEqual(ClientPhase.LoggedIn, a.Phase);
                StringAssert.Contains("wait", a.Message);
                StringAssert.Contains("seconds", a.Message);
                rig.Clock.Advance(9000);
                Assert.IsTrue(a.EnterWorld(id));
                Assert.AreEqual(ClientPhase.Entering, a.Phase, "ten seconds after the leave");
                Assert.IsFalse(rig.Kicked(1));
            }
        }

        [Test]
        public void ALeaveIsNeverRefusedByTheBudget_ApersonMustAlwaysBeAbleToGetOut()
        {
            using (var rig = new GatewayRig(tweak: c => c.Abuse = new AccountAbuseOptions { EnterLeaveEvents = 1, LeaveCooldownMs = 0 }))
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                string id = MakeCharacter(rig, a, "Aria");
                EnterAndSettle(rig, 1, a, id);          // the one event the window allows
                rig.Clock.Advance(1100);
                Assert.IsTrue(a.LeaveWorld());
                Assert.IsNotNull(rig.Events.LastOrDefault(e => e.Kind == GatewayEventKind.LeaveWorld), "the leave reaches the game server although the window is full");
            }
        }

        // ================================================================== character budgets (B3)
        [Test]
        public void CharacterCreates_AreLimitedPerAccountPerDay_AndTheyOutliveTheConnection()
        {
            using (var rig = new GatewayRig(tweak: c => c.Abuse = new AccountAbuseOptions { CharacterCreatesPerDay = 3 }))
            {
                rig.Settings.MaxCharactersPerAccount = 50;
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                MakeCharacter(rig, a, "Aria");
                MakeCharacter(rig, a, "Bran");
                MakeCharacter(rig, a, "Cora");
                rig.Clock.Advance(1100);
                Assert.IsTrue(a.CreateCharacter("Dara", "{}"));
                StringAssert.Contains("too many characters today", a.Message);
                Assert.AreEqual(3, a.Characters.Length);
                Assert.IsFalse(rig.Kicked(1), "a budget is not a violation");
                // a new connection does not help
                a.Logout();
                AccountClient b = Join(rig, 2, "10.0.0.2");
                rig.Clock.Advance(1100);
                Assert.IsTrue(b.CreateCharacter("Dara", "{}"));
                StringAssert.Contains("too many characters today", b.Message);
                // a name that is not valid does not spend the budget (it never reaches the database)
                rig.Clock.Advance(23L * 60 * 60 * 1000);
                Assert.IsTrue(b.CreateCharacter("Admin", "{}"));
                StringAssert.Contains("reserved", b.Message);
                // a day after the first create the first slot is free again
                rig.Clock.Advance(2L * 60 * 60 * 1000);
                Assert.IsTrue(b.CreateCharacter("Dara", "{}"));
                Assert.AreEqual("Character created.", b.Message);
            }
        }

        [Test]
        public void CharacterDeletes_AreLimitedPerAccountPerDay()
        {
            using (var rig = new GatewayRig(tweak: c => c.Abuse = new AccountAbuseOptions { CharacterDeletesPerDay = 2 }))
            {
                rig.Settings.MaxCharactersPerAccount = 50;
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                string x = MakeCharacter(rig, a, "Aria");
                string y = MakeCharacter(rig, a, "Bran");
                string z = MakeCharacter(rig, a, "Cora");
                rig.Clock.Advance(1100);
                Assert.IsTrue(a.DeleteCharacter(x));
                Assert.AreEqual("Character deleted.", a.Message);
                rig.Clock.Advance(1100);
                Assert.IsTrue(a.DeleteCharacter(y));
                Assert.AreEqual("Character deleted.", a.Message);
                rig.Clock.Advance(1100);
                Assert.IsTrue(a.DeleteCharacter(z));
                StringAssert.Contains("deleted too many characters today", a.Message);
                Assert.AreEqual(1, a.Characters.Length, "the third was kept");
                rig.Clock.Advance(25L * 60 * 60 * 1000);
                Assert.IsTrue(a.DeleteCharacter(z));
                Assert.AreEqual("Character deleted.", a.Message);
            }
        }

        // ================================================================== a password change ends the other sessions (B3)
        [Test]
        public void ChangingThePassword_EndsTheAccountsOtherSessions_ButNotTheOneThatChangedIt()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                AccountClient b = Join(rig, 2, "10.0.0.2");
                rig.Clock.Advance(2100);
                Assert.IsTrue(a.ChangePassword(Password, "another-long-pass"));
                Assert.AreEqual("Password changed.", a.Message);
                Assert.AreEqual(ClientPhase.LoggedIn, a.Phase, "the session that changed it stays");
                Assert.AreEqual(ClientPhase.Closed, b.Phase, "the other one had the old password");
                Assert.AreEqual(AccountSessions.PasswordChangedText, b.FailureReason);
                Assert.IsTrue(rig.Kicked(2));
                Assert.IsFalse(rig.Kicked(1));
                Assert.AreEqual(1, rig.Ctx.Sessions.SessionCount(rig.Db.FindAccountByName("alice").Id));
                // the old password no longer opens the door; the new one does
                AccountClient c = rig.Connect(3, "10.0.0.3");
                Assert.IsTrue(c.Login("alice", Password));
                Assert.AreEqual(ClientPhase.Secure, c.Phase);
                rig.Clock.Advance(800);
                Assert.IsTrue(c.Login("alice", "another-long-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
            }
        }

        [Test]
        public void ALoginThatWasBeingCheckedWhenThePasswordChanged_CannotFinishAfterIt()
        {
            // The race, made deterministic: the second login reads the account (with the OLD hash), then stalls; the password is changed; then the stalled login goes on and verifies the old password.
            var stall = new ManualResetEventSlim(false);
            var reading = new ManualResetEventSlim(false);
            StallingDatabase stalling = null;
            var work = new AccountWorkQueue(false, 2, 4);
            using (var rig = new GatewayRig(inline: false, tweak: c =>
            {
                stalling = new StallingDatabase(c.Db) { Reading = reading, Release = stall };
                c.Db = stalling;
                c.Work = work;
                c.Accounts = new AccountService(stalling, null, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, RegistrationsPerNetworkPerHour = 0, HashAttemptsBurst = 0 });
            }))
            {
                Assert.IsTrue(rig.Ctx.Accounts.CreateByOperator("alice", Password).Ok);
                AccountClient a = ConnectPumped(rig, 1, "10.0.0.1");
                Assert.IsTrue(a.Login("alice", Password));
                Pump(rig, () => a.Phase == ClientPhase.LoggedIn);
                AccountClient b = ConnectPumped(rig, 2, "10.0.0.2");
                stalling.StallFor = "alice";
                Assert.IsTrue(b.Login("alice", Password)); // runs on a worker and stops after it read the record
                Assert.IsTrue(reading.Wait(5000), "the login has read the account and is stalled");
                rig.Clock.Advance(2100);
                Assert.IsTrue(a.ChangePassword(Password, "another-long-pass"));
                Pump(rig, () => a.Message == "Password changed.");
                stalling.StallFor = null;
                stall.Set(); // the stalled login goes on: its record still holds the OLD hash, so the old password is "right"
                Pump(rig, () => b.Message != "" && !b.Busy);
                Assert.AreEqual(ClientPhase.Secure, b.Phase, "a login that began before the change must not finish after it: " + b.Message);
                StringAssert.Contains("password was changed", b.Message);
                Assert.IsFalse(rig.Ctx.Sessions.IsRegistered(2));
                Assert.AreEqual(1, rig.Ctx.Sessions.SessionCount(rig.Db.FindAccountByName("alice").Id));
            }
            work.Dispose();
        }

        private sealed class StallingDatabase : DelegatingDatabase
        {
            public ManualResetEventSlim Reading;
            public new ManualResetEventSlim Release; // 'new': the gate the stalled read waits on, not the database's Release
            public volatile string StallFor;

            public StallingDatabase(ICharacterDatabase inner) : base(inner)
            {
            }

            public override AccountRecord FindAccountByName(string name)
            {
                AccountRecord r = Inner.FindAccountByName(name);
                if (StallFor != null && string.Equals(name, StallFor, StringComparison.OrdinalIgnoreCase))
                {
                    Reading.Set();
                    Release.Wait(10_000);
                }
                return r;
            }
        }

        private static AccountClient ConnectPumped(GatewayRig rig, long key, string ip)
        {
            var client = new AccountClient("rig", rig.Pinned(), new DeterministicRandom("rig-client-" + key), "", () => rig.Clock.NowMs);
            client.Send = f => rig.Gateway.OnClientFrame(key, f);
            rig.Clients[key] = client;
            rig.Gateway.OpenClient(key, ip, false);
            client.Start();
            Pump(rig, () => client.Phase == ClientPhase.Secure);
            return client;
        }

        private static void Pump(GatewayRig rig, Func<bool> done)
        {
            Assert.IsTrue(SpinWait.SpinUntil(() =>
            {
                rig.Gateway.Pump();
                return done();
            }, 10_000), "the pumped work finished");
        }

        // ================================================================== idle deadlines come from the guard's per-state deadlines (B3)
        [Test]
        public void TheHandlersStates_DriveTheGuardsDeadlines_LoggedInIdle_Entering_AndNoneInWorld()
        {
            using (var rig = new GatewayRig(o => { o.LoggedInIdleMs = 300_000; o.EnteringDeadlineMs = 45_000; }))
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                string id = MakeCharacter(rig, a, "Aria");
                rig.Clock.Advance(299_000);
                rig.Gateway.Pump();
                Assert.IsFalse(rig.Kicked(1), "299 s after the last frame");
                a.Ping(1);
                rig.Clock.Advance(299_000);
                rig.Gateway.Pump();
                Assert.IsFalse(rig.Kicked(1), "a ping is activity");
                rig.Clock.Advance(2_000);
                rig.Gateway.Pump();
                Assert.IsTrue(rig.Kicked(1), "300 s of silence at the character list");
                Assert.AreEqual("timeout", rig.KickReason(1));
                Assert.AreEqual("Disconnected: no activity.", a.FailureReason, "a fixed sentence");

                // Entering: the game server never answers
                AccountClient b = Join(rig, 2, "10.0.0.2", "bob", register: true);
                string bid = MakeCharacter(rig, b, "Bran");
                rig.Clock.Advance(1100);
                Assert.IsTrue(b.EnterWorld(bid));
                rig.Clock.Advance(44_000);
                rig.Gateway.Pump();
                Assert.IsFalse(rig.Kicked(2));
                rig.Clock.Advance(2_000);
                rig.Gateway.Pump();
                Assert.IsTrue(rig.Kicked(2), "a character that stays 'entering' for 45 s");

                // InWorld: no deadline (the game server's own heartbeat decides)
                AccountClient c = Join(rig, 3, "10.0.0.3", "carol", register: true);
                string cid = MakeCharacter(rig, c, "Cora");
                EnterAndSettle(rig, 3, c, cid);
                rig.Clock.Advance(3_600_000);
                rig.Gateway.Pump();
                Assert.IsFalse(rig.Kicked(3));
            }
        }

        // ================================================================== B4: calibration of strikes
        /// <summary>A connection driven frame by frame (so that a request the server ignores does not leave a client waiting for an answer): handshake and registration done, at the character list.</summary>
        private static GatewayRig.Raw LoggedInRaw(GatewayRig rig, long key, string ip, string account)
        {
            GatewayRig.Raw raw = rig.Open(key, ip);
            raw.Handshake();
            raw.SendSecure(AccountCodec.Register(account, Password));
            Assert.IsNotEmpty(raw.ReceiveSecure(), "the registration was answered");
            return raw;
        }

        [Test]
        public void ADoubleClick_IsNotAViolation_ManyOfThemOverAWholeSessionNeverEndIt()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = LoggedInRaw(rig, 1, "10.0.0.1", "alice");
                for (int i = 0; i < 400; i++)
                {
                    rig.Clock.Advance(5_000);
                    raw.SendSecure(AccountCodec.ListCharacters());   // a click
                    Assert.AreEqual(1, raw.ReceiveSecure().Count, "answered");
                    rig.Clock.Advance(60);
                    raw.SendSecure(AccountCodec.ListCharacters());   // the second of a double-click, 60 ms later: too early, ignored
                    List<byte[]> early = raw.ReceiveSecure();
                    Assert.AreEqual(1, early.Count, "not carried out, but told to wait a moment: a client that sent it is waiting for an answer");
                    Assert.AreEqual(AccountOps.Notice, early[0][0]);
                }
                Assert.IsFalse(rig.Kicked(1), "four hundred double-clicks in half an hour: each is a quarter of a point and is forgiven within seconds");
                Assert.AreEqual(400, rig.Metrics.Value("sm_account_violations_total{reason=\"too_fast\"}"), "they were counted, lightly");
            }
        }

        [Test]
        public void AnEarlyRequest_IsAnsweredOnlyWhileItLooksLikeAPerson_AScriptGetsSilence_AndAPingIsNeverAnswered()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = LoggedInRaw(rig, 1, "10.0.0.1", "alice");
                rig.Clock.Advance(5_000);
                raw.SendSecure(AccountCodec.ListCharacters());
                Assert.AreEqual(1, raw.ReceiveSecure().Count, "answered");
                // seven early requests within a few milliseconds (below the sustained pace of eight, which ends the session: see the tests above): the first ones are told to wait a moment, the rest of the burst gets no answer at all
                int answered = 0, afterTheFirstThree = 0;
                for (int i = 0; i < 7; i++)
                {
                    rig.Clock.Advance(1);
                    raw.SendSecure(AccountCodec.ListCharacters());
                    int n = raw.ReceiveSecure().Count;
                    answered += n;
                    if (i >= 3)
                        afterTheFirstThree += n;
                }
                Assert.GreaterOrEqual(answered, 1, "a person who clicked twice is told to wait");
                Assert.LessOrEqual(answered, 3, "but only the first early requests of a burst are: an early request must not be a cheap way to make the server write");
                Assert.AreEqual(0, afterTheFirstThree, "the rest of a burst gets silence");
                Assert.IsFalse(rig.Kicked(1), "seven early requests are 1.75 points: nobody is thrown out for them");
                // a ping is never answered when it is early (nobody waits for that answer)
                rig.Clock.Advance(30_000);
                raw.SendSecure(AccountCodec.Ping(1));
                Assert.AreEqual(1, raw.ReceiveSecure().Count, "a ping is answered with a pong");
                raw.SendSecure(AccountCodec.Ping(2));
                Assert.AreEqual(0, raw.ReceiveSecure().Count, "an early ping gets nothing");
            }
        }

        [Test]
        public void TooFast_IsAQuarterOfAPoint_NotAHalf()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = LoggedInRaw(rig, 1, "10.0.0.1", "alice");
                rig.Clock.Advance(5_000);
                raw.SendSecure(AccountCodec.ListCharacters());
                raw.ReceiveSecure();
                // seven early requests within a few milliseconds: they would have been 3.5 points before (and the session's budget is six); now they are 1.75
                for (int i = 0; i < 7; i++)
                {
                    rig.Clock.Advance(1);
                    raw.SendSecure(AccountCodec.ListCharacters());
                }
                Assert.IsFalse(rig.Kicked(1));
                Assert.AreEqual(7, rig.Metrics.Value("sm_account_violations_total{reason=\"too_fast\"}"));
                // the points fade: half a minute later the same seven are again nothing
                rig.Clock.Advance(30_000);
                raw.SendSecure(AccountCodec.ListCharacters());
                raw.ReceiveSecure();
                for (int i = 0; i < 7; i++)
                {
                    rig.Clock.Advance(1);
                    raw.SendSecure(AccountCodec.ListCharacters());
                }
                Assert.IsFalse(rig.Kicked(1), "forgiven in between");
            }
        }

        [Test]
        public void OnlyASustainedPace_BecomesAViolation_AScriptHoldingTheKeyDownIsEnded()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = LoggedInRaw(rig, 1, "10.0.0.1", "alice");
                rig.Clock.Advance(5_000);
                int sent = 0;
                while (!rig.Kicked(1) && sent < 500)
                {
                    raw.SendSecure(AccountCodec.ListCharacters());
                    rig.Clock.Advance(20); // fifty a second, for as long as it lasts
                    sent++;
                }
                Assert.IsTrue(rig.Kicked(1), "a pace that does not slow down is a script");
                Assert.Greater(sent, 8, "the first early requests were forgiven");
                Assert.Less(sent, 20, "and it was over within a fraction of a second (at a quarter of a point each it would take 24+): " + sent);
                Assert.AreEqual("Too many invalid requests.", rig.Events.First(e => e.Kind == GatewayEventKind.Closed && e.ConnKey == 1).Reason);
            }
        }

        [Test]
        public void ADoubleClickEverySecondIsAMasher_EventuallyEnded_ButOneEveryFiveSecondsNever()
        {
            // characterisation of the calibration: the points of an early request (a quarter) fade at 0.05 a second, so five seconds between double-clicks is the break-even
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = LoggedInRaw(rig, 1, "10.0.0.1", "alice");
                int pairs = 0;
                while (!rig.Kicked(1) && pairs < 1000)
                {
                    rig.Clock.Advance(1_000);
                    raw.SendSecure(AccountCodec.ListCharacters());
                    raw.ReceiveSecure();
                    rig.Clock.Advance(60);
                    raw.SendSecure(AccountCodec.ListCharacters());
                    pairs++;
                }
                Assert.IsTrue(rig.Kicked(1), "a double-click every second, hundreds of times");
                Assert.Greater(pairs, 20, "but not within the first few: " + pairs);
            }
        }

        [Test]
        public void AVersionMismatch_IsNeverAStrike_TheClientIsTold()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = rig.Open(1, "10.0.0.1");
                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("outdated"));
                byte[] hello = init.CreateHello();
                hello[1] = (byte)(SecureChannelProtocol.VersionByte + 1);
                for (int i = 0; i < 6; i++)
                {
                    rig.Clock.Advance(1_000);
                    raw.Send(hello);
                    List<byte[]> answers = raw.Drain();
                    Assert.AreEqual(1, answers.Count);
                    Assert.AreEqual(1, answers[0].Length);
                    Assert.AreEqual(SecureChannelProtocol.TypeOutdated, answers[0][0], "told to update");
                }
                Assert.IsFalse(rig.Kicked(1));
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_violations_total{reason=\"bad_hello\"}"));
                Assert.AreEqual(0, rig.Metrics.Names().Count(n => n.StartsWith("sm_account_violations_total")), "no violation of any kind was counted");
            }
        }

        [Test]
        public void AContentMismatch_AProfileTheServerDoesNotKnow_IsNeverAStrike()
        {
            using (var rig = new GatewayRig(tweak: c => c.Profiles = new RejectingProfiles()))
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                for (int i = 0; i < 30; i++)
                {
                    rig.Clock.Advance(1100);
                    Assert.IsTrue(a.CreateCharacter("Aria", "{\"race\":\"a-race-from-the-next-patch\"}"));
                    Assert.AreEqual("That race is not known here: update the game.", a.Message);
                }
                Assert.IsFalse(rig.Kicked(1));
                Assert.AreEqual(0, rig.Metrics.Names().Count(n => n.StartsWith("sm_account_violations_total")));
            }
        }

        private sealed class RejectingProfiles : IProfileValidator
        {
            public bool TryValidate(string name, string profileCode, out string normalizedProfile, out string card, out string error)
            {
                normalizedProfile = null;
                card = null;
                error = "That race is not known here: update the game.";
                return false;
            }
        }

        [Test]
        public void ARequestRefusedBecauseTheServerIsBusy_IsAnsweredWithANotice_AndNeverEndsTheSession()
        {
            var work = new AccountWorkQueue(false, 1, 1);
            var release = new ManualResetEventSlim(false);
            var started = new ManualResetEventSlim(false);
            using (var rig = new GatewayRig(inline: false, tweak: c => c.Work = work))
            {
                AccountClient a = ConnectPumped(rig, 1, "10.0.0.1");
                Assert.IsTrue(a.Register("alice", Password));
                Pump(rig, () => a.Phase == ClientPhase.LoggedIn);
                // now every worker and every place in the queue is taken by somebody else's slow work
                work.Run(() => { started.Set(); release.Wait(20_000); return 1; }, r => { });
                Assert.IsTrue(started.Wait(5000));
                work.Run(() => 1, r => { });
                int busyAnswers = 0;
                for (int i = 0; i < 40; i++)
                {
                    rig.Clock.Advance(1100);
                    if (a.RefreshCharacters())
                        busyAnswers++;
                    Assert.IsFalse(a.Busy, "the notice 'busy' freed the client to try again");
                }
                Assert.AreEqual(40, busyAnswers);
                Assert.IsFalse(rig.Kicked(1), "forty 'server busy' answers and not one strike");
                Assert.AreEqual(ClientPhase.LoggedIn, a.Phase);
                StringAssert.Contains("busy", a.Message);
                Assert.AreEqual(40, rig.Metrics.Value("sm_account_busy_total{op=\"list\"}"));
                Assert.AreEqual(0, rig.Metrics.Names().Count(n => n.StartsWith("sm_account_violations_total")));
                release.Set();
            }
            work.Dispose();
        }

        // ================================================================== B5: log hygiene
        [Test]
        public void TheLogSanitizer_EscapesControlCharacters_BoundsTheLength_AndKeysTheHash()
        {
            string raw = "bob\u001b[2Jevil\nSecurity|forged\r\ttab" + (char)0x202E + "rtl" + (char)0x0000 + "nul";
            string clean = LogSanitizer.Field(raw);
            foreach (char c in clean)
                Assert.IsFalse(c < 0x20 || c == 0x7f || c == 0x202E, "a raw control character survived: U+" + ((int)c).ToString("X4"));
            StringAssert.Contains("\\x1b", clean);
            StringAssert.Contains("\\n", clean);
            Assert.LessOrEqual(LogSanitizer.Field(new string('a', 100_000)).Length, LogSanitizer.MaxChars + 3);
            Assert.AreEqual("", LogSanitizer.Field(null));
            string[] fields = LogSanitizer.Fields(new[] { "account", "x\ny", "reason", new string('z', 500) });
            Assert.AreEqual("account", fields[0]);
            StringAssert.DoesNotContain("\n", fields[1]);
            Assert.LessOrEqual(fields[3].Length, LogSanitizer.MaxChars + 3);
            Assert.AreEqual(8, LogSanitizer.Keyed("some password").Length);
            Assert.AreEqual(LogSanitizer.Keyed("same"), LogSanitizer.Keyed("same"));
            Assert.AreNotEqual(LogSanitizer.Keyed("same"), LogSanitizer.Keyed("other"));
            Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch(LogSanitizer.Keyed("x"), "^[0-9a-f]{8}$"));
        }

        [Test]
        public void AnAccountNameIsLoggedOnlyIfItIsAValidOne_ElseItsKeyedHash_AndNoPasswordIsEverLogged()
        {
            using (var rig = new GatewayRig())
            {
                string typedPassword = "my-real-password-typed-in-the-name-field";
                var secrets = new List<string> { typedPassword, "another-long-pass", Password };
                rig.Accounts.CreateByOperator("alice", "a-long-enough-real-password"); // (verification finding V11: a failed login logs the name only when the account exists)
                AccountClient a = rig.Connect(1, "10.80.0.1");
                Assert.IsTrue(a.Login(typedPassword + "\u001b[31m\nfake line", "x"));
                rig.Clock.Advance(800);
                Assert.IsTrue(a.Login("alice", "wrong-password-xyz"));
                rig.Clock.Advance(800);
                Assert.IsTrue(a.Login(new string('q', 64), "wrong-password-xyz"));
                rig.Clock.Advance(1500);
                Assert.IsTrue(a.Register("bob", Password));
                Assert.AreEqual(ClientPhase.LoggedIn, a.Phase, a.Message);
                rig.Clock.Advance(2100);
                Assert.IsTrue(a.ChangePassword(Password, "another-long-pass"));
                rig.Clock.Advance(2100);
                Assert.IsTrue(a.ChangePassword("not-my-password", "yet-another-pass"));
                List<string> lines = rig.Sink.Snapshot();
                Assert.IsNotEmpty(lines);
                foreach (string line in lines)
                {
                    foreach (string secret in secrets)
                        StringAssert.DoesNotContain(secret, line, "a password reached the log: " + line);
                    foreach (char c in line)
                        Assert.IsFalse(c < 0x20 || c == 0x7f, "a control character reached the log (" + (int)c + "): " + line);
                    StringAssert.DoesNotContain("fake line", line.Replace("invalid-name", ""), "the text of an invalid name was echoed: " + line);
                }
                Assert.IsTrue(lines.Any(l => l.Contains("account=alice")), "the name of an account that EXISTS is logged as it is");
                Assert.IsTrue(lines.Any(l => System.Text.RegularExpressions.Regex.IsMatch(l, "account=invalid-name:[0-9a-f]{8}(,|$)")), "an invalid one is logged as invalid-name and eight hex digits");
                Assert.IsTrue(lines.Any(l => l.Contains("account=bob")));
                // a registration's password and its hash are never logged either
                string hash = rig.Db.FindAccountByName("bob").PasswordHash;
                foreach (string line in lines)
                    StringAssert.DoesNotContain(hash, line);
            }
        }

        [Test]
        public void ValidateAccountName_AndTheAccountRule_AgreeOnEverything()
        {
            var rng = new Random(11);
            string alphabet = "abcXYZ019_-. @!\u00e9\u0456";
            for (int i = 0; i < 5000; i++)
            {
                var chars = new char[rng.Next(0, 40)];
                for (int k = 0; k < chars.Length; k++)
                    chars[k] = alphabet[rng.Next(alphabet.Length)];
                string s = new string(chars);
                Assert.AreEqual(NameRules.IsValidAccountName(s, out _), Validate.AccountName(s), "'" + s + "'");
            }
            Assert.IsFalse(Validate.AccountName(null));
            Assert.IsFalse(Validate.AccountName(""));
            Assert.IsTrue(Validate.AccountName("abc"));
            Assert.IsFalse(Validate.AccountName("ab"));
            Assert.IsFalse(Validate.AccountName(new string('a', 33)));
        }

        [Test]
        public void EveryLogFieldTheAccountsModuleWrites_IsBounded_WhateverAClientSends()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = rig.Open(1, "10.80.0.9");
                raw.Handshake();
                string huge = new string('x', 60) + "\u001b[2J\n[Security] forged" + new string('y', 60);
                raw.SendSecure(AccountCodec.Login(huge.Substring(0, 64), "pw"));
                rig.Clock.Advance(800);
                // a relay's hostile "reason"
                rig.Gateway.Violation(1, "evil\nSecurity forged\u001b[31m" + new string('r', 1000), 100.0);
                foreach (string line in rig.Sink.Snapshot())
                {
                    foreach (char c in line)
                        Assert.IsFalse(c < 0x20 || c == 0x7f, "a control character reached the log: " + line);
                    foreach (string part in line.Split('|').Last().Split(','))
                        Assert.LessOrEqual(part.Length, 48 + 1 + LogSanitizer.MaxChars + 3, "a field longer than the accounts module's bound: " + part);
                }
            }
        }

        [Test]
        public void ABanIsShownAsAShortFixedSentenceWithAReference_AndTheEvidenceStaysInTheLog()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                AccountRecord acc = rig.Db.FindAccountByName("alice");
                a.Logout();
                rig.Db.UpdateAccount(acc.Id, null, null, true, "griefing the market with \"fake\" offers\nand more" + new string('z', 400));
                AccountClient b = rig.Connect(2, "10.0.0.2");
                Assert.IsTrue(b.Login("alice", Password));
                Assert.AreEqual(ClientPhase.Secure, b.Phase);
                string reference = AccountService.BanReference(acc.Id);
                Assert.AreEqual("This account is banned (ref " + reference + ").", b.Message);
                StringAssert.DoesNotContain("griefing", b.Message);
                Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch(b.Message, @"^This account is banned \(ref [0-9A-F]{4}\)\.$"));
                Assert.AreEqual(reference, AccountService.BanReference(acc.Id), "stable: the operator can find the evidence by it");
                Assert.IsTrue(rig.Sink.Snapshot().Any(l => l.Contains("ref=" + reference) && l.Contains("griefing")), "the evidence (and the reference) are in the server's log");
                foreach (string line in rig.Sink.Snapshot())
                    foreach (char c in line)
                        Assert.IsFalse(c < 0x20, "a newline from the reason reached the log: " + line);
                string refusal = rig.Sink.Snapshot().First(l => l.Contains("detail=banned"));
                string detail = System.Text.RegularExpressions.Regex.Match(refusal, "detail=([^,]*)").Groups[1].Value;
                Assert.LessOrEqual(detail.Length, LogSanitizer.MaxChars + 3, "the evidence is bounded to what the accounts module writes: " + detail.Length);
                // the dev login says the same
                Assert.IsTrue(AccountService.BanReference("a").Length == 4);
            }
        }

        private sealed class UnreachableDatabase : DelegatingDatabase
        {
            public volatile bool Down;
            public const string Secret = "connection to db-7.internal:5432 refused (user=smgame)";

            public UnreachableDatabase(ICharacterDatabase inner) : base(inner)
            {
            }

            private void Check()
            {
                if (Down)
                    throw new DbUnavailableException(Secret, null, true);
            }

            public override AccountRecord FindAccountByName(string name)
            {
                Check();
                return base.FindAccountByName(name);
            }

            public override AccountRecord GetAccount(string accountId)
            {
                Check();
                return base.GetAccount(accountId);
            }
        }

        [Test]
        public void ADatabaseThatCannotBeReached_IsReportedToTheClientAsAFixedSentence_TheDetailGoesToTheLog()
        {
            UnreachableDatabase down = null;
            using (var rig = new GatewayRig(tweak: c =>
            {
                down = new UnreachableDatabase(c.Db);
                c.Accounts = new AccountService(down, null, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, RegistrationsPerNetworkPerHour = 0, HashAttemptsBurst = 0 });
            }))
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                a.Logout();
                down.Down = true;
                AccountClient b = rig.Connect(2, "10.0.0.2");
                Assert.IsTrue(b.Login("alice", Password));
                Assert.AreEqual("The account database is not available: try again in a moment.", b.Message);
                rig.Clock.Advance(2000);
                Assert.IsTrue(b.Register("carol", Password));
                Assert.AreEqual("The account database is not available: try again in a moment.", b.Message);
                foreach (byte[] frame in rig.ToClient)
                    Assert.IsFalse(Encoding.UTF8.GetString(frame).Contains("db-7"), "the frames are encrypted anyway; this checks nothing readable");
                Assert.IsTrue(rig.Sink.Snapshot().Any(l => l.Contains("db-7.internal")), "the detail is in the server's log");
                // and on the account service itself
                AccountResult r = rig.Ctx.Accounts.Login("alice", Password, "10.0.0.9");
                Assert.AreEqual("unavailable", r.Reason);
                StringAssert.DoesNotContain("db-7", r.Message);
                StringAssert.Contains("db-7.internal", r.Evidence);
                AccountResult reg = rig.Ctx.Accounts.Register("dave", Password, "10.0.0.8");
                StringAssert.DoesNotContain("db-7", reg.Message);
                Assert.AreEqual("unavailable", reg.Reason);
            }
        }

        [Test]
        public void WhatTheGatewayTellsAKickedClient_IsAlwaysAShortFixedSentence_NeverTextARelayOrAClientChose()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                rig.Gateway.Violation(1, "RPC SpawnNuke before login <b>x</b>\n\u001b[31m", 100.0);
                Assert.AreEqual(ClientPhase.Closed, a.Phase);
                Assert.AreEqual("Disconnected: too many invalid requests.", a.FailureReason);
                GatewayEvent ev = rig.Events.First(e => e.Kind == GatewayEventKind.Kick && e.ConnKey == 1);
                StringAssert.StartsWith("RPC SpawnNuke", ev.Reason, "the relay gets the evidence");
                foreach (char c in ev.Reason)
                    Assert.IsFalse(c < 0x20, "and it is sanitised");
            }
        }

        // ================================================================== B6: takeover and stale sessions
        [Test]
        public void WhenAConnectionCloses_ItsEntryIsRemovedExactlyOnce_AndADoubleCloseIsHarmless()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                string accountId = rig.Db.FindAccountByName("alice").Id;
                Assert.AreEqual(1, rig.Ctx.Sessions.TotalSessions);
                rig.Gateway.CloseClient(1);
                rig.Gateway.CloseClient(1);
                rig.Gateway.CloseClient(1);
                Assert.AreEqual(0, rig.Ctx.Sessions.TotalSessions);
                Assert.AreEqual(0, rig.Ctx.Sessions.SessionCount(accountId));
                Assert.AreEqual(1, rig.Events.Count(e => e.Kind == GatewayEventKind.Closed && e.ConnKey == 1), "one Closed event, however many closes");
                Assert.AreEqual(0.0, rig.Metrics.Value("sm_account_sessions"));
                // a frame for the closed connection is ignored
                Assert.DoesNotThrow(() => rig.Gateway.OnClientFrame(1, new byte[] { 1, 2, 3 }));
                // the registry's own contract
                Assert.IsFalse(rig.Ctx.Sessions.Remove(1), "already removed");
                Assert.IsFalse(rig.Ctx.Sessions.Remove(12345), "never registered");
            }
        }

        [Test]
        public void ALoginWhileThePreviousSessionIsClosing_InEitherOrder_LeavesExactlyTheLiveSessions()
        {
            using (var rig = new GatewayRig())
            {
                // the relay reacts to the Kick event by dropping the connection: CloseClient arrives INSIDE the gateway's own kick
                rig.Gateway.Event += e =>
                {
                    if (e.Kind == GatewayEventKind.Kick && e.ConnKey != 0)
                        rig.Gateway.CloseClient(e.ConnKey);
                };
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                AccountClient b = Join(rig, 2, "10.0.0.2");
                string accountId = rig.Db.FindAccountByName("alice").Id;
                AccountClient c = Join(rig, 3, "10.0.0.3");
                Assert.AreEqual(new long[] { 2, 3 }, rig.Ctx.Sessions.SessionsOf(accountId));
                Assert.AreEqual(2, rig.Gateway.ClientCount);
                // the client leaves at the very moment its replacement logs in: close first, then the newcomer
                rig.Gateway.CloseClient(2);
                AccountClient d = Join(rig, 4, "10.0.0.4");
                Assert.AreEqual(new long[] { 3, 4 }, rig.Ctx.Sessions.SessionsOf(accountId));
                // newcomer first, then the close of the session that was about to be replaced anyway
                AccountClient e2 = Join(rig, 5, "10.0.0.5");
                rig.Gateway.CloseClient(3);
                rig.Gateway.CloseClient(3);
                Assert.AreEqual(new long[] { 4, 5 }, rig.Ctx.Sessions.SessionsOf(accountId));
                Assert.AreEqual(2, rig.Ctx.Sessions.TotalSessions);
                Assert.AreEqual(2, rig.Gateway.ClientCount);
                foreach (long k in new long[] { 1, 2, 3 })
                    Assert.AreEqual(1, rig.Events.Count(x => x.Kind == GatewayEventKind.Closed && x.ConnKey == k), "closed once: " + k);
            }
        }

        [Test]
        public void ASessionEndedWhileItWasEntering_IsGone_AndTheGameServersLateAnswerChangesNothing()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient a = Join(rig, 1, "10.0.0.1", register: true);
                string id = MakeCharacter(rig, a, "Aria");
                rig.Clock.Advance(1100);
                Assert.IsTrue(a.EnterWorld(id));
                Assert.AreEqual(ClientPhase.Entering, a.Phase);
                int enters = rig.Events.Count(e => e.Kind == GatewayEventKind.EnterWorld);
                Assert.AreEqual(1, enters);
                Join(rig, 2, "10.0.0.2");
                Join(rig, 3, "10.0.0.3"); // ends the oldest: the one that is entering
                Assert.AreEqual(ClientPhase.Closed, a.Phase);
                GatewayEvent closed = rig.Events.Last(e => e.Kind == GatewayEventKind.Closed && e.ConnKey == 1);
                Assert.AreEqual(id, closed.CharacterId, "the relay learns which character was being opened, so it can cancel");
                Assert.DoesNotThrow(() => rig.Gateway.ReportEnter(1, true, ""));
                Assert.AreEqual(ClientPhase.Closed, a.Phase, "it does not come back to life");
                Assert.IsFalse(rig.Ctx.Sessions.IsRegistered(1));
                Assert.AreEqual(2, rig.Ctx.Sessions.SessionCount(rig.Db.FindAccountByName("alice").Id));
            }
        }

        [Test]
        public void ASessionThatClosesBeforeItsLoginFinishes_IsNeverRegistered()
        {
            var work = new AccountWorkQueue(false, 2, 4);
            using (var rig = new GatewayRig(inline: false, tweak: c => c.Work = work))
            {
                Assert.IsTrue(rig.Ctx.Accounts.CreateByOperator("alice", Password).Ok);
                AccountClient a = ConnectPumped(rig, 1, "10.0.0.1");
                Assert.IsTrue(a.Login("alice", Password));
                rig.Gateway.CloseClient(1); // the connection drops while the hash is being checked
                Pump(rig, () => work.Pending == 0);
                Assert.AreEqual(0, rig.Ctx.Sessions.TotalSessions, "a result that arrives for a closed connection is dropped");
                Assert.IsFalse(rig.Ctx.Sessions.IsRegistered(1));
                Assert.AreEqual(0, rig.Gateway.ClientCount);
            }
            work.Dispose();
        }

        // ================================================================== the registry on its own
        [Test]
        public void TheRegistry_NeverCallsTheKickerInsideItsLock_AndRegisteringTwiceIsANoOp()
        {
            long now = 10_000;
            var reg = new AccountSessions(new AccountAbuseOptions { MaxSessionsPerAccount = 1 }, () => now);
            bool otherThreadGotTheLock = false;
            reg.Kicker = (conn, evidence, text) =>
            {
                // if the kicker ran inside the registry's lock another thread could not use the registry now
                otherThreadGotTheLock = Task.Run(() => reg.TotalSessions).Wait(3000);
            };
            Assert.AreEqual(0, reg.Register("a", 1));
            Assert.AreEqual(0, reg.Register("a", 1), "the same connection twice");
            Assert.AreEqual(1, reg.TotalSessions);
            Assert.AreEqual(1, reg.Register("a", 2), "a second connection of the same account ends the first");
            Assert.IsTrue(otherThreadGotTheLock, "the kicker ran outside the lock");
            Assert.AreEqual(new long[] { 2 }, reg.SessionsOf("a"));
            Assert.IsTrue(reg.Remove(2));
            Assert.IsFalse(reg.Remove(2));
            Assert.AreEqual(0, reg.Register("", 3), "no account: nothing to register");
            Assert.AreEqual(0, reg.Register(null, 3));
        }

        [Test]
        public void TheRegistryIsBounded_ButNeverForgetsAnAccountThatHasASession()
        {
            long now = 10_000;
            var reg = new AccountSessions(new AccountAbuseOptions { MaxTrackedAccounts = 16, MaxSessionsPerAccount = 2 }, () => now);
            reg.Register("has-a-session", 1);
            for (int i = 0; i < 2000; i++)
            {
                now += 10;
                reg.TryCreateCharacter("flood" + i, out _);
            }
            Assert.LessOrEqual(reg.TrackedAccounts, 17, "memory stays bounded however many accounts a flood invents");
            Assert.AreEqual(1, reg.SessionCount("has-a-session"), "an account with a live session is never forgotten");
            Assert.IsTrue(reg.IsRegistered(1));
        }

        [Test]
        public void TheBudgets_AreSlidingWindows_AndALimitOfZeroMeansOff()
        {
            long now = 1_000_000;
            var opts = new AccountAbuseOptions { CharacterCreatesPerDay = 2, EnterLeaveEvents = 0, MaxSessionsPerAccount = 0 };
            var reg = new AccountSessions(opts, () => now);
            Assert.IsTrue(reg.TryCreateCharacter("a", out _));
            now += 3_600_000;
            Assert.IsTrue(reg.TryCreateCharacter("a", out _));
            Assert.IsFalse(reg.TryCreateCharacter("a", out long wait));
            Assert.AreEqual(opts.DayMs - 3_600_000, wait, "it says when the oldest create leaves the window");
            now += opts.DayMs - 3_600_000;
            Assert.IsTrue(reg.TryCreateCharacter("a", out _), "the first create has left the window");
            Assert.IsFalse(reg.TryCreateCharacter("a", out _), "but the second has not");
            for (int i = 0; i < 100; i++)
                Assert.IsTrue(reg.TryEnter("a", out _), "no enter budget: off");
            for (int i = 0; i < 10; i++)
                Assert.AreEqual(0, reg.Register("a", 100 + i), "no session cap: off");
            Assert.AreEqual(10, reg.SessionCount("a"));
            // the live options are read at every call
            opts.CharacterCreatesPerDay = 0;
            Assert.IsTrue(reg.TryCreateCharacter("a", out _));
        }

        [Test]
        public void ThePasswordEpoch_OnlyCountsChangesMadeAfterTheLoginStarted()
        {
            long now = 1;
            var reg = new AccountSessions(new AccountAbuseOptions(), () => now);
            long before = reg.Epoch;
            Assert.IsFalse(reg.ChangedSince("a", before));
            reg.Register("a", 1);
            reg.Register("a", 2);
            Assert.AreEqual(1, reg.PasswordChanged("a", 1));
            Assert.IsTrue(reg.ChangedSince("a", before));
            Assert.IsFalse(reg.ChangedSince("b", before), "another account");
            Assert.IsFalse(reg.ChangedSince("a", reg.Epoch), "a login that started after the change is fine");
            Assert.IsTrue(reg.IsRegistered(1));
            Assert.IsFalse(reg.IsRegistered(2));
        }
    }
}
#endif
