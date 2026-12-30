#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// A database in front of which a request can be held back: the caller is told "no answer" (outcome unknown) and the request is executed LATER, when the test lands it. This is what a node's request does when it
    /// sits in a hub's queue, or when a pool abandons a call that is still running: the node has stopped waiting, the write has not happened yet, and it does happen afterwards.
    /// </summary>
    public sealed class VerifyLateLandingDatabase : DelegatingDatabase
    {
        public bool DeferNextSave;
        public bool DeferNextSaveMany;
        private readonly List<Func<string>> held = new List<Func<string>>();

        public VerifyLateLandingDatabase(ICharacterDatabase inner) : base(inner) { }

        public int Held => held.Count;

        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
        {
            if (DeferNextSave)
            {
                DeferNextSave = false;
                held.Add(() => base.Save(token, expectedVersion, set, nowMs, ttlMs).Status.ToString());
                throw new DbUnavailableException("the answer never came (held back)", null, true);
            }
            return base.Save(token, expectedVersion, set, nowMs, ttlMs);
        }

        public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
        {
            if (DeferNextSaveMany)
            {
                DeferNextSaveMany = false;
                IReadOnlyList<SaveItem> copy = items.ToList();
                held.Add(() => base.SaveMany(copy, nowMs, ttlMs).Status.ToString());
                throw new DbUnavailableException("the answer never came (held back)", null, true);
            }
            return base.SaveMany(items, nowMs, ttlMs);
        }

        /// <summary>The held requests execute now, in the order they were made; what each one answered.</summary>
        public List<string> Land()
        {
            var answers = new List<string>();
            List<Func<string>> now = held.ToList();
            held.Clear();
            foreach (Func<string> f in now)
                answers.Add(f());
            return answers;
        }
    }

    /// <summary>
    /// Adversarial verification, data integrity lens: effect-after-ack when a request that the node gave up on LANDS LATER (DESIGN2 3.5, review finding DS-08). P2 defers the full answer to the hub's request tombstones
    /// (R2); these tests show what the session layer does on its own in the meantime.
    /// </summary>
    [TestFixture]
    public class VerifyLateLandingTests
    {
        /// <summary>
        /// A pickup: the world item is reserved, the inventory add is committed, the reservation is consumed after the acknowledgement. The commit's answer is lost; the session layer reads the record, finds the old
        /// version, decides "not stored" and the caller gives the reservation back (the item is on the ground again). Then the held-back commit executes: the record has the item AND the ground has it.
        /// The node gave up on a write it never made impossible, so the decision "not stored" was a guess. Only a write of its own (a compare-and-swap at the base version) would have made it final.
        /// </summary>
        [Test]
        public void Verify_APickupWhoseCommitLandsAfterTheSessionDecidedNotStored_DoesNotLeaveTheItemTwice()
        {
            using (var rig = new SessionRig())
            {
                var late = new VerifyLateLandingDatabase(rig.Inner);
                var server = new SessionManager(late, "srv", rig.Clock, rig.Options);
                CharacterRecord c = rig.NewChar("Pickup", 10);
                LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                int ground = 1;            // the world item
                int memory = 10;
                int reverts = 0, releases = 0;

                ground--;                  // reserved
                memory++;
                late.DeferNextSaveMany = true;   // a value move is always one SaveMany, whatever the number of characters
                ValueMoveResult r = ValueMove.Run(server,
                    new[] { new SessionManager.Part { Session = s, Sections = SessionRig.Inv(memory) } }, 1,
                    release: () => releases++,
                    revert: () => { reverts++; ground++; memory--; });
                Assert.AreEqual(ValueMoveStatus.Unknown, r.Status, "the answer is missing");
                Assert.AreEqual(1, late.Held, "the commit is held back, not executed");

                for (int i = 0; i < 6 && reverts + releases == 0; i++)
                {
                    rig.Clock.Advance(3_000);
                    server.Pump();
                }
                // the session layer looked and found nothing: the move is decided "not stored"
                Assert.AreEqual((0, 1), (releases, reverts), "the session layer decided the move was NOT stored (it read the record at the old version)");

                List<string> answers = late.Land();
                Assert.AreEqual(1, answers.Count);
                // The held-back commit either lands (Ok) or, once the session layer has FENCED the move off (an empty write at the base version, made when it decided "not stored"), finds the
                // version moved on and is refused (Conflict): it can never be stored. Both are correct; the conservation assertions below are what the test is about.
                Assert.That(answers[0], Is.EqualTo("Ok").Or.EqualTo("Conflict"), "the held-back commit was executed");

                // the player plays on: the game still believes it holds " + memory + " items. It autosaves, then logs out normally.
                SaveOutcome autosave = server.Save(s, SessionRig.Inv(memory));
                SaveOutcome close = server.Close(s, SessionRig.Inv(memory));
                for (int i = 0; i < 5 && s.State != SessionState.Closed; i++)
                {
                    rig.Clock.Advance(3_000);
                    server.Pump();
                }
                int stored = rig.Stored(c);
                int total = stored + ground;
                Assert.AreEqual(11, total,
                    "after the late landing, an autosave (" + autosave.Status + ") and a normal logout (" + close.Status + ", session " + s.State + ") the record holds " + stored + " and the ground holds " + ground + ": " + total +
                    " items exist where there were 11. The decision 'not stored' came from a READ; nothing made the in-flight commit impossible, and the session never rewrites a section it believes is stored (a compare-and-swap write of its " +
                    "own at the base version would have made the decision final).");
            }
        }

        /// <summary>
        /// The same with a trade (SaveMany of two characters): decided "not stored", both are reverted in memory and the players are told the trade failed; the held-back commit then lands for BOTH records (the batch is
        /// atomic). Both players log out normally: what the records hold is the trade the players were told did not happen. (Conservation holds here; the stored state is simply not the state the game ended with.)
        /// </summary>
        [Test]
        public void Verify_ATradeWhoseCommitLandsAfterTheSessionDecidedNotStored_IsNotWhatBothPlayersLogOutWith()
        {
            using (var rig = new SessionRig())
            {
                var late = new VerifyLateLandingDatabase(rig.Inner);
                var server = new SessionManager(late, "srv", rig.Clock, rig.Options);
                CharacterRecord a = rig.NewChar("TradeAria", 10), b = rig.NewChar("TradeBryn", 10);
                LiveCharacter sa = server.Open(rig.Account.Id, a.Id, RealmIds.City).Session, sb = server.Open(rig.Account.Id, b.Id, RealmIds.City).Session;
                int ma = 10, mb = 10, reverts = 0;
                ma -= 3;
                mb += 3;
                late.DeferNextSaveMany = true;
                ValueMoveResult r = ValueMove.Run(server, new[]
                {
                    new SessionManager.Part { Session = sa, Sections = SessionRig.Inv(ma) },
                    new SessionManager.Part { Session = sb, Sections = SessionRig.Inv(mb) },
                }, 3, release: () => { }, revert: () => { reverts++; ma = 10; mb = 10; });
                Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
                for (int i = 0; i < 6 && reverts == 0; i++)
                {
                    rig.Clock.Advance(3_000);
                    server.Pump();
                }
                Assert.AreEqual(1, reverts, "decided not stored and reverted: the players are told the trade failed");
                // lands (Ok) or is refused because the move was fenced off (Conflict): see the first test
                Assert.That(late.Land().Single(), Is.EqualTo("Ok").Or.EqualTo("Conflict"), "the held-back commit was executed");
                server.Save(sa, SessionRig.Inv(ma));
                server.Save(sb, SessionRig.Inv(mb));
                server.Close(sa, SessionRig.Inv(ma));
                server.Close(sb, SessionRig.Inv(mb));
                for (int i = 0; i < 5 && (sa.State != SessionState.Closed || sb.State != SessionState.Closed); i++)
                {
                    rig.Clock.Advance(3_000);
                    server.Pump();
                }
                Assert.AreEqual((ma, mb), (rig.Stored(a), rig.Stored(b)),
                    "both players logged out holding " + ma + " and " + mb + " (the game reverted the trade) but the records hold " + rig.Stored(a) + " and " + rig.Stored(b) +
                    ": the trade they were told had failed is stored. The session never rewrites a section it believes is stored, so nothing corrects the record.");
            }
        }
    }
}
#endif
