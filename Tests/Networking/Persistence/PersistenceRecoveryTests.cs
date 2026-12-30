#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// What the local database keeps through crashes: a commit is acknowledged only once it is in the log, a half-written commit
    /// never shows, a trade between two characters is never half applied, a damaged log is never silently skipped, and
    /// compaction can be interrupted at any step. A "crash" is the files closed as a killed process would leave them
    /// (<see cref="LocalFileDatabase.Abandon"/>), or a failure injected at a named point of the commit.
    /// </summary>
    public class PersistenceRecoveryTests
    {
        private const long Ttl = 30_000;
        private string folder;
        private ManualClock clock;

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "sm-db-recovery-" + Guid.NewGuid().ToString("N"));
            clock = new ManualClock();
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception) { }
        }

        private LocalFileDatabase Open(long compactAt = 8L * 1024 * 1024) =>
            LocalFileDatabase.Open(folder, new LocalFileOptions { CompactAtBytes = compactAt });

        private static SaveSet Set(string nonce, string section, string data)
        {
            var s = new SaveSet { Nonce = nonce };
            s.Sections[section] = data;
            return s;
        }

        private string WalPath()
        {
            string[] files = Directory.GetFiles(folder, "wal-*.log");
            Assert.AreEqual(1, files.Length, "one log");
            return files[0];
        }

        // ------------------------------------------------------------------ a clean restart
        [Test]
        public void EverythingCommitted_SurvivesAKill()
        {
            string accountId, characterId;
            LeaseToken token;
            using (LocalFileDatabase db = Open())
            {
                long gen = db.RegisterHost("srv", clock.NowMs);
                AccountRecord a = db.CreateAccount("alice", "hash", clock.NowMs).Value;
                CharacterRecord c = db.CreateCharacter(a.Id, "Aria", new Dictionary<string, string> { { "inventory", "{\"a\":1}" } }, 0, clock.NowMs).Value;
                LeaseGrant g = db.AcquireLease(c.Id, a.Id, new HostRef("srv", gen, "city"), clock.NowMs, Ttl).Value;
                Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, 1, Set("n1", "wallet", "{\"gold\":7}"), clock.NowMs, Ttl).Status);
                accountId = a.Id;
                characterId = c.Id;
                token = g.Token;
                db.Abandon(); // killed: no clean close, no compaction
            }
            using (LocalFileDatabase db = Open())
            {
                Assert.AreEqual(accountId, db.FindAccountByName("ALICE").Id);
                CharacterRecord c = db.GetCharacter(characterId);
                Assert.AreEqual(2, c.Version);
                Assert.AreEqual("{\"a\":1}", c.Section("inventory"));
                Assert.AreEqual("{\"gold\":7}", c.Section("wallet"));
                Assert.AreEqual("n1", c.LastNonce);
                Assert.AreEqual(token.Epoch, c.Lease.Epoch);
                // the host did not restart, so the lease is still the holder's
                Assert.AreEqual(DbStatus.Ok, db.Save(token, 2, Set("n2", "wallet", "{\"gold\":8}"), clock.NowMs, Ttl).Status);
                Assert.AreEqual(2, db.RegisterHost("srv", clock.NowMs), "generations continue");
            }
        }

        [Test]
        public void AServerThatRestarts_FindsItsOldLeasesVoid_WithoutWaiting()
        {
            string accountId, characterId;
            using (LocalFileDatabase db = Open())
            {
                long gen = db.RegisterHost("srv", clock.NowMs);
                AccountRecord a = db.CreateAccount("alice", "hash", clock.NowMs).Value;
                CharacterRecord c = db.CreateCharacter(a.Id, "Aria", null, 0, clock.NowMs).Value;
                db.AcquireLease(c.Id, a.Id, new HostRef("srv", gen, "city"), clock.NowMs, Ttl);
                accountId = a.Id;
                characterId = c.Id;
                db.Abandon();
            }
            using (LocalFileDatabase db = Open())
            {
                long gen2 = db.RegisterHost("srv", clock.NowMs); // the server is back a second later
                clock.Advance(1000);
                DbResult<LeaseGrant> r = db.AcquireLease(characterId, accountId, new HostRef("srv", gen2, "city"), clock.NowMs, Ttl);
                Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
                Assert.AreEqual(2, r.Value.Token.Epoch);
            }
        }

        // ------------------------------------------------------------------ crashes inside a commit
        [Test]
        public void ACrashBeforeTheLogIsWritten_LeavesNoTrace()
        {
            string characterId;
            LeaseToken token;
            using (LocalFileDatabase db = Open())
            {
                Prepare(db, out characterId, out token);
                db.FailPoint = where => { if (where == "wal.begin") throw new LocalFileDatabase.SimulatedCrash(where); };
                Assert.Throws<LocalFileDatabase.SimulatedCrash>(() => db.Save(token, 1, Set("n", "inventory", "{\"new\":1}"), clock.NowMs, Ttl));
                Assert.AreEqual("{}", db.GetCharacter(characterId).Section("inventory"), "memory was not changed either");
                db.Abandon();
            }
            using (LocalFileDatabase db = Open())
                Assert.AreEqual("{}", db.GetCharacter(characterId).Section("inventory"));
        }

        [Test]
        public void ACrashAfterTheLogIsWritten_IsAllOrNothing_NeverHalf()
        {
            // The frame is in the log but the writer died before it could answer: the commit may be there after the restart (the
            // writer then finds it by its nonce), but never half of it.
            string characterId;
            LeaseToken token;
            using (LocalFileDatabase db = Open())
            {
                Prepare(db, out characterId, out token);
                db.FailPoint = where => { if (where == "wal.written") throw new LocalFileDatabase.SimulatedCrash(where); };
                var set = Set("lost-ack", "inventory", "{\"new\":1}");
                set.Sections["wallet"] = "{\"gold\":9}";
                Assert.Throws<LocalFileDatabase.SimulatedCrash>(() => db.Save(token, 1, set, clock.NowMs, Ttl));
                db.Abandon();
            }
            using (LocalFileDatabase db = Open())
            {
                CharacterRecord c = db.GetCharacter(characterId);
                bool there = c.LastNonce == "lost-ack";
                Assert.AreEqual(there ? 2 : 1, c.Version);
                Assert.AreEqual(there ? "{\"new\":1}" : "{}", c.Section("inventory"));
                Assert.AreEqual(there ? "{\"gold\":9}" : "{\"gold\":0}", c.Section("wallet"), "both sections or neither");
            }
        }

        [Test]
        public void ATornFrame_AtTheEndOfTheLog_IsCutOff_AndNeverAcknowledgedDataSurvives()
        {
            string characterId;
            LeaseToken token;
            using (LocalFileDatabase db = Open())
            {
                Prepare(db, out characterId, out token);
                Assert.AreEqual(DbStatus.Ok, db.Save(token, 1, Set("good", "inventory", "{\"good\":1}"), clock.NowMs, Ttl).Status);
                db.Abandon();
            }
            string wal = WalPath();
            long goodLength = new FileInfo(wal).Length;
            // a frame that was being written when the power went: its first 20 bytes only
            using (var db = Open())
            {
                db.Save(token, 2, Set("torn", "inventory", "{\"torn\":" + new string('x', 500) + "}"), clock.NowMs, Ttl);
                db.Abandon();
            }
            using (var fs = new FileStream(wal, FileMode.Open, FileAccess.Write))
                fs.SetLength(goodLength + 20);

            var notes = new List<string>();
            using (LocalFileDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions { Log = notes.Add }))
            {
                CharacterRecord c = db.GetCharacter(characterId);
                Assert.AreEqual("{\"good\":1}", c.Section("inventory"));
                Assert.AreEqual(2, c.Version);
                Assert.AreEqual(1, notes.Count, "the cut-off is reported");
                Assert.AreEqual(goodLength, new FileInfo(wal).Length, "and the log is truncated to its valid part");
                Assert.AreEqual(DbStatus.Ok, db.Save(token, 2, Set("after", "inventory", "{\"after\":1}"), clock.NowMs, Ttl).Status, "new commits go on from there");
                db.Abandon();
            }
            using (LocalFileDatabase db = Open())
                Assert.AreEqual("{\"after\":1}", db.GetCharacter(characterId).Section("inventory"));
        }

        [Test]
        public void ADamagedFrame_InTheMiddle_RefusesToOpen()
        {
            string characterId;
            LeaseToken token;
            using (LocalFileDatabase db = Open())
            {
                Prepare(db, out characterId, out token);
                db.Save(token, 1, Set("a", "inventory", "{\"a\":1}"), clock.NowMs, Ttl);
                db.Save(token, 2, Set("b", "inventory", "{\"b\":2}"), clock.NowMs, Ttl);
                db.Save(token, 3, Set("c", "inventory", "{\"c\":3}"), clock.NowMs, Ttl);
                db.Abandon();
            }
            string wal = WalPath();
            byte[] bytes = File.ReadAllBytes(wal);
            // flip a byte inside the payload of the second-to-last frame (the frame after it stays valid: the middle is damaged)
            var starts = new List<int>();
            for (int offset = 0; offset < bytes.Length; offset += 12 + BitConverter.ToInt32(bytes, offset + 4))
                starts.Add(offset);
            int target = starts[starts.Count - 2];
            bytes[target + 12 + 6] ^= 0xFF;
            File.WriteAllBytes(wal, bytes);
            Assert.Throws<DbCorruptException>(() => Open().Dispose());
            Assert.AreEqual(bytes.Length, new FileInfo(wal).Length, "nothing was truncated: the damage is left for a person to look at");
        }

        [Test]
        public void ATradeBetweenTwoCharacters_IsNeverHalfApplied_WhereverTheCrash()
        {
            foreach (string crashAt in new[] { "wal.begin", "wal.written", "wal.flushed" })
            {
                string dir = Path.Combine(folder, crashAt);
                string idA, idB;
                LeaseToken ta, tb;
                using (LocalFileDatabase db = LocalFileDatabase.Open(dir))
                {
                    long gen = db.RegisterHost("srv", clock.NowMs);
                    AccountRecord a = db.CreateAccount("alice", "h", clock.NowMs).Value, b = db.CreateAccount("bob", "h", clock.NowMs).Value;
                    CharacterRecord ca = db.CreateCharacter(a.Id, "Aria", new Dictionary<string, string> { { "inventory", "{\"sword\":1}" } }, 0, clock.NowMs).Value;
                    CharacterRecord cb = db.CreateCharacter(b.Id, "Bryn", new Dictionary<string, string> { { "inventory", "{\"sword\":0}" } }, 0, clock.NowMs).Value;
                    var host = new HostRef("srv", gen, "city");
                    ta = db.AcquireLease(ca.Id, a.Id, host, clock.NowMs, Ttl).Value.Token;
                    tb = db.AcquireLease(cb.Id, b.Id, host, clock.NowMs, Ttl).Value.Token;
                    idA = ca.Id;
                    idB = cb.Id;
                    db.FailPoint = where => { if (where == crashAt) throw new LocalFileDatabase.SimulatedCrash(where); };
                    var items = new List<SaveItem>
                    {
                        new SaveItem { Token = ta, ExpectedVersion = 1, Set = Set("trade", "inventory", "{\"sword\":0}") },
                        new SaveItem { Token = tb, ExpectedVersion = 1, Set = Set("trade", "inventory", "{\"sword\":1}") },
                    };
                    Assert.Throws<LocalFileDatabase.SimulatedCrash>(() => db.SaveMany(items, clock.NowMs, Ttl));
                    db.Abandon();
                }
                using (LocalFileDatabase db = LocalFileDatabase.Open(dir))
                {
                    string sa = db.GetCharacter(idA).Section("inventory"), sb = db.GetCharacter(idB).Section("inventory");
                    bool before = sa == "{\"sword\":1}" && sb == "{\"sword\":0}";
                    bool after = sa == "{\"sword\":0}" && sb == "{\"sword\":1}";
                    Assert.IsTrue(before || after, $"crash at {crashAt}: the sword must be exactly once in the world, but A has {sa} and B has {sb}");
                    if (crashAt == "wal.begin")
                        Assert.IsTrue(before, "nothing was written");
                }
            }
        }

        // ------------------------------------------------------------------ compaction
        [Test]
        public void Compaction_KeepsEverything_AndStartsAFreshLog()
        {
            string characterId;
            LeaseToken token;
            using (LocalFileDatabase db = Open(compactAt: 4096))
            {
                Prepare(db, out characterId, out token);
                long version = 1;
                for (int i = 0; i < 60; i++)
                {
                    DbResult<long> r = db.Save(token, version, Set("n" + i, "inventory", "{\"i\":" + i + ",\"pad\":\"" + new string('p', 200) + "\"}"), clock.NowMs, Ttl);
                    Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
                    version = r.Value;
                }
                Assert.IsTrue(File.Exists(Path.Combine(folder, "snapshot.bin")), "the log grew past the limit: a snapshot was made");
                Assert.Less(db.WalBytes, 4096 + 400, "and the log started again");
                db.Abandon();
            }
            using (LocalFileDatabase db = Open(compactAt: 4096))
            {
                CharacterRecord c = db.GetCharacter(characterId);
                Assert.AreEqual(61, c.Version);
                StringAssert.StartsWith("{\"i\":59,", c.Section("inventory"));
                Assert.AreEqual("n59", c.LastNonce);
                Assert.AreEqual(1, Directory.GetFiles(folder, "wal-*.log").Length, "no leftover logs");
            }
        }

        [Test]
        public void ACrashDuringCompaction_LeavesAConsistentFolder()
        {
            string characterId;
            LeaseToken token;
            using (LocalFileDatabase db = Open())
            {
                Prepare(db, out characterId, out token);
                db.Save(token, 1, Set("a", "inventory", "{\"a\":1}"), clock.NowMs, Ttl);
                db.Abandon();
            }
            // (1) the snapshot was only half written: a stray temp file is ignored
            File.WriteAllBytes(Path.Combine(folder, "snapshot.bin.tmp"), new byte[] { 1, 2, 3 });
            using (LocalFileDatabase db = Open())
            {
                Assert.AreEqual("{\"a\":1}", db.GetCharacter(characterId).Section("inventory"));
                Assert.IsFalse(File.Exists(Path.Combine(folder, "snapshot.bin.tmp")), "and cleaned up");
                db.Abandon();
            }
            // (2) the snapshot was swapped in but the old log was not deleted yet: the leftover log is dead
            using (LocalFileDatabase db = Open(compactAt: 1))
            {
                db.Save(token, 2, Set("b", "inventory", "{\"b\":2}"), clock.NowMs, Ttl); // compacts at once
                db.Abandon();
            }
            File.WriteAllText(Path.Combine(folder, "wal-1.log"), "old log that must never be replayed");
            using (LocalFileDatabase db = Open())
            {
                Assert.AreEqual("{\"b\":2}", db.GetCharacter(characterId).Section("inventory"));
                Assert.IsFalse(File.Exists(Path.Combine(folder, "wal-1.log")), "dead logs are removed");
            }
        }

        [Test]
        public void ADamagedSnapshot_RefusesToOpen()
        {
            using (LocalFileDatabase db = Open(compactAt: 1))
            {
                Prepare(db, out _, out _);
                db.Abandon();
            }
            string snap = Path.Combine(folder, "snapshot.bin");
            byte[] bytes = File.ReadAllBytes(snap);
            bytes[bytes.Length - 5] ^= 0xFF;
            File.WriteAllBytes(snap, bytes);
            Assert.Throws<DbCorruptException>(() => Open().Dispose());
        }

        // ------------------------------------------------------------------ other processes
        [Test]
        public void ASecondOpen_OfTheSameFolder_IsRefused()
        {
            using (LocalFileDatabase first = Open())
            {
                Assert.Throws<DbUnavailableException>(() => Open().Dispose());
            }
            Open().Dispose(); // free again once the first is closed
        }

        [Test]
        public void AReadOnlyLook_NeedsNoLock_AndChangesNothing()
        {
            string characterId;
            using (LocalFileDatabase db = Open())
            {
                Prepare(db, out characterId, out LeaseToken token);
                using (LocalFileDatabase look = LocalFileDatabase.Open(folder, new LocalFileOptions { ReadOnly = true }))
                {
                    Assert.AreEqual("{}", look.GetCharacter(characterId).Section("inventory"));
                    Assert.Throws<DbUnavailableException>(() => look.RegisterHost("x", clock.NowMs));
                }
                db.Abandon();
            }
        }

        // ------------------------------------------------------------------ helper
        private void Prepare(LocalFileDatabase db, out string characterId, out LeaseToken token)
        {
            long gen = db.RegisterHost("srv", clock.NowMs);
            AccountRecord a = db.CreateAccount("alice", "hash", clock.NowMs).Value;
            CharacterRecord c = db.CreateCharacter(a.Id, "Aria", new Dictionary<string, string> { { "inventory", "{}" }, { "wallet", "{\"gold\":0}" } }, 0, clock.NowMs).Value;
            token = db.AcquireLease(c.Id, a.Id, new HostRef("srv", gen, "city"), clock.NowMs, Ttl).Value.Token;
            characterId = c.Id;
        }
    }
}
#endif
