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
    /// ADVERSARIAL VERIFICATION of the hub core, round 2, part 5: what a compromised node does with its LINKS (real sockets, real secure channel, real transport): a number it makes the hub put into the Welcome of its own next link, two links of one node id that
    /// supersede each other as fast as they can. A test that FAILS is a finding. Names start with Verify_. Every number printed comes from the run that printed it (4-core shared container, .NET 8 JIT, hub and nodes in one process, loopback).
    /// </summary>
    [TestFixture]
    public class VerifyHostileNodeLinkTests
    {
        /// <summary>
        /// A node that sends a request with id 2^64-1 and then acknowledges it (a heartbeat) makes the hub's ledger floor 2^64-1; the Welcome of its NEXT link announces "executed up to" that number, which the transport cannot send (it must fit a signed 64-bit integer).
        /// Whatever happens to the node (it has locked itself out), the HUB must stay whole: no fault, nobody else disturbed, no half-registered link left behind, and another node can still connect. Then the one thing the hub could do better: it should never put
        /// into a Welcome a number the transport refuses (the node's own reconnect works).
        /// </summary>
        [Test]
        public void Verify_AnAcknowledgedHugeRequestId_OverRealSockets_LeavesTheHubWhole_AndTheNodeAbleToReconnect()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode rogue = rig.ConnectedNode("rogue-1");
                TestNode neighbour = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord ch = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(neighbour, acct, ch);
                ulong id = rogue.Request(new RpcReport(ReportKind.Info, "", "jump"), 5000, ulong.MaxValue);
                Assert.IsNotNull(rogue.WaitResponse(id), "the request with the largest id was not answered");
                rogue.SendHeartbeat(1, ulong.MaxValue);
                Assert.IsTrue(Wait.Until(() => rig.Session("rogue-1") != null && rig.Session("rogue-1").Ledger.Floor == ulong.MaxValue, 5000), "the acknowledgement did not reach the ledger");
                rogue.Disconnect();
                Assert.IsTrue(Wait.Until(() => rig.Session("rogue-1") == null, 5000), "the hub kept the closed session");
                ConnectResult again = null;
                for (int i = 0; i < 3; i++)
                    again = rogue.Connect(rogue.Generation, sendReport: false);
                // ---- the hub, whatever happened to the rogue
                Assert.IsNotNull(neighbour.Call(new RpcRenewLease(TestNode.TokenOf(g))), "the neighbour is no longer served");
                TestNode third = rig.Node("city-2");
                Assert.IsTrue(third.Connect().Connected, "another node could not connect after the rogue's reconnect attempts: " + third.LastConnect.Outcome);
                foreach (string kindName in new[] { "op_fault", "worker_fault", "system_fault", "housekeeping_fault", "listener_fault", "encode_failed" })
                    Assert.AreEqual(0, rig.Metrics.Counter_("sm_hub_alarms_total{kind=\"" + kindName + "\"}"), "alarm " + kindName);
                Assert.AreEqual(2 + (rogue.IsConnected ? 1 : 0), rig.Core.Registry.OpenSessionCount, "sessions the hub holds (the neighbour, the third node" + (rogue.IsConnected ? ", the rogue" : "") + "): a half-registered link was left behind");
                // ---- the rogue
                Assert.IsTrue(again != null && again.Connected, "the node's own reconnect after acknowledging the largest id failed (" + (again == null ? "?" : again.Outcome + " " + again.Detail) + "): the hub put a number into the Welcome that the transport refuses");
            }
        }

        /// <summary>
        /// A connect flood from an address the allow-list does NOT contain (a hostile host on the network, no secret, no key): every connection is refused at accept, before anything is read. The hub's single accept thread has to take every one of them, so the flood
        /// is measured against what matters: an honest node, whose address IS allowed, must still connect, at about its usual speed, while eight threads open and close sockets as fast as they can. (The loopback address 127.0.0.2 is the stranger, 127.0.0.1 the node.)
        /// </summary>
        [Test]
        public void Verify_AConnectFloodFromAnAddressTheAllowListRefuses_DoesNotKeepAnHonestNodeOut()
        {
            const string allow =
                "node city-1 role=city serial=1 cidr=127.0.0.1/32 advertise=127.0.0.1:7001 kid=k1\n" +
                "node city-2 role=city serial=2 cidr=127.0.0.1/32 advertise=127.0.0.1:7002 kid=k1\n";
            using (HubRig rig = HubRig.Start(new HubRigOptions { Allow = allow }))
            {
                var stop = new ManualResetEventSlim(false);
                long attempts = 0, closedByHub = 0;
                var threads = new List<Thread>();
                for (int t = 0; t < 8; t++)
                {
                    var th = new Thread(() =>
                    {
                        while (!stop.IsSet)
                        {
                            try
                            {
                                var s = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
                                s.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Parse("127.0.0.2"), 0));
                                s.Connect(System.Net.IPAddress.Loopback, rig.Port);
                                Interlocked.Increment(ref attempts);
                                try
                                {
                                    s.Send(new byte[] { 0, 0, 0, 86 });
                                    if (s.Poll(2000, System.Net.Sockets.SelectMode.SelectRead))
                                        Interlocked.Increment(ref closedByHub);
                                }
                                catch (Exception)
                                {
                                    Interlocked.Increment(ref closedByHub);
                                }
                                s.Close();
                            }
                            catch (Exception)
                            {
                            }
                        }
                    }) { IsBackground = true };
                    threads.Add(th);
                    th.Start();
                }
                try
                {
                    Thread.Sleep(1000);
                    var floodClock = Stopwatch.StartNew();
                    var times = new List<long>();
                    var sw = new Stopwatch();
                    var honestNodes = new[] { rig.Node("city-1"), rig.Node("city-2") }; // the same two processes flap their links (a new process would be told to wait for the old one's death)
                    for (int i = 0; i < 10; i++)
                    {
                        TestNode honest = honestNodes[i % 2];
                        sw.Restart();
                        ConnectResult r = honest.Connect();
                        times.Add(sw.ElapsedMilliseconds);
                        Assert.IsTrue(r.Connected, "an honest node could not connect during the flood (attempt " + i + "): " + r.Outcome + " " + r.Detail);
                        honest.Disconnect();
                    }
                    times.Sort();
                    TestContext.Out.WriteLine("MEASURE connect flood from a refused address: " + Interlocked.Read(ref attempts) + " connections in " + (1000 + floodClock.ElapsedMilliseconds) + " ms from eight threads (" + Interlocked.Read(ref closedByHub) + " seen closed by the hub), the honest node connected 10 times: median " + times[times.Count / 2] + " ms, worst " + times[times.Count - 1] + " ms (4-core shared container, .NET 8 JIT)");
                    Assert.Less(times[times.Count - 1], 2000, "an honest node needed " + times[times.Count - 1] + " ms to connect during a flood from a refused address (PLACEHOLDER bound 2000 ms)");
                    Assert.IsTrue(Wait.Until(() => rig.Core.Registry.OpenSessionCount == 0, 5000), "sessions left behind: " + rig.Core.Registry.OpenSessionCount);
                }
                finally
                {
                    stop.Set();
                    foreach (Thread th in threads)
                        th.Join(5000);
                }
            }
        }

        /// <summary>
        /// Two links of ONE node id (the compromised process holds both: same incarnation, same generation) supersede each other as fast as the transport allows: every flip closes the other link, discards what it had queued and revokes its grants. That is the node harming
        /// itself; it must cost the OTHER nodes nothing measurable: the neighbour keeps saving, with latencies close to its own, and its link stays up.
        /// </summary>
        [Test]
        public void Verify_TwoLinksOfOneNodeSupersedingEachOther_CannotDelayAnotherNode()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode good = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord ch = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(good, acct, ch);
                LinkToken token = TestNode.TokenOf(g);
                long version = g.Character.Version;
                string incarnation = NodeIds.NewIncarnationId();
                TestNode a = rig.Node("rogue-1", incarnation: incarnation);
                TestNode b = rig.Node("rogue-1", incarnation: incarnation);
                Assert.IsTrue(a.Connect().Connected, "the first link of the rogue could not connect");
                b.Generation = a.Generation;
                long flips = 0, failed = 0;
                var stop = new ManualResetEventSlim(false);
                var war = new Thread(() =>
                {
                    TestNode cur = b, other = a;
                    while (!stop.IsSet)
                    {
                        try
                        {
                            ConnectResult r = cur.Connect(cur.Generation, sendReport: false);
                            if (r.Connected)
                                Interlocked.Increment(ref flips);
                            else
                                Interlocked.Increment(ref failed);
                        }
                        catch (Exception)
                        {
                            Interlocked.Increment(ref failed);
                        }
                        TestNode t = cur;
                        cur = other;
                        other = t;
                    }
                }) { IsBackground = true };
                var latencies = new List<long>();
                var sw = new Stopwatch();
                war.Start();
                var clock = Stopwatch.StartNew();
                int saves = 0;
                try
                {
                    while (clock.ElapsedMilliseconds < 5000)
                    {
                        sw.Restart();
                        LinkResponse r = good.Call(new RpcSave(token, version, Seed.Set("profile", "{\"n\":" + saves + "}")), 30_000, 30_000);
                        Assert.IsNotNull(r, "the neighbour got no answer while two links of one node superseded each other");
                        Assert.AreEqual(DbStatus.Ok, r.Status, "the neighbour's save " + saves + ": " + TestNode.Describe(r));
                        version = ((RpcSaveResult)r.Body).Version;
                        latencies.Add(sw.ElapsedMilliseconds);
                        saves++;
                        Thread.Sleep(5);
                    }
                }
                finally
                {
                    stop.Set();
                    war.Join(15_000);
                }
                latencies.Sort();
                long p50 = latencies[latencies.Count / 2], p99 = latencies[Math.Min(latencies.Count - 1, latencies.Count * 99 / 100)], worst = latencies[latencies.Count - 1];
                TestContext.Out.WriteLine("MEASURE two links of one node id superseded each other " + flips + " times in " + clock.ElapsedMilliseconds + " ms (" + (flips * 1000 / Math.Max(1, clock.ElapsedMilliseconds)) + " a second, " + failed + " attempts refused); the neighbour saved " + saves + " times: p50 " + p50 + " ms, p99 " + p99 + " ms, worst " + worst + " ms; its link " + (good.IsConnected ? "stayed up" : "was cut") + " (4-core shared container, .NET 8 JIT)");
                Assert.IsTrue(good.IsConnected, "the neighbour's link was cut by the rogue's supersede war");
                Assert.Less(worst, 2000, "the neighbour waited " + worst + " ms for one save while two links of one node superseded each other (PLACEHOLDER bound 2000 ms)");
                Assert.AreEqual(version, rig.RawDb.GetCharacter(ch.Id).Version, "the neighbour's saves did not all land exactly once");
            }
        }
    }
}
