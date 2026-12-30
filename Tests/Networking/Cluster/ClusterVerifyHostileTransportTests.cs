#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Helpers of the hostile-peer verification of the secure TCP transport (test code only).</summary>
    internal static class HostileKit
    {
        public static RawNode Handshaken(ClusterHubRig rig, NodeRole role) => RawNode.Handshake(rig.Port, rig.Identity.Current.Public, role);

        /// <summary>A raw node that completed the handshake AND the NodeHello (it holds a Welcome).</summary>
        public static RawNode Authenticated(ClusterHubRig rig, NodeCredentials c, out Welcome welcome, string incarnation = null, ulong generation = 0)
        {
            RawNode n = Handshaken(rig, c.Role);
            Assert.IsNotNull(n.Session, "the hub did not answer a valid hello");
            n.SendNodeHello(c, incarnation, generation);
            Assert.IsTrue(n.TryReadPlain(5000, out byte[] plain), "no answer to a valid NodeHello");
            welcome = HandshakeCodec.DecodeWelcome(plain);
            return n;
        }

        public static ILink HubLinkOf(ClusterHubRig rig, string nodeId)
        {
            ILink link = null;
            Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.TryGetLink(nodeId, out link), 5000), "the hub never opened a link for " + nodeId);
            return link;
        }

        public static void SendMessage(RawNode n, byte[] message) => n.SendSealed(LinkRecordFormat.SingleRecord(message));

        public static byte[] ChunkOf(byte kind, uint id, ushort index, ushort total, int payload = LinkLimits.ChunkPayload) =>
            LinkRecordFormat.ChunkRecord(kind, id, index, total, new byte[payload], 0, payload);

        public static byte[] LengthHeader(uint length) => new[] { (byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length };

        /// <summary>Bytes allocated by the process so far (precise on .NET 5+; the managed heap size elsewhere, e.g. Mono).</summary>
        public static long AllocatedBytes()
        {
#if NET5_0_OR_GREATER
            return GC.GetTotalAllocatedBytes(true);
#else
            return GC.GetTotalMemory(true);
#endif
        }

        /// <summary>Bytes allocated by the calling thread so far; -1 where the runtime cannot say.</summary>
        public static long AllocatedBytesOfThread()
        {
#if NET5_0_OR_GREATER
            return GC.GetAllocatedBytesForCurrentThread();
#else
            return -1;
#endif
        }

        public static int ProcThreads()
        {
            foreach (string line in File.ReadLines("/proc/self/status"))
                if (line.StartsWith("Threads:", StringComparison.Ordinal))
                    return int.Parse(line.Substring(8).Trim(), System.Globalization.CultureInfo.InvariantCulture);
            return -1;
        }

        public static int ProcFds() => Directory.GetFileSystemEntries("/proc/self/fd").Length;

        public static int HighestFd()
        {
            int max = 0;
            foreach (string e in Directory.GetFileSystemEntries("/proc/self/fd"))
                if (int.TryParse(Path.GetFileName(e), out int n) && n > max)
                    max = n;
            return max;
        }

        public static string RepoRoot()
        {
            string[] starts = { Environment.GetEnvironmentVariable("SM_REPO_ROOT"), AppContext.BaseDirectory, Directory.GetCurrentDirectory(), "/home/user/SimpleMovementsUnityPackage" };
            foreach (string s in starts)
            {
                if (string.IsNullOrEmpty(s))
                    continue;
                var d = new DirectoryInfo(s);
                while (d != null)
                {
                    if (Directory.Exists(Path.Combine(d.FullName, "Networking", "Core", "Cluster", "Transport")))
                        return d.FullName;
                    d = d.Parent;
                }
            }
            return null;
        }

        public static string Hex(byte[] b) => Security_Hex(b);

        private static string Security_Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            for (int i = 0; i < b.Length; i++)
                sb.Append(b[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }

    /// <summary>
    /// ADVERSARIAL VERIFICATION of the secure TCP transport, from the point of view of a hostile peer on a real loopback socket. A test that PASSES says an attack was tried and the transport held; a test that FAILS is a finding
    /// (the message says what the attacker got). Names start with Verify_.
    /// </summary>
    [TestFixture]
    public class ClusterVerifyHostileTransportTests
    {
        // ======================================================================================================== admission: who can take the accept slots
        /// <summary>
        /// FINDING H1. The per-source connect bucket is keyed by the source ADDRESS only, so every node process that lives behind one address shares ONE bucket (default burst 8, 2 per second). A compromised
        /// node process (or anything else on that host) that opens and drops connections empties the bucket and an honest sibling on the same host cannot connect: its connect is reset at accept with ConnectRate.
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_FloodFromOneNodeStarvesHonestSiblingOnTheSameAddress()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.ConnectBurstPerSource = 8;
                o.ConnectPerSecondPerSource = 2;
            }))
            {
                for (int i = 0; i < 40; i++)
                {
                    try
                    {
                        using (RawNode junk = RawNode.Connect(rig.Port))
                        {
                        }
                    }
                    catch (SocketException)
                    {
                    }
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.ConnectRate) >= 20, 3000), "the flood did not even use up the bucket (setup)");
                var listener = new ClusterTestClientListener();
                ConnectResult honest = rig.Connect(rig.Mint("city-2", NodeRole.City, 2), listener);
                Assert.AreEqual(ConnectOutcome.Connected, honest.Outcome,
                    "an honest node (city-2, a different process on the same host) was refused (" + honest.Outcome + ") because another process behind the same address used up the shared per-source bucket; ConnectRate refusals=" + rig.Rejected(NodeRejectReason.ConnectRate));
            }
        }

        /// <summary>
        /// FINDING H2. There is no cap on the unauthenticated sockets ONE source address may hold: with the default budget (burst 8, refill 2 per second) one source holds 8 slots at once and about 2 more per second,
        /// so within the 3 s pre-auth timeout it holds 13 of the 16 slots. Nodes behind other addresses are then left with 3 slots (and with a wider allowed network, with none).
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_OneSourceCannotPinMostOfTheUnauthenticatedSlots()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.ConnectBurstPerSource = 8;
                o.ConnectPerSecondPerSource = 2;
                o.PreAuthTimeoutMs = 3000;
                o.MaxUnauthenticated = 16;
            }))
            {
                var held = new List<RawNode>();
                int peak = 0;
                try
                {
                    long end = MonotonicClock.NowMs() + 2800;
                    while (MonotonicClock.NowMs() < end)
                    {
                        try
                        {
                            held.Add(RawNode.Connect(rig.Port));
                        }
                        catch (SocketException)
                        {
                        }
                        peak = Math.Max(peak, rig.Server.UnauthenticatedCount);
                        Thread.Sleep(15);
                    }
                    peak = Math.Max(peak, rig.Server.UnauthenticatedCount);
                }
                finally
                {
                    foreach (RawNode n in held)
                        n.Dispose();
                }
                TestContext.Out.WriteLine("peak unauthenticated sockets held by ONE source in 2.8 s: " + peak + " of " + rig.Options.MaxUnauthenticated);
                Assert.LessOrEqual(peak, rig.Options.MaxUnauthenticated / 2, "one source address pinned " + peak + " of " + rig.Options.MaxUnauthenticated + " unauthenticated slots (no per-source concurrency cap)");
            }
        }

        /// <summary>100 half-open sockets: 16 stay (the newest), each later one evicts the oldest silent one at once and is counted, the accept loop stays responsive, an honest node during the flood is NOT kept out (it takes a silent socket's slot, F10), and the slots come back when the flood ends.</summary>
        [Test, Timeout(60000)]
        public void Verify_HalfOpenFloodOf100SocketsKeeps16AndStaysResponsive()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.MaxUnauthenticated = 16;
                o.MaxUnauthenticatedPerSource = 16; // this test is about the GLOBAL cap and has one source: lift the per-source share (the test of that share is Verify_OneSourceCannotPinMostOfTheUnauthenticatedSlots)
                o.PreAuthTimeoutMs = 3000;
            }))
            {
                var socks = new List<RawNode>();
                try
                {
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < 100; i++)
                        socks.Add(RawNode.Connect(rig.Port));
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.UnauthLimit) >= 84, 2000), "the 17th..100th socket did not each evict an older silent one promptly; evicted=" + rig.Rejected(NodeRejectReason.UnauthLimit));
                    Assert.Less(sw.ElapsedMilliseconds, 2500, "evicting 84 sockets took too long: the accept loop is not responsive");
                    int open = 0;
                    foreach (RawNode s in socks)
                        if (!s.PeerClosed(30))
                            open++;
                    Assert.AreEqual(16, open, "exactly MaxUnauthenticated sockets may stay open");
                    Assert.AreEqual(16, rig.Server.UnauthenticatedCount);

                    // an honest node during the flood is NOT kept out: it takes the slot of the oldest silent socket (a silent socket needs no secret, so holding the slots must not be enough to keep honest nodes away)
                    var listener = new ClusterTestClientListener();
                    var t = Stopwatch.StartNew();
                    ConnectResult during = rig.Connect(rig.City1(), listener);
                    Assert.Less(t.ElapsedMilliseconds, 2000, "an honest connect during the flood hung");
                    Assert.AreEqual(ConnectOutcome.Connected, during.Outcome, "the flood kept an honest node out: " + during.Detail);
                    during.Link.Close(LinkCloseReason.Application);
                }
                finally
                {
                    foreach (RawNode n in socks)
                        n.Dispose();
                }
                // slots recover
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.UnauthenticatedCount == 0, 4000), "the unauthenticated slots never came back: " + rig.Server.UnauthenticatedCount);
                var l2 = new ClusterTestClientListener();
                ConnectResult after = rig.Connect(rig.City1(), l2);
                Assert.AreEqual(ConnectOutcome.Connected, after.Outcome, "the hub did not recover after the flood");
                after.Link.Close(LinkCloseReason.Application);
            }
        }

        /// <summary>A source address outside every allowed network is closed at accept, before a byte is read and without a thread: even a perfectly valid hello is never answered.</summary>
        [Test, Timeout(60000)]
        public void Verify_ConnectionFromOutsideEveryAllowedNetworkIsClosedBeforeAByteIsRead()
        {
            string onlyFar = "node far-1 role=city serial=1 cidr=10.0.0.0/8 advertise=10.0.0.9:7401 kid=k1\n";
            using (ClusterHubRig rig = ClusterHubRig.Start(null, onlyFar))
            {
                for (int i = 0; i < 5; i++)
                {
                    using (RawNode n = RawNode.Connect(rig.Port))
                    {
                        try
                        {
                            n.SendFrame(new SecureInitiator(rig.Identity.Current.Public, NodeRoles.Prologue(NodeRole.City)).CreateHello());
                        }
                        catch (SocketException)
                        {
                            // already reset: the hub closed at accept, before reading
                        }
                        Assert.IsFalse(n.TryReadFrame(500, out byte[] answer), "the hub answered a hello from a source address that is not allowed");
                    }
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.Address) == 5, 3000), "refused at accept: " + rig.Rejected(NodeRejectReason.Address) + " of 5");
                Assert.AreEqual(1, rig.Server.PeakThreadCount, "a thread was started for a source address that is not allowed");
                Assert.AreEqual(0, rig.Server.ConnectionCount);
                Assert.AreEqual(0, rig.Rejected(NodeRejectReason.Handshake), "the hello was read");
                // the same list, a node whose network includes the source: welcome
                Assert.IsTrue(rig.AllowList.TryLoadText(onlyFar + "node near-1 role=city serial=1 cidr=127.0.0.1/32 advertise=127.0.0.1:7001 kid=k1\n", out _));
                ConnectResult ok = rig.Connect(rig.Mint("near-1", NodeRole.City, 1), new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.Connected, ok.Outcome);
                ok.Link.Close(LinkCloseReason.Application);
            }
        }

        /// <summary>A log sink that blocks (the diagnostics write synchronously to it).</summary>
        private sealed class GatedSink : ILogSink
        {
            public readonly ManualResetEventSlim Gate = new ManualResetEventSlim(false);
            private int blocked;

            public int Blocked => Volatile.Read(ref blocked);

            public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
            {
                Interlocked.Increment(ref blocked);
                Gate.Wait(10_000);
            }
        }

        /// <summary>
        /// FINDING H9. The accept thread logs every refusal through <c>ClusterDiagnostics</c>, which writes to the sink on the CALLING thread (the first five lines per reason per second). A sink that blocks (a full stdout pipe, a hung
        /// journald, a slow disk) therefore freezes the one thread that accepts every node: an honest node connects at the TCP level and is never read.
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_ABlockedLogSinkCannotFreezeTheAcceptLoop()
        {
            ServerIdentity identity = ServerIdentity.Generate();
            ClusterSecrets secrets = ClusterSecrets.Create("k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray());
            var allow = new NodeAllowListHolder();
            Assert.IsTrue(allow.TryLoadText("node far-1 role=city serial=1 cidr=10.0.0.0/8 advertise=10.0.0.9:7401 kid=k1\n", out _));
            var sink = new GatedSink();
            SecureTcpOptions opts = ClusterHubRig.FastOptions();
            try
            {
                using (var server = new SecureTcpServer(opts, identity, allow, secrets, new ClusterTestListener(), new ClusterTestAdmitter(), new ClusterDiagnostics(sink)))
                {
                    server.Start();
                    int port = server.LocalEndPoint.Port;
                    using (RawNode.Connect(port)) // a source that is not allowed: refused at accept, and logged
                    {
                        Assert.IsTrue(ClusterKit.WaitFor(() => sink.Blocked >= 1, 3000), "setup: the refusal was not logged");
                    }
                    Assert.IsTrue(allow.TryLoadText(ClusterKit.DefaultAllow, out _));
                    NodeCredentials c = NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1));
                    SecureTcpOptions nodeOptions = opts.Clone();
                    nodeOptions.HandshakeTimeoutMs = 3000;
                    var client = new SecureTcpClient(nodeOptions, c, ClusterKit.Pins(identity));
                    ConnectResult r = client.Connect("127.0.0.1", port, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener());
                    Assert.AreEqual(ConnectOutcome.Connected, r.Outcome, "an honest node could not connect while the log sink was blocked (" + r.Outcome + "): the accept thread is stuck inside the sink");
                    r.Link?.Close(LinkCloseReason.Application);
                }
            }
            finally
            {
                sink.Gate.Set();
            }
        }

        // ======================================================================================================== slowloris
        [Test, Timeout(60000)]
        public void Verify_SlowlorisBeforeTheHandshakeIsCutAtThePreAuthTimeout()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 2000))
            {
                byte[] hello = Framing.Wrap(new SecureInitiator(rig.Identity.Current.Public, NodeRoles.Prologue(NodeRole.City)).CreateHello());
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    var sw = Stopwatch.StartNew();
                    int sent = 0;
                    bool closed = false;
                    while (sw.ElapsedMilliseconds < 8000 && sent < hello.Length)
                    {
                        try
                        {
                            n.Socket.Send(hello, sent, 1, SocketFlags.None);
                            sent++;
                        }
                        catch (SocketException)
                        {
                            closed = true;
                            break;
                        }
                        if (n.PeerClosed(1000))
                        {
                            closed = true;
                            break;
                        }
                    }
                    long cutAt = sw.ElapsedMilliseconds;
                    Assert.IsTrue(closed, "the hub never cut a peer that sends one byte per second (sent " + sent + " bytes in " + cutAt + " ms)");
                    Assert.LessOrEqual(cutAt, 2000 + 1500, "cut too late: " + cutAt + " ms");
                    Assert.LessOrEqual(sent, 4, "the hub accepted " + sent + " bytes of a hello dripped at 1 byte/s");
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.Timeout) >= 1, 2000), "the slow peer was not counted as a Timeout");
                }
            }
        }

        [Test, Timeout(60000)]
        public void Verify_SlowlorisAfterTheHandshakeBeforeTheNodeHelloIsCut()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 2000))
            {
                NodeCredentials c = rig.City1();
                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                {
                    Assert.IsNotNull(n.Session);
                    byte[] hello = Framing.Wrap(n.Session.Seal(HandshakeCodec.Encode(RawNode.MakeHello(c, n.Session.ChannelBinding, NodeIds.NewIncarnationId()))));
                    var sw = Stopwatch.StartNew();
                    int sent = 0;
                    bool closed = false;
                    while (sw.ElapsedMilliseconds < 8000 && sent < hello.Length)
                    {
                        try
                        {
                            n.Socket.Send(hello, sent, 1, SocketFlags.None);
                            sent++;
                        }
                        catch (SocketException)
                        {
                            closed = true;
                            break;
                        }
                        if (n.PeerClosed(1000))
                        {
                            closed = true;
                            break;
                        }
                    }
                    Assert.IsTrue(closed, "a valid NodeHello dripped at one byte per second was never cut");
                    Assert.LessOrEqual(sw.ElapsedMilliseconds, 2000 + 1500);
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.Timeout) >= 1, 2000));
                    Assert.AreEqual(0, rig.Listener.OpenCount, "a link must not open for a NodeHello that never completed");
                }
            }
        }

        [Test, Timeout(60000)]
        public void Verify_SlowlorisAfterAuthenticationIsCutByTheIdleTimeout()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.IdleTimeoutMs = 2500))
            {
                using (RawNode n = HostileKit.Authenticated(rig, rig.City1(), out _))
                {
                    byte[] record = Framing.Wrap(n.Session.Seal(LinkRecordFormat.SingleRecord(new byte[] { 0x42, 1, 2, 3, 4, 5, 6, 7, 8, 9 })));
                    var sw = Stopwatch.StartNew();
                    int sent = 0;
                    bool closed = false;
                    while (sw.ElapsedMilliseconds < 9000 && sent < record.Length - 1)
                    {
                        try
                        {
                            n.Socket.Send(record, sent, 1, SocketFlags.None); // never the last byte: the record never completes
                            sent++;
                        }
                        catch (SocketException)
                        {
                            closed = true;
                            break;
                        }
                        if (n.PeerClosed(500))
                        {
                            closed = true;
                            break;
                        }
                    }
                    Assert.IsTrue(closed, "an authenticated peer that drips one byte at a time was never cut");
                    Assert.LessOrEqual(sw.ElapsedMilliseconds, 2500 + 1500, "cut too late");
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Closed(LinkCloseReason.IdleTimeout) == 1, 2000), "the link did not end as IdleTimeout");
                    Assert.AreEqual(0, rig.Listener.MessageCount, "an incomplete record must never reach the listener");
                }
            }
        }

        // ======================================================================================================== frame length prefixes in every state
        [Test, Timeout(120000)]
        public void Verify_LengthPrefixMatrixInEveryStateClosesAtOnceAndAllocatesNothing()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 3000))
            {
                long before = HostileKit.AllocatedBytes();
                uint[] hostile = { 0u, 0x7FFFFFFFu, 0x80000000u, 0xFFFFFFFFu };
                var failures = new List<string>();

                // state 1: awaiting the hello (cap 256)
                foreach (uint len in hostile.Concat(new[] { (uint)LinkLimits.AwaitHelloFrameMax + 1 }))
                    using (RawNode n = RawNode.Connect(rig.Port))
                    {
                        var sw = Stopwatch.StartNew();
                        n.SendRaw(HostileKit.LengthHeader(len));
                        if (!n.PeerClosed(1500) || sw.ElapsedMilliseconds > 1000)
                            failures.Add("hello state, length " + len + ": not closed at once (" + sw.ElapsedMilliseconds + " ms)");
                    }

                // state 2: awaiting the NodeHello (cap 1 KiB), after a valid handshake
                foreach (uint len in hostile.Concat(new[] { (uint)LinkLimits.AwaitNodeHelloFrameMax + 1 }))
                    using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                    {
                        Assert.IsNotNull(n.Session);
                        var sw = Stopwatch.StartNew();
                        n.SendRaw(HostileKit.LengthHeader(len));
                        if (!n.PeerClosed(1500) || sw.ElapsedMilliseconds > 1000)
                            failures.Add("NodeHello state, length " + len + ": not closed at once (" + sw.ElapsedMilliseconds + " ms)");
                    }

                // state 3: authenticated (cap = one sealed record)
                int badFrames = 0;
                foreach (uint len in hostile.Concat(new[] { (uint)LinkLimits.AuthenticatedFrameMax + 1 }))
                {
                    NodeCredentials c = rig.City1();
                    using (RawNode n = HostileKit.Authenticated(rig, c, out _))
                    {
                        var sw = Stopwatch.StartNew();
                        n.SendRaw(HostileKit.LengthHeader(len));
                        if (!n.PeerClosed(1500) || sw.ElapsedMilliseconds > 1000)
                            failures.Add("authenticated state, length " + len + ": not closed at once (" + sw.ElapsedMilliseconds + " ms)");
                        else
                            badFrames++;
                    }
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.LinkCount == 0, 3000), "the hostile link did not go away");
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Closed(LinkCloseReason.BadFrame) >= badFrames, 3000), "authenticated hostile lengths must end as BadFrame: " + rig.Closed(LinkCloseReason.BadFrame) + " of " + badFrames);
                long allocated = HostileKit.AllocatedBytes() - before;
                TestContext.Out.WriteLine("bytes allocated by 15 hostile length prefixes (incl. 3 + 5 handshakes): " + allocated);
                Assert.Less(allocated, 64L * 1024 * 1024, "hostile length prefixes made the hub allocate " + allocated + " bytes: allocation must follow the cap of the state, not the claimed length");
                Assert.IsEmpty(failures, string.Join("\n", failures));
            }
        }

        // ======================================================================================================== handshake abuse
        [Test, Timeout(60000)]
        public void Verify_ValidHandshakeThenGarbageThenSilence()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 1500))
            {
                // garbage where the NodeHello belongs
                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                {
                    var junk = new byte[87];
                    new Random(7).NextBytes(junk);
                    n.SendFrame(junk);
                    Assert.IsTrue(n.PeerClosed(2000), "garbage instead of a NodeHello must close the connection");
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.Handshake) >= 1, 2000));
                // a sealed but undecodable NodeHello
                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                {
                    n.SendSealed(new byte[] { HandshakeOps.NodeHello, 1, 2, 3 });
                    Assert.IsTrue(n.PeerClosed(2000));
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.Malformed) >= 1, 2000), "a truncated NodeHello must be Malformed");
                // silence after a valid handshake
                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                {
                    var sw = Stopwatch.StartNew();
                    Assert.IsTrue(n.PeerClosed(4000), "a peer that completes the handshake and then says nothing was never cut");
                    Assert.LessOrEqual(sw.ElapsedMilliseconds, 1500 + 1500);
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.Timeout) >= 1, 2000));
                // valid auth, then garbage records
                using (RawNode n = HostileKit.Authenticated(rig, rig.City1(), out _))
                {
                    var junk = new byte[200];
                    new Random(8).NextBytes(junk);
                    n.SendFrame(junk);
                    Assert.IsTrue(n.PeerClosed(2000));
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Closed(LinkCloseReason.ChannelFailure) == 1, 2000), "garbage after authentication must end as ChannelFailure");
                Assert.AreEqual(0, rig.Listener.MessageCount);
            }
        }

        /// <summary>A proof (and the whole NodeHello) captured on channel A is useless on channel B.</summary>
        [Test, Timeout(60000)]
        public void Verify_ProofReplayedOnAnotherChannelIsRefused()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                NodeCredentials c = rig.City1();
                RawNode a = HostileKit.Handshaken(rig, NodeRole.City);
                RawNode b = HostileKit.Handshaken(rig, NodeRole.City);
                try
                {
                    Assert.IsNotNull(a.Session);
                    Assert.IsNotNull(b.Session);
                    Assert.AreNotEqual(HostileKit.Hex(a.Session.ChannelBinding), HostileKit.Hex(b.Session.ChannelBinding), "two channels with one binding");
                    byte[] plainA = HandshakeCodec.Encode(RawNode.MakeHello(c, a.Session.ChannelBinding, NodeIds.NewIncarnationId()));
                    // the attacker saw plainA's content (it is the proof it wants to reuse) and sends it, sealed, on channel B
                    b.SendSealed(plainA);
                    Assert.IsTrue(b.TryReadPlain(3000, out byte[] answer), "no answer to the replayed NodeHello");
                    Assert.AreEqual(HandshakeOps.Reject, answer[0], "a replayed proof must be refused");
                    Assert.AreEqual(RejectReason.Auth, HandshakeCodec.DecodeReject(answer).Reason);
                    Assert.AreEqual(1, rig.Rejected(NodeRejectReason.AuthProof));
                    Assert.AreEqual(0, rig.Admitter.Calls, "the admitter must not be asked about a replayed proof");
                    // control: the same bytes on their own channel are accepted
                    a.SendSealed(plainA);
                    Assert.IsTrue(a.TryReadPlain(3000, out byte[] ok));
                    Assert.AreEqual(HandshakeOps.Welcome, ok[0], "the genuine NodeHello on its own channel must be welcomed");
                }
                finally
                {
                    a.Dispose();
                    b.Dispose();
                }
            }
        }

        /// <summary>
        /// Proofs for another node id, role, serial or kid are refused, ALL with the same one generic wire answer (same length), and each costs exactly the same two HMACs.
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_ProofsOfAnotherIdentityAreRefusedWithOneWireAnswer()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                byte[] secret1 = rig.Secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1);
                var lengths = new List<int>();
                int clientOps = 0; // HMACs this TEST computes (they are counted by the same static counter)
                Func<string, byte[]> derive = id =>
                {
                    clientOps++;
                    return rig.Secrets.DeriveNodeSecret("k1", id, NodeRole.City, 1);
                };
                long opsBefore = NodeAuth.Operations;
                int attempts = 0;

                Action<string, NodeRole, Func<byte[], NodeHello>> attempt = (label, prologue, build) =>
                {
                    using (RawNode n = HostileKit.Handshaken(rig, prologue))
                    {
                        Assert.IsNotNull(n.Session, label);
                        n.SendSealed(HandshakeCodec.Encode(build(n.Session.ChannelBinding)));
                        Assert.IsTrue(n.TryReadFrame(3000, out byte[] frame), label + ": no answer");
                        lengths.Add(frame.Length);
                        Assert.IsTrue(n.Session.TryOpen(frame, null, out byte[] plain), label);
                        Assert.AreEqual(HandshakeOps.Reject, plain[0], label + ": not refused");
                        Assert.AreEqual(RejectReason.Auth, HandshakeCodec.DecodeReject(plain).Reason, label + ": a distinguishable reason");
                        attempts++;
                    }
                };

                NodeHello Base(byte[] bind, string id, string role, uint serial, string kid, byte[] proofSecret, string proofId, string proofRole, uint proofSerial)
                {
                    clientOps++;
                    return BaseCore(bind, id, role, serial, kid, proofSecret, proofId, proofRole, proofSerial);
                }

                NodeHello BaseCore(byte[] bind, string id, string role, uint serial, string kid, byte[] proofSecret, string proofId, string proofRole, uint proofSerial) => new NodeHello
                {
                    ProtocolVersion = ClusterProtocol.ProtocolVersion,
                    BuildId = BuildId.Current,
                    NodeId = id,
                    Role = role,
                    Serial = serial,
                    Kid = kid,
                    IncarnationId = NodeIds.NewIncarnationId(),
                    ClaimedGeneration = 0,
                    Proof = NodeAuth.ComputeProof(proofSecret, bind, proofId, proofRole, proofSerial),
                };

                attempt("claims another node id", NodeRole.City, b => Base(b, "city-2", "city", 2, "k1", secret1, "city-2", "city", 2));
                attempt("claims another serial", NodeRole.City, b => Base(b, "city-1", "city", 2, "k1", secret1, "city-1", "city", 2));
                attempt("claims the dungeon role over a city prologue", NodeRole.City, b => Base(b, "city-1", "dungeon", 1, "k1", secret1, "city-1", "dungeon", 1));
                attempt("dungeon prologue, city identity", NodeRole.Dungeon, b => Base(b, "city-1", "city", 1, "k1", secret1, "city-1", "city", 1));
                attempt("unknown kid", NodeRole.City, b => Base(b, "city-1", "city", 1, "k9", secret1, "city-1", "city", 1));
                attempt("previous kid with a secret of the current kid", NodeRole.City, b => Base(b, "city-1", "city", 1, "k0", secret1, "city-1", "city", 1));
                attempt("a node that is not in the list", NodeRole.City, b => Base(b, "ghost-9", "city", 1, "k1", secret1, "ghost-9", "city", 1));
                attempt("a revoked node with a proper proof", NodeRole.City, b => Base(b, "gone-1", "city", 1, "k1", derive("gone-1"), "gone-1", "city", 1));
                attempt("a proof of zeros", NodeRole.City, b =>
                {
                    NodeHello h = Base(b, "city-1", "city", 1, "k1", secret1, "city-1", "city", 1);
                    h.Proof = new byte[32];
                    return h;
                });
                // a node that exists but connects from an address its entry does not list: far-1 lists 10.0.0.0/8 only
                attempt("right secret, source address not in the entry", NodeRole.City, b => Base(b, "far-1", "city", 1, "k1", derive("far-1"), "far-1", "city", 1));

                Assert.AreEqual(1, lengths.Distinct().Count(), "the refusals are distinguishable by frame length: " + string.Join(",", lengths));
                Assert.AreEqual(2L * attempts + clientOps, NodeAuth.Operations - opsBefore, "a failure path did more or less HMAC work than another (timing oracle)");
                Assert.AreEqual(0, rig.Admitter.Calls);
                Assert.AreEqual(0, rig.Listener.OpenCount);
            }
        }

        [Test, Timeout(60000)]
        public void Verify_DowngradeAttemptsCostNoKeyWorkAndRevealNothing()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                NodeCredentials c = rig.City1();
                // (a) a hello of another secure channel version: one byte answer, no DH
                byte[] hello = new SecureInitiator(rig.Identity.Current.Public, NodeRoles.Prologue(NodeRole.City)).CreateHello();
                hello[1] = (byte)(SecureChannelProtocol.VersionByte + 1);
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    n.SendFrame(hello);
                    Assert.IsTrue(n.TryReadFrame(2000, out byte[] answer));
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, answer);
                }
                // (b) the hello of an older version (0) likewise
                hello[1] = 0;
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    n.SendFrame(hello);
                    Assert.IsTrue(n.TryReadFrame(2000, out byte[] answer));
                    Assert.AreEqual(1, answer.Length);
                }
                // (c) a hello for a key the hub does not hold: one byte (Reject), no HMAC work
                long ops = NodeAuth.Operations;
                byte[] other = Curve25519.GenerateKeyPair(null).Public;
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    n.SendFrame(new SecureInitiator(other, NodeRoles.Prologue(NodeRole.City)).CreateHello());
                    Assert.IsTrue(n.TryReadFrame(2000, out byte[] answer));
                    CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeReject }, answer);
                }
                Assert.AreEqual(ops, NodeAuth.Operations);

                // (d) NodeHello with an old protocol version and a WRONG proof: generic Auth, never "Version" (that would tell an unauthenticated peer which versions the hub speaks)
                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                {
                    NodeHello h = RawNode.MakeHello(c, n.Session.ChannelBinding, NodeIds.NewIncarnationId(), 0, null, 1);
                    h.Proof = new byte[32];
                    n.SendSealed(HandshakeCodec.Encode(h));
                    Assert.IsTrue(n.TryReadPlain(3000, out byte[] plain));
                    Assert.AreEqual(RejectReason.Auth, HandshakeCodec.DecodeReject(plain).Reason, "an unauthenticated peer learned the version verdict");
                }
                // (e) a wrong build id with a wrong proof: also generic
                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                {
                    NodeHello h = RawNode.MakeHello(c, n.Session.ChannelBinding, NodeIds.NewIncarnationId(), 0, "other-build");
                    h.Proof = new byte[32];
                    n.SendSealed(HandshakeCodec.Encode(h));
                    Assert.IsTrue(n.TryReadPlain(3000, out byte[] plain));
                    Assert.AreEqual(RejectReason.Auth, HandshakeCodec.DecodeReject(plain).Reason);
                }
                // (f) by design only a node that PROVED itself is told about a version problem
                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                {
                    n.SendNodeHello(c, null, 0, null, 1);
                    Assert.IsTrue(n.TryReadPlain(3000, out byte[] plain));
                    Assert.AreEqual(RejectReason.Version, HandshakeCodec.DecodeReject(plain).Reason);
                }
                // (g) a second hello frame (86 bytes, cleartext type) where the NodeHello belongs
                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                {
                    n.SendFrame(new SecureInitiator(rig.Identity.Current.Public, NodeRoles.Prologue(NodeRole.City)).CreateHello());
                    Assert.IsTrue(n.PeerClosed(2000));
                }
                // (h) a cookie-hello (103 bytes: the client-facing gateway format) is not a node hello
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    var cookie = new byte[SecureChannelProtocol.CookieHelloSize];
                    cookie[0] = SecureChannelProtocol.TypeCookieHello;
                    n.SendFrame(cookie);
                    Assert.IsTrue(n.PeerClosed(2000));
                }
                Assert.AreEqual(0, rig.Admitter.Calls);
            }
        }

        // ======================================================================================================== a peer that never reads
        [Test, Timeout(120000)]
        public void Verify_PeerThatNeverReadsCannotGrowHubMemory_AndTheLinkIsClosedAtTheCap()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.MaxMessageBytes = 256 * 1024;
                o.MaxSendQueueBytes = 2L * 1024 * 1024;
                o.ControlReserveBytes = 64 * 1024;
                o.WriteTimeoutMs = 2000;
            }))
            {
                using (RawNode n = HostileKit.Authenticated(rig, rig.City1(), out _))
                {
                    ILink link = HostileKit.HubLinkOf(rig, "city-1");
                    byte[] chunk = ClusterKit.Message(64 * 1024, 1, 0x51);
                    long maxQueued = 0;
                    int sent = 0;
                    var sw = Stopwatch.StartNew();
                    while (link.IsOpen && sw.ElapsedMilliseconds < 30_000)
                    {
                        EnqueueResult r = link.Send(chunk, LinkPriority.Save);
                        maxQueued = Math.Max(maxQueued, link.QueuedBytes);
                        if (r == EnqueueResult.Queued)
                            sent++;
                        else if (r == EnqueueResult.QueueFull || r == EnqueueResult.Closed)
                            break;
                        Thread.Sleep(1);
                    }
                    TestContext.Out.WriteLine("queued before the link was closed: max " + maxQueued + " bytes, " + sent + " messages of 64 KiB, closed after " + sw.ElapsedMilliseconds + " ms");
                    Assert.LessOrEqual(maxQueued, rig.Options.MaxSendQueueBytes + rig.Options.ControlReserveBytes, "the send queue exceeded its byte cap");
                    Assert.IsTrue(ClusterKit.WaitFor(() => !link.IsOpen, 20_000), "a peer that never reads kept its link open");
                    Assert.IsTrue(link.CloseReason == LinkCloseReason.SendQueueFull || link.CloseReason == LinkCloseReason.WriteTimeout, "closed for the wrong reason: " + link.CloseReason);
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.ClosedCount == 1, 5000));
                    Assert.AreEqual(0, link.QueuedBytes, "a closed link must release its queue");
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 0 && rig.Server.LiveThreadCount == 1, 5000), "threads remain after the link ended");
            }
        }

        // ======================================================================================================== chunk violations over a real socket
        [Test, Timeout(120000)]
        public void Verify_EveryChunkViolationClosesTheLinkOverARealSocket()
        {
            const byte F = LinkRecordFormat.First, M = LinkRecordFormat.Middle, L = LinkRecordFormat.Last;
            var cases = new List<KeyValuePair<string, byte[][]>>
            {
                new KeyValuePair<string, byte[][]>("lying total (60000 chunks)", new[] { HostileKit.ChunkOf(F, 1, 0, 60000) }),
                new KeyValuePair<string, byte[][]>("total 1 on a First", new[] { HostileKit.ChunkOf(F, 1, 0, 1) }),
                new KeyValuePair<string, byte[][]>("gap", new[] { HostileKit.ChunkOf(F, 1, 0, 3), HostileKit.ChunkOf(M, 1, 2, 3) }),
                new KeyValuePair<string, byte[][]>("duplicate", new[] { HostileKit.ChunkOf(F, 1, 0, 3), HostileKit.ChunkOf(M, 1, 1, 3), HostileKit.ChunkOf(M, 1, 1, 3) }),
                new KeyValuePair<string, byte[][]>("total changes", new[] { HostileKit.ChunkOf(F, 1, 0, 3), HostileKit.ChunkOf(M, 1, 1, 4) }),
                new KeyValuePair<string, byte[][]>("Last in the middle", new[] { HostileKit.ChunkOf(F, 1, 0, 3), HostileKit.ChunkOf(L, 1, 1, 3) }),
                new KeyValuePair<string, byte[][]>("Middle at the last index", new[] { HostileKit.ChunkOf(F, 1, 0, 3), HostileKit.ChunkOf(M, 1, 1, 3), HostileKit.ChunkOf(M, 1, 2, 3) }),
                new KeyValuePair<string, byte[][]>("short non-final chunk", new[] { HostileKit.ChunkOf(F, 1, 0, 3), HostileKit.ChunkOf(M, 1, 1, 3, 100) }),
                new KeyValuePair<string, byte[][]>("short First", new[] { HostileKit.ChunkOf(F, 1, 0, 3, 100) }),
                new KeyValuePair<string, byte[][]>("unknown message id", new[] { HostileKit.ChunkOf(M, 77, 1, 3) }),
                new KeyValuePair<string, byte[][]>("message id not increasing", new[] { HostileKit.ChunkOf(F, 5, 0, 3), HostileKit.ChunkOf(F, 3, 0, 3) }),
                new KeyValuePair<string, byte[][]>("same id twice", new[] { HostileKit.ChunkOf(F, 5, 0, 3), HostileKit.ChunkOf(F, 5, 0, 3) }),
                new KeyValuePair<string, byte[][]>("five concurrent reassemblies", Enumerable.Range(1, 5).Select(i => HostileKit.ChunkOf(F, (uint)i, 0, 3)).ToArray()),
                new KeyValuePair<string, byte[][]>("empty single", new[] { new byte[] { LinkRecordFormat.Single } }),
                new KeyValuePair<string, byte[][]>("unknown kind 0", new[] { new byte[] { 0, 1, 2, 3 } }),
                new KeyValuePair<string, byte[][]>("unknown kind 5", new[] { new byte[] { 5, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 } }),
                new KeyValuePair<string, byte[][]>("unknown kind 255", new[] { new byte[] { 255, 1, 2, 3 } }),
                new KeyValuePair<string, byte[][]>("too short chunk header", new[] { new byte[] { F, 0, 0, 0, 1, 0, 0 } }),
                new KeyValuePair<string, byte[][]>("message over MaxMessageBytes via the last chunk", Enumerable.Range(0, 8).Select(i => HostileKit.ChunkOf(i == 0 ? F : M, 1, (ushort)i, 9)).Concat(new[] { HostileKit.ChunkOf(L, 1, 8, 9) }).ToArray()),
                new KeyValuePair<string, byte[][]>("buffered bytes over twice the limit", Enumerable.Range(1, 4).SelectMany(id => Enumerable.Range(0, 5).Select(i => HostileKit.ChunkOf(i == 0 ? F : M, (uint)id, (ushort)i, 9))).ToArray()),
            };
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.MaxMessageBytes = LinkLimits.MinMaxMessageBytes))
            {
                int expectedViolations = 0;
                var failures = new List<string>();
                foreach (KeyValuePair<string, byte[][]> kv in cases)
                {
                    using (RawNode n = HostileKit.Authenticated(rig, rig.City1(), out _))
                    {
                        try
                        {
                            foreach (byte[] record in kv.Value)
                                n.SendSealed(record);
                        }
                        catch (SocketException)
                        {
                        }
                        if (!n.PeerClosed(3000))
                            failures.Add(kv.Key + ": the link stayed open");
                        else
                            expectedViolations++;
                    }
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.LinkCount == 0, 3000), kv.Key + ": link not gone");
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Closed(LinkCloseReason.ReassemblyViolation) == expectedViolations, 3000), "violations were counted as " + rig.Closed(LinkCloseReason.ReassemblyViolation) + " of " + expectedViolations);
                Assert.AreEqual(0, rig.Listener.MessageCount, "a violating record must never produce a message");
                Assert.IsEmpty(failures, string.Join("\n", failures));

                // control: honest chunked messages (four at once, interleaved) do arrive
                using (RawNode n = HostileKit.Authenticated(rig, rig.City1(), out _))
                {
                    var sender = new LinkMessageSender(LinkLimits.MinMaxMessageBytes, 1L << 22, 4096);
                    var expected = new List<byte[]>();
                    LinkPriority[] classes = { LinkPriority.Accept, LinkPriority.Save, LinkPriority.Login, LinkPriority.Admin };
                    for (int i = 0; i < 4; i++)
                    {
                        byte[] m = ClusterKit.Message(20_000 + i * 7000, 100 + i, (byte)(0x60 + i));
                        expected.Add(m);
                        Assert.AreEqual(EnqueueResult.Queued, sender.Enqueue(m, classes[i]));
                    }
                    byte[] rec;
                    while ((rec = sender.TryDequeue()) != null)
                        n.SendSealed(rec);
                    Assert.IsTrue(rig.Listener.WaitMessages(4, 5000), "honest interleaved chunked messages did not arrive");
                    foreach (byte[] m in expected)
                        Assert.IsTrue(rig.Listener.Messages.Any(t => t.Item2.SequenceEqual(m)), "a chunked message arrived damaged or not at all");
                }
            }
        }

        // ======================================================================================================== priority: a 4 MiB message must not delay a control message
        [Test, Timeout(120000)]
        public void Verify_FourMiBMessageDoesNotDelayAControlMessage_BothDirections()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                // hub -> node
                using (RawNode n = HostileKit.Authenticated(rig, rig.City1(), out _))
                {
                    ILink link = HostileKit.HubLinkOf(rig, "city-1");
                    byte[] big = ClusterKit.Message(4 * 1024 * 1024, 5, 0x51);
                    byte[] hb = ClusterKit.Message(40, 6, 0x52);
                    Assert.AreEqual(EnqueueResult.Queued, link.Send(big, LinkPriority.Save));
                    Assert.AreEqual(EnqueueResult.Queued, link.Send(hb, LinkPriority.Control));
                    var receiver = new LinkMessageReceiver(LinkLimits.DefaultMaxMessageBytes);
                    var order = new List<byte>();
                    int recordsUntilControl = -1;
                    int records = 0;
                    while (order.Count < 2 && n.TryReadPlain(10_000, out byte[] plain))
                    {
                        records++;
                        ReceiveStatus s = receiver.Accept(plain, out byte[] message, out ChunkViolation v);
                        Assert.AreNotEqual(ReceiveStatus.Violation, s, v.ToString());
                        if (s == ReceiveStatus.Message)
                        {
                            order.Add(message[0]);
                            if (message[0] == 0x52)
                                recordsUntilControl = records;
                        }
                    }
                    CollectionAssert.AreEqual(new byte[] { 0x52, 0x51 }, order, "the control message waited for the 4 MiB message");
                    Assert.LessOrEqual(recordsUntilControl, 3, "the control message needed " + recordsUntilControl + " records: it was delayed by more than the chunk in progress");
                }
                // node -> hub
                var listener = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.Mint("city-2", NodeRole.City, 2), listener);
                Assert.AreEqual(ConnectOutcome.Connected, r.Outcome);
                int before = rig.Listener.MessageCount;
                Assert.AreEqual(EnqueueResult.Queued, r.Link.Send(ClusterKit.Message(4 * 1024 * 1024, 7, 0x61), LinkPriority.Save));
                Assert.AreEqual(EnqueueResult.Queued, r.Link.Send(ClusterKit.Message(40, 8, 0x62), LinkPriority.Control));
                Assert.IsTrue(rig.Listener.WaitMessages(before + 2, 20_000));
                byte[][] got = rig.Listener.Messages.Where(t => t.Item1.NodeId == "city-2").Select(t => t.Item2).ToArray();
                Assert.AreEqual(0x62, got[0][0], "node->hub: the heartbeat arrived after the 4 MiB save");
                Assert.AreEqual(4 * 1024 * 1024, got[1].Length);
                r.Link.Close(LinkCloseReason.Application);
            }
        }

        // ======================================================================================================== CloseAfterFlush
        /// <summary>
        /// FINDING H3. <c>CloseAfterFlush</c> is the way a Shutdown gets out before the socket goes. The writer reports "drained" as soon as the last record was handed to the KERNEL; the link then ends with an abortive
        /// close (<c>Socket.Close(0)</c> = RST), which throws away whatever the kernel still holds unsent. A peer that is slower than the writer loses the tail of what the hub meant to deliver, including the final message.
        /// </summary>
        [Test, Timeout(120000)]
        public void Verify_CloseAfterFlushDeliversEverythingQueuedBeforeTheClose()
        {
            // control: a reader that keeps up receives everything (the harness is sound)
            Assert.AreEqual(2, FlushAndRead(0, 3 * 1024 * 1024), "control: a prompt reader lost data");
            // the finding: a reader that is slower than the writer
            int slow = FlushAndRead(1500, 3 * 1024 * 1024);
            Assert.AreEqual(2, slow, "CloseAfterFlush lost data: a peer that was slower than the writer received " + slow + " of 2 messages (the connection was reset with unsent data in the kernel)");
        }

        private static int FlushAndRead(int readerDelayMs, int bulkBytes)
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.WriteTimeoutMs = 20_000))
            {
                using (RawNode n = HostileKit.Authenticated(rig, rig.City1(), out _))
                {
                    ILink link = HostileKit.HubLinkOf(rig, "city-1");
                    byte[] big = ClusterKit.Message(bulkBytes, 11, 0x51);
                    byte[] tail = ClusterKit.Message(32, 12, 0x52);
                    Assert.AreEqual(EnqueueResult.Queued, link.Send(big, LinkPriority.Save));
                    Assert.AreEqual(EnqueueResult.Queued, link.Send(tail, LinkPriority.Admin)); // strict priority: the tail leaves after the bulk
                    link.CloseAfterFlush(LinkCloseReason.Drain, 15_000);
                    if (readerDelayMs > 0)
                        Thread.Sleep(readerDelayMs);
                    var receiver = new LinkMessageReceiver(LinkLimits.DefaultMaxMessageBytes);
                    var got = new List<byte[]>();
                    while (n.TryReadPlain(3000, out byte[] plain))
                    {
                        ReceiveStatus s = receiver.Accept(plain, out byte[] message, out ChunkViolation v);
                        if (s == ReceiveStatus.Message)
                            got.Add(message);
                    }
                    if (got.Count == 2)
                        CollectionAssert.AreEqual(tail, got[1], "the final message (the Shutdown) did not arrive intact");
                    return got.Count;
                }
            }
        }

        // ======================================================================================================== supersede
        /// <summary>
        /// FINDING H4a. A newcomer for a node id that is refused by the admitter (a stale generation, Fenced) has ALREADY closed the live link: the supersede happens before the admitter is asked. A zombie process of a node
        /// (with a valid secret) can therefore knock the current process's link off the hub, over and over, without ever being admitted.
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_RefusedNewcomerDoesNotEvictTheLiveLink()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                string live = NodeIds.NewIncarnationId();
                rig.Admitter.Decide = node => node.IncarnationId == live ? NodeAdmission.Accept(ClusterKit.DefaultWelcome()) : NodeAdmission.Refuse(RejectReason.Fenced);
                var l0 = new ClusterTestClientListener();
                ConnectResult first = rig.Connect(rig.City1(), l0, null, 0, live);
                Assert.AreEqual(ConnectOutcome.Connected, first.Outcome);
                var l1 = new ClusterTestClientListener();
                ConnectResult zombie = rig.Connect(rig.City1(), l1, null, 0, NodeIds.NewIncarnationId());
                Assert.AreEqual(ConnectOutcome.RejectedFenced, zombie.Outcome, "setup: the stale newcomer must be fenced");
                Thread.Sleep(300);
                Assert.IsTrue(first.Link.IsOpen, "a Fenced newcomer evicted the live link of the same node id (it was closed as " + first.Link.CloseReason + ")");
                Assert.AreEqual(0, l0.ClosedCount, "the live node was told its link ended");
            }
        }

        /// <summary>
        /// FINDING H4b. The admitter (RegisterIncarnation: it can bump a generation and void leases) is called for a link that was ALREADY superseded by a later one while it waited for the old link to finish closing.
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_AdmitterIsNeverAskedAboutALinkThatWasAlreadySuperseded()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.SupersedeWaitMs = 8000))
            {
                var gate = new ManualResetEventSlim(false);
                ulong firstId = 0;
                rig.Listener.OnClosedHook = (l, reason) =>
                {
                    if (l.LinkId == firstId)
                        gate.Wait(10_000); // the old link's listener is slow to let go
                };
                var l0 = new ClusterTestClientListener();
                ConnectResult first = rig.Connect(rig.City1(), l0);
                Assert.AreEqual(ConnectOutcome.Connected, first.Outcome);
                firstId = first.Welcome.NodeSessionId;
                string incA = NodeIds.NewIncarnationId();
                string incB = NodeIds.NewIncarnationId();
                RawNode a = null, b = null;
                try
                {
                    a = HostileKit.Handshaken(rig, NodeRole.City);
                    a.SendNodeHello(rig.City1(), incA); // A authenticates and waits for the old link to finish
                    Assert.IsTrue(ClusterKit.WaitFor(() => !first.Link.IsOpen, 3000), "setup: A did not start superseding the old link");
                    b = HostileKit.Handshaken(rig, NodeRole.City);
                    b.SendNodeHello(rig.City1(), incB); // B arrives while A still waits: B supersedes A
                    Thread.Sleep(500);
                    gate.Set(); // the old link finishes: A wakes up (already superseded by B)
                    Assert.IsTrue(b.TryReadPlain(10_000, out byte[] plain), "B was never answered");
                    Assert.AreEqual(HandshakeOps.Welcome, plain[0], "B should be welcomed");
                    string[] asked = rig.Admitter.Seen.Skip(1).Select(x => x.IncarnationId).ToArray(); // the first entry is the old link's own admission
                    CollectionAssert.AreEqual(new[] { incB }, asked, "the admitter was asked about a link that had already been superseded (it registered incarnation " + (asked.Contains(incA) ? "A" : "?") + " for nothing)");
                }
                finally
                {
                    gate.Set();
                    a?.Dispose();
                    b?.Dispose();
                }
            }
        }

        // ======================================================================================================== idle timeout vs the heartbeat the hub announced
        /// <summary>
        /// FINDING H5. The hub's idle limit is an independent option (default 6 s) while the Welcome announces a heartbeat period chosen by the admitter; nothing relates them. The spec says idle = 3 x T_hb: a hub that announces
        /// T_hb = 4 s (so it tolerates 12 s of silence) but idles the link out after 6 s kills nodes that behave exactly as told.
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_HubIdleLimitFollowsTheHeartbeatItAnnounced()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.IdleTimeoutMs = 6000))
            {
                rig.Admitter.Decide = node =>
                {
                    WelcomeInfo w = ClusterKit.DefaultWelcome();
                    w.THbMs = 4000;
                    return NodeAdmission.Accept(w);
                };
                var listener = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), listener);
                if (r.Outcome != ConnectOutcome.Connected)
                    return; // refusing such an admission is the other acceptable fix
                Thread.Sleep(8000); // two heartbeat periods of silence: well inside 3 x T_hb = 12 s
                Assert.IsTrue(r.Link.IsOpen, "the hub closed the link of a node after 2 x the announced heartbeat period (3 x is the contract): " + r.Link.CloseReason);
            }
        }

        // ======================================================================================================== thread and descriptor hygiene
        [Test, Timeout(600000)]
        public void Verify_FiveThousandConnectCloseCyclesLeaveNoThreadOrDescriptor()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                NodeCredentials c1 = rig.City1();
                NodeCredentials d1 = rig.Mint("dungeon-1", NodeRole.Dungeon, 1);
                const int total = 5000;
                int next = 0;
                var errors = new List<string>();
                Action<int> work = seed =>
                {
                    var rng = new Random(seed);
                    while (true)
                    {
                        int i = Interlocked.Increment(ref next);
                        if (i > total)
                            return;
                        int kind = rng.Next(100);
                        try
                        {
                            if (kind < 45)
                            {
                                using (RawNode.Connect(rig.Port))
                                {
                                }
                            }
                            else if (kind < 60)
                            {
                                using (RawNode n = RawNode.Connect(rig.Port))
                                {
                                    var junk = new byte[SecureChannelProtocol.HelloSize];
                                    rng.NextBytes(junk);
                                    n.SendFrame(junk);
                                }
                            }
                            else if (kind < 70)
                            {
                                using (RawNode n = RawNode.Connect(rig.Port))
                                    n.SendRaw(HostileKit.LengthHeader(0xFFFFFFFFu));
                            }
                            else if (kind < 80)
                            {
                                using (HostileKit.Handshaken(rig, NodeRole.City))
                                {
                                }
                            }
                            else if (kind < 90)
                            {
                                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                                {
                                    if (n.Session != null)
                                    {
                                        NodeHello h = RawNode.MakeHello(c1, n.Session.ChannelBinding, NodeIds.NewIncarnationId());
                                        h.Proof[0] ^= 1;
                                        n.SendSealed(HandshakeCodec.Encode(h));
                                        n.TryReadFrame(500, out _);
                                    }
                                }
                            }
                            else
                            {
                                NodeCredentials c = rng.Next(2) == 0 ? c1 : d1;
                                using (RawNode n = HostileKit.Handshaken(rig, c.Role))
                                {
                                    if (n.Session != null)
                                    {
                                        n.SendNodeHello(c);
                                        if (n.TryReadPlain(2000, out byte[] plain) && plain[0] == HandshakeOps.Welcome)
                                            HostileKit.SendMessage(n, new byte[] { 0x42, 1, 2, 3 });
                                    }
                                }
                            }
                        }
                        catch (SocketException)
                        {
                        }
                        catch (IOException)
                        {
                        }
                        catch (Exception e)
                        {
                            lock (errors)
                                errors.Add("cycle " + i + " seed " + seed + ": " + e.GetType().Name + " " + e.Message);
                        }
                    }
                };
                // warm up (thread pool, JIT) and take the baseline
                for (int i = 0; i < 40; i++)
                {
                    using (HostileKit.Handshaken(rig, NodeRole.City))
                    {
                    }
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 0, 5000));
                GC.Collect();
                GC.WaitForPendingFinalizers();
                int threadsBefore = HostileKit.ProcThreads();
                int fdsBefore = HostileKit.ProcFds();
                var threads = new List<Thread>();
                for (int t = 0; t < 4; t++)
                {
                    int seed = 1000 + t;
                    var th = new Thread(() => work(seed)) { IsBackground = true };
                    threads.Add(th);
                    th.Start();
                }
                var peak = 0;
                while (threads.Any(t => t.IsAlive))
                {
                    peak = Math.Max(peak, rig.Server.LiveThreadCount);
                    Thread.Sleep(50);
                }
                Assert.IsEmpty(errors, string.Join("\n", errors.Take(10)));
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 0, 15_000), "connections remain: " + rig.Server.ConnectionCount);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.LiveThreadCount == 1, 5000), "server threads remain: " + rig.Server.LiveThreadCount);
                Assert.AreEqual(0, rig.Server.UnauthenticatedCount, "unauthenticated slots leaked");
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == rig.Listener.ClosedCount, 5000), "opened " + rig.Listener.OpenCount + " links, closed " + rig.Listener.ClosedCount);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(500);
                int threadsAfter = HostileKit.ProcThreads();
                int fdsAfter = HostileKit.ProcFds();
                TestContext.Out.WriteLine("5000 cycles: server peak threads " + peak + "; OS threads " + threadsBefore + " -> " + threadsAfter + "; fds " + fdsBefore + " -> " + fdsAfter + "; links opened " + rig.Listener.OpenCount + "; rejected " + rig.Diag.TotalRejected);
                Assert.LessOrEqual(threadsAfter, threadsBefore + 8, "OS threads leaked: " + threadsBefore + " -> " + threadsAfter);
                Assert.LessOrEqual(fdsAfter, fdsBefore + 8, "file descriptors leaked: " + fdsBefore + " -> " + fdsAfter);
            }
        }

        // ======================================================================================================== accept errors
        [DllImport("libc", EntryPoint = "getrlimit", SetLastError = true)]
        private static extern int GetRLimit(int resource, out RLimit limit);

        [DllImport("libc", EntryPoint = "setrlimit", SetLastError = true)]
        private static extern int SetRLimit(int resource, ref RLimit limit);

        [StructLayout(LayoutKind.Sequential)]
        private struct RLimit
        {
            public ulong Cur;
            public ulong Max;
        }

        /// <summary>
        /// FINDING H6. When accept() fails persistently (descriptor exhaustion, EMFILE) the connection stays in the kernel queue, so the poll reports "readable" again at once; the loop catches the SocketException and
        /// <c>continue</c>s with no pause: the accept thread spins at 100% of a core (an exception per iteration) for as long as the condition lasts, taking the hub's CPU with it.
        /// </summary>
        [Test, Timeout(120000)]
        [Explicit("lowers RLIMIT_NOFILE of the TEST PROCESS and uses up its descriptors for 3 s: the test host itself is starved (vstest may fail to REPORT the result afterwards: read the printed CPU line). Run it alone: dotnet test --filter \"Name=Verify_AcceptLoopDoesNotSpinWhenAcceptKeepsFailing\"")]
        public void Verify_AcceptLoopDoesNotSpinWhenAcceptKeepsFailing()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                Assert.Ignore("needs RLIMIT_NOFILE on Linux");
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 60_000))
            {
                try
                {
                    new FileStream("/nonexistent/x", FileMode.Open).Dispose();
                }
                catch (Exception)
                {
                }
                // a child process that opens a connection to the hub 1.5 s from now (it keeps it open)
                var psi = new ProcessStartInfo("bash") { UseShellExecute = false };
                psi.ArgumentList.Add("-c");
                psi.ArgumentList.Add("sleep 1.5; exec 3<>/dev/tcp/127.0.0.1/" + rig.Port + "; sleep 20");
                Process child = Process.Start(psi);
                Process self = Process.GetCurrentProcess();
                Thread.Sleep(100);
                self.Refresh();
                TimeSpan idleBefore = self.TotalProcessorTime;
                Thread.Sleep(300); // control: the same process, idle, before any descriptor problem (the child has not connected yet)
                self.Refresh();
                double idleCpu = (self.TotalProcessorTime - idleBefore).TotalSeconds;
                TimeSpan cpuBefore = self.TotalProcessorTime;
                var wall = Stopwatch.StartNew();
                RLimit original;
                Assert.AreEqual(0, GetRLimit(7, out original), "getrlimit failed");
                var hogs = new List<FileStream>();
                bool lowered = false;
                try
                {
                    var lower = new RLimit { Cur = (ulong)(HostileKit.HighestFd() + 40), Max = original.Max };
                    Assert.AreEqual(0, SetRLimit(7, ref lower), "setrlimit failed");
                    lowered = true;
                    while (true)
                    {
                        try
                        {
                            hogs.Add(new FileStream("/dev/null", FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1));
                        }
                        catch (Exception)
                        {
                            break;
                        }
                    }
                    Thread.Sleep(3000); // no descriptor is free: the child's connection waits in the kernel queue and accept() fails with EMFILE
                }
                finally
                {
                    foreach (FileStream h in hogs)
                        h.Dispose();
                    if (lowered)
                        SetRLimit(7, ref original);
                }
                long wallMs = wall.ElapsedMilliseconds;
                self.Refresh();
                double cpuSeconds = (self.TotalProcessorTime - cpuBefore).TotalSeconds;
                try
                {
                    child.Kill();
                }
                catch (Exception)
                {
                }
                TestContext.Out.WriteLine("control (idle, accept healthy): " + idleCpu.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " CPU-s in 0.3 s. CPU used by the whole test process while accept() kept failing: " + cpuSeconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " s of CPU in " + wallMs + " ms of wall time");
                Assert.Less(cpuSeconds, 0.5, "the process burned " + cpuSeconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " CPU-seconds in " + wallMs + " ms while a connection could not be accepted: the accept loop retries without any back-off");
            }
        }

        // ======================================================================================================== logs and metrics never carry secrets or attacker text
        [Test, Timeout(60000)]
        public void Verify_LogsAndMetricsNeverCarrySecretsOrAttackerText()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                NodeCredentials c = rig.City1();
                byte[] clusterK1 = Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray();
                byte[] clusterK0 = Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray();
                byte[] nodeSecret = rig.Secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1);
                var canaryProof = new byte[32];
                for (int i = 0; i < 32; i++)
                    canaryProof[i] = (byte)(0xC0 + (i * 7 % 40));
                string[] secretsHex = { HostileKit.Hex(clusterK1), HostileKit.Hex(clusterK0), HostileKit.Hex(nodeSecret), HostileKit.Hex(canaryProof), Convert.ToBase64String(nodeSecret), Convert.ToBase64String(clusterK1) };
                string[] attackerText = { "canary-NODE-77", "canary+build-77", "canary-kid-77", "canary-incarnation" };

                // hostile NodeHellos with attacker-chosen text in every field that has a free alphabet
                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                {
                    var h = new NodeHello
                    {
                        ProtocolVersion = 1,
                        BuildId = "canary+build-77",
                        NodeId = "canary-NODE-77",
                        Role = "city",
                        Serial = 1,
                        Kid = "canary-kid-77",
                        IncarnationId = NodeIds.NewIncarnationId(),
                        ClaimedGeneration = 9,
                        Proof = canaryProof,
                    };
                    n.SendSealed(HandshakeCodec.Encode(h));
                    n.TryReadFrame(2000, out _);
                }
                // a malformed one (the decoder refuses it)
                using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                {
                    n.SendSealed(Encoding.ASCII.GetBytes("canary-NODE-77 canary-kid-77 " + HostileKit.Hex(canaryProof)));
                    n.PeerClosed(500);
                }
                // an honest node that connects and is superseded and revoked
                var l1 = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(c, l1);
                Assert.AreEqual(ConnectOutcome.Connected, r.Outcome);
                var l2 = new ClusterTestClientListener();
                ConnectResult r2 = rig.Connect(c, l2);
                Assert.AreEqual(ConnectOutcome.Connected, r2.Outcome);
                Assert.IsTrue(rig.AllowList.TryLoadText(ClusterKit.DefaultAllow.Replace("node city-1 role=city serial=1", "node city-1 role=city serial=5"), out _));
                Assert.IsTrue(l2.WaitClosed(3000));
                string everything = rig.Log.All() + "\n" + string.Join("\n", rig.Metrics.Names()) + "\n" + rig.Secrets + "\n" + c + "\n" + rig.Identity.PublicKeyText;
                TestContext.Out.WriteLine(rig.Log.Lines.Count + " log lines, " + rig.Metrics.Names().Count + " metric names inspected");
                Assert.Greater(rig.Log.Lines.Count, 2, "setup: the attacks produced no log at all");
                foreach (string s in secretsHex.Concat(attackerText))
                    StringAssert.DoesNotContain(s, everything, "a secret or attacker-chosen text reached a log line, a metric name or a ToString");
                // the exact error text of a malformed secrets file never echoes the secret
                string line = "k1 " + HostileKit.Hex(clusterK1).Substring(0, 62) + "zz";
                Assert.IsFalse(ClusterSecrets.TryParse(line, out _, out string problem));
                StringAssert.DoesNotContain(HostileKit.Hex(clusterK1).Substring(0, 30), problem);
            }
        }

        // ======================================================================================================== revocation, serials, rotation
        [Test, Timeout(60000)]
        public void Verify_RevocationAndSerialChangeCloseALiveLinkWithinAPollAndStayRefused()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PollIntervalMs = 50))
            {
                var l1 = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), l1);
                Assert.AreEqual(ConnectOutcome.Connected, r.Outcome);
                Thread.Sleep(200); // idle: no heartbeat at all
                var sw = Stopwatch.StartNew();
                Assert.IsTrue(rig.AllowList.TryLoadText(ClusterKit.DefaultAllow.Replace("node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1", "node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1 revoked"), out _));
                Assert.IsTrue(l1.WaitClosed(2000), "a revoked node kept its link");
                Assert.LessOrEqual(sw.ElapsedMilliseconds, 500, "revocation took " + sw.ElapsedMilliseconds + " ms to cut an IDLE link");
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Closed(LinkCloseReason.Revoked) == 1, 2000));
                // it cannot come back
                ConnectResult again = rig.Connect(rig.City1(), new ClusterTestClientListener());
                Assert.AreNotEqual(ConnectOutcome.Connected, again.Outcome, "a revoked node reconnected");
                // un-revoke with a bumped serial: the OLD secret stays dead, the new one works
                Assert.IsTrue(rig.AllowList.TryLoadText(ClusterKit.DefaultAllow.Replace("node city-1 role=city serial=1 ", "node city-1 role=city serial=2 "), out _));
                Assert.AreNotEqual(ConnectOutcome.Connected, rig.Connect(rig.City1(), new ClusterTestClientListener()).Outcome, "a secret minted for serial 1 works after the serial was bumped");
                ConnectResult fresh = rig.Connect(rig.Mint("city-1", NodeRole.City, 2), new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.Connected, fresh.Outcome, "a node secret of the new serial was refused");
                fresh.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test, Timeout(60000)]
        public void Verify_KidRotationAcceptsPreviousUntilDroppedAndRefusesUnknown()
        {
            byte[] k1 = Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray();
            byte[] k0 = Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray();
            ServerIdentity identity = ServerIdentity.Generate();
            using (ClusterHubRig rig = ClusterHubRig.Start(null, null, identity))
            {
                NodeCredentials viaPrevious = NodeCredentials.Create("city-1", NodeRole.City, 1, "k0", ClusterSecrets.Create("k0", k0).DeriveNodeSecret("k0", "city-1", NodeRole.City, 1));
                ConnectResult r = rig.Connect(viaPrevious, new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.Connected, r.Outcome, "a node secret of the previous kid must work during the rotation");
                Assert.IsFalse(rig.Admitter.Seen.Last().KidIsCurrent, "the admitter must be told the kid is not the current one");
                r.Link.Close(LinkCloseReason.Application);
                NodeCredentials unknown = NodeCredentials.Create("city-1", NodeRole.City, 1, "k7", ClusterSecrets.Create("k7", k1).DeriveNodeSecret("k7", "city-1", NodeRole.City, 1));
                Assert.AreEqual(ConnectOutcome.RejectedAuth, rig.Connect(unknown, new ClusterTestClientListener()).Outcome);
            }
            // the previous secret dropped: the same credentials are dead
            var onlyCurrent = ClusterSecrets.Create("k1", k1);
            var allow = new NodeAllowListHolder();
            Assert.IsTrue(allow.TryLoadText(ClusterKit.DefaultAllow, out _));
            var listener = new ClusterTestListener();
            var admitter = new ClusterTestAdmitter();
            var opts = ClusterHubRig.FastOptions();
            using (var server = new SecureTcpServer(opts, identity, allow, onlyCurrent, listener, admitter))
            {
                server.Start();
                NodeCredentials viaPrevious = NodeCredentials.Create("city-1", NodeRole.City, 1, "k0", ClusterSecrets.Create("k0", k0).DeriveNodeSecret("k0", "city-1", NodeRole.City, 1));
                var client = new SecureTcpClient(opts.Clone(), viaPrevious, ClusterKit.Pins(identity));
                ConnectResult r = client.Connect("127.0.0.1", server.LocalEndPoint.Port, NodeIds.NewIncarnationId(), 0, new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.RejectedAuth, r.Outcome, "a secret of a dropped kid still authenticates");
            }
        }

        // ======================================================================================================== hot reload while links authenticate
        [Test, Timeout(120000)]
        public void Verify_HotReloadOfTheAllowListWhileLinksAuthenticateNeverCrashesOrTears()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                string listA = ClusterKit.DefaultAllow;
                string listB = ClusterKit.DefaultAllow.Replace("node city-1 role=city serial=1 ", "node city-1 role=city serial=9 ").Replace("node city-2 role=city serial=2", "node city-2 role=city serial=2 revoked");
                int stop = 0;
                var errors = new List<string>();
                long reloads = 0;
                var reloader = new Thread(() =>
                {
                    bool flip = false;
                    while (Volatile.Read(ref stop) == 0)
                    {
                        flip = !flip;
                        if (!rig.AllowList.TryLoadText(flip ? listA : listB, out IReadOnlyList<NodeAllowListError> e))
                            lock (errors)
                                errors.Add("a valid list failed to load: " + string.Join("; ", e));
                        Interlocked.Increment(ref reloads);
                        Thread.Sleep(1);
                    }
                }) { IsBackground = true };
                reloader.Start();
                var outcomes = new System.Collections.Concurrent.ConcurrentBag<ConnectOutcome>();
                var workers = new List<Thread>();
                for (int w = 0; w < 3; w++)
                {
                    int id = w;
                    var th = new Thread(() =>
                    {
                        for (int i = 0; i < 25; i++)
                        {
                            try
                            {
                                NodeCredentials c = id == 0 ? rig.Mint("city-1", NodeRole.City, 1) : id == 1 ? rig.Mint("city-2", NodeRole.City, 2) : rig.Mint("dungeon-1", NodeRole.Dungeon, 1);
                                ConnectResult r = rig.Connect(c, new ClusterTestClientListener());
                                outcomes.Add(r.Outcome);
                                if (r.Connected)
                                {
                                    Thread.Sleep(5);
                                    r.Link.Close(LinkCloseReason.Application);
                                }
                            }
                            catch (Exception e)
                            {
                                lock (errors)
                                    errors.Add(e.GetType().Name + ": " + e.Message);
                            }
                        }
                    }) { IsBackground = true };
                    workers.Add(th);
                    th.Start();
                }
                foreach (Thread t in workers)
                    Assert.IsTrue(t.Join(90_000), "a connect hung while the allow-list was being reloaded");
                Volatile.Write(ref stop, 1);
                Assert.IsTrue(reloader.Join(5000));
                Assert.IsEmpty(errors, string.Join("\n", errors.Take(5)));
                Assert.Greater(Interlocked.Read(ref reloads), 20);
                foreach (ConnectOutcome o in outcomes)
                    CollectionAssert.Contains(new[] { ConnectOutcome.Connected, ConnectOutcome.RejectedAuth, ConnectOutcome.NetworkError, ConnectOutcome.HandshakeTimeout, ConnectOutcome.RejectedBusy }, o, "an impossible outcome during a reload: " + o);
                // settle on A: everything works again
                Assert.IsTrue(rig.AllowList.TryLoadText(listA, out _));
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 0, 5000));
                ConnectResult final = rig.Connect(rig.City1(), new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.Connected, final.Outcome);
                final.Link.Close(LinkCloseReason.Application);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.LiveThreadCount == 1, 5000));
            }
        }

        // ======================================================================================================== seeded garbage at every stage
        [Test, Timeout(300000)]
        public void Verify_SeededGarbageAtEveryStageNeverBreaksTheHub()
        {
            const int baseSeed = 20260502;
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 1000))
            {
                NodeCredentials c = rig.City1();
                int threadsBefore = rig.Server.LiveThreadCount;
                for (int i = 0; i < 400; i++)
                {
                    int seed = baseSeed + i;
                    var rng = new Random(seed);
                    try
                    {
                        int stage = rng.Next(4);
                        if (stage == 0)
                        {
                            // random bytes straight away, in random slices
                            using (RawNode n = RawNode.Connect(rig.Port))
                            {
                                var junk = new byte[rng.Next(0, 400)];
                                rng.NextBytes(junk);
                                int at = 0;
                                while (at < junk.Length)
                                {
                                    int len = Math.Min(junk.Length - at, 1 + rng.Next(40));
                                    n.Socket.Send(junk, at, len, SocketFlags.None);
                                    at += len;
                                }
                            }
                        }
                        else if (stage == 1)
                        {
                            // a valid hello with a random byte flipped (sometimes), then random bytes
                            byte[] hello = new SecureInitiator(rig.Identity.Current.Public, NodeRoles.Prologue(NodeRole.City)).CreateHello();
                            if (rng.Next(2) == 0)
                                hello[rng.Next(hello.Length)] ^= (byte)(1 << rng.Next(8));
                            using (RawNode n = RawNode.Connect(rig.Port))
                            {
                                n.SendFrame(hello);
                                var junk = new byte[rng.Next(0, 300)];
                                rng.NextBytes(junk);
                                n.SendRaw(junk);
                                n.TryReadFrame(200, out _);
                            }
                        }
                        else if (stage == 2)
                        {
                            // valid handshake, then a NodeHello with random bytes flipped or a random plaintext
                            using (RawNode n = HostileKit.Handshaken(rig, NodeRole.City))
                            {
                                if (n.Session != null)
                                {
                                    byte[] plain = HandshakeCodec.Encode(RawNode.MakeHello(c, n.Session.ChannelBinding, NodeIds.NewIncarnationId()));
                                    int mode = rng.Next(3);
                                    if (mode == 0)
                                        plain[rng.Next(plain.Length)] ^= (byte)(1 << rng.Next(8));
                                    else if (mode == 1)
                                        plain = plain.Take(rng.Next(0, plain.Length)).ToArray();
                                    else
                                    {
                                        plain = new byte[rng.Next(1, 600)];
                                        rng.NextBytes(plain);
                                    }
                                    if (plain.Length > 0)
                                        n.SendSealed(plain);
                                    n.TryReadFrame(200, out _);
                                }
                            }
                        }
                        else
                        {
                            // authenticated, then hostile records (valid crypto, random message layer)
                            using (RawNode n = HostileKit.Authenticated(rig, c, out _))
                            {
                                int records = rng.Next(1, 25);
                                for (int r = 0; r < records; r++)
                                {
                                    var rec = new byte[rng.Next(1, 8192)];
                                    rng.NextBytes(rec);
                                    rec[0] = (byte)(rng.Next(3) == 0 ? rng.Next(256) : rng.Next(1, 5));
                                    n.SendSealed(rec);
                                }
                                n.PeerClosed(50);
                            }
                            Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.LinkCount == 0, 3000), "the link of seed " + seed + " did not go away");
                        }
                    }
                    catch (SocketException)
                    {
                    }
                    catch (System.IO.IOException)
                    {
                    }
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 0, 10_000), "connections remain [base seed " + baseSeed + "]");
                // A link leaves the table (ConnectionCount) a moment BEFORE its thread has returned (LiveThreadCount): a thread that is on its way out is not a leak, a thread that never ends is.
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.LiveThreadCount == threadsBefore, 5000), "threads leaked [base seed " + baseSeed + "]: " + rig.Server.LiveThreadCount + " alive, " + threadsBefore + " before");
                ConnectResult honest = rig.Connect(c, new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.Connected, honest.Outcome, "the hub does not welcome an honest node after the garbage [base seed " + baseSeed + "]");
                honest.Link.Close(LinkCloseReason.Application);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Listener.OpenCount == rig.Listener.ClosedCount, 5000), "opened " + rig.Listener.OpenCount + " links, closed " + rig.Listener.ClosedCount + " [base seed " + baseSeed + "]");
            }
        }

        // ======================================================================================================== an authenticated but hostile node
        [Test, Timeout(120000)]
        public void Verify_AuthenticatedFloodOfTinyRecordsIsCutByTheRateLimit()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.MaxRecordsPerSecond = 20_000))
            {
                using (RawNode n = HostileKit.Authenticated(rig, rig.City1(), out _))
                {
                    byte[] record = LinkRecordFormat.SingleRecord(new byte[] { 0x42 });
                    int sent = 0;
                    var sw = Stopwatch.StartNew();
                    try
                    {
                        for (; sent < 300_000; sent++)
                            n.SendSealed(record);
                    }
                    catch (SocketException)
                    {
                    }
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Closed(LinkCloseReason.RateLimit) == 1, 10_000), "a node that floods 300,000 records was never cut (delivered " + rig.Listener.MessageCount + ")");
                    TestContext.Out.WriteLine("the hub delivered " + rig.Listener.MessageCount + " of " + sent + " flooded records before it cut the link (" + sw.ElapsedMilliseconds + " ms of sending)");
                    Assert.Less(rig.Listener.MessageCount, 300_000);
                    Assert.LessOrEqual(rig.Listener.MessageCount, 40_000 + 20_000 * (sw.ElapsedMilliseconds / 1000.0 + 1), "more records were delivered than the bucket (2 x the rate) plus the refill allows");
                }
            }
        }

        // ======================================================================================================== source scan: clocks and wake-by-close
        [Test]
        public void Verify_TransportSourcesUseOnlyTheMonotonicClockAndNoCloseToWake()
        {
            string root = HostileKit.RepoRoot();
            if (root == null)
                Assert.Ignore("sources not found from here");
            var offenders = new List<string>();
            foreach (string file in Directory.GetFiles(Path.Combine(root, "Networking", "Core", "Cluster", "Transport"), "*.cs"))
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string l = lines[i];
                    string t = l.TrimStart();
                    if (t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith("///", StringComparison.Ordinal) || t.StartsWith("*", StringComparison.Ordinal))
                        continue;
                    foreach (string bad in new[] { "DateTime.", "Environment.TickCount", "Thread.Abort", ".Interrupt(", "Thread.Interrupt", "Timer(", "ThreadPool.", "Task.Run", "Channels" })
                        if (l.Contains(bad))
                            offenders.Add(Path.GetFileName(file) + ":" + (i + 1) + " " + t);
                }
            }
            Assert.IsEmpty(offenders, string.Join("\n", offenders));
        }

        [Test, Timeout(60000)]
        public void Verify_SocketsHaveNoDelayAndTheHubStopsCleanlyWithAStuckListener()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.StopTimeoutMs = 1500))
            {
                var stuck = new ManualResetEventSlim(false);
                rig.Listener.OnMessageHook = (l, m) => stuck.Wait(30_000);
                using (RawNode n = HostileKit.Authenticated(rig, rig.City1(), out _))
                {
                    HostileKit.SendMessage(n, new byte[] { 0x42, 1 });
                    Assert.IsTrue(rig.Listener.WaitMessages(1, 3000));
                    ILink link = HostileKit.HubLinkOf(rig, "city-1");
                    var field = typeof(ServerLink).GetField("socket", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    var socket = (Socket)field.GetValue(link);
                    Assert.IsTrue(socket.NoDelay, "the hub's link socket has Nagle enabled");
                    var sw = Stopwatch.StartNew();
                    rig.Server.Dispose(); // the reader is stuck inside OnMessage
                    Assert.Less(sw.ElapsedMilliseconds, 1500 + 2500, "Dispose was not bounded by StopTimeout with a stuck listener: " + sw.ElapsedMilliseconds + " ms");
                    stuck.Set();
                }
            }
        }
    }
}
#endif
