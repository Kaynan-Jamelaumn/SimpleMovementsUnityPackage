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
    /// SECOND-ROUND ADVERSARIAL VERIFICATION of the secure TCP transport (lifecycle, contracts between the transport and the layer above, configuration traps). The first round (ClusterVerifyHostileTransportTests,
    /// ClusterVerifyHostileAllowListTests, ClusterVerifyWireFindingsTests) covers the byte-level attacks; this file covers what happens when everything happens AT ONCE and what the transport promises to its callers.
    /// A test that PASSES says an attack was tried and the transport held; a test that FAILS is a finding (its comment says what is wrong and where to fix it). Names start with Verify_.
    /// </summary>
    [TestFixture]
    public class ClusterVerifyLifecycleTests
    {
        private static RawNode Handshaken(ClusterHubRig rig, NodeRole role) => RawNode.Handshake(rig.Port, rig.Identity.Current.Public, role);

        private static ILink HubLinkOf(ClusterHubRig rig, string nodeId)
        {
            ILink link = null;
            Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.TryGetLink(nodeId, out link), 5000), "the hub never opened a link for " + nodeId);
            return link;
        }

        private static int Seed()
        {
            string s = Environment.GetEnvironmentVariable("SM_VERIFY_SEED");
            return int.TryParse(s, out int v) ? v : 271127;
        }

        // ================================================================================================ the link contract under a storm
        /// <summary>
        /// Everything at once for 8 seconds: honest nodes reconnecting over each other (the same node id from several threads: constant supersede), nodes with wrong secrets, raw garbage at every stage, the allow-list swapped
        /// every few tens of milliseconds (revoked, serial bumped, restored, garbage text), the hub closing links by hand. The contract the layer above relies on (ILinkListener): per link OnLinkOpen once, then messages, then
        /// OnLinkClosed once, all on ONE thread; at most ONE open link per node id at any moment (OnLinkClosed of the old before OnLinkOpen of the new); and when the storm is over nothing is left (no socket, no unauthenticated
        /// slot, no thread but the accept thread). The seed is printed; override with SM_VERIFY_SEED.
        /// </summary>
        [Test, Timeout(180000)]
        public void Verify_ReconnectStormWithAllowListChurnKeepsTheLinkContract()
        {
            int seed = Seed();
            TestContext.Out.WriteLine("seed " + seed);
            string allow = ClusterKit.DefaultAllow;
            const string city1 = "node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1";
            Assert.IsTrue(allow.Contains(city1), "setup: the default allow-list changed");
            string revoked = allow.Replace(city1, city1 + " revoked");
            string bumped = allow.Replace(city1, city1.Replace("serial=1", "serial=2"));

            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.IdleTimeoutMs = 1500;
                o.SupersedeWaitMs = 3000;
                o.PreAuthTimeoutMs = 1500;
            }))
            {
                var gate = new object();
                var active = new Dictionary<string, int>();
                var phase = new Dictionary<ulong, int>();
                var threadOf = new Dictionary<ulong, int>();
                var problems = new List<string>();
                int opened = 0;
                int closed = 0;
                var faultAt = new Dictionary<ulong, long>(); // links whose listener threw: they must be closed (reason ListenerFault) at once
                var faultRnd = new Random(seed + 100);

                void Problem(string text)
                {
                    lock (gate)
                    {
                        if (problems.Count < 25)
                            problems.Add(text);
                    }
                }

                void OnThread(ILink link, string what)
                {
                    int t = Thread.CurrentThread.ManagedThreadId;
                    if (threadOf.TryGetValue(link.LinkId, out int first))
                    {
                        if (first != t)
                            Problem(what + " of link " + link.LinkId + " ran on thread " + t + " but the link's first callback ran on " + first);
                    }
                    else
                        threadOf[link.LinkId] = t;
                }

                rig.Listener.OnOpenHook = link =>
                {
                    lock (gate)
                    {
                        opened++;
                        OnThread(link, "OnLinkOpen");
                        if (phase.ContainsKey(link.LinkId))
                            Problem("OnLinkOpen twice for link " + link.LinkId);
                        phase[link.LinkId] = 1;
                        active.TryGetValue(link.NodeId, out int n);
                        if (n >= 1)
                            Problem("OnLinkOpen of a second link for node " + link.NodeId + " while the first one was not closed yet");
                        active[link.NodeId] = n + 1;
                        if (faultRnd.Next(20) == 0)
                        {
                            faultAt[link.LinkId] = MonotonicClock.NowMs();
                            throw new InvalidOperationException("injected fault in OnLinkOpen");
                        }
                    }
                    link.Send(ClusterKit.Message(200, 1, 0x11), LinkPriority.Login);
                };
                rig.Listener.OnMessageHook = (link, message) =>
                {
                    lock (gate)
                    {
                        OnThread(link, "OnMessage");
                        if (!phase.TryGetValue(link.LinkId, out int p) || p != 1)
                            Problem("OnMessage for link " + link.LinkId + " outside open..closed (phase " + (phase.TryGetValue(link.LinkId, out int q) ? q : 0) + ")");
                        if (!faultAt.ContainsKey(link.LinkId) && faultRnd.Next(40) == 0)
                        {
                            faultAt[link.LinkId] = MonotonicClock.NowMs();
                            throw new InvalidOperationException("injected fault in OnMessage");
                        }
                    }
                };
                rig.Listener.OnClosedHook = (link, reason) =>
                {
                    lock (gate)
                    {
                        closed++;
                        OnThread(link, "OnLinkClosed");
                        if (!phase.TryGetValue(link.LinkId, out int p) || p != 1)
                            Problem("OnLinkClosed for link " + link.LinkId + " that is not open (phase " + (phase.TryGetValue(link.LinkId, out int q) ? q : 0) + ")");
                        phase[link.LinkId] = 2;
                        active.TryGetValue(link.NodeId, out int n);
                        active[link.NodeId] = n - 1;
                        if (faultAt.TryGetValue(link.LinkId, out long at) && reason != LinkCloseReason.ListenerFault && MonotonicClock.NowMs() - at > 150)
                            Problem("link " + link.LinkId + ": the listener threw but the link stayed open for " + (MonotonicClock.NowMs() - at) + " ms and ended as " + reason + " (it must be closed with ListenerFault at once)");
                    }
                };

                long stopAt = MonotonicClock.NowMs() + 8000;
                bool Running() => MonotonicClock.NowMs() < stopAt;
                var workers = new List<Thread>();

                void Honest(string nodeId, NodeRole role, uint serial, int workerSeed)
                {
                    var rnd = new Random(workerSeed);
                    while (Running())
                    {
                        ConnectResult r;
                        try
                        {
                            r = rig.Connect(rig.Mint(nodeId, role, serial), new ClusterTestClientListener());
                        }
                        catch (Exception e)
                        {
                            Problem("Connect threw " + e.GetType().Name + ": " + e.Message);
                            continue;
                        }
                        if (!r.Connected)
                        {
                            Thread.Sleep(rnd.Next(0, 15));
                            continue;
                        }
                        int messages = rnd.Next(0, 6);
                        for (int i = 0; i < messages; i++)
                            r.Link.Send(ClusterKit.Message(rnd.Next(1, 30_000), rnd.Next(), 0x42), (LinkPriority)rnd.Next(1, 5));
                        Thread.Sleep(rnd.Next(0, 200));
                        if (rnd.Next(3) == 0)
                            r.Link.CloseAfterFlush(LinkCloseReason.Application, 100);
                        else
                            r.Link.Close(LinkCloseReason.Application);
                        if (!r.Link.WaitClosed(5000))
                            Problem("a node link did not finish within 5 s of being closed (" + nodeId + ")");
                    }
                }

                void Raw(int workerSeed)
                {
                    var rnd = new Random(workerSeed);
                    while (Running())
                    {
                        try
                        {
                            using (RawNode n = RawNode.Connect(rig.Port))
                            {
                                switch (rnd.Next(4))
                                {
                                    case 0:
                                        n.SendRaw(ClusterKit.Bytes(rnd.Next(1, 400), rnd.Next()));
                                        break;
                                    case 1:
                                        {
                                            var init = new SecureInitiator(rig.Identity.Current.Public, NodeRoles.Prologue(NodeRole.City), SystemRandom.Instance);
                                            n.SendFrame(init.CreateHello());
                                            if (n.TryReadFrame(500, out byte[] reply) && init.TryFinish(reply, out SecureSession s))
                                            {
                                                n.Session = s;
                                                n.SendRaw(ClusterKit.Bytes(rnd.Next(1, 300), rnd.Next()));
                                            }
                                            break;
                                        }
                                    case 2:
                                        {
                                            RawNode h = RawNode.Handshake(rig.Port, rig.Identity.Current.Public, NodeRole.City);
                                            using (h)
                                            {
                                                if (h.Session != null)
                                                    h.SendNodeHello(rig.Mint("city-2", NodeRole.City, 2));
                                                Thread.Sleep(rnd.Next(0, 30));
                                            }
                                            break;
                                        }
                                    default:
                                        Thread.Sleep(rnd.Next(0, 40));
                                        break;
                                }
                            }
                        }
                        catch (SocketException)
                        {
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                        catch (System.IO.IOException)
                        {
                        }
                    }
                }

                void Controller(int workerSeed)
                {
                    var rnd = new Random(workerSeed);
                    while (Running())
                    {
                        switch (rnd.Next(7))
                        {
                            case 0:
                                Assert.IsTrue(rig.AllowList.TryLoadText(revoked, out _));
                                break;
                            case 1:
                                Assert.IsTrue(rig.AllowList.TryLoadText(bumped, out _));
                                break;
                            case 2:
                            case 3:
                                Assert.IsTrue(rig.AllowList.TryLoadText(allow, out _));
                                break;
                            case 4:
                                if (rig.AllowList.TryLoadText("node city-1 role=city serial=x cidr=nope\n" + new string((char)1, 1) + "garbage", out _))
                                    Problem("a garbage allow-list was accepted");
                                break;
                            case 5:
                                rig.Server.CloseNode("city-1", LinkCloseReason.Fenced);
                                break;
                            default:
                                rig.Server.CloseNode("dungeon-1", LinkCloseReason.Drain);
                                break;
                        }
                        Thread.Sleep(rnd.Next(5, 60));
                    }
                }

                var specs = new List<Action>
                {
                    () => Honest("city-1", NodeRole.City, 1, seed + 1),
                    () => Honest("city-1", NodeRole.City, 1, seed + 2),
                    () => Honest("city-1", NodeRole.City, 1, seed + 3),
                    () => Honest("city-2", NodeRole.City, 2, seed + 4),
                    () => Honest("dungeon-1", NodeRole.Dungeon, 1, seed + 5),
                    () => Honest("dungeon-1", NodeRole.Dungeon, 1, seed + 6),
                    () => Honest("zone-1", NodeRole.Zone, 1, seed + 7),
                    () => Honest("city-2", NodeRole.City, 99, seed + 8), // wrong serial: must always be refused
                    () => Raw(seed + 9),
                    () => Raw(seed + 10),
                    () => Controller(seed + 11),
                };
                foreach (Action a in specs)
                {
                    Action body = a;
                    var t = new Thread(() =>
                    {
                        try
                        {
                            body();
                        }
                        catch (Exception e)
                        {
                            Problem("a worker died: " + e.GetType().Name + ": " + e.Message);
                        }
                    }) { IsBackground = true };
                    workers.Add(t);
                    t.Start();
                }
                foreach (Thread t in workers)
                    if (!t.Join(40_000))
                        Problem("a worker thread did not finish");

                Assert.IsTrue(rig.AllowList.TryLoadText(allow, out _));
                bool quiet = ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 0 && rig.Server.UnauthenticatedCount == 0 && rig.Server.LinkCount == 0, 20_000);
                TestContext.Out.WriteLine("links opened " + opened + ", closed " + closed + ", connections " + rig.Server.ConnectionCount + ", unauthenticated " + rig.Server.UnauthenticatedCount + ", live threads " + rig.Server.LiveThreadCount + ", peak threads " + rig.Server.PeakThreadCount);
                lock (gate)
                {
                    Assert.IsEmpty(problems, string.Join("\n", problems));
                    Assert.AreEqual(opened, closed, "every OnLinkOpen must be followed by exactly one OnLinkClosed");
                    foreach (KeyValuePair<string, int> kv in active)
                        Assert.AreEqual(0, kv.Value, "node " + kv.Key + " still counts open links");
                }
                Assert.IsTrue(quiet, "the hub did not settle: connections " + rig.Server.ConnectionCount + ", unauthenticated " + rig.Server.UnauthenticatedCount + ", links " + rig.Server.LinkCount);
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.LiveThreadCount == 1, 5000), "threads left after the storm: " + rig.Server.LiveThreadCount + " (only the accept thread may remain)");
                Assert.Greater(opened, 20, "the storm barely opened any link (setup)");
            }
        }

        // ================================================================================================ Admit has side effects, and three paths end without any callback
        /// <summary>
        /// DEFECT (contract). INodeAdmitter.Admit is where the hub registers the incarnation (RegisterIncarnation: it can bump a generation, void leases, mark the node live). The transport promises OnLinkClosed only for a link for which
        /// OnLinkOpen was called, and OnLinkOpen only after the Welcome was sent. Three paths return from Admit WITH an acceptance and then end the link without ANY callback, so whatever Admit recorded is never undone:
        /// (1) the peer vanished while Admit ran and the Welcome write fails (SecureTcpServer.Handshake: the WritePre of the Welcome, counted as "timeout"); (2) the link was superseded or the hub began to stop while Admit ran
        /// (<c>if (abort || core.IsClosing)</c> after Admit); (3) the admitter's own Welcome fails TryValidate ("Internal"). A hub that keeps a "live node" set from Admit and clears it in OnLinkClosed keeps a ghost forever.
        /// Fix: tell the admitter (INodeAdmitter.Abandoned(AuthenticatedNode) or a callback pair), on every path after an accepted Admit that does not reach OnLinkOpen.
        /// </summary>
        [TestCase("peer resets while the hub admits")]
        [TestCase("superseded while the hub admits")]
        [TestCase("the admitter's welcome is invalid")]
        [Timeout(60000)]
        public void Verify_AnAcceptedAdmissionThatNeverOpensTheLinkIsAbandonedToTheAdmitter(string scenario)
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                var gate = new object();
                var admitted = new HashSet<ulong>(); // link ids the admitter accepted and was never told about again
                int calls = 0;
                rig.Admitter.Decide = node =>
                {
                    int n = Interlocked.Increment(ref calls);
                    if (scenario.StartsWith("peer", StringComparison.Ordinal) || (scenario.StartsWith("superseded", StringComparison.Ordinal) && n == 1))
                        Thread.Sleep(600);
                    WelcomeInfo w = ClusterKit.DefaultWelcome();
                    if (scenario.StartsWith("the admitter", StringComparison.Ordinal))
                        w.TLeaseMs = 0;
                    lock (gate)
                        admitted.Add(node.LinkId);
                    return NodeAdmission.Accept(w);
                };
                rig.Listener.OnClosedHook = (link, reason) =>
                {
                    lock (gate)
                        admitted.Remove(link.LinkId);
                };

                NodeCredentials creds = rig.City1();
                if (scenario.StartsWith("peer", StringComparison.Ordinal))
                {
                    RawNode raw = Handshaken(rig, NodeRole.City);
                    Assert.IsNotNull(raw.Session);
                    raw.SendNodeHello(creds);
                    Assert.IsTrue(ClusterKit.WaitFor(() => Volatile.Read(ref calls) == 1, 3000), "the hub never asked the admitter");
                    raw.Socket.LingerState = new LingerOption(true, 0); // a reset while the hub is still inside Admit
                    raw.Socket.Close();
                }
                else if (scenario.StartsWith("superseded", StringComparison.Ordinal))
                {
                    RawNode first = Handshaken(rig, NodeRole.City);
                    first.SendNodeHello(creds);
                    Assert.IsTrue(ClusterKit.WaitFor(() => Volatile.Read(ref calls) == 1, 3000), "the hub never asked the admitter");
                    var listener = new ClusterTestClientListener();
                    ConnectResult second = rig.Connect(creds, listener); // supersedes the first link while its Admit is running
                    Assert.AreEqual(ConnectOutcome.Connected, second.Outcome);
                    first.Dispose();
                    second.Link.Close(LinkCloseReason.Application);
                    second.Link.WaitClosed(3000);
                }
                else
                {
                    using (RawNode raw = Handshaken(rig, NodeRole.City))
                    {
                        raw.SendNodeHello(creds);
                        raw.TryReadPlain(3000, out _);
                    }
                }
                Assert.IsTrue(ClusterKit.WaitFor(() => rig.Server.ConnectionCount == 0, 10_000), "the hub never finished with the connection(s)");
                lock (gate)
                    Assert.IsEmpty(admitted, "[" + scenario + "] the admitter accepted link(s) " + string.Join(",", admitted) + " and was never told that they ended: neither OnLinkOpen nor OnLinkClosed ran (links opened " + rig.Listener.OpenCount + ", closed " + rig.Listener.ClosedCount + ")");
            }
        }

        // ================================================================================================ the pre-authentication time is spent twice
        /// <summary>
        /// DEFECT (low). CLUSTER_SPEC C1: "3 s receive timeout until the node proof verified". SecureTcpServer.ReadPre starts a NEW PreAuthTimeoutMs window for each of the two pre-authentication frames (the hello, then the
        /// NodeHello), so a peer that answers each one just before its window ends is authenticated 2 x PreAuthTimeoutMs after it connected, and holds its unauthenticated slot that long (the occupancy behind H2 doubles).
        /// Fix: one deadline from accept to the verified proof (ReadPre takes the absolute deadline).
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_TotalTimeBeforeTheNodeProofIsBoundedByOnePreAuthTimeout()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.PreAuthTimeoutMs = 1500))
            {
                NodeCredentials creds = rig.City1();
                long start = MonotonicClock.NowMs();
                using (RawNode n = RawNode.Connect(rig.Port))
                {
                    var init = new SecureInitiator(rig.Identity.Current.Public, NodeRoles.Prologue(NodeRole.City), SystemRandom.Instance);
                    Thread.Sleep(1000); // inside the first window
                    n.SendFrame(init.CreateHello());
                    Assert.IsTrue(n.TryReadFrame(2000, out byte[] reply), "the hub did not answer a hello that arrived inside its window");
                    Assert.IsTrue(init.TryFinish(reply, out SecureSession session));
                    n.Session = session;
                    Thread.Sleep(1000); // inside the second window: 2 s after the connect, 1.33 x the pre-auth timeout
                    bool welcomed = false;
                    try
                    {
                        n.SendNodeHello(creds);
                        welcomed = n.TryReadPlain(2000, out byte[] plain) && plain.Length > 0 && plain[0] == HandshakeOps.Welcome;
                    }
                    catch (SocketException)
                    {
                        // the hub already closed the connection: exactly what a pre-authentication deadline does
                    }
                    long total = MonotonicClock.NowMs() - start;
                    Assert.IsFalse(welcomed, "the node was authenticated " + total + " ms after it connected although the pre-authentication timeout is 1500 ms (spec C1: 3 s receive timeout until the proof verified)");
                }
            }
        }

        // ================================================================================================ revocation by narrowing the network
        /// <summary>
        /// DEFECT. The allow-list entry of a node has three things an operator can change to cut a compromised host off: revoked, serial, cidr. The link's recurring check (SecureTcpServer.Check ->
        /// NodeAllowListSnapshot.IsAuthorized) looks at the first two only; the source networks are checked at connect time and never again. An operator who moves a node to a new address and removes the old network
        /// (or who narrows a /16 to the one host that is legitimate) leaves the attacker's authenticated link alive for as long as it stays connected. Fix: Check() must also require
        /// <c>entry.AllowsAddress(remoteIp)</c> (the AuthenticatedNode keeps the remote address key; keep the IPAddress), closing with LinkCloseReason.Revoked.
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_LiveLinkDoesNotSurviveItsSourceAddressLeavingTheAllowList()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.IdleTimeoutMs = 0))
            {
                var listener = new ClusterTestClientListener();
                ConnectResult r = rig.Connect(rig.City1(), listener);
                Assert.AreEqual(ConnectOutcome.Connected, r.Outcome);
                ILink link = HubLinkOf(rig, "city-1");
                string narrowed = ClusterKit.DefaultAllow.Replace("node city-1 role=city serial=1 cidr=127.0.0.0/8", "node city-1 role=city serial=1 cidr=10.9.0.0/16");
                Assert.AreNotEqual(ClusterKit.DefaultAllow, narrowed, "setup");
                Assert.IsTrue(rig.AllowList.TryLoadText(narrowed, out _));
                bool closed = ClusterKit.WaitFor(() => !link.IsOpen, 2500);
                if (!closed)
                    r.Link.Close(LinkCloseReason.Application);
                Assert.IsTrue(closed, "city-1 connected from 127.0.0.1; its entry now allows only 10.9.0.0/16 and the link is still open after 2.5 s");
            }
        }

        // ================================================================================================ options that can be changed after they were validated
        /// <summary>
        /// DEFECT (low). The constructor clones the options and validates the clone (so the caller cannot change them afterwards), and then <c>SecureTcpServer.Options</c> hands the clone itself out again: its fields are public and
        /// plain, the accept loop and every link thread read them live. Any code holding the server can lift MaxUnauthenticated, MaxMessageBytes, PollIntervalMs (0 = a busy loop) after Validate() ran. Fix: return a copy
        /// (<c>options.Clone()</c>) from the property.
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_ServerOptionsCannotBeChangedAfterTheyWereValidated()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o => o.MaxUnauthenticated = 4))
            {
                int before = rig.Server.Options.MaxUnauthenticated;
                rig.Server.Options.MaxUnauthenticated = 100_000;
                rig.Server.Options.PollIntervalMs = 0;
                Assert.AreEqual(before, rig.Server.Options.MaxUnauthenticated, "the server's validated options were changed from outside (MaxUnauthenticated " + before + " -> " + rig.Server.Options.MaxUnauthenticated + ", PollIntervalMs now " + rig.Server.Options.PollIntervalMs + ")");
            }
        }

        /// <summary>
        /// DEFECT (low). SecureTcpOptions.Validate accepts ConnectPerSecondPerSource = 0: the per-source bucket then never refills, so after ConnectBurstPerSource connects an address is locked out until the table forgets
        /// it (never, for a busy hub): every restart of a node (and every reconnect after a hub restart) from one address fails for good. A refill of zero is a typo, not a policy. Fix: require &gt; 0 (and
        /// ConnectBurstPerSource &gt;= 1 already is).
        /// </summary>
        [Test]
        public void Verify_ValidateRefusesAConnectBucketThatNeverRefills()
        {
            var table = new SourceRateTable(8, 0, 16);
            int granted = 0;
            for (int i = 0; i < 50; i++)
                if (table.TryTake("k", 1000 + i * 3_600_000L))
                    granted++;
            Assert.AreEqual(8, granted, "setup: a bucket with no refill grants only its burst, forever (even hours apart)");
            var o = new SecureTcpOptions { ConnectPerSecondPerSource = 0 };
            Assert.Throws<ArgumentException>(() => o.Validate(), "ConnectPerSecondPerSource = 0 is accepted although it locks every source out for good after its burst");
        }

        // ================================================================================================ the node's idle limit
        /// <summary>
        /// DEFECT (low, a trap). The hub announces its heartbeat period in the Welcome so that the node can derive "idle = 3 x T_hb" (CLUSTER_SPEC C1, D5); SecureTcpClient does that only when IdleTimeoutMs is 0, and the DEFAULT
        /// of SecureTcpOptions.IdleTimeoutMs is 6000: a node built from the defaults ignores the announcement. A hub whose T_hb is 7 s (acks every 7 s, silence up to 21 s tolerated) is disconnected by its default node every
        /// 6 s (the hub's own default has the same shape: ClusterVerifyHostileTransportTests H5). Fix: make 0 ("derive from the Welcome") the default on the node side (the hub side keeps an explicit value).
        /// </summary>
        [Test, Timeout(60000)]
        public void Verify_ANodeBuiltFromTheDefaultsFollowsTheHeartbeatPeriodTheHubAnnounced()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                rig.Admitter.Decide = n =>
                {
                    WelcomeInfo w = ClusterKit.DefaultWelcome();
                    w.THbMs = 7000;
                    w.TRenewMs = 15_000;
                    return NodeAdmission.Accept(w);
                };
                var listener = new ClusterTestClientListener();
                // the node keeps every default of SecureTcpOptions except the unrelated test speed-ups
                ConnectResult r = rig.Connect(rig.City1(), listener, o => o.IdleTimeoutMs = new SecureTcpOptions().IdleTimeoutMs);
                Assert.AreEqual(ConnectOutcome.Connected, r.Outcome);
                Assert.AreEqual(7000u, r.Welcome.THbMs);
                ILink hub = HubLinkOf(rig, "city-1");
                // a hub that does what it announced: one message every T_hb (7 s)
                long start = MonotonicClock.NowMs();
                bool closedEarly = ClusterKit.WaitFor(() => listener.ClosedCount > 0, 6800);
                long at = MonotonicClock.NowMs() - start;
                if (!closedEarly)
                    Assert.AreEqual(EnqueueResult.Queued, hub.Send(new byte[] { 0x90, 1 }, LinkPriority.Control));
                else
                    r.Link.WaitClosed(1000);
                Assert.IsFalse(closedEarly, "the node closed the link after " + at + " ms of hub silence although the Welcome announced a heartbeat period of 7000 ms (reason " + listener.LastClose + ")");
                r.Link.Close(LinkCloseReason.Application);
            }
        }

        // ================================================================================================ secrets of a node and where they may come from
        /// <summary>
        /// DEFECT (spec conflict). DESIGN2 section 7 says "node secrets never in argv/env" and section 4.1 delivers a node's credential "on stdin or a 0600 temp file"; NodeCredentials.TryLoad reads it from an ENVIRONMENT
        /// VARIABLE first (and falls back to the file). An environment is readable by every process of the same user (/proc/PID/environ) and is inherited by every child the node spawns, so the credential of the one process
        /// that must not leak (a game server that runs untrusted content) sits where the design forbids it. Fix: drop the environment path (file or stdin only), or make it a development-only switch that production mode refuses.
        /// </summary>
        [Test]
        public void Verify_NodeCredentialsAreNotAcceptedFromTheEnvironment()
        {
            string text = NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()).ToText();
            bool ok = NodeCredentials.TryLoad(name => name == "SM_NODE_CREDENTIALS" ? text : null, "SM_NODE_CREDENTIALS", null, out NodeCredentials c, out string problem);
            Assert.IsFalse(ok, "a node credential was accepted from an environment variable (DESIGN2 section 7: node secrets never in argv/env)");
            c?.Dispose();
        }

        // ================================================================================================ what held
        /// <summary>The hub is stopped (every link closed abortively) and started again on the SAME port at once: a hub restart must not fail with "address in use". Nodes that closed first leave TIME_WAIT behind; the hub's own closes are resets.</summary>
        [Test, Timeout(60000)]
        public void Verify_HubCanRebindItsPortRightAfterAStop()
        {
            ServerIdentity identity = ServerIdentity.Generate();
            int port;
            using (ClusterHubRig first = ClusterHubRig.Start(null, null, identity))
            {
                port = first.Port;
                var a = new ClusterTestClientListener();
                var b = new ClusterTestClientListener();
                ConnectResult nodeClosesFirst = first.Connect(first.City1(), a);
                ConnectResult hubClosesFirst = first.Connect(first.Mint("dungeon-1", NodeRole.Dungeon, 1), b);
                Assert.AreEqual(ConnectOutcome.Connected, nodeClosesFirst.Outcome);
                Assert.AreEqual(ConnectOutcome.Connected, hubClosesFirst.Outcome);
                nodeClosesFirst.Link.Close(LinkCloseReason.Application);
                nodeClosesFirst.Link.WaitClosed(3000);
            }
            using (ClusterHubRig second = ClusterHubRig.Start(o => o.Port = port, null, identity))
            {
                Assert.AreEqual(port, second.Port);
                var l = new ClusterTestClientListener();
                ConnectResult r = second.Connect(second.City1(), l);
                Assert.AreEqual(ConnectOutcome.Connected, r.Outcome, "the restarted hub does not take nodes");
                r.Link.Close(LinkCloseReason.Application);
            }
        }
    }
}
#endif
