using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GameNet.Security;

namespace GameNet.Persistence
{
    // The pepper side of the account service: the check the database keeps of WHICH pepper protects its hashes, the minimum scheme, the wrapping of every v1 hash, and the one password check that costs the same for every account.
    public sealed partial class AccountService
    {
        // ------------------------------------------------------------------ the pepper check, the minimum scheme and the wrapping of v1 hashes (L1-F1, L1-F2)
        private const string PepperCheckLabel = "SMPEPPER-CHECK";
        private const int ScanPages = 5;
        private const int ScanPageSize = 200;

        /// <summary>The value the database keeps to notice a lost or wrong pepper: <c>pepperId:HMAC-SHA256(pepper, "SMPEPPER-CHECK")</c>. It reveals nothing a stolen hash does not already hold.</summary>
        internal static PepperCheck PepperCheckFor(IPepperProvider pepper, string id)
        {
            byte[] key = pepper.Get(id);
            if (key == null)
                return null;
            using (var h = new HMACSHA256(key))
                return new PepperCheck(id, Hex.Encode(h.ComputeHash(Encoding.ASCII.GetBytes(PepperCheckLabel))));
        }

        /// <summary>
        /// Runs once when the service is made. The database remembers THAT a pepper protects its hashes (the pepper check, and a minimum scheme that only ever goes up), so: a process that holds no pepper, or another one, for a database
        /// that has one is REFUSED (otherwise it would register new accounts with the weaker hash, or answer every login as a wrong password); the first start with a pepper records the check, wraps every v1 hash with the pepper
        /// without anybody's password (<see cref="WrapLegacyHashes"/>: dormant accounts are protected too) and raises the minimum scheme, after which a hash without a pepper is no longer accepted.
        /// </summary>
        /// <summary>
        /// Null once the pepper state is settled. A service made while its database was down settles it here, at the first operation that hashes or checks a password (a database that is still down answers "unavailable"; a pepper that
        /// does not match the database's answers "unavailable" for good, with the reason in the evidence: it never falls back to a weaker scheme).
        /// </summary>
        private AccountResult PepperGate()
        {
            if (Volatile.Read(ref pepperStateReady) != 0)
                return null;
            lock (pepperGate)
            {
                if (pepperStateReady != 0)
                    return null;
                if (pepperFault != null)
                    return Unavailable(new InvalidOperationException(pepperFault));
                try
                {
                    EnforcePepperState();
                    Volatile.Write(ref pepperStateReady, 1);
                    return null;
                }
                catch (DbUnavailableException e)
                {
                    return Unavailable(e);
                }
                catch (InvalidOperationException e)
                {
                    pepperFault = e.Message;
                    return Unavailable(e);
                }
            }
        }

        private void EnforcePepperState()
        {
            IPepperProvider pepper = policy.Pepper ?? NoPepper.Instance;
            long now = clock.NowMs;
            PepperCheck stored = db.GetPepperCheck();
            int min = db.GetMinScheme();
            if (!pepper.HasPepper)
            {
                if (stored != null || min >= PasswordHasher.RankPepper)
                    throw new InvalidOperationException("This database's password hashes are protected by a pepper (it was set up with pepper id '" + (stored != null ? stored.PepperId : "?") + "') and this process holds none: set SM_PASSWORD_PEPPER (and SM_PASSWORD_PEPPER_OLD for retired ones) to the values the database was made with. " +
                                                        "The server refuses to run with a weaker scheme: it would register new accounts without the pepper, or answer every login as a wrong password.");
                if (HoldsPepperedHashes(null))
                    throw new InvalidOperationException("This database holds password hashes made with a pepper, but this process has none (and the database never recorded the check): set SM_PASSWORD_PEPPER to the pepper it was made with.");
                minScheme = min;
                return;
            }
            string id = pepper.CurrentId;
            PepperCheck want = PepperCheckFor(pepper, id);
            if (stored == null)
            {
                if (HoldsPepperedHashes(pepper))
                    throw new InvalidOperationException("This database holds password hashes made with a pepper this process does not hold: set SM_PASSWORD_PEPPER (and SM_PASSWORD_PEPPER_OLD for retired ones) to the values it was made with.");
                DbResult<PepperCheck> set = db.SetPepperCheck(want, false, now);
                if (!set.IsOk)
                    throw new InvalidOperationException("The pepper in use does not match the one this database was set up with (another process recorded a different pepper first): " + set.Message);
            }
            else
            {
                PepperCheck expected = PepperCheckFor(pepper, stored.PepperId);
                if (expected == null)
                    throw new InvalidOperationException("The pepper this process holds is not the one the database was set up with (pepper id '" + stored.PepperId + "' is not among SM_PASSWORD_PEPPER / SM_PASSWORD_PEPPER_OLD): " +
                                                        "refusing to start rather than treating every login as a wrong password. A rotation keeps the old pepper in SM_PASSWORD_PEPPER_OLD.");
                if (!stored.Matches(expected))
                    throw new InvalidOperationException("The pepper check of the database does not match the pepper with id '" + stored.PepperId + "' that this process holds: the pepper or the database is wrong.");
                if (stored.PepperId != id)
                {
                    DbResult<PepperCheck> rotated = db.SetPepperCheck(want, true, now); // a rotation: the old pepper is still held (checked above), the new one is recorded
                    if (!rotated.IsOk)
                        throw new InvalidOperationException("The pepper check could not be updated after a rotation: " + rotated.Message);
                }
            }
            if (min < PasswordHasher.RankPepper)
            {
                WrapLegacyHashes(); // resumable: until the minimum is raised the next start does it again
                min = db.RaiseMinScheme(PasswordHasher.RankPepper, now);
            }
            minScheme = min;
        }

        /// <summary>A bounded look (the first accounts) for a hash that needs a pepper the process cannot supply: any v2 hash when <paramref name="pepper"/> is null, a v2 hash whose pepper id is not held otherwise.</summary>
        private bool HoldsPepperedHashes(IPepperProvider pepper)
        {
            string after = "";
            for (int page = 0; page < ScanPages; page++)
            {
                List<AccountRecord> list = db.ListAccounts(after, ScanPageSize);
                if (list == null || list.Count == 0)
                    return false;
                foreach (AccountRecord a in list)
                {
                    string pid = PasswordHasher.PepperIdOf(a.PasswordHash);
                    if (pid != null && (pepper == null || pepper.Get(pid) == null))
                        return true;
                }
                after = list[list.Count - 1].Id;
            }
            return false;
        }

        /// <summary>
        /// Wraps every account's v1 hash (PBKDF2 only) with the current pepper WITHOUT the password (<see cref="PasswordHasher.WrapV1"/>), so a stolen database cannot be attacked offline without the pepper even for accounts that never log in again.
        /// Idempotent and resumable (an account is changed only while its hash is still the v1 one this saw: a password changed meanwhile is never overwritten); runs on its own at the first start with a pepper, and an operator may call it
        /// again (a restored backup). Returns how many hashes were wrapped. Needs a pepper (0 without).
        /// </summary>
        public int WrapLegacyHashes()
        {
            IPepperProvider pepper = policy.Pepper;
            if (pepper == null || !pepper.HasPepper)
                return 0;
            int wrapped = 0;
            string after = "";
            while (true)
            {
                List<AccountRecord> page = db.ListAccounts(after, 500);
                if (page == null || page.Count == 0)
                    break;
                foreach (AccountRecord a in page)
                {
                    if (PasswordHasher.SchemeRank(a.PasswordHash) != PasswordHasher.RankPlain)
                        continue;
                    string w = PasswordHasher.WrapV1(a.PasswordHash, pepper);
                    if (w != null && db.ReplacePasswordHash(a.Id, a.PasswordHash, w) == DbStatus.Ok)
                        wrapped++;
                }
                after = page[page.Count - 1].Id;
                if (page.Count < 500)
                    break;
            }
            if (wrapped > 0)
                db.Audit("passwords.wrapped", null, null, "accounts", wrapped + " password hashes wrapped with pepper id " + pepper.CurrentId, clock.NowMs);
            return wrapped;
        }

        /// <summary>
        /// One password check that costs the same for every account: the stored hash is checked as it is (a hash under the database's minimum scheme counts as no match, but is still paid for), and a check that was cheaper than the
        /// server's own iteration count (an account made by an older build, which keeps its count until its owner logs in) burns the difference, so neither a real name nor an invented one answers faster. 0 = no, 1 = yes, 2 = yes but only
        /// as it was typed (the hash is older than the canonical form of passwords).
        /// </summary>
        private int CheckPassword(string password, string stored)
        {
            int seen = Volatile.Read(ref iterationsSeen);
            int target = Math.Max(policy.EffectiveIterations, seen);
            int have;
            bool ok = false;
            bool legacy = false;
            if (stored == null || PasswordHasher.SchemeRank(stored) < minScheme)
            {
                PasswordHasher.Verify(password ?? "", DecoyHash(), policy.Pepper, out _);
                have = policy.EffectiveIterations;
            }
            else
            {
                ok = PasswordHasher.Verify(password ?? "", stored, policy.Pepper, out legacy);
                have = PasswordHasher.IterationsOf(stored);
                while (have > seen)
                {
                    int was = Interlocked.CompareExchange(ref iterationsSeen, have, seen);
                    if (was == seen)
                        break;
                    seen = was;
                }
            }
            if (have < target)
                PasswordHasher.Burn(target - have);
            return ok ? (legacy ? 2 : 1) : 0;
        }

    }
}
