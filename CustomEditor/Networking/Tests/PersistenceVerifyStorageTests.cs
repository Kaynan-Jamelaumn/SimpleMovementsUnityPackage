#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Text;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Targeted adversarial checks of the storage layer on every provider kind (each test name starts with Verify_ and FAILS when it has found a real defect).</summary>
    [TestFixture(VRig.Memory)]
    [TestFixture(VRig.File)]
    [TestFixture(VRig.Sqlite)]
    [TestFixture(VRig.Postgres)]
    [TestFixture(VRig.PoolSqlite)]
    [TestFixture(VRig.PoolPostgres)]
    public class VerifyStorageTests
    {
        private readonly string kind;
        private VRig rig;
        private VWorld w;
        private IHubDatabase db => rig.Db;

        public VerifyStorageTests(string kind)
        {
            this.kind = kind;
        }

        [SetUp]
        public void SetUp()
        {
            rig = VRig.Open(kind);
            w = new VWorld(rig.Db);
        }

        [TearDown]
        public void TearDown()
        {
            if (rig != null)
                rig.Dispose();
        }

        // ------------------------------------------------------------------ housekeeping: "never entered" must mean never entered
        [Test]
        public void Verify_PurgeNeverEntered_KeepsAnAccountThatPlayedAndThenDeletedItsOnlyCharacter()
        {
            AccountRecord a = w.Account("veteran");
            CharacterRecord c = w.Char(a, "Aria");
            HostRef host = w.Host("city-1", "city");
            LeaseGrant g = w.Take(c, host);
            Assert.AreEqual(DbStatus.Ok, db.Release(g.Token, c.Version, null, w.Clock.NowMs));
            w.Clock.Advance(1000);
            Assert.AreEqual(DbStatus.Ok, db.DeleteCharacter(a.Id, c.Id, w.Clock.NowMs));
            // the account played for a while; the player deleted the only character; a month later the deleted character is purged
            w.Clock.Advance(40L * 24 * 3600 * 1000);
            BatchResult purged = db.PurgeDeletedCharacters(30L * 24 * 3600 * 1000, w.Clock.NowMs, 100);
            Assert.AreEqual(1, purged.Count, "the soft-deleted character is purged");
            // ... and the next house-keeping pass removes accounts that "never took a character into the world"
            db.PurgeNeverEnteredAccounts(14L * 24 * 3600 * 1000, w.Clock.NowMs, 100);
            Assert.IsNotNull(db.GetAccount(a.Id),
                "the account entered the world (epoch 1) and was erased as 'never entered' once the evidence (its purged character) was gone: the player lost the account and the name is free for anybody");
        }

        // ------------------------------------------------------------------ the slot limit under a race
        [Test]
        public void Verify_CreateCharacter_NeverExceedsTheAccountsSlotLimit_UnderConcurrentCreates()
        {
            if (!rig.IsSql)
                Assert.Ignore("the local-file providers serialise everything under one lock");
            AccountRecord a = w.Account("racer");
            const int Handles = 6;
            const int Rounds = 12;
            var handles = new List<IHubDatabase>();
            for (int i = 0; i < Handles; i++)
                handles.Add(rig.IsPooled ? db : rig.Second());
            string[] names = { "Aria", "Borin", "Caela", "Dorn", "Eryn", "Fenn" };
            // every round: a fresh account with a limit of ONE slot, six simultaneous creates through independent connections
            int worst = 0;
            string detail = "";
            for (int round = 0; round < Rounds; round++)
            {
                AccountRecord acc = w.Account("racer" + round);
                int round1 = round;
                DbResult<CharacterRecord>[] r = VWorld.Race(Handles, i => handles[i].CreateCharacter(acc.Id, names[i] + (char)('a' + round1), VWorld.Sections("card", "x"), 1, w.Clock.NowMs));
                int ok = r.Count(x => x.Status == DbStatus.Ok);
                int live = db.ListCharacters(acc.Id, w.Clock.NowMs).Count;
                if (live > worst)
                {
                    worst = live;
                    detail = "round " + round + ": " + string.Join(",", r.Select(x => x.Status));
                }
            }
            Assert.LessOrEqual(worst, 1, "an account with ONE slot ended up with " + worst + " characters (" + detail + ")");
        }

        // ------------------------------------------------------------------ PostgreSQL: purge against a concurrent lease (raw interleaving)
        [Test]
        public void Verify_PurgeNeverEntered_NeverErasesACharacterWhoseLeaseWasGrantedWhileItRuns()
        {
            if (!rig.IsPostgres)
                Assert.Ignore("a row-lock interleaving only PostgreSQL has (SQLite and the local-file providers have one writer)");
            AccountRecord a = w.Account("newbie");
            CharacterRecord c = w.Char(a, "Aria");
            w.Clock.Advance(20L * 24 * 3600 * 1000);
            using (DbConnection raw = rig.OpenRaw())
            {
                // another server is granting the lease RIGHT NOW: its transaction has not committed yet (what AcquireLease does: epoch + lease row update under the row lock)
                Exec(raw, "BEGIN");
                Exec(raw, "UPDATE sm_characters SET epoch = 1, lease_server = 'city-1', lease_generation = 1, lease_realm = 'city', lease_state = 1, lease_expires_ms = " + (w.Clock.NowMs + 30_000) + " WHERE id = '" + c.Id + "'");
                BatchResult result = null;
                Exception error = null;
                var t = new Thread(() =>
                {
                    try { result = db.PurgeNeverEnteredAccounts(14L * 24 * 3600 * 1000, w.Clock.NowMs, 100); }
                    catch (Exception e) { error = e; }
                }) { IsBackground = true };
                t.Start();
                Thread.Sleep(1500);   // the purge has read "no character with epoch > 0" and now waits on the row lock to delete the character
                Exec(raw, "COMMIT");
                Assert.IsTrue(t.Join(30_000), "the purge finished");
                Assert.IsNull(error, error != null ? error.ToString() : "");
            }
            CharacterRecord after = db.GetCharacter(c.Id);
            Assert.IsNotNull(after, "the character whose lease was granted (and committed) while the purge ran was deleted by the purge: the player is in the world with a character that no longer exists");
        }

        private static void Exec(DbConnection c, string sql)
        {
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        // ------------------------------------------------------------------ what text a section can hold
        [Test]
        public void Verify_ASectionTextIsStoredAsGivenOrRefusedCleanly_OnEveryProvider()
        {
            AccountRecord a = w.Account("texty");
            CharacterRecord c = w.Char(a, "Aria");
            HostRef host = w.Host("city-1", "city");
            LeaseGrant g = w.Take(c, host);
            long version = c.Version;
            string[] texts =
            {
                "plain",
                "nul:\0:inside",
                "lone-high-surrogate:\uD800:end",
                "lone-low-surrogate:\uDC00:end",
                "emoji:😀:fine",
            };
            var outcomes = new List<string>();
            for (int i = 0; i < texts.Length; i++)
            {
                string outcome;
                try
                {
                    DbResult<long> r = db.Save(g.Token, version, VWorld.Set("n" + i, "profile", texts[i]), w.Clock.NowMs, VWorld.Ttl);
                    if (r.IsOk)
                    {
                        version = r.Value;
                        string back = db.GetCharacter(c.Id).Section("profile");
                        outcome = back == texts[i] ? "stored exactly" : "stored but CHANGED to " + Escape(back);
                    }
                    else
                        outcome = "refused " + r.Status;
                }
                catch (DbUnavailableException e)
                {
                    outcome = "THREW Unavailable (" + e.Message.Substring(0, Math.Min(60, e.Message.Length)) + ")";
                }
                catch (Exception e)
                {
                    outcome = "THREW " + e.GetType().Name;
                }
                outcomes.Add(Escape(texts[i]) + " -> " + outcome);
            }
            string report = kind + ": " + string.Join("; ", outcomes);
            foreach (string o in outcomes)
                Assert.IsFalse(o.Contains("THREW") || o.Contains("CHANGED"),
                    "a section text must be stored as given or refused with a status, never throw or be silently rewritten. " + report);
        }

        private static string Escape(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder();
            foreach (char ch in s)
                sb.Append(ch < 32 || (ch >= 0xD800 && ch <= 0xDFFF) ? "\\u" + ((int)ch).ToString("X4") : ch.ToString());
            return sb.ToString();
        }

        // ------------------------------------------------------------------ the audit trail is the operators' forensic record
        [Test]
        public void Verify_ANodesAuditCall_CannotForgeTheAuthorityKindsTheDatabaseWritesItself()
        {
            AccountRecord a = w.Account("forged");
            CharacterRecord c = w.Char(a, "Aria");
            string[] authority =
            {
                AuditKinds.LeaseGranted, AuditKinds.LeaseVoided, AuditKinds.LeaseReleased, AuditKinds.TransferBegun, AuditKinds.TransferAccepted, AuditKinds.TransferAborted,
                AuditKinds.HostRegistered, AuditKinds.FencedWrite, AuditKinds.CharacterRestored, AuditKinds.AccountBanned, AuditKinds.DbInstanceChanged,
            };
            long t = w.Clock.NowMs;
            foreach (string kind in authority)
            {
                t += 1000;   // one per second: inside the audit budget
                db.Audit(kind, c.Id, a.Id, "forged-node", "forged line", t);
            }
            List<AuditEntry> rows = db.ReadAudit(500, null).Where(e => e.ServerId == "forged-node").ToList();
            Assert.AreEqual(0, rows.Count,
                "INodeDatabase.Audit says the authority-bearing kinds are written by the database itself, but a node's call stored " + rows.Count + " line(s) with such kinds and a server id of its choosing: " +
                string.Join(", ", rows.Select(r => r.Kind)));
        }

        // ------------------------------------------------------------------ an old transfer id: the provider must answer like the reference
        [Test]
        public void Verify_AnEndedTransfersIdIsStillKnown_WhileANewerOneIsPending_OnEveryProvider()
        {
            // the contract (IHubDatabase.GetTransfer): "the transfer with this id, pending or the last one that ended". Transfer 1 ended (accepted); transfer 2 of the same character is pending.
            AccountRecord a = w.Account("saga");
            CharacterRecord c = w.Char(a, "Aria");
            HostRef city = w.Host("city-1", "city"), dungeon = w.Host("dungeon-1", "dungeon"), other = w.Host("city-2", "city");
            LeaseGrant g = w.Take(c, city);
            VWorld.Saga first = w.BeginProtected(g, c.Version, dungeon);
            Assert.IsTrue(db.RedeemTransfer(first.TransferId, first.Hash, dungeon, "chan-A", w.Clock.NowMs, "inc", 1).IsOk);
            DbResult<LeaseGrant> accepted = db.AcceptTransfer(c.Id, first.TransferId, dungeon, w.Clock.NowMs, VWorld.Ttl, first.Hash);
            Assert.AreEqual(DbStatus.Ok, accepted.Status);
            VWorld.Saga second = w.BeginProtected(accepted.Value, first.Version, other, "another-secret");
            TransferInfo old = db.GetTransfer(first.TransferId);
            DbResult<RedeemGrant> again = db.RedeemTransfer(first.TransferId, first.Hash, dungeon, "chan-A", w.Clock.NowMs, "inc", 1);
            DbStatus delivered = db.MarkTransferDelivered(first.TransferId, w.Clock.NowMs);
            // the same script on the reference provider
            string reference;
            using (IHubDatabase mem = LocalFileDatabase.OpenInMemory())
            {
                var rw = new VWorld(mem);
                AccountRecord ra = rw.Account("saga");
                CharacterRecord rc = rw.Char(ra, "Aria");
                HostRef rcity = rw.Host("city-1", "city"), rdungeon = rw.Host("dungeon-1", "dungeon"), rother = rw.Host("city-2", "city");
                LeaseGrant rg = rw.Take(rc, rcity);
                VWorld.Saga f = rw.BeginProtected(rg, rc.Version, rdungeon);
                mem.RedeemTransfer(f.TransferId, f.Hash, rdungeon, "chan-A", rw.Clock.NowMs, "inc", 1);
                DbResult<LeaseGrant> acc = mem.AcceptTransfer(rc.Id, f.TransferId, rdungeon, rw.Clock.NowMs, VWorld.Ttl, f.Hash);
                rw.BeginProtected(acc.Value, f.Version, rother, "another-secret");
                TransferInfo o = mem.GetTransfer(f.TransferId);
                reference = (o == null ? "null" : o.State.ToString()) + "/" + mem.RedeemTransfer(f.TransferId, f.Hash, rdungeon, "chan-A", rw.Clock.NowMs, "inc", 1).Status + "/" + mem.MarkTransferDelivered(f.TransferId, rw.Clock.NowMs);
            }
            string mine = (old == null ? "null" : old.State.ToString()) + "/" + again.Status + "/" + delivered;
            Assert.AreEqual(reference, mine, kind + " answers about an ended transfer's id differently from the reference provider (state / redeem again / mark delivered)");
        }

        // ------------------------------------------------------------------ a transfer id is used once
        [Test]
        public void Verify_ATransferIdCannotBeGivenToTwoCharactersAtOnce()
        {
            if (!rig.IsPostgres || rig.IsPooled)
                Assert.Ignore("a check-then-write race between two connections of PostgreSQL (SQLite and the local-file providers serialise their writers)");
            const int Rounds = 40;
            HostRef city = w.Host("city-1", "city"), dungeon = w.Host("dungeon-1", "dungeon");
            IHubDatabase other = rig.Second();
            string worst = "";
            for (int round = 0; round < Rounds; round++)
            {
                AccountRecord a1 = w.Account("twin" + round + "a"), a2 = w.Account("twin" + round + "b");
                CharacterRecord c1 = w.Char(a1, "Twa" + VWorld.Tag(round)), c2 = w.Char(a2, "Twb" + VWorld.Tag(round));
                LeaseGrant g1 = w.Take(c1, city), g2 = w.Take(c2, city);
                string id = Ids.New();
                string hash = RedirectSecret.Hash(id, Encoding.UTF8.GetBytes("s"));
                DbResult<TransferTicket>[] r = VWorld.Race(2, i => (i == 0 ? db : other).BeginTransfer(i == 0 ? g1.Token : g2.Token, 1, VWorld.Set("b" + i, "wallet", "x"), dungeon, w.Clock.NowMs, VWorld.Ttl, new TransferProtection(id, hash)));
                if (r.Count(x => x.IsOk) == 2)
                {
                    worst = "round " + round + ": both hand-offs with the id " + id.Substring(0, 8) + " were acknowledged";
                    break;
                }
            }
            Assert.AreEqual("", worst, "one transfer id was acknowledged for two characters (the redemption then finds an arbitrary one of them): " + worst);
        }

        // ------------------------------------------------------------------ batched housekeeping: the batch is a limit, 'more' is true, and the work drains
        [Test]
        public void Verify_BatchedHousekeeping_NeverExceedsTheBatch_ReportsMoreTruthfully_AndDrains()
        {
            // 5 deleted characters, 5 history-heavy characters
            var accounts = new List<AccountRecord>();
            HostRef host = w.Host("city-1", "city");
            for (int i = 0; i < 5; i++)
            {
                AccountRecord a = w.Account("batch" + i);
                accounts.Add(a);
                CharacterRecord c = w.Char(a, "Bat" + (char)('a' + i));
                Assert.AreEqual(DbStatus.Ok, db.DeleteCharacter(a.Id, c.Id, w.Clock.NowMs));
            }
            w.Clock.Advance(100_000);
            int total = 0, calls = 0;
            BatchResult r;
            do
            {
                r = db.PurgeDeletedCharacters(10_000, w.Clock.NowMs, 2);
                Assert.LessOrEqual(r.Count, 2, "a batch of 2 purged " + r.Count);
                total += r.Count;
                Assert.Less(++calls, 10, "the purge does not drain");
                if (r.More)
                    Assert.AreEqual(2, r.Count, "More=true with a batch that is not full");
            } while (r.More);
            Assert.AreEqual(5, total, "everything deleted was purged, in batches");
            Assert.AreEqual(0, db.PurgeDeletedCharacters(10_000, w.Clock.NowMs, 2).Count, "nothing is left");
            // the audit: a lot of lines, pruned in batches of 3
            for (int i = 0; i < 12; i++)
                db.Audit("note", null, null, "s0", "line " + i, w.Clock.NowMs + i * 1000);
            w.Clock.Advance(10_000_000);
            total = 0;
            calls = 0;
            do
            {
                r = db.PruneAudit(1_000_000, w.Clock.NowMs, 3);
                Assert.LessOrEqual(r.Count, 3, "an audit batch of 3 pruned " + r.Count);
                total += r.Count;
                Assert.Less(++calls, 100, "the audit prune does not drain");
                if (r.More)
                    Assert.AreEqual(3, r.Count, "More=true with a batch that is not full");
            } while (r.More);
            Assert.AreEqual(0, db.ReadAudit(1000, null).Count(e => e.Kind == "note"), "every old line is gone");
        }

        // ------------------------------------------------------------------ read-modify-write on the meta table without a lock
        [Test]
        public void Verify_TwoHubsClaimingTheDatabaseAtOnce_NeverGetTheSameEpoch()
        {
            if (!rig.IsSql || rig.IsPooled)
                Assert.Ignore("needs two independent connections (the pool routes both claims through one lane)");
            const int Handles = 4;
            const int Rounds = 25;
            var handles = new List<IHubDatabase> { db };
            for (int i = 1; i < Handles; i++)
                handles.Add(rig.Second());
            string duplicate = "";
            for (int round = 0; round < Rounds && duplicate == ""; round++)
            {
                long[] epochs = VWorld.Race(Handles, i => handles[i].ClaimHubEpoch(w.Clock.NowMs));
                if (epochs.Distinct().Count() != Handles)
                    duplicate = "round " + round + ": the epochs were " + string.Join(",", epochs);
            }
            Assert.AreEqual("", duplicate, "two hubs claimed the database at once and were given the SAME epoch, so each believes it is the only one that may grant authority (" + duplicate + ")");
        }

        [Test]
        public void Verify_AMinimumSchemeRaisedByTwoCallersAtOnce_NeverEndsLowerThanTheHighest()
        {
            if (!rig.IsSql || rig.IsPooled)
                Assert.Ignore("needs two independent connections");
            IHubDatabase other = rig.Second();
            string bad = "";
            for (int round = 0; round < 40 && bad == ""; round++)
            {
                int high = 10 + round * 2, low = high - 1;
                VWorld.Race(2, i => i == 0 ? db.RaiseMinScheme(high, w.Clock.NowMs) : other.RaiseMinScheme(low, w.Clock.NowMs));
                int now = db.GetMinScheme();
                if (now < high)
                    bad = "round " + round + ": raised to " + high + " and " + low + " at once, the minimum scheme ended at " + now;
            }
            Assert.AreEqual("", bad, "the minimum password scheme is a high-water mark that must never go down, but a concurrent raise lowered it (" + bad + ")");
        }

        [Test]
        public void Verify_TwoDifferentPepperChecksSetAtOnce_NeverBothSucceed_WhenReplacingIsNotAllowed()
        {
            if (!rig.IsSql || rig.IsPooled)
                Assert.Ignore("needs two independent connections");
            IHubDatabase other = rig.Second();
            string bad = "";
            for (int round = 0; round < 40 && bad == ""; round++)
            {
                SqlRawClear("pepper_check");
                var a = new PepperCheck("A" + round, RedirectSecret.Hash("a", Encoding.UTF8.GetBytes("1")));
                var b = new PepperCheck("B" + round, RedirectSecret.Hash("b", Encoding.UTF8.GetBytes("2")));
                DbResult<PepperCheck>[] r = VWorld.Race(2, i => i == 0 ? db.SetPepperCheck(a, false, w.Clock.NowMs) : other.SetPepperCheck(b, false, w.Clock.NowMs));
                if (r.Count(x => x.IsOk) == 2)
                    bad = "round " + round + ": both a pepper check of one pepper and one of ANOTHER pepper were accepted";
            }
            Assert.AreEqual("", bad, "a second, different pepper check must be refused (Exists) unless replacing is allowed: " + bad);
        }

        private void SqlRawClear(string key) => rig.RawExec("DELETE FROM sm_meta WHERE key = '" + key + "'");

        // ------------------------------------------------------------------ one poisoned section must not take the whole lane down (pooled)
        [Test]
        public void Verify_APoisonedSave_DoesNotOpenTheCircuitBreakerOfALaneForEveryoneElse()
        {
            if (!rig.IsPooled)
                Assert.Ignore("the pool's circuit breaker");
            var pool = (PooledCharacterDatabase)db;
            // two characters on the SAME lane, one honest and one that sends text the database cannot store
            AccountRecord a = w.Account("lane");
            CharacterRecord victim = null, villain = null;
            for (int i = 0; i < 60 && (victim == null || villain == null); i++)
            {
                CharacterRecord c = w.Char(a, "Name" + VWorld.Tag(i));
                if (villain == null)
                    villain = c;
                else if (pool.LaneOf(c.Id) == pool.LaneOf(villain.Id))
                    victim = c;
            }
            Assert.IsNotNull(victim, "two characters on one lane");
            HostRef host = w.Host("city-1", "city");
            LeaseGrant gv = w.Take(villain, host);
            LeaseGrant gh = w.Take(victim, host);
            for (int i = 0; i < 8; i++)
            {
                try { db.Save(gv.Token, villain.Version, VWorld.Set("p" + i, "profile", "x\0y"), w.Clock.NowMs, VWorld.Ttl); }
                catch (DbUnavailableException) { }
                catch (Exception) { }
            }
            DbResult<long> honest;
            try
            {
                honest = db.Save(gh.Token, victim.Version, VWorld.Set("honest", "profile", "fine"), w.Clock.NowMs, VWorld.Ttl);
            }
            catch (DbUnavailableException e)
            {
                honest = DbResult<long>.Fail(DbStatus.Unavailable, e.Message);
            }
            Assert.AreEqual(DbStatus.Ok, honest.Status, "an honest character on the same lane could not save after another character's poisoned saves: " + honest.Message + " (lane breaker " + pool.GetBreakerState(pool.LaneOf(victim.Id)) + ")");
        }
    }
}
#endif
