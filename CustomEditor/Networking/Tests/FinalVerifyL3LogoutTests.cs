#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    // FINAL VERIFY, LENS 3. The shipped simulations never let a player LEAVE while a value move of it is unanswered: PersistenceVerifyStressTests.Relog skips a character whose ValueMoveGuard says "Saving...", and the
    // chaos simulation is inline-only. In the real game a disconnect can come at any instant, and the dedicated server runs the POOLED executor. This test closes the session while the commit of a drop is UNKNOWN
    // (it landed but the answer was lost, or it never ran), with the database also out for a few reads, on both executors, and asserts conservation of the item and exactly-once release/revert.

    public sealed class VerifyLossyDatabase : DelegatingDatabase
    {
        /// <summary>The next SaveMany: true = it is executed and the answer is lost; the flag below says which.</summary>
        public volatile bool LoseNext;
        /// <summary>When the next SaveMany is lost: executed (stored, answer missing) or not executed at all (request lost).</summary>
        public volatile bool LostOneLands;
        /// <summary>Reads (GetCharacter) and releases fail (not unknown) this many more times.</summary>
        public int Outage;

        public VerifyLossyDatabase(ICharacterDatabase inner) : base(inner) { }

        public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
        {
            if (LoseNext)
            {
                LoseNext = false;
                if (LostOneLands)
                {
                    base.SaveMany(items, nowMs, ttlMs);
                    throw new DbUnavailableException("the answer was lost", null, true);
                }
                throw new DbUnavailableException("the request was lost", null, true);
            }
            return base.SaveMany(items, nowMs, ttlMs);
        }

        public override CharacterRecord GetCharacter(string characterId)
        {
            if (Interlocked.Decrement(ref Outage) >= 0)
                throw new DbUnavailableException("the database is out");
            Interlocked.Exchange(ref Outage, 0);
            return base.GetCharacter(characterId);
        }
    }

    public class Verify_L3LogoutDuringUnknownMove
    {
        [TestCase(false, true, 0)]
        [TestCase(false, false, 0)]
        [TestCase(false, true, 3)]
        [TestCase(false, false, 3)]
        [TestCase(true, true, 0)]
        [TestCase(true, false, 0)]
        [TestCase(true, true, 3)]
        [TestCase(true, false, 3)]
        public void Verify_ALogoutWhileTheCommitOfADropIsUnknown_NeverDuplicatesOrLosesTheItem(bool pooled, bool commitLanded, int outageReads)
        {
            using (var rig = new SessionRig())
            using (var pool = pooled ? new PooledSessionExecutor(2, 2) : null)
            {
                var db = new VerifyLossyDatabase(rig.Inner);
                var server = new SessionManager(db, "srv", rig.Clock, rig.Options, null, pooled ? pool : null);
                CharacterRecord c = rig.NewChar("Leaver", 10);
                OpenResult open = server.Open(rig.Account.Id, c.Id, RealmIds.City);
                Assert.IsTrue(open.IsOk, open.Status.ToString());
                LiveCharacter s = open.Session;

                int memory = 10, ground = 0, releases = 0, reverts = 0;
                memory--;   // the dragged item left the bag: it is in escrow
                db.LostOneLands = commitLanded;
                db.LoseNext = true;
                ValueMoveResult r = ValueMove.Run(server,
                    new[] { new SessionManager.Part { Session = s, Sections = SessionRig.Inv(memory) } }, 1,
                    release: () => { releases++; ground++; },
                    revert: () => { reverts++; memory++; });
                Assert.AreEqual(ValueMoveStatus.Unknown, r.Status, "the answer is missing");
                Assert.IsNotNull(ValueMoveGuard.Check(server, s), "a value move of the character is in escrow");

                // the player disconnects NOW (the game's final capture holds the effect of the move: the item is gone from the bag)
                db.Outage = outageReads;
                server.Close(s, SessionRig.Inv(memory));
                for (int i = 0; i < 60 && s.State != SessionState.Closed && s.State != SessionState.Lost; i++)
                {
                    rig.Clock.Advance(3_000);
                    server.Pump();
                    if (pooled)
                        Thread.Sleep(5);
                }
                server.Pump();
                Assert.AreEqual(SessionState.Closed, s.State, "the logout was stored and the lease released (session " + s.State + ", " + s.LostReason + ")");
                Assert.AreEqual(1, releases + reverts, "the move was decided exactly once (releases " + releases + ", reverts " + reverts + ")");

                int stored = rig.Stored(c);
                Assert.AreEqual(10, stored + ground,
                    "CONSERVATION: the record holds " + stored + ", the ground holds " + ground + " (released " + releases + ", reverted " + reverts + "); there were 10 items. commitLanded=" + commitLanded + " pooled=" + pooled + " outage=" + outageReads);
                if (commitLanded)
                    Assert.AreEqual((1, 0, 9), (releases, reverts, stored), "the commit was stored: the item is on the ground and not in the record");
                else
                    Assert.AreEqual((0, 1, 10), (releases, reverts, stored), "the commit was not stored: the item is still in the record and not on the ground");

                // the character can be played again and holds what the record says
                OpenResult again = server.Open(rig.Account.Id, c.Id, RealmIds.City);
                Assert.IsTrue(again.IsOk, again.Status + " " + again.Message);
                Assert.AreEqual(stored, int.Parse(again.Record.Section("inv")));
                Assert.IsNull(ValueMoveGuard.Check(server, again.Session), "no escrow is left behind by the closed session");
            }
        }
    }
}
#endif
