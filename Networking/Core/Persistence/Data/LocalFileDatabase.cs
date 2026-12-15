using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>How a <see cref="LocalFileDatabase"/> treats the disk.</summary>
    public sealed class LocalFileOptions
    {
        /// <summary>Flush every commit to the disk itself (<c>fsync</c>) before it is acknowledged. Off: only to the operating system (faster; a power cut may lose the last commits).</summary>
        public bool FlushToDisk = true;
        /// <summary>The write-ahead log is folded into a new snapshot when it grows past this (bytes).</summary>
        public long CompactAtBytes = 8L * 1024 * 1024;
        /// <summary>Open without taking the folder's lock and without writing anything (to look at a database another process uses).</summary>
        public bool ReadOnly;
        /// <summary>Most audit entries kept.</summary>
        public int MaxAuditEntries = 5000;
        /// <summary>Warnings and notes of the database itself.</summary>
        public Action<string> Log;
        /// <summary>What a save may carry, how much history is kept, whether hand-offs need the hub's secret (see <see cref="StoragePolicy"/>). Null = the defaults.</summary>
        public StoragePolicy Policy;
        /// <summary>
        /// A folder made by Stage 1 (schema 1) is MIGRATED when it is opened: a copy of the whole folder is made first (<c>&lt;folder&gt;.bak-v1-&lt;utc&gt;</c>), then the folder is rewritten as schema 2.
        /// Off (the default): such a folder is refused with a <see cref="DbSchemaException"/> that says to run the migration, because a server start only CHECKS. A brand-new folder never needs this.
        /// </summary>
        public bool AutoMigrate;
        /// <summary>For the migrator and its tests: called at every named step of a migration (a throw stands for a killed process).</summary>
        public Action<string> MigrationStep;
        /// <summary>The time written into a migration's audit line and backup name (null = the system clock).</summary>
        public Func<long> MigrationClock;
        /// <summary>Recomputes character name keys during a migration (null = <see cref="NameKeys.ForCharacter"/>).</summary>
        public Func<string, string> NameKeyFunction;
    }

    /// <summary>
    /// The zero-setup database: everything lives in memory and every commit is appended to a write-ahead log on disk, so the
    /// whole game runs on one machine with no server to install (the quick local run in the editor, a LAN host, tests).
    /// <list type="bullet">
    /// <item><b>Commits are atomic.</b> One operation (even a trade that changes two characters, even with its history rows) is ONE log frame: a length, a
    /// CRC and the changes. A frame that is not complete and valid after a crash was never acknowledged; it is cut off when the
    /// database opens and its changes are not there. A damaged frame in the middle of the log makes the database refuse to open
    /// rather than guess (<see cref="DbCorruptException"/>).</item>
    /// <item><b>Durable.</b> A commit is flushed to the disk before it returns (<see cref="LocalFileOptions.FlushToDisk"/>).</item>
    /// <item><b>Compact.</b> When the log grows large the whole state is written to a new snapshot (written aside, then swapped
    /// in) and the log starts again; a crash at any step of that leaves a consistent folder.</item>
    /// <item><b>One process.</b> The folder is locked by the operating system while the database is open; a second process that
    /// opens it gets <see cref="DbUnavailableException"/>.</item>
    /// <item><b>Versioned.</b> Schema 2 files start with a version (the snapshot's header, every log's 16-byte header). A Stage 1 folder (schema 1) is only
    /// READ by this build and refused unless migrated (see <see cref="DatabaseMigrator"/>); a Stage 1 build refuses a schema 2 folder, because its snapshot says so.</item>
    /// </list>
    /// With no folder (<see cref="OpenInMemory"/>) it keeps nothing on disk (unit tests, throw-away sessions).
    /// The rules are <see cref="CharacterRules"/>'s, the same ones every provider uses.
    /// </summary>
    public sealed partial class LocalFileDatabase : IHubDatabase
    {
        private const uint FrameMagic = 0x4D534442;       // "MSDB"
        private const uint SnapshotMagic = 0x4D53534E;    // "MSSN"
        private const uint WalMagic = 0x4D53574C;         // "MSWL" (schema 2 logs start with it)
        private const int SnapshotVersion = SchemaVersions.Current;
        private const int FrameHeaderBytes = 12;
        private const int WalHeaderBytes = 16;

        private readonly object gate = new object();
        private readonly string folder;
        private readonly LocalFileOptions options;
        private readonly StoragePolicy policy;
        private FileStream lockFile;
        private FileStream wal;
        private long walBytes;
        private long walGeneration = 1;
        private bool disposed;
        private bool failed;
        /// <summary>The folder was made by Stage 1 and is open READ-ONLY (nothing can be written, nothing is migrated).</summary>
        private bool legacyReadOnly;
        private long boundHubEpoch;
        private readonly AuditBudget refusalBudget;
        /// <summary>The node's free-form audit lines have a budget of their own: a flood of them cannot hide the database's own record of a refused write.</summary>
        private readonly NodeAuditDoor nodeAuditBudget;

        private readonly Dictionary<string, AccountRecord> accounts = new Dictionary<string, AccountRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> accountByKey = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, CharacterRecord> characters = new Dictionary<string, CharacterRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> characterByKey = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> transferIndex = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, HostInfo> hosts = new Dictionary<string, HostInfo>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> meta = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, DeviceRow> devices = new Dictionary<string, DeviceRow>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> devicesByPrev = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> devicesByRetired = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly ProcessMemory process = new ProcessMemory();
        private BanGrace banGrace => process.Grace;

        /// <summary>
        /// A restart of the PROCESS, for the providers that have none to restart (the in-memory one): what only lives in the process is forgotten, the data stays (a fresh ban grace and a new sweep schedule: see
        /// <see cref="ProcessMemory"/>). INTERNAL, for the tests.
        /// </summary>
        internal void ForgetProcessState() => process.Forget();
        private readonly Dictionary<string, SortedList<long, HistoryRow>> history = new Dictionary<string, SortedList<long, HistoryRow>>(StringComparer.Ordinal);
        private readonly Dictionary<string, NodeRecord> nodes = new Dictionary<string, NodeRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, RunRecord> runs = new Dictionary<string, RunRecord>(StringComparer.Ordinal);
        private readonly List<AuditEntry> audit = new List<AuditEntry>();
        private long nextAuditId = 1;

        /// <summary>For tests: called at named points of a commit (<c>wal.begin</c>, <c>wal.written</c>, <c>wal.flushed</c>); a throw there simulates a crash at that point.</summary>
        public Action<string> FailPoint;

        public string ProviderName => folder == null ? "memory" : "local-file";

        /// <summary>The folder the database lives in (null: in memory).</summary>
        public string Folder => folder;

        /// <summary>Bytes in the write-ahead log now.</summary>
        public long WalBytes { get { lock (gate) return walBytes; } }

        /// <summary>Audit lines dropped because a flood exceeded the per-second budget (see <see cref="StoragePolicy.AuditLinesPerSecond"/>).</summary>
        public long AuditDropped { get { lock (gate) return refusalBudget.Dropped + nodeAuditBudget.Dropped; } }

        private LocalFileDatabase(string folder, LocalFileOptions options)
        {
            this.folder = folder;
            this.options = options ?? new LocalFileOptions();
            policy = (this.options.Policy ?? new StoragePolicy()).Clone();
            refusalBudget = new AuditBudget(policy.AuditLinesPerSecond);
            nodeAuditBudget = new NodeAuditDoor(policy.AuditLinesPerSecond);
        }

        /// <summary>A database with nothing on disk.</summary>
        public static LocalFileDatabase OpenInMemory() => OpenInMemory(null);

        /// <summary>A database with nothing on disk, with a policy.</summary>
        public static LocalFileDatabase OpenInMemory(StoragePolicy policy)
        {
            var db = new LocalFileDatabase(null, new LocalFileOptions { Policy = policy });
            db.InitFresh();
            return db;
        }

        /// <summary>Opens (and creates, when new) the database in <paramref name="folder"/>.</summary>
        public static LocalFileDatabase Open(string folder, LocalFileOptions options = null)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new ArgumentException("A folder is needed.", nameof(folder));
            var db = new LocalFileDatabase(folder, options);
            try
            {
                db.OpenFiles();
            }
            catch
            {
                db.Dispose();
                throw;
            }
            return db;
        }

        // ================================================================== opening, closing, compaction
        private void Note(string text)
        {
            if (options.Log != null)
                options.Log(text);
        }

        private string SnapshotPath => Path.Combine(folder, "snapshot.bin");
        private string WalPath(long generation) => Path.Combine(folder, "wal-" + generation + ".log");

        /// <summary><c>wal-&lt;digits&gt;.log</c>: a log file this database made (nothing else that merely starts with "wal-" is ever deleted).</summary>
        private static bool IsOwnWalName(string name)
        {
            if (name == null || !name.StartsWith("wal-", StringComparison.Ordinal) || !name.EndsWith(".log", StringComparison.Ordinal) || name.Length <= 8)
                return false;
            for (int i = 4; i < name.Length - 4; i++)
                if (name[i] < '0' || name[i] > '9')
                    return false;
            return true;
        }

        /// <summary>A new database: a random instance id and the schema version, nothing else.</summary>
        private void InitFresh()
        {
            meta[MetaKeys.SchemaVersion] = SchemaVersions.Current.ToString();
            meta[MetaKeys.DbInstanceId] = Ids.New();
            meta[MetaKeys.NameKeyAlgo] = NameKeys.AlgorithmId;
        }

        private void OpenFiles()
        {
            if (!options.ReadOnly)
                GameNet.Security.FilePermissions.PrepareSecretFolder(folder); // account names, password hashes and every character live here: owner-only (0700) from the first file on
            else if (!Directory.Exists(folder))
            {
                InitFresh();
                return; // nothing to look at
            }
            if (!options.ReadOnly)
                TakeLock();

            // 1) the snapshot (the state at the last compaction)
            int snapshotVersion = 0;
            long snapshotWal = 1;
            if (File.Exists(SnapshotPath))
            {
                byte[] bytes = ReadShared(SnapshotPath);
                snapshotWal = LoadSnapshot(bytes, out snapshotVersion);
            }
            walGeneration = snapshotWal;

            // 2) the log written since
            string path = WalPath(walGeneration);
            long valid = 0;
            bool torn = false;
            bool walHasHeader = false;
            bool walHasData = false;
            bool partialHeader = false;
            long walLength = 0;
            if (File.Exists(path))
            {
                byte[] bytes = ReadShared(path);
                walLength = bytes.Length;
                int fmt = ReadWalHeader(bytes, path, snapshotVersion, out walHasHeader, out int headerBytes, out partialHeader);
                walHasData = bytes.Length > headerBytes;
                valid = ReplayLog(bytes, headerBytes, fmt, out torn);
            }

            bool legacy = snapshotVersion == SchemaVersions.Stage1 || (snapshotVersion == 0 && walHasData && !walHasHeader);
            if (legacy)
            {
                // Nothing is written to a Stage 1 folder before its backup exists (not even the cut of an unfinished tail: the migration drops that log anyway).
                if (options.ReadOnly)
                {
                    legacyReadOnly = true;
                    meta[MetaKeys.SchemaVersion] = SchemaVersions.Stage1.ToString();
                    return; // a look at a Stage 1 folder: readable, never written
                }
                if (!options.AutoMigrate)
                    throw new DbSchemaException(
                        $"The database folder '{folder}' was made by Stage 1 (schema 1) and this build needs schema {SchemaVersions.Current}. It is not changed by a server start: run the migration " +
                        "(DatabaseMigrator, or the editor's Persistence menu), which first copies the folder to '<folder>.bak-v1-<utc>'.", SchemaVersions.Stage1, SchemaVersions.Current);
                if (torn)
                    Note($"The log '{Path.GetFileName(path)}' ended in a write that never finished ({walLength - valid} bytes): it was never acknowledged and is not part of the migrated database.");
                UpgradeToV2();
            }
            else
            {
                if (torn)
                {
                    Note($"The log '{Path.GetFileName(path)}' ended in a write that never finished ({walLength - valid} bytes): it was never acknowledged and is cut off.");
                    if (!options.ReadOnly)
                        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
                        {
                            fs.SetLength(valid);
                            fs.Flush(true);
                        }
                }
                if (partialHeader && !options.ReadOnly)
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
                    {
                        fs.SetLength(0); // the log was being created when the process died: nothing was ever committed to it
                        fs.Flush(true);
                    }
                if (!meta.ContainsKey(MetaKeys.DbInstanceId))
                    InitFresh();
            }
            if (options.ReadOnly)
                return;

            // logs of other generations are leftovers of an interrupted compaction (or the dead Stage 1 log of a migration). ONLY files with the database's own names are touched: wal-<digits>.log and snapshot.bin.tmp
            // (a folder that also holds somebody else's files, such as a Downloads folder or a home directory, must never lose them)
            foreach (string other in Directory.GetFiles(folder, "wal-*.log"))
                if (IsOwnWalName(Path.GetFileName(other)) && !string.Equals(Path.GetFullPath(other), Path.GetFullPath(WalPath(walGeneration)), StringComparison.Ordinal))
                {
                    try { File.Delete(other); } catch (Exception) { }
                }
            foreach (string temp in Directory.GetFiles(folder, "snapshot.bin.tmp"))
            {
                try { File.Delete(temp); } catch (Exception) { }
            }
            Step("wal.old.deleted");

            if (snapshotVersion == 0 && !legacy)
                WriteSnapshotFile(walGeneration); // a brand-new folder: the snapshot comes FIRST, so a Stage 1 build that finds this folder refuses it (it reads the version there)
            OpenWal();
            Step("wal.created");
            PersistEnteredBackfill();
            if (walBytes > options.CompactAtBytes)
                CompactLocked();
        }

        /// <summary>
        /// Accounts that played before <see cref="AccountRecord.FirstEnteredMs"/> existed (a database written by an earlier build of schema 2) get it from their characters, and the change is written
        /// to the log at once: the evidence is the characters, which the purge of deleted ones will remove.
        /// </summary>
        private void PersistEnteredBackfill()
        {
            if (options.ReadOnly)
                return;
            var ops = new List<Op>();
            foreach (KeyValuePair<string, long> kv in EnteredFromCharacters())
                if (accounts.TryGetValue(kv.Key, out AccountRecord a) && a.FirstEnteredMs == 0)
                    ops.Add(new MarkEnteredOp { AccountId = a.Id, Ms = kv.Value });
            if (ops.Count > 0)
                Commit(ops);
        }

        /// <summary>For every account with a character that was ever leased (epoch &gt; 0): when it first played, as far as the characters know.</summary>
        private Dictionary<string, long> EnteredFromCharacters()
        {
            var entered = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (CharacterRecord c in characters.Values)
                if (c.Epoch > 0 && !string.IsNullOrEmpty(c.AccountId))
                {
                    long at = Math.Max(1, c.LastPlayedMs);
                    if (!entered.TryGetValue(c.AccountId, out long have) || at < have)
                        entered[c.AccountId] = at;
                }
            return entered;
        }

        /// <summary>Opens the current log for appending, writing its header when it is new.</summary>
        private void OpenWal()
        {
            string path = WalPath(walGeneration);
            wal = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
            GameNet.Security.FilePermissions.RestrictSecretFile(path);
            if (wal.Length == 0)
            {
                try
                {
                    WriteWalHeader(wal, walGeneration);
                    wal.Flush(options.FlushToDisk);
                }
                catch
                {
                    // a log without its header must never be written to (its frames would sit beside a schema 2 snapshot with no header): close it, leave the file for the next open to find empty
                    try { wal.Dispose(); } catch (Exception) { }
                    wal = null;
                    throw;
                }
            }
            wal.Seek(0, SeekOrigin.End);
            walBytes = wal.Length;
        }

        private static void WriteWalHeader(Stream s, long generation)
        {
            var header = new byte[WalHeaderBytes];
            Buffer.BlockCopy(BitConverter.GetBytes(WalMagic), 0, header, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(SnapshotVersion), 0, header, 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(generation), 0, header, 8, 8);
            s.Write(header, 0, header.Length);
        }

        /// <summary>
        /// Reads the header of a log (if it has one) and says how its frames are laid out: 2 for a schema 2 log, 1 for a Stage 1 log (no header). A log that does not belong to the
        /// snapshot's schema is corrupt (the snapshot is written first, so the two can only disagree if something was tampered with).
        /// </summary>
        private int ReadWalHeader(byte[] bytes, string path, int snapshotVersion, out bool hasHeader, out int headerBytes, out bool partial)
        {
            hasHeader = false;
            headerBytes = 0;
            partial = false;
            if (bytes.Length >= 4 && BitConverter.ToUInt32(bytes, 0) == WalMagic)
            {
                if (bytes.Length < WalHeaderBytes)
                {
                    // a header that is not complete: the log was being created when the process died; nothing was ever committed to it
                    hasHeader = true;
                    partial = true;
                    headerBytes = bytes.Length;
                    return 2;
                }
                int version = BitConverter.ToInt32(bytes, 4);
                long generation = BitConverter.ToInt64(bytes, 8);
                if (version > SnapshotVersion)
                    throw new DbSchemaException($"The log '{Path.GetFileName(path)}' was written by a newer version of the game (format {version}, this build knows {SnapshotVersion}).", version, SchemaVersions.Current);
                if (version != SnapshotVersion)
                    throw new DbCorruptException($"The log '{Path.GetFileName(path)}' has an unknown format ({version}).");
                if (snapshotVersion == SchemaVersions.Stage1)
                    throw new DbCorruptException($"The log '{Path.GetFileName(path)}' is a schema 2 log beside a Stage 1 snapshot: the folder is damaged.");
                if (generation != walGeneration)
                    throw new DbCorruptException($"The log '{Path.GetFileName(path)}' says it is generation {generation}: the folder is damaged.");
                hasHeader = true;
                headerBytes = WalHeaderBytes;
                return 2;
            }
            if (snapshotVersion == SchemaVersions.Current && bytes.Length > 0)
            {
                // A new log is created with its header, and the header is flushed before the first commit: so a log that holds fewer bytes than a magic, or only a cut piece of one, or nothing but zeros
                // (what a file that was created and extended but whose data never reached the disk can become), cannot hold an acknowledged commit. It is an empty, never-used log.
                if (bytes.Length < 4 && MagicStartsWith(bytes))
                {
                    hasHeader = true;
                    partial = true;
                    headerBytes = bytes.Length;
                    return 2;
                }
                if (AllZero(bytes))
                {
                    hasHeader = true;
                    partial = true;
                    headerBytes = bytes.Length;
                    return 2;
                }
                throw new DbCorruptException($"The log '{Path.GetFileName(path)}' has no header beside a schema 2 snapshot: the folder is damaged.");
            }
            return 1;
        }

        /// <summary>Are these (fewer than four) bytes the beginning of a log's magic?</summary>
        private static bool MagicStartsWith(byte[] bytes)
        {
            byte[] magic = BitConverter.GetBytes(WalMagic);
            for (int i = 0; i < bytes.Length && i < magic.Length; i++)
                if (bytes[i] != magic[i])
                    return false;
            return true;
        }

        private static bool AllZero(byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
                if (bytes[i] != 0)
                    return false;
            return true;
        }

        /// <summary>Reads a whole file while another process may have it open for writing (a read-only look at a running server's database).</summary>
        private static byte[] ReadShared(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var bytes = new byte[fs.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int n = fs.Read(bytes, read, bytes.Length - read);
                    if (n <= 0)
                        break;
                    read += n;
                }
                if (read != bytes.Length)
                    Array.Resize(ref bytes, read);
                return bytes;
            }
        }

        private void TakeLock()
        {
            string path = Path.Combine(folder, "db.lock");
            try
            {
                lockFile = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                GameNet.Security.FilePermissions.RestrictSecretFile(path);
            }
            catch (UnauthorizedAccessException e)
            {
                // not "in use": the lock file cannot be opened for writing at all (permissions, a read-only folder)
                throw new DbUnavailableException($"The database folder '{folder}' cannot be opened for writing: no permission on its lock file '{path}': {e.Message}", e);
            }
            catch (IOException e)
            {
                throw new DbUnavailableException($"The database folder '{folder}' is in use by another process: {e.Message}", e);
            }
            catch (Exception e)
            {
                throw new DbUnavailableException($"The database folder '{folder}' could not be locked: {e.Message}", e);
            }
            try
            {
                lockFile.Lock(0, 1);
            }
            catch (IOException e)
            {
                lockFile.Dispose();
                lockFile = null;
                throw new DbUnavailableException($"The database folder '{folder}' is in use by another process.", e);
            }
            catch (Exception)
            {
                // no byte-range locks on this platform: the file's own sharing mode is the lock
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                    return;
                disposed = true;
                try
                {
                    if (wal != null && !failed && walBytes > 256 * 1024)
                        CompactLocked();
                }
                catch (Exception e)
                {
                    Note("The final compaction failed (the log is intact): " + e.Message);
                }
                CloseFiles();
            }
        }

        /// <summary>For tests: closes the files as a killed process would (nothing flushed, nothing compacted).</summary>
        public void Abandon()
        {
            lock (gate)
            {
                disposed = true;
                CloseFiles();
            }
        }

        private void CloseFiles()
        {
            try { if (wal != null) wal.Dispose(); } catch (Exception) { }
            wal = null;
            try { if (lockFile != null) { try { lockFile.Unlock(0, 1); } catch (Exception) { } lockFile.Dispose(); } } catch (Exception) { }
            lockFile = null;
        }

        /// <summary>Writes the whole state as a schema 2 snapshot that points at the log of generation <paramref name="nextWal"/>, aside and then swapped in (the swap is the commit point).</summary>
        private void WriteSnapshotFile(long nextWal)
        {
            byte[] payload = SerializeState();
            string temp = SnapshotPath + ".tmp";
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                GameNet.Security.FilePermissions.RestrictSecretFile(temp); // before the first byte of the state is written
                var bw = new BinaryWriter(fs, Encoding.UTF8);
                bw.Write(SnapshotMagic);
                bw.Write(SnapshotVersion);
                bw.Write(nextWal);
                bw.Write(payload.Length);
                bw.Write(Crc32.Of(payload, 0, payload.Length));
                bw.Write(payload);
                bw.Flush();
                fs.Flush(true);
            }
            Step("snapshot.tmp.written");
            if (File.Exists(SnapshotPath))
                File.Replace(temp, SnapshotPath, null);
            else
                File.Move(temp, SnapshotPath);
            Step("snapshot.replaced");
        }

        private void CompactLocked()
        {
            if (folder == null || options.ReadOnly || legacyReadOnly)
                return;
            long next = walGeneration + 1;
            WriteSnapshotFile(next);

            // the new snapshot is in place: from here the old log is dead
            string old = WalPath(walGeneration);
            try { if (wal != null) wal.Dispose(); } catch (Exception) { }
            walGeneration = next;
            wal = null;
            try
            {
                OpenWal();
            }
            catch (Exception e)
            {
                // The snapshot already points at the NEW log and the old one is closed: there is no log to write to (the disk is full, a directory is in the way, the permission went). A commit now would be
                // applied in memory only and acknowledged: after a restart it would be gone. The database stops, as Stage 1 did, until it is reopened (the snapshot has everything committed so far).
                failed = true;
                throw new DbUnavailableException("The database could not create its next log after compacting: " + e.Message, e, false);
            }
            walBytes = wal.Length;
            try { File.Delete(old); } catch (Exception) { }
        }

        private void Step(string name)
        {
            Action<string> hook = options.MigrationStep;
            if (hook != null)
                hook(name);
        }

        // ================================================================== the log
        private abstract class Op
        {
            public abstract byte Type { get; }
            public abstract void Write(BinaryWriter w);
        }

        private sealed class PutAccountOp : Op
        {
            public AccountRecord Account;
            public override byte Type => 1;
            public override void Write(BinaryWriter w)
            {
                Bin.Str(w, Account.Id); Bin.Str(w, Account.Name); Bin.Str(w, Account.NameKey); Bin.Str(w, Account.PasswordHash);
                w.Write(Account.CreatedMs); w.Write(Account.LastLoginMs); w.Write(Account.Banned); Bin.Str(w, Account.BanReason);
                w.Write(Account.BannedUntilMs); Bin.Str(w, Account.BanId); w.Write(Account.SessionGen);
            }
        }

        private sealed class PutCharOp : Op
        {
            public CharacterRecord Header;
            public override byte Type => 2;
            public override void Write(BinaryWriter w)
            {
                CharacterRecord c = Header;
                Bin.Str(w, c.Id); Bin.Str(w, c.AccountId); Bin.Str(w, c.Name); Bin.Str(w, c.NameKey);
                w.Write(c.CreatedMs); w.Write(c.LastPlayedMs); w.Write(c.DeletedMs); w.Write(c.Version); w.Write(c.Epoch);
                Bin.Str(w, c.LastNonce); Bin.Str(w, c.LastTransferId);
                w.Write(c.Lease != null);
                if (c.Lease != null)
                {
                    Bin.Host(w, c.Lease.Host); w.Write(c.Lease.Epoch); w.Write((byte)c.Lease.State); w.Write(c.Lease.ExpiresMs);
                }
                w.Write(c.Transfer != null);
                if (c.Transfer != null)
                    Bin.Transfer(w, c.Transfer);
                w.Write(c.LastTransfer != null);
                if (c.LastTransfer != null)
                    Bin.Transfer(w, c.LastTransfer);
            }
        }

        private sealed class PutSectionOp : Op
        {
            public string CharacterId;
            public SectionData Section;
            public override byte Type => 3;
            public override void Write(BinaryWriter w)
            {
                Bin.Str(w, CharacterId); Bin.Str(w, Section.Name); Bin.Str(w, Section.Data); w.Write(Section.Version);
            }
        }

        private sealed class DelSectionOp : Op
        {
            public string CharacterId;
            public string Name;
            public override byte Type => 4;
            public override void Write(BinaryWriter w)
            {
                Bin.Str(w, CharacterId); Bin.Str(w, Name);
            }
        }

        private sealed class PutHostOp : Op
        {
            public HostInfo Host;
            public override byte Type => 5;
            public override void Write(BinaryWriter w)
            {
                Bin.Str(w, Host.ServerId); w.Write(Host.Generation); w.Write(Host.StartedMs); Bin.Str(w, Host.Incarnation);
            }
        }

        private sealed class PutAuditOp : Op
        {
            public AuditEntry Entry;
            public override byte Type => 6;
            public override void Write(BinaryWriter w)
            {
                AuditEntry e = Entry;
                w.Write(e.Id); w.Write(e.AtMs); Bin.Str(w, e.Kind); Bin.Str(w, e.CharacterId); Bin.Str(w, e.AccountId); Bin.Str(w, e.ServerId); Bin.Str(w, e.Detail);
            }
        }

        private sealed class PutMetaOp : Op
        {
            public string Key;
            public string Value;
            public override byte Type => 7;
            public override void Write(BinaryWriter w) { Bin.Str(w, Key); Bin.Str(w, Value); }
        }

        private sealed class PutDeviceOp : Op
        {
            public DeviceRow Row;
            public string ReplacesHash;
            // type 8 is a device row without a tombstone (still read: logs written before tombstones); type 19 is written now and adds the retired hash
            public override byte Type => 19;
            public override void Write(BinaryWriter w)
            {
                Bin.Str(w, ReplacesHash);
                DeviceRow r = Row;
                Bin.Str(w, r.TokenHash); Bin.Str(w, r.PrevHash); Bin.Str(w, r.AccountId); w.Write(r.CreatedMs); w.Write(r.ExpiresMs); w.Write(r.LastUsedMs);
                w.Write(r.RotatedMs); w.Write(r.SessionGen); Bin.Str(w, r.Source); Bin.Str(w, r.RetiredHash);
            }
        }

        private sealed class DelDeviceOp : Op
        {
            public string TokenHash;
            public override byte Type => 9;
            public override void Write(BinaryWriter w) { Bin.Str(w, TokenHash); }
        }

        private sealed class PutHistoryOp : Op
        {
            public HistoryRow Row;
            public override byte Type => 10;
            public override void Write(BinaryWriter w)
            {
                HistoryRow r = Row;
                Bin.Str(w, r.CharacterId); w.Write(r.Version); w.Write(r.AtMs); Bin.Str(w, r.ServerId); w.Write(r.Epoch); Bin.Str(w, r.Reason); w.Write(r.SectionCount);
                w.Write(r.Gz.Length); w.Write(r.Gz);
            }
        }

        private sealed class DelHistoryOp : Op
        {
            public string CharacterId;
            public long Version;
            public override byte Type => 11;
            public override void Write(BinaryWriter w) { Bin.Str(w, CharacterId); w.Write(Version); }
        }

        private sealed class PutNodeOp : Op
        {
            public NodeRecord Node;
            public override byte Type => 12;
            public override void Write(BinaryWriter w)
            {
                NodeRecord n = Node;
                Bin.Str(w, n.NodeId); Bin.Str(w, n.Role); w.Write(n.Serial); Bin.Str(w, n.AdvertiseHost); w.Write(n.AdvertisePort); w.Write(n.SecretVersion); w.Write(n.Revoked);
            }
        }

        private sealed class PutRunOp : Op
        {
            public RunRecord Run;
            public override byte Type => 13;
            public override void Write(BinaryWriter w)
            {
                RunRecord r = Run;
                Bin.Str(w, r.RunId); Bin.Str(w, r.HostId); w.Write(r.HostGeneration); w.Write((byte)r.State); Bin.Str(w, r.Members); w.Write(r.CreatedMs); w.Write(r.ExpiresMs); w.Write(r.Attempts);
            }
        }

        private sealed class DelRunOp : Op
        {
            public string RunId;
            public override byte Type => 14;
            public override void Write(BinaryWriter w) { Bin.Str(w, RunId); }
        }

        private sealed class DelCharacterOp : Op
        {
            public string CharacterId;
            public override byte Type => 15;
            public override void Write(BinaryWriter w) { Bin.Str(w, CharacterId); }
        }

        private sealed class DelAccountOp : Op
        {
            public string AccountId;
            public override byte Type => 16;
            public override void Write(BinaryWriter w) { Bin.Str(w, AccountId); }
        }

        /// <summary>The account took a character into the world for the first time (see <see cref="AccountRecord.FirstEnteredMs"/>).</summary>
        private sealed class MarkEnteredOp : Op
        {
            public string AccountId;
            public long Ms;
            public override byte Type => 18;
            public override void Write(BinaryWriter w) { Bin.Str(w, AccountId); w.Write(Ms); }
        }

        private sealed class DelAuditOp : Op
        {
            public List<long> Ids;
            public override byte Type => 17;
            public override void Write(BinaryWriter w)
            {
                w.Write(Ids.Count);
                foreach (long id in Ids)
                    w.Write(id);
            }
        }

        private sealed class HistoryRow
        {
            public string CharacterId = "";
            public long Version;
            public long AtMs;
            public string ServerId = "";
            public long Epoch;
            public string Reason = "";
            public int SectionCount;
            public byte[] Gz = new byte[0];
        }

        private static class Bin
        {
            public static void Str(BinaryWriter w, string s)
            {
                w.Write(s != null);
                if (s != null)
                    w.Write(s);
            }

            public static string Str(BinaryReader r) => r.ReadBoolean() ? r.ReadString() : null;

            public static void Host(BinaryWriter w, HostRef h)
            {
                w.Write(h != null);
                if (h != null)
                {
                    Str(w, h.ServerId); w.Write(h.Generation); Str(w, h.Realm);
                }
            }

            public static HostRef Host(BinaryReader r) => r.ReadBoolean() ? new HostRef(Str(r), r.ReadInt64(), Str(r)) : null;

            public static void Transfer(BinaryWriter w, TransferInfo t)
            {
                Str(w, t.Id); Host(w, t.From); Str(w, t.ToServer); Str(w, t.ToRealm);
                w.Write(t.CreatedMs); w.Write(t.ExpiresMs); w.Write(t.Version);
                w.Write(t.ToGeneration); Str(w, t.SecretHash); w.Write((byte)t.State); Str(w, t.RedeemedBinding); Str(w, t.RedeemedNode); w.Write(t.RedeemedConn); w.Write(t.RedeemedMs);
            }

            public static TransferInfo Transfer(BinaryReader r, int fmt)
            {
                var t = new TransferInfo
                {
                    Id = Str(r), From = Host(r), ToServer = Str(r), ToRealm = Str(r),
                    CreatedMs = r.ReadInt64(), ExpiresMs = r.ReadInt64(), Version = r.ReadInt64(),
                };
                if (fmt >= 2)
                {
                    t.ToGeneration = r.ReadInt64(); t.SecretHash = Str(r) ?? ""; t.State = (TransferState)r.ReadByte();
                    t.RedeemedBinding = Str(r) ?? ""; t.RedeemedNode = Str(r) ?? ""; t.RedeemedConn = r.ReadInt64(); t.RedeemedMs = r.ReadInt64();
                }
                else
                    t.State = TransferState.Begun;
                return t;
            }
        }

        private static byte[] Encode(IList<Op> ops)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms, Encoding.UTF8);
            w.Write(ops.Count);
            foreach (Op op in ops)
            {
                w.Write(op.Type);
                op.Write(w);
            }
            w.Flush();
            return ms.ToArray();
        }

        /// <summary>Reads the ops of one payload (laid out as <paramref name="fmt"/>: 1 = Stage 1, 2 = schema 2) and applies them.</summary>
        private void ApplyPayload(byte[] payload, int fmt)
        {
            try
            {
                var r = new BinaryReader(new MemoryStream(payload), Encoding.UTF8);
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    byte type = r.ReadByte();
                    switch (type)
                    {
                        case 1:
                        {
                            var a = new AccountRecord
                            {
                                Id = Bin.Str(r), Name = Bin.Str(r), NameKey = Bin.Str(r), PasswordHash = Bin.Str(r),
                                CreatedMs = r.ReadInt64(), LastLoginMs = r.ReadInt64(), Banned = r.ReadBoolean(), BanReason = Bin.Str(r),
                            };
                            if (fmt >= 2)
                            {
                                a.BannedUntilMs = r.ReadInt64();
                                a.BanId = Bin.Str(r) ?? "";
                                a.SessionGen = r.ReadInt64();
                            }
                            ApplyPutAccount(a);
                            break;
                        }
                        case 2:
                        {
                            var c = new CharacterRecord
                            {
                                Id = Bin.Str(r), AccountId = Bin.Str(r), Name = Bin.Str(r), NameKey = Bin.Str(r),
                                CreatedMs = r.ReadInt64(), LastPlayedMs = r.ReadInt64(), DeletedMs = r.ReadInt64(), Version = r.ReadInt64(), Epoch = r.ReadInt64(),
                                LastNonce = Bin.Str(r), LastTransferId = Bin.Str(r),
                            };
                            if (r.ReadBoolean())
                                c.Lease = new LeaseInfo { Host = Bin.Host(r), Epoch = r.ReadInt64(), State = (LeaseState)r.ReadByte(), ExpiresMs = r.ReadInt64() };
                            if (r.ReadBoolean())
                                c.Transfer = Bin.Transfer(r, fmt);
                            if (fmt >= 2 && r.ReadBoolean())
                                c.LastTransfer = Bin.Transfer(r, fmt);
                            ApplyPutChar(c);
                            break;
                        }
                        case 3:
                        {
                            string id = Bin.Str(r);
                            var s = new SectionData { Name = Bin.Str(r), Data = Bin.Str(r), Version = r.ReadInt64() };
                            ApplyPutSection(id, s);
                            break;
                        }
                        case 4:
                        {
                            string id = Bin.Str(r);
                            ApplyDelSection(id, Bin.Str(r));
                            break;
                        }
                        case 5:
                        {
                            var h = new HostInfo { ServerId = Bin.Str(r), Generation = r.ReadInt64(), StartedMs = r.ReadInt64() };
                            if (fmt >= 2)
                                h.Incarnation = Bin.Str(r) ?? "";
                            hosts[h.ServerId] = h;
                            break;
                        }
                        case 6:
                        {
                            var e = new AuditEntry
                            {
                                Id = r.ReadInt64(), AtMs = r.ReadInt64(), Kind = Bin.Str(r), CharacterId = Bin.Str(r),
                                AccountId = Bin.Str(r), ServerId = Bin.Str(r), Detail = Bin.Str(r),
                            };
                            ApplyPutAudit(e);
                            break;
                        }
                        case 7:
                        {
                            string key = Bin.Str(r);
                            meta[key] = Bin.Str(r) ?? "";
                            break;
                        }
                        case 8:
                        case 19:
                        {
                            string replaces = Bin.Str(r);
                            var d = new DeviceRow
                            {
                                TokenHash = Bin.Str(r), PrevHash = Bin.Str(r) ?? "", AccountId = Bin.Str(r), CreatedMs = r.ReadInt64(), ExpiresMs = r.ReadInt64(), LastUsedMs = r.ReadInt64(),
                                RotatedMs = r.ReadInt64(), SessionGen = r.ReadInt64(), Source = Bin.Str(r) ?? "",
                            };
                            if (type == 19)
                                d.RetiredHash = Bin.Str(r) ?? "";
                            ApplyPutDevice(d, replaces);
                            break;
                        }
                        case 9:
                            ApplyDelDevice(Bin.Str(r));
                            break;
                        case 10:
                        {
                            var h = new HistoryRow { CharacterId = Bin.Str(r), Version = r.ReadInt64(), AtMs = r.ReadInt64(), ServerId = Bin.Str(r) ?? "", Epoch = r.ReadInt64(), Reason = Bin.Str(r) ?? "", SectionCount = r.ReadInt32() };
                            int n = r.ReadInt32();
                            if (n < 0 || n > HistoryCodec.MaxDecodedBytes)
                                throw new DbCorruptException("A history row of an impossible size is in the database.");
                            h.Gz = r.ReadBytes(n);
                            ApplyPutHistory(h);
                            break;
                        }
                        case 11:
                        {
                            string id = Bin.Str(r);
                            long version = r.ReadInt64();
                            if (id != null && history.TryGetValue(id, out SortedList<long, HistoryRow> rows))
                            {
                                rows.Remove(version);
                                if (rows.Count == 0)
                                    history.Remove(id);
                            }
                            break;
                        }
                        case 12:
                        {
                            var n = new NodeRecord { NodeId = Bin.Str(r), Role = Bin.Str(r) ?? "", Serial = r.ReadInt64(), AdvertiseHost = Bin.Str(r) ?? "", AdvertisePort = r.ReadInt32(), SecretVersion = r.ReadInt64(), Revoked = r.ReadBoolean() };
                            nodes[n.NodeId] = n;
                            break;
                        }
                        case 13:
                        {
                            var run = new RunRecord { RunId = Bin.Str(r), HostId = Bin.Str(r) ?? "", HostGeneration = r.ReadInt64(), State = (RunState)r.ReadByte(), Members = Bin.Str(r) ?? "", CreatedMs = r.ReadInt64(), ExpiresMs = r.ReadInt64(), Attempts = r.ReadInt32() };
                            runs[run.RunId] = run;
                            break;
                        }
                        case 14:
                            runs.Remove(Bin.Str(r));
                            break;
                        case 15:
                            ApplyDelCharacter(Bin.Str(r));
                            break;
                        case 16:
                            ApplyDelAccount(Bin.Str(r));
                            break;
                        case 17:
                        {
                            int n = r.ReadInt32();
                            if (n < 0 || n > 1_000_000)
                                throw new DbCorruptException("An audit prune of an impossible size is in the database.");
                            var gone = new HashSet<long>();
                            for (int k = 0; k < n; k++)
                                gone.Add(r.ReadInt64());
                            audit.RemoveAll(e => gone.Contains(e.Id));
                            break;
                        }
                        case 18:
                        {
                            string who = Bin.Str(r);
                            long ms = r.ReadInt64();
                            if (who != null && accounts.TryGetValue(who, out AccountRecord entered) && entered.FirstEnteredMs == 0)
                                entered.FirstEnteredMs = ms;
                            break;
                        }
                        default:
                            throw new DbCorruptException("Unknown change type " + type + " in the database.");
                    }
                }
            }
            catch (DbCorruptException)
            {
                throw;
            }
            catch (Exception e)
            {
                throw new DbCorruptException("A change in the database could not be read: " + e.Message);
            }
        }

        private void ApplyPutAccount(AccountRecord a)
        {
            accounts.TryGetValue(a.Id, out AccountRecord old);
            if (old != null && old.NameKey != a.NameKey && accountByKey.TryGetValue(old.NameKey, out string who) && who == a.Id)
                accountByKey.Remove(old.NameKey);
            if (a.FirstEnteredMs == 0 && old != null)
                a.FirstEnteredMs = old.FirstEnteredMs;   // the record of a put carries no such field (it has its own change type)
            accounts[a.Id] = a;
            accountByKey[a.NameKey] = a.Id;
        }

        private void ApplyPutChar(CharacterRecord h)
        {
            if (!characters.TryGetValue(h.Id, out CharacterRecord c))
            {
                c = new CharacterRecord { Id = h.Id };
                characters[h.Id] = c;
            }
            if (c.NameKey != null && c.NameKey != h.NameKey && characterByKey.TryGetValue(c.NameKey, out string holder) && holder == c.Id)
                characterByKey.Remove(c.NameKey);
            // the transfer ids this character answers to change with its transfers
            if (c.Transfer != null && transferIndex.TryGetValue(c.Transfer.Id, out string t1) && t1 == c.Id)
                transferIndex.Remove(c.Transfer.Id);
            if (c.LastTransfer != null && transferIndex.TryGetValue(c.LastTransfer.Id, out string t2) && t2 == c.Id)
                transferIndex.Remove(c.LastTransfer.Id);
            c.AccountId = h.AccountId; c.Name = h.Name; c.NameKey = h.NameKey; c.CreatedMs = h.CreatedMs; c.LastPlayedMs = h.LastPlayedMs;
            c.DeletedMs = h.DeletedMs; c.Version = h.Version; c.Epoch = h.Epoch; c.LastNonce = h.LastNonce ?? ""; c.LastTransferId = h.LastTransferId ?? "";
            c.Lease = h.Lease != null ? h.Lease.Clone() : null;
            c.Transfer = h.Transfer != null ? h.Transfer.Clone() : null;
            c.LastTransfer = h.LastTransfer != null ? h.LastTransfer.Clone() : null;
            if (c.LastTransfer != null && !string.IsNullOrEmpty(c.LastTransfer.Id))
                transferIndex[c.LastTransfer.Id] = c.Id;
            if (c.Transfer != null && !string.IsNullOrEmpty(c.Transfer.Id))
                transferIndex[c.Transfer.Id] = c.Id;
            if (c.DeletedMs == 0)
                characterByKey[c.NameKey] = c.Id;
            else if (characterByKey.TryGetValue(c.NameKey, out string who) && who == c.Id)
                characterByKey.Remove(c.NameKey);
        }

        private void ApplyPutSection(string characterId, SectionData s)
        {
            if (characterId != null && characters.TryGetValue(characterId, out CharacterRecord c))
                c.Sections[s.Name] = new SectionData { Name = s.Name, Data = s.Data, Version = s.Version };
        }

        private void ApplyDelSection(string characterId, string name)
        {
            if (characterId != null && name != null && characters.TryGetValue(characterId, out CharacterRecord c))
                c.Sections.Remove(name);
        }

        private void ApplyPutAudit(AuditEntry e)
        {
            audit.Add(e);
            if (e.Id >= nextAuditId)
                nextAuditId = e.Id + 1;
            int over = audit.Count - Math.Max(100, options.MaxAuditEntries);
            if (over > 0)
                audit.RemoveRange(0, over);
        }

        private void ApplyPutHistory(HistoryRow h)
        {
            if (!history.TryGetValue(h.CharacterId, out SortedList<long, HistoryRow> rows))
            {
                rows = new SortedList<long, HistoryRow>();
                history[h.CharacterId] = rows;
            }
            rows[h.Version] = h;
        }

        private void ApplyDelCharacter(string id)
        {
            if (id == null || !characters.TryGetValue(id, out CharacterRecord c))
                return;
            if (characterByKey.TryGetValue(c.NameKey ?? "", out string who) && who == id)
                characterByKey.Remove(c.NameKey);
            if (c.Transfer != null && transferIndex.TryGetValue(c.Transfer.Id, out string t1) && t1 == id)
                transferIndex.Remove(c.Transfer.Id);
            if (c.LastTransfer != null && transferIndex.TryGetValue(c.LastTransfer.Id, out string t2) && t2 == id)
                transferIndex.Remove(c.LastTransfer.Id);
            characters.Remove(id);
            history.Remove(id);
        }

        private void ApplyDelAccount(string id)
        {
            if (id == null || !accounts.TryGetValue(id, out AccountRecord a))
                return;
            if (accountByKey.TryGetValue(a.NameKey, out string who) && who == id)
                accountByKey.Remove(a.NameKey);
            accounts.Remove(id);
            var gone = new List<string>();
            foreach (KeyValuePair<string, DeviceRow> kv in devices)
                if (kv.Value.AccountId == id)
                    gone.Add(kv.Key);
            foreach (string h in gone)
                ApplyDelDevice(h);
        }

        private void ApplyPutDevice(DeviceRow d, string replaces)
        {
            if (!string.IsNullOrEmpty(replaces) && replaces != d.TokenHash)
                ApplyDelDevice(replaces);
            if (devices.TryGetValue(d.TokenHash, out DeviceRow old))
                Unindex(old);
            devices[d.TokenHash] = d;
            if (!string.IsNullOrEmpty(d.PrevHash))
                devicesByPrev[d.PrevHash] = d.TokenHash;
            if (!string.IsNullOrEmpty(d.RetiredHash))
                devicesByRetired[d.RetiredHash] = d.TokenHash;
        }

        private void Unindex(DeviceRow old)
        {
            if (!string.IsNullOrEmpty(old.PrevHash) && devicesByPrev.TryGetValue(old.PrevHash, out string holder) && holder == old.TokenHash)
                devicesByPrev.Remove(old.PrevHash);
            if (!string.IsNullOrEmpty(old.RetiredHash) && devicesByRetired.TryGetValue(old.RetiredHash, out string held) && held == old.TokenHash)
                devicesByRetired.Remove(old.RetiredHash);
        }

        private void ApplyDelDevice(string tokenHash)
        {
            if (tokenHash == null || !devices.TryGetValue(tokenHash, out DeviceRow old))
                return;
            Unindex(old);
            devices.Remove(tokenHash);
        }

        // ---- snapshot
        private byte[] SerializeState()
        {
            var ops = new List<Op>();
            foreach (KeyValuePair<string, string> kv in meta)
                ops.Add(new PutMetaOp { Key = kv.Key, Value = kv.Value });
            foreach (HostInfo h in hosts.Values)
                ops.Add(new PutHostOp { Host = h });
            foreach (AccountRecord a in accounts.Values)
            {
                ops.Add(new PutAccountOp { Account = a });
                if (a.FirstEnteredMs > 0)
                    ops.Add(new MarkEnteredOp { AccountId = a.Id, Ms = a.FirstEnteredMs });
            }
            foreach (CharacterRecord c in characters.Values)
            {
                ops.Add(new PutCharOp { Header = c });
                foreach (SectionData s in c.Sections.Values)
                    ops.Add(new PutSectionOp { CharacterId = c.Id, Section = s });
            }
            foreach (SortedList<long, HistoryRow> rows in history.Values)
                foreach (HistoryRow h in rows.Values)
                    ops.Add(new PutHistoryOp { Row = h });
            foreach (DeviceRow d in devices.Values)
                ops.Add(new PutDeviceOp { Row = d, ReplacesHash = null });
            foreach (NodeRecord n in nodes.Values)
                ops.Add(new PutNodeOp { Node = n });
            foreach (RunRecord run in runs.Values)
                ops.Add(new PutRunOp { Run = run });
            foreach (AuditEntry e in audit)
                ops.Add(new PutAuditOp { Entry = e });
            return Encode(ops);
        }

        /// <summary>Loads a snapshot of schema 1 or 2; returns the generation of the log that follows it.</summary>
        private long LoadSnapshot(byte[] bytes, out int version)
        {
            version = 0;
            try
            {
                var r = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
                if (bytes.Length < 24 || r.ReadUInt32() != SnapshotMagic)
                    throw new DbCorruptException("The snapshot file is not a database snapshot.");
                version = r.ReadInt32();
                if (version > SnapshotVersion)
                    throw new DbSchemaException("The database was made by a newer version of the game (format " + version + ", this build knows " + SnapshotVersion + ").", version, SchemaVersions.Current);
                if (version != 1 && version != 2)
                    throw new DbCorruptException("The snapshot was written by another version of the database (format " + version + ").");
                long next = r.ReadInt64();
                int length = r.ReadInt32();
                uint crc = r.ReadUInt32();
                if (length < 0 || length > bytes.Length - 24)
                    throw new DbCorruptException("The snapshot is cut short.");
                byte[] payload = r.ReadBytes(length);
                if (Crc32.Of(payload, 0, payload.Length) != crc)
                    throw new DbCorruptException("The snapshot's checksum does not match: the file is damaged.");
                ApplyPayload(payload, version);
                return next;
            }
            catch (DbCorruptException)
            {
                throw;
            }
            catch (DbSchemaException)
            {
                throw;
            }
            catch (Exception e)
            {
                throw new DbCorruptException("The snapshot could not be read: " + e.Message);
            }
        }

        /// <summary>Replays a log from <paramref name="start"/>; returns the length of its valid part. <paramref name="torn"/>: bytes follow that are not a complete frame.</summary>
        private long ReplayLog(byte[] bytes, int start, int fmt, out bool torn)
        {
            torn = false;
            long offset = start;
            while (offset < bytes.Length)
            {
                if (!TryReadFrame(bytes, offset, out byte[] payload, out long end))
                {
                    // Only the tail of the log may be unfinished. Real frames further on mean the middle is damaged. A single frame-shaped run of bytes is not enough: the cut-off payload of the last
                    // write is a player's text, and anybody can compute a frame's magic, length and CRC, so such a run INSIDE a torn write must not make the database refuse to open after a crash.
                    // Frames that follow the damage are written one after the other up to the end of the file (or are at least two in a row).
                    for (long scan = offset + 1; scan + FrameHeaderBytes <= bytes.Length; scan++)
                        if (FramesFollow(bytes, scan))
                            throw new DbCorruptException($"The log is damaged at byte {offset} but valid data follows it: it is not safe to continue (restore a backup, or move the log aside to lose its commits).");
                    torn = true;
                    return offset;
                }
                ApplyPayload(payload, fmt);
                offset = end;
            }
            return offset;
        }

        /// <summary>Do valid frames start at <paramref name="at"/>, run into each other and either reach the end of the file exactly or number at least two?</summary>
        private static bool FramesFollow(byte[] bytes, long at)
        {
            int count = 0;
            long offset = at;
            while (TryReadFrame(bytes, offset, out _, out long end))
            {
                count++;
                offset = end;
                if (offset == bytes.Length)
                    return true;
            }
            return count >= 2;
        }

        private static bool TryReadFrame(byte[] bytes, long offset, out byte[] payload, out long end)
        {
            payload = null;
            end = offset;
            if (offset + FrameHeaderBytes > bytes.Length)
                return false;
            uint magic = BitConverter.ToUInt32(bytes, (int)offset);
            int length = BitConverter.ToInt32(bytes, (int)offset + 4);
            uint crc = BitConverter.ToUInt32(bytes, (int)offset + 8);
            if (magic != FrameMagic || length < 4 || length > bytes.Length - offset - FrameHeaderBytes)
                return false;
            if (Crc32.Of(bytes, (int)offset + FrameHeaderBytes, length) != crc)
                return false;
            payload = new byte[length];
            Buffer.BlockCopy(bytes, (int)offset + FrameHeaderBytes, payload, 0, length);
            end = offset + FrameHeaderBytes + length;
            return true;
        }

        /// <summary>
        /// Makes a set of changes permanent and then visible: the frame is written and flushed first, the in-memory state follows.
        /// A failure to write leaves the state as it was and the database unusable until reopened (what is on disk is unknown).
        /// </summary>
        private void Commit(List<Op> ops)
        {
            if (ops.Count == 0)
                return;
            if (options.ReadOnly || legacyReadOnly)
                throw new DbUnavailableException("The database was opened read-only.");
            if (failed)
                throw new DbUnavailableException("The database stopped after a write failed: reopen it.");
            byte[] payload = Encode(ops);
            if (wal != null)
            {
                FailPointAt("wal.begin");
                try
                {
                    var frame = new byte[FrameHeaderBytes + payload.Length];
                    Buffer.BlockCopy(BitConverter.GetBytes(FrameMagic), 0, frame, 0, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(payload.Length), 0, frame, 4, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(Crc32.Of(payload, 0, payload.Length)), 0, frame, 8, 4);
                    Buffer.BlockCopy(payload, 0, frame, FrameHeaderBytes, payload.Length);
                    wal.Write(frame, 0, frame.Length);
                    FailPointAt("wal.written");
                    wal.Flush(options.FlushToDisk);
                    walBytes += frame.Length;
                }
                catch (SimulatedCrash)
                {
                    throw;
                }
                catch (Exception e)
                {
                    failed = true;
                    throw new DbUnavailableException("The database could not write its log: " + e.Message, e, true);
                }
                FailPointAt("wal.flushed");
            }
            ApplyPayload(payload, SnapshotVersion);
            if (wal != null && walBytes > options.CompactAtBytes)
            {
                try
                {
                    CompactLocked();
                }
                catch (Exception e)
                {
                    Note(failed
                        ? "Compaction failed after the new snapshot was in place, and the next log could not be created: the database stopped (everything committed so far is in the snapshot; reopen it once the cause is fixed): " + e.Message
                        : "Compaction failed (the log is intact and keeps being used): " + e.Message);
                }
            }
        }

        private void FailPointAt(string name)
        {
            Action<string> f = FailPoint;
            if (f != null)
                f(name);
        }

        /// <summary>Thrown by a test's <see cref="FailPoint"/> to stand for a crash.</summary>
        public sealed class SimulatedCrash : Exception
        {
            public SimulatedCrash(string where) : base("simulated crash at " + where) { }
        }
    }

    /// <summary>CRC-32 (the common zip/PNG polynomial).</summary>
    internal static class Crc32
    {
        private static readonly uint[] Table = Build();

        private static uint[] Build()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[i] = c;
            }
            return t;
        }

        public static uint Of(byte[] data, int offset, int count)
        {
            uint c = 0xFFFFFFFFu;
            for (int i = offset; i < offset + count; i++)
                c = Table[(c ^ data[i]) & 0xFF] ^ (c >> 8);
            return c ^ 0xFFFFFFFFu;
        }
    }
}
