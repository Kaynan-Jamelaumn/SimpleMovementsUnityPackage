#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>A database that fails when told to: before an operation (nothing happens) or after it (it IS stored, but the caller gets an error that says "unknown").</summary>
    public sealed class FlakyDatabase : ICharacterDatabase
    {
        public enum Fault { None, Before, After }

        public readonly ICharacterDatabase Inner;
        /// <summary>The database is not reachable at all.</summary>
        public bool Down;
        /// <summary>Asked for every call (the method's name); the answer says what happens to it.</summary>
        public Func<string, Fault> Decide;
        public int Calls;

        public FlakyDatabase(ICharacterDatabase inner)
        {
            Inner = inner;
        }

        private T Run<T>(string op, Func<T> call)
        {
            Calls++;
            Fault f = Down ? Fault.Before : (Decide != null ? Decide(op) : Fault.None);
            if (f == Fault.Before)
                throw new DbUnavailableException("injected failure before " + op);
            T result = call();
            if (f == Fault.After)
                throw new DbUnavailableException("injected failure after " + op, null, true);
            return result;
        }

        public string ProviderName => "flaky(" + Inner.ProviderName + ")";
        public void Dispose() { Inner.Dispose(); }
        public long RegisterHost(string serverId, long nowMs) => Run("RegisterHost", () => Inner.RegisterHost(serverId, nowMs));
        public DbResult<AccountRecord> CreateAccount(string name, string passwordHash, long nowMs) => Run("CreateAccount", () => Inner.CreateAccount(name, passwordHash, nowMs));
        public AccountRecord FindAccountByName(string name) => Run("FindAccountByName", () => Inner.FindAccountByName(name));
        public AccountRecord GetAccount(string accountId) => Run("GetAccount", () => Inner.GetAccount(accountId));
        public DbStatus UpdateAccount(string accountId, string passwordHash, long? lastLoginMs, bool? banned, string banReason) => Run("UpdateAccount", () => Inner.UpdateAccount(accountId, passwordHash, lastLoginMs, banned, banReason));
        public DbStatus ReplacePasswordHash(string accountId, string expectedHash, string newHash) => Run("ReplacePasswordHash", () => Inner.ReplacePasswordHash(accountId, expectedHash, newHash));
        public System.Collections.Generic.List<AccountRecord> ListAccounts(string afterAccountId, int max) => Run("ListAccounts", () => Inner.ListAccounts(afterAccountId, max));
        public DbResult<CharacterRecord> CreateCharacter(string accountId, string name, IDictionary<string, string> sections, int maxPerAccount, long nowMs) => Run("CreateCharacter", () => Inner.CreateCharacter(accountId, name, sections, maxPerAccount, nowMs));
        public List<CharacterSummary> ListCharacters(string accountId, long nowMs) => Run("ListCharacters", () => Inner.ListCharacters(accountId, nowMs));
        public DbStatus DeleteCharacter(string accountId, string characterId, long nowMs) => Run("DeleteCharacter", () => Inner.DeleteCharacter(accountId, characterId, nowMs));
        public CharacterRecord GetCharacter(string characterId) => Run("GetCharacter", () => Inner.GetCharacter(characterId));
        public CharacterRecord FindCharacterByName(string name) => Run("FindCharacterByName", () => Inner.FindCharacterByName(name));
        public DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs) => Run("AcquireLease", () => Inner.AcquireLease(characterId, accountId, host, nowMs, ttlMs));
        public DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) => Run("RenewLease", () => Inner.RenewLease(token, nowMs, ttlMs));
        public DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) => Run("Save", () => Inner.Save(token, expectedVersion, set, nowMs, ttlMs));
        public DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs) => Run("Release", () => Inner.Release(token, expectedVersion, finalSet, nowMs));
        public DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs) => Run("SaveMany", () => Inner.SaveMany(items, nowMs, ttlMs));
        public DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection) => Run("BeginTransfer", () => Inner.BeginTransfer(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, protection));
        public DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash) => Run("AcceptTransfer", () => Inner.AcceptTransfer(characterId, transferId, destHost, nowMs, ttlMs, presentedHash));
        public CharacterRecord GetCharacterHeader(string characterId) => Run("GetCharacterHeader", () => Inner.GetCharacterHeader(characterId));
        // ---- schema 2: accounts side (bans, device tokens, housekeeping, the database's own facts)
        public DbResult<BanInfo> BanAccount(string accountId, long untilMs, string reason, long nowMs, string operatorId, string banId = null) => Run("BanAccount", () => Inner.BanAccount(accountId, untilMs, reason, nowMs, operatorId, banId));
        public DbStatus UnbanAccount(string accountId, long nowMs, string operatorId) => Run("UnbanAccount", () => Inner.UnbanAccount(accountId, nowMs, operatorId));
        public DbResult<long> BumpSessionGen(string accountId, long nowMs, string reason) => Run("BumpSessionGen", () => Inner.BumpSessionGen(accountId, nowMs, reason));
        public DbResult<DeviceTokenInfo> IssueDeviceToken(string accountId, string tokenHash, long nowMs, long ttlMs, string source) => Run("IssueDeviceToken", () => Inner.IssueDeviceToken(accountId, tokenHash, nowMs, ttlMs, source));
        public DeviceTokenUse UseDeviceToken(string tokenHash, long nowMs, long ttlMs, string newTokenHash, long replayGraceMs) => Run("UseDeviceToken", () => Inner.UseDeviceToken(tokenHash, nowMs, ttlMs, newTokenHash, replayGraceMs));
        public DbStatus RevokeDeviceToken(string tokenHash) => Run("RevokeDeviceToken", () => Inner.RevokeDeviceToken(tokenHash));
        public int RevokeAllDeviceTokens(string accountId) => Run("RevokeAllDeviceTokens", () => Inner.RevokeAllDeviceTokens(accountId));
        public List<DeviceTokenInfo> ListDeviceTokens(string accountId, long nowMs) => Run("ListDeviceTokens", () => Inner.ListDeviceTokens(accountId, nowMs));
        public BatchResult PurgeDeletedCharacters(long olderThanMs, long nowMs, int maxBatch) => Run("PurgeDeletedCharacters", () => Inner.PurgeDeletedCharacters(olderThanMs, nowMs, maxBatch));
        public BatchResult PurgeNeverEnteredAccounts(long olderThanMs, long nowMs, int maxBatch) => Run("PurgeNeverEnteredAccounts", () => Inner.PurgeNeverEnteredAccounts(olderThanMs, nowMs, maxBatch));
        public BatchResult PruneAudit(long olderThanMs, long nowMs, int maxBatch) => Run("PruneAudit", () => Inner.PruneAudit(olderThanMs, nowMs, maxBatch));
        public string GetDbInstanceId() => Run("GetDbInstanceId", () => Inner.GetDbInstanceId());
        public PepperCheck GetPepperCheck() => Run("GetPepperCheck", () => Inner.GetPepperCheck());
        public DbResult<PepperCheck> SetPepperCheck(PepperCheck value, bool allowReplace, long nowMs) => Run("SetPepperCheck", () => Inner.SetPepperCheck(value, allowReplace, nowMs));
        public int GetMinScheme() => Run("GetMinScheme", () => Inner.GetMinScheme());
        public int RaiseMinScheme(int scheme, long nowMs) => Run("RaiseMinScheme", () => Inner.RaiseMinScheme(scheme, nowMs));
        public DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs) => Run("AbortTransfer", () => Inner.AbortTransfer(token, transferId, nowMs, ttlMs));
        public void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs) => Run<bool>("Audit", () => { Inner.Audit(kind, characterId, accountId, serverId, detail, nowMs); return true; });
        public List<AuditEntry> ReadAudit(int max, string characterId) => Run("ReadAudit", () => Inner.ReadAudit(max, characterId));
    }

    /// <summary>Accounts, passwords, throttling and tokens.</summary>
    public class AccountServiceTests
    {
        private ManualClock clock;
        private ICharacterDatabase db;
        private AccountService accounts;

        [SetUp]
        public void SetUp()
        {
            clock = new ManualClock();
            db = LocalFileDatabase.OpenInMemory();
            accounts = new AccountService(db, clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations });
        }

        [TearDown]
        public void TearDown() => db.Dispose();

        [Test]
        public void PasswordsAreHashedSaltedAndVerified()
        {
            string a = PasswordHasher.Hash("correct horse battery", 2000), b = PasswordHasher.Hash("correct horse battery", 2000);
            Assert.AreNotEqual(a, b, "a salt per password");
            StringAssert.StartsWith("pbkdf2-sha256$2000$", a);
            Assert.IsFalse(a.Contains("correct"));
            Assert.IsTrue(PasswordHasher.Verify("correct horse battery", a));
            Assert.IsFalse(PasswordHasher.Verify("correct horse batterY", a));
            Assert.IsFalse(PasswordHasher.Verify("x", "garbage"));
            Assert.IsFalse(PasswordHasher.Verify("x", null));
            Assert.IsTrue(PasswordHasher.NeedsUpgrade(a, 3000));
            Assert.IsFalse(PasswordHasher.NeedsUpgrade(a, 2000));
        }

        [Test]
        public void ARegisteredAccount_CanLogIn_AndAWrongNameLooksLikeAWrongPassword()
        {
            AccountResult reg = accounts.Register("Alice", "s3cret-passphrase", "10.0.0.1");
            Assert.IsTrue(reg.Ok, reg.Message);
            AccountResult ok = accounts.Login("alice", "s3cret-passphrase", "10.0.0.1");
            Assert.IsTrue(ok.Ok, ok.Message);
            Assert.AreEqual(reg.Account.Id, ok.Account.Id);
            Assert.AreEqual(clock.NowMs, db.GetAccount(ok.Account.Id).LastLoginMs);
            AccountResult wrongPassword = accounts.Login("alice", "not-the-password", "10.0.0.1");
            AccountResult wrongName = accounts.Login("nobody", "s3cret-passphrase", "10.0.0.1");
            Assert.IsFalse(wrongPassword.Ok);
            Assert.IsFalse(wrongName.Ok);
            Assert.AreEqual(wrongPassword.Message, wrongName.Message, "no way to learn which names exist");
            Assert.IsFalse(accounts.Register("alice", "another-passphrase", "10.0.0.1").Ok, "name taken");
        }

        [Test]
        public void WeakPasswordsAndBadNamesAreRefused()
        {
            Assert.IsFalse(accounts.Register("bob", "short", "x").Ok);
            Assert.IsFalse(accounts.Register("bob", "password", "x").Ok);
            Assert.IsFalse(accounts.Register("bob", "BOB", "x").Ok, "the name is no password");
            Assert.IsFalse(accounts.Register("b", "long-enough-pass", "x").Ok);
            Assert.IsFalse(accounts.Register("bo b", "long-enough-pass", "x").Ok);
            Assert.IsFalse(accounts.Register("bob", new string('x', 129), "x").Ok);
            Assert.IsTrue(accounts.Register("bob", "long-enough-pass", "x").Ok);
        }

        [Test]
        public void WrongPasswords_LockThatAddressOutOfTheAccountForAWhile_ThenForgive()
        {
            accounts.Register("alice", "s3cret-passphrase", "1.1.1.1");
            for (int i = 0; i < 5; i++)
                Assert.IsFalse(accounts.Login("alice", "wrong" + i, "2.2.2.2").Ok);
            AccountResult sixth = accounts.Login("alice", "wrong-again", "2.2.2.2");
            Assert.IsFalse(sixth.Ok);
            Assert.Greater(sixth.RetryAfterMs, 0, "locked");
            AccountResult right = accounts.Login("alice", "s3cret-passphrase", "2.2.2.2");
            Assert.IsFalse(right.Ok, "even the right password waits");
            Assert.Greater(right.RetryAfterMs, 0);
            Assert.IsTrue(accounts.Login("alice", "s3cret-passphrase", "4.4.4.4").Ok, "the owner, from another address, is NOT locked out by somebody else's guesses");
            clock.Advance(31_000);
            Assert.IsTrue(accounts.Login("alice", "s3cret-passphrase", "2.2.2.2").Ok);
            Assert.IsTrue(accounts.Login("alice", "s3cret-passphrase", "2.2.2.2").Ok, "a success clears the count");
        }

        [Test]
        public void OneAddressTryingManyAccounts_IsSlowedDown()
        {
            for (int i = 0; i < 20; i++)
                accounts.Login("name" + i, "guess-guess-guess", "9.9.9.9");
            AccountResult r = accounts.Login("another", "guess-guess-guess", "9.9.9.9");
            Assert.Greater(r.RetryAfterMs, 0);
            Assert.AreEqual(0, accounts.Throttle.RetryAfterMs("someone-else", "8.8.8.8"));
        }

        [Test]
        public void BannedAccounts_CannotLogIn()
        {
            AccountRecord a = accounts.Register("alice", "s3cret-passphrase", "x").Account;
            db.UpdateAccount(a.Id, null, null, true, "griefing");
            AccountResult r = accounts.Login("alice", "s3cret-passphrase", "x");
            Assert.IsFalse(r.Ok);
            // CHANGED DELIBERATELY (B5): the client used to be shown the operator's ban reason verbatim ("This account is banned: griefing"). It now gets a short fixed sentence with a reference
            // (ref XXXX); the evidence stays in the server's log (AccountResult.Evidence), so a ban reason cannot leak, be spoofed into a message, or be used as a channel.
            StringAssert.DoesNotContain("griefing", r.Message);
            StringAssert.StartsWith("This account is banned (ref ", r.Message);
            StringAssert.Contains(AccountService.BanReference(a.Id), r.Message);
            StringAssert.Contains("griefing", r.Evidence, "the evidence is kept for the log");
        }

        [Test]
        public void OldHashes_AreUpgradedAtLogin()
        {
            var weak = new AccountService(db, clock, new AccountPolicy { PasswordIterations = 1000 });
            AccountRecord a = weak.Register("alice", "s3cret-passphrase", "x").Account;
            Assert.IsTrue(db.GetAccount(a.Id).PasswordHash.StartsWith("pbkdf2-sha256$1000$"));
            var stronger = new AccountService(db, clock, new AccountPolicy { PasswordIterations = 2000 });
            Assert.IsTrue(stronger.Login("alice", "s3cret-passphrase", "x").Ok);
            Assert.IsTrue(db.GetAccount(a.Id).PasswordHash.StartsWith("pbkdf2-sha256$2000$"));
            Assert.IsTrue(stronger.Login("alice", "s3cret-passphrase", "x").Ok, "and it still works");
        }

        [Test]
        public void DevLogin_MakesTheAccount_AndRegistrationCanBeClosed()
        {
            AccountResult dev = accounts.DevLogin("dev");
            Assert.IsTrue(dev.Ok, dev.Message);
            Assert.AreEqual(dev.Account.Id, accounts.DevLogin("DEV").Account.Id, "the same account the second time");
            Assert.IsFalse(accounts.Login("dev", "anything-at-all", "x").Ok, "no password opens a dev account");
            accounts.Policy.AllowRegistration = false;
            Assert.IsFalse(accounts.Register("carol", "long-enough-pass", "x").Ok);
        }

        [Test]
        public void TheOperator_CanMakeAccounts_EvenWhenRegistrationIsClosed()
        {
            accounts.Policy.AllowRegistration = false;
            Assert.IsFalse(accounts.Register("carol", "long-enough-pass", "x").Ok, "players cannot");
            AccountResult made = accounts.CreateByOperator("carol", "long-enough-pass");
            Assert.IsTrue(made.Ok, made.Message);
            Assert.IsTrue(accounts.Login("carol", "long-enough-pass", "x").Ok, "and the account works");
            Assert.IsFalse(accounts.CreateByOperator("carol", "another-long-pass").Ok, "the name is taken");
            Assert.IsFalse(accounts.CreateByOperator("ca", "long-enough-pass").Ok, "the name rules still apply");
            Assert.IsFalse(accounts.CreateByOperator("dave", "short").Ok, "and the password rules");
            Assert.IsFalse(accounts.CreateByOperator("dave", "dave").Ok, "the name is no password");
        }

        [Test]
        public void ADatabaseThatIsDown_IsReportedNotThrown()
        {
            var flaky = new FlakyDatabase(db) { Down = true };
            var svc = new AccountService(flaky, clock, new AccountPolicy { PasswordIterations = 1000 });
            Assert.IsFalse(svc.Login("alice", "s3cret-passphrase", "x").Ok);
            Assert.IsFalse(svc.Register("alice", "s3cret-passphrase", "x").Ok);
            Assert.IsFalse(svc.CreateByOperator("alice", "s3cret-passphrase").Ok);
            Assert.IsFalse(svc.DevLogin("alice").Ok);
        }

        [Test]
        public void Tokens_AreSigned_ExpireAndCannotBeChanged()
        {
            var signer = new TokenSigner(TokenSigner.NewSecret());
            long now = clock.NowMs;
            string t = signer.Sign("transfer", "char-1", now + 10_000, "dungeon:7");
            Assert.IsTrue(signer.TryVerify(t, "transfer", now, out string subject, out string extra));
            Assert.AreEqual("char-1", subject);
            Assert.AreEqual("dungeon:7", extra);
            Assert.IsFalse(signer.TryVerify(t, "login", now, out _, out _), "another purpose");
            Assert.IsFalse(signer.TryVerify(t, "transfer", now + 10_001, out _, out _), "expired");
            Assert.IsFalse(signer.TryVerify(t.Substring(0, t.Length - 2) + "xx", "transfer", now, out _, out _), "altered signature");
            string[] parts = t.Split('.');
            string forged = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("v1|transfer|char-2|" + (now + 10_000) + "|")).TrimEnd('=') + "." + parts[1];
            Assert.IsFalse(signer.TryVerify(forged, "transfer", now, out _, out _), "altered body");
            Assert.IsFalse(new TokenSigner(TokenSigner.NewSecret()).TryVerify(t, "transfer", now, out _, out _), "another secret");
            Assert.IsFalse(signer.TryVerify("", "transfer", now, out _, out _));
            Assert.IsFalse(signer.TryVerify("garbage", "transfer", now, out _, out _));
        }
    }

    /// <summary>What the session layer promises, including when the database fails.</summary>
    public class SessionManagerTests
    {
        private ManualClock clock;
        private LocalFileDatabase inner;
        private FlakyDatabase db;
        private SessionManager server;
        private AccountRecord account;
        private PersistenceOptions options;

        [SetUp]
        public void SetUp()
        {
            clock = new ManualClock();
            inner = LocalFileDatabase.OpenInMemory();
            db = new FlakyDatabase(inner);
            options = new PersistenceOptions();
            server = new SessionManager(db, "srv-1", clock, options);
            account = inner.CreateAccount("alice", "hash", clock.NowMs).Value;
        }

        [TearDown]
        public void TearDown() => inner.Dispose();

        private CharacterRecord NewChar(string name, int items = 10)
        {
            return inner.CreateCharacter(account.Id, name, new Dictionary<string, string> { { "inv", items.ToString() }, { "card", name } }, 0, clock.NowMs).Value;
        }

        private LiveCharacter Open(CharacterRecord c, SessionManager on = null, string realm = RealmIds.City)
        {
            OpenResult r = (on ?? server).Open(account.Id, c.Id, realm);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.Message);
            return r.Session;
        }

        private static Dictionary<string, string> Inv(int n) => new Dictionary<string, string> { { "inv", n.ToString() } };

        private int Stored(CharacterRecord c) => int.Parse(inner.GetCharacter(c.Id).Section("inv"), CultureInfo.InvariantCulture);

        [Test]
        public void OpeningLoadsTheCommittedCharacter_AndOnlyChangesAreSaved()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter s = Open(c);
            Assert.AreEqual("10", s.SavedSection("inv"));
            SaveOutcome none = server.Save(s, new Dictionary<string, string> { { "inv", "10" }, { "card", "Aria" } });
            Assert.IsTrue(none.IsOk);
            Assert.IsFalse(none.Wrote, "nothing changed: nothing written");
            Assert.AreEqual(1, inner.GetCharacter(c.Id).Version);
            SaveOutcome one = server.Save(s, new Dictionary<string, string> { { "inv", "11" }, { "card", "Aria" } });
            Assert.IsTrue(one.Wrote);
            Assert.AreEqual(1, one.SectionsWritten, "only the section that changed");
            Assert.AreEqual(2, inner.GetCharacter(c.Id).Version);
            Assert.AreEqual(11, Stored(c));
            Assert.AreEqual(1, server.Stats.Saves);
            Assert.AreEqual(1, server.Stats.SavesSkipped);
        }

        [Test]
        public void ASecondLoginOfTheSameCharacter_IsHeld()
        {
            CharacterRecord c = NewChar("Aria");
            Open(c);
            OpenResult again = server.Open(account.Id, c.Id, RealmIds.City);
            Assert.AreEqual(DbStatus.Held, again.Status);
            Assert.IsTrue(again.HeldHere);
            var other = new SessionManager(db, "srv-2", clock, options);
            OpenResult elsewhere = other.Open(account.Id, c.Id, RealmIds.City);
            Assert.AreEqual(DbStatus.Held, elsewhere.Status);
            Assert.IsFalse(elsewhere.HeldHere);
        }

        [Test]
        public void ASessionTakenOverByAnotherServer_IsLost_AndItsLateSavesAreRefused()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter zombie = Open(c);
            var lost = new List<LiveCharacter>();
            server.SessionLost += lost.Add;
            clock.Advance(options.LeaseTtlMs + 1); // srv-1 stalls beyond its lease
            var other = new SessionManager(db, "srv-2", clock, options);
            LiveCharacter fresh = Open(c, other);
            other.Save(fresh, Inv(42));
            SaveOutcome late = server.Save(zombie, Inv(99));
            Assert.AreEqual(DbStatus.Fenced, late.Status);
            Assert.AreEqual(SessionState.Lost, zombie.State);
            Assert.AreEqual(1, lost.Count, "the game is told once");
            Assert.AreEqual(42, Stored(c), "the zombie wrote nothing");
            Assert.AreEqual(DbStatus.Fenced, server.Save(zombie, Inv(100)).Status);
            Assert.AreEqual(1, lost.Count);
            Assert.AreEqual(DbStatus.Fenced, server.Close(zombie, Inv(100)).Status);
            Assert.IsNull(server.Find(c.Id), "a lost session is forgotten when closed");
        }

        [Test]
        public void AnUnansweredSave_ThatWasStored_IsCountedOnce()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter s = Open(c);
            db.Decide = op => op == "Save" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            SaveOutcome r = server.Save(s, Inv(11));
            Assert.AreEqual(DbStatus.Unavailable, r.Status);
            Assert.AreEqual(11, Stored(c), "it was stored, the caller just did not hear");
            Assert.AreEqual(2, inner.GetCharacter(c.Id).Version);
            db.Decide = null;
            SaveOutcome next = server.Save(s, Inv(12));
            Assert.IsTrue(next.IsOk, next.Message);
            Assert.AreEqual(3, inner.GetCharacter(c.Id).Version, "the unanswered write was recognised, not repeated and not conflicting");
            Assert.AreEqual(12, Stored(c));
            Assert.AreEqual(1, server.Stats.Reconciled);
        }

        [Test]
        public void AnUnansweredSave_ThatWasNotStored_IsSentAgain()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter s = Open(c);
            db.Decide = op => op == "Save" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, server.Save(s, Inv(11)).Status);
            Assert.AreEqual(10, Stored(c));
            db.Decide = null;
            Assert.IsTrue(server.Save(s, Inv(11)).IsOk);
            Assert.AreEqual(11, Stored(c));
            Assert.AreEqual(2, inner.GetCharacter(c.Id).Version);
        }

        [Test]
        public void WhileAnUnansweredWriteCannotBeSettled_NothingIsWritten()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter s = Open(c);
            int writes = 0;
            db.Decide = op => op == "Save" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            server.Save(s, Inv(11));
            db.Decide = op => { if (op == "Save") writes++; return op == "GetCharacter" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None; };
            SaveOutcome r = server.Save(s, Inv(12));
            Assert.AreEqual(DbStatus.Unavailable, r.Status, "the first write is not settled, the database cannot be asked");
            Assert.AreEqual(0, writes, "so nothing new is written on top of it");
        }

        [Test]
        public void ATrade_IsStoredAtomically_AndTheStoredTotalNeverChanges()
        {
            CharacterRecord a = NewChar("Aria"), b = NewChar("Bryn");
            LiveCharacter sa = Open(a), sb = Open(b);
            SaveOutcome r = server.SaveTogether(new[]
            {
                new SessionManager.Part { Session = sa, Sections = Inv(7) },
                new SessionManager.Part { Session = sb, Sections = Inv(13) },
            });
            Assert.IsTrue(r.IsOk, r.Message);
            Assert.AreEqual(7, Stored(a));
            Assert.AreEqual(13, Stored(b));
            Assert.AreEqual(2, inner.GetCharacter(a.Id).Version);
            Assert.AreEqual(2, inner.GetCharacter(b.Id).Version);
            Assert.AreEqual(1, server.Stats.AtomicSaves);
        }

        [Test]
        public void ATradeThatCannotBeStoredYet_BlocksSavingEitherAlone_UntilItIs()
        {
            CharacterRecord a = NewChar("Aria"), b = NewChar("Bryn");
            LiveCharacter sa = Open(a), sb = Open(b);
            db.Down = true;
            SaveOutcome r = server.SaveTogether(new[]
            {
                new SessionManager.Part { Session = sa, Sections = Inv(7) },
                new SessionManager.Part { Session = sb, Sections = Inv(13) },
            });
            Assert.AreEqual(DbStatus.Unavailable, r.Status);
            Assert.IsTrue(sa.HasUnsettledTrade && sb.HasUnsettledTrade);
            db.Down = false;
            // an autosave of one of them must not store its half of the trade alone
            db.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None;
            int singleSaves = 0;
            db.Decide = op =>
            {
                if (op == "Save") singleSaves++;
                return op == "SaveMany" ? FlakyDatabase.Fault.Before : FlakyDatabase.Fault.None;
            };
            Assert.AreEqual(DbStatus.Unavailable, server.Save(sa, Inv(7)).Status);
            Assert.AreEqual(0, singleSaves);
            Assert.AreEqual(10, Stored(a));
            Assert.AreEqual(10, Stored(b));
            // the database is back: the next attempt stores the trade for both
            db.Decide = null;
            Assert.IsTrue(server.Save(sa, Inv(7)).IsOk);
            Assert.AreEqual(7, Stored(a));
            Assert.AreEqual(13, Stored(b));
            Assert.IsFalse(sa.HasUnsettledTrade || sb.HasUnsettledTrade);
        }

        [Test]
        public void AnUnansweredTrade_ThatWasStored_IsRecognised_AndNotRepeated()
        {
            CharacterRecord a = NewChar("Aria"), b = NewChar("Bryn");
            LiveCharacter sa = Open(a), sb = Open(b);
            db.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            SaveOutcome r = server.SaveTogether(new[]
            {
                new SessionManager.Part { Session = sa, Sections = Inv(7) },
                new SessionManager.Part { Session = sb, Sections = Inv(13) },
            });
            Assert.AreEqual(DbStatus.Unavailable, r.Status);
            Assert.AreEqual(7, Stored(a));
            db.Decide = null;
            Assert.IsTrue(server.Save(sb, Inv(14)).IsOk);
            Assert.AreEqual(3, inner.GetCharacter(b.Id).Version, "the trade once, then the save");
            Assert.AreEqual(2, inner.GetCharacter(a.Id).Version);
            Assert.AreEqual(7, Stored(a));
            Assert.AreEqual(14, Stored(b));
        }

        [Test]
        public void ATradeThatCanNeverBeStored_LosesBothCharacters_SoNeitherKeepsWhatWasNeverStored()
        {
            CharacterRecord a = NewChar("Aria"), b = NewChar("Bryn");
            LiveCharacter sa = Open(a), sb = Open(b);
            var lost = new List<LiveCharacter>();
            server.SessionLost += lost.Add;
            // bryn's character is taken by another server (this one stalled beyond its lease)
            clock.Advance(options.LeaseTtlMs + 1);
            var other = new SessionManager(db, "srv-2", clock, options);
            Open(b, other);
            SaveOutcome r = server.SaveTogether(new[]
            {
                new SessionManager.Part { Session = sa, Sections = Inv(7) },
                new SessionManager.Part { Session = sb, Sections = Inv(13) },
            });
            Assert.IsFalse(r.IsOk);
            Assert.AreEqual(SessionState.Lost, sa.State, "aria is lost too: her half of a trade that never happened must not survive");
            Assert.AreEqual(SessionState.Lost, sb.State);
            Assert.AreEqual(2, lost.Count);
            Assert.AreEqual(10, Stored(a));
            Assert.AreEqual(10, Stored(b));
            Assert.AreEqual(1, server.Stats.GroupsFailed);
        }

        [Test]
        public void AHandOffInsideOneServer_FreezesThenReopensWithANewEpoch()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter s = Open(c, realm: RealmIds.City);
            long epoch = s.Token.Epoch;
            TransferOutcome begin = server.BeginTransfer(s, RealmIds.World, Inv(9));
            Assert.IsTrue(begin.IsOk, begin.Message);
            Assert.AreEqual(SessionState.InTransit, s.State);
            Assert.AreEqual(9, Stored(c), "the final state of the realm left is committed at the hand-off");
            Assert.AreEqual(DbStatus.Frozen, server.Save(s, Inv(8)).Status, "frozen until the destination has it");
            TransferOutcome done = server.CompleteTransfer(s, RealmIds.World);
            Assert.IsTrue(done.IsOk, done.Message);
            Assert.AreEqual(SessionState.Active, s.State);
            Assert.AreEqual(epoch + 1, s.Token.Epoch);
            Assert.AreEqual(RealmIds.World, s.Host.Realm);
            Assert.IsTrue(server.Save(s, Inv(8)).IsOk);
            Assert.AreEqual(8, Stored(c));
        }

        [Test]
        public void AnUnansweredHandOff_IsFoundStored_AndCompletes()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter s = Open(c);
            db.Decide = op => op == "BeginTransfer" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, server.BeginTransfer(s, RealmIds.World, Inv(9)).Status);
            db.Decide = null;
            // asking to complete settles the unanswered begin first
            TransferOutcome done = server.CompleteTransfer(s, RealmIds.World);
            Assert.IsTrue(done.IsOk, done.Message);
            Assert.AreEqual(SessionState.Active, s.State);
            Assert.AreEqual(9, Stored(c));
        }

        [Test]
        public void AnUnansweredAccept_CanBeRepeated()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter s = Open(c);
            Assert.IsTrue(server.BeginTransfer(s, RealmIds.World, Inv(9)).IsOk);
            db.Decide = op => op == "AcceptTransfer" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None;
            Assert.AreEqual(DbStatus.Unavailable, server.CompleteTransfer(s, RealmIds.World).Status);
            db.Decide = null;
            Assert.IsTrue(server.CompleteTransfer(s, RealmIds.World).IsOk, "the same accept again returns the same grant");
            Assert.AreEqual(SessionState.Active, s.State);
            Assert.IsTrue(server.Save(s, Inv(8)).IsOk);
        }

        [Test]
        public void AHandOffToAnotherServer_IsTakenOnce_AndTheSourceIsFenced()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter onCity = Open(c);
            var dungeonHost = new SessionManager(db, "dungeon-1", clock, options);
            TransferOutcome begin = server.BeginTransfer(onCity, RealmIds.Dungeon("5"), Inv(9), "dungeon-1");
            Assert.IsTrue(begin.IsOk, begin.Message);
            // nobody else can take it meanwhile
            Assert.AreEqual(DbStatus.InTransit, new SessionManager(db, "srv-3", clock, options).Open(account.Id, c.Id, RealmIds.City).Status);
            OpenResult wrong = new SessionManager(db, "dungeon-2", clock, options).Accept(account.Id, c.Id, begin.Ticket.TransferId, RealmIds.Dungeon("5"));
            Assert.AreEqual(DbStatus.Fenced, wrong.Status, "another host cannot use the ticket");
            OpenResult accepted = dungeonHost.Accept(account.Id, c.Id, begin.Ticket.TransferId, RealmIds.Dungeon("5"));
            Assert.IsTrue(accepted.IsOk, accepted.Message);
            Assert.AreEqual("9", accepted.Record.Section("inv"), "the dungeon loads exactly what the city committed");
            OpenResult again = dungeonHost.Accept(account.Id, c.Id, begin.Ticket.TransferId, RealmIds.Dungeon("5"));
            Assert.AreSame(accepted.Session, again.Session, "an unanswered accept repeated gives the same session");
            server.Detach(onCity);
            Assert.IsNull(server.Find(c.Id));
            Assert.IsTrue(dungeonHost.Save(accepted.Session, Inv(8)).IsOk);
            Assert.AreEqual(8, Stored(c));
        }

        [Test]
        public void ALogoutDuringADatabaseOutage_IsNeverDropped()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter s = Open(c);
            db.Down = true;
            SaveOutcome r = server.Close(s, Inv(5));
            Assert.AreEqual(DbStatus.Unavailable, r.Status);
            Assert.AreEqual(SessionState.Closing, s.State);
            Assert.AreSame(s, server.Find(c.Id), "still held: it has a final state to store");
            Assert.AreEqual(DbStatus.Held, server.Open(account.Id, c.Id, RealmIds.City).Status, "cannot log in again meanwhile");
            Assert.AreEqual(1, server.Pump(), "one waiting");
            clock.Advance(options.RetryIntervalMs + 1);
            db.Down = false;
            Assert.AreEqual(0, server.Pump());
            Assert.AreEqual(SessionState.Closed, s.State);
            Assert.AreEqual(5, Stored(c));
            Assert.IsNull(inner.GetCharacter(c.Id).Lease);
            Assert.IsNull(server.Find(c.Id));
        }

        [Test]
        public void ALogoutWhileInTransit_TakesTheCharacterBackThenReleasesIt()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter s = Open(c);
            Assert.IsTrue(server.BeginTransfer(s, RealmIds.World, Inv(9)).IsOk);
            SaveOutcome r = server.Close(s, Inv(7));
            Assert.IsTrue(r.IsOk, r.Message);
            Assert.AreEqual(7, Stored(c));
            Assert.IsNull(inner.GetCharacter(c.Id).Lease);
            Assert.AreEqual(DbStatus.Ok, server.Open(account.Id, c.Id, RealmIds.City).Status);
        }

        [Test]
        public void SessionsKeepTheirLeaseWhileIdle_AndAnAuthorityThatCannotBeConfirmedIsDoubtful()
        {
            CharacterRecord c = NewChar("Aria");
            LiveCharacter s = Open(c);
            Assert.IsFalse(server.IsAuthorityDoubtful(s));
            for (int i = 0; i < 10; i++)
            {
                clock.Advance(options.RenewIntervalMs + 1);
                server.Pump();
            }
            Assert.IsTrue(inner.GetCharacter(c.Id).Lease.ExpiresMs > clock.NowMs, "renewed by the pump");
            Assert.AreEqual(DbStatus.Held, new SessionManager(db, "srv-2", clock, options).Open(account.Id, c.Id, RealmIds.City).Status);
            db.Down = true;
            clock.Advance(options.LeaseTtlMs * 9 / 10);
            Assert.IsTrue(server.IsAuthorityDoubtful(s), "no confirmation for most of the lease: the game should freeze the player");
            db.Down = false;
            server.Pump();
            Assert.IsFalse(server.IsAuthorityDoubtful(s));
        }

        [Test]
        public void AServerThatRestarts_CanReopenItsCharactersAtOnce()
        {
            CharacterRecord c = NewChar("Aria");
            Open(c);
            var restarted = new SessionManager(db, "srv-1", clock, options); // same id: a new generation
            OpenResult r = restarted.Open(account.Id, c.Id, RealmIds.City);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.Message);
            Assert.IsNotNull(r.Voided);
        }
    }
}
#endif
