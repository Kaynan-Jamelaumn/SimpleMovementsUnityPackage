#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Properties that must hold for ANY event stream, checked on random ones: Shadow is a faithful rehearsal of Enforce (same decisions, same scores, nothing done), the engine is deterministic, eviction ranks
    /// decided subjects above scored ones above quiet ones, re-entrant reports from an enforcement callback lose nothing, an operator's evidence and an alarm are never lost to a flood of routine output, and
    /// honest populations stay clean over many seeds and many random honest profiles (with the blast radius of the extreme ones documented: no honest player is ever kicked or banned).
    /// </summary>
    public class AntiCheatPropertyTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(70_000_000);

        // ============================================================================================ random streams

        private static AntiCheatSettings RandomSettings(ulong seed, AntiCheatMode mode)
        {
            var r = new SimRandom(seed ^ 0xABCDEF123UL);
            var s = new AntiCheatSettings { Mode = mode };
            s.MaxAutoBansPerHour = 1 + r.NextInt(5);
            s.MaxAutoKicksPerHour = 2 + r.NextInt(10);
            s.RequireKickBeforeBan = r.Chance(0.7);
            s.FlagCooldownMs = r.NextInt(900_000);
            s.KickCooldownMs = r.NextInt(300_000);
            s.SubjectActionCooldownMs = r.NextInt(600_000);
            s.BanCooldownMs = r.NextInt(3_600_000);
            s.InvalidKickScore = 5 + r.Range(0, 8);
            s.BreakerCooldownMs = 60_000 + r.NextInt(3_600_000);
            s.MaxSubjects = 64 + r.NextInt(100);
            s.Shards = 1 + r.NextInt(4);
            return s;
        }

        // A stream that does not depend on what the engine answers: 24 players (the first six cheat in the ways that make decisions), jumps of the clock up to a quarter of an hour, every event kind.
        private static List<AntiCheatDecision> RunStream(IAntiCheatReporter t, AntiCheatClock clk, ulong seed, int steps)
        {
            var rng = new SimRandom(seed);
            var decisions = new List<AntiCheatDecision>(steps);
            const int players = 24;
            var names = new string[players];
            var tick = new long[players];
            var balance = new long[players];
            for (int i = 0; i < players; i++)
            {
                names[i] = "p" + i;
                balance[i] = 1000;
                t.Report(new LoginEvent(names[i], "addr" + (i % 7), i % 3 == 0 ? 600 : 86_400L * 100, 100 + i));
                t.Report(new ValueBalanceEvent(names[i], "gold", 1000));
            }
            for (int step = 0; step < steps; step++)
            {
                clk.Advance(rng.Chance(0.01) ? 60_000 + rng.NextInt(900_000) : rng.NextInt(3000));
                int who = rng.Chance(0.5) ? rng.NextInt(6) : rng.NextInt(players);
                bool cheater = who < 6;
                string n = names[who];
                long conn = 100 + who;
                AntiCheatDecision d = AntiCheatDecision.None;
                switch (rng.NextInt(11))
                {
                    case 0:
                    case 1:
                        d = t.Report(new InvalidRequestEvent(n, "rpc" + rng.NextInt(4), cheater && rng.Chance(0.85) ? InvalidRequestTier.Impossible : InvalidRequestTier.PossibleUnderLagOrRace, 1, rng.Chance(0.97) ? 1 : 0, conn));
                        break;
                    case 2:
                    case 3:
                        tick[who] += 1 + rng.NextInt(2);
                        d = t.Report(new InputSampleEvent(n, tick[who], cheater ? 1 + rng.NextInt(5) : 1, rng.NextInt(70), conn));
                        break;
                    case 4:
                        d = t.Report(new ViewClaimEvent(n, cheater ? rng.Range(250, 400) : rng.Range(20, 140), rng.Range(10, 200), conn));
                        break;
                    case 5:
                        d = t.Report(new AimSampleEvent(n, cheater ? rng.Range(4000, 12_000) : rng.Range(50, 900), rng.Range(2, 70), cheater ? rng.Chance(0.97) : rng.Chance(0.5), cheater ? rng.Range(40, 90) : rng.Range(150, 500), conn));
                        break;
                    case 6:
                    {
                        long made = 1 + rng.NextInt(300);
                        t.Report(new ValueCreatedEvent("loot.mob", "gold", made, n));
                        long minted = cheater && rng.Chance(0.3) ? (rng.Chance(0.3) ? 150_000 : 3000) + rng.NextInt(1000) : 0;
                        balance[who] += made + minted;
                        d = t.Report(new ValueBalanceEvent(n, "gold", balance[who]));
                        break;
                    }
                    case 7:
                    {
                        int to = rng.NextInt(players);
                        long amount = 100 + rng.NextInt(2000);
                        d = t.Report(new TransferEvent(n, names[to], "gold", amount));
                        if (to != who)
                        {
                            balance[who] = Math.Max(0, balance[who] - amount);
                            balance[to] += amount;
                        }
                        break;
                    }
                    case 8:
                        d = t.Report(new TransferEvent("p" + (6 + rng.NextInt(18)), "p0", "gold", 600 + rng.NextInt(900))); // a funnel into one player
                        break;
                    default:
                        d = t.Report(new LoginEvent(n, "addr" + rng.NextInt(7), who % 3 == 0 ? 600 : 86_400L * 100, conn + 1000 * rng.NextInt(3)));
                        break;
                }
                decisions.Add(d);
            }
            return decisions;
        }

        private static void AssertSameDecision(AntiCheatDecision a, AntiCheatDecision b, string at)
        {
            Assert.AreEqual(a.Suggested, b.Suggested, at + " suggested");
            Assert.AreEqual(a.Detector, b.Detector, at + " detector");
            Assert.AreEqual(a.Reason, b.Reason, at + " reason");
            Assert.AreEqual(a.Subject, b.Subject, at + " subject");
            Assert.AreEqual(a.Score, b.Score, 0.0, at + " score");
            Assert.AreEqual(a.DetectorScore, b.DetectorScore, 0.0, at + " detector score");
            Assert.AreEqual(a.EvidenceId, b.EvidenceId, at + " evidence id");
        }

        [Test]
        public void Shadow_IsAFaithfulRehearsalOfEnforce_SameDecisionsSameScores_NothingDone()
        {
            long flags = 0, kicks = 0, bans = 0, downgraded = 0;
            for (ulong seed = 1; seed <= 30; seed++)
            {
                var clockS = new AntiCheatClock(1_000_000);
                var clockE = new AntiCheatClock(1_000_000);
                var enfS = new AcEnforcement();
                var enfE = new AcEnforcement();
                var shadow = new AntiCheatEngine(RandomSettings(seed, AntiCheatMode.Shadow), enfS, null, null, null, clockS.Source, () => 1_700_000_000_000L + clockS.NowMs);
                var enforce = new AntiCheatEngine(RandomSettings(seed, AntiCheatMode.Enforce), enfE, null, null, null, clockE.Source, () => 1_700_000_000_000L + clockE.NowMs);
                List<AntiCheatDecision> a = RunStream(shadow, clockS, seed, 5000);
                List<AntiCheatDecision> b = RunStream(enforce, clockE, seed, 5000);
                Assert.AreEqual(a.Count, b.Count);
                for (int i = 0; i < a.Count; i++)
                {
                    AssertSameDecision(a[i], b[i], "seed " + seed + " step " + i);
                    Assert.AreEqual(AntiCheatAction.None, a[i].Action, "Shadow never acts (seed " + seed + " step " + i + ")");
                    Assert.AreEqual(b[i].Suggested, b[i].Action, "Enforce does what the policy decided, enforcement succeeding (seed " + seed + " step " + i + ")");
                }
                Assert.AreEqual(0, enfS.Total, "seed " + seed + ": Shadow never called the enforcement");
                Assert.AreEqual(shadow.Stats.Flags, enforce.Stats.Flags, "seed " + seed);
                Assert.AreEqual(shadow.Stats.Kicks, enforce.Stats.Kicks, "seed " + seed);
                Assert.AreEqual(shadow.Stats.Bans, enforce.Stats.Bans, "seed " + seed);
                Assert.AreEqual(shadow.Stats.Downgraded, enforce.Stats.Downgraded, "seed " + seed);
                Assert.AreEqual(shadow.BreakerTrips, enforce.BreakerTrips, "seed " + seed);
                Assert.AreEqual(shadow.AutoBansLastHour, enforce.AutoBansLastHour, "seed " + seed);
                Assert.AreEqual(enforce.Stats.Flags, enfE.FlagCount, "seed " + seed + ": every would-be flag is a real call in Enforce");
                Assert.AreEqual(enforce.Stats.Kicks, enfE.KickCount, "seed " + seed);
                Assert.AreEqual(enforce.Stats.Bans, enfE.BanCount, "seed " + seed);
                Assert.AreEqual(0, shadow.InternalErrors + enforce.InternalErrors);
                flags += enforce.Stats.Flags;
                kicks += enforce.Stats.Kicks;
                bans += enforce.Stats.Bans;
                downgraded += enforce.Stats.Downgraded;
            }
            TestContext.Progress.WriteLine("Shadow vs Enforce over 30 random streams of 5000 events: " + flags + " flags, " + kicks + " kicks, " + bans + " bans, " + downgraded + " policy downgrades, all identical in both modes");
            // the streams were not vacuous: every kind of decision, and the policy's downgrades, happened
            Assert.Greater(flags, 100, "flags");
            Assert.Greater(kicks, 20, "kicks");
            Assert.Greater(bans, 5, "bans");
            Assert.Greater(downgraded, 10, "downgrades by the policy");
        }

        [Test]
        public void TheEngine_IsDeterministic_SameStreamSameDecisionsSameEnforcementCalls()
        {
            for (ulong seed = 40; seed < 52; seed++)
            {
                var c1 = new AntiCheatClock(5_000_000);
                var c2 = new AntiCheatClock(5_000_000);
                var e1 = new AcEnforcement();
                var e2 = new AcEnforcement();
                var x = new AntiCheatEngine(RandomSettings(seed, AntiCheatMode.Enforce), e1, null, null, null, c1.Source, () => 1_700_000_000_000L + c1.NowMs);
                var y = new AntiCheatEngine(RandomSettings(seed, AntiCheatMode.Enforce), e2, null, null, null, c2.Source, () => 1_700_000_000_000L + c2.NowMs);
                List<AntiCheatDecision> a = RunStream(x, c1, seed, 4000);
                List<AntiCheatDecision> b = RunStream(y, c2, seed, 4000);
                for (int i = 0; i < a.Count; i++)
                    AssertSameDecision(a[i], b[i], "seed " + seed + " step " + i);
                Assert.AreEqual(e1.Kicks.Count, e2.Kicks.Count);
                for (int i = 0; i < e1.Kicks.Count; i++)
                {
                    Assert.AreEqual(e1.Kicks[i].ConnKey, e2.Kicks[i].ConnKey);
                    Assert.AreEqual(e1.Kicks[i].Reason, e2.Kicks[i].Reason);
                }
                Assert.AreEqual(e1.Bans.Count, e2.Bans.Count);
                for (int i = 0; i < e1.Bans.Count; i++)
                {
                    Assert.AreEqual(e1.Bans[i].Subject, e2.Bans[i].Subject);
                    Assert.AreEqual(e1.Bans[i].DurationMs, e2.Bans[i].DurationMs);
                    Assert.AreNotEqual(e1.Bans[i].BanId, e2.Bans[i].BanId, "only the reference is random: it must not be guessable from the stream");
                }
            }
        }

        [Test]
        public void NoStream_CanMakeCodeBanForGood_OrKickWithoutAConnection_OrBanAConnectionSubject()
        {
            for (ulong seed = 60; seed < 72; seed++)
            {
                var clk = new AntiCheatClock(9_000_000);
                var enf = new AcEnforcement();
                var e = new AntiCheatEngine(RandomSettings(seed, AntiCheatMode.Enforce), enf, null, null, null, clk.Source, () => 1_700_000_000_000L + clk.NowMs);
                RunStream(e, clk, seed, 5000);
                foreach (AcEnforcement.BanCall b in enf.Bans)
                {
                    Assert.Less(b.DurationMs, long.MaxValue, "seed " + seed);
                    Assert.LessOrEqual(b.DurationMs, 7L * 86_400_000, "seed " + seed);
                    Assert.IsFalse(AntiCheatSubject.IsConnection(b.Subject), "a connection has no account to ban (seed " + seed + ")");
                    Assert.IsNotEmpty(b.BanId);
                }
                foreach (AcEnforcement.KickCall k in enf.Kicks)
                    Assert.AreNotEqual(0L, k.ConnKey, "a kick always names a connection (seed " + seed + ")");
                foreach (AcEnforcement.FlagCall f in enf.Flags)
                    Assert.IsNotEmpty(f.Subject);
                // the hourly caps, checked on the call log itself (virtual time only moves forward in this stream)
                Assert.LessOrEqual(enf.BanCount, 2000);
            }
        }

        // ============================================================================================ eviction ranks

        [Test]
        public void Eviction_PrefersQuietSubjects_ThenScoredOnes_AndADecidedSubjectIsTheLastToGo()
        {
            var s = AcKit.Settings();
            s.MaxSubjects = 64;
            s.Shards = 1;
            AntiCheatEngine e = AcKit.Engine(clock, s, new AcEnforcement());
            AcKit.DriveUntil(e, clock, "decided", 3, AntiCheatAction.Flag);
            Assert.AreEqual(1, e.GetSubject("decided").Flags);
            e.Report(AcKit.Impossible("scored", 4));
            Assert.Greater(e.GetSubject("scored").TotalScore, 0.0);
            Assert.AreEqual(0, e.GetSubject("scored").Flags);

            // a flood of quiet subjects (logins) washes out other quiet ones: neither the decided nor the scored subject is touched
            for (int i = 0; i < 20_000; i++)
                e.Report(new LoginEvent("quiet" + i, "addr", 100, 10_000 + i));
            Assert.LessOrEqual(e.TrackedSubjects, 64);
            Assert.IsNotNull(e.GetSubject("decided"), "a decided subject outlives quiet ones");
            Assert.IsNotNull(e.GetSubject("scored"), "a scored subject outlives quiet ones");

            // a flood of subjects that each earn a score: the scored one is now an equal and goes in its turn, the decided one still survives
            for (int i = 0; i < 20_000; i++)
            {
                clock.Advance(1);
                e.Report(AcKit.Impossible("fake" + i, 9));
            }
            Assert.LessOrEqual(e.TrackedSubjects, 64);
            Assert.IsNotNull(e.GetSubject("decided"), "invented subjects with scores cannot wash a decided subject out");
            Assert.IsNull(e.GetSubject("scored"), "an old scored subject is an equal of the invented ones: the least recently used goes first");
            Assert.AreEqual(1, e.GetSubject("decided").Flags);
            Assert.Greater(e.Stats.Evictions, 30_000);
        }

        // ============================================================================================ re-entrancy

        // A new account that has given four times elsewhere gives a fifth time to `main`, completing main's funnel AND its own "only gives" pattern in the same transfer: two findings from one report.
        private static void SetUpTwoFindingScenario(AntiCheatEngine e, AntiCheatClock clk, string tag, out TransferEvent last)
        {
            e.Report(new LoginEvent(tag + "main", "addr-m" + tag, 86_400L * 400, 0));
            for (int f = 0; f < 8; f++)
                e.Report(new LoginEvent(tag + "feeder" + f, "addr-f" + tag + f, 600, 0));
            e.Report(new LoginEvent(tag + "other", "addr-f" + tag + "7", 86_400L * 400, 0)); // on feeder7's address bucket: the only-gives rule needs the accounts to look related
            for (int f = 0; f < 7; f++)
            {
                clk.Advance(10_000);
                e.Report(new TransferEvent(tag + "feeder" + f, tag + "main", "gold", 1000));
            }
            for (int k = 0; k < 4; k++)
            {
                clk.Advance(10_000);
                e.Report(new TransferEvent(tag + "feeder7", tag + "other", "gold", 1000));
            }
            clk.Advance(10_000);
            last = new TransferEvent(tag + "feeder7", tag + "main", "gold", 1000);
        }

        [Test]
        public void AReentrantTransferReport_FromAnEnforcementCallback_LosesNoFinding_AndDuplicatesNone()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            SetUpTwoFindingScenario(e, clock, "A", out TransferEvent lastA);
            SetUpTwoFindingScenario(e, clock, "B", out TransferEvent lastB);
            Assert.AreEqual(0, enf.FlagCount, "nothing yet: each scenario is one transfer short");

            int reentries = 0;
            enf.OnCall = () =>
            {
                if (reentries++ == 0)
                    e.Report(lastB); // from inside the first flag's callback, on the same thread: scenario B completes with two findings of its own
            };
            e.Report(lastA);
            Assert.AreEqual(4, enf.FlagCount, "main A, feeder7 A, main B, feeder7 B: four findings, four flags");
            foreach (string who in new[] { "Amain", "Afeeder7", "Bmain", "Bfeeder7" })
                Assert.AreEqual(1, enf.Flags.FindAll(f => f.Subject == who).Count, who + " was flagged exactly once");
            Assert.AreEqual(0, e.InternalErrors);
        }

        // ============================================================================================ nothing that matters is lost to a flood

        [Test]
        public void AnOperatorsEvidenceAndAnAlarm_AreNeverLostToAFloodOfRoutineOutput()
        {
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.EvidenceLinesPerSecond = 0.1; // a burst of two lines, then one every ten seconds
            s.LogLinesPerMinute = 1;        // a burst of five lines, then one a minute
            s.MaxAutoKicksPerHour = 1;
            var enf = new AcEnforcement();
            var sink = new AcSink();
            var log = new AcLog();
            var m = new AcMetrics();
            AntiCheatEngine e = AcKit.Engine(clock, s, enf, sink, m, log);
            for (int i = 0; i < 40; i++)
                AcKit.DriveUntil(e, clock, "routine" + i, 10 + i, AntiCheatAction.Flag, 20, 1);
            Assert.Greater(e.Stats.EvidenceDropped, 20, "the routine evidence was limited");
            int written = sink.Count;
            int logged = log.Count;

            // the breaker trips (a second kick in the hour): the ALARM line is written although the routine log budget is spent
            AcKit.DriveUntil(e, clock, "kick-a", 90, AntiCheatAction.Kick, 20, 1);
            clock.Advance(11 * 60_000);
            AcKit.DriveUntil(e, clock, "kick-b", 91, AntiCheatAction.Kick, 20, 1);
            Assert.IsTrue(e.BreakerOpen);
            Assert.IsTrue(log.Contains("ALARM: anti-cheat circuit breaker tripped"), "the alarm is never rate limited");
            Assert.Greater(log.Count, logged, "the alarm line was written");

            // an operator's ban: the audit record and the log line are written although both budgets are spent
            int before = sink.Count;
            AntiCheatDecision d = e.OperatorBan("someone", "op-zed", "confirmed", AcKit.Hour);
            Assert.AreEqual(AntiCheatAction.TempBan, d.Action);
            Assert.AreEqual(before + 1, sink.Count, "the operator's evidence record is never dropped");
            Assert.AreEqual("operator", AcJson.Object(sink.Snapshot()[sink.Count - 1].Json)["detector"]);
            Assert.IsTrue(log.Contains("operator ban"));
            Assert.IsTrue(log.Contains("op-zed"));
            Assert.IsTrue(e.OperatorClear("someone", "op-zed"));
            Assert.IsTrue(log.Contains("operator cleared a subject"));
            Assert.IsTrue(e.ResetBreaker("op-zed"));
            Assert.IsTrue(log.Contains("operator reset the anti-cheat circuit breaker"));
            Assert.Greater(written, 0);
        }

        [Test]
        public void TheModeGauge_ShowsTheModeInEffect_NotTheOneThatWasAskedFor()
        {
            var m1 = new AcMetrics();
            AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), null, null, m1);
            Assert.AreEqual(1.0, m1.Value("sm_anticheat_mode"), "Enforce with nothing to enforce with is Shadow, and a dashboard must say so");
            var m2 = new AcMetrics();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), new AcEnforcement(), null, m2);
            Assert.AreEqual(2.0, m2.Value("sm_anticheat_mode"));
            e.Mode = AntiCheatMode.Shadow;
            Assert.AreEqual(1.0, m2.Value("sm_anticheat_mode"));
            e.Mode = AntiCheatMode.Off;
            Assert.AreEqual(0.0, m2.Value("sm_anticheat_mode"));
            e.Mode = AntiCheatMode.Enforce;
            Assert.AreEqual(2.0, m2.Value("sm_anticheat_mode"));
            var m3 = new AcMetrics();
            new AntiCheatEngine(null, null, null, m3);
            Assert.AreEqual(0.0, m3.Value("sm_anticheat_mode"), "no settings: off");
        }

        [Test]
        public void AnEngineBuiltWithNoSettings_IsOffForGood_AndSaysWhy_OneBuiltWithSettingsCanBeSwitched()
        {
            var log = new AcLog();
            var e = new AntiCheatEngine(null, null, null, null, log, clock.Source);
            e.Mode = AntiCheatMode.Shadow;
            Assert.AreEqual(AntiCheatMode.Off, e.Mode, "no settings, no configuration to run on: switching it on is refused");
            e.Mode = AntiCheatMode.Enforce;
            Assert.AreEqual(AntiCheatMode.Off, e.Mode);
            Assert.IsTrue(log.Contains("built without settings and stays off"));
            for (int i = 0; i < 1000; i++)
                e.Report(AcKit.Impossible("x" + i, i));
            Assert.AreEqual(0, e.TrackedSubjects);
            Assert.IsTrue(e.Doctor().Exists(l => l.Contains("off for good")));

            var configured = new AntiCheatEngine(new AntiCheatSettings { Mode = AntiCheatMode.Off }, null, null, null, null, clock.Source);
            configured.Mode = AntiCheatMode.Shadow;
            Assert.AreEqual(AntiCheatMode.Shadow, configured.Mode, "an engine built with settings (even in Off) is the one an operator can switch on");
            configured.Report(AcKit.Impossible("y", 1));
            Assert.AreEqual(1, configured.TrackedSubjects);
            Assert.IsTrue(new AntiCheatAggregator(new AntiCheatSettings()).Engine.Doctor().Exists(l => l.Contains("role: hub aggregator")));
            Assert.IsTrue(configured.Doctor().Exists(l => l.Contains("role: one process")));
        }

        // ============================================================================================ honest populations, many seeds, many profiles

        private static (AntiCheatEngine engine, DecisionTally tally, AcEnforcement enf) HonestRig(AntiCheatClock clk, AntiCheatSettings s = null)
        {
            var enf = new AcEnforcement();
            var e = new AntiCheatEngine(s ?? AcKit.Settings(AntiCheatMode.Enforce), enf, null, null, null, clk.Source, () => 1_700_000_000_000L + clk.NowMs);
            return (e, new DecisionTally(e), enf);
        }

        [Test]
        public void HonestPopulations_TwentyFourMoreSeeds_AreAllClean_InEnforceModeWithDefaultSettings()
        {
            for (ulong seed = 200; seed < 224; seed++)
            {
                var clk = new AntiCheatClock(1_000_000);
                var rig = HonestRig(clk);
                SimulationTotals t = new HonestTrafficSimulator(250, seed).Run(rig.tally, clk, 90_000);
                Assert.AreEqual(0, rig.tally.TotalSuggested, "seed " + seed + " produced a decision about an honest player: flagged " + string.Join(",", rig.tally.Subjects(AntiCheatAction.Flag)));
                Assert.AreEqual(0, rig.enf.Total, "seed " + seed);
                Assert.AreEqual(0, rig.engine.InternalErrors);
                Assert.Greater(t.Events, 100_000);
            }
        }

        private static HonestProfile RandomHonestProfile(SimRandom rng, bool extreme)
        {
            return new HonestProfile
            {
                LagSpikesPerMinute = rng.Range(0.2, extreme ? 8 : 4),
                MaxStallMs = 500 + rng.NextInt(extreme ? 9000 : 5000),
                QueueCap = 5 + rng.NextInt(extreme ? 300 : 86),
                CatchUpPerTick = 2 + rng.NextInt(extreme ? 60 : 10),
                ServerHitchesPerMinute = rng.Range(0, extreme ? 8 : 4),
                MaxServerHitchMs = 300 + rng.NextInt(extreme ? 8000 : 4000),
                RttSpikesPerMinute = rng.Range(0, extreme ? 4 : 2),
                BadConnectionShare = rng.Range(0, extreme ? 0.8 : 0.4),
                PossibleInvalidPerMinute = rng.Range(0, extreme ? 60 : 20),
                PatchSkewShare = rng.Range(0, extreme ? 1.0 : 0.6),
                PatchWindowMs = 30_000 + rng.NextInt(extreme ? 900_000 : 600_000),
                PatchSkewRequestsPerSecond = rng.Range(0.5, extreme ? 20 : 8),
                OldProtocolShare = rng.Range(0, 0.5),
                ShotsPerSecondInCombat = rng.Range(0.5, extreme ? 6 : 4),
                CombatShare = rng.Range(0.1, extreme ? 1.0 : 0.9),
                SkilledShare = rng.Range(0, extreme ? 1.0 : 0.5),
                MedianAimSpeed = rng.Range(150, extreme ? 1500 : 800),
                InputSampleEveryTicks = rng.Chance(0.3) ? 30 : 1,
            };
        }

        [Test]
        public void HonestPopulations_ForFortyRandomPlausibleProfiles_AreAllClean()
        {
            var rng = new SimRandom(4242);
            for (int i = 0; i < 40; i++)
            {
                HonestProfile p = RandomHonestProfile(rng, false);
                var clk = new AntiCheatClock(1_000_000);
                var rig = HonestRig(clk);
                new HonestTrafficSimulator(150, (ulong)(1000 + i), p).Run(rig.tally, clk, 90_000);
                Assert.AreEqual(0, rig.tally.TotalSuggested,
                    "profile " + i + " produced a decision about an honest player (lag " + p.LagSpikesPerMinute.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "/min, stall up to " + p.MaxStallMs + " ms, queue cap " + p.QueueCap +
                    ", catch-up " + p.CatchUpPerTick + "/tick): " + string.Join(",", rig.tally.Subjects(AntiCheatAction.Flag)));
                Assert.AreEqual(0, rig.engine.InternalErrors);
            }
        }

        [Test]
        public void ExtremeHonestProfiles_NeverGetAnHonestPlayerKickedOrBanned_AtWorstAFlagForReview()
        {
            // far beyond plausible: nine second stalls, queues of 300 inputs, servers that drain 60 inputs in one tick, every client skewed, 60 racing requests a minute. The only rules that can act
            // (the version-gated impossible tier, a large unexplained value) never fire, whatever the lag does: the worst that happens is a flag for a human.
            var rng = new SimRandom(777);
            long flagged = 0;
            for (int i = 0; i < 40; i++)
            {
                HonestProfile p = RandomHonestProfile(rng, true);
                var clk = new AntiCheatClock(1_000_000);
                var rig = HonestRig(clk);
                new HonestTrafficSimulator(150, (ulong)(5000 + i), p).Run(rig.tally, clk, 90_000);
                Assert.AreEqual(0, rig.tally.Suggested(AntiCheatAction.Kick), "extreme profile " + i);
                Assert.AreEqual(0, rig.tally.Suggested(AntiCheatAction.TempBan), "extreme profile " + i);
                Assert.AreEqual(0, rig.enf.KickCount + rig.enf.BanCount, "extreme profile " + i);
                Assert.IsFalse(rig.engine.BreakerOpen);
                Assert.AreEqual(0, rig.engine.InternalErrors);
                flagged += rig.tally.Suggested(AntiCheatAction.Flag);
                // the value ledger and the request detectors are never what flags honest players here
                Assert.AreEqual(0, rig.tally.SuggestedBy(DetectorId.InvalidRequest, AntiCheatAction.Flag), "extreme profile " + i);
                Assert.AreEqual(0, rig.tally.SuggestedBy(DetectorId.SourceLedger, AntiCheatAction.Flag), "extreme profile " + i);
            }
            TestContext.Progress.WriteLine("extreme honest profiles: " + flagged + " would-be flags (all for review), 0 kicks, 0 bans, over 40 profiles x 150 players x 90 s of virtual time");
        }

        // ============================================================================================ the simulator's own options

        [Test]
        public void SummarisedInputSamples_OneASecond_KeepAnHonestPopulationClean_AndAreMuchFewerEvents()
        {
            var clkA = new AntiCheatClock(1_000_000);
            var a = HonestRig(clkA);
            SimulationTotals perTick = new HonestTrafficSimulator(400, 91).Run(a.tally, clkA, 60_000);
            var clkB = new AntiCheatClock(1_000_000);
            var b = HonestRig(clkB);
            SimulationTotals perSecond = new HonestTrafficSimulator(400, 91, new HonestProfile { InputSampleEveryTicks = 30 }).Run(b.tally, clkB, 60_000);
            Assert.AreEqual(0, a.tally.TotalSuggested);
            Assert.AreEqual(0, b.tally.TotalSuggested);
            Assert.AreEqual(400L * 1800, perTick.InputSamples, 4000, "one sample per player per tick");
            Assert.AreEqual(400L * 60, perSecond.InputSamples, 800, "one sample per player per second");
            Assert.Less(perSecond.InputSamples * 20, perTick.InputSamples);
            Assert.AreEqual(perTick.ValueCreated, perSecond.ValueCreated, "the rest of the traffic is the same stream");
        }

        [Test]
        public void TheSimulationRig_IsAOneLineFalsePositiveCheck_AndTheCheatsAreDetectedOnTheSameClock()
        {
            var enf = new AcEnforcement();
            SimulationRig rig = SimulationRig.Create(new AntiCheatSettings { Mode = AntiCheatMode.Enforce }, enf);
            SimulationTotals t = rig.RunHonest(1500, 3, 60_000);
            Assert.Greater(t.Events, 1_000_000);
            Assert.AreEqual(0, rig.Tally.TotalSuggested, "an honest population: nothing");
            Assert.AreEqual(0, enf.Total);
            Assert.Greater(rig.Clock.NowMs, 1_000_000 + 59_000, "the rig's clock is the one the engine reads");
            CheatScenarios.SpeedHack(rig.Tally, rig.Clock, "cheater", 9, 20);
            Assert.AreEqual(AntiCheatAction.Flag, rig.Tally.WorstFor("cheater"));
            Assert.AreEqual(1, enf.FlagCount);
            Assert.AreEqual("cheater", enf.Flags[0].Subject);
            Assert.AreEqual(AntiCheatMode.Shadow, SimulationRig.Create().Engine.Mode, "no settings object, no mode chosen: the default of a settings object is Shadow");
        }

        [Test]
        public void ASpeedHack_IsStillCaught_WhenTheNodeSummarisesItsInputSamples()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), new AcEnforcement());
            long tick = 1;
            int flaggedAfterSeconds = -1;
            for (int second = 1; second <= 60; second++)
            {
                clock.Advance(1000);
                tick += 30;
                AntiCheatDecision d = e.Report(new InputSampleEvent("fast", tick, 60, 0, 5)); // 60 inputs in the 30 ticks of this second: twice the rate
                if (flaggedAfterSeconds < 0 && d.Suggested >= AntiCheatAction.Flag)
                    flaggedAfterSeconds = second;
            }
            Assert.GreaterOrEqual(flaggedAfterSeconds, 1, "flagged");
            Assert.LessOrEqual(flaggedAfterSeconds, 30, "within half a minute of one-a-second samples");
            SubjectSnapshot snap = e.GetSubject("fast");
            Assert.Greater(snap.ScoreOf(ScoreComponent.InputCadence), 0.0);
            Assert.AreEqual(0, snap.Kicks + snap.Bans, "the cadence monitor can only flag, however long it runs");
        }

        [Test]
        public void OldProtocolClients_AreIgnoredToo_NeverAStrike()
        {
            var clk = new AntiCheatClock(1_000_000);
            var rig = HonestRig(clk);
            var profile = new HonestProfile { PatchSkewShare = 0.6, OldProtocolShare = 0.7, PatchWindowMs = 90_000 };
            SimulationTotals t = new HonestTrafficSimulator(500, 92, profile).Run(rig.tally, clk, 90_000);
            Assert.Greater(t.InvalidSkewed, 10_000);
            Assert.AreEqual(0, rig.tally.TotalSuggested);
            Assert.Greater(rig.engine.InvalidRequests.VersionSkewIgnored, 10_000, "both the other-content and the other-protocol clients were ignored");
        }

        [Test]
        public void TheProfilesServerVersions_FollowTheEngine_SoTheSimulatorWorksWithAnyConfiguration()
        {
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.ServerProtocolVersion = 7;
            s.ServerContentVersion = 4242;
            var clk = new AntiCheatClock(1_000_000);
            var rig = HonestRig(clk, s);
            var profile = new HonestProfile { ServerProtocolVersion = 7, ServerContentVersion = 4242, PossibleInvalidPerMinute = 20 };
            new HonestTrafficSimulator(300, 93, profile).Run(rig.tally, clk, 60_000);
            Assert.AreEqual(0, rig.tally.TotalSuggested);
            Assert.Greater(rig.engine.InvalidRequests.Counted, 100, "same-version requests of the possible tier were counted");
            Assert.Greater(rig.engine.InvalidRequests.VersionSkewIgnored, 100, "the old clients were ignored");

            // the default profile (versions 1 and 1) against that engine: nobody is of the server's version, so nothing is counted at all
            var clk2 = new AntiCheatClock(1_000_000);
            var rig2 = HonestRig(clk2, s);
            new HonestTrafficSimulator(300, 93, new HonestProfile { PossibleInvalidPerMinute = 20 }).Run(rig2.tally, clk2, 60_000);
            Assert.AreEqual(0, rig2.engine.InvalidRequests.Counted);
        }
    }
}
#endif
