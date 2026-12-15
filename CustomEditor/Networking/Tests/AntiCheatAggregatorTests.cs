#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The hub side: scores merged across nodes, and a hostile node that cannot mass-ban accounts.</summary>
    public class AntiCheatAggregatorTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(40_000_000);

        private AntiCheatAggregator Hub(AntiCheatSettings s = null, AcEnforcement enf = null, AcSink sink = null, AcMetrics m = null, AcLog log = null, Func<string, string, bool> hosts = null)
            => new AntiCheatAggregator(s ?? AcKit.Settings(AntiCheatMode.Enforce), enf, sink, m, log, clock.Source, () => 1_700_000_000_000L + clock.NowMs, hosts, hosts == null);

        private void Impossible(AntiCheatAggregator hub, string node, string subject, long conn, int count, long gapMs = 2_000)
        {
            for (int i = 0; i < count; i++)
            {
                clock.Advance(gapMs);
                hub.Report(node, AcKit.Impossible(subject, conn));
            }
        }

        // brings a subject to a real kick and then a real ban through one node
        private void KickThenBan(AntiCheatAggregator hub, string node, string subject, long conn)
        {
            for (int i = 0; i < 60; i++)
            {
                clock.Advance(5_000);
                if (hub.Report(node, AcKit.Impossible(subject, conn)).Suggested >= AntiCheatAction.Kick)
                    break;
            }
            for (int i = 0; i < 200; i++)
            {
                clock.Advance(5_000);
                if (hub.Report(node, AcKit.Impossible(subject, conn + 1000)).Suggested >= AntiCheatAction.TempBan)
                    break;
            }
        }

        // ============================================================================================ merging

        [Test]
        public void ScoresFromDifferentNodes_MergeIntoOneLedger_SoHoppingDoesNotResetThem()
        {
            var enf = new AcEnforcement();
            AntiCheatAggregator hub = Hub(null, enf);
            Impossible(hub, "city-1", "hopper", 11, 2);
            Assert.AreEqual(4.0, hub.Engine.GetSubject("hopper").TotalScore, 0.05);
            Impossible(hub, "dungeon-7", "hopper", 5, 3);
            SubjectSnapshot s = hub.Engine.GetSubject("hopper");
            Assert.AreEqual(10.0, s.TotalScore, 0.2, "five impossible requests, whichever node saw them");
            Assert.AreEqual("dungeon-7", s.LastOrigin);
            Assert.AreEqual(1, enf.KickCount, "the kick that the merged score earned");
            Assert.AreEqual("dungeon-7", enf.Kicks[0].Origin, "goes to the node that reported the subject last, with the connection key it knows");
            Assert.AreEqual(5, enf.Kicks[0].ConnKey);
        }

        [Test]
        public void AHostileNode_NamingAnyAccountAsTheReceiverOfFabricatedTransfers_CanAtWorstFlagIt()
        {
            // the ownership hook is asked about the GIVER of a transfer (the receiver of a mail may be offline): a node can name any account as the receiver. The mule graph can only flag, so the
            // worst it gets is a flag for a human; nothing is kicked or banned, and the node's own event budget bounds the noise
            var enf = new AcEnforcement();
            AntiCheatAggregator hub = Hub(null, enf, hosts: (node, subject) => node == "evil" && subject.StartsWith("e-", StringComparison.Ordinal));
            AntiCheatAction worst = AntiCheatAction.None;
            for (int i = 0; i < 400; i++)
            {
                clock.Advance(500);
                hub.Report("evil", new LoginEvent("e-" + i, "addr-" + i, 3600, 1000 + i));
                AntiCheatDecision d = hub.Report("evil", new TransferEvent("e-" + i, "victim", "gold", 5000));
                if (d.Suggested > worst)
                    worst = d.Suggested;
                // the same hook refuses a transfer FROM an account the node does not host
                Assert.AreEqual(AntiCheatAction.None, hub.Report("evil", new TransferEvent("not-mine-" + i, "victim", "gold", 5000)).Suggested);
            }
            Assert.AreEqual(AntiCheatAction.Flag, worst, "the victim is flagged for review: a funnel of new accounts");
            Assert.AreEqual(0, enf.KickCount);
            Assert.AreEqual(0, enf.BanCount);
            Assert.IsFalse(hub.GetNodeStats("evil").Tripped, "flags do not count against the kick and ban caps");
            Assert.AreEqual(0, hub.Engine.InternalErrors);
        }

        [Test]
        public void TheEvidence_SaysWhichNodeReported()
        {
            var sink = new AcSink();
            AntiCheatAggregator hub = Hub(null, new AcEnforcement(), sink);
            Impossible(hub, "node-a", "who", 1, 3);
            Assert.GreaterOrEqual(sink.Count, 1);
            Assert.AreEqual("node-a", AcJson.Object(sink.Snapshot()[0].Json)["origin"]);
            Assert.AreEqual("node-a", sink.Snapshot()[0].Origin);
        }

        [Test]
        public void ForNode_GivesAReporterBoundToThatNode_AndIsCached()
        {
            AntiCheatAggregator hub = Hub();
            IAntiCheatReporter a1 = hub.ForNode("a");
            Assert.AreSame(a1, hub.ForNode("a"));
            Assert.AreNotSame(a1, hub.ForNode("b"));
            a1.Report(AcKit.Impossible("x", 1));
            Assert.AreEqual("a", hub.Engine.GetSubject("x").LastOrigin);
            Assert.AreEqual(1, hub.GetNodeStats("a").Accepted);
            Assert.AreEqual(0, hub.GetNodeStats("b").Accepted);
        }

        [Test]
        public void EveryEventType_CanComeFromANode()
        {
            AntiCheatAggregator hub = Hub();
            IAntiCheatReporter r = hub.ForNode("n");
            r.Report(new LoginEvent("p", "addr", 100, 1));
            r.Report(new InputSampleEvent("p", 1, 1, 0, 1));
            r.Report(new ViewClaimEvent("p", 100, 50, 1));
            r.Report(new AimSampleEvent("p", 100, 10, true, 250, 1));
            r.Report(new ValueCreatedEvent("loot", "gold", 5, "p"));
            r.Report(new ValueBalanceEvent("p", "gold", 5));
            r.Report(new TransferEvent("p", "q", "gold", 1));
            r.Report(AcKit.Possible("p", 1));
            Assert.AreEqual(8, hub.GetNodeStats("n").Accepted);
            Assert.AreEqual(0, hub.Engine.InternalErrors);
        }

        // ============================================================================================ the per-node cap

        [Test]
        public void ANodeThatExceedsItsBanCap_HasEverythingItReportsDowngradedToFlags_AndRaisesAnAlarm()
        {
            var enf = new AcEnforcement();
            var m = new AcMetrics();
            var log = new AcLog();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.MaxAutoBansPerHour = 100; // only the node cap acts
            s.MaxAutoKicksPerHour = 100;
            AntiCheatAggregator hub = Hub(s, enf, null, m, log);
            for (int i = 0; i < 3; i++)
                KickThenBan(hub, "node-x", "x" + i, 100 + i * 10);
            Assert.AreEqual(3, enf.BanCount);
            Assert.AreEqual(3, hub.GetNodeStats("node-x").AutoBansLastHour);
            Assert.IsFalse(hub.GetNodeStats("node-x").Tripped);

            KickThenBan(hub, "node-x", "x3", 500);
            Assert.AreEqual(3, enf.BanCount, "the fourth ban from this node does not happen");
            Assert.IsTrue(hub.GetNodeStats("node-x").Tripped);
            Assert.AreEqual(1, hub.NodesTripped);
            Assert.AreEqual(1.0, m.Value("sm_anticheat_node_trips_total"), "the alarm");
            Assert.AreEqual(1.0, m.Value("sm_anticheat_nodes_tripped"));
            Assert.IsTrue(log.Contains("ALARM: a node exceeded its cap"));
            Assert.IsFalse(hub.Engine.BreakerOpen, "the process breaker is untouched: one node does not stop the others");

            // everything this node reports is now a flag, even for a brand-new cheater
            int kicksBefore = enf.KickCount;
            for (int i = 0; i < 60; i++)
            {
                clock.Advance(5_000);
                hub.Report("node-x", AcKit.Impossible("another", 900));
            }
            Assert.AreEqual(kicksBefore, enf.KickCount, "no kick from a tripped node either");
            Assert.Greater(hub.Engine.Stats.Downgraded, 0);

            // another node is not affected
            KickThenBan(hub, "node-y", "y0", 700);
            Assert.AreEqual(4, enf.BanCount, "node-y can still ban");
            Assert.IsFalse(hub.GetNodeStats("node-y").Tripped);
        }

        [Test]
        public void ATrippedNode_IsRestoredByTheOperator_OrAfterTheCooldown()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.NodeMaxAutoBansPerHour = 1;
            s.MaxAutoBansPerHour = 100;
            s.MaxAutoKicksPerHour = 100;
            AntiCheatAggregator hub = Hub(s, enf);
            KickThenBan(hub, "n", "a", 10);
            KickThenBan(hub, "n", "b", 20);
            Assert.IsTrue(hub.GetNodeStats("n").Tripped);
            Assert.IsFalse(hub.ResetNode("n", null));
            Assert.IsFalse(hub.ResetNode("n", " "));
            Assert.IsFalse(hub.ResetNode("", "op"));
            Assert.IsTrue(hub.ResetNode("n", "op-dan"));
            Assert.IsFalse(hub.GetNodeStats("n").Tripped);
            KickThenBan(hub, "n", "c", 30);
            Assert.AreEqual(2, enf.BanCount);
            KickThenBan(hub, "n", "d", 40);
            Assert.IsTrue(hub.GetNodeStats("n").Tripped);
            clock.Advance(s.NodeTripCooldownMs + 1000);
            Assert.IsFalse(hub.GetNodeStats("n").Tripped, "the cooldown ended");
        }

        [Test]
        public void AHostileNode_ReportingAThousandFakeAccounts_CannotMassBan_TheCapsHoldTheDamage()
        {
            var enf = new AcEnforcement();
            var m = new AcMetrics();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            // the worst case for the defender: every softer control is OFF, only the caps remain
            s.RequireKickBeforeBan = false;
            s.SubjectActionCooldownMs = 0;
            s.KickCooldownMs = 0;
            s.BanCooldownMs = 0;
            AntiCheatAggregator hub = Hub(s, enf, null, m);
            // all inside one hour of virtual time: the caps are per hour
            for (int account = 0; account < 1000; account++)
            {
                for (int k = 0; k < 40; k++)
                {
                    clock.Advance(50);
                    hub.Report("evil-node", AcKit.Impossible("victim-" + account, 1000 + account));
                }
            }
            Assert.Less(clock.NowMs - 40_000_000, AcKit.Hour, "the whole attack fits in one hour");
            Assert.LessOrEqual(enf.BanCount, s.NodeMaxAutoBansPerHour, "no more bans than the node cap: three accounts at the very most");
            Assert.LessOrEqual(enf.KickCount, s.MaxAutoKicksPerHour, "and no more kicks than the process cap");
            Assert.LessOrEqual(enf.BanCount + enf.KickCount, s.NodeMaxAutoBansPerHour + s.MaxAutoKicksPerHour);
            Assert.IsTrue(hub.GetNodeStats("evil-node").Tripped || hub.Engine.BreakerOpen, "an alarm is up");
            Assert.GreaterOrEqual(m.Value("sm_anticheat_node_trips_total") + m.Value("sm_anticheat_breaker_trips_total"), 1.0);
            Assert.Greater(enf.FlagCount, 100, "the rest are flags a human can review");
            Assert.AreEqual(0, hub.Engine.InternalErrors);
        }

        // ============================================================================================ admission

        [Test]
        public void ReportsAboutSubjects_TheNodeDoesNotHost_AreRefused_AndCounted()
        {
            var hosted = new HashSet<string> { "mine-1", "mine-2" };
            var m = new AcMetrics();
            AntiCheatAggregator hub = Hub(null, new AcEnforcement(), null, m, null, (node, subject) => node == "n1" && hosted.Contains(subject));
            Assert.IsTrue(hub.Report("n1", AcKit.Impossible("mine-1", 1)).IsNone);
            Assert.IsNotNull(hub.Engine.GetSubject("mine-1"));
            hub.Report("n1", AcKit.Impossible("not-mine", 1));
            hub.Report("n2", AcKit.Impossible("mine-2", 1));
            Assert.IsNull(hub.Engine.GetSubject("not-mine"), "a node cannot accuse a player it does not host");
            Assert.IsNull(hub.Engine.GetSubject("mine-2"), "nor can another node");
            Assert.AreEqual(2.0, m.Sum("sm_anticheat_node_events_dropped_total", "reason=\"foreign_subject\""));
            Assert.AreEqual(1, hub.GetNodeStats("n1").Dropped);
            // a transfer is judged by its sender
            hub.Report("n1", new TransferEvent("someone-else", "mine-1", "gold", 5));
            Assert.AreEqual(2, hub.GetNodeStats("n1").Dropped);
        }

        [Test]
        public void AFailingOwnershipHook_RefusesTheReport()
        {
            AntiCheatAggregator hub = Hub(null, null, null, null, null, (n, s) => throw new InvalidOperationException("lease table unavailable"));
            hub.Report("n", AcKit.Impossible("a", 1));
            Assert.IsNull(hub.Engine.GetSubject("a"));
            Assert.AreEqual(0, hub.Engine.InternalErrors);
        }

        [Test]
        public void ANodeThatFloods_IsRateLimited_AndTheLimitRefills()
        {
            var m = new AcMetrics();
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.NodeEventsPerSecond = 100;
            AntiCheatAggregator hub = Hub(s, null, null, m);
            for (int i = 0; i < 100_000; i++)
                hub.Report("flood", new InputSampleEvent("p" + (i % 50), i, 1, 0, 1));
            NodeStats st = hub.GetNodeStats("flood");
            Assert.LessOrEqual(st.Accepted, 200, "burst of twice the per-second rate");
            Assert.Greater(st.Dropped, 99_000);
            Assert.Greater(m.Sum("sm_anticheat_node_events_dropped_total", "reason=\"rate\""), 99_000);
            clock.Advance(1000);
            long before = st.Accepted;
            for (int i = 0; i < 100; i++)
                hub.Report("flood", new InputSampleEvent("p1", 1_000_000 + i, 1, 0, 1));
            Assert.Greater(hub.GetNodeStats("flood").Accepted, before + 90, "a second later a hundred more are accepted");
            // another node has its own budget
            hub.Report("quiet", new InputSampleEvent("q", 1, 1, 0, 1));
            Assert.AreEqual(1, hub.GetNodeStats("quiet").Accepted);
        }

        [Test]
        public void BadNodeIds_AreRefused_AndTheNodeTableIsBounded()
        {
            var m = new AcMetrics();
            var s = AcKit.Settings(AntiCheatMode.Shadow);
            s.MaxNodes = 64;
            AntiCheatAggregator hub = Hub(s, null, null, m);
            hub.Report(null, AcKit.Possible("a"));
            hub.Report("", AcKit.Possible("a"));
            hub.Report(new string('n', 49), AcKit.Possible("a"));
            Assert.AreEqual(3.0, m.Sum("sm_anticheat_node_events_dropped_total", "reason=\"bad_node\""));
            for (int i = 0; i < 100_000; i++)
                hub.Report("node-" + i, AcKit.Possible("p" + (i % 100)));
            Assert.LessOrEqual(hub.TrackedNodes, 64 + 1, "an allow-listed pool in practice; an attacker inventing ids shares one overflow slot");
            Assert.LessOrEqual(hub.Engine.TrackedSubjects, 100);
        }

        [Test]
        public void AnOffAggregator_DoesNothing_AndAShadowOneNeverActs()
        {
            var off = new AntiCheatAggregator();
            Assert.AreEqual(AntiCheatMode.Off, off.Mode);
            for (int i = 0; i < 100; i++)
                Assert.IsTrue(off.Report("n", AcKit.Impossible("a")).IsNone);
            Assert.AreEqual(0, off.Engine.TrackedSubjects);

            var enf = new AcEnforcement();
            AntiCheatAggregator shadow = Hub(AcKit.Settings(AntiCheatMode.Shadow), enf);
            Impossible(shadow, "n", "a", 1, 100);
            Assert.AreEqual(0, enf.Total);
            Assert.IsTrue(shadow.Engine.GetSubject("a").TotalScore > 10);
        }

        [Test]
        public void TheOperatorTools_WorkThroughTheEngine_AtTheHub()
        {
            var enf = new AcEnforcement();
            AntiCheatAggregator hub = Hub(null, enf);
            AntiCheatDecision d = hub.Engine.OperatorPermanentBan("acct", "op-eve", "confirmed RMT");
            Assert.IsTrue(d.Permanent);
            Assert.AreEqual(long.MaxValue, enf.Bans[0].DurationMs);
            hub.Mode = AntiCheatMode.Off;
            Assert.AreEqual(AntiCheatMode.Off, hub.Engine.Mode);
        }

        [Test]
        public void AHub_WithoutAnOriginAwareEnforcement_NeverKicks_AConnectionKeyMeansNothingWithoutItsNode()
        {
            var plain = new AcPlainEnforcement();
            AntiCheatAggregator hub = new AntiCheatAggregator(AcKit.Settings(AntiCheatMode.Enforce), plain, null, null, null, clock.Source, () => 1_700_000_000_000L, null, true);
            hub.Report("node-a", new LoginEvent("big", "addr", 100_000, 5));
            hub.Report("node-a", new ValueBalanceEvent("big", "gold", 1000));
            clock.Advance(30_000);
            AntiCheatDecision d = hub.Report("node-a", new ValueBalanceEvent("big", "gold", 900_000)); // a large unexplained creation: the rules want a kick
            Assert.AreEqual(AntiCheatAction.Flag, d.Suggested, "the kick became a flag: connection key 5 could be another node's connection");
            Assert.AreEqual(0, plain.Kicks);
            Assert.AreEqual(1, plain.Flags);
            Assert.AreEqual(1, hub.Engine.Stats.Downgraded);
            for (int i = 0; i < 60; i++)
            {
                clock.Advance(5_000);
                hub.Report("node-a", AcKit.Impossible("someone", 5));
            }
            Assert.AreEqual(0, plain.Kicks, "never, however long it goes on");
        }

        [Test]
        public void TheOutbox_CanServeAsTheHubsEnforcement_WithTheOriginOnEveryKick()
        {
            var box = new AntiCheatOutbox();
            var hub = new AntiCheatAggregator(AcKit.Settings(AntiCheatMode.Enforce), box, box, null, null, clock.Source, () => 1_700_000_000_000L, null, true);
            for (int i = 0; i < 60; i++)
            {
                clock.Advance(5_000);
                hub.Report("node-9", AcKit.Impossible("someone", 77));
            }
            QueuedAction a;
            bool sawKick = false;
            while (box.TryDequeue(out a))
                if (a.Kind == QueuedActionKind.Kick)
                {
                    sawKick = true;
                    Assert.AreEqual("node-9", a.Origin);
                    Assert.AreEqual(77, a.ConnKey);
                }
            Assert.IsTrue(sawKick);
        }
    }
}
#endif
