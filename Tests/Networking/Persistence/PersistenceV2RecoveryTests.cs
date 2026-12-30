#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// What the local database keeps through a kill when schema 2's extra rows are part of the commit: the state, its history row, and an operator's restore with its audit line are ONE log frame, so
    /// a kill at any step (or a torn frame at any byte) leaves them all or none. "Acknowledged" commits are never lost; an unacknowledged one may be there (the writer finds it by its nonce).
    /// </summary>
    public class LocalFileV2RecoveryTests
    {
        private const long Ttl = 30_000;
        private string folder;
        private ManualClock clock;

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "sm-db-v2-recovery-" + Guid.NewGuid().ToString("N"));
            clock = new ManualClock();
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception) { }
        }

        /// <summary>Every committed version leaves a history row (a Kth of 1), so a history row that is missing or ahead is visible.</summary>
        private static LocalFileDatabase Open(string dir, Action<string> log = null, long compactAt = 8L * 1024 * 1024)
            => LocalFileDatabase.Open(dir, new LocalFileOptions { FlushToDisk = false, Log = log, CompactAtBytes = compactAt, Policy = new StoragePolicy { HistoryEveryKthSave = 1 } });

        private static SaveSet Set(string nonce, string section, string data)
        {
            var s = new SaveSet { Nonce = nonce };
            s.Sections[section] = data;
            return s;
        }

        /// <summary>An account and a held character at version 3 (created at 1, saved at 2 and 3).</summary>
        private void Prepare(LocalFileDatabase db, out string id, out LeaseToken token)
        {
            long gen = db.RegisterHost("srv", clock.NowMs);
            AccountRecord a = db.CreateAccount("alice", "hash", clock.NowMs).Value;
            CharacterRecord c = db.CreateCharacter(a.Id, "Aria", new Dictionary<string, string> { { "inventory", "{\"n\":0}" } }, 0, clock.NowMs).Value;
            token = db.AcquireLease(c.Id, a.Id, new HostRef("srv", gen, "city"), clock.NowMs, Ttl).Value.Token;
            Assert.AreEqual(DbStatus.Ok, db.Save(token, 1, Set("s1", "inventory", "{\"n\":1}"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Ok, db.Save(token, 2, Set("s2", "inventory", "{\"n\":2}"), clock.NowMs, Ttl).Status);
            id = c.Id;
        }

        private static void AssertHistoryMatchesTheCharacter(LocalFileDatabase db, string id, string where)
        {
            CharacterRecord c = db.GetCharacter(id);
            List<HistoryEntry> rows = db.ListHistory(id, 1000);
            Assert.IsNotEmpty(rows, where + ": a history exists");
            Assert.AreEqual(c.Version, rows.Max(r => r.Version), where + ": the newest history row is the character's version: history is neither ahead of nor behind the commit");
            HistorySnapshot snapshot = db.GetHistory(id, c.Version);
            Assert.IsNotNull(snapshot, where);
            Assert.AreEqual(c.Section("inventory"), snapshot.Sections["inventory"], where + ": the row holds exactly what the commit wrote");
            IntegrityReport report = db.CheckIntegrity();
            Assert.IsTrue(report.Ok, where + ": " + report);
        }

        [Test]
        public void AKillAtAnyStepOfACommit_KeepsTheStateAndItsHistoryRowTogether_OrNeither()
        {
            foreach (string crashAt in new[] { "wal.begin", "wal.written", "wal.flushed" })
            {
                string dir = Path.Combine(folder, crashAt.Replace('.', '-'));
                string id;
                LeaseToken token;
                using (LocalFileDatabase db = Open(dir))
                {
                    Prepare(db, out id, out token);
                    db.FailPoint = where => { if (where == crashAt) throw new LocalFileDatabase.SimulatedCrash(where); };
                    Assert.Throws<LocalFileDatabase.SimulatedCrash>(() => db.Save(token, 3, Set("lost-ack", "inventory", "{\"n\":3}"), clock.NowMs, Ttl));
                    db.Abandon();
                }
                using (LocalFileDatabase db = Open(dir))
                {
                    CharacterRecord c = db.GetCharacter(id);
                    bool there = c.LastNonce == "lost-ack";
                    Assert.AreEqual(there ? 4 : 3, c.Version, "crash at " + crashAt);
                    if (crashAt == "wal.begin")
                        Assert.IsFalse(there, "nothing had been written");
                    if (crashAt == "wal.flushed")
                        Assert.IsTrue(there, "the frame was complete and flushed: only the acknowledgement was lost");
                    AssertHistoryMatchesTheCharacter(db, id, "crash at " + crashAt);
                    // the writer finds out by the nonce and goes on under the same lease
                    DbResult<long> next = db.Save(token, c.Version, Set("after", "inventory", "{\"n\":9}"), clock.NowMs, Ttl);
                    Assert.AreEqual(DbStatus.Ok, next.Status, next.ToString());
                    AssertHistoryMatchesTheCharacter(db, id, "after the next save at " + crashAt);
                }
            }
        }

        [Test]
        public void ACrashBeforeTheLogIsWritten_LeavesNeitherTheStateNorItsHistoryRow()
        {
            string id;
            LeaseToken token;
            using (LocalFileDatabase db = Open(folder))
            {
                Prepare(db, out id, out token);
                db.FailPoint = where => { if (where == "wal.begin") throw new LocalFileDatabase.SimulatedCrash(where); };
                Assert.Throws<LocalFileDatabase.SimulatedCrash>(() => db.Save(token, 3, Set("never", "inventory", "{\"n\":3}"), clock.NowMs, Ttl));
                Assert.AreEqual(3, db.GetCharacter(id).Version, "memory was not changed either");
                Assert.AreEqual(3, db.ListHistory(id, 1000).Max(r => r.Version), "and no history row was added in memory");
                db.Abandon();
            }
            using (LocalFileDatabase db = Open(folder))
            {
                Assert.AreEqual(3, db.GetCharacter(id).Version);
                AssertHistoryMatchesTheCharacter(db, id, "reopened");
            }
        }

        [Test]
        public void TheLastFrame_CutAtEveryByte_LeavesTheCommitWholeOrAbsent_NeverWithoutItsHistoryRow()
        {
            string id;
            LeaseToken token;
            string source = Path.Combine(folder, "source");
            long before, after;
            using (LocalFileDatabase db = Open(source))
            {
                Prepare(db, out id, out token);
                db.Abandon();
            }
            string walName = Path.GetFileName(Directory.GetFiles(source, "wal-*.log").Single());
            before = new FileInfo(Path.Combine(source, walName)).Length;
            using (LocalFileDatabase db = Open(source))
            {
                Assert.AreEqual(DbStatus.Ok, db.Save(token, 3, Set("last", "inventory", "{\"last\":\"" + new string('z', 150) + "\"}"), clock.NowMs, Ttl).Status);
                db.Abandon();
            }
            after = new FileInfo(Path.Combine(source, walName)).Length;
            Assert.Greater(after, before);
            int cuts = 0;
            for (long cut = before; cut <= after; cut++)
            {
                string copy = Path.Combine(folder, "cut-" + cut);
                CopyFolder(source, copy);
                using (var fs = new FileStream(Path.Combine(copy, walName), FileMode.Open, FileAccess.Write))
                    fs.SetLength(cut);
                var notes = new List<string>();
                using (LocalFileDatabase db = Open(copy, notes.Add))
                {
                    CharacterRecord c = db.GetCharacter(id);
                    Assert.AreEqual(cut == after ? 4 : 3, c.Version, "cut at " + cut + " of " + after + " (the frame starts at " + before + ")");
                    AssertHistoryMatchesTheCharacter(db, id, "cut at " + cut);
                    if (cut != before && cut != after)
                        Assert.IsNotEmpty(notes, "a torn frame is reported (cut at " + cut + ")");
                }
                Directory.Delete(copy, true);
                cuts++;
            }
            Assert.AreEqual(after - before + 1, cuts);
        }

        private static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from))
                File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        }

        [Test]
        public void ARestoreAndItsAuditLine_AreOneCommit_AKillAtAnyStepKeepsBothOrNeither_AndRetryingWorks()
        {
            foreach (string crashAt in new[] { "wal.begin", "wal.written", "wal.flushed" })
            {
                string dir = Path.Combine(folder, "restore-" + crashAt.Replace('.', '-'));
                string id;
                LeaseToken token;
                using (LocalFileDatabase db = Open(dir))
                {
                    Prepare(db, out id, out token);   // version 3, n = 2: the last good state
                    Assert.AreEqual(DbStatus.Ok, db.Save(token, 3, Set("bad", "inventory", "{\"n\":-999}"), clock.NowMs, Ttl).Status, "a bad commit by a buggy node");
                    Assert.AreEqual(DbStatus.Ok, db.Release(token, 4, null, clock.NowMs));
                    db.FailPoint = where => { if (where == crashAt) throw new LocalFileDatabase.SimulatedCrash(where); };
                    Assert.Throws<LocalFileDatabase.SimulatedCrash>(() => db.RestoreFromHistory(id, 3, "operator-1", clock.NowMs));
                    db.Abandon();
                }
                using (LocalFileDatabase db = Open(dir))
                {
                    CharacterRecord c = db.GetCharacter(id);
                    bool restored = c.Version == 5;
                    Assert.IsTrue(c.Version == 4 || c.Version == 5, "crash at " + crashAt + ": version " + c.Version);
                    Assert.AreEqual(restored ? "{\"n\":2}" : "{\"n\":-999}", c.Section("inventory"), "crash at " + crashAt);
                    int auditLines = db.ReadAudit(1000, id).Count(e => e.Kind == AuditKinds.CharacterRestored);
                    Assert.AreEqual(restored ? 1 : 0, auditLines, "crash at " + crashAt + ": the restore and its audit line are in the same frame");
                    AssertHistoryMatchesTheCharacter(db, id, "crash at " + crashAt);
                    if (!restored)
                    {
                        DbResult<long> again = db.RestoreFromHistory(id, 3, "operator-1", clock.NowMs);
                        Assert.AreEqual(DbStatus.Ok, again.Status, again.ToString());
                        Assert.AreEqual(5, again.Value);
                        Assert.AreEqual("{\"n\":2}", db.GetCharacter(id).Section("inventory"));
                    }
                    Assert.AreEqual(1, db.ReadAudit(1000, id).Count(e => e.Kind == AuditKinds.CharacterRestored));
                    AssertHistoryMatchesTheCharacter(db, id, "after the restore at " + crashAt);
                }
            }
        }

        /// <summary>Every kind of row schema 2 added must come back from the snapshot (compaction after every commit) and from the log alone, byte for byte.</summary>
        [TestCase(1L, TestName = "EveryNewRow_SurvivesTheSnapshot_CompactionAfterEveryCommit")]
        [TestCase(8L * 1024 * 1024, TestName = "EveryNewRow_SurvivesTheLogAlone_NoCompaction")]
        public void EveryNewRow_History_Devices_Nodes_Runs_Meta_RoundTrips(long compactAt)
        {
            string id;
            LeaseToken token;
            string hash = new string('a', 64);
            string alicesId, bobsId;
            using (LocalFileDatabase db = Open(folder, null, compactAt))
            {
                Prepare(db, out id, out token);
                AccountRecord alice = db.FindAccountByName("alice");
                AccountRecord bob = db.CreateAccount("bob", "hash", clock.NowMs).Value;
                alicesId = alice.Id;
                bobsId = bob.Id;
                Assert.AreEqual(DbStatus.Ok, db.IssueDeviceToken(bob.Id, hash, clock.NowMs, 1_000_000, "10.0.0.0/24").Status);
                Assert.AreEqual(DbStatus.Ok, db.PutNode(new NodeRecord { NodeId = "city-1", Role = "city", Serial = 7, AdvertiseHost = "10.0.0.5", AdvertisePort = 7770, SecretVersion = 2 }, clock.NowMs));
                Assert.AreEqual(DbStatus.Ok, db.PutRun(new RunRecord { RunId = "run-1", HostId = "dungeon-1", HostGeneration = 1, State = RunState.Open, Members = id, CreatedMs = clock.NowMs, ExpiresMs = clock.NowMs + 1000 }, clock.NowMs));
                Assert.AreEqual(2, db.RaiseMinScheme(2, clock.NowMs));
                Assert.AreEqual(DbStatus.Ok, db.SetPepperCheck(new PepperCheck("p1", new string('b', 64)), false, clock.NowMs).Status);
                db.TouchLastSeen(clock.NowMs + 5);
                Assert.AreEqual(DbStatus.Ok, db.BanAccount(alice.Id, 0, "testing", clock.NowMs, "operator-1").Status);
                db.Abandon();   // killed: nothing is folded on the way out
            }
            string instance = null, historyDump = null;
            for (int round = 0; round < 2; round++)   // the second round reads what the first one wrote back out (a clean close)
            {
                using (LocalFileDatabase db = Open(folder, null, compactAt))
                {
                    string dump = string.Join(",", db.ListHistory(id, 1000).Select(r => r.Version + r.Reason + r.SectionCount));
                    if (round == 0)
                    {
                        instance = db.GetDbInstanceId();
                        historyDump = dump;
                        Assert.IsNotEmpty(historyDump);
                    }
                    else
                    {
                        Assert.AreEqual(instance, db.GetDbInstanceId(), "the instance id is stable");
                        Assert.AreEqual(historyDump, dump);
                    }
                    AccountRecord alice = db.GetAccount(alicesId);
                    Assert.IsTrue(alice.Banned);
                    Assert.AreEqual(2, alice.SessionGen, "the ban bumped the session generation");
                    Assert.AreEqual(1, db.ListDeviceTokens(bobsId, clock.NowMs).Count, "bob's device token (only its hash) came back");
                    Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(hash, clock.NowMs + 1, 1_000_000, null, 0).Status);
                    Assert.AreEqual("city-1", db.GetNode("city-1").NodeId);
                    Assert.AreEqual(7, db.GetNode("city-1").Serial);
                    Assert.AreEqual(7770, db.GetNode("city-1").AdvertisePort);
                    Assert.AreEqual("run-1", db.GetRun("run-1").RunId);
                    Assert.AreEqual(RunState.Open, db.GetRun("run-1").State);
                    Assert.AreEqual(2, db.GetMinScheme());
                    Assert.AreEqual("p1", db.GetPepperCheck().PepperId);
                    Assert.AreEqual(clock.NowMs + 5, db.GetLastSeenMs());
                    Assert.AreEqual(1, db.GetHost("srv").Generation);
                    Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
                }
            }
        }
    }
}
#endif
