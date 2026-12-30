#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>A database that forwards every call; a test overrides the few it wants to disturb.</summary>
    public class DelegatingDatabase : ICharacterDatabase
    {
        public readonly ICharacterDatabase Inner;

        public DelegatingDatabase(ICharacterDatabase inner)
        {
            Inner = inner;
        }

        public string ProviderName => "wrap(" + Inner.ProviderName + ")";
        public void Dispose() { Inner.Dispose(); }
        public virtual long RegisterHost(string serverId, long nowMs) => Inner.RegisterHost(serverId, nowMs);
        public virtual DbResult<AccountRecord> CreateAccount(string name, string passwordHash, long nowMs) => Inner.CreateAccount(name, passwordHash, nowMs);
        public virtual AccountRecord FindAccountByName(string name) => Inner.FindAccountByName(name);
        public virtual AccountRecord GetAccount(string accountId) => Inner.GetAccount(accountId);
        public virtual DbStatus UpdateAccount(string accountId, string passwordHash, long? lastLoginMs, bool? banned, string banReason) => Inner.UpdateAccount(accountId, passwordHash, lastLoginMs, banned, banReason);
        public virtual DbStatus ReplacePasswordHash(string accountId, string expectedHash, string newHash) => Inner.ReplacePasswordHash(accountId, expectedHash, newHash);
        public virtual System.Collections.Generic.List<AccountRecord> ListAccounts(string afterAccountId, int max) => Inner.ListAccounts(afterAccountId, max);
        public virtual DbResult<BanInfo> BanAccount(string accountId, long untilMs, string reason, long nowMs, string operatorId, string banId = null) => Inner.BanAccount(accountId, untilMs, reason, nowMs, operatorId, banId);
        public virtual DbStatus UnbanAccount(string accountId, long nowMs, string operatorId) => Inner.UnbanAccount(accountId, nowMs, operatorId);
        public virtual DbResult<long> BumpSessionGen(string accountId, long nowMs, string reason) => Inner.BumpSessionGen(accountId, nowMs, reason);
        public virtual DbResult<DeviceTokenInfo> IssueDeviceToken(string accountId, string tokenHash, long nowMs, long ttlMs, string source) => Inner.IssueDeviceToken(accountId, tokenHash, nowMs, ttlMs, source);
        public virtual DeviceTokenUse UseDeviceToken(string tokenHash, long nowMs, long ttlMs, string newTokenHash, long replayGraceMs) => Inner.UseDeviceToken(tokenHash, nowMs, ttlMs, newTokenHash, replayGraceMs);
        public virtual DbStatus RevokeDeviceToken(string tokenHash) => Inner.RevokeDeviceToken(tokenHash);
        public virtual int RevokeAllDeviceTokens(string accountId) => Inner.RevokeAllDeviceTokens(accountId);
        public virtual List<DeviceTokenInfo> ListDeviceTokens(string accountId, long nowMs) => Inner.ListDeviceTokens(accountId, nowMs);
        public virtual DbResult<CharacterRecord> CreateCharacter(string accountId, string name, IDictionary<string, string> sections, int maxPerAccount, long nowMs) => Inner.CreateCharacter(accountId, name, sections, maxPerAccount, nowMs);
        public virtual List<CharacterSummary> ListCharacters(string accountId, long nowMs) => Inner.ListCharacters(accountId, nowMs);
        public virtual DbStatus DeleteCharacter(string accountId, string characterId, long nowMs) => Inner.DeleteCharacter(accountId, characterId, nowMs);
        public virtual CharacterRecord GetCharacter(string characterId) => Inner.GetCharacter(characterId);
        public virtual CharacterRecord GetCharacterHeader(string characterId) => Inner.GetCharacterHeader(characterId);
        public virtual CharacterRecord FindCharacterByName(string name) => Inner.FindCharacterByName(name);
        public virtual BatchResult PurgeDeletedCharacters(long olderThanMs, long nowMs, int maxBatch) => Inner.PurgeDeletedCharacters(olderThanMs, nowMs, maxBatch);
        public virtual BatchResult PurgeNeverEnteredAccounts(long olderThanMs, long nowMs, int maxBatch) => Inner.PurgeNeverEnteredAccounts(olderThanMs, nowMs, maxBatch);
        public virtual BatchResult PruneAudit(long olderThanMs, long nowMs, int maxBatch) => Inner.PruneAudit(olderThanMs, nowMs, maxBatch);
        public virtual string GetDbInstanceId() => Inner.GetDbInstanceId();
        public virtual PepperCheck GetPepperCheck() => Inner.GetPepperCheck();
        public virtual DbResult<PepperCheck> SetPepperCheck(PepperCheck value, bool allowReplace, long nowMs) => Inner.SetPepperCheck(value, allowReplace, nowMs);
        public virtual int GetMinScheme() => Inner.GetMinScheme();
        public virtual int RaiseMinScheme(int scheme, long nowMs) => Inner.RaiseMinScheme(scheme, nowMs);
        public virtual DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs) => Inner.AcquireLease(characterId, accountId, host, nowMs, ttlMs);
        public virtual DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) => Inner.RenewLease(token, nowMs, ttlMs);
        public virtual DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) => Inner.Save(token, expectedVersion, set, nowMs, ttlMs);
        public virtual DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs) => Inner.Release(token, expectedVersion, finalSet, nowMs);
        public virtual DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs) => Inner.SaveMany(items, nowMs, ttlMs);
        public virtual DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection) => Inner.BeginTransfer(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, protection);
        public virtual DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash) => Inner.AcceptTransfer(characterId, transferId, destHost, nowMs, ttlMs, presentedHash);
        public virtual DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs) => Inner.AbortTransfer(token, transferId, nowMs, ttlMs);
        public virtual void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs) => Inner.Audit(kind, characterId, accountId, serverId, detail, nowMs);
        public virtual List<AuditEntry> ReadAudit(int max, string characterId) => Inner.ReadAudit(max, characterId);
    }

    /// <summary>A save whose ANSWER takes a long time to come back (a hub under load): the commit is made at the start.</summary>
    public sealed class SlowAnswerDatabase : DelegatingDatabase
    {
        private readonly ManualClock clock;
        public long SaveAnswerTakesMs;

        public SlowAnswerDatabase(ICharacterDatabase inner, ManualClock clock) : base(inner)
        {
            this.clock = clock;
        }

        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
        {
            DbResult<long> r = Inner.Save(token, expectedVersion, set, nowMs, ttlMs);
            clock.Advance(SaveAnswerTakesMs);
            return r;
        }
    }

    /// <summary>The first save is "abandoned" (the node timed out) but its request is still in the hub's queue and lands LATER: right after the node's next read.</summary>
    public sealed class AbandonedWriteDatabase : DelegatingDatabase
    {
        public bool Armed;
        private Func<DbResult<long>> delayed;

        public AbandonedWriteDatabase(ICharacterDatabase inner) : base(inner) { }

        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
        {
            if (Armed)
            {
                Armed = false;
                delayed = () => Inner.Save(token, expectedVersion, set, nowMs, ttlMs);
                throw new DbUnavailableException("timed out waiting for the hub", null, true);
            }
            return Inner.Save(token, expectedVersion, set, nowMs, ttlMs);
        }

        public override CharacterRecord GetCharacter(string characterId)
        {
            CharacterRecord row = Inner.GetCharacter(characterId);   // the node reads: the write is not there yet ...
            if (delayed != null)
            {
                Func<DbResult<long>> d = delayed;
                delayed = null;
                d();                                                   // ... and the abandoned request is executed right after
            }
            return row;
        }
    }

    /// <summary>The first AcquireLease is executed but its answer is lost.</summary>
    public sealed class LostAcquireAnswerDatabase : DelegatingDatabase
    {
        public bool Armed;

        public LostAcquireAnswerDatabase(ICharacterDatabase inner) : base(inner) { }

        public override DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs)
        {
            DbResult<LeaseGrant> r = Inner.AcquireLease(characterId, accountId, host, nowMs, ttlMs);
            if (Armed)
            {
                Armed = false;
                throw new DbUnavailableException("the answer was lost", null, true);
            }
            return r;
        }
    }

    /// <summary>
    /// The distributed-systems review's experiments (E1 to E11) as regression tests. Each experiment showed a hole in Stage 1 that a naive Stage 2 would inherit.
    /// <list type="bullet">
    /// <item><b>Closed by the storage layer</b> (E2, E8, E9): proven per provider in <c>DatabaseV2ContractTests</c> (<c>Saga_E2_...</c>, <c>Saga_E8_...</c>, <c>Hosts_E9_...</c>); here they
    /// are shown from the session's side too, together with the promise that a caller who uses none of the new calls gets Stage 1's behaviour unchanged.</item>
    /// <item><b>The session layer</b> (E1, E4, E5, E7, E10): fixed by the serial executor, the parked redirect, the monotonic confirmations, the conflict reconcile, the same-process take-back and the level-triggered loss; the tests
    /// here are the acceptance tests (the wider adversarial ones are in <c>SessionRedirectTests</c>, <c>SessionTimeTests</c>, <c>SessionConflictTests</c>, <c>SessionRecoveryTests</c> and the chaos simulation).</item>
    /// <item><b>Owned by the hub</b> (E3a to E3c: the hub's service that stamps its own clock): written as the behaviour that MUST hold once that layer exists and <c>[Ignore]</c>d with the owner named, so un-ignoring one is the
    /// acceptance test of that fix. The chaos simulation already stands in for the hub with a test double that stamps the truth (<c>HubClockDatabase</c>) and proves a hub that believed the node's clock would be caught.</item>
    /// <item>E11 (the cost of a login at the designed PBKDF2 iteration count) measures a machine, not a rule: it belongs to the accounts work and is not converted.</item>
    /// </list>
    /// </summary>
    public class DistributedExperimentTests
    {
        private ManualClock clock;
        private ICharacterDatabase db;
        private AccountRecord acct;
        private CharacterRecord ch;
        private readonly PersistenceOptions opts = new PersistenceOptions { LeaseTtlMs = 45_000, RenewIntervalMs = 15_000, RetryIntervalMs = 2_000, TransferTtlMs = 60_000 };

        [SetUp]
        public void Setup()
        {
            clock = new ManualClock();
            db = LocalFileDatabase.OpenInMemory();
            acct = db.CreateAccount("rev", "hash", clock.NowMs).Value;
            ch = db.CreateCharacter(acct.Id, "Hero", new Dictionary<string, string> { { "inv", "10" } }, 0, clock.NowMs).Value;
        }

        [TearDown]
        public void Tear() => db.Dispose();

        private static Dictionary<string, string> Inv(int n) => new Dictionary<string, string> { { "inv", n.ToString() } };

        private static SaveSet Set(string nonce, string section, string data)
        {
            var s = new SaveSet { Nonce = nonce };
            s.Sections[section] = data;
            return s;
        }

        // ---------------------------------------------------------------- E2: a ticket redeemed twice
        [Test]
        public void E2_AnUnprotectedTicketBehavesAsInStage1_AProtectedOneNeedsTheSecretAndOneChannel()
        {
            var x = new SessionManager(db, "city-1", clock, opts);
            var y = new SessionManager(db, "dungeon-1", clock, opts);
            OpenResult open = x.Open(acct.Id, ch.Id, RealmIds.City);
            TransferOutcome begin = x.BeginTransfer(open.Session, RealmIds.Dungeon("7"), Inv(9), "dungeon-1");
            OpenResult first = y.Accept(acct.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7"));
            OpenResult second = y.Accept(acct.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7"));   // the same destination asks again
            Assert.IsTrue(first.IsOk);
            Assert.IsTrue(second.IsOk, "Stage 1 behaviour, kept for callers that do not use a secret: the accept is idempotent per (ticket, destination)");
            Assert.AreSame(first.Session, second.Session);

            // the hub's way: a second character handed off with the hash of a secret
            CharacterRecord other = db.CreateCharacter(acct.Id, "Bryn", null, 0, clock.NowMs).Value;
            var hubDb = (IHubDatabase)db;
            LeaseGrant g = db.AcquireLease(other.Id, acct.Id, new HostRef("city-1", x.Generation, RealmIds.City), clock.NowMs, 45_000).Value;
            var dest = new HostRef("dungeon-1", y.Generation, RealmIds.Dungeon("8"));
            string transferId = Ids.New();
            byte[] secret = Encoding.UTF8.GetBytes("secret");
            string hash = RedirectSecret.Hash(transferId, secret);
            Assert.AreEqual(DbStatus.Ok, db.BeginTransfer(g.Token, g.Record.Version, Set("h", "inv", "5"), dest, clock.NowMs, 60_000, new TransferProtection(transferId, hash)).Status);
            Assert.AreEqual(DbStatus.Denied, db.AcceptTransfer(other.Id, transferId, dest, clock.NowMs, 45_000, hash).Status, "the hash alone is not enough: the ticket must be redeemed first");
            Assert.AreEqual(DbStatus.Ok, hubDb.RedeemTransfer(transferId, hash, dest, "channel-A", clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Denied, hubDb.RedeemTransfer(transferId, hash, dest, "channel-B", clock.NowMs).Status, "a copy of the ticket on another connection is refused");
            Assert.AreEqual(DbStatus.Denied, db.AcceptTransfer(other.Id, transferId, dest, clock.NowMs, 45_000, "").Status, "an empty hash never verifies");
            Assert.AreEqual(DbStatus.Ok, db.AcceptTransfer(other.Id, transferId, dest, clock.NowMs, 45_000, hash).Status);
        }

        // ---------------------------------------------------------------- E8: a ticket for the previous incarnation of the destination
        [Test]
        public void E8_AnUnprotectedTicketStillPassesToTheNextIncarnation_AProtectedOneNamesTheGeneration()
        {
            var x = new SessionManager(db, "city-1", clock, opts);
            var y1 = new SessionManager(db, "dungeon-1", clock, opts);
            OpenResult open = x.Open(acct.Id, ch.Id, RealmIds.City);
            TransferOutcome begin = x.BeginTransfer(open.Session, RealmIds.Dungeon("7"), Inv(9), "dungeon-1");
            var y2 = new SessionManager(db, "dungeon-1", clock, opts);   // dungeon-1 restarted: generation + 1
            Assert.AreNotEqual(y1.Generation, y2.Generation);
            Assert.IsTrue(y2.Accept(acct.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7")).IsOk, "Stage 1: generation 0 in the ticket means any generation");

            // the hub names the destination's generation in the ticket
            CharacterRecord other = db.CreateCharacter(acct.Id, "Bryn", null, 0, clock.NowMs).Value;
            LeaseGrant g = db.AcquireLease(other.Id, acct.Id, new HostRef("city-1", x.Generation, RealmIds.City), clock.NowMs, 45_000).Value;
            var forY2 = new HostRef("dungeon-1", y2.Generation, RealmIds.Dungeon("8"));
            string transferId = Ids.New();
            string hash = RedirectSecret.Hash(transferId, Encoding.UTF8.GetBytes("secret"));
            Assert.AreEqual(DbStatus.Ok, db.BeginTransfer(g.Token, g.Record.Version, Set("h", "inv", "5"), forY2, clock.NowMs, 60_000, new TransferProtection(transferId, hash)).Status);
            var hubDb = (IHubDatabase)db;
            Assert.AreEqual(DbStatus.Ok, hubDb.RedeemTransfer(transferId, hash, forY2, "channel-A", clock.NowMs).Status);
            var y3 = new SessionManager(db, "dungeon-1", clock, opts);   // and restarts again
            var forY3 = new HostRef("dungeon-1", y3.Generation, RealmIds.Dungeon("8"));
            Assert.AreEqual(DbStatus.Fenced, db.AcceptTransfer(other.Id, transferId, forY3, clock.NowMs, 45_000, hash).Status, "the next incarnation cannot take what was made for the previous one");
            Assert.AreEqual(DbStatus.Fenced, hubDb.RedeemTransfer(transferId, hash, forY3, "channel-A", clock.NowMs).Status, "nor redeem it");
        }

        // ---------------------------------------------------------------- E9: registering a host at every reconnect
        [Test]
        public void E9_TheStage1RegisterHostStillBumps_RegisterIncarnationIsTheCallThatDoesNot()
        {
            var x = new SessionManager(db, "city-1", clock, opts);
            OpenResult open = x.Open(acct.Id, ch.Id, RealmIds.City);
            db.RegisterHost("city-1", clock.NowMs);   // what a naive "register at every connect" does: kept as it was, for Stage 1 callers
            SaveOutcome r = x.Save(open.Session, Inv(11));
            Assert.AreEqual(DbStatus.Fenced, r.Status);
            Assert.AreEqual(SessionState.Lost, open.Session.State);

            // the incarnation registry: a reconnect is a resume, not a new generation
            var hubDb = (IHubDatabase)db;
            CharacterRecord other = db.CreateCharacter(acct.Id, "Bryn", null, 0, clock.NowMs).Value;
            string incarnation = Ids.New();
            long gen = hubDb.RegisterIncarnation("city-2", incarnation, 0, clock.NowMs).Value.Generation;
            LeaseGrant g = db.AcquireLease(other.Id, acct.Id, new HostRef("city-2", gen, RealmIds.City), clock.NowMs, 45_000).Value;
            for (int i = 0; i < 20; i++)
            {
                DbResult<HostRegistration> again = hubDb.RegisterIncarnation("city-2", incarnation, gen, clock.NowMs + i);
                Assert.IsTrue(again.Value.Resumed);
                Assert.AreEqual(gen, again.Value.Generation);
            }
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, g.Record.Version, Set("n", "inv", "12"), clock.NowMs, 45_000).Status, "twenty reconnects later every lease is still the host's own");
        }

        // ---------------------------------------------------------------- E1: the client leaving the source during a redirect
        [Test]
        public void E1_TheClientLeavingTheSourceNodeDuringARedirect_DoesNotAbortTheTransfer()
        {
            var x = new SessionManager(db, "city-1", clock, opts);
            var y = new SessionManager(db, "dungeon-1", clock, opts);
            OpenResult open = x.Open(acct.Id, ch.Id, RealmIds.City);
            TransferOutcome begin = x.BeginTransfer(open.Session, RealmIds.Dungeon("7"), Inv(9), "dungeon-1");
            Assert.IsTrue(begin.IsOk, begin.Message);
            // the redirect is delivered; the client now disconnects from node X (that IS a redirect): PlayerPersistence calls Close at that moment
            x.Close(open.Session, Inv(9));
            OpenResult accepted = y.Accept(acct.Id, ch.Id, begin.Ticket.TransferId, RealmIds.Dungeon("7"));
            Assert.AreEqual(DbStatus.Ok, accepted.Status, "the ticket must survive the client's disconnect from the source: " + accepted.Message);
        }

        // ---------------------------------------------------------------- E3: the node's clock
        // R2 replaces this one line with the hub's DatabaseService, which stamps ITS clock on every call and ignores the node's (DESIGN2 3.2). Today the provider trusts the caller's nowMs, by contract.
        private static long TimeTheDatabaseActsAt(long nodeClockMs, long hubClockMs) => nodeClockMs;

        [Test, Ignore("R2 (hub DatabaseService): the hub must ignore the nowMs a node supplies; providers keep their nowMs parameters by design")]
        public void E3a_ANodeWithAFastClock_CannotStealALiveLease()
        {
            long gx = db.RegisterHost("city-1", clock.NowMs), gy = db.RegisterHost("city-2", clock.NowMs);
            var hx = new HostRef("city-1", gx, "city");
            var hy = new HostRef("city-2", gy, "city");
            Assert.IsTrue(db.AcquireLease(ch.Id, acct.Id, hx, clock.NowMs, 45_000).IsOk);
            DbResult<LeaseGrant> skewed = db.AcquireLease(ch.Id, acct.Id, hy, TimeTheDatabaseActsAt(clock.NowMs + 600_000, clock.NowMs), 45_000);   // node-2's clock is 10 minutes ahead
            Assert.AreEqual(DbStatus.Held, skewed.Status, "a live lease held by city-1 must not be taken because the CALLER says it is 10 minutes later");
        }

        [Test, Ignore("R2 (hub DatabaseService): the hub must ignore the nowMs a node supplies")]
        public void E3b_ANodeWithAFastClock_CannotMakeALeaseImmortal()
        {
            long gx = db.RegisterHost("city-1", clock.NowMs), gy = db.RegisterHost("city-2", clock.NowMs);
            var hx = new HostRef("city-1", gx, "city");
            var hy = new HostRef("city-2", gy, "city");
            LeaseGrant g = db.AcquireLease(ch.Id, acct.Id, hx, clock.NowMs, 45_000).Value;
            // a node whose clock is a year ahead renews once and dies; nobody may be locked out of the character for a year
            db.RenewLease(g.Token, TimeTheDatabaseActsAt(clock.NowMs + 365L * 24 * 3600 * 1000, clock.NowMs), 45_000);
            clock.Advance(24L * 3600 * 1000);
            Assert.IsTrue(db.AcquireLease(ch.Id, acct.Id, hy, clock.NowMs, 45_000).IsOk, "a day later (honest clock) the dead node's lease has long run out");
        }

        [Test, Ignore("R2 (hub DatabaseService): the hub must ignore the nowMs a node supplies")]
        public void E3c_ANodeWithASlowClock_CannotRevive_AnExpiredTicket()
        {
            var x = new SessionManager(db, "city-1", clock, opts);
            OpenResult open = x.Open(acct.Id, ch.Id, RealmIds.City);
            TransferOutcome begin = x.BeginTransfer(open.Session, RealmIds.Dungeon("7"), Inv(9), "dungeon-1");
            long gy = db.RegisterHost("dungeon-1", clock.NowMs);
            clock.Advance(10 * 60_000);   // the ticket expired long ago on the honest clock
            var dest = new HostRef("dungeon-1", gy, RealmIds.Dungeon("7"));
            DbResult<LeaseGrant> lying = db.AcceptTransfer(ch.Id, begin.Ticket.TransferId, dest, TimeTheDatabaseActsAt(clock.NowMs - 9 * 60_000, clock.NowMs), 45_000);
            Assert.AreEqual(DbStatus.Expired, lying.Status, "a slow caller clock must not make an expired ticket valid again");
        }

        // ---------------------------------------------------------------- E4: the answer's latency
        [TestCase(5_000L), TestCase(14_000L), TestCase(20_000L)]
        public void E4_AnswerLatency_DoesNotEatTheSafetyMarginBetweenTheNodesFreezeAndTheDatabasesLeaseExpiry(long answerTakesMs)
        {
            var slow = new SlowAnswerDatabase(db, clock);
            var x = new SessionManager(slow, "city-1", clock, opts);
            var other = new SessionManager(db, "city-2", clock, opts);
            OpenResult open = x.Open(acct.Id, ch.Id, RealmIds.City);
            slow.SaveAnswerTakesMs = answerTakesMs;   // from now on the hub's answer to a save takes this long
            SaveOutcome saved = x.Save(open.Session, Inv(11));
            Assert.IsTrue(saved.IsOk, saved.Message);
            slow.SaveAnswerTakesMs = 0;
            long dbExpiry = db.GetCharacter(ch.Id).Lease.ExpiresMs;   // the lease the DATABASE granted: computed from the request time
            clock.NowMs = dbExpiry + 1_000;
            OpenResult taken = other.Open(acct.Id, ch.Id, RealmIds.City);
            if (taken.IsOk)
                Assert.IsTrue(x.IsAuthorityDoubtful(open.Session), "the database already let another node take the character: this node must have stopped acting before that");
        }

        // ---------------------------------------------------------------- E5: an abandoned write that lands after the reconcile
        [Test]
        public void E5_AnAbandonedWriteThatLandsAfterTheReconcile_DoesNotWedgeTheSession()
        {
            var flaky = new AbandonedWriteDatabase(db);
            var x = new SessionManager(flaky, "city-1", clock, opts);
            OpenResult open = x.Open(acct.Id, ch.Id, RealmIds.City);
            flaky.Armed = true;
            Assert.AreEqual(DbStatus.Unavailable, x.Save(open.Session, Inv(11)).Status);   // times out: the outcome is unknown
            x.Save(open.Session, Inv(12));                                                  // the reconcile reads "not stored", then the abandoned request lands, then this write
            for (int i = 0; i < 5; i++)
            {
                clock.Advance(2_000);
                x.Save(open.Session, Inv(13 + i));
            }
            x.Close(open.Session, Inv(99));
            for (int i = 0; i < 10; i++)
            {
                clock.Advance(2_100);
                x.Pump();
            }
            CharacterRecord row = db.GetCharacter(ch.Id);
            Assert.AreEqual(SessionState.Closed, open.Session.State, "the logout must be stored");
            Assert.AreEqual("99", row.Section("inv"));
        }

        // ---------------------------------------------------------------- E7: a lost acquire answer
        [Test]
        public void E7_ALostAcquireAnswer_DoesNotLockTheCharacterOutOfItsOwnProcess()
        {
            var flaky = new LostAcquireAnswerDatabase(db) { Armed = true };
            var x = new SessionManager(flaky, "city-1", clock, opts);
            OpenResult first = x.Open(acct.Id, ch.Id, RealmIds.City);   // executed at the database, the answer lost
            Assert.AreEqual(DbStatus.Unavailable, first.Status);
            OpenResult retry = x.Open(acct.Id, ch.Id, RealmIds.City);
            Assert.IsTrue(retry.IsOk, "the immediate retry from the same process must succeed: " + retry.Status + " " + retry.Message);
        }

        // ---------------------------------------------------------------- E10: a lost session is noticed once
        [Test]
        public void E10_ALostSession_IsStillReportedAsDoubtful_WhenItsEventHandlerThrew()
        {
            var x = new SessionManager(db, "city-1", clock, opts);
            OpenResult open = x.Open(acct.Id, ch.Id, RealmIds.City);
            int raised = 0;
            x.SessionLost += s =>
            {
                raised++;
                throw new InvalidOperationException("Unity API called from a worker thread");   // swallowed by MarkLost
            };
            db.RegisterHost("city-1", clock.NowMs);
            x.Save(open.Session, Inv(11));
            clock.Advance(100_000);
            Assert.AreEqual(1, raised);
            Assert.AreEqual(SessionState.Lost, open.Session.State);
            Assert.IsTrue(x.IsAuthorityDoubtful(open.Session), "a level-triggered check (PlayerPersistence.Update) must still see the lost session after its one event was swallowed");
        }
    }
}
#endif
