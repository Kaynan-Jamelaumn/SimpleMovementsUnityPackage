#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The redirect saga as the SOURCE node sees it (DESIGN2 3.4): a client that leaves the source to redeem its ticket must not abort the hand-off; the hub resolves it; the source gives up alone only at
    /// ticket expiry plus grace. Experiment E1 is the first test.
    /// </summary>
    public class SessionRedirectTests
    {
        private SessionRig rig;
        private SpyDatabase spy;
        private SessionManager x;      // the source ("city-1")
        private SessionManager y;      // the destination ("dungeon-1")
        private CharacterRecord ch;

        [SetUp]
        public void SetUp()
        {
            rig = new SessionRig();
            spy = new SpyDatabase(rig.Inner);
            x = new SessionManager(spy, "city-1", rig.Clock, rig.Options);
            y = new SessionManager(rig.Inner, "dungeon-1", rig.Clock, rig.Options);
            ch = rig.NewChar("Hero");
        }

        [TearDown]
        public void TearDown() => rig.Dispose();

        private LiveCharacter OpenOnSource() => x.Open(rig.Account.Id, ch.Id, RealmIds.City).Session;

        // ---------------------------------------------------------------- E1 and what it implies
        [Test]
        public void TheClientLeavingTheSource_ParksTheSession_AndTheDestinationStillAccepts()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            Assert.IsTrue(begin.IsOk, begin.Message);
            int aborts = spy.Count("AbortTransfer"), releases = spy.Count("Release"), saves = spy.Count("Save");
            SaveOutcome closed = x.Close(s, SessionRig.Inv(1));   // the disconnect that IS the redirect (and a capture that must be ignored)
            Assert.IsTrue(closed.IsOk, closed.Message);
            Assert.AreEqual(SessionState.Parked, s.State);
            Assert.AreEqual(aborts, spy.Count("AbortTransfer"), "no abort");
            Assert.AreEqual(releases, spy.Count("Release"), "no release");
            Assert.AreEqual(saves, spy.Count("Save"), "and no write of any kind");
            CharacterRecord row = rig.Inner.GetCharacter(ch.Id);
            Assert.AreEqual(LeaseState.InTransit, row.Lease.State);
            Assert.IsNotNull(row.Transfer);
            Assert.AreEqual(9, rig.Stored(ch), "the final state is the one the hand-off stored, never a fresh capture");

            OpenResult accepted = y.Accept(rig.Account.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7"));
            Assert.AreEqual(DbStatus.Ok, accepted.Status, "the ticket survived the client's disconnect: " + accepted.Message);
            Assert.AreEqual("9", accepted.Record.Section("inv"));
            TransferResolveResult r = x.TransferResolved(begin.Ticket.TransferId, TransferResolution.Accepted);
            Assert.IsTrue(r.IsOk);
            Assert.AreEqual(SessionState.Closed, s.State);
            Assert.IsNull(x.Find(ch.Id));
            Assert.AreEqual(aborts, spy.Count("AbortTransfer"), "the source never touched the database after the begin");
            Assert.AreEqual(releases, spy.Count("Release"));
            Assert.AreEqual(1, x.Stats.Parked);
            Assert.AreEqual(1, x.Stats.Detached);
        }

        private static bool ScenarioSurvivesTheClientLeaving(SessionMutations mutations, out string why)
        {
            using (var rig = new SessionRig())
            {
                var x = new SessionManager(rig.Inner, "city-1", rig.Clock, rig.Options) { Mutations = mutations };
                var y = new SessionManager(rig.Inner, "dungeon-1", rig.Clock, rig.Options);
                CharacterRecord c = rig.NewChar("Hero");
                LiveCharacter s = x.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
                x.Close(s, SessionRig.Inv(9));
                OpenResult accepted = y.Accept(rig.Account.Id, c.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7"));
                why = accepted.Status + " " + accepted.Message;
                return accepted.IsOk;
            }
        }

        [Test]
        public void Mutant_CloseAbortsAParkedRedirect_IsCaught()
        {
            Assert.IsTrue(ScenarioSurvivesTheClientLeaving(SessionMutations.None, out string whyReal), "the real code: " + whyReal);
            Assert.IsFalse(ScenarioSurvivesTheClientLeaving(SessionMutations.CloseAbortsParkedRedirect, out string whyMutant),
                "with Close() aborting the redirect (the Stage 1 defect) the destination's accept fails, which is what the test above (and E1) detect: " + whyMutant);
        }

        [Test]
        public void ADisconnectInTheMiddleOfAnInProcessHandOff_StillTakesTheCharacterBack()
        {
            LiveCharacter s = OpenOnSource();
            Assert.IsTrue(x.BeginTransfer(s, RealmIds.World, SessionRig.Inv(9)).IsOk);
            SaveOutcome r = x.Close(s, SessionRig.Inv(7));
            Assert.IsTrue(r.IsOk, r.Message);
            Assert.AreEqual(7, rig.Stored(ch), "Stage 1: the player stayed, so the logout stores the realm's final state");
            Assert.IsNull(rig.Inner.GetCharacter(ch.Id).Lease);
            // a "destination" that is this very server is in-process too
            LiveCharacter again = OpenOnSource();
            Assert.IsTrue(x.BeginTransfer(again, RealmIds.World, SessionRig.Inv(6), "city-1").IsOk);
            Assert.IsTrue(x.Close(again, SessionRig.Inv(5)).IsOk);
            Assert.AreEqual(5, rig.Stored(ch));
        }

        [Test]
        public void ClosingTwice_IsHarmless()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            Assert.IsTrue(x.Close(s, null).IsOk);
            Assert.IsTrue(x.Close(s, SessionRig.Inv(3)).IsOk);
            Assert.AreEqual(SessionState.Parked, s.State);
            Assert.AreEqual(1, x.Stats.Parked);
            Assert.IsTrue(y.Accept(rig.Account.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7")).IsOk);
        }

        // ---------------------------------------------------------------- inert while parked
        [Test]
        public void AParkedSession_CannotBeSavedTradedOrHandedOffAgain()
        {
            LiveCharacter s = OpenOnSource();
            x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            x.Close(s, null);
            Assert.AreEqual(DbStatus.Frozen, x.Save(s, SessionRig.Inv(1)).Status);
            Assert.AreEqual(DbStatus.Frozen, x.BeginTransfer(s, RealmIds.City, SessionRig.Inv(1), "dungeon-2").Status);
            Assert.IsFalse(x.Settle(s, out string reason));
            StringAssert.Contains("transit", reason);
            Assert.IsNotNull(ValueMoveGuard.Check(x, s), "a value move of a parked character is refused");
            Assert.AreEqual(SessionState.Parked, s.State, "none of that changed it");
            Assert.AreEqual(9, rig.Stored(ch));
        }

        [Test]
        public void Pump_NeverRenewsOrRetriesAParkedSession_UntilItsTicketIsOverByTheGrace()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            x.Close(s, null);
            long began = rig.Clock.NowMs;
            long deadline = began + rig.Options.RedirectTtlMs + rig.Options.ParkedGraceMs;
            int renews = spy.Count("RenewLease"), aborts = spy.Count("AbortTransfer"), releases = spy.Count("Release");
            while (rig.Clock.NowMs < deadline - 1)
            {
                rig.Clock.NowMs = Math.Min(deadline - 1, rig.Clock.NowMs + 1_000);
                x.Pump();
            }
            Assert.AreEqual(renews, spy.Count("RenewLease"), "a parked session is never renewed");
            Assert.AreEqual(aborts, spy.Count("AbortTransfer"), "and does not abort one millisecond before ticket expiry + grace");
            Assert.AreEqual(releases, spy.Count("Release"));
            Assert.AreEqual(SessionState.Parked, s.State);
            long remaining = x.TransferStatus(begin.Ticket.TransferId).RemainingMs;
            Assert.AreEqual(1, remaining);
            rig.Clock.Advance(1);
            x.Pump();
            Assert.AreEqual(aborts + 1, spy.Count("AbortTransfer"), "at ticket expiry + grace it takes the character back");
            Assert.AreEqual(releases + 1, spy.Count("Release"), "and releases it, with the state the hand-off stored");
            Assert.AreEqual(SessionState.Closed, s.State);
            Assert.IsNull(rig.Inner.GetCharacter(ch.Id).Lease);
            Assert.AreEqual(9, rig.Stored(ch));
            Assert.IsNull(x.Find(ch.Id));
            Assert.IsFalse(x.TransferStatus(begin.Ticket.TransferId).Known);
        }

        [Test]
        public void Mutant_AParkedSessionThatAbortsEarly_IsCaught()
        {
            x.Mutations = SessionMutations.ParkedAbortsEarly;
            LiveCharacter s = OpenOnSource();
            x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            x.Close(s, null);
            rig.Clock.Advance(1_000);
            x.Pump();
            Assert.AreEqual(1, spy.Count("AbortTransfer"), "the mutant aborts the ticket a second after the begin: exactly what Pump_NeverRenews... asserts against");
        }

        [Test]
        public void TheDeadline_IsNodeMonotonic_NotTheWallClock()
        {
            var wall = new ManualClock();
            var mono = new ManualMonotonicClock();
            var server = new SessionManager(rig.Inner, "city-9", wall, rig.Options, mono);
            LiveCharacter s = server.Open(rig.Account.Id, ch.Id, RealmIds.City).Session;
            server.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            server.Close(s, null);
            wall.Advance(3_600_000);   // an hour on the wall clock
            server.Pump();
            Assert.AreEqual(SessionState.Parked, s.State, "wall time does not expire a parked redirect");
            mono.Advance(rig.Options.RedirectTtlMs + rig.Options.ParkedGraceMs + 1);
            server.Pump();
            Assert.AreEqual(SessionState.Closed, s.State);
        }

        [Test]
        public void AGiveUp_ThatCannotReachTheDatabase_IsRetriedWithBackoff()
        {
            var flaky = new FlakyDatabase(rig.Inner);
            var server = new SessionManager(flaky, "city-9", rig.Clock, rig.Options);
            LiveCharacter s = server.Open(rig.Account.Id, ch.Id, RealmIds.City).Session;
            server.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            server.Close(s, null);
            rig.Clock.Advance(rig.Options.RedirectTtlMs + rig.Options.ParkedGraceMs + 1);
            flaky.Down = true;
            server.Pump();
            Assert.AreEqual(SessionState.Parked, s.State, "the database is down: still parked, nothing lost");
            flaky.Down = false;
            server.Pump();
            Assert.AreEqual(SessionState.Parked, s.State, "backed off");
            rig.Clock.Advance(rig.Options.RetryIntervalMs + 1);
            server.Pump();
            Assert.AreEqual(SessionState.Closed, s.State);
        }

        // ---------------------------------------------------------------- the hub's resolution
        [Test]
        public void Resolved_Aborted_TakesTheCharacterBack_AndReleasesIt()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            x.Close(s, SessionRig.Inv(1));
            var settled = new List<TransferResolution>();
            x.TransferSettled += (ls, o) => settled.Add(o);
            TransferResolveResult r = x.TransferResolved(begin.Ticket.TransferId, TransferResolution.Aborted);
            Assert.IsTrue(r.IsOk, r.Message);
            Assert.AreEqual(SessionState.Closed, s.State);
            Assert.IsNull(rig.Inner.GetCharacter(ch.Id).Lease, "released");
            Assert.AreEqual(9, rig.Stored(ch), "with the Begin set");
            Assert.AreEqual(1, spy.Count("AbortTransfer"));
            Assert.AreEqual(1, spy.Count("Release"));
            CollectionAssert.AreEqual(new[] { TransferResolution.Aborted }, settled);
            // the ticket is dead: the destination finds nothing
            Assert.AreNotEqual(DbStatus.Ok, y.Accept(rig.Account.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7")).Status);
            Assert.AreEqual(DbStatus.Ok, x.Open(rig.Account.Id, ch.Id, RealmIds.City).Status, "the character can be played again");
        }

        [Test]
        public void Resolved_Expired_IsTheSameAsAborted()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            x.Close(s, null);
            rig.Clock.Advance(rig.Options.RedirectTtlMs + 1);
            Assert.IsTrue(x.TransferResolved(begin.Ticket.TransferId, TransferResolution.Expired).IsOk);
            Assert.AreEqual(SessionState.Closed, s.State);
            Assert.IsNull(rig.Inner.GetCharacter(ch.Id).Lease);
        }

        [Test]
        public void Resolved_Twice_OrForAnUnknownTransfer_ChangesNothing()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            x.Close(s, null);
            Assert.IsFalse(x.TransferResolved("no-such-transfer", TransferResolution.Aborted).Found);
            Assert.IsFalse(x.TransferResolved(null, TransferResolution.Aborted).Found);
            Assert.IsTrue(x.TransferResolved(begin.Ticket.TransferId, TransferResolution.Aborted).IsOk);
            int aborts = spy.Count("AbortTransfer");
            TransferResolveResult again = x.TransferResolved(begin.Ticket.TransferId, TransferResolution.Aborted);
            Assert.IsFalse(again.Found);
            Assert.AreEqual(aborts, spy.Count("AbortTransfer"), "an applied resolution is not applied twice");
            Assert.IsFalse(x.TransferResolved(begin.Ticket.TransferId, TransferResolution.Accepted).Found);
        }

        [Test]
        public void Resolved_Aborted_WhileThePlayerIsStillHere_ReactivatesTheSession()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            long epoch = s.Token.Epoch;
            TransferResolveResult r = x.TransferResolved(begin.Ticket.TransferId, TransferResolution.Aborted);   // the client never acked the redirect: the hub compensates
            Assert.IsTrue(r.IsOk, r.Message);
            Assert.AreEqual(SessionState.Active, s.State);
            Assert.AreEqual(epoch + 1, s.Token.Epoch, "a new epoch: the ticket can never be used");
            Assert.IsTrue(x.Save(s, SessionRig.Inv(8)).IsOk);
            Assert.AreEqual(8, rig.Stored(ch));
            Assert.AreNotEqual(DbStatus.Ok, y.Accept(rig.Account.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7")).Status);
        }

        [Test]
        public void AnAbortResolution_ThatLostTheRaceToTheDestination_NeverGivesTwoAuthorities()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            x.Close(s, null);
            OpenResult accepted = y.Accept(rig.Account.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7"));
            Assert.IsTrue(accepted.IsOk);
            TransferResolveResult r = x.TransferResolved(begin.Ticket.TransferId, TransferResolution.Aborted);   // a late or wrong "aborted"
            Assert.IsTrue(r.Found);
            Assert.AreEqual(DbStatus.Fenced, r.Status, "the database arbitrates accept against abort atomically");
            Assert.AreEqual(SessionState.Lost, s.State);
            CharacterRecord row = rig.Inner.GetCharacter(ch.Id);
            Assert.AreEqual("dungeon-1", row.Lease.Host.ServerId, "the destination keeps the character");
            Assert.IsTrue(y.Save(accepted.Session, SessionRig.Inv(8)).IsOk);
        }

        [Test]
        public void ARepeatedAcceptedResolution_AfterADetach_IsHarmless()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            x.Close(s, null);
            y.Accept(rig.Account.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7"));
            x.AcceptResolved(s);
            x.Detach(s);
            x.AcceptResolved(s);
            Assert.AreEqual(SessionState.Closed, s.State);
            Assert.AreEqual(1, x.Stats.Detached);
        }

        // ---------------------------------------------------------------- status query
        [Test]
        public void TransferStatus_AnswersAReconnectOrAHubThatRestarted()
        {
            LiveCharacter s = OpenOnSource();
            Assert.IsFalse(x.TransferStatus("nothing").Known);
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            TransferStatusInfo st = x.TransferStatus(begin.Ticket.TransferId);
            Assert.IsTrue(st.Known);
            Assert.AreEqual(SessionState.InTransit, st.State);
            Assert.IsTrue(st.Redirect);
            Assert.AreEqual(ch.Id, st.CharacterId);
            Assert.AreEqual(0, st.RemainingMs, "not parked: nothing counts down");
            x.Close(s, null);
            rig.Clock.Advance(4_000);
            st = x.TransferStatus(begin.Ticket.TransferId);
            Assert.AreEqual(SessionState.Parked, st.State);
            Assert.AreEqual(rig.Options.RedirectTtlMs + rig.Options.ParkedGraceMs - 4_000, st.RemainingMs);
        }

        // ---------------------------------------------------------------- the ticket's time to live
        [Test]
        public void ARedirectGetsTheShortTtl_AnInProcessHandOffTheLongOne_AndAnExplicitTtlWins()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome redirect = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            Assert.AreEqual(rig.Options.RedirectTtlMs, redirect.Ticket.ExpiresMs - rig.Clock.NowMs);
            x.AbortTransfer(s);
            TransferOutcome local = x.BeginTransfer(s, RealmIds.World, SessionRig.Inv(8));
            Assert.AreEqual(rig.Options.TransferTtlMs, local.Ticket.ExpiresMs - rig.Clock.NowMs);
            x.AbortTransfer(s);
            TransferOutcome custom = x.BeginRedirect(s, "dungeon-1", RealmIds.Dungeon("7"), SessionRig.Inv(7), 0, null, 7_000);
            Assert.AreEqual(7_000, custom.Ticket.ExpiresMs - rig.Clock.NowMs);
            x.Close(s, null);
            Assert.AreEqual(SessionState.Parked, s.State);
            Assert.AreEqual(7_000 + rig.Options.ParkedGraceMs, x.TransferStatus(custom.Ticket.TransferId).RemainingMs, "the parked deadline follows the ticket's own ttl");
        }

        [Test]
        public void BeginRedirect_RefusesToRedirectToItself()
        {
            LiveCharacter s = OpenOnSource();
            Assert.AreEqual(DbStatus.Invalid, x.BeginRedirect(s, "city-1", RealmIds.World, SessionRig.Inv(9)).Status);
            Assert.AreEqual(DbStatus.Invalid, x.BeginRedirect(s, "", RealmIds.World, SessionRig.Inv(9)).Status);
            Assert.AreEqual(SessionState.Active, s.State);
        }

        // ---------------------------------------------------------------- an unanswered begin
        [Test]
        public void ABeginWhoseAnswerWasLost_AndWhosePlayerLeft_IsAParkedRedirect_NotAnAbort()
        {
            var flaky = new FlakyDatabase(rig.Inner);
            var server = new SessionManager(flaky, "city-2", rig.Clock, rig.Options);
            LiveCharacter s = server.Open(rig.Account.Id, ch.Id, RealmIds.City).Session;
            flaky.Decide = op => op == "BeginTransfer" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, server.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1").Status);
            flaky.Decide = null;
            Assert.AreEqual(SessionState.Active, s.State, "the session does not know yet");
            SaveOutcome closed = server.Close(s, SessionRig.Inv(1));   // the client left
            Assert.IsTrue(closed.IsOk, closed.Message);
            Assert.AreEqual(SessionState.Parked, s.State, "the unanswered begin was found stored: it is a redirect in flight");
            CharacterRecord row = rig.Inner.GetCharacter(ch.Id);
            Assert.IsNotNull(row.Transfer);
            Assert.AreEqual(9, rig.Stored(ch));
            Assert.IsTrue(y.Accept(rig.Account.Id, ch.Id, row.Transfer.Id, RealmIds.Dungeon("7")).IsOk);
        }

        [Test]
        public void ABeginThatWasNotStored_AndWhosePlayerLeft_IsAnOrdinaryLogout()
        {
            var flaky = new FlakyDatabase(rig.Inner);
            var server = new SessionManager(flaky, "city-2", rig.Clock, rig.Options);
            LiveCharacter s = server.Open(rig.Account.Id, ch.Id, RealmIds.City).Session;
            flaky.Decide = op => op == "BeginTransfer" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, server.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1").Status);
            flaky.Decide = null;
            Assert.IsTrue(server.Close(s, SessionRig.Inv(4)).IsOk);
            Assert.AreEqual(SessionState.Closed, s.State);
            Assert.AreEqual(4, rig.Stored(ch));
            Assert.IsNull(rig.Inner.GetCharacter(ch.Id).Lease);
        }

        [Test]
        public void ASourceThatLostItsCharacter_WhileParked_ReportsItLost_NotParked()
        {
            LiveCharacter s = OpenOnSource();
            TransferOutcome begin = x.BeginTransfer(s, RealmIds.Dungeon("7"), SessionRig.Inv(9), "dungeon-1");
            x.Close(s, null);
            rig.Inner.RegisterHost("city-1", rig.Clock.NowMs);   // the hub fenced this incarnation
            rig.Clock.Advance(rig.Options.RedirectTtlMs + rig.Options.ParkedGraceMs + 1);
            x.Pump();
            Assert.AreEqual(SessionState.Lost, s.State);
            Assert.IsNull(x.Find(ch.Id));
            Assert.IsFalse(x.TransferStatus(begin.Ticket.TransferId).Known);
        }

        // ---------------------------------------------------------------- ToGeneration (the destination incarnation)
        private sealed class NoToGenerationCheckDatabase : DelegatingDatabase
        {
            public NoToGenerationCheckDatabase(ICharacterDatabase inner) : base(inner) { }

            // MUTANT: the destination's generation is replaced by the one the ticket names, so any incarnation passes
            public override DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash)
            {
                CharacterRecord row = Inner.GetCharacter(characterId);
                long named = row != null && row.Transfer != null ? row.Transfer.ToGeneration : destHost.Generation;
                return base.AcceptTransfer(characterId, transferId, new HostRef(destHost.ServerId, named, destHost.Realm), nowMs, ttlMs, presentedHash);
            }
        }

        /// <summary>A ticket made for generation 1 of the destination; the destination restarted (generation 2). True = the new incarnation was refused (the check is there).</summary>
        private static bool ARestartedDestinationIsRefused(Func<ICharacterDatabase, ICharacterDatabase> destinationView, out string why)
        {
            using (var rig = new SessionRig())
            {
                var hub = (IHubDatabase)rig.Inner;
                var source = new SessionManager(rig.Inner, "city-1", rig.Clock, rig.Options);
                var y1 = new SessionManager(rig.Inner, "dungeon-1", rig.Clock, rig.Options);
                CharacterRecord c = rig.NewChar("Hero");
                LiveCharacter s = source.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                string transferId = Ids.New();
                string hash = RedirectSecret.Hash(transferId, Encoding.UTF8.GetBytes("secret"));
                TransferOutcome begin = source.BeginRedirect(s, "dungeon-1", RealmIds.Dungeon("7"), SessionRig.Inv(9), y1.Generation, new TransferProtection(transferId, hash));
                if (!begin.IsOk)
                {
                    why = "begin: " + begin.Message;
                    return false;
                }
                var forY1 = new HostRef("dungeon-1", y1.Generation, RealmIds.Dungeon("7"));
                Assert.AreEqual(DbStatus.Ok, hub.RedeemTransfer(transferId, hash, forY1, "channel-A", rig.Clock.NowMs).Status, "the hub redeemed the ticket for the incarnation it was made for");
                var y2 = new SessionManager(destinationView(rig.Inner), "dungeon-1", rig.Clock, rig.Options);   // dungeon-1 restarted before the accept
                Assert.AreEqual(y1.Generation + 1, y2.Generation);
                OpenResult o = y2.Accept(rig.Account.Id, c.Id, transferId, RealmIds.Dungeon("7"), hash);
                CharacterRecord row = rig.Inner.GetCharacter(c.Id);
                bool untouched = row.Transfer != null && row.Lease.State == LeaseState.InTransit && row.Lease.Host.ServerId == "city-1";
                why = o.Status + " " + o.Message + (untouched ? "" : " (and the database handed the character to the stale incarnation: lease " + row.Lease + ")");
                return o.Status == DbStatus.Fenced && untouched;
            }
        }

        [Test]
        public void ATicketNamesTheDestinationGeneration_AndTheNextIncarnationCannotTakeIt()
        {
            Assert.IsTrue(ARestartedDestinationIsRefused(db => db, out string why), why);
        }

        [Test]
        public void Mutant_DroppingTheToGenerationCheck_IsCaught()
        {
            Assert.IsFalse(ARestartedDestinationIsRefused(db => new NoToGenerationCheckDatabase(db), out string why),
                "with the generation check dropped the restarted destination takes the old incarnation's ticket, which the test above asserts it must not: " + why);
        }

        [Test]
        public void AProtectedTicket_NeedsTheRedeemedHash_AtTheSessionManagerToo()
        {
            var hub = (IHubDatabase)rig.Inner;
            LiveCharacter s = OpenOnSource();
            string transferId = Ids.New();
            string hash = RedirectSecret.Hash(transferId, Encoding.UTF8.GetBytes("secret"));
            TransferOutcome begin = x.BeginRedirect(s, "dungeon-1", RealmIds.Dungeon("7"), SessionRig.Inv(9), y.Generation, new TransferProtection(transferId, hash));
            Assert.IsTrue(begin.IsOk, begin.Message);
            Assert.AreEqual(transferId, begin.Ticket.TransferId, "the hub's transfer id is the ticket's");
            x.Close(s, null);
            Assert.AreEqual(DbStatus.Denied, y.Accept(rig.Account.Id, ch.Id, transferId, RealmIds.Dungeon("7"), hash).Status, "not redeemed yet");
            Assert.AreEqual(DbStatus.Ok, hub.RedeemTransfer(transferId, hash, new HostRef("dungeon-1", y.Generation, RealmIds.Dungeon("7")), "chan", rig.Clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Denied, y.Accept(rig.Account.Id, ch.Id, transferId, RealmIds.Dungeon("7"), "").Status, "an empty hash never verifies");
            Assert.AreEqual(DbStatus.Denied, y.Accept(rig.Account.Id, ch.Id, transferId, RealmIds.Dungeon("7"), new string('0', 64)).Status);
            Assert.AreEqual(DbStatus.Ok, y.Accept(rig.Account.Id, ch.Id, transferId, RealmIds.Dungeon("7"), hash).Status);
            Assert.AreEqual(SessionState.Parked, s.State, "Denied said nothing about the source: still parked");
        }
    }
}
#endif
