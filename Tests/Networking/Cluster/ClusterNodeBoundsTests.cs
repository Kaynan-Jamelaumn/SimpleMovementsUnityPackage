#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// What a hub (or a stuck node) cannot make the node do: a handshake-complete HUB that is hostile. It speaks the REAL secure handshake (so the node trusts the channel) and then does what a broken or compromised hub could: breaks the chunk rules of the
    /// message layer, sends Welcomes the node must not accept. The script of each connection decides; connection numbers count from 1.
    /// </summary>
    internal sealed class NodeRawHub : IDisposable
    {
        private readonly TcpListener listener;
        private readonly Thread thread;
        private readonly NodeRole role;
        private readonly Action<RawHubConn> script;
        private readonly Func<int, Welcome> welcome;
        private volatile bool stop;
        private int accepted;
        public readonly ServerIdentity Identity = ServerIdentity.Generate();

        public NodeRawHub(NodeRole role, Action<RawHubConn> script, Func<int, Welcome> welcome = null)
        {
            this.role = role;
            this.script = script;
            this.welcome = welcome;
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            thread = new Thread(Loop) { IsBackground = true, Name = "NodeRawHub" };
            thread.Start();
        }

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public int Accepted => Volatile.Read(ref accepted);

        public static Welcome ValidWelcome(int connection) => new Welcome
        {
            NodeSessionId = (ulong)connection, Generation = 1, Resumed = connection > 1, TLeaseMs = 45_000, TRenewMs = 15_000, THbMs = 500, TRpcMs = 300,
            MaxMessageBytes = (uint)ClusterLimits.MaxMessageBytes, AclVersion = (uint)LinkAcl.Version, HubInstanceId = "raw-hub", AckedUpTo = 0,
        };

        private void Loop()
        {
            while (!stop)
            {
                try
                {
                    if (!listener.Pending())
                    {
                        Thread.Sleep(3);
                        continue;
                    }
                    Socket s = listener.AcceptSocket();
                    int n = Interlocked.Increment(ref accepted);
                    var t = new Thread(() => Serve(s, n)) { IsBackground = true, Name = "NodeRawHub-conn" + n };
                    t.Start();
                }
                catch (Exception)
                {
                    if (stop)
                        break;
                }
            }
        }

        private void Serve(Socket s, int n)
        {
            try
            {
                byte[] hello = ReadFrame(s);
                var responder = new SecureResponder(Identity.Accepted, NodeRoles.Prologue(role));
                if (!responder.TryAccept(hello, out byte[] reply, out SecureSession session))
                    return;
                s.Send(Framing.Wrap(reply));
                byte[] sealedHello = ReadFrame(s);
                if (!session.TryOpen(sealedHello, null, out _))
                    return;
                Welcome w = welcome != null ? welcome(n) : ValidWelcome(n);
                s.Send(Framing.Wrap(session.Seal(HandshakeCodec.Encode(w))));
                script(new RawHubConn { Socket = s, Session = session, Index = n });
            }
            catch (Exception)
            {
                // the node went away: nothing to do
            }
            finally
            {
                try
                {
                    s.Close();
                }
                catch (Exception)
                {
                }
            }
        }

        public static byte[] ReadFrame(Socket s, int timeoutMs = 5000)
        {
            s.ReceiveTimeout = timeoutMs;
            var header = new byte[4];
            ReadExactly(s, header, 4);
            int len = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
            if (len < 0 || len > 1_000_000)
                throw new IOException("bad frame length");
            var body = new byte[len];
            ReadExactly(s, body, len);
            return body;
        }

        private static void ReadExactly(Socket s, byte[] buffer, int count)
        {
            int got = 0;
            while (got < count)
            {
                int n = s.Receive(buffer, got, count - got, SocketFlags.None);
                if (n <= 0)
                    throw new IOException("closed");
                got += n;
            }
        }

        public void Dispose()
        {
            stop = true;
            thread.Join(2000);
            try
            {
                listener.Stop();
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>One authenticated connection of the raw hub: it can send whole messages or any record at all.</summary>
    internal sealed class RawHubConn
    {
        public Socket Socket;
        public SecureSession Session;
        public int Index;

        public void SendRecord(byte[] plainRecord) => Socket.Send(Framing.Wrap(Session.Seal(plainRecord)));

        public void SendMessage(ClusterMessage m) => SendRecord(LinkRecordFormat.SingleRecord(LinkCodec.Encode(m)));

        /// <summary>Reads and discards what the node sends until it closes the connection or <paramref name="maxMs"/> pass (the node keeps writing heartbeats: it must never block on a hub that does not read).</summary>
        public void Drain(int maxMs)
        {
            long end = MonotonicClock.NowMs() + maxMs;
            while (MonotonicClock.NowMs() < end)
            {
                try
                {
                    NodeRawHub.ReadFrame(Socket, 150);
                }
                catch (IOException)
                {
                    return;
                }
                catch (SocketException e)
                {
                    if (e.SocketErrorCode == SocketError.TimedOut)
                        continue;
                    return;
                }
            }
        }
    }

    [TestFixture]
    public class ClusterNodeBoundsTests
    {
        private NodeHubRig rig;
        private NodeAgent agent;
        private NodeTestMetrics metrics;
        private NodeTestLog log;
        private NodeRawHub raw;
        private readonly List<NodeAgent> agents = new List<NodeAgent>();

        [SetUp]
        public void SetUp()
        {
            rig = new NodeHubRig();
            metrics = new NodeTestMetrics();
            log = new NodeTestLog();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (NodeAgent a in agents)
                a.Dispose();
            agents.Clear();
            raw?.Dispose();
            raw = null;
            rig.Dispose();
        }

        private NodeAgent Start(Action<NodeOptions> tune = null, string nodeId = "city-1", uint serial = 1, NodeRole role = NodeRole.City)
        {
            NodeAgent a = rig.StartAgent(rig.Mint(nodeId, role, serial), o =>
            {
                o.Metrics = metrics;
                o.LogSink = log;
                o.ControlCallBudgetMs = 4000;
                tune?.Invoke(o);
            });
            agents.Add(a);
            agent = a;
            return a;
        }

        private bool PumpUntil(Func<bool> condition, int ms = 10_000)
        {
            long end = MonotonicClock.NowMs() + ms;
            while (MonotonicClock.NowMs() < end)
            {
                agent.Pump();
                if (condition())
                    return true;
                Thread.Sleep(2);
            }
            agent.Pump();
            return condition();
        }

        private static byte[] Bytes(int n, byte fill = 0x5a) => Enumerable.Repeat(fill, n).ToArray();

        // ------------------------------------------------------------------ a node that cannot reach the hub: its queues are bounded
        [Test]
        public void TheOutboundQueue_IsBounded_ByCountAndByBytes_WhileTheLinkIsDown()
        {
            Start(o =>
            {
                o.MaxOutboundMessages = 16;
                o.MaxOutboundBytes = 1024 * 1024;
            }, "dungeon-1", 1, NodeRole.Dungeon);   // run reports are a dungeon's messages: a city node may not send them
            rig.Stop();
            Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Degraded, 10_000));
            int queued = 0, full = 0;
            for (int i = 0; i < 100; i++)
            {
                HubSendResult r = agent.Hub.Send(new LinkRunEnded("run:" + i, RunEndKind.Completed), true);
                if (r == HubSendResult.Queued)
                    queued++;
                else if (r == HubSendResult.QueueFull)
                    full++;
            }
            Assert.AreEqual(16, queued, "a message that must not be lost is kept, up to the bound");
            Assert.AreEqual(84, full);
            Assert.AreEqual(16, agent.Hub.OutboundCount);
            Assert.AreEqual(84L, agent.Hub.OutboundDrops);
        }

        [Test]
        public void TheOutboundBytesBound_StopsBigMessages_BeforeTheCountBoundDoes()
        {
            Start(o =>
            {
                o.MaxOutboundMessages = 4096;
                o.MaxOutboundBytes = 1024 * 1024;
            });
            rig.Stop();
            Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Degraded, 10_000));
            int queued = 0;
            HubSendResult last = HubSendResult.Queued;
            for (int i = 0; i < 400; i++)
            {
                last = agent.Hub.Send(new LinkClientFrame(1 + i, Bytes(ClusterLimits.MaxClientFrameBytes)), true);
                if (last == HubSendResult.Queued)
                    queued++;
            }
            Assert.AreEqual(HubSendResult.QueueFull, last);
            Assert.LessOrEqual(queued, 128, "1 MiB of 8 KiB frames");
            Assert.GreaterOrEqual(queued, 120);
            Assert.LessOrEqual(agent.Hub.OutboundCount, 128);
        }

        [Test]
        public void AMessageThatBelongsToOneLink_IsRefusedWithoutOne_NeverQueuedForAnother()
        {
            Start();
            rig.Stop();
            Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Degraded, 10_000));
            Assert.AreEqual(HubSendResult.LinkDown, agent.Hub.Send(new LinkClientClosed(1)), "a client frame belongs to the link that opened it");
            Assert.AreEqual(HubSendResult.LinkDown, agent.Hub.SendOnLink(1, new LinkClientClosed(1)));
            Assert.AreEqual(HubSendResult.LinkDown, agent.Hub.SendOnLink(0, new LinkClientClosed(1)));
            Assert.AreEqual(0, agent.Hub.OutboundCount);
            Assert.AreEqual(HubSendResult.NotAllowed, agent.Hub.Send(new LinkHeartbeatAck(1, 1)), "a hub-to-node message is refused locally (the hub would close the link)");
            Assert.AreEqual(HubSendResult.Invalid, agent.Hub.Send(null));
        }

        [Test]
        public void TheRequestQueue_IsBoundedByCount_WhileTheLinkIsDown_NothingWaitsWithoutLimit()
        {
            Start(o => o.MaxQueuedCalls = 8);
            rig.Stop();
            Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Degraded, 10_000));
            var calls = new List<RpcCall>();
            for (int i = 0; i < 20; i++)
                calls.Add(agent.Rpc.Begin(new RpcRenewLease(new LinkToken(Ids.New(), "city", 1)), 60_000));
            Assert.AreEqual(8, agent.Rpc.QueuedCount);
            Assert.AreEqual(12, calls.Count(c => c.IsDone && c.Result.End == RpcCallEnd.NeverSent && c.Result.NeverSent == RpcNeverSent.Backpressure), "the overflow ends at once: the caller learns that nothing was sent");
        }

        [Test]
        public void TheRequestQueue_IsBoundedByBytes_AHugeSaveCannotFillTheNodesMemory()
        {
            Start(o =>
            {
                o.MaxQueuedCalls = 1000;
                o.MaxQueuedCallBytes = 300_000;
            });
            NodeHubRig.Leased l = rig.Lease(agent);
            rig.Stop();
            Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Degraded, 10_000));
            string big = new string('y', 120_000);
            var calls = new List<RpcCall>();
            for (int i = 0; i < 6; i++)
                calls.Add(agent.Rpc.Begin(new RpcSave(LinkToken.FromLeaseToken(l.Token), 1, NodeKit.Set(Ids.New(), "inventory", big)), 60_000));
            Assert.LessOrEqual(agent.Rpc.QueuedBytes, 300_000);
            Assert.AreEqual(2, agent.Rpc.QueuedCount, "300 KB hold two saves of 120 KB");
            Assert.AreEqual(4, calls.Count(c => c.IsDone && c.Result.NeverSent == RpcNeverSent.Backpressure));
        }

        // ------------------------------------------------------------------ a hub that floods the node
        [Test]
        public void AFloodOfControlMessages_ClosesTheLink_TheEventQueueStaysBounded_AndTheNodeComesBack()
        {
            Start(o =>
            {
                o.MaxEventMessages = 64;
                o.MaxEventBytes = 1024 * 1024;
            });
            agent.Pump();
            long linksBefore = agent.Hub.LinksEstablished;
            ILink link = rig.AwaitLiveLink("city-1");
            string cid = Ids.New();
            for (int i = 0; i < 400; i++)
                if (!rig.SendTo(link, new LinkReleaseCharacter(cid, i + 1)))
                    break;
            Assert.IsTrue(NodeKit.WaitFor(() => agent.Hub.MalformedMessages >= 1, 10_000), "more control messages than the application can have asked for: a broken hub, the link is closed");
            Assert.LessOrEqual(agent.Hub.EventCount, 64 * 2 + 4, "bounded: the excess is never queued");
            int raised = 0;
            agent.ReleaseCharacterRequested += r => raised++;
            Assert.IsTrue(PumpUntil(() => agent.State == NodeState.Live && agent.Hub.LinksEstablished > linksBefore, 15_000), "a flooding hub is not terminal: the node reconnects");
            Assert.LessOrEqual(raised, 64 * 2 + 4);
            Assert.IsFalse(agent.Hub.IsTerminal);
        }

        // ------------------------------------------------------------------ the queue between the transport's reader thread and the link thread
        private static object LinkThreadGateOf(NodeAgent a)
        {
            System.Reflection.FieldInfo f = typeof(HubClient).GetField("outGate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.IsNotNull(f, "the test needs the lock of the outgoing queue of HubClient (renamed? update the test)");
            return f.GetValue(a.Hub);
        }

        [Test]
        public void TheInboundQueue_IsBoundedByCount_WhileTheLinkThreadIsBusy_TheOverflowClosesTheLink_AndTheNodeComesBack()
        {
            // The reader thread of the transport only APPENDS to this queue; the link thread empties it. With the link thread parked (it waits for the lock this test holds) a hub that sends and sends must not grow the node's memory: past the bound the link is closed
            // and what was queued is dropped with it.
            rig.THbMs = 5000;   // the hub gives up on a node that says nothing for 3 heartbeats: a parked link thread must not be mistaken for a dead node
            Start(o => o.MaxInboundMessages = 16);
            agent.Pump();
            long linksBefore = agent.Hub.LinksEstablished;
            ILink hubEnd = rig.AwaitLiveLink("city-1");
            object gate = LinkThreadGateOf(agent);
            string cid = Ids.New();
            Monitor.Enter(gate);
            try
            {
                Thread.Sleep(200);   // far longer than a tick: the link thread waits for the lock
                for (int i = 0; i < 300; i++)
                    if (!rig.SendTo(hubEnd, new LinkReleaseCharacter(cid, i + 1)))
                        break;
                Assert.IsTrue(NodeKit.WaitFor(() => agent.Hub.InboundOverflows >= 1, 10_000), "more than the bound arrived while nobody emptied the queue: the link is closed");
                Assert.LessOrEqual(agent.Hub.InboundCount, 16, "nothing past the bound is ever queued");
            }
            finally
            {
                Monitor.Exit(gate);
            }
            Assert.IsTrue(PumpUntil(() => agent.Hub.LinksEstablished > linksBefore && agent.State == NodeState.Live, 20_000), "a hub that floods is not terminal: the node comes back");
            Assert.IsFalse(agent.Hub.IsTerminal);
            Assert.IsTrue(PumpUntil(() => agent.Hub.InboundCount == 0), "what had queued on the old link was dropped with it");
        }

        [Test]
        public void TheInboundQueue_IsBoundedByBytes_WhileTheLinkThreadIsBusy_AHugeFloodCannotFillTheNodesMemory()
        {
            rig.THbMs = 5000;   // see above
            Start();
            agent.Pump();
            long linksBefore = agent.Hub.LinksEstablished;
            ILink hubEnd = rig.AwaitLiveLink("city-1");
            object gate = LinkThreadGateOf(agent);
            long bound = new NodeOptions().MaxInboundBytes;
            int frame = ClusterLimits.MaxToClientFrameBytes - 200;
            int needed = (int)Math.Min(4000, bound / frame + 80);   // more than the byte bound, far fewer than the count bound
            Monitor.Enter(gate);
            try
            {
                Thread.Sleep(200);
                for (int i = 0; i < needed; i++)
                {
                    while (hubEnd.IsOpen && hubEnd.QueuedBytes > 2L * 1024 * 1024)   // the hub's own send queue is bounded too: do not be the one that overflows
                        Thread.Sleep(1);
                    if (!rig.SendTo(hubEnd, new LinkToClient(1 + i, Bytes(frame))))
                        break;
                }
                Assert.IsTrue(NodeKit.WaitFor(() => agent.Hub.InboundOverflows >= 1, 20_000), "more bytes than the bound arrived while nobody emptied the queue: the link is closed");
                Assert.LessOrEqual(agent.Hub.InboundBytes, bound, "nothing past the byte bound is ever queued");
            }
            finally
            {
                Monitor.Exit(gate);
            }
            Assert.IsTrue(PumpUntil(() => agent.Hub.LinksEstablished > linksBefore && agent.State == NodeState.Live, 20_000), "a hub that floods is not terminal: the node comes back");
            Assert.IsFalse(agent.Hub.IsTerminal);
        }

        [Test]
        public void AFloodOfClientFrames_IsDroppedNotQueued_AndCostsNoLink()
        {
            Start(o =>
            {
                o.MaxEventMessages = 64;
                o.MaxEventBytes = 1024 * 1024;
            });
            agent.Pump();   // the link-up event was queued before the node became live (ClusterNodeAuditTests): this drains it
            Assert.AreEqual(0, agent.Hub.EventCount, "nothing is waiting before the flood (a link-up event that arrived late would count against the bound below)");
            long linksBefore = agent.Hub.LinksEstablished;
            ILink link = rig.AwaitLiveLink("city-1");
            for (int i = 0; i < 300; i++)
                rig.SendTo(link, new LinkToClient(1 + i, Bytes(ClusterLimits.MaxToClientFrameBytes - 200)));
            Assert.IsTrue(NodeKit.WaitFor(() => agent.Hub.EventDrops > 0, 10_000));
            Assert.LessOrEqual(agent.Hub.EventCount, 64);
            Assert.AreEqual(linksBefore, agent.Hub.LinksEstablished, "client-plane traffic is the first thing to shed");
            Assert.AreEqual(NodeState.Live, agent.State);
            Assert.GreaterOrEqual(metrics.Count("sm_node_events_dropped_total{kind=\"client\"}"), 1);
        }

        [Test]
        public void TheLinkAndRejectionEvents_AreBounded_WhateverTheApplicationDoes_TheOldestGoFirst()
        {
            Start(o => o.Transport.ReconnectBaseMs = 1);
            // the application never pumps; the link flaps over and over
            for (int i = 0; i < HubClient.MaxLinkEvents / 2 + 12; i++)   // two events per flap: more than the bound
            {
                Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Live && rig.LiveLink("city-1") != null, 10_000), "a live link to kill, flap " + i);
                long before = agent.Hub.LinksEstablished;
                rig.KillLinks();
                Assert.IsTrue(NodeKit.WaitFor(() => agent.Hub.LinksEstablished > before, 10_000), "the node came back, flap " + i);
            }
            Assert.LessOrEqual(agent.Hub.EventCount, HubClient.MaxLinkEvents, "bounded, however long nobody pumps");
            var changes = new List<NodeLinkChange>();
            agent.LinkChanged += changes.Add;
            agent.Pump();
            Assert.IsTrue(changes.Count > 0 && changes.Count <= HubClient.MaxLinkEvents);
            Assert.AreEqual(NodeState.Live, agent.State);
            Assert.IsTrue(changes.Last().Up, "the newest events are the ones that survive: the last thing the application hears is the link that is up now");
        }

        // ------------------------------------------------------------------ hostile answers over the real link
        [Test]
        public void GarbageFromTheHub_ClosesTheLink_AsAMalformedMessage_TheNodeReconnects()
        {
            Start();
            long linksBefore = agent.Hub.LinksEstablished;
            var changes = new List<NodeLinkChange>();
            agent.LinkChanged += changes.Add;
            rig.SendRaw(rig.AwaitLiveLink("city-1"), new byte[] { 0xEE, 1, 2, 3, 4 }, LinkPriority.Control);
            Assert.IsTrue(PumpUntil(() => agent.Hub.LinksEstablished > linksBefore && agent.State == NodeState.Live, 15_000));
            Assert.AreEqual(1L, agent.Hub.MalformedMessages);
            Assert.IsTrue(changes.Any(c => !c.Up && c.CloseReason == LinkCloseReason.MalformedMessage));
            Assert.IsTrue(log.Contains("Security"), "a hub that breaks the protocol is a security-level log line");
        }

        [Test]
        public void AMessageThatTravelsTheOtherWay_IsRefused_LikeAnyOtherViolation()
        {
            Start();
            long linksBefore = agent.Hub.LinksEstablished;
            rig.SendRaw(rig.AwaitLiveLink("city-1"), LinkCodec.Encode(new LinkHeartbeat(1, 0, new LinkLoad(0, 0, 0, 0))), LinkPriority.Control);
            Assert.IsTrue(PumpUntil(() => agent.Hub.LinksEstablished > linksBefore && agent.State == NodeState.Live, 15_000));
            Assert.AreEqual(1L, agent.Hub.MalformedMessages);
        }

        [Test]
        public void AHeartbeatAckOutOfOrder_IsAViolation()
        {
            Start();
            long linksBefore = agent.Hub.LinksEstablished;
            rig.SendTo(rig.AwaitLiveLink("city-1"), new LinkHeartbeatAck(5000, 1));
            Assert.IsTrue(PumpUntil(() => agent.Hub.LinksEstablished > linksBefore && agent.State == NodeState.Live, 15_000));
            Assert.GreaterOrEqual(agent.Hub.MalformedMessages, 1L);
        }

        [Test]
        public void ManyHugeUnrequestedAnswers_AreDecodedAndDropped_NothingIsRetained_TheLinkLives()
        {
            Start();
            LinkCharacter big = BigCharacter();
            long linksBefore = agent.Hub.LinksEstablished;
            long memBefore = GC.GetTotalMemory(true);
            ILink link = rig.AwaitLiveLink("city-1");
            long peakInbound = 0;
            for (int i = 0; i < 10; i++)
            {
                Assert.IsTrue(rig.SendTo(link, LinkResponse.Executed(900_000UL + (ulong)i, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(new LinkGrant(big, "")))));
                int want = i + 1;
                Assert.IsTrue(NodeKit.WaitFor(() =>
                {
                    peakInbound = Math.Max(peakInbound, agent.Hub.InboundBytes);
                    return agent.Rpc.Unexpected >= want;
                }, 30_000), "an answer for a request nobody made is counted as unexpected");
            }
            Assert.LessOrEqual(peakInbound, 16L * 1024 * 1024, "the inbound queue never exceeds its bound");
            Assert.AreEqual(linksBefore, agent.Hub.LinksEstablished, "an answer nobody asked for costs no link");
            long memAfter = GC.GetTotalMemory(true);
            Assert.Less(memAfter - memBefore, 60L * 1024 * 1024, "20 MB of answers went through; the node does not hold on to them");
        }

        private static LinkCharacter BigCharacter()
        {
            var sections = new List<SectionData>();
            string[] names = SectionPolicy.GameSections.Take(8).ToArray();
            for (int i = 0; i < names.Length; i++)
                sections.Add(new SectionData { Name = names[i], Data = new string((char)('a' + i), 250_000), Version = 1 });
            var lease = new LinkLease(new HostRef("city-1", 1, "city"), 1, LeaseState.Active, 30_000);
            return new LinkCharacter(Ids.New(), "pseud", "Hero", 1, 1, "", "", lease, null, null, sections);
        }

        [Test]
        public void ARequestThatTheHubNeverRuns_IsGivenUpAfterTheAttempts_NeverRetriedWithoutEnd()
        {
            Start(o => o.WriteCallBudgetMs = 6000);
            NodeHubRig.Leased l = rig.Lease(agent);
            rig.Script = r => r.Request.Op == RpcOp.Save ? HubFault.Of(HubFaultKind.DropRequest) : HubFault.None;
            Assert.Throws<DbThrottledException>(() => agent.Database.Save(l.Token, l.Version, NodeKit.Set(Ids.New(), "inventory", "x"), 0, 0));
            Assert.AreEqual(RpcClient.MaxAttempts, rig.ReceivedOf<LinkRequest>().Count(q => q.Op == RpcOp.Save), "each attempt is a new request, and there are only so many");
            Assert.AreEqual(l.Version, rig.Db.GetCharacterHeader(l.CharacterId).Version);
        }

        [Test]
        public void AHubThatSaysInFlightForever_IsAskedOnlyAsOftenAsTheRetryDelayAllows_ThenTheOutcomeIsUnknown()
        {
            Start(o => o.WriteCallBudgetMs = 1500);
            NodeHubRig.Leased l = rig.Lease(agent);
            rig.Script = r => r.Request.Op == RpcOp.Save ? HubFault.Of(HubFaultKind.Hold, 5_000) : HubFault.None;
            var ex = Assert.Throws<DbUnavailableException>(() => agent.Database.Save(l.Token, l.Version, NodeKit.Set(Ids.New(), "inventory", "x"), 0, 0));
            Assert.IsTrue(ex.OutcomeUnknown, "it was sent and nothing proves whether it ran: the caller reads before it repeats anything");
            Assert.LessOrEqual(rig.CountReceived<LinkResolveRequest>(), 12, "a Resolve per retry delay, not a flood");
            Assert.AreEqual(1, rig.ReceivedOf<LinkRequest>().Count(q => q.Op == RpcOp.Save), "and the request itself is never sent a second time while it is in flight");
        }

        // ------------------------------------------------------------------ the hub breaks the message layer (raw hub: real handshake, then hostile records)
        private NodeAgent StartOnRaw(Action<RawHubConn> script, Func<int, Welcome> welcome = null, Action<NodeOptions> tune = null)
        {
            raw = new NodeRawHub(NodeRole.City, script, welcome);
            NodeCredentials creds = NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 9)).ToArray());
            var o = new NodeOptions
            {
                Hubs = new List<NodeEndpoint> { new NodeEndpoint("127.0.0.1", raw.Port) },
                PinnedHubKeys = new List<byte[]> { raw.Identity.Current.Public },
                Credentials = new StaticNodeCredentialsProvider(creds),
                BuildId = BuildId.Current,
                TickMs = 5,
                StartupBudgetMs = 0,
                RefusalLimit = 0,
                SnapshotRefreshMs = 10,
                Metrics = metrics,
                LogSink = log,
            };
            o.Transport = new SecureTcpOptions
            {
                PollIntervalMs = 10, ConnectTimeoutMs = 2000, HandshakeTimeoutMs = 4000, IdleTimeoutMs = 60_000, WriteTimeoutMs = 3000, StopTimeoutMs = 5000, ReconnectBaseMs = 5, ReconnectCapMs = 50, ReassemblyTimeoutMs = 600,   // an explicit idle limit: the raw hub never acknowledges a heartbeat, and the derived 1.5 s would end a healthy link under a slow machine
                BuildId = o.BuildId,
            };
            tune?.Invoke(o);
            var a = new NodeAgent(o);
            a.Start();
            agents.Add(a);
            agent = a;
            return a;
        }

        private static byte[] FirstChunk(uint messageId, int total) =>
            LinkRecordFormat.ChunkRecord(LinkRecordFormat.First, messageId, 0, (ushort)total, Bytes(LinkLimits.ChunkPayload), 0, LinkLimits.ChunkPayload);

        private static byte[] Chunk(byte kind, uint messageId, int index, int total, int payload = -1) =>
            LinkRecordFormat.ChunkRecord(kind, messageId, (ushort)index, (ushort)total, Bytes(LinkLimits.ChunkPayload), 0, payload < 0 ? LinkLimits.ChunkPayload : payload);

        /// <summary>The first connection does <paramref name="attack"/>; every later one is a quiet, valid hub.</summary>
        private void ExpectLinkClosedWith(LinkCloseReason expected, Action<RawHubConn> attack, int maxMs = 15_000)
        {
            NodeAgent a = StartOnRaw(c =>
            {
                if (c.Index == 1)
                    attack(c);
                c.Drain(20_000);
            });
            var downs = new List<NodeLinkChange>();
            a.LinkChanged += c => { if (!c.Up) downs.Add(c); };
            Assert.IsTrue(PumpUntil(() => downs.Count >= 1, maxMs), "the node closed the link");
            Assert.AreEqual(expected, downs[0].CloseReason);
            Assert.IsTrue(PumpUntil(() => a.State == NodeState.Live && a.Hub.LinksEstablished >= 2, maxMs), "and came back: a hostile hub is not terminal for the node");
            Assert.IsFalse(a.Hub.IsTerminal);
            Assert.AreEqual(0L, a.Hub.MalformedMessages, "the message layer refused it before any message existed");
        }

        [Test]
        public void ALyingTotal_IsRefusedAtTheFirstChunk_NothingIsAllocatedForAPromise()
        {
            ExpectLinkClosedWith(LinkCloseReason.ReassemblyViolation, c => c.SendRecord(FirstChunk(1, 60_000)));
        }

        [Test]
        public void ChunksWithoutAnEnd_AreRefused_TheLastIndexMustBeTheLastKind()
        {
            ExpectLinkClosedWith(LinkCloseReason.ReassemblyViolation, c =>
            {
                c.SendRecord(FirstChunk(1, 3));
                c.SendRecord(Chunk(LinkRecordFormat.Middle, 1, 1, 3));
                c.SendRecord(Chunk(LinkRecordFormat.Middle, 1, 2, 3));   // index 2 of 3 is the last: it may not be a Middle
            });
        }

        [Test]
        public void AMessageThatNeverCompletes_IsGivenUpOn_TheSlowDripIsClosedByATimeout()
        {
            ExpectLinkClosedWith(LinkCloseReason.ReassemblyTimeout, c => c.SendRecord(FirstChunk(1, 10)));
        }

        [Test]
        public void MoreConcurrentReassembliesThanAllowed_AreRefused_TheBytesHeldAreBounded()
        {
            ExpectLinkClosedWith(LinkCloseReason.ReassemblyViolation, c =>
            {
                for (uint id = 1; id <= LinkLimits.MaxConcurrentReassemblies + 1; id++)
                    c.SendRecord(FirstChunk(id, 400));
            });
        }

        [Test]
        public void AnEndlessStreamOfChunksOfOneMessage_IsCutAtTheMessageLimit()
        {
            ExpectLinkClosedWith(LinkCloseReason.ReassemblyViolation, c =>
            {
                // a message of the largest legal number of chunks, announced truthfully but followed by MORE chunks than the total says
                int total = (ClusterLimits.MaxMessageBytes - 1) / LinkLimits.ChunkPayload + 1;
                c.SendRecord(FirstChunk(1, total));
                for (int i = 1; i < total + 4; i++)
                    c.SendRecord(Chunk(i == total - 1 ? LinkRecordFormat.Last : LinkRecordFormat.Middle, 1, i, total));
            }, 30_000);
        }

        [Test]
        public void ARecordThatIsNotAnyKind_IsRefused()
        {
            ExpectLinkClosedWith(LinkCloseReason.ReassemblyViolation, c => c.SendRecord(new byte[] { 0x7f, 1, 2, 3 }));
        }

        [Test]
        public void AWelcomeWithValuesTheNodeCannotAccept_IsRetried_NeverBelieved_ThenAValidOneIsAccepted()
        {
            NodeAgent a = StartOnRaw(c => c.Drain(20_000), n =>
            {
                Welcome w = NodeRawHub.ValidWelcome(n);
                if (n == 1)
                {
                    w.TLeaseMs = 0;                                  // a lease of zero
                }
                else if (n == 2)
                {
                    w.MaxMessageBytes = 64 * 1024;                   // another message limit than the link codecs enforce
                }
                else if (n == 3)
                {
                    w.THbMs = 1;                                     // a renewal due long after the lease would run out
                    w.TRenewMs = 40_000;
                }
                return w;
            });
            Assert.IsTrue(PumpUntil(() => a.State == NodeState.Live, 20_000));
            Assert.GreaterOrEqual(raw.Accepted, 4, "three bad Welcomes were turned away, the fourth was taken");
            Assert.AreEqual(1UL, a.Hub.Generation);
            Assert.IsFalse(a.Hub.IsTerminal);
        }

        [Test]
        public void AWelcomeFromAHubWithAnotherAclVersion_IsTerminal_BuiltFromDifferentTables()
        {
            NodeAgent a = StartOnRaw(c => c.Drain(5_000), n =>
            {
                Welcome w = NodeRawHub.ValidWelcome(n);
                w.AclVersion = (uint)LinkAcl.Version + 1;
                return w;
            });
            var terminals = new List<NodeTerminalEvent>();
            a.Terminal += terminals.Add;
            Assert.IsTrue(PumpUntil(() => terminals.Count > 0, 15_000));
            Assert.AreEqual(NodeExitTrigger.AclMismatch, terminals[0].Trigger);
            Assert.AreEqual(ClusterExitCodes.HubRefused, terminals[0].Plan.ExitCode);
            Assert.AreEqual(NodeState.Stopping, a.State);
            int accepted = raw.Accepted;
            Thread.Sleep(300);
            Assert.AreEqual(accepted, raw.Accepted, "retrying cannot help: no further attempt");
        }

        [Test]
        public void ASecondWelcomeThatDoesNotContinueTheGeneration_IsAFence_EvenFromAHubThatSpeaksTheProtocolPerfectly()
        {
            NodeAgent a = StartOnRaw(c =>
            {
                if (c.Index == 1)
                    Thread.Sleep(200); // then the hub drops the link
            }, n =>
            {
                Welcome w = NodeRawHub.ValidWelcome(n);
                if (n > 1)
                {
                    w.Generation = 2;     // the hub now says this process is generation 2
                    w.Resumed = true;
                }
                return w;
            });
            var fenced = new List<NodeTerminalEvent>();
            a.Fenced += fenced.Add;
            Assert.IsTrue(PumpUntil(() => fenced.Count > 0, 15_000));
            Assert.AreEqual(NodeState.Fenced, a.State);
            Assert.AreEqual(1L, a.Identity.Generation, "the identity of a process never changes");
        }
    }
}
#endif
