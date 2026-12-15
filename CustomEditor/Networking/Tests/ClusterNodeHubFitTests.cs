#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// What the node must do to FIT the real hub core (Tools~/Hub/Src/Core): behaviours that were found by reading what the hub sends and when, then pinned here against the fake hub.
    /// <list type="bullet">
    /// <item><b>Policy.</b> The hub tells a node about maintenance and draining ONLY through <c>Policy</c> (<c>NodeRegistry.SetMaintenance</c> pushes a snapshot to every node that is connected AT THAT MOMENT: "the nodes stop taking logins"), numbers its snapshots from 1 again after a restart (the counter is
    /// memory) and pushes a snapshot to a node that connects only when there is something to tell (<c>PushPolicyIfNeeded</c>). So every new link starts from the default and the hub's push restores what is not default: a node that kept the old numbers would ignore every policy of a restarted
    /// hub, and one that kept the old flags (after a restart, or after a link flap during which the hub lifted a maintenance) would refuse players for ever.</item>
    /// <item><b>Start-up.</b> A new process of a node is told Busy until the hub has PROVEN its predecessor dead (silent for T_dead, at least 50 s): the start-up budget must outlast that.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    public class ClusterNodeHubFitTests
    {
        private NodeHubRig rig;
        private NodeAgent agent;
        private readonly List<NodeAgent> agents = new List<NodeAgent>();

        [SetUp]
        public void SetUp()
        {
            rig = new NodeHubRig();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (NodeAgent a in agents)
                a.Dispose();
            agents.Clear();
            rig.Dispose();
        }

        private NodeAgent Start(Action<NodeOptions> tune = null)
        {
            NodeAgent a = rig.StartAgent(rig.City1(), tune);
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

        private void SendPolicy(ulong seq, bool maintenance, bool draining, params string[] banned)
        {
            Assert.IsTrue(rig.SendTo(rig.AwaitLiveLink("city-1"), new LinkPolicy(seq, maintenance, draining, banned)));
        }

        private bool Accepts(out LinkEnterReason reason) => agent.AcceptsNewPlayers(out reason);

        // ------------------------------------------------------------------ maintenance and draining arrive as a Policy
        [Test]
        public void APolicyWithMaintenance_StopsNewPlayers_AndALaterPolicyLiftsIt()
        {
            Start();
            Assert.IsTrue(Accepts(out LinkEnterReason r0), "a live node takes players");
            Assert.AreEqual(LinkEnterReason.Ok, r0);
            SendPolicy(1, true, false);
            Assert.IsTrue(PumpUntil(() => !Accepts(out _)), "the hub is in maintenance: the node stops taking logins");
            Assert.IsFalse(Accepts(out LinkEnterReason reason));
            Assert.AreEqual(LinkEnterReason.Maintenance, reason);
            SendPolicy(2, false, false);
            Assert.IsTrue(PumpUntil(() => Accepts(out _)), "maintenance is over: a policy is a SNAPSHOT, the next one replaces it");
        }

        [Test]
        public void APolicyThatDrains_StopsNewPlayers_ButItIsNotAnExitOrderAndTheLinkStays()
        {
            Start();
            var requests = new List<NodeShutdownRequest>();
            agent.ShutdownRequested += requests.Add;
            SendPolicy(1, false, true);
            Assert.IsTrue(PumpUntil(() => !Accepts(out _)), "a node the hub drains takes nobody new");
            Assert.IsFalse(Accepts(out LinkEnterReason reason));
            Assert.AreEqual(LinkEnterReason.Maintenance, reason, "the wire has no 'draining' reason: it is the one that means 'not now'");
            Assert.IsNull(agent.ExitPlan, "a policy flag is not the order to flush and exit (that is Shutdown{Drain})");
            Assert.IsEmpty(requests);
            Assert.IsFalse(agent.DrainRequested);
            Assert.AreEqual(NodeState.Live, agent.State);
            SendPolicy(2, false, false);
            Assert.IsTrue(PumpUntil(() => Accepts(out _)));
        }

        [Test]
        public void APolicyThatIsNotNewer_OnTheSameHub_ChangesNothing()
        {
            Start();
            SendPolicy(5, true, false);
            Assert.IsTrue(PumpUntil(() => !Accepts(out _)));
            SendPolicy(5, false, false);   // the same number again
            SendPolicy(4, false, false);   // an older one
            Thread.Sleep(150);
            agent.Pump();
            Assert.IsFalse(Accepts(out _), "a policy with the highest number wins; a replay or an older one is ignored");
        }

        // ------------------------------------------------------------------ a hub that restarts starts its numbers over
        [Test]
        public void AHubThatRestarts_NumbersItsPoliciesFromOneAgain_TheNodeMustApplyThem()
        {
            Start();
            SendPolicy(7, true, false);
            Assert.IsTrue(PumpUntil(() => !Accepts(out _)));
            long linksBefore = agent.Hub.LinksEstablished;
            rig.Restart();
            Assert.IsTrue(PumpUntil(() => agent.Hub.LinksEstablished > linksBefore && agent.State == NodeState.Live, 20_000), "the node came back to the new hub");
            Assert.AreNotEqual("hub-test-1", agent.Hub.LastWelcome.HubInstanceId, "a new instance of the hub");
            // the new hub had nothing to tell (no maintenance, no drain, no ban): the node starts from the defaults again
            Assert.IsTrue(PumpUntil(() => Accepts(out _)), "what the OLD hub said does not outlive it");
            // and its first policy is number 1, lower than the 7 the old hub reached
            SendPolicy(1, true, false);
            Assert.IsTrue(PumpUntil(() => !Accepts(out _)), "a policy numbered 1 from a NEW hub is not stale");
        }

        [Test]
        public void ALinkFlap_StartsFromTheDefaultPolicy_AndWhatTheHubPushesAfterTheWelcomeIsAppliedAgain()
        {
            // The real hub pushes a snapshot to a node that connects only when there is something to tell (NodeRegistry.PushPolicyIfNeeded), numbered by its counter (one counter for all the nodes: the number is higher than any the node saw). The test plays that.
            Start();
            SendPolicy(3, true, false, "pban1");
            Assert.IsTrue(PumpUntil(() => !Accepts(out _) && agent.IsBanned("pban1")));
            var changes = new List<NodePolicy>();
            agent.PolicyChanged += changes.Add;
            long linksBefore = agent.Hub.LinksEstablished;
            rig.KillLinks();
            Assert.IsTrue(PumpUntil(() => agent.Hub.LinksEstablished > linksBefore && agent.State == NodeState.Live, 20_000));
            Assert.IsTrue(PumpUntil(() => Accepts(out _) && !agent.IsBanned("pban1") && agent.Policy == null), "a new link starts from the default: nothing has been said on it");
            Assert.IsTrue(changes.Any(p => p.Seq == 0 && !p.Maintenance && !p.Draining && p.Banned.Count == 0), "the fall back to the default is announced like any other change (number 0)");
            SendPolicy(4, true, false, "pban1");
            Assert.IsTrue(PumpUntil(() => !Accepts(out _) && agent.IsBanned("pban1")), "what is not default is pushed again, and applied");
            Assert.AreEqual(4UL, agent.Policy.Seq);
        }

        [Test]
        public void AMaintenanceThatEndedWhileTheNodeWasAway_IsNotRememberedForEver_TheHubNeverTellsAnOffToANodeThatWasAway()
        {
            // NodeRegistry.SetMaintenance(false) pushes to the nodes that are connected NOW; a node that connects later is told only what is not default, which is nothing. A node that kept its old flags across the link would refuse players for ever (and keep a ban that
            // was lifted).
            Start();
            SendPolicy(3, true, true, "pban1");
            Assert.IsTrue(PumpUntil(() => !Accepts(out _) && agent.IsBanned("pban1")));
            long linksBefore = agent.Hub.LinksEstablished;
            rig.KillLinks();   // the hub lifts everything while the node is away: there is nothing to push to it afterwards
            Assert.IsTrue(PumpUntil(() => agent.Hub.LinksEstablished > linksBefore && agent.State == NodeState.Live, 20_000));
            Assert.IsTrue(PumpUntil(() => Accepts(out _)), "the node takes players again: nothing is in force on this link");
            Assert.IsFalse(agent.IsBanned("pban1"));
            Assert.IsNull(agent.Policy);
        }

        [Test]
        public void TheBansOfAHubThatRestarted_AreForgottenUntilTheNewHubSaysThem()
        {
            Start();
            SendPolicy(2, false, false, "pban9");
            Assert.IsTrue(PumpUntil(() => agent.IsBanned("pban9")));
            long linksBefore = agent.Hub.LinksEstablished;
            rig.Restart();
            Assert.IsTrue(PumpUntil(() => agent.Hub.LinksEstablished > linksBefore && agent.State == NodeState.Live, 20_000));
            Assert.IsTrue(PumpUntil(() => !agent.IsBanned("pban9")), "the list was the old hub's");
            SendPolicy(1, false, false, "pban10");
            Assert.IsTrue(PumpUntil(() => agent.IsBanned("pban10")));
        }

        [Test]
        public void ThePolicyThatIsInForce_IsReadable_WithItsNumber()
        {
            Start();
            Assert.IsNull(agent.Policy, "no policy before the hub says one");
            SendPolicy(9, true, true, "pa", "pb");
            Assert.IsTrue(PumpUntil(() => agent.Policy != null));
            Assert.AreEqual(9UL, agent.Policy.Seq);
            Assert.IsTrue(agent.Policy.Maintenance);
            Assert.IsTrue(agent.Policy.Draining);
            CollectionAssert.AreEquivalent(new[] { "pa", "pb" }, agent.Policy.Banned);
        }

        // ------------------------------------------------------------------ a fence that comes with the close
        [TestCase(ShutdownReason.Fenced)]
        [TestCase(ShutdownReason.Revoked)]
        public void AShutdownThatComesWithTheClose_IsNeverLost_TheNodeStopsInsteadOfReconnecting(ShutdownReason reason)
        {
            // The hub fences a node by a Shutdown and a close right behind it (a link that is closed after its queue drained). The node's reader thread can deliver the message and see the end of the link before the link thread looks at its queue: a node that then
            // threw away what had arrived would reconnect, be welcomed again (the hub's registry says nothing against the same incarnation and generation here) and carry on as if it had not been told. Played over and over, because it is a race.
            for (int i = 0; i < 20; i++)
            {
                using (var local = new NodeHubRig())
                {
                    NodeAgent a = local.StartAgent(local.City1());
                    try
                    {
                        var terminal = new List<NodeTerminalEvent>();
                        a.Terminal += terminal.Add;
                        local.SendShutdownAndClose("city-1", reason);
                        bool stopped = NodeKit.WaitFor(() => { a.Pump(); return terminal.Count > 0; }, 5000);
                        Assert.IsTrue(stopped, "round " + i + ": the node did not stop (state " + a.State + ", links " + a.Hub.LinksEstablished + ")");
                        Assert.AreEqual(NodeState.Fenced, a.State, "round " + i);
                        Assert.AreEqual(1, a.Hub.LinksEstablished, "round " + i + ": it never came back");
                        Assert.AreEqual(1, a.Hub.ConnectAttempts, "round " + i);
                        Assert.AreEqual(reason == ShutdownReason.Fenced ? NodeExitTrigger.Fenced : NodeExitTrigger.Revoked, terminal[0].Trigger);
                    }
                    finally
                    {
                        a.Dispose();
                    }
                }
            }
        }

        [TestCase(ShutdownReason.Fenced)]
        [TestCase(ShutdownReason.Revoked)]
        public void AShutdownThatIsDeliveredTogetherWithTheEndOfTheLink_WhileTheLinkThreadIsBusy_IsStillRead_TheRaceMadeCertain(ShutdownReason reason)
        {
            // The race of the test above, made certain instead of left to luck: the link thread is PARKED (it waits for the lock of the outgoing queue, which this test holds), so it cannot look at its queue while the hub's Shutdown AND the end of the link both
            // arrive and the reader thread has closed the link. When the link thread comes back, the link is already over: what the hub said just before the end must be read all the same, or the node would reconnect and carry on as if it was not fenced.
            System.Reflection.FieldInfo outGateField = typeof(HubClient).GetField("outGate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            System.Reflection.FieldInfo linkField = typeof(HubClient).GetField("currentLink", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.IsNotNull(outGateField, "the test needs the lock of the outgoing queue of HubClient (renamed? update the test)");
            Assert.IsNotNull(linkField, "the test needs the current link of HubClient (renamed? update the test)");
            NodeAgent a = rig.StartAgent(rig.City1());
            agents.Add(a);
            var terminal = new List<NodeTerminalEvent>();
            a.Terminal += terminal.Add;
            object gate = outGateField.GetValue(a.Hub);
            var nodeEnd = (ILink)linkField.GetValue(a.Hub);
            Assert.IsNotNull(nodeEnd, "the node has a link");
            long linksBefore = a.Hub.LinksEstablished;
            Monitor.Enter(gate);
            try
            {
                Thread.Sleep(200);   // far longer than a tick: the link thread has come round to its next look at the outgoing queue and waits for the lock
                rig.SendShutdownAndClose("city-1", reason);
                Assert.IsTrue(NodeKit.WaitFor(() => !nodeEnd.IsOpen, 10_000), "the node's reader thread saw the end of the link while the link thread was parked");
                Assert.AreEqual(0, terminal.Count, "nothing has been raised: nobody could have looked at the Shutdown yet");
            }
            finally
            {
                Monitor.Exit(gate);
            }
            Assert.IsTrue(NodeKit.WaitFor(() => { a.Pump(); return terminal.Count > 0; }, 10_000), "the Shutdown that came with the end of the link was lost: the node did not stop (state " + a.State + ", links " + a.Hub.LinksEstablished + ")");
            Assert.AreEqual(NodeState.Fenced, a.State);
            Assert.AreEqual(reason == ShutdownReason.Fenced ? NodeExitTrigger.Fenced : NodeExitTrigger.Revoked, terminal[0].Trigger);
            Assert.AreEqual(linksBefore, a.Hub.LinksEstablished, "it never came back");
        }

        // ------------------------------------------------------------------ a hub that stops talking
        [Test]
        public void AHubThatGoesSilent_IsGivenUpOn_ByTheIdleLimitDerivedFromTheAnnouncedHeartbeat_AndTheNodeReconnects()
        {
            // 0 on a node means "3 x the heartbeat the Welcome announced" (500 ms in this rig = 1.5 s): a hub that is connected but says nothing (hung, or its link thread stuck) is detected, whatever the TCP connection says
            Start(o => o.Transport.IdleTimeoutMs = 0);
            var changes = new List<NodeLinkChange>();
            agent.LinkChanged += changes.Add;
            long before = agent.Hub.LinksEstablished;
            rig.AnswerHeartbeats = false;
            long start = MonotonicClock.NowMs();
            Assert.IsTrue(PumpUntil(() => changes.Any(c => !c.Up && c.CloseReason == LinkCloseReason.IdleTimeout), 12_000), "a silent hub is an idle link: it is closed");
            Assert.Less(MonotonicClock.NowMs() - start, 11_000, "within a few announced heartbeats, not the explicit 60 s of the other rig tests");
            rig.AnswerHeartbeats = true;
            Assert.IsTrue(PumpUntil(() => agent.Hub.LinksEstablished > before && agent.State == NodeState.Live, 20_000), "and it comes back: an idle hub is not terminal");
            Assert.IsFalse(agent.Hub.IsTerminal);
        }

        // ------------------------------------------------------------------ the clock the session layer shares
        [Test]
        public void TheAgentsClock_IsTheOneItWasGiven_SoTheSessionLayerCanShareIt()
        {
            var manual = new ManualMonotonicClock(5_000);
            NodeAgent a = rig.StartAgent(rig.City1(), null, manual);
            agents.Add(a);
            Assert.AreSame(manual, a.Clock);
            using (var other = new NodeAgent(rig.NodeOptionsFor(rig.Mint("city-2", NodeRole.City, 2))))
                Assert.AreSame(StopwatchMonotonicClock.Instance, other.Clock, "by default the process-wide stopwatch clock");
        }

        // ------------------------------------------------------------------ a restarted process waits for its predecessor to be proven dead
        [Test]
        public void TheDefaultStartupBudget_OutlastsTheTimeTheHubNeedsToProveAnOldProcessDead()
        {
            var timing = new ClusterTiming();
            var options = new NodeOptions();
            long needed = timing.MinDeadMs + timing.HubStartMs + timing.AuthMs + 2L * timing.ReconnectCapMs;
            Assert.GreaterOrEqual(options.StartupBudgetMs, needed,
                "a restarted process is told Busy until T_dead (at least " + timing.MinDeadMs + " ms, counted from the hub's own start when the hub restarted too) has passed: a budget shorter than " + needed + " ms would end it with 'hub unreachable' while the hub is merely waiting");
        }
    }
}
#endif
