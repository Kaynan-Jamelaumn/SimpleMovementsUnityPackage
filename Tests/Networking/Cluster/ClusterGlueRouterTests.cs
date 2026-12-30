#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Cluster;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The realm router: the table of plan 3.4 (role x realm), malformed ids, and the property that Decide never answers Local for a realm the role cannot host.</summary>
    public class ClusterGlueRouterTests
    {
        private const string Run = "run:0123456789abcdef0123456789abcdef";
        private static readonly string RunRealm = "dungeon:" + Run;

        private static ClusterRealmRouter R(NodeRole role, params string[] hosted) => new ClusterRealmRouter(role, id => hosted.Contains(id));

        // ================================================================== the table
        [Test]
        public void SingleProcess_HostsEverything_Locally()
        {
            ClusterRealmRouter r = R(NodeRole.None);
            Assert.IsTrue(r.IsLocalRealm("city"));
            Assert.IsTrue(r.IsLocalRealm("world"));
            Assert.IsTrue(r.IsLocalRealm(RunRealm));
            Assert.AreEqual(TravelKind.Local, r.Decide(new TravelIntent("city", "world")).Kind);
            Assert.AreEqual(TravelKind.Local, r.Decide(new TravelIntent("world", RunRealm)).Kind);
            Assert.AreEqual(TravelKind.Local, r.Decide(new TravelIntent("city", "dungeon")).Kind);
            Assert.AreEqual(TravelKind.Local, r.Decide(new TravelIntent(RunRealm, "city")).Kind);
        }

        [Test]
        public void City_HostsCityAndWorld_AndSendsDungeonsAway()
        {
            ClusterRealmRouter r = R(NodeRole.City);
            Assert.IsTrue(r.IsLocalRealm("city"));
            Assert.IsTrue(r.IsLocalRealm("world"));
            Assert.IsFalse(r.IsLocalRealm(RunRealm));
            Assert.IsFalse(r.IsLocalRealm("dungeon"));
            Assert.AreEqual(TravelKind.Local, r.Decide(new TravelIntent("city", "world")).Kind);
            Assert.AreEqual(TravelKind.Local, r.Decide(new TravelIntent("world", "city")).Kind);
            TravelDecision d = r.Decide(new TravelIntent("city", RunRealm));
            Assert.AreEqual(TravelKind.Remote, d.Kind);
            Assert.AreEqual(NodeRole.Dungeon, d.DestRole);
            Assert.AreEqual(Run, d.RunId);
            TravelDecision bare = r.Decide(new TravelIntent("world", "dungeon"));
            Assert.AreEqual(TravelKind.Remote, bare.Kind);
            Assert.AreEqual("", bare.RunId, "the run is allocated by the hub before the travel");
            TravelDecision apart = r.Decide(new TravelIntent("city", "dungeon", Run));
            Assert.AreEqual(Run, apart.RunId, "the run id may come apart from the realm string");
            Assert.AreEqual(TravelKind.Refuse, r.Decide(new TravelIntent("city", "dungeon", isPartyMember: true)).Kind, "a party member follows its leader's run");
            Assert.AreEqual(TravelKind.Remote, r.Decide(new TravelIntent("city", "dungeon", Run, isPartyMember: true)).Kind);
            Assert.AreEqual(TravelKind.Refuse, r.Decide(new TravelIntent(RunRealm, "city")).Kind, "nobody is inside a run on a city node");
        }

        [Test]
        public void Dungeon_HostsOnlyBookedRuns_AndSendsEverythingElseToTheCity()
        {
            ClusterRealmRouter r = R(NodeRole.Dungeon, Run);
            Assert.IsTrue(r.IsLocalRealm(RunRealm));
            Assert.IsFalse(r.IsLocalRealm("dungeon:run:other"));
            Assert.IsFalse(r.IsLocalRealm("city"));
            Assert.IsFalse(r.IsLocalRealm("world"));
            Assert.AreEqual(TravelKind.Local, r.Decide(new TravelIntent(RunRealm, RunRealm)).Kind, "the next floor of a run this node hosts");
            TravelDecision toCity = r.Decide(new TravelIntent(RunRealm, "city"));
            Assert.AreEqual(TravelKind.Remote, toCity.Kind);
            Assert.AreEqual(NodeRole.City, toCity.DestRole);
            Assert.AreEqual(TravelKind.Remote, r.Decide(new TravelIntent(RunRealm, "world")).Kind, "the world-versus-city decision runs on the city");
            Assert.AreEqual(TravelKind.Refuse, r.Decide(new TravelIntent(RunRealm, "dungeon:run:unbooked")).Kind);
            Assert.AreEqual(TravelKind.Refuse, r.Decide(new TravelIntent(RunRealm, "dungeon")).Kind, "only a city allocates runs");
        }

        [Test]
        public void Zone_RefusesEverything_AndTheDungeonLookupThatThrowsHostsNothing()
        {
            ClusterRealmRouter z = R(NodeRole.Zone);
            Assert.IsFalse(z.IsLocalRealm("city"));
            Assert.AreEqual(TravelKind.Refuse, z.Decide(new TravelIntent("city", "world")).Kind);
            var bad = new ClusterRealmRouter(NodeRole.Dungeon, id => throw new InvalidOperationException());
            Assert.IsFalse(bad.IsLocalRealm(RunRealm));
            Assert.AreNotEqual(TravelKind.Local, bad.Decide(new TravelIntent(RunRealm, RunRealm)).Kind);
            var none = new ClusterRealmRouter(NodeRole.Dungeon);
            Assert.IsFalse(none.IsLocalRealm(RunRealm));
        }

        // ================================================================== malformed ids
        public static IEnumerable<string> Malformed()
        {
            yield return null;
            yield return "";
            yield return " ";
            yield return "City";
            yield return "city ";
            yield return "dungeon:";
            yield return "dungeon::";
            yield return "dungeon:" + new string('a', 57);
            yield return "dungeon:" + new string('a', 200);
            yield return "dungeon:a b";
            yield return "dungeon:a/b";
            yield return "dungeon:é";
            yield return "dungeon:\u0000";
            yield return "dungeon:-abc";
            yield return "dungeon:.abc";
            yield return "dungeon:_x";
            yield return "Dungeon:abc";
            yield return "dungeon";  // (valid as an intent target only: see the tests above)
            yield return new string('x', 65);
            yield return "world\n";
            yield return "city\u0000";
        }

        [TestCaseSource(nameof(Malformed))]
        public void MalformedRealms_AreNeverLocalRuns_AndAreRefused(string realm)
        {
            foreach (NodeRole role in new[] { NodeRole.None, NodeRole.City, NodeRole.Dungeon, NodeRole.Zone })
            {
                ClusterRealmRouter r = new ClusterRealmRouter(role, id => true);
                if (realm != "dungeon")
                    Assert.IsFalse(r.IsLocalRealm(realm), role + " " + realm);
                TravelDecision to = r.Decide(new TravelIntent("city", realm));
                TravelDecision from = r.Decide(new TravelIntent(realm, "city"));
                if (realm != "dungeon")
                {
                    Assert.AreEqual(TravelKind.Refuse, to.Kind, role + " to " + realm);
                    Assert.AreEqual(TravelKind.Refuse, from.Kind, role + " from " + realm);
                }
            }
        }

        [Test]
        public void ARunIdThatDisagreesWithTheRealm_OrIsMalformed_IsRefused()
        {
            ClusterRealmRouter r = R(NodeRole.City);
            Assert.AreEqual(TravelKind.Refuse, r.Decide(new TravelIntent("city", RunRealm, "run:other")).Kind);
            Assert.AreEqual(TravelKind.Refuse, r.Decide(new TravelIntent("city", "dungeon", "bad id")).Kind);
            Assert.AreEqual(TravelKind.Refuse, r.Decide(new TravelIntent("city", "world", new string('x', 57))).Kind);
        }

        [Test]
        public void RunIds_AreIdentifiersThatFitARealm()
        {
            Assert.IsTrue(RealmRoute.IsRunId(Run));
            Assert.IsTrue(RealmRoute.IsRunId(new string('a', 56)));
            Assert.IsFalse(RealmRoute.IsRunId(new string('a', 57)));
            Assert.IsFalse(RealmRoute.IsRunId(""));
            Assert.IsFalse(RealmRoute.IsRunId(null));
            Assert.AreEqual("dungeon:" + new string('a', 56), RealmRoute.DungeonRealm(new string('a', 56)));
            Assert.AreEqual(64, RealmRoute.DungeonRealm(new string('a', 56)).Length, "the longest run id still makes a legal 64-character realm");
            Assert.IsNull(RealmRoute.DungeonRealm("a b"));
            Assert.IsTrue(RealmRoute.TryParseRunId(RunRealm, out string id));
            Assert.AreEqual(Run, id);
            Assert.IsFalse(RealmRoute.TryParseRunId("city", out id));
            Assert.AreEqual("", id);
            Assert.AreEqual(RealmRouteKind.DungeonAny, RealmRoute.Classify("dungeon"));
            Assert.AreEqual(RealmRouteKind.DungeonRun, RealmRoute.Classify(RunRealm));
            Assert.AreEqual(RealmRouteKind.Invalid, RealmRoute.Classify("dungeon:"));
            Assert.AreEqual(RunRealm, ClusterRealmRouter.DungeonRealm(Run));
            Assert.IsTrue(ClusterRealmRouter.TryParseRunId(RunRealm, out id));
        }

        // ================================================================== the property
        [Test]
        public void Property_Decide_NeverReturnsLocal_ForARealmTheRoleCannotHost()
        {
            string[] pool = { "city", "world", "dungeon", "dungeon:" + Run, "dungeon:run:other", "dungeon:run:booked", "", null, "x", "dungeon:", "City", "dungeon:a b", "dungeon:" + new string('q', 56), "dungeon:" + new string('q', 57), "transit", "dungeon:run:booked " };
            string[] runs = { "", Run, "run:booked", "run:other", "bad id", null };
            int local = 0, remote = 0, refuse = 0;
            for (int seed = 1; seed <= 20000; seed++)
            {
                var rnd = new Random(seed);
                var hosted = new HashSet<string>();
                if (rnd.Next(2) == 0)
                    hosted.Add("run:booked");
                if (rnd.Next(3) == 0)
                    hosted.Add(Run);
                NodeRole role = new[] { NodeRole.None, NodeRole.City, NodeRole.Dungeon, NodeRole.Zone }[rnd.Next(4)];
                var router = new ClusterRealmRouter(role, hosted.Contains);
                var intent = new TravelIntent(pool[rnd.Next(pool.Length)], pool[rnd.Next(pool.Length)], runs[rnd.Next(runs.Length)], rnd.Next(2) == 0);
                TravelDecision d = router.Decide(intent);
                switch (d.Kind)
                {
                    case TravelKind.Local:
                        local++;
                        // the realm the decision is about: a bare "dungeon" with a run id apart from it names that run
                        string effective = intent.ToRealm == "dungeon" && RealmRoute.IsRunId(intent.RunId) ? RealmRoute.DungeonRealm(intent.RunId) : intent.ToRealm;
                        Assert.IsTrue(router.IsLocalRealm(effective) || (role == NodeRole.None), "seed " + seed + ": Local for a realm the role cannot host: " + role + " " + intent.FromRealm + " -> " + intent.ToRealm);
                        if (role == NodeRole.City)
                            Assert.IsFalse(RealmRoute.Classify(effective) == RealmRouteKind.DungeonRun || RealmRoute.Classify(effective) == RealmRouteKind.DungeonAny, "seed " + seed);
                        if (role == NodeRole.Dungeon)
                            Assert.AreEqual(RealmRouteKind.DungeonRun, RealmRoute.Classify(effective), "seed " + seed);
                        if (role == NodeRole.Zone)
                            Assert.Fail("seed " + seed + ": a zone hosts nothing");
                        Assert.AreNotEqual(RealmRouteKind.Invalid, RealmRoute.Classify(effective), "seed " + seed);
                        break;
                    case TravelKind.Remote:
                        remote++;
                        Assert.IsTrue(d.DestRole == NodeRole.City || d.DestRole == NodeRole.Dungeon);
                        Assert.IsTrue(d.RunId == "" || RealmRoute.IsRunId(d.RunId), "seed " + seed);
                        Assert.AreNotEqual(NodeRole.None, role, "a single process never sends anybody away");
                        Assert.AreNotEqual(NodeRole.Zone, role);
                        break;
                    case TravelKind.Refuse:
                        refuse++;
                        Assert.IsNotEmpty(d.Text);
                        Assert.IsFalse(d.Text.Contains(Run) || d.Text.Contains("run:"), "a refusal never shows an id");
                        break;
                }
            }
            TestContext.WriteLine("router property: 20000 intents, local=" + local + " remote=" + remote + " refuse=" + refuse);
            Assert.Greater(local, 100);
            Assert.Greater(remote, 100);
            Assert.Greater(refuse, 100);
        }

        [Test]
        public void RemoteTravelRequest_Validate_AppliesTheRules()
        {
            Assert.IsTrue(new RemoteTravelRequest { DestRole = NodeRole.City }.Validate(out _));
            Assert.IsTrue(new RemoteTravelRequest { DestRole = NodeRole.City, DestRealm = "world" }.Validate(out _));
            Assert.IsFalse(new RemoteTravelRequest { DestRole = NodeRole.City, DestRealm = RunRealm }.Validate(out _));
            Assert.IsFalse(new RemoteTravelRequest { DestRole = NodeRole.City, RunId = Run }.Validate(out _));
            Assert.IsTrue(new RemoteTravelRequest { DestRole = NodeRole.Dungeon, RunId = Run }.Validate(out _));
            Assert.IsTrue(new RemoteTravelRequest { DestRole = NodeRole.Dungeon, RunId = Run, DestRealm = RunRealm }.Validate(out _));
            Assert.IsFalse(new RemoteTravelRequest { DestRole = NodeRole.Dungeon, RunId = Run, DestRealm = "dungeon:run:x" }.Validate(out _));
            Assert.IsFalse(new RemoteTravelRequest { DestRole = NodeRole.Dungeon }.Validate(out _));
            Assert.IsFalse(new RemoteTravelRequest { DestRole = NodeRole.Zone }.Validate(out _));
            Assert.IsFalse(new RemoteTravelRequest { DestRole = NodeRole.None }.Validate(out _));
        }
    }
}
#endif
