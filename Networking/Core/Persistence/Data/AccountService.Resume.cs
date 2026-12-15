using System;
using System.Security.Cryptography;
using System.Text;
using GameNet.Security;

namespace GameNet.Persistence
{
    // The resume (device) token flow of the account service (CH24), on top of IAccountDatabase's device-token calls.
    //
    // A token is 16 random bytes from the CSPRNG that the CLIENT keeps; the database holds only a SHA-256 LOOKUP KEY derived from it:
    //     key = SHA-256( "SMDEV1|" || binding || "|" || token )        binding = the source prefix (IPv4 /24, IPv6 /48) text under TokenBinding.Prefix, "" under None
    // Because the binding is part of the key, a token presented from ANOTHER prefix is, by construction, an unknown token: the lookup finds nothing, nothing is consumed, rotated or revoked, the answer is the one
    // every refusal gets, and the cost is one indexed read. (The prefix text itself is never stored: it only goes into the hash. The row's `source` column holds just the KIND of binding, "net4/24", "net6/48" or "any".)
    // The account and its session generation are bound by the database (a token made under an older generation is void and revoked when presented; a ban, a password change, "log out everywhere" and an
    // operator's reset all bump it).
    public sealed partial class AccountService
    {
        /// <summary>The size of a resume token in bytes (128 bits).</summary>
        public const int ResumeTokenBytes = 16;

        /// <summary>The fixed text a client is shown for every refused resume: it never says why.</summary>
        public const string NeedPasswordText = "Please log in with your password.";

        private string BindingOf(string remoteKey) => policy.TokenBinding == TokenBinding.None ? "" : AddressKey.CoarseOfKey(remoteKey);

        private string SourceKind(string remoteKey)
        {
            if (policy.TokenBinding == TokenBinding.None)
                return "any";
            string network = AddressKey.CoarseOfKey(remoteKey);
            return network.IndexOf(':') >= 0 ? "net6/48" : (network.EndsWith("/24", StringComparison.Ordinal) ? "net4/24" : "net");
        }

        /// <summary>The lookup key (64 lower-case hex digits) of a token as presented from <paramref name="remoteKey"/>. Internal so the tests can prove what is stored.</summary>
        internal string DeviceKeyOf(byte[] token, string remoteKey)
        {
            byte[] label = Encoding.ASCII.GetBytes("SMDEV1|" + BindingOf(remoteKey) + "|");
            var data = new byte[label.Length + token.Length];
            Buffer.BlockCopy(label, 0, data, 0, label.Length);
            Buffer.BlockCopy(token, 0, data, label.Length, token.Length);
            try
            {
                using (SHA256 sha = SHA256.Create())
                    return Hex.Encode(sha.ComputeHash(data));
            }
            finally
            {
                Array.Clear(data, 0, data.Length);
            }
        }

        private byte[] NewToken()
        {
            var t = new byte[ResumeTokenBytes];
            tokenRandom.GetBytes(t);
            return t;
        }

        /// <summary>
        /// Can a token be bound to this address? Under <see cref="TokenBinding.Prefix"/> an address that could not be read, or that arrived through a local relay, is ONE bucket for every client behind it: a token
        /// issued there would silently work from everywhere in the bucket, so none is issued (the player types the password next time: the safe failure).
        /// </summary>
        private bool CanBind(string remoteKey)
        {
            if (policy.TokenBinding == TokenBinding.None)
                return true;
            return !string.IsNullOrEmpty(remoteKey) && remoteKey != AddressKey.UnknownKey && remoteKey != AddressKey.LoopbackKey && remoteKey != AddressKey.LocalKey;
        }

        /// <summary>Issues a token for a login that asked to be remembered and puts it in <paramref name="result"/>. Best effort: a login stands without it when the database cannot store it, or the address cannot be bound.</summary>
        private void IssueResumeToken(AccountRecord account, string remoteKey, AccountResult result)
        {
            if (!policy.ResumeTokens || !CanBind(remoteKey))
                return;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                byte[] token = NewToken();
                string key = DeviceKeyOf(token, remoteKey);
                try
                {
                    DbResult<DeviceTokenInfo> r = db.IssueDeviceToken(account.Id, key, clock.NowMs, policy.ResumeTokenTtlMs, SourceKind(remoteKey));
                    if (r.IsOk)
                    {
                        // The database stamps the token with the account's CURRENT session generation. A password change, "log out everywhere" or an operator's reset that ran after THIS login read the account (the
                        // password was checked against the account as it was then) has already raised the generation, so a token stamped now would look like one made after it: it would outlive the very event that
                        // was meant to void everything the old password could do. Compare after the issue (the generation only goes up, so a bump either happens before this read, and the token is revoked here,
                        // or after the issue, and the bump voids the token): no token leaves this method for a login whose basis is gone.
                        if (!GenerationStillCurrent(account))
                        {
                            RevokeIssued(key);
                            Array.Clear(token, 0, token.Length);
                            return;
                        }
                        result.ResumeToken = token;
                        result.DeviceKey = key;
                        tokensIssued.Inc();
                        return;
                    }
                    Array.Clear(token, 0, token.Length);
                    if (r.Status != DbStatus.Exists)
                        return; // banned in the meantime, no such account...: no token (the login itself stands)
                }
                catch (DbUnavailableException)
                {
                    Array.Clear(token, 0, token.Length);
                    return;
                }
            }
        }

        /// <summary>Is the account's session generation still the one the caller saw when it checked the password? False when it moved, the account is gone or the database cannot say (fail closed: no token).</summary>
        private bool GenerationStillCurrent(AccountRecord seen)
        {
            try
            {
                AccountRecord now = db.GetAccount(seen.Id);
                return now != null && now.SessionGen == seen.SessionGen;
            }
            catch (DbUnavailableException)
            {
                return false;
            }
        }

        private void RevokeIssued(string deviceKey)
        {
            try
            {
                db.RevokeDeviceToken(deviceKey);
            }
            catch (DbUnavailableException)
            {
                // the plaintext token is discarded and never leaves this process: the row can only expire unused
            }
        }

        /// <summary>Issues a resume token for an account that was just registered or logged in some other way and asked to be remembered (the result's <see cref="AccountResult.Account"/> is the account); puts it in the result. Best effort.</summary>
        public void RememberDevice(AccountResult result, string remoteKey)
        {
            if (result != null && result.Ok && result.Account != null && result.ResumeToken == null)
                IssueResumeToken(result.Account, remoteKey, result);
        }

        /// <summary>The address's resume budget: a SHARED address (the connection guard's signal: a household, a classroom, a carrier's NAT whose players all reconnect after a restart) pays a fraction, like a registration does.</summary>
        private bool AdmitResume(string remoteKey, bool sharedAddress) =>
            policy.ResumeAttemptsBurst <= 0 || remoteKey == null || resumeBudget.TryTake(remoteKey, sharedAddress ? 1.0 / Math.Max(1, policy.RegistrationSharedFactor) : 1.0);

        /// <summary>The server-wide resume budget: an address where somebody logged in recently may use the reserved share too, so a flood of strangers' junk does not shed the remembered players on a known network.</summary>
        private bool AdmitResumeGlobal(bool trustedAddress)
        {
            if (resumeGlobalOpen == null && resumeGlobalTrusted == null)
                return true;
            if (trustedAddress && resumeGlobalTrusted != null && resumeGlobalTrusted.TryTake())
                return true;
            return resumeGlobalOpen != null && resumeGlobalOpen.TryTake();
        }

        private static AccountResult NeedPassword() => new AccountResult { Ok = false, Message = NeedPasswordText, Reason = "need_password", Outcome = LoginOutcome.NeedPassword };

        private static AccountResult WaitResult(AccountResult r, string reason)
        {
            r.Outcome = LoginOutcome.Wait;
            if (string.IsNullOrEmpty(r.Reason))
                r.Reason = reason;
            return r;
        }

        /// <summary>
        /// Presents a resume token. NO password hashing happens here: a mass reconnect (a hub restart) costs one indexed lookup and one write per player, nothing more. In this order, cheapest first:
        /// (1) the address's RESUME lock (an address whose junk tokens ran its allowance out; it never applies to a shared address and it never touches the password login); (2) the address's resume budget and the server-wide one;
        /// (3) ONE database call, <see cref="IAccountDatabase.UseDeviceToken"/>, that finds the token by its lookup key and ROTATES it (a fresh token replaces it; the old one works for the replay grace only, and not at all once the
        /// client has CONFIRMED it received the new one, see <see cref="ConfirmResume"/>).
        /// Every REFUSAL (unknown, expired, revoked, bound to another network, made under an older session generation, another account's, the account banned, replayed) is the same <see cref="LoginOutcome.NeedPassword"/> with the
        /// same text. A database that is only BUSY (it shed the lookup with a status: throttled, unavailable, denied) is a <see cref="LoginOutcome.Wait"/>, never a refusal: the client keeps its token and nobody is counted.
        /// Only an UNKNOWN token counts, and only against the address's resume allowance (a stranger spraying random tokens locks no account and no password login). Only the account-level lock of the throttle is bypassed
        /// (this never touches it); the budgets and the ban check are not. A token that was REPLACED (rotated away beyond the grace, confirmed away, or replaced by a grace re-issue) and is presented again is a replay: a copy exists. The DEVICE's
        /// chain is revoked (not the account's other devices), an audit row is written, the account's live sessions end (<see cref="SessionsRevoked"/>) and <see cref="AccountResult.Replayed"/> tells the caller to alarm; the client still only hears NeedPassword.
        /// A resume never makes its address "known" (possession of a token proves nothing about the address) and never clears a failure.
        /// <para><b>Known limits, stated.</b> (1) Several connections that present the SAME token at the same moment (a player who starts the game twice) are each told "logged in" and handed a token; the database keeps ONE
        /// live token per device, the last, so the others' next resume is a NeedPassword: the device is not lost, the player types the password once. (Keeping every concurrent successor alive would let two holders share one chain
        /// silently: the point of the tombstone.) (2) A refusal's class (unknown, expired, replayed) shows in how long the call took (a replay writes, an unknown token only reads): only the HOLDER of such a token can measure it, and he
        /// already knows what his token is; a stranger can only ever produce the unknown class. (3) A database restored from an older backup brings back every token, password and ban that was revoked after the backup: after a restore
        /// the operator runs <see cref="IHubDatabase.ChangeDbInstanceId"/> (it deletes every resume token and raises every session generation) and re-applies the password resets and bans made after the backup before players are let in.</para>
        /// </summary>
        /// <param name="sharedAddress">The connection guard says this address is shared: its resume budget goes four times as far and anonymous junk never locks it.</param>
        /// <param name="trustedAddress">Somebody logged in from this address recently (the connection guard says so): it may use the reserved share of the server-wide resume budget.</param>
        public AccountResult Resume(byte[] token, string remoteKey, bool sharedAddress = false, bool trustedAddress = false)
        {
            if (!policy.ResumeTokens)
                return NeedPassword();
            if (!sharedAddress && remoteKey != null)
            {
                long wait = throttle.ResumeJunkRetryAfterMs(remoteKey);
                if (wait > 0)
                    return WaitResult(AccountResult.Fail("Too many attempts from here: wait a moment.", Math.Max(1_000, Math.Min(wait, 600_000)), "throttle"), "throttle");
            }
            if (!AdmitResume(remoteKey, sharedAddress))
                return WaitResult(TooMany(), "address");
            if (!AdmitResumeGlobal(trustedAddress))
                return WaitResult(Busy(), "busy");
            if (token == null || token.Length != ResumeTokenBytes)
            {
                NoteJunkResume(remoteKey, sharedAddress);
                return NeedPassword();
            }
            byte[] fresh = NewToken();
            string oldKey = DeviceKeyOf(token, remoteKey);
            string newKey = DeviceKeyOf(fresh, remoteKey);
            long now = clock.NowMs;
            DeviceTokenUse use;
            try
            {
                use = db.UseDeviceToken(oldKey, now, policy.ResumeTokenTtlMs, newKey, policy.ResumeReplayGraceMs);
            }
            catch (DbUnavailableException e)
            {
                Array.Clear(fresh, 0, fresh.Length);
                return WaitResult(Unavailable(e), "unavailable");
            }
            // Only NotFound (unknown), Conflict (a replaced token), Banned and a good answer say something about the TOKEN. Anything else (a pooled database that shed the call with Throttled, Unavailable or Denied, a
            // hash that was already taken...) says nothing about it: the client is told to wait and keeps the token, and nobody is counted.
            if (use.Status != DbStatus.Ok && use.Status != DbStatus.NotFound && use.Status != DbStatus.Conflict && use.Status != DbStatus.Banned)
            {
                Array.Clear(fresh, 0, fresh.Length);
                return WaitResult(new AccountResult { Ok = false, Message = "The account database is not available: try again in a moment.", Reason = "unavailable", RetryAfterMs = 2_000, Evidence = "token lookup answered " + use.Status }, "unavailable");
            }
            if (use.IsOk && use.Token != null)
            {
                AccountRecord a;
                try
                {
                    a = db.GetAccount(use.Token.AccountId);
                }
                catch (DbUnavailableException e)
                {
                    // the token was rotated but this answer cannot carry the new one: the old token still works for the grace period, so the client may simply try again
                    Array.Clear(fresh, 0, fresh.Length);
                    return WaitResult(Unavailable(e), "unavailable");
                }
                // The account must exist, not be banned, and the token must have been made under the account's CURRENT session generation. (The database checks the generation too and revokes a token
                // of an older one; this second check means a provider that forgot to still cannot let an old token open the account.)
                if (a != null && !a.IsBannedAt(now) && use.Token.SessionGen == a.SessionGen)
                {
                    try
                    {
                        db.UpdateAccount(a.Id, null, now, null, null); // the last login time: bookkeeping, the resume stands without it
                    }
                    catch (DbUnavailableException)
                    {
                    }
                    return new AccountResult { Ok = true, Account = a, Message = "Welcome.", ResumeToken = fresh, DeviceKey = newKey };
                }
                try
                {
                    db.RevokeDeviceToken(newKey);
                }
                catch (DbUnavailableException)
                {
                }
            }
            Array.Clear(fresh, 0, fresh.Length);
            if (use.Status == DbStatus.NotFound)
                NoteJunkResume(remoteKey, sharedAddress); // an unknown token: the only thing that counts, and only against the address's resume allowance
            AccountResult refused = NeedPassword();
            if (use.Replayed && !string.IsNullOrEmpty(use.AccountId))
            {
                try
                {
                    db.Audit("auth.resume.replayed", null, use.AccountId, null, "a replaced resume token was presented again: that device's tokens are revoked", now);
                }
                catch (DbUnavailableException)
                {
                    // the device row itself was already revoked by the database
                }
                refused.Replayed = true;
                refused.Evidence = "replay account=" + use.AccountId;
                try
                {
                    AccountRecord owner = db.GetAccount(use.AccountId);
                    if (owner != null)
                    {
                        refused.Account = owner; // the log may name an account that is known to exist
                        refused.AccountExists = true;
                    }
                }
                catch (DbUnavailableException)
                {
                }
                RaiseSessionsRevoked(use.AccountId, "token_theft"); // somebody holds a copy: whoever is logged in on this account is out now
            }
            return refused;
        }

        /// <summary>One junk token from this address: drains its resume allowance. Never for a shared address, never for the password path.</summary>
        private void NoteJunkResume(string remoteKey, bool sharedAddress)
        {
            if (!sharedAddress && remoteKey != null)
                throttle.NoteResumeJunk(remoteKey);
        }

        /// <summary>
        /// The client has shown that it HOLDS the token that <see cref="Resume"/> handed out (it used the session: the handler calls this on the first request after the resume). The token it replaced loses its grace at once and
        /// becomes a tombstone: presented again it is a replay. The grace stays only for what it is for, an answer that was lost before the client could use it. Best effort and never throws; true when the database confirmed it.
        /// </summary>
        /// <param name="deviceKey">The stored lookup key of the token (<see cref="AccountResult.DeviceKey"/>), not the token.</param>
        public bool ConfirmResume(string deviceKey)
        {
            if (!policy.ResumeTokens || string.IsNullOrEmpty(deviceKey) || !DeviceRules.IsValidHash(deviceKey))
                return false;
            try
            {
                return db.UseDeviceToken(deviceKey, clock.NowMs, policy.ResumeTokenTtlMs, null, policy.ResumeReplayGraceMs).IsOk;
            }
            catch (DbUnavailableException)
            {
                return false;
            }
        }

        /// <summary>Counts what became of a resume (the handler calls it once per answer).</summary>
        public void CountResume(AccountResult result)
        {
            if (result.Ok)
                resumesOk.Inc();
            else if (result.Outcome == LoginOutcome.Wait)
                resumesWait.Inc();
            else
                resumesNeedPassword.Inc();
            if (result.Replayed)
                resumeReplays.Inc();
        }

        /// <summary>
        /// Revokes a device token by its stored lookup key (what <see cref="AccountResult.DeviceKey"/> holds) and, when the client presents its own copy, that one too (a client that never got the answer of a rotation still holds the previous token).
        /// Best effort and never throws. True when the database reported a token revoked.
        /// </summary>
        public bool RevokeResume(string deviceKey, byte[] presentedToken, string remoteKey)
        {
            bool revoked = false;
            try
            {
                if (!string.IsNullOrEmpty(deviceKey) && db.RevokeDeviceToken(deviceKey) == DbStatus.Ok)
                    revoked = true;
                if (presentedToken != null && presentedToken.Length == ResumeTokenBytes && db.RevokeDeviceToken(DeviceKeyOf(presentedToken, remoteKey)) == DbStatus.Ok)
                    revoked = true;
            }
            catch (DbUnavailableException)
            {
            }
            return revoked;
        }

        /// <summary>
        /// "Log out everywhere": the owner, authenticated, sends the CURRENT password again; it is checked like a password change (throttled, admitted, hashed under the budget) and then the account's session generation goes up: every
        /// resume token dies and every session made before is void. (The caller ends the account's OTHER live sessions through the session registry.)
        /// </summary>
        public AccountResult LogOutEverywhere(string accountId, string password, string remoteKey)
        {
            AccountResult notReady = PepperGate();
            if (notReady != null)
                return notReady;
            AccountRecord a;
            try
            {
                a = db.GetAccount(accountId);
            }
            catch (DbUnavailableException e)
            {
                return Unavailable(e);
            }
            if (a == null)
                return AccountResult.Fail("That account does not exist.");
            string key = NameRules.Key(a.Name);
            long wait = throttle.RetryAfterMs(key, remoteKey);
            if (wait > 0)
                return AccountResult.Fail("Too many wrong passwords: try again in " + Math.Max(1, (wait + 999) / 1000) + " s.", wait);
            if (!Admit(remoteKey))
                return TooMany();
            if (!globalHashes.TryTake())
                return Busy();
            if (!Hashing(() => CheckPassword(password, a.PasswordHash) != 0, out bool ok))
                return Busy();
            if (!ok)
            {
                throttle.Failed(key, remoteKey);
                return AccountResult.Fail("The current password is wrong.");
            }
            long newGeneration;
            try
            {
                DbResult<long> bump = db.BumpSessionGen(a.Id, clock.NowMs, "log out everywhere");
                if (!bump.IsOk)
                    return AccountResult.Fail("The sessions could not be ended.");
                newGeneration = bump.Value;
            }
            catch (DbUnavailableException e)
            {
                return Unavailable(e);
            }
            throttle.Succeeded(key, remoteKey);
            return new AccountResult { Ok = true, Account = a, Message = "Logged out everywhere.", SessionGen = newGeneration };
        }
    }
}
