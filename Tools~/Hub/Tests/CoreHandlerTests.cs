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
    /// The hub's link listener, message by message (no sockets: a <see cref="FakeNode"/> hands the very bytes a link's reader thread would hand to <see cref="HubLinkHandler"/>): heartbeats, the node report and the request gate, refused messages, the client plane's per-link
    /// bounds, run notices, and the isolation of the seams.
    /// </summary>
    [TestFixture]
    public class CoreHandlerTests
    {
        private UnitHub hub;

        [SetUp]
        public void SetUp()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
        }

        [TearDown]
        public void TearDown() => hub.Dispose();

        private static double Alarms(UnitHub h, string kind) => h.Metrics.Counter_("sm_hub_alarms_total{kind=\"" + kind + "\"}");

        // ====================================================================== heartbeat
        [Test]
        public void AHeartbeat_IsAnswered_RecordsTheLoad_AndItsSequenceMustStrictlyIncrease()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1");
            n.Heartbeat(1, load: new LinkLoad(7, 1, 12, 3));
            LinkHeartbeatAck ack = n.Find<LinkHeartbeatAck>(a => a.EchoSeq == 1);
            Assert.IsNotNull(ack);
            Assert.AreEqual(1UL, ack.HubSeq);
            Assert.AreEqual(7U, n.Session.Load.Players);
            n.Heartbeat(2);
            Assert.AreEqual(2UL, n.Find<LinkHeartbeatAck>(a => a.EchoSeq == 2).HubSeq, "the hub counts its own acks");
            Assert.AreEqual(2, hub.Core.Handler.Stats.Heartbeats);
            Assert.IsTrue(n.Link.IsOpen);
            n.Heartbeat(2);
            Assert.AreEqual(LinkCloseReason.WrongState, n.Link.CloseReason, "a sequence that does not increase is a replay or a broken node");
        }

        [Test]
        public void AHeartbeatBeforeTheReport_IsAllowed_ButTheNodeIsNotPlaceableUntilItReported()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1", report: false, openGate: false);
            n.Heartbeat(1, load: new LinkLoad(1, 0, 5, 0));
            Assert.IsNotNull(n.Find<LinkHeartbeatAck>(), "heartbeats are the one thing that is never gated");
            Assert.IsFalse(n.Session.Placeable);
            Assert.IsNull(hub.Core.Registry.PickPlaceable(LinkRole.City), "the load figures of a node that has not reported are not used for placement");
            n.Report(capacity: new LinkCapacity(50, 2));
            Assert.IsTrue(n.Session.ReportAccepted);
            Assert.IsTrue(n.Session.Placeable);
            Assert.AreSame(n.Session, hub.Core.Registry.PickPlaceable(LinkRole.City));
            Assert.AreEqual(50U, n.Session.Capacity.MaxPlayers);
        }

        [Test]
        public void ARevokedNodeOrOneWhoseSerialChanged_IsToldToStop_OnItsNextHeartbeat()
        {
            foreach (string line in new[]
            {
                "node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1 revoked\n",
                "node city-1 role=city serial=2 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1\n",
                "# the node is gone\n",
            })
            {
                using (UnitHub h = UnitHub.Create())
                {
                    FakeNode n = FakeNode.Connect(h, "city-1");
                    n.Heartbeat(1);
                    Assert.IsNotNull(n.Find<LinkHeartbeatAck>());
                    Assert.IsTrue(h.Allow.TryLoadText(line, out _));
                    n.Heartbeat(2);
                    LinkShutdown stop = n.Find<LinkShutdown>();
                    Assert.IsNotNull(stop, "the node is told why: " + line);
                    Assert.AreEqual(ShutdownReason.Revoked, stop.Reason);
                    Assert.AreEqual(LinkCloseReason.Revoked, n.Link.CloseReason);
                    Assert.AreEqual(1, h.Core.Handler.Stats.Revocations);
                    Assert.IsNull(n.Find<LinkHeartbeatAck>(a => a.EchoSeq == 2), "a revoked node is not answered as if nothing happened");
                }
            }
        }

        // ====================================================================== node report and the gate
        [Test]
        public void TheReport_IsAcceptedOnce_OpensTheGate_AndIsHandedToTheReconciler()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1", report: false, openGate: false);
            Assert.IsFalse(n.Session.GateOpen);
            var sessions = new[] { new LinkSessionInfo(1, new string('a', 32), LinkSessionState.Active, 3) };
            n.Report(sessions);
            Assert.IsTrue(n.Session.GateOpen, "a complete report opens the request gate");
            Assert.IsTrue(Wait.Until(() => hub.Services.Count("Reconcile") == 1), "and goes to the reconciler on a worker");
            Assert.AreEqual(1, hub.Services.Reports.Count);
            Assert.AreEqual(new string('a', 32), hub.Services.Reports.First().Sessions[0].CharacterId);
            n.Report();
            Assert.AreEqual(LinkCloseReason.WrongState, n.Link.CloseReason, "a second report on one link is a protocol violation");
            Assert.AreEqual(1, hub.Core.Handler.Stats.ReportViolations);
            Assert.AreEqual(1, Alarms(hub, "report_twice"));
            Assert.AreEqual(1, hub.Services.Count("Reconcile"), "the second one was never handed on");
        }

        [Test]
        public void AReportThatNamesAnotherIncarnationOrGeneration_ClosesTheLink()
        {
            FakeNode a = FakeNode.Connect(hub, "city-1", report: false, openGate: false);
            a.SendMessage(new LinkNodeReport(NodeIds.NewIncarnationId(), a.Session.Generation, null, null, new LinkCapacity(1, 1)));
            Assert.AreEqual(LinkCloseReason.WrongState, a.Link.CloseReason);
            Assert.IsFalse(a.Session.ReportAccepted);
            FakeNode b = FakeNode.Connect(hub, "city-2", report: false, openGate: false);
            b.SendMessage(new LinkNodeReport(b.Session.Incarnation, b.Session.Generation + 1, null, null, new LinkCapacity(1, 1)));
            Assert.AreEqual(LinkCloseReason.WrongState, b.Link.CloseReason);
            Assert.AreEqual(2, Alarms(hub, "report_identity"));
            Assert.AreEqual(0, hub.Services.Count("Reconcile"));
        }

        [Test]
        public void TheGate_HoldsRequestsAndResolves_UntilTheReportArrives()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1", report: false, openGate: false);
            ulong id = n.Send(new RpcRenewLease(new LinkToken(new string('b', 32), "city", 1)));
            n.Resolve(id, RpcOp.RenewLease);
            Thread.Sleep(300);
            Assert.IsNull(n.WaitResponse(id, 50), "a request waits for the report: the hub does not act on a node whose picture it has not got");
            Assert.IsNull(n.Find<LinkResolved>(), "and a resolve waits with it");
            Assert.AreEqual(0, hub.TestDbCalls("RenewLease"));
            n.Report();
            Assert.IsNotNull(n.WaitResponse(id), "the report opened the gate");
            Assert.IsTrue(Wait.Until(() => n.Find<LinkResolved>() != null), "the held resolve was answered");
            Assert.That(n.Find<LinkResolved>().State, Is.AnyOf(ResolveState.InFlight, ResolveState.Executed), "answered when the gate opened: the request was queued or had just run");
            Assert.AreEqual(ResolveState.Executed, n.ResolveAndWait(id, RpcOp.RenewLease).State, "and asked again afterwards it is executed");
        }

        [Test]
        public void TheGate_OpensAfterTRpc_WhenTheNodeNeverReports_AndIsTreatedAsHavingReportedNothing()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1", report: false, openGate: false);
            ulong id = n.Send(new RpcRenewLease(new LinkToken(new string('b', 32), "city", 1)), deadlineMs: 30_000);
            hub.Time.Advance(hub.Core.Context.Timing.RpcMs - 1);
            hub.Core.Registry.Sweep();
            Assert.IsFalse(n.Session.GateOpen, "not yet: T_rpc has not passed");
            hub.Time.Advance(2);
            hub.Core.Registry.Sweep();
            Assert.IsTrue(n.Session.GateOpen);
            Assert.IsTrue(n.Session.GateTimedOut);
            Assert.IsFalse(n.Session.ReportAccepted, "it is treated as having reported nothing: still not placeable");
            Assert.IsFalse(n.Session.Placeable);
            Assert.IsNotNull(n.WaitResponse(id), "its request ran once the gate opened");
        }

        // ====================================================================== refused messages
        private static byte[] Heartbeat(ulong seq = 1) => LinkCodec.Encode(new LinkHeartbeat(seq, 0, new LinkLoad(1, 0, 1, 0)));

        private static IEnumerable<TestCaseData> Refused()
        {
            yield return new TestCaseData("city", new byte[0], LinkCloseReason.MalformedMessage).SetName("an empty message");
            yield return new TestCaseData("city", new byte[] { 0x7F, 1, 2, 3 }, LinkCloseReason.UnknownOpcode).SetName("an unknown opcode");
            yield return new TestCaseData("city", new byte[] { 0x90, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1 }, LinkCloseReason.WrongState).SetName("a hub-to-node opcode");
            yield return new TestCaseData("city", new byte[] { 0x01, 0 }, LinkCloseReason.WrongState).SetName("NodeHello on an established link");
            yield return new TestCaseData("city", new byte[] { 0x81, 0 }, LinkCloseReason.WrongState).SetName("Welcome on an established link");
            yield return new TestCaseData("city", Heartbeat().Take(5).ToArray(), LinkCloseReason.MalformedMessage).SetName("a truncated heartbeat");
            yield return new TestCaseData("city", Heartbeat().Concat(new byte[] { 0 }).ToArray(), LinkCloseReason.MalformedMessage).SetName("trailing bytes");
            yield return new TestCaseData("city", new byte[] { 0x21, 0, 0, 0, 0, 0, 0, 0, 1, 0x81, 0x00, 0x41 }, LinkCloseReason.MalformedMessage).SetName("an over-long LEB128 length");
            yield return new TestCaseData("city", new byte[] { 0x21, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0x41 }, LinkCloseReason.MalformedMessage).SetName("connection key 0");
            yield return new TestCaseData("city", new byte[] { 0x12 }.Concat(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 0, 0xFF, 0xFF, 0xFF, 2, 0 }).ToArray(), LinkCloseReason.MalformedMessage).SetName("a deadline over a minute");
            yield return new TestCaseData("dungeon", LinkCodec.Encode(new LinkRequest(1, 1000, 0, new RpcAcquireLease(new string('c', 32), "city"))), LinkCloseReason.WrongState).SetName("a dungeon asking for a lease");
            yield return new TestCaseData("dungeon", LinkCodec.Encode(new LinkRequest(1, 1000, 0, new RpcAllocateRun("k", "p", new[] { "m1" }))), LinkCloseReason.WrongState).SetName("a dungeon allocating a run");
            yield return new TestCaseData("dungeon", LinkCodec.Encode(new LinkWorldLeft(1)), LinkCloseReason.WrongState).SetName("a dungeon sending WorldLeft");
            yield return new TestCaseData("city", LinkCodec.Encode(new LinkRunReady("run:x")), LinkCloseReason.WrongState).SetName("a city sending RunReady");
            yield return new TestCaseData("city", LinkCodec.Encode(new LinkRunEnded("run:x", RunEndKind.Completed)), LinkCloseReason.WrongState).SetName("a city sending RunEnded");
        }

        [TestCaseSource(nameof(Refused))]
        public void AMessageTheLinkRefuses_ClosesTheLink_WithTheMatchingReason_AndIsCounted(string role, byte[] message, LinkCloseReason expected)
        {
            long faultsBefore = LinkCodec.UnexpectedDecodeFaults;
            FakeNode n = role == "dungeon" ? FakeNode.Connect(hub, "dungeon-1", NodeRole.Dungeon) : FakeNode.Connect(hub, "city-1");
            n.SendBytes(message);
            Assert.AreEqual(expected, n.Link.CloseReason);
            Assert.AreEqual(1, hub.Core.Handler.Stats.Malformed);
            Assert.AreEqual(1, Alarms(hub, "protocol_violation"));
            Assert.AreEqual(faultsBefore, LinkCodec.UnexpectedDecodeFaults, "a decoder must never fail in a way that is not a protocol error");
        }

        [Test]
        public void AMessageOnALinkTheRegistryDoesNotKnow_IsRefused()
        {
            var stray = new FakeLink("city-1");
            hub.Core.Handler.OnMessage(stray, Heartbeat());
            Assert.AreEqual(LinkCloseReason.WrongState, stray.CloseReason);
            Assert.AreEqual(0, stray.SentCount);
        }

        [Test]
        public void HostileBytes_NeverMakeTheHandlerThrow_Fuzz()
        {
            long faultsBefore = LinkCodec.UnexpectedDecodeFaults;
            var seeds = new List<byte[]>
            {
                Heartbeat(),
                LinkCodec.Encode(new LinkNodeReport(NodeIds.NewIncarnationId(), 1, new[] { new LinkSessionInfo(1, new string('d', 32), LinkSessionState.Active, 1) }, null, new LinkCapacity(5, 1))),
                LinkCodec.Encode(new LinkRequest(5, 1000, 0, new RpcSave(new LinkToken(new string('e', 32), "city", 1), 1, SaveSet.Of("n1", new Dictionary<string, string> { { "profile", "{}" } })))),
                LinkCodec.Encode(new LinkRequest(6, 1000, 0, new RpcSaveMany(new[] { new LinkSaveItem(new LinkToken(new string('e', 32), "city", 1), 1, SaveSet.Of("n1", new Dictionary<string, string> { { "profile", "{}" } })) }))),
                LinkCodec.Encode(new LinkClientFrame(3, new byte[] { 1, 2, 3 })),
                LinkCodec.Encode(new LinkClientOpen(2, "10.0.0.1")),
                LinkCodec.Encode(new LinkResolveRequest(9)),
                LinkCodec.Encode(new LinkRunReady("run:x")),
            };
            var rnd = new Random(20260101);
            int handled = 0;
            for (int batch = 0; batch < 60; batch++)
            {
                FakeNode n = FakeNode.Connect(hub, "fz-" + batch, report: batch % 2 == 0, openGate: batch % 2 == 0);
                for (int i = 0; i < 100; i++)
                {
                    byte[] bytes = (byte[])seeds[rnd.Next(seeds.Count)].Clone();
                    switch (rnd.Next(4))
                    {
                        case 0: bytes[rnd.Next(bytes.Length)] ^= (byte)(1 << rnd.Next(8)); break;
                        case 1: bytes = bytes.Take(rnd.Next(bytes.Length + 1)).ToArray(); break;
                        case 2: bytes = bytes.Concat(Enumerable.Range(0, rnd.Next(1, 9)).Select(_ => (byte)rnd.Next(256))).ToArray(); break;
                        default: bytes = Enumerable.Range(0, rnd.Next(0, 64)).Select(_ => (byte)rnd.Next(256)).ToArray(); break;
                    }
                    Assert.DoesNotThrow(() => hub.Core.Handler.OnMessage(n.Link, bytes));
                    handled++;
                }
                hub.Core.Handler.OnLinkClosed(n.Link, LinkCloseReason.PeerClosed); // sessions must not pile up in the registry
            }
            Assert.AreEqual(6000, handled);
            Assert.AreEqual(0, hub.Core.Registry.OpenSessionCount, "every link that ended left the registry");
            Assert.AreEqual(faultsBefore, LinkCodec.UnexpectedDecodeFaults, "every failure was a protocol error, none a bug of a decoder");
        }

        // ====================================================================== the client plane
        [Test]
        public void ClientOpen_GoesToTheSeam_WithAKeyTheLinkOpened()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1");
            n.SendMessage(new LinkClientOpen(1, "10.1.2.3"));
            Assert.AreEqual(1, hub.Services.Count("ClientOpen city-1 1"));
            Assert.IsTrue(n.Session.Clients.IsOpen(1));
            Assert.AreEqual(1, hub.Core.Handler.Stats.ClientOpens);
        }

        [Test]
        public void AReusedConnectionKey_ClosesTheLink_AndAlarms()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1");
            n.SendMessage(new LinkClientOpen(5, ""));
            n.SendMessage(new LinkClientOpen(5, ""));
            Assert.AreEqual(LinkCloseReason.WrongState, n.Link.CloseReason);
            Assert.AreEqual(1, Alarms(hub, "conn_key_reused"));
            Assert.AreEqual(1, hub.Services.Count("ClientOpen"), "the seam heard of it once");
        }

        [Test]
        public void TooManyConnections_AreKicked_WithTheHubsOwnFixedText_AndTheSeamNeverHearsOfThem()
        {
            using (UnitHub h = UnitHub.Create(c => c.Limits.MaxClientConnectionsPerLink = 3))
            {
                FakeNode n = FakeNode.Connect(h, "city-1");
                for (long k = 1; k <= 5; k++)
                    n.SendMessage(new LinkClientOpen(k, "evil text the node chose"));
                Assert.AreEqual(3, h.Services.Count("ClientOpen"));
                IReadOnlyList<LinkGatewayEvent> kicks = n.All<LinkGatewayEvent>(e => e.Kind == LinkGatewayKind.Kick);
                Assert.AreEqual(2, kicks.Count);
                Assert.IsTrue(kicks.All(k => k.Reason == "The server is full. Try again in a moment."), "the text a player may be shown is the hub's, never the node's");
                Assert.AreEqual(3, n.Session.ClientCount);
                Assert.AreEqual(2, h.Metrics.Counter_("sm_hub_client_refused_total{reason=\"too_many\"}"));
            }
        }

        [Test]
        public void MessagesAboutUnknownConnections_AreDropped_Counted_AndWhenTheyPileUpTheLinkIsClosed()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1");
            for (int i = 0; i < 64; i++)
                n.SendMessage(new LinkClientFrame(99, new byte[] { 1 }));
            Assert.IsTrue(n.Link.IsOpen, "up to the bound they are only counted");
            Assert.AreEqual(0, hub.Services.Count("ClientFrame"), "the seam never heard of a frame for a connection the node did not open");
            n.SendMessage(new LinkClientFrame(99, new byte[] { 1 }));
            Assert.AreEqual(LinkCloseReason.WrongState, n.Link.CloseReason);
            Assert.AreEqual(1, Alarms(hub, "unknown_connections"));
            Assert.AreEqual(65, hub.Metrics.Counter_("sm_hub_client_refused_total{reason=\"unknown_conn\"}"));
        }

        [Test]
        public void ClientFrames_AreBoundedPerSecond_ByCountAndByBytes()
        {
            using (UnitHub h = UnitHub.Create(c =>
            {
                c.Limits.MaxClientFramesPerSecondPerLink = 10;
                c.Limits.MaxClientBytesPerSecondPerLink = 8192;
            }))
            {
                FakeNode n = FakeNode.Connect(h, "city-1");
                n.SendMessage(new LinkClientOpen(1, ""));
                for (int i = 0; i < 100; i++)
                    n.SendMessage(new LinkClientFrame(1, new byte[] { 1, 2, 3 }));
                Assert.AreEqual(20, h.Services.Count("ClientFrame"), "a bucket of twice the per-second rate, and the virtual clock stands still");
                Assert.IsTrue(n.Link.IsOpen, "dropped, not punished: the front's own guards judge the client");
                Assert.AreEqual(80, h.Metrics.Counter_("sm_hub_client_refused_total{reason=\"rate\"}"));
                h.Time.Advance(1000);
                for (int i = 0; i < 100; i++)
                    n.SendMessage(new LinkClientFrame(1, new byte[] { 1 }));
                Assert.AreEqual(30, h.Services.Count("ClientFrame"), "refilled at the rate");
            }
            using (UnitHub h = UnitHub.Create(c =>
            {
                c.Limits.MaxClientFramesPerSecondPerLink = 1000;
                c.Limits.MaxClientBytesPerSecondPerLink = 8192;
            }))
            {
                FakeNode n = FakeNode.Connect(h, "city-1");
                n.SendMessage(new LinkClientOpen(1, ""));
                for (int i = 0; i < 10; i++)
                    n.SendMessage(new LinkClientFrame(1, new byte[8000]));
                Assert.AreEqual(2, h.Services.Count("ClientFrame"), "16 KiB of bytes: two frames of 8000");
            }
        }

        [Test]
        public void MayRelayAccountOp_IsDecidedByTheRoleOfTheLink_ADungeonNeverRelaysLoginRegisterChangePasswordOrEnterWorld_AndNobodyRelaysADevLogin()
        {
            FakeNode city = FakeNode.Connect(hub, "city-1");
            FakeNode dungeon = FakeNode.Connect(hub, "dungeon-1", NodeRole.Dungeon);
            foreach (AccountOpRule row in LinkAcl.AccountOpRows)
            {
                Assert.AreEqual((row.Roles & LinkRole.City) == LinkRole.City, city.Session.MayRelayAccountOp(row.Op), "a city relaying " + row.Name);
                Assert.AreEqual((row.Roles & LinkRole.Dungeon) == LinkRole.Dungeon, dungeon.Session.MayRelayAccountOp(row.Op), "a dungeon relaying " + row.Name);
            }
            foreach (byte op in new[] { GameNet.Accounts.AccountOps.Login, GameNet.Accounts.AccountOps.Register, GameNet.Accounts.AccountOps.ChangePassword, GameNet.Accounts.AccountOps.EnterWorld })
            {
                Assert.IsTrue(city.Session.MayRelayAccountOp(op), "the city is the front door");
                Assert.IsFalse(dungeon.Session.MayRelayAccountOp(op), "a dungeon is not");
            }
            Assert.IsFalse(city.Session.MayRelayAccountOp(GameNet.Accounts.AccountOps.DevLogin), "no role relays the dev login");
            Assert.IsFalse(dungeon.Session.MayRelayAccountOp(GameNet.Accounts.AccountOps.DevLogin));
            Assert.IsFalse(city.Session.MayRelayAccountOp(GameNet.Accounts.AccountOps.LoginResult), "a server-to-client op is never relayed from a client");
            Assert.IsFalse(city.Session.MayRelayAccountOp(0xFE), "an unknown byte");
            Assert.IsTrue(dungeon.Session.MayRelayAccountOp(GameNet.Accounts.AccountOps.Redeem), "a client arriving after a redirect presents its secret at the destination");
        }

        [Test]
        public void StrikeWeight_IsCappedPerMessageAndPerMinute_NeverMoreThanTheNodeMayCharge()
        {
            using (UnitHub h = UnitHub.Create(c => c.Limits.MaxViolationWeightPerMinute = 5))
            {
                FakeNode n = FakeNode.Connect(h, "city-1");
                n.SendMessage(new LinkClientOpen(1, ""));
                n.SendMessage(new LinkClientViolation(1, "flood", 10_000)); // ten strikes in one message
                Assert.AreEqual(new[] { 5.0 }, h.Services.Violations.ToArray(), "cut to what the node may charge");
                n.SendMessage(new LinkClientViolation(1, "flood", 1_000));
                Assert.AreEqual(1, h.Services.Violations.Count, "the minute's budget is spent");
                Assert.AreEqual(1, h.Metrics.Counter_("sm_hub_client_refused_total{reason=\"violation_budget\"}"));
                h.Time.Advance(60_000);
                n.SendMessage(new LinkClientViolation(1, "flood", 2_000));
                Assert.AreEqual(2.0, h.Services.Violations.Last(), 1e-9);
            }
        }

        [Test]
        public void ClientClosed_ForgetsTheConnection_RevokesItsGrants_AndTellsTheSeam()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1");
            n.SendMessage(new LinkClientOpen(1, ""));
            Assert.IsTrue(hub.Core.Grants.Issue(n.Session, 1, "acct-1", new string('a', 32), 30_000).Issued);
            Assert.AreEqual(1, hub.Core.Grants.Outstanding);
            n.SendMessage(new LinkClientClosed(1));
            Assert.AreEqual(0, hub.Core.Grants.Outstanding, "a grant dies with its connection");
            Assert.IsFalse(n.Session.Clients.IsOpen(1));
            Assert.AreEqual(1, hub.Services.Count("ClientClosed city-1 1"));
            n.SendMessage(new LinkClientClosed(1));
            Assert.AreEqual(1, hub.Services.Count("ClientClosed"), "a second close is about a connection the link no longer has");
            Assert.AreEqual(1, hub.Core.Handler.Stats.UnknownConnections);
        }

        [Test]
        public void EnterResultAndWorldLeft_AreForwarded_OnlyForOpenConnections()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1");
            n.SendMessage(new LinkClientOpen(1, ""));
            n.SendMessage(new LinkEnterResult(1, LinkEnterReason.WorldFull));
            n.SendMessage(new LinkWorldLeft(1));
            n.SendMessage(new LinkEnterResult(2, LinkEnterReason.Ok));
            n.SendMessage(new LinkWorldLeft(2));
            Assert.AreEqual(1, hub.Services.Count("EnterResult city-1 1 WorldFull"));
            Assert.AreEqual(1, hub.Services.Count("WorldLeft city-1 1"));
            Assert.AreEqual(0, hub.Services.Count("EnterResult city-1 2"));
            Assert.AreEqual(0, hub.Services.Count("WorldLeft city-1 2"));
        }

        [Test]
        public void WhenALinkEnds_ItsGrantsAreRevoked_AndTheSeamsAreToldBeforeTheNextLinkIsServed()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1");
            n.SendMessage(new LinkClientOpen(1, ""));
            hub.Core.Grants.Issue(n.Session, 1, "acct-1", new string('a', 32), 30_000);
            hub.Core.Handler.OnLinkClosed(n.Link, LinkCloseReason.PeerClosed);
            Assert.AreEqual(0, hub.Core.Grants.Outstanding);
            Assert.AreEqual(1, hub.Services.Count("LinkClosed city-1"));
            Assert.AreEqual(1, hub.Services.Count("NodeDisconnected city-1 PeerClosed"));
            Assert.IsNull(hub.Core.Registry.GetSession("city-1"));
            Assert.IsNull(hub.Core.Registry.FindSession(n.Link.LinkId));
            Assert.IsTrue(n.Session.Closed);
            hub.Core.Handler.OnLinkClosed(n.Link, LinkCloseReason.PeerClosed); // a second callback for the same link is harmless
            Assert.AreEqual(1, hub.Services.Count("LinkClosed city-1"));
        }

        [Test]
        public void OnLinkOpen_AttachesTheAdmittedNode_AndTheReconcilerHearsOfIt()
        {
            AuthenticatedNode auth = FakeNodes.Auth("city-1", NodeRole.City);
            Assert.IsTrue(hub.Core.Registry.Admit(auth).Accepted);
            var link = new FakeLink("city-1", auth.LinkId);
            hub.Core.Handler.OnLinkOpen(link);
            Assert.AreEqual(1, hub.Services.Count("NodeConnected city-1"));
            Assert.IsNotNull(hub.Core.Registry.GetSession("city-1"));
            var stranger = new FakeLink("city-2", 777_777);
            hub.Core.Handler.OnLinkOpen(stranger); // a link the registry never admitted
            Assert.AreEqual(LinkCloseReason.Application, stranger.CloseReason, "closed, not served");
        }

        [Test]
        public void ASeamThatThrows_NeverTakesALinkDown_OrTurnsACommittedOperationIntoAFailure()
        {
            FakeNode n = FakeNode.Connect(hub, "city-1");
            hub.Services.ThrowInSeams = true;
            n.SendMessage(new LinkClientOpen(1, ""));
            n.SendMessage(new LinkClientFrame(1, new byte[] { 1 }));
            n.SendMessage(new LinkClientClosed(1));
            Assert.IsTrue(n.Link.IsOpen);
            Assert.GreaterOrEqual(hub.Core.Handler.Stats.SeamFaults, 3);
            Assert.GreaterOrEqual(Alarms(hub, "seam_fault"), 3);
            hub.Services.ThrowInSeams = false;
            n.SendMessage(new LinkClientOpen(2, ""));
            Assert.AreEqual(1, hub.Services.Count("ClientOpen city-1 2"), "and the link goes on");
        }

        [Test]
        public void TheHandshakeBudget_BelongsToTheNode_WhateverAddressesItClaimsForItsClients()
        {
            using (UnitHub h = UnitHub.Create(c => c.Limits.HandshakesPerSecondPerNode = 5))
            {
                FakeNode n = FakeNode.Connect(h, "city-1");
                FakeNode other = FakeNode.Connect(h, "city-2");
                int allowed = 0;
                for (int i = 1; i <= 200; i++)
                {
                    n.SendMessage(new LinkClientOpen(i, "10.0." + (i / 250) + "." + (i % 250))); // every client claims another address
                    if (n.Session.TryTakeHandshake())
                        allowed++;
                }
                Assert.AreEqual(10, allowed, "a bucket of twice the per-second rate, shared by every claimed address of the node");
                Assert.IsTrue(other.Session.TryTakeHandshake(), "another node has its own budget");
                h.Time.Advance(1000);
                Assert.IsTrue(n.Session.TryTakeHandshake(), "refilled at the rate");
            }
        }

        // ====================================================================== run notices
        private void PutRun(string runId, string host, long generation)
        {
            Assert.AreEqual(DbStatus.Ok, hub.RawDb.PutRun(new RunRecord { RunId = runId, HostId = host, HostGeneration = generation, State = RunState.Preparing, Members = "", CreatedMs = 1, ExpiresMs = long.MaxValue / 4 }, UnixTime.NowMs()));
        }

        [Test]
        public void RunNotices_AreHeardOnlyForARunTheDatabaseShowsAsHostedByThisNodeIncarnation()
        {
            FakeNode d1 = FakeNode.Connect(hub, "dungeon-1", NodeRole.Dungeon);
            FakeNode d2 = FakeNode.Connect(hub, "dungeon-2", NodeRole.Dungeon);
            PutRun("run:mine", "dungeon-1", d1.Session.Generation);
            PutRun("run:stale", "dungeon-1", d1.Session.Generation + 5);
            d1.SendMessage(new LinkRunReady("run:mine"));
            d1.SendMessage(new LinkRunEnded("run:mine", RunEndKind.Completed));
            Assert.IsTrue(Wait.Until(() => hub.Services.Count("RunReady dungeon-1 run:mine") == 1 && hub.Services.Count("RunEnded dungeon-1 run:mine Completed") == 1));
            d2.SendMessage(new LinkRunReady("run:mine"));   // another node speaks for it
            d1.SendMessage(new LinkRunReady("run:stale")); // the right node, another generation
            d1.SendMessage(new LinkRunReady("run:nobody"));  // a run that does not exist
            Assert.IsTrue(Wait.Until(() => hub.Core.Handler.Stats.RunNoticesRejected == 3));
            Assert.AreEqual(1, hub.Services.Count("RunReady"), "the service heard only the honest notice");
            Assert.AreEqual(3, Alarms(hub, "run_not_owned"));
        }
    }
}
