#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The source-side redirect saga, scripted: every path of plan sections 4.2 and 4.3. The model-based explorer (random interleavings, seeded) is in ClusterGlueSagaExplorerTests; the mutants that must be caught are in ClusterGlueSagaMutantTests.
    /// </summary>
    public class ClusterGlueSagaTests
    {
        private static string NewId() => Ids.New();

        // ================================================================== the happy path and the order
        [Test]
        public void HappyPath_FreezeBeforeCapture_ThenParked_ThenAccepted_NoSecondWrite()
        {
            var rig = new SagaRig();
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid, 20_000, "run:abc");
            Assert.IsTrue(rig.Begin(), rig.LastRefusal);
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
            Assert.AreEqual(tid, rig.Saga.TransferId);
            CollectionAssert.AreEqual(new[] { "cancel", "inert", "settle", "capture", "begin" }, rig.Trace, "cancel interactions, freeze, settle, capture, commit: in this order");
            Assert.IsTrue(rig.Saga.CaptureForbidden);
            Assert.IsTrue(rig.Host.Inert.Contains(rig.Character.CharacterId));
            Assert.AreEqual("dungeon:run:abc", rig.Sessions.All.Single(o => o.Kind == "begin").Target.DestRealm);
            Assert.AreEqual(NodeRole.Dungeon, rig.Sessions.All.Single(o => o.Kind == "begin").Target.DestRole);
            StringAssert.StartsWith("h1|", rig.Host.CaptureHints[0], "the hand-off hint travels inside the captured location");
            rig.GoneEvent();
            Assert.AreEqual(1, rig.Sessions.Count("close:null"), "the departure PARKS the session: Close(null), not an abort");
            Assert.AreEqual(0, rig.Sessions.Aborts);
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
            rig.Resolve(tid, TransferResolution.Accepted);
            Assert.AreEqual(SagaState.Accepted, rig.Saga.State);
            Assert.AreEqual(1, rig.Sessions.Detaches);
            Assert.AreEqual(0, rig.Sessions.Aborts);
            Assert.AreEqual(0, rig.Sessions.CloseFinals);
            Assert.AreEqual(1, rig.Host.Despawns.Count, "the player object is removed without a save");
            Assert.AreEqual(1, rig.FinishedCount);
            rig.AssertClean();
        }

        [Test]
        public void ToCity_HasNoRunAndTheCityRealm()
        {
            var rig = new SagaRig();
            Assert.IsTrue(rig.Begin(SagaRig.ToCity()), rig.LastRefusal);
            SessionOp begin = rig.Sessions.All.Single(o => o.Kind == "begin");
            Assert.AreEqual(NodeRole.City, begin.Target.DestRole);
            Assert.AreEqual("city", begin.Target.DestRealm);
            Assert.AreEqual("", begin.Target.RunId);
            rig.AssertClean();
        }

        [Test]
        public void Begin_RefusesWhatCannotStartNow()
        {
            var rig = new SagaRig();
            Assert.IsFalse(rig.Saga.Begin(null, 7, SagaRig.ToDungeon(), out _));
            Assert.IsFalse(rig.Saga.Begin(rig.Character, 7, null, out _));
            Assert.IsFalse(rig.Saga.Begin(rig.Character, 7, new RemoteTravelRequest { DestRole = NodeRole.Dungeon }, out string r1), "a dungeon needs the hub's run id");
            Assert.IsNotEmpty(r1);
            Assert.IsFalse(rig.Saga.Begin(rig.Character, 7, new RemoteTravelRequest { DestRole = NodeRole.Zone }, out _));
            rig.Character.State = SessionState.InTransit;
            Assert.IsFalse(rig.Begin());
            rig.Character.State = SessionState.Active;
            rig.Host.CanTravel = false;
            rig.Host.CanTravelWhy = "The server is going down.";
            Assert.IsFalse(rig.Begin());
            Assert.AreEqual("The server is going down.", rig.LastRefusal);
            rig.Host.CanTravel = true;
            rig.Host.Connected.Clear();
            Assert.IsFalse(rig.Begin(), "a player that is not connected cannot travel");
            Assert.AreEqual(SagaState.Idle, rig.Saga.State);
            Assert.AreEqual(0, rig.Trace.Count, "nothing was touched by a refused start");
            rig.Host.Connected.Add(SagaRig.Conn);
            Assert.IsTrue(rig.Begin());
            Assert.IsFalse(rig.Begin(), "one saga per attempt: a second Begin is refused");
            Assert.AreEqual(TravelTexts.Busy, rig.LastRefusal);
        }

        [Test]
        public void Begin_AHostThatThrows_FailsTheTravelAndLeavesInert()
        {
            var rig = new SagaRig();
            var throwing = new ThrowingSessions(rig.Trace);
            var saga = new RedirectSaga(throwing, rig.Host, rig.Clock.Source, rig.Options);
            Assert.IsTrue(saga.Begin(rig.Character, SagaRig.Conn, SagaRig.ToDungeon(), out _));
            Assert.AreEqual(SagaState.Failed, saga.State);
            Assert.IsFalse(rig.Host.Inert.Contains(rig.Character.CharacterId));
        }

        private sealed class ThrowingSessions : IClusterSessions
        {
            private readonly List<string> trace;
            public ThrowingSessions(List<string> trace) { this.trace = trace; }
            public void Open(string p, string c, string r, Action<OpenResult> d) => throw new InvalidOperationException();
            public void Accept(string p, string c, string t, string r, Action<OpenResult> d) => throw new InvalidOperationException();
            public void Settle(LiveCharacter s, Action<bool, string> d) => throw new InvalidOperationException();
            public void BeginTransfer(LiveCharacter s, TransferTarget t, IDictionary<string, string> sec, Action<BeginTransferResult> d) => throw new InvalidOperationException();
            public void AbortTransfer(LiveCharacter s, Action<TransferOutcome> d) => throw new InvalidOperationException();
            public void Detach(LiveCharacter s) => throw new InvalidOperationException();
            public void Close(LiveCharacter s, IDictionary<string, string> f, Action<SaveOutcome> d) => throw new InvalidOperationException();
        }

        // ================================================================== refusals before the commit
        public static IEnumerable<DbStatus> NonOkStatuses => Enum.GetValues(typeof(DbStatus)).Cast<DbStatus>().Where(s => s != DbStatus.Ok);

        [TestCaseSource(nameof(NonOkStatuses))]
        public void BeginRefused_ForEachDbStatus_LeavesInertAndFails(DbStatus status)
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(status, "no");
            Assert.IsTrue(rig.Begin());
            Assert.AreEqual(SagaState.Failed, rig.Saga.State, status.ToString());
            Assert.IsFalse(rig.Host.Inert.Contains(rig.Character.CharacterId), "inert is left on every failure path");
            Assert.AreEqual(1, rig.Host.Resumes);
            bool lost = status == DbStatus.Fenced || status == DbStatus.NotFound;
            bool retry = status == DbStatus.Throttled || status == DbStatus.Unavailable;
            Assert.AreEqual(retry, rig.Saga.Retryable, status.ToString());
            Assert.AreEqual(lost ? 1 : 0, rig.Host.Kicks.Count, "a lost session kicks the connection");
            Assert.AreEqual(lost ? 0 : 1, rig.Host.Tells.Count);
            Assert.AreEqual(0, rig.Sessions.Closes, "the player is still here: nothing is closed");
            Assert.AreEqual(0, rig.Sessions.Aborts);
            Assert.AreEqual(0, rig.Sessions.Detaches);
            rig.AssertClean();
        }

        [Test]
        public void Unavailable_ThenANewSagaSucceeds()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable);
            Assert.IsTrue(rig.Begin());
            Assert.IsTrue(rig.Saga.Retryable);
            Assert.AreEqual(TravelTexts.ServerBusy, rig.Host.Tells.Single());
            var again = new SagaRig();
            Assert.IsTrue(again.Begin());
            Assert.AreEqual(SagaState.Parked, again.Saga.State);
        }

        [Test]
        public void SettleFailure_CaptureFailure_AndTimeout_AllLeaveInertWithoutACommit()
        {
            var a = new SagaRig();
            a.Sessions.SettleOk = () => false;
            Assert.IsTrue(a.Begin());
            Assert.AreEqual(SagaState.Failed, a.Saga.State);
            Assert.IsTrue(a.Saga.Retryable);
            Assert.AreEqual(0, a.Sessions.Begins);
            Assert.AreEqual(0, a.Host.Inert.Count);
            a.AssertClean();

            var b = new SagaRig();
            b.Host.CaptureOk = false;
            Assert.IsTrue(b.Begin());
            Assert.AreEqual(SagaState.Failed, b.Saga.State);
            Assert.AreEqual(0, b.Sessions.Begins);
            Assert.AreEqual(0, b.Host.Inert.Count);

            var c = new SagaRig(manual: true);
            Assert.IsTrue(c.Begin());
            Assert.AreEqual(SagaState.Quiescing, c.Saga.State);
            Assert.IsTrue(c.Host.Inert.Contains(c.Character.CharacterId), "frozen while the settle is awaited");
            c.Clock.Advance(c.Options.QuiesceTimeoutMs - 1);
            c.Saga.Tick();
            Assert.AreEqual(SagaState.Quiescing, c.Saga.State);
            c.Clock.Advance(2);
            c.Saga.Tick();
            Assert.AreEqual(SagaState.Failed, c.Saga.State);
            Assert.AreEqual(0, c.Host.Inert.Count);
            // the late settle answer of the abandoned attempt changes nothing
            c.Sessions.CompleteSettle(c.Sessions.All.First(o => o.Kind == "settle"), true);
            Assert.AreEqual(0, c.Sessions.Begins, "a stale settle must not start the commit");
            c.AssertClean();
        }

        // ================================================================== the client leaves
        [Test]
        public void ClientLeavesBeforeTheTravelStarted_AbandonsIt_WithoutClosingTheSession()
        {
            var rig = new SagaRig(manual: true);
            Assert.IsTrue(rig.Begin());
            rig.GoneEvent();
            Assert.AreEqual(SagaState.Failed, rig.Saga.State);
            Assert.AreEqual(0, rig.Host.Inert.Count);
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            Assert.AreEqual(0, rig.Sessions.Begins, "nothing is committed for a player that left");
            Assert.AreEqual(0, rig.Sessions.Closes, "the normal logout closes the character");
            rig.AssertClean();
        }

        [Test]
        public void ClientLeavesWhileTheCommitIsOut_BeginOk_ParksAtOnce()
        {
            var rig = new SagaRig(manual: true);
            Assert.IsTrue(rig.Begin());
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            Assert.AreEqual(SagaState.Committing, rig.Saga.State);
            Assert.IsTrue(rig.Saga.CaptureForbidden);
            rig.GoneEvent();
            Assert.AreEqual(1, rig.Sessions.Count("close:final"), "the capture is queued behind the request: the session layer stores it after a refusal and ignores it when a redirect is out (verification F08)");
            Assert.AreEqual(0, rig.Sessions.Count("close:null"), "the outcome is not known yet");
            string tid = NewId();
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Ok(tid));
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            Assert.AreEqual(0, rig.Sessions.Aborts);
            rig.AssertClean();
        }

        [Test]
        public void ClientLeavesWhileTheCommitIsOut_BeginFails_ReleasesAsLastStored()
        {
            var rig = new SagaRig(manual: true);
            rig.Begin();
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            rig.GoneEvent();
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Fail(DbStatus.Throttled));
            Assert.AreEqual(SagaState.Failed, rig.Saga.State);
            Assert.AreEqual(1, rig.Sessions.CloseFinals, "a player that is gone and was never handed off is stored like a normal logout: the capture holds the progress since the last autosave (verification F08)");
            Assert.AreEqual(1, rig.Sessions.Closes, "one close, not two");
            Assert.IsFalse(rig.Saga.CaptureForbidden, "after a certain refusal nothing was handed off");
            Assert.AreEqual(0, rig.Host.Inert.Count);
            rig.AssertClean();
        }

        [Test]
        public void ClientGone_IsIdempotent_InEitherEventOrder()
        {
            // the network event first, the despawn path second
            var a = new SagaRig();
            a.Begin();
            a.GoneEvent();
            a.Saga.OnClientGone();
            a.Saga.OnClientGone();
            Assert.AreEqual(1, a.Sessions.Count("close:null"), "one park, however many events");
            // the poll first (the connection vanished without an event), the event later
            var b = new SagaRig();
            b.Begin();
            b.Host.Connected.Remove(SagaRig.Conn);
            b.Saga.Tick();
            Assert.IsTrue(b.Saga.ClientGone);
            Assert.AreEqual(1, b.Sessions.Count("close:null"));
            b.Saga.OnClientGone();
            Assert.AreEqual(1, b.Sessions.Count("close:null"));
            a.AssertClean();
            b.AssertClean();
        }

        [Test]
        public void AParkClose_ThatIsNotAnswered_IsRetriedOnTick()
        {
            var rig = new SagaRig();
            int calls = 0;
            rig.Sessions.CloseResult = op => ++calls == 1 ? new SaveOutcome { Status = DbStatus.Unavailable } : new SaveOutcome { Status = DbStatus.Ok };
            rig.Begin();
            rig.GoneEvent();
            Assert.AreEqual(1, rig.Sessions.Closes);
            rig.Saga.Tick();
            Assert.AreEqual(1, rig.Sessions.Closes, "not before the retry delay");
            rig.Clock.Advance(rig.Options.AbortRetryMs);
            rig.Saga.Tick();
            Assert.AreEqual(2, rig.Sessions.Closes);
            rig.Clock.Advance(rig.Options.AbortRetryMs);
            rig.Saga.Tick();
            Assert.AreEqual(2, rig.Sessions.Closes, "parked: no more");
        }

        // ================================================================== resolutions
        [Test]
        public void Accepted_WhileTheClientIsStillConnected_KicksAndDespawns_WithoutAbort()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok("a".PadLeft(32, 'a'));
            rig.Begin();
            rig.Resolve("a".PadLeft(32, 'a'), TransferResolution.Accepted);
            Assert.AreEqual(SagaState.Accepted, rig.Saga.State);
            Assert.AreEqual(1, rig.Host.Kicks.Count);
            Assert.AreEqual("Moved", rig.Host.Despawns.Single());
            Assert.AreEqual(0, rig.Sessions.Aborts);
            Assert.AreEqual(1, rig.Sessions.Detaches);
            rig.AssertClean();
        }

        [TestCase(TransferResolution.Aborted, SagaState.Aborted)]
        [TestCase(TransferResolution.Expired, SagaState.Expired)]
        public void AbortedOrExpired_WithTheClientStillHere_AbortsThenResumes(TransferResolution kind, SagaState expected)
        {
            var rig = new SagaRig();
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid);
            rig.Begin();
            rig.Resolve(tid, kind);
            Assert.AreEqual(expected, rig.Saga.State);
            Assert.AreEqual(1, rig.Sessions.Aborts);
            Assert.AreEqual(0, rig.Sessions.Detaches);
            Assert.IsFalse(rig.Host.Inert.Contains(rig.Character.CharacterId), "the player may act again");
            Assert.AreEqual(TravelTexts.Aborted, rig.Host.Tells.Single());
            Assert.AreEqual(0, rig.Sessions.Closes, "the character stays on this node");
            Assert.AreEqual(0, rig.Host.Despawns.Count);
            rig.AssertClean();
        }

        [TestCase(TransferResolution.Aborted, SagaState.Aborted)]
        [TestCase(TransferResolution.Expired, SagaState.Expired)]
        public void AbortedOrExpired_WithTheClientGone_AbortsThenReleases(TransferResolution kind, SagaState expected)
        {
            var rig = new SagaRig();
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid);
            rig.Begin();
            rig.GoneEvent();
            Assert.AreEqual(1, rig.Sessions.Closes);
            rig.Resolve(tid, kind);
            Assert.AreEqual(expected, rig.Saga.State);
            Assert.AreEqual(1, rig.Sessions.Aborts);
            Assert.AreEqual(2, rig.Sessions.Closes, "the character is released as the hand-off left it");
            Assert.AreEqual(0, rig.Sessions.CloseFinals);
            Assert.AreEqual(0, rig.Host.Tells.Count, "nobody is left to tell");
            rig.AssertClean();
        }

        [Test]
        public void DuplicateAndConflictingResolutions_ChangeNothing()
        {
            var rig = new SagaRig();
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid);
            rig.Begin();
            rig.Resolve(tid, TransferResolution.Accepted);
            rig.Resolve(tid, TransferResolution.Accepted);
            rig.Resolve(tid, TransferResolution.Aborted);
            rig.Resolve(tid, TransferResolution.Expired);
            Assert.AreEqual(SagaState.Accepted, rig.Saga.State);
            Assert.AreEqual(1, rig.Sessions.Detaches);
            Assert.AreEqual(0, rig.Sessions.Aborts);
            Assert.AreEqual(3, rig.Saga.Anomalies);
            Assert.AreEqual(1, rig.FinishedCount);
        }

        [Test]
        public void AResolutionForAnotherTransfer_OrAGarbageOne_IsIgnored()
        {
            var rig = new SagaRig();
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid);
            rig.Begin();
            rig.Resolve(NewId(), TransferResolution.Aborted);
            rig.Resolve("", TransferResolution.Accepted);
            rig.Resolve(null, TransferResolution.Accepted);
            rig.Saga.OnTransferResolved(tid, (TransferResolution)99);
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
            Assert.AreEqual(0, rig.Sessions.Aborts);
            Assert.AreEqual(0, rig.Sessions.Detaches);
            Assert.AreEqual(4, rig.Saga.Anomalies);
        }

        [Test]
        public void AResolutionBeforeTheCommitAnswer_IsKeptAndAppliedWhenTheAnswerNamesIt()
        {
            var rig = new SagaRig(manual: true);
            rig.Begin();
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            string tid = NewId();
            rig.Resolve(tid, TransferResolution.Accepted);
            Assert.AreEqual(SagaState.Committing, rig.Saga.State);
            Assert.AreEqual(0, rig.Sessions.Detaches);
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Ok(tid));
            Assert.AreEqual(SagaState.Accepted, rig.Saga.State);
            Assert.AreEqual(1, rig.Sessions.Detaches);
            rig.AssertClean();

            var other = new SagaRig(manual: true);
            other.Begin();
            other.Sessions.CompleteSettle(other.Sessions.Next("settle"), true);
            other.Resolve(NewId(), TransferResolution.Accepted);
            other.Sessions.CompleteBegin(other.Sessions.Next("begin"), BeginTransferResult.Ok(NewId()));
            Assert.AreEqual(SagaState.Parked, other.Saga.State, "a resolution for a different transfer is not applied");
        }

        [Test]
        public void AResolutionBeforeTheQuiesceEnded_Idle_OrAfterFailure_IsNothing()
        {
            var rig = new SagaRig();
            rig.Saga.OnTransferResolved(NewId(), TransferResolution.Accepted);
            Assert.AreEqual(SagaState.Idle, rig.Saga.State);
            Assert.AreEqual(1, rig.Saga.Anomalies);
            Assert.AreEqual(0, rig.Sessions.Detaches);
        }

        // ================================================================== the deadline and the safety net
        [Test]
        public void TheDeadline_IsTicketLifePlusGrace_OnTheMonotonicClock_AndSelfAborts()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(NewId(), 20_000);
            rig.Begin();
            long start = rig.Clock.Now;
            Assert.AreEqual(start + 20_000 + rig.Options.ParkGraceMs, rig.Saga.DeadlineMs);
            rig.GoneEvent();
            rig.Clock.Advance(20_000 + rig.Options.ParkGraceMs - 1);
            rig.Saga.Tick();
            Assert.AreEqual(SagaState.Parked, rig.Saga.State, "one millisecond before the deadline nothing happens");
            Assert.AreEqual(0, rig.Sessions.Aborts);
            rig.Clock.Advance(1);
            rig.Saga.Tick();
            Assert.AreEqual(SagaState.Expired, rig.Saga.State);
            Assert.AreEqual(1, rig.Sessions.Aborts);
            Assert.AreEqual(0, rig.Sessions.Detaches);
            Assert.AreEqual(2, rig.Sessions.Closes, "gone: released after the abort");
            rig.AssertClean();
        }

        [Test]
        public void TheTicketLife_ComesFromTheHubsAnswer_WhenItGivesOne_AndIsCapped()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(NewId(), 7_000);
            rig.Begin();
            Assert.AreEqual(rig.Clock.Now + 7_000 + rig.Options.ParkGraceMs, rig.Saga.DeadlineMs);
            var huge = new SagaRig();
            huge.Sessions.BeginResult = op => BeginTransferResult.Ok(NewId(), long.MaxValue / 4);
            huge.Begin();
            Assert.AreEqual(huge.Clock.Now + huge.Options.MaxTicketTtlMs + huge.Options.ParkGraceMs, huge.Saga.DeadlineMs, "a hub that claims a huge ticket life is not trusted past the cap");
        }

        [Test]
        public void AClientThatDoesNotLeave_IsKickedAfterClientLeaveKickMs_Once()
        {
            var rig = new SagaRig();
            rig.Begin();
            rig.Clock.Advance(rig.Options.ClientLeaveKickMs - 1);
            rig.Saga.Tick();
            Assert.AreEqual(0, rig.Host.Kicks.Count);
            rig.Clock.Advance(1);
            rig.Saga.Tick();
            Assert.AreEqual(1, rig.Host.Kicks.Count);
            rig.Saga.Tick();
            rig.Saga.Tick();
            Assert.AreEqual(1, rig.Host.Kicks.Count, "once");
            // the kick makes the connection go: the same path as any departure
            rig.GoneEvent();
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
        }

        // ================================================================== abort that cannot complete
        [Test]
        public void AbortUnavailable_IsRetriedThenSucceeds_AndNeverGivesUpTooEarly()
        {
            var rig = new SagaRig();
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid);
            int n = 0;
            rig.Sessions.AbortResult = op => ++n < 3 ? new TransferOutcome { Status = n == 1 ? DbStatus.Unavailable : DbStatus.Throttled } : new TransferOutcome { Status = DbStatus.Ok };
            rig.Begin();
            rig.Resolve(tid, TransferResolution.Aborted);
            Assert.AreEqual(SagaState.Parked, rig.Saga.State, "still waiting for the abort");
            Assert.AreEqual(1, rig.Sessions.Aborts);
            rig.Saga.Tick();
            Assert.AreEqual(1, rig.Sessions.Aborts, "not before the retry delay");
            rig.Clock.Advance(rig.Options.AbortRetryMs);
            rig.Saga.Tick();
            Assert.AreEqual(2, rig.Sessions.Aborts);
            rig.Clock.Advance(rig.Options.AbortRetryMs);
            rig.Saga.Tick();
            Assert.AreEqual(SagaState.Aborted, rig.Saga.State);
            Assert.AreEqual(3, rig.Sessions.Aborts);
            rig.AssertClean();
        }

        [Test]
        public void AbortFenced_MeansTheSessionIsLost_Failed_AndKicked()
        {
            var rig = new SagaRig();
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid);
            rig.Sessions.AbortResult = op => new TransferOutcome { Status = DbStatus.Fenced };
            rig.Begin();
            rig.Resolve(tid, TransferResolution.Expired);
            Assert.AreEqual(SagaState.Failed, rig.Saga.State);
            Assert.AreEqual(1, rig.Host.Kicks.Count);
            Assert.AreEqual(0, rig.Sessions.Detaches);
            rig.AssertClean();
        }

        [Test]
        public void AbortThatNeverCompletes_GivesUpAfterTheAttempts_AndFails()
        {
            var rig = new SagaRig(options: new SagaOptions { MaxAbortAttempts = 3, AbortRetryMs = 100 });
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid);
            rig.Sessions.AbortResult = op => new TransferOutcome { Status = DbStatus.Unavailable };
            rig.Begin();
            rig.Resolve(tid, TransferResolution.Aborted);
            for (int i = 0; i < 10 && !rig.Saga.IsTerminal; i++)
            {
                rig.Clock.Advance(100);
                rig.Saga.Tick();
            }
            Assert.AreEqual(SagaState.Failed, rig.Saga.State);
            Assert.AreEqual(3, rig.Sessions.Aborts);
            Assert.AreEqual(1, rig.FinishedCount);
        }

        [Test]
        public void AbortInvalid_MeansTheSessionLayerResolvedItAlready_TreatedAsDone()
        {
            var rig = new SagaRig();
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid);
            rig.Sessions.AbortResult = op => new TransferOutcome { Status = DbStatus.Invalid, Message = "no hand-off is pending" };
            rig.Begin();
            rig.GoneEvent();
            rig.Resolve(tid, TransferResolution.Expired);
            Assert.AreEqual(SagaState.Expired, rig.Saga.State);
            rig.AssertClean();
        }

        // ================================================================== a commit whose answer is lost
        [Test]
        public void BeginOutcomeUnknown_StaysFrozen_AndAdoptsTheIdOfTheHubsResolution()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            rig.Begin();
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
            Assert.IsFalse(rig.Saga.TransferIdKnown);
            Assert.IsTrue(rig.Host.Inert.Contains(rig.Character.CharacterId), "it may have been committed: the character stays frozen");
            Assert.AreEqual(0, rig.Host.Tells.Count);
            string tid = NewId();
            rig.Resolve(tid, TransferResolution.Accepted);
            Assert.AreEqual(SagaState.Parked, rig.Saga.State, "a resolution is not adopted for an unknown hand-off unless the session layer confirms the id (verification F03): here it says nothing is stored");
            Assert.IsFalse(rig.Saga.TransferIdKnown);
            Assert.AreEqual(1, rig.Saga.Anomalies);
            Assert.AreEqual(0, rig.Sessions.Detaches);

            // the session layer reconciled and adopted the stored hand-off: the id is confirmed, the hub's word applies
            var confirmed = new SagaRig();
            confirmed.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            confirmed.Begin();
            confirmed.Character.State = SessionState.InTransit;
            confirmed.Character.TransferId = tid;
            confirmed.Resolve(tid, TransferResolution.Accepted);
            Assert.AreEqual(SagaState.Accepted, confirmed.Saga.State);
            Assert.AreEqual(1, confirmed.Sessions.Detaches);
            confirmed.AssertClean();
        }

        [Test]
        public void BeginOutcomeUnknown_ClientGone_ParksAndLetsTheManagerDecide_ThenDeadlineAborts()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            rig.Begin();
            rig.GoneEvent();
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            rig.Clock.Advance(rig.Options.TicketTtlMs + rig.Options.ParkGraceMs);
            rig.Saga.Tick();
            Assert.AreEqual(SagaState.Expired, rig.Saga.State);
            rig.AssertClean();
        }

        // ================================================================== misc
        [Test]
        public void Finished_IsRaisedOnce_AndAHandlerThatThrowsDoesNotBreakTheMachine()
        {
            var rig = new SagaRig();
            rig.Saga.Finished += s => throw new InvalidOperationException("boom");
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid);
            rig.Begin();
            Assert.DoesNotThrow(() => rig.Resolve(tid, TransferResolution.Accepted));
            Assert.AreEqual(SagaState.Accepted, rig.Saga.State);
            Assert.AreEqual(1, rig.FinishedCount);
        }

        [Test]
        public void NoSecretAndNoAccountName_InAnyLogLine()
        {
            var rig = new SagaRig();
            var lines = new List<string>();
            rig.Saga.Log = lines.Add;
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid);
            rig.Begin();
            rig.GoneEvent();
            rig.Resolve(tid, TransferResolution.Accepted);
            Assert.IsNotEmpty(lines);
            foreach (string l in lines)
            {
                StringAssert.DoesNotContain("secret", l.ToLowerInvariant());
                StringAssert.DoesNotContain("ps-1", l, "the account id/pseudonym is not logged here");
            }
        }

        [Test]
        public void SagaOptions_Validate_AndFromTiming()
        {
            Assert.IsTrue(new SagaOptions().Validate(out _));
            Assert.IsFalse(new SagaOptions { TicketTtlMs = 0 }.Validate(out _));
            Assert.IsFalse(new SagaOptions { MaxTicketTtlMs = 1 }.Validate(out _));
            Assert.Throws<ArgumentException>(() => new RedirectSaga(new FakeSessions(new List<string>()), new FakeHost(new List<string>()), () => 0, new SagaOptions { ClientLeaveKickMs = 0 }));
            var t = new ClusterTiming();
            SagaOptions o = SagaOptions.FromTiming(t);
            Assert.AreEqual(t.RedirectTtlMs, o.TicketTtlMs);
            Assert.IsTrue(o.Validate(out _));
        }

        [Test]
        public void TravelTexts_AreFixedAndNeverEchoAnythingVariable()
        {
            foreach (DbStatus s in Enum.GetValues(typeof(DbStatus)))
                Assert.IsNotEmpty(TravelTexts.ForBeginStatus(s));
            foreach (AllocateOutcome oc in Enum.GetValues(typeof(AllocateOutcome)))
                foreach (AllocateRefusal r in Enum.GetValues(typeof(AllocateRefusal)))
                    Assert.IsNotEmpty(TravelTexts.ForAllocate(oc, r));
            Assert.AreEqual(TravelTexts.NoCapacity, TravelTexts.ForAllocate(AllocateOutcome.NoCapacity, AllocateRefusal.None));
            Assert.IsTrue(new AllocateResult { Outcome = AllocateOutcome.Ok, RunId = "run:abc" }.IsOk);
            Assert.IsFalse(new AllocateResult { Outcome = AllocateOutcome.Ok, RunId = "" }.IsOk);
        }
    }
}
#endif
