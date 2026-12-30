#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// A monotonic clock a test can push forward by an arbitrary amount (a pause, a scene load, a stalled main thread) while real time keeps flowing. Its origin is arbitrary: nothing may depend on it, only on differences.
    /// </summary>
    internal sealed class NodeJumpClock : IMonotonicClock
    {
        private readonly long origin;
        private long offset;

        public NodeJumpClock(long originMs = 5_000_000)
        {
            origin = originMs - MonotonicClock.NowMs();
        }

        public long NowMs => MonotonicClock.NowMs() + origin + Interlocked.Read(ref offset);

        public void Jump(long ms) => Interlocked.Add(ref offset, ms);
    }

    /// <summary>
    /// The inputs of the FREEZE RULE (spec J): the node stops acting on a character T_freeze = 0.8 x T_lease after it SENT the request that last proved its authority, measured on its monotonic clock only. The proof is stamped with the clock
    /// reading captured BEFORE the request was handed to the link (a slow answer cannot make the node believe it has more time), the hub's remaining lease (a duration) is rebased onto it, and nothing the wall clock does can matter because the node
    /// never reads it.
    /// </summary>
    [TestFixture]
    public class ClusterNodeFreezeTests
    {
        private NodeHubRig rig;
        private NodeAgent agent;

        [SetUp]
        public void SetUp()
        {
            rig = new NodeHubRig();
        }

        [TearDown]
        public void TearDown()
        {
            agent?.Dispose();
            rig.Dispose();
        }

        private NodeAgent StartWith(IMonotonicClock clock, Action<NodeOptions> tune = null)
        {
            agent = rig.StartAgent(rig.City1(), o =>
            {
                o.ControlCallBudgetMs = 120_000;
                o.WriteCallBudgetMs = 120_000;
                tune?.Invoke(o);
            }, clock);
            return agent;
        }

        /// <summary>A blocking database call on a DEDICATED thread: on the thread pool, a few blocked callers would starve the fake hub's own work items (which also run there) until the pool grows a thread every half second.</summary>
        private static Task<T> Async<T>(Func<T> f) => Task.Factory.StartNew(f, System.Threading.CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        private static T Await<T>(Task<T> t, int ms = 20_000)
        {
            Assert.IsTrue(t.Wait(ms), "the call did not end");
            return t.Result;
        }

        // ------------------------------------------------------------------ stamped from the send, not from the answer
        [Test]
        public void TheConfirmation_IsStampedBeforeTheRequestIsSent_NotWhenTheSlowAnswerArrives()
        {
            var clock = new NodeJumpClock();
            StartWith(clock);
            NodeHubRig.Leased l = rig.Lease(agent);
            rig.Script = r => r.Request.Op == RpcOp.RenewLease ? HubFault.Of(HubFaultKind.DelayResponse, 600) : HubFault.None;
            long t0 = clock.NowMs;
            Task<DbStatus> renew = Async(() => agent.Database.RenewLease(l.Token, 0, 0));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkRequest>().Any(q => q.Op == RpcOp.RenewLease)), "the request is at the hub; its answer is delayed");
            clock.Jump(10_000); // the node's clock moves on while the answer is on its way (a long pause)
            Assert.AreEqual(DbStatus.Ok, Await(renew));
            Assert.IsTrue(agent.Database.TryGetLeaseConfirmation(l.CharacterId, out long sentMs, out long endsAtLeast));
            Assert.GreaterOrEqual(sentMs, t0, "not earlier than the call");
            Assert.Less(sentMs, t0 + 5_000, "stamped when the request LEFT, not when the answer was found: otherwise 10 s of pause would have been credited to the lease");
            Assert.That(endsAtLeast - sentMs, Is.InRange(40_000L, 45_000L), "the hub's remaining lease, a duration, rebased onto the send time");
        }

        [Test]
        public void TheConfirmation_OfAGrant_IsItsSendTime_AndLaterProofsOnlyMoveItForward()
        {
            var clock = new NodeJumpClock();
            StartWith(clock);
            long t0 = clock.NowMs;
            NodeHubRig.Leased l = rig.Lease(agent);
            Assert.IsTrue(agent.Database.TryGetLeaseConfirmation(l.CharacterId, out long first, out _));
            Assert.GreaterOrEqual(first, t0);
            Assert.Less(first, clock.NowMs + 1);
            clock.Jump(5_000);
            Assert.AreEqual(DbStatus.Ok, agent.Database.RenewLease(l.Token, 0, 0));
            Assert.IsTrue(agent.Database.TryGetLeaseConfirmation(l.CharacterId, out long second, out _));
            Assert.GreaterOrEqual(second, first + 5_000, "a renewal after the jump is a newer proof");
            DbResult<long> save = agent.Database.Save(l.Token, l.Version, NodeKit.Set(Ids.New(), "inventory", "x"), 0, 0);
            Assert.IsTrue(save.IsOk);
            Assert.IsTrue(agent.Database.TryGetLeaseConfirmation(l.CharacterId, out long third, out _));
            Assert.GreaterOrEqual(third, second, "a save proves authority too");
        }

        [Test]
        public void ARefusedOrFailedRequest_NeverRefreshesTheProof()
        {
            var clock = new NodeJumpClock();
            StartWith(clock);
            NodeHubRig.Leased l = rig.Lease(agent);
            Assert.IsTrue(agent.Database.TryGetLeaseConfirmation(l.CharacterId, out long before, out _));
            clock.Jump(3_000);
            rig.Script = r => new HubFault { Kind = HubFaultKind.AnswerStatus, Status = DbStatus.Throttled };
            Assert.AreEqual(DbStatus.Throttled, agent.Database.RenewLease(l.Token, 0, 0));
            rig.Script = r => new HubFault { Kind = HubFaultKind.AnswerStatus, Status = DbStatus.Fenced };
            Assert.AreEqual(DbStatus.Fenced, agent.Database.RenewLease(l.Token, 0, 0));
            rig.Script = r => new HubFault { Kind = HubFaultKind.AnswerNotRun, Outcome = RpcOutcome.Busy };
            Assert.Throws<DbThrottledException>(() => agent.Database.RenewLease(l.Token, 0, 0));
            Assert.IsTrue(agent.Database.TryGetLeaseConfirmation(l.CharacterId, out long after, out _));
            Assert.AreEqual(before, after, "only an Ok proves the lease is alive");
        }

        [Test]
        public void ASaveFoundStoredAfterAHubRestart_IsConfirmedFromWhenItWasSent_NeverFromWhenItWasFound()
        {
            var clock = new NodeJumpClock();
            StartWith(clock);
            NodeHubRig.Leased l = rig.Lease(agent);
            string nonce = Ids.New();
            int seen = 0;
            rig.Script = r => r.Request.Op == RpcOp.Save && Interlocked.Increment(ref seen) == 1 ? HubFault.Of(HubFaultKind.ExecuteDropResponse) : HubFault.None;
            long t0 = clock.NowMs;
            Task<DbResult<long>> save = Async(() => agent.Database.Save(l.Token, l.Version, NodeKit.Set(nonce, "inventory", "restart"), 0, 0));
            Assert.IsTrue(NodeKit.WaitFor(() => rig.ExecutionsCopy().Any(e => e.Op == RpcOp.Save && e.Nonce == nonce)));
            rig.Restart();        // the hub forgets: the node can only READ to find out what became of its write
            clock.Jump(20_000);   // and a long time passes before it does
            Assert.IsTrue(Await(save).IsOk);
            Assert.IsTrue(agent.Database.TryGetLeaseConfirmation(l.CharacterId, out long sentMs, out _));
            Assert.Less(sentMs, t0 + 10_000, "adopted from the time the write was SENT: the 20 s that passed while the outcome was unknown are not credited to the lease");
        }

        // ------------------------------------------------------------------ the rule itself
        [Test]
        public void TheFreezeRule_FollowsTheMonotonicClock_ForwardJumpsFreeze_AProofThaws()
        {
            var clock = new NodeJumpClock();
            StartWith(clock);
            NodeHubRig.Leased l = rig.Lease(agent);
            long freeze = agent.FreezeMs;
            Assert.AreEqual(36_000, freeze, "T_freeze = 0.8 x T_lease");
            Assert.IsTrue(agent.Database.TryGetLeaseConfirmation(l.CharacterId, out long sentMs, out _));
            Assert.IsFalse(RemoteCharacterDatabase.IsFrozen(clock.NowMs, sentMs, freeze));
            Assert.AreEqual(0, agent.Database.CountFrozen(clock.NowMs, freeze));
            clock.Jump(freeze - 2_000);
            Assert.IsFalse(RemoteCharacterDatabase.IsFrozen(clock.NowMs, sentMs, freeze), "just inside the window");
            clock.Jump(4_000);
            Assert.IsTrue(RemoteCharacterDatabase.IsFrozen(clock.NowMs, sentMs, freeze), "T_freeze after the SEND");
            Assert.AreEqual(1, agent.Database.CountFrozen(clock.NowMs, freeze));
            Assert.AreEqual(DbStatus.Ok, agent.Database.RenewLease(l.Token, 0, 0));
            Assert.IsTrue(agent.Database.TryGetLeaseConfirmation(l.CharacterId, out long renewed, out _));
            Assert.IsFalse(RemoteCharacterDatabase.IsFrozen(clock.NowMs, renewed, freeze), "a fresh proof thaws it");
            Assert.AreEqual(0, agent.Database.CountFrozen(clock.NowMs, freeze));
        }

        [TestCase(0L, 36_000L, false)]
        [TestCase(35_999L, 36_000L, false)]
        [TestCase(36_000L, 36_000L, true)]
        [TestCase(36_001L, 36_000L, true)]
        [TestCase(1_000_000L, 36_000L, true)]
        public void IsFrozen_IsAPureFunctionOfTheElapsedMonotonicTime(long elapsed, long freeze, bool expected)
        {
            Assert.AreEqual(expected, RemoteCharacterDatabase.IsFrozen(10_000 + elapsed, 10_000, freeze));
            // only the DIFFERENCE matters: any origin gives the same answer (the monotonic clock's origin is arbitrary and means nothing outside the process)
            Assert.AreEqual(expected, RemoteCharacterDatabase.IsFrozen(9_000_000_000_000 + elapsed, 9_000_000_000_000, freeze));
            Assert.AreEqual(expected, RemoteCharacterDatabase.IsFrozen(elapsed, 0, freeze));
        }

        [Test]
        public void TheFrozenGauge_FollowsThePlayersPastTheFreeze_AndAReleaseForgetsThem()
        {
            var clock = new NodeJumpClock();
            var metrics = new NodeTestMetrics();
            StartWith(clock, o => o.Metrics = metrics);
            NodeHubRig.Leased a = rig.Lease(agent);
            NodeHubRig.Leased b = rig.Lease(agent);
            agent.Pump();
            Assert.AreEqual(0, metrics.GaugeValue("sm_node_frozen_players"));
            clock.Jump(agent.FreezeMs + 1_000);
            agent.Pump();
            Assert.AreEqual(2, metrics.GaugeValue("sm_node_frozen_players"));
            Assert.AreEqual(DbStatus.Ok, agent.Database.RenewLease(a.Token, 0, 0));
            agent.Pump();
            Assert.AreEqual(1, metrics.GaugeValue("sm_node_frozen_players"), "one renewed, one still doubtful");
            Assert.AreEqual(DbStatus.Ok, agent.Database.Release(b.Token, b.Version, null, 0));
            Assert.IsFalse(agent.Database.TryGetLeaseConfirmation(b.CharacterId, out _, out _), "a released character is forgotten");
            agent.Pump();
            Assert.AreEqual(0, metrics.GaugeValue("sm_node_frozen_players"));
        }

        // ------------------------------------------------------------------ a clock the node cannot be fooled by
        [Test]
        public void TheNodesBehaviour_DoesNotDependOnTheOriginOfItsClock_OrOnTheHubsWallClock()
        {
            var outcomes = new List<string>();
            foreach (long hubOffsetMs in new long[] { 0L, 86_400_000L, -86_400_000L })
            {
                foreach (long origin in new long[] { 1_000L, 7_000_000_000_000L })
                {
                    using (var r = new NodeHubRig())
                    {
                        r.HubClockOffsetMs = hubOffsetMs; // the hub's wall clock is a day ahead or behind: it is the HUB's concern, never the node's
                        var clock = new NodeJumpClock(origin);
                        NodeAgent a = r.StartAgent(r.City1(), o => { o.ControlCallBudgetMs = 60_000; o.WriteCallBudgetMs = 60_000; }, clock);
                        try
                        {
                            NodeHubRig.Leased l = r.Lease(a);
                            DbResult<long> s = a.Database.Save(l.Token, l.Version, NodeKit.Set(Ids.New(), "inventory", "x"), 0, 0);
                            DbStatus st = a.Database.RenewLease(l.Token, 0, 0);
                            Assert.IsTrue(a.Database.TryGetLeaseConfirmation(l.CharacterId, out long sent, out long ends));
                            clock.Jump(a.FreezeMs - 500);
                            bool before = RemoteCharacterDatabase.IsFrozen(clock.NowMs, sent, a.FreezeMs);
                            clock.Jump(2_000);
                            bool after = RemoteCharacterDatabase.IsFrozen(clock.NowMs, sent, a.FreezeMs);
                            outcomes.Add(s.Status + "/" + st + "/v+" + (s.Value - l.Version) + "/lease>" + ((ends - sent) > 40_000) + "/" + before + "/" + after + "/gen" + a.Identity.Generation);
                        }
                        finally
                        {
                            a.Dispose();
                        }
                    }
                }
            }
            Assert.AreEqual(1, outcomes.Distinct().Count(), "the same outcomes for every wall clock offset of the hub and every origin of the node's clock: " + string.Join(" | ", outcomes.Distinct()));
            StringAssert.Contains("Ok/Ok/v+1/lease>True/False/True", outcomes[0]);
        }

        [Test]
        public void TheNodeSources_NeverReadTheWallClock()
        {
            string folder = NodeKit.FindRepoFolder("Networking", "Core", "Cluster", "Node");
            Assert.IsNotNull(folder, "the node sources must be found to be checked");
            var banned = new[]
            {
                new Regex(@"\bDateTime(Offset)?\b"), new Regex(@"\bUnixTime\b"), new Regex(@"\bSystemClock\b"), new Regex(@"\bIClock\b"), new Regex(@"\bTickCount(64)?\b"),
                new Regex(@"\bStopwatch\b"), new Regex(@"\bTimeZone"), new Regex(@"\bGetTimestamp\b"), new Regex(@"\bFileTime\b"),
            };
            var findings = new List<string>();
            int files = 0;
            foreach (string f in Directory.GetFiles(folder, "*.cs"))
            {
                files++;
                string[] lines = File.ReadAllLines(f);
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].TrimStart();
                    if (t.StartsWith("//", StringComparison.Ordinal))
                        continue;
                    string code = lines[i];
                    int c = code.IndexOf("//", StringComparison.Ordinal);
                    if (c >= 0)
                        code = code.Substring(0, c);
                    foreach (Regex re in banned)
                        if (re.IsMatch(code))
                            findings.Add(Path.GetFileName(f) + ":" + (i + 1) + ": " + lines[i].Trim());
                }
            }
            Assert.GreaterOrEqual(files, 8);
            Assert.IsEmpty(findings, "the node measures time on IMonotonicClock only (the wall clock steps, a monotonic clock never does):\n" + string.Join("\n", findings));
        }

        [Test]
        public void NoMessageOfTheLink_CarriesAWallClockMoment()
        {
            // the wire carries DURATIONS only: no message, request body, result or record has a property that is a date or a time
            var offenders = new List<string>();
            foreach (Type t in typeof(ClusterMessage).Assembly.GetTypes())
            {
                if (!typeof(ILinkWire).IsAssignableFrom(t))
                    continue;
                foreach (System.Reflection.PropertyInfo p in t.GetProperties())
                    if (p.PropertyType == typeof(DateTime) || p.PropertyType == typeof(DateTimeOffset) || p.PropertyType == typeof(TimeSpan) || p.Name.EndsWith("Utc", StringComparison.Ordinal) || p.Name.EndsWith("Timestamp", StringComparison.Ordinal))
                        offenders.Add(t.Name + "." + p.Name);
            }
            Assert.IsEmpty(offenders, string.Join(", ", offenders));
        }

        // ------------------------------------------------------------------ the table that holds the proofs is bounded
        [Test]
        public void TheTableOfProofs_IsBounded_AgainstInventedCharacterIds_TheNewestAreKept()
        {
            StartWith(null, o =>
            {
                o.MaxTrackedCharacters = 64;
                o.MaxClients = 64;
            });
            var leased = new List<NodeHubRig.Leased>();
            for (int i = 0; i < 200; i++)
                leased.Add(rig.Lease(agent));
            Assert.LessOrEqual(agent.Database.TrackedCharacters, 64, "an attacker (or a bug) cannot grow the table by touching new characters");
            Assert.IsTrue(agent.Database.TryGetLeaseConfirmation(leased[199].CharacterId, out _, out _), "the most recent is remembered");
            Assert.IsFalse(agent.Database.TryGetLeaseConfirmation(leased[0].CharacterId, out _, out _), "the oldest was forgotten");
        }
    }
}
#endif
