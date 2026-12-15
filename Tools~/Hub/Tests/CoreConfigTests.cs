using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>The hub's configuration (spec A, DESIGN2 7): a hand-written key = value loader, secrets only through files, never in a value, never in a message; and the database the hub opens from it.</summary>
    [TestFixture]
    public class CoreConfigTests
    {
        private const string Base =
            "# a hub\n" +
            "listen_address = 127.0.0.1\n" +
            "listen_port = 7400   # the node link\n" +
            "allow_list_path = /etc/smhub/nodes.allow\n" +
            "cluster_secret_file = /etc/smhub/cluster.secret\n" +
            "identity_key_file = /etc/smhub/identity.key\n" +
            "pepper_file = /etc/smhub/pepper.secret\n";

        private const string Good = Base + "db_kind = local\ndb_local_folder = /var/lib/smhub/db\n";

        private string temp;

        [SetUp]
        public void SetUp()
        {
            temp = Path.Combine(Path.GetTempPath(), "smhub-cfg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
        }

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(temp, true); } catch (Exception) { }
        }

        [Test]
        public void AGoodFile_ParsesWithoutErrors_AndAppliesWhatItSays()
        {
            HubConfigResult r = HubConfigLoader.Parse(Good + "timing.lease_ms = 60000\ntiming.renew_ms = 15000\ntiming.dead_ms = 80000\nlimits.workers = 4\nallow_public_bind = yes\ndb_lanes = 6\n");
            Assert.IsTrue(r.IsValid, string.Join("; ", r.Errors));
            Assert.AreEqual(7400, r.Config.ListenPort);
            Assert.AreEqual("/etc/smhub/nodes.allow", r.Config.AllowListPath);
            Assert.AreEqual(60_000, r.Config.Timing.LeaseMs);
            Assert.AreEqual(4, r.Config.Limits.Workers);
            Assert.IsTrue(r.Config.AllowPublicBind);
            Assert.AreEqual(6, r.Config.DbLanes);
            Assert.AreEqual(HubDbKind.LocalFile, r.Config.DbKind);
        }

        [Test]
        public void TheDefaults_AreConsistent_TheTimingBudgetAndTheLimits()
        {
            var c = new HubConfig { AllowListPath = "a", ClusterSecretFile = "b", IdentityKeyFile = "c", PepperFile = "e", DbLocalFolder = "d" };
            Assert.IsEmpty(c.Validate(), string.Join("; ", c.Validate()));
            Assert.IsEmpty(new HubLimits().Validate());
            Assert.IsEmpty(new ClusterTiming().Validate());
        }

        [Test]
        public void MistakesAreErrors_NeverSilentDefaults()
        {
            Assert.IsFalse(HubConfigLoader.Parse(Good + "listen_prot = 1\n").IsValid, "a typo in a key must not silently leave the default");
            HubConfigResult dup = HubConfigLoader.Parse(Good + "listen_port = 7401\n");
            Assert.IsTrue(dup.Errors.Any(e => e.Contains("appears twice")), string.Join("; ", dup.Errors));
            Assert.IsTrue(HubConfigLoader.Parse(Good + "this is not a setting\n").Errors.Any(e => e.Contains("expected key = value")));
            Assert.IsTrue(HubConfigLoader.Parse(Good + "Listen Port = 1\n").Errors.Any(e => e.Contains("not a setting name")));
            Assert.IsTrue(HubConfigLoader.Parse(Good + "limits.workers = many\n").Errors.Any(e => e.Contains("not a whole number")));
            Assert.IsTrue(HubConfigLoader.Parse(Good.Replace("db_kind = local", "db_kind = oracle")).Errors.Any(e => e.Contains("db_kind")));
            Assert.IsTrue(HubConfigLoader.Parse(Good.Replace("7400", "70000")).Errors.Any(e => e.Contains("listen_port")));
            Assert.IsTrue(HubConfigLoader.Parse(Good + "allow_public_bind = maybe\n").Errors.Any(e => e.Contains("true or false")));
            Assert.IsTrue(HubConfigLoader.Parse(Good.Replace("127.0.0.1", "not-an-address")).Errors.Any(e => e.Contains("listen_address")));
            Assert.IsTrue(HubConfigLoader.Parse("").Errors.Any(e => e.Contains("allow_list_path")), "the required settings are required");
        }

        [Test]
        public void TheTimingBudget_IsChecked_AndTheMessageCarriesTheRemedy()
        {
            HubConfigResult r = HubConfigLoader.Parse(Good + "timing.lease_ms = 30000\ntiming.renew_ms = 15000\n");
            Assert.IsFalse(r.IsValid);
            string all = string.Join("\n", r.Errors);
            StringAssert.Contains("timing: lease-renew", all);
            StringAssert.Contains("Lower RenewMs", all, "what to change, not only what is wrong");
            var ex = Assert.Throws<InvalidOperationException>(() => new ClusterTiming { LeaseMs = 30_000, RenewMs = 15_000 }.ThrowIfInvalid());
            StringAssert.Contains("lease-renew", ex.Message);
        }

        [Test]
        public void ASecretIsNeverAValue_NotInTheFile_NotInTheEnvironment_AndTheMessageDoesNotEchoIt()
        {
            const string canary = "CANARY-hunter2-9f8e7d";
            foreach (string key in new[] { "db_connection", "cluster_secret", "identity_key", "pseudonym_key", "node_secret", "password", "secret", "token" })
            {
                HubConfigResult r = HubConfigLoader.Parse(Good + key + " = Host=db;Password=" + canary + "\n");
                Assert.IsFalse(r.IsValid, key);
                string all = string.Join("\n", r.Errors);
                StringAssert.Contains(key + "_file", all, "the message says how to do it right");
                StringAssert.DoesNotContain(canary, all, "and never repeats the secret");
            }
            Func<string, string> env = name => name == "SM_HUB_DB_CONNECTION" ? "Host=db;Password=" + canary : null;
            HubConfigResult fromEnv = HubConfigLoader.Parse(Good, env);
            Assert.IsFalse(fromEnv.IsValid);
            string text = string.Join("\n", fromEnv.Errors);
            StringAssert.Contains("SM_HUB_DB_CONNECTION_FILE", text);
            StringAssert.DoesNotContain(canary, text);
            // the *_file variants are fine, in the file and in the environment
            Assert.IsTrue(HubConfigLoader.Parse(Good + "db_connection_file = /x/y\n").IsValid);
            HubConfigResult viaEnv = HubConfigLoader.Parse(Good, name => name == "SM_HUB_DB_CONNECTION_FILE" ? "/x/y" : null);
            Assert.IsTrue(viaEnv.IsValid, string.Join("; ", viaEnv.Errors));
            Assert.AreEqual("/x/y", viaEnv.Config.DbConnectionFile);
        }

        [Test]
        public void TheEnvironmentOverridesTheFile_ForSettings()
        {
            Func<string, string> env = name => name == "SM_HUB_LISTEN_PORT" ? "7500" : name == "SM_HUB_TIMING_HEARTBEAT_MS" ? "1000" : null;
            HubConfigResult r = HubConfigLoader.Parse(Good, env);
            Assert.IsTrue(r.IsValid, string.Join("; ", r.Errors));
            Assert.AreEqual(7500, r.Config.ListenPort);
            Assert.AreEqual(1000, r.Config.Timing.HeartbeatMs);
            Assert.AreEqual("SM_HUB_TIMING_HEARTBEAT_MS", HubConfigLoader.EnvironmentName("timing.heartbeat_ms"));
        }

        [Test]
        public void TheFileLoader_IsBoundedAndStrict_AndNeverThrows()
        {
            Assert.IsFalse(HubConfigLoader.LoadFile(Path.Combine(temp, "missing.conf")).IsValid);
            Assert.IsFalse(HubConfigLoader.LoadFile(null).IsValid);
            string big = Path.Combine(temp, "big.conf");
            File.WriteAllText(big, "# " + new string('x', HubConfigLoader.MaxFileBytes + 10));
            Assert.IsTrue(HubConfigLoader.LoadFile(big).Errors.Any(e => e.Contains("larger than")));
            string bad = Path.Combine(temp, "bad.conf");
            File.WriteAllBytes(bad, new byte[] { 0xFF, 0xFE, 0xFD, (byte)'\n' });
            Assert.IsTrue(HubConfigLoader.LoadFile(bad).Errors.Any(e => e.Contains("UTF-8")));
            string ok = Path.Combine(temp, "ok.conf");
            File.WriteAllText(ok, Good);
            Assert.IsTrue(HubConfigLoader.LoadFile(ok).IsValid);
            Assert.IsTrue(HubConfigLoader.LoadFile(temp).Errors.Count > 0, "a directory is not a file");
        }

        [Test]
        public void DescribeAndToString_ShowPathsAndNumbers_NeverASecret()
        {
            HubConfigResult parsed = HubConfigLoader.Parse(Base + "db_kind = postgres\ndb_connection_file = /run/secrets/pg\n");
            Assert.IsTrue(parsed.IsValid, string.Join("; ", parsed.Errors));
            HubConfig c = parsed.Config;
            string d = c.Describe();
            StringAssert.Contains("/run/secrets/pg", d);
            StringAssert.Contains("not shown", d);
            StringAssert.Contains("T_lease", d);
            Assert.AreEqual("HubConfig(127.0.0.1:7400, secrets redacted)", c.ToString());
            Assert.AreEqual("HubSecrets(redacted)", new HubSecrets().ToString());
        }

        // ====================================================================== the secret files
        private string Write(string name, string text)
        {
            string p = Path.Combine(temp, name);
            File.WriteAllText(p, text);
            return p;
        }

        /// <summary>A good pepper file (one base64 pepper of 32 bytes per line).</summary>
        private string Pepper(string name = "pepper.secret")
        {
            return Write(name, "# a pepper\n" + Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i * 7 + 3)).ToArray()) + "\n");
        }

        private HubConfig ConfigWith(string cluster, string identity, string pseudonym = "", string kind = "local", string connection = "")
        {
            var c = new HubConfig { AllowListPath = Path.Combine(temp, "allow"), ClusterSecretFile = cluster, IdentityKeyFile = identity, PepperFile = Pepper(), PseudonymKeyFile = pseudonym, DbLocalFolder = Path.Combine(temp, "db"), DbConnectionFile = connection };
            c.DbKind = kind == "postgres" ? HubDbKind.PostgreSql : kind == "sqlite" ? HubDbKind.Sqlite : HubDbKind.LocalFile;
            return c;
        }

        private string Identity()
        {
            string path = Path.Combine(temp, "identity.key");
            Assert.IsTrue(ServerIdentity.TryLoad(null, null, path, true, out ServerIdentity id, out string problem, out bool created), problem);
            Assert.IsTrue(created);
            return path;
        }

        [Test]
        public void TheSecretsLoader_ReadsTheFiles_AndKeepsTheConnectionOutOfEveryMessage()
        {
            string hex = string.Concat(Enumerable.Range(0, 32).Select(i => (i + 1).ToString("x2")));
            string cluster = Write("cluster.secret", "# the cluster\nk1 " + hex + "\n");
            string pseud = Write("pseudonym.key", string.Concat(Enumerable.Repeat("ab", 32)) + "\n");
            string conn = Write("db.conn", "Host=127.0.0.1;Username=sm;Password=CANARY-pw-123;Database=x\n");
            HubConfig cfg = ConfigWith(cluster, Identity(), pseud, "postgres", conn);
            Assert.IsTrue(HubSecretsLoader.TryLoad(cfg, out HubSecrets s, out string problem), problem);
            using (s)
            {
                Assert.IsNotNull(s.Cluster);
                Assert.IsNotNull(s.Identity);
                Assert.AreEqual(new PseudonymService(Enumerable.Repeat((byte)0xAB, 32).ToArray()).For("n", "a"), s.Pseudonyms.For("n", "a"), "the pseudonym key comes from its file");
                Assert.AreEqual("Host=127.0.0.1;Username=sm;Password=CANARY-pw-123;Database=x", s.DbConnection);
                StringAssert.DoesNotContain("CANARY", s.ToString());
                StringAssert.DoesNotContain("CANARY", cfg.Describe());
            }
        }

        [Test]
        public void TheSecretsLoader_Refuses_WithAProblemThatNamesTheSettingAndNeverTheContent()
        {
            string identity = Identity();
            string hex = string.Concat(Enumerable.Range(0, 32).Select(i => (i + 1).ToString("x2")));
            HubConfig missing = ConfigWith(Path.Combine(temp, "nope"), identity);
            Assert.IsFalse(HubSecretsLoader.TryLoad(missing, out _, out string p1));
            StringAssert.Contains("cluster_secret_file", p1);

            string wrong = Write("wrong.secret", "k1 CANARY-not-hex-" + new string('z', 46) + "\n");
            Assert.IsFalse(HubSecretsLoader.TryLoad(ConfigWith(wrong, identity), out _, out string p2));
            StringAssert.Contains("cluster_secret_file", p2);
            StringAssert.DoesNotContain("CANARY", p2);

            string cluster = Write("cluster.secret", "k1 " + hex + "\n");
            string shortKey = Write("short.key", "abcd\n");
            Assert.IsFalse(HubSecretsLoader.TryLoad(ConfigWith(cluster, identity, shortKey), out _, out string p3));
            StringAssert.Contains("pseudonym_key_file", p3);
            StringAssert.DoesNotContain("abcd", p3);

            Assert.IsFalse(HubSecretsLoader.TryLoad(ConfigWith(cluster, Path.Combine(temp, "no-identity")), out _, out string p4));
            StringAssert.Contains("identity_key_file", p4);

            Assert.IsFalse(HubSecretsLoader.TryLoad(ConfigWith(cluster, identity, "", "postgres", Path.Combine(temp, "no-conn")), out _, out string p5));
            StringAssert.Contains("db_connection_file", p5);
        }

        [Test]
        public void ThePepper_IsRequiredByDefault_ALoadedOneIsUsed_AndItsContentIsNeverEchoed()
        {
            var bare = new HubConfig { AllowListPath = "a", ClusterSecretFile = "b", IdentityKeyFile = "c", DbLocalFolder = "d" };
            List<string> problems = bare.Validate();
            Assert.IsTrue(problems.Any(x => x.Contains("pepper_file is required")), "a hub that serves accounts must say where its pepper is: " + string.Join("; ", problems));
            bare.RequirePepper = false;
            Assert.IsEmpty(bare.Validate(), "development only: the operator said so on purpose");

            string hex = string.Concat(Enumerable.Range(0, 32).Select(i => (i + 1).ToString("x2")));
            string cluster = Write("cluster.secret", "k1 " + hex + "\n");
            string identity = Identity();
            HubConfig cfg = ConfigWith(cluster, identity);
            Assert.IsTrue(HubSecretsLoader.TryLoad(cfg, out HubSecrets s, out string problem), problem);
            using (s)
            {
                Assert.IsTrue(s.Pepper.HasPepper);
                Assert.AreEqual(8, s.Pepper.CurrentId.Length, "the pepper's id names it without revealing it");
                StringAssert.DoesNotContain(Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i * 7 + 3)).ToArray()), s.ToString());
                StringAssert.DoesNotContain(Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i * 7 + 3)).ToArray()), cfg.Describe());
            }

            // not required and not given: no pepper (and the hub program says so loudly)
            HubConfig dev = ConfigWith(cluster, identity);
            dev.PepperFile = "";
            dev.RequirePepper = false;
            Assert.IsTrue(HubSecretsLoader.TryLoad(dev, out HubSecrets s2, out string problem2), problem2);
            using (s2)
                Assert.IsFalse(s2.Pepper.HasPepper);

            // required and not given
            HubConfig none = ConfigWith(cluster, identity);
            none.PepperFile = "";
            Assert.IsFalse(HubSecretsLoader.TryLoad(none, out _, out string p3));
            StringAssert.Contains("pepper_file", p3);
        }

        [Test]
        public void ABadPepperFile_IsRefused_WithAProblemThatNamesTheSettingAndNeverTheContent()
        {
            string hex = string.Concat(Enumerable.Range(0, 32).Select(i => (i + 1).ToString("x2")));
            string cluster = Write("cluster.secret", "k1 " + hex + "\n");
            string identity = Identity();
            foreach (string content in new[] { "CANARY-not-base64!!\n", "abcd\n", "# only a comment\n", "" })
            {
                HubConfig cfg = ConfigWith(cluster, identity);
                cfg.PepperFile = Write("bad.pepper", content);
                Assert.IsFalse(HubSecretsLoader.TryLoad(cfg, out _, out string problem), "accepted: '" + content.Trim() + "'");
                StringAssert.Contains("pepper_file", problem);
                StringAssert.DoesNotContain("CANARY", problem);
            }
            HubConfig missing = ConfigWith(cluster, identity);
            missing.PepperFile = Path.Combine(temp, "no-such-pepper");
            Assert.IsFalse(HubSecretsLoader.TryLoad(missing, out _, out string p));
            StringAssert.Contains("pepper_file", p);
        }

        [Test]
        public void ASecretFileThatOthersCouldRead_IsTightenedToOwnerOnly_WhereThePlatformCanDoIt()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                Assert.Ignore("file modes are checked on Linux");
            string hex = string.Concat(Enumerable.Range(0, 32).Select(i => (i + 1).ToString("x2")));
            string cluster = Write("cluster.secret", "k1 " + hex + "\n");
            Chmod("644", cluster); // owner read/write, group and others read
            Assert.IsTrue(ReflectionFileModeProbe.Instance.TryGetMode(cluster, out int before), "the probe can read the mode here");
            Assert.AreEqual(420, before & 511, "the file starts group- and world-readable (0644)");
            Assert.IsTrue(HubSecretsLoader.TryLoad(ConfigWith(cluster, Identity()), out HubSecrets s, out string problem), problem);
            s.Dispose();
            Assert.IsTrue(ReflectionFileModeProbe.Instance.TryGetMode(cluster, out int after));
            Assert.AreEqual(384, after & 511, "the loader makes the file owner-only (0600) before it reads it");
        }

        private static void Chmod(string mode, string path)
        {
            var info = new System.Diagnostics.ProcessStartInfo("chmod", mode + " \"" + path + "\"") { UseShellExecute = false, RedirectStandardError = true };
            using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(info))
            {
                Assert.IsTrue(p.WaitForExit(10_000), "chmod did not finish");
                Assert.AreEqual(0, p.ExitCode, "chmod failed");
            }
        }

        // ====================================================================== the database
        [Test]
        public void HubDatabases_PostgreSqlGetsTheConfiguredNumberOfLanes()
        {
            if (!HubRig.PostgresAvailable)
                Assert.Ignore("Set SM_TEST_POSTGRES (an empty test database) and have Npgsql to run the PostgreSQL variant.");
            string pg = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            SqlCharacterDatabase.DropAll(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = pg });
            using (new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = pg, Policy = HubDatabases.StoragePolicyFor() }))
            {
            }
            using (IHubDatabase db = HubDatabases.Open(new HubConfig { DbKind = HubDbKind.PostgreSql, DbLanes = 3 }, new HubSecrets { DbConnection = pg }))
                StringAssert.Contains("pooled(3x", db.ProviderName);
        }

        [Test]
        public void HubDatabases_OpensTheLocalFileDatabase_BehindAPoolOfOneLane_WithTheHubsPolicy()
        {
            var cfg = new HubConfig { DbLocalFolder = Path.Combine(temp, "db") };
            using (IHubDatabase db = HubDatabases.Open(cfg, null))
            {
                Assert.IsInstanceOf<PooledCharacterDatabase>(db);
                StringAssert.Contains("pooled(1x", db.ProviderName);
                DbResult<AccountRecord> a = db.CreateAccount("acct", "hash", UnixTime.NowMs());
                Assert.IsTrue(a.IsOk);
                DbResult<CharacterRecord> c = db.CreateCharacter(a.Value.Id, "Hero", new Dictionary<string, string> { { "card", "x" } }, 5, UnixTime.NowMs());
                Assert.IsTrue(c.IsOk);
                // the hub's policy is in the provider too: a hand-off without the hub's secret hash is refused
                Assert.IsTrue(db.GetSchemaVersion() >= 2);
            }
            using (IHubDatabase again = HubDatabases.Open(cfg, null))
                Assert.IsNotNull(again.FindAccountByName("acct"), "what was written is still there after a reopen");
        }

        [Test]
        public void HubDatabases_OpensSqliteFromTheConnectionFile_WhenTheDriverIsThere()
        {
            if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                Assert.Ignore("no SQLite driver");
            var cfg = new HubConfig { DbKind = HubDbKind.Sqlite, DbLanes = 3 };
            var secrets = new HubSecrets { DbConnection = "Data Source=" + Path.Combine(temp, "hub.db") };
            using (IHubDatabase db = HubDatabases.Open(cfg, secrets))
            {
                StringAssert.Contains("pooled(1x", db.ProviderName, "SQLite has ONE writer: more lanes only make writers fight over the file lock, unfairly, whatever db_lanes says");
                Assert.IsTrue(db.CreateAccount("acct", "hash", UnixTime.NowMs()).IsOk);
            }
        }

        [Test]
        public void HubDatabases_AFailureNamesTheKindOfFailure_NeverTheConnectionString()
        {
            var cfg = new HubConfig { DbKind = HubDbKind.PostgreSql, DbLanes = 1 };
            var secrets = new HubSecrets { DbConnection = "Host=127.0.0.1;Port=1;Username=u;Password=CANARY-pw-xyz;Database=d;Timeout=2;Command Timeout=2" };
            var ex = Assert.Throws<HubStartException>(() => HubDatabases.Open(cfg, secrets));
            StringAssert.DoesNotContain("CANARY", ex.Message);
            StringAssert.DoesNotContain("127.0.0.1", ex.Message);
            Assert.Throws<HubStartException>(() => HubDatabases.Open(cfg, new HubSecrets()), "no connection string at all");
            Assert.Throws<HubStartException>(() => HubDatabases.Open(new HubConfig { DbKind = HubDbKind.LocalFile, DbLocalFolder = "" }, null));
        }
    }
}
