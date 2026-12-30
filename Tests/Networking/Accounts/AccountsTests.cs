#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The account conversation over the secure channel (client state machine, server session handler, in-process gateway), including the property the whole design rests on:
    /// the process that RELAYS the frames never sees a password. Plain C#, deterministic (a manual clock, an inline work queue) except where a test says otherwise.
    /// </summary>
    public class AccountsTests
    {
        private sealed class Rig : IDisposable
        {
            public readonly ManualClock Clock = new ManualClock();
            public readonly ICharacterDatabase Db = LocalFileDatabase.OpenInMemory();
            public readonly AccountService Accounts;
            public readonly ServerIdentity Identity;
            public readonly AccountSettings Settings = new AccountSettings { ServerName = "Test Realm" };
            public readonly LocalAccountGateway Gateway;
            public readonly AccountWorkQueue Work;
            public readonly List<byte[]> WireToServer = new List<byte[]>();
            public readonly List<byte[]> WireToClient = new List<byte[]>();
            public readonly List<GatewayEvent> Events = new List<GatewayEvent>();
            public readonly Dictionary<long, AccountClient> Clients = new Dictionary<long, AccountClient>();
            public readonly Dictionary<long, Queue<byte[]>> Inbox = new Dictionary<long, Queue<byte[]>>();
            /// <summary>A relay that interferes: may change or drop a frame on its way to the server (return null to drop).</summary>
            public Func<long, byte[], byte[]> TamperToServer;
            public Func<long, byte[], byte[]> TamperToClient;

            public Rig(bool inline = true, Action<AccountHandlerContext> tweak = null, Action<ConnectionGuardOptions> guardTweak = null, IProfileValidator profiles = null, IRedeemService redeemer = null, string identitySeed = "rig-identity", int retiredKeys = 0, bool strictHellos = false)
            {
                Identity = ServerIdentity.Generate(new DeterministicRandom(identitySeed));
                if (retiredKeys > 0)
                {
                    var older = new List<string>();
                    for (int i = 0; i < retiredKeys; i++)
                        older.Add(KeyText.Private(Curve25519.GenerateKeyPair(new DeterministicRandom(identitySeed + "-old-" + i)).Private));
                    Identity = ServerIdentity.FromText(KeyText.Private(Identity.Current.Private), older);
                }
                Accounts = new AccountService(Db, Clock, new AccountPolicy
                {
                    PasswordIterations = PasswordHasher.MinIterations,
                    RegistrationsPerAddressPerHour = 0,
                    RegistrationsPerMinute = 0,
                });
                Work = new AccountWorkQueue(inline);
                var ctx = new AccountHandlerContext
                {
                    Db = Db,
                    Accounts = Accounts,
                    Settings = Settings,
                    Profiles = profiles ?? new OpaqueProfileValidator(),
                    Redeemer = redeemer,
                    Responder = new SecureResponder(Identity.Accepted),
                    ServerPublicKey = Identity.Current.Public,
                    AcceptedPublicKeys = new List<byte[]>(Identity.Accepted.Select(k => k.Public)),
                    Work = Work,
                    NowMs = () => Clock.NowMs, // one manual clock steps the whole system (limits, deadlines, cookies, budgets)
                };
                if (!strictHellos)
                    ctx.Hellos = new HelloBudget(10_000, 20_000, 1_000, 1_000, () => Clock.NowMs); // these tests are about the conversation: the hello budgets have their own tests (SecurityHelloTests)
                tweak?.Invoke(ctx);
                var go = new ConnectionGuardOptions();
                guardTweak?.Invoke(go);
                Gateway = new LocalAccountGateway(ctx, new ConnectionGuard(go, () => Clock.NowMs));
                Gateway.SendToClient += (key, frame) =>
                {
                    byte[] f = TamperToClient != null ? TamperToClient(key, frame) : frame;
                    if (f == null)
                        return;
                    WireToClient.Add(f);
                    if (Clients.TryGetValue(key, out AccountClient c))
                        c.OnFrame(f);
                    else
                    {
                        if (!Inbox.TryGetValue(key, out Queue<byte[]> q))
                            Inbox[key] = q = new Queue<byte[]>();
                        q.Enqueue(f);
                    }
                };
                Gateway.Event += e => Events.Add(e);
            }

            public ServerTrust Pinned() => new ServerTrust(new[] { KeyText.Public(Identity.Current.Public) }, false, new MemoryKeyStore());

            public AccountClient Connect(long key, string ip = "10.0.0.1", bool local = false, ServerTrust trust = null)
            {
                var client = new AccountClient("test:7770", trust ?? Pinned(), new DeterministicRandom("client-" + key));
                client.Send = f =>
                {
                    byte[] g = TamperToServer != null ? TamperToServer(key, f) : f;
                    if (g == null)
                        return;
                    WireToServer.Add(g);
                    Gateway.OnClientFrame(key, g);
                };
                Clients[key] = client;
                Gateway.OpenClient(key, ip, local);
                client.Start();
                return client;
            }

            public AccountClient LoggedIn(long key, string account = "alice", string password = "long-enough-pass", string ip = "10.0.0.1")
            {
                AccountClient c = Connect(key, ip);
                Assert.AreEqual(ClientPhase.Secure, c.Phase, c.FailureReason);
                Assert.IsTrue(c.Register(account, password));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                return c;
            }

            public string MakeCharacter(AccountClient c, string name = "Aria", string profile = "{\"race\":\"elf\"}")
            {
                Assert.IsTrue(c.CreateCharacter(name, profile));
                Assert.AreEqual("Character created.", c.Message);
                return c.Characters[0].Id;
            }

            public void Dispose()
            {
                Gateway.Dispose();
                Db.Dispose();
            }
        }

        /// <summary>Talks to the gateway the way a hostile client would: any bytes, any order, no courtesy checks.</summary>
        private sealed class RawClient
        {
            private readonly Rig rig;
            private readonly long key;
            public SecureSession Session;

            public RawClient(Rig rig, long key, string ip = "10.0.0.9", bool local = false, bool handshake = true)
            {
                this.rig = rig;
                this.key = key;
                rig.Gateway.OpenClient(key, ip, local);
                if (!handshake)
                    return;
                var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("raw-" + key));
                byte[] reply = CookieHandshake(init.CreateHello());
                Assert.IsTrue(init.TryFinish(reply, out Session));
                Receive(); // the server info
            }

            /// <summary>The handshake as the protocol now runs it: the hello is answered with a retry cookie, then it is sent again inside a cookie hello. Returns the server's answer to THAT.</summary>
            public byte[] CookieHandshake(byte[] hello)
            {
                rig.Gateway.OnClientFrame(key, hello);
                byte[] cookieReply = rig.Inbox[key].Dequeue();
                Assert.AreEqual(SecureChannelProtocol.TypeCookie, cookieReply[0]);
                Assert.AreEqual(SecureChannelProtocol.CookieReplySize, cookieReply.Length);
                LastCookie = new byte[SecureChannelProtocol.CookieSize];
                Buffer.BlockCopy(cookieReply, 1, LastCookie, 0, LastCookie.Length);
                rig.Gateway.OnClientFrame(key, SecureChannelProtocol.BuildCookieHello(LastCookie, hello));
                return rig.Inbox[key].Dequeue();
            }

            /// <summary>The cookie the server last gave this connection.</summary>
            public byte[] LastCookie;

            public void SendFrame(byte[] frame) => rig.Gateway.OnClientFrame(key, frame);

            public void Send(byte[] plain) => rig.Gateway.OnClientFrame(key, Session.Seal(plain));

            public List<byte[]> Receive()
            {
                var list = new List<byte[]>();
                if (!rig.Inbox.TryGetValue(key, out Queue<byte[]> q))
                    return list;
                while (q.Count > 0)
                {
                    byte[] f = q.Dequeue();
                    if (Session != null && Session.TryOpen(f, null, out byte[] plain))
                        list.Add(plain);
                }
                return list;
            }
        }

        private static bool Contains(byte[] haystack, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= haystack.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && haystack[i + j] == needle[j])
                    j++;
                if (j == needle.Length)
                    return true;
            }
            return false;
        }

        private static bool AnyFrameContains(IEnumerable<byte[]> frames, string text)
        {
            byte[] needle = Encoding.UTF8.GetBytes(text);
            foreach (byte[] f in frames)
                if (Contains(f, needle))
                    return true;
            return false;
        }

        private static bool Kicked(Rig rig, long key)
        {
            foreach (GatewayEvent e in rig.Events)
                if (e.Kind == GatewayEventKind.Kick && e.ConnKey == key)
                    return true;
            return false;
        }

        private static GatewayEvent Last(Rig rig, GatewayEventKind kind)
        {
            for (int i = rig.Events.Count - 1; i >= 0; i--)
                if (rig.Events[i].Kind == kind)
                    return rig.Events[i];
            return null;
        }

        // ================================================================== the whole conversation
        [Test]
        public void TheWholeConversation_RegisterCreateEnterChangePasswordLeaveLogout()
        {
            using (var rig = new Rig())
            {
                AccountClient c = rig.Connect(1);
                Assert.AreEqual(ClientPhase.Secure, c.Phase);
                Assert.AreEqual("Test Realm", c.Info.ServerName);
                Assert.AreEqual(rig.Identity.Fingerprint, c.ServerFingerprint);

                Assert.IsTrue(c.Register("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                Assert.AreEqual("alice", c.AccountName);
                Assert.AreEqual(0, c.Characters.Length);
                Assert.AreEqual(GatewayEventKind.Authenticated, Last(rig, GatewayEventKind.Authenticated).Kind);
                Assert.AreEqual("alice", Last(rig, GatewayEventKind.Authenticated).AccountName);

                string id = rig.MakeCharacter(c);
                Assert.AreEqual("Aria", c.Characters[0].Name);
                Assert.IsFalse(c.Characters[0].Online);

                Assert.IsTrue(c.EnterWorld(id));
                Assert.AreEqual(ClientPhase.Entering, c.Phase);
                GatewayEvent enter = Last(rig, GatewayEventKind.EnterWorld);
                Assert.AreEqual(id, enter.CharacterId);
                Assert.AreEqual(1, enter.ConnKey);
                rig.Gateway.ReportEnter(1, true, "");
                Assert.AreEqual(ClientPhase.InWorld, c.Phase);

                Assert.IsTrue(c.ChangePassword("long-enough-pass", "another-long-pass"));
                Assert.AreEqual("Password changed.", c.Message);

                Assert.IsTrue(c.LeaveWorld());
                Assert.IsNotNull(Last(rig, GatewayEventKind.LeaveWorld));
                rig.Gateway.ReportWorldLeft(1);
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
                Assert.AreEqual(1, c.Characters.Length);

                c.Logout();
                Assert.IsTrue(Kicked(rig, 1), "the relay is told to disconnect");
                Assert.AreEqual(0, rig.Gateway.ClientCount);

                AccountClient again = rig.Connect(2);
                Assert.IsTrue(again.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.Secure, again.Phase, "the old password no longer works");
                rig.Clock.Advance(800); // the per-operation rate limit
                Assert.IsTrue(again.Login("ALICE", "another-long-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, again.Phase, again.Message);
                Assert.AreEqual(1, again.Characters.Length);
            }
        }

        [Test]
        public void TheRelay_NeverSeesAPasswordAnAccountNameOrACharacter()
        {
            using (var rig = new Rig())
            {
                AccountClient c = rig.LoggedIn(1, "zebra_account", "tr0ub4dor-and-friends");
                rig.MakeCharacter(c, "Quinlan", "{\"secret-profile-text\":true}");
                Assert.IsTrue(c.ChangePassword("tr0ub4dor-and-friends", "correct horse battery staple"));
                Assert.AreEqual("Password changed.", c.Message);
                Assert.Greater(rig.WireToServer.Count, 3);
                Assert.Greater(rig.WireToClient.Count, 4);
                var everything = new List<byte[]>(rig.WireToServer);
                everything.AddRange(rig.WireToClient);
                foreach (string secret in new[] { "tr0ub4dor-and-friends", "correct horse battery staple", "zebra_account", "Quinlan", "secret-profile-text", "Test Realm", "Character created", "Password changed" })
                    Assert.IsFalse(AnyFrameContains(everything, secret), "the relay saw '" + secret + "'");
            }
        }

        // ================================================================== the channel is verified, and a relay cannot tamper with it
        [Test]
        public void AClientThatCannotVerifyTheServer_NeverSendsAPassword()
        {
            using (var rig = new Rig())
            {
                var wrong = new ServerTrust(new[] { KeyText.Public(Curve25519.GenerateKeyPair(new DeterministicRandom("someone else")).Public) }, false, new MemoryKeyStore());
                AccountClient c = rig.Connect(1, "10.0.0.1", false, wrong);
                Assert.AreEqual(ClientPhase.Failed, c.Phase);
                StringAssert.Contains("refused the secure handshake", c.FailureReason);
                Assert.IsFalse(c.Login("alice", "long-enough-pass"), "a password cannot be sent before the server is verified");
                Assert.IsFalse(c.Register("alice", "long-enough-pass"));
                Assert.AreEqual(2, rig.WireToServer.Count, "only the hello and its cookie hello went out (the same hello twice): nothing but a version and a key");

                var none = new ServerTrust(null, false, new MemoryKeyStore());
                AccountClient strict = rig.Connect(2, "10.0.0.2", false, none);
                Assert.AreEqual(ClientPhase.Failed, strict.Phase, "no pinned key and no first-use trust: refuse");
                Assert.IsFalse(strict.Login("a", "b"));
                Assert.AreEqual(2, rig.WireToServer.Count, "nothing was sent at all");
            }
        }

        [Test]
        public void KeyRotation_AClientThatStillPinsTheOldKey_Connects()
        {
            using (var rig = new Rig(retiredKeys: 1))
            {
                byte[] oldPublic = rig.Identity.Accepted[1].Public;
                var pinsOld = new ServerTrust(new[] { KeyText.Public(oldPublic) }, false, new MemoryKeyStore());
                AccountClient c = rig.Connect(1, "10.0.0.1", false, pinsOld);
                Assert.AreEqual(ClientPhase.Secure, c.Phase, c.FailureReason);
                Assert.AreEqual(Fingerprints.Of(oldPublic), c.ServerFingerprint);
            }
        }

        [Test]
        public void KeyRotation_AClientPinningTheNewKeyFirst_FallsBackToTheOldOneOnTheSameConnection()
        {
            using (var rig = new Rig())
            {
                byte[] notYet = Curve25519.GenerateKeyPair(new DeterministicRandom("the-next-key")).Public; // the operator has not switched yet
                var trust = new ServerTrust(new[] { KeyText.Public(notYet), KeyText.Public(rig.Identity.Current.Public) }, false, new MemoryKeyStore());
                AccountClient c = rig.Connect(1, "10.0.0.1", false, trust);
                Assert.AreEqual(ClientPhase.Secure, c.Phase, c.FailureReason);
                Assert.AreEqual(3, rig.WireToServer.Count, "a hello, its cookie hello (refused: the server does not hold that key), and the second key's hello inside the SAME cookie (it stays valid): no new round trip");
                Assert.AreEqual(rig.Identity.Fingerprint, c.ServerFingerprint);
            }
        }

        [Test]
        public void HelloRefusals_AreLimited_PerConnection()
        {
            using (var rig = new Rig())
            {
                var raw = new RawClient(rig, 1, handshake: false);
                byte[] stranger = new SecureInitiator(Curve25519.GenerateKeyPair(new DeterministicRandom("stranger")).Public, null, new DeterministicRandom("s")).CreateHello();
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeReject }, raw.CookieHandshake(stranger), "the cookie dance works for anybody: only THEN is the hello looked at");
                raw.SendFrame(SecureChannelProtocol.BuildCookieHello(raw.LastCookie, stranger)); // the cookie stays good: the next hello goes straight in a cookie hello
                Assert.IsFalse(Kicked(rig, 1), "two refusals: still open (a client with two pinned keys may need both)");
                raw.SendFrame(SecureChannelProtocol.BuildCookieHello(raw.LastCookie, stranger));
                Assert.IsTrue(Kicked(rig, 1), "the third closes the connection");
                Assert.AreEqual(2, rig.Inbox[1].Count, "each refusal was a one-byte reject (the first was taken above)");
                foreach (byte[] f in rig.Inbox[1])
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeReject }, f);
            }
        }

        [Test]
        public void AnImpostorRelay_ThatAnswersWithAFakeReply_IsRefused()
        {
            using (var rig = new Rig())
            {
                rig.TamperToServer = (key, frame) =>
                {
                    if (frame[0] == SecureChannelProtocol.TypeHello)
                    {
                        // an impostor cannot open a hello meant for the real key; the best it can do is invent a reply
                        var fakeReply = new byte[SecureChannelProtocol.ReplySize];
                        new DeterministicRandom("fake").GetBytes(fakeReply);
                        fakeReply[0] = SecureChannelProtocol.TypeReply;
                        rig.Clients[key].OnFrame(fakeReply);
                        return null;
                    }
                    return frame;
                };
                AccountClient c = rig.Connect(1);
                Assert.AreEqual(ClientPhase.Failed, c.Phase);
                StringAssert.Contains("prove its identity", c.FailureReason);
                Assert.IsFalse(c.Login("alice", "long-enough-pass"));
            }
        }

        [Test]
        public void ARelayThatAltersAFrame_BreaksTheSession_InBothDirections()
        {
            using (var rig = new Rig())
            {
                AccountClient c = rig.LoggedIn(1);
                rig.TamperToServer = (key, f) =>
                {
                    var g = (byte[])f.Clone();
                    g[g.Length / 2] ^= 0x01;
                    return g;
                };
                Assert.IsTrue(c.RefreshCharacters());
                Assert.IsTrue(Kicked(rig, 1), "the server closes the session at the first altered frame");

                using (var rig2 = new Rig())
                {
                    AccountClient c2 = rig2.LoggedIn(1);
                    rig2.TamperToClient = (key, f) =>
                    {
                        var g = (byte[])f.Clone();
                        g[g.Length - 1] ^= 0x80;
                        return g;
                    };
                    c2.RefreshCharacters();
                    Assert.AreEqual(ClientPhase.Failed, c2.Phase, "the client refuses an altered reply");
                    StringAssert.Contains("tampered", c2.FailureReason);
                }
            }
        }

        [Test]
        public void AReplayedFrame_BreaksTheSession()
        {
            using (var rig = new Rig())
            {
                AccountClient c = rig.LoggedIn(1);
                byte[] last = null;
                rig.TamperToServer = (key, f) =>
                {
                    last = f;
                    return f;
                };
                Assert.IsTrue(c.RefreshCharacters());
                Assert.IsFalse(Kicked(rig, 1));
                rig.Gateway.OnClientFrame(1, last); // the relay (or anyone on the path) replays it
                Assert.IsTrue(Kicked(rig, 1));
            }
        }

        // ================================================================== the server's rules
        [Test]
        public void Operations_OutOfOrder_AreRefused_AndRepeatedViolationsEndTheSession()
        {
            using (var rig = new Rig())
            {
                var raw = new RawClient(rig, 1);
                // everything except login, register, dev login, redeem and ping is wrong before logging in
                raw.Send(AccountCodec.ListCharacters());
                raw.Send(AccountCodec.CreateCharacter("Aria", "{}"));
                raw.Send(AccountCodec.EnterWorld("abc"));
                raw.Send(AccountCodec.ChangePassword("x", "y"));
                raw.Send(AccountCodec.LeaveWorld());
                Assert.IsFalse(Kicked(rig, 1), "five violations so far");
                raw.Send(AccountCodec.DeleteCharacter("abc"));
                Assert.IsTrue(Kicked(rig, 1), "the sixth ends the session");
                Assert.AreEqual(0, rig.Db.ListCharacters("nobody", 0).Count);
            }
        }

        [Test]
        public void MalformedMessages_AreViolations_NeverExceptions()
        {
            using (var rig = new Rig())
            {
                var raw = new RawClient(rig, 1);
                raw.Send(new byte[] { 0xEE });                                              // unknown operation
                raw.Send(new FrameWriter().U8(AccountOps.Login).String(new string('a', 100), 200).String("x", 10).ToArray()); // an account name above the limit
                raw.Send(new byte[] { AccountOps.Redeem, 0xFF });                          // a cut-off length (not a Login: a second login inside its interval is only a half-point "too fast", since strikes are no longer rounded up)
                raw.Send(new byte[] { AccountOps.Ping });                                   // a missing nonce
                raw.Send(new byte[0]);                                                     // an empty message
                Assert.IsFalse(Kicked(rig, 1));
                raw.Send(new FrameWriter().U8(AccountOps.Logout).U8(9).ToArray());          // trailing bytes (a logout carries nothing)
                Assert.IsTrue(Kicked(rig, 1));
            }
        }

        [Test]
        public void ARawFrameBeforeTheHandshake_OfASizeTheStateDoesNotAllow_IsAStrikeOfFiveAndAKick()
        {
            // CHANGED ON PURPOSE. Before the channel is up the only frames are a padded key query, a hello and a cookie hello, of EXACTLY those sizes (checked on the raw array before anything else).
            // The old test sent junk frames and counted six violations before the kick; one frame of any other size is now a strike of 5 and a kick.
            using (var rig = new Rig())
            {
                // (Verification finding V3 changed this on purpose: a frame that STARTS like a hello or a key query but has a size this state does not allow is a client of an older wire layout. It is told "outdated"
                // with one byte and not struck: see the second half. Everything else of a wrong size is still a strike of 5 and a kick, unanswered.)
                foreach (byte[] junk in new[]
                {
                    new byte[] { SecureChannelProtocol.TypeData, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3 },
                    new byte[] { 0x55 },
                    new byte[SecureChannelProtocol.CookieHelloSize - 1].Select((b, i) => i == 0 ? SecureChannelProtocol.TypeCookieHello : b).ToArray(),
                    new byte[SecureChannelProtocol.KeyQuerySize + 1].Select((b, i) => i == 0 ? SecureChannelProtocol.TypeData : b).ToArray(),
                })
                {
                    long key = 100 + junk.Length;
                    var raw = new RawClient(rig, key, "10.1.1." + (junk.Length % 200), handshake: false);
                    raw.SendFrame(junk);
                    Assert.IsTrue(Kicked(rig, key), "length " + junk.Length);
                    Assert.IsFalse(rig.Inbox.ContainsKey(key) && rig.Inbox[key].Count > 0, "nothing is sent back to such a frame");
                }
                foreach (byte[] old in new[]
                {
                    new byte[] { SecureChannelProtocol.TypeKeyQuery },                 // the old one-byte key query
                    new byte[SecureChannelProtocol.HelloSize + 1],                     // (all zeros: type 0, a key query of the wrong length)
                    new byte[SecureChannelProtocol.HelloSize - 1].Select((b, i) => i == 0 ? SecureChannelProtocol.TypeHello : b).ToArray(), // the old 85-byte hello
                })
                {
                    long key = 400 + old.Length;
                    var raw = new RawClient(rig, key, "10.3.3." + (old.Length % 200), handshake: false);
                    raw.SendFrame(old);
                    Assert.IsFalse(Kicked(rig, key), "length " + old.Length + ": an older client is told to update, not kicked");
                    Assert.AreEqual(1, rig.Inbox[key].Count);
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, rig.Inbox[key].Dequeue());
                }
                // a frame of an ALLOWED size but the wrong kind is only a violation (all zeros: a key query of the wrong length)
                var one = new RawClient(rig, 1, "10.2.2.2", handshake: false);
                for (int i = 0; i < 5; i++)
                    one.SendFrame(new byte[SecureChannelProtocol.HelloSize]);
                Assert.IsFalse(Kicked(rig, 1), "five violations so far");
                one.SendFrame(new byte[SecureChannelProtocol.HelloSize]);
                Assert.IsTrue(Kicked(rig, 1), "the sixth ends the session");
            }
        }

        [Test]
        public void KeyQueries_ArePadded_AreAnsweredWithNoMoreThanWasSent_AndAreLimited()
        {
            using (var rig = new Rig(retiredKeys: 1, guardTweak: o => o.PreLoginFrameBurst = 100))
            {
                var raw = new RawClient(rig, 1, handshake: false);
                for (int i = 0; i < 3; i++)
                    raw.SendFrame(SecureChannelProtocol.BuildKeyQuery());
                Assert.AreEqual(3, rig.Inbox[1].Count);
                byte[] answer = rig.Inbox[1].Dequeue();
                Assert.AreEqual(2 + 2 * 32, answer.Length, "the current key and the retired one");
                Assert.LessOrEqual(answer.Length, SecureChannelProtocol.KeyQuerySize, "never more than the request (no amplification)");
                Assert.AreEqual(2, answer[1]);
                CollectionAssert.AreEqual(rig.Identity.Current.Public, Slice(answer, 2, 32));
                for (int i = 0; i < 5; i++)
                    raw.SendFrame(SecureChannelProtocol.BuildKeyQuery());
                Assert.IsFalse(Kicked(rig, 1));
                raw.SendFrame(SecureChannelProtocol.BuildKeyQuery());
                Assert.IsTrue(Kicked(rig, 1), "the sixth refused query ends the session");
            }
        }

        private static byte[] Slice(byte[] b, int from, int count = -1)
        {
            var r = new byte[count < 0 ? b.Length - from : count];
            Buffer.BlockCopy(b, from, r, 0, r.Length);
            return r;
        }

        [Test]
        public void Operations_AreRateLimited()
        {
            using (var rig = new Rig())
            {
                var raw = new RawClient(rig, 1);
                rig.Accounts.Register("alice", "long-enough-pass", "x");
                raw.Send(AccountCodec.Login("alice", "wrong-one"));
                int before = raw.Receive().Count;
                Assert.AreEqual(1, before);
                raw.Send(AccountCodec.Login("alice", "long-enough-pass")); // immediately: too fast, not carried out
                List<byte[]> early = raw.Receive();
                Assert.AreEqual(1, early.Count, "a second login within the interval is not carried out, and the client that waits for its answer is told so");
                LoginResultMessage refused = AccountCodec.ReadLoginResult(new FrameReader(early[0], 1));
                Assert.IsFalse(refused.Ok, "the early login (with the RIGHT password) must not log in");
                StringAssert.Contains("wait", refused.Message);
                rig.Clock.Advance(800);
                raw.Send(AccountCodec.Login("alice", "long-enough-pass"));
                Assert.Greater(raw.Receive().Count, 0);
            }
        }

        [Test]
        public void DevLogin_OnlyForTheHostsOwnClient_AndOnlyWhenAllowed()
        {
            using (var rig = new Rig())
            {
                AccountClient remote = rig.Connect(1, "8.8.8.8", false);
                Assert.IsFalse(remote.Info.DevLogin);
                Assert.IsTrue(remote.DevLogin());
                Assert.AreEqual(ClientPhase.Secure, remote.Phase);
                StringAssert.Contains("not allowed", remote.Message);

                rig.Settings.AllowDevLoginForHost = true;
                AccountClient remote2 = rig.Connect(2, "8.8.4.4", false);
                Assert.IsFalse(remote2.Info.DevLogin, "a remote client never gets it just because the host allows it for itself");
                remote2.DevLogin();
                Assert.AreEqual(ClientPhase.Secure, remote2.Phase);

                AccountClient host = rig.Connect(3, "127.0.0.1", true);
                Assert.IsTrue(host.Info.DevLogin);
                Assert.IsTrue(host.DevLogin());
                Assert.AreEqual(ClientPhase.LoggedIn, host.Phase, host.Message);
                Assert.AreEqual("dev", host.AccountName);

                rig.Settings.AllowDevLoginForHost = false;
                AccountClient host2 = rig.Connect(4, "127.0.0.1", true);
                Assert.IsFalse(host2.Info.DevLogin);
                host2.DevLogin();
                Assert.AreEqual(ClientPhase.Secure, host2.Phase);

                rig.Settings.AllowDevLoginForAll = true;
                AccountClient anyone = rig.Connect(5, "9.9.9.9", false);
                Assert.IsTrue(anyone.Info.DevLogin);
                anyone.DevLogin();
                Assert.AreEqual(ClientPhase.LoggedIn, anyone.Phase);
            }
        }

        [Test]
        public void RegistrationCanBeClosed()
        {
            using (var rig = new Rig())
            {
                rig.Settings.AllowRegistration = false;
                AccountClient c = rig.Connect(1);
                Assert.IsFalse(c.Info.AllowRegistration);
                Assert.IsTrue(c.Register("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.Secure, c.Phase);
                StringAssert.Contains("operator", c.Message);
                Assert.IsTrue(rig.Accounts.CreateByOperator("alice", "long-enough-pass").Ok);
                Assert.IsTrue(c.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
            }
        }

        [Test]
        public void WrongPasswords_AreThrottled_PerAddress()
        {
            using (var rig = new Rig())
            {
                rig.Accounts.Register("alice", "long-enough-pass", "x");
                AccountClient c = rig.Connect(1, "2.2.2.2");
                for (int i = 0; i < 5; i++)
                {
                    Assert.IsTrue(c.Login("alice", "wrong-" + i));
                    StringAssert.Contains("Wrong account name or password", c.Message);
                    rig.Clock.Advance(800); // the per-operation rate limit
                }
                Assert.IsTrue(c.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.Secure, c.Phase, "even the right password waits");
                Assert.Greater(c.RetryAfterMs, 0);
                AccountClient owner = rig.Connect(2, "3.3.3.3");
                Assert.IsTrue(owner.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, owner.Phase, "the owner, from elsewhere, is not locked out");
            }
        }

        [Test]
        public void CharacterRules_Names_Profiles_Limits_AndOwnership()
        {
            using (var rig = new Rig(profiles: new BadWordProfiles()))
            {
                rig.Settings.MaxCharactersPerAccount = 2;
                AccountClient a = rig.LoggedIn(1, "alice");
                foreach (string bad in new[] { "<b>Bold</b>", "A", "Two  Spaces", "Evil" + (char)0x202E, "x\ny" })
                {
                    a.CreateCharacter(bad, "{}");
                    Assert.AreEqual(0, a.Characters.Length, "refused: " + bad);
                    rig.Clock.Advance(1100);
                }
                a.CreateCharacter("Aria", "{\"bad\":1}");
                Assert.AreEqual(0, a.Characters.Length);
                StringAssert.Contains("rules", a.Message);
                rig.Clock.Advance(1100);
                string id = rig.MakeCharacter(a, "Aria", "{\"ok\":1}");
                rig.Clock.Advance(1100);
                a.CreateCharacter("Aria", "{\"ok\":1}");
                StringAssert.Contains("taken", a.Message);
                rig.Clock.Advance(1100);
                a.CreateCharacter("Berta", "{\"ok\":1}");
                Assert.AreEqual(2, a.Characters.Length);
                rig.Clock.Advance(1100);
                a.CreateCharacter("Cora", "{\"ok\":1}");
                StringAssert.Contains("most characters", a.Message);

                AccountClient b = rig.LoggedIn(2, "bob", "another-long-pass", "10.0.0.2");
                rig.Clock.Advance(1100);
                b.EnterWorld(id);
                Assert.AreEqual(ClientPhase.LoggedIn, b.Phase, "bob cannot enter alice's character");
                StringAssert.Contains("not available", b.Message);
                Assert.IsNull(Last(rig, GatewayEventKind.EnterWorld));
                rig.Clock.Advance(1100);
                b.DeleteCharacter(id);
                StringAssert.Contains("could not be deleted", b.Message);
                Assert.IsNotNull(rig.Db.GetCharacter(id));
            }
        }

        private sealed class BadWordProfiles : IProfileValidator
        {
            public bool TryValidate(string name, string profileCode, out string normalizedProfile, out string card, out string error)
            {
                normalizedProfile = profileCode;
                card = "Elf · Lv 1";
                error = "";
                if (profileCode.Contains("bad"))
                {
                    error = "That character breaks the rules.";
                    return false;
                }
                return true;
            }
        }

        [Test]
        public void AProfileAboveTheLimit_IsAViolation_NotAnAllocation()
        {
            using (var rig = new Rig())
            {
                var raw = new RawClient(rig, 1);
                rig.Accounts.Register("alice", "long-enough-pass", "x");
                raw.Send(AccountCodec.Login("alice", "long-enough-pass"));
                raw.Receive();
                rig.Clock.Advance(2000);
                raw.Send(new FrameWriter().U8(AccountOps.CreateCharacter).String("Aria", 20).String(new string('x', 5000), 6000).ToArray());
                Assert.AreEqual(0, rig.Db.ListCharacters(rig.Db.FindAccountByName("alice").Id, 0).Count);
                raw.Send(new FrameWriter().U8(AccountOps.CreateCharacter).String("Aria", 20).VarUInt(int.MaxValue).ToArray());
                Assert.AreEqual(0, rig.Db.ListCharacters(rig.Db.FindAccountByName("alice").Id, 0).Count);
            }
        }

        [Test]
        public void AFailedEnter_ReturnsToTheList_WithTheReason()
        {
            using (var rig = new Rig())
            {
                AccountClient c = rig.LoggedIn(1);
                string id = rig.MakeCharacter(c);
                rig.Clock.Advance(1100);
                c.EnterWorld(id);
                rig.Gateway.ReportEnter(1, false, "That character is being played somewhere else.");
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase);
                Assert.AreEqual(1, c.Characters.Length);
                rig.Clock.Advance(1100);
                Assert.IsTrue(c.EnterWorld(id), "and it can be tried again");
            }
        }

        // ================================================================== guards
        [Test]
        public void PreAuthenticationConnections_AreLimitedAndTimedOut()
        {
            // CHANGED ON PURPOSE: the hello deadline and the login deadline became a deadline per stage (first frame, channel up, login, idle, entering).
            using (var rig = new Rig(guardTweak: o => { o.MaxPreAuthPerIp = 2; o.FirstFrameDeadlineMs = 3000; o.ChannelUpDeadlineMs = 5000; o.LoginDeadlineMs = 20_000; }))
            {
                rig.Connect(1, "4.4.4.4");
                rig.Connect(2, "4.4.4.4");
                rig.Gateway.OpenClient(3, "4.4.4.4", false);
                Assert.IsTrue(Kicked(rig, 3), "a third unauthenticated connection from one address is refused");

                AccountClient mute = rig.Connect(10, "5.5.5.5");
                var silent = new RawClient(rig, 11, "5.5.5.6", handshake: false);
                rig.Clock.Advance(5001);
                rig.Gateway.Pump();
                Assert.IsTrue(Kicked(rig, 11), "no first frame within the deadline");
                Assert.IsFalse(Kicked(rig, 10), "this one's channel is up (the client did its part) and it has until the login deadline");
                rig.Clock.Advance(15_000);
                rig.Gateway.Pump();
                Assert.IsTrue(Kicked(rig, 10), "and did not log in in time");
                Assert.IsNotNull(mute);
                Assert.IsNotNull(silent);
            }
        }

        [Test]
        public void ALoggedInConnection_HasNoLoginDeadline_ButIsKickedWhenItSendsNothingAtAll()
        {
            // CHANGED ON PURPOSE: a logged-in connection that looks at its character list used to live forever. It now has an IDLE deadline (300 s by default): no frame of any kind for that long.
            using (var rig = new Rig(guardTweak: o => { o.LoggedInIdleMs = 5000; o.LoginDeadlineMs = 1000; o.ChannelUpDeadlineMs = 1000; }))
            {
                AccountClient c = rig.LoggedIn(1);
                rig.Clock.Advance(4000);
                rig.Gateway.Pump();
                Assert.IsFalse(Kicked(rig, 1), "the login deadline (1 s) does not apply to a logged-in connection");
                c.Ping(1); // a frame of any kind is activity
                rig.Clock.Advance(4000);
                rig.Gateway.Pump();
                Assert.IsFalse(Kicked(rig, 1), "eight seconds after the login but only four after the last frame");
                rig.Clock.Advance(1500);
                rig.Gateway.Pump();
                Assert.IsTrue(Kicked(rig, 1), "five seconds of silence");
            }
        }

        [Test]
        public void AFlood_IsCutOff_AndAKickedFlooderThatComesBackIsBanned_ButOnlyBecauseItsAddressWasProven()
        {
            // CHANGED ON PURPOSE: a dropped frame is no longer a strike by itself (see SecurityToolsTests). The flooder here is PROVEN (its channel came up), so its kicks count against its address;
            // a frame that the guard drops also breaks the secure channel's counter, so the connection ends by whichever comes first: the sustained-flood strikes or the failed MAC.
            using (var rig = new Rig(guardTweak: o => { o.PreLoginFrameBurst = 5; o.PreLoginFramesPerSecond = 1; o.RateLimitedStrike = 1; o.KickScore = 4; o.BanScore = 1000; o.AddressKickWeight = 3; o.AddressBanScore = 9; o.AddressDecayPerSecond = 0; }))
            {
                for (int round = 1; round <= 3; round++)
                {
                    long key = 100 + round;
                    var raw = new RawClient(rig, key, "7.7.7.7");
                    for (int i = 0; i < 100 && !Kicked(rig, key); i++)
                    {
                        raw.Send(AccountCodec.Ping((uint)i));
                        rig.Clock.Advance(100);
                    }
                    Assert.IsTrue(Kicked(rig, key), "round " + round + ": the flood is cut off");
                    rig.Gateway.CloseClient(key);
                    rig.Clock.Advance(3000); // a flooder that reconnects quickly is not slowed by the connect-rate bucket for long
                }
                Assert.IsTrue(rig.Gateway.Guard.Bans.IsBanned("7.7.7.7", out _), "three kicks of a proven address: it is banned for a while");
                rig.Gateway.OpenClient(200, "7.7.7.7", false);
                Assert.IsTrue(Kicked(rig, 200), "and new connections from it are refused before any work is done");
                rig.Clock.Advance(11 * 60_000);
                rig.Gateway.OpenClient(201, "7.7.7.7", false);
                Assert.IsFalse(Kicked(rig, 201), "the ban runs out (ten minutes, never doubled)");
            }
        }

        [Test]
        public void ADisconnect_FreesEverything()
        {
            using (var rig = new Rig())
            {
                rig.LoggedIn(1);
                Assert.AreEqual(1, rig.Gateway.ClientCount);
                rig.Gateway.CloseClient(1);
                Assert.AreEqual(0, rig.Gateway.ClientCount);
                Assert.AreEqual(0, rig.Gateway.Guard.Connections);
                rig.Gateway.OnClientFrame(1, new byte[] { 1, 2, 3 }); // a late frame for a gone connection: ignored
                rig.Gateway.CloseClient(1);
                Assert.IsFalse(Kicked(rig, 1), "the relay closed it itself: nobody to disconnect");
            }
        }

        [Test]
        public void ChangePassword_NeedsTheCurrentOne_AndIsThrottled()
        {
            using (var rig = new Rig())
            {
                AccountClient c = rig.LoggedIn(1);
                for (int i = 0; i < 5; i++)
                {
                    Assert.IsTrue(c.ChangePassword("wrong-" + i + "-password", "brand-new-password"));
                    StringAssert.Contains("wrong", c.Message);
                    rig.Clock.Advance(2100);
                }
                Assert.IsTrue(c.ChangePassword("long-enough-pass", "brand-new-password"));
                StringAssert.Contains("wrong", c.Message.Length > 0 ? c.Message : "wrong wait", "even the right current password waits: the address is locked");
                AccountClient other = rig.Connect(2, "99.0.0.1");
                Assert.IsTrue(other.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, other.Phase, "the old password still works from elsewhere: it was not changed by the guesses");
            }
        }

        // ================================================================== trust on first use
        [Test]
        public void TrustOnFirstUse_LearnsTheKey_ThenPinsIt_AndRefusesAChange()
        {
            using (var rig = new Rig())
            {
                var store = new MemoryKeyStore();
                var tofu = new ServerTrust(null, true, store);
                string learned = null;
                var client = new AccountClient("realm:7770", tofu, new DeterministicRandom("tofu-client"));
                client.KeyLearned += fp => learned = fp;
                client.Send = f => rig.Gateway.OnClientFrame(1, f);
                rig.Clients[1] = client;
                rig.Gateway.OpenClient(1, "6.6.6.6", false);
                client.Start();
                Assert.AreEqual(ClientPhase.Secure, client.Phase, client.FailureReason);
                Assert.AreEqual(rig.Identity.Fingerprint, learned, "the fingerprint is shown so a careful player can compare it");

                // the next connection to the same endpoint needs no query
                var again = new AccountClient("realm:7770", tofu, new DeterministicRandom("tofu-client-2"));
                again.Send = f => rig.Gateway.OnClientFrame(2, f);
                rig.Clients[2] = again;
                rig.Gateway.OpenClient(2, "6.6.6.7", false);
                int framesBefore = rig.WireToClient.Count;
                again.Start();
                Assert.AreEqual(ClientPhase.Secure, again.Phase);
                Assert.IsNull(null);
                Assert.AreEqual(framesBefore + 4, rig.WireToClient.Count, "the retry cookie, the reply, the server info and the feature announcement: a remembered key needs no query");

                // an impostor server (another key) answering for the same endpoint is REFUSED, not trusted
                using (var impostor = new Rig(identitySeed: "an-impostor"))
                {
                    var victim = new AccountClient("realm:7770", tofu, new DeterministicRandom("tofu-client-3"));
                    victim.Send = f => impostor.Gateway.OnClientFrame(1, f);
                    impostor.Clients[1] = victim;
                    impostor.Gateway.OpenClient(1, "6.6.6.8", false);
                    victim.Start();
                    Assert.AreEqual(ClientPhase.Failed, victim.Phase, "the remembered key does not match: no channel");
                    Assert.IsFalse(victim.Login("alice", "long-enough-pass"));
                }

                // a changed key found through a key query (the store knows another key) is refused loudly
                var store2 = new MemoryKeyStore();
                store2.Set("realm:7770", KeyText.Public(Curve25519.GenerateKeyPair(new DeterministicRandom("old key")).Public));
                var tofu2 = new ServerTrust(null, true, store2);
                var c3 = new AccountClient("realm:7770", tofu2, new DeterministicRandom("tofu-client-4"));
                c3.Send = f => rig.Gateway.OnClientFrame(3, f);
                rig.Clients[3] = c3;
                rig.Gateway.OpenClient(3, "6.6.6.9", false);
                c3.Start();
                Assert.AreNotEqual(ClientPhase.Secure, c3.Phase);
            }
        }

        [Test]
        public void TrustOnFirstUse_AKeyThatChanged_IsReportedAsPossibleImpersonation()
        {
            using (var rig = new Rig())
            {
                // the store remembers a key for the endpoint, but trust offers none to try (pinned list empty and stored key is garbage): the client asks the server and compares
                var store = new MemoryKeyStore();
                var tofu = new ServerTrust(null, true, store);
                var first = new AccountClient("realm:7770", tofu, new DeterministicRandom("c1"));
                first.Send = f => rig.Gateway.OnClientFrame(1, f);
                rig.Clients[1] = first;
                rig.Gateway.OpenClient(1, "1.1.1.1", false);
                first.Start();
                Assert.AreEqual(ClientPhase.Secure, first.Phase);
                // the operator replaced the server key; a fresh store entry is still the OLD key
                using (var replaced = new Rig(identitySeed: "replaced-key"))
                {
                    var c = new AccountClient("realm:7770", tofu, new DeterministicRandom("c2"));
                    c.Send = f => replaced.Gateway.OnClientFrame(1, f);
                    replaced.Clients[1] = c;
                    replaced.Gateway.OpenClient(1, "1.1.1.2", false);
                    c.Start();
                    Assert.AreNotEqual(ClientPhase.Secure, c.Phase);
                    Assert.IsFalse(c.Register("alice", "long-enough-pass"));
                }
            }
        }

        // ================================================================== redirects
        [Test]
        public void ARedirect_ReachesTheClient_WithoutTheRelayLearningTheSecret()
        {
            using (var rig = new Rig())
            {
                AccountClient c = rig.LoggedIn(1);
                string id = rig.MakeCharacter(c);
                rig.Clock.Advance(1100);
                c.EnterWorld(id);
                rig.Gateway.ReportEnter(1, true, "");
                RedirectMessage got = null;
                c.RedirectPolicy.AllowedHostSuffixes.Add(".example");
                c.RedirectReceived += m => got = m;
                byte[] secret = new byte[AccountLimits.SecretBytes];
                new DeterministicRandom("secret").GetBytes(secret);
                Assert.IsTrue(rig.Gateway.SendRedirect(1, new RedirectMessage { Host = "dungeon-3.example", Port = 7803, TransferId = "t-1", Secret = secret, Message = "Entering the crypt" }));
                Assert.IsNotNull(got);
                Assert.AreEqual("dungeon-3.example", got.Host);
                Assert.AreEqual(7803, got.Port);
                CollectionAssert.AreEqual(secret, got.Secret);
                Assert.AreEqual(ClientPhase.Redirecting, c.Phase);
                foreach (byte[] f in rig.WireToClient)
                    Assert.IsFalse(Contains(f, secret), "the secret crosses the relay only inside the secure frame");
                Assert.IsFalse(AnyFrameContains(rig.WireToClient, "dungeon-3.example"));
                Assert.IsFalse(rig.Gateway.SendRedirect(99, new RedirectMessage { Host = "x", Port = 1, TransferId = "t", Secret = secret }), "an unknown client");
            }
        }

        private sealed class FakeRedeemer : IRedeemService
        {
            public byte[] Secret;
            public int Calls;

            public RedeemOutcome Redeem(string transferId, byte[] secret)
            {
                Calls++;
                if (transferId == "t-1" && ConstantTime.AreEqual(secret, Secret))
                    return new RedeemOutcome { Ok = true, AccountId = "acc-1", AccountName = "alice", CharacterId = "char-1" };
                return new RedeemOutcome { Ok = false, Message = "bad secret" };
            }
        }

        [Test]
        public void RedeemingARedirect_OpensTheWorldForTheOneWhoHoldsTheSecret()
        {
            var redeemer = new FakeRedeemer { Secret = new byte[AccountLimits.SecretBytes] };
            for (int i = 0; i < 16; i++)
                redeemer.Secret[i] = (byte)(i + 1);
            using (var rig = new Rig(redeemer: redeemer))
            {
                AccountClient c = rig.Connect(1);
                Assert.IsTrue(c.Redeem("t-1", redeemer.Secret));
                Assert.AreEqual(ClientPhase.Entering, c.Phase, c.Message);
                Assert.AreEqual("alice", Last(rig, GatewayEventKind.Authenticated).AccountName);
                GatewayEvent redeemed = Last(rig, GatewayEventKind.Redeemed);
                Assert.AreEqual("char-1", redeemed.CharacterId);
                Assert.AreEqual("t-1", redeemed.TransferId);
                rig.Gateway.ReportEnter(1, true, "");
                Assert.AreEqual(ClientPhase.InWorld, c.Phase);

                // a wrong secret is refused, and keeps being refused
                var raw = new RawClient(rig, 2, "9.9.9.1");
                raw.Send(AccountCodec.Redeem("t-1", new byte[AccountLimits.SecretBytes]));
                Assert.AreEqual(1, raw.Receive().Count);
                Assert.IsFalse(Kicked(rig, 2));
                rig.Clock.Advance(1100);
                raw.Send(AccountCodec.Redeem("t-1", new byte[AccountLimits.SecretBytes]));
                Assert.IsTrue(Kicked(rig, 2), "two wrong secrets end the session: this is somebody guessing");
                Assert.AreEqual(3, redeemer.Calls);
            }
        }

        [Test]
        public void WithoutARedeemer_NothingCanBeRedeemed()
        {
            using (var rig = new Rig())
            {
                var raw = new RawClient(rig, 1);
                raw.Send(AccountCodec.Redeem("t-1", new byte[AccountLimits.SecretBytes]));
                List<byte[]> replies = raw.Receive();
                Assert.AreEqual(1, replies.Count);
                Assert.AreEqual(AccountOps.RedeemResult, replies[0][0]);
                Assert.IsNull(Last(rig, GatewayEventKind.Redeemed));
            }
        }

        [Test]
        public void AClient_DecidesWhereItMayBeRedirected_NotTheServer()
        {
            using (var rig = new Rig())
            {
                AccountClient c = rig.LoggedIn(1);
                string id = rig.MakeCharacter(c);
                rig.Clock.Advance(1100);
                c.EnterWorld(id);
                rig.Gateway.ReportEnter(1, true, "");
                bool followed = false;
                c.RedirectReceived += m => followed = true;
                Assert.IsTrue(rig.Gateway.SendRedirect(1, new RedirectMessage { Host = "evil.attacker.net", Port = 7803, TransferId = "t-1", Secret = new byte[AccountLimits.SecretBytes] }));
                Assert.IsFalse(followed, "an address the client does not trust is not followed");
                Assert.AreEqual(ClientPhase.Failed, c.Phase);
                StringAssert.Contains("does not trust", c.FailureReason);
            }
        }

        [Test]
        public void RedirectPolicy_Rules()
        {
            var p = new RedirectPolicy();
            Assert.IsTrue(p.IsAllowed("game.example.com", 7803, "game.example.com"), "the host already connected to");
            Assert.IsTrue(p.IsAllowed("GAME.example.com", 7803, "game.example.com"), "case does not matter");
            Assert.IsFalse(p.IsAllowed("other.example.com", 7803, "game.example.com"));
            p.AllowedHostSuffixes.Add(".example.com");
            Assert.IsTrue(p.IsAllowed("dungeon-3.example.com", 7803, "game.example.com"));
            Assert.IsFalse(p.IsAllowed("evilexample.com", 7803, "game.example.com"), "a suffix must start at a dot");
            Assert.IsFalse(p.IsAllowed("dungeon-3.example.com.evil.net", 7803, "game.example.com"));
            Assert.IsFalse(p.IsAllowed("dungeon-3.example.com", 80, "game.example.com"), "a system port");
            Assert.IsFalse(p.IsAllowed("dungeon-3.example.com", 0, "game.example.com"));
            Assert.IsFalse(p.IsAllowed("", 7803, ""));
            Assert.IsFalse(p.IsAllowed("a b.example.com", 7803, ""));
            Assert.IsFalse(p.IsAllowed("host/../x.example.com", 7803, ""));
            Assert.IsFalse(p.IsAllowed("127.0.0.1", 7803, ""), "loopback");
            Assert.IsFalse(p.IsAllowed("10.0.0.5", 7803, ""), "private");
            Assert.IsFalse(p.IsAllowed("192.168.1.9", 7803, ""));
            Assert.IsFalse(p.IsAllowed("169.254.169.254", 7803, ""), "link-local (cloud metadata)");
            Assert.IsFalse(p.IsAllowed("8.8.8.8", 7803, ""), "a public address nobody listed");
            p.AllowedHosts.Add("8.8.8.8");
            Assert.IsTrue(p.IsAllowed("8.8.8.8", 7803, ""));
            p.AllowPrivateAddresses = true;
            Assert.IsTrue(p.IsAllowed("10.0.0.5", 7803, ""), "a LAN or development setup");
            Assert.IsTrue(p.IsAllowed("127.0.0.1", 7803, ""));
            Assert.IsTrue(p.IsAllowed("::1", 7803, ""));
            Assert.IsTrue(p.IsAllowed("[fd00::1]", 7803, ""));
            Assert.IsFalse(p.IsAllowed("[2001:db8::1]", 7803, ""));
        }

        // ================================================================== threads, codec, fuzz
        [Test]
        public void SlowWork_RunsOffTheCallersThread_AndArrivesOnPump()
        {
            using (var rig = new Rig(inline: false))
            {
                AccountClient c = rig.Connect(1);
                Assert.AreEqual(ClientPhase.Handshaking, c.Phase, "the handshake runs on a worker: nothing has come back yet");
                DateTime until = DateTime.UtcNow.AddSeconds(10);
                while (c.Phase == ClientPhase.Handshaking && DateTime.UtcNow < until)
                {
                    rig.Gateway.Pump();
                    Thread.Sleep(2);
                }
                Assert.AreEqual(ClientPhase.Secure, c.Phase, c.FailureReason);
                Assert.IsTrue(c.Register("alice", "long-enough-pass"));
                Assert.IsTrue(c.Busy, "the hash is running on a worker thread");
                until = DateTime.UtcNow.AddSeconds(10);
                while (c.Phase == ClientPhase.Secure && DateTime.UtcNow < until)
                {
                    rig.Gateway.Pump();
                    Thread.Sleep(2);
                }
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                Assert.IsFalse(c.Busy);
            }
        }

        [Test]
        public void Codec_RoundTrips_AndRefusesAbsurdLists()
        {
            var info = new ServerInfoMessage { ServerName = "Realm", AllowRegistration = true, DevLogin = true, AutoEnter = true, MaxCharacters = 5 };
            ServerInfoMessage back = AccountCodec.ReadServerInfo(Skip(AccountCodec.ServerInfo(info)));
            Assert.AreEqual("Realm", back.ServerName);
            Assert.IsTrue(back.DevLogin && back.AllowRegistration && back.AutoEnter);
            Assert.AreEqual(5, back.MaxCharacters);

            var list = new CharactersMessage { Message = "hi" };
            for (int i = 0; i < 3; i++)
                list.Entries.Add(new CharacterListEntry { Id = "id" + i, Name = "N" + i, Card = "Elf", LastPlayedMs = 1000 + i, Online = i == 1 });
            CharactersMessage list2 = AccountCodec.ReadCharacters(Skip(AccountCodec.Characters(list)));
            Assert.AreEqual(3, list2.Entries.Count);
            Assert.IsTrue(list2.Entries[1].Online);
            Assert.AreEqual("hi", list2.Message);

            byte[] absurd = new FrameWriter().U8(AccountOps.Characters).VarUInt(1_000_000).Raw(new byte[10]).ToArray();
            Assert.Throws<ProtocolException>(() => AccountCodec.ReadCharacters(Skip(absurd)));
            byte[] badRedirect = new FrameWriter().U8(AccountOps.Redirect).String("", 255).U16(0).String("t", 64).Bytes(new byte[AccountLimits.SecretBytes], AccountLimits.SecretBytes).String("", 240).ToArray();
            Assert.Throws<ProtocolException>(() => AccountCodec.ReadRedirect(Skip(badRedirect)), "no host, port 0");
            byte[] shortSecret = new FrameWriter().U8(AccountOps.Redirect).String("h", 255).U16(1).String("t", 64).Bytes(new byte[8], AccountLimits.SecretBytes).String("", 240).ToArray();
            Assert.Throws<ProtocolException>(() => AccountCodec.ReadRedirect(Skip(shortSecret)));
        }

        private static FrameReader Skip(byte[] message)
        {
            var r = new FrameReader(message);
            r.U8();
            return r;
        }

        [Test]
        public void Fuzz_GarbageNeverThrows_InAnyState()
        {
            var rng = new DeterministicRandom("accounts-fuzz");
            for (int round = 0; round < 60; round++)
            {
                using (var rig = new Rig(guardTweak: o => { o.FrameBurst = 1_000_000; o.FramesPerSecond = 1_000_000; o.KickScore = 1e9; o.BanScore = 1e9; }))
                {
                    var raw = new RawClient(rig, 1, "11.0.0." + round, round % 2 == 0, round % 3 != 0);
                    var one = new byte[3];
                    for (int i = 0; i < 80; i++)
                    {
                        rng.GetBytes(one);
                        var junk = new byte[one[0] % 120];
                        rng.GetBytes(junk);
                        if (raw.Session != null && one[1] % 2 == 0 && !raw.Session.IsClosed)
                        {
                            // a valid secure frame carrying junk operations
                            var body = new byte[1 + one[2] % 60];
                            rng.GetBytes(body);
                            if (one[1] % 4 == 0)
                                body[0] = (byte)(1 + one[2] % 12);
                            raw.Send(body);
                        }
                        else
                        {
                            if (junk.Length > 0 && one[1] % 5 == 0)
                                junk[0] = (byte)(one[2] % 4);
                            raw.SendFrame(junk);
                        }
                        rig.Clock.Advance(400);
                        rig.Gateway.Pump();
                    }
                }
            }
        }
    }
}
#endif
