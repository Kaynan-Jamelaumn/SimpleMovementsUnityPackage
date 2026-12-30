#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>A database that forwards every call, counts them, remembers the lookup keys it was given and can be told to fail: what the resume tests look through.</summary>
    internal sealed class RecordingDatabase : DelegatingDatabase
    {
        public readonly Dictionary<string, int> Calls = new Dictionary<string, int>();
        public readonly List<string> IssuedKeys = new List<string>();
        public readonly List<string> UsedKeys = new List<string>();
        public bool OutageOnUse;
        public bool OutageOnGetAccount;
        /// <summary>The token the database accepted is reported as made under an OLDER session generation (a provider that forgot to check it).</summary>
        public bool StaleGenOnUse;
        public DbStatus? UpdateAccountResult;

        public RecordingDatabase(ICharacterDatabase inner) : base(inner)
        {
        }

        private void Count(string name)
        {
            lock (Calls)
                Calls[name] = (Calls.TryGetValue(name, out int n) ? n : 0) + 1;
        }

        public int Count(Func<string, bool> filter)
        {
            lock (Calls)
                return Calls.Where(kv => filter(kv.Key)).Sum(kv => kv.Value);
        }

        public int Total
        {
            get
            {
                lock (Calls)
                    return Calls.Values.Sum();
            }
        }

        public void Reset()
        {
            lock (Calls)
                Calls.Clear();
            IssuedKeys.Clear();
            UsedKeys.Clear();
        }

        public override DbResult<DeviceTokenInfo> IssueDeviceToken(string accountId, string tokenHash, long nowMs, long ttlMs, string source)
        {
            Count("IssueDeviceToken");
            IssuedKeys.Add(tokenHash);
            return base.IssueDeviceToken(accountId, tokenHash, nowMs, ttlMs, source);
        }

        public override DeviceTokenUse UseDeviceToken(string tokenHash, long nowMs, long ttlMs, string newTokenHash, long replayGraceMs)
        {
            Count("UseDeviceToken");
            UsedKeys.Add(tokenHash);
            if (OutageOnUse)
                throw new DbUnavailableException("simulated outage");
            DeviceTokenUse use = base.UseDeviceToken(tokenHash, nowMs, ttlMs, newTokenHash, replayGraceMs);
            if (StaleGenOnUse && use.Token != null)
                use.Token.SessionGen = 0;
            return use;
        }

        public override AccountRecord GetAccount(string accountId)
        {
            Count("GetAccount");
            if (OutageOnGetAccount)
                throw new DbUnavailableException("simulated outage");
            return base.GetAccount(accountId);
        }

        public override AccountRecord FindAccountByName(string name)
        {
            Count("FindAccountByName");
            return base.FindAccountByName(name);
        }

        public override DbStatus UpdateAccount(string accountId, string passwordHash, long? lastLoginMs, bool? banned, string banReason)
        {
            Count("UpdateAccount");
            if (UpdateAccountResult.HasValue && !string.IsNullOrEmpty(passwordHash))
                return UpdateAccountResult.Value;
            return base.UpdateAccount(accountId, passwordHash, lastLoginMs, banned, banReason);
        }

        public override DbResult<long> BumpSessionGen(string accountId, long nowMs, string reason)
        {
            Count("BumpSessionGen");
            return base.BumpSessionGen(accountId, nowMs, reason);
        }

        public override DbStatus RevokeDeviceToken(string tokenHash)
        {
            Count("RevokeDeviceToken");
            return base.RevokeDeviceToken(tokenHash);
        }

        public override int RevokeAllDeviceTokens(string accountId)
        {
            Count("RevokeAllDeviceTokens");
            return base.RevokeAllDeviceTokens(accountId);
        }
    }

    /// <summary>One resume rig: a database (wrapped in a recorder), a manual clock that steps everything, an account service made from a policy, and a way to restart the service over the same database (a hub restart).</summary>
    internal sealed class ResumeKit : IDisposable
    {
        public const string Password = "a-long-enough-pass-1";
        public readonly ManualClock Clock = new ManualClock(1_700_000_000_000L);
        public readonly RecordingDatabase Db;
        public readonly AccountPolicy Policy;
        public readonly TestMetricsRegistry Metrics = new TestMetricsRegistry();
        public AccountService Svc;
        private int generation;

        public ResumeKit(ICharacterDatabase inner, Action<AccountPolicy> tweak = null, bool lenientThrottle = false)
        {
            Db = new RecordingDatabase(inner);
            Policy = new AccountPolicy
            {
                PasswordIterations = PasswordHasher.MinIterations,
                RegistrationsPerAddressPerHour = 0,
                RegistrationsPerNetworkPerHour = 0,
                RegistrationsPerMinute = 0,
                HashAttemptsBurst = 0,
                ResumeAttemptsBurst = 0,
                TokenRandom = new DeterministicRandom("resume-kit-tokens"),
            };
            tweak?.Invoke(Policy);
            Lenient = lenientThrottle;
            Svc = NewService();
        }

        public bool Lenient;

        public AccountService NewService()
        {
            LoginThrottle t = null;
            if (Lenient)
                t = new LoginThrottle(Clock, 12, new byte[16]) { FreeAccountFailures = int.MaxValue / 4, FreeGlobalAccountFailures = int.MaxValue / 4, FreeRemoteFailures = int.MaxValue / 4, SprayDistinctAccounts = 1000 };
            var s = new AccountService(Db, Clock, Policy, t);
            s.AttachTelemetry(Metrics);
            return s;
        }

        /// <summary>A hub restart: a new service over the same database (the throttles and budgets start empty; the tokens are in the database).</summary>
        public void Restart()
        {
            generation++;
            Policy.TokenRandom = new DeterministicRandom("resume-kit-tokens-" + generation);
            Svc = NewService();
        }

        public static string Key(string ip) => AddressKey.ForConnection(ip, false).Key;

        public AccountRecord Register(string name, string password = Password)
        {
            AccountResult r = Svc.Register(name, password, Key("10.250.0.1"));
            Assert.IsTrue(r.Ok, r.Message);
            return r.Account;
        }

        /// <summary>A login that asks to be remembered; returns the token (a copy).</summary>
        public byte[] Remember(string name, string ip = "10.0.0.5", string password = Password)
        {
            AccountResult r = Svc.Login(name, password, Key(ip), false, true);
            Assert.IsTrue(r.Ok, r.Message);
            Assert.IsNotNull(r.ResumeToken, "a remembered login gets a token");
            return (byte[])r.ResumeToken.Clone();
        }

        public AccountResult Resume(byte[] token, string ip = "10.0.0.5") => Svc.Resume(token, Key(ip));

        public static string Hx(byte[] b) => Hex.Encode(b);

        public void Dispose() => Db.Dispose();
    }

    /// <summary>The resume (device) token flow of the account service (CH24) against a real provider: the token state machine, the binding, the revocations, the throttles, the resource bounds and a seeded model-based explorer.</summary>
    public abstract class AccountsP3ResumeTestsBase
    {
        protected abstract ICharacterDatabase CreateDb();

        private ResumeKit Kit(Action<AccountPolicy> tweak = null, bool lenient = false) => new ResumeKit(CreateDb(), tweak, lenient);

        // ================================================================== issue
        [Test]
        public void ALoginThatAsksToBeRememberedGetsARandom128BitToken_AndNeverOtherwise()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                AccountResult plain = k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("10.0.0.5"));
                Assert.IsTrue(plain.Ok);
                Assert.IsNull(plain.ResumeToken, "no flag, no token");
                Assert.AreEqual(0, k.Db.Calls.TryGetValue("IssueDeviceToken", out int n) ? n : 0);
                AccountResult remembered = k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("10.0.0.5"), false, true);
                Assert.AreEqual(16, remembered.ResumeToken.Length);
                AccountResult second = k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("10.0.0.5"), false, true);
                CollectionAssert.AreNotEqual(remembered.ResumeToken, second.ResumeToken, "every token is fresh");
                Assert.IsFalse(remembered.ResumeToken.All(b => b == 0));
            }
            using (ResumeKit off = Kit(p => p.ResumeTokens = false))
            {
                off.Register("bob");
                AccountResult r = off.Svc.Login("bob", ResumeKit.Password, ResumeKit.Key("10.0.0.5"), false, true);
                Assert.IsTrue(r.Ok);
                Assert.IsNull(r.ResumeToken, "tokens switched off: the flag is ignored");
                Assert.IsFalse(off.Resume(new byte[16]).Ok);
            }
        }

        [Test]
        public void TheDefaultRandomSourceIsTheOperatingSystemsGenerator_TokensDoNotRepeat()
        {
            using (ICharacterDatabase db = CreateDb())
            {
                var svc = new AccountService(db, new ManualClock(), new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0, ResumeAttemptsBurst = 0 });
                Assert.IsTrue(svc.Register("alice", ResumeKit.Password, "10.0.0.5").Ok);
                var seen = new HashSet<string>();
                for (int i = 0; i < 40; i++)
                {
                    AccountResult r = svc.Login("alice", ResumeKit.Password, "10.0.0.5", false, true);
                    Assert.IsTrue(seen.Add(Hex.Encode(r.ResumeToken)), "a repeated token");
                }
            }
        }

        [Test]
        public void OnlyAHashOfTheTokenIsEverStored_NotTheTokenItsPlainHashNorTheAddress()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] token = k.Remember("alice", "203.0.113.77");
                string rawHex = ResumeKit.Hx(token);
                string rawBase64 = Convert.ToBase64String(token);
                string plainSha;
                using (SHA256 sha = SHA256.Create())
                    plainSha = Hex.Encode(sha.ComputeHash(token));
                Assert.AreEqual(1, k.Db.IssuedKeys.Count);
                string stored = k.Db.IssuedKeys[0];
                Assert.AreEqual(64, stored.Length);
                Assert.IsTrue(stored.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')));
                Assert.AreNotEqual(rawHex, stored);
                StringAssert.DoesNotContain(rawHex, stored);
                Assert.AreNotEqual(plainSha, stored, "not even the bare SHA-256 of the token: the network is part of the lookup key");
                List<DeviceTokenInfo> rows = k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs);
                Assert.AreEqual(1, rows.Count);
                string everything = string.Join("|", rows.Select(r => r.Id + "," + r.AccountId + "," + r.Source)) + "|" + string.Join("|", k.Db.ReadAudit(1000, null).Select(e => e.ToString()));
                StringAssert.DoesNotContain(rawHex, everything);
                StringAssert.DoesNotContain(rawBase64, everything);
                StringAssert.DoesNotContain("203.0.113", everything, "the address (or its prefix) is never stored in the clear");
                Assert.AreEqual("net4/24", rows[0].Source, "only the KIND of binding is recorded");
                Assert.AreEqual(stored.Substring(0, 12), rows[0].Id);
            }
        }

        // ================================================================== rotation, grace, replay
        [Test]
        public void AResumeRotatesTheToken_TheFreshOneWorks_TheOldOneOnlyInsideTheGrace()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] t0 = k.Remember("alice");
                k.Clock.Advance(5_000);
                AccountResult r1 = k.Resume(t0);
                Assert.IsTrue(r1.Ok, r1.Message);
                Assert.AreEqual(a.Id, r1.Account.Id);
                byte[] t1 = r1.ResumeToken;
                Assert.AreEqual(16, t1.Length);
                CollectionAssert.AreNotEqual(t0, t1, "rotated");
                k.Clock.Advance(1_000);
                AccountResult r2 = k.Resume(t1);
                Assert.IsTrue(r2.Ok, "the new token works");
                CollectionAssert.AreNotEqual(t1, r2.ResumeToken);
                // t1 was rotated away one second ago: the previous token still works inside the grace (the answer that carried the new one may have been lost)
                k.Clock.Advance(1_000);
                AccountResult viaPrevious = k.Resume(t1);
                Assert.IsTrue(viaPrevious.Ok, "inside the replay grace: " + viaPrevious.Message);
                Assert.IsFalse(viaPrevious.Replayed);
                // ...and the token that answer replaced (r2's) is gone (its delivery is assumed to have failed)
                Assert.IsFalse(k.Resume(r2.ResumeToken).Ok);
            }
        }

        [Test]
        public void ALostAnswerDoesNotLockTheOwnerOut_TheClientRetriesWithItsOldTokenAndCatchesUp()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                byte[] t0 = k.Remember("alice");
                k.Clock.Advance(1_000);
                AccountResult lost = k.Resume(t0); // the server rotated; the answer never arrived: the client still holds t0
                Assert.IsTrue(lost.Ok);
                k.Clock.Advance(20_000);
                AccountResult retry = k.Resume(t0);
                Assert.IsTrue(retry.Ok, "inside the grace the old token works: " + retry.Message);
                k.Clock.Advance(1_000);
                Assert.IsTrue(k.Resume(retry.ResumeToken).Ok, "and the client is back on the chain");
            }
        }

        [Test]
        public void AReplayBeyondTheGraceRevokesThatDevicesTokens_NotTheAccountsOtherDevices_LeavesAuditEvidence_AndTheClientOnlyHearsNeedPassword()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] phone = k.Remember("alice", "10.0.0.5");
                byte[] laptop = k.Remember("alice", "10.0.0.6");
                k.Clock.Advance(1_000);
                AccountResult rotated = k.Resume(phone); // phone's old token is now "previous"
                Assert.IsTrue(rotated.Ok);
                k.Clock.Advance(k.Policy.ResumeReplayGraceMs + 1_000);
                AccountResult thief = k.Resume(phone); // somebody holds a copy of the old token
                Assert.IsFalse(thief.Ok);
                Assert.IsTrue(thief.Replayed, "theft evidence");
                Assert.AreEqual(LoginOutcome.NeedPassword, thief.Outcome);
                Assert.AreEqual(AccountService.NeedPasswordText, thief.Message);
                Assert.IsNull(thief.ResumeToken);
                Assert.IsFalse(k.Resume(rotated.ResumeToken).Ok, "the device's current token is revoked too (somebody holds a copy of its chain)");
                Assert.IsTrue(k.Resume(laptop, "10.0.0.6").Ok, "the account's OTHER devices are not signed out by a stale copy of one device's token");
                Assert.AreEqual(1, k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs).Count);
                List<AuditEntry> audit = k.Db.ReadAudit(1000, null);
                Assert.IsTrue(audit.Any(e => e.Kind == "auth.resume.replayed" && e.AccountId == a.Id), "an audit row: " + string.Join("; ", audit.Select(e => e.Kind)));
                Assert.IsFalse(audit.Any(e => e.Detail.Contains(ResumeKit.Hx(phone)) || e.Detail.Contains(Convert.ToBase64String(phone))), "never the token");
                // the owner logs in with the password and is remembered again
                Assert.IsNotNull(k.Remember("alice"));
            }
        }

        [Test]
        public void AnOldTokenOlderThanThePreviousOneIsATombstone_AReplayOfThatDeviceOnly()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] t0 = k.Remember("alice");
                k.Clock.Advance(1_000);
                byte[] t1 = k.Resume(t0).ResumeToken;
                k.Clock.Advance(1_000);
                AccountResult r2 = k.Resume(t1);
                byte[] t2 = r2.ResumeToken;
                k.Clock.Advance(k.Policy.ResumeReplayGraceMs * 3);
                AccountResult ancient = k.Resume(t0); // two rotations ago: the database keeps it as a tombstone
                Assert.IsFalse(ancient.Ok);
                Assert.IsTrue(ancient.Replayed, "a copy of a token that was replaced twice ago exists: evidence");
                Assert.IsFalse(k.Resume(t2).Ok, "the device's chain is revoked");
                Assert.AreEqual(0, k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs).Count);
            }
        }

        // ================================================================== binding
        [Test]
        public void ATokenIsBoundToTheSourcePrefix_AnotherNetworkIsJustAnUnknownToken_NothingIsConsumedOrRotated()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                byte[] token = k.Remember("alice", "10.0.0.5");
                k.Db.Reset();
                AccountResult thief = k.Resume(token, "10.0.1.5"); // another /24
                Assert.IsFalse(thief.Ok);
                Assert.AreEqual(LoginOutcome.NeedPassword, thief.Outcome);
                Assert.AreEqual(1, k.Db.Total, "one lookup, nothing else");
                Assert.AreEqual(1, k.Db.Count(n => n == "UseDeviceToken"));
                Assert.AreEqual(0, k.Db.Count(n => n == "RevokeDeviceToken" || n == "RevokeAllDeviceTokens" || n == "BumpSessionGen"));
                // the owner's token is exactly as it was: not consumed, not rotated, not revoked
                AccountResult mine = k.Resume(token, "10.0.0.200"); // the same /24
                Assert.IsTrue(mine.Ok, mine.Message);
                // and from the other network the thief can never use the new one either
                Assert.IsFalse(k.Resume(mine.ResumeToken, "10.0.2.9").Ok);
                Assert.IsTrue(k.Resume(mine.ResumeToken, "10.0.0.7").Ok);
            }
        }

        [Test]
        public void TheV6BindingIsTheFirst48Bits_AndNoBindingMeansAnywhere()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                byte[] token = k.Remember("alice", "2001:db8:abcd:1::5");
                Assert.IsFalse(k.Resume(token, "2001:db8:abce:1::5").Ok, "another /48");
                AccountResult same = k.Resume(token, "2001:db8:abcd:ffff::99"); // the same /48, another /64
                Assert.IsTrue(same.Ok, same.Message);
                Assert.IsFalse(k.Resume(same.ResumeToken, "10.0.0.5").Ok, "a v4 address is another network");
            }
            using (ResumeKit open = Kit(p => p.TokenBinding = TokenBinding.None))
            {
                open.Register("bob");
                byte[] token = open.Remember("bob", "10.0.0.5");
                AccountResult far = open.Resume(token, "198.51.100.9");
                Assert.IsTrue(far.Ok, "no binding to a network: " + far.Message);
                Assert.AreEqual("any", open.Db.ListDeviceTokens(open.Svc.Login("bob", ResumeKit.Password, ResumeKit.Key("10.0.0.5")).Account.Id, open.Clock.NowMs)[0].Source);
            }
        }

        // ================================================================== expiry, limits
        [Test]
        public void AnExpiredTokenIsRefused_TheLifetimeSlidesWithEveryUse()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                long ttl = k.Policy.ResumeTokenTtlMs;
                byte[] unused = k.Remember("alice", "10.0.0.5");
                byte[] used = k.Remember("alice", "10.0.0.6");
                // use the second one every 20 days for 100 days: it stays alive; the first one, never used, dies at the end of its lifetime
                byte[] current = used;
                for (int i = 0; i < 5; i++)
                {
                    k.Clock.Advance(20L * 24 * 3_600_000);
                    AccountResult r = k.Resume(current, "10.0.0.6");
                    Assert.IsTrue(r.Ok, "sliding: use " + i + " " + r.Message);
                    current = r.ResumeToken;
                }
                Assert.AreEqual(100L * 24 * 3_600_000, 5 * 20L * 24 * 3_600_000);
                Assert.IsFalse(k.Resume(unused, "10.0.0.5").Ok, "100 days unused is more than " + ttl + " ms");
                k.Clock.Advance(ttl + 1);
                Assert.IsFalse(k.Resume(current, "10.0.0.6").Ok, "unused for a whole lifetime");
            }
        }

        [Test]
        public void AtMostFiveTokensPerAccount_TheLeastRecentlyUsedGoes()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                var tokens = new List<byte[]>();
                for (int i = 0; i < 7; i++)
                {
                    k.Clock.Advance(1_000);
                    tokens.Add(k.Remember("alice", "10.0.0.5"));
                    Assert.LessOrEqual(k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs).Count, 5);
                }
                Assert.AreEqual(5, k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs).Count);
                Assert.IsFalse(k.Resume(tokens[0]).Ok);
                Assert.IsFalse(k.Resume(tokens[1]).Ok);
                for (int i = 2; i < 7; i++)
                {
                    k.Clock.Advance(1_000);
                    Assert.IsTrue(k.Resume(tokens[i]).Ok, "token " + i);
                }
            }
        }

        // ================================================================== every token dies
        [Test]
        public void EveryTokenDiesOnAPasswordChange_ABan_AnOperatorReset_AndLogOutEverywhere_AndAnUnbanDoesNotRevivePreviousOnes()
        {
            string[] ways = { "change", "ban", "reset", "everywhere", "ban-banid" };
            foreach (string way in ways)
            {
                using (ResumeKit k = Kit())
                {
                    AccountRecord a = k.Register("alice");
                    AccountRecord other = k.Register("bystander");
                    byte[] phone = k.Remember("alice", "10.0.0.5");
                    byte[] laptop = k.Remember("alice", "10.0.0.6");
                    byte[] rotated = k.Resume(laptop, "10.0.0.6").ResumeToken;
                    byte[] bystander = k.Remember("bystander", "10.0.0.7");
                    long genBefore = k.Db.GetAccount(a.Id).SessionGen;
                    switch (way)
                    {
                        case "change": Assert.IsTrue(k.Svc.ChangePassword(a.Id, ResumeKit.Password, "a-new-long-password-9", ResumeKit.Key("10.0.0.5")).Ok); break;
                        case "ban": Assert.IsTrue(k.Db.BanAccount(a.Id, 0, "test", k.Clock.NowMs, "operator").IsOk); break;
                        case "ban-banid": Assert.IsTrue(k.Db.UpdateAccount(a.Id, null, null, true, "test") == DbStatus.Ok); break;
                        case "reset": Assert.IsTrue(k.Svc.SetPasswordByOperator("alice", "an-operator-set-password-3").Ok); break;
                        case "everywhere": Assert.IsTrue(k.Svc.LogOutEverywhere(a.Id, ResumeKit.Password, ResumeKit.Key("10.0.0.5")).Ok); break;
                    }
                    Assert.Greater(k.Db.GetAccount(a.Id).SessionGen, genBefore, way + ": a new session generation");
                    k.Clock.Advance(1_000);
                    Assert.IsFalse(k.Resume(phone, "10.0.0.5").Ok, way + ": the phone's token");
                    Assert.IsFalse(k.Resume(laptop, "10.0.0.6").Ok, way + ": the laptop's previous token (inside the grace!)");
                    Assert.IsFalse(k.Resume(rotated, "10.0.0.6").Ok, way + ": the laptop's current token");
                    Assert.AreEqual(0, k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs).Count, way);
                    AccountResult untouched = k.Resume(bystander, "10.0.0.7");
                    Assert.IsTrue(untouched.Ok, way + ": another account's token is not affected");
                    Assert.AreEqual(other.Id, untouched.Account.Id);
                    if (way.StartsWith("ban"))
                    {
                        Assert.IsTrue(k.Db.UnbanAccount(a.Id, k.Clock.NowMs, "operator") == DbStatus.Ok);
                        Assert.IsFalse(k.Resume(phone, "10.0.0.5").Ok, "lifting the ban does not bring an older token back");
                        Assert.IsFalse(k.Resume(rotated, "10.0.0.6").Ok);
                    }
                }
            }
        }

        [Test]
        public void ABannedAccountNeverGetsASession_NotWithAPassword_NotWithATokenMadeBeforeTheBan_NotWithOneIssuedDuringIt()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] before = k.Remember("alice");
                Assert.IsTrue(k.Db.BanAccount(a.Id, 0, "cheating", k.Clock.NowMs, "operator").IsOk);
                AccountResult login = k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("10.0.0.5"), false, true);
                Assert.IsFalse(login.Ok);
                Assert.IsNull(login.ResumeToken);
                Assert.IsFalse(k.Resume(before).Ok);
                Assert.AreEqual(DbStatus.Banned, k.Db.IssueDeviceToken(a.Id, new string('a', 64), k.Clock.NowMs, 1000, "x").Status, "the database refuses to issue one to a banned account");
                // a temporary ban that has run out is not a ban any more (and the account logs in again)
                AccountRecord b = k.Register("bob");
                Assert.IsTrue(k.Db.BanAccount(b.Id, k.Clock.NowMs + 60_000, "short", k.Clock.NowMs, "operator").IsOk);
                Assert.IsFalse(k.Svc.Login("bob", ResumeKit.Password, ResumeKit.Key("10.0.0.5")).Ok);
                k.Clock.Advance(61_000);
                Assert.IsTrue(k.Svc.Login("bob", ResumeKit.Password, ResumeKit.Key("10.0.0.5"), false, true).Ok, "the ban ended by itself");
            }
        }

        // ================================================================== cost, throttles, indistinguishability
        [Test]
        public void AResumeSkipsThePasswordHashEntirely_AndAnUnknownTokenCostsExactlyOneLookup()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                byte[] token = k.Remember("alice");
                long hashes = k.Policy.Gate.Completed;
                k.Db.Reset();
                var rng = new DeterministicRandom("unknown-tokens");
                for (int i = 0; i < 200; i++)
                {
                    var random = new byte[16];
                    rng.GetBytes(random);
                    Assert.IsFalse(k.Resume(random, "10.1." + (i % 200) + ".1").Ok);
                }
                Assert.AreEqual(200, k.Db.Total, "one indexed lookup each and nothing else");
                Assert.AreEqual(200, k.Db.Count(n => n == "UseDeviceToken"));
                Assert.AreEqual(hashes, k.Policy.Gate.Completed, "no password hash was started");
                k.Db.Reset();
                Assert.IsTrue(k.Resume(token).Ok);
                Assert.AreEqual(hashes, k.Policy.Gate.Completed, "a good resume does not hash either");
                Assert.AreEqual(3, k.Db.Total, "a good resume: the rotation, the account, the last-login time");
            }
        }

        [Test]
        public void AMassReconnectAfterAHubRestartCostsLookupsOnly()
        {
            using (ResumeKit k = Kit(null, true))
            {
                var tokens = new Dictionary<string, byte[]>();
                for (int i = 0; i < 60; i++)
                {
                    k.Register("player-" + i);
                    tokens["player-" + i] = k.Remember("player-" + i, "10.7." + i + ".5");
                }
                long hashes = k.Policy.Gate.Completed;
                k.Restart(); // a new service, empty throttles, the tokens only in the database
                k.Db.Reset();
                k.Clock.Advance(60_000);
                for (int i = 0; i < 60; i++)
                {
                    AccountResult r = k.Resume(tokens["player-" + i], "10.7." + i + ".5");
                    Assert.IsTrue(r.Ok, "player " + i + ": " + r.Message);
                    Assert.AreEqual("player-" + i, r.Account.Name);
                }
                Assert.AreEqual(hashes, k.Policy.Gate.Completed, "no hashing at all");
                Assert.AreEqual(0, k.Db.Count(n => n == "FindAccountByName"));
                Assert.AreEqual(60 * 3, k.Db.Total, "three cheap calls each");
            }
        }

        [Test]
        public void FailedResumesCountAgainstTheAddress_NeverAgainstAnAccount()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                byte[] token = k.Remember("alice", "10.0.0.5");
                var rng = new DeterministicRandom("spray-tokens");
                for (int i = 0; i < 100; i++)
                {
                    var random = new byte[16];
                    rng.GetBytes(random);
                    k.Resume(random, "66.6.6.6");
                }
                Assert.Greater(k.Svc.Throttle.ResumeJunkRetryAfterMs(ResumeKit.Key("66.6.6.6")), 0, "the spraying address's RESUMES wait");
                Assert.AreEqual(0, k.Svc.Throttle.RetryAfterMs(null, ResumeKit.Key("66.6.6.6")), "its password path is not closed by junk tokens");
                Assert.AreEqual(0, k.Svc.Throttle.RetryAfterMs("alice", ResumeKit.Key("77.7.7.7")), "no account was touched");
                AccountResult fromElsewhere = k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("77.7.7.7"));
                Assert.IsTrue(fromElsewhere.Ok, "alice is not locked out by a stranger spraying random tokens: " + fromElsewhere.Message);
                Assert.IsTrue(k.Resume(token, "10.0.0.5").Ok, "nor is her token");
            }
        }

        [Test]
        public void ReplaysCountAgainstTheAddressToo_ThirtyFiveReplaysNeverLockTheAccountForAnyoneElse()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                // an attacker with a pile of old tokens of alice's, on the owner's network but at a different address each time: each presentation beyond the grace is a replay
                for (int i = 0; i < 35; i++)
                {
                    byte[] t0 = k.Remember("alice", "10.0.0.5");
                    k.Clock.Advance(1_000);
                    Assert.IsTrue(k.Resume(t0, "10.0.0.5").Ok);
                    k.Clock.Advance(k.Policy.ResumeReplayGraceMs + 1_000);
                    AccountResult replay = k.Resume(t0, "10.0.0." + (100 + i));
                    Assert.IsTrue(replay.Replayed, "round " + i);
                    Assert.AreEqual(0, k.Svc.Throttle.RetryAfterMs(null, ResumeKit.Key("10.0.0." + (100 + i))) == 0 ? 0 : 1, "one failure does not lock an address");
                }
                // the account level was never counted: two consecutive attempts from strangers are BOTH let through (a counted account would allow one per five seconds)
                Assert.AreEqual(0, k.Svc.Throttle.RetryAfterMs("alice", ResumeKit.Key("55.5.5.5")), "the account level was never counted");
                Assert.AreEqual(0, k.Svc.Throttle.RetryAfterMs("alice", ResumeKit.Key("55.5.5.6")), "not even a rate against the account");
                Assert.IsTrue(k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("55.5.5.5")).Ok);
            }
        }

        [Test]
        public void AResumeBypassesTheAccountLevelLockButNotTheAddressesResumeLock_AndThePasswordAddressLockDoesNotCloseIt()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                byte[] token = k.Remember("alice", "10.0.0.5");
                // the account is under a distributed guess (30 failures from 30 addresses): a password login from a stranger is rate limited, the owner's token is not
                for (int i = 0; i < 40; i++)
                    k.Svc.Login("alice", "wrong-guess-" + i, ResumeKit.Key("50.0." + i + ".1"));
                k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("99.9.9.9")); // takes the stranger's one slot
                Assert.Greater(k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("98.9.9.9")).RetryAfterMs, 0, "the account-level rate is on");
                AccountResult resumed = k.Resume(token, "10.0.0.5");
                Assert.IsTrue(resumed.Ok, "a token bypasses the account-level limit: " + resumed.Message);
                // the PASSWORD path's address lock (20 wrong passwords from the owner's own address) does not close the resume: one is about guesses, the other holds a token
                for (int i = 0; i < 25; i++)
                    k.Svc.Login("someone-" + i, "wrong-guess-" + i, ResumeKit.Key("10.0.0.5"));
                Assert.Greater(k.Svc.Throttle.RetryAfterMs(null, ResumeKit.Key("10.0.0.5")), 0);
                AccountResult again = k.Resume(resumed.ResumeToken, "10.0.0.5");
                Assert.IsTrue(again.Ok, "wrong passwords from the address do not lock its resumes: " + again.Message);
                // ...but the RESUME lock is its own: 25 junk tokens from the address lock ITS RESUMES (and nothing else) for a while
                for (int i = 0; i < 25; i++)
                    k.Resume(Enumerable.Repeat((byte)(i + 1), 16).ToArray(), "10.0.0.5");
                long wait = k.Svc.Throttle.ResumeJunkRetryAfterMs(ResumeKit.Key("10.0.0.5"));
                Assert.Greater(wait, 0);
                AccountResult locked = k.Resume(again.ResumeToken, "10.0.0.5");
                Assert.IsFalse(locked.Ok, "the address's resume lock is not bypassed");
                Assert.AreEqual(LoginOutcome.Wait, locked.Outcome);
                Assert.Greater(locked.RetryAfterMs, 0);
                k.Clock.Advance(Math.Max(wait, k.Svc.Throttle.RetryAfterMs(null, ResumeKit.Key("10.0.0.5"))) + 1_000);
                Assert.IsTrue(k.Resume(again.ResumeToken, "10.0.0.5").Ok, "the token was not consumed by the refused attempt");
            }
        }

        [Test]
        public void ARefusedResumeNeverTouchesTheToken_TheAddressBudgetAndTheAddressLockComeFirst()
        {
            using (ResumeKit k = Kit(p => { p.ResumeAttemptsBurst = 3; p.ResumeAttemptsPerSecond = 0.5; }))
            {
                k.Register("alice");
                byte[] token = k.Remember("alice", "10.0.0.5");
                k.Db.Reset();
                int waited = 0;
                for (int i = 0; i < 8; i++)
                {
                    AccountResult r = k.Resume(new byte[16], "10.0.0.5");
                    if (r.Outcome == LoginOutcome.Wait)
                        waited++;
                }
                Assert.GreaterOrEqual(waited, 4, "the per-address budget (3 in a burst) refuses the rest without any lookup");
                Assert.LessOrEqual(k.Db.Count(n => n == "UseDeviceToken"), 4);
                Assert.AreEqual(0, k.Resume(token, "10.9.9.9").Outcome == LoginOutcome.Wait ? 1 : 0, "another address has its own budget");
                k.Clock.Advance(10_000);
                Assert.IsTrue(k.Resume(token, "10.0.0.5").Ok, "the budget refills and the token is intact");
            }
        }

        [Test]
        public void EveryRefusalLooksTheSame_UnknownExpiredRevokedReplayedWrongNetworkWrongSizeAndBanned()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                AccountRecord b = k.Register("bob");
                var refusals = new Dictionary<string, AccountResult>();
                refusals["unknown"] = k.Resume(new byte[16].Select((_, i) => (byte)(i + 1)).ToArray());
                byte[] expired = k.Remember("alice");
                k.Clock.Advance(k.Policy.ResumeTokenTtlMs + 10);
                refusals["expired"] = k.Resume(expired);
                byte[] revoked = k.Remember("alice");
                k.Db.RevokeAllDeviceTokens(a.Id);
                refusals["revoked"] = k.Resume(revoked);
                byte[] old = k.Remember("alice");
                k.Clock.Advance(1_000);
                k.Resume(old);
                k.Clock.Advance(k.Policy.ResumeReplayGraceMs + 5_000);
                refusals["replayed"] = k.Resume(old);
                byte[] mine = k.Remember("alice", "10.0.0.5");
                refusals["wrong network"] = k.Resume(mine, "172.16.9.9");
                refusals["too short"] = k.Resume(new byte[3]);
                refusals["too long"] = k.Resume(new byte[17]);
                refusals["null"] = k.Resume(null);
                byte[] ofBan = k.Remember("bob");
                k.Db.BanAccount(b.Id, 0, "x", k.Clock.NowMs, "op");
                refusals["banned"] = k.Resume(ofBan);
                AccountResult first = refusals["unknown"];
                foreach (KeyValuePair<string, AccountResult> kv in refusals)
                {
                    Assert.IsFalse(kv.Value.Ok, kv.Key);
                    Assert.AreEqual(first.Outcome, kv.Value.Outcome, kv.Key);
                    Assert.AreEqual(first.Message, kv.Value.Message, kv.Key);
                    Assert.AreEqual(first.RetryAfterMs, kv.Value.RetryAfterMs, kv.Key);
                    Assert.AreEqual(first.Reason, kv.Value.Reason, kv.Key);
                    Assert.IsNull(kv.Value.ResumeToken, kv.Key);
                    Assert.AreEqual(LoginOutcome.NeedPassword, kv.Value.Outcome, kv.Key);
                }
                Assert.IsTrue(refusals["replayed"].Replayed, "only the server-side flag differs");
            }
        }

        [Test]
        public void ATokenOfOneAccountNeverOpensAnother()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                AccountRecord b = k.Register("bob");
                byte[] ta = k.Remember("alice", "10.0.0.5");
                byte[] tb = k.Remember("bob", "10.0.0.5");
                AccountResult ra = k.Resume(ta);
                AccountResult rb = k.Resume(tb);
                Assert.AreEqual(a.Id, ra.Account.Id);
                Assert.AreEqual(b.Id, rb.Account.Id);
                Assert.AreNotEqual(ra.Account.Id, rb.Account.Id);
                // swapping bits of the tokens opens nothing
                for (int i = 0; i < 16; i++)
                {
                    byte[] mixed = (byte[])ra.ResumeToken.Clone();
                    mixed[i] ^= rb.ResumeToken[i];
                    Assert.IsFalse(k.Resume(mixed).Ok);
                }
            }
        }

        [Test]
        public void ADatabaseOutageIsAWaitNotANeedPassword_AndTheTokenSurvivesIt()
        {
            using (ResumeKit k = Kit())
            {
                k.Register("alice");
                byte[] token = k.Remember("alice");
                k.Db.OutageOnUse = true;
                AccountResult down = k.Resume(token);
                Assert.IsFalse(down.Ok);
                Assert.AreEqual(LoginOutcome.Wait, down.Outcome, "says nothing about the token");
                StringAssert.DoesNotContain("simulated", down.Message, "the client is told a fixed sentence");
                k.Db.OutageOnUse = false;
                Assert.IsTrue(k.Resume(token).Ok);
                // the rotation happened but the answer could not be built (the account read failed): the old token still works inside the grace
                byte[] t1 = k.Resume(token, "10.0.0.5").ResumeToken;
                k.Db.OutageOnGetAccount = true;
                AccountResult half = k.Resume(t1);
                Assert.AreEqual(LoginOutcome.Wait, half.Outcome);
                k.Db.OutageOnGetAccount = false;
                k.Clock.Advance(5_000);
                Assert.IsTrue(k.Resume(t1).Ok, "the client simply tries again with the token it holds");
            }
        }

        [Test]
        public void APasswordChangeKillsTheTokensBeforeItWritesThePassword_SoAFailedWriteIsSafe()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] token = k.Remember("alice");
                k.Db.UpdateAccountResult = DbStatus.Conflict; // the password write fails
                AccountResult r = k.Svc.ChangePassword(a.Id, ResumeKit.Password, "a-new-long-password-9", ResumeKit.Key("10.0.0.5"));
                Assert.IsFalse(r.Ok);
                k.Db.UpdateAccountResult = null;
                Assert.IsFalse(k.Resume(token).Ok, "the tokens are dead though the password is unchanged (the safe direction)");
                Assert.IsTrue(k.Svc.Login("alice", ResumeKit.Password, ResumeKit.Key("10.0.0.5")).Ok, "and the old password still works");
            }
        }

        [Test]
        public void LogOutEverywhereNeedsTheCurrentPassword_AndCountsWrongOnesLikeALogin()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] token = k.Remember("alice");
                AccountResult wrong = k.Svc.LogOutEverywhere(a.Id, "not the password", ResumeKit.Key("10.0.0.5"));
                Assert.IsFalse(wrong.Ok);
                StringAssert.Contains("wrong", wrong.Message);
                Assert.IsTrue(k.Resume(token).Ok, "a wrong password ends nothing");
                for (int i = 0; i < 6; i++)
                    k.Svc.LogOutEverywhere(a.Id, "still not " + i, ResumeKit.Key("10.0.0.5"));
                AccountResult limited = k.Svc.LogOutEverywhere(a.Id, "yet another", ResumeKit.Key("10.0.0.5"));
                Assert.Greater(limited.RetryAfterMs, 0, "throttled per account and address like a login");
                Assert.IsFalse(k.Svc.LogOutEverywhere("no-such-account", ResumeKit.Password, ResumeKit.Key("10.0.0.5")).Ok);
            }
        }

        [Test]
        public void TheServiceRefusesAnInvalidResumePolicyAtStart()
        {
            using (ICharacterDatabase db = CreateDb())
            {
                Assert.Throws<InvalidOperationException>(() => new AccountService(db, new ManualClock(), new AccountPolicy { ResumeTokenTtlMs = 5 }));
                Assert.Throws<InvalidOperationException>(() => new AccountService(db, new ManualClock(), new AccountPolicy { ResumeReplayGraceMs = 99L * 24 * 3_600_000 }));
                Assert.Throws<InvalidOperationException>(() => new AccountService(db, new ManualClock(), new AccountPolicy { SprayDistinctAccounts = 0 }));
                var p = new AccountPolicy { TokenBinding = TokenBinding.None, ResumeReplayGraceMs = 15 * 60_000 };
                List<CheckResult> checks = p.Validate(false);
                Assert.IsTrue(checks.Any(c => c.Level == CheckLevel.Warn), SelfCheckRegistry.Format(checks));
                string text = new AccountPolicy().Describe();
                foreach (string knob in new[] { "ResumeTokens", "ResumeTokenTtlMs", "ResumeReplayGraceMs", "TokenBinding", "SprayDistinctAccounts", "SprayWindowMs", "LockedAccountAttemptIntervalMs", "PasswordListFile" })
                    StringAssert.Contains(knob, text);
                Assert.IsTrue(new AccountPolicy().Validate().All(c => c.Level == CheckLevel.Ok), "the defaults are valid");
            }
        }

        [Test]
        public void ATokenMadeUnderAnOlderSessionGenerationNeverWorks_EvenIfAProviderForgetsToCheckIt()
        {
            using (ResumeKit k = Kit())
            {
                AccountRecord a = k.Register("alice");
                byte[] token = k.Remember("alice");
                k.Db.StaleGenOnUse = true; // the provider says the token is fine but reports the generation it was made under: older than the account's
                AccountResult r = k.Resume(token);
                Assert.IsFalse(r.Ok, "the service checks the generation itself as well");
                Assert.AreEqual(LoginOutcome.NeedPassword, r.Outcome);
                Assert.AreEqual(0, k.Db.ListDeviceTokens(a.Id, k.Clock.NowMs).Count, "and the token it rotated is revoked, not left behind");
            }
        }

        [Test]
        public void TheProvidersOwnRuleRefusesATokenOfAnOlderSessionGeneration_AndRevokesIt()
        {
            string hash = new string('a', 64);
            var row = new DeviceRow { TokenHash = hash, AccountId = "acct", SessionGen = 1, CreatedMs = 1000, ExpiresMs = 1_000_000, LastUsedMs = 1000 };
            var older = new AccountRecord { Id = "acct", SessionGen = 2 };
            DeviceTokenUse use = DeviceRules.Use(row, false, older, 5000, 60_000, new string('b', 64), 1000, out DeviceRow updated, out bool revoke);
            Assert.AreEqual(DbStatus.NotFound, use.Status);
            Assert.IsTrue(revoke, "a token of an older generation is revoked when it is presented");
            Assert.IsNull(updated);
            var current = new AccountRecord { Id = "acct", SessionGen = 1 };
            DeviceTokenUse ok = DeviceRules.Use(row, false, current, 5000, 60_000, new string('b', 64), 1000, out updated, out revoke);
            Assert.AreEqual(DbStatus.Ok, ok.Status);
            Assert.IsFalse(revoke);
            Assert.AreEqual(1, ok.Token.SessionGen);
        }

        [Test]
        public void ASharedAddressesResumeBudgetGoesFourTimesAsFar()
        {
            using (ResumeKit k = Kit(p => { p.ResumeAttemptsBurst = 4; p.ResumeAttemptsPerSecond = 0.001; }))
            {
                int plain = 0, shared = 0;
                for (int i = 0; i < 40; i++)
                    if (k.Svc.Resume(new byte[16], ResumeKit.Key("10.0.0.5"), false).Outcome != LoginOutcome.Wait)
                        plain++;
                for (int i = 0; i < 40; i++)
                    if (k.Svc.Resume(new byte[16], ResumeKit.Key("10.0.1.5"), true).Outcome != LoginOutcome.Wait)
                        shared++;
                Assert.AreEqual(4, plain, "a burst of four");
                Assert.AreEqual(16, shared, "four times as many for an address the guard knows to be shared");
            }
        }

        // ================================================================== a seeded model-based explorer
        private sealed class MDevice
        {
            public string Current, Previous = "", Retired = "";
            public long RotatedAt, LastUsed, Expires;
            public byte[] ClientToken; // what the owner's device holds
        }

        private sealed class MAccount
        {
            public string Name, Id, Password;
            public string Ip;
            public bool Banned;
            public readonly List<MDevice> Devices = new List<MDevice>();
            public readonly List<byte[]> Graveyard = new List<byte[]>(); // tokens that were once valid
        }

        private void Explore(int seeds, int steps)
        {
            for (int seed = 1; seed <= seeds; seed++)
            {
                var rng = new Random(seed * 7919);
                using (ResumeKit k = Kit(null, true))
                {
                    var accounts = new List<MAccount>();
                    foreach (string n in new[] { "alice", "bob" })
                    {
                        AccountRecord rec = k.Register(n);
                        accounts.Add(new MAccount { Name = n, Id = rec.Id, Password = ResumeKit.Password, Ip = n == "alice" ? "10.0.0.5" : "10.0.1.5" });
                    }
                    long ttl = k.Policy.ResumeTokenTtlMs, grace = k.Policy.ResumeReplayGraceMs;
                    var log = new List<string>();
                    string Trace() => "seed " + seed + ": " + string.Join(" > ", log.Skip(Math.Max(0, log.Count - 12)));

                    for (int step = 0; step < steps; step++)
                    {
                        k.Clock.Advance(1 + rng.Next(3)); // every operation moves the clock (distinct last-use times: the least recently used is well defined)
                        long now = k.Clock.NowMs;
                        MAccount acct = accounts[rng.Next(accounts.Count)];
                        int op = rng.Next(100);
                        if (op < 14) // Login(remember)
                        {
                            log.Add("login-" + acct.Name);
                            AccountResult r = k.Svc.Login(acct.Name, acct.Password, ResumeKit.Key(acct.Ip), false, true);
                            if (acct.Banned)
                            {
                                Assert.IsFalse(r.Ok, "a banned account never gets a session. " + Trace());
                                Assert.IsNull(r.ResumeToken, Trace());
                            }
                            else
                            {
                                Assert.IsTrue(r.Ok, Trace() + " " + r.Message);
                                Assert.IsNotNull(r.ResumeToken, Trace());
                                Evict(acct, now);
                                acct.Devices.Add(new MDevice { Current = ResumeKit.Hx(r.ResumeToken), LastUsed = now, Expires = now + ttl, ClientToken = r.ResumeToken });
                                acct.Graveyard.Add(r.ResumeToken);
                            }
                        }
                        else if (op < 42) // Resume with the current token (or lose the answer)
                        {
                            if (acct.Devices.Count == 0) continue;
                            MDevice d = acct.Devices[rng.Next(acct.Devices.Count)];
                            bool lostAnswer = rng.Next(4) == 0;
                            log.Add((lostAnswer ? "resume-lost-" : "resume-") + acct.Name);
                            Present(k, accounts, acct, d.Current, ResumeKit.Hx(d.ClientToken) == d.Current ? d.ClientToken : TokenOf(acct, d.Current), acct.Ip, now, grace, ttl, true, lostAnswer, Trace);
                        }
                        else if (op < 55) // Resume with the previous token (inside or beyond the grace, whichever the clock says)
                        {
                            var withPrev = acct.Devices.Where(x => x.Previous.Length > 0).ToList();
                            if (withPrev.Count == 0) continue;
                            MDevice d = withPrev[rng.Next(withPrev.Count)];
                            log.Add("resume-previous-" + acct.Name + (now - d.RotatedAt <= grace ? "(in grace)" : "(late)"));
                            Present(k, accounts, acct, d.Previous, TokenOf(acct, d.Previous), acct.Ip, now, grace, ttl, true, false, Trace);
                        }
                        else if (op < 61) // Resume with a random token
                        {
                            log.Add("resume-random");
                            var random = new byte[16];
                            rng.NextBytes(random);
                            AccountResult r = k.Resume(random, acct.Ip);
                            Assert.IsFalse(r.Ok, Trace());
                        }
                        else if (op < 67) // Resume from another prefix: refused, and the model does not move at all
                        {
                            if (acct.Devices.Count == 0) continue;
                            MDevice d = acct.Devices[rng.Next(acct.Devices.Count)];
                            log.Add("resume-other-prefix-" + acct.Name);
                            AccountResult r = k.Resume(TokenOf(acct, d.Current), "192.0.2.77");
                            Assert.IsFalse(r.Ok, "a token from another network: " + Trace());
                        }
                        else if (op < 72) // ChangePassword
                        {
                            if (acct.Banned) continue;
                            log.Add("change-password-" + acct.Name);
                            string next = "pw-" + seed + "-" + step + "-long-enough-x";
                            AccountResult r = k.Svc.ChangePassword(acct.Id, acct.Password, next, ResumeKit.Key(acct.Ip));
                            Assert.IsTrue(r.Ok, Trace() + " " + r.Message);
                            acct.Password = next;
                            acct.Devices.Clear();
                        }
                        else if (op < 77) // Ban
                        {
                            log.Add("ban-" + acct.Name);
                            Assert.IsTrue(k.Db.BanAccount(acct.Id, 0, "explorer", now, "explorer").IsOk, Trace());
                            acct.Banned = true;
                            acct.Devices.Clear();
                        }
                        else if (op < 82) // Unban
                        {
                            log.Add("unban-" + acct.Name);
                            Assert.AreEqual(DbStatus.Ok, k.Db.UnbanAccount(acct.Id, now, "explorer"), Trace());
                            acct.Banned = false;
                        }
                        else if (op < 86) // LogOutEverywhere
                        {
                            if (acct.Banned) continue;
                            log.Add("logout-everywhere-" + acct.Name);
                            Assert.IsTrue(k.Svc.LogOutEverywhere(acct.Id, acct.Password, ResumeKit.Key(acct.Ip)).Ok, Trace());
                            acct.Devices.Clear();
                        }
                        else if (op < 95) // time passes
                        {
                            long[] jumps = { 1_000, 60_000, grace - 1_000, grace + 1_000, 5L * 86_400_000, 29L * 86_400_000, 31L * 86_400_000 };
                            long jump = jumps[rng.Next(jumps.Length)];
                            log.Add("advance-" + jump);
                            k.Clock.Advance(jump);
                        }
                        else // a hub restart: a new service instance over the same database
                        {
                            log.Add("restart");
                            k.Restart();
                        }
                        // the invariants after EVERY step
                        foreach (MAccount m in accounts)
                        {
                            List<DeviceTokenInfo> rows = k.Db.ListDeviceTokens(m.Id, k.Clock.NowMs);
                            Assert.LessOrEqual(rows.Count, 5, "at most five live tokens per account. " + Trace());
                            int expected = m.Devices.Count(x => x.Expires > k.Clock.NowMs);
                            Assert.AreEqual(expected, rows.Count, "the database and the model agree on the live tokens of " + m.Name + ". " + Trace());
                        }
                    }
                }
            }
        }

        private static byte[] TokenOf(MAccount acct, string hex)
        {
            foreach (byte[] t in acct.Graveyard)
                if (ResumeKit.Hx(t) == hex)
                    return t;
            Assert.Fail("the model lost a token");
            return null;
        }

        private static void Evict(MAccount acct, long now)
        {
            if (acct.Devices.Count < 5)
                return;
            // the database evicts expired ones first, then the least recently used, until there is room for one more (it keeps at most 4 old ones)
            var order = acct.Devices.OrderBy(d => d.Expires <= now ? 0 : 1).ThenBy(d => d.LastUsed).ToList();
            int excess = acct.Devices.Count - 4;
            for (int i = 0; i < excess; i++)
                acct.Devices.Remove(order[i]);
        }

        /// <summary>Presents <paramref name="hex"/> (a token the model knows) and checks the outcome against the reference model of the database's rules.</summary>
        private static void Present(ResumeKit k, List<MAccount> accounts, MAccount acct, string hex, byte[] token, string ip, long now, long grace, long ttl, bool fromRightNetwork, bool lostAnswer, Func<string> trace)
        {
            MDevice via = null;
            bool viaPrevious = false, viaRetired = false;
            foreach (MDevice d in acct.Devices)
            {
                if (d.Current == hex) { via = d; break; }
                if (d.Previous == hex) { via = d; viaPrevious = true; break; }
                if (d.Retired == hex) { via = d; viaRetired = true; break; }
            }
            AccountResult r = k.Resume(token, ip);
            if (via == null || acct.Banned)
            {
                Assert.IsFalse(r.Ok, "a token the model does not hold is refused. " + trace());
                return;
            }
            if (via.Expires <= now)
            {
                Assert.IsFalse(r.Ok, "an expired token is refused. " + trace());
                acct.Devices.Remove(via);
                return;
            }
            if (viaRetired || (viaPrevious && !(grace > 0 && now - via.RotatedAt <= grace)))
            {
                Assert.IsFalse(r.Ok, "a token replayed beyond the grace (or a tombstone) is refused. " + trace());
                Assert.IsTrue(r.Replayed, "and it is reported as a replay. " + trace());
                acct.Devices.Remove(via); // the DEVICE's chain is revoked (the account's other devices are not)
                return;
            }
            Assert.IsTrue(r.Ok, "a token the model accepts: " + r.Message + " " + trace());
            Assert.AreEqual(acct.Id, r.Account.Id, "a token of one account opens that account and no other. " + trace());
            Assert.IsNotNull(r.ResumeToken);
            Assert.AreNotEqual(hex, ResumeKit.Hx(r.ResumeToken));
            string fresh = ResumeKit.Hx(r.ResumeToken);
            acct.Graveyard.Add((byte[])r.ResumeToken.Clone());
            if (viaPrevious)
            {
                via.Retired = via.Current; // the grace use replaces the current token (a tombstone from now on) and keeps the previous one and its clock
                via.Current = fresh;
            }
            else
            {
                via.Retired = via.Previous.Length > 0 ? via.Previous : via.Retired;
                via.Previous = hex;
                via.Current = fresh;
                via.RotatedAt = now;
            }
            via.LastUsed = now;
            via.Expires = now + ttl;
            via.ClientToken = lostAnswer ? token : r.ResumeToken;
        }

        [Test]
        public void ExplorerSeededRandomSequencesOfEveryOperationKeepEveryInvariant()
        {
            Explore(ExplorerSeeds, ExplorerSteps);
        }

        protected virtual int ExplorerSeeds => 30;
        protected virtual int ExplorerSteps => 140;
    }

    public class AccountsP3ResumeLocalFileTests : AccountsP3ResumeTestsBase
    {
        protected override ICharacterDatabase CreateDb() => LocalFileDatabase.OpenInMemory();
    }

    /// <summary>The same tests on PostgreSQL (when <c>SM_TEST_POSTGRES</c> holds the connection string of an empty test database).</summary>
    public class AccountsP3ResumePostgresTests : AccountsP3ResumeTestsBase
    {
        protected override ICharacterDatabase CreateDb()
        {
            string connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to a test database's connection string (and install Npgsql) to run the PostgreSQL tests.");
            var options = new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection };
            SqlCharacterDatabase.DropAll(options);
            return new SqlCharacterDatabase(options);
        }

        protected override int ExplorerSeeds => 6;
        protected override int ExplorerSteps => 90;
    }
}
#endif
