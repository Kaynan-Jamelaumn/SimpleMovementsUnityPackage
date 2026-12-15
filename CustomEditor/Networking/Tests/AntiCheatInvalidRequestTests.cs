#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The InvalidRequest detector and its two tiers, version skew, and the ladder from flag to kick to temporary ban it feeds.</summary>
    public class AntiCheatInvalidRequestTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(10_000_000);

        // ============================================================================================ the detector itself

        [Test]
        public void ImpossibleTier_IsWeightTwo_PossibleTier_IsWeightPointOne()
        {
            var d = new InvalidRequestDetector(new AntiCheatSettings());
            Assert.IsTrue(d.Observe(AcKit.Impossible("a"), out Finding f));
            Assert.AreEqual(2.0, f.Weight);
            Assert.AreEqual(ScoreComponent.InvalidImpossible, f.Component);
            Assert.AreEqual(AntiCheatReasons.ImpossibleRequest, f.Reason);
            Assert.IsTrue(d.Observe(AcKit.Possible("a"), out f));
            Assert.AreEqual(0.1, f.Weight);
            Assert.AreEqual(ScoreComponent.InvalidPossible, f.Component);
        }

        [Test]
        public void VersionMismatch_IsNeverAStrike_InEitherTier()
        {
            var s = new AntiCheatSettings { ServerProtocolVersion = 7, ServerContentVersion = 1234 };
            var d = new InvalidRequestDetector(s);
            // a client of another version is never a STRIKE: it yields only the evidence-only finding of the lag-tolerant tier (reason version_skew, which the engine caps below any flag)
            foreach (InvalidRequestTier tier in new[] { InvalidRequestTier.Impossible, InvalidRequestTier.PossibleUnderLagOrRace })
            {
                foreach (InvalidRequestEvent skewed in new[]
                {
                    new InvalidRequestEvent("a", "x", tier, 6, 1234), new InvalidRequestEvent("a", "x", tier, 7, 1233), new InvalidRequestEvent("a", "x", tier, 8, 1234), new InvalidRequestEvent("a", "x", tier, 0, 0),
                })
                {
                    Assert.IsTrue(d.Observe(skewed, out Finding f), "skew is evidence");
                    Assert.AreEqual(AntiCheatReasons.VersionSkew, f.Reason);
                    Assert.AreEqual(ScoreComponent.InvalidPossible, f.Component, "the component that can never act");
                    Assert.AreEqual(s.PossibleWeight, f.Weight, 1e-9);
                }
            }
            Assert.AreEqual(8, d.VersionSkewIgnored);
            Assert.AreEqual(0, d.Counted);
            Assert.IsTrue(d.Observe(new InvalidRequestEvent("a", "x", InvalidRequestTier.Impossible, 7, 1234), out Finding same) && same.Reason == AntiCheatReasons.ImpossibleRequest, "the same version counts");
            // what is impossible whatever the version (NaN, a failed MAC) counts even when the client announces another version: the announced version is a field the attacker writes
            Assert.IsTrue(d.Observe(new InvalidRequestEvent("a", "x", InvalidRequestTier.Impossible, 1, 1, 0, true), out Finding independent) && independent.Reason == AntiCheatReasons.ImpossibleRequest);
        }

        [Test]
        public void MalformedEvents_AreIgnored_NotThrown()
        {
            var d = new InvalidRequestDetector(new AntiCheatSettings());
            Assert.IsFalse(d.Observe(new InvalidRequestEvent(null, "x", InvalidRequestTier.Impossible, 1, 1), out _));
            Assert.IsFalse(d.Observe(new InvalidRequestEvent("", "x", InvalidRequestTier.Impossible, 1, 1), out _));
            Assert.AreEqual(2, d.Ignored);
            Assert.IsTrue(d.Observe(new InvalidRequestEvent("a", null, InvalidRequestTier.Impossible, 1, 1), out Finding f), "a missing rpc id is not a reason to drop evidence");
            Assert.AreEqual("", f.Key);
            Assert.IsTrue(d.Observe(new InvalidRequestEvent("a", new string('x', 100_000), InvalidRequestTier.Impossible, 1, 1), out f));
            Assert.AreEqual("(long)", f.Key, "a hostile rpc id is replaced, not stored");
        }

        // ============================================================================================ through the engine (Shadow)

        [Test]
        public void Shadow_TwoImpossibleRequests_WouldFlag_ButNeverAct()
        {
            var enf = new AcEnforcement();
            var sink = new AcSink();
            var m = new AcMetrics();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(), enf, sink, m);
            Assert.AreEqual(AntiCheatMode.Shadow, e.Mode);
            AntiCheatDecision d1 = e.Report(AcKit.Impossible("acct-1"));
            Assert.AreEqual(AntiCheatAction.None, d1.Suggested, "2 points: nothing yet");
            Assert.AreEqual(2.0, d1.Score, 1e-9);
            clock.Advance(1000);
            AntiCheatDecision d2 = e.Report(AcKit.Impossible("acct-1"));
            Assert.AreEqual(AntiCheatAction.Flag, d2.Suggested);
            Assert.AreEqual(AntiCheatAction.None, d2.Action, "Shadow never acts");
            Assert.AreEqual(DetectorId.InvalidRequest, d2.Detector);
            Assert.Greater(d2.EvidenceId, 0);
            Assert.AreEqual(0, enf.Total, "not one call to the enforcement in Shadow");
            Assert.AreEqual(1, sink.Count, "but the evidence is recorded");
            Assert.AreEqual(1.0, m.Sum("sm_anticheat_actions_total", "detector=\"invalid_request\"", "action=\"flag\"", "mode=\"shadow\""));
            Assert.AreEqual(0.0, m.Sum("sm_anticheat_actions_total", "mode=\"enforce\""));
        }

        [Test]
        public void PossibleTier_CanNeverFlagAlone_NoMatterHowManyHappen()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            double last = 0;
            for (int i = 0; i < 20_000; i++)
            {
                clock.Advance(10);
                AntiCheatDecision d = e.Report(AcKit.Possible("laggy"));
                Assert.AreEqual(AntiCheatAction.None, d.Suggested, "event " + i);
                last = d.Score;
            }
            Assert.LessOrEqual(last, e.Settings.PossibleScoreCap + 1e-9, "its score is capped");
            Assert.Less(e.Settings.PossibleScoreCap, e.Settings.InvalidFlagScore);
            Assert.AreEqual(0, enf.Total);
        }

        [Test]
        public void PossibleTier_AddsColourToTheEvidence_ButTheImpossibleTierDecidesAlone()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings());
            for (int i = 0; i < 50; i++)
                e.Report(AcKit.Possible("p"));
            SubjectSnapshot snap = e.GetSubject("p");
            Assert.AreEqual(e.Settings.PossibleScoreCap, snap.ScoreOf(ScoreComponent.InvalidPossible), 1e-9);
            Assert.AreEqual(0, snap.ScoreOf(ScoreComponent.InvalidImpossible));
            e.Report(AcKit.Impossible("p"));
            AntiCheatDecision d = e.Report(AcKit.Impossible("p"));
            Assert.AreEqual(AntiCheatAction.Flag, d.Suggested, "two impossible requests flag no matter how much lag noise surrounds them");
            Assert.AreEqual(4.0, d.DetectorScore, 1e-9, "the decision is made on the impossible component only");
        }

        [Test]
        public void VersionSkewStorm_NeverCreatesStateOrDecisions_AndIsCounted()
        {
            var enf = new AcEnforcement();
            var m = new AcMetrics();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf, null, m);
            for (int i = 0; i < 100_000; i++)
            {
                clock.Advance(5);
                AntiCheatDecision d = e.Report(new InvalidRequestEvent("old-client-" + (i % 50), "craft.start", InvalidRequestTier.Impossible, 1, 999, 5));
                Assert.IsTrue(d.IsNone);
            }
            Assert.AreEqual(50, e.TrackedSubjects, "skew leaves evidence (a score an operator can read) for the subjects that sent it, and never more state than one record each");
            SubjectSnapshot snap = e.GetSubject("old-client-7");
            Assert.Greater(snap.TotalScore, 0, "the announced version is a field the attacker writes: it must not make requests free");
            Assert.Less(snap.TotalScore, e.Settings.InvalidFlagScore, "and a patch day must never flag anybody");
            Assert.AreEqual(0, enf.Total);
            Assert.AreEqual(100_000, m.Value("sm_anticheat_version_skew_total"));
            Assert.AreEqual(100_000, e.InvalidRequests.VersionSkewIgnored);
        }

        // ============================================================================================ Enforce: the ladder

        [Test]
        public void Enforce_Ladder_Flag_Then_Kick_Then_TempBan_AfterAKick()
        {
            var enf = new AcEnforcement();
            var sink = new AcSink();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf, sink);

            AntiCheatDecision d = AcKit.DriveUntil(e, clock, "cheater", 42, AntiCheatAction.Flag);
            Assert.AreEqual(AntiCheatAction.Flag, d.Action);
            Assert.AreEqual(1, enf.FlagCount);
            Assert.AreEqual("cheater", enf.Flags[0].Subject);

            d = AcKit.DriveUntil(e, clock, "cheater", 42, AntiCheatAction.Kick);
            Assert.AreEqual(AntiCheatAction.Kick, d.Action);
            Assert.AreEqual(1, enf.KickCount);
            Assert.AreEqual(42, enf.Kicks[0].ConnKey, "the kick names the connection the reports came from");
            Assert.AreEqual(0, enf.BanCount, "a ban needs an earlier kick AND more abuse");

            // the cheater reconnects (the score is remembered) and carries on: no ban within the subject cooldown of the kick
            clock.Advance(5 * 60_000);
            d = AcKit.DriveUntil(e, clock, "cheater", 43, AntiCheatAction.TempBan, maxEvents: 40, gapMs: 5_000);
            Assert.AreEqual(0, enf.BanCount, "a kicked cheater who comes straight back is not banned within the same few minutes");
            clock.Advance(6 * 60_000);
            d = AcKit.DriveUntil(e, clock, "cheater", 43, AntiCheatAction.TempBan, maxEvents: 400, gapMs: 5_000);
            Assert.AreEqual(AntiCheatAction.TempBan, d.Action, "abuse that continues after the kick earns the ban");
            Assert.AreEqual(1, enf.BanCount);
            AcEnforcement.BanCall ban = enf.Bans[0];
            Assert.AreEqual("cheater", ban.Subject);
            Assert.AreEqual(24 * 3600 * 1000L, ban.DurationMs, "24 hours, never permanent from code");
            Assert.AreEqual(8, ban.BanId.Length);
            StringAssert.IsMatch("^[0-9A-F]{8}$", ban.BanId);
            StringAssert.StartsWith("ac:", ban.Reason);
            StringAssert.DoesNotContain("impossible", ban.Reason, "the code must not hand a cheater the detector's wording");
            Assert.IsTrue(sink.Snapshot().Exists(r => r.BanId == ban.BanId), "the evidence carries the ban reference an operator will be asked about");
        }

        [Test]
        public void Enforce_ABurstOf1000Requests_CannotJumpToABan()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            for (int i = 0; i < 1000; i++)
            {
                clock.Advance(1);
                e.Report(AcKit.Impossible("looping-client", 9));
            }
            Assert.AreEqual(0, enf.BanCount, "a client bug that loops must cost a kick, never an account");
            Assert.LessOrEqual(enf.KickCount, 1);
            SubjectSnapshot s = e.GetSubject("looping-client");
            Assert.LessOrEqual(s.ScoreOf(ScoreComponent.InvalidImpossible), e.Settings.InvalidMaxPointsPerMinute + 1e-6, "a minute accrues at most the per-minute cap");
        }

        [Test]
        public void Enforce_ConnectionSubjects_AreKicked_NeverBanned()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            string conn = AntiCheatSubject.ForConnection(77);
            for (int i = 0; i < 400; i++)
            {
                clock.Advance(20_000);
                e.Report(AcKit.Impossible(conn, 77));
            }
            Assert.AreEqual(0, enf.BanCount, "there is no account to refuse");
            Assert.GreaterOrEqual(enf.KickCount, 1);
            Assert.AreEqual(77, enf.Kicks[0].ConnKey);
        }

        [Test]
        public void Enforce_WithoutAConnectionKey_AKickBecomesAFlag()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            AntiCheatDecision last = AntiCheatDecision.None;
            for (int i = 0; i < 12; i++)
            {
                clock.Advance(6_000);
                AntiCheatDecision d = e.Report(new InvalidRequestEvent("noconn", "x", InvalidRequestTier.Impossible, 1, 1, 0));
                if (d.Suggested != AntiCheatAction.None)
                    last = d;
            }
            Assert.AreEqual(0, enf.KickCount);
            Assert.AreEqual(AntiCheatAction.Flag, last.Suggested);
        }

        [Test]
        public void RequireKickBeforeBan_False_AllowsADirectBan()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.RequireKickBeforeBan = false;
            s.SubjectActionCooldownMs = 0;
            s.KickCooldownMs = 0;
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            AntiCheatDecision d = AcKit.DriveUntil(e, clock, "x", 1, AntiCheatAction.TempBan, 2000, 5_000);
            Assert.AreEqual(AntiCheatAction.TempBan, d.Action);
            Assert.AreEqual(1, enf.BanCount);
        }

        [Test]
        public void ScoresDecay_AHonestBugThatStopsIsForgotten()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings());
            e.Report(AcKit.Impossible("bug"));
            e.Report(AcKit.Impossible("bug"));
            double before = e.GetSubject("bug").TotalScore;
            Assert.AreEqual(4.0, before, 1e-9);
            clock.Advance((long)(e.Settings.InvalidHalfLifeSeconds * 1000));
            Assert.AreEqual(2.0, e.GetSubject("bug").TotalScore, 1e-6, "one half-life halves the score");
            clock.Advance((long)(e.Settings.InvalidHalfLifeSeconds * 1000 * 10));
            Assert.Less(e.GetSubject("bug").TotalScore, 0.01);
            // so a long-quiet subject needs the full effort again
            AntiCheatDecision d = e.Report(AcKit.Impossible("bug"));
            Assert.AreEqual(AntiCheatAction.None, d.Suggested);
        }

        [Test]
        public void MaxAutomaticAction_CanOnlyLowerTheCeiling()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxAutomaticAction = AntiCheatAction.Flag; // a flag-only deployment
            AntiCheatEngine e = AcKit.Engine(clock, s, enf);
            for (int i = 0; i < 500; i++)
            {
                clock.Advance(3_000);
                e.Report(AcKit.Impossible("flag-only", 5));
            }
            Assert.AreEqual(0, enf.KickCount);
            Assert.AreEqual(0, enf.BanCount);
            Assert.GreaterOrEqual(enf.FlagCount, 1);
        }

        [Test]
        public void ReasonsPassedToEnforcement_AreOpaqueCodes()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            AcKit.DriveUntil(e, clock, "r", 3, AntiCheatAction.Kick);
            foreach (AcEnforcement.FlagCall f in enf.Flags)
                StringAssert.IsMatch("^ac:[A-Z]{2}$", f.Reason);
            foreach (AcEnforcement.KickCall k in enf.Kicks)
                StringAssert.IsMatch("^ac:[A-Z]{2}$", k.Reason);
        }
    }
}
#endif
