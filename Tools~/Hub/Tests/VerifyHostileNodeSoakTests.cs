using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION, round 2: the long, heavy tests of a COMPROMISED NODE with a valid secret on REAL providers over REAL sockets: what one node can do to the database, to the hub's memory and to its neighbours. Every number printed comes from the run
    /// that printed it (4-core shared container, .NET 8 JIT, tests and hub in one process, loopback). Names start with Verify_.
    /// </summary>
    [TestFixture(RigDb.LocalFile)]
    [TestFixture(RigDb.Sqlite)]
    [TestFixture(RigDb.Postgres)]
    public class VerifyHostileNodeSoakTests
    {
        private readonly RigDb kind;

        public VerifyHostileNodeSoakTests(RigDb kind)
        {
            this.kind = kind;
        }

        private HubRig Start(Action<HubRigOptions> tune = null)
        {
            var o = new HubRigOptions { Db = kind };
            tune?.Invoke(o);
            return HubRig.Start(o);
        }

        private static readonly string[] GameSections = { "card", "profile", "progression", "vitals", "inventory", "wallet", "location", "knowledge", "injuries", "runes" };

        private static string Noise(Random rng, int chars)
        {
            // incompressible printable text: what a node that wants to bloat storage sends
            var bytes = new byte[chars * 3 / 4 + 3];
            rng.NextBytes(bytes);
            string s = Convert.ToBase64String(bytes);
            return s.Substring(0, Math.Min(chars, s.Length));
        }

        private static long DataBytes(HubRig rig) => rig.DataFileContents().Sum(b => (long)b.Length);

        // ====================================================================== no write budget
        /// <summary>
        /// MANY TINY SAVES: a node that holds one character and pipelines saves (each expects the version the previous one makes, so the lane runs them in order and every one commits) is limited by nothing but the database. There is no per-node or per-character write budget:
        /// spec DESIGN2 3.9 asks the hub to stop "many tiny saves exhausting the DB", and the only things the hub has are the section caps, the per-link queue and a fair queue (which shares calls, not bytes). A compromised node can occupy the whole write path.
        /// PLACEHOLDER bound 200 saves a second for one character of one node (an honest autosave is one every few seconds).
        /// </summary>
        [Test]
        public void Verify_OneNode_CannotDriveTheWritePathAtFullSpeed_ForOneCharacter()
        {
            using (HubRig rig = Start())
            {
                TestNode node = rig.ConnectedNode("rogue-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord ch = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(node, acct, ch);
                LinkToken token = TestNode.TokenOf(g);
                long version = g.Character.Version;
                long ok = 0, answered = 0, other = 0;
                node.Record = false;
                node.Tap = m =>
                {
                    if (m is LinkResponse r)
                    {
                        if (r.Outcome == RpcOutcome.Executed && r.Status == DbStatus.Ok)
                            Interlocked.Increment(ref ok);
                        else
                            Interlocked.Increment(ref other);
                        Interlocked.Increment(ref answered);
                    }
                };
                long sent = 0;
                long bytes0 = DataBytes(rig);
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 3000)
                {
                    if (sent - Interlocked.Read(ref answered) >= 200)
                    {
                        Thread.Sleep(1);
                        continue;
                    }
                    node.Request(new RpcSave(token, version + sent, Seed.Set("profile", "{\"i\":" + sent + "}")), 30_000, null, node.NextRequestId > 250 ? node.NextRequestId - 250 : 0);
                    sent++;
                }
                Assert.IsTrue(Wait.Until(() => Interlocked.Read(ref answered) >= sent, 30_000), "the hub did not answer everything");
                double seconds = clock.ElapsedMilliseconds / 1000.0;
                long committed = Interlocked.Read(ref ok);
                long grew = DataBytes(rig) - bytes0;
                TestContext.Out.WriteLine("MEASURE " + kind + ": one hostile node, one character, tiny pipelined saves: " + committed + " committed in " + seconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s = " + (long)(committed / seconds) + " saves/s (answers that were not Ok: " + Interlocked.Read(ref other) + "); data files grew by " + grew / 1024 + " KiB (4-core shared container, .NET 8 JIT)");
                Assert.AreEqual(version + committed, rig.RawDb.GetCharacter(ch.Id).Version, "every committed save counted once");
                Assert.LessOrEqual(committed / seconds, 200, "one node committed " + (long)(committed / seconds) + " saves a second for ONE character: there is no write budget (PLACEHOLDER bound 200/s)");
            }
        }

        /// <summary>The bulky variant, measured: 256 KiB sections of incompressible text, two per save (the cap), for a few seconds: how much one node makes the database write, and how much the data files grow (history rows are written every 20th save).</summary>
        [Test]
        public void Verify_OneNode_BigIncompressibleSaves_MeasuredWriteVolume()
        {
            using (HubRig rig = Start())
            {
                TestNode node = rig.ConnectedNode("rogue-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord ch = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(node, acct, ch);
                LinkToken token = TestNode.TokenOf(g);
                long version = g.Character.Version;
                long ok = 0, answered = 0;
                node.Record = false;
                node.Tap = m =>
                {
                    if (m is LinkResponse r)
                    {
                        if (r.Outcome == RpcOutcome.Executed && r.Status == DbStatus.Ok)
                            Interlocked.Increment(ref ok);
                        Interlocked.Increment(ref answered);
                    }
                };
                var rng = new Random(5);
                string[] payloads = { Noise(rng, 262_000), Noise(rng, 262_000), Noise(rng, 262_000), Noise(rng, 262_000) };
                long bytes0 = DataBytes(rig);
                long sent = 0;
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 4000)
                {
                    if (sent - Interlocked.Read(ref answered) >= 16)
                    {
                        Thread.Sleep(1);
                        continue;
                    }
                    var set = SaveSet.Of(Seed.Nonce(), new Dictionary<string, string> { { "inventory", payloads[sent % 4] }, { "wallet", payloads[(sent + 1) % 4] } });
                    node.Request(new RpcSave(token, version + sent, set), 30_000, null, node.NextRequestId > 20 ? node.NextRequestId - 20 : 0);
                    sent++;
                }
                Assert.IsTrue(Wait.Until(() => Interlocked.Read(ref answered) >= sent, 60_000), "the hub did not answer everything");
                double seconds = clock.ElapsedMilliseconds / 1000.0;
                long committed = Interlocked.Read(ref ok);
                long grew = DataBytes(rig) - bytes0;
                TestContext.Out.WriteLine("MEASURE " + kind + ": one hostile node, 2 x 256 KiB incompressible sections per save: " + committed + " saves in " + seconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s = " + (long)(committed * 512.0 / seconds / 1024) + " MiB/s of save payload; data files grew by " + grew / (1024 * 1024) + " MiB (history rows keep the newest 64 per character) (4-core shared container, .NET 8 JIT)");
                Assert.AreEqual(version + committed, rig.RawDb.GetCharacter(ch.Id).Version);
            }
        }

        // ====================================================================== amplification, from the neighbour's seat
        /// <summary>
        /// One node holds a ~2 MiB character and asks again and again for the lease it already holds (new id each time): the hub reads the whole character from the database, copies, encodes, seals and sends it each time. A neighbour does serial saves meanwhile. The
        /// numbers say how much damage ONE compromised link does to everybody else by amplification alone (the bound is generous: a neighbour must never wait seconds).
        /// </summary>
        [Test]
        public void Verify_AmplificationFromOneNode_DoesNotStarveANeighbour()
        {
            using (HubRig rig = Start())
            {
                TestNode good = rig.ConnectedNode("city-1");
                AccountRecord ga = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(ga);
                LinkGrant gg = rig.Enter(good, ga, hero);
                LinkToken gt = TestNode.TokenOf(gg);
                long version = gg.Character.Version;

                TestNode bad = rig.ConnectedNode("rogue-1");
                AccountRecord ba = rig.NewAccount();
                CharacterRecord big = rig.NewCharacter(ba);
                LinkGrant bg = rig.Enter(bad, ba, big, 5);
                long bv = bg.Character.Version;
                var rng = new Random(9);
                for (int k = 0; k < 4; k++)
                {
                    var set = SaveSet.Of(Seed.Nonce(), new Dictionary<string, string> { { GameSections[2 * k], Noise(rng, 262_000) }, { GameSections[2 * k + 1], Noise(rng, 262_000) } });
                    LinkResponse r = bad.Call(new RpcSave(TestNode.TokenOf(bg), bv, set), 5000, 30_000);
                    Assert.AreEqual(DbStatus.Ok, r.Status, TestNode.Describe(r));
                    bv = ((RpcSaveResult)r.Body).Version;
                }

                long Measure(int saves, out long worstMs)
                {
                    var lat = new List<long>();
                    var sw = new Stopwatch();
                    worstMs = 0;
                    for (int i = 0; i < saves; i++)
                    {
                        sw.Restart();
                        LinkResponse r = good.Call(new RpcSave(gt, version, Seed.Set("profile", "{\"i\":" + i + "}")), 30_000, 30_000);
                        Assert.IsNotNull(r, "the neighbour got no answer");
                        Assert.AreEqual(DbStatus.Ok, r.Status, TestNode.Describe(r));
                        version = ((RpcSaveResult)r.Body).Version;
                        lat.Add(sw.ElapsedMilliseconds);
                    }
                    lat.Sort();
                    worstMs = lat[lat.Count - 1];
                    return lat[lat.Count / 2];
                }

                long medianBase = Measure(60, out long worstBase);
                bad.Record = false;
                long served = 0;
                bad.Tap = m => { if (m is LinkResponse r && r.Outcome == RpcOutcome.Executed) Interlocked.Increment(ref served); };
                var stop = new ManualResetEventSlim(false);
                long sentBad = 0;
                var flood = new Thread(() =>
                {
                    try
                    {
                        while (!stop.IsSet)
                        {
                            if (sentBad - Interlocked.Read(ref served) >= 48)
                            {
                                Thread.Sleep(1);
                                continue;
                            }
                            ulong ack = bad.NextRequestId > 60 ? bad.NextRequestId - 60 : 0;
                            bad.Request(new RpcAcquireLease(big.Id, RealmIds.City), 30_000, null, ack);
                            sentBad++;
                        }
                    }
                    catch (Exception)
                    {
                    }
                }) { IsBackground = true };
                var cpu = Process.GetCurrentProcess();
                TimeSpan cpu0 = cpu.TotalProcessorTime;
                var wall = Stopwatch.StartNew();
                flood.Start();
                Thread.Sleep(300);
                long medianAttack = Measure(120, out long worstAttack);
                stop.Set();
                flood.Join(10_000);
                wall.Stop();
                cpu.Refresh();
                double cpuSeconds = (cpu.TotalProcessorTime - cpu0).TotalSeconds;
                TestContext.Out.WriteLine("MEASURE " + kind + ": neighbour's save latency: median " + medianBase + " ms / worst " + worstBase + " ms alone; median " + medianAttack + " ms / worst " + worstAttack + " ms while another node amplified (" + Interlocked.Read(ref served) + " full ~2 MiB characters served = " + Interlocked.Read(ref served) * 2 + " MiB in " + wall.ElapsedMilliseconds + " ms; process CPU " + cpuSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s over " + (wall.ElapsedMilliseconds / 1000.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s wall, hub and test client in one process) (4-core shared container, .NET 8 JIT)");
                Assert.Less(worstAttack, 3000, "a neighbour's save waited " + worstAttack + " ms while another node amplified requests");
                Assert.AreEqual(version, rig.RawDb.GetCharacter(hero.Id).Version, "the neighbour's saves all landed once");
            }
        }

        // ====================================================================== memory under a sustained mixed attack
        private sealed class Victim
        {
            public string CharacterId;
            public LinkToken Token;
            public long Epoch, Version;
            public string Profile;
        }

        /// <summary>
        /// THE MEMORY TEST. For about 60 s of real time (the hub's clock runs 10 times faster, so that is about 10 minutes of hub time: ledgers age out, grants expire, buckets refill) three compromised nodes and a flood of raw sockets do everything they can at the same time:
        /// big incompressible saves, forged operations against another node's character, resolve floods, report and heartbeat floods, client-plane churn (opens, frames, closes, violations, enter results for connections that never opened), run notices for runs nobody hosts, link
        /// flaps, and unauthenticated garbage connections. An honest neighbour keeps saving its own character. Afterwards: the retained managed heap is within a bound of what it was before, every hub table is empty again, the metric series are few, the log is bounded, no canary secret
        /// appears anywhere, the victim character is untouched, the neighbour lost nothing, and the database is consistent.
        /// </summary>
        [Test]
        public void Verify_HubMemoryAndTables_StayBounded_UnderASustainedMixedAttack()
        {
            using (HubRig rig = Start(o =>
            {
                o.VirtualTime = true;
                o.Services = new HubServices { Clients = new SilentClientPlane() }; // the core alone: no recorder that would itself grow with the attack (the default plane kicks every connection the hub is told about, and the core now forgets a connection the hub ended)
            }))
            {
                var rng0 = new Random(1234);
                // ---- the cast
                TestNode good = rig.ConnectedNode("city-1");
                AccountRecord ga = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(ga);
                LinkGrant gg = rig.Enter(good, ga, hero);
                var goodToken = TestNode.TokenOf(gg);
                long goodVersion = gg.Character.Version;

                TestNode rogueA = rig.ConnectedNode("rogue-1");
                TestNode rogueB = rig.ConnectedNode("city-2");
                TestNode rogueD = rig.ConnectedNode("dungeon-1", NodeRole.Dungeon);
                AccountRecord ra = rig.NewAccount();
                CharacterRecord own = rig.NewCharacter(ra);
                LinkGrant og = rig.Enter(rogueA, ra, own, 5);
                LinkToken ownToken = TestNode.TokenOf(og);
                long ownVersion = og.Character.Version;

                // the victim: a character leased by an honest node (city-1) that the attackers know everything about
                AccountRecord va = rig.NewAccount();
                CharacterRecord prizeRec = rig.NewCharacter(va, "Prize");
                LinkGrant pg = rig.Enter(good, va, prizeRec, 6);
                var victim = new Victim { CharacterId = prizeRec.Id, Token = TestNode.TokenOf(pg), Epoch = pg.Character.Lease.Epoch, Version = pg.Character.Version };
                CharacterRecord victimBefore = rig.RawDb.GetCharacter(prizeRec.Id);
                victim.Profile = victimBefore.Section("profile");

                foreach (TestNode n in new[] { rogueA, rogueB, rogueD })
                {
                    n.Record = false;
                    n.Tap = m => { };
                }

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long heapBefore = GC.GetTotalMemory(true);
                long workingBefore = Process.GetCurrentProcess().WorkingSet64;
                long dataBefore = DataBytes(rig);

                // ---- hub time runs 10x faster than real time
                var stop = new ManualResetEventSlim(false);
                var threads = new List<Thread>();
                Thread Spawn(string name, Action body)
                {
                    var t = new Thread(() =>
                    {
                        try
                        {
                            body();
                        }
                        catch (Exception)
                        {
                            // a link that was cut under it, an attacker whose node was disconnected: allowed
                        }
                    }) { IsBackground = true, Name = name };
                    threads.Add(t);
                    t.Start();
                    return t;
                }

                Spawn("clock", () =>
                {
                    while (!stop.IsSet)
                    {
                        rig.Time.Advance(1000);
                        Thread.Sleep(100);
                    }
                });

                long answeredA = 0, sentA = 0, versionA = ownVersion, extraSent = 0, conflictAnswers = 0;
                rogueA.Tap = m =>
                {
                    if (m is LinkResponse r)
                    {
                        Interlocked.Increment(ref answeredA);
                        if (r.Outcome == RpcOutcome.Executed && r.Status == DbStatus.Ok && r.Body is RpcSaveResult sr)
                            Interlocked.Exchange(ref versionA, sr.Version);
                    }
                };
                rogueD.Tap = m =>
                {
                    if (m is LinkResponse)
                        Interlocked.Increment(ref conflictAnswers);
                };

                // 1: big incompressible saves to its own character, one at a time with the right version (every one commits: the database really writes)
                Spawn("big-saves", () =>
                {
                    var rng = new Random(11);
                    string[] noise = { Noise(rng, 262_000), Noise(rng, 262_000), Noise(rng, 262_000) };
                    while (!stop.IsSet)
                    {
                        var set = SaveSet.Of(Seed.Nonce(), new Dictionary<string, string> { { "inventory", noise[rng.Next(3)] }, { "wallet", noise[rng.Next(3)] } });
                        ulong ack = rogueA.NextRequestId > 40 ? rogueA.NextRequestId - 40 : 0;
                        ulong id = rogueA.Request(new RpcSave(ownToken, Interlocked.Read(ref versionA), set), 60_000, null, ack);
                        Interlocked.Increment(ref sentA);
                        long mine = Interlocked.Read(ref versionA);
                        long end = Environment.TickCount64 + 20_000;
                        while (!stop.IsSet && Environment.TickCount64 < end && Interlocked.Read(ref versionA) == mine)
                            Thread.Sleep(1);
                        GC.KeepAlive(id);
                    }
                });

                // 1b: the same size of message with a WRONG version, 16 in flight (decode, queue and a compare-and-swap that fails)
                Spawn("big-conflicts", () =>
                {
                    var rng = new Random(12);
                    string noise = Noise(rng, 262_000);
                    long sent = 0;
                    while (!stop.IsSet)
                    {
                        if (sent - Interlocked.Read(ref conflictAnswers) >= 16)
                        {
                            Thread.Sleep(1);
                            continue;
                        }
                        var set = SaveSet.Of(Seed.Nonce(), new Dictionary<string, string> { { "inventory", noise }, { "wallet", noise } });
                        ulong ack = rogueD.NextRequestId > 40 ? rogueD.NextRequestId - 40 : 0;
                        rogueD.Request(new RpcSave(new LinkToken(Ids.New(), "dungeon:abc", 1), 7, set), 60_000, null, ack);
                        sent++;
                    }
                });

                // 2: forged operations against the victim's character and invented ones (knowing its id, epoch, version, token), from city-2
                Spawn("forged", () =>
                {
                    var rng = new Random(22);
                    string[] realms = { "city", "dungeon:abc", "x" };
                    string[] dests = { "city-1", "city-2", "dungeon-1", "rogue-1", "city-9" };
                    while (!stop.IsSet)
                    {
                        string id = rng.Next(3) == 0 ? Ids.New() : victim.CharacterId;
                        long epoch = rng.Next(3) == 0 ? victim.Epoch + rng.Next(-1, 3) : victim.Epoch;
                        if (epoch < 1)
                            epoch = 1;
                        var token = new LinkToken(id, realms[rng.Next(realms.Length)], epoch);
                        long ver = rng.Next(4) == 0 ? long.MaxValue : Math.Max(0, victim.Version + rng.Next(-1, 2));
                        RpcBody body;
                        switch (rng.Next(9))
                        {
                            case 0: body = new RpcRenewLease(token); break;
                            case 1: body = new RpcSave(token, ver, Seed.Set("profile", "{\"x\":" + rng.Next() + "}")); break;
                            case 2: body = new RpcRelease(token, ver, Seed.Set("profile", "{}")); break;
                            case 3: body = new RpcBeginTransfer(token, ver, Seed.Set(), dests[rng.Next(dests.Length)], rng.Next(2) == 0 ? "" : "run:abc"); break;
                            case 4: body = new RpcAbortTransfer(token, Ids.New()); break;
                            case 5: body = new RpcAcceptTransfer(id, Ids.New()); break;
                            case 6: body = new RpcGetCharacterHeader(id); break;
                            case 7: body = new RpcAcquireLease(id, realms[rng.Next(realms.Length)]); break;
                            default: body = new RpcSaveMany(new[] { new LinkSaveItem(token, ver, Seed.Set()), new LinkSaveItem(new LinkToken(Ids.New(), "city", 1), 0, Seed.Set()) }); break;
                        }
                        ulong ack = rogueB.NextRequestId > 100 ? rogueB.NextRequestId - 100 : 0;
                        rogueB.Request(body, (uint)rng.Next(0, 3) * 20_000, null, ack);
                        if (rogueB.NextRequestId % 64 == 0)
                            Thread.Sleep(1);
                    }
                });

                // 3: resolve floods of every kind of id, and duplicates, from rogue-1
                Spawn("resolve", () =>
                {
                    var rng = new Random(33);
                    while (!stop.IsSet)
                    {
                        ulong id = rng.Next(4) == 0 ? (ulong)rng.Next(1, 1000) : (ulong)(rng.NextDouble() * long.MaxValue) + 1;
                        rogueA.Resolve(id == 0 ? 1 : id, (RpcOp)rng.Next(1, 12));
                        if (rng.Next(32) == 0)
                            Thread.Sleep(1);
                    }
                });

                // 4: reports and heartbeats from city-2
                Spawn("reports", () =>
                {
                    var rng = new Random(44);
                    ulong seq = 0;
                    while (!stop.IsSet)
                    {
                        rogueB.Request(new RpcReport((ReportKind)rng.Next(1, 6), rng.Next(3) == 0 ? victim.CharacterId : "", "evidence " + rng.Next()), 5000, null, rogueB.NextRequestId > 100 ? rogueB.NextRequestId - 100 : 0);
                        rogueB.SendHeartbeat(++seq, (ulong)rng.Next(0, 1000), new LinkLoad((uint)rng.Next(0, 1_000_000), 0, 5, 0));
                        if (rng.Next(16) == 0)
                            Thread.Sleep(1);
                    }
                });

                // 5: client-plane churn from rogue-1 (keys increase, messages about keys that never opened, frames of every size)
                Spawn("clients", () =>
                {
                    var rng = new Random(55);
                    long key = 1000; // above the keys the rig used for the grants (the hub closes a link that reuses a key)
                    while (!stop.IsSet)
                    {
                        switch (rng.Next(8))
                        {
                            case 0: case 1: rogueA.SendMessage(new LinkClientOpen(key++, "203.0.113." + rng.Next(1, 250))); break;
                            case 2: { var f = new byte[rng.Next(1, 8192)]; rng.NextBytes(f); rogueA.SendMessage(new LinkClientFrame(Math.Max(1, key - rng.Next(0, 5)), f)); break; }
                            case 3: rogueA.SendMessage(new LinkClientClosed(Math.Max(1, key - rng.Next(0, 50)))); break;
                            case 4: rogueA.SendMessage(new LinkClientViolation(Math.Max(1, key - rng.Next(0, 5)), "bad", (ushort)rng.Next(0, 10_000))); break;
                            case 5: rogueA.SendMessage(new LinkEnterResult(Math.Max(1, key - rng.Next(0, 5)), LinkEnterReason.Ok)); break;
                            case 6: rogueA.SendMessage(new LinkWorldLeft(rng.Next(1, 1_000_000))); break;
                            default: rogueA.SendMessage(new LinkClientOpen(key++, "198.51.100." + rng.Next(1, 250))); break;
                        }
                        if (rng.Next(32) == 0)
                            Thread.Sleep(1);
                    }
                });

                // 6: run notices for runs nobody hosts, from the dungeon node
                Spawn("runs", () =>
                {
                    var rng = new Random(66);
                    while (!stop.IsSet)
                    {
                        string run = "run:" + rng.Next(0, 100_000);
                        if (rng.Next(2) == 0)
                            rogueD.SendMessage(new LinkRunReady(run));
                        else
                            rogueD.SendMessage(new LinkRunEnded(run, (RunEndKind)rng.Next(1, 5)));
                        if (rng.Next(8) == 0)
                            Thread.Sleep(1);
                    }
                });

                // 7: link flaps of city-2 (the same process: same incarnation and generation)
                Spawn("flaps", () =>
                {
                    while (!stop.IsSet)
                    {
                        Thread.Sleep(250);
                        try
                        {
                            rogueB.Disconnect();
                            rogueB.Connect();
                        }
                        catch (Exception)
                        {
                        }
                    }
                });

                // 8: unauthenticated garbage connections
                Spawn("raw", () =>
                {
                    var rng = new Random(88);
                    while (!stop.IsSet)
                    {
                        try
                        {
                            using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
                            {
                                s.Connect(IPAddress.Loopback, rig.Port);
                                var junk = new byte[rng.Next(0, 300)];
                                rng.NextBytes(junk);
                                if (junk.Length > 0)
                                    s.Send(junk);
                                Thread.Sleep(rng.Next(0, 40));
                            }
                        }
                        catch (Exception)
                        {
                        }
                        Thread.Sleep(20);
                    }
                });

                // ---- the honest neighbour, and the measurements, on this thread
                var latencies = new List<long>();
                var sw = new Stopwatch();
                var clock = Stopwatch.StartNew();
                long peakWorking = workingBefore;
                var heapSamples = new List<string>();
                long lastSample = 0;
                int neighbourSaves = 0;
                int duration = 60_000;
                while (clock.ElapsedMilliseconds < duration)
                {
                    sw.Restart();
                    LinkResponse r = good.Call(new RpcSave(goodToken, goodVersion, Seed.Set("profile", "{\"n\":" + neighbourSaves + "}")), 60_000, 60_000);
                    long took = sw.ElapsedMilliseconds;
                    Assert.IsNotNull(r, "the honest neighbour got no answer while three compromised nodes attacked (save " + neighbourSaves + ")");
                    Assert.AreEqual(DbStatus.Ok, r.Status, "the neighbour's save " + neighbourSaves + ": " + TestNode.Describe(r) + "\n" + rig.Log.All());
                    goodVersion = ((RpcSaveResult)r.Body).Version;
                    neighbourSaves++;
                    latencies.Add(took);
                    if (neighbourSaves % 60 == 0)
                    {
                        LinkResponse renew = good.Call(new RpcRenewLease(victim.Token), 30_000, 30_000);
                        Assert.IsNotNull(renew, "the honest node's renewal of the victim's lease got no answer");
                        Assert.AreEqual(DbStatus.Ok, renew.Status, "renewing the victim's lease: " + TestNode.Describe(renew));
                    }
                    peakWorking = Math.Max(peakWorking, Process.GetCurrentProcess().WorkingSet64);
                    if (clock.ElapsedMilliseconds - lastSample >= 9000)
                    {
                        lastSample = clock.ElapsedMilliseconds;
                        long h = GC.GetTotalMemory(true);
                        heapSamples.Add((clock.ElapsedMilliseconds / 1000) + " s: heap " + h / (1024 * 1024) + " MiB, working set " + Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024) + " MiB, ledger entries " + rig.Core.Registry.LedgerEntryTotal() + ", queue " + rig.Core.Database.QueueDepth + ", grants " + rig.Core.Grants.Outstanding + ", sessions " + rig.Core.Registry.OpenSessionCount + ", log lines " + rig.Log.Lines.Count + ", metric series " + rig.Metrics.Names().Count);
                    }
                    Thread.Sleep(15);
                }
                stop.Set();
                foreach (Thread t in threads)
                    t.Join(15_000);
                long virtualSeconds = clock.ElapsedMilliseconds / 100; // 1000 virtual ms per 100 real ms

                // ---- let everything drain, age everything out
                foreach (TestNode n in new[] { rogueA, rogueB, rogueD })
                    n.Disconnect();
                Assert.IsTrue(Wait.Until(() => rig.Core.Database.QueueDepth == 0, 30_000), "work of the attackers is still queued: " + rig.Core.Database.QueueDepth);
                rig.Time.Advance(20 * 60 * 1000);
                rig.Core.RunHousekeepingOnce();
                Thread.Sleep(500);
                rig.Core.RunHousekeepingOnce();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long heapAfter = GC.GetTotalMemory(true);
                latencies.Sort();
                long p50 = latencies[latencies.Count / 2], p99 = latencies[Math.Min(latencies.Count - 1, latencies.Count * 99 / 100)], worst = latencies[latencies.Count - 1];
                int series = rig.Metrics.Names().Count;
                string report = "MEASURE " + kind + " soak: " + clock.ElapsedMilliseconds / 1000 + " s real = about " + virtualSeconds / 60 + " min of hub time, 3 compromised nodes + garbage sockets; retained heap " + heapBefore / (1024 * 1024) + " MiB before -> " + heapAfter / (1024 * 1024) + " MiB after (peak working set " + peakWorking / (1024 * 1024) + " MiB, was " + workingBefore / (1024 * 1024) + " MiB); data files grew by " + (DataBytes(rig) - dataBefore) / (1024 * 1024) + " MiB; neighbour: " + neighbourSaves + " saves, latency p50 " + p50 + " ms, p99 " + p99 + " ms, worst " + worst + " ms; big saves committed " + (Interlocked.Read(ref versionA) - ownVersion) + "; metric series " + series + "; log lines " + rig.Log.Lines.Count + "; samples: [" + string.Join(" | ", heapSamples) + "] (4-core shared container, .NET 8 JIT)";
                TestContext.Out.WriteLine(report);

                // ---- what must hold
                Assert.Less(heapAfter - heapBefore, 96L * 1024 * 1024, "the hub's retained heap grew by " + (heapAfter - heapBefore) / (1024 * 1024) + " MiB: " + report);
                // a request that was still RUNNING when the clock jumped finishes at the NEW time: it needs its own retention to pass, so time goes on until the last of them has aged out.
                // What never ages out (a request left queued or running for ever, an entry nobody finishes) is a leak, and stays.
                bool agedOut = Wait.Until(() =>
                {
                    rig.Time.Advance(5 * 60 * 1000);
                    rig.Core.RunHousekeepingOnce();
                    return rig.Core.Registry.LedgerEntryTotal() == 0;
                }, 20_000, 100);
                Assert.IsTrue(agedOut, "ledgers still hold " + rig.Core.Registry.LedgerEntryTotal() + " results after everything aged out (queue " + rig.Core.Database.QueueDepth + ", stats: submitted " + rig.Core.Database.Stats.Submitted + ", executed " + rig.Core.Database.Stats.Executed + ", discarded " + rig.Core.Database.Stats.Discarded + ", faults " + rig.Core.Database.Stats.Faults + ")");
                Assert.AreEqual(0, rig.Core.Grants.Outstanding, "grants are still outstanding");
                Assert.AreEqual(0, rig.Core.Database.QueueDepth);
                Assert.Less(series, 300, "the metric registry holds " + series + " series: label cardinality must be bounded:\n" + string.Join("\n", rig.Metrics.Names().Take(60)));
                Assert.Less(rig.Log.Lines.Count, 4000, "the hub wrote " + rig.Log.Lines.Count + " log lines: the limiter must bound a flood");
                Assert.Less(p99, 3000, "the neighbour's p99 save latency under attack: " + p99 + " ms");
                Assert.AreEqual(goodVersion, rig.RawDb.GetCharacter(hero.Id).Version, "the neighbour's saves did not all land exactly once");
                CharacterRecord victimAfter = rig.RawDb.GetCharacter(prizeRec.Id);
                Assert.AreEqual(victimBefore.Epoch, victimAfter.Epoch, "the victim's epoch moved");
                Assert.AreEqual(victimBefore.Lease.Host.ToString(), victimAfter.Lease.Host.ToString(), "the victim's lease host changed");
                Assert.AreEqual(victim.Profile, victimAfter.Section("profile"), "the victim's profile changed");
                Assert.AreEqual(victimBefore.Version, victimAfter.Version, "the victim's version moved: somebody wrote the victim's character");
                IntegrityReport integrity = rig.RawDb.CheckIntegrity();
                Assert.IsTrue(integrity.Ok, integrity.ToString());
                foreach (string kindName in new[] { "op_fault", "worker_fault", "system_fault", "housekeeping_fault", "listener_fault", "encode_failed" })
                    Assert.AreEqual(0, rig.Metrics.Counter_("sm_hub_alarms_total{kind=\"" + kindName + "\"}"), "alarm " + kindName);

                // ---- canaries: no secret anywhere an attacker (or an operator's log reader) could look
                string everything = rig.Log.All() + "\n" + rig.Metrics.Dump() + "\n" + rig.AuditText();
                foreach (string nodeId in new[] { "city-1", "city-2", "rogue-1", "dungeon-1" })
                {
                    NodeRole role = nodeId.StartsWith("dungeon", StringComparison.Ordinal) ? NodeRole.Dungeon : NodeRole.City;
                    uint serial = nodeId == "city-2" ? 2u : nodeId == "rogue-1" ? 3u : 1u;
                    byte[] secret = rig.Secrets.DeriveNodeSecret("k1", nodeId, role, serial);
                    Assert.IsFalse(everything.IndexOf(Hex.Encode(secret), StringComparison.OrdinalIgnoreCase) >= 0, "the node secret of " + nodeId + " is in the log, the metrics or the audit trail (hex)");
                    Assert.IsFalse(everything.IndexOf(Convert.ToBase64String(secret), StringComparison.Ordinal) >= 0, "the node secret of " + nodeId + " is in the log, the metrics or the audit trail (base64)");
                }
                byte[] clusterSecret = Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray();
                Assert.IsFalse(everything.IndexOf(Hex.Encode(clusterSecret), StringComparison.OrdinalIgnoreCase) >= 0, "the cluster secret is in the log");
            }
        }
    }

    /// <summary>A client plane that accepts every connection and keeps nothing: the soak test measures the core, not a recorder.</summary>
    internal sealed class SilentClientPlane : IClientPlane
    {
        public void ClientOpen(NodeSession node, long connKey, string claimedIp) { }

        public void ClientFrame(NodeSession node, long connKey, byte[] frame) { }

        public void ClientClosed(NodeSession node, long connKey) { }

        public void ClientViolation(NodeSession node, long connKey, string reason, double weight) { }

        public void EnterResult(NodeSession node, long connKey, LinkEnterReason reason) { }

        public void WorldLeft(NodeSession node, long connKey) { }

        public void LinkClosed(NodeSession node) { }
    }
}
