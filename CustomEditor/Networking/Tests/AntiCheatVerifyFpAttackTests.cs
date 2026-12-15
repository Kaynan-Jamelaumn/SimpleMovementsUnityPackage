#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// LENS: detection quality and attacks on the anti-cheat engine (a cheater who stays under thresholds, spreads over accounts, floods the tables, a hostile node, clock steps, hostile numbers, races), and whether
    /// Shadow really never acts and Off really costs nothing. A test that FAILS documents a defect (the assertion states what a correct engine does); a test that passes is an attack that was tried and held.
    /// Self-contained apart from AntiCheatVerifyFpKitTests.cs. Names start with Verify_. Nothing here edits the module under test.
    /// </summary>
    [NonParallelizable]
    public class AntiCheatVerifyFpAttackTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(100_000_000);

        private AntiCheatEngine Enforcing(out FpEnforcement enf, AntiCheatSettings s = null, FpMetrics metrics = null, FpLog log = null)
        {
            enf = new FpEnforcement();
            return FpKit.Engine(clock, s ?? FpKit.Defaults(AntiCheatMode.Enforce), enf, null, metrics, log);
        }

        private static bool Flagged(FpEnforcement enf, string subject) => enf.FlaggedSubjects().ContainsKey(subject);

        // ============================================================================================ mule graph: evasion with dust

        private bool FunnelFlagged(bool dustBack)
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            e.Report(new LoginEvent("mule", "ip-mule", 100, 1));
            for (int i = 0; i < 20; i++)
            {
                string g = "giver" + i.ToString(CultureInfo.InvariantCulture);
                e.Report(new LoginEvent(g, "ip-" + g, 100, 10 + i));
                e.Report(new TransferEvent(g, "mule", "gold", 1000));
                if (dustBack)
                    e.Report(new TransferEvent("mule", g, "junk", 1)); // one worthless item back: a "trade"
                clock.Advance(10_000);
            }
            return Flagged(enf, "mule");
        }

        [Test]
        public void Verify_MuleFunnel_TwentyAccountsFeedingOneCollector_IsFlagged_Control()
        {
            Assert.IsTrue(FunnelFlagged(false));
        }

        [Test]
        public void Verify_MuleFunnel_IsNotEvadedByGivingEveryGiverOneJunkItemBack()
        {
            // reciprocity is judged by EXISTENCE of a transfer in the other direction, not by value: one worthless item turns 20,000 gold of tribute into a "trade"
            Assert.IsTrue(FunnelFlagged(false), "control: without the junk the funnel is a finding");
            Assert.IsTrue(FunnelFlagged(true), "the same funnel, with the collector sending one junk item back to each giver, must still be a finding");
        }

        private bool ChainFlagged(bool dustBack)
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            string[] p = { "hopA", "hopB", "hopC", "hopD", "hopE" };
            for (int i = 0; i < p.Length; i++)
                e.Report(new LoginEvent(p[i], "ip" + i, 100, 20 + i));
            for (int i = 0; i + 1 < p.Length; i++)
            {
                e.Report(new TransferEvent(p[i], p[i + 1], "gold", 50_000));
                if (dustBack)
                    e.Report(new TransferEvent(p[i + 1], p[i], "junk", 1));
                clock.Advance(20_000);
            }
            return Flagged(enf, "hopE");
        }

        [Test]
        public void Verify_MuleChain_FiveAccountsForwarding50000Gold_IsFlagged_Control()
        {
            Assert.IsTrue(ChainFlagged(false));
        }

        [Test]
        public void Verify_MuleChain_IsNotEvadedByAJunkItemBackAtEveryHop()
        {
            Assert.IsTrue(ChainFlagged(false), "control");
            Assert.IsTrue(ChainFlagged(true), "a 50,000 gold chain where every hop also returns one junk item must still be a finding");
        }

        private bool OnlyGivesFlagged(bool receivedACoinFirst)
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            e.Report(new LoginEvent("altacct", "ip-same", 1000, 30));
            e.Report(new LoginEvent("mainacct", "ip-same", 400 * 86400L, 31));
            if (receivedACoinFirst)
                e.Report(new TransferEvent("mainacct", "altacct", "gold", 1));
            for (int i = 0; i < 6; i++)
            {
                e.Report(new TransferEvent("altacct", "mainacct", "gold", 1000));
                clock.Advance(15_000);
            }
            return Flagged(enf, "altacct");
        }

        [Test]
        public void Verify_NewAccountThatOnlyGives_IsNotEvadedByReceivingOneCoinFirst()
        {
            Assert.IsTrue(OnlyGivesFlagged(false), "control: a new account that gives six times and never receives is a finding");
            Assert.IsTrue(OnlyGivesFlagged(true), "the same alt after receiving ONE gold from its main must still be a finding: it gave 6000 and got 1");
        }

        [Test]
        public void Verify_MuleGraph_ATwoLevelTreeWithAFanInOfSeven_ForwardingAHundredAndNinetySixThousandGold_IsNotInvisible()
        {
            // 49 brand-new accounts on ONE address bucket each give 4 x 1000 gold to one of 7 collectors; the 7 collectors give everything to one main: every node stays one under every threshold
            // (funnel: 8 sources, only-gives: 5 transfers, chain: 4 hops)
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            e.Report(new LoginEvent("main", "ip-ring", 800 * 86400L, 1));
            for (int c = 0; c < 7; c++)
                e.Report(new LoginEvent("collector" + c, "ip-ring", 100, 2 + c));
            for (int g = 0; g < 49; g++)
            {
                string giver = "alt" + g.ToString(CultureInfo.InvariantCulture);
                e.Report(new LoginEvent(giver, "ip-ring", 100, 100 + g));
                for (int k = 0; k < 4; k++)
                {
                    e.Report(new TransferEvent(giver, "collector" + (g % 7), "gold", 1000));
                    clock.Advance(2000);
                }
            }
            for (int c = 0; c < 7; c++)
            {
                e.Report(new TransferEvent("collector" + c, "main", "gold", 28_000));
                clock.Advance(2000);
            }
            TestContext.Progress.WriteLine("[verify] ring: findings " + e.Stats.Findings + ", flags " + enf.Flags + " for 196,000 gold from 49 new accounts on one address into one main account");
            Assert.AreEqual(0, enf.Kicks + enf.Bans);
            Assert.Greater(enf.Flags, 0, "196,000 gold from 49 accounts younger than a day, all on the same address, ended in one account without a single finding");
        }

        // ============================================================================================ source ledger: evasion

        [Test]
        public void Verify_Ledger_MintingIsNotHidden_ByFlushingTheKindTableWithJunkTransfers()
        {
            Func<bool, AntiCheatDecision> run = flush =>
            {
                AntiCheatEngine e = Enforcing(out FpEnforcement enf);
                e.Report(new LoginEvent("minter", "ip-m", 5 * 86400L, 40));
                e.Report(new ValueBalanceEvent("minter", "gold", 1000)); // baseline
                clock.Advance(30_000);
                if (flush)
                {
                    // seventeen different junk kinds sent to an alt between two autosaves: the table keeps 16 kinds per subject and forgets the least recently touched one
                    for (int k = 0; k < 17; k++)
                    {
                        e.Report(new TransferEvent("minter", "alt1", "junk" + k.ToString(CultureInfo.InvariantCulture), 1));
                        clock.Advance(5);
                    }
                }
                return e.Report(new ValueBalanceEvent("minter", "gold", 5_000_000)); // 5 million gold from nowhere
            };
            AntiCheatDecision control = run(false);
            Assert.AreNotEqual(AntiCheatAction.None, control.Suggested, "control: 5,000,000 unexplained gold is a finding");
            AntiCheatDecision flushed = run(true);
            Assert.AreNotEqual(AntiCheatAction.None, flushed.Suggested, "the same minting after 17 junk transfers went unnoticed: the gold baseline was evicted from the per-subject kind table and the next balance only re-set it");
        }

        [Test]
        public void Verify_Ledger_ADripBelowTheTolerance_Accumulates()
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            e.Report(new LoginEvent("dripper", "ip-d", 9 * 86400L, 41));
            long balance = 10_000;
            e.Report(new ValueBalanceEvent("dripper", "gold", balance));
            long findingsBefore = e.Stats.Findings;
            for (int i = 0; i < 2000; i++)
            {
                clock.Advance(30_000);
                balance += 99; // 99 gold per autosave from nowhere: one below the tolerance of 100
                e.Report(new ValueBalanceEvent("dripper", "gold", balance));
            }
            TestContext.Progress.WriteLine("[verify] drip: minted " + (balance - 10_000) + " gold without a source in 2000 reports; findings " + (e.Stats.Findings - findingsBefore));
            Assert.Greater(e.Stats.Findings - findingsBefore, 0, "198,000 gold with no source, 99 at a time, never produced a finding: a gap up to the tolerance is thrown away at every report instead of being carried");
        }

        [Test]
        public void Verify_Ledger_AnItemDupeOfFiftyCopies_IsSeenWithTheDefaultKindPolicy()
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            e.Report(new LoginEvent("duper", "ip-i", 9 * 86400L, 42));
            e.Report(new ValueBalanceEvent("duper", "item:rare_sword", 1));
            clock.Advance(30_000);
            AntiCheatDecision d = e.Report(new ValueBalanceEvent("duper", "item:rare_sword", 50)); // 1 sword became 50
            Assert.AreNotEqual(AntiCheatAction.None, d.Suggested, "49 unexplained copies of an item are below the default tolerance of 100 (a currency number): items are invisible unless someone configures every kind");
        }

        [Test]
        public void Verify_Ledger_AHonestTraderWhoseAutosaveSnapshotPredatesHisTradeCommit_IsNotFlagged()
        {
            // the contract says "report the events before the balance that includes them"; a snapshot taken a moment before the commit and reported after the Transfer breaks it
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            e.Report(new LoginEvent("trader", "ip-t", 50 * 86400L, 43));
            e.Report(new ValueBalanceEvent("trader", "gold", 5000));
            clock.Advance(30_000);
            e.Report(new TransferEvent("trader", "buyer", "gold", 3000));
            AntiCheatDecision d = e.Report(new ValueBalanceEvent("trader", "gold", 5000)); // the autosave captured 5000 just before the trade
            Assert.AreEqual(AntiCheatAction.None, d.Suggested, "an honest seller was flagged because one balance report overtook his own transfer by a few milliseconds");
        }

        [Test]
        public void Verify_Ledger_ADuplicatedTransferEvent_DoesNotFlagTheSender()
        {
            // an at-least-once link (a retry after a flap) delivers the same Transfer twice; the ledger adds both
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            e.Report(new LoginEvent("seller", "ip-s", 50 * 86400L, 44));
            e.Report(new ValueBalanceEvent("seller", "gold", 20_000));
            clock.Advance(30_000);
            var t = new TransferEvent("seller", "buyer", "gold", 5000);
            e.Report(t);
            e.Report(t); // the duplicate
            AntiCheatDecision d = e.Report(new ValueBalanceEvent("seller", "gold", 15_000)); // the true balance after ONE sale of 5000
            Assert.AreEqual(AntiCheatAction.None, d.Suggested, "an honest seller was flagged because his transfer event arrived twice");
        }

        [Test]
        public void Verify_Aggregator_OneFloodingSubject_CannotMakeTheHubDropTheLedgerEventsOfHonestPlayers()
        {
            var enf = new FpEnforcement();
            var metrics = new FpMetrics();
            var hub = new AntiCheatAggregator(FpKit.Defaults(AntiCheatMode.Enforce), enf, null, metrics, null, clock.Source, () => 1_700_000_000_000L);
            IAntiCheatReporter node = hub.ForNode("n1");
            const int honest = 8;
            var gold = new long[honest];
            for (int h = 0; h < honest; h++)
            {
                node.Report(new LoginEvent("honest" + h, "ip-h" + h, 50 * 86400L, 3 + h));
                gold[h] = 1000;
                node.Report(new ValueBalanceEvent("honest" + h, "gold", gold[h]));
            }
            clock.Advance(30_000);
            // one client floods the node with refused requests for ten seconds: 4000 per second, twice the node's budget of 2000 per second (the node forwards what its clients send);
            // meanwhile the eight honest players each loot 3000 gold every second and autosave (a loot event, then a balance), as honest players do
            var rng = new SimRandom(77);
            var ops = new List<int>();
            for (int ms = 0; ms < 10_000; ms++)
            {
                ops.Clear();
                for (int k = 0; k < 4; k++)
                    ops.Add(-1); // flooder events in this millisecond
                if (ms % 1000 == 500)
                    for (int h = 0; h < honest; h++)
                        ops.Add(h);
                for (int i = ops.Count - 1; i > 0; i--)
                {
                    int j = rng.NextInt(i + 1);
                    int tmp = ops[i];
                    ops[i] = ops[j];
                    ops[j] = tmp;
                }
                foreach (int op in ops)
                {
                    if (op < 0)
                    {
                        node.Report(FpKit.Impossible("flooder", 9));
                        continue;
                    }
                    string who = "honest" + op;
                    node.Report(new ValueCreatedEvent("loot.boss", "gold", 3000, who));
                    gold[op] += 3000;
                    node.Report(new ValueBalanceEvent(who, "gold", gold[op]));
                }
                clock.Advance(1);
            }
            int flaggedHonest = 0;
            foreach (KeyValuePair<string, string> kv in enf.FlaggedSubjects())
                if (kv.Key.StartsWith("honest", StringComparison.Ordinal))
                    flaggedHonest++;
            TestContext.Progress.WriteLine("[verify] flood: events dropped for rate " + metrics.Sum("sm_anticheat_node_events_dropped_total", "rate") + ", honest players flagged " + flaggedHonest + " of " + honest);
            Assert.AreEqual(0, flaggedHonest, "the node's shared event budget was used up by one flooding client, honest loot events were dropped while their balances got through, and the ledger read the gap as minting");
        }

        // ============================================================================================ the breaker as a lever

        private void KickConnection(AntiCheatEngine e, long conn)
        {
            string subject = AntiCheatSubject.ForConnection(conn);
            for (int r = 0; r < 5; r++)
            {
                e.Report(FpKit.Impossible(subject, conn));
                clock.Advance(1000);
            }
        }

        [Test]
        public void Verify_Breaker_ThirtyOneAnonymousConnections_CannotSwitchOffEnforcementForEveryone()
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            // control: a real cheater is kicked
            for (int r = 0; r < 5; r++)
            {
                e.Report(FpKit.Impossible("acct:cheater0", 900));
                clock.Advance(1000);
            }
            Assert.AreEqual(1, enf.Kicks, "control: the cheater is kicked");
            e.OperatorClear("acct:cheater0", "op1");
            e.ResetBreaker("op1");

            // the attack: 31 connections, five malformed requests each (155 requests in all, no account needed), within an hour
            for (int c = 0; c < 31; c++)
                KickConnection(e, 100 + c);
            TestContext.Progress.WriteLine("[verify] breaker open after 31 throw-away connections: " + e.BreakerOpen + ", kicks " + enf.Kicks + ", requests sent " + (31 * 5));

            // now a real cheater, a minute later
            clock.Advance(60_000);
            AntiCheatAction strongest = AntiCheatAction.None;
            for (int r = 0; r < 5; r++)
            {
                AntiCheatDecision d = e.Report(FpKit.Impossible("acct:cheater1", 901));
                if (d.Suggested > strongest)
                    strongest = d.Suggested;
                clock.Advance(1000);
            }
            Assert.AreEqual(AntiCheatAction.Kick, strongest, "31 throw-away connections tripped the process-wide circuit breaker: every automatic kick and ban is a flag for the next hour, for every player (the strongest decision about the real cheater was " + strongest + ")");
        }

        private static IAntiCheatReporter DriveToBan(AntiCheatClock clock, IAntiCheatReporter r, string subject, long conn, out int kicks, out int bans, out int downgradedToFlag)
        {
            kicks = bans = downgradedToFlag = 0;
            for (int i = 0; i < 600 && bans == 0; i++)
            {
                AntiCheatDecision d = r.Report(FpKit.Impossible(subject, conn));
                if (d.Suggested == AntiCheatAction.Kick)
                    kicks++;
                else if (d.Suggested == AntiCheatAction.TempBan)
                    bans++;
                clock.Advance(3000);
            }
            return r;
        }

        [Test]
        public void Verify_OneCompromisedNode_CannotUseUpTheWholeHubBanBudget_SoHonestNodesStillBan()
        {
            var enf = new FpEnforcement();
            var s = FpKit.Defaults(AntiCheatMode.Enforce);
            Func<string, string, bool> hosts = (node, subject) => subject.StartsWith(node + ":", StringComparison.Ordinal);
            var hub = new AntiCheatAggregator(s, enf, null, null, null, clock.Source, () => 1_700_000_000_000L, hosts);
            IAntiCheatReporter evil = hub.ForNode("evil");
            IAntiCheatReporter good = hub.ForNode("good");
            // the compromised node bans the three of ITS OWN players it is allowed to accuse (the ownership hook is wired, and it holds)
            for (int i = 0; i < 3; i++)
            {
                DriveToBan(clock, evil, "evil:p" + i, 500 + i, out int k, out int b, out int f);
                Assert.AreEqual(1, b, "evil:p" + i + " reaches a ban");
            }
            Assert.AreEqual(3, enf.Bans);
            // an honest node now reports a genuine cheater it hosts
            DriveToBan(clock, good, "good:real", 700, out int gk, out int gb, out int gf);
            TestContext.Progress.WriteLine("[verify] after one node used the budget: honest node's cheater got ban=" + gb + " kick=" + gk + ", breaker open: " + hub.Engine.BreakerOpen + ", bans in total " + enf.Bans);
            Assert.AreEqual(1, gb, "the honest node's cheater was never banned: the compromised node had already spent the hub-wide cap (3 per hour, the same number as its own cap), and the honest node's ban TRIPPED the breaker for everyone");
        }

        [Test]
        public void Verify_Aggregator_WithoutTheOwnershipHook_AHostileNodeCannotBanAccountsItDoesNotHost()
        {
            // the default constructor wires no hook: "Null = every report is accepted"
            var enf = new FpEnforcement();
            var hub = new AntiCheatAggregator(FpKit.Defaults(AntiCheatMode.Enforce), enf, null, null, null, clock.Source, () => 1_700_000_000_000L);
            IAntiCheatReporter evil = hub.ForNode("evil");
            for (int i = 0; i < 3; i++)
                DriveToBan(clock, evil, "innocent" + i, 800 + i, out int k, out int b, out int f);
            Assert.AreEqual(0, enf.Bans, "one hostile node banned three honest accounts it does not host, for 24 hours each, inside the hourly cap");
        }

        // ============================================================================================ the version field is attacker-controlled

        [Test]
        public void Verify_InvalidRequests_AClientThatAnnouncesAnotherContentVersion_StillBuildsAScore()
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            // control
            for (int i = 0; i < 40; i++)
            {
                e.Report(new InvalidRequestEvent("acct:honestversion", "x", InvalidRequestTier.Impossible, 1, 1, 50));
                clock.Advance(3000);
            }
            Assert.Greater(enf.Kicks + enf.Flags, 0, "control: same version, forty NaN-class requests are a kick");
            // the attacker simply announces another content version in the cleartext hello
            for (int i = 0; i < 400; i++)
            {
                e.Report(new InvalidRequestEvent("acct:liar", "x", InvalidRequestTier.Impossible, 1, 0, 51));
                clock.Advance(3000);
            }
            SubjectSnapshot snap = e.GetSubject("acct:liar");
            double score = snap == null ? 0 : snap.TotalScore;
            Assert.Greater(score, 0, "four hundred impossible requests (NaN, failed MAC, foreign slot ids) left no trace at all: the strike counter is switched off by a field the attacker writes");
        }

        // ============================================================================================ table sizes

        [Test]
        public void Verify_DefaultTableSize_DoesNotBlindTheCadenceMonitor_WhenMorePlayersAreOnlineThanTheTableHolds()
        {
            Func<int, bool> run = maxSubjects =>
            {
                var s = FpKit.Defaults(AntiCheatMode.Enforce);
                if (maxSubjects > 0)
                {
                    s.MaxSubjects = maxSubjects;
                    s.MaxMuleNodes = maxSubjects;
                }
                var local = new AntiCheatClock(200_000_000);
                var enf = new FpEnforcement();
                AntiCheatEngine e = FpKit.Engine(local, s, enf);
                long tick = 1000;
                for (int sec = 1; sec <= 90; sec++)
                {
                    tick += 30;
                    local.NowMs = 200_000_000 + sec * 1000L;
                    for (int p = 0; p < 6000; p++)
                        e.Report(new InputSampleEvent("acct" + p.ToString(CultureInfo.InvariantCulture), tick, 30, 0, 1000 + p));
                    // the speed hacker consumes two inputs per tick
                    e.Report(new InputSampleEvent("acct:hacker", tick, 60, 0, 7));
                }
                return Flagged(enf, "acct:hacker");
            };
            Assert.IsTrue(run(40_000), "control: with a table that holds the population the speed hacker is flagged");
            Assert.IsTrue(run(0), "6000 players online and the default MaxSubjects of 4096: every stateful detector forgets a player before its next sample, so the speed hacker is never flagged, and nothing says so");
        }

        [Test]
        public void Verify_TableEvictions_AreVisibleToAnOperator()
        {
            var metrics = new FpMetrics();
            var s = FpKit.Defaults(AntiCheatMode.Enforce);
            s.MaxSubjects = 64;
            AntiCheatEngine e = Enforcing(out FpEnforcement enf, s, metrics);
            for (int p = 0; p < 5000; p++)
            {
                e.Report(new InputSampleEvent("acct" + p.ToString(CultureInfo.InvariantCulture), 100 + p, 1, 0, 1000 + p));
                e.Report(new ValueBalanceEvent("acct" + p.ToString(CultureInfo.InvariantCulture), "gold", 100));
            }
            bool inMetrics = metrics.Sum("sm_anticheat", "evict") > 0;
            bool inDoctor = false;
            foreach (string line in e.Doctor())
                if (line.IndexOf("evict", StringComparison.OrdinalIgnoreCase) >= 0)
                    inDoctor = true;
            Assert.IsTrue(inMetrics || inDoctor, "five thousand subjects went through tables of 64: the detectors lost their state 4936 times each and neither a metric nor the doctor printout says a word");
        }

        // ============================================================================================ framing (what an attacker can make happen to an innocent)

        [Test]
        public void Verify_Framing_EightSockpuppetsFeedingAnInnocent_AtMostFlagTheVictim_NeverKickOrBan()
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            e.Report(new LoginEvent("victim", "ip-v", 400 * 86400L, 60));
            for (int i = 0; i < 8; i++)
            {
                string s = "sock" + i.ToString(CultureInfo.InvariantCulture);
                e.Report(new LoginEvent(s, "ip-" + s, 100, 70 + i));
                e.Report(new TransferEvent(s, "victim", "gold", 700));
                clock.Advance(1000);
            }
            TestContext.Progress.WriteLine("[verify] framing: victim flagged by a gift of 5600 gold from 8 sockpuppets: " + Flagged(enf, "victim") + " (flag only: it changes nothing for the player)");
            Assert.AreEqual(0, enf.Kicks);
            Assert.AreEqual(0, enf.Bans);
        }

        [Test]
        public void Verify_Metrics_TheBreakerGauge_FallsBackToZeroWhenTheBreakerClosesByItself()
        {
            var metrics = new FpMetrics();
            AntiCheatEngine e = Enforcing(out FpEnforcement enf, null, metrics);
            for (int c = 0; c < 31; c++)
                KickConnection(e, 100 + c);
            Assert.IsTrue(e.BreakerOpen);
            Assert.AreEqual(1.0, metrics.Value("sm_anticheat_breaker_open"), "the gauge says open while it is open");
            clock.Advance(61 * 60_000); // the one hour cooldown passes without any operator
            // enforcement works again: a real cheater is kicked
            AntiCheatAction strongest = AntiCheatAction.None;
            for (int r = 0; r < 5; r++)
            {
                AntiCheatDecision d = e.Report(FpKit.Impossible("acct:later", 902));
                if (d.Suggested > strongest)
                    strongest = d.Suggested;
                clock.Advance(1000);
            }
            Assert.AreEqual(AntiCheatAction.Kick, strongest, "control: the breaker closed by itself and enforcement works again");
            Assert.IsFalse(e.BreakerOpen);
            Assert.AreEqual(0.0, metrics.Value("sm_anticheat_breaker_open"), "the breaker closed, enforcement works again, and the gauge an alert is wired to still says 1");
        }

        // ============================================================================================ flooding the ledger table

        [Test]
        public void Verify_Eviction_AFlaggedOrKickedSubject_SurvivesAFloodOfScoredConnections()
        {
            var s = FpKit.Defaults(AntiCheatMode.Enforce);
            s.MaxSubjects = 64;
            AntiCheatEngine e = Enforcing(out FpEnforcement enf, s);
            for (int r = 0; r < 5; r++)
            {
                e.Report(FpKit.Impossible("acct:decided", 77));
                clock.Advance(1000);
            }
            Assert.AreEqual(1, enf.Kicks);
            // ten thousand other connections each earn one impossible request (a score, no flag): the cost of washing a UNFLAGGED record out is one connection per table slot
            for (int c = 0; c < 10_000; c++)
            {
                string sub = AntiCheatSubject.ForConnection(5000 + c);
                e.Report(FpKit.Impossible(sub, 5000 + c));
                clock.Advance(10);
            }
            SubjectSnapshot snap = e.GetSubject("acct:decided");
            Assert.IsNotNull(snap, "a kicked subject was washed out of the ledger by throw-away connections");
            Assert.AreEqual(1, snap.Kicks);
            Assert.LessOrEqual(e.TrackedSubjects, 64);
        }

        [Test]
        public void Verify_Shadow_AtTheHub_NeverActs_WhateverTheNodesSend()
        {
            var enf = new FpEnforcement();
            var hub = new AntiCheatAggregator(FpKit.Defaults(AntiCheatMode.Shadow), enf, new FpSink(), null, null, clock.Source, () => 1_700_000_000_000L);
            IAntiCheatReporter a = hub.ForNode("a");
            IAntiCheatReporter b = hub.ForNode("b");
            for (int i = 0; i < 4000; i++)
            {
                IAntiCheatReporter n = (i & 1) == 0 ? a : b;
                string who = "acct" + (i % 40).ToString(CultureInfo.InvariantCulture);
                n.Report(FpKit.Impossible(who, 100 + i % 40));
                n.Report(new ValueBalanceEvent(who, "gold", (i % 3 == 0) ? 900_000_000L : 5));
                n.Report(new TransferEvent(who, "acct" + ((i + 1) % 40), "gold", 90_000));
                clock.Advance(700);
            }
            Assert.AreEqual(0, enf.Total, "enforcement called through the hub in Shadow mode");
            Assert.Greater(hub.Engine.Stats.Kicks + hub.Engine.Stats.Bans + hub.Engine.Stats.Flags, 20, "the traffic must produce would-be actions");
            Assert.AreEqual(0, hub.Engine.InternalErrors);
        }

        // ============================================================================================ Shadow never acts

        [Test]
        public void Verify_Shadow_NeverActs_UnderEverythingThatMakesEnforceAct_AndStillRecords()
        {
            var enf = new FpEnforcement();
            var sink = new FpSink();
            var metrics = new FpMetrics();
            AntiCheatEngine e = FpKit.Engine(clock, FpKit.Defaults(AntiCheatMode.Shadow), enf, sink, metrics);
            Assert.AreEqual(AntiCheatMode.Shadow, e.EffectiveMode);
            var rng = new SimRandom(5);
            int decisionsWithAction = 0;
            for (int i = 0; i < 20_000; i++)
            {
                string subject = (i % 7 == 0) ? AntiCheatSubject.ForConnection(i % 50) : "acct" + (i % 300).ToString(CultureInfo.InvariantCulture);
                long conn = 1000 + i % 300;
                AntiCheatDecision d;
                switch (rng.NextInt(7))
                {
                    case 0: d = e.Report(FpKit.Impossible(subject, conn)); break;
                    case 1: d = e.Report(new InputSampleEvent(subject, 100 + i, 500, 500, conn)); break;
                    case 2: d = e.Report(new ValueBalanceEvent(subject, "gold", rng.NextInt(2) == 0 ? 1_000_000_000L : 10)); break;
                    case 3: d = e.Report(new TransferEvent(subject, "acct" + rng.NextInt(300), "gold", 100_000)); break;
                    case 4: d = e.Report(new ViewClaimEvent(subject, 5000, 10, conn)); break;
                    case 5: d = e.Report(new AimSampleEvent(subject, 9000, 5, true, 10, conn)); break;
                    default: d = e.Report(new LoginEvent(subject, "ip" + (i % 40), 5, conn)); break;
                }
                if (d.Action != AntiCheatAction.None)
                    decisionsWithAction++;
                clock.Advance(rng.NextInt(2000));
            }
            AntiCheatStats st = e.Stats;
            TestContext.Progress.WriteLine("[verify] shadow: would-be flags " + st.Flags + " kicks " + st.Kicks + " bans " + st.Bans + ", evidence written " + st.EvidenceWritten + ", enforcement calls " + enf.Total);
            Assert.AreEqual(0, enf.Total, "enforcement was called in Shadow mode");
            Assert.AreEqual(0, decisionsWithAction, "a decision carried an Action in Shadow mode");
            Assert.Greater(st.Kicks + st.Bans + st.Flags, 100, "the attack mix must produce plenty of would-be actions");
            Assert.AreEqual(0, e.InternalErrors);
            foreach (EvidenceRecord r in sink.Records)
            {
                Assert.IsFalse(r.Applied, "evidence says an action was applied in Shadow mode");
                Assert.AreEqual(AntiCheatMode.Shadow, r.Mode);
                Assert.AreEqual("", r.BanId, "a ban reference was issued in Shadow mode");
            }
        }

        [Test]
        public void Verify_Shadow_ToEnforce_StartsWithAFreshBudget_NotTheBreakerTrippedByWouldBeActions()
        {
            var enf = new FpEnforcement();
            AntiCheatEngine e = FpKit.Engine(clock, FpKit.Defaults(AntiCheatMode.Shadow), enf);
            for (int c = 0; c < 31; c++)
                KickConnection(e, 100 + c); // thirty-one would-be kicks: the simulated breaker trips
            Assert.IsTrue(e.BreakerOpen, "the Shadow engine's simulated breaker tripped (that is by design)");
            Assert.AreEqual(0, enf.Total);
            clock.Advance(5 * 60_000);
            e.Mode = AntiCheatMode.Enforce; // an operator, satisfied with the calibration, switches on
            AntiCheatAction strongest = AntiCheatAction.None;
            for (int r = 0; r < 5; r++)
            {
                AntiCheatDecision d = e.Report(FpKit.Impossible("acct:realcheater", 990));
                if (d.Suggested > strongest)
                    strongest = d.Suggested;
                clock.Advance(1000);
            }
            Assert.AreEqual(AntiCheatAction.Kick, strongest, "the first real cheater after switching to Enforce is not kicked (strongest decision: " + strongest + "): the breaker that tripped on would-be actions in Shadow is still open for the rest of the hour");
        }

        [Test]
        public void Verify_Shadow_AnEvidenceSinkThatThrowsOrBlocksNothing_NeverChangesTheDecisions()
        {
            var sink = new FpSink();
            var enf = new FpEnforcement();
            AntiCheatEngine a = FpKit.Engine(clock, FpKit.Defaults(AntiCheatMode.Shadow), enf, sink);
            AntiCheatEngine b = FpKit.Engine(new AntiCheatClock(clock.NowMs), FpKit.Defaults(AntiCheatMode.Shadow), enf, null);
            var local = new SimRandom(9);
            long checksumA = 0, checksumB = 0;
            for (int i = 0; i < 3000; i++)
            {
                var ev = FpKit.Impossible("acct" + (i % 20).ToString(CultureInfo.InvariantCulture), 1000 + i % 20);
                checksumA += (int)a.Report(ev).Suggested;
                checksumB += (int)b.Report(ev).Suggested;
            }
            Assert.AreEqual(checksumA, checksumB, "evidence output must not change what the engine decides");
        }

        // ============================================================================================ Off costs one branch

        [Test]
        public void Verify_Off_CostsAVolatileReadAndABranch_NoAllocation_NoState()
        {
            var off = new AntiCheatEngine();
            var configuredThenOff = FpKit.Engine(clock, FpKit.Defaults(AntiCheatMode.Enforce), new FpEnforcement());
            configuredThenOff.Mode = AntiCheatMode.Off;
            var hub = new AntiCheatAggregator();
            var inputs = new InputSampleEvent("acct1", 100, 1, 0, 5);
            var bal = new ValueBalanceEvent("acct1", "gold", 100);
            var xfer = new TransferEvent("acct1", "acct2", "gold", 5);
            var login = new LoginEvent("acct1", "ip", 1, 5);

            Func<IAntiCheatReporter, double> bench = r =>
            {
                for (int i = 0; i < 200_000; i++)
                    r.Report(inputs);
                var sw = new Stopwatch();
                long before = FpKit.AllocatedBytes();
                sw.Start();
                const int n = 2_000_000;
                for (int i = 0; i < n; i++)
                {
                    r.Report(inputs);
                    r.Report(bal);
                    r.Report(xfer);
                    r.Report(login);
                }
                sw.Stop();
                long allocated = FpKit.AllocatedBytes() - before;
                if (before >= 0)
                    Assert.AreEqual(0, allocated, "an Off engine allocated");
                return sw.Elapsed.TotalMilliseconds * 1e6 / (n * 4.0);
            };
            double a = bench(off);
            double b = bench(configuredThenOff);
            double c = bench(hub.ForNode("n1"));
#if DEBUG
            const string build = "Debug build";
#else
            const string build = "Release build";
#endif
            TestContext.Progress.WriteLine("[verify] Off cost per Report (4-core shared container, .NET 8 JIT, " + build + "): never-configured " + a.ToString("0.0", CultureInfo.InvariantCulture) +
                " ns, configured-then-Off " + b.ToString("0.0", CultureInfo.InvariantCulture) + " ns, Off hub reporter " + c.ToString("0.0", CultureInfo.InvariantCulture) + " ns");
            double stub = bench(new FpStubReporter());
            TestContext.Progress.WriteLine("[verify] baseline: an interface call that returns the default decision costs " + stub.ToString("0.0", CultureInfo.InvariantCulture) + " ns");
            Assert.Less(a, stub * 4 + 40.0, "never-configured engine");
            Assert.Less(b, stub * 4 + 40.0, "configured-then-Off engine");
            Assert.Less(c, stub * 6 + 60.0, "Off hub reporter");
            Assert.AreEqual(0, off.Stats.Events);
            Assert.AreEqual(0, configuredThenOff.Stats.Events);
            Assert.AreEqual(0, off.TrackedSubjects);
            Assert.AreEqual(0, configuredThenOff.TrackedSubjects);
            Assert.AreEqual(0, configuredThenOff.InputCadence.TrackedSubjects);
        }

        // ============================================================================================ hostile numbers

        [Test]
        public void Verify_ExtremeNumbers_NeverThrow_NeverMakeANonFiniteScore_NeverGrowTheState()
        {
            double[] doubles =
            {
                double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, double.MinValue, double.Epsilon, -double.Epsilon, -0.0, 0.0, 1e-300, 1e300, -1, 1, 1e15, 4000, 1e7,
            };
            long[] longs = { long.MinValue, long.MinValue + 1, -1, 0, 1, int.MaxValue, long.MaxValue / 2, long.MaxValue - 1, long.MaxValue };
            int[] ints = { int.MinValue, -1, 0, 1, 19, 20, 21, 90, 1_000_000, int.MaxValue };
            string[] subjects = { "acctx", "conn:1", new string('s', 1000), "a\u0000b", "\ud83d" };
            var metrics = new FpMetrics();
            AntiCheatEngine e = Enforcing(out FpEnforcement enf, null, metrics);
            long tick = 0;
            foreach (string sub in subjects)
            {
                foreach (long l in longs)
                {
                    foreach (int iv in ints)
                    {
                        e.Report(new InputSampleEvent(sub, l, iv, iv, 5));
                        e.Report(new InputSampleEvent(sub, ++tick, iv, iv, l));
                        e.Report(new InvalidRequestEvent(sub, "r", InvalidRequestTier.Impossible, iv, l, l));
                    }
                    e.Report(new ValueCreatedEvent("src", "gold", l, sub));
                    e.Report(new ValueBalanceEvent(sub, "gold", l));
                    e.Report(new TransferEvent(sub, "acctz", "gold", l));
                    e.Report(new TransferEvent("acctz", sub, "gold", l));
                    e.Report(new LoginEvent(sub, "ip", l, l));
                }
                foreach (double a in doubles)
                {
                    foreach (double b in doubles)
                    {
                        e.Report(new ViewClaimEvent(sub, a, b, 5));
                        e.Report(new AimSampleEvent(sub, a, b, true, a, 5));
                        e.Report(new AimSampleEvent(sub, b, a, false, b, 5));
                    }
                }
                clock.Advance(1000);
            }
            Assert.AreEqual(0, e.InternalErrors, "a hostile number made the engine throw");
            foreach (SubjectSnapshot sn in e.Top(1000))
            {
                Assert.IsFalse(double.IsNaN(sn.TotalScore) || double.IsInfinity(sn.TotalScore) || sn.TotalScore < 0, "score of " + sn.Subject + " = " + sn.TotalScore);
                foreach (double x in sn.Scores)
                    Assert.IsFalse(double.IsNaN(x) || double.IsInfinity(x) || x < 0);
            }
            Assert.LessOrEqual(e.TrackedSubjects, e.Settings.MaxSubjects);
            foreach (EvidenceRecord r in e.GetEvidence("acctx"))
            {
                Assert.IsFalse(r.Json.IndexOf('\n') >= 0 || r.Json.IndexOf('\r') >= 0, "a raw newline in an evidence line");
                Assert.LessOrEqual(r.Json.Length, e.Settings.EvidenceLineMaxChars);
            }
        }

        [Test]
        public void Verify_Saturation_HugeTransfersCannotMakeAnHonestSenderLookLikeAMinter()
        {
            // a sender whose recorded "sent" saturates must not turn into a huge positive "unexplained" at the next balance
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            e.Report(new LoginEvent("whale", "ip-w", 50 * 86400L, 80));
            e.Report(new ValueBalanceEvent("whale", "gold", 1000));
            clock.Advance(30_000);
            e.Report(new TransferEvent("whale", "x1", "gold", long.MaxValue));
            e.Report(new TransferEvent("whale", "x2", "gold", long.MaxValue));
            AntiCheatDecision d = e.Report(new ValueBalanceEvent("whale", "gold", 900));
            Assert.AreEqual(AntiCheatAction.None, d.Suggested, "saturating arithmetic turned two absurd outgoing transfers into a 'large unexplained rise'");
        }

        // ============================================================================================ clock

        private sealed class DisorderedClock
        {
            private long t;
            private int flip;

            public DisorderedClock(long start)
            {
                t = start;
            }

            // two threads that read the clock one millisecond apart and take the subject's lock in the other order look like this to the engine
            public long Read()
            {
                flip++;
                if ((flip & 1) == 1)
                    return t + 1;
                long v = t;
                t += 1;
                return v;
            }
        }

        [Test]
        public void Verify_Clock_DisorderedTimestamps_CostTheCapAtMostOneExtraWindow()
        {
            var dc = new DisorderedClock(100_000_000);
            var enf = new FpEnforcement();
            AntiCheatEngine e = new AntiCheatEngine(FpKit.Defaults(AntiCheatMode.Enforce), enf, null, null, null, dc.Read, () => 1_700_000_000_000L);
            // 1000 impossible requests inside about a second of clock time: the cap is 12 points per minute, so the score must stay near 12 and the subject must not be banned
            for (int i = 0; i < 1000; i++)
                e.Report(FpKit.Impossible("acct:flooder", 1234));
            SubjectSnapshot snap = e.GetSubject("acct:flooder");
            double score = snap == null ? 0 : snap.ScoreOf(ScoreComponent.InvalidImpossible);
            TestContext.Progress.WriteLine("[verify] disordered clock: score after 1000 requests in ~1 s = " + score.ToString("0.0", CultureInfo.InvariantCulture) + " (cap 12 per minute), kicks " + enf.Kicks + ", flags " + enf.Flags + ", bans " + enf.Bans);
            Assert.LessOrEqual(score, 14.0, "timestamps that go back by one millisecond again and again must not keep restarting the per-minute accrual window");
        }

        // ============================================================================================ concurrency

        [Test]
        public void Verify_Concurrency_ThirtyTwoThreadsHammerOneSubject_OneKick_ScoreWithinCap_NoErrors()
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            var go = new ManualResetEventSlim(false);
            var threads = new Thread[32];
            int failures = 0;
            for (int t = 0; t < threads.Length; t++)
            {
                int id = t;
                threads[t] = new Thread(() =>
                {
                    go.Wait();
                    try
                    {
                        for (int i = 0; i < 400; i++)
                        {
                            e.Report(FpKit.Impossible("acct:shared", 4242));
                            if (id == 0 && i % 10 == 0)
                                clock.Advance(500);
                        }
                    }
                    catch (Exception)
                    {
                        Interlocked.Increment(ref failures);
                    }
                });
                threads[t].Start();
            }
            go.Set();
            foreach (Thread t in threads)
                Assert.IsTrue(t.Join(60_000));
            Assert.AreEqual(0, failures);
            Assert.AreEqual(0, e.InternalErrors);
            Assert.AreEqual(1, enf.Kicks, "the subject cooldown must let exactly one automatic kick through");
            Assert.AreEqual(0, enf.Bans);
            SubjectSnapshot snap = e.GetSubject("acct:shared");
            Assert.LessOrEqual(snap.ScoreOf(ScoreComponent.InvalidImpossible), 80.0 + 1e-9);
        }

        [Test]
        public void Verify_Concurrency_EvictionChurn_ModeToggles_OperatorCalls_AndReaders_NeverBreakAnything()
        {
            var s = FpKit.Defaults(AntiCheatMode.Enforce);
            s.MaxSubjects = 64;
            s.MaxMuleNodes = 64;
            AntiCheatEngine e = Enforcing(out FpEnforcement enf, s);
            var stop = new ManualResetEventSlim(false);
            var errors = new List<string>();
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    var rng = new SimRandom((ulong)(100 + id));
                    try
                    {
                        while (!stop.IsSet)
                        {
                            string sub = "acct" + rng.NextInt(400).ToString(CultureInfo.InvariantCulture);
                            switch (rng.NextInt(12))
                            {
                                case 0: e.Report(FpKit.Impossible(sub, 1 + rng.NextInt(400))); break;
                                case 1: e.Report(new InputSampleEvent(sub, rng.NextInt(100_000), rng.NextInt(100), rng.NextInt(100), 5)); break;
                                case 2: e.Report(new ValueBalanceEvent(sub, "gold", rng.NextInt(1_000_000))); break;
                                case 3: e.Report(new ValueCreatedEvent("loot", "gold", rng.NextInt(1000) + 1, sub)); break;
                                case 4: e.Report(new TransferEvent(sub, "acct" + rng.NextInt(400), "gold", rng.NextInt(100_000) + 1)); break;
                                case 5: e.Report(new LoginEvent(sub, "ip" + rng.NextInt(50), rng.NextInt(100_000), 5 + rng.NextInt(1000))); break;
                                case 6: e.Report(new ViewClaimEvent(sub, rng.NextInt(1000), rng.NextInt(300), 5)); break;
                                case 7: e.Report(new AimSampleEvent(sub, rng.NextInt(6000), rng.NextInt(80), rng.Chance(0.5), rng.NextInt(300), 5)); break;
                                case 8: e.GetSubject(sub); e.GetEvidence(sub); break;
                                case 9: e.Top(5); break;
                                case 10: e.OperatorClear(sub, "op"); break;
                                default:
                                    if (id == 0)
                                        e.Mode = (AntiCheatMode)rng.NextInt(3);
                                    break;
                            }
                            if (id == 1 && rng.NextInt(100) == 0)
                                clock.Advance(rng.NextInt(5000));
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (errors)
                            errors.Add(ex.GetType().Name + ": " + ex.Message);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            Thread.Sleep(2500);
            stop.Set();
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(30_000), "a thread did not stop: deadlock?");
            Assert.AreEqual(0, errors.Count, string.Join("; ", errors));
            Assert.AreEqual(0, e.InternalErrors);
            Assert.LessOrEqual(e.TrackedSubjects, 64);
            Assert.LessOrEqual(e.InputCadence.TrackedSubjects, 64);
            Assert.LessOrEqual(e.Mules.TrackedSubjects, 64);
        }

        // ============================================================================================ cadence: how little can a cheater get away with

        [TestCase(1.05, 120)]
        [TestCase(1.02, 300)]
        [TestCase(1.01, 600)]
        [TestCase(1.005, 3600)]
        public void Verify_Cadence_ASpeedHackerConsumingMoreThanTheTickRate_IsFlaggedWithinTheTime(double ratio, int withinSeconds)
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            long tick = 5000;
            double carry = 0;
            long flaggedAtSec = -1;
            for (int sec = 1; sec <= withinSeconds && flaggedAtSec < 0; sec++)
            {
                tick += 30;
                carry += 30 * ratio;
                int consumed = (int)carry;
                carry -= consumed;
                clock.Advance(1000);
                e.Report(new InputSampleEvent("acct:fast", tick, consumed, 0, 9));
                if (Flagged(enf, "acct:fast"))
                    flaggedAtSec = sec;
            }
            TestContext.Progress.WriteLine("[verify] speed hack x" + ratio.ToString(CultureInfo.InvariantCulture) + ": flagged after " + flaggedAtSec + " s (1 Hz samples)");
            Assert.GreaterOrEqual(flaggedAtSec, 0, "a client that moves " + ((ratio - 1) * 100).ToString("0.#", CultureInfo.InvariantCulture) + " percent faster than the tick rate was not flagged in " + withinSeconds + " s");
        }

        [Test]
        public void Verify_Cadence_AnInputFloodFromManyAccountsAtOnce_EachIsJudgedAlone_AndNoneEvictsAnother()
        {
            // 200 cheaters and 200 honest players inside a table that holds 4096: the cheaters are caught, no honest player is flagged
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            long tick = 1000;
            for (int sec = 1; sec <= 120; sec++)
            {
                tick += 30;
                clock.Advance(1000);
                for (int p = 0; p < 400; p++)
                {
                    bool cheater = p < 200;
                    e.Report(new InputSampleEvent("acct" + p.ToString(CultureInfo.InvariantCulture), tick, cheater ? 60 : 30, 0, 100 + p));
                }
            }
            int caught = 0, framed = 0;
            foreach (KeyValuePair<string, string> kv in enf.FlaggedSubjects())
            {
                int idx = int.Parse(kv.Key.Substring(4), CultureInfo.InvariantCulture);
                if (idx < 200)
                    caught++;
                else
                    framed++;
            }
            Assert.AreEqual(0, framed, "an honest player was flagged because others cheated");
            Assert.AreEqual(200, caught, "every one of the 200 speed hackers must be flagged");
        }

        // ============================================================================================ reconnecting

        [Test]
        public void Verify_Reconnecting_DoesNotWipeAnAccountsScoreOrItsKickHistory()
        {
            AntiCheatEngine e = Enforcing(out FpEnforcement enf);
            string who = "acct:reconnecter";
            long conn = 1000;
            int kicks = 0, bans = 0;
            for (int i = 0; i < 1200 && bans == 0; i++)
            {
                if (i % 40 == 0)
                {
                    conn++; // a new connection after every kick or drop: the account key stays
                    e.Report(new LoginEvent(who, "ip-r" + (i % 5), 100, conn));
                }
                AntiCheatDecision d = e.Report(FpKit.Impossible(who, conn));
                if (d.Suggested == AntiCheatAction.Kick)
                    kicks++;
                if (d.Suggested == AntiCheatAction.TempBan)
                    bans++;
                clock.Advance(3000);
            }
            Assert.AreEqual(1, kicks, "one kick");
            Assert.AreEqual(1, bans, "and, because the abuse continued across reconnects, a ban after the kick");
            Assert.AreEqual(kicks, enf.Kicks);
            Assert.AreEqual(bans, enf.Bans);
        }
    }
}
#endif
