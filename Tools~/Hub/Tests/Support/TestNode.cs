using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// A SCRIPTABLE NODE: it connects to the hub with the real <see cref="SecureTcpClient"/>, authenticates with a minted node secret and speaks the real link codecs, but it decides what to send and when, so a test can be a well-behaved node or a hostile one.
    /// It records every hub message (decoded and raw) and can inject faults: close the link after the Nth message it sends, send the same request twice, send ids out of order, stall, send raw or invalid bytes. Reusable: the later simulation builds on it.
    /// It does not use the node-side library (a different task builds that); it speaks the wire only.
    /// </summary>
    public sealed class TestNode : IClientLinkListener, IDisposable
    {
        private readonly object gate = new object();
        private readonly List<ClusterMessage> received = new List<ClusterMessage>();
        private readonly List<byte[]> rawReceived = new List<byte[]>();
        private readonly List<LinkCloseReason> closes = new List<LinkCloseReason>();
        private readonly SecureTcpOptions options;
        private readonly IEnumerable<byte[]> pins;
        private readonly string host;
        private readonly int port;
        private ClientLink link;
        private ulong nextRequestId = 1;
        private int sentSinceArm;
        private int closeAfterSends = -1;
        private int sends;
        private long receivedTotal;
        private readonly ManualResetEventSlim receiveGate = new ManualResetEventSlim(true);

        public NodeCredentials Credentials { get; }
        public string NodeId => Credentials.NodeId;
        public string Incarnation { get; set; }
        /// <summary>The generation the hub gave this process (0 before the first Welcome).</summary>
        public ulong Generation { get; set; }
        public Welcome Welcome { get; private set; }
        public ConnectResult LastConnect { get; private set; }
        /// <summary>The acknowledgement this node puts on every request it sends (a test sets it to free the hub's results).</summary>
        public ulong AckedUpTo { get; set; }
        /// <summary>The capacity this node reports (default 100 players, 4 runs).</summary>
        public LinkCapacity Capacity { get; set; } = new LinkCapacity(100, 4);
        /// <summary>Keep every message the hub sends (default). A flood test turns it off and counts through <see cref="Tap"/> instead, so the test's own memory stays small.</summary>
        public bool Record { get; set; } = true;
        /// <summary>Called for every hub message that decoded, on the link's reader thread, before it is stored.</summary>
        public Action<ClusterMessage> Tap { get; set; }
        /// <summary>FAULT: while true every message the hub sends is read and thrown away (an answer the node never sees: the link dies before it is processed). Counted in <see cref="ReceivedTotal"/> only.</summary>
        public volatile bool Drop;
        /// <summary>Messages the hub has delivered to this node (decoded or not).</summary>
        public long ReceivedTotal => Interlocked.Read(ref receivedTotal);

        public TestNode(NodeCredentials credentials, string host, int port, IEnumerable<byte[]> pinnedHubKeys, SecureTcpOptions options, string incarnation = null)
        {
            Credentials = credentials;
            this.host = host;
            this.port = port;
            pins = pinnedHubKeys;
            this.options = options;
            Incarnation = incarnation ?? NodeIds.NewIncarnationId();
        }

        public bool IsConnected => link != null && link.IsOpen;

        public ClientLink Link => link;

        public ulong NextRequestId => nextRequestId;

        // ====================================================================== connecting
        /// <summary>Connects (claiming <paramref name="claimedGeneration"/>, default the generation this process holds, 0 when it has none) and, when asked, sends the NodeReport right after the Welcome like an honest node.</summary>
        public ConnectResult Connect(ulong? claimedGeneration = null, bool sendReport = true)
        {
            var client = new SecureTcpClient(options, Credentials, pins);
            ConnectResult r = client.Connect(host, port, Incarnation, claimedGeneration ?? Generation, this);
            LastConnect = r;
            if (r.Connected)
            {
                lock (gate)
                {
                    link = r.Link;
                    Welcome = r.Welcome;
                    Generation = r.Welcome.Generation;
                }
                if (sendReport)
                    SendReport();
            }
            return r;
        }

        /// <summary>A new PROCESS of the same node id: a new incarnation and generation 0 (the request ids start again at 1).</summary>
        public void Restart()
        {
            Disconnect();
            Incarnation = NodeIds.NewIncarnationId();
            Generation = 0;
            lock (gate)
            {
                nextRequestId = 1;
                AckedUpTo = 0;
            }
        }

        public void Disconnect()
        {
            receiveGate.Set(); // a stalled reader could not finish closing
            ClientLink l = link;
            if (l != null)
            {
                l.Close(LinkCloseReason.Application);
                l.WaitClosed(5000);
            }
        }

        /// <summary>FAULT: stop READING from the link (a slow or hung node): the hub's messages pile up in its send queue until it closes the link.</summary>
        public void StallReceive() => receiveGate.Reset();

        public void ResumeReceive() => receiveGate.Set();

        // ====================================================================== sending
        public EnqueueResult SendMessage(ClusterMessage message)
        {
            byte[] bytes = LinkCodec.Encode(message);
            return SendBytes(bytes, (LinkPriority)(byte)message.TrafficClass);
        }

        /// <summary>Sends already encoded bytes at a class (hostile tests: invalid, truncated or forbidden messages).</summary>
        public EnqueueResult SendBytes(byte[] bytes, LinkPriority priority = LinkPriority.Admin)
        {
            ClientLink l = link;
            if (l == null)
                return EnqueueResult.Closed;
            EnqueueResult r = l.Send(bytes, priority);
            int n = Interlocked.Increment(ref sends);
            int arm = Volatile.Read(ref closeAfterSends);
            if (arm >= 0 && Interlocked.Increment(ref sentSinceArm) >= arm)
            {
                Interlocked.Exchange(ref closeAfterSends, -1);
                l.Close(LinkCloseReason.Application);
            }
            return r;
        }

        /// <summary>FAULT: close the link right after the <paramref name="n"/>th message sent from now on (a close at a message boundary).</summary>
        public void CloseAfterSends(int n)
        {
            Interlocked.Exchange(ref sentSinceArm, 0);
            Interlocked.Exchange(ref closeAfterSends, n);
        }

        public void SendHeartbeat(ulong seq, ulong? ackedUpTo = null, LinkLoad load = null) =>
            SendMessage(new LinkHeartbeat(seq, ackedUpTo ?? AckedUpTo, load ?? new LinkLoad(1, 0, 5, 0)));

        public void SendReport(IReadOnlyList<LinkSessionInfo> sessions = null, IReadOnlyList<LinkRunInfo> runs = null) =>
            SendMessage(new LinkNodeReport(Incarnation, (long)Generation, sessions, runs, Capacity));

        /// <summary>Sends a request with the next id (or <paramref name="id"/> when given: a duplicate or an out-of-order id) and returns the id used.</summary>
        public ulong Request(RpcBody body, uint deadlineMs = 5000, ulong? id = null, ulong? ackedUpTo = null)
        {
            ulong use;
            lock (gate)
            {
                use = id ?? nextRequestId++;
                if (id.HasValue && id.Value >= nextRequestId)
                    nextRequestId = id.Value + 1;
            }
            ulong ack = ackedUpTo ?? AckedUpTo;
            if (ack >= use)
                ack = use - 1;
            SendMessage(new LinkRequest(use, deadlineMs, ack, body));
            return use;
        }

        /// <summary>Sends a request carrying a section the game does not write (see <see cref="Seed.RenameSection"/>): <paramref name="honest"/> is built with the section <paramref name="stand"/>, which is renamed to <paramref name="wild"/> in the bytes. Returns the id used.</summary>
        public ulong RequestWild(RpcBody honest, string stand, string wild, uint deadlineMs = 5000)
        {
            ulong use;
            lock (gate)
                use = nextRequestId++;
            ulong ack = AckedUpTo >= use ? use - 1 : AckedUpTo;
            SendBytes(Seed.RenameSection(LinkCodec.Encode(new LinkRequest(use, deadlineMs, ack, honest)), stand, wild), LinkPriority.Save);
            return use;
        }

        public LinkResponse CallWild(RpcBody honest, string stand, string wild, int waitMs = 8000) => WaitResponse(RequestWild(honest, stand, wild), waitMs);

        public void Resolve(ulong id, RpcOp op) => SendMessage(new LinkResolveRequest(id, op));

        // ====================================================================== receiving
        public void OnMessage(ILink l, byte[] data)
        {
            receiveGate.Wait();
            Interlocked.Increment(ref receivedTotal);
            if (Drop)
                return;
            ClusterMessage m = null;
            if (LinkCodec.TryDecodeDirectionOnly(data, 0, data.Length, LinkDirection.HubToNode, null, out ClusterMessage decoded, out LinkDecodeError e))
                m = decoded;
            if (m != null)
                Tap?.Invoke(m);
            if (!Record)
                return;
            lock (gate)
            {
                rawReceived.Add(data);
                if (m != null)
                    received.Add(m);
                Monitor.PulseAll(gate);
            }
        }

        public void OnClosed(ILink l, LinkCloseReason reason)
        {
            lock (gate)
            {
                closes.Add(reason);
                Monitor.PulseAll(gate);
            }
        }

        public IReadOnlyList<ClusterMessage> Received
        {
            get
            {
                lock (gate)
                    return received.ToList();
            }
        }

        public IReadOnlyList<byte[]> RawReceived
        {
            get
            {
                lock (gate)
                    return rawReceived.ToList();
            }
        }

        public IReadOnlyList<LinkCloseReason> Closes
        {
            get
            {
                lock (gate)
                    return closes.ToList();
            }
        }

        public bool WaitClosed(int ms = 5000)
        {
            lock (gate)
            {
                long end = Environment.TickCount64 + ms;
                while (closes.Count == 0)
                {
                    long left = end - Environment.TickCount64;
                    if (left <= 0)
                        return false;
                    Monitor.Wait(gate, (int)Math.Min(left, 50));
                }
                return true;
            }
        }

        public LinkCloseReason LastClose
        {
            get
            {
                lock (gate)
                    return closes.Count > 0 ? closes[closes.Count - 1] : LinkCloseReason.None;
            }
        }

        /// <summary>The first message of type T (matching <paramref name="where"/>) that has arrived, or null.</summary>
        public T Find<T>(Func<T, bool> where = null) where T : ClusterMessage
        {
            lock (gate)
                return received.OfType<T>().FirstOrDefault(m => where == null || where(m));
        }

        public IReadOnlyList<T> All<T>(Func<T, bool> where = null) where T : ClusterMessage
        {
            lock (gate)
                return received.OfType<T>().Where(m => where == null || where(m)).ToList();
        }

        public T Wait<T>(Func<T, bool> where = null, int ms = 8000) where T : ClusterMessage
        {
            lock (gate)
            {
                long end = Environment.TickCount64 + ms;
                while (true)
                {
                    T m = received.OfType<T>().FirstOrDefault(x => where == null || where(x));
                    if (m != null)
                        return m;
                    long left = end - Environment.TickCount64;
                    if (left <= 0)
                        return null;
                    Monitor.Wait(gate, (int)Math.Min(left, 50));
                }
            }
        }

        /// <summary>The Response for a request id (also one carried by a Resolved that says Executed). Null on timeout.</summary>
        public LinkResponse WaitResponse(ulong id, int ms = 8000)
        {
            lock (gate)
            {
                long end = Environment.TickCount64 + ms;
                while (true)
                {
                    LinkResponse r = received.OfType<LinkResponse>().FirstOrDefault(x => x.RequestId == id);
                    if (r != null)
                        return r;
                    long left = end - Environment.TickCount64;
                    if (left <= 0)
                        return null;
                    Monitor.Wait(gate, (int)Math.Min(left, 50));
                }
            }
        }

        public IReadOnlyList<LinkResponse> ResponsesFor(ulong id) => All<LinkResponse>(r => r.RequestId == id);

        /// <summary>Sends a request and waits for its response.</summary>
        public LinkResponse Call(RpcBody body, uint deadlineMs = 5000, int waitMs = 8000)
        {
            ulong id = Request(body, deadlineMs);
            return WaitResponse(id, waitMs);
        }

        public LinkResolved ResolveAndWait(ulong id, RpcOp op, int ms = 8000)
        {
            int before = All<LinkResolved>(r => r.RequestId == id).Count;
            Resolve(id, op);
            long end = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < end)
            {
                IReadOnlyList<LinkResolved> l = All<LinkResolved>(r => r.RequestId == id);
                if (l.Count > before)
                    return l[before];
                Thread.Sleep(5);
            }
            return null;
        }

        public void Dispose()
        {
            try
            {
                Disconnect();
            }
            catch (Exception)
            {
            }
        }

        // ====================================================================== helpers for building requests from what the hub answered
        /// <summary>The grant a successful AcquireLease/AcceptTransfer/AbortTransfer response carries.</summary>
        public static LinkGrant GrantOf(LinkResponse r)
        {
            if (r == null || r.Outcome != RpcOutcome.Executed || r.Status != DbStatus.Ok || !(r.Body is RpcGrantResult g))
                throw new InvalidOperationException("not a successful grant response: " + Describe(r));
            return g.Grant;
        }

        /// <summary>The token a node writes with, taken from a grant.</summary>
        public static LinkToken TokenOf(LinkGrant g) => LinkToken.FromLeaseToken(g.Token);

        public static SaveSet Set(string nonce, params KeyValuePair<string, string>[] sections)
        {
            var s = new SaveSet { Nonce = nonce };
            foreach (KeyValuePair<string, string> kv in sections)
                s.Sections[kv.Key] = kv.Value;
            return s;
        }

        public static KeyValuePair<string, string> Sec(string name, string text) => new KeyValuePair<string, string>(name, text);

        public static string Describe(LinkResponse r) => r == null ? "(no response)" : r.Outcome + "/" + r.Status + "/" + r.Refuse;
    }
}
