#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// What the adversarial review of the node side (Networking/Core/Cluster/Node) found, one test per finding, each written to FAIL on the code as it was before the fix (the mutation checks put the old code back and show it):
    /// the order of the link-up event and the Live state, the snapshot of the first node report, the race between a new request and a terminated machine, the split of the terminate step, the send queue the node needs, plus hostile and concurrent use
    /// of the pieces that the other files test one thread at a time (the gateway under concurrency, a handler that disposes the agent, blocked callers released by a fence or a dispose, the run events of a dungeon node).
    /// </summary>
    [TestFixture]
    public class ClusterNodeAuditTests
    {
        private NodeHubRig rig;
        private readonly List<NodeAgent> agents = new List<NodeAgent>();

        [SetUp]
        public void SetUp()
        {
            rig = new NodeHubRig();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (NodeAgent a in agents)
                a.Dispose();
            agents.Clear();
            rig.Dispose();
        }

        private NodeAgent Start(NodeCredentials creds, Action<NodeOptions> tune = null, bool wait = true)
        {
            NodeAgent a = rig.StartAgent(creds, tune, null, wait);
            agents.Add(a);
            return a;
        }

        private static bool PumpUntil(NodeAgent a, Func<bool> condition, int ms = 10_000)
        {
            long end = MonotonicClock.NowMs() + ms;
            while (MonotonicClock.NowMs() < end)
            {
                a.Pump();
                if (condition())
                    return true;
                Thread.Sleep(2);
            }
            a.Pump();
            return condition();
        }

        private bool Hub<T>(Func<T, bool> match, int count = 1) where T : ClusterMessage => NodeKit.WaitFor(() => rig.ReceivedOf<T>().Count(match) >= count);

        // ================================================================== F1: Live is published after the link-up event is queued
        /// <summary>A gauge that tells the test what the agent looked like at the very moment the link-up gauge was set (on the link thread).</summary>
        private sealed class LinkUpSpy : IMetrics
        {
            private readonly NodeTestMetrics inner = new NodeTestMetrics();
            public volatile NodeAgent Agent;
            public readonly ConcurrentQueue<string> Seen = new ConcurrentQueue<string>();

            private sealed class SpyGauge : IGauge
            {
                private readonly LinkUpSpy owner;
                private readonly IGauge real;

                public SpyGauge(LinkUpSpy owner, IGauge real)
                {
                    this.owner = owner;
                    this.real = real;
                }

                public void Set(double value)
                {
                    real.Set(value);
                    if (value == 1)
                    {
                        NodeAgent a = owner.Agent;
                        owner.Seen.Enqueue(a == null ? "no agent" : a.Hub.EventCount + " events queued, state " + a.State);
                    }
                }

                public void Add(double delta) => real.Add(delta);
            }

            public ICounter Counter(string name, string help = "") => inner.Counter(name, help);

            public IGauge Gauge(string name, string help = "")
            {
                IGauge g = inner.Gauge(name, help);
                return name == "sm_node_hub_link_up" ? new SpyGauge(this, g) : g;
            }

            public IHistogram Histogram(string name, string help = "", double[] bounds = null) => inner.Histogram(name, help, bounds);
        }

        [Test]
        public void TheLinkUpEvent_IsQueuedBeforeTheNodeIsLive_SoWhoeverSeesLiveAndPumpsHearsIt()
        {
            var spy = new LinkUpSpy();
            var a = new NodeAgent(rig.NodeOptionsFor(rig.City1(), o => o.Metrics = spy));
            agents.Add(a);
            spy.Agent = a;
            var changes = new List<NodeLinkChange>();
            a.LinkChanged += changes.Add;
            a.Start();
            Assert.IsTrue(a.WaitForWelcome(10_000));
            Assert.IsTrue(NodeKit.WaitFor(() => !spy.Seen.IsEmpty), "the link-up gauge was set");
            Assert.IsTrue(spy.Seen.TryPeek(out string atTheMoment));
            Assert.AreEqual("1 events queued, state Live", atTheMoment, "the state is Live and the link-up event was already waiting for the pump when the node became live");
            a.Pump();
            Assert.AreEqual(1, changes.Count(c => c.Up && c.First), "the first Pump after WaitForWelcome raises LinkChanged(up, first)");
        }

        // ================================================================== F3: the first node report is not empty
        [Test]
        public void Start_AsksTheSnapshotProviderOnceOnTheCallersThread_SoTheFirstNodeReportAlreadySaysWhatTheNodeHolds()
        {
            var o = rig.NodeOptionsFor(rig.City1());
            var a = new NodeAgent(o);
            agents.Add(a);
            var threads = new ConcurrentQueue<int>();
            string c1 = Ids.New(), c2 = Ids.New();
            a.SnapshotProvider = () =>
            {
                threads.Enqueue(Thread.CurrentThread.ManagedThreadId);
                return new NodeSnapshot(new[] { new LinkSessionInfo(1, c1, LinkSessionState.Active, 3), new LinkSessionInfo(2, c2, LinkSessionState.Active, 9) }, null, new LinkCapacity(16, 0), new NodeLoad(2, 0, 0, 0));
            };
            a.Start();   // (no Pump is ever called in this test)
            Assert.AreEqual(1, threads.Count, "asked once, by Start");
            Assert.IsTrue(threads.TryPeek(out int t) && t == Thread.CurrentThread.ManagedThreadId, "on the thread that called Start, never on the link thread");
            Assert.IsTrue(a.WaitForWelcome(10_000));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.CountReceived<LinkNodeReport>() >= 1));
            LinkNodeReport report = rig.ReceivedOf<LinkNodeReport>().First();
            CollectionAssert.AreEquivalent(new[] { c1, c2 }, report.Sessions.Select(s => s.CharacterId).ToArray(), "a game server that restored its players before it connected does not report an empty node");
            Assert.AreEqual(16u, report.Capacity.MaxPlayers);
            Assert.AreEqual(1, threads.Count, "the link thread never asked the application");
        }

        [Test]
        public void Start_WithAProviderThatThrows_StillStarts_TheFirstReportIsEmpty_NothingIsHeld()
        {
            var a = new NodeAgent(rig.NodeOptionsFor(rig.City1()));
            agents.Add(a);
            a.SnapshotProvider = () => throw new InvalidOperationException("boom");
            Assert.DoesNotThrow(() => a.Start());
            Assert.IsTrue(a.WaitForWelcome(10_000));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.CountReceived<LinkNodeReport>() >= 1));
            Assert.AreEqual(0, rig.ReceivedOf<LinkNodeReport>().First().Sessions.Count);
        }

        // ================================================================== F2: a request that races the end of the machine
        [Test]
        [Timeout(120_000)]
        public void ARequestThatRacesTheEndOfTheMachine_NeverStaysQueuedForNobody_EveryCallerIsReleased()
        {
            var rng = new Random(20260427);
            int lost = 0;
            string first = "";
            RpcBody body = new RpcRenewLease(new LinkToken(new string('a', 32), "city", 3));
            for (int iteration = 0; iteration < 600; iteration++)
            {
                var r = new RpcRig(o =>
                {
                    o.MaxQueuedCalls = 100_000_000;
                    o.MaxQueuedCallBytes = 1L << 40;
                }, attach: false);
                var calls = new ConcurrentBag<RpcCall>();
                var go = new ManualResetEventSlim(false);
                int stop = 0;
                var workers = new List<Thread>();
                for (int w = 0; w < 3; w++)
                {
                    var t = new Thread(() =>
                    {
                        go.Wait();
                        while (Volatile.Read(ref stop) == 0)
                            calls.Add(r.Client.Begin(body, 60_000));
                    }) { IsBackground = true };
                    workers.Add(t);
                    t.Start();
                }
                go.Set();
                Thread.SpinWait(rng.Next(50, 30_000));
                r.Client.Terminate();
                Interlocked.Exchange(ref stop, 1);
                foreach (Thread t in workers)
                    Assert.IsTrue(t.Join(10_000), "a worker is stuck");
                int pending = calls.Count(c => !c.IsDone);
                if (pending > 0 || r.Client.QueuedCount != 0)
                {
                    lost++;
                    if (first.Length == 0)
                        first = "iteration " + iteration + ": " + pending + " request(s) never ended, " + r.Client.QueuedCount + " counted as queued";
                }
            }
            Assert.AreEqual(0, lost, "after Terminate no request may stay queued for nobody (its caller would wait out its whole budget): " + first);
        }

        [Test]
        public void StopAccepting_ReleasesTheQueueFromAnyThread_TheInFlightTableStaysTheLinkThreadsUntilTerminate()
        {
            var r = new RpcRig();
            RpcCall inFlight = r.Begin(r.SaveBody());
            r.Tick();
            Assert.AreEqual(1, r.Client.InFlightCount);
            r.Link.Room = (p, b) => false;     // no room on the link: the next one waits in the queue
            RpcCall queued = r.Begin(r.RenewBody());
            r.Tick();
            Assert.IsFalse(queued.IsDone);
            Assert.AreEqual(1, r.Client.QueuedCount);
            r.Client.StopAccepting();
            Assert.IsTrue(queued.IsDone, "the caller of a queued request wakes up at once");
            Assert.AreEqual(RpcCallEnd.NeverSent, queued.Result.End);
            Assert.AreEqual(RpcNeverSent.Terminated, queued.Result.NeverSent);
            Assert.AreEqual(0, r.Client.QueuedCount);
            Assert.IsFalse(inFlight.IsDone, "what was sent belongs to the link thread: it is ended there");
            Assert.IsTrue(r.Client.IsTerminated);
            RpcCall late = r.Begin(r.RenewBody());
            Assert.IsTrue(late.IsDone);
            Assert.AreEqual(RpcNeverSent.Terminated, late.Result.NeverSent, "nothing is accepted any more");
            r.Client.Terminate();
            Assert.IsTrue(inFlight.IsDone);
            Assert.AreEqual(RpcCallEnd.Unknown, inFlight.Result.End, "it was sent: nothing proves whether it ran");
            Assert.AreEqual(0, r.Client.InFlightCount);
            r.Client.Terminate();   // idempotent
            r.Client.StopAccepting();
        }

        // ================================================================== blocked callers are released by the end of the node, whichever way it ends
        /// <summary>A save made on a DEDICATED thread (the real callers are the session executor's threads: a pool that blocks two dozen of its threads would only add them slowly and hide what the test looks at).</summary>
        private Task<Exception> BlockedSave(NodeAgent a, NodeHubRig.Leased l)
        {
            return Task.Factory.StartNew(() =>
            {
                try
                {
                    a.Database.Save(l.Token, l.Version, NodeKit.Set(Ids.New(), "inventory", "x"), 0, 0);
                    return (Exception)null;
                }
                catch (Exception e)
                {
                    return e;
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ACallerBlockedOnAnUnansweredSave_IsReleasedAtOnceByAFenceOrADispose_NotAfterItsBudget(bool fence)
        {
            rig.Script = r => r.Request.Op == RpcOp.Save ? HubFault.Of(HubFaultKind.Hold, 120_000) : HubFault.None;
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.WriteCallBudgetMs = 90_000;
                o.OrphanTtlMs = 90_000;
            });
            NodeHubRig.Leased l = rig.Lease(a);
            Task<Exception> blocked = BlockedSave(a, l);
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkRequest>().Any(q => q.Op == RpcOp.Save)), "the save reached the hub and is held there");
            Assert.IsFalse(blocked.IsCompleted);
            long t0 = MonotonicClock.NowMs();
            if (fence)
            {
                rig.SendShutdown("city-1", ShutdownReason.Fenced);
                Assert.IsTrue(PumpUntil(a, () => a.State == NodeState.Fenced));
            }
            else
                a.Dispose();
            Assert.IsTrue(blocked.Wait(8000), "the blocked caller is released by the end of the node, not after its 90 s budget");
            Assert.Less(MonotonicClock.NowMs() - t0, 8000);
            Assert.IsInstanceOf<DbUnavailableException>(blocked.Result);
            Assert.IsTrue(((DbUnavailableException)blocked.Result).OutcomeUnknown, "it was sent: the session layer must read before it believes anything");
        }

        [Test]
        public void ManyCallersBlockedAtOnce_AreAllReleasedByAFence_AndTheTablesAreEmptyAfterwards()
        {
            rig.Script = r => r.Request.Op == RpcOp.Save ? HubFault.Of(HubFaultKind.Hold, 120_000) : HubFault.None;
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.WriteCallBudgetMs = 90_000;
                o.OrphanTtlMs = 90_000;
            });
            var leased = new List<NodeHubRig.Leased>();
            for (int i = 0; i < 24; i++)
                leased.Add(rig.Lease(a));
            var tasks = leased.Select(l => BlockedSave(a, l)).ToList();
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkRequest>().Count(q => q.Op == RpcOp.Save) >= 24), "all the saves are held at the hub");
            rig.SendShutdown("city-1", ShutdownReason.Revoked);
            Assert.IsTrue(PumpUntil(a, () => a.State == NodeState.Fenced));
            Assert.IsTrue(Task.WaitAll(tasks.ToArray(), 8000), "every blocked caller was released");
            Assert.IsTrue(tasks.All(t => t.Result is DbUnavailableException));
            Assert.AreEqual(0, a.Rpc.InFlightCount);
            Assert.AreEqual(0, a.Rpc.QueuedCount);
            Assert.AreEqual(0, a.Rpc.QueuedBytes);
        }

        // ================================================================== a handler that disposes the agent
        [Test]
        public void AFencedHandlerThatDisposesTheAgent_IsSafe_TheOtherHandlersStillRun_AndThePumpKeepsWorking()
        {
            NodeAgent a = Start(rig.City1());
            int fenced = 0, terminal = 0, links = 0;
            a.Fenced += e =>
            {
                fenced++;
                a.Dispose();   // what a game server does when it is told to stop
            };
            a.Terminal += e => terminal++;
            a.LinkChanged += c => links++;
            rig.SendShutdown("city-1", ShutdownReason.Fenced);
            Assert.IsTrue(PumpUntil(a, () => fenced > 0 && terminal > 0, 15_000));
            Assert.AreEqual(1, fenced);
            Assert.AreEqual(1, terminal, "the next handler of the same event still runs");
            Assert.DoesNotThrow(() => a.Pump());
            Assert.DoesNotThrow(() => a.Pump());
            Assert.AreEqual(NodeState.Stopping, a.State, "a disposed agent is stopping");
            Assert.IsFalse(a.AcceptsNewPlayers(out LinkEnterReason why));
            Assert.AreEqual(LinkEnterReason.Failed, why);
            Assert.AreEqual(HubSendResult.Terminal, a.Hub.Send(new LinkClientClosed(1)));
        }

        // ================================================================== the options
        [Test]
        public void ASendQueueThatCannotHoldTwoLargestMessages_IsAConfigurationProblem_ItWouldStarveEveryBigSave()
        {
            NodeOptions o = rig.NodeOptionsFor(rig.City1());
            Assert.IsEmpty(o.Validate(), "the defaults are fine: " + string.Join("; ", o.Validate()));
            o.Transport.MaxSendQueueBytes = ClusterLimits.MaxMessageBytes;   // valid for the transport, but the node only sends while half of the queue is free
            List<string> problems = o.Validate();
            Assert.IsTrue(problems.Any(p => p.Contains("send queue")), string.Join("; ", problems));
            Assert.IsFalse(NodeAgent.TryCreate(o, out NodeAgent agent, out _));
            Assert.IsNull(agent);
            o.Transport.MaxSendQueueBytes = 2L * ClusterLimits.MaxMessageBytes;
            Assert.IsEmpty(o.Validate());
        }

        [TestCase("hub.example.com:7000", true, "hub.example.com", 7000)]
        [TestCase("10.0.0.1:1", true, "10.0.0.1", 1)]
        [TestCase("[::1]:7000", true, "::1", 7000)]
        [TestCase("  hub-1_a.example:65535 ", true, "hub-1_a.example", 65535)]
        [TestCase("", false, null, 0)]
        [TestCase("   ", false, null, 0)]
        [TestCase("host", false, null, 0)]
        [TestCase("host:", false, null, 0)]
        [TestCase(":80", false, null, 0)]
        [TestCase("host:0", false, null, 0)]
        [TestCase("host:65536", false, null, 0)]
        [TestCase("host:123456", false, null, 0)]
        [TestCase("host:-1", false, null, 0)]
        [TestCase("host:+1", false, null, 0)]
        [TestCase("host:8o", false, null, 0)]
        [TestCase("http://host:80", false, null, 0)]
        [TestCase("host/path:80", false, null, 0)]
        [TestCase("ho st:80", false, null, 0)]
        [TestCase("ho$t:80", false, null, 0)]
        [TestCase("host:80:90", false, null, 0)]
        [TestCase("::1:80", false, null, 0)]
        [TestCase("[::1]", false, null, 0)]
        [TestCase("[::1]:", false, null, 0)]
        [TestCase("[]:80", false, null, 0)]
        [TestCase("[::1]80", false, null, 0)]
        [TestCase("[::1:80", false, null, 0)]
        public void AHubEndpoint_IsHostColonPort_AnythingElseIsRefused_NeverGuessed(string text, bool ok, string host, int port)
        {
            Assert.AreEqual(ok, NodeEndpoint.TryParse(text, out NodeEndpoint e), text);
            if (ok)
            {
                Assert.AreEqual(host, e.Host);
                Assert.AreEqual(port, e.Port);
                Assert.IsTrue(NodeEndpoint.TryParse(e.ToString(), out NodeEndpoint again), "what it prints it reads again");
                Assert.AreEqual(e.Host, again.Host);
                Assert.AreEqual(e.Port, again.Port);
            }
            else
                Assert.IsNull(e);
        }

        [Test]
        public void AnEndpointConstructedWithNonsense_Throws_WithoutEchoingIt()
        {
            Assert.Throws<ArgumentException>(() => new NodeEndpoint("", 80));
            Assert.Throws<ArgumentException>(() => new NodeEndpoint("  ", 80));
            Assert.Throws<ArgumentException>(() => new NodeEndpoint("host", 0));
            Assert.Throws<ArgumentException>(() => new NodeEndpoint("host", 70000));
            var ex = Assert.Throws<ArgumentException>(() => new NodeEndpoint("secret-looking-host-name", -5));
            StringAssert.DoesNotContain("secret-looking-host-name", ex.Message);
        }

        [Test]
        public void SeveralHubEndpoints_AreTriedInTurn_ADeadOneDoesNotKeepTheNodeOut()
        {
            int dead;
            var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            probe.Start();
            dead = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();   // nobody listens there now
            var a = new NodeAgent(rig.NodeOptionsFor(rig.City1(), o =>
            {
                o.Hubs.Insert(0, new NodeEndpoint("127.0.0.1", dead));
                o.Transport.ConnectTimeoutMs = 500;
                o.Transport.ReconnectBaseMs = 5;
                o.Transport.ReconnectCapMs = 20;
            }));
            agents.Add(a);
            a.Start();
            Assert.IsTrue(a.WaitForWelcome(15_000), "the second endpoint was tried after the first failed");
            Assert.GreaterOrEqual(a.Hub.ConnectAttempts, 2);
        }

        [Test]
        public void ManyBusyAndMaintenanceAnswersInARow_AreNeverRefusals_TheNodeKeepsTryingUntilTheHubLetsItIn()
        {
            // a new process of a node id is told Busy for at least T_dead (50 s) while the hub proves its predecessor dead: only Version and Auth refusals count towards ending the process
            int calls = 0;
            rig.AdmitOverride = n => ++calls <= 9 ? NodeAdmission.Refuse(calls % 2 == 0 ? RejectReason.Busy : RejectReason.Maintenance) : null;
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.RefusalLimit = 3;
                o.Transport.ReconnectBaseMs = 2;
                o.Transport.ReconnectCapMs = 10;
            }, false);
            var terminals = new List<NodeTerminalEvent>();
            var rejections = new List<NodeRejection>();
            a.Terminal += terminals.Add;
            a.Rejected += rejections.Add;
            Assert.IsTrue(PumpUntil(a, () => a.State == NodeState.Live, 30_000), "it gets in once the hub lets it");
            Assert.IsEmpty(terminals, "Busy and Maintenance are never counted as refusals of the node");
            Assert.GreaterOrEqual(rejections.Count, 5, "the refusals were surfaced");
            Assert.IsTrue(rejections.All(r => r.Consecutive == 0), "and none of them counted");
            Assert.AreEqual(0, a.Hub.ConsecutiveRefusals);
        }

        [Test]
        public void AFloodOfJunkAtTheRelay_IsDroppedWithoutAllocatingPerMessage_AHostileClientCannotMakeTheNodeProduceGarbage()
        {
            NodeAgent a = Start(rig.City1());
            byte[] frame = new byte[16];
            for (int i = 0; i < 2000; i++)
                a.Gateway.OnClientFrame(900_000 + i, frame);   // warm up: the metric handle of this reason is made on first use
            long droppedBefore = a.Gateway.Dropped;
            long before = HostileKit.AllocatedBytesOfThread();
            if (before < 0)
                Assert.Ignore("this runtime cannot count the bytes a thread allocated (it runs on .NET 5 and later)");
            for (int i = 0; i < 50_000; i++)
                a.Gateway.OnClientFrame(900_000 + (i & 63), frame);   // connections nobody opened
            long allocated = HostileKit.AllocatedBytesOfThread() - before;
            Assert.AreEqual(50_000, a.Gateway.Dropped - droppedBefore, "every frame was dropped and counted");
            Assert.Less(allocated, 4096, "a dropped frame costs no allocation (it used to build the name of its metric each time): " + allocated + " bytes for 50,000 frames");
        }

        // ================================================================== the pump of an idle node costs the game nothing
        [Test]
        public void ThePumpOfAnIdleNode_AllocatesNothing_SoItAddsNoGarbageCollectionToAFrame()
        {
            NodeAgent a = Start(rig.City1());
            NodeHubRig.Leased l = rig.Lease(a);   // one tracked character: the frozen-players gauge has something to walk
            a.Gateway.OpenClient(1, "1.1.1.1", false);
            Assert.IsTrue(NodeKit.WaitFor(() => rig.CountReceived<LinkClientOpen>() >= 1));
            Assert.IsTrue(PumpUntil(a, () => a.Hub.EventCount == 0 && a.Gateway.PendingCount == 0));
            for (int i = 0; i < 2000; i++)
                a.Pump();   // warm up: the first calls compile and build what is built lazily
            int raised = 0;
            long before = HostileKit.AllocatedBytesOfThread();
            if (before < 0)
                Assert.Ignore("this runtime cannot count the bytes a thread allocated (it runs on .NET 5 and later)");
            Stopwatch watch = Stopwatch.StartNew();
            const int Calls = 50_000;
            for (int i = 0; i < Calls; i++)
                raised += a.Pump();
            watch.Stop();
            long allocated = HostileKit.AllocatedBytesOfThread() - before;
            TestContext.Out.WriteLine("PUMP: " + Calls + " idle calls, " + allocated + " bytes allocated, " + (watch.Elapsed.TotalMilliseconds * 1000.0 / Calls).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " microseconds per call (4-core shared container, .NET 8 JIT)");
            Assert.AreEqual(0, raised, "nothing was pending");
            Assert.LessOrEqual(allocated, 1024, "an idle Pump must not allocate (the game calls it every frame)");
        }

        /// <summary>A "random" source whose every byte is 0xFF: a full-jitter backoff then waits exactly its ceiling, so a test knows how long it has between two attempts (the handshake accepts any key bytes).</summary>
        private sealed class MaxRandom : IRandomSource
        {
            public void GetBytes(byte[] buffer)
            {
                for (int i = 0; i < buffer.Length; i++)
                    buffer[i] = 0xff;
            }
        }

        [Test]
        public void ASuccessfulConnection_ClearsTheRefusalCount_SoRefusalsOnTwoOccasionsDoNotAddUpToTheLimit()
        {
            // the hub refuses the node's authentication once (the operator's list names another serial), the operator fixes it, the node gets in; later the hub refuses it once more: the limit is two in a row, and the connection in between cleared the count
            string good = NodeKit.Allow;
            string bad = NodeKit.Allow.Replace("node city-1 role=city serial=1", "node city-1 role=city serial=9");
            Assert.AreNotEqual(good, bad);
            Assert.IsTrue(rig.AllowList.TryLoadText(bad, out _));
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.Random = new MaxRandom();   // every backoff waits its whole ceiling: the test has the time to correct the list between two attempts
                o.RefusalLimit = 2;
                o.Transport.ReconnectBaseMs = 300;
                o.Transport.ReconnectCapMs = 300;
            }, false);
            var terminals = new List<NodeTerminalEvent>();
            var rejections = new List<NodeRejection>();
            a.Terminal += terminals.Add;
            a.Rejected += rejections.Add;
            Assert.IsTrue(PumpUntil(a, () => rejections.Count >= 1, 10_000), "the first attempt is refused");
            Assert.AreEqual(ConnectOutcome.RejectedAuth, rejections[0].Outcome);
            Assert.AreEqual(1, rejections[0].Consecutive);
            Assert.IsTrue(rig.AllowList.TryLoadText(good, out _));   // the operator fixes the list
            Assert.IsTrue(PumpUntil(a, () => a.State == NodeState.Live, 10_000), "the next attempt gets in");
            Assert.AreEqual(0, a.Hub.ConsecutiveRefusals, "the connection cleared the count");
            // the link ends, and the hub's list is wrong again for one attempt
            rig.KillLiveLinks();
            Assert.IsTrue(rig.AllowList.TryLoadText(bad, out _));
            Assert.IsTrue(PumpUntil(a, () => rejections.Count >= 2, 10_000), "the next attempt is refused again");
            Assert.AreEqual(1, rejections[1].Consecutive, "the count started over: one refusal, not two");
            Assert.IsTrue(rig.AllowList.TryLoadText(good, out _));
            Assert.IsTrue(PumpUntil(a, () => a.State == NodeState.Live && a.Hub.LinksEstablished >= 2, 10_000));
            Assert.IsEmpty(terminals, "one plus one refusals are not two in a row: nothing ended the process");
            Assert.AreEqual(0, a.Hub.ConsecutiveRefusals);
        }

        // ================================================================== the reconnect backoff follows what the hub ANNOUNCES
        [Test]
        public void AWelcomeWithAShorterLease_LowersTheReconnectCap_SoAHubRestartStaysInvisible()
        {
            rig.WelcomeOverride = (n, w) =>
            {
                w.TLeaseMs = 30_000;
                w.TRenewMs = 10_000;
                return w;
            };
            NodeAgent a = Start(rig.City1(), o => o.Transport.ReconnectCapMs = 8000);
            ClusterTiming announced = ClusterTiming.ForNode(30_000, 10_000, rig.THbMs, rig.TRpcMs);
            int expected = ClusterTiming.ReconnectCapFor(announced, 8000);
            Assert.Less(expected, 8000, "the scenario lowers the cap");
            Assert.AreEqual(expected, a.Hub.BackoffCapMs, "reconnect cap + hub start + authentication must fit what the announced lease tolerates");
            Assert.AreEqual(30_000, a.Timing.LeaseMs);
            Assert.AreEqual(24_000, a.FreezeMs, "T_freeze follows the announced lease");
        }

        [Test]
        public void ALinkThatLastedLongEnough_StartsTheBackoffOver_SoOneHiccupAfterDaysDoesNotCostTheCap()
        {
            rig.Stop();   // many failed attempts first: the ceiling of the delay rises to its cap
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.Random = new DeterministicRandom("stable-link-seed");
                o.Transport.ReconnectBaseMs = 20;
                o.Transport.ReconnectCapMs = 320;
                o.Transport.ReconnectStableMs = 60;
                o.Transport.ConnectTimeoutMs = 200;
            }, false);
            Assert.IsTrue(NodeKit.WaitFor(() => a.Hub.BackoffDelays.Count >= 8, 20_000), "the node keeps trying: the ceiling is at the cap by now");
            Assert.AreEqual(320, a.Hub.BackoffCeilingMs);
            rig.Resume();
            Assert.IsTrue(a.WaitForWelcome(20_000));
            for (int cycle = 0; cycle < 4; cycle++)
            {
                Thread.Sleep(120);   // longer than ReconnectStableMs: the link was healthy
                int before = a.Hub.BackoffDelays.Count;
                long links = a.Hub.LinksEstablished;
                rig.KillLinks();
                Assert.IsTrue(NodeKit.WaitFor(() => a.Hub.LinksEstablished > links && a.State == NodeState.Live, 20_000), "the node came back, cycle " + cycle);
                IReadOnlyList<int> delays = a.Hub.BackoffDelays;
                Assert.Greater(delays.Count, before);
                Assert.LessOrEqual(delays[before], 20, "cycle " + cycle + ": after a healthy link the first delay is drawn below the BASE (20 ms), not below the cap (320 ms)");
            }
        }

        // ================================================================== the run events of a dungeon node (R3)
        [Test]
        public void ADungeonNode_HearsPrepareRunAndCloseRun_ACityNodeIgnoresBothAndSaysSo()
        {
            var cityLog = new NodeTestLog();
            NodeAgent city = Start(rig.City1(), o => o.LogSink = cityLog);
            NodeAgent dungeon = Start(rig.Mint("dungeon-1", NodeRole.Dungeon, 1));
            var cityRuns = new List<string>();
            var dungeonRuns = new List<LinkPrepareRun>();
            var dungeonClosed = new List<string>();
            city.PrepareRun += p => cityRuns.Add("prepare " + p.RunId);
            city.CloseRun += id => cityRuns.Add("close " + id);
            dungeon.PrepareRun += dungeonRuns.Add;
            dungeon.CloseRun += dungeonClosed.Add;
            var prepare = new LinkPrepareRun("run:abc", "crypt", new[] { "p-1", "p-2" }, 8, 60_000);
            rig.SendTo(rig.AwaitLiveLink("city-1"), prepare);
            rig.SendTo(rig.AwaitLiveLink("city-1"), new LinkCloseRun("run:abc"));
            rig.SendTo(rig.AwaitLiveLink("dungeon-1"), prepare);
            rig.SendTo(rig.AwaitLiveLink("dungeon-1"), new LinkCloseRun("run:abc"));
            Assert.IsTrue(NodeKit.WaitFor(() =>
            {
                city.Pump();
                dungeon.Pump();
                return dungeonRuns.Count >= 1 && dungeonClosed.Count >= 1;
            }));
            Thread.Sleep(100);
            city.Pump();
            Assert.IsEmpty(cityRuns, "a city never hosts runs: the hub's message is ignored");
            Assert.IsTrue(cityLog.Contains("does not host runs"), "and the node says so (a hub that sends it is broken or hostile)");
            Assert.AreEqual("run:abc", dungeonRuns[0].RunId);
            Assert.AreEqual("crypt", dungeonRuns[0].Mode);
            CollectionAssert.AreEqual(new[] { "p-1", "p-2" }, dungeonRuns[0].Members.ToArray());
            Assert.AreEqual(8, dungeonRuns[0].MaxPlayers);
            Assert.AreEqual(60_000u, dungeonRuns[0].ExpiresInMs);
            Assert.AreEqual("run:abc", dungeonClosed[0]);
        }

        // ================================================================== a connection the hub has ended
        [TestCase(LinkGatewayKind.Kick)]
        [TestCase(LinkGatewayKind.Closed)]
        public void TheRelayStopsSpeakingForAConnectionTheHubEnded_AtOnce_NotAtTheNextPump_SoAClientCannotCutItsNodeOff(LinkGatewayKind kind)
        {
            // the hub counts every message about a connection it does not know against the whole LINK (HubLinkHandler.KnownConnection: past 64 it closes the link of the node, and with it every login in progress)
            NodeAgent a = Start(rig.City1());
            a.Pump();   // the link-up event (queued before the node became live) is raised now: what is counted below is what the hub sends from here on
            var events = new List<GatewayEvent>();
            a.Gateway.Event += events.Add;
            a.Gateway.OpenClient(10, "1.1.1.1", false);
            a.Gateway.OpenClient(11, "2.2.2.2", false);
            Assert.IsTrue(NodeKit.WaitFor(() => rig.CountReceived<LinkClientOpen>() >= 2));
            Assert.IsTrue(a.Gateway.TryGetWireKey(10, out long w10));
            Assert.IsTrue(a.Gateway.TryGetWireKey(11, out long w11));
            // a frame of the hub for connection 10 arrives BEFORE the end: it is still delivered, in order, at Pump
            var frames = new List<KeyValuePair<long, byte[]>>();
            a.Gateway.SendToClient += (k, f) => frames.Add(new KeyValuePair<long, byte[]>(k, f));
            ILink link = rig.AwaitLiveLink("city-1");
            rig.SendTo(link, new LinkToClient(w10, new byte[] { 1, 2, 3 }));
            rig.SendTo(link, new LinkGatewayEvent(w10, kind, "", "", "", "", 0, "gone", kind == LinkGatewayKind.Closed));
            Assert.IsTrue(NodeKit.WaitFor(() => a.Hub.EventCount >= 2), "the link thread has both messages; the application has not pumped");
            long dropped = a.Gateway.Dropped;

            // the game keeps using the connection in the moments before its next frame
            a.Gateway.OnClientFrame(10, new byte[10]);
            a.Gateway.Violation(10, "noise", 1.0);
            a.Gateway.ReportEnter(10, false, "");
            a.Gateway.ReportWorldLeft(10);
            a.Gateway.OnClientFrame(11, new byte[10]);   // another connection is not affected
            Assert.IsTrue(Hub<LinkClientFrame>(m => m.ConnKey == w11));
            Thread.Sleep(150);
            Assert.AreEqual(0, rig.ReceivedOf<LinkClientFrame>().Count(f => f.ConnKey == w10), "no frame is forwarded for a connection the hub ended");
            Assert.AreEqual(0, rig.ReceivedOf<LinkClientViolation>().Count(f => f.ConnKey == w10));
            Assert.AreEqual(0, rig.ReceivedOf<LinkEnterResult>().Count(f => f.ConnKey == w10));
            Assert.AreEqual(0, rig.ReceivedOf<LinkWorldLeft>().Count(f => f.ConnKey == w10));
            Assert.Greater(a.Gateway.Dropped, dropped, "the frame was dropped and counted");

            // what the hub said BEFORE the end is delivered, then the end; the connection is forgotten
            a.Pump();
            Assert.AreEqual(1, frames.Count);
            Assert.AreEqual(10, frames[0].Key);
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, frames[0].Value);
            Assert.AreEqual(1, events.Count(e => e.ConnKey == 10 && e.Kind == (GatewayEventKind)(int)kind));
            Assert.IsFalse(a.Gateway.IsOpen(10));
            Assert.IsTrue(a.Gateway.IsOpen(11));
            // the game's own close of a connection the hub ended says nothing to the hub either
            a.Gateway.CloseClient(10);
            a.Gateway.CloseClient(11);
            Assert.IsTrue(Hub<LinkClientClosed>(m => m.ConnKey == w11));
            Thread.Sleep(100);
            Assert.AreEqual(0, rig.ReceivedOf<LinkClientClosed>().Count(c => c.ConnKey == w10), "the hub forgot the connection when it ended it: a word about it would count against the link");
            Assert.AreEqual(NodeState.Live, a.State);
        }

        [Test]
        public void ACloseOfAConnectionTheHubEnded_WhoseEventWasLost_StillFreesTheRelaysTable()
        {
            // the application's own close is the cleanup that does not depend on the event queue (which sheds client traffic first when it is full)
            NodeAgent a = Start(rig.City1());
            a.Pump();   // (drains the link-up event: the queue below holds only what the hub sends)
            a.Gateway.OpenClient(5, "1.1.1.1", false);
            Assert.IsTrue(a.Gateway.TryGetWireKey(5, out long w));
            rig.SendTo(rig.AwaitLiveLink("city-1"), new LinkGatewayEvent(w, LinkGatewayKind.Kick, "", "", "", "", 0, "gone", false));
            Assert.IsTrue(NodeKit.WaitFor(() => a.Hub.EventCount >= 1));
            Assert.AreEqual(1, a.Gateway.ClientCount);
            a.Gateway.CloseClient(5);
            Assert.AreEqual(0, a.Gateway.ClientCount);
            Thread.Sleep(150);
            Assert.AreEqual(0, rig.CountReceived<LinkClientClosed>(), "the hub ended the connection itself: a ClientClosed would be a message about a connection it already forgot");
            a.Pump();   // the event of the hub finds nobody: dropped, never an exception
            Assert.AreEqual(0, a.Gateway.PendingCount);
        }

        [Test]
        [Timeout(120_000)]
        public void OpeningAndClosingFromManyThreadsOnSharedKeys_LeavesNothingBehind_TheTablesAreNeverCorrupted()
        {
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.MaxClients = 64;
                o.MaxOutboundMessages = 100_000;
                o.MaxOutboundBytes = 64L * 1024 * 1024;
                o.MaxEventMessages = 100_000;
            });
            var errors = new ConcurrentQueue<string>();
            var go = new ManualResetEventSlim(false);
            var workers = new List<Thread>();
            for (int t = 0; t < 4; t++)
            {
                int seed = 500 + t;
                var th = new Thread(() =>
                {
                    var rng = new Random(seed);
                    go.Wait();
                    try
                    {
                        for (int i = 0; i < 40_000; i++)
                        {
                            long key = 1 + rng.Next(8);   // every thread uses the same eight keys
                            if (rng.Next(2) == 0)
                                a.Gateway.OpenClient(key, "10.0.0.1", false);
                            else
                                a.Gateway.CloseClient(key);
                        }
                    }
                    catch (Exception e)
                    {
                        errors.Enqueue(e.ToString());
                    }
                }) { IsBackground = true };
                workers.Add(th);
                th.Start();
            }
            go.Set();
            foreach (Thread th in workers)
                Assert.IsTrue(th.Join(60_000), "a worker is stuck: a table was corrupted");
            Assert.IsEmpty(errors, string.Join("\n", errors.Take(3)));
            Assert.LessOrEqual(a.Gateway.ClientCount, 8);
            for (long key = 1; key <= 8; key++)
                a.Gateway.CloseClient(key);
            Assert.AreEqual(0, a.Gateway.ClientCount, "every connection that was opened can be closed: nothing is left in a table");
            for (long key = 1; key <= 8; key++)
                Assert.IsFalse(a.Gateway.IsOpen(key));
            a.Gateway.OpenClient(77, "10.0.0.2", false);
            Assert.AreEqual(1, a.Gateway.ClientCount, "the relay still works afterwards");
        }

        [Test]
        [Timeout(120_000)]
        public void ConnectionsOpenedFromManyThreadsAtOnce_ReachTheHubInIncreasingKeyOrder_ElseTheHubClosesTheLinkAsAReusedKey()
        {
            // HubLinkHandler.OnClientOpen refuses a key that is not above every key the link used ("conn_key_reused": alarm, the link is closed)
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.MaxClients = 4096;
                o.MaxOutboundMessages = 100_000;
                o.MaxOutboundBytes = 64L * 1024 * 1024;
            });
            long linksBefore = a.Hub.LinksEstablished;
            const int Threads = 6, Each = 400;
            var go = new ManualResetEventSlim(false);
            var workers = new List<Thread>();
            for (int t = 0; t < Threads; t++)
            {
                int tt = t;
                var th = new Thread(() =>
                {
                    go.Wait();
                    for (int i = 0; i < Each; i++)
                        a.Gateway.OpenClient(1000L * (tt + 1) + i, "10.0.0." + (i % 250), false);
                }) { IsBackground = true };
                workers.Add(th);
                th.Start();
            }
            go.Set();
            foreach (Thread th in workers)
                Assert.IsTrue(th.Join(30_000), "a worker is stuck");
            Assert.IsTrue(NodeKit.WaitFor(() => rig.CountReceived<LinkClientOpen>() >= Threads * Each, 30_000), "every open reached the hub: " + rig.CountReceived<LinkClientOpen>());
            List<long> keys = rig.ReceivedOf<LinkClientOpen>().Select(o => o.ConnKey).ToList();
            int inversions = 0;
            for (int i = 1; i < keys.Count; i++)
                if (keys[i] <= keys[i - 1])
                    inversions++;
            Assert.AreEqual(0, inversions, "the keys arrived in the order they were handed out");
            Assert.AreEqual(linksBefore, a.Hub.LinksEstablished);
            Assert.AreEqual(Threads * Each, a.Gateway.ClientCount);
        }

        // ================================================================== the gateway under concurrent use
        [Test]
        [Timeout(120_000)]
        public void TheGatewayUnderConcurrentUse_NeverDeliversAFrameToAConnectionItWasNotAddressedTo_NeverThrows_StaysBounded()
        {
            NodeAgent a = Start(rig.City1(), o =>
            {
                o.MaxClients = 64;
                o.MaxEventMessages = 256;
                o.MaxEventBytes = 4 * 1024 * 1024;
                o.ClientFramesPerSecond = 1_000_000;
                o.ClientBytesPerSecond = 1_000_000_000;
            });
            long linksBefore = a.Hub.LinksEstablished;
            var errors = new ConcurrentQueue<string>();
            var linkEnds = new ConcurrentQueue<string>();
            a.LinkChanged += c =>
            {
                if (!c.Up)
                    linkEnds.Enqueue(c.CloseReason.ToString());
            };
            int delivered = 0, kicks = 0;
            const int Keys = 8;
            a.Gateway.SendToClient += (caller, frame) =>
            {
                Interlocked.Increment(ref delivered);
                long addressedTo = BitConverter.ToInt64(frame.Take(8).Reverse().ToArray(), 0);   // the hub put the CALLER key its sender saw into the frame
                if (addressedTo != -1 && addressedTo != caller)                                  // (-1: a frame for a wire key picked at random: it may be a live connection's, whoever that is)
                    errors.Enqueue("a frame meant for the connection that held key " + addressedTo + " was delivered to key " + caller);
            };
            a.Gateway.Event += e =>
            {
                if (e.Kind == GatewayEventKind.Kick || e.Kind == GatewayEventKind.Closed)
                {
                    Interlocked.Increment(ref kicks);
                    a.Gateway.CloseClient(e.ConnKey);   // the glue ends the connection it was told to end (a no-op: the relay forgot it already)
                }
            };
            ILink link = rig.AwaitLiveLink("city-1");
            var stop = new CancellationTokenSource();
            var threads = new List<Thread>();
            for (int w = 0; w < 3; w++)
            {
                int seed = 100 + w;
                threads.Add(new Thread(() =>
                {
                    var rng = new Random(seed);
                    try
                    {
                        while (!stop.IsCancellationRequested)
                        {
                            long key = 1 + rng.Next(Keys);
                            int op = rng.Next(100);
                            if (op < 40)
                                a.Gateway.OpenClient(key, "10.0.0." + rng.Next(250), false);
                            else if (op < 48)
                                a.Gateway.CloseClient(key);   // (a connection lives for a few milliseconds on average: long enough for frames from the hub to reach it, short enough that keys are reused all the time)
                            else if (op < 78)
                                a.Gateway.OnClientFrame(key, new byte[1 + rng.Next(300)]);
                            else if (op < 88)
                                a.Gateway.Violation(key, "noise", 0.01);
                            else
                                a.Gateway.ReportEnter(key, false, "");
                            Thread.Sleep(rng.Next(0, 3));
                        }
                    }
                    catch (Exception e)
                    {
                        errors.Enqueue("worker: " + e);
                    }
                }) { IsBackground = true });
            }
            threads.Add(new Thread(() =>
            {
                var rng = new Random(7);
                try
                {
                    while (!stop.IsCancellationRequested)
                    {
                        long key = 1 + rng.Next(Keys);
                        long wire;
                        if (a.Gateway.TryGetWireKey(key, out wire))
                        {
                            byte[] frame = new byte[16];
                            byte[] k = BitConverter.GetBytes(key).Reverse().ToArray();
                            Array.Copy(k, frame, 8);
                            rig.SendTo(link, new LinkToClient(wire, frame));
                            if (rng.Next(25) == 0)
                                rig.SendTo(link, new LinkGatewayEvent(wire, LinkGatewayKind.Kick, "", "", "", "", 0, "kicked", false));
                        }
                        byte[] anyone = new byte[16];
                        for (int i = 0; i < 8; i++)
                            anyone[i] = 0xff;
                        rig.SendTo(link, new LinkToClient(1 + rng.Next(2000), anyone));   // a wire key nobody opened (or that closed long ago), or by chance one that is live now
                        Thread.Sleep(1);   // (a hub that never pauses fills its own send queue and is cut off by the transport: that is the hub's rule, not what this test looks at)
                    }
                }
                catch (Exception e)
                {
                    errors.Enqueue("hub: " + e);
                }
            }) { IsBackground = true });
            foreach (Thread t in threads)
                t.Start();
            long end = MonotonicClock.NowMs() + 3000;
            int maxClients = 0, maxPending = 0;
            while (MonotonicClock.NowMs() < end)
            {
                a.Pump();
                maxClients = Math.Max(maxClients, a.Gateway.ClientCount);
                maxPending = Math.Max(maxPending, a.Gateway.PendingCount);
                Thread.Sleep(1);
            }
            stop.Cancel();
            foreach (Thread t in threads)
                Assert.IsTrue(t.Join(10_000), "a worker is stuck");
            for (int i = 0; i < 20; i++)
            {
                a.Pump();
                Thread.Sleep(10);
            }
            Assert.IsEmpty(errors, string.Join("\n", errors.Take(5)));
            Assert.Greater(delivered, 0, "frames were delivered (the test exercised the path)");
            Assert.LessOrEqual(maxClients, Keys);
            Assert.LessOrEqual(maxPending, 256 * 2 + 2, "the queues of the relay stayed within their bounds");
            Assert.AreEqual(linksBefore, a.Hub.LinksEstablished, "nothing the node sent made the hub close the link; the link ended: " + string.Join(",", linkEnds) + "; inbound overflows " + a.Hub.InboundOverflows + ", malformed " + a.Hub.MalformedMessages + ", event drops " + a.Hub.EventDrops + "; hub log: " + string.Join(" | ", rig.Log.Lines.Take(12)));
            Assert.AreEqual(NodeState.Live, a.State);
            Assert.AreEqual(0, a.Gateway.PendingCount, "everything that was queued was either raised or dropped");
            TestContext.Out.WriteLine("GATEWAY STRESS: " + delivered + " frames delivered, " + kicks + " kick/closed events, " + a.Gateway.Dropped + " messages dropped, at most " + maxClients + " clients and " + maxPending + " queued items (4-core shared container, .NET 8 JIT)");
        }
    }
}
#endif
