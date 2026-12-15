using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Threading;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Hub
{
    /// <summary>The hub cannot start (a refusal with the remedy in the message; never a secret).</summary>
    public sealed class HubStartException : InvalidOperationException
    {
        public HubStartException(string message) : base(message)
        {
        }
    }

    /// <summary>Start-up checks shared by the core and by task H2's account front (which holds the <see cref="AccountSettings"/>).</summary>
    public static class HubGuards
    {
        /// <summary>
        /// A hub that accepts node links never serves a dev login (spec D6, DESIGN2 4.4): the dev login lets a client in without a password, and the node-link protocol has no "is the host's own client" flag, so there is no honest way to tell the host's client from a stranger.
        /// Throws <see cref="HubStartException"/> when either switch is on. Call it when the hub is built and again when it starts.
        /// </summary>
        public static void RequireNoDevLogin(AccountSettings settings)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings), "The hub needs the account settings it serves with (it checks that no dev login is enabled).");
            if (settings.AllowDevLoginForAll || settings.AllowDevLoginForHost)
                throw new HubStartException("The hub refuses to start with the dev login enabled (AccountSettings.AllowDevLoginForHost / AllowDevLoginForAll): a hub serves other people's nodes and has no 'host's own client'. Turn both off.");
        }
    }

    /// <summary>What a <see cref="HubCore"/> is made of. The console app (a later task) fills it from <see cref="HubConfigLoader"/> and <see cref="HubSecretsLoader"/>.</summary>
    public sealed class HubCoreOptions
    {
        /// <summary>Listen endpoint, timing budget and limits (required; the paths in it are read by the console app, not here).</summary>
        public HubConfig Config;
        /// <summary>The database every operation uses: the pool in production, a provider in tests (required). Disposed with the core when <see cref="OwnsDatabase"/>.</summary>
        public IHubDatabase Database;
        public bool OwnsDatabase;
        /// <summary>The hub's identity (the key nodes pin), the cluster secrets and the allow-list (all required).</summary>
        public ServerIdentity Identity;
        public ClusterSecrets Secrets;
        public NodeAllowListHolder AllowList;
        /// <summary>The account settings the hub serves with, checked for the dev login (required).</summary>
        public AccountSettings Accounts;
        public PseudonymService Pseudonyms;
        /// <summary>The seams; null = every seam the refusing default (the core alone).</summary>
        public IHubServices Services;
        public IMetrics Metrics;
        public ILogSink LogSink;
        public IHubTimeSource TimeSource;
        /// <summary>What a save may contain (default: the game's allow-list and the default caps).</summary>
        public SectionPolicy SectionPolicy;
        /// <summary>Run the housekeeping timers (default). Tests that drive time by hand turn it off and call <see cref="HubCore.RunHousekeepingOnce"/>.</summary>
        public bool AutoHousekeeping = true;
        /// <summary>Claim the database's hub epoch at start (one hub per database; default).</summary>
        public bool ClaimHubEpoch = true;
        public string HubInstanceId;
        /// <summary>Lets a test shorten the transport's polling and budgets (the production values are <see cref="SecureTcpOptions"/>' defaults).</summary>
        public Action<SecureTcpOptions> TuneTransport;
    }

    /// <summary>
    /// The hub core, composed: clock, registry, database service, link handler, grant table, seams and the secure transport. <see cref="Start"/> checks the clock against the database, claims the database's hub epoch, starts the workers and the timers and then listens.
    /// Nothing here is the console app, an operator verb or the account front: those use <see cref="Context"/>, <see cref="Registry"/>, <see cref="Grants"/> and the seams.
    /// </summary>
    public sealed class HubCore : IDisposable
    {
        private readonly HubCoreOptions options;
        private readonly LastSeenPersister lastSeen;
        private readonly ClusterDiagnostics diagnostics;
        private readonly object lifeGate = new object();
        private SecureTcpServer server;
        private Thread housekeeping;
        private Thread dbHousekeeping;
        private volatile bool stopping;
        private bool started;
        private bool disposed;

        public HubContext Context { get; }
        public HubClock Clock => Context.Clock;
        public NodeRegistry Registry => Context.Registry;
        public DatabaseService Database => Context.Database;
        public HubLinkHandler Handler => Context.Handler;
        public GrantTable Grants => Context.Grants;
        public ClusterDiagnostics Diagnostics => diagnostics;
        public string HubInstanceId => Context.HubInstanceId;

        /// <summary>The address and port the hub listens on (valid after <see cref="Start"/>).</summary>
        public IPEndPoint LocalEndPoint => server != null ? server.LocalEndPoint : null;

        /// <summary>The secure server (valid after <see cref="Start"/>): links, counts.</summary>
        public SecureTcpServer Server => server;

        /// <summary>Builds the core. Throws <see cref="HubStartException"/> (a dev login is enabled) or <see cref="InvalidOperationException"/> (the timing budget or the limits are not consistent) with the remedy; starts no thread and opens no socket.</summary>
        public HubCore(HubCoreOptions options)
        {
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            if (options.Config == null || options.Database == null || options.Identity == null || options.Secrets == null || options.AllowList == null)
                throw new ArgumentException("HubCoreOptions needs Config, Database, Identity, Secrets and AllowList.");
            HubGuards.RequireNoDevLogin(options.Accounts);
            HubConfig cfg = options.Config.Clone();
            cfg.Timing.ThrowIfInvalid();
            List<string> limitProblems = cfg.Limits.Validate();
            if (limitProblems.Count > 0)
                throw new InvalidOperationException("The hub's limits are not consistent: " + string.Join("; ", limitProblems));

            var clock = new HubClock(options.TimeSource);
            var metrics = new HubMetrics(options.Metrics);
            string instance = string.IsNullOrEmpty(options.HubInstanceId) ? "hub-" + Hex.Encode(SystemRandom.Bytes(8)) : options.HubInstanceId;
            if (!NodeIds.IsHubInstanceId(instance))
                throw new ArgumentException("HubInstanceId must be 1 to 64 characters of letters, digits, '.', '_' or '-'.");
            long provenDeathMs = cfg.RequireProvenDeath ? cfg.Timing.DeadMs : 0;
            Context = new HubContext(clock, cfg.Timing, cfg.Limits, metrics, options.LogSink, options.Database, options.SectionPolicy ?? SectionPolicy.ForGame(),
                options.Pseudonyms ?? PseudonymService.CreateRandom(), options.AllowList, instance, options.Services ?? HubServices.Refusing(), MonotonicClock.Source);
            Context.Registry = new NodeRegistry(Context, provenDeathMs);
            Context.Database = new DatabaseService(Context);
            Context.Handler = new HubLinkHandler(Context);
            lastSeen = new LastSeenPersister(clock, options.Database);
            diagnostics = new ClusterDiagnostics(options.LogSink, options.Metrics, MonotonicClock.Source, "hub.link");
            this.cfg = cfg;
        }

        private readonly HubConfig cfg;

        /// <summary>
        /// Starts the hub: (1) the dev-login check again, (2) the clock against the database's last-seen mark (<see cref="HubStartException"/> with the remedy when it is behind), (3) the database's hub epoch, (4) the first last-seen write, (5) the workers, (6) the timers, (7) the listener.
        /// </summary>
        public void Start()
        {
            lock (lifeGate)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(HubCore));
                if (started)
                    throw new InvalidOperationException("The hub core was already started.");
                started = true;
            }
            HubGuards.RequireNoDevLogin(options.Accounts);
            ClockCheck check = HubClock.CheckStart(options.Database, Context.Clock.Source, cfg.ClockToleranceMs);
            if (!check.Ok)
                throw new HubStartException(check.Message);
            Context.Clock.AnchorAfterRestart(check.LastSeenMs); // a wall-clock step across the restart must not age the leases in the database
            if (options.ClaimHubEpoch)
            {
                long epoch = options.Database.ClaimHubEpoch(Context.Clock.NowMs);
                Context.Log.Info("the hub claimed the database", "epoch", epoch.ToString(CultureInfo.InvariantCulture), "instance", Context.HubInstanceId);
            }
            lastSeen.Tick(true);
            Context.Database.Start();
            if (options.AutoHousekeeping)
            {
                housekeeping = new Thread(HousekeepingLoop) { IsBackground = true, Name = "SM-Hub-Housekeeping" };
                housekeeping.Start();
                dbHousekeeping = new Thread(DbHousekeepingLoop) { IsBackground = true, Name = "SM-Hub-DbHousekeeping" };
                dbHousekeeping.Start();
            }
            SecureTcpOptions transport = TransportOptions();
            options.TuneTransport?.Invoke(transport);
            server = new SecureTcpServer(transport, options.Identity, options.AllowList, options.Secrets, Context.Handler, Context.Registry, diagnostics, MonotonicClock.Source);
            server.Start();
        }

        private SecureTcpOptions TransportOptions()
        {
            return new SecureTcpOptions
            {
                BindAddress = cfg.ListenAddress,
                Port = cfg.ListenPort,
                AllowPublicBind = cfg.AllowPublicBind,
                PreAuthTimeoutMs = cfg.Timing.AuthMs, // the budget's own number for "handshake and node authentication" (the restart-budget rule counts it)
            };
        }

        // ====================================================================== housekeeping
        private void HousekeepingLoop()
        {
            while (!stopping)
            {
                try
                {
                    MemoryPass();
                }
                catch (Exception e)
                {
                    Context.Alarm("housekeeping_fault", null, "the housekeeping pass threw (type " + e.GetType().Name + ")");
                }
                SleepWhile(500);
            }
        }

        private void DbHousekeepingLoop()
        {
            while (!stopping)
            {
                try
                {
                    DatabasePass();
                }
                catch (Exception e)
                {
                    Context.Alarm("housekeeping_fault", null, "the database housekeeping pass threw (type " + e.GetType().Name + ")");
                }
                SleepWhile(1000);
            }
        }

        private void SleepWhile(int ms)
        {
            int slept = 0;
            while (slept < ms && !stopping)
            {
                Thread.Sleep(20);
                slept += 20;
            }
        }

        /// <summary>The in-memory pass: node states and the request gate's deadline, expired grants, aged-out results, the gauges, the log summaries. Never touches the database.</summary>
        private void MemoryPass()
        {
            Context.Registry.Sweep();
            Context.Grants.Sweep();
            Context.Registry.PruneLedgers(Context.Timing.DedupeRetentionMs);
            Context.Metrics.RpcQueueDepth.Set(Context.Database.QueueDepth);
            Context.Metrics.DedupeEntries.Set(Context.Registry.LedgerEntryTotal());
            Context.FlushLog();
        }

        /// <summary>The pass that reads or writes the database: the last-seen mark, and the fence check of every live link.</summary>
        private void DatabasePass()
        {
            lastSeen.Tick();
            Context.Registry.CheckFences();
        }

        /// <summary>Runs both housekeeping passes once, now (tests that drive time by hand; also safe next to the timers).</summary>
        public void RunHousekeepingOnce()
        {
            MemoryPass();
            lastSeen.Tick(true);
            Context.Registry.CheckFences(0);
        }

        /// <summary>The last-seen persister (tests read its counters).</summary>
        public LastSeenPersister LastSeen => lastSeen;

        public void Dispose()
        {
            lock (lifeGate)
            {
                if (disposed)
                    return;
                disposed = true;
            }
            stopping = true;
            try
            {
                if (server != null)
                    Context.Registry.NotifyStopping(1000); // Shutdown{HubStopping} first: the nodes keep their state and reconnect, they do not exit
            }
            catch (Exception)
            {
            }
            try
            {
                server?.Dispose(); // closes every link: their callbacks tombstone what was queued
            }
            catch (Exception)
            {
            }
            Context.Database.Dispose();
            housekeeping?.Join(2000);
            dbHousekeeping?.Join(2000);
            if (started)
                lastSeen.Tick(true); // the last mark: a restart is measured against it
            if (options.OwnsDatabase)
            {
                try
                {
                    options.Database.Dispose();
                }
                catch (Exception)
                {
                }
            }
        }
    }
}
