#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The policy: cooldowns, "kick before ban", the circuit breaker, operator actions, and the rule that code never bans for good.</summary>
    public class AntiCheatPolicyTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(30_000_000);

        // brings a subject to a real kick and then, after the subject cooldown (10 minutes), a real ban: the cheater is back at once and carries on
        private void KickThenBan(AntiCheatEngine e, string who, long conn)
        {
            AcKit.DriveUntil(e, clock, who, conn, AntiCheatAction.Kick, 60, 5_000);
            AcKit.DriveUntil(e, clock, who, conn + 1000, AntiCheatAction.TempBan, 200, 5_000);
        }

        // ============================================================================================ cooldowns

        [Test]
        public void AFlag_IsRaisedOncePerCooldown_NotOncePerEvent()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            AcKit.DriveUntil(e, clock, "f", 1, AntiCheatAction.Flag);
            Assert.AreEqual(1, enf.FlagCount);
            // sparse abuse that keeps the score between the flag and the kick threshold: no second flag inside the cooldown
            for (int i = 0; i < 40; i++)
            {
                clock.Advance(15_000); // 10 minutes in total
                e.Report(AcKit.Impossible("f", 1));
            }
            Assert.AreEqual(1, enf.FlagCount, "inside the 15 minute cooldown");
        }

        [Test]
        public void AKick_HasItsOwnCooldown_AndSoDoesTheSubject()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            AcKit.DriveUntil(e, clock, "k", 1, AntiCheatAction.Kick, 400, 3_000);
            Assert.AreEqual(1, enf.KickCount);
            // the abuse goes on for eight more minutes (inside the 10 minute subject cooldown): no second automatic action
            for (int i = 0; i < 160; i++)
            {
                clock.Advance(3_000);
                e.Report(AcKit.Impossible("k", 1));
            }
            Assert.AreEqual(1, enf.KickCount);
            Assert.AreEqual(0, enf.BanCount);
            // after the cooldown, abuse that is still going on gets the next step
            clock.Advance(4 * 60_000);
            for (int i = 0; i < 40; i++)
            {
                clock.Advance(3_000);
                e.Report(AcKit.Impossible("k", 2));
            }
            Assert.GreaterOrEqual(enf.KickCount + enf.BanCount, 2);
        }

        [Test]
        public void TwoComponentsAboutOneSubject_CannotKickAndBanWithinTheSubjectCooldown()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.RequireKickBeforeBan = false;
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            e.Report(new LoginEvent("two", "a", 9999, 5));
            e.Report(new ValueBalanceEvent("two", "gold", 0));
            clock.Advance(10_000);
            AntiCheatDecision d = e.Report(new ValueBalanceEvent("two", "gold", 1_000_000)); // large unexplained: kick
            Assert.AreEqual(AntiCheatAction.Kick, d.Action);
            clock.Advance(10_000); // 10 seconds later, inside the 60 second subject cooldown
            d = e.Report(new ValueBalanceEvent("two", "gold", 2_000_000));
            Assert.AreEqual(AntiCheatAction.None, d.Suggested, "the subject was dealt with a moment ago");
            Assert.AreEqual(1, enf.KickCount);
            Assert.AreEqual(0, enf.BanCount);
        }

        // ============================================================================================ the circuit breaker

        [Test]
        public void TheCap_OnAutomaticBans_TripsTheBreaker_AndFurtherBansBecomeFlagsWithAnAlarm()
        {
            var enf = new AcEnforcement();
            var m = new AcMetrics();
            var log = new AcLog();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf, null, m, log);
            for (int i = 0; i < 3; i++)
                KickThenBan(e, "bad" + i, 100 + i * 10);
            Assert.AreEqual(3, enf.BanCount, "three automatic bans are allowed per hour");
            Assert.IsFalse(e.BreakerOpen);

            KickThenBan(e, "bad3", 500);
            Assert.AreEqual(3, enf.BanCount, "the fourth ban never happens");
            Assert.IsTrue(e.BreakerOpen, "it tripped the circuit breaker");
            Assert.AreEqual(1.0, m.Value("sm_anticheat_breaker_trips_total"));
            Assert.AreEqual(1.0, m.Value("sm_anticheat_breaker_open"));
            Assert.Greater(m.Sum("sm_anticheat_downgraded_total", "reason=\"breaker\""), 0);
            Assert.IsTrue(log.Contains("ALARM"), "an alarm, not a silent downgrade");
            Assert.IsTrue(log.Levels.Contains(GameNet.Diagnostics.LogLevel.Security));
            Assert.AreEqual(1, e.BreakerTrips);

            // while the BAN cap is tripped, a kick on ordinary evidence (a score just over the kick threshold) is only a flag
            int kicksBefore = enf.KickCount;
            long downgradedBefore = e.Stats.Downgraded;
            AcKit.DriveUntil(e, clock, "fresh", 900, AntiCheatAction.Kick, 5, 5_000);
            Assert.AreEqual(kicksBefore, enf.KickCount, "the breaker holds");
            Assert.Greater(e.Stats.Downgraded, downgradedBefore, "the kick the rules wanted became a flag");
            Assert.AreEqual(1, enf.Flags.FindAll(f => f.Subject == "fresh").Count, "and the flag is still a human's work item");
            // ... but a cheater whose evidence is far above the threshold (STRONG: a score at least 1.2 times the kick threshold) is still kicked: the breaker must not be a lever that switches the whole defence off
            AcKit.DriveUntil(e, clock, "persistent", 901, AntiCheatAction.Kick, 60, 5_000);
            Assert.AreEqual(kicksBefore + 1, enf.KickCount, "strong evidence still kicks");
        }

        [Test]
        public void TheBreaker_ClosesAfterItsCooldown_AndAnOperatorCanResetIt()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxAutoBansPerHour = 1;
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            KickThenBan(e, "a", 10);
            KickThenBan(e, "b", 20);
            Assert.IsTrue(e.BreakerOpen);
            Assert.AreEqual(1, enf.BanCount);
            Assert.IsFalse(e.ResetBreaker(null));
            Assert.IsFalse(e.ResetBreaker("  "));
            Assert.IsTrue(e.ResetBreaker("op-bob"));
            Assert.IsFalse(e.BreakerOpen);
            KickThenBan(e, "c", 30);
            Assert.AreEqual(2, enf.BanCount, "after a reset the next ban is allowed");

            // and without an operator: it closes by itself after its cooldown, and the hour's ban window has emptied
            KickThenBan(e, "d", 40);
            Assert.IsTrue(e.BreakerOpen);
            clock.Advance(s.BreakerCooldownMs + 60_000);
            Assert.IsFalse(e.BreakerOpen);
            KickThenBan(e, "e", 50);
            Assert.AreEqual(3, enf.BanCount);
        }

        [Test]
        public void TheCap_OnAutomaticKicks_TripsTheSameBreaker()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxAutoKicksPerHour = 3;
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            for (int i = 0; i < 6; i++)
                AcKit.DriveUntil(e, clock, "k" + i, 10 + i, AntiCheatAction.Kick, 60, 5_000);
            Assert.AreEqual(3, enf.KickCount);
            Assert.IsTrue(e.BreakerOpen);
        }

        [Test]
        public void ACapOfZero_SwitchesAutomaticBansOff_AKickIsTheMostItDoes_WithoutTrippingAnything()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxAutoBansPerHour = 0;
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            KickThenBan(e, "x", 7);
            Assert.AreEqual(0, enf.BanCount);
            Assert.GreaterOrEqual(enf.KickCount, 1);
            Assert.IsFalse(e.BreakerOpen);
        }

        [Test]
        public void ShadowSimulatesTheBreaker_SoTheFalsePositiveEstimateIsHonest()
        {
            var m = new AcMetrics();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Shadow), new AcEnforcement(), null, m);
            for (int i = 0; i < 6; i++)
                KickThenBan(e, "s" + i, 10 + i * 10);
            Assert.AreEqual(3.0, m.Sum("sm_anticheat_actions_total", "action=\"temp_ban\"", "mode=\"shadow\""), "three would-be bans, then the breaker");
            Assert.IsTrue(e.BreakerOpen);
        }

        // ============================================================================================ never a permanent ban from code

        [Test]
        public void CodeNeverBansForGood_EveryAutomaticBanIsTheConfiguredDuration_AtMostSevenDays()
        {
            foreach (long configured in new long[] { 86_400_000L, long.MaxValue, 100L * 86_400_000L, -5, 0 })
            {
                var enf = new AcEnforcement();
                var s = AcKit.Settings(AntiCheatMode.Enforce);
                s.TempBanDurationMs = configured;
                s.MaxAutoBansPerHour = 100;
                s.MaxAutoKicksPerHour = 100;
                AntiCheatEngine e = AcKit.Engine(clock, s, enf);
                for (int i = 0; i < 5; i++)
                    KickThenBan(e, "p" + i, 10 + i * 10);
                Assert.Greater(enf.BanCount, 0, "configured " + configured);
                foreach (AcEnforcement.BanCall b in enf.Bans)
                {
                    Assert.Less(b.DurationMs, long.MaxValue, "never 'permanent' from code (configured " + configured + ")");
                    Assert.LessOrEqual(b.DurationMs, 7L * 86_400_000, "configured " + configured);
                    Assert.GreaterOrEqual(b.DurationMs, 60_000, "configured " + configured);
                }
                clock.Advance(AcKit.Hour * 3);
            }
        }

        [Test]
        public void AFlagOnlyOrKickOnlyDeployment_CanBeConfigured()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxAutomaticAction = AntiCheatAction.Kick;
            s.MaxAutoKicksPerHour = 100;
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            KickThenBan(e, "kick-only", 3);
            Assert.AreEqual(0, enf.BanCount);
            Assert.GreaterOrEqual(enf.KickCount, 1);
        }

        // ============================================================================================ the operator

        [Test]
        public void OperatorBan_NeedsAnOperatorId_AndAnEnforcement()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(), enf);
            foreach (string bad in new[] { null, "", "   ", new string('o', 65), "op" + (char)10 + "x", "op" + (char)27 })
                Assert.IsTrue(e.OperatorBan("victim", bad, "why", 3600_000).IsNone, "operator id [" + bad + "]");
            Assert.IsTrue(e.OperatorBan(null, "op-1", "why", 3600_000).IsNone);
            Assert.IsTrue(e.OperatorBan("", "op-1", "why", 3600_000).IsNone);
            Assert.AreEqual(0, enf.Total);
            Assert.IsTrue(new AntiCheatEngine(AcKit.Settings()).OperatorBan("victim", "op-1", "why", 1000).IsNone, "no enforcement: nothing to carry it out");

            AntiCheatDecision d = e.OperatorBan("victim", "op-1", "confirmed duplication", 3 * AcKit.Hour);
            Assert.AreEqual(AntiCheatAction.TempBan, d.Action);
            Assert.AreEqual(DetectorId.Operator, d.Detector);
            Assert.IsFalse(d.Permanent);
            Assert.AreEqual("victim", d.Subject);
            Assert.AreEqual(1, enf.BanCount);
            Assert.AreEqual(3 * AcKit.Hour, enf.Bans[0].DurationMs);
            Assert.AreEqual("ac:OP", enf.Bans[0].Reason);
            StringAssert.IsMatch("^[0-9A-F]{8}$", enf.Bans[0].BanId);
        }

        [Test]
        public void OnlyAnOperator_CanBanForGood_AndItIsLoggedAndInTheEvidence()
        {
            var enf = new AcEnforcement();
            var sink = new AcSink();
            var log = new AcLog();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Off), enf, sink, null, log);
            Assert.IsTrue(e.OperatorPermanentBan("who", null, "x").IsNone, "no operator id, no permanent ban");
            AntiCheatDecision d = e.OperatorPermanentBan("who", "op-carol", "RMT ring, ticket 4411");
            Assert.IsTrue(d.Permanent);
            Assert.AreEqual(AntiCheatMode.Off, e.Mode, "an explicit operator command works in every mode");
            Assert.AreEqual(long.MaxValue, enf.Bans[0].DurationMs);
            Assert.AreEqual(1, sink.Count);
            Dictionary<string, object> o = AcJson.Object(sink.Snapshot()[0].Json);
            Assert.AreEqual("operator", o["detector"]);
            StringAssert.Contains("operator=op-carol", (string)o["detail"]);
            StringAssert.Contains("permanent", (string)o["detail"]);
            Assert.AreEqual(enf.Bans[0].BanId, o["ban_id"]);
            Assert.IsTrue(log.Contains("operator ban"));
            Assert.IsTrue(log.Contains("op-carol"));
        }

        [Test]
        public void OperatorBans_AreNotCountedByTheAutomaticCaps_AndTheBreakerDoesNotStopThem()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxAutoBansPerHour = 1;
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            for (int i = 0; i < 10; i++)
                Assert.AreEqual(AntiCheatAction.TempBan, e.OperatorBan("o" + i, "op-1", "r", AcKit.Hour).Action);
            Assert.AreEqual(10, enf.BanCount);
            Assert.AreEqual(0, e.AutoBansLastHour);
            KickThenBan(e, "auto", 5);
            Assert.AreEqual(11, enf.BanCount, "the automatic cap was untouched");
            KickThenBan(e, "auto2", 6);
            Assert.IsTrue(e.BreakerOpen);
            Assert.AreEqual(AntiCheatAction.TempBan, e.OperatorBan("still-works", "op-1", "r", AcKit.Hour).Action, "an open breaker does not stop a human");
        }

        [Test]
        public void ADurationBelowOne_IsRaisedToOne_AnEnforcementFailureIsReported()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(), enf);
            e.OperatorBan("a", "op", "r", -50);
            Assert.AreEqual(1, enf.Bans[0].DurationMs);
            enf.Throw = true;
            AntiCheatDecision d = e.OperatorBan("b", "op", "r", 1000);
            Assert.IsTrue(d.EnforcementFailed);
        }
    }
}
#endif
