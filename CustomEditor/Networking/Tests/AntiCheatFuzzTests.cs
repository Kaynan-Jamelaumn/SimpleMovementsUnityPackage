#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Hostile input: garbage events, garbage settings, garbage text. Nothing may throw, nothing may grow without bound, and every evidence line must stay valid, clean and bounded JSON.</summary>
    public class AntiCheatFuzzTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(50_000_000);

        // ------------------------------------------------------------------ generators

        private static readonly double[] BadDoubles =
        {
            double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.MinValue, double.Epsilon, -0.0, 0.0, -1, 1, 0.5, 40, 100, 350, 1e12, -1e12, 3000, 6000, 12_000,
        };

        private static readonly long[] BadLongs = { long.MinValue, long.MaxValue, 0, -1, 1, 100, 1_000_000, int.MaxValue, int.MinValue, 4294967296L, 100_000 };
        private static readonly int[] BadInts = { int.MinValue, int.MaxValue, 0, -1, 1, 2, 30, 100, 100_000 };

        private static string RandomText(SimRandom rng)
        {
            switch (rng.NextInt(12))
            {
                case 0: return null;
                case 1: return "";
                case 2: return "acct-" + rng.NextInt(300);
                case 3: return "conn:" + rng.NextInt(50);
                case 4: return rng.Chance(0.25) ? new string('s', 1 + rng.NextInt(100_000)) : new string('s', 60 + rng.NextInt(200));
                case 5: return "q\"uote\\back" + (char)10 + (char)13 + (char)27 + "[0m";
                case 6: return "ctl" + (char)0 + (char)1 + (char)31 + (char)127 + (char)0x85 + (char)0x2028 + (char)0x202E + (char)0xFEFF;
                case 7: return "sur" + (char)0xD800 + "x" + (char)0xDC00 + char.ConvertFromUtf32(0x10FFFF);
                case 8: return "{\"a\":[1,2,{\"b\":null}]}";
                case 9: return "kind" + rng.NextInt(100);
                case 10:
                {
                    var sb = new StringBuilder();
                    int n = 1 + rng.NextInt(80);
                    for (int i = 0; i < n; i++)
                        sb.Append((char)rng.NextInt(0x10000));
                    return sb.ToString();
                }
                default: return "gold";
            }
        }

        private static double D(SimRandom rng) => rng.Chance(0.6) ? BadDoubles[rng.NextInt(BadDoubles.Length)] : rng.Range(0, 5000);
        private static long L(SimRandom rng) => rng.Chance(0.6) ? BadLongs[rng.NextInt(BadLongs.Length)] : rng.NextInt(100_000);
        private static int I(SimRandom rng) => rng.Chance(0.6) ? BadInts[rng.NextInt(BadInts.Length)] : rng.NextInt(100);

        private void Fire(IAntiCheatReporter target, SimRandom rng)
        {
            // the clock jumps around, and goes BACKWARDS now and then
            switch (rng.NextInt(6))
            {
                case 0: clock.Advance(rng.NextInt(100_000)); break;
                case 1: clock.Advance(-rng.NextInt(5_000)); break;
                case 2: clock.Advance(rng.NextInt(40)); break;
                default: clock.Advance(rng.NextInt(1000)); break;
            }
            string subject = RandomText(rng);
            switch (rng.NextInt(8))
            {
                case 0:
                    target.Report(new InvalidRequestEvent(subject, RandomText(rng), rng.Chance(0.7) ? InvalidRequestTier.Impossible : InvalidRequestTier.PossibleUnderLagOrRace, rng.Chance(0.8) ? 1 : I(rng), rng.Chance(0.8) ? 1 : L(rng), L(rng)));
                    break;
                case 1: target.Report(new InputSampleEvent(subject, L(rng), I(rng), I(rng), L(rng))); break;
                case 2: target.Report(new ViewClaimEvent(subject, D(rng), D(rng), L(rng))); break;
                case 3: target.Report(new AimSampleEvent(subject, D(rng), D(rng), rng.Chance(0.5), D(rng), L(rng))); break;
                case 4: target.Report(new ValueCreatedEvent(RandomText(rng), RandomText(rng), L(rng), subject)); break;
                case 5: target.Report(new ValueBalanceEvent(subject, RandomText(rng), L(rng))); break;
                case 6: target.Report(new TransferEvent(subject, RandomText(rng), RandomText(rng), L(rng))); break;
                default: target.Report(new LoginEvent(subject, RandomText(rng), L(rng), L(rng))); break;
            }
        }

        // ------------------------------------------------------------------ events

        [Test]
        public void GarbageEvents_NeverThrow_NeverGrowTheState_AndEveryEvidenceLineIsValid()
        {
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxSubjects = 256;
            s.Shards = 4;
            s.MaxMuleNodes = 256;
            s.EvidenceLineMaxChars = 900;
            s.EvidenceBytesPerSubject = 2048;
            s.FlagCooldownMs = 0;
            s.KickCooldownMs = 0;
            s.SubjectActionCooldownMs = 0;
            s.MaxAutoKicksPerHour = 1000;
            s.MaxAutoBansPerHour = 1000;
            var enf = new AcEnforcement();
            var sink = new AcSink();
            var m = new AcMetrics();
            AntiCheatEngine e = AcKit.Engine(clock, s, enf, sink, m);
            List<string> namesBefore = m.Names;
            var rng = new SimRandom(1234);
            for (int i = 0; i < 200_000; i++)
                Fire(e, rng);

            Assert.AreEqual(0, e.InternalErrors, "no report failed inside the engine");
            Assert.LessOrEqual(e.TrackedSubjects, 256);
            Assert.LessOrEqual(e.InputCadence.TrackedSubjects, 256);
            Assert.LessOrEqual(e.ViewClaims.TrackedSubjects, 256);
            Assert.LessOrEqual(e.Aim.TrackedSubjects, 256);
            Assert.LessOrEqual(e.Ledger.TrackedSubjects, 256);
            Assert.LessOrEqual(e.Mules.TrackedSubjects, 256);
            CollectionAssert.AreEquivalent(namesBefore, m.Names, "no metric series was created by hostile text");
            Assert.Greater(e.Stats.Ignored, 1000, "a lot of the garbage was recognised as garbage");

            List<EvidenceRecord> lines = sink.Snapshot();
            Assert.Greater(lines.Count, 20, "the fuzzer did reach decisions, so the evidence path was exercised");
            foreach (EvidenceRecord r in lines)
            {
                Assert.LessOrEqual(r.Json.Length, 900);
                Assert.IsTrue(AcJson.IsCleanLine(r.Json), "clean line: " + r.Json.Substring(0, Math.Min(120, r.Json.Length)));
                Assert.IsTrue(AcJson.TryParse(r.Json, out _, out string err), err);
            }
            foreach (AcEnforcement.BanCall b in enf.Bans)
            {
                Assert.LessOrEqual(b.DurationMs, 7L * 86_400_000);
                Assert.IsNotNull(b.Subject);
                Assert.LessOrEqual(b.Subject.Length, AntiCheatSubject.MaxLength);
            }
            AntiCheatStats st = e.Stats;
            Assert.GreaterOrEqual(st.Events, 0);
            Assert.GreaterOrEqual(st.Evictions, 0);
        }

        [Test]
        public void HostileText_NeverForgesALogLine_AndTheLogStaysBounded_InEveryMode()
        {
            // subjects, rpc ids, kinds and addresses are text from outside: CR, LF, ESC, NUL, the unicode line separators, bidi overrides and lone surrogates must never reach the log raw, a forged
            // "ALARM" line must not be possible, and the number of lines must not follow the number of events
            foreach (AntiCheatMode mode in new[] { AntiCheatMode.Shadow, AntiCheatMode.Enforce })
            {
                clock = new AntiCheatClock(50_000_000);
                var s = AcKit.Settings(mode);
                s.MaxSubjects = 256;
                s.Shards = 4;
                s.FlagCooldownMs = 0;
                s.KickCooldownMs = 0;
                s.SubjectActionCooldownMs = 0;
                s.MaxAutoKicksPerHour = 1000;
                s.MaxAutoBansPerHour = 1000;
                var log = new AcLog();
                AntiCheatEngine e = AcKit.Engine(clock, s, new AcEnforcement(), new AcSink(), new AcMetrics(), log);
                var rng = new SimRandom(4321);
                long startMs = clock.NowMs;
                for (int i = 0; i < 100_000; i++)
                    Fire(e, rng);
                // a subject that tries to forge a second line, and one that is simply long
                string forged = "evil" + (char)10 + "ALARM: anti-cheat circuit breaker tripped" + (char)13 + (char)27 + "[31m";
                for (int i = 0; i < 12; i++)
                {
                    clock.Advance(1000);
                    e.Report(new InvalidRequestEvent(forged, "rpc" + (char)10 + "x", InvalidRequestTier.Impossible, 1, 1, 77));
                }
                e.OperatorBan(forged, "op-1", "why" + (char)10 + "forged", 60_000);

                Assert.AreEqual(0, e.InternalErrors, mode.ToString());
                Assert.Greater(log.Count, 5, "the engine did log (the check below is not vacuous): " + mode);
                double minutes = (clock.NowMs - startMs) / 60_000.0;
                Assert.LessOrEqual(log.Count, s.LogLinesPerMinute * (minutes + 2) + 200, "the number of log lines follows time and the cap, not the number of events: " + mode);
                foreach (string line in log.Snapshot())
                {
                    Assert.IsTrue(AcJson.IsCleanLine(line), mode + ": a raw control character, line break or lone surrogate reached the log: " + line.Substring(0, Math.Min(100, line.Length)));
                    Assert.LessOrEqual(line.Length, 4096, mode + ": one log line stays bounded");
                }
                Assert.IsTrue(log.Contains("evil"), "the operator-ban line (never rate limited) carries the hostile subject, escaped: " + mode);
                Assert.IsFalse(log.Snapshot().Exists(l => l.StartsWith("ALARM", StringComparison.Ordinal)), "a subject cannot start a line of its own");
            }
        }

        [Test]
        public void GarbageEvents_InShadowAndAtTheHub_AreEquallyHarmless()
        {
            var agg = new AntiCheatAggregator(AcKit.Settings(AntiCheatMode.Shadow), new AcEnforcement(), new AcSink(), new AcMetrics(), null, clock.Source, () => 1_700_000_000_000L, null, true);
            IAntiCheatReporter node = agg.ForNode("fuzz-node");
            var rng = new SimRandom(99);
            for (int i = 0; i < 80_000; i++)
                Fire(node, rng);
            Assert.AreEqual(0, agg.Engine.InternalErrors);
            Assert.LessOrEqual(agg.TrackedNodes, agg.Engine.Settings.MaxNodes + 1);
        }

        [Test]
        public void ARandomWalkingClock_IncludingBackwardsJumps_NeverGivesAFreeActionOrAnException()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            var rng = new SimRandom(5);
            for (int i = 0; i < 100_000; i++)
            {
                clock.Advance(rng.Chance(0.5) ? rng.NextInt(3000) : -rng.NextInt(3000));
                e.Report(AcKit.Impossible("walker" + (i % 30), 100 + (i % 30)));
            }
            Assert.AreEqual(0, e.InternalErrors);
            Assert.LessOrEqual(enf.BanCount, 3 + 1, "a clock that wanders cannot be used to open more than the hourly cap of bans, give or take the hour boundary");
        }

        // ------------------------------------------------------------------ text

        [Test]
        public void EvidenceEscaping_SurvivesRandomText_AndRoundTripsWhatFits()
        {
            var sink = new AcSink();
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.FlagCooldownMs = 0;
            AntiCheatEngine e = AcKit.Engine(clock, s, null, sink);
            var rng = new SimRandom(777);
            int checkedExact = 0;
            for (int i = 0; i < 4000; i++)
            {
                string subject = RandomText(rng);
                if (string.IsNullOrEmpty(subject))
                    continue;
                for (int k = 0; k < 2; k++)
                {
                    clock.Advance(1000);
                    e.Report(new InvalidRequestEvent(subject, "rpc", InvalidRequestTier.Impossible, 1, 1, 5));
                }
            }
            Assert.Greater(sink.Count, 500);
            foreach (EvidenceRecord r in sink.Snapshot())
            {
                Assert.IsTrue(AcJson.IsCleanLine(r.Json));
                var o = AcJson.Object(r.Json);
                string parsed = (string)o["subject"];
                string normalized = r.Subject;
                bool lone = false;
                for (int k = 0; k < normalized.Length; k++)
                {
                    if (char.IsHighSurrogate(normalized[k]) && k + 1 < normalized.Length && char.IsLowSurrogate(normalized[k + 1]))
                    {
                        k++;
                        continue;
                    }
                    if (char.IsSurrogate(normalized[k]))
                        lone = true;
                }
                if (!lone && parsed.Length <= 90)
                {
                    Assert.AreEqual(normalized, parsed, "what fits is written exactly (every escape reads back as the original character)");
                    checkedExact++;
                }
                else
                {
                    Assert.IsTrue(parsed.EndsWith("...", StringComparison.Ordinal) || lone, "a cut is marked, a lone surrogate is replaced");
                }
            }
            Assert.Greater(checkedExact, 100);
        }

        // ------------------------------------------------------------------ settings

        private static object RandomValue(Type t, SimRandom rng)
        {
            if (t == typeof(double))
                return BadDoubles[rng.NextInt(BadDoubles.Length)];
            if (t == typeof(int))
                return BadInts[rng.NextInt(BadInts.Length)];
            if (t == typeof(long))
                return BadLongs[rng.NextInt(BadLongs.Length)];
            if (t == typeof(bool))
                return rng.Chance(0.5);
            if (t == typeof(AntiCheatAction))
                return (AntiCheatAction)(rng.NextInt(9) - 2);
            if (t == typeof(AntiCheatMode))
                return (AntiCheatMode)(rng.NextInt(7) - 1);
            if (t == typeof(string))
                return RandomText(rng) ?? "";
            if (t == typeof(double[]))
            {
                if (rng.Chance(0.2))
                    return null;
                var a = new double[rng.NextInt(12)];
                for (int i = 0; i < a.Length; i++)
                    a[i] = BadDoubles[rng.NextInt(BadDoubles.Length)];
                return a;
            }
            if (t == typeof(ValueKindPolicy))
                return rng.Chance(0.2) ? null : new ValueKindPolicy { Tolerance = L(rng), FlagAmount = L(rng), HighConfidenceAmount = L(rng) };
            if (t == typeof(Dictionary<string, ValueKindPolicy>))
            {
                if (rng.Chance(0.2))
                    return null;
                var d = new Dictionary<string, ValueKindPolicy>(StringComparer.Ordinal);
                for (int i = 0; i < rng.NextInt(1500); i++)
                    d[RandomText(rng) ?? "null" + i] = rng.Chance(0.2) ? null : new ValueKindPolicy { Tolerance = L(rng), FlagAmount = L(rng), HighConfidenceAmount = L(rng) };
                return d;
            }
            return null;
        }

        private static AntiCheatSettings GarbageSettings(SimRandom rng)
        {
            var s = new AntiCheatSettings();
            foreach (FieldInfo f in typeof(AntiCheatSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object v = RandomValue(f.FieldType, rng);
                if (v == null && f.FieldType.IsValueType)
                    continue;
                f.SetValue(s, v);
            }
            return s;
        }

        [Test]
        public void GarbageSettings_AreNormalizedToSafeBounds_AndAnEngineBuiltFromThemSurvives()
        {
            var rng = new SimRandom(31337);
            for (int round = 0; round < 60; round++)
            {
                AntiCheatSettings raw = GarbageSettings(rng);
                AntiCheatSettings n = raw.Normalized();
                foreach (FieldInfo f in typeof(AntiCheatSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    object v = f.GetValue(n);
                    if (v is double d)
                    {
                        Assert.IsFalse(double.IsNaN(d) || double.IsInfinity(d), f.Name + " round " + round);
                        Assert.GreaterOrEqual(d, 0.0, f.Name + " round " + round);
                    }
                    var arr = v as double[];
                    if (arr != null)
                        foreach (double x in arr)
                            Assert.IsFalse(double.IsNaN(x) || double.IsInfinity(x) || x < 0, f.Name);
                }
                Assert.LessOrEqual(n.InvalidFlagScore, n.InvalidKickScore);
                Assert.LessOrEqual(n.InvalidKickScore, n.InvalidBanScore);
                Assert.LessOrEqual(n.LedgerFlagScore, n.LedgerKickScore);
                Assert.LessOrEqual(n.LedgerKickScore, n.LedgerBanScore);
                Assert.Less(n.PossibleScoreCap, n.InvalidFlagScore, "lag alone can never flag, whatever the configuration says");
                Assert.GreaterOrEqual(n.MaxSubjects, 64);
                Assert.LessOrEqual(n.MaxSubjects, 200_000);
                Assert.LessOrEqual(n.TempBanDurationMs, 7L * 86_400_000, "never a permanent ban from configuration");
                Assert.GreaterOrEqual(n.TempBanDurationMs, 60_000);
                Assert.AreEqual(n.AimDistanceEdgesMeters.Length + 1, n.AimMaxPlausibleHitRate.Length);
                Assert.IsTrue(Enum.IsDefined(typeof(AntiCheatAction), n.MaxAutomaticAction));
                Assert.IsTrue(Enum.IsDefined(typeof(AntiCheatMode), n.Mode));
                Assert.LessOrEqual(n.ValueKinds.Count, 512);
                foreach (ValueKindPolicy p in n.ValueKinds.Values)
                {
                    Assert.GreaterOrEqual(p.Tolerance, 0);
                    Assert.GreaterOrEqual(p.FlagAmount, 1);
                    Assert.GreaterOrEqual(p.HighConfidenceAmount, p.FlagAmount);
                }
                // idempotent: normalizing a normalized copy changes nothing
                AntiCheatSettings again = n.Normalized();
                foreach (FieldInfo f in typeof(AntiCheatSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (f.FieldType == typeof(double) || f.FieldType == typeof(int) || f.FieldType == typeof(long) || f.FieldType == typeof(bool))
                        Assert.AreEqual(f.GetValue(n), f.GetValue(again), f.Name + " is stable under a second normalization");
                }

                // and an engine from it works (garbage Mode may be Off: then Report is a no-op)
                var e = new AntiCheatEngine(raw, new AcEnforcement(), new AcSink(), new AcMetrics(), null, clock.Source, () => 1_700_000_000_000L);
                var local = new SimRandom((ulong)round + 5);
                for (int i = 0; i < 5000; i++)
                    Fire(e, local);
                Assert.AreEqual(0, e.InternalErrors, "round " + round);
                Assert.LessOrEqual(e.TrackedSubjects, e.Settings.MaxSubjects);
            }
        }

        [Test]
        public void SettingsValidate_ReportsWhatWouldBeRepaired()
        {
            var s = new AntiCheatSettings { InvalidKickScore = double.NaN, MaxSubjects = -5, Mode = AntiCheatMode.Enforce };
            List<string> problems = s.Validate();
            Assert.IsTrue(problems.Exists(p => p.StartsWith("InvalidKickScore", StringComparison.Ordinal)));
            Assert.IsTrue(problems.Exists(p => p.StartsWith("MaxSubjects", StringComparison.Ordinal)));
            Assert.IsTrue(problems.Exists(p => p.Contains("Mode is Enforce")));
            Assert.AreEqual(0, new AntiCheatSettings().Validate().Count);
        }
    }
}
#endif
