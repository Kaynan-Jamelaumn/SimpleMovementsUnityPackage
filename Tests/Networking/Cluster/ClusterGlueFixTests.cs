#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Tests for the FIXES of the verification findings F01 to F17 (the verifier's repro tests are in ClusterGlueVerify*Tests.cs and stay untouched). Each fix has tests that pin its edges: hostile input, every failure path, and a seeded explorer for the redirect saga with the
    /// real <see cref="SessionManager"/> that also drives the new characterId overload of <see cref="RedirectSaga.OnTransferResolved(string,string,TransferResolution)"/>.
    /// </summary>
    public class ClusterGlueFixTests
    {
        private static string NewId() => Ids.New();

        // ================================================================== F02: one saga per session
        [Test]
        public void F02_SecondSaga_ForOneSession_IsRefused_AndNeverCapturesOrTouchesInert()
        {
            var first = new SagaRig(manual: true);
            Assert.IsTrue(first.Begin());
            var second = new RedirectSaga(first.Sessions, first.Host, first.Clock.Source, first.Options);
            Assert.IsFalse(second.Begin(first.Character, SagaRig.Conn, SagaRig.ToDungeon(), out string why));
            Assert.AreEqual(TravelTexts.Busy, why);
            Assert.AreEqual(SagaState.Idle, second.State);
            Assert.AreEqual(1, first.Host.MakeInerts, "the refused saga did not freeze the character a second time");
            Assert.AreEqual(1, first.Sessions.Count("settle"), "and did not start a second quiesce");
            Assert.AreEqual(0, first.Host.Resumes);
            first.Sessions.CompleteSettle(first.Sessions.Next("settle"), true);
            Assert.AreEqual(1, first.Host.Captures, "one capture for one character");
        }

        [Test]
        public void F02_TheGuard_IsReleasedAtEveryTerminalState_SoALaterTravelWorks()
        {
            foreach (string end in new[] { "settle-failed", "refused", "accepted", "expired", "aborted", "client-left-early" })
            {
                var rig = new SagaRig(manual: true);
                Assert.IsTrue(rig.Begin(), end);
                string tid = NewId();
                switch (end)
                {
                    case "settle-failed":
                        rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), false);
                        break;
                    case "refused":
                        rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
                        rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Fail(DbStatus.Denied));
                        break;
                    case "client-left-early":
                        rig.GoneEvent();
                        break;
                    default:
                        rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
                        rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Ok(tid, 20_000));
                        rig.Resolve(tid, end == "accepted" ? TransferResolution.Accepted : end == "expired" ? TransferResolution.Expired : TransferResolution.Aborted);
                        while (rig.Sessions.Pending.Count > 0)
                            rig.Sessions.CompleteAbort(rig.Sessions.Pending.Last(), new TransferOutcome { Status = DbStatus.Ok });
                        break;
                }
                Assert.IsTrue(rig.Saga.IsTerminal, end + " " + rig.Saga.State);
                rig.Host.Connected.Add(SagaRig.Conn);
                rig.Character.State = SessionState.Active;
                var next = new RedirectSaga(rig.Sessions, rig.Host, rig.Clock.Source, rig.Options);
                Assert.IsTrue(next.Begin(rig.Character, SagaRig.Conn, SagaRig.ToDungeon(), out string why), end + ": " + why);
            }
        }

        [Test]
        public void F02_TheGuard_IsPerSession_NotGlobal()
        {
            var a = new SagaRig(manual: true);
            var b = new SagaRig(manual: true);
            Assert.IsTrue(a.Begin());
            Assert.IsTrue(b.Begin(), "another character travels independently");
        }

        // ================================================================== F03: the resolution names its character; early resolutions are kept per transfer
        [Test]
        public void F03_AResolutionForAnotherCharacter_IsAnAnomaly_InEveryState()
        {
            var rig = new SagaRig(manual: true);
            rig.Begin();
            string tid = NewId();
            rig.Saga.OnTransferResolved(NewId(), tid, TransferResolution.Accepted);          // Quiescing: not ours either way
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            rig.Saga.OnTransferResolved(NewId(), tid, TransferResolution.Accepted);          // Committing, another character
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Ok(tid, 20_000));
            Assert.AreEqual(SagaState.Parked, rig.Saga.State, "the other character's word was not kept");
            rig.Saga.OnTransferResolved(NewId(), tid, TransferResolution.Accepted);          // Parked, another character
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
            Assert.AreEqual(3, rig.Saga.Anomalies);
            rig.Saga.OnTransferResolved(null, tid, TransferResolution.Accepted);             // no character at all
            rig.Saga.OnTransferResolved("", tid, TransferResolution.Accepted);
            Assert.AreEqual(5, rig.Saga.Anomalies);
            rig.Saga.OnTransferResolved(rig.Character.CharacterId, tid, TransferResolution.Accepted);
            Assert.AreEqual(SagaState.Accepted, rig.Saga.State);
            rig.AssertClean();
        }

        [Test]
        public void F03_UnknownOutcome_AWordForAnotherCharacter_NeverStartsAReconcile()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            rig.Begin();
            int settles = rig.Sessions.Settles;
            for (int i = 0; i < 50; i++)
                rig.Saga.OnTransferResolved(NewId(), NewId(), TransferResolution.Accepted);
            Assert.AreEqual(settles, rig.Sessions.Settles, "a stray word costs nothing");
            Assert.AreEqual(50, rig.Saga.Anomalies);
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
        }

        [Test]
        public void F03_AStrayWordWithoutACharacter_CostsOneReconcile_ThenIsRateLimited()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            rig.Begin();
            int settles = rig.Sessions.Settles;
            for (int i = 0; i < 40; i++)
                rig.Saga.OnTransferResolved(NewId(), TransferResolution.Accepted);              // the node routes every resolution to every saga
            Assert.AreEqual(settles + 1, rig.Sessions.Settles, "the session layer is asked once, not once per stray word");
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
            Assert.IsTrue(rig.Host.Inert.Contains(rig.Character.CharacterId));
        }

        [Test]
        public void F03_EarlyResolutions_AreKeptPerTransferId_UpToABound_OldestFirstOut()
        {
            // the genuine word first, then seven others: still kept (the bound is 8)
            var rig = new SagaRig(manual: true);
            rig.Begin();
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            string tid = NewId();
            rig.Saga.OnTransferResolved(rig.Character.CharacterId, tid, TransferResolution.Aborted);
            for (int i = 0; i < 7; i++)
                rig.Saga.OnTransferResolved(rig.Character.CharacterId, NewId(), TransferResolution.Expired);
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Ok(tid, 20_000));
            Assert.AreEqual(1, rig.Sessions.Aborts, "the genuine early word was applied");

            // a flood: the genuine word is the oldest of nine and is dropped (a hub that floods is not trusted with unbounded memory)
            var flood = new SagaRig(manual: true);
            flood.Begin();
            flood.Sessions.CompleteSettle(flood.Sessions.Next("settle"), true);
            string tid2 = NewId();
            flood.Saga.OnTransferResolved(flood.Character.CharacterId, tid2, TransferResolution.Accepted);
            for (int i = 0; i < 20; i++)
                flood.Saga.OnTransferResolved(flood.Character.CharacterId, NewId(), TransferResolution.Expired);
            flood.Sessions.CompleteBegin(flood.Sessions.Next("begin"), BeginTransferResult.Ok(tid2, 20_000));
            Assert.AreEqual(SagaState.Parked, flood.Saga.State, "bounded: the oldest word was forgotten; the hub's resolution is repeated or the deadline decides");
            Assert.Greater(flood.Saga.Anomalies, 0);
        }

        [Test]
        public void F03_TwoEarlyWordsForOneTransfer_TheFirstStands()
        {
            var rig = new SagaRig(manual: true);
            rig.Begin();
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            string tid = NewId();
            rig.Saga.OnTransferResolved(rig.Character.CharacterId, tid, TransferResolution.Accepted);
            rig.Saga.OnTransferResolved(rig.Character.CharacterId, tid, TransferResolution.Aborted);   // conflicting
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Ok(tid, 20_000));
            Assert.AreEqual(SagaState.Accepted, rig.Saga.State);
            Assert.AreEqual(0, rig.Sessions.Aborts);
            Assert.AreEqual(1, rig.Saga.Anomalies);
        }

        // ================================================================== F01: Invalid is not proof; the unknown outcome is reconciled
        [Test]
        public void F01_AbortInvalid_IsReadTogetherWithTheSessionState()
        {
            foreach (SessionState st in new[] { SessionState.Active, SessionState.Lost, SessionState.Closed })
            {
                var rig = new SagaRig();
                string tid = NewId();
                rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid, 20_000);
                rig.Sessions.AbortResult = op => { rig.Character.State = st; return new TransferOutcome { Status = DbStatus.Invalid, Message = "no hand-off is pending" }; };
                rig.Begin();
                rig.Resolve(tid, TransferResolution.Expired);
                if (st == SessionState.Active)
                {
                    Assert.AreEqual(SagaState.Expired, rig.Saga.State, "Active: the character is back");
                    Assert.IsFalse(rig.Host.Inert.Contains(rig.Character.CharacterId));
                }
                else
                {
                    Assert.AreEqual(SagaState.Failed, rig.Saga.State, st + ": the character is NOT here");
                    Assert.AreEqual(0, rig.Host.Resumes, st + ": never resumed");
                    Assert.AreEqual(1, rig.Host.Kicks.Count, st + ": the player is kicked");
                    Assert.AreEqual("Kicked", rig.Host.Despawns.Single());
                }
            }
        }

        [Test]
        public void F01_AbortInvalid_WhileTheSessionIsStillInTransit_IsRetried()
        {
            var rig = new SagaRig();
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Ok(tid, 20_000);
            int n = 0;
            rig.Sessions.AbortResult = op =>
            {
                n++;
                if (n == 1)
                {
                    rig.Character.State = SessionState.InTransit;
                    return new TransferOutcome { Status = DbStatus.Invalid };
                }
                rig.Character.State = SessionState.Active;
                return new TransferOutcome { Status = DbStatus.Ok };
            };
            rig.Begin();
            rig.Resolve(tid, TransferResolution.Aborted);
            Assert.AreEqual(SagaState.Parked, rig.Saga.State, "not terminal on a contradiction");
            rig.Clock.Advance(rig.Options.AbortRetryMs);
            rig.Saga.Tick();
            Assert.AreEqual(SagaState.Aborted, rig.Saga.State);
            Assert.AreEqual(2, rig.Sessions.Aborts);
        }

        [Test]
        public void F01_UnknownOutcome_AtTheDeadline_ReconcilesFirst_NothingStored_ResumesAsExpired()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            rig.Begin();
            rig.Clock.Advance(rig.Options.TicketTtlMs + rig.Options.ParkGraceMs);
            rig.Saga.Tick();
            Assert.AreEqual(SagaState.Expired, rig.Saga.State);
            Assert.AreEqual(0, rig.Sessions.Aborts, "nothing was stored: there is nothing to abort");
            Assert.IsFalse(rig.Host.Inert.Contains(rig.Character.CharacterId), "the character is here and free");
            Assert.AreEqual(2, rig.Sessions.Settles, "the quiesce and the reconcile");
            rig.AssertClean();
        }

        [Test]
        public void F01_UnknownOutcome_AtTheDeadline_TheSessionAdoptedTheHandOff_AbortsIt()
        {
            var rig = new SagaRig();
            string tid = NewId();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            int settles = 0;
            rig.Sessions.SettleOk = () =>
            {
                if (++settles == 2)
                {
                    rig.Character.State = SessionState.InTransit;     // the reconcile adopted the stored hand-off
                    rig.Character.TransferId = tid;
                    return false;
                }
                return true;
            };
            rig.Begin();
            rig.Clock.Advance(rig.Options.TicketTtlMs + rig.Options.ParkGraceMs);
            rig.Saga.Tick();
            Assert.AreEqual(1, rig.Sessions.Aborts, "the adopted hand-off is taken back");
            Assert.AreEqual(SagaState.Expired, rig.Saga.State);
            Assert.AreEqual(tid, rig.Saga.TransferId);
        }

        [Test]
        public void F01_UnknownOutcome_AtTheDeadline_TheSessionIsLost_NeverResumed()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            int settles = 0;
            rig.Sessions.SettleOk = () =>
            {
                if (++settles == 2)
                {
                    rig.Character.State = SessionState.Lost;           // the reconcile found the character taken
                    return false;
                }
                return true;
            };
            rig.Begin();
            rig.Clock.Advance(rig.Options.TicketTtlMs + rig.Options.ParkGraceMs);
            rig.Saga.Tick();
            Assert.AreEqual(SagaState.Failed, rig.Saga.State);
            Assert.AreEqual(0, rig.Host.Resumes);
            Assert.AreEqual(0, rig.Sessions.Aborts);
            Assert.AreEqual(1, rig.Sessions.Count("close:null"), "a lost session is forgotten through its close");
            Assert.AreEqual("Kicked", rig.Host.Despawns.Single());
        }

        [Test]
        public void F01_UnknownOutcome_TheDatabaseCannotBeAsked_RetriesThenGivesUp_NeverResumes()
        {
            var rig = new SagaRig(options: new SagaOptions { MaxAbortAttempts = 4 });
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            int settles = 0;
            rig.Sessions.SettleOk = () => ++settles == 1;                   // the quiesce works; every reconcile fails (the session stays Active, not settled)
            rig.Begin();
            rig.Clock.Advance(rig.Options.TicketTtlMs + rig.Options.ParkGraceMs);
            for (int i = 0; i < 12 && !rig.Saga.IsTerminal; i++)
            {
                rig.Saga.Tick();
                rig.Clock.Advance(rig.Options.AbortRetryMs);
            }
            Assert.AreEqual(SagaState.Failed, rig.Saga.State);
            Assert.AreEqual(0, rig.Host.Resumes, "an unknown outcome is never resumed on a guess");
            Assert.AreEqual(1, rig.Host.Kicks.Count);
            Assert.AreEqual(1, rig.Sessions.Count("close:null"), "parked, so the manager decides at its own deadline");
            Assert.AreEqual(4, settles - 1, "exactly MaxAbortAttempts inconclusive reconciles");
        }

        [Test]
        public void F01_AHubWordThatThe_SessionDoesNotConfirm_DoesNotMakeAnAbortOfAForeignTransfer()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            rig.Begin();
            rig.Saga.OnTransferResolved(rig.Character.CharacterId, NewId(), TransferResolution.Expired);
            Assert.AreEqual(0, rig.Sessions.Aborts);
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
            Assert.IsTrue(rig.Host.Inert.Contains(rig.Character.CharacterId));
        }

        [Test]
        public void F01_ConfirmedUnknownHandOff_TheHubsWordArrivedBeforeTheDeadline_IsApplied_WithTheCharacterOverload()
        {
            foreach (TransferResolution kind in new[] { TransferResolution.Accepted, TransferResolution.Aborted, TransferResolution.Expired })
            {
                var rig = new SagaRig();
                string tid = NewId();
                rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
                rig.Begin();
                rig.Character.State = SessionState.InTransit;
                rig.Character.TransferId = tid;
                rig.Saga.OnTransferResolved(rig.Character.CharacterId, tid, kind);
                Assert.AreEqual(kind == TransferResolution.Accepted ? SagaState.Accepted : kind == TransferResolution.Aborted ? SagaState.Aborted : SagaState.Expired, rig.Saga.State, kind.ToString());
                Assert.AreEqual(kind == TransferResolution.Accepted ? 1 : 0, rig.Sessions.Detaches);
                Assert.AreEqual(kind == TransferResolution.Accepted ? 0 : 1, rig.Sessions.Aborts);
            }
        }

        [Test]
        public void F01_UnknownOutcome_TheSessionLostAndTheHubSaidAccepted_EndsAccepted_AndIsForgotten()
        {
            var rig = new SagaRig();
            rig.Sessions.BeginResult = op => BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true);
            rig.Begin();
            rig.Character.State = SessionState.Lost;
            rig.Saga.OnTransferResolved(rig.Character.CharacterId, NewId(), TransferResolution.Accepted);
            Assert.AreEqual(SagaState.Accepted, rig.Saga.State);
            Assert.AreEqual(0, rig.Host.Resumes);
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            Assert.AreEqual("Moved", rig.Host.Despawns.Single());
        }

        // ================================================================== F09: callbacks that never fire
        [Test]
        public void F09_BeginAnswerNeverComes_TimesOutAsUnknown_StaysFrozen_AndALateAnswerIsIgnored()
        {
            var rig = new SagaRig(manual: true);
            rig.Begin();
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            Assert.AreEqual(SagaState.Committing, rig.Saga.State);
            rig.Clock.Advance(rig.Options.BeginAnswerTimeoutMs - 1);
            rig.Saga.Tick();
            Assert.AreEqual(SagaState.Committing, rig.Saga.State, "just before the timeout");
            rig.Clock.Advance(1);
            rig.Saga.Tick();
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
            Assert.IsFalse(rig.Saga.TransferIdKnown);
            Assert.IsTrue(rig.Host.Inert.Contains(rig.Character.CharacterId), "it may have been committed: still frozen");
            Assert.Greater(rig.Saga.DeadlineMs, rig.Clock.Now);
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Ok(NewId(), 20_000));   // the late answer
            Assert.IsFalse(rig.Saga.TransferIdKnown, "a late answer after the timeout is ignored (the reconcile finds the truth)");
            Assert.AreEqual(SagaState.Parked, rig.Saga.State);
        }

        [Test]
        public void F09_AnAbortThatNeverAnswers_CountsAsAFailedAttempt_ThenIsRetried_ThenGivenUp()
        {
            var rig = new SagaRig(manual: true);
            rig.Begin();
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            string tid = NewId();
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Ok(tid, 20_000));
            rig.Resolve(tid, TransferResolution.Expired);
            Assert.AreEqual(1, rig.Sessions.Aborts);
            rig.Clock.Advance(rig.Options.AbortAnswerTimeoutMs);
            rig.Saga.Tick();                                   // the attempt timed out
            rig.Clock.Advance(rig.Options.AbortRetryMs);
            rig.Saga.Tick();                                   // retried
            Assert.AreEqual(2, rig.Sessions.Aborts);
            rig.Clock.Advance(rig.Options.AbortGiveUpMs);
            rig.Saga.Tick();
            Assert.AreEqual(SagaState.Failed, rig.Saga.State, "the saga stops trying after AbortGiveUpMs");
            Assert.AreEqual(1, rig.Host.Kicks.Count);
            Assert.AreEqual(1, rig.Sessions.Count("close:null"), "the session is parked: the manager takes the character back at its own deadline even if the kicked client never reports its departure");
            Assert.AreEqual(1, rig.FinishedCount);
        }

        [Test]
        public void F09_ALateAbortAnswer_AfterATimeout_IsStillApplied_AndTheRetrysAnswerIsIgnored()
        {
            var rig = new SagaRig(manual: true);
            rig.Begin();
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            string tid = NewId();
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Ok(tid, 20_000));
            rig.Resolve(tid, TransferResolution.Aborted);
            SessionOp first = rig.Sessions.Next("abort");
            rig.Clock.Advance(rig.Options.AbortAnswerTimeoutMs);
            rig.Saga.Tick();                                   // the first attempt timed out
            rig.Clock.Advance(rig.Options.AbortRetryMs);
            rig.Saga.Tick();                                   // the retry
            Assert.AreEqual(2, rig.Sessions.Aborts);
            SessionOp second = rig.Sessions.Pending.Last(p => p.Kind == "abort");
            rig.Sessions.CompleteAbort(first, new TransferOutcome { Status = DbStatus.Ok });
            Assert.AreEqual(SagaState.Aborted, rig.Saga.State);
            rig.Sessions.CompleteAbort(second, new TransferOutcome { Status = DbStatus.Fenced });
            Assert.AreEqual(SagaState.Aborted, rig.Saga.State, "terminal states never change");
            Assert.AreEqual(1, rig.FinishedCount);
        }

        [Test]
        public void F09_TheOptions_FromTiming_AreValid_AndCoverTheRpcTimeout()
        {
            var t = new ClusterTiming();
            SagaOptions o = SagaOptions.FromTiming(t);
            Assert.IsTrue(o.Validate(out string why), why);
            Assert.GreaterOrEqual(o.BeginAnswerTimeoutMs, t.RpcMs + t.SlackMs, "at least T_rpc plus a margin");
            Assert.GreaterOrEqual(o.AbortAnswerTimeoutMs, t.RpcMs);
            foreach (SagaOptions bad in new[] { new SagaOptions { BeginAnswerTimeoutMs = 0 }, new SagaOptions { AbortAnswerTimeoutMs = 0 }, new SagaOptions { AbortGiveUpMs = 0 } })
                Assert.IsFalse(bad.Validate(out _));
        }

        // ================================================================== F08: the capture of a hand-off that was refused for certain
        [Test]
        public void F08_RefusedForCertain_PlayerGoneSilently_StoresTheCaptureOnce_AndAllowsCapturesAgain()
        {
            var rig = new SagaRig(manual: true);
            rig.Begin();
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            Assert.IsTrue(rig.Saga.CaptureForbidden);
            rig.Host.Connected.Remove(SagaRig.Conn);                                   // the connection vanished, no event
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Fail(DbStatus.Throttled));
            Assert.AreEqual(SagaState.Failed, rig.Saga.State);
            Assert.AreEqual(1, rig.Sessions.CloseFinals, "stored like a normal logout");
            Assert.AreEqual(0, rig.Sessions.Count("close:null"));
            Assert.IsFalse(rig.Saga.CaptureForbidden);
        }

        [Test]
        public void F08_AnUnknownOutcome_NeverStoresTheCapture_AfterTheAnswer()
        {
            var rig = new SagaRig(manual: true);
            rig.Begin();
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Fail(DbStatus.Unavailable, "", unknown: true));
            rig.GoneEvent();
            Assert.AreEqual(0, rig.Sessions.CloseFinals);
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            Assert.IsTrue(rig.Saga.CaptureForbidden);
        }

        [Test]
        public void F08_ARefusedBegin_ForAConnectedPlayer_StoresNothing_AndTellsThePlayer()
        {
            var rig = new SagaRig(manual: true);
            rig.Begin();
            rig.Sessions.CompleteSettle(rig.Sessions.Next("settle"), true);
            rig.Sessions.CompleteBegin(rig.Sessions.Next("begin"), BeginTransferResult.Fail(DbStatus.Throttled));
            Assert.AreEqual(0, rig.Sessions.Closes);
            Assert.AreEqual(1, rig.Host.Tells.Count);
            Assert.IsFalse(rig.Host.Inert.Contains(rig.Character.CharacterId));
        }

        // ================================================================== F04 .. F07: the flows
        private sealed class FlowRig
        {
            public readonly List<string> Trace = new List<string>();
            public readonly GlueClock Clock = new GlueClock();
            public readonly FakeSessions Sessions;
            public readonly FakeHost Host;
            public readonly FakeGateway Gateway;
            public readonly EnterFlow Enter;
            public readonly RedeemFlow Redeem;

            public FlowRig(bool manualSessions = true, bool manualSpawn = true, long spawnTimeoutMs = 5_000)
            {
                Sessions = new FakeSessions(Trace) { Manual = manualSessions };
                Host = new FakeHost(Trace) { ManualSpawn = manualSpawn };
                Gateway = new FakeGateway(Trace);
                Enter = new EnterFlow(Sessions, Host, Gateway, Clock.Source, spawnTimeoutMs);
                Redeem = new RedeemFlow(Sessions, Host, Gateway, null, null, Clock.Source, spawnTimeoutMs);
            }

            public void OpenAll()
            {
                foreach (SessionOp op in Sessions.Pending.Where(p => p.Kind == "open" || p.Kind == "accept").ToList())
                    Sessions.CompleteOpen(op, FakeSessions.DefaultOpen(op));
            }

            public static RedeemArrival Arrival(long conn, string transferId = null, string characterId = null) =>
                new RedeemArrival { ConnKey = conn, Pseudonym = "ps-" + conn.ToString(CultureInfo.InvariantCulture), CharacterId = characterId ?? NewId(), TransferId = transferId ?? NewId(), RunId = "" };
        }

        [Test]
        public void F04_EnterLeaveEnter_ALeaveWhileTheFlowIsUnfinished_CancelsIt_AndReleases()
        {
            var rig = new FlowRig();
            rig.Host.Connected.Add(5);
            string ch = NewId();
            rig.Enter.OnEnterWorld(5, "ps-5", ch);
            rig.OpenAll();                                       // opened, the spawn is pending
            Assert.AreEqual(1, rig.Host.Spawns.Count);
            rig.Enter.OnGatewayEvent(new GatewayEvent { Kind = GatewayEventKind.LeaveWorld, ConnKey = 5, AccountId = "ps-5", CharacterId = ch });
            Assert.AreEqual(1, rig.Sessions.Count("close:null"), "released at once");
            Assert.AreEqual(0, rig.Enter.Count);
            rig.Host.Spawns[0].Sink.Spawned(5);                  // the late spawn
            Assert.AreEqual("Left", rig.Host.Despawns.Single());
            Assert.AreEqual(1, rig.Sessions.Count("close:null"), "not released twice");
            Assert.AreEqual(0, rig.Gateway.Reports.Count, "nobody awaits an answer for a flow the client left");
        }

        [Test]
        public void F04_ADuplicateEnter_WhileUnfinished_IsStillIgnored_AndALeaveForAnUnknownConnectionIsHarmless()
        {
            var rig = new FlowRig();
            string ch = NewId();
            rig.Enter.OnEnterWorld(5, "ps-5", ch);
            rig.Enter.OnEnterWorld(5, "ps-5", ch);
            Assert.AreEqual(1, rig.Enter.Duplicates);
            Assert.AreEqual(1, rig.Sessions.Opens);
            Assert.DoesNotThrow(() => rig.Enter.OnLeftWorld(99));
            Assert.DoesNotThrow(() => rig.Enter.OnGatewayEvent(new GatewayEvent { Kind = GatewayEventKind.LeaveWorld, ConnKey = 98 }));
        }

        [Test]
        public void F04_ALeaveAfterAFinishedEnter_ForgetsTheEntry_SoTheNextEnterIsServed_AndAnInWorldDuplicateStaysIgnored()
        {
            var rig = new FlowRig(manualSessions: false, manualSpawn: false);
            string ch = NewId();
            rig.Enter.OnEnterWorld(5, "ps-5", ch);
            Assert.AreEqual(1, rig.Gateway.Reports.Count(r => r.Ok));
            rig.Enter.OnEnterWorld(5, "ps-5", ch);               // a replayed EnterWorld while in the world: never evicts the legitimate player
            Assert.AreEqual(1, rig.Sessions.Opens);
            rig.Enter.OnLeftWorld(5);
            rig.Enter.OnEnterWorld(5, "ps-5", ch);
            Assert.AreEqual(2, rig.Sessions.Opens);
        }

        [Test]
        public void F04_ARefusedEnter_LeavesNoEntry_TheClientMayTryAgainOnTheSameConnection()
        {
            var rig = new FlowRig(manualSessions: false, manualSpawn: false);
            rig.Host.AcceptReason = LinkEnterReason.Maintenance;
            rig.Enter.OnEnterWorld(5, "ps-5", NewId());
            Assert.AreEqual(1, rig.Gateway.Reports.Count(r => !r.Ok));
            Assert.AreEqual(0, rig.Enter.Count);
            rig.Host.AcceptReason = LinkEnterReason.Ok;
            rig.Enter.OnEnterWorld(5, "ps-5", NewId());
            Assert.AreEqual(1, rig.Gateway.Reports.Count(r => r.Ok), "the second attempt was served");
        }

        [Test]
        public void F05_Enter_AConnectionThatVanishesBeforeTheOpenAnswers_ReleasesWhenTheOpenCompletes()
        {
            var rig = new FlowRig();
            rig.Enter.OnEnterWorld(5, "ps-5", NewId());
            rig.Enter.OnConnectionGone(5);
            rig.OpenAll();
            Assert.AreEqual(0, rig.Host.Spawns.Count);
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
        }

        [Test]
        public void F05_Enter_ASpawnThatNeverAnswers_IsGivenUpAtTheDeadline_TheClientIsTold_AndALateSpawnIsRemoved()
        {
            var rig = new FlowRig(spawnTimeoutMs: 5_000);
            rig.Enter.OnEnterWorld(5, "ps-5", NewId());
            rig.OpenAll();
            rig.Clock.Advance(4_999);
            rig.Enter.Tick();
            Assert.AreEqual(0, rig.Gateway.Reports.Count);
            rig.Clock.Advance(1);
            rig.Enter.Tick();
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            Assert.AreEqual((5L, false, EnterTexts.CouldNotLoad), rig.Gateway.Reports.Single());
            rig.Enter.Tick();
            Assert.AreEqual(1, rig.Gateway.Reports.Count, "told once");
            rig.Host.Spawns[0].Sink.Spawned(5);
            Assert.AreEqual("Kicked", rig.Host.Despawns.Single(), "a player that appears after the give-up is removed");
            Assert.AreEqual(1, rig.Sessions.Count("close:null"), "the session was released once");
            Assert.AreEqual(1, rig.Gateway.Reports.Count, "and nothing more is reported");
        }

        [Test]
        public void F05_TheSpawnDeadline_NeedsAClock_AndDoesNothingWithoutOne()
        {
            var trace = new List<string>();
            var sessions = new FakeSessions(trace) { Manual = false };
            var host = new FakeHost(trace) { ManualSpawn = true };
            var flow = new EnterFlow(sessions, host, new FakeGateway(trace));
            flow.OnEnterWorld(5, "ps-5", NewId());
            Assert.DoesNotThrow(() => flow.Tick());
            Assert.AreEqual(0, sessions.Count("close:null"));
        }

        [Test]
        public void F05_Redeem_ASpawnThatNeverAnswers_IsGivenUp_AndTheSessionReleased_AfterTheDeadline()
        {
            var rig = new FlowRig(spawnTimeoutMs: 5_000);
            rig.Host.Connected.Add(7);
            rig.Redeem.OnRedeemed(FlowRig.Arrival(7));
            rig.OpenAll();
            rig.Clock.Advance(5_000);
            rig.Redeem.Tick();
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            Assert.AreEqual(1, rig.Gateway.Reports.Count(r => !r.Ok));
            rig.Host.Spawns[0].Sink.Spawned(7);
            Assert.AreEqual("Kicked", rig.Host.Despawns.Single());
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
        }

        [Test]
        public void F05_Redeem_AFailedSpawn_AfterTheTimeout_ChangesNothing()
        {
            var rig = new FlowRig(spawnTimeoutMs: 5_000);
            rig.Host.Connected.Add(7);
            rig.Redeem.OnRedeemed(FlowRig.Arrival(7));
            rig.OpenAll();
            rig.Clock.Advance(5_000);
            rig.Redeem.Tick();
            rig.Host.Spawns[0].Sink.Failed(7, "late");
            Assert.AreEqual(1, rig.Gateway.Reports.Count);
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
        }

        [Test]
        public void F06_Redeem_TheSameTicket_OnAnotherConnection_IsADuplicate_AlsoAfterTheFirstFinished()
        {
            var rig = new FlowRig(manualSessions: false, manualSpawn: false);
            rig.Host.Connected.Add(9);
            rig.Host.Connected.Add(10);
            string tid = NewId();
            rig.Redeem.OnRedeemed(FlowRig.Arrival(9, tid));
            rig.Redeem.OnRedeemed(FlowRig.Arrival(10, tid));
            Assert.AreEqual(1, rig.Sessions.Accepts);
            Assert.AreEqual(1, rig.Redeem.Duplicates);
        }

        [Test]
        public void F06_Redeem_TheSameCharacter_WhileAnotherFlowForItRuns_IsADuplicate_ButNotAfterItFinished()
        {
            var rig = new FlowRig(manualSessions: true, manualSpawn: false);
            rig.Host.Connected.Add(9);
            rig.Host.Connected.Add(10);
            string ch = NewId();
            rig.Redeem.OnRedeemed(FlowRig.Arrival(9, characterId: ch));
            rig.Redeem.OnRedeemed(FlowRig.Arrival(10, characterId: ch));           // another ticket for one character while the first accept is out
            Assert.AreEqual(1, rig.Sessions.Accepts);
            Assert.AreEqual(1, rig.Redeem.Duplicates);
            rig.OpenAll();                                                          // the first finishes (an in-world player)
            Assert.AreEqual(1, rig.Gateway.Reports.Count(r => r.Ok));
            rig.Redeem.OnRedeemed(FlowRig.Arrival(10, characterId: ch));            // a fresh ticket of the same character: the session layer decides (Held), not this flow
            Assert.AreEqual(2, rig.Sessions.Accepts);
        }

        [Test]
        public void F06_Redeem_IsConnectedThrowing_IsARefusal_NotAnException_AndLeavesNoEntry()
        {
            var rig = new FlowRig(manualSessions: false, manualSpawn: false);
            rig.Redeem.OnRedeemed(FlowRig.Arrival(9));      // 9 is not connected
            Assert.AreEqual(0, rig.Sessions.Accepts);
            Assert.AreEqual(0, rig.Redeem.Count);
            Assert.AreEqual(1, rig.Gateway.Reports.Count(r => !r.Ok));
            var host = new ThrowingHost(rig.Trace);
            var flow = new RedeemFlow(rig.Sessions, host, rig.Gateway, null);
            Assert.DoesNotThrow(() => flow.OnRedeemed(FlowRig.Arrival(9)));
            Assert.AreEqual(0, flow.Count);
        }

        private sealed class ThrowingHost : IClusterHost
        {
            private readonly FakeHost inner;
            public ThrowingHost(List<string> trace) { inner = new FakeHost(trace); }
            public NodeRole Role => inner.Role;
            public int PlayerCount => 0;
            public int MaxPlayers => 10;
            public bool AcceptsNewPlayers(out LinkEnterReason reason) => inner.AcceptsNewPlayers(out reason);
            public bool CanBeginTravel(out string why) => inner.CanBeginTravel(out why);
            public bool IsConnected(long connKey) => throw new InvalidOperationException("boom");
            public void KickConnection(long connKey, string reason) { }
            public bool EvictStaleHolder(string characterId) => false;
            public void SpawnPlayer(SpawnRequest request, ISpawnSink sink) { }
            public void CancelInteractions(string characterId) { }
            public void MakeInert(string characterId) { }
            public void ResumeFromInert(string characterId) { }
            public bool TryCaptureFinalState(string characterId, string hintText, out IDictionary<string, string> sections) { sections = null; return false; }
            public void Despawn(string characterId, DespawnReason reason) { }
            public void Tell(string characterId, string text) { }
        }

        [Test]
        public void F07_Enter_InFlightEnters_CountTowardsCapacity_AndTheOthersAreToldFull()
        {
            var rig = new FlowRig(manualSessions: true, manualSpawn: true);
            rig.Host.Max = 2;
            for (int i = 0; i < 6; i++)
                rig.Enter.OnEnterWorld(100 + i, "ps-" + i, NewId());
            Assert.AreEqual(2, rig.Sessions.Opens, "only two opens were started");
            Assert.AreEqual(4, rig.Gateway.Reports.Count(r => !r.Ok && r.Text == EnterTexts.Full));
        }

        [Test]
        public void F07_Enter_ACapacityRefusal_FreesTheSlot_ForTheNextEnter_AndAFinishedEnterIsCountedByTheHostNotTwice()
        {
            var rig = new FlowRig(manualSessions: true, manualSpawn: true);
            rig.Host.Max = 1;
            rig.Enter.OnEnterWorld(1, "ps-1", NewId());
            rig.Enter.OnEnterWorld(2, "ps-2", NewId());                       // full: one in flight
            Assert.AreEqual(1, rig.Gateway.Reports.Count(r => r.Text == EnterTexts.Full));
            rig.Enter.OnConnectionGone(1);                                    // the first client leaves
            rig.Enter.OnEnterWorld(3, "ps-3", NewId());
            Assert.AreEqual(2, rig.Sessions.Opens, "the slot of a vanished enter is free again");
        }

        // ================================================================== F13: option parsing
        private static readonly Func<string, string> NoEnv = _ => "";

        [Test]
        public void F13_NodeCredentials_AValidPathWithBlanks_IsTrimmedAndKept_WithoutAProblem()
        {
            ClusterLaunchOptions o = ClusterLaunchOptions.Parse(new[] { "-role", "city", "-nodecred", "  /etc/node.cred\t" }, NoEnv);
            Assert.AreEqual("/etc/node.cred", o.NodeCredPath);
            CollectionAssert.IsEmpty(o.ParseProblems);
        }

        [Test]
        public void F13_NodeCredEnv_NamesAreRestricted_InTheArgumentAndInTheEnvironment()
        {
            Assert.AreEqual("MY_CRED_1", ClusterLaunchOptions.Parse(new[] { "-role", "city", "-nodecredenv", "MY_CRED_1" }, NoEnv).NodeCredEnv);
            foreach (string bad in new[] { "a:b", "a b", "a=b", "a/b", "smnode1:x:y", new string('A', 129), "caf" + char.ConvertFromUtf32(0xE9) })
            {
                ClusterLaunchOptions o = ClusterLaunchOptions.Parse(new[] { "-role", "city", "-nodecredenv", bad }, NoEnv);
                Assert.IsNotEmpty(o.ParseProblems, bad);
                Assert.AreEqual(ClusterLaunchOptions.DefaultCredentialsEnvironmentName, o.NodeCredEnv, "the bad name is not kept");
                foreach (string p in o.ParseProblems.Concat(o.Validate()))
                    StringAssert.DoesNotContain(bad, p, "a problem never echoes the value");
                ClusterLaunchOptions e = ClusterLaunchOptions.Parse(new[] { "-role", "city" }, n => n == "SM_NODE_CRED_ENV" ? bad : "");
                Assert.IsNotEmpty(e.ParseProblems, "environment: " + bad);
            }
            Assert.AreEqual("FROM_ENV", ClusterLaunchOptions.Parse(new[] { "-role", "city" }, n => n == "SM_NODE_CRED_ENV" ? "FROM_ENV" : "").NodeCredEnv);
        }

        [Test]
        public void F13_Role_EmptyOrBlank_IsAProblem_InEveryForm()
        {
            foreach (string[] args in new[] { new[] { "-role=" }, new[] { "-role", "" }, new[] { "-role=   " }, new[] { "--role=" } })
            {
                ClusterLaunchOptions o = ClusterLaunchOptions.Parse(args, NoEnv);
                Assert.IsNotEmpty(o.Validate(), string.Join(" ", args));
            }
            Assert.IsEmpty(ClusterLaunchOptions.Parse(new[] { "-role", "single" }, NoEnv).Validate());
            Assert.AreEqual(NodeRole.City, ClusterLaunchOptions.Parse(new[] { "-role", " City " }, NoEnv).Role);
        }

        // ================================================================== F14 / F15 / F16 / F11 / F12 / F17
        private static DictionaryRunPresetCatalog Catalog() => new DictionaryRunPresetCatalog().Add(new RunPreset { Key = "easy", ProfileName = "P", MaxPlayers = 4, Size = 1, FloorCount = 1, Depth = 0, Difficulty = 1f });

        [Test]
        public void F14_PrepareClosesExpiredRuns_OnlyWhenItWouldRefuse_AndTheNextSweepStillReportsThem()
        {
            long now = 1_000;
            var book = new RunBook(2, () => now, Catalog());
            Assert.IsTrue(book.Prepare(new RunSpec("run:a", "easy", new[] { "psA" }, 4, 1_000)).Ok);
            Assert.IsTrue(book.Prepare(new RunSpec("run:b", "easy", new[] { "psB" }, 4, 60_000)).Ok);
            now += 5_000;
            Assert.IsTrue(book.Prepare(new RunSpec("run:c", "easy", new[] { "psC" }, 4, 60_000)).Ok, "the expired run:a made room");
            var closed = new List<string>();
            Assert.AreEqual(1, book.Sweep(closed));
            CollectionAssert.AreEqual(new[] { "run:a" }, closed, "the host still learns that run:a ended");
            Assert.AreEqual(0, book.Sweep(closed), "reported once");
            Assert.IsFalse(book.Has("run:a"));
            Assert.IsTrue(book.Prepare(new RunSpec("run:a", "easy", new[] { "psA" }, 4, 1_000)).Refusal == RunPrepareRefusal.Closed, "a closed id is never reused");
        }

        [Test]
        public void F14_PrepareStillRefusesForCapacity_WhenNothingExpired()
        {
            long now = 1_000;
            var book = new RunBook(1, () => now, Catalog());
            Assert.IsTrue(book.Prepare(new RunSpec("run:a", "easy", new[] { "psA" }, 4, 60_000)).Ok);
            RunPrepare p = book.Prepare(new RunSpec("run:b", "easy", new[] { "psB" }, 4, 60_000));
            Assert.AreEqual(RunPrepareRefusal.NoCapacity, p.Refusal);
        }

        [Test]
        public void F14_AnOpenedRun_IsNeverClosedByPrepare_EvenPastItsExpiry()
        {
            long now = 1_000;
            var book = new RunBook(1, () => now, Catalog());
            Assert.IsTrue(book.Prepare(new RunSpec("run:a", "easy", new[] { "psA" }, 4, 1_000)).Ok);
            Assert.IsTrue(book.Admit("run:a", "psA", out _));
            now += 60_000;
            Assert.AreEqual(RunPrepareRefusal.NoCapacity, book.Prepare(new RunSpec("run:b", "easy", new[] { "psB" }, 4, 1_000)).Refusal);
            Assert.IsTrue(book.Has("run:a"));
        }

        [Test]
        public void F14_RunSpec_CopiesTheMembers_AlsoFromTheWire_AndAnArrayTheCallerKeeps()
        {
            var arr = new[] { "psA", "psB" };
            var spec = new RunSpec("run:a", "easy", arr, 4, 1_000);
            arr[0] = "psEvil";
            Assert.AreEqual("psA", spec.Members[0]);
            Assert.AreNotSame(arr, spec.Members);
            Assert.AreEqual(0, new RunSpec("run:a", "easy", null, 4, 1_000).Members.Count);
        }

        [Test]
        public void F15_InertRegistry_ACharacterThatMovesConnection_ReleasesTheOldOne_AndTwoOnOneConnectionAreCounted()
        {
            var r = new InertRegistry();
            Assert.IsTrue(r.Enter("A", 5));
            Assert.IsFalse(r.Enter("A", 6), "already inert");
            Assert.IsFalse(r.IsInertConn(5), "the old connection is free");
            Assert.IsTrue(r.IsInertConn(6));
            Assert.IsTrue(r.Enter("B", 6));
            Assert.IsTrue(r.Exit("A"));
            Assert.IsTrue(r.IsInertConn(6), "B is still inert on it");
            Assert.IsTrue(r.Exit("B"));
            Assert.IsFalse(r.IsInertConn(6));
            Assert.AreEqual(0, r.Count);
            Assert.IsFalse(r.Exit("B"));
            r.Enter("C", 7);
            r.Enter("D", 7);
            r.Clear();
            Assert.IsFalse(r.IsInertConn(7));
            Assert.AreEqual(0, r.Count);
        }

        [Test]
        public void F15_InertRegistry_RandomOperations_MatchAModel()
        {
            var rnd = new Random(15);
            var r = new InertRegistry();
            var model = new Dictionary<string, long>();
            for (int i = 0; i < 20_000; i++)
            {
                string id = "c" + rnd.Next(6);
                long conn = rnd.Next(4);
                switch (rnd.Next(3))
                {
                    case 0:
                        bool wasNew = !model.ContainsKey(id);
                        Assert.AreEqual(wasNew, r.Enter(id, conn), "op " + i);
                        if (wasNew || model[id] != conn)
                            model[id] = conn;
                        break;
                    case 1:
                        Assert.AreEqual(model.Remove(id), r.Exit(id), "op " + i);
                        break;
                    default:
                        Assert.AreEqual(model.ContainsKey(id), r.IsInert(id), "op " + i);
                        break;
                }
                for (long c = 0; c < 4; c++)
                    Assert.AreEqual(model.Values.Contains(c), r.IsInertConn(c), "conn " + c + " op " + i);
                Assert.AreEqual(model.Count, r.Count);
            }
        }

        [Test]
        public void F16_Router_ForEveryRealmWord_DecideLocal_ImpliesIsLocalRealm_ForEveryRole()
        {
            string[] realms = { "city", "world", "dungeon", "dungeon:run:abc", "dungeon:", "", "nowhere", "dungeon:run:" + new string('a', 60) };
            foreach (NodeRole role in new[] { NodeRole.None, NodeRole.City, NodeRole.Dungeon })
            {
                var router = new ClusterRealmRouter(role, id => id == "run:abc");
                foreach (string from in new[] { "city", "world" })
                    foreach (string to in realms)
                    {
                        TravelDecision d = router.Decide(new TravelIntent(from, to));
                        if (d.Kind == TravelKind.Local)
                            Assert.IsTrue(router.IsLocalRealm(to), role + " " + from + " -> " + to + ": Decide says Local, IsLocalRealm says no");
                    }
            }
        }

        [Test]
        public void F11_NodeLifecycle_HasOneTable_ForEveryReason_AndLinkState()
        {
            foreach (ShutdownReason reason in Enum.GetValues(typeof(ShutdownReason)))
                foreach (bool drains in new[] { false, true })
                {
                    ShutdownPlan up = NodeLifecycle.For(reason, linkUp: true, maintenanceDrains: drains);
                    NodeExitTrigger trigger = reason == ShutdownReason.Maintenance && drains ? NodeExitTrigger.DrainRequested : NodeExitPolicy.TriggerFor(reason);
                    NodeExitPlan b = NodeExitPolicy.For(trigger);
                    string ctx = reason + " drains=" + drains;
                    Assert.AreEqual(b.Exit, up.Exit, ctx);
                    Assert.AreEqual(b.StoreAndRelease, up.Store, ctx);
                    Assert.AreEqual(b.KickPlayers, up.Kick, ctx);
                    Assert.AreEqual(b.Watchdog, up.Watchdog, ctx);
                    Assert.AreEqual(b.Watchdog ? b.WatchdogMs : 0, up.WatchdogMs, ctx);
                    Assert.AreEqual(b.Reconnect, up.Reconnect, ctx);
                    if (b.Exit)
                        Assert.AreEqual(b.ExitCode, up.ExitCode, ctx);
                }
            Assert.AreEqual(NodeExitPolicy.DefaultFenceWatchdogMs, NodeLifecycle.WatchdogMs);
            ShutdownPlan down = NodeLifecycle.For(ShutdownReason.Drain, linkUp: false);
            Assert.IsTrue(down.DeferUntilLink);
            Assert.IsFalse(down.Watchdog, "nothing to hang while waiting for the link");
        }

        [Test]
        public void F12_Configure_NeverUnfences_AndAFreshProcessStartsUnfenced()
        {
            try
            {
                ClusterRuntime.ResetForTests();
                Assert.IsFalse(ClusterRuntime.Fenced);
                ClusterRuntime.Configure(ClusterLaunchOptions.Parse(new[] { "-role", "dungeon" }, NoEnv));
                ClusterRuntime.MarkFenced();
                for (int i = 0; i < 3; i++)
                    ClusterRuntime.Configure(ClusterLaunchOptions.Parse(new[] { "-role", i % 2 == 0 ? "city" : "dungeon" }, NoEnv));
                Assert.IsTrue(ClusterRuntime.Fenced);
                Assert.AreEqual(NodeRole.City, ClusterRuntime.Role, "the role still follows the last configuration");
                ClusterRuntime.SetDraining(true);
                ClusterRuntime.Configure(ClusterLaunchOptions.Parse(new[] { "-role", "city" }, NoEnv));
                Assert.IsFalse(ClusterRuntime.Draining, "draining is a reconfigurable latch (unlike a fence)");
            }
            finally
            {
                ClusterRuntime.ResetForTests();
            }
            Assert.IsFalse(ClusterRuntime.Fenced);
        }

        // ---- F17: the client flow's endpoint
        private sealed class ThrowingEndpoint : IClientEndpoint
        {
            public bool ThrowDisconnect, ThrowReset, ThrowConnect;
            /// <summary>The disconnect completes later: its event is raised by the test (the network library's own event, outside OnRedirect).</summary>
            public bool DeferEvent;
            public int DisconnectCalls, ResetCalls, ConnectCalls;
            public void Raise(ClientLinkState s) { State = s; StateChanged?.Invoke(s); }
            public ClientLinkState State { get; set; } = ClientLinkState.Connected;
            public string Host => "city.example.org";
            public int Port => 7770;
            public event Action<ClientLinkState> StateChanged;
            public void Disconnect() { DisconnectCalls++; if (ThrowDisconnect) throw new InvalidOperationException("boom"); if (DeferEvent) return; State = ClientLinkState.Disconnected; StateChanged?.Invoke(State); }
            public void ResetWorld() { ResetCalls++; if (ThrowReset) throw new InvalidOperationException("boom"); }
            public void Connect(string host, int port) { ConnectCalls++; if (ThrowConnect) throw new InvalidOperationException("boom"); }
        }

        private sealed class RecordingUi : IClientTravelUi
        {
            public readonly List<string> Failures = new List<string>();
            public readonly List<Action> Returns = new List<Action>();
            public void Show(string text, TravelStage stage) { }
            public void Hide() { }
            public void ShowFailure(string reason, Action returnToOrigin) { Failures.Add(reason); Returns.Add(returnToOrigin); }
        }

        private static RedirectMessage Msg()
        {
            var m = new RedirectMessage { Host = "dungeon.example.org", Port = 7771, TransferId = NewId(), Message = "" };
            for (int i = 0; i < m.Secret.Length; i++)
                m.Secret[i] = 0xA5;
            return m;
        }

        [Test]
        public void F17_AnEndpointThatThrows_FailsTheFlowAtOnce_ZeroesTheSecret_AndNeverEscapes_InEachCall()
        {
            foreach (string which in new[] { "disconnect", "reset", "connect" })
            {
                var ep = new ThrowingEndpoint { ThrowDisconnect = which == "disconnect", ThrowReset = which == "reset", ThrowConnect = which == "connect" };
                var ui = new RecordingUi();
                var logs = new List<string>();
                var flow = new ClientRedirectFlow(ep, ui, () => 1_000) { Log = logs.Add };
                Assert.DoesNotThrow(() => flow.OnRedirect(Msg(), true), which);
                Assert.IsTrue(flow.IsFailed, which);
                Assert.IsFalse(flow.HasSecret, which + ": the secret is zeroed");
                Assert.AreEqual(1, ui.Failures.Count, which);
                foreach (string line in ui.Failures.Concat(logs).Append(flow.ToString()).Append(flow.FailureReason))
                    StringAssert.DoesNotContain("a5a5", line.ToLowerInvariant().Replace(" ", ""), which);
                // the way back still works when the endpoint recovers
                ep.ThrowDisconnect = ep.ThrowReset = ep.ThrowConnect = false;
                Assert.DoesNotThrow(() => ui.Returns[0](), which);
                Assert.IsFalse(flow.IsActive);
            }
        }

        [Test]
        public void F17_AnEndpointThatThrows_InTheLaterStateEvent_DoesNotEscapeIntoTheNetworkLibrary()
        {
            foreach (string which in new[] { "reset", "connect" })
            {
                var ep = new ThrowingEndpoint { DeferEvent = true, ThrowReset = which == "reset", ThrowConnect = which == "connect" };
                var ui = new RecordingUi();
                var flow = new ClientRedirectFlow(ep, ui, () => 1_000);
                Assert.IsTrue(flow.OnRedirect(Msg(), true));
                Assert.IsTrue(flow.IsActive, "waiting for the disconnect event");
                Assert.DoesNotThrow(() => ep.Raise(ClientLinkState.Disconnected), which + ": the exception must not reach the library that raised the event");
                Assert.IsTrue(flow.IsFailed, which);
                Assert.IsFalse(flow.HasSecret, which);
                Assert.AreEqual(1, ui.Failures.Count, which);
            }
        }

        [Test]
        public void F17_TheWayBack_WhenTheEndpointStillThrows_DoesNotEscape()
        {
            var ep = new ThrowingEndpoint { ThrowDisconnect = true };
            var ui = new RecordingUi();
            var flow = new ClientRedirectFlow(ep, ui, () => 1_000);
            flow.OnRedirect(Msg(), true);
            Assert.DoesNotThrow(() => ui.Returns[0]());
        }

        [Test]
        public void F17_FromTiming_TakesAPolicy_SoTheFlowsOwnCheckIsOn()
        {
            var policy = new RedirectPolicy { AllowedHosts = { "dungeon.example.org" } };
            ClientRedirectOptions o = ClientRedirectOptions.FromTiming(new ClusterTiming(), policy);
            Assert.AreSame(policy, o.Policy);
            Assert.IsNull(ClientRedirectOptions.FromTiming(new ClusterTiming()).Policy);
            var ep = new ThrowingEndpoint();
            var ui = new RecordingUi();
            var flow = new ClientRedirectFlow(ep, ui, () => 1_000, o);
            var evil = Msg();
            evil.Host = "evil.example.com";
            flow.OnRedirect(evil, true);
            Assert.IsTrue(flow.IsFailed);
            Assert.AreEqual(0, ep.ConnectCalls);
        }

        // ================================================================== F10
        [Test]
        public void F10_EveryTextTheGlueChooses_MapsToAReason_ThatIsNotTheGenericFailure_ExceptTheOnesThatAre()
        {
            Assert.AreEqual(LinkEnterReason.WorldFull, EnterTexts.ReasonFor(EnterTexts.Full));
            Assert.AreEqual(LinkEnterReason.CharacterUnavailable, EnterTexts.ReasonFor(EnterTexts.Held));
            Assert.AreEqual(LinkEnterReason.CharacterUnavailable, EnterTexts.ReasonFor(EnterTexts.Moving));
            Assert.AreEqual(LinkEnterReason.CharacterUnavailable, EnterTexts.ReasonFor(EnterTexts.Banned));
            Assert.AreEqual(LinkEnterReason.Failed, EnterTexts.ReasonFor(EnterTexts.NotNow));
            Assert.AreEqual(LinkEnterReason.Failed, EnterTexts.ReasonFor("anything else"));
        }

        // ================================================================== a seeded explorer with the REAL SessionManager and the characterId overload
        private sealed class Model
        {
            public readonly int Seed;
            public readonly Random Rnd;
            public readonly GlueRig Rig = new GlueRig(10);
            public RedirectSaga Saga;
            public LiveCharacter Source, DestSession;
            public bool Departed, DestAccepted, TicketDead;
            public readonly List<(string Tid, TransferResolution Kind)> HubQ = new List<(string, TransferResolution)>();
            public readonly List<string> Trace = new List<string>();
            public readonly Dictionary<string, string> Violations = new Dictionary<string, string>();
            public int Finished;
            private const long Conn = 5;

            public Model(int seed)
            {
                Seed = seed;
                Rnd = new Random(seed);
            }

            private string Id => Rig.Char.Id;

            private void Violate(string kind, string detail)
            {
                if (!Violations.ContainsKey(kind))
                    Violations[kind] = detail + " | seed " + Seed + " | " + string.Join(" > ", Trace);
            }

            public void Setup()
            {
                Rig.S.Async = Rnd.Next(2) == 0;
                Rig.S.DelayAnswers = Rig.S.Async && Rnd.Next(2) == 0;
                Source = Rig.OpenOnSource(Conn, 10);
                VFault[] faults = { VFault.ThrowKnown, VFault.ThrowUnknownAfter, VFault.ThrowUnknownBefore };
                if (Rnd.Next(2) == 0)
                    Rig.SrcDb.Script("BeginTransfer", faults[Rnd.Next(3)]);
                if (Rnd.Next(4) == 0)
                    Rig.SrcDb.Script("AbortTransfer", faults[Rnd.Next(3)]);
                if (Rnd.Next(5) == 0)
                    Rig.SrcDb.Script("GetCharacter", faults[Rnd.Next(3)]);
                Saga = Rig.NewSaga();
                Saga.Finished += x => Finished++;
                Saga.Begin(Source, Conn, GlueRig.ToDungeon(), out _);
            }

            private bool Present => Rig.Host.Players.ContainsKey(Id) && Rig.Host.Connected.Contains(Conn);

            private bool DestHolds()
            {
                CharacterRecord r = Rig.Row();
                return r != null && r.Lease != null && r.Lease.Host != null && r.Lease.Host.ServerId == "dungeon-1";
            }

            private void Deliver(string tid, TransferResolution kind, int mode)
            {
                // the hub's message names the character; noise: the same transfer id for ANOTHER character, and a stray id for ours
                string who = Rnd.Next(5) == 0 ? NewId() : Id;
                void ToManager() => Rig.S.ManagerResolved(tid, kind);
                void ToSaga() => Saga.OnTransferResolved(who, tid, kind);
                switch (mode)
                {
                    case 0: ToManager(); ToSaga(); break;
                    case 1: ToSaga(); ToManager(); break;
                    case 2: ToSaga(); break;
                    default: ToManager(); break;
                }
            }

            public void Step()
            {
                string ev;
                switch (Rnd.Next(14))
                {
                    case 0:
                    case 1:
                    case 2:
                    {
                        long[] dts = { 100, 1_000, 5_000, 20_000, 60_000 };
                        long dt = dts[Rnd.Next(dts.Length)];
                        Rig.Clock.Advance(dt);
                        if (Rnd.Next(2) == 0) { Rig.Src.Pump(); Rig.Dst.Pump(); Saga.Tick(); } else { Saga.Tick(); Rig.Src.Pump(); Rig.Dst.Pump(); }
                        ev = "tick+" + dt;
                        break;
                    }
                    case 3:
                    case 4:
                    case 5:
                        ev = Rig.S.RunOne() ? "run" : Rig.S.DeliverOneAnswer() ? "answer" : "run(none)";
                        break;
                    case 6:
                        if (!Departed)
                        {
                            Departed = true;
                            Rig.Host.Connected.Remove(Conn);
                            Saga.OnClientGone();
                            IDictionary<string, string> fin = null;
                            if (!Saga.CaptureForbidden && Rig.Host.Players.TryGetValue(Id, out VPlayer p) && !p.Dead)
                                fin = new Dictionary<string, string> { { "inv", p.Live.ToString(CultureInfo.InvariantCulture) } };
                            Rig.S.Close(Source, fin, null);
                            Rig.Host.Players.Remove(Id);
                            Rig.Host.Inert.Remove(Id);
                        }
                        ev = "gone";
                        break;
                    case 7:
                    {
                        CharacterRecord row = Rig.Row();
                        if (row != null && row.Transfer != null && row.Lease != null && row.Lease.State == LeaseState.InTransit && !TicketDead && !DestAccepted)
                        {
                            OpenResult r = Rig.Dst.Accept(Rig.Account.Id, Rig.Char.Id, row.Transfer.Id, row.Transfer.ToRealm);
                            if (r.IsOk)
                            {
                                DestAccepted = true;
                                DestSession = r.Session;
                                HubQ.Add((row.Transfer.Id, TransferResolution.Accepted));
                            }
                            ev = "dest-accept:" + r.Status;
                        }
                        else
                            ev = "dest-accept(none)";
                        break;
                    }
                    case 8:
                    {
                        CharacterRecord row = Rig.Row();
                        if (row != null && row.Transfer != null && !DestAccepted && (Rig.Clock.NowMs >= row.Transfer.ExpiresMs || Rnd.Next(4) == 0))
                        {
                            TicketDead = true;
                            HubQ.Add((row.Transfer.Id, Rig.Clock.NowMs >= row.Transfer.ExpiresMs ? TransferResolution.Expired : TransferResolution.Aborted));
                            ev = "hub-resolution-queued";
                        }
                        else
                            ev = "hub(none)";
                        break;
                    }
                    case 9:
                    case 10:
                        if (HubQ.Count > 0)
                        {
                            int i = Rnd.Next(HubQ.Count);
                            var m = HubQ[i];
                            if (Rnd.Next(4) != 0)
                                HubQ.RemoveAt(i);
                            int mode = Rnd.Next(4);
                            Deliver(m.Tid, m.Kind, mode);
                            ev = "deliver:" + m.Kind + ":mode" + mode;
                        }
                        else
                            ev = "deliver(none)";
                        break;
                    case 11:
                        if (Rnd.Next(3) == 0)
                        {
                            HubQ.Clear();
                            ev = "hub-restart";
                        }
                        else
                        {
                            Deliver(NewId(), (TransferResolution)Rnd.Next(3), Rnd.Next(3));
                            ev = "bogus";
                        }
                        break;
                    case 12:
                        if (Rig.Host.Players.TryGetValue(Id, out VPlayer pl))
                        {
                            if (Rnd.Next(4) == 0) pl.Dead = true;
                            else if (Present && !Rig.Host.Inert.Contains(Id)) { pl.Acts++; pl.Live--; }
                        }
                        ev = "act";
                        break;
                    default:
                        if (DestAccepted && DestSession != null && DestSession.State == SessionState.Active && Rnd.Next(2) == 0)
                        {
                            Rig.Dst.Close(DestSession, null);
                            ev = "dest-logout";
                        }
                        else
                        {
                            Saga.OnClientGone();
                            ev = "gone-again";
                        }
                        break;
                }
                Trace.Add(ev);
                Check(ev);
            }

            private void Check(string after)
            {
                bool inTransit = Rig.DbInTransit();
                bool destHolds = DestHolds();
                if (Present && !Rig.Host.Inert.Contains(Id) && (inTransit || destHolds || Saga.State == SagaState.Committing))
                    Violate("PlayerCanActDuringHandOff", "after " + after);
                if ((Saga.State == SagaState.Aborted || Saga.State == SagaState.Expired) && (inTransit || destHolds))
                    Violate("ResumedButHandedOff", "after " + after + " (" + Saga.State + ")");
                if (Saga.State == SagaState.Accepted && Rig.Row()?.Lease?.Host?.ServerId == "city-1" && Rig.Row().Lease.State == LeaseState.Active)
                    Violate("AcceptedButSourceHolds", "after " + after);
                if (Rig.Host.CapturesAfterBegin > 0)
                    Violate("CaptureAfterBegin", "after " + after);
            }

            public void Quiesce()
            {
                Rig.SrcDb.Heal();
                Rig.DstDb.Heal();
                foreach (var m in HubQ.ToArray())
                    Deliver(m.Tid, m.Kind, Rnd.Next(4));
                HubQ.Clear();
                for (int round = 0; round < 700; round++)
                {
                    Rig.S.RunAll();
                    Rig.Clock.Advance(1_000);
                    Saga.Tick();
                    Rig.Src.Pump();
                    Rig.Dst.Pump();
                    Rig.S.RunAll();
                    if (round > 40 && Saga.IsTerminal && Rig.S.Fifo.Count == 0 && Rig.S.Answers.Count == 0)
                        break;
                }
                Rig.S.RunAll();
                Check("quiescence");
                if (!Saga.IsTerminal)
                    Violate("StuckSaga", Saga.State.ToString());
                else if (Finished != 1)
                    Violate("FinishedNotOnce", Finished.ToString(CultureInfo.InvariantCulture));
                CharacterRecord row = Rig.Row();
                LiveCharacter held = Rig.Src.Find(Id);
                if (row != null && row.Lease != null)
                {
                    if (row.Lease.State == LeaseState.InTransit && !DestHolds())
                        Violate("StuckInTransit", "source session: " + (held == null ? "none" : held.State.ToString()));
                }
                if (held != null && (DestHolds() || DestAccepted) && held.State != SessionState.Lost && held.State != SessionState.Closed)
                    Violate("SourceSessionSurvivesTheDestination", held.State.ToString());
            }
        }

        [Test]
        public void Explorer_RealSessionManager_WithTheCharacterOverload_AndForeignWords_NoViolation()
        {
            string e = Environment.GetEnvironmentVariable("SM_FIX_SEEDS");
            int seeds = int.TryParse(e, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0 ? n : 1500;
            var summary = new Dictionary<string, (int Count, string Detail)>();
            for (int seed = 1; seed <= seeds; seed++)
            {
                var m = new Model(seed * 104729);
                try
                {
                    m.Setup();
                    int steps = 15 + m.Rnd.Next(30);
                    for (int i = 0; i < steps; i++)
                        m.Step();
                    m.Quiesce();
                }
                catch (Exception ex)
                {
                    m.Violations["Threw:" + ex.GetType().Name] = ex.Message + " | seed " + m.Seed + " | " + string.Join(" > ", m.Trace) + " " + ex.StackTrace;
                }
                finally
                {
                    m.Rig.Dispose();
                }
                foreach (KeyValuePair<string, string> v in m.Violations)
                {
                    summary.TryGetValue(v.Key, out var cur);
                    summary[v.Key] = cur.Count == 0 ? (1, v.Value) : (cur.Count + 1, cur.Detail);
                }
            }
            Assert.IsEmpty(summary, string.Join("\n", summary.Select(kv => kv.Key + " x" + kv.Value.Count + ": " + kv.Value.Detail)));
        }
    }
}
#endif
