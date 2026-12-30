#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Reflection;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Adversarial verification, data integrity lens: what the database promises when SEVERAL connections (the hub's pool lanes, a second hub process, an operator tool) work on the same rows at the same time, and what the
    /// audit trail promises when a node misuses it. The in-process provider serialises its own callers with a lock, so a race through ONE provider instance proves nothing about the row locks: every test here uses
    /// separate connections. Each test is named Verify_ and is meant to FAIL when it proves a defect.
    /// </summary>
    [TestFixture]
    public class VerifyRowLockTests
    {
        private static void Wait(Func<bool> condition, int timeoutMs, string what)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!condition())
            {
                if (DateTime.UtcNow > end)
                    Assert.Fail("timed out waiting for " + what);
                Thread.Sleep(5);
            }
        }

        private static bool IsLockNotAvailable(Exception e)
        {
            for (Exception x = e; x != null; x = x.InnerException)
            {
                PropertyInfo state = x.GetType().GetProperty("SqlState");
                if (state != null && Convert.ToString(state.GetValue(x, null)) == "55P03")
                    return true;
                if ((x.Message ?? "").IndexOf("could not obtain lock", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static void Exec(DbConnection c, string sql)
        {
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        private static object Scalar(DbConnection c, string sql)
        {
            using (DbCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                return cmd.ExecuteScalar();
            }
        }

        /// <summary>
        /// UPDATE sm_characters ... WHERE id = @id carries no version predicate: the compare-and-swap of a save is the row lock taken when the header is read (SELECT ... FOR UPDATE). A provider instance serialises its own
        /// callers, so only separate connections show whether the lock is really what keeps two writers of one version from both being acknowledged (the lost update).
        /// </summary>
        [TestCase(VRig.Postgres)]
        public void Verify_SeveralConnections_SavingTheSameVersionAtOnce_NeverBothCommit(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                const int Handles = 4;
                const int Rounds = 250;
                var dbs = new List<IHubDatabase> { rig.Db };
                for (int i = 1; i < Handles; i++)
                    dbs.Add(rig.Second());
                var world = new VWorld(rig.Db);
                AccountRecord account = world.Account("rowlock");
                HostRef host = world.Host("s0", "city");
                CharacterRecord c = world.Char(account, "RowLock");
                LeaseGrant grant = world.Take(c, host);
                long version = grant.Record.Version;
                var failures = new List<string>();
                for (int round = 0; round < Rounds && failures.Count < 3; round++)
                {
                    long expected = version;
                    DbStatus[] answers = VWorld.Race(Handles, i =>
                    {
                        try
                        {
                            return dbs[i].Save(grant.Token, expected, VWorld.Set("r" + round + "-" + i, "inventory", "writer-" + i + "-round-" + round), world.Clock.NowMs, VWorld.Ttl).Status;
                        }
                        catch (DbUnavailableException)
                        {
                            return DbStatus.Unavailable;
                        }
                    });
                    int ok = answers.Count(a => a == DbStatus.Ok);
                    long stored = rig.Db.GetCharacterHeader(c.Id).Version;
                    if (ok > 1)
                        failures.Add("round " + round + ": " + ok + " writers of version " + expected + " were all acknowledged (" + string.Join(",", answers) + "), the stored version is " + stored);
                    else if (stored < expected + ok || stored > expected + 1)
                        failures.Add("round " + round + ": " + ok + " acknowledged write(s) of version " + expected + " but the stored version is " + stored);
                    version = stored;
                }
                Assert.IsEmpty(failures, kind + ": two connections saved the same version and both were told it was committed (a lost update): the compare-and-swap lives only in the row lock\n" + string.Join("\n", failures));
            }
        }

        /// <summary>
        /// A trade locks several characters. Two transactions that lock the same rows in opposite orders deadlock, and PostgreSQL then aborts one of them with an error. The provider sorts the ids so that every
        /// SaveMany takes its row locks in ONE global order; this proves it directly: another connection holds the lowest id, a SaveMany that lists the HIGHER id first is made to wait on it, and while it waits it must not
        /// hold the higher row (a lock held while waiting is the first half of a deadlock).
        /// </summary>
        [Test]
        public void Verify_SaveMany_TakesItsRowLocksInOneGlobalOrder_WhateverOrderItsItemsAreListedIn()
        {
            using (VRig rig = VRig.Open(VRig.Postgres))
            {
                var world = new VWorld(rig.Db);
                AccountRecord account = world.Account("lockorder");
                HostRef host = world.Host("s0", "city");
                CharacterRecord[] two = { world.Char(account, "OrderOne"), world.Char(account, "OrderTwo") };
                CharacterRecord low = two.OrderBy(x => x.Id, StringComparer.Ordinal).First();
                CharacterRecord high = two.OrderBy(x => x.Id, StringComparer.Ordinal).Last();
                LeaseGrant gl = world.Take(low, host), gh = world.Take(high, host);
                // the caller lists the HIGH id first
                var items = new List<SaveItem>
                {
                    new SaveItem { Token = gh.Token, ExpectedVersion = gh.Record.Version, Set = VWorld.Set("lo-hi", "inventory", "high") },
                    new SaveItem { Token = gl.Token, ExpectedVersion = gl.Record.Version, Set = VWorld.Set("lo-lo", "inventory", "low") },
                };
                DbResult<List<long>> result = default;
                Exception error = null;
                bool highWasLockedWhileWaiting = false;
                using (DbConnection holder = rig.OpenRaw())
                using (DbConnection probe = rig.OpenRaw())
                {
                    Exec(holder, "BEGIN");
                    Exec(holder, "SELECT id FROM sm_characters WHERE id = '" + low.Id + "' FOR UPDATE");
                    var t = new Thread(() =>
                    {
                        try { result = rig.Db.SaveMany(items, world.Clock.NowMs, VWorld.Ttl); }
                        catch (Exception e) { error = e; }
                    }) { IsBackground = true, Name = "verify-saveMany" };
                    t.Start();
                    try
                    {
                        Wait(() => Convert.ToInt64(Scalar(probe, "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'")) >= 1, 15_000,
                            "the SaveMany to block on the row another connection holds");
                        Exec(probe, "BEGIN");
                        try
                        {
                            Exec(probe, "SELECT id FROM sm_characters WHERE id = '" + high.Id + "' FOR UPDATE NOWAIT");
                        }
                        catch (Exception e) when (IsLockNotAvailable(e))
                        {
                            highWasLockedWhileWaiting = true;
                        }
                        finally
                        {
                            try { Exec(probe, "ROLLBACK"); } catch (Exception) { }
                        }
                    }
                    finally
                    {
                        Exec(holder, "ROLLBACK");
                        t.Join(30_000);
                    }
                }
                Assert.IsNull(error, "SaveMany threw: " + error);
                Assert.AreEqual(DbStatus.Ok, result.Status, "the SaveMany itself must succeed once the other connection lets go: " + result);
                Assert.IsFalse(highWasLockedWhileWaiting,
                    "a SaveMany that waits for the lowest id was already holding the row lock of the higher id it was handed first: locks are taken in the caller's order, not in one global order, so two trades that list the same pair in opposite orders deadlock");
            }
        }

        // ------------------------------------------------------------------ the audit trail

        /// <summary>The audit trail is for RARE state changes: a per-second budget drops the rest. The budget's second comes from the nowMs the CALLER supplies, so a caller that alternates two timestamps never exhausts it.</summary>
        [TestCase(VRig.Memory)]
        [TestCase(VRig.File)]
        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        [TestCase(VRig.PoolSqlite)]
        [TestCase(VRig.PoolPostgres)]
        public void Verify_TheAuditBudget_CannotBeResetByTheClockTheCallerSupplies(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                int before = rig.Db.ReadAudit(100_000, null).Count;
                const int Calls = 400;
                for (int i = 0; i < Calls; i++)
                    rig.Db.Audit("note", null, null, "s0", "line " + i, (i % 2 == 0 ? 10_000_000L : 20_000_000L));
                int stored = rig.Db.ReadAudit(100_000, null).Count - before;
                // two distinct seconds, 20 lines each at most (AuditLinesPerSecond); a little slack for rounding
                Assert.LessOrEqual(stored, 60,
                    kind + ": " + Calls + " audit calls alternating two timestamps stored " + stored + " lines: the per-second budget is keyed by the caller's clock, so a caller (a compromised node) writes the trail without bound");
            }
        }

        /// <summary>
        /// The budget is ONE for everything: a node's free-form audit lines and the database's own record of a refused (fenced) write. A node that spends the budget first hides the evidence of the stale writes it makes next.
        /// </summary>
        [TestCase(VRig.Memory)]
        [TestCase(VRig.File)]
        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        [TestCase(VRig.PoolSqlite)]
        [TestCase(VRig.PoolPostgres)]
        public void Verify_ANodesAuditFlood_DoesNotHideTheDatabasesOwnRecordOfItsFencedWrite(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                var world = new VWorld(rig.Db);
                AccountRecord account = world.Account("flood");
                HostRef stale = world.Host("s-stale", "city");
                HostRef fresh = world.Host("s-fresh", "city");
                CharacterRecord c = world.Char(account, "FloodHero");
                LeaseGrant first = world.Take(c, stale);
                world.Clock.Advance(VWorld.Ttl + 1000);       // the lease runs out and another server takes the character
                world.Take(c, fresh);
                long now = world.Clock.NowMs;
                for (int i = 0; i < 200; i++)
                    rig.Db.Audit("note", null, null, "s-stale", "flood " + i, now);
                DbResult<long> refused = rig.Db.Save(first.Token, first.Record.Version, VWorld.Set("stale-write", "inventory", "stale"), now, VWorld.Ttl);
                Assert.AreEqual(DbStatus.Fenced, refused.Status, "the stale host's write must be refused");
                List<AuditEntry> trail = rig.Db.ReadAudit(100_000, c.Id);
                Assert.IsTrue(trail.Any(e => e.Kind == AuditKinds.FencedWrite),
                    kind + ": the database refused a stale host's write but the audit trail has no write.fenced line for the character, because a flood of the node's own audit lines used up the one shared per-second budget (" +
                    string.Join(", ", trail.Select(e => e.Kind).Distinct()) + ")");
            }
        }
    }

    /// <summary>The pool's promise: "each character is hash-routed to ONE instance, so the same character is always on the same lane". Every call that names one character must run on that character's lane.</summary>
    [TestFixture]
    public class VerifyPoolRoutingTests
    {
        [TestCase(VRig.PoolSqlite)]
        [TestCase(VRig.PoolPostgres)]
        public void Verify_EveryCallThatNamesOneCharacter_RunsOnThatCharactersLane(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                var pool = (PooledCharacterDatabase)rig.Db;
                var world = new VWorld(rig.Db);
                AccountRecord account = world.Account("routing");
                HostRef source = world.Host("s0", "city");
                HostRef dest = world.Host("s1", "city");
                var wrong = new List<string>();
                int lanesSeen = 0;
                var seenLanes = new HashSet<int>();
                for (int i = 0; i < 14; i++)
                {
                    CharacterRecord c = world.Char(account, "Route" + "bcdfghjkmnpqrt"[i]);
                    int lane = pool.LaneOf(c.Id);
                    if (seenLanes.Add(lane))
                        lanesSeen++;

                    void Expect(string what, Action call)
                    {
                        long[] before = pool.Stats().Executed;
                        call();
                        long[] after = pool.Stats().Executed;
                        for (int l = 0; l < after.Length; l++)
                        {
                            long delta = after[l] - before[l];
                            if (l == lane && delta != 1)
                                wrong.Add(what + " of " + c.Name + " (lane " + lane + ") ran " + delta + " time(s) on its own lane");
                            if (l != lane && delta != 0)
                                wrong.Add(what + " of " + c.Name + " (lane " + lane + ") ran on lane " + l);
                        }
                    }

                    LeaseGrant grant = null;
                    Expect("AcquireLease", () => grant = world.Take(c, source));
                    Expect("RenewLease", () => rig.Db.RenewLease(grant.Token, world.Clock.NowMs, VWorld.Ttl));
                    long version = grant.Record.Version;
                    Expect("Save", () => version = rig.Db.Save(grant.Token, version, VWorld.Set("n" + i, "inventory", "a"), world.Clock.NowMs, VWorld.Ttl).Value);
                    Expect("GetCharacter", () => rig.Db.GetCharacter(c.Id));
                    Expect("GetCharacterHeader", () => rig.Db.GetCharacterHeader(c.Id));
                    Expect("Release", () => rig.Db.Release(grant.Token, version, null, world.Clock.NowMs));
                }
                Assert.GreaterOrEqual(lanesSeen, 2, "the characters of the test should have spread over at least two lanes");
                Assert.IsEmpty(wrong, kind + ": a call that names one character ran on a lane other than that character's\n" + string.Join("\n", wrong.Take(8)));
            }
        }
    }
}
#endif
