#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>What <see cref="HubClient.Send"/> did with a message.</summary>
    public enum HubSendResult
    {
        /// <summary>Queued for the link thread (it is sent when the link has room).</summary>
        Queued = 0,
        /// <summary>There is no link and the message is not one that waits for it (client frames and the like belong to ONE link).</summary>
        LinkDown,
        /// <summary>A bound of the outbound queue was reached: the message was dropped (counted).</summary>
        QueueFull,
        /// <summary>This node's role may not send that message (it would make the hub close the link): refused locally.</summary>
        NotAllowed,
        /// <summary>The message cannot be encoded (a field is invalid or it exceeds what the link carries).</summary>
        Invalid,
        /// <summary>The link is finished for good (fenced, stopping).</summary>
        Terminal,
    }

    /// <summary>One thing the link thread tells the application (private to the pump).</summary>
    internal sealed class HubEvent
    {
        public int Kind;
        public NodeLinkChange Link;
        public NodeRejection Rejection;
        public NodeTerminalEvent Terminal;
        public NodeShutdownRequest Shutdown;
        public ClusterMessage Message;
        public long Bytes;

        public bool IsLinkEvent => Kind == KindLinkUp || Kind == KindLinkDown || Kind == KindRejected;

        public const int KindLinkUp = 1;
        public const int KindLinkDown = 2;
        public const int KindRejected = 3;
        public const int KindTerminal = 4;
        public const int KindShutdown = 5;
        public const int KindMessage = 6;
    }

    /// <summary>
    /// The node's connection to the hub: ONE dedicated background thread owns the link lifecycle, and nothing else touches the socket.
    /// <list type="number">
    /// <item><b>Connect</b> with a timeout, pin the hub's identity key (a mismatch is TERMINAL and loud, never a retry with another key), send the <c>NodeHello</c> with the claimed generation (0 for a process that just started) and this process's incarnation, read
    /// <c>Welcome</c>, <c>Reject</c> or <c>Shutdown</c>. The kinds of refusal are distinguished and surfaced (<see cref="NodeRejection"/>): Version and Auth are counted (a loop of them ends the process, see <see cref="NodeOptions.RefusalLimit"/>), Busy and Maintenance are
    /// retried, <c>Fenced</c> is TERMINAL.</item>
    /// <item><b>Resumed or new generation.</b> The first Welcome gives the process its generation. Every later one must CONTINUE it (same generation, resumed): anything else means the hub no longer treats this process as the one it registered, and it is FENCED (terminal:
    /// the node freezes its players and exits, it never registers again in place).</item>
    /// <item><b>After every Welcome</b>: a <c>NodeReport</c> (what the node holds: the hub gates every request on it), then the requests that were in flight are asked about, then the queue is sent. A <c>Heartbeat</c> goes out every T_hb with the highest settled request id and the node's load.</item>
    /// <item><b>Reconnect</b> with full-jitter exponential backoff capped by what the ANNOUNCED lease allows (<see cref="ReconnectPolicy"/>); the random source is injected, so a test replays the delays.</item>
    /// <item><b>Queues.</b> The inbound queue (messages from the hub, decoded on the link thread), the outbound queue (client frames, run reports) and the event queue (what the application sees) are all bounded; a hub that floods the node gets its link closed, never unbounded memory.</item>
    /// </list>
    /// <para><b>Threading.</b> The transport's reader thread only appends complete messages to the inbound queue. The link thread decodes them, completes requests (<see cref="RpcClient"/>: that is how a blocked database caller wakes up), and queues everything the APPLICATION should see.
    /// <see cref="Pump"/> raises those events on the CALLER's thread (the main thread): no application callback ever runs on a thread this class owns. <see cref="Send"/> and <see cref="SetSnapshot"/> may be called from any thread.</para>
    /// </summary>
    public sealed class HubClient : IDisposable
    {
        private const int InboundPerLoop = 256;
        private const int OutboundPerLoop = 256;
        private const int MaxRecordedDelays = 64;
        /// <summary>How many link-change and refusal events may wait for <see cref="Pump"/> (the oldest is dropped beyond it).</summary>
        public const int MaxLinkEvents = 256;

        private readonly NodeOptions options;
        private readonly NodeCredentials credentials;
        private readonly string incarnationId;
        private readonly RpcClient rpc;
        private readonly IMonotonicClock clock;
        private readonly SMLog log;
        private readonly LogLimiter limiter;
        private readonly IMetrics metrics;
        private readonly SecureTcpOptions transport;
        private readonly SecureTcpClient client;
        private readonly ReconnectPolicy backoff;
        private readonly LinkRole role;
        private readonly SectionPolicy policy;
        private readonly Thread thread;
        private readonly Listener listener;
        private readonly IGauge linkUpGauge;
        private readonly ICounter fencedCounter;
        private readonly object signalGate = new object();
        private bool signaled;

        // ---- inbound (reader thread -> link thread)
        private readonly object inGate = new object();
        private readonly Queue<KeyValuePair<ClientLink, byte[]>> inbound = new Queue<KeyValuePair<ClientLink, byte[]>>();
        private long inboundBytes;
        private ClientLink closedLink;
        private LinkCloseReason closedReason;

        // ---- outbound (any thread -> link thread)
        private readonly object outGate = new object();
        private readonly Queue<OutItem>[] outbound = new Queue<OutItem>[5];
        private int outCount;
        private long outBytes;

        // ---- events (link thread -> Pump)
        private readonly object dropGate = new object();
        private ICounter clientDropCounter;
        private ICounter controlDropCounter;
        private readonly object eventGate = new object();
        private readonly LinkedList<HubEvent> events = new LinkedList<HubEvent>();
        private long eventBytes;
        private int eventClientCount;
        private int eventLinkCount;

        private volatile int state;
        private volatile bool stop;
        private volatile bool linkUp;
        private volatile bool terminal;
        // node-local counter of established links (1, 2, 3...): never reused, never reset by a hub restart (the hub's own link ids are); 0 in currentLinkSeq = no link is live.
        private long linkSeqCounter;
        private long currentLinkSeq;
        private volatile NodeSnapshot snapshot = NodeSnapshot.Empty;
        private int started;
        private int disposed;
        private ulong claimedGeneration;
        private bool everLive;
        private long startedMs;
        private int consecutiveRefusals;
        private long unauthenticatedSinceMs;
        private int endpointIndex;
        private string lastHubInstance = "";
        private long inboundOverflows;
        private long outboundDrops;
        private long eventDrops;
        private long connectAttempts;
        private long linksEstablished;
        private long malformed;
        private ulong hbSeq;
        private long lastAckEcho;
        private readonly List<int> delays = new List<int>();
        private volatile Welcome lastWelcome;
        private NodeExitTrigger terminalTrigger;

        // ---- raised from Pump
        public event Action<NodeLinkChange> LinkUp;
        public event Action<NodeLinkChange> LinkDown;
        public event Action<NodeRejection> Rejected;
        /// <summary>The link ended for good: the hub fenced or revoked the node, or the pinned key does not match, or the hub refuses the node. Never followed by another attempt.</summary>
        public event Action<NodeTerminalEvent> Terminal;
        /// <summary>The hub asked for a drain, maintenance or told the node it is restarting.</summary>
        public event Action<NodeShutdownRequest> ShutdownRequested;
        /// <summary>A message of the hub the application must see (takeover, hand-off result, run, policy, client frames, gateway events).</summary>
        public event Action<ClusterMessage> MessageReceived;

        internal HubClient(NodeOptions options, NodeCredentials credentials, string incarnationId, RpcClient rpc, IMonotonicClock clock, SMLog log, LogLimiter limiter, IMetrics metrics, IRandomSource random)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            this.credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
            this.rpc = rpc ?? throw new ArgumentNullException(nameof(rpc));
            if (!NodeIds.IsIncarnation(incarnationId))
                throw new ArgumentException("An incarnation id is 32 lower-case hex digits.", nameof(incarnationId));
            this.incarnationId = incarnationId;
            this.clock = clock ?? StopwatchMonotonicClock.Instance;
            this.log = log ?? new SMLog(null, "node.link");
            this.limiter = limiter ?? new LogLimiter();
            this.metrics = metrics ?? NullMetrics.Instance;
            policy = options.SectionPolicy;
            role = LinkAcl.FromNodeRole(credentials.Role);
            transport = options.Transport.Clone();
            transport.BuildId = options.BuildId;
            transport.Validate();
            IRandomSource rng = random ?? SystemRandom.Instance;
            client = new SecureTcpClient(transport, credentials, options.PinnedHubKeys, null, rng);
            backoff = new ReconnectPolicy(transport.ReconnectBaseMs, transport.ReconnectCapMs, rng, transport.ReconnectStableMs, () => this.clock.NowMs);
            for (int i = 0; i < outbound.Length; i++)
                outbound[i] = new Queue<OutItem>();
            listener = new Listener(this);
            thread = new Thread(Run, 1024 * 1024) { IsBackground = true, Name = "SM-Node-Hub" };
            linkUpGauge = this.metrics.Gauge("sm_node_hub_link_up", "1 while the node's link to the hub is established");
            fencedCounter = this.metrics.Counter("sm_node_fenced_total", "Times the hub fenced or revoked this node");
            linkUpGauge.Set(0);
            rpc.OnWork = Signal;
            rpc.OnViolation = what => RequestClose(LinkCloseReason.MalformedMessage);
        }

        // =============================================================== observation (any thread)
        public HubClientState State => (HubClientState)state;

        public string IncarnationId => incarnationId;

        /// <summary>The generation the hub assigned this process (0 until the first Welcome).</summary>
        public ulong Generation => Volatile.Read(ref claimedGeneration);

        /// <summary>The most recent Welcome (null before the first).</summary>
        public Welcome LastWelcome => lastWelcome;

        public bool IsLive => state == (int)HubClientState.Live;

        /// <summary>
        /// The node-local sequence number of the link that is live now (1 for the first link of the process, then 2, 3...; never reused), 0 when there is none. Client connections belong to ONE link (the hub keys them on it): the relay remembers this
        /// number for each client and refuses to speak for it on another link (<see cref="SendOnLink"/>).
        /// </summary>
        public long CurrentLinkSeq => Interlocked.Read(ref currentLinkSeq);

        /// <summary>True once the node was live at least once (a node that never was is "starting", one that was and is not is "degraded").</summary>
        public bool EverLive => Volatile.Read(ref everLive);

        public bool IsTerminal => terminal;

        public NodeExitTrigger TerminalTrigger => terminalTrigger;

        public int ConsecutiveRefusals => Volatile.Read(ref consecutiveRefusals);

        public long ConnectAttempts => Interlocked.Read(ref connectAttempts);

        public long LinksEstablished => Interlocked.Read(ref linksEstablished);

        public long InboundOverflows => Interlocked.Read(ref inboundOverflows);

        public long OutboundDrops => Interlocked.Read(ref outboundDrops);

        public long EventDrops => Interlocked.Read(ref eventDrops);

        public long MalformedMessages => Interlocked.Read(ref malformed);

        public int InboundCount
        {
            get { lock (inGate) return inbound.Count; }
        }

        public long InboundBytes
        {
            get { lock (inGate) return inboundBytes; }
        }

        public int OutboundCount
        {
            get { lock (outGate) return outCount; }
        }

        public int EventCount
        {
            get { lock (eventGate) return events.Count; }
        }

        /// <summary>The delays the backoff chose, in order (the last 64): a test replays them with the same random source.</summary>
        public IReadOnlyList<int> BackoffDelays
        {
            get { lock (delays) return delays.ToArray(); }
        }

        /// <summary>The ceiling of the NEXT backoff delay (full jitter picks below it).</summary>
        public int BackoffCeilingMs => backoff.CurrentCeilingMs;

        public int BackoffCapMs => backoff.CapMs;

        // =============================================================== control
        public void Start()
        {
            if (Interlocked.Exchange(ref started, 1) != 0)
                throw new InvalidOperationException("The hub client was already started.");
            if (Volatile.Read(ref disposed) != 0)
                throw new ObjectDisposedException(nameof(HubClient));
            startedMs = clock.NowMs;
            thread.Start();
        }

        /// <summary>Replaces the picture of what the node holds and its load (the next heartbeat and the next node report use it). Any thread; the snapshot is immutable.</summary>
        public void SetSnapshot(NodeSnapshot value)
        {
            snapshot = value ?? NodeSnapshot.Empty;
        }

        public NodeSnapshot Snapshot => snapshot;

        /// <summary>Blocks until the link is live, the client ended for good, or the time is up. For start-up code and tests (never from a frame).</summary>
        public bool WaitLive(int timeoutMs)
        {
            long end = clock.NowMs + timeoutMs;
            while (true)
            {
                if (IsLive)
                    return true;
                if (terminal || Volatile.Read(ref disposed) != 0)
                    return false;
                if (clock.NowMs >= end)
                    return false;
                Thread.Sleep(2);
            }
        }

        /// <summary>
        /// Queues a message for the hub. Returns at once. A message whose meaning belongs to ONE link (client frames, enter results: the hub keys them on the link) is refused when there is no link; <paramref name="holdWhenDown"/> keeps one for the next link (run reports).
        /// A message this node's role may not send is refused here (<see cref="HubSendResult.NotAllowed"/>): the hub would close the link.
        /// </summary>
        public HubSendResult Send(ClusterMessage message, bool holdWhenDown = false) => SendCore(message, holdWhenDown, 0);

        /// <summary>
        /// Queues a message that belongs to ONE link (a client frame, an enter result: the hub keys them on the link): it is sent only when <paramref name="linkSeq"/> (<see cref="CurrentLinkSeq"/> when the client was opened) is still the live link, at the
        /// moment it is queued AND at the moment it would leave, and it is dropped when that link ends. A frame for a client of an old link can therefore never reach a newer link, whatever the timing of the reconnect.
        /// </summary>
        public HubSendResult SendOnLink(long linkSeq, ClusterMessage message)
        {
            if (linkSeq <= 0)
                return HubSendResult.LinkDown;
            return SendCore(message, false, linkSeq);
        }

        private HubSendResult SendCore(ClusterMessage message, bool holdWhenDown, long linkSeq)
        {
            if (message == null)
                return HubSendResult.Invalid;
            if (terminal || Volatile.Read(ref disposed) != 0)
                return HubSendResult.Terminal;
            if (!LinkAcl.Accepts(role, message.Opcode))
            {
                limiter.Write(log, LogLevel.Error, "send-not-allowed", "the node refused to send a message its role may not send", "opcode", message.Opcode.ToString());
                return HubSendResult.NotAllowed;
            }
            byte[] bytes;
            LinkPriority priority;
            try
            {
                bytes = LinkCodec.Encode(message);
                priority = (LinkPriority)(byte)message.TrafficClass;
            }
            catch (ProtocolException)
            {
                return HubSendResult.Invalid;
            }
            lock (outGate)
            {
                if (!linkUp && !holdWhenDown)
                    return HubSendResult.LinkDown;
                if (linkSeq != 0 && linkSeq != currentLinkSeq)
                    return HubSendResult.LinkDown;
                if (outCount >= options.MaxOutboundMessages || outBytes + bytes.Length > options.MaxOutboundBytes)
                {
                    Interlocked.Increment(ref outboundDrops);
                    return HubSendResult.QueueFull;
                }
                outbound[(int)priority].Enqueue(new OutItem { Bytes = bytes, Priority = priority, Hold = holdWhenDown, LinkSeq = linkSeq });
                outCount++;
                outBytes += bytes.Length;
            }
            Signal();
            return HubSendResult.Queued;
        }

        /// <summary>Raises the queued events on the CALLER's thread (at most <paramref name="max"/>); returns how many. A handler that throws is isolated (logged and counted): it never stops the others.</summary>
        public int Pump(int max = 256)
        {
            int n = 0;
            while (n < max)
            {
                HubEvent e;
                lock (eventGate)
                {
                    if (events.Count == 0)
                        break;
                    e = events.First.Value;
                    events.RemoveFirst();
                    eventBytes -= e.Bytes;
                    if (e.IsLinkEvent)
                        eventLinkCount--;
                    if (e.Kind == HubEvent.KindMessage && IsClientPlane(e.Message))
                        eventClientCount--;
                }
                n++;
                Raise(e);
            }
            return n;
        }

        private void Raise(HubEvent e)
        {
            try
            {
                switch (e.Kind)
                {
                    case HubEvent.KindLinkUp: LinkUp?.Invoke(e.Link); break;
                    case HubEvent.KindLinkDown: LinkDown?.Invoke(e.Link); break;
                    case HubEvent.KindRejected: Rejected?.Invoke(e.Rejection); break;
                    case HubEvent.KindTerminal: Terminal?.Invoke(e.Terminal); break;
                    case HubEvent.KindShutdown: ShutdownRequested?.Invoke(e.Shutdown); break;
                    default: MessageReceived?.Invoke(e.Message); break;
                }
            }
            catch (Exception ex)
            {
                limiter.Write(log, LogLevel.Error, "handler-fault", "an event handler threw", "type", ex.GetType().Name);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;
            stop = true;
            Signal();
            bool exited = true;
            if (Volatile.Read(ref started) != 0 && thread != Thread.CurrentThread)
                exited = thread.Join(Math.Max(1000, transport.StopTimeoutMs + 2000));
            if (exited)
                rpc.Terminate();            // the link thread is gone (or this IS it): nothing else touches the request machine's link-thread tables
            else
                rpc.StopAccepting();        // the link thread has not left yet (a stuck connect): the queue is released here, the in-flight table is the link thread's and it ends it when it gets out (Run's finally)
            state = (int)HubClientState.Disposed;
            linkUpGauge.Set(0);
        }

        // =============================================================== signalling
        private void Signal()
        {
            lock (signalGate)
            {
                signaled = true;
                Monitor.Pulse(signalGate);
            }
        }

        private void WaitSignal(int ms)
        {
            lock (signalGate)
            {
                if (!signaled)
                    Monitor.Wait(signalGate, Math.Max(1, ms));
                signaled = false;
            }
        }

        private volatile ClientLink currentLink;

        private void RequestClose(LinkCloseReason reason)
        {
            ClientLink l = currentLink;
            if (l != null)
                l.Close(reason);
            Signal();
        }

        // =============================================================== the link thread
        private sealed class OutItem
        {
            public byte[] Bytes;
            public LinkPriority Priority;
            public bool Hold;
            /// <summary>The link this message belongs to (0 = any link).</summary>
            public long LinkSeq;
        }

        private sealed class Listener : IClientLinkListener
        {
            private readonly HubClient owner;

            public Listener(HubClient owner)
            {
                this.owner = owner;
            }

            public void OnMessage(ILink link, byte[] message) => owner.OnTransportMessage((ClientLink)link, message);

            public void OnClosed(ILink link, LinkCloseReason reason) => owner.OnTransportClosed((ClientLink)link, reason);
        }

        /// <summary>Runs on the transport's reader thread: appends and returns (never decodes, never calls the application).</summary>
        private void OnTransportMessage(ClientLink link, byte[] message)
        {
            bool overflow = false;
            lock (inGate)
            {
                if (inbound.Count >= options.MaxInboundMessages || inboundBytes + message.Length > options.MaxInboundBytes)
                    overflow = true;
                else
                {
                    inbound.Enqueue(new KeyValuePair<ClientLink, byte[]>(link, message));
                    inboundBytes += message.Length;
                }
            }
            if (overflow)
            {
                Interlocked.Increment(ref inboundOverflows);
                link.Close(LinkCloseReason.Application);
            }
            Signal();
        }

        private void OnTransportClosed(ClientLink link, LinkCloseReason reason)
        {
            lock (inGate)
            {
                closedLink = link;
                closedReason = reason;
            }
            Signal();
        }

        private void SetState(HubClientState s)
        {
            state = (int)s;
        }

        private void Run()
        {
            try
            {
                while (!stop && !terminal)
                {
                    ClientLink link = ConnectPhase(out Welcome welcome);
                    if (link == null)
                        break;
                    LivePhase(link, welcome);
                }
            }
            catch (Exception e)
            {
                log.Error("the link thread failed", "type", e.GetType().Name);
                if (!terminal)
                    GoTerminal(NodeExitTrigger.InternalFault, "the link thread failed");
            }
            finally
            {
                lock (outGate)
                {
                    linkUp = false;
                    Interlocked.Exchange(ref currentLinkSeq, 0);
                }
                linkUpGauge.Set(0);
                ClientLink l = currentLink;
                if (l != null)
                    l.Close(LinkCloseReason.Application);
                if (state != (int)HubClientState.Disposed)
                    SetState(terminal ? HubClientState.Terminal : HubClientState.Disposed);
                // whatever ended the loop (a terminal event or a stop), nothing will drive the request machine again: everybody still waiting on it is released (this thread owns its in-flight table)
                rpc.Terminate();
            }
        }

        // ------------------------------------------------------------------ connecting
        private ClientLink ConnectPhase(out Welcome welcome)
        {
            welcome = null;
            bool first = Interlocked.Read(ref connectAttempts) == 0;
            while (!stop && !terminal)
            {
                int delay = first ? 0 : backoff.NextDelayMs();
                first = false;
                lock (delays)
                {
                    delays.Add(delay);
                    if (delays.Count > MaxRecordedDelays)
                        delays.RemoveAt(0);
                }
                SetState(delay > 0 ? HubClientState.Backoff : HubClientState.Connecting);
                if (!WaitBackoff(delay))
                    return null;
                if (!everLive && options.StartupBudgetMs > 0 && clock.NowMs - startedMs >= options.StartupBudgetMs)
                {
                    GoTerminal(NodeExitTrigger.StartupTimeout, "no Welcome within the startup budget");
                    return null;
                }
                SetState(HubClientState.Connecting);
                NodeEndpoint endpoint = options.Hubs[endpointIndex % options.Hubs.Count];
                Interlocked.Increment(ref connectAttempts);
                ConnectResult r;
                try
                {
                    r = client.Connect(endpoint.Host, endpoint.Port, incarnationId, Volatile.Read(ref claimedGeneration), listener, () => stop);
                }
                catch (Exception e)
                {
                    limiter.Write(log, LogLevel.Error, "connect-fault", "a connection attempt threw", "type", e.GetType().Name);
                    endpointIndex++;
                    continue;
                }
                if (r.Connected)
                {
                    Welcome w = r.Welcome;
                    if (!AcceptWelcome(r.Link, w))
                        return null;
                    welcome = w;
                    return r.Link;
                }
                HandleFailure(r);
                endpointIndex++;
            }
            return null;
        }

        private bool WaitBackoff(int delayMs)
        {
            long end = clock.NowMs + delayMs;
            while (!stop && !terminal)
            {
                rpc.Tick();
                long left = end - clock.NowMs;
                if (left <= 0)
                    return true;
                WaitSignal((int)Math.Min(left, options.TickMs));
            }
            return false;
        }

        /// <summary>The generation bookkeeping of a Welcome. False = the node is fenced (the link was closed).</summary>
        private bool AcceptWelcome(ClientLink link, Welcome w)
        {
            ulong claimed = Volatile.Read(ref claimedGeneration);
            if (claimed == 0)
            {
                Volatile.Write(ref claimedGeneration, w.Generation);
            }
            else if (w.Generation != claimed || !w.Resumed)
            {
                link.Close(LinkCloseReason.Fenced);
                GoTerminal(NodeExitTrigger.Fenced, "the hub did not continue this node's generation");
                return false;
            }
            return true;
        }

        private void HandleFailure(ConnectResult r)
        {
            int refusals;
            if (r.Outcome == ConnectOutcome.RejectedVersion || r.Outcome == ConnectOutcome.RejectedAuth)
                refusals = Interlocked.Increment(ref consecutiveRefusals);
            else
                refusals = Volatile.Read(ref consecutiveRefusals);
            NodeExitTrigger trigger = NodeExitPolicy.TriggerFor(r.Outcome, r.ShutdownReason, refusals, options.RefusalLimit);
            if (r.Outcome == ConnectOutcome.PinMismatch || r.Outcome == ConnectOutcome.ChannelVersionMismatch)
            {
                // an UNAUTHENTICATED verdict (the hub's key did not verify, or a bare byte said "reject" / "outdated"): anybody who answers on the hub's port can say it. It is not evidence, so it is not a reason to freeze and kick every player and
                // quit: the node treats it like no answer and tries again with the usual backoff, until such answers have been the only thing it heard for a long time.
                long nowMs = clock.NowMs;
                long since = Interlocked.CompareExchange(ref unauthenticatedSinceMs, nowMs + 1, 0);
                if (since == 0)
                    since = nowMs + 1;
                if (options.UnauthenticatedVerdictLimitMs > 0 && nowMs + 1 - since < options.UnauthenticatedVerdictLimitMs)
                {
                    limiter.Write(log, LogLevel.Security, "unauthenticated-verdict", "the peer that answered on the hub's address did not prove it is the pinned hub: ignored, will try again (a forged answer, a hub restarting, or a key rotation nobody announced)", "outcome", r.Outcome.ToString());
                    metrics.Counter("sm_node_link_failures_total{reason=\"unauthenticated_verdict\"}", "Failed attempts to connect to the hub").Inc();
                    return;
                }
            }
            else
                Interlocked.Exchange(ref unauthenticatedSinceMs, 0);
            if (r.RefusedByHub)
                EnqueueEvent(new HubEvent { Kind = HubEvent.KindRejected, Rejection = new NodeRejection(r.Outcome, refusals) }, 0, true);
            if (r.Outcome == ConnectOutcome.HubShutdown && trigger == NodeExitTrigger.None)
            {
                ShutdownReason reason = (ShutdownReason)(byte)r.ShutdownReason;
                EnqueueEvent(new HubEvent { Kind = HubEvent.KindShutdown, Shutdown = new NodeShutdownRequest(reason, NodeExitPolicy.For(NodeExitPolicy.TriggerFor(reason))) }, 0, true);
            }
            if (trigger != NodeExitTrigger.None)
            {
                if (trigger == NodeExitTrigger.PinMismatch)
                    log.Security("the peer that answered is not the pinned hub: stopping (a key rotation nobody announced, or somebody in the middle)", "outcome", r.Outcome.ToString());
                GoTerminal(trigger, r.Detail);
                return;
            }
            if (stop || r.Outcome == ConnectOutcome.Cancelled)
                return;
            LogLevel level = r.RefusedByHub ? LogLevel.Error : LogLevel.Warn;
            limiter.Write(log, level, "connect-" + r.Outcome, "the hub link could not be established", "outcome", r.Outcome.ToString(), "detail", r.Detail ?? "");
            metrics.Counter("sm_node_link_failures_total{reason=\"" + ConnectLabel(r.Outcome) + "\"}", "Failed attempts to connect to the hub").Inc();
        }

        private static string ConnectLabel(ConnectOutcome o)
        {
            switch (o)
            {
                case ConnectOutcome.NetworkError: return "network";
                case ConnectOutcome.ConnectTimeout: return "timeout";
                case ConnectOutcome.HandshakeTimeout: return "handshake_timeout";
                case ConnectOutcome.HubProtocolError: return "protocol";
                case ConnectOutcome.RejectedVersion: return "rejected_version";
                case ConnectOutcome.RejectedAuth: return "rejected_auth";
                case ConnectOutcome.RejectedBusy: return "rejected_busy";
                case ConnectOutcome.RejectedMaintenance: return "rejected_maintenance";
                case ConnectOutcome.HubShutdown: return "hub_shutdown";
                case ConnectOutcome.Cancelled: return "cancelled";
                default: return "other";
            }
        }

        // ------------------------------------------------------------------ live
        private void LivePhase(ClientLink link, Welcome w)
        {
            currentLink = link;
            lastWelcome = w;
            lock (inGate)
            {
                if (closedLink != null && !ReferenceEquals(closedLink, link))
                    closedLink = null;
            }
            Interlocked.Exchange(ref consecutiveRefusals, 0);
            Interlocked.Exchange(ref unauthenticatedSinceMs, 0);
            ClusterTiming t = ClusterTiming.ForNode((int)Math.Min(int.MaxValue, w.TLeaseMs), (int)Math.Min(int.MaxValue, w.TRenewMs), (int)Math.Min(int.MaxValue, w.THbMs), (int)Math.Min(int.MaxValue, w.TRpcMs), backoff.CapMs);
            rpc.Timing = t;
            backoff.ApplyWelcome(w);
            backoff.NoteConnected();
            bool first = !everLive;
            Volatile.Write(ref everLive, true);
            Interlocked.Increment(ref linksEstablished);
            if (!string.IsNullOrEmpty(lastHubInstance) && !string.Equals(lastHubInstance, w.HubInstanceId, StringComparison.Ordinal))
                log.Info("the hub restarted (its instance id changed); this node's registration continues");
            lastHubInstance = w.HubInstanceId;
            var adapter = new LinkAdapter(link, transport);
            hbSeq = 0;
            lastAckEcho = 0;
            long seq = Interlocked.Increment(ref linkSeqCounter);
            lock (outGate)
            {
                linkUp = true;
                Interlocked.Exchange(ref currentLinkSeq, seq);
            }
            // the link-up event is queued BEFORE the state says Live: whoever sees Live (WaitForWelcome, State) and then pumps is certain to hear LinkChanged(up) on that very Pump
            EnqueueEvent(new HubEvent { Kind = HubEvent.KindLinkUp, Link = new NodeLinkChange(true, w.NodeSessionId, w.Generation, w.Resumed, LinkCloseReason.None, first, seq, w.HubInstanceId) }, 0, true);
            SetState(HubClientState.Live);
            linkUpGauge.Set(1);
            SendNodeReport(adapter, w);
            WaitReportSent(link);
            rpc.Attach(adapter);
            long nextHeartbeat = clock.NowMs;
            while (!stop && !terminal && link.IsOpen)
            {
                ProcessInbound(link);
                if (terminal || !link.IsOpen)
                    break;
                DrainOutbound(adapter);
                long now = clock.NowMs;
                if (now >= nextHeartbeat)
                {
                    SendHeartbeat(adapter);
                    nextHeartbeat = now + Math.Max(1, (long)t.HeartbeatMs);
                }
                rpc.Tick();
                WaitSignal((int)Math.Max(1, Math.Min(options.TickMs, nextHeartbeat - clock.NowMs)));
            }
            // ---- the link ended
            if (!stop && !terminal && !link.IsOpen && (link.CloseReason == LinkCloseReason.PeerClosed || link.CloseReason == LinkCloseReason.ReadFailed))
            {
                // The HUB (or the network) ended the link: a clean end of the stream, or a reset (a hub that closes a socket with unread data from this node resets it). A Shutdown is followed by a close once its queue has drained: the hub says "fenced" and
                // closes in the same breath, so the reader thread may have delivered the message AND seen the end before this thread looked at the queue. What arrived before the end is read now, so that a Shutdown{Fenced} or {Revoked} is never lost (the node
                // would otherwise reconnect and carry on as if nothing had been said), the last answers are used instead of asked about, and a takeover request is not forgotten. A link that THIS node ended (a protocol violation, an overflow of its queues)
                // is not drained: whatever else a hub that broke the rules sent is not wanted.
                link.WaitClosed(1000);
                DrainEndedLink(link);
            }
            LinkCloseReason reason = link.IsOpen ? LinkCloseReason.Application : link.CloseReason;
            if (link.IsOpen)
                link.Close(stop ? LinkCloseReason.Application : reason);
            lock (outGate)
            {
                // atomically with the check a sender makes: after this no message of this link can be queued, and what is queued is cleared below
                linkUp = false;
                Interlocked.Exchange(ref currentLinkSeq, 0);
            }
            linkUpGauge.Set(0);
            rpc.Detach();
            ClearOutboundOnLinkEnd();
            DiscardInboundOf(link);
            link.WaitClosed(1000);
            reason = link.CloseReason;
            backoff.NoteLinkEnded();
            currentLink = null;
            if (!terminal)
                SetState(HubClientState.Backoff);
            EnqueueEvent(new HubEvent { Kind = HubEvent.KindLinkDown, Link = new NodeLinkChange(false, w.NodeSessionId, w.Generation, w.Resumed, reason, false, seq, w.HubInstanceId) }, 0, true);
        }

        private void SendNodeReport(LinkAdapter adapter, Welcome w)
        {
            NodeSnapshot s = snapshot;
            var sessions = new List<LinkSessionInfo>();
            var seenKeys = new HashSet<long>();
            var seenCharacters = new HashSet<string>(StringComparer.Ordinal);
            foreach (LinkSessionInfo i in s.Sessions)
            {
                if (sessions.Count >= ClusterLimits.MaxReportSessions)
                    break;
                if (i != null && seenKeys.Add(i.ConnKey) && seenCharacters.Add(i.CharacterId))
                    sessions.Add(i);
            }
            var runs = new List<LinkRunInfo>();
            var seenRuns = new HashSet<string>(StringComparer.Ordinal);
            foreach (LinkRunInfo i in s.Runs)
            {
                if (runs.Count >= ClusterLimits.MaxReportRuns)
                    break;
                if (i != null && seenRuns.Add(i.RunId))
                    runs.Add(i);
            }
            byte[] bytes;
            LinkPriority priority;
            try
            {
                var report = new LinkNodeReport(incarnationId, (long)w.Generation, sessions, runs, s.Capacity);
                bytes = LinkCodec.Encode(report);
                priority = (LinkPriority)(byte)report.TrafficClass;
            }
            catch (ProtocolException)
            {
                limiter.Write(log, LogLevel.Error, "report-invalid", "the node's snapshot could not be encoded as a node report: an empty report is sent");
                var empty = new LinkNodeReport(incarnationId, (long)w.Generation, null, null, s.Capacity);
                bytes = LinkCodec.Encode(empty);
                priority = (LinkPriority)(byte)empty.TrafficClass;
            }
            adapter.Send(bytes, priority);
        }

        /// <summary>
        /// A big node report travels as chunks of the Accept class, and a Control request (a renewal) could overtake it. The hub gates every request on a complete report anyway; waiting here (a few milliseconds on a LAN, at most a second) until the
        /// report has left the node's send queue keeps the normal order and spares the hub a hold.
        /// </summary>
        private void WaitReportSent(ClientLink link)
        {
            long end = clock.NowMs + 1000;
            while (!stop && link.IsOpen && link.QueuedMessages > 0 && clock.NowMs < end)
                WaitSignal(2);
        }

        private void SendHeartbeat(LinkAdapter adapter)
        {
            hbSeq++;
            var hb = new LinkHeartbeat(hbSeq, rpc.AckedUpTo(), snapshot.Load.ToWire());
            adapter.Send(LinkCodec.Encode(hb), LinkPriority.Control);
        }

        private void ClearOutboundOnLinkEnd()
        {
            lock (outGate)
            {
                for (int p = 0; p < outbound.Length; p++)
                {
                    int n = outbound[p].Count;
                    for (int i = 0; i < n; i++)
                    {
                        OutItem item = outbound[p].Dequeue();
                        if (item.Hold)
                            outbound[p].Enqueue(item);
                        else
                        {
                            outCount--;
                            outBytes -= item.Bytes.Length;
                        }
                    }
                }
            }
        }

        private void DiscardInboundOf(ClientLink link)
        {
            lock (inGate)
            {
                int n = inbound.Count;
                for (int i = 0; i < n; i++)
                {
                    KeyValuePair<ClientLink, byte[]> kv = inbound.Dequeue();
                    if (ReferenceEquals(kv.Key, link))
                        inboundBytes -= kv.Value.Length;
                    else
                        inbound.Enqueue(kv);
                }
            }
        }

        private void DrainOutbound(LinkAdapter adapter)
        {
            int sent = 0;
            while (sent < OutboundPerLoop)
            {
                OutItem item = null;
                lock (outGate)
                {
                    for (int p = 0; p < outbound.Length && item == null; p++)
                    {
                        while (outbound[p].Count > 0 && outbound[p].Peek().LinkSeq != 0 && outbound[p].Peek().LinkSeq != currentLinkSeq)
                        {
                            // a message of ANOTHER link (queued for a client of a link that has ended): it must never cross onto this one
                            OutItem stale = outbound[p].Dequeue();
                            outCount--;
                            outBytes -= stale.Bytes.Length;
                            Interlocked.Increment(ref outboundDrops);
                        }
                        if (outbound[p].Count == 0)
                            continue;
                        OutItem head = outbound[p].Peek();
                        if (!adapter.HasRoom(head.Priority, head.Bytes.Length))
                            continue;
                        item = outbound[p].Dequeue();
                        outCount--;
                        outBytes -= item.Bytes.Length;
                    }
                }
                if (item == null)
                    return;
                EnqueueResult r = adapter.Send(item.Bytes, item.Priority);
                if (r != EnqueueResult.Queued && item.Hold && r != EnqueueResult.TooLarge && r != EnqueueResult.Invalid)
                {
                    lock (outGate)
                    {
                        outbound[(int)item.Priority].Enqueue(item);
                        outCount++;
                        outBytes += item.Bytes.Length;
                    }
                    return;
                }
                sent++;
            }
        }

        // ------------------------------------------------------------------ inbound
        /// <summary>True while <see cref="DrainEndedLink"/> reads what a link that has ended delivered: a closed link is then no reason to stop reading.</summary>
        private bool drainingEnded;

        private void DrainEndedLink(ClientLink link)
        {
            drainingEnded = true;
            try
            {
                for (int round = 0; round < 64 && !terminal; round++)
                    if (ProcessInbound(link) < InboundPerLoop)
                        break;
            }
            finally
            {
                drainingEnded = false;
            }
        }

        /// <summary>Reads what the reader thread queued for <paramref name="link"/>, at most <see cref="InboundPerLoop"/> messages; returns how many it took.</summary>
        private int ProcessInbound(ClientLink link)
        {
            int n = 0;
            for (; n < InboundPerLoop; n++)
            {
                byte[] data = null;
                lock (inGate)
                {
                    while (inbound.Count > 0)
                    {
                        KeyValuePair<ClientLink, byte[]> kv = inbound.Dequeue();
                        inboundBytes -= kv.Value.Length;
                        if (ReferenceEquals(kv.Key, link))
                        {
                            data = kv.Value;
                            break;
                        }
                    }
                }
                if (data == null)
                    return n;
                if (!LinkCodec.TryDecodeDirectionOnly(data, 0, data.Length, LinkDirection.HubToNode, policy, out ClusterMessage message, out LinkDecodeError error))
                {
                    Interlocked.Increment(ref malformed);
                    limiter.Write(log, LogLevel.Security, "hub-malformed", "the hub sent a message that cannot be decoded: the link is closed", "error", error.ToString());
                    link.Close(LinkCloseReason.MalformedMessage);
                    return n;
                }
                if (!Dispatch(link, message))
                    return n + 1;
            }
            return n;
        }

        /// <summary>False = the link was closed or the client ended (stop reading).</summary>
        private bool Dispatch(ClientLink link, ClusterMessage message)
        {
            switch (message)
            {
                case LinkResponse response:
                    rpc.OnResponse(response);
                    return link.IsOpen || drainingEnded;
                case LinkResolved resolved:
                    rpc.OnResolved(resolved);
                    return link.IsOpen || drainingEnded;
                case LinkHeartbeatAck ack:
                    if (ack.EchoSeq > hbSeq || ack.EchoSeq < (ulong)Math.Max(0, lastAckEcho))
                    {
                        Violation(link, "a heartbeat acknowledgement out of order");
                        return false;
                    }
                    lastAckEcho = (long)ack.EchoSeq;
                    return true;
                case LinkShutdown shutdown:
                    return HandleShutdown(link, shutdown);
                case LinkReleaseCharacter _:
                case LinkTransferResolved _:
                case LinkPrepareRun _:
                case LinkCloseRun _:
                case LinkPolicy _:
                    return EnqueueMessage(link, message, 0, false);
                case LinkToClient toClient:
                    return EnqueueMessage(link, message, toClient.Length, true);
                case LinkGatewayEvent gatewayEvent:
                    NoteGatewayEvent(gatewayEvent);
                    return EnqueueMessage(link, message, 64, true);
                default:
                    Violation(link, "a message the node does not expect");
                    return false;
            }
        }

        /// <summary>
        /// What the hub says about a client connection reaches the LINK thread first and the application only at its next <see cref="Pump"/>. The relay must stop speaking for a connection the hub has ended at the first moment, not at the application's next frame
        /// (everything it sent for a connection the hub no longer knows would count against the whole link: see <see cref="RemoteAccountGateway.NoteGatewayEvent"/>), so it is told here. Bookkeeping only: never application code, never blocking.
        /// </summary>
        internal Action<LinkGatewayEvent> OnGatewayEventReceived;

        private void NoteGatewayEvent(LinkGatewayEvent gatewayEvent)
        {
            Action<LinkGatewayEvent> hook = OnGatewayEventReceived;
            if (hook == null)
                return;
            try
            {
                hook(gatewayEvent);
            }
            catch (Exception e)
            {
                limiter.Write(log, LogLevel.Error, "gateway-hook-fault", "the relay's bookkeeping for a hub event threw", "type", e.GetType().Name);
            }
        }

        private void Violation(ClientLink link, string what)
        {
            Interlocked.Increment(ref malformed);
            limiter.Write(log, LogLevel.Security, "hub-violation", "the hub broke the link protocol: the link is closed", "what", what);
            link.Close(LinkCloseReason.MalformedMessage);
        }

        private bool HandleShutdown(ClientLink link, LinkShutdown shutdown)
        {
            NodeExitTrigger trigger = NodeExitPolicy.TriggerFor(shutdown.Reason);
            if (trigger == NodeExitTrigger.Fenced || trigger == NodeExitTrigger.Revoked)
            {
                link.Close(trigger == NodeExitTrigger.Fenced ? LinkCloseReason.Fenced : LinkCloseReason.Revoked);
                GoTerminal(trigger, trigger == NodeExitTrigger.Fenced ? "the hub fenced this node" : "the hub revoked this node");
                return false;
            }
            EnqueueEvent(new HubEvent { Kind = HubEvent.KindShutdown, Shutdown = new NodeShutdownRequest(shutdown.Reason, NodeExitPolicy.For(trigger)) }, 0, true);
            return true;
        }

        private static bool IsClientPlane(ClusterMessage m) => m is LinkToClient || m is LinkGatewayEvent;

        private bool EnqueueMessage(ClientLink link, ClusterMessage message, long bytes, bool clientPlane)
        {
            bool dropped = false;
            lock (eventGate)
            {
                if (clientPlane)
                {
                    if (eventBytes + bytes > options.MaxEventBytes || eventClientCount >= options.MaxEventMessages)
                        dropped = true;
                }
                else if (events.Count >= options.MaxEventMessages * 2)
                {
                    dropped = true;
                }
                if (!dropped)
                {
                    events.AddLast(new HubEvent { Kind = HubEvent.KindMessage, Message = message, Bytes = bytes });
                    eventBytes += bytes;
                    if (clientPlane)
                        eventClientCount++;
                }
            }
            if (dropped)
            {
                ICounter dropCounter;
                lock (dropGate)
                {
                    // one handle per kind, made on first use (a flood must not build a metric name per message)
                    if (clientPlane)
                        dropCounter = clientDropCounter ?? (clientDropCounter = metrics.Counter("sm_node_events_dropped_total{kind=\"client\"}", "Hub messages the node dropped because its event queue was full"));
                    else
                        dropCounter = controlDropCounter ?? (controlDropCounter = metrics.Counter("sm_node_events_dropped_total{kind=\"control\"}", "Hub messages the node dropped because its event queue was full"));
                }
                dropCounter.Inc();                       // (the metric first: whoever sees the drop counted in EventDrops finds it in the metric too)
                Interlocked.Increment(ref eventDrops);
                if (!clientPlane)
                {
                    Violation(link, "a flood of control messages");
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Queues an event for Pump. A terminal event is never dropped. Link changes and refusals are BOUNDED (<see cref="MaxLinkEvents"/>): an application that never pumps, or a hub that lets the node in and drops it again and again, cannot grow the queue
        /// without limit; the OLDEST such event goes first (the newest ones say where things stand now, and <see cref="NodeAgent.State"/> is readable at any time).
        /// </summary>
        private void EnqueueEvent(HubEvent e, long bytes, bool essential)
        {
            e.Bytes = bytes;
            lock (eventGate)
            {
                if (e.IsLinkEvent)
                {
                    if (eventLinkCount >= MaxLinkEvents)
                    {
                        for (LinkedListNode<HubEvent> n = events.First; n != null; n = n.Next)
                        {
                            if (!n.Value.IsLinkEvent)
                                continue;
                            events.Remove(n);
                            eventBytes -= n.Value.Bytes;
                            eventLinkCount--;
                            Interlocked.Increment(ref eventDrops);
                            break;
                        }
                    }
                    eventLinkCount++;
                }
                events.AddLast(e);
                eventBytes += bytes;
            }
        }

        // ------------------------------------------------------------------ terminal
        private void GoTerminal(NodeExitTrigger trigger, string detail)
        {
            if (terminal)
                return;
            terminalTrigger = trigger;
            terminal = true;
            lock (outGate)
            {
                linkUp = false;
                Interlocked.Exchange(ref currentLinkSeq, 0);
            }
            linkUpGauge.Set(0);
            if (trigger == NodeExitTrigger.Fenced || trigger == NodeExitTrigger.Revoked)
                fencedCounter.Inc();
            NodeExitPlan plan = NodeExitPolicy.For(trigger);
            log.Security("the hub link ended for good", "trigger", trigger.ToString(), "detail", detail ?? "");
            EnqueueEvent(new HubEvent { Kind = HubEvent.KindTerminal, Terminal = new NodeTerminalEvent(trigger, plan, detail) }, 0, true);
            SetState(HubClientState.Terminal);
            rpc.Terminate();
        }

        // =============================================================== the link as the request machine sees it
        private sealed class LinkAdapter : IRpcLink
        {
            private readonly ClientLink link;
            private readonly long maxBytes;
            private readonly int maxMessages;

            public LinkAdapter(ClientLink link, SecureTcpOptions options)
            {
                this.link = link;
                maxBytes = options.MaxSendQueueBytes;
                maxMessages = options.MaxSendQueueMessages;
            }

            public bool IsOpen => link.IsOpen;

            public bool HasRoom(LinkPriority priority, int bytes)
            {
                if (priority == LinkPriority.Control)
                    return true; // the transport keeps a reserve for control messages
                return link.QueuedBytes + bytes <= maxBytes / 2 && link.QueuedMessages + 1 <= maxMessages / 2;
            }

            public EnqueueResult Send(byte[] message, LinkPriority priority) => link.Send(message, priority);
        }
    }
}
#endif
