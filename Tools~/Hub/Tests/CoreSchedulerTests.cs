using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// The queues of the database service: one in-order lane per character of one link, parallel across lanes, a barrier for a trade, per-link bounded fair queues with priority classes and aging, a gate that holds a link's requests until its report is in,
    /// and the hand-back of everything that has not started when a link closes.
    /// </summary>
    [TestFixture]
    public class CoreSchedulerTests
    {
        private UnitHub hub;
        private long now;
        private WorkScheduler sched;

        [SetUp]
        public void SetUp()
        {
            hub = UnitHub.Create(c => c.RequireProvenDeath = false);
            Interlocked.Exchange(ref now, 1_000);
            sched = new WorkScheduler(2_000, () => Interlocked.Read(ref now));
        }

        [TearDown]
        public void TearDown()
        {
            sched.Stop();
            hub.Dispose();
        }

        private NodeSession Node(string id = "city-1", bool gate = true) => FakeNodes.Connect(hub, id, NodeRole.City, openGate: gate);

        private WorkItem Item(NodeSession s, int cls, params string[] lanes) => new WorkItem
        {
            Session = s, System = _ => { }, ArrivedMs = Interlocked.Read(ref now), DeadlineMs = long.MaxValue / 4, Class = cls, Lanes = lanes,
        };

        [Test]
        public void ARequestsOfOneLane_RunOneAtATime_InArrivalOrder()
        {
            NodeSession s = Node();
            var items = Enumerable.Range(0, 5).Select(_ => Item(s, 1, "c1")).ToList();
            foreach (WorkItem i in items)
                Assert.IsTrue(sched.Enqueue(i));
            WorkItem taken = sched.Take(0);
            Assert.AreSame(items[0], taken);
            Assert.IsNull(sched.Take(0), "the lane is busy: nothing else of the character may start");
            for (int n = 1; n < 5; n++)
            {
                sched.Finish(taken);
                taken = sched.Take(0);
                Assert.AreSame(items[n], taken, "arrival order");
                Assert.IsNull(sched.Take(0));
            }
            sched.Finish(taken);
            Assert.AreEqual(0, sched.Queued);
        }

        [Test]
        public void DifferentLanes_AndItemsWithoutALane_RunInParallel()
        {
            NodeSession s = Node();
            WorkItem a = Item(s, 1, "a"), b = Item(s, 1, "b"), c = Item(s, 1, "c"), n1 = Item(s, 3), n2 = Item(s, 3);
            foreach (WorkItem i in new[] { a, b, c, n1, n2 })
                sched.Enqueue(i);
            var taken = new HashSet<WorkItem>();
            for (int i = 0; i < 5; i++)
                taken.Add(sched.Take(0));
            Assert.AreEqual(5, taken.Count, "all five run at once, none waits for another");
            Assert.IsNull(sched.Take(0));
        }

        [Test]
        public void ABarrier_WaitsForTheHeadOfEveryLane_BlocksThemWhileItRuns_AndReleasesThem()
        {
            NodeSession s = Node();
            WorkItem a1 = Item(s, 1, "a"), trade = Item(s, 1, "a", "b"), a2 = Item(s, 1, "a"), b1 = Item(s, 1, "b");
            sched.Enqueue(a1);
            Assert.AreSame(a1, sched.Take(0));
            sched.Enqueue(trade);
            sched.Enqueue(a2);
            sched.Enqueue(b1);
            Assert.IsNull(sched.Take(0), "lane a is busy with a1, lane b has the trade at its head: b1 must not overtake the trade");
            sched.Finish(a1);
            WorkItem t = sched.Take(0);
            Assert.AreSame(trade, t, "both lanes are free and the trade is at the head of both");
            Assert.IsNull(sched.Take(0), "while the trade runs neither character may do anything else");
            sched.Finish(trade);
            var next = new HashSet<WorkItem> { sched.Take(0), sched.Take(0) };
            Assert.IsTrue(next.SetEquals(new[] { a2, b1 }), "both continue in parallel after the trade");
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void ABarrierStorm_NeverDeadlocks_NeverOverlapsInALane_AndKeepsEveryLanesOrder(int seed)
        {
            var rnd = new Random(seed);
            const int total = 4000;
            string[] lanes = Enumerable.Range(0, 6).Select(i => "c" + i).ToArray();
            NodeSession s = Node("city-" + seed);
            var running = lanes.ToDictionary(l => l, l => 0);
            var started = lanes.ToDictionary(l => l, l => new List<ulong>());
            var check = new object();
            int violations = 0, done = 0, parallelPeak = 0, inFlight = 0;
            var workers = new List<Thread>();
            for (int w = 0; w < 6; w++)
            {
                var th = new Thread(() =>
                {
                    var local = new Random(seed * 31 + Thread.CurrentThread.ManagedThreadId);
                    while (Volatile.Read(ref done) < total)
                    {
                        WorkItem it = sched.Take(20);
                        if (it == null)
                            continue;
                        lock (check)
                        {
                            inFlight++;
                            parallelPeak = Math.Max(parallelPeak, inFlight);
                            foreach (string l in it.Lanes)
                            {
                                if (++running[l] != 1)
                                    violations++;
                                List<ulong> order = started[l];
                                if (order.Count > 0 && order[order.Count - 1] >= it.RequestId)
                                    violations++;
                                order.Add(it.RequestId);
                            }
                        }
                        if (local.Next(4) == 0)
                            Thread.Yield();
                        lock (check)
                        {
                            inFlight--;
                            foreach (string l in it.Lanes)
                                running[l]--;
                        }
                        sched.Finish(it);
                        Interlocked.Increment(ref done);
                    }
                }) { IsBackground = true };
                workers.Add(th);
                th.Start();
            }
            for (int i = 1; i <= total; i++)
            {
                int kind = rnd.Next(100);
                string[] chosen;
                if (kind < 60)
                    chosen = new[] { lanes[rnd.Next(lanes.Length)] };
                else if (kind < 85)
                    chosen = lanes.OrderBy(_ => rnd.Next()).Take(2 + rnd.Next(3)).OrderBy(l => l, StringComparer.Ordinal).ToArray();
                else
                    chosen = new string[0];
                WorkItem it = Item(s, rnd.Next(4), chosen);
                it.RequestId = (ulong)i;
                Assert.IsTrue(sched.Enqueue(it));
                if (i % 200 == 0)
                    Thread.Sleep(1);
            }
            Assert.IsTrue(Wait.Until(() => Volatile.Read(ref done) >= total, 60_000), "every item must finish: a deadlock leaves " + (total - done) + " behind");
            foreach (Thread th in workers)
                Assert.IsTrue(th.Join(10_000));
            Assert.AreEqual(0, violations, "no two items overlapped in a lane and every lane ran in the order of arrival");
            Assert.AreEqual(0, sched.Queued);
            Assert.GreaterOrEqual(parallelPeak, 2, "characters do run in parallel");
        }

        [Test]
        public void ALinkWhoseGateIsClosed_HasNothingTaken_UntilItOpens()
        {
            NodeSession held = Node("city-1", gate: false);
            NodeSession open = Node("city-2", gate: true);
            WorkItem h = Item(held, 0, "x"), o = Item(open, 3, "y");
            sched.Enqueue(h);
            sched.Enqueue(o);
            Assert.AreSame(o, sched.Take(0), "only the link whose report is in is served, however low its class");
            Assert.IsNull(sched.Take(0));
            hub.Core.Database.OpenGate(held, false);
            Assert.AreSame(h, sched.Take(0));
        }

        [Test]
        public void LinksAreServedRoundRobin_ANodeThatFloodsCannotStarveAnother()
        {
            NodeSession flood = Node("city-1"), quiet = Node("city-2");
            for (int i = 0; i < 200; i++)
                sched.Enqueue(Item(flood, 1));
            for (int i = 0; i < 3; i++)
                sched.Enqueue(Item(quiet, 1));
            var order = new List<string>();
            for (int i = 0; i < 6; i++)
            {
                WorkItem it = sched.Take(0);
                order.Add(it.Session.NodeId);
                sched.Finish(it);
            }
            Assert.AreEqual(3, order.Count(n => n == "city-2"), "the quiet link gets every other turn: " + string.Join(",", order));
        }

        [Test]
        public void PriorityClasses_AreServedInOrder_AndAWaitingItemAgesUpward()
        {
            NodeSession s = Node();
            WorkItem report = Item(s, 3), login = Item(s, 2), save = Item(s, 1), renew = Item(s, 0);
            foreach (WorkItem i in new[] { report, login, save, renew })
                sched.Enqueue(i);
            Assert.AreSame(renew, sched.Take(0), "renew, accept, abort first");
            Assert.AreSame(save, sched.Take(0));
            Assert.AreSame(login, sched.Take(0));
            Assert.AreSame(report, sched.Take(0));

            // aging: a class 3 item that waited three aging steps (2 s each) competes as class 0 and, being older, goes first
            WorkItem old = Item(s, 3);
            sched.Enqueue(old);
            Interlocked.Add(ref now, 6_001);
            WorkItem fresh = Item(s, 0);
            sched.Enqueue(fresh);
            Assert.AreSame(old, sched.Take(0), "nothing starves");
            Assert.AreSame(fresh, sched.Take(0));
            // and before it has aged enough, class wins
            WorkItem old2 = Item(s, 3);
            sched.Enqueue(old2);
            Interlocked.Add(ref now, 1_999);
            WorkItem fresh2 = Item(s, 0);
            sched.Enqueue(fresh2);
            Assert.AreSame(fresh2, sched.Take(0));
            Assert.AreSame(old2, sched.Take(0));
        }

        [Test]
        public void DiscardQueued_HandsBackEverythingThatHasNotStarted_AndLeavesTheRunningItemToFinish()
        {
            NodeSession s = Node();
            WorkItem running = Item(s, 1, "a"), q1 = Item(s, 1, "a"), q2 = Item(s, 1, "a"), other = Item(s, 1, "b"), trade = Item(s, 1, "a", "b"), free = Item(s, 3);
            sched.Enqueue(running);
            Assert.AreSame(running, sched.Take(0));
            foreach (WorkItem i in new[] { q1, q2, other, trade, free })
                sched.Enqueue(i);
            List<WorkItem> back = sched.DiscardQueued(s);
            CollectionAssert.AreEquivalent(new[] { q1, q2, other, trade, free }, back, "each exactly once, the running one is not among them");
            Assert.AreEqual(0, sched.Queued);
            Assert.IsFalse(sched.Enqueue(Item(s, 1, "c")), "a closed link queues nothing");
            Assert.IsNull(sched.Take(0));
            sched.Finish(running);
            Assert.AreEqual(0, sched.TrackedState, "nothing left behind once the running item is done");
        }

        [Test]
        public void DiscardQueued_FreesTheLanesAnUnstartedBarrierHad()
        {
            NodeSession s = Node();
            WorkItem trade = Item(s, 1, "a", "b");
            sched.Enqueue(trade); // both lanes idle: it takes them at once and waits to be picked
            List<WorkItem> back = sched.DiscardQueued(s);
            CollectionAssert.AreEqual(new[] { trade }, back);
            Assert.AreEqual(0, sched.TrackedState);
            NodeSession other = Node("city-2");
            Assert.IsTrue(sched.Enqueue(Item(other, 1, "a")), "another link's lane of the same name is unaffected");
            Assert.IsNotNull(sched.Take(0));
        }

        [Test]
        public void ANodeThatInventsAMillionLaneKeys_LeavesNothingBehind()
        {
            NodeSession s = Node();
            for (int i = 0; i < 1_000_000; i++)
            {
                Assert.IsTrue(sched.Enqueue(Item(s, 1, "k" + i)));
                WorkItem it = sched.Take(0);
                Assert.IsNotNull(it);
                sched.Finish(it);
            }
            Assert.AreEqual(0, sched.Queued);
            Assert.LessOrEqual(sched.TrackedState, 1, "one link queue at most: no lane of an invented character stays");
        }

        [Test]
        public void ANodeThatQueuesManyRequestsForOneCharacter_DrainsCleanly_WhenItsLinkCloses()
        {
            // the scheduler itself does not refuse (the service's per-link bound does, tested in CoreRpcTests); here: the structure stays correct and drains
            NodeSession s = Node();
            for (int i = 0; i < 100_000; i++)
                sched.Enqueue(Item(s, 1, "one"));
            Assert.AreEqual(100_000, sched.Queued);
            List<WorkItem> back = sched.DiscardQueued(s);
            Assert.AreEqual(100_000, back.Count);
            Assert.AreEqual(0, sched.TrackedState);
        }

        [Test]
        public void ABlockedTake_WakesWhenAnItemArrives_AndStopReleasesIt()
        {
            NodeSession s = Node();
            WorkItem got = null;
            var t = new Thread(() => got = sched.Take(10_000)) { IsBackground = true };
            long t0 = Environment.TickCount64;
            t.Start();
            Thread.Sleep(50);
            sched.Enqueue(Item(s, 1));
            Assert.IsTrue(t.Join(5_000));
            Assert.IsNotNull(got);
            Assert.Less(Environment.TickCount64 - t0, 5_000);
            WorkItem none = new WorkItem();
            var t2 = new Thread(() => none = sched.Take(10_000)) { IsBackground = true };
            t2.Start();
            Thread.Sleep(50);
            sched.Stop();
            Assert.IsTrue(t2.Join(5_000), "Stop releases a blocked worker");
            Assert.IsNull(none);
            Assert.IsFalse(sched.Enqueue(Item(s, 1)));
        }
    }
}
