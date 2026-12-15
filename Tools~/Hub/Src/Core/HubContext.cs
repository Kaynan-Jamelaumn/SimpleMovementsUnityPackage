using System;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Hub
{
    /// <summary>
    /// The parts every component of the hub core shares: the clock, the timing budget, the limits, the metrics, the log, the database, the policies, the seams and the three components themselves (registry, database service, link handler).
    /// Made by <see cref="HubCore"/>; task H2's components read it (a grant table, a pseudonym service, the registry to find a node) and never write it.
    /// </summary>
    public sealed class HubContext
    {
        private readonly LogLimiter limiter;

        public HubClock Clock { get; }
        public ClusterTiming Timing { get; }
        public HubLimits Limits { get; }
        public HubMetrics Metrics { get; }
        public SMLog Log { get; }
        /// <summary>The database every operation uses (the pool in production). Never handed to a node.</summary>
        public IHubDatabase Db { get; }
        /// <summary>What a save may contain: the game's section allow-list and the size caps (enforced by the database service before the provider, and by the provider again).</summary>
        public SectionPolicy ServePolicy { get; }
        /// <summary>The policy the link decoder uses: the same caps, but NO allow-list, so that a section the game does not write is decoded and judged (and counted, and eventually frozen) by the database service instead of closing the link.</summary>
        public SectionPolicy DecodePolicy { get; }
        public PseudonymService Pseudonyms { get; }
        public GrantTable Grants { get; }
        public NodeAllowListHolder AllowList { get; }
        public string HubInstanceId { get; }
        public IHubServices Services { get; }

        public NodeRegistry Registry { get; internal set; }
        public DatabaseService Database { get; internal set; }
        public HubLinkHandler Handler { get; internal set; }

        internal HubContext(HubClock clock, ClusterTiming timing, HubLimits limits, HubMetrics metrics, ILogSink sink, IHubDatabase db, SectionPolicy servePolicy, PseudonymService pseudonyms,
                            NodeAllowListHolder allowList, string hubInstanceId, IHubServices services, Func<long> logClockMs)
        {
            Clock = clock;
            Timing = timing;
            Limits = limits;
            Metrics = metrics;
            Log = new SMLog(sink, "hub");
            limiter = new LogLimiter(logClockMs);
            Db = db;
            ServePolicy = servePolicy;
            DecodePolicy = servePolicy.Clone();
            DecodePolicy.AllowedNames = null;
            Pseudonyms = pseudonyms;
            AllowList = allowList;
            HubInstanceId = hubInstanceId;
            Services = services;
            Grants = new GrantTable(() => clock.NowMs, timing.TransferTtlMs - 1, outstandingChanged: n => metrics.GrantsOutstanding.Set(n));
        }

        /// <summary>A rate-limited log line (per category and reason, a few a second; a summary of what was left out follows). <paramref name="fields"/> are key, value pairs; every value is cleaned by the logger.</summary>
        public void Note(LogLevel level, string reason, string message, params string[] fields) => limiter.Write(Log, level, reason, message, fields);

        /// <summary>Counts an alarm and logs it at security level (rate-limited). <paramref name="nodeId"/> is logged only when it has the shape of a node id.</summary>
        public void Alarm(string kind, string nodeId, string message)
        {
            Metrics.Alarm(kind);
            limiter.Write(Log, LogLevel.Security, "alarm:" + kind, message, "kind", kind, "node", NodeIds.IsNodeId(nodeId) ? nodeId : "-");
        }

        /// <summary>Writes the summary lines the rate limiter left out (a periodic call).</summary>
        public void FlushLog() => limiter.Flush();
    }
}
