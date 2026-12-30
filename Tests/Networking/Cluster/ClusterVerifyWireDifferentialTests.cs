#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// DIFFERENTIAL verification: the REAL database (LocalFileDatabase) is driven through the lease and redirect life cycle, and every answer it gives is converted to the link's records. Anything the database can
    /// legitimately answer must have a representation on the wire; a ProtocolException from the conversion is a state in which the hub CANNOT tell the node what the database said.
    /// </summary>
    public class ClusterVerifyWireDifferentialTests
    {
        private const long Ttl = 45_000;
        private IHubDatabase db;
        private long now;
        private readonly Dictionary<string, long> generations = new Dictionary<string, long>();

        [SetUp]
        public void SetUp()
        {
            db = LocalFileDatabase.OpenInMemory();
            now = 1_700_000_000_000;
            generations.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            db.Dispose();
        }

        private HostRef Host(string server, string realm)
        {
            if (!generations.TryGetValue(server, out long g))
            {
                g = db.RegisterIncarnation(server, Ids.New(), 0, now).Value.Generation;
                generations[server] = g;
            }
            return new HostRef(server, g, realm);
        }

        private CharacterRecord NewCharacter(string name = "Aria")
        {
            AccountRecord a = db.CreateAccount("acct-" + name.ToLowerInvariant(), "hash", now).Value;
            DbResult<CharacterRecord> c = db.CreateCharacter(a.Id, name, new Dictionary<string, string> { ["inventory"] = "{}", ["card"] = name }, 0, now);
            Assert.AreEqual(DbStatus.Ok, c.Status, c.ToString());
            return c.Value;
        }

        private static SaveSet Set(string section, string data) => new SaveSet { Nonce = Ids.New(), Sections = { [section] = data } };

        private LinkGrant ToWire(LeaseGrant g) => LinkGrant.FromLeaseGrant(g, "ps-1", now);

        // ------------------------------------------------------------------------------------------ the happy life cycle must be representable at every step
        [Test]
        public void Verify_EveryAnswerOfTheNormalLifeCycleHasAWireForm()
        {
            HostRef city = Host("city-1", "city");
            CharacterRecord c = NewCharacter();
            LeaseGrant g = db.AcquireLease(c.Id, c.AccountId, city, now, Ttl).Value;
            Assert.DoesNotThrow(() => ToWire(g), "the grant of AcquireLease");

            now += 5_000;
            DbResult<long> saved = db.Save(g.Token, 1, Set("inventory", "{\"a\":1}"), now, Ttl);
            Assert.AreEqual(DbStatus.Ok, saved.Status);
            Assert.DoesNotThrow(() => new RpcSaveResult(saved.Value, (uint)Ttl));

            CharacterRecord header = db.GetCharacterHeader(c.Id);
            Assert.DoesNotThrow(() => LinkCharacter.FromRecord(header, "ps-1", now, false), "header of a held character");

            // lease run out and nobody took it: the header must still be showable (negative remaining time)
            now += 10 * Ttl;
            header = db.GetCharacterHeader(c.Id);
            Assert.DoesNotThrow(() => LinkCharacter.FromRecord(header, "ps-1", now, false), "header after the lease ran out");

            now += 1_000;
            DbStatus released = db.Release(g.Token, saved.Value, Set("inventory", "{\"a\":2}"), now);
            Assert.AreEqual(DbStatus.Ok, released);
            header = db.GetCharacterHeader(c.Id);
            Assert.DoesNotThrow(() => LinkCharacter.FromRecord(header, "ps-1", now, false), "header of a released character");
        }

        [Test]
        public void Verify_EveryAnswerOfTheRedirectSagaHasAWireForm()
        {
            HostRef city = Host("city-1", "city");
            HostRef dungeon = Host("dungeon-2", RealmIds.Dungeon("run:abc"));
            CharacterRecord c = NewCharacter();
            LeaseGrant g = db.AcquireLease(c.Id, c.AccountId, city, now, Ttl).Value;

            string transferId = Ids.New();
            byte[] secret = Encoding.UTF8.GetBytes("the-hubs-secret");
            string hash = RedirectSecret.Hash(transferId, secret);
            DbResult<TransferTicket> t = db.BeginTransfer(g.Token, 1, Set("inventory", "{\"moved\":1}"), dungeon, now, 20_000, new TransferProtection(transferId, hash));
            Assert.AreEqual(DbStatus.Ok, t.Status, t.ToString());
            Assert.DoesNotThrow(() => new RpcBeginTransferResult(t.Value.TransferId, 20_000, g.Token.Epoch + 1, "run:abc"));
            Assert.DoesNotThrow(() => LinkTransfer.FromTicket(t.Value, now), "the ticket");

            CharacterRecord header = db.GetCharacterHeader(c.Id);
            Assert.DoesNotThrow(() => LinkCharacter.FromRecord(header, "ps-1", now, false), "header of a character in transit");

            Assert.AreEqual(DbStatus.Ok, db.MarkTransferDelivered(transferId, now));
            header = db.GetCharacterHeader(c.Id);
            Assert.DoesNotThrow(() => LinkCharacter.FromRecord(header, "ps-1", now, false), "header of a delivered transfer");

            DbResult<RedeemGrant> red = db.RedeemTransfer(transferId, hash, dungeon, "channel-A", now, "inc-1", 7);
            Assert.AreEqual(DbStatus.Ok, red.Status, red.ToString());
            header = db.GetCharacterHeader(c.Id);
            Assert.DoesNotThrow(() => LinkCharacter.FromRecord(header, "ps-1", now, false), "header of a redeemed transfer");

            DbResult<LeaseGrant> accepted = db.AcceptTransfer(c.Id, transferId, dungeon, now, Ttl, hash);
            Assert.AreEqual(DbStatus.Ok, accepted.Status, accepted.ToString());
            Assert.DoesNotThrow(() => ToWire(accepted.Value), "the destination's grant");

            header = db.GetCharacterHeader(c.Id);
            Assert.DoesNotThrow(() => LinkCharacter.FromRecord(header, "ps-1", now, false), "header after the transfer was accepted (LastTransfer is set)");
        }

        [Test]
        public void Verify_TheAbortedSagaAndItsGrantHaveAWireForm()
        {
            HostRef city = Host("city-1", "city");
            HostRef dungeon = Host("dungeon-2", RealmIds.Dungeon("run:abc"));
            CharacterRecord c = NewCharacter("Brin");
            LeaseGrant g = db.AcquireLease(c.Id, c.AccountId, city, now, Ttl).Value;
            string transferId = Ids.New();
            string hash = RedirectSecret.Hash(transferId, Encoding.UTF8.GetBytes("s"));
            Assert.AreEqual(DbStatus.Ok, db.BeginTransfer(g.Token, 1, Set("inventory", "{}"), dungeon, now, 20_000, new TransferProtection(transferId, hash)).Status);
            DbResult<LeaseGrant> back = db.AbortTransfer(g.Token, transferId, now + 1_000, Ttl);
            Assert.AreEqual(DbStatus.Ok, back.Status, back.ToString());
            Assert.DoesNotThrow(() => LinkGrant.FromLeaseGrant(back.Value, "ps-1", now + 1_000), "the grant AbortTransfer returns");
            CharacterRecord header = db.GetCharacterHeader(c.Id);
            Assert.DoesNotThrow(() => LinkCharacter.FromRecord(header, "ps-1", now, false), "header after an abort");
        }

        [Test]
        public void Verify_AGrantThatVoidedAnotherNodesLeaseHasAWireForm()
        {
            HostRef a = Host("city-1", "city");
            HostRef b = Host("city-2", "city");
            CharacterRecord c = NewCharacter("Dara");
            Assert.AreEqual(DbStatus.Ok, db.AcquireLease(c.Id, c.AccountId, a, now, Ttl).Status);
            now += 3 * Ttl; // the first holder vanished
            DbResult<LeaseGrant> second = db.AcquireLease(c.Id, c.AccountId, b, now, Ttl);
            Assert.AreEqual(DbStatus.Ok, second.Status, second.ToString());
            Assert.IsNotNull(second.Value.VoidedLease, "the database reports the voided lease");
            LinkGrant wire = null;
            Assert.DoesNotThrow(() => wire = ToWire(second.Value));
            Assert.LessOrEqual(wire.VoidedLease.Length, ClusterLimits.MaxVoidedLeaseChars);
            // and the round trip through the codec keeps what the node needs to continue: token, version, sections
            ClusterMessage m = LinkCodec.Decode(LinkCodec.Encode(LinkResponse.Executed(5, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(wire))), LinkDirection.HubToNode);
            LinkGrant back = ((RpcGrantResult)((LinkResponse)m).Body).Grant;
            LeaseGrant real = back.ToLeaseGrant(10_000);
            Assert.AreEqual(second.Value.Token.Epoch, real.Token.Epoch);
            Assert.AreEqual(second.Value.Record.Version, real.Record.Version);
            CollectionAssert.AreEquivalent(second.Value.Record.Sections.Keys, real.Record.Sections.Keys);
        }

        // ------------------------------------------------------------------------------------------ the replay the persistence layer promises
        /// <summary>
        /// DEFECT. The database answers a REPEATED AcceptTransfer Ok ("replay": the same host asks again, the lease is NOT extended, CharacterRules.AcceptTransfer lines 373-377 do not look at its expiry). When the repeat
        /// arrives after the lease ran out (the node was partitioned for more than T_lease, then resolves its unanswered request) the result is a grant with RemainingMs below zero, and LinkGrant refuses to exist
        /// for a lease without time left: the hub cannot encode the answer to a perfectly legal database state, the node never gets the grant back and the player stays parked until somebody else takes the character.
        /// The wire must be able to say "yours, but expired, renew now" (a grant with a non-positive duration) or map this to a status; refusing to construct it is the one outcome that has no recovery.
        /// </summary>
        [Test]
        public void Verify_ARepeatedAcceptWhoseLeaseRanOutStillHasAWireForm()
        {
            HostRef city = Host("city-1", "city");
            HostRef dungeon = Host("dungeon-2", RealmIds.Dungeon("run:abc"));
            CharacterRecord c = NewCharacter("Cade");
            LeaseGrant g = db.AcquireLease(c.Id, c.AccountId, city, now, Ttl).Value;
            string transferId = Ids.New();
            byte[] secret = Encoding.UTF8.GetBytes("s3");
            string hash = RedirectSecret.Hash(transferId, secret);
            Assert.AreEqual(DbStatus.Ok, db.BeginTransfer(g.Token, 1, Set("inventory", "{}"), dungeon, now, 20_000, new TransferProtection(transferId, hash)).Status);
            Assert.AreEqual(DbStatus.Ok, db.RedeemTransfer(transferId, hash, dungeon, "ch", now, "inc", 1).Status);
            Assert.AreEqual(DbStatus.Ok, db.AcceptTransfer(c.Id, transferId, dungeon, now, Ttl, hash).Status);

            // the node is cut off for two lease lengths, then asks again
            now += 2 * Ttl;
            DbResult<LeaseGrant> repeat = db.AcceptTransfer(c.Id, transferId, dungeon, now, Ttl, hash);
            Assert.AreEqual(DbStatus.Ok, repeat.Status, "the database answers a replay Ok: " + repeat);
            Assert.DoesNotThrow(() => ToWire(repeat.Value), "the replayed grant has no wire form because its lease has no time left (remaining " + (repeat.Value.Record.Lease.ExpiresMs - now) + " ms)");
        }

        // ------------------------------------------------------------------------------------------ names and ids the database accepts
        [Test]
        public void Verify_EveryCharacterNameTheDatabaseAcceptsCanBeShown()
        {
            HostRef city = Host("city-1", "city");
            var rejected = new List<string>();
            string[] names = { "Aria", "Zoë", "日本語", "O'Brien", "Anne-Marie", "a b c", "Женя", "El_Fuego", "x", "Ab" };
            int i = 0;
            foreach (string name in names)
            {
                AccountRecord a = db.CreateAccount("acct" + i++, "hash", now).Value;
                DbResult<CharacterRecord> r = db.CreateCharacter(a.Id, name, new Dictionary<string, string> { ["card"] = "c" }, 0, now);
                if (r.Status != DbStatus.Ok)
                    continue; // the database refuses this name: nothing to show
                try
                {
                    LinkCharacter.FromRecord(db.GetCharacterHeader(r.Value.Id), "ps", now, false);
                }
                catch (ProtocolException)
                {
                    rejected.Add(name);
                }
            }
            Assert.IsEmpty(rejected, "names the database stores but the link cannot show: " + string.Join(", ", rejected));
        }

        // ------------------------------------------------------------------------------------------ the enumerations must stay in step with the persistence layer
        [Test]
        public void Verify_EveryPersistenceEnumMemberHasAWireNumber()
        {
            foreach (DbStatus s in Enum.GetValues(typeof(DbStatus)))
                Assert.DoesNotThrow(() => WireEnums.Encode(s), "DbStatus." + s);
            foreach (TransferState s in Enum.GetValues(typeof(TransferState)))
                if (s != TransferState.None)
                    Assert.DoesNotThrow(() => WireEnums.Encode(s), "TransferState." + s);
            foreach (LeaseState s in Enum.GetValues(typeof(LeaseState)))
                if (s != LeaseState.None)
                    Assert.DoesNotThrow(() => WireEnums.Encode(s), "LeaseState." + s);
            foreach (RunState s in Enum.GetValues(typeof(RunState)))
                Assert.DoesNotThrow(() => WireEnums.Encode(s), "RunState." + s);
            foreach (TransferResolution s in Enum.GetValues(typeof(TransferResolution)))
                Assert.DoesNotThrow(() => WireEnums.Encode(s), "TransferResolution." + s);
            foreach (SessionState s in Enum.GetValues(typeof(SessionState)))
                Assert.DoesNotThrow(() => WireEnums.ToWire(s), "SessionState." + s);
        }

        // ------------------------------------------------------------------------------------------ a global that can be mutated
        /// <summary>
        /// DEFECT (low). ModelCodec.DefaultPolicy is a public static readonly SectionPolicy whose fields (caps, the AllowedNames set) are public and mutable: any code that "adjusts the policy" through it changes every
        /// decoder and encoder of the process at once, and mutating the HashSet while reader threads use it is a data race. It must be handed out as a copy (Clone) or be immutable.
        /// </summary>
        [Test]
        public void Verify_TheSharedDefaultPolicyCannotBeChangedFromOutside()
        {
            SectionPolicy a = ModelCodec.DefaultPolicy;
            int before = a.MaxSectionBytes;
            a.MaxSectionBytes = 1;
            try
            {
                SectionPolicy b = ModelCodec.DefaultPolicy;
                Assert.AreEqual(before, b.MaxSectionBytes, "changing the object returned by ModelCodec.DefaultPolicy changed the policy every decoder uses");
            }
            finally
            {
                a.MaxSectionBytes = before;
            }
        }
    }
}
#endif
