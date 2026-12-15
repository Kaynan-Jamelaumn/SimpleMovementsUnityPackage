using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;

namespace GameNet.Persistence
{
    // The hub-only side of the SQL provider: host incarnations, the redirect saga, history, the cluster tables, integrity.
    public sealed partial class SqlCharacterDatabase
    {
        public int GetSchemaVersion()
        {
            return InTransaction(false, () => (int)MetaLong(MetaKeys.SchemaVersion));
        }

        // ================================================================== the database's own facts
        public string ChangeDbInstanceId(string operatorId, long nowMs)
        {
            if (!AccountRules.IsValidOperator(operatorId))
                throw new ArgumentException("An operator must be named.", nameof(operatorId));
            return InTransaction(true, () =>
            {
                string old = MetaText(MetaKeys.DbInstanceId) ?? "";
                string fresh = Ids.New();
                PutMeta(MetaKeys.DbInstanceId, fresh);
                // The documented step after a RESTORE from a backup: whatever was revoked after the backup (a resume token, a session) came back with it, so every resume token is deleted and every account's session
                // generation goes up (a password change and a ban that the backup predates are NOT undone by this: the operator re-applies them).
                Exec("DELETE FROM sm_devices");
                Exec("UPDATE sm_accounts SET session_gen = session_gen + 1");
                InsertAudit(AuditKinds.DbInstanceChanged, null, null, null, "instance id changed by " + AccountRules.Clip(operatorId, 32) + " (was " + AccountRules.Clip(old, 8) + "...)", nowMs);
                return fresh;
            });
        }

        public long GetLastSeenMs()
        {
            return InTransaction(false, () => MetaLong(MetaKeys.LastSeenMs));
        }

        public long TouchLastSeen(long nowMs)
        {
            return InTransaction(true, () =>
            {
                long have = MetaLong(MetaKeys.LastSeenMs);
                if (nowMs > have)
                    PutMeta(MetaKeys.LastSeenMs, nowMs.ToString(CultureInfo.InvariantCulture));
                return have;
            });
        }

        public long GetHubEpoch()
        {
            return InTransaction(false, () => MetaLong(MetaKeys.HubEpoch));
        }

        public long ClaimHubEpoch(long nowMs)
        {
            long epoch = InTransaction(true, () =>
            {
                // one statement increments the number and holds the row until the commit: two hubs claiming at once get two different numbers
                IncrementMeta(MetaKeys.HubEpoch);
                long next = MetaLong(MetaKeys.HubEpoch);
                InsertAudit(AuditKinds.HubEpochClaimed, null, null, null, "hub epoch " + next, nowMs);
                return next;
            });
            lock (gate)
                boundHubEpoch = epoch;
            return epoch;
        }

        public void BindHubEpoch(long epoch)
        {
            lock (gate)
                boundHubEpoch = epoch;
        }

        // ================================================================== hosts
        /// <summary>The calls that return no status throw when another hub holds the database.</summary>
        private void RequireHubEpoch()
        {
            DbStatus? denied = HubEpochRefusal(out string message);
            if (denied.HasValue)
                throw new DbUnavailableException(message);
        }

        public long RegisterHost(string serverId, long nowMs)
        {
            if (string.IsNullOrWhiteSpace(serverId))
                throw new ArgumentException("A server id is needed.", nameof(serverId));
            return InTransaction(true, () =>
            {
                RequireHubEpoch();
                Exec("INSERT INTO sm_hosts (server_id, generation, started_ms, incarnation) VALUES (@s, 1, @t, '') " +
                     "ON CONFLICT (server_id) DO UPDATE SET generation = sm_hosts.generation + 1, started_ms = excluded.started_ms, incarnation = ''",
                    "s", serverId, "t", nowMs);
                long generation = Convert.ToInt64(Scalar("SELECT generation FROM sm_hosts WHERE server_id = @s", "s", serverId), CultureInfo.InvariantCulture);
                InsertAudit(AuditKinds.HostRegistered, null, null, serverId, "generation " + generation, nowMs);
                return generation;
            });
        }

        private HostInfo LoadHost(string serverId)
        {
            using (DbCommand cmd = Command("SELECT server_id, generation, started_ms, incarnation FROM sm_hosts WHERE server_id = @s", "s", serverId ?? ""))
            using (DbDataReader r = cmd.ExecuteReader())
                return r.Read() ? new HostInfo { ServerId = S(r, 0), Generation = L(r, 1), StartedMs = L(r, 2), Incarnation = S(r, 3) } : null;
        }

        public DbResult<HostRegistration> RegisterIncarnation(string serverId, string incarnationId, long claimedGeneration, long nowMs)
        {
            DbResult<HostRegistration> result = InTransaction(true, () =>
            {
                DbStatus? denied = HubEpochRefusal(out string deniedMessage);
                if (denied.HasValue)
                    return DbResult<HostRegistration>.Fail(denied.Value, deniedMessage);
                if (!HostRules.IsValidServerId(serverId))
                    return DbResult<HostRegistration>.Fail(DbStatus.Invalid, "a node needs a server id and an incarnation id, and claims generation 0 or the one it was given");
                // registrations of one server id are serialised (PostgreSQL: an advisory lock on the id; SQLite: the write lock)
                if (pg)
                    Exec("SELECT pg_advisory_xact_lock(hashtext(@s))", "s", "sm_host:" + serverId);
                HostInfo current = LoadHost(serverId);
                DbStatus s = HostRules.Register(current, serverId, incarnationId, claimedGeneration, nowMs, out HostInfo next, out bool resumed, out string message);
                if (s != DbStatus.Ok)
                    return DbResult<HostRegistration>.Fail(s, message);
                if (resumed)
                    return DbResult<HostRegistration>.Ok(new HostRegistration { Generation = next.Generation, Resumed = true });
                Exec("INSERT INTO sm_hosts (server_id, generation, started_ms, incarnation) VALUES (@s, @g, @t, @i) " +
                     "ON CONFLICT (server_id) DO UPDATE SET generation = excluded.generation, started_ms = excluded.started_ms, incarnation = excluded.incarnation",
                    "s", serverId, "g", next.Generation, "t", nowMs, "i", incarnationId);
                InsertAudit(AuditKinds.HostRegistered, null, null, serverId, "generation " + next.Generation + " incarnation " + AccountRules.Clip(incarnationId, 8), nowMs);
                return DbResult<HostRegistration>.Ok(new HostRegistration { Generation = next.Generation, Resumed = false });
            });
            if (result.Status == DbStatus.Fenced)
                NoteHostRefusal(serverId, result.Message, nowMs);
            return result;
        }

        private void NoteHostRefusal(string serverId, string message, long nowMs)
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
                    InsertAudit(AuditKinds.HostIncarnation, null, null, serverId, "refused: " + AccountRules.Clip(message, policy.MaxAuditDetailChars), nowMs);
                    return true;
                });
            }
            catch (DbUnavailableException)
            {
            }
        }

        public long FenceHost(string serverId, long nowMs, string operatorId)
        {
            if (!HostRules.IsValidServerId(serverId) || !AccountRules.IsValidOperator(operatorId))
                throw new ArgumentException("A server id and an operator are needed.");
            return InTransaction(true, () =>
            {
                RequireHubEpoch();
                Exec("INSERT INTO sm_hosts (server_id, generation, started_ms, incarnation) VALUES (@s, 1, @t, '') " +
                     "ON CONFLICT (server_id) DO UPDATE SET generation = sm_hosts.generation + 1, started_ms = excluded.started_ms, incarnation = ''",
                    "s", serverId, "t", nowMs);
                long generation = Convert.ToInt64(Scalar("SELECT generation FROM sm_hosts WHERE server_id = @s", "s", serverId), CultureInfo.InvariantCulture);
                InsertAudit(AuditKinds.HostFenced, null, null, serverId, "generation " + generation + " by " + AccountRules.Clip(operatorId, 32), nowMs);
                return generation;
            });
        }

        public HostInfo GetHost(string serverId)
        {
            return InTransaction(false, () => LoadHost(serverId));
        }

        // ================================================================== the redirect saga
        public DbResult<RedeemGrant> RedeemTransfer(string transferId, string presentedHash, HostRef node, string channelBinding, long nowMs, string nodeIncarnation = "", long connSeq = 0)
        {
            bool replayRefused = false;
            string replayCharacter = "", replayAccount = "";
            DbResult<RedeemGrant> result = InTransaction(true, () =>
            {
                DbStatus? denied = HubEpochRefusal(out string deniedMessage);
                if (denied.HasValue)
                    return DbResult<RedeemGrant>.Fail(denied.Value, deniedMessage);
                CharacterRecord c = string.IsNullOrEmpty(transferId) ? null : LoadHeaderByTransfer(transferId);
                if (c == null)
                    return DbResult<RedeemGrant>.Fail(DbStatus.NotFound, "No such transfer.");
                DbStatus s = CharacterRules.Redeem(c, transferId, presentedHash, node, channelBinding, nodeIncarnation, connSeq, nowMs,
                    out bool replay, out bool refusedReplay, out TransferInfo info, out string message);
                if (s != DbStatus.Ok)
                {
                    if (refusedReplay)
                    {
                        replayRefused = true;
                        replayCharacter = c.Id;
                        replayAccount = c.AccountId;
                    }
                    return DbResult<RedeemGrant>.Fail(s, message);
                }
                if (!replay)
                {
                    StoreHeader(c);
                    InsertAudit(AuditKinds.TransferRedeemed, c.Id, c.AccountId, node.ServerId, "transfer " + transferId + " redeemed", nowMs);
                }
                return DbResult<RedeemGrant>.Ok(new RedeemGrant
                {
                    TransferId = transferId, CharacterId = c.Id, AccountId = c.AccountId, ToServer = info.ToServer, ToGeneration = info.ToGeneration, ToRealm = info.ToRealm,
                    ExpiresMs = info.ExpiresMs, Version = info.Version, State = info.State, Replay = replay,
                });
            });
            if (replayRefused)
            {
                lock (gate)
                {
                    if (!refusalBudget.TryTake(nowMs))
                        return result;
                }
                try
                {
                    InTransaction(true, () =>
                    {
                        InsertAudit(AuditKinds.RedirectReplay, replayCharacter, replayAccount, node != null ? node.ServerId : "", "transfer " + transferId + " presented on another channel", nowMs);
                        return true;
                    });
                }
                catch (DbUnavailableException)
                {
                }
            }
            return result;
        }

        public DbStatus MarkTransferDelivered(string transferId, long nowMs)
        {
            return InTransaction(true, () =>
            {
                CharacterRecord c = string.IsNullOrEmpty(transferId) ? null : LoadHeaderByTransfer(transferId);
                if (c == null)
                    return DbStatus.NotFound;
                DbStatus s = CharacterRules.MarkDelivered(c, transferId, out bool changed, out _);
                if (s == DbStatus.NotFound && c.LastTransfer != null && c.LastTransfer.Id == transferId)
                    return DbStatus.Ok; // it has ended already: nothing to mark
                if (s == DbStatus.Ok && changed)
                    StoreHeader(c);
                return s;
            });
        }

        public TransferInfo GetTransfer(string transferId)
        {
            return InTransaction(false, () =>
            {
                if (string.IsNullOrEmpty(transferId))
                    return null;
                CharacterRecord c = null;
                using (DbCommand cmd = Command("SELECT " + HeaderColumns + " FROM sm_characters WHERE xfer_id = @t", "t", transferId))
                using (DbDataReader r = cmd.ExecuteReader())
                    if (r.Read())
                        c = ReadHeader(r);
                if (c == null)
                    return null;
                return c.Transfer != null && c.Transfer.Id == transferId ? c.Transfer : (c.LastTransfer != null && c.LastTransfer.Id == transferId ? c.LastTransfer : null);
            });
        }

        // ================================================================== history
        private static HistoryEntry ReadHistoryEntry(DbDataReader r) => new HistoryEntry
        {
            CharacterId = S(r, 0), Version = L(r, 1), AtMs = L(r, 2), ServerId = S(r, 3), Epoch = L(r, 4), Reason = S(r, 5), SectionCount = (int)L(r, 6), StoredBytes = (int)L(r, 7),
        };

        public List<HistoryEntry> ListHistory(string characterId, int max)
        {
            return InTransaction(false, () =>
            {
                var list = new List<HistoryEntry>();
                using (DbCommand cmd = Command("SELECT character_id, version, at_ms, server_id, epoch, reason, section_count, " + ByteLength("sections_gz") +
                                               " FROM sm_character_history WHERE character_id = @c ORDER BY version DESC LIMIT @m", "c", characterId ?? "", "m", Math.Max(1, max)))
                using (DbDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(ReadHistoryEntry(r));
                return list;
            });
        }

        public HistorySnapshot GetHistory(string characterId, long version)
        {
            return InTransaction(false, () =>
            {
                HistoryEntry entry = null;
                byte[] gz = null;
                using (DbCommand cmd = Command("SELECT character_id, version, at_ms, server_id, epoch, reason, section_count, " + ByteLength("sections_gz") + ", sections_gz " +
                                               "FROM sm_character_history WHERE character_id = @c AND version = @v", "c", characterId ?? "", "v", version))
                using (DbDataReader r = cmd.ExecuteReader())
                    if (r.Read())
                    {
                        entry = ReadHistoryEntry(r);
                        gz = B(r, 8);
                    }
                if (entry == null || !HistoryCodec.TryDecode(gz, out Dictionary<string, string> sections, out _))
                    return null;
                return new HistorySnapshot { Entry = entry, Sections = sections };
            });
        }

        public DbResult<long> RestoreFromHistory(string characterId, long version, string operatorId, long nowMs)
        {
            if (!AccountRules.IsValidOperator(operatorId))
                return DbResult<long>.Fail(DbStatus.Invalid, "a restore needs the operator's name");
            return InTransaction(true, () =>
            {
                CharacterRecord c = LoadHeader(characterId);
                if (c == null || c.IsDeleted)
                    return DbResult<long>.Fail(DbStatus.NotFound, "No such character.");
                byte[] gz = null;
                using (DbCommand cmd = Command("SELECT sections_gz FROM sm_character_history WHERE character_id = @c AND version = @v", "c", characterId, "v", version))
                using (DbDataReader r = cmd.ExecuteReader())
                    if (r.Read())
                        gz = B(r, 0);
                if (gz == null)
                    return DbResult<long>.Fail(DbStatus.NotFound, "No such history row.");
                if (!HistoryCodec.TryDecode(gz, out Dictionary<string, string> sections, out string error))
                    return DbResult<long>.Fail(DbStatus.Invalid, error);
                var gens = new Gens(this);
                DbStatus s = CharacterRules.CheckRestore(c, nowMs, gens.Of, out string message);
                if (s != DbStatus.Ok)
                    return DbResult<long>.Fail(s, message);
                CharacterRules.CommitRestore(c, "restore:" + AccountRules.Clip(operatorId, 24) + ":v" + version);
                StoreHeader(c);
                Exec("DELETE FROM sm_character_sections WHERE character_id = @c", "c", characterId);
                foreach (KeyValuePair<string, string> kv in sections)
                    Exec("INSERT INTO sm_character_sections (character_id, name, data, version) VALUES (@c, @n, @d, @v)", "c", characterId, "n", kv.Key, "d", kv.Value, "v", c.Version);
                AddHistory(c, sections, HistoryReasons.Restore, "", nowMs);
                InsertAudit(AuditKinds.CharacterRestored, characterId, c.AccountId, null, $"restored to v{version} as v{c.Version} by {AccountRules.Clip(operatorId, 32)}", nowMs);
                return DbResult<long>.Ok(c.Version);
            });
        }

        public BatchResult PruneHistory(long olderThanMs, long nowMs, int maxBatch, int keepNewestPerCharacter)
        {
            if (olderThanMs < 0)
                return new BatchResult();
            return InTransaction(true, () =>
            {
                int limit = Batch(maxBatch);
                int keep = Math.Max(0, keepNewestPerCharacter);
                // rows older than the cutoff that are not among the newest `keep` of their character
                string older = "SELECT h.character_id, h.version FROM sm_character_history h WHERE h.at_ms < @c AND " +
                               "(SELECT COUNT(*) FROM sm_character_history n WHERE n.character_id = h.character_id AND n.version > h.version) >= @k " +
                               "ORDER BY h.character_id, h.version LIMIT @n";
                var victims = new List<KeyValuePair<string, long>>();
                using (DbCommand cmd = Command(older, "c", nowMs - olderThanMs, "k", keep, "n", limit + 1))
                using (DbDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                        victims.Add(new KeyValuePair<string, long>(S(r, 0), L(r, 1)));
                int take = Math.Min(victims.Count, limit);
                for (int i = 0; i < take; i++)
                    Exec("DELETE FROM sm_character_history WHERE character_id = @c AND version = @v", "c", victims[i].Key, "v", victims[i].Value);
                return new BatchResult(take, victims.Count > take);
            });
        }

        public BatchResult SnapshotHistory(long nowMs, long minAgeMs, int maxBatch)
        {
            return InTransaction(true, () =>
            {
                int limit = Math.Min(Batch(maxBatch), 500);
                // characters with no history at all, or changed since their newest row, which is old enough
                var due = new List<string>();
                using (DbCommand cmd = Command(
                    "SELECT c.id FROM sm_characters c WHERE c.deleted_ms = 0 AND (" +
                    "NOT EXISTS (SELECT 1 FROM sm_character_history h WHERE h.character_id = c.id) OR " +
                    "((SELECT MAX(h.version) FROM sm_character_history h WHERE h.character_id = c.id) < c.version AND " +
                    "(SELECT MAX(h.at_ms) FROM sm_character_history h WHERE h.character_id = c.id) <= @cut)) ORDER BY c.id LIMIT @n", "cut", nowMs - minAgeMs, "n", limit + 1))
                using (DbDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                        due.Add(S(r, 0));
                int take = Math.Min(due.Count, limit);
                for (int i = 0; i < take; i++)
                {
                    // one snapshot of the data for the whole transaction (repeatable read): a save that commits between the header and the sections is not seen, so the image is the state AT the version
                    // it is labelled with. (A row lock would make the save wait for this transaction, and a save must never wait for housekeeping.)
                    CharacterRecord c = LoadHeaderNoLock(due[i]);
                    if (c == null || c.IsDeleted)
                        continue;
                    AddHistory(c, PostImage(c.Id, null), HistoryReasons.Daily, c.Lease != null && c.Lease.Host != null ? c.Lease.Host.ServerId : "", nowMs);
                }
                return new BatchResult(take, due.Count > take);
            }, true);
        }

        // ================================================================== cluster tables
        public DbStatus PutNode(NodeRecord node, long nowMs)
        {
            if (node == null || string.IsNullOrWhiteSpace(node.NodeId) || node.NodeId.Length > 64 || (node.Role ?? "").Length > 32 || (node.AdvertiseHost ?? "").Length > 255 ||
                node.AdvertisePort < 0 || node.AdvertisePort > 65535)
                return DbStatus.Invalid;
            return InTransaction(true, () =>
            {
                Exec("INSERT INTO sm_nodes (node_id, role, serial, advertise_host, advertise_port, secret_version, revoked) VALUES (@n, @r, @s, @h, @p, @v, @x) " +
                     "ON CONFLICT (node_id) DO UPDATE SET role = excluded.role, serial = excluded.serial, advertise_host = excluded.advertise_host, " +
                     "advertise_port = excluded.advertise_port, secret_version = excluded.secret_version, revoked = excluded.revoked",
                    "n", node.NodeId, "r", node.Role ?? "", "s", node.Serial, "h", node.AdvertiseHost ?? "", "p", node.AdvertisePort, "v", node.SecretVersion, "x", node.Revoked);
                return DbStatus.Ok;
            });
        }

        private static NodeRecord ReadNode(DbDataReader r) => new NodeRecord
        {
            NodeId = S(r, 0), Role = S(r, 1), Serial = L(r, 2), AdvertiseHost = S(r, 3), AdvertisePort = (int)L(r, 4), SecretVersion = L(r, 5), Revoked = L(r, 6) != 0,
        };

        private const string NodeColumns = "node_id, role, serial, advertise_host, advertise_port, secret_version, revoked";

        public NodeRecord GetNode(string nodeId)
        {
            return InTransaction(false, () =>
            {
                using (DbCommand cmd = Command("SELECT " + NodeColumns + " FROM sm_nodes WHERE node_id = @n", "n", nodeId ?? ""))
                using (DbDataReader r = cmd.ExecuteReader())
                    return r.Read() ? ReadNode(r) : null;
            });
        }

        public List<NodeRecord> ListNodes()
        {
            return InTransaction(false, () =>
            {
                var list = new List<NodeRecord>();
                using (DbCommand cmd = Command("SELECT " + NodeColumns + " FROM sm_nodes ORDER BY node_id"))
                using (DbDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(ReadNode(r));
                return list;
            });
        }

        public DbStatus SetNodeRevoked(string nodeId, bool revoked, long nowMs)
        {
            return InTransaction(true, () =>
            {
                object have = Scalar("SELECT revoked FROM sm_nodes WHERE node_id = @n", "n", nodeId ?? "");
                if (have == null || have is DBNull)
                    return DbStatus.NotFound;
                if ((Convert.ToInt64(have, CultureInfo.InvariantCulture) != 0) == revoked)
                    return DbStatus.Ok;
                Exec("UPDATE sm_nodes SET revoked = @x WHERE node_id = @n", "x", revoked, "n", nodeId);
                InsertAudit(AuditKinds.NodeRevoked, null, null, nodeId, revoked ? "revoked" : "restored", nowMs);
                return DbStatus.Ok;
            });
        }

        public DbStatus PutRun(RunRecord run, long nowMs)
        {
            if (run == null || string.IsNullOrWhiteSpace(run.RunId) || run.RunId.Length > 80 || (run.HostId ?? "").Length > 64 || (run.Members ?? "").Length > 4096 || run.Attempts < 0)
                return DbStatus.Invalid;
            return InTransaction(true, () =>
            {
                Exec("INSERT INTO sm_runs (run_id, host_id, host_generation, state, members, created_ms, expires_ms, attempts) VALUES (@r, @h, @g, @s, @m, @c, @e, @a) " +
                     "ON CONFLICT (run_id) DO UPDATE SET host_id = excluded.host_id, host_generation = excluded.host_generation, state = excluded.state, members = excluded.members, " +
                     "created_ms = excluded.created_ms, expires_ms = excluded.expires_ms, attempts = excluded.attempts",
                    "r", run.RunId, "h", run.HostId ?? "", "g", run.HostGeneration, "s", (int)run.State, "m", run.Members ?? "", "c", run.CreatedMs, "e", run.ExpiresMs, "a", run.Attempts);
                return DbStatus.Ok;
            });
        }

        private const string RunColumns = "run_id, host_id, host_generation, state, members, created_ms, expires_ms, attempts";

        private static RunRecord ReadRun(DbDataReader r) => new RunRecord
        {
            RunId = S(r, 0), HostId = S(r, 1), HostGeneration = L(r, 2), State = (RunState)(int)L(r, 3), Members = S(r, 4), CreatedMs = L(r, 5), ExpiresMs = L(r, 6), Attempts = (int)L(r, 7),
        };

        public RunRecord GetRun(string runId)
        {
            return InTransaction(false, () =>
            {
                using (DbCommand cmd = Command("SELECT " + RunColumns + " FROM sm_runs WHERE run_id = @r", "r", runId ?? ""))
                using (DbDataReader r = cmd.ExecuteReader())
                    return r.Read() ? ReadRun(r) : null;
            });
        }

        public List<RunRecord> ListRuns(RunState? state)
        {
            return InTransaction(false, () =>
            {
                var list = new List<RunRecord>();
                string sql = "SELECT " + RunColumns + " FROM sm_runs " + (state.HasValue ? "WHERE state = @s " : "") + "ORDER BY created_ms, run_id";
                using (DbCommand cmd = state.HasValue ? Command(sql, "s", (int)state.Value) : Command(sql))
                using (DbDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(ReadRun(r));
                return list;
            });
        }

        public DbStatus DeleteRun(string runId)
        {
            return InTransaction(true, () => Exec("DELETE FROM sm_runs WHERE run_id = @r", "r", runId ?? "") > 0 ? DbStatus.Ok : DbStatus.NotFound);
        }

        public BatchResult PruneRuns(long olderThanMs, long nowMs, int maxBatch)
        {
            if (olderThanMs < 0)
                return new BatchResult();
            return InTransaction(true, () =>
            {
                int limit = Batch(maxBatch);
                int deleted = Exec("DELETE FROM sm_runs WHERE run_id IN (SELECT run_id FROM sm_runs WHERE state = @s AND expires_ms < @c ORDER BY expires_ms, run_id LIMIT @n)",
                    "s", (int)RunState.Closed, "c", nowMs - olderThanMs, "n", limit);
                bool more = deleted >= limit && Scalar("SELECT 1 FROM sm_runs WHERE state = @s AND expires_ms < @c LIMIT 1", "s", (int)RunState.Closed, "c", nowMs - olderThanMs) != null;
                return new BatchResult(deleted, more);
            });
        }

        // ================================================================== integrity
        public IntegrityReport CheckIntegrity()
        {
            return InTransaction(false, () =>
            {
                int version = (int)MetaLong(MetaKeys.SchemaVersion);
                if (version != SchemaVersions.Current)
                {
                    // a Stage 1 database (or one of a newer build) has other columns: a look says what it is and reads nothing more
                    var report = new IntegrityReport();
                    report.Issue($"the schema version is {version}, this build works with {SchemaVersions.Current}");
                    return report;
                }
                return IntegrityChecker.Check(GatherIntegrityData());
            });
        }

        private IntegrityData GatherIntegrityData()
        {
            var d = new IntegrityData
            {
                SchemaVersion = (int)MetaLong(MetaKeys.SchemaVersion),
                DbInstanceId = MetaText(MetaKeys.DbInstanceId) ?? "",
                NameKeyAlgorithm = MetaText(MetaKeys.NameKeyAlgo) ?? "",
            };
            using (DbCommand cmd = Command("SELECT " + AccountColumns + " FROM sm_accounts"))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    d.Accounts.Add(ReadAccount(r));
            using (DbCommand cmd = Command("SELECT " + HeaderColumns + " FROM sm_characters"))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    d.Characters.Add(ReadHeader(r));
            using (DbCommand cmd = Command("SELECT character_id, COUNT(*) FROM sm_character_sections GROUP BY character_id"))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                {
                    d.CharacterIdsWithSections.Add(S(r, 0));
                    d.SectionRows += L(r, 1);
                }
            using (DbCommand cmd = Command("SELECT character_id, MAX(version), COUNT(*) FROM sm_character_history GROUP BY character_id"))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                {
                    d.HistoryMaxVersion[S(r, 0)] = L(r, 1);
                    d.HistoryRows += L(r, 2);
                }
            using (DbCommand cmd = Command("SELECT account_id FROM sm_devices"))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    d.DeviceAccountIds.Add(S(r, 0));
            using (DbCommand cmd = Command("SELECT server_id, generation FROM sm_hosts"))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    d.HostGenerations[S(r, 0)] = L(r, 1);
            d.Oversize.AddRange(FindOversize(policy.Sections));
            d.AuditRows = Count("SELECT COUNT(*) FROM sm_audit");
            d.Nodes = Count("SELECT COUNT(*) FROM sm_nodes");
            d.Runs = Count("SELECT COUNT(*) FROM sm_runs");
            return d;
        }
    }
}
