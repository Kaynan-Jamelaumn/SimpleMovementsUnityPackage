using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the hub core and the node library, round 2, over REAL sockets: a hostile network peer and a compromised node against a real hub, and the REAL node library against the real hub where their contracts meet.
    /// A test that FAILS is a finding. Names start with Verify_.
    /// </summary>
    [TestFixture]
    public class VerifyHostileNodeWireTests
    {
        // ====================================================================== helpers
        /// <summary>A bare TCP listener on a given port that answers the node's hello frame with canned bytes (a peer that holds no key).</summary>
        internal sealed class ForgedHub : IDisposable
        {
            private readonly TcpListener listener;
            private readonly Thread thread;
            private readonly Func<int, byte[]> reply;
            private volatile bool stop;
            private int connections;

            public ForgedHub(int port, Func<int, byte[]> replyForConnection)
            {
                reply = replyForConnection;
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                thread = new Thread(Loop) { IsBackground = true, Name = "forged-hub" };
                thread.Start();
            }

            public int Connections => Volatile.Read(ref connections);

            private void Loop()
            {
                while (!stop)
                {
                    TcpClient c;
                    try
                    {
                        if (!listener.Pending())
                        {
                            Thread.Sleep(2);
                            continue;
                        }
                        c = listener.AcceptTcpClient();
                    }
                    catch (Exception)
                    {
                        return;
                    }
                    int n = Interlocked.Increment(ref connections);
                    try
                    {
                        c.ReceiveTimeout = 1000;
                        NetworkStream s = c.GetStream();
                        var buf = new byte[4096];
                        try { s.Read(buf, 0, buf.Length); } catch (Exception) { }
                        byte[] answer = reply(n);
                        if (answer != null)
                        {
                            s.Write(answer, 0, answer.Length);
                            s.Flush();
                        }
                        Thread.Sleep(30);
                    }
                    catch (Exception)
                    {
                    }
                    finally
                    {
                        try { c.Close(); } catch (Exception) { }
                    }
                }
            }

            public void Dispose()
            {
                stop = true;
                try { listener.Stop(); } catch (Exception) { }
                thread.Join(2000);
            }
        }

        internal static byte[] Framed(byte[] body)
        {
            var b = new byte[4 + body.Length];
            b[0] = (byte)(body.Length >> 24);
            b[1] = (byte)(body.Length >> 16);
            b[2] = (byte)(body.Length >> 8);
            b[3] = (byte)body.Length;
            Buffer.BlockCopy(body, 0, b, 4, body.Length);
            return b;
        }

        /// <summary>The real node library against the rig's hub, with fast timers.</summary>
        internal static NodeAgent StartRealNode(HubRig rig, string nodeId = "city-1", uint serial = 1, NodeRole role = NodeRole.City, bool waitWelcome = true)
        {
            var options = new GameNet.Cluster.NodeOptions
            {
                Hubs = new List<NodeEndpoint> { new NodeEndpoint("127.0.0.1", rig.Port) },
                PinnedHubKeys = new List<byte[]> { rig.Identity.Current.Public },
                Credentials = new StaticNodeCredentialsProvider(rig.Mint(nodeId, role, serial)),
                BuildId = BuildId.Current,
                TickMs = 5,
                StartupBudgetMs = 0,
                RefusalLimit = 0,
                WriteCallBudgetMs = 4000,
                OrphanTtlMs = 4000,
                SnapshotRefreshMs = 10,
            };
            options.Transport = rig.NodeOptions(t =>
            {
                t.IdleTimeoutMs = 60_000;
                t.BuildId = options.BuildId;
            });
            var agent = new NodeAgent(options);
            agent.Start();
            if (waitWelcome)
                Assert.IsTrue(agent.WaitForWelcome(10_000), "the node did not get its Welcome");
            return agent;
        }

        // ====================================================================== a hostile network peer against an ESTABLISHED node
        /// <summary>
        /// The worst moment for a node is a hub restart: the link is down, the node has players, and for a few seconds nothing answers on the hub's address. Anything that grabs the port in that window (a hostile process, a box that took the address, an on-path
        /// attacker) can answer the node's hello with ONE unauthenticated byte, which a node today takes as the verdict "the peer is not the pinned hub": terminal, freeze, kick, exit with HubRefused, "the supervisor must not restart it". Every game server of the
        /// cluster can be ended for good by a single packet at the wrong time. The node must refuse to talk to the peer (it never sends its proof) and keep trying until the real hub is back.
        /// </summary>
        [Test]
        public void Verify_AnEstablishedNode_IsNotEndedForGood_ByAForgedHubThatTakesThePortWhileTheHubRestarts()
        {
            using (HubRig rig = HubRig.Start())
            {
                NodeAgent agent = StartRealNode(rig);
                try
                {
                    Assert.IsTrue(agent.TryGetIdentity(out HostIdentity before), "the node has no identity");
                    rig.Core.Dispose(); // the hub is down: its port is free
                    using (var forged = new ForgedHub(rig.Port, n => Framed(new[] { SecureChannelProtocol.TypeReject })))
                    {
                        Thread.Sleep(1500);
                        string state = "attempts on the forged hub=" + forged.Connections + " terminal=" + agent.Hub.IsTerminal + " trigger=" + agent.Hub.TerminalTrigger + " node state=" + agent.State;
                        Assert.IsFalse(agent.Hub.IsTerminal, "a single unauthenticated byte from whoever answered on the hub's port ended the node for good while the hub was restarting: " + state);
                    }
                    rig.RestartHub();
                    Assert.IsTrue(Wait.Until(() => agent.Hub.IsLive, 20_000), "the node never came back to the real hub: " + agent.Hub.State + " terminal=" + agent.Hub.IsTerminal);
                    Assert.IsTrue(agent.TryGetIdentity(out HostIdentity after));
                    Assert.AreEqual(before.Generation, after.Generation, "the node came back under another generation");
                }
                finally
                {
                    agent.Dispose();
                }
            }
        }

        // ====================================================================== the REAL node relay against the REAL hub: who forgets a connection the hub ended?
        /// <summary>
        /// The two halves written by two engineers do not meet: the node library never sends ClientClosed for a connection the hub ended (its remarks say the hub forgets those), and the hub core never forgets one it ended. A hub front that kicks 4,096 connections
        /// (abusive clients, refused logins) leaves that many keys in the link's table, and from then on the link answers EVERY client "The server is full".
        /// </summary>
        [Test]
        public void Verify_RealNodeAndRealHub_ConnectionsTheHubKicked_DoNotFillTheLinkForEver()
        {
            using (HubRig rig = HubRig.Start())
            {
                rig.Services.OnClientOpen = (n, key, ip) => n.SendGatewayEvent(new LinkGatewayEvent(key, LinkGatewayKind.Kick, "", "", "", "", 0, "Goodbye.", false));
                NodeAgent agent = StartRealNode(rig);
                try
                {
                    var kicks = new ConcurrentQueue<GatewayEvent>();
                    agent.Gateway.Event += e => { if (e.Kind == GatewayEventKind.Kick) kicks.Enqueue(e); };
                    int total = rig.Core.Context.Limits.MaxClientConnectionsPerLink + 300;
                    int full = 0, handled = 0;
                    for (int i = 1; i <= total; i++)
                    {
                        agent.Gateway.OpenClient(100_000 + i, "10.0.0.1", false);
                        if (i % 100 == 0 || i == total)
                        {
                            Assert.IsTrue(Wait.Until(() => rig.Core.Handler.Stats.ClientOpens + rig.Core.Handler.Stats.ClientRefusals >= i, 15_000), "the hub did not see the connections up to " + i + " (opens " + rig.Core.Handler.Stats.ClientOpens + ", refusals " + rig.Core.Handler.Stats.ClientRefusals + ")");
                            Assert.IsTrue(Wait.Until(() => { agent.Pump(); return handled + kicks.Count >= i; }, 15_000), "the node did not hear the kicks up to " + i);
                            while (kicks.TryDequeue(out GatewayEvent e))
                            {
                                handled++;
                                if (e.Reason.StartsWith("The server is full", StringComparison.Ordinal))
                                    full++;
                                agent.Gateway.CloseClient(e.ConnKey); // what the game does with a connection it was told to drop
                            }
                        }
                    }
                    int open = rig.Session("city-1").Clients.Count;
                    Assert.AreEqual(0, full, full + " clients were told 'The server is full' (the hub's link table holds " + open + " connections it ended itself)");
                    Assert.Less(open, 100, "the hub still counts " + open + " connections it ended as open");
                }
                finally
                {
                    agent.Dispose();
                }
            }
        }

        // ====================================================================== accept path: an attacker that shares the node's source address
        /// <summary>
        /// A compromised node (or any process) on the SAME host as another node holds the per-source limit of unauthenticated sockets (4) with silent connections, over and over (the connect bucket of 2 a second is more than it needs: each silent socket lives 3 s).
        /// The honest sibling that shares the address is then refused at the door whenever it tries, for as long as the attacker keeps it up: after a hub restart no node of that host can come back, which takes every game server on it out. Per-source accounting must
        /// not let one party starve another behind the same address (a source that holds an AUTHENTICATED link, or that authenticated recently, must keep a slot to itself).
        /// </summary>
        [Test]
        public void Verify_ASilentSocketFloodFromTheSameAddress_CannotKeepAnHonestSiblingNodeOut()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions
            {
                // the production admission numbers (SecureTcpOptions defaults), not the rig's unlimited ones
                TuneTransport = t =>
                {
                    t.ConnectBurstPerSource = 8;
                    t.ConnectPerSecondPerSource = 2;
                    t.ConnectBurstPerNode = 16;
                    t.ConnectPerSecondPerNode = 4;
                    t.MaxUnauthenticated = 16;
                    t.MaxUnauthenticatedPerSource = 4;
                    t.ProbationMs = 1000;
                    t.PreAuthTimeoutMs = 3000;
                },
            }))
            {
                int port = rig.Port;
                var stop = new ManualResetEventSlim(false);
                var attackers = new List<Thread>();
                for (int t = 0; t < 4; t++)
                {
                    var th = new Thread(() =>
                    {
                        var held = new List<Socket>();
                        while (!stop.IsSet)
                        {
                            try
                            {
                                // keep four silent connections open, and replace each one as soon as the hub closes it
                                held.RemoveAll(s =>
                                {
                                    bool dead = false;
                                    try { dead = s.Poll(0, SelectMode.SelectRead) && s.Available == 0; } catch (Exception) { dead = true; }
                                    if (dead) { try { s.Close(); } catch (Exception) { } }
                                    return dead;
                                });
                                while (held.Count < 4 && !stop.IsSet)
                                {
                                    var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                                    s.Connect(IPAddress.Loopback, port);
                                    held.Add(s);
                                }
                            }
                            catch (Exception)
                            {
                            }
                            Thread.Sleep(5);
                        }
                        foreach (Socket s in held)
                            try { s.Close(); } catch (Exception) { }
                    }) { IsBackground = true };
                    attackers.Add(th);
                    th.Start();
                }
                try
                {
                    Thread.Sleep(1500); // the attackers are in place
                    TestNode honest = rig.Node("city-2");
                    var clock = Stopwatch.StartNew();
                    bool connected = false;
                    int attempts = 0;
                    while (clock.ElapsedMilliseconds < 20_000 && !connected)
                    {
                        attempts++;
                        connected = honest.Connect().Connected;
                        if (!connected)
                            Thread.Sleep(250);
                    }
                    TestContext.Out.WriteLine("MEASURE silent flood from the node's own address: the honest sibling " + (connected ? "connected after " + clock.ElapsedMilliseconds + " ms and " + attempts + " attempts" : "did NOT connect in " + clock.ElapsedMilliseconds + " ms and " + attempts + " attempts") + " (4-core shared container, .NET 8 JIT)");
                    Assert.IsTrue(connected, "an honest node behind the same address as an attacker could not connect for " + clock.ElapsedMilliseconds + " ms (" + attempts + " attempts): the attacker pins the per-source unauthenticated slots");
                }
                finally
                {
                    stop.Set();
                    foreach (Thread th in attackers)
                        th.Join(5000);
                }
            }
        }

        /// <summary>
        /// The SAME door, from several addresses: the hub keeps at most 16 unauthenticated sockets in all (4 per source). Four addresses of the allowed networks (four compromised hosts, or four compromised nodes: no secret is needed to hold a silent socket) keep
        /// 4 silent sockets each, replacing every one the hub closes after its 3 s. An honest node on a FIFTH address, with an empty bucket of its own and no sibling anywhere near it, is refused at the door for as long as they keep it up: nothing it did
        /// (it never connected) set it apart from the attackers, and a link that is already established is not what they are after: a hub restart, or any link that drops, is.
        /// </summary>
        [Test]
        public void Verify_FourAllowedAddresses_CannotFillTheSixteenUnauthenticatedSlots_AndKeepEveryoneElseOut()
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions
            {
                TuneTransport = t =>
                {
                    t.ConnectBurstPerSource = 8;
                    t.ConnectPerSecondPerSource = 2;
                    t.ConnectBurstPerNode = 16;
                    t.ConnectPerSecondPerNode = 4;
                    t.MaxUnauthenticated = 16;
                    t.MaxUnauthenticatedPerSource = 4;
                    t.ProbationMs = 1000;
                    t.PreAuthTimeoutMs = 3000;
                },
            }))
            {
                int port = rig.Port;
                var stop = new ManualResetEventSlim(false);
                var attackers = new List<Thread>();
                for (int t = 0; t < 4; t++)
                {
                    IPAddress source = IPAddress.Parse("127.0.0." + (2 + t)); // four different addresses of 127.0.0.0/8, all inside the allowed network
                    var th = new Thread(() =>
                    {
                        var held = new List<Socket>();
                        while (!stop.IsSet)
                        {
                            try
                            {
                                held.RemoveAll(s =>
                                {
                                    bool dead = false;
                                    try { dead = s.Poll(0, SelectMode.SelectRead) && s.Available == 0; } catch (Exception) { dead = true; }
                                    if (dead) { try { s.Close(); } catch (Exception) { } }
                                    return dead;
                                });
                                while (held.Count < 4 && !stop.IsSet)
                                {
                                    var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                                    s.Bind(new IPEndPoint(source, 0));
                                    s.Connect(IPAddress.Loopback, port);
                                    held.Add(s);
                                }
                            }
                            catch (Exception)
                            {
                            }
                            Thread.Sleep(5);
                        }
                        foreach (Socket s in held)
                            try { s.Close(); } catch (Exception) { }
                    }) { IsBackground = true };
                    attackers.Add(th);
                    th.Start();
                }
                try
                {
                    Thread.Sleep(1500);
                    TestNode honest = rig.Node("city-2");
                    var clock = Stopwatch.StartNew();
                    bool connected = false;
                    int attempts = 0;
                    while (clock.ElapsedMilliseconds < 20_000 && !connected)
                    {
                        attempts++;
                        connected = honest.Connect().Connected;
                        if (!connected)
                            Thread.Sleep(250);
                    }
                    TestContext.Out.WriteLine("MEASURE four allowed addresses holding silent sockets: the honest node on the fifth " + (connected ? "connected after " + clock.ElapsedMilliseconds + " ms and " + attempts + " attempts" : "did NOT connect in " + clock.ElapsedMilliseconds + " ms and " + attempts + " attempts") + " (4-core shared container, .NET 8 JIT)");
                    Assert.IsTrue(connected, "an honest node on its own address could not connect for " + clock.ElapsedMilliseconds + " ms (" + attempts + " attempts): four other addresses of the allowed networks hold all 16 unauthenticated slots");
                }
                finally
                {
                    stop.Set();
                    foreach (Thread th in attackers)
                        th.Join(5000);
                }
            }
        }

        // ====================================================================== supersede and registration games
        /// <summary>
        /// A hostile PROCESS with the node's valid secret (not the node's own process: it does not know its incarnation) hammers the hub with registration attempts for the node id while the honest node is live: as a new process (generation 0) and with the live
        /// generation under a guessed incarnation. Every attempt is refused (Busy, Fenced) and NEVER evicts the live link; the live node keeps being served; the refusals are counted; the hub's log stays bounded.
        /// </summary>
        [Test]
        public void Verify_AHundredRegistrationAttemptsByAnImpostorProcess_NeverEvictOrDisturbTheLiveNode()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode live = rig.ConnectedNode("city-1");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord ch = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(live, acct, ch);
                long version = g.Character.Version;
                ulong liveGeneration = live.Generation;
                int refusedBusy = 0, refusedFenced = 0, connected = 0;
                for (int i = 0; i < 100; i++)
                {
                    TestNode impostor = rig.Node("city-1", incarnation: NodeIds.NewIncarnationId());
                    ConnectResult r = impostor.Connect(i % 2 == 0 ? 0UL : liveGeneration, sendReport: false);
                    if (r.Connected)
                        connected++;
                    else if (r.Outcome == ConnectOutcome.RejectedBusy)
                        refusedBusy++;
                    else if (r.Outcome == ConnectOutcome.RejectedFenced)
                        refusedFenced++;
                    if (i % 10 == 0)
                    {
                        LinkResponse s = live.Call(new RpcSave(TestNode.TokenOf(g), version, Seed.Set("profile", "{\"i\":" + i + "}")));
                        Assert.IsNotNull(s, "the live node got no answer while the impostor hammered the hub");
                        Assert.AreEqual(DbStatus.Ok, s.Status, "the live node's save: " + TestNode.Describe(s));
                        version = ((RpcSaveResult)s.Body).Version;
                    }
                    impostor.Dispose();
                }
                Assert.AreEqual(0, connected, "an impostor process was admitted while the real one was live");
                Assert.IsTrue(live.IsConnected, "the live node's link was evicted by an impostor: " + live.LastClose);
                Assert.IsNotNull(rig.Session("city-1"));
                Assert.AreEqual(liveGeneration, (ulong)rig.Session("city-1").Generation);
                Assert.AreEqual(version, rig.RawDb.GetCharacter(ch.Id).Version);
                Assert.Greater(refusedBusy + refusedFenced, 90, "refusals: busy " + refusedBusy + ", fenced " + refusedFenced);
                Assert.Less(rig.Log.Lines.Count, 400, "a hundred refused registrations wrote " + rig.Log.Lines.Count + " log lines (the log limiter must bound it)");
            }
        }
    }
}
