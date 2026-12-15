using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GameNet.Persistence
{
    // The migration of a Stage 1 folder to schema 2 (see DatabaseMigrator) and the read-only look a server start takes at a folder.
    public sealed partial class LocalFileDatabase
    {
        /// <summary>What the migration did, when this instance migrated its folder when it was opened (null otherwise).</summary>
        internal MigrationReport LastMigration;

        private Func<string, string> NameKeyOf => options.NameKeyFunction ?? NameKeys.ForCharacter;

        /// <summary>
        /// The Stage 1 state has been read into memory. In this order: (1) the backup, verified, in place; (2) the state is transformed in memory; (3) the schema 2 snapshot is written aside and swapped in
        /// (THE commit point: before it the folder is Stage 1, byte for byte, after it schema 2); (4) the caller starts the new log and removes the dead one. A kill at any step leaves a folder that the
        /// next run finishes or finds intact. Nothing in the original folder is written before the backup exists.
        /// </summary>
        private void UpgradeToV2()
        {
            long now = options.MigrationClock != null ? options.MigrationClock() : UnixTime.NowMs();
            var report = new MigrationReport { FromVersion = SchemaVersions.Stage1, ToVersion = SchemaVersions.Current };
            Step("state.loaded");
            CountsForReport(report.Before);
            report.BackupLocation = FolderBackup.Make(folder, now, "v1", Step);
            Note("Backed the Stage 1 folder up to " + report.BackupLocation + ".");
            TransformToV2(now, report);
            Step("state.transformed");
            long next = walGeneration + 1;
            WriteSnapshotFile(next); // steps: snapshot.tmp.written, snapshot.replaced (the commit point)
            walGeneration = next;
            CountsForReport(report.After);
            report.Success = true;
            LastMigration = report;
            Note($"Migrated the database to schema {SchemaVersions.Current}: {report.After["accounts"]} account(s), {report.After["characters"]} character(s)" +
                 (report.NameCollisions.Count > 0 ? $", {report.NameCollisions.Count} name collision(s) to resolve (see the migration report)." : "."));
        }

        private const int MaxOversizeAudit = 1000;

        /// <summary>The algorithm that made the stored character name keys ("" when none is recorded).</summary>
        internal string NameKeyAlgorithmInUse
        {
            get
            {
                lock (gate)
                    return meta.TryGetValue(MetaKeys.NameKeyAlgo, out string algo) ? algo : "";
            }
        }

        /// <summary>
        /// The re-key step for a schema 2 folder whose name keys were made by another algorithm than this build's: the folder is copied first (<c>&lt;folder&gt;.bak-keys-&lt;utc&gt;</c>), the keys are made
        /// again in memory (collisions reported, nobody renamed), and the snapshot with the new keys is swapped in - the commit point, as in the migration to schema 2. Killed before it the folder is as
        /// it was. Returns null when the keys are the current algorithm's already.
        /// </summary>
        internal MigrationReport RekeyNames()
        {
            lock (gate)
            {
                CheckOpen();
                if (options.ReadOnly || legacyReadOnly)
                    throw new DbUnavailableException("The database was opened read-only.");
                string algo = meta.TryGetValue(MetaKeys.NameKeyAlgo, out string have) ? have : "";
                if (algo == NameKeys.AlgorithmId)
                    return null;
                long now = options.MigrationClock != null ? options.MigrationClock() : UnixTime.NowMs();
                var report = new MigrationReport { FromVersion = SchemaVersions.Current, ToVersion = SchemaVersions.Current };
                Step("state.loaded");
                CountsForReport(report.Before);
                if (folder != null)
                    report.BackupLocation = FolderBackup.Make(folder, now, "keys", Step);
                RekeyCharacterNames(report.NameCollisions);
                meta[MetaKeys.NameKeyAlgo] = NameKeys.AlgorithmId;
                ApplyPutAudit(new AuditEntry
                {
                    Id = nextAuditId++, AtMs = now, Kind = AuditKinds.DbMigrated,
                    Detail = $"character name keys '{algo}' -> '{NameKeys.AlgorithmId}'; {characters.Count} character(s), {report.NameCollisions.Count} collision(s)",
                });
                foreach (NameCollision col in report.NameCollisions)
                    ApplyPutAudit(new AuditEntry
                    {
                        Id = nextAuditId++, AtMs = now, Kind = AuditKinds.NameCollision, CharacterId = col.CharacterId,
                        Detail = $"'{col.Name}' collides with '{col.WinnerName}' ({col.WinnerId}); keeps key '{col.KeptKey}'",
                    });
                Step("state.transformed");
                if (folder != null)
                {
                    long next = walGeneration + 1;
                    WriteSnapshotFile(next);   // steps: snapshot.tmp.written, snapshot.replaced (the commit point)
                    try { if (wal != null) wal.Dispose(); } catch (Exception) { }
                    string old = WalPath(walGeneration);
                    walGeneration = next;
                    wal = null;
                    try
                    {
                        OpenWal();
                    }
                    catch (Exception e)
                    {
                        failed = true;
                        throw new DbUnavailableException("The database could not create its next log after the re-key: " + e.Message, e, false);
                    }
                    try { File.Delete(old); } catch (Exception) { }
                }
                CountsForReport(report.After);
                report.Success = true;
                Note($"Made the character name keys again ('{algo}' -> '{NameKeys.AlgorithmId}'): {report.NameCollisions.Count} collision(s) to resolve (see the migration report).");
                return report;
            }
        }

        /// <summary>Turns the Stage 1 state in memory into the schema 2 state.</summary>
        private void TransformToV2(long now, MigrationReport report)
        {
            Dictionary<string, long> enteredBy = EnteredFromCharacters();
            foreach (AccountRecord a in accounts.Values)
            {
                // Stage 1 never recorded who played: an account with a leased character, or one that ever logged in, counts as having entered (erasing an account is not undone)
                if (a.FirstEnteredMs == 0)
                {
                    if (enteredBy.TryGetValue(a.Id, out long enteredAt))
                        a.FirstEnteredMs = enteredAt;
                    else if (a.LastLoginMs > 0)
                        a.FirstEnteredMs = a.LastLoginMs;
                }
                if (a.SessionGen < 1)
                    a.SessionGen = 1;
                if (a.Banned && string.IsNullOrEmpty(a.BanId))
                    a.BanId = AccountRules.NewBanId();
            }
            foreach (CharacterRecord c in characters.Values)
            {
                if (c.Transfer != null)
                {
                    c.Transfer.State = TransferState.Begun;
                    c.Transfer.SecretHash = "";
                }
            }
            RekeyCharacterNames(report.NameCollisions);
            meta[MetaKeys.SchemaVersion] = SchemaVersions.Current.ToString();
            meta[MetaKeys.DbInstanceId] = Ids.New();
            meta[MetaKeys.NameKeyAlgo] = NameKeys.AlgorithmId;
            meta[MetaKeys.MigratedFrom] = SchemaVersions.Stage1 + "@" + now;
            var entry = new AuditEntry
            {
                Id = nextAuditId++, AtMs = now, Kind = AuditKinds.DbMigrated, Detail = $"schema {SchemaVersions.Stage1} -> {SchemaVersions.Current}; {characters.Count} character(s), {accounts.Count} account(s)",
            };
            ApplyPutAudit(entry);
            // Stage 1 allowed sections of 2,000,000 characters and no cap on a whole character: say which characters the new caps will not let GROW (they keep every byte)
            foreach (CharacterRecord c in characters.Values)
            {
                string over = OversizeScan.Describe(policy.Sections, SectionBytes(c));
                if (over == null)
                    continue;
                report.Oversize.Add(c.Id + ": " + over);
                if (report.Oversize.Count <= MaxOversizeAudit)
                    ApplyPutAudit(new AuditEntry { Id = nextAuditId++, AtMs = now, Kind = AuditKinds.MigrationOversize, CharacterId = c.Id, AccountId = c.AccountId, Detail = AccountRules.Clip("oversize: " + over, policy.MaxAuditDetailChars) });
            }
            foreach (NameCollision col in report.NameCollisions)
                ApplyPutAudit(new AuditEntry
                {
                    Id = nextAuditId++, AtMs = now, Kind = AuditKinds.NameCollision, CharacterId = col.CharacterId,
                    Detail = $"'{col.Name}' collides with '{col.WinnerName}' ({col.WinnerId}); keeps key '{col.KeptKey}'",
                });
        }

        /// <summary>Recomputes every character's name key (see <see cref="NameKeyPlanner"/>) and rebuilds the index.</summary>
        private void RekeyCharacterNames(List<NameCollision> collisions)
        {
            var entries = new List<NameKeyPlanner.Entry>(characters.Count);
            foreach (CharacterRecord c in characters.Values)
                entries.Add(new NameKeyPlanner.Entry { Id = c.Id, Name = c.Name, OldKey = c.NameKey, CreatedMs = c.CreatedMs, Deleted = c.IsDeleted });
            NameKeyPlanner.Plan plan = NameKeyPlanner.Make(entries, NameKeyOf);
            collisions.AddRange(plan.Collisions);
            foreach (CharacterRecord c in characters.Values)
                c.NameKey = plan.NewKeys[c.Id];
            characterByKey.Clear();
            foreach (CharacterRecord c in characters.Values)
                if (!c.IsDeleted)
                    characterByKey[c.NameKey] = c.Id;
        }

        private void CountsForReport(SortedDictionary<string, long> into)
        {
            long live = 0, deleted = 0, sections = 0, leases = 0, transfers = 0;
            foreach (CharacterRecord c in characters.Values)
            {
                if (c.IsDeleted) deleted++; else live++;
                sections += c.Sections.Count;
                if (c.Lease != null) leases++;
                if (c.Transfer != null) transfers++;
            }
            into["accounts"] = accounts.Count;
            into["characters"] = live;
            into["characters.deleted"] = deleted;
            into["sections"] = sections;
            into["leases"] = leases;
            into["transfers"] = transfers;
            into["audit"] = audit.Count;
            into["hosts"] = hosts.Count;
        }

        internal SortedDictionary<string, long> CountsForReport()
        {
            var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
            lock (gate)
                CountsForReport(counts);
            return counts;
        }

        /// <summary>
        /// Looks at a folder WITHOUT opening it as a database (it reads the headers of the snapshot and the log, nothing else): the schema it holds. What a server start does before it opens anything.
        /// </summary>
        public static MigrationCheck InspectFolder(string folder)
        {
            var check = new MigrationCheck();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                check.State = MigrationState.Fresh;
                check.Message = "there is no database folder yet";
                return check;
            }
            try
            {
                string snapshot = Path.Combine(folder, "snapshot.bin");
                if (File.Exists(snapshot))
                {
                    byte[] head = ReadHead(snapshot, 8);
                    if (head.Length < 8 || BitConverter.ToUInt32(head, 0) != SnapshotMagic)
                    {
                        check.State = MigrationState.Unreadable;
                        check.Message = "'snapshot.bin' is not a database snapshot";
                        return check;
                    }
                    int version = BitConverter.ToInt32(head, 4);
                    check.FoundVersion = version;
                    if (version == SchemaVersions.Stage1)
                    {
                        check.State = MigrationState.NeedsMigration;
                        check.Message = "the folder was made by Stage 1 (schema 1): run the migration, which first copies the folder to '<folder>.bak-v1-<utc>'";
                    }
                    else if (version == SchemaVersions.Current)
                    {
                        check.State = MigrationState.Current;
                        check.Message = "schema 2";
                    }
                    else if (version > SchemaVersions.Current)
                    {
                        check.State = MigrationState.Newer;
                        check.Message = "the folder was made by a newer build (schema " + version + "): this build must not open it";
                    }
                    else
                    {
                        check.State = MigrationState.Unreadable;
                        check.Message = "the snapshot has an unknown format (" + version + ")";
                    }
                    return check;
                }
                // no snapshot: the state is in the log(s) only
                bool any = false;
                foreach (string wal in Directory.GetFiles(folder, "wal-*.log"))
                {
                    byte[] head = ReadHead(wal, 8);
                    if (head.Length == 0)
                        continue;
                    any = true;
                    if (head.Length >= 8 && BitConverter.ToUInt32(head, 0) == WalMagic)
                    {
                        int version = BitConverter.ToInt32(head, 4);
                        check.FoundVersion = version;
                        check.State = version == SchemaVersions.Current ? MigrationState.Current : (version > SchemaVersions.Current ? MigrationState.Newer : MigrationState.Unreadable);
                        check.Message = "schema " + version + " (a log without a snapshot)";
                    }
                    else
                    {
                        check.FoundVersion = SchemaVersions.Stage1;
                        check.State = MigrationState.NeedsMigration;
                        check.Message = "the folder was made by Stage 1 (schema 1; it has a log and no snapshot yet): run the migration";
                    }
                    return check;
                }
                check.State = MigrationState.Fresh;
                check.Message = any ? "" : "the folder holds no database yet";
                return check;
            }
            catch (Exception e)
            {
                check.State = MigrationState.Unreadable;
                check.Message = "the folder could not be read: " + e.Message;
                return check;
            }
        }

        private static byte[] ReadHead(string path, int count)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var buffer = new byte[Math.Min(count, (int)Math.Max(0, Math.Min(fs.Length, count)))];
                int read = 0;
                while (read < buffer.Length)
                {
                    int n = fs.Read(buffer, read, buffer.Length - read);
                    if (n <= 0)
                        break;
                    read += n;
                }
                if (read != buffer.Length)
                    Array.Resize(ref buffer, read);
                return buffer;
            }
        }
    }
}
