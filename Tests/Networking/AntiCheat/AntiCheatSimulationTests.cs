#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The false-positive discipline: thousands of simulated HONEST players (lag spikes, queued bursts, server hitches, version skew right after a patch, fast but legal play, economy, trades) must produce NO decision
    /// of any kind in Enforce mode with the default settings, while the modelled cheats are detected; and negative controls prove the result is not vacuous (hair-trigger settings DO flag the same honest traffic).
    /// The honest model is an assumption (see <see cref="HonestProfile"/>): a clean run is a regression test and a calibration aid, not proof against real players.
    /// </summary>
    public class AntiCheatSimulationTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(1_000_000);

        private sealed class Rig
        {
            public AntiCheatEngine Engine;
            public AcEnforcement Enforcement = new AcEnforcement();
            public AcSink Sink = new AcSink();
            public AcMetrics Metrics = new AcMetrics();
            public DecisionTally Tally;
        }

        private Rig Build(AntiCheatSettings s)
        {
            var r = new Rig();
            r.Engine = AcKit.Engine(clock, s, r.Enforcement, r.Sink, r.Metrics);
            r.Tally = new DecisionTally(r.Engine);
            return r;
        }

        private static void AssertClean(Rig r, SimulationTotals t, string what)
        {
            Assert.AreEqual(0, r.Tally.TotalSuggested, what + ": not one would-be flag, kick or ban for an honest population");
            Assert.AreEqual(0, r.Tally.Applied(AntiCheatAction.Flag) + r.Tally.Applied(AntiCheatAction.Kick) + r.Tally.Applied(AntiCheatAction.TempBan), what);
            Assert.AreEqual(0, r.Enforcement.Total, what + ": the enforcement was never called");
            Assert.IsFalse(r.Engine.BreakerOpen, what);
            Assert.AreEqual(0, r.Engine.InternalErrors, what);
            Assert.AreEqual(0, r.Engine.Stats.Ignored, what + ": the honest model produced no malformed event");
            Assert.AreEqual(0, r.Engine.Ledger.UntaggedCreations, what);
            Assert.AreEqual(0.0, r.Metrics.Sum("sm_anticheat_actions_total"), what + ": the shadow/enforce counters agree");
        }

        // ============================================================================================ honest populations

        [TestCase(1UL)]
        [TestCase(2UL)]
        [TestCase(3UL)]
        [TestCase(4UL)]
        [TestCase(5UL)]
        public void HonestPopulation_InEnforceMode_WithDefaultSettings_ProducesNoDecisionAtAll(ulong seed)
        {
            Rig r = Build(AcKit.Settings(AntiCheatMode.Enforce));
            var sim = new HonestTrafficSimulator(2000, seed);
            SimulationTotals t = sim.Run(r.Tally, clock, 90_000);
            // the run really contained the hard cases
            Assert.Greater(t.Events, 5_000_000);
            Assert.Greater(t.Stalls, 500, "client lag spikes (stall then queued burst)");
            Assert.Greater(t.InvalidSkewed, 50_000, "version skew right after a patch");
            Assert.Greater(t.InvalidPossible, 1000, "possible-under-lag invalid requests");
            Assert.Greater(t.ViewClaims, 100_000);
            Assert.Greater(t.AimSamples, 100_000);
            Assert.Greater(t.ValueCreated, 10_000);
            Assert.Greater(t.Transfers, 100);
            AssertClean(r, t, "seed " + seed);
            Assert.Greater(r.Engine.InvalidRequests.VersionSkewIgnored, 50_000);
            Assert.LessOrEqual(r.Engine.TrackedSubjects, 2000, "the ledger holds at most the logged-in population (each login registers its connection), bounded by MaxSubjects anyway");
        }

        [Test]
        public void HonestPopulation_InShadowMode_WouldDoNothing_EitherTheShadowCountersAreTheFalsePositiveEstimate()
        {
            Rig r = Build(AcKit.Settings(AntiCheatMode.Shadow));
            SimulationTotals t = new HonestTrafficSimulator(2000, 11).Run(r.Tally, clock, 90_000);
            AssertClean(r, t, "shadow");
            Assert.AreEqual(0.0, r.Metrics.Sum("sm_anticheat_actions_total", "mode=\"shadow\""));
            Assert.AreEqual(0, r.Sink.Count, "no evidence line was written for anybody");
        }

        [Test]
        public void HonestPopulation_ForTwentyMinutes_NoTailEventEverReachesADecision()
        {
            Rig r = Build(AcKit.Settings(AntiCheatMode.Enforce));
            var profile = new HonestProfile { PatchWindowMs = 600_000 };
            SimulationTotals t = new HonestTrafficSimulator(400, 21, profile).Run(r.Tally, clock, 20 * 60_000);
            Assert.Greater(t.Events, 10_000_000);
            Assert.Greater(t.ServerHitches, 5);
            AssertClean(r, t, "twenty minutes");
        }

        [Test]
        public void HonestPopulation_WithHarshButLegalLag_IsStillClean()
        {
            // twice the lag spikes, longer stalls, more hitches, more latency spikes: still honest
            var profile = new HonestProfile { LagSpikesPerMinute = 2.0, MaxStallMs = 4500, ServerHitchesPerMinute = 2.0, MaxServerHitchMs = 2500, RttSpikesPerMinute = 1.0, BadConnectionShare = 0.25 };
            Rig r = Build(AcKit.Settings(AntiCheatMode.Enforce));
            SimulationTotals t = new HonestTrafficSimulator(1500, 31, profile).Run(r.Tally, clock, 90_000);
            AssertClean(r, t, "harsh lag");
            Assert.GreaterOrEqual(t.ServerHitches, 1);
            Assert.Greater(t.Stalls, 2000);
        }

        [Test]
        public void HonestPopulation_IsTheSameUnderTurkishAndBrazilianCultures()
        {
            foreach (string culture in new[] { "tr-TR", "pt-BR" })
            {
                AcKit.WithCulture(culture, () =>
                {
                    clock = new AntiCheatClock(1_000_000);
                    Rig r = Build(AcKit.Settings(AntiCheatMode.Enforce));
                    SimulationTotals t = new HonestTrafficSimulator(500, 41).Run(r.Tally, clock, 60_000);
                    AssertClean(r, t, culture);
                    // and a cheat's evidence is valid JSON with invariant numbers in those cultures
                    CheatScenarios.SpeedHack(r.Tally, clock, "hacker-" + culture, 9, 30);
                    Assert.GreaterOrEqual(r.Sink.Count, 1, culture);
                    foreach (EvidenceRecord ev in r.Sink.Snapshot())
                        Assert.IsTrue(AcJson.TryParse(ev.Json, out _, out string err), culture + ": " + err);
                });
            }
        }

        [Test]
        public void TheSimulation_IsDeterministic_ForASeed()
        {
            SimulationTotals Run(ulong seed)
            {
                clock = new AntiCheatClock(1_000_000);
                Rig r = Build(AcKit.Settings(AntiCheatMode.Shadow));
                return new HonestTrafficSimulator(200, seed).Run(r.Tally, clock, 30_000);
            }
            SimulationTotals a = Run(7), b = Run(7), c = Run(8);
            Assert.AreEqual(a.Events, b.Events);
            Assert.AreEqual(a.ViewClaims, b.ViewClaims);
            Assert.AreEqual(a.ValueCreated, b.ValueCreated);
            Assert.AreEqual(a.Stalls, b.Stalls);
            Assert.AreNotEqual(a.ValueCreated, c.ValueCreated, "another seed is another population");
        }

        // ============================================================================================ cheats inside honest traffic

        // wraps the honest traffic and, tick by tick of the virtual clock, adds what the cheaters do
        private sealed class CheatInjector : IAntiCheatReporter
        {
            private readonly IAntiCheatReporter inner;
            private readonly AntiCheatClock clk;
            private long nextTickMs;
            private long tick = 1;
            private long shot;
            private long nextShotMs;
            public readonly List<string> Cheaters = new List<string> { "cheat-speed", "cheat-rewind", "cheat-aim", "cheat-fuzz" };
            private readonly SimRandom rng = new SimRandom(77);

            public CheatInjector(IAntiCheatReporter inner, AntiCheatClock clk)
            {
                this.inner = inner;
                this.clk = clk;
                nextTickMs = clk.NowMs;
                nextShotMs = clk.NowMs;
            }

            private void Inject()
            {
                long now = clk.NowMs;
                while (now >= nextTickMs)
                {
                    nextTickMs += 33;
                    inner.Report(new InputSampleEvent("cheat-speed", tick++, 2, 0, 9001)); // two inputs per tick
                }
                while (now >= nextShotMs)
                {
                    nextShotMs += 600;
                    shot++;
                    inner.Report(new ViewClaimEvent("cheat-rewind", 350, 40, 9002)); // always the maximum rewind
                    inner.Report(new AimSampleEvent("cheat-aim", rng.Range(6000, 14000), rng.Range(3, 70), rng.Chance(0.995), rng.Range(40, 80), 9003));
                    inner.Report(new InvalidRequestEvent("cheat-fuzz", "inventory.move", InvalidRequestTier.Impossible, 1, 1, 9004));
                }
            }

            public AntiCheatDecision Report(in InvalidRequestEvent e) { Inject(); return inner.Report(e); }
            public AntiCheatDecision Report(in InputSampleEvent e) { Inject(); return inner.Report(e); }
            public AntiCheatDecision Report(in ViewClaimEvent e) { Inject(); return inner.Report(e); }
            public AntiCheatDecision Report(in AimSampleEvent e) { Inject(); return inner.Report(e); }
            public AntiCheatDecision Report(in ValueCreatedEvent e) { Inject(); return inner.Report(e); }
            public AntiCheatDecision Report(in ValueBalanceEvent e) { Inject(); return inner.Report(e); }
            public AntiCheatDecision Report(in TransferEvent e) { Inject(); return inner.Report(e); }
            public AntiCheatDecision Report(in LoginEvent e) { Inject(); return inner.Report(e); }
        }

        [Test]
        public void TheModelledCheats_AreDetected_InsideHonestTraffic_AndNoHonestPlayerIsTouched()
        {
            Rig r = Build(AcKit.Settings(AntiCheatMode.Enforce));
            var injector = new CheatInjector(r.Tally, clock);
            var sim = new HonestTrafficSimulator(1000, 51);
            SimulationTotals t = sim.Run(injector, clock, 12 * 60_000);

            Assert.IsTrue(r.Tally.Subjects(AntiCheatAction.Flag).Contains("cheat-speed"), "speed-hack style input flooding");
            Assert.IsTrue(r.Tally.Subjects(AntiCheatAction.Flag).Contains("cheat-rewind"), "max-rewind claims");
            Assert.IsTrue(r.Tally.Subjects(AntiCheatAction.Flag).Contains("cheat-aim"), "aim snaps");
            Assert.GreaterOrEqual((int)r.Tally.WorstFor("cheat-fuzz"), (int)AntiCheatAction.Kick, "a client that keeps sending impossible requests");

            // report-only detectors never go beyond a flag, however long the cheat runs
            Assert.AreEqual(AntiCheatAction.Flag, r.Tally.WorstFor("cheat-speed"));
            Assert.AreEqual(AntiCheatAction.Flag, r.Tally.WorstFor("cheat-rewind"));
            Assert.AreEqual(AntiCheatAction.Flag, r.Tally.WorstFor("cheat-aim"));
            Assert.AreEqual(AntiCheatAction.TempBan, r.Tally.WorstFor("cheat-fuzz"), "persisting for 12 minutes: kick, then the temporary ban");

            // and nobody else
            var touched = r.Tally.Subjects(AntiCheatAction.Flag);
            foreach (string who in touched)
                Assert.IsTrue(injector.Cheaters.Contains(who), "an honest player was flagged: " + who);
            Assert.AreEqual(4, touched.Count);
            Assert.AreEqual(1, r.Enforcement.BanCount);
            Assert.AreEqual("cheat-fuzz", r.Enforcement.Bans[0].Subject);
            Assert.GreaterOrEqual(r.Enforcement.KickCount, 1);
            Assert.AreEqual(9004, r.Enforcement.Kicks[0].ConnKey);
            foreach (AcEnforcement.KickCall k in r.Enforcement.Kicks)
                Assert.AreEqual(9004, k.ConnKey, "only the fuzzer's connection was ever kicked");
            Assert.AreEqual(0, r.Engine.InternalErrors);
        }

        [Test]
        public void TheEconomyCheats_AreDetected_InsideAnHonestEconomy()
        {
            Rig r = Build(AcKit.Settings(AntiCheatMode.Enforce));
            var sim = new HonestTrafficSimulator(800, 61);
            sim.Run(r.Tally, clock, 60_000);
            long before = r.Tally.TotalSuggested;

            // a minter: logged in, income tagged, then a balance that rose by 400k from nowhere
            r.Tally.Report(new LoginEvent("minter", "addr-minter", 86_400L * 30, 7001));
            int at = CheatScenarios.CurrencyMinting(r.Tally, clock, "minter", "gold", 5_000, 400_000, 3);
            Assert.AreEqual(0, at, "caught at the first balance report after the minting");
            Assert.AreEqual(AntiCheatAction.Kick, r.Tally.WorstFor("minter") >= AntiCheatAction.Kick ? AntiCheatAction.Kick : r.Tally.WorstFor("minter"));
            Assert.GreaterOrEqual(r.Enforcement.Kicks.FindAll(k => k.ConnKey == 7001).Count, 1);

            // a mule funnel of twenty new accounts into one main, and a laundering chain
            int funnel = CheatScenarios.MuleFunnel(r.Tally, clock, "main-account", 20, 3, 4000);
            Assert.GreaterOrEqual(funnel, 8);
            Assert.AreEqual(AntiCheatAction.Flag, r.Tally.WorstFor("main-account"), "a human decides about economy cases");
            int chain = CheatScenarios.MuleChain(r.Tally, clock, "launder-", 6, 30_000);
            Assert.AreEqual(4, chain);

            // not one honest player was touched by any of it
            foreach (string who in r.Tally.Subjects(AntiCheatAction.Flag))
                Assert.IsTrue(who == "minter" || who == "main-account" || who.StartsWith("feeder-", StringComparison.Ordinal) || who.StartsWith("launder-", StringComparison.Ordinal), "an honest player was flagged: " + who);
            Assert.Greater(r.Tally.TotalSuggested, before);
        }

        // ============================================================================================ negative controls: the clean result is not vacuous

        [Test]
        public void NegativeControl_ACadenceMonitorWithNoAllowance_FlagsHonestLagSpikes()
        {
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.CadenceBurstAllowanceTicks = 0;
            s.CadenceDebtLimitTicks = 1;
            s.CadenceFlagScore = 1.0;
            Rig r = Build(s);
            new HonestTrafficSimulator(500, 71).Run(r.Tally, clock, 60_000);
            Assert.Greater(r.Tally.SuggestedBy(DetectorId.InputCadence, AntiCheatAction.Flag), 0, "without the credit a stall banks, honest queued bursts look like speed hacks");
        }

        [Test]
        public void NegativeControl_ATightViewClaimMargin_FlagsHonestPlayers()
        {
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.ViewClaimMarginMs = 15;
            s.ViewClaimSustainClaims = 1;
            s.ViewClaimAsymmetryFactor = 0;
            Rig r = Build(s);
            new HonestTrafficSimulator(500, 72).Run(r.Tally, clock, 60_000);
            Assert.Greater(r.Tally.SuggestedBy(DetectorId.ViewClaim, AntiCheatAction.Flag), 0);
        }

        [Test]
        public void NegativeControl_IfTheGlueReportsInterpolationInTheClaim_TheDesignsMarginFlagsHonestPlayers()
        {
            // the documented calibration risk: claim = RTT/2 + 66 (interpolation) + hold leaves the 100 ms margin without headroom on bad connections
            var profile = new HonestProfile { InterpolationMs = 66, BadConnectionShare = 0.4 };
            AntiCheatSettings designMargin = AcKit.Settings(AntiCheatMode.Shadow);
            designMargin.ViewClaimMarginMs = 100; // the design's original number: the default is wider now precisely because of this control
            designMargin.ViewClaimSustainClaims = 1;
            designMargin.ViewClaimAsymmetryFactor = 0;
            Rig r = Build(designMargin);
            new HonestTrafficSimulator(1500, 73, profile).Run(r.Tally, clock, 180_000);
            Assert.Greater(r.Tally.SuggestedBy(DetectorId.ViewClaim, AntiCheatAction.Flag), 0, "Shadow shows it at once: that is what Shadow is for");
            // and the fix is a calibrated margin (or the right definition), not the code
            var s2 = AcKit.Settings(AntiCheatMode.Shadow);
            s2.ViewClaimMarginMs = 160;
            clock = new AntiCheatClock(1_000_000);
            Rig r2 = Build(s2);
            new HonestTrafficSimulator(1500, 73, profile).Run(r2.Tally, clock, 180_000);
            Assert.AreEqual(0, r2.Tally.SuggestedBy(DetectorId.ViewClaim, AntiCheatAction.Flag));
        }

        [Test]
        public void NegativeControl_WithoutTheVersionRule_PatchSkewWouldBanHonestPlayers()
        {
            // the server believes content version 0: the old clients (which announce 0) are then 'the same version' and their impossible requests count
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.ServerContentVersion = 0;
            Rig r = Build(s);
            new HonestTrafficSimulator(500, 74).Run(r.Tally, clock, 90_000);
            Assert.Greater(r.Tally.Suggested(AntiCheatAction.Kick), 0, "the version check is what protects honest players after a patch");
        }

        [Test]
        public void NegativeControl_AMissingSourceTag_LooksLikeMinting_TheContractOnTheGlue()
        {
            // the glue forgets to report one creation path (the quest rewards)
            Rig r = Build(AcKit.Settings(AntiCheatMode.Shadow));
            var sim = new HonestTrafficSimulator(500, 75, new HonestProfile { QuestEverySeconds = 20 });
            sim.Run(new DropsQuestRewards(r.Tally), clock, 120_000);
            Assert.Greater(r.Tally.SuggestedBy(DetectorId.SourceLedger, AntiCheatAction.Flag), 0, "honest quest rewards appear out of nowhere");
        }

        private sealed class DropsQuestRewards : IAntiCheatReporter
        {
            private readonly IAntiCheatReporter inner;

            public DropsQuestRewards(IAntiCheatReporter inner)
            {
                this.inner = inner;
            }

            public AntiCheatDecision Report(in InvalidRequestEvent e) => inner.Report(e);
            public AntiCheatDecision Report(in InputSampleEvent e) => inner.Report(e);
            public AntiCheatDecision Report(in ViewClaimEvent e) => inner.Report(e);
            public AntiCheatDecision Report(in AimSampleEvent e) => inner.Report(e);
            public AntiCheatDecision Report(in ValueCreatedEvent e) => e.Source == "quest.reward" ? AntiCheatDecision.None : inner.Report(e);
            public AntiCheatDecision Report(in ValueBalanceEvent e) => inner.Report(e);
            public AntiCheatDecision Report(in TransferEvent e) => inner.Report(e);
            public AntiCheatDecision Report(in LoginEvent e) => inner.Report(e);
        }

        [Test]
        public void NegativeControl_AHairTriggerFunnelThreshold_FlagsHonestGuildDonations()
        {
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.MuleFunnelSources = 2;
            s.MuleFunnelMinUnits = 0.01;
            s.MuleFunnelRelatedShare = 0; // and no protection from the accounts having to look related
            Rig r = Build(s);
            var profile = new HonestProfile { LeadersPer100 = 20, DonorsPerLeader = 6, GiftEverySeconds = 20 };
            new HonestTrafficSimulator(500, 76, profile).Run(r.Tally, clock, 120_000);
            Assert.Greater(r.Tally.SuggestedBy(DetectorId.MuleGraph, AntiCheatAction.Flag), 0);
        }
    }
}
#endif
