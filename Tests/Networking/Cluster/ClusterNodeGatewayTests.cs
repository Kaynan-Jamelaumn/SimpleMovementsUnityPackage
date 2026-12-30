#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The node's BLIND RELAY (<see cref="RemoteAccountGateway"/>) over the real link: how the in-process gateway interface maps to the client-plane messages, what is capped and refused, and that nothing about an account ever crosses to the node.
    /// The client's secure channel ends at the hub; the node only moves opaque frames.
    /// </summary>
    [TestFixture]
    public class ClusterNodeGatewayTests
    {
        private NodeHubRig rig;
        private NodeAgent agent;
        private NodeTestMetrics metrics;
        private NodeTestLog log;
        private readonly List<NodeAgent> others = new List<NodeAgent>();
        private readonly List<GatewayEvent> events = new List<GatewayEvent>();
        private readonly List<KeyValuePair<long, byte[]>> toClient = new List<KeyValuePair<long, byte[]>>();

        [SetUp]
        public void SetUp()
        {
            rig = new NodeHubRig();
            metrics = new NodeTestMetrics();
            log = new NodeTestLog();
            events.Clear();
            toClient.Clear();
            agent = Start(rig.City1(), null);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (NodeAgent a in others)
                a.Dispose();
            others.Clear();
            rig.Dispose();
        }

        private NodeAgent Start(NodeCredentials creds, Action<NodeOptions> tune, IMonotonicClock clock = null)
        {
            NodeAgent a = rig.StartAgent(creds, o =>
            {
                o.Metrics = metrics;
                o.LogSink = log;
                tune?.Invoke(o);
            }, clock);
            a.Gateway.Event += events.Add;
            a.Gateway.SendToClient += (k, f) => toClient.Add(new KeyValuePair<long, byte[]>(k, f));
            others.Add(a);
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

        private bool Hub<T>(Func<T, bool> match, int count = 1) where T : ClusterMessage => NodeKit.WaitFor(() => rig.ReceivedOf<T>().Count(match) >= count);

        private static byte[] Bytes(int n, byte fill = 0x5a) => Enumerable.Repeat(fill, n).ToArray();

        private static string Chars(params int[] codes) => new string(codes.Select(c => (char)c).ToArray());

        private long WireKeyOf(long caller)
        {
            Assert.IsTrue(agent.Gateway.TryGetWireKey(caller, out long w), "the connection " + caller + " is tracked");
            return w;
        }

        // ------------------------------------------------------------------ opening, keys
        [Test]
        public void OpenClient_SendsClientOpen_WithAWireKeyAndOnlyAHintOfTheAddress_NoLocalHostFlagExists()
        {
            agent.Gateway.OpenClient(1000, "203.0.113.7", true);
            Assert.IsTrue(Hub<LinkClientOpen>(m => m.ClaimedIp == "203.0.113.7"));
            LinkClientOpen open = rig.ReceivedOf<LinkClientOpen>().Last();
            Assert.AreEqual(1L, open.ConnKey, "the wire key counts up from 1");
            Assert.IsTrue(agent.Gateway.IsOpen(1000));
            Assert.AreEqual(1, agent.Gateway.ClientCount);
            Assert.AreEqual(1L, WireKeyOf(1000));
            string[] props = typeof(LinkClientOpen).GetProperties().Select(p => p.Name).Where(n => n != "Opcode" && n != "TrafficClass").OrderBy(n => n, StringComparer.Ordinal).ToArray();
            CollectionAssert.AreEqual(new[] { "ClaimedIp", "ConnKey" }, props, "there is no 'is the host's own client' flag on the node link: it would let a node exempt itself from the hub's per-address limits");
        }

        [Test]
        public void TheClaimedAddress_IsCleanedAndCut_ItIsOnlyAHint()
        {
            string ugly = "10.0.0." + Chars(1, 0x202e, 0x7f) + new string('9', 200);
            agent.Gateway.OpenClient(1, ugly, false);
            Assert.IsTrue(Hub<LinkClientOpen>(m => true));
            string sent = rig.ReceivedOf<LinkClientOpen>().Last().ClaimedIp;
            Assert.LessOrEqual(sent.Length, ClusterLimits.MaxClaimedIpChars);
            Assert.IsTrue(sent.All(LinkText.IsPlain), "no control, bidirectional or zero-width character reaches the hub's key");
            agent.Gateway.OpenClient(2, null, false);
            Assert.IsTrue(Hub<LinkClientOpen>(m => m.ConnKey == 2 && m.ClaimedIp == ""), "an unknown address is the empty hint");
        }

        [Test]
        public void WireKeys_AreNeverReused_EvenWhenTheCallersKeyIs()
        {
            var wires = new List<long>();
            for (int i = 0; i < 5; i++)
            {
                agent.Gateway.OpenClient(77, "1.2.3.4", false);   // the network library reuses its id
                wires.Add(WireKeyOf(77));
                agent.Gateway.CloseClient(77);
            }
            CollectionAssert.AreEqual(new long[] { 1, 2, 3, 4, 5 }, wires);
            Assert.IsTrue(Hub<LinkClientClosed>(m => true, 5));
            CollectionAssert.AreEqual(new long[] { 1, 2, 3, 4, 5 }, rig.ReceivedOf<LinkClientClosed>().Select(m => m.ConnKey).ToArray());
        }

        [Test]
        public void AConnectionOpenedTwice_IsOneConnection()
        {
            agent.Gateway.OpenClient(5, "1.1.1.1", false);
            agent.Gateway.OpenClient(5, "1.1.1.1", false);
            Assert.AreEqual(1, agent.Gateway.ClientCount);
            Assert.IsTrue(Hub<LinkClientOpen>(m => true));
            Thread.Sleep(100);
            Assert.AreEqual(1, rig.CountReceived<LinkClientOpen>());
        }

        // ------------------------------------------------------------------ frames
        [Test]
        public void Frames_AreRelayedOpaque_ByteForByte_AtEverySizeUpToTheCap()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            var rng = new Random(12345);
            var sizes = new[] { 1, 2, 86, 103, 1000, 8191, ClusterLimits.MaxClientFrameBytes };
            var sent = new List<byte[]>();
            foreach (int n in sizes)
            {
                var b = new byte[n];
                rng.NextBytes(b);
                sent.Add(b);
                agent.Gateway.OnClientFrame(1, b);
                Array.Clear(b, 0, b.Length > 8 ? 8 : b.Length); // the caller reuses its buffer: what was relayed is a copy
            }
            Assert.IsTrue(Hub<LinkClientFrame>(m => true, sizes.Length));
            List<LinkClientFrame> got = rig.ReceivedOf<LinkClientFrame>().ToList();
            Assert.AreEqual(sizes.Length, got.Count);
            for (int i = 0; i < sizes.Length; i++)
            {
                Assert.AreEqual(1L, got[i].ConnKey);
                Assert.AreEqual(sizes[i], got[i].Length);
            }
        }

        [Test]
        public void AFrameOverTheCap_IsNeverForwarded_ItIsReportedAsAViolationOfFiveStrikes()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            agent.Gateway.OnClientFrame(1, Bytes(ClusterLimits.MaxClientFrameBytes + 1));
            Assert.IsTrue(Hub<LinkClientViolation>(m => m.Reason == "oversized frame"));
            LinkClientViolation v = rig.ReceivedOf<LinkClientViolation>().Last();
            Assert.AreEqual(5000, v.WeightMilli, "the account handler's own weight for an oversized frame");
            Assert.AreEqual(1L, agent.Gateway.OversizeFrames);
            Thread.Sleep(100);
            Assert.AreEqual(0, rig.CountReceived<LinkClientFrame>(), "it never reaches the hub");
            Assert.GreaterOrEqual(metrics.Count("sm_node_gateway_dropped_total{reason=\"oversize\"}"), 1);
        }

        [Test]
        public void EmptyNullAndUnknownFrames_AreDropped_AndCounted()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            long before = agent.Gateway.Dropped;
            agent.Gateway.OnClientFrame(1, null);
            agent.Gateway.OnClientFrame(1, new byte[0]);
            agent.Gateway.OnClientFrame(999, Bytes(10));
            Assert.AreEqual(before + 3, agent.Gateway.Dropped);
            Thread.Sleep(100);
            Assert.AreEqual(0, rig.CountReceived<LinkClientFrame>());
        }

        [Test]
        public void ThePerConnectionFrameBudget_IsABackstop_TheFloodIsReportedAndNotForwarded()
        {
            agent.Dispose();
            agent = Start(rig.Mint("city-2", NodeRole.City, 2), o => o.ClientFramesPerSecond = 10);
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            for (int i = 0; i < 100; i++)
                agent.Gateway.OnClientFrame(1, Bytes(50));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.CountReceived<LinkClientViolation>() >= 70));
            int forwarded = rig.CountReceived<LinkClientFrame>();
            Assert.That(forwarded, Is.InRange(20, 24), "a bucket of twice the per-second budget (plus the little that refills while the loop runs)");
            Assert.GreaterOrEqual(agent.Gateway.ThrottledFrames, 76L);
            Assert.IsTrue(rig.ReceivedOf<LinkClientViolation>().All(v => v.Reason == "flood" && v.WeightMilli == 1000));
        }

        [Test]
        public void ThePerConnectionByteBudget_IsABackstopToo()
        {
            agent.Dispose();
            agent = Start(rig.Mint("city-2", NodeRole.City, 2), o => o.ClientBytesPerSecond = 1024);
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            for (int i = 0; i < 20; i++)
                agent.Gateway.OnClientFrame(1, Bytes(800));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.CountReceived<LinkClientViolation>() >= 15));
            Assert.LessOrEqual(rig.CountReceived<LinkClientFrame>(), 3, "a bucket of 2048 bytes holds two 800-byte frames");
        }

        [Test]
        public void TheBudgetIsPerConnection_OneFloodingClientDoesNotStarveAnother()
        {
            agent.Dispose();
            agent = Start(rig.Mint("city-2", NodeRole.City, 2), o => o.ClientFramesPerSecond = 10);
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            agent.Gateway.OpenClient(2, "2.2.2.2", false);
            for (int i = 0; i < 100; i++)
                agent.Gateway.OnClientFrame(1, Bytes(10));
            long w2 = WireKeyOf(2);
            for (int i = 0; i < 5; i++)
                agent.Gateway.OnClientFrame(2, Bytes(10));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkClientFrame>().Count(f => f.ConnKey == w2) == 5), "the quiet client's frames all got through");
        }

        [Test]
        public void CloseClient_SendsClientClosed_AndWhatFollowsIsDropped()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            long w = WireKeyOf(1);
            agent.Gateway.CloseClient(1);
            Assert.IsTrue(Hub<LinkClientClosed>(m => m.ConnKey == w));
            Assert.IsFalse(agent.Gateway.IsOpen(1));
            agent.Gateway.OnClientFrame(1, Bytes(10));
            agent.Gateway.Violation(1, "x", 1);
            agent.Gateway.ReportEnter(1, true, "");
            agent.Gateway.CloseClient(1);
            Thread.Sleep(100);
            Assert.AreEqual(0, rig.CountReceived<LinkClientFrame>());
            Assert.AreEqual(1, rig.CountReceived<LinkClientClosed>(), "closing twice is one message");
            Assert.AreEqual(0, rig.CountReceived<LinkClientViolation>());
        }

        // ------------------------------------------------------------------ violations and enter results
        [Test]
        public void Violation_IsAHint_WeightsAreCapped_ReasonsAreCleaned_NonsenseIsIgnored()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            long w = WireKeyOf(1);
            agent.Gateway.Violation(1, "rpc before login", 2.5);
            agent.Gateway.Violation(1, "huge", 1e9);
            agent.Gateway.Violation(1, Chars('b', 'a', 'd', 1, 0x202e, 'x'), 1.0);
            agent.Gateway.Violation(1, "", 1.0);
            agent.Gateway.Violation(1, new string('r', 500), 1.0);
            agent.Gateway.Violation(1, "zero", 0);
            agent.Gateway.Violation(1, "negative", -3);
            agent.Gateway.Violation(1, "nan", double.NaN);
            agent.Gateway.Violation(1, "inf", double.PositiveInfinity);
            Assert.IsTrue(Hub<LinkClientViolation>(m => true, 6));
            Thread.Sleep(150);
            List<LinkClientViolation> got = rig.ReceivedOf<LinkClientViolation>().ToList();
            Assert.AreEqual(6, got.Count, "zero, negative and NaN weights send nothing");
            Assert.IsTrue(got.All(g => g.ConnKey == w));
            Assert.AreEqual(2500, got[0].WeightMilli);
            Assert.AreEqual(ClusterLimits.MaxViolationWeightMilli, got[1].WeightMilli, "a node cannot make one message worth more than the cap");
            Assert.IsTrue(got[2].Reason.All(LinkText.IsPlain));
            Assert.AreEqual("violation", got[3].Reason, "a reason is never empty on the wire");
            Assert.LessOrEqual(got[4].Reason.Length, ClusterLimits.MaxReasonChars);
            Assert.AreEqual(ClusterLimits.MaxViolationWeightMilli, got[5].WeightMilli);
        }

        [Test]
        public void ReportEnter_IsAClosedReasonCode_TheNodeNeverWritesWhatAPlayerReads()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            agent.Gateway.ReportEnter(1, true, "any text");
            agent.Gateway.ReportEnter(1, false, "a message the node made up: <b>your account is hacked</b>");
            agent.Gateway.ReportEnter(1, false, EnterTexts.Full);
            agent.Gateway.ReportEnter(1, false, EnterTexts.Held);
            agent.Gateway.ReportEnter(1, false, "");
            agent.Gateway.ReportEnter(1, LinkEnterReason.Maintenance);
            Assert.IsTrue(Hub<LinkEnterResult>(m => true, 6));
            Thread.Sleep(100);
            LinkEnterReason[] reasons = rig.ReceivedOf<LinkEnterResult>().Select(r => r.Reason).ToArray();
            CollectionAssert.AreEqual(new[] { LinkEnterReason.Ok, LinkEnterReason.Failed, LinkEnterReason.WorldFull, LinkEnterReason.CharacterUnavailable, LinkEnterReason.Failed, LinkEnterReason.Maintenance }, reasons);
            Assert.IsNull(typeof(LinkEnterResult).GetProperty("Message"), "the wire has no free text for the node to write");
            agent.Gateway.ReportEnter(404, true, "");
            Thread.Sleep(100);
            Assert.AreEqual(6, rig.CountReceived<LinkEnterResult>(), "an answer about a connection the node does not have is not sent");
        }

        [Test]
        public void ReportWorldLeft_IsACityMessage_ADungeonNeverSendsIt()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            agent.Gateway.ReportWorldLeft(1);
            Assert.IsTrue(Hub<LinkWorldLeft>(m => true));
            NodeAgent dungeon = Start(rig.Mint("dungeon-1", NodeRole.Dungeon, 1), null);
            dungeon.Gateway.OpenClient(9, "2.2.2.2", false);
            dungeon.Gateway.ReportWorldLeft(9);
            Thread.Sleep(200);
            Assert.AreEqual(1, rig.CountReceived<LinkWorldLeft>(), "the hub would close the link of a dungeon that sent it");
            Assert.IsTrue(log.Contains("WorldLeft is a city message"));
        }

        // ------------------------------------------------------------------ from the hub
        [Test]
        public void ToClient_FramesAreRaisedFromPump_OnThePumpingThread_ToTheCallersKey_InOrder()
        {
            agent.Gateway.OpenClient(1000, "1.1.1.1", false);
            long w = WireKeyOf(1000);
            int pumpThread = Thread.CurrentThread.ManagedThreadId;
            var threads = new List<int>();
            agent.Gateway.SendToClient += (k, f) => threads.Add(Thread.CurrentThread.ManagedThreadId);
            ILink link = rig.AwaitLiveLink("city-1");
            for (int i = 0; i < 20; i++)
                rig.SendTo(link, new LinkToClient(w, new[] { (byte)i, (byte)(i + 1), (byte)(i + 2) }));
            rig.SendTo(link, new LinkToClient(w + 99, Bytes(5)));   // a connection this node never opened
            Assert.IsTrue(NodeKit.WaitFor(() => agent.Hub.EventCount >= 21));
            Thread.Sleep(50);
            Assert.AreEqual(0, toClient.Count, "nothing is raised before Pump");
            Assert.IsTrue(PumpUntil(() => toClient.Count >= 20));
            Assert.AreEqual(20, toClient.Count, "the frame for an unknown connection was dropped");
            for (int i = 0; i < 20; i++)
            {
                Assert.AreEqual(1000L, toClient[i].Key, "the caller's key, not the wire key");
                CollectionAssert.AreEqual(new[] { (byte)i, (byte)(i + 1), (byte)(i + 2) }, toClient[i].Value);
            }
            Assert.IsTrue(threads.All(t => t == pumpThread));
            Assert.GreaterOrEqual(agent.Gateway.Dropped, 1L);
        }

        [Test]
        public void AFrameQueuedForAClientThatWasClosedMeanwhile_IsNeverDeliveredToANewConnectionWithTheSameKey()
        {
            agent.Pump();   // (raises the link-up event: what is counted below is what the hub sends from here on)
            agent.Gateway.OpenClient(7, "1.1.1.1", false);
            long old = WireKeyOf(7);
            ILink link = rig.AwaitLiveLink("city-1");
            for (int i = 0; i < 3; i++)
                rig.SendTo(link, new LinkToClient(old, Bytes(40, (byte)(i + 1))));
            Assert.IsTrue(NodeKit.WaitFor(() => agent.Hub.EventCount >= 3));
            agent.Hub.Pump();   // the agent's pump moved the three frames into the relay's own queue; the relay is pumped separately (NetLogin.Update) and has not been yet
            Assert.AreEqual(3, agent.Gateway.PendingCount, "the frames wait in the relay's queue, addressed to the old connection");
            agent.Gateway.CloseClient(7);                 // the player left
            agent.Gateway.OpenClient(7, "9.9.9.9", false); // the network library gives the next player the same id
            long fresh = WireKeyOf(7);
            Assert.AreNotEqual(old, fresh);
            PumpUntil(() => false, 300);
            Assert.AreEqual(0, toClient.Count(f => f.Key == 7), "a secure frame for one session must never reach another: it would break that session's channel");
            rig.SendTo(link, new LinkToClient(fresh, Bytes(10, 0x77)));
            Assert.IsTrue(PumpUntil(() => toClient.Count == 1), "frames for the NEW connection do arrive");
            Assert.AreEqual(0x77, toClient[0].Value[0]);
        }

        [Test]
        public void GatewayEvents_CarryAPseudonym_NeverAnAccountName_AndEachKindMapsToItsOwn()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            agent.Gateway.OpenClient(2, "2.2.2.2", false);
            long w1 = WireKeyOf(1), w2 = WireKeyOf(2);
            var full = new List<LinkGatewayEvent>();
            agent.Gateway.LinkEvent += full.Add;
            string cid = Ids.New(), tid = Ids.New();
            ILink link = rig.AwaitLiveLink("city-1");
            rig.SendTo(link, new LinkGatewayEvent(w1, LinkGatewayKind.Authenticated, "pseud-1", "", "", "", 0, "", false));
            rig.SendTo(link, new LinkGatewayEvent(w1, LinkGatewayKind.EnterWorld, "pseud-1", cid, "", "", 42, "", false));
            rig.SendTo(link, new LinkGatewayEvent(w2, LinkGatewayKind.Redeemed, "pseud-2", cid, tid, "run:abc", 0, "", false));
            rig.SendTo(link, new LinkGatewayEvent(w1, LinkGatewayKind.LeaveWorld, "", cid, "", "", 0, "", false));
            Assert.IsTrue(PumpUntil(() => events.Count >= 4));
            Assert.AreEqual(GatewayEventKind.Authenticated, events[0].Kind);
            Assert.AreEqual(1L, events[0].ConnKey, "the caller's key");
            Assert.AreEqual("pseud-1", events[0].AccountId, "the pseudonym stands where the in-process event has an account id");
            Assert.AreEqual(GatewayEventKind.EnterWorld, events[1].Kind);
            Assert.AreEqual(cid, events[1].CharacterId);
            Assert.AreEqual(GatewayEventKind.Redeemed, events[2].Kind);
            Assert.AreEqual(2L, events[2].ConnKey);
            Assert.AreEqual(tid, events[2].TransferId);
            Assert.AreEqual(GatewayEventKind.LeaveWorld, events[3].Kind);
            Assert.IsTrue(events.All(e => e.AccountName == ""), "the node never sees an account name");
            Assert.AreEqual(42UL, full[1].GrantId, "the grant id and the run id of a dungeon arrival travel in the hub's own event");
            Assert.AreEqual("run:abc", full[2].RunId);
        }

        [Test]
        public void KickAndClosed_EndTheConnection_AndTheFramesThatFollowAreDropped()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            agent.Gateway.OpenClient(2, "2.2.2.2", false);
            long w1 = WireKeyOf(1), w2 = WireKeyOf(2);
            ILink link = rig.AwaitLiveLink("city-1");
            rig.SendTo(link, new LinkGatewayEvent(w1, LinkGatewayKind.Kick, "", "", "", "", 0, "abuse", false));
            rig.SendTo(link, new LinkGatewayEvent(w2, LinkGatewayKind.Closed, "", "", "", "", 0, "", true));
            Assert.IsTrue(PumpUntil(() => events.Count >= 2));
            Assert.AreEqual(GatewayEventKind.Kick, events[0].Kind);
            Assert.AreEqual("abuse", events[0].Reason);
            Assert.AreEqual(GatewayEventKind.Closed, events[1].Kind);
            Assert.IsTrue(events[1].Abuse);
            Assert.IsFalse(agent.Gateway.IsOpen(1));
            Assert.IsFalse(agent.Gateway.IsOpen(2));
            rig.SendTo(link, new LinkToClient(w1, Bytes(5)));
            PumpUntil(() => false, 200);
            Assert.AreEqual(0, toClient.Count);
            agent.Gateway.OnClientFrame(1, Bytes(5));
            Thread.Sleep(100);
            Assert.AreEqual(0, rig.CountReceived<LinkClientFrame>());
        }

        /// <summary>
        /// Runs a scenario that needs ONE link to stay up from the first message to the last (the hub's messages and the clients they speak of belong to that link): when the link flapped meanwhile (a loaded machine can starve a thread long enough) the scenario means
        /// nothing and is played again on the new link, up to three times. Returns the last attempt's result.
        /// </summary>
        private void OnAStableLink(Func<long, bool> scenario)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                long links = agent.Hub.LinksEstablished;
                bool ok = scenario(1000 + attempt);
                if (agent.Hub.LinksEstablished == links && agent.State == NodeState.Live)
                {
                    Assert.IsTrue(ok);
                    return;
                }
                Assert.IsTrue(NodeKit.WaitFor(() => { agent.Pump(); return agent.State == NodeState.Live; }, 10_000), "the node is back after the flap");
            }
            Assert.Fail("the link flapped in every one of three attempts");
        }

        [Test]
        public void AFrameThatPrecedesAKick_ReachesThePlayerFirst_ThenTheConnectionEnds_TheHubsOrderIsKept()
        {
            OnAStableLink(caller =>
            {
                agent.Gateway.OpenClient(caller, "1.1.1.1", false);
                long w = WireKeyOf(caller);
                var order = new List<string>();
                Action<long, byte[]> onFrame = (k, f) => order.Add("frame");
                Action<GatewayEvent> onEvent = e => order.Add(e.Kind.ToString());
                agent.Gateway.SendToClient += onFrame;
                agent.Gateway.Event += onEvent;
                try
                {
                    ILink link = rig.AwaitLiveLink("city-1");
                    rig.SendTo(link, new LinkToClient(w, Bytes(9)));
                    rig.SendTo(link, new LinkGatewayEvent(w, LinkGatewayKind.Kick, "", "", "", "", 0, "banned", false));
                    if (!NodeKit.WaitFor(() => agent.Hub.EventCount >= 2, 5000))
                        return false;
                    PumpUntil(() => order.Count >= 2, 5000);
                    if (order.Contains("Closed"))
                        return false;   // the link flapped: the relay closed the client itself
                    CollectionAssert.AreEqual(new[] { "frame", "Kick" }, order, "the notice the hub sent before the kick reaches the player before the connection ends (the in-process gateway does the same: it calls out in the order it was told)");
                    Assert.IsFalse(agent.Gateway.IsOpen(caller));
                    return true;
                }
                finally
                {
                    agent.Gateway.SendToClient -= onFrame;
                    agent.Gateway.Event -= onEvent;
                }
            });
        }

        [Test]
        public void FramesAndEventsOfOneConnection_ComeOutInTheOrderTheHubSentThem_WhateverTheMix()
        {
            OnAStableLink(caller =>
            {
                agent.Gateway.OpenClient(caller, "1.1.1.1", false);
                long w = WireKeyOf(caller);
                var order = new List<string>();
                Action<long, byte[]> onFrame = (k, f) => order.Add("frame" + f[0]);
                Action<GatewayEvent> onEvent = e => order.Add(e.Kind.ToString());
                agent.Gateway.SendToClient += onFrame;
                agent.Gateway.Event += onEvent;
                try
                {
                    string cid = Ids.New();
                    ILink link = rig.AwaitLiveLink("city-1");
                    rig.SendTo(link, new LinkToClient(w, new byte[] { 1 }));
                    rig.SendTo(link, new LinkGatewayEvent(w, LinkGatewayKind.Authenticated, "pseud-1", "", "", "", 0, "", false));
                    rig.SendTo(link, new LinkToClient(w, new byte[] { 2 }));
                    rig.SendTo(link, new LinkGatewayEvent(w, LinkGatewayKind.EnterWorld, "pseud-1", cid, "", "", 5, "", false));
                    rig.SendTo(link, new LinkToClient(w, new byte[] { 3 }));
                    rig.SendTo(link, new LinkGatewayEvent(w, LinkGatewayKind.LeaveWorld, "", cid, "", "", 0, "", false));
                    rig.SendTo(link, new LinkToClient(w, new byte[] { 4 }));
                    rig.SendTo(link, new LinkGatewayEvent(w, LinkGatewayKind.Closed, "", "", "", "", 0, "", false));
                    rig.SendTo(link, new LinkToClient(w, new byte[] { 5 }));   // after the close: dropped
                    if (!NodeKit.WaitFor(() => agent.Hub.EventCount >= 9, 5000))
                        return false;
                    PumpUntil(() => order.Count >= 8, 5000);
                    PumpUntil(() => false, 100);
                    if (order.Count > 0 && order[order.Count - 1] == "Closed" && order.Count < 8)
                        return false;   // the link flapped: the relay closed the client itself
                    CollectionAssert.AreEqual(new[] { "frame1", "Authenticated", "frame2", "EnterWorld", "frame3", "LeaveWorld", "frame4", "Closed" }, order);
                    return true;
                }
                finally
                {
                    agent.Gateway.SendToClient -= onFrame;
                    agent.Gateway.Event -= onEvent;
                }
            });
        }

        [Test]
        public void ASubscriberThatThrows_NeverStopsTheOtherSubscribers_OfFramesEventsOrLinkEvents()
        {
            OnAStableLink(caller =>
            {
                agent.Gateway.OpenClient(caller, "1.1.1.1", false);
                long w = WireKeyOf(caller);
                int frames = 0, eventsSeen = 0, linkEvents = 0;
                Action<long, byte[]> bad = (k, f) => throw new InvalidOperationException("first subscriber");
                Action<long, byte[]> good = (k, f) => frames++;
                Action<GatewayEvent> badE = e => throw new InvalidOperationException("first subscriber");
                Action<GatewayEvent> goodE = e => eventsSeen++;
                Action<LinkGatewayEvent> badL = e => throw new InvalidOperationException("first subscriber");
                Action<LinkGatewayEvent> goodL = e => linkEvents++;
                agent.Gateway.SendToClient += bad;
                agent.Gateway.SendToClient += good;
                agent.Gateway.Event += badE;
                agent.Gateway.Event += goodE;
                agent.Gateway.LinkEvent += badL;
                agent.Gateway.LinkEvent += goodL;
                try
                {
                    ILink link = rig.AwaitLiveLink("city-1");
                    rig.SendTo(link, new LinkToClient(w, Bytes(5)));
                    rig.SendTo(link, new LinkGatewayEvent(w, LinkGatewayKind.Authenticated, "pseud-1", "", "", "", 0, "", false));
                    if (!NodeKit.WaitFor(() => agent.Hub.EventCount >= 2, 5000))
                        return false;
                    PumpUntil(() => frames >= 1 && eventsSeen >= 1 && linkEvents >= 1, 5000);
                    if (frames == 0 && eventsSeen == 0)
                        return false;   // the link flapped meanwhile
                    Assert.AreEqual(1, frames, "the second frame subscriber was called although the first threw");
                    Assert.AreEqual(1, eventsSeen, "the second event subscriber was called although the first threw");
                    Assert.AreEqual(1, linkEvents, "the second link-event subscriber was called although the first threw");
                    return true;
                }
                finally
                {
                    agent.Gateway.SendToClient -= bad;
                    agent.Gateway.SendToClient -= good;
                    agent.Gateway.Event -= badE;
                    agent.Gateway.Event -= goodE;
                    agent.Gateway.LinkEvent -= badL;
                    agent.Gateway.LinkEvent -= goodL;
                }
            });
        }

        [Test]
        public void ACityOnlyEvent_SentToADungeon_IsIgnoredAndLogged_ARedeemIsDelivered()
        {
            agent.Dispose();
            agent = Start(rig.Mint("dungeon-1", NodeRole.Dungeon, 1), null);
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            long w = WireKeyOf(1);
            ILink link = rig.AwaitLiveLink("dungeon-1");
            string cid = Ids.New();
            rig.SendTo(link, new LinkGatewayEvent(w, LinkGatewayKind.EnterWorld, "p", cid, "", "", 7, "", false));
            rig.SendTo(link, new LinkGatewayEvent(w, LinkGatewayKind.LeaveWorld, "", cid, "", "", 0, "", false));
            rig.SendTo(link, new LinkGatewayEvent(w, LinkGatewayKind.Redeemed, "p", cid, Ids.New(), "run:x", 0, "", false));
            Assert.IsTrue(PumpUntil(() => events.Count >= 1));
            PumpUntil(() => false, 200);
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(GatewayEventKind.Redeemed, events[0].Kind);
            Assert.IsTrue(log.Contains("city-only gateway event"));
            Assert.IsTrue(log.Contains("Security"));
        }

        [Test]
        public void ASubscriberThatThrowsOnAnEnterEvent_MakesTheNodeAnswerFailed_ThePlayerNeverWaitsForNothing()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            long w = WireKeyOf(1);
            agent.Gateway.Event += e => { if (e.Kind == GatewayEventKind.EnterWorld) throw new InvalidOperationException("boom"); };
            rig.SendTo(rig.AwaitLiveLink("city-1"), new LinkGatewayEvent(w, LinkGatewayKind.EnterWorld, "p", Ids.New(), "", "", 9, "", false));
            Assert.IsTrue(PumpUntil(() => events.Count >= 1));
            Assert.IsTrue(Hub<LinkEnterResult>(m => m.Reason == LinkEnterReason.Failed));
        }

        // ------------------------------------------------------------------ not ready, full, and a lost link
        [Test]
        public void OpenClient_WhenTheLinkIsDown_IsRefusedAtOnce_WithAFixedText()
        {
            rig.Stop();
            Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Degraded, 10_000));
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            Assert.IsFalse(agent.Gateway.IsOpen(1));
            Assert.IsTrue(PumpUntil(() => events.Count >= 1));
            Assert.AreEqual(GatewayEventKind.Kick, events.Last().Kind);
            Assert.AreEqual(1L, events.Last().ConnKey);
            StringAssert.Contains("not ready", events.Last().Reason);
        }

        [Test]
        public void OpenClient_BeyondMaxClients_IsRefused_TheTableIsBounded()
        {
            agent.Dispose();
            agent = Start(rig.Mint("city-2", NodeRole.City, 2), o => o.MaxClients = 3);
            for (int i = 1; i <= 10; i++)
                agent.Gateway.OpenClient(i, "1.1.1.1", false);
            Assert.AreEqual(3, agent.Gateway.ClientCount);
            Assert.IsTrue(PumpUntil(() => events.Count >= 7));
            Assert.AreEqual(7, events.Count(e => e.Kind == GatewayEventKind.Kick && e.Reason.Contains("full")));
        }

        [Test]
        public void WhenTheLinkEnds_EveryClientOfItIsClosedByTheRelay_AndTheNextLinkStartsClean()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            agent.Gateway.OpenClient(2, "2.2.2.2", false);
            long seq = agent.Hub.CurrentLinkSeq;
            rig.KillLiveLinks();
            Assert.IsTrue(PumpUntil(() => events.Count(e => e.Kind == GatewayEventKind.Closed) >= 2));
            Assert.IsTrue(events.Where(e => e.Kind == GatewayEventKind.Closed).All(e => e.ByRelay), "the account session is gone; the connection is not (a player already in the world keeps playing)");
            Assert.AreEqual(0, agent.Gateway.ClientCount);
            Assert.IsTrue(PumpUntil(() => agent.Hub.CurrentLinkSeq > seq && agent.State == NodeState.Live));
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            Assert.AreEqual(3L, WireKeyOf(1), "wire keys continue across links: never reused");
            Assert.IsTrue(Hub<LinkClientOpen>(m => m.ConnKey == 3));
        }

        [Test]
        public void ALateLinkDownEvent_NeverClosesAClientOpenedOnTheNewLink()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);       // link 1
            long seq1 = agent.Hub.CurrentLinkSeq;
            rig.KillLiveLinks();
            // the node reconnects on its own thread while the application has not pumped (a stalled main thread: a scene load)
            Assert.IsTrue(NodeKit.WaitFor(() => agent.Hub.CurrentLinkSeq > seq1, 10_000), "link 2 is up");
            agent.Gateway.OpenClient(2, "2.2.2.2", false);       // a client of link 2
            long wire2 = WireKeyOf(2);
            // the old client tries to speak before the pump has told anybody that its link is gone: its frame must not cross onto link 2
            int framesBefore = rig.CountReceived<LinkClientFrame>();
            agent.Gateway.OnClientFrame(1, Bytes(30));
            PumpUntil(() => events.Any(e => e.Kind == GatewayEventKind.Closed && e.ConnKey == 1));
            Assert.IsTrue(events.Any(e => e.Kind == GatewayEventKind.Closed && e.ConnKey == 1 && e.ByRelay), "the old client is told its session is gone");
            Assert.IsTrue(agent.Gateway.IsOpen(2), "the stale link-down event did not close the client of the newer link");
            Assert.IsFalse(events.Any(e => e.Kind == GatewayEventKind.Closed && e.ConnKey == 2));
            agent.Gateway.OnClientFrame(2, Bytes(31));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkClientFrame>().Any(f => f.ConnKey == wire2)));
            Assert.IsFalse(rig.ReceivedOf<LinkClientFrame>().Skip(framesBefore).Any(f => f.ConnKey == 1), "a frame of a client of an old link never reaches the hub on a new link (the hub would not know the connection)");
        }

        // ------------------------------------------------------------------ what a node can never see, and bounds
        [Test]
        public void TheNodeNeverSeesAccountMaterial_ThePublicKeyItReportsIsTheHubs_AndACopy()
        {
            byte[] key = agent.Gateway.ServerPublicKey;
            CollectionAssert.AreEqual(rig.Identity.Current.Public, key, "clients pin the HUB's key: the node relays their channel");
            key[0] ^= 0xff;
            CollectionAssert.AreEqual(rig.Identity.Current.Public, agent.Gateway.ServerPublicKey, "a copy");
            string canary = "CANARY-" + Ids.New();
            byte[] frame = System.Text.Encoding.ASCII.GetBytes(canary);
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            agent.Gateway.OnClientFrame(1, frame);
            Assert.IsTrue(Hub<LinkClientFrame>(m => true));
            agent.Pump();
            Assert.IsFalse(log.Contains(canary), "client frames never reach a log line");
            Assert.IsFalse(metrics.Names().Any(n => n.Contains(canary)), "nor a metric name");
        }

        [Test]
        public void AFloodOfFramesForAClient_IsBoundedAtTheNode_NothingGrowsWithoutLimit()
        {
            agent.Dispose();
            agent = Start(rig.Mint("city-2", NodeRole.City, 2), o =>
            {
                o.MaxEventMessages = 64;
                o.MaxEventBytes = 1024 * 1024;
            });
            agent.Pump();   // the link-up event is raised: only client frames are counted below
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            long w = WireKeyOf(1);
            ILink link = rig.AwaitLiveLink("city-2");
            int sent = 0;
            for (int i = 0; i < 500; i++)
                if (rig.SendTo(link, new LinkToClient(w, Bytes(ClusterLimits.MaxToClientFrameBytes - 100))))
                    sent++;
            Assert.Greater(sent, 100, "the hub's side of the link took the flood");
            Assert.IsTrue(NodeKit.WaitFor(() => agent.Hub.EventDrops > 0, 10_000), "the event queue is bounded by count and bytes: the excess is dropped and counted");
            Assert.LessOrEqual(agent.Hub.EventCount, 64);
            Assert.AreEqual(NodeState.Live, agent.State, "dropping client frames never costs the link");
            // what is bounded is what the node HOLDS at any moment (frames pass through Pump as fast as it is called), never the total that went by:
            // every frame the hub sent is either delivered or dropped and counted, and the queues never held more than their bound
            int maxEvents = 0, maxPending = 0;
            bool accounted = PumpUntil(() =>
            {
                maxEvents = Math.Max(maxEvents, agent.Hub.EventCount);
                maxPending = Math.Max(maxPending, agent.Gateway.PendingCount);
                return toClient.Count + agent.Hub.EventDrops + agent.Gateway.Dropped == sent;
            }, 20_000);
            Assert.IsTrue(accounted, "sent " + sent + ", delivered " + toClient.Count + ", dropped at the link " + agent.Hub.EventDrops + ", dropped at the gateway " + agent.Gateway.Dropped);
            Assert.LessOrEqual(maxEvents, 64, "the link thread's queue");
            Assert.LessOrEqual(maxPending, 64, "the gateway's queue");
            Assert.Greater(agent.Hub.EventDrops + agent.Gateway.Dropped, 0, "something was dropped (the flood was larger than the queue)");
        }

        [Test]
        public void Dispose_StopsEverything_NoEventsNoNewConnections()
        {
            agent.Gateway.OpenClient(1, "1.1.1.1", false);
            agent.Gateway.Dispose();
            Assert.AreEqual(0, agent.Gateway.ClientCount);
            agent.Gateway.OpenClient(2, "2.2.2.2", false);
            Assert.AreEqual(0, agent.Gateway.ClientCount);
            agent.Gateway.OnClientFrame(1, Bytes(5));
            agent.Gateway.Pump();
            Assert.AreEqual(0, events.Count);
        }
    }
}
#endif
