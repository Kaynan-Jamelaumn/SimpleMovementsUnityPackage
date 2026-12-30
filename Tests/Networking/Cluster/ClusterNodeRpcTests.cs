#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The node's database over the REAL link: <see cref="RemoteCharacterDatabase"/> on a <see cref="NodeAgent"/> talking to the fake hub (real secure transport, real codecs, a real database behind the exactly-once rules), with the hub's faults scripted per test:
    /// delays, drops, duplicates, closes at every message boundary, a hub that restarts and forgets, answers that did not run, hostile answers. What the caller sees is a <see cref="DbResult{T}"/> or one of the exceptions <c>SessionManager</c> understands.
    /// </summary>
    [TestFixture]
    public class ClusterNodeRpcTests
    {
        private NodeHubRig rig;
        private NodeAgent agent;
        private NodeTestMetrics metrics;
        private readonly List<NodeAgent> others = new List<NodeAgent>();

        [SetUp]
        public void SetUp()
        {
            rig = new NodeHubRig();
            metrics = new NodeTestMetrics();
            agent = rig.StartAgent(rig.City1(), o =>
            {
                o.Metrics = metrics;
                o.ControlCallBudgetMs = 5000;
            });
        }

        [TearDown]
        public void TearDown()
        {
            foreach (NodeAgent a in others)
                a.Dispose();
            others.Clear();
            agent.Dispose();
            rig.Dispose();
        }

        private static SaveSet S(string text, string nonce = null) => NodeKit.Set(nonce ?? Ids.New(), "inventory", text);

        /// <summary>A blocking database call on a DEDICATED thread: on the thread pool, a few blocked callers would starve the fake hub's own work items (which also run there) until the pool grows a thread every half second.</summary>
        private static Task<T> Async<T>(Func<T> f) => Task.Factory.StartNew(f, System.Threading.CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        private static T Await<T>(Task<T> t, int ms = 20_000)
        {
            Assert.IsTrue(t.Wait(ms), "the database call did not end within " + ms + " ms");
            return t.Result;
        }

        /// <summary>Applies <paramref name="fault"/> to the first request of <paramref name="op"/> only; everything else is normal.</summary>
        private void FaultFirst(RpcOp op, HubFault fault)
        {
            int seen = 0;
            rig.Script = r => r.Request.Op == op && Interlocked.Increment(ref seen) == 1 ? fault : HubFault.None;
        }

        private int Executed(RpcOp op, string nonce = null) => rig.ExecutionsCopy().Count(e => e.Op == op && (nonce == null || e.Nonce == nonce));

        // ------------------------------------------------------------------ the happy path
        [Test]
        public void ARoundTrip_Acquire_Save_Renew_Header_Release_AgainstTheRealDatabase()
        {
            CharacterRecord c = rig.NewCharacter(sections: new Dictionary<string, string> { { "inventory", "{\"start\":1}" }, { "card", "c" } });
            HostIdentity id = agent.Identity;
            var host = new HostRef(id.ServerId, id.Generation, "city");
            DbResult<LeaseGrant> g = agent.Database.AcquireLease(c.Id, "ignored-by-the-hub", host, 0, 0);
            Assert.IsTrue(g.IsOk, g.ToString());
            Assert.AreEqual(c.Id, g.Value.Token.CharacterId);
            Assert.IsTrue(g.Value.Token.Host.Same(host), "the token is this process's, taken from the hub's grant");
            Assert.AreEqual("{\"start\":1}", g.Value.Record.Section("inventory"), "a grant carries the character with its sections");
            Assert.AreEqual("", g.Value.Record.AccountId, "the node never learns the account");

            string nonce = Ids.New();
            DbResult<long> s = agent.Database.Save(g.Value.Token, g.Value.Record.Version, S("{\"a\":2}", nonce), 0, 0);
            Assert.IsTrue(s.IsOk, s.ToString());
            Assert.AreEqual(g.Value.Record.Version + 1, s.Value);
            Assert.AreEqual("{\"a\":2}", rig.Db.GetCharacter(c.Id).Section("inventory"), "the hub's database holds it");

            Assert.AreEqual(DbStatus.Ok, agent.Database.RenewLease(g.Value.Token, 0, 0));
            CharacterRecord h = agent.Database.GetCharacterHeader(c.Id);
            Assert.AreEqual(s.Value, h.Version);
            Assert.AreEqual(nonce, h.LastNonce);
            Assert.IsNotNull(h.Lease);
            Assert.IsTrue(h.Lease.Host.Same(host));
            Assert.AreEqual(0, h.Sections.Count, "a header has no sections");

            Assert.AreEqual(DbStatus.Ok, agent.Database.Release(g.Value.Token, s.Value, S("{\"final\":3}"), 0));
            CharacterRecord after = rig.Db.GetCharacter(c.Id);
            Assert.IsNull(after.Lease);
            Assert.AreEqual("{\"final\":3}", after.Section("inventory"));
            Assert.AreEqual(1, Executed(RpcOp.AcquireLease));
            Assert.AreEqual(1, Executed(RpcOp.Save));
            Assert.AreEqual(1, Executed(RpcOp.Release));
        }

        [Test]
        public void GetCharacter_IsTheHeader_NoSectionsNoAccount_AndNullForACharacterTheHubWillNotShow()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            CharacterRecord full = agent.Database.GetCharacter(l.CharacterId);
            Assert.AreEqual(l.Version, full.Version);
            Assert.AreEqual(0, full.Sections.Count);
            Assert.AreEqual("", full.AccountId);
            CharacterRecord notMine = rig.NewCharacter();
            Assert.IsNull(agent.Database.GetCharacterHeader(notMine.Id), "Refused(NotHeld) reads as 'not there'");
            Assert.IsNull(agent.Database.GetCharacterHeader(new string('f', 32)), "unknown to the hub");
            Assert.IsNull(agent.Database.GetCharacterHeader("not-an-id"), "never even asked");
        }

        [Test]
        public void ADatabaseCallOnTheMainThread_IsCounted_AndRefusedBeforeAnythingIsSent_WhenTheGlueAsksForIt_TheAuditNeverBlocks()
        {
            NodeHubRig.Leased l = rig.Lease(agent);                       // taken before the guard is armed
            agent.Database.MainThreadId = Thread.CurrentThread.ManagedThreadId;
            Assert.AreEqual(0L, agent.Database.MainThreadCalls);
            // allowed by default (a counter and a log line say that the glue is wrong: the game would freeze while the hub is slow)
            Assert.AreEqual(DbStatus.Ok, agent.Database.RenewLease(l.Token, 0, 0));
            Assert.AreEqual(1L, agent.Database.MainThreadCalls);
            int sent = rig.RequestCount;
            agent.Database.ThrowOnMainThread = true;
            Assert.Throws<InvalidOperationException>(() => agent.Database.RenewLease(l.Token, 0, 0), "a deployment that wants it refuses the call");
            Assert.Throws<InvalidOperationException>(() => agent.Database.GetCharacterHeader(l.CharacterId));
            Assert.AreEqual(3L, agent.Database.MainThreadCalls);
            Assert.AreEqual(sent, rig.RequestCount, "a refused call sends nothing");
            // another thread is what the call is meant for
            Assert.AreEqual(DbStatus.Ok, Await(Async(() => agent.Database.RenewLease(l.Token, 0, 0))));
            Assert.AreEqual(3L, agent.Database.MainThreadCalls, "a pool thread is not the main thread");
            // an audit line never waits for the hub: it is allowed on the main thread, always
            Assert.DoesNotThrow(() => agent.Database.Audit("test.info", null, "a", "s", "from the main thread", 0));
            Assert.AreEqual(3L, agent.Database.MainThreadCalls);
        }

        [Test]
        public void TheSessionManager_RunsOverTheRemoteDatabase_OpenSaveClose()
        {
            CharacterRecord c = rig.NewCharacter();
            SessionManager sm = SessionManager.Adopt(agent.Database, agent.Identity, null, agent.CreatePersistenceOptions());
            OpenResult open = sm.Open("pseudonym-1", c.Id, "city");
            Assert.IsTrue(open.IsOk, open.Status + " " + open.Message);
            SaveOutcome save = sm.Save(open.Session, new Dictionary<string, string> { { "inventory", "{\"through\":\"sessionmanager\"}" } }, true);
            Assert.IsTrue(save.IsOk, save.Status + " " + save.Message);
            Assert.AreEqual("{\"through\":\"sessionmanager\"}", rig.Db.GetCharacter(c.Id).Section("inventory"));
            SaveOutcome close = sm.Close(open.Session, new Dictionary<string, string> { { "inventory", "{\"closed\":true}" } });
            Assert.IsTrue(close.IsOk, close.Status + " " + close.Message);
            Assert.IsNull(rig.Db.GetCharacter(c.Id).Lease);
            Assert.AreEqual("{\"closed\":true}", rig.Db.GetCharacter(c.Id).Section("inventory"));
            Assert.AreEqual(0, sm.Stats.Faults);
        }

        // ------------------------------------------------------------------ statuses and outcomes
        [TestCase(DbStatus.Fenced)]
        [TestCase(DbStatus.Conflict)]
        [TestCase(DbStatus.Frozen)]
        [TestCase(DbStatus.NotFound)]
        [TestCase(DbStatus.Held)]
        [TestCase(DbStatus.InTransit)]
        [TestCase(DbStatus.Banned)]
        [TestCase(DbStatus.Unavailable)]
        [TestCase(DbStatus.Throttled)]
        [TestCase(DbStatus.Denied)]
        [TestCase(DbStatus.TooLarge)]
        [TestCase(DbStatus.PolicyViolation)]
        [TestCase(DbStatus.Invalid)]
        public void EveryDatabaseStatusTheHubCanAnswer_ArrivesAsItself_ForASave(DbStatus status)
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            rig.Script = r => r.Request.Op == RpcOp.Save ? new HubFault { Kind = HubFaultKind.AnswerStatus, Status = status } : HubFault.None;
            DbResult<long> res = agent.Database.Save(l.Token, l.Version, S("x"), 0, 0);
            Assert.AreEqual(status, res.Status);
            Assert.IsFalse(res.IsOk);
            Assert.IsNotEmpty(res.Message, "a fixed text of the node's own");
            Assert.AreEqual(l.Version, rig.Db.GetCharacterHeader(l.CharacterId).Version, "nothing was written: the status was scripted");
        }

        [Test]
        public void ASaveManyFailure_CarriesTheIndex()
        {
            NodeHubRig.Leased a = rig.Lease(agent);
            NodeHubRig.Leased b = rig.Lease(agent);
            rig.Script = r => r.Request.Op == RpcOp.SaveMany ? new HubFault { Kind = HubFaultKind.AnswerStatus, Status = DbStatus.Conflict } : HubFault.None;
            var items = new List<SaveItem>
            {
                new SaveItem { Token = a.Token, ExpectedVersion = a.Version, Set = S("a") },
                new SaveItem { Token = b.Token, ExpectedVersion = b.Version, Set = S("b") },
            };
            DbResult<List<long>> res = agent.Database.SaveMany(items, 0, 0);
            Assert.AreEqual(DbStatus.Conflict, res.Status);
            Assert.AreEqual(-1, res.Index);
        }

        [TestCase(RpcOutcome.Busy, RefuseReason.None)]
        [TestCase(RpcOutcome.Expired, RefuseReason.None)]
        public void ABusyOrExpiredAnswer_IsThrottled_NothingRan_NeverLost(RpcOutcome outcome, RefuseReason reason)
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            rig.Script = r => r.Request.Op == RpcOp.Save ? new HubFault { Kind = HubFaultKind.AnswerNotRun, Outcome = outcome, Refuse = reason } : HubFault.None;
            var ex = Assert.Throws<DbThrottledException>(() => agent.Database.Save(l.Token, l.Version, S("x"), 0, 0));
            Assert.IsFalse(ex.OutcomeUnknown, "it did not run, so the caller may simply try again later");
        }

        [TestCase(RefuseReason.Frozen, DbStatus.Denied)]
        [TestCase(RefuseReason.NotHeld, DbStatus.Denied)]
        [TestCase(RefuseReason.Role, DbStatus.Denied)]
        [TestCase(RefuseReason.Draining, DbStatus.Denied)]
        [TestCase(RefuseReason.Maintenance, DbStatus.Denied)]
        [TestCase(RefuseReason.Invalid, DbStatus.Invalid)]
        [TestCase(RefuseReason.Budget, DbStatus.Throttled)]
        public void ARefusal_IsAStatusAboutTheCaller_NeverASessionLostSignal(RefuseReason reason, DbStatus expected)
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            rig.Script = r => r.Request.Op == RpcOp.Save ? new HubFault { Kind = HubFaultKind.AnswerNotRun, Outcome = RpcOutcome.Refused, Refuse = reason } : HubFault.None;
            DbResult<long> res = agent.Database.Save(l.Token, l.Version, S("x"), 0, 0);
            Assert.AreEqual(expected, res.Status);
            Assert.AreNotEqual(DbStatus.Fenced, res.Status, "Denied and Throttled are non-terminal: only Fenced and NotFound say the lease is gone");
            Assert.AreNotEqual(DbStatus.NotFound, res.Status);
        }

        // ------------------------------------------------------------------ the exactly-once rules over a real link
        [Test]
        public void ADelayedAnswer_IsAskedAbout_AndTheStoredResultIsUsed_TheOperationRanOnce()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(RpcOp.Save, HubFault.Of(HubFaultKind.DelayResponse, 1500)); // T_rpc is 300 ms: the node asks long before the answer comes
            DbResult<long> r = agent.Database.Save(l.Token, l.Version, S("slow", nonce), 0, 0);
            Assert.IsTrue(r.IsOk, r.ToString());
            Assert.AreEqual(l.Version + 1, r.Value);
            Assert.GreaterOrEqual(rig.CountReceived<LinkResolveRequest>(), 1, "no answer within T_rpc: the node asked what became of the request");
            Assert.AreEqual(1, Executed(RpcOp.Save, nonce));
            Assert.IsTrue(NodeKit.WaitFor(() => agent.Rpc.Unexpected >= 1, 5000), "the original answer arrives late and is ignored: the result that was used cannot change");
            Assert.AreEqual(1, Executed(RpcOp.Save, nonce));
        }

        [Test]
        public void ALostAnswer_IsRecoveredByResolve_TheOperationRanOnce()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(RpcOp.Save, HubFault.Of(HubFaultKind.ExecuteDropResponse));
            DbResult<long> r = agent.Database.Save(l.Token, l.Version, S("lost-answer", nonce), 0, 0);
            Assert.IsTrue(r.IsOk, r.ToString());
            Assert.AreEqual(l.Version + 1, r.Value);
            Assert.AreEqual(1, Executed(RpcOp.Save, nonce));
            Assert.AreEqual(1, rig.ReceivedOf<LinkRequest>().Count(q => q.Op == RpcOp.Save), "an executed request is never sent again");
            Assert.GreaterOrEqual(metrics.Count("sm_node_resolve_total{result=\"executed\"}"), 1);
        }

        [Test]
        public void ALostRequest_IsResolvedAsNotExecuted_AndSentAgainAsANewRequest_TheOperationRanOnce()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(RpcOp.Save, HubFault.Of(HubFaultKind.DropRequest));
            DbResult<long> r = agent.Database.Save(l.Token, l.Version, S("lost-request", nonce), 0, 0);
            Assert.IsTrue(r.IsOk, r.ToString());
            Assert.AreEqual(l.Version + 1, r.Value);
            Assert.AreEqual(1, Executed(RpcOp.Save, nonce));
            List<LinkRequest> saves = rig.ReceivedOf<LinkRequest>().Where(q => q.Op == RpcOp.Save).ToList();
            Assert.AreEqual(2, saves.Count, "the first copy was lost, the second is a NEW request");
            Assert.Less(saves[0].RequestId, saves[1].RequestId);
            Assert.AreEqual(nonce, ((RpcSave)saves[1].Body).Set.Nonce, "the same write");
            Assert.GreaterOrEqual(metrics.Count("sm_node_resolve_total{result=\"not_executed\"}"), 1);
        }

        [Test]
        public void ARequestStillRunningAtTheHub_IsAskedAboutAgain_NotRepeated()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(RpcOp.Save, HubFault.Of(HubFaultKind.Hold, 1200));
            DbResult<long> r = agent.Database.Save(l.Token, l.Version, S("held", nonce), 0, 0);
            Assert.IsTrue(r.IsOk, r.ToString());
            Assert.GreaterOrEqual(metrics.Count("sm_node_resolve_total{result=\"in_flight\"}"), 2, "InFlight: ask again, and again");
            Assert.AreEqual(1, rig.ReceivedOf<LinkRequest>().Count(q => q.Op == RpcOp.Save), "an in-flight request is never sent a second time");
            Assert.AreEqual(1, Executed(RpcOp.Save, nonce));
        }

        [Test]
        public void ADuplicateDelivery_IsIgnored_TheCallerSeesOneResult()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            FaultFirst(RpcOp.Save, HubFault.Of(HubFaultKind.DuplicateResponse));
            DbResult<long> r = agent.Database.Save(l.Token, l.Version, S("dup"), 0, 0);
            Assert.IsTrue(r.IsOk);
            Assert.IsTrue(NodeKit.WaitFor(() => agent.Rpc.Unexpected >= 1), "the second copy of the answer was counted as unexpected and dropped");
            DbResult<long> next = agent.Database.Save(l.Token, r.Value, S("after"), 0, 0);
            Assert.IsTrue(next.IsOk, "the duplicate changed nothing");
        }

        [TestCase(HubFaultKind.CloseBeforeExecute, RpcOp.Save)]
        [TestCase(HubFaultKind.CloseAfterExecute, RpcOp.Save)]
        [TestCase(HubFaultKind.CloseAfterResponse, RpcOp.Save)]
        [TestCase(HubFaultKind.CloseBeforeExecute, RpcOp.Release)]
        [TestCase(HubFaultKind.CloseAfterExecute, RpcOp.Release)]
        [TestCase(HubFaultKind.CloseAfterResponse, RpcOp.Release)]
        [TestCase(HubFaultKind.CloseBeforeExecute, RpcOp.RenewLease)]
        [TestCase(HubFaultKind.CloseAfterExecute, RpcOp.RenewLease)]
        [TestCase(HubFaultKind.CloseAfterResponse, RpcOp.RenewLease)]
        public void ALinkClosedAtEveryMessageBoundary_NeverRunsAWriteTwice_AndTheCallerGetsTheRealAnswer(HubFaultKind kind, RpcOp op)
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(op, HubFault.Of(kind));
            long linksBefore = agent.Hub.LinksEstablished;
            DbStatus status;
            if (op == RpcOp.Save)
                status = agent.Database.Save(l.Token, l.Version, S("boundary", nonce), 0, 0).Status;
            else if (op == RpcOp.Release)
                status = agent.Database.Release(l.Token, l.Version, S("boundary", nonce), 0);
            else
                status = agent.Database.RenewLease(l.Token, 0, 0);
            Assert.AreEqual(DbStatus.Ok, status, kind + " on " + op);
            if (op == RpcOp.Save || op == RpcOp.Release)
                Assert.AreEqual(1, Executed(op, nonce), "the write ran exactly once");
            else
                Assert.GreaterOrEqual(Executed(op), 1, "a renewal is idempotent: it may run again, never fail");
            if (kind != HubFaultKind.CloseAfterResponse)
                Assert.IsTrue(NodeKit.WaitFor(() => agent.Hub.LinksEstablished >= linksBefore + 1), "the link was re-established");
            if (op == RpcOp.Save)
                Assert.AreEqual(l.Version + 1, rig.Db.GetCharacterHeader(l.CharacterId).Version, "stored once");
        }

        // ------------------------------------------------------------------ Unknown: a hub that restarted and forgot
        [Test]
        public void AHubThatRestartsAfterASaveLanded_Unknown_TheNodeReadsFirst_AndAdoptsTheVersion_NeverRepeatsIt()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(RpcOp.Save, HubFault.Of(HubFaultKind.ExecuteDropResponse));
            Task<DbResult<long>> t = Async(() => agent.Database.Save(l.Token, l.Version, S("landed-then-restart", nonce), 0, 0));
            Assert.IsTrue(NodeKit.WaitFor(() => Executed(RpcOp.Save, nonce) == 1), "the hub executed it");
            rig.Restart();
            DbResult<long> r = Await(t);
            Assert.IsTrue(r.IsOk, r.ToString());
            Assert.AreEqual(l.Version + 1, r.Value, "the version the stored write has");
            Assert.AreEqual(1, Executed(RpcOp.Save, nonce), "NEVER blind-resent: a non-idempotent write is read first");
            Assert.GreaterOrEqual(metrics.Count("sm_node_resolve_total{result=\"unknown\"}"), 1);
            Assert.GreaterOrEqual(metrics.Count("sm_node_reconcile_total{result=\"landed\"}"), 1);
        }

        [Test]
        public void AHubThatRestartsBeforeASaveRan_Unknown_TheNodeReadsFirst_ThenSendsItAgainOnce()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(RpcOp.Save, HubFault.Of(HubFaultKind.DropRequest));
            Task<DbResult<long>> t = Async(() => agent.Database.Save(l.Token, l.Version, S("never-ran-then-restart", nonce), 0, 0));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkRequest>().Any(q => q.Op == RpcOp.Save)), "the (doomed) request reached the hub");
            rig.Restart();
            DbResult<long> r = Await(t);
            Assert.IsTrue(r.IsOk, r.ToString());
            Assert.AreEqual(l.Version + 1, r.Value);
            Assert.AreEqual(1, Executed(RpcOp.Save, nonce), "it ran once, from the second copy");
            Assert.GreaterOrEqual(metrics.Count("sm_node_reconcile_total{result=\"notlanded\"}"), 1);
        }

        [Test]
        public void AHubThatRestartsAfterAReleaseLanded_Unknown_TheHeaderProvesIt_TheAnswerIsOk()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(RpcOp.Release, HubFault.Of(HubFaultKind.ExecuteDropResponse));
            Task<DbStatus> t = Async(() => agent.Database.Release(l.Token, l.Version, S("bye", nonce), 0));
            Assert.IsTrue(NodeKit.WaitFor(() => Executed(RpcOp.Release, nonce) == 1));
            rig.Restart();
            Assert.AreEqual(DbStatus.Ok, Await(t), "the lease is gone at our epoch: the lost answer was Ok");
            Assert.AreEqual(1, Executed(RpcOp.Release, nonce));
            Assert.IsNull(rig.Db.GetCharacterHeader(l.CharacterId).Lease);
        }

        [Test]
        public void AHubThatWillNotShowTheHeaderAfterARelease_MakesALandedReleaseLookGone_NeverALostWrite()
        {
            // CLUSTER_WIRE: the header is shown only for a character the node holds. If the hub does not count a character the node JUST released, the node cannot prove that its Release landed, and says
            // what is true either way: it no longer holds the character (Fenced). The data is stored; the session layer ends the logout as lost without a write being lost.
            rig.ShowHeaderAfterRelease = false;
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(RpcOp.Release, HubFault.Of(HubFaultKind.ExecuteDropResponse));
            Task<DbStatus> t = Async(() => agent.Database.Release(l.Token, l.Version, S("bye", nonce), 0));
            Assert.IsTrue(NodeKit.WaitFor(() => Executed(RpcOp.Release, nonce) == 1));
            rig.Restart();
            Assert.AreEqual(DbStatus.Fenced, Await(t));
            Assert.AreEqual(1, Executed(RpcOp.Release, nonce), "never sent again");
            Assert.AreEqual("bye", rig.Db.GetCharacter(l.CharacterId).Section("inventory"), "and the final state IS stored");
        }

        [Test]
        public void AHubThatRestartsBeforeAReleaseRan_Unknown_TheLeaseIsStillOurs_TheReleaseIsSentAgain()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(RpcOp.Release, HubFault.Of(HubFaultKind.DropRequest));
            Task<DbStatus> t = Async(() => agent.Database.Release(l.Token, l.Version, S("bye", nonce), 0));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkRequest>().Any(q => q.Op == RpcOp.Release)));
            rig.Restart();
            Assert.AreEqual(DbStatus.Ok, Await(t));
            Assert.AreEqual(1, Executed(RpcOp.Release, nonce));
            Assert.IsNull(rig.Db.GetCharacterHeader(l.CharacterId).Lease);
        }

        [Test]
        public void AHubThatRestartsAfterABeginTransferLanded_Unknown_TheTransferIdIsReadBack_NotBegunTwice()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            FaultFirst(RpcOp.BeginTransfer, HubFault.Of(HubFaultKind.ExecuteDropResponse));
            var dest = new HostRef("city-2", 1, "city");
            Task<DbResult<TransferTicket>> t = Async(() => agent.Database.BeginTransfer(l.Token, l.Version, S("handoff", nonce), dest, 0, 0, null));
            Assert.IsTrue(NodeKit.WaitFor(() => Executed(RpcOp.BeginTransfer, nonce) == 1));
            rig.Restart();
            DbResult<TransferTicket> r = Await(t);
            Assert.IsTrue(r.IsOk, r.ToString());
            CharacterRecord stored = rig.Db.GetCharacterHeader(l.CharacterId);
            Assert.IsNotNull(stored.Transfer);
            Assert.AreEqual(stored.Transfer.Id, r.Value.TransferId, "the id the hub made, read back");
            Assert.AreEqual(1, Executed(RpcOp.BeginTransfer, nonce));
        }

        [Test]
        public void AHubThatRestartsAfterAnAcquireLanded_Unknown_TheRepeatIsSafe_TheSameGrantComesBack()
        {
            CharacterRecord c = rig.NewCharacter();
            HostIdentity id = agent.Identity;
            var host = new HostRef(id.ServerId, id.Generation, "city");
            FaultFirst(RpcOp.AcquireLease, HubFault.Of(HubFaultKind.ExecuteDropResponse));
            Task<DbResult<LeaseGrant>> t = Async(() => agent.Database.AcquireLease(c.Id, "p", host, 0, 0));
            Assert.IsTrue(NodeKit.WaitFor(() => Executed(RpcOp.AcquireLease) == 1));
            rig.Restart();
            DbResult<LeaseGrant> g = Await(t);
            Assert.IsTrue(g.IsOk, g.ToString());
            Assert.AreEqual(rig.Db.GetCharacterHeader(c.Id).Lease.Epoch, g.Value.Token.Epoch, "the lease the first copy took");
            Assert.AreEqual(2, Executed(RpcOp.AcquireLease), "idempotent: repeating it is allowed (and safe)");
        }

        // ------------------------------------------------------------------ two writers
        [Test]
        public void AVersionNothingOfTheNodeExplains_WhileItsLeaseIsItsOwn_IsCorruption_Alarmed_AndNeverALoop()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            var corruptions = new List<NodeCorruption>();
            agent.Corruption += corruptions.Add;
            // a second writer with the node's own valid token (what a compromised process, or a bug, looks like): the version moves behind the node's back
            DbResult<long> foreign = rig.Db.Save(l.Token, l.Version, S("the-other-writer"), rig.HubNow, 45_000);
            Assert.IsTrue(foreign.IsOk, foreign.ToString());
            int savesBefore = Executed(RpcOp.Save);
            DbResult<long> r = agent.Database.Save(l.Token, l.Version, S("mine"), 0, 0);
            Assert.AreEqual(DbStatus.Conflict, r.Status);
            Assert.AreEqual(1, agent.Database.Corruptions);
            Assert.IsTrue(NodeKit.WaitFor(() => { agent.Pump(); return corruptions.Count == 1; }), "the node-level alarm is raised from Pump");
            Assert.AreEqual(l.CharacterId, corruptions[0].CharacterId);
            Assert.AreEqual(1, Executed(RpcOp.Save) - savesBefore, "ONE save was sent: no loop");
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReportsCopy().Any(s => s.StartsWith("NodeAnomaly", StringComparison.Ordinal))), "the hub is told, as a hint it weighs");
            Assert.AreEqual(1, metrics.Count("sm_node_corruption_total"));
        }

        [Test]
        public void AVersionAnEarlierWriteOfTheNodeExplains_IsAnOrdinaryConflict_NotCorruption()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            DbResult<long> first = agent.Database.Save(l.Token, l.Version, S("first"), 0, 0);
            Assert.IsTrue(first.IsOk);
            // the session layer sends a write that was based on the OLD version (an unanswered earlier write of its own landed late)
            DbResult<long> stale = agent.Database.Save(l.Token, l.Version, S("second"), 0, 0);
            Assert.AreEqual(DbStatus.Conflict, stale.Status);
            Assert.AreEqual(0, agent.Database.Corruptions, "the stored version is explained by a nonce this node sent");
        }

        [Test]
        public void ASaveRefusedByAStaleToken_OfAnotherNodesLease_IsFenced_NotCorruption()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            // somebody else takes the character over (the lease runs out and another node acquires it)
            rig.Db.Release(l.Token, l.Version, null, rig.HubNow);
            DbResult<LeaseGrant> other = rig.Db.AcquireLease(l.CharacterId, rig.Db.GetCharacter(l.CharacterId).AccountId, new HostRef("city-2", 1, "city"), rig.HubNow, 45_000);
            Assert.IsTrue(other.IsOk, other.ToString());
            DbResult<long> r = agent.Database.Save(l.Token, l.Version, S("zombie"), 0, 0);
            Assert.AreEqual(DbStatus.Fenced, r.Status);
            Assert.AreEqual(0, agent.Database.Corruptions);
        }

        // ------------------------------------------------------------------ the link is down: queued, kept, dropped by the budget
        [Test]
        public void SavesQueuedWhileTheHubIsDown_AreKept_AndSentAfterTheReconnect_NoneLost_EachRanOnce()
        {
            var leases = Enumerable.Range(0, 6).Select(_ => rig.Lease(agent)).ToList();
            rig.Stop();
            Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Degraded, 10_000));
            var tasks = leases.Select((l, i) => Async(() => agent.Database.Save(l.Token, l.Version, S("while-down-" + i, "n" + Ids.New().Substring(1)), 0, 0))).ToList();
            Thread.Sleep(700);
            Assert.IsTrue(tasks.All(t => !t.IsCompleted), "the saves wait: they are neither failed nor lost");
            Assert.GreaterOrEqual(agent.Rpc.QueuedCount, 1);
            rig.Resume();
            for (int i = 0; i < leases.Count; i++)
            {
                DbResult<long> r = Await(tasks[i]);
                Assert.IsTrue(r.IsOk, "save " + i + ": " + r);
                Assert.AreEqual(leases[i].Version + 1, r.Value);
                Assert.AreEqual("while-down-" + i, rig.Db.GetCharacter(leases[i].CharacterId).Section("inventory"));
            }
            Assert.AreEqual(6, Executed(RpcOp.Save), "each ran once");
            Assert.AreEqual(0, agent.Rpc.QueuedCount);
        }

        [Test]
        public void ARequestWhoseBudgetPassedWhileTheLinkWasDown_IsDroppedLocally_NeverSentLater()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            rig.Stop();
            Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Degraded, 10_000));
            agent.Dispose();
            agent = rig.StartAgent(rig.Mint("city-2", NodeRole.City, 2), o => { o.ControlCallBudgetMs = 300; o.StartupBudgetMs = 0; }, null, false);
            long t0 = MonotonicClock.NowMs();
            var ex = Assert.Throws<DbUnavailableException>(() => agent.Database.GetCharacterHeader(l.CharacterId));
            Assert.IsFalse(ex.OutcomeUnknown, "it was never sent: nothing can have happened");
            Assert.Less(MonotonicClock.NowMs() - t0, 3000);
            Assert.AreEqual(0, agent.Rpc.QueuedCount, "dropped locally");
            rig.Resume();
            Assert.IsTrue(agent.WaitForWelcome(10_000));
            Thread.Sleep(400);
            Assert.AreEqual(0, rig.ReceivedOf<LinkRequest>().Count(q => q.Op == RpcOp.GetCharacterHeader), "a request whose caller had given up never reaches the hub");
        }

        // ------------------------------------------------------------------ bounds and caps
        [Test]
        public void NoMoreThanMaxInFlightRequestsAreOutstandingAtTheHub()
        {
            agent.Dispose();
            agent = rig.StartAgent(rig.Mint("city-2", NodeRole.City, 2), o => { o.MaxInFlight = 4; o.ControlCallBudgetMs = 10_000; o.Metrics = metrics; });
            var leases = Enumerable.Range(0, 16).Select(_ => rig.Lease(agent)).ToList();
            rig.Script = r => r.Request.Op == RpcOp.RenewLease ? HubFault.Of(HubFaultKind.Hold, 120) : HubFault.None;
            var tasks = leases.Select(l => Async(() => agent.Database.RenewLease(l.Token, 0, 0))).ToList();
            foreach (Task<DbStatus> t in tasks)
                Assert.AreEqual(DbStatus.Ok, Await(t));
            Assert.LessOrEqual(rig.MaxHeldSeen, 4, "the node never has more requests outstanding than its cap");
            Assert.GreaterOrEqual(rig.MaxHeldSeen, 2, "(and it does use the room it has)");
        }

        [Test]
        public void TheRequestsOfALinkAreCarriedWithStrictlyIncreasingIds_AndRelativeDeadlines()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            FaultFirst(RpcOp.Save, HubFault.Of(HubFaultKind.DropRequest));
            Assert.IsTrue(agent.Database.Save(l.Token, l.Version, S("a"), 0, 0).IsOk);
            rig.KillLinks();
            Assert.IsTrue(agent.Database.RenewLease(l.Token, 0, 0) == DbStatus.Ok);
            Assert.IsNotNull(agent.Database.GetCharacterHeader(l.CharacterId));
            List<LinkRequest> all = rig.ReceivedOf<LinkRequest>().ToList();
            Assert.GreaterOrEqual(all.Count, 5);
            for (int i = 1; i < all.Count; i++)
                Assert.Greater(all[i].RequestId, all[i - 1].RequestId, "ids only ever increase, across retries and links");
            foreach (LinkRequest q in all)
            {
                Assert.GreaterOrEqual(q.DeadlineMs, 1u);
                Assert.LessOrEqual(q.DeadlineMs, 300u, "never more than T_rpc (the hub's announced 300 ms): the hub may START it that long");
                Assert.Less(q.AckedUpTo, q.RequestId);
            }
        }

        [Test]
        public void TheHeartbeatCarriesTheAckedUpTo_AndTheHubForgetsWhatTheNodeHasProcessed()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            for (int i = 0; i < 5; i++)
                Assert.IsTrue(agent.Database.RenewLease(l.Token, 0, 0) == DbStatus.Ok);
            ulong last = agent.Rpc.LastRequestId;
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkHeartbeat>().Any(h => h.AckedUpTo == last), 10_000), "a heartbeat reports the highest settled id");
            NodeHubRig.Slot slot = rig.SlotOf("city-1");
            Assert.IsTrue(NodeKit.WaitFor(() => slot.AckedUpTo >= last), "the hub saw the ack");
            Assert.IsTrue(NodeKit.WaitFor(() => rig.RememberedResults("city-1", last) == 0), "and dropped the results it was allowed to forget");
        }

        // ------------------------------------------------------------------ the node is never trusted to be somebody else, and never trusts a hub's wrong answer
        [Test]
        public void ACallForAnotherProcess_IsRefusedLocally_NothingIsSent()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            int before = rig.CountReceived<LinkRequest>();
            var foreignHost = new HostRef("city-2", agent.Identity.Generation, "city");
            var foreignToken = new LeaseToken(l.CharacterId, foreignHost, l.Token.Epoch);
            Assert.AreEqual(DbStatus.Invalid, agent.Database.RenewLease(foreignToken, 0, 0));
            Assert.AreEqual(DbStatus.Invalid, agent.Database.Save(foreignToken, l.Version, S("x"), 0, 0).Status);
            Assert.AreEqual(DbStatus.Invalid, agent.Database.AcquireLease(l.CharacterId, "p", foreignHost, 0, 0).Status);
            Assert.AreEqual(DbStatus.Invalid, agent.Database.AcceptTransfer(l.CharacterId, Ids.New(), foreignHost, 0, 0, "").Status);
            var wrongGeneration = new HostRef(agent.Identity.ServerId, agent.Identity.Generation + 1, "city");
            Assert.AreEqual(DbStatus.Invalid, agent.Database.AcquireLease(l.CharacterId, "p", wrongGeneration, 0, 0).Status);
            Assert.AreEqual(before, rig.CountReceived<LinkRequest>(), "nothing left the node");
        }

        [Test]
        public void ATransferSecretOrHashChosenByTheNode_IsRefused_OnlyTheHubMakesThose()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            int before = rig.CountReceived<LinkRequest>();
            var protection = new TransferProtection { TransferId = Ids.New(), SecretHash = new string('a', 64) };
            DbResult<TransferTicket> r = agent.Database.BeginTransfer(l.Token, l.Version, S("x"), new HostRef("city-2", 1, "city"), 0, 0, protection);
            Assert.AreEqual(DbStatus.Invalid, r.Status);
            Assert.AreEqual(before, rig.CountReceived<LinkRequest>());
        }

        [Test]
        public void AGrantForAnotherProcess_IsNeverUsed_ItIsASecurityEventAndTheOutcomeIsUnknown()
        {
            CharacterRecord c = rig.NewCharacter();
            var log = new NodeTestLog();
            agent.Dispose();
            agent = rig.StartAgent(rig.Mint("city-2", NodeRole.City, 2), o => { o.LogSink = log; o.ControlCallBudgetMs = 5000; });
            HostIdentity id = agent.Identity;
            rig.Script = r => r.Request.Op == RpcOp.AcquireLease ? new HubFault
            {
                Kind = HubFaultKind.Override,
                Override = q =>
                {
                    var lease = new LinkLease(new HostRef("city-1", 1, "city"), 1, LeaseState.Active, 30_000);
                    var ch = new LinkCharacter(c.Id, "pseud", "Hero", 1, 1, "", "", lease, null, null, null);
                    return LinkResponse.Executed(q.RequestId, q.Op, DbStatus.Ok, new RpcGrantResult(new LinkGrant(ch, "")));
                },
            } : HubFault.None;
            var ex = Assert.Throws<DbUnavailableException>(() => agent.Database.AcquireLease(c.Id, "p", new HostRef(id.ServerId, id.Generation, "city"), 0, 0));
            Assert.IsTrue(ex.OutcomeUnknown, "it may have taken a lease for somebody: the caller must look");
            Assert.IsTrue(log.Contains("Security"));
            Assert.IsFalse(agent.Database.TryGetLeaseConfirmation(c.Id, out _, out _), "no authority was recorded from a grant that is not ours");
        }

        [Test]
        public void AnAnswerForAnotherRequestId_IsUnexpected_AndDoesNotResolveTheRealOne()
        {
            agent.Dispose();
            agent = rig.StartAgent(rig.Mint("city-2", NodeRole.City, 2), o => { o.WriteCallBudgetMs = 1500; o.Metrics = metrics; });
            NodeHubRig.Leased l2 = rig.Lease(agent);
            rig.Script = r => r.Request.Op == RpcOp.Save ? new HubFault
            {
                Kind = HubFaultKind.Override,
                Override = q => LinkResponse.Executed(q.RequestId + 1000, q.Op, DbStatus.Ok, new RpcSaveResult(99, 1000)),
            } : HubFault.None;
            var ex = Assert.Throws<DbUnavailableException>(() => agent.Database.Save(l2.Token, l2.Version, S("x"), 0, 0));
            Assert.IsTrue(ex.OutcomeUnknown);
            Assert.GreaterOrEqual(agent.Rpc.Unexpected, 1L);
            Assert.AreEqual(NodeState.Live, agent.State, "an answer nobody asked for does not take the link down");
        }

        [Test]
        public void AnAnswerForAnotherOperation_IsAViolation_TheLinkIsClosed_AndTheNodeComesBack()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            long linksBefore = agent.Hub.LinksEstablished;
            FaultFirst(RpcOp.RenewLease, new HubFault { Kind = HubFaultKind.Override, Override = q => LinkResponse.Executed(q.RequestId, RpcOp.Save, DbStatus.Ok, new RpcSaveResult(5, 1000)) });
            DbStatus st = agent.Database.RenewLease(l.Token, 0, 0);
            Assert.AreEqual(DbStatus.Ok, st, "after the violation the node reconnects, asks again and the hub answers properly");
            Assert.GreaterOrEqual(agent.Rpc.Violations, 1L);
            Assert.GreaterOrEqual(agent.Hub.LinksEstablished, linksBefore + 1);
        }

        // ------------------------------------------------------------------ the hand-off between two nodes
        [Test]
        public void ARedirectBetweenTwoNodes_BeginAndAccept_ThroughTheHub_NoSecretOrAddressVisible()
        {
            NodeAgent dest = rig.StartAgent(rig.Mint("city-2", NodeRole.City, 2));
            others.Add(dest);
            NodeHubRig.Leased l = rig.Lease(agent);
            var destRef = new HostRef("city-2", dest.Identity.Generation, "city");
            DbResult<TransferTicket> t = agent.Database.BeginTransfer(l.Token, l.Version, S("{\"moved\":1}"), destRef, 0, 0, null);
            Assert.IsTrue(t.IsOk, t.ToString());
            Assert.AreEqual(l.Version + 1, t.Value.Version);
            Assert.AreEqual(TransferState.Begun, t.Value.State);
            Assert.AreEqual("city-2", t.Value.ToServer);
            Assert.IsTrue(Ids.IsWellFormed(t.Value.TransferId));
            LinkRequest begin = rig.ReceivedOf<LinkRequest>().Last(q => q.Op == RpcOp.BeginTransfer);
            var body = (RpcBeginTransfer)begin.Body;
            Assert.AreEqual("city-2", body.DestNodeId, "the node names the destination by id only");
            Assert.AreEqual("", body.RunId);
            Assert.AreEqual(LinkRole.None, body.DestRole);
            DbResult<LeaseGrant> g = dest.Database.AcceptTransfer(l.CharacterId, t.Value.TransferId, destRef, 0, 0, "");
            Assert.IsTrue(g.IsOk, g.ToString());
            Assert.AreEqual("city-2", g.Value.Token.Host.ServerId);
            Assert.AreEqual("{\"moved\":1}", g.Value.Record.Section("inventory"));
            Assert.AreEqual("", g.Value.Record.AccountId);
            Assert.Greater(g.Value.Token.Epoch, l.Token.Epoch, "authority moved with a new epoch");
            DbResult<long> zombie = agent.Database.Save(l.Token, t.Value.Version, S("late"), 0, 0);
            Assert.AreNotEqual(DbStatus.Ok, zombie.Status, "the source can no longer write");
        }

        [Test]
        public void ABeginTransferToADungeon_CarriesTheRunId_AndToAnyCity_CarriesTheRole_NotAnId()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            rig.Script = r => r.Request.Op == RpcOp.BeginTransfer ? HubFault.Of(HubFaultKind.AnswerNotRun) : HubFault.None;
            Assert.Throws<DbThrottledException>(() => agent.Database.BeginTransfer(l.Token, l.Version, S("x"), new HostRef("dungeon-1", 1, "dungeon:run:abc"), 0, 0, null));
            Assert.Throws<DbThrottledException>(() => agent.Database.BeginTransfer(l.Token, l.Version, S("y"), new HostRef(RemoteCharacterDatabase.AnyCityServerId, 0, "city"), 0, 0, null));
            List<RpcBeginTransfer> bodies = rig.ReceivedOf<LinkRequest>().Where(q => q.Op == RpcOp.BeginTransfer).Select(q => (RpcBeginTransfer)q.Body).ToList();
            Assert.AreEqual(2, bodies.Count);
            Assert.AreEqual("dungeon-1", bodies[0].DestNodeId);
            Assert.AreEqual("run:abc", bodies[0].RunId, "the run id of the dungeon realm");
            Assert.AreEqual("", bodies[1].DestNodeId, "'any city' is a ROLE on the wire, never a made-up node id");
            Assert.AreEqual(LinkRole.City, bodies[1].DestRole);
        }

        // ------------------------------------------------------------------ audit
        [Test]
        public void Audit_IsAReport_NeverBlocks_IsBudgeted_AndKindsAreFromAClosedList()
        {
            NodeHubRig.Leased l = rig.Lease(agent);
            long t0 = MonotonicClock.NowMs();
            for (int i = 0; i < 200; i++)
                agent.Database.Audit("anticheat.speed", l.CharacterId, "acct-name", "forged-server-id", "detail " + i, 0);
            Assert.Less(MonotonicClock.NowMs() - t0, 2000, "fire and forget: 200 lines do not wait for the hub");
            Assert.Greater(agent.Database.AuditDropped, 100, "a local budget (a bucket of 40, 20 per second) drops the rest, counted");
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReportsCopy().Count >= 20));
            List<string> reports = rig.ReportsCopy();
            Assert.LessOrEqual(reports.Count, 60);
            Assert.IsTrue(reports.All(r => !r.Contains("forged-server-id") && !r.Contains("acct-name")), "no server id or account name of the node's choosing travels");
            Assert.IsTrue(reports.Any(r => r.StartsWith("Evidence|", StringComparison.Ordinal)));
        }

        [TestCase("conservation.delta", ReportKind.ConservationDelta)]
        [TestCase("anticheat.speed", ReportKind.Evidence)]
        [TestCase("cheat", ReportKind.Evidence)]
        [TestCase("client.flood", ReportKind.ClientAbuse)]
        [TestCase("node.anomaly", ReportKind.NodeAnomaly)]
        [TestCase("something.else", ReportKind.Info)]
        [TestCase("", ReportKind.Info)]
        public void TheKindOfAnAuditLine_IsOneOfTheClosedList(string kind, ReportKind expected) => Assert.AreEqual(expected, RemoteCharacterDatabase.KindOf(kind));

        // ------------------------------------------------------------------ the run allocation (city) and the run reports (dungeon)
        [Test]
        public void AllocateRun_MapsEveryAnswer_AndANodeThatMayNotAskNeverSends()
        {
            rig.AllocateScript = a => RpcAllocateRunResult.Ok("run:abc", "dungeon-1");
            RunAllocation ok = agent.AllocateRun("share-1", "preset-a", new[] { "p1", "p2" });
            Assert.IsTrue(ok.Answered);
            Assert.AreEqual(AllocateOutcome.Ok, ok.Outcome);
            Assert.AreEqual("run:abc", ok.RunId);
            Assert.AreEqual("dungeon-1", ok.DestNodeId);
            rig.AllocateScript = a => RpcAllocateRunResult.NoCapacity();
            Assert.AreEqual(AllocateOutcome.NoCapacity, agent.AllocateRun("share-2", "preset-a", new[] { "p1" }).Outcome);
            rig.AllocateScript = a => RpcAllocateRunResult.Refused(AllocateRefusal.MemberInRun);
            RunAllocation refused = agent.AllocateRun("share-3", "preset-a", new[] { "p1" });
            Assert.AreEqual(AllocateOutcome.Refused, refused.Outcome);
            Assert.AreEqual(AllocateRefusal.MemberInRun, refused.Refusal);
            rig.AllocateScript = a => RpcAllocateRunResult.Unknown();
            Assert.AreEqual(AllocateOutcome.Unknown, agent.AllocateRun("share-4", "preset-a", new[] { "p1" }).Outcome);
            RunAllocation bad = agent.AllocateRun("not a valid share key!", "preset-a", new[] { "p1" });
            Assert.IsFalse(bad.Answered, "an invalid request is refused locally");

            NodeAgent dungeon = rig.StartAgent(rig.Mint("dungeon-1", NodeRole.Dungeon, 1));
            others.Add(dungeon);
            int before = rig.CountReceived<LinkRequest>();
            RunAllocation wrongRole = dungeon.AllocateRun("share-5", "preset-a", new[] { "p1" });
            Assert.IsFalse(wrongRole.Answered);
            Assert.AreEqual(before, rig.CountReceived<LinkRequest>(), "a dungeon never sends AllocateRun: the hub would close the link");
        }

        [Test]
        public void RunReports_AreSentByADungeon_RefusedForACity_AndKeptForTheNextLink()
        {
            Assert.AreEqual(HubSendResult.NotAllowed, agent.ReportRunReady("run:abc"), "RunReady is a dungeon message");
            NodeAgent dungeon = rig.StartAgent(rig.Mint("dungeon-1", NodeRole.Dungeon, 1));
            others.Add(dungeon);
            Assert.AreEqual(HubSendResult.Queued, dungeon.ReportRunReady("run:abc"));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkRunReady>().Any(m => m.RunId == "run:abc")));
            rig.Stop();
            Assert.IsTrue(NodeKit.WaitFor(() => dungeon.State == NodeState.Degraded, 10_000));
            Assert.AreEqual(HubSendResult.Queued, dungeon.ReportRunEnded("run:abc", RunEndKind.Completed), "a report that must not be lost is kept while the link is down");
            int before = rig.ReceivedOf<LinkRunEnded>().Count;
            rig.Resume();
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkRunEnded>().Count > before, 10_000), "and delivered on the next link");
            Assert.AreEqual(RunEndKind.Completed, rig.ReceivedOf<LinkRunEnded>().Last().How);
        }
    }
}
#endif
