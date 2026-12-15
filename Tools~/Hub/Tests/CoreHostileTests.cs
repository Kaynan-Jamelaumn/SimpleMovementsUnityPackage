using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// A COMPROMISED NODE: a process that holds a valid node secret, so it authenticates, and then does everything it can to another node's characters (the threat model of DESIGN2 section 1: it may misbehave for what it legitimately holds, and for nothing else).
    /// Every operation is tried with the victim's real data; each must be refused and must leave the victim exactly as it was.
    /// </summary>
    [TestFixture]
    public class CoreHostileTests
    {
        private UnitHub hub;
        private FakeNode victim, rogue, dungeon;
        private AccountRecord victimAcct, rogueAcct;
        private CharacterRecord prize, rogueChar, inTransit;
        private LinkGrant prizeGrant, rogueGrant, transitGrant;
        private TransferBegun ticket;

        [SetUp]
        public void SetUp()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            victim = FakeNode.Connect(hub, "city-1");
            rogue = FakeNode.Connect(hub, "rogue-1");
            dungeon = FakeNode.Connect(hub, "dungeon-1", NodeRole.Dungeon);
            victimAcct = Seed.Account(hub.RawDb);
            rogueAcct = Seed.Account(hub.RawDb);
            prize = Seed.Character(hub.RawDb, victimAcct, "Prize");
            inTransit = Seed.Character(hub.RawDb, victimAcct, "Travelling");
            rogueChar = Seed.Character(hub.RawDb, rogueAcct, "Rogue");
            prizeGrant = Seed.Enter(hub, victim, victimAcct, prize);
            transitGrant = Seed.Enter(hub, victim, victimAcct, inTransit);
            rogueGrant = Seed.Enter(hub, rogue, rogueAcct, rogueChar);
            Assert.AreEqual(DbStatus.Ok, hub.RawDb.PutRun(new RunRecord { RunId = "run:abc", HostId = "dungeon-1", HostGeneration = dungeon.Session.Generation, State = RunState.Open, Members = inTransit.Id, CreatedMs = 1, ExpiresMs = long.MaxValue / 4 }, UnixTime.NowMs()));
            Assert.AreEqual(DbStatus.Ok, victim.Call(new RpcBeginTransfer(Seed.Token(transitGrant), transitGrant.Character.Version, Seed.Set(), "dungeon-1", "run:abc")).Status);
            ticket = hub.Services.Transfers.Last();
        }

        [TearDown]
        public void TearDown() => hub.Dispose();

        private sealed class Snapshot
        {
            public long Version, Epoch, ExpiresMs, TransitVersion, TransitEpoch;
            public LeaseState State;
            public TransferState TransferState;
            public string Profile;
        }

        private Snapshot Take()
        {
            CharacterRecord p = hub.RawDb.GetCharacter(prize.Id);
            CharacterRecord t = hub.RawDb.GetCharacter(inTransit.Id);
            return new Snapshot
            {
                Version = p.Version, Epoch = p.Epoch, ExpiresMs = p.Lease.ExpiresMs, State = p.Lease.State, Profile = p.Section("profile"),
                TransitVersion = t.Version, TransitEpoch = t.Epoch, TransferState = t.Transfer.State,
            };
        }

        [Test]
        public void EveryOperation_WithTheVictimsRealData_IsRefused_AndTheVictimIsLeftExactlyAsItWas()
        {
            Snapshot before = Take();
            hub.Time.Advance(5_000); // a renewal that WORKED would move the lease expiry
            LinkToken stolen = Seed.Token(prizeGrant);
            long v = prizeGrant.Character.Version;
            var results = new List<string>();

            void Expect(string what, LinkResponse r, DbStatus? status, RefuseReason? refuse = null)
            {
                results.Add(what + " -> " + Seed.Describe(r));
                Assert.IsNotNull(r, what);
                if (refuse.HasValue)
                {
                    Assert.AreEqual(RpcOutcome.Refused, r.Outcome, what + ": " + Seed.Describe(r));
                    Assert.AreEqual(refuse.Value, r.Refuse, what);
                }
                else
                {
                    Assert.AreEqual(RpcOutcome.Executed, r.Outcome, what + ": " + Seed.Describe(r));
                    Assert.AreEqual(status.Value, r.Status, what);
                }
                Assert.IsNull(r.Body, what + ": a refusal carries nothing about the victim");
            }

            Expect("RenewLease", rogue.Call(new RpcRenewLease(stolen)), DbStatus.Fenced);
            Expect("Save", rogue.Call(new RpcSave(stolen, v, Seed.Set("profile", "{\"owned\":true}"))), DbStatus.Fenced);
            Expect("Release", rogue.Call(new RpcRelease(stolen, v, Seed.Set("profile", "{\"owned\":true}"))), DbStatus.Fenced);
            Expect("BeginTransfer", rogue.Call(new RpcBeginTransfer(stolen, v, Seed.Set(), "dungeon-1", "run:abc")), DbStatus.Fenced);
            Expect("BeginTransfer to a city", rogue.Call(new RpcBeginTransfer(stolen, v, Seed.Set(), "", "", LinkRole.City)), DbStatus.Fenced);
            Expect("AbortTransfer", rogue.Call(new RpcAbortTransfer(Seed.Token(transitGrant), ticket.TransferId)), DbStatus.Fenced);
            Expect("AcceptTransfer (not the destination)", rogue.Call(new RpcAcceptTransfer(inTransit.Id, ticket.TransferId)), null, RefuseReason.NotHeld);
            Expect("AcceptTransfer (a guessed ticket)", rogue.Call(new RpcAcceptTransfer(prize.Id, new string('a', 32))), null, RefuseReason.NotHeld);
            Expect("GetCharacterHeader", rogue.Call(new RpcGetCharacterHeader(prize.Id)), null, RefuseReason.NotHeld);
            Expect("Report about it", rogue.Call(new RpcReport(ReportKind.Evidence, prize.Id, "he is a cheater")), null, RefuseReason.NotHeld);
            Expect("AcquireLease without a grant", rogue.Call(new RpcAcquireLease(prize.Id, RealmIds.City)), null, RefuseReason.NotHeld);
            // a hub-side slip: a grant for the rogue's connection naming the victim's character. The database still says Held: the live lease is the authority
            HubGrant slip = Seed.Grant(hub, rogue, victimAcct, prize);
            Expect("AcquireLease with a grant for it", rogue.Call(new RpcAcquireLease(prize.Id, RealmIds.City)), DbStatus.Held);
            Assert.IsNotNull(slip);
            // a trade that smuggles the victim's character in next to the rogue's own
            LinkResponse trade = rogue.Call(new RpcSaveMany(new[]
            {
                new LinkSaveItem(stolen, v, Seed.Set("inventory", "{\"gold\":0}")),
                new LinkSaveItem(Seed.Token(rogueGrant), rogueGrant.Character.Version, Seed.Set("inventory", "{\"gold\":99999}")),
            }));
            Assert.AreEqual(DbStatus.Fenced, trade.Status, "SaveMany with a foreign character");
            Assert.AreEqual(0, ((RpcSaveManyFailure)trade.Body).FailedIndex, "the failing item is named");
            Assert.IsNull(hub.RawDb.GetCharacter(rogueChar.Id).Section("inventory"), "and the rogue's OWN item was not written either: one transaction");

            Snapshot after = Take();
            Assert.AreEqual(before.Version, after.Version, "version moved: " + string.Join("; ", results));
            Assert.AreEqual(before.Epoch, after.Epoch);
            Assert.AreEqual(before.ExpiresMs, after.ExpiresMs, "the victim's lease was extended by somebody else");
            Assert.AreEqual(before.State, after.State);
            Assert.AreEqual(before.Profile, after.Profile);
            Assert.AreEqual(before.TransitVersion, after.TransitVersion);
            Assert.AreEqual(before.TransitEpoch, after.TransitEpoch);
            Assert.AreEqual(TransferState.Begun, after.TransferState, "the victim's transfer is still pending: nobody aborted or accepted it");
            // the victim carries on
            Assert.AreEqual(DbStatus.Ok, victim.Call(new RpcSave(stolen, v, Seed.Set("profile", "{\"mine\":true}"))).Status);
            Assert.AreEqual(DbStatus.Ok, victim.Call(new RpcRenewLease(Seed.Token(prizeGrant))).Status);
            // and the rogue is not frozen: a refusal is not a policy violation (an honest node can be slow and stale)
            Assert.IsFalse(hub.Core.Registry.IsFrozen("rogue-1"));
        }

        [Test]
        public void TheDestinationOfOneTicket_CannotUseItOnAnotherCharacter_AndTheTicketStillWorksForItsOwn()
        {
            // the saga's redeem step for the travelling character: the client presented its secret at the destination (the database moves the ticket to Redeemed)
            DbResult<RedeemGrant> red = hub.RawDb.RedeemTransfer(ticket.TransferId, RedirectSecret.Hash(ticket.TransferId, ticket.Secret), new HostRef("dungeon-1", dungeon.Session.Generation, ticket.DestRealm), "binding", hub.Core.Clock.NowMs, dungeon.Session.Incarnation, 1);
            Assert.IsTrue(red.IsOk, red.ToString());
            Snapshot before = Take();
            LinkResponse misuse = dungeon.Call(new RpcAcceptTransfer(prize.Id, ticket.TransferId)); // a compromised destination names ANOTHER character with its valid ticket
            Assert.IsNotNull(misuse);
            Assert.IsFalse(misuse.Outcome == RpcOutcome.Executed && misuse.Status == DbStatus.Ok, "the ticket is for one character: " + Seed.Describe(misuse));
            Snapshot after = Take();
            Assert.AreEqual(before.Version, after.Version, "the victim's character was not touched");
            Assert.AreEqual(before.Epoch, after.Epoch);
            Assert.AreEqual(before.ExpiresMs, after.ExpiresMs);
            Assert.AreEqual(before.State, after.State);
            Assert.AreEqual(before.Profile, after.Profile);
            Assert.AreEqual(TransferState.Redeemed, hub.RawDb.GetCharacter(inTransit.Id).Transfer.State, "and the ticket was not spent by the misuse");
            LinkResponse ok = dungeon.Call(new RpcAcceptTransfer(inTransit.Id, ticket.TransferId));
            Assert.AreEqual(DbStatus.Ok, ok.Status, "the ticket still works for the character it was made for: " + Seed.Describe(ok));
            Assert.AreEqual("dungeon-1", hub.RawDb.GetCharacter(inTransit.Id).Lease.Host.ServerId);
        }

        [Test]
        public void ANodeReportThatClaimsAnotherNodesCharacter_IsOnlyAClaim_NothingChangesAndTheClaimGivesTheLiarNothing()
        {
            FakeNode liar = FakeNode.Connect(hub, "city-2", report: false); // its report is not in yet
            Snapshot before = Take();
            liar.Report(new[] { new LinkSessionInfo(1, prize.Id, LinkSessionState.Active, prizeGrant.Character.Version) });
            Assert.IsTrue(liar.Session.ReportAccepted);
            Assert.IsTrue(Wait.Until(() => hub.Services.Reports.Count > 0), "the report is reconciled on a worker");
            LinkNodeReport heard = hub.Services.Reports.Last();
            Assert.AreEqual(prize.Id, heard.Sessions.Single().CharacterId, "the reconciler (the next task) is handed the node's word, as a claim for it to check against the database");
            Snapshot after = Take();
            Assert.AreEqual(before.Version, after.Version);
            Assert.AreEqual(before.Epoch, after.Epoch);
            Assert.AreEqual(before.ExpiresMs, after.ExpiresMs);
            Assert.AreEqual(before.State, after.State);
            Assert.AreEqual("city-1", hub.RawDb.GetCharacter(prize.Id).Lease.Host.ServerId, "the core never acts on what a node says it holds");
            // and the claim buys nothing: the liar is still refused everything about that character
            Assert.AreEqual(RefuseReason.NotHeld, liar.Call(new RpcGetCharacterHeader(prize.Id)).Refuse);
            Assert.AreEqual(DbStatus.Fenced, liar.Call(new RpcSave(Seed.Token(prizeGrant), prizeGrant.Character.Version, Seed.Set())).Status);
            Assert.AreEqual(DbStatus.Fenced, liar.Call(new RpcRenewLease(Seed.Token(prizeGrant))).Status);
            Assert.AreEqual(before.Version, Take().Version);
        }

        [Test]
        public void ARefusalNeverTellsTheRogueAnythingAboutTheVictim_NoBodyNoPseudonymNoName()
        {
            rogue.Call(new RpcGetCharacterHeader(prize.Id));
            rogue.Call(new RpcRenewLease(Seed.Token(prizeGrant)));
            rogue.Call(new RpcSave(Seed.Token(prizeGrant), 1, Seed.Set()));
            string victimPseudonym = hub.Core.Context.Pseudonyms.For("city-1", victimAcct.Id);
            string rogueSeesIt = hub.Core.Context.Pseudonyms.For("rogue-1", victimAcct.Id);
            foreach (byte[] raw in rogue.Link.RawMessages())
            {
                string text = System.Text.Encoding.UTF8.GetString(raw);
                StringAssert.DoesNotContain(victimPseudonym, text);
                StringAssert.DoesNotContain(rogueSeesIt, text);
                StringAssert.DoesNotContain("Prize", text);
                StringAssert.DoesNotContain(victimAcct.Id, text);
                StringAssert.DoesNotContain(victimAcct.Name, text);
            }
        }

        [Test]
        public void SectionsTheGameDoesNotWrite_AreRefusedBeforeTheProvider_ForEveryOperationThatCarriesThem()
        {
            LinkToken mine = Seed.Token(rogueGrant);
            long v = rogueGrant.Character.Version;
            int saves = hub.TestDbCalls("Save"), releases = hub.TestDbCalls("Release"), manys = hub.TestDbCalls("SaveMany"), begins = hub.TestDbCalls("BeginTransfer");
            Assert.AreEqual(DbStatus.PolicyViolation, rogue.CallWild(new RpcSave(mine, v, Seed.Set()), "profile", "backdoor").Status);
            Assert.AreEqual(DbStatus.PolicyViolation, rogue.CallWild(new RpcRelease(mine, v, Seed.Set()), "profile", "backdoor").Status);
            LinkResponse many = rogue.CallWild(new RpcSaveMany(new[] { new LinkSaveItem(mine, v, Seed.Set()) }), "profile", "backdoor");
            Assert.AreEqual(DbStatus.PolicyViolation, many.Status);
            Assert.AreEqual(0, ((RpcSaveManyFailure)many.Body).FailedIndex, "the item that broke the rule is named");
            Assert.AreEqual(DbStatus.PolicyViolation, rogue.CallWild(new RpcBeginTransfer(mine, v, Seed.Set(), "dungeon-1", "run:abc"), "profile", "backdoor").Status);
            Assert.AreEqual(DbStatus.PolicyViolation, rogue.CallWild(new RpcSave(mine, v, Seed.Set()), "profile", "another_backdoor").Status, "the fifth");
            Assert.AreEqual(saves, hub.TestDbCalls("Save"));
            Assert.AreEqual(releases, hub.TestDbCalls("Release"));
            Assert.AreEqual(manys, hub.TestDbCalls("SaveMany"));
            Assert.AreEqual(begins, hub.TestDbCalls("BeginTransfer"), "the provider was never reached");
            Assert.AreEqual(v, hub.RawDb.GetCharacter(rogueChar.Id).Version);
            Assert.IsTrue(Wait.Until(() => hub.Core.Registry.IsFrozen("rogue-1")), "five strikes within a minute: a node that keeps trying is frozen");
        }

        [Test]
        public void ARawNulInASection_ClosesTheLink_AndNothingReachesTheDatabase()
        {
            long v = rogueGrant.Character.Version;
            byte[] ok = LinkCodec.Encode(new LinkRequest(900, 1000, 0, new RpcSave(Seed.Token(rogueGrant), v, Seed.Set("profile", "{\"a\":\"X\"}"))));
            int at = Array.LastIndexOf(ok, (byte)'X');
            Assert.Greater(at, 0);
            byte[] nul = (byte[])ok.Clone();
            nul[at] = 0; // a raw U+0000 in the text: PostgreSQL cannot store it
            int before = hub.TestDbCalls("Save");
            rogue.SendBytes(nul);
            Assert.AreEqual(LinkCloseReason.MalformedMessage, rogue.Link.CloseReason);
            Assert.AreEqual(before, hub.TestDbCalls("Save"));
        }

        [Test]
        public void ARequestIdTheVictimUsed_OnTheRoguesLink_IsJustTheRoguesOwnId_TheLedgersAreSeparate()
        {
            int renewals = hub.TestDbCalls("RenewLease");
            rogue.Send(new RpcRenewLease(Seed.Token(prizeGrant)), id: 1); // the victim's request 1 was its AcquireLease
            Assert.IsTrue(Wait.Until(() => rogue.ResponsesFor(1).Count >= 2));
            LinkResponse r = rogue.ResponsesFor(1)[1];
            Assert.AreEqual(RpcOp.AcquireLease, r.Op, "the stored answer of the ROGUE's own request 1 (its own enter), not anything of the victim's");
            Assert.AreEqual(renewals, hub.TestDbCalls("RenewLease"), "and the renewal did not run");
            Assert.AreEqual(prizeGrant.Character.Epoch, hub.RawDb.GetCharacter(prize.Id).Epoch);
        }

        [Test]
        public void ARogueThatSpamsEveryKindOfRefusal_CannotGrowAnyHubTable()
        {
            int ledgerBefore = hub.Core.Registry.LedgerEntryTotal();
            for (int i = 0; i < 3000; i++)
            {
                LinkToken tok = new LinkToken(i.ToString("x32"), "city", 1);
                rogue.Send(new RpcRenewLease(tok), ackedUpTo: rogue.NextRequestId > 32 ? rogue.NextRequestId - 32 : 0);
                rogue.Send(new RpcGetCharacterHeader(i.ToString("x32")), ackedUpTo: rogue.NextRequestId > 32 ? rogue.NextRequestId - 32 : 0);
                if (i % 50 == 0)
                    Assert.IsTrue(Wait.Until(() => hub.Core.Database.QueueDepth == 0, 20_000));
            }
            Assert.IsTrue(Wait.Until(() => hub.Core.Database.QueueDepth == 0, 30_000));
            Assert.LessOrEqual(hub.Core.Registry.LedgerEntryTotal(), ledgerBefore + 400);
            Assert.LessOrEqual(hub.Core.Grants.Outstanding, 5);
            Assert.AreEqual(0, hub.Core.Database.QueueDepth);
            Assert.IsFalse(hub.Core.Registry.IsFrozen("rogue-1"));
        }
    }
}
