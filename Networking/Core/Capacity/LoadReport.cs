using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace GameNet.Capacity
{
    /// <summary>What the machine that produced a report is. A report is only about THIS machine class; every field must be filled for the report to count.</summary>
    public sealed class EnvironmentDescriptor
    {
        public string Os { get; set; } = "";
        public string CpuModel { get; set; } = "";
        public int LogicalCores { get; set; }
        public long RamMb { get; set; }

        /// <summary>Unity version (needed for node and run scoped claims: the numbers are Unity server numbers). Blank is allowed for a hub-only report.</summary>
        public string UnityVersion { get; set; } = "";

        /// <summary>"Mono" or "IL2CPP" for a Unity measurement; blank for a hub-only report.</summary>
        public string ScriptingBackend { get; set; } = "";

        /// <summary>True when the Unity build was a development build (profiler hooks, no optimisations): such numbers are slower than a release build and must be labelled so.</summary>
        public bool DevelopmentBuild { get; set; }

        /// <summary>The operator's own label of the hardware class the claim is about, e.g. "8-core dedicated, 32 GB". Free-form ASCII; reports and limits match it exactly.</summary>
        public string MachineClass { get; set; } = "";

        /// <summary>True when the measurement ran in a container or a virtual machine (a shared machine): it never validates a limit for a target class that is a dedicated machine.</summary>
        public bool ContainerOrVm { get; set; }
    }

    /// <summary>The words the profile of a run or claim may start with. The capacity kit labels its profiles <c>bots-...</c>: server-side players WITHOUT a connection (no network, no per-owner state cost).</summary>
    public static class CapacityProfiles
    {
        public const string BotsPrefix = "bots-";

        /// <summary>True for a profile of server-side bots without a connection: the numbers say nothing about network cost or about the per-owner work a real player causes.</summary>
        public static bool IsBots(string profile) => profile != null && profile.StartsWith(BotsPrefix, StringComparison.Ordinal);

        /// <summary>The sentence that must stand next to any number that comes from a bots profile (doctor, Why text, apply dialog).</summary>
        public const string BotsNote = "server-side bots without a connection: network cost and per-owner state cost were NOT measured, real players cost more";
    }

    /// <summary>Cost and latency of one kind of operation. The percentiles are measured from the INTENDED time of the operation (open-loop), not from the moment it was sent, so a stalled generator cannot hide a slow server.</summary>
    public sealed class OperationStats
    {
        public string Name { get; set; } = "";
        public long Count { get; set; }
        public double CpuMsPerOp { get; set; }
        public double P50Ms { get; set; }
        public double P95Ms { get; set; }
        public double P99Ms { get; set; }
    }

    /// <summary>Frame or tick time of the server during a run, in milliseconds.</summary>
    public sealed class TickStats
    {
        public double P50Ms { get; set; }
        public double P95Ms { get; set; }
        public double P99Ms { get; set; }
        public double MaxMs { get; set; }
    }

    public enum LoadVerdictOutcome
    {
        Pass = 0,
        Fail = 1,
        /// <summary>Nothing measured this objective: NOT a pass.</summary>
        NoData = 2,
    }

    /// <summary>The verdict on one objective of <c>slo.json</c> during a run (or live).</summary>
    public sealed class LoadSloVerdict
    {
        public string Id { get; set; } = "";
        public LoadVerdictOutcome Outcome { get; set; }

        /// <summary>The observed number; NaN when there was none (NoData).</summary>
        public double Observed { get; set; } = double.NaN;

        /// <summary>The limit this objective was judged against (NaN = not recorded). With <see cref="Comparison"/> and <see cref="Statistic"/> it lets a reader audit what "pass" meant.</summary>
        public double Threshold { get; set; } = double.NaN;

        /// <summary>"&lt;=", "&lt;", "&gt;=", "&gt;" or "" (not recorded).</summary>
        public string Comparison { get; set; } = "";

        /// <summary>The statistic that was judged, for example "p99", "p50", "rate", "value" or "" (not recorded).</summary>
        public string Statistic { get; set; } = "";

        public LoadSloVerdict()
        {
        }

        public LoadSloVerdict(string id, LoadVerdictOutcome outcome, double observed = double.NaN)
        {
            Id = id ?? "";
            Outcome = outcome;
            Observed = observed;
        }

        public static string Text(LoadVerdictOutcome o) => o == LoadVerdictOutcome.Pass ? "pass" : o == LoadVerdictOutcome.Fail ? "fail" : "noData";

        public static bool TryParse(string text, out LoadVerdictOutcome outcome)
        {
            for (int i = 0; i <= 2; i++)
                if (string.Equals(text, Text((LoadVerdictOutcome)i), StringComparison.Ordinal))
                {
                    outcome = (LoadVerdictOutcome)i;
                    return true;
                }
            outcome = LoadVerdictOutcome.NoData;
            return false;
        }
    }

    /// <summary>One run of one load profile at one load level.</summary>
    public sealed class LoadRun
    {
        public string Profile { get; set; } = "";

        /// <summary>What <see cref="Load"/> counts (players, runs...) and at which scope.</summary>
        public CapacityUnit Unit { get; set; } = CapacityUnit.Players;
        public CapacityScope Scope { get; set; } = CapacityScope.Node;

        /// <summary>How many bots or players (or runs...) the generator held during the run.</summary>
        public double Load { get; set; }

        public double DurationSeconds { get; set; }
        public List<OperationStats> Operations { get; set; } = new List<OperationStats>();
        public TickStats Tick { get; set; } = new TickStats();
        public double GcAllocBytesPerTick { get; set; }
        public double MemoryMbStart { get; set; }
        public double MemoryMbEnd { get; set; }
        public double MemoryMbPeak { get; set; }
        public double BytesPerSecondUpPerPlayer { get; set; }
        public double BytesPerSecondDownPerPlayer { get; set; }
        public double BytesPerSecondUpTotal { get; set; }
        public double BytesPerSecondDownTotal { get; set; }

        /// <summary>One verdict per objective of slo.json. A verdict may Fail (a run beyond the knee is expected to) without the run being broken.</summary>
        public List<LoadSloVerdict> Verdicts { get; set; } = new List<LoadSloVerdict>();

        /// <summary>Harness or server failures (a crash, a disconnect storm, a generator error). A run with any failure never counts. An SLO breach is a verdict, not a failure.</summary>
        public List<string> Failures { get; set; } = new List<string>();

        /// <summary>Set by the kit when the run itself was not trustworthy (the generator starved, the machine was busy...). Such a run never counts.</summary>
        public bool Invalid { get; set; }

        public string InvalidReason { get; set; } = "";

        /// <summary>Counters this run could NOT measure (for example "gcAllocBytesPerTick", "memoryMb"): the numbers of those counters in this run are 0 and mean "not measured", never a measured zero.</summary>
        public List<string> Unavailable { get; set; } = new List<string>();

        /// <summary>The names <see cref="Unavailable"/> uses for the counters whose number may then be NaN (written as null).</summary>
        public const string GcAllocCounter = "gcAllocBytesPerTick";
        public const string MemoryCounter = "memoryMb";

        /// <summary>The mean number of bots that were alive and acting during the steady phase (NaN = not recorded).</summary>
        public double MeanActiveBots { get; set; } = double.NaN;
    }

    /// <summary>What the report says holds: this much of a dimension, as a lower bound or as a found knee, at this profile. The runs at exactly this load are the HEADLINE runs.</summary>
    public sealed class LoadClaim
    {
        public CapacityUnit Unit { get; set; } = CapacityUnit.Players;
        public CapacityScope Scope { get; set; } = CapacityScope.Node;
        public double Value { get; set; }
        public BoundKind Bound { get; set; } = BoundKind.Lower;
        public string Profile { get; set; } = "";
    }

    /// <summary>
    /// A load report (schema version 1): one measurement session on one machine, written by the user-run capacity kit or by LoadSim and read back by <see cref="LoadReportJson"/>.
    /// This class is only DATA. Whether the numbers may be believed is decided by <see cref="LoadReportValidator"/>; whether they may change a limit is decided by <see cref="CapacityGovernor"/> and <see cref="CapacityFile"/>.
    /// </summary>
    public sealed class LoadReport
    {
        public const int CurrentSchema = 1;
        public const int MaxRuns = 32;
        public const int MaxOperationsPerRun = 16;
        public const int MaxVerdictsPerRun = 32;
        public const int MaxFailuresPerRun = 16;
        public const int MaxClaims = 16;
        public const int MaxIdChars = 64;
        public const int MaxTextChars = 200;
        public const int MaxUnavailablePerRun = 8;

        /// <summary>The producer of reports whose numbers are about the Unity game server (the capacity kit).</summary>
        public const string ToolCapacityKit = "capacity-kit";

        /// <summary>The hub load generator (.NET): its numbers are about the hub, never about a Unity node.</summary>
        public const string ToolLoadSim = "loadsim";

        public int Schema { get; set; } = CurrentSchema;
        public string ReportId { get; set; } = "";
        public string BuildId { get; set; } = "";
        public string GameVersion { get; set; } = "";
        public int ProtocolVersion { get; set; }
        public EnvironmentDescriptor Environment { get; set; } = new EnvironmentDescriptor();

        /// <summary>The result of <see cref="CalibrationBenchmark"/> on the same machine, in milliseconds: "this machine ran the fixed loop in X ms". It lets two machines be compared; it claims nothing more.</summary>
        public double CalibrationMs { get; set; }

        /// <summary>The fraction (0..1) of the CPU budget that the LOAD GENERATOR itself used. A generator that eats the machine measures itself.</summary>
        public double GeneratorCpuShare { get; set; }

        /// <summary>The load average (1 minute) when the session started; negative or NaN when it was not measured.</summary>
        public double LoadAverageAtStart { get; set; }

        /// <summary>Which tool wrote the report: <see cref="ToolCapacityKit"/> or <see cref="ToolLoadSim"/> ("" = not stated). A <see cref="ToolLoadSim"/> report can never carry a node or run claim.</summary>
        public string Tool { get; set; } = "";

        /// <summary>The tick rate (Hz) of the server the frame numbers were measured on; 0 = not recorded. The objectives are multiples of the tick interval, so a number only means something with it.</summary>
        public int TickRate { get; set; }

        /// <summary>Application.targetFrameRate (0 = not recorded; Unity's own "no cap" is -1) and QualitySettings.vSyncCount at the time of the measurement (only meaningful when <see cref="TickRate"/> is recorded). The frame cadence equals the tick only when the cap equals the tick rate and vSync is off.</summary>
        public int TargetFrameRate { get; set; }
        public int VSyncCount { get; set; }

        /// <summary>Where the objectives that judged the runs came from ("built-in PLACEHOLDER objectives", "slo.json (3 objectives)"), and a SHA-256 hex digest of them ("" = not recorded).</summary>
        public string ObjectivesSource { get; set; } = "";
        public string ObjectivesDigest { get; set; } = "";

        /// <summary>"detected", "operator" or "assumed" (the machine could not be told): how <see cref="EnvironmentDescriptor.ContainerOrVm"/> was decided. "" = not recorded.</summary>
        public string ContainerSource { get; set; } = "";

        /// <summary>"measured", "operator" or "unavailable": how <see cref="LoadAverageAtStart"/> was decided. "" = not recorded.</summary>
        public string LoadAverageSource { get; set; } = "";

        public List<LoadRun> Runs { get; set; } = new List<LoadRun>();
        public List<LoadClaim> Claims { get; set; } = new List<LoadClaim>();

        /// <summary>SHA-256 (lower-case hex) of the canonical JSON of this report: it names exactly these numbers. A capacity file stores it next to the limits it justifies.</summary>
        public string ComputeDigest()
        {
            string json = LoadReportJson.Write(this);
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(json));
                return Hex(h);
            }
        }

        internal static string Hex(byte[] bytes)
        {
            const string digits = "0123456789abcdef";
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
                sb.Append(digits[bytes[i] >> 4]).Append(digits[bytes[i] & 15]);
            return sb.ToString();
        }
    }
}
