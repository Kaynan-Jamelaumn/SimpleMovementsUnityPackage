using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// The redirect saga as far as the node link goes (spec G2, DESIGN2 3.4): BeginTransfer, AcceptTransfer and AbortTransfer. The hub chooses the destination, makes the transfer id and the secret, stores only the hash and hands the secret to the saga service; a node
    /// learns none of them. The redeem step (the client presenting the secret through the hub) is what the saga's coordinator does in a later task: here a test plays it with the database's own call.
    /// </summary>
    [TestFixture]
    public class CoreTransferTests
    {
        private UnitHub hub;
        private FakeNode city, city2, dungeon;
        private AccountRecord acct;
        private CharacterRecord hero;
        private LinkGrant grant;
        private const string RunId = "run:abc";

        [SetUp]
        public void SetUp()
        {
            hub = UnitHub.Create(wrap: db => new HashProbingDatabase(db));
            hub.StartWorkers();
            city = FakeNode.Connect(hub, "city-1");
            city2 = FakeNode.Connect(hub, "city-2");
            dungeon = FakeNode.Connect(hub, "dungeon-1", NodeRole.Dungeon);
            acct = Seed.Account(hub.RawDb);
            hero = Seed.Character(hub.RawDb, acct);
            grant = Seed.Enter(hub, city, acct, hero);
            Assert.AreEqual(DbStatus.Ok, hub.RawDb.PutRun(new RunRecord { RunId = RunId, HostId = "dungeon-1", HostGeneration = dungeon.Session.Generation, State = RunState.Open, Members = hero.Id, CreatedMs = 1, ExpiresMs = long.MaxValue / 4 }, UnixTime.NowMs()));
        }

        [TearDown]
        public void TearDown() => hub.Dispose();

        private LinkResponse Begin(string dest = "dungeon-1", string run = RunId, LinkRole role = LinkRole.None, FakeNode from = null, LinkGrant g = null)
        {
            g = g ?? grant;
            return (from ?? city).Call(new RpcBeginTransfer(Seed.Token(g), g.Character.Version, Seed.Set("profile", "{\"final\":1}"), dest, run, role));
        }

        private TransferBegun LastBegun() => hub.Services.Transfers.Last();

        private static bool Contains(byte[] hay, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= hay.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j])
                    j++;
                if (j == needle.Length)
                    return true;
            }
            return false;
        }

        /// <summary>What the saga's coordinator does when the client presents the secret through the hub: one database call that moves the ticket to Redeemed.</summary>
        private void Redeem(TransferBegun tb, FakeNode destination)
        {
            string hash = RedirectSecret.Hash(tb.TransferId, tb.Secret);
            DbResult<RedeemGrant> r = hub.RawDb.RedeemTransfer(tb.TransferId, hash, new HostRef(destination.NodeId, destination.Session.Generation, tb.DestRealm), "channel-binding-" + tb.TransferId, hub.Core.Clock.NowMs, destination.Session.Incarnation, 1);
            Assert.IsTrue(r.IsOk, r.ToString());
        }

        // ====================================================================== BeginTransfer
        [Test]
        public void BeginTransfer_TheHubChoosesTheDestinationTheIdAndTheSecret_TheNodeLearnsOnlyTheIdTheExpiryTheEpochAndTheRun()
        {
            LinkResponse r = Begin();
            Assert.AreEqual(RpcOutcome.Executed, r.Outcome);
            Assert.AreEqual(DbStatus.Ok, r.Status, Seed.Describe(r));
            var b = (RpcBeginTransferResult)r.Body;
            Assert.IsTrue(Ids.IsWellFormed(b.TransferId));
            Assert.AreEqual((uint)hub.Core.Context.Timing.TransferTtlMs, b.ExpiresInMs, "a duration: the ticket's life");
            Assert.AreEqual(grant.Character.Epoch, b.Epoch);
            Assert.AreEqual(RunId, b.RunId);

            TransferBegun tb = LastBegun();
            Assert.AreEqual(b.TransferId, tb.TransferId);
            Assert.AreEqual(32, tb.Secret.Length);
            Assert.IsTrue(tb.Secret.Any(x => x != 0), "a random secret");
            Assert.AreEqual(hero.Id, tb.CharacterId);
            Assert.AreEqual(acct.Id, tb.AccountId, "the saga knows the account: it is hub-internal");
            Assert.AreEqual("dungeon-1", tb.DestNodeId);
            Assert.AreEqual("127.0.0.1", tb.DestHost, "where the destination lives is the allow-list's word, not the node's");
            Assert.AreEqual(7101, tb.DestPort);
            Assert.AreEqual(dungeon.Session.Generation, tb.DestGeneration);
            Assert.AreEqual(RealmIds.Dungeon(RunId), tb.DestRealm);
            Assert.AreEqual(RunId, tb.RunId);
            Assert.AreSame(city.Session, tb.Source);
            Assert.AreEqual(b.ExpiresInMs, tb.ExpiresInMs);

            TransferInfo row = hub.RawDb.GetTransfer(b.TransferId);
            Assert.AreEqual("dungeon-1", row.ToServer);
            Assert.AreEqual(dungeon.Session.Generation, row.ToGeneration, "the ticket is for THIS incarnation of the destination");
            Assert.AreEqual(RealmIds.Dungeon(RunId), row.ToRealm);
            Assert.AreEqual(TransferState.Begun, row.State);
            Assert.AreEqual("city-1", row.From.ServerId);
            Assert.AreEqual(RedirectSecret.Hash(b.TransferId, tb.Secret), row.SecretHash, "only the HASH of the secret is stored");
            Assert.AreEqual(1, hub.Metrics.Counter_("sm_hub_redirects_total{result=\"begun\"}"));
        }

        [Test]
        public void BeginTransfer_TheSecretTheHashAndTheAddressNeverReachAnyNodeALogAMetricOrAnAuditRow()
        {
            Begin();
            TransferBegun tb = LastBegun();
            string hash = RedirectSecret.Hash(tb.TransferId, tb.Secret);
            string hex = Hex.Encode(tb.Secret);
            string b64 = Convert.ToBase64String(tb.Secret);
            foreach (FakeNode n in new[] { city, city2, dungeon })
                foreach (byte[] raw in n.Link.RawMessages())
                {
                    Assert.IsFalse(Contains(raw, tb.Secret), "the raw secret in a frame to " + n.NodeId);
                    Assert.IsFalse(Contains(raw, Encoding.ASCII.GetBytes(hex)), "the secret as hex in a frame to " + n.NodeId);
                    Assert.IsFalse(Contains(raw, Encoding.ASCII.GetBytes(hash)), "the hash in a frame to " + n.NodeId + ": a node never learns what it could use to forge a redemption");
                }
            foreach (byte[] raw in city.Link.RawMessages())
                Assert.IsFalse(Contains(raw, Encoding.ASCII.GetBytes("127.0.0.1")), "the node that begins a transfer is never told where the destination lives");
            string logs = hub.Log.All();
            string metrics = hub.Metrics.Dump();
            string audit = string.Join("\n", hub.RawDb.ReadAudit(100000, null).Select(a => a.ToString()));
            foreach (string leak in new[] { hex, b64, hash })
            {
                StringAssert.DoesNotContain(leak, logs);
                StringAssert.DoesNotContain(leak, metrics);
                StringAssert.DoesNotContain(leak, audit);
            }
            Assert.AreEqual("TransferBegun(secret redacted)", tb.ToString(), "the object that carries the secret never prints it");
        }

        [Test]
        public void BeginTransfer_FreezesTheSource_FromTheCommitOn()
        {
            Assert.AreEqual(DbStatus.Ok, Begin().Status);
            Assert.AreEqual(DbStatus.Frozen, city.Call(new RpcSave(Seed.Token(grant), grant.Character.Version + 1, Seed.Set())).Status, "the source may no longer write");
            Assert.AreEqual(DbStatus.Frozen, city.Call(new RpcRenewLease(Seed.Token(grant))).Status);
            Assert.AreEqual(LeaseState.InTransit, hub.RawDb.GetCharacter(hero.Id).Lease.State);
            Assert.AreEqual(DbStatus.Frozen, Begin().Status, "a second BeginTransfer: frozen, never a second ticket");
            Assert.AreEqual(1, hub.Services.Transfers.Count);
        }

        [Test]
        public void BeginTransfer_ADestinationTheNodeCannotChoose_IsRefusedBeforeTheCommit_AndNothingIsFrozen()
        {
            FakeNode notReady = FakeNode.Connect(hub, "rogue-1", report: false);
            FakeNode dungeon2 = FakeNode.Connect(hub, "dungeon-2", NodeRole.Dungeon);
            var attempts = new (string dest, string run, LinkRole role, FakeNode from, string why)[]
            {
                ("nobody-1", RunId, LinkRole.None, city, "an unknown node"),
                ("city-1", "", LinkRole.None, city, "the node itself (a local hop is not a transfer)"),
                ("rogue-1", "", LinkRole.None, city, "a node that has not reported is not accepting"),
                ("dungeon-1", "", LinkRole.None, city, "a dungeon needs a run"),
                ("city-2", RunId, LinkRole.None, city, "a city destination has no run"),
                ("dungeon-2", RunId, LinkRole.None, dungeon, "dungeon to dungeon"),
            };
            foreach (var a in attempts)
            {
                LinkResponse r = a.from == dungeon
                    ? dungeon.Call(new RpcBeginTransfer(new LinkToken(hero.Id, "dungeon:run:abc", 1), 1, Seed.Set(), a.dest, a.run, a.role))
                    : Begin(a.dest, a.run, a.role);
                Assert.AreEqual(RpcOutcome.Refused, r.Outcome, a.why);
                Assert.AreEqual(RefuseReason.Invalid, r.Refuse, a.why);
            }
            hub.Core.Registry.SetDraining("dungeon-1", true);
            Assert.AreEqual(RefuseReason.Invalid, Begin().Refuse, "a draining destination is not accepting");
            hub.Core.Registry.SetDraining("dungeon-1", false);
            Assert.AreEqual(0, hub.TestDbCalls("BeginTransfer"), "nothing reached the database");
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcSave(Seed.Token(grant), grant.Character.Version, Seed.Set())).Status, "the character is still playable: nothing was frozen");
            Assert.IsNotNull(notReady);
            Assert.IsNotNull(dungeon2);
        }

        [Test]
        public void BeginTransfer_TheSagaAndTheRunAreAskedBeforeTheCommit()
        {
            var asked = new List<string>();
            hub.Services.OnCanBegin = (n, c, a) =>
            {
                asked.Add("can:" + n.NodeId + ":" + (c == hero.Id) + ":" + (a == acct.Id));
                return RedirectDecision.Refuse(RefuseReason.Draining);
            };
            LinkResponse r = Begin();
            Assert.AreEqual(RefuseReason.Draining, r.Refuse, "the saga cannot deliver a redirect right now");
            CollectionAssert.AreEqual(new[] { "can:city-1:True:True" }, asked);
            Assert.AreEqual(0, hub.TestDbCalls("BeginTransfer"), "nothing is frozen for a redirect nobody can deliver");

            hub.Services.OnCanBegin = (n, c, a) => RedirectDecision.Allow();
            hub.Services.OnAuthorizeEntry = (src, dst, run, c, a) =>
            {
                asked.Add("entry:" + src.NodeId + ">" + dst.NodeId + ":" + run + ":" + (c == hero.Id) + ":" + (a == acct.Id));
                return RunEntryDecision.Refuse(RefuseReason.Budget);
            };
            Assert.AreEqual(RefuseReason.Budget, Begin().Refuse, "the run is not for this character, or it is full");
            Assert.AreEqual("entry:city-1>dungeon-1:run:abc:True:True", asked.Last());
            Assert.AreEqual(0, hub.TestDbCalls("BeginTransfer"));
            Assert.AreEqual(0, hub.Services.Transfers.Count);
            hub.Services.OnAuthorizeEntry = (src, dst, run, c, a) => RunEntryDecision.Allow();
            Assert.AreEqual(DbStatus.Ok, Begin().Status);
        }

        [Test]
        public void BeginTransfer_ForACharacterTheNodeDoesNotHold_IsFenced_TheSagaIsNeverAsked_AndTheHolderIsUntouched()
        {
            int asked = 0;
            hub.Services.OnCanBegin = (n, c, a) =>
            {
                asked++;
                return RedirectDecision.Allow();
            };
            LinkResponse r = city2.Call(new RpcBeginTransfer(Seed.Token(grant), grant.Character.Version, Seed.Set(), "dungeon-1", RunId)); // the token names city-1's character: the hub makes it city-2's identity
            Assert.AreEqual(DbStatus.Fenced, r.Status);
            Assert.AreEqual(0, asked, "nothing about the account is looked at or told to anybody");
            Assert.AreEqual(0, hub.TestDbCalls("BeginTransfer"));
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcSave(Seed.Token(grant), grant.Character.Version, Seed.Set())).Status, "the real holder carries on");
        }

        [Test]
        public void BeginTransfer_ToAnyCity_PicksTheLeastLoadedPlaceableCity_NeverTheSource()
        {
            FakeNode busy = FakeNode.Connect(hub, "rogue-1");
            city2.Heartbeat(1, load: new LinkLoad(80, 0, 5, 0));
            busy.Heartbeat(1, load: new LinkLoad(10, 0, 5, 0));
            city.Heartbeat(1, load: new LinkLoad(1, 0, 5, 0)); // the source is the least loaded of all, and still never chosen
            LinkResponse r = Begin("", "", LinkRole.City);
            Assert.AreEqual(DbStatus.Ok, r.Status, Seed.Describe(r));
            TransferBegun tb = LastBegun();
            Assert.AreEqual("rogue-1", tb.DestNodeId);
            Assert.AreEqual(RealmIds.City, tb.DestRealm);
            Assert.AreEqual("", ((RpcBeginTransferResult)r.Body).RunId);
        }

        [Test]
        public void BeginTransfer_ToAnyCity_WithNoOtherCityPlaceable_IsRefused()
        {
            city2.Session.Close(LinkCloseReason.Application);
            hub.Core.Handler.OnLinkClosed(city2.Link, LinkCloseReason.Application);
            Assert.AreEqual(RefuseReason.Invalid, Begin("", "", LinkRole.City).Refuse);
            Assert.AreEqual(0, hub.TestDbCalls("BeginTransfer"));
        }

        // ====================================================================== AcceptTransfer
        [Test]
        public void AcceptTransfer_NeedsTheRedeemStep_TheHashIsTheHubs_AndOnlyTheDestinationAtItsGenerationMayAccept()
        {
            Begin();
            TransferBegun tb = LastBegun();
            LinkResponse early = dungeon.Call(new RpcAcceptTransfer(hero.Id, tb.TransferId));
            Assert.AreEqual(DbStatus.Denied, early.Status, "not redeemed: whatever a node says, the ticket was never presented by the client");
            Assert.AreEqual(1, hub.TestDbCalls("AcceptTransfer"));
            var probe = (HashProbingDatabase)hub.TestDb;
            Assert.AreEqual("", probe.PresentedHashes.Last(), "the hub presents NO hash for a ticket that was not redeemed (a provider that checked nothing would otherwise accept it)");
            LinkResponse wrongNode = city2.Call(new RpcAcceptTransfer(hero.Id, tb.TransferId));
            Assert.AreEqual(RpcOutcome.Refused, wrongNode.Outcome);
            Assert.AreEqual(RefuseReason.NotHeld, wrongNode.Refuse, "a ticket for another node: refused before the database");
            Assert.AreEqual(1, hub.TestDbCalls("AcceptTransfer"));
            Assert.AreEqual(RefuseReason.NotHeld, dungeon.Call(new RpcAcceptTransfer(hero.Id, new string('1', 32))).Refuse, "a ticket that does not exist");

            Redeem(tb, dungeon);
            LinkResponse ok = dungeon.Call(new RpcAcceptTransfer(hero.Id, tb.TransferId));
            Assert.AreEqual(DbStatus.Ok, ok.Status, Seed.Describe(ok));
            Assert.AreEqual(RedirectSecret.Hash(tb.TransferId, tb.Secret), probe.PresentedHashes.Last(), "once the client redeemed it, the hash the hub presents is the stored one: the hub's, never a node's");
            LinkGrant g = Seed.GrantOf(ok);
            Assert.AreEqual("dungeon-1", g.Character.Lease.Host.ServerId);
            Assert.AreEqual(dungeon.Session.Generation, g.Character.Lease.Host.Generation);
            Assert.AreEqual(RealmIds.Dungeon(RunId), g.Character.Lease.Host.Realm, "the realm is the ticket's, which the hub made");
            Assert.Greater(g.Character.Epoch, grant.Character.Epoch, "authority passed: a new epoch");
            Assert.AreEqual(hub.Core.Context.Pseudonyms.For("dungeon-1", acct.Id), g.Character.Pseudonym);
            Assert.AreNotEqual(grant.Character.Pseudonym, g.Character.Pseudonym, "the dungeon cannot link its pseudonym for the account to the city's");
            Assert.AreEqual(1, hub.Services.Count("TransferAccepted dungeon-1"));
            Assert.AreEqual(1, hub.Metrics.Counter_("sm_hub_redirects_total{result=\"accepted\"}"));
            // a repeat (a node that lost the answer) gets the same grant
            LinkResponse again = dungeon.Call(new RpcAcceptTransfer(hero.Id, tb.TransferId));
            Assert.AreEqual(DbStatus.Ok, again.Status);
            Assert.AreEqual(g.Character.Epoch, Seed.GrantOf(again).Character.Epoch, "idempotent: the same grant, not a second authority");
            // the new holder writes, the old one is fenced
            Assert.AreEqual(DbStatus.Ok, dungeon.Call(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set())).Status);
            Assert.AreEqual(DbStatus.Fenced, city.Call(new RpcSave(Seed.Token(grant), grant.Character.Version + 1, Seed.Set())).Status);
        }

        [Test]
        public void AcceptTransfer_ByANewProcessOfTheDestination_IsRefused_TheTicketWasForTheOldOne()
        {
            using (UnitHub h = UnitHub.Create(c => c.RequireProvenDeath = false, wrapDb: true))
            {
                h.StartWorkers();
                FakeNode c1 = FakeNode.Connect(h, "city-1");
                FakeNode d1 = FakeNode.Connect(h, "dungeon-1", NodeRole.Dungeon);
                AccountRecord a = Seed.Account(h.RawDb);
                CharacterRecord c = Seed.Character(h.RawDb, a);
                LinkGrant g = Seed.Enter(h, c1, a, c);
                h.RawDb.PutRun(new RunRecord { RunId = RunId, HostId = "dungeon-1", HostGeneration = d1.Session.Generation, State = RunState.Open, Members = c.Id, CreatedMs = 1, ExpiresMs = long.MaxValue / 4 }, UnixTime.NowMs());
                Assert.AreEqual(DbStatus.Ok, c1.Call(new RpcBeginTransfer(Seed.Token(g), g.Character.Version, Seed.Set(), "dungeon-1", RunId)).Status);
                TransferBegun tb = h.Services.Transfers.Last();
                h.Core.Handler.OnLinkClosed(d1.Link, LinkCloseReason.PeerClosed);
                FakeNode d2 = FakeNode.Connect(h, "dungeon-1", NodeRole.Dungeon); // the destination restarted: generation + 1
                Assert.Greater(d2.Session.Generation, d1.Session.Generation);
                Assert.AreEqual(RefuseReason.NotHeld, d2.Call(new RpcAcceptTransfer(c.Id, tb.TransferId)).Refuse, "the ticket names the generation it was made for");
            }
        }

        // ====================================================================== AbortTransfer
        [Test]
        public void AbortTransfer_TheSourceTakesTheCharacterBack_WithANewEpoch_AndANodeCannotAbortAnotherNodesTransfer()
        {
            Begin();
            TransferBegun tb = LastBegun();
            LinkResponse thief = city2.Call(new RpcAbortTransfer(Seed.Token(grant), tb.TransferId));
            Assert.AreEqual(DbStatus.Fenced, thief.Status, "another node's identity is forced onto the token: it is not the source");
            Assert.AreEqual(LeaseState.InTransit, hub.RawDb.GetCharacter(hero.Id).Lease.State);
            LinkResponse r = city.Call(new RpcAbortTransfer(Seed.Token(grant), tb.TransferId));
            Assert.AreEqual(DbStatus.Ok, r.Status, Seed.Describe(r));
            LinkGrant back = Seed.GrantOf(r);
            Assert.AreEqual("city-1", back.Character.Lease.Host.ServerId);
            Assert.Greater(back.Character.Epoch, grant.Character.Epoch, "a new epoch each time");
            Assert.AreEqual(1, hub.Services.Count("TransferAborted city-1"));
            Assert.AreEqual(1, hub.Metrics.Counter_("sm_hub_redirects_total{result=\"aborted\"}"));
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcSave(Seed.Token(back), back.Character.Version, Seed.Set())).Status, "playable again");
            Assert.AreNotEqual(DbStatus.Ok, city.Call(new RpcAbortTransfer(Seed.Token(back), tb.TransferId)).Status, "not idempotent: the second abort finds nothing to abort");
        }

        [Test]
        public void AnAbortedTicket_CanNeverBeAccepted()
        {
            Begin();
            TransferBegun tb = LastBegun();
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcAbortTransfer(Seed.Token(grant), tb.TransferId)).Status);
            DbResult<RedeemGrant> late = hub.RawDb.RedeemTransfer(tb.TransferId, RedirectSecret.Hash(tb.TransferId, tb.Secret), new HostRef("dungeon-1", dungeon.Session.Generation, tb.DestRealm), "chan", hub.Core.Clock.NowMs, dungeon.Session.Incarnation, 1);
            Assert.IsFalse(late.IsOk, "a late redeem of an aborted ticket is refused: " + late);
            Assert.AreNotEqual(DbStatus.Ok, dungeon.Call(new RpcAcceptTransfer(hero.Id, tb.TransferId)).Status);
        }

        // ====================================================================== the whole cycle
        [Test]
        public void ACityToDungeonAndBackCycle_KeepsOneAuthorityAtATime_EveryEpochAndVersionMovesForward_AndTheDatabaseStaysConsistent()
        {
            var epochs = new List<long> { grant.Character.Epoch };
            var versions = new List<long> { grant.Character.Version };

            Assert.AreEqual(DbStatus.Ok, Begin().Status);
            TransferBegun toDungeon = LastBegun();
            Redeem(toDungeon, dungeon);
            LinkGrant atDungeon = Seed.GrantOf(dungeon.Call(new RpcAcceptTransfer(hero.Id, toDungeon.TransferId)));
            epochs.Add(atDungeon.Character.Epoch);
            versions.Add(atDungeon.Character.Version);
            LinkResponse save = dungeon.Call(new RpcSave(Seed.Token(atDungeon), atDungeon.Character.Version, Seed.Set("progression", "{\"dungeon\":1}")));
            Assert.AreEqual(DbStatus.Ok, save.Status);
            long version = ((RpcSaveResult)save.Body).Version;
            versions.Add(version);

            // the dungeon sends the character back to "a" city
            LinkResponse back = dungeon.Call(new RpcBeginTransfer(Seed.Token(atDungeon), version, Seed.Set("progression", "{\"dungeon\":2}"), "", "", LinkRole.City));
            Assert.AreEqual(DbStatus.Ok, back.Status, Seed.Describe(back));
            TransferBegun toCity = LastBegun();
            Assert.That(toCity.DestNodeId, Is.AnyOf("city-1", "city-2"));
            Assert.AreEqual(RealmIds.City, toCity.DestRealm);
            FakeNode cityNode = toCity.DestNodeId == "city-1" ? city : city2;
            Redeem(toCity, cityNode);
            LinkGrant atCity = Seed.GrantOf(cityNode.Call(new RpcAcceptTransfer(hero.Id, toCity.TransferId)));
            epochs.Add(atCity.Character.Epoch);
            versions.Add(atCity.Character.Version);
            Assert.AreEqual("{\"dungeon\":2}", atCity.Character.Sections.First(s => s.Name == "progression").Data, "what the dungeon committed at the hand-off is what the city loaded");
            Assert.AreEqual(DbStatus.Ok, cityNode.Call(new RpcRelease(Seed.Token(atCity), atCity.Character.Version, Seed.Set("profile", "{\"bye\":1}"))).Status);

            for (int i = 1; i < epochs.Count; i++)
                Assert.Greater(epochs[i], epochs[i - 1], "epochs only go up: " + string.Join(",", epochs));
            for (int i = 1; i < versions.Count; i++)
                Assert.GreaterOrEqual(versions[i], versions[i - 1]);
            IntegrityReport integrity = hub.RawDb.CheckIntegrity();
            Assert.IsTrue(integrity.Ok, integrity.ToString());
            Assert.AreEqual(2, hub.Metrics.Counter_("sm_hub_redirects_total{result=\"accepted\"}"), "two accepts in all");
        }
    }
}
