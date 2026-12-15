using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;

namespace GameNet.Persistence
{
    // The account side of the SQL provider: accounts, bans, device tokens, characters, housekeeping and the database's own facts.
    public sealed partial class SqlCharacterDatabase
    {
        // ================================================================== accounts
        private const string AccountColumns = "id, name, name_key, password_hash, created_ms, last_login_ms, banned, ban_reason, banned_until_ms, ban_id, session_gen, first_entered_ms";

        private static AccountRecord ReadAccount(DbDataReader r) => new AccountRecord
        {
            Id = S(r, 0), Name = S(r, 1), NameKey = S(r, 2), PasswordHash = S(r, 3), CreatedMs = L(r, 4), LastLoginMs = L(r, 5), Banned = L(r, 6) != 0, BanReason = S(r, 7),
            BannedUntilMs = L(r, 8), BanId = S(r, 9), SessionGen = L(r, 10), FirstEnteredMs = L(r, 11),
        };

        private AccountRecord LoadAccount(string id, bool forUpdate)
        {
            using (DbCommand cmd = Command("SELECT " + AccountColumns + " FROM sm_accounts WHERE id = @id" + (forUpdate && pg ? " FOR UPDATE" : ""), "id", id ?? ""))
            using (DbDataReader r = cmd.ExecuteReader())
                return r.Read() ? ReadAccount(r) : null;
        }

        private void StoreAccount(AccountRecord a)
        {
            Exec("UPDATE sm_accounts SET password_hash=@p, last_login_ms=@l, banned=@b, ban_reason=@r, banned_until_ms=@u, ban_id=@i, session_gen=@g WHERE id=@id",
                "p", a.PasswordHash, "l", a.LastLoginMs, "b", a.Banned, "r", a.BanReason ?? "", "u", a.BannedUntilMs, "i", a.BanId ?? "", "g", a.SessionGen, "id", a.Id);
        }

        public DbResult<AccountRecord> CreateAccount(string name, string passwordHash, long nowMs)
        {
            if (!NameRules.IsValidAccountName(name, out string reason) || string.IsNullOrEmpty(passwordHash))
                return DbResult<AccountRecord>.Fail(DbStatus.Invalid, string.IsNullOrEmpty(reason) ? "An account needs a password hash." : reason);
            var a = new AccountRecord { Id = Ids.New(), Name = name.Trim(), NameKey = NameRules.Key(name), PasswordHash = passwordHash, CreatedMs = nowMs };
            try
            {
                return InTransaction(true, () =>
                {
                    using (DbCommand cmd = Command("SELECT 1 FROM sm_accounts WHERE name_key = @k", "k", a.NameKey))
                        if (cmd.ExecuteScalar() != null)
                            return DbResult<AccountRecord>.Fail(DbStatus.Exists, "That account name is taken.");
                    Exec("INSERT INTO sm_accounts (id, name, name_key, password_hash, created_ms) VALUES (@id, @n, @k, @p, @t)",
                        "id", a.Id, "n", a.Name, "k", a.NameKey, "p", a.PasswordHash, "t", a.CreatedMs);
                    InsertAudit(AuditKinds.AccountCreated, null, a.Id, null, a.Name, nowMs);
                    return DbResult<AccountRecord>.Ok(a.Clone());
                });
            }
            catch (DbUnavailableException e) when (!e.OutcomeUnknown && IsUniqueViolation(e))
            {
                return DbResult<AccountRecord>.Fail(DbStatus.Exists, "That account name is taken.");
            }
        }

        public AccountRecord FindAccountByName(string name)
        {
            return InTransaction(false, () =>
            {
                using (DbCommand cmd = Command("SELECT " + AccountColumns + " FROM sm_accounts WHERE name_key = @k", "k", NameRules.Key(name)))
                using (DbDataReader r = cmd.ExecuteReader())
                    return r.Read() ? ReadAccount(r) : null;
            });
        }

        public AccountRecord GetAccount(string accountId)
        {
            return InTransaction(false, () => LoadAccount(accountId, false));
        }

        public DbStatus UpdateAccount(string accountId, string passwordHash, long? lastLoginMs, bool? banned, string banReason)
        {
            return InTransaction(true, () =>
            {
                AccountRecord a = LoadAccount(accountId, true);
                if (a == null)
                    return DbStatus.NotFound;
                long auditTime = UnixTime.NowMs();
                if (!string.IsNullOrEmpty(passwordHash)) a.PasswordHash = passwordHash;
                if (lastLoginMs.HasValue) a.LastLoginMs = lastLoginMs.Value;
                if (banned.HasValue)
                {
                    if (banned.Value && !(a.Banned && a.BannedUntilMs == 0))
                    {
                        AccountRules.ApplyBan(a, 0, banReason ?? a.BanReason, a.Banned ? a.BanId : null);
                        Exec("DELETE FROM sm_devices WHERE account_id = @a", "a", accountId);
                        InsertAudit(AuditKinds.AccountBanned, null, accountId, null, "ban " + a.BanId + " for good", auditTime);
                    }
                    else if (!banned.Value && a.Banned)
                    {
                        AccountRules.LiftBan(a);
                        InsertAudit(AuditKinds.AccountUnbanned, null, accountId, null, "unbanned", auditTime);
                    }
                }
                if (banReason != null) a.BanReason = AccountRules.Clip(banReason, AccountRules.MaxBanReasonChars);
                StoreAccount(a);
                return DbStatus.Ok;
            });
        }

        public DbStatus ReplacePasswordHash(string accountId, string expectedHash, string newHash)
        {
            if (string.IsNullOrEmpty(newHash) || newHash.Length > 512)
                return DbStatus.Invalid;
            return InTransaction(true, () =>
            {
                AccountRecord a = LoadAccount(accountId, true);
                if (a == null)
                    return DbStatus.NotFound;
                if (!string.Equals(a.PasswordHash, expectedHash, StringComparison.Ordinal))
                    return DbStatus.Conflict;
                a.PasswordHash = newHash;
                StoreAccount(a);
                return DbStatus.Ok;
            });
        }

        public List<AccountRecord> ListAccounts(string afterAccountId, int max)
        {
            max = Math.Max(1, Math.Min(1000, max));
            return InTransaction(false, () =>
            {
                var page = new List<AccountRecord>();
                using (DbCommand cmd = Command("SELECT " + AccountColumns + " FROM sm_accounts WHERE id > @a ORDER BY id LIMIT " + max.ToString(CultureInfo.InvariantCulture), "a", afterAccountId ?? ""))
                using (DbDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                        page.Add(ReadAccount(r));
                return page;
            });
        }

        // ================================================================== bans and sessions
        public DbResult<BanInfo> BanAccount(string accountId, long untilMs, string reason, long nowMs, string operatorId, string banId = null)
        {
            DbStatus ok = AccountRules.CheckBan(untilMs, nowMs, operatorId, banId, out string why);
            if (ok != DbStatus.Ok)
                return DbResult<BanInfo>.Fail(ok, why);
            return InTransaction(true, () =>
            {
                AccountRecord a = LoadAccount(accountId, true);
                if (a == null)
                    return DbResult<BanInfo>.Fail(DbStatus.NotFound, "No such account.");
                AccountRules.ApplyBan(a, untilMs, reason, banId);
                StoreAccount(a);
                Exec("DELETE FROM sm_devices WHERE account_id = @a", "a", accountId);
                InsertAudit(AuditKinds.AccountBanned, null, accountId, null, $"ban {a.BanId} until {(untilMs == 0 ? "forever" : untilMs.ToString(CultureInfo.InvariantCulture))} by {AccountRules.Clip(operatorId, 32)}", nowMs);
                return DbResult<BanInfo>.Ok(new BanInfo { AccountId = accountId, BanId = a.BanId, UntilMs = a.BannedUntilMs, Reason = a.BanReason, SessionGen = a.SessionGen });
            });
        }

        public DbStatus UnbanAccount(string accountId, long nowMs, string operatorId)
        {
            if (!AccountRules.IsValidOperator(operatorId))
                return DbStatus.Invalid;
            return InTransaction(true, () =>
            {
                AccountRecord a = LoadAccount(accountId, true);
                if (a == null)
                    return DbStatus.NotFound;
                if (!a.Banned)
                    return DbStatus.Ok;
                string oldId = a.BanId;
                AccountRules.LiftBan(a);
                StoreAccount(a);
                InsertAudit(AuditKinds.AccountUnbanned, null, accountId, null, $"ban {oldId} lifted by {AccountRules.Clip(operatorId, 32)}", nowMs);
                return DbStatus.Ok;
            });
        }

        public DbResult<long> BumpSessionGen(string accountId, long nowMs, string reason)
        {
            return InTransaction(true, () =>
            {
                AccountRecord a = LoadAccount(accountId, true);
                if (a == null)
                    return DbResult<long>.Fail(DbStatus.NotFound, "No such account.");
                a.SessionGen++;
                StoreAccount(a);
                Exec("DELETE FROM sm_devices WHERE account_id = @a", "a", accountId);
                InsertAudit(AuditKinds.SessionsRevoked, null, accountId, null, AccountRules.Clip(reason, 64) + " (generation " + a.SessionGen + ")", nowMs);
                return DbResult<long>.Ok(a.SessionGen);
            });
        }

        // ================================================================== device tokens
        private const string DeviceColumns = "token_hash, prev_hash, account_id, created_ms, expires_ms, last_used_ms, rotated_ms, session_gen, source, retired_hash";

        private static DeviceRow ReadDevice(DbDataReader r) => new DeviceRow
        {
            TokenHash = S(r, 0), PrevHash = S(r, 1), AccountId = S(r, 2), CreatedMs = L(r, 3), ExpiresMs = L(r, 4), LastUsedMs = L(r, 5), RotatedMs = L(r, 6), SessionGen = L(r, 7), Source = S(r, 8), RetiredHash = S(r, 9),
        };

        private List<DeviceRow> LoadDevices(string accountId)
        {
            var rows = new List<DeviceRow>();
            using (DbCommand cmd = Command("SELECT " + DeviceColumns + " FROM sm_devices WHERE account_id = @a", "a", accountId))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    rows.Add(ReadDevice(r));
            return rows;
        }

        private bool DeviceHashKnown(string hash)
        {
            return Scalar("SELECT 1 FROM sm_devices WHERE token_hash = @h OR prev_hash = @h OR retired_hash = @h", "h", hash) != null;
        }

        /// <summary>
        /// Once an hour (when a token is issued: some login is happening anyway) the tokens that have expired are removed, at most <see cref="DeviceRules.DeviceSweepBatch"/> at a time: the tokens of accounts nobody plays any more do
        /// not stay in the table for ever. Runs inside the issuing transaction.
        /// </summary>
        private void SweepExpiredDevices(long nowMs)
        {
            if (!process.SweepDue(nowMs))
                return;
            Exec("DELETE FROM sm_devices WHERE token_hash IN (SELECT token_hash FROM sm_devices WHERE expires_ms <= @n LIMIT " + DeviceRules.DeviceSweepBatch.ToString(CultureInfo.InvariantCulture) + ")", "n", nowMs);
        }

        public DbResult<DeviceTokenInfo> IssueDeviceToken(string accountId, string tokenHash, long nowMs, long ttlMs, string source)
        {
            DbStatus ok = DeviceRules.CheckIssue(accountId, tokenHash, ttlMs, out string why);
            if (ok != DbStatus.Ok)
                return DbResult<DeviceTokenInfo>.Fail(ok, why);
            try
            {
                return InTransaction(true, () =>
                {
                    AccountRecord a = LoadAccount(accountId, true);
                    if (a == null)
                        return DbResult<DeviceTokenInfo>.Fail(DbStatus.NotFound, "No such account.");
                    if (a.IsBannedAt(nowMs))
                        return DbResult<DeviceTokenInfo>.Fail(DbStatus.Banned, "The account is banned.");
                    if (DeviceHashKnown(tokenHash))
                        return DbResult<DeviceTokenInfo>.Fail(DbStatus.Exists, "That token is already known.");
                    foreach (string gone in DeviceRules.PickEvictions(LoadDevices(accountId), policy.MaxDevicesPerAccount, nowMs))
                        Exec("DELETE FROM sm_devices WHERE token_hash = @h", "h", gone);
                    SweepExpiredDevices(nowMs);
                    DeviceRow row = DeviceRules.NewRow(accountId, tokenHash, nowMs, ttlMs, a.SessionGen, source);
                    Exec("INSERT INTO sm_devices (token_hash, prev_hash, account_id, created_ms, expires_ms, last_used_ms, rotated_ms, session_gen, source, retired_hash) VALUES (@h, '', @a, @c, @e, @u, 0, @g, @s, '')",
                        "h", row.TokenHash, "a", row.AccountId, "c", row.CreatedMs, "e", row.ExpiresMs, "u", row.LastUsedMs, "g", row.SessionGen, "s", row.Source);
                    return DbResult<DeviceTokenInfo>.Ok(DeviceRules.ToInfo(row));
                });
            }
            catch (DbUnavailableException e) when (!e.OutcomeUnknown && IsUniqueViolation(e))
            {
                return DbResult<DeviceTokenInfo>.Fail(DbStatus.Exists, "That token is already known.");
            }
        }

        public DeviceTokenUse UseDeviceToken(string tokenHash, long nowMs, long ttlMs, string newTokenHash, long replayGraceMs)
        {
            if (!DeviceRules.IsValidHash(tokenHash))
                return new DeviceTokenUse { Status = DbStatus.NotFound, Message = "unknown token" };
            DeviceTokenUse use = InTransaction(true, () =>
            {
                // ONE indexed statement for the three hashes a device has (the current token, the previous one, the tombstone): an unknown token costs one lookup
                DeviceRow row = null;
                using (DbCommand cmd = Command("SELECT " + DeviceColumns + " FROM sm_devices WHERE token_hash = @h OR prev_hash = @h OR retired_hash = @h" + (pg ? " FOR UPDATE" : ""), "h", tokenHash))
                using (DbDataReader r = cmd.ExecuteReader())
                    if (r.Read())
                        row = ReadDevice(r);
                if (row == null)
                    return new DeviceTokenUse { Status = DbStatus.NotFound, Message = "unknown token" };
                DeviceRules.Match match = string.Equals(row.TokenHash, tokenHash, StringComparison.Ordinal) ? DeviceRules.Match.Current
                    : string.Equals(row.PrevHash, tokenHash, StringComparison.Ordinal) ? DeviceRules.Match.Previous : DeviceRules.Match.Retired;
                AccountRecord account = LoadAccount(row.AccountId, false);
                if (newTokenHash != null && DeviceRules.IsValidHash(newTokenHash) && DeviceHashKnown(newTokenHash))
                    return new DeviceTokenUse { Status = DbStatus.Exists, Message = "the new token is already known", AccountId = row.AccountId };
                DeviceTokenUse decision = DeviceRules.Use(row, match, account, nowMs, ttlMs, newTokenHash, replayGraceMs, out DeviceRow updated, out bool revoke);
                if (revoke)
                    Exec("DELETE FROM sm_devices WHERE token_hash = @h", "h", row.TokenHash);
                else if (updated != null)
                    Exec("UPDATE sm_devices SET token_hash=@nh, prev_hash=@p, retired_hash=@x, expires_ms=@e, last_used_ms=@u, rotated_ms=@r WHERE token_hash=@h",
                        "nh", updated.TokenHash, "p", updated.PrevHash, "x", updated.RetiredHash, "e", updated.ExpiresMs, "u", updated.LastUsedMs, "r", updated.RotatedMs, "h", row.TokenHash);
                return decision;
            });
            if (use.Replayed)
                NoteDeviceReplay(use, nowMs);
            return use;
        }

        private void NoteDeviceReplay(DeviceTokenUse use, long nowMs)
        {
            lock (gate)
            {
                if (!refusalBudget.TryTake(nowMs))
                    return;
            }
            try
            {
                InTransaction(true, () =>
                {
                    InsertAudit(AuditKinds.DeviceReplayed, null, use.AccountId, null, "a replaced device token was presented again and revoked", nowMs);
                    return true;
                });
            }
            catch (DbUnavailableException)
            {
                // the line is lost with a failing database; the revocation stands
            }
        }

        public DbStatus RevokeDeviceToken(string tokenHash)
        {
            return InTransaction(true, () => Exec("DELETE FROM sm_devices WHERE token_hash = @h", "h", tokenHash ?? "") > 0 ? DbStatus.Ok : DbStatus.NotFound);
        }

        public int RevokeAllDeviceTokens(string accountId)
        {
            return InTransaction(true, () => Exec("DELETE FROM sm_devices WHERE account_id = @a", "a", accountId ?? ""));
        }

        public List<DeviceTokenInfo> ListDeviceTokens(string accountId, long nowMs)
        {
            return InTransaction(false, () =>
            {
                var rows = new List<DeviceRow>();
                using (DbCommand cmd = Command("SELECT " + DeviceColumns + " FROM sm_devices WHERE account_id = @a AND expires_ms > @n", "a", accountId ?? "", "n", nowMs))
                using (DbDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                        rows.Add(ReadDevice(r));
                rows.Sort((x, y) => y.LastUsedMs != x.LastUsedMs ? y.LastUsedMs.CompareTo(x.LastUsedMs) : string.CompareOrdinal(x.TokenHash, y.TokenHash));
                var list = new List<DeviceTokenInfo>(rows.Count);
                foreach (DeviceRow d in rows)
                    list.Add(DeviceRules.ToInfo(d));
                return list;
            });
        }

        // ================================================================== characters
        public DbResult<CharacterRecord> CreateCharacter(string accountId, string name, IDictionary<string, string> sections, int maxPerAccount, long nowMs)
        {
            if (!NameRules.IsValidCharacterName(name, out string reason))
                return DbResult<CharacterRecord>.Fail(DbStatus.Invalid, reason);
            SaveSet initial = SaveSet.Of("create", sections);
            DbStatus valid = CharacterRules.ValidateSet(initial, policy.Sections, out string why);
            if (valid != DbStatus.Ok)
                return DbResult<CharacterRecord>.Fail(valid, why);
            var rec = new CharacterRecord
            {
                Id = Ids.New(), AccountId = accountId ?? "", Name = name.Trim(), NameKey = NameKeys.ForCharacter(name), CreatedMs = nowMs, LastPlayedMs = nowMs, Version = 1,
            };
            try
            {
                return InTransaction(true, () =>
                {
                    bool banned;
                    string banReason;
                    using (DbCommand cmd = Command("SELECT banned, ban_reason, banned_until_ms FROM sm_accounts WHERE id = @id" + (pg ? " FOR UPDATE" : ""), "id", rec.AccountId))   // the lock serialises creates of one account: the slot count below cannot be beaten
                    using (DbDataReader r = cmd.ExecuteReader())
                    {
                        if (!r.Read())
                            return DbResult<CharacterRecord>.Fail(DbStatus.NotFound, "No such account.");
                        banned = L(r, 0) != 0 && (L(r, 2) == 0 || L(r, 2) > nowMs);
                        banReason = S(r, 1);
                    }
                    if (banned)
                        return DbResult<CharacterRecord>.Fail(DbStatus.Banned, banReason);
                    using (DbCommand cmd = Command("SELECT 1 FROM sm_characters WHERE name_key = @k AND deleted_ms = 0", "k", rec.NameKey))
                        if (cmd.ExecuteScalar() != null)
                            return DbResult<CharacterRecord>.Fail(DbStatus.Exists, "That character name is taken.");
                    if (maxPerAccount > 0)
                        using (DbCommand cmd = Command("SELECT COUNT(*) FROM sm_characters WHERE account_id = @a AND deleted_ms = 0", "a", rec.AccountId))
                            if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) >= maxPerAccount)
                                return DbResult<CharacterRecord>.Fail(DbStatus.LimitReached, $"An account may have {maxPerAccount} characters.");
                    InsertHeader(rec);
                    WriteSections(rec.Id, rec, initial);
                    var first = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (KeyValuePair<string, string> kv in initial.Sections)
                        if (kv.Value != null)
                            first[kv.Key] = kv.Value;
                    AddHistory(rec, first, HistoryReasons.Create, "", nowMs);
                    InsertAudit(AuditKinds.CharacterCreated, rec.Id, rec.AccountId, null, rec.Name, nowMs);
                    CharacterRecord created = rec.Clone();
                    CharacterRules.ApplySections(created, initial);
                    return DbResult<CharacterRecord>.Ok(created);
                });
            }
            catch (DbUnavailableException e) when (!e.OutcomeUnknown && IsUniqueViolation(e))
            {
                return DbResult<CharacterRecord>.Fail(DbStatus.Exists, "That character name is taken.");
            }
        }

        public List<CharacterSummary> ListCharacters(string accountId, long nowMs)
        {
            return InTransaction(false, () =>
            {
                var list = new List<CharacterSummary>();
                var leases = new List<CharacterRecord>();
                // Read every row before anything else is asked of the connection (a second command may not run while a reader is open).
                using (DbCommand cmd = Command(
                    "SELECT c.id, c.account_id, c.name, c.created_ms, c.last_played_ms, c.version, c.epoch, c.lease_server, c.lease_generation, c.lease_realm, c.lease_state, c.lease_expires_ms, COALESCE(s.data, '') " +
                    "FROM sm_characters c LEFT JOIN sm_character_sections s ON s.character_id = c.id AND s.name = 'card' " +
                    "WHERE c.account_id = @a AND c.deleted_ms = 0", "a", accountId ?? ""))
                using (DbDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        var rec = new CharacterRecord { Id = S(r, 0), Epoch = L(r, 6) };
                        var state = (LeaseState)(int)L(r, 10);
                        if (state != LeaseState.None)
                            rec.Lease = new LeaseInfo { Host = new HostRef(S(r, 7), L(r, 8), S(r, 9)), Epoch = rec.Epoch, State = state, ExpiresMs = L(r, 11) };
                        leases.Add(rec);
                        list.Add(new CharacterSummary
                        {
                            Id = S(r, 0), AccountId = S(r, 1), Name = S(r, 2), CreatedMs = L(r, 3), LastPlayedMs = L(r, 4), Version = L(r, 5), Card = S(r, 12),
                        });
                    }
                var gens = new Gens(this);
                for (int i = 0; i < list.Count; i++)
                    list[i].Online = leases[i].Lease != null && CharacterRules.IsLeaseLive(leases[i], nowMs, gens.Of);
                list.Sort((a, b) => b.LastPlayedMs != a.LastPlayedMs ? b.LastPlayedMs.CompareTo(a.LastPlayedMs) : string.CompareOrdinal(a.Name, b.Name));
                return list;
            });
        }

        public DbStatus DeleteCharacter(string accountId, string characterId, long nowMs)
        {
            return InTransaction(true, () =>
            {
                CharacterRecord c = LoadHeader(characterId);
                if (c == null)
                    return DbStatus.NotFound;
                var gens = new Gens(this);
                string name = c.Name;
                DbStatus s = CharacterRules.Delete(c, accountId, nowMs, gens.Of, out _);
                if (s != DbStatus.Ok)
                    return s;
                StoreHeader(c);
                InsertAudit(AuditKinds.CharacterDeleted, characterId, accountId, null, name, nowMs);
                return DbStatus.Ok;
            });
        }

        public CharacterRecord FindCharacterByName(string name)
        {
            return InTransaction(false, () =>
            {
                CharacterRecord c = null;
                using (DbCommand cmd = Command("SELECT " + HeaderColumns + " FROM sm_characters WHERE name_key = @k AND deleted_ms = 0", "k", NameKeys.ForCharacter(name)))
                using (DbDataReader r = cmd.ExecuteReader())
                    if (r.Read())
                        c = ReadHeader(r);
                if (c == null)
                    return null;
                LoadSections(c);
                return c;
            });
        }

        // ================================================================== housekeeping
        private List<string> Ids2(string sql, params object[] args)
        {
            var ids = new List<string>();
            using (DbCommand cmd = Command(sql, args))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    ids.Add(S(r, 0));
            return ids;
        }

        private void DeleteCharacterRows(string id)
        {
            Exec("DELETE FROM sm_character_sections WHERE character_id = @c", "c", id);
            Exec("DELETE FROM sm_character_history WHERE character_id = @c", "c", id);
            Exec("DELETE FROM sm_characters WHERE id = @c", "c", id);
        }

        public BatchResult PurgeDeletedCharacters(long olderThanMs, long nowMs, int maxBatch)
        {
            if (olderThanMs < 0)
                return new BatchResult();
            return InTransaction(true, () =>
            {
                int limit = Batch(maxBatch);
                List<string> due = Ids2("SELECT id FROM sm_characters WHERE deleted_ms <> 0 AND deleted_ms < @c ORDER BY deleted_ms, id LIMIT @n", "c", nowMs - olderThanMs, "n", limit + 1);
                int take = Math.Min(due.Count, limit);
                if (take == 0)
                    return new BatchResult();
                for (int i = 0; i < take; i++)
                    DeleteCharacterRows(due[i]);
                InsertAudit(AuditKinds.CharactersPurged, null, null, null, take + " deleted character(s) older than " + olderThanMs + " ms", nowMs);
                return new BatchResult(take, due.Count > take);
            });
        }

        public BatchResult PurgeNeverEnteredAccounts(long olderThanMs, long nowMs, int maxBatch)
        {
            if (olderThanMs < 0)
                return new BatchResult();
            return InTransaction(true, () =>
            {
                int limit = Batch(maxBatch);
                // candidates: old enough, not banned, never recorded as having entered and with no leased character. Only a CANDIDATE: the rows are locked and looked at again below, because a lease
                // granted (and committed) between this read and the delete would otherwise be erased together with the character the player is in.
                List<string> due = Ids2(
                    "SELECT a.id FROM sm_accounts a WHERE a.created_ms < @c AND a.banned = 0 AND a.first_entered_ms = 0 AND NOT EXISTS (SELECT 1 FROM sm_characters c WHERE c.account_id = a.id AND c.epoch > 0) " +
                    "ORDER BY a.created_ms, a.id LIMIT @n", "c", nowMs - olderThanMs, "n", limit + 1);
                int take = Math.Min(due.Count, limit);
                if (take == 0)
                    return new BatchResult();
                int purged = 0;
                for (int i = 0; i < take; i++)
                {
                    // the characters first, then the account: the same order a lease grant takes its locks in (character, then the account's first-entered mark)
                    bool entered = false;
                    var owned = new List<string>();
                    using (DbCommand cmd = Command("SELECT id, epoch FROM sm_characters WHERE account_id = @a ORDER BY id" + (pg ? " FOR UPDATE" : ""), "a", due[i]))
                    using (DbDataReader r = cmd.ExecuteReader())
                        while (r.Read())
                        {
                            owned.Add(S(r, 0));
                            if (L(r, 1) > 0)
                                entered = true;
                        }
                    AccountRecord a = LoadAccount(due[i], true);
                    if (a == null || entered || a.FirstEnteredMs != 0 || a.Banned || a.CreatedMs >= nowMs - olderThanMs)
                        continue;
                    foreach (string characterId in owned)
                        DeleteCharacterRows(characterId);
                    Exec("DELETE FROM sm_devices WHERE account_id = @a", "a", due[i]);
                    Exec("DELETE FROM sm_accounts WHERE id = @a", "a", due[i]);
                    purged++;
                }
                if (purged > 0)
                    InsertAudit(AuditKinds.AccountsPurged, null, null, null, purged + " account(s) that never entered the world, older than " + olderThanMs + " ms", nowMs);
                return new BatchResult(purged, due.Count > take);
            });
        }

        public BatchResult PruneAudit(long olderThanMs, long nowMs, int maxBatch)
        {
            if (olderThanMs < 0)
                return new BatchResult();
            return InTransaction(true, () =>
            {
                int limit = Batch(maxBatch);
                int deleted = Exec("DELETE FROM sm_audit WHERE id IN (SELECT id FROM sm_audit WHERE at_ms < @c ORDER BY id LIMIT @n)", "c", nowMs - olderThanMs, "n", limit);
                bool more = deleted >= limit && Scalar("SELECT 1 FROM sm_audit WHERE at_ms < @c LIMIT 1", "c", nowMs - olderThanMs) != null;
                return new BatchResult(deleted, more);
            });
        }

        // ================================================================== the database's own facts
        public string GetDbInstanceId()
        {
            return InTransaction(false, () => MetaText(MetaKeys.DbInstanceId) ?? "");
        }

        public PepperCheck GetPepperCheck()
        {
            return InTransaction(false, () => PepperCheck.TryParse(MetaText(MetaKeys.PepperCheck), out PepperCheck value) ? value : null);
        }

        public DbResult<PepperCheck> SetPepperCheck(PepperCheck value, bool allowReplace, long nowMs)
        {
            if (value == null || string.IsNullOrEmpty(value.PepperId) || value.PepperId.Length > 32 || value.PepperId.IndexOf(':') >= 0 || !RedirectSecret.IsWellFormed(value.Check))
                return DbResult<PepperCheck>.Fail(DbStatus.Invalid, "a pepper check is a pepper id (1 to 32 characters, no ':') and 64 lower-case hex digits");
            return InTransaction(true, () =>
            {
                // the first writer wins: a concurrent insert of the same key waits for the other transaction, then does nothing; whoever finds the row there locks it and looks
                if (Exec("INSERT INTO sm_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO NOTHING", "k", MetaKeys.PepperCheck, "v", value.ToText()) == 0)
                {
                    string stored = Scalar("SELECT value FROM sm_meta WHERE key = @k" + (pg ? " FOR UPDATE" : ""), "k", MetaKeys.PepperCheck) as string;
                    if (PepperCheck.TryParse(stored, out PepperCheck have))
                    {
                        if (have.Matches(value))
                            return DbResult<PepperCheck>.Ok(have);
                        if (!allowReplace)
                            return DbResult<PepperCheck>.Fail(DbStatus.Exists, "a different pepper check is already stored");
                    }
                    PutMeta(MetaKeys.PepperCheck, value.ToText());
                }
                InsertAudit(AuditKinds.PepperCheckSet, null, null, null, "pepper id " + value.PepperId, nowMs);
                return DbResult<PepperCheck>.Ok(value);
            });
        }

        public int GetMinScheme()
        {
            return InTransaction(false, () => (int)Math.Max(0, Math.Min(int.MaxValue, MetaLong(MetaKeys.MinScheme))));
        }

        public int RaiseMinScheme(int scheme, long nowMs)
        {
            return InTransaction(true, () =>
            {
                if (scheme > 0)
                    RaiseMeta(MetaKeys.MinScheme, scheme);   // one statement that can only raise: two callers at once never leave the lower number
                return (int)Math.Max(0, Math.Min(int.MaxValue, MetaLong(MetaKeys.MinScheme)));
            });
        }
    }
}
