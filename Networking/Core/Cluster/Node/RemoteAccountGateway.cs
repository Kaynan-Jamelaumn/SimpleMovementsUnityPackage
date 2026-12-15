#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// The account gateway of a game-server NODE in cluster mode: a BLIND RELAY. The client's secure channel ends at the HUB (the client pinned the hub's key), so everything a client sends is an opaque frame the node forwards (<c>ClientFrame</c>) and everything the hub answers
    /// is an opaque frame the node hands back (<c>ToClient</c>): the node never sees a password, an account name, a character list or any other content of the account conversation. What the hub DECIDES arrives as a gateway event with a PSEUDONYM where the in-process gateway
    /// carries an account id; <c>AccountName</c> is always empty.
    /// <list type="bullet">
    /// <item><b>Keys.</b> The caller's connection key (a network library's id, which may be reused) is mapped to a node-monotonic WIRE key that is never reused in the process's life (<c>connKey</c> of the link). Messages of the hub for a key this node never opened, or already closed, are dropped,
    /// and so are frames still queued for a client that has been closed meanwhile: a reused caller key can never receive a frame meant for the connection that held it before.</item>
    /// <item><b>Caps.</b> A frame is at most <see cref="ClusterLimits.MaxClientFrameBytes"/> bytes (longer: dropped, counted, reported to the hub as a violation of 5 strikes: it is never forwarded); each connection has a frame and a byte budget per second (a backstop for the hub's own guards);
    /// at most <see cref="NodeOptions.MaxClients"/> connections are tracked; every queue is bounded.</item>
    /// <item><b>Claimed address.</b> <c>remoteIp</c> goes up as a HINT (<c>claimedIp</c>); <c>isLocalHost</c> is dropped: there is no such flag on the node link.</item>
    /// <item><b>A connection the hub ended</b> (<c>Kick</c>, or <c>Closed</c>: the account session is over): the hub forgets it when it decides, and every message about a connection it does not know counts against the whole LINK (the hub closes a link that piles them up,
    /// and with it every login in progress). So the moment the message reaches the link thread (<see cref="NoteGatewayEvent"/>, before the application's next <see cref="Pump"/>) nothing more is forwarded for it: its frames, strikes, enter results and its close are dropped
    /// here (counted). The frames the hub sent BEFORE the end are still delivered, in order, and the event is raised at <see cref="Pump"/>, which also forgets the connection; the game's own <see cref="CloseClient"/> sends no <c>ClientClosed</c> for it.
    /// Connection keys go on the wire in increasing order even when several threads open connections at once (the hub refuses a key that is not above the highest it saw).</item>
    /// <item><b>A lost link.</b> Client connections belong to ONE link (the hub keys them on it): each is bound to the node-local sequence number of the link it was opened on (<see cref="HubClient.CurrentLinkSeq"/>) and everything it sends travels only on that link
    /// (<see cref="HubClient.SendOnLink"/>). When that link ends every client of it gets a <see cref="GatewayEventKind.Closed"/> event with <c>ByRelay = true</c> (the account session is gone, the connection is not: a player already in the world keeps playing,
    /// a client that was still logging in is dropped by the glue) and its frames are no longer forwarded. A client is also found stale the moment it tries to use a link that is not its own, so the cleanup does not depend on when the application pumps the link-down event,
    /// and a late link-down event never closes a client of a NEWER link.</item>
    /// <item><b>Role.</b> <c>WorldLeft</c> is a city message and <c>EnterWorld</c>/<c>LeaveWorld</c> events are only ever sent to a city: the node refuses to send the first from another role (the hub would close the link) and drops the others.</item>
    /// </list>
    /// <para>Threading: every entry point may be called from any thread and only queues or sends; <b>every callback</b> (<see cref="SendToClient"/>, <see cref="Event"/>, <see cref="LinkEvent"/>) is raised from <see cref="Pump"/> on the caller's thread, with no lock held.</para>
    /// </summary>
    public sealed class RemoteAccountGateway : IAccountGateway
    {
        /// <summary>The strike weight (in strikes) of a frame longer than the cap: the account handler's own weight for an oversized frame.</summary>
        public const double OversizeFrameStrikes = 5.0;

        private sealed class Client
        {
            public long CallerKey;
            public long WireKey;
            /// <summary>The node-local sequence number of the link this connection belongs to.</summary>
            public long LinkSeq;
            public double FrameTokens;
            public double ByteTokens;
            public long LastRefill;
            /// <summary>The hub said it ended this connection (Kick) or its account session (Closed); the event itself waits for the next Pump. Nothing more is forwarded for it.</summary>
            public bool HubClosed;
        }

        /// <summary>A frame for a client, kept with the wire key it was addressed to so that it is dropped when that client is gone by the time it would be delivered.</summary>
        private struct ToClientItem
        {
            public long WireKey;
            public long CallerKey;
            public byte[] Frame;
        }

        private readonly HubClient hub;
        private readonly NodeOptions options;
        private readonly byte[] serverKey;
        private readonly IMonotonicClock clock;
        private readonly NodeRole role;
        private readonly SMLog log;
        private readonly LogLimiter limiter;
        private readonly IMetrics metrics;
        private readonly object gate = new object();
        /// <summary>Serialises <see cref="OpenClient"/> (wire keys must reach the hub in increasing order). Taken before <see cref="gate"/>, never the other way round.</summary>
        private readonly object openGate = new object();
        private readonly Dictionary<long, Client> byCaller = new Dictionary<long, Client>();
        private readonly Dictionary<long, Client> byWire = new Dictionary<long, Client>();
        /// <summary>One thing the hub said about a client: a frame for it or an event. They share ONE queue so that they come out in the order the hub sent them (a notice that precedes a kick reaches the player before the connection ends).</summary>
        private struct HubItem
        {
            public bool IsEvent;
            public ToClientItem Frame;
            public LinkGatewayEvent Event;
        }

        private readonly Queue<HubItem> fromHub = new Queue<HubItem>();
        private readonly Queue<GatewayEvent> localEvents = new Queue<GatewayEvent>();
        private int queuedFrames;
        private int queuedEvents;
        private long toClientBytes;
        private long nextWireKey;
        private long dropped;
        private long oversize;
        private long throttled;
        private bool disposed;

        public event Action<long, byte[]> SendToClient;
        public event Action<GatewayEvent> Event;
        /// <summary>The hub's event in full (the in-process <see cref="GatewayEvent"/> has no field for the grant id or the run id of a dungeon arrival).</summary>
        public event Action<LinkGatewayEvent> LinkEvent;

        internal RemoteAccountGateway(HubClient hub, NodeOptions options, byte[] serverPublicKey, NodeRole role, IMonotonicClock clock, SMLog log, LogLimiter limiter, IMetrics metrics)
        {
            this.hub = hub ?? throw new ArgumentNullException(nameof(hub));
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            if (serverPublicKey == null || serverPublicKey.Length != Curve25519.KeySize)
                throw new ArgumentException("The hub's public key is 32 bytes.", nameof(serverPublicKey));
            serverKey = (byte[])serverPublicKey.Clone();
            this.role = role;
            this.clock = clock ?? StopwatchMonotonicClock.Instance;
            this.log = log ?? new SMLog(null, "node.gateway");
            this.limiter = limiter ?? new LogLimiter();
            this.metrics = metrics ?? NullMetrics.Instance;
        }

        /// <summary>The HUB's identity public key: what clients pin (they talk to the hub through this node). A copy.</summary>
        public byte[] ServerPublicKey => (byte[])serverKey.Clone();

        /// <summary>Client connections tracked now.</summary>
        public int ClientCount
        {
            get { lock (gate) return byCaller.Count; }
        }

        /// <summary>Frames and messages dropped (unknown or closed connection, a full queue, no link, over a budget, too long).</summary>
        public long Dropped => Interlocked.Read(ref dropped);

        public long OversizeFrames => Interlocked.Read(ref oversize);

        public long ThrottledFrames => Interlocked.Read(ref throttled);

        /// <summary>Frames for clients and hub events waiting for <see cref="Pump"/>.</summary>
        public int PendingCount
        {
            get
            {
                lock (gate)
                    return fromHub.Count + localEvents.Count;
            }
        }

        public bool IsOpen(long connKey)
        {
            lock (gate)
                return byCaller.ContainsKey(connKey);
        }

        /// <summary>The wire key of a connection (what the node report and the hub use for it).</summary>
        public bool TryGetWireKey(long connKey, out long wireKey)
        {
            lock (gate)
            {
                if (byCaller.TryGetValue(connKey, out Client c))
                {
                    wireKey = c.WireKey;
                    return true;
                }
            }
            wireKey = 0;
            return false;
        }

        private readonly object dropGate = new object();
        private readonly Dictionary<string, ICounter> dropCounters = new Dictionary<string, ICounter>(StringComparer.Ordinal);

        /// <summary>Counts a dropped client-plane message. The metric handle is looked up once per reason (a closed set of literals): a flood of junk from a hostile client or hub must not make the node build a metric name per message.</summary>
        private void Drop(string reason)
        {
            Interlocked.Increment(ref dropped);
            ICounter counter;
            lock (dropGate)
            {
                if (!dropCounters.TryGetValue(reason, out counter))
                {
                    counter = metrics.Counter("sm_node_gateway_dropped_total{reason=\"" + reason + "\"}", "Client-plane messages the node dropped");
                    dropCounters[reason] = counter;
                }
            }
            counter.Inc();
        }

        // =============================================================== from the game (any thread)
        public void OpenClient(long connKey, string remoteIp, bool isLocalHost)
        {
            // The hub refuses (and closes the link over) a connection key that is not above every key it saw on the link: a key is handed out AND its ClientOpen queued as ONE step, so that two threads opening connections at once can never put key 6 on the wire before key 5.
            lock (openGate)
            {
                Client client = null;
                string refusal = null;
                long linkSeq = hub.CurrentLinkSeq;
                lock (gate)
                {
                    if (disposed || byCaller.ContainsKey(connKey))
                        return;
                    if (linkSeq == 0)
                        refusal = "The server is not ready: try again in a moment.";
                    else if (byCaller.Count >= options.MaxClients)
                        refusal = "The server is full: try again in a moment.";
                    else
                    {
                        client = new Client { CallerKey = connKey, WireKey = ++nextWireKey, LinkSeq = linkSeq, FrameTokens = options.ClientFramesPerSecond * 2.0, ByteTokens = options.ClientBytesPerSecond * 2.0, LastRefill = clock.NowMs };
                        byCaller[connKey] = client;
                        byWire[client.WireKey] = client;
                    }
                }
                if (client == null)
                {
                    Drop("open_refused");
                    QueueLocal(new GatewayEvent { Kind = GatewayEventKind.Kick, ConnKey = connKey, Reason = refusal });
                    return;
                }
                HubSendResult r = hub.SendOnLink(client.LinkSeq, new LinkClientOpen(client.WireKey, LinkText.Sanitize(remoteIp, ClusterLimits.MaxClaimedIpChars)));
                if (r != HubSendResult.Queued)
                {
                    Forget(client);
                    Drop("open_not_sent");
                    QueueLocal(new GatewayEvent { Kind = GatewayEventKind.Kick, ConnKey = connKey, Reason = "The server is not ready: try again in a moment." });
                }
            }
        }

        public void OnClientFrame(long connKey, byte[] frame)
        {
            Client c;
            bool hubClosed = false;
            lock (gate)
            {
                if (disposed || !byCaller.TryGetValue(connKey, out c))
                {
                    Drop("unknown_client");
                    return;
                }
                hubClosed = c.HubClosed;
            }
            if (hubClosed)
            {
                Drop("closed_by_hub");
                return;
            }
            if (frame == null || frame.Length == 0)
            {
                Drop("empty_frame");
                return;
            }
            if (frame.Length > ClusterLimits.MaxClientFrameBytes)
            {
                Interlocked.Increment(ref oversize);
                Drop("oversize");
                SendFor(c, new LinkClientViolation(c.WireKey, "oversized frame", (ushort)(OversizeFrameStrikes * 1000)));
                return;
            }
            if (!TakeBudget(c, frame.Length))
            {
                Interlocked.Increment(ref throttled);
                Drop("budget");
                SendFor(c, new LinkClientViolation(c.WireKey, "flood", 1000));
                return;
            }
            HubSendResult r = SendFor(c, new LinkClientFrame(c.WireKey, frame));
            if (r != HubSendResult.Queued)
                Drop(r == HubSendResult.QueueFull ? "queue_full" : "no_link");
        }

        private bool TakeBudget(Client c, int bytes)
        {
            lock (gate)
            {
                long now = clock.NowMs;
                long elapsed = now - c.LastRefill;
                if (elapsed > 0)
                {
                    c.LastRefill = now;
                    c.FrameTokens = Math.Min(options.ClientFramesPerSecond * 2.0, c.FrameTokens + elapsed * options.ClientFramesPerSecond / 1000.0);
                    c.ByteTokens = Math.Min(options.ClientBytesPerSecond * 2.0, c.ByteTokens + elapsed * options.ClientBytesPerSecond / 1000.0);
                }
                if (c.FrameTokens < 1.0 || c.ByteTokens < bytes)
                    return false;
                c.FrameTokens -= 1.0;
                c.ByteTokens -= bytes;
                return true;
            }
        }

        public void CloseClient(long connKey)
        {
            Client c;
            lock (gate)
            {
                if (!byCaller.TryGetValue(connKey, out c))
                    return;
                byCaller.Remove(connKey);
                byWire.Remove(c.WireKey);
            }
            if (c.HubClosed)
                return; // the hub ended it itself: it needs no word from us, and a message about a connection it already forgot counts against the whole link
            hub.SendOnLink(c.LinkSeq, new LinkClientClosed(c.WireKey)); // a client of a link that is gone needs no message: the hub forgot it with the link
        }

        /// <summary>Strike points for a connection (a hint: the hub weighs it and caps it). Weights below or at zero are ignored.</summary>
        public void Violation(long connKey, string reason, double weight)
        {
            if (!(weight > 0) || double.IsNaN(weight))
                return;
            Client c;
            lock (gate)
                if (!byCaller.TryGetValue(connKey, out c) || c.HubClosed)
                    return;
            int milli = (int)Math.Min(ClusterLimits.MaxViolationWeightMilli, Math.Round(weight * 1000.0));
            string text = LinkText.Sanitize(reason, ClusterLimits.MaxReasonChars);
            if (text.Length == 0)
                text = "violation";
            SendFor(c, new LinkClientViolation(c.WireKey, text, (ushort)Math.Max(0, milli)));
        }

        /// <summary>The answer to an EnterWorld or Redeemed event. A node cannot choose what a player reads: the text is mapped to the wire's closed set with <see cref="EnterTexts.ReasonFor"/> (the glue's own refusal texts: full, held, moving...; any other text is <see cref="LinkEnterReason.Failed"/>) and the hub says the words.</summary>
        public void ReportEnter(long connKey, bool ok, string message)
        {
            LinkEnterReason reason = LinkEnterReason.Ok;
            if (!ok)
            {
                reason = EnterTexts.ReasonFor(message);
                if (reason == LinkEnterReason.Ok)
                    reason = LinkEnterReason.Failed;   // a refusal never reads as success (an empty text maps to Ok)
            }
            ReportEnter(connKey, reason);
        }

        public void ReportEnter(long connKey, LinkEnterReason reason)
        {
            Client c;
            lock (gate)
                if (!byCaller.TryGetValue(connKey, out c) || c.HubClosed)
                    return;
            SendFor(c, new LinkEnterResult(c.WireKey, reason));
        }

        /// <summary>The answer to a LeaveWorld event (a city message: another role never sends it).</summary>
        public void ReportWorldLeft(long connKey)
        {
            if (role != NodeRole.City)
            {
                limiter.Write(log, LogLevel.Warn, "worldleft-role", "WorldLeft is a city message: not sent by this role");
                return;
            }
            Client c;
            lock (gate)
                if (!byCaller.TryGetValue(connKey, out c) || c.HubClosed)
                    return;
            SendFor(c, new LinkWorldLeft(c.WireKey));
        }

        /// <summary>Sends a message that belongs to the client's link. A refusal because that link is gone ends the client (once): it is stale.</summary>
        private HubSendResult SendFor(Client c, ClusterMessage message)
        {
            HubSendResult r = hub.SendOnLink(c.LinkSeq, message);
            if (r == HubSendResult.LinkDown)
                EndStale(c);
            return r;
        }

        /// <summary>The client's link is not the live one: its account session is gone at the hub. Forget it and tell the game once (the connection itself is not ended here).</summary>
        private void EndStale(Client c)
        {
            lock (gate)
            {
                if (!byCaller.TryGetValue(c.CallerKey, out Client current) || !ReferenceEquals(current, c))
                    return;
                byCaller.Remove(c.CallerKey);
                byWire.Remove(c.WireKey);
                if (localEvents.Count < options.MaxEventMessages)
                    localEvents.Enqueue(new GatewayEvent { Kind = GatewayEventKind.Closed, ConnKey = c.CallerKey, ByRelay = true, Reason = "The connection to the account service was lost." });
            }
        }

        // =============================================================== from the hub (the agent's pump)
        /// <summary>
        /// The hub ended a connection (Kick) or its account session (Closed): called on the LINK thread the moment the message arrives, before the application hears of it at its next Pump. From now on nothing is forwarded to the hub for the connection (its frames,
        /// strikes, enter results and its close are dropped here): the hub forgot it when it decided, and every message about a connection it does not know counts against the whole LINK (<c>ClientTable.NoteUnknown</c>: past a handful it closes the link of the node,
        /// and with it the login of everybody who is connecting). Without this, a client that keeps sending in the moments between the hub's decision and the application's next frame could cut its node off. Frames the hub sent BEFORE the kick are still delivered, in
        /// order, at Pump; the event itself is raised there and the connection is forgotten there (or earlier by <see cref="CloseClient"/>).
        /// </summary>
        internal void NoteGatewayEvent(LinkGatewayEvent e)
        {
            if (e == null || (e.Kind != LinkGatewayKind.Kick && e.Kind != LinkGatewayKind.Closed))
                return;
            lock (gate)
                if (byWire.TryGetValue(e.ConnKey, out Client c))
                    c.HubClosed = true;
        }

        /// <summary>A frame for a client (hub to node). Called from <see cref="NodeAgent.Pump"/>; raised by <see cref="Pump"/>.</summary>
        internal void Deliver(LinkToClient message)
        {
            lock (gate)
            {
                if (disposed || !byWire.TryGetValue(message.ConnKey, out Client c))
                {
                    Drop("unknown_client");
                    return;
                }
                if (queuedFrames >= options.MaxEventMessages || toClientBytes + message.Length > options.MaxEventBytes)
                {
                    Drop("queue_full");
                    return;
                }
                fromHub.Enqueue(new HubItem { Frame = new ToClientItem { WireKey = c.WireKey, CallerKey = c.CallerKey, Frame = message.Frame } });
                queuedFrames++;
                toClientBytes += message.Length;
            }
        }

        /// <summary>What the hub decided about a client. Called from <see cref="NodeAgent.Pump"/>; raised by <see cref="Pump"/>.</summary>
        internal void Deliver(LinkGatewayEvent message)
        {
            if (role != NodeRole.City && (message.Kind == LinkGatewayKind.EnterWorld || message.Kind == LinkGatewayKind.LeaveWorld))
            {
                limiter.Write(log, LogLevel.Security, "event-role", "the hub sent a city-only gateway event to this node: ignored", "kind", message.Kind.ToString());
                Drop("event_role");
                return;
            }
            lock (gate)
            {
                if (disposed || !byWire.ContainsKey(message.ConnKey))
                {
                    Drop("unknown_client");
                    return;
                }
                if (queuedEvents >= options.MaxEventMessages)
                {
                    Drop("queue_full");
                    return;
                }
                fromHub.Enqueue(new HubItem { IsEvent = true, Event = message });
                queuedEvents++;
            }
        }

        /// <summary>
        /// The link with node-local sequence number <paramref name="linkSeq"/> ended: every client connection of it (or of an older link) is gone at the hub (see the class remarks). Clients of a NEWER link are untouched: the event may reach the pump after
        /// the node reconnected and the game opened new connections.
        /// </summary>
        internal void OnLinkDown(long linkSeq)
        {
            lock (gate)
            {
                List<Client> gone = null;
                foreach (Client c in byCaller.Values)
                    if (c.LinkSeq <= linkSeq)
                        (gone ?? (gone = new List<Client>())).Add(c);
                if (gone == null)
                    return;
                foreach (Client c in gone)
                {
                    byCaller.Remove(c.CallerKey);
                    byWire.Remove(c.WireKey);
                    localEvents.Enqueue(new GatewayEvent { Kind = GatewayEventKind.Closed, ConnKey = c.CallerKey, ByRelay = true, Reason = "The connection to the account service was lost." });
                }
                // what was queued for those clients is void: it is dropped when it comes up at Pump (their wire keys are not tracked any more)
            }
        }

        private void QueueLocal(GatewayEvent e)
        {
            lock (gate)
                if (localEvents.Count < options.MaxEventMessages)
                    localEvents.Enqueue(e);
        }

        private void Forget(Client c)
        {
            lock (gate)
            {
                byCaller.Remove(c.CallerKey);
                byWire.Remove(c.WireKey);
            }
        }

        /// <summary>Raises what is queued on the CALLER's thread, with no lock held: local events (a refused connection, a lost link), the hub's events, then the frames for clients. A subscriber that throws is isolated (logged and counted).</summary>
        public void Pump()
        {
            for (int guard = 0; guard < 100_000; guard++)
            {
                GatewayEvent local = null;
                LinkGatewayEvent remote = null;
                ToClientItem frame = default(ToClientItem);
                bool haveFrame = false;
                long callerKey = 0;
                lock (gate)
                {
                    if (localEvents.Count > 0)
                        local = localEvents.Dequeue();
                    else if (fromHub.Count > 0)
                    {
                        HubItem next = fromHub.Dequeue();
                        if (next.IsEvent)
                        {
                            queuedEvents--;
                            remote = next.Event;
                            if (byWire.TryGetValue(remote.ConnKey, out Client c))
                            {
                                callerKey = c.CallerKey;
                                if (remote.Kind == LinkGatewayKind.Kick || remote.Kind == LinkGatewayKind.Closed)
                                {
                                    byCaller.Remove(c.CallerKey);
                                    byWire.Remove(c.WireKey);
                                }
                            }
                            else
                            {
                                remote = null;
                                Drop("unknown_client");
                            }
                        }
                        else
                        {
                            ToClientItem item = next.Frame;
                            queuedFrames--;
                            toClientBytes -= item.Frame.Length;
                            // only to the client it was addressed to, and only while that client is still tracked: the caller's key may have been reused by a new connection since
                            if (byWire.TryGetValue(item.WireKey, out Client target) && target.CallerKey == item.CallerKey)
                            {
                                frame = item;
                                haveFrame = true;
                            }
                            else
                                Drop("stale_client");
                        }
                    }
                    else
                        break;
                }
                if (local != null)
                    Raise(local);
                else if (remote != null)
                {
                    RaiseLink(remote);
                    Raise(new GatewayEvent
                    {
                        Kind = (GatewayEventKind)(int)remote.Kind,
                        ConnKey = callerKey,
                        AccountId = remote.Pseudonym,
                        AccountName = "",
                        CharacterId = remote.CharacterId,
                        TransferId = remote.TransferId,
                        Reason = remote.Reason,
                        Abuse = remote.Abuse,
                    });
                }
                else if (haveFrame)
                {
                    Action<long, byte[]> handlers = SendToClient;
                    if (handlers != null)
                        foreach (Delegate d in handlers.GetInvocationList())
                        {
                            try
                            {
                                ((Action<long, byte[]>)d)(frame.CallerKey, frame.Frame);
                            }
                            catch (Exception e)
                            {
                                limiter.Write(log, LogLevel.Error, "relay-send", "the relay's send handler threw", "type", e.GetType().Name);
                            }
                        }
                }
            }
        }

        /// <summary>Calls every subscriber, each isolated: one that throws is logged and never stops the others.</summary>
        private void Raise(GatewayEvent e)
        {
            Action<GatewayEvent> handlers = Event;
            if (handlers == null)
                return;
            bool failed = false;
            foreach (Delegate d in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<GatewayEvent>)d)(e);
                }
                catch (Exception ex)
                {
                    failed = true;
                    limiter.Write(log, LogLevel.Error, "relay-event", "the relay's event handler threw", "type", ex.GetType().Name);
                }
            }
            if (failed && (e.Kind == GatewayEventKind.EnterWorld || e.Kind == GatewayEventKind.Redeemed))
                ReportEnter(e.ConnKey, LinkEnterReason.Failed); // the player must not wait for a result nobody will send
        }

        private void RaiseLink(LinkGatewayEvent e)
        {
            Action<LinkGatewayEvent> handlers = LinkEvent;
            if (handlers == null)
                return;
            foreach (Delegate d in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<LinkGatewayEvent>)d)(e);
                }
                catch (Exception ex)
                {
                    limiter.Write(log, LogLevel.Error, "relay-linkevent", "the relay's link-event handler threw", "type", ex.GetType().Name);
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                byCaller.Clear();
                byWire.Clear();
                fromHub.Clear();
                localEvents.Clear();
                queuedFrames = 0;
                queuedEvents = 0;
                toClientBytes = 0;
            }
        }
    }
}
#endif
