using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    // The hub-only side of the local-file provider: host incarnations, the redirect saga, history, the cluster tables, integrity.
    public sealed partial class LocalFileDatabase
    {
        public int GetSchemaVersion()
        {
            lock (gate)
            {
                CheckOpen();
                return legacyReadOnly ? SchemaVersions.Stage1 : (int)MetaLong(MetaKeys.SchemaVersion);
            }
        }

        // ================================================================== the database's own facts
        public string ChangeDbInstanceId(string operatorId, long nowMs)
        {
            if (!AccountRules.IsValidOperator(operatorId))
                throw new ArgumentException("An operator must be named.", nameof(operatorId));
            lock (gate)
            {
                CheckOpen();
                string old = meta.TryGetValue(MetaKeys.DbInstanceId, out string v) ? v : "";
                string fresh = Ids.New();
                var ops = new List<Op>
                {
                    new PutMetaOp { Key = MetaKeys.DbInstanceId, Value = fresh },
                    AuditOp(AuditKinds.DbInstanceChanged, null, null, null, "instance id changed by " + AccountRules.Clip(operatorId, 32) + " (was " + AccountRules.Clip(old, 8) + "...)", nowMs),
                };
                // The documented step after a RESTORE from a backup: whatever was revoked after the backup (a resume token, a session) came back with it, so every resume token is deleted and every account's session
                // generation goes up (a password change and a ban that the backup predates are NOT undone by this: the operator re-applies them).
                foreach (string tokenHash in new List<string>(devices.Keys))
                    ops.Add(new DelDeviceOp { TokenHash = tokenHash });
                foreach (AccountRecord account in accounts.Values)
                {
                    AccountRecord bumped = account.Clone();
                    bumped.SessionGen++;
                    ops.Add(new PutAccountOp { Account = bumped });
                }
                Commit(ops);
                return fresh;
            }
        }

        public long GetLastSeenMs()
        {
            lock (gate)
            {
                CheckOpen();
                return MetaLong(MetaKeys.LastSeenMs);
            }
        }

        public long TouchLastSeen(long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                long have = MetaLong(MetaKeys.LastSeenMs);
                if (nowMs > have)
                    Commit(new List<Op> { new PutMetaOp { Key = MetaKeys.LastSeenMs, Value = nowMs.ToString(System.Globalization.CultureInfo.InvariantCulture) } });
                return have;
            }
        }

        public long GetHubEpoch()
        {
            lock (gate)
            {
                CheckOpen();
                return MetaLong(MetaKeys.HubEpoch);
            }
        }

        public long ClaimHubEpoch(long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                long epoch = MetaLong(MetaKeys.HubEpoch) + 1;
                Commit(new List<Op>
                {
                    new PutMetaOp { Key = MetaKeys.HubEpoch, Value = epoch.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                    AuditOp(AuditKinds.HubEpochClaimed, null, null, null, "hub epoch " + epoch, nowMs),
                });
                boundHubEpoch = epoch;
                return epoch;
            }
        }

        public void BindHubEpoch(long epoch)
        {
            lock (gate)
            {
                CheckOpen();
                boundHubEpoch = epoch;
            }
        }

        // ================================================================== hosts
        public long RegisterHost(string serverId, long nowMs)
        {
            if (string.IsNullOrWhiteSpace(serverId))
                throw new ArgumentException("A server id is needed.", nameof(serverId));
            lock (gate)
            {
                CheckOpen();
                RequireHubEpoch();
                long generation = Generation(serverId) + 1;
                var ops = new List<Op>
                {
                    new PutHostOp { Host = new HostInfo { ServerId = serverId, Generation = generation, StartedMs = nowMs, Incarnation = "" } },
                    AuditOp(AuditKinds.HostRegistered, null, null, serverId, "generation " + generation, nowMs),
                };
                Commit(ops);
                return generation;
            }
        }

        /// <summary>The calls that return no status throw when another hub holds the database.</summary>
        private void RequireHubEpoch()
        {
            DbStatus? denied = HubEpochRefusal(out string message);
            if (denied.HasValue)
                throw new DbUnavailableException(message);
        }

        public DbResult<HostRegistration> RegisterIncarnation(string serverId, string incarnationId, long claimedGeneration, long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                DbStatus? denied = HubEpochRefusal(out string deniedMessage);
                if (denied.HasValue)
                    return DbResult<HostRegistration>.Fail(denied.Value, deniedMessage);
                hosts.TryGetValue(serverId ?? "", out HostInfo current);
                DbStatus s = HostRules.Register(current, serverId, incarnationId, claimedGeneration, nowMs, out HostInfo next, out bool resumed, out string message);
                if (s != DbStatus.Ok)
                {
                    if (s == DbStatus.Fenced && refusalBudget.TryTake(nowMs))
                        Commit(new List<Op> { AuditOp(AuditKinds.HostIncarnation, null, null, serverId, "refused: " + AccountRules.Clip(message, policy.MaxAuditDetailChars), nowMs) });
                    return DbResult<HostRegistration>.Fail(s, message);
                }
                if (resumed)
                    return DbResult<HostRegistration>.Ok(new HostRegistration { Generation = next.Generation, Resumed = true });
                Commit(new List<Op>
                {
                    new PutHostOp { Host = next },
                    AuditOp(AuditKinds.HostRegistered, null, null, serverId, "generation " + next.Generation + " incarnation " + AccountRules.Clip(incarnationId, 8), nowMs),
                });
                return DbResult<HostRegistration>.Ok(new HostRegistration { Generation = next.Generation, Resumed = false });
            }
        }

        public long FenceHost(string serverId, long nowMs, string operatorId)
        {
            if (!HostRules.IsValidServerId(serverId) || !AccountRules.IsValidOperator(operatorId))
                throw new ArgumentException("A server id and an operator are needed.");
            lock (gate)
            {
                CheckOpen();
                RequireHubEpoch();
                long generation = Generation(serverId) + 1;
                Commit(new List<Op>
                {
                    new PutHostOp { Host = new HostInfo { ServerId = serverId, Generation = generation, StartedMs = nowMs, Incarnation = "" } },
                    AuditOp(AuditKinds.HostFenced, null, null, serverId, "generation " + generation + " by " + AccountRules.Clip(operatorId, 32), nowMs),
                });
                return generation;
            }
        }

        public HostInfo GetHost(string serverId)
        {
            lock (gate)
            {
                CheckOpen();
                return serverId != null && hosts.TryGetValue(serverId, out HostInfo h) ? new HostInfo { ServerId = h.ServerId, Generation = h.Generation, Incarnation = h.Incarnation, StartedMs = h.StartedMs } : null;
            }
        }

        // ================================================================== the redirect saga
        public DbResult<RedeemGrant> RedeemTransfer(string transferId, string presentedHash, HostRef node, string channelBinding, long nowMs, string nodeIncarnation = "", long connSeq = 0)
        {
            lock (gate)
            {
                CheckOpen();
                DbStatus? denied = HubEpochRefusal(out string deniedMessage);
                if (denied.HasValue)
                    return DbResult<RedeemGrant>.Fail(denied.Value, deniedMessage);
                if (string.IsNullOrEmpty(transferId) || !transferIndex.TryGetValue(transferId, out string characterId) || !characters.TryGetValue(characterId, out CharacterRecord live))
                    return DbResult<RedeemGrant>.Fail(DbStatus.NotFound, "No such transfer.");
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.Redeem(working, transferId, presentedHash, node, channelBinding, nodeIncarnation, connSeq, nowMs,
                    out bool replay, out bool refusedReplay, out TransferInfo info, out string message);
                if (s != DbStatus.Ok)
                {
                    if (refusedReplay && refusalBudget.TryTake(nowMs))
                        Commit(new List<Op> { AuditOp(AuditKinds.RedirectReplay, characterId, live.AccountId, node != null ? node.ServerId : "", "transfer " + transferId + " presented on another channel", nowMs) });
                    return DbResult<RedeemGrant>.Fail(s, message);
                }
                if (!replay)
                    Commit(new List<Op>
                    {
                        new PutCharOp { Header = working },
                        AuditOp(AuditKinds.TransferRedeemed, characterId, working.AccountId, node.ServerId, "transfer " + transferId + " redeemed", nowMs),
                    });
                return DbResult<RedeemGrant>.Ok(new RedeemGrant
                {
                    TransferId = transferId, CharacterId = characterId, AccountId = working.AccountId, ToServer = info.ToServer, ToGeneration = info.ToGeneration, ToRealm = info.ToRealm,
                    ExpiresMs = info.ExpiresMs, Version = info.Version, State = info.State, Replay = replay,
                });
            }
        }

        public DbStatus MarkTransferDelivered(string transferId, long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                if (string.IsNullOrEmpty(transferId) || !transferIndex.TryGetValue(transferId, out string characterId) || !characters.TryGetValue(characterId, out CharacterRecord live))
                    return DbStatus.NotFound;
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.MarkDelivered(working, transferId, out bool changed, out _);
                if (s == DbStatus.NotFound && working.LastTransfer != null && working.LastTransfer.Id == transferId)
                    return DbStatus.Ok; // it has ended already: nothing to mark
                if (s == DbStatus.Ok && changed)
                    Commit(new List<Op> { new PutCharOp { Header = working } });
                return s;
            }
        }

        public TransferInfo GetTransfer(string transferId)
        {
            lock (gate)
            {
                CheckOpen();
                if (string.IsNullOrEmpty(transferId) || !transferIndex.TryGetValue(transferId, out string characterId) || !characters.TryGetValue(characterId, out CharacterRecord c))
                    return null;
                if (c.Transfer != null && c.Transfer.Id == transferId)
                    return c.Transfer.Clone();
                if (c.LastTransfer != null && c.LastTransfer.Id == transferId)
                    return c.LastTransfer.Clone();
                return null;
            }
        }

        // ================================================================== history
        public List<HistoryEntry> ListHistory(string characterId, int max)
        {
            lock (gate)
            {
                CheckOpen();
                var list = new List<HistoryEntry>();
                if (characterId == null || !history.TryGetValue(characterId, out SortedList<long, HistoryRow> rows))
                    return list;
                for (int i = rows.Count - 1; i >= 0 && list.Count < Math.Max(1, max); i--)
                    list.Add(ToEntry(rows.Values[i]));
                return list;
            }
        }

        private static HistoryEntry ToEntry(HistoryRow r) => new HistoryEntry
        {
            CharacterId = r.CharacterId, Version = r.Version, AtMs = r.AtMs, ServerId = r.ServerId, Epoch = r.Epoch, Reason = r.Reason, SectionCount = r.SectionCount, StoredBytes = r.Gz.Length,
        };

        public HistorySnapshot GetHistory(string characterId, long version)
        {
            lock (gate)
            {
                CheckOpen();
                if (characterId == null || !history.TryGetValue(characterId, out SortedList<long, HistoryRow> rows) || !rows.TryGetValue(version, out HistoryRow row))
                    return null;
                if (!HistoryCodec.TryDecode(row.Gz, out Dictionary<string, string> sections, out _))
                    return null;
                return new HistorySnapshot { Entry = ToEntry(row), Sections = sections };
            }
        }

        public DbResult<long> RestoreFromHistory(string characterId, long version, string operatorId, long nowMs)
        {
            if (!AccountRules.IsValidOperator(operatorId))
                return DbResult<long>.Fail(DbStatus.Invalid, "a restore needs the operator's name");
            lock (gate)
            {
                CheckOpen();
                if (characterId == null || !characters.TryGetValue(characterId, out CharacterRecord live) || live.IsDeleted)
                    return DbResult<long>.Fail(DbStatus.NotFound, "No such character.");
                if (!history.TryGetValue(characterId, out SortedList<long, HistoryRow> rows) || !rows.TryGetValue(version, out HistoryRow row))
                    return DbResult<long>.Fail(DbStatus.NotFound, "No such history row.");
                if (!HistoryCodec.TryDecode(row.Gz, out Dictionary<string, string> sections, out string error))
                    return DbResult<long>.Fail(DbStatus.Invalid, error);
                CharacterRecord working = live.CloneHeader();
                DbStatus s = CharacterRules.CheckRestore(working, nowMs, Generation, out string message);
                if (s != DbStatus.Ok)
                    return DbResult<long>.Fail(s, message);
                CharacterRules.CommitRestore(working, "restore:" + AccountRules.Clip(operatorId, 24) + ":v" + version);
                var ops = new List<Op> { new PutCharOp { Header = working } };
                foreach (string name in live.Sections.Keys)
                    if (!sections.ContainsKey(name))
                        ops.Add(new DelSectionOp { CharacterId = characterId, Name = name });
                foreach (KeyValuePair<string, string> kv in sections)
                    ops.Add(new PutSectionOp { CharacterId = characterId, Section = new SectionData { Name = kv.Key, Data = kv.Value, Version = working.Version } });
                AddHistory(ops, working, sections, HistoryReasons.Restore, "", nowMs);
                ops.Add(AuditOp(AuditKinds.CharacterRestored, characterId, working.AccountId, null, $"restored to v{version} as v{working.Version} by {AccountRules.Clip(operatorId, 32)}", nowMs));
                Commit(ops);
                return DbResult<long>.Ok(working.Version);
            }
        }

        public BatchResult PruneHistory(long olderThanMs, long nowMs, int maxBatch, int keepNewestPerCharacter)
        {
            if (olderThanMs < 0)
                return new BatchResult();
            lock (gate)
            {
                CheckOpen();
                long cutoff = nowMs - olderThanMs;
                int limit = Batch(maxBatch);
                int keep = Math.Max(0, keepNewestPerCharacter);
                var ops = new List<Op>();
                bool more = false;
                var ids = new List<string>(history.Keys);
                ids.Sort(StringComparer.Ordinal);
                foreach (string id in ids)
                {
                    SortedList<long, HistoryRow> rows = history[id];
                    for (int i = 0; i < rows.Count - keep; i++)
                        if (rows.Values[i].AtMs < cutoff)
                        {
                            if (ops.Count == limit)
                            {
                                more = true;
                                break;
                            }
                            ops.Add(new DelHistoryOp { CharacterId = id, Version = rows.Keys[i] });
                        }
                    if (more)
                        break;
                }
                if (ops.Count == 0)
                    return new BatchResult();
                int n = ops.Count;
                Commit(ops);
                return new BatchResult(n, more);
            }
        }

        public BatchResult SnapshotHistory(long nowMs, long minAgeMs, int maxBatch)
        {
            lock (gate)
            {
                CheckOpen();
                int limit = Math.Min(Batch(maxBatch), 500);
                var ids = new List<string>(characters.Keys);
                ids.Sort(StringComparer.Ordinal);
                var ops = new List<Op>();
                int written = 0;
                bool more = false;
                foreach (string id in ids)
                {
                    CharacterRecord c = characters[id];
                    if (c.IsDeleted)
                        continue;
                    history.TryGetValue(id, out SortedList<long, HistoryRow> rows);
                    HistoryRow latest = rows != null && rows.Count > 0 ? rows.Values[rows.Count - 1] : null;
                    bool due = latest == null || (latest.Version < c.Version && nowMs - latest.AtMs >= minAgeMs);
                    if (!due)
                        continue;
                    if (written == limit)
                    {
                        more = true;
                        break;
                    }
                    AddHistory(ops, c, PostImage(c, null), HistoryReasons.Daily, c.Lease != null && c.Lease.Host != null ? c.Lease.Host.ServerId : "", nowMs);
                    written++;
                }
                if (written == 0)
                    return new BatchResult();
                Commit(ops);
                return new BatchResult(written, more);
            }
        }

        // ================================================================== cluster tables
        public DbStatus PutNode(NodeRecord node, long nowMs)
        {
            if (node == null || string.IsNullOrWhiteSpace(node.NodeId) || node.NodeId.Length > 64 || (node.Role ?? "").Length > 32 || (node.AdvertiseHost ?? "").Length > 255 ||
                node.AdvertisePort < 0 || node.AdvertisePort > 65535)
                return DbStatus.Invalid;
            lock (gate)
            {
                CheckOpen();
                NodeRecord copy = node.Clone();
                copy.Role = copy.Role ?? "";
                copy.AdvertiseHost = copy.AdvertiseHost ?? "";
                Commit(new List<Op> { new PutNodeOp { Node = copy } });
                return DbStatus.Ok;
            }
        }

        public NodeRecord GetNode(string nodeId)
        {
            lock (gate)
            {
                CheckOpen();
                return nodeId != null && nodes.TryGetValue(nodeId, out NodeRecord n) ? n.Clone() : null;
            }
        }

        public List<NodeRecord> ListNodes()
        {
            lock (gate)
            {
                CheckOpen();
                var list = new List<NodeRecord>();
                foreach (NodeRecord n in nodes.Values)
                    list.Add(n.Clone());
                list.Sort((a, b) => string.CompareOrdinal(a.NodeId, b.NodeId));
                return list;
            }
        }

        public DbStatus SetNodeRevoked(string nodeId, bool revoked, long nowMs)
        {
            lock (gate)
            {
                CheckOpen();
                if (nodeId == null || !nodes.TryGetValue(nodeId, out NodeRecord n))
                    return DbStatus.NotFound;
                if (n.Revoked == revoked)
                    return DbStatus.Ok;
                NodeRecord copy = n.Clone();
                copy.Revoked = revoked;
                Commit(new List<Op> { new PutNodeOp { Node = copy }, AuditOp(AuditKinds.NodeRevoked, null, null, nodeId, revoked ? "revoked" : "restored", nowMs) });
                return DbStatus.Ok;
            }
        }

        public DbStatus PutRun(RunRecord run, long nowMs)
        {
            if (run == null || string.IsNullOrWhiteSpace(run.RunId) || run.RunId.Length > 80 || (run.HostId ?? "").Length > 64 || (run.Members ?? "").Length > 4096 || run.Attempts < 0)
                return DbStatus.Invalid;
            lock (gate)
            {
                CheckOpen();
                RunRecord copy = run.Clone();
                copy.HostId = copy.HostId ?? "";
                copy.Members = copy.Members ?? "";
                Commit(new List<Op> { new PutRunOp { Run = copy } });
                return DbStatus.Ok;
            }
        }

        public RunRecord GetRun(string runId)
        {
            lock (gate)
            {
                CheckOpen();
                return runId != null && runs.TryGetValue(runId, out RunRecord r) ? r.Clone() : null;
            }
        }

        public List<RunRecord> ListRuns(RunState? state)
        {
            lock (gate)
            {
                CheckOpen();
                var list = new List<RunRecord>();
                foreach (RunRecord r in runs.Values)
                    if (!state.HasValue || r.State == state.Value)
                        list.Add(r.Clone());
                list.Sort((a, b) => a.CreatedMs != b.CreatedMs ? a.CreatedMs.CompareTo(b.CreatedMs) : string.CompareOrdinal(a.RunId, b.RunId));
                return list;
            }
        }

        public DbStatus DeleteRun(string runId)
        {
            lock (gate)
            {
                CheckOpen();
                if (runId == null || !runs.ContainsKey(runId))
                    return DbStatus.NotFound;
                Commit(new List<Op> { new DelRunOp { RunId = runId } });
                return DbStatus.Ok;
            }
        }

        public BatchResult PruneRuns(long olderThanMs, long nowMs, int maxBatch)
        {
            if (olderThanMs < 0)
                return new BatchResult();
            lock (gate)
            {
                CheckOpen();
                long cutoff = nowMs - olderThanMs;
                var due = new List<RunRecord>();
                foreach (RunRecord r in runs.Values)
                    if (r.State == RunState.Closed && r.ExpiresMs < cutoff)
                        due.Add(r);
                due.Sort((a, b) => a.ExpiresMs != b.ExpiresMs ? a.ExpiresMs.CompareTo(b.ExpiresMs) : string.CompareOrdinal(a.RunId, b.RunId));
                int take = Math.Min(due.Count, Batch(maxBatch));
                if (take == 0)
                    return new BatchResult();
                var ops = new List<Op>(take);
                for (int i = 0; i < take; i++)
                    ops.Add(new DelRunOp { RunId = due[i].RunId });
                Commit(ops);
                return new BatchResult(take, due.Count > take);
            }
        }

        // ================================================================== integrity
        public IntegrityReport CheckIntegrity()
        {
            lock (gate)
            {
                CheckOpen();
                IntegrityData d = GatherIntegrityData();
                return IntegrityChecker.Check(d);
            }
        }

        private IntegrityData GatherIntegrityData()
        {
            var d = new IntegrityData
            {
                SchemaVersion = legacyReadOnly ? SchemaVersions.Stage1 : (int)MetaLong(MetaKeys.SchemaVersion),
                DbInstanceId = meta.TryGetValue(MetaKeys.DbInstanceId, out string id) ? id : "",
                NameKeyAlgorithm = meta.TryGetValue(MetaKeys.NameKeyAlgo, out string algo) ? algo : "",
                AuditRows = audit.Count,
                Nodes = nodes.Count,
                Runs = runs.Count,
            };
            foreach (AccountRecord a in accounts.Values)
                d.Accounts.Add(a.Clone());
            foreach (CharacterRecord c in characters.Values)
            {
                d.Characters.Add(c.CloneHeader());
                if (c.Sections.Count > 0)
                    d.CharacterIdsWithSections.Add(c.Id);
                d.SectionRows += c.Sections.Count;
                string over = OversizeScan.Describe(policy.Sections, SectionBytes(c));
                if (over != null)
                    d.Oversize.Add(new KeyValuePair<string, string>(c.Id, over));
            }
            foreach (KeyValuePair<string, SortedList<long, HistoryRow>> kv in history)
            {
                d.HistoryMaxVersion[kv.Key] = kv.Value.Count > 0 ? kv.Value.Keys[kv.Value.Count - 1] : 0;
                d.HistoryRows += kv.Value.Count;
            }
            foreach (DeviceRow row in devices.Values)
                d.DeviceAccountIds.Add(row.AccountId);
            foreach (KeyValuePair<string, HostInfo> kv in hosts)
                d.HostGenerations[kv.Key] = kv.Value.Generation;
            return d;
        }
    }
}
