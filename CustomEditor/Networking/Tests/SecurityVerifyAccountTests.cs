#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the account gateway as a remote unauthenticated attacker and as an authenticated bot: budgets, sessions, registration, names, decoders, logs, honest-player false positives.
    /// Tests in category <c>VerifyDefect</c> FAIL today (each demonstrates a defect described in its comment); the others document attacks that hold. Plain C#, injected clocks, no sleeps for rate limits.
    /// </summary>
    public class SecurityVerifyAccountTests
    {
        private const string Defect = "VerifyDefect";
        private const string Password = "correct horse 1";

        // ------------------------------------------------------------------ helpers
        private static string Describe(byte[] plain)
        {
            try
            {
                var r = new FrameReader(plain);
                byte op = r.U8();
                switch (op)
                {
                    case AccountOps.LoginResult: { var m = AccountCodec.ReadLoginResult(r); return "login:" + (m.Ok ? "ok" : "fail") + ":" + m.Message; }
                    case AccountOps.Characters: { var m = AccountCodec.ReadCharacters(r); return "characters:" + m.Entries.Count + ":" + m.Message; }
                    case AccountOps.EnterResult: { var m = AccountCodec.ReadEnterResult(r); return "enter:" + (m.Ok ? "ok" : "fail") + ":" + m.Message; }
                    case AccountOps.Notice: return "notice:" + r.String(AccountLimits.Message);
                    case AccountOps.Kick: return "kick:" + r.String(AccountLimits.Message);
                    case AccountOps.PasswordChanged: { var m = AccountCodec.ReadSimpleResult(r); return "password:" + (m.Ok ? "ok" : "fail") + ":" + m.Message; }
                    case AccountOps.ServerInfo: return "serverinfo";
                    case AccountOps.Pong: return "pong";
                    default: return "op" + op;
                }
            }
            catch (ProtocolException e)
            {
                return "undecodable:" + e.Message;
            }
        }

        private static List<string> Texts(GatewayRig.Raw raw) => raw.ReceiveSecure().Select(Describe).ToList();

        private static GatewayRig.Raw LoginRaw(GatewayRig rig, long key, string ip, string name = "alice", string password = Password)
        {
            GatewayRig.Raw raw = rig.Open(key, ip);
            raw.Handshake();
            raw.SendSecure(AccountCodec.Login(name, password));
            List<string> texts = Texts(raw);
            Assert.IsTrue(texts.Any(t => t.StartsWith("login:ok")), "login failed: " + string.Join(" | ", texts));
            return raw;
        }

        /// <summary>A queue whose one worker is busy and whose one waiting place is taken: every Run says busy until <paramref name="release"/> is set.</summary>
        private static AccountWorkQueue FullQueue(ManualResetEventSlim release)
        {
            var q = new AccountWorkQueue(false, 1, 1);
            q.Run(() => { release.Wait(20_000); return 0; }, _ => { });
            Assert.IsTrue(SpinWait.SpinUntil(() => q.Queued == 0, 5000));
            q.Run(() => 0, _ => { });
            return q;
        }

        // ================================================================== B3: a refusal for BUSY must not be charged to a per-account budget
        // DEFECT. Delete/Create/Enter spend the account's budget BEFORE the work is queued and nothing gives it back when the queue is full. The answer is "the server is busy: try again", the player does try again, and
        // finds that the busy answers used up the whole day's budget (3 deletes, 10 creates) or the minute's (6 enters). A flood of logins from other addresses (it fills the queue) therefore locks honest players out of
        // these operations for a day. A request that was never started must not cost the budget.
        private void BusyRefusalsShouldNotBeCharged(Func<AccountSessions, string, bool> take, int budget, byte[] request, string spent)
        {
            using (var rig = new GatewayRig())
            {
                AccountRecord alice = rig.Accounts.CreateByOperator("alice", Password).Account;
                GatewayRig.Raw raw = LoginRaw(rig, 1, "10.1.1.1");
                var release = new ManualResetEventSlim(false);
                AccountWorkQueue full = FullQueue(release);
                AccountWorkQueue inline = rig.Ctx.Work;
                rig.Ctx.Work = full;
                var busyAnswers = new List<string>();
                for (int i = 0; i < budget + 2; i++)
                {
                    rig.Clock.Advance(1100);
                    raw.SendSecure(request);
                    busyAnswers.AddRange(Texts(raw));
                }
                Assert.IsTrue(busyAnswers.Any(t => t.Contains("busy")), "the flood answered 'busy': " + string.Join(" | ", busyAnswers.Take(3)));
                release.Set();
                SpinWait.SpinUntil(() => full.Pending == 0, 5000);
                rig.Ctx.Work = inline;
                full.Dispose();
                rig.Clock.Advance(1100);
                raw.SendSecure(request);
                string after = string.Join(" | ", Texts(raw));
                Assert.IsFalse(after.Contains(spent), "after only 'busy' answers the account is told its budget is gone: " + after);
            }
        }

        [Test, Category(Defect)]
        public void Verify_BusyAnswers_DoNotUseUpTheDailyDeleteBudget() =>
            BusyRefusalsShouldNotBeCharged((s, a) => s.TryDeleteCharacter(a, out _), 3, AccountCodec.DeleteCharacter("abc"), "deleted too many characters");

        [Test, Category(Defect)]
        public void Verify_BusyAnswers_DoNotUseUpTheDailyCreateBudget() =>
            BusyRefusalsShouldNotBeCharged((s, a) => s.TryCreateCharacter(a, out _), 10, AccountCodec.CreateCharacter("Boris", "a-profile-code"), "made too many characters");

        [Test, Category(Defect)]
        public void Verify_BusyAnswers_DoNotUseUpTheEnterBudget() =>
            BusyRefusalsShouldNotBeCharged((s, a) => s.TryEnter(a, out _), 6, AccountCodec.EnterWorld("abc"), "entering and leaving too quickly");

        [Test]
        public void Verify_ABusyServer_AnswersWithANotice_NeverKicksTheHonestClient_AndTheSessionContinuesWhenWorkIsFreeAgain()
        {
            using (var rig = new GatewayRig())
            {
                rig.Accounts.CreateByOperator("alice", Password);
                GatewayRig.Raw raw = LoginRaw(rig, 1, "10.1.1.1");
                var release = new ManualResetEventSlim(false);
                AccountWorkQueue full = FullQueue(release);
                AccountWorkQueue inline = rig.Ctx.Work;
                rig.Ctx.Work = full;
                for (int i = 0; i < 60; i++)
                {
                    rig.Clock.Advance(1100);
                    raw.SendSecure(AccountCodec.ListCharacters());
                }
                Assert.IsFalse(rig.Kicked(1), "sixty 'busy' answers are not abuse by the client");
                release.Set();
                SpinWait.SpinUntil(() => full.Pending == 0, 5000);
                rig.Ctx.Work = inline;
                full.Dispose();
                rig.Clock.Advance(1100);
                raw.ReceiveSecure();
                raw.SendSecure(AccountCodec.ListCharacters());
                Assert.IsTrue(Texts(raw).Any(t => t.StartsWith("characters:")), "and the session still works");
            }
        }

        // ================================================================== B1: registration probing
        [Test]
        public void Verify_Register_ATakenName_InAnyCase_IsAnsweredWithoutAHash_AndStillChargesTheAddress()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var gate = new HashingGate(2);
                var policy = new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, Gate = gate, RegistrationsPerAddressPerHour = 5, RegistrationsPerMinute = 0, RegistrationsPerNetworkPerHour = 0, HashAttemptsBurst = 0 };
                var svc = new AccountService(db, clock, policy);
                Assert.IsTrue(svc.Register("Alice", "a good password 9", "198.51.100.1").Ok);
                long hashes = gate.Completed;
                foreach (string variant in new[] { "alice", "ALICE", "aLiCe" })
                {
                    AccountResult r = svc.Register(variant, "another good pw 9", "198.51.100.2");
                    Assert.IsFalse(r.Ok);
                    Assert.AreEqual("taken", r.Reason, variant);
                }
                Assert.AreEqual(hashes, gate.Completed, "a taken name is answered from one indexed read: not one hash for any of the three probes");
                // probing is not free: the address's own budget (5 an hour) is spent by every probe
                int refused = 0;
                for (int i = 0; i < 10; i++)
                    if (svc.Register("probe" + i, "a good password 9", "198.51.100.3").Reason == "address")
                        refused++;
                Assert.Greater(refused, 0, "the address budget stops a name-probing loop");
            }
        }

        // DEFECT (design gap, F2 fix 5). The login hash budget has no lane for the owner. ONE hash budget serves every address, so a few dozen addresses (a small botnet, or the free tier of a VPN) that each stay within
        // their own per-address allowance (burst 20, then 0.5 a second) take the whole budget and the real owner, who logs in from the address the server knows, gets "busy" almost every time.
        [Test, Category(Defect)]
        public void Verify_ADistributedLoginFlood_CannotStarveTheOwnerLoggingInFromAKnownAddress()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var gate = new HashingGate(2);
                var policy = new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, Gate = gate, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, RegistrationsPerNetworkPerHour = 0, GlobalHashesPerSecond = 5, GlobalHashBurstSeconds = 2 };
                var svc = new AccountService(db, clock, policy, null, () => clock.NowMs);
                Assert.IsTrue(svc.CreateByOperator("alice", Password).Ok);
                Assert.IsTrue(svc.Login("alice", Password, "203.0.113.5").Ok); // the owner's usual address
                // 100 attacker addresses, each guessing at the per-address allowance (one every two seconds): 50 hashes a second against a budget of 5
                int ownerTries = 0, ownerBusy = 0;
                for (int t = 0; t < 120_000; t += 100)
                {
                    clock.Advance(100);
                    for (int a = 0; a < 5; a++) // 5 attackers every 100 ms = 50 a second
                        svc.Login("victim" + ((t / 100 * 5 + a) % 100), "guess-" + t, "198.51.100." + ((t / 100 * 5 + a) % 100 + 1));
                    if (t % 5000 == 0)
                    {
                        ownerTries++;
                        AccountResult r = svc.Login("alice", Password, "203.0.113.5");
                        if (!r.Ok && r.Reason == "busy")
                            ownerBusy++;
                    }
                }
                Assert.LessOrEqual(ownerBusy, ownerTries / 5, "the owner was told 'busy' " + ownerBusy + " times in " + ownerTries + " attempts while 100 addresses guessed at their allowance");
            }
        }

        // ================================================================== B2: names
        private static bool Accepted(string name) => NameRules.IsValidCharacterName(name, out _);

        // DEFECT (minor). The skeleton is a hand-written table of lookalikes; any letter that is not in it keeps its own identity. Letters that Unicode itself decomposes to a plain ASCII letter (the ordinal indicators,
        // modifier-free compatibility letters) and the other small capitals (U+A731 is the S of every "small caps" font) are not in the table, so a reserved name spelled with them is accepted.
        [Test, Category(Defect)]
        public void Verify_ReservedNames_SpelledWithLatinSmallCapitalsAndLookalikeLetters_AreRefused()
        {
            var accepted = new List<string>();
            // (letter, lookalike) pairs of letters that are all of the Latin script, so the one-script rule does not catch them
            int[][] lookalikes =
            {
                new[] { 's', 0xA731 }, new[] { 'f', 0xA730 }, new[] { 'l', 0x01C0 }, new[] { 'i', 0x0269 }, new[] { 'o', 0x0275 }, new[] { 'a', 0x00AA }, new[] { 'o', 0x00BA },
                new[] { 'e', 0x01DD }, new[] { 'j', 0x0237 }, new[] { 'm', 0x0271 }, new[] { 'g', 0x0261 }, new[] { 'a', 0x0251 }, new[] { 'n', 0x0274 },
            };
            foreach (string word in new[] { "system", "staff", "support", "server", "null", "gamemaster", "admin", "owner", "developer", "moderator", "root", "guard", "undefined" })
            {
                foreach (int[] pair in lookalikes)
                {
                    int at = word.IndexOf((char)pair[0]);
                    if (at < 0)
                        continue;
                    string name = word.Substring(0, at) + (char)pair[1] + word.Substring(at + 1);
                    // an all-lookalike spelling as well (as small caps fonts do it): every letter that has a small capital in the list
                    if (Accepted(name))
                        accepted.Add(word + " as U+" + pair[1].ToString("X4"));
                }
            }
            Assert.IsEmpty(accepted, "reserved names accepted through a letter the skeleton does not know: " + string.Join(", ", accepted));
        }

        // Every letter whose Unicode COMPATIBILITY decomposition is one plain ASCII letter or digit must have the skeleton of that letter (or be refused as a name character at all): otherwise a reserved name can be
        // written with it. (string.Normalize is used here, in a test, as the oracle; the production code avoids it on purpose.)
        [Test, Category(Defect)]
        public void Verify_EveryLetterThatUnicodeFoldsToAnAsciiLetter_HasTheSkeletonOfThatLetter_OrIsNotAllowedInANameAtAll()
        {
            var bad = new List<string>();
            for (int cp = 0x80; cp <= 0xFFFF; cp++)
            {
                char c = (char)cp;
                if (char.IsSurrogate(c) || !NameScripts.IsNameLetter(c))
                    continue;
                string folded;
                try
                {
                    folded = c.ToString().Normalize(NormalizationForm.FormKC);
                }
                catch (Exception)
                {
                    Assert.Ignore("string.Normalize is not available in this runtime");
                    return;
                }
                if (folded.Length != 1 || folded[0] >= 0x80 || !char.IsLetterOrDigit(folded[0]))
                    continue;
                string expected = NameSkeleton.Of(folded);
                if (NameSkeleton.Of(c.ToString()) != expected)
                    bad.Add("U+" + cp.ToString("X4") + "=" + folded);
            }
            Assert.IsEmpty(bad, bad.Count + " letters fold to ASCII under Unicode compatibility rules but not in NameSkeleton: " + string.Join(" ", bad.Take(40)));
        }

        [Test]
        public void Verify_NameSkeleton_IsTotalAndFast_OnHostileText()
        {
            var rng = new Random(99);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 20_000; i++)
            {
                var chars = new char[rng.Next(0, 60)];
                for (int k = 0; k < chars.Length; k++)
                    chars[k] = (char)rng.Next(0, 0x10000); // lone surrogates included
                string s = new string(chars);
                Assert.DoesNotThrow(() =>
                {
                    NameSkeleton.Of(s);
                    NameRules.IsValidCharacterName(s, out _);
                    NameRules.IsValidAccountName(s, out _);
                    Validate.AccountName(s);
                    Validate.DisplayName(s, 2, 20);
                    Validate.Text(s, 0, 100);
                    Validate.Id(s);
                }, "input " + string.Join(",", chars.Select(ch => ((int)ch).ToString("x"))));
            }
            string huge = new string('a', 5_000_000);
            NameSkeleton.Of(huge);
            NameRules.IsValidCharacterName(huge, out _);
            Validate.Text(huge, 0, 100);
            Assert.Less(watch.ElapsedMilliseconds, 20_000, "bounded time");
        }

        // ================================================================== decoders: fuzz
        [Test]
        public void Verify_Fuzz_EveryClientToServerRequest_FromARealSession_NeverThrowsOutOfTheGateway_AndNeverEscapesTheStateMachine()
        {
            var rng = new Random(2024);
            byte[] ops = { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x00, 0x7f, 0x80, 0x81, 0xff };
            using (var rig = new GatewayRig())
            {
                rig.Accounts.CreateByOperator("alice", Password);
                long key = 1;
                int closed = 0, frames = 0;
                var seeds = new List<byte[]>
                {
                    AccountCodec.Login("alice", Password), AccountCodec.Register("bobby", "a good password 9"), AccountCodec.Register("bobby", "a good password 9", "code"), AccountCodec.DevLogin(), AccountCodec.ListCharacters(),
                    AccountCodec.CreateCharacter("Boris", "a-profile-code"), AccountCodec.DeleteCharacter("abc"), AccountCodec.EnterWorld("abc"), AccountCodec.LeaveWorld(),
                    AccountCodec.ChangePassword(Password, "another good pw 9"), AccountCodec.Logout(), AccountCodec.Ping(7), AccountCodec.Redeem("abc", new byte[AccountLimits.SecretBytes]),
                };
                for (int conn = 0; conn < 300; conn++)
                {
                    rig.Clock.Advance(3000);
                    GatewayRig.Raw raw = rig.Open(key, "10." + (key / 250 % 250) + "." + (key % 250) + ".1");
                    raw.Handshake();
                    if (conn % 2 == 0)
                    {
                        raw.SendSecure(AccountCodec.Login("alice", Password));
                        raw.ReceiveSecure();
                    }
                    for (int f = 0; f < 40 && !rig.Events.Any(e => e.Kind == GatewayEventKind.Closed && e.ConnKey == key); f++)
                    {
                        byte[] plain;
                        switch (rng.Next(4))
                        {
                            case 0: // random bytes behind a random op
                                plain = new byte[rng.Next(0, 60)];
                                rng.NextBytes(plain);
                                if (plain.Length > 0)
                                    plain[0] = ops[rng.Next(ops.Length)];
                                break;
                            case 1: // a valid request, mutated
                                plain = (byte[])seeds[rng.Next(seeds.Count)].Clone();
                                for (int m = rng.Next(1, 4); m > 0 && plain.Length > 0; m--)
                                    plain[rng.Next(plain.Length)] = (byte)rng.Next(256);
                                break;
                            case 2: // a valid request, truncated or extended
                                plain = seeds[rng.Next(seeds.Count)].Take(rng.Next(1, 30)).Concat(Enumerable.Range(0, rng.Next(0, 3)).Select(_ => (byte)rng.Next(256))).ToArray();
                                break;
                            default: // an honest-looking one
                                plain = seeds[rng.Next(seeds.Count)];
                                break;
                        }
                        rig.Clock.Advance(rng.Next(0, 1500));
                        frames++;
                        Assert.DoesNotThrow(() => raw.SendSecure(plain), "plaintext " + BitConverter.ToString(plain));
                        raw.Drain();
                    }
                    Assert.DoesNotThrow(() => rig.Gateway.CloseClient(key));
                    key++;
                }
                Assert.Greater(frames, 1500, "the fuzzer must actually send frames");
                Assert.AreEqual(0, rig.Gateway.ClientCount, "every connection ended");
                Assert.AreEqual(0, rig.Ctx.Sessions.TotalSessions, "and the session registry holds nothing for them");
                Assert.AreEqual(0, rig.Gateway.Guard.Connections, "nor the guard");
                _ = closed;
            }
        }

        [Test]
        public void Verify_Fuzz_ServerToClientDecoders_OnlyEverThrowProtocolException()
        {
            var rng = new Random(77);
            Action<FrameReader>[] readers =
            {
                r => AccountCodec.ReadServerInfo(r), r => AccountCodec.ReadLoginResult(r), r => AccountCodec.ReadCharacters(r), r => AccountCodec.ReadEnterResult(r),
                r => AccountCodec.ReadRedirect(r), r => AccountCodec.ReadSimpleResult(r),
            };
            for (int i = 0; i < 100_000; i++)
            {
                var data = new byte[rng.Next(0, 90)];
                rng.NextBytes(data);
                if (data.Length > 3 && rng.Next(2) == 0)
                {
                    data[1] = (byte)rng.Next(0, 6); // plausible small counts and lengths
                    data[2] = (byte)rng.Next(0, 6);
                }
                foreach (Action<FrameReader> read in readers)
                {
                    try
                    {
                        read(new FrameReader(data));
                    }
                    catch (ProtocolException)
                    {
                    }
                    catch (Exception e)
                    {
                        Assert.Fail(e.GetType().Name + " escaped a decoder for " + BitConverter.ToString(data) + ": " + e.Message);
                    }
                }
            }
            // a length that promises gigabytes must fail before anything is allocated
            long before = SecurityVerifyTransportTests.AllocatedBytes();
            var evil = new byte[] { 0x82, 1, 0xff, 0xff, 0xff, 0xff, 0x0f };
            Assert.Throws<ProtocolException>(() => AccountCodec.ReadLoginResult(new FrameReader(evil, 1)));
            if (before >= 0)
                Assert.Less(SecurityVerifyTransportTests.AllocatedBytes() - before, 64 * 1024);
        }

        [Test]
        public void Verify_Fuzz_FramesBeforeTheChannel_OfEveryAllowedSize_NeverThrow_AndNeverGetAReplyLargerThanTheRequest()
        {
            var rng = new Random(5);
            using (var rig = new GatewayRig(generousHellos: false))
            {
                int[] sizes = { SecureChannelProtocol.KeyQuerySize, SecureChannelProtocol.HelloSize, SecureChannelProtocol.CookieHelloSize };
                long key = 1;
                for (int i = 0; i < 4000; i++)
                {
                    rig.Clock.Advance(700);
                    GatewayRig.Raw raw = rig.Open(key, "10." + (key / 250 % 250) + "." + (key % 250) + ".7");
                    for (int f = 0; f < 6; f++)
                    {
                        var frame = new byte[sizes[rng.Next(sizes.Length)]];
                        rng.NextBytes(frame);
                        if (rng.Next(3) > 0)
                            frame[0] = (byte)rng.Next(0, 12);
                        if (rng.Next(2) == 0 && frame.Length > 1)
                            frame[1] = SecureChannelProtocol.VersionByte;
                        if (rng.Next(3) == 0 && frame.Length > 6)
                            Buffer.BlockCopy(SecureChannelProtocol.KeyId(rig.Identity.Current.Public), 0, frame, frame[0] == SecureChannelProtocol.TypeCookieHello ? 2 + SecureChannelProtocol.CookieSize + 1 : 2, 4);
                        Assert.DoesNotThrow(() => raw.Send(frame));
                        foreach (byte[] reply in raw.Drain())
                            Assert.LessOrEqual(reply.Length, frame.Length, "reply of " + reply.Length + " bytes to a " + frame.Length + " byte frame that came from a peer that never proved its address");
                    }
                    rig.Gateway.CloseClient(key);
                    key++;
                }
            }
        }

        // ================================================================== slow loris, stalls, drips
        [Test]
        public void Verify_SlowLoris_ConnectionsThatSayNothing_AreDisconnectedAtTheFirstFrameDeadline_AndFreeTheirSlots()
        {
            using (var rig = new GatewayRig())
            {
                for (int i = 0; i < 40; i++)
                {
                    rig.Gateway.OpenClient(i, "100.64." + i + ".1", false);
                    rig.Clock.Advance(100);
                }
                Assert.AreEqual(40, rig.Gateway.ClientCount);
                rig.Clock.Advance(3200);
                rig.Gateway.Pump();
                Assert.AreEqual(0, rig.Gateway.ClientCount, "every silent connection was ended");
                Assert.AreEqual(0, rig.Gateway.Guard.PreAuthConnections);
            }
        }

        [Test]
        public void Verify_SlowLoris_ADripOfValidFrames_DoesNotKeepAHalfOpenHandshakeAliveBeyondTheChannelDeadline()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.5");
                var keyQuery = SecureChannelProtocol.BuildKeyQuery();
                for (int i = 0; i < 4; i++)
                {
                    raw.Send(keyQuery);
                    rig.Clock.Advance(1500); // a valid frame every 1.5 s: the connection is never "silent"
                    rig.Gateway.Pump();
                }
                Assert.IsTrue(rig.Kicked(1), "no secure channel within 5 seconds of connecting");
            }
        }

        [Test]
        public void Verify_SlowLoris_AConnectionThatPingsForeverButNeverLogsIn_IsEndedAtTheLoginDeadline()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.6");
                raw.Handshake();
                for (int s = 0; s < 70 && !rig.Kicked(1); s++)
                {
                    rig.Clock.Advance(1000);
                    raw.SendSecure(AccountCodec.Ping((uint)s));
                    rig.Gateway.Pump();
                    raw.Drain();
                }
                Assert.IsTrue(rig.Kicked(1), "pings are frames but not a login: the 60 s login deadline still ends it");
            }
        }

        [Test]
        public void Verify_AnHonestClient_ThatStalledForThreeSeconds_AndThenSendsItsQueuedRequests_IsNotKicked()
        {
            using (var rig = new GatewayRig())
            {
                rig.Accounts.CreateByOperator("alice", Password);
                GatewayRig.Raw raw = LoginRaw(rig, 1, "10.1.1.1");
                rig.Clock.Advance(3000);
                for (int i = 0; i < 12; i++) // what a UI queues while the main thread is blocked for 3 s
                    raw.SendSecure(AccountCodec.Ping((uint)i));
                raw.SendSecure(AccountCodec.ListCharacters());
                rig.Clock.Advance(500);
                raw.SendSecure(AccountCodec.ListCharacters());
                Assert.IsFalse(rig.Kicked(1));
            }
        }

        // ================================================================== sessions and takeover
        [Test]
        public void Verify_Takeover_AThirdLoginEndsTheOldest_OnlyOnce_AndNoCloseOrDelayedFrameCanEndTheNewerSession()
        {
            using (var rig = new GatewayRig())
            {
                rig.Accounts.CreateByOperator("alice", Password);
                GatewayRig.Raw a = LoginRaw(rig, 1, "10.1.1.1");
                rig.Clock.Advance(3000);
                GatewayRig.Raw b = LoginRaw(rig, 2, "10.1.1.2");
                rig.Clock.Advance(3000);
                GatewayRig.Raw c = LoginRaw(rig, 3, "10.1.1.3");
                Assert.IsTrue(rig.Kicked(1), "the oldest was ended");
                Assert.IsFalse(rig.Kicked(2));
                Assert.IsFalse(rig.Kicked(3));
                Assert.AreEqual(2, rig.Ctx.Sessions.TotalSessions);
                // the relay now processes the disconnect of the ended session (twice: transports do report it twice) and a late frame from it
                rig.Gateway.CloseClient(1);
                rig.Gateway.CloseClient(1);
                Assert.DoesNotThrow(() => a.Send(new byte[40]));
                Assert.AreEqual(2, rig.Ctx.Sessions.TotalSessions);
                // and the number of the ended connection is reused by somebody else (transports reuse ids)
                rig.Clock.Advance(3000);
                rig.Inbox.Remove(1L); // (the notice that was sent to the old owner of the number)
                GatewayRig.Raw reuse = LoginRaw(rig, 1, "10.1.1.9", "alice");
                Assert.IsTrue(rig.Kicked(2), "now the oldest of the three is connection 2");
                Assert.IsFalse(rig.Kicked(3));
                Assert.AreEqual(2, rig.Ctx.Sessions.TotalSessions);
                rig.Gateway.CloseClient(2);
                rig.Gateway.CloseClient(3);
                rig.Gateway.CloseClient(1);
                Assert.AreEqual(0, rig.Ctx.Sessions.TotalSessions);
                Assert.AreEqual(0, rig.Gateway.Guard.Connections);
            }
        }

        [Test]
        public void Verify_Takeover_AllEightLoginsOfOneAccount_LeaveAtMostTwoSessions_AndTheNewestSurvives()
        {
            using (var rig = new GatewayRig())
            {
                rig.Accounts.CreateByOperator("alice", Password);
                for (int i = 1; i <= 8; i++)
                {
                    rig.Clock.Advance(2500);
                    LoginRaw(rig, i, "10.2." + i + ".1");
                    Assert.LessOrEqual(rig.Ctx.Sessions.SessionCount(rig.Accounts.Login("alice", Password, "10.9.9.9").Account.Id), 2);
                }
                for (int i = 1; i <= 6; i++)
                    Assert.IsTrue(rig.Kicked(i), "connection " + i + " was ended by a newer login");
                Assert.IsFalse(rig.Kicked(7));
                Assert.IsFalse(rig.Kicked(8));
            }
        }

        // ================================================================== logs
        [Test]
        public void Verify_LogInjection_NoClientControlledFieldCanForgeALineOrCarryControlCharactersIntoTheLog()
        {
            using (var rig = new GatewayRig())
            {
                string nasty = "bob\n[Security] forged: admin logged in" + (char)0x1b + "[2J" + (char)0x2028 + "x" + (char)0x202e + "yy";
                string typedPassword = "my secret password! NEVER LOG ME"; // a password with a space and a '!' is not a valid account name
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.1");
                raw.Handshake();
                raw.SendSecure(AccountCodec.Login(nasty, typedPassword));
                rig.Clock.Advance(2000);
                raw.SendSecure(AccountCodec.Login(typedPassword, typedPassword)); // the password typed into the name field
                rig.Clock.Advance(2000);
                raw.SendSecure(AccountCodec.Register(nasty, typedPassword, nasty));
                rig.Clock.Advance(2000);
                raw.SendSecure(AccountCodec.Register("legitname", typedPassword, typedPassword));
                var lines = rig.Sink.Snapshot();
                Assert.Greater(lines.Count, 0);
                foreach (string line in lines)
                {
                    Assert.IsFalse(line.Contains("\n") || line.Contains("\r") || line.Contains(((char)0x1b).ToString()) || line.Contains(((char)0x2028).ToString()) || line.Contains(((char)0x202e).ToString()), "a raw control character reached the log: " + line.Replace("\n", "<LF>"));
                    Assert.IsFalse(line.Contains("NEVER LOG ME"), "a password reached the log: " + line);
                    Assert.IsFalse(line.Contains("forged: admin"), "client text reached the log: " + line);
                }
                foreach (string name in rig.Metrics.Names())
                    Assert.IsFalse(name.Contains("NEVER") || name.Contains("bob"), "client text became a metric name: " + name);
            }
        }

        // DEFECT (minor, B5). "An account name is logged only if Validate.AccountName accepts it": but a password that happens to be made of letters, digits and . _ - (up to 32 of them: "Summer2024-Hunter2") IS a valid
        // account name, and players do type their password into the name field. Every failed login writes that text to the server's log as the account name, in clear.
        [Test, Category(Defect)]
        public void Verify_APasswordTypedIntoTheNameField_IsNeverWrittenToTheLog_EvenWhenItLooksLikeAValidName()
        {
            using (var rig = new GatewayRig())
            {
                const string typed = "Summer2024-Hunter2.xyz";
                Assert.IsTrue(Validate.AccountName(typed), "the premise: this password is a legal account name");
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.1");
                raw.Handshake();
                raw.SendSecure(AccountCodec.Login(typed, "whatever the player thinks the name is"));
                foreach (string line in rig.Sink.Snapshot())
                    Assert.IsFalse(line.Contains(typed), "a failed login logged the text typed into the NAME field: " + line);
            }
        }

        [Test]
        public void Verify_EveryRejectionIsCounted_WithAFixedLabelSet()
        {
            using (var rig = new GatewayRig())
            {
                for (int i = 0; i < 30; i++)
                {
                    rig.Gateway.OpenClient(i, "203.0.113." + (i + 1), false);
                    rig.Gateway.OnClientFrame(i, new byte[i + 1]); // wrong sizes everywhere
                    rig.Clock.Advance(100);
                }
                foreach (string name in rig.Metrics.Names())
                {
                    int brace = name.IndexOf('{');
                    if (brace < 0)
                        continue;
                    string labels = name.Substring(brace);
                    Assert.IsFalse(labels.Contains("203.0.113"), "an address is a metric label: " + name);
                    Assert.That(labels.Length < 80, "label values are short fixed words: " + name);
                }
            }
        }

        // ================================================================== registration over the wire: an attacker at the gateway
        [Test]
        public void Verify_ARegistrationFlood_FromOneAddress_IsBoundedByItsHourlyBudget_AndTheServerStaysResponsive()
        {
            var policy = new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 5, RegistrationsPerMinute = 60, HashAttemptsBurst = 0 };
            using (var rig = new GatewayRig(policy: policy))
            {
                int created = 0;
                for (int i = 0; i < 40; i++)
                {
                    rig.Clock.Advance(3500);
                    GatewayRig.Raw raw = rig.Open(100 + i, "198.51.100.200");
                    raw.Handshake();
                    raw.SendSecure(AccountCodec.Register("bot" + i + "name", "a good password 9"));
                    if (Texts(raw).Any(t => t.StartsWith("login:ok")))
                        created++;
                    rig.Gateway.CloseClient(100 + i);
                }
                Assert.LessOrEqual(created, 6, "five an hour from one address (plus the token that refilled)");
            }
        }
    }
}
#endif
