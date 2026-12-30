#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using GameNet.Cluster;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the node side (round 2): the node as the victim of a HOSTILE NETWORK PEER, i.e. somebody who can answer the TCP connection a node opens towards the hub (an on-path attacker, a process that grabbed the hub's port while the
    /// hub restarts, a rogue box that took the hub's address) but holds NO key. Everything such a peer can say is unauthenticated; a node must never give up for good because of it. Test names start with Verify_.
    /// </summary>
    [TestFixture]
    public class ClusterVerify2NodeTests
    {
        /// <summary>A "hub" that is a bare TCP listener: it reads the node's hello frame and answers with canned bytes (already framed). No key, no secure channel.</summary>
        private sealed class ForgedHub : IDisposable
        {
            private readonly TcpListener listener;
            private readonly Thread thread;
            private readonly Func<int, byte[]> reply;
            private volatile bool stop;
            private int connections;

            public ForgedHub(Func<int, byte[]> replyForConnection)
            {
                reply = replyForConnection;
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                thread = new Thread(Loop) { IsBackground = true, Name = "forged-hub" };
                thread.Start();
            }

            public int Port { get; }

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
                        var header = new byte[4];
                        int got = 0;
                        while (got < 4)
                        {
                            int r = s.Read(header, got, 4 - got);
                            if (r <= 0)
                                break;
                            got += r;
                        }
                        int len = got == 4 ? (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3] : 0;
                        var body = new byte[Math.Max(0, Math.Min(len, 4096))];
                        got = 0;
                        while (got < body.Length)
                        {
                            int r = s.Read(body, got, body.Length - got);
                            if (r <= 0)
                                break;
                            got += r;
                        }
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

        /// <summary>The bytes of one framed message: u32 length (big endian), then the body.</summary>
        private static byte[] Framed(byte[] body)
        {
            var b = new byte[4 + body.Length];
            b[0] = (byte)(body.Length >> 24);
            b[1] = (byte)(body.Length >> 16);
            b[2] = (byte)(body.Length >> 8);
            b[3] = (byte)body.Length;
            Buffer.BlockCopy(body, 0, b, 4, body.Length);
            return b;
        }

        private static NodeAgent StartNodeTowards(int port, byte[] pinnedPublicKey)
        {
            var secret = new byte[32];
            for (int i = 0; i < secret.Length; i++)
                secret[i] = (byte)(i * 7 + 3);
            var o = new NodeOptions
            {
                Hubs = new List<NodeEndpoint> { new NodeEndpoint("127.0.0.1", port) },
                PinnedHubKeys = new List<byte[]> { pinnedPublicKey },
                Credentials = new StaticNodeCredentialsProvider(NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", secret)),
                BuildId = BuildId.Current,
                TickMs = 5,
                StartupBudgetMs = 0,
                RefusalLimit = 0,
                SnapshotRefreshMs = 10,
            };
            o.Transport = new SecureTcpOptions
            {
                PollIntervalMs = 10, PreAuthTimeoutMs = 2000, IdleTimeoutMs = 60_000, WriteTimeoutMs = 3000, StopTimeoutMs = 3000, ConnectTimeoutMs = 1000, HandshakeTimeoutMs = 2000,
                ReconnectBaseMs = 5, ReconnectCapMs = 40, MaxRecordsPerSecond = 0, BuildId = o.BuildId,
            };
            var agent = new NodeAgent(o);
            agent.Start();
            return agent;
        }

        /// <summary>
        /// A node that has not started to talk yet is the easy case: whoever answers the connection can say ONE byte (the hub's own refusal of a hello it cannot serve is exactly such a byte, in the clear). Today a node treats that one byte as a verdict:
        /// <c>PinMismatch</c> / <c>ChannelVersionMismatch</c> are terminal (freeze, kick, exit with HubRefused, "the supervisor must not restart it"). A peer that holds no key can therefore end a node process for good, at will.
        /// The node must refuse to talk to such a peer (it never sends its proof) but keep trying: it cannot tell an attacker from a hub restart.
        /// </summary>
        [TestCase((byte)0x04, "TypeReject")]
        [TestCase((byte)0x07, "TypeOutdated")]
        public void Verify_AOneByteAnswerFromAPeerThatHoldsNoKey_CannotEndTheNodeForGood(byte oneByte, string name)
        {
            byte[] pin = ServerIdentity.Generate().Current.Public;
            using (var forged = new ForgedHub(n => Framed(new[] { oneByte })))
            using (NodeAgent agent = StartNodeTowards(forged.Port, pin))
            {
                Thread.Sleep(1500); // a node that keeps trying makes many attempts in that time (reconnect cap 40 ms)
                string state = "attempts=" + forged.Connections + " terminal=" + agent.Hub.IsTerminal + " trigger=" + agent.Hub.TerminalTrigger + " plan=" + agent.ExitPlan;
                Assert.IsFalse(agent.Hub.IsTerminal, "ONE unauthenticated byte (" + name + ") ended the node for good: " + state);
                Assert.GreaterOrEqual(forged.Connections, 3, "the node did not keep trying: " + state);
            }
        }

        /// <summary>
        /// The other things a peer without a key can say: a frame whose length prefix is 4 GiB (the node must neither allocate nor wait for it) and a one byte answer that means nothing. Neither is a verdict about the hub and neither may end the node: it
        /// refuses to talk to the peer (it never sends its proof) and keeps trying. (These are the cases that already hold today: they guard the fix of the two above against going too far the other way.)
        /// </summary>
        [TestCase(0, "a frame of 4 GiB")]
        [TestCase(1, "an unknown one byte answer")]
        public void Verify_OtherGarbageFromAPeerThatHoldsNoKey_IsRefused_AndTheNodeKeepsTrying(int which, string what)
        {
            byte[] pin = ServerIdentity.Generate().Current.Public;
            byte[] answer = which == 0 ? new byte[] { 0xFF, 0xFF, 0xFF, 0xFF } : Framed(new byte[] { 0x55 });
            using (var forged = new ForgedHub(n => answer))
            using (NodeAgent agent = StartNodeTowards(forged.Port, pin))
            {
                Thread.Sleep(1500);
                string state = "attempts=" + forged.Connections + " terminal=" + agent.Hub.IsTerminal + " trigger=" + agent.Hub.TerminalTrigger;
                Assert.IsFalse(agent.Hub.IsTerminal, what + " ended the node for good: " + state);
                Assert.GreaterOrEqual(forged.Connections, 3, "the node did not keep trying after " + what + ": " + state);
            }
        }

        /// <summary>The same with a full-length (81 byte) reply that is just noise: it does not verify against the pinned key, which is what a peer without the hub's private key can always produce.</summary>
        [Test]
        public void Verify_NoiseInsteadOfTheHubsReply_CannotEndTheNodeForGood()
        {
            byte[] pin = ServerIdentity.Generate().Current.Public;
            var noise = new byte[SecureChannelProtocol.ReplySize];
            new Random(77).NextBytes(noise);
            noise[0] = SecureChannelProtocol.TypeReply;
            using (var forged = new ForgedHub(n => Framed(noise)))
            using (NodeAgent agent = StartNodeTowards(forged.Port, pin))
            {
                Thread.Sleep(1500);
                string state = "attempts=" + forged.Connections + " terminal=" + agent.Hub.IsTerminal + " trigger=" + agent.Hub.TerminalTrigger;
                Assert.IsFalse(agent.Hub.IsTerminal, "noise from a peer without the hub's key ended the node for good: " + state);
                Assert.GreaterOrEqual(forged.Connections, 3, "the node did not keep trying: " + state);
            }
        }
    }
}
#endif
