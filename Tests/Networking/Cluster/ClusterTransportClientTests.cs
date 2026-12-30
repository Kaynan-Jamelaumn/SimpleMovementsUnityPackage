#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The node side of the secure TCP link over REAL loopback sockets: the pin (never trust on first use, a mismatch is terminal and not a network error), every answer a hub or an impostor can give during the handshake, deadlines that
    /// never block the caller, the reconnect policy (full jitter, deterministic under an injected random source), the link's own limits and clean shutdown.
    /// </summary>
    public class ClusterTransportClientTests
    {
        private static SecureTcpOptions Fast()
        {
            SecureTcpOptions o = ClusterHubRig.FastOptions();
            o.IdleTimeoutMs = 0;
            return o;
        }

        private static NodeCredentials Creds(string id = "city-1", NodeRole role = NodeRole.City, uint serial = 1) =>
            NodeCredentials.Create(id, role, serial, "k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 50)).ToArray());

        private static Welcome GoodWelcome(ulong session = 7, uint hbMs = 2000) => new Welcome
        {
            NodeSessionId = session,
            Generation = 3,
            Resumed = false,
            TLeaseMs = 45_000,
            TRenewMs = 15_000,
            THbMs = hbMs,
            TRpcMs = 5_000,
            MaxMessageBytes = (uint)LinkLimits.DefaultMaxMessageBytes,
            AclVersion = (uint)LinkAcl.Version,
            HubInstanceId = "hub-x",
            AckedUpTo = 0,
        };

        /// <summary>What a scripted hub saw of the node's NodeHello.</summary>
        private sealed class Seen
        {
            public volatile NodeHello Hello;
            public volatile byte[] Binding;
        }

        /// <summary>A hub that completes the REAL handshake for the node's role, reads the NodeHello (recorded), then runs <paramref name="after"/>.</summary>
        private static FakeHub Hub(ServerIdentity id, Seen seen, Action<Socket, SecureSession> after, NodeRole role = NodeRole.City) =>
            new FakeHub(s =>
            {
                SecureSession session = FakeHub.Respond(s, id, role);
                if (session == null)
                    return;
                byte[] frame = FakeHub.ReadFrame(s);
                if (!session.TryOpen(frame, null, out byte[] plain))
                    return;
                if (seen != null)
                {
                    seen.Binding = session.ChannelBinding;
                    seen.Hello = HandshakeCodec.DecodeNodeHello(plain);
                }
                after(s, session);
            });

        private static void SendSealed(Socket s, SecureSession session, byte[] plaintext) => FakeHub.WriteFrame(s, session.Seal(plaintext));

        private static ConnectResult ConnectTo(FakeHub hub, ServerIdentity id, Action<SecureTcpOptions> tune = null, NodeCredentials creds = null, ClusterTestClientListener l = null, Func<bool> stop = null, ulong generation = 0)
        {
            SecureTcpOptions o = Fast();
            tune?.Invoke(o);
            var client = new SecureTcpClient(o, creds ?? Creds(), ClusterKit.Pins(id));
            return client.Connect("127.0.0.1", hub.Port, NodeIds.NewIncarnationId(), generation, l ?? new ClusterTestClientListener(), stop);
        }

        // ------------------------------------------------------------------ construction and the pin

        [Test]
        public void ANodeWithoutAPinnedKey_NeverConnects_NeverTrustsOnFirstUse()
        {
            using (var hub = new FakeHub(s => { }))
            {
                var client = new SecureTcpClient(Fast(), Creds(), null);
                ConnectResult r = client.Connect("127.0.0.1", hub.Port, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.NoPinnedKey, r.Outcome);
                Assert.IsTrue(r.Terminal);
                Assert.IsFalse(r.Connected);
                client = new SecureTcpClient(Fast(), Creds(), new byte[0][]);
                Assert.AreEqual(ConnectOutcome.NoPinnedKey, client.Connect("127.0.0.1", hub.Port, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener()).Outcome);
                Thread.Sleep(100);
                Assert.AreEqual(0, hub.Accepted, "not a single connection was opened");
            }
        }

        [Test]
        public void TheConstructor_ValidatesEverything()
        {
            Assert.Throws<ArgumentNullException>(() => new SecureTcpClient(null, Creds(), new byte[0][]));
            Assert.Throws<ArgumentNullException>(() => new SecureTcpClient(Fast(), null, new byte[0][]));
            Assert.Throws<ArgumentException>(() => new SecureTcpClient(Fast(), Creds(), new[] { new byte[31] }));
            Assert.Throws<ArgumentException>(() => new SecureTcpClient(Fast(), Creds(), new byte[][] { null }));
            SecureTcpOptions bad = Fast();
            bad.PollIntervalMs = 1;
            Assert.Throws<ArgumentException>(() => new SecureTcpClient(bad, Creds(), new byte[0][]));
            ServerIdentity id = ServerIdentity.Generate();
            var client = new SecureTcpClient(Fast(), Creds(), ClusterKit.Pins(id));
            Assert.AreEqual(1, client.PinCount);
            string inc = NodeIds.NewIncarnationId();
            var l = new ClusterTestClientListener();
            Assert.Throws<ArgumentException>(() => client.Connect("", 1000, inc, 0, l));
            Assert.Throws<ArgumentException>(() => client.Connect("127.0.0.1", 0, inc, 0, l));
            Assert.Throws<ArgumentException>(() => client.Connect("127.0.0.1", 65536, inc, 0, l));
            Assert.Throws<ArgumentException>(() => client.Connect("127.0.0.1", 1000, "not-hex", 0, l));
            Assert.Throws<ArgumentException>(() => client.Connect("127.0.0.1", 1000, inc, 0, null));
        }

        [Test]
        public void PinText_ParsesPublicKeys_AndRefusesPrivateKeysAndGarbage_WithoutEchoingThem()
        {
            ServerIdentity id = ServerIdentity.Generate();
            Assert.IsTrue(SecureTcpClient.TryParsePins(new[] { id.PublicKeyText, "", "  " }, out List<byte[]> pins, out string problem), problem);
            Assert.AreEqual(1, pins.Count);
            CollectionAssert.AreEqual(id.Current.Public, pins[0]);
            Assert.IsTrue(SecureTcpClient.TryParsePins(null, out pins, out _));
            Assert.AreEqual(0, pins.Count);

            string privateText = KeyText.Private(id.Current.Private);
            Assert.IsFalse(SecureTcpClient.TryParsePins(new[] { privateText }, out pins, out problem));
            Assert.IsNull(pins);
            StringAssert.Contains("PRIVATE", problem);
            StringAssert.DoesNotContain(privateText, problem);
            StringAssert.DoesNotContain(Convert.ToBase64String(id.Current.Private), problem);
            foreach (string bad in new[] { "smpub1:", "smpub1:AAAA", "smpub1:!!!!", "hello", Convert.ToBase64String(id.Current.Public), "smpub1:" + Convert.ToBase64String(new byte[31]) })
                Assert.IsFalse(SecureTcpClient.TryParsePins(new[] { id.PublicKeyText, bad }, out pins, out _), bad);
        }

        [Test]
        public void AnImpostorHub_IsAPinMismatch_TerminalAndDistinctFromAnyNetworkError()
        {
            ServerIdentity real = ServerIdentity.Generate();
            ServerIdentity other = ServerIdentity.Generate();
            using (ClusterHubRig rig = ClusterHubRig.Start(identity: other))
            {
                var client = new SecureTcpClient(Fast(), rig.City1(), ClusterKit.Pins(real));
                ConnectResult r = client.Connect("127.0.0.1", rig.Port, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.PinMismatch, r.Outcome, r.Detail);
                Assert.IsTrue(r.Terminal, "never retried with the same configuration");
                Assert.IsFalse(r.RefusedByHub);
                Assert.IsTrue(WaitHandshakeRejected(rig));
            }
            // nothing listens: a NETWORK error, not terminal, not a pin problem
            int port = FreePort();
            var c2 = new SecureTcpClient(Fast(), Creds(), ClusterKit.Pins(real));
            ConnectResult n = c2.Connect("127.0.0.1", port, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener());
            Assert.AreEqual(ConnectOutcome.NetworkError, n.Outcome, n.Detail);
            Assert.IsFalse(n.Terminal);
            Assert.AreNotEqual(ConnectOutcome.PinMismatch, n.Outcome);
        }

        private static bool WaitHandshakeRejected(ClusterHubRig rig) => ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.Handshake) >= 1);

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        [Test]
        public void SeveralPins_TheCurrentAndRetiredKeys_TheNodeTriesEachAndNeverFallsBackToAnUnpinnedKey()
        {
            ServerIdentity oldId = ServerIdentity.Generate();
            ServerIdentity newId = ServerIdentity.Generate();
            // the hub rotated: its current key is new, the retired one is still accepted
            ServerIdentity hubId = ServerIdentity.FromText(KeyText.Private(newId.Current.Private), new[] { KeyText.Private(oldId.Current.Private) });
            using (ClusterHubRig rig = ClusterHubRig.Start(identity: hubId))
            {
                foreach (byte[][] pins in new[]
                {
                    new[] { oldId.Current.Public },                                          // an old node that pins the retired key
                    new[] { newId.Current.Public },                                          // an updated node
                    new[] { ServerIdentity.Generate().Current.Public, newId.Current.Public }, // a wrong key first, then the right one
                    new[] { ServerIdentity.Generate().Current.Public, oldId.Current.Public },
                })
                {
                    var client = new SecureTcpClient(Fast(), rig.City1(), pins);
                    var l = new ClusterTestClientListener();
                    ConnectResult r = client.Connect("127.0.0.1", rig.Port, NodeIds.NewIncarnationId(), 0, l);
                    Assert.IsTrue(r.Connected, r.Detail);
                    r.Link.Close(LinkCloseReason.Application);
                    Assert.IsTrue(r.Link.WaitClosed(5000));
                }
                // only unknown pins: PinMismatch (after trying each)
                var wrong = new SecureTcpClient(Fast(), rig.City1(), new[] { ServerIdentity.Generate().Current.Public, ServerIdentity.Generate().Current.Public });
                ConnectResult bad = wrong.Connect("127.0.0.1", rig.Port, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.PinMismatch, bad.Outcome);
                Assert.IsTrue(bad.Terminal);
            }
        }

        // ------------------------------------------------------------------ what a hostile or broken hub can answer

        [Test]
        public void TheHellosAnswer_EveryKindOfWrongAnswer_IsClassifiedAndNeverThrows()
        {
            ServerIdentity id = ServerIdentity.Generate();
            var cases = new List<Tuple<string, Action<Socket>, ConnectOutcome>>
            {
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("one byte Reject (key not held)", s => { FakeHub.ReadFrame(s); FakeHub.WriteFrame(s, new[] { SecureChannelProtocol.TypeReject }); }, ConnectOutcome.PinMismatch),
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("one byte Outdated", s => { FakeHub.ReadFrame(s); FakeHub.WriteFrame(s, new[] { SecureChannelProtocol.TypeOutdated }); }, ConnectOutcome.ChannelVersionMismatch),
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("one byte Busy", s => { FakeHub.ReadFrame(s); FakeHub.WriteFrame(s, new[] { SecureChannelProtocol.TypeBusy }); }, ConnectOutcome.HubProtocolError),
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("one unknown byte", s => { FakeHub.ReadFrame(s); FakeHub.WriteFrame(s, new byte[] { 0x7F }); }, ConnectOutcome.HubProtocolError),
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("a reply of random bytes", s => { FakeHub.ReadFrame(s); FakeHub.WriteFrame(s, ClusterKit.Bytes(SecureChannelProtocol.ReplySize, 3)); }, ConnectOutcome.PinMismatch),
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("a reply of the right length from a stranger", s =>
                {
                    byte[] hello = FakeHub.ReadFrame(s);
                    var stranger = new SecureResponder(ServerIdentity.Generate().Accepted, NodeRoles.Prologue(NodeRole.City));
                    // the stranger cannot even open the hello: it sends what a reply looks like
                    FakeHub.WriteFrame(s, new byte[SecureChannelProtocol.ReplySize]);
                }, ConnectOutcome.PinMismatch),
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("a header that promises 4 GiB", s => { FakeHub.ReadFrame(s); s.Send(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }); Thread.Sleep(500); }, ConnectOutcome.HubProtocolError),
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("a reply over the 256 byte cap", s => { FakeHub.ReadFrame(s); s.Send(new byte[] { 0, 0, 1, 1 }); Thread.Sleep(500); }, ConnectOutcome.HubProtocolError),
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("a zero length frame", s => { FakeHub.ReadFrame(s); s.Send(new byte[] { 0, 0, 0, 0 }); Thread.Sleep(500); }, ConnectOutcome.HubProtocolError),
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("close without a word", s => { FakeHub.ReadFrame(s); }, ConnectOutcome.NetworkError),
                Tuple.Create<string, Action<Socket>, ConnectOutcome>("close before reading", s => { }, ConnectOutcome.NetworkError),
            };
            foreach (var c in cases)
            {
                using (var hub = new FakeHub(c.Item2))
                {
                    ConnectResult r = ConnectTo(hub, id, o => o.HandshakeTimeoutMs = 3000);
                    Assert.AreEqual(c.Item3, r.Outcome, c.Item1 + ": " + r.Detail);
                    Assert.IsNull(r.Link, c.Item1);
                    Assert.IsFalse(r.Connected);
                }
            }
        }

        [Test]
        public void TheNodeHello_TheNodeSends_IsExactlyTheSpecs_AndItsProofVerifiesOnThatChannel()
        {
            ServerIdentity id = ServerIdentity.Generate();
            var seen = new Seen();
            using (var done = new ManualResetEventSlim(false))
            using (FakeHub hub = Hub(id, seen, (s, session) => SendSealed(s, session, HandshakeCodec.Encode(new Reject(RejectReason.Auth))), NodeRole.Dungeon))
            {
                NodeCredentials creds = Creds("dungeon-3", NodeRole.Dungeon, 12);
                string inc = NodeIds.NewIncarnationId();
                SecureTcpOptions o = Fast();
                o.BuildId = "build-x:1";
                o.ProtocolVersion = 9;
                var client = new SecureTcpClient(o, creds, ClusterKit.Pins(id));
                ConnectResult r = client.Connect("127.0.0.1", hub.Port, inc, 77, new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.RejectedAuth, r.Outcome);
                Assert.IsNotNull(seen.Hello);
                Assert.AreEqual(9, seen.Hello.ProtocolVersion);
                Assert.AreEqual("build-x:1", seen.Hello.BuildId);
                Assert.AreEqual("dungeon-3", seen.Hello.NodeId);
                Assert.AreEqual("dungeon", seen.Hello.Role);
                Assert.AreEqual(12u, seen.Hello.Serial);
                Assert.AreEqual("k1", seen.Hello.Kid);
                Assert.AreEqual(inc, seen.Hello.IncarnationId);
                Assert.AreEqual(77UL, seen.Hello.ClaimedGeneration);
                byte[] nodeSecret = Enumerable.Range(0, 32).Select(i => (byte)(i + 50)).ToArray();
                Assert.IsTrue(NodeAuth.VerifyProof(nodeSecret, seen.Binding, "dungeon-3", "dungeon", 12, seen.Hello.Proof), "the proof binds THIS channel");
                Assert.IsFalse(NodeAuth.VerifyProof(nodeSecret, new byte[32], "dungeon-3", "dungeon", 12, seen.Hello.Proof));
            }
        }

        [Test]
        public void EveryRejectAndShutdown_IsMappedToItsOutcome_AndOnlyFencedIsTerminal()
        {
            ServerIdentity id = ServerIdentity.Generate();
            var cases = new List<Tuple<byte[], ConnectOutcome, bool>>
            {
                Tuple.Create(HandshakeCodec.Encode(new Reject(RejectReason.Version)), ConnectOutcome.RejectedVersion, false),
                Tuple.Create(HandshakeCodec.Encode(new Reject(RejectReason.Auth)), ConnectOutcome.RejectedAuth, false),
                Tuple.Create(HandshakeCodec.Encode(new Reject(RejectReason.Busy)), ConnectOutcome.RejectedBusy, false),
                Tuple.Create(HandshakeCodec.Encode(new Reject(RejectReason.Fenced)), ConnectOutcome.RejectedFenced, true),
                Tuple.Create(HandshakeCodec.Encode(new Reject(RejectReason.Maintenance)), ConnectOutcome.RejectedMaintenance, false),
                Tuple.Create(HandshakeCodec.Encode(new HandshakeShutdown { Reason = HandshakeShutdownReason.Fenced }), ConnectOutcome.HubShutdown, true),
                Tuple.Create(HandshakeCodec.Encode(new HandshakeShutdown { Reason = HandshakeShutdownReason.Drain }), ConnectOutcome.HubShutdown, false),
                Tuple.Create(HandshakeCodec.Encode(new HandshakeShutdown { Reason = HandshakeShutdownReason.HubStopping }), ConnectOutcome.HubShutdown, false),
                Tuple.Create(HandshakeCodec.Encode(new HandshakeShutdown { Reason = HandshakeShutdownReason.Revoked }), ConnectOutcome.HubShutdown, false),
            };
            foreach (var c in cases)
            {
                byte[] answer = c.Item1;
                using (FakeHub hub = Hub(id, null, (s, session) => SendSealed(s, session, answer)))
                {
                    ConnectResult r = ConnectTo(hub, id);
                    Assert.AreEqual(c.Item2, r.Outcome, Hex.Encode(c.Item1));
                    Assert.AreEqual(c.Item3, r.Terminal, c.Item2.ToString());
                    Assert.IsTrue(r.RefusedByHub);
                    if (r.Outcome == ConnectOutcome.HubShutdown)
                        Assert.AreEqual((HandshakeShutdownReason)answer[1], r.ShutdownReason);
                }
            }
        }

        [Test]
        public void ABadWelcome_IsAProtocolError_NeverALink()
        {
            ServerIdentity id = ServerIdentity.Generate();
            Welcome ok = GoodWelcome();
            byte[] good = HandshakeCodec.Encode(ok);
            Func<Action<Welcome>, byte[]> make = m =>
            {
                Welcome w = GoodWelcome();
                m(w);
                return HandshakeCodec.Encode(w);
            };
            var answers = new List<Tuple<string, byte[]>>
            {
                Tuple.Create("zero lease", make(w => w.TLeaseMs = 0)),
                Tuple.Create("zero heartbeat", make(w => w.THbMs = 0)),
                Tuple.Create("a day-long rpc", make(w => w.TRpcMs = 86_400_000)),
                Tuple.Create("a message limit above the node's own", make(w => w.MaxMessageBytes = (uint)LinkLimits.DefaultMaxMessageBytes + 1)),
                Tuple.Create("a message limit below the minimum", make(w => w.MaxMessageBytes = 100)),
                Tuple.Create("no instance id", make(w => w.HubInstanceId = "")),
                Tuple.Create("a trailing byte", good.Concat(new byte[] { 0 }).ToArray()),
                Tuple.Create("truncated", good.Take(good.Length - 1).ToArray()),
                Tuple.Create("just the opcode", new[] { HandshakeOps.Welcome }),
                Tuple.Create("an unknown opcode", new byte[] { 0x55, 1, 2, 3 }),
                Tuple.Create("an empty record", new byte[0]),
                Tuple.Create("a link opcode", new byte[] { 0x10, 1 }),
            };
            foreach (var a in answers)
            {
                byte[] bytes = a.Item2;
                using (FakeHub hub = Hub(id, null, (s, session) => SendSealed(s, session, bytes)))
                {
                    ConnectResult r = ConnectTo(hub, id);
                    Assert.AreEqual(ConnectOutcome.HubProtocolError, r.Outcome, a.Item1 + ": " + r.Detail);
                    Assert.IsNull(r.Link);
                    Assert.IsFalse(r.Terminal, "a broken hub is retried with the backoff");
                }
            }
            // an answer that does not open at all (tampered), and an oversized one
            using (FakeHub hub = Hub(id, null, (s, session) =>
            {
                byte[] frame = session.Seal(good);
                frame[frame.Length - 1] ^= 1;
                FakeHub.WriteFrame(s, frame);
            }))
                Assert.AreEqual(ConnectOutcome.HubProtocolError, ConnectTo(hub, id).Outcome);
            using (FakeHub hub = Hub(id, null, (s, session) => { s.Send(new byte[] { 0, 0, 4, 1 }); Thread.Sleep(500); }))
                Assert.AreEqual(ConnectOutcome.HubProtocolError, ConnectTo(hub, id).Outcome, "an answer frame over 1 KiB is refused on its header");
        }

        [Test]
        public void AGoodWelcome_GivesALinkWithTheHubsNumbers_AndASmallerMessageLimitIsHonoured()
        {
            ServerIdentity id = ServerIdentity.Generate();
            using (var done = new ManualResetEventSlim(false))
            using (FakeHub hub = Hub(id, null, (s, session) =>
            {
                Welcome w = GoodWelcome(42, 3000);
                w.MaxMessageBytes = 100 * 1024;
                w.Resumed = true;
                SendSealed(s, session, HandshakeCodec.Encode(w));
                done.Wait(5000);
            }))
            {
                var l = new ClusterTestClientListener();
                // a node of the transport-only profile (a message layer with its own, larger limit: tests and tools); a node of the LINK profile (4 MiB, what the Link codecs enforce) refuses any other announcement
                ConnectResult r = ConnectTo(hub, id, o => o.MaxMessageBytes = 256 * 1024, null, l);
                Assert.IsTrue(r.Connected, r.Detail);
                Assert.AreEqual(42UL, r.Link.LinkId);
                Assert.AreEqual(42UL, r.Welcome.NodeSessionId);
                Assert.IsTrue(r.Welcome.Resumed);
                Assert.AreEqual("city-1", r.Link.NodeId);
                Assert.AreEqual(3000u, r.Welcome.THbMs);
                Assert.IsTrue(r.Link.IsOpen);
                Assert.AreEqual(EnqueueResult.TooLarge, r.Link.Send(new byte[100 * 1024 + 1], LinkPriority.Save), "the hub's limit (smaller than the node's own) is the one that counts");
                Assert.AreEqual(EnqueueResult.Queued, r.Link.Send(new byte[100 * 1024], LinkPriority.Save));
                done.Set();
                r.Link.Close(LinkCloseReason.Application);
                Assert.IsTrue(r.Link.WaitClosed(5000));
            }
        }

        // ------------------------------------------------------------------ deadlines: a caller is never blocked for long

        [Test]
        public void ASilentHub_EndsInAHandshakeTimeout_OnTime()
        {
            ServerIdentity id = ServerIdentity.Generate();
            using (var done = new ManualResetEventSlim(false))
            using (var hub = new FakeHub(s => done.Wait(10_000)))
            {
                var sw = Stopwatch.StartNew();
                ConnectResult r = ConnectTo(hub, id, o => o.HandshakeTimeoutMs = 500);
                Assert.AreEqual(ConnectOutcome.HandshakeTimeout, r.Outcome, r.Detail);
                Assert.GreaterOrEqual(sw.ElapsedMilliseconds, 400);
                Assert.Less(sw.ElapsedMilliseconds, 3000, "bounded by HandshakeTimeoutMs, not by the hub");
                Assert.IsFalse(r.Terminal);
                done.Set();
            }
        }

        [Test]
        public void AHubThatStallsAfterTheHandshake_EndsInAHandshakeTimeout_TooAndAHubThatDripsDoesNotExtendIt()
        {
            ServerIdentity id = ServerIdentity.Generate();
            using (var done = new ManualResetEventSlim(false))
            using (FakeHub hub = Hub(id, null, (s, session) => done.Wait(10_000)))
            {
                var sw = Stopwatch.StartNew();
                ConnectResult r = ConnectTo(hub, id, o => o.HandshakeTimeoutMs = 600);
                Assert.AreEqual(ConnectOutcome.HandshakeTimeout, r.Outcome);
                Assert.Less(sw.ElapsedMilliseconds, 3500);
                done.Set();
            }
            using (FakeHub hub = Hub(id, null, (s, session) =>
            {
                byte[] frame = Framing.Wrap(session.Seal(HandshakeCodec.Encode(GoodWelcome())));
                for (int i = 0; i < frame.Length; i++)
                {
                    try
                    {
                        s.Send(new[] { frame[i] });
                    }
                    catch (SocketException)
                    {
                        return;
                    }
                    Thread.Sleep(40);
                }
            }))
            {
                var sw = Stopwatch.StartNew();
                ConnectResult r = ConnectTo(hub, id, o => o.HandshakeTimeoutMs = 700);
                Assert.AreEqual(ConnectOutcome.HandshakeTimeout, r.Outcome, "one byte per 40 ms is a drip, not progress");
                Assert.Less(sw.ElapsedMilliseconds, 3500);
            }
        }

        [Test]
        public void ACallerCanCancel_AtOnce_AndBeforeAnything_NeverWaitingForTheTimeouts()
        {
            ServerIdentity id = ServerIdentity.Generate();
            using (var done = new ManualResetEventSlim(false))
            using (var hub = new FakeHub(s => done.Wait(10_000)))
            {
                var sw = Stopwatch.StartNew();
                ConnectResult before = ConnectTo(hub, id, o => o.HandshakeTimeoutMs = 60_000, stop: () => true);
                Assert.AreEqual(ConnectOutcome.Cancelled, before.Outcome);
                Assert.Less(sw.ElapsedMilliseconds, 1000);
                Assert.IsFalse(before.Terminal);

                int polls = 0;
                sw.Restart();
                ConnectResult during = ConnectTo(hub, id, o =>
                {
                    o.HandshakeTimeoutMs = 60_000;
                    o.ConnectTimeoutMs = 60_000;
                }, stop: () => Interlocked.Increment(ref polls) > 20);
                Assert.AreEqual(ConnectOutcome.Cancelled, during.Outcome, during.Detail);
                Assert.Less(sw.ElapsedMilliseconds, 3000, "cancelled during the handshake, long before the 60 s timeout");
                done.Set();
            }
        }

        [Test]
        public void AnAddressThatNeverAnswers_NeverBlocksBeyondTheConnectTimeout()
        {
            // 192.0.2.0/24 is TEST-NET-1: nothing answers (or the sandbox refuses the route at once: both are "could not connect")
            ServerIdentity id = ServerIdentity.Generate();
            var client = new SecureTcpClient(Fast(), Creds(), ClusterKit.Pins(id));
            SecureTcpOptions o = Fast();
            o.ConnectTimeoutMs = 400;
            client = new SecureTcpClient(o, Creds(), ClusterKit.Pins(id));
            var sw = Stopwatch.StartNew();
            ConnectResult r = client.Connect("192.0.2.1", 7000, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener());
            Assert.Less(sw.ElapsedMilliseconds, 3000);
            Assert.IsTrue(r.Outcome == ConnectOutcome.ConnectTimeout || r.Outcome == ConnectOutcome.NetworkError, r.Outcome.ToString());
            Assert.IsFalse(r.Terminal);
        }

        [Test]
        public void ANameThatDoesNotResolve_IsANetworkErrorOrATimeout_AndLocalhostWorks()
        {
            ServerIdentity id = ServerIdentity.Generate();
            using (ClusterHubRig rig = ClusterHubRig.Start(identity: id))
            {
                SecureTcpOptions o = Fast();
                o.ConnectTimeoutMs = 1500;
                var client = new SecureTcpClient(o, rig.City1(), ClusterKit.Pins(id));
                var sw = Stopwatch.StartNew();
                ConnectResult r = client.Connect("no-such-host.invalid", rig.Port, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener());
                Assert.IsTrue(r.Outcome == ConnectOutcome.NetworkError || r.Outcome == ConnectOutcome.ConnectTimeout, r.Outcome.ToString());
                Assert.Less(sw.ElapsedMilliseconds, 5000);

                ConnectResult ok = client.Connect("localhost", rig.Port, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener());
                Assert.IsTrue(ok.Connected, "a name goes through DNS: " + ok.Detail);
                ok.Link.Close(LinkCloseReason.Application);
            }
        }

        // ------------------------------------------------------------------ the link of a node

        [Test]
        public void TheNodesIdleTimeout_IsDerivedFromTheWelcomesHeartbeat_WhenNoneIsConfigured()
        {
            ServerIdentity id = ServerIdentity.Generate();
            using (var done = new ManualResetEventSlim(false))
            using (FakeHub hub = Hub(id, null, (s, session) =>
            {
                SendSealed(s, session, HandshakeCodec.Encode(GoodWelcome(5, 500))); // T_hb 500 ms (the smallest a node with the default pump of 1 s accepts: idle >= T_hb + pump): 3 x = 1.5 s of silence is a dead hub
                done.Wait(10_000);
            }))
            {
                var l = new ClusterTestClientListener();
                ConnectResult r = ConnectTo(hub, id, o => o.IdleTimeoutMs = 0, null, l);
                Assert.IsTrue(r.Connected);
                var sw = Stopwatch.StartNew();
                Assert.IsTrue(l.WaitClosed(5000), "the silent hub was noticed");
                Assert.AreEqual(LinkCloseReason.IdleTimeout, l.LastClose);
                Assert.GreaterOrEqual(sw.ElapsedMilliseconds, 1000);
                Assert.Less(sw.ElapsedMilliseconds, 4000);
                done.Set();
            }
        }

        [Test]
        public void ABrokenStreamAfterTheWelcome_ClosesTheLinkWithTheRightReason_AndOnClosedRunsOnce()
        {
            ServerIdentity id = ServerIdentity.Generate();
            var scripts = new List<Tuple<string, Action<Socket, SecureSession>, LinkCloseReason>>
            {
                Tuple.Create<string, Action<Socket, SecureSession>, LinkCloseReason>("garbage frame", (s, ss) => FakeHub.WriteFrame(s, ClusterKit.Bytes(60, 1)), LinkCloseReason.ChannelFailure),
                Tuple.Create<string, Action<Socket, SecureSession>, LinkCloseReason>("oversized frame", (s, ss) => s.Send(new byte[] { 0, 0, 0x40, 0 }), LinkCloseReason.BadFrame),
                Tuple.Create<string, Action<Socket, SecureSession>, LinkCloseReason>("zero length frame", (s, ss) => s.Send(new byte[] { 0, 0, 0, 0 }), LinkCloseReason.BadFrame),
                Tuple.Create<string, Action<Socket, SecureSession>, LinkCloseReason>("a chunk of nothing", (s, ss) => SendSealed(s, ss, LinkRecordFormat.ChunkRecord(LinkRecordFormat.Last, 9, 4, 5, new byte[10], 0, 10)), LinkCloseReason.ReassemblyViolation),
                Tuple.Create<string, Action<Socket, SecureSession>, LinkCloseReason>("hub closes", (s, ss) => { }, LinkCloseReason.PeerClosed),
            };
            foreach (var sc in scripts)
            {
                Action<Socket, SecureSession> body = sc.Item2;
                using (FakeHub hub = Hub(id, null, (s, session) =>
                {
                    SendSealed(s, session, HandshakeCodec.Encode(GoodWelcome()));
                    Thread.Sleep(50);
                    body(s, session);
                    Thread.Sleep(300);
                }))
                {
                    var l = new ClusterTestClientListener();
                    ConnectResult r = ConnectTo(hub, id, null, null, l);
                    Assert.IsTrue(r.Connected, sc.Item1);
                    Assert.IsTrue(l.WaitClosed(5000), sc.Item1);
                    Assert.AreEqual(sc.Item3, l.LastClose, sc.Item1);
                    Assert.IsTrue(r.Link.WaitClosed(5000));
                    Thread.Sleep(50);
                    Assert.AreEqual(1, l.ClosedCount, "exactly once: " + sc.Item1);
                    Assert.IsFalse(r.Link.IsOpen);
                    Assert.AreEqual(EnqueueResult.Closed, r.Link.Send(new byte[] { 1 }, LinkPriority.Control));
                    Assert.AreEqual(sc.Item3, r.Link.CloseReason);
                }
            }
        }

        [Test]
        public void TheNodesQueue_IsBounded_WhenTheHubNeverReads_AndTheLinkIsClosedAndReported()
        {
            ServerIdentity id = ServerIdentity.Generate();
            using (var done = new ManualResetEventSlim(false))
            using (FakeHub hub = Hub(id, null, (s, session) =>
            {
                Welcome w = GoodWelcome();
                w.MaxMessageBytes = 256 * 1024;
                SendSealed(s, session, HandshakeCodec.Encode(w));
                done.Wait(30_000); // never reads again
            }))
            {
                var l = new ClusterTestClientListener();
                ConnectResult r = ConnectTo(hub, id, o =>
                {
                    o.MaxMessageBytes = 256 * 1024;
                    o.MaxSendQueueBytes = 1024 * 1024;
                    o.MaxSendQueueMessages = 32;
                    o.WriteTimeoutMs = 2000;
                }, null, l);
                Assert.IsTrue(r.Connected);
                long max = 0;
                EnqueueResult last = EnqueueResult.Queued;
                var sw = Stopwatch.StartNew();
                byte[] m = ClusterKit.Message(200 * 1024, 4);
                while (sw.ElapsedMilliseconds < 20_000 && r.Link.IsOpen)
                {
                    last = r.Link.Send(m, LinkPriority.Save);
                    max = Math.Max(max, r.Link.QueuedBytes);
                    if (last != EnqueueResult.Queued)
                        break;
                    Thread.Sleep(1);
                }
                Assert.IsTrue(l.WaitClosed(15_000), "closed");
                Assert.LessOrEqual(max, 1024 * 1024 + 256 * 1024, "the queue stayed within its cap");
                Assert.IsTrue(l.LastClose == LinkCloseReason.SendQueueFull || l.LastClose == LinkCloseReason.WriteTimeout, l.LastClose.ToString());
                Assert.IsTrue(r.Link.WaitClosed(5000));
                Assert.AreEqual(0, r.Link.QueuedBytes, "released");
                done.Set();
            }
        }

        [Test]
        public void ClosingALink_IsIdempotent_AndAnyThreadMayDoIt_AndTheListenerThatThrowsDoesNotKillTheThread()
        {
            ServerIdentity id = ServerIdentity.Generate();
            using (ClusterHubRig rig = ClusterHubRig.Start(identity: id))
            {
                var l = new ClusterTestClientListener { OnMessageHook = (lk, m) => throw new InvalidOperationException("node bug") };
                ConnectResult r = rig.Connect(rig.City1(), l);
                Assert.IsTrue(r.Connected);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                rig.Server.TryGetLink("city-1", out ILink hub);
                hub.Send(new byte[] { 9, 9, 9 }, LinkPriority.Control); // the node's listener throws on it
                Assert.IsTrue(l.WaitClosed(5000));
                Assert.AreEqual(LinkCloseReason.ListenerFault, l.LastClose);
                var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() => r.Link.Close(LinkCloseReason.Application))).ToList();
                threads.ForEach(t => t.Start());
                threads.ForEach(t => t.Join());
                Assert.IsTrue(r.Link.WaitClosed(5000));
                Assert.AreEqual(1, l.ClosedCount);
                Assert.AreEqual(LinkCloseReason.ListenerFault, r.Link.CloseReason, "the first reason wins");

                var l2 = new ClusterTestClientListener();
                ConnectResult r2 = rig.Connect(rig.City1(), l2);
                Assert.IsTrue(r2.Connected);
                r2.Link.Close(LinkCloseReason.Application);
                r2.Link.Close(LinkCloseReason.None);
                Assert.IsTrue(r2.Link.WaitClosed(5000));
                Assert.AreEqual(1, l2.ClosedCount);
                Assert.AreEqual(LinkCloseReason.Application, r2.Link.CloseReason);
            }
        }

        [Test]
        public void CloseAfterFlush_OnTheNode_DeliversWhatIsQueuedFirst()
        {
            ServerIdentity id = ServerIdentity.Generate();
            using (ClusterHubRig rig = ClusterHubRig.Start(identity: id))
            {
                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), l);
                Assert.IsTrue(r.Connected);
                for (int i = 0; i < 5; i++)
                    r.Link.Send(ClusterKit.Message(50_000, i), LinkPriority.Save);
                r.Link.CloseAfterFlush(LinkCloseReason.Drain, 10_000);
                Assert.IsTrue(r.Link.WaitClosed(15_000));
                Assert.IsTrue(rig.Listener.WaitMessages(5), "all five messages were delivered before the close: " + rig.Listener.MessageCount);
                Assert.AreEqual(LinkCloseReason.Drain, r.Link.CloseReason);
            }
        }

        [Test]
        public void ManyConnectCloseCycles_FromTheNode_LeakNoThread()
        {
            ServerIdentity id = ServerIdentity.Generate();
            using (ClusterHubRig rig = ClusterHubRig.Start(identity: id))
            {
                int before = Process.GetCurrentProcess().Threads.Count;
                SecureTcpClient client = rig.Client(rig.City1());
                for (int i = 0; i < 150; i++)
                {
                    var l = new ClusterTestClientListener();
                    ConnectResult r = client.Connect("127.0.0.1", rig.Port, NodeIds.NewIncarnationId(), 0, l);
                    Assert.IsTrue(r.Connected, "cycle " + i + ": " + r.Detail);
                    r.Link.Close(LinkCloseReason.Application);
                    Assert.IsTrue(r.Link.WaitClosed(5000));
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.LiveThreadCount == 1 && rig.Server.ConnectionCount == 0, 10_000));
                Assert.IsTrue(ClusterKit.WaitFor(() => Process.GetCurrentProcess().Threads.Count <= before + 4, 10_000), "OS threads before " + before + ", now " + Process.GetCurrentProcess().Threads.Count);
            }
        }

        [Test]
        public void TheNodeSurvivesAHubRestart_ByReconnectingWithItsPolicy_AndTheGenerationItClaimsIsKept()
        {
            ServerIdentity id = ServerIdentity.Generate();
            int port = FreePort();
            var policy = new ReconnectPolicy(5, 60, new DeterministicRandom("restart"));
            // the same cluster secrets the rig will load, so that the node can authenticate once the hub is up
            ClusterSecrets cluster = ClusterSecrets.Create("k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray());
            NodeCredentials creds = NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", cluster.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1));
            SecureTcpClient client = new SecureTcpClient(Fast(), creds, ClusterKit.Pins(id));
            string incarnation = NodeIds.NewIncarnationId();
            var attemptsWhileDown = 0;
            ClusterHubRig rig = null;
            var sw = Stopwatch.StartNew();
            try
            {
                while (sw.ElapsedMilliseconds < 20_000)
                {
                    var l = new ClusterTestClientListener();
                    ConnectResult r = client.Connect("127.0.0.1", port, incarnation, 5, l);
                    if (r.Connected)
                    {
                        policy.NoteConnected();
                        Assert.IsNotNull(rig, "it connected only after the hub came up");
                        Assert.IsTrue(ClusterKit.WaitFor(() => rig.Admitter.Seen.Any()));
                        rig.Admitter.Seen.TryPeek(out AuthenticatedNode n);
                        Assert.AreEqual(5UL, n.ClaimedGeneration, "the claim is the generation the node holds, not 0");
                        Assert.AreEqual(incarnation, n.IncarnationId);
                        r.Link.Close(LinkCloseReason.Application);
                        break;
                    }
                    Assert.AreEqual(ConnectOutcome.NetworkError, r.Outcome, r.Detail);
                    Assert.IsFalse(r.Terminal);
                    attemptsWhileDown++;
                    if (attemptsWhileDown == 4)
                        rig = ClusterHubRig.Start(o => o.Port = port, identity: id);
                    Thread.Sleep(policy.NextDelayMs());
                }
                Assert.IsNotNull(rig);
                Assert.GreaterOrEqual(attemptsWhileDown, 4);
                Assert.Less(sw.ElapsedMilliseconds, 15_000, "a handful of backoff delays of at most 60 ms each");
                Assert.LessOrEqual(policy.CurrentCeilingMs, 60);
            }
            finally
            {
                rig?.Dispose();
            }
        }

        // ------------------------------------------------------------------ the reconnect policy

        private sealed class FixedRandom : IRandomSource
        {
            private readonly byte value;

            public FixedRandom(byte value)
            {
                this.value = value;
            }

            public void GetBytes(byte[] buffer)
            {
                for (int i = 0; i < buffer.Length; i++)
                    buffer[i] = value;
            }
        }

        [Test]
        public void TheBackoffCeiling_DoublesUpToTheCap_AndFullJitterStaysInsideIt()
        {
            var p = new ReconnectPolicy(100, 1000, new DeterministicRandom("j"));
            int[] expected = { 100, 200, 400, 800, 1000, 1000, 1000 };
            foreach (int ceiling in expected)
            {
                Assert.AreEqual(ceiling, p.CurrentCeilingMs);
                int d = p.NextDelayMs();
                Assert.GreaterOrEqual(d, 0);
                Assert.LessOrEqual(d, ceiling);
            }
            Assert.AreEqual(7, p.Attempt);
            // the extremes of the random source
            var zero = new ReconnectPolicy(100, 1000, new FixedRandom(0));
            var max = new ReconnectPolicy(100, 1000, new FixedRandom(0xFF));
            for (int i = 0; i < 6; i++)
            {
                Assert.AreEqual(0, zero.NextDelayMs());
                Assert.AreEqual(Math.Min(100 << i, 1000), max.NextDelayMs(), "all-ones randomness gives the ceiling, never above it");
            }
        }

        [Test]
        public void TheBackoff_IsDeterministicUnderASeed_AndDifferentSeedsDiffer_AndItSpreadsFleets()
        {
            Func<string, int[]> run = seed =>
            {
                var p = new ReconnectPolicy(250, 10_000, new DeterministicRandom(seed));
                return Enumerable.Range(0, 12).Select(_ => p.NextDelayMs()).ToArray();
            };
            CollectionAssert.AreEqual(run("a"), run("a"), "the same seed replays the same delays");
            CollectionAssert.AreNotEqual(run("a"), run("b"));
            // a fleet that lost the hub together does not come back together: the delays of 500 nodes' third attempt cover the whole [0, ceiling]
            var delays = new List<int>();
            for (int node = 0; node < 500; node++)
            {
                var p = new ReconnectPolicy(250, 10_000, new DeterministicRandom("node" + node));
                p.NextDelayMs();
                p.NextDelayMs();
                delays.Add(p.NextDelayMs()); // ceiling 1000
            }
            Assert.Less(delays.Min(), 60);
            Assert.Greater(delays.Max(), 940);
            Assert.That(delays.Average(), Is.InRange(430.0, 570.0), "uniform: the mean is half the ceiling");
            Assert.Greater(delays.Distinct().Count(), 300, "not clustered on a few values");
        }

        [Test]
        public void TheBackoff_ResetsOnlyAfterAStableLink_ANodeThatFlapsKeepsBackingOff()
        {
            long now = 0;
            var p = new ReconnectPolicy(100, 1000, new FixedRandom(0), 1000, () => now);
            p.NextDelayMs();
            p.NextDelayMs();
            Assert.AreEqual(2, p.Attempt);
            p.NoteConnected();
            now = 500;
            p.NoteLinkEnded(); // up for 500 ms only: a flap
            Assert.AreEqual(2, p.Attempt, "a flapping link does not reset the backoff");
            p.NoteConnected();
            now = 600;
            p.NoteLinkEnded();
            Assert.AreEqual(2, p.Attempt);
            p.NoteConnected();
            now = 5000;
            p.NoteLinkEnded(); // up for 4.4 s: stable
            Assert.AreEqual(0, p.Attempt);
            Assert.AreEqual(100, p.CurrentCeilingMs);
            p.NextDelayMs();
            p.NoteLinkEnded(); // never connected: nothing to judge
            Assert.AreEqual(1, p.Attempt);
            p.Reset();
            Assert.AreEqual(0, p.Attempt);
        }

        [Test]
        public void TheBackoff_NeverOverflows_AndValidatesItsArguments()
        {
            var p = new ReconnectPolicy(1, int.MaxValue, new DeterministicRandom("o"));
            for (int i = 0; i < 1000; i++)
            {
                int d = p.NextDelayMs();
                Assert.GreaterOrEqual(d, 0);
                Assert.LessOrEqual(d, int.MaxValue);
            }
            Assert.LessOrEqual(p.Attempt, 62);
            Assert.AreEqual(int.MaxValue, p.CurrentCeilingMs);
            Assert.Throws<ArgumentOutOfRangeException>(() => new ReconnectPolicy(0, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ReconnectPolicy(10, 9));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ReconnectPolicy(10, 20, null, -1));
            var same = new ReconnectPolicy(7, 7, new FixedRandom(0xFF));
            Assert.AreEqual(7, same.NextDelayMs());
            Assert.AreEqual(7, same.NextDelayMs());
        }

        [Test]
        public void TheSecretsAndKeysOfANode_NeverReachAConnectResultsText()
        {
            ServerIdentity id = ServerIdentity.Generate();
            NodeCredentials creds = Creds();
            string secretHex = Hex.Encode(Enumerable.Range(0, 32).Select(i => (byte)(i + 50)).ToArray());
            var texts = new List<string>();
            using (FakeHub hub = Hub(id, null, (s, session) => SendSealed(s, session, HandshakeCodec.Encode(new Reject(RejectReason.Auth)))))
                texts.Add(ConnectTo(hub, id, null, creds).Detail);
            using (var hub = new FakeHub(s => { }))
                texts.Add(ConnectTo(hub, id, null, creds).Detail);
            texts.Add(creds.ToString());
            foreach (string t in texts)
            {
                StringAssert.DoesNotContain(secretHex, t);
                StringAssert.DoesNotContain(Hex.Encode(id.Current.Public), t);
            }
        }
    }
}
#endif
