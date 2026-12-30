#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The destination side of a redirect: Redeemed, accept, spawn, report; the failure paths; the dungeon's run table; duplicates and vanished connections; the mutants that must be caught.</summary>
    public class ClusterGlueRedeemTests
    {
        private sealed class Rig
        {
            public readonly List<string> Trace = new List<string>();
            public readonly FakeSessions Sessions;
            public readonly FakeHost Host;
            public readonly FakeGateway Gateway;
            public readonly FakeRunHost Runs;
            public readonly RedeemFlow Flow;
            public int HintReads;

            public Rig(NodeRole role = NodeRole.City, bool manual = false, GlueMutations mutations = GlueMutations.None, bool withRuns = true)
            {
                Sessions = new FakeSessions(Trace) { Manual = manual };
                Host = new FakeHost(Trace) { RoleValue = role };
                Gateway = new FakeGateway(Trace);
                Runs = new FakeRunHost(Trace) { FindRun = "" };
                Flow = new RedeemFlow(Sessions, Host, Gateway, withRuns ? Runs : null, rec => { HintReads++; return "h1|1|2|3|4|5|left"; });
                Flow.Mutations = mutations;
            }

            /// <summary>An arrival on a live connection (the flow asks the host whether the connection still exists, verification F6).</summary>
            public RedeemArrival Arrival(long conn = 11, string run = "", string pseudonym = "ps-9")
            {
                Host.Connected.Add(conn);
                return new RedeemArrival { ConnKey = conn, Pseudonym = pseudonym, CharacterId = Ids.New(), TransferId = Ids.New(), RunId = run };
            }
        }

        [Test]
        public void City_AcceptThenSpawnThenReport_InThatOrder_AndTheHintIsHandedOverOnce()
        {
            var rig = new Rig(NodeRole.City);
            RedeemArrival a = rig.Arrival();
            rig.Flow.OnRedeemed(a);
            CollectionAssert.AreEqual(new[] { "accept", "spawn", "report:true" }, rig.Trace);
            Assert.AreEqual("city", rig.Sessions.All[0].Realm);
            Assert.AreEqual("ps-9", rig.Sessions.AcceptedFor.Single());
            FakeSink sp = rig.Host.Spawns.Single();
            Assert.AreEqual("city", sp.Request.Target.RealmId);
            Assert.AreEqual("h1|1|2|3|4|5|left", sp.Request.Target.HintText);
            Assert.AreEqual(1, rig.HintReads);
            Assert.AreEqual((11L, true, ""), rig.Gateway.Reports.Single());
            rig.Flow.OnRedeemed(a);
            Assert.AreEqual(1, rig.Flow.Duplicates);
            Assert.AreEqual(1, rig.Host.Spawns.Count, "a repeated event starts nothing");
            Assert.AreEqual(1, rig.Sessions.Accepts);
            Assert.AreEqual(1, rig.HintReads, "the hint is applied once");
        }

        [Test]
        public void Dungeon_RunIsChecked_BeforeTheAccept_AndAdmittedOnlyAfterTheSpawn()
        {
            var rig = new Rig(NodeRole.Dungeon);
            rig.Flow.OnRedeemed(rig.Arrival(run: "run:abc"));
            CollectionAssert.AreEqual(new[] { "canadmit", "accept", "spawn", "admit", "report:true" }, rig.Trace);
            Assert.AreEqual("dungeon:run:abc", rig.Sessions.All.Single().Realm);
            Assert.AreEqual("run:abc/ps-9", rig.Runs.Admits.Single());
            Assert.AreEqual("run:abc", rig.Host.Spawns.Single().Request.Target.RunId);
        }

        [Test]
        public void Dungeon_APseudonymInNoRun_OrAnExpiredRun_IsRefusedBeforeTouchingTheLease()
        {
            var rig = new Rig(NodeRole.Dungeon);
            rig.Runs.CanAdmitResult = false;
            rig.Flow.OnRedeemed(rig.Arrival(run: "run:abc"));
            Assert.AreEqual(0, rig.Sessions.Accepts, "the lease is not taken for an arrival the run table refuses");
            Assert.AreEqual(0, rig.Host.Spawns.Count);
            (long key, bool ok, string text) = rig.Gateway.Reports.Single();
            Assert.IsFalse(ok);
            Assert.AreEqual(LinkEnterReasons.Text(LinkEnterReason.DestinationRefused), text);
            Assert.AreEqual(0, rig.Sessions.Closes, "and nothing else");
        }

        [Test]
        public void Dungeon_NoRunId_UsesTheMembershipFallback_OnlyWhenItFindsOneRun()
        {
            var rig = new Rig(NodeRole.Dungeon);
            rig.Runs.FindRun = "run:fallback";
            rig.Flow.OnRedeemed(rig.Arrival(run: ""));
            Assert.AreEqual("run:fallback/ps-9", rig.Runs.Admits.Single());
            var none = new Rig(NodeRole.Dungeon);
            none.Flow.OnRedeemed(none.Arrival(run: ""));
            Assert.AreEqual(0, none.Sessions.Accepts);
            Assert.IsFalse(none.Gateway.Reports.Single().Ok);
        }

        [Test]
        public void Dungeon_AdmitFailsAfterTheSpawn_ReleasesDespawnsAndRefuses()
        {
            var rig = new Rig(NodeRole.Dungeon);
            rig.Runs.AdmitResult = false;
            rig.Flow.OnRedeemed(rig.Arrival(run: "run:abc"));
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            Assert.AreEqual("Kicked", rig.Host.Despawns.Single());
            (long key, bool ok, string text) = rig.Gateway.Reports.Single();
            Assert.IsFalse(ok);
            Assert.AreEqual(0, rig.Sessions.CloseFinals);
        }

        [Test]
        public void RoleAndRunMismatches_AreRefused_WithoutAnyCall()
        {
            var city = new Rig(NodeRole.City);
            city.Flow.OnRedeemed(city.Arrival(run: "run:abc"));
            Assert.AreEqual(0, city.Sessions.Accepts, "a run id sent to a city is a confused hub");
            Assert.IsFalse(city.Gateway.Reports.Single().Ok);
            var noRuns = new Rig(NodeRole.Dungeon, withRuns: false);
            noRuns.Flow.OnRedeemed(noRuns.Arrival(run: "run:abc"));
            Assert.AreEqual(0, noRuns.Sessions.Accepts);
            var zone = new Rig(NodeRole.Zone);
            zone.Flow.OnRedeemed(zone.Arrival());
            Assert.AreEqual(0, zone.Sessions.Accepts);
            var none = new Rig(NodeRole.None);
            none.Flow.OnRedeemed(none.Arrival());
            Assert.AreEqual(0, none.Sessions.Accepts);
        }

        [TestCase(LinkEnterReason.Maintenance)]
        [TestCase(LinkEnterReason.WorldFull)]
        [TestCase(LinkEnterReason.Failed)]
        public void ADrainingOrFullNode_RefusesNewRedeems_AtOnce(LinkEnterReason reason)
        {
            var rig = new Rig(NodeRole.City);
            rig.Host.AcceptReason = reason;
            rig.Flow.OnRedeemed(rig.Arrival());
            Assert.AreEqual(0, rig.Sessions.Accepts);
            Assert.AreEqual(EnterTexts.TextFor(reason), rig.Gateway.Reports.Single().Text);
        }

        public static IEnumerable<DbStatus> NonOk => Enum.GetValues(typeof(DbStatus)).Cast<DbStatus>().Where(s => s != DbStatus.Ok);

        [TestCaseSource(nameof(NonOk))]
        public void AcceptFailure_ForEachStatus_ReportsFalse_AndNothingElse(DbStatus status)
        {
            var rig = new Rig(NodeRole.City);
            rig.Sessions.AcceptResult = op => new OpenResult { Status = status };
            rig.Flow.OnRedeemed(rig.Arrival());
            Assert.AreEqual(0, rig.Host.Spawns.Count, "no spawn");
            Assert.AreEqual(0, rig.Sessions.Closes + rig.Sessions.Aborts + rig.Sessions.Detaches, "only the source can abort: the destination does nothing else");
            (long key, bool ok, string text) = rig.Gateway.Reports.Single();
            Assert.IsFalse(ok);
            Assert.AreEqual(EnterTexts.TextFor(status, false), text);
        }

        [Test]
        public void SpawnFailure_AfterTheAccept_ReleasesTheLease_AndReportsFalse_WithoutTheHostsText()
        {
            var rig = new Rig(NodeRole.City);
            rig.Host.SpawnFails = true;
            rig.Flow.OnRedeemed(rig.Arrival());
            Assert.AreEqual(1, rig.Sessions.Count("close:null"), "the session that was taken is released as the hand-off stored it");
            (long key, bool ok, string text) = rig.Gateway.Reports.Single();
            Assert.IsFalse(ok);
            Assert.AreEqual(EnterTexts.CouldNotLoad, text);
            StringAssert.DoesNotContain("no room", text);
        }

        [Test]
        public void ConnectionGone_DuringTheAccept_ReleasesWhatWasTaken_WithoutSpawnOrReport()
        {
            var rig = new Rig(NodeRole.City, manual: true);
            rig.Flow.OnRedeemed(rig.Arrival(conn: 5));
            rig.Flow.OnConnectionGone(5);
            rig.Sessions.CompleteOpen(rig.Sessions.Next("accept"), FakeSessions.DefaultOpen(rig.Sessions.All[0]));
            Assert.AreEqual(0, rig.Host.Spawns.Count);
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            Assert.AreEqual(0, rig.Gateway.Reports.Count);
        }

        [Test]
        public void ConnectionGone_DuringTheSpawn_DespawnsAndReleases_AndNeverAdmits()
        {
            var rig = new Rig(NodeRole.Dungeon);
            rig.Host.ManualSpawn = true;
            rig.Flow.OnRedeemed(rig.Arrival(conn: 5, run: "run:abc"));
            rig.Flow.OnConnectionGone(5);
            rig.Host.Spawns.Single().Sink.Spawned(5);
            Assert.AreEqual(0, rig.Runs.Admits.Count);
            Assert.AreEqual("Left", rig.Host.Despawns.Single());
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            Assert.AreEqual(0, rig.Gateway.Reports.Count);
            Assert.AreEqual(0, rig.Flow.Count, "the flow forgets a gone connection");
        }

        [Test]
        public void ASinkThatAnswersTwice_IsIgnored()
        {
            var rig = new Rig(NodeRole.City);
            rig.Host.ManualSpawn = true;
            rig.Flow.OnRedeemed(rig.Arrival(conn: 5));
            FakeSink s = rig.Host.Spawns.Single();
            s.Sink.Spawned(5);
            s.Sink.Spawned(5);
            s.Sink.Failed(5, "late");
            Assert.AreEqual(1, rig.Gateway.Reports.Count);
            Assert.IsTrue(rig.Gateway.Reports[0].Ok);
            Assert.AreEqual(0, rig.Sessions.Count("close:null"));
        }

        [Test]
        public void HostileIds_AreRefused_WithoutAnyCallToTheSessionLayer()
        {
            string good = Ids.New();
            var cases = new List<RedeemArrival>
            {
                new RedeemArrival { ConnKey = 1, Pseudonym = "", CharacterId = good, TransferId = good, RunId = "" },
                new RedeemArrival { ConnKey = 2, Pseudonym = new string('p', 65), CharacterId = good, TransferId = good, RunId = "" },
                new RedeemArrival { ConnKey = 3, Pseudonym = "ps 1", CharacterId = good, TransferId = good, RunId = "" },
                new RedeemArrival { ConnKey = 4, Pseudonym = "ps-1", CharacterId = "ZZ" + good.Substring(2), TransferId = good, RunId = "" },
                new RedeemArrival { ConnKey = 5, Pseudonym = "ps-1", CharacterId = good, TransferId = null, RunId = "" },
                new RedeemArrival { ConnKey = 6, Pseudonym = "ps-1", CharacterId = good, TransferId = good, RunId = new string('r', 57) },
                new RedeemArrival { ConnKey = 7, Pseudonym = "ps-1", CharacterId = good, TransferId = good, RunId = "a b" },
                new RedeemArrival { ConnKey = 8, Pseudonym = null, CharacterId = null, TransferId = null, RunId = null },
            };
            var rig = new Rig(NodeRole.Dungeon);
            foreach (RedeemArrival a in cases)
                Assert.DoesNotThrow(() => rig.Flow.OnRedeemed(a));
            Assert.AreEqual(0, rig.Sessions.Accepts);
            Assert.AreEqual(cases.Count, rig.Gateway.Reports.Count);
            Assert.IsTrue(rig.Gateway.Reports.All(r => !r.Ok));
        }

        [Test]
        public void GatewayEvent_UsesTheAccountIdAsPseudonym_AndNeverTheAccountName()
        {
            var rig = new Rig(NodeRole.City);
            string id = Ids.New();
            rig.Host.Connected.Add(3);
            rig.Flow.OnGatewayEvent(new GatewayEvent { Kind = GatewayEventKind.Redeemed, ConnKey = 3, AccountId = "ps-77", AccountName = "CANARY-ACCOUNT-NAME", CharacterId = id, TransferId = Ids.New() });
            rig.Flow.OnGatewayEvent(new GatewayEvent { Kind = GatewayEventKind.Authenticated, ConnKey = 4, AccountId = "ps-1", CharacterId = id });
            rig.Flow.OnGatewayEvent(null);
            Assert.AreEqual("ps-77", rig.Sessions.AcceptedFor.Single());
            Assert.AreEqual(1, rig.Flow.Count);
            Assert.IsFalse(rig.Trace.Concat(rig.Host.Tells).Concat(rig.Gateway.Reports.Select(r => r.Text)).Any(t => t.Contains("CANARY")));
        }

        [Test]
        public void FromLinkEvent_CarriesTheRunId_AndTheDungeonFlowUsesIt()
        {
            var ev = new LinkGatewayEvent(9, LinkGatewayKind.Redeemed, "ps-5", Ids.New(), Ids.New(), "run:xyz", 0, "", false);
            RedeemArrival a = RedeemArrival.FromLink(ev);
            Assert.AreEqual("run:xyz", a.RunId);
            Assert.AreEqual("ps-5", a.Pseudonym);
            var rig = new Rig(NodeRole.Dungeon);
            rig.Host.Connected.Add(a.ConnKey);
            rig.Flow.OnRedeemed(a);
            Assert.AreEqual("run:xyz/ps-5", rig.Runs.Admits.Single());
            Assert.Throws<ArgumentNullException>(() => RedeemArrival.FromLink(null));
        }

        // ================================================================== with the real run table
        private sealed class BookHost : IRunHost
        {
            public readonly RunBook Book;
            public readonly List<string> Trace;
            public BookHost(RunBook book, List<string> trace) { Book = book; Trace = trace; }
            public int MaxRuns => Book.MaxRuns;
            public bool BuildRun(RunSpec spec, out string whyNot) { whyNot = ""; return true; }
            public bool CanAdmit(string runId, string pseudonym, out string whyNot) => Book.CanAdmit(runId, pseudonym, out whyNot);
            public bool Admit(string runId, string pseudonym, string characterId, long connKey, int entrance, out string whyNot) { Trace.Add("admit"); return Book.Admit(runId, pseudonym, out whyNot); }
            public bool TryFindRunByMember(string pseudonym, out string runId) => Book.FindByMember(pseudonym, out runId);
            public void CloseRun(string runId, RunCloseReason why) => Book.Close(runId, why);
            public IReadOnlyList<RunSummary> Snapshot() => Book.Snapshot();
            public event Action<string, RunEndKind> RunEnded { add { } remove { } }
        }

        [Test]
        public void WithTheRealRunBook_OnlyListedMembersEnter_AndAnExpiredRunRefuses()
        {
            var clock = new GlueClock();
            var catalog = new DictionaryRunPresetCatalog().Add(new RunPreset { Key = "crypt-1", ProfileName = "Crypt", FloorCount = 2, MaxPlayers = 4, Difficulty = 1f });
            var book = new RunBook(2, clock.Source, catalog);
            Assert.IsTrue(book.Prepare(new RunSpec("run:abc", "crypt-1", new[] { "ps-1", "ps-2" }, 2, 30_000)).Ok);
            var trace = new List<string>();
            var host = new FakeHost(trace) { RoleValue = NodeRole.Dungeon };
            host.Connected.UnionWith(new long[] { 1, 2, 3 });
            var sessions = new FakeSessions(trace);
            var gw = new FakeGateway(trace);
            var flow = new RedeemFlow(sessions, host, gw, new BookHost(book, trace));
            flow.OnRedeemed(new RedeemArrival { ConnKey = 1, Pseudonym = "ps-1", CharacterId = Ids.New(), TransferId = Ids.New(), RunId = "run:abc" });
            flow.OnRedeemed(new RedeemArrival { ConnKey = 2, Pseudonym = "ps-STRANGER", CharacterId = Ids.New(), TransferId = Ids.New(), RunId = "run:abc" });
            Assert.IsTrue(gw.Reports.Single(r => r.Key == 1).Ok);
            Assert.IsFalse(gw.Reports.Single(r => r.Key == 2).Ok);
            Assert.AreEqual(1, sessions.Accepts, "the stranger's lease was never taken");
            Assert.AreEqual(1, book.Snapshot().Single().Players);
            // a second run nobody entered expires: its member is refused
            Assert.IsTrue(book.Prepare(new RunSpec("run:old", "crypt-1", new[] { "ps-3" }, 1, 1_000)).Ok);
            clock.Advance(1_000);
            flow.OnRedeemed(new RedeemArrival { ConnKey = 3, Pseudonym = "ps-3", CharacterId = Ids.New(), TransferId = Ids.New(), RunId = "run:old" });
            Assert.IsFalse(gw.Reports.Single(r => r.Key == 3).Ok);
        }

        // ================================================================== mutants
        [Test]
        public void Mutant_RedeemSpawnsBeforeAcceptSucceeded_IsCaught()
        {
            Action<Rig> scenario = rig =>
            {
                rig.Flow.OnRedeemed(rig.Arrival(conn: 5));
                Assert.AreEqual(1, rig.Sessions.Pending.Count, "the accept is still out");
            };
            var clean = new Rig(NodeRole.City, manual: true);
            scenario(clean);
            Assert.AreEqual(0, clean.Host.Spawns.Count, "no spawn before the accept succeeded");
            var mutant = new Rig(NodeRole.City, manual: true, mutations: GlueMutations.RedeemSpawnsBeforeAccept);
            scenario(mutant);
            Assert.AreEqual(1, mutant.Host.Spawns.Count, "the mutant spawns at once: a test that asserts 'no spawn before accept' fails on it");
            // and when the accept FAILS the clean flow never spawns at all
            var failing = new Rig(NodeRole.City, manual: true);
            failing.Flow.OnRedeemed(failing.Arrival(conn: 5));
            failing.Sessions.CompleteOpen(failing.Sessions.Next("accept"), new OpenResult { Status = DbStatus.Denied });
            Assert.AreEqual(0, failing.Host.Spawns.Count);
        }

        [Test]
        public void Mutant_ReportBeforeTheSpawn_IsCaught()
        {
            Action<Rig> scenario = rig =>
            {
                rig.Host.ManualSpawn = true;
                rig.Flow.OnRedeemed(rig.Arrival(conn: 5));
            };
            var clean = new Rig(NodeRole.City);
            scenario(clean);
            Assert.AreEqual(0, clean.Gateway.Reports.Count, "nothing is reported before the spawn answered");
            var mutant = new Rig(NodeRole.City, mutations: GlueMutations.RedeemReportsBeforeSpawn);
            scenario(mutant);
            Assert.AreEqual(1, mutant.Gateway.Reports.Count, "the mutant reports 'in the world' for a player that does not exist yet");
        }

        [Test]
        public void Mutant_NoDedupe_IsCaught()
        {
            var clean = new Rig(NodeRole.City);
            var a = clean.Arrival();
            clean.Flow.OnRedeemed(a);
            clean.Flow.OnRedeemed(a);
            Assert.AreEqual(1, clean.Sessions.Accepts);
            var mutant = new Rig(NodeRole.City, mutations: GlueMutations.RedeemNoDedupe);
            var b = mutant.Arrival();
            mutant.Flow.OnRedeemed(b);
            mutant.Flow.OnRedeemed(b);
            Assert.AreEqual(2, mutant.Sessions.Accepts, "the mutant accepts twice");
        }
    }

}
#endif
