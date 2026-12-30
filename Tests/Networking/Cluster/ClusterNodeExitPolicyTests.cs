#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GameNet.Cluster;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// <see cref="NodeExitPolicy"/> is ONE pure table: what the process must do on each terminal (or state-changing) event of the hub link. The Unity glue only executes the plan, so every cell of the table is pinned here,
    /// and the three places that speak about the same events (the plan, the connect outcome's exit code, the link's terminal flag) must agree.
    /// </summary>
    [TestFixture]
    public class ClusterNodeExitPolicyTests
    {
        // trigger, exit, exit code, freeze, kick, store+release, accept new players, reconnect, watchdog
        [TestCase(NodeExitTrigger.Fenced, true, ClusterExitCodes.Fenced, true, true, false, false, false, true)]
        [TestCase(NodeExitTrigger.Revoked, true, ClusterExitCodes.Fenced, true, true, false, false, false, true)]
        [TestCase(NodeExitTrigger.DrainRequested, true, ClusterExitCodes.Ok, false, true, true, false, true, true)]
        [TestCase(NodeExitTrigger.MaintenanceRequested, false, ClusterExitCodes.Ok, false, false, false, false, true, false)]
        [TestCase(NodeExitTrigger.HubStopping, false, ClusterExitCodes.Ok, false, false, false, true, true, false)]
        [TestCase(NodeExitTrigger.PinMismatch, true, ClusterExitCodes.HubRefused, true, true, false, false, false, true)]
        [TestCase(NodeExitTrigger.AclMismatch, true, ClusterExitCodes.HubRefused, true, true, false, false, false, true)]
        [TestCase(NodeExitTrigger.ChannelVersionMismatch, true, ClusterExitCodes.HubRefused, true, true, false, false, false, true)]
        [TestCase(NodeExitTrigger.RefusedByHub, true, ClusterExitCodes.HubRefused, true, true, false, false, false, true)]
        [TestCase(NodeExitTrigger.NoPinnedKey, true, ClusterExitCodes.Configuration, true, true, false, false, false, true)]
        [TestCase(NodeExitTrigger.StartupTimeout, true, ClusterExitCodes.HubUnreachable, true, true, false, false, false, true)]
        [TestCase(NodeExitTrigger.InternalFault, true, ClusterExitCodes.HubUnreachable, true, true, false, false, false, true)]
        [TestCase(NodeExitTrigger.None, false, ClusterExitCodes.Ok, false, false, false, true, true, false)]
        public void EveryRowOfTheTable_IsPinned(NodeExitTrigger trigger, bool exit, int code, bool freeze, bool kick, bool store, bool accept, bool reconnect, bool watchdog)
        {
            NodeExitPlan p = NodeExitPolicy.For(trigger);
            Assert.AreEqual(trigger, p.Trigger);
            Assert.AreEqual(exit, p.Exit, "exit");
            Assert.AreEqual(code, p.ExitCode, "exit code");
            Assert.AreEqual(freeze, p.FreezePlayers, "freeze");
            Assert.AreEqual(kick, p.KickPlayers, "kick");
            Assert.AreEqual(store, p.StoreAndRelease, "store and release");
            Assert.AreEqual(accept, p.AcceptNewPlayers, "accept new players");
            Assert.AreEqual(reconnect, p.Reconnect, "reconnect");
            Assert.AreEqual(watchdog, p.Watchdog, "watchdog");
            Assert.IsNotEmpty(p.Reason);
            Assert.IsFalse(string.IsNullOrEmpty(p.ToString()));
        }

        [Test]
        public void EveryTriggerHasARow_NothingFallsThroughToTheDefault()
        {
            foreach (NodeExitTrigger t in Enum.GetValues(typeof(NodeExitTrigger)))
            {
                NodeExitPlan p = NodeExitPolicy.For(t);
                Assert.AreEqual(t, p.Trigger, "the plan names its own trigger (a missing row falls to the default, which names None)");
            }
        }

        [Test]
        public void AFencedOrRevokedNode_StoresNothing_AndNeverReconnects()
        {
            foreach (NodeExitTrigger t in new[] { NodeExitTrigger.Fenced, NodeExitTrigger.Revoked })
            {
                NodeExitPlan p = NodeExitPolicy.For(t);
                Assert.IsTrue(p.FreezePlayers && p.KickPlayers, "freeze and kick");
                Assert.IsFalse(p.StoreAndRelease, "a fenced process holds no leases: every store would cost a timeout and could only be refused");
                Assert.IsFalse(p.Reconnect, "it never registers again in place");
                Assert.IsFalse(p.AcceptNewPlayers);
                Assert.IsTrue(p.Exit && p.Watchdog && p.WatchdogMs > 0, "a hung main thread must not keep a fenced process alive");
            }
        }

        [Test]
        public void TheWatchdogDelays_AreTheDefaults_OrWhatTheCallerGave()
        {
            Assert.AreEqual(NodeExitPolicy.DefaultFenceWatchdogMs, NodeExitPolicy.For(NodeExitTrigger.Fenced).WatchdogMs);
            Assert.AreEqual(NodeExitPolicy.DefaultDrainWatchdogMs, NodeExitPolicy.For(NodeExitTrigger.DrainRequested).WatchdogMs);
            Assert.AreEqual(123, NodeExitPolicy.For(NodeExitTrigger.Revoked, 123, 456).WatchdogMs);
            Assert.AreEqual(456, NodeExitPolicy.For(NodeExitTrigger.DrainRequested, 123, 456).WatchdogMs);
            Assert.AreEqual(0, NodeExitPolicy.For(NodeExitTrigger.HubStopping).WatchdogMs, "a plan that stays has no watchdog");
        }

        [Test]
        public void EveryShutdownReasonOfTheWire_MapsToATrigger()
        {
            Assert.AreEqual(NodeExitTrigger.Fenced, NodeExitPolicy.TriggerFor(ShutdownReason.Fenced));
            Assert.AreEqual(NodeExitTrigger.Revoked, NodeExitPolicy.TriggerFor(ShutdownReason.Revoked));
            Assert.AreEqual(NodeExitTrigger.DrainRequested, NodeExitPolicy.TriggerFor(ShutdownReason.Drain));
            Assert.AreEqual(NodeExitTrigger.MaintenanceRequested, NodeExitPolicy.TriggerFor(ShutdownReason.Maintenance));
            Assert.AreEqual(NodeExitTrigger.HubStopping, NodeExitPolicy.TriggerFor(ShutdownReason.HubStopping));
            foreach (ShutdownReason r in Enum.GetValues(typeof(ShutdownReason)))
                Assert.AreNotEqual(NodeExitTrigger.None, NodeExitPolicy.TriggerFor(r), r + " must not be silently ignored");
            Assert.AreEqual(NodeExitTrigger.None, NodeExitPolicy.TriggerFor((ShutdownReason)99));
        }

        [Test]
        public void ConnectOutcomes_MapToTriggers_RefusalsOnlyCountAfterTheLimit()
        {
            Assert.AreEqual(NodeExitTrigger.Fenced, NodeExitPolicy.TriggerFor(ConnectOutcome.RejectedFenced, default(HandshakeShutdownReason), 0, 0));
            Assert.AreEqual(NodeExitTrigger.Fenced, NodeExitPolicy.TriggerFor(ConnectOutcome.HubShutdown, HandshakeShutdownReason.Fenced, 0, 0));
            Assert.AreEqual(NodeExitTrigger.Revoked, NodeExitPolicy.TriggerFor(ConnectOutcome.HubShutdown, HandshakeShutdownReason.Revoked, 0, 0));
            Assert.AreEqual(NodeExitTrigger.None, NodeExitPolicy.TriggerFor(ConnectOutcome.HubShutdown, HandshakeShutdownReason.HubStopping, 0, 0), "a hub that is stopping is waited for");
            Assert.AreEqual(NodeExitTrigger.None, NodeExitPolicy.TriggerFor(ConnectOutcome.HubShutdown, HandshakeShutdownReason.Drain, 0, 0));
            Assert.AreEqual(NodeExitTrigger.PinMismatch, NodeExitPolicy.TriggerFor(ConnectOutcome.PinMismatch, default(HandshakeShutdownReason), 0, 0));
            Assert.AreEqual(NodeExitTrigger.NoPinnedKey, NodeExitPolicy.TriggerFor(ConnectOutcome.NoPinnedKey, default(HandshakeShutdownReason), 0, 0));
            Assert.AreEqual(NodeExitTrigger.AclMismatch, NodeExitPolicy.TriggerFor(ConnectOutcome.AclMismatch, default(HandshakeShutdownReason), 0, 0));
            Assert.AreEqual(NodeExitTrigger.ChannelVersionMismatch, NodeExitPolicy.TriggerFor(ConnectOutcome.ChannelVersionMismatch, default(HandshakeShutdownReason), 0, 0));
            foreach (ConnectOutcome o in new[] { ConnectOutcome.RejectedVersion, ConnectOutcome.RejectedAuth })
            {
                Assert.AreEqual(NodeExitTrigger.None, NodeExitPolicy.TriggerFor(o, default(HandshakeShutdownReason), 2, 3), o + " below the limit is retried");
                Assert.AreEqual(NodeExitTrigger.RefusedByHub, NodeExitPolicy.TriggerFor(o, default(HandshakeShutdownReason), 3, 3), o + " at the limit ends the process");
                Assert.AreEqual(NodeExitTrigger.None, NodeExitPolicy.TriggerFor(o, default(HandshakeShutdownReason), 1000, 0), o + ": a limit of 0 means never");
            }
            foreach (ConnectOutcome o in new[] { ConnectOutcome.NetworkError, ConnectOutcome.ConnectTimeout, ConnectOutcome.HandshakeTimeout, ConnectOutcome.HubProtocolError, ConnectOutcome.RejectedBusy, ConnectOutcome.RejectedMaintenance, ConnectOutcome.Cancelled, ConnectOutcome.Connected })
                Assert.AreEqual(NodeExitTrigger.None, NodeExitPolicy.TriggerFor(o, default(HandshakeShutdownReason), 100, 1), o + " is retried with the backoff");
        }

        [Test]
        public void TheExitCodeOfAConnectOutcome_AgreesWithThePlansExitCode()
        {
            // ClusterExitCodes.ForConnectOutcome and NodeExitPolicy are two views of the same decision: they must never drift apart
            foreach (ConnectOutcome o in Enum.GetValues(typeof(ConnectOutcome)))
            {
                foreach (HandshakeShutdownReason s in Enum.GetValues(typeof(HandshakeShutdownReason)))
                {
                    int code = ClusterExitCodes.ForConnectOutcome(o, s);
                    NodeExitTrigger trigger = NodeExitPolicy.TriggerFor(o, s, 1, 1);
                    if (code < 0)
                        Assert.AreEqual(NodeExitTrigger.None, trigger, o + "/" + s + ": the node keeps trying");
                    else
                    {
                        Assert.AreNotEqual(NodeExitTrigger.None, trigger, o + "/" + s + ": the node must stop");
                        Assert.AreEqual(code, NodeExitPolicy.For(trigger).ExitCode, o + "/" + s);
                    }
                }
            }
        }

        [Test]
        public void ATriggerThatExitsWithoutReconnecting_EndsTheLinkForGood()
        {
            foreach (NodeExitTrigger t in Enum.GetValues(typeof(NodeExitTrigger)))
            {
                NodeExitPlan p = NodeExitPolicy.For(t);
                Assert.AreEqual(p.Exit && !p.Reconnect, NodeExitPolicy.IsTerminalForLink(t), t + ": the link's terminal flag and the plan must agree (the client goes terminal exactly when the plan says exit and never reconnect)");
            }
        }

        [Test]
        public void TheSupervisorsRestartAdvice_FollowsTheExitCodes()
        {
            Assert.IsTrue(ClusterExitCodes.SupervisorShouldRestart(ClusterExitCodes.Fenced), "a fence is healed by a new process (a new generation)");
            Assert.IsTrue(ClusterExitCodes.SupervisorShouldRestart(ClusterExitCodes.HubUnreachable));
            Assert.IsFalse(ClusterExitCodes.SupervisorShouldRestart(ClusterExitCodes.HubRefused), "a restart loop would only hammer the hub");
            Assert.IsFalse(ClusterExitCodes.SupervisorShouldRestart(ClusterExitCodes.Configuration));
            Assert.IsFalse(ClusterExitCodes.SupervisorShouldRestart(ClusterExitCodes.Ok));
            Assert.AreEqual(ClusterExitCodes.All.Count, ClusterExitCodes.All.Distinct().Count(), "the codes are distinct");
            // every exit the table can ask for is one of the documented codes
            foreach (NodeExitTrigger t in Enum.GetValues(typeof(NodeExitTrigger)))
                CollectionAssert.Contains(ClusterExitCodes.All, NodeExitPolicy.For(t).ExitCode);
        }

        [Test]
        public void ThePolicyIsPure_ManyThreadsGetTheSameAnswers()
        {
            NodeExitTrigger[] all = Enum.GetValues(typeof(NodeExitTrigger)).Cast<NodeExitTrigger>().ToArray();
            var expected = all.Select(t => NodeExitPolicy.For(t).ToString()).ToArray();
            Parallel.For(0, 64, i =>
            {
                for (int k = 0; k < 200; k++)
                    for (int j = 0; j < all.Length; j++)
                        Assert.AreEqual(expected[j], NodeExitPolicy.For(all[j]).ToString());
            });
        }
    }
}
#endif
