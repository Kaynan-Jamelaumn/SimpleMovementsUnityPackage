#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>The listener of the hub: told about authenticated links, on the LINK's reader thread (one thread per link: a callback for one link never overlaps another callback for the same link).</summary>
    public interface ILinkListener
    {
        /// <summary>
        /// The node was ADMITTED (<see cref="INodeAdmitter.Admit"/> accepted it) and, normally, the Welcome was sent: the link may be used (<see cref="ILink.Send"/>). A link that ends after an accepted Admit but before the Welcome could be
        /// delivered (the peer vanished, a newer link superseded it, the hub began to stop, the Welcome was invalid) still gets this call, immediately followed by <see cref="OnLinkClosed"/>, with <see cref="ILink.IsOpen"/> false and
        /// <see cref="ILink.Send"/> answering Closed: whatever the admitter recorded (a registered incarnation, a "live node" entry) is then undone by the same callback that undoes it for every other link.
        /// </summary>
        void OnLinkOpen(ILink link);

        /// <summary>A complete message arrived (its own array).</summary>
        void OnMessage(ILink link, byte[] message);

        /// <summary>The link ended. Called exactly once for every link for which <see cref="OnLinkOpen"/> was called (every link the admitter accepted), after the transport stopped using it.</summary>
        void OnLinkClosed(ILink link, LinkCloseReason reason);
    }

    /// <summary>What the hub knows about a node whose proof just verified.</summary>
    public sealed class AuthenticatedNode
    {
        public ulong LinkId;
        public string NodeId = "";
        public NodeRole Role;
        public uint Serial;
        /// <summary>The key id the node's proof was made with (it is loaded; see <see cref="KidIsCurrent"/>).</summary>
        public string Kid = "";
        public bool KidIsCurrent;
        public string BuildId = "";
        public string IncarnationId = "";
        public ulong ClaimedGeneration;
        /// <summary>The allow-list entry as it was when the node authenticated.</summary>
        public NodeEntry Entry;
        /// <summary>The <see cref="AddressKey"/> key of the source address (never the raw address).</summary>
        public string RemoteKey = "";
    }

    /// <summary>What the hub decided for a node that authenticated (see <see cref="INodeAdmitter"/>). The transport adds the node session id and the message size limit.</summary>
    public sealed class WelcomeInfo
    {
        public ulong Generation;
        public bool Resumed;
        public uint TLeaseMs;
        public uint TRenewMs;
        public uint THbMs;
        public uint TRpcMs;
        /// <summary>IGNORED: the transport announces <see cref="LinkAcl.Version"/> itself (the ACL version is a property of the code, not of an admission).</summary>
        public uint AclVersion;
        public string HubInstanceId = "";
        public ulong AckedUpTo;
    }

    public sealed class NodeAdmission
    {
        public bool Accepted { get; private set; }
        public RejectReason Reason { get; private set; }
        public WelcomeInfo Welcome { get; private set; }

        public static NodeAdmission Accept(WelcomeInfo welcome) => new NodeAdmission { Accepted = true, Welcome = welcome };

        /// <summary><see cref="RejectReason.Busy"/>, <see cref="RejectReason.Fenced"/> or <see cref="RejectReason.Maintenance"/> (the others belong to the transport).</summary>
        public static NodeAdmission Refuse(RejectReason reason) => new NodeAdmission { Accepted = false, Reason = reason };
    }

    /// <summary>
    /// Decides whether an authenticated node is taken: the hub registers the node's incarnation here (<c>RegisterIncarnation</c>) and answers with the generation and the timing, or refuses (busy, fenced, maintenance).
    /// Called on the link's own thread after the node proved its identity and after any older link for the same node id has finished closing.
    /// </summary>
    public interface INodeAdmitter
    {
        /// <summary>
        /// The decision: registers the incarnation (it can bump a generation and void leases) and answers with the Welcome, or refuses. Called once per link, on the link's own thread, AFTER any older link for the same node id has finished
        /// closing and never for a link that was already superseded or stopped while it waited. An accepted admission is always followed by <see cref="ILinkListener.OnLinkClosed"/> for that link.
        /// </summary>
        NodeAdmission Admit(AuthenticatedNode node);

        /// <summary>
        /// A SIDE-EFFECT-FREE pre-check, asked only when the node id already has a live link and BEFORE that link is evicted: null = no objection, otherwise the refusal <see cref="Admit"/> would give (a stale generation: Fenced). A newcomer that
        /// would be refused (a zombie process holding a valid secret) must not knock the live link off the hub; only one that passes this may supersede it.
        /// </summary>
        NodeAdmission Screen(AuthenticatedNode node);
    }

    /// <summary>The per-source connect budget (the hub's accept loop uses one; public so that its bound can be tested): one token bucket per source key, in a table that holds at most <c>maxKeys</c> sources (the least recently used is forgotten), so inventing source keys cannot grow it.</summary>
    public sealed class SourceRateTable
    {
        private sealed class Entry
        {
            public string Key;
            public double Tokens;
            public long Last;
        }

        private readonly int maxKeys;
        private readonly double capacity;
        private readonly double perMs;
        private readonly Dictionary<string, LinkedListNode<Entry>> map = new Dictionary<string, LinkedListNode<Entry>>(StringComparer.Ordinal);
        private readonly LinkedList<Entry> recent = new LinkedList<Entry>();
        private readonly object gate = new object();

        public SourceRateTable(double burst, double perSecond, int maxKeys)
        {
            capacity = burst;
            perMs = perSecond / 1000.0;
            this.maxKeys = maxKeys;
        }

        public int Count
        {
            get
            {
                lock (gate)
                    return map.Count;
            }
        }

        public bool TryTake(string key, long nowMs)
        {
            lock (gate)
            {
                if (map.TryGetValue(key, out LinkedListNode<Entry> node))
                {
                    recent.Remove(node);
                    recent.AddFirst(node);
                    Entry e = node.Value;
                    if (nowMs > e.Last)
                    {
                        e.Tokens = Math.Min(capacity, e.Tokens + (nowMs - e.Last) * perMs);
                        e.Last = nowMs;
                    }
                    if (e.Tokens < 1.0)
                        return false;
                    e.Tokens -= 1.0;
                    return true;
                }
                if (map.Count >= maxKeys)
                {
                    LinkedListNode<Entry> oldest = recent.Last;
                    recent.RemoveLast();
                    map.Remove(oldest.Value.Key);
                }
                var fresh = new LinkedListNode<Entry>(new Entry { Key = key, Tokens = capacity - 1.0, Last = nowMs });
                recent.AddFirst(fresh);
                map[key] = fresh;
                return true;
            }
        }
    }

    /// <summary>
    /// The hub's side of the secure node link: ONE dedicated accept thread, one reader thread (and, once authenticated, one writer thread) per link, all cooperative (short poll timeouts and stop flags: no Abort, no Interrupt, nothing relies on
    /// Close() waking a blocked call).
    /// <para><b>What a connection goes through.</b> (1) At accept, BEFORE a byte is read: the source address must be an address and inside the networks of some non-revoked node of the allow-list (IPv4, IPv6 and IPv4-mapped IPv6 are
    /// normalised the same way); the per-source connect bucket must have a token; fewer than <see cref="SecureTcpOptions.MaxUnauthenticated"/> sockets may be unauthenticated and fewer than <see cref="SecureTcpOptions.MaxLinks"/>
    /// in all; anything else is closed at once and counted. (2) The secure handshake (a hello of exactly the right size, for a key the hub holds, with the prologue of one of the roles) under a 3 second receive timeout per frame and a
    /// frame cap per state. (3) The NodeHello, which must be the first record: node id, role, serial, kid, source address and proof are checked (<see cref="NodeAuthenticator"/>), every failure is ONE generic <c>Reject{Auth}</c> on the wire
    /// and a detailed label in the metric and the log. (4) A second live link for the same node id SUPERSEDES the first: the old one is closed and has finished closing before the new one is admitted. (5) The
    /// <see cref="INodeAdmitter"/> decides, the Welcome is sent, <see cref="ILinkListener.OnLinkOpen"/> runs. (6) The message layer. A revoked node (or one whose role or serial changed) loses its link on the next record or idle poll.</para>
    /// </summary>
    public sealed class SecureTcpServer : IDisposable
    {
        private readonly SecureTcpOptions options;
        private readonly NodeAllowListHolder allowList;
        private readonly NodeAuthenticator authenticator;
        private readonly ILinkListener listener;
        private readonly INodeAdmitter admitter;
        private readonly ClusterDiagnostics diag;
        private readonly Func<long> nowMs;
        private readonly SecureResponder[] responders;
        private readonly SourceRateTable connects;
        private readonly SourceRateTable perNode;
        private readonly Dictionary<string, int> unauthBySource = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly IPAddress bindAddress;
        private readonly object gate = new object();
        private readonly List<ServerLink> links = new List<ServerLink>();
        private readonly Dictionary<string, ServerLink> live = new Dictionary<string, ServerLink>(StringComparer.Ordinal);
        private Socket listenSocket;
        private volatile IPEndPoint localEndPoint;
        private Thread acceptThread;
        private volatile bool stopping;
        private bool started;
        private bool disposed;
        private int unauthenticated;
        private long nextLinkId;
        private int liveThreads;
        private int peakThreads;

        public SecureTcpServer(SecureTcpOptions options, ServerIdentity identity, NodeAllowListHolder allowList, ClusterSecrets secrets, ILinkListener listener, INodeAdmitter admitter, ClusterDiagnostics diagnostics = null, Func<long> nowMs = null)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (secrets == null)
                throw new ArgumentNullException(nameof(secrets));
            this.options = options.Clone();
            this.options.Validate();
            this.allowList = allowList ?? throw new ArgumentNullException(nameof(allowList));
            this.listener = listener ?? throw new ArgumentNullException(nameof(listener));
            this.admitter = admitter ?? throw new ArgumentNullException(nameof(admitter));
            diag = diagnostics ?? new ClusterDiagnostics();
            this.nowMs = nowMs ?? MonotonicClock.Source;
            authenticator = new NodeAuthenticator(secrets);
            if (!this.options.TryGetBindAddress(out bindAddress))
                throw new ArgumentException("SecureTcpOptions.BindAddress must be an IP address (IPv4 or IPv6 literal).");
            if (!SecureTcpOptions.IsPrivateBindAddress(bindAddress) && !this.options.AllowPublicBind)
                throw new InvalidOperationException("The hub refuses to listen on a public or unspecified address (" + this.options.BindAddress + ") unless AllowPublicBind is set: bind to a private address, or declare it.");
            responders = new SecureResponder[NodeRoles.All.Length];
            for (int i = 0; i < responders.Length; i++)
                responders[i] = new SecureResponder(identity.Accepted, NodeRoles.Prologue(NodeRoles.All[i]));
            connects = new SourceRateTable(this.options.ConnectBurstPerSource, this.options.ConnectPerSecondPerSource, this.options.MaxTrackedSources);
            perNode = new SourceRateTable(this.options.ConnectBurstPerNode, this.options.ConnectPerSecondPerNode, this.options.MaxTrackedSources);
        }

        public ClusterDiagnostics Diagnostics => diag;

        /// <summary>A COPY of the validated options: the accept loop and every link thread read the real ones live, so a caller must not be able to change them after <see cref="SecureTcpOptions.Validate"/> ran.</summary>
        public SecureTcpOptions Options => options.Clone();

        internal SecureTcpOptions LiveOptions => options;

        /// <summary>The address and port the hub listens on (valid after <see cref="Start"/>, and still readable after <see cref="Dispose"/>).</summary>
        public IPEndPoint LocalEndPoint => localEndPoint;

        /// <summary>Links that completed the handshake and are open.</summary>
        public int LinkCount
        {
            get
            {
                lock (gate)
                {
                    int n = 0;
                    foreach (ServerLink l in live.Values)
                        if (l.IsOpen)
                            n++;
                    return n;
                }
            }
        }

        /// <summary>Sockets (and threads) that have not authenticated yet.</summary>
        public int UnauthenticatedCount => Volatile.Read(ref unauthenticated);

        /// <summary>All sockets that have a thread: unauthenticated and authenticated.</summary>
        public int ConnectionCount
        {
            get
            {
                lock (gate)
                    return links.Count;
            }
        }

        /// <summary>Threads of this server that are running now (the accept thread, the link threads and the writers).</summary>
        public int LiveThreadCount => Volatile.Read(ref liveThreads);

        public int PeakThreadCount => Volatile.Read(ref peakThreads);

        /// <summary>Source addresses the connect bucket remembers (bounded).</summary>
        public int TrackedSources => connects.Count;

        internal bool Stopping => stopping;

        internal NodeAllowListHolder AllowList => allowList;

        public void Start()
        {
            lock (gate)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(SecureTcpServer));
                if (started)
                    throw new InvalidOperationException("The server was already started.");
                started = true;
            }
            if (!SecureTcpOptions.IsPrivateBindAddress(bindAddress))
                diag.NoteAsync(LogLevel.Warn, "public_bind", "the hub listens on a public or unspecified address: the allow-list's networks are the only filter below the secure channel, so firewall the port to the node hosts");
            var socket = new Socket(bindAddress.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                if (bindAddress.AddressFamily == AddressFamily.InterNetworkV6 && bindAddress.Equals(IPAddress.IPv6Any))
                    socket.DualMode = true;
                socket.Bind(new IPEndPoint(bindAddress, options.Port));
                socket.Listen(options.Backlog);
                socket.Blocking = false;
            }
            catch (Exception)
            {
                socket.Close();
                throw;
            }
            listenSocket = socket;
            localEndPoint = (IPEndPoint)socket.LocalEndPoint;
            acceptThread = new Thread(AcceptLoop, 512 * 1024) { IsBackground = true, Name = "SM-Hub-Accept" };
            acceptThread.Start();
        }

        /// <summary>The live link of a node, if it has one.</summary>
        public bool TryGetLink(string nodeId, out ILink link)
        {
            link = null;
            if (nodeId == null)
                return false;
            lock (gate)
            {
                if (live.TryGetValue(nodeId, out ServerLink l) && l.IsOpen)
                {
                    link = l;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Closes the live link of a node (a revocation, a fence). False when it has none.</summary>
        public bool CloseNode(string nodeId, LinkCloseReason reason)
        {
            if (!TryGetLink(nodeId, out ILink link))
                return false;
            link.Close(reason);
            return true;
        }

        /// <summary>The live links (authenticated), a copy.</summary>
        public IReadOnlyList<ILink> SnapshotLinks()
        {
            lock (gate)
            {
                var list = new List<ILink>(live.Count);
                foreach (ServerLink l in live.Values)
                    if (l.IsOpen)
                        list.Add(l);
                return list;
            }
        }

        // ------------------------------------------------------------------ the accept thread
        private void AcceptLoop()
        {
            int acceptFailures = 0;
            ThreadStarted();
            try
            {
                while (!stopping)
                {
                    try
                    {
                        if (!listenSocket.Poll(options.PollIntervalMs * 1000, SelectMode.SelectRead))
                            continue;
                        Socket accepted;
                        try
                        {
                            accepted = listenSocket.Accept();
                            acceptFailures = 0;
                        }
                        catch (SocketException)
                        {
                            // the client went away between the poll and the accept, or a transient error; a PERSISTENT one (no descriptors left: the connection stays queued and the poll says "readable" again at once)
                            // must not turn this thread into a busy loop: after the first failure in a row, pause
                            if (++acceptFailures > 1)
                            {
                                Thread.Sleep(Math.Min(100, 10 * acceptFailures));
                                if (acceptFailures == 2 || acceptFailures % 100 == 0)
                                    diag.NoteAsync(LogLevel.Error, "accept_error", "accept keeps failing (descriptors exhausted?): pausing between attempts");
                            }
                            continue;
                        }
                        HandleAccepted(accepted);
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    catch (Exception e)
                    {
                        diag.NoteAsync(LogLevel.Error, "accept_fault", "the accept loop caught an exception and carries on", "type", e.GetType().Name);
                        Thread.Sleep(10);
                    }
                }
            }
            finally
            {
                ThreadExited();
            }
        }

        private void HandleAccepted(Socket socket)
        {
            IPEndPoint remote = null;
            try
            {
                remote = socket.RemoteEndPoint as IPEndPoint;
            }
            catch (Exception)
            {
            }
            if (remote == null || remote.Address == null)
            {
                Refuse(socket, NodeRejectReason.Address, AddressKey.UnknownKey);
                return;
            }
            IPAddress ip = remote.Address;
            if (ip.AddressFamily == AddressFamily.InterNetworkV6 && ip.IsIPv4MappedToIPv6)
                ip = ip.MapToIPv4();
            AddressInfo info = AddressKey.Parse(ip.ToString());
            if (info.Kind == AddressKind.Unknown || !allowList.Current.AllowsAddress(ip))
            {
                Refuse(socket, NodeRejectReason.Address, info.Key);
                return;
            }
            if (stopping)
            {
                Refuse(socket, NodeRejectReason.Stopping, info.Key);
                return;
            }
            // The per-source bucket. A source whose bucket is empty is NOT turned away blindly (an honest sibling process behind the same address would be): it is admitted on PROBATION, with the
            // same caps, and must name itself (the NodeHello) within ProbationMs; the per-node bucket then decides. A flood from the address costs the hub only the slots of the probation window.
            bool hasToken = connects.TryTake(info.Key, nowMs());
            ServerLink link = null;
            NodeRejectReason refuse = NodeRejectReason.None;
            lock (gate)
            {
                unauthBySource.TryGetValue(info.Key, out int heldBySource);
                int perSource = Math.Min(options.MaxUnauthenticatedPerSource, options.MaxUnauthenticated);
                if (links.Count >= options.MaxLinks)
                    refuse = NodeRejectReason.LinkLimit;
                else
                {
                    bool sourceFull = heldBySource >= perSource;
                    bool totalFull = Volatile.Read(ref unauthenticated) >= options.MaxUnauthenticated;
                    if (sourceFull || totalFull)
                    {
                        // The slots are full. REFUSING the newcomer would let whoever holds them keep an honest node out for ever (a silent socket needs no secret: open them as they close). Instead the socket that has told us the LEAST (it has not even said
                        // who it is) and waited the longest is let go, so the slots belong to whoever is actually completing the handshake; a socket that has named itself is never evicted.
                        ServerLink victim = PickEvictionVictim(info.Key, sourceFull);
                        if (victim != null)
                        {
                            victim.Evict();
                            unauthBySource.TryGetValue(info.Key, out heldBySource);
                            sourceFull = heldBySource >= perSource;
                            totalFull = Volatile.Read(ref unauthenticated) >= options.MaxUnauthenticated;
                        }
                    }
                    if (sourceFull)
                        refuse = hasToken ? NodeRejectReason.UnauthLimit : NodeRejectReason.ConnectRate;
                    else if (totalFull)
                        refuse = NodeRejectReason.UnauthLimit;
                    else
                    {
                        Interlocked.Increment(ref unauthenticated);
                        unauthBySource[info.Key] = heldBySource + 1;
                        link = new ServerLink(this, socket, (ulong)Interlocked.Increment(ref nextLinkId), ip, info.Key, !hasToken, nowMs());
                        links.Add(link);
                    }
                }
            }
            if (link == null)
            {
                Refuse(socket, refuse, info.Key);
                return;
            }
            try
            {
                link.Start();
            }
            catch (Exception)
            {
                // could not make a thread: undo
                link.AbandonBeforeStart();
                Refuse(socket, NodeRejectReason.LinkLimit, info.Key);
            }
        }

        /// <summary>
        /// The unauthenticated socket to let go of so that a newcomer can be admitted (the caller holds <c>gate</c>): never one that has named itself; among the others the one that has made the LEAST progress, then the oldest. When the newcomer's own source is
        /// at its limit the victim is one of that source's (nobody else is blamed for it); when the total is full it is one of the source that holds the MOST slots.
        /// </summary>
        private ServerLink PickEvictionVictim(string newcomerKey, bool bySource)
        {
            string biggest = newcomerKey;
            if (!bySource)
            {
                int most = -1;
                foreach (KeyValuePair<string, int> kv in unauthBySource)
                    if (kv.Value > most)
                    {
                        most = kv.Value;
                        biggest = kv.Key;
                    }
            }
            ServerLink victim = null;
            foreach (ServerLink l in links)
            {
                if (l.HasFinished || l.Stage >= ServerLink.StageNamed || !string.Equals(l.RemoteKey, biggest, StringComparison.Ordinal))
                    continue;
                if (victim == null || l.Stage < victim.Stage || (l.Stage == victim.Stage && l.AcceptedAtMs < victim.AcceptedAtMs))
                    victim = l;
            }
            return victim;
        }

        private void Refuse(Socket socket, NodeRejectReason reason, string key)
        {
            diag.RejectedAsync(reason, key); // never writes to a sink on this thread beyond a bounded hand-off
            try
            {
                socket.LingerState = new LingerOption(true, 0); // a reset: the descriptor is released at once, no state is kept for a flood
            }
            catch (Exception)
            {
            }
            try
            {
                socket.Close(0);
            }
            catch (Exception)
            {
            }
        }

        // ------------------------------------------------------------------ services for the links
        internal ILinkListener Listener => listener;
        internal INodeAdmitter Admitter => admitter;
        internal NodeAuthenticator Authenticator => authenticator;
        internal SecureResponder[] Responders => responders;
        internal long NowMs() => nowMs();

        internal void ThreadStarted()
        {
            int now = Interlocked.Increment(ref liveThreads);
            int peak;
            while (now > (peak = Volatile.Read(ref peakThreads)) && Interlocked.CompareExchange(ref peakThreads, now, peak) != peak)
            {
            }
        }

        internal void ThreadExited() => Interlocked.Decrement(ref liveThreads);

        internal void ReleaseUnauthenticated(string sourceKey)
        {
            Interlocked.Decrement(ref unauthenticated);
            lock (gate)
            {
                if (unauthBySource.TryGetValue(sourceKey, out int n))
                {
                    if (n <= 1)
                        unauthBySource.Remove(sourceKey);
                    else
                        unauthBySource[sourceKey] = n - 1;
                }
            }
        }

        /// <summary>The per-(source address, claimed node id) connect bucket: false when this address has used up the node's budget.</summary>
        internal bool TakeNodeToken(string sourceKey, string nodeId) => perNode.TryTake(sourceKey + "|" + nodeId, nowMs());

        /// <summary>Is another link for this node id live right now (the one a newcomer would supersede)?</summary>
        internal bool HasLiveLink(string nodeId, ServerLink except)
        {
            lock (gate)
                return live.TryGetValue(nodeId, out ServerLink l) && l != except && !l.HasFinished;
        }

        /// <summary>Registers <paramref name="link"/> as THE live link of its node and returns the link it replaces (or null).</summary>
        internal ServerLink Claim(ServerLink link)
        {
            lock (gate)
            {
                live.TryGetValue(link.Node.NodeId, out ServerLink old);
                live[link.Node.NodeId] = link;
                return old;
            }
        }

        /// <summary>Gives the slot back to <paramref name="old"/> (the new link could not take over), or frees it when nothing is left.</summary>
        internal void Unclaim(ServerLink link, ServerLink old)
        {
            if (link.Node == null)
                return;
            lock (gate)
            {
                if (live.TryGetValue(link.Node.NodeId, out ServerLink current) && current == link)
                {
                    if (old != null && !old.HasFinished)
                        live[link.Node.NodeId] = old;
                    else
                        live.Remove(link.Node.NodeId);
                }
            }
        }

        internal void Forget(ServerLink link)
        {
            lock (gate)
            {
                links.Remove(link);
                if (link.Node != null && live.TryGetValue(link.Node.NodeId, out ServerLink current) && current == link)
                    live.Remove(link.Node.NodeId);
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                    return;
                disposed = true;
            }
            stopping = true;
            long deadline = nowMs() + options.StopTimeoutMs;
            Thread a = acceptThread;
            if (a != null)
                a.Join(options.StopTimeoutMs);
            Socket s = listenSocket;
            if (s != null)
            {
                try
                {
                    s.Close(0);
                }
                catch (Exception)
                {
                }
            }
            List<ServerLink> snapshot;
            lock (gate)
                snapshot = new List<ServerLink>(links);
            foreach (ServerLink l in snapshot)
                l.RequestClose(LinkCloseReason.HubStopping);
            foreach (ServerLink l in snapshot)
                l.Join((int)Math.Max(100, deadline - nowMs()));
        }
    }

    /// <summary>One accepted connection of the hub: a pre-authentication phase and, once the node proved itself, an authenticated link. Created and run by <see cref="SecureTcpServer"/>.</summary>
    public sealed class ServerLink : ILink
    {
        private readonly SecureTcpServer server;
        private readonly SecureTcpOptions options;
        private readonly Socket socket;
        private readonly IPAddress remoteIp;
        private readonly string addressKey;
        private readonly Thread thread;
        private readonly ManualResetEventSlim finished = new ManualResetEventSlim(false);
        private LinkIo io;
        private LinkCore core;
        private volatile bool abort;
        private int abortReason;
        private volatile bool opened;
        private volatile bool probation;
        private int unauthReleased;
        private readonly long acceptedMs;
        private volatile int stage;

        /// <summary>How far the pre-authentication phase has got: 0 = nothing valid yet, 1 = the channel hello was answered, 2 = the node named itself (its NodeHello was read).</summary>
        internal int Stage => stage;
        internal const int StageNamed = 2;
        internal long AcceptedAtMs => acceptedMs;

        /// <summary>The accept loop needs this slot for a socket that is getting on with the handshake: this one is closed and its slot is given back at once (its own thread then ends without releasing it again).</summary>
        internal void Evict()
        {
            server.Diagnostics.RejectedAsync(NodeRejectReason.UnauthLimit, addressKey);
            RequestClose(LinkCloseReason.ReadFailed);
            ReleaseUnauth();
        }

        internal ServerLink(SecureTcpServer server, Socket socket, ulong id, IPAddress remoteIp, string addressKey, bool probation, long acceptedMs)
        {
            this.server = server;
            options = server.LiveOptions;
            this.probation = probation;
            this.acceptedMs = acceptedMs;
            this.socket = socket;
            LinkId = id;
            this.remoteIp = remoteIp;
            this.addressKey = addressKey;
            thread = new Thread(Run, 1024 * 1024) { IsBackground = true, Name = "SM-Hub-Link-" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        }

        public ulong LinkId { get; }

        public AuthenticatedNode Node { get; private set; }

        public string NodeId => Node != null ? Node.NodeId : "";

        public bool IsOpen => opened && core != null && !core.IsClosing;

        public long QueuedBytes => core != null ? core.Sender.QueuedBytes : 0;

        public int QueuedMessages => core != null ? core.Sender.QueuedMessages : 0;

        public LinkCloseReason CloseReason => core != null ? core.Reason : (LinkCloseReason)Volatile.Read(ref abortReason);

        /// <summary>The source address key (<see cref="AddressKey"/>).</summary>
        public string RemoteKey => addressKey;

        internal bool HasFinished => finished.IsSet;

        public EnqueueResult Send(byte[] message, LinkPriority priority)
        {
            LinkCore c = core;
            if (c == null || !opened)
                return EnqueueResult.Closed;
            return c.Send(message, priority);
        }

        public void Close(LinkCloseReason reason) => RequestClose(reason);

        public void CloseAfterFlush(LinkCloseReason reason, int flushMs)
        {
            LinkCore c = core;
            if (c == null || !opened)
            {
                RequestClose(reason);
                return;
            }
            c.CloseAfterFlush(reason, flushMs);
        }

        internal void RequestClose(LinkCloseReason reason)
        {
            Interlocked.CompareExchange(ref abortReason, (int)reason, 0);
            abort = true;
            LinkCore c = core;
            if (c != null)
                c.TryClose(reason);
        }

        internal void Start()
        {
            thread.Start();
        }

        /// <summary>The thread could not be started: release what the accept loop reserved.</summary>
        internal void AbandonBeforeStart()
        {
            ReleaseUnauth();
            server.Forget(this);
            finished.Set();
        }

        internal bool WaitFinished(int ms) => finished.Wait(ms);

        internal void Join(int ms)
        {
            if (thread.IsAlive && thread != Thread.CurrentThread)
                thread.Join(ms);
        }

        private void ReleaseUnauth()
        {
            if (Interlocked.Exchange(ref unauthReleased, 1) == 0)
                server.ReleaseUnauthenticated(addressKey);
        }

        // ------------------------------------------------------------------ the thread of the link
        private void Run()
        {
            server.ThreadStarted();
            var assembler = new FrameAssembler(LinkLimits.AwaitHelloFrameMax);
            SecureSession session = null;
            try
            {
                io = new LinkIo(socket);
                if (!Handshake(assembler, out session))
                    return;
                RunAuthenticated(assembler);
            }
            catch (Exception e)
            {
                server.Diagnostics.NoteAsync(LogLevel.Error, "link_fault", "a node link thread caught an exception and ended the link", "type", e.GetType().Name);
                if (core != null)
                    core.TryClose(LinkCloseReason.ReadFailed);
            }
            finally
            {
                try
                {
                    Finish(session);
                }
                finally
                {
                    server.ThreadExited();
                }
            }
        }

        private void Finish(SecureSession session)
        {
            if (core != null)
                core.Teardown(options.StopTimeoutMs);
            else
            {
                try
                {
                    session?.Dispose();
                }
                catch (Exception)
                {
                }
                if (io != null)
                    io.CloseNow();
                else
                {
                    try
                    {
                        socket.Close(0);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            ReleaseUnauth();
            if (opened)
            {
                LinkCloseReason reason = core.Reason;
                server.Diagnostics.LinkClosedAsync(reason, NodeId, (long)LinkId);
                try
                {
                    server.Listener.OnLinkClosed(this, reason);
                }
                catch (Exception e)
                {
                    server.Diagnostics.NoteAsync(LogLevel.Error, "listener_fault", "OnLinkClosed threw", "type", e.GetType().Name);
                }
            }
            server.Forget(this);
            finished.Set();
        }

        private bool ShouldAbort() => abort || server.Stopping;

        /// <summary>
        /// Waits for the next pre-authentication frame. ONE absolute deadline serves the whole pre-authentication phase (from accept to the verified proof: spec C1 "3 s receive timeout until the node proof verified"); a connection on
        /// PROBATION (its source had no connect token) has the shorter probation deadline until its NodeHello has been read. NoData = the deadline passed.
        /// </summary>
        private IoRead ReadPre(FrameAssembler assembler, out byte[] frame)
        {
            frame = null;
            long deadline = acceptedMs + options.PreAuthTimeoutMs;
            if (probation)
                deadline = Math.Min(deadline, acceptedMs + options.ProbationMs);
            while (true)
            {
                if (ShouldAbort())
                    return IoRead.Failed;
                long remaining = deadline - server.NowMs();
                if (remaining <= 0)
                    return IoRead.NoData;
                IoRead status = io.ReadFrame(assembler, (int)Math.Min(options.PollIntervalMs, remaining), out frame);
                if (status != IoRead.NoData)
                    return status;
            }
        }

        /// <summary>Counts why a pre-authentication read ended without a frame: a probation socket that did not get to its NodeHello is a refusal for the CONNECT RATE, anything else is a timeout or a handshake failure.</summary>
        private void CountFailedRead(IoRead status)
        {
            if (server.Stopping)
                server.Diagnostics.RejectedAsync(NodeRejectReason.Stopping, addressKey);
            else if (probation)
                server.Diagnostics.RejectedAsync(NodeRejectReason.ConnectRate, addressKey);
            else
                server.Diagnostics.RejectedAsync(status == IoRead.NoData ? NodeRejectReason.Timeout : NodeRejectReason.Handshake, addressKey);
        }

        private bool WritePre(byte[] wire) => io.WriteAll(wire, options.PreAuthTimeoutMs, options.PollIntervalMs, ShouldAbort) == IoWrite.Ok;

        /// <summary>A refusal before authentication finished: counts it, optionally answers, and closes politely.</summary>
        private void Refuse(NodeRejectReason reason, byte[] clearAnswer = null, byte[] sealedAnswer = null, SecureSession session = null)
        {
            server.Diagnostics.RejectedAsync(reason, addressKey, Node != null ? Node.NodeId : null);
            try
            {
                if (clearAnswer != null)
                    WritePre(Framing.Wrap(clearAnswer));
                else if (sealedAnswer != null && session != null)
                    WritePre(Framing.Wrap(session.Seal(sealedAnswer)));
            }
            catch (Exception)
            {
            }
            io.LingerClose(250, options.PollIntervalMs);
        }

        // ------------------------------------------------------------------ phase 1: the handshake and the node's proof
        private bool Handshake(FrameAssembler assembler, out SecureSession session)
        {
            session = null;
            // ---- the hello (a frame of exactly SecureChannelProtocol.HelloSize bytes, for a key we hold, of this version)
            IoRead status = ReadPre(assembler, out byte[] hello);
            if (status != IoRead.Frame)
            {
                CountFailedRead(status);
                io.CloseNow();
                return false;
            }
            if (hello.Length != SecureChannelProtocol.HelloSize || hello[0] != SecureChannelProtocol.TypeHello)
            {
                Refuse(NodeRejectReason.Handshake);
                return false;
            }
            stage = 1;
            if (hello[1] != SecureChannelProtocol.VersionByte)
            {
                Refuse(NodeRejectReason.Version, new[] { SecureChannelProtocol.TypeOutdated });
                return false;
            }
            if (!server.Responders[0].HoldsKeyOf(hello, 0))
            {
                Refuse(NodeRejectReason.Handshake, new[] { SecureChannelProtocol.TypeReject });
                return false;
            }
            NodeRole prologueRole = NodeRole.None;
            byte[] reply = null;
            for (int i = 0; i < server.Responders.Length; i++)
            {
                if (server.Responders[i].TryAccept(hello, out reply, out session))
                {
                    prologueRole = NodeRoles.All[i];
                    break;
                }
            }
            if (session == null)
            {
                Refuse(NodeRejectReason.Handshake, new[] { SecureChannelProtocol.TypeReject });
                return false;
            }
            if (!WritePre(Framing.Wrap(reply)))
            {
                Refuse(NodeRejectReason.Handshake);
                return false;
            }

            // ---- the NodeHello: the first sealed record, within 1 KiB
            assembler.MaxBody = LinkLimits.AwaitNodeHelloFrameMax;
            status = ReadPre(assembler, out byte[] sealedHello);
            if (status != IoRead.Frame)
            {
                CountFailedRead(status);
                io.CloseNow();
                return false;
            }
            if (!session.TryOpen(sealedHello, null, out byte[] plain))
            {
                Refuse(NodeRejectReason.Handshake);
                return false;
            }
            NodeHello nodeHello;
            try
            {
                nodeHello = HandshakeCodec.DecodeNodeHello(plain);
            }
            catch (ProtocolException)
            {
                Refuse(NodeRejectReason.Malformed);
                return false;
            }

            stage = StageNamed;
            // ---- the node named itself: the per-(address, node) connect bucket decides (a flood of ONE node's restarts must not starve the others behind the same address; a probation socket needs this to be let in)
            if (!server.TakeNodeToken(addressKey, nodeHello.NodeId))
            {
                Refuse(NodeRejectReason.ConnectRate, null, HandshakeCodec.Encode(new Reject(RejectReason.Busy)), session);
                return false;
            }
            probation = false;

            // ---- who is it? (one generic answer on the wire for every failure)
            NodeAllowListSnapshot snapshot = server.AllowList.Current;
            AuthFailure failure = server.Authenticator.Verify(snapshot, nodeHello, session.ChannelBinding, prologueRole, remoteIp, out NodeEntry entry, out bool kidIsCurrent);
            if (failure != AuthFailure.None)
            {
                Refuse(NodeAuthenticator.MetricReason(failure), null, HandshakeCodec.Encode(new Reject(NodeAuthenticator.WireReason(failure))), session);
                return false;
            }
            // from here on the peer proved its identity: it may be told more
            Node = new AuthenticatedNode
            {
                LinkId = LinkId,
                NodeId = nodeHello.NodeId,
                Role = prologueRole,
                Serial = nodeHello.Serial,
                Kid = nodeHello.Kid,
                KidIsCurrent = kidIsCurrent,
                BuildId = nodeHello.BuildId,
                IncarnationId = nodeHello.IncarnationId,
                ClaimedGeneration = nodeHello.ClaimedGeneration,
                Entry = entry,
                RemoteKey = addressKey,
            };
            ReleaseUnauth();
            core = new LinkCore(options, io, session, options.MaxMessageBytes, options.IdleTimeoutMs, server.NowMs);
            if (abort)
                core.TryClose((LinkCloseReason)Volatile.Read(ref abortReason));
            if (nodeHello.ProtocolVersion != options.ProtocolVersion || !string.Equals(nodeHello.BuildId, options.BuildId, StringComparison.Ordinal))
            {
                Refuse(NodeRejectReason.Version, null, HandshakeCodec.Encode(new Reject(RejectReason.Version)), session);
                return false;
            }

            // ---- a newcomer for a node id that has a LIVE link must not evict it unless the admitter would take the newcomer (a zombie process that holds a valid secret and is Fenced must not knock the live link off)
            if (server.HasLiveLink(Node.NodeId, this))
            {
                NodeAdmission screen;
                try
                {
                    screen = server.Admitter.Screen(Node);
                }
                catch (Exception e)
                {
                    server.Diagnostics.NoteAsync(LogLevel.Error, "admitter_fault", "the node admitter threw", "type", e.GetType().Name);
                    Refuse(NodeRejectReason.Internal, null, HandshakeCodec.Encode(new Reject(RejectReason.Busy)), session);
                    return false;
                }
                if (screen != null && !screen.Accepted)
                {
                    RejectReason wire = screen.Reason == RejectReason.Fenced || screen.Reason == RejectReason.Maintenance ? screen.Reason : RejectReason.Busy;
                    NodeRejectReason metric = wire == RejectReason.Fenced ? NodeRejectReason.Fenced : wire == RejectReason.Maintenance ? NodeRejectReason.Maintenance : NodeRejectReason.Busy;
                    Refuse(metric, null, HandshakeCodec.Encode(new Reject(wire)), session);
                    return false;
                }
            }

            // ---- one live link per node id: this one supersedes the old one, which must have finished before this one is served
            ServerLink old = server.Claim(this);
            if (old != null && old != this)
            {
                old.RequestClose(LinkCloseReason.Superseded);
                if (!old.WaitFinished(options.SupersedeWaitMs))
                {
                    server.Unclaim(this, old);
                    Refuse(NodeRejectReason.Busy, null, HandshakeCodec.Encode(new Reject(RejectReason.Busy)), session);
                    return false;
                }
            }
            if (abort || core.IsClosing)
            {
                // superseded by a still newer link (or the hub began to stop) while this one waited: the admitter is NEVER asked about it (it would register an incarnation for a link that is never served)
                server.Diagnostics.RejectedAsync(abort && CloseReason == LinkCloseReason.Superseded ? NodeRejectReason.Busy : NodeRejectReason.Stopping, addressKey, NodeId);
                io.LingerClose(100, options.PollIntervalMs);
                return false;
            }
            if (server.Stopping)
            {
                Refuse(NodeRejectReason.Stopping, null, HandshakeCodec.Encode(new HandshakeShutdown { Reason = HandshakeShutdownReason.HubStopping }), session);
                return false;
            }

            // ---- the hub decides (RegisterIncarnation, generation, timing)
            NodeAdmission admission;
            try
            {
                admission = server.Admitter.Admit(Node);
            }
            catch (Exception e)
            {
                server.Diagnostics.NoteAsync(LogLevel.Error, "admitter_fault", "the node admitter threw", "type", e.GetType().Name);
                Refuse(NodeRejectReason.Internal, null, HandshakeCodec.Encode(new Reject(RejectReason.Busy)), session);
                return false;
            }
            if (admission == null || (admission.Accepted && admission.Welcome == null))
            {
                Refuse(NodeRejectReason.Internal, null, HandshakeCodec.Encode(new Reject(RejectReason.Busy)), session);
                return false;
            }
            if (!admission.Accepted)
            {
                RejectReason wire = admission.Reason == RejectReason.Fenced || admission.Reason == RejectReason.Maintenance ? admission.Reason : RejectReason.Busy;
                NodeRejectReason metric = wire == RejectReason.Fenced ? NodeRejectReason.Fenced : wire == RejectReason.Maintenance ? NodeRejectReason.Maintenance : NodeRejectReason.Busy;
                Refuse(metric, null, HandshakeCodec.Encode(new Reject(wire)), session);
                return false;
            }

            // ---- from here the admitter has ACCEPTED (it recorded the node): every way out must tell the listener (OnLinkOpen + OnLinkClosed) so that it can undo what Admit did
            if (abort || core.IsClosing)
            {
                // superseded (or the hub is stopping) while the admitter ran: this link is never served
                server.Diagnostics.RejectedAsync(abort && CloseReason == LinkCloseReason.Superseded ? NodeRejectReason.Busy : NodeRejectReason.Stopping, addressKey, NodeId);
                AbandonAdmitted(abort ? (LinkCloseReason)Volatile.Read(ref abortReason) : core.Reason);
                io.LingerClose(100, options.PollIntervalMs);
                return false;
            }
            WelcomeInfo info = admission.Welcome;
            var welcome = new Welcome
            {
                NodeSessionId = LinkId,
                Generation = info.Generation,
                Resumed = info.Resumed,
                TLeaseMs = info.TLeaseMs,
                TRenewMs = info.TRenewMs,
                THbMs = info.THbMs,
                TRpcMs = info.TRpcMs,
                MaxMessageBytes = (uint)options.MaxMessageBytes,
                AclVersion = (uint)LinkAcl.Version,
                HubInstanceId = info.HubInstanceId ?? "",
                AckedUpTo = info.AckedUpTo,
            };
            bool linkProfile = options.MaxMessageBytes == ClusterLimits.MaxMessageBytes;
            if (!(linkProfile ? welcome.TryValidate(out _) : welcome.TryValidateTransportOnly(out _)))
            {
                server.Diagnostics.NoteAsync(LogLevel.Error, "welcome_invalid", "the node admitter returned timing, numbers or an instance id that cannot be sent");
                AbandonAdmitted(LinkCloseReason.ListenerFault);
                Refuse(NodeRejectReason.Internal, null, HandshakeCodec.Encode(new Reject(RejectReason.Busy)), session);
                return false;
            }
            core.IdleTimeoutMs = SecureTcpOptions.EffectiveIdleMs(options.IdleTimeoutMs, info.THbMs, false);
            byte[] sealedWelcome = session.Seal(HandshakeCodec.Encode(welcome));
            if (!WritePre(Framing.Wrap(sealedWelcome)))
            {
                AbandonAdmitted(LinkCloseReason.WriteFailed);
                io.CloseNow();
                server.Diagnostics.RejectedAsync(NodeRejectReason.Timeout, addressKey, NodeId);
                return false;
            }
            return true;
        }

        /// <summary>
        /// The admitter accepted this link but the Welcome could not be delivered (or the link was superseded or stopped first): close the link and tell the listener as for every admitted link, <c>OnLinkOpen</c> then (from
        /// <see cref="Finish"/>) <c>OnLinkClosed</c>, so that whatever <see cref="INodeAdmitter.Admit"/> recorded is undone by the same callback.
        /// </summary>
        private void AbandonAdmitted(LinkCloseReason reason)
        {
            core.TryClose(reason);
            opened = true;
            try
            {
                server.Listener.OnLinkOpen(this);
            }
            catch (Exception e)
            {
                server.Diagnostics.NoteAsync(LogLevel.Error, "listener_fault", "OnLinkOpen threw", "type", e.GetType().Name);
            }
        }

        // ------------------------------------------------------------------ phase 2: the link
        private void RunAuthenticated(FrameAssembler assembler)
        {
            core.StartWriter("SM-Hub-Write-" + LinkId.ToString(System.Globalization.CultureInfo.InvariantCulture), server.ThreadStarted, server.ThreadExited);
            opened = true;
            try
            {
                server.Listener.OnLinkOpen(this);
            }
            catch (Exception e)
            {
                server.Diagnostics.NoteAsync(LogLevel.Error, "listener_fault", "OnLinkOpen threw", "type", e.GetType().Name);
                core.TryClose(LinkCloseReason.ListenerFault);
            }
            if (!core.IsClosing)
                core.RunReader(assembler, message => server.Listener.OnMessage(this, message), Check, e => server.Diagnostics.NoteAsync(LogLevel.Error, "listener_fault", "OnMessage threw", "type", e.GetType().Name));
        }

        private LinkCloseReason Check()
        {
            if (server.Stopping)
                return LinkCloseReason.HubStopping;
            if (!server.AllowList.IsAuthorized(Node.NodeId, Node.Role, Node.Serial, remoteIp))
                return LinkCloseReason.Revoked; // revoked, serial bumped OR the source address left the entry's networks (an operator cuts a host off by any of the three)
            return LinkCloseReason.None;
        }
    }
}
#endif
