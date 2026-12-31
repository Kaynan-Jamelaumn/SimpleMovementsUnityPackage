#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// A value move whose answer is missing (<see cref="ValueMoveStatus.Unknown"/>), because the connection broke at once and not only because the database is late: until the game has acted on the end of the move, nothing
    /// it captures of the character may reach the record. It would hold the effect of a move that may have to be taken back, and what was taken back would exist twice. With and without a pool, for a save and for the
    /// last state of somebody who leaves.
    /// </summary>
    public class PersistenceOpenAnswerTests
    {
        private SessionRig rig;
        private PooledSessionExecutor pool;
        private SessionManager server;
        private CharacterRecord cleo;
        private LiveCharacter session;
        private int bag, ground;

        [TearDown]
        public void TearDown()
        {
            pool?.Dispose();
            pool = null;
            rig.Dispose();
        }

        /// <summary>The connection breaks while the first commit of a move is answered: whether it was stored is not known, and it was not.</summary>
        private sealed class BreaksOnce : DelegatingDatabase
        {
            private int commits;

            public BreaksOnce(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
            {
                if (Interlocked.Increment(ref commits) == 1)
                    throw new DbUnavailableException("the connection broke", null, true);
                return base.SaveMany(items, nowMs, ttlMs);
            }
        }

        /// <summary>Cleo picks three things up, and the database does not say whether that was stored.</summary>
        private void PickUp(bool pooled)
        {
            rig = new SessionRig();
            pool = pooled ? new PooledSessionExecutor(2, 2) : null;
            server = new SessionManager(new BreaksOnce(rig.Inner), "srv", rig.Clock, rig.Options, null, pool);
            cleo = rig.NewChar("Cleo", 10);
            session = server.Open(rig.Account.Id, cleo.Id, RealmIds.City).Session;
            (bag, ground) = (13, 0);
            ValueMoveResult r = ValueMove.Run(server, new[] { new SessionManager.Part { Session = session, Sections = SessionRig.Inv(bag) } }, 3,
                release: () => { },
                revert: () => (bag, ground) = (bag - 3, ground + 3));
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            Assert.AreEqual((13, 0), (bag, ground), "nothing is decided yet");
        }

        private void PumpUntilTheyLieOnTheGroundAgain()
        {
            Assert.IsTrue(SpinWait.SpinUntil(() =>
            {
                rig.Clock.Advance(rig.Options.RetryIntervalMs);
                server.Pump();
                return ground == 3;
            }, 10_000), "it was found not stored: the game puts them back");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WhatIsCapturedMeanwhile_IsNotWritten(bool pooled)
        {
            PickUp(pooled);
            Assert.AreEqual(DbStatus.Unavailable, server.Save(session, SessionRig.Inv(bag)).Status, "the autosave of this moment holds the three things");
            PumpUntilTheyLieOnTheGroundAgain();
            Assert.AreEqual(10, rig.Stored(cleo), "in the record they would exist twice");
            Assert.AreEqual(10, bag);
            Assert.AreEqual(SessionState.Active, session.State);

            Assert.IsTrue(server.Save(session, SessionRig.Inv(9)).IsOk, "from now on everything is saved as ever");
            Assert.IsTrue(SpinWait.SpinUntil(() => rig.Stored(cleo) == 9, 10_000));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheLastStateOfWhoLeavesMeanwhile_IsNotWritten(bool pooled)
        {
            PickUp(pooled);
            server.Close(session, SessionRig.Inv(bag));
            PumpUntilTheyLieOnTheGroundAgain();
            Assert.IsTrue(SpinWait.SpinUntil(() =>
            {
                rig.Clock.Advance(rig.Options.RetryIntervalMs);
                server.Pump();
                return session.State == SessionState.Closed;
            }, 10_000), "the logout is not forgotten");
            Assert.AreEqual(10, rig.Stored(cleo), "in the record they would exist twice");
            Assert.IsTrue(server.Open(rig.Account.Id, cleo.Id, RealmIds.City).IsOk, "and the character can be played again");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WhenTheServerStopsBeforeAnybodyKnows_WhoWaitsIsTold(bool pooled)
        {
            rig = new SessionRig();
            pool = pooled ? new PooledSessionExecutor(2, 2) : null;
            var flaky = new FlakyDatabase(rig.Inner) { Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None };
            server = new SessionManager(flaky, "srv", rig.Clock, rig.Options, null, pool);
            cleo = rig.NewChar("Cleo", 10);
            session = server.Open(rig.Account.Id, cleo.Id, RealmIds.City).Session;
            int releases = 0, reverts = 0, unknowables = 0;
            ValueMoveResult r = ValueMove.Run(server, new[] { new SessionManager.Part { Session = session, Sections = SessionRig.Inv(7) } }, 3, () => releases++, () => reverts++, 0, () => unknowables++);
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            flaky.Down = true;
            server.CloseAll(_ => SessionRig.Inv(7), 200);
            Assert.AreEqual((0, 0, 1), (releases, reverts, unknowables), "nobody will find out any more: it can be written down what may be lost");
        }
    }
}
#endif
