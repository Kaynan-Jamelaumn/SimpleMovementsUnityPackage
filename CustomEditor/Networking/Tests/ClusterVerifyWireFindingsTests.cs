#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the node link (Link + Transport codecs): one test per defect found. Every test in this file asserts the behaviour a professional backend needs; a test that FAILS today
    /// names a defect (the comment on each test says what is wrong, which file and what to change). Nothing here weakens a production check. The tests are named Verify_*.
    /// </summary>
    public class ClusterVerifyWireFindingsTests
    {
        private const string Hex = "0123456789abcdef";

        private static string Hex32(int seed)
        {
            var r = new Random(seed);
            var sb = new StringBuilder(32);
            for (int i = 0; i < 32; i++)
                sb.Append(Hex[r.Next(16)]);
            return sb.ToString();
        }

        private static HostRef Node(string id = "city-1", long generation = 3, string realm = "city") => new HostRef(id, generation, realm);

        /// <summary>A valid granted character whose sections total about <paramref name="sectionChars"/> characters.</summary>
        private static LinkCharacter Character(int sectionChars, int seed = 1)
        {
            var sections = new List<SectionData>();
            if (sectionChars > 0)
                sections.Add(new SectionData { Name = "inventory", Data = new string('x', sectionChars), Version = 1 });
            var lease = new LinkLease(Node(), 5, LeaseState.Active, 40_000);
            return new LinkCharacter(Hex32(seed), "pseud-" + seed, "Hero", 7, 5, "", "", lease, null, null, sections);
        }

        private static LinkGrant Grant(int sectionChars) => new LinkGrant(Character(sectionChars), "");

        private static LinkMessageSender Sender() => new LinkMessageSender(LinkLimits.DefaultMaxMessageBytes, 64L * 1024 * 1024, 100_000);

        /// <summary>What a hub does with a message: encode it and queue it at the traffic class the message says it has (the Link folder documents the class as "the priority class of the message").</summary>
        private static EnqueueResult SendAtItsOwnClass(ClusterMessage m, out int bytes)
        {
            byte[] wire = LinkCodec.Encode(m);
            bytes = wire.Length;
            return Sender().Enqueue(wire, (LinkPriority)(int)m.TrafficClass);
        }

        // ================================================================================================ the class/record contract between Link and Transport
        /// <summary>
        /// DEFECT. Link/LinkOpcode.cs classes Response as Control, and Transport/LinkMessages.cs refuses any Control message that does not fit ONE secure record (8191 bytes). An AcquireLease / AcceptTransfer /
        /// AbortTransfer answer carries the whole character (up to 2 MiB of sections): at its own class it can never be queued, so no character with more than ~8 KB of data can ever be granted to a node.
        /// Fix: the class of a Response (and Resolved) must depend on what it carries (Accept for a grant, Control only when it is small), or Control must not be required to be single-record for these.
        /// </summary>
        [Test]
        public void Verify_AGrantResponseCanBeQueuedAtItsOwnTrafficClass()
        {
            var m = LinkResponse.Executed(9, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(Grant(20_000)));
            EnqueueResult r = SendAtItsOwnClass(m, out int bytes);
            Assert.AreEqual(EnqueueResult.Queued, r, "a " + bytes + " byte grant at traffic class " + m.TrafficClass + " is refused by the sender (single-record limit " + LinkLimits.SingleCapacity + ")");
        }

        /// <summary>DEFECT (same cause): a Resolved(Executed) that repeats a grant is Control too.</summary>
        [Test]
        public void Verify_AResolvedGrantCanBeQueuedAtItsOwnTrafficClass()
        {
            LinkResponse stored = LinkResponse.Executed(9, RpcOp.AcceptTransfer, DbStatus.Ok, new RpcGrantResult(Grant(20_000)));
            var m = new LinkResolved(9, ResolveState.Executed, stored);
            EnqueueResult r = SendAtItsOwnClass(m, out int bytes);
            Assert.AreEqual(EnqueueResult.Queued, r, "a " + bytes + " byte Resolved at traffic class " + m.TrafficClass + " is refused by the sender");
        }

        /// <summary>
        /// DEFECT. NodeReport is Control, but a report of 200 sessions is 10,000+ bytes (the limit is 4096 sessions, 488,246 bytes): the node cannot send the reconcile report that follows every Welcome as soon as it has
        /// ~160 players, and the hub then never learns which sessions the node holds. Fix: class the report Accept or Save (it is chunked), or cap the report so it fits one record.
        /// </summary>
        [Test]
        public void Verify_ANodeReportWithManySessionsCanBeQueuedAtItsOwnTrafficClass()
        {
            var sessions = new List<LinkSessionInfo>();
            for (int i = 1; i <= 200; i++)
                sessions.Add(new LinkSessionInfo(i, Hex32(1000 + i), LinkSessionState.Active, 3));
            var m = new LinkNodeReport(Hex32(5), 2, sessions, new List<LinkRunInfo>(), new LinkCapacity(200, 4));
            EnqueueResult r = SendAtItsOwnClass(m, out int bytes);
            Assert.AreEqual(EnqueueResult.Queued, r, "a " + bytes + " byte NodeReport at traffic class " + m.TrafficClass + " is refused by the sender");
        }

        /// <summary>
        /// Property form of the same contract: for EVERY message the codecs can produce at its maximal legal size, the class the message declares must be one the sender can queue it at. Reports all offenders.
        /// </summary>
        [Test]
        public void Verify_NoMessageDeclaresAClassThatCannotCarryItsOwnLegalSize()
        {
            var offenders = new List<string>();
            // the largest legal size of each message that can exceed one record, built by the cheapest means
            var big = new Dictionary<string, ClusterMessage>
            {
                ["Response(AcquireLease, 20 KB grant)"] = LinkResponse.Executed(9, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(Grant(20_000))),
                ["Response(GetCharacterHeader)"] = LinkResponse.Executed(9, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(Character(0))),
                ["Policy(1024 bans)"] = new LinkPolicy(1, false, false, Bans(1024)),
            };
            foreach (KeyValuePair<string, ClusterMessage> kv in big)
            {
                int n = LinkCodec.Encode(kv.Value).Length;
                if (n > LinkLimits.SingleCapacity && kv.Value.TrafficClass == LinkTrafficClass.Control)
                    offenders.Add(kv.Key + " = " + n + " bytes but class Control");
            }
            Assert.IsEmpty(offenders, string.Join("; ", offenders));
        }

        private static List<string> Bans(int n)
        {
            var l = new List<string>();
            for (int i = 0; i < n; i++)
                l.Add("pseudonym-" + i.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) + "-xxxxxxxxxxxxxxxxxxxxxxxxxxxx");
            return l;
        }

        // ================================================================================================ ACL: fail-open default
        /// <summary>
        /// DEFECT. LinkCodec.DecodeFromNode(data, role) skips the whole ACL when role == LinkRole.None (LinkCodec.TryDecode: <c>fromRole != LinkRole.None &amp;&amp; ...</c>). A hub that has not (yet) learned the link's role, or passes a
        /// default value, therefore accepts AllocateRun, AcquireLease, RunEnded, WorldLeft... from any node. An access-control check must fail CLOSED: "no role" must be refused (every other bad role value is, because
        /// IsSingleRole is false). Fix: in DecodeFromNode throw for a role that is not one of the three single roles, and let TryDecode treat None as "no ACL" only through the public direction-only entry points.
        /// </summary>
        [Test]
        public void Verify_DecodeFromNodeRefusesARoleOfNone()
        {
            var body = new RpcAllocateRun("party-1", "crypt", new[] { "p1" });
            byte[] bytes = LinkCodec.Encode(new LinkRequest(1, 5000, 0, body));
            Assert.Throws<ProtocolException>(() => LinkCodec.DecodeFromNode(bytes, LinkRole.None), "a node with NO role was allowed to send a city-only operation");
        }

        /// <summary>The same hole for every opcode: with role None the opcode ACL (city-only WorldLeft, dungeon-only RunEnded) is not applied at all.</summary>
        [Test]
        public void Verify_NoOpcodeIsDecodedForARoleOfNone()
        {
            var accepted = new List<string>();
            var messages = new ClusterMessage[]
            {
                new LinkWorldLeft(1), new LinkRunEnded("run:a", RunEndKind.Completed), new LinkRunReady("run:a"),
                new LinkRequest(2, 100, 0, new RpcAcquireLease(Hex32(1), "city")),
            };
            foreach (ClusterMessage m in messages)
                if (LinkCodec.TryDecode(LinkCodec.Encode(m), 0, LinkCodec.Encode(m).Length, LinkDirection.NodeToHub, LinkRole.None, null, out _, out _))
                    accepted.Add(m.Opcode.ToString());
            Assert.IsEmpty(accepted, "decoded with role None: " + string.Join(",", accepted));
        }

        // ================================================================================================ stored data that the link refuses to show
        /// <summary>
        /// DEFECT. LinkCharacter.FromRecord applies the game's CURRENT section allow-list to what is STORED. A character that holds a section the game no longer writes (renamed or dropped in a later build: the database
        /// outlives builds) cannot be described to a node: ProtocolException on every AcquireLease/GetCharacterHeader-with-sections, so the player can never log in again and nothing in the protocol can repair it.
        /// The allow-list protects writes (node to hub); on the way out the hub must show what it stores (or drop and alarm on the unknown section), never lock the character out.
        /// </summary>
        [Test]
        public void Verify_AStoredSectionThatLeftTheAllowListDoesNotLockTheCharacterOut()
        {
            var rec = new CharacterRecord
            {
                Id = Hex32(7), AccountId = "acct", Name = "Hero", NameKey = "hero", Version = 4, Epoch = 2, LastNonce = Hex32(8),
                Lease = new LeaseInfo { Host = Node(), Epoch = 2, State = LeaseState.Active, ExpiresMs = 10_000 },
            };
            rec.Sections["inventory"] = new SectionData { Name = "inventory", Data = "{}", Version = 3 };
            rec.Sections["quest_v1"] = new SectionData { Name = "quest_v1", Data = "{}", Version = 2 }; // written by an earlier build
            Assert.DoesNotThrow(() => LinkGrant.FromLeaseGrant(new LeaseGrant { Token = new LeaseToken(rec.Id, Node(), 2), Record = rec }, "pseud", 1_000), "a stored legacy section makes the grant impossible");
        }

        /// <summary>The same lock-out when the policy is TIGHTENED between builds: a stored section above the new per-section cap cannot be shown.</summary>
        [Test]
        public void Verify_AStoredSectionAboveATightenedCapDoesNotLockTheCharacterOut()
        {
            var rec = new CharacterRecord
            {
                Id = Hex32(9), AccountId = "acct", Name = "Hero", NameKey = "hero", Version = 4, Epoch = 2,
                Lease = new LeaseInfo { Host = Node(), Epoch = 2, State = LeaseState.Active, ExpiresMs = 10_000 },
            };
            rec.Sections["inventory"] = new SectionData { Name = "inventory", Data = new string('y', 3000), Version = 3 };
            SectionPolicy tightened = SectionPolicy.ForGame();
            tightened.MaxSectionBytes = 1000;
            Assert.DoesNotThrow(() => LinkGrant.FromLeaseGrant(new LeaseGrant { Token = new LeaseToken(rec.Id, Node(), 2), Record = rec }, "pseud", 1_000, tightened));
        }

        // ================================================================================================ canonical encoding
        /// <summary>
        /// DEFECT (low). FrameReader.VarUInt accepts over-long LEB128 (0x84 0x00 is 4): one message has many byte spellings, so a byte-level dedupe, signature or "same message" comparison is unsound and the golden bytes
        /// do not pin the wire. Fix: refuse a varint whose last byte is 0 (when it has more than one byte). It lives in Security/Codec.cs (shared with the account protocol).
        /// </summary>
        [Test]
        public void Verify_AnOverlongLengthPrefixIsRefused()
        {
            byte[] canonical = LinkCodec.Encode(new LinkRunReady("run:a"));
            // opcode | length 5 | "run:a"  ->  opcode | 0x85 0x00 | "run:a"
            var overlong = new List<byte> { canonical[0], 0x85, 0x00 };
            for (int i = 2; i < canonical.Length; i++)
                overlong.Add(canonical[i]);
            Assert.IsFalse(LinkCodec.TryDecode(overlong.ToArray(), LinkDirection.NodeToHub, out _, out _), "two spellings of one message are both accepted");
        }

        // ================================================================================================ messages whose fields do not belong to their kind
        /// <summary>
        /// DEFECT (low, hub to node). LinkGatewayEvent documents GrantId as "the hub's id of the grant behind an EnterWorld (0 otherwise)" and checks RunId against the kind, but accepts a Kick that carries a grant id, a
        /// Closed that carries a transfer id and a character, or an Authenticated with a grant: a node that dispatches on "grantId != 0" or "transferId != empty" instead of on the kind would act on a Kick.
        /// </summary>
        [Test]
        public void Verify_GatewayEventFieldsBelongToTheirKind()
        {
            Assert.Throws<ProtocolException>(() => new LinkGatewayEvent(1, LinkGatewayKind.Kick, "", "", "", "", 77, "bye", false), "a Kick with a grant id");
            Assert.Throws<ProtocolException>(() => new LinkGatewayEvent(1, LinkGatewayKind.Closed, "", Hex32(1), Hex32(2), "", 0, "", false), "a Closed with a character and a transfer");
        }

        // ================================================================================================ capacity is the hub's (spec O8)
        /// <summary>
        /// DESIGN. CLUSTER_SPEC O8: "Anything a node must not choose stays hub-side: destination host, generation, ticket TTL, secret, hash, RUN CAPACITY". RpcAllocateRun nevertheless carries <c>maxPlayers</c> (up to 64) chosen by
        /// the node and the hub reserves capacity "at allocation": a compromised city node can reserve 64 slots per run and exhaust every dungeon host. The capacity of a run must come from the preset catalog (the hub's), so
        /// the field should be removed from the request (the hub already sends its own maxPlayers in PrepareRun).
        /// </summary>
        [Test]
        public void Verify_AllocateRunDoesNotLetTheNodeChooseTheRunsCapacity()
        {
            Assert.IsNull(typeof(RpcAllocateRun).GetProperty("MaxPlayers"), "RpcAllocateRun carries a node-chosen capacity");
        }

        // ================================================================================================ timing: a relation that is missing
        /// <summary>
        /// DEFECT. ClusterTiming.Validate() accepts PumpMs = 5 s (the longest a node's pump may be late) with T_hb = 2 s, yet the hub closes a link that is silent for IdleTimeoutMs = 3 x T_hb = 6 s: a node whose pump is
        /// legitimately late by the declared amount sends its next heartbeat after 2 + 5 = 7 s and is disconnected, which costs a reconnect and a NodeReport each time. No rule relates pump latency to the idle timeout.
        /// Fix: add a relation IdleTimeoutMs &gt;= T_hb + pump + slack (or derive the idle timeout from them).
        /// </summary>
        [Test]
        public void Verify_ValidateRefusesAPumpDelayThatTheIdleTimeoutCannotSurvive()
        {
            var t = new ClusterTiming { LeaseMs = 90_000, PumpMs = 5_000 };
            t.DeadMs = (int)t.MinDeadMs;
            bool accepted = t.Validate().Count == 0;
            bool linkSurvivesALatePump = t.IdleTimeoutMs >= t.HeartbeatMs + t.PumpMs;
            Assert.IsTrue(!accepted || linkSurvivesALatePump, "Validate() accepts T_hb " + t.HeartbeatMs + " + pump " + t.PumpMs + " although the hub closes the link after " + t.IdleTimeoutMs + " ms of silence");
        }

        // ================================================================================================ version / limits negotiation
        /// <summary>
        /// DEFECT. Welcome.TryValidate accepts any MaxMessageBytes from 64 KiB to 64 MiB, but the Link codecs have ONE fixed ceiling (ClusterLimits.MaxMessageBytes, 4 MiB) and a legal character is up to 2 MiB:
        /// a hub announcing 1 MiB makes every grant above that unsendable; one announcing 8 MiB lets a node build messages its own decoder (and the hub's) refuses as TooLarge. The negotiated value must equal what the
        /// codec enforces (or the codec must take it as a parameter).
        /// </summary>
        [Test]
        public void Verify_WelcomeCannotAnnounceAMessageLimitTheCodecDoesNotEnforce()
        {
            foreach (uint announced in new uint[] { 1024 * 1024, 8 * 1024 * 1024 })
            {
                var w = new Welcome { TLeaseMs = 45_000, TRenewMs = 15_000, THbMs = 2_000, TRpcMs = 5_000, MaxMessageBytes = announced, AclVersion = (uint)LinkAcl.Version, HubInstanceId = new string('a', 32) };
                Assert.IsFalse(w.TryValidate(out _), "Welcome.MaxMessageBytes " + announced + " is accepted but LinkCodec enforces " + ClusterLimits.MaxMessageBytes);
            }
        }

        // ================================================================================================ the handshake records: values the layers below cannot use
        /// <summary>
        /// DEFECT (low). NodeHello.ClaimedGeneration is a u64 that the decoder passes on unchanged, while the database's RegisterIncarnation takes a signed <c>long</c> (a generation counts from 1): a hostile but authenticated
        /// node can send 2^63..2^64-1, and whatever the admitter does with it (a checked cast throws inside the listener and closes the link as a ListenerFault; an unchecked one wraps to a negative number) is unplanned.
        /// The decoder must refuse what no hub can have issued, as the Link codec already does for a connKey (LinkSessionInfo.ReadKey).
        /// </summary>
        [Test]
        public void Verify_NodeHelloClaimedGenerationMustFitAPositiveLong()
        {
            var hello = new NodeHello { ProtocolVersion = 2, BuildId = "p2", NodeId = "city-1", Role = "city", Serial = 1, Kid = "k1", IncarnationId = Hex32(3), ClaimedGeneration = (ulong)long.MaxValue + 1, Proof = new byte[32] };
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(HandshakeCodec.Encode(hello)), "a claimed generation of 2^63 decodes");
        }

        /// <summary>
        /// DEFECT (low). Welcome.TryValidate range-checks each duration alone (1 ms to 1 h) and the message size, and nothing else: a Welcome with Generation 0 (the hub numbers generations from 1), a NodeSessionId above long.MaxValue,
        /// or durations that break every relation of ClusterTiming (renew 900 ms of a 1000 ms lease: the node would renew after it must already have frozen) is accepted, and no code on the node side applies ClusterTiming to
        /// what the hub announces. A node must not start a link whose own timing budget is inconsistent: Validate() the announced values at the one place all nodes pass.
        /// </summary>
        [Test]
        public void Verify_AWelcomeThatBreaksTheTimingBudgetOrNumbersFromZeroIsRefused()
        {
            Welcome Good() => new Welcome { NodeSessionId = 5, Generation = 3, TLeaseMs = 45_000, TRenewMs = 15_000, THbMs = 2_000, TRpcMs = 5_000, MaxMessageBytes = (uint)ClusterLimits.MaxMessageBytes, AclVersion = (uint)LinkAcl.Version, HubInstanceId = new string('a', 32) };
            Assert.IsTrue(Good().TryValidate(out _), "the control Welcome is valid");

            Welcome brokenBudget = Good();
            brokenBudget.TLeaseMs = 1_000;
            brokenBudget.TRenewMs = 900;
            Assert.IsNotEmpty(ClusterTiming.ForNode((int)brokenBudget.TLeaseMs, (int)brokenBudget.TRenewMs, (int)brokenBudget.THbMs, (int)brokenBudget.TRpcMs).Validate(), "the budget really is inconsistent");
            Assert.IsFalse(brokenBudget.TryValidate(out _), "a Welcome with renew 900 ms of a 1000 ms lease is accepted");

            Welcome zeroGeneration = Good();
            zeroGeneration.Generation = 0;
            Assert.IsFalse(zeroGeneration.TryValidate(out _), "a Welcome with generation 0 is accepted");

            Welcome hugeSession = Good();
            hugeSession.NodeSessionId = ulong.MaxValue;
            Assert.IsFalse(hugeSession.TryValidate(out _), "a Welcome with a node session id above long.MaxValue is accepted");
        }

        // ================================================================================================ the Welcome's ACL version is never checked
        /// <summary>
        /// DEFECT (low). Welcome carries the role ACL version "so that a node can tell that the hub's table differs" (CLUSTER_SPEC D5), but nothing on the node compares it with LinkAcl.Version (the field is only written
        /// by the server and read by the codec). With the default build id ("p" + protocol version, used whenever SM_BUILD_ID is unset), two different builds with the same protocol version then agree silently on a different ACL.
        /// Source scan: SecureTcpClient must mention AclVersion.
        /// </summary>
        [Test]
        public void Verify_TheNodeComparesTheWelcomeAclVersion()
        {
            string root = FindRepoRoot();
            if (root == null)
                Assert.Ignore("sources not found from here");
            string client = File.ReadAllText(Path.Combine(root, "Networking", "Core", "Cluster", "Transport", "SecureTcpClient.cs"));
            Assert.IsTrue(client.Contains("AclVersion"), "SecureTcpClient never looks at Welcome.AclVersion");
        }

        internal static string FindRepoRoot()
        {
            string[] starts = { AppContext.BaseDirectory, Directory.GetCurrentDirectory(), "/home/user/SimpleMovementsUnityPackage" };
            foreach (string s in starts)
            {
                var d = new DirectoryInfo(s);
                while (d != null)
                {
                    if (Directory.Exists(Path.Combine(d.FullName, "Networking", "Core", "Cluster")))
                        return d.FullName;
                    d = d.Parent;
                }
            }
            return null;
        }
    }
}
#endif
