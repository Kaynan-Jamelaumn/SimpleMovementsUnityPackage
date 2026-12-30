#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>A database failure made on purpose (a connection that died).</summary>
    public sealed class SimulatedDbException : DbException
    {
        public SimulatedDbException(string message) : base(message) { }
    }

    /// <summary>Which statement of the next operation kills the connection, and whether the statement runs first (a COMMIT that was applied but never answered).</summary>
    public sealed class FaultPlan
    {
        public bool Armed;
        public int FailAt;
        public bool ExecuteFirst;
        public int Count;
        public bool Tripped;
        public string TrippedSql = "";
        internal FaultConnection Current;
        internal bool KillAfter;

        public void Arm(int failAt, bool executeFirst)
        {
            Armed = true;
            FailAt = failAt;
            ExecuteFirst = executeFirst;
            Count = 0;
            Tripped = false;
            TrippedSql = "";
            KillAfter = false;
        }

        public void Disarm() => Armed = false;

        /// <summary>Called before every statement while armed (a test makes ANOTHER connection commit a change at an exact point of the operation under test).</summary>
        public Action<string> Hook;

        /// <summary>The kill only CLOSES the connection (no ROLLBACK first): what the provider itself does when it drops a connection after a failed COMMIT.</summary>
        public bool CloseOnly;

        internal void Before(string sql, bool canRunFirst)
        {
            if (!Armed)
                return;
            Hook?.Invoke(sql);
            if (++Count != FailAt)
                return;
            Tripped = true;
            TrippedSql = sql;
            if (ExecuteFirst && canRunFirst)
            {
                KillAfter = true;
                return;
            }
            Kill();
            throw new SimulatedDbException("connection killed before: " + sql);
        }

        internal void After()
        {
            if (!KillAfter)
                return;
            KillAfter = false;
            Kill();
            throw new SimulatedDbException("connection killed after: " + TrippedSql);
        }

        private void Kill()
        {
            if (Current != null)
                Current.Kill();
        }
    }

    public sealed class FaultConnection : DbConnection
    {
        private readonly DbConnection inner;
        private readonly FaultPlan plan;

        public FaultConnection(DbConnection inner, FaultPlan plan)
        {
            this.inner = inner;
            this.plan = plan;
            plan.Current = this;
        }

        /// <summary>The process died: the server side rolls the open transaction back (a pooled SQLite connection would otherwise keep it open), and the connection is gone.</summary>
        internal void Kill()
        {
            try
            {
                if (!plan.CloseOnly && inner.State == ConnectionState.Open)
                    using (DbCommand cmd = inner.CreateCommand())
                    {
                        cmd.CommandText = "ROLLBACK";
                        cmd.ExecuteNonQuery();
                    }
            }
            catch (Exception) { }
            try { inner.Close(); } catch (Exception) { }
        }

        public override string ConnectionString { get => inner.ConnectionString; set => inner.ConnectionString = value; }
        public override string Database => inner.Database;
        public override string DataSource => inner.DataSource;
        public override string ServerVersion => inner.ServerVersion;
        public override ConnectionState State => inner.State;
        public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);
        public override void Close() => inner.Close();
        public override void Open() => inner.Open();
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => inner.BeginTransaction(isolationLevel);
        protected override DbCommand CreateDbCommand() => new FaultCommand(this, inner.CreateCommand(), plan);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }

    public sealed class FaultCommand : DbCommand
    {
        private readonly FaultConnection connection;
        private readonly DbCommand inner;
        private readonly FaultPlan plan;

        public FaultCommand(FaultConnection connection, DbCommand inner, FaultPlan plan)
        {
            this.connection = connection;
            this.inner = inner;
            this.plan = plan;
        }

        public override string CommandText { get => inner.CommandText; set => inner.CommandText = value; }
        public override int CommandTimeout { get => inner.CommandTimeout; set => inner.CommandTimeout = value; }
        public override CommandType CommandType { get => inner.CommandType; set => inner.CommandType = value; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get => inner.UpdatedRowSource; set => inner.UpdatedRowSource = value; }
        protected override DbConnection DbConnection { get => connection; set => throw new NotSupportedException(); }
        protected override DbParameterCollection DbParameterCollection => inner.Parameters;
        protected override DbTransaction DbTransaction { get => inner.Transaction; set => inner.Transaction = value; }
        public override void Cancel() => inner.Cancel();
        public override void Prepare() => inner.Prepare();
        protected override DbParameter CreateDbParameter() => inner.CreateParameter();

        public override int ExecuteNonQuery()
        {
            plan.Before(inner.CommandText, true);
            int n = inner.ExecuteNonQuery();
            plan.After();
            return n;
        }

        public override object ExecuteScalar()
        {
            plan.Before(inner.CommandText, true);
            object v = inner.ExecuteScalar();
            plan.After();
            return v;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            plan.Before(inner.CommandText, false);
            return inner.ExecuteReader(behavior);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Crash at EVERY statement of every storage operation on SQLite and PostgreSQL: the connection dies before statement k (or right after it ran), for every k. The outcome must be all or nothing:
    /// a kill before the COMMIT leaves the database byte for byte as it was (no statement escaped the transaction), a COMMIT that ran leaves exactly what a clean run leaves; and the retry of the operation then works.
    /// </summary>
    [TestFixture(VRig.Sqlite)]
    [TestFixture(VRig.Postgres)]
    public class VerifySqlFaultTests
    {
        private readonly string kind;
        private VRig rig;
        private VWorld w;
        private SqlCharacterDatabase faulty;
        private readonly FaultPlan plan = new FaultPlan();
        private int serial;
        private const long Now = 1_700_000_000_000L;

        public VerifySqlFaultTests(string kind)
        {
            this.kind = kind;
        }

        [SetUp]
        public void SetUp()
        {
            var policy = new StoragePolicy { HistoryEveryKthSave = 1, MaxDevicesPerAccount = 2 };
            rig = VRig.Open(kind, policy);
            w = new VWorld(rig.Db);
            SqlOptions o = rig.Options();
            DbProviderFactory factory = SqlCharacterDatabase.FindDriver(o.Dialect, out _);
            string cs = o.ConnectionString;
            o.ConnectionFactory = () =>
            {
                DbConnection c = factory.CreateConnection();
                c.ConnectionString = cs;
                return new FaultConnection(c, plan);
            };
            faulty = new SqlCharacterDatabase(o);
        }

        [TearDown]
        public void TearDown()
        {
            if (faulty != null)
                faulty.Dispose();
            if (rig != null)
                rig.Dispose();
        }

        private sealed class Ctx
        {
            public AccountRecord A, A2;
            public CharacterRecord C, C2;
            public LeaseGrant G, G2;
            public HostRef Host, Dest;
            public string Id = "", Hash = "", Token = "", NewToken = "";
        }

        private sealed class Scn
        {
            public string Name;
            public Func<Ctx> Prepare;
            public Func<IHubDatabase, Ctx, string> Run;
        }

        private string Unique(string stem) => stem + (++serial);

        private string Name() => "Fault" + (++serial);

        private int hashSerial;

        private string NewHash()
        {
            using (SHA256 sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes("token-" + (++hashSerial))).Select(b => b.ToString("x2")));
        }

        private Ctx Basic(bool lease, bool two = false)
        {
            var c = new Ctx { Host = w.Host("city-1", "city"), Dest = w.Host("dungeon-1", "dungeon") };
            c.A = w.Account(Unique("acct"));
            c.C = w.Char(c.A, Name(), "5");
            if (lease)
                c.G = w.Take(c.C, c.Host);
            if (two)
            {
                c.A2 = w.Account(Unique("acct"));
                c.C2 = w.Char(c.A2, Name(), "7");
                if (lease)
                    c.G2 = w.Take(c.C2, c.Host);
            }
            return c;
        }

        private List<Scn> Scenarios()
        {
            var list = new List<Scn>();
            list.Add(new Scn
            {
                Name = "Save", Prepare = () => Basic(true),
                Run = (db, c) => db.Save(c.G.Token, c.C.Version, VWorld.Set("n1", "wallet", "w1", "profile", "p1"), Now, VWorld.Ttl).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "SaveMany", Prepare = () => Basic(true, true),
                Run = (db, c) => db.SaveMany(new List<SaveItem>
                {
                    new SaveItem { Token = c.G.Token, ExpectedVersion = c.C.Version, Set = VWorld.Set("t1", "inventory", "4") },
                    new SaveItem { Token = c.G2.Token, ExpectedVersion = c.C2.Version, Set = VWorld.Set("t2", "inventory", "8") },
                }, Now, VWorld.Ttl).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "Release", Prepare = () => Basic(true),
                Run = (db, c) => db.Release(c.G.Token, c.C.Version, VWorld.Set("rel", "wallet", "bye"), Now).ToString(),
            });
            list.Add(new Scn
            {
                Name = "BeginTransfer", Prepare = () => { Ctx c = Basic(true); c.Id = Ids.New(); c.Hash = RedirectSecret.Hash(c.Id, Encoding.UTF8.GetBytes("s")); return c; },
                Run = (db, c) => db.BeginTransfer(c.G.Token, c.C.Version, VWorld.Set("b", "wallet", "moved"), c.Dest, Now, VWorld.Ttl, new TransferProtection(c.Id, c.Hash)).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "Redeem",
                Prepare = () =>
                {
                    Ctx c = Basic(true);
                    c.Id = Ids.New();
                    c.Hash = RedirectSecret.Hash(c.Id, Encoding.UTF8.GetBytes("s"));
                    Assert.AreEqual(DbStatus.Ok, w.Db.BeginTransfer(c.G.Token, c.C.Version, VWorld.Set("b", "wallet", "moved"), c.Dest, Now, VWorld.Ttl, new TransferProtection(c.Id, c.Hash)).Status);
                    return c;
                },
                Run = (db, c) => db.RedeemTransfer(c.Id, c.Hash, c.Dest, "channel-1", Now, "inc", 1).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "Accept",
                Prepare = () =>
                {
                    Ctx c = Basic(true);
                    c.Id = Ids.New();
                    c.Hash = RedirectSecret.Hash(c.Id, Encoding.UTF8.GetBytes("s"));
                    Assert.AreEqual(DbStatus.Ok, w.Db.BeginTransfer(c.G.Token, c.C.Version, VWorld.Set("b", "wallet", "moved"), c.Dest, Now, VWorld.Ttl, new TransferProtection(c.Id, c.Hash)).Status);
                    Assert.AreEqual(DbStatus.Ok, w.Db.RedeemTransfer(c.Id, c.Hash, c.Dest, "channel-1", Now, "inc", 1).Status);
                    return c;
                },
                Run = (db, c) => db.AcceptTransfer(c.C.Id, c.Id, c.Dest, Now, VWorld.Ttl, c.Hash).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "Abort",
                Prepare = () =>
                {
                    Ctx c = Basic(true);
                    c.Id = Ids.New();
                    c.Hash = RedirectSecret.Hash(c.Id, Encoding.UTF8.GetBytes("s"));
                    Assert.AreEqual(DbStatus.Ok, w.Db.BeginTransfer(c.G.Token, c.C.Version, VWorld.Set("b", "wallet", "moved"), c.Dest, Now, VWorld.Ttl, new TransferProtection(c.Id, c.Hash)).Status);
                    return c;
                },
                Run = (db, c) => db.AbortTransfer(c.G.Token, c.Id, Now, VWorld.Ttl).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "AcquireOverAVoidLease",
                Prepare = () => { Ctx c = Basic(true); c.Host = w.Restart("city-1", "city"); return c; },
                Run = (db, c) => db.AcquireLease(c.C.Id, c.A.Id, c.Host, Now, VWorld.Ttl).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "Renew", Prepare = () => Basic(true),
                Run = (db, c) => db.RenewLease(c.G.Token, Now + 1000, VWorld.Ttl).ToString(),
            });
            list.Add(new Scn
            {
                Name = "CreateCharacter", Prepare = () => { Ctx c = new Ctx { A = w.Account(Unique("acct")), Token = Name() }; return c; },
                Run = (db, c) => db.CreateCharacter(c.A.Id, c.Token, VWorld.Sections("card", "x", "inventory", "3"), 3, Now).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "DeleteCharacter", Prepare = () => Basic(false),
                Run = (db, c) => db.DeleteCharacter(c.A.Id, c.C.Id, Now).ToString(),
            });
            list.Add(new Scn
            {
                Name = "RestoreFromHistory",
                Prepare = () => { Ctx c = Basic(true); w.SaveOk(c.G, c.C.Version, "x", "wallet", "later"); Assert.AreEqual(DbStatus.Ok, w.Db.Release(c.G.Token, c.C.Version + 1, null, Now)); return c; },
                Run = (db, c) => db.RestoreFromHistory(c.C.Id, c.C.Version, "ops", Now + 5).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "BanAccount",
                Prepare = () =>
                {
                    Ctx c = Basic(false);
                    Assert.AreEqual(DbStatus.Ok, w.Db.IssueDeviceToken(c.A.Id, NewHash(), Now, 100_000, "s").Status);
                    Assert.AreEqual(DbStatus.Ok, w.Db.IssueDeviceToken(c.A.Id, NewHash(), Now + 1, 100_000, "s").Status);
                    return c;
                },
                Run = (db, c) => db.BanAccount(c.A.Id, Now + 100_000, "r", Now, "ops", "BAN" + c.A.Id.Substring(0, 4).ToUpperInvariant()).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "IssueDeviceTokenAtTheCap",
                Prepare = () =>
                {
                    Ctx c = Basic(false);
                    Assert.AreEqual(DbStatus.Ok, w.Db.IssueDeviceToken(c.A.Id, NewHash(), Now, 100_000, "s").Status);
                    Assert.AreEqual(DbStatus.Ok, w.Db.IssueDeviceToken(c.A.Id, NewHash(), Now + 1, 100_000, "s").Status);
                    c.Token = NewHash();
                    return c;
                },
                Run = (db, c) => db.IssueDeviceToken(c.A.Id, c.Token, Now + 2, 100_000, "s").Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "UseDeviceTokenRotate",
                Prepare = () =>
                {
                    Ctx c = Basic(false);
                    c.Token = NewHash();
                    c.NewToken = NewHash();
                    Assert.AreEqual(DbStatus.Ok, w.Db.IssueDeviceToken(c.A.Id, c.Token, Now, 100_000, "s").Status);
                    return c;
                },
                Run = (db, c) => db.UseDeviceToken(c.Token, Now + 10, 100_000, c.NewToken, 5_000).Status.ToString(),
            });
            list.Add(new Scn
            {
                Name = "PurgeDeletedCharacters",
                Prepare = () => { Ctx c = Basic(false); Assert.AreEqual(DbStatus.Ok, w.Db.DeleteCharacter(c.A.Id, c.C.Id, 1000)); return c; },
                Run = (db, c) => db.PurgeDeletedCharacters(10, Now, 1000).ToString(),
            });
            list.Add(new Scn
            {
                Name = "RegisterIncarnation",
                Prepare = () => new Ctx { Id = "node-" + (++serial) },
                Run = (db, c) => db.RegisterIncarnation(c.Id, "inc-1", 0, Now).Status.ToString(),
            });
            return list;
        }

        /// <summary>Everything the database holds as text (ids and all): equal before and after means "not a byte changed".</summary>
        private string StateHash()
        {
            var sb = new StringBuilder();
            using (DbConnection c = rig.OpenRaw())
            {
                string[] tables = { "sm_meta", "sm_hosts", "sm_accounts", "sm_characters", "sm_character_sections", "sm_character_history", "sm_devices", "sm_audit" };
                foreach (string t in tables)
                {
                    sb.Append(t).Append('=');
                    using (DbCommand cmd = c.CreateCommand())
                    {
                        // sm_meta carries last_seen etc.; the rest is data. Row text, ordered by the first columns.
                        cmd.CommandText = "SELECT * FROM " + t + " ORDER BY 1, 2";
                        using (DbDataReader r = cmd.ExecuteReader())
                        {
                            var rows = new List<string>();
                            while (r.Read())
                            {
                                var cols = new List<string>();
                                for (int i = 0; i < r.FieldCount; i++)
                                {
                                    object v = r.GetValue(i);
                                    cols.Add(v is byte[] b ? "blob" + b.Length + ":" + Convert.ToBase64String(SHA256.Create().ComputeHash(b)) : Convert.ToString(v));
                                }
                                rows.Add(string.Join("|", cols));
                            }
                            rows.Sort(StringComparer.Ordinal);
                            sb.Append(rows.Count).Append(':').Append(string.Join("\n", rows)).AppendLine();
                        }
                    }
                }
            }
            using (SHA256 sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        /// <summary>The character and its account without any id (what the same operation on a twin must also produce).</summary>
        private string Canon(Ctx c)
        {
            var sb = new StringBuilder();
            foreach (CharacterRecord r in new[] { c.C, c.C2 })
            {
                if (r == null) continue;
                CharacterRecord x = w.Db.GetCharacter(r.Id);
                if (x == null) { sb.Append("[deleted-or-gone]"); continue; }
                sb.Append("v").Append(x.Version).Append(" e").Append(x.Epoch).Append(" n=").Append(x.LastNonce).Append(" lease=").Append(x.Lease == null ? "-" : x.Lease.Host.ServerId + "/" + x.Lease.Host.Realm + "/" + x.Lease.Epoch + "/" + x.Lease.State + "/" + x.Lease.ExpiresMs);
                TransferInfo t = x.Transfer ?? x.LastTransfer;
                sb.Append(" xfer=").Append(t == null ? "-" : t.State + "/" + t.ToServer + "/" + t.ToGeneration + "/" + t.RedeemedBinding + "/" + (x.Transfer != null ? "pending" : "ended"));
                sb.Append(" del=").Append(x.DeletedMs != 0).Append(" sec=");
                foreach (KeyValuePair<string, SectionData> kv in x.Sections.OrderBy(k => k.Key, StringComparer.Ordinal))
                    if (kv.Key != "card")   // the card carries the character's own (different) name
                        sb.Append(kv.Key).Append('=').Append(kv.Value.Data).Append('@').Append(kv.Value.Version).Append(';');
                sb.Append(" hist=");
                foreach (HistoryEntry h in w.Db.ListHistory(r.Id, 50))
                    sb.Append('v').Append(h.Version).Append('/').Append(h.Reason).Append(';');
                sb.Append(" | ");
            }
            foreach (AccountRecord a in new[] { c.A, c.A2 })
            {
                if (a == null) continue;
                AccountRecord x = w.Db.GetAccount(a.Id);
                if (x == null) { sb.Append("[account gone]"); continue; }
                sb.Append("acct banned=").Append(x.Banned).Append(" gen=").Append(x.SessionGen).Append(" devices=").Append(w.Db.ListDeviceTokens(a.Id, Now).Count)
                  .Append(" chars=").Append(w.Db.ListCharacters(a.Id, Now).Count).Append(" | ");
            }
            if (c.Id.StartsWith("node-", StringComparison.Ordinal))
                sb.Append("host=").Append(w.Db.GetHost(c.Id) == null ? "-" : w.Db.GetHost(c.Id).Generation.ToString());
            return sb.ToString();
        }

        [Test]
        public void Verify_EveryStorageOperation_IsAllOrNothing_WhenTheConnectionDiesAtAnyStatement_AndTheRetryWorks()
        {
            var problems = new List<string>();
            int runs = 0;
            foreach (Scn scn in Scenarios())
            {
                for (int variant = 0; variant < 2; variant++)
                {
                    bool executeFirst = variant == 1;
                    for (int k = 1; k <= 80; k++)
                    {
                        string stage = "prepare twin";
                        try
                        {
                        // a twin does the same thing cleanly: its result is what a COMMIT that ran must look like
                        Ctx twin = scn.Prepare();
                        string twinAnswer = scn.Run(w.Db, twin);
                        string expectedAfter = Canon(twin);
                        stage = "prepare victim";
                        Ctx victim = scn.Prepare();
                        string before = Canon(victim);
                        string hashBefore = StateHash();
                        stage = "faulty run";
                        plan.Arm(k, executeFirst);
                        string outcome;
                        try { outcome = "returned " + scn.Run(faulty, victim); }
                        catch (DbUnavailableException e) { outcome = "threw Unavailable" + (e.OutcomeUnknown ? " (unknown)" : ""); }
                        catch (Exception e) { outcome = "THREW " + e.GetType().Name + ": " + e.Message; }
                        bool tripped = plan.Tripped;
                        string trippedSql = plan.TrippedSql;
                        plan.Disarm();
                        runs++;
                        if (!tripped)
                            break;   // the operation has fewer than k statements: every position was tried
                        stage = "checks";
                        string after = Canon(victim);
                        string hashAfter = StateHash();
                        bool committed = executeFirst && trippedSql.TrimStart().StartsWith("COMMIT", StringComparison.OrdinalIgnoreCase);
                        string label = scn.Name + " statement " + k + (executeFirst ? " (ran, then the connection died)" : " (died before it ran)") + " [" + trippedSql.Replace("\n", " ") + "]";
                        if (outcome.StartsWith("THREW", StringComparison.Ordinal))
                            problems.Add(label + ": " + outcome);
                        else if (committed)
                        {
                            if (after != expectedAfter)
                                problems.Add(label + ": the COMMIT ran but the state is not what a clean run leaves:\n    clean: " + expectedAfter + "\n    got:   " + after);
                        }
                        else
                        {
                            if (hashAfter != hashBefore)
                                problems.Add(label + ": the connection died before the COMMIT, yet the database CHANGED (partial write):\n    before: " + before + "\n    after:  " + after);
                            // the retry (a clean call) must then work exactly like the twin's
                            string retry = scn.Run(w.Db, victim);
                            if (retry != twinAnswer)
                                problems.Add(label + ": after the failure the retry answered '" + retry + "' but the twin's clean run answered '" + twinAnswer + "'");
                            else if (Canon(victim) != expectedAfter)
                                problems.Add(label + ": after the retry the state differs from the clean run:\n    clean: " + expectedAfter + "\n    got:   " + Canon(victim));
                        }
                        }
                        catch (Exception e) when (!(e is AssertionException))
                        {
                            plan.Disarm();
                            problems.Add(scn.Name + " k=" + k + (executeFirst ? " first" : "") + " (" + stage + "): the harness itself failed: " + e.GetType().Name + ": " + e.Message);
                            break;
                        }
                    }
                }
            }
            TestContext.Out.WriteLine("fault runs: " + runs);
            if (problems.Count > 0)
                Assert.Fail(problems.Count + " problem(s) in " + runs + " fault runs on " + kind + ":\n" + string.Join("\n", problems.Take(12)));
        }
    }

    /// <summary>The daily snapshot reads a character without locking it: a save that commits between its two reads makes a history row whose label and content are from different versions.</summary>
    [TestFixture(VRig.Postgres)]
    public class VerifyHistoryRaceTests
    {
        private readonly string kind;
        private VRig rig;
        private VWorld w;
        private SqlCharacterDatabase faulty;
        private readonly FaultPlan plan = new FaultPlan();

        public VerifyHistoryRaceTests(string kind) { this.kind = kind; }

        [SetUp]
        public void SetUp()
        {
            rig = VRig.Open(kind, new StoragePolicy { HistoryEveryKthSave = 0 });
            w = new VWorld(rig.Db);
            SqlOptions o = rig.Options();
            DbProviderFactory factory = SqlCharacterDatabase.FindDriver(o.Dialect, out _);
            string cs = o.ConnectionString;
            o.ConnectionFactory = () =>
            {
                DbConnection c = factory.CreateConnection();
                c.ConnectionString = cs;
                return new FaultConnection(c, plan);
            };
            faulty = new SqlCharacterDatabase(o);
        }

        [TearDown]
        public void TearDown()
        {
            if (faulty != null) faulty.Dispose();
            if (rig != null) rig.Dispose();
        }

        [Test]
        public void Verify_TheDailySnapshot_OfACharacterThatIsBeingSaved_LabelsItsContentWithTheVersionItHad()
        {
            AccountRecord a = w.Account("snap");
            CharacterRecord c = w.Char(a, "Aria");
            HostRef host = w.Host("city-1", "city");
            LeaseGrant g = w.Take(c, host);
            long version = w.SaveOk(g, c.Version, "n2", "wallet", "money-at-v2");          // v2
            w.Clock.Advance(100_000);
            bool saved = false;
            plan.Hook = sql =>
            {
                // the snapshot has read the header (version 2); right before it reads the sections, the player's server commits version 3
                if (!saved && sql.Contains("FROM sm_character_sections WHERE character_id"))
                {
                    saved = true;
                    w.SaveOk(g, version, "n3", "wallet", "money-at-v3");
                }
            };
            plan.Arm(int.MaxValue, false);
            faulty.SnapshotHistory(w.Clock.NowMs, 10, 100);
            plan.Disarm();
            Assert.IsTrue(saved, "the interleaving happened");
            foreach (HistoryEntry e in w.Db.ListHistory(c.Id, 10))
            {
                HistorySnapshot snap = w.Db.GetHistory(c.Id, e.Version);
                string money = snap.Sections.TryGetValue("wallet", out string m) ? m : "-";
                string expected = e.Version >= 3 ? "money-at-v3" : (e.Version == 2 ? "money-at-v2" : "-");
                if (e.Version >= 2)
                    Assert.AreEqual(expected, money, "the history row labelled v" + e.Version + " (reason " + e.Reason + ") holds the wallet of another version: a restore to it would restore a state that never existed at that version");
            }
        }
    }

    /// <summary>A connection that the provider drops while its transaction is still open must not poison the connection pool of the driver.</summary>
    [TestFixture(VRig.Sqlite)]
    public class VerifyConnectionRecoveryTests
    {
        private readonly string kind;
        private VRig rig;
        private VWorld w;
        private SqlCharacterDatabase faulty;
        private readonly FaultPlan plan = new FaultPlan();

        public VerifyConnectionRecoveryTests(string kind) { this.kind = kind; }

        [SetUp]
        public void SetUp()
        {
            rig = VRig.Open(kind);
            w = new VWorld(rig.Db);
            SqlOptions o = rig.Options();   // the default connection string: the driver pools connections, as in every real deployment
            DbProviderFactory factory = SqlCharacterDatabase.FindDriver(o.Dialect, out _);
            string cs = o.ConnectionString;
            o.ConnectionFactory = () =>
            {
                DbConnection c = factory.CreateConnection();
                c.ConnectionString = cs;
                return new FaultConnection(c, plan);
            };
            faulty = new SqlCharacterDatabase(o);
        }

        [TearDown]
        public void TearDown()
        {
            if (faulty != null) faulty.Dispose();
            if (rig != null) rig.Dispose();
        }

        [Test]
        public void Verify_AFailedCommit_DoesNotLeaveTheWriteLockWithAPooledConnection_ForeverAndForEveryone()
        {
            AccountRecord a = w.Account("pool");
            CharacterRecord c = w.Char(a, "Aria");
            HostRef host = w.Host("city-1", "city");
            LeaseGrant g = w.Take(c, host);
            // the COMMIT of one save fails (the driver reports an error; the transaction is still open on the connection)
            plan.CloseOnly = true;
            plan.Arm(1, false);
            plan.Hook = null;
            bool failedAtCommit = false;
            // find the COMMIT: arm at the statement that is the COMMIT of the save (count the statements of a clean save first)
            int statements = 0;
            plan.Hook = sql => statements++;
            plan.FailAt = int.MaxValue;
            faulty.Save(g.Token, c.Version, VWorld.Set("count", "wallet", "w1"), w.Clock.NowMs, VWorld.Ttl);
            plan.Disarm();
            // the same save again (version 2 -> 3) with the failure at the last statement (the COMMIT)
            plan.Hook = null;
            plan.Arm(statements, false);
            try { faulty.Save(g.Token, c.Version + 1, VWorld.Set("boom", "wallet", "w2"), w.Clock.NowMs, VWorld.Ttl); }
            catch (DbUnavailableException) { failedAtCommit = plan.Tripped && plan.TrippedSql.TrimStart().StartsWith("COMMIT", StringComparison.OrdinalIgnoreCase); }
            plan.Disarm();
            Assert.IsTrue(failedAtCommit, "the failure was injected at the COMMIT");
            // the process is fine; the database is fine. The next calls must work again (here and from every other connection of the process)
            DbResult<long> again = default(DbResult<long>);
            string error = "";
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { again = faulty.Save(g.Token, c.Version + 1, VWorld.Set("retry" + attempt, "wallet", "w3"), w.Clock.NowMs, VWorld.Ttl); }
                catch (DbUnavailableException e) { error = e.Message; continue; }
                break;
            }
            Assert.IsTrue(again.IsOk, "after one failed COMMIT the provider could not write any more (3 attempts): " + error);
            // and another connection (the pooled hub's other lanes, the operator tool)
            DbResult<long> other = rig.Db.Save(g.Token, again.Value, VWorld.Set("other", "wallet", "w4"), w.Clock.NowMs, VWorld.Ttl);
            Assert.IsTrue(other.IsOk, "another connection could not write either: " + other);
        }
    }
}
#endif
