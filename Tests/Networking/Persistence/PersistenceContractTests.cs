#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The contract every character database must keep (accounts, characters, leases and fencing, compare-and-swap saves, atomic
    /// multi-character saves, hand-offs). One concrete fixture per provider runs the same tests, so the providers cannot drift apart.
    /// Plain C#: no scene, no UnityEngine.
    /// </summary>
    public abstract class DatabaseContractTests
    {
        protected const long Ttl = 30_000;
        protected ManualClock clock;
        protected ICharacterDatabase db;
        private readonly Dictionary<string, long> generations = new Dictionary<string, long>();

        /// <summary>A fresh, empty database.</summary>
        protected abstract ICharacterDatabase Create();

        /// <summary>Removes what the fixture made (files, tables).</summary>
        protected virtual void Cleanup() { }

        [SetUp]
        public void SetUp()
        {
            clock = new ManualClock();
            generations.Clear();
            db = Create();
        }

        [TearDown]
        public void TearDown()
        {
            if (db != null)
                db.Dispose();
            db = null;
            Cleanup();
        }

        // ------------------------------------------------------------------ helpers
        protected HostRef Host(string server, string realm)
        {
            if (!generations.TryGetValue(server, out long g))
            {
                g = db.RegisterHost(server, clock.NowMs);
                generations[server] = g;
            }
            return new HostRef(server, g, realm);
        }

        protected AccountRecord Account(string name = "alice")
        {
            DbResult<AccountRecord> r = db.CreateAccount(name, "hash-" + name, clock.NowMs);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        protected CharacterRecord Char(AccountRecord a, string name = "Aria", string inventory = "{}")
        {
            DbResult<CharacterRecord> r = db.CreateCharacter(a.Id, name, new Dictionary<string, string> { { "inventory", inventory }, { "card", name } }, 0, clock.NowMs);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        protected LeaseGrant Take(CharacterRecord c, HostRef host)
        {
            DbResult<LeaseGrant> r = db.AcquireLease(c.Id, c.AccountId, host, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        protected static SaveSet Set(string nonce, string section, string data)
        {
            var s = new SaveSet { Nonce = nonce };
            s.Sections[section] = data;
            return s;
        }

        protected long SaveOk(LeaseGrant g, long version, string nonce, string section, string data)
        {
            DbResult<long> r = db.Save(g.Token, version, Set(nonce, section, data), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        // ------------------------------------------------------------------ accounts
        [Test]
        public void Accounts_AreUniqueWithoutCase_AndValidated()
        {
            AccountRecord a = Account("Alice");
            Assert.AreEqual(DbStatus.Exists, db.CreateAccount("ALICE", "x", clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.CreateAccount("a", "x", clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.CreateAccount("bad name!", "x", clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.CreateAccount("nohash", "", clock.NowMs).Status);
            Assert.AreEqual(a.Id, db.FindAccountByName("alice").Id);
            Assert.IsNull(db.FindAccountByName("nobody"));
            Assert.AreEqual("hash-Alice", db.GetAccount(a.Id).PasswordHash);
        }

        [Test]
        public void Accounts_CanBeUpdated_AndBanned()
        {
            AccountRecord a = Account();
            Assert.AreEqual(DbStatus.Ok, db.UpdateAccount(a.Id, "newhash", 1234, true, "cheating"));
            AccountRecord b = db.GetAccount(a.Id);
            Assert.AreEqual("newhash", b.PasswordHash);
            Assert.AreEqual(1234, b.LastLoginMs);
            Assert.IsTrue(b.Banned);
            Assert.AreEqual("cheating", b.BanReason);
            Assert.AreEqual(DbStatus.NotFound, db.UpdateAccount("missing", null, null, null, null));
        }

        // ------------------------------------------------------------------ characters
        [Test]
        public void Characters_AreListedPerAccount_NamesUnique_LimitEnforced()
        {
            AccountRecord a = Account("alice"), b = Account("bob");
            CharacterRecord c = Char(a, "Aria");
            Assert.AreEqual(1, c.Version);
            Assert.AreEqual("{}", c.Section("inventory"));
            Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(b.Id, "  aRIA ", null, 0, clock.NowMs).Status, "names are compared without case or outer spaces");
            Assert.AreEqual(DbStatus.Invalid, db.CreateCharacter(a.Id, "<b>x</b>", null, 0, clock.NowMs).Status);
            clock.Advance(1000);
            Char(a, "Bryn");
            Assert.AreEqual(DbStatus.LimitReached, db.CreateCharacter(a.Id, "Third", null, 2, clock.NowMs).Status);
            List<CharacterSummary> list = db.ListCharacters(a.Id, clock.NowMs);
            Assert.AreEqual(2, list.Count);
            Assert.AreEqual("Bryn", list[0].Name, "most recently played first");
            Assert.AreEqual(0, db.ListCharacters(b.Id, clock.NowMs).Count);
            Assert.AreEqual("Aria", db.ListCharacters(a.Id, clock.NowMs)[1].Card);
            Assert.AreEqual(c.Id, db.FindCharacterByName("aria").Id);
        }

        [Test]
        public void DeletedCharacters_FreeTheirName_AndCannotBeDeletedWhilePlayed()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a, "Aria");
            LeaseGrant g = Take(c, Host("srv", "city"));
            Assert.AreEqual(DbStatus.Held, db.DeleteCharacter(a.Id, c.Id, clock.NowMs), "somebody plays it");
            Assert.AreEqual(DbStatus.Ok, db.Release(g.Token, 1, null, clock.NowMs));
            Assert.AreEqual(DbStatus.NotFound, db.DeleteCharacter("other-account", c.Id, clock.NowMs));
            Assert.AreEqual(DbStatus.Ok, db.DeleteCharacter(a.Id, c.Id, clock.NowMs));
            Assert.IsNull(db.GetCharacter(c.Id));
            Assert.AreEqual(0, db.ListCharacters(a.Id, clock.NowMs).Count);
            Assert.AreEqual(DbStatus.Ok, db.CreateCharacter(a.Id, "Aria", null, 0, clock.NowMs).Status, "the name is free again");
            Assert.AreEqual(DbStatus.NotFound, db.AcquireLease(c.Id, a.Id, Host("srv", "city"), clock.NowMs, Ttl).Status);
        }

        // ------------------------------------------------------------------ leases
        [Test]
        public void OnlyOneHostHoldsACharacter_AndOnlyItsOwner_MayTakeIt()
        {
            AccountRecord a = Account("alice"), b = Account("bob");
            CharacterRecord c = Char(a);
            LeaseGrant g1 = Take(c, Host("srv-a", "city"));
            Assert.AreEqual(1, g1.Token.Epoch);
            Assert.AreEqual(DbStatus.Held, db.AcquireLease(c.Id, a.Id, Host("srv-b", "city"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Held, db.AcquireLease(c.Id, a.Id, Host("srv-a", "city"), clock.NowMs, Ttl).Status, "not even the same server twice");
            Assert.AreEqual(DbStatus.NotFound, db.AcquireLease(c.Id, b.Id, Host("srv-b", "city"), clock.NowMs, Ttl).Status, "another account's character");
            Assert.IsTrue(db.ListCharacters(a.Id, clock.NowMs)[0].Online);
        }

        [Test]
        public void ALeaseThatRanOut_IsVoid_AndTheSlowHolderIsFenced()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef slow = Host("srv-a", "city");
            LeaseGrant old = Take(c, slow);
            clock.Advance(Ttl + 1);
            Assert.IsFalse(db.ListCharacters(a.Id, clock.NowMs)[0].Online);
            LeaseGrant fresh = Take(c, Host("srv-b", "city"));
            Assert.AreEqual(2, fresh.Token.Epoch);
            Assert.IsNotNull(fresh.VoidedLease);
            DbResult<long> late = db.Save(old.Token, 1, Set("n", "inventory", "{\"ghost\":1}"), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Fenced, late.Status, "the slow host cannot write any more");
            Assert.AreEqual("{}", db.GetCharacter(c.Id).Section("inventory"));
            Assert.AreEqual(DbStatus.Fenced, db.Release(old.Token, 1, null, clock.NowMs));
            Assert.AreEqual(DbStatus.Fenced, db.RenewLease(old.Token, clock.NowMs, Ttl));
        }

        [Test]
        public void AHolderWhoWasOnlySlow_KeepsWritingUntilSomeoneTakesTheCharacter()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv-a", "city"));
            clock.Advance(Ttl * 3);
            Assert.AreEqual(2, SaveOk(g, 1, "n1", "inventory", "{\"a\":1}"), "nobody else holds it: the write is safe and renews the lease");
            Assert.AreEqual(DbStatus.Held, db.AcquireLease(c.Id, a.Id, Host("srv-b", "city"), clock.NowMs, Ttl).Status);
        }

        [Test]
        public void ARestartedServer_VoidsItsEarlierLeasesAtOnce()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv-a", "city"));
            long again = db.RegisterHost("srv-a", clock.NowMs);
            Assert.AreEqual(g.Token.Host.Generation + 1, again);
            Assert.IsFalse(db.ListCharacters(a.Id, clock.NowMs)[0].Online, "no waiting for a timer");
            DbResult<LeaseGrant> next = db.AcquireLease(c.Id, a.Id, new HostRef("srv-a", again, "city"), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, next.Status, next.ToString());
            Assert.AreEqual(DbStatus.Fenced, db.Save(g.Token, 1, Set("n", "inventory", "x"), clock.NowMs, Ttl).Status, "the old incarnation is a zombie");
        }

        [Test]
        public void BannedAccounts_CannotTakeACharacter()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            db.UpdateAccount(a.Id, null, null, true, "x");
            Assert.AreEqual(DbStatus.Banned, db.AcquireLease(c.Id, a.Id, Host("srv", "city"), clock.NowMs, Ttl).Status);
        }

        // ------------------------------------------------------------------ saving
        [Test]
        public void Saves_AreCompareAndSwap_OnTheVersion()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv", "city"));
            Assert.AreEqual(2, SaveOk(g, 1, "n1", "inventory", "{\"v\":2}"));
            Assert.AreEqual(DbStatus.Conflict, db.Save(g.Token, 1, Set("n2", "inventory", "{\"v\":99}"), clock.NowMs, Ttl).Status, "a repeated or stale write is refused");
            Assert.AreEqual("{\"v\":2}", db.GetCharacter(c.Id).Section("inventory"));
            Assert.AreEqual(3, SaveOk(g, 2, "n3", "wallet", "{\"gold\":5}"));
            CharacterRecord now = db.GetCharacter(c.Id);
            Assert.AreEqual(3, now.Version);
            Assert.AreEqual("n3", now.LastNonce);
            Assert.AreEqual("{\"v\":2}", now.Section("inventory"), "sections not named are left alone");
            Assert.AreEqual(2, now.Sections["inventory"].Version);
            Assert.AreEqual(3, now.Sections["wallet"].Version);
        }

        [Test]
        public void Saves_CanDeleteSections_AndAreValidated()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv", "city"));
            var del = new SaveSet { Nonce = "d" };
            del.Sections["card"] = null;
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, 1, del, clock.NowMs, Ttl).Status);
            Assert.IsNull(db.GetCharacter(c.Id).Section("card"));
            Assert.AreEqual(DbStatus.Invalid, db.Save(g.Token, 2, Set("b", "Bad Name", "x"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.TooLarge, db.Save(g.Token, 2, Set("b", "big", new string('x', CharacterRules.MaxSectionChars + 1)), clock.NowMs, Ttl).Status, "a section over the cap is TooLarge (Stage 1 said Invalid)");
            Assert.AreEqual(2, db.GetCharacter(c.Id).Version, "refused saves change nothing");
        }

        [Test]
        public void AWrongToken_IsFenced_WhateverTheVersion()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv-a", "city"));
            var wrongEpoch = new LeaseToken(c.Id, g.Token.Host, g.Token.Epoch + 1);
            var wrongHost = new LeaseToken(c.Id, Host("srv-b", "city"), g.Token.Epoch);
            var wrongRealm = new LeaseToken(c.Id, g.Token.Host.WithRealm("world"), g.Token.Epoch);
            Assert.AreEqual(DbStatus.Fenced, db.Save(wrongEpoch, 1, Set("n", "inventory", "x"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Fenced, db.Save(wrongHost, 1, Set("n", "inventory", "x"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Fenced, db.Save(wrongRealm, 1, Set("n", "inventory", "x"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.NotFound, db.Save(new LeaseToken("nope", g.Token.Host, 1), 1, Set("n", "inventory", "x"), clock.NowMs, Ttl).Status);
            Assert.AreEqual("{}", db.GetCharacter(c.Id).Section("inventory"));
        }

        [Test]
        public void Release_SavesLastAndEndsTheLease()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef city = Host("srv", "city");
            LeaseGrant g = Take(c, city);
            Assert.AreEqual(DbStatus.Ok, db.Release(g.Token, 1, Set("bye", "inventory", "{\"last\":1}"), clock.NowMs));
            CharacterRecord after = db.GetCharacter(c.Id);
            Assert.AreEqual("{\"last\":1}", after.Section("inventory"));
            Assert.IsNull(after.Lease);
            Assert.AreEqual(2, after.Version);
            Assert.AreEqual(DbStatus.Fenced, db.Save(g.Token, 2, Set("n", "inventory", "x"), clock.NowMs, Ttl).Status);
            LeaseGrant again = Take(c, city);
            Assert.AreEqual(2, again.Token.Epoch);
            Assert.AreEqual("{\"last\":1}", again.Record.Section("inventory"));
        }

        // ------------------------------------------------------------------ atomic multi-character saves
        [Test]
        public void SaveMany_IsAllOrNothing()
        {
            AccountRecord a = Account("alice"), b = Account("bob");
            CharacterRecord ca = Char(a, "Aria"), cb = Char(b, "Bryn");
            LeaseGrant ga = Take(ca, Host("srv", "city")), gb = Take(cb, Host("srv", "city"));
            var good = new List<SaveItem>
            {
                new SaveItem { Token = ga.Token, ExpectedVersion = 1, Set = Set("t1", "inventory", "{\"sword\":0}") },
                new SaveItem { Token = gb.Token, ExpectedVersion = 1, Set = Set("t1", "inventory", "{\"sword\":1}") },
            };
            DbResult<List<long>> ok = db.SaveMany(good, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, ok.Status, ok.ToString());
            Assert.AreEqual(new List<long> { 2, 2 }, ok.Value);

            // the second item is stale: NOTHING is written, not even the first
            var bad = new List<SaveItem>
            {
                new SaveItem { Token = ga.Token, ExpectedVersion = 2, Set = Set("t2", "inventory", "{\"sword\":1}") },
                new SaveItem { Token = gb.Token, ExpectedVersion = 1, Set = Set("t2", "inventory", "{\"sword\":0}") },
            };
            DbResult<List<long>> refused = db.SaveMany(bad, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Conflict, refused.Status);
            Assert.AreEqual(1, refused.Index);
            Assert.AreEqual("{\"sword\":0}", db.GetCharacter(ca.Id).Section("inventory"));
            Assert.AreEqual("{\"sword\":1}", db.GetCharacter(cb.Id).Section("inventory"));
            Assert.AreEqual(2, db.GetCharacter(ca.Id).Version);
            Assert.AreEqual(2, db.GetCharacter(cb.Id).Version);

            Assert.AreEqual(DbStatus.Invalid, db.SaveMany(new List<SaveItem> { good[0], good[0] }, clock.NowMs, Ttl).Status, "one character twice");
            Assert.AreEqual(DbStatus.Invalid, db.SaveMany(new List<SaveItem>(), clock.NowMs, Ttl).Status);
        }

        [Test]
        public void SaveMany_RefusesAFencedParticipant()
        {
            AccountRecord a = Account("alice"), b = Account("bob");
            CharacterRecord ca = Char(a, "Aria"), cb = Char(b, "Bryn");
            LeaseGrant ga = Take(ca, Host("srv-a", "city")), gb = Take(cb, Host("srv-a", "city"));
            clock.Advance(Ttl + 1);
            Take(cb, Host("srv-b", "city")); // bob's character is taken over
            var items = new List<SaveItem>
            {
                new SaveItem { Token = ga.Token, ExpectedVersion = 1, Set = Set("t", "inventory", "{\"x\":1}") },
                new SaveItem { Token = gb.Token, ExpectedVersion = 1, Set = Set("t", "inventory", "{\"x\":2}") },
            };
            DbResult<List<long>> r = db.SaveMany(items, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Fenced, r.Status);
            Assert.AreEqual(1, r.Index);
            Assert.AreEqual("{}", db.GetCharacter(ca.Id).Section("inventory"));
        }

        // ------------------------------------------------------------------ transfers
        [Test]
        public void ATransfer_HandsTheCharacterOverExactlyOnce()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant city = Take(c, Host("city-1", "city"));
            long v = SaveOk(city, 1, "n1", "inventory", "{\"potions\":3}");

            HostRef dungeon = Host("dungeon-7", "dungeon:12");
            DbResult<TransferTicket> begin = db.BeginTransfer(city.Token, v, Set("handoff", "inventory", "{\"potions\":2}"), dungeon, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, begin.Status, begin.ToString());
            TransferTicket ticket = begin.Value;
            Assert.AreEqual(v + 1, ticket.Version);

            // the source is frozen: it cannot write, renew, release or begin again
            Assert.AreEqual(DbStatus.Frozen, db.Save(city.Token, ticket.Version, Set("late", "inventory", "{\"potions\":99}"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Frozen, db.RenewLease(city.Token, clock.NowMs, Ttl));
            Assert.AreEqual(DbStatus.Frozen, db.Release(city.Token, ticket.Version, null, clock.NowMs));
            Assert.AreEqual(DbStatus.InTransit, db.AcquireLease(c.Id, a.Id, Host("city-2", "city"), clock.NowMs, Ttl).Status, "nobody else can log the character in meanwhile");

            // only the destination named on the ticket may take it
            Assert.AreEqual(DbStatus.Fenced, db.AcceptTransfer(c.Id, ticket.TransferId, Host("dungeon-8", "dungeon:12"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Fenced, db.AcceptTransfer(c.Id, ticket.TransferId, Host("dungeon-7", "dungeon:13"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.NotFound, db.AcceptTransfer(c.Id, "not-the-ticket", dungeon, clock.NowMs, Ttl).Status);

            DbResult<LeaseGrant> accepted = db.AcceptTransfer(c.Id, ticket.TransferId, dungeon, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, accepted.Status, accepted.ToString());
            Assert.AreEqual(city.Token.Epoch + 1, accepted.Value.Token.Epoch);
            Assert.AreEqual("{\"potions\":2}", accepted.Value.Record.Section("inventory"), "the destination loads exactly what the source committed");
            Assert.AreEqual(ticket.Version, accepted.Value.Record.Version);
            Assert.IsNull(accepted.Value.Record.Transfer);

            // the old holder is dead for good
            Assert.AreEqual(DbStatus.Fenced, db.Save(city.Token, ticket.Version, Set("late", "inventory", "{\"potions\":99}"), clock.NowMs, Ttl).Status);
            // an unanswered accept can be repeated: same grant, nothing changes
            DbResult<LeaseGrant> again = db.AcceptTransfer(c.Id, ticket.TransferId, dungeon, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, again.Status, again.ToString());
            Assert.AreEqual(accepted.Value.Token.Epoch, again.Value.Token.Epoch);
            // ... but nobody else can use the same ticket
            Assert.AreEqual(DbStatus.Fenced, db.AcceptTransfer(c.Id, ticket.TransferId, Host("dungeon-8", "dungeon:12"), clock.NowMs, Ttl).Status);
            // the destination now plays and saves
            Assert.AreEqual(ticket.Version + 1, SaveOk(accepted.Value, ticket.Version, "d1", "inventory", "{\"potions\":1}"));
        }

        [Test]
        public void ATransferTicket_RunsOut_AndTheCharacterIsRecoverable()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant city = Take(c, Host("city-1", "city"));
            HostRef dest = Host("dungeon-7", "dungeon:1");
            TransferTicket t = db.BeginTransfer(city.Token, 1, Set("h", "inventory", "{\"h\":1}"), dest, clock.NowMs, 5_000).Value;
            clock.Advance(5_001);
            Assert.AreEqual(DbStatus.Expired, db.AcceptTransfer(c.Id, t.TransferId, dest, clock.NowMs, Ttl).Status);
            // the committed hand-off state is what a fresh login finds
            DbResult<LeaseGrant> fresh = db.AcquireLease(c.Id, a.Id, Host("city-2", "city"), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, fresh.Status, fresh.ToString());
            Assert.AreEqual("{\"h\":1}", fresh.Value.Record.Section("inventory"));
            Assert.IsNotNull(fresh.Value.VoidedLease);
            Assert.AreEqual(DbStatus.NotFound, db.AcceptTransfer(c.Id, t.TransferId, dest, clock.NowMs, Ttl).Status, "the ticket is void now");
        }

        [Test]
        public void AnAbortedTransfer_GivesTheCharacterBackWithANewEpoch()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef cityHost = Host("city-1", "city");
            LeaseGrant city = Take(c, cityHost);
            HostRef dest = Host("dungeon-7", "dungeon:1");
            TransferTicket t = db.BeginTransfer(city.Token, 1, Set("h", "inventory", "{\"h\":1}"), dest, clock.NowMs, Ttl).Value;
            DbResult<LeaseGrant> back = db.AbortTransfer(city.Token, t.TransferId, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, back.Status, back.ToString());
            Assert.AreEqual(city.Token.Epoch + 1, back.Value.Token.Epoch);
            Assert.AreEqual(DbStatus.Fenced, db.Save(city.Token, t.Version, Set("n", "inventory", "x"), clock.NowMs, Ttl).Status, "the pre-abort token is dead");
            Assert.AreEqual(DbStatus.NotFound, db.AcceptTransfer(c.Id, t.TransferId, dest, clock.NowMs, Ttl).Status, "the destination can no longer take it");
            Assert.AreEqual(t.Version + 1, SaveOk(back.Value, t.Version, "n2", "inventory", "{\"again\":1}"));
        }

        [Test]
        public void AbortAfterTheDestinationTookIt_IsFenced()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant city = Take(c, Host("city-1", "city"));
            HostRef dest = Host("dungeon-7", "dungeon:1");
            TransferTicket t = db.BeginTransfer(city.Token, 1, null, dest, clock.NowMs, Ttl).Value;
            Assert.AreEqual(DbStatus.Ok, db.AcceptTransfer(c.Id, t.TransferId, dest, clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Fenced, db.AbortTransfer(city.Token, t.TransferId, clock.NowMs, Ttl).Status);
        }

        [Test]
        public void TheDestinationMayTakeTheCharacter_EvenIfTheSourceServerDied()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant city = Take(c, Host("city-1", "city"));
            HostRef dest = Host("dungeon-7", "dungeon:1");
            TransferTicket t = db.BeginTransfer(city.Token, 1, Set("h", "inventory", "{\"h\":1}"), dest, clock.NowMs, Ttl).Value;
            db.RegisterHost("city-1", clock.NowMs); // the source crashed and restarted
            DbResult<LeaseGrant> r = db.AcceptTransfer(c.Id, t.TransferId, dest, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            Assert.AreEqual("{\"h\":1}", r.Value.Record.Section("inventory"));
        }

        [Test]
        public void TheAuditTrail_RecordsChangesOfAuthority()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv", "city"));
            db.Save(new LeaseToken(c.Id, g.Token.Host, 99), 1, Set("n", "inventory", "x"), clock.NowMs, Ttl);
            db.Release(g.Token, 1, null, clock.NowMs);
            List<AuditEntry> log = db.ReadAudit(50, c.Id);
            var kinds = new List<string>();
            foreach (AuditEntry e in log)
                kinds.Add(e.Kind);
            CollectionAssert.Contains(kinds, AuditKinds.CharacterCreated);
            CollectionAssert.Contains(kinds, AuditKinds.LeaseGranted);
            CollectionAssert.Contains(kinds, AuditKinds.FencedWrite);
            CollectionAssert.Contains(kinds, AuditKinds.LeaseReleased);
            Assert.AreEqual(AuditKinds.LeaseReleased, log[0].Kind, "newest first");
        }
    }

    /// <summary>The write-ahead-log provider with nothing on disk.</summary>
    public class MemoryDatabaseTests : DatabaseContractTests
    {
        protected override ICharacterDatabase Create() => LocalFileDatabase.OpenInMemory();
    }

    /// <summary>The write-ahead-log provider on disk.</summary>
    public class LocalFileDatabaseContractTests : DatabaseContractTests
    {
        private string folder;

        protected override ICharacterDatabase Create()
        {
            folder = Path.Combine(Path.GetTempPath(), "sm-db-contract-" + Guid.NewGuid().ToString("N"));
            return LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false });
        }

        protected override void Cleanup()
        {
            try { if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception) { }
        }
    }

    /// <summary>SQLite (one file). Skipped when no SQLite driver is installed.</summary>
    public class SqliteDatabaseTests : DatabaseContractTests
    {
        private string file;

        protected override ICharacterDatabase Create()
        {
            if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                Assert.Ignore("No SQLite driver (Microsoft.Data.Sqlite or Mono.Data.Sqlite) is installed.");
            file = Path.Combine(Path.GetTempPath(), "sm-sqlite-" + Guid.NewGuid().ToString("N") + ".db");
            return new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + file });
        }

        protected override void Cleanup()
        {
            if (file == null)
                return;
            foreach (string f in new[] { file, file + "-wal", file + "-shm" })
                try { if (File.Exists(f)) File.Delete(f); } catch (Exception) { }
        }
    }

    /// <summary>
    /// PostgreSQL. Runs when the environment variable <c>SM_TEST_POSTGRES</c> holds a connection string of an EMPTY test database
    /// (its sm_* tables are dropped before every test), e.g. <c>Host=127.0.0.1;Username=sm;Password=sm;Database=smtest</c>.
    /// </summary>
    public class PostgresDatabaseTests : DatabaseContractTests
    {
        protected override ICharacterDatabase Create()
        {
            string connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to a test database's connection string (and install Npgsql) to run the PostgreSQL tests.");
            SqlCharacterDatabase.DropAll(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection });
            return new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection });
        }
    }
}
#endif
