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
    /// <summary>The link lifecycle of the node against a real hub transport: connect, authenticate, Welcome, resume, reconnect, the refusal kinds, fencing, pinning, and the rule that the application only ever hears from Pump().</summary>
    [TestFixture]
    public class ClusterNodeLifecycleTests
    {
        private NodeHubRig rig;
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

        private NodeAgent Start(NodeCredentials creds, Action<NodeOptions> tune = null, bool wait = true)
        {
            NodeAgent a = rig.StartAgent(creds, tune, null, wait);
            agents.Add(a);
            return a;
        }

        private static bool PumpUntil(NodeAgent a, Func<bool> condition, int ms = 10_000)
        {
            long end = MonotonicClock.NowMs() + ms;
            while (MonotonicClock.NowMs() < end)
            {
                a.Pump();
                if (condition())
                    return true;
                Thread.Sleep(2);
            }
            a.Pump();
            return condition();
        }

        // ------------------------------------------------------------------ connect, Welcome, report, heartbeat
        [Test]
        public void Connect_AuthenticatesAndGetsAWelcome_TheIdentityIsTheHubs()
        {
            NodeAgent a = Start(rig.City1(), wait: false);
            Assert.IsNull(a.Identity, "no identity before the first Welcome");
            Assert.IsTrue(a.WaitForWelcome(10_000));
            Assert.AreEqual(NodeState.Live, a.State);
            Assert.IsNotNull(a.Identity);
            Assert.AreEqual("city-1", a.Identity.ServerId);
            Assert.AreEqual(1, a.Identity.Generation);
            Assert.AreEqual(a.IncarnationId, a.Identity.Incarnation);
            Assert.IsTrue(NodeIds.IsIncarnation(a.IncarnationId));
            Assert.AreEqual(1, a.Hub.LinksEstablished);
            Assert.AreEqual("hub-test-1", a.Hub.LastWelcome.HubInstanceId);
        }

        [Test]
        public void AfterTheWelcomeTheNodeSendsItsReportFirst_ThenHeartbeatsWithAckedUpToAndLoad()
        {
            NodeAgent a = Start(rig.City1());
            a.SetSnapshot(new NodeSnapshot(null, null, new LinkCapacity(32, 0), new NodeLoad(7, 0, 12, 3)));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.CountReceived<LinkNodeReport>() >= 1));
            IReadOnlyList<ClusterMessage> first = rig.ReceivedCopy();
            Assert.IsInstanceOf<LinkNodeReport>(first[0], "the node report is the first message of a link");
            var report = (LinkNodeReport)first[0];
            Assert.AreEqual(a.IncarnationId, report.IncarnationId);
            Assert.AreEqual(1, report.Generation);
            Assert.IsTrue(NodeKit.WaitFor(() => rig.CountReceived<LinkHeartbeat>() >= 3, 8000));
            IReadOnlyList<LinkHeartbeat> hbs = rig.ReceivedOf<LinkHeartbeat>();
            for (int i = 0; i < hbs.Count; i++)
                Assert.AreEqual((ulong)(i + 1), hbs[i].Seq, "heartbeat sequence counts from 1 on a link");
            Assert.IsTrue(hbs.Skip(1).Any(h => h.Load.Players == 7 && h.Load.TickMsP99 == 12 && h.Load.QueueDepth == 3), "the load set by the application travels in the heartbeat");
        }

        [Test]
        public void PersistenceOptions_FollowTheAnnouncedTiming()
        {
            NodeAgent a = Start(rig.City1());
            PersistenceOptions p = a.CreatePersistenceOptions();
            Assert.AreEqual(45_000, p.LeaseTtlMs);
            Assert.AreEqual(15_000, p.RenewIntervalMs);
            Assert.AreEqual(36_000, p.FreezeThresholdMs, "T_freeze = 0.8 x T_lease");
            Assert.AreEqual(36_000, a.FreezeMs);
            Assert.IsEmpty(p.Validate());
            ClusterTiming t = a.Timing;
            Assert.AreEqual(300, t.RpcMs, "the announced T_rpc replaced the default");
            Assert.AreEqual(500, t.HeartbeatMs);
        }

        // ------------------------------------------------------------------ resume vs new generation
        [Test]
        public void ALinkFlap_KeepsTheGeneration_AndIsResumed()
        {
            NodeAgent a = Start(rig.City1());
            var changes = new List<NodeLinkChange>();
            a.LinkChanged += changes.Add;
            rig.KillLiveLinks();
            // the first link's own "up" event may still be waiting for the pump: wait for the SECOND up
            Assert.IsTrue(PumpUntil(a, () => changes.Count(c => c.Up) >= 2 && changes.Count(c => !c.Up) >= 1), "up, down, up");
            NodeLinkChange up = changes.Last(c => c.Up);
            NodeLinkChange down = changes.First(c => !c.Up);
            Assert.IsTrue(up.Resumed);
            Assert.AreEqual(1UL, up.Generation);
            Assert.AreNotEqual(down.NodeSessionId, up.NodeSessionId, "a flap gets a new node session id");
            Assert.Greater(up.LinkSeq, down.LinkSeq, "the node-local link sequence never repeats");
            Assert.AreEqual(1, a.Identity.Generation);
            Assert.AreEqual(NodeState.Live, a.State);
            Assert.IsTrue(NodeKit.WaitFor(() => rig.CountReceived<LinkNodeReport>() >= 2), "a report after every Welcome");
        }

        [Test]
        public void ANodeThatRestarts_GetsANewGeneration_AndTheOldProcessIsFenced()
        {
            NodeAgent first = Start(rig.City1());
            Assert.AreEqual(1, first.Identity.Generation);
            // the second process of the same node id: claimed 0 = a new generation, the first one's incarnation is void
            NodeAgent second = Start(rig.City1());
            Assert.AreEqual(2, second.Identity.Generation);
            Assert.AreNotEqual(first.IncarnationId, second.IncarnationId);
            // the first process reconnects (its link was superseded) with its old claim: FENCED, terminal
            var fenced = new List<NodeTerminalEvent>();
            first.Fenced += fenced.Add;
            Assert.IsTrue(PumpUntil(first, () => fenced.Count > 0, 15_000), "the zombie is fenced");
            Assert.AreEqual(NodeState.Fenced, first.State);
            Assert.AreEqual(NodeExitTrigger.Fenced, fenced[0].Trigger);
            Assert.AreEqual(ClusterExitCodes.Fenced, fenced[0].Plan.ExitCode);
            Assert.AreEqual(NodeState.Live, second.State, "the live process is not disturbed");
        }

        // ------------------------------------------------------------------ backoff
        [Test]
        public void Reconnect_BackoffIsFullJitterBelowTheCap_AndDeterministicWithTheSameRandomSource()
        {
            rig.Stop();
            var runs = new List<IReadOnlyList<int>>();
            for (int run = 0; run < 2; run++)
            {
                NodeAgent a = Start(rig.City1(), o =>
                {
                    o.Random = new DeterministicRandom("backoff-seed");
                    o.Transport.ReconnectBaseMs = 20;
                    o.Transport.ReconnectCapMs = 160;
                    o.Transport.ConnectTimeoutMs = 300;
                }, false);
                Assert.IsTrue(NodeKit.WaitFor(() => a.Hub.BackoffDelays.Count >= 7, 15_000), "the client keeps trying");
                runs.Add(a.Hub.BackoffDelays.Take(7).ToList());
                a.Dispose();
            }
            CollectionAssert.AreEqual(runs[0], runs[1], "the same seed gives the same delays");
            Assert.AreEqual(0, runs[0][0], "the first attempt is immediate");
            int ceiling = 20;
            for (int i = 1; i < runs[0].Count; i++)
            {
                Assert.LessOrEqual(runs[0][i], Math.Min(ceiling, 160), "delay " + i + " is below min(cap, base x 2^n)");
                ceiling *= 2;
            }
            Assert.IsTrue(runs[0].Skip(1).Any(d => d > 0), "full jitter is not all zero");
            rig.Resume();
        }

        // ------------------------------------------------------------------ the refusal kinds
        [Test]
        public void Rejected_Busy_And_Maintenance_AreRetried_AndSurfaced()
        {
            int calls = 0;
            rig.AdmitOverride = n => ++calls <= 2 ? NodeAdmission.Refuse(calls == 1 ? RejectReason.Busy : RejectReason.Maintenance) : null;
            NodeAgent a = Start(rig.City1(), null, false);
            var rejections = new List<NodeRejection>();
            a.Rejected += rejections.Add;
            Assert.IsTrue(PumpUntil(a, () => a.State == NodeState.Live), "it gets in once the hub accepts");
            Assert.IsTrue(rejections.Any(r => r.Outcome == ConnectOutcome.RejectedBusy));
            Assert.IsTrue(rejections.Any(r => r.Outcome == ConnectOutcome.RejectedMaintenance));
            Assert.IsFalse(a.Hub.IsTerminal);
        }

        [Test]
        public void Rejected_Version_IsSurfaced_AndRepeatedRefusalsEndTheProcess()
        {
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.BuildId = "some-other-build";
                o.Transport.BuildId = "some-other-build";
                o.RefusalLimit = 3;
                o.Transport.ReconnectBaseMs = 5;
                o.Transport.ReconnectCapMs = 20;
            }, false);
            var rejections = new List<NodeRejection>();
            var terminals = new List<NodeTerminalEvent>();
            a.Rejected += rejections.Add;
            a.Terminal += terminals.Add;
            Assert.IsTrue(PumpUntil(a, () => terminals.Count > 0), "the third refusal in a row is terminal");
            Assert.IsTrue(rejections.All(r => r.Outcome == ConnectOutcome.RejectedVersion));
            Assert.AreEqual(3, rejections.Count);
            Assert.AreEqual(NodeExitTrigger.RefusedByHub, terminals[0].Trigger);
            Assert.AreEqual(ClusterExitCodes.HubRefused, terminals[0].Plan.ExitCode);
            Assert.AreEqual(NodeState.Stopping, a.State);
            long attempts = a.Hub.ConnectAttempts;
            Thread.Sleep(300);
            Assert.AreEqual(attempts, a.Hub.ConnectAttempts, "no attempt after a terminal event");
        }

        [Test]
        public void Rejected_Auth_IsSurfaced_WithABadSecret()
        {
            NodeCredentials bad = NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", Enumerable.Range(0, 32).Select(i => (byte)(255 - i)).ToArray());
            NodeAgent a = Start(bad, o => o.RefusalLimit = 2, false);
            var rejections = new List<NodeRejection>();
            var terminals = new List<NodeTerminalEvent>();
            a.Rejected += rejections.Add;
            a.Terminal += terminals.Add;
            Assert.IsTrue(PumpUntil(a, () => terminals.Count > 0));
            Assert.IsTrue(rejections.All(r => r.Outcome == ConnectOutcome.RejectedAuth));
            Assert.AreEqual(NodeExitTrigger.RefusedByHub, terminals[0].Trigger);
        }

        [Test]
        public void Rejected_Fenced_AtTheHandshake_IsTerminal_AndTheClientNeverRetries()
        {
            rig.AdmitOverride = n => NodeAdmission.Refuse(RejectReason.Fenced);
            NodeAgent a = Start(rig.City1(), null, false);
            var fenced = new List<NodeTerminalEvent>();
            a.Fenced += fenced.Add;
            Assert.IsTrue(PumpUntil(a, () => fenced.Count > 0));
            Assert.AreEqual(NodeState.Fenced, a.State);
            long welcomes = a.Hub.ConnectAttempts;
            Thread.Sleep(400);
            Assert.AreEqual(welcomes, a.Hub.ConnectAttempts, "a fenced node never registers again in place");
        }

        // ------------------------------------------------------------------ a fence on a live link
        [TestCase(ShutdownReason.Fenced, NodeState.Fenced)]
        [TestCase(ShutdownReason.Revoked, NodeState.Fenced)]
        public void ShutdownFencedOrRevoked_OnALiveLink_IsTerminal_NoReregistration_AndRequestsFail(ShutdownReason reason, NodeState expected)
        {
            NodeAgent a = Start(rig.City1());
            var fenced = new List<NodeTerminalEvent>();
            a.Fenced += fenced.Add;
            long welcomes = rig.WelcomeCount;
            rig.SendShutdown("city-1", reason);
            Assert.IsTrue(PumpUntil(a, () => fenced.Count > 0));
            Assert.AreEqual(expected, a.State);
            Assert.AreEqual(reason == ShutdownReason.Fenced ? NodeExitTrigger.Fenced : NodeExitTrigger.Revoked, fenced[0].Trigger);
            Assert.IsTrue(fenced[0].Plan.FreezePlayers && fenced[0].Plan.KickPlayers && !fenced[0].Plan.StoreAndRelease && fenced[0].Plan.Exit);
            Assert.AreEqual(ClusterExitCodes.Fenced, fenced[0].Plan.ExitCode);
            Thread.Sleep(500);
            Assert.AreEqual(welcomes, rig.WelcomeCount, "no second registration");
            Assert.AreEqual(HubClientState.Terminal, a.Hub.State);
            // a request after a fence fails at once and never goes to the hub
            CharacterRecord c = rig.NewCharacter();
            var ex = Assert.Throws<DbUnavailableException>(() => a.Database.GetCharacterHeader(c.Id));
            Assert.IsFalse(ex.OutcomeUnknown);
            Assert.AreEqual(HubSendResult.Terminal, a.Hub.Send(new LinkClientClosed(1)));
        }

        [Test]
        public void ShutdownHubStopping_KeepsTheStateAndReconnects_DrainAndMaintenanceAreSurfaced()
        {
            NodeAgent a = Start(rig.City1());
            var requests = new List<NodeShutdownRequest>();
            a.ShutdownRequested += requests.Add;
            rig.SendShutdown("city-1", ShutdownReason.Maintenance);
            Assert.IsTrue(PumpUntil(a, () => requests.Count >= 1));
            Assert.AreEqual(ShutdownReason.Maintenance, requests[0].Reason);
            Assert.IsFalse(requests[0].Plan.AcceptNewPlayers);
            Assert.IsFalse(requests[0].Plan.Exit);
            Assert.IsTrue(a.MaintenanceRequested);
            Assert.IsFalse(a.AcceptsNewPlayers(out LinkEnterReason why));
            Assert.AreEqual(LinkEnterReason.Maintenance, why);
            rig.SendShutdown("city-1", ShutdownReason.Drain);
            Assert.IsTrue(PumpUntil(a, () => requests.Count >= 2));
            Assert.AreEqual(ShutdownReason.Drain, requests[1].Reason);
            Assert.IsTrue(requests[1].Plan.StoreAndRelease && requests[1].Plan.Exit && requests[1].Plan.ExitCode == ClusterExitCodes.Ok);
            Assert.AreEqual(requests[1].Plan, a.ExitPlan);
            Assert.AreEqual(NodeState.Live, a.State, "a drain is the application's to carry out: the link stays");
            // the hub announces its own restart: the node keeps everything and comes back
            rig.SendShutdown("city-1", ShutdownReason.HubStopping);
            Assert.IsTrue(PumpUntil(a, () => requests.Count >= 3));
            Assert.AreEqual(ShutdownReason.HubStopping, requests[2].Reason);
            Assert.IsTrue(requests[2].Plan.Reconnect && !requests[2].Plan.Exit);
            rig.Restart();
            Assert.IsTrue(PumpUntil(a, () => a.State == NodeState.Live && a.Hub.LinksEstablished >= 2, 15_000));
            Assert.AreEqual(1, a.Identity.Generation, "the registration continued across the hub's restart");
            Assert.IsTrue(a.Hub.LastWelcome.Resumed);
            Assert.AreEqual("hub-test-2", a.Hub.LastWelcome.HubInstanceId);
        }

        // ------------------------------------------------------------------ pinning
        [Test]
        public void APinMismatch_IsTerminal_Loud_AndNeverFallsBackToAnotherKey()
        {
            var log = new NodeTestLog();
            ServerIdentity other = ServerIdentity.Generate();
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.PinnedHubKeys = new List<byte[]> { other.Current.Public };
                o.LogSink = log;
                o.UnauthenticatedVerdictLimitMs = 0; // 0 = end at once; the default (a long run of such answers) is tested below
            }, false);
            var terminals = new List<NodeTerminalEvent>();
            a.Terminal += terminals.Add;
            Assert.IsTrue(PumpUntil(a, () => terminals.Count > 0));
            Assert.AreEqual(NodeExitTrigger.PinMismatch, terminals[0].Trigger);
            Assert.AreEqual(ClusterExitCodes.HubRefused, terminals[0].Plan.ExitCode);
            Assert.AreEqual(NodeState.Stopping, a.State);
            Assert.IsTrue(log.Contains("Security"), "the failure is logged at the security level");
            Assert.IsTrue(log.Contains("not the pinned hub"));
            Assert.AreEqual(0, rig.WelcomeCount, "no Welcome: the node never trusted the peer");
            Assert.AreEqual(1, a.Hub.ConnectAttempts, "a pin mismatch is not retried");
        }

        [Test]
        public void APinMismatch_IsNotTerminalAtOnce_ItIsRetried_AndEndsTheNodeOnlyAfterALongRunOfSuchAnswers()
        {
            // The answer that says "this is not the pinned hub" can be produced by anybody on the path, or by whoever answers while the hub restarts: it is no evidence (F02). The node treats it like no answer and tries again;
            // only a LONG run of such answers with nothing else in between ends it (a key rotation nobody announced looks exactly like that).
            var log = new NodeTestLog();
            ServerIdentity other = ServerIdentity.Generate();
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.PinnedHubKeys = new List<byte[]> { other.Current.Public };
                o.LogSink = log;
                o.UnauthenticatedVerdictLimitMs = 1500;
            }, false);
            var terminals = new List<NodeTerminalEvent>();
            a.Terminal += terminals.Add;
            Assert.IsTrue(PumpUntil(a, () => a.Hub.ConnectAttempts >= 2, 15_000), "the node tried again");
            Assert.IsEmpty(terminals, "a single unauthenticated answer does not end the node");
            Assert.AreNotEqual(NodeState.Stopping, a.State);
            Assert.IsTrue(log.Contains("did not prove it is the pinned hub"), "and it is logged at the security level");
            Assert.IsTrue(PumpUntil(a, () => terminals.Count > 0, 30_000), "a long run of such answers ends it");
            Assert.AreEqual(NodeExitTrigger.PinMismatch, terminals[0].Trigger);
            Assert.AreEqual(0, rig.WelcomeCount, "no Welcome: the node never trusted the peer");
        }

        [Test]
        public void ASecondPinnedKey_IsTried_WhenTheFirstIsRetired()
        {
            ServerIdentity retired = ServerIdentity.Generate();
            NodeAgent a = Start(rig.City1(), o => o.PinnedHubKeys = new List<byte[]> { retired.Current.Public, rig.Identity.Current.Public });
            Assert.AreEqual(NodeState.Live, a.State);
        }

        // ------------------------------------------------------------------ start-up budget
        [Test]
        public void NoWelcomeWithinTheStartupBudget_IsReported_AsUnreachable()
        {
            rig.Stop();
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.StartupBudgetMs = 400;
                o.Transport.ConnectTimeoutMs = 100;
                o.Transport.ReconnectBaseMs = 10;
                o.Transport.ReconnectCapMs = 40;
            }, false);
            var terminals = new List<NodeTerminalEvent>();
            a.Terminal += terminals.Add;
            Assert.IsTrue(PumpUntil(a, () => terminals.Count > 0, 15_000));
            Assert.AreEqual(NodeExitTrigger.StartupTimeout, terminals[0].Trigger);
            Assert.AreEqual(ClusterExitCodes.HubUnreachable, terminals[0].Plan.ExitCode);
            Assert.IsFalse(a.Hub.EverLive);
            rig.Resume();
        }

        [Test]
        public void ADegradedNode_KeepsRetrying_AndIsNotTerminal_AfterItWasLive()
        {
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.StartupBudgetMs = 200; // only applies before the first Welcome
                o.Transport.ReconnectBaseMs = 10;
                o.Transport.ReconnectCapMs = 40;
                o.Transport.ConnectTimeoutMs = 200;
            });
            rig.Stop();
            Assert.IsTrue(PumpUntil(a, () => a.State == NodeState.Degraded, 10_000));
            Thread.Sleep(600);
            a.Pump();
            Assert.AreEqual(NodeState.Degraded, a.State, "a node that was live is degraded, never 'startup failed'");
            Assert.IsFalse(a.Hub.IsTerminal);
            rig.Resume();
            Assert.IsTrue(PumpUntil(a, () => a.State == NodeState.Live, 15_000));
            Assert.IsTrue(a.Hub.LastWelcome.Resumed);
        }

        // ------------------------------------------------------------------ Pump-only callbacks
        [Test]
        public void EveryCallbackRunsOnThePumpingThread_NeverOnAThreadOfTheAgent()
        {
            NodeAgent a = Start(rig.City1());
            int pumpThread = Thread.CurrentThread.ManagedThreadId;
            var threads = new System.Collections.Concurrent.ConcurrentBag<int>();
            a.LinkChanged += c => threads.Add(Thread.CurrentThread.ManagedThreadId);
            a.ShutdownRequested += c => threads.Add(Thread.CurrentThread.ManagedThreadId);
            a.ReleaseCharacterRequested += c => threads.Add(Thread.CurrentThread.ManagedThreadId);
            a.TransferResolved += c => threads.Add(Thread.CurrentThread.ManagedThreadId);
            a.PolicyChanged += c => threads.Add(Thread.CurrentThread.ManagedThreadId);
            a.Fenced += c => threads.Add(Thread.CurrentThread.ManagedThreadId);
            a.Terminal += c => threads.Add(Thread.CurrentThread.ManagedThreadId);
            ILink link = rig.AwaitLiveLink("city-1");
            string cid = Ids.New();
            rig.SendTo(link, new LinkReleaseCharacter(cid, 3));
            rig.SendTo(link, new LinkTransferResolved(Ids.New(), cid, TransferResolution.Accepted));
            rig.SendTo(link, new LinkPolicy(1, true, false, new[] { "p-bad" }));
            rig.SendTo(link, new LinkShutdown(ShutdownReason.Maintenance));
            Assert.IsTrue(NodeKit.WaitFor(() => a.Hub.EventCount >= 4), "the link thread queued the events");
            Thread.Sleep(50);
            Assert.AreEqual(0, threads.Count, "nothing was raised before Pump");
            rig.KillLinks();
            Thread.Sleep(100);
            var raised = new List<string>();
            a.ReleaseCharacterRequested += r => raised.Add("release:" + r.CharacterId + ":" + r.Epoch);
            a.TransferResolved += r => raised.Add("resolved:" + r.Outcome);
            bool bannedWhenRaised = false;
            a.PolicyChanged += p =>
            {
                raised.Add("policy:" + p.Maintenance + ":" + string.Join(",", p.Banned));
                if (p.Seq == 1)
                    bannedWhenRaised = a.IsBanned("p-bad") && !a.IsBanned("p-good");   // (the link that was killed above ends the policy: the next link starts from the default, see ClusterNodeHubFitTests)
            };
            Assert.IsTrue(PumpUntil(a, () => raised.Count >= 3));
            CollectionAssert.Contains(raised, "release:" + cid + ":3");
            CollectionAssert.Contains(raised, "resolved:Accepted");
            CollectionAssert.Contains(raised, "policy:True:p-bad");
            Assert.IsTrue(threads.All(t => t == pumpThread), "every callback ran on the thread that called Pump (" + pumpThread + "), saw " + string.Join(",", threads.Distinct()));
            Assert.IsTrue(bannedWhenRaised, "the policy was in force when the event was raised: the ban list was replaced");
        }

        [Test]
        public void ASubscriberThatThrows_DoesNotStopTheOthers_OrThePump()
        {
            NodeAgent a = Start(rig.City1());
            int got = 0;
            a.ReleaseCharacterRequested += r => throw new InvalidOperationException("boom");
            a.ReleaseCharacterRequested += r => got++;
            string cid = Ids.New();
            rig.SendTo(rig.AwaitLiveLink("city-1"), new LinkReleaseCharacter(cid, 1));
            rig.SendTo(rig.AwaitLiveLink("city-1"), new LinkReleaseCharacter(cid, 2));
            Assert.IsTrue(PumpUntil(a, () => got == 2));
        }

        [Test]
        public void ASnapshotProvider_IsCalledFromPump_NeverFromTheLinkThread()
        {
            NodeAgent a = Start(rig.City1());
            int pumpThread = Thread.CurrentThread.ManagedThreadId;
            var threads = new System.Collections.Concurrent.ConcurrentBag<int>();
            a.SnapshotProvider = () =>
            {
                threads.Add(Thread.CurrentThread.ManagedThreadId);
                return new NodeSnapshot(null, null, new LinkCapacity(5, 0), new NodeLoad(11, 0, 0, 0));
            };
            Assert.IsTrue(PumpUntil(a, () => rig.ReceivedOf<LinkHeartbeat>().Any(h => h.Load.Players == 11), 10_000));
            Assert.IsTrue(threads.All(t => t == pumpThread));
        }

        // ------------------------------------------------------------------ the generation contract
        [Test]
        public void AWelcomeThatDoesNotContinueTheGeneration_IsAFence()
        {
            NodeAgent a = Start(rig.City1());
            Assert.AreEqual(1, a.Identity.Generation);
            // a hub that welcomes the reconnecting node with ANOTHER generation (and not resumed): the node's leases belong to the old one
            rig.WelcomeOverride = (n, w) =>
            {
                w.Generation = w.Generation + 1;
                w.Resumed = false;
                return w;
            };
            var fenced = new List<NodeTerminalEvent>();
            a.Fenced += fenced.Add;
            rig.KillLiveLinks();
            Assert.IsTrue(PumpUntil(a, () => fenced.Count > 0, 15_000));
            Assert.AreEqual(NodeState.Fenced, a.State);
            Assert.AreEqual(1, a.Identity.Generation, "the identity never changes in a process");
        }

        [Test]
        public void ConsecutiveRefusalCounter_ResetsWhenAConnectionSucceeds()
        {
            int calls = 0;
            rig.AdmitOverride = n => ++calls <= 2 ? NodeAdmission.Refuse(RejectReason.Busy) : null;
            NodeAgent a = Start(rig.City1(), o => o.RefusalLimit = 3, false);
            Assert.IsTrue(PumpUntil(a, () => a.State == NodeState.Live));
            Assert.AreEqual(0, a.Hub.ConsecutiveRefusals);
        }

        [Test]
        public void TryCreate_RefusesBadConfiguration_WithoutEchoingSecrets()
        {
            var o = rig.NodeOptionsFor(rig.City1());
            o.PinnedHubKeys.Clear();
            Assert.IsFalse(NodeAgent.TryCreate(o, out NodeAgent agent, out List<string> problems));
            Assert.IsNull(agent);
            StringAssert.Contains("pinned", string.Join(";", problems));
            o = rig.NodeOptionsFor(rig.City1());
            o.Hubs.Clear();
            Assert.IsFalse(NodeAgent.TryCreate(o, out agent, out problems));
            o = rig.NodeOptionsFor(rig.City1());
            o.NodeId = "city-9";
            Assert.IsFalse(NodeAgent.TryCreate(o, out agent, out problems));
            StringAssert.Contains("differs", string.Join(";", problems));
            NodeCredentials c = rig.City1();
            string secretHex = c.ToText().Split(':').Last();
            Assert.IsFalse(string.Join(";", problems).Contains(secretHex), "a problem text never carries the secret");
            Assert.Throws<ArgumentException>(() => new NodeAgent(new NodeOptions()));
        }

        [Test]
        public void TwoNodesInOneProcess_HaveDistinctIncarnations_AndIndependentGenerations()
        {
            NodeAgent a = Start(rig.City1());
            NodeAgent b = Start(rig.Mint("city-2", NodeRole.City, 2));
            Assert.AreNotEqual(a.IncarnationId, b.IncarnationId);
            Assert.AreEqual(1, a.Identity.Generation);
            Assert.AreEqual(1, b.Identity.Generation);
            Assert.AreEqual("city-2", b.Identity.ServerId);
        }
    }
}
#endif
