#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The persistence records on the wire (ModelCodec), what must NOT cross, the section allow-list on READ, the caps, the time rules, the golden bytes that freeze the format, and the version/build id.
    /// </summary>
    public class ClusterLinkModelTests
    {
        private const long HubNow = 5_000_000;

        private static byte[] Written(Action<FrameWriter> write)
        {
            var w = new FrameWriter(64);
            write(w);
            return w.ToArray();
        }

        private static string Hexof(byte[] b) => LinkTestKit.ToHex(b);

        private static bool Contains(byte[] haystack, string needle)
        {
            byte[] n = Encoding.UTF8.GetBytes(needle);
            for (int i = 0; i + n.Length <= haystack.Length; i++)
            {
                bool all = true;
                for (int j = 0; j < n.Length && all; j++)
                    all = haystack[i + j] == n[j];
                if (all)
                    return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ round trips (property tests)
        [Test]
        public void CharactersRoundTripWithTheirDurationsRebasedOnTheReadersClock()
        {
            for (int seed = 1; seed <= 600; seed++)
            {
                var g = new LinkGen(seed);
                LinkCharacter c = g.Character(g.Coin(0.8));
                long sendBase = g.Long(1_000, 3_000_000_000_000L);
                long readBase = g.Long(1_000, 3_000_000_000_000L);
                CharacterRecord sent = c.ToRecord(sendBase);
                byte[] bytes = Written(w => ModelCodec.WriteCharacter(w, sent, c.Pseudonym, sendBase, true));
                var r = new FrameReader(bytes);
                CharacterRecord got = ModelCodec.ReadCharacter(r, readBase);
                r.ExpectEnd();
                LinkDeep.AssertEqual(c.ToRecord(readBase), got, "seed " + seed);
                Assert.AreEqual(c.Pseudonym, got.AccountId, "the account id of a node's record is the pseudonym");
                Assert.AreEqual("", got.NameKey);
                Assert.AreEqual(0, got.CreatedMs);
                Assert.AreEqual(0, got.LastPlayedMs);
                // the same record sent from a hub whose clock reads something else, with every absolute time shifted by the same amount: the same bytes (INV-8 on the wire)
                long shift = g.Long(1, 1_000_000_000_000L);
                CharacterRecord shifted = c.ToRecord(sendBase + shift);
                byte[] bytes2 = Written(w => ModelCodec.WriteCharacter(w, shifted, c.Pseudonym, sendBase + shift, true));
                Assert.AreEqual(Hexof(bytes), Hexof(bytes2), "seed " + seed + ": bytes must not depend on the hub's absolute time");
            }
        }

        [Test]
        public void ARecordWrittenWithoutSectionsReadsBackWithoutThem()
        {
            var g = new LinkGen(41);
            CharacterRecord rec = g.Record(true, 1);
            Assert.Greater(rec.Sections.Count, 0);
            byte[] bytes = Written(w => ModelCodec.WriteCharacter(w, rec, "p-1", 0, false));
            CharacterRecord got = ModelCodec.ReadCharacter(new FrameReader(bytes), 0);
            Assert.AreEqual(0, got.Sections.Count);
            Assert.AreEqual(rec.Id, got.Id);
        }

        [Test]
        public void GrantsRoundTripWithTheTokenTakenFromTheLease()
        {
            for (int seed = 1; seed <= 300; seed++)
            {
                var g = new LinkGen(seed);
                LinkGrant grant = g.Grant();
                LeaseGrant lg = grant.ToLeaseGrant(1_000);
                byte[] bytes = Written(w => ModelCodec.WriteLeaseGrant(w, lg, grant.Character.Pseudonym, 1_000));
                var r = new FrameReader(bytes);
                LeaseGrant back = ModelCodec.ReadLeaseGrant(r, 77_000);
                r.ExpectEnd();
                LinkDeep.AssertEqual(grant.ToLeaseGrant(77_000), back, "seed " + seed);
                Assert.AreEqual(lg.Token.CharacterId, back.Token.CharacterId);
                Assert.AreEqual(lg.Token.Epoch, back.Token.Epoch);
                Assert.IsTrue(lg.Token.Host.Same(back.Token.Host));
                Assert.AreEqual(lg.Record.Epoch, back.Token.Epoch, "the token IS the record's lease");
            }
        }

        [Test]
        public void SaveSetsRoundTripAreDeterministicAndKeepTheDifferenceBetweenEmptyAndDeleted()
        {
            for (int seed = 1; seed <= 500; seed++)
            {
                var g = new LinkGen(seed);
                SaveSet set = g.SaveSet(5, 300);
                byte[] bytes = Written(w => ModelCodec.WriteSaveSet(w, set));
                SaveSet back = ModelCodec.ReadSaveSet(new FrameReader(bytes));
                LinkDeep.AssertEqual(set, back, "seed " + seed);
                // the same content inserted in the opposite order gives the same bytes
                var reversed = new SaveSet { Nonce = set.Nonce };
                var names = new List<string>(set.Sections.Keys);
                names.Reverse();
                foreach (string n in names)
                    reversed.Sections[n] = set.Sections[n];
                Assert.AreEqual(Hexof(bytes), Hexof(Written(w => ModelCodec.WriteSaveSet(w, reversed))), "the order of insertion must not change the bytes");
            }
            var s = new SaveSet { Nonce = "n1" };
            s.Sections["wallet"] = "";
            s.Sections["inventory"] = null;
            SaveSet b = ModelCodec.ReadSaveSet(new FrameReader(Written(w => ModelCodec.WriteSaveSet(w, s))));
            Assert.AreEqual("", b.Sections["wallet"], "an empty section is not a deleted one");
            Assert.IsNull(b.Sections["inventory"], "null deletes the section");
            Assert.AreEqual(2, b.Sections.Count);
        }

        [Test]
        public void HostsTokensSectionsStatusesAndTicketsRoundTrip()
        {
            for (int seed = 1; seed <= 200; seed++)
            {
                var g = new LinkGen(seed);
                HostRef h = g.Host();
                HostRef hb = ModelCodec.ReadHost(new FrameReader(Written(w => ModelCodec.WriteHost(w, h))));
                Assert.IsTrue(h.Same(hb));
                LeaseToken t = g.Token().ToLeaseToken(g.Id(1, 12), g.Long(1, 99));
                LeaseToken tb = ModelCodec.ReadToken(new FrameReader(Written(w => ModelCodec.WriteToken(w, t))));
                Assert.AreEqual(t.CharacterId, tb.CharacterId);
                Assert.AreEqual(t.Epoch, tb.Epoch);
                Assert.IsTrue(t.Host.Same(tb.Host));
                var sec = new SectionData { Name = g.Pick(SectionPolicy.GameSections), Data = g.SectionText(300), Version = g.Long(0, 1000) };
                SectionData sb = ModelCodec.ReadSectionData(new FrameReader(Written(w => ModelCodec.WriteSectionData(w, sec))));
                LinkDeep.AssertEqual(sec, sb);
                TransferTicket ticket = g.Transfer(g.Pick(new[] { TransferState.Begun, TransferState.Delivered, TransferState.Redeemed, TransferState.Accepted, TransferState.Aborted }), g.Long(1, 99)).ToTicket(g.CharacterId(), 1_000);
                byte[] tbytes = Written(w => ModelCodec.WriteTicketHeader(w, ticket, 1_000));
                TransferTicket back = ModelCodec.ReadTicketHeader(new FrameReader(tbytes), 9_000);
                Assert.AreEqual(ticket.TransferId, back.TransferId);
                Assert.AreEqual(ticket.CharacterId, back.CharacterId);
                Assert.IsTrue(ticket.From.Same(back.From));
                Assert.AreEqual(ticket.ToServer, back.ToServer);
                Assert.AreEqual(ticket.ToRealm, back.ToRealm);
                Assert.AreEqual(ticket.ExpiresMs - 1_000 + 9_000, back.ExpiresMs, "a duration rebased onto the reader's clock");
                Assert.AreEqual(ticket.Version, back.Version);
                Assert.AreEqual(ticket.ToGeneration, back.ToGeneration);
                Assert.AreEqual(ticket.State, back.State);
            }
            foreach (object o in Enum.GetValues(typeof(DbStatus)))
            {
                var s = (DbStatus)o;
                Assert.AreEqual(s, ModelCodec.ReadStatus(new FrameReader(Written(w => ModelCodec.WriteStatus(w, s)))));
            }
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadStatus(new FrameReader(new byte[] { 17 })));
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadStatus(new FrameReader(new byte[] { 255 })));
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadStatus(new FrameReader(new byte[0])));
        }

        [Test]
        public void EveryRecordCodecRefusesEveryTruncationWithAProtocolException()
        {
            for (int seed = 1; seed <= 30; seed++)
            {
                var g = new LinkGen(seed);
                var cases = new List<KeyValuePair<string, byte[]>>
                {
                    new KeyValuePair<string, byte[]>("character", Written(w => ModelCodec.WriteCharacter(w, g.Record(true), "pseud", HubNow, true))),
                    new KeyValuePair<string, byte[]>("grant", Written(w => ModelCodec.WriteLeaseGrant(w, g.Grant().ToLeaseGrant(1_000), "pseud", 1_000))),
                    new KeyValuePair<string, byte[]>("saveset", Written(w => ModelCodec.WriteSaveSet(w, g.SaveSet(4, 80)))),
                    new KeyValuePair<string, byte[]>("saveitem", Written(w => ModelCodec.WriteSaveItem(w, g.SaveItem().ToSaveItem("n", 2), null))),
                    new KeyValuePair<string, byte[]>("host", Written(w => ModelCodec.WriteHost(w, g.Host()))),
                    new KeyValuePair<string, byte[]>("token", Written(w => ModelCodec.WriteToken(w, g.Token().ToLeaseToken("n", 2)))),
                    new KeyValuePair<string, byte[]>("section", Written(w => ModelCodec.WriteSectionData(w, new SectionData { Name = "wallet", Data = "{}", Version = 3 }))),
                    new KeyValuePair<string, byte[]>("ticket", Written(w => ModelCodec.WriteTicketHeader(w, g.Transfer(TransferState.Begun, 3).ToTicket(g.CharacterId(), 1_000), 1_000))),
                };
                foreach (KeyValuePair<string, byte[]> c in cases)
                    for (int len = 0; len < c.Value.Length; len++)
                    {
                        var cut = new byte[len];
                        Array.Copy(c.Value, cut, len);
                        Assert.Throws<ProtocolException>(() => ReadByName(c.Key, cut), c.Key + " cut at " + len + " of " + c.Value.Length);
                    }
            }
        }

        private static void ReadByName(string kind, byte[] data)
        {
            var r = new FrameReader(data);
            switch (kind)
            {
                case "character": ModelCodec.ReadCharacter(r, 0); break;
                case "grant": ModelCodec.ReadLeaseGrant(r, 0); break;
                case "saveset": ModelCodec.ReadSaveSet(r); break;
                case "saveitem": ModelCodec.ReadSaveItem(r, "n", 2); break;
                case "host": ModelCodec.ReadHost(r); break;
                case "token": ModelCodec.ReadToken(r); break;
                case "section": ModelCodec.ReadSectionData(r); break;
                default: ModelCodec.ReadTicketHeader(r, 0); break;
            }
        }

        // ------------------------------------------------------------------ what does not cross
        [Test]
        public void AServerIdAndAGenerationNeverCrossInASaveAndTheHubTakesThemFromTheLink()
        {
            var g = new LinkGen(8);
            string canary = "canary-server-x9";
            LeaseToken t = new LeaseToken(g.CharacterId(), new HostRef(canary, 424242, "city"), 7);
            var set = g.SaveSet();
            var item = new SaveItem { Token = t, ExpectedVersion = 3, Set = set };
            byte[] bytes = Written(w => ModelCodec.WriteSaveItem(w, item));
            Assert.IsFalse(Contains(bytes, canary), "the node's own server id is not on the wire: the hub knows who is talking");
            SaveItem got = ModelCodec.ReadSaveItem(new FrameReader(bytes), "the-authenticated-node", 9);
            Assert.AreEqual("the-authenticated-node", got.Token.Host.ServerId);
            Assert.AreEqual(9, got.Token.Host.Generation);
            Assert.AreEqual("city", got.Token.Host.Realm, "the realm is the node's to name (the hub checks it against the role)");
            Assert.AreEqual(7, got.Token.Epoch);
            Assert.AreEqual(3, got.ExpectedVersion);
            Assert.AreEqual(t.CharacterId, got.Token.CharacterId);
            // identity checks on the authenticated side are enforced
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveItem(new FrameReader(bytes), "", 9));
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveItem(new FrameReader(bytes), "n", 0));
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveItem(new FrameReader(bytes), "bad id", 1));
        }

        [Test]
        public void TransferSecretsHashesBindingsAndTimesOfCreationDoNotCrossInACharacterOrATicket()
        {
            var g = new LinkGen(12);
            LinkCharacter c = g.Character(false, 2);
            CharacterRecord rec = c.ToRecord(HubNow);
            rec.Transfer.SecretHash = "5ec7e75ec7e75ec7e75ec7e75ec7e75ec7e75ec7e75ec7e75ec7e75ec7e75ec7";
            rec.Transfer.RedeemedBinding = "CANARY-CHANNEL-BINDING";
            rec.Transfer.RedeemedNode = "CANARY-REDEEMING-NODE";
            rec.Transfer.RedeemedConn = 424242;
            rec.Transfer.CreatedMs = 111_222_333_444;
            rec.NameKey = "CANARY-NAME-KEY";
            rec.CreatedMs = 555_666_777;
            rec.AccountId = "CANARY-ACCOUNT-ID";
            if (rec.LastTransfer != null)
                rec.LastTransfer.SecretHash = "5ec7e75ec7e75ec7e75ec7e75ec7e75ec7e75ec7e75ec7e75ec7e75ec7e75ec7";
            byte[] bytes = Written(w => ModelCodec.WriteCharacter(w, rec, c.Pseudonym, HubNow, true));
            foreach (string canary in new[] { rec.Transfer.SecretHash, "CANARY-CHANNEL-BINDING", "CANARY-REDEEMING-NODE", "CANARY-NAME-KEY", "CANARY-ACCOUNT-ID", "5ec7e75ec7e7" })
                Assert.IsFalse(Contains(bytes, canary), "'" + canary + "' must not be on the wire");
            CharacterRecord got = ModelCodec.ReadCharacter(new FrameReader(bytes), HubNow);
            Assert.AreEqual("", got.Transfer.SecretHash);
            Assert.AreEqual("", got.Transfer.RedeemedBinding);
            Assert.AreEqual("", got.Transfer.RedeemedNode);
            Assert.AreEqual(0, got.Transfer.RedeemedConn);
            Assert.AreEqual(0, got.Transfer.CreatedMs);
            Assert.AreEqual(c.Pseudonym, got.AccountId);
        }

        [Test]
        public void ADeletedOrInconsistentRecordCannotBeShown()
        {
            var g = new LinkGen(5);
            CharacterRecord rec = g.Record(true, 1);
            rec.DeletedMs = 5;
            Assert.Throws<ProtocolException>(() => ModelCodec.WriteCharacter(new FrameWriter(8), rec, "p", HubNow, true));
            rec = g.Record(true, 1);
            rec.Lease.Epoch = rec.Epoch + 1;
            Assert.Throws<ProtocolException>(() => ModelCodec.WriteCharacter(new FrameWriter(8), rec, "p", HubNow, true), "a lease whose epoch is not the character's");
            rec = g.Record(true, 1);
            rec.Transfer = new TransferInfo { Id = g.Hex(32), From = g.Host(), ToServer = "x", ToRealm = "y", Version = rec.Version, State = TransferState.Begun };
            Assert.Throws<ProtocolException>(() => ModelCodec.WriteCharacter(new FrameWriter(8), rec, "p", HubNow, true), "a transfer on an Active lease");
            rec = g.Record(true, 1);
            Assert.Throws<ProtocolException>(() => ModelCodec.WriteCharacter(new FrameWriter(8), rec, "bad pseudonym", HubNow, true));
            Assert.Throws<ProtocolException>(() => ModelCodec.WriteCharacter(new FrameWriter(8), null, "p", HubNow, true));
        }

        // ------------------------------------------------------------------ the invariants of a decoded record
        [Test]
        public void RecordInvariantsAreEnforcedByTheConstructorAndSoByTheDecoder()
        {
            var g = new LinkGen(21);
            string id = g.CharacterId();
            LinkLease active = new LinkLease(g.Host(), 5, LeaseState.Active, 1_000);
            LinkLease transit = new LinkLease(g.Host(), 5, LeaseState.InTransit, 1_000);
            LinkTransfer pending = g.Transfer(TransferState.Begun, 10);
            LinkTransfer done = g.Transfer(TransferState.Accepted, 3);
            var none = new List<SectionData>();
            LinkCharacter Make(long version, long epoch, LinkLease lease, LinkTransfer tr, LinkTransfer last, List<SectionData> sections = null, string name = "Name", string pseudonym = "p") =>
                new LinkCharacter(id, pseudonym, name, version, epoch, "", "", lease, tr, last, sections ?? none);

            Assert.DoesNotThrow(() => Make(10, 5, active, null, done), "the reference record is valid");
            Assert.DoesNotThrow(() => Make(10, 5, transit, pending, done));
            Assert.DoesNotThrow(() => Make(10, 0, null, null, null), "a character nobody has leased yet");
            Assert.Throws<ProtocolException>(() => Make(10, 6, active, null, null), "lease epoch differs from the character's epoch");
            Assert.Throws<ProtocolException>(() => Make(10, 5, null, pending, null), "a transfer without a lease");
            Assert.Throws<ProtocolException>(() => Make(10, 5, transit, null, null), "an InTransit lease without its transfer");
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, pending, null), "an Active lease with a transfer");
            Assert.Throws<ProtocolException>(() => Make(11, 5, transit, pending, null), "a pending transfer at another version than the character's");
            Assert.Throws<ProtocolException>(() => Make(10, 5, transit, g.Transfer(TransferState.Accepted, 10), null), "a pending transfer that already ended");
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, g.Transfer(TransferState.Begun, 3)), "a finished transfer that is still Begun");
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, g.Transfer(TransferState.Redeemed, 3)));
            Assert.Throws<ProtocolException>(() => Make(0, 5, active, null, null), "version 0");
            Assert.Throws<ProtocolException>(() => Make(10, -1, null, null, null), "a negative epoch");
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, null, name: ""), "a character without a name");
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, null, name: new string('n', 65)));
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, null, name: "bad\u202ename"));
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, null, pseudonym: ""), "a character without a pseudonym");
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, null, pseudonym: "a b"));
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, null, new List<SectionData> { new SectionData { Name = "wallet", Data = "x", Version = 11 } }), "a section newer than the character");
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, null, new List<SectionData> { new SectionData { Name = "wallet", Data = "x", Version = -1 } }));
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, null, new List<SectionData> { new SectionData { Name = "wallet", Data = "x", Version = 1 }, new SectionData { Name = "wallet", Data = "y", Version = 1 } }), "a section twice");
            Assert.Throws<ProtocolException>(() => Make(10, 5, active, null, null, new List<SectionData> { null }));
            Assert.Throws<ProtocolException>(() => new LinkLease(g.Host(), 0, LeaseState.Active, 1), "an epoch of 0 is no lease");
            Assert.Throws<ProtocolException>(() => new LinkLease(g.Host(), 1, LeaseState.None, 1));
            Assert.Throws<ProtocolException>(() => new LinkLease(g.Host(), 1, LeaseState.Active, ClusterLimits.MaxDurationMs + 1));
            Assert.Throws<ProtocolException>(() => new LinkLease(new HostRef("x", 0, "city"), 1, LeaseState.Active, 1), "a host with generation 0");
            Assert.Throws<ProtocolException>(() => new LinkLease(new HostRef("x y", 1, "city"), 1, LeaseState.Active, 1));
            Assert.Throws<ProtocolException>(() => new LinkLease(null, 1, LeaseState.Active, 1));
            // a grant is an ACTIVE lease and no pending transfer; its remaining time may be zero or negative (the answer to a REPEATED accept or abort after the lease ran out: "yours, but expired": renew at once)
            Assert.DoesNotThrow(() => new LinkGrant(Make(10, 5, active, null, done), ""));
            Assert.DoesNotThrow(() => new LinkGrant(Make(10, 5, new LinkLease(g.Host(), 5, LeaseState.Active, 0), null, null), ""), "no time left");
            Assert.DoesNotThrow(() => new LinkGrant(Make(10, 5, new LinkLease(g.Host(), 5, LeaseState.Active, -5), null, null), ""), "a lease that ran out");
            Assert.Throws<ProtocolException>(() => new LinkGrant(Make(10, 5, transit, pending, null), ""), "a grant while a transfer is pending");
            Assert.Throws<ProtocolException>(() => new LinkGrant(Make(10, 0, null, null, null), ""), "a grant without a lease");
            Assert.Throws<ProtocolException>(() => new LinkGrant(null, ""));
            Assert.Throws<ProtocolException>(() => new RpcHeaderResult(Make(10, 5, active, null, null, new List<SectionData> { new SectionData { Name = "wallet", Data = "x", Version = 1 } })), "a header carries no sections");
            Assert.Throws<ProtocolException>(() => new LinkTransfer(g.Hex(32), g.Host(), "x", "y", 1, 0, 0, TransferState.Begun), "version 0");
            Assert.Throws<ProtocolException>(() => new LinkTransfer(g.Hex(32), g.Host(), "x", "y", 1, 1, -1, TransferState.Begun), "a negative generation");
            Assert.Throws<ProtocolException>(() => new LinkTransfer(g.Hex(32), g.Host(), "x", "y", 1, 1, 0, TransferState.None));
        }

        [Test]
        public void ARecordWithBrokenInvariantsIsRefusedByTheReaderToo()
        {
            // the same violations as above but as BYTES written by hand (no constructor in the way of the encoder)
            var g = new LinkGen(22);
            string id = g.CharacterId();
            byte[] Record(long version, long epoch, bool lease, long leaseEpoch, byte leaseState, bool transfer, long transferVersion, byte transferState, long sectionVersion)
            {
                var w = new FrameWriter(64);
                w.String(id, 32).String("p", 64).String("Name", 64).I64(version).I64(epoch).String("", 64).String("", 32);
                w.Bool(lease);
                if (lease)
                {
                    ModelCodec.WriteHost(w, new HostRef("n", 3, "city"));
                    w.I64(leaseEpoch).U8(leaseState).I64(1000);
                }
                w.Bool(transfer);
                if (transfer)
                {
                    w.String(g.Hex(32), 32);
                    ModelCodec.WriteHost(w, new HostRef("n", 3, "city"));
                    w.String("dest", 64).String("city", 64).I64(500).I64(transferVersion).I64(0).U8(transferState);
                }
                w.Bool(false); // lastTransfer
                w.VarUInt(1);
                w.String("wallet", 64).Bytes(new byte[] { (byte)'x' }, 100).I64(sectionVersion);
                return w.ToArray();
            }
            Assert.DoesNotThrow(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 5, 1, false, 0, 0, 3)), 0), "the reference bytes are valid");
            Assert.DoesNotThrow(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 5, 2, true, 10, 1, 3)), 0));
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 6, 1, false, 0, 0, 3)), 0), "lease epoch");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, false, 0, 0, true, 10, 1, 3)), 0), "transfer without lease");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 5, 2, false, 0, 0, 3)), 0), "InTransit without transfer");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 5, 1, true, 10, 1, 3)), 0), "Active with transfer");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 5, 2, true, 9, 1, 3)), 0), "transfer version");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 5, 2, true, 10, 4, 3)), 0), "an Accepted transfer is not pending");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 5, 3, false, 0, 0, 3)), 0), "lease state 3");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 5, 0, false, 0, 0, 3)), 0), "lease state 0");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 5, 2, true, 10, 0, 3)), 0), "transfer state 0");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, true, 5, 2, true, 10, 6, 3)), 0), "transfer state 6");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, false, 0, 0, false, 0, 0, 11)), 0), "section newer than the character");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(0, 5, false, 0, 0, false, 0, 0, 0)), 0), "version 0");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadCharacter(new FrameReader(Record(10, 5, false, 0, 0, false, 0, 0, long.MinValue)), 0), "negative section version");
        }

        // ------------------------------------------------------------------ section names (the allow-list is enforced on READ) and caps
        private static byte[] SaveSetBytes(string nonce, params KeyValuePair<string, string>[] sections)
        {
            var w = new FrameWriter(64);
            w.String(nonce, 64).VarUInt((ulong)sections.Length);
            foreach (KeyValuePair<string, string> kv in sections)
            {
                w.String(kv.Key, 200);
                w.Bool(kv.Value != null);
                if (kv.Value != null)
                    w.Bytes(Encoding.UTF8.GetBytes(kv.Value), 1_000_000);
            }
            return w.ToArray();
        }

        private static KeyValuePair<string, string> Sec(string name, string text) => new KeyValuePair<string, string>(name, text);

        [Test]
        public void SectionNamesAreCheckedAgainstTheAllowListWhenReading()
        {
            Assert.DoesNotThrow(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n1", Sec("wallet", "{}")))));
            foreach (string name in new[] { "evil", "walletx", "Wallet", "WALLET", "a", "x-ray", "inventory2", "card ", "injuries2" })
            {
                var ex = Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n1", Sec(name, "x")))), "a section named '" + name + "' is not one the game writes");
                if (name.Length >= 5)
                    StringAssert.DoesNotContain(name, ex.Message, "the message must not echo the hostile name");
            }
            // malformed names fail even before the allow-list
            foreach (string name in new[] { "", "has space", "with/slash", "caf\u00e9", new string('a', CharacterRules.MaxSectionNameChars + 1), "tab\tx", "a\0b" })
                Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n1", Sec(name, "x")))), "bad name");
            // every name of the game passes
            foreach (string name in SectionPolicy.GameSections)
                Assert.DoesNotThrow(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n1", Sec(name, "x")))), name);
            // a hub with its own list, and one with none
            var own = new SectionPolicy { AllowedNames = new HashSet<string>(StringComparer.Ordinal) { "alpha" } };
            Assert.DoesNotThrow(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n1", Sec("alpha", "x"))), own));
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n1", Sec("wallet", "x"))), own), "the game's own sections are not on this hub's list");
            Assert.DoesNotThrow(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n1", Sec("anything-well-formed", "x"))), SectionPolicy.CreateDefault()), "no allow-list: any well-formed name (Stage 1 behaviour)");
            // the same on every path that reads a section name
            var w = new FrameWriter(64);
            w.String("evil", 64).Bytes(new byte[] { 1 }, 10).I64(1);
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSectionData(new FrameReader(w.ToArray())));
            // and when WRITING: a node that tries to send an unknown section fails loudly at its own end
            var set = new SaveSet { Nonce = "n1" };
            set.Sections["evil"] = "x";
            Assert.Throws<ProtocolException>(() => ModelCodec.WriteSaveSet(new FrameWriter(8), set));
            Assert.Throws<ProtocolException>(() => new RpcSave(new LinkGen(1).Token(), 1, set));
        }

        [Test]
        public void SectionNamesInACharacterRecordAreCheckedToo()
        {
            var g = new LinkGen(3);
            LinkCharacter c = g.Character(true, 0);
            byte[] ok = Written(w => c.Write(w));
            Assert.DoesNotThrow(() => LinkCharacter.Read(new FrameReader(ok)));
            // rewrite the same record with a section name of the wrong kind
            var w2 = new FrameWriter(64);
            w2.String(c.Id, 32).String(c.Pseudonym, 64).String(c.Name, 64).I64(c.Version).I64(c.Epoch).String(c.LastNonce, 64).String(c.LastTransferId, 32);
            w2.Bool(false).Bool(false).Bool(false).VarUInt(1).String("evil", 64).Bytes(new byte[] { 1 }, 10).I64(0);
            Assert.Throws<ProtocolException>(() => LinkCharacter.Read(new FrameReader(w2.ToArray())));
        }

        [Test]
        public void ThePerSectionPerSavePerRecordAndCountCapsAreEnforcedOnReadAndWrite()
        {
            var p = new SectionPolicy { AllowedNames = new HashSet<string>(SectionPolicy.GameSections, StringComparer.Ordinal), MaxSectionBytes = 100, MaxSaveBytes = 150, MaxCharacterBytes = 250, MaxSectionsPerSave = 2, MaxSectionsPerCharacter = 3 };
            string s100 = new string('a', 100);
            Assert.DoesNotThrow(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n", Sec("wallet", s100))), p));
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n", Sec("wallet", s100 + "a"))), p), "one byte over the section cap");
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n", Sec("wallet", s100), Sec("card", new string('b', 51)))), p), "151 bytes in one save");
            Assert.DoesNotThrow(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n", Sec("wallet", s100), Sec("card", new string('b', 50)))), p));
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n", Sec("wallet", "a"), Sec("card", "b"), Sec("vitals", "c"))), p), "three sections in a save of at most two");
            // a deleted section counts for nothing
            Assert.DoesNotThrow(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n", Sec("wallet", s100), Sec("card", null))), p));
            // multi-byte characters count as bytes: 34 x U+20AC (3 bytes each) = 102 bytes
            string euros = new string((char)0x20ac, 34);
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n", Sec("wallet", euros))), p), "102 UTF-8 bytes in 34 characters");
            Assert.DoesNotThrow(() => ModelCodec.ReadSaveSet(new FrameReader(SaveSetBytes("n", Sec("wallet", new string((char)0x20ac, 33)))), p));
            // writing refuses the same
            var big = new SaveSet { Nonce = "n" };
            big.Sections["wallet"] = s100 + "a";
            Assert.Throws<ProtocolException>(() => ModelCodec.WriteSaveSet(new FrameWriter(8), big, p));
            Assert.Throws<ProtocolException>(() => new RpcSave(new LinkGen(1).Token(), 1, big, p));

            // a record: at most 3 sections, at most 250 bytes in all, each at most 100
            var g = new LinkGen(4);
            LinkLease lease = null;
            var four = new List<SectionData>();
            foreach (string n in new[] { "wallet", "card", "vitals", "profile" })
                four.Add(new SectionData { Name = n, Data = "x", Version = 1 });
            Assert.Throws<ProtocolException>(() => new LinkCharacter(g.CharacterId(), "p", "N", 5, 1, "", "", lease, null, null, four, p), "four sections where three are allowed");
            var three = four.GetRange(0, 3);
            Assert.DoesNotThrow(() => new LinkCharacter(g.CharacterId(), "p", "N", 5, 1, "", "", lease, null, null, three, p));
            var heavy = new List<SectionData> { new SectionData { Name = "wallet", Data = s100, Version = 1 }, new SectionData { Name = "card", Data = s100, Version = 1 }, new SectionData { Name = "vitals", Data = new string('c', 51), Version = 1 } };
            Assert.Throws<ProtocolException>(() => new LinkCharacter(g.CharacterId(), "p", "N", 5, 1, "", "", lease, null, null, heavy, p), "251 bytes in a record of at most 250");
            // read side: the budget is checked before the allocation
            byte[] heavyBytes = Written(w =>
            {
                w.String(g.CharacterId(), 32).String("p", 64).String("N", 64).I64(5).I64(1).String("", 64).String("", 32).Bool(false).Bool(false).Bool(false).VarUInt(3);
                foreach (SectionData s in heavy)
                    w.String(s.Name, 64).Bytes(Encoding.UTF8.GetBytes(s.Data), 1000).I64(1);
            });
            Assert.Throws<ProtocolException>(() => LinkCharacter.Read(new FrameReader(heavyBytes), p));
            byte[] fourBytes = Written(w =>
            {
                w.String(g.CharacterId(), 32).String("p", 64).String("N", 64).I64(5).I64(1).String("", 64).String("", 32).Bool(false).Bool(false).Bool(false).VarUInt(4);
                foreach (SectionData s in four)
                    w.String(s.Name, 64).Bytes(Encoding.UTF8.GetBytes(s.Data), 1000).I64(1);
            });
            Assert.Throws<ProtocolException>(() => LinkCharacter.Read(new FrameReader(fourBytes), p), "a section count above the policy");
            // the default caps are the persistence policy's own
            Assert.AreEqual(SectionPolicy.DefaultMaxSectionsPerCharacter, ClusterLimits.MaxSectionsPerRecord, "a record the providers accept is a record the link can carry");
        }

        [Test]
        public void TheRecordBudgetRefusesBeforeTheSectionThatBreaksItIsAllocated()
        {
            if (LinkTestKit.AllocatedBytes() < 0)
                Assert.Ignore("this runtime cannot measure allocation");
            var g = new LinkGen(9);
            string id = g.CharacterId();
            string[] names = { "card", "profile", "progression", "vitals", "inventory", "wallet", "location", "knowledge", "injuries" };
            byte[] Record(int sections)
            {
                var w = new FrameWriter(64);
                w.String(id, 32).String("p", 64).String("N", 64).I64(5).I64(1).String("", 64).String("", 32).Bool(false).Bool(false).Bool(false).VarUInt((ulong)sections);
                var text = new byte[ClusterLimits.MaxSectionBytes];
                for (int i = 0; i < text.Length; i++)
                    text[i] = (byte)'q';
                for (int i = 0; i < sections; i++)
                    w.String(names[i], 64).Bytes(text, ClusterLimits.MaxSectionBytes).I64(1);
                return w.ToArray();
            }
            byte[] hostile = Record(9); // one section more than the record cap allows: 2 MiB + 256 KiB
            long before = LinkTestKit.AllocatedBytes();
            Assert.Throws<ProtocolException>(() => LinkCharacter.Read(new FrameReader(hostile)));
            long cost = LinkTestKit.AllocatedBytes() - before;
            // reading one legal section builds its bytes (256 KiB) and its text (2 bytes a character: 512 KiB); eight of them are the most the budget lets through.
            // The ninth must be refused BEFORE its bytes are allocated, so the whole read costs the eight sections and a little overhead, not nine.
            long eight = 8L * (ClusterLimits.MaxSectionBytes + 2L * ClusterLimits.MaxSectionBytes);
            TestContext.Out.WriteLine("hostile record (one section over the cap) allocated " + cost + " bytes; eight legal sections cost about " + eight);
            Assert.Less(cost, eight + 150 * 1024, "the section over the record cap was allocated before it was refused");
            Assert.Greater(cost, eight - 150 * 1024, "the measurement itself: eight sections were read");
        }

        [Test]
        public void ARecordAtTheDefaultCapsRoundTripsAndOneByteMoreDoesNot()
        {
            var g = new LinkGen(6);
            int per = ClusterLimits.MaxRecordBytes / 8;
            var sections = new List<SectionData>();
            foreach (string n in new[] { "card", "profile", "progression", "vitals", "inventory", "wallet", "location", "knowledge" })
                sections.Add(new SectionData { Name = n, Data = new string('q', per), Version = 2 });
            var c = new LinkCharacter(g.CharacterId(), "p", "N", 5, 1, "", "", null, null, null, sections);
            byte[] bytes = Written(w => c.Write(w));
            LinkDeep.AssertEqual(c, LinkCharacter.Read(new FrameReader(bytes)));
            var nine = new List<SectionData>(sections) { new SectionData { Name = "injuries", Data = "q", Version = 2 } };
            Assert.Throws<ProtocolException>(() => new LinkCharacter(g.CharacterId(), "p", "N", 5, 1, "", "", null, null, null, nine), "one byte over the record cap");
            sections[0] = new SectionData { Name = "card", Data = new string('q', per + 1), Version = 2 };
            Assert.Throws<ProtocolException>(() => new LinkCharacter(g.CharacterId(), "p", "N", 5, 1, "", "", null, null, null, sections), "one byte over the section cap");
        }

        // ------------------------------------------------------------------ time
        [Test]
        public void NoWallClockMomentCrossesAndDurationsAreSaturatedNotWrapped()
        {
            Assert.AreEqual(ClusterLimits.MaxDurationMs, LinkTransfer.Relative(long.MaxValue, 0));
            Assert.AreEqual(-ClusterLimits.MaxDurationMs, LinkTransfer.Relative(long.MinValue, 0));
            Assert.AreEqual(ClusterLimits.MaxDurationMs, LinkTransfer.Relative(long.MaxValue, long.MinValue), "an overflowing difference saturates");
            Assert.AreEqual(-ClusterLimits.MaxDurationMs, LinkTransfer.Relative(long.MinValue, long.MaxValue));
            Assert.AreEqual(1500, LinkTransfer.Relative(11_500, 10_000));
            Assert.AreEqual(-250, LinkTransfer.Relative(9_750, 10_000));
            // a record whose lease expiry is absurd is still shown (saturated), never refused for the hub's own odd data
            var g = new LinkGen(15);
            CharacterRecord rec = g.Record(false, 1);
            rec.Lease.ExpiresMs = long.MaxValue;
            LinkCharacter shown = LinkCharacter.FromRecord(rec, "p", 5, false);
            Assert.AreEqual(ClusterLimits.MaxDurationMs, shown.Lease.RemainingMs);
            rec.Lease.ExpiresMs = long.MinValue;
            Assert.AreEqual(-ClusterLimits.MaxDurationMs, LinkCharacter.FromRecord(rec, "p", 5, false).Lease.RemainingMs);
        }

        [Test]
        public void ARecordKeepsItsRemainingLeaseTimeWhateverTheReadersClockIs()
        {
            var g = new LinkGen(16);
            LinkCharacter c = g.Character(false, 1, true);
            CharacterRecord rec = c.ToRecord(1_000_000);
            byte[] bytes = Written(w => ModelCodec.WriteCharacter(w, rec, c.Pseudonym, 1_000_000, false));
            foreach (long readerBase in new[] { 0L, 1L, 123_456_789L, 4_000_000_000_000L })
            {
                CharacterRecord got = ModelCodec.ReadCharacter(new FrameReader(bytes), readerBase);
                Assert.AreEqual(readerBase + c.Lease.RemainingMs, got.Lease.ExpiresMs);
            }
        }

        // ------------------------------------------------------------------ GOLDEN BYTES
        // These hex strings FREEZE the wire format. If one of them has to change, the wire format changed: bump ClusterProtocol.ProtocolVersion, update the pins below (the version and the digest of these
        // bytes move together, see TheGoldenBytesAndTheProtocolVersionMoveTogether) and regenerate CLUSTER_WIRE.md.
        private static readonly string CharA = new string('a', 32);
        private static readonly string CharB = new string('b', 32);
        private static readonly string CharC = new string('c', 32);

        private static readonly KeyValuePair<string, string>[] GoldenHex =
        {
            new KeyValuePair<string, string>("Heartbeat", "100000000000000007000000000000000500000003000000010000000c00000000"),
            new KeyValuePair<string, string>("Request AllocateRun", "120000000000000009000013880b0000000000000000080770617274792d3105637279707402026131026232"),
            new KeyValuePair<string, string>("Request BeginTransfer (destRole)", "12000000000000000a000007d0062063636363636363636363636363636363636363636363636363636363636363630000000000000009206363636363636363636363636363636363636363636363636363636363636363046369747900000000000000030000000000000004026e31010677616c6c657401027b7d000001"),
            new KeyValuePair<string, string>("Response Save", "91000000000000000903010000000000000000000c0000afc8"),
            new KeyValuePair<string, string>("PrepareRun", "a20772756e3a61626305637279707402026131026232000000040000ea60"),
            new KeyValuePair<string, string>("GatewayEvent Redeemed (runId)", "b100000000000000050303702d312061616161616161616161616161616161616161616161616161616161616161612062626262626262626262626262626262626262626262626262626262626262620772756e3a61626300000000000000000000"),
            new KeyValuePair<string, string>("NodeReport", "11206161616161616161616161616161616161616161616161616161616161616161000000000000000201000000000000000320626262626262626262626262626262626262626262626262626262626262626201000000000000000b010772756e3a61626301010261310000001000000002"),
        };

        /// <summary>The seven golden messages, built from objects.</summary>
        private static ClusterMessage[] GoldenMessages()
        {
            var token = new LinkToken(CharC, "city", 3);
            var set = new SaveSet { Nonce = "n1" };
            set.Sections["wallet"] = "{}";
            return new ClusterMessage[]
            {
                new LinkHeartbeat(7, 5, new LinkLoad(3, 1, 12, 0)),
                new LinkRequest(9, 5000, 8, new RpcAllocateRun("party-1", "crypt", new[] { "a1", "b2" })),
                new LinkRequest(10, 2000, 9, new RpcBeginTransfer(token, 4, set, "", "", LinkRole.City)),
                LinkResponse.Executed(9, RpcOp.Save, DbStatus.Ok, new RpcSaveResult(12, 45000)),
                new LinkPrepareRun("run:abc", "crypt", new[] { "a1", "b2" }, 4, 60000),
                new LinkGatewayEvent(5, LinkGatewayKind.Redeemed, "p-1", CharA, CharB, "run:abc", 0, "", false),
                new LinkNodeReport(CharA, 2, new[] { new LinkSessionInfo(3, CharB, LinkSessionState.Active, 11) }, new[] { new LinkRunInfo("run:abc", RunState.Open, new[] { "a1" }) }, new LinkCapacity(16, 2)),
            };
        }

        /// <summary>The same bytes built WITHOUT the production writer (only the independent helpers of the test kit): the layout as the wire document states it.</summary>
        private static byte[][] GoldenIndependent()
        {
            byte[] u64(ulong v) => LinkTestKit.U64(v);
            byte[] u32(uint v) => LinkTestKit.U32(v);
            byte[] str(string s) => LinkTestKit.Str(s);
            byte[] one(byte b) => new[] { b };
            byte[] members(params string[] m)
            {
                var o = new List<byte>();
                LinkTestKit.VarUInt(o, (ulong)m.Length);
                foreach (string x in m)
                    o.AddRange(str(x));
                return o.ToArray();
            }
            return new[]
            {
                LinkTestKit.Msg(LinkOpcode.Heartbeat, u64(7), u64(5), u32(3), u32(1), u32(12), u32(0)),
                LinkTestKit.Msg(LinkOpcode.Request, u64(9), u32(5000), one(11), str(""), u64(8), str("party-1"), str("crypt"), members("a1", "b2")),
                LinkTestKit.Msg(LinkOpcode.Request, u64(10), u32(2000), one(6), str(CharC), u64(9),
                    str(CharC), str("city"), u64(3), u64(4), str("n1"), one(1), str("wallet"), one(1), str("{}"), str(""), str(""), one(1)),
                LinkTestKit.Msg(LinkOpcode.Response, u64(9), one(3), one(1), one(0), one(0), u64(12), u32(45000)),
                LinkTestKit.Msg(LinkOpcode.PrepareRun, str("run:abc"), str("crypt"), members("a1", "b2"), u32(4), u32(60000)),
                LinkTestKit.Msg(LinkOpcode.GatewayEvent, u64(5), one(3), str("p-1"), str(CharA), str(CharB), str("run:abc"), u64(0), str(""), one(0)),
                LinkTestKit.Msg(LinkOpcode.NodeReport, str(CharA), u64(2), one(1), u64(3), str(CharB), one(1), u64(11), one(1), str("run:abc"), one(1), members("a1"), u32(16), u32(2)),
            };
        }

        [Test]
        public void TheGoldenMessagesEncodeToTheFrozenBytesAndDecodeBack()
        {
            ClusterMessage[] messages = GoldenMessages();
            byte[][] independent = GoldenIndependent();
            Assert.AreEqual(messages.Length, independent.Length);
            for (int i = 0; i < messages.Length; i++)
                TestContext.Out.WriteLine("GOLDEN " + GoldenHex[i].Key + " = " + Hexof(LinkCodec.Encode(messages[i])));
            for (int i = 0; i < messages.Length; i++)
            {
                byte[] actual = LinkCodec.Encode(messages[i]);
                string name = GoldenHex[i].Key;
                Assert.AreEqual(Hexof(independent[i]), Hexof(actual), name + ": the encoder disagrees with the layout built independently of it");
                Assert.AreEqual(GoldenHex[i].Value, Hexof(actual), name + ": THE WIRE FORMAT CHANGED. Bump ClusterProtocol.ProtocolVersion, update the golden bytes and the pins, regenerate CLUSTER_WIRE.md");
                LinkDirection d = LinkOpcodes.Get(messages[i].Opcode).Direction;
                ClusterMessage back = LinkCodec.Decode(LinkTestKit.FromHex(GoldenHex[i].Value), d);
                LinkDeep.AssertEqual(messages[i], back, name);
            }
        }

        // PINS: the protocol version and the SHA-256 of the golden bytes (and of the layout text) move together. Changing the golden bytes changes the digest: this test then fails until
        // ClusterProtocol.ProtocolVersion is bumped, the constant below follows it and the digests are updated.
        private const ushort PinnedProtocolVersion = 3;
        private const string PinnedGoldenDigest = "46d96b7f549e9c5d63771c15b91e4fd5242badb2173d5628fa5c93212124b3dd";
        private const string PinnedSchemaDigest = "756fc23327ec3fd9591db50cdbde1d308c457a50299ac467af106cd234c6e9bd";

        private static string Sha256Hex(string text)
        {
            using (SHA256 sha = SHA256.Create())
                return Hexof(sha.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }

        /// <summary>One text of the whole layout (records, messages, bodies, results), in a fixed order.</summary>
        internal static string SchemaText()
        {
            var sb = new StringBuilder();
            var names = new List<string>(LinkSchema.Records.Keys);
            names.Sort(StringComparer.Ordinal);
            foreach (string n in names)
                sb.Append("record ").Append(n).Append(' ').Append(LinkSchema.Records[n]).Append('\n');
            foreach (LinkOpcodeInfo r in LinkOpcodes.Rows)
                sb.Append("message ").Append(r.Name).Append(' ').Append(LinkSchema.Message(r.Opcode) ?? "-").Append('\n');
            foreach (RpcOpInfo r in RpcOps.Rows)
            {
                sb.Append("body ").Append(r.Name).Append(' ').Append(LinkSchema.RequestBody(r.Op) ?? "-").Append('\n');
                sb.Append("result ").Append(r.Name).Append(" ok ").Append(LinkSchema.Result(r.Op, true) ?? "-").Append('\n');
                sb.Append("result ").Append(r.Name).Append(" failed ").Append(LinkSchema.Result(r.Op, false) ?? "-").Append('\n');
            }
            return sb.ToString();
        }

        [Test]
        public void TheGoldenBytesAndTheProtocolVersionMoveTogether()
        {
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in GoldenHex)
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
            Assert.AreEqual(PinnedProtocolVersion, ClusterProtocol.ProtocolVersion, "the version and the pin must change in the same commit");
            Assert.AreEqual(PinnedGoldenDigest, Sha256Hex(sb.ToString()), "the golden bytes changed without a protocol version bump and a new pin");
            Assert.AreEqual(PinnedSchemaDigest, Sha256Hex(SchemaText()), "the layout of a message changed without a protocol version bump and a new pin");
        }

        // ------------------------------------------------------------------ build id
        [Test]
        public void TheBuildIdIsResolvedFromTheEnvironmentThenTheAssemblyThenTheProtocolVersion()
        {
            Assert.AreEqual("rel-2024.11", BuildId.Resolve("rel-2024.11", "9.9.9"));
            Assert.AreEqual("9.9.9", BuildId.Resolve(null, "9.9.9"));
            Assert.AreEqual("9.9.9", BuildId.Resolve("", "9.9.9"));
            Assert.AreEqual("9.9.9", BuildId.Resolve("   ", "9.9.9"));
            Assert.AreEqual("p" + ClusterProtocol.ProtocolVersion, BuildId.Resolve(null, null), "the fallback names the protocol version");
            foreach (string sdk in new[] { "1.0.0", "1.0.0.0", "0.0.0", "0.0.0.0", "", " 1.0.0 ", null })
                Assert.AreEqual("p" + ClusterProtocol.ProtocolVersion, BuildId.Resolve(null, sdk), "'" + sdk + "' says nothing");
            Assert.AreEqual(BuildId.FallbackId, "p" + ClusterProtocol.ProtocolVersion, "the fallback text tracks the version");
        }

        [Test]
        public void TheBuildIdIsSanitisedAndCutToItsMaximum()
        {
            Assert.AreEqual("a_b_c", BuildId.Sanitize("a b/c"));
            Assert.AreEqual("a.b_c+d:e-f", BuildId.Sanitize("a.b_c+d:e-f"));
            Assert.AreEqual("", BuildId.Sanitize(null));
            Assert.AreEqual("", BuildId.Sanitize(""));
            Assert.AreEqual("", BuildId.Sanitize(" \t "));
            Assert.AreEqual("x", BuildId.Sanitize("  x  "));
            string longText = new string('x', 500);
            Assert.AreEqual(64, BuildId.Sanitize(longText).Length);
            Assert.AreEqual(ClusterLimits.MaxBuildIdChars, BuildId.Sanitize(longText).Length);
            Assert.AreEqual(64, BuildId.Resolve(longText, null).Length);
            string s = BuildId.Sanitize("caf\u00e9\u202e\n;|`$(x)");
            Assert.IsTrue(Validate.Text(s, 1, 64), "never any control, bidirectional or non-ASCII character");
            for (int i = 0; i < s.Length; i++)
                Assert.IsTrue(s[i] < 128, "ASCII only");
            // every character that could break a log line, a path or a shell is replaced
            foreach (char c in "\r\n\t\0\"'`$;|&<>\\ /(){}[]*?!#%^~=,@")
                Assert.AreEqual('_', BuildId.Sanitize("a" + c + "x")[1], "character " + (int)c + " must not survive");
        }

        [Test]
        public void TheBuildIdOfThisProcessIsNeverEmptyAndFitsTheHandshake()
        {
            string old = Environment.GetEnvironmentVariable(BuildId.EnvironmentVariable);
            try
            {
                Environment.SetEnvironmentVariable(BuildId.EnvironmentVariable, null);
                BuildId.Reset();
                string a = BuildId.Current;
                Assert.IsNotEmpty(a);
                Assert.LessOrEqual(a.Length, ClusterProtocol.MaxBuildIdChars);
                Assert.AreSame(a, BuildId.Current, "cached");
                Environment.SetEnvironmentVariable(BuildId.EnvironmentVariable, "release-42");
                Assert.AreEqual(a, BuildId.Current, "the cached value stays until Reset");
                BuildId.Reset();
                Assert.AreEqual("release-42", BuildId.Current);
                Environment.SetEnvironmentVariable(BuildId.EnvironmentVariable, new string('z', 300));
                BuildId.Reset();
                Assert.AreEqual(64, BuildId.Current.Length);
            }
            finally
            {
                Environment.SetEnvironmentVariable(BuildId.EnvironmentVariable, old);
                BuildId.Reset();
            }
        }

        [Test]
        public void TheBuildIdIsSafeFromManyThreads()
        {
            BuildId.Reset();
            var seen = new HashSet<string>();
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                var th = new Thread(() =>
                {
                    for (int i = 0; i < 2000; i++)
                    {
                        string v = BuildId.Current;
                        lock (seen)
                            seen.Add(v);
                        if (i % 500 == 0 && Thread.CurrentThread.ManagedThreadId % 2 == 0)
                            BuildId.Reset();
                    }
                }) { IsBackground = true };
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000));
            Assert.AreEqual(1, seen.Count, "the same process always reads the same build id");
        }

        // ------------------------------------------------------------------ text helpers
        [Test]
        public void LinkTextAcceptsExactlyTheCharactersTheValidatorAccepts()
        {
            for (int c = 0; c < 65536; c++)
            {
                string one = ((char)c).ToString();
                Assert.AreEqual(Validate.Text(one, 1, 1), LinkText.IsPlain((char)c), "U+" + c.ToString("X4"));
            }
            var r = new Random(3);
            for (int i = 0; i < 2000; i++)
            {
                var sb = new StringBuilder();
                for (int k = r.Next(0, 80); k > 0; k--)
                    sb.Append((char)r.Next(0, 0x3000));
                string clean = LinkText.Sanitize(sb.ToString(), 40);
                Assert.LessOrEqual(clean.Length, 40);
                Assert.IsTrue(Validate.Text(clean, 0, 40), "a sanitised text is always acceptable to the constructors");
            }
            Assert.AreEqual("", LinkText.Sanitize(null, 10));
            Assert.AreEqual("", LinkText.Sanitize("abc", 0));
            Assert.AreEqual("ab", LinkText.Sanitize("abcdef", 2));
            Assert.AreEqual("a?b", LinkText.Sanitize("a\nb", 10));
        }
    }
}
#endif
