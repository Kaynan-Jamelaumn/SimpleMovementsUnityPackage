#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.Capacity;

namespace GameNet.Tests
{
    /// <summary>Fixtures shared by the capacity tests. Every number here is a TEST number: nothing in this file is a measurement of any machine.</summary>
    internal static class CapacityKit
    {
        public const string Class = "test-class-8c-dedicated";
        public const string Build = "build-test-1";

        public static MachineClassSpec Dedicated => MachineClassSpec.Dedicated(Class);
        public static CapacityFileContext Context(ValidationOptions options = null) => new CapacityFileContext(Build, Dedicated, options);

        public static EnvironmentDescriptor Env() => new EnvironmentDescriptor
        {
            Os = "TestOS 1.0",
            CpuModel = "Test CPU",
            LogicalCores = 8,
            RamMb = 32768,
            UnityVersion = "6000.0.0f1",
            ScriptingBackend = "IL2CPP",
            DevelopmentBuild = false,
            MachineClass = Class,
            ContainerOrVm = false,
        };

        public static LoadRun Run(string profile, double load, double tickP99, bool pass = true, double duration = 120)
        {
            var r = new LoadRun
            {
                Profile = profile,
                Unit = CapacityUnit.Players,
                Scope = CapacityScope.Node,
                Load = load,
                DurationSeconds = duration,
                Tick = new TickStats { P50Ms = tickP99 / 4, P95Ms = tickP99 / 2, P99Ms = tickP99, MaxMs = tickP99 * 2 },
                GcAllocBytesPerTick = 100,
                MemoryMbStart = 500,
                MemoryMbEnd = 520,
                MemoryMbPeak = 530,
                BytesPerSecondUpPerPlayer = 1000,
                BytesPerSecondDownPerPlayer = 2000,
                BytesPerSecondUpTotal = 1000 * load,
                BytesPerSecondDownTotal = 2000 * load,
            };
            r.Operations.Add(new OperationStats { Name = "move", Count = 1000, CpuMsPerOp = 0.01, P50Ms = 1, P95Ms = 2, P99Ms = 3 });
            r.Verdicts.Add(new LoadSloVerdict("tick_p99", pass ? LoadVerdictOutcome.Pass : LoadVerdictOutcome.Fail, tickP99));
            r.Verdicts.Add(new LoadSloVerdict("login_p99", LoadVerdictOutcome.NoData));
            return r;
        }

        /// <summary>A report that is VALID for <see cref="Context"/>: three headline runs at 20 players (tick p99 10, 10.5, 9.8 ms: a low variation) and one run at 30 players that breaches an objective (the knee).</summary>
        public static LoadReport Report(string id = "rep-1", BoundKind bound = BoundKind.Lower, double value = 20)
        {
            var rep = new LoadReport
            {
                ReportId = id,
                BuildId = Build,
                GameVersion = "1.2.3",
                ProtocolVersion = 7,
                Environment = Env(),
                CalibrationMs = 120,
                GeneratorCpuShare = 0.3,
                LoadAverageAtStart = 0.5,
            };
            rep.Runs.Add(Run("mixed", value, 10.0));
            rep.Runs.Add(Run("mixed", value, 10.5));
            rep.Runs.Add(Run("mixed", value, 9.8));
            rep.Runs.Add(Run("mixed", value + 10, 40.0, false));
            rep.Claims.Add(new LoadClaim { Unit = CapacityUnit.Players, Scope = CapacityScope.Node, Value = value, Bound = bound, Profile = "mixed" });
            return rep;
        }

        public static CapacityDimension PlayersNode(string cls = Class) => new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, cls);

        public static CapacityLimit ReportLimit(double value, string cls = Class, bool validated = true, string reportId = "rep-1", BoundKind bound = BoundKind.Lower) =>
            new CapacityLimit(PlayersNode(cls), value, CapacitySource.Report, validated, reportId, "2026-01-01T00:00:00Z", "test", bound);

        /// <summary>A file with the valid report applied.</summary>
        public static CapacityFile AppliedFile(LoadReport report = null)
        {
            CapacityApplyResult r = CapacityFile.Empty.Apply(report ?? Report(), Context(), "2026-01-01T00:00:00Z", "test");
            if (!r.Ok)
                throw new InvalidOperationException("fixture report is not valid: " + string.Join("; ", r.Reasons));
            return r.File;
        }
    }
}
#endif
