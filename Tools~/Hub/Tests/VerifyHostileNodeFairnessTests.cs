using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the hub core, round 2, part 4: what one compromised node's traffic does to ANOTHER node's latency through the real stack (real sockets, the real database service, the pooled database with its own priority classes and deadlines), on
    /// each provider. The LocalFile database runs behind the pool of ONE lane with the production deadline (5 s) that HubDatabases.Open gives it; SQLite and PostgreSQL use the rig's own pools (SQLite one lane, PostgreSQL four, a 2.5 s deadline for both).
    /// A test that FAILS is a finding. Names start with Verify_. Every number printed comes from the run that printed it (4-core shared container, .NET 8 JIT, hub and nodes in one process, loopback).
    /// </summary>
    [TestFixture(RigDb.LocalFile)]
    [TestFixture(RigDb.Sqlite)]
    [TestFixture(RigDb.Postgres)]
    public class VerifyHostileNodeFairnessTests
    {
        private readonly RigDb kind;

        public VerifyHostileNodeFairnessTests(RigDb kind)
        {
            this.kind = kind;
        }

        private HubRig Start()
        {
            var o = new HubRigOptions { Db = kind };
            if (kind == RigDb.LocalFile)
                o.WrapDb = raw => new TestDatabase(new PooledCharacterDatabase(i => raw, new PoolOptions { Lanes = 1, OpDeadlineMs = 5000 }, 15_000));
            return HubRig.Start(o);
        }

        /// <summary>
        /// One node keeps about 240 RenewLease requests (any token: a database call each, answered NotFound or Fenced) in flight. RenewLease is class 0 in the hub's scheduler AND the Control class of the database pool: both serve a lower class only after it has AGED (one class per 2 s).
        /// An honest node's save (class 1), its player's login (AcquireLease, class 2) and a report (class 3) therefore wait for whole seconds in the hub, and again in the pool, on every provider. The honest node's own requests are all answered Ok in the end: it is the LATENCY
        /// (and, with a 2.5 s database deadline, the deadline) that one node's cheapest request takes from everybody.
        /// </summary>
        [Test]
        public void Verify_ARenewFlood_DoesNotDelayAnotherNodesSavesAndLoginsByWholeSeconds()
        {
            using (HubRig rig = Start())
            {
                var stop = new ManualResetEventSlim(false);
                Thread flood = null;
                try
                {
                    TestNode good = rig.ConnectedNode("city-1");
                    AccountRecord ga = rig.NewAccount();
                    CharacterRecord hero = rig.NewCharacter(ga);
                    LinkGrant gg = rig.Enter(good, ga, hero, 1);
                    LinkToken gt = TestNode.TokenOf(gg);
                    long version = gg.Character.Version;
                    AccountRecord la = rig.NewAccount();
                    var loginHeroes = new List<CharacterRecord>();
                    for (int i = 0; i < 1; i++)
                        loginHeroes.Add(rig.NewCharacter(la, "Login" + i + Guid.NewGuid().ToString("N").Substring(0, 5)));

                    TestNode bad = rig.ConnectedNode("rogue-1");
                    bad.Record = false;
                    long answered = 0;
                    bad.Tap = m =>
                    {
                        if (m is LinkResponse)
                            Interlocked.Increment(ref answered);
                    };

                    long Save()
                    {
                        var sw = Stopwatch.StartNew();
                        LinkResponse r = good.Call(new RpcSave(gt, version, SaveSetOf("{\"i\":1}")), 60_000, 60_000);
                        Assert.IsNotNull(r, "the honest node's save got no answer");
                        Assert.AreEqual(DbStatus.Ok, r.Status, "the honest node's save: " + TestNode.Describe(r));
                        version = ((RpcSaveResult)r.Body).Version;
                        return sw.ElapsedMilliseconds;
                    }

                    var baseline = new List<long>();
                    for (int i = 0; i < 15; i++)
                        baseline.Add(Save());
                    baseline.Sort();
                    long baseMedian = baseline[baseline.Count / 2];

                    long sent = 0;
                    flood = new Thread(() =>
                    {
                        try
                        {
                            while (!stop.IsSet)
                            {
                                if (sent - Interlocked.Read(ref answered) >= 240)
                                {
                                    Thread.Sleep(0);
                                    continue;
                                }
                                bad.Request(new RpcRenewLease(new LinkToken(Ids.New(), "city", 1)), 60_000, null, bad.NextRequestId > 2 ? bad.NextRequestId - 1 : 0);
                                sent++;
                            }
                        }
                        catch (Exception)
                        {
                        }
                    }) { IsBackground = true };
                    flood.Start();
                    Thread.Sleep(500);

                    long saveMs = 0, loginMs = 0, reportMs = 0;
                    DbStatus loginStatus = DbStatus.Ok, reportStatus = DbStatus.Ok;
                    var probes = new List<Thread>();
                    probes.Add(new Thread(() =>
                    {
                        // a player logs in: the account front has granted the connection (made here), then the node asks for the lease
                        CharacterRecord c = loginHeroes[0];
                        rig.Grant(good, 100, la, c);
                        var sw = Stopwatch.StartNew();
                        LinkResponse r = good.Call(new RpcAcquireLease(c.Id, RealmIds.City), 60_000, 60_000);
                        loginMs = sw.ElapsedMilliseconds;
                        loginStatus = r == null ? DbStatus.Unavailable : r.Outcome == RpcOutcome.Executed ? r.Status : DbStatus.Denied;
                    }));
                    probes.Add(new Thread(() =>
                    {
                        var sw = Stopwatch.StartNew();
                        LinkResponse r = good.Call(new RpcReport(ReportKind.Info, "", "probe"), 60_000, 60_000);
                        reportMs = sw.ElapsedMilliseconds;
                        reportStatus = r == null ? DbStatus.Unavailable : r.Outcome == RpcOutcome.Executed ? r.Status : DbStatus.Denied;
                    }));
                    foreach (Thread t in probes)
                        t.Start();
                    saveMs = Save();
                    foreach (Thread t in probes)
                        t.Join(40_000);
                    stop.Set();
                    flood.Join(5000);
                    TestContext.Out.WriteLine("MEASURE " + kind + ": another node's latency while one node keeps ~240 RenewLease in flight (it sent " + sent + "): save " + saveMs + " ms (alone: median " + baseMedian + " ms), login AcquireLease " + loginMs + " ms (" + loginStatus + "), report " + reportMs + " ms (" + reportStatus + ") (4-core shared container, .NET 8 JIT)");
                    Assert.AreEqual(DbStatus.Ok, loginStatus, "the player's login was answered " + loginStatus + " after " + loginMs + " ms");
                    // PLACEHOLDER bound: a few hundred milliseconds are what a busy hub may add; whole seconds are a lever
                    Assert.Less(Math.Max(saveMs, loginMs), 1000, "another node's save took " + saveMs + " ms and its player's login " + loginMs + " ms (alone a save takes ~" + baseMedian + " ms) because one node kept class 0 busy (PLACEHOLDER bound 1000 ms)");
                }
                finally
                {
                    stop.Set();
                    flood?.Join(5000);
                    if (kind == RigDb.LocalFile && rig.TestDb != null)
                        try { rig.TestDb.Dispose(); } catch (Exception) { }
                }
            }
        }

        private static SaveSet SaveSetOf(string profile) => SaveSet.Of(Seed.Nonce(), new Dictionary<string, string> { { "profile", profile } });
    }
}
