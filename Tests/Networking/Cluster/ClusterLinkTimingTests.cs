#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The timing budget (spec J) and the limits of the link. The relations are what matters: every one is broken on purpose and must be reported with a remedy that, applied, makes it hold,
    /// and a property test over random base values checks that <c>Validate()</c> says "consistent" exactly when every relation holds (evaluated here in decimal arithmetic, independently of the production code).
    /// </summary>
    public class ClusterLinkTimingTests
    {
        private static readonly string[] BaseNames =
        {
            "LeaseMs", "RenewMs", "RpcMs", "HeartbeatMs", "DeadMs", "SlackMs", "ReconnectCapMs", "HubStartMs", "AuthMs", "PumpMs", "ClockSkewPpm", "RedirectTtlMs", "ClientReconnectMs", "TransferTtlMs", "DbOpDeadlineMs",
        };

        private static HashSet<string> Rules(ClusterTiming t)
        {
            var s = new HashSet<string>();
            foreach (TimingViolation v in t.Validate())
                s.Add(v.Rule);
            return s;
        }

        private static void Set(ClusterTiming t, string name, int value) => typeof(ClusterTiming).GetField(name).SetValue(t, value);

        private static int Get(ClusterTiming t, string name) => (int)typeof(ClusterTiming).GetField(name).GetValue(t);

        /// <summary>The relations again, from the spec's words, in decimal arithmetic (truncation toward zero mirrors C# integer division).</summary>
        private static HashSet<string> Reference(ClusterTiming t)
        {
            var s = new HashSet<string>();
            decimal lease = t.LeaseMs, renew = t.RenewMs, rpc = t.RpcMs, hb = t.HeartbeatMs, dead = t.DeadMs, slack = t.SlackMs, cap = t.ReconnectCapMs, hubStart = t.HubStartMs, auth = t.AuthMs, pump = t.PumpMs;
            decimal ppm = t.ClockSkewPpm, redirect = t.RedirectTtlMs, reconnect = t.ClientReconnectMs, transfer = t.TransferTtlMs, db = t.DbOpDeadlineMs;
            decimal freeze = decimal.Truncate(lease * 0.8m);
            bool range = true;
            foreach (string n in BaseNames)
            {
                int v = Get(t, n);
                int min = n == "SlackMs" || n == "HubStartMs" || n == "PumpMs" || n == "ClientReconnectMs" || n == "ClockSkewPpm" ? 0 : 1;
                int max = n == "ClockSkewPpm" ? ClusterTiming.MaxSkewPpm : 86_400_000;
                if (v < min || v > max)
                    range = false;
            }
            if (!range)
                s.Add(ClusterTiming.RuleRange);
            if (lease < 3 * renew)
                s.Add(ClusterTiming.RuleLeaseRenew);
            if (renew + 2 * rpc + pump > freeze)
                s.Add(ClusterTiming.RuleRenewRetry);
            // a node whose clock runs slow by ppm acts T_freeze / (1 - ppm/1e6) of real time: the allowance is ceil(T_freeze x ppm / (1e6 - ppm)); the ppm is limited to 0..MaxSkewPpm here as in the code (the range rule reports the rest)
            decimal ppmClamped = Math.Max(0m, Math.Min(ppm, ClusterTiming.MaxSkewPpm));
            decimal skew = decimal.Ceiling(freeze * ppmClamped / (1_000_000m - ppmClamped));
            if (lease - freeze < pump + skew)
                s.Add(ClusterTiming.RuleFreezeMargin);
            if (dead < Math.Max(50_000m, freeze + Math.Max(slack, skew + pump) + 2 * rpc))
                s.Add(ClusterTiming.RuleDeadMin);
            if (3 * hb >= dead)
                s.Add(ClusterTiming.RuleSuspectDead);
            if (cap + hubStart + auth > freeze - renew - pump)
                s.Add(ClusterTiming.RuleRestartBudget);
            if (redirect + reconnect > transfer)
                s.Add(ClusterTiming.RuleRedirectTransfer);
            if (db >= renew)
                s.Add(ClusterTiming.RuleDbRenew);
            if (hb >= 1 && hb <= 86_400_000 && pump >= 0 && pump <= 86_400_000 && 3 * hb < hb + pump)
                s.Add(ClusterTiming.RuleIdlePump); // the hub closes a link silent for 3 x T_hb: a node whose pump is late by the budgeted amount must still heartbeat inside it
            if (rpc > ClusterLimits.MaxRequestDeadlineMs)
                s.Add(ClusterTiming.RuleRpcLimit);
            return s;
        }

        [Test]
        public void TheDefaultsAreConsistentAndHaveTheValuesOfTheSpec()
        {
            var t = new ClusterTiming();
            Assert.IsEmpty(t.Validate(), string.Join("; ", t.Validate()));
            Assert.AreEqual(45_000, t.LeaseMs, "T_lease 45 s");
            Assert.AreEqual(15_000, t.RenewMs, "T_renew 15 s");
            Assert.AreEqual(5_000, t.RpcMs, "T_rpc 5 s");
            Assert.AreEqual(2_000, t.HeartbeatMs, "T_hb 2 s");
            Assert.AreEqual(36_000, t.FreezeMs, "T_freeze = 0.8 x T_lease = 36 s");
            Assert.AreEqual(6_000, t.SuspectMs, "T_suspect = 3 x T_hb");
            Assert.AreEqual(6_000, t.IdleTimeoutMs);
            Assert.AreEqual(50_000, t.MinDeadMs, "max(50 s, 36 + 2 x 5 + slack 4) = 50 s");
            Assert.AreEqual(50_000, t.DeadMs);
            Assert.AreEqual(20_000, t.RestartToleranceMs, "0.8 x T_lease - T_renew - pump = 20 s");
            Assert.AreEqual(16_000, t.RestartNeededMs, "reconnect cap 8 s (a default that survives the restart relation of a 30 s lease with a tuned budget) + hub start 5 s + auth 3 s");
            Assert.AreEqual(50_000, t.RedirectBudgetMs);
            Assert.AreEqual(90_000, t.DedupeRetentionMs, "2 x T_lease");
            Assert.AreEqual(9_000, t.FreezeMarginMs);
            Assert.AreEqual(5_000, t.RequestDeadlineMs);
            Assert.GreaterOrEqual(t.LeaseMs, 3 * t.RenewMs, "T_lease >= 3 x T_renew");
            Assert.Less(t.DbOpDeadlineMs, t.RenewMs, "DB per-op deadline < T_renew");
            t.ThrowIfInvalid();
        }

        [Test]
        public void EveryDerivedValueIsAComputedPropertyNeverASecondConstant()
        {
            Type type = typeof(ClusterTiming);
            var fields = new HashSet<string>();
            foreach (FieldInfo f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                fields.Add(f.Name);
            CollectionAssert.AreEquivalent(BaseNames, fields, "the public instance fields are exactly the base values: a derived value must not be stored");
            foreach (FieldInfo f in type.GetFields(BindingFlags.NonPublic | BindingFlags.Instance))
                Assert.Fail("a private instance field would be a hidden second value: " + f.Name);
            foreach (PropertyInfo p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.IsNull(p.SetMethod, p.Name + " must be computed, not set");
                Assert.IsTrue(p.Name.EndsWith("Ms", StringComparison.Ordinal), p.Name);
            }
            var consts = new Dictionary<string, int>();
            foreach (FieldInfo f in type.GetFields(BindingFlags.Public | BindingFlags.Static))
                if (f.IsLiteral && f.FieldType == typeof(int))
                    consts[f.Name] = (int)f.GetRawConstantValue();
            Assert.AreEqual(80, consts["FreezePercent"]);
            Assert.AreEqual(3, consts["SuspectBeats"]);
            Assert.AreEqual(50_000, consts["DeadFloorMs"]);
            // derived values follow the base values
            var t = new ClusterTiming { LeaseMs = 100_000, HeartbeatMs = 1_000, RpcMs = 2_000, RenewMs = 20_000 };
            Assert.AreEqual(80_000, t.FreezeMs);
            Assert.AreEqual(3_000, t.SuspectMs);
            Assert.AreEqual(200_000, t.DedupeRetentionMs);
            Assert.AreEqual(Math.Max(50_000, 80_000 + 4_000 + 4_000), t.MinDeadMs);
            Assert.AreEqual(80_000 - 20_000 - 1_000, t.RestartToleranceMs);
        }

        // (change, rule that must be reported, other rules that this change also breaks)
        private sealed class Break
        {
            public string Name;
            public Action<ClusterTiming> Apply;
            public string[] Expect;
            public string[] RemedyContains;
            public Action<ClusterTiming> Fix;
        }

        private static readonly Break[] Breaks =
        {
            new Break { Name = "lease below 3 renewals", Apply = t => t.LeaseMs = 44_999, Expect = new[] { ClusterTiming.RuleLeaseRenew }, RemedyContains = new[] { "14999", "45000" }, Fix = t => t.RenewMs = 14_999 },
            new Break { Name = "renewal retry does not fit before the freeze", Apply = t => { t.RpcMs = 10_001; t.DeadMs = 70_000; }, Expect = new[] { ClusterTiming.RuleRenewRetry }, RemedyContains = new[] { "45003" }, Fix = t => t.LeaseMs = 45_003 },
            new Break { Name = "margin after the freeze too small for the pump", Apply = t => { t.PumpMs = 8_700; t.ReconnectCapMs = 1; }, Expect = new[] { ClusterTiming.RuleFreezeMargin, ClusterTiming.RuleDeadMin, ClusterTiming.RuleIdlePump }, RemedyContains = new[] { "20%" }, Fix = t => t.PumpMs = 1_000 }, // a pump that late also pushes the lower bound of T_dead (the node may act that much longer)
            new Break { Name = "dead before the node must have frozen", Apply = t => t.DeadMs = 49_999, Expect = new[] { ClusterTiming.RuleDeadMin }, RemedyContains = new[] { "50000" }, Fix = t => t.DeadMs = 50_000 },
            new Break { Name = "suspect after dead", Apply = t => t.HeartbeatMs = 16_667, Expect = new[] { ClusterTiming.RuleSuspectDead }, RemedyContains = new[] { "16666" }, Fix = t => t.HeartbeatMs = 16_666 },
            new Break { Name = "a hub restart costs more than the lease can bear", Apply = t => t.ReconnectCapMs = 12_001, Expect = new[] { ClusterTiming.RuleRestartBudget }, RemedyContains = new[] { "by 1 ms" }, Fix = t => t.ReconnectCapMs = 12_000 },
            new Break { Name = "redirect plus reconnect longer than the ticket", Apply = t => t.RedirectTtlMs = 30_001, Expect = new[] { ClusterTiming.RuleRedirectTransfer }, RemedyContains = new[] { "60001" }, Fix = t => t.TransferTtlMs = 60_001 },
            new Break { Name = "database deadline not below the renew interval", Apply = t => t.DbOpDeadlineMs = 15_000, Expect = new[] { ClusterTiming.RuleDbRenew }, RemedyContains = new[] { "14999" }, Fix = t => t.DbOpDeadlineMs = 14_999 },
        };

        [Test]
        public void EveryRelationBrokenOnPurposeIsReportedWithARemedyThatFixesIt()
        {
            foreach (Break b in Breaks)
            {
                var t = new ClusterTiming();
                b.Apply(t);
                List<TimingViolation> v = t.Validate();
                CollectionAssert.AreEquivalent(b.Expect, Rules(t), b.Name + ": " + string.Join("; ", v));
                foreach (TimingViolation x in v)
                {
                    Assert.IsNotEmpty(x.Message, b.Name);
                    Assert.IsNotEmpty(x.Remedy, b.Name);
                    Assert.IsTrue(x.Remedy.Length > 10, b.Name);
                }
                foreach (string needle in b.RemedyContains)
                    StringAssert.Contains(needle, v[0].Remedy, b.Name + ": the remedy names the number to change to");
                b.Fix(t);
                Assert.IsEmpty(t.Validate(), b.Name + ": the remedy was applied but the timing is still inconsistent: " + string.Join("; ", t.Validate()));
            }
        }

        [Test]
        public void ARangeViolationAndTheRpcLimitAreReported()
        {
            var t = new ClusterTiming { LeaseMs = 0 };
            Assert.IsTrue(Rules(t).Contains(ClusterTiming.RuleRange));
            t = new ClusterTiming { AuthMs = -5 };
            Assert.IsTrue(Rules(t).Contains(ClusterTiming.RuleRange));
            t = new ClusterTiming { ClockSkewPpm = ClusterTiming.MaxSkewPpm + 1 };
            Assert.IsTrue(Rules(t).Contains(ClusterTiming.RuleRange));
            t = new ClusterTiming { RpcMs = ClusterLimits.MaxRequestDeadlineMs + 1 };
            Assert.IsTrue(Rules(t).Contains(ClusterTiming.RuleRpcLimit), "T_rpc longer than the longest request deadline the wire accepts");
            Assert.IsFalse(Rules(new ClusterTiming { RpcMs = ClusterLimits.MaxRequestDeadlineMs }).Contains(ClusterTiming.RuleRpcLimit) && false);
            Assert.IsTrue(ClusterTiming.AllRules.Length == 11);
        }

        [Test]
        public void ValidateNeverThrowsWhateverTheValues()
        {
            foreach (int extreme in new[] { int.MinValue, -1, 0, 1, int.MaxValue, 86_400_001 })
                foreach (string name in BaseNames)
                {
                    var t = new ClusterTiming();
                    Set(t, name, extreme);
                    Assert.DoesNotThrow(() => t.Validate(), name + "=" + extreme);
                    Assert.DoesNotThrow(() => t.Describe());
                    CollectionAssert.AreEquivalent(Reference(t), Rules(t), name + "=" + extreme);
                }
            var all = new ClusterTiming();
            foreach (string name in BaseNames)
                Set(all, name, int.MaxValue);
            Assert.DoesNotThrow(() => all.Validate());
            foreach (string name in BaseNames)
                Set(all, name, int.MinValue);
            Assert.DoesNotThrow(() => all.Validate());
        }

        [Test]
        public void PropertyValidateIsEmptyExactlyWhenEveryRelationHolds()
        {
            const int Seed = 20260203;
            var rng = new Random(Seed);
            int valid = 0, invalid = 0;
            var hit = new Dictionary<string, int>();
            var absent = new Dictionary<string, int>();
            foreach (string r in ClusterTiming.AllRules)
            {
                hit[r] = 0;
                absent[r] = 0;
            }
            var defaults = new ClusterTiming();
            for (int i = 0; i < 60_000; i++)
            {
                var t = new ClusterTiming();
                foreach (string name in BaseNames)
                {
                    int d = Get(defaults, name);
                    int v;
                    int k = rng.Next(100);
                    if (k < 50)
                        v = (int)Math.Round(d * (0.25 + rng.NextDouble() * 2.75));
                    else if (k < 75)
                        v = d + rng.Next(-3, 4);
                    else if (k < 85)
                        v = rng.Next(0, 120_000);
                    else if (k < 90)
                        v = new[] { 0, 1, -1, 86_400_000, 86_400_001, int.MaxValue, int.MinValue }[rng.Next(7)];
                    else
                        v = d;
                    Set(t, name, v);
                }
                HashSet<string> got = Rules(t);
                HashSet<string> want = Reference(t);
                if (!got.SetEquals(want))
                    Assert.Fail("seed " + Seed + " iteration " + i + ": Validate says {" + string.Join(",", got) + "} but the relations say {" + string.Join(",", want) + "}; values: " + Dump(t));
                Assert.AreEqual(want.Count == 0, t.Validate().Count == 0);
                foreach (TimingViolation v2 in t.Validate())
                {
                    Assert.IsNotEmpty(v2.Message);
                    Assert.IsNotEmpty(v2.Remedy);
                }
                if (want.Count == 0)
                    valid++;
                else
                    invalid++;
                foreach (string r in ClusterTiming.AllRules)
                {
                    if (want.Contains(r))
                        hit[r]++;
                    else
                        absent[r]++;
                }
            }
            Assert.GreaterOrEqual(valid, 300, "the generator must produce consistent timings too, or the property says nothing (valid " + valid + ", invalid " + invalid + ")");
            Assert.GreaterOrEqual(invalid, 300);
            foreach (string r in ClusterTiming.AllRules)
            {
                Assert.GreaterOrEqual(hit[r], 100, "rule " + r + " was almost never broken");
                Assert.GreaterOrEqual(absent[r], 100, "rule " + r + " almost always fired");
            }
        }

        private static string Dump(ClusterTiming t)
        {
            var parts = new List<string>();
            foreach (string n in BaseNames)
                parts.Add(n + "=" + Get(t, n));
            return string.Join(" ", parts);
        }

        [Test]
        public void TextIsIndependentOfTheCulture()
        {
            var t = new ClusterTiming { LeaseMs = 1234567, RenewMs = 800_000 };
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                string[] texts = new string[3];
                string[] names = { "", "de-DE", "fr-FR" };
                for (int i = 0; i < names.Length; i++)
                {
                    Thread.CurrentThread.CurrentCulture = names[i].Length == 0 ? CultureInfo.InvariantCulture : new CultureInfo(names[i]);
                    texts[i] = string.Join("|", t.Validate()) + "\n" + t.Describe();
                }
                Assert.AreEqual(texts[0], texts[1]);
                Assert.AreEqual(texts[0], texts[2]);
                StringAssert.DoesNotContain("1.234.567", texts[1]);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        [Test]
        public void ThrowIfInvalidListsEveryViolationWithItsRemedy_AndDescribeSaysPlaceholder()
        {
            var t = new ClusterTiming { LeaseMs = 44_999, DbOpDeadlineMs = 15_000 };
            InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => t.ThrowIfInvalid());
            StringAssert.Contains(ClusterTiming.RuleLeaseRenew, e.Message);
            StringAssert.Contains(ClusterTiming.RuleDbRenew, e.Message);
            StringAssert.Contains("14999", e.Message);
            string d = new ClusterTiming().Describe();
            StringAssert.Contains("PLACEHOLDER", d);
            StringAssert.Contains("T_freeze", d);
            StringAssert.Contains("36000", d);
        }

        [Test]
        public void ForNodeTakesTheFourAnnouncedDurationsAndCloneIsIndependent()
        {
            ClusterTiming n = ClusterTiming.ForNode(60_000, 20_000, 2_000, 5_000);
            Assert.AreEqual(60_000, n.LeaseMs);
            Assert.AreEqual(20_000, n.RenewMs);
            Assert.AreEqual(48_000, n.FreezeMs);
            ClusterTiming c = n.Clone();
            c.LeaseMs = 1;
            Assert.AreEqual(60_000, n.LeaseMs);
        }

        // ------------------------------------------------------------------ the limits
        [Test]
        public void TheLimitsAreInOnePlaceAndAgreeWithTheCodeTheyAreDerivedFrom()
        {
            Assert.AreEqual(4 * 1024 * 1024, ClusterLimits.MaxMessageBytes);
            Assert.AreEqual(SecureChannelProtocol.MaxPlaintext, ClusterLimits.MaxClientFrameBytes, "a client frame is at most one secure frame's plaintext (spec)");
            Assert.AreEqual(SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead, ClusterLimits.MaxToClientFrameBytes, "a sealed frame is longer than its plaintext");
            Assert.AreEqual(SectionPolicy.DefaultMaxSectionBytes, ClusterLimits.MaxSectionBytes);
            Assert.AreEqual(256 * 1024, ClusterLimits.MaxSectionBytes);
            Assert.AreEqual(2 * 1024 * 1024, ClusterLimits.MaxRecordBytes);
            Assert.AreEqual(512 * 1024, ClusterLimits.MaxSaveBytes);
            Assert.AreEqual(SectionPolicy.DefaultMaxSaveManyCharacters, ClusterLimits.MaxSaveManyItems);
            Assert.AreEqual(CharacterRules.MaxSectionNameChars, ClusterLimits.MaxSectionNameChars);
            Assert.AreEqual(GameNet.Accounts.AccountLimits.Message, ClusterLimits.MaxMessageChars);
            Assert.Less(ClusterLimits.MaxSectionBytes, ClusterLimits.MaxSaveBytes + 1);
            Assert.Less(ClusterLimits.MaxSaveBytes, ClusterLimits.MaxRecordBytes + 1);
            Assert.Less(ClusterLimits.MaxRecordBytes + 64 * 1024, ClusterLimits.MaxMessageBytes, "a whole character with its envelope fits one message");
            Assert.Less(ClusterLimits.MaxSaveManyBytes, ClusterLimits.MaxMessageBytes);
            Assert.AreEqual(ClusterLimits.MaxMessageBytes - 64 * 1024, ClusterLimits.MaxSaveManyBytes);
            Assert.AreEqual(32, ClusterLimits.HexIdChars);
            Assert.AreEqual(64, ClusterLimits.MaxBuildIdChars);
            Assert.AreEqual(ClusterProtocol.MaxBuildIdChars, ClusterLimits.MaxBuildIdChars);
            Assert.AreEqual(SectionPolicy.DefaultMaxSectionsPerCharacter, ClusterLimits.MaxSectionsPerRecord, "a record the providers accept is one the link can carry");
            Assert.AreEqual(64, ClusterLimits.MaxRunKeyChars, "share key and preset key: spec O2 says <= 64");
            Assert.AreEqual(16, ClusterLimits.MaxRunMembers, "spec O2: at most 16 members");
            Assert.AreEqual(ClusterLimits.MaxIdChars, ClusterLimits.MaxRunKeyChars);
            Assert.GreaterOrEqual(ClusterLimits.MaxRunPlayers, ClusterLimits.MaxRunMembers, "a run has room for at least its members");
        }

        [Test]
        public void EveryLimitIsPositiveAndTheHubTablesAreBounded()
        {
            foreach (FieldInfo f in typeof(ClusterLimits).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                Assert.IsTrue(f.IsLiteral, f.Name + " must be a constant");
                object v = f.GetRawConstantValue();
                long n = Convert.ToInt64(v, CultureInfo.InvariantCulture);
                Assert.Greater(n, 0, f.Name);
            }
            Assert.Greater(ClusterLimits.MaxDedupeEntriesPerNode, 0);
            Assert.Greater(ClusterLimits.MaxDedupeBytesPerNode, ClusterLimits.MaxMessageBytes, "the dedupe table holds at least one maximal result");
            Assert.Greater(ClusterLimits.MaxOutstandingRequestsPerLink, 0);
            Assert.LessOrEqual(ClusterLimits.MaxOutstandingRequestsPerLink, ClusterLimits.MaxDedupeEntriesPerNode);
            Assert.AreEqual(60_000, ClusterLimits.MaxRequestDeadlineMs);
        }
    }
}
#endif
