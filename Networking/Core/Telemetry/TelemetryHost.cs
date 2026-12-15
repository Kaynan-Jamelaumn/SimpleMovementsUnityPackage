using System;
using GameNet.Diagnostics;

namespace GameNet.Telemetry
{
    /// <summary>Everything the telemetry host is built from. The defaults are the zero-setup ones: a registry and a sampler, NO network endpoint.</summary>
    public sealed class TelemetryOptions
    {
        public ILogSink LogSink { get; set; }

        /// <summary>Limits of the registry (null: the defaults).</summary>
        public MetricsRegistryOptions Registry { get; set; }

        /// <summary>Milliseconds between process samples, health beats and SLO evaluations. Default 5000.</summary>
        public int SamplerIntervalMs { get; set; } = 5000;

        /// <summary>The status endpoint. OFF unless <see cref="StatusServerOptions.Enabled"/> is set.</summary>
        public StatusServerOptions Server { get; set; } = new StatusServerOptions();

        /// <summary>The service level targets to evaluate on every tick; null = none. Default: <see cref="SloFile.Default"/>, whose numbers are PLACEHOLDERS.</summary>
        public SloFile Slo { get; set; } = SloFile.Default;

        /// <summary>A build or version label shown by <c>/status</c> (<c>[A-Za-z0-9._+-]</c>, up to 40 characters).</summary>
        public string BuildId { get; set; }

        /// <summary>
        /// Development builds: hand out a <see cref="CatalogCheckedMetrics"/> as <see cref="TelemetryHost.Metrics"/>, so a metric that is not in the <see cref="MetricCatalog"/> (or carries a label it does not allow) is counted
        /// in <c>sm_metric_catalog_violation_total{kind}</c> the first time it is used.
        /// </summary>
        public bool CheckCatalog { get; set; } = false;
    }

    /// <summary>
    /// The telemetry module wired together: a <see cref="MetricsRegistry"/> (hand <see cref="Metrics"/> to every module that takes an <see cref="IMetrics"/>), a <see cref="HealthModel"/> (register the readiness checks: key loaded, database reachable,
    /// hub linked...), <see cref="FrameStats"/> (the Unity layer calls <c>RecordFrame</c> once per frame and <c>NoteStall</c> when something blocks the main thread), a <see cref="ProcessSampler"/> thread that samples the process, beats the liveness
    /// heartbeat, publishes readiness and evaluates the SLO file on every tick, and the optional <see cref="LoopbackStatusServer"/> (off by default).
    /// <code>
    /// var telemetry = new TelemetryHost(new TelemetryOptions { LogSink = sink, BuildId = "1.4.2" });
    /// telemetry.Health.SetCheck("server_key_loaded", true);
    /// telemetry.Start();                                   // the sampler thread; the endpoint only if Server.Enabled
    /// ... new PersistenceService(..., telemetry.Metrics) ...
    /// ... Update(): telemetry.Frames.RecordFrame(Time.unscaledDeltaTime * 1000.0);
    /// telemetry.Stop();                                    // on shutdown: joins the threads, frees the port
    /// </code>
    /// Nothing in this class touches Unity. The threads are background threads (they never keep a player build alive), but in the EDITOR a thread survives the end of play mode until the next domain reload:
    /// call <see cref="Stop"/> when play mode ends (the Unity glue does it from <c>OnApplicationQuit</c> or <c>OnDisable</c>), or the next play session finds the port still taken.
    /// </summary>
    public sealed class TelemetryHost : IStoppable
    {
        private readonly object gate = new object();
        private int state; // 0 new, 1 started, 2 stopped

        public MetricsRegistry Registry { get; }

        /// <summary>What the other modules write their metrics to: the registry, or (<see cref="TelemetryOptions.CheckCatalog"/>) a catalog-checking decorator around it.</summary>
        public IMetrics Metrics { get; }

        public HealthModel Health { get; }
        public FrameStats Frames { get; }
        public ProcessSampler Sampler { get; }
        public LoopbackStatusServer Server { get; }

        /// <summary>The SLO monitor, or null when the options carry no SLO file.</summary>
        public SloMonitor Slo { get; }

        public CatalogCheckedMetrics CatalogCheck { get; }

        public TelemetryHost(TelemetryOptions options = null)
        {
            TelemetryOptions o = options ?? new TelemetryOptions();
            MetricsRegistryOptions ro = o.Registry ?? new MetricsRegistryOptions();
            if (ro.LogSink == null)
                ro.LogSink = o.LogSink;
            Registry = new MetricsRegistry(ro);
            if (o.CheckCatalog)
            {
                CatalogCheck = new CatalogCheckedMetrics(Registry);
                Metrics = CatalogCheck;
            }
            else
                Metrics = Registry;
            Health = new HealthModel();
            Frames = new FrameStats(Registry);
            Sampler = new ProcessSampler(Registry, Health, Frames, new ProcessSamplerOptions { IntervalMs = o.SamplerIntervalMs, LogSink = o.LogSink });
            if (o.Slo != null)
            {
                Slo = new SloMonitor(o.Slo, Registry);
                SloMonitor slo = Slo;
                MetricsRegistry registry = Registry;
                Sampler.AddTickHandler(() => slo.Tick(registry.Snapshot()));
            }
            SloMonitor monitor = Slo;
            string build = o.BuildId;
            Server = new LoopbackStatusServer(o.Server ?? new StatusServerOptions(), Registry.Snapshot, Health, Registry, o.LogSink, () =>
            {
                SloReport last = monitor?.Last;
                return new StatusOptions
                {
                    BuildId = build,
                    SloEvaluated = last == null ? 0 : last.Results.Count,
                    SloFailing = last == null ? null : last.FailingIds,
                    SloNoData = last == null ? null : last.NoDataIds,
                };
            });
        }

        /// <summary>
        /// Starts the sampler thread and, when the options enable it, the status endpoint. Returns true when the endpoint is listening, false when it is disabled or its port could not be bound (the sampler runs either way).
        /// Throws <see cref="InvalidOperationException"/> for an unsafe endpoint configuration (a non-loopback address without a token): nothing is left running then.
        /// </summary>
        public bool Start()
        {
            lock (gate)
            {
                if (state == 2)
                    throw new ObjectDisposedException(nameof(TelemetryHost), "A stopped telemetry host cannot be started again.");
                if (state == 1)
                    return Server.IsRunning;
                state = 1;
                try
                {
                    Sampler.Start();
                    return Server.Start();
                }
                catch (Exception)
                {
                    Sampler.Stop();
                    Server.Stop();
                    state = 2;
                    throw;
                }
            }
        }

        /// <summary>Stops the endpoint and the sampler (joins their threads with a timeout). True when no thread of the host is left.</summary>
        public bool Stop()
        {
            lock (gate)
                state = 2;
            bool server = Server.Stop();
            bool sampler = Sampler.Stop();
            return server && sampler;
        }

        public void Dispose() => Stop();
    }
}
