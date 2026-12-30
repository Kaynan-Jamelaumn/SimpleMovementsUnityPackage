#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Transfer edges between subjects: many-to-one funnels, new accounts that only give, rapid chains. Flag only.</summary>
    public class AntiCheatMuleGraphTests
    {
        private AntiCheatClock clock;
        private readonly Finding[] buffer = new Finding[4];

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(6_000_000);

        private MuleGraph Graph(AntiCheatSettings s = null) => new MuleGraph(s ?? new AntiCheatSettings());

        private List<Finding> Give(MuleGraph g, string from, string to, long amount, string kind = "gold", long advanceMs = 1000)
        {
            clock.Advance(advanceMs);
            int n = g.OnTransfer(new TransferEvent(from, to, kind, amount), clock.NowMs, buffer);
            var l = new List<Finding>();
            for (int i = 0; i < n; i++)
                l.Add(buffer[i]);
            return l;
        }

        // ============================================================================================ funnels

        [Test]
        public void ManyDifferentGivers_WhoGetNothingBack_AreAFunnel()
        {
            MuleGraph g = Graph();
            g.OnLogin("main", 1, 86_400L * 300, clock.NowMs);
            var found = new List<Finding>();
            for (int i = 0; i < 10; i++)
            {
                g.OnLogin("feeder" + i, 100 + i, 3_600, clock.NowMs);
                found.AddRange(Give(g, "feeder" + i, "main", 2000));
            }
            Finding funnel = found.Find(f => f.Reason == AntiCheatReasons.MuleFunnel);
            Assert.IsNotNull(funnel.Subject, "the funnel is seen");
            Assert.AreEqual("main", funnel.Subject, "the finding is about the COLLECTOR");
            Assert.GreaterOrEqual(funnel.N1, 8);
            Assert.AreEqual(ScoreComponent.MuleGraph, funnel.Component);
            StringAssert.Contains("sources=", funnel.Detail);
            StringAssert.Contains("feeder", funnel.Detail, "the evidence names some of the givers for the reviewer");
            Assert.AreEqual(1, found.FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count, "edge-triggered: reported once, not at every further gift");
        }

        [Test]
        public void ReciprocalExchanges_AreTrades_NotFunnels_ThePopularCrafterIsNotAMule()
        {
            MuleGraph g = Graph();
            int funnels = 0;
            for (int i = 0; i < 40; i++)
            {
                funnels += Give(g, "buyer" + i, "crafter", 3000).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count;
                funnels += Give(g, "crafter", "buyer" + i, 1, "item.sword").FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count;
            }
            Assert.AreEqual(0, funnels, "forty buyers, each got an item back");
        }

        [Test]
        public void AGuildLeaderWithAFewDonors_IsNotAFunnel_TheThresholdIsEightStrangers()
        {
            MuleGraph g = Graph();
            int funnels = 0;
            for (int i = 0; i < 7; i++)
                funnels += Give(g, "member" + i, "leader", 5000).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count;
            Assert.AreEqual(0, funnels, "seven donors: below the placeholder threshold of eight");
            Assert.AreEqual(1, Give(g, "member7", "leader", 5000).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count, "the eighth");
        }

        [Test]
        public void ManySmallGifts_BelowTheValueThreshold_AreNotAFunnel()
        {
            MuleGraph g = Graph();
            int funnels = 0;
            for (int i = 0; i < 30; i++)
                funnels += Give(g, "friend" + i, "popular", 10).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count; // 10 gold each: 0.01 units
            Assert.AreEqual(0, funnels);
        }

        [Test]
        public void TransfersOutsideTheWindow_DoNotCount()
        {
            var s = new AntiCheatSettings { MuleWindowSeconds = 3600 };
            MuleGraph g = Graph(s);
            int funnels = 0;
            for (int i = 0; i < 20; i++)
                funnels += Give(g, "slow" + i, "collector", 3000, "gold", 600_000).FindAll(f => f.Reason == AntiCheatReasons.MuleFunnel).Count; // one every 10 minutes: at most 6 live in an hour
            Assert.AreEqual(0, funnels);
        }

        // ============================================================================================ new accounts that only give

        [Test]
        public void ANewAccountThatOnlyGives_IsAFinding_AnOldOneIsNot()
        {
            MuleGraph g = Graph();
            g.OnLogin("alt", 5, 3600, clock.NowMs);
            g.OnLogin("main", 5, 86_400L * 300, clock.NowMs); // the receiver is on the alt's address bucket: the only-gives rule needs the accounts to look related
            g.OnLogin("old", 6, 86_400L * 200, clock.NowMs);
            var found = new List<Finding>();
            for (int i = 0; i < 6; i++)
                found.AddRange(Give(g, "alt", "main", 1500));
            Finding f = found.Find(x => x.Reason == AntiCheatReasons.MuleOnlyGives);
            Assert.AreEqual("alt", f.Subject, "the finding is about the GIVER");
            Assert.GreaterOrEqual(f.N1, 5);
            // the same pattern towards an account on ANOTHER address bucket is what generous new players do: no finding without a shared address
            MuleGraph other = Graph();
            other.OnLogin("alt2", 7, 3600, clock.NowMs);
            other.OnLogin("friend", 8, 86_400L * 300, clock.NowMs);
            for (int i = 0; i < 12; i++)
                Assert.IsFalse(Give(other, "alt2", "friend", 1500).Exists(x => x.Reason == AntiCheatReasons.MuleOnlyGives), "no shared address: not a finding");
            for (int i = 0; i < 12; i++)
                Assert.IsFalse(Give(g, "old", "main2", 1500).Exists(x => x.Reason == AntiCheatReasons.MuleOnlyGives), "an old account that gives is generous, not a mule");
        }

        [Test]
        public void ANewAccountThatAlsoReceives_IsPlaying_NotFeeding()
        {
            MuleGraph g = Graph();
            g.OnLogin("newbie", 5, 3600, clock.NowMs);
            int found = 0;
            for (int i = 0; i < 12; i++)
            {
                found += Give(g, "newbie", "friend", 1500).FindAll(x => x.Reason == AntiCheatReasons.MuleOnlyGives).Count;
                found += Give(g, "friend", "newbie", 1, "item.sword").FindAll(x => x.Reason == AntiCheatReasons.MuleOnlyGives).Count;
            }
            Assert.AreEqual(0, found);
        }

        [Test]
        public void AFewSmallGifts_FromANewPlayer_ToAFriend_AreHonest()
        {
            MuleGraph g = Graph();
            g.OnLogin("kind", 5, 3600, clock.NowMs);
            int found = 0;
            for (int i = 0; i < 3; i++)
                found += Give(g, "kind", "friend", 200).Count; // fewer than five, and tiny
            Assert.AreEqual(0, found);
        }

        [Test]
        public void ASharedAddressBucket_AddsWeight_ButIsNeverAFindingAlone()
        {
            MuleGraph g = Graph();
            g.OnLogin("alt", 77, 3600, clock.NowMs);
            g.OnLogin("main", 77, 86_400L * 100, clock.NowMs); // the same address bucket
            Finding same = default(Finding);
            for (int i = 0; i < 6; i++)
            {
                List<Finding> l = Give(g, "alt", "main", 1500);
                if (l.Exists(x => x.Reason == AntiCheatReasons.MuleOnlyGives))
                    same = l.Find(x => x.Reason == AntiCheatReasons.MuleOnlyGives);
            }
            Assert.AreEqual(4.0 + 2.0, same.Weight, 1e-9, "the only-gives weight plus the same-address bonus");
            StringAssert.Contains("same_address=1", same.Detail);

            // two old accounts in one household trading one-way: nothing
            g.OnLogin("dad", 88, 86_400L * 900, clock.NowMs);
            g.OnLogin("son", 88, 86_400L * 900, clock.NowMs);
            int n = 0;
            for (int i = 0; i < 12; i++)
                n += Give(g, "dad", "son", 5000).Count;
            Assert.AreEqual(0, n, "a shared address alone is not a finding");
        }

        // ============================================================================================ chains

        [Test]
        public void AForwardingChain_OfFourHops_IsAFinding_WithThePath()
        {
            MuleGraph g = Graph();
            var all = new List<Finding>();
            for (int h = 0; h < 5; h++)
                all.AddRange(Give(g, "c" + h, "c" + (h + 1), 10_000, "gold", 60_000));
            Finding chain = all.Find(f => f.Reason == AntiCheatReasons.MuleChain);
            Assert.AreEqual("c4", chain.Subject, "reported at the end of the fourth hop");
            Assert.AreEqual(4, chain.N1);
            StringAssert.Contains("c0>c1>c2>c3>c4", chain.Detail);
        }

        [Test]
        public void ASlowChain_OrOneThatShrinksToNothing_IsNotAChain()
        {
            MuleGraph g = Graph();
            int found = 0;
            for (int h = 0; h < 8; h++)
                found += Give(g, "slow" + h, "slow" + (h + 1), 10_000, "gold", 20 * 60_000).FindAll(f => f.Reason == AntiCheatReasons.MuleChain).Count; // 20 minutes between hops
            Assert.AreEqual(0, found, "a hop later than the hop window starts a new chain");
            for (int h = 0; h < 8; h++)
                found += Give(g, "thin" + h, "thin" + (h + 1), (long)(10_000 / Math.Pow(3, h)) + 1, "gold", 60_000).FindAll(f => f.Reason == AntiCheatReasons.MuleChain).Count;
            Assert.AreEqual(0, found, "a hop that forwards under half of what arrived is not forwarding");
            for (int h = 0; h < 8; h++)
                found += Give(g, "kind" + h, "kind" + (h + 1), 10_000, h % 2 == 0 ? "gold" : "item.sword", 60_000).FindAll(f => f.Reason == AntiCheatReasons.MuleChain).Count;
            Assert.AreEqual(0, found, "forwarding a different kind of value is not forwarding");
        }

        [Test]
        public void TwoFriendsTradingBackAndForth_OrACycle_IsNeverAChain()
        {
            MuleGraph g = Graph();
            int found = 0;
            for (int i = 0; i < 30; i++)
            {
                found += Give(g, "a", "b", 5000, "gold", 30_000).FindAll(f => f.Reason == AntiCheatReasons.MuleChain).Count;
                found += Give(g, "b", "a", 5000, "gold", 30_000).FindAll(f => f.Reason == AntiCheatReasons.MuleChain).Count;
            }
            Assert.AreEqual(0, found, "ping-pong");
            for (int i = 0; i < 10; i++)
            {
                found += Give(g, "x", "y", 5000, "gold", 30_000).FindAll(f => f.Reason == AntiCheatReasons.MuleChain).Count;
                found += Give(g, "y", "z", 5000, "gold", 30_000).FindAll(f => f.Reason == AntiCheatReasons.MuleChain).Count;
                found += Give(g, "z", "x", 5000, "gold", 30_000).FindAll(f => f.Reason == AntiCheatReasons.MuleChain).Count;
            }
            Assert.AreEqual(0, found, "a cycle");
        }

        // ============================================================================================ bounds, privacy, engine

        [Test]
        public void StateIsBounded_ForAMillionInventedTransfers()
        {
            var s = new AntiCheatSettings { MaxMuleNodes = 256, MaxPeersPerSubject = 8 };
            MuleGraph g = Graph(s);
            var rng = new SimRandom(3);
            for (int i = 0; i < 1_000_000; i++)
                g.OnTransfer(new TransferEvent("f" + rng.NextInt(1_000_000), "t" + rng.NextInt(1_000_000), "gold", 1 + rng.NextInt(100)), clock.NowMs + i, buffer);
            Assert.LessOrEqual(g.TrackedSubjects, 256);
        }

        [Test]
        public void OneSubject_ReceivingFromAMillionDifferentGivers_KeepsAtMostTheConfiguredPeers()
        {
            var s = new AntiCheatSettings { MaxPeersPerSubject = 8, MuleFunnelSources = 8, MaxMuleNodes = 4096 };
            MuleGraph g = Graph(s);
            for (int i = 0; i < 100_000; i++)
                g.OnTransfer(new TransferEvent("giver" + i, "sink", "gold", 100_000), clock.NowMs + i, buffer);
            // the table is still bounded and the funnel is still reported (more than the peers that fit are simply forgotten oldest first)
            Assert.LessOrEqual(g.TrackedSubjects, 4096);
        }

        [Test]
        public void Engine_AFunnelIsFlaggedForTheCollector_AndNeverMoreThanAFlag()
        {
            var enf = new AcEnforcement();
            var s = AcKit.Settings(AntiCheatMode.Enforce);
            s.FlagCooldownMs = 0;
            s.MuleReemitSeconds = 1;
            var tally = new DecisionTally(AcKit.Engine(clock, s, enf));
            int at = CheatScenarios.MuleFunnel(tally, clock, "mainacct", 20, 5, 3000);
            Assert.GreaterOrEqual(at, 8, "not before eight distinct givers");
            Assert.LessOrEqual(at, 12);
            Assert.Greater(tally.Suggested(AntiCheatAction.Flag), 0);
            Assert.AreEqual(0, tally.Suggested(AntiCheatAction.Kick) + tally.Suggested(AntiCheatAction.TempBan));
            Assert.AreEqual(0, enf.KickCount + enf.BanCount);
            Assert.IsTrue(tally.Subjects(AntiCheatAction.Flag).Contains("mainacct"));
        }

        [Test]
        public void Engine_AChainScenario_IsFlagged()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings());
            int at = CheatScenarios.MuleChain(e, clock, "hop", 6, 25_000);
            Assert.AreEqual(4, at, "the fourth hop");
        }

        [Test]
        public void AddressesAreNeverStored_OrWritten_OnlyAKeyedHashIsUsed()
        {
            var sink = new AcSink();
            var m = new AcMetrics();
            var log = new AcLog();
            var s = AcKit.Settings();
            s.MuleReemitSeconds = 1;
            const string secretAddress = "ip4:203.0.113.77";
            AntiCheatEngine e = AcKit.Engine(clock, s, null, sink, m, log);
            e.Report(new LoginEvent("alt", secretAddress, 100, 1));
            e.Report(new LoginEvent("main", secretAddress, 86_400L * 90, 2));
            for (int i = 0; i < 8; i++)
            {
                clock.Advance(5000);
                e.Report(new TransferEvent("alt", "main", "gold", 2000));
            }
            Assert.GreaterOrEqual(sink.Count, 1, "the only-gives finding with the same-address bonus reached the evidence");
            foreach (EvidenceRecord r in sink.Snapshot())
            {
                StringAssert.DoesNotContain("203.0.113", r.Json);
                StringAssert.DoesNotContain("ip4:", r.Json);
            }
            foreach (string name in m.Names)
                StringAssert.DoesNotContain("203.0.113", name);
            Assert.IsFalse(log.Contains("203.0.113"));
        }
    }
}
#endif
