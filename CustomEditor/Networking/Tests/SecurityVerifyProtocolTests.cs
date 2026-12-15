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
    /// Adversarial verification of the pre-authentication transport (hello v2, retry cookie, hello budget, version byte, frame caps, address identity). Every test here is a way to break a claim the
    /// implementation (or its documentation) makes. Tests whose name starts with <c>Verify_Defect_</c> FAIL today and each one demonstrates a reproducible problem; the others pass and pin a
    /// property that was attacked and held. Plain C#, one manual clock, no sleeps.
    /// </summary>
    public class SecurityVerifyProtocolTests
    {
        private static byte[] Hello(string seed, byte[] serverPublic) => new SecureInitiator(serverPublic, null, new DeterministicRandom(seed)).CreateHello();

        // ================================================================== frame by frame: bit flips, truncation, extension, reorder, reflection, replay (server side)
        /// <summary>
        /// A first hello and a cookie hello, mutated one bit at a time in EVERY byte: no mutation ever produces a session, no reply is larger than its request, and a mutated cookie hello costs at most ONE
        /// elliptic-curve operation (the hello the cookie carried was never valid, so the server stops at the first MAC).
        /// </summary>
        [Test]
        public void Verify_EveryBitFlip_OfAFirstHelloAndACookieHello_IsHarmless_AndNeverMakesASession()
        {
            using (var rig = new GatewayRig(Open))
            {
                byte[] good = Hello("flip", rig.Identity.Current.Public);
                long key = 0;
                int sessions = 0;
                void Drive(long k, string address, byte[] frameToSend, byte[] cookieSource, string what)
                {
                    GatewayRig.Raw raw = rig.Open(k, address);
                    if (cookieSource != null)
                        raw.FirstHello(cookieSource);
                    long before = rig.Ctx.HandshakeGate.Completed;
                    raw.Send(frameToSend);
                    foreach (byte[] r in raw.Drain())
                    {
                        Assert.LessOrEqual(r.Length, frameToSend.Length, what + ": reply " + r.Length + " to a request of " + frameToSend.Length);
                        if (r.Length == SecureChannelProtocol.ReplySize && r[0] == SecureChannelProtocol.TypeReply)
                            sessions++;
                    }
                    Assert.LessOrEqual(rig.Ctx.HandshakeGate.Completed - before, 1, what + ": at most one handshake slot, so one elliptic-curve operation");
                    rig.Gateway.CloseClient(k);
                }
                // flips of the first hello: the answer is a cookie, "outdated" or a violation: never a handshake
                for (int i = 0; i < good.Length; i++)
                {
                    var bad = (byte[])good.Clone();
                    bad[i] ^= (byte)(1 << (i % 8));
                    Drive(++key, "198.51.100." + (key % 200 + 1), bad, null, "first hello byte " + i);
                }
                // flips of a cookie hello whose cookie is genuine for THAT connection
                var shown = new HashSet<string>();
                for (int i = 0; i < SecureChannelProtocol.CookieHelloSize; i++)
                {
                    long k = ++key;
                    string address = "203.0.113." + (k % 200 + 1);
                    GatewayRig.Raw probe = rig.Open(k, address);
                    probe.FirstHello(good);
                    byte[] frame = SecureChannelProtocol.BuildCookieHello(probe.Cookie, good);
                    frame[i] ^= (byte)(1 << (i % 8));
                    long before = rig.Ctx.HandshakeGate.Completed;
                    probe.Send(frame);
                    foreach (byte[] r in probe.Drain())
                    {
                        Assert.LessOrEqual(r.Length, frame.Length, "cookie hello byte " + i);
                        Assert.AreNotEqual(SecureChannelProtocol.ReplySize, r.Length, "byte " + i + " was flipped and the server still answered with a handshake reply");
                    }
                    Assert.LessOrEqual(rig.Ctx.HandshakeGate.Completed - before, 1, "cookie hello byte " + i);
                    rig.Gateway.CloseClient(k);
                }
                Assert.AreEqual(0, sessions);
            }
        }

        private static void Open(ConnectionGuardOptions o)
        {
            o.MaxPreAuthTotal = 100_000; o.MaxPreAuthPerIp = 100_000; o.MaxConnectionsPerIp = 100_000; o.MaxPreAuthPerCoarse = 100_000;
            o.ConnectBurstPerAddress = 1e9; o.ConnectPerSecondPerAddress = 1e9; o.ConnectBurstPerCoarse = 1e9; o.ConnectPerSecondPerCoarse = 1e9;
            o.PreLoginFrameBurst = 1e6; o.PreLoginFramesPerSecond = 1e6; o.PreLoginBytesBurst = 1e9; o.PreLoginBytesPerSecond = 1e9;
        }

        /// <summary>
        /// Truncation and extension of every frame type: the size gate refuses every length that is not exactly a key query, a hello or a cookie hello before the state machine sees it, with no elliptic-curve work.
        /// CHANGED ON PURPOSE (finding V3): a frame that starts like a hello or a key query and is no longer than the largest honest frame is a client of an older wire layout: it gets the one-byte "outdated" answer and
        /// no strike; every other wrong size (a cookie hello of any wrong size, anything longer than the largest honest frame) is still a strike of 5 and a kick, with no reply.
        /// </summary>
        [Test]
        public void Verify_TruncatedAndExtendedFrames_BeforeTheChannel_AreRefusedBySize_WithoutAnyWorkOrReply()
        {
            using (var rig = new GatewayRig(Open))
            {
                byte[] hello = Hello("trunc", rig.Identity.Current.Public);
                var sources = new[]
                {
                    SecureChannelProtocol.BuildKeyQuery(),
                    hello,
                    SecureChannelProtocol.BuildCookieHello(new byte[16], hello),
                };
                var allowed = new HashSet<int> { SecureChannelProtocol.KeyQuerySize, SecureChannelProtocol.HelloSize, SecureChannelProtocol.CookieHelloSize };
                long key = 0;
                foreach (byte[] source in sources)
                    for (int length = 1; length <= 300; length++)
                    {
                        if (allowed.Contains(length))
                            continue;
                        var frame = new byte[length];
                        Buffer.BlockCopy(source, 0, frame, 0, Math.Min(length, source.Length));
                        long k = ++key;
                        GatewayRig.Raw raw = rig.Open(k, "198.51.100." + (k % 200 + 1));
                        raw.Send(frame);
                        bool oldLayout = (frame[0] == SecureChannelProtocol.TypeHello || frame[0] == SecureChannelProtocol.TypeKeyQuery) && length <= SecureChannelProtocol.KeyQuerySize;
                        if (oldLayout)
                        {
                            Assert.IsFalse(rig.Kicked(k), "a " + length + " byte frame of type " + frame[0] + " is an older client's: told to update, not struck (" + rig.KickReason(k) + ")");
                            CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, raw.Drain().Single());
                        }
                        else
                        {
                            Assert.IsTrue(rig.Kicked(k), "a " + length + " byte frame of type " + frame[0] + " is none of the three sizes: strike 5 and a kick");
                            Assert.AreEqual(0, raw.Drain().Count, "and no answer at all");
                        }
                    }
                Assert.AreEqual(0, rig.Ctx.HandshakeGate.Completed);
            }
        }

        /// <summary>Reflection: every frame the server ever sends to an unproven peer, fed straight back to the server as if a client had sent it, is refused (size or type), and nothing is answered with anything larger.</summary>
        [Test]
        public void Verify_ReflectingTheServersOwnFrames_BackAtTheServer_AchievesNothing()
        {
            using (var rig = new GatewayRig(Open))
            {
                var seen = new List<byte[]>();
                GatewayRig.Raw a = rig.Open(1, "198.51.100.1");
                a.Send(SecureChannelProtocol.BuildKeyQuery());
                seen.AddRange(a.Drain());
                a.Handshake();
                // the secure frames of this session (server info) and a refusal, a busy and an outdated answer
                a.Send(new byte[SecureChannelProtocol.HelloSize]);
                seen.Add(new[] { SecureChannelProtocol.TypeBusy });
                seen.Add(new[] { SecureChannelProtocol.TypeOutdated });
                seen.Add(new[] { SecureChannelProtocol.TypeReject });
                seen.Add(SecureChannelProtocol.BuildCookieReply(new byte[16]));
                seen.Add(new byte[SecureChannelProtocol.ReplySize]);
                long key = 10;
                long before = rig.Ctx.HandshakeGate.Completed;
                foreach (byte[] frame in seen)
                {
                    GatewayRig.Raw r = rig.Open(++key, "203.0.113." + key);
                    r.Send(frame);
                    foreach (byte[] answer in r.Drain())
                        Assert.LessOrEqual(answer.Length, frame.Length, "reflected frame of type " + frame[0]);
                    Assert.AreEqual(before, rig.Ctx.HandshakeGate.Completed, "no handshake work for a reflected frame (type " + frame[0] + ")");
                }
            }
        }

        /// <summary>Data frames at the gateway: a replayed, reordered, reflected-from-the-other-direction, bit-flipped, truncated or extended frame ends the session, and ONLY that session.</summary>
        [Test]
        public void Verify_DataFrames_Replay_Reorder_Reflection_BitFlip_Truncation_EndOnlyThatSession()
        {
            using (var rig = new GatewayRig(Open))
            {
                var attacks = new List<KeyValuePair<string, Func<GatewayRig.Raw, byte[]>>>();
                attacks.Add(new KeyValuePair<string, Func<GatewayRig.Raw, byte[]>>("replay", r => { byte[] f = r.Session.Seal(AccountCodec.Ping(1)); r.Send(f); return f; }));
                attacks.Add(new KeyValuePair<string, Func<GatewayRig.Raw, byte[]>>("reorder", r => { r.Session.Seal(AccountCodec.Ping(1)); return r.Session.Seal(AccountCodec.Ping(2)); }));
                attacks.Add(new KeyValuePair<string, Func<GatewayRig.Raw, byte[]>>("bitflip", r => { byte[] f = r.Session.Seal(AccountCodec.Ping(1)); f[f.Length / 2] ^= 1; return f; }));
                attacks.Add(new KeyValuePair<string, Func<GatewayRig.Raw, byte[]>>("flip counter", r => { byte[] f = r.Session.Seal(AccountCodec.Ping(1)); f[8] ^= 1; return f; }));
                attacks.Add(new KeyValuePair<string, Func<GatewayRig.Raw, byte[]>>("flip type", r => { byte[] f = r.Session.Seal(AccountCodec.Ping(1)); f[0] = SecureChannelProtocol.TypeReply; return f; }));
                attacks.Add(new KeyValuePair<string, Func<GatewayRig.Raw, byte[]>>("truncate", r => { byte[] f = r.Session.Seal(AccountCodec.Ping(1)); return f.Take(f.Length - 1).ToArray(); }));
                attacks.Add(new KeyValuePair<string, Func<GatewayRig.Raw, byte[]>>("extend", r => { byte[] f = r.Session.Seal(AccountCodec.Ping(1)); return f.Concat(new byte[] { 0 }).ToArray(); }));
                attacks.Add(new KeyValuePair<string, Func<GatewayRig.Raw, byte[]>>("server's own frame back", r => { r.Send(r.Session.Seal(AccountCodec.Ping(1))); GatewayRig.Raw dummy = r; return rig.ToClient.Last(f => f.Length > 0 && f[0] == SecureChannelProtocol.TypeData); }));
                long key = 0;
                GatewayRig.Raw bystander = rig.Open(9999, "192.0.2.99");
                bystander.Handshake();
                foreach (KeyValuePair<string, Func<GatewayRig.Raw, byte[]>> attack in attacks)
                {
                    long k = ++key;
                    GatewayRig.Raw raw = rig.Open(k, "198.51.100." + k);
                    raw.Handshake();
                    byte[] frame = attack.Value(raw);
                    raw.Send(frame);
                    // the first honest frame of a session is accepted; the attack frame must end it (a replay was already sent once above: the second delivery is the attack)
                    if (attack.Key == "replay" || attack.Key == "server's own frame back")
                        Assert.IsTrue(rig.Kicked(k), attack.Key + ": the session must end (" + rig.KickReason(k) + ")");
                    else
                        Assert.IsTrue(rig.Kicked(k), attack.Key + ": the session must end (" + rig.KickReason(k) + ")");
                }
                Assert.IsFalse(rig.Kicked(9999), "and a bystander's session is untouched");
                bystander.SendSecure(AccountCodec.Ping(7));
                Assert.GreaterOrEqual(bystander.ReceiveSecure().Count, 1, "it still works");
            }
        }

        // ================================================================== the client under a hostile relay
        private sealed class ClientProbe
        {
            public readonly ManualClock Clock = new ManualClock();
            public readonly List<byte[]> Sent = new List<byte[]>();
            public readonly AccountClient Client;
            public readonly ServerIdentity Identity = ServerIdentity.Generate(new DeterministicRandom("client-probe-server"));

            public ClientProbe(int keys = 1, string seed = "client-probe")
            {
                var pinned = new List<string>();
                for (int i = 0; i < keys - 1; i++)
                    pinned.Add(KeyText.Public(Curve25519.GenerateKeyPair(new DeterministicRandom("probe-wrong-" + i)).Public));
                pinned.Add(KeyText.Public(Identity.Current.Public));
                Client = new AccountClient("probe", new ServerTrust(pinned, false, new MemoryKeyStore()), new DeterministicRandom(seed), "", () => Clock.NowMs);
                Client.Send = f => Sent.Add(f);
                Client.Start();
            }
        }

        /// <summary>
        /// A relay that answers a hello with an endless mix of cookies, "busy", "refused" and "outdated" frames (the relay is not trusted) can make the client send only a small, fixed number of frames in
        /// total, however many it forges and however long it waits.
        /// </summary>
        [Test]
        public void Verify_AHostileRelay_CannotMakeTheClientRetryForever()
        {
            foreach (int keys in new[] { 1, 3 })
            {
                var p = new ClientProbe(keys);
                var rng = new DeterministicRandom("hostile-relay");
                var one = new byte[2];
                for (int i = 0; i < 5000 && p.Client.Phase == ClientPhase.Handshaking; i++)
                {
                    rng.GetBytes(one);
                    switch (one[0] % 4)
                    {
                        case 0: p.Client.OnFrame(SecureChannelProtocol.BuildCookieReply(new byte[16])); break;
                        case 1: p.Client.OnFrame(new[] { SecureChannelProtocol.TypeBusy }); break;
                        case 2: p.Client.OnFrame(new[] { SecureChannelProtocol.TypeReject }); break;
                        default: p.Clock.Advance(1000 + one[1]); p.Client.Tick(); break;
                    }
                    p.Clock.Advance(100);
                    p.Client.Tick();
                }
                Assert.AreNotEqual(ClientPhase.Handshaking, p.Client.Phase, keys + " pinned keys: it must give up");
                int sent = p.Sent.Count;
                Assert.LessOrEqual(sent, 4 * keys + 4, keys + " pinned keys: " + sent + " frames were sent");
                for (int i = 0; i < 100; i++)
                {
                    p.Clock.Advance(10_000);
                    p.Client.Tick();
                    p.Client.OnFrame(SecureChannelProtocol.BuildCookieReply(new byte[16]));
                    p.Client.OnFrame(new[] { SecureChannelProtocol.TypeBusy });
                }
                Assert.AreEqual(sent, p.Sent.Count, "a client that gave up sends nothing, whatever it is fed");
            }
        }

        /// <summary>Whatever a relay puts in front of the client in the handshake (every one- and two-byte frame, cookie replies of the wrong length, a reply with any bit flipped), the client never reaches the Secure phase and never sends a login.</summary>
        [Test]
        public void Verify_NoForgedFrame_CanMakeTheClientBelieveTheChannelIsUp()
        {
            var rng = new DeterministicRandom("forged-replies");
            var candidates = new List<byte[]>();
            for (int type = 0; type < 256; type++)
            {
                candidates.Add(new[] { (byte)type });
                candidates.Add(new[] { (byte)type, (byte)0 });
                candidates.Add(new byte[SecureChannelProtocol.CookieReplySize - 1].Select((b, i) => i == 0 ? (byte)type : b).ToArray());
                candidates.Add(new byte[SecureChannelProtocol.CookieReplySize + 1].Select((b, i) => i == 0 ? (byte)type : b).ToArray());
                var reply = new byte[SecureChannelProtocol.ReplySize];
                rng.GetBytes(reply);
                reply[0] = (byte)type;
                candidates.Add(reply);
            }
            foreach (byte[] frame in candidates)
            {
                var p = new ClientProbe();
                p.Client.OnFrame(frame);
                Assert.AreNotEqual(ClientPhase.Secure, p.Client.Phase, "frame type " + frame[0] + " of " + frame.Length + " bytes");
                Assert.IsNull(p.Client.Session);
                foreach (byte[] sent in p.Sent)
                    Assert.IsTrue(sent[0] == SecureChannelProtocol.TypeHello || sent[0] == SecureChannelProtocol.TypeCookieHello, "only hellos may leave the client before the channel is verified");
                Assert.IsFalse(p.Client.Login("someone", "a password that must never be sent unprotected"), "no login before the channel is verified");
            }
        }

        /// <summary>A genuine reply recorded from one handshake, replayed to a different client (or to the same one in a new attempt), never verifies: the reply is bound to the client's fresh ephemeral key.</summary>
        [Test]
        public void Verify_ARecordedReply_IsUselessToAnotherClient()
        {
            using (var rig = new GatewayRig(Open))
            {
                GatewayRig.Raw victim = rig.Open(1, "198.51.100.1");
                victim.Handshake();
                byte[] recorded = rig.ToClient.First(f => f.Length == SecureChannelProtocol.ReplySize);
                foreach (string seed in new[] { "other-client-1", "other-client-2", "client-probe" })
                {
                    var init = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom(seed));
                    init.CreateHello();
                    Assert.IsFalse(init.TryFinish(recorded, out SecureSession s), seed);
                    Assert.IsNull(s);
                }
            }
        }

        // ================================================================== a whole-gateway fuzz with invariants
        /// <summary>
        /// A long random mix of every kind of frame (valid, truncated, extended, bit-flipped, random, in every state), connects, disconnects, clock jumps and defence-level changes against ONE gateway. Nothing may
        /// throw, no reply to an unproven peer may be larger than its request, and when everybody has left, every counter returns to zero (no leaked connection, handshake slot or queued work).
        /// </summary>
        [Test]
        public void Verify_AWholeGatewayFuzz_NeverThrows_NeverAmplifies_AndLeaksNothing()
        {
            using (var rig = new GatewayRig(o => { o.MaxPreAuthTotal = 40; o.MaxPreAuthPerIp = 3; o.MaxPreAuthPerCoarse = 12; }))
            {
                var rng = new DeterministicRandom("gateway-fuzz");
                var pick = new byte[8];
                int Next(int n) { rng.GetBytes(pick); return (int)(BitConverter.ToUInt32(pick, 0) % (uint)n); }
                string[] addresses = { "198.51.100.1", "198.51.100.2", "198.51.101.1", "203.0.113.9", "2001:db8:1:1::5", "2001:db8:1:1::6", "::ffff:198.51.100.1", "127.0.0.1", "", "garbage", "[2001:db8::1]:5000", "198.51.100.1:7000" };
                var live = new List<long>();
                var raws = new Dictionary<long, GatewayRig.Raw>();
                var hellos = new Dictionary<long, byte[]>();
                var initiators = new Dictionary<long, SecureInitiator>();
                long nextKey = 0;
                int[] sizes = { 0, 1, 2, 17, 81, 85, 86, 87, 102, 103, 104, 129, 130, 131, 500, 2048, 2049, 8192, 8193 };
                int established = 0;
                for (int step = 0; step < 4000; step++)
                {
                    int op = Next(24);
                    if (op >= 12)
                        op = op % 2 == 0 ? 7 : 6; // most of the time: complete a handshake, or send something sealed
                    try
                    {
                        if (op == 0 || live.Count == 0)
                        {
                            long k = ++nextKey;
                            rig.Gateway.OpenClient(k, addresses[Next(addresses.Length)], Next(40) == 0);
                            live.Add(k);
                            raws[k] = new GatewayRig.Raw(rig, k);
                            initiators[k] = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("fuzz-" + k));
                            hellos[k] = initiators[k].CreateHello();
                            continue;
                        }
                        long key = live[Next(live.Count)];
                        GatewayRig.Raw raw = raws[key];
                        byte[] frame = null;
                        switch (op)
                        {
                            case 1: frame = hellos[key]; break;
                            case 2: frame = SecureChannelProtocol.BuildKeyQuery(); break;
                            case 3:
                            {
                                List<byte[]> inbox = raw.Drain();
                                byte[] c = inbox.FirstOrDefault(f => f.Length == SecureChannelProtocol.CookieReplySize && f[0] == SecureChannelProtocol.TypeCookie);
                                frame = c != null ? SecureChannelProtocol.BuildCookieHello(c.Skip(1).ToArray(), hellos[key]) : SecureChannelProtocol.BuildCookieHello(new byte[16], hellos[key]);
                                break;
                            }
                            case 4:
                            {
                                frame = new byte[sizes[Next(sizes.Length)]];
                                rng.GetBytes(frame);
                                break;
                            }
                            case 5:
                            {
                                byte[] baseFrame = Next(2) == 0 ? hellos[key] : SecureChannelProtocol.BuildCookieHello(new byte[16], hellos[key]);
                                frame = (byte[])baseFrame.Clone();
                                frame[Next(frame.Length)] ^= (byte)(1 << Next(8));
                                break;
                            }
                            case 6:
                                if (raw.Session != null)
                                    frame = raw.Session.Seal(new byte[][] { AccountCodec.Ping(1), AccountCodec.Login("someone", "pw"), AccountCodec.ListCharacters(), AccountCodec.Register("a", "b"), AccountCodec.Logout(), new byte[] { (byte)Next(256) } }[Next(6)]);
                                break;
                            case 7:
                                if (raw.Session == null && Next(2) == 0)
                                {
                                    // a tolerant handshake: whatever the gateway answers (a cookie, "busy", a refusal, nothing) is an acceptable outcome
                                    raw.Send(hellos[key]);
                                    byte[] cookie = raw.Drain().FirstOrDefault(f => f.Length == SecureChannelProtocol.CookieReplySize && f[0] == SecureChannelProtocol.TypeCookie);
                                    if (cookie != null)
                                    {
                                        raw.Send(SecureChannelProtocol.BuildCookieHello(cookie.Skip(1).ToArray(), hellos[key]));
                                        foreach (byte[] f in raw.Drain())
                                            if (raw.Session == null && initiators[key].TryFinish(f, out SecureSession channel))
                                            {
                                                raw.Session = channel;
                                                established++;
                                            }
                                    }
                                }
                                break;
                            case 8:
                                rig.Gateway.CloseClient(key);
                                live.Remove(key);
                                continue;
                            case 9:
                                rig.Clock.Advance(Next(7000));
                                rig.Gateway.Pump();
                                break;
                            case 10:
                                rig.Gateway.SetDefenseLevel((DefenseLevel)Next(3));
                                break;
                            default:
                                rig.Gateway.Pump();
                                break;
                        }
                        if (frame != null)
                        {
                            bool unproven = !rig.Gateway.Guard.IsProven(key) && raw.Session == null;
                            raw.Send(frame);
                            foreach (byte[] reply in raw.Drain())
                                if (unproven && frame.Length > 0)
                                    Assert.LessOrEqual(reply.Length, frame.Length, "step " + step + ": a " + frame.Length + " byte frame of type " + frame[0] + " from an unproven peer got " + reply.Length + " bytes");
                        }
                    }
                    catch (AssertionException)
                    {
                        throw;
                    }
                    catch (Exception e)
                    {
                        Assert.Fail("step " + step + " op " + op + " threw " + e);
                    }
                    live.RemoveAll(k => rig.Kicked(k) && !raws.ContainsKey(k));
                }
                TestContext.WriteLine("fuzz: " + nextKey + " connections, " + established + " handshakes completed, " + rig.Events.Count(e => e.Kind == GatewayEventKind.Kick) + " kicks, " + rig.Events.Count(e => e.Kind == GatewayEventKind.Closed) + " closes");
                Assert.Greater(established, 30, "the fuzz reached the secure state often enough to mean something");
                foreach (long k in new List<long>(raws.Keys))
                    rig.Gateway.CloseClient(k);
                rig.Gateway.Pump();
                Assert.AreEqual(0, rig.Gateway.ClientCount, "every handler is gone");
                Assert.AreEqual(0, rig.Gateway.Guard.Connections, "the guard tracks nothing");
                Assert.AreEqual(0, rig.Gateway.Guard.PreAuthConnections, "and counts no pre-auth connection");
                Assert.AreEqual(0, rig.Ctx.HandshakeGate.Running, "no handshake slot is held");
                Assert.AreEqual(0, rig.Work.Pending, "no work is queued");
            }
        }

        // ================================================================== budgets
        /// <summary>The class documentation says "at most maxCoreFraction of ONE core goes on hellos, whatever the machine". The rate is clamped to at least 2 a second, which on a slow runtime is more than that.</summary>
        [Test]
        public void Verify_Defect_TheHelloBudget_ExceedsItsCoreShare_OnAVerySlowRuntime()
        {
            var slow = HelloCost.FromScalarMultMicros(100_000); // 100 ms per multiplication: 300 ms per hello (a throttled container, a debug build, a very slow ARM board)
            HelloBudget budget = HelloBudget.FromCost(slow, 0.25);
            double coreShare = budget.PerSecond * slow.HelloMicros / 1_000_000.0;
            Assert.LessOrEqual(coreShare, 0.25 + 1e-9, "the budget admits " + budget.PerSecond + " hellos a second at " + slow.HelloMicros / 1000 + " ms each: " + (100 * coreShare).ToString("0") + "% of a core, not the 25% that was configured");
        }

        // ================================================================== key rotation at the gateway
        /// <summary>Rotation fallback through the real gateway and client: the server holds a new and a retired key, clients pin the old one, the new one, an unknown one first, or only an unknown one.</summary>
        [Test]
        public void Verify_KeyRotation_StillWorksThroughTheGateway_ForEveryPinnedKeyCombination()
        {
            KeyPair oldKey = Curve25519.GenerateKeyPair(new DeterministicRandom("rotation-old"));
            KeyPair newKey = Curve25519.GenerateKeyPair(new DeterministicRandom("rotation-new"));
            byte[] unknown = Curve25519.GenerateKeyPair(new DeterministicRandom("rotation-unknown")).Public;
            ServerIdentity identity = ServerIdentity.FromText(KeyText.Private(newKey.Private), new[] { KeyText.Private(oldKey.Private) });
            using (var rig = new GatewayRig(null, ctx =>
            {
                ctx.Responder = new SecureResponder(identity.Accepted);
                ctx.ServerPublicKey = identity.Current.Public;
                ctx.AcceptedPublicKeys = identity.Accepted.Select(k => k.Public).ToList();
            }))
            {
                ServerTrust Pin(params byte[][] keys) => new ServerTrust(keys.Select(KeyText.Public), false, new MemoryKeyStore());
                Assert.AreEqual(ClientPhase.Secure, rig.Connect(1, "198.51.100.1", false, Pin(oldKey.Public)).Phase, "pinned: the retired key");
                Assert.AreEqual(ClientPhase.Secure, rig.Connect(2, "198.51.100.2", false, Pin(newKey.Public)).Phase, "pinned: the new key");
                Assert.AreEqual(ClientPhase.Secure, rig.Connect(3, "198.51.100.3", false, Pin(unknown, oldKey.Public)).Phase, "an unknown key first, the retired one second");
                Assert.AreEqual(ClientPhase.Secure, rig.Connect(4, "198.51.100.4", false, Pin(unknown, unknown, newKey.Public)).Phase, "two unknown keys first");
                AccountClient wrong = rig.Connect(5, "198.51.100.5", false, Pin(unknown));
                Assert.AreEqual(ClientPhase.Failed, wrong.Phase, "only an unknown key");
                StringAssert.Contains("does not recognise", wrong.FailureReason);
                // trust on first use: the key query offers the keys, the client takes the first (current) one
                var tofu = new ServerTrust(new string[0], true, new MemoryKeyStore());
                AccountClient learner = rig.Connect(6, "198.51.100.6", false, tofu);
                Assert.AreEqual(ClientPhase.Secure, learner.Phase, learner.FailureReason);
                Assert.AreEqual(Fingerprints.Of(newKey.Public), learner.ServerFingerprint);
            }
        }

        // ================================================================== the UnderAttack lane
        /// <summary>
        /// Under attack "the people who were already here keep logging in while a flood of strangers is starved". "Already here" is only an address that authenticated an account within the hour, and that is cheap
        /// to arrange (one throwaway account, logged in once from each address). A few hundred such addresses drain the reserve lane and every returning player is refused again.
        /// </summary>
        [Test]
        public void Verify_Defect_TheUnderAttackReserveLane_IsDrainedByAFewHundredPreAuthenticatedAddresses()
        {
            var clock = new ManualClock();
            HelloBudget budget = HelloBudget.FromCost(HelloCost.FromScalarMultMicros(868), 0.25, 2.0, () => clock.NowMs);
            var bots = Enumerable.Range(1, 200).Select(i => "198.51." + i + ".7").ToList(); // each logged in once with the same throwaway account
            int admitted = 0, attempts = 0;
            for (int step = 0; step < 100; step++) // ten seconds, 100 ms steps
            {
                foreach (string bot in bots.Where((b, i) => i % 20 == step % 20)) // each bot tries once every two seconds
                    budget.TryAcquire(bot, true, false, DefenseLevel.UnderAttack);
                if (step >= 25 && step % 25 == 5) // once the stock of the first seconds is gone
                {
                    attempts++;
                    HelloVerdict verdict = budget.TryAcquire("203.0.113.77", true, false, DefenseLevel.UnderAttack);
                    if (verdict == HelloVerdict.Allow)
                        admitted++;
                }
                clock.Advance(100);
            }
            Assert.Greater(admitted, 0, "a returning player (a trusted address of its own) tried " + attempts + " times after the first seconds and was never admitted");
        }

        // ================================================================== DEFECTS
        /// <summary>
        /// The pre-authentication pool is the thing the whole connection guard protects. A cookie costs a real host nothing, so "proven" does not mean "honest": a few dozen real addresses can complete the
        /// handshake on three connections each and then sit idle in the Secure state (60 s login deadline, renewed by reconnecting). Proven connections are never evicted, so the pool (200) is full for good and
        /// every NEW player is refused, although the guard's own documentation promises that "a newcomer from an address with NO live connection is not refused".
        /// </summary>
        [Test]
        public void Verify_Defect_ProvenButIdleConnections_FromAFewDozenRealAddresses_LockEveryNewcomerOut()
        {
            using (var rig = new GatewayRig())
            {
                var guardDefaults = new ConnectionGuardOptions();
                for (int i = 1; i <= guardDefaults.MaxPreAuthTotal; i++)
                {
                    int address = (i - 1) / guardDefaults.MaxPreAuthPerIp + 1; // 67 real addresses, three connections each (the per-address cap), the last one with two
                    GatewayRig.Raw raw = rig.Open(i, "198.51." + address + ".10"); // 67 distinct /24 networks: no per-network cap is involved
                    raw.Handshake(); // the cookie comes back and the channel comes up: PROVEN
                }
                Assert.AreEqual(guardDefaults.MaxPreAuthTotal, rig.Gateway.Guard.PreAuthConnections, "the pool is full of connections that never sent a login");
                Assert.IsTrue(rig.Gateway.Guard.IsProven(1), "and they are proven: a cookie is free for anybody who can receive");
                // an honest player from an address nobody has used
                rig.Gateway.OpenClient(100_000, "203.0.113.5", false);
                Assert.IsFalse(rig.Kicked(100_000), "an address with no live connection must still get in (the documented guarantee): the idle proven connections have to give way. Refused with: " + rig.KickReason(100_000));
            }
        }

        /// <summary>The documentation of the cookie says a secret is never accepted when it is more than two periods old. A secret that was retired late (the server was idle) stays accepted as "previous" for a whole further period.</summary>
        [Test]
        public void Verify_Defect_ACookieIsAcceptedForMoreThanTwoPeriods_WhenTheServerWasQuietBeforeTheFirstRotation()
        {
            var clock = new ManualClock();
            var cookies = new RetryCookies(() => clock.NowMs, new DeterministicRandom("cookie-late-rotation"));
            byte[] cookie = cookies.Issue(1, "a"); // secret S1 is created now
            clock.Advance(119_000);                // quiet for almost two periods; the next call rotates (S1 becomes "previous")
            Assert.IsTrue(cookies.Verify(cookie, 0, 1, "a"));
            clock.Advance(59_000);                 // S2 is 59 s old and does not rotate; S1 is 178 s old
            Assert.IsFalse(cookies.Verify(cookie, 0, 1, "a"), "a secret that is 178 s old is more than two periods (120 s) old; the documentation says that is never accepted");
        }

        /// <summary>A client of the previous wire version (85-byte hello, 1-byte key query) is the one client that most needs TypeOutdated. The size gate runs first and treats it as an attacker.</summary>
        [Test]
        public void Verify_Defect_AnOlderClientsHello_IsKickedAsAbuse_InsteadOfBeingToldToUpdate()
        {
            using (var rig = new GatewayRig())
            {
                byte[] v2 = Hello("old-client", rig.Identity.Current.Public);
                var v1Hello = new byte[85]; // type | keyId(4) | e(32) | AEAD(16 + 32): the layout before the cleartext version byte
                v1Hello[0] = SecureChannelProtocol.TypeHello;
                Buffer.BlockCopy(v2, 2, v1Hello, 1, 84);
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.7");
                raw.Send(v1Hello);
                List<byte[]> answers = raw.Drain();
                Assert.IsFalse(rig.Kicked(1), "an old client is not an attacker (kicked with: " + rig.KickReason(1) + ")");
                Assert.AreEqual(1, answers.Count, "it must be told something");
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, answers.FirstOrDefault());
            }
        }

        /// <summary>
        /// Pinned keys during a rotation: an honest client tries them in turn. Each refusal and each "busy" counts against the connection's three handshake attempts, so one "busy" answer in the middle of a
        /// three-key rotation gets an honest client disconnected AS ABUSE (which counts against its address).
        /// </summary>
        [Test]
        public void Verify_Defect_AnHonestClientWithThreePinnedKeys_IsKickedForAbuse_WhenOneAnswerIsBusy()
        {
            using (var rig = new GatewayRig(null, null, true, false))
            {
                rig.Ctx.Hellos = new HelloBudget(0.4, 1, 1000, 1000, () => rig.Clock.NowMs);
                Assert.AreEqual(ClientPhase.Secure, rig.Connect(1, "198.51.100.50").Phase); // takes the only token
                byte[] wrong1 = Curve25519.GenerateKeyPair(new DeterministicRandom("rot-1")).Public;
                byte[] wrong2 = Curve25519.GenerateKeyPair(new DeterministicRandom("rot-2")).Public;
                var trust = new ServerTrust(new[] { KeyText.Public(wrong1), KeyText.Public(wrong2), KeyText.Public(rig.Identity.Current.Public) }, false, new MemoryKeyStore());
                AccountClient c = rig.Connect(2, "198.51.100.51", false, trust);
                Assert.AreEqual(ClientPhase.Handshaking, c.Phase, "two refusals, then 'busy' on the right key");
                rig.Clock.Advance(3100); // the retry the server asked for
                c.Tick();
                Assert.IsFalse(rig.Kicked(2), "the retry the server itself asked for must not be punished as abuse: " + rig.KickReason(2));
                Assert.AreEqual(ClientPhase.Secure, c.Phase, c.FailureReason);
            }
        }

        /// <summary>
        /// "The client may retry ONCE after 2.5-3 s" while the guard kills any connection whose channel is not up 5 s after it connected. On a slow link (here 400 ms each way, a round trip of 800 ms: a satellite
        /// or a bad mobile connection; the retry still works at 350 ms each way and fails from 400 ms in this simulation) the retry the server asked for arrives after the server has disconnected the client.
        /// </summary>
        [Test]
        public void Verify_Defect_TheBusyRetry_LosesToTheChannelUpDeadline_OnASlowLink()
        {
            Assert.AreEqual(ClientPhase.Secure, SimulateBusyRetry(150), "sanity: at 150 ms each way the retry works");
            Assert.AreEqual(ClientPhase.Secure, SimulateBusyRetry(400), "at 400 ms each way the client does what the server told it to and is disconnected for it");
        }

        private static ClientPhase SimulateBusyRetry(long oneWayMs)
        {
            using (var rig = new GatewayRig(null, null, true, false))
            {
                rig.Ctx.Hellos = new HelloBudget(0.4, 1, 1000, 1000, () => rig.Clock.NowMs);
                Assert.AreEqual(ClientPhase.Secure, rig.Connect(1, "198.51.100.60").Phase); // takes the only token at t = 0
                GatewayRig.Raw raw = rig.Open(2, "198.51.100.61");
                var client = new AccountClient("rig", rig.Pinned(), new DeterministicRandom("latency-" + oneWayMs), "", () => rig.Clock.NowMs);
                var toServer = new List<KeyValuePair<long, byte[]>>();
                var toClient = new List<KeyValuePair<long, byte[]>>();
                client.Send = f => toServer.Add(new KeyValuePair<long, byte[]>(rig.Clock.NowMs + oneWayMs, f));
                long start = rig.Clock.NowMs;
                long clientStartsAt = start + 2 * oneWayMs; // connect, the ServerHello/TargetHello round trip, then the first frame
                bool started = false;
                for (int step = 0; step < 400; step++) // 20 simulated seconds in 50 ms steps
                {
                    if (!started && rig.Clock.NowMs >= clientStartsAt)
                    {
                        started = true;
                        client.Start();
                    }
                    foreach (KeyValuePair<long, byte[]> m in toServer.Where(m => m.Key <= rig.Clock.NowMs).ToList())
                    {
                        toServer.Remove(m);
                        raw.Send(m.Value);
                        foreach (byte[] f in raw.Drain())
                            toClient.Add(new KeyValuePair<long, byte[]>(rig.Clock.NowMs + oneWayMs, f));
                    }
                    foreach (KeyValuePair<long, byte[]> m in toClient.Where(m => m.Key <= rig.Clock.NowMs).ToList())
                    {
                        toClient.Remove(m);
                        client.OnFrame(m.Value);
                    }
                    client.Tick();
                    rig.Gateway.Pump();
                    rig.Clock.Advance(50);
                }
                return client.Phase;
            }
        }

        /// <summary>
        /// A budget whose burst is smaller than the cost of one hello at the current defence level can never admit anybody at that level, however long it waits (Elevated costs 2 tokens, UnderAttack 4).
        /// <c>HelloBudget</c> is a public constructor and the gateway accepts one from the operator.
        /// </summary>
        [Test]
        public void Verify_Defect_AHelloBudgetWithASmallBurst_NeverAdmitsAnybody_AtTheHigherDefenceLevels()
        {
            var clock = new ManualClock();
            var budget = new HelloBudget(10, 3, 1000, 1000, () => clock.NowMs);
            Assert.AreEqual(HelloVerdict.Allow, budget.TryAcquire("198.51.100.1", false, false, DefenseLevel.Normal));
            clock.Advance(3_600_000);
            Assert.AreEqual(HelloVerdict.Allow, budget.TryAcquire("198.51.100.2", false, false, DefenseLevel.Elevated), "2 tokens of a bucket of 3");
            clock.Advance(3_600_000);
            Assert.AreEqual(HelloVerdict.Allow, budget.TryAcquire("198.51.100.3", false, false, DefenseLevel.UnderAttack), "4 tokens can never be taken from a bucket of 3: an hour of waiting changes nothing");
        }

        /// <summary>
        /// The hello budget pools an address that merely claims to be loopback with the unreadable ones ("everybody who claims to be loopback is ONE address"), but the connection guard files it under the ordinary
        /// per-address caps: a server behind a local proxy (every client appears as 127.0.0.1) admits eight connections and three logins at a time, while the same clients reported as "unreadable" get 64 and 24.
        /// </summary>
        [Test]
        public void Verify_Defect_LoopbackClaimsAreAnOrdinaryAddressForTheGuard_ButAPooledOneForTheHelloBudget()
        {
            int Admitted(string address)
            {
                using (var rig = new GatewayRig(o =>
                {
                    o.ConnectBurstPerAddress = 1e9; o.ConnectPerSecondPerAddress = 1e9; o.ConnectBurstPerCoarse = 1e9; o.ConnectPerSecondPerCoarse = 1e9;
                }))
                {
                    int ok = 0;
                    for (int i = 1; i <= 80; i++)
                    {
                        rig.Gateway.OpenClient(i, address, false);
                        if (!rig.Kicked(i))
                            ok++;
                    }
                    return ok;
                }
            }
            int unreadable = Admitted("");
            int loopback = Admitted("127.0.0.1");
            Assert.AreEqual(unreadable, loopback, "unreadable addresses are admitted " + unreadable + " at a time, clients that claim to be loopback " + loopback);
        }
    }
}
#endif
