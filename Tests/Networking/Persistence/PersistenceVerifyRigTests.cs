#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Adversarial verification of persistence v2 (data integrity, chaos, mutation lens). Shared plumbing: a database of any provider kind, with the means to open a second handle on the same data,
    /// reopen it, damage it from outside and open a raw connection. Every test of the PersistenceVerify*Tests files is named Verify_* and is meant to FAIL when it proves a defect.
    /// </summary>
    public sealed class VRig : IDisposable
    {
        public const string Memory = "mem";
        public const string File = "file";
        public const string Sqlite = "sqlite";
        public const string Postgres = "pg";
        public const string PoolSqlite = "pool-sqlite";
        public const string PoolPostgres = "pool-pg";

        public static readonly string[] AllKinds = { Memory, File, Sqlite, Postgres, PoolSqlite, PoolPostgres };

        public readonly string Kind;
        public IHubDatabase Db;
        private readonly StoragePolicy policy;
        private long compactAt;
        private string folder;
        private string sqliteFile;
        private string connection;
        private readonly List<IDisposable> extra = new List<IDisposable>();

        public bool IsSql => Kind != Memory && Kind != File;
        public bool IsPostgres => Kind == Postgres || Kind == PoolPostgres;
        public bool IsPooled => Kind == PoolSqlite || Kind == PoolPostgres;

        private VRig(string kind, StoragePolicy policy)
        {
            Kind = kind;
            this.policy = policy;
        }

        public static bool PostgresAvailable => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SM_TEST_POSTGRES")) && SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql);

        public static VRig Open(string kind, StoragePolicy policy = null, long compactAtBytes = 0)
        {
            var rig = new VRig(kind, policy) { compactAt = compactAtBytes };
            switch (kind)
            {
                case Memory:
                    rig.Db = LocalFileDatabase.OpenInMemory(policy);
                    break;
                case File:
                    rig.folder = Path.Combine(Path.GetTempPath(), "sm-verify-" + Guid.NewGuid().ToString("N"));
                    rig.Db = LocalFileDatabase.Open(rig.folder, rig.FileOptions());
                    break;
                case Sqlite:
                case PoolSqlite:
                    if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                        Assert.Ignore("No SQLite driver.");
                    rig.sqliteFile = Path.Combine(Path.GetTempPath(), "sm-verify-" + Guid.NewGuid().ToString("N") + ".db");
                    rig.Db = rig.OpenSql();
                    break;
                case Postgres:
                case PoolPostgres:
                    if (!PostgresAvailable)
                        Assert.Ignore("Set SM_TEST_POSTGRES (and have Npgsql) to run the PostgreSQL verification.");
                    rig.connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
                    SqlCharacterDatabase.DropAll(rig.Options());
                    rig.Db = rig.OpenSql();
                    break;
                default:
                    throw new ArgumentException(kind);
            }
            return rig;
        }

        private LocalFileOptions FileOptions()
        {
            var o = new LocalFileOptions { FlushToDisk = false, Policy = policy };
            if (compactAt > 0)
                o.CompactAtBytes = compactAt;
            return o;
        }

        public SqlOptions Options() => new SqlOptions
        {
            Dialect = IsPostgres ? SqlDialectKind.PostgreSql : SqlDialectKind.Sqlite,
            ConnectionString = IsPostgres ? connection : "Data Source=" + sqliteFile,
            Policy = policy,
        };

        private IHubDatabase OpenSql()
        {
            if (!IsPooled)
                return new SqlCharacterDatabase(Options());
            using (new SqlCharacterDatabase(Options())) { }   // the schema is made once, before the lanes open
            return new PooledCharacterDatabase(i => new SqlCharacterDatabase(Options()), new PoolOptions { Lanes = 3, OpDeadlineMs = 20_000 });
        }

        /// <summary>Another independent handle on the same data (SQL only: its own connection); null for the local-file providers.</summary>
        public IHubDatabase Second()
        {
            if (!IsSql)
                return null;
            var db = new SqlCharacterDatabase(Options());
            extra.Add(db);
            return db;
        }

        /// <summary>
        /// The database closed and opened again on the same data (a clean restart); in memory the data stays what it is, and what only lives in the process (the ban grace, see BanGrace) is forgotten, as a
        /// restart of the process would forget it.
        /// </summary>
        public void Reopen()
        {
            if (Kind == Memory)
            {
                ((LocalFileDatabase)Db).ForgetProcessState();
                return;
            }
            Db.Dispose();
            if (Kind == File)
                Db = LocalFileDatabase.Open(folder, FileOptions());
            else
                Db = OpenSql();
        }

        /// <summary>
        /// A restart of the process of this provider as seen from outside (what only lives in the process is forgotten, the data stays): a kill for the local-file one, a reopen for the pooled one, and the
        /// cheap form of it (the same forgetting, no new connection) for the others. The differential simulation restarts every provider at the moment one of them restarts, so that they keep the same history.
        /// </summary>
        public void RestartProcess()
        {
            if (Kind == File)
                Kill();
            else if (Kind == Memory)
                ((LocalFileDatabase)Db).ForgetProcessState();
            else if (Db is SqlCharacterDatabase sql)
                sql.ForgetProcessState();
            else
                Reopen();
        }

        /// <summary>A kill: nothing flushed, nothing compacted (the local-file provider); a plain reopen for the rest.</summary>
        public void Kill()
        {
            if (Kind == File)
            {
                ((LocalFileDatabase)Db).Abandon();
                Db = LocalFileDatabase.Open(folder, FileOptions());
            }
            else
                Reopen();
        }

        public string Folder => folder;

        public DbConnection OpenRaw()
        {
            DbProviderFactory f = SqlCharacterDatabase.FindDriver(IsPostgres ? SqlDialectKind.PostgreSql : SqlDialectKind.Sqlite, out _);
            DbConnection c = f.CreateConnection();
            c.ConnectionString = IsPostgres ? connection : "Data Source=" + sqliteFile;
            c.Open();
            if (!IsPostgres)
                using (DbCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA busy_timeout=10000";
                    cmd.ExecuteNonQuery();
                }
            return c;
        }

        public void RawExec(string sql)
        {
            using (DbConnection c = OpenRaw())
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        public void Dispose()
        {
            try { if (Db != null) Db.Dispose(); } catch (Exception) { }
            foreach (IDisposable d in extra)
                try { d.Dispose(); } catch (Exception) { }
            try { if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception) { }
            if (folder != null)
                try
                {
                    string parent = Path.GetDirectoryName(folder) ?? "";
                    foreach (string bak in Directory.GetDirectories(parent, Path.GetFileName(folder) + ".bak-*"))
                        try { Directory.Delete(bak, true); } catch (Exception) { }
                }
                catch (Exception) { }
            if (sqliteFile != null)
                foreach (string f in new[] { sqliteFile, sqliteFile + "-wal", sqliteFile + "-shm" })
                    try { if (System.IO.File.Exists(f)) System.IO.File.Delete(f); } catch (Exception) { }
        }
    }

    /// <summary>The small vocabulary every verification test uses (a virtual clock, accounts, characters, saves, hand-offs with a secret).</summary>
    public sealed class VWorld
    {
        public const long Ttl = 30_000;
        public readonly ManualClock Clock = new ManualClock();
        public IHubDatabase Db;
        private readonly Dictionary<string, long> generations = new Dictionary<string, long>();

        public VWorld(IHubDatabase db)
        {
            Db = db;
        }

        public HostRef Host(string server, string realm)
        {
            if (!generations.TryGetValue(server, out long g))
            {
                g = Db.RegisterHost(server, Clock.NowMs);
                generations[server] = g;
            }
            return new HostRef(server, g, realm);
        }

        public HostRef Restart(string server, string realm)
        {
            long g = Db.RegisterHost(server, Clock.NowMs);
            generations[server] = g;
            return new HostRef(server, g, realm);
        }

        public AccountRecord Account(string name)
        {
            DbResult<AccountRecord> r = Db.CreateAccount(name, "hash-" + name, Clock.NowMs);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        public CharacterRecord Char(AccountRecord a, string name, string inventory = "{}", int max = 0)
        {
            DbResult<CharacterRecord> r = Db.CreateCharacter(a.Id, name, Sections("inventory", inventory, "card", name), max, Clock.NowMs);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        public LeaseGrant Take(CharacterRecord c, HostRef host)
        {
            DbResult<LeaseGrant> r = Db.AcquireLease(c.Id, c.AccountId, host, Clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        /// <summary>
        /// A short token that is different for every i (0..63) and that no name-skeleton can fold into another one: three letters from three alphabets with no look-alikes (no i/l/o/u/v/r/n/c/d...), so two
        /// names made with different tokens are never the same name to the uniqueness key. (Names made of consecutive letters collide as soon as the skeleton folds i and l.)
        /// </summary>
        public static string Tag(int i) => "" + "bfhk"[i % 4] + "pstz"[(i / 4) % 4] + "mqwx"[(i / 16) % 4];

        public static Dictionary<string, string> Sections(params string[] pairs)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                d[pairs[i]] = pairs[i + 1];
            return d;
        }

        public static SaveSet Set(string nonce, params string[] pairs)
        {
            var s = new SaveSet { Nonce = nonce };
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                s.Sections[pairs[i]] = pairs[i + 1];
            return s;
        }

        public long SaveOk(LeaseGrant g, long version, string nonce, string section, string data)
        {
            DbResult<long> r = Db.Save(g.Token, version, Set(nonce, section, data), Clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        public sealed class Saga
        {
            public string TransferId = "";
            public byte[] Secret;
            public string Hash = "";
            public TransferTicket Ticket;
            public HostRef Dest;
            public LeaseGrant Source;
            public long Version;
        }

        public Saga BeginProtected(LeaseGrant source, long version, HostRef dest, string secretText = "the-hubs-secret", long ttlMs = Ttl, SaveSet final = null)
        {
            var saga = new Saga { TransferId = Ids.New(), Secret = Encoding.UTF8.GetBytes(secretText), Dest = dest, Source = source };
            saga.Hash = RedirectSecret.Hash(saga.TransferId, saga.Secret);
            DbResult<TransferTicket> r = Db.BeginTransfer(source.Token, version, final ?? Set("handoff", "inventory", "{\"moved\":1}"), dest, Clock.NowMs, ttlMs, new TransferProtection(saga.TransferId, saga.Hash));
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            saga.Ticket = r.Value;
            saga.Version = r.Value.Version;
            return saga;
        }

        public static T[] Race<T>(int n, Func<int, T> work)
        {
            var results = new T[n];
            var errors = new Exception[n];
            using (var start = new ManualResetEventSlim(false))
            {
                var ready = new CountdownEvent(n);
                var threads = new Thread[n];
                for (int i = 0; i < n; i++)
                {
                    int k = i;
                    threads[i] = new Thread(() =>
                    {
                        ready.Signal();
                        start.Wait();
                        try { results[k] = work(k); }
                        catch (Exception e) { errors[k] = e; }
                    }) { IsBackground = true };
                    threads[i].Start();
                }
                ready.Wait();
                start.Set();
                foreach (Thread t in threads)
                    if (!t.Join(60_000))
                        Assert.Fail("a racing thread did not finish (deadlock?)");
            }
            for (int i = 0; i < n; i++)
                if (errors[i] != null)
                    throw new AggregateException("racer " + i + " threw", errors[i]);
            return results;
        }
    }
}
#endif
