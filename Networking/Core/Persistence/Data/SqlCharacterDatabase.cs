using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace GameNet.Persistence
{
    public enum SqlDialectKind
    {
        PostgreSql = 0,
        Sqlite = 1,
    }

    public sealed class SqlOptions
    {
        public SqlDialectKind Dialect = SqlDialectKind.PostgreSql;
        public string ConnectionString = "";
        /// <summary>Seconds a statement may take before it fails.</summary>
        public int CommandTimeoutSeconds = 15;
        /// <summary>
        /// Create the tables when there are none at all (a new database starts as schema 2, no migration needed). Safe to leave on: an existing database is never changed by opening it -
        /// an older schema is refused with a <see cref="DbSchemaException"/> that says to run the migration, a newer one is refused too.
        /// </summary>
        public bool CreateSchema = true;
        /// <summary>Do not look for the tables when opening (a tool that is about to create, migrate or drop them).</summary>
        public bool SkipSchemaCheck;
        /// <summary>Replaces the driver lookup (tests, a game that brings its own driver).</summary>
        public Func<DbConnection> ConnectionFactory;
        public Action<string> Log;
        /// <summary>What a save may carry, how much history is kept, whether hand-offs need the hub's secret (see <see cref="StoragePolicy"/>). Null = the defaults.</summary>
        public StoragePolicy Policy;
        /// <summary>
        /// Accept a PostgreSQL link to ANOTHER machine that is not protected by verified TLS (see <see cref="ConnectionStrings.TlsProblem"/>). Off: opening such a database fails with the reason. The environment variable
        /// <c>SM_DB_ALLOW_INSECURE=1</c> says the same for a process (a network the operator trusts: a private VLAN, a tunnel). A loopback host is never checked; neither is a custom <see cref="ConnectionFactory"/>.
        /// </summary>
        public bool AllowInsecureTransport;
    }

    /// <summary>
    /// The character database on a real SQL server: PostgreSQL (the one to run a city server and dungeon hosts on, as separate
    /// processes) or SQLite (one file; several processes on one machine). Written against <c>System.Data.Common</c> only, so the
    /// package compiles without any driver; the driver (Npgsql, or Microsoft.Data.Sqlite / Mono.Data.Sqlite) is found by name when the
    /// database opens, and a clear error says which DLL to put in <c>Assets/Plugins</c> when it is missing.
    /// <para>The rules are <see cref="CharacterRules"/>'s, exactly the ones <see cref="LocalFileDatabase"/> uses: each operation is one
    /// transaction that locks the character rows it touches (<c>SELECT ... FOR UPDATE</c> on PostgreSQL, <c>BEGIN IMMEDIATE</c> on SQLite),
    /// runs the rules on what it read and writes the result, so two servers can never both pass the check. A failure while the commit
    /// is being made throws <see cref="DbUnavailableException"/> with <see cref="DbUnavailableException.OutcomeUnknown"/>: the caller looks
    /// at the stored nonce to learn whether its write is there.</para>
    /// <para>Opening only CHECKS the schema: a database made by Stage 1 (schema 1) is refused (<see cref="DbSchemaException"/>) until <see cref="DatabaseMigrator"/> has migrated it.</para>
    /// </summary>
    public sealed partial class SqlCharacterDatabase : IHubDatabase
    {
        private const int SchemaVersion = SchemaVersions.Current;

        private readonly SqlOptions options;
        private readonly StoragePolicy policy;
        private readonly bool pg;
        private readonly object gate = new object();
        private ProcessMemory process = new ProcessMemory();
        private BanGrace banGrace => process.Grace;

        /// <summary>The lanes of a <see cref="PooledCharacterDatabase"/> keep what lives in the process together (the ban grace, the sweep schedule: see <see cref="ProcessMemory"/>): called by the pool right after the lane is made, before any call.</summary>
        internal void ShareProcessMemory(ProcessMemory shared) => process = shared ?? throw new ArgumentNullException(nameof(shared));

        /// <summary>What a restart of the process forgets (a fresh ban grace, a new sweep schedule: see <see cref="ProcessMemory"/>); the data stays. INTERNAL, for the tests.</summary>
        internal void ForgetProcessState() => process.Forget();
        private readonly AuditBudget refusalBudget;
        /// <summary>The node's free-form audit lines have a budget of their own: a flood of them cannot hide the database's own record of a refused write.</summary>
        private readonly NodeAuditDoor nodeAuditBudget;
        private DbConnection connection;
        private bool disposed;
        private long boundHubEpoch;

        public string ProviderName => pg ? "postgresql" : "sqlite";

        /// <summary>Audit lines dropped because a flood exceeded the per-second budget (see <see cref="StoragePolicy.AuditLinesPerSecond"/>).</summary>
        public long AuditDropped { get { lock (gate) return refusalBudget.Dropped + nodeAuditBudget.Dropped; } }

        public SqlCharacterDatabase(SqlOptions options)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            pg = options.Dialect == SqlDialectKind.PostgreSql;
            if (pg && options.ConnectionFactory == null && !options.AllowInsecureTransport && Environment.GetEnvironmentVariable("SM_DB_ALLOW_INSECURE") != "1")
            {
                string transport = ConnectionStrings.TlsProblem(options.ConnectionString);
                if (transport != null)
                    throw new InvalidOperationException(transport); // every password hash, token hash and transfer hash of the game crosses this link
            }
            policy = (options.Policy ?? new StoragePolicy()).Clone();
            refusalBudget = new AuditBudget(policy.AuditLinesPerSecond);
            nodeAuditBudget = new NodeAuditDoor(policy.AuditLinesPerSecond);
            lock (gate)
            {
                try
                {
                    Connection(); // fail early, with the reason
                    if (options.CreateSchema)
                        EnsureSchema();
                    if (!options.SkipSchemaCheck)
                        CheckSchemaVersion();
                }
                catch
                {
                    DropConnection(); // nobody can dispose an instance whose constructor threw: do not leak the connection
                    disposed = true;
                    throw;
                }
            }
        }

        // ================================================================== drivers
        /// <summary>Finds the ADO.NET driver of a dialect by name (no compile-time reference). Null when it is not installed.</summary>
        public static DbProviderFactory FindDriver(SqlDialectKind dialect, out string tried)
        {
            string[] names = dialect == SqlDialectKind.PostgreSql
                ? new[] { "Npgsql.NpgsqlFactory, Npgsql" }
                : new[] { "Microsoft.Data.Sqlite.SqliteFactory, Microsoft.Data.Sqlite", "Mono.Data.Sqlite.SqliteFactory, Mono.Data.Sqlite", "System.Data.SQLite.SQLiteFactory, System.Data.SQLite" };
            tried = string.Join(", ", names);
            foreach (string name in names)
            {
                Type t;
                try { t = Type.GetType(name, false); }
                catch (Exception) { t = null; }
                if (t == null)
                    continue;
                object instance = null;
                FieldInfo f = t.GetField("Instance", BindingFlags.Public | BindingFlags.Static);
                if (f != null)
                    instance = f.GetValue(null);
                else
                {
                    PropertyInfo p = t.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                    if (p != null)
                        instance = p.GetValue(null, null);
                }
                if (instance is DbProviderFactory factory)
                    return factory;
            }
            return null;
        }

        /// <summary>Is the driver of <paramref name="dialect"/> installed?</summary>
        public static bool IsDriverAvailable(SqlDialectKind dialect) => FindDriver(dialect, out _) != null;

        private DbConnection Connection()
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(SqlCharacterDatabase));
            if (connection != null && connection.State == ConnectionState.Open)
                return connection;
            DropConnection();
            try
            {
                DbConnection c;
                if (options.ConnectionFactory != null)
                    c = options.ConnectionFactory();
                else
                {
                    DbProviderFactory factory = FindDriver(options.Dialect, out string tried);
                    if (factory == null)
                        throw new DbUnavailableException(
                            (pg ? "PostgreSQL" : "SQLite") + " needs its ADO.NET driver, which is not installed: put one of these in Assets/Plugins (" + tried + ").");
                    c = factory.CreateConnection();
                    if (c == null)
                        throw new DbUnavailableException("The database driver could not make a connection.");
                    c.ConnectionString = options.ConnectionString;
                }
                c.Open();
                connection = c;
                if (!pg)
                {
                    Exec("PRAGMA journal_mode=WAL");
                    Exec("PRAGMA synchronous=FULL");
                    Exec("PRAGMA busy_timeout=10000");
                }
                return connection;
            }
            catch (DbUnavailableException)
            {
                DropConnection();
                throw;
            }
            catch (Exception e)
            {
                DropConnection();
                throw new DbUnavailableException("Could not connect to the " + ProviderName + " database: " + e.Message, e);
            }
        }

        private void DropConnection()
        {
            try { if (connection != null) connection.Dispose(); } catch (Exception) { }
            connection = null;
        }

        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                // a connection that is disposed in the middle of a transaction (a failed operation, an interrupted migration) must not go back into the driver's pool still holding it (and, in SQLite,
                // the write lock): the server would end the transaction when the connection drops, and so does this
                TryRollback();
                DropConnection();
            }
        }

        // ================================================================== plumbing
        private DbCommand Command(string sql, params object[] nameValuePairs)
        {
            DbConnection c = connection ?? Connection();
            DbCommand cmd = c.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = Math.Max(1, options.CommandTimeoutSeconds);
            for (int i = 0; i + 1 < nameValuePairs.Length; i += 2)
            {
                DbParameter p = cmd.CreateParameter();
                p.ParameterName = "@" + (string)nameValuePairs[i];
                object v = nameValuePairs[i + 1];
                if (v == null) v = "";
                else if (v is bool b) v = b ? 1 : 0;
                p.Value = v;
                cmd.Parameters.Add(p);
            }
            return cmd;
        }

        private int Exec(string sql, params object[] nameValuePairs)
        {
            using (DbCommand cmd = Command(sql, nameValuePairs))
                return cmd.ExecuteNonQuery();
        }

        private object Scalar(string sql, params object[] nameValuePairs)
        {
            using (DbCommand cmd = Command(sql, nameValuePairs))
                return cmd.ExecuteScalar();
        }

        /// <summary>
        /// SQLite only: closes the idle connections the driver keeps in its pool (<c>ClearAllPools</c>, found by name: no compile-time reference to a driver). A pooled connection that went back to the pool
        /// with its transaction open keeps the write lock for every later writer of the process; closing it ends the transaction.
        /// </summary>
        private void ClearSqlitePools()
        {
            try
            {
                DbProviderFactory factory = FindDriver(SqlDialectKind.Sqlite, out _);
                if (factory == null)
                    return;
                foreach (Type t in factory.GetType().Assembly.GetTypes())
                    if (t.Name == "SqliteConnection" || t.Name == "SQLiteConnection")
                    {
                        MethodInfo clear = t.GetMethod("ClearAllPools", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                        if (clear != null)
                        {
                            clear.Invoke(null, null);
                            return;
                        }
                    }
            }
            catch (Exception)
            {
                // best effort: the connection is dropped either way
            }
        }

        private void TryRollback()
        {
            try
            {
                if (connection != null && connection.State == ConnectionState.Open)
                    using (DbCommand cmd = Command("ROLLBACK"))
                        cmd.ExecuteNonQuery();
            }
            catch (Exception)
            {
                DropConnection(); // a connection in an unknown transaction state is not reused
            }
        }

        /// <summary>One transaction: <paramref name="work"/> runs inside it, with the connection locked to this thread.</summary>
        private T InTransaction<T>(bool write, Func<T> work, bool consistentRead = false)
        {
            lock (gate)
            {
                DbConnection c = Connection();
                try
                {
                    // consistentRead: a writing transaction that must see ONE state of the data for all of its reads (PostgreSQL: repeatable read; SQLite's writer is alone already)
                    Exec(write ? (pg ? (consistentRead ? "BEGIN ISOLATION LEVEL REPEATABLE READ" : "BEGIN") : "BEGIN IMMEDIATE") : (pg ? "BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY" : "BEGIN"));
                }
                catch (Exception e)
                {
                    DropConnection();
                    throw new DbUnavailableException("The database could not start a transaction: " + e.Message, e);
                }
                T result;
                try
                {
                    result = work();
                }
                catch (Exception e)
                {
                    TryRollback();
                    if (e is DbUnavailableException)
                        throw;
                    if (IsDataError(e))
                        throw new DbRejectedException("The database refused the data of a statement: " + e.Message, e);
                    if (e is DbException || e is InvalidOperationException || e is TimeoutException || e is System.IO.IOException)
                        throw new DbUnavailableException("The database failed: " + e.Message, e);
                    throw;
                }
                try
                {
                    Exec("COMMIT");
                }
                catch (Exception e)
                {
                    // The commit may or may not have been made: the caller must look before it repeats anything. The connection may still hold the transaction (and, in SQLite, the write
                    // lock): with the driver's own pool a disposed connection goes back to the pool in that state, so end the transaction first (the error of that is ignored).
                    TryRollback();
                    DropConnection();
                    if (!pg)
                        ClearSqlitePools();   // a connection that was already closed mid-transaction cannot be rolled back, and the driver's pool would hand it out again holding the write lock
                    throw new DbUnavailableException("The database did not answer the commit: " + e.Message, e, true);
                }
                return result;
            }
        }

        /// <summary>
        /// A statement-level data error, not an outage: an encoder fault (an unpaired surrogate has no UTF-8 form) or a data exception (PostgreSQL class 22: a NUL in text, an out-of-range value).
        /// </summary>
        private static bool IsDataError(Exception e)
        {
            for (Exception x = e; x != null; x = x.InnerException)
            {
                if (x is System.Text.EncoderFallbackException)
                    return true;
                PropertyInfo state = x.GetType().GetProperty("SqlState");
                if (state != null && (Convert.ToString(state.GetValue(x, null)) ?? "").StartsWith("22", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static long L(DbDataReader r, int i) => Convert.ToInt64(r.GetValue(i), CultureInfo.InvariantCulture);

        private static string S(DbDataReader r, int i)
        {
            object v = r.GetValue(i);
            return v == null || v is DBNull ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static byte[] B(DbDataReader r, int i)
        {
            object v = r.GetValue(i);
            return v is byte[] bytes ? bytes : new byte[0];
        }

        private static bool IsUniqueViolation(Exception e)
        {
            for (Exception x = e; x != null; x = x.InnerException)
            {
                PropertyInfo state = x.GetType().GetProperty("SqlState");
                if (state != null && Convert.ToString(state.GetValue(x, null)) == "23505")
                    return true;
                PropertyInfo code = x.GetType().GetProperty("SqliteErrorCode");
                if (code != null && Convert.ToInt32(code.GetValue(x, null)) == 19)
                    return true;
                string m = x.Message ?? "";
                if (m.IndexOf("UNIQUE constraint", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("duplicate key", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        /// <summary>The length in BYTES of a text column, in this dialect.</summary>
        private string ByteLength(string column) => pg ? "octet_length(" + column + ")" : "length(CAST(" + column + " AS BLOB))";

        private static int Batch(int maxBatch) => Math.Max(1, Math.Min(maxBatch, 10_000));

        // ---- generations
        private sealed class Gens
        {
            private readonly SqlCharacterDatabase db;
            private readonly Dictionary<string, long> cache = new Dictionary<string, long>(StringComparer.Ordinal);

            public Gens(SqlCharacterDatabase db)
            {
                this.db = db;
            }

            public long Of(string serverId)
            {
                if (serverId == null)
                    return 0;
                if (cache.TryGetValue(serverId, out long g))
                    return g;
                using (DbCommand cmd = db.Command("SELECT generation FROM sm_hosts WHERE server_id = @s", "s", serverId))
                {
                    object v = cmd.ExecuteScalar();
                    g = v == null || v is DBNull ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture);
                }
                cache[serverId] = g;
                return g;
            }
        }

        // ---- the hub epoch: another hub has claimed the database since this instance did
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

        private long MetaLong(string key)
        {
            object v = Scalar("SELECT value FROM sm_meta WHERE key = @k", "k", key);
            return v != null && !(v is DBNull) && long.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : 0L;
        }

        private string MetaText(string key)
        {
            object v = Scalar("SELECT value FROM sm_meta WHERE key = @k", "k", key);
            return v == null || v is DBNull ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Adds one to a number kept in sm_meta in a single statement (the statement locks the row and reads its latest value, so two connections doing it at once get two different results; a
        /// read followed by a write would give both the same). Read the result back in the same transaction.
        /// </summary>
        private void IncrementMeta(string key)
        {
            Exec("INSERT INTO sm_meta (key, value) VALUES (@k, '1') ON CONFLICT (key) DO UPDATE SET value = CAST(CAST(sm_meta.value AS " + (pg ? "BIGINT" : "INTEGER") + ") + 1 AS TEXT)", "k", key);
        }

        /// <summary>Raises a number kept in sm_meta to at least <paramref name="floor"/> in a single statement (never lowers it, whatever else runs at the same time).</summary>
        private void RaiseMeta(string key, long floor)
        {
            string max = pg ? "GREATEST" : "MAX";
            string num = pg ? "BIGINT" : "INTEGER";
            Exec("INSERT INTO sm_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO UPDATE SET value = CAST(" + max + "(CAST(sm_meta.value AS " + num + "), " + floor.ToString(CultureInfo.InvariantCulture) + ") AS TEXT)",
                "k", key, "v", floor.ToString(CultureInfo.InvariantCulture));
        }

        private void PutMeta(string key, string value)
        {
            Exec("INSERT INTO sm_meta (key, value) VALUES (@k, @v) ON CONFLICT (key) DO UPDATE SET value = excluded.value", "k", key, "v", value);
        }

        // ---- character rows
        private const string HeaderColumns =
            "id, account_id, name, name_key, created_ms, last_played_ms, deleted_ms, version, epoch, last_nonce, last_transfer_id, " +
            "lease_server, lease_generation, lease_realm, lease_state, lease_expires_ms, " +
            "xfer_id, xfer_from_server, xfer_from_generation, xfer_from_realm, xfer_to_server, xfer_to_realm, xfer_created_ms, xfer_expires_ms, xfer_version, " +
            "xfer_secret_hash, xfer_state, xfer_to_generation, redeemed_by_binding, redeemed_by_node, redeemed_by_conn, redeemed_ms";

        private static CharacterRecord ReadHeader(DbDataReader r)
        {
            var c = new CharacterRecord
            {
                Id = S(r, 0), AccountId = S(r, 1), Name = S(r, 2), NameKey = S(r, 3), CreatedMs = L(r, 4), LastPlayedMs = L(r, 5), DeletedMs = L(r, 6),
                Version = L(r, 7), Epoch = L(r, 8), LastNonce = S(r, 9), LastTransferId = S(r, 10),
            };
            var state = (LeaseState)(int)L(r, 14);
            if (state != LeaseState.None)
                c.Lease = new LeaseInfo { Host = new HostRef(S(r, 11), L(r, 12), S(r, 13)), Epoch = c.Epoch, State = state, ExpiresMs = L(r, 15) };
            if (S(r, 16).Length > 0)
            {
                var t = new TransferInfo
                {
                    Id = S(r, 16), From = new HostRef(S(r, 17), L(r, 18), S(r, 19)), ToServer = S(r, 20), ToRealm = S(r, 21),
                    CreatedMs = L(r, 22), ExpiresMs = L(r, 23), Version = L(r, 24),
                    SecretHash = S(r, 25), State = (TransferState)(int)L(r, 26), ToGeneration = L(r, 27),
                    RedeemedBinding = S(r, 28), RedeemedNode = S(r, 29), RedeemedConn = L(r, 30), RedeemedMs = L(r, 31),
                };
                if (t.State == TransferState.None)
                    t.State = TransferState.Begun;
                if (t.State == TransferState.Accepted || t.State == TransferState.Aborted)
                    c.LastTransfer = t;
                else
                    c.Transfer = t;
            }
            return c;
        }

        /// <summary>The character's header, locked for this transaction (null when there is none).</summary>
        private CharacterRecord LoadHeader(string id)
        {
            using (DbCommand cmd = Command("SELECT " + HeaderColumns + " FROM sm_characters WHERE id = @id" + (pg ? " FOR UPDATE" : ""), "id", id ?? ""))
            using (DbDataReader r = cmd.ExecuteReader())
                return r.Read() ? ReadHeader(r) : null;
        }

        /// <summary>The character a transfer id belongs to (pending or the last that ended), locked for this transaction.</summary>
        private CharacterRecord LoadHeaderByTransfer(string transferId)
        {
            using (DbCommand cmd = Command("SELECT " + HeaderColumns + " FROM sm_characters WHERE xfer_id = @t" + (pg ? " FOR UPDATE" : ""), "t", transferId ?? ""))
            using (DbDataReader r = cmd.ExecuteReader())
                return r.Read() ? ReadHeader(r) : null;
        }

        private void StoreHeader(CharacterRecord c)
        {
            LeaseInfo l = c.Lease;
            TransferInfo t = c.Transfer ?? c.LastTransfer;
            Exec("UPDATE sm_characters SET account_id=@account_id, name=@name, name_key=@name_key, created_ms=@created_ms, last_played_ms=@last_played_ms, " +
                 "deleted_ms=@deleted_ms, version=@version, epoch=@epoch, last_nonce=@last_nonce, last_transfer_id=@last_transfer_id, " +
                 "lease_server=@lease_server, lease_generation=@lease_generation, lease_realm=@lease_realm, lease_state=@lease_state, lease_expires_ms=@lease_expires_ms, " +
                 "xfer_id=@xfer_id, xfer_from_server=@xfer_from_server, xfer_from_generation=@xfer_from_generation, xfer_from_realm=@xfer_from_realm, " +
                 "xfer_to_server=@xfer_to_server, xfer_to_realm=@xfer_to_realm, xfer_created_ms=@xfer_created_ms, xfer_expires_ms=@xfer_expires_ms, xfer_version=@xfer_version, " +
                 "xfer_secret_hash=@xfer_secret_hash, xfer_state=@xfer_state, xfer_to_generation=@xfer_to_generation, redeemed_by_binding=@redeemed_by_binding, " +
                 "redeemed_by_node=@redeemed_by_node, redeemed_by_conn=@redeemed_by_conn, redeemed_ms=@redeemed_ms " +
                 "WHERE id=@id",
                "id", c.Id, "account_id", c.AccountId, "name", c.Name, "name_key", c.NameKey, "created_ms", c.CreatedMs, "last_played_ms", c.LastPlayedMs,
                "deleted_ms", c.DeletedMs, "version", c.Version, "epoch", c.Epoch, "last_nonce", c.LastNonce ?? "", "last_transfer_id", c.LastTransferId ?? "",
                "lease_server", l != null ? l.Host.ServerId : "", "lease_generation", l != null ? l.Host.Generation : 0L, "lease_realm", l != null ? l.Host.Realm : "",
                "lease_state", l != null ? (int)l.State : 0, "lease_expires_ms", l != null ? l.ExpiresMs : 0L,
                "xfer_id", t != null ? t.Id : "", "xfer_from_server", t != null ? t.From.ServerId : "", "xfer_from_generation", t != null ? t.From.Generation : 0L,
                "xfer_from_realm", t != null ? t.From.Realm : "", "xfer_to_server", t != null ? t.ToServer : "", "xfer_to_realm", t != null ? t.ToRealm : "",
                "xfer_created_ms", t != null ? t.CreatedMs : 0L, "xfer_expires_ms", t != null ? t.ExpiresMs : 0L, "xfer_version", t != null ? t.Version : 0L,
                "xfer_secret_hash", t != null ? t.SecretHash ?? "" : "", "xfer_state", t != null ? (int)t.State : 0, "xfer_to_generation", t != null ? t.ToGeneration : 0L,
                "redeemed_by_binding", t != null ? t.RedeemedBinding ?? "" : "", "redeemed_by_node", t != null ? t.RedeemedNode ?? "" : "",
                "redeemed_by_conn", t != null ? t.RedeemedConn : 0L, "redeemed_ms", t != null ? t.RedeemedMs : 0L);
        }

        private void InsertHeader(CharacterRecord c)
        {
            Exec("INSERT INTO sm_characters (id, account_id, name, name_key, created_ms, last_played_ms, version) VALUES (@id, @account_id, @name, @name_key, @created_ms, @last_played_ms, @version)",
                "id", c.Id, "account_id", c.AccountId, "name", c.Name, "name_key", c.NameKey, "created_ms", c.CreatedMs, "last_played_ms", c.LastPlayedMs, "version", c.Version);
        }

        private void WriteSections(string characterId, CharacterRecord working, SaveSet set)
        {
            if (set == null)
                return;
            foreach (KeyValuePair<string, string> kv in set.Sections)
            {
                if (kv.Value == null)
                    Exec("DELETE FROM sm_character_sections WHERE character_id = @c AND name = @n", "c", characterId, "n", kv.Key);
                else
                    Exec("INSERT INTO sm_character_sections (character_id, name, data, version) VALUES (@c, @n, @d, @v) " +
                         "ON CONFLICT (character_id, name) DO UPDATE SET data = excluded.data, version = excluded.version",
                        "c", characterId, "n", kv.Key, "d", kv.Value, "v", working.Version);
            }
        }

        private void LoadSections(CharacterRecord c)
        {
            using (DbCommand cmd = Command("SELECT name, data, version FROM sm_character_sections WHERE character_id = @c", "c", c.Id))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    c.Sections[S(r, 0)] = new SectionData { Name = S(r, 0), Data = S(r, 1), Version = L(r, 2) };
        }

        /// <summary>The sizes, in bytes, of the sections stored now (no text is transferred).</summary>
        private Dictionary<string, long> SectionBytes(string characterId)
        {
            var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
            using (DbCommand cmd = Command("SELECT name, " + ByteLength("data") + " FROM sm_character_sections WHERE character_id = @c", "c", characterId))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    sizes[S(r, 0)] = L(r, 1);
            return sizes;
        }

        private WriteContext Ctx(Gens gens, string characterId) => new WriteContext(gens.Of, policy.Sections, () => SectionBytes(characterId), policy.RequireTransferSecret);

        private void InsertAudit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs)
        {
            Exec("INSERT INTO sm_audit (at_ms, kind, character_id, account_id, server_id, detail) VALUES (@at, @k, @c, @a, @s, @d)",
                "at", nowMs, "k", kind ?? "", "c", characterId ?? "", "a", accountId ?? "", "s", serverId ?? "", "d", detail ?? "");
        }

        private bool AccountBanned(string accountId, long nowMs)
        {
            if (string.IsNullOrEmpty(accountId))
                return false;
            using (DbCommand cmd = Command("SELECT banned, banned_until_ms FROM sm_accounts WHERE id = @id", "id", accountId))
            using (DbDataReader r = cmd.ExecuteReader())
                return r.Read() && L(r, 0) != 0 && (L(r, 1) == 0 || L(r, 1) > nowMs);
        }

        // ---- history
        private bool AutosaveDue(long version) => policy.HistoryEveryKthSave > 0 && version % policy.HistoryEveryKthSave == 0;

        /// <summary>The character's sections after <paramref name="set"/> is applied to what is stored (read BEFORE the sections are written).</summary>
        private Dictionary<string, string> PostImage(string characterId, SaveSet set)
        {
            var sections = new Dictionary<string, string>(StringComparer.Ordinal);
            using (DbCommand cmd = Command("SELECT name, data FROM sm_character_sections WHERE character_id = @c", "c", characterId))
            using (DbDataReader r = cmd.ExecuteReader())
                while (r.Read())
                    sections[S(r, 0)] = S(r, 1);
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

        /// <summary>Adds a history row for the character at <paramref name="c"/>'s version (unless that version already has one) and drops the oldest rows beyond the per-character cap.</summary>
        private void AddHistory(CharacterRecord c, IDictionary<string, string> sections, string reason, string serverId, long nowMs)
        {
            if (!HistoryCodec.TryEncode(sections, out byte[] packed))
                return;   // a character far over the size caps (Stage 1 had none): the save is stored, a history row of it could not be read back
            int inserted = Exec("INSERT INTO sm_character_history (character_id, version, at_ms, server_id, epoch, reason, section_count, sections_gz) " +
                                "VALUES (@c, @v, @t, @s, @e, @r, @n, @g) ON CONFLICT (character_id, version) DO NOTHING",
                "c", c.Id, "v", c.Version, "t", nowMs, "s", serverId ?? "", "e", c.Epoch, "r", reason, "n", sections.Count, "g", packed);
            if (inserted > 0)
                Exec("DELETE FROM sm_character_history WHERE character_id = @c AND version <= " +
                     "(SELECT version FROM sm_character_history WHERE character_id = @c ORDER BY version DESC LIMIT 1 OFFSET @m)",
                    "c", c.Id, "m", Math.Max(1, policy.MaxHistoryPerCharacter));
        }

        /// <summary>A refused write that is worth an audit line: a host that does not know it lost the character. Committed on its own, after the refusal's transaction, within the audit budget.</summary>
        private void NoteRefusal(DbStatus status, LeaseToken token, string message, long nowMs)
        {
            if (status != DbStatus.Fenced && status != DbStatus.Frozen && status != DbStatus.TooLarge && status != DbStatus.PolicyViolation)
                return;
            lock (gate)
            {
                if (!refusalBudget.TryTake(nowMs))
                    return;
            }
            try
            {
                string kind = status == DbStatus.Fenced || status == DbStatus.Frozen ? AuditKinds.FencedWrite : AuditKinds.TooLargeRefused;
                InTransaction(true, () =>
                {
                    InsertAudit(kind, token.CharacterId, null, token.Host != null ? token.Host.ServerId : "", status + ": " + AccountRules.Clip(message, policy.MaxAuditDetailChars), nowMs);
                    return true;
                });
            }
            catch (DbUnavailableException)
            {
                // the line is lost with a failing database; the refusal stands
            }
        }

        // ================================================================== authority
        public DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs)
        {
            return InTransaction(true, () =>
            {
                DbStatus? denied = HubEpochRefusal(out string deniedMessage);
                if (denied.HasValue)
                    return DbResult<LeaseGrant>.Fail(denied.Value, deniedMessage);
                CharacterRecord c = LoadHeader(characterId);
                if (c == null)
                    return DbResult<LeaseGrant>.Fail(DbStatus.NotFound, "No such character.");
                var gens = new Gens(this);
                DbStatus s = CharacterRules.Acquire(c, accountId, host, nowMs, ttlMs, gens.Of, AccountBanned(accountId, nowMs), out string voided, out string message);
                if (s != DbStatus.Ok)
                    return DbResult<LeaseGrant>.Fail(s, message);
                StoreHeader(c);
                // the first time the account takes a character into the world is recorded on the account (it takes the account's row lock only that once)
                Exec("UPDATE sm_accounts SET first_entered_ms = @t WHERE id = @a AND first_entered_ms = 0", "t", Math.Max(1, nowMs), "a", accountId);
                if (voided != null)
                    InsertAudit(AuditKinds.LeaseVoided, characterId, accountId, host.ServerId, voided, nowMs);
                InsertAudit(AuditKinds.LeaseGranted, characterId, accountId, host.ServerId, host + " epoch " + c.Epoch, nowMs);
                LoadSections(c);
                return DbResult<LeaseGrant>.Ok(new LeaseGrant { Token = new LeaseToken(characterId, host.Clone(), c.Epoch), Record = c, VoidedLease = voided });
            });
        }

        public DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs)
        {
            return InTransaction(true, () =>
            {
                CharacterRecord c = LoadHeader(token != null ? token.CharacterId : null);
                if (c == null)
                    return DbStatus.NotFound;
                var gens = new Gens(this);
                DbStatus s = CharacterRules.Renew(c, token, nowMs, ttlMs, gens.Of, out _);
                if (s == DbStatus.Ok && banGrace.IsPast(LoadAccount(c.AccountId, false), nowMs))
                    return DbStatus.Banned; // a banned account's character is not kept leased for ever (CH39: the grace has run out)
                if (s == DbStatus.Ok)
                    StoreHeader(c);
                return s;
            });
        }

        public DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
        {
            DbResult<long> result = InTransaction(true, () =>
            {
                CharacterRecord c = LoadHeader(token != null ? token.CharacterId : null);
                if (c == null)
                    return DbResult<long>.Fail(DbStatus.NotFound, "No such character.");
                var gens = new Gens(this);
                DbStatus s = CharacterRules.Save(c, token, expectedVersion, set, nowMs, ttlMs, Ctx(gens, c.Id), out string message);
                if (s != DbStatus.Ok)
                    return DbResult<long>.Fail(s, message);
                if (banGrace.IsPast(LoadAccount(c.AccountId, false), nowMs))
                    return DbResult<long>.Fail(DbStatus.Banned, "The account is banned."); // (the final save of a Release is still taken: see BanGrace)
                StoreHeader(c);
                Dictionary<string, string> image = AutosaveDue(c.Version) ? PostImage(c.Id, set) : null;
                WriteSections(c.Id, c, set);
                if (image != null)
                    AddHistory(c, image, HistoryReasons.Autosave, token.Host.ServerId, nowMs);
                return DbResult<long>.Ok(c.Version);
            });
            if (!result.IsOk)
                NoteRefusal(result.Status, token, result.Message, nowMs);
            return result;
        }

        public DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs)
        {
            DbResult<bool> result = InTransaction(true, () =>
            {
                CharacterRecord c = LoadHeader(token != null ? token.CharacterId : null);
                if (c == null)
                    return DbResult<bool>.Fail(DbStatus.NotFound);
                var gens = new Gens(this);
                DbStatus s = CharacterRules.Release(c, token, expectedVersion, finalSet, nowMs, Ctx(gens, c.Id), out string message);
                if (s != DbStatus.Ok)
                    return DbResult<bool>.Fail(s, message);
                StoreHeader(c);
                Dictionary<string, string> image = PostImage(c.Id, finalSet);
                WriteSections(c.Id, c, finalSet);
                AddHistory(c, image, HistoryReasons.Release, token.Host.ServerId, nowMs);
                InsertAudit(AuditKinds.LeaseReleased, c.Id, c.AccountId, token.Host.ServerId, token.Host + " epoch " + token.Epoch, nowMs);
                return DbResult<bool>.Ok(true);
            });
            if (!result.IsOk)
                NoteRefusal(result.Status, token, result.Message, nowMs);
            return result.Status;
        }

        public DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
        {
            if (items == null || items.Count == 0)
                return DbResult<List<long>>.Fail(DbStatus.Invalid, "Nothing to save.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < items.Count; i++)
                if (items[i] == null || items[i].Token == null || !seen.Add(items[i].Token.CharacterId ?? ""))
                    return DbResult<List<long>>.Fail(DbStatus.Invalid, "A character appears twice (or an item is empty).", i);
            DbStatus batch = policy.Sections.CheckBatch(items.Count, out string batchMessage);
            if (batch != DbStatus.Ok)
                return DbResult<List<long>>.Fail(batch, batchMessage);
            DbResult<List<long>> result = InTransaction(true, () =>
            {
                // rows are locked in one fixed order, whatever the order of the items, so two trades can never deadlock
                var order = new List<string>(seen);
                order.Sort(StringComparer.Ordinal);
                var headers = new Dictionary<string, CharacterRecord>(StringComparer.Ordinal);
                foreach (string id in order)
                    headers[id] = LoadHeader(id);
                var gens = new Gens(this);
                for (int i = 0; i < items.Count; i++)
                {
                    SaveItem item = items[i];
                    CharacterRecord c = headers[item.Token.CharacterId ?? ""];
                    if (c == null)
                        return DbResult<List<long>>.Fail(DbStatus.NotFound, "No such character.", i);
                    DbStatus s = CharacterRules.Save(c, item.Token, item.ExpectedVersion, item.Set, nowMs, ttlMs, Ctx(gens, c.Id), out string message);
                    if (s != DbStatus.Ok)
                        return DbResult<List<long>>.Fail(s, message, i);
                    if (banGrace.IsPast(LoadAccount(c.AccountId, false), nowMs))
                        return DbResult<List<long>>.Fail(DbStatus.Banned, "The account is banned.", i);
                }
                var versions = new List<long>(items.Count);
                var who = new StringBuilder();
                for (int i = 0; i < items.Count; i++)
                {
                    CharacterRecord c = headers[items[i].Token.CharacterId];
                    StoreHeader(c);
                    Dictionary<string, string> image = PostImage(c.Id, items[i].Set);
                    WriteSections(c.Id, c, items[i].Set);
                    AddHistory(c, image, HistoryReasons.Trade, items[i].Token.Host.ServerId, nowMs);
                    versions.Add(c.Version);
                    if (who.Length > 0) who.Append(", ");
                    who.Append(c.Id).Append('@').Append(c.Version);
                }
                CharacterRecord first = headers[items[0].Token.CharacterId];
                InsertAudit(AuditKinds.AtomicSave, first.Id, first.AccountId, items[0].Token.Host.ServerId, who.ToString(), nowMs);
                return DbResult<List<long>>.Ok(versions);
            });
            if (!result.IsOk && result.Index >= 0 && result.Index < items.Count)
                NoteRefusal(result.Status, items[result.Index].Token, result.Message, nowMs);
            return result;
        }

        // ================================================================== transfers
        public DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection)
        {
            string transferId = protection != null && !string.IsNullOrEmpty(protection.TransferId) ? protection.TransferId : Ids.New();
            if (protection != null && !string.IsNullOrEmpty(protection.TransferId) && !Ids.IsWellFormed(protection.TransferId))
                return DbResult<TransferTicket>.Fail(DbStatus.Invalid, "a transfer id is 32 lower-case hex digits");
            DbResult<TransferTicket> result;
            try
            {
                result = BeginTransferInTransaction(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, protection, transferId);
            }
            catch (DbUnavailableException e) when (!e.OutcomeUnknown && IsUniqueViolation(e))
            {
                // another connection began a transfer with this id first (the unique index decided): the check below read it too early
                result = DbResult<TransferTicket>.Fail(DbStatus.Invalid, "that transfer id was used before");
            }
            if (!result.IsOk)
                NoteRefusal(result.Status, token, result.Message, nowMs);
            return result;
        }

        private DbResult<TransferTicket> BeginTransferInTransaction(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection, string transferId)
        {
            return InTransaction(true, () =>
            {
                CharacterRecord c = LoadHeader(token != null ? token.CharacterId : null);
                if (c == null)
                    return DbResult<TransferTicket>.Fail(DbStatus.NotFound, "No such character.");
                if (Scalar("SELECT 1 FROM sm_characters WHERE xfer_id = @t", "t", transferId) != null)
                    return DbResult<TransferTicket>.Fail(DbStatus.Invalid, "that transfer id was used before");
                var gens = new Gens(this);
                DbStatus s = CharacterRules.BeginTransfer(c, token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, Ctx(gens, c.Id), transferId, protection != null ? protection.SecretHash : "", out string message);
                if (s != DbStatus.Ok)
                    return DbResult<TransferTicket>.Fail(s, message);
                StoreHeader(c);
                Dictionary<string, string> image = PostImage(c.Id, finalSet);
                WriteSections(c.Id, c, finalSet);
                AddHistory(c, image, HistoryReasons.Begin, token.Host.ServerId, nowMs);
                InsertAudit(AuditKinds.TransferBegun, c.Id, c.AccountId, token.Host.ServerId,
                    $"{transferId} {token.Host} -> {dest.ServerId}#{dest.Generation}/{dest.Realm} at v{c.Version}", nowMs);
                return DbResult<TransferTicket>.Ok(new TransferTicket
                {
                    TransferId = transferId, CharacterId = c.Id, From = token.Host.Clone(), ToServer = dest.ServerId, ToRealm = dest.Realm,
                    ExpiresMs = c.Transfer.ExpiresMs, Version = c.Version, ToGeneration = c.Transfer.ToGeneration, State = TransferState.Begun,
                });
            });
        }

        public DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash)
        {
            return InTransaction(true, () =>
            {
                DbStatus? denied = HubEpochRefusal(out string deniedMessage);
                if (denied.HasValue)
                    return DbResult<LeaseGrant>.Fail(denied.Value, deniedMessage);
                CharacterRecord c = LoadHeader(characterId);
                if (c == null)
                    return DbResult<LeaseGrant>.Fail(DbStatus.NotFound, "No such character.");
                var gens = new Gens(this);
                DbStatus s = CharacterRules.AcceptTransfer(c, transferId, destHost, nowMs, ttlMs, presentedHash, policy.RequireTransferSecret, gens.Of, out bool replay, out string message);
                if (s != DbStatus.Ok)
                    return DbResult<LeaseGrant>.Fail(s, message);
                if (!replay)
                {
                    StoreHeader(c);
                    InsertAudit(AuditKinds.TransferAccepted, characterId, c.AccountId, destHost.ServerId, $"{transferId} -> {destHost} epoch {c.Epoch}", nowMs);
                }
                LoadSections(c);
                return DbResult<LeaseGrant>.Ok(new LeaseGrant { Token = new LeaseToken(characterId, destHost.Clone(), c.Lease.Epoch), Record = c });
            });
        }

        public DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs)
        {
            DbResult<LeaseGrant> result = InTransaction(true, () =>
            {
                DbStatus? denied = HubEpochRefusal(out string deniedMessage);
                if (denied.HasValue)
                    return DbResult<LeaseGrant>.Fail(denied.Value, deniedMessage);
                CharacterRecord c = LoadHeader(token != null ? token.CharacterId : null);
                if (c == null)
                    return DbResult<LeaseGrant>.Fail(DbStatus.NotFound, "No such character.");
                var gens = new Gens(this);
                DbStatus s = CharacterRules.AbortTransfer(c, token, transferId, nowMs, ttlMs, gens.Of, out string message);
                if (s != DbStatus.Ok)
                    return DbResult<LeaseGrant>.Fail(s, message);
                StoreHeader(c);
                InsertAudit(AuditKinds.TransferAborted, c.Id, c.AccountId, token.Host.ServerId, $"{transferId} back to {token.Host} epoch {c.Epoch}", nowMs);
                LoadSections(c);
                return DbResult<LeaseGrant>.Ok(new LeaseGrant { Token = new LeaseToken(c.Id, token.Host.Clone(), c.Epoch), Record = c });
            });
            if (!result.IsOk)
                NoteRefusal(result.Status, token, result.Message, nowMs);
            return result;
        }

        // ================================================================== reads
        public CharacterRecord GetCharacter(string characterId)
        {
            return InTransaction(false, () =>
            {
                CharacterRecord c = LoadHeaderNoLock(characterId);
                if (c == null || c.IsDeleted)
                    return null;
                LoadSections(c);
                return c;
            });
        }

        public CharacterRecord GetCharacterHeader(string characterId)
        {
            return InTransaction(false, () =>
            {
                CharacterRecord c = LoadHeaderNoLock(characterId);
                return c == null || c.IsDeleted ? null : c;
            });
        }

        private CharacterRecord LoadHeaderNoLock(string id)
        {
            using (DbCommand cmd = Command("SELECT " + HeaderColumns + " FROM sm_characters WHERE id = @id", "id", id ?? ""))
            using (DbDataReader r = cmd.ExecuteReader())
                return r.Read() ? ReadHeader(r) : null;
        }

        // ================================================================== audit
        public void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs)
        {
            bool reserved = AuditKinds.IsReserved(kind);
            lock (gate)
            {
                // a node may not write the kinds the database writes itself; the attempt is evidence (from the database's own budget, with no server id of the caller's choosing)
                if (!(reserved ? refusalBudget.TryTake(nowMs) : nodeAuditBudget.TryTake(kind, serverId, nowMs)))
                    return;
            }
            InTransaction(true, () =>
            {
                if (reserved)
                    InsertAudit(AuditKinds.AuditRefused, characterId, null, "", "reserved kind '" + AccountRules.Clip(kind, 32) + "' from '" + AccountRules.Clip(serverId, 32) + "'", nowMs);
                else
                    InsertAudit(AccountRules.Clip(kind, policy.MaxAuditKindChars), characterId, accountId, serverId, AccountRules.Clip(detail, policy.MaxAuditDetailChars), nowMs);
                return true;
            });
        }

        public List<AuditEntry> ReadAudit(int max, string characterId)
        {
            return InTransaction(false, () =>
            {
                var list = new List<AuditEntry>();
                string sql = "SELECT id, at_ms, kind, character_id, account_id, server_id, detail FROM sm_audit " +
                             (characterId != null ? "WHERE character_id = @c " : "") + "ORDER BY id DESC LIMIT @m";
                using (DbCommand cmd = characterId != null ? Command(sql, "c", characterId, "m", Math.Max(1, max)) : Command(sql, "m", Math.Max(1, max)))
                using (DbDataReader r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(new AuditEntry { Id = L(r, 0), AtMs = L(r, 1), Kind = S(r, 2), CharacterId = S(r, 3), AccountId = S(r, 4), ServerId = S(r, 5), Detail = S(r, 6) });
                return list;
            });
        }
    }
}
