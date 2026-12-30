#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Seeded, structure-aware mutation of valid encodings: the inputs a hostile peer would send are "almost valid", so most mutations start from a real message.</summary>
    internal static class LinkFuzz
    {
        private static readonly byte[] Interesting = { 0x00, 0x01, 0x02, 0x7f, 0x80, 0x81, 0xfe, 0xff };

        public static byte[] Mutate(Random r, byte[] src)
        {
            var b = new List<byte>(src);
            int rounds = 1 + r.Next(4);
            for (int k = 0; k < rounds; k++)
            {
                if (b.Count == 0)
                {
                    b.Add((byte)r.Next(256));
                    continue;
                }
                switch (r.Next(11))
                {
                    case 0: // flip a bit
                        b[r.Next(b.Count)] ^= (byte)(1 << r.Next(8));
                        break;
                    case 1: // random byte
                        b[r.Next(b.Count)] = (byte)r.Next(256);
                        break;
                    case 2: // interesting byte
                        b[r.Next(b.Count)] = Interesting[r.Next(Interesting.Length)];
                        break;
                    case 3: // insert random bytes
                    {
                        int at = r.Next(b.Count + 1);
                        int n = 1 + r.Next(8);
                        for (int i = 0; i < n; i++)
                            b.Insert(at, (byte)r.Next(256));
                        break;
                    }
                    case 4: // delete a range
                    {
                        int at = r.Next(b.Count);
                        int n = Math.Min(1 + r.Next(8), b.Count - at);
                        b.RemoveRange(at, n);
                        break;
                    }
                    case 5: // truncate
                    {
                        int keep = r.Next(b.Count);
                        b.RemoveRange(keep, b.Count - keep);
                        break;
                    }
                    case 6: // a varint that never ends, or one that is huge
                    {
                        int at = r.Next(b.Count);
                        int n = 1 + r.Next(10);
                        for (int i = 0; i < n; i++)
                            b.Insert(at, i == n - 1 && r.Next(2) == 0 ? (byte)0x7f : (byte)0xff);
                        break;
                    }
                    case 7: // duplicate a chunk
                    {
                        int at = r.Next(b.Count);
                        int n = Math.Min(1 + r.Next(32), b.Count - at);
                        b.InsertRange(at, b.GetRange(at, n));
                        break;
                    }
                    case 8: // overwrite a run with one value
                    {
                        int at = r.Next(b.Count);
                        int n = Math.Min(1 + r.Next(6), b.Count - at);
                        byte v = Interesting[r.Next(Interesting.Length)];
                        for (int i = 0; i < n; i++)
                            b[at + i] = v;
                        break;
                    }
                    case 9: // append garbage
                    {
                        int n = 1 + r.Next(16);
                        for (int i = 0; i < n; i++)
                            b.Add((byte)r.Next(256));
                        break;
                    }
                    default: // swap two bytes
                    {
                        int x = r.Next(b.Count);
                        int y = r.Next(b.Count);
                        byte t = b[x];
                        b[x] = b[y];
                        b[y] = t;
                        break;
                    }
                }
                if (b.Count > 100_000)
                    b.RemoveRange(100_000, b.Count - 100_000);
            }
            return b.ToArray();
        }

        public static byte[] Garbage(Random r, byte opcode)
        {
            var b = new byte[1 + r.Next(64)];
            r.NextBytes(b);
            b[0] = opcode;
            return b;
        }

        /// <summary>The seed of a fuzz run: fixed by default (reproducible), overridable with SM_FUZZ_SEED. The failure message prints it.</summary>
        public static int Seed(int fallback)
        {
            string e = Environment.GetEnvironmentVariable("SM_FUZZ_SEED");
            return int.TryParse(e, out int s) ? s : fallback;
        }

        public static int Iterations(int fallback)
        {
            string e = Environment.GetEnvironmentVariable("SM_FUZZ_ITERATIONS");
            return int.TryParse(e, out int n) && n > 0 ? n : fallback;
        }
    }

    /// <summary>
    /// The link codec against hostile bytes: round trips, trailing bytes, truncation at every offset, huge counts, bounded allocation, seeded structure-aware fuzz (200,000 inputs per decoder family), concurrency.
    /// The rules every decoder must meet: only <see cref="ProtocolException"/> escapes, nothing hangs, nothing allocates beyond its cap, and no message echoes hostile content.
    /// </summary>
    public class ClusterLinkCodecTests
    {
        private static readonly LinkOpcode[] NodeToHub = BuildDirection(LinkDirection.NodeToHub);
        private static readonly LinkOpcode[] HubToNode = BuildDirection(LinkDirection.HubToNode);

        private static LinkOpcode[] BuildDirection(LinkDirection d)
        {
            var l = new List<LinkOpcode>();
            foreach (LinkOpcode op in LinkGen.Established)
                if (LinkOpcodes.Get(op).Direction == d)
                    l.Add(op);
            return l.ToArray();
        }

        private static string Hexof(byte[] b) => LinkTestKit.ToHex(b);

        // ------------------------------------------------------------------ round trips
        [Test]
        public void EveryMessageRoundTripsAndTheEncodingIsCanonical()
        {
            long faults = LinkCodec.UnexpectedDecodeFaults;
            int checks = 0;
            for (int seed = 1; seed <= 400; seed++)
                foreach (LinkOpcode op in LinkGen.Established)
                {
                    ClusterMessage m = new LinkGen(seed * 1009 + (int)op).Message(op);
                    byte[] bytes = LinkCodec.Encode(m);
                    Assert.AreEqual((byte)op, bytes[0], "the first byte is the opcode");
                    LinkDirection d = LinkOpcodes.Get(op).Direction;
                    ClusterMessage back = LinkCodec.Decode(bytes, d);
                    string ctx = op + " seed " + seed;
                    LinkDeep.AssertEqual(m, back, ctx);
                    Assert.AreEqual(Hexof(bytes), Hexof(LinkCodec.Encode(back)), ctx + ": decode then encode gives the same bytes");
                    Assert.AreEqual(op, back.Opcode);
                    Assert.AreEqual(m.TrafficClass, back.TrafficClass);
                    checks++;
                }
            Assert.AreEqual(400 * LinkGen.Established.Length, checks);
            Assert.AreEqual(faults, LinkCodec.UnexpectedDecodeFaults, "no decoder fault other than a protocol error");
        }

        [Test]
        public void EveryOperationBodyAndResultRoundTripsThroughItsEnvelope()
        {
            for (int seed = 1; seed <= 300; seed++)
                foreach (RpcOpInfo row in RpcOps.Rows)
                {
                    var g = new LinkGen(seed * 77 + row.Value);
                    RpcBody body = g.Body(row.Op);
                    Assert.AreEqual(row.Op, body.Op);
                    ulong id = g.RequestId();
                    var request = new LinkRequest(id, (uint)g.Int(0, ClusterLimits.MaxRequestDeadlineMs), (ulong)g.Long(0, (long)id - 1), body);
                    LinkRequest back = (LinkRequest)LinkCodec.Decode(LinkCodec.Encode(request), LinkDirection.NodeToHub);
                    LinkDeep.AssertEqual(request, back, row.Name + " " + seed);
                    Assert.AreEqual(body.LaneKey, back.LaneKey);
                    Assert.AreEqual(row.Lane == LaneKind.Character ? ((RpcBody)back.Body).LaneKey.Length == 32 : ((RpcBody)back.Body).LaneKey.Length == 0, true, "the lane key is the character id for a character lane, empty otherwise: " + row.Name);

                    foreach (bool ok in new[] { true, false })
                    {
                        RpcResult result = g.Result(row.Op, ok);
                        DbStatus st = ok ? DbStatus.Ok : DbStatus.Conflict;
                        var response = LinkResponse.Executed(id, row.Op, st, result);
                        LinkResponse rb = (LinkResponse)LinkCodec.Decode(LinkCodec.Encode(response), LinkDirection.HubToNode);
                        LinkDeep.AssertEqual(response, rb, row.Name + " response " + ok);
                        var resolved = new LinkResolved(id, ResolveState.Executed, response);
                        LinkResolved rr = (LinkResolved)LinkCodec.Decode(LinkCodec.Encode(resolved), LinkDirection.HubToNode);
                        LinkDeep.AssertEqual(resolved, rr, row.Name + " resolved " + ok);
                    }
                }
        }

        [Test]
        public void EveryDatabaseStatusTravelsInAResponse()
        {
            var g = new LinkGen(9);
            foreach (object o in Enum.GetValues(typeof(DbStatus)))
            {
                var st = (DbStatus)o;
                foreach (RpcOpInfo row in RpcOps.Rows)
                {
                    RpcResult res = g.Result(row.Op, st == DbStatus.Ok);
                    LinkResponse r = LinkResponse.Executed(5, row.Op, st, res);
                    LinkResponse back = (LinkResponse)LinkCodec.Decode(LinkCodec.Encode(r), LinkDirection.HubToNode);
                    Assert.AreEqual(st, back.Status, row.Name);
                    LinkDeep.AssertEqual(r, back, row.Name + " " + st);
                }
            }
        }

        [Test]
        public void AResponseThatDidNotRunCarriesNoBodyAndARefusalCarriesAReason()
        {
            foreach (RpcOutcome o in new[] { RpcOutcome.NotExecuted, RpcOutcome.InFlight, RpcOutcome.Expired, RpcOutcome.Busy })
            {
                LinkResponse r = LinkResponse.NotRun(3, RpcOp.Save, o);
                byte[] bytes = LinkCodec.Encode(r);
                Assert.AreEqual(1 + 8 + 1 + 1 + 1 + 1, bytes.Length, "opcode, id, op, outcome, status, refusal and nothing more: " + o);
                LinkDeep.AssertEqual(r, LinkCodec.Decode(bytes, LinkDirection.HubToNode));
            }
            LinkResponse refused = LinkResponse.NotRun(3, RpcOp.Save, RpcOutcome.Refused, RefuseReason.Frozen);
            Assert.AreEqual(RefuseReason.Frozen, ((LinkResponse)LinkCodec.Decode(LinkCodec.Encode(refused), LinkDirection.HubToNode)).Refuse);
            Assert.Throws<ProtocolException>(() => LinkResponse.NotRun(3, RpcOp.Save, RpcOutcome.Refused, RefuseReason.None), "a refusal needs a reason");
            Assert.Throws<ProtocolException>(() => LinkResponse.NotRun(3, RpcOp.Save, RpcOutcome.Busy, RefuseReason.Frozen), "only a refusal has a reason");
            Assert.Throws<ProtocolException>(() => new LinkResponse(3, RpcOp.Save, RpcOutcome.Busy, DbStatus.Conflict, RefuseReason.None, null), "a request that did not run has the placeholder status");
            Assert.Throws<ProtocolException>(() => LinkResponse.Executed(3, RpcOp.Save, DbStatus.Ok, null), "Save succeeded without its result");
            Assert.Throws<ProtocolException>(() => LinkResponse.Executed(3, RpcOp.Save, DbStatus.Conflict, new RpcSaveResult(5, 1000)), "a failed save has no version");
            Assert.Throws<ProtocolException>(() => LinkResponse.Executed(3, RpcOp.Report, DbStatus.Ok, new RpcSaveResult(5, 1000)), "Report has no result body");
        }

        [Test]
        public void ResolvedAgreesWithItsStateAndTheStoredResponse()
        {
            var g = new LinkGen(33);
            LinkResponse stored = LinkResponse.Executed(9, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(45_000));
            Assert.Throws<ProtocolException>(() => new LinkResolved(9, ResolveState.Executed, null));
            Assert.Throws<ProtocolException>(() => new LinkResolved(10, ResolveState.Executed, stored), "the stored response is for another request");
            Assert.Throws<ProtocolException>(() => new LinkResolved(9, ResolveState.NotExecuted, stored), "only Executed carries a response");
            Assert.Throws<ProtocolException>(() => new LinkResolved(9, ResolveState.Executed, LinkResponse.NotRun(9, RpcOp.Save, RpcOutcome.Busy)), "an Executed answer carries an executed response");
            foreach (ResolveState s in new[] { ResolveState.NotExecuted, ResolveState.InFlight, ResolveState.Unknown })
            {
                byte[] b = LinkCodec.Encode(new LinkResolved(9, s, null));
                Assert.AreEqual(1 + 8 + 1, b.Length);
                Assert.AreEqual(s, ((LinkResolved)LinkCodec.Decode(b, LinkDirection.HubToNode)).State);
            }
            Assert.IsNotNull(g);
        }

        [Test]
        public void ConstructorsRefuseWhatTheWireForbids()
        {
            var g = new LinkGen(70);
            RpcBody body = g.Body(RpcOp.RenewLease);
            Assert.Throws<ProtocolException>(() => new LinkRequest(0, 10, 0, body), "request ids start at 1");
            Assert.Throws<ProtocolException>(() => new LinkRequest(5, 10, 5, body), "a request cannot ack itself");
            Assert.Throws<ProtocolException>(() => new LinkRequest(5, 10, 9, body));
            Assert.Throws<ProtocolException>(() => new LinkRequest(5, (uint)ClusterLimits.MaxRequestDeadlineMs + 1, 0, body));
            Assert.Throws<ProtocolException>(() => new LinkRequest(5, 10, 0, null));
            Assert.DoesNotThrow(() => new LinkRequest(5, (uint)ClusterLimits.MaxRequestDeadlineMs, 4, body));
            Assert.Throws<ProtocolException>(() => new LinkHeartbeat(0, 0, g.Load()));
            Assert.Throws<ProtocolException>(() => new LinkHeartbeat(1, 0, null));
            Assert.Throws<ProtocolException>(() => new LinkHeartbeatAck(0, 1));
            Assert.Throws<ProtocolException>(() => new LinkHeartbeatAck(1, 0));
            Assert.Throws<ProtocolException>(() => new LinkLoad(ClusterLimits.MaxLoadPlayers + 1u, 0, 0, 0));
            Assert.Throws<ProtocolException>(() => new LinkLoad(0, ClusterLimits.MaxLoadRuns + 1u, 0, 0));
            Assert.Throws<ProtocolException>(() => new LinkLoad(0, 0, ClusterLimits.MaxTickMsP99 + 1u, 0));
            Assert.Throws<ProtocolException>(() => new LinkLoad(0, 0, 0, ClusterLimits.MaxQueueDepth + 1u));
            Assert.Throws<ProtocolException>(() => new LinkShutdown((ShutdownReason)0));
            Assert.Throws<ProtocolException>(() => new LinkShutdown((ShutdownReason)99));
            Assert.Throws<ProtocolException>(() => new LinkClientOpen(0, ""));
            Assert.Throws<ProtocolException>(() => new LinkClientOpen(-5, ""));
            Assert.Throws<ProtocolException>(() => new LinkClientOpen(1, new string('9', ClusterLimits.MaxClaimedIpChars + 1)));
            Assert.Throws<ProtocolException>(() => new LinkClientOpen(1, "1.2.3.4\n"));
            Assert.Throws<ProtocolException>(() => new LinkClientFrame(1, new byte[0]));
            Assert.Throws<ProtocolException>(() => new LinkClientFrame(1, null));
            Assert.Throws<ProtocolException>(() => new LinkClientFrame(1, new byte[ClusterLimits.MaxClientFrameBytes + 1]));
            Assert.DoesNotThrow(() => new LinkClientFrame(1, new byte[ClusterLimits.MaxClientFrameBytes]));
            Assert.Throws<ProtocolException>(() => new LinkToClient(1, new byte[ClusterLimits.MaxToClientFrameBytes + 1]));
            Assert.DoesNotThrow(() => new LinkToClient(1, new byte[ClusterLimits.MaxToClientFrameBytes]));
            Assert.Throws<ProtocolException>(() => new LinkClientViolation(1, "", 10));
            Assert.Throws<ProtocolException>(() => new LinkClientViolation(1, "x", (ushort)(ClusterLimits.MaxViolationWeightMilli + 1)));
            Assert.DoesNotThrow(() => new LinkClientViolation(1, "x", (ushort)ClusterLimits.MaxViolationWeightMilli));
            Assert.Throws<ProtocolException>(() => new LinkPolicy(0, false, false, null));
            Assert.Throws<ProtocolException>(() => new LinkPolicy(1, false, false, new[] { "a", "a" }), "a pseudonym banned twice");
            Assert.Throws<ProtocolException>(() => new LinkPolicy(1, false, false, new[] { "has space" }));
            Assert.Throws<ProtocolException>(() => new LinkPrepareRun("run:x", "m", new string[0], 4, 1000), "a run for nobody");
            Assert.Throws<ProtocolException>(() => new LinkPrepareRun("run:x", "m", new[] { "a", "b" }, 1, 1000), "room for fewer than the members");
            Assert.Throws<ProtocolException>(() => new LinkPrepareRun("run:x", "m", new[] { "a" }, ClusterLimits.MaxRunPlayers + 1, 1000));
            Assert.Throws<ProtocolException>(() => new LinkPrepareRun("run:x", "m", new[] { "a" }, 4, (uint)ClusterLimits.MaxDurationMs + 1));
            Assert.Throws<ProtocolException>(() => new LinkPrepareRun("run:x", new string('m', ClusterLimits.MaxRunKeyChars + 1), new[] { "a" }, 4, 1000));
            Assert.Throws<ProtocolException>(() => new LinkReleaseCharacter(g.CharacterId(), 0));
            Assert.Throws<ProtocolException>(() => new LinkReleaseCharacter("ABCDEF", 3));
            Assert.Throws<ProtocolException>(() => new LinkTransferResolved(g.Hex(32), g.CharacterId(), (TransferResolution)7));
            Assert.Throws<ProtocolException>(() => new LinkRunEnded("run:x", (RunEndKind)0));
            Assert.Throws<ProtocolException>(() => new LinkRunEnded("", RunEndKind.Completed));
            Assert.Throws<ProtocolException>(() => new LinkRunReady("not valid!"));
        }

        [Test]
        public void SectionTwoGatewayEventsAreCheckedByTheirKind()
        {
            string ch = new string('a', 32);
            string tr = new string('b', 32);
            Assert.Throws<ProtocolException>(() => new LinkGatewayEvent(1, LinkGatewayKind.Authenticated, "", "", "", "", 0, "", false), "authenticated needs a pseudonym");
            Assert.Throws<ProtocolException>(() => new LinkGatewayEvent(1, LinkGatewayKind.EnterWorld, "p", ch, "", "", 0, "", false), "enter needs a grant id");
            Assert.Throws<ProtocolException>(() => new LinkGatewayEvent(1, LinkGatewayKind.EnterWorld, "p", "", "", "", 5, "", false), "enter needs a character");
            Assert.Throws<ProtocolException>(() => new LinkGatewayEvent(1, LinkGatewayKind.Redeemed, "p", ch, "", "", 0, "", false), "redeemed needs a transfer");
            Assert.Throws<ProtocolException>(() => new LinkGatewayEvent(1, LinkGatewayKind.Redeemed, "", ch, tr, "", 0, "", false), "redeemed needs a pseudonym");
            Assert.Throws<ProtocolException>(() => new LinkGatewayEvent(1, LinkGatewayKind.EnterWorld, "p", ch, "", "run:1", 5, "", false), "only a Redeemed event names a run (spec O4)");
            Assert.Throws<ProtocolException>(() => new LinkGatewayEvent(1, LinkGatewayKind.Closed, "", "", "", "run:1", 0, "", false));
            Assert.Throws<ProtocolException>(() => new LinkGatewayEvent(1, (LinkGatewayKind)77, "p", ch, tr, "", 0, "", false));
            var ok = new LinkGatewayEvent(1, LinkGatewayKind.Redeemed, "p", ch, tr, "run:" + new string('c', 32), 0, "", false);
            Assert.AreEqual("run:" + new string('c', 32), ((LinkGatewayEvent)LinkCodec.Decode(LinkCodec.Encode(ok), LinkDirection.HubToNode)).RunId);
            var city = new LinkGatewayEvent(1, LinkGatewayKind.Redeemed, "p", ch, tr, "", 0, "", false);
            Assert.AreEqual("", ((LinkGatewayEvent)LinkCodec.Decode(LinkCodec.Encode(city), LinkDirection.HubToNode)).RunId);
        }

        [Test]
        public void SpecSectionOBodiesAreCheckedAsTheSpecSays()
        {
            var g = new LinkGen(11);
            // AllocateRun: share key and preset key are ids <= 64, 1..16 members; the request carries NO capacity (spec O8: the run's capacity is the hub's)
            Assert.DoesNotThrow(() => new RpcAllocateRun(new string('k', 64), new string('p', 64), g.Members(16)));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRun(new string('k', 65), "p", g.Members(1)));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRun("k", new string('p', 65), g.Members(1)));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRun("", "p", g.Members(1)));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRun("k", "", g.Members(1)));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRun("k k", "p", g.Members(1)), "a space is not an id character");
            Assert.Throws<ProtocolException>(() => new RpcAllocateRun("k", "p", new string[0]));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRun("k", "p", g.Members(17)), "more than 16 members");
            Assert.Throws<ProtocolException>(() => new RpcAllocateRun("k", "p", new[] { "a", "a" }), "the same member twice");
            // AllocateRun result: Ok = ids and no refusal, Refused = a reason and no ids
            Assert.Throws<ProtocolException>(() => new RpcAllocateRunResult(AllocateOutcome.Ok, AllocateRefusal.None, "", "n"));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRunResult(AllocateOutcome.Ok, AllocateRefusal.None, "run:1", ""));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRunResult(AllocateOutcome.Ok, AllocateRefusal.BadPreset, "run:1", "n"));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRunResult(AllocateOutcome.Refused, AllocateRefusal.None, "", ""));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRunResult(AllocateOutcome.Refused, AllocateRefusal.Budget, "run:1", "n"));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRunResult(AllocateOutcome.NoCapacity, AllocateRefusal.None, "run:1", ""));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRunResult(AllocateOutcome.Unknown, AllocateRefusal.Draining, "", ""));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRunResult((AllocateOutcome)0, AllocateRefusal.None, "", ""));
            Assert.Throws<ProtocolException>(() => new RpcAllocateRunResult((AllocateOutcome)5, AllocateRefusal.None, "", ""));
            // an AllocateRun answered with a database status that is not Ok has no body
            LinkResponse failed = LinkResponse.Executed(2, RpcOp.AllocateRun, DbStatus.Unavailable, null);
            Assert.AreEqual(DbStatus.Unavailable, ((LinkResponse)LinkCodec.Decode(LinkCodec.Encode(failed), LinkDirection.HubToNode)).Status);
            Assert.Throws<ProtocolException>(() => LinkResponse.Executed(2, RpcOp.AllocateRun, DbStatus.Ok, null), "Ok needs the outcome");

            // BeginTransfer: a node id XOR a role; the role is only City; a city destination has no run
            LinkToken t = g.Token();
            SaveSet set = g.SaveSet();
            Assert.DoesNotThrow(() => new RpcBeginTransfer(t, 3, set, "dungeon-1", "run:1"));
            Assert.DoesNotThrow(() => new RpcBeginTransfer(t, 3, set, "city-1", ""));
            Assert.DoesNotThrow(() => new RpcBeginTransfer(t, 3, set, "", "", LinkRole.City));
            Assert.Throws<ProtocolException>(() => new RpcBeginTransfer(t, 3, set, "", ""), "no destination at all");
            Assert.Throws<ProtocolException>(() => new RpcBeginTransfer(t, 3, set, "city-1", "", LinkRole.City), "a node id AND a role");
            Assert.Throws<ProtocolException>(() => new RpcBeginTransfer(t, 3, set, "", "run:1", LinkRole.City), "a role with a run");
            Assert.Throws<ProtocolException>(() => new RpcBeginTransfer(t, 3, set, "", "", LinkRole.Dungeon), "the hub never picks a dungeon for a node (that is AllocateRun)");
            Assert.Throws<ProtocolException>(() => new RpcBeginTransfer(t, 3, set, "", "", LinkRole.Zone));
            Assert.Throws<ProtocolException>(() => new RpcBeginTransfer(t, 3, set, "", "", LinkRole.All));
            Assert.Throws<ProtocolException>(() => new RpcBeginTransfer(t, 3, set, "", "", (LinkRole)0x80));
            // the result may name the run (only a dungeon destination)
            Assert.AreEqual("", new RpcBeginTransferResult(g.Hex(32), 1000, 3).RunId);
            Assert.Throws<ProtocolException>(() => new RpcBeginTransferResult(g.Hex(32), 1000, 3, "bad run"));
        }

        // ------------------------------------------------------------------ trailing bytes
        [Test]
        public void TrailingBytesAreRefusedForEveryMessage()
        {
            long faults = LinkCodec.UnexpectedDecodeFaults;
            var r = new Random(5);
            for (int seed = 1; seed <= 60; seed++)
                foreach (LinkOpcode op in LinkGen.Established)
                {
                    ClusterMessage m = new LinkGen(seed * 311 + (int)op).Message(op);
                    byte[] bytes = LinkCodec.Encode(m);
                    LinkDirection d = LinkOpcodes.Get(op).Direction;
                    var extras = new List<byte[]> { new byte[] { 0 }, new byte[] { 0xff }, new byte[] { 1, 2, 3 }, new byte[4096] };
                    extras.Add(bytes); // a whole second message glued to the first
                    var rnd = new byte[1 + r.Next(40)];
                    r.NextBytes(rnd);
                    extras.Add(rnd);
                    foreach (byte[] extra in extras)
                    {
                        byte[] longer = LinkTestKit.Concat(bytes, extra);
                        Assert.Throws<ProtocolException>(() => LinkCodec.Decode(longer, d), op + " + " + extra.Length + " trailing bytes");
                        Assert.IsFalse(LinkCodec.TryDecode(longer, d, out ClusterMessage got, out LinkDecodeError e));
                        Assert.IsNull(got);
                        Assert.AreEqual(LinkDecodeError.Malformed, e, op.ToString());
                    }
                }
            Assert.AreEqual(faults, LinkCodec.UnexpectedDecodeFaults);
        }

        // ------------------------------------------------------------------ truncation at every offset
        [Test]
        public void TruncationAtEveryOffsetIsAProtocolErrorNeverAnythingElse()
        {
            long faults = LinkCodec.UnexpectedDecodeFaults;
            long cuts = 0;
            for (int seed = 1; seed <= 25; seed++)
                foreach (LinkOpcode op in LinkGen.Established)
                {
                    ClusterMessage m = new LinkGen(seed * 401 + (int)op).Message(op);
                    byte[] full = LinkCodec.Encode(m);
                    LinkDirection d = LinkOpcodes.Get(op).Direction;
                    // a message that is long (an 8 KiB frame, a big character) is cut at every offset of its first 600 bytes and then every 37th byte, plus the last 40
                    for (int len = 0; len < full.Length; len++)
                    {
                        if (len > 600 && len < full.Length - 40 && len % 37 != 0)
                            continue;
                        var cut = new byte[len];
                        Array.Copy(full, cut, len);
                        cuts++;
                        try
                        {
                            LinkCodec.Decode(cut, d);
                            Assert.Fail(op + " seed " + seed + ": a message cut to " + len + " of " + full.Length + " bytes decoded");
                        }
                        catch (ProtocolException)
                        {
                            // expected: the ONLY exception type a decoder may throw
                        }
                        Assert.IsFalse(LinkCodec.TryDecode(cut, d, out ClusterMessage got, out LinkDecodeError e));
                        Assert.IsNull(got);
                        Assert.AreEqual(len == 0 ? LinkDecodeError.Empty : LinkDecodeError.Malformed, e, op + " cut at " + len);
                    }
                }
            Assert.Greater(cuts, 5000);
            Assert.AreEqual(faults, LinkCodec.UnexpectedDecodeFaults, "a truncated message never causes a fault that is not a protocol error");
        }

        [Test]
        public void TruncationNeverAllocatesBeyondTheCaps()
        {
            if (LinkTestKit.AllocatedBytes() < 0)
                Assert.Ignore("this runtime cannot measure allocation");
            long worst = 0;
            string worstWhat = "";
            for (int seed = 1; seed <= 12; seed++)
                foreach (LinkOpcode op in LinkGen.Established)
                {
                    byte[] full = LinkCodec.Encode(new LinkGen(seed * 53 + (int)op).Message(op));
                    LinkDirection d = LinkOpcodes.Get(op).Direction;
                    for (int len = 1; len < full.Length; len += Math.Max(1, full.Length / 60))
                    {
                        var cut = new byte[len];
                        Array.Copy(full, cut, len);
                        long before = LinkTestKit.AllocatedBytes();
                        LinkCodec.TryDecode(cut, d, out _, out _);
                        long used = LinkTestKit.AllocatedBytes() - before;
                        long bound = 64 * 1024 + 16L * len;
                        if (used > worst)
                        {
                            worst = used;
                            worstWhat = op + " cut at " + len + " of " + full.Length;
                        }
                        Assert.LessOrEqual(used, bound, op + " cut at " + len + " allocated " + used + " bytes");
                    }
                }
            TestContext.Out.WriteLine("worst allocation while refusing a truncated message: " + worst + " bytes (" + worstWhat + ")");
        }

        // ------------------------------------------------------------------ hostile, hand-made inputs
        private static byte[] Var(ulong v)
        {
            var o = new List<byte>();
            LinkTestKit.VarUInt(o, v);
            return o.ToArray();
        }

        private static byte[] Op(LinkOpcode op, params byte[][] parts) => LinkTestKit.Msg(op, parts);

        private static byte[] Zeros(int n) => new byte[n];

        private static void AssertRefused(byte[] data, LinkDirection d, string why, long allocationBound = 128 * 1024)
        {
            long faults = LinkCodec.UnexpectedDecodeFaults;
            long before = LinkTestKit.AllocatedBytes();
            bool ok = LinkCodec.TryDecode(data, d, out ClusterMessage m, out LinkDecodeError e);
            long used = before < 0 ? 0 : LinkTestKit.AllocatedBytes() - before;
            Assert.IsFalse(ok, why);
            Assert.IsNull(m);
            Assert.AreEqual(faults, LinkCodec.UnexpectedDecodeFaults, why + ": a fault that is not a protocol error");
            Assert.LessOrEqual(used, allocationBound, why + ": allocated " + used + " bytes before refusing");
            Assert.Throws<ProtocolException>(() => LinkCodec.Decode(data, d), why);
            Assert.AreNotEqual(LinkDecodeError.None, e);
        }

        [Test]
        public void HugeCountsAreRefusedBeforeAnythingIsAllocated()
        {
            string inc = new string('a', 32);
            // NodeReport: incarnation, generation, then a session count that is absurd
            byte[] head = LinkTestKit.Concat(LinkTestKit.Str(inc), LinkTestKit.U64(1));
            foreach (ulong count in new[] { 4097UL, 1UL << 20, 1UL << 31, 1UL << 32, ulong.MaxValue / 2, ulong.MaxValue })
                AssertRefused(Op(LinkOpcode.NodeReport, head, Var(count), Zeros(64)), LinkDirection.NodeToHub, "NodeReport sessions count " + count);
            // a count the message cannot hold even at the smallest item is refused BEFORE the list is allocated (a list of 4096 would be 32 KiB)
            AssertRefused(Op(LinkOpcode.NodeReport, head, Var(4096), Zeros(100)), LinkDirection.NodeToHub, "4096 sessions in 100 bytes", 12 * 1024);
            // runs
            AssertRefused(Op(LinkOpcode.NodeReport, head, Var(0), Var(257), Zeros(64)), LinkDirection.NodeToHub, "257 runs");
            AssertRefused(Op(LinkOpcode.NodeReport, head, Var(0), Var(ulong.MaxValue), Zeros(64)), LinkDirection.NodeToHub, "an endless run count");
            // Policy: banned list
            byte[] policyHead = LinkTestKit.Concat(LinkTestKit.U64(1), new byte[] { 0, 0 });
            AssertRefused(Op(LinkOpcode.Policy, policyHead, Var(1025), Zeros(4000)), LinkDirection.HubToNode, "1025 banned");
            AssertRefused(Op(LinkOpcode.Policy, policyHead, Var(1UL << 40), Zeros(40)), LinkDirection.HubToNode, "2^40 banned");
            // PrepareRun members
            byte[] prep = LinkTestKit.Concat(LinkTestKit.Str("run:1"), LinkTestKit.Str("mode"));
            AssertRefused(Op(LinkOpcode.PrepareRun, prep, Var(17), Zeros(200)), LinkDirection.HubToNode, "17 members");
            AssertRefused(Op(LinkOpcode.PrepareRun, prep, Var(1UL << 33), Zeros(8)), LinkDirection.HubToNode, "2^33 members");
            // SaveMany: more than 8 items, or an absurd count
            LinkToken t = new LinkGen(3).Token();
            byte[] reqHead(ulong id, RpcOp op, string lane) => LinkTestKit.Concat(LinkTestKit.U64(id), LinkTestKit.U32(1000), new[] { (byte)op }, LinkTestKit.Str(lane), LinkTestKit.U64(0));
            AssertRefused(Op(LinkOpcode.Request, reqHead(5, RpcOp.SaveMany, ""), Var(9), Zeros(1000)), LinkDirection.NodeToHub, "SaveMany of 9");
            AssertRefused(Op(LinkOpcode.Request, reqHead(5, RpcOp.SaveMany, ""), Var(ulong.MaxValue), Zeros(1000)), LinkDirection.NodeToHub, "SaveMany of 2^64-1");
            AssertRefused(Op(LinkOpcode.Request, reqHead(5, RpcOp.SaveMany, ""), Var(0)), LinkDirection.NodeToHub, "SaveMany of nothing");
            // Save with a section count above the policy (16) and a section text that claims more than the section cap
            byte[] saveHead = LinkTestKit.Concat(reqHead(5, RpcOp.Save, t.CharacterId), LinkTestKit.Str(t.CharacterId), LinkTestKit.Str("city"), LinkTestKit.U64(1), LinkTestKit.U64(0), LinkTestKit.Str(new string('n', 8)));
            AssertRefused(Op(LinkOpcode.Request, saveHead, Var(17), Zeros(2000)), LinkDirection.NodeToHub, "17 sections in a save");
            AssertRefused(Op(LinkOpcode.Request, saveHead, Var(1), LinkTestKit.Str("inventory"), new byte[] { 1 }, Var(ClusterLimits.MaxSectionBytes + 1UL), Zeros(300)), LinkDirection.NodeToHub, "a section one byte over the cap");
            AssertRefused(Op(LinkOpcode.Request, saveHead, Var(1), LinkTestKit.Str("inventory"), new byte[] { 1 }, Var(int.MaxValue), Zeros(300)), LinkDirection.NodeToHub, "a section that claims 2 GiB");
            AssertRefused(Op(LinkOpcode.Request, saveHead, Var(1), LinkTestKit.Str("inventory"), new byte[] { 1 }, Var(ulong.MaxValue), Zeros(300)), LinkDirection.NodeToHub, "a section that claims 2^64-1 bytes");
            // a section that is allowed by the cap but longer than the message: refused without allocating the claimed size
            AssertRefused(Op(LinkOpcode.Request, saveHead, Var(1), LinkTestKit.Str("inventory"), new byte[] { 1 }, Var(ClusterLimits.MaxSectionBytes), Zeros(300)), LinkDirection.NodeToHub, "a section longer than the message");
        }

        [Test]
        public void OversizedFieldsAndBadVarintsAreRefused()
        {
            // client frames: the frame cap is the secure channel's plaintext maximum
            byte[] key = LinkTestKit.U64(1);
            AssertRefused(Op(LinkOpcode.ClientFrame, key, Var(ClusterLimits.MaxClientFrameBytes + 1UL), Zeros(ClusterLimits.MaxClientFrameBytes + 1)), LinkDirection.NodeToHub, "a client frame over the cap");
            AssertRefused(Op(LinkOpcode.ClientFrame, key, Var(0)), LinkDirection.NodeToHub, "an empty client frame");
            AssertRefused(Op(LinkOpcode.ClientFrame, key, Var(1UL << 62), Zeros(10)), LinkDirection.NodeToHub, "a client frame of 2^62");
            AssertRefused(Op(LinkOpcode.ToClient, key, Var(ClusterLimits.MaxToClientFrameBytes + 1UL), Zeros(ClusterLimits.MaxToClientFrameBytes + 1)), LinkDirection.HubToNode, "a relayed frame over the cap");
            Assert.IsTrue(LinkCodec.TryDecode(Op(LinkOpcode.ClientFrame, key, Var(ClusterLimits.MaxClientFrameBytes), Zeros(ClusterLimits.MaxClientFrameBytes)), LinkDirection.NodeToHub, out _, out _), "a frame of exactly the cap is fine");
            // varints
            var endless = new byte[12];
            for (int i = 0; i < endless.Length; i++)
                endless[i] = 0x80;
            AssertRefused(Op(LinkOpcode.CloseRun, endless), LinkDirection.HubToNode, "a varint that never ends");
            AssertRefused(Op(LinkOpcode.CloseRun, new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x7f }, Zeros(8)), LinkDirection.HubToNode, "a varint above 64 bits");
            // booleans, enumerations, keys
            AssertRefused(Op(LinkOpcode.EnterResult, key, new byte[] { 2 }, Var(0)), LinkDirection.NodeToHub, "the boolean 2");
            AssertRefused(Op(LinkOpcode.Shutdown, new byte[] { 0 }), LinkDirection.HubToNode, "shutdown reason 0");
            AssertRefused(Op(LinkOpcode.Shutdown, new byte[] { 6 }), LinkDirection.HubToNode, "shutdown reason 6");
            AssertRefused(Op(LinkOpcode.WorldLeft, LinkTestKit.U64(0)), LinkDirection.NodeToHub, "connKey 0");
            AssertRefused(Op(LinkOpcode.WorldLeft, LinkTestKit.U64(ulong.MaxValue)), LinkDirection.NodeToHub, "connKey above long.MaxValue");
            AssertRefused(Op(LinkOpcode.WorldLeft, LinkTestKit.U64((ulong)long.MaxValue + 1)), LinkDirection.NodeToHub, "connKey 2^63");
            Assert.IsTrue(LinkCodec.TryDecode(Op(LinkOpcode.WorldLeft, LinkTestKit.U64((ulong)long.MaxValue)), LinkDirection.NodeToHub, out _, out _));
            AssertRefused(Op(LinkOpcode.ClientViolation, key, LinkTestKit.Str("why"), new byte[] { 0x27, 0x11 }), LinkDirection.NodeToHub, "weight 10001");
            // the message as a whole
            AssertRefused(new byte[0], LinkDirection.NodeToHub, "an empty message");
            AssertRefused(new byte[ClusterLimits.MaxMessageBytes + 1], LinkDirection.NodeToHub, "a message over MaxMessageBytes", 4096);
            Assert.AreEqual(LinkDecodeError.TooLarge, Decode(new byte[ClusterLimits.MaxMessageBytes + 1], LinkDirection.NodeToHub));
            Assert.AreEqual(LinkDecodeError.Empty, Decode(null, LinkDirection.NodeToHub));
            // the range arguments of the core are checked too
            Assert.IsFalse(LinkCodec.TryDecodeDirectionOnly(new byte[10], -1, 5, LinkDirection.NodeToHub, null, out _, out LinkDecodeError e1));
            Assert.AreEqual(LinkDecodeError.Empty, e1);
            Assert.IsFalse(LinkCodec.TryDecodeDirectionOnly(new byte[10], 8, 5, LinkDirection.NodeToHub, null, out _, out LinkDecodeError e2));
            Assert.AreEqual(LinkDecodeError.Empty, e2);
            Assert.IsFalse(LinkCodec.TryDecodeDirectionOnly(new byte[10], 11, 0, LinkDirection.NodeToHub, null, out _, out _));
            Assert.Throws<ProtocolException>(() => LinkCodec.Encode(null));
        }

        private static LinkDecodeError Decode(byte[] data, LinkDirection d)
        {
            LinkCodec.TryDecode(data, d, out _, out LinkDecodeError e);
            return e;
        }

        [Test]
        public void TextThatIsNotPrintableOrNotUtf8IsRefusedAndNeverEchoed()
        {
            byte[] key = LinkTestKit.U64(1);
            string canary = "CANARY-7f3a91";
            var bad = new List<string>
            {
                "ab\u0001cd", "ab\ncd", "ab\u007fcd", "a\u0085b", "a\u200bb", "a\u202eb", "a\u2066b", "a\ufeffb", "a\u00adb", "a\u2028b",
            };
            foreach (string text in bad)
                AssertRefused(Op(LinkOpcode.EnterResult, key, new byte[] { 1 }, LinkTestKit.Str(text)), LinkDirection.NodeToHub, "unprintable text " + (int)text[1]);
            // invalid UTF-8: a lone continuation byte, an overlong sequence, a UTF-16 surrogate encoded in UTF-8, a truncated sequence
            foreach (byte[] raw in new[] { new byte[] { 0x80 }, new byte[] { 0xc0, 0xaf }, new byte[] { 0xed, 0xa0, 0x80 }, new byte[] { 0xe2, 0x82 }, new byte[] { 0xf5, 0x80, 0x80, 0x80 } })
                AssertRefused(Op(LinkOpcode.EnterResult, key, new byte[] { 1 }, Var((ulong)raw.Length), raw), LinkDirection.NodeToHub, "invalid UTF-8 " + Hexof(raw));
            // identifier text: spaces, a path separator, a non-ASCII letter, too long
            foreach (string id in new[] { "has space", "a/b", "caf\u00e9", new string('x', 65), "tab\tx" })
                AssertRefused(Op(LinkOpcode.CloseRun, LinkTestKit.Str(id)), LinkDirection.HubToNode, "bad id");
            AssertRefused(Op(LinkOpcode.CloseRun, LinkTestKit.Str("")), LinkDirection.HubToNode, "an empty id");
            // the hex ids are exactly 32 LOWER-CASE hexadecimal digits
            foreach (string hex in new[] { new string('A', 32), new string('a', 31), new string('a', 33), new string('g', 32), "", new string('a', 31) + " " })
                AssertRefused(Op(LinkOpcode.ReleaseCharacter, LinkTestKit.Str(hex), LinkTestKit.U64(1)), LinkDirection.HubToNode, "a bad character id");
            // nothing a decoder says contains the hostile value
            foreach (string probe in new[] { canary + "\n", canary + "\u202e" })
            {
                try
                {
                    LinkCodec.Decode(Op(LinkOpcode.EnterResult, key, new byte[] { 1 }, LinkTestKit.Str(probe)), LinkDirection.NodeToHub);
                    Assert.Fail("the text must be refused");
                }
                catch (ProtocolException e)
                {
                    StringAssert.DoesNotContain(canary, e.Message, "an exception message must not echo hostile content");
                }
            }
            foreach (LinkDecodeError e in Enum.GetValues(typeof(LinkDecodeError)))
                StringAssert.DoesNotContain(canary, LinkCodec.Describe(e));
        }

        [Test]
        public void ConstructorsNeverEchoHostileContentInTheirExceptions()
        {
            string canary = "CANARY-5d1e";
            string badText = canary + "\n";          // not printable
            string badId = canary + " x";           // not an identifier
            string badHex = canary.ToUpperInvariant(); // not 32 hex digits
            string ch = new string('a', 32);
            var run = new List<string> { "a" };
            var actions = new List<KeyValuePair<string, Action>>
            {
                new KeyValuePair<string, Action>("enter result reason", () => new LinkEnterResult(1, (LinkEnterReason)200)),
                new KeyValuePair<string, Action>("claimed ip", () => new LinkClientOpen(1, badText)),
                new KeyValuePair<string, Action>("violation reason", () => new LinkClientViolation(1, badText, 1)),
                new KeyValuePair<string, Action>("gateway reason", () => new LinkGatewayEvent(1, LinkGatewayKind.Kick, "", "", "", "", 0, badText, false)),
                new KeyValuePair<string, Action>("gateway pseudonym", () => new LinkGatewayEvent(1, LinkGatewayKind.Kick, badId, "", "", "", 0, "", false)),
                new KeyValuePair<string, Action>("gateway character", () => new LinkGatewayEvent(1, LinkGatewayKind.Kick, "", badHex, "", "", 0, "", false)),
                new KeyValuePair<string, Action>("run id", () => new LinkCloseRun(badId)),
                new KeyValuePair<string, Action>("prepare mode", () => new LinkPrepareRun("run:1", badId, run, 4, 10)),
                new KeyValuePair<string, Action>("prepare member", () => new LinkPrepareRun("run:1", "m", new[] { badId }, 4, 10)),
                new KeyValuePair<string, Action>("policy banned", () => new LinkPolicy(1, false, false, new[] { badId })),
                new KeyValuePair<string, Action>("release character", () => new LinkReleaseCharacter(badHex, 1)),
                new KeyValuePair<string, Action>("report detail", () => new RpcReport(ReportKind.Info, "", badText)),
                new KeyValuePair<string, Action>("report character", () => new RpcReport(ReportKind.Info, badHex, "")),
                new KeyValuePair<string, Action>("acquire realm", () => new RpcAcquireLease(ch, badId)),
                new KeyValuePair<string, Action>("allocate share key", () => new RpcAllocateRun(badId, "p", run)),
                new KeyValuePair<string, Action>("token realm", () => new LinkToken(ch, badId, 1)),
                new KeyValuePair<string, Action>("character name", () => new LinkCharacter(ch, "p", badText, 5, 1, "", "", null, null, null, null)),
                new KeyValuePair<string, Action>("voided lease", () => new LinkGrant(new LinkCharacter(ch, "p", "N", 5, 1, "", "", new LinkLease(new HostRef("n", 1, "c"), 1, LeaseState.Active, 10), null, null, null), badText)),
                new KeyValuePair<string, Action>("save nonce", () => new RpcSave(new LinkToken(ch, "city", 1), 1, new SaveSet { Nonce = badId })),
                new KeyValuePair<string, Action>("section name", () => new RpcSave(new LinkToken(ch, "city", 1), 1, new SaveSet { Nonce = "n", Sections = { { badId, "x" } } })),
                new KeyValuePair<string, Action>("save text", () => new RpcSave(new LinkToken(ch, "city", 1), 1, new SaveSet { Nonce = "n", Sections = { { "wallet", "bad\ud800" + canary } } })),
            };
            foreach (KeyValuePair<string, Action> a in actions)
            {
                ProtocolException e = Assert.Throws<ProtocolException>(() => a.Value(), a.Key);
                StringAssert.DoesNotContain(canary, e.Message, a.Key + ": the exception message echoes hostile content");
                StringAssert.DoesNotContain(canary.ToUpperInvariant(), e.Message.ToUpperInvariant(), a.Key);
            }
        }

        [Test]
        public void RequestEnvelopeAbuseIsRefused()
        {
            var g = new LinkGen(88);
            string ch = g.CharacterId();
            byte[] Req(ulong id, uint deadline, byte op, string lane, ulong acked, params byte[][] body) =>
                Op(LinkOpcode.Request, LinkTestKit.U64(id), LinkTestKit.U32(deadline), new[] { op }, LinkTestKit.Str(lane), LinkTestKit.U64(acked), LinkTestKit.Concat(body));
            byte[] getHeader = LinkTestKit.Str(ch);
            Assert.IsTrue(LinkCodec.TryDecode(Req(5, 1000, (byte)RpcOp.GetCharacterHeader, ch, 0, getHeader), LinkDirection.NodeToHub, out ClusterMessage ok, out _), "the reference request is valid");
            Assert.AreEqual(5UL, ((LinkRequest)ok).RequestId);
            AssertRefused(Req(0, 1000, (byte)RpcOp.GetCharacterHeader, ch, 0, getHeader), LinkDirection.NodeToHub, "request id 0");
            AssertRefused(Req(5, 1000, (byte)RpcOp.GetCharacterHeader, ch, 5, getHeader), LinkDirection.NodeToHub, "ackedUpTo == requestId");
            AssertRefused(Req(5, 1000, (byte)RpcOp.GetCharacterHeader, ch, ulong.MaxValue, getHeader), LinkDirection.NodeToHub, "ackedUpTo above requestId");
            AssertRefused(Req(5, (uint)ClusterLimits.MaxRequestDeadlineMs + 1, (byte)RpcOp.GetCharacterHeader, ch, 0, getHeader), LinkDirection.NodeToHub, "a deadline beyond the maximum");
            AssertRefused(Req(5, uint.MaxValue, (byte)RpcOp.GetCharacterHeader, ch, 0, getHeader), LinkDirection.NodeToHub, "a deadline of 4 billion ms");
            AssertRefused(Req(5, 1000, 0, ch, 0, getHeader), LinkDirection.NodeToHub, "operation 0");
            AssertRefused(Req(5, 1000, 12, ch, 0, getHeader), LinkDirection.NodeToHub, "operation 12 (not defined)");
            AssertRefused(Req(5, 1000, 255, ch, 0, getHeader), LinkDirection.NodeToHub, "operation 255");
            AssertRefused(Req(5, 1000, (byte)RpcOp.GetCharacterHeader, "", 0, getHeader), LinkDirection.NodeToHub, "a character operation without its lane key");
            AssertRefused(Req(5, 1000, (byte)RpcOp.GetCharacterHeader, g.CharacterId(), 0, getHeader), LinkDirection.NodeToHub, "a lane key that is not the body's character");
            AssertRefused(Req(5, 1000, (byte)RpcOp.GetCharacterHeader, new string('a', 65), 0, getHeader), LinkDirection.NodeToHub, "a lane key over the cap");
            // SaveMany and Report run without a lane key
            var items = new List<LinkSaveItem> { g.SaveItem() };
            byte[] many = LinkCodec.Encode(new LinkRequest(7, 1000, 0, new RpcSaveMany(items)));
            Assert.IsTrue(LinkCodec.TryDecode(many, LinkDirection.NodeToHub, out _, out _));
            var report = new RpcReport(ReportKind.Info, "", "hello");
            byte[] bodyOnly = LinkCodec.Encode(new LinkRequest(8, 1000, 0, report));
            Assert.IsTrue(LinkCodec.TryDecode(bodyOnly, LinkDirection.NodeToHub, out _, out _));
            AssertRefused(Req(8, 1000, (byte)RpcOp.Report, ch, 0, LinkTestKit.Concat(new byte[] { 5 }, LinkTestKit.Str(""), LinkTestKit.Str("hello"))), LinkDirection.NodeToHub, "a lane key on an operation that has none");
            AssertRefused(Req(8, 1000, (byte)RpcOp.Report, "", 0, LinkTestKit.Concat(new byte[] { 0 }, LinkTestKit.Str(""), LinkTestKit.Str("hello"))), LinkDirection.NodeToHub, "report kind 0");
            AssertRefused(Req(8, 1000, (byte)RpcOp.Report, "", 0, LinkTestKit.Concat(new byte[] { 6 }, LinkTestKit.Str(""), LinkTestKit.Str("hello"))), LinkDirection.NodeToHub, "report kind 6");
            AssertRefused(Req(8, 1000, (byte)RpcOp.Report, "", 0, LinkTestKit.Concat(new byte[] { 1 }, LinkTestKit.Str(""), LinkTestKit.Str(new string('x', ClusterLimits.MaxReportDetailChars + 1)))), LinkDirection.NodeToHub, "report detail over 256 characters");
        }

        [Test]
        public void ResponseAbuseIsRefused()
        {
            byte[] Resp(ulong id, byte op, byte outcome, byte status, byte refuse, params byte[][] body) =>
                Op(LinkOpcode.Response, LinkTestKit.U64(id), new[] { op, outcome, status, refuse }, LinkTestKit.Concat(body));
            Assert.IsTrue(LinkCodec.TryDecode(Resp(5, (byte)RpcOp.Report, 1, 0, 0), LinkDirection.HubToNode, out _, out _), "the reference response is valid");
            AssertRefused(Resp(0, (byte)RpcOp.Report, 1, 0, 0), LinkDirection.HubToNode, "id 0");
            AssertRefused(Resp(5, 0, 1, 0, 0), LinkDirection.HubToNode, "op 0");
            AssertRefused(Resp(5, 99, 1, 0, 0), LinkDirection.HubToNode, "op 99");
            AssertRefused(Resp(5, (byte)RpcOp.Report, 0, 0, 0), LinkDirection.HubToNode, "outcome 0");
            AssertRefused(Resp(5, (byte)RpcOp.Report, 7, 0, 0), LinkDirection.HubToNode, "outcome 7");
            AssertRefused(Resp(5, (byte)RpcOp.Report, 1, 17, 0), LinkDirection.HubToNode, "status 17 (not a status)");
            AssertRefused(Resp(5, (byte)RpcOp.Report, 1, 255, 0), LinkDirection.HubToNode, "status 255");
            AssertRefused(Resp(5, (byte)RpcOp.Report, 1, 0, 9), LinkDirection.HubToNode, "refusal 9");
            AssertRefused(Resp(5, (byte)RpcOp.Report, 1, 0, 1), LinkDirection.HubToNode, "a refusal reason on an executed response");
            AssertRefused(Resp(5, (byte)RpcOp.Report, 6, 0, 0), LinkDirection.HubToNode, "Refused without a reason");
            AssertRefused(Resp(5, (byte)RpcOp.Report, 2, 7, 0), LinkDirection.HubToNode, "NotExecuted with a failure status");
            AssertRefused(Resp(5, (byte)RpcOp.Save, 1, 0, 0), LinkDirection.HubToNode, "Save Ok without its result");
            AssertRefused(Resp(5, (byte)RpcOp.Save, 1, 0, 0, LinkTestKit.U64(0), LinkTestKit.U32(1)), LinkDirection.HubToNode, "Save result with version 0");
            AssertRefused(Resp(5, (byte)RpcOp.RenewLease, 1, 0, 0, LinkTestKit.U32((uint)ClusterLimits.MaxDurationMs + 1)), LinkDirection.HubToNode, "a lease that lives more than a day");
            // SaveMany that failed names the item (-1 = none in particular .. 7)
            Assert.IsTrue(LinkCodec.TryDecode(Resp(5, (byte)RpcOp.SaveMany, 1, 7, 0, new byte[] { 0xff, 0xff, 0xff, 0xff }), LinkDirection.HubToNode, out _, out _), "failed index -1");
            Assert.IsTrue(LinkCodec.TryDecode(Resp(5, (byte)RpcOp.SaveMany, 1, 7, 0, LinkTestKit.U32(7)), LinkDirection.HubToNode, out _, out _), "failed index 7");
            AssertRefused(Resp(5, (byte)RpcOp.SaveMany, 1, 7, 0, new byte[] { 0xff, 0xff, 0xff, 0xfe }), LinkDirection.HubToNode, "failed index -2");
            AssertRefused(Resp(5, (byte)RpcOp.SaveMany, 1, 7, 0, LinkTestKit.U32(8)), LinkDirection.HubToNode, "failed index 8");
            AssertRefused(Resp(5, (byte)RpcOp.SaveMany, 1, 7, 0), LinkDirection.HubToNode, "a failed SaveMany without its index");
        }

        // ------------------------------------------------------------------ maximal messages
        [Test]
        public void TheBiggestLegalMessagesRoundTripAndStayInsideTheMessageCap()
        {
            string big = new string('a', ClusterLimits.MaxSectionBytes);
            var g = new LinkGen(1);

            // a maximal save: two sections of 256 KiB
            var set = new SaveSet { Nonce = g.Hex(32) };
            set.Sections["inventory"] = big;
            set.Sections["wallet"] = big;
            var save = new LinkRequest(3, 1000, 0, new RpcSave(g.Token(), 5, set));
            byte[] bytes = LinkCodec.Encode(save);
            Assert.Less(bytes.Length, ClusterLimits.MaxMessageBytes);
            LinkDeep.AssertEqual(save, LinkCodec.Decode(bytes, LinkDirection.NodeToHub));

            // a save of one byte more than the per-save cap is refused on both ends
            set.Sections["profile"] = "x";
            Assert.Throws<ProtocolException>(() => new RpcSave(g.Token(), 5, set));

            // SaveMany of eight saves close to the cap in total
            var items = new List<LinkSaveItem>();
            string part = new string('b', 240 * 1024);
            for (int i = 0; i < ClusterLimits.MaxSaveManyItems; i++)
            {
                var s = new SaveSet { Nonce = g.Hex(32) };
                s.Sections["inventory"] = part;
                s.Sections["wallet"] = new string('c', 200 * 1024);
                items.Add(new LinkSaveItem(g.Token(), i, s));
            }
            var many = new LinkRequest(4, 2000, 1, new RpcSaveMany(items));
            byte[] manyBytes = LinkCodec.Encode(many);
            Assert.LessOrEqual(manyBytes.Length, ClusterLimits.MaxMessageBytes);
            Assert.Greater(manyBytes.Length, 3 * 1024 * 1024);
            LinkDeep.AssertEqual(many, LinkCodec.Decode(manyBytes, LinkDirection.NodeToHub));

            // eight saves of the full per-save cap exceed the SaveMany cap: refused when built and when read
            var tooMany = new List<LinkSaveItem>();
            for (int i = 0; i < ClusterLimits.MaxSaveManyItems; i++)
            {
                var s = new SaveSet { Nonce = g.Hex(32) };
                s.Sections["inventory"] = big;
                s.Sections["wallet"] = big;
                tooMany.Add(new LinkSaveItem(g.Token(), i, s));
            }
            Assert.Throws<ProtocolException>(() => new RpcSaveMany(tooMany));
            var w = new FrameWriter(64);
            w.U64(4).U32(2000).U8((byte)RpcOp.SaveMany).String("", 64).U64(1).VarUInt((ulong)tooMany.Count);
            foreach (LinkSaveItem i in tooMany)
                i.Write(w);
            byte[] hostile = LinkTestKit.Concat(new byte[] { (byte)LinkOpcode.Request }, w.ToArray());
            AssertRefused(hostile, LinkDirection.NodeToHub, "a trade over the byte budget (here already over the message cap)", 3 * 1024 * 1024);
            // the same trade handed straight to the body reader (no message cap in front of it): the byte budget of the trade refuses it, before the last items are allocated
            var bodyOnly = new FrameWriter(64);
            bodyOnly.VarUInt((ulong)tooMany.Count);
            foreach (LinkSaveItem i in tooMany)
                i.Write(bodyOnly);
            byte[] body = bodyOnly.ToArray();
            Assert.Throws<ProtocolException>(() => RpcBodies.Read(RpcOp.SaveMany, new FrameReader(body)), "the trade budget");
        }

        [Test]
        public void AWholeCharacterOfTheMaximumSizeFitsOneResponse()
        {
            var g = new LinkGen(2);
            long version = 100;
            var sections = new List<SectionData>();
            string names = "card profile progression vitals inventory wallet location knowledge injuries runes";
            int per = ClusterLimits.MaxRecordBytes / 10;
            foreach (string n in names.Split(' '))
                sections.Add(new SectionData { Name = n, Data = new string('z', per), Version = 7 });
            var lease = new LinkLease(g.Host(), 5, LeaseState.Active, 45_000);
            var c = new LinkCharacter(g.CharacterId(), "pseud", "Name", version, 5, g.Hex(32), "", lease, null, null, sections);
            var grant = new LinkGrant(c, "");
            LinkResponse r = LinkResponse.Executed(9, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(grant));
            byte[] bytes = LinkCodec.Encode(r);
            Assert.Less(bytes.Length, ClusterLimits.MaxMessageBytes);
            Assert.Greater(bytes.Length, ClusterLimits.MaxRecordBytes - 1000);
            LinkDeep.AssertEqual(r, LinkCodec.Decode(bytes, LinkDirection.HubToNode));
            // one more byte of section text than the record cap is refused when built
            sections[0] = new SectionData { Name = "card", Data = new string('z', per + 100), Version = 7 };
            Assert.Throws<ProtocolException>(() => new LinkCharacter(g.CharacterId(), "pseud", "Name", version, 5, "", "", lease, null, null, sections));
        }

        [Test]
        public void TheLargestVariableSizedMessagesFitTheMessageCapAndRoundTrip()
        {
            var g = new LinkGen(3);
            // a report at every cap: 4096 sessions, 256 runs of 16 members with 64-character pseudonyms
            var sessions = new List<LinkSessionInfo>();
            for (int i = 1; i <= ClusterLimits.MaxReportSessions; i++)
                sessions.Add(new LinkSessionInfo(i, g.CharacterId(), LinkSessionState.Active, i));
            var runs = new List<LinkRunInfo>();
            for (int i = 0; i < ClusterLimits.MaxReportRuns; i++)
            {
                var members = new List<string>();
                for (int k = 0; k < ClusterLimits.MaxRunMembers; k++)
                    members.Add(("m" + i + "-" + k).PadRight(ClusterLimits.MaxIdChars, 'x'));
                runs.Add(new LinkRunInfo(("run:" + i).PadRight(ClusterLimits.MaxRunIdChars, 'r'), RunState.Active, members));
            }
            var report = new LinkNodeReport(g.Hex(32), 5, sessions, runs, new LinkCapacity(100, 10));
            byte[] rb = LinkCodec.Encode(report);
            Assert.Less(rb.Length, ClusterLimits.MaxMessageBytes);
            TestContext.Out.WriteLine("largest NodeReport: " + rb.Length + " bytes");
            LinkDeep.AssertEqual(report, LinkCodec.Decode(rb, LinkDirection.NodeToHub));

            // a policy with 1024 banned pseudonyms
            var banned = new List<string>();
            for (int i = 0; i < ClusterLimits.MaxBannedPseudonyms; i++)
                banned.Add(("b" + i).PadRight(ClusterLimits.MaxIdChars, 'y'));
            var policy = new LinkPolicy(9, true, true, banned);
            byte[] pb = LinkCodec.Encode(policy);
            Assert.Less(pb.Length, ClusterLimits.MaxMessageBytes);
            TestContext.Out.WriteLine("largest Policy: " + pb.Length + " bytes");
            LinkDeep.AssertEqual(policy, LinkCodec.Decode(pb, LinkDirection.HubToNode));

            // a report one item over each cap is refused by the constructor
            sessions.Add(new LinkSessionInfo(ClusterLimits.MaxReportSessions + 1, g.CharacterId(), LinkSessionState.Active, 1));
            Assert.Throws<ProtocolException>(() => new LinkNodeReport(g.Hex(32), 5, sessions, runs, new LinkCapacity(1, 1)));
            banned.Add("one-more");
            Assert.Throws<ProtocolException>(() => new LinkPolicy(9, true, true, banned));
            // the same character twice, or the same connection twice, in one report
            var dup = new List<LinkSessionInfo> { new LinkSessionInfo(1, new string('a', 32), LinkSessionState.Active, 1), new LinkSessionInfo(2, new string('a', 32), LinkSessionState.Active, 1) };
            Assert.Throws<ProtocolException>(() => new LinkNodeReport(g.Hex(32), 5, dup, null, new LinkCapacity(1, 1)), "a character on two connections");
            var dupKey = new List<LinkSessionInfo> { new LinkSessionInfo(1, new string('a', 32), LinkSessionState.Active, 1), new LinkSessionInfo(1, new string('b', 32), LinkSessionState.Active, 1) };
            Assert.Throws<ProtocolException>(() => new LinkNodeReport(g.Hex(32), 5, dupKey, null, new LinkCapacity(1, 1)), "a connection key twice");
        }

        // ------------------------------------------------------------------ seeded structure-aware fuzz
        private const int FuzzInputsPerFamily = 200_000;

        private static string Hexed(byte[] b) => b.Length <= 400 ? Hexof(b) : Hexof(Slice(b, 400)) + "...(" + b.Length + " bytes)";

        private static byte[] Slice(byte[] b, int n)
        {
            var o = new byte[n];
            Array.Copy(b, o, n);
            return o;
        }

        /// <summary>Decodes a fuzzed input and checks the decoder's contract; returns true when it decoded.</summary>
        private static bool CheckLinkInput(byte[] input, LinkDirection d, int seed, int iteration, string family)
        {
            string where = family + " seed " + seed + " iteration " + iteration + " input " + Hexed(input);
            long faults = LinkCodec.UnexpectedDecodeFaults;
            bool ok;
            ClusterMessage m;
            LinkDecodeError e;
            try
            {
                ok = LinkCodec.TryDecodeDirectionOnly(input, 0, input.Length, d, null, out m, out e);
            }
            catch (Exception ex)
            {
                Assert.Fail(where + ": TryDecode threw " + ex.GetType().Name);
                return false;
            }
            if (faults != LinkCodec.UnexpectedDecodeFaults)
                Assert.Fail(where + ": the decoder faulted with something that is not a protocol error");
            if (!ok)
            {
                if (m != null || e == LinkDecodeError.None)
                    Assert.Fail(where + ": a refusal without an error or with a message");
                return false;
            }
            // what decoded must be stable: encode, decode again, equal; encode again, same bytes
            byte[] again = LinkCodec.Encode(m);
            ClusterMessage m2 = LinkCodec.Decode(again, d);
            if (!LinkDeep.Equal(m, m2, out string path))
                Assert.Fail(where + ": decode(encode(decode(x))) differs at " + path);
            if (Hexof(again) != Hexof(LinkCodec.Encode(m2)))
                Assert.Fail(where + ": the encoding is not canonical");
            return true;
        }

        private static void RunLinkFuzz(string family, int seedFallback, LinkOpcode[] opcodes, Func<LinkGen, LinkOpcode, ClusterMessage> make)
        {
            int seed = LinkFuzz.Seed(seedFallback);
            int n = LinkFuzz.Iterations(FuzzInputsPerFamily);
            var r = new Random(seed);
            // a pool of valid messages (generated once; every input is a mutation of one of them)
            var pool = new List<byte[]>();
            var poolDir = new List<LinkDirection>();
            var g = new LinkGen(seed);
            for (int i = 0; i < 400; i++)
            {
                LinkOpcode op = opcodes[i % opcodes.Length];
                ClusterMessage m = make(g, op);
                pool.Add(LinkCodec.Encode(m));
                poolDir.Add(LinkOpcodes.Get(op).Direction);
            }
            int decoded = 0;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            {
                int k = r.Next(pool.Count);
                byte[] input;
                int roll = r.Next(100);
                if (roll < 4)
                    input = LinkFuzz.Garbage(r, pool[k][0]);
                else if (roll < 8)
                    input = pool[k];
                else
                    input = LinkFuzz.Mutate(r, pool[k]);
                // sometimes the right opcode with the wrong direction, sometimes a fresh opcode byte
                LinkDirection d = poolDir[k];
                if (r.Next(50) == 0)
                    d = d == LinkDirection.NodeToHub ? LinkDirection.HubToNode : LinkDirection.NodeToHub;
                if (CheckLinkInput(input, d, seed, i, family))
                    decoded++;
            }
            TestContext.Out.WriteLine(family + ": " + n + " inputs, " + decoded + " still decoded after mutation, seed " + seed + ", " + sw.ElapsedMilliseconds + " ms");
            Assert.Greater(decoded, n / 50, family + ": the mutator should leave a fair share of inputs valid (seed " + seed + ")");
            Assert.Less(decoded, n, family + ": and refuse a fair share (seed " + seed + ")");
        }

        private static readonly LinkOpcode[] RequestFamily = { LinkOpcode.Request };

        [Test]
        public void FuzzRequestsAndTheirBodies200kInputs()
        {
            // every operation, weighted to the ones that carry sections
            RunLinkFuzz("requests", 1_001, RequestFamily, (g, op) =>
            {
                RpcOp o = g.Pick(new[] { RpcOp.Save, RpcOp.Save, RpcOp.Release, RpcOp.SaveMany, RpcOp.BeginTransfer, RpcOp.BeginTransfer, RpcOp.AllocateRun, RpcOp.AllocateRun, RpcOp.AcquireLease, RpcOp.RenewLease, RpcOp.AcceptTransfer, RpcOp.AbortTransfer, RpcOp.GetCharacterHeader, RpcOp.Report });
                ulong id = g.RequestId();
                return new LinkRequest(id, (uint)g.Int(0, ClusterLimits.MaxRequestDeadlineMs), (ulong)g.Long(0, (long)id - 1), g.Body(o));
            });
        }

        [Test]
        public void FuzzResponsesResolvedAndTheirResults200kInputs()
        {
            RunLinkFuzz("responses", 1_002, new[] { LinkOpcode.Response, LinkOpcode.Response, LinkOpcode.Resolved }, (g, op) => op == LinkOpcode.Response ? g.Message(LinkOpcode.Response) : ResolvedMessage(g));
        }

        private static ClusterMessage ResolvedMessage(LinkGen g)
        {
            for (int tries = 0; tries < 50; tries++)
            {
                ClusterMessage m = g.Message(LinkOpcode.Resolved);
                if (((LinkResolved)m).State == ResolveState.Executed)
                    return m;
            }
            return g.Message(LinkOpcode.Resolved);
        }

        [Test]
        public void FuzzControlAndClientPlaneMessages200kInputs()
        {
            var ops = new List<LinkOpcode>();
            foreach (LinkOpcode op in LinkGen.Established)
                if (op != LinkOpcode.Request && op != LinkOpcode.Response && op != LinkOpcode.Resolved)
                    ops.Add(op);
            RunLinkFuzz("control", 1_003, ops.ToArray(), (g, op) => g.Message(op));
        }

        [Test]
        public void FuzzTheRecordCodecs200kInputs()
        {
            int seed = LinkFuzz.Seed(1_004);
            int n = LinkFuzz.Iterations(FuzzInputsPerFamily);
            var r = new Random(seed);
            var g = new LinkGen(seed);
            // the record codecs by name; each takes a reader on the (mutated) bytes
            var pool = new List<byte[]>();
            var kinds = new List<int>();
            for (int i = 0; i < 360; i++)
            {
                var w = new FrameWriter(64);
                int kind = i % 9;
                switch (kind)
                {
                    case 0: ModelCodec.WriteCharacter(w, g.Record(true), g.Id(1, 12), HubNow, true); break;
                    case 1: ModelCodec.WriteLeaseGrant(w, ToGrant(g), g.Id(1, 12), HubNow); break;
                    case 2: ModelCodec.WriteSaveSet(w, g.SaveSet()); break;
                    case 3: ModelCodec.WriteSaveItem(w, ToSaveItem(g), null); break;
                    case 4: ModelCodec.WriteHost(w, g.Host()); break;
                    case 5: ModelCodec.WriteToken(w, ToToken(g)); break;
                    case 6: ModelCodec.WriteSectionData(w, new SectionData { Name = g.Pick(SectionPolicy.GameSections), Data = g.SectionText(200), Version = g.Long(0, 100) }); break;
                    case 7: ModelCodec.WriteTicketHeader(w, ToTicket(g), HubNow); break;
                    default: ModelCodec.WriteCharacter(w, g.Record(false), g.Id(1, 12), HubNow, false); break;
                }
                pool.Add(w.ToArray());
                kinds.Add(kind);
            }
            int decoded = 0;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            {
                int k = r.Next(pool.Count);
                byte[] input = r.Next(100) < 5 ? LinkFuzz.Garbage(r, (byte)r.Next(256)) : (r.Next(100) < 8 ? pool[k] : LinkFuzz.Mutate(r, pool[k]));
                string where = "records seed " + seed + " iteration " + i + " kind " + kinds[k] + " input " + Hexed(input);
                try
                {
                    var rd = new FrameReader(input);
                    object value = ReadRecord(kinds[k], rd);
                    rd.ExpectEnd();
                    decoded++;
                    Assert.IsNotNull(value);
                }
                catch (ProtocolException)
                {
                    // the only exception a decoder of hostile bytes may throw
                }
                catch (Exception ex)
                {
                    Assert.Fail(where + ": threw " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            TestContext.Out.WriteLine("records: " + n + " inputs, " + decoded + " still decoded after mutation, seed " + seed + ", " + sw.ElapsedMilliseconds + " ms");
            Assert.Greater(decoded, n / 50, "seed " + seed);
            Assert.Less(decoded, n, "seed " + seed);
        }

        private const long HubNow = 1000;

        private static LeaseGrant ToGrant(LinkGen g) => g.Grant().ToLeaseGrant(1000);

        private static SaveItem ToSaveItem(LinkGen g) => g.SaveItem().ToSaveItem(g.Id(1, 12), g.Long(1, 99));

        private static LeaseToken ToToken(LinkGen g) => g.Token().ToLeaseToken(g.Id(1, 12), g.Long(1, 99));

        private static TransferTicket ToTicket(LinkGen g) => g.Transfer(TransferState.Begun, g.Long(1, 99)).ToTicket(g.CharacterId(), 1000);

        private static object ReadRecord(int kind, FrameReader rd)
        {
            switch (kind)
            {
                case 0:
                case 8: return ModelCodec.ReadCharacter(rd, 10_000);
                case 1: return ModelCodec.ReadLeaseGrant(rd, 10_000);
                case 2: return ModelCodec.ReadSaveSet(rd);
                case 3: return ModelCodec.ReadSaveItem(rd, "node-1", 4);
                case 4: return ModelCodec.ReadHost(rd);
                case 5: return ModelCodec.ReadToken(rd);
                case 6: return ModelCodec.ReadSectionData(rd);
                default: return ModelCodec.ReadTicketHeader(rd, 10_000);
            }
        }

        // ------------------------------------------------------------------ concurrency
        [Test]
        public void EncodeAndDecodeAreSafeFromManyThreadsAtOnce()
        {
            long faults = LinkCodec.UnexpectedDecodeFaults;
            var errors = new List<string>();
            var threads = new List<Thread>();
            int perThread = 1500;
            for (int t = 0; t < 8; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    try
                    {
                        var g = new LinkGen(7000 + id);
                        var r = new Random(id);
                        for (int i = 0; i < perThread; i++)
                        {
                            LinkOpcode op = g.Pick(LinkGen.Established);
                            ClusterMessage m = g.Message(op);
                            byte[] bytes = LinkCodec.Encode(m);
                            LinkDirection d = LinkOpcodes.Get(op).Direction;
                            ClusterMessage back = LinkCodec.Decode(bytes, d);
                            if (!LinkDeep.Equal(m, back, out string path))
                                throw new InvalidOperationException(op + " differs at " + path);
                            LinkCodec.TryDecode(LinkFuzz.Mutate(r, bytes), d, out _, out _);
                        }
                    }
                    catch (Exception e)
                    {
                        lock (errors)
                            errors.Add("thread " + id + ": " + e.GetType().Name + " " + e.Message);
                    }
                }) { IsBackground = true };
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(120_000), "a thread did not finish");
            CollectionAssert.IsEmpty(errors);
            Assert.AreEqual(faults, LinkCodec.UnexpectedDecodeFaults);
        }
    }
}
#endif
