#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The source ledger: bookkeeping that explains every balance, with the unexplained positive gap as the signal.</summary>
    public class AntiCheatSourceLedgerTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(4_000_000);

        private SourceLedger Ledger(AntiCheatSettings s = null) => new SourceLedger(s ?? new AntiCheatSettings());

        private bool Balance(SourceLedger l, string who, string kind, long value, out Finding f)
        {
            clock.Advance(1000);
            return l.OnBalance(new ValueBalanceEvent(who, kind, value), clock.NowMs, out f);
        }

        private void Created(SourceLedger l, string who, string kind, long amount, string source = "loot.mob")
        {
            clock.Advance(10);
            l.OnCreated(new ValueCreatedEvent(source, kind, amount, who), clock.NowMs);
        }

        [Test]
        public void TheFirstBalance_OnlySetsTheBaseline()
        {
            SourceLedger l = Ledger();
            Assert.IsFalse(Balance(l, "a", "gold", 5_000_000, out _), "there is no history to reconcile it against");
            Assert.IsTrue(l.TryGet("a", "gold", out long baseline, out _, out _, out _));
            Assert.AreEqual(5_000_000, baseline);
        }

        [Test]
        public void ExplainedIncome_Reconciles_ToZero()
        {
            SourceLedger l = Ledger();
            Balance(l, "a", "gold", 1000, out _);
            Created(l, "a", "gold", 300);
            Created(l, "a", "gold", 450, "quest.reward");
            Assert.IsFalse(Balance(l, "a", "gold", 1750, out _));
            Created(l, "a", "gold", 10);
            Assert.IsFalse(Balance(l, "a", "gold", 1760, out _));
        }

        [Test]
        public void Spending_NobodyReports_IsNeverASignal_OnlyAPositiveGapIs()
        {
            SourceLedger l = Ledger();
            Balance(l, "a", "gold", 10_000, out _);
            Created(l, "a", "gold", 100);
            Assert.IsFalse(Balance(l, "a", "gold", 3_000, out _), "the balance fell by far more than anything explains: that is spending, vendors, repair costs");
            Assert.IsFalse(Balance(l, "a", "gold", 0, out _));
        }

        [Test]
        public void AnUnexplainedRise_BeyondTheTolerance_IsTheSignal_WithItsNumbers()
        {
            SourceLedger l = Ledger();
            Balance(l, "mint", "gold", 1000, out _);
            Created(l, "mint", "gold", 200);
            Assert.IsTrue(Balance(l, "mint", "gold", 1200 + 5000, out Finding f));
            Assert.AreEqual(5000, f.N1, "unexplained");
            Assert.AreEqual(1200, f.N2, "expected");
            Assert.AreEqual(6200, f.L1, "balance");
            Assert.AreEqual(1000, f.L2, "previous");
            Assert.AreEqual("gold", f.Key);
            Assert.AreEqual(ScoreComponent.SourceMinor, f.Component, "5000 is above the flag amount but far below the high-confidence amount");
            Assert.AreEqual(4.0 * 5, f.Weight, 1e-9, "scaled by the flag amount: 5 times 1000, times the flag score");
            // the baseline moved: the same balance again is explained
            Assert.IsFalse(Balance(l, "mint", "gold", 6200, out _));
        }

        [Test]
        public void ARiseWithinTheTolerance_IsIgnored_AndOneJustAboveIsNot()
        {
            SourceLedger l = Ledger();
            Balance(l, "a", "gold", 0, out _);
            Assert.IsFalse(Balance(l, "a", "gold", 100, out _), "the default tolerance is 100");
            Assert.IsTrue(Balance(l, "a", "gold", 100 + 101, out Finding f));
            Assert.Less(f.Weight, 4.0, "a small gap is a partial score: it accumulates instead of flagging at once");
            Assert.AreEqual(ScoreComponent.SourceMinor, f.Component);
        }

        [Test]
        public void ALargeRise_IsHighConfidence_AndScoredAsTheMajorComponent()
        {
            SourceLedger l = Ledger();
            Balance(l, "a", "gold", 0, out _);
            Assert.IsTrue(Balance(l, "a", "gold", 100_000, out Finding f));
            Assert.AreEqual(ScoreComponent.SourceMajor, f.Component);
            Assert.AreEqual(AntiCheatReasons.UnexplainedValueLarge, f.Reason);
            Assert.AreEqual(10.0, f.Weight, 1e-9, "one such event reaches the kick score");
        }

        [Test]
        public void Transfers_ExplainBothSides_ATradeIsNotMinting()
        {
            SourceLedger l = Ledger();
            Balance(l, "alice", "gold", 5000, out _);
            Balance(l, "bob", "gold", 100, out _);
            clock.Advance(100);
            l.OnTransfer(new TransferEvent("alice", "bob", "gold", 3000), clock.NowMs);
            Assert.IsFalse(Balance(l, "alice", "gold", 2000, out _));
            Assert.IsFalse(Balance(l, "bob", "gold", 3100, out _));
        }

        [Test]
        public void ATransferThatWasNotReported_LooksLikeMintingForTheReceiver_TheGluesContract()
        {
            SourceLedger l = Ledger();
            Balance(l, "alice", "gold", 5000, out _);
            Balance(l, "bob", "gold", 100, out _);
            // the glue forgot to report the trade
            Assert.IsFalse(Balance(l, "alice", "gold", 2000, out _), "the sender merely seems to have spent");
            Assert.IsTrue(Balance(l, "bob", "gold", 3100, out Finding f), "the receiver seems to have made 3000 from nothing");
            Assert.AreEqual(3000, f.N1);
        }

        [Test]
        public void ACreationWithoutASourceTag_ExplainsNothing_AndIsCounted()
        {
            SourceLedger l = Ledger();
            Balance(l, "a", "gold", 0, out _);
            Created(l, "a", "gold", 5000, source: "");
            Created(l, "a", "gold", 5000, source: null);
            Assert.AreEqual(2, l.UntaggedCreations);
            Assert.IsTrue(Balance(l, "a", "gold", 10_000, out Finding f), "no tag, no explanation");
            Assert.AreEqual(10_000, f.N1);
        }

        [Test]
        public void MintingThenSpendingBetweenTwoBalances_IsInvisible_ADocumentedBlindSpot()
        {
            SourceLedger l = Ledger();
            Balance(l, "a", "gold", 1000, out _);
            // minted 50_000 and spent 50_000 before the next balance report
            Assert.IsFalse(Balance(l, "a", "gold", 1000, out _));
        }

        [Test]
        public void PerKindPolicies_SuitCurrenciesAndItemsOfDifferentScales()
        {
            var s = new AntiCheatSettings();
            s.ValueKinds["item.rare"] = new ValueKindPolicy { Tolerance = 0, FlagAmount = 3, HighConfidenceAmount = 20 };
            SourceLedger l = Ledger(s);
            Balance(l, "a", "item.rare", 1, out _);
            Assert.IsTrue(Balance(l, "a", "item.rare", 2, out Finding one), "a single unexplained rare item is a signal for that kind");
            Assert.AreEqual(1, one.N1);
            Assert.IsTrue(Balance(l, "a", "item.rare", 5, out Finding three));
            Assert.AreEqual(4.0, three.Weight, 1e-9, "3 unexplained items reach the flag score");
            Assert.IsTrue(Balance(l, "a", "item.rare", 30, out Finding many));
            Assert.AreEqual(ScoreComponent.SourceMajor, many.Component);
            // the default kind ignores a gap of 1
            Balance(l, "a", "gold", 0, out _);
            Assert.IsFalse(Balance(l, "a", "gold", 1, out _));
        }

        [Test]
        public void MalformedEvents_AreIgnored_AndNothingOverflows()
        {
            SourceLedger l = Ledger();
            Assert.IsFalse(l.OnCreated(new ValueCreatedEvent("s", "gold", 0, "a"), 1));
            Assert.IsFalse(l.OnCreated(new ValueCreatedEvent("s", "gold", -5, "a"), 1));
            Assert.IsFalse(l.OnCreated(new ValueCreatedEvent("s", null, 5, "a"), 1));
            Assert.IsFalse(l.OnCreated(new ValueCreatedEvent("s", new string('k', 100), 5, "a"), 1));
            Assert.IsFalse(l.OnCreated(new ValueCreatedEvent("s", "gold", 5, null), 1));
            Assert.IsFalse(l.OnTransfer(new TransferEvent("a", "a", "gold", 5), 1), "a transfer to oneself");
            Assert.IsFalse(l.OnTransfer(new TransferEvent(null, "b", "gold", 5), 1));
            Assert.IsFalse(l.OnTransfer(new TransferEvent("a", "b", "gold", -1), 1));
            Assert.IsFalse(Balance(l, "x", "gold", -1, out _));
            Assert.GreaterOrEqual(l.Ignored, 9);

            // saturating arithmetic: huge amounts never throw or wrap around into a negative
            Balance(l, "big", "gold", 0, out _);
            long large = 600_000_000_000L; // below MaxEventAmount: two of them add up to more than any single event may be
            Assert.IsTrue(l.OnCreated(new ValueCreatedEvent("s", "gold", large, "big"), 5));
            Assert.IsTrue(l.OnCreated(new ValueCreatedEvent("s", "gold", large, "big"), 6));
            Assert.IsFalse(Balance(l, "big", "gold", 2 * large, out _));
            // an amount above MaxEventAmount is not an amount: it is ignored and counted, never saturated into an expectation
            Assert.IsFalse(l.OnCreated(new ValueCreatedEvent("s", "gold", long.MaxValue, "big"), 7));
            Assert.IsFalse(l.OnTransfer(new TransferEvent("big", "b", "gold", long.MaxValue), 8));
            Balance(l, "big2", "gold", 0, out _);
            Assert.IsTrue(Balance(l, "big2", "gold", long.MaxValue, out Finding f));
            Assert.AreEqual(ScoreComponent.SourceMajor, f.Component);
            Assert.GreaterOrEqual(f.N1, 0);
        }

        [Test]
        public void StateIsBounded_BySubjectsAndByKindsPerSubject()
        {
            var s = new AntiCheatSettings { MaxSubjects = 128, Shards = 2, MaxKindsPerSubject = 8 };
            SourceLedger l = Ledger(s);
            for (int i = 0; i < 100_000; i++)
                l.OnCreated(new ValueCreatedEvent("s", "k", 1, "subject-" + i), 1);
            Assert.LessOrEqual(l.TrackedSubjects, 128);
            for (int k = 0; k < 5000; k++)
                l.OnCreated(new ValueCreatedEvent("s", "kind" + k, 1, "kinds"), k);
            // the subject keeps working: only the oldest kinds were forgotten
            Balance(l, "kinds", "kind4999", 1, out _);
            Assert.IsTrue(l.TryGet("kinds", "kind4999", out _, out _, out _, out _));
            Assert.IsFalse(l.TryGet("kinds", "kind0", out _, out _, out _, out _), "an old kind was forgotten to make room");
        }

        [Test]
        public void Property_RandomHonestLedgers_AlwaysReconcile_TwoHundredSeeds()
        {
            for (ulong seed = 1; seed <= 200; seed++)
            {
                var rng = new SimRandom(seed);
                SourceLedger l = Ledger();
                int n = 6;
                long[] gold = new long[n];
                for (int i = 0; i < n; i++)
                {
                    gold[i] = rng.NextInt(100_000);
                    Balance(l, "p" + i, "gold", gold[i], out _);
                }
                for (int step = 0; step < 400; step++)
                {
                    int a = rng.NextInt(n);
                    switch (rng.NextInt(5))
                    {
                        case 0: // tagged income
                        {
                            long amt = 1 + rng.NextInt(5000);
                            Created(l, "p" + a, "gold", amt, "src" + rng.NextInt(4));
                            gold[a] += amt;
                            break;
                        }
                        case 1: // an unreported sink
                            gold[a] = Math.Max(0, gold[a] - rng.NextInt(8000));
                            break;
                        case 2: // a transfer
                        {
                            int b = (a + 1 + rng.NextInt(n - 1)) % n;
                            long amt = Math.Min(gold[a], 1 + rng.NextInt(3000));
                            if (amt <= 0)
                                break;
                            clock.Advance(10);
                            l.OnTransfer(new TransferEvent("p" + a, "p" + b, "gold", amt), clock.NowMs);
                            gold[a] -= amt;
                            gold[b] += amt;
                            break;
                        }
                        default: // a balance report
                            Assert.IsFalse(Balance(l, "p" + a, "gold", gold[a], out Finding f), "seed " + seed + " step " + step + " unexplained " + f.N1);
                            break;
                    }
                }
            }
        }

        [Test]
        public void Property_AnyMintAboveTheTolerance_IsFound_UnlessSpentBeforeTheNextReport()
        {
            for (ulong seed = 1; seed <= 100; seed++)
            {
                var rng = new SimRandom(seed * 7919);
                SourceLedger l = Ledger();
                long gold = 50_000;
                Balance(l, "m", "gold", gold, out _);
                Created(l, "m", "gold", 700);
                gold += 700;
                long minted = 200 + rng.NextInt(900_000);
                gold += minted;
                Assert.IsTrue(Balance(l, "m", "gold", gold, out Finding f), "seed " + seed);
                Assert.AreEqual(minted, f.N1, "the gap is exactly what was minted");
            }
        }

        // ============================================================================================ the engine around it

        [Test]
        public void Engine_MinorGaps_OnlyFlag_EvenInEnforce()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            long bal = 0;
            e.Report(new ValueBalanceEvent("drip", "gold", bal));
            AntiCheatAction worst = AntiCheatAction.None;
            for (int i = 0; i < 200; i++)
            {
                clock.Advance(30_000);
                bal += 800; // below the high-confidence amount, above the tolerance: a drip
                AntiCheatDecision d = e.Report(new ValueBalanceEvent("drip", "gold", bal));
                if (d.Suggested > worst)
                    worst = d.Suggested;
            }
            Assert.AreEqual(AntiCheatAction.Flag, worst);
            Assert.AreEqual(0, enf.KickCount + enf.BanCount);
        }

        [Test]
        public void Engine_ALargeUnexplainedCreation_Kicks_AndASecondOneAfterTheKickBans()
        {
            var enf = new AcEnforcement();
            var sink = new AcSink();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf, sink);
            e.Report(new LoginEvent("minter", "addr-1", 100_000, 88));
            e.Report(new ValueBalanceEvent("minter", "gold", 1000));
            clock.Advance(30_000);
            AntiCheatDecision d = e.Report(new ValueBalanceEvent("minter", "gold", 501_000));
            Assert.AreEqual(AntiCheatAction.Kick, d.Action);
            Assert.AreEqual(DetectorId.SourceLedger, d.Detector);
            Assert.AreEqual(1, enf.KickCount);
            Assert.AreEqual(88, enf.Kicks[0].ConnKey, "the connection the login reported");
            Assert.AreEqual(0, enf.BanCount, "a first offence is a kick");

            // the same minter again after logging back in: the second large creation after a kick is the ban
            e.Report(new LoginEvent("minter", "addr-1", 100_000, 89));
            clock.Advance(11 * 60_000);
            d = e.Report(new ValueBalanceEvent("minter", "gold", 1_001_000));
            Assert.AreEqual(AntiCheatAction.TempBan, d.Action);
            Assert.AreEqual(1, enf.BanCount);
            Assert.AreEqual("minter", enf.Bans[0].Subject);
            Assert.AreEqual(24 * 3600 * 1000L, enf.Bans[0].DurationMs);
            Dictionary<string, object> json = AcJson.Object(sink.Snapshot()[sink.Count - 1].Json);
            Assert.AreEqual("source_ledger", json["detector"]);
            Assert.AreEqual("temp_ban", json["action"]);
            StringAssert.Contains("unexplained=", (string)json["detail"]);
        }

        [Test]
        public void Engine_WithoutALoginForTheSubject_AKickCannotBeDelivered_SoItIsAFlag()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            e.Report(new ValueBalanceEvent("nologin", "gold", 1000));
            clock.Advance(30_000);
            AntiCheatDecision d = e.Report(new ValueBalanceEvent("nologin", "gold", 900_000));
            Assert.AreEqual(AntiCheatAction.Flag, d.Suggested);
            Assert.AreEqual(0, enf.KickCount);
            Assert.AreEqual(1, e.Stats.Downgraded);
        }

        [Test]
        public void TheCurrencyMintingScenario_IsDetected_OnTheFirstMintingCycle()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            e.Report(new LoginEvent("scenario", "a", 5000, 3));
            int at = CheatScenarios.CurrencyMinting(e, clock, "scenario", "gold", 2_000, 250_000, 3);
            Assert.AreEqual(0, at);
            Assert.GreaterOrEqual(enf.KickCount, 1);
        }
    }
}
#endif
