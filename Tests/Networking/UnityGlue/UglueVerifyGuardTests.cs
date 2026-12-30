#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the effect-after-ack guard (UglueVerify*): every test here states what a professional game must do and FAILS today when the code does not. Nothing here edits production code.
    /// </summary>
    public class UglueVerifyGuardTests
    {
        /// <summary>A database whose SaveMany can be made to hang (a stuck disk, a lost connection that never times out) until the test lets it go.</summary>
        private sealed class HangingDatabase : DelegatingDatabase
        {
            public volatile bool Hang;
            public readonly ManualResetEventSlim Gate = new ManualResetEventSlim(false);
            public int Entered;

            public HangingDatabase(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
            {
                if (Hang)
                {
                    Interlocked.Increment(ref Entered);
                    Gate.Wait(20_000);
                }
                return base.SaveMany(items, nowMs, ttlMs);
            }
        }

        private static IList<SessionManager.Part> One(LiveCharacter s, int items) => new[] { new SessionManager.Part { Session = s, Sections = SessionRig.Inv(items) } };

        private static void WaitUntil(Func<bool> cond, int ms = 5_000)
        {
            var sw = Stopwatch.StartNew();
            while (!cond() && sw.ElapsedMilliseconds < ms)
                Thread.Sleep(5);
        }

        // ------------------------------------------------------------------------------------------------ V-01
        // PlayerPersistence.GuardValueMove (the gate in front of EVERY drop, pickup, sale, chest close, rent payment) is ValueMoveGuard.Check -> SessionManager.ValueMoveBlock.
        // That method looks at State, Group, PendingNonce, PendingTransfer and the doubtful-authority flag. It does NOT look at EscrowMoveId, which is what a value move whose answer is late
        // (pooled executor: the caller gave up at the deadline, the job is still inside SaveMany) sets. So the gate says "go ahead" while the character is in escrow.
        [Test]
        public void Verify_ValueMoveGuard_RefusesWhileAValueMoveIsInEscrow_PooledExecutor()
        {
            using (var rig = new SessionRig())
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var hang = new HangingDatabase(rig.Inner);
                var server = new SessionManager(hang, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord a = rig.NewChar("Aria", 10);
                LiveCharacter sa = server.Open(rig.Account.Id, a.Id, RealmIds.City).Session;
                try
                {
                    hang.Hang = true;
                    ValueMoveOutcome first = server.CommitValueMove(One(sa, 7), 200);
                    Assert.AreEqual(ValueMoveStatus.Unknown, first.Status, "setup: the first value move's answer is late (the job is inside SaveMany)");
                    WaitUntil(() => hang.Entered > 0);
                    Assert.Greater(hang.Entered, 0, "setup: the commit is in flight");

                    string why = ValueMoveGuard.Check(server, sa);
                    Assert.IsNotNull(why,
                        "the character has a value move in ESCROW (Prepare refuses every capture with 'a value move of this character is waiting to be settled'), but the advisory guard that gates every drop/pickup/sale says null = go ahead");
                }
                finally
                {
                    hang.Gate.Set();
                    server.Flush(sa, 5_000);
                    server.Pump();
                }
            }
        }

        // ------------------------------------------------------------------------------------------------ V-02
        // Consequence of V-01 on the MAIN THREAD (hard rule: never block the main thread on the database). A guard that passes lets the glue mutate memory and call CommitValueMove, which then waits for the
        // whole value-move deadline (1.5 s by default) before it answers NotCommitted("busy"). One hostile client doing 30 drops a second (the inventory request bucket) therefore costs the server up to 45 s of
        // main-thread time per second while the database hangs. A refusal at the gate would cost nothing.
        [Test]
        public void Verify_ASecondValueMove_WhileTheFirstIsInFlight_IsRefusedAtOnce_NotAfterTheDeadline()
        {
            using (var rig = new SessionRig())
            using (var pool = new PooledSessionExecutor(2, 1))   // production sizes are 2..6 blocking threads: one hung job per thread is enough to saturate it
            {
                var hang = new HangingDatabase(rig.Inner);
                var server = new SessionManager(hang, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord a = rig.NewChar("Aria", 10), b = rig.NewChar("Bryn", 10);
                LiveCharacter sa = server.Open(rig.Account.Id, a.Id, RealmIds.City).Session;
                LiveCharacter sb = server.Open(rig.Account.Id, b.Id, RealmIds.City).Session;
                try
                {
                    hang.Hang = true;
                    Assert.AreEqual(ValueMoveStatus.Unknown, server.CommitValueMove(One(sa, 7), 200).Status);
                    WaitUntil(() => hang.Entered > 0);

                    // another player (or the same one): the gate says yes, the commit waits
                    Assert.IsNull(ValueMoveGuard.Check(server, sb), "setup: the other character is settled");
                    var sw = Stopwatch.StartNew();
                    ValueMoveOutcome second = server.CommitValueMove(One(sb, 7), 400);
                    sw.Stop();
                    TestContext.Out.WriteLine($"second value move: {second.Status} after {sw.ElapsedMilliseconds} ms (deadline given: 400 ms)");
                    Assert.AreEqual(ValueMoveStatus.NotCommitted, second.Status);
                    Assert.Less(sw.ElapsedMilliseconds, 100,
                        "the executor's only blocking thread is stuck inside a hung commit: a professional server refuses the next value move at once; this one stalled the calling (main) thread for the whole deadline");
                }
                finally
                {
                    hang.Gate.Set();
                    server.Flush(sa, 5_000);
                    server.Flush(sb, 5_000);
                    server.Pump();
                }
            }
        }

        // ------------------------------------------------------------------------------------------------ V-03
        // The same hole in a spammed form: after the first move is in escrow, 10 more drops by the same character are all let through by the gate; each waits for the deadline.
        [Test]
        public void Verify_TenValueMovesOfOneCharacter_WhileOneIsInEscrow_CostTheCallerLessThanOneDeadlineInTotal()
        {
            using (var rig = new SessionRig())
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var hang = new HangingDatabase(rig.Inner);
                var server = new SessionManager(hang, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord a = rig.NewChar("Aria", 10);
                LiveCharacter sa = server.Open(rig.Account.Id, a.Id, RealmIds.City).Session;
                try
                {
                    hang.Hang = true;
                    Assert.AreEqual(ValueMoveStatus.Unknown, server.CommitValueMove(One(sa, 7), 200).Status);
                    WaitUntil(() => hang.Entered > 0);

                    var sw = Stopwatch.StartNew();
                    int passedTheGate = 0;
                    for (int i = 0; i < 10; i++)
                    {
                        if (ValueMoveGuard.Check(server, sa) != null)
                            continue;           // refused at the gate: free
                        passedTheGate++;
                        server.CommitValueMove(One(sa, 6), 150);
                    }
                    sw.Stop();
                    TestContext.Out.WriteLine($"{passedTheGate} of 10 value moves passed the gate and the loop cost {sw.ElapsedMilliseconds} ms of caller time");
                    Assert.Less(sw.ElapsedMilliseconds, 150, "10 requests of one hostile client must not cost the main thread more than a deadline");
                }
                finally
                {
                    hang.Gate.Set();
                    server.Flush(sa, 5_000);
                    server.Pump();
                }
            }
        }
    }
}
#endif
