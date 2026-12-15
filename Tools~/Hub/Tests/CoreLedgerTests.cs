using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// The exactly-once memory of one node incarnation (CLUSTER_SPEC E2, CLUSTER_WIRE 2b): a duplicate never runs twice, an id the hub never saw is tombstoned when asked about (so it can never run later) and the tombstones are BOUNDED, an acknowledged id is a replay,
    /// and nothing a node invents (a million request ids) grows the table.
    /// </summary>
    [TestFixture]
    public class CoreLedgerTests
    {
        private long now;

        private RequestLedger Make(int entries = 16, long bytes = 1 << 20, int tombs = 16, bool complete = true) =>
            new RequestLedger(entries, bytes, tombs, complete, () => Interlocked.Read(ref now));

        private static LinkResponse Done(ulong id, uint remaining = 45_000) => LinkResponse.Executed(id, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(remaining));

        private static void Finish(RequestLedger l, ulong id, int bytes = 30)
        {
            Assert.AreEqual(AdmitKind.New, l.Admit(id).Kind);
            l.MarkRunning(id);
            Assert.IsTrue(l.Complete(id, Done(id), bytes));
        }

        [Test]
        public void ARequest_IsNew_ThenInFlight_ThenDone_AndAFinishedRequestNeverRunsAgain()
        {
            RequestLedger l = Make();
            Assert.AreEqual(AdmitKind.New, l.Admit(1).Kind);
            Assert.AreEqual(AdmitKind.InFlight, l.Admit(1).Kind, "queued: a duplicate is answered InFlight, never queued twice");
            l.MarkRunning(1);
            Assert.AreEqual(AdmitKind.InFlight, l.Admit(1).Kind, "running");
            LinkResponse stored = Done(1);
            Assert.IsTrue(l.Complete(1, stored, 30));
            LedgerAdmit again = l.Admit(1);
            Assert.AreEqual(AdmitKind.Done, again.Kind, "finished: the duplicate gets the stored answer and never runs again");
            Assert.AreSame(stored, again.Stored);
            Assert.AreEqual(1, l.Count);
            Assert.AreEqual(30, l.Bytes);
        }

        [Test]
        public void Ack_ForgetsFinishedResults_RaisesTheFloor_AndAnIdBelowItIsAReplayNeverRun()
        {
            RequestLedger l = Make();
            for (ulong i = 1; i <= 5; i++)
                Finish(l, i);
            Assert.AreEqual(3, l.Ack(3), "three results forgotten");
            Assert.AreEqual(2, l.Count);
            Assert.AreEqual(3UL, l.Floor);
            Assert.AreEqual(AdmitKind.Replayed, l.Admit(2).Kind, "an acknowledged id is refused, not run again");
            Assert.AreEqual(AdmitKind.Replayed, l.Admit(3).Kind);
            Assert.AreEqual(AdmitKind.Done, l.Admit(4).Kind, "what was not acknowledged is still answered from memory");
            Assert.AreEqual(60, l.Bytes, "the bytes of the forgotten results are given back");
            Assert.AreEqual(0, l.Ack(2), "an acknowledgement that goes back changes nothing");
        }

        [Test]
        public void Ack_IsClampedToTheHighestIdSeen_ALyingAcknowledgementCannotLockTheNodeOut()
        {
            RequestLedger l = Make();
            Finish(l, 1);
            l.Ack(1_000_000);
            Assert.AreEqual(1UL, l.Floor, "an acknowledgement of ids the node never sent is clamped");
            Assert.AreEqual(AdmitKind.New, l.Admit(2).Kind);
        }

        [Test]
        public void Ack_NeverForgetsARequestThatIsStillQueuedOrRunning()
        {
            RequestLedger l = Make();
            Assert.AreEqual(AdmitKind.New, l.Admit(1).Kind);
            Assert.AreEqual(AdmitKind.New, l.Admit(2).Kind);
            l.MarkRunning(2);
            l.Ack(2);
            Assert.AreEqual(AdmitKind.InFlight, l.Admit(1).Kind, "queued stays known");
            Assert.AreEqual(AdmitKind.InFlight, l.Admit(2).Kind, "running stays known");
            Assert.IsFalse(l.Complete(2, Done(2), 30), "its answer is still delivered by the caller, but no longer remembered");
        }

        [Test]
        public void TheEntryBound_AnswersBusy_AndAckFreesIt()
        {
            RequestLedger l = Make(entries: 4);
            for (ulong i = 1; i <= 4; i++)
                Assert.AreEqual(AdmitKind.New, l.Admit(i).Kind);
            Assert.AreEqual(AdmitKind.Busy, l.Admit(5).Kind, "over the bound: Busy, nothing remembered");
            Assert.AreEqual(4, l.Count);
            for (ulong i = 1; i <= 4; i++)
                l.Complete(i, Done(i), 30);
            Assert.AreEqual(AdmitKind.Busy, l.Admit(5).Kind, "finished but not acknowledged still counts");
            l.Ack(4);
            Assert.AreEqual(AdmitKind.New, l.Admit(5).Kind, "the acknowledgement made room");
        }

        [Test]
        public void TheByteBound_AnswersBusy()
        {
            RequestLedger l = Make(entries: 100, bytes: 100);
            Assert.AreEqual(AdmitKind.New, l.Admit(1).Kind);
            l.Complete(1, Done(1), 150); // a big result (a grant carries a whole character)
            Assert.AreEqual(AdmitKind.Busy, l.Admit(2).Kind);
            l.Ack(1);
            Assert.AreEqual(AdmitKind.New, l.Admit(2).Kind);
        }

        [Test]
        public void Forget_LetsTheNodeSendAQueuedIdAgain_ButNeverAFinishedOne()
        {
            RequestLedger l = Make();
            Assert.AreEqual(AdmitKind.New, l.Admit(1).Kind);
            l.Forget(1);
            Assert.AreEqual(AdmitKind.New, l.Admit(1).Kind, "a request the hub could not take after all is as if it never arrived");
            l.MarkRunning(1);
            l.Complete(1, Done(1), 30);
            l.Forget(1);
            Assert.AreEqual(AdmitKind.Done, l.Admit(1).Kind, "a finished request is never forgotten by Forget");
        }

        [Test]
        public void Tombstone_MeansItNeverRuns_AndANewCopyIsRefused_AndAFinishedRequestIsNeverUnrun()
        {
            RequestLedger l = Make();
            Assert.AreEqual(AdmitKind.New, l.Admit(1).Kind);
            l.Tombstone(1);
            Assert.AreEqual(0, l.Count);
            Assert.AreEqual(AdmitKind.Tombstoned, l.Admit(1).Kind);
            Finish(l, 2);
            l.Tombstone(2);
            Assert.AreEqual(AdmitKind.Done, l.Admit(2).Kind, "it ran: it stays ran");
            Assert.AreEqual(ResolveKind.Executed, l.Resolve(2).Kind);
        }

        [Test]
        public void Resolve_AnswersFromTheState_Executed_InFlight_NotExecuted()
        {
            RequestLedger l = Make();
            Finish(l, 1);
            LedgerResolve r = l.Resolve(1);
            Assert.AreEqual(ResolveKind.Executed, r.Kind);
            Assert.IsNotNull(r.Stored);
            Assert.AreEqual(AdmitKind.New, l.Admit(2).Kind);
            Assert.AreEqual(ResolveKind.InFlight, l.Resolve(2).Kind);
            l.Tombstone(2);
            Assert.AreEqual(ResolveKind.NotExecuted, l.Resolve(2).Kind);
            // an Expired answer is "it never ran" too
            Assert.AreEqual(AdmitKind.New, l.Admit(3).Kind);
            l.Complete(3, LinkResponse.NotRun(3, RpcOp.Save, RpcOutcome.Expired), 20);
            Assert.AreEqual(ResolveKind.NotExecuted, l.Resolve(3).Kind);
        }

        [Test]
        public void Resolve_OfAnIdTheHubNeverSaw_IsNotExecuted_AndTombstonesItSoItCanNeverRunLater()
        {
            RequestLedger l = Make();
            Assert.AreEqual(ResolveKind.NotExecuted, l.Resolve(7).Kind);
            Assert.AreEqual(1, l.Tombstones);
            Assert.AreEqual(AdmitKind.Tombstoned, l.Admit(7).Kind, "the request, if it still arrives, is refused: that is what makes 'not executed' true for ever");
            Assert.AreEqual(ResolveKind.NotExecuted, l.Resolve(7).Kind, "and the answer does not change");
        }

        [Test]
        public void Resolve_OnAHubThatRestarted_IsUnknown_AndLeavesNoTombstone()
        {
            RequestLedger l = Make(complete: false); // an incarnation that resumed on a hub that has no memory of it
            Assert.IsFalse(l.CompleteHistory);
            Assert.AreEqual(ResolveKind.Unknown, l.Resolve(7).Kind, "no memory: the node must READ before it repeats anything");
            Assert.AreEqual(0, l.Tombstones);
            Finish(l, 8);
            Assert.AreEqual(ResolveKind.Executed, l.Resolve(8).Kind, "what this hub did see is still answered");
        }

        [Test]
        public void TheTombstoneBound_Holds_AndAForgottenTombstoneStaysRefused()
        {
            RequestLedger l = Make(tombs: 8);
            for (ulong i = 1; i <= 100; i++)
                l.Resolve(i);
            Assert.AreEqual(8, l.Tombstones, "bounded");
            Assert.AreEqual(92UL, l.Floor, "the floor rose to the highest tombstone that was forgotten");
            for (ulong i = 1; i <= 92; i++)
            {
                AdmitKind k = l.Admit(i).Kind;
                Assert.IsTrue(k == AdmitKind.Replayed || k == AdmitKind.Tombstoned, "id " + i + " came back as " + k + ": a forgotten tombstone must never turn into a request that runs");
            }
            Assert.AreEqual(AdmitKind.Tombstoned, l.Admit(100).Kind);
            Assert.AreEqual(AdmitKind.New, l.Admit(101).Kind, "fresh ids above everything are fine");
        }

        [Test]
        public void Prune_ForgetsOldResultsAndTombstones_AfterTheRetention_AndTheFloorRises()
        {
            RequestLedger l = Make();
            Finish(l, 1);
            l.Resolve(2); // a tombstone
            Interlocked.Add(ref now, 80_000);
            Finish(l, 3);
            Interlocked.Add(ref now, 20_000); // 100 s after 1 and 2, 20 s after 3
            Assert.AreEqual(2, l.Prune(90_000), "the result of 1 and the tombstone of 2 are older than the retention");
            Assert.AreEqual(AdmitKind.Replayed, l.Admit(1).Kind);
            Assert.AreEqual(AdmitKind.Replayed, l.Admit(2).Kind);
            Assert.AreEqual(AdmitKind.Done, l.Admit(3).Kind, "younger than the retention: still there");
        }

        [Test]
        public void ContiguousFinishedUpTo_CountsFinishedAndTombstonedIds()
        {
            RequestLedger l = Make();
            Assert.AreEqual(0UL, l.ContiguousFinishedUpTo());
            Finish(l, 1);
            l.Admit(2);
            l.Tombstone(2);
            Finish(l, 3);
            Assert.AreEqual(3UL, l.ContiguousFinishedUpTo());
            l.Admit(5);
            Assert.AreEqual(3UL, l.ContiguousFinishedUpTo(), "4 is unknown: the run stops");
        }

        [Test]
        public void TheAgeQueues_StayBounded_WhenAFastNodeAcknowledgesEverything()
        {
            // the age queues remember an id until it ages out; an acknowledged id leaves the table but not its age pair, so without compaction the queue grows with the RATE of the node
            RequestLedger l = Make(entries: 100, tombs: 100);
            int worst = 0;
            for (ulong i = 1; i <= 200_000; i++)
            {
                if (i % 7 == 0)
                    l.Resolve(i); // a request that never arrived: tombstoned, then acknowledged away
                else
                    Finish(l, i);
                l.Ack(i);
                worst = Math.Max(worst, l.AgeQueueLength);
            }
            Assert.LessOrEqual(worst, 2 * 100 + 64 + 2 * 100 + 64 + 8, "the age queues are within a small multiple of the table bounds (was " + worst + ")");
            Assert.LessOrEqual(l.Count, 1);
            Assert.LessOrEqual(l.Tombstones, 1);
        }

        [Test]
        public void ANodeThatInventsAMillionRequestIds_CannotGrowTheLedger()
        {
            var l = new RequestLedger(ClusterLimits.MaxDedupeEntriesPerNode, ClusterLimits.MaxDedupeBytesPerNode, ClusterLimits.MaxDedupeEntriesPerNode, true, () => 0);
            // 1. a million ids it only asks about: tombstones, bounded
            for (ulong i = 1; i <= 1_000_000; i++)
                l.Resolve(i * 3);
            Assert.LessOrEqual(l.Tombstones, ClusterLimits.MaxDedupeEntriesPerNode);
            Assert.AreEqual(0, l.Count);
            Assert.LessOrEqual(l.AgeQueueLength, 3 * ClusterLimits.MaxDedupeEntriesPerNode);
            // 2. a million requests that are queued and never finish: refused as Busy once the bound is reached
            var l2 = new RequestLedger(ClusterLimits.MaxDedupeEntriesPerNode, ClusterLimits.MaxDedupeBytesPerNode, ClusterLimits.MaxDedupeEntriesPerNode, true, () => 0);
            int news = 0;
            for (ulong i = 1; i <= 1_000_000; i++)
                if (l2.Admit(i).Kind == AdmitKind.New)
                    news++;
            Assert.AreEqual(ClusterLimits.MaxDedupeEntriesPerNode, news);
            Assert.AreEqual(ClusterLimits.MaxDedupeEntriesPerNode, l2.Count);
            // 3. a million requests that finish and are acknowledged: the table stays small
            var l3 = new RequestLedger(ClusterLimits.MaxDedupeEntriesPerNode, ClusterLimits.MaxDedupeBytesPerNode, ClusterLimits.MaxDedupeEntriesPerNode, true, () => 0);
            int worst = 0;
            for (ulong i = 1; i <= 1_000_000; i++)
            {
                l3.Admit(i);
                l3.Complete(i, Done(i), 40);
                if (i % 1000 == 0)
                {
                    worst = Math.Max(worst, l3.Count);
                    l3.Ack(i);
                }
            }
            Assert.LessOrEqual(worst, 1001);
            Assert.LessOrEqual(l3.AgeQueueLength, 3 * ClusterLimits.MaxDedupeEntriesPerNode);
        }

        [Test]
        public void ConcurrentAdmitsOfTheSameIds_GiveExactlyOneNew_PerId()
        {
            RequestLedger l = Make(entries: 100_000, bytes: 1L << 30, tombs: 100_000);
            const int ids = 20_000;
            var news = new int[ids + 1];
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                var th = new Thread(() =>
                {
                    for (int i = 1; i <= ids; i++)
                        if (l.Admit((ulong)i).Kind == AdmitKind.New)
                            Interlocked.Increment(ref news[i]);
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000));
            for (int i = 1; i <= ids; i++)
                Assert.AreEqual(1, news[i], "id " + i + " must be New exactly once however many threads ask");
            Assert.AreEqual(ids, l.Count);
        }
    }
}
