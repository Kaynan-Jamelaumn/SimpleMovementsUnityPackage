#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The pre-authentication transport as an attack surface, second pass: how big a frame may be (8 KiB of plaintext), what a message may weigh before it is sealed, the retry cookie as a SWITCH (on by default,
    /// everything else unchanged when it is off), who counts as proven, and the handshake budget that a hello for a key the server does not hold must not touch. Plain C#; one manual clock.
    /// </summary>
    public class SecurityTransportHardeningTests
    {
        private static readonly HelloCost MeasuredElsewhere = HelloCost.FromScalarMultMicros(868); // the figure the design review measured; used for deterministic budget arithmetic only

        private static byte[] Hello(string seed, byte[] serverPublic) => new SecureInitiator(serverPublic, null, new DeterministicRandom(seed)).CreateHello();

        /// <summary>Guard options with every rate and pool limit out of the way, for tests that are about something else.</summary>
        private static void Open(ConnectionGuardOptions o)
        {
            o.MaxPreAuthTotal = 100_000;
            o.MaxPreAuthPerIp = 100_000;
            o.MaxConnectionsPerIp = 100_000;
            o.ConnectBurstPerAddress = 1e9;
            o.ConnectPerSecondPerAddress = 1e9;
            o.ConnectBurstPerCoarse = 1e9;
            o.ConnectPerSecondPerCoarse = 1e9;
            o.MaxPreAuthPerCoarse = 100_000;
        }

        private static Action<AccountHandlerContext> CookieOff => ctx => ctx.Handshake = new HandshakeAdmissionOptions { RequireRetryCookie = false };

        // ================================================================== the size of a frame: 8 KiB of plaintext
        [Test]
        public void AFrameNeverExceedsHalfOfTheNetworkLibrarysClientPacket_AndEveryRequestADeclaredLimitAllowsFitsTheGatewaysCap()
        {
            Assert.AreEqual(8192, SecureChannelProtocol.MaxPlaintext);
            Assert.LessOrEqual(2 * (SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead), 20_480, "Fish-Net accepts 20,480 bytes in a client packet; NetSelfChecks wants twice the largest frame to fit");
            ServerIdentity identity = ServerIdentity.Generate(new DeterministicRandom("sizes"));
            var responder = new SecureResponder(identity.Accepted);
            var initiator = new SecureInitiator(identity.Current.Public, null, new DeterministicRandom("sizes-client"));
            Assert.IsTrue(responder.TryAccept(initiator.CreateHello(), out byte[] reply, out SecureSession server));
            Assert.IsTrue(initiator.TryFinish(reply, out SecureSession client));
            int firstTooBig = -1;
            for (int length = AccountLimits.MaxRequestPlaintext - 48; length <= SecureChannelProtocol.MaxPlaintext; length++)
            {
                byte[] frame = client.Seal(new byte[length]);
                Assert.LessOrEqual(frame.Length, SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead, "the channel never produces more than its own maximum");
                if (length <= AccountLimits.MaxRequestPlaintext)
                    Assert.LessOrEqual(frame.Length, AccountSessionHandler.LoggedInFrameCap, "a request of " + length + " bytes, within what a client may seal, must pass the gateway's cap");
                else if (firstTooBig < 0 && frame.Length > AccountSessionHandler.LoggedInFrameCap)
                    firstTooBig = length;
                Assert.IsTrue(server.TryOpen(frame, null, out byte[] plain));
                Assert.AreEqual(length, plain.Length);
            }
            Assert.Greater(firstTooBig, AccountLimits.MaxRequestPlaintext, "the client's own bound is conservative: nothing at or below it is ever refused by the gateway");
            Assert.Throws<ArgumentException>(() => client.Seal(new byte[SecureChannelProtocol.MaxPlaintext + 1]), "and the channel itself refuses to seal more than 8 KiB");
        }

        private static CharacterListEntry Entry(DeterministicRandom rng, int i, bool wide)
        {
            string Text(int n, bool w)
            {
                var b = new byte[n * 2];
                rng.GetBytes(b);
                var chars = new char[n];
                for (int k = 0; k < n; k++)
                    chars[k] = w ? (char)(0x0800 + ((b[2 * k] << 8 | b[2 * k + 1]) % 0x7000)) : (char)('a' + b[k] % 26); // wide: three-byte UTF-8 characters, the worst case
                return new string(chars);
            }
            return new CharacterListEntry { Id = new string('7', 32) + i.ToString("x8"), Name = Text(1 + i % 20, wide), Card = Text(120, wide), LastPlayedMs = 1_700_000_000_000L + i, Online = i % 2 == 0 };
        }

        [Test]
        public void TheCharacterList_IsCutToFitOneFrame_KeepsItsWireFormat_AndNeverThrowsHoweverLongTheTextsAre()
        {
            var rng = new DeterministicRandom("character-list");
            // a short list is byte for byte what it always was: count, entries, message
            var small = new CharactersMessage { Message = "Welcome back." };
            for (int i = 0; i < 5; i++)
                small.Entries.Add(Entry(rng, i, false));
            FrameWriter expected = new FrameWriter().U8(AccountOps.Characters).VarUInt(5);
            foreach (CharacterListEntry e in small.Entries)
                expected.String(e.Id, AccountLimits.IdText).String(e.Name, AccountLimits.CharacterName * 2).String(e.Card, AccountLimits.CardText).I64(e.LastPlayedMs).Bool(e.Online);
            CollectionAssert.AreEqual(expected.String(small.Message, AccountLimits.Message).ToArray(), AccountCodec.Characters(small), "the encoding of a list that fits did not change");

            // fifty entries with the longest texts, narrow and wide: always within ONE frame, always a readable prefix of the list
            foreach (bool wide in new[] { false, true })
            {
                var big = new CharactersMessage { Message = new string(wide ? '€' : 'm', AccountLimits.Message) };
                for (int i = 0; i < 50; i++)
                    big.Entries.Add(Entry(rng, i, wide));
                byte[] plain = AccountCodec.Characters(big);
                Assert.LessOrEqual(plain.Length, SecureChannelProtocol.MaxPlaintext, "one frame (wide = " + wide + ")");
                var reader = new FrameReader(plain);
                Assert.AreEqual(AccountOps.Characters, reader.U8());
                CharactersMessage back = AccountCodec.ReadCharacters(reader);
                Assert.Greater(back.Entries.Count, 10, "a useful number of characters still gets through");
                Assert.LessOrEqual(back.Entries.Count, 50);
                for (int i = 0; i < back.Entries.Count; i++)
                {
                    Assert.AreEqual(big.Entries[i].Id, back.Entries[i].Id, "the first entries, in order");
                    Assert.AreEqual(big.Entries[i].Card, back.Entries[i].Card);
                }
                Assert.AreEqual(big.Message, back.Message, "the closing message is never the part that is cut");
            }
            // and a random mix of lengths never exceeds the frame either
            for (int round = 0; round < 200; round++)
            {
                var m = new CharactersMessage { Message = round % 3 == 0 ? "" : "x" };
                int count = round % 51;
                for (int i = 0; i < count; i++)
                    m.Entries.Add(Entry(rng, i, round % 2 == 0));
                Assert.LessOrEqual(AccountCodec.Characters(m).Length, SecureChannelProtocol.MaxPlaintext, "round " + round);
            }
        }

        [Test]
        public void AnAccountWithFiftyCharactersWithLongCards_CanStillLogIn_TheServerNeverTriesToSealAFrameThatIsTooLarge()
        {
            using (var rig = new GatewayRig())
            {
                rig.Settings.MaxCharactersPerAccount = 50;
                Assert.IsTrue(rig.Accounts.CreateByOperator("alice", "long-enough-pass").Ok);
                AccountRecord alice = rig.Db.FindAccountByName("alice");
                string card = new string('c', AccountLimits.CardText);
                for (int i = 0; i < 50; i++)
                {
                    var sections = new Dictionary<string, string> { { SectionNames.Profile, "{}" }, { SectionNames.Card, card } };
                    DbResult<CharacterRecord> made = rig.Db.CreateCharacter(alice.Id, "Hero" + i.ToString("d4"), sections, 50, rig.Clock.NowMs);
                    Assert.IsTrue(made.IsOk, made.Message);
                }
                AccountClient c = rig.Connect(1, "10.1.1.1");
                Assert.IsTrue(c.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                Assert.Greater(c.Characters.Length, 20);
                Assert.LessOrEqual(c.Characters.Length, 50);
                Assert.IsFalse(rig.Kicked(1));
                foreach (byte[] frame in rig.ToClient)
                    Assert.LessOrEqual(frame.Length, SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead, "no frame the server sent is larger than the channel allows");
            }
        }

        [Test]
        public void ARequestTooLargeForOneFrame_IsRefusedByTheClientWithAMessage_NeverSent_NeverAStrike_AndTheLargestHonestOneGoesThrough()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient c = rig.Connect(1, "10.2.2.2");
                Assert.IsTrue(c.Register("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
                int sent = rig.ToServer.Count;
                string huge = new string('€', AccountLimits.ProfileText); // 4096 characters of three UTF-8 bytes each: a 12 KiB request
                Assert.IsFalse(c.CreateCharacter("Bobby", huge), "refused before it is sealed");
                StringAssert.Contains("too large", c.Message);
                Assert.IsFalse(c.Busy, "the client is free to try again");
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
                Assert.AreEqual(sent, rig.ToServer.Count, "nothing left the client");
                Assert.IsFalse(rig.Kicked(1), "and the server was never asked");
                // the largest character an honest client makes (about 4 KiB) is fine
                rig.Clock.Advance(1100);
                Assert.IsTrue(c.CreateCharacter("Bobby", "{\"x\":\"" + new string('a', 3900) + "\"}"));
                Assert.AreEqual("Character created.", c.Message);
                // a request right at the client's bound (about 8 KiB of plaintext) passes the gateway's cap: the server answers instead of kicking
                rig.Clock.Advance(1100);
                string nearTheBound = new string('é', (AccountLimits.MaxRequestPlaintext - 64) / 2); // two bytes each
                Assert.IsTrue(c.CreateCharacter("Bobby2", nearTheBound.Substring(0, Math.Min(nearTheBound.Length, AccountLimits.ProfileText))));
                Assert.IsFalse(rig.Kicked(1), "within the client's own bound the gateway never kicks");
                Assert.IsFalse(c.Busy, "an answer came back");
            }
        }

        // ================================================================== the retry cookie is a switch
        [Test]
        public void TheCookieIsRequiredByDefault_TheOptionsArePlainData_AndTheBudgetFollowsThem()
        {
            Assert.IsTrue(new HandshakeAdmissionOptions().RequireRetryCookie, "ON by default");
            var ctx = new AccountHandlerContext();
            Assert.IsTrue(ctx.Handshake.RequireRetryCookie);
            Assert.AreSame(ctx.Handshake, ctx.Handshake);
            Assert.Throws<ArgumentNullException>(() => ctx.Handshake = null);
            using (var rig = new GatewayRig())
                Assert.IsTrue(rig.Ctx.Handshake.RequireRetryCookie, "a gateway built the standard way requires it");
            // the budget a set of options describes: the share of a core, the burst, and the per-address bucket
            var o = new HandshakeAdmissionOptions { MaxCoreFraction = 0.5, BurstSeconds = 1.0, PerAddressBurst = 3, PerAddressPerSecond = 1 };
            var clock = new ManualClock();
            HelloBudget b = o.CreateBudget(MeasuredElsewhere, () => clock.NowMs);
            Assert.AreEqual(0.5 * 1_000_000 / (3 * 868), b.PerSecond, 1e-6);
            Assert.AreEqual(b.PerSecond, b.Burst, 1e-6, "one second's worth");
            int fromOneAddress = 0;
            for (int i = 0; i < 20; i++)
                if (b.TryAcquire("a", false, false, DefenseLevel.Normal) == HelloVerdict.Allow)
                    fromOneAddress++;
            Assert.AreEqual(3, fromOneAddress, "the per-address burst of the options");
            clock.Advance(1000);
            Assert.AreEqual(HelloVerdict.Allow, b.TryAcquire("a", false, false, DefenseLevel.Normal), "and one more a second later (the per-address rate of the options)");
            Assert.AreEqual(HelloVerdict.BusyAddress, b.TryAcquire("a", false, false, DefenseLevel.Normal));
        }

        [Test]
        public void WithTheCookieOff_AHelloIsAnsweredByTheHandshakeAtOnce_OneRoundTrip_AndALoginWorksOverIt()
        {
            using (var rig = new GatewayRig(null, CookieOff))
            {
                Assert.IsTrue(rig.Accounts.CreateByOperator("alice", "long-enough-pass").Ok);
                AccountClient c = rig.Connect(1, "198.51.100.1");
                Assert.AreEqual(ClientPhase.Secure, c.Phase, c.FailureReason);
                Assert.AreEqual(1, rig.ToServer.Count, "the hello, and nothing else");
                Assert.AreEqual(SecureChannelProtocol.HelloSize, rig.ToServer[0].Length);
                Assert.AreEqual(SecureChannelProtocol.TypeReply, rig.ToClient[0][0], "the very first answer is the handshake reply");
                Assert.AreEqual(SecureChannelProtocol.ReplySize, rig.ToClient[0].Length);
                // the answer to ONE hello: the handshake reply, the server info and, since the resume tokens, ONE feature announcement behind them (AccountSessionHandler: a pong with the reserved
                // nonce that an older client ignores). The number is DERIVED from the policy, so the next announcement is one more line here and not a new magic number. All of them travel in the
                // same answer to the one hello: the announcement costs no round trip, which is the property this test protects.
                int announcements = rig.Ctx.Accounts.Policy.ResumeTokens ? 1 : 0;
                Assert.AreEqual(2 + announcements, rig.ToClient.Count, "the reply, the server info" + (announcements > 0 ? " and the feature announcement" : ""));
                Assert.AreEqual(announcements > 0, c.ResumeSupported, "the announcement is what tells the client that resume tokens are on");
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_hello_total{result=\"cookie\"}"), "no cookie was ever issued");
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"accepted\"}"));
                Assert.AreEqual(1, rig.Ctx.HandshakeGate.Completed, "one handshake ran");
                rig.Clock.Advance(800);
                Assert.IsTrue(c.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
            }
        }

        [Test]
        public void WithTheCookieOff_EveryOtherAdmissionRuleStillApplies_VersionBudgetsSlotQueueAndSizes()
        {
            using (var rig = new GatewayRig(null, ctx => ctx.Handshake = new HandshakeAdmissionOptions { RequireRetryCookie = false }, true, false))
            {
                byte[] hello = Hello("off-rules", rig.Identity.Current.Public);

                // the version byte: one byte back, no work, no kick, plain and inside a cookie hello
                byte[] old = (byte[])hello.Clone();
                old[1] = 9;
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.10");
                raw.Send(old);
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, raw.Drain().Single());
                raw.Send(SecureChannelProtocol.BuildCookieHello(new byte[16], old));
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, raw.Drain().Single());
                Assert.AreEqual(0, rig.Ctx.HandshakeGate.Completed);
                Assert.IsFalse(rig.Kicked(1));

                // the global budget: one byte (busy), no curve work; the per-address one as well
                rig.Ctx.Hellos = new HelloBudget(0.0001, 1, 1000, 1000, () => rig.Clock.NowMs);
                GatewayRig.Raw first = rig.Open(2, "198.51.100.11");
                first.Send(hello);
                Assert.AreEqual(SecureChannelProtocol.TypeReply, first.Drain()[0][0], "the one hello the budget holds");
                GatewayRig.Raw second = rig.Open(3, "198.51.100.12");
                second.Send(hello);
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeBusy }, second.Drain().Single());
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"busy_global\"}"));
                rig.Ctx.Hellos = new HelloBudget(10_000, 20_000, 1, 0.0001, () => rig.Clock.NowMs);
                GatewayRig.Raw a = rig.Open(4, "198.51.100.13");
                a.Send(hello);
                Assert.AreEqual(SecureChannelProtocol.TypeReply, a.Drain()[0][0]);
                GatewayRig.Raw b = rig.Open(5, "198.51.100.13");
                b.Send(hello);
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeBusy }, b.Drain().Single());
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"busy_address\"}"));
                Assert.IsFalse(rig.Kicked(5), "busy is not a kick");

                // the sizes of the frames that are allowed before the channel is up are the same
                foreach (int length in new[] { 85, 87, 102, 104 })
                {
                    GatewayRig.Raw wrong = rig.Open(100 + length, "198.51.101." + (length % 250));
                    var wrongSize = new byte[length];
                    wrongSize[0] = SecureChannelProtocol.TypeData; // (a frame that starts like a hello or a key query of such a size is an older client's and is told to update: finding V3)
                    wrong.Send(wrongSize);
                    Assert.IsTrue(rig.Kicked(100 + length), "length " + length);
                }

                // a replayed hello on an established channel ends the session (it is not a valid secure frame)
                Assert.IsFalse(rig.Kicked(4));
                a.Send(hello);
                Assert.IsTrue(rig.Kicked(4));
            }
        }

        [Test]
        public void WithTheCookieOff_AHandshakeSlotThatIsBusyAnswersBusyAtOnce_AndAHelloForAKeyWeDoNotHoldIsRefusedInOneByte()
        {
            using (var rig = new GatewayRig(null, ctx =>
            {
                ctx.Handshake = new HandshakeAdmissionOptions { RequireRetryCookie = false };
                ctx.HandshakeGate = new HashingGate(1, 0);
            }))
            {
                HashingGate slots = rig.Ctx.HandshakeGate;
                var inside = new System.Threading.ManualResetEventSlim(false);
                var release = new System.Threading.ManualResetEventSlim(false);
                var holder = new System.Threading.Thread(() => slots.TryRun(() =>
                {
                    inside.Set();
                    release.Wait(10_000);
                    return 1;
                }, out int _)) { IsBackground = true };
                holder.Start();
                Assert.IsTrue(inside.Wait(5000));
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.20");
                raw.Send(Hello("slot-off", rig.Identity.Current.Public));
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeBusy }, raw.Drain().Single());
                Assert.AreEqual(0, slots.Waiting);
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"busy_slot\"}"));
                release.Set();
                Assert.IsTrue(holder.Join(5000));
                // a hello for somebody else's key: refused in one byte; the third refusal on one connection ends the session
                byte[] stranger = Curve25519.GenerateKeyPair(new DeterministicRandom("stranger")).Public;
                GatewayRig.Raw junk = rig.Open(2, "198.51.100.21");
                for (int i = 0; i < 3; i++)
                {
                    Assert.IsFalse(rig.Kicked(2), "attempt " + i);
                    junk.Send(Hello("junk" + i, stranger));
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeReject }, junk.Drain().Single(), "attempt " + i);
                }
                Assert.IsTrue(rig.Kicked(2), "three refusals end the session");
                Assert.AreEqual(0, slots.Completed - 1, "and none of them used a slot (the holder's own run is the one completed)");
                // while a hello for OUR key takes the free slot
                GatewayRig.Raw good = rig.Open(3, "198.51.100.22");
                good.Send(Hello("good", rig.Identity.Current.Public));
                Assert.AreEqual(SecureChannelProtocol.TypeReply, good.Drain()[0][0]);
            }
        }

        [Test]
        public void TheCookieCanBeSwitchedWhileTheServerRuns_AClientHoldingAnOldCookieWorksOff_AndAPlainHelloGetsACookieAgainOn()
        {
            using (var rig = new GatewayRig())
            {
                byte[] hello = Hello("toggle", rig.Identity.Current.Public);
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.30");
                raw.FirstHello(hello);
                Assert.IsNotNull(raw.Cookie, "on: a cookie");
                rig.Ctx.Handshake.RequireRetryCookie = false; // an operator switches it off while the server runs
                raw.Send(SecureChannelProtocol.BuildCookieHello(new byte[SecureChannelProtocol.CookieSize], hello)); // the cookie is whatever: with the switch off it is not looked at
                Assert.AreEqual(SecureChannelProtocol.TypeReply, raw.Drain()[0][0]);
                rig.Ctx.Handshake.RequireRetryCookie = true;
                GatewayRig.Raw second = rig.Open(2, "198.51.100.31");
                second.Send(hello);
                Assert.AreEqual(SecureChannelProtocol.TypeCookie, second.Drain().Single()[0], "back on: a plain hello is answered with a cookie again");
                second.Send(SecureChannelProtocol.BuildCookieHello(new byte[SecureChannelProtocol.CookieSize], hello));
                Assert.AreEqual(SecureChannelProtocol.TypeCookie, second.Drain().Single()[0], "and a cookie that is not ours buys nothing");
                Assert.AreEqual(1, rig.Ctx.HandshakeGate.Completed);
            }
        }

        // ================================================================== who counts as proven
        [Test]
        public void WithTheCookieOn_AConnectionIsProvenWhenItsCookieComesBack_NotWhenOneIsIssuedAndNotOnlyWhenTheHandshakeCompletes()
        {
            using (var rig = new GatewayRig(null, null, true, false))
            {
                rig.Ctx.Hellos = new HelloBudget(0.0001, 1, 1000, 1000, () => rig.Clock.NowMs); // one hello, then busy
                Assert.AreEqual(ClientPhase.Secure, rig.Connect(1, "198.51.100.40").Phase);
                Assert.IsTrue(rig.Gateway.Guard.IsProven(1));
                GatewayRig.Raw raw = rig.Open(2, "198.51.100.41");
                byte[] hello = Hello("proven", rig.Identity.Current.Public);
                raw.FirstHello(hello);
                Assert.IsFalse(rig.Gateway.Guard.IsProven(2), "a cookie was only ISSUED to it: that proves nothing");
                raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeBusy }, raw.Drain().Single());
                Assert.IsTrue(rig.Gateway.Guard.IsProven(2), "but it ECHOED the cookie, which only the holder of its address can: the round trip happened, whatever became of its hello");
                // a guess is not an echo
                GatewayRig.Raw guesser = rig.Open(3, "198.51.100.42");
                guesser.Send(SecureChannelProtocol.BuildCookieHello(new byte[SecureChannelProtocol.CookieSize], hello));
                guesser.Drain();
                Assert.IsFalse(rig.Gateway.Guard.IsProven(3));
            }
        }

        [Test]
        public void WithTheCookieOff_AConnectionIsProvenByItsFirstFrameThatOpensUnderTheNewKeys_NotByCompletingTheHandshake()
        {
            using (var rig = new GatewayRig(null, CookieOff))
            {
                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("proof"));
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.50");
                raw.Send(init.CreateHello());
                List<byte[]> answers = raw.Drain();
                Assert.IsTrue(init.TryFinish(answers[0], out SecureSession session));
                Assert.IsFalse(rig.Gateway.Guard.IsProven(1), "the server has answered, but nobody has shown that the answer was received");
                // garbage that is not a frame under the new keys is not a proof (it ends the session)
                var forger = rig.Open(2, "198.51.100.51");
                var init2 = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("proof2"));
                forger.Send(init2.CreateHello());
                forger.Drain();
                forger.Send(new byte[60]);
                Assert.IsFalse(rig.Gateway.Guard.IsProven(2));
                Assert.IsTrue(rig.Kicked(2));
                // a real frame is
                raw.Send(session.Seal(AccountCodec.Ping(7)));
                Assert.IsTrue(rig.Gateway.Guard.IsProven(1));
                Assert.IsFalse(rig.Kicked(1));
            }
        }

        [Test]
        public void WithTheCookieOff_ASourceThatCannotReadTheServersAnswerCannotGetAVictimBanned_ButTheRealOwnerOfAnAddressIs()
        {
            using (var rig = new GatewayRig(o => { o.AddressKickWeight = 3; o.AddressBanScore = 9; o.AddressDecayPerSecond = 0; }, CookieOff))
            {
                byte[] hello = Hello("spoof-off", rig.Identity.Current.Public);
                // the spoofer sends perfectly valid hellos claiming the victim's address (the server answers the VICTIM) and then misbehaves; it never sees the answer, so it can never send a frame that opens
                for (int i = 0; i < 12; i++)
                {
                    long key = 100 + i;
                    GatewayRig.Raw spoofed = rig.Open(key, "203.0.113.50");
                    spoofed.Send(hello);
                    Assert.AreEqual(SecureChannelProtocol.TypeReply, spoofed.Drain()[0][0], "the server did the handshake (it cannot tell)");
                    Assert.IsFalse(rig.Gateway.Guard.IsProven(key));
                    spoofed.Send(new byte[5000]);
                    Assert.IsTrue(rig.Kicked(key));
                    rig.Gateway.CloseClient(key);
                    rig.Clock.Advance(3000);
                }
                Assert.IsFalse(rig.Gateway.Guard.Bans.IsBanned("203.0.113.50", out _), "the victim is not banned by connections that never proved the address");
                AccountClient victim = rig.Connect(200, "203.0.113.50");
                Assert.AreEqual(ClientPhase.Secure, victim.Phase, "and can connect and log in");
                rig.Gateway.CloseClient(200);
                // whoever DOES receive the answers and sends frames under the keys owns the address, and is held to account for it
                for (int i = 0; i < 3; i++)
                {
                    long key = 300 + i;
                    var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("real-owner-" + i));
                    GatewayRig.Raw real = rig.Open(key, "198.51.100.77");
                    real.Send(init.CreateHello());
                    Assert.IsTrue(init.TryFinish(real.Drain()[0], out SecureSession session));
                    real.Send(session.Seal(AccountCodec.Ping(1)));
                    Assert.IsTrue(rig.Gateway.Guard.IsProven(key));
                    real.Send(new byte[3000]);
                    Assert.IsTrue(rig.Kicked(key));
                    rig.Gateway.CloseClient(key);
                    rig.Clock.Advance(3000);
                }
                Assert.IsTrue(rig.Gateway.Guard.Bans.IsBanned("198.51.100.77", out _), "proven, not logged in, three kicks");
            }
        }

        [Test]
        public void WithTheCookieOff_WhatAnAddressCanDrawFromTheServer_IsBoundedByItsHelloBudget_NotByHowMuchItSends()
        {
            using (var rig = new GatewayRig(Open, CookieOff, true, false))
            {
                rig.Ctx.Hellos = new HelloBudget(10_000, 20_000, 2, 0.5, () => rig.Clock.NowMs); // the global budget is out of the way; the per-address one (burst 2, one per 2 s) is the default's
                byte[] hello = Hello("draw", rig.Identity.Current.Public);
                const int Connections = 200;
                long request = 0, reply = 0;
                int frames = 0, oneByte = 0;
                for (int i = 0; i < Connections; i++)
                {
                    GatewayRig.Raw raw = rig.Open(i, "198.51.100.60"); // ONE address, two hundred connections, each with a valid hello
                    raw.Send(hello);
                    request += hello.Length;
                    foreach (byte[] r in raw.Drain())
                    {
                        reply += r.Length;
                        frames++;
                        if (r.Length == 1)
                            oneByte++;
                        else
                            Assert.LessOrEqual(r.Length, hello.Length, "no single frame is larger than the hello that caused it");
                    }
                    rig.Gateway.CloseClient(i);
                }
                // the frames of one accepted hello: the reply, the server info and (resume tokens on) the feature announcement behind it; derived from the policy, not a literal
                int perHandshake = 2 + (rig.Ctx.Accounts.Policy.ResumeTokens ? 1 : 0);
                Assert.AreEqual(2 * perHandshake + (Connections - 2), frames, "two handshakes (a reply, the server info and the feature announcement each) and a one-byte busy for everything else");
                Assert.AreEqual(Connections - 2, oneByte);
                Assert.Less(reply, request / 10.0, "the address drew a tenth of what it sent, however it sent it");
                // what an accepted hello draws is a few small frames (none larger than the hello: asserted above), so it is at most perHandshake hellos' worth: derived from the number of frames,
                // not a literal (the old bound, "less than twice the hello", counted two frames; the feature announcement is a third). The extra frame is the same for every accepted hello
                long accepted = reply - (Connections - 2);
                Assert.LessOrEqual(accepted, 2L * perHandshake * hello.Length, "an accepted hello draws at most its frames' worth of the hello size");
                // and the bytes an address draws depend on its hello BUDGET, not on how much it sends: a second round of connections (the clock has not moved, so nothing was refilled) draws
                // one byte each and nothing more
                for (int i = 0; i < Connections; i++)
                {
                    GatewayRig.Raw raw = rig.Open(Connections + i, "198.51.100.60");
                    raw.Send(hello);
                    foreach (byte[] r in raw.Drain())
                        Assert.AreEqual(1, r.Length, "beyond the budget: one byte (busy), whatever the address sends");
                    rig.Gateway.CloseClient(Connections + i);
                }
            }
        }

        // ================================================================== a hello for a key the server does not hold costs no budget
        [Test]
        public void AHelloForAKeyTheServerDoesNotHold_CostsNoHandshakeBudgetAndNoSlot_SoItCannotStarveTheHonest()
        {
            foreach (bool cookie in new[] { true, false })
                using (var rig = new GatewayRig(Open, ctx => ctx.Handshake = new HandshakeAdmissionOptions { RequireRetryCookie = cookie }, true, false))
                {
                    rig.Ctx.Hellos = new HelloBudget(0.001, 5, 1000, 1000, () => rig.Clock.NowMs); // five hellos in a burst and practically no refill
                    byte[] stranger = Curve25519.GenerateKeyPair(new DeterministicRandom("not-ours")).Public;
                    for (int i = 0; i < 60; i++)
                    {
                        GatewayRig.Raw raw = rig.Open(100 + i, "10." + (i / 250) + "." + (i % 250) + ".1"); // sixty addresses, each of which can read its cookie
                        byte[] junk = Hello("junk" + i, stranger);
                        byte[] answer;
                        if (cookie)
                        {
                            raw.FirstHello(junk);
                            raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, junk));
                            answer = raw.Drain().Single();
                        }
                        else
                        {
                            raw.Send(junk);
                            answer = raw.Drain().Single();
                        }
                        CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeReject }, answer, "one byte: refused, nothing else (cookie " + cookie + ", attempt " + i + ")");
                        rig.Gateway.CloseClient(100 + i);
                    }
                    Assert.AreEqual(0, rig.Ctx.HandshakeGate.Completed, "no slot was used for any of them");
                    AccountClient honest = rig.Connect(1, "203.0.113.5");
                    Assert.AreEqual(ClientPhase.Secure, honest.Phase, "the honest client is served: the budget was never touched (cookie " + cookie + "): " + honest.FailureReason + honest.Message);
                    Assert.AreEqual(60, rig.Metrics.Value("sm_account_hello_total{result=\"refused\"}"));
                    Assert.AreEqual(0, rig.Metrics.Value("sm_account_hello_total{result=\"busy_global\"}"));
                }
        }

        [Test]
        public void AClientThatPinsThreeKeys_TriesThemOnOneConnection_WithoutUsingUpItsAddressesHelloBudget()
        {
            using (var rig = new GatewayRig(null, null, true, false))
            {
                // the budget a client address really has (burst two): two refused keys then the right one used to need THREE tokens
                rig.Ctx.Hellos = new HelloBudget(10_000, 20_000, 2, 0.5, () => rig.Clock.NowMs);
                byte[] a = Curve25519.GenerateKeyPair(new DeterministicRandom("old-1")).Public;
                byte[] b = Curve25519.GenerateKeyPair(new DeterministicRandom("old-2")).Public;
                var trust = new ServerTrust(new[] { KeyText.Public(a), KeyText.Public(b), KeyText.Public(rig.Identity.Current.Public) }, false, new MemoryKeyStore());
                AccountClient c = rig.Connect(1, "198.51.100.70", false, trust);
                Assert.AreEqual(ClientPhase.Secure, c.Phase, c.FailureReason + c.Message);
                Assert.AreEqual(1, rig.Ctx.HandshakeGate.Completed, "only the hello for the key the server holds took a slot");
            }
        }


        // ================================================================== slow-loris: dripping frames does not keep a connection alive
        [Test]
        public void ASlowLoris_DrippingFramesToStayConnected_IsDroppedByTheStageDeadlines_ItIsNeverKeptAliveByThem()
        {
            using (var rig = new GatewayRig())
            {
                // before the channel is up: a key query every 2.5 seconds (each is a frame, so "first frame" is met) does not stop the five-second limit for bringing the channel up
                GatewayRig.Raw drip = rig.Open(1, "198.51.100.1");
                rig.Clock.Advance(2500);
                drip.Send(SecureChannelProtocol.BuildKeyQuery());
                Assert.AreEqual(1, drip.Drain().Count);
                rig.Gateway.Pump();
                Assert.IsFalse(rig.Kicked(1));
                rig.Clock.Advance(2400);
                drip.Send(SecureChannelProtocol.BuildKeyQuery());
                rig.Gateway.Pump();
                Assert.IsFalse(rig.Kicked(1), "4.9 s");
                rig.Clock.Advance(400); // the gateway looks at its deadlines about four times a second
                rig.Gateway.Pump();
                Assert.IsTrue(rig.Kicked(1), "5.3 s: the channel is not up");
                Assert.AreEqual("timeout", rig.KickReason(1));

                // the channel is up but the client never logs in; a ping every ten seconds is a frame, but the login deadline is counted from the moment the channel came up, not from the last frame
                GatewayRig.Raw quiet = rig.Open(2, "198.51.100.2");
                quiet.Handshake();
                for (int second = 10; second < 60; second += 10)
                {
                    rig.Clock.Advance(10_000);
                    rig.Gateway.Pump();
                    Assert.IsFalse(rig.Kicked(2), second + " s");
                    quiet.SendSecure(AccountCodec.Ping((uint)second));
                    quiet.Drain();
                }
                rig.Clock.Advance(10_001);
                rig.Gateway.Pump();
                Assert.IsTrue(rig.Kicked(2), "60 s after the channel came up, however many pings it sent");
                Assert.AreEqual("timeout", rig.KickReason(2));

                // a connection that takes the whole first-frame allowance and then sends one oversized frame is simply refused: it does not get to try again for free
                GatewayRig.Raw late = rig.Open(3, "198.51.100.3");
                rig.Clock.Advance(2900);
                var oversized = new byte[SecureChannelProtocol.HelloSize + 1];
                oversized[0] = SecureChannelProtocol.TypeData; // (a frame that starts like a hello or a key query is an older client's and is told to update: finding V3)
                late.Send(oversized);
                Assert.IsTrue(rig.Kicked(3));
            }
        }

        // ================================================================== memory: what a hello flood can make the budget remember
        [Test]
        public void TheHelloBudgetsPerAddressTable_IsBounded_WhateverAddressesAnAttackerInvents()
        {
            var clock = new ManualClock();
            var budget = new HelloBudget(1_000_000, 1_000_000, 2, 0.5, () => clock.NowMs, maxAddresses: 1000);
            var rng = new DeterministicRandom("hello-memory");
            var b = new byte[8];
            for (int i = 0; i < 200_000; i++)
            {
                rng.GetBytes(b);
                budget.TryAcquire(AddressKey.Parse(b[0] + "." + b[1] + "." + b[2] + "." + b[3]).Key + "#" + i, false, false, DefenseLevel.Normal);
                clock.Advance(1);
            }
            object table = typeof(HelloBudget).GetField("perAddress", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(budget);
            int rows = (int)table.GetType().GetProperty("Count").GetValue(table);
            Assert.LessOrEqual(rows, 1000, "two hundred thousand invented addresses left at most the configured number of rows");
            Assert.AreEqual(HelloVerdict.Allow, budget.TryAcquire("honest", false, false, DefenseLevel.Normal), "and a new address is still served");
        }

        // ================================================================== the pump does not hitch a frame
        [Test]
        public void TheGatewaysPump_AppliesABoundedNumberOfFinishedResultsPerCall_TheRestWaitsForTheNextFrame()
        {
            using (var rig = new GatewayRig(null, null, false, true))
            {
                // a burst of finished work larger than the pump's budget: fill the completion list with the cheapest possible work and count what ONE Gateway.Pump() applies
                var queue = new AccountWorkQueue(false, 4, 400, () => rig.Clock.NowMs);
                rig.Ctx.Work = queue;
                int applied = 0;
                for (int i = 0; i < 300; i++)
                    queue.Run(() => 1, r => System.Threading.Interlocked.Increment(ref applied));
                Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => queue.Ready == 300, 10_000), "all finished, none applied: " + queue.Ready);
                Assert.AreEqual(0, System.Threading.Volatile.Read(ref applied));
                rig.Gateway.Pump();
                int after = System.Threading.Volatile.Read(ref applied);
                Assert.AreEqual(AccountWorkQueue.DefaultPumpCompletions, after, "one pump applies at most the budget (the clock is frozen, so the time budget cannot end it earlier)");
                Assert.AreEqual(300 - after, queue.Ready, "the rest waits for the next frame");
                while (queue.Ready > 0)
                    rig.Gateway.Pump();
                Assert.AreEqual(300, System.Threading.Volatile.Read(ref applied));
            }
        }

        // ================================================================== race: many threads, real worker threads
        [Test]
        public void ManyThreadsHammeringOneGateway_WithRealWorkerThreads_NeverThrow_NeverDeadlock_AndEveryCountReturnsToZero()
        {
            foreach (bool cookie in new[] { true, false })
                using (var rig = new GatewayRig(Open, ctx => ctx.Handshake = new HandshakeAdmissionOptions { RequireRetryCookie = cookie }, false, true))
                {
                    var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
                    long nextKey = 0;
                    var opened = new System.Collections.Concurrent.ConcurrentBag<long>();
                    var threads = new List<System.Threading.Thread>();
                    for (int t = 0; t < 6; t++)
                    {
                        int seed = t;
                        var th = new System.Threading.Thread(() =>
                        {
                            var rng = new DeterministicRandom("hammer-" + cookie + "-" + seed);
                            var b = new byte[6];
                            byte[] valid = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("hello-" + seed)).CreateHello();
                            byte[] wrongKey = new SecureInitiator(Curve25519.GenerateKeyPair(new DeterministicRandom("stranger-" + seed)).Public, null, new DeterministicRandom("wrong-" + seed)).CreateHello();
                            try
                            {
                                for (int i = 0; i < 700; i++)
                                {
                                    rng.GetBytes(b);
                                    long key = System.Threading.Interlocked.Increment(ref nextKey);
                                    switch (b[0] % 9)
                                    {
                                        case 0:
                                        case 1:
                                        case 2:
                                            rig.Gateway.OpenClient(key, "10." + b[1] % 6 + "." + b[2] % 40 + "." + b[3] % 200, b[4] % 31 == 0);
                                            opened.Add(key);
                                            rig.Gateway.OnClientFrame(key, valid);
                                            break;
                                        case 3:
                                            rig.Gateway.OpenClient(key, b[1] % 4 == 0 ? "" : "2001:db8:" + b[1] + ":" + b[2] + "::" + b[3], false);
                                            opened.Add(key);
                                            rig.Gateway.OnClientFrame(key, SecureChannelProtocol.BuildCookieHello(new byte[SecureChannelProtocol.CookieSize], b[5] % 2 == 0 ? valid : wrongKey));
                                            break;
                                        case 4:
                                            rig.Gateway.OnClientFrame(System.Math.Max(1, key - b[1]), new byte[new[] { 0, 1, 86, 103, 130, 500, 5000 }[b[2] % 7]]);
                                            break;
                                        case 5:
                                            rig.Gateway.OnClientFrame(System.Math.Max(1, key - b[1]), valid);
                                            break;
                                        case 6:
                                            rig.Gateway.CloseClient(System.Math.Max(1, key - b[1]));
                                            break;
                                        case 7:
                                            rig.Gateway.Pump();
                                            break;
                                        default:
                                            rig.Gateway.SetDefenseLevel((DefenseLevel)(b[1] % 3), "hammer");
                                            break;
                                    }
                                }
                            }
                            catch (Exception e)
                            {
                                errors.Add(e);
                            }
                        });
                        threads.Add(th);
                        th.Start();
                    }
                    foreach (System.Threading.Thread th in threads)
                        Assert.IsTrue(th.Join(120_000), "a thread is stuck: a deadlock between the gateway, the guard and the work queue (cookie " + cookie + ")");
                    Assert.IsEmpty(errors, string.Join("\n", errors.Select(e => e.ToString())));
                    // finished handshakes are applied, then every connection is closed: nothing is left anywhere
                    Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => { rig.Gateway.Pump(); return rig.Ctx.Work.Pending == 0; }, 20_000), "the work queue drained");
                    if (!cookie)
                        Assert.Greater(rig.Metrics.Value("sm_account_hello_total{result=\"accepted\"}"), 0, "the run really did handshakes on the worker threads (with the cookie off a plain hello is enough)");
                    foreach (long key in opened)
                        rig.Gateway.CloseClient(key);
                    rig.Gateway.Pump();
                    Assert.AreEqual(0, rig.Gateway.ClientCount, "every handler is gone (cookie " + cookie + ")");
                    Assert.AreEqual(0, rig.Gateway.Guard.Connections, "and every row of the guard");
                    Assert.AreEqual(0, rig.Gateway.Guard.PreAuthConnections);
                }
        }


        // ================================================================== the pool shared by unreadable addresses has a TOTAL cap too
        [Test]
        public void TheUnknownAddressPool_HasATotalCapAsWellAsAPreAuthCap_AndTheDefenceLevelShrinksBoth()
        {
            // (found by mutation testing: switching the total cap off for unreadable addresses was not noticed by any test, because the pre-authentication cap always bound first)
            var clock = new ManualClock();
            ConnectionGuardOptions Options()
            {
                var o = new ConnectionGuardOptions { MaxConnectionsUnknownAddress = 5, MaxPreAuthUnknownAddress = 3, MaxConnectionsPerIp = 100, MaxPreAuthPerIp = 100 };
                o.ConnectBurstPerAddress = 1e9;
                o.ConnectPerSecondPerAddress = 1e9;
                o.ConnectBurstPerCoarse = 1e9;
                o.ConnectPerSecondPerCoarse = 1e9;
                return o;
            }
            var g = new ConnectionGuard(Options(), () => clock.NowMs);
            for (int i = 0; i < 5; i++)
            {
                Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(i, i % 2 == 0 ? "" : "garbage"), "connection " + i);
                g.OnAuthenticated(i); // authenticated: no longer counted against the pre-authentication cap, but still one of the pool's connections
            }
            Assert.AreEqual(5, g.ConnectionsOf(AddressKey.UnknownKey));
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(100, "not an address"), "five connections are open for everybody whose address cannot be read: the pool is full");
            g.OnDisconnect(0);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(101, ""), "room again");
            // under attack the pool is a quarter of its size: one connection
            var attacked = new ConnectionGuard(Options(), () => clock.NowMs);
            attacked.Defense.Set(DefenseLevel.UnderAttack);
            Assert.AreEqual(GuardVerdict.Allow, attacked.OnConnect(1, ""));
            attacked.OnAuthenticated(1);
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, attacked.OnConnect(2, ""), "a quarter of five, but never less than one");
            // a readable address is not part of the pool and is not affected by it
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(200, "198.51.100.9"));
        }


        // ================================================================== defence level and the hello budget, at the gateway (the wiring: who is trusted, who is shared)
        [Test]
        public void UnderAttack_AnAddressThatLoggedInRecentlyStillGetsHandshakesBeyondTheBudget_AStrangerDoesNot_AndSoDoesTheHostsOwnClient()
        {
            using (var rig = new GatewayRig(Open, null, true, false))
            {
                Assert.IsTrue(rig.Accounts.CreateByOperator("alice", "long-enough-pass").Ok);
                rig.Ctx.Hellos = new HelloBudget(40, 80, 1000, 1000, () => rig.Clock.NowMs); // 80 in a burst; a quarter of that (and of the rate) is the reserve lane
                AccountClient home = rig.Connect(1, "203.0.113.10");
                Assert.IsTrue(home.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, home.Phase, home.Message);
                rig.Gateway.SetDefenseLevel(DefenseLevel.UnderAttack, "a flood of handshakes");
                // a flood of strangers: the quartered budget (80 tokens at four each, minus what alice's own hello took) lets 19 through, then it is spent
                int strangers = 0;
                for (int i = 0; i < 100; i++)
                {
                    AccountClient c = rig.Connect(100 + i, "198.51." + (i % 250) + ".7");
                    if (c.Phase == ClientPhase.Secure)
                        strangers++;
                    rig.Gateway.CloseClient(100 + i);
                }
                Assert.AreEqual(19, strangers, "a quarter of the budget");
                AccountClient another = rig.Connect(300, "198.51.99.99");
                Assert.AreEqual(ClientPhase.Handshaking, another.Phase, "a stranger is told 'busy'");
                StringAssert.Contains("busy", another.Message);
                // alice's home address authenticated an account within the hour: her next handshake uses the reserve lane
                AccountClient again = rig.Connect(2, "203.0.113.10");
                Assert.AreEqual(ClientPhase.Secure, again.Phase, "served beyond the budget: " + again.Message + again.FailureReason);
                Assert.Greater(rig.Metrics.Value("sm_account_hello_total{result=\"busy_global\"}"), 0, "the refusals of the strangers were counted");
                // the hour passes: the address is a stranger like any other
                rig.Clock.Advance(3_600_001);
                rig.Ctx.Hellos = new HelloBudget(40, 80, 1000, 1000, () => rig.Clock.NowMs);
                for (int i = 0; i < 100; i++)
                    rig.Connect(1000 + i, "198.51." + (i % 250) + ".8");   // spend the quartered budget again
                AccountClient forgotten = rig.Connect(3, "203.0.113.10");
                Assert.AreEqual(ClientPhase.Handshaking, forgotten.Phase, "an hour later nobody remembers it: busy like everybody else");
                // the host's own client is never limited
                AccountClient local = rig.Connect(4, "127.0.0.1", true);
                Assert.AreEqual(ClientPhase.Secure, local.Phase);
                // and a connection that merely CLAIMS to be loopback is not the host's client, but the guard treats a loopback address as trusted for this one purpose (a proxy or a tool on the machine)
                AccountClient claim = rig.Connect(5, "127.0.0.1", false);
                Assert.AreEqual(ClientPhase.Secure, claim.Phase, "loopback may use the reserve lane: " + claim.Message + claim.FailureReason);
            }
        }

        [Test]
        public void AnAddressWhereThreeAccountsLoggedIn_IsSharedAndGetsFourTimesTheHelloBudget_AtTheGateway()
        {
            using (var rig = new GatewayRig(Open, null, true, false))
            {
                rig.Ctx.Hellos = new HelloBudget(10_000, 20_000, 2, 0.5, () => rig.Clock.NowMs);
                foreach (string name in new[] { "alice", "bobby", "carol" })
                    Assert.IsTrue(rig.Accounts.CreateByOperator(name, "long-enough-pass").Ok);
                // (verification finding V5: only ESTABLISHED accounts, at least a day old, vouch for an address: a throwaway made a minute ago does not make one "shared")
                rig.Clock.Advance(25L * 3600 * 1000);
                long key = 0;
                int Hellos(string address)
                {
                    int accepted = 0;
                    for (int i = 0; i < 30; i++)
                    {
                        AccountClient c = rig.Connect(++key, address);
                        if (c.Phase == ClientPhase.Secure)
                            accepted++;
                        rig.Gateway.CloseClient(key);
                    }
                    return accepted;
                }
                rig.Clock.Advance(10_000);
                Assert.AreEqual(2, Hellos("203.0.113.30"), "a plain address: burst two");
                // three different accounts log in from one address (a household, a cafe): it becomes shared
                foreach (string name in new[] { "alice", "bobby", "carol" })
                {
                    rig.Clock.Advance(2100);
                    AccountClient c = rig.Connect(++key, "203.0.113.31");
                    Assert.IsTrue(c.Login(name, "long-enough-pass"), name);
                    Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                    rig.Gateway.CloseClient(key);
                    rig.Clock.Advance(1000);
                }
                Assert.IsTrue(rig.Gateway.Guard.IsShared("203.0.113.31"));
                rig.Clock.Advance(10_000);
                Assert.AreEqual(8, Hellos("203.0.113.31"), "a shared address: four times the burst");
            }
        }


        // ================================================================== per-connection handshake limits at their DEFAULTS (found by mutation testing: nothing noticed them being raised a hundredfold)
        [Test]
        public void AConnectionMayAskForFourRetryCookies_TheFifthFirstHelloEndsIt()
        {
            using (var rig = new GatewayRig(Open))
            {
                Assert.AreEqual(4, rig.Gateway.Guard.Options.MaxCookieRequests);
                byte[] hello = Hello("five", rig.Identity.Current.Public);
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.1");
                for (int i = 0; i < 4; i++)
                {
                    raw.Send(hello);
                    Assert.AreEqual(SecureChannelProtocol.TypeCookie, raw.Drain().Single()[0], "first hello " + i);
                    Assert.IsFalse(rig.Kicked(1));
                }
                raw.Send(hello);
                Assert.IsTrue(rig.Kicked(1), "the fifth first hello on one connection: a client asks once, maybe twice");
                Assert.AreEqual(0, raw.Drain().Count, "and it is not answered");
            }
        }

        [Test]
        public void AConnectionMayTryThreeHandshakes_TheFourthEndsIt_AndABusyAnswerIsNotAnAttempt()
        {
            // CHANGED ON PURPOSE (verification finding V4). Only a hello that REACHES elliptic-curve work is an attempt: a "busy" answer (the client was told to retry) and a refusal for a key the server
            // does not hold cost nothing and are not counted. The old test counted busy answers and kicked the honest client that retried as it was told.
            using (var rig = new GatewayRig(Open, null, true, false))
            {
                Assert.AreEqual(3, rig.Gateway.Guard.Options.MaxHandshakeAttempts);
                rig.Ctx.Hellos = new HelloBudget(0.0001, 1, 1000, 1000, () => rig.Clock.NowMs);
                Assert.AreEqual(HelloVerdict.Allow, rig.Ctx.Hellos.TryAcquire("somebody-else", false, false, DefenseLevel.Normal), "the one token is gone: every hello below is told 'busy'");
                byte[] hello = Hello("four", rig.Identity.Current.Public);
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.2");
                raw.FirstHello(hello);
                for (int i = 0; i < 6; i++)
                {
                    raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeBusy }, raw.Drain().Single(), "busy " + i);
                    Assert.IsFalse(rig.Kicked(1), "a client that is told 'busy' again and again is not an attacker (busy answers are not attempts)");
                    rig.Clock.Advance(100);
                }
                // three hellos that DO reach the curve work (the key is held, the tag is wrong) are three attempts: the connection ends with the third
                rig.Ctx.Hellos = new HelloBudget(10_000, 20_000, 1000, 1000, () => rig.Clock.NowMs);
                byte[] tampered = (byte[])hello.Clone();
                tampered[tampered.Length - 1] ^= 1;
                GatewayRig.Raw bad = rig.Open(2, "198.51.100.3");
                bad.FirstHello(tampered);
                for (int i = 0; i < 2; i++)
                {
                    bad.Send(SecureChannelProtocol.BuildCookieHello(bad.Cookie, tampered));
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeReject }, bad.Drain().Single(), "refused after the curve work " + i);
                    Assert.IsFalse(rig.Kicked(2));
                }
                bad.Send(SecureChannelProtocol.BuildCookieHello(bad.Cookie, tampered));
                Assert.IsTrue(rig.Kicked(2), "the third refused handshake ends the connection");
            }
        }

        [Test]
        public void ABanIsNeverLongerThanTheMaximum_WhateverLengthIsConfigured()
        {
            var clock = new ManualClock();
            var g = new ConnectionGuard(new ConnectionGuardOptions { BanMs = 3_600_000, KickScore = 3, BanScore = 6 }, () => clock.NowMs);
            Assert.AreEqual(10 * 60_000, g.Options.MaxBanMs);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(1, "198.51.100.3"));
            g.OnProven(1);
            Assert.AreEqual(GuardVerdict.Ban, g.Strike(1, "abuse", 7));
            clock.Advance(10 * 60_000 - 1);
            Assert.IsTrue(g.Bans.IsBanned("198.51.100.3", out _));
            clock.Advance(2);
            Assert.IsFalse(g.Bans.IsBanned("198.51.100.3", out _), "an hour was configured; ten minutes is the most a ban of an ADDRESS may last (it is somebody else's address too)");
        }


        [Test]
        public void TheRelaysViolations_AddUpToTheKickScoreAtItsDefault_AndAreForgivenWithTime()
        {
            // (found by mutation testing: nothing noticed the default kick score or the default decay being changed)
            using (var rig = new GatewayRig())
            {
                Assert.AreEqual(8.0, rig.Gateway.Guard.Options.KickScore);
                Assert.AreEqual(0.05, rig.Gateway.Guard.Options.StrikeDecayPerSecond);
                rig.Open(1, "198.51.100.1");
                rig.Gateway.Violation(1, "rpc before login", 4.0);
                Assert.IsFalse(rig.Kicked(1), "four points");
                rig.Gateway.Violation(1, "rpc before login", 3.9);
                Assert.IsFalse(rig.Kicked(1), "7.9 points");
                rig.Gateway.Violation(1, "rpc before login", 0.2);
                Assert.IsTrue(rig.Kicked(1), "8.1: the kick score");
                // a strike is forgiven at 0.05 a second: seven points, a minute, and three more is seven again, not ten
                rig.Open(2, "198.51.100.2");
                rig.Gateway.Violation(2, "burst of mistakes", 7.0);
                rig.Clock.Advance(60_000);
                rig.Gateway.Violation(2, "another", 3.0);
                Assert.IsFalse(rig.Kicked(2), "7 - 3 + 3 = 7");
                rig.Gateway.Violation(2, "another", 1.5);
                Assert.IsTrue(rig.Kicked(2), "and 8.5 is over the line");
            }
        }


        // ================================================================== the host's own client at the gateway; the log summary at the pump (both found by mutation testing)
        [Test]
        public void TheHostsOwnClients_AreExemptFromTheGuardsCaps_AtTheGateway_ButAConnectionThatMerelyClaimsLoopbackIsNot()
        {
            // CHANGED ON PURPOSE (verification finding V2): a claim of loopback from a client that is not the host's own is filed in the POOLED limits (a local proxy hides every client), not under the three
            // unauthenticated connections of an ordinary address.
            using (var rig = new GatewayRig())
            {
                for (int i = 0; i < 30; i++)
                {
                    rig.Open(100 + i, "127.0.0.1", true); // the flag: the network library says this is the host's own client
                    Assert.IsFalse(rig.Kicked(100 + i), "local client " + i + " (the caps would have refused all but three)");
                }
                Assert.AreEqual(30, rig.Gateway.Guard.ConnectionsOf(AddressKey.LocalKey));
                // the same address text without the flag: not exempt, held to the pooled limits (the same as for unreadable addresses)
                int pool = new ConnectionGuardOptions().MaxPreAuthUnknownAddress;
                for (int i = 0; i < pool; i++)
                {
                    rig.Open(200 + i, "127.0.0.1", false);
                    Assert.IsFalse(rig.Kicked(200 + i), "claim " + i);
                }
                rig.Open(200 + pool, "127.0.0.1", false);
                Assert.IsFalse(rig.Kicked(200 + pool), "the newcomer replaces the oldest connection of the full pool that has not proven anything");
                Assert.IsTrue(rig.Kicked(200), "'loopback' is one shared pool of " + pool + ", never an exemption: the oldest unproven connection made room");
                Assert.AreEqual(pool, rig.Gateway.Guard.ConnectionsOf(AddressKey.LoopbackKey));
            }
        }

        [Test]
        public void TheGatewaysPump_WritesTheSummaryOfLogLinesLeftOut_OnceAMinuteHasPassed_EvenIfNothingNewHappens()
        {
            using (var rig = new GatewayRig(Open))
            {
                for (int i = 0; i < 2000; i++)
                {
                    rig.Open(i, "10.90.0.1");
                    rig.Gateway.OnClientFrame(i, new byte[9999]); // each is refused for its size: one log line per second per reason, the rest are counted
                }
                int lines = rig.Sink.Snapshot().Count(l => l.Contains("frame of a size the connection's state does not allow"));
                Assert.LessOrEqual(lines, 5);
                Assert.IsFalse(rig.Sink.Snapshot().Any(l => l.Contains("left out of the log")), "no summary yet: a minute has not passed");
                rig.Clock.Advance(61_000);
                rig.Gateway.Pump(); // nothing else happens: the frame pump of the game is what writes the summary
                Assert.IsTrue(rig.Sink.Snapshot().Any(l => l.Contains("left out of the log") && l.Contains("frame_size")), "the summary line says how many were left out");
            }
        }

        // ================================================================== start-up
        [Test]
        public void TheGatewayMeasuresTheHelloCostAtStartUp_NotInsideTheFirstStrangersHello()
        {
            using (var rig = new GatewayRig(null, null, true, false))
            {
                object budget = typeof(AccountHandlerContext).GetField("hellos", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(rig.Ctx);
                Assert.IsNotNull(budget, "the budget exists before any client has connected: the timing of the X25519 multiplications was done when the gateway was made");
                Assert.AreEqual(HelloBudget.FromCost(HelloCostProbe.Cached).PerSecond, rig.Ctx.Hellos.PerSecond, 1e-9, "and it is the one sized from the measured cost");
            }
        }
    }
}
#endif
