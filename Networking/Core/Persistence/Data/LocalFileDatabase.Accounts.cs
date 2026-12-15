using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    // The account side of the local-file provider: accounts, bans, device tokens, characters, housekeeping and the database's own facts.
    public sealed partial class LocalFileDatabase
    {
        // ================================================================== accounts
        public DbResult<AccountRecord> CreateAccount(string name, string passwordHash, long nowMs)
        {
            if (!NameRules.IsValidAccountName(name, out string reason) || string.IsNullOrEmpty(passwordHash))
                return DbResult<AccountRecord>.Fail(DbStatus.Invalid, string.IsNullOrEmpty(reason) ? "An account needs a password hash." : reason);
            lock (gate)
            {
                CheckOpen();
                string key = NameRules.Key(name);
                if (accountByKey.ContainsKey(key))
                    return DbResult<AccountRecord>.Fail(DbStatus.Exists, "That account name is taken.");
                var a = new AccountRecord { Id = Ids.New(), Name = name.Trim(), NameKey = key, PasswordHash = passwordHash, CreatedMs = nowMs };
                Commit(new List<Op> { new PutAccountOp { Account = a.Clone() }, AuditOp(AuditKinds.AccountCreated, null, a.Id, null, a.Name, nowMs) });
                return DbResult<AccountRecord>.Ok(a.Clone());
            }
        }

        public AccountRecord FindAccountByName(string name)
        {
            lock (gate)
            {
                CheckOpen();
                return accountByKey.TryGetValue(NameRules.Key(name), out string id) && accounts.TryGetValue(id, out AccountRecord a) ? a.Clone() : null;
            }
        }

        public AccountRecord GetAccount(string accountId)
        {
            lock (gate)
            {
                CheckOpen();
                return accountId != null && accounts.TryGetValue(accountId, out AccountRecord a) ? a.Clone() : null;
            }
        }

        public DbStatus UpdateAccount(string accountId, string passwordHash, long? lastLoginMs, bool? banned, string banReason)
        {
            lock (gate)
            {
                CheckOpen();
                if (accountId == null || !accounts.TryGetValue(accountId, out AccountRecord a))
                    return DbStatus.NotFound;
                AccountRecord b = a.Clone();
                var ops = new List<Op>();
                if (!string.IsNullOrEmpty(passwordHash)) b.PasswordHash = passwordHash;
                if (lastLoginMs.HasValue) b.LastLoginMs = lastLoginMs.Value;
                long auditTime = UnixTime.NowMs();
                if (banned.HasValue)
                {
                    if (banned.Value && !(b.Banned && b.BannedUntilMs == 0))
                    {
                        AccountRules.ApplyBan(b, 0, banReason ?? b.BanReason, b.Banned ? b.BanId : null);
                        ops.AddRange(RevokeDevicesOps(accountId));
                        ops.Add(AuditOp(AuditKinds.AccountBanned, null, accountId, null, "ban " + b.BanId + " for good", auditTime));
                    }
                    else if (!banned.Value && b.Banned)
                    {
                        AccountRules.LiftBan(b);
                        ops.Add(AuditOp(AuditKinds.AccountUnbanned, null, accountId, null, "unbanned", auditTime));
                    }
                }
                if (banReason != null) b.BanReason = AccountRules.Clip(banReason, AccountRules.MaxBanReasonChars);
                ops.Insert(0, new PutAccountOp { Account = b });
                Commit(ops);
                return DbStatus.Ok;
            }
        }

        private List<Op> RevokeDevicesOps(string accountId)
        {
            var ops = new List<Op>();
            foreach (KeyValuePair<string, DeviceRow> kv in devices)
                if (kv.Value.AccountId == accountId)
                    ops.Add(new DelDeviceOp { TokenHash = kv.Key });
            return ops;
        }

        public DbStatus ReplacePasswordHash(string accountId, string expectedHash, string newHash)
        {
            if (string.IsNullOrEmpty(newHash) || newHash.Length > 512)
                return DbStatus.Invalid;
            lock (gate)
            {
                CheckOpen();
                if (accountId == null || !accounts.TryGetValue(accountId, out AccountRecord a))
                    return DbStatus.NotFound;
                if (!string.Equals(a.PasswordHash, expectedHash, StringComparison.Ordinal))
                    return DbStatus.Conflict;
                AccountRecord b = a.Clone();
                b.PasswordHash = newHash;
                Commit(new List<Op> { new PutAccountOp { Account = b } });
                return DbStatus.Ok;
            }
        }

        public List<AccountRecord> ListAccounts(string afterAccountId, int max)
        {
            max = Math.Max(1, Math.Min(1000, max));
            lock (gate)
            {
                CheckOpen();
                var ids = new List<string>(accounts.Count);
                foreach (string id in accounts.Keys)
                    if (string.IsNullOrEmpty(afterAccountId) || string.CompareOrdinal(id, afterAccountId) > 0)
                        ids.Add(id);
                ids.Sort(string.CompareOrdinal);
                var page = new List<AccountRecord>(Math.Min(max, ids.Count));
                for (int i = 0; i < ids.Count && i < max; i++)
                    page.Add(accounts[ids[i]].Clone());
                return page;
            }
        }

        // ================================================================== bans and sessions
        public DbResult<BanInfo> BanAccount(string accountId, long untilMs, string reason, long nowMs, string operatorId, string banId = null)
        {
            DbStatus ok = AccountRules.CheckBan(untilMs, nowMs, operatorId, banId, out string why);
            if (ok != DbStatus.Ok)
                return DbResult<BanInfo>.Fail(ok, why);
            lock (gate)
            {
                CheckOpen();
                if (accountId == null || !accounts.TryGetValue(accountId, out AccountRecord a))
                    return DbResult<BanInfo>.Fail(DbStatus.NotFound, "No such account.");
                AccountRecord b = a.Clone();
                AccountRules.ApplyBan(b, untilMs, reason, banId);
                var ops = new List<Op> { new PutAccountOp { Account = b } };
                ops.AddRange(RevokeDevicesOps(accountId));
                ops.Add(AuditOp(AuditKinds.AccountBanned, null, accountId, null, $"ban {b.BanId} until {(untilMs == 0 ? "forever" : untilMs.ToString())} by {AccountRules.Clip(operatorId, 32)}", nowMs));
                Commit(ops);
                return DbResult<BanInfo>.Ok(new BanInfo { AccountId = accountId, BanId = b.BanId, UntilMs = b.BannedUntilMs, Reason = b.BanReason, SessionGen = b.SessionGen });
            }
        }

        public DbStatus UnbanAccount(string accountId, long nowMs, string operatorId)
        {
            if (!AccountRules.IsValidOperator(operatorId))
                return DbStatus.Invalid;
            lock (gate)
            {
                CheckOpen();
                if (accountId == null || !accounts.TryGetValue(accountId, out AccountRecord a))
                    return DbStatus.NotFound;
                if (!a.Banned)
                    return DbStatus.Ok;
                AccountRecord b = a.Clone();
                AccountRules.LiftBan(b);
                Commit(new List<Op>
                {
                    new PutAccountOp { Account = b },
                    AuditOp(AuditKinds.AccountUnbanned, null, accountId, null, $"ban {a.BanId} lifted by {AccountRules.Clip(operatorId, 32)}", nowMs),
                });
                return DbStatus.Ok;
            }
        }

        public DbResult<long> BumpSessionGen(string accountId, long nowMs, string reason)
        {
            lock (gate)
            {
                CheckOpen();
                if (accountId == null || !accounts.TryGetValue(accountId, out AccountRecord a))
                    return DbResult<long>.Fail(DbStatus.NotFound, "No such account.");
                AccountRecord b = a.Clone();
                b.SessionGen++;
                var ops = new List<Op> { new PutAccountOp { Account = b } };
                ops.AddRange(RevokeDevicesOps(accountId));
                ops.Add(AuditOp(AuditKinds.SessionsRevoked, null, accountId, null, AccountRules.Clip(reason, 64) + " (generation " + b.SessionGen + ")", nowMs));
                Commit(ops);
                return DbResult<long>.Ok(b.SessionGen);
            }
        }

        // ================================================================== device tokens
        public DbResult<DeviceTokenInfo> IssueDeviceToken(string accountId, string tokenHash, long nowMs, long ttlMs, string source)
        {
            DbStatus ok = DeviceRules.CheckIssue(accountId, tokenHash, ttlMs, out string why);
            if (ok != DbStatus.Ok)
                return DbResult<DeviceTokenInfo>.Fail(ok, why);
            lock (gate)
            {
                CheckOpen();
                if (!accounts.TryGetValue(accountId, out AccountRecord a))
                    return DbResult<DeviceTokenInfo>.Fail(DbStatus.NotFound, "No such account.");
                if (a.IsBannedAt(nowMs))
                    return DbResult<DeviceTokenInfo>.Fail(DbStatus.Banned, "The account is banned.");
                if (devices.ContainsKey(tokenHash) || devicesByPrev.ContainsKey(tokenHash) || devicesByRetired.ContainsKey(tokenHash))
                    return DbResult<DeviceTokenInfo>.Fail(DbStatus.Exists, "That token is already known.");
                var mine = new List<DeviceRow>();
                foreach (DeviceRow d in devices.Values)
                    if (d.AccountId == accountId)
                        mine.Add(d);
                var ops = new List<Op>();
                foreach (string gone in DeviceRules.PickEvictions(mine, policy.MaxDevicesPerAccount, nowMs))
                    ops.Add(new DelDeviceOp { TokenHash = gone });
                SweepExpiredDevices(nowMs, ops);
                DeviceRow row = DeviceRules.NewRow(accountId, tokenHash, nowMs, ttlMs, a.SessionGen, source);
                ops.Add(new PutDeviceOp { Row = row, ReplacesHash = null });
                Commit(ops);
                return DbResult<DeviceTokenInfo>.Ok(DeviceRules.ToInfo(row));
            }
        }

        /// <summary>
        /// Once an hour (when a token is issued: some login is happening anyway) the tokens that have expired are removed, a bounded number at a time: the tokens of accounts nobody plays any more do not stay in the table for ever.
        /// Called under the lock.
        /// </summary>
        private void SweepExpiredDevices(long nowMs, List<Op> ops)
        {
            if (!process.SweepDue(nowMs))
                return;
            int n = 0;
            foreach (KeyValuePair<string, DeviceRow> kv in devices)
            {
                if (kv.Value.ExpiresMs > nowMs)
                    continue;
                if (n++ >= DeviceRules.DeviceSweepBatch)
                    break;
                bool already = false;
                foreach (Op o in ops)
                    if (o is DelDeviceOp d && d.TokenHash == kv.Key)
                        already = true;
                if (!already)
                    ops.Add(new DelDeviceOp { TokenHash = kv.Key });
            }
        }

        public DeviceTokenUse UseDeviceToken(string tokenHash, long nowMs, long ttlMs, string newTokenHash, long replayGraceMs)
        {
            if (!DeviceRules.IsValidHash(tokenHash))
                return new DeviceTokenUse { Status = DbStatus.NotFound, Message = "unknown token" };
            lock (gate)
            {
                CheckOpen();
                DeviceRules.Match match = DeviceRules.Match.Current;
                if (!devices.TryGetValue(tokenHash, out DeviceRow row))
                {
                    if (devicesByPrev.TryGetValue(tokenHash, out string current) && devices.TryGetValue(current, out row))
                        match = DeviceRules.Match.Previous;
                    else if (devicesByRetired.TryGetValue(tokenHash, out string successor) && devices.TryGetValue(successor, out row))
                        match = DeviceRules.Match.Retired;
                    else
                        return new DeviceTokenUse { Status = DbStatus.NotFound, Message = "unknown token" };
                }
                accounts.TryGetValue(row.AccountId, out AccountRecord account);
                if (newTokenHash != null && (devices.ContainsKey(newTokenHash) || devicesByPrev.ContainsKey(newTokenHash) || devicesByRetired.ContainsKey(newTokenHash)))
                    return new DeviceTokenUse { Status = DbStatus.Exists, Message = "the new token is already known", AccountId = row.AccountId };
                DeviceTokenUse use = DeviceRules.Use(row, match, account, nowMs, ttlMs, newTokenHash, replayGraceMs, out DeviceRow updated, out bool revoke);
                var ops = new List<Op>();
                if (revoke)
                    ops.Add(new DelDeviceOp { TokenHash = row.TokenHash });
                else if (updated != null)
                    ops.Add(new PutDeviceOp { Row = updated, ReplacesHash = updated.TokenHash != row.TokenHash ? row.TokenHash : null });
                if (use.Replayed && refusalBudget.TryTake(nowMs))
                    ops.Add(AuditOp(AuditKinds.DeviceReplayed, null, row.AccountId, null, "token " + DeviceRules.Handle(row.TokenHash) + " revoked", nowMs));
                if (ops.Count > 0)
                    Commit(ops);
                return use;
            }
        }

        public DbStatus RevokeDeviceToken(string tokenHash)
        {
            lock (gate)
            {
                CheckOpen();
                if (tokenHash == null || !devices.ContainsKey(tokenHash))
                    return DbStatus.NotFound;
                Commit(new List<Op> { new DelDeviceOp { TokenHash = tokenHash } });
                return DbStatus.Ok;
            }
        }

        public int RevokeAllDeviceTokens(string accountId)
        {
            lock (gate)
            {
                CheckOpen();
                List<Op> ops = RevokeDevicesOps(accountId);
                if (ops.Count > 0)
                    Commit(ops);
                return ops.Count;
            }
        }

        public List<DeviceTokenInfo> ListDeviceTokens(string accountId, long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                var rows = new List<DeviceRow>();
                foreach (DeviceRow d in devices.Values)
                    if (d.AccountId == accountId && d.ExpiresMs > nowMs)
                        rows.Add(d);
                rows.Sort((x, y) => y.LastUsedMs != x.LastUsedMs ? y.LastUsedMs.CompareTo(x.LastUsedMs) : string.CompareOrdinal(x.TokenHash, y.TokenHash));
                var list = new List<DeviceTokenInfo>(rows.Count);
                foreach (DeviceRow d in rows)
                    list.Add(DeviceRules.ToInfo(d));
                return list;
            }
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
            lock (gate)
            {
                CheckOpen();
                if (accountId == null || !accounts.TryGetValue(accountId, out AccountRecord account))
                    return DbResult<CharacterRecord>.Fail(DbStatus.NotFound, "No such account.");
                if (account.IsBannedAt(nowMs))
                    return DbResult<CharacterRecord>.Fail(DbStatus.Banned, account.BanReason);
                string key = NameKeys.ForCharacter(name);
                if (characterByKey.ContainsKey(key))
                    return DbResult<CharacterRecord>.Fail(DbStatus.Exists, "That character name is taken.");
                if (maxPerAccount > 0)
                {
                    int count = 0;
                    foreach (CharacterRecord c in characters.Values)
                        if (c.AccountId == accountId && !c.IsDeleted)
                            count++;
                    if (count >= maxPerAccount)
                        return DbResult<CharacterRecord>.Fail(DbStatus.LimitReached, $"An account may have {maxPerAccount} characters.");
                }
                var rec = new CharacterRecord
                {
                    Id = Ids.New(), AccountId = accountId, Name = name.Trim(), NameKey = key, CreatedMs = nowMs, LastPlayedMs = nowMs, Version = 1,
                };
                var ops = new List<Op> { new PutCharOp { Header = rec.CloneHeader() } };
                ops.AddRange(SectionOps(rec.Id, rec, initial));
                var first = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, string> kv in initial.Sections)
                    if (kv.Value != null)
                        first[kv.Key] = kv.Value;
                AddHistory(ops, rec, first, HistoryReasons.Create, "", nowMs);
                ops.Add(AuditOp(AuditKinds.CharacterCreated, rec.Id, accountId, null, rec.Name, nowMs));
                Commit(ops);
                return DbResult<CharacterRecord>.Ok(characters[rec.Id].Clone());
            }
        }

        public List<CharacterSummary> ListCharacters(string accountId, long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                var list = new List<CharacterSummary>();
                foreach (CharacterRecord c in characters.Values)
                {
                    if (c.AccountId != accountId || c.IsDeleted)
                        continue;
                    list.Add(new CharacterSummary
                    {
                        Id = c.Id, AccountId = c.AccountId, Name = c.Name, CreatedMs = c.CreatedMs, LastPlayedMs = c.LastPlayedMs, Version = c.Version,
                        Online = CharacterRules.IsLeaseLive(c, nowMs, Generation), Card = c.Section(SectionNames.Card) ?? "",
                    });
                }
                list.Sort((a, b) => b.LastPlayedMs != a.LastPlayedMs ? b.LastPlayedMs.CompareTo(a.LastPlayedMs) : string.CompareOrdinal(a.Name, b.Name));
                return list;
            }
        }

        public DbStatus DeleteCharacter(string accountId, string characterId, long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                if (characterId == null || !characters.TryGetValue(characterId, out CharacterRecord live))
                    return DbStatus.NotFound;
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.Delete(working, accountId, nowMs, Generation, out _);
                if (s != DbStatus.Ok)
                    return s;
                Commit(new List<Op> { new PutCharOp { Header = working }, AuditOp(AuditKinds.CharacterDeleted, characterId, accountId, null, live.Name, nowMs) });
                return DbStatus.Ok;
            }
        }

        public CharacterRecord FindCharacterByName(string name)
        {
            lock (gate)
            {
                CheckOpen();
                return characterByKey.TryGetValue(NameKeys.ForCharacter(name), out string id) && characters.TryGetValue(id, out CharacterRecord c) && !c.IsDeleted ? c.Clone() : null;
            }
        }

        // ================================================================== housekeeping
        private static int Batch(int maxBatch) => Math.Max(1, Math.Min(maxBatch, 10_000));

        public BatchResult PurgeDeletedCharacters(long olderThanMs, long nowMs, int maxBatch)
        {
            if (olderThanMs < 0)
                return new BatchResult();
            lock (gate)
            {
                CheckOpen();
                long cutoff = nowMs - olderThanMs;
                var due = new List<CharacterRecord>();
                foreach (CharacterRecord c in characters.Values)
                    if (c.DeletedMs != 0 && c.DeletedMs < cutoff)
                        due.Add(c);
                due.Sort((a, b) => a.DeletedMs != b.DeletedMs ? a.DeletedMs.CompareTo(b.DeletedMs) : string.CompareOrdinal(a.Id, b.Id));
                int take = Math.Min(due.Count, Batch(maxBatch));
                if (take == 0)
                    return new BatchResult();
                var ops = new List<Op>(take + 1);
                for (int i = 0; i < take; i++)
                    ops.Add(new DelCharacterOp { CharacterId = due[i].Id });
                ops.Add(AuditOp(AuditKinds.CharactersPurged, null, null, null, take + " deleted character(s) older than " + olderThanMs + " ms", nowMs));
                Commit(ops);
                return new BatchResult(take, due.Count > take);
            }
        }

        public BatchResult PurgeNeverEnteredAccounts(long olderThanMs, long nowMs, int maxBatch)
        {
            if (olderThanMs < 0)
                return new BatchResult();
            lock (gate)
            {
                CheckOpen();
                long cutoff = nowMs - olderThanMs;
                var entered = new HashSet<string>(StringComparer.Ordinal);
                foreach (CharacterRecord c in characters.Values)
                    if (c.Epoch > 0)
                        entered.Add(c.AccountId);
                var due = new List<AccountRecord>();
                foreach (AccountRecord a in accounts.Values)
                    if (a.CreatedMs < cutoff && !a.Banned && a.FirstEnteredMs == 0 && !entered.Contains(a.Id))
                        due.Add(a);
                due.Sort((a, b) => a.CreatedMs != b.CreatedMs ? a.CreatedMs.CompareTo(b.CreatedMs) : string.CompareOrdinal(a.Id, b.Id));
                int take = Math.Min(due.Count, Batch(maxBatch));
                if (take == 0)
                    return new BatchResult();
                var ops = new List<Op>();
                for (int i = 0; i < take; i++)
                {
                    foreach (CharacterRecord c in characters.Values)
                        if (c.AccountId == due[i].Id)
                            ops.Add(new DelCharacterOp { CharacterId = c.Id });
                    ops.Add(new DelAccountOp { AccountId = due[i].Id });
                }
                ops.Add(AuditOp(AuditKinds.AccountsPurged, null, null, null, take + " account(s) that never entered the world, older than " + olderThanMs + " ms", nowMs));
                Commit(ops);
                return new BatchResult(take, due.Count > take);
            }
        }

        public BatchResult PruneAudit(long olderThanMs, long nowMs, int maxBatch)
        {
            if (olderThanMs < 0)
                return new BatchResult();
            lock (gate)
            {
                CheckOpen();
                long cutoff = nowMs - olderThanMs;
                int limit = Batch(maxBatch);
                var ids = new List<long>();
                bool more = false;
                foreach (AuditEntry e in audit)
                    if (e.AtMs < cutoff)
                    {
                        if (ids.Count == limit)
                        {
                            more = true;
                            break;
                        }
                        ids.Add(e.Id);
                    }
                if (ids.Count == 0)
                    return new BatchResult();
                Commit(new List<Op> { new DelAuditOp { Ids = ids } });
                return new BatchResult(ids.Count, more);
            }
        }

        // ================================================================== the database's own facts
        public string GetDbInstanceId()
        {
            lock (gate)
            {
                CheckOpen();
                return meta.TryGetValue(MetaKeys.DbInstanceId, out string id) ? id : "";
            }
        }

        public PepperCheck GetPepperCheck()
        {
            lock (gate)
            {
                CheckOpen();
                return meta.TryGetValue(MetaKeys.PepperCheck, out string text) && PepperCheck.TryParse(text, out PepperCheck value) ? value : null;
            }
        }

        public DbResult<PepperCheck> SetPepperCheck(PepperCheck value, bool allowReplace, long nowMs)
        {
            if (value == null || string.IsNullOrEmpty(value.PepperId) || value.PepperId.Length > 32 || value.PepperId.IndexOf(':') >= 0 || !RedirectSecret.IsWellFormed(value.Check))
                return DbResult<PepperCheck>.Fail(DbStatus.Invalid, "a pepper check is a pepper id (1 to 32 characters, no ':') and 64 lower-case hex digits");
            lock (gate)
            {
                CheckOpen();
                if (meta.TryGetValue(MetaKeys.PepperCheck, out string text) && PepperCheck.TryParse(text, out PepperCheck have))
                {
                    if (have.Matches(value))
                        return DbResult<PepperCheck>.Ok(have);
                    if (!allowReplace)
                        return DbResult<PepperCheck>.Fail(DbStatus.Exists, "a different pepper check is already stored");
                }
                Commit(new List<Op>
                {
                    new PutMetaOp { Key = MetaKeys.PepperCheck, Value = value.ToText() },
                    AuditOp(AuditKinds.PepperCheckSet, null, null, null, "pepper id " + value.PepperId, nowMs),
                });
                return DbResult<PepperCheck>.Ok(value);
            }
        }

        public int GetMinScheme()
        {
            lock (gate)
            {
                CheckOpen();
                return (int)Math.Max(0, Math.Min(int.MaxValue, MetaLong(MetaKeys.MinScheme)));
            }
        }

        public int RaiseMinScheme(int scheme, long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                long have = MetaLong(MetaKeys.MinScheme);
                if (scheme > have)
                {
                    Commit(new List<Op> { new PutMetaOp { Key = MetaKeys.MinScheme, Value = scheme.ToString(System.Globalization.CultureInfo.InvariantCulture) } });
                    have = scheme;
                }
                return (int)have;
            }
        }

        // ================================================================== counts (tools, tests)
        /// <summary>How many accounts and characters (not deleted) the database holds.</summary>
        public void Counts(out int accountCount, out int characterCount)
        {
            lock (gate)
            {
                accountCount = accounts.Count;
                int n = 0;
                foreach (CharacterRecord c in characters.Values)
                    if (!c.IsDeleted)
                        n++;
                characterCount = n;
            }
        }

        /// <summary>Every account (copies).</summary>
        public List<AccountRecord> AllAccounts()
        {
            lock (gate)
            {
                var list = new List<AccountRecord>();
                foreach (AccountRecord a in accounts.Values)
                    list.Add(a.Clone());
                list.Sort((a, b) => string.CompareOrdinal(a.NameKey, b.NameKey));
                return list;
            }
        }
    }
}
