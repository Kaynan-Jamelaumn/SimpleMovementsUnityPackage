#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// A virtual-time rig for the session layer: one in-memory database, one account, a wall clock and (optionally) a separate monotonic clock. Every test builds its own, so nothing is shared.
    /// </summary>
    public sealed class SessionRig : IDisposable
    {
        public readonly ManualClock Clock = new ManualClock();
        public readonly ICharacterDatabase Inner = LocalFileDatabase.OpenInMemory();
        public readonly AccountRecord Account;
        public readonly PersistenceOptions Options = new PersistenceOptions { LeaseTtlMs = 45_000, RenewIntervalMs = 15_000, RetryIntervalMs = 2_000, TransferTtlMs = 60_000, RedirectTtlMs = 20_000 };

        public SessionRig()
        {
            Account = Inner.CreateAccount("rig", "hash", Clock.NowMs).Value;
        }

        public CharacterRecord NewChar(string name, int items = 10) =>
            Inner.CreateCharacter(Account.Id, name, new Dictionary<string, string> { { "inv", items.ToString(CultureInfo.InvariantCulture) }, { "card", name } }, 0, Clock.NowMs).Value;

        public static Dictionary<string, string> Inv(int n) => new Dictionary<string, string> { { "inv", n.ToString(CultureInfo.InvariantCulture) } };

        public int Stored(CharacterRecord c) => int.Parse(Inner.GetCharacter(c.Id).Section("inv"), CultureInfo.InvariantCulture);

        public void Dispose() => Inner.Dispose();
    }

    /// <summary>
    /// A wrapper that tells a hook before and after every NODE call (the ones <see cref="SessionManager"/> makes), counts them per operation, and checks that each one is made inside a session cell
    /// (DESIGN2 3.6: every DB call for a character runs in its cell).
    /// </summary>
    public class SpyDatabase : DelegatingDatabase
    {
        public readonly ConcurrentDictionary<string, int> Calls = new ConcurrentDictionary<string, int>();
        public Action<string> Before;
        public Action<string> After;
        public bool RequireCell;
        public int OutsideCell;

        public SpyDatabase(ICharacterDatabase inner) : base(inner) { }

        public int Count(string op) => Calls.TryGetValue(op, out int n) ? n : 0;

        private T Spy<T>(string op, Func<T> call)
        {
            Calls.AddOrUpdate(op, 1, (_, n) => n + 1);
            if (RequireCell && op != "RegisterHost" && !SessionManager.InsideSessionCell)   // registering a host is not a call for a character
                Interlocked.Increment(ref OutsideCell);
            Before?.Invoke(op);
            T r = call();
            After?.Invoke(op);
            return r;
        }

        public override DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs) => Spy("AcquireLease", () => base.AcquireLease(characterId, accountId, host, nowMs, ttlMs));
        public override DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) => Spy("RenewLease", () => base.RenewLease(token, nowMs, ttlMs));
        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) => Spy("Save", () => base.Save(token, expectedVersion, set, nowMs, ttlMs));
        public override DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs) => Spy("Release", () => base.Release(token, expectedVersion, finalSet, nowMs));
        public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs) => Spy("SaveMany", () => base.SaveMany(items, nowMs, ttlMs));
        public override DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection) => Spy("BeginTransfer", () => base.BeginTransfer(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, protection));
        public override DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash) => Spy("AcceptTransfer", () => base.AcceptTransfer(characterId, transferId, destHost, nowMs, ttlMs, presentedHash));
        public override DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs) => Spy("AbortTransfer", () => base.AbortTransfer(token, transferId, nowMs, ttlMs));
        public override CharacterRecord GetCharacter(string characterId) => Spy("GetCharacter", () => base.GetCharacter(characterId));
        public override CharacterRecord GetCharacterHeader(string characterId) => Spy("GetCharacterHeader", () => base.GetCharacterHeader(characterId));
        public override long RegisterHost(string serverId, long nowMs) => Spy("RegisterHost", () => base.RegisterHost(serverId, nowMs));
    }

    /// <summary>
    /// What a node is given in a cluster: ONLY <see cref="INodeDatabase"/>. There is no RegisterHost and no account call on this type, so a node that misuses its handle fails to compile instead of throwing in the game.
    /// </summary>
    public sealed class NodeView : INodeDatabase
    {
        private readonly INodeDatabase inner;

        public NodeView(INodeDatabase inner) { this.inner = inner; }

        public string ProviderName => "node-view(" + inner.ProviderName + ")";
        public void Dispose() { }
        public DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs) => inner.AcquireLease(characterId, accountId, host, nowMs, ttlMs);
        public DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) => inner.RenewLease(token, nowMs, ttlMs);
        public DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) => inner.Save(token, expectedVersion, set, nowMs, ttlMs);
        public DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs) => inner.Release(token, expectedVersion, finalSet, nowMs);
        public DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs) => inner.SaveMany(items, nowMs, ttlMs);
        public DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection) => inner.BeginTransfer(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, protection);
        public DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash) => inner.AcceptTransfer(characterId, transferId, destHost, nowMs, ttlMs, presentedHash);
        public DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs) => inner.AbortTransfer(token, transferId, nowMs, ttlMs);
        public CharacterRecord GetCharacter(string characterId) => inner.GetCharacter(characterId);
        public CharacterRecord GetCharacterHeader(string characterId) => inner.GetCharacterHeader(characterId);
        public void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs) => inner.Audit(kind, characterId, accountId, serverId, detail, nowMs);
    }

    /// <summary>The settings, the clocks and the identity of a session manager (DESIGN2 3.2 node side, 3.3).</summary>
    public class SessionTimeTests
    {
        private SessionRig rig;

        [SetUp]
        public void SetUp() => rig = new SessionRig();

        [TearDown]
        public void TearDown() => rig.Dispose();

        // ---------------------------------------------------------------- settings validation
        [Test]
        public void TheDefaultOptions_AreSafe()
        {
            Assert.IsEmpty(new PersistenceOptions().Validate());
            Assert.IsEmpty(rig.Options.Validate());
        }

        [Test]
        public void TheFreezeThreshold_MustLeaveTheDriftAllowanceBeforeTheLeaseEnds()
        {
            var o = new PersistenceOptions { LeaseTtlMs = 45_000, RenewIntervalMs = 15_000, FreezeThresholdMs = 45_000 };
            Assert.IsNotEmpty(o.Validate(), "freezing exactly when the lease ends leaves no margin for two clocks of different rates");
            Assert.Throws<ArgumentException>(() => new SessionManager(rig.Inner, "s", rig.Clock, o));
            o.FreezeThresholdMs = 45_000 - o.EffectiveDriftAllowanceMs;
            Assert.IsEmpty(o.Validate(), "freeze + drift == lease is the boundary and is allowed");
            o.FreezeThresholdMs += 1;
            Assert.IsNotEmpty(o.Validate(), "one millisecond past the boundary is not");
            o.FreezeThresholdMs = 30_000;
            o.DriftAllowanceMs = 20_000;
            Assert.IsNotEmpty(o.Validate(), "an explicit drift allowance counts too");
        }

        [Test]
        public void TheOtherTimingRelations_AreChecked()
        {
            Assert.IsNotEmpty(new PersistenceOptions { LeaseTtlMs = 40_000, RenewIntervalMs = 15_000 }.Validate(), "the lease must be three renew intervals (one lost renewal must not cost it)");
            Assert.IsNotEmpty(new PersistenceOptions { LeaseTtlMs = 45_000, RenewIntervalMs = 15_000, FreezeThresholdMs = 10_000 }.Validate(), "an idle player would freeze between two renewals");
            Assert.IsNotEmpty(new PersistenceOptions { RetryIntervalMs = 0 }.Validate());
            Assert.IsNotEmpty(new PersistenceOptions { RedirectTtlMs = 0 }.Validate());
            Assert.IsNotEmpty(new PersistenceOptions { BackoffMaxMs = 100, RetryIntervalMs = 2_000 }.Validate());
            Assert.IsNotEmpty(new PersistenceOptions { MaxCloseConflicts = 0 }.Validate());
            var settingsLike = new PersistenceOptions { LeaseTtlMs = 10_000, RenewIntervalMs = 3_333, RetryIntervalMs = 2_000, TransferTtlMs = 10_000 };
            Assert.IsEmpty(settingsLike.Validate(), "the smallest lease the Persistence Settings allow (10 s) with its derived renew interval");
        }

        // ---------------------------------------------------------------- monotonic time
        [Test]
        public void TheWallClockStepping_ChangesNoIntervalOfTheSessionLayer()
        {
            var wall = new ManualClock();
            var mono = new ManualMonotonicClock();
            var spy = new SpyDatabase(rig.Inner);
            var server = new SessionManager(spy, "srv", wall, rig.Options, mono);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
            wall.Advance(3_600_000);   // the operator sets the clock an hour forward
            server.Pump();
            Assert.AreEqual(0, spy.Count("RenewLease"), "an hour of wall time is no reason to renew: no monotonic time passed");
            Assert.IsFalse(server.IsAuthorityDoubtful(s));
            wall.NowMs -= 7_200_000;   // and then two hours back
            server.Pump();
            Assert.AreEqual(0, spy.Count("RenewLease"));
            mono.Advance(rig.Options.RenewIntervalMs);
            server.Pump();
            Assert.AreEqual(1, spy.Count("RenewLease"), "the monotonic interval is what counts");
        }

        [Test]
        public void AuthorityIsDoubtful_ByMonotonicTimeOnly()
        {
            var wall = new ManualClock();
            var mono = new ManualMonotonicClock();
            var flaky = new FlakyDatabase(rig.Inner);
            var server = new SessionManager(flaky, "srv", wall, rig.Options, mono);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
            flaky.Down = true;
            wall.Advance(-3_600_000);
            mono.Advance(rig.Options.EffectiveFreezeThresholdMs);
            Assert.IsFalse(server.IsAuthorityDoubtful(s), "exactly at the threshold: not yet");
            mono.Advance(1);
            Assert.IsTrue(server.IsAuthorityDoubtful(s));
            wall.Advance(7_200_000);
            Assert.IsTrue(server.IsAuthorityDoubtful(s), "stepping the wall clock cannot un-doubt a session");
            flaky.Down = false;
            mono.Advance(rig.Options.RenewIntervalMs);
            server.Pump();
            Assert.IsFalse(server.IsAuthorityDoubtful(s), "a renewal that the database answered");
        }

        [Test]
        public void TheConfirmation_IsStampedBeforeTheRequestIsSent_OnEveryPath()
        {
            var wall = new ManualClock();
            var mono = new ManualMonotonicClock();
            var spy = new SpyDatabase(rig.Inner);
            long answerTakes = 12_000;
            spy.After = op => { if (op != "GetCharacter") mono.Advance(answerTakes); };
            var server = new SessionManager(spy, "srv", wall, rig.Options, mono);
            CharacterRecord c = rig.NewChar("Aria");

            long t = mono.NowMs;
            LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
            Assert.AreEqual(t, s.ConfirmedMs, "open: the time before the request, not the time the answer came back");

            t = mono.NowMs;
            Assert.IsTrue(server.Save(s, SessionRig.Inv(11)).IsOk);
            Assert.AreEqual(t, s.ConfirmedMs, "save");

            mono.Advance(rig.Options.RenewIntervalMs);
            t = mono.NowMs;
            server.Pump();
            Assert.AreEqual(t, s.ConfirmedMs, "renew");

            t = mono.NowMs;
            Assert.IsTrue(server.BeginTransfer(s, RealmIds.World, SessionRig.Inv(12)).IsOk);
            Assert.AreEqual(t, s.ConfirmedMs, "begin transfer");

            t = mono.NowMs + answerTakes;   // an accept's grant may be the replay of an earlier one: the proof is a renewal sent after the accept's answer came back
            Assert.IsTrue(server.CompleteTransfer(s, RealmIds.World).IsOk);
            Assert.AreEqual(t, s.ConfirmedMs, "complete transfer (accept, then proven by a renewal): stamped before the renewal's request");

            Assert.IsTrue(server.BeginTransfer(s, RealmIds.City, SessionRig.Inv(13)).IsOk);
            t = mono.NowMs + answerTakes;
            Assert.IsTrue(server.AbortTransfer(s).IsOk);
            Assert.AreEqual(t, s.ConfirmedMs, "abort transfer (proven by a renewal)");

        }

        [Test]
        public void AMutantThatConfirmsWhenTheAnswerArrives_IsCaughtBySlowAnswers()
        {
            var wall = new ManualClock();
            var mono = new ManualMonotonicClock();
            var spy = new SpyDatabase(rig.Inner);
            spy.After = op => { if (op == "Save") mono.Advance(20_000); };
            var server = new SessionManager(spy, "srv", wall, rig.Options, mono);
            LiveCharacter s = server.Open(rig.Account.Id, rig.NewChar("Aria").Id, RealmIds.City).Session;
            long t = mono.NowMs;
            server.Save(s, SessionRig.Inv(11));
            Assert.AreEqual(t, s.ConfirmedMs, "the real implementation stamps the time before the request");
            server.Mutations = SessionMutations.ConfirmAfterAnswer;
            t = mono.NowMs;
            server.Save(s, SessionRig.Inv(12));
            Assert.AreNotEqual(t, s.ConfirmedMs, "the mutant stamps the answer's time: this very assertion is what the suite uses to catch it");
            Assert.Greater(s.ConfirmedMs, t);
        }

        // ---------------------------------------------------------------- host identity
        [Test]
        public void ANodeIsGivenItsIdentity_AndNeverRegistersItself()
        {
            var spy = new SpyDatabase(rig.Inner);
            long generation = rig.Inner.RegisterHost("city-7", rig.Clock.NowMs);   // the hub did this inside node authentication
            var identity = new HostIdentity("city-7", generation, Ids.New());
            var server = SessionManager.Adopt(new NodeView(spy), identity, rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Aria");
            OpenResult r = server.Open(rig.Account.Id, c.Id, RealmIds.City);
            Assert.IsTrue(r.IsOk, r.Message);
            Assert.AreEqual(0, spy.Count("RegisterHost"), "an adopted identity is never registered by the node");
            Assert.AreEqual("city-7", r.Session.Token.Host.ServerId);
            Assert.AreEqual(generation, r.Session.Token.Host.Generation);
            Assert.AreEqual(identity.Incarnation, server.Host.Incarnation);
            Assert.AreEqual(generation, server.Generation);
            Assert.IsTrue(server.Save(r.Session, SessionRig.Inv(11)).IsOk);
            Assert.AreEqual(11, rig.Stored(c));
        }

        [Test]
        public void AnAdoptedGenerationThatTheDatabaseHasMovedPast_CannotWrite()
        {
            long g1 = rig.Inner.RegisterHost("city-7", rig.Clock.NowMs);
            var server = SessionManager.Adopt(new NodeView(rig.Inner), new HostIdentity("city-7", g1, Ids.New()), rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
            rig.Inner.RegisterHost("city-7", rig.Clock.NowMs);   // the hub fenced this incarnation: a newer generation exists
            SaveOutcome r = server.Save(s, SessionRig.Inv(99));
            Assert.AreEqual(DbStatus.Fenced, r.Status, "INV-6: a node with a stale generation can never commit");
            Assert.AreEqual(SessionState.Lost, s.State);
            Assert.AreEqual(10, rig.Stored(c));
        }

        [Test]
        public void TheSingleProcessConstructor_StillRegistersItself()
        {
            var spy = new SpyDatabase(rig.Inner);
            var server = new SessionManager(spy, "main", rig.Clock, rig.Options);
            Assert.AreEqual(1, spy.Count("RegisterHost"));
            Assert.AreEqual(1, server.Generation);
            Assert.IsNotEmpty(server.Host.Incarnation);
            var second = new SessionManager(spy, "main", rig.Clock, rig.Options);
            Assert.AreEqual(2, second.Generation);
            Assert.AreNotEqual(server.Host.Incarnation, second.Host.Incarnation);
        }

        [Test]
        public void HostIdentity_RefusesNonsense()
        {
            Assert.Throws<ArgumentException>(() => new HostIdentity("", 1, "x"));
            Assert.Throws<ArgumentOutOfRangeException>(() => new HostIdentity("a", 0, "x"));
            Assert.Throws<ArgumentException>(() => new SessionManager(rig.Inner, " ", rig.Clock));
        }
    }

    /// <summary>Conflicts, throttling, unanswered acquires and lost sessions (DESIGN2 3.7 node side, experiments E5, E7, E10).</summary>
    public class SessionConflictTests
    {
        private SessionRig rig;
        private FlakyDatabase flaky;
        private SessionManager server;

        [SetUp]
        public void SetUp()
        {
            rig = new SessionRig();
            flaky = new FlakyDatabase(rig.Inner);
            server = new SessionManager(flaky, "srv-1", rig.Clock, rig.Options);
        }

        [TearDown]
        public void TearDown() => rig.Dispose();

        private LiveCharacter Open(CharacterRecord c, SessionManager on = null) => (on ?? server).Open(rig.Account.Id, c.Id, RealmIds.City).Session;

        // ---------------------------------------------------------------- E5 and its neighbours
        [Test]
        public void AnAbandonedWriteThatLandsLate_IsAdoptedByItsNonce_AndTheSessionGoesOn()
        {
            var abandon = new AbandonedWriteDatabase(rig.Inner);
            var x = new SessionManager(abandon, "city-1", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c, x);
            abandon.Armed = true;
            Assert.AreEqual(DbStatus.Unavailable, x.Save(s, SessionRig.Inv(11)).Status);
            SaveOutcome second = x.Save(s, SessionRig.Inv(12));
            Assert.IsTrue(second.IsOk, "the conflict was explained by our own late write and the newer capture was sent: " + second.Message);
            Assert.AreEqual(12, rig.Stored(c));
            Assert.AreEqual(3, rig.Inner.GetCharacter(c.Id).Version, "the abandoned write once, the newer one once: nothing twice");
            Assert.AreEqual(SessionState.Active, s.State);
            Assert.AreEqual(1, x.Stats.Adopted);
        }

        [Test]
        public void AnAbandonedWrite_WhoseCaptureIsTheLastOne_LeavesNothingToSend()
        {
            var abandon = new AbandonedWriteDatabase(rig.Inner);
            var x = new SessionManager(abandon, "city-1", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c, x);
            abandon.Armed = true;
            Assert.AreEqual(DbStatus.Unavailable, x.Save(s, SessionRig.Inv(11)).Status);
            SaveOutcome again = x.Save(s, SessionRig.Inv(11));   // the same capture again: the abandoned write already carries it
            Assert.IsTrue(again.IsOk, again.Message);
            Assert.AreEqual(2, rig.Inner.GetCharacter(c.Id).Version);
            Assert.AreEqual("11", s.SavedSection("inv"));
        }

        [Test]
        public void AConflictThatNoWriteOfTheSessionExplains_WhileTheLeaseIsStillItsOwn_IsTwoWriters_AndNeverALoop()
        {
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c);
            var alarms = new List<string>();
            var lost = new List<LiveCharacter>();
            server.Alarm += (ls, text) => alarms.Add(text);
            server.SessionLost += lost.Add;
            // somebody else writes the character with THIS session's token (a duplicated process, a bug): the version moves and no nonce of ours is there
            Assert.IsTrue(rig.Inner.Save(s.Token, s.Version, SaveSet.Of("intruder", SessionRig.Inv(5)), rig.Clock.NowMs, 45_000).IsOk);
            int callsBefore = flaky.Calls;
            SaveOutcome r = server.Save(s, SessionRig.Inv(11));
            Assert.AreEqual(DbStatus.Conflict, r.Status);
            Assert.AreEqual(SessionState.Lost, s.State, "two writers: the session stops");
            Assert.AreEqual(1, alarms.Count, "and an alarm is raised once");
            StringAssert.Contains("another writer", s.LostReason);
            Assert.AreEqual(1, lost.Count);
            Assert.LessOrEqual(flaky.Calls - callsBefore, 3, "one write, one read: never a loop");
            Assert.AreEqual(5, rig.Stored(c), "the session wrote nothing over the intruder");
            callsBefore = flaky.Calls;
            Assert.AreEqual(DbStatus.Fenced, server.Save(s, SessionRig.Inv(12)).Status);
            Assert.AreEqual(callsBefore, flaky.Calls, "a lost session does not even ask the database");
        }

        [Test]
        public void AConflictAfterTheLeaseWasTakenElsewhere_IsALoss_NotAnAlarm()
        {
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c);
            var alarms = new List<string>();
            server.Alarm += (ls, text) => alarms.Add(text);
            rig.Clock.Advance(rig.Options.LeaseTtlMs + 1);
            var other = new SessionManager(flaky, "srv-2", rig.Clock, rig.Options);
            Open(c, other);
            Assert.AreEqual(DbStatus.Fenced, server.Save(s, SessionRig.Inv(11)).Status);
            Assert.AreEqual(0, alarms.Count);
            Assert.AreEqual(SessionState.Lost, s.State);
        }

        [Test]
        public void OnlyTheLastEightUnansweredWrites_AreRemembered()
        {
            Assert.AreEqual(8, SessionManager.RecentNonces);
            // nine unanswered writes ("Before"-faults with an unknown outcome are the worst case: none is stored); the table never grows past eight
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c);
            flaky.Decide = op => op == "Save" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            // each of these IS stored (After), so the next save's reconcile adopts it: the table is cleared every time and cannot grow
            for (int i = 0; i < 12; i++)
            {
                Assert.AreEqual(DbStatus.Unavailable, server.Save(s, SessionRig.Inv(20 + i)).Status);
                flaky.Decide = null;
                Assert.IsTrue(server.Save(s, SessionRig.Inv(20 + i)).IsOk);
                flaky.Decide = op => op == "Save" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            }
            Assert.AreEqual(31, rig.Stored(c));
            Assert.AreEqual(SessionState.Active, s.State);
        }

        // ---------------------------------------------------------------- Throttled / Denied are not terminal
        private sealed class StatusDatabase : DelegatingDatabase
        {
            public DbStatus? Force;
            public int Hits;

            public StatusDatabase(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
            {
                if (Force.HasValue) { Hits++; return DbResult<long>.Fail(Force.Value, "forced"); }
                return base.Save(token, expectedVersion, set, nowMs, ttlMs);
            }

            public override DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs)
            {
                if (Force.HasValue) { Hits++; return Force.Value; }
                return base.RenewLease(token, nowMs, ttlMs);
            }

            public override DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs)
            {
                if (Force.HasValue) { Hits++; return Force.Value; }
                return base.Release(token, expectedVersion, finalSet, nowMs);
            }

            public override DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection)
            {
                if (Force.HasValue) { Hits++; return DbResult<TransferTicket>.Fail(Force.Value, "forced"); }
                return base.BeginTransfer(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, protection);
            }
        }

        [TestCase(DbStatus.Throttled)]
        [TestCase(DbStatus.Denied)]
        [TestCase(DbStatus.TooLarge)]
        [TestCase(DbStatus.PolicyViolation)]
        public void ARefusalThatSaysNothingAboutTheLease_NeverLosesTheSession(DbStatus status)
        {
            var forced = new StatusDatabase(rig.Inner);
            var x = new SessionManager(forced, "srv-1", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c, x);
            var lost = new List<LiveCharacter>();
            x.SessionLost += lost.Add;
            forced.Force = status;
            Assert.AreEqual(status, x.Save(s, SessionRig.Inv(11)).Status);
            rig.Clock.Advance(rig.Options.RenewIntervalMs + 1);
            x.Pump();
            Assert.AreEqual(status, x.BeginTransfer(s, RealmIds.World, SessionRig.Inv(12)).Status);
            Assert.AreEqual(SessionState.Active, s.State);
            Assert.AreEqual(0, lost.Count);
            forced.Force = null;
            Assert.IsTrue(x.Save(s, SessionRig.Inv(11)).IsOk, "and the next call works");
            Assert.AreEqual(11, rig.Stored(c));
        }

        [Test]
        public void AThrottledRenewal_IsBackedOff_NotHammered()
        {
            var forced = new StatusDatabase(rig.Inner);
            var x = new SessionManager(forced, "srv-1", rig.Clock, rig.Options);
            LiveCharacter s = Open(rig.NewChar("Aria"), x);
            forced.Force = DbStatus.Throttled;
            rig.Clock.Advance(rig.Options.RenewIntervalMs + 1);
            for (int i = 0; i < 10; i++)
                x.Pump();   // ten pumps at the same instant
            Assert.AreEqual(1, forced.Hits, "one attempt, then the back-off");
            rig.Clock.Advance(rig.Options.RetryIntervalMs + 1);
            x.Pump();
            Assert.AreEqual(2, forced.Hits);
            Assert.AreEqual(SessionState.Active, s.State);
        }

        [Test]
        public void ALogoutThatIsRefused_BacksOffAndKeepsTheFinalState()
        {
            var forced = new StatusDatabase(rig.Inner);
            var x = new SessionManager(forced, "srv-1", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c, x);
            forced.Force = DbStatus.Throttled;
            Assert.AreEqual(DbStatus.Throttled, x.Close(s, SessionRig.Inv(5)).Status);
            Assert.AreEqual(SessionState.Closing, s.State);
            int hits = forced.Hits;
            for (int i = 0; i < 5; i++)
                x.Pump();
            Assert.AreEqual(hits, forced.Hits, "not retried before the back-off is over");
            long waited = 0;
            long lastDelay = 0;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                long start = rig.Clock.NowMs;
                int before = forced.Hits;
                while (forced.Hits == before)
                {
                    rig.Clock.Advance(500);
                    x.Pump();
                    Assert.Less(rig.Clock.NowMs - start, 120_000, "it must be retried at some point");
                }
                long delay = rig.Clock.NowMs - start;
                if (attempt > 0)
                    Assert.GreaterOrEqual(delay, lastDelay, "the delays never shrink");
                lastDelay = delay;
                waited += delay;
            }
            Assert.Greater(lastDelay, rig.Options.RetryIntervalMs, "and they grow");
            Assert.LessOrEqual(lastDelay, rig.Options.BackoffMaxMs + 500);
            forced.Force = null;
            rig.Clock.Advance(rig.Options.BackoffMaxMs + 1);
            Assert.AreEqual(0, x.Pump());
            Assert.AreEqual(5, rig.Stored(c), "the final state is stored when the database is willing again");
        }

        [Test]
        public void ThrottledExceptions_AreNotUnknownOutcomes()
        {
            var flakyThrottle = new FlakyThrottleDatabase(rig.Inner);
            var x = new SessionManager(flakyThrottle, "srv-1", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c, x);
            flakyThrottle.Throw = true;
            Assert.AreEqual(DbStatus.Unavailable, x.Save(s, SessionRig.Inv(11)).Status);
            flakyThrottle.Throw = false;
            int reads = flakyThrottle.Reads;
            Assert.IsTrue(x.Save(s, SessionRig.Inv(11)).IsOk);
            Assert.AreEqual(reads, flakyThrottle.Reads, "a shed call was never executed: nothing to look up");
            Assert.AreEqual(2, rig.Inner.GetCharacter(c.Id).Version);
        }

        private sealed class FlakyThrottleDatabase : DelegatingDatabase
        {
            public bool Throw;
            public int Reads;

            public FlakyThrottleDatabase(ICharacterDatabase inner) : base(inner) { }

            public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
            {
                if (Throw)
                    throw new DbThrottledException("the hub's queue is full");
                return base.Save(token, expectedVersion, set, nowMs, ttlMs);
            }

            public override CharacterRecord GetCharacter(string characterId)
            {
                Reads++;
                return base.GetCharacter(characterId);
            }
        }

        // ---------------------------------------------------------------- the logout that cannot be stored
        private sealed class ConflictOnReleaseDatabase : DelegatingDatabase
        {
            public int Releases;
            public bool Intrude;

            public ConflictOnReleaseDatabase(ICharacterDatabase inner) : base(inner) { }

            public override DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs)
            {
                Releases++;
                return DbStatus.Conflict;
            }
        }

        [Test]
        public void ALogoutRefusedWithConflictsForever_GivesUp_RaisesAnAlarm_AndStopsHammering()
        {
            var conflict = new ConflictOnReleaseDatabase(rig.Inner);
            var x = new SessionManager(conflict, "srv-1", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c, x);
            var alarms = new List<string>();
            x.Alarm += (ls, t) => alarms.Add(t);
            x.Close(s, SessionRig.Inv(5));
            for (int i = 0; i < 400 && s.State == SessionState.Closing; i++)
            {
                rig.Clock.Advance(1_000);
                x.Pump();
            }
            Assert.AreEqual(SessionState.Lost, s.State, "after N conflicts it gives up instead of looping for ever");
            Assert.AreEqual(rig.Options.MaxCloseConflicts, conflict.Releases);
            Assert.AreEqual(1, alarms.Count);
            Assert.IsNull(x.Find(c.Id), "and forgets the session");
        }

        [Test]
        public void ALogoutWhoseConflictIsOurOwnLateWrite_IsAdopted_AndStored()
        {
            var abandon = new AbandonedWriteDatabase(rig.Inner);
            var x = new SessionManager(abandon, "srv-1", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c, x);
            abandon.Armed = true;
            Assert.AreEqual(DbStatus.Unavailable, x.Save(s, SessionRig.Inv(11)).Status);
            SaveOutcome closed = x.Close(s, SessionRig.Inv(99));
            for (int i = 0; i < 10 && s.State != SessionState.Closed; i++)
            {
                rig.Clock.Advance(2_100);
                x.Pump();
            }
            Assert.AreEqual(SessionState.Closed, s.State, closed.Message);
            Assert.AreEqual(99, rig.Stored(c));
            Assert.IsNull(rig.Inner.GetCharacter(c.Id).Lease);
        }

        // ---------------------------------------------------------------- E7: an unanswered acquire
        [Test]
        public void ALostAcquireAnswer_IsTakenBackByTheSameProcess()
        {
            var lostAnswer = new LostAcquireAnswerDatabase(rig.Inner) { Armed = true };
            var x = new SessionManager(lostAnswer, "city-1", rig.Clock, rig.Options);
            CharacterRecord c = rig.NewChar("Aria");
            Assert.AreEqual(DbStatus.Unavailable, x.Open(rig.Account.Id, c.Id, RealmIds.City).Status);
            OpenResult retry = x.Open(rig.Account.Id, c.Id, RealmIds.City);
            Assert.IsTrue(retry.IsOk, retry.Status + " " + retry.Message);
            Assert.IsTrue(x.Save(retry.Session, SessionRig.Inv(11)).IsOk);
            Assert.AreEqual(11, rig.Stored(c));
            Assert.AreEqual(1, rig.Inner.GetCharacter(c.Id).Epoch, "the lease it had is the lease it uses: no epoch was spent");
        }

        [Test]
        public void TheTakeBack_NeedsAnUnansweredAcquire_ARealmMatch_AndNobodyElsesLease()
        {
            CharacterRecord c = rig.NewChar("Aria");
            // 1. no marker: the lease of an earlier session of this same process (which is lost to the game) is not adopted
            var spy = new SpyDatabase(rig.Inner);
            var x = new SessionManager(spy, "city-1", rig.Clock, rig.Options);
            LiveCharacter first = Open(c, x);
            x.Detach(first);   // the game forgot it without releasing (a bug): no marker exists
            OpenResult again = x.Open(rig.Account.Id, c.Id, RealmIds.City);
            Assert.AreEqual(DbStatus.Held, again.Status, "without an unanswered acquire of ours, a lease is not ours to take back");
            // 2. a marker for another realm does not adopt
            rig.Clock.Advance(rig.Options.LeaseTtlMs + 1);
            CharacterRecord d = rig.NewChar("Bryn");
            var lostAnswer = new LostAcquireAnswerDatabase(rig.Inner) { Armed = true };
            var y = new SessionManager(lostAnswer, "city-2", rig.Clock, rig.Options);
            Assert.AreEqual(DbStatus.Unavailable, y.Open(rig.Account.Id, d.Id, RealmIds.City).Status);
            Assert.AreEqual(DbStatus.Held, y.Open(rig.Account.Id, d.Id, RealmIds.World).Status, "the lease is for the city realm, the retry asks for the world");
            // 3. a marker whose lease went to somebody else is not adopted
            CharacterRecord e = rig.NewChar("Cleo");
            var lost2 = new LostAcquireAnswerDatabase(rig.Inner) { Armed = true };
            var z = new SessionManager(lost2, "city-3", rig.Clock, rig.Options);
            Assert.AreEqual(DbStatus.Unavailable, z.Open(rig.Account.Id, e.Id, RealmIds.City).Status);
            rig.Clock.Advance(rig.Options.LeaseTtlMs + 1);
            var thief = new SessionManager(rig.Inner, "city-4", rig.Clock, rig.Options);
            Assert.IsTrue(thief.Open(rig.Account.Id, e.Id, RealmIds.City).IsOk);
            Assert.AreEqual(DbStatus.Held, z.Open(rig.Account.Id, e.Id, RealmIds.City).Status, "somebody else holds it now");
            Assert.AreEqual(DbStatus.Held, z.Open(rig.Account.Id, e.Id, RealmIds.City).Status, "and the marker was spent");
        }

        // ---------------------------------------------------------------- E10: a lost session is level-triggered
        [Test]
        public void ALostSession_IsStillVisible_WhenItsEventHandlerThrew()
        {
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c);
            int raised = 0;
            var log = new List<string>();
            server.Log = log.Add;
            server.SessionLost += ls => { raised++; throw new InvalidOperationException("Unity API called from a worker thread"); };
            rig.Inner.RegisterHost("srv-1", rig.Clock.NowMs);
            server.Save(s, SessionRig.Inv(11));
            Assert.AreEqual(1, raised);
            Assert.IsTrue(s.IsLost);
            Assert.IsTrue(server.IsAuthorityDoubtful(s), "level-triggered");
            Assert.AreEqual(1, server.Stats.EventFaults, "the swallowed failure is counted");
            Assert.IsTrue(log.Exists(l => l.Contains("handler failed")), "and logged");
            CollectionAssert.Contains(server.LostSessions(), s);
            Assert.Greater(s.LostAtMs, 0, "a watchdog can tell how long it has been lost");
            server.Pump();
            Assert.AreEqual(1, raised, "the event is raised once");
        }

        [Test]
        public void ASecondHandlerStillRuns_WhenTheFirstOneThrows()
        {
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c);
            int second = 0;
            server.SessionLost += ls => throw new InvalidOperationException("first");
            server.SessionLost += ls => second++;
            rig.Inner.RegisterHost("srv-1", rig.Clock.NowMs);
            server.Save(s, SessionRig.Inv(11));
            Assert.AreEqual(1, second);
        }

        [Test]
        public void ASessionLostHandler_MayCallBackIntoTheManager()
        {
            CharacterRecord c = rig.NewChar("Aria");
            LiveCharacter s = Open(c);
            SaveOutcome closeResult = null;
            server.SessionLost += ls => closeResult = server.Close(ls, null);   // NetLogin does exactly this
            rig.Inner.RegisterHost("srv-1", rig.Clock.NowMs);
            server.Save(s, SessionRig.Inv(11));
            Assert.IsNotNull(closeResult, "the handler ran outside any session cell, so it may call the manager");
            Assert.IsNull(server.Find(c.Id));
        }
    }

    /// <summary>Calls that must never be made from inside a session job, and the events' thread rule.</summary>
    public class SessionEventTests
    {
        [Test]
        public void WithAPool_EventsAreRaisedOnlyFromPump_OnTheCallersThread()
        {
            using (var rig = new SessionRig())
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var spy = new SpyDatabase(rig.Inner);
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord c = rig.NewChar("Aria");
                LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                var threads = new ConcurrentBag<int>();
                var names = new ConcurrentBag<string>();
                int lost = 0, completed = 0;
                int mainThread = Thread.CurrentThread.ManagedThreadId;
                server.SessionLost += ls => { Interlocked.Increment(ref lost); threads.Add(Thread.CurrentThread.ManagedThreadId); names.Add(Thread.CurrentThread.Name ?? ""); };
                server.SaveCompleted += (ls, o) => { Interlocked.Increment(ref completed); threads.Add(Thread.CurrentThread.ManagedThreadId); names.Add(Thread.CurrentThread.Name ?? ""); };
                server.Log = text => threads.Add(Thread.CurrentThread.ManagedThreadId);
                rig.Inner.RegisterHost("srv", rig.Clock.NowMs);   // the next write is fenced: the session is lost on a pool thread
                server.Save(s, SessionRig.Inv(11));
                Assert.IsTrue(server.Flush(s, 5_000).Status != DbStatus.Throttled || s.State == SessionState.Lost);
                SpinWait.SpinUntil(() => s.State == SessionState.Lost, 5_000);
                Assert.AreEqual(SessionState.Lost, s.State);
                Thread.Sleep(20);
                Assert.AreEqual(0, lost, "the loss is queued: no handler ran on the worker thread");
                Assert.AreEqual(0, completed);
                Assert.IsEmpty(threads);
                server.Pump();
                Assert.AreEqual(1, lost);
                Assert.AreEqual(1, completed, "the save's completion is an event too");
                foreach (int t in threads)
                    Assert.AreEqual(mainThread, t, "events are raised on the thread that pumps");
                foreach (string n in names)
                    StringAssert.DoesNotContain("sm-session", n);
            }
        }

        [Test]
        public void TheCallsThatWait_RefuseToRunInsideASessionJob()
        {
            using (var rig = new SessionRig())
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var spy = new SpyDatabase(rig.Inner);
                var server = new SessionManager(spy, "srv", rig.Clock, rig.Options, null, pool);
                CharacterRecord c = rig.NewChar("Aria");
                LiveCharacter s = server.Open(rig.Account.Id, c.Id, RealmIds.City).Session;
                Exception caught = null;
                bool inside = false;
                spy.Before = op =>
                {
                    if (op != "Save")
                        return;
                    inside = SessionManager.InsideSessionCell;
                    try { server.Flush(s, 100); }
                    catch (InvalidOperationException e) { caught = e; }
                };
                server.Save(s, SessionRig.Inv(11));
                Assert.IsTrue(SpinWait.SpinUntil(() => spy.Count("Save") > 0 && caught != null, 5_000));
                Assert.IsTrue(inside, "the database call ran in the session's cell");
                StringAssert.Contains("inside a session job", caught.Message);
                Assert.IsFalse(SessionManager.InsideSessionCell, "and the test thread is outside any cell");
            }
        }
    }
}
#endif
