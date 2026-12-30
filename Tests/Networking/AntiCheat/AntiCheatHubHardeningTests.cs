#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The hub side under attack and under honest load: a connection key is only ever used with the node it came from, a node's own cap is checked before the hub-wide one (so the node that asks too much is
    /// the one that is named and downgraded), a node cannot use up the hub-wide kick budget either, the caps hold when many threads race for them, and an honest population reported through several nodes
    /// (with the input samples summarised to one a second, as a node would forward them) produces no decision, no dropped report and no alarm.
    /// </summary>
    public class AntiCheatHubHardeningTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(45_000_000);

        private AntiCheatAggregator Hub(AntiCheatSettings s = null, AcEnforcement enf = null, AcSink sink = null, AcMetrics m = null, AcLog log = null, Func<string, string, bool> hosts = null)
            => new AntiCheatAggregator(s ?? AcKit.Settings(AntiCheatMode.Enforce), enf, sink, m, log, clock.Source, () => 1_700_000_000_000L + clock.NowMs, hosts, hosts == null);

        // reports impossible requests (5 s apart) until the decision is at least `until`, from one node. A kick needs five of them and a ban about thirty (the points that can be earned per minute are capped), so the
        // loop gives up after that many: a node that is being refused must not make the virtual hour pass
        private AntiCheatDecision Drive(AntiCheatAggregator hub, string node, string subject, long conn, AntiCheatAction until, int max = 0)
        {
            if (max <= 0)
                max = until >= AntiCheatAction.TempBan ? 40 : 10;
            AntiCheatDecision last = AntiCheatDecision.None;
            for (int i = 0; i < max; i++)
            {
                clock.Advance(5_000);
                last = hub.Report(node, AcKit.Impossible(subject, conn));
                if (last.Suggested >= until)
                    break;
            }
            return last;
        }

        // Cheaters that carry on regardless: every (node, subject) reports one impossible request every five seconds, side by side, for `minutes` of virtual time. Each is kicked after about half a minute and, because the
        // abuse never stops, banned as soon as the 10 minute subject cooldown after the kick has passed. Side by side, so that several bans cost a fraction of the hour the caps are counted in.
        private void Persist(AntiCheatAggregator hub, (string node, string subject, long conn)[] actors, int minutes)
        {
            for (int step = 0; step < minutes * 12; step++)
            {
                clock.Advance(5_000);
                foreach ((string node, string subject, long conn) in actors)
                    hub.Report(node, AcKit.Impossible(subject, conn));
            }
        }

        // ============================================================================================ connection keys belong to their node

        [Test]
        public void AConnectionKeyReportedByOneNode_IsNeverSentToAnother_TheKickBecomesAFlagInstead()
        {
            var enf = new AcEnforcement();
            AntiCheatAggregator hub = Hub(null, enf);
            hub.Report("node-a", new LoginEvent("p", "addr", 9999, 7)); // node A knows the player as its connection 7
            hub.Report("node-b", new ValueBalanceEvent("p", "gold", 0)); // node B reports a balance: it carries no connection key
            clock.Advance(10_000);
            AntiCheatDecision d = hub.Report("node-b", new ValueBalanceEvent("p", "gold", 1_000_000)); // large unexplained value: the rules want a kick
            Assert.AreEqual(DetectorId.SourceLedger, d.Detector);
            Assert.AreEqual(AntiCheatAction.Flag, d.Suggested, "node B never told the hub which connection this player is on: a kick would have to guess, and connection 7 of node B is somebody else");
            Assert.AreEqual(0, enf.KickCount, "nobody was kicked");
            Assert.AreEqual(1, enf.FlagCount, "the flag is a human's work item");

            // now node B reports its own connection: the next kick goes to that one, on that node
            hub.Report("node-b", new LoginEvent("p", "addr", 9999, 3));
            clock.Advance(10_000);
            d = hub.Report("node-b", new ValueBalanceEvent("p", "gold", 2_000_000));
            Assert.AreEqual(AntiCheatAction.Kick, d.Action);
            Assert.AreEqual(1, enf.KickCount);
            Assert.AreEqual("node-b", enf.Kicks[0].Origin);
            Assert.AreEqual(3, enf.Kicks[0].ConnKey, "node B's own key, never node A's 7");

            // and the other way round: the player is on node A (connection 7) and then on node B (connection 3); a keyless finding that reaches the hub through A afterwards must not be sent to A with B's number
            hub.Report("node-a", new LoginEvent("p2", "addr2", 9999, 7));
            hub.Report("node-b", new LoginEvent("p2", "addr2", 9999, 3));
            hub.Report("node-a", new ValueBalanceEvent("p2", "gold", 0));
            clock.Advance(10_000);
            int kicksBefore = enf.KickCount;
            d = hub.Report("node-a", new ValueBalanceEvent("p2", "gold", 1_000_000));
            Assert.AreEqual(AntiCheatAction.Flag, d.Suggested, "node A's connection is not the one the hub remembers: forgotten, not guessed");
            Assert.AreEqual(kicksBefore, enf.KickCount);
        }

        [Test]
        public void ABanThatIsSwitchedOff_BecomesAKickOnlyWhenThereIsAConnectionToKick()
        {
            // bans are off (a cap of zero) and the policy turns a ban into a kick: that kick needs a connection key like any other, never "connection 0"
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxAutoBansPerHour = 0;
            AntiCheatAggregator hub = Hub(s, enf);
            hub.Report("node-a", new LoginEvent("w", "addr", 9999, 7));
            hub.Report("node-a", new ValueBalanceEvent("w", "gold", 0));
            clock.Advance(10_000);
            Assert.AreEqual(AntiCheatAction.Kick, hub.Report("node-a", new ValueBalanceEvent("w", "gold", 1_000_000)).Action, "a first large creation: a kick, with the key node A reported");
            Assert.AreEqual(7, enf.Kicks[0].ConnKey);
            clock.Advance(20 * 60_000); // the flag and subject cooldowns have passed; the player is now known through node B, which never said which connection
            hub.Report("node-b", new ValueBalanceEvent("w", "gold", 1_000_000));
            clock.Advance(10_000);
            AntiCheatDecision d = hub.Report("node-b", new ValueBalanceEvent("w", "gold", 5_000_000));
            Assert.AreEqual(AntiCheatAction.Flag, d.Suggested, "the ban the rules want is switched off, the kick it falls back to has no connection on node B: a flag");
            Assert.AreEqual(1, enf.KickCount, "no kick was sent to a connection nobody named");
            Assert.AreEqual(0, enf.BanCount);
            foreach (AcEnforcement.KickCall k in enf.Kicks)
                Assert.AreNotEqual(0L, k.ConnKey);
        }

        [Test]
        public void TheSameNodeKeepsItsKey_AndASingleProcessEngineIsUnchanged()
        {
            var enf = new AcEnforcement();
            AntiCheatAggregator hub = Hub(null, enf);
            hub.Report("node-a", new LoginEvent("q", "addr", 9999, 9));
            hub.Report("node-a", new ValueBalanceEvent("q", "gold", 0));
            clock.Advance(10_000);
            hub.Report("node-a", new ValueBalanceEvent("q", "gold", 1_000_000));
            Assert.AreEqual(1, enf.KickCount, "the node that reported the login is the node that gets the kick");
            Assert.AreEqual(9, enf.Kicks[0].ConnKey);

            var enf2 = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf2);
            e.Report(new LoginEvent("r", "addr", 9999, 4));
            e.Report(new ValueBalanceEvent("r", "gold", 0));
            clock.Advance(10_000);
            e.Report(new ValueBalanceEvent("r", "gold", 1_000_000));
            Assert.AreEqual(1, enf2.KickCount);
            Assert.AreEqual(4, enf2.Kicks[0].ConnKey);
            Assert.IsNull(enf2.Kicks[0].Origin);
        }

        // ============================================================================================ node caps are checked first

        [Test]
        public void WithTheDefaultCaps_AHostileNodeIsNamedAndDowngraded_ItDoesNotTripTheBreakerForEveryone()
        {
            var enf = new AcEnforcement();
            var m = new AcMetrics();
            var log = new AcLog();
            AntiCheatAggregator hub = Hub(null, enf, null, m, log); // defaults: three automatic bans per hour for the hub AND for one node
            Persist(hub, new[] { ("evil", "victim-0", 100L), ("evil", "victim-1", 101L), ("evil", "victim-2", 102L), ("evil", "victim-3", 103L) }, 14);
            Assert.AreEqual(4, enf.KickCount, "all four were kicked first");
            Assert.AreEqual(3, enf.BanCount, "never more than the node cap");
            Assert.IsTrue(hub.GetNodeStats("evil").Tripped, "the node that asked too much is the one that is named");
            Assert.AreEqual(1.0, m.Value("sm_anticheat_node_trips_total"), "the node alarm");
            Assert.AreEqual(0.0, m.Value("sm_anticheat_breaker_trips_total"), "and the breaker that stops EVERY node was not tripped by one node asking");
            Assert.IsFalse(hub.Engine.BreakerOpen);
            Assert.IsTrue(log.Contains("ALARM: a node exceeded its cap"));
            Assert.IsTrue(log.Contains("node=evil"), "the alarm names the node");
        }

        [Test]
        public void TheHubWideBudgetStillApplies_ToTheNodesThatStayInsideTheirOwn()
        {
            var enf = new AcEnforcement();
            var m = new AcMetrics();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxAutoBansPerHour = 4;
            s.NodeMaxAutoBansPerHour = 3;
            AntiCheatAggregator hub = Hub(s, enf, null, m);
            // two nodes, two persistent cheaters each, and a fifth cheater on node one
            var actors = new[] { ("n1", "n1-v0", 100L), ("n2", "n2-v0", 200L), ("n1", "n1-v1", 101L), ("n2", "n2-v1", 201L) };
            Persist(hub, actors, 12);
            Assert.AreEqual(4, enf.BanCount, "two nodes, two bans each: inside every node cap and exactly the hub budget");
            Assert.IsFalse(hub.GetNodeStats("n1").Tripped);
            Assert.IsFalse(hub.GetNodeStats("n2").Tripped);
            Persist(hub, new[] { ("n1", "n1-extra", 300L) }, 14);
            Assert.AreEqual(4, enf.BanCount, "the fifth is over the hub-wide budget");
            Assert.IsTrue(hub.Engine.BreakerOpen, "that is the process breaker's job, and it names nobody");
            Assert.IsFalse(hub.GetNodeStats("n1").Tripped, "n1 stayed inside its own cap");
            Assert.AreEqual(1.0, m.Value("sm_anticheat_breaker_trips_total"));
            Assert.AreEqual(0.0, m.Value("sm_anticheat_node_trips_total"));
        }

        // ============================================================================================ the per-node kick cap

        [Test]
        public void ANodeCannotUseUpTheHubWideKickBudget_ItIsDowngradedAtItsOwnCap()
        {
            var enf = new AcEnforcement();
            var m = new AcMetrics();
            AntiCheatAggregator hub = Hub(null, enf, null, m); // defaults: 30 kicks per hour for the hub, 10 for one node
            for (int i = 0; i < 60; i++)
                Drive(hub, "chatty", "c" + i, 100 + i, AntiCheatAction.Kick);
            Assert.AreEqual(10, enf.KickCount, "the node's own kick cap");
            Assert.IsTrue(hub.GetNodeStats("chatty").Tripped);
            Assert.AreEqual(10, hub.GetNodeStats("chatty").AutoKicksLastHour);
            Assert.AreEqual(1.0, m.Value("sm_anticheat_node_trips_total"));
            Assert.AreEqual(0.0, m.Value("sm_anticheat_breaker_trips_total"), "the process breaker never saw it");
            Assert.IsFalse(hub.Engine.BreakerOpen);

            // an honest node is untouched: it can still kick, and it can still ban
            AntiCheatDecision d = Drive(hub, "quiet", "q0", 7, AntiCheatAction.Kick);
            Assert.AreEqual(AntiCheatAction.Kick, d.Action);
            Assert.AreEqual(11, enf.KickCount);
            Assert.AreEqual("quiet", enf.Kicks[10].Origin);
            Assert.IsFalse(hub.GetNodeStats("quiet").Tripped);
        }

        [Test]
        public void ACapOfZeroKicksPerNode_SwitchesKicksFromNodesOff_WithoutTrippingAnything()
        {
            var enf = new AcEnforcement();
            var m = new AcMetrics();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.NodeMaxAutoKicksPerHour = 0;
            AntiCheatAggregator hub = Hub(s, enf, null, m);
            AntiCheatDecision d = Drive(hub, "n", "z", 9, AntiCheatAction.Kick);
            Assert.Less((int)d.Suggested, (int)AntiCheatAction.Kick, "a flag at most");
            Assert.GreaterOrEqual(enf.FlagCount, 1);
            Assert.AreEqual(0, enf.KickCount);
            Assert.AreEqual(0, enf.BanCount);
            Assert.IsFalse(hub.GetNodeStats("n").Tripped, "switched off is not tripped");
            Assert.IsFalse(hub.Engine.BreakerOpen);
            Assert.Greater(m.Sum("sm_anticheat_downgraded_total", "reason=\"disabled\""), 0);
        }

        [Test]
        public void ATrippedNodeForKicks_IsRestoredByTheOperator()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.NodeMaxAutoKicksPerHour = 2;
            AntiCheatAggregator hub = Hub(s, enf);
            for (int i = 0; i < 4; i++)
                Drive(hub, "n", "k" + i, 10 + i, AntiCheatAction.Kick);
            Assert.AreEqual(2, enf.KickCount);
            Assert.IsTrue(hub.GetNodeStats("n").Tripped);
            Assert.IsTrue(hub.ResetNode("n", "op-eve"));
            Assert.IsFalse(hub.GetNodeStats("n").Tripped);
            Assert.AreEqual(0, hub.GetNodeStats("n").AutoKicksLastHour, "the reset forgets the hour");
            Drive(hub, "n", "k9", 99, AntiCheatAction.Kick);
            Assert.AreEqual(3, enf.KickCount);
        }

        // ============================================================================================ races

        [Test]
        public void TheNodeCaps_HoldExactly_WhenManyThreadsRaceForThem()
        {
            for (int round = 0; round < 20; round++)
            {
                var local = new AntiCheatClock(1_000_000);
                var enf = new AcEnforcement();
                var s = AcKit.Settings(AntiCheatMode.Enforce);
                s.RequireKickBeforeBan = false;
                s.SubjectActionCooldownMs = 0;
                s.KickCooldownMs = 0;
                s.BanCooldownMs = 0;
                s.InvalidMaxPointsPerMinute = 100_000;
                s.MaxAutoBansPerHour = 1000;
                s.MaxAutoKicksPerHour = 1000;
                var hub = new AntiCheatAggregator(s, enf, null, null, null, local.Source, () => 1_700_000_000_000L, null, true);
                var start = new Barrier(16);
                var tasks = new Task[16];
                for (int t = 0; t < tasks.Length; t++)
                {
                    int id = t;
                    tasks[t] = Task.Factory.StartNew(() =>
                    {
                        start.SignalAndWait();
                        for (int k = 0; k < 60; k++)
                            hub.Report("evil", AcKit.Impossible("racer-" + id + "-" + (k % 4), 1000 + id)); // 80 points each: ban level at once
                    }, TaskCreationOptions.LongRunning);
                }
                Assert.IsTrue(Task.WaitAll(tasks, 60_000));
                Assert.LessOrEqual(enf.BanCount, s.NodeMaxAutoBansPerHour, "round " + round + ": never more bans than the node's cap");
                Assert.LessOrEqual(enf.KickCount, s.NodeMaxAutoKicksPerHour, "round " + round);
                Assert.AreEqual(enf.BanCount, hub.GetNodeStats("evil").AutoBansLastHour, "round " + round);
                Assert.IsTrue(hub.GetNodeStats("evil").Tripped);
                Assert.AreEqual(0, hub.Engine.InternalErrors);
            }
        }

        // ============================================================================================ honest and hostile traffic through the hub

        // sends each simulated player's events to the node it is hosted on (a transfer is judged by its sender, like the hub does)
        private sealed class NodeRouter : IAntiCheatReporter
        {
            private readonly IAntiCheatReporter[] nodes;

            public NodeRouter(AntiCheatAggregator hub, int count)
            {
                nodes = new IAntiCheatReporter[count];
                for (int i = 0; i < count; i++)
                    nodes[i] = hub.ForNode("node-" + i);
            }

            private IAntiCheatReporter For(string subject)
            {
                uint h = 2166136261;
                foreach (char c in subject ?? "")
                    h = (h ^ c) * 16777619;
                return nodes[h % (uint)nodes.Length];
            }

            public AntiCheatDecision Report(in InvalidRequestEvent e) => For(e.Subject).Report(e);
            public AntiCheatDecision Report(in InputSampleEvent e) => For(e.Subject).Report(e);
            public AntiCheatDecision Report(in ViewClaimEvent e) => For(e.Subject).Report(e);
            public AntiCheatDecision Report(in AimSampleEvent e) => For(e.Subject).Report(e);
            public AntiCheatDecision Report(in ValueCreatedEvent e) => For(e.Subject).Report(e);
            public AntiCheatDecision Report(in ValueBalanceEvent e) => For(e.Subject).Report(e);
            public AntiCheatDecision Report(in TransferEvent e) => For(e.From).Report(e);
            public AntiCheatDecision Report(in LoginEvent e) => For(e.Subject).Report(e);
        }

        [Test]
        public void AnHonestPopulation_ReportedThroughEightNodes_WithSummarisedInput_IsClean_NothingDropped_NoAlarm()
        {
            var enf = new AcEnforcement();
            var m = new AcMetrics();
            AntiCheatAggregator hub = Hub(null, enf, null, m); // Enforce, default settings, default per-node event budget
            var tally = new DecisionTally(new NodeRouter(hub, 8));
            var profile = new HonestProfile { InputSampleEveryTicks = 30 };
            SimulationTotals t = new HonestTrafficSimulator(2000, 81, profile).Run(tally, clock, 90_000);
            Assert.Greater(t.Events, 500_000);
            Assert.Greater(t.InvalidSkewed, 20_000, "the patch window was in the run");
            Assert.AreEqual(0, tally.TotalSuggested, "not one would-be flag, kick or ban");
            Assert.AreEqual(0, enf.Total, "the enforcement was never called");
            Assert.AreEqual(0.0, m.Sum("sm_anticheat_node_events_dropped_total"), "one input sample a second keeps every node inside the hub's events-per-second budget");
            Assert.AreEqual(0.0, m.Value("sm_anticheat_node_trips_total"));
            Assert.AreEqual(0.0, m.Value("sm_anticheat_breaker_trips_total"));
            Assert.AreEqual(0, hub.Engine.InternalErrors);
            Assert.AreEqual(0, hub.Engine.Stats.Ignored);
            Assert.AreEqual(8, hub.TrackedNodes);
            long accepted = 0;
            for (int i = 0; i < 8; i++)
                accepted += hub.GetNodeStats("node-" + i).Accepted;
            Assert.AreEqual(t.Events, accepted, "every event of the run reached the engine");
        }

        [Test]
        public void TheModelledCheats_AreDetectedThroughTheHub_AndAttributedToTheReportingNode()
        {
            var enf = new AcEnforcement();
            var sink = new AcSink();
            AntiCheatAggregator hub = Hub(null, enf, sink);
            IAntiCheatReporter node = hub.ForNode("city-1");
            Assert.GreaterOrEqual(CheatScenarios.SpeedHack(node, clock, "hub-speed", 11, 30), 0, "speed-hack style input flooding");
            Assert.GreaterOrEqual(CheatScenarios.MaxRewindClaims(node, clock, "hub-rewind", 12, 60), 0, "max-rewind claims");
            Assert.GreaterOrEqual(CheatScenarios.AimBot(node, clock, "hub-aim", 13, 400), 0, "aim snaps");
            node.Report(new LoginEvent("hub-minter", "a", 86_400L * 30, 14));
            Assert.AreEqual(0, CheatScenarios.CurrencyMinting(node, clock, "hub-minter", "gold", 5_000, 400_000, 2), "currency minting");
            Assert.GreaterOrEqual(CheatScenarios.MuleFunnel(node, clock, "hub-main", 20, 3, 4000), 8, "mule funnel");
            Assert.AreEqual(4, CheatScenarios.MuleChain(node, clock, "hub-chain-", 6, 30_000));
            Assert.GreaterOrEqual(CheatScenarios.ImpossibleFuzzer(node, clock, "hub-fuzz", 15, 60, 1, 1, 1000), 0);

            foreach (string cheater in new[] { "hub-speed", "hub-rewind", "hub-aim" })
                Assert.IsTrue(enf.Flags.Exists(f => f.Subject == cheater), cheater + " was flagged for a human");
            Assert.GreaterOrEqual(enf.KickCount, 2, "the minter and the fuzzer were kicked");
            foreach (AcEnforcement.KickCall k in enf.Kicks)
                Assert.AreEqual("city-1", k.Origin, "a kick goes to the node that reported the subject");
            Assert.IsFalse(hub.GetNodeStats("city-1").Tripped, "a handful of cheaters is not a hostile node");
            foreach (EvidenceRecord r in sink.Snapshot())
            {
                Assert.AreEqual("city-1", r.Origin);
                Assert.IsTrue(AcJson.TryParse(r.Json, out _, out string err), err);
            }
        }
    }
}
#endif
