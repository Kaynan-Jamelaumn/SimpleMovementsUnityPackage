#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Tests of the fixes for the verification findings of the AntiCheat module (the repro tests are AntiCheatVerify*Tests.cs): the ledger's tolerance for late, doubled and stale events, a drip that must not vanish, a kind table that
    /// cannot be flushed, the mule graph that judges reciprocity by value and needs the accounts to look related, the kick budget that throw-away connections cannot use up, the hub that fails closed, and the state tables that say when they forget.
    /// Uses the kit of AntiCheatSupportTests.cs.
    /// </summary>
    public class AntiCheatHardeningTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(10_000_000);

        // ------------------------------------------------------------------------------------------------ source ledger

        private SourceLedger Ledger(AntiCheatSettings s = null) => new SourceLedger(s ?? new AntiCheatSettings());

        private bool Balance(SourceLedger l, string who, string kind, long value, out Finding f, string origin = null) => l.OnBalance(new ValueBalanceEvent(who, kind, value), clock.NowMs, out f, origin);

        [Test]
        public void ADripBelowTheTolerance_IsCarried_ButTheGamesOwnRoundingDecaysAway()
        {
            // 99 gold at every autosave from nowhere: caught within a few reports
            SourceLedger cheat = Ledger();
            long balance = 10_000;
            Balance(cheat, "dripper", "gold", balance, out _);
            int found = 0;
            for (int i = 0; i < 40; i++)
            {
                clock.Advance(30_000);
                balance += 99;
                if (Balance(cheat, "dripper", "gold", balance, out _))
                    found++;
            }
            Assert.Greater(found, 5, "a steady drip of 99 is a finding again and again");
            // the honest model: 5 percent of the reports show a rounding gain of up to 29 gold nobody reported, over six hours
            SourceLedger honest = Ledger();
            var rng = new SimRandom(5);
            balance = 10_000;
            Balance(honest, "player", "gold", balance, out _);
            int honestFound = 0;
            for (int i = 0; i < 720; i++)
            {
                clock.Advance(30_000);
                if (rng.Chance(0.05))
                    balance += rng.NextInt(30);
                if (Balance(honest, "player", "gold", balance, out _))
                    honestFound++;
            }
            Assert.AreEqual(0, honestFound, "rounding decays (half-life ten minutes) and never accumulates into a finding");
        }

        [Test]
        public void ACreationThatArrivesLateFromAnotherNode_PaysOffTheHeldGap_AndNothingIsJudged()
        {
            SourceLedger l = Ledger();
            Balance(l, "p", "gold", 1_000_000, out _, "city");
            clock.Advance(60_000);
            Assert.IsFalse(Balance(l, "p", "gold", 1_500_000, out _, "dungeon"), "another origin: the gap is held, not judged");
            l.OnCreated(new ValueCreatedEvent("quest.reward", "gold", 500_000, "p"), clock.NowMs);
            clock.Advance(60_000);
            Assert.IsFalse(Balance(l, "p", "gold", 1_500_000, out _, "dungeon"), "the creation paid it off in time");
            Assert.AreEqual(1, l.Forgiven);
        }

        [Test]
        public void AGapNobodyExplainsWithinTheGracePeriod_IsAFinding_AtTheNextReport()
        {
            SourceLedger l = Ledger();
            Balance(l, "p", "gold", 1000, out _, "city");
            clock.Advance(10_000);
            Assert.IsFalse(Balance(l, "p", "gold", 5_000_000, out _, "dungeon"), "held");
            clock.Advance(25_000); // the grace period (20 s) passes
            Assert.IsTrue(Balance(l, "p", "gold", 5_000_000, out Finding f, "dungeon"), "still unexplained");
            Assert.AreEqual(ScoreComponent.SourceMajor, f.Component);
            Assert.AreEqual(4_999_000, f.N1, 0);
        }

        [Test]
        public void ABalanceFromTheSameNode_IsJudgedAtOnce_AsBefore()
        {
            SourceLedger l = Ledger();
            Balance(l, "p", "gold", 1000, out _, "city");
            clock.Advance(1000);
            Assert.IsTrue(Balance(l, "p", "gold", 5_000_000, out _, "city"));
        }

        [Test]
        public void AStaleSnapshot_IsCarried_SoASenderWhoseBalanceNeverDropsIsCaughtAtTheSecondReport()
        {
            SourceLedger l = Ledger();
            Balance(l, "seller", "gold", 50_000, out _);
            clock.Advance(30_000);
            l.OnTransfer(new TransferEvent("seller", "buyer", "gold", 30_000), clock.NowMs);
            clock.Advance(50);
            Assert.IsFalse(Balance(l, "seller", "gold", 50_000, out _), "the snapshot predates the commit: carried");
            clock.Advance(30_000);
            Assert.IsFalse(Balance(l, "seller", "gold", 20_000, out _), "the next balance shows the drop: explained by the carried transfer");
            // the other story: the balance never drops (the value was duplicated, not moved)
            SourceLedger d = Ledger();
            Balance(d, "duper", "gold", 50_000, out _);
            clock.Advance(30_000);
            d.OnTransfer(new TransferEvent("duper", "alt", "gold", 30_000), clock.NowMs);
            clock.Advance(50);
            Assert.IsFalse(Balance(d, "duper", "gold", 50_000, out _), "forgiven once");
            clock.Advance(30_000);
            Assert.IsTrue(Balance(d, "duper", "gold", 50_000, out _), "and not twice: 30,000 gold sent, none missing");
        }

        [Test]
        public void ADuplicatedTransfer_IsForgivenOnce_AndOnlyTheDuplicate()
        {
            SourceLedger l = Ledger();
            Balance(l, "s", "gold", 20_000, out _);
            clock.Advance(30_000);
            var t = new TransferEvent("s", "b", "gold", 5000);
            l.OnTransfer(t, clock.NowMs);
            l.OnTransfer(t, clock.NowMs + 5);
            Assert.IsFalse(Balance(l, "s", "gold", 15_000, out _), "one sale of 5000 delivered twice");
            // two REAL identical sales a minute apart are not duplicates
            clock.Advance(30_000);
            l.OnTransfer(t, clock.NowMs);
            clock.Advance(60_000);
            l.OnTransfer(t, clock.NowMs);
            Assert.IsFalse(Balance(l, "s", "gold", 5_000, out _));
        }

        [Test]
        public void TheKindTable_NeverForgetsABaselineForAKindWithoutOne_AndEventsForNewKindsAreDroppedWhenItIsFullOfBaselines()
        {
            var s = new AntiCheatSettings { MaxKindsPerSubject = 4 };
            SourceLedger l = Ledger(s);
            for (int k = 0; k < 4; k++)
                Balance(l, "p", "kind" + k, 1000, out _);
            clock.Advance(30_000);
            for (int k = 0; k < 50; k++)
                l.OnTransfer(new TransferEvent("p", "x", "junk" + k, 1), clock.NowMs + k);
            Assert.IsTrue(l.TryGet("p", "kind0", out long baseline, out _, out _, out _), "the oldest baseline is still there");
            Assert.AreEqual(1000, baseline);
            Assert.IsTrue(Balance(l, "p", "kind0", 5_000_000, out _), "and the minting is seen");
        }

        [Test]
        public void AnAbsurdAmount_IsIgnoredAndCounted_NotSaturatedIntoAnExpectation()
        {
            SourceLedger l = Ledger();
            long before = l.Ignored;
            Assert.IsFalse(l.OnTransfer(new TransferEvent("a", "b", "gold", long.MaxValue), 1));
            Assert.IsFalse(l.OnCreated(new ValueCreatedEvent("s", "gold", long.MaxValue / 2, "a"), 1));
            Assert.AreEqual(before + 2, l.Ignored);
        }

        [Test]
        public void ItemsUseCopiesNotCurrency_ByTheirPrefix_AndAnExplicitEntryWins()
        {
            var s = new AntiCheatSettings();
            Assert.AreEqual(2, s.KindPolicy("item:rare_sword").Tolerance);
            Assert.AreEqual(100, s.KindPolicy("gold").Tolerance);
            s.ValueKinds["item:special"] = new ValueKindPolicy { Tolerance = 0, FlagAmount = 1, HighConfidenceAmount = 3 };
            Assert.AreEqual(3, s.KindPolicy("item:special").HighConfidenceAmount);
            SourceLedger l = Ledger();
            Balance(l, "d", "item:rare_sword", 1, out _);
            clock.Advance(30_000);
            Assert.IsTrue(Balance(l, "d", "item:rare_sword", 50, out Finding f), "49 unexplained copies");
            Assert.AreEqual(ScoreComponent.SourceMinor, f.Component, "below the 100 copies of the high-confidence amount: a flag, never a kick");
        }

        // ------------------------------------------------------------------------------------------------ mule graph

        private List<Finding> Give(MuleGraph g, string from, string to, long amount, string kind = "gold")
        {
            clock.Advance(1000);
            var buffer = new Finding[4];
            int n = g.OnTransfer(new TransferEvent(from, to, kind, amount), clock.NowMs, buffer);
            var l = new List<Finding>();
            for (int i = 0; i < n; i++)
                l.Add(buffer[i]);
            return l;
        }

        [Test]
        public void AGuildBankThatCollectsFromManyOldAccounts_IsNotAFunnel_ButTheSameShapeFromYoungAccountsIs()
        {
            var g = new MuleGraph(new AntiCheatSettings());
            g.OnLogin("bank", 1, 86_400L * 500, clock.NowMs);
            int funnels = 0;
            for (int i = 0; i < 30; i++)
            {
                g.OnLogin("old" + i, 100 + i, 86_400L * (30 + i), clock.NowMs);
                funnels += Give(g, "old" + i, "bank", 5000).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count;
            }
            Assert.AreEqual(0, funnels, "30 members with distinct addresses and ages: an institution, not a mule");
            g.OnLogin("mule", 2, 86_400L * 500, clock.NowMs);
            for (int i = 0; i < 12; i++)
            {
                g.OnLogin("young" + i, 200 + i, 600, clock.NowMs);
                funnels += Give(g, "young" + i, "mule", 5000).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count;
            }
            Assert.AreEqual(1, funnels, "twelve young accounts feeding one collector");
        }

        [Test]
        public void ANamedInstitution_IsNeverAFunnelTarget()
        {
            var s = new AntiCheatSettings { MuleInstitutionPrefixes = new[] { "guild:" } };
            var g = new MuleGraph(s);
            int funnels = 0;
            for (int i = 0; i < 20; i++)
            {
                g.OnLogin("alt" + i, 5, 600, clock.NowMs);
                funnels += Give(g, "alt" + i, "guild:bank", 5000).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count;
            }
            Assert.AreEqual(0, funnels);
        }

        [Test]
        public void AReturnIsATradeOnlyWhenItIsWorthAQuarter_ByValue()
        {
            int Funnels(long returnAmount, string returnKind)
            {
                var g = new MuleGraph(new AntiCheatSettings());
                int n = 0;
                for (int i = 0; i < 12; i++)
                {
                    g.OnLogin("a" + i, 10 + i, 300, clock.NowMs);
                    n += Give(g, "a" + i, "m", 4000).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count;
                    n += Give(g, "m", "a" + i, returnAmount, returnKind).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count;
                }
                return n;
            }
            Assert.Greater(Funnels(1, "gold"), 0, "one coin back");
            Assert.Greater(Funnels(3, "junk"), 0, "three worthless items back");
            Assert.AreEqual(0, Funnels(1500, "gold"), "a real return: 37 percent");
            Assert.AreEqual(0, Funnels(2, "item:sword"), "two copies of an item: 2 units for 4");
        }

        [Test]
        public void ATreeOfSevenCollectorsEachFedBySevenYoungAccounts_IsAFunnelAtTheTop()
        {
            var g = new MuleGraph(new AntiCheatSettings());
            g.OnLogin("main", 1, 86_400L * 800, clock.NowMs);
            for (int c = 0; c < 7; c++)
                g.OnLogin("col" + c, 50 + c, 300, clock.NowMs);
            int found = 0;
            for (int c = 0; c < 7; c++)
                for (int k = 0; k < 7; k++)
                {
                    g.OnLogin("alt" + c + "_" + k, 90 + c * 10 + k, 200, clock.NowMs);
                    Give(g, "alt" + c + "_" + k, "col" + c, 4000);
                }
            for (int c = 0; c < 7; c++)
                found += Give(g, "col" + c, "main", 25_000).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel && f.Subject == "main").Count;
            Assert.AreEqual(1, found, "reported once at the top, not per collector");
        }

        [Test]
        public void AChainOfOldUnrelatedAccounts_IsRandomCoincidence_NotLaundering()
        {
            var g = new MuleGraph(new AntiCheatSettings());
            string[] p = { "p0", "p1", "p2", "p3", "p4" };
            for (int i = 0; i < p.Length; i++)
                g.OnLogin(p[i], 10 + i, 86_400L * 300, clock.NowMs);
            int chains = 0;
            for (int i = 0; i + 1 < p.Length; i++)
            {
                chains += Give(g, p[i], p[i + 1], 50_000).FindAll(f => f.Reason == AntiCheatReasons.MuleChain).Count;
                clock.Advance(20_000);
            }
            Assert.AreEqual(0, chains);
        }

        // ------------------------------------------------------------------------------------------------ the kick budget

        [Test]
        public void ThrowAwayAccountsAndConnections_CannotUseUpTheKicksOfStrongEvidence_AndTheTotalIsNeverExceeded()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            for (int c = 0; c < 40; c++)
                for (int r = 0; r < 5; r++)
                    e.Report(AcKit.Impossible(AntiCheatSubject.ForConnection(1000 + c), 1000 + c));
            Assert.AreEqual(10, enf.KickCount, "a third of the budget is the most that connections can use");
            for (int a = 0; a < 40; a++)
            {
                for (int r = 0; r < 5; r++)
                    e.Report(AcKit.Impossible("acct" + a, 2000 + a));
                clock.Advance(1000);
            }
            Assert.AreEqual(20, enf.KickCount, "ordinary account evidence: at most another third, then that class is tripped");
            Assert.IsTrue(e.BreakerOpen);
            // a cheater with STRONG evidence (a score of 12 from 8 impossible requests in a minute: over the 10.8 strong line) is still kicked: the last third of the budget was reserved for him
            for (int r = 0; r < 8; r++)
                e.Report(AcKit.Impossible("real", 9000));
            Assert.AreEqual(21, enf.KickCount, "throw-away connections and accounts could not use up the kicks of strong evidence");
            // and the total is never exceeded, however many strong cheaters there are
            for (int a = 0; a < 100; a++)
                for (int r = 0; r < 8; r++)
                    e.Report(AcKit.Impossible("strong" + a, 3000 + a));
            Assert.AreEqual(30, enf.KickCount, "MaxAutoKicksPerHour is a hard total");
        }

        [Test]
        public void SwitchingToEnforce_StartsWithAFreshBudget_AndTheBreakerGaugeFollowsTheTruth()
        {
            var m = new AcMetrics();
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Shadow), enf, null, m);
            for (int c = 0; c < 40; c++)
                for (int r = 0; r < 5; r++)
                    e.Report(AcKit.Impossible(AntiCheatSubject.ForConnection(c), c));
            Assert.IsTrue(e.BreakerOpen);
            Assert.AreEqual(1, m.Value("sm_anticheat_breaker_open"));
            e.Mode = AntiCheatMode.Enforce;
            Assert.IsFalse(e.BreakerOpen);
            Assert.AreEqual(0, m.Value("sm_anticheat_breaker_open"));
        }

        // ------------------------------------------------------------------------------------------------ the hub

        [Test]
        public void TheHub_FailsClosed_WithoutAnOwnershipHook_AndAcceptsTheNodeExplicitly()
        {
            foreach (bool accept in new[] { false, true })
            {
                var enf = new AcEnforcement();
                var hub = new AntiCheatAggregator(AcKit.Settings(AntiCheatMode.Enforce), enf, null, null, null, clock.Source, () => 1_700_000_000_000L, null, accept);
                IAntiCheatReporter node = hub.ForNode("n1");
                node.Report(new LoginEvent("victim", "addr", 100, 77));
                for (int i = 0; i < 10; i++)
                    node.Report(AcKit.Impossible("victim", 77));
                if (accept)
                    Assert.GreaterOrEqual(enf.KickCount, 1, "a trusted single node may act");
                else
                {
                    Assert.AreEqual(0, enf.KickCount + enf.BanCount, "an unverified node can only accuse");
                    Assert.GreaterOrEqual(enf.FlagCount, 1);
                    Assert.IsTrue(hub.Engine.Doctor().Exists(l => l.Contains("NO ownership hook")));
                }
            }
        }

        // ------------------------------------------------------------------------------------------------ state tables say when they forget

        [Test]
        public void ATableSmallerThanThePopulation_IsLoud_AndExpectedPlayersSizeTheTables()
        {
            var m = new AcMetrics();
            var log = new AcLog();
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.MaxSubjects = 64;
            AntiCheatEngine e = AcKit.Engine(clock, s, null, null, m, log);
            for (int p = 0; p < 1000; p++)
                e.Report(new InputSampleEvent("acct" + p.ToString(CultureInfo.InvariantCulture), 10, 1, 0, p));
            Assert.Greater(m.Sum("sm_anticheat_state_evictions_total", "table=\"input_cadence\""), 900);
            Assert.IsTrue(log.Contains("state table is full"), "one warning per table, not one per eviction");
            Assert.IsTrue(e.Doctor().Exists(l => l.Contains("WARNING") && l.Contains("evictions")));
            var big = new AntiCheatSettings { MaxSubjects = 64, MaxMuleNodes = 64, ExpectedConcurrentPlayers = 20_000 }.Normalized();
            Assert.GreaterOrEqual(big.MaxSubjects, 40_000);
            Assert.GreaterOrEqual(big.MaxMuleNodes, 40_000);
        }

        // ------------------------------------------------------------------------------------------------ input cadence

        [Test]
        public void AStallOfSixSeconds_FollowedByAServerThatCatchesUpTwoPerTick_IsPaidForByTheBank()
        {
            var m = new InputCadenceMonitor(new AntiCheatSettings());
            long tick = 1;
            int found = 0;
            Action<int, int, int> feed = (ticks, consumed, queue) =>
            {
                for (int i = 0; i < ticks; i++)
                {
                    clock.Advance(33);
                    if (m.Observe(new InputSampleEvent("staller", tick++, consumed, queue), clock.NowMs, out _))
                        found++;
                }
            };
            feed(300, 1, 0);
            // the stall: nothing consumed for 6 seconds while the queue fills (the server cuts it at 128)
            for (int s = 0; s < 6; s++)
            {
                clock.Advance(1000);
                tick += 30;
                if (m.Observe(new InputSampleEvent("staller", tick, 0, Math.Min(128, (s + 1) * 30)), clock.NowMs, out _))
                    found++;
            }
            // the catch-up: two per tick for as long as the queue is long (it empties by one input per tick), sampled once a second
            int queued = 128;
            for (int s = 0; s < 6; s++)
            {
                int consumed = Math.Min(60, queued + 30);
                queued = Math.Max(0, queued + 30 - consumed);
                clock.Advance(1000);
                tick += 30;
                if (m.Observe(new InputSampleEvent("staller", tick, consumed, queued), clock.NowMs, out _))
                    found++;
            }
            Assert.AreEqual(0, found);
        }

        [Test]
        public void ASpeedHackerConsumingTwoPerTickForever_IsStillSeenWithTheBiggerBank()
        {
            var m = new InputCadenceMonitor(new AntiCheatSettings());
            long tick = 1;
            int found = 0;
            for (int s = 0; s < 120; s++)
            {
                clock.Advance(1000);
                tick += 30;
                if (m.Observe(new InputSampleEvent("hacker", tick, 60, 0), clock.NowMs, out _))
                    found++;
            }
            Assert.Greater(found, 3);
        }

        // ------------------------------------------------------------------------------------------------ invalid requests

        [Test]
        public void AVersionIndependentImpossibleRequest_CountsWhateverTheAnnouncedVersion()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            for (int i = 0; i < 12; i++)
            {
                e.Report(new InvalidRequestEvent("acct:liar", "x", InvalidRequestTier.Impossible, 1, 0, 51, true)); // a failed MAC: impossible for every version
                clock.Advance(3000);
            }
            Assert.GreaterOrEqual(enf.KickCount, 1, "the announced version is a field the attacker writes");
        }
    }
}
#endif
