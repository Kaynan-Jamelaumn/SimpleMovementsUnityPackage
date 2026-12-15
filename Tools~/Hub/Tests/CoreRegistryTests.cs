using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// Registering nodes (spec D4, I, DESIGN2 3.3): generations, resume after a flap, the proof of death, fencing, the operator's fence, liveness states, policy, the hub's own stop and restart. Real sockets, a real database, the real secure transport.
    /// </summary>
    [TestFixture]
    public class CoreRegistryTests
    {
        [Test]
        public void ANewNode_IsRegistered_WithAGeneration_AndTheWelcomeCarriesOnlyDurations()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode n = rig.Node("city-1");
                ConnectResult r = n.Connect();
                Assert.IsTrue(r.Connected, r.Outcome + " " + r.Detail);
                Welcome w = n.Welcome;
                ClusterTiming t = rig.Core.Context.Timing;
                Assert.AreEqual(1UL, w.Generation);
                Assert.IsFalse(w.Resumed);
                Assert.AreEqual((uint)t.LeaseMs, w.TLeaseMs);
                Assert.AreEqual((uint)t.RenewMs, w.TRenewMs);
                Assert.AreEqual((uint)t.HeartbeatMs, w.THbMs);
                Assert.AreEqual((uint)t.RpcMs, w.TRpcMs, "durations, never a moment");
                Assert.AreEqual(rig.Core.HubInstanceId, w.HubInstanceId);
                Assert.AreEqual((uint)LinkAcl.Version, w.AclVersion);
                Assert.AreEqual((uint)ClusterLimits.MaxMessageBytes, w.MaxMessageBytes);
                Assert.AreEqual(0UL, w.AckedUpTo, "a new process has no results");
                Assert.AreNotEqual(0UL, w.NodeSessionId);
                HostInfo host = rig.RawDb.GetHost("city-1");
                Assert.AreEqual(1, host.Generation);
                Assert.AreEqual(n.Incarnation, host.Incarnation);
                rig.WaitGate("city-1");
                NodeInfo info = rig.Core.Registry.Snapshot().Single(x => x.NodeId == "city-1");
                Assert.AreEqual(NodeLiveness.Live, info.State);
                Assert.IsTrue(info.Connected);
                Assert.IsTrue(info.ReportAccepted);
                Assert.IsTrue(info.Placeable);
                Assert.AreEqual(LinkRole.City, info.Role);
                Assert.AreEqual("127.0.0.1", info.AdvertiseHost, "where the node lives is the allow-list's word");
                Assert.AreEqual(7001, info.AdvertisePort);
                Assert.IsTrue(Wait.Until(() => rig.Metrics.GaugeValue("sm_hub_nodes{state=\"live\"}") == 1), "node states are a metric");
            }
        }

        [Test]
        public void ALinkFlapOfTheSameProcess_IsResumed_WithTheSameGeneration_AndANewNodeSessionId()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode n = rig.ConnectedNode("city-1");
                ulong generation = n.Welcome.Generation;
                ulong firstSession = n.Welcome.NodeSessionId;
                n.Disconnect();
                Assert.IsTrue(Wait.Until(() => rig.Session("city-1") == null));
                ConnectResult r = n.Connect();
                Assert.IsTrue(r.Connected, r.Outcome.ToString());
                Assert.IsTrue(n.Welcome.Resumed);
                Assert.AreEqual(generation, n.Welcome.Generation);
                Assert.AreNotEqual(firstSession, n.Welcome.NodeSessionId);
                Assert.AreEqual(1, rig.RawDb.GetHost("city-1").Generation, "nothing was voided");
            }
        }

        [Test]
        public void ANewProcessWhileThePreviousOneIsLive_IsToldBusy_AndNeverEvictsIt()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode a = rig.ConnectedNode("city-1");
                TestNode b = rig.Node("city-1"); // another process: a new incarnation, generation 0
                ConnectResult r = b.Connect();
                Assert.AreEqual(ConnectOutcome.RejectedBusy, r.Outcome, "an unproven death never bumps a generation");
                Thread.Sleep(150);
                Assert.IsTrue(a.IsConnected, "a newcomer that would be refused must not knock the live link off");
                Assert.IsNotNull(rig.Session("city-1"));
                Assert.AreEqual(1, rig.RawDb.GetHost("city-1").Generation);
                Assert.AreEqual(a.Incarnation, rig.RawDb.GetHost("city-1").Incarnation);
                Assert.GreaterOrEqual(rig.Core.Registry.BusyRefusals, 1);
                Assert.GreaterOrEqual(rig.Metrics.Counter_("sm_hub_node_rejected_total{reason=\"busy\"}"), 1);
            }
        }

        [Test]
        public void ANewProcess_IsAdmitted_WithAHigherGeneration_OnlyAfterTheOldOneWasSilentForTDead_AndTheOldLeasesAreVoid()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { VirtualTime = true }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord ch = rig.NewCharacter(acct);
                rig.Enter(a, acct, ch);
                a.Disconnect();
                Assert.IsTrue(Wait.Until(() => rig.Session("city-1") == null));
                TestNode b = rig.Node("city-1");
                long deadMs = rig.Core.Context.Timing.DeadMs;
                rig.Advance(deadMs - 1);
                Assert.AreEqual(ConnectOutcome.RejectedBusy, b.Connect().Outcome, "T_dead - 1 ms of silence is not proof of death");
                Assert.AreEqual(1, rig.RawDb.GetHost("city-1").Generation);
                rig.Advance(2);
                ConnectResult ok = b.Connect();
                Assert.IsTrue(ok.Connected, ok.Outcome.ToString());
                Assert.AreEqual(2UL, b.Welcome.Generation);
                Assert.IsFalse(b.Welcome.Resumed);
                Assert.AreEqual(b.Incarnation, rig.RawDb.GetHost("city-1").Incarnation);
                // the first process's lease (generation 1) is void: anybody may take the character, and is told what it voided
                DbResult<LeaseGrant> taken = rig.RawDb.AcquireLease(ch.Id, acct.Id, new HostRef("other-1", 1, "city"), rig.Clock.NowMs, 45_000);
                Assert.IsTrue(taken.IsOk, taken.ToString());
                Assert.IsNotNull(taken.Value.VoidedLease);
            }
        }

        [Test]
        public void AFencedProcess_IsRefusedTerminally_AndNeverEvictsTheLiveLink()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode a = rig.ConnectedNode("city-1");
                TestNode zombie = rig.Node("city-1"); // another incarnation that claims the generation the live one holds
                ConnectResult r = zombie.Connect(claimedGeneration: 1);
                Assert.AreEqual(ConnectOutcome.RejectedFenced, r.Outcome);
                Assert.IsTrue(r.Terminal, "a fenced process must exit, never retry");
                TestNode ahead = rig.Node("city-1", incarnation: a.Incarnation); // the right process claiming a generation nobody gave it
                Assert.AreEqual(ConnectOutcome.RejectedFenced, ahead.Connect(claimedGeneration: 99).Outcome);
                Thread.Sleep(150);
                Assert.IsTrue(a.IsConnected);
                Assert.GreaterOrEqual(rig.Metrics.Counter_("sm_hub_node_rejected_total{reason=\"fenced\"}"), 2);
                Assert.AreEqual(1, rig.RawDb.GetHost("city-1").Generation);
                // and once the live link is gone the same zombie is refused by the registration itself, with an alarm
                a.Disconnect();
                Assert.IsTrue(Wait.Until(() => rig.Session("city-1") == null));
                TestNode zombie2 = rig.Node("city-1");
                Assert.AreEqual(ConnectOutcome.RejectedFenced, zombie2.Connect(claimedGeneration: 1).Outcome);
                Assert.GreaterOrEqual(rig.Metrics.Counter_("sm_hub_alarms_total{kind=\"fenced_registration\"}"), 1);
                Assert.GreaterOrEqual(rig.Core.Registry.FencedRefusals, 3);
            }
        }

        [Test]
        public void AnOperatorsFence_TellsTheLiveNodeToExit_AndTheNextProcessMayRegisterAtOnce()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode a = rig.ConnectedNode("city-1");
                long fenced = rig.RawDb.FenceHost("city-1", rig.Clock.NowMs, "operator");
                rig.Core.Registry.NodeFenced("city-1");
                LinkShutdown stop = a.Wait<LinkShutdown>();
                Assert.IsNotNull(stop);
                Assert.AreEqual(ShutdownReason.Fenced, stop.Reason);
                Assert.IsTrue(a.WaitClosed(), "and the link closes");
                TestNode b = rig.Node("city-1");
                ConnectResult r = b.Connect();
                Assert.IsTrue(r.Connected, "the operator proved the death: no waiting for T_dead (" + r.Outcome + ")");
                Assert.Greater(b.Welcome.Generation, (ulong)fenced - 1);
            }
        }

        [Test]
        public void ALiveLinkWhoseGenerationIsNoLongerTheDatabases_IsToldToExit_ByTheFenceCheck()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { AutoHousekeeping = false }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                rig.RawDb.FenceHost("city-1", rig.Clock.NowMs, "operator"); // nobody told the registry
                rig.Core.RunHousekeepingOnce();
                LinkShutdown stop = a.Wait<LinkShutdown>();
                Assert.IsNotNull(stop, "the database's generation moved: the node must exit");
                Assert.AreEqual(ShutdownReason.Fenced, stop.Reason);
                Assert.GreaterOrEqual(rig.Metrics.Counter_("sm_hub_alarms_total{kind=\"fenced_link\"}"), 1);
            }
        }

        [Test]
        public void Liveness_LiveThenSuspectThenDead_AMessageRevivesIt_AndDeadAloneNeverBumpsOrKills()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { VirtualTime = true, AutoHousekeeping = false }))
            {
                TestNode n = rig.ConnectedNode("city-1");
                ClusterTiming t = rig.Core.Context.Timing;
                Assert.AreEqual(NodeLiveness.Live, rig.Core.Registry.LivenessOf("city-1"));
                rig.Advance(t.SuspectMs - 1);
                Assert.AreEqual(NodeLiveness.Live, rig.Core.Registry.LivenessOf("city-1"), "3 x T_hb - 1 ms");
                rig.Advance(2);
                Assert.AreEqual(NodeLiveness.Suspect, rig.Core.Registry.LivenessOf("city-1"), "silent for 3 x T_hb");
                Assert.IsFalse(rig.Session("city-1").Placeable, "a suspect node is not placed on");
                Assert.IsNull(rig.Core.Registry.PickPlaceable(LinkRole.City));
                Assert.AreEqual(1, rig.Metrics.GaugeValue("sm_hub_nodes{state=\"suspect\"}"));
                n.SendHeartbeat(1);
                Assert.IsTrue(Wait.Until(() => rig.Core.Registry.LivenessOf("city-1") == NodeLiveness.Live), "any valid message is a proof of life");
                Assert.IsTrue(rig.Session("city-1").Placeable);
                rig.Advance(t.DeadMs);
                Assert.AreEqual(NodeLiveness.Dead, rig.Core.Registry.LivenessOf("city-1"));
                Assert.AreEqual(1, rig.Metrics.GaugeValue("sm_hub_nodes{state=\"dead\"}"));
                Assert.IsNotNull(rig.Session("city-1"), "dead is a classification: nothing was killed");
                Assert.IsTrue(n.IsConnected);
                Assert.AreEqual(1, rig.RawDb.GetHost("city-1").Generation, "and no generation was bumped");
                n.SendHeartbeat(2);
                Assert.IsTrue(Wait.Until(() => rig.Core.Registry.LivenessOf("city-1") == NodeLiveness.Live), "a message revives it");
                Assert.IsNull(rig.Core.Registry.LivenessOf("never-heard-of"));
            }
        }

        [Test]
        public void ANodeWithNoLink_IsSuspectAtOnce_AndDeadAfterTDead()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { VirtualTime = true, AutoHousekeeping = false }))
            {
                TestNode n = rig.ConnectedNode("city-1");
                n.Disconnect();
                Assert.IsTrue(Wait.Until(() => rig.Session("city-1") == null));
                Assert.AreEqual(NodeLiveness.Suspect, rig.Core.Registry.LivenessOf("city-1"), "no link: the hub stops placing, nothing else");
                rig.Advance(rig.Core.Context.Timing.DeadMs);
                Assert.AreEqual(NodeLiveness.Dead, rig.Core.Registry.LivenessOf("city-1"));
            }
        }

        [Test]
        public void MaintenanceAndDrain_AreSentToTheNodes_AsASnapshotWithIncreasingSequenceNumbers()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode a = rig.ConnectedNode("city-1");
                rig.Core.Registry.SetMaintenance(true);
                LinkPolicy m = a.Wait<LinkPolicy>(p => p.Maintenance);
                Assert.IsNotNull(m);
                Assert.IsFalse(m.Draining);
                Assert.IsTrue(rig.Core.Registry.SetDraining("city-1", true));
                LinkPolicy d = a.Wait<LinkPolicy>(p => p.Draining);
                Assert.IsTrue(d.Maintenance, "a snapshot: everything that holds, in every message");
                Assert.Greater(d.Seq, m.Seq);
                Assert.IsFalse(rig.Session("city-1").Placeable, "a draining node is not placed on");
                string ban1 = new string('a', 32), ban2 = new string('b', 32);
                Assert.IsTrue(rig.Core.Registry.PushPolicy("city-1", new[] { ban1, ban2 }));
                LinkPolicy b = a.Wait<LinkPolicy>(p => p.Banned.Count == 2);
                CollectionAssert.AreEquivalent(new[] { ban1, ban2 }, b.Banned);
                Assert.IsTrue(rig.Core.Registry.PushPolicy("city-1"));
                LinkPolicy again = a.Wait<LinkPolicy>(p => p.Seq > b.Seq);
                Assert.IsNotNull(again);
                Assert.AreEqual(2, again.Banned.Count, "no list given: the last one stands");
                Assert.IsFalse(rig.Core.Registry.PushPolicy("city-1", new[] { ban1, ban1 }), "a list that is not acceptable is refused");
                Assert.IsFalse(rig.Core.Registry.PushPolicy("city-1", Enumerable.Range(0, ClusterLimits.MaxBannedPseudonyms + 1).Select(i => i.ToString("x32")).ToList()));
                Assert.IsFalse(rig.Core.Registry.PushPolicy("nobody"));
                // a node that connects while the policy is not the default hears it at once
                TestNode late = rig.ConnectedNode("city-2");
                Assert.IsNotNull(late.Wait<LinkPolicy>(p => p.Maintenance), "a node that connects during maintenance learns it");
            }
        }

        [Test]
        public void WhileTheHubDoesNotAcceptNodes_ANewNodeIsToldMaintenance()
        {
            using (HubRig rig = HubRig.Start())
            {
                rig.Core.Registry.AcceptingNodes = false;
                Assert.AreEqual(ConnectOutcome.RejectedMaintenance, rig.Node("city-1").Connect().Outcome);
                rig.Core.Registry.AcceptingNodes = true;
                Assert.IsTrue(rig.Node("city-1").Connect().Connected);
            }
        }

        [Test]
        public void ARevokedNode_LosesItsLink_AndCannotComeBack()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode a = rig.ConnectedNode("city-1");
                string revoked = HubRig.DefaultAllow.Replace("node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1", "node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1 revoked");
                Assert.IsTrue(rig.Allow.TryLoadText(revoked, out _));
                a.SendHeartbeat(1); // the hub checks on every heartbeat (the transport on every record)
                Assert.IsTrue(a.WaitClosed(), "an operator cuts a node off within a heartbeat");
                Assert.IsTrue(Wait.Until(() => rig.Metrics.Counter_("sm_hub_link_closed_total{reason=\"revoked\"}") >= 1), "the hub counted the close by its reason (a moment after the node saw it)");
                TestNode again = rig.Node("city-1", incarnation: a.Incarnation);
                Assert.AreEqual(ConnectOutcome.RejectedAuth, again.Connect(claimedGeneration: 1).Outcome);
            }
        }

        [Test]
        public void WhenTheHubStops_EveryNodeIsToldToKeepItsStateAndReconnect_NotToExit()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode a = rig.ConnectedNode("city-1");
                TestNode d = rig.ConnectedNode("dungeon-1");
                rig.Core.Dispose();
                foreach (TestNode n in new[] { a, d })
                {
                    LinkShutdown stop = n.Wait<LinkShutdown>();
                    Assert.IsNotNull(stop, n.NodeId + " must hear that the hub is stopping");
                    Assert.AreEqual(ShutdownReason.HubStopping, stop.Reason, "keep your state and reconnect: do NOT exit");
                    Assert.IsTrue(n.WaitClosed());
                }
            }
        }

        [Test]
        public void ARestartedHub_IsInvisibleToTheNode_SameGeneration_SameLease_NoMemoryOfOldRequests()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode n = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord ch = rig.NewCharacter(acct);
                LinkGrant grant = rig.Enter(n, acct, ch);
                long epoch = grant.Character.Epoch;
                ulong askedBefore = n.Request(new RpcRenewLease(TestNode.TokenOf(grant)));
                Assert.IsNotNull(n.WaitResponse(askedBefore));
                string oldInstance = n.Welcome.HubInstanceId;

                rig.RestartHub();
                Assert.IsTrue(Wait.Until(() => !n.IsConnected));
                ConnectResult r = n.Connect();
                Assert.IsTrue(r.Connected, r.Outcome.ToString());
                Assert.IsTrue(n.Welcome.Resumed, "the same process: nothing changed for it");
                Assert.AreEqual(1UL, n.Welcome.Generation, "no generation bump");
                Assert.AreNotEqual(oldInstance, n.Welcome.HubInstanceId);
                rig.WaitGate("city-1");
                CharacterRecord stored = rig.RawDb.GetCharacter(ch.Id);
                Assert.AreEqual(epoch, stored.Epoch, "no lease was voided");
                Assert.AreEqual(LeaseState.Active, stored.Lease.State);
                // the old token still writes
                LinkResponse save = n.Call(new RpcSave(TestNode.TokenOf(grant), grant.Character.Version, TestNode.Set("n-after-restart", TestNode.Sec("profile", "{\"after\":1}"))));
                Assert.AreEqual(DbStatus.Ok, save.Status, TestNode.Describe(save));
                // the new hub has no memory of the old requests: it says so, and does not pretend
                LinkResolved unknown = n.ResolveAndWait(askedBefore, RpcOp.RenewLease);
                Assert.AreEqual(ResolveState.Unknown, unknown.State, "Unknown = no memory: the node must READ before it repeats anything");
                LinkResolved neverSeen = n.ResolveAndWait(9999, RpcOp.Save);
                Assert.AreEqual(ResolveState.Unknown, neverSeen.State);
                Assert.IsFalse(rig.Core.Registry.IsFrozen("city-1"));
            }
        }

        [Test]
        public void ANewProcessOnARestartedHub_HasACompleteHistory_SoAnUnseenIdIsNotExecuted()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { VirtualTime = true }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                a.Disconnect();
                rig.RestartHub();
                rig.Advance(rig.Core.Context.Timing.DeadMs + 1); // a restarted hub counts silence from its own start
                TestNode b = rig.Node("city-1");
                Assert.IsTrue(b.Connect().Connected);
                Assert.IsFalse(b.Welcome.Resumed);
                rig.WaitGate("city-1");
                LinkResolved r = b.ResolveAndWait(5, RpcOp.Save);
                Assert.AreEqual(ResolveState.NotExecuted, r.State, "this hub has seen everything this process ever sent");
            }
        }

        [Test]
        public void ABigReport_OvertakenByAControlMessage_DoesNotLetTheRequestRunBeforeTheReportIsIn()
        {
            bool sawReportAccepted = false;
            bool calledBeforeReport = false;
            HubRig holder = null;
            using (HubRig rig = HubRig.Start(new HubRigOptions
            {
                WrapDb = db =>
                {
                    var t = new TestDatabase(db);
                    t.Hook = m =>
                    {
                        if (m != "RenewLease")
                            return;
                        NodeSession s = holder?.Core.Registry.GetSession("city-1");
                        if (s == null || !s.ReportAccepted)
                            calledBeforeReport = true;
                        else
                            sawReportAccepted = true;
                    };
                    return t;
                },
            }))
            {
                holder = rig;
                TestNode n = rig.Node("city-1");
                Assert.IsTrue(n.Connect(sendReport: false).Connected);
                // a report of 600 sessions is far above one record: it travels chunked, in a lower class than a RenewLease, which may overtake it
                var sessions = Enumerable.Range(1, 600).Select(i => new LinkSessionInfo(i, i.ToString("x32"), LinkSessionState.Active, 1)).ToList();
                n.SendReport(sessions);
                ulong id = n.Request(new RpcRenewLease(new LinkToken(new string('f', 32), "city", 1)));
                Assert.IsNotNull(n.WaitResponse(id));
                Assert.IsTrue(sawReportAccepted, "the request ran after the report was accepted");
                Assert.IsFalse(calledBeforeReport, "and never before it");
                Assert.IsTrue(Wait.Until(() => rig.Services.Reports.Count == 1));
                Assert.AreEqual(600, rig.Services.Reports.First().Sessions.Count, "the reconciler got the complete report");
            }
        }
    }
}
