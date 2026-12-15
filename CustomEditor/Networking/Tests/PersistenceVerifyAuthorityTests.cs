#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Adversarial verification, data integrity lens: single authority (INV-1, INV-4, INV-6). A lease names the host that holds it by server id AND generation, and a restart of a host (a new generation) voids every lease of
    /// the older generations. The database takes the host a caller names as given: these tests ask what happens when a caller names a generation that its server never reached.
    /// </summary>
    [TestFixture]
    public class VerifyHostGenerationTests
    {
        [TestCase(VRig.Memory)]
        [TestCase(VRig.File)]
        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        [TestCase(VRig.PoolSqlite)]
        [TestCase(VRig.PoolPostgres)]
        public void Verify_ALeaseForAGenerationTheHostNeverReached_IsRefused(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                var world = new VWorld(rig.Db);
                AccountRecord account = world.Account("future");
                CharacterRecord c = world.Char(account, "FutureHero");
                HostRef real = world.Host("s1", "city");                                   // generation 1: the only one s1 has ever had
                var claimed = new HostRef("s1", real.Generation + 49, "city");
                DbResult<LeaseGrant> r = rig.Db.AcquireLease(c.Id, account.Id, claimed, world.Clock.NowMs, VWorld.Ttl);
                IntegrityReport report = rig.Db.CheckIntegrity();
                Assert.AreNotEqual(DbStatus.Ok, r.Status,
                    kind + ": AcquireLease granted the character to generation " + claimed.Generation + " of s1 while s1 has only ever reached generation " + real.Generation +
                    "; the database's own integrity check says: " + (report.Ok ? "(clean)" : report.ToString()));
            }
        }

        /// <summary>The restart of a host is what voids its old leases. A holder that was granted a generation ahead of the registry is never older than the registry, so fencing the host (the operator's verb) does not touch it.</summary>
        [TestCase(VRig.Memory)]
        [TestCase(VRig.File)]
        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        public void Verify_AFencedHost_CannotKeepWriting_ByHavingNamedAGenerationAheadOfTheRegistry(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                var world = new VWorld(rig.Db);
                AccountRecord account = world.Account("unfenceable");
                CharacterRecord c = world.Char(account, "Unfenceable");
                HostRef real = world.Host("s1", "city");
                var claimed = new HostRef("s1", real.Generation + 49, "city");
                DbResult<LeaseGrant> r = rig.Db.AcquireLease(c.Id, account.Id, claimed, world.Clock.NowMs, VWorld.Ttl);
                if (!r.IsOk)
                    return;       // refused: the right answer, nothing more to prove
                long gen = rig.Db.FenceHost("s1", world.Clock.NowMs, "operator");
                DbResult<long> save = rig.Db.Save(r.Value.Token, r.Value.Record.Version, VWorld.Set("after-fence", "inventory", "still writing"), world.Clock.NowMs, VWorld.Ttl);
                Assert.AreEqual(DbStatus.Fenced, save.Status,
                    kind + ": the operator fenced s1 (its registry generation is now " + gen + ") but a holder that had named generation " + claimed.Generation + " is still a live writer: " + save);
            }
        }

        /// <summary>An unprotected ticket names no generation (ToGeneration 0), and the accepting host says which generation it is: the database must not believe a generation the registry has not reached.</summary>
        [TestCase(VRig.Memory)]
        [TestCase(VRig.File)]
        [TestCase(VRig.Sqlite)]
        [TestCase(VRig.Postgres)]
        [TestCase(VRig.PoolSqlite)]
        [TestCase(VRig.PoolPostgres)]
        public void Verify_AnAccept_ByAGenerationAheadOfTheRegistry_IsRefused(string kind)
        {
            using (VRig rig = VRig.Open(kind))
            {
                var world = new VWorld(rig.Db);
                AccountRecord account = world.Account("acceptfuture");
                CharacterRecord c = world.Char(account, "AcceptFuture");
                HostRef source = world.Host("s0", "city");
                HostRef dest = world.Host("s1", "dungeon:1");
                LeaseGrant grant = world.Take(c, source);
                DbResult<TransferTicket> ticket = rig.Db.BeginTransfer(grant.Token, grant.Record.Version, VWorld.Set("hand", "inventory", "x"), new HostRef("s1", 0, "dungeon:1"), world.Clock.NowMs, VWorld.Ttl, null);
                Assert.AreEqual(DbStatus.Ok, ticket.Status, ticket.ToString());
                var ahead = new HostRef("s1", dest.Generation + 6, "dungeon:1");
                DbResult<LeaseGrant> accepted = rig.Db.AcceptTransfer(c.Id, ticket.Value.TransferId, ahead, world.Clock.NowMs, VWorld.Ttl, "");
                IntegrityReport report = rig.Db.CheckIntegrity();
                Assert.AreNotEqual(DbStatus.Ok, accepted.Status,
                    kind + ": AcceptTransfer made generation " + ahead.Generation + " of s1 the holder while s1 has only ever reached generation " + dest.Generation + "; integrity check: " + (report.Ok ? "(clean)" : report.ToString()));
            }
        }
    }
}
#endif
