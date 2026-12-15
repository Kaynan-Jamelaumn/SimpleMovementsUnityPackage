using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    // ADVERSARIAL VERIFICATION of the hub DatabaseService <-> node RpcClient / RemoteCharacterDatabase / NodeAgent protocol (lens: distributed-systems correctness).
    // Every test is named Verify_*, runs the REAL hub core and the REAL node side over real loopback sockets on a REAL provider, and states the invariant it checks in its message.
    // A test that fails today names the defect; nothing in the production code was changed to write them.

    /// <summary>
    /// A database in which a mutating call LANDS (commits) and then holds its caller: what a statement that runs long and commits looks like to the pool's per-call deadline, or what a hub that dies right after a commit looks like to the node.
    /// <see cref="StallOnce"/> arms ONE call; <see cref="HoldOnce"/> arms ONE call that waits for a gate the test opens.
    /// </summary>
    public sealed class VerifyDistLandThenStallDatabase : TestDatabase
    {
        private int stallMs;
        private ManualResetEventSlim hold;
        private string only = "";
        public readonly ManualResetEventSlim Committed = new ManualResetEventSlim(false);
        public readonly ConcurrentQueue<string> Landed = new ConcurrentQueue<string>();

        public VerifyDistLandThenStallDatabase(IHubDatabase inner) : base(inner)
        {
        }

        /// <summary>The next call of <paramref name="method"/> ("" = any mutating call) lands and then sleeps <paramref name="ms"/>.</summary>
        public void StallOnce(string method, int ms)
        {
            Committed.Reset();
            Volatile.Write(ref only, method ?? "");
            Volatile.Write(ref stallMs, ms);
            Volatile.Write(ref hold, null);
        }

        /// <summary>The next call of <paramref name="method"/> lands and then waits until <paramref name="gate"/> is set (at most 20 s).</summary>
        public void HoldOnce(string method, ManualResetEventSlim gate)
        {
            Committed.Reset();
            Volatile.Write(ref only, method ?? "");
            Volatile.Write(ref stallMs, 0);
            Volatile.Write(ref hold, gate);
        }

        private void After(string method)
        {
            Landed.Enqueue(method);
            string o = Volatile.Read(ref only);
            if (o == null || (o.Length != 0 && !string.Equals(o, method, StringComparison.Ordinal)))
                return;
            ManualResetEventSlim gate = Volatile.Read(ref hold);
            int ms = Volatile.Read(ref stallMs);
            if (gate == null && ms <= 0)
                return;
            // one call only
            if (Interlocked.CompareExchange(ref only, null, o) != o)
                return;
            Volatile.Write(ref stallMs, 0);
            Volatile.Write(ref hold, null);
            Committed.Set();
            if (gate != null)
                gate.Wait(20_000);
            else
                Thread.Sleep(ms);
        }

        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) { DbResult<long> r = base.Save(token, expectedVersion, set, nowMs, ttlMs); if (r.IsOk) After("Save"); return r; }
        public override DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs) { DbStatus r = base.Release(token, expectedVersion, finalSet, nowMs); if (r == DbStatus.Ok) After("Release"); return r; }
        public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs) { DbResult<List<long>> r = base.SaveMany(items, nowMs, ttlMs); if (r.IsOk) After("SaveMany"); return r; }
        public override DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection) { DbResult<TransferTicket> r = base.BeginTransfer(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, protection); if (r.IsOk) After("BeginTransfer"); return r; }
        public override DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs) { DbResult<LeaseGrant> r = base.AbortTransfer(token, transferId, nowMs, ttlMs); if (r.IsOk) After("AbortTransfer"); return r; }
    }

    /// <summary>The hub's database as production wires it (a pool with a per-call deadline) around a provider whose mutating calls can land and then stall.</summary>
    public sealed class VerifyDistSlowStack : IDisposable
    {
        public HubRig Rig;
        public VerifyDistLandThenStallDatabase Slow;
        public PooledCharacterDatabase Pool;

        /// <param name="deadlineMs">The pool's per-call deadline (PoolOptions.OpDeadlineMs): a call still running after it is abandoned by the pool, which throws DbUnavailableException with OutcomeUnknown (it may still land).</param>
        public static VerifyDistSlowStack Start(long deadlineMs = 300, Action<HubRigOptions> tune = null)
        {
            var s = new VerifyDistSlowStack();
            var o = new HubRigOptions
            {
                Db = RigDb.LocalFile,
                WrapDb = raw =>
                {
                    s.Slow = new VerifyDistLandThenStallDatabase(raw);
                    s.Pool = new PooledCharacterDatabase(i => s.Slow, new PoolOptions { Lanes = 1, OpDeadlineMs = deadlineMs, BreakerFailures = 1000 });
                    return new TestDatabase(s.Pool);
                },
            };
            tune?.Invoke(o);
            s.Rig = HubRig.Start(o);
            return s;
        }

        public void Dispose()
        {
            try { Rig.Dispose(); } catch (Exception) { }
            try { Pool.Dispose(); } catch (Exception) { }
        }
    }

    // ====================================================================================================================================================
    // 1. The hub must not tell a node that a write did NOT happen when the database does not know whether it happened.
    // ====================================================================================================================================================
    [TestFixture]
    public class VerifyDistOutcomeTests
    {
        /// <summary>
        /// A response (or a Resolved answer) that says "this did not happen" must be TRUE. Returns a description of the lie, or null.
        /// </summary>
        private static string Lie(LinkResponse r, bool landed)
        {
            if (r == null)
                return null; // silence is not a claim
            if (r.Outcome == RpcOutcome.InFlight)
                return null;
            bool claimsDone = r.Outcome == RpcOutcome.Executed && r.Status == DbStatus.Ok;
            if (!claimsDone && landed)
                return "the hub answered " + TestNode.Describe(r) + " (the node is told the write did not happen) but the write LANDED in the database";
            if (claimsDone && !landed)
                return "the hub answered Executed/Ok but nothing was stored";
            return null;
        }

        private static string Lie(LinkResolved r, bool landed)
        {
            if (r == null)
                return null;
            switch (r.State)
            {
                case ResolveState.Executed:
                    return Lie(r.Result, landed);
                case ResolveState.NotExecuted:
                    return landed ? "Resolve said NotExecuted (and tombstoned the request: it will never run) but the write LANDED in the database" : null;
                default:
                    return null; // InFlight and Unknown are honest
            }
        }

        [TestCase("Save")]
        [TestCase("Release")]
        [TestCase("BeginTransfer")]
        public void Verify_AWriteThatLandsAfterThePoolGaveUp_IsNeverAnswered_AsADefiniteFailure(string op)
        {
            using (VerifyDistSlowStack st = VerifyDistSlowStack.Start(300))
            {
                HubRig rig = st.Rig;
                TestNode a = rig.ConnectedNode("city-1");
                if (op == "BeginTransfer")
                    rig.ConnectedNode("city-2"); // the destination: live, report accepted: placeable
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(a, acct, hero);
                LinkToken token = TestNode.TokenOf(g);
                long version = g.Character.Version;
                string nonce = Seed.Nonce();
                RpcBody body = op == "Save" ? (RpcBody)new RpcSave(token, version, Seed.Set("profile", "{\"x\":1}", nonce))
                    : op == "Release" ? new RpcRelease(token, version, Seed.Set("profile", "{\"x\":1}", nonce))
                    : new RpcBeginTransfer(token, version, Seed.Set("profile", "{\"x\":1}", nonce), "city-2", "", LinkRole.None);

                // the statement commits and then runs on for 900 ms: the pool's deadline (300 ms) passes while it is RUNNING, so the pool throws DbUnavailableException{OutcomeUnknown=true}
                st.Slow.StallOnce(op, 900);
                ulong id = a.Request(body, 5000);
                LinkResponse first = a.WaitResponse(id, 4000);
                Assert.IsTrue(st.Slow.Committed.Wait(5000), "the write reached the database");
                Thread.Sleep(1200); // the statement is over; nothing else can happen to it

                CharacterRecord row = rig.RawDb.GetCharacter(hero.Id);
                bool landed = op == "Save" ? row.Version == version + 1 && row.LastNonce == nonce
                    : op == "Release" ? row.Lease == null && row.Version == version + 1
                    : row.Lease != null && row.Lease.State == LeaseState.InTransit && row.Version == version + 1;
                Assert.IsTrue(landed, "precondition: the stalled statement did commit (" + op + ") version " + row.Version + " lease " + (row.Lease == null ? "none" : "held"));

                string lie = Lie(first, landed);
                Assert.IsNull(lie, "INV-9 / spec E3 ('Unknown means: do the op's RECONCILE read'): DatabaseService.RunGuarded maps DbUnavailableException to a plain Executed(Unavailable) and DROPS OutcomeUnknown. " + lie);

                // and whatever the hub says when asked later must not be a lie either
                LinkResolved later = a.ResolveAndWait(id, op == "Save" ? RpcOp.Save : op == "Release" ? RpcOp.Release : RpcOp.BeginTransfer, 4000);
                string lie2 = Lie(later, landed);
                Assert.IsNull(lie2, "a later Resolve: " + lie2);
            }
        }

        [Test]
        public void Verify_TheNodesSessionLayer_DoesNotLoseTheSession_WhenASlowDatabaseStillLandsASave()
        {
            // THE CONSEQUENCE: SessionManager forgets the nonce of a write that came back as a plain Unavailable status (WriteDiff: Unremember), so the next save's Conflict is explained by none of its remembered writes and the
            // session is declared LOST with a two-writer alarm: the player is kicked and loses the progress since the last stored save, because a database was merely slow.
            using (VerifyDistSlowStack st = VerifyDistSlowStack.Start(300))
            {
                HubRig rig = st.Rig;
                NodeAgent agent = VerifyDistNode.Start(rig);
                try
                {
                    var sm = SessionManager.Adopt(agent.Database, agent.Identity, null, agent.CreatePersistenceOptions());
                    LiveCharacter s = VerifyDistNode.Open(rig, agent, sm, 1, out string characterId);
                    SaveOutcome ok = sm.Save(s, new Dictionary<string, string> { { "card", "one" } }, true);
                    Assert.IsTrue(ok.IsOk, ok.Status + " " + ok.Message);

                    st.Slow.StallOnce("Save", 900);
                    SaveOutcome slow = sm.Save(s, new Dictionary<string, string> { { "card", "two" } }, true);
                    Assert.IsTrue(st.Slow.Committed.Wait(5000), "the second save reached the database");
                    Thread.Sleep(1200);
                    TestContext.Out.WriteLine("the save that the pool abandoned ended as " + slow.Status + " (" + slow.Message + "); the database holds " + rig.RawDb.GetCharacter(characterId).Section("card"));

                    // the player keeps playing; the next autosave
                    SaveOutcome third = sm.Save(s, new Dictionary<string, string> { { "card", "three" } }, true);
                    for (int i = 0; i < 3 && !third.IsOk && !s.IsLost; i++)
                    {
                        Thread.Sleep(200);
                        third = sm.Save(s, new Dictionary<string, string> { { "card", "three" } }, true);
                    }
                    Assert.IsFalse(s.IsLost, "INV-2: a merely SLOW database made the node's session LOST (" + s.LostReason + "); stored: '" + rig.RawDb.GetCharacter(characterId).Section("card") + "'; alarms: " + sm.Stats.Alarms);
                    Assert.AreEqual(0, sm.Stats.Alarms, "a false two-writer alarm was raised");
                    Assert.IsTrue(third.IsOk, "the next autosave could not be stored: " + third.Status + " " + third.Message);
                    Assert.AreEqual("three", rig.RawDb.GetCharacter(characterId).Section("card"));
                }
                finally
                {
                    agent.Dispose();
                }
            }
        }
    }

    // ====================================================================================================================================================
    // 2. A hub that dies right after committing a Release: the node must be told the release is DONE.
    // ====================================================================================================================================================
    [TestFixture]
    public class VerifyDistReconcileTests
    {
        [Test]
        public void Verify_AReleaseThatLandedBeforeTheHubDied_IsFoundDone_NotReportedAsFenced()
        {
            VerifyDistLandThenStallDatabase slow = null;
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile, WrapDb = raw => slow = new VerifyDistLandThenStallDatabase(raw) }))
            {
                NodeAgent agent = VerifyDistNode.Start(rig);
                try
                {
                    VerifyDistNode.Held h = VerifyDistNode.Take(rig, agent, 1);
                    DbResult<long> save = agent.Database.Save(h.Token, h.Version, VerifyDistNode.Set(Ids.New(), "kept"), 0, 0);
                    Assert.IsTrue(save.IsOk, save.ToString());
                    h.Version = save.Value;

                    var gate = new ManualResetEventSlim(false);
                    slow.HoldOnce("Release", gate);
                    Task<DbStatus> release = Task.Run(() => agent.Database.Release(h.Token, h.Version, VerifyDistNode.Set(Ids.New(), "final"), 0));
                    Assert.IsTrue(slow.Committed.Wait(8000), "the release reached the database and committed");
                    Assert.IsNull(rig.RawDb.GetCharacter(h.Id).Lease, "precondition: the release is stored");

                    // the hub dies with the answer unsent: the worker is released only after every link is closed
                    HubCore dying = rig.Core;
                    var opener = new Thread(() =>
                    {
                        Wait.Until(() => dying.Registry.OpenSessionCount == 0, 10_000);
                        Thread.Sleep(100);
                        gate.Set();
                    }) { IsBackground = true };
                    opener.Start();
                    rig.RestartHub();
                    opener.Join(15_000);
                    rig.WaitGate("city-1");

                    Assert.IsTrue(release.Wait(40_000), "the release never ended");
                    Assert.AreEqual(DbStatus.Ok, release.Result,
                        "INV-2 / spec E3: the Release LANDED (nobody holds the character, final text stored) but the node was told " + release.Result + ": after a hub restart the node's reconcile reads the header, and the hub's GetCharacterHeader answers Refused(NotHeld) for a character the node no longer holds, so RpcReconcile.ForRelease sees 'no header' = Gone (Fenced) and never reaches its 'released at the same epoch' branch");
                }
                finally
                {
                    agent.Dispose();
                }
            }
        }
    }

    // ====================================================================================================================================================
    // 3. One lane per character: two requests of one character never run at the same time (spec E2), also across a link flap.
    // ====================================================================================================================================================
    public sealed class VerifyDistLaneProbeDatabase : TestDatabase
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, int> active = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<string> overlaps = new List<string>();
        private ManualResetEventSlim block;
        private string blockChar = "";
        public readonly ManualResetEventSlim Blocked = new ManualResetEventSlim(false);

        public VerifyDistLaneProbeDatabase(IHubDatabase inner) : base(inner)
        {
        }

        public IReadOnlyList<string> Overlaps
        {
            get
            {
                lock (gate)
                    return overlaps.ToList();
            }
        }

        /// <summary>The next Save of <paramref name="characterId"/> blocks inside the database (before it commits) until <paramref name="until"/> is set.</summary>
        public void BlockNextSave(string characterId, ManualResetEventSlim until)
        {
            lock (gate)
            {
                blockChar = characterId;
                block = until;
            }
            Blocked.Reset();
        }

        private T Probe<T>(string method, string characterId, bool mayBlock, Func<T> call)
        {
            ManualResetEventSlim wait = null;
            lock (gate)
            {
                active.TryGetValue(characterId, out int n);
                if (n > 0)
                    overlaps.Add(method + " of " + characterId.Substring(0, 8) + " started while " + n + " other call(s) of the same character were still running");
                active[characterId] = n + 1;
                if (mayBlock && block != null && string.Equals(blockChar, characterId, StringComparison.Ordinal))
                {
                    wait = block;
                    block = null;
                }
            }
            try
            {
                if (wait != null)
                {
                    Blocked.Set();
                    wait.Wait(20_000);
                }
                return call();
            }
            finally
            {
                lock (gate)
                    active[characterId] = Math.Max(0, active[characterId] - 1);
            }
        }

        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) => Probe("Save", token.CharacterId, true, () => base.Save(token, expectedVersion, set, nowMs, ttlMs));
        public override DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) => Probe("RenewLease", token.CharacterId, false, () => base.RenewLease(token, nowMs, ttlMs));
        public override DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs) => Probe("Release", token.CharacterId, false, () => base.Release(token, expectedVersion, finalSet, nowMs));
        public override CharacterRecord GetCharacterHeader(string characterId) => Probe("GetCharacterHeader", characterId, false, () => base.GetCharacterHeader(characterId));
    }


    /// <summary>Records, per character, the order in which writes reached the database and whether two calls of one character ever ran at the same time (a trade counts for every character in it).</summary>
    public sealed class VerifyDistOrderProbeDatabase : TestDatabase
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, int> active = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> order = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private int overlapCount;
        public readonly ConcurrentQueue<string> Overlaps = new ConcurrentQueue<string>();

        public VerifyDistOrderProbeDatabase(IHubDatabase inner) : base(inner)
        {
        }

        public IReadOnlyList<string> OrderOf(string characterId)
        {
            lock (gate)
                return order.TryGetValue(characterId, out List<string> l) ? l.ToList() : new List<string>();
        }

        private T Probe<T>(string method, IList<string> characters, string nonce, Func<T> call)
        {
            lock (gate)
            {
                foreach (string c in characters)
                {
                    active.TryGetValue(c, out int n);
                    if (n > 0)
                        Overlaps.Enqueue(method + " of " + c.Substring(0, 8) + " started while another call of the same character was running");
                    active[c] = n + 1;
                    if (nonce != null)
                    {
                        if (!order.TryGetValue(c, out List<string> l))
                            order[c] = l = new List<string>();
                        l.Add(nonce);
                    }
                }
            }
            try
            {
                Thread.Sleep(0);
                return call();
            }
            finally
            {
                lock (gate)
                    foreach (string c in characters)
                        active[c] = Math.Max(0, active[c] - 1);
            }
        }

        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) => Probe("Save", new[] { token.CharacterId }, set.Nonce, () => base.Save(token, expectedVersion, set, nowMs, ttlMs));
        public override DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) => Probe("RenewLease", new[] { token.CharacterId }, null, () => base.RenewLease(token, nowMs, ttlMs));
        public override CharacterRecord GetCharacterHeader(string characterId) => Probe("GetCharacterHeader", new[] { characterId }, null, () => base.GetCharacterHeader(characterId));
        public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
        {
            string[] ids = items.Select(i => i.Token.CharacterId).Distinct().ToArray();
            return Probe("SaveMany", ids, items[0].Set.Nonce, () => base.SaveMany(items, nowMs, ttlMs));
        }
    }

    [TestFixture]
    public class VerifyDistLaneTests
    {
        [Test]
        public void Verify_RequestsOfOneCharacter_NeverRunAtTheSameTime_EvenAcrossALinkFlap()
        {
            VerifyDistLaneProbeDatabase probe = null;
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile, WrapDb = raw => probe = new VerifyDistLaneProbeDatabase(raw) }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(a, acct, hero);
                LinkToken token = TestNode.TokenOf(g);
                long version = g.Character.Version;

                var gate = new ManualResetEventSlim(false);
                probe.BlockNextSave(hero.Id, gate);
                ulong saveId = a.Request(new RpcSave(token, version, Seed.Set("profile", "{\"slow\":1}")), 5000);
                Assert.IsTrue(probe.Blocked.Wait(5000), "the save is running inside the database");

                // the link flaps (same process: same incarnation, same generation)
                a.Disconnect();
                ConnectResult again = a.Connect();
                Assert.IsTrue(again.Connected, again.Outcome + " " + again.Detail);
                Assert.IsTrue(again.Welcome.Resumed, "a flap is a resumed registration");
                rig.WaitGate("city-1");
                LinkResolved state = a.ResolveAndWait(saveId, RpcOp.Save, 4000);
                Assert.IsNotNull(state);
                Assert.AreEqual(ResolveState.InFlight, state.State, "the save is still running");

                // the node asks other things about the same character while the save is still running (what a session layer does after it gave up on the save)
                ulong renewId = a.Request(new RpcRenewLease(token), 5000);
                ulong headerId = a.Request(new RpcGetCharacterHeader(hero.Id), 5000);
                a.WaitResponse(renewId, 1500);
                a.WaitResponse(headerId, 1500);
                IReadOnlyList<string> whileBlocked = probe.Overlaps;
                gate.Set();
                Assert.IsNotNull(a.WaitResponse(saveId, 8000), "the save ends");
                Assert.IsNotNull(a.WaitResponse(renewId, 8000));
                Assert.IsNotNull(a.WaitResponse(headerId, 8000));
                Assert.IsEmpty(probe.Overlaps, "CLUSTER_SPEC E2 'one in-order lane per character': WorkScheduler lanes belong to a LINK, so after a flap the new link's requests for a character run at once next to a request of the old link that is still running (" + string.Join("; ", probe.Overlaps) + ")");
            }
        }

        [Test]
        public void Verify_QueuedRequestsOfAClosedLink_AreTombstonedBeforeTheNewLinkIsServed_AndNeverRun()
        {
            VerifyDistLaneProbeDatabase probe = null;
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile, WrapDb = raw => probe = new VerifyDistLaneProbeDatabase(raw) }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(a, acct, hero);
                LinkToken token = TestNode.TokenOf(g);
                long version = g.Character.Version;
                var gate = new ManualResetEventSlim(false);
                probe.BlockNextSave(hero.Id, gate);
                ulong running = a.Request(new RpcSave(token, version, Seed.Set("profile", "{\"a\":1}")), 5000);
                Assert.IsTrue(probe.Blocked.Wait(5000));
                ulong queued1 = a.Request(new RpcSave(token, version, Seed.Set("profile", "{\"b\":1}")), 5000);
                ulong queued2 = a.Request(new RpcSave(token, version, Seed.Set("profile", "{\"c\":1}")), 5000);
                Assert.IsTrue(Wait.Until(() => rig.Core.Database.QueueDepth >= 2, 3000), "both are queued behind the running save in the character's lane");
                Assert.AreEqual(0, probe.Count("Save"), "the running save is still blocked before it reaches the provider");
                a.Disconnect();
                ConnectResult again = a.Connect();
                Assert.IsTrue(again.Connected && again.Welcome.Resumed);
                rig.WaitGate("city-1");
                Assert.AreEqual(ResolveState.NotExecuted, a.ResolveAndWait(queued1, RpcOp.Save).State, "a queued request of a closed link was tombstoned before the new link was served");
                Assert.AreEqual(ResolveState.NotExecuted, a.ResolveAndWait(queued2, RpcOp.Save).State);
                Assert.AreEqual(ResolveState.InFlight, a.ResolveAndWait(running, RpcOp.Save).State, "the running one finishes");
                gate.Set();
                Assert.IsTrue(Wait.Until(() => a.ResolveAndWait(running, RpcOp.Save, 2000)?.State == ResolveState.Executed, 8000));
                Thread.Sleep(300);
                Assert.AreEqual(1, probe.Count("Save"), "only the save that was running reached the database: the two tombstoned ones never did");
                Assert.AreEqual(version + 1, rig.RawDb.GetCharacter(hero.Id).Version, "exactly one of the three saves was applied");
                // a late arrival of a tombstoned id (the old link's bytes, a replay) never runs
                a.Request(new RpcSave(token, version + 1, Seed.Set("profile", "{\"late\":1}")), 5000, queued1);
                Thread.Sleep(300);
                Assert.AreEqual(1, probe.Count("Save"), "a tombstoned id that arrives again never runs");
            }
        }

        [Test]
        public void Verify_OnOneLink_RequestsOfACharacter_RunOneAtATime_InArrivalOrder_EvenWithTradesInBetween()
        {
            VerifyDistOrderProbeDatabase probe = null;
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile, WrapDb = raw => probe = new VerifyDistOrderProbeDatabase(raw) }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                const int Chars = 5, Per = 120;
                var tokens = new LinkToken[Chars];
                var ids = new string[Chars];
                for (int i = 0; i < Chars; i++)
                {
                    AccountRecord acct = rig.NewAccount();
                    CharacterRecord hero = rig.NewCharacter(acct);
                    LinkGrant g = rig.Enter(a, acct, hero, i + 1);
                    tokens[i] = TestNode.TokenOf(g);
                    ids[i] = hero.Id;
                }
                var sent = new ConcurrentBag<ulong>();
                var threads = new List<Thread>();
                for (int i = 0; i < Chars; i++)
                {
                    int ci = i;
                    var t = new Thread(() =>
                    {
                        var rng = new Random(ci * 17 + 5);
                        for (int n = 0; n < Per; n++)
                        {
                            string nonce = "c" + ci + "-" + n.ToString("D4");
                            double x = rng.NextDouble();
                            if (x < 0.8)
                                sent.Add(a.Request(new RpcSave(tokens[ci], 1, Seed.Set("profile", "{\"n\":" + n + "}", nonce)), 20_000));
                            else
                            {
                                int other = (ci + 1 + rng.Next(Chars - 1)) % Chars;
                                var items = new List<LinkSaveItem>
                                {
                                    new LinkSaveItem(tokens[ci], 1, Seed.Set("profile", "{}", "t" + ci + "-" + n.ToString("D4"))),
                                    new LinkSaveItem(tokens[other], 1, Seed.Set("profile", "{}", "u" + ci + "-" + n.ToString("D4"))),
                                };
                                sent.Add(a.Request(new RpcSaveMany(items), 20_000));
                            }
                        }
                    }) { IsBackground = true };
                    threads.Add(t);
                }
                foreach (Thread t in threads)
                    t.Start();
                foreach (Thread t in threads)
                    Assert.IsTrue(t.Join(60_000));
                foreach (ulong id in sent)
                    Assert.IsNotNull(a.WaitResponse(id, 30_000), "request " + id + " was never answered");
                Assert.IsEmpty(probe.Overlaps, "two calls of one character ran at the same time on ONE link: " + string.Join("; ", probe.Overlaps.Take(3)));
                for (int i = 0; i < Chars; i++)
                {
                    List<string> mine = probe.OrderOf(ids[i]).Where(nn => nn.StartsWith("c" + i + "-", StringComparison.Ordinal)).ToList();
                    List<string> sorted = mine.OrderBy(nn => nn, StringComparer.Ordinal).ToList();
                    Assert.AreEqual(sorted, mine, "the saves of character " + i + " reached the database in another order than the node sent them");
                }
            }
        }
    }

    // ====================================================================================================================================================
    // 4. A resolve must always be answered.
    // ====================================================================================================================================================
    [TestFixture]
    public class VerifyDistGateTests
    {
        [Test]
        public void Verify_EveryResolveThatArrivesBeforeTheReport_IsAnsweredWhenTheGateOpens()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile }))
            {
                TestNode n = rig.Node("city-1");
                ConnectResult c = n.Connect(null, false);
                Assert.IsTrue(c.Connected, c.Outcome + " " + c.Detail);
                const int Count = 100; // a node that flapped with 100 requests in flight asks about all of them (MaxInFlight is 128)
                for (ulong id = 1; id <= Count; id++)
                    n.Resolve(id, RpcOp.RenewLease);
                Thread.Sleep(300);
                n.SendReport();
                bool all = Wait.Until(() => n.All<LinkResolved>().Count >= Count, 3000);
                Assert.IsTrue(all, "DatabaseService.Resolve holds at most 64 resolves while the gate is closed and silently DROPS the rest: " + n.All<LinkResolved>().Count + " of " + Count + " answered 3 s after the gate opened");
            }
        }
    }

    // ====================================================================================================================================================
    // 5. Time: leases, the freeze rule, wall-clock steps, silent nodes that come back
    // ====================================================================================================================================================
    [TestFixture]
    public class VerifyDistTimeTests
    {
        [Test]
        public void Verify_ARepeatedGrant_IsNotLessFreshThanTheNodesFreezeRuleAssumes()
        {
            // SessionManager.Open trusts an AcquireLease grant as FRESH: ConfirmedMs is the send time and the player is frozen T_freeze (36 s) after it. The hub answers a repeat (the node already holds the lease: a lost answer, a hub restart)
            // with the lease AS STORED, not extended (DatabaseService.RepeatGrant), so the grant can carry far less than T_freeze: another node may take the character while this one still believes it is the authority.
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile, VirtualTime = true }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant first = rig.Enter(a, acct, hero, 1);
                rig.Advance(30_000); // the answer was lost; the player retries half a minute later
                rig.Grant(a, 2, acct, hero);
                LinkGrant second = TestNode.GrantOf(a.Call(new RpcAcquireLease(hero.Id, RealmIds.City)));
                Assert.AreEqual(first.Character.Lease.Epoch, second.Character.Lease.Epoch, "precondition: it is the same lease (a repeat)");
                long freeze = rig.Core.Context.Timing.FreezeMs;
                Assert.GreaterOrEqual(second.Character.Lease.RemainingMs, freeze,
                    "the hub's grant says the lease has " + second.Character.Lease.RemainingMs + " ms left, but the node will act for T_freeze = " + freeze + " ms after it sent the request: for " + (freeze - second.Character.Lease.RemainingMs) + " ms another node could hold the character while this one still plays it (INV-1)");
            }
        }

        [Test]
        public void Verify_AWallClockStepOnARunningHub_ChangesNothing()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile, VirtualTime = true }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                TestNode b = rig.ConnectedNode("city-2");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                rig.Enter(a, acct, hero, 1);
                rig.Time.StepWall(3_600_000); // an hour forward
                rig.Core.Registry.Sweep();
                rig.Grant(b, 1, acct, hero);
                LinkResponse stolen = b.Call(new RpcAcquireLease(hero.Id, RealmIds.City));
                Assert.AreEqual(DbStatus.Held, stolen.Status, "the hub's clock does not step: the lease is as live as before (" + TestNode.Describe(stolen) + ")");
                rig.Time.StepWall(-7_200_000); // two hours back
                rig.Grant(b, 2, acct, hero);
                Assert.AreEqual(DbStatus.Held, b.Call(new RpcAcquireLease(hero.Id, RealmIds.City)).Status);
            }
        }

        [Test]
        public void Verify_AForwardWallClockStepAcrossAHubRestart_DoesNotLetAnotherNodeTakeALiveLease()
        {
            // INV-7: 'a hub restart within budget causes no ... voided lease'. The lease expiry is a WALL-clock moment persisted in the database and the new hub anchors its clock on the wall clock again: an NTP step of the box (at boot, typically)
            // makes every lease older than it is. The node (monotonic clock only) still believes it holds the character for T_freeze.
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile, VirtualTime = true }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant ga = rig.Enter(a, acct, hero, 1);
                LinkToken ta = TestNode.TokenOf(ga);
                rig.Advance(2_000);
                Assert.AreEqual(DbStatus.Ok, a.Call(new RpcRenewLease(ta)).Status, "the holder renewed two seconds ago");
                rig.Time.StepWall(50_000); // the box's clock is corrected forward while the hub restarts (the monotonic clock did not move)
                rig.RestartHub();
                TestNode b = rig.ConnectedNode("city-2");
                rig.Grant(b, 1, acct, hero);
                LinkResponse r = b.Call(new RpcAcquireLease(hero.Id, RealmIds.City));
                Assert.AreEqual(DbStatus.Held, r.Status, "another node took a lease that its holder renewed two seconds ago (hub time), because the restarted hub read a wall clock that had stepped 50 s forward: " + TestNode.Describe(r));
            }
        }

        [Test]
        public void Verify_ASilentNodeThatReturnsAfterItsLeaseWasTaken_CanNeitherWriteNorRenewNorRead_AndIsLiveAgain()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile, VirtualTime = true }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                TestNode b = rig.ConnectedNode("city-2");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant ga = rig.Enter(a, acct, hero, 1);
                LinkToken ta = TestNode.TokenOf(ga);
                rig.Advance(46_000);
                Assert.AreEqual(NodeLiveness.Suspect, rig.Core.Registry.LivenessOf("city-1"), "silent for 46 s: suspect, not dead");
                rig.Grant(b, 1, acct, hero);
                LinkResponse rb = b.Call(new RpcAcquireLease(hero.Id, RealmIds.City));
                Assert.AreEqual(DbStatus.Ok, rb.Status, "the lease ran out: the other node takes the character (" + TestNode.Describe(rb) + ")");
                rig.Advance(10_000);
                Assert.AreEqual(NodeLiveness.Dead, rig.Core.Registry.LivenessOf("city-1"));

                // the node comes back (a long pause, a partition that healed) and goes on as if nothing had happened
                Assert.AreEqual(DbStatus.Fenced, a.Call(new RpcSave(ta, ga.Character.Version, Seed.Set("profile", "{\"stale\":1}"))).Status, "INV-6: a stale holder can never commit");
                Assert.AreEqual(DbStatus.Fenced, a.Call(new RpcRenewLease(ta)).Status);
                Assert.AreEqual(DbStatus.Fenced, a.Call(new RpcRelease(ta, ga.Character.Version, Seed.Set("profile", "{\"stale\":2}"))).Status);
                LinkResponse header = a.Call(new RpcGetCharacterHeader(hero.Id));
                Assert.AreEqual(RpcOutcome.Refused, header.Outcome, "the stale node may not read what it no longer holds (" + TestNode.Describe(header) + ")");
                CharacterRecord row = rig.RawDb.GetCharacter(hero.Id);
                Assert.AreEqual("city-2", row.Lease.Host.ServerId);
                Assert.AreEqual(ga.Character.Version, row.Version, "nothing of the stale node was stored");
                a.SendHeartbeat(1);
                Assert.IsTrue(Wait.Until(() => rig.Core.Registry.LivenessOf("city-1") == NodeLiveness.Live, 3000), "any message revives a node: dead alone never killed anything");
            }
        }

        [Test]
        public void Verify_ANodeThatNeverSawItsWelcome_IsNotMadeToWaitForItsOwnDeath_WhenTheHubRestartedMeanwhile()
        {
            // 'the same process asking again before it ever saw its Welcome: no second bump' is handled when the hub kept the node's record; after a hub restart the record is gone and the registration the DATABASE holds is the node's OWN (same incarnation):
            // NodeRegistry.Decide takes it for an earlier process that must be proven dead and answers Busy for T_dead.
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile }))
            {
                TestNode n = rig.Node("city-1");
                ConnectResult first = n.Connect();
                Assert.IsTrue(first.Connected, first.Outcome + " " + first.Detail);
                n.Disconnect();
                rig.RestartHub();
                n.Generation = 0; // the Welcome never arrived: the process does not know its generation
                ConnectResult again = n.Connect(0UL);
                Assert.IsTrue(again.Connected, "the second connection of the SAME incarnation was refused: " + again.Outcome + " " + again.Detail);
                Assert.AreEqual(first.Welcome.Generation, again.Welcome.Generation, "no second bump for the same process");
            }
        }
    }

    // ====================================================================================================================================================
    // helpers for the tests that run the real node side
    // ====================================================================================================================================================
    public static class VerifyDistNode
    {
        public sealed class Held
        {
            public string Id;
            public LeaseToken Token;
            public long Version;
        }

        public static NodeOptions OptionsFor(HubRig rig, NodeCredentials creds, Action<NodeOptions> tune = null)
        {
            var o = new NodeOptions
            {
                Hubs = new List<NodeEndpoint> { new NodeEndpoint("127.0.0.1", rig.Port) },
                PinnedHubKeys = new List<byte[]> { rig.Identity.Current.Public },
                Credentials = new StaticNodeCredentialsProvider(creds),
                TickMs = 5,
                StartupBudgetMs = 0,
                RefusalLimit = 0,
                WriteCallBudgetMs = 10_000,
                ControlCallBudgetMs = 5_000,
                OrphanTtlMs = 10_000,
                SnapshotRefreshMs = 10,
            };
            o.Transport = rig.NodeOptions();
            o.Transport.IdleTimeoutMs = 3_600_000;
            tune?.Invoke(o);
            return o;
        }

        public static NodeAgent Start(HubRig rig, string nodeId = "city-1", NodeRole role = NodeRole.City, uint serial = 1, Action<NodeOptions> tune = null)
        {
            var agent = new NodeAgent(OptionsFor(rig, rig.Mint(nodeId, role, serial), tune));
            agent.Start();
            Assert.IsTrue(agent.WaitForWelcome(10_000), "no Welcome from the real hub");
            rig.WaitGate(nodeId);
            return agent;
        }

        /// <summary>The account front's part of an enter: an open client connection and the hub's grant for it.</summary>
        public static string GrantFor(HubRig rig, NodeAgent agent, long callerKey, out string characterId)
        {
            AccountRecord acct = rig.NewAccount();
            CharacterRecord ch = rig.NewCharacter(acct);
            characterId = ch.Id;
            agent.Gateway.OpenClient(callerKey, "10.1.2.3", false);
            Assert.IsTrue(agent.Gateway.TryGetWireKey(callerKey, out long wire));
            Assert.IsTrue(Wait.Until(() => rig.Session(agent.NodeId) != null && rig.Session(agent.NodeId).Clients.IsOpen(wire)), "the client did not open at the hub");
            GrantIssue g = rig.Core.Grants.Issue(rig.Session(agent.NodeId), wire, acct.Id, ch.Id, 30_000);
            Assert.IsTrue(g.Issued, g.Refusal.ToString());
            return acct.Id;
        }

        public static Held Take(HubRig rig, NodeAgent agent, long callerKey)
        {
            GrantFor(rig, agent, callerKey, out string characterId);
            HostIdentity id = agent.Identity;
            DbResult<LeaseGrant> lease = agent.Database.AcquireLease(characterId, "x", new HostRef(id.ServerId, id.Generation, "city"), 0, 0);
            Assert.IsTrue(lease.IsOk, lease.ToString());
            return new Held { Id = characterId, Token = lease.Value.Token, Version = lease.Value.Record.Version };
        }

        /// <summary>A live session of the real SessionManager over the real remote database.</summary>
        public static LiveCharacter Open(HubRig rig, NodeAgent agent, SessionManager sm, long callerKey, out string characterId)
        {
            GrantFor(rig, agent, callerKey, out characterId);
            OpenResult open = sm.Open("pseudonym-" + callerKey, characterId, "city");
            Assert.IsTrue(open.IsOk, open.Status + " " + open.Message);
            return open.Session;
        }

        public static SaveSet Set(string nonce, string text)
        {
            var s = new SaveSet { Nonce = nonce };
            s.Sections["card"] = text;
            return s;
        }
    }
}
