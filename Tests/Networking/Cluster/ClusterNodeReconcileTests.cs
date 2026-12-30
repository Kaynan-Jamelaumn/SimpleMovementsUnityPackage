#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The RECONCILE rules of CLUSTER_SPEC E3 as pure functions: what a header read (<c>GetCharacterHeader</c>) proves about a write whose fate the hub forgot (<c>Resolved(Unknown)</c>, a hub that restarted).
    /// Every rule is checked in both directions (the write landed / it did not) and for the two-writer case, which must never be mistaken for either.
    /// </summary>
    [TestFixture]
    public class ClusterNodeReconcileTests
    {
        private const string Me = "city-1";
        private const long Gen = 4;
        private const long Epoch = 6;
        private static readonly string CharId = new string('c', 32);
        private static readonly string TransferId = new string('d', 32);

        private static LinkToken Token(long epoch = Epoch, string realm = "city") => new LinkToken(CharId, realm, epoch);

        private static SaveSet Set(string nonce) => SaveSet.Of(nonce, new Dictionary<string, string> { { "inventory", "{\"a\":1}" } });

        private static LinkLease Lease(string server = Me, long gen = Gen, string realm = "city", long epoch = Epoch, LeaseState state = LeaseState.Active, long remainingMs = 30_000) =>
            new LinkLease(new HostRef(server, gen, realm), epoch, state, remainingMs);

        private static LinkTransfer Transfer(long version, string toRealm = "city", long expiresMs = 15_000, TransferState state = TransferState.Begun) =>
            new LinkTransfer(TransferId, new HostRef(Me, Gen, "city"), "city-2", toRealm, expiresMs, version, 7, state);

        private static LinkCharacter Header(long version, string lastNonce, LinkLease lease, LinkTransfer transfer = null, long epoch = Epoch) =>
            new LinkCharacter(CharId, "pseud-1", "Hero", version, epoch, lastNonce ?? "", "", lease, transfer, null, null);

        private static Func<string, bool> Ours(params string[] nonces) => n => Array.IndexOf(nonces, n) >= 0;

        // ------------------------------------------------------------------ Save
        [Test]
        public void Save_Landed_WhenTheVersionIsExpectedPlusOneAndTheNonceIsMine_TheAnswerIsRebuilt()
        {
            string nonce = Ids.New();
            var item = new LinkSaveItem(Token(), 9, Set(nonce));
            ReconcileVerdict v = RpcReconcile.ForSave(77, item, Header(10, nonce, Lease(remainingMs: 21_000)), Me, Gen, Ours());
            Assert.AreEqual(ReconcileKind.Landed, v.Kind);
            Assert.AreEqual(77UL, v.Synthesized.RequestId);
            Assert.AreEqual(RpcOp.Save, v.Synthesized.Op);
            Assert.AreEqual(RpcOutcome.Executed, v.Synthesized.Outcome);
            Assert.AreEqual(DbStatus.Ok, v.Synthesized.Status);
            var body = (RpcSaveResult)v.Synthesized.Body;
            Assert.AreEqual(10, body.Version);
            Assert.AreEqual(21_000u, body.LeaseRemainingMs, "the remaining lease the header shows");
        }

        [Test]
        public void Save_Landed_NeedsBothTheVersionAndTheNonce()
        {
            string nonce = Ids.New();
            var item = new LinkSaveItem(Token(), 9, Set(nonce));
            // version +1 but somebody else's nonce: a foreign write landed at that version: never "mine"
            ReconcileVerdict foreign = RpcReconcile.ForSave(1, item, Header(10, Ids.New(), Lease()), Me, Gen, Ours());
            Assert.AreEqual(ReconcileKind.Corruption, foreign.Kind);
            // my nonce but a different version: it is not the write that was asked about
            ReconcileVerdict other = RpcReconcile.ForSave(1, item, Header(11, nonce, Lease()), Me, Gen, Ours(nonce));
            Assert.AreEqual(ReconcileKind.Conflict, other.Kind, "an earlier write of mine explains a later version");
        }

        [Test]
        public void Save_NotLanded_WhenTheVersionIsStillTheExpectedOne_AndTheLeaseIsMine()
        {
            var item = new LinkSaveItem(Token(), 9, Set(Ids.New()));
            ReconcileVerdict v = RpcReconcile.ForSave(1, item, Header(9, Ids.New(), Lease()), Me, Gen, Ours());
            Assert.AreEqual(ReconcileKind.NotLanded, v.Kind, "sending it again is a compare-and-swap that cannot apply twice");
            Assert.IsNull(v.Synthesized);
        }

        [Test]
        public void Save_Gone_WhenTheLeaseIsNotMineAnyMore_EveryWayItCanBeNot()
        {
            var item = new LinkSaveItem(Token(), 9, Set(Ids.New()));
            LinkCharacter[] headers =
            {
                null,
                Header(9, "", null, null, Epoch),                              // released
                Header(9, "", Lease(server: "city-2"), null),                  // another node
                Header(9, "", Lease(gen: Gen + 1), null),                      // another generation of this node
                Header(9, "", Lease(realm: "dungeon:run:x"), null),            // another realm
                Header(9, "", Lease(epoch: Epoch + 1), null, Epoch + 1),       // a newer epoch
            };
            foreach (LinkCharacter h in headers)
                Assert.AreEqual(ReconcileKind.Gone, RpcReconcile.ForSave(1, item, h, Me, Gen, Ours()).Kind);
        }

        [Test]
        public void Save_Frozen_WhenTheCharacterWasHandedOff()
        {
            var item = new LinkSaveItem(Token(), 9, Set(Ids.New()));
            LinkCharacter inTransit = Header(10, Ids.New(), Lease(state: LeaseState.InTransit), Transfer(10));
            Assert.AreEqual(ReconcileKind.Frozen, RpcReconcile.ForSave(1, item, inTransit, Me, Gen, Ours()).Kind);
        }

        [Test]
        public void Save_Conflict_WhenAnEarlierWriteOfMineExplainsTheVersion_AndCorruption_WhenNothingDoes()
        {
            string mine = Ids.New();
            var item = new LinkSaveItem(Token(), 9, Set(Ids.New()));
            Assert.AreEqual(ReconcileKind.Conflict, RpcReconcile.ForSave(1, item, Header(12, mine, Lease()), Me, Gen, Ours(mine)).Kind);
            ReconcileVerdict corruption = RpcReconcile.ForSave(1, item, Header(12, Ids.New(), Lease()), Me, Gen, Ours(mine));
            Assert.AreEqual(ReconcileKind.Corruption, corruption.Kind, "a version no write of mine explains while the lease is still mine: two writers");
            StringAssert.Contains("explained by no write", corruption.Detail);
            Assert.AreEqual(ReconcileKind.Corruption, RpcReconcile.ForSave(1, item, Header(12, "", Lease()), Me, Gen, Ours(mine)).Kind, "no nonce at all explains nothing");
            Assert.AreEqual(ReconcileKind.Corruption, RpcReconcile.ForSave(1, item, Header(12, mine, Lease()), Me, Gen, null).Kind, "no memory of own nonces explains nothing");
            Assert.AreEqual(ReconcileKind.Corruption, RpcReconcile.ForSave(1, item, Header(8, Ids.New(), Lease()), Me, Gen, Ours()).Kind, "a version BELOW the expected one is as unexplainable as one above");
        }

        [Test]
        public void Save_TheLeaseIsJudgedOnEpochHostGenerationAndRealm_NotOnTheEpochAlone()
        {
            string nonce = Ids.New();
            var item = new LinkSaveItem(Token(), 9, Set(nonce));
            // same epoch, same version, same nonce: but the lease is another process's: this node cannot claim the write
            Assert.AreEqual(ReconcileKind.Gone, RpcReconcile.ForSave(1, item, Header(10, nonce, Lease(server: "city-9")), Me, Gen, Ours()).Kind);
            Assert.AreEqual(ReconcileKind.Gone, RpcReconcile.ForSave(1, item, Header(10, nonce, Lease(gen: 99)), Me, Gen, Ours()).Kind);
        }

        // ------------------------------------------------------------------ Release
        [Test]
        public void Release_NotLanded_WhileTheLeaseIsStillMine()
        {
            var release = new RpcRelease(Token(), 9, Set(Ids.New()));
            Assert.AreEqual(ReconcileKind.NotLanded, RpcReconcile.ForRelease(1, release, Header(9, "", Lease()), Me, Gen).Kind);
        }

        [Test]
        public void Release_Landed_WhenTheLeaseIsGoneAtMyEpoch_TheAnswerIsOk()
        {
            var release = new RpcRelease(Token(), 9, null);
            ReconcileVerdict v = RpcReconcile.ForRelease(5, release, Header(10, Ids.New(), null, null, Epoch), Me, Gen);
            Assert.AreEqual(ReconcileKind.Landed, v.Kind);
            Assert.AreEqual(RpcOp.Release, v.Synthesized.Op);
            Assert.AreEqual(DbStatus.Ok, v.Synthesized.Status);
            Assert.IsNull(v.Synthesized.Body);
        }

        [Test]
        public void Release_Gone_WhenSomebodyElseHoldsItOrItWasTakenAndReleasedSince()
        {
            var release = new RpcRelease(Token(), 9, null);
            Assert.AreEqual(ReconcileKind.Gone, RpcReconcile.ForRelease(1, release, Header(9, "", Lease(server: "city-2")), Me, Gen).Kind, "another node holds it");
            Assert.AreEqual(ReconcileKind.Gone, RpcReconcile.ForRelease(1, release, Header(11, "", null, null, Epoch + 2), Me, Gen).Kind, "released, but at a newer epoch: not by this write");
            Assert.AreEqual(ReconcileKind.Gone, RpcReconcile.ForRelease(1, release, null, Me, Gen).Kind, "the hub does not show the character at all");
        }

        [Test]
        public void Release_Frozen_WhenTheCharacterWasHandedOffMeanwhile()
        {
            var release = new RpcRelease(Token(), 9, null);
            Assert.AreEqual(ReconcileKind.Frozen, RpcReconcile.ForRelease(1, release, Header(10, Ids.New(), Lease(state: LeaseState.InTransit), Transfer(10)), Me, Gen).Kind);
        }

        // ------------------------------------------------------------------ BeginTransfer
        private static RpcBeginTransfer Begin(string nonce, long expected = 9, string dest = "city-2", string run = "") =>
            new RpcBeginTransfer(Token(), expected, Set(nonce), dest, run);

        [Test]
        public void Begin_Landed_WhenTheCharacterIsInTransitUnderMyNonceAtTheNextVersion_TheAnswerCarriesTheTransferIdAndExpiry()
        {
            string nonce = Ids.New();
            LinkCharacter h = Header(10, nonce, Lease(state: LeaseState.InTransit), Transfer(10, "city", 12_345));
            ReconcileVerdict v = RpcReconcile.ForBegin(3, Begin(nonce), h, Me, Gen, Ours());
            Assert.AreEqual(ReconcileKind.Landed, v.Kind);
            var body = (RpcBeginTransferResult)v.Synthesized.Body;
            Assert.AreEqual(TransferId, body.TransferId);
            Assert.AreEqual(12_345u, body.ExpiresInMs);
            Assert.AreEqual(Epoch, body.Epoch);
            Assert.AreEqual("", body.RunId, "a city destination has no run");
        }

        [Test]
        public void Begin_Landed_ForADungeon_CarriesTheRunIdOfTheRealm()
        {
            string nonce = Ids.New();
            LinkCharacter h = Header(10, nonce, Lease(state: LeaseState.InTransit), Transfer(10, "dungeon:run:abc"));
            var v = RpcReconcile.ForBegin(3, Begin(nonce, run: "run:abc"), h, Me, Gen, Ours());
            Assert.AreEqual(ReconcileKind.Landed, v.Kind);
            Assert.AreEqual("run:abc", ((RpcBeginTransferResult)v.Synthesized.Body).RunId);
        }

        [Test]
        public void Begin_ANegativeExpiry_IsClampedToZero_NeverWrapped()
        {
            string nonce = Ids.New();
            LinkCharacter h = Header(10, nonce, Lease(state: LeaseState.InTransit), Transfer(10, "city", -5_000));
            var v = RpcReconcile.ForBegin(3, Begin(nonce), h, Me, Gen, Ours());
            Assert.AreEqual(0u, ((RpcBeginTransferResult)v.Synthesized.Body).ExpiresInMs);
        }

        [Test]
        public void Begin_InTransitUnderSomebodyElsesWrite_IsCorruption_AndUnderAnEarlierWriteOfMine_IsFrozen()
        {
            string nonce = Ids.New();
            string earlier = Ids.New();
            LinkCharacter foreign = Header(10, Ids.New(), Lease(state: LeaseState.InTransit), Transfer(10));
            Assert.AreEqual(ReconcileKind.Corruption, RpcReconcile.ForBegin(3, Begin(nonce), foreign, Me, Gen, Ours(earlier)).Kind);
            LinkCharacter mineEarlier = Header(10, earlier, Lease(state: LeaseState.InTransit), Transfer(10));
            Assert.AreEqual(ReconcileKind.Frozen, RpcReconcile.ForBegin(3, Begin(nonce), mineEarlier, Me, Gen, Ours(earlier)).Kind);
        }

        [Test]
        public void Begin_NotLanded_WhenTheVersionIsUnchanged_Conflict_WhenAnEarlierWriteMovedIt_Gone_WhenTheLeaseChanged()
        {
            string nonce = Ids.New();
            string earlier = Ids.New();
            Assert.AreEqual(ReconcileKind.NotLanded, RpcReconcile.ForBegin(3, Begin(nonce), Header(9, "", Lease()), Me, Gen, Ours()).Kind);
            Assert.AreEqual(ReconcileKind.Conflict, RpcReconcile.ForBegin(3, Begin(nonce), Header(11, earlier, Lease()), Me, Gen, Ours(earlier)).Kind);
            Assert.AreEqual(ReconcileKind.Corruption, RpcReconcile.ForBegin(3, Begin(nonce), Header(11, Ids.New(), Lease()), Me, Gen, Ours(earlier)).Kind);
            Assert.AreEqual(ReconcileKind.Gone, RpcReconcile.ForBegin(3, Begin(nonce), Header(9, "", Lease(server: "city-2")), Me, Gen, Ours()).Kind);
            Assert.AreEqual(ReconcileKind.Gone, RpcReconcile.ForBegin(3, Begin(nonce), null, Me, Gen, Ours()).Kind);
        }

        // ------------------------------------------------------------------ the helpers
        [Test]
        public void IsOurLease_NeedsTheEpoch_TheServer_TheGeneration_AndTheRealm()
        {
            LinkToken t = Token();
            Assert.IsTrue(RpcReconcile.IsOurLease(Header(9, "", Lease()), t, Me, Gen));
            Assert.IsFalse(RpcReconcile.IsOurLease(null, t, Me, Gen));
            Assert.IsFalse(RpcReconcile.IsOurLease(Header(9, "", null, null, Epoch), t, Me, Gen));
            Assert.IsFalse(RpcReconcile.IsOurLease(Header(9, "", Lease()), null, Me, Gen));
            Assert.IsFalse(RpcReconcile.IsOurLease(Header(9, "", Lease(epoch: Epoch + 1), null, Epoch + 1), t, Me, Gen));
            Assert.IsFalse(RpcReconcile.IsOurLease(Header(9, "", Lease()), t, "city-2", Gen));
            Assert.IsFalse(RpcReconcile.IsOurLease(Header(9, "", Lease()), t, Me, Gen + 1));
            Assert.IsFalse(RpcReconcile.IsOurLease(Header(9, "", Lease(realm: "world")), t, Me, Gen));
            Assert.IsFalse(RpcReconcile.IsOurLease(Header(9, "", Lease(server: "CITY-1")), t, Me, Gen), "ids are compared exactly");
        }

        [TestCase("dungeon:run:abc", "run:abc")]
        [TestCase("dungeon:x", "x")]
        [TestCase("city", "")]
        [TestCase("world", "")]
        [TestCase("", "")]
        [TestCase("dungeon:", "")]
        [TestCase("Dungeon:run:abc", "")]
        [TestCase("xdungeon:run:abc", "")]
        public void RunIdOfRealm_IsTheRunIdOfADungeonRealmAndNothingElse(string realm, string expected) => Assert.AreEqual(expected, RpcReconcile.RunIdOfRealm(realm));

        [Test]
        public void RunIdOfRealm_RefusesWhatCouldNotBeARunId()
        {
            Assert.AreEqual("", RpcReconcile.RunIdOfRealm(null));
            string longest = "dungeon:" + new string('r', ClusterLimits.MaxRunIdChars);
            Assert.AreEqual(new string('r', ClusterLimits.MaxRunIdChars), RpcReconcile.RunIdOfRealm(longest), "the longest legal run id round-trips");
            Assert.AreEqual("", RpcReconcile.RunIdOfRealm(longest + "r"), "one character more could not have been made from a run id");
        }

        [Test]
        public void TheVerdictsDecideOnlyFromTheHeader_NoSectionIsNeeded()
        {
            // a header has no sections; every rule above works on version, nonce, lease and transfer alone
            LinkCharacter h = Header(10, Ids.New(), Lease());
            Assert.AreEqual(0, h.SectionCount);
        }
    }
}
#endif
