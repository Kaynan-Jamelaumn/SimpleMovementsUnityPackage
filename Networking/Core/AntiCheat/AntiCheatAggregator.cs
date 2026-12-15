using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Diagnostics;

namespace GameNet.AntiCheat
{
    /// <summary>What the hub knows about one node's behaviour as an accuser.</summary>
    public readonly struct NodeStats
    {
        public NodeStats(string nodeId, long accepted, long dropped, int autoBansLastHour, bool tripped, int autoKicksLastHour = 0)
        {
            NodeId = nodeId;
            Accepted = accepted;
            Dropped = dropped;
            AutoBansLastHour = autoBansLastHour;
            Tripped = tripped;
            AutoKicksLastHour = autoKicksLastHour;
        }

        public string NodeId { get; }
        /// <summary>Events from this node that were handed to the engine.</summary>
        public long Accepted { get; }
        /// <summary>Events refused (rate limit, a subject the node does not host).</summary>
        public long Dropped { get; }
        /// <summary>Automatic bans attributed to this node in the last hour.</summary>
        public int AutoBansLastHour { get; }
        /// <summary>Automatic kicks attributed to this node in the last hour.</summary>
        public int AutoKicksLastHour { get; }
        /// <summary>The node exceeded its cap of automatic kicks or bans: everything it reports is downgraded to a flag until the cooldown passes or an operator resets it.</summary>
        public bool Tripped { get; }
    }

    /// <summary>
    /// The hub side of the anti-cheat: <c>Report(nodeId, event)</c> merges what every node says about a subject into ONE ledger per account, so a cheater cannot reset their score by hopping between a city and a
    /// dungeon host, and the decision (kick, temporary ban) is taken once, at the hub.
    /// <para><b>A node is assumed compromisable, so the hub FAILS CLOSED:</b> without an ownership hook (and without an explicit <c>acceptUnverifiedSubjects: true</c>) every node report is recorded as evidence, but can only raise a flag, never a kick or a ban. It can only accuse, never act: a hostile node that reports accusation after accusation must not be able to mass-ban accounts. So (1) each node has a budget of events per
    /// second; (2) an optional hook lets the hub refuse reports about subjects the node does not currently host (a node can only accuse its own players); (3) the number of AUTOMATIC BANS attributable to one node is capped
    /// per hour (<see cref="AntiCheatSettings.NodeMaxAutoBansPerHour"/>, design: 3): the next one trips that node, and everything it reports is downgraded to a flag for the cooldown, with an alarm
    /// (<c>sm_anticheat_node_trips_total</c>, a security log line, <see cref="GetNodeStats"/>); automatic KICKS from one node are capped the same way (<see cref="AntiCheatSettings.NodeMaxAutoKicksPerHour"/>), so a node cannot use up the
    /// hub-wide kick budget either; a node's own cap is always checked BEFORE the hub-wide one, so the node that asks too much is the one that is named and downgraded, and it cannot trip the breaker that stops the other nodes
    /// merely by asking; (4) the hub-wide breaker of the engine caps all nodes together; (5) a kick the hub asks for reaches the node that reported the subject, with a connection key that node itself reported
    /// (<see cref="IOriginAwareEnforcement"/>: a key remembered from another node is never sent to this one).</para>
    /// <para>The aggregator accepts the same closed set of events as the engine: nodes forward the low-rate ones (invalid requests, value events, transfers, logins) and may forward the high-rate ones
    /// (<see cref="InputSampleEvent"/>, <see cref="ViewClaimEvent"/>, <see cref="AimSampleEvent"/>) in batches or summarised (the cadence monitor works in tick differences, so one summed sample per second is fine).
    /// Off without settings, Shadow with them, exactly like the engine.</para>
    /// <para><b>What it cannot do:</b> tell a lying node from a truthful one. A node that holds a subject legitimately can still invent evidence about it (bounded by the caps and visible in the evidence's
    /// <c>origin</c>); the control is the cap and the alarm, not trust. The ownership hook is asked about the subject of an event, and for a transfer about the GIVER only (the receiver of a mail may be offline, hosted by no node): a hostile node can therefore name any account as the receiver of a fabricated transfer, which at worst adds a flag for a human on that account (the mule graph can only flag) or explains a rise in its balance; both are bounded by the node's event budget and visible in the evidence's origin. It also does not decide which subjects a node hosts: the hub wires that in through the ownership hook.</para>
    /// Thread-safe.
    /// </summary>
    public sealed class AntiCheatAggregator
    {
        private sealed class NodeState
        {
            public RateBucket Events;
            public RateBucket LedgerEvents;
            public long Accepted;
            public long Dropped;
        }

        private readonly AntiCheatEngine engine;
        private readonly AntiCheatSettings cfg;
        private readonly Func<long> nowMs;
        private readonly Func<string, string, bool> hostsSubject;
        private readonly object gate = new object();
        private readonly Dictionary<string, NodeState> nodes = new Dictionary<string, NodeState>(StringComparer.Ordinal);
        private readonly Dictionary<string, IAntiCheatReporter> adapters = new Dictionary<string, IAntiCheatReporter>(StringComparer.Ordinal);
        private readonly ICounter droppedRate;
        private readonly ICounter droppedForeign;
        private readonly ICounter droppedBadNode;

        /// <summary>An aggregator that is OFF.</summary>
        public AntiCheatAggregator() : this(null)
        {
        }

        /// <param name="hostsSubject">(nodeId, subject) => does this node currently host the subject? The hub wires it to its lease and session tables. FAIL CLOSED: with no hook (and no <paramref name="acceptUnverifiedSubjects"/>) the reports are still
        /// recorded as evidence, but a node's accusation can only ever raise a flag: nothing verifies that the node hosts the account, and one hostile node could otherwise walk any account through kick and ban.</param>
        /// <param name="acceptUnverifiedSubjects">True = trust every node about every subject (a single trusted node, a test). The default is false.</param>
        public AntiCheatAggregator(AntiCheatSettings settings, IEnforcement enforcement = null, IEvidenceSink evidence = null, IMetrics metrics = null, ILogSink logSink = null, Func<long> nowMs = null, Func<long> unixMs = null, Func<string, string, bool> hostsSubject = null, bool acceptUnverifiedSubjects = false)
        {
            Func<long> clock = nowMs;
            if (clock == null)
            {
                long origin = System.Diagnostics.Stopwatch.GetTimestamp();
                clock = () =>
                {
                    long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - origin;
                    long f = System.Diagnostics.Stopwatch.Frequency;
                    return 3_600_000 + ticks / f * 1000 + ticks % f * 1000 / f;
                };
            }
            this.nowMs = clock;
            engine = new AntiCheatEngine(settings, enforcement, evidence, metrics, logSink, clock, unixMs, true);
            cfg = engine.Settings;
            this.hostsSubject = hostsSubject;
            engine.UnverifiedOrigins = hostsSubject == null && !acceptUnverifiedSubjects;
            IMetrics m = metrics ?? NullMetrics.Instance;
            droppedRate = m.Counter("sm_anticheat_node_events_dropped_total{reason=\"rate\"}", "Node reports refused because the node exceeded its event rate");
            droppedForeign = m.Counter("sm_anticheat_node_events_dropped_total{reason=\"foreign_subject\"}", "Node reports refused because the node does not host the subject");
            droppedBadNode = m.Counter("sm_anticheat_node_events_dropped_total{reason=\"bad_node\"}", "Node reports refused because the node id was missing or malformed");
        }

        /// <summary>The engine that holds the merged ledger: operator actions (<see cref="AntiCheatEngine.OperatorBan"/>, <see cref="AntiCheatEngine.GetEvidence"/>, <see cref="AntiCheatEngine.Mode"/>...) go through it.</summary>
        public AntiCheatEngine Engine => engine;

        public AntiCheatMode Mode
        {
            get => engine.Mode;
            set => engine.Mode = value;
        }

        /// <summary>A reporter that tags everything with <paramref name="nodeId"/>: hand it to the code that decodes one node's link.</summary>
        public IAntiCheatReporter ForNode(string nodeId)
        {
            string key = nodeId ?? "";
            lock (gate)
            {
                if (!adapters.TryGetValue(key, out IAntiCheatReporter r))
                {
                    if (adapters.Count >= cfg.MaxNodes)
                        return new NodeReporter(this, nodeId); // not cached: the table of adapters is bounded as well
                    r = new NodeReporter(this, nodeId);
                    adapters[key] = r;
                }
                return r;
            }
        }

        private NodeState NodeFor(string nodeId)
        {
            lock (gate)
            {
                if (nodes.TryGetValue(nodeId, out NodeState n))
                    return n;
                if (nodes.Count >= cfg.MaxNodes)
                {
                    const string overflow = "(other)";
                    if (!nodes.TryGetValue(overflow, out n))
                    {
                        n = NewNode();
                        nodes[overflow] = n;
                    }
                    return n;
                }
                n = NewNode();
                nodes[nodeId] = n;
                return n;
            }
        }

        private NodeState NewNode()
        {
            var n = new NodeState();
            n.Events.Configure(cfg.NodeEventsPerSecond, Math.Max(2.0, cfg.NodeEventsPerSecond * 2));
            n.LedgerEvents.Configure(cfg.NodeLedgerEventsPerSecond, Math.Max(2.0, cfg.NodeLedgerEventsPerSecond * 2));
            return n;
        }

        // the checks every report from a node passes before the engine sees it
        // ledgerEvent: a creation, a balance, a transfer or a login. They have a budget of their own: the ledger reads a dropped creation as minting, so one flooding client must never be able to use up the budget the honest players' ledger events need
        private bool Admit(string nodeId, string subject, out string node, bool ledgerEvent = false)
        {
            node = null;
            if (engine.Mode == AntiCheatMode.Off)
                return false;
            if (string.IsNullOrEmpty(nodeId) || nodeId.Length > 48)
            {
                droppedBadNode.Inc();
                return false;
            }
            node = nodeId;
            NodeState n = NodeFor(nodeId);
            bool allowed;
            lock (gate)
                allowed = ledgerEvent ? n.LedgerEvents.TryTake(nowMs()) : n.Events.TryTake(nowMs());
            if (!allowed)
            {
                lock (gate)
                    n.Dropped++;
                droppedRate.Inc();
                return false;
            }
            if (hostsSubject != null && subject != null)
            {
                bool hosts;
                try
                {
                    hosts = hostsSubject(nodeId, subject);
                }
                catch (Exception)
                {
                    hosts = false; // a failing hook refuses: never accept an unverified accusation
                }
                if (!hosts)
                {
                    lock (gate)
                        n.Dropped++;
                    droppedForeign.Inc();
                    return false;
                }
            }
            lock (gate)
                n.Accepted++;
            return true;
        }

        public AntiCheatDecision Report(string nodeId, in InvalidRequestEvent e) => Admit(nodeId, e.Subject, out string node) ? engine.Report(node, e) : AntiCheatDecision.None;
        public AntiCheatDecision Report(string nodeId, in InputSampleEvent e) => Admit(nodeId, e.Subject, out string node) ? engine.Report(node, e) : AntiCheatDecision.None;
        public AntiCheatDecision Report(string nodeId, in ViewClaimEvent e) => Admit(nodeId, e.Subject, out string node) ? engine.Report(node, e) : AntiCheatDecision.None;
        public AntiCheatDecision Report(string nodeId, in AimSampleEvent e) => Admit(nodeId, e.Subject, out string node) ? engine.Report(node, e) : AntiCheatDecision.None;
        public AntiCheatDecision Report(string nodeId, in ValueCreatedEvent e) => Admit(nodeId, e.Subject, out string node, true) ? engine.Report(node, e) : AntiCheatDecision.None;
        public AntiCheatDecision Report(string nodeId, in ValueBalanceEvent e) => Admit(nodeId, e.Subject, out string node, true) ? engine.Report(node, e) : AntiCheatDecision.None;
        public AntiCheatDecision Report(string nodeId, in TransferEvent e) => Admit(nodeId, e.From, out string node, true) ? engine.Report(node, e) : AntiCheatDecision.None;
        public AntiCheatDecision Report(string nodeId, in LoginEvent e) => Admit(nodeId, e.Subject, out string node, true) ? engine.Report(node, e) : AntiCheatDecision.None;

        /// <summary>What the hub knows about one node as an accuser (zeros for a node that never reported).</summary>
        public NodeStats GetNodeStats(string nodeId)
        {
            nodeId = nodeId ?? "";
            long accepted = 0, dropped = 0;
            lock (gate)
            {
                if (nodes.TryGetValue(nodeId, out NodeState n))
                {
                    accepted = n.Accepted;
                    dropped = n.Dropped;
                }
            }
            long now = nowMs();
            return new NodeStats(nodeId, accepted, dropped, engine.Governor.NodeBansLastHour(nodeId, now), engine.Governor.NodeTripped(nodeId, now), engine.Governor.NodeKicksLastHour(nodeId, now));
        }

        /// <summary>Lifts a node's downgrade and forgets its hour of bans (an operator decided the alarm was understood). Needs an operator id.</summary>
        public bool ResetNode(string nodeId, string operatorId)
        {
            if (string.IsNullOrWhiteSpace(operatorId) || operatorId.Length > 64 || string.IsNullOrEmpty(nodeId))
                return false;
            engine.Governor.ResetNode(nodeId);
            engine.RefreshGauges();
            return true;
        }

        /// <summary>Nodes the aggregator keeps counters for (never more than <see cref="AntiCheatSettings.MaxNodes"/> plus one shared overflow slot).</summary>
        public int TrackedNodes
        {
            get
            {
                lock (gate)
                    return nodes.Count;
            }
        }

        /// <summary>Nodes the aggregator currently downgrades.</summary>
        public int NodesTripped
        {
            get
            {
                engine.RefreshGauges();
                return engine.Governor.NodesTripped(nowMs());
            }
        }

        private sealed class NodeReporter : IAntiCheatReporter
        {
            private readonly AntiCheatAggregator owner;
            private readonly string node;

            public NodeReporter(AntiCheatAggregator owner, string node)
            {
                this.owner = owner;
                this.node = node;
            }

            public AntiCheatDecision Report(in InvalidRequestEvent e) => owner.Report(node, e);
            public AntiCheatDecision Report(in InputSampleEvent e) => owner.Report(node, e);
            public AntiCheatDecision Report(in ViewClaimEvent e) => owner.Report(node, e);
            public AntiCheatDecision Report(in AimSampleEvent e) => owner.Report(node, e);
            public AntiCheatDecision Report(in ValueCreatedEvent e) => owner.Report(node, e);
            public AntiCheatDecision Report(in ValueBalanceEvent e) => owner.Report(node, e);
            public AntiCheatDecision Report(in TransferEvent e) => owner.Report(node, e);
            public AntiCheatDecision Report(in LoginEvent e) => owner.Report(node, e);
        }
    }
}
