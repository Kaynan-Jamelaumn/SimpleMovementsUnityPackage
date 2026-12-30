#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Shared helpers of the cluster transport tests: recording sinks and listeners, a hub rig on a real loopback socket, a raw node that speaks the wire by hand, and a fake hub for the node side. Test code only.</summary>
    internal static class ClusterKit
    {
        public static bool WaitFor(Func<bool> condition, int timeoutMs = 5000, int stepMs = 5)
        {
            long end = MonotonicClock.NowMs() + timeoutMs;
            while (MonotonicClock.NowMs() < end)
            {
                if (condition())
                    return true;
                Thread.Sleep(stepMs);
            }
            return condition();
        }

        public static byte[] Bytes(int length, int seed)
        {
            var b = new byte[length];
            new Random(seed).NextBytes(b);
            return b;
        }

        /// <summary>A message whose first byte is <paramref name="tag"/> (so tests can tell messages apart) and whose rest is pseudo-random.</summary>
        public static byte[] Message(int length, int seed, byte tag = 0x42)
        {
            byte[] b = Bytes(length, seed);
            b[0] = tag;
            return b;
        }

        public static string Seeded(int seed) => " [seed " + seed + "]";

        public const string DefaultAllow =
            "# the nodes of the test cluster\n" +
            "node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1\n" +
            "node city-2 role=city serial=2 cidr=127.0.0.0/8 advertise=127.0.0.1:7002 kid=k1\n" +
            "node dungeon-1 role=dungeon serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7101 kid=k1\n" +
            "node zone-1 role=zone serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7201 kid=k1\n" +
            "node gone-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7301 kid=k1 revoked\n" +
            "node far-1 role=city serial=1 cidr=10.0.0.0/8 advertise=10.0.0.9:7401 kid=k1\n";

        public static WelcomeInfo DefaultWelcome() => new WelcomeInfo
        {
            Generation = 1,
            Resumed = false,
            TLeaseMs = 45_000,
            TRenewMs = 15_000,
            THbMs = 2_000,
            TRpcMs = 5_000,
            AclVersion = (uint)LinkAcl.Version,
            HubInstanceId = "hub-test-1",
            AckedUpTo = 0,
        };

        public static IEnumerable<byte[]> Pins(ServerIdentity identity) => new[] { identity.Current.Public };
    }

    internal sealed class ClusterTestLog : ILogSink
    {
        public readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();

        public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            string line = level + " " + category + ": " + message;
            if (fields != null)
                foreach (KeyValuePair<string, string> kv in fields)
                    line += " " + kv.Key + "=" + kv.Value;
            Lines.Enqueue(line);
        }

        public string All() => string.Join("\n", Lines.ToArray());
    }

    internal sealed class ClusterTestMetrics : IMetrics
    {
        private sealed class C : ICounter
        {
            public long Value;
            public void Inc(double by = 1.0) => Interlocked.Add(ref Value, (long)by);
        }

        private readonly ConcurrentDictionary<string, C> counters = new ConcurrentDictionary<string, C>();

        public ICounter Counter(string name, string help = "") => counters.GetOrAdd(name, _ => new C());

        public IGauge Gauge(string name, string help = "") => NullMetrics.Instance.Gauge(name, help);

        public IHistogram Histogram(string name, string help = "", double[] bounds = null) => NullMetrics.Instance.Histogram(name, help, bounds);

        public long Value(string name) => counters.TryGetValue(name, out C c) ? Interlocked.Read(ref c.Value) : 0;

        public IReadOnlyList<string> Names() => counters.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
    }

    internal sealed class ClusterTestListener : ILinkListener
    {
        public readonly ConcurrentQueue<ILink> Opened = new ConcurrentQueue<ILink>();
        public readonly ConcurrentQueue<Tuple<ILink, byte[]>> Messages = new ConcurrentQueue<Tuple<ILink, byte[]>>();
        public readonly ConcurrentQueue<Tuple<ILink, LinkCloseReason>> Closed = new ConcurrentQueue<Tuple<ILink, LinkCloseReason>>();
        public readonly ConcurrentQueue<string> Events = new ConcurrentQueue<string>();
        public readonly ConcurrentDictionary<ulong, ConcurrentBag<int>> Threads = new ConcurrentDictionary<ulong, ConcurrentBag<int>>();
        public Action<ILink> OnOpenHook;
        public Action<ILink, byte[]> OnMessageHook;
        public Action<ILink, LinkCloseReason> OnClosedHook;
        private int opened;
        private int messages;
        private int closed;

        public int OpenCount => Volatile.Read(ref opened);
        public int MessageCount => Volatile.Read(ref messages);
        public int ClosedCount => Volatile.Read(ref closed);

        private void Note(ILink link) => Threads.GetOrAdd(link.LinkId, _ => new ConcurrentBag<int>()).Add(Thread.CurrentThread.ManagedThreadId);

        public void OnLinkOpen(ILink link)
        {
            Note(link);
            Opened.Enqueue(link);
            Events.Enqueue("open:" + link.NodeId + ":" + link.LinkId);
            Interlocked.Increment(ref opened);
            OnOpenHook?.Invoke(link);
        }

        public void OnMessage(ILink link, byte[] message)
        {
            Note(link);
            Messages.Enqueue(Tuple.Create(link, message));
            Interlocked.Increment(ref messages);
            OnMessageHook?.Invoke(link, message);
        }

        public void OnLinkClosed(ILink link, LinkCloseReason reason)
        {
            Note(link);
            Closed.Enqueue(Tuple.Create(link, reason));
            Events.Enqueue("close:" + link.NodeId + ":" + link.LinkId + ":" + reason);
            Interlocked.Increment(ref closed);
            OnClosedHook?.Invoke(link, reason);
        }

        public bool WaitMessages(int count, int ms = 10_000) => ClusterKit.WaitFor(() => MessageCount >= count, ms);

        public IReadOnlyList<Tuple<ILink, LinkCloseReason>> ClosedList() => Closed.ToArray();
    }

    internal sealed class ClusterTestClientListener : IClientLinkListener
    {
        public readonly ConcurrentQueue<byte[]> Messages = new ConcurrentQueue<byte[]>();
        public readonly ConcurrentQueue<long> Arrivals = new ConcurrentQueue<long>();
        public readonly ConcurrentQueue<LinkCloseReason> Closed = new ConcurrentQueue<LinkCloseReason>();
        public Action<ILink, byte[]> OnMessageHook;
        private int messages;
        private int closed;

        public int MessageCount => Volatile.Read(ref messages);
        public int ClosedCount => Volatile.Read(ref closed);
        public LinkCloseReason LastClose => Closed.TryPeek(out LinkCloseReason r) ? r : LinkCloseReason.None;

        public void OnMessage(ILink link, byte[] message)
        {
            Messages.Enqueue(message);
            Arrivals.Enqueue(MonotonicClock.NowMs());
            Interlocked.Increment(ref messages);
            OnMessageHook?.Invoke(link, message);
        }

        public void OnClosed(ILink link, LinkCloseReason reason)
        {
            Closed.Enqueue(reason);
            Interlocked.Increment(ref closed);
        }

        public bool WaitMessages(int count, int ms = 10_000) => ClusterKit.WaitFor(() => MessageCount >= count, ms);

        public bool WaitClosed(int ms = 5000) => ClusterKit.WaitFor(() => ClosedCount > 0, ms);
    }

    internal sealed class ClusterTestAdmitter : INodeAdmitter
    {
        public readonly ConcurrentQueue<AuthenticatedNode> Seen = new ConcurrentQueue<AuthenticatedNode>();
        public Func<AuthenticatedNode, NodeAdmission> Decide = n => NodeAdmission.Accept(ClusterKit.DefaultWelcome());
        private int calls;

        public int Calls => Volatile.Read(ref calls);

        public NodeAdmission Admit(AuthenticatedNode node)
        {
            Seen.Enqueue(node);
            Interlocked.Increment(ref calls);
            return Decide(node);
        }

        /// <summary>The side-effect-free pre-check before a live link is evicted: what <see cref="Decide"/> would answer when it is a refusal (not recorded in <see cref="Seen"/>, not counted in <see cref="Calls"/>).</summary>
        public NodeAdmission Screen(AuthenticatedNode node)
        {
            NodeAdmission a = Decide(node);
            return a != null && !a.Accepted ? a : null;
        }
    }

    /// <summary>A hub on a real loopback socket with everything recorded.</summary>
    internal sealed class ClusterHubRig : IDisposable
    {
        public ServerIdentity Identity;
        public ClusterSecrets Secrets;
        public NodeAllowListHolder AllowList;
        public SecureTcpOptions Options;
        public ClusterTestListener Listener = new ClusterTestListener();
        public ClusterTestAdmitter Admitter = new ClusterTestAdmitter();
        public ClusterTestLog Log = new ClusterTestLog();
        public ClusterTestMetrics Metrics = new ClusterTestMetrics();
        public ClusterDiagnostics Diag;
        public SecureTcpServer Server;

        public int Port => Server.LocalEndPoint.Port;

        public static SecureTcpOptions FastOptions()
        {
            return new SecureTcpOptions
            {
                PollIntervalMs = 10,
                PreAuthTimeoutMs = 2000,
                IdleTimeoutMs = 0,
                WriteTimeoutMs = 3000,
                StopTimeoutMs = 5000,
                SupersedeWaitMs = 3000,
                ConnectTimeoutMs = 2000,
                HandshakeTimeoutMs = 4000,
                ConnectBurstPerSource = 1_000_000,
                ConnectPerSecondPerSource = 1_000_000,
                ConnectBurstPerNode = 1_000_000,
                ConnectPerSecondPerNode = 1_000_000,
                MaxRecordsPerSecond = 0,
                ReconnectBaseMs = 5,
                ReconnectCapMs = 50,
            };
        }

        public static ClusterHubRig Start(Action<SecureTcpOptions> tune = null, string allow = null, ServerIdentity identity = null)
        {
            var rig = new ClusterHubRig();
            rig.Identity = identity ?? ServerIdentity.Generate();
            rig.Secrets = ClusterSecrets.Create("k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray(), "k0", Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray());
            rig.AllowList = new NodeAllowListHolder();
            Assert.IsTrue(rig.AllowList.TryLoadText(allow ?? ClusterKit.DefaultAllow, out IReadOnlyList<NodeAllowListError> errors), string.Join("; ", errors.Select(e => e.ToString())));
            rig.Options = FastOptions();
            tune?.Invoke(rig.Options);
            rig.Diag = new ClusterDiagnostics(rig.Log, rig.Metrics);
            rig.Server = new SecureTcpServer(rig.Options, rig.Identity, rig.AllowList, rig.Secrets, rig.Listener, rig.Admitter, rig.Diag);
            rig.Server.Start();
            return rig;
        }

        public NodeCredentials Mint(string nodeId, NodeRole role, uint serial, string kid = "k1") =>
            NodeCredentials.Create(nodeId, role, serial, kid, Secrets.DeriveNodeSecret(kid, nodeId, role, serial));

        public NodeCredentials City1() => Mint("city-1", NodeRole.City, 1);

        public SecureTcpOptions NodeOptions(Action<SecureTcpOptions> tune = null)
        {
            SecureTcpOptions o = Options.Clone();
            o.IdleTimeoutMs = 0;
            tune?.Invoke(o);
            return o;
        }

        public SecureTcpClient Client(NodeCredentials creds, Action<SecureTcpOptions> tune = null, IEnumerable<byte[]> pins = null) =>
            new SecureTcpClient(NodeOptions(tune), creds, pins ?? ClusterKit.Pins(Identity));

        public ConnectResult Connect(NodeCredentials creds, ClusterTestClientListener listener, Action<SecureTcpOptions> tune = null, ulong generation = 0, string incarnation = null, IEnumerable<byte[]> pins = null)
        {
            SecureTcpClient client = Client(creds, tune, pins);
            return client.Connect("127.0.0.1", Port, incarnation ?? NodeIds.NewIncarnationId(), generation, listener);
        }

        public long Rejected(NodeRejectReason r) => Diag.RejectedCount(r);

        public long Closed(LinkCloseReason r) => Diag.LinkClosedCount(r);

        public void Dispose() => Server?.Dispose();
    }

    /// <summary>A node that speaks the wire by hand: complete control over every byte, for hostile tests.</summary>
    internal sealed class RawNode : IDisposable
    {
        public Socket Socket;
        public SecureSession Session;
        private readonly FrameAssembler assembler = new FrameAssembler(1 << 20);
        private readonly byte[] rx = new byte[32768];
        private readonly Queue<byte[]> ready = new Queue<byte[]>();

        public static RawNode Connect(int port)
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            s.NoDelay = true;
            s.Connect(IPAddress.Loopback, port);
            return new RawNode { Socket = s };
        }

        /// <summary>Connects and completes the secure handshake (the node's role prologue); <see cref="Session"/> is null when the hub did not answer with a valid reply.</summary>
        public static RawNode Handshake(int port, byte[] hubPublic, NodeRole role, IRandomSource rng = null)
        {
            RawNode n = Connect(port);
            var initiator = new SecureInitiator(hubPublic, NodeRoles.Prologue(role), rng ?? SystemRandom.Instance);
            n.SendFrame(initiator.CreateHello());
            if (n.TryReadFrame(3000, out byte[] reply) && initiator.TryFinish(reply, out SecureSession session))
                n.Session = session;
            return n;
        }

        public void SendRaw(byte[] bytes) => Socket.Send(bytes);

        public void SendFrame(byte[] body) => Socket.Send(Framing.Wrap(body));

        public void SendSealed(byte[] plaintext) => SendFrame(Session.Seal(plaintext));

        public static NodeHello MakeHello(NodeCredentials c, byte[] binding, string incarnation, ulong generation = 0, string build = null, ushort version = 0)
        {
            return new NodeHello
            {
                ProtocolVersion = version == 0 ? ClusterProtocol.ProtocolVersion : version,
                BuildId = build ?? BuildId.Current,
                NodeId = c.NodeId,
                Role = NodeRoles.Name(c.Role),
                Serial = c.Serial,
                Kid = c.Kid,
                IncarnationId = incarnation,
                ClaimedGeneration = generation,
                Proof = c.ComputeProof(binding),
            };
        }

        public void SendNodeHello(NodeCredentials c, string incarnation = null, ulong generation = 0, string build = null, ushort version = 0) =>
            SendSealed(HandshakeCodec.Encode(MakeHello(c, Session.ChannelBinding, incarnation ?? NodeIds.NewIncarnationId(), generation, build, version)));

        /// <summary>The next complete frame body, or false after the timeout or when the peer closed.</summary>
        public bool TryReadFrame(int timeoutMs, out byte[] frame)
        {
            frame = null;
            long end = MonotonicClock.NowMs() + timeoutMs;
            while (true)
            {
                if (ready.Count > 0)
                {
                    frame = ready.Dequeue();
                    return true;
                }
                long left = end - MonotonicClock.NowMs();
                if (left <= 0)
                    return false;
                try
                {
                    if (!Socket.Poll((int)Math.Min(left, 50) * 1000, SelectMode.SelectRead))
                        continue;
                    int n = Socket.Receive(rx, 0, rx.Length, SocketFlags.None, out SocketError err);
                    if (err != SocketError.Success || n <= 0)
                        return false;
                    var frames = new List<byte[]>();
                    assembler.FeedAll(rx, 0, n, frames);
                    foreach (byte[] f in frames)
                        ready.Enqueue(f);
                }
                catch (SocketException)
                {
                    return false;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
            }
        }

        public bool TryReadPlain(int timeoutMs, out byte[] plain)
        {
            plain = null;
            return TryReadFrame(timeoutMs, out byte[] frame) && Session.TryOpen(frame, null, out plain);
        }

        /// <summary>True when the peer closed (or reset) the connection within the time; false when it is still open.</summary>
        public bool PeerClosed(int timeoutMs)
        {
            long end = MonotonicClock.NowMs() + timeoutMs;
            while (MonotonicClock.NowMs() < end)
            {
                if (ready.Count > 0)
                {
                    ready.Dequeue();
                    continue;
                }
                try
                {
                    if (!Socket.Poll(20 * 1000, SelectMode.SelectRead))
                        continue;
                    int n = Socket.Receive(rx, 0, rx.Length, SocketFlags.None, out SocketError err);
                    if (err != SocketError.Success || n <= 0)
                        return true;
                }
                catch (SocketException)
                {
                    return true;
                }
                catch (ObjectDisposedException)
                {
                    return true;
                }
            }
            return false;
        }

        public void Dispose()
        {
            try
            {
                Socket?.Close();
            }
            catch (Exception)
            {
            }
            Session?.Dispose();
        }
    }

    /// <summary>A hub of our own for the node-side tests: it accepts connections and runs a script on each, with real sockets.</summary>
    internal sealed class FakeHub : IDisposable
    {
        private readonly TcpListener listener;
        private readonly Thread thread;
        private readonly Action<Socket> script;
        private volatile bool stop;
        public int Accepted;

        public FakeHub(Action<Socket> script)
        {
            this.script = script;
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            thread = new Thread(Loop) { IsBackground = true, Name = "FakeHub" };
            thread.Start();
        }

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        private void Loop()
        {
            while (!stop)
            {
                try
                {
                    if (!listener.Pending())
                    {
                        Thread.Sleep(5);
                        continue;
                    }
                    Socket s = listener.AcceptSocket();
                    Interlocked.Increment(ref Accepted);
                    try
                    {
                        script(s);
                    }
                    catch (Exception)
                    {
                    }
                    finally
                    {
                        try
                        {
                            s.Close();
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                catch (Exception)
                {
                    if (stop)
                        break;
                }
            }
        }

        /// <summary>Reads exactly one frame (header and body) from the socket, with a timeout.</summary>
        public static byte[] ReadFrame(Socket s, int timeoutMs = 3000)
        {
            s.ReceiveTimeout = timeoutMs;
            var header = new byte[4];
            ReadExactly(s, header, 4);
            int len = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
            var body = new byte[len];
            ReadExactly(s, body, len);
            return body;
        }

        private static void ReadExactly(Socket s, byte[] buffer, int count)
        {
            int got = 0;
            while (got < count)
            {
                int n = s.Receive(buffer, got, count - got, SocketFlags.None);
                if (n <= 0)
                    throw new System.IO.IOException("closed");
                got += n;
            }
        }

        public static void WriteFrame(Socket s, byte[] body) => s.Send(Framing.Wrap(body));

        /// <summary>Does the real responder side of the handshake for the node's role and returns the session and the role's prologue match (null session when the hello was not for this identity).</summary>
        public static SecureSession Respond(Socket s, ServerIdentity identity, NodeRole role)
        {
            byte[] hello = ReadFrame(s);
            var responder = new SecureResponder(identity.Accepted, NodeRoles.Prologue(role));
            if (!responder.TryAccept(hello, out byte[] reply, out SecureSession session))
                return null;
            WriteFrame(s, reply);
            return session;
        }

        public void Dispose()
        {
            stop = true;
            thread.Join(2000);
            listener.Stop();
        }
    }
}
#endif
