#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Reflection;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The opcode table, the three ACL tables and the numbers the wire pins. The expectations below are written HERE, by hand, from the spec (section D6 and O): they are not read back from the production tables,
    /// so a row that drifts (a dev login that becomes relayable, a node that may send a hub-to-node message, a run report from a city) fails a test instead of passing by comparing the table with itself.
    /// </summary>
    public class ClusterLinkAclTests
    {
        private static readonly LinkRole[] SingleRoles = { LinkRole.City, LinkRole.Dungeon, LinkRole.Zone };

        /// <summary>Roles that are NOT one single role: none, a combination, and values with undefined bits.</summary>
        private static readonly LinkRole[] NotSingleRoles = { LinkRole.None, LinkRole.City | LinkRole.Dungeon, LinkRole.All, (LinkRole)8, (LinkRole)0x80, (LinkRole)0xff };

        private static IEnumerable<LinkOpcode> AllOpcodes()
        {
            foreach (object o in Enum.GetValues(typeof(LinkOpcode)))
                yield return (LinkOpcode)o;
        }

        // ------------------------------------------------------------------ the table is complete and the numbers are frozen
        /// <summary>
        /// THE FROZEN OPCODE NUMBERS. Changing one of these means a protocol version bump (ClusterProtocol.ProtocolVersion) and a new LinkAcl.Version. A number is never reused for another meaning.
        /// </summary>
        private static readonly Dictionary<string, byte> FrozenOpcodes = new Dictionary<string, byte>
        {
            { "NodeHello", 0x01 }, { "Heartbeat", 0x10 }, { "NodeReport", 0x11 }, { "Request", 0x12 }, { "ResolveRequest", 0x13 }, { "RunReady", 0x14 }, { "RunEnded", 0x15 },
            { "ClientOpen", 0x20 }, { "ClientFrame", 0x21 }, { "ClientClosed", 0x22 }, { "ClientViolation", 0x23 }, { "EnterResult", 0x24 }, { "WorldLeft", 0x25 },
            { "Welcome", 0x81 }, { "Reject", 0x82 }, { "Shutdown", 0x83 }, { "HeartbeatAck", 0x90 }, { "Response", 0x91 }, { "Resolved", 0x92 },
            { "ReleaseCharacter", 0xA0 }, { "TransferResolved", 0xA1 }, { "PrepareRun", 0xA2 }, { "CloseRun", 0xA3 }, { "Policy", 0xA4 }, { "ToClient", 0xB0 }, { "GatewayEvent", 0xB1 },
        };

        [Test]
        public void EveryOpcodeOfTheEnumHasExactlyOneRowAndTheNumbersAreFrozen()
        {
            var seen = new HashSet<byte>();
            int count = 0;
            foreach (LinkOpcode op in AllOpcodes())
            {
                count++;
                Assert.IsTrue(LinkOpcodes.TryGet((byte)op, out LinkOpcodeInfo row), op + " has no row");
                Assert.AreEqual(op, row.Opcode);
                Assert.AreEqual(op.ToString(), row.Name);
                Assert.AreSame(row, LinkOpcodes.Get(op));
                Assert.IsTrue(seen.Add((byte)op), "two opcodes with the number " + (byte)op);
                Assert.IsFalse(string.IsNullOrWhiteSpace(row.Doc), op + " has no doc line");
                Assert.IsFalse(string.IsNullOrWhiteSpace(row.Handler), op + " has no handler");
                Assert.IsTrue(FrozenOpcodes.TryGetValue(op.ToString(), out byte frozen), op + " is new: add it to the frozen table, bump ProtocolVersion and LinkAcl.Version");
                Assert.AreEqual(frozen, (byte)op, op + " changed its number");
            }
            Assert.AreEqual(count, LinkOpcodes.Rows.Count, "a row that is not an enum member");
            Assert.AreEqual(FrozenOpcodes.Count, count, "an opcode was removed (a number is never freed)");
        }

        [Test]
        public void TheNumbersFollowTheDirectionConvention()
        {
            foreach (LinkOpcodeInfo r in LinkOpcodes.Rows)
                Assert.AreEqual(r.Value < 0x80 ? LinkDirection.NodeToHub : LinkDirection.HubToNode, r.Direction, r.Name + ": below 0x80 goes node to hub, the others hub to node");
        }

        [Test]
        public void EveryByteThatIsNotAnOpcodeIsRefusedEverywhere()
        {
            var known = new HashSet<byte>();
            foreach (LinkOpcode op in AllOpcodes())
                known.Add((byte)op);
            int unknown = 0;
            for (int b = 0; b < 256; b++)
            {
                if (known.Contains((byte)b))
                    continue;
                unknown++;
                Assert.IsFalse(LinkOpcodes.TryGet((byte)b, out LinkOpcodeInfo row), "byte " + b);
                Assert.IsNull(row);
                foreach (LinkRole role in SingleRoles)
                    Assert.IsFalse(LinkAcl.Accepts(role, (byte)b), "byte " + b + " accepted from " + role);
                foreach (LinkDirection d in new[] { LinkDirection.NodeToHub, LinkDirection.HubToNode })
                {
                    bool ok = LinkCodec.TryDecode(new[] { (byte)b, (byte)0, (byte)0, (byte)0 }, d, out ClusterMessage m, out LinkDecodeError e);
                    Assert.IsFalse(ok);
                    Assert.IsNull(m);
                    Assert.AreEqual(LinkDecodeError.UnknownOpcode, e, "byte " + b);
                }
            }
            Assert.AreEqual(256 - known.Count, unknown);
            Assert.Throws<ArgumentOutOfRangeException>(() => LinkOpcodes.Get((LinkOpcode)0x55));
            Assert.Throws<ArgumentOutOfRangeException>(() => RpcOps.Get((RpcOp)0));
            Assert.Throws<ArgumentOutOfRangeException>(() => RpcOps.Get((RpcOp)200));
        }

        // ------------------------------------------------------------------ who may send what (hand-written expectations)
        private static readonly LinkRole Every = LinkRole.City | LinkRole.Dungeon | LinkRole.Zone;

        /// <summary>For each opcode that may be sent by a node over an ESTABLISHED link: the roles that may send it.</summary>
        private static readonly Dictionary<LinkOpcode, LinkRole> ExpectedSenders = new Dictionary<LinkOpcode, LinkRole>
        {
            { LinkOpcode.Heartbeat, Every },
            { LinkOpcode.NodeReport, Every },
            { LinkOpcode.Request, Every },
            { LinkOpcode.ResolveRequest, Every },
            { LinkOpcode.ClientOpen, Every },
            { LinkOpcode.ClientFrame, Every },
            { LinkOpcode.ClientClosed, Every },
            { LinkOpcode.ClientViolation, Every },
            { LinkOpcode.EnterResult, Every },
            { LinkOpcode.WorldLeft, LinkRole.City },
            // spec O5 and the lead's note: a dungeon reports its runs; nobody else does
            { LinkOpcode.RunReady, LinkRole.Dungeon },
            { LinkOpcode.RunEnded, LinkRole.Dungeon },
        };

        [Test]
        public void EachRoleMaySendExactlyTheMessagesTheSpecGivesIt()
        {
            foreach (LinkOpcode op in AllOpcodes())
                foreach (LinkRole role in SingleRoles)
                {
                    bool expected = ExpectedSenders.TryGetValue(op, out LinkRole roles) && (roles & role) == role;
                    Assert.AreEqual(expected, LinkAcl.Accepts(role, op), role + " sending " + op);
                    Assert.AreEqual(expected, LinkAcl.Accepts(role, (byte)op), role + " sending " + op + " (raw byte)");
                }
        }

        [Test]
        public void OnlyADungeonMayReportRunsAndOnlyACityMayLeaveTheWorldOrAllocate()
        {
            Assert.IsTrue(LinkAcl.Accepts(LinkRole.Dungeon, LinkOpcode.RunReady));
            Assert.IsTrue(LinkAcl.Accepts(LinkRole.Dungeon, LinkOpcode.RunEnded));
            foreach (LinkRole other in new[] { LinkRole.City, LinkRole.Zone })
            {
                Assert.IsFalse(LinkAcl.Accepts(other, LinkOpcode.RunReady), other.ToString());
                Assert.IsFalse(LinkAcl.Accepts(other, LinkOpcode.RunEnded), other.ToString());
            }
            Assert.IsTrue(LinkAcl.Accepts(LinkRole.City, RpcOp.AllocateRun));
            Assert.IsFalse(LinkAcl.Accepts(LinkRole.Dungeon, RpcOp.AllocateRun));
            Assert.IsFalse(LinkAcl.Accepts(LinkRole.Zone, RpcOp.AllocateRun));
            Assert.IsTrue(LinkAcl.Accepts(LinkRole.City, LinkOpcode.WorldLeft));
            Assert.IsFalse(LinkAcl.Accepts(LinkRole.Dungeon, LinkOpcode.WorldLeft));
            Assert.IsFalse(LinkAcl.Accepts(LinkRole.Zone, LinkOpcode.WorldLeft));
        }

        [Test]
        public void NoRoleCanSendAHubToNodeOpcodeAndNoRoleCanSendAReservedHandshakeOpcode()
        {
            foreach (LinkOpcodeInfo r in LinkOpcodes.Rows)
            {
                bool hubToNode = r.Direction == LinkDirection.HubToNode;
                bool handshake = (r.Phase & LinkPhase.Established) == 0;
                if (!hubToNode && !handshake)
                    continue;
                Assert.AreEqual(LinkRole.None, r.Senders, r.Name + " must list no sender");
                foreach (LinkRole role in SingleRoles)
                    Assert.IsFalse(LinkAcl.Accepts(role, r.Opcode), role + " must not send " + r.Name);
                foreach (LinkRole role in NotSingleRoles)
                    Assert.IsFalse(LinkAcl.Accepts(role, r.Opcode), role + " must not send " + r.Name);
            }
        }

        [Test]
        public void ARoleThatIsNotExactlyOneOfTheThreeIsAcceptedNowhere()
        {
            foreach (LinkRole role in NotSingleRoles)
            {
                Assert.IsFalse(LinkAcl.IsSingleRole(role), role.ToString());
                foreach (LinkOpcode op in AllOpcodes())
                    Assert.IsFalse(LinkAcl.Accepts(role, op), role + " " + op);
                foreach (RpcOpInfo r in RpcOps.Rows)
                    Assert.IsFalse(LinkAcl.Accepts(role, r.Op), role + " " + r.Op);
                for (int b = 0; b < 256; b++)
                    Assert.IsFalse(LinkAcl.MayRelayAccountOp(role, (byte)b), role + " relaying " + b);
            }
            foreach (LinkRole role in SingleRoles)
                Assert.IsTrue(LinkAcl.IsSingleRole(role));
        }

        [Test]
        public void TheDecoderAppliesTheAclAndTheDirectionForEveryOpcodeAndRole()
        {
            // a well-formed message of every opcode, offered to the hub as coming from each role
            for (int seed = 1; seed <= 12; seed++)
                foreach (LinkOpcode op in LinkGen.Established)
                {
                    ClusterMessage m = new LinkGen(seed * 31 + (int)op).Message(op);
                    byte[] bytes = LinkCodec.Encode(m);
                    LinkOpcodeInfo row = LinkOpcodes.Get(op);
                    foreach (LinkRole role in SingleRoles)
                    {
                        bool ok = LinkCodec.TryDecode(bytes, 0, bytes.Length, LinkDirection.NodeToHub, role, null, out ClusterMessage decoded, out LinkDecodeError e);
                        if (row.Direction == LinkDirection.HubToNode)
                        {
                            Assert.IsFalse(ok, op + " from " + role);
                            Assert.AreEqual(LinkDecodeError.WrongDirection, e);
                            continue;
                        }
                        bool allowed = LinkAcl.Accepts(role, op);
                        if (m is LinkRequest request)
                            allowed &= LinkAcl.Accepts(role, request.Op);
                        Assert.AreEqual(allowed, ok, op + " from " + role + (m is LinkRequest q ? " op " + q.Op : ""));
                        if (!allowed)
                            Assert.AreEqual(LinkDecodeError.NotAllowed, e);
                        else
                            Assert.AreEqual(op, decoded.Opcode);
                    }
                    // the same bytes read by a NODE (direction hub-to-node) are only valid for the hub-to-node opcodes
                    bool nodeSide = LinkCodec.TryDecode(bytes, LinkDirection.HubToNode, out ClusterMessage nm, out LinkDecodeError ne);
                    Assert.AreEqual(row.Direction == LinkDirection.HubToNode, nodeSide, op.ToString());
                    if (!nodeSide)
                        Assert.AreEqual(LinkDecodeError.WrongDirection, ne);
                }
        }

        [Test]
        public void ReservedHandshakeOpcodesAreNeverDecodedOnAnEstablishedLink()
        {
            foreach (LinkOpcode op in new[] { LinkOpcode.NodeHello, LinkOpcode.Welcome, LinkOpcode.Reject })
            {
                LinkOpcodeInfo row = LinkOpcodes.Get(op);
                Assert.AreEqual(LinkPhase.Handshake, row.Phase, op.ToString());
                var bytes = new byte[] { (byte)op, 1, 2, 3 };
                Assert.IsFalse(LinkCodec.TryDecode(bytes, row.Direction, out ClusterMessage m, out LinkDecodeError e));
                Assert.AreEqual(LinkDecodeError.WrongPhase, e, op.ToString());
            }
            // Shutdown is valid in both phases and decodes
            Assert.AreEqual(LinkPhase.Any, LinkOpcodes.Get(LinkOpcode.Shutdown).Phase);
            Assert.IsTrue(LinkCodec.TryDecode(new byte[] { 0x83, 1 }, LinkDirection.HubToNode, out ClusterMessage s, out _));
            Assert.AreEqual(ShutdownReason.Fenced, ((LinkShutdown)s).Reason);
        }

        // ------------------------------------------------------------------ database operations
        [Test]
        public void EveryDatabaseOperationHasOneRowAndTheRolesAreTheSpecs()
        {
            // hand-written: AcquireLease and AllocateRun are the city's (nobody else is sent an EnterWorld event or may start a run); everything else every role
            var cityOnly = new HashSet<RpcOp> { RpcOp.AcquireLease, RpcOp.AllocateRun };
            int count = 0;
            foreach (object o in Enum.GetValues(typeof(RpcOp)))
            {
                var op = (RpcOp)o;
                count++;
                Assert.IsTrue(RpcOps.TryGet((byte)op, out RpcOpInfo row), op + " has no row");
                Assert.AreEqual(op, row.Op);
                Assert.IsFalse(string.IsNullOrWhiteSpace(row.Doc));
                Assert.IsFalse(string.IsNullOrWhiteSpace(row.Database));
                foreach (LinkRole role in SingleRoles)
                {
                    bool expected = !cityOnly.Contains(op) || role == LinkRole.City;
                    Assert.AreEqual(expected, LinkAcl.Accepts(role, op), role + " " + op);
                    Assert.AreEqual(expected, LinkAcl.AcceptsRpc(role, (byte)op), role + " " + op + " raw");
                }
            }
            Assert.AreEqual(count, RpcOps.Rows.Count);
            Assert.IsFalse(RpcOps.TryGet(0, out _));
            for (int b = count + 1; b < 256; b++)
            {
                Assert.IsFalse(RpcOps.TryGet((byte)b, out _), "op " + b);
                foreach (LinkRole role in SingleRoles)
                    Assert.IsFalse(LinkAcl.AcceptsRpc(role, (byte)b));
            }
        }

        [Test]
        public void TheFrozenOperationNumbersAndTheirIdempotencyAndLanes()
        {
            // number, name, lane, idempotent (a blind resend after Unknown is safe)
            var expected = new object[][]
            {
                new object[] { 1, "AcquireLease", LaneKind.Character, true },
                new object[] { 2, "RenewLease", LaneKind.Character, true },
                new object[] { 3, "Save", LaneKind.Character, false },
                new object[] { 4, "Release", LaneKind.Character, false },
                new object[] { 5, "SaveMany", LaneKind.Barrier, false },
                new object[] { 6, "BeginTransfer", LaneKind.Character, false },
                new object[] { 7, "AcceptTransfer", LaneKind.Character, true },
                new object[] { 8, "AbortTransfer", LaneKind.Character, false },
                new object[] { 9, "GetCharacterHeader", LaneKind.Character, true },
                new object[] { 10, "Report", LaneKind.None, true },
                new object[] { 11, "AllocateRun", LaneKind.None, true },
            };
            Assert.AreEqual(expected.Length, RpcOps.Rows.Count, "a new operation: add it here, bump ProtocolVersion and LinkAcl.Version");
            foreach (object[] e in expected)
            {
                RpcOpInfo row = RpcOps.Rows[(int)e[0] - 1];
                Assert.AreEqual((int)e[0], row.Value);
                Assert.AreEqual((string)e[1], row.Name);
                Assert.AreEqual((LaneKind)e[2], row.Lane, row.Name);
                Assert.AreEqual((bool)e[3], row.Idempotent, row.Name);
            }
        }

        [Test]
        public void ARequestOfAnOperationTheRoleMayNotAskForIsRefusedByTheDecoder()
        {
            var g = new LinkGen(4242);
            RpcBody body = g.Body(RpcOp.AllocateRun);
            byte[] bytes = LinkCodec.Encode(new LinkRequest(5, 1000, 0, body));
            Assert.IsTrue(LinkCodec.TryDecode(bytes, 0, bytes.Length, LinkDirection.NodeToHub, LinkRole.City, null, out ClusterMessage ok, out _));
            Assert.AreEqual(RpcOp.AllocateRun, ((LinkRequest)ok).Op);
            foreach (LinkRole role in new[] { LinkRole.Dungeon, LinkRole.Zone })
            {
                Assert.IsFalse(LinkCodec.TryDecode(bytes, 0, bytes.Length, LinkDirection.NodeToHub, role, null, out ClusterMessage m, out LinkDecodeError e), role.ToString());
                Assert.AreEqual(LinkDecodeError.NotAllowed, e);
                Assert.IsNull(m);
            }
            byte[] acquire = LinkCodec.Encode(new LinkRequest(6, 1000, 0, new RpcAcquireLease(g.CharacterId(), "city")));
            Assert.IsFalse(LinkCodec.TryDecode(acquire, 0, acquire.Length, LinkDirection.NodeToHub, LinkRole.Dungeon, null, out _, out LinkDecodeError e2));
            Assert.AreEqual(LinkDecodeError.NotAllowed, e2);
        }

        // ------------------------------------------------------------------ client-relayed account operations
        /// <summary>The account operations a client may relay through a node, per role (spec D6 / DESIGN2 4.4), by op byte.</summary>
        private static readonly Dictionary<byte, LinkRole> ExpectedRelay = new Dictionary<byte, LinkRole>
        {
            { AccountOps.Login, LinkRole.City },
            { AccountOps.Register, LinkRole.City },
            { AccountOps.ListCharacters, LinkRole.City },
            { AccountOps.CreateCharacter, LinkRole.City },
            { AccountOps.DeleteCharacter, LinkRole.City },
            { AccountOps.EnterWorld, LinkRole.City },
            { AccountOps.LeaveWorld, LinkRole.City },
            { AccountOps.ChangePassword, LinkRole.City },
            { AccountOps.Resume, LinkRole.City },
            { AccountOps.LogOutEverywhere, LinkRole.City },
            { AccountOps.Logout, Every },
            { AccountOps.Ping, Every },
            { AccountOps.Redeem, Every },
            // DevLogin: nobody. Every server-to-client op: nobody.
        };

        [Test]
        public void ClientRelayedAccountOperationsFollowTheSpecForEveryByteAndRole()
        {
            for (int b = 0; b < 256; b++)
                foreach (LinkRole role in SingleRoles)
                {
                    bool expected = ExpectedRelay.TryGetValue((byte)b, out LinkRole roles) && (roles & role) == role;
                    Assert.AreEqual(expected, LinkAcl.MayRelayAccountOp(role, (byte)b), role + " relaying op 0x" + b.ToString("x2"));
                }
        }

        [Test]
        public void TheDevLoginIsRelayedByNobodyAndExistsNowhereOnTheLink()
        {
            foreach (LinkRole role in SingleRoles)
                Assert.IsFalse(LinkAcl.MayRelayAccountOp(role, AccountOps.DevLogin), role.ToString());
            foreach (LinkRole role in NotSingleRoles)
                Assert.IsFalse(LinkAcl.MayRelayAccountOp(role, AccountOps.DevLogin), role.ToString());
            foreach (AccountOpRule r in LinkAcl.AccountOpRows)
                if (r.Op == AccountOps.DevLogin)
                    Assert.AreEqual(LinkRole.None, r.Roles);
            // no opcode, operation or enumeration member of the link is called anything like a dev login
            foreach (LinkOpcode op in AllOpcodes())
                StringAssert.DoesNotContain("dev", op.ToString().ToLowerInvariant());
            foreach (object o in Enum.GetValues(typeof(RpcOp)))
                StringAssert.DoesNotContain("dev", o.ToString().ToLowerInvariant());
        }

        [Test]
        public void EveryConstantOfTheAccountProtocolHasARowAndTheServerToClientOnesAreNobodys()
        {
            var seen = new HashSet<byte>();
            int constants = 0;
            foreach (FieldInfo f in typeof(AccountOps).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (!f.IsLiteral || f.FieldType != typeof(byte))
                    continue;
                constants++;
                var op = (byte)f.GetRawConstantValue();
                AccountOpRule row = null;
                foreach (AccountOpRule r in LinkAcl.AccountOpRows)
                    if (r.Op == op)
                        row = r;
                Assert.IsNotNull(row, f.Name + " (0x" + op.ToString("x2") + ") has no ACL row: add one (the default is a refusal, but the table must say so)");
                Assert.AreEqual(f.Name, row.Name);
                Assert.IsTrue(seen.Add(op));
                if (op >= 0x80)
                    Assert.AreEqual(LinkRole.None, row.Roles, f.Name + " is server-to-client: no role may relay it");
                else
                    Assert.AreEqual(ExpectedRelay.TryGetValue(op, out LinkRole expected) ? expected : LinkRole.None, row.Roles, f.Name);
            }
            Assert.AreEqual(constants, LinkAcl.AccountOpRows.Count, "a row for an op that does not exist");
        }

        [Test]
        public void ADungeonOrZoneClientMayOnlyRedeemPingAndLogOut()
        {
            foreach (LinkRole role in new[] { LinkRole.Dungeon, LinkRole.Zone })
            {
                var allowed = new List<byte>();
                for (int b = 0; b < 256; b++)
                    if (LinkAcl.MayRelayAccountOp(role, (byte)b))
                        allowed.Add((byte)b);
                allowed.Sort();
                CollectionAssert.AreEqual(new[] { AccountOps.Logout, AccountOps.Ping, AccountOps.Redeem }, allowed, role.ToString());
            }
        }

        // ------------------------------------------------------------------ role names, the version and the digest
        [Test]
        public void RoleNamesAreTheSpellingOfTheAllowListFile()
        {
            Assert.IsTrue(LinkAcl.TryParseRole("city", out LinkRole c));
            Assert.AreEqual(LinkRole.City, c);
            Assert.IsTrue(LinkAcl.TryParseRole("dungeon", out LinkRole d));
            Assert.AreEqual(LinkRole.Dungeon, d);
            Assert.IsTrue(LinkAcl.TryParseRole("zone", out LinkRole z));
            Assert.AreEqual(LinkRole.Zone, z);
            foreach (string bad in new[] { null, "", "City", "CITY", " city", "city ", "hub", "all", "city|dungeon", "dungeon\0", "c\u0131ty" })
            {
                Assert.IsFalse(LinkAcl.TryParseRole(bad, out LinkRole r), "'" + bad + "'");
                Assert.AreEqual(LinkRole.None, r);
            }
            foreach (LinkRole role in SingleRoles)
            {
                Assert.IsTrue(LinkAcl.TryParseRole(LinkAcl.RoleName(role), out LinkRole back));
                Assert.AreEqual(role, back);
            }
            Assert.AreEqual("", LinkAcl.RoleName(LinkRole.All));
            Assert.AreEqual("", LinkAcl.RoleName(LinkRole.None));
        }

        // The digest of the three tables and LinkAcl.Version move together: a changed row changes the digest and fails this test until Version is bumped and the pin updated.
        // PIN (LinkAcl.Version 3: Resume, LogOutEverywhere and LoggedOutEverywhere rows of the account table):
        private const int PinnedAclVersion = 3;
        private const string PinnedAclDigest = "2cda483c8d7dd8ae632535911affed7b98c607b9a3b4ea0ff2271bbf93abcbc0";

        [Test]
        public void TheAclDigestIsPinnedNextToTheAclVersion()
        {
            Assert.AreEqual(PinnedAclVersion, LinkAcl.Version, "the ACL version changed without the pin (or the pin without the version)");
            Assert.AreEqual(PinnedAclDigest, LinkAcl.Digest(), "a row of the opcode, operation or account tables changed: bump LinkAcl.Version and ClusterProtocol.ProtocolVersion and update the pin");
            Assert.AreEqual(LinkAcl.Digest(), LinkAcl.Digest(), "the digest is deterministic");
        }

        // ------------------------------------------------------------------ the numbers the persistence enumerations have on the wire
        private static readonly Dictionary<string, byte> FrozenDbStatus = new Dictionary<string, byte>
        {
            { "Ok", 0 }, { "NotFound", 1 }, { "Exists", 2 }, { "Invalid", 3 }, { "Held", 4 }, { "InTransit", 5 }, { "Fenced", 6 }, { "Conflict", 7 }, { "Frozen", 8 }, { "Expired", 9 },
            { "LimitReached", 10 }, { "Banned", 11 }, { "Unavailable", 12 }, { "Throttled", 13 }, { "Denied", 14 }, { "TooLarge", 15 }, { "PolicyViolation", 16 },
        };

        [Test]
        public void EveryDatabaseStatusHasAFrozenWireNumberAndTheNumbersRoundTrip()
        {
            var numbers = new HashSet<byte>();
            foreach (object o in Enum.GetValues(typeof(DbStatus)))
            {
                var s = (DbStatus)o;
                byte n = WireEnums.Encode(s); // throws for a member without a number: a new DbStatus must be given one (and a protocol version bump)
                Assert.IsTrue(FrozenDbStatus.TryGetValue(s.ToString(), out byte frozen), s + " is new: freeze its number here");
                Assert.AreEqual(frozen, n, s.ToString());
                Assert.IsTrue(numbers.Add(n));
                Assert.IsTrue(WireEnums.TryDecode(n, out DbStatus back));
                Assert.AreEqual(s, back);
            }
            Assert.AreEqual(FrozenDbStatus.Count, numbers.Count);
            for (int b = 0; b < 256; b++)
                if (!numbers.Contains((byte)b))
                    Assert.IsFalse(WireEnums.TryDecode((byte)b, out DbStatus _), "byte " + b);
            Assert.Throws<ProtocolException>(() => WireEnums.Encode((DbStatus)200));
        }

        [Test]
        public void LeaseTransferRunAndSessionStatesHaveWireNumbersToo()
        {
            Assert.AreEqual(1, WireEnums.Encode(LeaseState.Active));
            Assert.AreEqual(2, WireEnums.Encode(LeaseState.InTransit));
            Assert.Throws<ProtocolException>(() => WireEnums.Encode(LeaseState.None));
            Assert.IsFalse(WireEnums.TryDecode(0, out LeaseState _));
            Assert.IsFalse(WireEnums.TryDecode(3, out LeaseState _));

            var expectedTransfer = new Dictionary<TransferState, byte> { { TransferState.Begun, 1 }, { TransferState.Delivered, 2 }, { TransferState.Redeemed, 3 }, { TransferState.Accepted, 4 }, { TransferState.Aborted, 5 } };
            foreach (object o in Enum.GetValues(typeof(TransferState)))
            {
                var s = (TransferState)o;
                if (s == TransferState.None)
                {
                    Assert.Throws<ProtocolException>(() => WireEnums.Encode(s));
                    continue;
                }
                Assert.IsTrue(expectedTransfer.ContainsKey(s), s + " is new");
                Assert.AreEqual(expectedTransfer[s], WireEnums.Encode(s));
                Assert.IsTrue(WireEnums.TryDecode(expectedTransfer[s], out TransferState back));
                Assert.AreEqual(s, back);
            }
            Assert.IsFalse(WireEnums.TryDecode(0, out TransferState _));
            Assert.IsFalse(WireEnums.TryDecode(6, out TransferState _));

            // how a redirect ended: the persistence layer's own enumeration (so there is ONE type for it), numbered on the wire here
            var expectedResolution = new Dictionary<TransferResolution, byte> { { TransferResolution.Accepted, 1 }, { TransferResolution.Aborted, 2 }, { TransferResolution.Expired, 3 } };
            foreach (object o in Enum.GetValues(typeof(TransferResolution)))
            {
                var s = (TransferResolution)o;
                Assert.IsTrue(expectedResolution.ContainsKey(s), s + " is new: freeze its number");
                Assert.AreEqual(expectedResolution[s], WireEnums.Encode(s));
                Assert.IsTrue(WireEnums.TryDecode(expectedResolution[s], out TransferResolution back));
                Assert.AreEqual(s, back);
            }
            Assert.Throws<ProtocolException>(() => WireEnums.Encode((TransferResolution)9));
            Assert.IsFalse(WireEnums.TryDecode(0, out TransferResolution _));
            Assert.IsFalse(WireEnums.TryDecode(4, out TransferResolution _));

            var expectedRun = new Dictionary<RunState, byte> { { RunState.Preparing, 0 }, { RunState.Open, 1 }, { RunState.Active, 2 }, { RunState.Closed, 3 } };
            foreach (object o in Enum.GetValues(typeof(RunState)))
            {
                var s = (RunState)o;
                Assert.IsTrue(expectedRun.ContainsKey(s), s + " is new");
                Assert.AreEqual(expectedRun[s], WireEnums.Encode(s));
                Assert.IsTrue(WireEnums.TryDecode(expectedRun[s], out RunState back));
                Assert.AreEqual(s, back);
            }
            Assert.IsFalse(WireEnums.TryDecode(4, out RunState _));

            foreach (object o in Enum.GetValues(typeof(SessionState)))
            {
                var s = (SessionState)o;
                LinkSessionState w = WireEnums.ToWire(s);
                Assert.AreEqual(s.ToString(), w.ToString(), "the report's session states carry the session's own names");
            }
            Assert.AreEqual(Enum.GetValues(typeof(SessionState)).Length, Enum.GetValues(typeof(LinkSessionState)).Length);
        }

        [Test]
        public void TheGatewayKindsMirrorTheAccountGatewaysByNameAndNumber()
        {
            Assert.AreEqual(Enum.GetValues(typeof(GatewayEventKind)).Length, Enum.GetValues(typeof(LinkGatewayKind)).Length, "a kind exists on one side only");
            foreach (object o in Enum.GetValues(typeof(GatewayEventKind)))
            {
                var k = (GatewayEventKind)o;
                Assert.IsTrue(Enum.IsDefined(typeof(LinkGatewayKind), k.ToString()), k + " is missing on the link");
                Assert.AreEqual((int)k, Convert.ToInt32(Enum.Parse(typeof(LinkGatewayKind), k.ToString())), k.ToString());
            }
        }

        [Test]
        public void EveryWireEnumerationIsClosedAndDenseWhereTheCodecReadsItAsOneByte()
        {
            foreach (Type t in new[]
            {
                typeof(RpcOp), typeof(RpcOutcome), typeof(RefuseReason), typeof(ResolveState), typeof(ShutdownReason), typeof(ReportKind), typeof(LinkSessionState),
                typeof(LinkGatewayKind), typeof(LaneKind), typeof(AllocateOutcome), typeof(AllocateRefusal), typeof(RunEndKind),
            })
            {
                Assert.AreEqual(typeof(byte), Enum.GetUnderlyingType(t), t.Name + " is read as one byte");
                foreach (object o in Enum.GetValues(t))
                    Assert.IsTrue(Convert.ToInt32(o) >= 0 && Convert.ToInt32(o) <= 255, t.Name + "." + o);
                // an undefined member is refused by the shared reader
                int undefined = 0;
                for (int b = 0; b < 256; b++)
                    if (!Enum.IsDefined(t, (byte)b))
                        undefined++;
                Assert.Greater(undefined, 200, t.Name);
            }
        }

        [Test]
        public void TheFrozenNumbersOfTheSmallEnumerations()
        {
            AssertNumbers(typeof(RpcOutcome), "Executed=1 NotExecuted=2 InFlight=3 Expired=4 Busy=5 Refused=6");
            AssertNumbers(typeof(RefuseReason), "None=0 Frozen=1 NotHeld=2 Role=3 Draining=4 Maintenance=5 Invalid=6 Budget=7");
            AssertNumbers(typeof(ResolveState), "Executed=1 NotExecuted=2 InFlight=3 Unknown=4");
            AssertNumbers(typeof(ShutdownReason), "Fenced=1 Drain=2 Maintenance=3 Revoked=4 HubStopping=5");
            AssertNumbers(typeof(ReportKind), "Evidence=1 ConservationDelta=2 ClientAbuse=3 NodeAnomaly=4 Info=5");
            AssertNumbers(typeof(LinkSessionState), "Active=1 InTransit=2 Closing=3 Closed=4 Lost=5 Parked=6");
            AssertNumbers(typeof(LinkGatewayKind), "Authenticated=0 EnterWorld=1 LeaveWorld=2 Redeemed=3 Kick=4 Closed=5");
            AssertNumbers(typeof(AllocateOutcome), "Ok=1 NoCapacity=2 Refused=3 Unknown=4");
            AssertNumbers(typeof(AllocateRefusal), "None=0 MemberNotConnected=1 MemberInRun=2 BadPreset=3 Draining=4 Maintenance=5 Budget=6");
            AssertNumbers(typeof(RunEndKind), "Completed=1 Failed=2 Left=3 Empty=4");
            AssertNumbers(typeof(LinkRole), "None=0 City=1 Dungeon=2 Zone=4 All=7");
        }

        private static void AssertNumbers(Type t, string expected)
        {
            var actual = new List<string>();
            foreach (object o in Enum.GetValues(t))
                actual.Add(o + "=" + Convert.ToInt32(o));
            actual.Sort(StringComparer.Ordinal);
            var want = new List<string>(expected.Split(' '));
            want.Sort(StringComparer.Ordinal);
            CollectionAssert.AreEqual(want, actual, t.Name + " changed: that is a wire change (bump ProtocolVersion)");
        }
    }
}
#endif
