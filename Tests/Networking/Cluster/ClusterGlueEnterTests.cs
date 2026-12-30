#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The city's enter flow (the pure twin of NetLogin.HandleEnter): the golden status table, the pseudonym, held-here eviction, every refusal ends in ReportEnter(false).</summary>
    public class ClusterGlueEnterTests
    {
        private sealed class Rig
        {
            public readonly List<string> Trace = new List<string>();
            public readonly FakeSessions Sessions;
            public readonly FakeHost Host;
            public readonly FakeGateway Gateway;
            public readonly EnterFlow Flow;

            public Rig(bool manual = false, GlueMutations mutations = GlueMutations.None)
            {
                Sessions = new FakeSessions(Trace) { Manual = manual };
                Host = new FakeHost(Trace);
                Gateway = new FakeGateway(Trace);
                Flow = new EnterFlow(Sessions, Host, Gateway) { Mutations = mutations };
            }
        }

        // the table of NetLogin.cs (lines 450-461 at the time of writing), as literals
        private static readonly (DbStatus Status, string Text)[] Golden =
        {
            (DbStatus.Held, "That character is already in the world (in another window?). Try again in a moment."),
            (DbStatus.InTransit, "That character is moving between realms. Try again in a moment."),
            (DbStatus.NotFound, "That character does not exist."),
            (DbStatus.Banned, "This account is banned."),
            (DbStatus.Throttled, "The server is busy right now. Try again in a moment."),
            (DbStatus.Unavailable, "The server is busy right now. Try again in a moment."),
        };

        [Test]
        public void TextFor_EqualsTheGoldenTable_ForEveryStatus()
        {
            foreach (DbStatus s in Enum.GetValues(typeof(DbStatus)))
            {
                string expected = "The character could not be loaded.";
                foreach (var g in Golden)
                    if (g.Status == s)
                        expected = g.Text;
                Assert.AreEqual(expected, EnterFlow.TextFor(s, false), s.ToString());
                Assert.AreEqual(expected, EnterFlow.TextFor(s, true), s + " held here");
            }
        }

        [Test]
        public void TheGoldenTable_StillMatchesTheLiteralsOfNetLogin()
        {
            string path = FindNetLogin();
            if (path == null)
                Assert.Inconclusive("NetLogin.cs is not next to the tests (the golden table could not be compared with the source).");
            string src = File.ReadAllText(path);
            foreach (string text in new[] { EnterTexts.Held, EnterTexts.Moving, EnterTexts.NoSuchCharacter, EnterTexts.Banned, EnterTexts.Busy, EnterTexts.CouldNotLoad, EnterTexts.NotNow, EnterTexts.Full })
                StringAssert.Contains("\"" + text + "\"", src, "NetLogin.HandleEnter no longer says: " + text);
        }

        private static string FindNetLogin([CallerFilePath] string here = "")
        {
            string dir = Path.GetDirectoryName(here);
            for (int i = 0; i < 6 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "Networking", "Runtime", "Persistence", "NetLogin.cs");
                if (File.Exists(candidate))
                    return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        [Test]
        public void TheEnter_OpensWithThePseudonym_BindsThePlayer_AndReportsTrueLast()
        {
            var rig = new Rig();
            string id = Ids.New();
            rig.Flow.OnEnterWorld(5, "ps-1", id);
            CollectionAssert.AreEqual(new[] { "open", "spawn", "report:true" }, rig.Trace);
            Assert.AreEqual("ps-1", rig.Sessions.OpenedPseudonyms.Single());
            Assert.AreEqual("city", rig.Sessions.All[0].Realm);
            Assert.AreEqual("city", rig.Host.Spawns.Single().Request.Target.RealmId);
            Assert.AreEqual((5L, true, ""), rig.Gateway.Reports.Single());
        }

        [Test]
        public void AccountName_NeverReachesOpen_NorAnythingElse()
        {
            var rig = new Rig();
            rig.Flow.OnGatewayEvent(new GatewayEvent { Kind = GatewayEventKind.EnterWorld, ConnKey = 6, AccountId = "ps-4", AccountName = "CANARY-account-name", CharacterId = Ids.New() });
            Assert.AreEqual("ps-4", rig.Sessions.OpenedPseudonyms.Single());
            Assert.IsFalse(rig.Sessions.OpenedPseudonyms.Concat(rig.Host.Tells).Concat(rig.Gateway.Reports.Select(r => r.Text)).Any(t => t.Contains("CANARY")));
            rig.Flow.OnGatewayEvent(new GatewayEvent { Kind = GatewayEventKind.LeaveWorld, ConnKey = 7, AccountId = "ps-4", CharacterId = Ids.New() });
            Assert.AreEqual(1, rig.Sessions.Opens, "only EnterWorld starts a flow");
        }

        [Test]
        public void Mutant_AccountNameReachingOpen_IsCaught()
        {
            Action<Rig> scenario = rig => rig.Flow.OnGatewayEvent(new GatewayEvent { Kind = GatewayEventKind.EnterWorld, ConnKey = 6, AccountId = "ps-4", AccountName = "CANARY-account-name", CharacterId = Ids.New() });
            var clean = new Rig();
            scenario(clean);
            Assert.AreEqual("ps-4", clean.Sessions.OpenedPseudonyms.Single());
            var mutant = new Rig(mutations: GlueMutations.EnterUsesAccountName);
            scenario(mutant);
            Assert.AreEqual("CANARY-account-name", mutant.Sessions.OpenedPseudonyms.Single(), "the mutant lets the account name reach Open (the canary test above fails on it)");
        }

        public static IEnumerable<DbStatus> NonOk => Enum.GetValues(typeof(DbStatus)).Cast<DbStatus>().Where(s => s != DbStatus.Ok);

        [TestCaseSource(nameof(NonOk))]
        public void OpenFailure_ForEachStatus_EndsInReportEnterFalse_WithTheTableText(DbStatus status)
        {
            var rig = new Rig();
            rig.Sessions.OpenResult = op => new OpenResult { Status = status };
            rig.Flow.OnEnterWorld(5, "ps-1", Ids.New());
            Assert.AreEqual(0, rig.Host.Spawns.Count);
            (long key, bool ok, string text) = rig.Gateway.Reports.Single();
            Assert.IsFalse(ok);
            Assert.AreEqual(EnterFlow.TextFor(status, false), text);
            Assert.AreEqual(0, rig.Sessions.Closes);
        }

        [Test]
        public void HeldHere_EvictsTheStaleHolder_AndRetriesOnce()
        {
            var rig = new Rig();
            int opens = 0;
            rig.Sessions.OpenResult = op => ++opens == 1 ? new OpenResult { Status = DbStatus.Held, HeldHere = true } : FakeSessions.DefaultOpen(op);
            rig.Host.Evict = id => true;
            rig.Flow.OnEnterWorld(5, "ps-1", Ids.New());
            Assert.AreEqual(2, rig.Sessions.Opens);
            CollectionAssert.AreEqual(new[] { "open", "evict", "open", "spawn", "report:true" }, rig.Trace);
        }

        [Test]
        public void HeldHere_WithoutAnEvictableHolder_Refuses_AndNeverLoops()
        {
            var rig = new Rig();
            rig.Sessions.OpenResult = op => new OpenResult { Status = DbStatus.Held, HeldHere = true };
            int evicts = 0;
            rig.Host.Evict = id => ++evicts <= 5; // evicts (a bounded number of times, so that a flow that loops fails this test instead of overflowing the stack), but the character is held again
            rig.Flow.OnEnterWorld(5, "ps-1", Ids.New());
            Assert.AreEqual(2, rig.Sessions.Opens, "one retry, no more");
            Assert.AreEqual(EnterTexts.Held, rig.Gateway.Reports.Single().Text);
            var noEvict = new Rig();
            noEvict.Sessions.OpenResult = op => new OpenResult { Status = DbStatus.Held, HeldHere = true };
            noEvict.Flow.OnEnterWorld(5, "ps-1", Ids.New());
            Assert.AreEqual(1, noEvict.Sessions.Opens);
            var heldElsewhere = new Rig();
            heldElsewhere.Sessions.OpenResult = op => new OpenResult { Status = DbStatus.Held, HeldHere = false };
            heldElsewhere.Host.Evict = id => true;
            heldElsewhere.Flow.OnEnterWorld(5, "ps-1", Ids.New());
            Assert.AreEqual(1, heldElsewhere.Sessions.Opens, "a holder on another node is the hub's takeover, not ours");
            Assert.AreEqual(0, heldElsewhere.Trace.Count(t => t == "evict"));
        }

        [Test]
        public void Refusals_BeforeOpen_AllReportFalse_AndTouchNothing()
        {
            var draining = new Rig();
            draining.Host.AcceptReason = LinkEnterReason.Maintenance;
            draining.Flow.OnEnterWorld(1, "ps-1", Ids.New());
            Assert.AreEqual(LinkEnterReasons.Text(LinkEnterReason.Maintenance), draining.Gateway.Reports.Single().Text);

            var full = new Rig();
            full.Host.Players = 100;
            full.Flow.OnEnterWorld(1, "ps-1", Ids.New());
            Assert.AreEqual(EnterTexts.Full, full.Gateway.Reports.Single().Text);

            var wrongRole = new Rig();
            wrongRole.Host.RoleValue = NodeRole.Dungeon;
            wrongRole.Flow.OnEnterWorld(1, "ps-1", Ids.New());
            Assert.AreEqual(EnterTexts.NotNow, wrongRole.Gateway.Reports.Single().Text);

            foreach (var bad in new[] { ("", "x"), ("ps 1", "x"), ("ps-1", "not-hex"), (null, null), ("ps-1", new string('a', 33)) })
            {
                var r = new Rig();
                r.Flow.OnEnterWorld(1, bad.Item1, bad.Item2);
                Assert.AreEqual(EnterTexts.NoSuchCharacter, r.Gateway.Reports.Single().Text);
                Assert.AreEqual(0, r.Sessions.Opens);
            }
            Assert.AreEqual(0, draining.Sessions.Opens + full.Sessions.Opens + wrongRole.Sessions.Opens);
        }

        [Test]
        public void SpawnFailure_ReleasesTheOpenedSession_AndReportsFalse()
        {
            var rig = new Rig();
            rig.Host.SpawnFails = true;
            rig.Flow.OnEnterWorld(5, "ps-1", Ids.New());
            Assert.AreEqual(1, rig.Sessions.Count("close:null"));
            Assert.AreEqual(0, rig.Sessions.CloseFinals);
            Assert.AreEqual((5L, false, EnterTexts.CouldNotLoad), rig.Gateway.Reports.Single());
        }

        [Test]
        public void ConnectionGone_MidFlow_ReleasesWhatWasOpened_AndReportsNothing()
        {
            var open = new Rig(manual: true);
            open.Flow.OnEnterWorld(5, "ps-1", Ids.New());
            open.Flow.OnConnectionGone(5);
            open.Sessions.CompleteOpen(open.Sessions.Next("open"), FakeSessions.DefaultOpen(open.Sessions.All[0]));
            Assert.AreEqual(0, open.Host.Spawns.Count);
            Assert.AreEqual(1, open.Sessions.Count("close:null"));
            Assert.AreEqual(0, open.Gateway.Reports.Count);

            var spawn = new Rig();
            spawn.Host.ManualSpawn = true;
            spawn.Flow.OnEnterWorld(5, "ps-1", Ids.New());
            spawn.Flow.OnConnectionGone(5);
            spawn.Host.Spawns.Single().Sink.Spawned(5);
            Assert.AreEqual("Left", spawn.Host.Despawns.Single());
            Assert.AreEqual(1, spawn.Sessions.Count("close:null"));
            Assert.AreEqual(0, spawn.Gateway.Reports.Count);
        }

        [Test]
        public void ADuplicateEnter_ForOneConnection_IsIgnored()
        {
            var rig = new Rig();
            string id = Ids.New();
            rig.Flow.OnEnterWorld(5, "ps-1", id);
            rig.Flow.OnEnterWorld(5, "ps-1", id);
            Assert.AreEqual(1, rig.Sessions.Opens);
            Assert.AreEqual(1, rig.Flow.Duplicates);
            Assert.AreEqual(1, rig.Gateway.Reports.Count);
        }

        [Test]
        public void Property_EveryEnter_EndsInExactlyOneReport_AndNothingIsReportedAfterTheConnectionIsGone()
        {
            for (int seed = 1; seed <= 600; seed++)
            {
                var rnd = new Random(seed);
                var rig = new Rig(manual: rnd.Next(2) == 0);
                rig.Host.ManualSpawn = rnd.Next(3) == 0;
                rig.Host.SpawnFails = rnd.Next(4) == 0;
                rig.Host.AcceptReason = rnd.Next(5) == 0 ? LinkEnterReason.Maintenance : LinkEnterReason.Ok;
                rig.Host.Players = rnd.Next(6) == 0 ? 100 : 0;
                var statuses = Enum.GetValues(typeof(DbStatus)).Cast<DbStatus>().ToArray();
                rig.Sessions.OpenResult = op => rnd.Next(3) == 0 ? new OpenResult { Status = statuses[rnd.Next(statuses.Length)], HeldHere = rnd.Next(2) == 0 } : FakeSessions.DefaultOpen(op);
                rig.Host.Evict = id => rnd.Next(2) == 0;
                bool goneAtSomePoint = rnd.Next(4) == 0;
                int goneAfterAnswers = rnd.Next(0, 3);
                int reportsWhenGone = -1;
                rig.Flow.OnEnterWorld(9, "ps-1", Ids.New());
                int answered = 0;
                for (int guard = 0; guard < 40; guard++)
                {
                    if (goneAtSomePoint && reportsWhenGone < 0 && answered >= goneAfterAnswers)
                    {
                        reportsWhenGone = rig.Gateway.Reports.Count;
                        rig.Flow.OnConnectionGone(9);
                    }
                    if (rig.Sessions.Pending.Count > 0)
                    {
                        SessionOp op = rig.Sessions.Pending[rnd.Next(rig.Sessions.Pending.Count)];
                        if (op.Kind == "open")
                            rig.Sessions.CompleteOpen(op, rig.Sessions.OpenResult(op));
                        else
                            rig.Sessions.CompleteClose(op, new SaveOutcome { Status = DbStatus.Ok });
                        answered++;
                    }
                    else if (rig.Host.ManualSpawn && rig.Host.Spawns.Count > 0 && rig.Host.Spawns.Any(sp => sp.Sink != null))
                    {
                        foreach (FakeSink sp in rig.Host.Spawns.ToList())
                            if (rnd.Next(2) == 0)
                                sp.Sink.Spawned(9);
                            else
                                sp.Sink.Failed(9, "x");
                        rig.Host.Spawns.Clear();
                        answered++;
                    }
                    else
                        break;
                }
                if (goneAtSomePoint && reportsWhenGone >= 0)
                    Assert.AreEqual(reportsWhenGone, rig.Gateway.Reports.Count, "seed " + seed + ": reported after the connection was gone");
                else
                    Assert.AreEqual(1, rig.Gateway.Reports.Count, "seed " + seed + ": every enter ends in exactly one report | " + string.Join(" ", rig.Trace));
                Assert.LessOrEqual(rig.Gateway.Reports.Count, 1, "seed " + seed);
            }
        }

        [Test]
        public void EnterReasons_MapTheTextsBackToTheClosedWireSet()
        {
            Assert.AreEqual(LinkEnterReason.Ok, EnterTexts.ReasonFor(""));
            Assert.AreEqual(LinkEnterReason.WorldFull, EnterTexts.ReasonFor(EnterTexts.Full));
            Assert.AreEqual(LinkEnterReason.CharacterUnavailable, EnterTexts.ReasonFor(EnterTexts.Held));
            Assert.AreEqual(LinkEnterReason.CharacterUnavailable, EnterTexts.ReasonFor(EnterTexts.Busy));
            Assert.AreEqual(LinkEnterReason.Maintenance, EnterTexts.ReasonFor(LinkEnterReasons.Text(LinkEnterReason.Maintenance)));
            Assert.AreEqual(LinkEnterReason.DestinationRefused, EnterTexts.ReasonFor(LinkEnterReasons.Text(LinkEnterReason.DestinationRefused)));
            Assert.AreEqual(LinkEnterReason.Failed, EnterTexts.ReasonFor("some text a hostile host made up"));
            foreach (DbStatus s in Enum.GetValues(typeof(DbStatus)))
                Assert.IsTrue(Enum.IsDefined(typeof(LinkEnterReason), EnterTexts.ReasonFor(EnterTexts.TextFor(s, false))));
            foreach (LinkEnterReason r in Enum.GetValues(typeof(LinkEnterReason)))
                if (r != LinkEnterReason.Ok)
                    Assert.IsNotEmpty(EnterTexts.TextFor(r));
        }
    }
}
#endif
