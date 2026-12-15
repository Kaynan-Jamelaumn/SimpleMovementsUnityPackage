using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// The node operations one by one (CLUSTER_SPEC E5): what the hub supplies itself so that a node cannot, what it refuses, what it returns. The database is a real in-memory provider behind a counting wrapper; the nodes are fake (no sockets), so the tests are exact.
    /// The same operations over real sockets and the three real providers are in CoreEndToEndTests.
    /// </summary>
    [TestFixture]
    public class CoreRpcTests
    {
        private UnitHub hub;
        private FakeNode city;
        private AccountRecord acct;
        private CharacterRecord hero;

        [SetUp]
        public void SetUp()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            city = FakeNode.Connect(hub, "city-1");
            acct = Seed.Account(hub.RawDb);
            hero = Seed.Character(hub.RawDb, acct);
        }

        [TearDown]
        public void TearDown() => hub.Dispose();

        // ====================================================================== AcquireLease
        [Test]
        public void AcquireLease_NeedsAGrant_AndWithoutOneNothingReachesTheDatabase()
        {
            LinkResponse none = city.Call(new RpcAcquireLease(hero.Id, RealmIds.City));
            Assert.AreEqual(RpcOutcome.Refused, none.Outcome);
            Assert.AreEqual(RefuseReason.NotHeld, none.Refuse);
            Assert.AreEqual(0, hub.TestDbCalls("AcquireLease"), "a node that was never given a grant never touches the character");
            CharacterRecord other = Seed.Character(hub.RawDb, acct);
            Seed.Grant(hub, city, acct, other); // a grant for ANOTHER character
            Assert.AreEqual(RefuseReason.NotHeld, city.Call(new RpcAcquireLease(hero.Id, RealmIds.City)).Refuse);
            Assert.IsNull(hub.RawDb.GetCharacter(hero.Id).Lease);
            Assert.AreEqual(0, hub.TestDbCalls("AcquireLease"));
        }

        [Test]
        public void AcquireLease_WithAGrant_GivesTheLeaseToTheLinksIdentity_TheAccountIsTheGrants_TheClockIsTheHubs()
        {
            Seed.Grant(hub, city, acct, hero);
            long before = hub.Core.Clock.NowMs;
            LinkResponse r = city.Call(new RpcAcquireLease(hero.Id, RealmIds.City));
            Assert.AreEqual(RpcOutcome.Executed, r.Outcome);
            Assert.AreEqual(DbStatus.Ok, r.Status);
            LinkGrant g = Seed.GrantOf(r);
            Assert.AreEqual(1, g.Character.Epoch);
            Assert.AreEqual("city-1", g.Character.Lease.Host.ServerId, "the host is the authenticated link, not anything the node wrote");
            Assert.AreEqual(city.Session.Generation, g.Character.Lease.Host.Generation);
            Assert.AreEqual("city", g.Character.Lease.Host.Realm);
            Assert.AreEqual(hub.Core.Context.Pseudonyms.For("city-1", acct.Id), g.Character.Pseudonym, "a pseudonym stands for the account");
            Assert.AreEqual(2, g.Character.SectionCount, "the character's sections come with the grant");
            Assert.That(g.Character.Lease.RemainingMs, Is.InRange((long)hub.Core.Context.Timing.LeaseMs - 5, (long)hub.Core.Context.Timing.LeaseMs), "a duration of the hub's lease TTL");
            CharacterRecord stored = hub.RawDb.GetCharacter(hero.Id);
            Assert.AreEqual(before + hub.Core.Context.Timing.LeaseMs, stored.Lease.ExpiresMs, "the expiry is the HUB's clock plus the TTL");
            Assert.AreEqual(0, hub.Core.Grants.Outstanding, "the grant was consumed with the lease");
            Assert.AreEqual(1, hub.Services.Count("LeaseAcquired city-1"));
            foreach (byte[] raw in city.Link.RawMessages())
            {
                Assert.IsFalse(Contains(raw, System.Text.Encoding.UTF8.GetBytes(acct.Id)), "the account id never crosses the link");
                Assert.IsFalse(Contains(raw, System.Text.Encoding.UTF8.GetBytes(acct.Name)), "nor the account name");
            }
        }

        [Test]
        public void AcquireLease_TheRealmIsTheHubs_ANodeCannotLeaseInARealmItDoesNotHost()
        {
            Seed.Grant(hub, city, acct, hero);
            LinkResponse r = city.Call(new RpcAcquireLease(hero.Id, "dungeon:run-1"));
            Assert.AreEqual(RpcOutcome.Refused, r.Outcome);
            Assert.AreEqual(RefuseReason.Invalid, r.Refuse);
            Assert.AreEqual(0, hub.TestDbCalls("AcquireLease"));
            Assert.AreEqual(1, hub.Core.Grants.Outstanding, "a refused call does not spend the grant");
            Assert.IsNotNull(Seed.GrantOf(city.Call(new RpcAcquireLease(hero.Id, RealmIds.City))), "and the right call still works");
        }

        [Test]
        public void AcquireLease_ForACharacterOfAnotherAccount_IsNotFound_EvenWithAGrantMadeForTheWrongAccount()
        {
            AccountRecord thief = Seed.Account(hub.RawDb);
            Seed.Grant(hub, city, thief, hero); // an upstream bug or attack: a grant for the wrong account
            LinkResponse r = city.Call(new RpcAcquireLease(hero.Id, RealmIds.City));
            Assert.AreEqual(DbStatus.NotFound, r.Status, "the database checks the account the GRANT names against the character's owner");
            Assert.IsNull(hub.RawDb.GetCharacter(hero.Id).Lease);
            Assert.AreEqual(1, hub.Services.Count("LeaseRefused city-1 NotFound"));
            Assert.AreEqual(0, hub.Core.Grants.Outstanding, "a definitive answer spends the grant");
        }

        [Test]
        public void AcquireLease_AgainByTheSameHost_GetsTheSameGrant_AndTheEpochDoesNotMove()
        {
            LinkGrant first = Seed.Enter(hub, city, acct, hero);
            LinkResponse again = city.Call(new RpcAcquireLease(hero.Id, RealmIds.City)); // a repeat after a hub restart that lost its dedupe table
            Assert.AreEqual(DbStatus.Ok, again.Status);
            LinkGrant second = Seed.GrantOf(again);
            Assert.AreEqual(first.Character.Epoch, second.Character.Epoch);
            Assert.AreEqual(1, hub.RawDb.GetCharacter(hero.Id).Epoch, "no second lease was made");
            Assert.AreEqual(1, hub.TestDbCalls("AcquireLease"), "the database was asked once");
        }

        [Test]
        public void AcquireLease_TwoRequestsRacingForOneGrant_MakeOneLease()
        {
            Seed.Grant(hub, city, acct, hero);
            ulong a = city.Send(new RpcAcquireLease(hero.Id, RealmIds.City));
            ulong b = city.Send(new RpcAcquireLease(hero.Id, RealmIds.City));
            LinkResponse ra = city.WaitResponse(a), rb = city.WaitResponse(b);
            Assert.AreEqual(DbStatus.Ok, ra.Status);
            Assert.AreEqual(DbStatus.Ok, rb.Status, "the second finds the lease its own link just took");
            Assert.AreEqual(1, hub.RawDb.GetCharacter(hero.Id).Epoch);
            Assert.AreEqual(1, hub.TestDbCalls("AcquireLease"));
            Assert.AreEqual(1, hub.Services.Count("LeaseAcquired city-1"), "the enter service heard of the grant being spent once");
        }

        [Test]
        public void AcquireLease_HeldByAnotherNode_IsHeld_AndTheGrantIsSpent()
        {
            FakeNode other = FakeNode.Connect(hub, "city-2");
            Seed.Enter(hub, other, acct, hero);
            Seed.Grant(hub, city, acct, hero);
            LinkResponse r = city.Call(new RpcAcquireLease(hero.Id, RealmIds.City));
            Assert.AreEqual(DbStatus.Held, r.Status);
            Assert.AreEqual(1, hub.Services.Count("LeaseRefused city-1 Held"));
            Assert.AreEqual(0, hub.Core.Grants.Outstanding);
            Assert.AreEqual("city-2", hub.RawDb.GetCharacter(hero.Id).Lease.Host.ServerId, "the other node's lease is untouched");
        }

        [Test]
        public void AcquireLease_WhenTheDatabaseCannotAnswer_KeepsTheGrantForARetry()
        {
            Seed.Grant(hub, city, acct, hero);
            int fail = 1;
            hub.TestDb.Hook = m =>
            {
                if (m == "AcquireLease" && Interlocked.Decrement(ref fail) >= 0)
                    throw new DbUnavailableException("down");
            };
            Assert.AreEqual(DbStatus.Unavailable, city.Call(new RpcAcquireLease(hero.Id, RealmIds.City)).Status);
            Assert.AreEqual(1, hub.Core.Grants.Outstanding, "the grant was NOT spent: the database never answered");
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcAcquireLease(hero.Id, RealmIds.City)).Status, "the retry succeeds with the same grant");
            Assert.AreEqual(0, hub.Core.Grants.Outstanding);
        }

        [Test]
        public void AcquireLease_IsRefusedInMaintenanceAndWhileDraining_AndTheGrantIsKept()
        {
            Seed.Grant(hub, city, acct, hero);
            hub.Core.Registry.SetMaintenance(true);
            Assert.AreEqual(RefuseReason.Maintenance, city.Call(new RpcAcquireLease(hero.Id, RealmIds.City)).Refuse);
            hub.Core.Registry.SetMaintenance(false);
            hub.Core.Registry.SetDraining("city-1", true);
            Assert.AreEqual(RefuseReason.Draining, city.Call(new RpcAcquireLease(hero.Id, RealmIds.City)).Refuse);
            hub.Core.Registry.SetDraining("city-1", false);
            Assert.AreEqual(0, hub.TestDbCalls("AcquireLease"));
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcAcquireLease(hero.Id, RealmIds.City)).Status, "the grant was still there");
        }

        [Test]
        public void AcquireLease_AnExpiredGrant_IsUseless_TheExpiryFollowsTheHubClock()
        {
            Seed.Grant(hub, city, acct, hero, ttlMs: 10_000);
            hub.Time.Advance(10_001);
            LinkResponse r = city.Call(new RpcAcquireLease(hero.Id, RealmIds.City));
            Assert.AreEqual(RefuseReason.NotHeld, r.Refuse);
        }

        [Test]
        public void AcquireLease_AGrantDiesWithItsConnection()
        {
            HubGrant g = Seed.Grant(hub, city, acct, hero);
            city.SendMessage(new LinkClientClosed(g.ConnKey));
            Assert.AreEqual(RefuseReason.NotHeld, city.Call(new RpcAcquireLease(hero.Id, RealmIds.City)).Refuse);
        }

        [Test]
        public void AcquireLease_ADeletedCharacter_IsNotFound()
        {
            Seed.Grant(hub, city, acct, hero);
            Assert.AreEqual(DbStatus.Ok, hub.RawDb.DeleteCharacter(acct.Id, hero.Id, UnixTime.NowMs()));
            Assert.AreEqual(DbStatus.NotFound, city.Call(new RpcAcquireLease(hero.Id, RealmIds.City)).Status);
        }

        private sealed class DenyingDatabase : TestDatabase
        {
            public DenyingDatabase(IHubDatabase inner) : base(inner)
            {
            }

            public override DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs)
            {
                Enter("AcquireLease", nowMs);
                return DbResult<LeaseGrant>.Fail(DbStatus.Denied, "another hub holds the database");
            }
        }

        [Test]
        public void AcquireLease_Denied_MeansAnotherHubClaimedTheDatabase_NothingIsGiven_TheGrantIsKept_AndTheOperatorSeesAnAlarm()
        {
            using (UnitHub h = UnitHub.Create(wrap: db => new DenyingDatabase(db)))
            {
                h.StartWorkers();
                FakeNode n = FakeNode.Connect(h, "city-1");
                AccountRecord a = Seed.Account(h.RawDb);
                CharacterRecord c = Seed.Character(h.RawDb, a);
                Seed.Grant(h, n, a, c);
                LinkResponse r = n.Call(new RpcAcquireLease(c.Id, RealmIds.City));
                Assert.AreEqual(DbStatus.Denied, r.Status, "non-terminal for the character: the node backs off, it does not conclude that the session is lost");
                Assert.AreEqual(1, h.Core.Grants.Outstanding, "nothing was given, so the grant is not spent");
                Assert.AreEqual(1, h.Metrics.Counter_("sm_hub_alarms_total{kind=\"hub_epoch\"}"), "two hubs must never both grant: somebody must look");
            }
        }

        // ====================================================================== RenewLease, Save, Release
        [Test]
        public void Renew_ExtendsTheLeaseToTheHubsTimePlusTheTtl_AndRepeatingItChangesNothingElse()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            hub.Time.Advance(10_000);
            long now = hub.Core.Clock.NowMs;
            LinkResponse r = city.Call(new RpcRenewLease(Seed.Token(g)));
            Assert.AreEqual(DbStatus.Ok, r.Status);
            Assert.AreEqual((uint)hub.Core.Context.Timing.LeaseMs, ((RpcRenewResult)r.Body).LeaseRemainingMs);
            Assert.AreEqual(now + hub.Core.Context.Timing.LeaseMs, hub.RawDb.GetCharacter(hero.Id).Lease.ExpiresMs);
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcRenewLease(Seed.Token(g))).Status);
            Assert.AreEqual(now + hub.Core.Context.Timing.LeaseMs, hub.RawDb.GetCharacter(hero.Id).Lease.ExpiresMs, "a repeat extends to the same moment");
        }

        [Test]
        public void Save_CommitsUnderTheLinksIdentity_AndTheVersionsAreMonotone()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            long version = g.Character.Version;
            for (int i = 1; i <= 5; i++)
            {
                string nonce = Seed.Nonce();
                LinkResponse r = city.Call(new RpcSave(Seed.Token(g), version, Seed.Set("profile", "{\"i\":" + i + "}", nonce)));
                Assert.AreEqual(DbStatus.Ok, r.Status, Seed.Describe(r));
                var body = (RpcSaveResult)r.Body;
                Assert.AreEqual(version + 1, body.Version);
                Assert.AreEqual((uint)hub.Core.Context.Timing.LeaseMs, body.LeaseRemainingMs, "a save renews the lease");
                version = body.Version;
                CharacterRecord stored = hub.RawDb.GetCharacter(hero.Id);
                Assert.AreEqual(version, stored.Version);
                Assert.AreEqual(nonce, stored.LastNonce);
                Assert.AreEqual("{\"i\":" + i + "}", stored.Section("profile"));
            }
        }

        [Test]
        public void Save_ATokenForARealmTheNodeInventedOrAWrongEpoch_IsFenced_AndNothingIsWritten()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            LinkToken real = Seed.Token(g);
            LinkResponse wrongRealm = city.Call(new RpcSave(new LinkToken(real.CharacterId, "world", real.Epoch), g.Character.Version, Seed.Set()));
            LinkResponse wrongEpoch = city.Call(new RpcSave(new LinkToken(real.CharacterId, real.Realm, real.Epoch + 7), g.Character.Version, Seed.Set()));
            Assert.AreEqual(DbStatus.Fenced, wrongRealm.Status);
            Assert.AreEqual(DbStatus.Fenced, wrongEpoch.Status);
            Assert.AreEqual(g.Character.Version, hub.RawDb.GetCharacter(hero.Id).Version);
        }

        [Test]
        public void Save_AStaleVersion_IsAConflict_NeverAppliedTwice()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set())).Status);
            LinkResponse again = city.Call(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set()));
            Assert.AreEqual(DbStatus.Conflict, again.Status);
            Assert.AreEqual(g.Character.Version + 1, hub.RawDb.GetCharacter(hero.Id).Version);
        }

        [Test]
        public void Release_EndsTheLease_TellsTheEnterService_AndASecondReleaseIsFenced()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            LinkResponse r = city.Call(new RpcRelease(Seed.Token(g), g.Character.Version, Seed.Set("profile", "{\"final\":1}")));
            Assert.AreEqual(DbStatus.Ok, r.Status);
            CharacterRecord stored = hub.RawDb.GetCharacter(hero.Id);
            Assert.IsTrue(stored.Lease == null || stored.Lease.State == LeaseState.None);
            Assert.AreEqual("{\"final\":1}", stored.Section("profile"));
            Assert.AreEqual(1, hub.Services.Count("CharacterReleased city-1 Ok"), "a takeover waits for exactly this");
            Assert.AreEqual(DbStatus.Fenced, city.Call(new RpcRelease(Seed.Token(g), g.Character.Version + 1, null)).Status, "nobody holds it any more: the node's reconcile reads that as 'done'");
        }

        [Test]
        public void SaveMany_IsOneTransaction_AStaleItemStopsTheWholeTrade_AndTheFailingIndexIsReturned()
        {
            AccountRecord acct2 = Seed.Account(hub.RawDb);
            CharacterRecord hero2 = Seed.Character(hub.RawDb, acct2);
            LinkGrant g1 = Seed.Enter(hub, city, acct, hero);
            LinkGrant g2 = Seed.Enter(hub, city, acct2, hero2);
            var good = new[]
            {
                new LinkSaveItem(Seed.Token(g1), g1.Character.Version, Seed.Set("inventory", "{\"gold\":5}")),
                new LinkSaveItem(Seed.Token(g2), g2.Character.Version, Seed.Set("inventory", "{\"gold\":95}")),
            };
            LinkResponse ok = city.Call(new RpcSaveMany(good));
            Assert.AreEqual(DbStatus.Ok, ok.Status, Seed.Describe(ok));
            CollectionAssert.AreEqual(new[] { g1.Character.Version + 1, g2.Character.Version + 1 }, ((RpcSaveManyResult)ok.Body).Versions);
            var stale = new[]
            {
                new LinkSaveItem(Seed.Token(g1), g1.Character.Version + 1, Seed.Set("inventory", "{\"gold\":0}")),
                new LinkSaveItem(Seed.Token(g2), g2.Character.Version, Seed.Set("inventory", "{\"gold\":100}")), // stale
            };
            LinkResponse bad = city.Call(new RpcSaveMany(stale));
            Assert.AreEqual(DbStatus.Conflict, bad.Status);
            Assert.AreEqual(1, ((RpcSaveManyFailure)bad.Body).FailedIndex);
            Assert.AreEqual("{\"gold\":5}", hub.RawDb.GetCharacter(hero.Id).Section("inventory"), "nothing of a failed trade is written, not even the item that was fine");
            Assert.AreEqual("{\"gold\":95}", hub.RawDb.GetCharacter(hero2.Id).Section("inventory"));
        }

        // ====================================================================== the section policy
        [Test]
        public void Save_ASectionTheGameDoesNotWrite_IsRefusedBeforeTheProvider_AndIsAStrike()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            int before = hub.TestDbCalls("Save");
            LinkResponse r = city.CallWild(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set()), "profile", "evil_section");
            Assert.AreEqual(RpcOutcome.Executed, r.Outcome);
            Assert.AreEqual(DbStatus.PolicyViolation, r.Status);
            Assert.AreEqual(before, hub.TestDbCalls("Save"), "the policy is enforced HERE: the provider was never reached");
            Assert.AreEqual(g.Character.Version, hub.RawDb.GetCharacter(hero.Id).Version);
        }

        [Test]
        public void ANodeThatTripsThePolicyRepeatedly_IsFrozen_SavesAreRefused_RenewAndReleaseAreNot_AndAnOperatorCanThawIt()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            for (int i = 0; i < hub.Core.Context.Limits.FreezeStrikes; i++)
            {
                Assert.IsFalse(hub.Core.Registry.IsFrozen("city-1"), "not yet at strike " + i);
                Assert.AreEqual(DbStatus.PolicyViolation, city.CallWild(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set()), "profile", "evil_section").Status);
            }
            Assert.IsTrue(Wait.Until(() => hub.Core.Registry.IsFrozen("city-1")), "five strikes within the window");
            Assert.AreEqual(1, hub.Metrics.GaugeValue("sm_hub_frozen_nodes"));
            Assert.AreEqual(1, hub.Metrics.Counter_("sm_hub_alarms_total{kind=\"node_frozen\"}"));
            Assert.IsTrue(hub.RawDb.ReadAudit(100, null).Any(a => a.Kind == "node.frozen" && a.ServerId == "city-1"), "an audit row says who was frozen");
            // frozen: the writes that change a character are refused ...
            Assert.AreEqual(RefuseReason.Frozen, city.Call(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set())).Refuse);
            Assert.AreEqual(RefuseReason.Frozen, city.Call(new RpcSaveMany(new[] { new LinkSaveItem(Seed.Token(g), g.Character.Version, Seed.Set()) })).Refuse);
            Assert.AreEqual(RefuseReason.Frozen, city.Call(new RpcBeginTransfer(Seed.Token(g), g.Character.Version, Seed.Set(), "city-2", "")).Refuse);
            // ... renew and release stay allowed so that it can give characters back
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcRenewLease(Seed.Token(g))).Status);
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcRelease(Seed.Token(g), g.Character.Version, null)).Status);
            // the freeze survives a link flap of the same process
            hub.Core.Handler.OnLinkClosed(city.Link, LinkCloseReason.PeerClosed);
            FakeNode again = FakeNode.Connect(hub, "city-1", after: city);
            Assert.IsTrue(again.Session.Resumed);
            Assert.IsTrue(hub.Core.Registry.IsFrozen("city-1"));
            Assert.AreEqual(RefuseReason.Frozen, again.Call(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set())).Refuse);
            // a frozen node is given no NEW character either (F12): the grant stays unused, and the node can still give back what it has
            CharacterRecord another = Seed.Character(hub.RawDb, acct);
            Seed.Grant(hub, again, acct, another);
            Assert.AreEqual(RefuseReason.Frozen, again.Call(new RpcAcquireLease(another.Id, RealmIds.City)).Refuse);
            // an operator thaws it
            Assert.IsTrue(hub.Core.Registry.Unfreeze("city-1", "operator"));
            Assert.AreEqual(0, hub.Metrics.GaugeValue("sm_hub_frozen_nodes"));
            LinkGrant g2 = Seed.GrantOf(again.Call(new RpcAcquireLease(another.Id, RealmIds.City)));
            Assert.AreEqual(DbStatus.Ok, again.Call(new RpcSave(Seed.Token(g2), g2.Character.Version, Seed.Set())).Status);
            Assert.IsFalse(hub.Core.Registry.Unfreeze("city-1", "operator"), "nothing to thaw");
        }

        [Test]
        public void StrikesThatAreFarApart_NeverFreezeAnHonestNode()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            for (int i = 0; i < 20; i++)
            {
                Assert.AreEqual(DbStatus.PolicyViolation, city.CallWild(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set()), "profile", "evil_section").Status);
                hub.Time.Advance(hub.Core.Context.Limits.FreezeWindowMs / 2);
            }
            Assert.IsFalse(hub.Core.Registry.IsFrozen("city-1"), "one strike every half window is never five within a window");
        }

        // ====================================================================== Report
        [Test]
        public void Report_IsAHint_TheKindIsAClosedList_TheServerIdIsTheLinks_TheDetailIsClipped()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            string detail = new string('d', 256);
            LinkResponse r = city.Call(new RpcReport(ReportKind.Evidence, hero.Id, detail));
            Assert.AreEqual(RpcOutcome.Executed, r.Outcome);
            Assert.AreEqual(DbStatus.Ok, r.Status);
            AuditEntry row = hub.RawDb.ReadAudit(100, null).First(a => a.Kind == "node.evidence");
            Assert.AreEqual("city-1", row.ServerId, "the server id of an audit row is the authenticated node");
            Assert.AreEqual(hero.Id, row.CharacterId);
            Assert.AreEqual("", row.AccountId, "no account crosses from a node into the trail");
            Assert.LessOrEqual(row.Detail.Length, 256);
            foreach ((ReportKind kind, string expected) in new[] { (ReportKind.ConservationDelta, "node.conservation"), (ReportKind.ClientAbuse, "node.client_abuse"), (ReportKind.NodeAnomaly, "node.anomaly"), (ReportKind.Info, "node.info") })
            {
                Assert.AreEqual(DbStatus.Ok, city.Call(new RpcReport(kind, "", "x")).Status);
                Assert.IsTrue(hub.RawDb.ReadAudit(100, null).Any(a => a.Kind == expected && a.ServerId == "city-1"), expected);
            }
            Assert.IsTrue(hub.RawDb.ReadAudit(100, null).Where(a => a.Kind.StartsWith("node.", StringComparison.Ordinal)).All(a => !AuditKinds.IsReserved(a.Kind)), "a node's report never writes one of the database's own kinds");
        }

        [Test]
        public void Report_ForACharacterTheNodeDoesNotHold_IsRefused_NotHeld()
        {
            CharacterRecord foreign = Seed.Character(hub.RawDb, Seed.Account(hub.RawDb));
            Assert.AreEqual(RefuseReason.NotHeld, city.Call(new RpcReport(ReportKind.Evidence, foreign.Id, "x")).Refuse);
            Assert.AreEqual(RefuseReason.NotHeld, city.Call(new RpcReport(ReportKind.Evidence, new string('9', 32), "x")).Refuse, "a character that does not exist looks the same");
            Assert.IsFalse(hub.RawDb.ReadAudit(100, null).Any(a => a.CharacterId == foreign.Id && a.Kind.StartsWith("node.", StringComparison.Ordinal)), "no node row about somebody else's character");
        }

        [Test]
        public void Report_AtMostTwentyRowsASecondPerNode_TheRestAreCountedNotStored()
        {
            for (int i = 0; i < 25; i++)
                city.Send(new RpcReport(ReportKind.Info, "", "burst " + i));
            Assert.IsTrue(Wait.Until(() => hub.Core.Database.Stats.Executed + hub.Core.Database.Stats.Refused >= 25));
            Assert.AreEqual(20, hub.RawDb.ReadAudit(1000, null).Count(a => a.Kind == "node.info"));
            Assert.AreEqual(5, hub.Core.Database.Stats.AuditDropped);
            Assert.AreEqual(5, hub.Metrics.Counter_("sm_hub_audit_dropped_total"));
            Assert.AreEqual(5, city.Link.Messages<LinkResponse>().Count(r => r.Outcome == RpcOutcome.Refused && r.Refuse == RefuseReason.Budget));
            hub.Time.Advance(1000);
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcReport(ReportKind.Info, "", "later")).Status, "the budget refills with the hub's clock");
        }

        [Test]
        public void Report_AConservationDelta_IsAStrike_Too()
        {
            for (int i = 0; i < hub.Core.Context.Limits.FreezeStrikes; i++)
                Assert.AreEqual(DbStatus.Ok, city.Call(new RpcReport(ReportKind.ConservationDelta, "", "gold appeared")).Status);
            Assert.IsTrue(Wait.Until(() => hub.Core.Registry.IsFrozen("city-1")), "a node whose own books do not add up is frozen");
        }

        // ====================================================================== GetCharacterHeader
        [Test]
        public void GetCharacterHeader_OnlyForACharacterTheNodeHolds_AndNothingElseLooksDifferent()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            LinkResponse mine = city.Call(new RpcGetCharacterHeader(hero.Id));
            Assert.AreEqual(DbStatus.Ok, mine.Status);
            LinkCharacter h = ((RpcHeaderResult)mine.Body).Header;
            Assert.AreEqual(0, h.SectionCount, "no sections: a header");
            Assert.AreEqual(g.Character.Version, h.Version);
            Assert.AreEqual(hub.Core.Context.Pseudonyms.For("city-1", acct.Id), h.Pseudonym);
            Assert.IsNotNull(h.Lease);

            FakeNode other = FakeNode.Connect(hub, "city-2");
            Assert.AreEqual(RefuseReason.NotHeld, other.Call(new RpcGetCharacterHeader(hero.Id)).Refuse, "another node's character");
            Assert.AreEqual(RefuseReason.NotHeld, other.Call(new RpcGetCharacterHeader(new string('7', 32))).Refuse, "a character that does not exist: the same answer");
            CharacterRecord deleted = Seed.Character(hub.RawDb, acct);
            hub.RawDb.DeleteCharacter(acct.Id, deleted.Id, UnixTime.NowMs());
            Assert.AreEqual(RefuseReason.NotHeld, city.Call(new RpcGetCharacterHeader(deleted.Id)).Refuse, "a deleted one too");
        }

        [Test]
        public void GetCharacterHeader_IsAlsoAllowedForACharacterThisNodeHoldsAGrantFor()
        {
            Seed.Grant(hub, city, acct, hero);
            Assert.AreEqual(DbStatus.Ok, city.Call(new RpcGetCharacterHeader(hero.Id)).Status);
            hub.Time.Advance(31_000);
            Assert.AreEqual(RefuseReason.NotHeld, city.Call(new RpcGetCharacterHeader(hero.Id)).Refuse, "the grant ran out");
        }

        // ====================================================================== AllocateRun
        [Test]
        public void AllocateRun_GoesToTheRunService_WithAKeyScopedToTheCallingNode()
        {
            FakeNode other = FakeNode.Connect(hub, "city-2");
            var seen = new List<RunAllocationRequest>();
            hub.Services.OnAllocate = r =>
            {
                lock (seen)
                    seen.Add(r);
                return RpcAllocateRunResult.Ok("run:abc", "dungeon-1");
            };
            LinkResponse a = city.Call(new RpcAllocateRun("party-1", "forest", new[] { "m1", "m2" }));
            LinkResponse again = city.Call(new RpcAllocateRun("party-1", "forest", new[] { "m1" }));
            LinkResponse b = other.Call(new RpcAllocateRun("party-1", "forest", new[] { "m9" }));
            Assert.AreEqual(DbStatus.Ok, a.Status);
            var body = (RpcAllocateRunResult)a.Body;
            Assert.AreEqual(AllocateOutcome.Ok, body.Outcome);
            Assert.AreEqual("run:abc", body.RunId);
            Assert.AreEqual("dungeon-1", body.DestNodeId);
            Assert.AreEqual(3, seen.Count);
            Assert.AreEqual(seen[0].ScopedKey, seen[1].ScopedKey, "the same city and key: the same run");
            Assert.AreNotEqual(seen[0].ScopedKey, seen[2].ScopedKey, "ANOTHER city writing the same key is a different key: it can never reach this city's run");
            Assert.AreEqual(RunKeys.Scope("city-1", RealmIds.City, "party-1"), seen[0].ScopedKey);
            CollectionAssert.AreEqual(new[] { "m1", "m2" }, seen[0].Members);
            Assert.AreEqual("forest", seen[0].PresetKey);
            Assert.AreSame(city.Session, seen[0].City);
            Assert.IsNotNull(again);
            Assert.IsNotNull(b);
        }

        [Test]
        public void AllocateRun_Maintenance_IsRefused_ANullAnswerIsNoCapacity_AndAServiceThatThrowsIsAnUnavailable()
        {
            hub.Core.Registry.SetMaintenance(true);
            Assert.AreEqual(RefuseReason.Maintenance, city.Call(new RpcAllocateRun("k", "p", new[] { "m" })).Refuse);
            hub.Core.Registry.SetMaintenance(false);
            hub.Services.OnAllocate = r => null;
            var none = (RpcAllocateRunResult)city.Call(new RpcAllocateRun("k", "p", new[] { "m" })).Body;
            Assert.AreEqual(AllocateOutcome.NoCapacity, none.Outcome, "no orchestrator answer: no capacity, and NO fallback to a local run");
            hub.Services.OnAllocate = r => throw new InvalidOperationException("orchestrator bug");
            LinkResponse boom = city.Call(new RpcAllocateRun("k", "p", new[] { "m" }));
            Assert.AreEqual(DbStatus.Unavailable, boom.Status);
            Assert.GreaterOrEqual(hub.Metrics.Counter_("sm_hub_alarms_total{kind=\"op_fault\"}"), 1);
        }

        [Test]
        public void AllocateRun_RunsOnItsOwnWorkers_ASlowOrchestratorNeverDelaysASave()
        {
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            var gate = new ManualResetEventSlim(false);
            var entered = new ManualResetEventSlim(false);
            hub.Services.OnAllocate = r =>
            {
                entered.Set();
                gate.Wait(20_000);
                return RpcAllocateRunResult.NoCapacity();
            };
            ulong alloc = city.Send(new RpcAllocateRun("k", "p", new[] { "m" }));
            Assert.IsTrue(entered.Wait(5_000));
            LinkResponse save = city.Call(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set()), waitMs: 3_000);
            Assert.IsNotNull(save, "the save was answered while the allocation still waits for its host");
            Assert.AreEqual(DbStatus.Ok, save.Status);
            Assert.IsNull(city.WaitResponse(alloc, 50), "the allocation is still running");
            gate.Set();
            Assert.IsNotNull(city.WaitResponse(alloc));
        }

        // ====================================================================== the clock
        [Test]
        public void EveryDatabaseCall_CarriesTheHubsClock_NeverAnythingElse()
        {
            long start = hub.Core.Clock.NowMs;
            LinkGrant g = Seed.Enter(hub, city, acct, hero);
            hub.Time.Advance(1_000);
            city.Call(new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set()));
            hub.Time.Advance(1_000);
            city.Call(new RpcRenewLease(Seed.Token(g)));
            hub.Time.Advance(1_000);
            city.Call(new RpcReport(ReportKind.Info, "", "x"));
            long end = hub.Core.Clock.NowMs;
            long[] values = hub.TestDb.NowValues.ToArray();
            Assert.GreaterOrEqual(values.Length, 4);
            foreach (long v in values)
                Assert.That(v, Is.InRange(start, end), "a time the database saw was not the hub's");
            Assert.AreEqual(3_000, values.Max() - values.Min(), "and it moved exactly as far as the hub's clock did: nothing a node said could change it");
        }

        private static bool Contains(byte[] haystack, byte[] needle)
        {
            if (needle.Length == 0)
                return true;
            for (int i = 0; i + needle.Length <= haystack.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && haystack[i + j] == needle[j])
                    j++;
                if (j == needle.Length)
                    return true;
            }
            return false;
        }
    }
}
