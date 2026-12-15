using System;
using System.Collections.Generic;
using System.Text;

namespace GameNet.Persistence
{
    // The node-side calls of the local-file provider: leases, saves, hand-offs, reads, audit.
    public sealed partial class LocalFileDatabase
    {
        // ================================================================== helpers
        private long Generation(string serverId) => serverId != null && hosts.TryGetValue(serverId, out HostInfo h) ? h.Generation : 0L;

        private void CheckOpen()
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(LocalFileDatabase));
        }

        private PutAuditOp AuditOp(string kind, string characterId, string accountId, string serverId, string detail, long nowMs)
        {
            return new PutAuditOp
            {
                Entry = new AuditEntry
                {
                    Id = nextAuditId++, AtMs = nowMs, Kind = kind ?? "", CharacterId = characterId ?? "", AccountId = accountId ?? "",
                    ServerId = serverId ?? "", Detail = detail ?? "",
                },
            };
        }

        private static List<Op> SectionOps(string characterId, CharacterRecord working, SaveSet set)
        {
            var ops = new List<Op>();
            if (set == null)
                return ops;
            foreach (KeyValuePair<string, string> kv in set.Sections)
            {
                if (kv.Value == null)
                    ops.Add(new DelSectionOp { CharacterId = characterId, Name = kv.Key });
                else
                    ops.Add(new PutSectionOp { CharacterId = characterId, Section = new SectionData { Name = kv.Key, Data = kv.Value, Version = working.Version } });
            }
            return ops;
        }

        private bool AccountBanned(string accountId, long nowMs) => accountId != null && accounts.TryGetValue(accountId, out AccountRecord a) && a.IsBannedAt(nowMs);

        /// <summary>Another hub has claimed the database since this instance did: it may not grant anything (null = fine).</summary>
        private DbStatus? HubEpochRefusal(out string message)
        {
            message = "";
            if (boundHubEpoch == 0)
                return null;
            long stored = MetaLong(MetaKeys.HubEpoch);
            if (stored == boundHubEpoch)
                return null;
            message = "another hub has claimed the database (epoch " + stored + ", this one holds " + boundHubEpoch + ")";
            return DbStatus.Denied;
        }

        private long MetaLong(string key) => meta.TryGetValue(key, out string v) && long.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long n) ? n : 0L;

        private WriteContext Ctx(CharacterRecord live) => new WriteContext(Generation, policy.Sections, () => SectionBytes(live), policy.RequireTransferSecret);

        private static Dictionary<string, long> SectionBytes(CharacterRecord live)
        {
            var sizes = new Dictionary<string, long>(live.Sections.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, SectionData> kv in live.Sections)
                sizes[kv.Key] = SectionPolicy.ByteCount(kv.Value.Data);
            return sizes;
        }

        /// <summary>The state of the character as it will be once <paramref name="set"/> is applied: what a history row stores.</summary>
        private static Dictionary<string, string> PostImage(CharacterRecord live, SaveSet set)
        {
            var sections = new Dictionary<string, string>(live.Sections.Count + 4, StringComparer.Ordinal);
            foreach (KeyValuePair<string, SectionData> kv in live.Sections)
                sections[kv.Key] = kv.Value.Data;
            if (set != null)
                foreach (KeyValuePair<string, string> kv in set.Sections)
                {
                    if (kv.Value == null)
                        sections.Remove(kv.Key);
                    else
                        sections[kv.Key] = kv.Value;
                }
            return sections;
        }

        /// <summary>Adds a history row for the character as of <paramref name="working"/>'s version (unless that version already has one), and drops the oldest rows beyond the per-character cap.</summary>
        private void AddHistory(List<Op> ops, CharacterRecord working, IDictionary<string, string> sections, string reason, string serverId, long nowMs)
        {
            history.TryGetValue(working.Id, out SortedList<long, HistoryRow> rows);
            if (rows != null && rows.ContainsKey(working.Version))
                return;
            if (!HistoryCodec.TryEncode(sections, out byte[] packed))
                return;   // a character far over the size caps (Stage 1 had none): the save is stored, a history row of it could not be read back
            ops.Add(new PutHistoryOp
            {
                Row = new HistoryRow
                {
                    CharacterId = working.Id, Version = working.Version, AtMs = nowMs, ServerId = serverId ?? "", Epoch = working.Epoch, Reason = reason, SectionCount = sections.Count,
                    Gz = packed,
                },
            });
            int max = Math.Max(1, policy.MaxHistoryPerCharacter);
            if (rows != null)
            {
                int excess = rows.Count + 1 - max;
                for (int i = 0; i < excess && i < rows.Count; i++)
                    ops.Add(new DelHistoryOp { CharacterId = working.Id, Version = rows.Keys[i] });
            }
        }

        private bool AutosaveDue(long version) => policy.HistoryEveryKthSave > 0 && version % policy.HistoryEveryKthSave == 0;

        // ================================================================== authority
        public DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs)
        {
            lock (gate)
            {
                CheckOpen();
                DbStatus? denied = HubEpochRefusal(out string deniedMessage);
                if (denied.HasValue)
                    return DbResult<LeaseGrant>.Fail(denied.Value, deniedMessage);
                if (characterId == null || !characters.TryGetValue(characterId, out CharacterRecord live))
                    return DbResult<LeaseGrant>.Fail(DbStatus.NotFound, "No such character.");
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.Acquire(working, accountId, host, nowMs, ttlMs, Generation, AccountBanned(accountId, nowMs), out string voided, out string message);
                if (s != DbStatus.Ok)
                    return DbResult<LeaseGrant>.Fail(s, message);
                var ops = new List<Op> { new PutCharOp { Header = working } };
                if (accounts.TryGetValue(accountId, out AccountRecord entering) && entering.FirstEnteredMs == 0)
                    ops.Add(new MarkEnteredOp { AccountId = accountId, Ms = Math.Max(1, nowMs) });
                if (voided != null)
                    ops.Add(AuditOp(AuditKinds.LeaseVoided, characterId, accountId, host.ServerId, voided, nowMs));
                ops.Add(AuditOp(AuditKinds.LeaseGranted, characterId, accountId, host.ServerId, host + " epoch " + working.Epoch, nowMs));
                Commit(ops);
                return DbResult<LeaseGrant>.Ok(new LeaseGrant
                {
                    Token = new LeaseToken(characterId, host.Clone(), working.Epoch),
                    Record = characters[characterId].Clone(),
                    VoidedLease = voided,
                });
            }
        }

        /// <summary>The character's account has been banned for longer than the grace (<see cref="BanGrace"/>): its lease is not renewed and it is not saved any more. Called under the lock.</summary>
        private bool BanRefused(string accountId, long nowMs) => accountId != null && accounts.TryGetValue(accountId, out AccountRecord account) && banGrace.IsPast(account, nowMs);

        public DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs)
        {
            lock (gate)
            {
                CheckOpen();
                if (token == null || !characters.TryGetValue(token.CharacterId ?? "", out CharacterRecord live))
                    return DbStatus.NotFound;
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.Renew(working, token, nowMs, ttlMs, Generation, out _);
                if (s != DbStatus.Ok)
                    return s;
                if (BanRefused(live.AccountId, nowMs))
                    return DbStatus.Banned; // a banned account's character is not kept leased for ever (CH39: the grace has run out)
                Commit(new List<Op> { new PutCharOp { Header = working } });
                return DbStatus.Ok;
            }
        }

        public DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
        {
            lock (gate)
            {
                CheckOpen();
                if (token == null || !characters.TryGetValue(token.CharacterId ?? "", out CharacterRecord live))
                    return DbResult<long>.Fail(DbStatus.NotFound, "No such character.");
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.Save(working, token, expectedVersion, set, nowMs, ttlMs, Ctx(live), out string message);
                if (s != DbStatus.Ok)
                {
                    NoteRefusal(s, token, message, nowMs);
                    return DbResult<long>.Fail(s, message);
                }
                if (BanRefused(live.AccountId, nowMs))
                    return DbResult<long>.Fail(DbStatus.Banned, "The account is banned."); // (the final save of a Release is still taken: see BanGrace)
                var ops = new List<Op> { new PutCharOp { Header = working } };
                ops.AddRange(SectionOps(token.CharacterId, working, set));
                if (AutosaveDue(working.Version))
                    AddHistory(ops, working, PostImage(live, set), HistoryReasons.Autosave, token.Host.ServerId, nowMs);
                Commit(ops);
                return DbResult<long>.Ok(working.Version);
            }
        }

        public DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                if (token == null || !characters.TryGetValue(token.CharacterId ?? "", out CharacterRecord live))
                    return DbStatus.NotFound;
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.Release(working, token, expectedVersion, finalSet, nowMs, Ctx(live), out string message);
                if (s != DbStatus.Ok)
                {
                    NoteRefusal(s, token, message, nowMs);
                    return s;
                }
                var ops = new List<Op> { new PutCharOp { Header = working } };
                ops.AddRange(SectionOps(token.CharacterId, working, finalSet));
                AddHistory(ops, working, PostImage(live, finalSet), HistoryReasons.Release, token.Host.ServerId, nowMs);
                ops.Add(AuditOp(AuditKinds.LeaseReleased, token.CharacterId, working.AccountId, token.Host.ServerId, token.Host + " epoch " + token.Epoch, nowMs));
                Commit(ops);
                return DbStatus.Ok;
            }
        }

        public DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
        {
            if (items == null || items.Count == 0)
                return DbResult<List<long>>.Fail(DbStatus.Invalid, "Nothing to save.");
            lock (gate)
            {
                CheckOpen();
                // The shape of the request first (a character twice is a bug of the caller, whatever the stored state is) ...
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < items.Count; i++)
                    if (items[i] == null || items[i].Token == null || !seen.Add(items[i].Token.CharacterId ?? ""))
                        return DbResult<List<long>>.Fail(DbStatus.Invalid, "A character appears twice (or an item is empty).", i);
                DbStatus batch = policy.Sections.CheckBatch(items.Count, out string batchMessage);
                if (batch != DbStatus.Ok)
                    return DbResult<List<long>>.Fail(batch, batchMessage);
                // ... then every character against the rules.
                var working = new List<CharacterRecord>(items.Count);
                for (int i = 0; i < items.Count; i++)
                {
                    SaveItem item = items[i];
                    if (!characters.TryGetValue(item.Token.CharacterId ?? "", out CharacterRecord live))
                        return DbResult<List<long>>.Fail(DbStatus.NotFound, "No such character.", i);
                    CharacterRecord w = live.CloneHeader();
                    DbStatus s = CharacterRules.Save(w, item.Token, item.ExpectedVersion, item.Set, nowMs, ttlMs, Ctx(live), out string message);
                    if (s != DbStatus.Ok)
                    {
                        NoteRefusal(s, item.Token, message, nowMs);
                        return DbResult<List<long>>.Fail(s, message, i);
                    }
                    if (BanRefused(live.AccountId, nowMs))
                        return DbResult<List<long>>.Fail(DbStatus.Banned, "The account is banned.", i);
                    working.Add(w);
                }
                var ops = new List<Op>();
                var versions = new List<long>(items.Count);
                var who = new StringBuilder();
                for (int i = 0; i < items.Count; i++)
                {
                    ops.Add(new PutCharOp { Header = working[i] });
                    ops.AddRange(SectionOps(items[i].Token.CharacterId, working[i], items[i].Set));
                    AddHistory(ops, working[i], PostImage(characters[items[i].Token.CharacterId], items[i].Set), HistoryReasons.Trade, items[i].Token.Host.ServerId, nowMs);
                    versions.Add(working[i].Version);
                    if (who.Length > 0) who.Append(", ");
                    who.Append(items[i].Token.CharacterId).Append('@').Append(working[i].Version);
                }
                ops.Add(AuditOp(AuditKinds.AtomicSave, items[0].Token.CharacterId, working[0].AccountId, items[0].Token.Host.ServerId, who.ToString(), nowMs));
                Commit(ops);
                return DbResult<List<long>>.Ok(versions);
            }
        }

        // ================================================================== transfers
        public DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection)
        {
            lock (gate)
            {
                CheckOpen();
                if (token == null || !characters.TryGetValue(token.CharacterId ?? "", out CharacterRecord live))
                    return DbResult<TransferTicket>.Fail(DbStatus.NotFound, "No such character.");
                string transferId = protection != null && !string.IsNullOrEmpty(protection.TransferId) ? protection.TransferId : Ids.New();
                if (protection != null && !string.IsNullOrEmpty(protection.TransferId) && !Ids.IsWellFormed(protection.TransferId))
                    return DbResult<TransferTicket>.Fail(DbStatus.Invalid, "a transfer id is 32 lower-case hex digits");
                if (transferIndex.ContainsKey(transferId))
                    return DbResult<TransferTicket>.Fail(DbStatus.Invalid, "that transfer id was used before");
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.BeginTransfer(working, token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, Ctx(live), transferId, protection != null ? protection.SecretHash : "", out string message);
                if (s != DbStatus.Ok)
                {
                    NoteRefusal(s, token, message, nowMs);
                    return DbResult<TransferTicket>.Fail(s, message);
                }
                var ops = new List<Op> { new PutCharOp { Header = working } };
                ops.AddRange(SectionOps(token.CharacterId, working, finalSet));
                AddHistory(ops, working, PostImage(live, finalSet), HistoryReasons.Begin, token.Host.ServerId, nowMs);
                ops.Add(AuditOp(AuditKinds.TransferBegun, token.CharacterId, working.AccountId, token.Host.ServerId,
                    $"{transferId} {token.Host} -> {dest.ServerId}#{dest.Generation}/{dest.Realm} at v{working.Version}", nowMs));
                Commit(ops);
                return DbResult<TransferTicket>.Ok(new TransferTicket
                {
                    TransferId = transferId, CharacterId = token.CharacterId, From = token.Host.Clone(), ToServer = dest.ServerId, ToRealm = dest.Realm,
                    ExpiresMs = working.Transfer.ExpiresMs, Version = working.Version, ToGeneration = working.Transfer.ToGeneration, State = TransferState.Begun,
                });
            }
        }

        public DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash)
        {
            lock (gate)
            {
                CheckOpen();
                DbStatus? denied = HubEpochRefusal(out string deniedMessage);
                if (denied.HasValue)
                    return DbResult<LeaseGrant>.Fail(denied.Value, deniedMessage);
                if (characterId == null || !characters.TryGetValue(characterId, out CharacterRecord live))
                    return DbResult<LeaseGrant>.Fail(DbStatus.NotFound, "No such character.");
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.AcceptTransfer(working, transferId, destHost, nowMs, ttlMs, presentedHash, policy.RequireTransferSecret, Generation, out bool replay, out string message);
                if (s != DbStatus.Ok)
                    return DbResult<LeaseGrant>.Fail(s, message);
                if (!replay)
                {
                    Commit(new List<Op>
                    {
                        new PutCharOp { Header = working },
                        AuditOp(AuditKinds.TransferAccepted, characterId, working.AccountId, destHost.ServerId, $"{transferId} -> {destHost} epoch {working.Epoch}", nowMs),
                    });
                }
                CharacterRecord now = characters[characterId];
                return DbResult<LeaseGrant>.Ok(new LeaseGrant
                {
                    Token = new LeaseToken(characterId, destHost.Clone(), now.Lease.Epoch),
                    Record = now.Clone(),
                });
            }
        }

        public DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs)
        {
            lock (gate)
            {
                CheckOpen();
                DbStatus? denied = HubEpochRefusal(out string deniedMessage);
                if (denied.HasValue)
                    return DbResult<LeaseGrant>.Fail(denied.Value, deniedMessage);
                if (token == null || !characters.TryGetValue(token.CharacterId ?? "", out CharacterRecord live))
                    return DbResult<LeaseGrant>.Fail(DbStatus.NotFound, "No such character.");
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.AbortTransfer(working, token, transferId, nowMs, ttlMs, Generation, out string message);
                if (s != DbStatus.Ok)
                {
                    NoteRefusal(s, token, message, nowMs);
                    return DbResult<LeaseGrant>.Fail(s, message);
                }
                Commit(new List<Op>
                {
                    new PutCharOp { Header = working },
                    AuditOp(AuditKinds.TransferAborted, token.CharacterId, working.AccountId, token.Host.ServerId, $"{transferId} back to {token.Host} epoch {working.Epoch}", nowMs),
                });
                return DbResult<LeaseGrant>.Ok(new LeaseGrant
                {
                    Token = new LeaseToken(token.CharacterId, token.Host.Clone(), working.Epoch),
                    Record = characters[token.CharacterId].Clone(),
                });
            }
        }

        /// <summary>A write that was refused for authority reasons is worth a line in the audit (a stale host that does not know it lost the character), within the audit budget.</summary>
        private void NoteRefusal(DbStatus status, LeaseToken token, string message, long nowMs)
        {
            if (status != DbStatus.Fenced && status != DbStatus.Frozen && status != DbStatus.TooLarge && status != DbStatus.PolicyViolation)
                return;
            if (!refusalBudget.TryTake(nowMs))
                return;
            try
            {
                string kind = status == DbStatus.Fenced || status == DbStatus.Frozen ? AuditKinds.FencedWrite : AuditKinds.TooLargeRefused;
                Commit(new List<Op> { AuditOp(kind, token.CharacterId, null, token.Host != null ? token.Host.ServerId : "", status + ": " + AccountRules.Clip(message, policy.MaxAuditDetailChars), nowMs) });
            }
            catch (DbUnavailableException)
            {
                // the audit line is lost with a failing disk; the refusal stands
            }
        }

        // ================================================================== reads
        public CharacterRecord GetCharacter(string characterId)
        {
            lock (gate)
            {
                CheckOpen();
                return characterId != null && characters.TryGetValue(characterId, out CharacterRecord c) && !c.IsDeleted ? c.Clone() : null;
            }
        }

        public CharacterRecord GetCharacterHeader(string characterId)
        {
            lock (gate)
            {
                CheckOpen();
                return characterId != null && characters.TryGetValue(characterId, out CharacterRecord c) && !c.IsDeleted ? c.CloneHeader() : null;
            }
        }

        // ================================================================== audit
        public void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                if (AuditKinds.IsReserved(kind))
                {
                    // a node may not write the kinds the database writes itself; the attempt is evidence (from the database's own budget, with no server id of the caller's choosing)
                    if (refusalBudget.TryTake(nowMs))
                        Commit(new List<Op>
                        {
                            AuditOp(AuditKinds.AuditRefused, characterId, null, "", "reserved kind '" + AccountRules.Clip(kind, 32) + "' from '" + AccountRules.Clip(serverId, 32) + "'", nowMs),
                        });
                    return;
                }
                if (!nodeAuditBudget.TryTake(kind, serverId, nowMs))
                    return;
                Commit(new List<Op>
                {
                    AuditOp(AccountRules.Clip(kind, policy.MaxAuditKindChars), characterId, accountId, serverId, AccountRules.Clip(detail, policy.MaxAuditDetailChars), nowMs),
                });
            }
        }

        public List<AuditEntry> ReadAudit(int max, string characterId)
        {
            lock (gate)
            {
                CheckOpen();
                var list = new List<AuditEntry>();
                for (int i = audit.Count - 1; i >= 0 && list.Count < Math.Max(1, max); i--)
                    if (characterId == null || audit[i].CharacterId == characterId)
                        list.Add(audit[i].Clone());
                return list;
            }
        }
    }
}
