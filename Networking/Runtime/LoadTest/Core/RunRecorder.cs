#if SM_LOADTEST
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameNet.Capacity;
using GameNet.Diagnostics;
using GameNet.Telemetry;

namespace GameNet.LoadTest
{
    /// <summary>
    /// The metrics of ONE run, in a registry of its own (a fresh one per run, so the SLO evaluator judges exactly the run). It publishes the one family the node objectives are written against: <c>sm_frame_time_ms</c>, the wall-clock time
    /// between frames of the main thread (the catalog's own name for it), with fine log-spaced buckets.
    /// </summary>
    public sealed class RunMetrics
    {
        private readonly MetricsRegistry registry;
        private readonly IHistogram frame;
        private readonly PerfHistogram fine = PerfHistogram.CreateFine();

        public const string FrameMetric = "sm_frame_time_ms";

        /// <param name="clockMs">A monotonic clock in milliseconds (tests); null = the real one.</param>
        public RunMetrics(Func<long> clockMs = null)
        {
            registry = new MetricsRegistry(clockMs == null ? null : new MetricsRegistryOptions { ClockMs = clockMs });
            frame = registry.Histogram(FrameMetric, "Frame time of the main thread (load test)", PerfHistogram.MillisecondBounds());
        }

        public void ObserveFrame(double ms)
        {
            if (!double.IsNaN(ms) && !double.IsInfinity(ms) && ms >= 0)
            {
                frame.Observe(ms);
                fine.Observe(ms);
            }
        }

        /// <summary>
        /// The snapshot the SLO evaluator reads. The frame family is the FINE histogram (about 1.2 % wide buckets, see <see cref="PerfHistogram.FineMillisecondBounds"/>) instead of the registry's 64-bucket one: an objective is a multiple of the tick interval and must be
        /// decided by the frames, not by which side of a 16 % wide bucket edge they happen to fall on.
        /// </summary>
        public MetricSnapshot Snapshot()
        {
            MetricSnapshot s = registry.Snapshot();
            if (fine.Count == 0)
                return s;
            var families = new List<FamilySnapshot>(s.Families.Count);
            foreach (FamilySnapshot f in s.Families)
            {
                if (string.Equals(f.Name, FrameMetric, StringComparison.Ordinal))
                    families.Add(new FamilySnapshot(FrameMetric, MetricKind.Histogram, f.Help, new[] { SeriesSnapshot.ForHistogram(null, fine.Bounds, fine.CountsCopy(), fine.Sum) }));
                else
                    families.Add(f);
            }
            return new MetricSnapshot(s.TakenAtMs, s.UptimeMs, s.UnixTimeMs, families);
        }
    }

    /// <summary>What the bots did, counted by the driver (all numbers are exact counts of events of this run).</summary>
    public sealed class BotCounters
    {
        public int Spawned;
        public int SpawnFailures;
        public int Despawned;
        public int Deaths;
        public int Respawns;
        public long AttackCalls;
        public long AttacksStarted;
        public long NoWeaponAttempts;
        public long PortalEntries;
        public long PortalRefusals;
        public long DungeonExits;
        public int PeakBots;
        public int BotsAtSteadyStart;
        public int BotsAtSteadyEnd;
        public int PersistenceViolations;

        /// <summary>Exceptions that a bot's decision or server call threw inside the tick (the first one fails the run).</summary>
        public long BotExceptions;

        /// <summary>Set by the driver once it feeds <see cref="RunRecorder.AddBotFrame"/>: from then on the effect counters below are enforced (a recorder that is never fed cannot say a profile did not happen).</summary>
        public bool Tracked;

        /// <summary>Horizontal metres the bots really travelled in the steady phase (summed over bots): evidence that the movement happened at all.</summary>
        public double DistanceMovedMetres;

        /// <summary>Seconds the driver observed in the steady phase, and bot-seconds in which a bot was alive and acting (not dead, not waiting for its replacement).</summary>
        public double BotSecondsObserved;
        public double BotSecondsActive;

        /// <summary>The largest number of DISTINCT dungeon runs that were alive at once, and the run-seconds (a run alive for a second counts one): the 'concurrent runs' of a dungeon claim are runs, not bots.</summary>
        public int PeakConcurrentRuns;
        public double ConcurrentRunSeconds;

        /// <summary>The distance in metres, or NaN when the driver never fed the recorder (not measured).</summary>
        public double DistanceTrackedOrNaN() => Tracked ? DistanceMovedMetres : double.NaN;
    }

    /// <summary>
    /// Collects everything one run produces and turns it into a <see cref="LoadRun"/> (the numbers the validator reads) plus a <see cref="RunDetail"/> (the sidecar: per-second samples, rendering counters, what could not be measured).
    /// Only the STEADY phase is recorded: the ramp and the teardown are not part of a run's numbers. Pure: the runner gives the times.
    /// </summary>
    public sealed class RunRecorder
    {
        public const int MaxSamples = 4096;

        /// <summary>POLICY number, not a measurement: a run counts only when at least this fraction of its planned bots were alive at the start and at the end of the steady phase and (when the driver counts it) alive and acting on average.</summary>
        public const double MinAliveFraction = 0.95;

        /// <summary>POLICY number, not a measurement: a movement or mixed run needs a mean speed of at least this many metres per second over all its bots; below it the bots did not move (a bot that walks does 2 m/s or more).</summary>
        public const double MinMeanSpeedMetresPerSecond = 0.25;

        /// <summary>POLICY number, not a measurement: extra seconds the ramp may take beyond the requested ramp time before the run fails.</summary>
        public const double RampSlackSeconds = 30;

        private readonly SampleRing samples = new SampleRing(MaxSamples);
        private readonly PerfHistogram frames = new PerfHistogram();
        private readonly Dictionary<string, OperationTimer> ops = new Dictionary<string, OperationTimer>(StringComparer.Ordinal);
        private readonly List<string> failures = new List<string>();
        private double generatorMs;
        private double steadyStartSeconds = double.NaN;
        private double steadyEndSeconds = double.NaN;
        private double gcSum;
        private int gcN;
        private double firstMemory = double.NaN, lastMemory = double.NaN, peakMemory = double.NaN;
        private bool memoryFromUnityCounter;
        private int memoryN;
        private double cpuSum, cpuMax;
        private int cpuN;
        private double procCpuSum;
        private int procCpuN;
        private double drawSum, batchSum, setPassSum, triSum;
        private int renderN;
        private double renderPeakDraw;
        private double bytesInSum, bytesOutSum;
        private int bytesN;

        public PlannedRun Plan { get; }
        public LoadProfile Profile { get; }
        public RunMetrics Metrics { get; private set; }
        public BotCounters Bots { get; } = new BotCounters();
        public string InvalidReason { get; private set; } = "";
        public bool Invalid => InvalidReason.Length > 0;
        public IReadOnlyList<string> Failures => failures;
        public PerfHistogram Frames => frames;
        public bool SteadyStarted => !double.IsNaN(steadyStartSeconds);

        private readonly Func<long> clockMs;

        public RunRecorder(PlannedRun plan, LoadProfile profile, Func<long> clockMs = null)
        {
            Plan = plan;
            Profile = profile;
            this.clockMs = clockMs;
            Metrics = new RunMetrics(clockMs);
        }

        public OperationTimer Op(string name)
        {
            if (!ops.TryGetValue(name, out OperationTimer t))
            {
                t = new OperationTimer(name);
                ops[name] = t;
            }
            return t;
        }

        public void BeginSteady(double nowSeconds)
        {
            steadyStartSeconds = nowSeconds;
            Metrics = new RunMetrics(clockMs); // a registry that starts now: its uptime is the steady phase the SLO evaluator judges
        }

        public void EndSteady(double nowSeconds)
        {
            steadyEndSeconds = nowSeconds;
        }

        public double SteadySeconds => SteadyStarted && !double.IsNaN(steadyEndSeconds) ? Math.Max(0, steadyEndSeconds - steadyStartSeconds) : 0;

        public void AddFrame(double ms)
        {
            frames.Observe(ms);
            Metrics.ObserveFrame(ms);
        }

        /// <summary>Time the BOTS' own logic took on the main thread (decisions, scans), in milliseconds: the load generator's cost, not the server's.</summary>
        public void AddGeneratorMs(double ms)
        {
            // only the steady phase counts: the share is generator time over steady wall time
            if (SteadyStarted && double.IsNaN(steadyEndSeconds) && !double.IsNaN(ms) && !double.IsInfinity(ms) && ms > 0)
                generatorMs += ms;
        }

        public double GeneratorMs => generatorMs;

        /// <summary>
        /// One frame of the bot driver: how long it was, how many bots were alive and acting, how many distinct dungeon runs were alive and how far the bots moved this frame. Only the steady phase counts. The first call switches the effect checks of
        /// <see cref="Build"/> on.
        /// </summary>
        public void AddBotFrame(double dtSeconds, int activeBots, int concurrentRuns, double movedMetres)
        {
            Bots.Tracked = true;
            if (!SteadyStarted || !double.IsNaN(steadyEndSeconds) || !(dtSeconds > 0) || double.IsInfinity(dtSeconds))
                return;
            Bots.BotSecondsObserved += dtSeconds;
            Bots.BotSecondsActive += dtSeconds * Math.Max(0, activeBots);
            if (concurrentRuns > Bots.PeakConcurrentRuns)
                Bots.PeakConcurrentRuns = concurrentRuns;
            Bots.ConcurrentRunSeconds += dtSeconds * Math.Max(0, concurrentRuns);
            if (movedMetres > 0 && !double.IsInfinity(movedMetres))
                Bots.DistanceMovedMetres += movedMetres;
        }

        /// <summary>A bot threw inside the tick: counted, and the FIRST one fails the run (the bot loop would otherwise log every frame and the report could still be valid).</summary>
        public void NoteBotException(string what)
        {
            Bots.BotExceptions++;
            if (Bots.BotExceptions == 1)
                Fail("a bot threw inside the tick: " + (string.IsNullOrEmpty(what) ? "unknown" : what));
        }

        public void AddSample(PerfSample s)
        {
            if (s == null)
                return;
            samples.Add(s);
            if (s.GcAllocBytesPerFrame.HasValue)
            {
                gcSum += s.GcAllocBytesPerFrame.Value;
                gcN++;
            }
            double? mem = s.TotalUsedMemoryMb;
            bool unity = mem.HasValue;
            if (!mem.HasValue)
                mem = s.WorkingSetMb;
            if (mem.HasValue)
            {
                if (memoryN == 0)
                {
                    firstMemory = mem.Value;
                    peakMemory = mem.Value;
                    memoryFromUnityCounter = unity;
                }
                lastMemory = mem.Value;
                if (mem.Value > peakMemory)
                    peakMemory = mem.Value;
                memoryN++;
            }
            if (s.MainThreadCpuMs.HasValue)
            {
                cpuSum += s.MainThreadCpuMs.Value;
                cpuN++;
                if (s.MainThreadCpuMs.Value > cpuMax)
                    cpuMax = s.MainThreadCpuMs.Value;
            }
            if (s.ProcessCpuCores.HasValue)
            {
                procCpuSum += s.ProcessCpuCores.Value;
                procCpuN++;
            }
            if (s.DrawCalls.HasValue)
            {
                drawSum += s.DrawCalls.Value;
                batchSum += s.Batches ?? 0;
                setPassSum += s.SetPassCalls ?? 0;
                triSum += s.Triangles ?? 0;
                renderN++;
                if (s.DrawCalls.Value > renderPeakDraw)
                    renderPeakDraw = s.DrawCalls.Value;
            }
            if (s.BytesInPerSecond.HasValue || s.BytesOutPerSecond.HasValue)
            {
                bytesInSum += s.BytesInPerSecond ?? 0;
                bytesOutSum += s.BytesOutPerSecond ?? 0;
                bytesN++;
            }
        }

        public void Fail(string text)
        {
            if (failures.Count < LoadReport.MaxFailuresPerRun && !string.IsNullOrEmpty(text))
                failures.Add(Truncate(text, LoadReport.MaxTextChars));
        }

        public void MarkInvalid(string reason)
        {
            if (InvalidReason.Length == 0 && !string.IsNullOrEmpty(reason))
                InvalidReason = Truncate(reason, LoadReport.MaxTextChars);
        }

        /// <summary>
        /// The share of what the process did that was the bots' own logic (0..1+): the LARGER of generator time over steady WALL time and generator time over the process CPU of the steady phase (mean process cores x steady seconds), when the samples have process CPU.
        /// Under a frame cap the wall time includes the sleep the cap adds, which dilutes the first; the second does not.
        /// </summary>
        public double GeneratorShare
        {
            get
            {
                double wall = SteadySeconds * 1000.0;
                double byWall = wall > 0 ? generatorMs / wall : 0;
                double cpuMs = procCpuN > 0 ? (procCpuSum / procCpuN) * wall : 0;
                double byCpu = cpuMs > 0 ? generatorMs / cpuMs : 0;
                return Math.Max(byWall, byCpu);
            }
        }

        /// <summary>
        /// Closes the run. <paramref name="verdicts"/> are the objective verdicts of the run. The run is marked INVALID (it never counts) when the bots' own logic used more than <see cref="LoadReportValidator.MaxGeneratorCpuShare"/> of the
        /// main thread (the generator measured itself), when it was too short to have a steady phase, or when it was marked invalid by the runner.
        /// </summary>
        public LoadRun Build(IReadOnlyList<LoadSloVerdict> verdicts, double load)
        {
            if (GeneratorShare > LoadReportValidator.MaxGeneratorCpuShare)
                MarkInvalid("the bots' own logic used " + (GeneratorShare * 100).ToString("0.#", CultureInfo.InvariantCulture) + " % of the main thread, more than " + (LoadReportValidator.MaxGeneratorCpuShare * 100).ToString("0", CultureInfo.InvariantCulture) + " % (policy): it measured itself");
            if (frames.Count == 0)
                MarkInvalid("no frame was recorded in the steady phase");
            double meanActive = Bots.BotSecondsObserved > 0 ? Bots.BotSecondsActive / Bots.BotSecondsObserved : double.NaN;
            CheckProfileEffects(load, meanActive);
            // the load of a run is what was actually held: never more than the bots alive at the start and at the end of the steady phase
            double held = load;
            if (Bots.BotsAtSteadyStart > 0 && Bots.BotsAtSteadyStart < held)
                held = Bots.BotsAtSteadyStart;
            if (Bots.BotsAtSteadyEnd > 0 && Bots.BotsAtSteadyEnd < held)
                held = Bots.BotsAtSteadyEnd;
            var run = new LoadRun
            {
                Profile = LoadProfiles.ReportId(Profile),
                Unit = LoadProfiles.UnitOf(Profile),
                Scope = CapacityScope.Node,
                Load = held,
                MeanActiveBots = meanActive,
                DurationSeconds = SteadySeconds,
                Tick = new TickStats { P50Ms = frames.Quantile(0.5), P95Ms = frames.Quantile(0.95), P99Ms = frames.Quantile(0.99), MaxMs = frames.Max },
                // NaN = NOT MEASURED (written as null; the run's Unavailable list names it): never a measured zero
                GcAllocBytesPerTick = gcN == 0 ? double.NaN : gcSum / gcN,
                MemoryMbStart = double.IsNaN(firstMemory) ? double.NaN : firstMemory,
                MemoryMbEnd = double.IsNaN(lastMemory) ? double.NaN : lastMemory,
                MemoryMbPeak = double.IsNaN(peakMemory) ? double.NaN : peakMemory,
                // Bots have no connection: nothing is sent to them. These stay 0 and the sidecar says "not measured" (null). A 0 here is NOT a measurement.
                BytesPerSecondUpPerPlayer = 0,
                BytesPerSecondDownPerPlayer = 0,
                BytesPerSecondUpTotal = 0,
                BytesPerSecondDownTotal = 0,
                Invalid = Invalid,
                InvalidReason = InvalidReason,
            };
            if (gcN == 0)
                run.Unavailable.Add(LoadRun.GcAllocCounter);
            if (memoryN == 0)
                run.Unavailable.Add(LoadRun.MemoryCounter);
            // percentile order is guaranteed by the histogram, but make it airtight against a mean-of-nothing run
            if (run.Tick.P95Ms < run.Tick.P50Ms)
                run.Tick.P95Ms = run.Tick.P50Ms;
            if (run.Tick.P99Ms < run.Tick.P95Ms)
                run.Tick.P99Ms = run.Tick.P95Ms;
            if (run.Tick.MaxMs < run.Tick.P99Ms)
                run.Tick.MaxMs = run.Tick.P99Ms;
            foreach (KeyValuePair<string, OperationTimer> kv in ops)
            {
                if (run.Operations.Count >= LoadReport.MaxOperationsPerRun)
                    break;
                OperationTimer t = kv.Value;
                if (t.Count == 0)
                    continue;
                run.Operations.Add(new OperationStats { Name = kv.Key, Count = t.Count, CpuMsPerOp = t.MeanMs, P50Ms = t.Percentile(0.5), P95Ms = Math.Max(t.Percentile(0.5), t.Percentile(0.95)), P99Ms = Math.Max(t.Percentile(0.95), t.Percentile(0.99)) });
            }
            if (verdicts != null)
                foreach (LoadSloVerdict v in verdicts)
                    if (run.Verdicts.Count < LoadReport.MaxVerdictsPerRun)
                        run.Verdicts.Add(v);
            run.Failures.AddRange(failures);
            return run;
        }

        // does a run of this many bots of the mixed profile contain a bot of this role? (the mix is a pattern of ten: a run of one bot has no combat bot)
        private static bool HasRole(double load, BotRole role)
        {
            for (int i = 0; i < 10 && i < load; i++)
                if (BotMix.RoleFor(LoadProfile.Mixed, i) == role)
                    return true;
            return false;
        }

        // Did the profile's effect happen at all? A run in which it did not describes some other load. Checked only when the driver feeds the recorder (or the counters show the bots tried): a recorder nobody feeds cannot say it did not.
        private void CheckProfileEffects(double load, double meanActive)
        {
            bool combat = Profile == LoadProfile.Combat || (Profile == LoadProfile.Mixed && HasRole(load, BotRole.Combat));
            if (combat && (Bots.Tracked || Bots.AttackCalls > 0) && Bots.AttacksStarted == 0)
                Fail("the combat profile did not happen: no bot ever started an attack (" + Bots.AttackCalls.ToString(CultureInfo.InvariantCulture) + " attack calls, " + Bots.NoWeaponAttempts.ToString(CultureInfo.InvariantCulture)
                    + " without a weapon or a target): is a weapon equipped on the player prefab and are there mobs near the bots?");
            if (Profile == LoadProfile.Dungeon && (Bots.Tracked || Bots.PortalEntries + Bots.PortalRefusals > 0) && Bots.PortalEntries == 0)
                Fail("the dungeon profile did not happen: no bot ever entered a dungeon (" + Bots.PortalRefusals.ToString(CultureInfo.InvariantCulture) + " refused entries): a portal that refuses everybody proves nothing about runs");
            bool walks = Profile == LoadProfile.Movement || (Profile == LoadProfile.Mixed && HasRole(load, BotRole.Movement));
            if (walks && Bots.Tracked && Bots.BotSecondsObserved > 0)
            {
                double speed = Bots.DistanceMovedMetres / Math.Max(1e-9, Bots.BotSecondsActive > 0 ? Bots.BotSecondsActive : Bots.BotSecondsObserved * Math.Max(1.0, load));
                if (speed < MinMeanSpeedMetresPerSecond)
                    Fail("the bots did not move: " + Bots.DistanceMovedMetres.ToString("0.#", CultureInfo.InvariantCulture) + " m over " + Bots.BotSecondsActive.ToString("0.#", CultureInfo.InvariantCulture)
                        + " bot-seconds (" + speed.ToString("0.00", CultureInfo.InvariantCulture) + " m/s, at least " + MinMeanSpeedMetresPerSecond.ToString("0.##", CultureInfo.InvariantCulture)
                        + " m/s needed): the frame times are those of an idle world (does Fish-Net run the movement of an unowned player object?)");
            }
            if (Bots.Tracked && Bots.BotSecondsObserved > 0)
            {
                if (meanActive < MinAliveFraction * load)
                    MarkInvalid("only " + meanActive.ToString("0.#", CultureInfo.InvariantCulture) + " of the planned " + load.ToString("0.#", CultureInfo.InvariantCulture) + " bots were alive and acting on average (dead bots wait for their replacement): the load was not held");
                if (Profile == LoadProfile.Dungeon)
                {
                    double runs = Bots.ConcurrentRunSeconds / Bots.BotSecondsObserved;
                    if (runs < MinAliveFraction * load)
                        MarkInvalid("only " + runs.ToString("0.#", CultureInfo.InvariantCulture) + " distinct dungeon runs were alive on average for a planned load of " + load.ToString("0.#", CultureInfo.InvariantCulture)
                            + " concurrent runs (bots that share a run are one run): the claim would count bots as runs");
                }
            }
            if (Bots.BotExceptions > 1)
                Fail(Bots.BotExceptions.ToString(CultureInfo.InvariantCulture) + " exceptions in the bot loop in this run");
        }

        /// <summary>The sidecar record of this run (JSON). Every number that could not be measured is null.</summary>
        public void WriteDetail(JsonWriter w, double load, IReadOnlyList<LoadSloVerdict> verdicts)
        {
            w.BeginObject();
            w.Name("number").Number((long)(Plan != null ? Plan.Number : 0));
            w.Name("role").String(Plan != null && Plan.Role == PlanRole.Confirm ? "confirm" : "ascend");
            w.Name("profile").String(LoadProfiles.ReportId(Profile));
            w.Name("load").Number(load);
            w.Name("steadySeconds").Number(SteadySeconds);
            w.Name("invalid").Bool(Invalid);
            w.Name("invalidReason").String(InvalidReason);
            w.Name("frame").BeginObject();
            w.Name("what").String("wall-clock ms between frames of the main thread, steady phase only; percentiles from log buckets of about 15 percent width");
            w.Name("count").Number(frames.Count);
            w.Name("meanMs").Number(frames.Mean);
            w.Name("p50Ms").Number(frames.Quantile(0.5));
            w.Name("p95Ms").Number(frames.Quantile(0.95));
            w.Name("p99Ms").Number(frames.Quantile(0.99));
            w.Name("maxMs").Number(frames.Max);
            w.EndObject();
            w.Name("mainThreadCpuMs").BeginObject();
            w.Name("available").Bool(cpuN > 0);
            w.Name("mean").Number(cpuN == 0 ? double.NaN : cpuSum / cpuN);
            w.Name("max").Number(cpuN == 0 ? double.NaN : cpuMax);
            w.EndObject();
            w.Name("processCpuCores").Number(procCpuN == 0 ? double.NaN : procCpuSum / procCpuN);
            w.Name("gcAllocBytesPerFrame").Number(gcN == 0 ? double.NaN : gcSum / gcN);
            w.Name("memoryMb").BeginObject();
            w.Name("source").String(memoryN == 0 ? "unavailable" : memoryFromUnityCounter ? "unity-total-used-memory" : "process-working-set");
            w.Name("start").Number(double.IsNaN(firstMemory) ? double.NaN : firstMemory);
            w.Name("end").Number(double.IsNaN(lastMemory) ? double.NaN : lastMemory);
            w.Name("peak").Number(double.IsNaN(peakMemory) ? double.NaN : peakMemory);
            w.EndObject();
            w.Name("rendering").BeginObject();
            w.Name("note").String("CLIENT rendering counters of THIS process: meaningful only in a development build or the Editor with a graphics device; a headless server reports none (null)");
            w.Name("available").Bool(renderN > 0);
            w.Name("drawCallsMean").Number(renderN == 0 ? double.NaN : drawSum / renderN);
            w.Name("drawCallsPeak").Number(renderN == 0 ? double.NaN : renderPeakDraw);
            w.Name("batchesMean").Number(renderN == 0 ? double.NaN : batchSum / renderN);
            w.Name("setPassCallsMean").Number(renderN == 0 ? double.NaN : setPassSum / renderN);
            w.Name("trianglesMean").Number(renderN == 0 ? double.NaN : triSum / renderN);
            w.EndObject();
            w.Name("bandwidth").BeginObject();
            w.Name("note").String("server-side bots have no connection, so nothing was sent to them: NOT MEASURED by the bots. A number here only counts real clients that were connected.");
            w.Name("bytesInPerSecondMean").Number(bytesN == 0 ? double.NaN : bytesInSum / bytesN);
            w.Name("bytesOutPerSecondMean").Number(bytesN == 0 ? double.NaN : bytesOutSum / bytesN);
            w.EndObject();
            w.Name("generator").BeginObject();
            w.Name("botLogicMs").Number(generatorMs);
            w.Name("shareOfMainThread").Number(GeneratorShare);
            w.EndObject();
            w.Name("bots").BeginObject();
            w.Name("spawned").Number((long)Bots.Spawned);
            w.Name("spawnFailures").Number((long)Bots.SpawnFailures);
            w.Name("despawned").Number((long)Bots.Despawned);
            w.Name("deaths").Number((long)Bots.Deaths);
            w.Name("respawns").Number((long)Bots.Respawns);
            w.Name("peak").Number((long)Bots.PeakBots);
            w.Name("atSteadyStart").Number((long)Bots.BotsAtSteadyStart);
            w.Name("atSteadyEnd").Number((long)Bots.BotsAtSteadyEnd);
            w.Name("attackCalls").Number(Bots.AttackCalls);
            w.Name("attacksStarted").Number(Bots.AttacksStarted);
            w.Name("noWeaponAttempts").Number(Bots.NoWeaponAttempts);
            w.Name("portalEntries").Number(Bots.PortalEntries);
            w.Name("portalRefusals").Number(Bots.PortalRefusals);
            w.Name("dungeonExits").Number(Bots.DungeonExits);
            w.Name("persistenceViolations").Number((long)Bots.PersistenceViolations);
            w.Name("exceptions").Number(Bots.BotExceptions);
            w.Name("distanceMovedMetres").Number(Bots.DistanceTrackedOrNaN());
            w.Name("meanActiveBots").Number(Bots.BotSecondsObserved > 0 ? Bots.BotSecondsActive / Bots.BotSecondsObserved : double.NaN);
            w.Name("peakConcurrentRuns").Number((long)Bots.PeakConcurrentRuns);
            w.Name("meanConcurrentRuns").Number(Bots.BotSecondsObserved > 0 ? Bots.ConcurrentRunSeconds / Bots.BotSecondsObserved : double.NaN);
            w.EndObject();
            w.Name("verdicts").BeginArray();
            if (verdicts != null)
                foreach (LoadSloVerdict v in verdicts)
                {
                    w.BeginObject();
                    w.Name("id").String(v.Id);
                    w.Name("outcome").String(LoadSloVerdict.Text(v.Outcome));
                    w.Name("observed").Number(v.Observed);
                    w.EndObject();
                }
            w.EndArray();
            w.Name("samplesDropped").Number(samples.Dropped);
            w.Name("samples").BeginArray();
            foreach (PerfSample s in samples.ToArray())
            {
                w.BeginObject();
                w.Name("t").Number(s.AtSeconds);
                w.Name("frames").Number((long)s.Frames);
                w.Name("frameMsMean").Number(s.FrameMsMean);
                w.Name("frameMsMax").Number(s.FrameMsMax);
                Opt(w, "mainThreadCpuMs", s.MainThreadCpuMs);
                Opt(w, "gcAllocBytesPerFrame", s.GcAllocBytesPerFrame);
                Opt(w, "totalUsedMemoryMb", s.TotalUsedMemoryMb);
                Opt(w, "gcUsedMemoryMb", s.GcUsedMemoryMb);
                Opt(w, "workingSetMb", s.WorkingSetMb);
                Opt(w, "processCpuCores", s.ProcessCpuCores);
                Opt(w, "drawCalls", s.DrawCalls);
                Opt(w, "batches", s.Batches);
                Opt(w, "setPassCalls", s.SetPassCalls);
                Opt(w, "triangles", s.Triangles);
                Opt(w, "bytesInPerSecond", s.BytesInPerSecond);
                Opt(w, "bytesOutPerSecond", s.BytesOutPerSecond);
                w.Name("bots").Number((long)s.Bots);
                w.Name("players").Number((long)s.Players);
                w.EndObject();
            }
            w.EndArray();
            w.EndObject();
        }

        private static void Opt(JsonWriter w, string name, double? v)
        {
            if (v.HasValue)
                w.Name(name).Number(v.Value);
            else
                w.Name(name).Null();
        }

        private static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max);
    }
}
#endif
