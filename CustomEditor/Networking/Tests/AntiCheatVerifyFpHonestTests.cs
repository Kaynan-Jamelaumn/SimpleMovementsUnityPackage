#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Diagnostics;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// LENS: false positives. An independent model of honest players (see FpWorld: heavy-tailed stalls and the burst after them, packet loss, server hitches, patch-day skew, merchants, guild banks, welcome gifts,
    /// commissions, asymmetric paths) run through an engine in ENFORCE mode with the DEFAULT thresholds. Any flag, kick or ban of an honest subject fails the test: the failure message says which detector and how many.
    /// The only setting that differs from the defaults is the table size (MaxSubjects, MaxMuleNodes): it is a resource limit that must be sized for the player count (see AntiCheatVerifyAttackTests for what the default 4096 does to 20000).
    /// Every number in the model is an assumption about honest players, not a measurement; a failing test says "under THIS model", and each test names the assumption it rests on.
    /// </summary>
    [NonParallelizable]
    public class AntiCheatVerifyFpHonestTests
    {
        private static int N(int full) => Math.Max(200, (int)(full * FpKit.Scale));

        private static AntiCheatSettings Sized(int players)
        {
            AntiCheatSettings s = FpKit.Defaults(AntiCheatMode.Enforce);
            s.MaxSubjects = Math.Min(200_000, players * 3 + 1000);
            s.MaxMuleNodes = Math.Min(200_000, players * 3 + 1000);
            return s;
        }

        private static string Diagnose(FpEnforcement enf, AntiCheatEngine engine, FpWorld world)
        {
            var byClass = new System.Collections.Generic.SortedDictionary<string, int>(StringComparer.Ordinal);
            var byReason = new System.Collections.Generic.SortedDictionary<string, int>(StringComparer.Ordinal);
            var example = new System.Collections.Generic.SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (System.Collections.Generic.KeyValuePair<string, string> kv in enf.FlaggedSubjects())
            {
                string cls = "class" + world.ClassOf(kv.Key);
                if (kv.Key.StartsWith("guild", StringComparison.Ordinal))
                    cls = "guildbank";
                else if (world.IsMerchant(kv.Key))
                    cls += "+merchant";
                else if (world.IsNew(kv.Key))
                    cls += "+new";
                byClass.TryGetValue(cls, out int c);
                byClass[cls] = c + 1;
                foreach (EvidenceRecord r in engine.GetEvidence(kv.Key))
                {
                    if (r.Action < AntiCheatAction.Flag)
                        continue;
                    byReason.TryGetValue(r.Reason, out int n);
                    byReason[r.Reason] = n + 1;
                    if (!example.ContainsKey(r.Reason))
                        example[r.Reason] = kv.Key + ": " + r.Detail;
                }
            }
            var sb = new System.Text.StringBuilder();
            sb.Append(" flagged subjects by class {");
            foreach (System.Collections.Generic.KeyValuePair<string, int> kv in byClass)
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
            sb.Append("} by reason {");
            foreach (System.Collections.Generic.KeyValuePair<string, int> kv in byReason)
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
            sb.Append("} first example per reason {");
            foreach (System.Collections.Generic.KeyValuePair<string, string> kv in example)
                sb.Append(kv.Key).Append(" -> ").Append(kv.Value).Append(" | ");
            return sb.Append('}').ToString();
        }

        private static string RunWorld(FpWorldOptions o, out FpEnforcement enf, out AntiCheatEngine engine, out FpWorldResult result, out FpMetrics metrics)
        {
            var clock = new AntiCheatClock(50_000_000);
            enf = new FpEnforcement();
            metrics = new FpMetrics();
            engine = FpKit.Engine(clock, Sized(o.Players), enf, null, metrics);
            var world = new FpWorld(o);
            var sw = Stopwatch.StartNew();
            world.Run(engine, clock, 50_000_000);
            sw.Stop();
            result = world.Result;
            string diag = Diagnose(enf, engine, world);
            TestContext.Progress.WriteLine("[verify] " + o.Players + " players, " + o.Seconds + " s virtual, " + o.Policy + ": " + result + " in " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s; " + enf.Breakdown() + diag + "; internal errors " + engine.InternalErrors);
            return enf.Breakdown() + diag;
        }

        private static void AssertClean(FpWorldOptions o, string what)
        {
            string line = RunWorld(o, out FpEnforcement enf, out AntiCheatEngine engine, out FpWorldResult res, out FpMetrics m);
            Assert.AreEqual(0, engine.InternalErrors, "internal errors");
            Assert.AreEqual(0, enf.Total, what + ": an honest subject was flagged, kicked or banned in Enforce mode with the default thresholds: " + line + " of " + o.Players + " honest players; " + res);
        }

        // for the tests about something other than the economy (hub path, patch day, six hours of everything): the mule graph's own findings on honest players are the economy tests' business and are reported, not asserted
        private static void AssertCleanExceptMule(FpEnforcement enf, AntiCheatEngine engine, string what, string extra)
        {
            int others = 0;
            int mule = 0;
            foreach (System.Collections.Generic.KeyValuePair<string, string> kv in enf.FlaggedSubjects())
            {
                if (kv.Value == "ac:MG")
                    mule++;
                else
                    others++;
            }
            TestContext.Progress.WriteLine("[verify] " + what + ": subjects flagged by the mule graph (reported, not asserted here) " + mule + "; by any other detector " + others + "; kicks " + enf.Kicks + "; bans " + enf.Bans);
            Assert.AreEqual(0, engine.InternalErrors);
            Assert.AreEqual(0, others + enf.Kicks + enf.Bans, what + ": " + enf.Breakdown() + " " + extra);
        }

        // ============================================================================================ input cadence: the server's catch-up policy is the assumption

        [TestCase(FpPolicy.Catch4Cap30)]
        [TestCase(FpPolicy.Catch2Cap128)]
        [TestCase(FpPolicy.ReplayAll)]
        [TestCase(FpPolicy.OnePerTickCap8)]
        [TestCase(FpPolicy.OnePerTickUnbounded)]
        public void Verify_HonestInput_20000Players_ThirtyMinutes_StallsUpToThreeSeconds_NoDecision(FpPolicy policy)
        {
            var o = new FpWorldOptions
            {
                Players = N(20000), Seconds = 1800, Policy = policy, MaxStallSeconds = 3.0, Claims = false, Aim = false, Economy = false, Seed = 11,
            };
            AssertClean(o, "input cadence, stalls of up to 3 s, server policy " + policy);
        }

        [Test]
        public void Verify_HonestInput_StallsUpToSixSeconds_Catch2Cap128_NoDecision()
        {
            // mobile handovers and Wi-Fi roaming stall a connection for more than the 3 s the monitor banks as credit
            var o = new FpWorldOptions
            {
                Players = N(20000), Seconds = 1800, Policy = FpPolicy.Catch2Cap128, MaxStallSeconds = 6.0, Claims = false, Aim = false, Economy = false, Seed = 12,
            };
            AssertClean(o, "input cadence, stalls of up to 6 s");
        }

        [TestCase(FpPolicy.Catch4Cap30)]
        [TestCase(FpPolicy.Catch2Cap128)]
        [TestCase(FpPolicy.ReplayAll)]
        [TestCase(FpPolicy.OnePerTickCap8)]
        public void Verify_HonestInput_PerTickSampling_2000Players_TenMinutes_NoDecision(FpPolicy policy)
        {
            // the finest cadence: the burst signal (more than 20 inputs consumed in ONE tick) only exists at this granularity
            var o = new FpWorldOptions
            {
                Players = N(2000), Seconds = 600, Policy = policy, MaxStallSeconds = 3.0, PerTick = true, Claims = false, Aim = false, Economy = false, Seed = 13,
            };
            AssertClean(o, "input cadence, one sample per tick, server policy " + policy);
        }

        // ============================================================================================ through the hub: 80 nodes, ownership hook, per-node budgets

        [Test]
        public void Verify_HonestHub_EightyNodes_20000Players_OneSamplePerSecond_NoDecision_NothingDropped()
        {
            var o = new FpWorldOptions
            {
                Players = N(20000), Seconds = 1200, Policy = FpPolicy.Catch4Cap30, MaxStallSeconds = 3.0, Claims = false, Aim = true, Economy = true, Seed = 71,
            };
            var clock = new AntiCheatClock(50_000_000);
            var enf = new FpEnforcement();
            var metrics = new FpMetrics();
            AntiCheatSettings s = Sized(o.Players);
            FpNodeRouter router = null;
            var hub = new AntiCheatAggregator(s, enf, null, metrics, null, clock.Source, () => 1_700_000_000_000L, (node, subject) => router.Hosts(node, subject));
            router = new FpNodeRouter(hub, o.Players, o.PlayersPerNode);
            var world = new FpWorld(o);
            var sw = Stopwatch.StartNew();
            world.Run(router, clock, 50_000_000);
            sw.Stop();
            double dropped = metrics.Sum("sm_anticheat_node_events_dropped_total");
            TestContext.Progress.WriteLine("[verify] hub with " + router.NodeCount + " nodes: " + world.Result + " in " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s; " + enf.Breakdown() + "; events dropped by the hub " + dropped + "; internal errors " + hub.Engine.InternalErrors);
            Assert.AreEqual(0, dropped, "the hub refused honest events (rate limit or ownership)");
            AssertCleanExceptMule(enf, hub.Engine, "hub with 80 nodes", world.Result.ToString());
        }

        // ============================================================================================ lag compensation claims

        [Test]
        public void Verify_HonestClaims_20000Players_RealRttJitter_AsymmetricPaths_TwoTickInterpolation_NoDecision()
        {
            // assumption: the claimed view age is the one-way age of the newest state plus 2 ticks of interpolation plus the quantisation to a tick; the server measures RTT with a smoothed ping
            var o = new FpWorldOptions
            {
                Players = N(20000), Seconds = 1800, Input = false, Aim = false, Economy = false, InterpolationMs = 66, DownShareSd = 0.10, CombatShare = 0.25, Seed = 21,
            };
            AssertClean(o, "view claims, 66 ms interpolation, path asymmetry sd 0.10");
        }

        [Test]
        public void Verify_HonestClaims_SymmetricPaths_ThreeTickInterpolation_NoDecision()
        {
            // 3 ticks (100 ms at 30 Hz) is a common interpolation setting: the design's margin is 100 ms
            var o = new FpWorldOptions
            {
                Players = N(5000), Seconds = 1800, Input = false, Aim = false, Economy = false, InterpolationMs = 100, DownShareSd = 0.0, CombatShare = 0.25, Seed = 22,
            };
            AssertClean(o, "view claims, 100 ms interpolation, symmetric paths");
        }

        // ============================================================================================ aim

        [Test]
        public void Verify_HonestAim_20000Players_NoDecision()
        {
            var o = new FpWorldOptions
            {
                Players = N(20000), Seconds = 1800, Input = false, Claims = false, Economy = false, CombatShare = 0.25, Seed = 31,
            };
            AssertClean(o, "aim");
        }

        // ============================================================================================ economy

        [Test]
        public void Verify_HonestEconomy_20000Players_OneHour_MerchantsAndGifts_NoDecision()
        {
            var o = new FpWorldOptions
            {
                Players = N(20000), Seconds = 3600, Input = false, Claims = false, Aim = false, Seed = 41,
            };
            AssertClean(o, "economy with tagged income, silent spending, reciprocal trades, merchants with many partners");
        }

        [Test]
        public void Verify_HonestEconomy_GuildBanks_ManyMembersDonate_NoDecision()
        {
            // a guild bank is a subject that receives value from many members and gives nothing back for a long time
            var o = new FpWorldOptions
            {
                Players = N(20000), Seconds = 3 * 3600, Input = false, Claims = false, Aim = false, GuildBanks = true, Seed = 42,
            };
            AssertClean(o, "guild banks");
        }

        [Test]
        public void Verify_HonestEconomy_WelcomeGifts_ANewPlayerReceivesFromEightGuildmates_NoDecision()
        {
            var o = new FpWorldOptions
            {
                Players = N(20000), Seconds = 3 * 3600, Input = false, Claims = false, Aim = false, WelcomeGifts = true, Seed = 43,
            };
            AssertClean(o, "welcome gifts to new accounts");
        }

        [Test]
        public void Verify_HonestEconomy_CommissionCrafters_DepositsFirstItemsLater_NoDecision()
        {
            var o = new FpWorldOptions
            {
                Players = N(20000), Seconds = 3 * 3600, Input = false, Claims = false, Aim = false, Commissions = true, Seed = 44,
            };
            AssertClean(o, "commission crafters (customers pay first, the item comes hours later)");
        }

        // ============================================================================================ patch day

        [Test]
        public void Verify_HonestPatchDay_HalfThePopulationOnTheOldVersion_NoDecision_AndTheSkewIsCounted()
        {
            var o = new FpWorldOptions
            {
                Players = N(20000), Seconds = 1200, Policy = FpPolicy.Catch4Cap30, PatchSkewShare = 0.5, PatchSeconds = 600, Claims = false, Aim = false, Seed = 51,
            };
            var clock = new AntiCheatClock(50_000_000);
            var enf = new FpEnforcement();
            var metrics = new FpMetrics();
            AntiCheatEngine engine = FpKit.Engine(clock, Sized(o.Players), enf, null, metrics);
            var world = new FpWorld(o);
            world.Run(engine, clock, 50_000_000);
            TestContext.Progress.WriteLine("[verify] patch day: " + world.Result + "; " + enf.Breakdown() + "; skew ignored " + engine.InvalidRequests.VersionSkewIgnored);
            Assert.Greater(world.Result.Invalid, 100_000, "the old clients must really have sent plenty of impossible-tier requests");
            Assert.AreEqual(world.Result.Invalid, engine.InvalidRequests.VersionSkewIgnored, "every one of them was recognised as skew");
            AssertCleanExceptMule(enf, engine, "patch day", world.Result.ToString());
        }

        // ============================================================================================ everything together, for hours

        [Test]
        public void Verify_HonestEverything_2000Players_SixHours_Catch4Cap30_NoDecision()
        {
            var o = new FpWorldOptions
            {
                Players = N(2000), Seconds = 6 * 3600, Policy = FpPolicy.Catch4Cap30, MaxStallSeconds = 3.0, GuildBanks = false, WelcomeGifts = false, PatchSkewShare = 0.5, PatchSeconds = 900,
                InterpolationMs = 0, CombatShare = 0.12, Seed = 61,
            };
            string line = RunWorld(o, out FpEnforcement enf, out AntiCheatEngine engine, out FpWorldResult res, out FpMetrics m);
            AssertCleanExceptMule(enf, engine, "everything together for six hours (view interpolation 0: the claim is net of interpolation; guild banks off)", res.ToString());
        }

        [Test]
        public void Verify_HonestWorld_IsDeterministic_ForASeed()
        {
            string a = Fingerprint();
            string b = Fingerprint();
            TestContext.Progress.WriteLine("[verify] process culture " + System.Globalization.CultureInfo.CurrentCulture.Name + " (" + (1234.5).ToString() + "), fingerprint " + a);
            Assert.AreEqual(a, b);
        }

        private static string Fingerprint()
        {
            var o = new FpWorldOptions { Players = 300, Seconds = 300, Seed = 99, PatchSkewShare = 0.5, GuildBanks = true, WelcomeGifts = true };
            var clock = new AntiCheatClock(50_000_000);
            var enf = new FpEnforcement();
            AntiCheatEngine engine = FpKit.Engine(clock, Sized(o.Players), enf);
            var world = new FpWorld(o);
            world.Run(engine, clock, 50_000_000);
            AntiCheatStats st = engine.Stats;
            return world.Result + "|" + st.Events + "|" + st.Findings + "|" + st.Flags + "|" + st.Subjects;
        }
    }
}
#endif
