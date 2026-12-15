using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Hub
{
    /// <summary>
    /// THE HUB'S ACCOUNT FRONT: where the players' login channel ends in a cluster. A game-server node only relays opaque frames (a blind relay: <see cref="GameNet.Cluster.RemoteAccountGateway"/>); the secure channel, the password, the
    /// account name, the character list and every other word of the account conversation live HERE, in the same <see cref="LocalAccountGateway"/> the single-process server uses, over the hub's own database. What the hub decides goes back to the
    /// node as a <see cref="LinkGatewayEvent"/> with a PSEUDONYM where the in-process event carries an account id (the node never learns an account id or a name).
    /// <list type="bullet">
    /// <item><b>Keys.</b> Every client connection of every node link gets a hub-wide connection key for the gateway; the front maps (link, the node's connection key) to it and back. A frame, a violation or a close for a connection the front does not know is ignored.</item>
    /// <item><b>Roles.</b> Every DECRYPTED account operation is checked against the link's role table (<see cref="NodeSession.MayRelayAccountOp"/>): a city node may relay everything a client does, a dungeon node a redeem and nothing else. An operation the role may not relay is a wrong-state violation.</item>
    /// <item><b>Enter.</b> The gateway's EnterWorld event becomes a GRANT (<see cref="GrantTable"/>: single use, bound to the connection and the link, at most two per account) and an EnterWorld event to the node, which then calls AcquireLease. The node's answer (EnterResult) is what the player reads. A node that is not a city, is draining, or a hub in maintenance refuses at once.</item>
    /// <item><b>What this front does NOT do yet</b> (page 17 of the documentation): the takeover of a character that is held by another node (the player is told "already in the world" and tries again; the lease runs out by itself), the redirect and redeem coordinator (a redeem is refused: no <see cref="IRedeemService"/>) and run orchestration.</item>
    /// </list>
    /// <para>Threading: the plane methods are called on the node links' reader threads and only hand frames to the gateway (heavy work runs on the gateway's own worker queue); a pump thread of the front runs the finished work and the timers. The gateway's callbacks run under its lock: the front takes its own lock only inside them and never while it calls the gateway.</para>
    /// </summary>
    public sealed class HubAccountFront : IClientPlane, IDisposable
    {
        private const long GrantTtlMs = 20_000;

        private sealed class Conn
        {
            public long GatewayKey;
            public NodeSession Node;
            public long NodeConnKey;
        }

        private readonly HubContext hub;
        private readonly LocalAccountGateway gateway;
        private readonly object gate = new object();
        private readonly Dictionary<long, Conn> byGateway = new Dictionary<long, Conn>();
        private readonly Dictionary<KeyValuePair<ulong, long>, Conn> byNode = new Dictionary<KeyValuePair<ulong, long>, Conn>();
        private readonly ConcurrentQueue<Action> deferred = new ConcurrentQueue<Action>();
        private readonly Thread pump;
        private readonly ManualResetEventSlim wake = new ManualResetEventSlim(false);
        private volatile bool stopping;
        private long nextKey;
        private bool disposed;

        /// <summary>The gateway this front owns (read-only use: its guard, its defence level, its counters).</summary>
        public LocalAccountGateway Gateway => gateway;

        /// <summary>Client connections the front tracks now.</summary>
        public int ClientCount
        {
            get
            {
                lock (gate)
                    return byGateway.Count;
            }
        }

        /// <param name="hub">The hub's context (clock, grants, pseudonyms, registry, database).</param>
        /// <param name="accounts">The account service over the HUB's database (built with the hub's clock and pepper).</param>
        /// <param name="identity">The hub's identity: clients pin its public key (they talk to the hub through a node).</param>
        /// <param name="settings">What the hub tells and allows clients (server name, registration, invite codes). The dev logins must be off.</param>
        public HubAccountFront(HubContext hub, AccountService accounts, ServerIdentity identity, AccountSettings settings, ILogSink sink = null, IMetrics metrics = null, AccountWorkQueue work = null)
        {
            this.hub = hub ?? throw new ArgumentNullException(nameof(hub));
            if (accounts == null || identity == null || settings == null)
                throw new ArgumentNullException(accounts == null ? nameof(accounts) : identity == null ? nameof(identity) : nameof(settings));
            HubGuards.RequireNoDevLogin(settings);
            var context = new AccountHandlerContext
            {
                Db = hub.Db,
                Accounts = accounts,
                Settings = settings,
                Profiles = new OpaqueProfileValidator(),
                Responder = new SecureResponder(identity.Accepted),
                ServerPublicKey = identity.Current.Public,
                AcceptedPublicKeys = identity.Accepted.Select(k => k.Public).ToList(),
                Sink = sink ?? NullLogSink.Instance,
                Metrics = metrics ?? NullMetrics.Instance,
                OpAllowed = MayRelay,
                TakeUpstreamHandshake = TakeNodeHandshake,
                RefundUpstreamHandshake = RefundNodeHandshake,
            };
            if (work != null)
                context.Work = work;
            gateway = new LocalAccountGateway(context);
            gateway.SendToClient += OnSendToClient;
            gateway.Event += OnGatewayEvent;
            pump = new Thread(PumpLoop) { IsBackground = true, Name = "SM-Hub-AccountFront" };
            pump.Start();
        }

        // ====================================================================== the plane (node -> hub)
        public void ClientOpen(NodeSession node, long connKey, string claimedIp)
        {
            var conn = new Conn { GatewayKey = Interlocked.Increment(ref nextKey), Node = node, NodeConnKey = connKey };
            lock (gate)
            {
                // the link handler never opens a key twice (its client table refuses a key that is not above the highest it saw): a second open of a key the front already tracks would orphan the first, so it is ignored
                if (disposed || byNode.ContainsKey(new KeyValuePair<ulong, long>(node.Id, connKey)))
                    return;
                byGateway[conn.GatewayKey] = conn;
                byNode[new KeyValuePair<ulong, long>(node.Id, connKey)] = conn;
            }
            // the address is the node's CLAIM (a hint): the gateway's guard treats an unreadable one as a shared, limited pool and never as an exemption; there is no "host's own client" on a node link
            gateway.OpenClient(conn.GatewayKey, claimedIp ?? "", false);
        }

        public void ClientFrame(NodeSession node, long connKey, byte[] frame)
        {
            if (TryFind(node, connKey, out Conn c))
                gateway.OnClientFrame(c.GatewayKey, frame);
        }

        public void ClientClosed(NodeSession node, long connKey)
        {
            if (TryFind(node, connKey, out Conn c))
            {
                Forget(c);
                gateway.CloseClient(c.GatewayKey);
            }
        }

        public void ClientViolation(NodeSession node, long connKey, string reason, double weight)
        {
            if (TryFind(node, connKey, out Conn c))
                gateway.Violation(c.GatewayKey, reason, weight);
        }

        public void EnterResult(NodeSession node, long connKey, LinkEnterReason reason)
        {
            if (TryFind(node, connKey, out Conn c))
                gateway.ReportEnter(c.GatewayKey, reason == LinkEnterReason.Ok, EnterTexts.TextFor(reason));
        }

        public void WorldLeft(NodeSession node, long connKey)
        {
            if (TryFind(node, connKey, out Conn c))
                gateway.ReportWorldLeft(c.GatewayKey);
        }

        public void LinkClosed(NodeSession node)
        {
            var mine = new List<Conn>();
            lock (gate)
                foreach (Conn c in byGateway.Values)
                    if (ReferenceEquals(c.Node, node) || c.Node.Id == node.Id)
                        mine.Add(c);
            foreach (Conn c in mine)
            {
                Forget(c);
                gateway.CloseClient(c.GatewayKey);
            }
            hub.Grants.RevokeSession(node.Id);
        }

        // ====================================================================== the gateway (hub -> node)
        private void OnSendToClient(long gatewayKey, byte[] frame)
        {
            if (!TryFindGateway(gatewayKey, out Conn c))
                return;
            try
            {
                c.Node.SendToClient(c.NodeConnKey, frame);
            }
            catch (Exception e)
            {
                hub.Alarm("front_send_fault", c.Node.NodeId, "a frame for a player could not be handed to its node (type " + e.GetType().Name + ")");
            }
        }

        private void OnGatewayEvent(GatewayEvent e)
        {
            if (!TryFindGateway(e.ConnKey, out Conn c))
                return;
            NodeSession node = c.Node;
            try
            {
                switch (e.Kind)
                {
                    case GatewayEventKind.Authenticated:
                        node.SendGatewayEvent(new LinkGatewayEvent(c.NodeConnKey, LinkGatewayKind.Authenticated, hub.Pseudonyms.For(node.NodeId, e.AccountId), "", "", "", 0, "", false));
                        break;
                    case GatewayEventKind.EnterWorld:
                        Enter(c, e);
                        break;
                    case GatewayEventKind.LeaveWorld:
                        node.SendGatewayEvent(new LinkGatewayEvent(c.NodeConnKey, LinkGatewayKind.LeaveWorld, hub.Pseudonyms.For(node.NodeId, e.AccountId), e.CharacterId, "", "", 0, "", false));
                        break;
                    case GatewayEventKind.Kick:
                        node.SendGatewayEvent(new LinkGatewayEvent(c.NodeConnKey, LinkGatewayKind.Kick, "", "", "", "", 0, Fixed(e.Reason), false));
                        Forget(c);
                        break;
                    case GatewayEventKind.Closed:
                        if (!e.ByRelay)
                            node.SendGatewayEvent(new LinkGatewayEvent(c.NodeConnKey, LinkGatewayKind.Closed, "", "", "", "", 0, Fixed(e.Reason), e.Abuse));
                        else
                            hub.Grants.RevokeConnection(node.Id, c.NodeConnKey);
                        Forget(c);
                        break;
                    case GatewayEventKind.Redeemed:
                        // no redeem service is wired (the redirect coordinator is not built): the gateway never raises this without one
                        break;
                }
            }
            catch (ProtocolException)
            {
                hub.Alarm("front_encode", node.NodeId, "an account decision could not be encoded for a node");
            }
            catch (Exception fault)
            {
                // whatever it was, it must not travel up into the account gateway (it holds its own lock while it raises an event): the decision is lost, the player's client times out or is told again, the hub goes on
                hub.Alarm("front_event_fault", node.NodeId, "an account decision raised an unexpected exception (type " + fault.GetType().Name + ")");
            }
        }

        private void Enter(Conn c, GatewayEvent e)
        {
            NodeSession node = c.Node;
            if (node.Role != LinkRole.City)
            {
                Refuse(c, EnterTexts.NotNow); // only a city hosts a player that enters from the character list
                return;
            }
            if (hub.Registry.Maintenance || node.Draining || node.Frozen || !node.IsOpen)
            {
                Refuse(c, LinkEnterReasons.Text(LinkEnterReason.Maintenance));
                return;
            }
            GrantIssue issue = hub.Grants.Issue(node, c.NodeConnKey, e.AccountId, e.CharacterId, GrantTtlMs);
            if (!issue.Issued)
            {
                Refuse(c, issue.Refusal == GrantRefusal.AccountLimit ? EnterTexts.Busy : EnterTexts.NotNow);
                return;
            }
            if (!node.SendGatewayEvent(new LinkGatewayEvent(c.NodeConnKey, LinkGatewayKind.EnterWorld, hub.Pseudonyms.For(node.NodeId, e.AccountId), e.CharacterId, "", "", issue.Grant.Id, "", false)))
            {
                hub.Grants.RevokeConnection(node.Id, c.NodeConnKey);
                Refuse(c, EnterTexts.Busy);
            }
        }

        /// <summary>Answers an EnterWorld with a refusal for the client. Deferred: the gateway is inside its own event callback.</summary>
        private void Refuse(Conn c, string text)
        {
            long key = c.GatewayKey;
            deferred.Enqueue(() => gateway.ReportEnter(key, false, text));
            wake.Set();
        }

        /// <summary>A text for a node's event: the gateway's own reasons are fixed sentences, but a node must never be handed anything that does not fit its field.</summary>
        private static string Fixed(string reason)
        {
            string r = reason ?? "";
            return r.Length > ClusterLimits.MaxMessageChars ? r.Substring(0, ClusterLimits.MaxMessageChars) : r;
        }

        // ====================================================================== the role table
        private bool MayRelay(long gatewayKey, byte op) => TryFindGateway(gatewayKey, out Conn c) && c.Node.MayRelayAccountOp(op);

        /// <summary>The per-node handshake budget (the backstop against a node that lies about the addresses of its clients): one token per hello that is about to cost elliptic-curve work.</summary>
        private bool TakeNodeHandshake(long gatewayKey) => TryFindGateway(gatewayKey, out Conn c) && c.Node.TryTakeHandshake();

        private void RefundNodeHandshake(long gatewayKey)
        {
            if (TryFindGateway(gatewayKey, out Conn c))
                c.Node.RefundHandshake();
        }

        // ====================================================================== bookkeeping
        private bool TryFind(NodeSession node, long connKey, out Conn conn)
        {
            lock (gate)
                return byNode.TryGetValue(new KeyValuePair<ulong, long>(node.Id, connKey), out conn);
        }

        private bool TryFindGateway(long gatewayKey, out Conn conn)
        {
            lock (gate)
                return byGateway.TryGetValue(gatewayKey, out conn);
        }

        private void Forget(Conn c)
        {
            lock (gate)
            {
                byGateway.Remove(c.GatewayKey);
                byNode.Remove(new KeyValuePair<ulong, long>(c.Node.Id, c.NodeConnKey));
            }
        }

        private void PumpLoop()
        {
            while (!stopping)
            {
                try
                {
                    gateway.Pump();
                    while (deferred.TryDequeue(out Action a))
                        a();
                }
                catch (Exception e)
                {
                    hub.Alarm("front_pump_fault", null, "the account front's pump caught an unexpected exception (type " + e.GetType().Name + ")");
                }
                wake.Wait(10);
                wake.Reset();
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
            wake.Set();
            if (pump.IsAlive && pump != Thread.CurrentThread)
                pump.Join(2000);
            gateway.Dispose();
        }
    }
}
