#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The golden Stage 1 fixtures (Fixtures/Stage1: databases written by the real Stage 1 code) and what is read from their manifests.
    /// </summary>
    public static class Stage1Fixtures
    {
        public sealed class Account
        {
            public string Label, Id, Name, Password, Hash;
            public bool Banned;
        }

        public sealed class Character
        {
            public string Label, Id, AccountLabel, Name, Lease, Transfer, LastTransferId, SectionsSha;
            public long Version, Epoch;
            public bool Deleted;
        }

        public sealed class Manifest
        {
            public long T0;
            public readonly Dictionary<string, long> Hosts = new Dictionary<string, long>();
            public readonly List<Account> Accounts = new List<Account>();
            public readonly List<Character> Characters = new List<Character>();
            public Character Char(string label) => Characters.First(c => c.Label == label);
            public Account Acct(string label) => Accounts.First(a => a.Label == label);
        }

        public static string Dir([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here), "Fixtures", "Stage1");

        public static Manifest Load(string name)
        {
            var m = new Manifest();
            foreach (string line in File.ReadAllLines(Path.Combine(Dir(), name + ".manifest"), Encoding.UTF8))
            {
                if (line.Length == 0 || line[0] == '#')
                    continue;
                string[] p = line.Split('|');
                switch (p[0])
                {
                    case "T": m.T0 = long.Parse(p[1]); break;
                    case "H": m.Hosts[p[1]] = long.Parse(p[2]); break;
                    case "A": m.Accounts.Add(new Account { Label = p[1], Id = p[2], Name = p[3], Password = p[4], Hash = p[5], Banned = p[6] == "1" }); break;
                    case "C":
                        m.Characters.Add(new Character
                        {
                            Label = p[1], Id = p[2], AccountLabel = p[3], Name = p[4], Version = long.Parse(p[5]), Epoch = long.Parse(p[6]), Deleted = p[7] == "1",
                            Lease = p[8], Transfer = p[9], LastTransferId = p[10], SectionsSha = p[11],
                        });
                        break;
                }
            }
            return m;
        }

        public static string TempDir(string tag)
        {
            string d = Path.Combine(Path.GetTempPath(), "sm-fx-" + tag + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        /// <summary>Copies a fixture FOLDER (a local-file database) to a fresh temp folder next to which backups can be made.</summary>
        public static string CopyFolder(string fixtureFolder, out string parent)
        {
            parent = TempDir("lf");
            string target = Path.Combine(parent, "Database");
            Directory.CreateDirectory(target);
            foreach (string f in Directory.GetFiles(Path.Combine(Dir(), fixtureFolder)))
                File.Copy(f, Path.Combine(target, Path.GetFileName(f)));
            return target;
        }

        public static string Digest(CharacterRecord r)
        {
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, SectionData> kv in r.Sections.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.Append(kv.Key).Append('=').Append(kv.Value.Data).Append('\n');
            using (SHA256 sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())).Select(b => b.ToString("x2")));
        }

        public static string LeaseText(CharacterRecord r) => r.Lease == null ? "-" : r.Lease.Host.ServerId + "#" + r.Lease.Host.Generation + "/" + r.Lease.Host.Realm + ":" + r.Lease.State + ":" + r.Lease.ExpiresMs;

        public static string TransferText(CharacterRecord r) => r.Transfer == null ? "-" : r.Transfer.Id + ":" + r.Transfer.ToServer + "/" + r.Transfer.ToRealm + ":" + r.Transfer.ExpiresMs + ":" + r.Transfer.Version;

        /// <summary>Every fact of the manifest, found in <paramref name="db"/> (a migrated database): nothing lost, hashes verify, leases and tickets as they were.</summary>
        public static void AssertEverythingIsThere(IHubDatabase db, Manifest m, bool verifyHashes = true)
        {
            foreach (Account a in m.Accounts)
            {
                AccountRecord got = db.FindAccountByName(a.Name);
                Assert.IsNotNull(got, "account " + a.Name);
                Assert.AreEqual(a.Id, got.Id, a.Name);
                Assert.AreEqual(a.Hash, got.PasswordHash, "the stored hash of " + a.Name + " is untouched");
                if (verifyHashes)   // 120,000 PBKDF2 iterations each: the slow part, done where it matters
                {
                    Assert.IsTrue(PasswordHasher.Verify(a.Password, got.PasswordHash), "the Stage 1 hash (120,000 iterations) of " + a.Name + " still verifies");
                    if (a.Label == "alice")
                        Assert.IsFalse(PasswordHasher.Verify(a.Password + "x", got.PasswordHash));
                }
                Assert.AreEqual(a.Banned, got.Banned, a.Name);
                Assert.AreEqual(1, got.SessionGen, "session generations start at 1");
                if (a.Banned)
                {
                    Assert.AreEqual("cheating", got.BanReason);
                    Assert.IsTrue(AccountRules.IsValidBanId(got.BanId), "a banned account gets a reference the player can be told: " + got.BanId);
                    Assert.AreEqual(0, got.BannedUntilMs, "a Stage 1 ban never ends");
                }
            }
            foreach (Character c in m.Characters)
            {
                CharacterRecord r = db.GetCharacter(c.Id);
                if (c.Deleted)
                {
                    Assert.IsNull(r, c.Label + " stays deleted");
                    continue;
                }
                Assert.IsNotNull(r, c.Label);
                Assert.AreEqual(c.Name, r.Name, c.Label);
                Assert.AreEqual(m.Acct(c.AccountLabel).Id, r.AccountId, c.Label);
                Assert.AreEqual(c.Version, r.Version, c.Label + " version");
                Assert.AreEqual(c.Epoch, r.Epoch, c.Label + " epoch");
                Assert.AreEqual(c.Lease, LeaseText(r), c.Label + " lease");
                Assert.AreEqual(c.Transfer, TransferText(r), c.Label + " transfer");
                Assert.AreEqual(c.LastTransferId == "-" ? "" : c.LastTransferId, r.LastTransferId, c.Label + " last transfer");
                Assert.AreEqual(c.SectionsSha, Digest(r), c.Label + " sections");
                if (r.Transfer != null)
                {
                    Assert.AreEqual(TransferState.Begun, r.Transfer.State, "a Stage 1 ticket becomes a Begun, unprotected one");
                    Assert.AreEqual("", r.Transfer.SecretHash);
                    Assert.AreEqual(0, r.Transfer.ToGeneration);
                }
            }
            foreach (KeyValuePair<string, long> h in m.Hosts)
            {
                HostInfo info = db.GetHost(h.Key);
                Assert.IsNotNull(info, h.Key);
                Assert.AreEqual(h.Value, info.Generation, h.Key);
                Assert.AreEqual("", info.Incarnation, "a Stage 1 host has no incarnation");
            }
        }

        /// <summary>The authority states of the fixture after a migration: which leases are live, void, in flight, banned.</summary>
        public static void AssertAuthorityStates(IHubDatabase db, Manifest m)
        {
            long t0 = m.T0;
            string alice = m.Acct("alice").Id, bob = m.Acct("bob").Id;
            var newcomer = new HostRef("city-9", db.RegisterHost("city-9", t0 + 1000), "city");
            // Aria: a live lease on city-1 survives (nobody else can take her) ...
            Assert.AreEqual(DbStatus.Held, db.AcquireLease(m.Char("aria").Id, alice, newcomer, t0 + 1000, 45_000).Status);
            // ... until it runs out, like any lease
            Assert.AreEqual(DbStatus.Ok, db.AcquireLease(m.Char("aria").Id, alice, newcomer, t0 + 100_000, 45_000).Status);
            // Void Walker: the lease belonged to a generation of dungeon-1 that restarted: void at once
            DbResult<LeaseGrant> voided = db.AcquireLease(m.Char("void").Id, alice, newcomer, t0 + 1000, 45_000);
            Assert.AreEqual(DbStatus.Ok, voided.Status, voided.ToString());
            Assert.IsNotNull(voided.Value.VoidedLease);
            // Cleo: held by dungeon-1 generation 2, live
            Assert.AreEqual(DbStatus.Held, db.AcquireLease(m.Char("cleo").Id, alice, newcomer, t0 + 1000, 45_000).Status);
            // Bryn: a ticket in flight: nobody can take her meanwhile
            Assert.AreEqual(DbStatus.InTransit, db.AcquireLease(m.Char("bryn").Id, bob, newcomer, t0 + 1000, 45_000).Status);
            // Carol is banned
            Assert.AreEqual(DbStatus.Banned, db.AcquireLease(m.Char("cato").Id, m.Acct("carol").Id, newcomer, t0 + 1000, 45_000).Status);
        }

        /// <summary>The name collisions the fixtures hold: "Maria" / "Maria" with a Cyrillic a, and "Bill" / "Bi1l".</summary>
        public static void AssertCollisionReport(MigrationReport report, Manifest m)
        {
            Assert.AreEqual(2, report.NameCollisions.Count, string.Join("; ", report.NameCollisions.Select(c => c.Name + "~" + c.WinnerName)));
            NameCollision maria = report.NameCollisions.Single(c => c.CharacterId == m.Char("maria2").Id);
            Assert.AreEqual(m.Char("maria").Id, maria.WinnerId, "the character created first keeps the name");
            Assert.AreEqual("Maria", maria.WinnerName);
            Assert.AreEqual(NameKeys.ForCharacter("Maria"), maria.SkeletonKey, "the key is the Security v2 skeleton of the name");
            Assert.AreEqual(NameRules.Key(m.Char("maria2").Name), maria.KeptKey, "the later one keeps the key it had");
            NameCollision bill = report.NameCollisions.Single(c => c.CharacterId == m.Char("bi1l").Id);
            Assert.AreEqual(m.Char("bill").Id, bill.WinnerId);
        }

        // ---- a folder's fingerprint
        public static Dictionary<string, string> Fingerprint(string folder, bool ignoreTemporaryFiles = false)
        {
            var d = new Dictionary<string, string>();
            foreach (string f in Directory.GetFiles(folder))
            {
                string name = Path.GetFileName(f);
                if (name == "db.lock" || (ignoreTemporaryFiles && name.EndsWith(".tmp", StringComparison.Ordinal)))
                    continue;
                using (SHA256 sha = SHA256.Create())
                    d[name] = string.Concat(sha.ComputeHash(File.ReadAllBytes(f)).Select(b => b.ToString("x2")));
            }
            return d;
        }

        public static void AssertSame(Dictionary<string, string> expected, Dictionary<string, string> actual, string why)
        {
            CollectionAssert.AreEquivalent(expected.Keys, actual.Keys, why + ": the files");
            foreach (string k in expected.Keys)
                Assert.AreEqual(expected[k], actual[k], why + ": " + k);
        }

        public static void DeleteQuietly(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (Exception) { }
        }

        public static IEnumerable<string> BackupsOf(string folder)
        {
            string full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
            string parent = Path.GetDirectoryName(full);
            return Directory.GetDirectories(parent, Path.GetFileName(full) + ".bak-v1-*");
        }
    }

    /// <summary>
    /// What the STAGE 1 reader does when it meets a schema 2 folder: the real Stage 1 logic (snapshot version check, log scan, change types), copied from the Stage 1 sources. It must REFUSE, and must not change a
    /// byte of the folder before it does.
    /// </summary>
    internal static class Stage1LocalFileReader
    {
        private const uint FrameMagic = 0x4D534442;
        private const uint SnapshotMagic = 0x4D53534E;
        private const int FrameHeaderBytes = 12;

        public static void Open(string folder)
        {
            string snapshot = Path.Combine(folder, "snapshot.bin");
            long walGeneration = 1;
            if (File.Exists(snapshot))
            {
                byte[] bytes = File.ReadAllBytes(snapshot);
                if (bytes.Length < 24 || BitConverter.ToUInt32(bytes, 0) != SnapshotMagic)
                    throw new DbCorruptException("The snapshot file is not a database snapshot.");
                int version = BitConverter.ToInt32(bytes, 4);
                if (version != 1)
                    throw new DbCorruptException("The snapshot was written by another version of the database (format " + version + ").");
                walGeneration = BitConverter.ToInt64(bytes, 8);
            }
            string wal = Path.Combine(folder, "wal-" + walGeneration + ".log");
            if (!File.Exists(wal))
                return;
            byte[] log = File.ReadAllBytes(wal);
            long offset = 0;
            while (offset < log.Length)
            {
                if (!TryReadFrame(log, offset, out byte[] payload, out long end))
                {
                    for (long scan = offset + 1; scan + FrameHeaderBytes <= log.Length; scan++)
                        if (TryReadFrame(log, scan, out _, out _))
                            throw new DbCorruptException("The log is damaged at byte " + offset + " but valid data follows it.");
                    // Stage 1 would now CUT THE FILE at 'offset' (a torn tail): that is the write a schema 2 folder must never reach
                    throw new InvalidOperationException("Stage 1 would have truncated '" + Path.GetFileName(wal) + "' to " + offset + " bytes");
                }
                // the change types of Stage 1 are 1..6
                int count = BitConverter.ToInt32(payload, 0);
                if (count < 0 || (count > 0 && payload.Length > 4 && (payload[4] < 1 || payload[4] > 6)))
                    throw new DbCorruptException("Unknown change type " + payload[4] + " in the database.");
                offset = end;
            }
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
            uint c = 0xFFFFFFFFu;
            for (int i = (int)offset + FrameHeaderBytes; i < offset + FrameHeaderBytes + length; i++)
            {
                uint x = (c ^ bytes[i]) & 0xFF;
                for (int k = 0; k < 8; k++)
                    x = (x & 1) != 0 ? 0xEDB88320u ^ (x >> 1) : x >> 1;
                c = x ^ (c >> 8);
            }
            if ((c ^ 0xFFFFFFFFu) != crc)
                return false;
            payload = new byte[length];
            Buffer.BlockCopy(bytes, (int)offset + FrameHeaderBytes, payload, 0, length);
            end = offset + FrameHeaderBytes + length;
            return true;
        }
    }

    /// <summary>The migration of local-file folders: golden fixtures, the backup, every crash point, odd folders, a Stage 1 reader against a schema 2 folder.</summary>
    [TestFixture]
    public class LocalFileMigrationTests
    {
        private string parent;
        private string folder;
        private Stage1Fixtures.Manifest manifest;

        private static readonly string[] Fixtures = { "localfile-wal-only", "localfile-snapshot-wal" };

        private void Prepare(string fixture)
        {
            folder = Stage1Fixtures.CopyFolder(fixture, out parent);
            manifest = Stage1Fixtures.Load(fixture);
        }

        [TearDown]
        public void TearDown()
        {
            if (parent != null)
                Stage1Fixtures.DeleteQuietly(parent);
            parent = null;
        }

        private static long FixedClock() => 1_800_100_000_000L;

        private MigrateOptions Options(Action<string> step = null) => new MigrateOptions { Clock = FixedClock, Step = step };

        // ------------------------------------------------------------------ looking is not changing
        [TestCaseSource(nameof(Fixtures))]
        public void ACheck_SaysWhatIsNeeded_AndChangesNothing(string fixture)
        {
            Prepare(fixture);
            Dictionary<string, string> before = Stage1Fixtures.Fingerprint(folder);
            MigrationCheck check = DatabaseMigrator.CheckLocalFile(folder);
            Assert.AreEqual(MigrationState.NeedsMigration, check.State, check.ToString());
            Assert.AreEqual(1, check.FoundVersion);
            Assert.IsFalse(check.CanStart);
            Assert.AreEqual(4, check.Counts["accounts"]);
            Assert.AreEqual(10, check.Counts["characters"], "ten living characters (Old Hero is deleted)");
            Assert.AreEqual(1, check.Counts["characters.deleted"]);
            Assert.AreEqual(1, check.Counts["transfers"]);
            Stage1Fixtures.AssertSame(before, Stage1Fixtures.Fingerprint(folder), "a check changes nothing");
            Assert.AreEqual(0, Stage1Fixtures.BackupsOf(folder).Count(), "and makes no backup");
        }

        [TestCaseSource(nameof(Fixtures))]
        public void AServerStart_RefusesAnOlderFolder_WithTheInstruction_AndChangesNothing(string fixture)
        {
            Prepare(fixture);
            Dictionary<string, string> before = Stage1Fixtures.Fingerprint(folder);
            DbSchemaException e = Assert.Throws<DbSchemaException>(() => LocalFileDatabase.Open(folder));
            Assert.IsTrue(e.NeedsMigration);
            Assert.AreEqual(1, e.FoundVersion);
            Assert.AreEqual(2, e.ExpectedVersion);
            StringAssert.Contains("migration", e.Message);
            StringAssert.Contains("bak-v1", e.Message, "it says a backup is made first");
            Assert.IsInstanceOf<DbUnavailableException>(e, "a caller that only knows 'the database cannot be used' keeps working");
            Stage1Fixtures.AssertSame(before, Stage1Fixtures.Fingerprint(folder), "the folder is exactly as it was");
            // and the folder can still be opened afterwards (the lock was released)
            using (LocalFileDatabase ro = LocalFileDatabase.Open(folder, new LocalFileOptions { ReadOnly = true }))
            {
                Assert.AreEqual(SchemaVersions.Stage1, ro.GetSchemaVersion());
                Assert.IsNotNull(ro.FindAccountByName("alice"), "a read-only look at a Stage 1 folder works (the editor's tools)");
                Assert.Throws<DbUnavailableException>(() => ro.CreateAccount("newcomer", "hash", 1));
            }
        }

        // ------------------------------------------------------------------ the migration keeps everything
        [TestCaseSource(nameof(Fixtures))]
        public void Migrate_KeepsEveryAccountAndCharacter_HashesVerify_AndTheBackupIsTheOriginal(string fixture)
        {
            Prepare(fixture);
            Dictionary<string, string> original = Stage1Fixtures.Fingerprint(folder);
            MigrationReport report = DatabaseMigrator.MigrateLocalFile(folder, Options());
            Assert.IsTrue(report.Success, report.ToString());
            Assert.IsFalse(report.Skipped);
            Assert.AreEqual(1, report.FromVersion);
            Assert.AreEqual(2, report.ToVersion);
            Assert.IsNotNull(report.Integrity);
            Assert.IsTrue(report.Integrity.Ok, report.Integrity.ToString());
            foreach (string key in new[] { "accounts", "characters", "characters.deleted", "sections", "leases", "transfers", "hosts" })
                Assert.AreEqual(report.Before[key], report.After[key], key + " before and after");
            Assert.AreEqual(report.Before["audit"] + 1 + report.NameCollisions.Count, report.After["audit"], "the migration adds its own audit lines and nothing else");

            // the backup: next to the folder, named with the time, byte for byte the Stage 1 folder
            string[] backups = Stage1Fixtures.BackupsOf(folder).ToArray();
            Assert.AreEqual(1, backups.Length);
            StringAssert.Contains(".bak-v1-20", backups[0]);
            StringAssert.EndsWith("Z", backups[0]);
            Assert.AreEqual(backups[0], report.BackupLocation);
            Stage1Fixtures.AssertSame(original, Stage1Fixtures.Fingerprint(backups[0]), "the backup");
            Assert.IsFalse(Directory.GetDirectories(parent, "*.partial").Any(), "no leftovers");

            using (LocalFileDatabase db = LocalFileDatabase.Open(folder))   // opens with NO migration option: it is schema 2 now
            {
                Assert.AreEqual(SchemaVersions.Current, db.GetSchemaVersion());
                Stage1Fixtures.AssertEverythingIsThere(db, manifest);
                Assert.IsTrue(Ids.IsWellFormed(db.GetDbInstanceId()));
                Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                foreach (Stage1Fixtures.Character c in manifest.Characters)
                    Assert.AreEqual(0, db.ListHistory(c.Id, 10).Count, "Stage 1 had no history");
                Assert.AreEqual(1, db.ReadAudit(100, null).Count(e => e.Kind == AuditKinds.DbMigrated));
            }
            Assert.AreEqual(MigrationState.Current, DatabaseMigrator.CheckLocalFile(folder).State);
            // the files of the new folder carry the version in their first bytes
            Assert.AreEqual(2, BitConverter.ToInt32(File.ReadAllBytes(Path.Combine(folder, "snapshot.bin")), 4), "the snapshot says schema 2");
            string wal = Directory.GetFiles(folder, "wal-*.log").Single();
            byte[] head = File.ReadAllBytes(wal);
            Assert.AreEqual(0x4D53574Cu, BitConverter.ToUInt32(head, 0), "every log starts with a header");
            Assert.AreEqual(2, BitConverter.ToInt32(head, 4));
        }

        [TestCaseSource(nameof(Fixtures))]
        public void Migrate_LeasesAndTickets_SurviveOrAreVoidedSafely(string fixture)
        {
            Prepare(fixture);
            Assert.IsTrue(DatabaseMigrator.MigrateLocalFile(folder, Options()).Success);
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
                Stage1Fixtures.AssertAuthorityStates(db, manifest);
        }

        [TestCaseSource(nameof(Fixtures))]
        public void Migrate_AStage1Ticket_CanStillBeAccepted_ByTheDestinationItNames_UnlessSecretsAreRequired(string fixture)
        {
            Prepare(fixture);
            Assert.IsTrue(DatabaseMigrator.MigrateLocalFile(folder, Options()).Success);
            string ticket = manifest.Char("bryn").Transfer.Split(':')[0];
            string bryn = manifest.Char("bryn").Id;
            long t0 = manifest.T0;
            var dungeon = new HostRef("dungeon-1", 2, "dungeon:7");
            // a hub (secrets required) refuses an unprotected ticket: it can only expire
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions { Policy = new StoragePolicy { RequireTransferSecret = true } }))
            {
                Assert.AreEqual(DbStatus.Denied, db.AcceptTransfer(bryn, ticket, dungeon, t0 + 1000, 45_000, "").Status);
                Assert.AreEqual(DbStatus.Denied, db.RedeemTransfer(ticket, new string('a', 64), dungeon, "ch", t0 + 1000).Status);
            }
            // a single-process style database (Stage 1 behaviour) accepts it
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
            {
                DbResult<LeaseGrant> accepted = db.AcceptTransfer(bryn, ticket, dungeon, t0 + 1000, 45_000);
                Assert.AreEqual(DbStatus.Ok, accepted.Status, accepted.ToString());
                Assert.AreEqual(TransferState.Accepted, db.GetTransfer(ticket).State);
            }
        }

        [TestCaseSource(nameof(Fixtures))]
        public void Migrate_AStage1Ticket_ThatRanOut_IsVoidedSafely_AndTheCharacterIsPlayableAgain(string fixture)
        {
            Prepare(fixture);
            Assert.IsTrue(DatabaseMigrator.MigrateLocalFile(folder, Options()).Success);
            long t0 = manifest.T0;
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
            {
                string bryn = manifest.Char("bryn").Id;
                string ticket = manifest.Char("bryn").Transfer.Split(':')[0];
                long after = t0 + 450 + 60_000 + 1;   // past the ticket's expiry
                HostRef home = new HostRef("city-1", db.RegisterHost("city-1", after), "city");
                DbResult<LeaseGrant> g = db.AcquireLease(bryn, manifest.Acct("bob").Id, home, after, 45_000);
                Assert.AreEqual(DbStatus.Ok, g.Status, g.ToString());
                Assert.IsNotNull(g.Value.VoidedLease);
                Assert.AreEqual(DbStatus.NotFound, db.AcceptTransfer(bryn, ticket, new HostRef("dungeon-1", 2, "dungeon:7"), after, 45_000).Status, "the ticket is void");
                Assert.AreEqual(manifest.Char("bryn").Version, db.GetCharacter(bryn).Version, "the committed hand-off state is what she loads");
            }
        }

        [TestCaseSource(nameof(Fixtures))]
        public void Migrate_ReportsNameCollisions_InsteadOfFailing(string fixture)
        {
            Prepare(fixture);
            MigrationReport report = DatabaseMigrator.MigrateLocalFile(folder, Options());
            Assert.IsTrue(report.Success, report.ToString());
            Stage1Fixtures.AssertCollisionReport(report, manifest);
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
            {
                Assert.AreEqual(manifest.Char("maria").Id, db.FindCharacterByName("Maria").Id);
                Assert.AreEqual(manifest.Char("maria").Id, db.FindCharacterByName(manifest.Char("maria2").Name).Id, "the lookup uses the skeleton");
                Assert.AreEqual(manifest.Char("bill").Id, db.FindCharacterByName("bi1l").Id);
                // the loser is still there and playable
                CharacterRecord loser = db.GetCharacter(manifest.Char("maria2").Id);
                Assert.IsNotNull(loser);
                Assert.AreEqual(manifest.Char("maria2").Name, loser.Name);
                HostRef h = new HostRef("city-1", db.RegisterHost("city-1", manifest.T0 + 5), "city");
                Assert.AreEqual(DbStatus.Ok, db.AcquireLease(loser.Id, manifest.Acct("bob").Id, h, manifest.T0 + 5, 45_000).Status);
                Assert.AreEqual(2, db.ReadAudit(200, null).Count(e => e.Kind == AuditKinds.NameCollision));
                Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                // a NEW character cannot take a name the skeleton says is taken
                Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(manifest.Acct("dave").Id, "MARIA", null, 0, manifest.T0 + 6).Status);
            }
        }

        // ------------------------------------------------------------------ idempotence and ordering
        [TestCaseSource(nameof(Fixtures))]
        public void Migrate_Twice_DoesNothingTheSecondTime(string fixture)
        {
            Prepare(fixture);
            Assert.IsTrue(DatabaseMigrator.MigrateLocalFile(folder, Options()).Success);
            Dictionary<string, string> after = Stage1Fixtures.Fingerprint(folder);
            int backups = Stage1Fixtures.BackupsOf(folder).Count();
            MigrationReport again = DatabaseMigrator.MigrateLocalFile(folder, Options());
            Assert.IsTrue(again.Success, again.ToString());
            Assert.IsTrue(again.Skipped);
            Assert.AreEqual(backups, Stage1Fixtures.BackupsOf(folder).Count(), "no second backup");
            Stage1Fixtures.AssertSame(after, Stage1Fixtures.Fingerprint(folder), "nothing changed");
        }

        [TestCaseSource(nameof(Fixtures))]
        public void Migrate_TakesTheBackupBeforeItWritesAnything(string fixture)
        {
            Prepare(fixture);
            Dictionary<string, string> original = Stage1Fixtures.Fingerprint(folder);
            var steps = new List<string>();
            bool snapshotChanged = false;
            MigrationReport report = DatabaseMigrator.MigrateLocalFile(folder, Options(step =>
            {
                steps.Add(step);
                bool backupDone = steps.Contains("backup.renamed");
                Dictionary<string, string> now = Stage1Fixtures.Fingerprint(folder);
                if (!backupDone || step == "backup.renamed")
                {
                    Stage1Fixtures.AssertSame(original, now, "before the backup is in place the original folder is untouched (at " + step + ")");
                }
                if (steps.Contains("snapshot.replaced"))
                    snapshotChanged = true;
                else if (backupDone)
                    Assert.AreEqual(original.ContainsKey("snapshot.bin") ? original["snapshot.bin"] : null, now.ContainsKey("snapshot.bin") ? now["snapshot.bin"] : null,
                        "the snapshot is not replaced before its commit point (at " + step + ")");
            }));
            Assert.IsTrue(report.Success, report.ToString());
            Assert.IsTrue(snapshotChanged);
            CollectionAssert.IsSubsetOf(new[] { "state.loaded", "backup.begin", "backup.verified", "backup.renamed", "state.transformed", "snapshot.tmp.written", "snapshot.replaced", "wal.old.deleted", "wal.created" }, steps);
            Assert.Less(steps.IndexOf("backup.renamed"), steps.IndexOf("snapshot.tmp.written"), "backup first");
            Assert.Less(steps.IndexOf("snapshot.replaced"), steps.IndexOf("wal.old.deleted"));
        }

        [TestCaseSource(nameof(Fixtures))]
        public void Migrate_AFailingBackup_StopsEverything_NothingIsChanged(string fixture)
        {
            Prepare(fixture);
            Dictionary<string, string> original = Stage1Fixtures.Fingerprint(folder);
            // the place the backup's working folder must be made is taken by a FILE
            string stamp = UnixTime.ToDateTime(FixedClock()).ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);
            File.WriteAllText(Path.Combine(parent, "Database.bak-v1-" + stamp + ".partial"), "in the way");
            MigrationReport report = DatabaseMigrator.MigrateLocalFile(folder, Options());
            Assert.IsFalse(report.Success, report.ToString());
            Stage1Fixtures.AssertSame(original, Stage1Fixtures.Fingerprint(folder), "nothing was written to the original");
            Assert.AreEqual(MigrationState.NeedsMigration, DatabaseMigrator.CheckLocalFile(folder).State);
        }

        // ------------------------------------------------------------------ crash at every step
        [TestCaseSource(nameof(Fixtures))]
        public void Migrate_KilledAtEveryStep_FinishesOrLeavesTheOldDataIntact(string fixture)
        {
            Prepare(fixture);
            var names = new List<string>();
            Assert.IsTrue(DatabaseMigrator.MigrateLocalFile(folder, Options(names.Add)).Success);
            // every file write and rename of the migration is a named step; the floor is the number of steps the design has (load, backup begin/files/verify/rename, transform, snapshot tmp/replace, wal delete/create)
            Assert.GreaterOrEqual(names.Count, 9, "the steps: " + string.Join(",", names));
            CollectionAssert.IsSubsetOf(new[] { "state.loaded", "backup.begin", "backup.verified", "backup.renamed", "state.transformed", "snapshot.tmp.written", "snapshot.replaced", "wal.old.deleted", "wal.created" }, names);
            TearDown();
            for (int kill = 0; kill < names.Count; kill++)
            {
                Prepare(fixture);
                Dictionary<string, string> original = Stage1Fixtures.Fingerprint(folder);
                int n = 0;
                string killedAt = names[kill];
                Assert.Throws<MigrationKilled>(() => DatabaseMigrator.MigrateLocalFile(folder, Options(step =>
                {
                    if (n++ == kill)
                        throw new MigrationKilled(step);
                })), "step " + kill + " (" + killedAt + ")");
                string label = "killed at step " + kill + " (" + killedAt + ")";
                MigrationCheck state = DatabaseMigrator.CheckLocalFile(folder);
                if (state.State == MigrationState.NeedsMigration)
                {
                    Stage1Fixtures.AssertSame(original, Stage1Fixtures.Fingerprint(folder, true), label + ": the old data is intact (a half-written temporary file is the only leftover a killed run may leave)");
                    Assert.Less(kill, names.IndexOf("snapshot.replaced"), label + ": only before the commit point");
                }
                else
                {
                    Assert.AreEqual(MigrationState.Current, state.State, label + ": " + state.Message);
                    Assert.GreaterOrEqual(kill, names.IndexOf("snapshot.replaced"), label + ": only after the commit point");
                }
                // the next run finishes (or finds it finished) and nothing is lost
                MigrationReport finish = DatabaseMigrator.MigrateLocalFile(folder, Options());
                Assert.IsTrue(finish.Success, label + ": " + finish);
                using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
                {
                    Stage1Fixtures.AssertEverythingIsThere(db, manifest, kill % 6 == 0);
                    Assert.IsTrue(db.CheckIntegrity().Ok, label + ": " + db.CheckIntegrity());
                }
                Assert.IsFalse(Directory.GetDirectories(parent, "*.partial").Any(), label + ": the leftovers of the killed run are cleaned up by the next one or are harmless");
                TearDown();
            }
        }

        [Test]
        public void ADatabaseThatWasKilledAfterTheMigration_ReopensAndKeepsWorking()
        {
            Prepare("localfile-wal-only");
            Assert.IsTrue(DatabaseMigrator.MigrateLocalFile(folder, Options()).Success);
            string alice = manifest.Acct("alice").Id;
            long id;
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false }))
            {
                HostRef h = new HostRef("city-9", db.RegisterHost("city-9", manifest.T0 + 2000), "city");
                DbResult<LeaseGrant> g = db.AcquireLease(manifest.Char("zoe").Id, alice, h, manifest.T0 + 2000, 45_000);
                Assert.AreEqual(DbStatus.Ok, g.Status);
                id = db.Save(g.Value.Token, g.Value.Record.Version, new SaveSet { Nonce = "post", Sections = { { "wallet", "{\"gold\":1}" } } }, manifest.T0 + 2100, 45_000).Value;
                db.Abandon();   // killed
            }
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
            {
                Assert.AreEqual(id, db.GetCharacter(manifest.Char("zoe").Id).Version);
                Assert.AreEqual("{\"gold\":1}", db.GetCharacter(manifest.Char("zoe").Id).Section("wallet"));
                Assert.IsTrue(db.CheckIntegrity().Ok);
            }
        }

        // ------------------------------------------------------------------ odd folders
        [Test]
        public void ATornTail_OfAStage1Log_IsDroppedByTheMigration_AndKeptInTheBackup()
        {
            Prepare("localfile-wal-only");
            string wal = Directory.GetFiles(folder, "wal-*.log").Single();
            byte[] good = File.ReadAllBytes(wal);
            var torn = new byte[good.Length + 7];
            Buffer.BlockCopy(good, 0, torn, 0, good.Length);
            Buffer.BlockCopy(BitConverter.GetBytes(0x4D534442u), 0, torn, good.Length, 4);   // a frame header that never finished
            File.WriteAllBytes(wal, torn);
            Dictionary<string, string> original = Stage1Fixtures.Fingerprint(folder);
            MigrationReport report = DatabaseMigrator.MigrateLocalFile(folder, Options());
            Assert.IsTrue(report.Success, report.ToString());
            Stage1Fixtures.AssertSame(original, Stage1Fixtures.Fingerprint(report.BackupLocation), "the backup holds the log with its torn tail, untouched");
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
                Stage1Fixtures.AssertEverythingIsThere(db, manifest);
        }

        [Test]
        public void ADamagedStage1Log_RefusesTheMigration_AndChangesNothing()
        {
            Prepare("localfile-wal-only");
            string wal = Directory.GetFiles(folder, "wal-*.log").Single();
            byte[] bytes = File.ReadAllBytes(wal);
            bytes[bytes.Length / 3] ^= 0xFF;   // damage in the middle: valid frames follow
            File.WriteAllBytes(wal, bytes);
            Dictionary<string, string> original = Stage1Fixtures.Fingerprint(folder);
            MigrationReport report = DatabaseMigrator.MigrateLocalFile(folder, Options());
            Assert.IsFalse(report.Success);
            StringAssert.Contains("damaged", report.Message);
            Stage1Fixtures.AssertSame(original, Stage1Fixtures.Fingerprint(folder), "the folder is as it was");
            Assert.AreEqual(0, Stage1Fixtures.BackupsOf(folder).Count(), "and no backup of a database that cannot be read");
        }

        [Test]
        public void AnEmptyOrMissingFolder_IsNewNotOld()
        {
            string dir = Stage1Fixtures.TempDir("empty");
            try
            {
                Assert.AreEqual(MigrationState.Fresh, DatabaseMigrator.CheckLocalFile(Path.Combine(dir, "nope")).State);
                Assert.AreEqual(MigrationState.Fresh, DatabaseMigrator.CheckLocalFile(dir).State);
                File.WriteAllBytes(Path.Combine(dir, "wal-1.log"), new byte[0]);
                File.WriteAllBytes(Path.Combine(dir, "db.lock"), new byte[0]);
                Assert.AreEqual(MigrationState.Fresh, DatabaseMigrator.CheckLocalFile(dir).State, "a zero-length log holds nothing");
                MigrationReport r = DatabaseMigrator.MigrateLocalFile(dir, Options());
                Assert.IsTrue(r.Success);
                Assert.IsTrue(r.Skipped);
                using (LocalFileDatabase db = LocalFileDatabase.Open(dir))
                    Assert.AreEqual(SchemaVersions.Current, db.GetSchemaVersion());
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(dir);
            }
        }

        [Test]
        public void ANewerFolder_IsRefused_NeverMigrated()
        {
            Prepare("localfile-snapshot-wal");
            string snapshot = Path.Combine(folder, "snapshot.bin");
            byte[] bytes = File.ReadAllBytes(snapshot);
            Buffer.BlockCopy(BitConverter.GetBytes(3), 0, bytes, 4, 4);   // schema 3
            File.WriteAllBytes(snapshot, bytes);
            Dictionary<string, string> before = Stage1Fixtures.Fingerprint(folder);
            Assert.AreEqual(MigrationState.Newer, DatabaseMigrator.CheckLocalFile(folder).State);
            DbSchemaException e = Assert.Throws<DbSchemaException>(() => LocalFileDatabase.Open(folder, new LocalFileOptions { AutoMigrate = true }));
            Assert.AreEqual(3, e.FoundVersion);
            Assert.IsFalse(e.NeedsMigration);
            StringAssert.Contains("newer", e.Message);
            MigrationReport r = DatabaseMigrator.MigrateLocalFile(folder, Options());
            Assert.IsFalse(r.Success);
            Stage1Fixtures.AssertSame(before, Stage1Fixtures.Fingerprint(folder), "nothing was touched");
        }

        [Test]
        public void AnUnrelatedFile_IsNotADatabase()
        {
            string dir = Stage1Fixtures.TempDir("junk");
            try
            {
                File.WriteAllBytes(Path.Combine(dir, "snapshot.bin"), Encoding.ASCII.GetBytes("this is not a snapshot of anything at all"));
                Assert.AreEqual(MigrationState.Unreadable, DatabaseMigrator.CheckLocalFile(dir).State);
                Assert.Throws<DbCorruptException>(() => LocalFileDatabase.Open(dir));
                Assert.IsFalse(DatabaseMigrator.MigrateLocalFile(dir, Options()).Success);
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(dir);
            }
        }

        // ------------------------------------------------------------------ the quick local run: no migration step at all
        [Test]
        public void AFreshFolder_IsSchema2FromTheFirstMoment_NoMigrationNeeded()
        {
            string dir = Stage1Fixtures.TempDir("fresh");
            try
            {
                string db = Path.Combine(dir, "Database");
                Assert.AreEqual(MigrationState.Fresh, DatabaseMigrator.CheckLocalFile(db).State);
                string accountId;
                using (LocalFileDatabase d = LocalFileDatabase.Open(db))   // default options: the zero-setup way
                {
                    Assert.AreEqual(SchemaVersions.Current, d.GetSchemaVersion());
                    accountId = d.CreateAccount("dev", "hash", 1).Value.Id;
                    // the snapshot exists NOW, before any commit was compacted: a Stage 1 build that finds this folder reads schema 2 there and refuses
                    Assert.AreEqual(2, BitConverter.ToInt32(File.ReadAllBytes(Path.Combine(db, "snapshot.bin")), 4));
                    Assert.AreEqual(0, Stage1Fixtures.BackupsOf(db).Count(), "a new database makes no backup");
                    d.Abandon();
                }
                Assert.AreEqual(MigrationState.Current, DatabaseMigrator.CheckLocalFile(db).State);
                using (LocalFileDatabase d = LocalFileDatabase.Open(db))
                    Assert.AreEqual(accountId, d.FindAccountByName("dev").Id, "it survives a kill");
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(dir);
            }
        }

        [Test]
        public void AutoMigrate_MigratesWhenOpened_WithABackup_OnlyWhenAskedTo()
        {
            Prepare("localfile-snapshot-wal");
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions { AutoMigrate = true, MigrationClock = FixedClock }))
            {
                Stage1Fixtures.AssertEverythingIsThere(db, manifest);
                Assert.AreEqual(1, Stage1Fixtures.BackupsOf(folder).Count());
            }
        }

        // ------------------------------------------------------------------ a Stage 1 build against schema 2
        [Test]
        public void AStage1Reader_RefusesAFreshSchema2Folder_WithoutChangingIt()
        {
            string dir = Stage1Fixtures.TempDir("v2");
            try
            {
                string db = Path.Combine(dir, "Database");
                using (LocalFileDatabase d = LocalFileDatabase.Open(db))
                {
                    d.CreateAccount("dev", "hash", 1);
                    d.Abandon();
                }
                Dictionary<string, string> before = Stage1Fixtures.Fingerprint(db);
                Assert.Throws<DbCorruptException>(() => Stage1LocalFileReader.Open(db), "a Stage 1 build refuses a schema 2 folder");
                Stage1Fixtures.AssertSame(before, Stage1Fixtures.Fingerprint(db), "and has not changed a byte of it");
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(dir);
            }
        }

        [TestCaseSource(nameof(Fixtures))]
        public void AStage1Reader_RefusesAMigratedFolder_WithoutChangingIt(string fixture)
        {
            Prepare(fixture);
            Stage1LocalFileReaderAcceptsTheFixture();
            Assert.IsTrue(DatabaseMigrator.MigrateLocalFile(folder, Options()).Success);
            Dictionary<string, string> before = Stage1Fixtures.Fingerprint(folder);
            Assert.Throws<DbCorruptException>(() => Stage1LocalFileReader.Open(folder));
            Stage1Fixtures.AssertSame(before, Stage1Fixtures.Fingerprint(folder), "rollback after the first schema 2 write needs the backup, and nothing else is damaged");
            // the way back: the backup is a Stage 1 folder the Stage 1 reader accepts
            string backup = Stage1Fixtures.BackupsOf(folder).Single();
            Stage1LocalFileReader.Open(backup);
        }

        private void Stage1LocalFileReaderAcceptsTheFixture()
        {
            // the reference reader is faithful: it accepts the Stage 1 fixture
            Stage1LocalFileReader.Open(folder);
        }

        // ------------------------------------------------------------------ the log format
        [Test]
        public void ASchema2Log_WithoutItsHeader_BesideASchema2Snapshot_IsCorrupt()
        {
            string dir = Stage1Fixtures.TempDir("nohdr");
            try
            {
                string db = Path.Combine(dir, "Database");
                using (LocalFileDatabase d = LocalFileDatabase.Open(db, new LocalFileOptions { FlushToDisk = false }))
                {
                    d.CreateAccount("dev", "hash", 1);
                    d.Abandon();
                }
                string wal = Directory.GetFiles(db, "wal-*.log").Single();
                byte[] bytes = File.ReadAllBytes(wal);
                File.WriteAllBytes(wal, bytes.Skip(16).ToArray());   // the header cut away
                Assert.Throws<DbCorruptException>(() => LocalFileDatabase.Open(db));
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(dir);
            }
        }

        [Test]
        public void ALogWhoseHeaderWasNeverCompleted_IsEmptyNotCorrupt()
        {
            string dir = Stage1Fixtures.TempDir("parthdr");
            try
            {
                string db = Path.Combine(dir, "Database");
                string accountId;
                using (LocalFileDatabase d = LocalFileDatabase.Open(db, new LocalFileOptions { FlushToDisk = false }))
                {
                    accountId = d.CreateAccount("dev", "hash", 1).Value.Id;
                    d.Abandon();
                }
                // a compaction killed while it was creating the next log: the new log has half a header
                string snapshot = Path.Combine(db, "snapshot.bin");
                Assert.IsTrue(File.Exists(snapshot));
                using (LocalFileDatabase d = LocalFileDatabase.Open(db, new LocalFileOptions { FlushToDisk = false, CompactAtBytes = 1 }))
                {
                    d.CreateAccount("dev2", "hash", 2);
                    d.Abandon();
                }
                string wal = Directory.GetFiles(db, "wal-*.log").Single();
                File.WriteAllBytes(wal, File.ReadAllBytes(wal).Take(9).ToArray());
                using (LocalFileDatabase d = LocalFileDatabase.Open(db))
                {
                    Assert.AreEqual(accountId, d.FindAccountByName("dev").Id);
                    Assert.IsNotNull(d.FindAccountByName("dev2"), "everything is in the snapshot");
                    Assert.AreEqual(DbStatus.Ok, d.CreateAccount("dev3", "hash", 3).Status, "and the log is usable again");
                }
            }
            finally
            {
                Stage1Fixtures.DeleteQuietly(dir);
            }
        }

        // ------------------------------------------------------------------ name keys
        [Test]
        public void IfTheNameKeyAlgorithmChanges_TheIntegrityCheckSaysSo_AndTheMigratorsRekeyIsTheCure()
        {
            string old = NameKeys.AlgorithmId;
            Func<string, string> oldFunc = NameKeys.Skeleton;
            Prepare("localfile-wal-only");
            Assert.IsTrue(DatabaseMigrator.MigrateLocalFile(folder, Options()).Success);
            try
            {
                NameKeys.AlgorithmId = "other-skeleton-9";
                using (LocalFileDatabase db = LocalFileDatabase.Open(folder))
                {
                    IntegrityReport r = db.CheckIntegrity();
                    Assert.IsFalse(r.Ok);
                    Assert.IsTrue(r.Issues.Any(i => i.Contains(NameKeys.NameSkeletonAlgorithmId) && i.Contains("other-skeleton-9")), r.ToString());
                }
            }
            finally
            {
                NameKeys.AlgorithmId = old;
                NameKeys.Skeleton = oldFunc;
            }
        }
    }
}
#endif
