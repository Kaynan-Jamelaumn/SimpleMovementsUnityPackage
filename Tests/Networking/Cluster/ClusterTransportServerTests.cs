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
using GameNet.Diagnostics;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The hub side of the secure TCP link over REAL loopback sockets: admission at accept (allow-list, unauthenticated cap, per-source bucket, link cap, bind rule), the byte caps of every state, the pre-authentication timeout,
    /// node authentication on the wire (one generic reason), supersede, revocation, idle and flood handling, a peer that never reads, hostile records, listener faults, a bounded orderly shutdown and no leaked threads.
    /// </summary>
    public class ClusterTransportServerTests
    {
        private static RawNode Authed(ClusterHubRig rig, NodeCredentials creds, out Welcome welcome, ulong generation = 0)
        {
            RawNode n = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, creds.Role);
            Assert.IsNotNull(n.Session, "the secure handshake must complete");
            n.SendNodeHello(creds, null, generation);
            Assert.IsTrue(n.TryReadPlain(5000, out byte[] plain), "the hub must answer the NodeHello");
            welcome = HandshakeCodec.DecodeWelcome(plain);
            return n;
        }

        private static RejectReason ReadReject(RawNode n)
        {
            Assert.IsTrue(n.TryReadPlain(5000, out byte[] plain), "an answer");
            return HandshakeCodec.DecodeReject(plain).Reason;
        }

        private static void SendMessage(RawNode n, byte[] message) => n.SendSealed(LinkRecordFormat.SingleRecord(message));

        private static bool WaitRejected(ClusterHubRig rig, NodeRejectReason reason, long atLeast = 1, int ms = 5000) => ClusterKit.WaitFor(() => rig.Rejected(reason) >= atLeast, ms);

        private static bool WaitClosedReason(ClusterHubRig rig, LinkCloseReason reason, long atLeast = 1, int ms = 5000) => ClusterKit.WaitFor(() => rig.Closed(reason) >= atLeast, ms);

        // ------------------------------------------------------------------ the happy path

        [Test]
        public void AValidNode_IsAdmitted_WithTheWelcomeTheHubDecided_AndTheAdmitterSeesTheVerifiedIdentity()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                var listener = new ClusterTestClientListener();
                string incarnation = NodeIds.NewIncarnationId();
                ConnectResult r = rig.Connect(rig.City1(), listener, generation: 0, incarnation: incarnation);
                Assert.AreEqual(ConnectOutcome.Connected, r.Outcome, r.Detail);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                Welcome w = r.Welcome;
                Assert.AreEqual(1UL, w.Generation);
                Assert.AreEqual(45_000u, w.TLeaseMs);
                Assert.AreEqual(15_000u, w.TRenewMs);
                Assert.AreEqual(2_000u, w.THbMs);
                Assert.AreEqual(5_000u, w.TRpcMs);
                Assert.AreEqual((uint)rig.Options.MaxMessageBytes, w.MaxMessageBytes);
                Assert.AreEqual("hub-test-1", w.HubInstanceId);
                Assert.Greater(w.NodeSessionId, 0UL);
                Assert.AreEqual(1, rig.Admitter.Calls);
                Assert.IsTrue(rig.Admitter.Seen.TryPeek(out AuthenticatedNode n));
                Assert.AreEqual("city-1", n.NodeId);
                Assert.AreEqual(NodeRole.City, n.Role);
                Assert.AreEqual(1u, n.Serial);
                Assert.AreEqual("k1", n.Kid);
                Assert.IsTrue(n.KidIsCurrent);
                Assert.AreEqual(incarnation, n.IncarnationId);
                Assert.AreEqual(0UL, n.ClaimedGeneration);
                Assert.AreEqual(BuildId.Current, n.BuildId);
                Assert.AreEqual("loopback", n.RemoteKey, "the address key, never the raw address");
                Assert.AreEqual(w.NodeSessionId, n.LinkId);
                Assert.AreEqual(1, rig.Server.LinkCount);
                Assert.IsTrue(rig.Server.TryGetLink("city-1", out ILink hubLink));
                Assert.IsTrue(hubLink.IsOpen);
                Assert.AreEqual("city-1", hubLink.NodeId);
                Assert.AreEqual(1, rig.Server.SnapshotLinks().Count);
                Assert.IsFalse(rig.Server.TryGetLink("city-2", out _));
                Assert.IsFalse(rig.Server.TryGetLink(null, out _));
                r.Link.Close(LinkCloseReason.Application);
                Assert.IsTrue(r.Link.WaitClosed(5000));
            }
        }

        [Test]
        public void MessagesOfEverySize_CrossTheRealLink_BothWays_Intact()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                var client = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), client);
                Assert.IsTrue(r.Connected, r.Detail);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                rig.Server.TryGetLink("city-1", out ILink hub);
                int[] sizes = { 1, 8 * 1024 - 1, 8 * 1024, 8 * 1024 + 1, 8 * 1024 + 2, 64 * 1024, 512 * 1024, 4 * 1024 * 1024 };
                int seed = 1;
                foreach (int size in sizes)
                {
                    byte[] up = ClusterKit.Message(size, seed++);
                    byte[] down = ClusterKit.Message(size, seed++, 0x77);
                    Assert.AreEqual(EnqueueResult.Queued, r.Link.Send(up, LinkPriority.Login), "up " + size);
                    Assert.AreEqual(EnqueueResult.Queued, hub.Send(down, LinkPriority.Login), "down " + size);
                }
                Assert.IsTrue(rig.Listener.WaitMessages(sizes.Length, 30_000), "hub received " + rig.Listener.MessageCount);
                Assert.IsTrue(client.WaitMessages(sizes.Length, 30_000), "node received " + client.MessageCount);
                var gotUp = rig.Listener.Messages.ToArray().Select(t => t.Item2).ToList();
                var gotDown = client.Messages.ToArray().ToList();
                seed = 1;
                for (int i = 0; i < sizes.Length; i++)
                {
                    // (not CollectionAssert: NUnit compares a 4 MiB array element by element, which takes seconds under load, and the node's idle limit (3 x the heartbeat period) runs meanwhile)
                    Assert.IsTrue(ClusterKit.Message(sizes[i], seed++).AsSpan().SequenceEqual(gotUp[i]), "up " + sizes[i]);
                    Assert.IsTrue(ClusterKit.Message(sizes[i], seed++, 0x77).AsSpan().SequenceEqual(gotDown[i]), "down " + sizes[i]);
                }
                Assert.AreEqual(EnqueueResult.TooLarge, hub.Send(new byte[rig.Options.MaxMessageBytes + 1], LinkPriority.Save), "hub link close reason " + hub.CloseReason + ", node link close reason " + r.Link.CloseReason);
                Assert.AreEqual(EnqueueResult.Invalid, hub.Send(new byte[0], LinkPriority.Save));
                Assert.AreEqual(EnqueueResult.Invalid, hub.Send(null, LinkPriority.Save));
            }
        }

        [Test]
        public void ABulkMessage_DoesNotDelayAControlMessage_OnTheRealLink()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                var client = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), client);
                Assert.IsTrue(r.Connected);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                rig.Server.TryGetLink("city-1", out ILink hub);
                byte[] bulk = ClusterKit.Message(4 * 1024 * 1024, 9, 0xB0);
                byte[] control = ClusterKit.Message(100, 10, 0xC0);
                hub.Send(bulk, LinkPriority.Save);
                hub.Send(control, LinkPriority.Control);
                Assert.IsTrue(client.WaitMessages(2, 30_000));
                byte[][] order = client.Messages.ToArray();
                Assert.AreEqual(0xC0, order[0][0], "the control message overtook the 4 MiB message that was queued first");
                Assert.AreEqual(0xB0, order[1][0]);
                CollectionAssert.AreEqual(bulk, order[1]);
            }
        }

        [Test]
        public void EveryCallbackOfOneLink_RunsOnOneThread_AndOnLinkClosedRunsExactlyOnce()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                var client = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), client);
                Assert.IsTrue(r.Connected);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                for (int i = 0; i < 50; i++)
                    r.Link.Send(ClusterKit.Message(10 + i, i), LinkPriority.Login);
                Assert.IsTrue(rig.Listener.WaitMessages(50));
                r.Link.Close(LinkCloseReason.Application);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.ClosedCount == 1));
                Thread.Sleep(100);
                Assert.AreEqual(1, rig.Listener.ClosedCount, "exactly once");
                ulong id = rig.Listener.Opened.First().LinkId;
                Assert.AreEqual(1, rig.Listener.Threads[id].Distinct().Count(), "open, every message and close on the link's own thread");
                Assert.AreEqual(LinkCloseReason.PeerClosed, rig.Listener.ClosedList()[0].Item2);
            }
        }

        // ------------------------------------------------------------------ the bind rule

        [Test]
        public void ThePrivateBindRule_RefusesPublicAndUnspecifiedAddressesUnlessDeclared()
        {
            var ok = new[] { "127.0.0.1", "10.1.2.3", "172.16.0.1", "172.31.255.255", "192.168.1.1", "169.254.1.1", "100.64.0.1", "100.127.255.254", "::1", "fd00::1", "fc00::1", "fe80::1", "::ffff:10.1.1.1", "::ffff:127.0.0.1" };
            var bad = new[] { "0.0.0.0", "8.8.8.8", "172.32.0.1", "172.15.255.255", "100.63.255.255", "100.128.0.1", "192.169.0.1", "::", "2001:db8::1", "::ffff:8.8.8.8", "::ffff:0.0.0.0", "fec0::1", "1.1.1.1" };
            foreach (string a in ok)
                Assert.IsTrue(SecureTcpOptions.IsPrivateBindAddress(IPAddress.Parse(a)), a);
            foreach (string a in bad)
                Assert.IsFalse(SecureTcpOptions.IsPrivateBindAddress(IPAddress.Parse(a)), a);
            Assert.IsFalse(SecureTcpOptions.IsPrivateBindAddress(null));

            foreach (string a in new[] { "0.0.0.0", "::", "8.8.8.8", "2001:db8::1" })
            {
                SecureTcpOptions o = ClusterHubRig.FastOptions();
                o.BindAddress = a;
                var ex = Assert.Throws<InvalidOperationException>(() => NewServer(o), a);
                StringAssert.Contains("AllowPublicBind", ex.Message);
            }
            foreach (string a in new[] { "", "localhost", "999.1.1.1", "1", "127.1", "0x7f.0.0.1", "10.0.0.1:80", "[::1]" })
            {
                SecureTcpOptions o = ClusterHubRig.FastOptions();
                o.BindAddress = a;
                Assert.Throws<ArgumentException>(() => NewServer(o), "[" + a + "]");
            }
            SecureTcpOptions priv = ClusterHubRig.FastOptions();
            priv.BindAddress = "10.9.8.7";
            using (SecureTcpServer s = NewServer(priv))
                Assert.IsNotNull(s, "a private address is accepted at construction (it is not started: this host does not own it)");
        }

        private static SecureTcpServer NewServer(SecureTcpOptions o, ClusterTestLog log = null)
        {
            var secrets = ClusterSecrets.Create("k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray());
            var allow = new NodeAllowListHolder();
            allow.TryLoadText(ClusterKit.DefaultAllow, out _);
            return new SecureTcpServer(o, ServerIdentity.Generate(), allow, secrets, new ClusterTestListener(), new ClusterTestAdmitter(), new ClusterDiagnostics(log ?? new ClusterTestLog()));
        }

        [Test]
        public void ADeclaredPublicBind_StartsAndLogsAWarning()
        {
            var log = new ClusterTestLog();
            SecureTcpOptions o = ClusterHubRig.FastOptions();
            o.BindAddress = "0.0.0.0";
            o.AllowPublicBind = true;
            using (SecureTcpServer s = NewServer(o, log))
            {
                s.Start();
                Assert.AreNotEqual(0, s.LocalEndPoint.Port);
                Assert.IsTrue(log.Lines.Any(l => l.Contains("public_bind") || l.Contains("public or unspecified")), log.All());
                Assert.IsTrue(log.Lines.Any(l => l.StartsWith("Warn")), "a warning, not an info line: " + log.All());
            }
        }

        [Test]
        public void AServerStartsOnce_AndAfterDisposeNeverAgain()
        {
            SecureTcpServer s = NewServer(ClusterHubRig.FastOptions());
            s.Start();
            Assert.Throws<InvalidOperationException>(() => s.Start());
            s.Dispose();
            s.Dispose();
            Assert.Throws<ObjectDisposedException>(() => s.Start());
            Assert.AreEqual(0, s.LiveThreadCount);
            Assert.Throws<ArgumentNullException>(() => new SecureTcpServer(null, ServerIdentity.Generate(), new NodeAllowListHolder(), ClusterSecrets.Create("k", new byte[32]), new ClusterTestListener(), new ClusterTestAdmitter()));
            SecureTcpOptions bad = ClusterHubRig.FastOptions();
            bad.MaxUnauthenticated = 0;
            Assert.Throws<ArgumentException>(() => NewServer(bad), "options are validated");
        }

        // ------------------------------------------------------------------ admission at accept

        [Test]
        public void AnAddressOutsideEveryNetwork_IsClosedAtAccept_BeforeAByteIsRead_WithoutAThread()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(allow: "node far-1 role=city serial=1 cidr=10.0.0.0/8 advertise=10.0.0.9:7401 kid=k1\n"))
            {
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    n.SendRaw(new byte[] { 0, 0, 0, 86 }); // even if the peer talks, nothing is read
                    Assert.IsTrue(n.PeerClosed(3000), "closed by the hub");
                }
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Address));
                Assert.AreEqual(1, rig.Server.PeakThreadCount, "only the accept thread ever existed: no thread was made for the refused socket");
                Assert.AreEqual(0, rig.Server.ConnectionCount);
                Assert.AreEqual(0, rig.Admitter.Calls);
                Assert.IsNotEmpty(rig.Log.Lines.Where(l => l.Contains("reason=address")).ToList());
            }
        }

        [Test]
        public void ARevokedNodesNetworkDoesNotCount_AndAnEmptyListAllowsNobody()
        {
            string allow = "node gone-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7301 kid=k1 revoked\n";
            using (ClusterHubRig rig = ClusterHubRig.Start(allow: allow))
            {
                using (RawNode n = RawNode.Connect(rig.Port))
                    Assert.IsTrue(n.PeerClosed(3000));
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Address));
            }
            using (ClusterHubRig rig = ClusterHubRig.Start(allow: ""))
            {
                using (RawNode n = RawNode.Connect(rig.Port))
                    Assert.IsTrue(n.PeerClosed(3000));
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Address));
            }
        }

        [Test]
        public void IPv6Loopback_IsAdmittedThroughItsOwnNetwork()
        {
            if (!Socket.OSSupportsIPv6 || !CanBind(IPAddress.IPv6Loopback))
                Assert.Ignore("no IPv6 loopback in this environment");
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.BindAddress = "::1", allow: "node city-1 role=city serial=1 cidr=::1/128 advertise=[::1]:7001 kid=k1\n"))
            {
                SecureTcpClient c = rig.Client(rig.City1());
                var l = new ClusterTestClientListener();
                ConnectResult r = c.Connect("::1", rig.Port, NodeIds.NewIncarnationId(), 0, l);
                Assert.IsTrue(r.Connected, r.Detail);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Admitter.Seen.Any()));
                rig.Admitter.Seen.TryPeek(out AuthenticatedNode n);
                Assert.AreEqual("loopback", n.RemoteKey);
                r.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test]
        public void ADualStackListener_SeesAnIPv4ClientAsIPv4_SoTheAllowListMatchesIt()
        {
            if (!Socket.OSSupportsIPv6 || !CanBind(IPAddress.IPv6Any))
                Assert.Ignore("no dual stack in this environment");
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.BindAddress = "::";
                o.AllowPublicBind = true;
            }))
            {
                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), l);
                Assert.IsTrue(r.Connected, r.Detail + " (the client came as ::ffff:127.0.0.1 and must match 127.0.0.0/8)");
                r.Link.Close(LinkCloseReason.Application);
            }
            // and an IPv4-mapped IPv6 network in the file is the IPv4 network it names
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.BindAddress = "::";
                o.AllowPublicBind = true;
            }, allow: "node city-1 role=city serial=1 cidr=::ffff:127.0.0.0/104 advertise=127.0.0.1:7001 kid=k1\n"))
            {
                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), l);
                Assert.IsTrue(r.Connected, r.Detail);
                r.Link.Close(LinkCloseReason.Application);
            }
        }

        private static bool CanBind(IPAddress a)
        {
            try
            {
                using (var s = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
                {
                    s.Bind(new IPEndPoint(a, 0));
                    return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        [Test]
        public void MoreThanMaxUnauthenticatedSockets_EvictTheOldestSilentOne_AtOnce_AndAreCounted_AndTheSlotsComeBack()
        {
            // F10: a silent socket needs no secret, so REFUSING the newcomer when the slots are full would let whoever holds them keep an honest node out for ever. The socket that has told us the least (nothing) and waited the longest is let go instead.
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.MaxUnauthenticated = 4;
                o.MaxUnauthenticatedPerSource = 4;
                o.PreAuthTimeoutMs = 20_000;
            }))
            {
                var held = new List<RawNode>();
                try
                {
                    for (int i = 0; i < 4; i++)
                        held.Add(RawNode.Connect(rig.Port));
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.UnauthenticatedCount == 4));
                    RawNode extra = RawNode.Connect(rig.Port);
                    held.Add(extra);
                    Assert.IsTrue(held[0].PeerClosed(3000), "the OLDEST silent socket is closed at once, not after the pre-auth timeout");
                    Assert.IsFalse(extra.PeerClosed(300), "and the newcomer takes its slot");
                    Assert.IsTrue(WaitRejected(rig, NodeRejectReason.UnauthLimit), "the eviction is counted");
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.UnauthenticatedCount == 4), "the evicted socket's slot went to the newcomer: " + rig.Server.UnauthenticatedCount);
                    Assert.LessOrEqual(rig.Server.ConnectionCount, 4);

                    held[1].Dispose();
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.UnauthenticatedCount == 3), "a slot is free again");
                    using (RawNode again = RawNode.Connect(rig.Port))
                        Assert.IsFalse(again.PeerClosed(300), "and a new socket is taken");
                }
                finally
                {
                    foreach (RawNode n in held)
                        n.Dispose();
                }
            }
        }

        [Test]
        public void AnAuthenticatedLink_NoLongerCountsAsUnauthenticated()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.MaxUnauthenticated = 2))
            {
                var links = new List<ConnectResult>();
                for (int i = 0; i < 5; i++)
                {
                    var l = new ClusterTestClientListener();
                    ConnectResult r = rig.Connect(rig.Mint("city-" + (i % 2 + 1), NodeRole.City, (uint)(i % 2 + 1)), l, incarnation: NodeIds.NewIncarnationId());
                    // the same node id supersedes: every connect succeeds, one live link at a time
                    Assert.IsTrue(r.Connected, "connect " + i + ": " + r.Detail);
                    links.Add(r);
                }
                Assert.AreEqual(0, rig.Server.UnauthenticatedCount, "authenticated links hold no unauthenticated slot");
                foreach (ConnectResult r in links)
                    r.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test]
        public void ThePerSourceConnectBucket_RefusesAFlood_AndTheTableStaysBounded()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.ConnectBurstPerSource = 3;
                o.ConnectPerSecondPerSource = 0.001;
                o.PreAuthTimeoutMs = 20_000;
            }))
            {
                var held = new List<RawNode>();
                try
                {
                    for (int i = 0; i < 3; i++)
                        held.Add(RawNode.Connect(rig.Port));
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.UnauthenticatedCount == 3));
                    for (int i = 0; i < 5; i++)
                        using (RawNode n = RawNode.Connect(rig.Port))
                            Assert.IsTrue(n.PeerClosed(3000), "connect " + i + " beyond the burst");
                    Assert.IsTrue(WaitRejected(rig, NodeRejectReason.ConnectRate, 5));
                    Assert.AreEqual(1, rig.Server.TrackedSources, "one source address, one bucket");
                }
                finally
                {
                    foreach (RawNode n in held)
                        n.Dispose();
                }
            }
        }

        [Test]
        public void SourceRateTable_IsBounded_ForgetsTheLeastRecentlyUsed_RefillsOverTime_AndIsThreadSafe()
        {
            var t = new SourceRateTable(2, 1, 100);
            Assert.IsTrue(t.TryTake("a", 0));
            Assert.IsTrue(t.TryTake("a", 0));
            Assert.IsFalse(t.TryTake("a", 0), "a bucket of two");
            Assert.IsFalse(t.TryTake("a", 500), "half a token is not a token");
            Assert.IsTrue(t.TryTake("a", 1000), "one token per second");
            Assert.IsFalse(t.TryTake("a", 1000));
            Assert.IsTrue(t.TryTake("a", 100_000));
            Assert.IsTrue(t.TryTake("a", 100_000));
            Assert.IsFalse(t.TryTake("a", 100_000), "the bucket never holds more than its capacity");

            // an attacker who invents keys cannot grow the table
            for (int i = 0; i < 100_000; i++)
                t.TryTake("k" + i, i);
            Assert.AreEqual(100, t.Count);

            // least recently USED goes first: touching a key protects it
            var u = new SourceRateTable(1, 0, 3);
            u.TryTake("x", 0);
            u.TryTake("y", 0);
            u.TryTake("z", 0);
            Assert.IsFalse(u.TryTake("x", 0), "x is exhausted (and now the most recently used)");
            u.TryTake("new1", 0); // evicts y, the least recently used
            Assert.IsFalse(u.TryTake("x", 0), "x was protected by its recent use");
            Assert.IsTrue(u.TryTake("y", 0), "y was forgotten: it starts with a full bucket again");

            // concurrency
            var c = new SourceRateTable(5, 0, 64);
            long granted = 0;
            var threads = Enumerable.Range(0, 8).Select(k => new Thread(() =>
            {
                for (int i = 0; i < 2000; i++)
                    if (c.TryTake("same", 0))
                        Interlocked.Increment(ref granted);
            })).ToList();
            threads.ForEach(x => x.Start());
            threads.ForEach(x => x.Join());
            Assert.AreEqual(5, granted, "exactly the burst, however many threads race for it");
        }

        [Test]
        public void MaxLinks_CapsAuthenticatedAndHandshakingSocketsTogether()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.MaxLinks = 3;
                o.PreAuthTimeoutMs = 20_000;
            }))
            {
                var held = new List<RawNode>();
                try
                {
                    for (int i = 0; i < 3; i++)
                        held.Add(RawNode.Connect(rig.Port));
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 3));
                    using (RawNode extra = RawNode.Connect(rig.Port))
                        Assert.IsTrue(extra.PeerClosed(3000));
                    Assert.IsTrue(WaitRejected(rig, NodeRejectReason.LinkLimit));
                }
                finally
                {
                    foreach (RawNode n in held)
                        n.Dispose();
                }
            }
        }

        // ------------------------------------------------------------------ the byte caps of every state

        [Test]
        public void TheHelloIsCappedAt256Bytes_OnTheHeader_AndAZeroLengthIsRefused()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 10_000))
            {
                var sw = Stopwatch.StartNew();
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    n.SendRaw(new byte[] { 0, 0, 1, 1 }); // promises 257 bytes, sends none
                    Assert.IsTrue(n.PeerClosed(3000), "refused on the header, not after the timeout");
                }
                Assert.Less(sw.ElapsedMilliseconds, 5000);
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Handshake, 1));
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    n.SendRaw(new byte[] { 0, 0, 0, 0 });
                    Assert.IsTrue(n.PeerClosed(3000));
                }
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    n.SendRaw(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
                    Assert.IsTrue(n.PeerClosed(3000));
                }
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Handshake, 3));
                Assert.AreEqual(0, rig.Admitter.Calls);
            }
        }

        [Test]
        public void ABadHello_IsAnsweredWithTheRightOneByteRefusal_OrNone()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                // wrong length (87 bytes)
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    var h = new byte[SecureChannelProtocol.HelloSize + 1];
                    h[0] = SecureChannelProtocol.TypeHello;
                    n.SendFrame(h);
                    Assert.IsTrue(n.PeerClosed(3000));
                }
                // wrong type byte
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    var h = new byte[SecureChannelProtocol.HelloSize];
                    h[0] = SecureChannelProtocol.TypeData;
                    n.SendFrame(h);
                    Assert.IsTrue(n.PeerClosed(3000));
                }
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Handshake, 2));

                // another secure channel version: told to update, before any DH
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    var h = new byte[SecureChannelProtocol.HelloSize];
                    h[0] = SecureChannelProtocol.TypeHello;
                    h[1] = (byte)(SecureChannelProtocol.VersionByte + 1);
                    n.SendFrame(h);
                    Assert.IsTrue(n.TryReadFrame(3000, out byte[] answer));
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, answer);
                }
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Version));

                // a key the hub does not hold: a one-byte Reject, no DH spent
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    var init = new SecureInitiator(ServerIdentity.Generate().Current.Public, NodeRoles.Prologue(NodeRole.City));
                    n.SendFrame(init.CreateHello());
                    Assert.IsTrue(n.TryReadFrame(3000, out byte[] answer));
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeReject }, answer);
                }
                // a hello for the right key but a prologue of no role
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    var init = new SecureInitiator(rig.Identity.Current.Public, Encoding.ASCII.GetBytes("SMHUB1|link|nobody"));
                    n.SendFrame(init.CreateHello());
                    Assert.IsTrue(n.TryReadFrame(3000, out byte[] answer));
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeReject }, answer);
                }
                // a hello with flipped bytes
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    byte[] hello = new SecureInitiator(rig.Identity.Current.Public, NodeRoles.Prologue(NodeRole.City)).CreateHello();
                    hello[hello.Length - 3] ^= 0x55;
                    n.SendFrame(hello);
                    Assert.IsTrue(n.TryReadFrame(3000, out byte[] answer));
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeReject }, answer);
                }
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Handshake, 5));
                Assert.AreEqual(0, rig.Admitter.Calls);
            }
        }

        [Test]
        public void TheNodeHelloIsCappedAt1KiB_OnTheHeader()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 10_000))
            {
                RawNode n = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                Assert.IsNotNull(n.Session);
                n.SendRaw(new byte[] { 0, 0, 4, 1 }); // 1025 bytes promised
                Assert.IsTrue(n.PeerClosed(3000));
                n.Dispose();
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Handshake));
                // a NodeHello of exactly the cap would be accepted by length, but a sealed frame of 1 KiB+ is not a NodeHello
                RawNode m = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                byte[] big = new byte[LinkLimits.AwaitNodeHelloFrameMax];
                big[0] = HandshakeOps.NodeHello;
                m.SendFrame(big);
                Assert.IsTrue(m.PeerClosed(3000), "a frame that does not open is a handshake failure");
                m.Dispose();
                Assert.AreEqual(0, rig.Admitter.Calls);
            }
        }

        [Test]
        public void TheFirstRecord_MustBeANodeHello_AndAMalformedOneIsRefused()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                foreach (byte[] first in new[]
                {
                    new byte[] { 0x10, 1, 2, 3 },                                    // a heartbeat opcode: not allowed first
                    new byte[] { HandshakeOps.NodeHello },                           // truncated
                    new byte[] { HandshakeOps.NodeHello, 0, 1, 0xFF, 0xFF, 0xFF },   // lying string length
                    LinkRecordFormat.SingleRecord(new byte[] { 0x10, 1 }),           // a message-layer record before the NodeHello
                })
                {
                    RawNode n = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                    n.SendSealed(first);
                    Assert.IsTrue(n.PeerClosed(3000));
                    n.Dispose();
                }
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Malformed, 4));
                Assert.AreEqual(0, rig.Admitter.Calls);
            }
        }

        [Test]
        public void ANodeHelloWithATrailingByteOrAHostileField_IsMalformed_AndSecretsStayOutOfTheLog()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                NodeCredentials c = rig.City1();
                RawNode n = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                byte[] plain = HandshakeCodec.Encode(RawNode.MakeHello(c, n.Session.ChannelBinding, NodeIds.NewIncarnationId()));
                n.SendSealed(plain.Concat(new byte[] { 7 }).ToArray());
                Assert.IsTrue(n.PeerClosed(3000));
                n.Dispose();

                string canary = "EVIL" + Guid.NewGuid().ToString("N");
                RawNode m = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                var w = new FrameWriter(300);
                w.U8(HandshakeOps.NodeHello).U16(1).String("b", 64).String(canary + "\u001b[31m", 200).String("city", 16).U32(1).String("k1", 32).String(NodeIds.NewIncarnationId(), 32).U64(0).Bytes(new byte[32], 32);
                m.SendSealed(w.ToArray());
                Assert.IsTrue(m.PeerClosed(3000));
                m.Dispose();
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Malformed, 2));
                string log = rig.Log.All();
                StringAssert.DoesNotContain(canary, log, "an unvalidated id is never logged");
                Assert.IsFalse(log.Contains("\u001b"), "no control character reaches the log: " + log.Replace("\u001b", "<ESC>"));
            }
        }

        // ------------------------------------------------------------------ timeouts before the proof verified

        [Test]
        public void ASilentSocket_IsClosedAfterThePreAuthTimeout_AndCounted()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 400))
            {
                var sw = Stopwatch.StartNew();
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    Assert.IsTrue(n.PeerClosed(5000));
                    Assert.GreaterOrEqual(sw.ElapsedMilliseconds, 300, "not before the timeout");
                    Assert.Less(sw.ElapsedMilliseconds, 3000);
                }
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Timeout));
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 0));
            }
        }

        [Test]
        public void ASlowDripOfTheHello_DoesNotExtendTheDeadline()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 500))
            {
                byte[] frame = Framing.Wrap(new SecureInitiator(rig.Identity.Current.Public, NodeRoles.Prologue(NodeRole.City)).CreateHello());
                var sw = Stopwatch.StartNew();
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    int sent = 0;
                    while (sent < frame.Length && sw.ElapsedMilliseconds < 3000)
                    {
                        try
                        {
                            n.SendRaw(new[] { frame[sent++] });
                        }
                        catch (SocketException)
                        {
                            break;
                        }
                        Thread.Sleep(60);
                    }
                    Assert.IsTrue(n.PeerClosed(3000));
                }
                Assert.Less(sw.ElapsedMilliseconds, 2500, "one byte every 60 ms cannot keep the hub waiting past its deadline");
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Timeout));
            }
        }

        [Test]
        public void AHandshakeWithoutANodeHello_TimesOut_AndHoldsNoAuthenticatedState()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 400))
            {
                RawNode n = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                Assert.IsNotNull(n.Session);
                Assert.IsTrue(n.PeerClosed(5000));
                n.Dispose();
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Timeout));
                Assert.AreEqual(0, rig.Admitter.Calls);
                Assert.AreEqual(0, rig.Listener.OpenCount);
            }
        }

        // ------------------------------------------------------------------ authentication on the wire

        [Test]
        public void EveryAuthenticationFailure_LooksTheSameOnTheWire_AndIsCountedUnderItsOwnReason()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                NodeCredentials good = rig.City1();
                NodeCredentials wrongSecret = NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", Enumerable.Repeat((byte)9, 32).ToArray());
                NodeCredentials unknownNode = rig.Mint("ghost-9", NodeRole.City, 1);
                NodeCredentials wrongSerial = rig.Mint("city-1", NodeRole.City, 2);
                NodeCredentials revoked = rig.Mint("gone-1", NodeRole.City, 1);
                NodeCredentials unknownKid = NodeCredentials.Create("city-1", NodeRole.City, 1, "zz", Enumerable.Repeat((byte)1, 32).ToArray());
                NodeCredentials wrongRoleClaim = rig.Mint("dungeon-1", NodeRole.Dungeon, 1);
                NodeCredentials outsideCidr = rig.Mint("far-1", NodeRole.City, 1);

                var cases = new List<Tuple<string, NodeCredentials, NodeRole, NodeRejectReason>>
                {
                    Tuple.Create("bad proof", wrongSecret, NodeRole.City, NodeRejectReason.AuthProof),
                    Tuple.Create("unknown node", unknownNode, NodeRole.City, NodeRejectReason.AuthUnknownNode),
                    Tuple.Create("wrong serial", wrongSerial, NodeRole.City, NodeRejectReason.AuthSerial),
                    Tuple.Create("revoked", revoked, NodeRole.City, NodeRejectReason.AuthRevoked),
                    Tuple.Create("unknown kid", unknownKid, NodeRole.City, NodeRejectReason.AuthKid),
                    Tuple.Create("dungeon node under a city prologue", wrongRoleClaim, NodeRole.City, NodeRejectReason.AuthRole),
                    Tuple.Create("source outside the entry's networks", outsideCidr, NodeRole.City, NodeRejectReason.AuthSource),
                };
                var answers = new List<string>();
                foreach (var c in cases)
                {
                    RawNode n = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, c.Item3);
                    Assert.IsNotNull(n.Session, c.Item1);
                    n.SendNodeHello(c.Item2);
                    Assert.IsTrue(n.TryReadFrame(3000, out byte[] frame), c.Item1);
                    answers.Add(frame.Length.ToString());
                    Assert.IsTrue(n.Session.TryOpen(frame, null, out byte[] plain));
                    Assert.AreEqual(RejectReason.Auth, HandshakeCodec.DecodeReject(plain).Reason, c.Item1 + ": ONE generic reason");
                    Assert.IsTrue(n.PeerClosed(3000), c.Item1);
                    n.Dispose();
                    Assert.IsTrue(WaitRejected(rig, c.Item4), c.Item1 + " -> " + c.Item4);
                }
                Assert.AreEqual(1, answers.Distinct().Count(), "every refusal frame has the same length");
                Assert.AreEqual(0, rig.Admitter.Calls);
                Assert.AreEqual(0, rig.Listener.OpenCount);

                // the same via the real client: a distinct, non-terminal outcome
                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(wrongSecret, l);
                Assert.AreEqual(ConnectOutcome.RejectedAuth, r.Outcome);
                Assert.IsFalse(r.Terminal, "a bad credential is not a fence: the operator fixes it");
                Assert.IsTrue(r.RefusedByHub);
            }
        }

        [Test]
        public void AProofCapturedOnOneConnection_ReplayedOnAnother_IsRefused()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                NodeCredentials c = rig.City1();
                RawNode a = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                NodeHello captured = RawNode.MakeHello(c, a.Session.ChannelBinding, NodeIds.NewIncarnationId());
                a.Dispose();
                RawNode b = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                b.SendSealed(HandshakeCodec.Encode(captured));
                Assert.AreEqual(RejectReason.Auth, ReadReject(b));
                b.Dispose();
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.AuthProof));
                Assert.AreEqual(0, rig.Admitter.Calls);
            }
        }

        [Test]
        public void AVersionOrBuildMismatch_IsTold_OnlyToAPeerThatProvedItsIdentity()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                NodeCredentials c = rig.City1();
                foreach (var variant in new[] { Tuple.Create<string, ushort>(null, (ushort)(ClusterProtocol.ProtocolVersion + 1)), Tuple.Create<string, ushort>("other-build", (ushort)0) })
                {
                    RawNode n = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                    n.SendNodeHello(c, null, 0, variant.Item1, variant.Item2);
                    Assert.AreEqual(RejectReason.Version, ReadReject(n), "a proven node learns that its build is wrong");
                    n.Dispose();
                }
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Version, 2));
                // an UNPROVEN peer with the wrong version learns nothing about versions: it gets the generic Auth refusal
                NodeCredentials bad = NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", Enumerable.Repeat((byte)3, 32).ToArray());
                RawNode m = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                m.SendNodeHello(bad, null, 0, "other-build", (ushort)(ClusterProtocol.ProtocolVersion + 5));
                Assert.AreEqual(RejectReason.Auth, ReadReject(m));
                m.Dispose();
                Assert.AreEqual(0, rig.Admitter.Calls, "the admitter is never asked about a node of another build");

                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(c, l, o => o.BuildId = "another-build");
                Assert.AreEqual(ConnectOutcome.RejectedVersion, r.Outcome);
                Assert.IsFalse(r.Terminal);
            }
        }

        [Test]
        public void TheAdmittersDecisions_ReachTheNodeAsTheRightReject()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                var expected = new[]
                {
                    Tuple.Create(RejectReason.Fenced, ConnectOutcome.RejectedFenced, NodeRejectReason.Fenced),
                    Tuple.Create(RejectReason.Maintenance, ConnectOutcome.RejectedMaintenance, NodeRejectReason.Maintenance),
                    Tuple.Create(RejectReason.Busy, ConnectOutcome.RejectedBusy, NodeRejectReason.Busy),
                    Tuple.Create(RejectReason.Auth, ConnectOutcome.RejectedBusy, NodeRejectReason.Busy), // the admitter may not hand out Auth/Version: anything else is Busy
                    Tuple.Create(RejectReason.Version, ConnectOutcome.RejectedBusy, NodeRejectReason.Busy),
                };
                foreach (var e in expected)
                {
                    RejectReason ask = e.Item1;
                    rig.Admitter.Decide = n => NodeAdmission.Refuse(ask);
                    long before = rig.Rejected(e.Item3);
                    var l = new ClusterTestClientListener();
                    ConnectResult r = rig.Connect(rig.City1(), l);
                    Assert.AreEqual(e.Item2, r.Outcome, ask.ToString());
                    Assert.AreEqual(e.Item2 == ConnectOutcome.RejectedFenced, r.Terminal, "only Fenced is terminal for the process");
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(e.Item3) > before), ask.ToString());
                }
                Assert.AreEqual(0, rig.Listener.OpenCount);
                Assert.AreEqual(0, rig.Server.LinkCount);
            }
        }

        [Test]
        public void ABrokenAdmitter_IsAnInternalErrorToTheHub_AndBusyToTheNode_NeverACrash()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                rig.Admitter.Decide = n => throw new InvalidOperationException("boom " + n.NodeId);
                ConnectResult r = rig.Connect(rig.City1(), new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.RejectedBusy, r.Outcome);
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Internal));
                rig.Admitter.Decide = n => null;
                r = rig.Connect(rig.City1(), new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.RejectedBusy, r.Outcome);
                rig.Admitter.Decide = n => NodeAdmission.Accept(null);
                r = rig.Connect(rig.City1(), new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.RejectedBusy, r.Outcome);
                rig.Admitter.Decide = n =>
                {
                    WelcomeInfo w = ClusterKit.DefaultWelcome();
                    w.TLeaseMs = 0;
                    return NodeAdmission.Accept(w);
                };
                r = rig.Connect(rig.City1(), new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.RejectedBusy, r.Outcome, "a Welcome that a node would refuse is never sent");
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Internal, 4));
                StringAssert.DoesNotContain("boom", rig.Log.All(), "the exception message is not logged (only its type)");
                // and the hub still works
                rig.Admitter.Decide = n => NodeAdmission.Accept(ClusterKit.DefaultWelcome());
                r = rig.Connect(rig.City1(), new ClusterTestClientListener());
                Assert.IsTrue(r.Connected, r.Detail);
                r.Link.Close(LinkCloseReason.Application);
            }
        }

        // ------------------------------------------------------------------ one live link per node; revocation

        [Test]
        public void ASecondLinkForTheSameNode_SupersedesTheFirst_WhichHasFinishedBeforeTheSecondIsServed()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                var l1 = new ClusterTestClientListener();
                ConnectResult first = rig.Connect(rig.City1(), l1);
                Assert.IsTrue(first.Connected);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                var l2 = new ClusterTestClientListener();
                ConnectResult second = rig.Connect(rig.City1(), l2);
                Assert.IsTrue(second.Connected, second.Detail);
                Assert.IsTrue(l1.WaitClosed(), "the first link was closed by the hub");
                Assert.AreEqual(LinkCloseReason.PeerClosed, l1.LastClose);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 2));
                string[] events = rig.Listener.Events.ToArray();
                int closeFirst = Array.FindIndex(events, e => e.StartsWith("close:city-1:" + first.Welcome.NodeSessionId));
                int openSecond = Array.FindIndex(events, e => e.StartsWith("open:city-1:" + second.Welcome.NodeSessionId));
                Assert.GreaterOrEqual(closeFirst, 0, string.Join(",", events));
                Assert.Less(closeFirst, openSecond, "OnLinkClosed(old) happened BEFORE OnLinkOpen(new): " + string.Join(",", events));
                Assert.IsTrue(events[closeFirst].EndsWith(":Superseded"), events[closeFirst]);
                Assert.IsTrue(rig.Server.TryGetLink("city-1", out ILink live));
                Assert.AreEqual(second.Welcome.NodeSessionId, live.LinkId);
                Assert.AreNotEqual(first.Welcome.NodeSessionId, second.Welcome.NodeSessionId, "node session ids are never reused");
                Assert.AreEqual(1, rig.Server.LinkCount);
                Assert.AreEqual(1, rig.Closed(LinkCloseReason.Superseded));
                second.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test]
        public void IfTheOldLinkCannotFinish_TheNewOneIsToldBusy_AndTheOldOneStaysTheLiveOne()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.SupersedeWaitMs = 300))
            {
                var gate = new ManualResetEventSlim(false);
                int blocked = 0;
                rig.Listener.OnMessageHook = (l, m) =>
                {
                    Interlocked.Increment(ref blocked);
                    gate.Wait(10_000);
                };
                var l1 = new ClusterTestClientListener();
                ConnectResult first = rig.Connect(rig.City1(), l1);
                Assert.IsTrue(first.Connected);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                first.Link.Send(ClusterKit.Message(10, 1), LinkPriority.Login); // the hub's listener thread blocks in OnMessage
                Assert.IsTrue(ClusterKit.WaitFor(() => Volatile.Read(ref blocked) == 1));

                ConnectResult second = rig.Connect(rig.City1(), new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.RejectedBusy, second.Outcome, "the old link has not finished closing: the new one is not served yet");
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.Busy));
                gate.Set();
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.ClosedCount == 1), "the old link ends as soon as its listener returns");
                ConnectResult third = rig.Connect(rig.City1(), new ClusterTestClientListener());
                Assert.IsTrue(third.Connected, third.Detail);
                third.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test]
        public void ARevocationInTheAllowList_ClosesALiveLink_OnItsNextCheck_AndAChangedSerialDoesToo()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                var l1 = new ClusterTestClientListener();
                ConnectResult a = rig.Connect(rig.City1(), l1);
                var l2 = new ClusterTestClientListener();
                ConnectResult b = rig.Connect(rig.Mint("city-2", NodeRole.City, 2), l2);
                Assert.IsTrue(a.Connected && b.Connected);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 2));

                string revokedFirst = ClusterKit.DefaultAllow.Replace("node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1", "node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1 revoked");
                Assert.AreNotEqual(ClusterKit.DefaultAllow, revokedFirst);
                Assert.IsTrue(rig.AllowList.TryLoadText(revokedFirst, out _));
                Assert.IsTrue(l1.WaitClosed(5000), "the revoked node lost its link");
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.Revoked));
                Assert.IsFalse(l2.WaitClosed(300), "the other node is untouched");

                string bumped = revokedFirst.Replace("node city-2 role=city serial=2", "node city-2 role=city serial=3");
                Assert.IsTrue(rig.AllowList.TryLoadText(bumped, out _));
                Assert.IsTrue(l2.WaitClosed(5000), "a changed serial kills the live link: its node secret is no longer the minted one");
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.Revoked, 2));

                // the old credentials no longer authenticate
                Assert.AreEqual(ConnectOutcome.RejectedAuth, rig.Connect(rig.Mint("city-2", NodeRole.City, 2), new ClusterTestClientListener()).Outcome);
                var l3 = new ClusterTestClientListener();
                ConnectResult c = rig.Connect(rig.Mint("city-2", NodeRole.City, 3), l3);
                Assert.IsTrue(c.Connected, "the new serial works: " + c.Detail);
                c.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test]
        public void AKeyRotation_PreviousSecretWorks_UntilItIsRemoved()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                NodeCredentials oldCreds = rig.Mint("city-1", NodeRole.City, 1, "k0");
                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(oldCreds, l);
                Assert.IsTrue(r.Connected, "a node minted from the previous secret still connects: " + r.Detail);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Admitter.Seen.Any()));
                rig.Admitter.Seen.TryPeek(out AuthenticatedNode n);
                Assert.AreEqual("k0", n.Kid);
                Assert.IsFalse(n.KidIsCurrent, "the admitter can tell the node to rotate");
                r.Link.Close(LinkCloseReason.Application);

                // the rotation finishes: a hub that no longer holds k0 refuses it
                var secrets = ClusterSecrets.Create("k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray());
                var allow = new NodeAllowListHolder();
                allow.TryLoadText(ClusterKit.DefaultAllow, out _);
                var diag = new ClusterDiagnostics();
                using (var server = new SecureTcpServer(ClusterHubRig.FastOptions(), rig.Identity, allow, secrets, new ClusterTestListener(), new ClusterTestAdmitter(), diag))
                {
                    server.Start();
                    SecureTcpClient client = new SecureTcpClient(rig.NodeOptions(), oldCreds, ClusterKit.Pins(rig.Identity));
                    ConnectResult refused = client.Connect("127.0.0.1", server.LocalEndPoint.Port, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener());
                    Assert.AreEqual(ConnectOutcome.RejectedAuth, refused.Outcome);
                    Assert.IsTrue(ClusterKit.WaitFor(() => diag.RejectedCount(NodeRejectReason.AuthKid) == 1));
                }
            }
        }

        // ------------------------------------------------------------------ idle, floods, hostile records

        [Test]
        public void AnIdleLink_IsClosed_AndTrafficKeepsALinkAlive()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.IdleTimeoutMs = 500))
            {
                var quiet = new ClusterTestClientListener();
                ConnectResult q = rig.Connect(rig.City1(), quiet);
                Assert.IsTrue(q.Connected);
                var busy = new ClusterTestClientListener();
                ConnectResult b = rig.Connect(rig.Mint("city-2", NodeRole.City, 2), busy);
                Assert.IsTrue(b.Connected);
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 1800)
                {
                    Assert.AreEqual(EnqueueResult.Queued, b.Link.Send(new byte[] { 0x10, 1 }, LinkPriority.Control));
                    Thread.Sleep(100);
                }
                Assert.IsTrue(quiet.WaitClosed(3000), "the silent node was closed");
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.IdleTimeout));
                Assert.IsTrue(b.Link.IsOpen, "the node that keeps talking stays");
                Assert.AreEqual(1, rig.Closed(LinkCloseReason.IdleTimeout));
                b.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test]
        public void HostileAuthenticatedRecords_CloseTheLink_WithTheRightReason_AndNeverHurtOtherLinks()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.MaxRecordsPerSecond = 100;
                o.ReassemblyTimeoutMs = 400;
            }))
            {
                var bystander = new ClusterTestClientListener();
                ConnectResult by = rig.Connect(rig.Mint("city-2", NodeRole.City, 2), bystander);
                Assert.IsTrue(by.Connected);

                // 1. a frame longer than one sealed record
                RawNode n = Authed(rig, rig.City1(), out _);
                n.SendRaw(new byte[] { 0, 0, 0x40, 0 }); // 16 KiB
                Assert.IsTrue(n.PeerClosed(3000));
                n.Dispose();
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.BadFrame));

                // 2. a frame of the right length that is not a sealed record
                n = Authed(rig, rig.City1(), out _);
                n.SendFrame(ClusterKit.Bytes(100, 5));
                Assert.IsTrue(n.PeerClosed(3000));
                n.Dispose();
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.ChannelFailure));

                // 3. a replayed record
                n = Authed(rig, rig.City1(), out _);
                byte[] sealedRecord = n.Session.Seal(LinkRecordFormat.SingleRecord(ClusterKit.Message(20, 1)));
                n.SendFrame(sealedRecord);
                Assert.IsTrue(rig.Listener.WaitMessages(1));
                n.SendFrame(sealedRecord);
                Assert.IsTrue(n.PeerClosed(3000));
                n.Dispose();
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.ChannelFailure, 2));

                // 4. a tampered record
                n = Authed(rig, rig.City1(), out _);
                byte[] tampered = n.Session.Seal(LinkRecordFormat.SingleRecord(ClusterKit.Message(20, 2)));
                tampered[tampered.Length - 1] ^= 1;
                n.SendFrame(tampered);
                Assert.IsTrue(n.PeerClosed(3000));
                n.Dispose();
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.ChannelFailure, 3));

                // 5. a chunk of a message that never started (a violation of the message layer)
                n = Authed(rig, rig.City1(), out _);
                n.SendSealed(LinkRecordFormat.ChunkRecord(LinkRecordFormat.Middle, 77, 3, 5, new byte[100], 0, 100));
                Assert.IsTrue(n.PeerClosed(3000));
                n.Dispose();
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.ReassemblyViolation));

                // 6. a lying total (too many chunks for MaxMessageBytes)
                n = Authed(rig, rig.City1(), out _);
                n.SendSealed(LinkRecordFormat.ChunkRecord(LinkRecordFormat.First, 1, 0, 60000, new byte[LinkLimits.ChunkPayload], 0, LinkLimits.ChunkPayload));
                Assert.IsTrue(n.PeerClosed(3000));
                n.Dispose();
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.ReassemblyViolation, 2));

                // 7. a First chunk and then silence: the slow drip is cut at the reassembly timeout (the idle timeout is disabled here)
                n = Authed(rig, rig.City1(), out _);
                n.SendSealed(LinkRecordFormat.ChunkRecord(LinkRecordFormat.First, 1, 0, 3, new byte[LinkLimits.ChunkPayload], 0, LinkLimits.ChunkPayload));
                Assert.IsTrue(n.PeerClosed(5000));
                n.Dispose();
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.ReassemblyTimeout));

                // 8. more records per second than allowed
                n = Authed(rig, rig.City1(), out _);
                try
                {
                    for (int i = 0; i < 1000; i++)
                        n.SendSealed(LinkRecordFormat.SingleRecord(new byte[] { 0x10, 1 }));
                }
                catch (SocketException)
                {
                }
                Assert.IsTrue(n.PeerClosed(5000));
                n.Dispose();
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.RateLimit));

                Assert.IsTrue(by.Link.IsOpen, "the bystander never noticed");
                Assert.AreEqual(0, bystander.ClosedCount);
                by.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test]
        public void AMessageOneByteOverTheLimit_IsAViolation_AndExactlyTheLimitIsFine()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.MaxMessageBytes = 64 * 1024))
            {
                RawNode n = Authed(rig, rig.City1(), out Welcome w);
                Assert.AreEqual(64u * 1024u, w.MaxMessageBytes);
                SendChunked(n, 64 * 1024, 1);
                Assert.IsTrue(rig.Listener.WaitMessages(1), "exactly the limit passes");
                Assert.AreEqual(64 * 1024, rig.Listener.Messages.First().Item2.Length);
                SendChunked(n, 64 * 1024 + 1, 2);
                Assert.IsTrue(n.PeerClosed(3000));
                n.Dispose();
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.ReassemblyViolation));
            }
        }

        private static void SendChunked(RawNode n, int length, uint id)
        {
            byte[] message = ClusterKit.Message(length, (int)id);
            int total = LinkLimits.ChunksFor(length);
            int offset = 0;
            for (int i = 0; i < total; i++)
            {
                int count = Math.Min(LinkLimits.ChunkPayload, length - offset);
                byte kind = i == 0 ? LinkRecordFormat.First : i == total - 1 ? LinkRecordFormat.Last : LinkRecordFormat.Middle;
                n.SendSealed(LinkRecordFormat.ChunkRecord(kind, id, (ushort)i, (ushort)total, message, offset, count));
                offset += count;
            }
        }

        [Test]
        public void APeerThatNeverReads_CostsBoundedMemory_AndTheLinkIsClosedAndCounted()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.MaxMessageBytes = 256 * 1024;
                o.MaxSendQueueBytes = 1024 * 1024;
                o.MaxSendQueueMessages = 64;
                o.ControlReserveBytes = 64 * 1024;
                o.WriteTimeoutMs = 2000;
            }))
            {
                RawNode n = Authed(rig, rig.City1(), out _); // never reads again
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                rig.Server.TryGetLink("city-1", out ILink hub);
                long maxQueued = 0;
                long sentBytes = 0;
                EnqueueResult last = EnqueueResult.Queued;
                var sw = Stopwatch.StartNew();
                byte[] chunk = ClusterKit.Message(200 * 1024, 3);
                while (sw.ElapsedMilliseconds < 20_000 && hub.IsOpen)
                {
                    last = hub.Send(chunk, LinkPriority.Save);
                    if (last == EnqueueResult.Queued)
                        sentBytes += chunk.Length;
                    maxQueued = Math.Max(maxQueued, hub.QueuedBytes);
                    if (last == EnqueueResult.QueueFull || last == EnqueueResult.Closed)
                        break;
                    Thread.Sleep(1);
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.ClosedCount == 1, 15_000), "the link was closed (queue full or write timeout)");
                Assert.LessOrEqual(maxQueued, 1024 * 1024 + 64 * 1024, "the queue never exceeded its byte cap (plus the control reserve)");
                LinkCloseReason reason = rig.Listener.ClosedList()[0].Item2;
                Assert.IsTrue(reason == LinkCloseReason.SendQueueFull || reason == LinkCloseReason.WriteTimeout, reason.ToString());
                Assert.AreEqual(1, rig.Closed(reason), "and counted under that reason");
                Assert.AreEqual(0, hub.QueuedBytes, "the memory of the closed link is released");
                Assert.AreEqual(EnqueueResult.Closed, hub.Send(new byte[] { 1 }, LinkPriority.Control));
                n.Dispose();
            }
        }

        [Test]
        public void AControlMessage_StillFitsWhenABulkQueueIsFull_ButAControlMessageOverTheReserveIsNot()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.MaxMessageBytes = 64 * 1024;
                o.MaxSendQueueBytes = 64 * 1024;
                o.MaxSendQueueMessages = 2;
                o.ControlReserveBytes = 1024;
                o.ControlReserveMessages = 4;
                o.WriteTimeoutMs = 20_000;
            }))
            {
                RawNode n = Authed(rig, rig.City1(), out _);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                rig.Server.TryGetLink("city-1", out ILink hub);
                // fill: the peer does not read, but the socket buffers swallow a lot, so push until the queue itself is what refuses
                int queued = 0;
                var sw = Stopwatch.StartNew();
                EnqueueResult r;
                do
                {
                    r = hub.Send(ClusterKit.Message(60 * 1024, queued), LinkPriority.Save);
                    if (r == EnqueueResult.Queued)
                        queued++;
                    else
                        break;
                    Thread.Sleep(2);
                } while (sw.ElapsedMilliseconds < 15_000);
                Assert.AreEqual(EnqueueResult.QueueFull, r);
                Assert.IsFalse(hub.IsOpen, "a queue overflow closes the link: the bulk sender is the one who pays");
                n.Dispose();
            }
        }

        // ------------------------------------------------------------------ listener faults

        [Test]
        public void AListenerThatThrows_ClosesOnlyItsOwnLink_AndTheServerCarriesOn()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                rig.Listener.OnMessageHook = (l, m) =>
                {
                    if (m.Length > 0 && m[0] == 0xEE)
                        throw new InvalidOperationException("listener bug");
                };
                var a = new ClusterTestClientListener();
                ConnectResult ca = rig.Connect(rig.City1(), a);
                var b = new ClusterTestClientListener();
                ConnectResult cb = rig.Connect(rig.Mint("city-2", NodeRole.City, 2), b);
                Assert.IsTrue(ca.Connected && cb.Connected);
                ca.Link.Send(new byte[] { 0xEE, 1, 2 }, LinkPriority.Login);
                Assert.IsTrue(a.WaitClosed(5000));
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.ListenerFault));
                Assert.IsTrue(cb.Link.IsOpen);
                Assert.AreEqual(EnqueueResult.Queued, cb.Link.Send(new byte[] { 1 }, LinkPriority.Login));
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.Messages.Any(t => t.Item2.Length == 1)));
                cb.Link.Close(LinkCloseReason.Application);

                // OnLinkOpen throwing
                rig.Listener.OnOpenHook = l => throw new InvalidOperationException("open bug");
                var c = new ClusterTestClientListener();
                ConnectResult cc = rig.Connect(rig.City1(), c);
                Assert.IsTrue(cc.Connected, "the node got its Welcome before the hub's listener ran");
                Assert.IsTrue(c.WaitClosed(5000));
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.ListenerFault, 2));

                // OnLinkClosed throwing: the thread still ends
                rig.Listener.OnOpenHook = null;
                rig.Listener.OnClosedHook = (l, r) => throw new InvalidOperationException("close bug");
                var d = new ClusterTestClientListener();
                ConnectResult cd = rig.Connect(rig.City1(), d);
                Assert.IsTrue(cd.Connected);
                cd.Link.Close(LinkCloseReason.Application);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 0));
                StringAssert.DoesNotContain("listener bug", rig.Log.All(), "only the exception type is logged");
            }
        }

        [Test]
        public void TheHubCanCloseALinkItself_WithAnyReason_AndCloseAfterFlushDeliversTheLastMessageFirst()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), l);
                Assert.IsTrue(r.Connected);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                rig.Server.TryGetLink("city-1", out ILink hub);
                byte[] bye = ClusterKit.Message(100, 1, 0x83);
                byte[] bulk = ClusterKit.Message(300 * 1024, 2, 0x55);
                hub.Send(bulk, LinkPriority.Save);
                hub.Send(bye, LinkPriority.Control);
                hub.CloseAfterFlush(LinkCloseReason.Drain, 10_000);
                Assert.AreEqual(EnqueueResult.Closed, hub.Send(new byte[] { 1 }, LinkPriority.Control), "nothing new after the drain began");
                Assert.IsTrue(l.WaitClosed(15_000));
                Assert.AreEqual(2, l.MessageCount, "both queued messages were delivered before the socket closed");
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.ClosedCount == 1));
                Assert.AreEqual(LinkCloseReason.Drain, rig.Listener.ClosedList()[0].Item2);

                var l2 = new ClusterTestClientListener();
                ConnectResult r2 = rig.Connect(rig.City1(), l2);
                Assert.IsTrue(r2.Connected);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 2));
                Assert.IsTrue(rig.Server.CloseNode("city-1", LinkCloseReason.Maintenance));
                Assert.IsTrue(l2.WaitClosed(5000));
                Assert.IsTrue(WaitClosedReason(rig, LinkCloseReason.Maintenance));
                Assert.IsFalse(rig.Server.CloseNode("city-1", LinkCloseReason.Maintenance), "no live link any more");
                Assert.IsFalse(rig.Server.CloseNode("nobody", LinkCloseReason.Maintenance));
            }
        }

        [Test]
        public void TheFirstCloseReasonWins()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), l);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == 1));
                rig.Server.TryGetLink("city-1", out ILink hub);
                hub.Close(LinkCloseReason.Fenced);
                hub.Close(LinkCloseReason.Revoked);
                hub.Close(LinkCloseReason.None);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.ClosedCount == 1));
                Assert.AreEqual(LinkCloseReason.Fenced, rig.Listener.ClosedList()[0].Item2);
                Assert.AreEqual(1, rig.Closed(LinkCloseReason.Fenced));
                Assert.AreEqual(0, rig.Closed(LinkCloseReason.Revoked));
                Assert.AreEqual(LinkCloseReason.Fenced, hub.CloseReason);
            }
        }

        // ------------------------------------------------------------------ metrics and logs

        [Test]
        public void TheMetricLabelsAreAFixedSet_NoPeerCanInventOne_AndTheCatalogKnowsThem()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                // every series exists from the start with a name from the fixed enum sets
                IReadOnlyList<string> names = rig.Metrics.Names();
                int rejected = names.Count(n => n.StartsWith("sm_hub_node_rejected_total{reason=\""));
                int closed = names.Count(n => n.StartsWith("sm_hub_link_closed_total{reason=\""));
                Assert.AreEqual(ClusterReasons.RejectReasonCount - 1, rejected);
                Assert.AreEqual(ClusterReasons.CloseReasonCount - 1, closed);
                Assert.AreEqual(names.Count, rejected + closed);
                foreach (string r in ClusterReasons.AllRejectNames())
                    Assert.Contains("sm_hub_node_rejected_total{reason=\"" + r + "\"}", names.ToList());
                foreach (string r in ClusterReasons.AllCloseNames())
                    Assert.Contains("sm_hub_link_closed_total{reason=\"" + r + "\"}", names.ToList());

                // hostile traffic with hostile content creates no new series
                var rng = new Random(5);
                for (int i = 0; i < 20; i++)
                {
                    using (RawNode n = RawNode.Connect(rig.Port))
                    {
                        byte[] junk = ClusterKit.Bytes(rng.Next(1, 300), i);
                        n.SendRaw(Framing.Wrap(junk).Take(rng.Next(1, junk.Length + 4)).ToArray());
                    }
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Diag.TotalRejected >= 20, 10_000));
                CollectionAssert.AreEqual(names, rig.Metrics.Names(), "the set of series did not change");
                Assert.AreEqual(rig.Diag.TotalRejected, rig.Metrics.Names().Where(n => n.StartsWith("sm_hub_node_rejected_total")).Sum(n => rig.Metrics.Value(n)), "the metric and the plain counter agree");
            }
        }

        [Test]
        public void TheReasonNamesArePinned_NoGapsNoDuplicates_AndEveryValueHasAName()
        {
            var close = Enum.GetValues(typeof(LinkCloseReason)).Cast<LinkCloseReason>().ToList();
            var reject = Enum.GetValues(typeof(NodeRejectReason)).Cast<NodeRejectReason>().ToList();
            Assert.AreEqual(close.Count, ClusterReasons.CloseReasonCount);
            Assert.AreEqual(reject.Count, ClusterReasons.RejectReasonCount);
            Assert.AreEqual(close.Count, close.Select(c => ClusterReasons.Name(c)).Distinct().Count());
            Assert.AreEqual(reject.Count, reject.Select(c => ClusterReasons.Name(c)).Distinct().Count());
            foreach (LinkCloseReason c in close)
                Assert.IsTrue(ClusterReasons.Name(c).All(ch => (ch >= 'a' && ch <= 'z') || ch == '_'), c.ToString());
            foreach (NodeRejectReason c in reject)
                Assert.IsTrue(ClusterReasons.Name(c).All(ch => (ch >= 'a' && ch <= 'z') || ch == '_'), c.ToString());
            Assert.AreEqual("none", ClusterReasons.Name((LinkCloseReason)9999));
            Assert.AreEqual("none", ClusterReasons.Name((NodeRejectReason)(-3)));
            Assert.AreEqual("send_queue_full", ClusterReasons.Name(LinkCloseReason.SendQueueFull));
            Assert.AreEqual("auth_proof", ClusterReasons.Name(NodeRejectReason.AuthProof));
            Assert.AreEqual("unauth_limit", ClusterReasons.Name(NodeRejectReason.UnauthLimit));
        }

        [Test]
        public void NoSecretProofOrKeyAppearsInAnyLogLine_AfterAFullSessionOfGoodAndBadNodes()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                NodeCredentials good = rig.City1();
                string nodeSecretHex = Hex.Encode(rig.Secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1));
                string clusterHex = Hex.Encode(Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray());
                string clusterHexPrev = Hex.Encode(Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray());
                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(good, l);
                Assert.IsTrue(r.Connected);
                r.Link.Send(ClusterKit.Message(100, 1), LinkPriority.Login);
                r.Link.Close(LinkCloseReason.Application);
                NodeCredentials bad = NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", Enumerable.Repeat((byte)0xAB, 32).ToArray());
                RawNode n = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                NodeHello h = RawNode.MakeHello(bad, n.Session.ChannelBinding, NodeIds.NewIncarnationId());
                n.SendSealed(HandshakeCodec.Encode(h));
                n.TryReadFrame(2000, out _);
                n.Dispose();
                Assert.IsTrue(WaitRejected(rig, NodeRejectReason.AuthProof));
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.ClosedCount == 1));
                rig.Diag.Flush();
                string log = rig.Log.All();
                Assert.IsNotEmpty(log, "something was logged");
                foreach (string secret in new[] { nodeSecretHex, clusterHex, clusterHexPrev, Hex.Encode(h.Proof), Hex.Encode(rig.Identity.Current.Private), Convert.ToBase64String(rig.Identity.Current.Private), KeyText.Private(rig.Identity.Current.Private) })
                    StringAssert.DoesNotContain(secret, log);
                StringAssert.DoesNotContain(rig.Identity.PublicKeyBase64 + "x", log);
            }
        }

        // ------------------------------------------------------------------ concurrency and lifetime

        [Test]
        public void ManyNodesAtOnce_EachSendsManyMessages_EverythingArrivesIntactAndInOrder()
        {
            var allow = new StringBuilder();
            for (int i = 0; i < 12; i++)
                allow.Append("node city-" + (100 + i) + " role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:" + (7000 + i) + " kid=k1\n");
            using (ClusterHubRig rig = ClusterHubRig.Start(o => { o.MaxUnauthenticated = 64; o.MaxUnauthenticatedPerSource = 64; }, allow: allow.ToString())) // twelve nodes behind ONE address connect at once
            {
                const int Messages = 150;
                var results = new ConnectResult[12];
                var listeners = new ClusterTestClientListener[12];
                var errors = new List<string>();
                var threads = Enumerable.Range(0, 12).Select(k => new Thread(() =>
                {
                    try
                    {
                        listeners[k] = new ClusterTestClientListener();
                        results[k] = rig.Connect(rig.Mint("city-" + (100 + k), NodeRole.City, 1), listeners[k]);
                        if (!results[k].Connected)
                        {
                            lock (errors)
                                errors.Add("node " + k + ": " + results[k].Detail);
                            return;
                        }
                        var rng = new Random(k);
                        for (int i = 0; i < Messages; i++)
                        {
                            int size = rng.Next(5) == 0 ? rng.Next(8 * 1024, 100 * 1024) : rng.Next(8, 3000);
                            byte[] m = ClusterKit.Message(size, k * 1000 + i, (byte)k);
                            m[1] = (byte)(i >> 8);
                            m[2] = (byte)i;
                            // sends are never refused here: the queue is generous and the hub reads
                            while (results[k].Link.Send(m, LinkPriority.Save) == EnqueueResult.QueueFull)
                                Thread.Sleep(5);
                        }
                    }
                    catch (Exception e)
                    {
                        lock (errors)
                            errors.Add("node " + k + ": " + e);
                    }
                })).ToList();
                threads.ForEach(t => t.Start());
                threads.ForEach(t => t.Join());
                Assert.IsEmpty(errors, string.Join("\n", errors));
                Assert.IsTrue(rig.Listener.WaitMessages(12 * Messages, 60_000), "received " + rig.Listener.MessageCount);
                var perNode = rig.Listener.Messages.ToArray().GroupBy(t => t.Item2[0]).ToDictionary(g => g.Key, g => g.Select(t => t.Item2).ToList());
                Assert.AreEqual(12, perNode.Count);
                foreach (var kv in perNode)
                {
                    Assert.AreEqual(Messages, kv.Value.Count, "node " + kv.Key);
                    var rng = new Random(kv.Key); // the same sequence the sender used
                    for (int i = 0; i < Messages; i++)
                    {
                        int size = rng.Next(5) == 0 ? rng.Next(8 * 1024, 100 * 1024) : rng.Next(8, 3000);
                        byte[] expected = ClusterKit.Message(size, kv.Key * 1000 + i, kv.Key);
                        expected[1] = (byte)(i >> 8);
                        expected[2] = (byte)i;
                        CollectionAssert.AreEqual(expected, kv.Value[i], "node " + kv.Key + " message " + i + " (order and content)");
                    }
                }
                foreach (ConnectResult r in results)
                    r.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test]
        public void DisposeStopsEveryThread_AndTellsEveryLinkExactlyOnce()
        {
            ClusterHubRig rig = ClusterHubRig.Start();
            var clients = new List<Tuple<ConnectResult, ClusterTestClientListener>>();
            foreach (string id in new[] { "city-1", "city-2" })
            {
                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.Mint(id, NodeRole.City, id == "city-1" ? 1u : 2u), l);
                Assert.IsTrue(r.Connected);
                clients.Add(Tuple.Create(r, l));
            }
            using (RawNode pre = RawNode.Connect(rig.Port))
            {
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 3));
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.LiveThreadCount >= 1 + 3 + 2), "accept + three link threads + two writers, now " + rig.Server.LiveThreadCount);
                var sw = Stopwatch.StartNew();
                rig.Dispose();
                Assert.Less(sw.ElapsedMilliseconds, 3000, "an orderly stop");
                Assert.AreEqual(0, rig.Server.LiveThreadCount, "every thread of the server has exited");
                Assert.AreEqual(0, rig.Server.ConnectionCount);
                Assert.AreEqual(2, rig.Listener.ClosedCount);
                Assert.IsTrue(rig.Listener.ClosedList().All(c => c.Item2 == LinkCloseReason.HubStopping));
                Assert.IsTrue(pre.PeerClosed(2000));
                foreach (var c in clients)
                    Assert.IsTrue(c.Item2.WaitClosed(5000));
                // a new connection finds nobody there
                Assert.Throws<SocketException>(() => RawNode.Connect(rig.Port).Dispose());
            }
        }

        [Test]
        public void ADisposeWhileAListenerIsBlocked_IsBoundedByTheStopTimeout()
        {
            ClusterHubRig rig = ClusterHubRig.Start(o => o.StopTimeoutMs = 600);
            var gate = new ManualResetEventSlim(false);
            int entered = 0;
            rig.Listener.OnMessageHook = (l, m) =>
            {
                Interlocked.Increment(ref entered);
                gate.Wait(20_000);
            };
            var cl = new ClusterTestClientListener();
            ConnectResult r = rig.Connect(rig.City1(), cl);
            Assert.IsTrue(r.Connected);
            r.Link.Send(ClusterKit.Message(10, 1), LinkPriority.Login);
            Assert.IsTrue(ClusterKit.WaitFor(() => Volatile.Read(ref entered) == 1));
            var sw = Stopwatch.StartNew();
            rig.Dispose();
            Assert.Less(sw.ElapsedMilliseconds, 5000, "Dispose gives up on a stuck callback after the stop timeout (it does not hang the process)");
            gate.Set();
            Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.LiveThreadCount == 0, 5000), "the stuck thread ends as soon as its callback returns");
        }

        [Test]
        public void TwoThousandConnectCloseCycles_LeakNoThread_AndEveryLinkIsClosedOnce()
        {
            int before = Process.GetCurrentProcess().Threads.Count;
            ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.MaxUnauthenticated = 256;
                o.MaxLinks = 4096;
                o.PreAuthTimeoutMs = 1000;
            });
            int authenticated = 0;
            SecureTcpClient client = rig.Client(rig.City1());
            byte[] pub = rig.Identity.Current.Public;
            for (int i = 0; i < 2000; i++)
            {
                switch (i % 4)
                {
                    case 0:
                        using (RawNode n = RawNode.Connect(rig.Port))
                        {
                        }
                        break;
                    case 1:
                        using (RawNode n = RawNode.Connect(rig.Port))
                            n.SendRaw(Framing.Wrap(ClusterKit.Bytes(SecureChannelProtocol.HelloSize, i)));
                        break;
                    case 2:
                        using (RawNode n = RawNode.Handshake(rig.Port, pub, NodeRole.City))
                        {
                        }
                        break;
                    default:
                        {
                            var l = new ClusterTestClientListener();
                            ConnectResult r = client.Connect("127.0.0.1", rig.Port, NodeIds.NewIncarnationId(), 0, l);
                            if (r.Connected)
                            {
                                authenticated++;
                                r.Link.Close(LinkCloseReason.Application);
                                Assert.IsTrue(r.Link.WaitClosed(5000), "cycle " + i);
                            }
                            break;
                        }
                }
            }
            Assert.Greater(authenticated, 400, "most of the full handshakes succeeded");
            Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 0 && rig.Server.LiveThreadCount == 1, 20_000),
                "all link threads are gone: connections " + rig.Server.ConnectionCount + ", threads " + rig.Server.LiveThreadCount);
            Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.ClosedCount == rig.Listener.OpenCount, 10_000), "every opened link was closed exactly once");
            Assert.AreEqual(authenticated, rig.Listener.OpenCount);
            Assert.LessOrEqual(rig.Server.PeakThreadCount, 1 + 2 * 4096, "the peak is bounded by the link limit");
            Assert.AreEqual(0, rig.Server.UnauthenticatedCount);
            Assert.LessOrEqual(rig.Server.TrackedSources, rig.Options.MaxTrackedSources);
            rig.Dispose();
            Assert.AreEqual(0, rig.Server.LiveThreadCount);
            Assert.IsTrue(ClusterKit.WaitFor(() => Process.GetCurrentProcess().Threads.Count <= before + 4, 10_000),
                "OS threads before " + before + ", after " + Process.GetCurrentProcess().Threads.Count);
        }

        [Test]
        public void Measure_WhatAHelloCostsTheHub_IsPrinted_AndStaysFarBelowTheTimeouts()
        {
            // Informational: the numbers the "honest limits" section quotes. Wall time of the responder alone (no sockets), 4 shared vCPU, .NET 8 JIT.
            ServerIdentity id = ServerIdentity.Generate();
            var responders = NodeRoles.All.Select(r => new SecureResponder(id.Accepted, NodeRoles.Prologue(r))).ToArray();
            byte[] hello = new SecureInitiator(id.Current.Public, NodeRoles.Prologue(NodeRole.Zone)).CreateHello(); // the LAST role the hub tries: the worst case of a valid hello
            byte[] wrongPrologue = new SecureInitiator(id.Current.Public, Encoding.ASCII.GetBytes("SMHUB1|link|nobody")).CreateHello(); // tries all three roles and fails
            byte[] unknownKey = new SecureInitiator(ServerIdentity.Generate().Current.Public, NodeRoles.Prologue(NodeRole.City)).CreateHello();
            const int N = 300;
            Func<Action, double> time = a =>
            {
                a();
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < N; i++)
                    a();
                return sw.Elapsed.TotalMilliseconds / N;
            };
            double valid = time(() =>
            {
                for (int i = 0; i < responders.Length; i++)
                    if (responders[i].TryAccept(hello, out _, out SecureSession s))
                    {
                        s.Dispose();
                        break;
                    }
            });
            double wrong = time(() =>
            {
                for (int i = 0; i < responders.Length; i++)
                    responders[i].TryAccept(wrongPrologue, out _, out _);
            });
            double unknown = time(() => responders[0].HoldsKeyOf(unknownKey, 0));
            double proof = time(() => NodeAuth.ComputeProof(new byte[32], new byte[32], "city-1", "city", 1));
            TestContext.Out.WriteLine("hub CPU per hello (4 shared vCPU, .NET 8 JIT): valid hello for the last role tried " + valid.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                                      " ms, hello that fails under all three roles " + wrong.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " ms, hello for a key the hub does not hold " +
                                      unknown.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + " ms, one node proof (HMAC) " + proof.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + " ms");
            Assert.Less(valid, 50, "a hello must stay far below the 3 s pre-auth timeout");
            Assert.Less(wrong, 50);
            Assert.Less(unknown, 1, "an unknown key costs no elliptic-curve work");
        }

        [Test]
        public void TheAcceptLoopSurvivesAFloodOfHalfOpenAndResetConnections()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.MaxUnauthenticated = 32))
            {
                for (int i = 0; i < 300; i++)
                {
                    var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    s.Connect(IPAddress.Loopback, rig.Port);
                    if (i % 3 == 0)
                        s.LingerState = new LingerOption(true, 0); // closes with a reset
                    s.Close();
                }
                var l = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), l);
                Assert.IsTrue(r.Connected, "the hub still serves real nodes: " + r.Detail);
                r.Link.Close(LinkCloseReason.Application);
            }
        }
    }
}
#endif
