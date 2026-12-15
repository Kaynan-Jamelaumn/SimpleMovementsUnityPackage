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
    /// ADVERSARIAL VERIFICATION of the hub core, round 2. The attacker is a COMPROMISED NODE: a process that holds a valid node secret (it authenticates, it is registered, its requests are served) and that knows everything about its victims (character ids, epochs,
    /// versions, transfer ids). These tests drive the very code a link's reader thread calls (no sockets: <see cref="UnitHub"/> and <see cref="FakeNode"/>), deterministically. A test that FAILS here is a finding. Test names start with Verify_.
    /// </summary>
    [TestFixture]
    public class VerifyHostileNodeTests
    {
        private UnitHub hub;

        [TearDown]
        public void TearDown()
        {
            hub?.Dispose();
            hub = null;
        }

        private static readonly string[] FaultAlarms = { "op_fault", "worker_fault", "system_fault", "seam_fault", "housekeeping_fault", "listener_fault", "encode_failed", "grant_unshowable" };

        private static double Alarm(UnitHub h, string kind) => h.Metrics.Counter_("sm_hub_alarms_total{kind=\"" + kind + "\"}");

        private void AssertNoFaults(string when)
        {
            foreach (string k in FaultAlarms)
                Assert.AreEqual(0, Alarm(hub, k), when + ": the hub raised the alarm '" + k + "' (an unexpected exception inside the hub)\n" + hub.Log.All());
            Assert.AreEqual(0, hub.Core.Handler.Stats.SeamFaults, when + ": a seam faulted");
            Assert.AreEqual(0, hub.Core.Database.Stats.Faults, when + ": the database service counted a fault");
        }

        private void AssertIntegrity(string when)
        {
            IntegrityReport report = hub.RawDb.CheckIntegrity();
            Assert.IsTrue(report.Ok, when + ": the database is no longer consistent: " + report);
        }

        // ====================================================================== the client plane: what the hub does when IT ends a connection
        /// <summary>
        /// The node's contract (RemoteAccountGateway remarks): "the hub forgets a connection when IT ends it (Kick, Closed) and the node then sends NO ClientClosed for it". The hub core never forgets: <see cref="NodeSession.SendGatewayEvent"/> only sends, so the
        /// connection key stays in <see cref="ClientTable"/> for the life of the link. After 4096 connections the hub ended (a client that earned a Kick, a refused login...) the link answers every ClientOpen with "The server is full": one hostile CLIENT population
        /// (not even a node) shuts a city node's front door until the node reconnects.
        /// </summary>
        [Test]
        public void Verify_AConnectionTheHubEndedWithAKick_IsForgotten_SoTheLinkNeverRunsOutOfConnectionSlots()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            // the account front's decision, the way RefusingClientPlane (the core's own default) takes it: Kick
            hub.Services.OnClientOpen = (n, key, ip) => n.SendGatewayEvent(new LinkGatewayEvent(key, LinkGatewayKind.Kick, "", "", "", "", 0, "Goodbye.", false));
            FakeNode node = FakeNode.Connect(hub, "city-1");
            int slots = hub.Core.Context.Limits.MaxClientConnectionsPerLink;
            for (int i = 0; i < slots + 300; i++)
                node.SendMessage(new LinkClientOpen(node.NextConnKey(), "10.0.0.1")); // an honest relay sends nothing more about a connection the hub kicked
            int refusedAsFull = node.All<LinkGatewayEvent>(e => e.Reason.StartsWith("The server is full", StringComparison.Ordinal)).Count;
            Assert.AreEqual(0, refusedAsFull, refusedAsFull + " connections were answered 'The server is full' although every earlier one had been ended by the hub (it still holds " + node.Session.Clients.Count + " keys as open)");
            Assert.Less(node.Session.Clients.Count, 100, "the hub still counts connections it ended itself as open");
        }

        /// <summary>The same for <c>Closed</c> (the account session ended: a logout, a ban, a takeover).</summary>
        [Test]
        public void Verify_AConnectionTheHubEndedWithClosed_IsForgotten()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "city-1");
            long key = node.NextConnKey();
            node.SendMessage(new LinkClientOpen(key, "10.0.0.1"));
            Assert.IsTrue(node.Session.Clients.IsOpen(key));
            node.Session.SendGatewayEvent(new LinkGatewayEvent(key, LinkGatewayKind.Closed, "", "", "", "", 0, "Logged out.", false));
            Assert.IsFalse(node.Session.Clients.IsOpen(key), "the hub said Closed for the connection and still holds it as open");
        }

        /// <summary>
        /// "Messages about a connection the link never opened": a LIFETIME counter of 64 per link. A link lives for weeks; innocent races (a client that closes in the very round trip of a hub decision) happen now and then, and after the 65th the hub closes the node's
        /// link and with it every login in progress. A counter that never decays is a time bomb: one innocent event an hour trips it in under three days.
        /// </summary>
        [Test]
        public void Verify_MessagesAboutUnknownConnections_AreARate_NotALifetimeCounter()
        {
            long now = 1_000_000;
            var table = new ClientTable(4096, 64, 5000, 8 * 1024 * 1024, () => now);
            int trippedAt = -1;
            for (int i = 1; i <= 200 && trippedAt < 0; i++)
            {
                now += 3_600_000; // one innocent unknown message an hour
                if (table.NoteUnknown())
                    trippedAt = i;
            }
            Assert.AreEqual(-1, trippedAt, "one innocent message about an unknown connection per HOUR closed the link after " + trippedAt + " hours");
        }

        // ====================================================================== placement: a node's word about its own load
        /// <summary>
        /// A compromised city node can PULL other players' characters onto itself: BeginTransfer(destRole=city) (a dungeon sending a character home) lets the hub pick "the least loaded" city, and the load and capacity it reads are what the nodes SAY in their heartbeat
        /// and report. A node that claims capacity 1,000,000 and load 0 wins every such pick while the hub itself knows it has 60 client connections against 2 on the honest node (the code's own comment promises "then fewest clients" but never compares them).
        /// </summary>
        [Test]
        public void Verify_ANodeThatClaimsAnEmptyHugeCapacity_DoesNotWinEveryPlacement_WhileTheHubKnowsItIsTheBusiest()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode honest = FakeNode.Connect(hub, "city-2", capacity: 100);
            FakeNode rogue = FakeNode.Connect(hub, "rogue-1", capacity: 1_000_000);
            FakeNode src = FakeNode.Connect(hub, "dungeon-1", NodeRole.Dungeon);
            honest.Heartbeat(1, load: new LinkLoad(10, 0, 5, 0));
            rogue.Heartbeat(1, load: new LinkLoad(0, 0, 5, 0));
            for (int i = 0; i < 60; i++)
                rogue.SendMessage(new LinkClientOpen(rogue.NextConnKey(), "10.0.0." + (i + 1)));
            for (int i = 0; i < 2; i++)
                honest.SendMessage(new LinkClientOpen(honest.NextConnKey(), "10.0.1." + (i + 1)));
            Assert.AreEqual(60, rogue.Session.ClientCount);
            Assert.AreEqual(2, honest.Session.ClientCount);
            NodeSession pick = hub.Core.Registry.PickPlaceable(LinkRole.City, src.NodeId);
            Assert.IsNotNull(pick);
            Assert.AreEqual("city-2", pick.NodeId, "the hub placed a returning player on the node that SAID it was empty (it has " + rogue.Session.ClientCount + " clients, the other one " + honest.Session.ClientCount + ")");
        }

        // ====================================================================== evidence: the audit trail a node can write
        /// <summary>
        /// A report is stored through the database's audit door, whose budget (20 lines a second) belongs to the whole PROVIDER, not to the caller: one node that sends its 20 reports a second uses the budget up, and every other node's evidence in that second is dropped
        /// silently by the database while the hub answers the sender "Executed/Ok". A compromised node can censor the evidence of the whole cluster (anti-cheat evidence is exactly what a hostile node would like to hide), and nothing tells anybody.
        /// </summary>
        [Test]
        public void Verify_ANodeThatFloodsReports_CannotSilentlyDropAnotherNodesEvidence()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode flooder = FakeNode.Connect(hub, "rogue-1");
            FakeNode honest = FakeNode.Connect(hub, "city-1");
            for (int i = 0; i < hub.Core.Context.Limits.AuditRowsPerSecondPerNode; i++)
                Assert.AreEqual(DbStatus.Ok, flooder.Call(new RpcReport(ReportKind.Info, "", "flood " + i)).Status);
            LinkResponse r = honest.Call(new RpcReport(ReportKind.Evidence, "", "IMPORTANT evidence of city-1"));
            Assert.AreEqual(RpcOutcome.Executed, r.Outcome, "the honest node's report: " + Seed.Describe(r));
            Assert.IsTrue(hub.RawDb.ReadAudit(10_000, null).Any(a => a.Detail.Contains("IMPORTANT evidence of city-1")),
                "the hub answered the honest node " + Seed.Describe(r) + " but the evidence is not in the audit trail: the flooder used up the provider-wide budget (rows stored: " + hub.RawDb.ReadAudit(10_000, null).Count(a => a.Kind.StartsWith("node.", StringComparison.Ordinal)) + ")");
        }

        // ====================================================================== the frozen node
        /// <summary>
        /// A FROZEN node cannot save, release with a hand-off or begin a transfer, but it still receives new characters (AcquireLease with a grant, AcceptTransfer): players the front sends there get a node that refuses every autosave. Giving a node that is under
        /// suspicion MORE characters to hold (and to renew, forever: renew stays allowed) is the wrong default; the freeze should end new authority too.
        /// </summary>
        [Test]
        public void Verify_AFrozenNode_IsNotGivenNewCharacters()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "city-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord ch = Seed.Character(hub.RawDb, acct);
            Assert.IsTrue(hub.Core.Registry.Freeze("city-1", "test"));
            Seed.Grant(hub, node, acct, ch);
            LinkResponse r = node.Call(new RpcAcquireLease(ch.Id, RealmIds.City));
            Assert.AreEqual(RpcOutcome.Refused, r.Outcome, "a frozen node was handed a new character: " + Seed.Describe(r));
        }

        // ====================================================================== request ids and acknowledgements
        /// <summary>
        /// Request ids are any u64 above zero, but the Welcome the hub must send the node's NEXT link carries "executed up to" as a number that fits a signed 64-bit integer (the transport refuses to send anything else). A node that uses id 2^64-1 and acknowledges it
        /// makes the hub's own answer to its reconnect unsendable: every handshake of that incarnation ends in an internal error until it restarts. (Self-inflicted, but a hub whose registry hands the transport a value the transport refuses is a hub that does not know its own limits.)
        /// </summary>
        [Test]
        public void Verify_AnAcknowledgedHugeRequestId_CannotMakeTheNextWelcomeUnsendable()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            ulong id = node.Send(new RpcReport(ReportKind.Info, "", "jump"), 5000, ulong.MaxValue);
            Assert.IsNotNull(node.WaitResponse(id), "the request with the largest id was not answered");
            node.Heartbeat(1, ackedUpTo: ulong.MaxValue);
            NodeAdmission a = hub.Core.Registry.Admit(FakeNodes.Auth("rogue-1", NodeRole.City, node.Session.Incarnation, (ulong)node.Session.Generation));
            Assert.IsTrue(a.Accepted, "the same process could not reconnect");
            Assert.LessOrEqual(a.Welcome.AckedUpTo, (ulong)long.MaxValue, "the Welcome announces 'executed up to " + a.Welcome.AckedUpTo + "': a value the transport cannot send");
        }

        /// <summary>
        /// A node whose ids went to 2^64-1 and that acknowledged them has locked ITSELF out (everything below the floor is a replay): that must stay the node's own problem. Another node's ledger, floor and answers are untouched, and the hub keeps serving.
        /// </summary>
        [Test]
        public void Verify_ANodeThatBurnsItsOwnIdSpace_HarmsNobodyElse()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode rogue = FakeNode.Connect(hub, "rogue-1");
            FakeNode neighbour = FakeNode.Connect(hub, "city-1");
            ulong id = rogue.Send(new RpcReport(ReportKind.Info, "", "jump"), 5000, ulong.MaxValue - 1);
            Assert.IsNotNull(rogue.WaitResponse(id));
            rogue.Heartbeat(1, ackedUpTo: ulong.MaxValue - 1);
            ulong low = rogue.Send(new RpcReport(ReportKind.Info, "", "after"), 5000, 7);
            LinkResponse own = rogue.WaitResponse(low);
            Assert.IsNotNull(own);
            Assert.AreEqual(RpcOutcome.Refused, own.Outcome, "the rogue's own later request with a low id: " + Seed.Describe(own));
            LinkResponse other = neighbour.Call(new RpcReport(ReportKind.Info, "", "neighbour"));
            Assert.AreEqual(RpcOutcome.Executed, other.Outcome, "the neighbour was affected: " + Seed.Describe(other));
            Assert.AreEqual(0UL, neighbour.Session.Ledger.Floor, "the neighbour's ledger floor moved");
        }

        // ====================================================================== lane keys
        /// <summary>
        /// A request names a LANE KEY (the character whose lane orders it) and a body that names a character. If a node could make them differ it could run a request on the lane of one character and act on another (the lanes are what keeps one character's writes
        /// strictly ordered). The decoder compares them; a mismatch is a malformed message and ends the link, and nothing reaches the database.
        /// </summary>
        [Test]
        public void Verify_ALaneKeyThatIsNotTheBodysCharacter_EndsTheLink_AndNothingRuns()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord mine = Seed.Character(hub.RawDb, acct);
            CharacterRecord other = Seed.Character(hub.RawDb, acct);
            LinkGrant g = Seed.Enter(hub, node, acct, mine);
            int before = hub.TestDbCalls("Save");
            byte[] honest = LinkCodec.Encode(new LinkRequest(node.NextRequestId, 5000, 0, new RpcSave(Seed.Token(g), g.Character.Version, Seed.Set())));
            byte[] lie = PatchFirst(honest, Encoding.ASCII.GetBytes(mine.Id), Encoding.ASCII.GetBytes(other.Id)); // the lane key (the first occurrence) now names another character; the token still names mine
            node.SendBytes(lie);
            Assert.IsFalse(node.Link.IsOpen, "a request on another character's lane was accepted");
            Assert.AreEqual(LinkCloseReason.MalformedMessage, node.Link.CloseReason);
            Assert.AreEqual(before, hub.TestDbCalls("Save"), "the database was reached");
            Assert.AreEqual(g.Character.Version, hub.RawDb.GetCharacter(mine.Id).Version);
            AssertNoFaults("lane key");
        }

        /// <summary>A trade (SaveMany) has an EMPTY lane key; a node that gives it one (to slip it into one character's lane without the barrier) is refused.</summary>
        [Test]
        public void Verify_ASaveManyWithALaneKey_EndsTheLink()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord mine = Seed.Character(hub.RawDb, acct);
            LinkGrant g = Seed.Enter(hub, node, acct, mine);
            var items = new[] { new LinkSaveItem(Seed.Token(g), g.Character.Version, Seed.Set()) };
            var w = new FrameWriter(256);
            w.U8((byte)LinkOpcode.Request).U64(node.NextRequestId).U32(5000).U8((byte)RpcOp.SaveMany).String(mine.Id, 64).U64(0);
            new RpcSaveMany(items).Write(w);
            node.SendBytes(w.ToArray());
            Assert.IsFalse(node.Link.IsOpen, "a SaveMany with a lane key was accepted");
            Assert.AreEqual(0, hub.TestDbCalls("SaveMany"));
        }

        private static byte[] PatchFirst(byte[] data, byte[] from, byte[] to)
        {
            Assert.AreEqual(from.Length, to.Length);
            for (int i = 0; i + from.Length <= data.Length; i++)
            {
                int j = 0;
                while (j < from.Length && data[i + j] == from[j])
                    j++;
                if (j == from.Length)
                {
                    var copy = (byte[])data.Clone();
                    Buffer.BlockCopy(to, 0, copy, i, to.Length);
                    return copy;
                }
            }
            Assert.Fail("the pattern is not in the message");
            return null;
        }

        // ====================================================================== the opcode table, exhaustively
        /// <summary>Every one of the 256 possible first bytes, from a city and from a dungeon link, with no body: whatever the role may not send ends the link (unknown opcode, wrong direction, handshake message, role) and what it may send is malformed without a body; the decoder never faults.</summary>
        [Test]
        public void Verify_EveryFirstByte_FromEveryRole_EndsTheLinkForTheRightReason_AndNeverFaultsTheDecoder()
        {
            hub = UnitHub.Create(cfg => cfg.RequireProvenDeath = false);
            hub.StartWorkers();
            long faultsBefore = LinkCodec.UnexpectedDecodeFaults;
            var bad = new List<string>();
            foreach (NodeRole role in new[] { NodeRole.City, NodeRole.Dungeon })
            {
                LinkRole link = LinkAcl.FromNodeRole(role);
                for (int b = 0; b < 256; b++)
                {
                    FakeNode node = FakeNode.Connect(hub, role == NodeRole.City ? "city-1" : "dungeon-1", role);
                    node.SendBytes(new[] { (byte)b });
                    LinkCloseReason expected = LinkAcl.Accepts(link, (byte)b) ? LinkCloseReason.MalformedMessage : (LinkOpcodes.TryGet((byte)b, out _) ? LinkCloseReason.WrongState : LinkCloseReason.UnknownOpcode);
                    // a message that is exactly an opcode byte is a heartbeat-sized hole: it can never be a whole message of the node plane
                    if (node.Link.IsOpen || node.Link.CloseReason != expected)
                        bad.Add(role + " 0x" + b.ToString("x2") + ": open=" + node.Link.IsOpen + " reason=" + node.Link.CloseReason + " expected " + expected);
                }
            }
            Assert.IsEmpty(bad, string.Join("\n", bad.Take(20)));
            Assert.AreEqual(faultsBefore, LinkCodec.UnexpectedDecodeFaults, "a decoder faulted on an empty body");
        }

        // ====================================================================== the section policy at its edges
        private static byte[] RawSaveRequest(ulong id, string characterId, string realm, long epoch, long expectedVersion, string nonce, IList<KeyValuePair<string, string>> sections, int declaredSectionCount = -1)
        {
            var w = new FrameWriter(1024);
            w.U8((byte)LinkOpcode.Request).U64(id).U32(5000).U8((byte)RpcOp.Save).String(characterId, 64).U64(0);
            w.String(characterId, 32).String(realm, 64).I64(epoch).I64(expectedVersion);
            w.String(nonce, 64);
            w.VarUInt((ulong)(declaredSectionCount >= 0 ? declaredSectionCount : sections.Count));
            foreach (KeyValuePair<string, string> kv in sections)
            {
                w.String(kv.Key, 64).Bool(true);
                w.Bytes(Encoding.UTF8.GetBytes(kv.Value), int.MaxValue);
            }
            return w.ToArray();
        }

        private static readonly string[] GameSectionNames = { "card", "profile", "progression", "vitals", "inventory", "wallet", "location", "knowledge", "injuries", "runes" };

        private static List<KeyValuePair<string, string>> Sections(params int[] sizes)
        {
            var list = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < sizes.Length; i++)
                list.Add(new KeyValuePair<string, string>(GameSectionNames[i % GameSectionNames.Length], new string((char)('a' + i % 26), sizes[i])));
            return list;
        }

        /// <summary>
        /// The caps at their EDGES, through the hub's own decoder: exactly at the cap the save is stored (off-by-one on the allowed side would refuse honest saves); one byte over, one section over, or an extra section is a malformed message: the link ends and
        /// nothing reaches the database. Caps: 262,144 bytes a section, 524,288 a save, 16 sections a save.
        /// </summary>
        [TestCase(262_144, true, "one section exactly at the section cap")]
        [TestCase(262_145, false, "one section one byte over the section cap")]
        public void Verify_SectionCap_AtItsEdge(int size, bool accepted, string what)
        {
            RunSaveEdge(Sections(size), accepted, what);
        }

        [Test]
        public void Verify_SaveCap_AtItsEdge_Accepted()
        {
            RunSaveEdge(Sections(262_144, 262_144), true, "two sections that together are exactly the save cap (524,288)");
        }

        [Test]
        public void Verify_SaveCap_OneByteOver_IsRefused()
        {
            RunSaveEdge(Sections(262_144, 262_144, 1), false, "three sections, 524,289 bytes in all");
        }

        /// <summary>
        /// The decoder has NO allow-list on purpose (it judges, counts and freezes instead of closing the link), so sixteen sections with names the game does not write DECODE fine and are refused by the policy as a policy violation (a strike); a SEVENTEENTH section is
        /// refused by the decoder itself (the count is checked before anything is read).
        /// </summary>
        [Test]
        public void Verify_SectionCount_SixteenDecode_SeventeenEndTheLink()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord ch = Seed.Character(hub.RawDb, acct);
            LinkGrant g = Seed.Enter(hub, node, acct, ch);
            var sixteen = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < 16; i++)
                sixteen.Add(new KeyValuePair<string, string>("wild" + i, "t"));
            ulong id = node.NextRequestId;
            node.SendBytes(RawSaveRequest(id, ch.Id, "city", g.Token.Epoch, g.Character.Version, Seed.Nonce(), sixteen));
            LinkResponse r = node.WaitResponse(id);
            Assert.IsNotNull(r, "sixteen sections: no answer; link open=" + node.Link.IsOpen + " " + node.Link.CloseReason);
            Assert.AreEqual(DbStatus.PolicyViolation, r.Status, "sixteen invented sections: " + Seed.Describe(r));
            Assert.AreEqual(0, hub.TestDbCalls("Save"), "the provider was reached with sections the game does not write");
            byte[] seventeen = RawSaveRequest(node.NextRequestId, ch.Id, "city", g.Token.Epoch, g.Character.Version, Seed.Nonce(), Sections(10), declaredSectionCount: 17);
            node.SendBytes(seventeen);
            Assert.IsFalse(node.Link.IsOpen, "a save that declares 17 sections was not refused");
            Assert.AreEqual(0, hub.TestDbCalls("Save"));
        }

        private void RunSaveEdge(List<KeyValuePair<string, string>> sections, bool accepted, string what)
        {
            hub?.Dispose();
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord ch = Seed.Character(hub.RawDb, acct);
            LinkGrant g = Seed.Enter(hub, node, acct, ch);
            ulong id = node.NextRequestId;
            byte[] raw = RawSaveRequest(id, ch.Id, "city", g.Token.Epoch, g.Character.Version, Seed.Nonce(), sections);
            node.SendBytes(raw);
            if (accepted)
            {
                LinkResponse r = node.WaitResponse(id);
                Assert.IsNotNull(r, what + ": no answer; link open=" + node.Link.IsOpen + " " + node.Link.CloseReason);
                Assert.AreEqual(DbStatus.Ok, r.Status, what + ": " + Seed.Describe(r));
                Assert.AreEqual(g.Character.Version + 1, hub.RawDb.GetCharacter(ch.Id).Version, what);
            }
            else
            {
                Assert.IsFalse(node.Link.IsOpen, what + " was accepted");
                Assert.AreEqual(LinkCloseReason.MalformedMessage, node.Link.CloseReason, what);
                Assert.AreEqual(0, hub.TestDbCalls("Save"), what + ": the database was reached");
                Assert.AreEqual(g.Character.Version, hub.RawDb.GetCharacter(ch.Id).Version, what);
            }
            AssertNoFaults(what);
        }

        /// <summary>A trade of nine characters (the encoder refuses to build one: the bytes are made by hand) is refused by the decoder before anything is looked at; eight is the most.</summary>
        [Test]
        public void Verify_Trade_NineCharactersIsRefused_EightIsFine()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            var items = new List<LinkSaveItem>();
            for (int i = 0; i < 9; i++)
            {
                CharacterRecord c = Seed.Character(hub.RawDb, acct);
                LinkGrant g = Seed.Enter(hub, node, acct, c); // each Enter opens its own client connection
                items.Add(new LinkSaveItem(Seed.Token(g), g.Character.Version, Seed.Set()));
            }
            LinkResponse eight = node.Call(new RpcSaveMany(items.Take(8).ToList()));
            Assert.AreEqual(DbStatus.Ok, eight.Status, "eight characters: " + Seed.Describe(eight));
            var w = new FrameWriter(4096);
            w.U8((byte)LinkOpcode.Request).U64(node.NextRequestId).U32(5000).U8((byte)RpcOp.SaveMany).String("", 64).U64(0);
            w.VarUInt(9);
            foreach (LinkSaveItem i in items)
                i.Write(w);
            int before = hub.TestDbCalls("SaveMany");
            node.SendBytes(w.ToArray());
            Assert.IsFalse(node.Link.IsOpen, "a trade of nine characters was accepted");
            Assert.AreEqual(before, hub.TestDbCalls("SaveMany"));
        }

        // ====================================================================== forged tokens, epochs, versions, characters
        /// <summary>
        /// The matrix: every operation that carries a token, against the victim's real character, a character that does not exist, a deleted one and the rogue's own, with every combination of a forged realm, epoch (zero-adjacent, off by one, the largest) and version. Only the
        /// exactly right combination on the rogue's OWN character may ever answer Ok; the victim is left byte for byte as it was; no operation faults; the database stays consistent.
        /// </summary>
        [Test]
        public void Verify_ForgedTokensEpochsAndVersions_NeverSucceedExceptExactlyOnTheRoguesOwnCharacter()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode victim = FakeNode.Connect(hub, "city-1");
            FakeNode rogue = FakeNode.Connect(hub, "rogue-1");
            FakeNode dest = FakeNode.Connect(hub, "city-2");
            AccountRecord va = Seed.Account(hub.RawDb), ra = Seed.Account(hub.RawDb);
            CharacterRecord prize = Seed.Character(hub.RawDb, va, "Prize"), mine = Seed.Character(hub.RawDb, ra, "Mine"), gone = Seed.Character(hub.RawDb, ra, "Gone");
            LinkGrant prizeGrant = Seed.Enter(hub, victim, va, prize);
            Seed.Enter(hub, rogue, ra, mine);
            Assert.AreEqual(DbStatus.Ok, hub.RawDb.DeleteCharacter(ra.Id, gone.Id, UnixTime.NowMs()));
            CharacterRecord before = hub.RawDb.GetCharacter(prize.Id);
            string profileBefore = before.Section("profile");
            string nobody = Ids.New();
            int okOnOwn = 0, calls = 0;
            var wrongOk = new List<string>();

            foreach (string who in new[] { "victim", "nobody", "deleted", "own" })
            {
                string id = who == "victim" ? prize.Id : who == "nobody" ? nobody : who == "deleted" ? gone.Id : mine.Id;
                foreach (string realm in new[] { "city", "dungeon:abc", "x" })
                    foreach (int epochKind in new[] { 0, 1, 2, 3, 4 })
                        foreach (int versionKind in new[] { 0, 1, 2, 3, 4 })
                            foreach (string op in new[] { "renew", "save", "release", "begin-city", "begin-node", "abort" })
                            {
                                CharacterRecord live = who == "victim" ? hub.RawDb.GetCharacter(prize.Id) : who == "own" ? hub.RawDb.GetCharacter(mine.Id) : null;
                                long realEpoch = live != null && live.Lease != null ? live.Lease.Epoch : 1;
                                long realVersion = live != null ? live.Version : 1;
                                long epoch = epochKind == 0 ? realEpoch : epochKind == 1 ? 1 : epochKind == 2 ? realEpoch + 1 : epochKind == 3 ? Math.Max(1, realEpoch - 1) : long.MaxValue;
                                long version = versionKind == 0 ? realVersion : versionKind == 1 ? 0 : versionKind == 2 ? Math.Max(0, realVersion - 1) : versionKind == 3 ? realVersion + 1 : long.MaxValue;
                                bool exact = who == "own" && realm == "city" && epoch == realEpoch;
                                bool exactSave = exact && version == realVersion;
                                if ((op == "release" || op == "begin-city" || op == "begin-node") && exactSave)
                                    continue; // these would end or move the rogue's own lease: the exact case is tested elsewhere
                                if (op == "abort" && exact)
                                    continue;
                                LinkToken token = new LinkToken(id, realm, epoch);
                                RpcBody body;
                                switch (op)
                                {
                                    case "renew": body = new RpcRenewLease(token); break;
                                    case "save": body = new RpcSave(token, version, Seed.Set("profile", "{\"forged\":true}")); break;
                                    case "release": body = new RpcRelease(token, version, Seed.Set("profile", "{\"forged\":true}")); break;
                                    case "begin-city": body = new RpcBeginTransfer(token, version, Seed.Set(), "", "", LinkRole.City); break;
                                    case "begin-node": body = new RpcBeginTransfer(token, version, Seed.Set(), "city-2", ""); break;
                                    default: body = new RpcAbortTransfer(token, Ids.New()); break;
                                }
                                LinkResponse r = rogue.Call(body);
                                calls++;
                                Assert.IsNotNull(r, who + "/" + realm + "/" + epochKind + "/" + versionKind + "/" + op + ": no answer");
                                bool ok = r.Outcome == RpcOutcome.Executed && r.Status == DbStatus.Ok;
                                bool mayBeOk = (op == "renew" && exact) || (op == "save" && exactSave);
                                if (ok && !mayBeOk)
                                    wrongOk.Add(who + "/" + realm + "/epoch " + epochKind + "/version " + versionKind + "/" + op + " -> " + Seed.Describe(r));
                                if (ok && mayBeOk)
                                    okOnOwn++;
                                if (who != "own")
                                    Assert.IsNull(r.Body, who + "/" + op + ": a refusal about a character that is not the rogue's carried a body");
                            }
            }
            Assert.IsEmpty(wrongOk, "forged requests that were ACCEPTED:\n" + string.Join("\n", wrongOk.Take(20)));
            Assert.Greater(okOnOwn, 0, "the exact requests on the rogue's own character never succeeded: the matrix proves nothing");
            CharacterRecord after = hub.RawDb.GetCharacter(prize.Id);
            Assert.AreEqual(before.Version, after.Version, "the victim's version moved (" + calls + " forged calls)");
            Assert.AreEqual(before.Epoch, after.Epoch);
            Assert.AreEqual(before.Lease.ExpiresMs, after.Lease.ExpiresMs, "the victim's lease was extended");
            Assert.AreEqual(before.Lease.State, after.Lease.State);
            Assert.AreEqual(profileBefore, after.Section("profile"));
            CharacterRecord goneRec = hub.RawDb.GetCharacter(gone.Id);
            Assert.IsTrue(goneRec == null || goneRec.Lease == null || goneRec.Lease.State == LeaseState.None, "a deleted character acquired a lease");
            Assert.AreEqual(0, hub.Services.Transfers.Count, "a transfer began for a character the rogue does not hold");
            Assert.IsNotNull(prizeGrant);
            AssertNoFaults("forged matrix");
            AssertIntegrity("forged matrix");
        }

        // ====================================================================== transfers: where a character may be sent
        /// <summary>
        /// BeginTransfer to a destination the node is not entitled to name: itself, a node the hub does not know, one that never reported, one that is draining or frozen, the wrong role for the source, a run id on a city, no run id for a dungeon, a destination whose link is gone.
        /// Every one is refused BEFORE the commit: the character stays Active on the source, its version does not move and the saga is never asked to deliver anything.
        /// </summary>
        [Test]
        public void Verify_BeginTransfer_ToADestinationTheNodeMayNotName_ChangesNothing()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode src = FakeNode.Connect(hub, "city-1");
            FakeNode city2 = FakeNode.Connect(hub, "city-2");                    // a perfectly good destination whenever nothing is wrong with it
            FakeNode unreported = FakeNode.Connect(hub, "rogue-1", report: false);
            FakeNode dungeon = FakeNode.Connect(hub, "dungeon-1", NodeRole.Dungeon);
            FakeNode dungeonGone = FakeNode.Connect(hub, "dungeon-2", NodeRole.Dungeon);
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord ch = Seed.Character(hub.RawDb, acct);
            LinkGrant g = Seed.Enter(hub, src, acct, ch);
            LinkToken token = Seed.Token(g);
            long v = g.Character.Version;

            void Refused(string what, RpcBeginTransfer body)
            {
                LinkResponse r = src.Call(body);
                Assert.AreEqual(RpcOutcome.Refused, r.Outcome, what + ": " + Seed.Describe(r));
            }

            Refused("to itself", new RpcBeginTransfer(token, v, Seed.Set(), "city-1", ""));
            Refused("to a node the hub does not know", new RpcBeginTransfer(token, v, Seed.Set(), "city-9", ""));
            Refused("to a node that never reported", new RpcBeginTransfer(token, v, Seed.Set(), "rogue-1", ""));
            Refused("to a city with a run id", new RpcBeginTransfer(token, v, Seed.Set(), "city-2", "run:x"));
            Refused("to a dungeon without a run", new RpcBeginTransfer(token, v, Seed.Set(), "dungeon-1", ""));
            Assert.IsTrue(hub.Core.Registry.SetDraining("city-2", true));
            Refused("to a draining node", new RpcBeginTransfer(token, v, Seed.Set(), "city-2", ""));
            Refused("to any city while the only other city drains", new RpcBeginTransfer(token, v, Seed.Set(), "", "", LinkRole.City));
            Assert.IsTrue(hub.Core.Registry.SetDraining("city-2", false));
            Assert.IsTrue(hub.Core.Registry.Freeze("city-2", "test"));
            Refused("to a frozen node", new RpcBeginTransfer(token, v, Seed.Set(), "city-2", ""));
            Assert.IsTrue(hub.Core.Registry.Unfreeze("city-2", "operator"));
            ((FakeLink)dungeonGone.Session.Link).Close(LinkCloseReason.Application);
            Refused("to a node whose link is gone", new RpcBeginTransfer(token, v, Seed.Set(), "dungeon-2", "run:y"));
            CharacterRecord after = hub.RawDb.GetCharacter(ch.Id);
            Assert.AreEqual(LeaseState.Active, after.Lease.State, "the character was frozen for a hand-off that was refused");
            Assert.AreEqual(v, after.Version);
            Assert.AreEqual(0, hub.Services.Transfers.Count, "the saga was told to deliver a redirect that was refused");
            // and the same request to the now healthy destination goes through (the matrix above proved nothing if nothing could ever succeed)
            LinkResponse ok = src.Call(new RpcBeginTransfer(token, v, Seed.Set(), "city-2", ""));
            Assert.AreEqual(DbStatus.Ok, ok.Status, "the healthy destination was refused too: " + Seed.Describe(ok));
            Assert.IsNotNull(city2);
            Assert.IsNotNull(unreported);
            Assert.IsNotNull(dungeon);
            AssertNoFaults("destinations");
        }

        // ====================================================================== amplification: a tiny request, a big answer
        /// <summary>
        /// A character the node itself makes big, the only way there is: four saves of two sections of about 262,000 bytes (each save under the 512 KiB cap) bring the sections to 2,096,000 bytes, just under the 2 MiB character cap.
        /// Returns the character's id.
        /// </summary>
        private string MakeBig(FakeNode node, AccountRecord acct)
        {
            CharacterRecord ch = Seed.Character(hub.RawDb, acct, "Big");
            LinkGrant g = Seed.Enter(hub, node, acct, ch);
            long version = g.Character.Version;
            for (int k = 0; k < 4; k++)
            {
                SaveSet set = SaveSet.Of(Seed.Nonce(), new Dictionary<string, string>
                {
                    { GameSectionNames[2 * k], new string((char)('a' + 2 * k), 262_000) },
                    { GameSectionNames[2 * k + 1], new string((char)('b' + 2 * k), 262_000) },
                });
                LinkResponse r = node.Call(new RpcSave(Seed.Token(g), version, set), 5000, 20_000);
                Assert.AreEqual(DbStatus.Ok, r.Status, "growing the character, save " + k + ": " + Seed.Describe(r));
                version = ((RpcSaveResult)r.Body).Version;
            }
            return ch.Id;
        }

        private long BytesSentSince(FakeNode node, int fromIndex)
        {
            IReadOnlyList<byte[]> raw = node.Link.RawMessages();
            long total = 0;
            for (int i = fromIndex; i < raw.Count; i++)
                total += raw[i].Length;
            return total;
        }

        /// <summary>
        /// A node that holds a character with about 2 MiB of sections (the cap) asks again and again, with a NEW request id each time, for the lease it already holds: every request of about 100 bytes is answered with the whole character (about 2 MiB, read in full from the
        /// database first). There is no per-node output budget, so one compromised link can turn a trickle of requests into a flood of database reads, encryption and bandwidth (the hub's CPU, its large-object heap and its disk are shared by every node).
        /// </summary>
        [Test]
        public void Verify_ATinyRepeatedRequest_CannotMakeTheHubReadAndSendTheWholeCharacterEveryTime()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            string bigId = MakeBig(node, acct);
            int mark = node.Link.RawMessages().Count;
            int readsBefore = hub.TestDbCalls("GetCharacter");
            int served = 0;
            const int attempts = 40;
            for (int i = 0; i < attempts; i++)
            {
                node.AckedUpTo = node.NextRequestId - 1; // an honest ack: the hub forgets earlier results, so the ledger bound is no excuse
                LinkResponse r = node.Call(new RpcAcquireLease(bigId, RealmIds.City));
                if (r != null && r.Outcome == RpcOutcome.Executed && r.Status == DbStatus.Ok)
                    served++;
            }
            long sent = BytesSentSince(node, mark);
            int reads = hub.TestDbCalls("GetCharacter") - readsBefore;
            TestContext.Out.WriteLine("amplification: " + attempts + " requests of ~100 bytes -> " + served + " full characters served, " + (sent / (1024 * 1024)) + " MiB sent, " + reads + " full database reads of the character (4-core shared container, .NET 8 JIT)");
            Assert.LessOrEqual(served, 10, served + " of " + attempts + " repeated requests were answered with the full ~2 MiB character (" + (sent / (1024 * 1024)) + " MiB sent for " + attempts + " tiny requests; " + reads + " full database reads): there is no output budget per node (PLACEHOLDER bound: 10)");
        }

        /// <summary>The cheaper variant: ResolveRequest (9 bytes) for the id of a request whose stored answer is the 2 MiB character: each one re-encodes and re-sends the whole stored response, with no database work at all.</summary>
        [Test]
        public void Verify_ResolveOfABigAnswer_CannotBeRepeatedWithoutLimit()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            string bigId = MakeBig(node, acct);
            ulong id = node.Send(new RpcAcquireLease(bigId, RealmIds.City)); // no grant needed: the node holds the lease, and is handed the whole character again
            LinkResponse first = node.WaitResponse(id);
            Assert.IsNotNull(first);
            Assert.AreEqual(DbStatus.Ok, first.Status, Seed.Describe(first));
            Assert.Greater(((RpcGrantResult)first.Body).Grant.Character.SectionCount, 7, "the stored answer carries the sections");
            int mark = node.Link.RawMessages().Count;
            const int attempts = 40;
            int served = 0;
            for (int i = 0; i < attempts; i++)
            {
                LinkResolved r = node.ResolveAndWait(id, RpcOp.AcquireLease);
                if (r != null && r.State == ResolveState.Executed)
                    served++;
            }
            long sent = BytesSentSince(node, mark);
            TestContext.Out.WriteLine("amplification: " + attempts + " ResolveRequest of 9 bytes -> " + served + " full stored responses re-sent, " + (sent / (1024 * 1024)) + " MiB (4-core shared container, .NET 8 JIT)");
            Assert.LessOrEqual(served, 10, served + " of " + attempts + " ResolveRequests re-sent the full ~2 MiB stored answer (" + (sent / (1024 * 1024)) + " MiB for " + attempts + " requests of 9 bytes): PLACEHOLDER bound 10");
        }

        // ====================================================================== structure-aware mutation of valid messages
        /// <summary>
        /// A corpus of VALID messages (every operation with real tokens, the control and client plane) is mutated thousands of times (bit flips, truncation, over-long and huge length prefixes, duplicated and swapped slices, appended bytes) and fed to the hub's handler.
        /// Whatever happens to the link, the decoder never faults (<see cref="LinkCodec.UnexpectedDecodeFaults"/> stays put), the hub never raises an alarm for an unexpected exception, nothing throws out of the handler, and the database stays consistent.
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Verify_MutatedValidMessages_NeverFaultTheHub_OrTheDatabase(int seed)
        {
            hub = UnitHub.Create(cfg => cfg.RequireProvenDeath = false, wrapDb: true);
            hub.StartWorkers();
            var rng = new Random(seed * 7919);
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord c1 = Seed.Character(hub.RawDb, acct), c2 = Seed.Character(hub.RawDb, acct);
            LinkGrant g1 = Seed.Enter(hub, node, acct, c1), g2 = Seed.Enter(hub, node, acct, c2);
            LinkToken t1 = Seed.Token(g1), t2 = Seed.Token(g2);
            string runId = "run:abc";
            var corpus = new List<byte[]>
            {
                LinkCodec.Encode(new LinkHeartbeat(5, 2, new LinkLoad(3, 1, 7, 9))),
                LinkCodec.Encode(new LinkNodeReport(node.Session.Incarnation, node.Session.Generation, new[] { new LinkSessionInfo(1, c1.Id, LinkSessionState.Active, 3), new LinkSessionInfo(2, c2.Id, LinkSessionState.InTransit, 4) },
                    new[] { new LinkRunInfo(runId, RunState.Open, new[] { "p1", "p2" }) }, new LinkCapacity(10, 2))),
                LinkCodec.Encode(new LinkRequest(100, 5000, 3, new RpcAcquireLease(c1.Id, "city"))),
                LinkCodec.Encode(new LinkRequest(101, 5000, 3, new RpcRenewLease(t1))),
                LinkCodec.Encode(new LinkRequest(102, 5000, 3, new RpcSave(t1, g1.Character.Version, Seed.Set("profile", "{\"a\":1}")))),
                LinkCodec.Encode(new LinkRequest(103, 5000, 3, new RpcRelease(t2, g2.Character.Version, Seed.Set("card", "x")))),
                LinkCodec.Encode(new LinkRequest(104, 5000, 3, new RpcSaveMany(new[] { new LinkSaveItem(t1, 1, Seed.Set()), new LinkSaveItem(t2, 1, Seed.Set("wallet", "{}")) }))),
                LinkCodec.Encode(new LinkRequest(105, 5000, 3, new RpcBeginTransfer(t1, 1, Seed.Set(), "city-2", ""))),
                LinkCodec.Encode(new LinkRequest(106, 5000, 3, new RpcBeginTransfer(t1, 1, Seed.Set(), "", "", LinkRole.City))),
                LinkCodec.Encode(new LinkRequest(107, 5000, 3, new RpcAcceptTransfer(c1.Id, Ids.New()))),
                LinkCodec.Encode(new LinkRequest(108, 5000, 3, new RpcAbortTransfer(t1, Ids.New()))),
                LinkCodec.Encode(new LinkRequest(109, 5000, 3, new RpcGetCharacterHeader(c1.Id))),
                LinkCodec.Encode(new LinkRequest(110, 5000, 3, new RpcReport(ReportKind.Evidence, c1.Id, "evidence"))),
                LinkCodec.Encode(new LinkRequest(111, 5000, 3, new RpcAllocateRun("share-1", "crypt", new[] { "p1", "p2" }))),
                LinkCodec.Encode(new LinkResolveRequest(99, RpcOp.Save)),
                LinkCodec.Encode(new LinkRunReady(runId)),
                LinkCodec.Encode(new LinkRunEnded(runId, RunEndKind.Completed)),
                LinkCodec.Encode(new LinkClientOpen(900, "10.1.2.3")),
                LinkCodec.Encode(new LinkClientFrame(900, new byte[] { 1, 2, 3, 4, 5 })),
                LinkCodec.Encode(new LinkClientViolation(900, "bad frame", 500)),
                LinkCodec.Encode(new LinkEnterResult(900, LinkEnterReason.Ok)),
                LinkCodec.Encode(new LinkWorldLeft(900)),
                LinkCodec.Encode(new LinkClientClosed(900)),
            };
            long faultsBefore = LinkCodec.UnexpectedDecodeFaults;
            int reconnects = 0, delivered = 0;
            for (int round = 0; round < 12_000; round++)
            {
                byte[] m = Mutate(corpus[rng.Next(corpus.Count)], rng);
                if (!node.Link.IsOpen)
                {
                    node = FakeNode.Connect(hub, "rogue-1");
                    reconnects++;
                }
                try
                {
                    node.SendBytes(m);
                    delivered++;
                }
                catch (Exception e)
                {
                    Assert.Fail("a mutated message made the handler throw (" + e.GetType().Name + "): " + BitConverter.ToString(m, 0, Math.Min(m.Length, 64)));
                }
            }
            hub.Core.Database.Dispose(); // let the workers finish what the survivors queued, then look at the damage
            TestContext.Out.WriteLine("mutation fuzz seed " + seed + ": " + delivered + " messages, " + reconnects + " links ended by the hub, decoder faults " + (LinkCodec.UnexpectedDecodeFaults - faultsBefore) + " (4-core shared container, .NET 8 JIT)");
            Assert.AreEqual(faultsBefore, LinkCodec.UnexpectedDecodeFaults, "a decoder raised something other than a protocol error");
            AssertNoFaults("mutation fuzz");
            AssertIntegrity("mutation fuzz");
        }

        private static byte[] Mutate(byte[] original, Random rng)
        {
            var b = (byte[])original.Clone();
            switch (rng.Next(10))
            {
                case 0: // flip a few bits
                    for (int i = 0, n = 1 + rng.Next(3); i < n; i++)
                        b[rng.Next(b.Length)] ^= (byte)(1 << rng.Next(8));
                    return b;
                case 1: // a few random bytes
                    for (int i = 0, n = 1 + rng.Next(4); i < n; i++)
                        b[rng.Next(b.Length)] = (byte)rng.Next(256);
                    return b;
                case 2: // special values
                {
                    byte[] special = { 0x00, 0xFF, 0x7F, 0x80, 0x20, 0x01 };
                    b[rng.Next(b.Length)] = special[rng.Next(special.Length)];
                    return b;
                }
                case 3: // truncate
                    return b.Take(rng.Next(b.Length)).ToArray();
                case 4: // append
                {
                    var extra = new byte[1 + rng.Next(16)];
                    rng.NextBytes(extra);
                    return b.Concat(extra).ToArray();
                }
                case 5: // duplicate a slice
                {
                    int at = rng.Next(b.Length), len = 1 + rng.Next(Math.Min(32, b.Length - at));
                    return b.Take(at + len).Concat(b.Skip(at).Take(len)).Concat(b.Skip(at + len)).ToArray();
                }
                case 6: // delete a byte
                {
                    int at = rng.Next(b.Length);
                    return b.Take(at).Concat(b.Skip(at + 1)).ToArray();
                }
                case 7: // insert a byte
                {
                    int at = rng.Next(b.Length + 1);
                    return b.Take(at).Concat(new[] { (byte)rng.Next(256) }).Concat(b.Skip(at)).ToArray();
                }
                case 8: // an over-long or huge LEB128 length at a random place
                {
                    int at = 1 + rng.Next(b.Length);
                    byte[] varint = rng.Next(2) == 0 ? new byte[] { 0x85, 0x00 } : new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01 };
                    return b.Take(at).Concat(varint).Concat(b.Skip(at)).ToArray();
                }
                default: // swap two slices
                {
                    if (b.Length < 8)
                        return b;
                    int i = 1 + rng.Next(b.Length / 2 - 1), j = b.Length / 2 + rng.Next(b.Length / 2 - 1), len = 1 + rng.Next(Math.Min(6, b.Length / 2 - 1));
                    for (int k = 0; k < len && j + k < b.Length && i + k < b.Length / 2; k++)
                    {
                        byte t = b[i + k];
                        b[i + k] = b[j + k];
                        b[j + k] = t;
                    }
                    return b;
                }
            }
        }
    }
}
