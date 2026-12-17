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
    /// ADVERSARIAL VERIFICATION, lens 2 (conformance to the real contracts): the redirect saga driven against the REAL <see cref="SessionManager"/> (in-memory database, scripted faults, a FIFO serial executor),
    /// through an adapter written the way the Unity one will be. Tests named Verify_* that FAIL are findings (see the report); the Positive_* tests document what holds.
    /// </summary>
    public class ClusterGlueVerifyRealSessionTests
    {
        // ================================================================== F1: an unanswered BeginTransfer
        /// <summary>
        /// The begin's answer is lost but the hand-off IS committed (DESIGN2 3.6: "an unanswered BeginTransfer makes the session doubtful"). The hub restarts, so no resolution ever comes. At the deadline the saga
        /// asks the session layer to take the character back: the REAL manager answers Invalid ("no hand-off is pending") because the session is still Active with an unreconciled PendingTransfer, and the saga reads Invalid as
        /// "resolved already", declares Expired and RESUMES the player, while the database holds the character InTransit.
        /// </summary>
        [Test]
        public void Verify_UnknownBegin_ThenTheDeadline_DoesNotResumeAPlayerWhoseHandOffIsStored()
        {
            using (var rig = new GlueRig())
            {
                rig.SrcDb.Script("BeginTransfer", VFault.ThrowUnknownAfter);
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                Assert.AreEqual(SagaState.Parked, saga.State, "an unanswered begin parks (the safe direction)");
                Assert.IsFalse(saga.TransferIdKnown);
                Assert.IsTrue(rig.DbInTransit(), "precondition: the answer was lost but the hand-off IS committed");

                rig.Clock.Advance(saga.DeadlineMs - rig.Clock.NowMs + 1);
                saga.Tick();
                rig.Src.Pump();

                bool resumed = rig.Host.Players.ContainsKey(rig.Char.Id) && !rig.Host.Inert.Contains(rig.Char.Id);
                Assert.IsFalse(resumed && rig.DbInTransit(),
                    "saga " + saga.State + ": the player was resumed (inert exited, told '" + string.Join("|", rig.Host.Tells) + "') while the database still holds the character InTransit with the hand-off's state: it can act on state the destination may still receive");
            }
        }

        /// <summary>The same lost answer, but the destination DID take the character and the hub says Accepted. The real manager's Detach is a no-op for an Active session with an unreconciled PendingTransfer: the session lingers.</summary>
        [Test]
        public void Verify_UnknownBegin_ThenAccepted_ForgetsTheSourceSession()
        {
            using (var rig = new GlueRig())
            {
                rig.SrcDb.Script("BeginTransfer", VFault.ThrowUnknownAfter);
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                Assert.IsFalse(saga.TransferIdKnown);
                string tid = rig.Row().Transfer.Id;
                OpenResult accepted = rig.Dst.Accept(rig.Account.Id, rig.Char.Id, tid, RealmIds.Dungeon(GlueRig.RunId));
                Assert.IsTrue(accepted.IsOk, accepted.Message);

                saga.OnTransferResolved(tid, TransferResolution.Accepted);
                rig.Src.Pump();

                Assert.AreEqual(SagaState.Accepted, saga.State);
                Assert.IsNull(rig.Src.Find(rig.Char.Id), "the source still holds a live session for a character the destination owns (it would be listed in every NodeReport and never be renewed or closed)");
            }
        }

        /// <summary>
        /// The hub's Accepted is delivered the way the NODE AGENT documents it ("hand it to SessionManager.TransferResolved"): the session manager detaches the session, the saga is not told. At the deadline the saga asks for the abort,
        /// the manager answers Invalid (nothing pending), and the saga resumes the player: a character the destination owns is playable at the source again.
        /// </summary>
        [Test]
        public void Verify_AcceptedHandedOnlyToTheSessionManager_SagaDoesNotResumeThePlayerAtTheDeadline()
        {
            using (var rig = new GlueRig())
            {
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                string tid = saga.TransferId;
                Assert.IsTrue(rig.Dst.Accept(rig.Account.Id, rig.Char.Id, tid, RealmIds.Dungeon(GlueRig.RunId)).IsOk);
                Assert.IsTrue(rig.Src.TransferResolved(tid, TransferResolution.Accepted).IsOk);

                rig.Clock.Advance(saga.DeadlineMs - rig.Clock.NowMs + 1);
                saga.Tick();

                bool destHolds = rig.Row().Lease != null && rig.Row().Lease.Host.ServerId == "dungeon-1";
                bool resumed = rig.Host.Players.ContainsKey(rig.Char.Id) && !rig.Host.Inert.Contains(rig.Char.Id);
                Assert.IsTrue(destHolds, "precondition");
                Assert.IsFalse(resumed, "saga " + saga.State + ": the source player was resumed (told '" + string.Join("|", rig.Host.Tells) + "') for a character the destination holds: the saga read the manager's Invalid ('no hand-off pending') as 'the character is back'");
            }
        }

        /// <summary>The hub's Accepted is lost (a hub restart), the player has left (parked) and the manager's own Pump reaches the parked deadline first: it finds the destination has the character and marks the session LOST. The saga's abort then answers Invalid and the saga reports Expired ("the character is back").</summary>
        [Test]
        public void Verify_AcceptedLost_ManagerGivesUpFirst_SagaVerdictIsNotExpired()
        {
            using (var rig = new GlueRig())
            {
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                string tid = saga.TransferId;
                rig.Host.Connected.Remove(5);
                saga.OnClientGone();
                Assert.AreEqual(SessionState.Parked, s.State);
                Assert.IsTrue(rig.Dst.Accept(rig.Account.Id, rig.Char.Id, tid, RealmIds.Dungeon(GlueRig.RunId)).IsOk);

                rig.Clock.Advance(saga.DeadlineMs - rig.Clock.NowMs + 1);
                rig.Src.Pump();                  // the manager's maintenance runs before the saga's tick (either order happens)
                Assert.AreEqual(SessionState.Lost, s.State, "precondition: the manager found that the destination took the character");
                saga.Tick();

                Assert.AreNotEqual(SagaState.Expired, saga.State, "the saga says 'Expired' (the character is back) while the database says the destination holds it and the session is Lost");
                Assert.AreNotEqual(SagaState.Aborted, saga.State);
            }
        }

        /// <summary>
        /// The hub's Accepted overtakes the begin's own answer (the answer is slow on its way back: the destination redeemed at once). The saga keeps the early resolution and must apply it when the answer names the same transfer.
        /// </summary>
        [Test]
        public void Verify_AcceptedOvertakingTheBeginAnswer_IsAppliedWhenTheAnswerArrives()
        {
            using (var rig = new GlueRig())
            {
                rig.S.Async = true;
                rig.S.DelayAnswers = true;
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                Assert.IsTrue(rig.S.RunOne(), "settle executes");
                Assert.IsTrue(rig.S.DeliverOneAnswer(), "settle answers");
                Assert.AreEqual(SagaState.Committing, saga.State);
                Assert.IsTrue(rig.S.RunOne(), "the begin executes at the database; its ANSWER is still on the way");
                CharacterRecord row = rig.Row();
                string tid = row.Transfer.Id;
                Assert.IsTrue(rig.Dst.Accept(rig.Account.Id, rig.Char.Id, tid, RealmIds.Dungeon(GlueRig.RunId)).IsOk);
                saga.OnTransferResolved(tid, TransferResolution.Accepted);     // the hub's resolution overtakes the answer
                Assert.AreEqual(SagaState.Committing, saga.State);

                Assert.IsTrue(rig.S.DeliverOneAnswer(), "the begin's answer arrives");
                rig.S.RunAll();

                Assert.AreEqual(SagaState.Accepted, saga.State, "the early resolution was kept but not applied (" + saga + ", anomalies " + saga.Anomalies + ")");
            }
        }

        // ================================================================== F2: two sagas for one character
        /// <summary>
        /// The glue has no per-character exclusion: <see cref="RedirectSaga.Begin"/> refuses only a session that is not Active, and with the asynchronous executor a session stays Active until the first begin has RUN.
        /// A second travel request (a portal double click, a hostile client) therefore starts a second saga: it captures AFTER the first begin was sent, and when it fails it resumes the character the first saga froze.
        /// </summary>
        [Test]
        public void Verify_TwoSagasForOneCharacter_AsyncExecutor_AreNotBothAccepted_OrAtLeastDoNoHarm()
        {
            using (var rig = new GlueRig())
            {
                rig.S.Async = true;
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga1 = rig.NewSaga();
                RedirectSaga saga2 = rig.NewSaga();
                Assert.IsTrue(saga1.Begin(s, 5, GlueRig.ToDungeon(), out string why1), why1);
                bool second = saga2.Begin(s, 5, GlueRig.ToDungeon(), out string why2);
                rig.S.RunAll();
                rig.Src.Pump();

                string id = rig.Char.Id;
                Assert.AreEqual(SagaState.Parked, saga1.State, "the first travel is committed");
                Assert.IsTrue(rig.DbInTransit());
                Assert.AreEqual(0, rig.Host.CapturesAfterBegin,
                    "after the first hand-off was sent the character must never be captured again (second saga accepted: " + second + ", its state " + saga2.State + ")");
                Assert.IsTrue(rig.Host.Inert.Contains(id) || !rig.Host.Players.ContainsKey(id),
                    "the first saga's hand-off is committed but the second saga's failure resumed the character from inert (resumes: " + rig.Host.Resumes + ")");
            }
        }

        // ================================================================== F3: a refused hand-off and a player who left meanwhile
        /// <summary>
        /// The begin is refused FOR CERTAIN (the database was unavailable, nothing committed) while the player leaves. The departure path was told to pass null (CaptureForbidden is true from the moment the begin was sent) and the saga's own backstop
        /// also closes with null: the capture that was taken for the hand-off, which holds the player's progress since the last autosave, is stored by nobody.
        /// </summary>
        [Test]
        public void Verify_BeginRefusedForCertain_WhilePlayerLeaves_StoresTheCaptureLikeANormalLogout()
        {
            using (var rig = new GlueRig(storedInv: 10))
            {
                rig.S.Async = true;
                rig.SrcDb.Script("BeginTransfer", VFault.ThrowKnown);
                LiveCharacter s = rig.OpenOnSource(5, live: 7);          // the player used 3 items since the last save
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                Assert.IsTrue(rig.S.RunOne(), "settle");                    // -> capture (7) -> begin posted
                Assert.IsTrue(saga.CaptureForbidden);

                rig.Host.Connected.Remove(5);                               // the player leaves while the begin is out
                saga.OnClientGone();
                IDictionary<string, string> final = saga.CaptureForbidden ? null : new Dictionary<string, string> { { "inv", "7" } };   // the documented departure path
                rig.S.Close(s, final, null);
                rig.S.RunAll();

                Assert.AreEqual(SagaState.Failed, saga.State);
                Assert.IsNull(rig.Row().Lease, "the character was released");
                Assert.AreEqual(7, rig.StoredInv(), "the progress the player had when the begin failed (7) is lost: the character was released with the last autosave (" + rig.StoredInv() + ")");
            }
        }

        // ================================================================== what holds
        [Test]
        public void Positive_Accepted_ManagerResolvesFirst_ThenTheSaga_NoSecondWrite()
        {
            using (var rig = new GlueRig())
            {
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                Assert.IsTrue(saga.TransferIdKnown);
                string tid = saga.TransferId;
                rig.Host.Connected.Remove(5);
                saga.OnClientGone();
                Assert.AreEqual(SessionState.Parked, s.State);
                Assert.IsTrue(rig.Dst.Accept(rig.Account.Id, rig.Char.Id, tid, RealmIds.Dungeon(GlueRig.RunId)).IsOk);

                Assert.IsTrue(rig.Src.TransferResolved(tid, TransferResolution.Accepted).IsOk);   // the node agent's wiring
                saga.OnTransferResolved(tid, TransferResolution.Accepted);                          // and the saga's

                Assert.AreEqual(SagaState.Accepted, saga.State);
                Assert.IsNull(rig.Src.Find(rig.Char.Id));
                Assert.AreEqual(0, rig.SrcDb.Count("AbortTransfer"));
                Assert.AreEqual(0, rig.SrcDb.Count("Release"));
                Assert.AreEqual(0, rig.SrcDb.Count("Save"), "the source never writes the character again");
                Assert.AreEqual(0, rig.Host.CapturesAfterBegin);
            }
        }

        [Test]
        public void Positive_Accepted_SagaResolvesFirst_ThenTheManager_IsHarmless()
        {
            using (var rig = new GlueRig())
            {
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                string tid = saga.TransferId;
                Assert.IsTrue(rig.Dst.Accept(rig.Account.Id, rig.Char.Id, tid, RealmIds.Dungeon(GlueRig.RunId)).IsOk);
                saga.OnTransferResolved(tid, TransferResolution.Accepted);                          // the client was still connected: kicked
                TransferResolveResult r = rig.Src.TransferResolved(tid, TransferResolution.Accepted);
                Assert.IsFalse(r.Found, "nothing left to resolve");
                Assert.AreEqual(SagaState.Accepted, saga.State);
                Assert.IsNull(rig.Src.Find(rig.Char.Id));
                Assert.IsFalse(rig.Host.Players.ContainsKey(rig.Char.Id), "despawned (without a save)");
                Assert.AreEqual(0, rig.SrcDb.Count("Save"));
            }
        }

        [Test]
        public void Positive_Aborted_PlayerStillHere_ManagerFirst_ResumesTheCharacterAtTheSource()
        {
            using (var rig = new GlueRig())
            {
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                string tid = saga.TransferId;
                Assert.IsTrue(rig.Src.TransferResolved(tid, TransferResolution.Aborted).IsOk);
                saga.OnTransferResolved(tid, TransferResolution.Aborted);
                Assert.AreEqual(SagaState.Aborted, saga.State);
                Assert.IsFalse(rig.DbInTransit());
                Assert.AreEqual(SessionState.Active, s.State);
                Assert.IsFalse(rig.Host.Inert.Contains(rig.Char.Id), "resumed");
                Assert.IsTrue(rig.Host.Players.ContainsKey(rig.Char.Id));
            }
        }

        [Test]
        public void Positive_UnknownBegin_ClientGone_NoResolution_TheDeadlineReleasesTheCharacter()
        {
            using (var rig = new GlueRig())
            {
                rig.SrcDb.Script("BeginTransfer", VFault.ThrowUnknownAfter);
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                rig.Host.Connected.Remove(5);
                saga.OnClientGone();                      // Close(null): the manager reconciles, finds the hand-off stored and parks
                Assert.AreEqual(SessionState.Parked, s.State, "the manager adopted the stored hand-off while closing");
                rig.Clock.Advance(saga.DeadlineMs - rig.Clock.NowMs + 1);
                saga.Tick();
                rig.Src.Pump();
                Assert.IsTrue(saga.IsTerminal, "a lost resolution ends at the deadline: " + saga.State);
                Assert.IsNull(rig.Row().Lease, "the character is released as the hand-off left it");
                Assert.IsNull(rig.Src.Find(rig.Char.Id));
            }
        }

        [Test]
        public void Positive_HubRestart_ResolutionLost_ConnectedPlayer_DeadlineAbortResumesAtTheSource()
        {
            using (var rig = new GlueRig())
            {
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                Assert.AreEqual(SagaState.Parked, saga.State);
                rig.Clock.Advance(rig.Options.RedirectTtlMs + 6_000);
                saga.Tick();
                Assert.AreEqual(SagaState.Expired, saga.State);
                Assert.IsFalse(rig.DbInTransit());
                Assert.IsFalse(rig.Host.Inert.Contains(rig.Char.Id));
                Assert.AreEqual(SessionState.Active, s.State);
            }
        }

        [Test]
        public void Positive_DestinationAcceptsAtTheLastMoment_ThenTheSourceDeadlineAbort_IsRefusedByTheDatabase_NoDuplicate()
        {
            using (var rig = new GlueRig())
            {
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                string tid = saga.TransferId;
                rig.Clock.Advance(rig.Options.RedirectTtlMs - 100);
                Assert.IsTrue(rig.Dst.Accept(rig.Account.Id, rig.Char.Id, tid, RealmIds.Dungeon(GlueRig.RunId)).IsOk);
                // the hub's "Accepted" is lost (a hub restart): only the deadline remains
                rig.Clock.Advance(rig.Options.RedirectTtlMs);
                saga.Tick();
                rig.Src.Pump();
                Assert.IsTrue(saga.IsTerminal, saga.State.ToString());
                Assert.AreNotEqual(SagaState.Aborted, saga.State);
                Assert.AreNotEqual(SagaState.Expired, saga.State, "the destination owns the character: the abort must have been refused");
                Assert.IsFalse(rig.Host.Players.ContainsKey(rig.Char.Id), "the source player is removed, never resumed");
                Assert.AreEqual(0, rig.SrcDb.Count("Save"));
            }
        }

        [Test]
        public void Positive_SettleFailing_IsRetryable_AndExitsInert()
        {
            using (var rig = new GlueRig())
            {
                rig.S.SettleFailures = 1;
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                Assert.AreEqual(SagaState.Failed, saga.State);
                Assert.IsTrue(saga.Retryable);
                Assert.IsFalse(rig.Host.Inert.Contains(rig.Char.Id));
                RedirectSaga again = rig.NewSaga();
                Assert.IsTrue(again.Begin(s, 5, GlueRig.ToDungeon(), out why), why);
                Assert.AreEqual(SagaState.Parked, again.State, "a new attempt after the unavailable settle succeeds");
            }
        }
    }
}
#endif
