#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>One message the request machine put on the scripted link.</summary>
    internal sealed class ScriptedSent
    {
        public byte[] Bytes;
        public LinkPriority Priority;
        public ClusterMessage Message;
    }

    /// <summary>A link of our own for the request machine: records what is sent, decides whether there is room and what a send answers.</summary>
    internal sealed class ScriptedLink : IRpcLink
    {
        private readonly LinkRole role;
        public bool Open = true;
        public Func<LinkPriority, int, bool> Room = (p, b) => true;
        public EnqueueResult SendResult = EnqueueResult.Queued;
        public readonly List<ScriptedSent> Sent = new List<ScriptedSent>();

        public ScriptedLink(LinkRole role = LinkRole.City)
        {
            this.role = role;
        }

        public bool IsOpen => Open;

        public bool HasRoom(LinkPriority priority, int bytes) => Room(priority, bytes);

        public EnqueueResult Send(byte[] message, LinkPriority priority)
        {
            if (SendResult != EnqueueResult.Queued)
                return SendResult;
            // the hub's own decode: the real ACL for the role, strict canonical form
            Assert.IsTrue(LinkCodec.TryDecodeFromNode(message, role, null, out ClusterMessage m, out LinkDecodeError error), "the node sent something the hub would refuse: " + error);
            Sent.Add(new ScriptedSent { Bytes = message, Priority = priority, Message = m });
            return EnqueueResult.Queued;
        }

        public List<LinkRequest> Requests() => Sent.Select(s => s.Message).OfType<LinkRequest>().ToList();

        public List<LinkResolveRequest> Resolves() => Sent.Select(s => s.Message).OfType<LinkResolveRequest>().ToList();
    }

    /// <summary>The request machine, its manual clock and its scripted link.</summary>
    internal sealed class RpcRig
    {
        public const string Me = "city-1";
        public const long Gen = 4;
        public readonly ManualMonotonicClock Clock = new ManualMonotonicClock(10_000);
        public readonly ScriptedLink Link;
        public readonly RpcClient Client;
        public readonly NodeTestMetrics Metrics = new NodeTestMetrics();
        public readonly List<string> Violations = new List<string>();
        public readonly HashSet<string> OurNonces = new HashSet<string>(StringComparer.Ordinal);
        public readonly string CharId = new string('a', 32);
        public readonly string OtherCharId = new string('b', 32);

        public RpcRig(Action<NodeOptions> tune = null, LinkRole role = LinkRole.City, bool attach = true)
        {
            var o = new NodeOptions();
            tune?.Invoke(o);
            Link = new ScriptedLink(role);
            Client = new RpcClient(o, role, Clock, null, null, Metrics);
            Client.OnViolation = Violations.Add;
            if (attach)
                Client.Attach(Link);
        }

        public LinkToken Token(long epoch = 3, string realm = "city", string character = null) => new LinkToken(character ?? CharId, realm, epoch);

        public RpcReconcileContext Context() => new RpcReconcileContext { ServerId = Me, Generation = Gen, IsOurNonce = n => OurNonces.Contains(n) };

        public RpcCall Begin(RpcBody body, int budgetMs = 60_000, bool context = true, bool fireAndForget = false)
        {
            RpcCall c = Client.Begin(body, budgetMs, context ? Context() : null, fireAndForget);
            return c;
        }

        public RpcSave SaveBody(string nonce = null, long expected = 5, string character = null)
        {
            string n = nonce ?? Ids.New();
            OurNonces.Add(n);
            return new RpcSave(Token(3, "city", character), expected, SaveSet.Of(n, new Dictionary<string, string> { { "inventory", "{}" } }));
        }

        public RpcRenewLease RenewBody(string character = null) => new RpcRenewLease(Token(3, "city", character));

        public void Tick(long advanceMs = 0)
        {
            if (advanceMs > 0)
                Clock.Advance(advanceMs);
            Client.Tick();
        }

        public LinkRequest LastRequest() => Link.Requests().Last();

        public LinkRequest RequestFor(RpcOp op) => Link.Requests().Last(r => r.Op == op);

        public void Answer(ulong id, RpcOp op, DbStatus status, RpcResult body) => Client.OnResponse(LinkResponse.Executed(id, op, status, body));

        public void AnswerNotRun(ulong id, RpcOp op, RpcOutcome outcome, RefuseReason refuse = RefuseReason.None) => Client.OnResponse(LinkResponse.NotRun(id, op, outcome, refuse));

        public void Resolved(ulong id, ResolveState state, LinkResponse stored = null) => Client.OnResolved(new LinkResolved(id, state, stored));

        public static LinkCharacter Header(string character, long version, string lastNonce, LinkLease lease, LinkTransfer transfer = null, long epoch = 3) =>
            new LinkCharacter(character, "pseud-1", "Hero", version, epoch, lastNonce ?? "", "", lease, transfer, null, null);

        public static LinkLease Lease(string server = Me, long gen = Gen, string realm = "city", long epoch = 3, LeaseState state = LeaseState.Active, long remaining = 30_000) =>
            new LinkLease(new HostRef(server, gen, realm), epoch, state, remaining);
    }

    /// <summary>
    /// The request machine of the node (<see cref="RpcClient"/>) driven by hand: a manual monotonic clock, a scripted link and the hub's answers fed in one by one, so every rule of CLUSTER_SPEC E1 to E4 is checked deterministically
    /// (no sockets, no sleeping): ids, relative deadlines, priority classes, the outstanding cap, Resolve after T_rpc, the four resolve verdicts, the per-operation reconcile, orphans, bounds, terminal states.
    /// </summary>
    [TestFixture]
    public class ClusterNodeRpcMachineTests
    {
        // ------------------------------------------------------------------ ids, deadlines, classes
        [Test]
        public void AQueuedRequest_IsNotSentWithoutALink_AndIsSentOnceOneAttaches()
        {
            var rig = new RpcRig(attach: false);
            RpcCall call = rig.Begin(rig.RenewBody());
            rig.Tick();
            Assert.AreEqual(1, rig.Client.QueuedCount);
            Assert.AreEqual(0, rig.Link.Sent.Count);
            rig.Client.Attach(rig.Link);
            Assert.AreEqual(0, rig.Client.QueuedCount);
            Assert.AreEqual(1, rig.Client.InFlightCount);
            Assert.AreEqual(1UL, rig.LastRequest().RequestId);
            Assert.IsFalse(call.IsDone);
        }

        [Test]
        public void RequestIds_StrictlyIncreaseFromOne_AndAnUnsentRequestConsumesNone()
        {
            var rig = new RpcRig();
            rig.Link.SendResult = EnqueueResult.Closed;
            RpcCall a = rig.Begin(rig.RenewBody());
            rig.Tick();
            Assert.AreEqual(0, rig.Link.Sent.Count);
            Assert.AreEqual(1, rig.Client.QueuedCount, "a closed link keeps the request for the next one");
            Assert.AreEqual(0UL, rig.Client.LastRequestId, "no id was consumed");
            rig.Link.SendResult = EnqueueResult.Queued;
            rig.Tick();
            Assert.AreEqual(1UL, rig.LastRequest().RequestId);
            rig.Begin(rig.RenewBody(rig.OtherCharId));
            rig.Begin(rig.RenewBody());
            rig.Tick();
            CollectionAssert.AreEqual(new ulong[] { 1, 2, 3 }, rig.Link.Requests().Select(r => r.RequestId).ToArray());
        }

        [Test]
        public void ARequestTheLinkCannotCarry_EndsNeverSent_AndItsIdIsSpent()
        {
            var rig = new RpcRig();
            rig.Link.SendResult = EnqueueResult.TooLarge;
            RpcCall c = rig.Begin(rig.RenewBody());
            rig.Tick();
            Assert.IsTrue(c.IsDone);
            Assert.AreEqual(RpcCallEnd.NeverSent, c.Result.End);
            Assert.AreEqual(RpcNeverSent.TooLarge, c.Result.NeverSent);
            rig.Link.SendResult = EnqueueResult.Queued;
            rig.Begin(rig.RenewBody());
            rig.Tick();
            Assert.AreEqual(2UL, rig.LastRequest().RequestId, "the id of the request that could not go out is never reused");
        }

        [Test]
        public void TheDeadlineIsRelative_NoMoreThanTrpc_NoMoreThanWhatIsLeftOfThePatience()
        {
            var rig = new RpcRig();
            rig.Begin(rig.RenewBody(), 60_000);
            rig.Tick();
            Assert.AreEqual((uint)rig.Client.Timing.RpcMs, rig.LastRequest().DeadlineMs, "a patient caller: the hub may start it for T_rpc, the time the node waits before it asks");
            rig.Begin(rig.RenewBody(rig.OtherCharId), 100);
            rig.Tick();
            Assert.LessOrEqual(rig.LastRequest().DeadlineMs, 100u);
            Assert.GreaterOrEqual(rig.LastRequest().DeadlineMs, 1u);
            var late = new RpcRig(attach: false);
            late.Begin(late.RenewBody(), 1000);
            late.Clock.Advance(400); // it waited in the queue: the hub must not be given the time it already used up
            late.Client.Attach(late.Link);
            Assert.AreEqual(600u, late.LastRequest().DeadlineMs);
        }

        [Test]
        public void TheDeadlineNeverExceedsWhatTheWireAccepts()
        {
            var rig = new RpcRig();
            rig.Client.Timing = new ClusterTiming { RpcMs = 600_000, DeadMs = 90_000_000 };
            rig.Begin(rig.RenewBody(), 700_000);
            rig.Tick();
            Assert.AreEqual((uint)ClusterLimits.MaxRequestDeadlineMs, rig.LastRequest().DeadlineMs);
        }

        [Test]
        public void TheClassesAreServedInOrder_ControlThenAcceptThenSaveThenAdmin_AndIdsFollowTheSendOrder()
        {
            var rig = new RpcRig(attach: false);
            rig.Begin(new RpcReport(ReportKind.Info, "", "admin"));                      // Admin
            rig.Begin(rig.SaveBody());                                                    // Save
            rig.Begin(new RpcAcquireLease(rig.OtherCharId, "city"));                      // Accept
            rig.Begin(rig.RenewBody());                                                   // Control
            rig.Client.Attach(rig.Link);
            RpcOp[] order = rig.Link.Requests().Select(r => r.Op).ToArray();
            CollectionAssert.AreEqual(new[] { RpcOp.RenewLease, RpcOp.AcquireLease, RpcOp.Save, RpcOp.Report }, order);
            CollectionAssert.AreEqual(new LinkPriority[] { LinkPriority.Control, LinkPriority.Accept, LinkPriority.Save, LinkPriority.Admin }, rig.Link.Sent.Select(s => s.Priority).ToArray());
            CollectionAssert.AreEqual(new ulong[] { 1, 2, 3, 4 }, rig.Link.Requests().Select(r => r.RequestId).ToArray());
        }

        [Test]
        public void WithinAClass_FirstInFirstOut()
        {
            var rig = new RpcRig(attach: false);
            string c1 = Ids.New(), c2 = Ids.New(), c3 = Ids.New();
            rig.Begin(rig.RenewBody(c1));
            rig.Begin(rig.RenewBody(c2));
            rig.Begin(rig.RenewBody(c3));
            rig.Client.Attach(rig.Link);
            CollectionAssert.AreEqual(new[] { c1, c2, c3 }, rig.Link.Requests().Select(r => r.LaneKey).ToArray());
        }

        [Test]
        public void TheFirstRequest_IsOneAtTheTopOfTheIdSpace_WithNoAckYet()
        {
            var rig = new RpcRig();
            rig.Begin(rig.SaveBody());
            rig.Tick();
            Assert.AreEqual((byte)LinkOpcode.Request, rig.Link.Sent[0].Bytes[0]);
            LinkRequest r = rig.LastRequest();
            Assert.AreEqual(1UL, r.RequestId);
            Assert.LessOrEqual(r.DeadlineMs, (uint)ClusterLimits.MaxRequestDeadlineMs);
            Assert.AreEqual(0UL, r.AckedUpTo, "nothing is settled yet: the hub keeps every result");
        }

        [Test]
        public void ARoleThatMayNotAsk_NeverSendsIt()
        {
            var dungeon = new RpcRig(role: LinkRole.Dungeon);
            RpcCall acquire = dungeon.Begin(new RpcAcquireLease(dungeon.CharId, "dungeon:run:x"));
            Assert.IsTrue(acquire.IsDone);
            Assert.AreEqual(RpcCallEnd.NeverSent, acquire.Result.End);
            Assert.AreEqual(RpcNeverSent.Role, acquire.Result.NeverSent);
            RpcCall alloc = dungeon.Begin(new RpcAllocateRun("share", "preset", new[] { "p1" }));
            Assert.AreEqual(RpcNeverSent.Role, alloc.Result.NeverSent);
            dungeon.Tick();
            Assert.AreEqual(0, dungeon.Link.Sent.Count, "the hub would have closed the link");
            // what a dungeon may ask is sent
            dungeon.Begin(dungeon.RenewBody());
            dungeon.Tick();
            Assert.AreEqual(1, dungeon.Link.Requests().Count);
        }

        // ------------------------------------------------------------------ the outstanding cap and room
        [Test]
        public void NoMoreThanMaxInFlightRequestsAreOutstanding_TheRestWaitInOrder()
        {
            var rig = new RpcRig(o => o.MaxInFlight = 3, attach: false);
            var chars = Enumerable.Range(0, 10).Select(i => Ids.New()).ToArray();
            foreach (string c in chars)
                rig.Begin(rig.RenewBody(c));
            rig.Client.Attach(rig.Link);
            Assert.AreEqual(3, rig.Client.InFlightCount);
            Assert.AreEqual(7, rig.Client.QueuedCount);
            rig.Answer(1, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(30_000));
            rig.Tick();
            Assert.AreEqual(3, rig.Client.InFlightCount, "one slot freed, one request went out");
            Assert.AreEqual(4UL, rig.LastRequest().RequestId);
            Assert.AreEqual(chars[3], rig.LastRequest().LaneKey, "in the order they were queued");
        }

        [Test]
        public void WithoutRoomOnTheLink_TheRequestStaysAtTheFrontOfItsQueue_AndNothingOvertakesIt()
        {
            var rig = new RpcRig(attach: false);
            string first = Ids.New(), second = Ids.New();
            rig.Begin(rig.RenewBody(first));
            rig.Begin(rig.RenewBody(second));
            bool room = false;
            rig.Link.Room = (p, b) => room;
            rig.Client.Attach(rig.Link);
            Assert.AreEqual(0, rig.Link.Sent.Count);
            Assert.AreEqual(2, rig.Client.QueuedCount);
            room = true;
            rig.Tick();
            CollectionAssert.AreEqual(new[] { first, second }, rig.Link.Requests().Select(r => r.LaneKey).ToArray());
        }

        // ------------------------------------------------------------------ Resolve
        [Test]
        public void NoAnswerWithinTrpc_AsksWhatBecameOfIt_ThenAgainEveryPeriod_InTheClassOfTheRequest()
        {
            var rig = new RpcRig();
            rig.Begin(rig.SaveBody());
            rig.Tick();
            long rpc = rig.Client.Timing.RpcMs;
            rig.Tick(rpc - 1);
            Assert.AreEqual(0, rig.Link.Resolves().Count, "T_rpc has not passed");
            rig.Tick(1);
            Assert.AreEqual(1, rig.Link.Resolves().Count);
            Assert.AreEqual(1UL, rig.Link.Resolves()[0].RequestId);
            ScriptedSent resolve = rig.Link.Sent.Last(s => s.Message is LinkResolveRequest);
            Assert.AreEqual(LinkPriority.Save, resolve.Priority, "a Resolve travels in the class of the request it asks about, so it can never overtake it");
            rig.Tick(rpc - 1);
            Assert.AreEqual(1, rig.Link.Resolves().Count);
            rig.Tick(1);
            Assert.AreEqual(2, rig.Link.Resolves().Count, "and again each period while nothing is known");
            Assert.GreaterOrEqual(rig.Client.Resolves, 2L);
        }

        [TestCase(RpcOp.RenewLease, LinkPriority.Control)]
        [TestCase(RpcOp.AcquireLease, LinkPriority.Accept)]
        [TestCase(RpcOp.Save, LinkPriority.Save)]
        [TestCase(RpcOp.Report, LinkPriority.Admin)]
        public void TheResolveOfEachOperation_TravelsInTheClassOfThatOperation(RpcOp op, LinkPriority expected)
        {
            var rig = new RpcRig();
            RpcBody body = op == RpcOp.RenewLease ? (RpcBody)rig.RenewBody() : op == RpcOp.AcquireLease ? new RpcAcquireLease(rig.CharId, "city") : op == RpcOp.Save ? (RpcBody)rig.SaveBody() : new RpcReport(ReportKind.Info, "", "x");
            rig.Begin(body);
            rig.Tick();
            rig.Tick(rig.Client.Timing.RpcMs);
            Assert.AreEqual(expected, rig.Link.Sent.Last(s => s.Message is LinkResolveRequest).Priority);
        }

        [Test]
        public void Resolved_Executed_UsesTheStoredResult_WithTheSendTimeOfTheRequest()
        {
            var rig = new RpcRig();
            RpcCall call = rig.Begin(rig.SaveBody());
            rig.Tick();
            long sentAt = rig.Clock.NowMs;
            rig.Tick(rig.Client.Timing.RpcMs);
            LinkResponse stored = LinkResponse.Executed(1, RpcOp.Save, DbStatus.Ok, new RpcSaveResult(6, 44_000));
            rig.Resolved(1, ResolveState.Executed, stored);
            Assert.IsTrue(call.IsDone);
            Assert.AreEqual(RpcCallEnd.Executed, call.Result.End);
            Assert.AreEqual(DbStatus.Ok, call.Result.Response.Status);
            Assert.AreEqual(6, ((RpcSaveResult)call.Result.Response.Body).Version);
            Assert.AreEqual(sentAt, call.Result.SentMs, "the confirmation is stamped from when the request was SENT, however long the answer took");
            Assert.IsFalse(call.Result.Reconciled);
            Assert.AreEqual(0, rig.Client.InFlightCount);
        }

        [Test]
        public void Resolved_NotExecuted_IsSafeToRepeat_AsANewRequest_TheSameBody_UntilTheAttemptsRunOut()
        {
            var rig = new RpcRig();
            RpcSave body = rig.SaveBody();
            RpcCall call = rig.Begin(body);
            rig.Tick();
            for (int attempt = 1; attempt <= RpcClient.MaxAttempts; attempt++)
            {
                ulong id = rig.LastRequest().RequestId;
                Assert.AreEqual((ulong)attempt, id, "every repeat is a NEW request id");
                Assert.AreEqual(body.Set.Nonce, ((RpcSave)rig.LastRequest().Body).Set.Nonce, "the same write: the compare-and-swap cannot apply it twice");
                Assert.AreEqual(body.ExpectedVersion, ((RpcSave)rig.LastRequest().Body).ExpectedVersion);
                rig.Tick(rig.Client.Timing.RpcMs);
                rig.Resolved(id, ResolveState.NotExecuted);
                rig.Tick();
                if (attempt < RpcClient.MaxAttempts)
                    Assert.IsFalse(call.IsDone, "attempt " + attempt);
            }
            Assert.IsTrue(call.IsDone);
            Assert.AreEqual(RpcCallEnd.NotRun, call.Result.End, "after the attempts it is given up: it never ran");
            Assert.AreEqual(RpcOutcome.NotExecuted, call.Result.NotRunOutcome);
            Assert.AreEqual(RpcClient.MaxAttempts, rig.Link.Requests().Count);
            Assert.AreEqual(0, rig.Client.InFlightCount);
        }

        [Test]
        public void ANotExecutedAnswerToTheRequestItself_IsTreatedTheSameWay()
        {
            var rig = new RpcRig();
            RpcCall call = rig.Begin(rig.SaveBody());
            rig.Tick();
            rig.AnswerNotRun(1, RpcOp.Save, RpcOutcome.NotExecuted);
            rig.Tick();
            Assert.IsFalse(call.IsDone);
            Assert.AreEqual(2UL, rig.LastRequest().RequestId);
        }

        [Test]
        public void Resolved_InFlight_AsksAgainSoon_AndNeverRepeatsTheRequest()
        {
            var rig = new RpcRig();
            RpcCall call = rig.Begin(rig.SaveBody());
            rig.Tick();
            rig.Tick(rig.Client.Timing.RpcMs);
            int resolvesBefore = rig.Link.Resolves().Count;
            rig.Resolved(1, ResolveState.InFlight);
            rig.Tick(RpcClient.InFlightRetryMs - 1);
            Assert.AreEqual(resolvesBefore, rig.Link.Resolves().Count);
            rig.Tick(1);
            Assert.AreEqual(resolvesBefore + 1, rig.Link.Resolves().Count, "asked again after the short retry delay, not after another T_rpc");
            Assert.AreEqual(1, rig.Link.Requests().Count, "an in-flight request is never sent again");
            Assert.IsFalse(call.IsDone);
        }

        [Test]
        public void AnInFlightResponse_IsTheSame_AsAnInFlightResolve()
        {
            var rig = new RpcRig();
            rig.Begin(rig.SaveBody());
            rig.Tick();
            rig.AnswerNotRun(1, RpcOp.Save, RpcOutcome.InFlight);
            rig.Tick(RpcClient.InFlightRetryMs);
            Assert.AreEqual(1, rig.Link.Resolves().Count);
            Assert.AreEqual(1, rig.Link.Requests().Count);
        }

        // ------------------------------------------------------------------ Unknown: the operation decides
        [TestCase(RpcOp.AcquireLease)]
        [TestCase(RpcOp.RenewLease)]
        [TestCase(RpcOp.AcceptTransfer)]
        [TestCase(RpcOp.GetCharacterHeader)]
        [TestCase(RpcOp.Report)]
        [TestCase(RpcOp.AllocateRun)]
        public void Unknown_ForAnIdempotentOperation_IsRepeatedBlindly_AsANewRequest(RpcOp op)
        {
            var rig = new RpcRig();
            RpcBody body;
            switch (op)
            {
                case RpcOp.AcquireLease: body = new RpcAcquireLease(rig.CharId, "city"); break;
                case RpcOp.RenewLease: body = rig.RenewBody(); break;
                case RpcOp.AcceptTransfer: body = new RpcAcceptTransfer(rig.CharId, new string('e', 32)); break;
                case RpcOp.GetCharacterHeader: body = new RpcGetCharacterHeader(rig.CharId); break;
                case RpcOp.Report: body = new RpcReport(ReportKind.Info, "", "hint"); break;
                default: body = new RpcAllocateRun("share", "preset", new[] { "p1" }); break;
            }
            Assert.IsTrue(RpcOps.Get(op).Idempotent);
            RpcCall call = rig.Begin(body);
            rig.Tick();
            rig.Tick(rig.Client.Timing.RpcMs);
            rig.Resolved(1, ResolveState.Unknown);
            rig.Tick();
            Assert.IsFalse(call.IsDone, "a blind repeat is safe: the call waits for its answer");
            Assert.AreEqual(2, rig.Link.Requests().Count);
            Assert.AreEqual(op, rig.LastRequest().Op);
            Assert.AreEqual(2UL, rig.LastRequest().RequestId);
        }

        [TestCase(RpcOp.SaveMany)]
        [TestCase(RpcOp.AbortTransfer)]
        public void Unknown_ForAnOperationTheSessionLayerReconciles_IsHandedBack_NeverRepeated(RpcOp op)
        {
            var rig = new RpcRig();
            RpcBody body;
            if (op == RpcOp.SaveMany)
                body = new RpcSaveMany(new[] { new LinkSaveItem(rig.Token(), 5, SaveSet.Of(Ids.New(), new Dictionary<string, string> { { "card", "a" } })), new LinkSaveItem(rig.Token(3, "city", rig.OtherCharId), 7, SaveSet.Of(Ids.New(), new Dictionary<string, string> { { "card", "b" } })) });
            else
                body = new RpcAbortTransfer(rig.Token(), new string('e', 32));
            Assert.IsFalse(RpcOps.Get(op).Idempotent);
            RpcCall call = rig.Begin(body);
            rig.Tick();
            rig.Tick(rig.Client.Timing.RpcMs);
            rig.Resolved(1, ResolveState.Unknown);
            rig.Tick();
            Assert.IsTrue(call.IsDone);
            Assert.AreEqual(RpcCallEnd.Unknown, call.Result.End, "never blind-resend a non-idempotent write: the caller reads first");
            Assert.AreEqual(1, rig.Link.Requests().Count);
        }

        [Test]
        public void Unknown_ForASaveWithNoContext_CannotBeReconciled_AndIsHandedBack()
        {
            var rig = new RpcRig();
            RpcCall call = rig.Begin(rig.SaveBody(), 60_000, context: false);
            rig.Tick();
            rig.Tick(rig.Client.Timing.RpcMs);
            rig.Resolved(1, ResolveState.Unknown);
            rig.Tick();
            Assert.AreEqual(RpcCallEnd.Unknown, call.Result.End);
            Assert.AreEqual(1, rig.Link.Requests().Count);
        }

        // ------------------------------------------------------------------ Unknown -> the reconcile read, through the machine
        private static (RpcRig rig, RpcCall call, RpcSave body, ulong childId) SaveThenUnknown()
        {
            var rig = new RpcRig();
            RpcSave body = rig.SaveBody(expected: 5);
            RpcCall call = rig.Begin(body);
            rig.Tick();
            rig.Tick(rig.Client.Timing.RpcMs);
            rig.Resolved(1, ResolveState.Unknown);
            rig.Tick();
            LinkRequest read = rig.RequestFor(RpcOp.GetCharacterHeader);
            Assert.AreEqual(rig.CharId, read.LaneKey, "the reconcile read is for the same character");
            Assert.IsFalse(call.IsDone, "the save is parked while the read is out");
            return (rig, call, body, read.RequestId);
        }

        [Test]
        public void Reconcile_Save_Landed_TheCallEndsExecuted_WithTheStoredVersion_FromTheFirstSendTime()
        {
            (RpcRig rig, RpcCall call, RpcSave body, ulong read) = SaveThenUnknown();
            rig.Answer(read, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(RpcRig.Header(rig.CharId, 6, body.Set.Nonce, RpcRig.Lease(remaining: 33_000))));
            Assert.IsTrue(call.IsDone);
            Assert.AreEqual(RpcCallEnd.Executed, call.Result.End);
            Assert.IsTrue(call.Result.Reconciled);
            Assert.AreEqual(DbStatus.Ok, call.Result.Response.Status);
            var result = (RpcSaveResult)call.Result.Response.Body;
            Assert.AreEqual(6, result.Version);
            Assert.AreEqual(33_000u, result.LeaseRemainingMs);
            Assert.LessOrEqual(call.Result.SentMs, rig.Clock.NowMs - rig.Client.Timing.RpcMs, "stamped from the first send, long before the read");
            Assert.AreEqual(2, rig.Link.Requests().Count, "the save and the read: a landed write is never sent again");
        }

        [Test]
        public void Reconcile_Save_NotLanded_IsSentAgain_AsANewRequest_WithTheSameNonceAndVersion()
        {
            (RpcRig rig, RpcCall call, RpcSave body, ulong read) = SaveThenUnknown();
            rig.Answer(read, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(RpcRig.Header(rig.CharId, 5, "", RpcRig.Lease())));
            Assert.IsFalse(call.IsDone);
            rig.Tick();
            LinkRequest again = rig.RequestFor(RpcOp.Save);
            Assert.AreNotEqual(1UL, again.RequestId);
            Assert.AreEqual(body.Set.Nonce, ((RpcSave)again.Body).Set.Nonce);
            Assert.AreEqual(5, ((RpcSave)again.Body).ExpectedVersion);
            rig.Answer(again.RequestId, RpcOp.Save, DbStatus.Ok, new RpcSaveResult(6, 45_000));
            Assert.AreEqual(RpcCallEnd.Executed, call.Result.End);
            Assert.IsFalse(call.Result.Reconciled);
        }

        [Test]
        public void Reconcile_Save_TheLeaseIsGone_TheAnswerIsFenced()
        {
            (RpcRig rig, RpcCall call, RpcSave body, ulong read) = SaveThenUnknown();
            rig.Answer(read, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(RpcRig.Header(rig.CharId, 9, Ids.New(), RpcRig.Lease(server: "city-2", epoch: 4), null, 4)));
            Assert.AreEqual(RpcCallEnd.Executed, call.Result.End);
            Assert.AreEqual(DbStatus.Fenced, call.Result.Response.Status);
            Assert.IsFalse(call.Result.IsCorruption);
        }

        [Test]
        public void Reconcile_Save_TheCharacterIsNotShownToUs_IsAlsoGone()
        {
            (RpcRig rig, RpcCall call, RpcSave body, ulong read) = SaveThenUnknown();
            rig.AnswerNotRun(read, RpcOp.GetCharacterHeader, RpcOutcome.Refused, RefuseReason.NotHeld);
            Assert.AreEqual(RpcCallEnd.Executed, call.Result.End);
            Assert.AreEqual(DbStatus.Fenced, call.Result.Response.Status);
        }

        [Test]
        public void Reconcile_Save_AVersionNothingOfOursExplains_WhileTheLeaseIsOurs_IsCorruption_NotALoop()
        {
            (RpcRig rig, RpcCall call, RpcSave body, ulong read) = SaveThenUnknown();
            rig.Answer(read, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(RpcRig.Header(rig.CharId, 9, Ids.New(), RpcRig.Lease())));
            Assert.IsTrue(call.IsDone, "decided at once");
            Assert.IsTrue(call.Result.IsCorruption);
            StringAssert.Contains("explained by no write", call.Result.CorruptionDetail);
            Assert.AreEqual(DbStatus.Conflict, call.Result.Response.Status);
            rig.Tick(60_000);
            Assert.AreEqual(2, rig.Link.Requests().Count, "nothing is sent again: no save, no second read");
        }

        [Test]
        public void Reconcile_Save_AnEarlierWriteOfOursExplainsTheVersion_IsAnOrdinaryConflict()
        {
            (RpcRig rig, RpcCall call, RpcSave body, ulong read) = SaveThenUnknown();
            string earlier = Ids.New();
            rig.OurNonces.Add(earlier);
            rig.Answer(read, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(RpcRig.Header(rig.CharId, 8, earlier, RpcRig.Lease())));
            Assert.AreEqual(DbStatus.Conflict, call.Result.Response.Status);
            Assert.IsFalse(call.Result.IsCorruption, "one of our own unanswered writes landed late: the session layer adopts it");
        }

        [Test]
        public void Reconcile_Save_HandedOffMeanwhile_TheAnswerIsFrozen()
        {
            (RpcRig rig, RpcCall call, RpcSave body, ulong read) = SaveThenUnknown();
            var transfer = new LinkTransfer(new string('d', 32), new HostRef(RpcRig.Me, RpcRig.Gen, "city"), "city-2", "city", 10_000, 6, 2, TransferState.Begun);
            rig.Answer(read, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(RpcRig.Header(rig.CharId, 6, Ids.New(), RpcRig.Lease(state: LeaseState.InTransit), transfer)));
            Assert.AreEqual(DbStatus.Frozen, call.Result.Response.Status);
        }

        [Test]
        public void Reconcile_Save_TheReadItselfCannotBeAnswered_TheCallEndsUnknown_AndNothingIsRepeated()
        {
            (RpcRig rig, RpcCall call, RpcSave body, ulong read) = SaveThenUnknown();
            rig.AnswerNotRun(read, RpcOp.GetCharacterHeader, RpcOutcome.Busy);
            Assert.AreEqual(RpcCallEnd.Unknown, call.Result.End, "an unreadable header proves nothing");
            Assert.AreEqual(1, rig.Link.Requests().Count(r => r.Op == RpcOp.Save));
        }

        [Test]
        public void Reconcile_Release_LeaseGoneAtOurEpoch_IsDone_StillHeld_IsRepeated()
        {
            var rig = new RpcRig();
            string nonce = Ids.New();
            var body = new RpcRelease(rig.Token(), 5, SaveSet.Of(nonce, new Dictionary<string, string> { { "card", "x" } }));
            RpcCall call = rig.Begin(body);
            rig.Tick();
            rig.Tick(rig.Client.Timing.RpcMs);
            rig.Resolved(1, ResolveState.Unknown);
            rig.Tick();
            ulong read = rig.RequestFor(RpcOp.GetCharacterHeader).RequestId;
            rig.Answer(read, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(RpcRig.Header(rig.CharId, 6, nonce, null, null, 3)));
            Assert.AreEqual(RpcCallEnd.Executed, call.Result.End);
            Assert.AreEqual(DbStatus.Ok, call.Result.Response.Status, "released at our epoch: the lost answer was Ok");
            Assert.IsTrue(call.Result.Reconciled);

            var rig2 = new RpcRig();
            RpcCall call2 = rig2.Begin(new RpcRelease(rig2.Token(), 5, null));
            rig2.Tick();
            rig2.Tick(rig2.Client.Timing.RpcMs);
            rig2.Resolved(1, ResolveState.Unknown);
            rig2.Tick();
            ulong read2 = rig2.RequestFor(RpcOp.GetCharacterHeader).RequestId;
            rig2.Answer(read2, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(RpcRig.Header(rig2.CharId, 5, "", RpcRig.Lease())));
            Assert.IsFalse(call2.IsDone);
            rig2.Tick();
            Assert.AreEqual(2, rig2.Link.Requests().Count(r => r.Op == RpcOp.Release), "the lease is still ours: the release did not happen, so it is sent again");
        }

        [Test]
        public void Reconcile_BeginTransfer_Landed_TheAnswerHasTheTransferId()
        {
            var rig = new RpcRig();
            string nonce = Ids.New();
            var body = new RpcBeginTransfer(rig.Token(), 5, SaveSet.Of(nonce, new Dictionary<string, string> { { "card", "x" } }), "city-2", "");
            RpcCall call = rig.Begin(body);
            rig.Tick();
            rig.Tick(rig.Client.Timing.RpcMs);
            rig.Resolved(1, ResolveState.Unknown);
            rig.Tick();
            ulong read = rig.RequestFor(RpcOp.GetCharacterHeader).RequestId;
            string transferId = new string('d', 32);
            var transfer = new LinkTransfer(transferId, new HostRef(RpcRig.Me, RpcRig.Gen, "city"), "city-2", "city", 17_000, 6, 2, TransferState.Begun);
            rig.Answer(read, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(RpcRig.Header(rig.CharId, 6, nonce, RpcRig.Lease(state: LeaseState.InTransit), transfer)));
            Assert.AreEqual(RpcCallEnd.Executed, call.Result.End);
            var result = (RpcBeginTransferResult)call.Result.Response.Body;
            Assert.AreEqual(transferId, result.TransferId);
            Assert.AreEqual(17_000u, result.ExpiresInMs);
            Assert.AreEqual(1, rig.Link.Requests().Count(r => r.Op == RpcOp.BeginTransfer), "a hand-off that is stored is never begun twice");
        }

        // ------------------------------------------------------------------ answers the machine must not believe blindly
        [Test]
        public void AnAnswerForAnotherOperation_IsAViolation_TheRequestStaysUnanswered()
        {
            var rig = new RpcRig();
            RpcCall call = rig.Begin(rig.SaveBody());
            rig.Tick();
            rig.Answer(1, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(1000));
            Assert.AreEqual(1, rig.Violations.Count);
            Assert.AreEqual(1L, rig.Client.Violations);
            Assert.IsFalse(call.IsDone, "an answer that contradicts the request settles nothing");
            Assert.AreEqual(1, rig.Client.InFlightCount);
        }

        [Test]
        public void AStoredAnswerForAnotherOperation_IsAViolationToo()
        {
            var rig = new RpcRig();
            RpcCall call = rig.Begin(rig.SaveBody());
            rig.Tick();
            rig.Resolved(1, ResolveState.Executed, LinkResponse.Executed(1, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(1000)));
            Assert.AreEqual(1L, rig.Client.Violations);
            Assert.IsFalse(call.IsDone);
        }

        [Test]
        public void AnAnswerForAnIdNobodyAskedAbout_IsCountedAndChangesNothing()
        {
            var rig = new RpcRig();
            RpcCall call = rig.Begin(rig.SaveBody());
            rig.Tick();
            rig.Answer(99, RpcOp.Save, DbStatus.Ok, new RpcSaveResult(7, 1000));
            rig.Resolved(98, ResolveState.Executed, LinkResponse.Executed(98, RpcOp.Save, DbStatus.Ok, new RpcSaveResult(7, 1000)));
            Assert.AreEqual(2L, rig.Client.Unexpected);
            Assert.IsFalse(call.IsDone);
            Assert.AreEqual(1, rig.Client.InFlightCount);
        }

        [Test]
        public void ADuplicateAnswer_IsIgnored_TheFirstResultStands()
        {
            var rig = new RpcRig();
            RpcCall call = rig.Begin(rig.SaveBody());
            rig.Tick();
            rig.Answer(1, RpcOp.Save, DbStatus.Ok, new RpcSaveResult(6, 40_000));
            RpcCallResult first = call.Result;
            rig.Answer(1, RpcOp.Save, DbStatus.Conflict, null);
            rig.Resolved(1, ResolveState.Executed, LinkResponse.Executed(1, RpcOp.Save, DbStatus.Fenced, null));
            Assert.AreSame(first, call.Result, "a late or repeated answer can never replace the one that was used");
            Assert.AreEqual(DbStatus.Ok, call.Result.Response.Status);
            Assert.AreEqual(2L, rig.Client.Unexpected);
        }

        [TestCase(RpcOutcome.Busy, RefuseReason.None)]
        [TestCase(RpcOutcome.Expired, RefuseReason.None)]
        [TestCase(RpcOutcome.Refused, RefuseReason.Frozen)]
        [TestCase(RpcOutcome.Refused, RefuseReason.Budget)]
        public void ANotRunAnswer_EndsTheCallNotRun_WithItsOutcomeAndReason_NothingIsRepeated(RpcOutcome outcome, RefuseReason reason)
        {
            var rig = new RpcRig();
            RpcCall call = rig.Begin(rig.SaveBody());
            rig.Tick();
            rig.AnswerNotRun(1, RpcOp.Save, outcome, reason);
            Assert.AreEqual(RpcCallEnd.NotRun, call.Result.End);
            Assert.AreEqual(outcome, call.Result.NotRunOutcome);
            Assert.AreEqual(reason, call.Result.Refuse);
            rig.Tick(30_000);
            Assert.AreEqual(1, rig.Link.Requests().Count, "back off is the caller's; the machine does not hammer the hub");
        }

        // ------------------------------------------------------------------ callers that give up: orphans
        [Test]
        public void ACallerThatGivesUp_BeforeItWasSent_CancelsTheRequest_ItCanNeverRun()
        {
            var rig = new RpcRig(attach: false);
            RpcCall call = rig.Begin(rig.SaveBody(), 500);
            rig.Clock.Advance(600);
            RpcCallResult r = rig.Client.Wait(call);
            Assert.AreEqual(RpcCallEnd.NeverSent, r.End);
            Assert.AreEqual(0, rig.Client.QueuedCount);
            rig.Client.Attach(rig.Link);
            Assert.AreEqual(0, rig.Link.Requests().Count, "a cancelled request is never sent when the link comes up");
        }

        [Test]
        public void ACallerThatGivesUp_AfterItWasSent_GetsUnknown_AndTheMachineKeepsResolvingItInTheBackground()
        {
            var rig = new RpcRig();
            RpcCall call = rig.Begin(rig.SaveBody(), 1000);
            rig.Tick();
            rig.Clock.Advance(1500);
            RpcCallResult r = rig.Client.Wait(call);
            Assert.AreEqual(RpcCallEnd.Unknown, r.End, "it may have run");
            Assert.AreEqual(1, rig.Client.InFlightCount, "its fate is still being followed");
            rig.Tick(rig.Client.Timing.RpcMs);
            Assert.IsTrue(rig.Link.Resolves().Count >= 1, "the hub is asked, so that it can forget the result and nothing runs unseen");
            rig.Resolved(1, ResolveState.Executed, LinkResponse.Executed(1, RpcOp.Save, DbStatus.Ok, new RpcSaveResult(6, 1000)));
            Assert.AreEqual(0, rig.Client.InFlightCount, "settled in the background");
        }

        [Test]
        public void AnOrphanThatNeverGetsAnAnswer_IsForgottenAfterTheOrphanTtl_AndTheTableStaysBounded()
        {
            var rig = new RpcRig(o => { o.OrphanTtlMs = 10_000; o.MaxOrphans = 4; });
            var calls = new List<RpcCall>();
            for (int i = 0; i < 12; i++)
                calls.Add(rig.Begin(rig.RenewBody(Ids.New()), 100));
            rig.Tick();
            Assert.AreEqual(12, rig.Client.InFlightCount);
            rig.Tick(500);
            Assert.LessOrEqual(rig.Client.InFlightCount, 4, "over the bound the oldest orphans are forgotten at once (the session layer reconciles by reading)");
            rig.Tick(10_001);
            Assert.AreEqual(0, rig.Client.InFlightCount, "and the rest after the TTL");
            Assert.IsTrue(calls.All(c => c.IsDone));
        }

        [Test]
        public void ForgettingAnOrphan_MovesTheAckForward_SoTheHubCanForgetItsResult()
        {
            var rig = new RpcRig(o => o.OrphanTtlMs = 5_000);
            rig.Begin(rig.RenewBody(), 100);
            rig.Begin(rig.RenewBody(rig.OtherCharId), 100);
            rig.Tick();
            Assert.AreEqual(0UL, rig.Client.AckedUpTo(), "request 1 is unsettled: nothing is acknowledged");
            rig.Answer(2, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(1000));
            Assert.AreEqual(0UL, rig.Client.AckedUpTo(), "2 is settled but 1 is not: the ack never jumps over an unsettled id");
            rig.Tick(200);   // the caller's patience is over: request 1 becomes an orphan
            Assert.AreEqual(0UL, rig.Client.AckedUpTo(), "an orphan is still unsettled");
            rig.Tick(5_000); // and it is forgotten after the orphan TTL
            Assert.AreEqual(2UL, rig.Client.AckedUpTo());
        }

        [Test]
        public void AckedUpTo_IsTheLowestUnsettledIdMinusOne_OrTheLastIdWhenNothingIsOutstanding()
        {
            var rig = new RpcRig();
            Assert.AreEqual(0UL, rig.Client.AckedUpTo());
            for (int i = 0; i < 3; i++)
                rig.Begin(rig.RenewBody(Ids.New()));
            rig.Tick();
            Assert.AreEqual(0UL, rig.Client.AckedUpTo());
            rig.Answer(1, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(1));
            Assert.AreEqual(1UL, rig.Client.AckedUpTo());
            rig.Answer(3, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(1));
            Assert.AreEqual(1UL, rig.Client.AckedUpTo(), "2 is still outstanding");
            rig.Answer(2, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(1));
            Assert.AreEqual(3UL, rig.Client.AckedUpTo());
            rig.Begin(rig.RenewBody());
            rig.Tick();
            Assert.AreEqual(3UL, rig.LastRequest().AckedUpTo, "the next request carries the ack");
            Assert.Less(rig.LastRequest().AckedUpTo, rig.LastRequest().RequestId);
        }

        // ------------------------------------------------------------------ the link goes away and comes back
        [Test]
        public void WhenTheLinkIsGone_WhatWasInFlightIsAskedAboutAtOnceOnTheNextLink_InIdOrder()
        {
            var rig = new RpcRig();
            for (int i = 0; i < 3; i++)
                rig.Begin(rig.RenewBody(Ids.New()));
            rig.Tick();
            rig.Client.Detach();
            var second = new ScriptedLink();
            rig.Client.Attach(second);
            CollectionAssert.AreEqual(new ulong[] { 1, 2, 3 }, second.Resolves().Select(r => r.RequestId).ToArray(), "after a reconnect the node asks about every unanswered request, oldest first");
            Assert.AreEqual(0, second.Requests().Count, "nothing is sent again by itself");
        }

        [Test]
        public void QueuedRequests_SurviveALinkGap_AndGoOutOnTheNextLink()
        {
            var rig = new RpcRig();
            rig.Client.Detach();
            RpcCall save = rig.Begin(rig.SaveBody());
            rig.Tick(3_000);
            Assert.IsFalse(save.IsDone, "a hub restart of a few seconds loses no save");
            var second = new ScriptedLink();
            rig.Client.Attach(second);
            Assert.AreEqual(1, second.Requests().Count);
            Assert.AreEqual(RpcOp.Save, second.Requests()[0].Op);
        }

        // ------------------------------------------------------------------ bounds
        [Test]
        public void TheQueueIsBoundedByCount_TheOverflowEndsNeverSent_Backpressure()
        {
            var rig = new RpcRig(o => o.MaxQueuedCalls = 4, attach: false);
            var calls = new List<RpcCall>();
            for (int i = 0; i < 10; i++)
                calls.Add(rig.Begin(rig.RenewBody(Ids.New())));
            Assert.AreEqual(4, rig.Client.QueuedCount);
            Assert.AreEqual(6, calls.Count(c => c.IsDone && c.Result.End == RpcCallEnd.NeverSent && c.Result.NeverSent == RpcNeverSent.Backpressure));
        }

        [Test]
        public void TheQueueIsBoundedByBytes_AHugeSaveCannotFillTheNodesMemory()
        {
            var rig = new RpcRig(o => { o.MaxQueuedCallBytes = 300_000; }, attach: false);
            string big = new string('x', 120_000);
            var calls = new List<RpcCall>();
            for (int i = 0; i < 6; i++)
            {
                var set = SaveSet.Of(Ids.New(), new Dictionary<string, string> { { "inventory", big } });
                calls.Add(rig.Begin(new RpcSave(rig.Token(3, "city", Ids.New()), 1, set)));
            }
            Assert.LessOrEqual(rig.Client.QueuedBytes, 300_000);
            Assert.AreEqual(2, rig.Client.QueuedCount, "300 KB hold two saves of 120 KB");
            Assert.AreEqual(4, calls.Count(c => c.IsDone && c.Result.NeverSent == RpcNeverSent.Backpressure));
        }

        [Test]
        public void ARequestThatIsDoneFreesItsRoom_TheCountsReturnToZero()
        {
            var rig = new RpcRig(o => o.MaxQueuedCalls = 2);
            for (int round = 0; round < 50; round++)
            {
                rig.Begin(rig.RenewBody());
                rig.Tick();
                rig.Answer(rig.LastRequest().RequestId, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(1));
            }
            Assert.AreEqual(0, rig.Client.QueuedCount);
            Assert.AreEqual(0L, rig.Client.QueuedBytes);
            Assert.AreEqual(0, rig.Client.InFlightCount);
        }

        [Test]
        public void AFireAndForgetReport_NeverBlocks_AndIsDroppedWhenItCannotBeSentInTime()
        {
            var rig = new RpcRig(attach: false);
            RpcCall report = rig.Begin(new RpcReport(ReportKind.Info, "", "evidence"), 200, false, true);
            Assert.IsFalse(report.IsDone);
            rig.Tick(300);
            Assert.IsTrue(report.IsDone);
            Assert.AreEqual(RpcCallEnd.NeverSent, report.Result.End);
            Assert.AreEqual(0, rig.Client.QueuedCount);
        }

        // ------------------------------------------------------------------ terminal
        [Test]
        public void Terminate_EndsEverythingNow_QueuedNeverSent_InFlightUnknown_AndNothingIsAcceptedAfterwards()
        {
            var rig = new RpcRig();
            RpcCall inFlight = rig.Begin(rig.SaveBody());
            rig.Tick();
            rig.Client.Detach();
            RpcCall queued = rig.Begin(rig.RenewBody());
            rig.Client.Terminate();
            Assert.AreEqual(RpcCallEnd.Unknown, inFlight.Result.End, "it was sent: it may have run");
            Assert.AreEqual(RpcCallEnd.NeverSent, queued.Result.End);
            Assert.AreEqual(RpcNeverSent.Terminated, queued.Result.NeverSent);
            RpcCall after = rig.Begin(rig.RenewBody());
            Assert.AreEqual(RpcNeverSent.Terminated, after.Result.NeverSent);
            Assert.IsTrue(rig.Client.IsTerminated);
            Assert.AreEqual(0, rig.Client.QueuedCount);
            Assert.AreEqual(0, rig.Client.InFlightCount);
            rig.Client.Terminate();
            rig.Client.Tick();
        }

        // ------------------------------------------------------------------ metrics
        [Test]
        public void TheMetrics_CountEachOperationByResult_AndEachResolveVerdict()
        {
            var rig = new RpcRig();
            rig.Begin(rig.RenewBody());
            rig.Tick();
            rig.Tick(rig.Client.Timing.RpcMs);
            rig.Resolved(1, ResolveState.InFlight);
            rig.Answer(1, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(1));
            Assert.AreEqual(1, rig.Metrics.Count("sm_node_rpc_total{op=\"renew_lease\",result=\"ok\"}"));
            Assert.AreEqual(1, rig.Metrics.HistCount("sm_node_rpc_seconds{op=\"renew_lease\"}"));
            Assert.AreEqual(1, rig.Metrics.Count("sm_node_resolve_total{result=\"in_flight\"}"));
            rig.Begin(rig.SaveBody());
            rig.Tick();
            rig.AnswerNotRun(2, RpcOp.Save, RpcOutcome.Busy);
            Assert.AreEqual(1, rig.Metrics.Count("sm_node_rpc_total{op=\"save\",result=\"not_run\"}"));
        }
    }
}
#endif
