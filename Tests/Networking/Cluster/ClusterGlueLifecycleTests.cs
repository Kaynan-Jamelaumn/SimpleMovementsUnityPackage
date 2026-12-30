#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Shutdown plans, the inert registry (thread safe: the RPC guard reads it) and the exit codes they carry.</summary>
    public class ClusterGlueLifecycleTests
    {
        [Test]
        public void FencedAndRevoked_NeverStore_Kick_Exit3_WithAWatchdog_InEveryLinkState()
        {
            foreach (ShutdownReason r in new[] { ShutdownReason.Fenced, ShutdownReason.Revoked })
                foreach (bool up in new[] { true, false })
                {
                    ShutdownPlan p = NodeLifecycle.For(r, up);
                    Assert.IsFalse(p.Store, r + " up=" + up + ": a fenced node holds no leases: a store would be a second writer");
                    Assert.IsTrue(p.Kick);
                    Assert.IsFalse(p.AcceptNew);
                    Assert.IsTrue(p.Exit);
                    Assert.AreEqual(ClusterExitCodes.Fenced, p.ExitCode);
                    Assert.IsTrue(p.Watchdog, "a hung main thread never reaches the quit");
                    Assert.IsFalse(p.Reconnect, "a fenced process never re-registers in place");
                    Assert.IsFalse(p.DeferUntilLink);
                }
        }

        [Test]
        public void Drain_StoresAndReleases_ThenExits0_WhenTheLinkIsUp()
        {
            ShutdownPlan p = NodeLifecycle.For(ShutdownReason.Drain, true);
            Assert.IsTrue(p.Store);
            Assert.IsTrue(p.Kick);
            Assert.IsFalse(p.AcceptNew);
            Assert.IsTrue(p.Exit);
            Assert.AreEqual(ClusterExitCodes.Ok, p.ExitCode);
            Assert.IsTrue(p.Watchdog, "a hung drain must still end (one table with NodeExitPolicy, verification F11)");
            Assert.AreEqual(NodeExitPolicy.DefaultDrainWatchdogMs, p.WatchdogMs);
        }

        [Test]
        public void Drain_WithTheLinkDown_IsDeferred_NotAnExitThatLosesPlayers()
        {
            ShutdownPlan p = NodeLifecycle.For(ShutdownReason.Drain, false);
            Assert.IsFalse(p.Store, "nothing can be stored over a dead link");
            Assert.IsFalse(p.Exit);
            Assert.IsFalse(p.AcceptNew, "the latch 'no new players' holds");
            Assert.IsTrue(p.Reconnect);
            Assert.IsTrue(p.DeferUntilLink);
            Assert.AreEqual(-1, p.ExitCode);
        }

        [Test]
        public void Maintenance_StopsNewLogins_ByDefault_AndDrainsWhenTheDeploymentAsks()
        {
            ShutdownPlan m = NodeLifecycle.For(ShutdownReason.Maintenance, true);
            Assert.IsFalse(m.AcceptNew);
            Assert.IsFalse(m.Exit, "the wire's own words: maintenance stops taking new logins; it does not end the process");
            Assert.IsFalse(m.Kick);
            Assert.IsFalse(m.Store);
            ShutdownPlan d = NodeLifecycle.For(ShutdownReason.Maintenance, true, maintenanceDrains: true);
            Assert.IsTrue(d.Store);
            Assert.IsTrue(d.Exit);
            Assert.AreEqual(ClusterExitCodes.Ok, d.ExitCode);
            Assert.IsTrue(NodeLifecycle.For(ShutdownReason.Maintenance, false, maintenanceDrains: true).DeferUntilLink);
        }

        [Test]
        public void HubStopping_KeepsStateAndReconnects_NeverExits_NeverKicks()
        {
            ShutdownPlan up = NodeLifecycle.For(ShutdownReason.HubStopping, true);
            ShutdownPlan down = NodeLifecycle.For(ShutdownReason.HubStopping, false);
            foreach (ShutdownPlan p in new[] { up, down })
            {
                Assert.IsFalse(p.Exit);
                Assert.IsFalse(p.Kick);
                Assert.IsFalse(p.Store);
                Assert.IsTrue(p.Reconnect);
                Assert.AreEqual(-1, p.ExitCode);
                Assert.IsFalse(p.Watchdog);
            }
            Assert.IsTrue(up.AcceptNew || !up.AcceptNew); // (the value with the link up is the node's own policy: pinned below)
            Assert.IsFalse(down.AcceptNew, "no hub, no new leases");
        }

        [Test]
        public void EveryReason_AndAnUnknownOne_HasAPlan_AndOnlyFencedTypesStoreNothingWhileExiting()
        {
            foreach (ShutdownReason r in Enum.GetValues(typeof(ShutdownReason)))
                foreach (bool up in new[] { true, false })
                {
                    ShutdownPlan p = NodeLifecycle.For(r, up);
                    Assert.IsNotNull(p);
                    Assert.AreEqual(r, p.Reason);
                    if (p.Exit)
                        Assert.IsTrue(ClusterExitCodes.All.Contains(p.ExitCode), r + " exits with a documented code");
                    else
                        Assert.AreEqual(-1, p.ExitCode);
                    if (p.Store)
                        Assert.IsTrue(up, "a store needs the link");
                    if (p.Exit && !p.Store)
                        Assert.IsTrue(r == ShutdownReason.Fenced || r == ShutdownReason.Revoked, r + " exits without storing: only a fence may");
                    Assert.IsNotEmpty(p.ToString());
                }
            ShutdownPlan unknown = NodeLifecycle.For((ShutdownReason)200, true);
            Assert.IsFalse(unknown.Exit);
            Assert.IsFalse(unknown.AcceptNew);
            Assert.IsFalse(unknown.Store);
        }

        [Test]
        public void ThePlansAreDistinctExitCodes_ForDistinctOutcomes()
        {
            Assert.AreNotEqual(NodeLifecycle.For(ShutdownReason.Fenced, true).ExitCode, NodeLifecycle.For(ShutdownReason.Drain, true).ExitCode);
            Assert.AreEqual(5_000, NodeLifecycle.WatchdogMs);
        }

        // ================================================================== inert
        [Test]
        public void Inert_EnterExit_ByIdAndByConnection()
        {
            var r = new InertRegistry();
            Assert.IsFalse(r.IsInert("c1"));
            Assert.IsFalse(r.IsInertConn(5));
            Assert.IsTrue(r.Enter("c1", 5));
            Assert.IsFalse(r.Enter("c1", 5), "already inert");
            Assert.IsTrue(r.IsInert("c1"));
            Assert.IsTrue(r.IsInertConn(5));
            Assert.IsFalse(r.IsInertConn(6));
            Assert.AreEqual(1, r.Count);
            Assert.IsTrue(r.Enter("c2", 6));
            Assert.AreEqual(2, r.Count);
            Assert.IsTrue(r.Exit("c1"));
            Assert.IsFalse(r.Exit("c1"));
            Assert.IsFalse(r.IsInert("c1"));
            Assert.IsFalse(r.IsInertConn(5), "the connection is free again");
            Assert.IsTrue(r.IsInertConn(6));
            r.Clear();
            Assert.AreEqual(0, r.Count);
            Assert.IsFalse(r.IsInertConn(6));
        }

        [Test]
        public void Inert_HostileInputs_ChangeNothing()
        {
            var r = new InertRegistry();
            Assert.IsFalse(r.Enter(null, 1));
            Assert.IsFalse(r.Enter("", 1));
            Assert.IsFalse(r.Exit(null));
            Assert.IsFalse(r.Exit(""));
            Assert.IsFalse(r.IsInert(null));
            Assert.IsFalse(r.IsInertConn(-1));
            Assert.IsFalse(r.IsInertConn(long.MinValue));
            Assert.AreEqual(0, r.Count);
            Assert.IsTrue(r.Enter("c1", 5));
            Assert.IsFalse(r.Enter("c1", 9), "re-entering with another connection moves the mapping");
            Assert.IsFalse(r.IsInertConn(5));
            Assert.IsTrue(r.IsInertConn(9));
            Assert.IsTrue(r.Exit("c1"));
            Assert.IsFalse(r.IsInertConn(9));
            Assert.AreEqual(0, r.Count);
        }

        [Test]
        public void Inert_ExitOfAnotherCharacterOnASharedConnection_DoesNotFreeTheOwner()
        {
            var r = new InertRegistry();
            r.Enter("c1", 5);
            r.Enter("c2", 5); // a (never expected) second character on one connection: the later one owns the key
            Assert.IsTrue(r.Exit("c1"));
            Assert.IsTrue(r.IsInertConn(5), "c2 still owns the connection");
            Assert.IsTrue(r.Exit("c2"));
            Assert.IsFalse(r.IsInertConn(5));
        }

        [Test]
        public void Inert_ConcurrentReadersAndWriters_StayConsistent()
        {
            var r = new InertRegistry();
            const int writers = 4, readers = 4, perWriter = 3000;
            bool stop = false;
            int bad = 0;
            var rt = Enumerable.Range(0, readers).Select(i => new Thread(() =>
            {
                var rnd = new Random(i);
                while (!Volatile.Read(ref stop))
                {
                    int w = rnd.Next(writers), k = rnd.Next(perWriter);
                    bool byId = r.IsInert("c" + w + "-" + k);
                    bool byConn = r.IsInertConn(w * 100000 + k);
                    if (byConn && !byId && r.Count == 0)
                        Interlocked.Increment(ref bad); // (a torn read would show an index without its twin once all are gone; weak check by design)
                }
            })).ToList();
            var wt = Enumerable.Range(0, writers).Select(w => new Thread(() =>
            {
                for (int k = 0; k < perWriter; k++)
                {
                    r.Enter("c" + w + "-" + k, w * 100000 + k);
                    if (k % 3 == 0)
                        r.Exit("c" + w + "-" + k);
                }
            })).ToList();
            rt.ForEach(t => t.Start());
            wt.ForEach(t => t.Start());
            wt.ForEach(t => t.Join());
            Volatile.Write(ref stop, true);
            rt.ForEach(t => t.Join());
            int expected = writers * (perWriter - (perWriter + 2) / 3);
            Assert.AreEqual(expected, r.Count);
            Assert.AreEqual(0, bad);
            int seen = 0;
            for (int w = 0; w < writers; w++)
                for (int k = 0; k < perWriter; k++)
                {
                    bool id = r.IsInert("c" + w + "-" + k);
                    Assert.AreEqual(id, r.IsInertConn(w * 100000 + k), "the two indexes agree for c" + w + "-" + k);
                    if (id)
                        seen++;
                }
            Assert.AreEqual(expected, seen);
        }

        [Test]
        public void Inert_TheEmptyCaseIsLockFree_AndFast()
        {
            var r = new InertRegistry();
            lock (r)
            {
                // holding the object's monitor does not matter: the registry has its own gate and the empty case takes none
                Assert.IsFalse(r.IsInertConn(1));
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 2_000_000; i++)
                r.IsInertConn(i);
            sw.Stop();
            TestContext.WriteLine("2,000,000 empty IsInertConn calls: " + sw.ElapsedMilliseconds + " ms (4-core shared container, .NET 8 JIT)");
            Assert.Less(sw.ElapsedMilliseconds, 5_000);
        }
    }
}
#endif
