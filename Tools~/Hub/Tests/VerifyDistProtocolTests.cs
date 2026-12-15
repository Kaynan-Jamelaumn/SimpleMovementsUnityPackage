using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>Counts how often each nonce reached the provider (a request that executes twice shows up as a nonce that arrives twice).</summary>
    public sealed class VerifyDistNonceCountDatabase : TestDatabase
    {
        public readonly ConcurrentDictionary<string, int> Seen = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);

        public VerifyDistNonceCountDatabase(IHubDatabase inner) : base(inner)
        {
        }

        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs)
        {
            Seen.AddOrUpdate(set.Nonce ?? "", 1, (k, v) => v + 1);
            return base.Save(token, expectedVersion, set, nowMs, ttlMs);
        }

        public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs)
        {
            foreach (SaveItem i in items)
                Seen.AddOrUpdate(i.Set.Nonce ?? "", 1, (k, v) => v + 1);
            return base.SaveMany(items, nowMs, ttlMs);
        }
    }

    // ====================================================================================================================================================
    // INV-9 under a node that duplicates, replays, acknowledges too much, asks about everything and has its link cut at message boundaries (the hub's ledger is never restarted here).
    // The oracle: every request carries a nonce nobody else uses; a nonce that reaches the provider twice is a request that ran twice.
    // ====================================================================================================================================================
    [TestFixture]
    public class VerifyDistDuplicateTests
    {
        private static int EnvInt(string name, int fallback)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return int.TryParse(v, out int n) && n > 0 ? n : fallback;
        }

        [TestCase(RigDb.LocalFile, 31)]
        [TestCase(RigDb.Sqlite, 32)]
        public void Verify_DuplicatesReplaysAcksResolvesAndLinkCuts_NeverMakeARequestRunTwice(RigDb kind, int defaultSeed)
        {
            int seed = EnvInt("SM_VERIFY_SEED", defaultSeed);
            int steps = EnvInt("SM_VERIFY_STEPS", 3000);
            string tag = "[duplicates seed " + seed + ", " + kind + "]";
            Console.Error.WriteLine("VERIFY DUPLICATES seed=" + seed + " db=" + kind + " steps=" + steps);
            TestContext.Out.WriteLine("VERIFY DUPLICATES seed=" + seed + " db=" + kind + " steps=" + steps);
            VerifyDistNonceCountDatabase counter = null;
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = kind, WrapDb = raw => counter = new VerifyDistNonceCountDatabase(raw) }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                const int Chars = 4;
                var tokens = new LinkToken[Chars];
                for (int i = 0; i < Chars; i++)
                {
                    AccountRecord acct = rig.NewAccount();
                    CharacterRecord hero = rig.NewCharacter(acct);
                    tokens[i] = TestNode.TokenOf(rig.Enter(a, acct, hero, i + 1));
                }
                var rng = new Random(seed);
                var sent = new List<KeyValuePair<ulong, RpcBody>>();
                var issued = new HashSet<string>();
                int nonceSeq = 0;
                ulong heartbeat = 0;
                int reconnects = 0, duplicates = 0, resolves = 0, hostileAcks = 0, cuts = 0;
                for (int step = 0; step < steps; step++)
                {
                    if (!a.IsConnected)
                    {
                        ConnectResult c = a.Connect();
                        if (!c.Connected)
                        {
                            Thread.Sleep(5);
                            continue;
                        }
                        heartbeat = 0;
                        reconnects++;
                    }
                    double x = rng.NextDouble();
                    if (x < 0.55 || sent.Count == 0)
                    {
                        string nonce = "u" + (nonceSeq++);
                        issued.Add(nonce);
                        RpcBody body = new RpcSave(tokens[rng.Next(Chars)], 1, Seed.Set("profile", "{\"n\":" + nonceSeq + "}", nonce));
                        ulong id = a.Request(body, 5000);
                        sent.Add(new KeyValuePair<ulong, RpcBody>(id, body));
                    }
                    else if (x < 0.72)
                    {
                        // the very same request again (a duplicate, or a replay of one that was long answered, acknowledged or forgotten)
                        KeyValuePair<ulong, RpcBody> old = sent[rng.Next(sent.Count)];
                        a.Request(old.Value, 5000, old.Key);
                        duplicates++;
                    }
                    else if (x < 0.78)
                    {
                        a.Resolve(sent[rng.Next(sent.Count)].Key, RpcOp.Save);
                        resolves++;
                    }
                    else if (x < 0.84)
                    {
                        // an acknowledgement that may be far above what the node has settled (hostile or broken)
                        ulong up = (ulong)rng.Next(0, (int)Math.Min(int.MaxValue, (long)a.NextRequestId + 2));
                        a.SendHeartbeat(++heartbeat, up);
                        hostileAcks++;
                    }
                    else if (x < 0.90)
                    {
                        a.CloseAfterSends(rng.Next(1, 6));
                        cuts++;
                    }
                    else if (x < 0.93)
                    {
                        a.Disconnect();
                    }
                    else
                    {
                        Thread.Sleep(rng.Next(0, 3));
                    }
                }
                if (!a.IsConnected)
                    Assert.IsTrue(a.Connect().Connected, tag + " could not reconnect at the end");
                // let everything that was queued run
                long end = Environment.TickCount64 + 30_000;
                int quiet = 0;
                int lastTotal = -1;
                while (Environment.TickCount64 < end && quiet < 8)
                {
                    int total = counter.Seen.Values.Sum();
                    quiet = total == lastTotal && rig.Core.Database.QueueDepth == 0 ? quiet + 1 : 0;
                    lastTotal = total;
                    Thread.Sleep(50);
                }
                var twice = counter.Seen.Where(kv => kv.Value > 1).Select(kv => kv.Key + " x" + kv.Value).ToList();
                Assert.IsEmpty(twice, tag + " INV-9: requests that reached the provider more than once: " + string.Join(", ", twice.Take(8)));
                Assert.IsTrue(counter.Seen.Keys.All(n => issued.Contains(n)), tag + " the provider saw a nonce nobody sent");
                Assert.AreEqual(0, rig.Core.Database.Stats.Faults, tag + " the database service logged internal faults");
                Assert.IsFalse(rig.Log.Contains("worker_fault") || rig.Log.Contains("op_fault"), tag + " the hub logged a fault: " + string.Join("\n", rig.Log.Lines.Where(l => l.Contains("_fault")).Take(3)));
                string summary = "VERIFY DUPLICATES " + tag + ": " + issued.Count + " distinct requests, " + duplicates + " duplicates/replays, " + resolves + " resolves, " + hostileAcks + " acks, " + cuts + " cuts armed, " + reconnects + " reconnects, " + counter.Seen.Values.Sum() + " provider calls (4-core shared container, .NET 8 JIT)";
                Console.Error.WriteLine(summary);
                TestContext.Out.WriteLine(summary);
            }
        }
    }

    // ====================================================================================================================================================
    // A node that restarts (a new incarnation) while its old link still has a write running; two nodes racing for one character.
    // ====================================================================================================================================================
    [TestFixture]
    public class VerifyDistIdentityTests
    {
        [Test]
        public void Verify_ARunningWriteOfAReplacedProcess_IsFenced_AndItsAnswerNeverReachesTheNewProcess()
        {
            VerifyDistLaneProbeDatabase probe = null;
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile, RequireProvenDeath = false, WrapDb = raw => probe = new VerifyDistLaneProbeDatabase(raw) }))
            {
                TestNode old = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(old, acct, hero);
                LinkToken token = TestNode.TokenOf(g);
                long version = g.Character.Version;
                // a few requests so that the old process' ids are not tiny
                for (int i = 0; i < 3; i++)
                    Assert.AreEqual(DbStatus.Ok, old.Call(new RpcRenewLease(token)).Status);
                var gate = new ManualResetEventSlim(false);
                probe.BlockNextSave(hero.Id, gate);
                ulong stuckId = old.Request(new RpcSave(token, version, Seed.Set("profile", "{\"old\":1}")), 5000);
                Assert.IsTrue(probe.Blocked.Wait(5000), "the old process' write is running inside the database");

                // the node process is restarted: a new incarnation claims generation 0 (the dead one's death is declared by the operator's setting) while the old link is still open
                TestNode fresh = rig.Node("city-1");
                ConnectResult c = fresh.Connect();
                Assert.IsTrue(c.Connected, c.Outcome + " " + c.Detail);
                Assert.Greater(c.Welcome.Generation, (ulong)g.Token.Host.Generation, "a new process gets a new generation");
                Assert.IsFalse(c.Welcome.Resumed);
                Assert.IsTrue(old.WaitClosed(5000), "the old link was superseded (closed by the hub before the new link was served)");
                rig.WaitGate("city-1");

                // the new process uses small request ids again: the old process' answer must never be taken for one of ITS answers
                var ids = new List<ulong>();
                for (int i = 0; i < 6; i++)
                    ids.Add(fresh.Request(new RpcGetCharacterHeader(hero.Id), 5000));
                gate.Set(); // the old write finishes in the database now
                foreach (ulong id in ids)
                    Assert.IsNotNull(fresh.WaitResponse(id, 5000), "the new process' request " + id + " was answered");
                Thread.Sleep(500);
                foreach (ulong id in ids)
                    Assert.AreEqual(1, fresh.ResponsesFor(id).Count, "request " + id + " of the NEW process got a second answer: the answer of the old process' request " + stuckId + " crossed the incarnations");

                // and the old write did not land: its generation was void when it reached the database
                CharacterRecord row = rig.RawDb.GetCharacter(hero.Id);
                Assert.AreEqual(version, row.Version, "INV-6: a replaced process can never commit (the stale write landed)");
            }
        }

        [Test]
        public void Verify_TwoNodesRacingForOneCharacter_AtMostOneEverHoldsIt()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                TestNode b = rig.ConnectedNode("city-2");
                int bothWon = 0, noneWon = 0, aWon = 0, bWon = 0;
                for (int round = 0; round < 40; round++)
                {
                    AccountRecord acct = rig.NewAccount();
                    CharacterRecord hero = rig.NewCharacter(acct);
                    // the front issues a grant for each node's connection (the newer replaces the older: one grant per character)
                    long ka = round * 2 + 1, kb = round * 2 + 2;
                    rig.Grant(a, ka, acct, hero);
                    var barrier = new Barrier(2);
                    LinkResponse ra = null, rb = null;
                    Exception failure = null;
                    var tb = new Thread(() =>
                    {
                        try
                        {
                            rig.Grant(b, kb, acct, hero);
                        }
                        catch (Exception e)
                        {
                            failure = e;
                        }
                        try
                        {
                            barrier.SignalAndWait(10_000);
                            rb = b.Call(new RpcAcquireLease(hero.Id, RealmIds.City));
                        }
                        catch (Exception e)
                        {
                            failure = failure ?? e;
                        }
                    }) { IsBackground = true };
                    tb.Start();
                    barrier.SignalAndWait(10_000);
                    ra = a.Call(new RpcAcquireLease(hero.Id, RealmIds.City));
                    Assert.IsTrue(tb.Join(20_000), "round " + round + ": the other node's thread is stuck");
                    Assert.IsNull(failure, "round " + round + ": " + failure);
                    bool wa = ra != null && ra.Outcome == RpcOutcome.Executed && ra.Status == DbStatus.Ok;
                    bool wb = rb != null && rb.Outcome == RpcOutcome.Executed && rb.Status == DbStatus.Ok;
                    if (wa && wb)
                        bothWon++;
                    else if (!wa && !wb)
                        noneWon++;
                    else if (wa)
                        aWon++;
                    else
                        bWon++;
                    CharacterRecord row = rig.RawDb.GetCharacter(hero.Id);
                    if (wa)
                        Assert.AreEqual("city-1", row.Lease.Host.ServerId, "round " + round + ": a was told it holds the character");
                    if (wb)
                        Assert.AreEqual("city-2", row.Lease.Host.ServerId, "round " + round + ": b was told it holds the character");
                }
                TestContext.Out.WriteLine("race: a won " + aWon + ", b won " + bWon + ", nobody " + noneWon + ", both " + bothWon);
                Assert.AreEqual(0, bothWon, "INV-1: both nodes were handed the same character");
            }
        }
    }

    // ====================================================================================================================================================
    // The reserve / consume protocol of grants
    // ====================================================================================================================================================
    [TestFixture]
    public class VerifyDistGrantTests
    {
        [Test]
        public void Verify_AGrantRevokedWhileItsLeaseCallRuns_DoesNotLeaveTheNodeHoldingTheCharacter()
        {
            // GrantTable.Consume says: 'False when it was revoked meanwhile'. DatabaseService.AcquireLease ignores that answer: a grant that was revoked (the account's session ended, a newer grant replaced it) while its lease call was running
            // still pays for the lease, and the node is handed the character of a player nobody has a grant for any more.
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = RigDb.LocalFile, WrapDb = raw => new TestDatabase(raw) }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                rig.Grant(a, 1, acct, hero);
                var running = new ManualResetEventSlim(false);
                var gate = new ManualResetEventSlim(false);
                rig.TestDb.Hook = m =>
                {
                    if (m == "AcquireLease")
                    {
                        running.Set();
                        gate.Wait(10_000);
                    }
                };
                ulong id = a.Request(new RpcAcquireLease(hero.Id, RealmIds.City), 8000);
                Assert.IsTrue(running.Wait(5000), "the lease call is running: the grant is reserved");
                Assert.AreEqual(1, rig.Core.Grants.RevokeAccount(acct.Id), "the account's session ends while the call runs");
                gate.Set();
                LinkResponse r = a.WaitResponse(id, 8000);
                Assert.IsNotNull(r);
                CharacterRecord row = rig.RawDb.GetCharacter(hero.Id);
                bool holds = row.Lease != null && row.Lease.Host.ServerId == "city-1" && row.Lease.State == LeaseState.Active;
                Assert.IsFalse(r.Outcome == RpcOutcome.Executed && r.Status == DbStatus.Ok && holds,
                    "a grant revoked while its lease call ran still produced a lease: the node holds the character (" + TestNode.Describe(r) + ") although the hub no longer has a grant for it (GrantTable.Consume returned false and DatabaseService.AcquireLease ignored it)");
            }
        }
    }
}
