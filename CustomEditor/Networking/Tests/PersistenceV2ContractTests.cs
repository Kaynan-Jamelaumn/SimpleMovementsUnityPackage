#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The schema 2 contract every provider keeps (and the pooled database over a real one): the section policy and its caps, the redirect saga's secrets and states, host incarnations, history and
    /// restore, bans and session generations, device tokens, housekeeping, bounded audit, the database's own facts, name skeletons, the cluster tables and the integrity check.
    /// One concrete fixture per provider runs the same tests, so the providers cannot drift apart. Plain C#.
    /// </summary>
    public abstract class DatabaseV2ContractTests
    {
        protected const long Ttl = 30_000;
        protected ManualClock clock;
        protected IHubDatabase db;
        private readonly Dictionary<string, long> generations = new Dictionary<string, long>();

        /// <summary>A fresh, empty database with the given policy (null = the defaults).</summary>
        protected abstract IHubDatabase Create(StoragePolicy policy);

        /// <summary>Another handle on the SAME data (a second hub, a second connection); null when the provider cannot have one.</summary>
        protected virtual IHubDatabase CreateSecond(StoragePolicy policy) => null;

        /// <summary>Runs a statement straight on the underlying SQL database (to damage it); false when the provider is not SQL.</summary>
        protected virtual bool TryTamper(string sql) => false;

        protected virtual void Cleanup() { }

        protected virtual bool IsSql => false;

        [SetUp]
        public void SetUp()
        {
            clock = new ManualClock();
            generations.Clear();
            db = Create(null);
        }

        [TearDown]
        public void TearDown()
        {
            if (db != null)
                db.Dispose();
            db = null;
            Cleanup();
        }

        /// <summary>Replaces the database by a fresh one with <paramref name="policy"/>.</summary>
        protected void Reopen(StoragePolicy policy)
        {
            db.Dispose();
            Cleanup();
            generations.Clear();
            db = Create(policy);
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

        protected static Dictionary<string, string> Sections(params string[] pairs)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                d[pairs[i]] = pairs[i + 1];
            return d;
        }

        protected CharacterRecord Char(AccountRecord a, string name = "Aria", string inventory = "{}")
        {
            DbResult<CharacterRecord> r = db.CreateCharacter(a.Id, name, Sections("inventory", inventory, "card", name), 0, clock.NowMs);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        protected LeaseGrant Take(CharacterRecord c, HostRef host)
        {
            DbResult<LeaseGrant> r = db.AcquireLease(c.Id, c.AccountId, host, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        protected static SaveSet Set(string nonce, params string[] pairs)
        {
            var s = new SaveSet { Nonce = nonce };
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                s.Sections[pairs[i]] = pairs[i + 1];
            return s;
        }

        protected long SaveOk(LeaseGrant g, long version, string nonce, string section, string data)
        {
            DbResult<long> r = db.Save(g.Token, version, Set(nonce, section, data), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        protected static byte[] Secret(string text) => Encoding.UTF8.GetBytes(text);

        /// <summary>A protected hand-off: the hub's transfer id and the hash of its secret.</summary>
        protected sealed class Saga
        {
            public string TransferId;
            public byte[] Secret;
            public string Hash;
            public TransferTicket Ticket;
            public HostRef Dest;
            public LeaseGrant Source;
            public long Version;
        }

        protected Saga BeginProtected(LeaseGrant source, long version, HostRef dest, string secretText = "the-hubs-secret", long ttlMs = Ttl, SaveSet final = null)
        {
            var saga = new Saga { TransferId = Ids.New(), Secret = Secret(secretText), Dest = dest, Source = source };
            saga.Hash = RedirectSecret.Hash(saga.TransferId, saga.Secret);
            DbResult<TransferTicket> r = db.BeginTransfer(source.Token, version, final ?? Set("handoff", "inventory", "{\"moved\":1}"), dest, clock.NowMs, ttlMs, new TransferProtection(saga.TransferId, saga.Hash));
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            saga.Ticket = r.Value;
            saga.Version = r.Value.Version;
            return saga;
        }

        protected DbResult<RedeemGrant> Redeem(Saga s, string channel, string hash = null, HostRef node = null) =>
            db.RedeemTransfer(s.TransferId, hash ?? s.Hash, node ?? s.Dest, channel, clock.NowMs, "inc-1", 7);

        protected int AuditCount(string kind, string characterId = null)
        {
            int n = 0;
            foreach (AuditEntry e in db.ReadAudit(5000, characterId))
                if (e.Kind == kind)
                    n++;
            return n;
        }

        // ================================================================== section policy
        [Test]
        public void Policy_ASectionOverTheCap_IsTooLarge_AndNothingIsWritten()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv", "city"));
            string big = new string('x', SectionPolicy.DefaultMaxSectionBytes + 1);
            var set = Set("n", "inventory", "{\"keep\":1}", "wallet", big);
            DbResult<long> r = db.Save(g.Token, 1, set, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.TooLarge, r.Status, r.ToString());
            CharacterRecord now = db.GetCharacter(c.Id);
            Assert.AreEqual(1, now.Version, "no partial write: not even the small section");
            Assert.AreEqual("{}", now.Section("inventory"));
            Assert.IsNull(now.Section("wallet"));
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, 1, Set("n2", "wallet", new string('y', SectionPolicy.DefaultMaxSectionBytes)), clock.NowMs, Ttl).Status, "exactly the cap is fine");
        }

        [Test]
        public void Policy_ASaveOverItsCap_IsTooLarge_EachSectionSmallEnough()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv", "city"));
            string chunk = new string('x', 200 * 1024);   // three of these are 600 KiB > the 512 KiB cap of one save, each under the 256 KiB cap of a section
            DbResult<long> r = db.Save(g.Token, 1, Set("n", "a", chunk, "b", chunk, "c", chunk), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.TooLarge, r.Status, r.ToString());
            Assert.AreEqual(1, db.GetCharacter(c.Id).Version);
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, 1, Set("n2", "a", chunk, "b", chunk), clock.NowMs, Ttl).Status, "two of them (400 KiB) fit");
        }

        [Test]
        public void Policy_TheCapCountsBytesNotCharacters()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv", "city"));
            string threeBytes = new string('€', 100 * 1024);   // 102,400 characters of 3 bytes each = 300 KiB
            Assert.Less(threeBytes.Length, SectionPolicy.DefaultMaxSectionBytes);
            Assert.AreEqual(DbStatus.TooLarge, db.Save(g.Token, 1, Set("n", "wallet", threeBytes), clock.NowMs, Ttl).Status);
        }

        [Test]
        public void Policy_ACharacterOverItsCap_IsTooLarge()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv", "city"));
            string quarter = new string('x', 250 * 1024);
            long v = 1;
            for (int i = 0; i < 8; i++)   // 8 x 250 KiB = 1.95 MiB, one section per save (each save is 250 KiB: under the cap of a save)
                v = SaveOk(g, v, "n" + i, "part" + i, quarter);
            DbResult<long> r = db.Save(g.Token, v, Set("over", "part8", quarter), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.TooLarge, r.Status, "the ninth part would take the character past 2 MiB: " + r);
            Assert.AreEqual(v, db.GetCharacter(c.Id).Version);
            // replacing a part by a smaller one makes room
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, v, Set("swap", "part0", "small", "part8", quarter), clock.NowMs, Ttl).Status);
        }

        [Test]
        public void Policy_ACharacterCannotHoldMoreDistinctSectionsThanTheCap_AndDeletingOrReplacingFreesRoom()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);   // two sections: inventory and card
            LeaseGrant g = Take(c, Host("srv", "city"));
            long v = 1;
            int have = 2;
            while (have < SectionPolicy.DefaultMaxSectionsPerCharacter)
            {
                int batch = Math.Min(SectionPolicy.DefaultMaxSectionsPerSave, SectionPolicy.DefaultMaxSectionsPerCharacter - have);
                var pairs = new List<string>();
                for (int i = 0; i < batch; i++)
                {
                    pairs.Add("extra" + (have + i));
                    pairs.Add("{}");
                }
                DbResult<long> filled = db.Save(g.Token, v, Set("fill" + have, pairs.ToArray()), clock.NowMs, Ttl);
                Assert.AreEqual(DbStatus.Ok, filled.Status, filled.ToString());
                v = filled.Value;
                have += batch;
            }
            DbResult<long> over = db.Save(g.Token, v, Set("over", "one-too-many", "{}"), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.TooLarge, over.Status, over.ToString());
            Assert.AreEqual(v, db.GetCharacter(c.Id).Version, "nothing was written");
            Assert.IsNull(db.GetCharacter(c.Id).Section("one-too-many"));
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, v, Set("same", "extra10", "{\"x\":1}"), clock.NowMs, Ttl).Status, "replacing a section adds none");
            v++;
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, v, Set("swap", "extra11", null, "fresh", "{}"), clock.NowMs, Ttl).Status, "deleting one and adding one at the cap is fine");
            v++;
            Assert.AreEqual(DbStatus.TooLarge, db.Save(g.Token, v, Set("again", "fresh2", "{}"), clock.NowMs, Ttl).Status, "and the cap is still there");
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, v, Set("del", "extra12", null), clock.NowMs, Ttl).Status);
            v++;
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, v, Set("room", "fresh2", "{}"), clock.NowMs, Ttl).Status, "a deleted section made room");
        }

        [Test]
        public void Policy_MoreThanEightCharactersInOneAtomicSave_IsTooLarge()
        {
            var items = new List<SaveItem>();
            HostRef host = Host("srv", "city");
            for (int i = 0; i < 9; i++)
            {
                AccountRecord a = Account("acct" + i);
                CharacterRecord c = Char(a, "Hero" + i);
                items.Add(new SaveItem { Token = Take(c, host).Token, ExpectedVersion = 1, Set = Set("t", "inventory", "{\"i\":" + i + "}") });
            }
            DbResult<List<long>> r = db.SaveMany(items, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.TooLarge, r.Status, r.ToString());
            foreach (SaveItem item in items)
                Assert.AreEqual(1, db.GetCharacter(item.Token.CharacterId).Version, "nothing was written");
            Assert.AreEqual(DbStatus.Ok, db.SaveMany(items.GetRange(0, 8), clock.NowMs, Ttl).Status, "eight are allowed");
        }

        [Test]
        public void Policy_ATooLargeSaveInsideAnAtomicSave_WritesNothingForAnyone()
        {
            HostRef host = Host("srv", "city");
            AccountRecord a = Account("alice"), b = Account("bob");
            CharacterRecord ca = Char(a, "Aria"), cb = Char(b, "Bryn");
            LeaseGrant ga = Take(ca, host), gb = Take(cb, host);
            var items = new List<SaveItem>
            {
                new SaveItem { Token = ga.Token, ExpectedVersion = 1, Set = Set("t", "inventory", "{\"a\":1}") },
                new SaveItem { Token = gb.Token, ExpectedVersion = 1, Set = Set("t", "inventory", new string('z', SectionPolicy.DefaultMaxSectionBytes + 5)) },
            };
            DbResult<List<long>> r = db.SaveMany(items, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.TooLarge, r.Status);
            Assert.AreEqual(1, r.Index, "it names the offending item");
            Assert.AreEqual("{}", db.GetCharacter(ca.Id).Section("inventory"));
            Assert.AreEqual(1, db.GetCharacter(ca.Id).Version);
        }

        [Test]
        public void Policy_ReleaseAndBeginTransfer_AreCappedToo()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef city = Host("city-1", "city");
            LeaseGrant g = Take(c, city);
            string big = new string('x', SectionPolicy.DefaultMaxSectionBytes + 1);
            Assert.AreEqual(DbStatus.TooLarge, db.Release(g.Token, 1, Set("bye", "inventory", big), clock.NowMs));
            Assert.AreEqual(DbStatus.TooLarge, db.BeginTransfer(g.Token, 1, Set("h", "inventory", big), Host("dungeon-1", "dungeon:1"), clock.NowMs, Ttl).Status);
            CharacterRecord now = db.GetCharacter(c.Id);
            Assert.AreEqual(1, now.Version);
            Assert.AreEqual(LeaseState.Active, now.Lease.State, "the refused release left the lease alone");
            Assert.IsNull(now.Transfer);
        }

        [Test]
        public void Policy_TheAllowList_RefusesUnknownSections_WithPolicyViolation()
        {
            Reopen(new StoragePolicy { Sections = SectionPolicy.ForGame() });
            AccountRecord a = Account();
            DbResult<CharacterRecord> bad = db.CreateCharacter(a.Id, "Aria", Sections("card", "x", "hax", "y"), 0, clock.NowMs);
            Assert.AreEqual(DbStatus.PolicyViolation, bad.Status, bad.ToString());
            CharacterRecord c = db.CreateCharacter(a.Id, "Aria", Sections("card", "x", "inventory", "{}"), 0, clock.NowMs).Value;
            LeaseGrant g = Take(c, Host("srv", "city"));
            Assert.AreEqual(DbStatus.PolicyViolation, db.Save(g.Token, 1, Set("n", "inventory", "{}", "hax", "z"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(1, db.GetCharacter(c.Id).Version, "nothing was written");
            Assert.AreEqual(DbStatus.Invalid, db.Save(g.Token, 1, Set("n", "Bad Name", "z"), clock.NowMs, Ttl).Status, "a malformed name is Invalid, not a policy matter");
            foreach (string name in SectionPolicy.GameSections)
                Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, db.GetCharacter(c.Id).Version, Set("ok-" + name, name, "{}"), clock.NowMs, Ttl).Status, name);
        }

        [Test]
        public void Policy_TheDefaultHasNoAllowList_StageOneBehaviour()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv", "city"));
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, 1, Set("n", "anything.the-game-adds", "{}"), clock.NowMs, Ttl).Status);
        }

        [Test]
        public void Policy_ARefusedOversizeWrite_LeavesABoundedAuditLine()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("srv", "city"));
            for (int i = 0; i < 200; i++)
                db.Save(g.Token, 1, Set("n", "wallet", new string('x', SectionPolicy.DefaultMaxSectionBytes + 1)), clock.NowMs, Ttl);
            int lines = AuditCount(AuditKinds.TooLargeRefused, c.Id);
            Assert.GreaterOrEqual(lines, 1);
            Assert.LessOrEqual(lines, new StoragePolicy().AuditLinesPerSecond, "a flood of refusals within one second cannot grow the table past the per-second budget");
        }

        // ================================================================== the redirect saga
        [Test]
        public void Saga_AProtectedHandOff_GoesThroughEveryState()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef city = Host("city-1", "city");
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            LeaseGrant g = Take(c, city);
            Saga s = BeginProtected(g, 1, dungeon);
            Assert.AreEqual(TransferState.Begun, s.Ticket.State);
            Assert.AreEqual(dungeon.Generation, s.Ticket.ToGeneration, "the ticket names the destination's generation");
            Assert.AreEqual(s.TransferId, s.Ticket.TransferId, "the hub chose the id");
            Assert.AreEqual(TransferState.Begun, db.GetCharacter(c.Id).Transfer.State);
            Assert.AreEqual(s.Hash, db.GetTransfer(s.TransferId).SecretHash);

            Assert.AreEqual(DbStatus.Ok, db.MarkTransferDelivered(s.TransferId, clock.NowMs));
            Assert.AreEqual(TransferState.Delivered, db.GetTransfer(s.TransferId).State);
            Assert.AreEqual(DbStatus.Ok, db.MarkTransferDelivered(s.TransferId, clock.NowMs), "idempotent");

            DbResult<RedeemGrant> red = Redeem(s, "channel-A");
            Assert.AreEqual(DbStatus.Ok, red.Status, red.ToString());
            Assert.AreEqual(c.Id, red.Value.CharacterId);
            Assert.AreEqual(a.Id, red.Value.AccountId);
            Assert.AreEqual(TransferState.Redeemed, red.Value.State);
            Assert.IsFalse(red.Value.Replay);
            TransferInfo t = db.GetTransfer(s.TransferId);
            Assert.AreEqual("channel-A", t.RedeemedBinding);
            Assert.AreEqual("inc-1", t.RedeemedNode);
            Assert.AreEqual(7, t.RedeemedConn);
            Assert.AreEqual(DbStatus.Ok, db.MarkTransferDelivered(s.TransferId, clock.NowMs), "a later state is left alone");
            Assert.AreEqual(TransferState.Redeemed, db.GetTransfer(s.TransferId).State);

            DbResult<LeaseGrant> acc = db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash);
            Assert.AreEqual(DbStatus.Ok, acc.Status, acc.ToString());
            Assert.AreEqual(g.Token.Epoch + 1, acc.Value.Token.Epoch);
            Assert.AreEqual("{\"moved\":1}", acc.Value.Record.Section("inventory"));
            CharacterRecord after = db.GetCharacter(c.Id);
            Assert.IsNull(after.Transfer, "no transfer is pending any more");
            Assert.AreEqual(TransferState.Accepted, after.LastTransfer.State);
            Assert.AreEqual(s.TransferId, after.LastTransferId);
            Assert.AreEqual(TransferState.Accepted, db.GetTransfer(s.TransferId).State);
            Assert.AreEqual(DbStatus.Fenced, db.Save(g.Token, s.Version, Set("late", "inventory", "x"), clock.NowMs, Ttl).Status, "the source is dead for good");
        }

        [Test]
        public void Saga_AcceptingWithoutARedemption_IsDenied()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            Saga s = BeginProtected(Take(c, Host("city-1", "city")), 1, dungeon);
            DbResult<LeaseGrant> r = db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash);
            Assert.AreEqual(DbStatus.Denied, r.Status, "the right hash is not enough: the ticket has to be redeemed on a channel first");
            Assert.AreEqual(LeaseState.InTransit, db.GetCharacter(c.Id).Lease.State);
        }

        [Test]
        public void Saga_AWrongOrEmptyHash_NeverVerifies()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            Saga s = BeginProtected(Take(c, Host("city-1", "city")), 1, dungeon);
            string other = RedirectSecret.Hash(s.TransferId, Secret("guess"));
            foreach (string bad in new[] { other, "", null, "00", new string('0', 64), s.Hash.ToUpperInvariant(), s.Hash.Substring(0, 63) })
            {
                Assert.AreEqual(DbStatus.Denied, db.RedeemTransfer(s.TransferId, bad, dungeon, "ch", clock.NowMs).Status, "redeem with '" + bad + "'");
            }
            Assert.AreEqual(DbStatus.Ok, Redeem(s, "channel-A").Status);
            foreach (string bad in new[] { other, "", null, "00" })
                Assert.AreEqual(DbStatus.Denied, db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, bad).Status, "accept with '" + bad + "'");
            Assert.AreEqual(DbStatus.Denied, db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl).Status, "the Stage 1 call shape carries no hash and is refused for a protected ticket");
            Assert.AreEqual(TransferState.Redeemed, db.GetTransfer(s.TransferId).State, "nothing moved");
            Assert.AreEqual(DbStatus.Ok, db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash).Status);
        }

        [Test]
        public void Saga_APresentedHashOfAnotherTransferIsNotAccepted()
        {
            AccountRecord a = Account("alice"), b = Account("bob");
            CharacterRecord c1 = Char(a, "Aria"), c2 = Char(b, "Bryn");
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            HostRef city = Host("city-1", "city");
            Saga s1 = BeginProtected(Take(c1, city), 1, dungeon, "secret-one");
            Saga s2 = BeginProtected(Take(c2, city), 1, dungeon, "secret-two");
            Assert.AreEqual(DbStatus.Denied, db.RedeemTransfer(s1.TransferId, s2.Hash, dungeon, "ch", clock.NowMs).Status, "a hash binds the transfer id: another transfer's hash does not fit");
            Assert.AreEqual(DbStatus.Ok, Redeem(s1, "ch").Status);
        }

        [Test]
        public void Saga_E8_ATicketForOneIncarnationOfTheDestination_IsNotRedeemedByTheNext()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef city = Host("city-1", "city");
            HostRef y1 = Host("dungeon-1", "dungeon:7");
            LeaseGrant g = Take(c, city);
            Saga s = BeginProtected(g, 1, y1);
            Assert.AreEqual(DbStatus.Ok, Redeem(s, "ch").Status);
            // dungeon-1 crashes and is restarted: same server id, generation + 1, the same realm name
            long gen2 = db.RegisterHost("dungeon-1", clock.NowMs);
            var y2 = new HostRef("dungeon-1", gen2, "dungeon:7");
            Assert.AreNotEqual(y1.Generation, y2.Generation);
            DbResult<LeaseGrant> accepted = db.AcceptTransfer(c.Id, s.TransferId, y2, clock.NowMs, Ttl, s.Hash);
            Assert.AreEqual(DbStatus.Fenced, accepted.Status, "the next incarnation cannot take what was made for the previous one: " + accepted);
            Assert.AreEqual(DbStatus.Fenced, db.RedeemTransfer(s.TransferId, s.Hash, y2, "ch", clock.NowMs).Status, "nor redeem it");
        }

        [Test]
        public void Saga_StageOneStyleTicket_AnyGenerationStillWorks()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("city-1", "city"));
            // generation 0 in the destination = "any generation" and no protection: exactly Stage 1
            DbResult<TransferTicket> t = db.BeginTransfer(g.Token, 1, Set("h", "inventory", "{\"h\":1}"), new HostRef("dungeon-1", 0, "dungeon:1"), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, t.Status, t.ToString());
            Assert.AreEqual(0, t.Value.ToGeneration);
            long gen = db.RegisterHost("dungeon-1", clock.NowMs);
            DbResult<LeaseGrant> r = db.AcceptTransfer(c.Id, t.Value.TransferId, new HostRef("dungeon-1", gen, "dungeon:1"), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            Assert.AreEqual(DbStatus.Denied, db.RedeemTransfer(t.Value.TransferId, new string('a', 64), new HostRef("dungeon-1", gen, "dungeon:1"), "ch", clock.NowMs).Status, "redeeming is for protected tickets only");
        }

        [Test]
        public void Saga_E2_RedeemingTwice_OnTheSameChannelIsIdempotent_OnAnotherIsRefusedAndAudited()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            Saga s = BeginProtected(Take(c, Host("city-1", "city")), 1, dungeon);
            DbResult<RedeemGrant> first = Redeem(s, "channel-A");
            Assert.AreEqual(DbStatus.Ok, first.Status);
            DbResult<RedeemGrant> again = Redeem(s, "channel-A");
            Assert.AreEqual(DbStatus.Ok, again.Status, "the same secure session asking again (an unanswered call) is served");
            Assert.IsTrue(again.Value.Replay);
            Assert.AreEqual(0, AuditCount(AuditKinds.RedirectReplay));
            DbResult<RedeemGrant> thief = Redeem(s, "channel-B");
            Assert.AreEqual(DbStatus.Denied, thief.Status, "a valid secret from a DIFFERENT channel after Redeemed is refused");
            Assert.AreEqual(1, AuditCount(AuditKinds.RedirectReplay, c.Id), "and audited (redirect.replay)");
            Assert.AreEqual("channel-A", db.GetTransfer(s.TransferId).RedeemedBinding, "the first redemption is undisturbed");
            // the legitimate channel carries on
            DbResult<LeaseGrant> acc = db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash);
            Assert.AreEqual(DbStatus.Ok, acc.Status);
            // after the accept: the same channel is still served (EnterWorld can be re-sent), another never
            DbResult<RedeemGrant> late = Redeem(s, "channel-A");
            Assert.AreEqual(DbStatus.Ok, late.Status, late.ToString());
            Assert.IsTrue(late.Value.Replay);
            Assert.AreEqual(TransferState.Accepted, late.Value.State);
            Assert.AreEqual(DbStatus.Denied, Redeem(s, "channel-B").Status);
            // and a repeated accept by the same destination is the same grant, but not without the secret
            DbResult<LeaseGrant> replay = db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash);
            Assert.AreEqual(DbStatus.Ok, replay.Status);
            Assert.AreEqual(acc.Value.Token.Epoch, replay.Value.Token.Epoch);
            Assert.AreEqual(DbStatus.Denied, db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, "").Status);
        }

        [Test]
        public void Saga_ARedemptionOnTheWrongNode_IsFenced()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            Saga s = BeginProtected(Take(c, Host("city-1", "city")), 1, dungeon);
            Assert.AreEqual(DbStatus.Fenced, db.RedeemTransfer(s.TransferId, s.Hash, Host("dungeon-2", "dungeon:7"), "ch", clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Fenced, db.RedeemTransfer(s.TransferId, s.Hash, new HostRef("dungeon-1", dungeon.Generation, "dungeon:8"), "ch", clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.RedeemTransfer(s.TransferId, s.Hash, dungeon, "", clock.NowMs).Status, "a redemption names its channel");
            Assert.AreEqual(TransferState.Begun, db.GetTransfer(s.TransferId).State);
        }

        [Test]
        public void Saga_AnExpiredTicket_CannotBeRedeemedOrAccepted_AndTheCharacterIsRecoverable()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            Saga s = BeginProtected(Take(c, Host("city-1", "city")), 1, dungeon, ttlMs: 5_000);
            Assert.AreEqual(DbStatus.Ok, Redeem(s, "ch").Status);
            clock.Advance(5_001);
            Assert.AreEqual(DbStatus.Expired, db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash).Status);
            Assert.AreEqual(DbStatus.Expired, Redeem(s, "ch").Status, "even the same channel");
            DbResult<LeaseGrant> fresh = db.AcquireLease(c.Id, a.Id, Host("city-2", "city"), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, fresh.Status, fresh.ToString());
            Assert.AreEqual("{\"moved\":1}", fresh.Value.Record.Section("inventory"), "the committed hand-off state is what a fresh login finds");
            Assert.AreEqual(DbStatus.NotFound, Redeem(s, "ch").Status, "and the ticket is void now");
            Assert.AreEqual(TransferState.Aborted, db.GetTransfer(s.TransferId).State);
        }

        [Test]
        public void Saga_AnAbortedTransfer_CannotBeRedeemed_AndTheSourceIsBackWithANewEpoch()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            LeaseGrant g = Take(c, Host("city-1", "city"));
            Saga s = BeginProtected(g, 1, dungeon);
            Assert.AreEqual(DbStatus.Ok, Redeem(s, "channel-A").Status, "even a redeemed one can be taken back by the source");
            DbResult<LeaseGrant> back = db.AbortTransfer(g.Token, s.TransferId, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, back.Status, back.ToString());
            Assert.AreEqual(g.Token.Epoch + 1, back.Value.Token.Epoch);
            Assert.AreEqual(DbStatus.NotFound, Redeem(s, "channel-A").Status);
            Assert.AreEqual(DbStatus.NotFound, db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash).Status, "the destination can no longer take it");
            Assert.AreEqual(TransferState.Aborted, db.GetTransfer(s.TransferId).State);
            Assert.AreEqual(DbStatus.Ok, db.Save(back.Value.Token, s.Version, Set("n", "inventory", "{\"again\":1}"), clock.NowMs, Ttl).Status);
        }

        [Test]
        public void Saga_TheDatabaseCanRequireTheHubsSecret()
        {
            Reopen(new StoragePolicy { RequireTransferSecret = true });
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            LeaseGrant g = Take(c, Host("city-1", "city"));
            DbResult<TransferTicket> bare = db.BeginTransfer(g.Token, 1, Set("h", "inventory", "{}"), dungeon, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Invalid, bare.Status, "a node-side hand-off without the hub's secret is refused: " + bare);
            Assert.AreEqual(DbStatus.Invalid, db.BeginTransfer(g.Token, 1, null, dungeon, clock.NowMs, Ttl, new TransferProtection(Ids.New(), "")).Status, "a node cannot supply an empty hash either");
            Assert.AreEqual(LeaseState.Active, db.GetCharacter(c.Id).Lease.State);
            Saga s = BeginProtected(g, 1, dungeon);
            Assert.AreEqual(DbStatus.Ok, Redeem(s, "ch").Status);
            Assert.AreEqual(DbStatus.Ok, db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash).Status);
        }

        [Test]
        public void Saga_MalformedHashesAndIds_AreRefusedAtBegin()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            LeaseGrant g = Take(c, Host("city-1", "city"));
            foreach (string bad in new[] { "abc", new string('G', 64), new string('a', 63), new string('a', 65), "SHA256:" + new string('a', 57) })
                Assert.AreEqual(DbStatus.Invalid, db.BeginTransfer(g.Token, 1, null, dungeon, clock.NowMs, Ttl, new TransferProtection(Ids.New(), bad)).Status, "hash '" + bad + "'");
            Assert.AreEqual(DbStatus.Invalid, db.BeginTransfer(g.Token, 1, null, dungeon, clock.NowMs, Ttl, new TransferProtection("not-an-id", new string('a', 64))).Status);
            Assert.AreEqual(DbStatus.Invalid, db.BeginTransfer(g.Token, 1, null, new HostRef("dungeon-1", -1, "dungeon:7"), clock.NowMs, Ttl).Status, "a negative generation");
            Assert.AreEqual(1, db.GetCharacter(c.Id).Version);
            Assert.AreEqual(LeaseState.Active, db.GetCharacter(c.Id).Lease.State);
        }

        [Test]
        public void Saga_ATransferIdIsUsedOnce()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            LeaseGrant g = Take(c, Host("city-1", "city"));
            Saga s = BeginProtected(g, 1, dungeon);
            DbResult<LeaseGrant> back = db.AbortTransfer(g.Token, s.TransferId, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, back.Status, back.ToString());
            // the aborted ticket still remembers its id: the hub cannot reuse it for a new hand-off
            DbResult<TransferTicket> reuse = db.BeginTransfer(back.Value.Token, s.Version, null, dungeon, clock.NowMs, Ttl, new TransferProtection(s.TransferId, s.Hash));
            Assert.AreEqual(DbStatus.Invalid, reuse.Status, reuse.ToString());
            Assert.AreEqual(LeaseState.Active, db.GetCharacterHeader(c.Id).Lease.State, "the refused begin changed nothing");
        }

        [Test]
        public void Saga_TheHashIsNeverWrittenToTheAudit()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            Saga s = BeginProtected(Take(c, Host("city-1", "city")), 1, dungeon);
            Redeem(s, "channel-A");
            Redeem(s, "channel-B");
            db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash);
            foreach (AuditEntry e in db.ReadAudit(500, null))
            {
                StringAssert.DoesNotContain(s.Hash, e.Detail);
                StringAssert.DoesNotContain("the-hubs-secret", e.Detail);
            }
        }

        [Test]
        public void Saga_ANodeCannotReadTheSecretHashItDoesNotNeed_HeaderReadsAreHeaderOnly()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            Take(c, Host("city-1", "city"));
            CharacterRecord header = db.GetCharacterHeader(c.Id);
            Assert.IsNotNull(header.Lease);
            Assert.AreEqual(0, header.Sections.Count, "header-only");
            Assert.IsNull(db.GetCharacterHeader("nobody"));
        }

        // ---- a seeded exploration of the state machine
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void Saga_RandomOperationOrders_KeepTheInvariants(int seed)
        {
            var rng = new Random(seed);
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef city = Host("city-1", "city");
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            LeaseGrant g = Take(c, city);
            Saga s = BeginProtected(g, 1, dungeon, ttlMs: 20_000);
            string log = "seed " + seed + ": ";
            string winner = null;
            bool accepted = false, aborted = false;
            long lastEpoch = db.GetCharacterHeader(c.Id).Epoch;
            for (int step = 0; step < 40; step++)
            {
                int op = rng.Next(8);
                string what;
                switch (op)
                {
                    case 0:
                    case 1:
                    {
                        string ch = rng.Next(2) == 0 ? "A" : "B";
                        DbResult<RedeemGrant> r = Redeem(s, ch);
                        what = "redeem " + ch + " -> " + r.Status;
                        if (r.IsOk && !r.Value.Replay)
                        {
                            Assert.IsNull(winner, log + what + ": a second channel redeemed");
                            winner = ch;
                        }
                        if (r.IsOk && winner != null)
                            Assert.AreEqual(winner, db.GetTransfer(s.TransferId).RedeemedBinding, log + what);
                        if (winner != null && ch != winner && !aborted)
                            Assert.AreEqual(DbStatus.Denied, r.Status, log + what + ": another channel is always refused after the first");
                        break;
                    }
                    case 2:
                    {
                        DbResult<LeaseGrant> r = db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash);
                        what = "accept -> " + r.Status;
                        if (r.IsOk && !accepted)
                        {
                            Assert.IsNotNull(winner, log + what + ": accepted without a redemption");
                            Assert.IsFalse(aborted, log + what + ": accepted after the abort");
                            accepted = true;
                        }
                        if (!r.IsOk)
                            Assert.IsFalse(accepted && r.Status == DbStatus.Ok);
                        break;
                    }
                    case 3:
                    {
                        DbStatus wrong = db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, RedirectSecret.Hash(s.TransferId, Secret("nope"))).Status;
                        what = "accept wrong -> " + wrong;
                        Assert.AreNotEqual(DbStatus.Ok, wrong, log + what);
                        break;
                    }
                    case 4:
                    {
                        DbResult<LeaseGrant> r = db.AbortTransfer(g.Token, s.TransferId, clock.NowMs, Ttl);
                        what = "abort -> " + r.Status;
                        if (r.IsOk)
                        {
                            Assert.IsFalse(accepted, log + what + ": aborted after the destination took it");
                            aborted = true;
                        }
                        break;
                    }
                    case 5:
                        what = "delivered -> " + db.MarkTransferDelivered(s.TransferId, clock.NowMs);
                        break;
                    case 6:
                        clock.Advance(rng.Next(1, 4000));
                        what = "advance";
                        break;
                    default:
                        what = "header";
                        break;
                }
                log += what + "; ";
                CharacterRecord h = db.GetCharacterHeader(c.Id);
                Assert.GreaterOrEqual(h.Epoch, lastEpoch, log + ": epochs never go back");
                lastEpoch = h.Epoch;
                TransferInfo t = db.GetTransfer(s.TransferId);
                if (accepted)
                {
                    Assert.IsNull(h.Transfer, log);
                    Assert.AreEqual(TransferState.Accepted, t.State, log);
                    Assert.AreEqual(dungeon.ServerId, h.Lease.Host.ServerId, log);
                }
                if (aborted)
                    Assert.AreEqual(TransferState.Aborted, t.State, log);
                Assert.IsFalse(accepted && aborted, log);
            }
        }

        // ================================================================== host incarnations
        [Test]
        public void Hosts_E9_AReconnectOfTheSameIncarnation_ChangesNothing_AndVoidsNoLease()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            string inc = Ids.New();
            DbResult<HostRegistration> first = db.RegisterIncarnation("city-1", inc, 0, clock.NowMs);
            Assert.AreEqual(DbStatus.Ok, first.Status, first.ToString());
            Assert.AreEqual(1, first.Value.Generation);
            Assert.IsFalse(first.Value.Resumed);
            Assert.AreEqual(inc, db.GetHost("city-1").Incarnation);
            LeaseGrant g = Take(c, new HostRef("city-1", first.Value.Generation, "city"));
            for (int i = 0; i < 50; i++)   // fifty link flaps / hub restarts
            {
                DbResult<HostRegistration> again = db.RegisterIncarnation("city-1", inc, first.Value.Generation, clock.NowMs + i);
                Assert.AreEqual(DbStatus.Ok, again.Status);
                Assert.IsTrue(again.Value.Resumed);
                Assert.AreEqual(1, again.Value.Generation);
            }
            Assert.AreEqual(1, db.GetHost("city-1").Generation, "the generation did not move");
            Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, 1, Set("n", "inventory", "{\"kept\":1}"), clock.NowMs, Ttl).Status, "every lease it holds is still its own (Stage 1's re-register would have fenced them all)");
        }

        [Test]
        public void Hosts_ANewProcessTakesTheNextGeneration_AndTheOldOnesLeasesAreVoid()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            string oldInc = Ids.New(), newInc = Ids.New();
            long g1 = db.RegisterIncarnation("city-1", oldInc, 0, clock.NowMs).Value.Generation;
            LeaseGrant held = Take(c, new HostRef("city-1", g1, "city"));
            DbResult<HostRegistration> fresh = db.RegisterIncarnation("city-1", newInc, 0, clock.NowMs);
            Assert.AreEqual(DbStatus.Ok, fresh.Status);
            Assert.AreEqual(g1 + 1, fresh.Value.Generation);
            Assert.IsFalse(fresh.Value.Resumed);
            Assert.AreEqual(DbStatus.Fenced, db.Save(held.Token, 1, Set("n", "inventory", "x"), clock.NowMs, Ttl).Status, "the previous incarnation's leases are void");
            // the old process comes back from a partition and claims its generation: refused, it must exit
            DbResult<HostRegistration> zombie = db.RegisterIncarnation("city-1", oldInc, g1, clock.NowMs);
            Assert.AreEqual(DbStatus.Fenced, zombie.Status);
            // another process with the generation number but not the incarnation
            Assert.AreEqual(DbStatus.Fenced, db.RegisterIncarnation("city-1", Ids.New(), fresh.Value.Generation, clock.NowMs).Status);
            // a generation nobody was ever given
            Assert.AreEqual(DbStatus.Fenced, db.RegisterIncarnation("city-1", newInc, fresh.Value.Generation + 5, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Fenced, db.RegisterIncarnation("never-seen", newInc, 3, clock.NowMs).Status);
            Assert.IsNull(db.GetHost("never-seen"), "a refused claim creates nothing");
            Assert.AreEqual(fresh.Value.Generation, db.GetHost("city-1").Generation);
            Assert.AreEqual(newInc, db.GetHost("city-1").Incarnation);
        }

        [Test]
        public void Hosts_BadArguments_AreInvalid()
        {
            Assert.AreEqual(DbStatus.Invalid, db.RegisterIncarnation("", "inc", 0, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.RegisterIncarnation("srv", "", 0, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.RegisterIncarnation("srv", new string('x', 65), 0, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.RegisterIncarnation("srv", "inc", -1, clock.NowMs).Status);
        }

        [Test]
        public void Hosts_TheStageOneRegisterHost_StillBumpsAndForgetsTheIncarnation()
        {
            string inc = Ids.New();
            long g = db.RegisterIncarnation("city-1", inc, 0, clock.NowMs).Value.Generation;
            long again = db.RegisterHost("city-1", clock.NowMs);
            Assert.AreEqual(g + 1, again);
            Assert.AreEqual("", db.GetHost("city-1").Incarnation);
            Assert.AreEqual(DbStatus.Fenced, db.RegisterIncarnation("city-1", inc, g, clock.NowMs).Status, "the old incarnation cannot resume after a single-process style re-registration");
        }

        [Test]
        public void Hosts_FencingAHost_VoidsEverythingItHoldsAndForbidsItsResume()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            string inc = Ids.New();
            long g = db.RegisterIncarnation("dungeon-1", inc, 0, clock.NowMs).Value.Generation;
            LeaseGrant held = Take(c, new HostRef("dungeon-1", g, "dungeon:1"));
            long fenced = db.FenceHost("dungeon-1", clock.NowMs, "operator-eve");
            Assert.AreEqual(g + 1, fenced);
            Assert.AreEqual(DbStatus.Fenced, db.Save(held.Token, 1, Set("n", "inventory", "x"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Fenced, db.RegisterIncarnation("dungeon-1", inc, g, clock.NowMs).Status);
            Assert.AreEqual(1, AuditCount(AuditKinds.HostFenced));
            Assert.Throws<ArgumentException>(() => db.FenceHost("dungeon-1", clock.NowMs, ""));
        }

        // ================================================================== history
        [Test]
        public void History_IsWrittenAtCreate_BeginTransfer_Release_Trade_AndEveryKthSave()
        {
            Reopen(new StoragePolicy { HistoryEveryKthSave = 4 });
            AccountRecord a = Account("alice"), b = Account("bob");
            CharacterRecord c = Char(a, "Aria");
            Assert.AreEqual(1, db.ListHistory(c.Id, 10).Count);
            Assert.AreEqual(HistoryReasons.Create, db.ListHistory(c.Id, 10)[0].Reason);
            HostRef city = Host("city-1", "city");
            LeaseGrant g = Take(c, city);
            long v = 1;
            v = SaveOk(g, v, "a", "inventory", "{\"v\":2}");   // version 2
            v = SaveOk(g, v, "b", "inventory", "{\"v\":3}");   // version 3
            Assert.AreEqual(1, db.ListHistory(c.Id, 10).Count, "plain autosaves leave nothing");
            v = SaveOk(g, v, "c", "inventory", "{\"v\":4}");   // version 4: the 4th version
            List<HistoryEntry> list = db.ListHistory(c.Id, 10);
            Assert.AreEqual(2, list.Count);
            Assert.AreEqual(4, list[0].Version);
            Assert.AreEqual(HistoryReasons.Autosave, list[0].Reason);
            Assert.AreEqual("city-1", list[0].ServerId);
            Assert.AreEqual(g.Token.Epoch, list[0].Epoch);
            Assert.AreEqual(clock.NowMs, list[0].AtMs);
            Assert.Greater(list[0].StoredBytes, 0);

            // a trade: both characters, in the same transaction
            CharacterRecord d = Char(b, "Bryn");
            LeaseGrant gd = Take(d, city);
            DbResult<List<long>> trade = db.SaveMany(new List<SaveItem>
            {
                new SaveItem { Token = g.Token, ExpectedVersion = v, Set = Set("t", "inventory", "{\"traded\":1}") },
                new SaveItem { Token = gd.Token, ExpectedVersion = 1, Set = Set("t", "inventory", "{\"traded\":2}") },
            }, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, trade.Status, trade.ToString());
            Assert.AreEqual(HistoryReasons.Trade, db.ListHistory(c.Id, 1)[0].Reason);
            Assert.AreEqual(trade.Value[0], db.ListHistory(c.Id, 1)[0].Version);
            Assert.AreEqual(HistoryReasons.Trade, db.ListHistory(d.Id, 1)[0].Reason);
            HistorySnapshot snap = db.GetHistory(d.Id, trade.Value[1]);
            Assert.AreEqual("{\"traded\":2}", snap.Sections["inventory"], "a row holds the WHOLE state after the commit");
            Assert.AreEqual("Bryn", snap.Sections["card"]);

            // the hand-off, then the release
            HostRef dungeon = Host("dungeon-1", "dungeon:1");
            DbResult<TransferTicket> t = db.BeginTransfer(g.Token, trade.Value[0], Set("h", "inventory", "{\"h\":1}"), dungeon, clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.Ok, t.Status);
            Assert.AreEqual(HistoryReasons.Begin, db.ListHistory(c.Id, 1)[0].Reason);
            Assert.AreEqual(t.Value.Version, db.ListHistory(c.Id, 1)[0].Version);
            Assert.AreEqual("{\"h\":1}", db.GetHistory(c.Id, t.Value.Version).Sections["inventory"]);
            Assert.AreEqual(DbStatus.Ok, db.Release(gd.Token, 2, Set("bye", "wallet", "{\"gold\":5}"), clock.NowMs));
            HistoryEntry rel = db.ListHistory(d.Id, 1)[0];
            Assert.AreEqual(HistoryReasons.Release, rel.Reason);
            Assert.AreEqual("{\"gold\":5}", db.GetHistory(d.Id, rel.Version).Sections["wallet"]);
        }

        [Test]
        public void History_AReleaseWithNoNewSections_StillRecordsTheStateAtLogout_OnceOnly()
        {
            Reopen(new StoragePolicy { HistoryEveryKthSave = 0 });
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("city-1", "city"));
            Assert.AreEqual(DbStatus.Ok, db.Release(g.Token, 1, null, clock.NowMs));
            Assert.AreEqual(1, db.ListHistory(c.Id, 10).Count, "the version has a row already (create): no duplicate");
            LeaseGrant g2 = Take(c, Host("city-1", "city"));
            long v = SaveOk(g2, 1, "n", "wallet", "{}");
            Assert.AreEqual(DbStatus.Ok, db.Release(g2.Token, v, null, clock.NowMs));
            Assert.AreEqual(2, db.ListHistory(c.Id, 10).Count);
            Assert.AreEqual(HistoryReasons.Release, db.ListHistory(c.Id, 1)[0].Reason);
        }

        [Test]
        public void History_ARefusedCommit_LeavesNoRow()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("city-1", "city"));
            int before = db.ListHistory(c.Id, 100).Count;
            Assert.AreEqual(DbStatus.Conflict, db.Release(g.Token, 99, Set("x", "wallet", "{}"), clock.NowMs));
            Assert.AreEqual(DbStatus.TooLarge, db.Release(g.Token, 1, Set("x", "wallet", new string('q', SectionPolicy.DefaultMaxSectionBytes + 1)), clock.NowMs));
            Assert.AreEqual(DbStatus.Fenced, db.Release(new LeaseToken(c.Id, g.Token.Host, 99), 1, null, clock.NowMs));
            Assert.AreEqual(before, db.ListHistory(c.Id, 100).Count);
        }

        [Test]
        public void History_ACapBoundsTheRowsPerCharacter_TheNewestStay()
        {
            Reopen(new StoragePolicy { HistoryEveryKthSave = 1, MaxHistoryPerCharacter = 5 });
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("city-1", "city"));
            long v = 1;
            for (int i = 0; i < 12; i++)
                v = SaveOk(g, v, "n" + i, "wallet", "{\"i\":" + i + "}");
            List<HistoryEntry> rows = db.ListHistory(c.Id, 100);
            Assert.AreEqual(5, rows.Count);
            Assert.AreEqual(v, rows[0].Version, "the newest is kept");
            Assert.AreEqual(v - 4, rows[4].Version);
            Assert.IsNull(db.GetHistory(c.Id, 1), "the oldest went");
        }

        [Test]
        public void History_Restore_AfterABadCommit_WritesANewVersion_AndNeverRewritesHistory()
        {
            Reopen(new StoragePolicy { HistoryEveryKthSave = 0 });
            AccountRecord a = Account();
            CharacterRecord c = Char(a, "Aria", "{\"gold\":10}");
            HostRef city = Host("city-1", "city");
            LeaseGrant g = Take(c, city);
            long v = SaveOk(g, 1, "good", "wallet", "{\"gold\":10}");
            Assert.AreEqual(DbStatus.Ok, db.Release(g.Token, v, null, clock.NowMs));
            long goodVersion = db.GetCharacter(c.Id).Version;
            HistoryEntry good = db.ListHistory(c.Id, 1)[0];
            Assert.AreEqual(goodVersion, good.Version);

            // a compromised (or buggy) node commits valid-looking garbage under a valid lease, then the session ends
            clock.Advance(1000);
            LeaseGrant bad = Take(c, Host("city-2", "city"));
            long bv = SaveOk(bad, goodVersion, "evil", "wallet", "{\"gold\":1000000000}");
            bv = SaveOk(bad, bv, "evil2", "inventory", "{\"dupes\":[1,1,1,1]}");
            Assert.AreEqual(DbStatus.Ok, db.Release(bad.Token, bv, null, clock.NowMs));
            Assert.AreEqual("{\"gold\":1000000000}", db.GetCharacter(c.Id).Section("wallet"));
            int rowsBefore = db.ListHistory(c.Id, 100).Count;

            clock.Advance(1000);
            DbResult<long> restored = db.RestoreFromHistory(c.Id, goodVersion, "operator-eve", clock.NowMs);
            Assert.AreEqual(DbStatus.Ok, restored.Status, restored.ToString());
            CharacterRecord now = db.GetCharacter(c.Id);
            Assert.AreEqual(bv + 1, restored.Value, "a NEW version, after the bad one");
            Assert.AreEqual(restored.Value, now.Version);
            Assert.AreEqual("{\"gold\":10}", now.Section("wallet"), "the good state is back");
            Assert.AreEqual("{\"gold\":10}", now.Section("inventory"), "sections the garbage added or changed are put back too");
            Assert.IsNull(now.Lease, "nobody holds it");
            List<HistoryEntry> rows = db.ListHistory(c.Id, 100);
            Assert.AreEqual(rowsBefore + 1, rows.Count, "history only grew");
            Assert.AreEqual(HistoryReasons.Restore, rows[0].Reason);
            Assert.AreEqual(restored.Value, rows[0].Version);
            Assert.AreEqual("{\"gold\":1000000000}", db.GetHistory(c.Id, bv).Sections["wallet"], "the evidence of the bad commit is still there");
            Assert.AreEqual(1, AuditCount(AuditKinds.CharacterRestored, c.Id));
            StringAssert.Contains("operator-eve", db.ReadAudit(5, c.Id).First(e => e.Kind == AuditKinds.CharacterRestored).Detail);
            // and the character plays on from the restored state
            LeaseGrant next = Take(c, Host("city-1", "city"));
            Assert.AreEqual(restored.Value, next.Record.Version);
            Assert.AreEqual(DbStatus.Ok, db.Save(next.Token, restored.Value, Set("n", "wallet", "{\"gold\":11}"), clock.NowMs, Ttl).Status);
        }

        [Test]
        public void History_Restore_IsRefusedWhileSomebodyHoldsTheCharacter_AndNeedsAnOperator()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("city-1", "city"));
            Assert.AreEqual(DbStatus.Held, db.RestoreFromHistory(c.Id, 1, "op", clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.RestoreFromHistory(c.Id, 1, "", clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.RestoreFromHistory(c.Id, 1, "bad\nname", clock.NowMs).Status);
            Assert.AreEqual(DbStatus.NotFound, db.RestoreFromHistory(c.Id, 999, "op", clock.NowMs).Status);
            Assert.AreEqual(DbStatus.NotFound, db.RestoreFromHistory("nobody", 1, "op", clock.NowMs).Status);
            Assert.AreEqual(1, db.GetCharacter(c.Id).Version, "nothing changed");
            DbResult<TransferTicket> t = db.BeginTransfer(g.Token, 1, null, Host("dungeon-1", "dungeon:1"), clock.NowMs, Ttl);
            Assert.AreEqual(DbStatus.InTransit, db.RestoreFromHistory(c.Id, 1, "op", clock.NowMs).Status, "a live hand-off ticket counts as held");
        }

        [Test]
        public void History_Restore_VoidsAZombieHoldersLease()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant zombie = Take(c, Host("city-1", "city"));
            long v = SaveOk(zombie, 1, "n", "wallet", "{\"gold\":5}");
            clock.Advance(Ttl * 3);   // the lease ran out: a slow holder could still write (nobody took the character)
            Assert.AreEqual(DbStatus.Ok, db.RestoreFromHistory(c.Id, 1, "op", clock.NowMs).Status, "an expired lease does not block a restore");
            Assert.AreEqual(DbStatus.Fenced, db.Save(zombie.Token, v + 1, Set("late", "wallet", "{\"gold\":999}"), clock.NowMs, Ttl).Status, "the zombie cannot write over the restored state");
            Assert.IsNull(db.GetCharacter(c.Id).Section("wallet"), "the state at version 1 had no wallet");
        }

        [Test]
        public void History_Prune_DropsOldRows_KeepsTheNewestPerCharacter_AndRespectsTheBatch()
        {
            Reopen(new StoragePolicy { HistoryEveryKthSave = 1, MaxHistoryPerCharacter = 100 });
            AccountRecord a = Account("alice"), b = Account("bob");
            CharacterRecord c1 = Char(a, "Aria"), c2 = Char(b, "Bryn");
            LeaseGrant g1 = Take(c1, Host("city-1", "city")), g2 = Take(c2, Host("city-1", "city"));
            long v1 = 1, v2 = 1;
            for (int i = 0; i < 6; i++)
            {
                clock.Advance(1000);
                v1 = SaveOk(g1, v1, "a" + i, "wallet", "{\"i\":" + i + "}");
                v2 = SaveOk(g2, v2, "b" + i, "wallet", "{\"i\":" + i + "}");
            }
            long cutoffAge = 3500;   // rows older than 3.5 s
            long now = clock.NowMs;
            BatchResult first = db.PruneHistory(cutoffAge, now, 4, 1);
            Assert.AreEqual(4, first.Count);
            Assert.IsTrue(first.More, "the batch was full");
            BatchResult rest = db.PruneHistory(cutoffAge, now, 1000, 1);
            Assert.IsFalse(rest.More);
            foreach (CharacterRecord c in new[] { c1, c2 })
            {
                List<HistoryEntry> rows = db.ListHistory(c.Id, 100);
                Assert.GreaterOrEqual(rows.Count, 3);
                foreach (HistoryEntry r in rows.Skip(1))
                    Assert.GreaterOrEqual(r.AtMs, now - cutoffAge, "everything left (but the newest) is within the window");
                Assert.AreEqual(db.GetCharacter(c.Id).Version, rows[0].Version, "the newest row stays");
            }
            // keeping nothing but the window: the newest of an old character can go when told to
            clock.Advance(100_000);
            db.PruneHistory(1000, clock.NowMs, 1000, 0);
            Assert.AreEqual(0, db.ListHistory(c1.Id, 10).Count);
            Assert.AreEqual(0, db.PruneHistory(1000, clock.NowMs, 1000, 0).Count, "nothing left to do");
            Assert.AreEqual(0, db.PruneHistory(-1, clock.NowMs, 1000, 0).Count, "a negative window does nothing");
        }

        [Test]
        public void History_TheDailySnapshot_CoversCharactersThatChangedSinceTheirLastRow()
        {
            Reopen(new StoragePolicy { HistoryEveryKthSave = 0 });
            AccountRecord a = Account();
            CharacterRecord c1 = Char(a, "Aria"), c2 = Char(a, "Bryn");
            LeaseGrant g = Take(c1, Host("city-1", "city"));
            long v = 1;
            for (int i = 0; i < 3; i++)
                v = SaveOk(g, v, "n" + i, "wallet", "{\"i\":" + i + "}");   // three saves, no history (K = 0)
            Assert.AreEqual(1, db.ListHistory(c1.Id, 10).Count);
            BatchResult tooSoon = db.SnapshotHistory(clock.NowMs, 24 * 3600 * 1000L, 100);
            Assert.AreEqual(0, tooSoon.Count, "the newest row is younger than a day");
            clock.Advance(24 * 3600 * 1000L + 1);
            BatchResult done = db.SnapshotHistory(clock.NowMs, 24 * 3600 * 1000L, 100);
            Assert.AreEqual(1, done.Count, "only the character that changed (c2 has not)");
            HistoryEntry row = db.ListHistory(c1.Id, 1)[0];
            Assert.AreEqual(HistoryReasons.Daily, row.Reason);
            Assert.AreEqual(v, row.Version);
            Assert.AreEqual("{\"i\":2}", db.GetHistory(c1.Id, v).Sections["wallet"]);
            Assert.AreEqual(1, db.ListHistory(c2.Id, 10).Count);
            Assert.AreEqual(0, db.SnapshotHistory(clock.NowMs, 24 * 3600 * 1000L, 100).Count, "idempotent");
        }

        [Test]
        public void History_ADeadCharacterIsNotSnapshotted_AndTheRowsOfAUnknownCharacterAreEmpty()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            Assert.AreEqual(DbStatus.Ok, db.DeleteCharacter(a.Id, c.Id, clock.NowMs));
            clock.Advance(48 * 3600 * 1000L);
            Assert.AreEqual(0, db.SnapshotHistory(clock.NowMs, 1000, 100).Count);
            Assert.AreEqual(0, db.ListHistory("nobody", 10).Count);
            Assert.IsNull(db.GetHistory("nobody", 1));
        }

        [Test]
        public void History_ATamperedRow_IsNotRestored()
        {
            if (!IsSql)
                Assert.Ignore("only a SQL database can be damaged from outside in a test");
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            Assert.IsTrue(TryTamper("UPDATE sm_character_history SET sections_gz = " + (db.ProviderName.IndexOf("postgres", StringComparison.OrdinalIgnoreCase) >= 0 ? "'\\x00ff00ff'::bytea" : "X'00FF00FF'") + " WHERE character_id = '" + c.Id + "'"));
            Assert.IsNull(db.GetHistory(c.Id, 1), "an undecodable row reads as nothing");
            DbResult<long> r = db.RestoreFromHistory(c.Id, 1, "op", clock.NowMs);
            Assert.AreEqual(DbStatus.Invalid, r.Status, r.ToString());
            Assert.AreEqual(1, db.GetCharacter(c.Id).Version);
        }

        // ================================================================== accounts: bans and session generations
        [Test]
        public void Bans_ATemporaryBan_ExpiresByItself_BumpsTheSessionGeneration_AndRevokesDevices()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            long gen0 = db.GetAccount(a.Id).SessionGen;
            Assert.AreEqual(1, gen0);
            string token = RedirectSecret.Hash("t", Secret("device-1"));
            Assert.AreEqual(DbStatus.Ok, db.IssueDeviceToken(a.Id, token, clock.NowMs, 3600_000, "10.0.0").Status);
            long until = clock.NowMs + 3600_000;
            DbResult<BanInfo> ban = db.BanAccount(a.Id, until, "boosting", clock.NowMs, "operator-eve");
            Assert.AreEqual(DbStatus.Ok, ban.Status, ban.ToString());
            Assert.AreEqual(gen0 + 1, ban.Value.SessionGen);
            Assert.IsTrue(AccountRules.IsValidBanId(ban.Value.BanId), ban.Value.BanId);
            Assert.AreEqual(until, ban.Value.UntilMs);
            AccountRecord banned = db.GetAccount(a.Id);
            Assert.IsTrue(banned.Banned);
            Assert.AreEqual(until, banned.BannedUntilMs);
            Assert.AreEqual(ban.Value.BanId, banned.BanId);
            Assert.AreEqual("boosting", banned.BanReason);
            Assert.AreEqual(gen0 + 1, banned.SessionGen);
            Assert.AreEqual(0, db.ListDeviceTokens(a.Id, clock.NowMs).Count, "every resume token is gone");
            Assert.AreEqual(DbStatus.Banned, db.AcquireLease(c.Id, a.Id, Host("srv", "city"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Banned, db.CreateCharacter(a.Id, "Second", null, 0, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Banned, db.IssueDeviceToken(a.Id, token, clock.NowMs, 3600_000, "x").Status);
            Assert.AreEqual(1, AuditCount(AuditKinds.AccountBanned));
            clock.Advance(3600_000 + 1);
            Assert.IsFalse(db.GetAccount(a.Id).IsBannedAt(clock.NowMs), "it ran out");
            Assert.AreEqual(DbStatus.Ok, db.AcquireLease(c.Id, a.Id, Host("srv", "city"), clock.NowMs, Ttl).Status, "no job was needed to lift it");
        }

        [Test]
        public void Bans_APermanentBan_NeedsAnOperatorToLift()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            DbResult<BanInfo> ban = db.BanAccount(a.Id, 0, "cheating", clock.NowMs, "operator-eve", "REF123");
            Assert.AreEqual("REF123", ban.Value.BanId);
            clock.Advance(10L * 365 * 24 * 3600 * 1000);
            Assert.AreEqual(DbStatus.Banned, db.AcquireLease(c.Id, a.Id, Host("srv", "city"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Ok, db.UnbanAccount(a.Id, clock.NowMs, "operator-eve"));
            AccountRecord now = db.GetAccount(a.Id);
            Assert.IsFalse(now.Banned);
            Assert.AreEqual("", now.BanId);
            Assert.AreEqual(0, now.BannedUntilMs);
            Assert.AreEqual(DbStatus.Ok, db.AcquireLease(c.Id, a.Id, Host("srv", "city"), clock.NowMs, Ttl).Status);
            Assert.AreEqual(DbStatus.Ok, db.UnbanAccount(a.Id, clock.NowMs, "operator-eve"), "idempotent");
            Assert.AreEqual(1, AuditCount(AuditKinds.AccountUnbanned));
        }

        [Test]
        public void Bans_BadArguments_AreInvalid_AndAnUnknownAccountIsNotFound()
        {
            AccountRecord a = Account();
            Assert.AreEqual(DbStatus.Invalid, db.BanAccount(a.Id, clock.NowMs - 1, "x", clock.NowMs, "op").Status, "ends in the past");
            Assert.AreEqual(DbStatus.Invalid, db.BanAccount(a.Id, 0, "x", clock.NowMs, "").Status, "no operator");
            Assert.AreEqual(DbStatus.Invalid, db.BanAccount(a.Id, 0, "x", clock.NowMs, "op", "lower").Status, "bad ban id");
            Assert.AreEqual(DbStatus.NotFound, db.BanAccount("nobody", 0, "x", clock.NowMs, "op").Status);
            Assert.AreEqual(DbStatus.NotFound, db.UnbanAccount("nobody", clock.NowMs, "op"));
            Assert.AreEqual(DbStatus.Invalid, db.UnbanAccount(a.Id, clock.NowMs, ""));
            Assert.IsFalse(db.GetAccount(a.Id).Banned);
            DbResult<BanInfo> clipped = db.BanAccount(a.Id, 0, new string('r', 5000), clock.NowMs, "op");
            Assert.AreEqual(AccountRules.MaxBanReasonChars, clipped.Value.Reason.Length, "the reason is clipped");
        }

        [Test]
        public void Bans_TheStageOneUpdateAccount_StillBans_AndNowEndsTheSessions()
        {
            AccountRecord a = Account();
            string token = RedirectSecret.Hash("t", Secret("device-1"));
            db.IssueDeviceToken(a.Id, token, clock.NowMs, 3600_000, "");
            Assert.AreEqual(DbStatus.Ok, db.UpdateAccount(a.Id, "newhash", 1234, true, "cheating"));
            AccountRecord b = db.GetAccount(a.Id);
            Assert.IsTrue(b.Banned);
            Assert.AreEqual(0, b.BannedUntilMs, "for good");
            Assert.AreEqual("cheating", b.BanReason);
            Assert.AreEqual(2, b.SessionGen, "a ban ends every session, whichever call made it");
            Assert.IsTrue(AccountRules.IsValidBanId(b.BanId));
            Assert.AreEqual(0, db.ListDeviceTokens(a.Id, clock.NowMs).Count);
            Assert.AreEqual(DbStatus.Ok, db.UpdateAccount(a.Id, null, null, true, null), "banning twice changes nothing more");
            Assert.AreEqual(2, db.GetAccount(a.Id).SessionGen);
            Assert.AreEqual(DbStatus.Ok, db.UpdateAccount(a.Id, null, null, false, null));
            Assert.IsFalse(db.GetAccount(a.Id).Banned);
            Assert.AreEqual("newhash", db.GetAccount(a.Id).PasswordHash, "other fields untouched");
        }

        [Test]
        public void Sessions_BumpingTheGeneration_RevokesEveryDeviceToken()
        {
            AccountRecord a = Account("alice"), other = Account("bob");
            string t1 = RedirectSecret.Hash("t", Secret("one")), t2 = RedirectSecret.Hash("t", Secret("two")), t3 = RedirectSecret.Hash("t", Secret("three"));
            db.IssueDeviceToken(a.Id, t1, clock.NowMs, 3600_000, "");
            db.IssueDeviceToken(a.Id, t2, clock.NowMs, 3600_000, "");
            db.IssueDeviceToken(other.Id, t3, clock.NowMs, 3600_000, "");
            DbResult<long> gen = db.BumpSessionGen(a.Id, clock.NowMs, "password changed");
            Assert.AreEqual(DbStatus.Ok, gen.Status);
            Assert.AreEqual(2, gen.Value);
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(t1, clock.NowMs, 3600_000, null, 0).Status);
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(t2, clock.NowMs, 3600_000, null, 0).Status);
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(t3, clock.NowMs, 3600_000, null, 0).Status, "another account's token is untouched");
            Assert.AreEqual(DbStatus.NotFound, db.BumpSessionGen("nobody", clock.NowMs, "x").Status);
            Assert.AreEqual(1, AuditCount(AuditKinds.SessionsRevoked));
        }

        // ================================================================== device tokens
        private static string Tok(string text) => RedirectSecret.Hash("device", Encoding.UTF8.GetBytes(text));

        [Test]
        public void Devices_OnlyTheHashOfATokenIsAccepted()
        {
            AccountRecord a = Account();
            foreach (string bad in new[] { "plain-token", "", null, new string('A', 64), new string('a', 63), new string('a', 65), "../../etc" })
                Assert.AreEqual(DbStatus.Invalid, db.IssueDeviceToken(a.Id, bad, clock.NowMs, 1000, "").Status, "token '" + bad + "'");
            Assert.AreEqual(DbStatus.Invalid, db.IssueDeviceToken(a.Id, Tok("x"), clock.NowMs, 0, "").Status, "no lifetime");
            Assert.AreEqual(DbStatus.NotFound, db.IssueDeviceToken("nobody", Tok("x"), clock.NowMs, 1000, "").Status);
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken("plain-token", clock.NowMs, 1000, null, 0).Status);
        }

        [Test]
        public void Devices_AnAccountHoldsAtMostFive_TheLeastRecentlyUsedGoes()
        {
            AccountRecord a = Account();
            var tokens = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                clock.Advance(1000);
                tokens.Add(Tok("t" + i));
                Assert.AreEqual(DbStatus.Ok, db.IssueDeviceToken(a.Id, tokens[i], clock.NowMs, 3600_000, "").Status);
            }
            Assert.AreEqual(5, db.ListDeviceTokens(a.Id, clock.NowMs).Count);
            clock.Advance(1000);
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(tokens[0], clock.NowMs, 3600_000, null, 0).Status, "token 0 is used: it is no longer the least recently used");
            clock.Advance(1000);
            DbResult<DeviceTokenInfo> sixth = db.IssueDeviceToken(a.Id, Tok("t5"), clock.NowMs, 3600_000, "");
            Assert.AreEqual(DbStatus.Ok, sixth.Status);
            Assert.AreEqual(5, db.ListDeviceTokens(a.Id, clock.NowMs).Count, "the cap holds");
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(tokens[1], clock.NowMs, 3600_000, null, 0).Status, "token 1 was the least recently used");
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(tokens[0], clock.NowMs, 3600_000, null, 0).Status);
            Assert.AreEqual(DbStatus.Exists, db.IssueDeviceToken(a.Id, Tok("t5"), clock.NowMs, 3600_000, "").Status, "the same token twice");
        }

        [Test]
        public void Devices_TheExpirySlidesOnUse_AndATokenThatRanOutIsGone()
        {
            AccountRecord a = Account();
            string t = Tok("t");
            db.IssueDeviceToken(a.Id, t, clock.NowMs, 10_000, "10.1.2");
            clock.Advance(9_000);
            DeviceTokenUse use = db.UseDeviceToken(t, clock.NowMs, 10_000, null, 0);
            Assert.AreEqual(DbStatus.Ok, use.Status, use.Message);
            Assert.AreEqual(a.Id, use.Token.AccountId);
            Assert.AreEqual(clock.NowMs + 10_000, use.Token.ExpiresMs);
            Assert.AreEqual(1, use.Token.SessionGen);
            Assert.AreEqual("10.1.2", use.Token.Source);
            clock.Advance(9_000);
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(t, clock.NowMs, 10_000, null, 0).Status, "still valid: the window slid");
            clock.Advance(10_001);
            DeviceTokenUse gone = db.UseDeviceToken(t, clock.NowMs, 10_000, null, 0);
            Assert.AreEqual(DbStatus.NotFound, gone.Status);
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(t, clock.NowMs, 10_000, null, 0).Status, "and it was removed");
            Assert.AreEqual(0, db.ListDeviceTokens(a.Id, clock.NowMs).Count);
        }

        [Test]
        public void Devices_RotateOnUse_TheOldTokenStopsWorking_AReplayRevokesTheDevice()
        {
            // The contract after the resume-token work (tombstones; see DeviceRules.Use and AccountsP3ResumeTests.AnOldTokenOlderThanThePreviousOneIsATombstone_*):
            // a device remembers its CURRENT token, the PREVIOUS one (a lost answer may still present it, inside the grace) and a TOMBSTONE of the one before. This test used to expect
            // "NotFound: an older one is simply unknown"; a token replaced for good is now RECOGNISED, because its presentation is evidence that somebody holds a copy. What the test
            // protects is unchanged: an old token never opens the account, a replay is detected and the device is revoked, whatever token it presents next.
            AccountRecord a = Account();
            string t0 = Tok("t0"), t1 = Tok("t1"), t2 = Tok("t2");
            db.IssueDeviceToken(a.Id, t0, clock.NowMs, 3600_000, "");
            DeviceTokenUse r1 = db.UseDeviceToken(t0, clock.NowMs, 3600_000, t1, 0);
            Assert.AreEqual(DbStatus.Ok, r1.Status, r1.Message);
            Assert.AreEqual(1, db.ListDeviceTokens(a.Id, clock.NowMs).Count, "the same device, a new token");
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(t1, clock.NowMs, 3600_000, t2, 0).Status);
            // t0 is two rotations old: a tombstone. It does not open the account, and its presentation is a replay (a copy exists), not "unknown"
            DeviceTokenUse ancient = db.UseDeviceToken(t0, clock.NowMs, 3600_000, null, 0);
            Assert.AreEqual(DbStatus.Conflict, ancient.Status, "a token replaced twice ago is a tombstone: a replay");
            Assert.IsTrue(ancient.Replayed);
            Assert.AreEqual(a.Id, ancient.AccountId);
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(t2, clock.NowMs, 3600_000, null, 0).Status, "the device is revoked: even its newest token is dead");
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(t1, clock.NowMs, 3600_000, null, 0).Status, "and so is the one before: the whole chain of the device");
            Assert.AreEqual(0, db.ListDeviceTokens(a.Id, clock.NowMs).Count);
            Assert.AreEqual(1, AuditCount(AuditKinds.DeviceReplayed));

            // the same with another device: somebody presents the token that was just replaced (the PREVIOUS one), grace 0: a copy exists
            string u0 = Tok("u0"), u1 = Tok("u1"), u2 = Tok("u2");
            db.IssueDeviceToken(a.Id, u0, clock.NowMs, 3600_000, "");
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(u0, clock.NowMs, 3600_000, u1, 0).Status);
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(u1, clock.NowMs, 3600_000, u2, 0).Status);
            DeviceTokenUse replay = db.UseDeviceToken(u1, clock.NowMs, 3600_000, null, 0);
            Assert.AreEqual(DbStatus.Conflict, replay.Status);
            Assert.IsTrue(replay.Replayed);
            Assert.AreEqual(a.Id, replay.AccountId);
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(u2, clock.NowMs, 3600_000, null, 0).Status, "the device is revoked: even its newest token is dead");
            Assert.AreEqual(2, AuditCount(AuditKinds.DeviceReplayed));
        }

        [Test]
        public void Devices_ACurrentTokenPresentedWithoutANewOne_ConfirmsIt_AndThePreviousTokenIsAReplayAtOnce()
        {
            // confirm-on-receipt (DeviceRules.Use, AccountsP3FixTests.AConfirmationRetiresThePreviousTokenAtOnce_*): the client showed that it holds the new token, so the lost-answer
            // grace is over: the previous token becomes a tombstone even INSIDE the grace. The other devices of the account are not touched.
            AccountRecord a = Account();
            string t0 = Tok("t0"), t1 = Tok("t1"), other = Tok("other");
            db.IssueDeviceToken(a.Id, other, clock.NowMs, 3600_000, "");
            db.IssueDeviceToken(a.Id, t0, clock.NowMs, 3600_000, "");
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(t0, clock.NowMs, 3600_000, t1, 60_000).Status);
            clock.Advance(1_000);
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(t1, clock.NowMs, 3600_000, null, 60_000).Status, "the confirmation: the current token is accepted");
            clock.Advance(1_000);
            DeviceTokenUse copy = db.UseDeviceToken(t0, clock.NowMs, 3600_000, null, 60_000);
            Assert.AreEqual(DbStatus.Conflict, copy.Status, "inside the grace, but confirmed: the old token is a copy");
            Assert.IsTrue(copy.Replayed);
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(t1, clock.NowMs, 3600_000, null, 60_000).Status, "the device is revoked");
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(other, clock.NowMs, 3600_000, null, 60_000).Status, "another device of the account is not signed out");
            Assert.AreEqual(1, AuditCount(AuditKinds.DeviceReplayed));
        }

        [Test]
        public void Devices_ALostAnswer_IsForgivenOnceInsideTheGrace()
        {
            AccountRecord a = Account();
            string t0 = Tok("t0"), t1 = Tok("t1"), t2 = Tok("t2");
            db.IssueDeviceToken(a.Id, t0, clock.NowMs, 3600_000, "");
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(t0, clock.NowMs, 3600_000, t1, 5_000).Status);   // the answer carrying t1 never arrives
            clock.Advance(2_000);
            DeviceTokenUse retry = db.UseDeviceToken(t0, clock.NowMs, 3600_000, t2, 5_000);
            Assert.AreEqual(DbStatus.Ok, retry.Status, "the old token still works within the grace: " + retry.Message);
            Assert.IsFalse(retry.Replayed);
            Assert.AreEqual(1, db.ListDeviceTokens(a.Id, clock.NowMs).Count, "still one device");
            // the token whose delivery failed (t1) is replaced for good by the retry. Used to be "gone" (NotFound); since the tombstones it is RECOGNISED: if the owner (or a thief
            // holding a copy) presents it later, somebody else used the old token first, so it is a replay. Either way it never opens the account.
            clock.Advance(10_000);
            // beyond the grace (counted from the rotation) the old token t0 is a replay; this revokes the device, so it is checked on a copy of the scenario below
            DeviceTokenUse late = db.UseDeviceToken(t0, clock.NowMs, 3600_000, null, 5_000);
            Assert.AreEqual(DbStatus.Conflict, late.Status, "beyond the grace (counted from the rotation) it is a replay");
            Assert.IsTrue(late.Replayed);
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(t2, clock.NowMs, 3600_000, null, 0).Status, "the replay revoked the device: even the token made by the retry is dead");

            // the second property, on a fresh device: the token whose delivery failed is a TOMBSTONE after the forgiven retry (a device keeps ONE tombstone: a confirmation of the
            // retry's token would move the previous token into that slot, so the failed token is presented first here)
            string v0 = Tok("v0"), v1 = Tok("v1"), v2 = Tok("v2");
            db.IssueDeviceToken(a.Id, v0, clock.NowMs, 3600_000, "");
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(v0, clock.NowMs, 3600_000, v1, 5_000).Status);
            clock.Advance(2_000);
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(v0, clock.NowMs, 3600_000, v2, 5_000).Status, "forgiven once, inside the grace");
            DeviceTokenUse failedDelivery = db.UseDeviceToken(v1, clock.NowMs, 3600_000, null, 5_000);
            Assert.AreEqual(DbStatus.Conflict, failedDelivery.Status, "the token whose delivery failed is a tombstone: presenting it is a replay, never a login");
            Assert.IsTrue(failedDelivery.Replayed);
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(v2, clock.NowMs, 3600_000, null, 5_000).Status, "and the device is revoked");

            // the third property: the retry's token is the device's current one and works (and what the retry replaced never does)
            string w0 = Tok("w0"), w1 = Tok("w1"), w2 = Tok("w2");
            db.IssueDeviceToken(a.Id, w0, clock.NowMs, 3600_000, "");
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(w0, clock.NowMs, 3600_000, w1, 5_000).Status);
            clock.Advance(2_000);
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(w0, clock.NowMs, 3600_000, w2, 5_000).Status);
            DeviceTokenUse confirmed = db.UseDeviceToken(w2, clock.NowMs, 3600_000, null, 5_000);
            Assert.AreEqual(DbStatus.Ok, confirmed.Status, "the new one works: " + confirmed.Message);
            Assert.AreEqual(1, db.ListDeviceTokens(a.Id, clock.NowMs).Count, "one device");
        }

        [Test]
        public void Devices_ABannedOrBumpedAccount_RejectsItsTokens()
        {
            AccountRecord a = Account();
            string t = Tok("t");
            db.IssueDeviceToken(a.Id, t, clock.NowMs, 3600_000, "");
            // tamper-free path: a ban ends the tokens; a lifted ban does not bring them back
            db.BanAccount(a.Id, clock.NowMs + 1000, "x", clock.NowMs, "op");
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(t, clock.NowMs, 3600_000, null, 0).Status);
            clock.Advance(2000);
            Assert.AreEqual(DbStatus.NotFound, db.UseDeviceToken(t, clock.NowMs, 3600_000, null, 0).Status, "revoked for good");
        }

        [Test]
        public void Devices_TheNewTokenOfARotationMustBeNew()
        {
            AccountRecord a = Account();
            string t0 = Tok("t0"), t1 = Tok("t1");
            db.IssueDeviceToken(a.Id, t0, clock.NowMs, 3600_000, "");
            db.IssueDeviceToken(a.Id, t1, clock.NowMs, 3600_000, "");
            DeviceTokenUse r = db.UseDeviceToken(t0, clock.NowMs, 3600_000, t1, 0);
            Assert.AreEqual(DbStatus.Exists, r.Status, "rotating into a token that exists is refused: " + r.Message);
            Assert.AreEqual(DbStatus.Invalid, db.UseDeviceToken(t0, clock.NowMs, 3600_000, "plain", 0).Status);
            Assert.AreEqual(DbStatus.Ok, db.UseDeviceToken(t0, clock.NowMs, 3600_000, null, 0).Status, "t0 was not consumed");
        }

        [Test]
        public void Devices_RevokeOneAndRevokeAll()
        {
            AccountRecord a = Account("alice"), b = Account("bob");
            string[] t = { Tok("1"), Tok("2"), Tok("3") };
            db.IssueDeviceToken(a.Id, t[0], clock.NowMs, 3600_000, "");
            db.IssueDeviceToken(a.Id, t[1], clock.NowMs, 3600_000, "");
            db.IssueDeviceToken(b.Id, t[2], clock.NowMs, 3600_000, "");
            Assert.AreEqual(DbStatus.Ok, db.RevokeDeviceToken(t[0]));
            Assert.AreEqual(DbStatus.NotFound, db.RevokeDeviceToken(t[0]));
            Assert.AreEqual(1, db.RevokeAllDeviceTokens(a.Id));
            Assert.AreEqual(0, db.RevokeAllDeviceTokens(a.Id));
            Assert.AreEqual(1, db.ListDeviceTokens(b.Id, clock.NowMs).Count);
            Assert.AreEqual(db.ListDeviceTokens(b.Id, clock.NowMs)[0].Id.Length, DeviceRules.HandleChars, "only a handle is ever shown");
        }

        // ================================================================== housekeeping
        [Test]
        public void Purge_DeletedCharacters_AreRemovedForGood_AfterTheirTime_InBatches()
        {
            AccountRecord a = Account();
            var ids = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                CharacterRecord c = Char(a, "Hero" + i);
                ids.Add(c.Id);
            }
            CharacterRecord keeper = Char(a, "Keeper");
            for (int i = 0; i < 5; i++)
            {
                clock.Advance(1000);
                Assert.AreEqual(DbStatus.Ok, db.DeleteCharacter(a.Id, ids[i], clock.NowMs));
            }
            long thirtyDays = 30L * 24 * 3600 * 1000;
            Assert.AreEqual(0, db.PurgeDeletedCharacters(thirtyDays, clock.NowMs, 100).Count, "too soon");
            clock.Advance(thirtyDays - 1500);   // the first three (deleted at +1 s, +2 s, +3 s) are now more than 30 days old, the last two are not
            BatchResult first = db.PurgeDeletedCharacters(thirtyDays, clock.NowMs, 2);
            Assert.AreEqual(2, first.Count);
            Assert.IsTrue(first.More);
            BatchResult second = db.PurgeDeletedCharacters(thirtyDays, clock.NowMs, 100);
            Assert.AreEqual(1, second.Count);
            Assert.IsFalse(second.More);
            Assert.AreEqual(0, db.PurgeDeletedCharacters(thirtyDays, clock.NowMs, 100).Count);
            Assert.AreEqual(0, db.ListHistory(ids[0], 10).Count, "their history went with them");
            clock.Advance(thirtyDays);
            Assert.AreEqual(2, db.PurgeDeletedCharacters(thirtyDays, clock.NowMs, 100).Count);
            Assert.IsNotNull(db.GetCharacter(keeper.Id), "a living character is never purged");
            Assert.AreEqual(1, db.ListCharacters(a.Id, clock.NowMs).Count);
            Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
            Assert.AreEqual(DbStatus.Ok, db.CreateCharacter(a.Id, "Hero0", null, 0, clock.NowMs).Status, "the name is free");
        }

        [Test]
        public void Purge_NeverEnteredAccounts_AreRemoved_ButNotThoseThatPlayed_OrWereBanned()
        {
            AccountRecord idle = Account("idle"), player = Account("player"), banned = Account("banned"), fresh = Account("fresh");
            CharacterRecord unused = Char(idle, "Unused");
            CharacterRecord played = Char(player, "Played");
            Take(played, Host("srv", "city"));
            db.BanAccount(banned.Id, 0, "x", clock.NowMs, "op");
            clock.Advance(14L * 24 * 3600 * 1000 + 1000);
            fresh = Account("fresh2");
            long fourteenDays = 14L * 24 * 3600 * 1000;
            BatchResult r = db.PurgeNeverEnteredAccounts(fourteenDays, clock.NowMs, 100);
            Assert.AreEqual(2, r.Count, "idle and the older 'fresh'");
            Assert.IsNull(db.GetAccount(idle.Id));
            Assert.IsNull(db.GetCharacter(unused.Id), "the characters it made but never played go too");
            Assert.IsNotNull(db.GetAccount(player.Id));
            Assert.IsNotNull(db.GetAccount(banned.Id), "a banned account's record is kept");
            Assert.IsNotNull(db.GetAccount(fresh.Id), "an account younger than the window stays");
            Assert.IsNull(db.FindAccountByName("idle"));
            Assert.AreEqual(DbStatus.Ok, db.CreateAccount("idle", "hash", clock.NowMs).Status, "the name is free again");
            Assert.AreEqual(1, AuditCount(AuditKinds.AccountsPurged));
            Assert.IsTrue(db.CheckIntegrity().Ok, db.CheckIntegrity().ToString());
        }

        [Test]
        public void Purge_TheAuditTrail_IsPrunedByAgeInBatches()
        {
            AccountRecord a = Account();
            for (int i = 0; i < 10; i++)
            {
                clock.Advance(1000);
                db.Audit("test.note", null, a.Id, "srv", "note " + i, clock.NowMs);
            }
            int total = db.ReadAudit(1000, null).Count;
            long cutoffAge = 5500;
            BatchResult first = db.PruneAudit(cutoffAge, clock.NowMs, 3);
            Assert.AreEqual(3, first.Count);
            Assert.IsTrue(first.More);
            BatchResult rest = db.PruneAudit(cutoffAge, clock.NowMs, 1000);
            Assert.IsFalse(rest.More);
            List<AuditEntry> left = db.ReadAudit(1000, null);
            Assert.AreEqual(total - first.Count - rest.Count, left.Count);
            foreach (AuditEntry e in left)
                Assert.GreaterOrEqual(e.AtMs, clock.NowMs - cutoffAge);
            Assert.AreEqual(0, db.PruneAudit(-5, clock.NowMs, 10).Count);
        }

        // ================================================================== bounded audit
        [Test]
        public void Audit_TheExternalCallIsClipped_AndAFloodIsBounded_ButStateChangesAreNeverDropped()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            db.Audit(new string('k', 500), c.Id, a.Id, "srv", new string('d', 5000), clock.NowMs);
            AuditEntry clipped = db.ReadAudit(1, null)[0];
            Assert.LessOrEqual(clipped.Kind.Length, new StoragePolicy().MaxAuditKindChars);
            Assert.LessOrEqual(clipped.Detail.Length, new StoragePolicy().MaxAuditDetailChars);
            clock.Advance(5000);
            for (int i = 0; i < 1000; i++)
                db.Audit("flood.line", c.Id, a.Id, "srv", "line " + i, clock.NowMs);
            int stored = 0;
            foreach (AuditEntry e in db.ReadAudit(5000, c.Id))
                if (e.Kind == "flood.line")
                    stored++;
            Assert.LessOrEqual(stored, new StoragePolicy().AuditLinesPerSecond, "a thousand lines in one second are not a thousand rows");
            Assert.Greater(stored, 0);
            // authority changes are state changes: they are always written, flood or not
            HostRef host = Host("srv", "city");
            Take(c, host);
            Assert.AreEqual(1, AuditCount(AuditKinds.LeaseGranted, c.Id));
            clock.Advance(5000);
            for (int i = 0; i < 100; i++)
                db.Audit("flood.line", c.Id, a.Id, "srv", "line " + i, clock.NowMs);
            Assert.AreEqual(1, AuditCount(AuditKinds.LeaseGranted, c.Id));
        }

        // ================================================================== the database's own facts
        [Test]
        public void Meta_TheInstanceId_IsStable_AndAnOperatorCanChangeIt()
        {
            string id = db.GetDbInstanceId();
            Assert.IsTrue(Ids.IsWellFormed(id), id);
            Assert.AreEqual(id, db.GetDbInstanceId());
            string fresh = db.ChangeDbInstanceId("operator-eve", clock.NowMs);
            Assert.AreNotEqual(id, fresh);
            Assert.AreEqual(fresh, db.GetDbInstanceId());
            Assert.AreEqual(1, AuditCount(AuditKinds.DbInstanceChanged));
            Assert.Throws<ArgumentException>(() => db.ChangeDbInstanceId("", clock.NowMs));
            Assert.AreEqual(SchemaVersions.Current, db.GetSchemaVersion());
        }

        [Test]
        public void Meta_ThePepperCheck_IsSetOnce_AndReplacingItNeedsAFlag()
        {
            Assert.IsNull(db.GetPepperCheck());
            var one = new PepperCheck("pep-1", new string('a', 64));
            var two = new PepperCheck("pep-2", new string('b', 64));
            Assert.AreEqual(DbStatus.Ok, db.SetPepperCheck(one, false, clock.NowMs).Status);
            PepperCheck have = db.GetPepperCheck();
            Assert.AreEqual("pep-1", have.PepperId);
            Assert.AreEqual(new string('a', 64), have.Check);
            Assert.AreEqual(DbStatus.Ok, db.SetPepperCheck(one, false, clock.NowMs).Status, "the same value again is fine");
            Assert.AreEqual(DbStatus.Exists, db.SetPepperCheck(two, false, clock.NowMs).Status, "a mistyped pepper must not silently replace the check");
            Assert.AreEqual("pep-1", db.GetPepperCheck().PepperId);
            Assert.AreEqual(DbStatus.Ok, db.SetPepperCheck(two, true, clock.NowMs).Status);
            Assert.AreEqual("pep-2", db.GetPepperCheck().PepperId);
            Assert.AreEqual(DbStatus.Invalid, db.SetPepperCheck(new PepperCheck("bad:id", new string('a', 64)), true, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.SetPepperCheck(new PepperCheck("ok", "nothex"), true, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Invalid, db.SetPepperCheck(null, true, clock.NowMs).Status);
            Assert.AreEqual("pep-2", db.GetPepperCheck().PepperId);
        }

        [Test]
        public void Meta_TheMinimumScheme_OnlyGoesUp()
        {
            Assert.AreEqual(0, db.GetMinScheme());
            Assert.AreEqual(2, db.RaiseMinScheme(2, clock.NowMs));
            Assert.AreEqual(2, db.RaiseMinScheme(1, clock.NowMs), "no downgrade");
            Assert.AreEqual(2, db.GetMinScheme());
            Assert.AreEqual(5, db.RaiseMinScheme(5, clock.NowMs));
            Assert.AreEqual(5, db.GetMinScheme());
        }

        [Test]
        public void Meta_TheLastSeenClock_OnlyGoesUp()
        {
            Assert.AreEqual(0, db.GetLastSeenMs());
            Assert.AreEqual(0, db.TouchLastSeen(1000));
            Assert.AreEqual(1000, db.GetLastSeenMs());
            Assert.AreEqual(1000, db.TouchLastSeen(500), "returns what was stored");
            Assert.AreEqual(1000, db.GetLastSeenMs(), "a clock that went back does not pull the mark back");
            Assert.AreEqual(1000, db.TouchLastSeen(2000));
            Assert.AreEqual(2000, db.GetLastSeenMs());
        }

        [Test]
        public void Meta_AClaimedHubEpoch_FencesAnOlderHub_ForEveryGrant()
        {
            IHubDatabase second = CreateSecond(null);
            if (second == null)
                Assert.Ignore("this provider has no second handle on its data (a local file is one process's)");
            using (second)
            {
                AccountRecord a = Account();
                CharacterRecord c = Char(a);
                Assert.AreEqual(1, db.ClaimHubEpoch(clock.NowMs));
                Assert.AreEqual(1, db.GetHubEpoch());
                HostRef city = Host("city-1", "city");
                HostRef city2 = Host("city-2", "city");
                LeaseGrant g = Take(c, city);
                Assert.AreEqual(2, second.ClaimHubEpoch(clock.NowMs), "a second hub claims the database");
                // the first hub is stale: it cannot grant anything any more
                DbResult<LeaseGrant> denied = db.AcquireLease(c.Id, a.Id, city2, clock.NowMs + Ttl * 3, Ttl);
                Assert.AreEqual(DbStatus.Denied, denied.Status, denied.ToString());
                Assert.AreEqual(DbStatus.Denied, db.RegisterIncarnation("x", "inc", 0, clock.NowMs).Status);
                Assert.AreEqual(DbStatus.Denied, db.RedeemTransfer(Ids.New(), new string('a', 64), city, "ch", clock.NowMs).Status);
                Assert.Throws<DbUnavailableException>(() => db.RegisterHost("y", clock.NowMs));
                Assert.Throws<DbUnavailableException>(() => db.FenceHost("y", clock.NowMs, "op"));
                // ... but its holders' saves under valid leases are not grants: they go on
                Assert.AreEqual(DbStatus.Ok, db.Save(g.Token, 1, Set("n", "inventory", "{\"ok\":1}"), clock.NowMs, Ttl).Status);
                // the new hub grants
                Assert.AreEqual(DbStatus.Held, second.AcquireLease(c.Id, a.Id, city2, clock.NowMs, Ttl).Status, "a normal answer, not a refusal");
                Assert.AreEqual(3, second.ClaimHubEpoch(clock.NowMs));
                Assert.AreEqual(3, db.GetHubEpoch());
            }
        }

        // ================================================================== name keys
        [Test]
        public void Names_ConfusableNames_AreTheSameName()
        {
            AccountRecord a = Account();
            Assert.AreEqual(DbStatus.Ok, db.CreateCharacter(a.Id, "Kape", null, 0, clock.NowMs).Status);
            string cyrillic = "\u041a\u0430\u0440\u0435";   // K a p e, every letter Cyrillic: ONE writing system, so the name is allowed, and its skeleton is the Latin name's
            Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(a.Id, cyrillic, null, 0, clock.NowMs).Status, "a name of Cyrillic look-alikes is the Latin name");
            Assert.AreEqual(DbStatus.Invalid, db.CreateCharacter(a.Id, "Ka\u0440e", null, 0, clock.NowMs).Status, "a name that mixes Latin and Cyrillic is refused outright");
            Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(a.Id, "KAPE", null, 0, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(a.Id, "K\u00e1pe", null, 0, clock.NowMs).Status, "an accent");
            Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(a.Id, "Ka-pe", null, 0, clock.NowMs).Status, "separators do not make a different name");
            Assert.AreEqual(DbStatus.Ok, db.CreateCharacter(a.Id, "Bill", null, 0, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(a.Id, "Bi1l", null, 0, clock.NowMs).Status, "a digit one looks like an l");
            Assert.AreEqual(DbStatus.Ok, db.CreateCharacter(a.Id, "Ross", null, 0, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(a.Id, "R0ss", null, 0, clock.NowMs).Status, "a zero looks like an o");
            Assert.AreEqual(DbStatus.Ok, db.CreateCharacter(a.Id, "Maria", null, 0, clock.NowMs).Status);
            Assert.AreEqual(DbStatus.Exists, db.CreateCharacter(a.Id, "Marla", null, 0, clock.NowMs).Status, "the Security skeleton treats i, l and 1 as one shape");
            Assert.AreEqual("Kape", db.FindCharacterByName(cyrillic).Name, "the lookup uses the same key");
            Assert.AreEqual("Bill", db.FindCharacterByName("BI1L").Name);
        }

        [Test]
        public void Names_ADeletedCharactersNameIsFree_ForAConfusableOne()
        {
            AccountRecord a = Account();
            CharacterRecord c = db.CreateCharacter(a.Id, "Kape", null, 0, clock.NowMs).Value;
            Assert.AreEqual(DbStatus.Ok, db.DeleteCharacter(a.Id, c.Id, clock.NowMs));
            Assert.AreEqual(DbStatus.Ok, db.CreateCharacter(a.Id, "\u041a\u0430\u0440\u0435", null, 0, clock.NowMs).Status);
        }

        // ================================================================== cluster tables
        [Test]
        public void Nodes_CanBeStored_Listed_AndRevoked()
        {
            Assert.AreEqual(0, db.ListNodes().Count);
            Assert.AreEqual(DbStatus.Ok, db.PutNode(new NodeRecord { NodeId = "city-1", Role = "city", Serial = 3, AdvertiseHost = "10.0.0.5", AdvertisePort = 7777, SecretVersion = 2 }, clock.NowMs));
            Assert.AreEqual(DbStatus.Ok, db.PutNode(new NodeRecord { NodeId = "dungeon-1", Role = "dungeon", Serial = 1, AdvertiseHost = "10.0.0.6", AdvertisePort = 7778 }, clock.NowMs));
            List<NodeRecord> nodes = db.ListNodes();
            Assert.AreEqual(new[] { "city-1", "dungeon-1" }, nodes.Select(n => n.NodeId).ToArray());
            NodeRecord city = db.GetNode("city-1");
            Assert.AreEqual("city", city.Role);
            Assert.AreEqual(3, city.Serial);
            Assert.AreEqual(7777, city.AdvertisePort);
            Assert.AreEqual(2, city.SecretVersion);
            Assert.IsFalse(city.Revoked);
            Assert.AreEqual(DbStatus.Ok, db.SetNodeRevoked("city-1", true, clock.NowMs));
            Assert.IsTrue(db.GetNode("city-1").Revoked);
            Assert.AreEqual(1, AuditCount(AuditKinds.NodeRevoked));
            Assert.AreEqual(DbStatus.Ok, db.SetNodeRevoked("city-1", true, clock.NowMs), "idempotent");
            Assert.AreEqual(DbStatus.NotFound, db.SetNodeRevoked("nobody", true, clock.NowMs));
            Assert.AreEqual(DbStatus.Ok, db.PutNode(new NodeRecord { NodeId = "city-1", Role = "city", Serial = 4, AdvertiseHost = "10.0.0.5", AdvertisePort = 7777, Revoked = true }, clock.NowMs), "an upsert");
            Assert.AreEqual(4, db.GetNode("city-1").Serial);
            Assert.IsNull(db.GetNode("nobody"));
            Assert.AreEqual(DbStatus.Invalid, db.PutNode(new NodeRecord { NodeId = "", Role = "x" }, clock.NowMs));
            Assert.AreEqual(DbStatus.Invalid, db.PutNode(new NodeRecord { NodeId = "n", AdvertisePort = 70000 }, clock.NowMs));
            Assert.AreEqual(DbStatus.Invalid, db.PutNode(null, clock.NowMs));
        }

        [Test]
        public void Runs_CanBeStored_Listed_AndPruned()
        {
            var open = new RunRecord { RunId = "run:aaaa", HostId = "dungeon-1", HostGeneration = 2, State = RunState.Open, Members = "c1,c2", CreatedMs = 10, ExpiresMs = 5_000, Attempts = 1 };
            var closed = new RunRecord { RunId = "run:bbbb", HostId = "dungeon-1", HostGeneration = 2, State = RunState.Closed, Members = "c3", CreatedMs = 20, ExpiresMs = 1_000 };
            Assert.AreEqual(DbStatus.Ok, db.PutRun(open, clock.NowMs));
            Assert.AreEqual(DbStatus.Ok, db.PutRun(closed, clock.NowMs));
            Assert.AreEqual(2, db.ListRuns(null).Count);
            Assert.AreEqual(1, db.ListRuns(RunState.Open).Count);
            RunRecord got = db.GetRun("run:aaaa");
            Assert.AreEqual("dungeon-1", got.HostId);
            Assert.AreEqual(2, got.HostGeneration);
            Assert.AreEqual("c1,c2", got.Members);
            Assert.AreEqual(1, got.Attempts);
            open.Attempts = 2;
            Assert.AreEqual(DbStatus.Ok, db.PutRun(open, clock.NowMs), "an upsert");
            Assert.AreEqual(RunState.Open, db.GetRun("run:aaaa").State);
            Assert.AreEqual(2, db.GetRun("run:aaaa").Attempts);
            Assert.AreEqual(0, db.PruneRuns(100_000, 50_000, 10).Count, "not old enough");
            BatchResult pruned = db.PruneRuns(1_000, 10_000, 10);
            Assert.AreEqual(1, pruned.Count, "only the run that closed and expired long ago");
            Assert.IsNull(db.GetRun("run:bbbb"));
            Assert.AreEqual(DbStatus.Ok, db.DeleteRun("run:aaaa"));
            Assert.AreEqual(DbStatus.NotFound, db.DeleteRun("run:aaaa"));
            Assert.AreEqual(DbStatus.Invalid, db.PutRun(new RunRecord { RunId = "" }, clock.NowMs));
            Assert.AreEqual(DbStatus.Invalid, db.PutRun(new RunRecord { RunId = "r", Members = new string('m', 5000) }, clock.NowMs));
        }

        // ================================================================== integrity
        [Test]
        public void Integrity_ADatabaseInNormalUse_IsClean_AndCountsWhatIsThere()
        {
            AccountRecord a = Account("alice"), b = Account("bob");
            CharacterRecord c1 = Char(a, "Aria"), c2 = Char(b, "Bryn");
            HostRef city = Host("city-1", "city");
            LeaseGrant g = Take(c1, city);
            Take(c2, city);
            SaveOk(g, 1, "n", "wallet", "{}");
            Saga s = BeginProtected(g, 2, Host("dungeon-1", "dungeon:1"));
            Redeem(s, "ch");
            db.IssueDeviceToken(a.Id, Tok("t"), clock.NowMs, 3600_000, "");
            IntegrityReport r = db.CheckIntegrity();
            Assert.IsTrue(r.Ok, r.ToString());
            Assert.AreEqual(2, r.Counts["accounts"]);
            Assert.AreEqual(2, r.Counts["characters"]);
            Assert.AreEqual(1, r.Counts["devices"]);
            Assert.GreaterOrEqual(r.Counts["history"], 3);
            Assert.AreEqual(2, r.Counts["hosts"]);
            Assert.Greater(r.Counts["audit"], 0);
        }

        [Test]
        public void Integrity_FindsADamagedRow()
        {
            if (!IsSql)
                Assert.Ignore("only a SQL database can be damaged from outside in a test");
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            Take(c, Host("city-1", "city"));
            Assert.IsTrue(db.CheckIntegrity().Ok);
            Assert.IsTrue(TryTamper("INSERT INTO sm_character_sections (character_id, name, data, version) VALUES ('ghost', 'inventory', '{}', 1)"));
            Assert.IsTrue(TryTamper("UPDATE sm_characters SET lease_state = 2 WHERE id = '" + c.Id + "'"));   // in transit with no transfer
            IntegrityReport r = db.CheckIntegrity();
            Assert.IsFalse(r.Ok);
            Assert.IsTrue(r.Issues.Any(i => i.Contains("ghost")), r.ToString());
            Assert.IsTrue(r.Issues.Any(i => i.Contains("in transit")), r.ToString());
        }

        // ================================================================== concurrent callers (the same race on every provider)
        /// <summary>Runs <paramref name="n"/> workers released together; returns what each returned. The first exception of any worker fails the test.</summary>
        private static T[] Race<T>(int n, Func<int, T> work)
        {
            var results = new T[n];
            var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
            using (var start = new System.Threading.Barrier(n))
            {
                var tasks = new System.Threading.Tasks.Task[n];
                for (int i = 0; i < n; i++)
                {
                    int me = i;
                    tasks[i] = System.Threading.Tasks.Task.Factory.StartNew(() =>
                    {
                        try
                        {
                            start.SignalAndWait();
                            results[me] = work(me);
                        }
                        catch (Exception e)
                        {
                            errors.Enqueue(e);
                        }
                    }, System.Threading.Tasks.TaskCreationOptions.LongRunning);
                }
                Assert.IsTrue(System.Threading.Tasks.Task.WaitAll(tasks, 120_000), "the racing callers finished (no deadlock)");
            }
            if (errors.TryDequeue(out Exception first))
                throw new AssertionException("a racing caller threw: " + first);
            return results;
        }

        [Test]
        public void Race_ManyChannelsRedeemingOneTicketAtOnce_ExactlyOneWins_TheOthersAreDeniedAndAudited()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            Saga s = BeginProtected(Take(c, Host("city-1", "city")), 1, dungeon);
            DbResult<RedeemGrant>[] r = Race(8, i => db.RedeemTransfer(s.TransferId, s.Hash, dungeon, "channel-" + i, clock.NowMs, "inc-" + i, i));
            Assert.AreEqual(1, r.Count(x => x.Status == DbStatus.Ok), "exactly one channel redeemed it: " + string.Join(",", r.Select(x => x.Status)));
            Assert.AreEqual(7, r.Count(x => x.Status == DbStatus.Denied), "every other channel was refused");
            TransferInfo t = db.GetTransfer(s.TransferId);
            Assert.AreEqual(TransferState.Redeemed, t.State);
            string winner = r.Single(x => x.Status == DbStatus.Ok).Value != null ? t.RedeemedBinding : null;
            StringAssert.StartsWith("channel-", winner);
            Assert.AreEqual(7, AuditCount(AuditKinds.RedirectReplay), "each losing attempt left one audit line");
            Assert.IsTrue(db.CheckIntegrity().Ok);
        }

        [Test]
        public void Race_ManyAcceptsOfOneTicket_BumpTheEpochOnce_AndEveryoneSeesTheSameGrant()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            LeaseGrant source = Take(c, Host("city-1", "city"));
            Saga s = BeginProtected(source, 1, dungeon);
            Assert.AreEqual(DbStatus.Ok, Redeem(s, "channel-A").Status);
            DbResult<LeaseGrant>[] r = Race(8, i => db.AcceptTransfer(c.Id, s.TransferId, dungeon, clock.NowMs, Ttl, s.Hash));
            foreach (DbResult<LeaseGrant> x in r)
            {
                Assert.AreEqual(DbStatus.Ok, x.Status, x.ToString());
                Assert.AreEqual(source.Token.Epoch + 1, x.Value.Token.Epoch, "one acceptance, one epoch");
            }
            Assert.AreEqual(source.Token.Epoch + 1, db.GetCharacter(c.Id).Lease.Epoch);
            Assert.AreEqual(1, AuditCount(AuditKinds.TransferAccepted, c.Id), "accepted once");
        }

        [Test]
        public void Race_AWrongDestinationAndTheRightOne_OnlyTheRightOneGetsTheCharacter()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef dungeon = Host("dungeon-1", "dungeon:7");
            HostRef thief = Host("dungeon-2", "dungeon:8");
            Saga s = BeginProtected(Take(c, Host("city-1", "city")), 1, dungeon);
            Assert.AreEqual(DbStatus.Ok, Redeem(s, "channel-A").Status);
            DbResult<LeaseGrant>[] r = Race(6, i => db.AcceptTransfer(c.Id, s.TransferId, i % 2 == 0 ? dungeon : thief, clock.NowMs, Ttl, s.Hash));
            for (int i = 0; i < r.Length; i++)
                if (i % 2 == 0)
                    Assert.AreEqual(DbStatus.Ok, r[i].Status, "the named destination: " + r[i]);
                else
                    Assert.AreNotEqual(DbStatus.Ok, r[i].Status, "another host never gets it: " + r[i]);
            Assert.AreEqual("dungeon-1", db.GetCharacter(c.Id).Lease.Host.ServerId);
        }

        [Test]
        public void Race_TwoWritersOfTheSameVersion_ExactlyOneCommits_TheOtherConflicts()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            LeaseGrant g = Take(c, Host("city-1", "city"));
            for (int round = 0; round < 5; round++)
            {
                long version = db.GetCharacter(c.Id).Version;
                int round1 = round;
                DbResult<long>[] r = Race(6, i => db.Save(g.Token, version, Set("w" + round1 + "-" + i, "wallet", "{\"by\":" + i + "}"), clock.NowMs, Ttl));
                Assert.AreEqual(1, r.Count(x => x.Status == DbStatus.Ok), "one writer of version " + version + ": " + string.Join(",", r.Select(x => x.Status)));
                Assert.AreEqual(5, r.Count(x => x.Status == DbStatus.Conflict));
                Assert.AreEqual(version + 1, db.GetCharacter(c.Id).Version);
            }
            Assert.IsTrue(db.CheckIntegrity().Ok);
        }

        [Test]
        public void Race_TwoHostsTakingOneCharacter_OneHoldsIt_TheEpochGoesUpOnce()
        {
            AccountRecord a = Account();
            CharacterRecord c = Char(a);
            HostRef h1 = Host("city-1", "city"), h2 = Host("city-2", "city");
            DbResult<LeaseGrant>[] r = Race(8, i => db.AcquireLease(c.Id, c.AccountId, i % 2 == 0 ? h1 : h2, clock.NowMs, Ttl));
            Assert.AreEqual(1, r.Select((x, i) => new { x, i }).Where(p => p.x.Status == DbStatus.Ok).Select(p => p.i % 2).Distinct().Count(), "only one host got a lease");
            Assert.AreEqual(1, db.GetCharacter(c.Id).Lease.Epoch);
        }

        [Test]
        public void Race_ManyPresentationsOfOneDeviceToken_RotateItOnce_AndNeverLeaveTwoLiveTokens()
        {
            AccountRecord a = Account();
            string t0 = Tok("t0");
            db.IssueDeviceToken(a.Id, t0, clock.NowMs, 3600_000, "");
            DeviceTokenUse[] r = Race(8, i => db.UseDeviceToken(t0, clock.NowMs, 3600_000, Tok("new-" + i), 0));
            Assert.AreEqual(1, r.Count(x => x.Status == DbStatus.Ok), "one presentation rotated it: " + string.Join(",", r.Select(x => x.Status)));
            Assert.LessOrEqual(db.ListDeviceTokens(a.Id, clock.NowMs).Count, 1, "never two live tokens for one device");
        }

        [Test]
        public void Race_ManyDevicesIssuedAtOnce_NeverMoreThanTheCap()
        {
            AccountRecord a = Account();
            Race(20, i => db.IssueDeviceToken(a.Id, Tok("d" + i), clock.NowMs + i, 3600_000, "").Status);
            Assert.AreEqual(new StoragePolicy().MaxDevicesPerAccount, db.ListDeviceTokens(a.Id, clock.NowMs + 100).Count, "five at most");
            Assert.IsTrue(db.CheckIntegrity().Ok);
        }

        [Test]
        public void Race_ABanAndTokenIssues_LeaveNoLiveTokenOfABannedAccount()
        {
            for (int round = 0; round < 4; round++)
            {
                AccountRecord a = Account("racer" + round);
                int r2 = round;
                Race(9, i =>
                {
                    if (i == 4)
                        return db.BanAccount(a.Id, 0, "race", clock.NowMs, "op").Status;
                    return db.IssueDeviceToken(a.Id, Tok("race" + r2 + "-" + i), clock.NowMs, 3600_000, "").Status;
                });
                Assert.IsTrue(db.GetAccount(a.Id).Banned, "banned");
                Assert.AreEqual(0, db.ListDeviceTokens(a.Id, clock.NowMs).Count, "a token issued before the ban was revoked by it, one issued after was refused (round " + round + ")");
            }
        }

        [Test]
        public void Race_SeveralCharactersCreatedWithConfusableNames_OnlyOneExists()
        {
            AccountRecord[] accounts = Enumerable.Range(0, 6).Select(i => Account("owner" + i)).ToArray();
            string[] variants = { "Maria", "MARIA", "Mar-ia", "Mari\u00e1", "Mar ia", "mARIA" };
            DbResult<CharacterRecord>[] r = Race(6, i => db.CreateCharacter(accounts[i].Id, variants[i], Sections("card", "x"), 0, clock.NowMs));
            Assert.AreEqual(1, r.Count(x => x.Status == DbStatus.Ok), "one name, one character: " + string.Join(",", r.Select(x => x.Status)));
            Assert.AreEqual(5, r.Count(x => x.Status == DbStatus.Exists), string.Join(",", r.Select(x => x.Status + ":" + x.Message)));
            Assert.IsTrue(db.CheckIntegrity().Ok);
        }
    }

    /// <summary>The same contract on the write-ahead-log provider with nothing on disk.</summary>
    public class MemoryDatabaseV2Tests : DatabaseV2ContractTests
    {
        protected override IHubDatabase Create(StoragePolicy policy) => LocalFileDatabase.OpenInMemory(policy);
    }

    /// <summary>The same contract on the write-ahead-log provider on disk.</summary>
    public class LocalFileDatabaseV2Tests : DatabaseV2ContractTests
    {
        private string folder;

        protected override IHubDatabase Create(StoragePolicy policy)
        {
            folder = Path.Combine(Path.GetTempPath(), "sm-db-v2-" + Guid.NewGuid().ToString("N"));
            return LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false, Policy = policy });
        }

        protected override void Cleanup()
        {
            try { if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception) { }
        }
    }

    /// <summary>The same contract on SQLite.</summary>
    public class SqliteDatabaseV2Tests : DatabaseV2ContractTests
    {
        private string file;

        protected override bool IsSql => true;

        private SqlOptions Options(StoragePolicy policy) => new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + file, Policy = policy };

        protected override IHubDatabase Create(StoragePolicy policy)
        {
            if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                Assert.Ignore("No SQLite driver (Microsoft.Data.Sqlite or Mono.Data.Sqlite) is installed.");
            file = Path.Combine(Path.GetTempPath(), "sm-sqlite-v2-" + Guid.NewGuid().ToString("N") + ".db");
            return new SqlCharacterDatabase(Options(policy));
        }

        protected override IHubDatabase CreateSecond(StoragePolicy policy) => new SqlCharacterDatabase(Options(policy));

        protected override bool TryTamper(string sql)
        {
            DbProviderFactory f = SqlCharacterDatabase.FindDriver(SqlDialectKind.Sqlite, out _);
            using (DbConnection c = f.CreateConnection())
            {
                c.ConnectionString = "Data Source=" + file;
                c.Open();
                using (DbCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA busy_timeout=10000";
                    cmd.ExecuteNonQuery();
                    cmd.CommandText = sql;
                    cmd.ExecuteNonQuery();
                }
            }
            return true;
        }

        protected override void Cleanup()
        {
            if (file == null)
                return;
            foreach (string f in new[] { file, file + "-wal", file + "-shm" })
                try { if (File.Exists(f)) File.Delete(f); } catch (Exception) { }
        }
    }

    /// <summary>The same contract on PostgreSQL (SM_TEST_POSTGRES: an EMPTY test database whose sm_* tables are dropped before every test).</summary>
    public class PostgresDatabaseV2Tests : DatabaseV2ContractTests
    {
        private string connection;

        protected override bool IsSql => true;

        private SqlOptions Options(StoragePolicy policy) => new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection, Policy = policy };

        protected override IHubDatabase Create(StoragePolicy policy)
        {
            connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to a test database's connection string (and install Npgsql) to run the PostgreSQL tests.");
            SqlCharacterDatabase.DropAll(Options(null));
            return new SqlCharacterDatabase(Options(policy));
        }

        protected override IHubDatabase CreateSecond(StoragePolicy policy) => new SqlCharacterDatabase(Options(policy));

        protected override bool TryTamper(string sql)
        {
            DbProviderFactory f = SqlCharacterDatabase.FindDriver(SqlDialectKind.PostgreSql, out _);
            using (DbConnection c = f.CreateConnection())
            {
                c.ConnectionString = connection;
                c.Open();
                using (DbCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = sql;
                    cmd.ExecuteNonQuery();
                }
            }
            return true;
        }
    }

    /// <summary>The same contract through the POOLED database (three SQLite connections, characters routed to lanes by hash).</summary>
    public class PooledSqliteDatabaseV2Tests : DatabaseV2ContractTests
    {
        private string file;

        protected override bool IsSql => true;

        private SqlOptions Options(StoragePolicy policy) => new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + file, Policy = policy };

        protected override IHubDatabase Create(StoragePolicy policy)
        {
            if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                Assert.Ignore("No SQLite driver is installed.");
            file = Path.Combine(Path.GetTempPath(), "sm-sqlite-pool-" + Guid.NewGuid().ToString("N") + ".db");
            using (new SqlCharacterDatabase(Options(policy))) { }   // the schema is made once, before the lanes open
            return new PooledCharacterDatabase(i => new SqlCharacterDatabase(Options(policy)), new PoolOptions { Lanes = 3, OpDeadlineMs = 20_000 });
        }

        protected override IHubDatabase CreateSecond(StoragePolicy policy) => new SqlCharacterDatabase(Options(policy));

        protected override bool TryTamper(string sql)
        {
            DbProviderFactory f = SqlCharacterDatabase.FindDriver(SqlDialectKind.Sqlite, out _);
            using (DbConnection c = f.CreateConnection())
            {
                c.ConnectionString = "Data Source=" + file;
                c.Open();
                using (DbCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA busy_timeout=10000";
                    cmd.ExecuteNonQuery();
                    cmd.CommandText = sql;
                    cmd.ExecuteNonQuery();
                }
            }
            return true;
        }

        protected override void Cleanup()
        {
            if (file == null)
                return;
            foreach (string f in new[] { file, file + "-wal", file + "-shm" })
                try { if (File.Exists(f)) File.Delete(f); } catch (Exception) { }
        }
    }

    /// <summary>The same contract through the POOLED database over PostgreSQL: the hub's real configuration (four independent connections, characters routed to lanes by hash).</summary>
    public class PooledPostgresDatabaseV2Tests : DatabaseV2ContractTests
    {
        private string connection;

        protected override bool IsSql => true;

        private SqlOptions Options(StoragePolicy policy) => new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection, Policy = policy };

        protected override IHubDatabase Create(StoragePolicy policy)
        {
            connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to a test database's connection string (and install Npgsql) to run the PostgreSQL tests.");
            SqlCharacterDatabase.DropAll(Options(null));
            using (new SqlCharacterDatabase(Options(policy))) { }   // the schema is made once, before the lanes open
            return new PooledCharacterDatabase(i => new SqlCharacterDatabase(Options(policy)), new PoolOptions { Lanes = 4, OpDeadlineMs = 20_000 });
        }

        protected override IHubDatabase CreateSecond(StoragePolicy policy) => new SqlCharacterDatabase(Options(policy));

        protected override bool TryTamper(string sql)
        {
            DbProviderFactory f = SqlCharacterDatabase.FindDriver(SqlDialectKind.PostgreSql, out _);
            using (DbConnection c = f.CreateConnection())
            {
                c.ConnectionString = connection;
                c.Open();
                using (DbCommand cmd = c.CreateCommand())
                {
                    cmd.CommandText = sql;
                    cmd.ExecuteNonQuery();
                }
            }
            return true;
        }
    }
}
#endif
