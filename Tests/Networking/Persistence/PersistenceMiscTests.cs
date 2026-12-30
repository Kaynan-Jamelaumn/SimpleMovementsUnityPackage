#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The small pieces around the database: command-line options, names, the schema script. Plain C#.</summary>
    public class PersistenceMiscTests
    {
        [Test]
        public void LaunchOptions_ReadTheDatabaseChoicesFromTheCommandLine()
        {
            PersistenceLaunchOptions o = PersistenceLaunchOptions.Parse(
                new[] { "game.exe", "-server", "-db", "postgres", "-dbconn", "Host=db;Database=g", "-serverid", "city-1", "-dbpath=C:/data" });
            Assert.IsFalse(o.Disabled);
            Assert.AreEqual("postgres", o.Backend);
            Assert.AreEqual("Host=db;Database=g", o.Connection);
            Assert.AreEqual("city-1", o.ServerId);
            Assert.AreEqual("C:/data", o.Path);
            Assert.IsTrue(PersistenceLaunchOptions.Parse(new[] { "-nodb" }).Disabled);
            Assert.IsTrue(PersistenceLaunchOptions.Parse(new[] { "-NoDb" }).Disabled);
        }

        [Test]
        public void LaunchOptions_FallBackToTheEnvironment_AndTheCommandLineWins()
        {
            var env = new Dictionary<string, string> { { "SM_DB_CONNECTION", "Host=env" }, { "SM_DB_TYPE", "PG" }, { "SM_SERVER_ID", "env-id" } };
            Func<string, string> get = k => env.TryGetValue(k, out string v) ? v : null;
            PersistenceLaunchOptions fromEnv = PersistenceLaunchOptions.Parse(new string[0], get);
            Assert.AreEqual("Host=env", fromEnv.Connection);
            Assert.AreEqual("pg", fromEnv.Backend);
            Assert.AreEqual("env-id", fromEnv.ServerId);
            PersistenceLaunchOptions both = PersistenceLaunchOptions.Parse(new[] { "-dbconn", "Host=cli" }, get);
            Assert.AreEqual("Host=cli", both.Connection, "the command line wins");
        }

        [Test]
        public void BackendNames_AreNormalised()
        {
            Assert.AreEqual("local", PersistenceLaunchOptions.NormalizeBackend("File"));
            Assert.AreEqual("postgres", PersistenceLaunchOptions.NormalizeBackend("PostgreSQL"));
            Assert.AreEqual("postgres", PersistenceLaunchOptions.NormalizeBackend("pg"));
            Assert.AreEqual("sqlite", PersistenceLaunchOptions.NormalizeBackend("SQLite"));
            Assert.IsNull(PersistenceLaunchOptions.NormalizeBackend("oracle"));
            Assert.IsNull(PersistenceLaunchOptions.NormalizeBackend(""));
        }

        [Test]
        public void ServerIds_AreCleaned()
        {
            Assert.AreEqual("city-1", PersistenceLaunchOptions.CleanServerId(" city-1 ", "main"));
            Assert.AreEqual("main", PersistenceLaunchOptions.CleanServerId("", "main"));
            Assert.AreEqual("main", PersistenceLaunchOptions.CleanServerId("!!!", "main"));
            Assert.AreEqual("a_b.c", PersistenceLaunchOptions.CleanServerId("a_b.c/../x", "main").Substring(0, 5));
            Assert.LessOrEqual(PersistenceLaunchOptions.CleanServerId(new string('x', 200), "main").Length, 48);
        }

        [Test]
        public void CharacterNames_FollowTheRules()
        {
            string why;
            Assert.IsTrue(NameRules.IsValidCharacterName("Aria", out why), why);
            Assert.IsTrue(NameRules.IsValidCharacterName("Zoë O'Neil-Smith", out why), why);
            Assert.IsFalse(NameRules.IsValidCharacterName("A", out why));
            Assert.IsFalse(NameRules.IsValidCharacterName(new string('a', 21), out why));
            Assert.IsFalse(NameRules.IsValidCharacterName("<b>Bold</b>", out why), "no markup");
            Assert.IsFalse(NameRules.IsValidCharacterName("Two  Spaces", out why));
            Assert.IsFalse(NameRules.IsValidCharacterName(null, out why));
            Assert.AreEqual("two words", NameRules.Key("  Two   WORDS "));
            Assert.AreEqual(NameRules.Key("ARIA"), NameRules.Key("aria"));
        }

        [Test]
        public void AccountNames_FollowTheRules()
        {
            string why;
            Assert.IsTrue(NameRules.IsValidAccountName("alice_01", out why), why);
            Assert.IsFalse(NameRules.IsValidAccountName("al", out why));
            Assert.IsFalse(NameRules.IsValidAccountName("has space", out why));
            Assert.IsFalse(NameRules.IsValidAccountName("josé", out why), "ASCII only");
        }

        [Test]
        public void TheSchemaScripts_MentionEveryTable_AndTheirDialect()
        {
            string pg = SqlCharacterDatabase.SchemaScript(SqlDialectKind.PostgreSql);
            string lite = SqlCharacterDatabase.SchemaScript(SqlDialectKind.Sqlite);
            foreach (string table in new[] { "sm_meta", "sm_hosts", "sm_accounts", "sm_characters", "sm_character_sections", "sm_audit" })
            {
                StringAssert.Contains(table, pg);
                StringAssert.Contains(table, lite);
            }
            StringAssert.Contains("BIGSERIAL", pg);
            StringAssert.Contains("AUTOINCREMENT", lite);
            StringAssert.Contains("WHERE deleted_ms = 0", pg, "one name per living character");
        }

        [Test]
        public void ADriverThatIsNotInstalled_IsReportedClearly()
        {
            if (SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Npgsql is installed in this project.");
            DbUnavailableException e = Assert.Throws<DbUnavailableException>(() => new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = "Host=x" }));
            StringAssert.Contains("Npgsql", e.Message);
            StringAssert.Contains("Assets/Plugins", e.Message);
        }

        [Test]
        public void TheRulesEngine_NeverChangesARecordItRefuses()
        {
            var c = new CharacterRecord { Id = "c", AccountId = "a", Name = "N", NameKey = "n", Version = 3, Epoch = 2 };
            c.Lease = new LeaseInfo { Host = new HostRef("s", 1, "city"), Epoch = 2, State = LeaseState.Active, ExpiresMs = 10_000 };
            var stale = new LeaseToken("c", new HostRef("s", 1, "city"), 1);
            CharacterRecord before = c.Clone();
            string message;
            Assert.AreEqual(DbStatus.Fenced, CharacterRules.Save(c, stale, 3, new SaveSet(), 5_000, 30_000, id => 1, out message));
            Assert.AreEqual(before.Version, c.Version);
            Assert.AreEqual(before.Epoch, c.Epoch);
            Assert.AreEqual(before.Lease.ExpiresMs, c.Lease.ExpiresMs);
            var token = new LeaseToken("c", new HostRef("s", 1, "city"), 2);
            Assert.AreEqual(DbStatus.Conflict, CharacterRules.Save(c, token, 2, new SaveSet(), 5_000, 30_000, id => 1, out message));
            Assert.AreEqual(3, c.Version);
            Assert.AreEqual(DbStatus.Ok, CharacterRules.Save(c, token, 3, new SaveSet { Nonce = "n" }, 5_000, 30_000, id => 1, out message));
            Assert.AreEqual(4, c.Version);
            Assert.AreEqual(35_000, c.Lease.ExpiresMs, "a save renews the lease");
        }
    }
}
#endif
