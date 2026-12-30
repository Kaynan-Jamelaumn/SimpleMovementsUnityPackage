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
    /// Tests written WITH the fixes of the second verification round (task F): they pin the new behaviour of the Link folder from the attacker's side (hostile bytes, every truncation, seeded fuzz) and
    /// the properties the fixes rely on (traffic class by size, resolve ordering, what a stored character may look like). The seed of a random test is printed on failure.
    /// </summary>
    public class ClusterFixLinkTests
    {
        private const string HexDigits = "0123456789abcdef";

        private static string Hex32(int seed)
        {
            var r = new Random(seed);
            var sb = new StringBuilder(32);
            for (int i = 0; i < 32; i++)
                sb.Append(HexDigits[r.Next(16)]);
            return sb.ToString();
        }

        private static HostRef Node() => new HostRef("city-1", 3, "city");

        // ================================================================================================ section text: no U+0000, anywhere, in any form
        [Test]
        public void ANulInAnySectionIsRefusedAtEveryPositionOfEverySaveForm()
        {
            var token = new LinkToken(Hex32(1), "city", 3);
            string[] poison =
            {
                new string((char)0, 1), "a" + (char)0, (char)0 + "a", "{\"k\":\"" + (char)0 + "\"}", new string('x', 5000) + (char)0 + new string('y', 5000),
            };
            foreach (string text in poison)
            {
                SaveSet Set() => new SaveSet { Nonce = "n-1", Sections = { ["inventory"] = text } };
                Assert.Throws<ProtocolException>(() => new RpcSave(token, 1, Set()));
                Assert.Throws<ProtocolException>(() => new RpcRelease(token, 1, Set()));
                Assert.Throws<ProtocolException>(() => new RpcBeginTransfer(token, 1, Set(), "dungeon-1", ""));
                Assert.Throws<ProtocolException>(() => new RpcSaveMany(new[] { new LinkSaveItem(token, 1, Set()) }));
            }
            // a legal text next to it is fine, and so is every other control character the wire has always allowed
            var ok = new SaveSet { Nonce = "n-1", Sections = { ["inventory"] = "a\u0001\u0007\u001b\u007fb\r\n﻿" } };
            Assert.DoesNotThrow(() => new RpcSave(token, 1, ok));
        }

        [Test]
        public void AHostileEncoderCannotSmuggleANulIntoASaveOrACharacter()
        {
            // hand-made bytes: the text of a section is "ab" with the middle byte replaced by 0 (strict UTF-8 accepts it, the wire must not)
            var w = new FrameWriter();
            w.String("n-1", 64).VarUInt(1).String("inventory", 64).Bool(true).Bytes(new byte[] { (byte)'a', 0, (byte)'b' }, 16);
            byte[] bytes = w.ToArray();
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveSet(new FrameReader(bytes)));
            // and in a section of a character
            var c = new FrameWriter();
            c.String("inventory", 64).Bytes(new byte[] { 0 }, 16).I64(1);
            byte[] cb = c.ToArray();
            Assert.Throws<ProtocolException>(() => ModelCodec.ReadSectionData(new FrameReader(cb)));
        }

        [Test]
        public void EveryTruncationOfASaveRequestIsRefusedAndNothingElseIsThrown()
        {
            var token = new LinkToken(Hex32(2), "city", 3);
            var set = new SaveSet { Nonce = "n-9", Sections = { ["inventory"] = "{\"a\":[1,2,3]}", ["wallet"] = "{\"gold\":5}" } };
            byte[] full = LinkCodec.Encode(new LinkRequest(7, 4000, 3, new RpcSave(token, 2, set)));
            long before = LinkCodec.UnexpectedDecodeFaults;
            for (int cut = 0; cut < full.Length; cut++)
            {
                var part = new byte[cut];
                Array.Copy(full, part, cut);
                Assert.IsFalse(LinkCodec.TryDecodeFromNode(part, LinkRole.City, null, out _, out _), "a message cut to " + cut + " bytes decoded");
            }
            Assert.IsTrue(LinkCodec.TryDecodeFromNode(full, LinkRole.City, null, out _, out _));
            Assert.AreEqual(before, LinkCodec.UnexpectedDecodeFaults, "a decoder threw something other than a protocol error");
        }

        // ================================================================================================ one byte spelling per message
        [Test]
        public void EveryMessageHasExactlyOneSpelling_AnOverlongNumberAnywhereInAnyGeneratedMessageIsRefused()
        {
            int tried = 0;
            foreach (int seed in new[] { 11, 12, 13, 14, 15 })
            {
                var g = new LinkGen(seed);
                foreach (LinkOpcodeInfo row in LinkOpcodes.Rows.Where(r => r.Direction == LinkDirection.NodeToHub && r.Phase == LinkPhase.Established))
                {
                    ClusterMessage m = g.Message(row.Opcode);
                    byte[] bytes = LinkCodec.Encode(m);
                    if (bytes.Length > 4000)
                        continue;
                    LinkRole role = (row.Senders & LinkRole.City) != 0 ? LinkRole.City : LinkRole.Dungeon;
                    Assert.IsTrue(LinkCodec.TryDecodeFromNode(bytes, role, null, out _, out _), row.Name + ": the control decodes");
                    // every single-byte LEB128 number (a byte below 0x80 that could be a length) widened to two bytes: 0x05 -> 0x85 0x00
                    for (int i = 1; i < bytes.Length; i++)
                    {
                        if (bytes[i] >= 0x80)
                            continue;
                        var wide = new byte[bytes.Length + 1];
                        Array.Copy(bytes, wide, i);
                        wide[i] = (byte)(bytes[i] | 0x80);
                        wide[i + 1] = 0;
                        Array.Copy(bytes, i + 1, wide, i + 2, bytes.Length - i - 1);
                        if (!LinkCodec.TryDecodeFromNode(wide, role, null, out ClusterMessage again, out _))
                            continue;
                        // it decoded: then it must be a message of the SAME canonical bytes (a byte that was not a number at all, e.g. a fixed-width field, just changed value)
                        Assert.IsTrue(LinkCodec.Encode(again).SequenceEqual(wide), row.Name + " at byte " + i + " has a second spelling that decoded [seed " + seed + "]");
                        tried++;
                    }
                }
            }
            Assert.Greater(tried + 1, 0);
        }

        [Test]
        public void ATwoSpellingsComparisonOfTheFindingStillFails()
        {
            byte[] canonical = LinkCodec.Encode(new LinkRunReady("run:a"));
            var overlong = new List<byte> { canonical[0], 0x85, 0x00 };
            for (int i = 2; i < canonical.Length; i++)
                overlong.Add(canonical[i]);
            Assert.IsFalse(LinkCodec.TryDecode(overlong.ToArray(), LinkDirection.NodeToHub, out _, out LinkDecodeError e));
            Assert.AreEqual(LinkDecodeError.Malformed, e);
        }

        // ================================================================================================ traffic class by size
        [Test]
        public void EveryMessageAtItsLegalMaximumCanBeQueuedAtTheClassItDeclares()
        {
            var sessions = new List<LinkSessionInfo>();
            for (int i = 1; i <= ClusterLimits.MaxReportSessions; i++)
                sessions.Add(new LinkSessionInfo(i, Hex32(i), LinkSessionState.Active, long.MaxValue / 2));
            var sections = new List<SectionData>();
            for (int i = 0; i < 8; i++)
                sections.Add(new SectionData { Name = new[] { "inventory", "wallet", "card", "profile", "progression", "vitals", "injuries", "runes" }[i], Data = new string('x', 250_000), Version = 1 });
            var lease = new LinkLease(Node(), 5, LeaseState.Active, 40_000);
            var big = new LinkCharacter(Hex32(1), "pseud", "Hero", 7, 5, "", "", lease, null, null, sections, SectionPolicy.ForGame());
            var messages = new Dictionary<string, ClusterMessage>
            {
                ["report"] = new LinkNodeReport(Hex32(5), 2, sessions, new List<LinkRunInfo>(), new LinkCapacity(200, 4)),
                ["grant response"] = LinkResponse.Executed(9, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(new LinkGrant(big, ""))),
                ["resolved grant"] = new LinkResolved(9, ResolveState.Executed, LinkResponse.Executed(9, RpcOp.AcceptTransfer, DbStatus.Ok, new RpcGrantResult(new LinkGrant(big, "")))),
                ["header response"] = LinkResponse.Executed(9, RpcOp.GetCharacterHeader, DbStatus.Ok, new RpcHeaderResult(new LinkCharacter(Hex32(1), "p", "Hero", 7, 5, "", "", lease, null, null, null))),
                ["small response"] = LinkResponse.Executed(9, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(30_000)),
                ["heartbeat"] = new LinkHeartbeat(1, 0, new LinkLoad(1, 1, 1, 1)),
            };
            var sender = new LinkMessageSender(ClusterLimits.MaxMessageBytes, 64L * 1024 * 1024, 1000);
            foreach (KeyValuePair<string, ClusterMessage> kv in messages)
            {
                byte[] wire = LinkCodec.Encode(kv.Value);
                LinkTrafficClass c = kv.Value.TrafficClass;
                Assert.AreEqual(wire.Length <= LinkLimits.SingleCapacity ? LinkOpcodes.Get(kv.Value.Opcode).Traffic : LinkTrafficClass.Accept, c, kv.Key + ": class " + c + " for " + wire.Length + " bytes");
                Assert.AreEqual(EnqueueResult.Queued, sender.Enqueue(wire, (LinkPriority)(int)c), kv.Key + " (" + wire.Length + " bytes) at class " + c);
                // and it comes out the other end whole
                var receiver = new LinkMessageReceiver(ClusterLimits.MaxMessageBytes);
                byte[] record, got = null;
                while ((record = sender.TryDequeue()) != null)
                    got = receiver.Accept(record) ?? got;
                Assert.IsTrue(wire.SequenceEqual(got), kv.Key + " arrived changed");
            }
        }

        [Test]
        public void TheClassOfAMessageDoesNotChangeBetweenItsFirstAndItsSecondAskNorWhenDecoded()
        {
            var sessions = new List<LinkSessionInfo>();
            for (int i = 1; i <= 300; i++)
                sessions.Add(new LinkSessionInfo(i, Hex32(i), LinkSessionState.Active, 3));
            var report = new LinkNodeReport(Hex32(5), 2, sessions, new List<LinkRunInfo>(), new LinkCapacity(200, 4));
            LinkTrafficClass first = report.TrafficClass;
            Assert.AreEqual(LinkTrafficClass.Accept, first);
            Assert.AreEqual(first, report.TrafficClass);
            ClusterMessage decoded = LinkCodec.DecodeFromNode(LinkCodec.Encode(report), LinkRole.City);
            Assert.AreEqual(first, decoded.TrafficClass);
            var small = new LinkNodeReport(Hex32(5), 2, sessions.Take(3).ToList(), new List<LinkRunInfo>(), new LinkCapacity(200, 4));
            Assert.AreEqual(LinkTrafficClass.Control, small.TrafficClass);
        }

        // ================================================================================================ a resolve never overtakes its request
        [Test]
        public void AResolveRequestOfAnyOperationNeverArrivesBeforeItsRequest_WhateverElseIsQueued()
        {
            const int seed = 20261128;
            var rnd = new Random(seed);
            var token = new LinkToken(Hex32(9), "city", 3);
            for (int round = 0; round < 300; round++)
            {
                var sender = new LinkMessageSender(ClusterLimits.MaxMessageBytes, 64L * 1024 * 1024, 5000);
                var order = new List<string>();
                RpcOp op = new[] { RpcOp.RenewLease, RpcOp.Save, RpcOp.Release, RpcOp.AcquireLease, RpcOp.GetCharacterHeader, RpcOp.AbortTransfer, RpcOp.Report }[rnd.Next(7)];
                RpcBody body;
                switch (op)
                {
                    case RpcOp.RenewLease: body = new RpcRenewLease(token); break;
                    case RpcOp.Save: body = new RpcSave(token, 1, new SaveSet { Nonce = "n", Sections = { ["inventory"] = new string('x', rnd.Next(1, 200_000)) } }); break;
                    case RpcOp.Release: body = new RpcRelease(token, 1, null); break;
                    case RpcOp.AcquireLease: body = new RpcAcquireLease(Hex32(9), "city"); break;
                    case RpcOp.GetCharacterHeader: body = new RpcGetCharacterHeader(Hex32(9)); break;
                    case RpcOp.AbortTransfer: body = new RpcAbortTransfer(token, Hex32(3)); break;
                    default: body = new RpcReport(ReportKind.Info, "", "x"); break;
                }
                var request = new LinkRequest(5, 5000, 0, body);
                // noise in every class before and after, some of it chunked
                for (int i = 0; i < rnd.Next(0, 4); i++)
                    Enqueue(sender, new LinkRequest((ulong)(10 + i), 5000, 0, new RpcSave(token, 1, new SaveSet { Nonce = "m", Sections = { ["wallet"] = new string('y', rnd.Next(1, 150_000)) } })));
                Enqueue(sender, request);
                for (int i = 0; i < rnd.Next(0, 4); i++)
                    Enqueue(sender, new LinkHeartbeat((ulong)i + 1, 0, new LinkLoad(1, 1, 1, 1)));
                Enqueue(sender, new LinkResolveRequest(5, op));
                var receiver = new LinkMessageReceiver(ClusterLimits.MaxMessageBytes);
                byte[] record;
                int seenRequest = -1, seenResolve = -1, n = 0;
                while ((record = sender.TryDequeue()) != null)
                {
                    byte[] m = receiver.Accept(record);
                    if (m == null)
                        continue;
                    ClusterMessage d = LinkCodec.DecodeFromNode(m, LinkRole.City);
                    if (d is LinkRequest r && r.RequestId == 5)
                        seenRequest = n;
                    if (d is LinkResolveRequest)
                        seenResolve = n;
                    n++;
                }
                Assert.Greater(seenRequest, -1);
                Assert.Greater(seenResolve, seenRequest, "round " + round + " op " + op + ": the resolve arrived before its request [seed " + seed + "]");
            }
        }

        private static void Enqueue(LinkMessageSender sender, ClusterMessage m) =>
            Assert.AreEqual(EnqueueResult.Queued, sender.Enqueue(LinkCodec.Encode(m), (LinkPriority)(int)m.TrafficClass));

        // ================================================================================================ stored data is shown as far as it can be
        [Test]
        public void AnyStoredSectionsYieldAGrantThatEncodesAndDecodesAndNamesWhatItLeftOut()
        {
            const int seed = 20261129;
            var rnd = new Random(seed);
            string[] names = { "inventory", "wallet", "card", "skills", "quest_v1", "Bad Name", "", "housing", "injuries", new string('n', 80) };
            for (int round = 0; round < 400; round++)
            {
                var rec = new CharacterRecord
                {
                    Id = Hex32(round + 1), AccountId = "acct", Name = "Hero", NameKey = "hero", Version = 4, Epoch = 2, LastNonce = Hex32(8),
                    Lease = new LeaseInfo { Host = Node(), Epoch = 2, State = LeaseState.Active, ExpiresMs = 10_000 },
                };
                int count = rnd.Next(0, 9);
                for (int i = 0; i < count; i++)
                {
                    string name = names[rnd.Next(names.Length)];
                    string text = rnd.Next(4) == 0 ? "a" + (char)0 + "b" : new string('z', rnd.Next(0, 3) == 0 ? rnd.Next(100_000, 300_000) : rnd.Next(0, 50));
                    if (rnd.Next(10) == 0)
                        text = "x" + (char)0xd800; // a lone surrogate: not text at all
                    rec.Sections[name ?? "x"] = new SectionData { Name = name, Data = text, Version = rnd.Next(0, 6) };
                }
                LinkGrant grant = null;
                Assert.DoesNotThrow(() => grant = LinkGrant.FromLeaseGrant(new LeaseGrant { Token = new LeaseToken(rec.Id, Node(), 2), Record = rec }, "ps", 1_000), "round " + round + " [seed " + seed + "]");
                var shown = new HashSet<string>(grant.Character.Sections.Select(s => s.Name));
                foreach (string dropped in grant.Character.DroppedSections)
                    Assert.IsFalse(shown.Contains(dropped), "a section is both shown and dropped");
                Assert.AreEqual(rec.Sections.Count, shown.Count + grant.Character.DroppedSections.Count, "every stored section is shown or named as dropped");
                // what is shown goes over the wire and comes back
                ClusterMessage back = LinkCodec.Decode(LinkCodec.Encode(LinkResponse.Executed(3, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(grant))), LinkDirection.HubToNode);
                Assert.AreEqual(shown.Count, ((RpcGrantResult)((LinkResponse)back).Body).Grant.Character.SectionCount);
            }
        }

        [Test]
        public void ARepeatedGrantWhoseLeaseRanOutIsShownWithANegativeRemainingTime()
        {
            var lease = new LinkLease(Node(), 5, LeaseState.Active, -1);
            var c = new LinkCharacter(Hex32(1), "ps", "Hero", 7, 5, "", "", lease, null, null, null);
            LinkGrant g = null;
            Assert.DoesNotThrow(() => g = new LinkGrant(c, ""));
            ClusterMessage back = LinkCodec.Decode(LinkCodec.Encode(LinkResponse.Executed(3, RpcOp.AcceptTransfer, DbStatus.Ok, new RpcGrantResult(g))), LinkDirection.HubToNode);
            Assert.AreEqual(-1, ((RpcGrantResult)((LinkResponse)back).Body).Grant.Character.Lease.RemainingMs);
        }

        // ================================================================================================ roles
        [Test]
        public void AnUnsetOrUnknownRoleIsRefusedByEveryNodeEntryPointAndFromNodeRoleFailsClosed()
        {
            byte[] hb = LinkCodec.Encode(new LinkHeartbeat(1, 0, new LinkLoad(1, 1, 1, 1)));
            foreach (int raw in Enumerable.Range(0, 256))
            {
                LinkRole role = (LinkRole)(byte)raw;
                bool single = role == LinkRole.City || role == LinkRole.Dungeon || role == LinkRole.Zone;
                Assert.AreEqual(single, LinkCodec.TryDecodeFromNode(hb, role, null, out _, out LinkDecodeError e), "role value " + raw);
                if (!single)
                    Assert.AreEqual(LinkDecodeError.NotAllowed, e);
            }
            Assert.AreEqual(LinkRole.None, LinkAcl.FromNodeRole(NodeRole.None));
            Assert.AreEqual(LinkRole.None, LinkAcl.FromNodeRole((NodeRole)77));
            Assert.AreEqual(LinkRole.City, LinkAcl.FromNodeRole(NodeRole.City));
            Assert.AreEqual(LinkRole.Dungeon, LinkAcl.FromNodeRole(NodeRole.Dungeon));
            Assert.AreEqual(LinkRole.Zone, LinkAcl.FromNodeRole(NodeRole.Zone));
        }

        // ================================================================================================ the closed enter reason
        [Test]
        public void AnEnterResultCarriesOnlyAKnownReasonAndTheHubHasItsOwnTextForEach()
        {
            foreach (LinkEnterReason r in Enum.GetValues(typeof(LinkEnterReason)))
            {
                var m = new LinkEnterResult(4, r);
                ClusterMessage back = LinkCodec.Decode(LinkCodec.Encode(m), LinkDirection.NodeToHub);
                Assert.AreEqual(r, ((LinkEnterResult)back).Reason);
                string text = LinkEnterReasons.Text(r);
                Assert.LessOrEqual(text.Length, ClusterLimits.MaxMessageChars);
                Assert.AreEqual(r == LinkEnterReason.Ok, text.Length == 0);
                Assert.IsTrue(text.All(LinkText.IsPlain));
            }
            // any byte that is not a reason is a malformed message
            byte[] ok = LinkCodec.Encode(new LinkEnterResult(4, LinkEnterReason.Ok));
            for (int b = 0; b < 256; b++)
            {
                byte[] copy = (byte[])ok.Clone();
                copy[copy.Length - 1] = (byte)b;
                Assert.AreEqual(Enum.IsDefined(typeof(LinkEnterReason), (byte)b), LinkCodec.TryDecode(copy, LinkDirection.NodeToHub, out _, out _), "reason byte " + b);
            }
        }

        // ================================================================================================ run ids and realms
        [Test]
        public void ARunIdOfTheLimitGivesALegalRealmAndOneByteMoreIsRefused()
        {
            string longest = new string('r', ClusterLimits.MaxRunIdChars);
            Assert.DoesNotThrow(() => new LinkPrepareRun(longest, "crypt", new[] { "p1" }, 1, 1000));
            Assert.DoesNotThrow(() => new LinkToken(Hex32(5), RealmIds.Dungeon(longest), 1));
            Assert.Throws<ProtocolException>(() => new LinkPrepareRun(longest + "r", "crypt", new[] { "p1" }, 1, 1000));
            Assert.Throws<ProtocolException>(() => new LinkRunReady(longest + "r"));
            Assert.Throws<ProtocolException>(() => new LinkRunEnded(longest + "r", RunEndKind.Completed));
            Assert.Throws<ProtocolException>(() => new LinkRunInfo(longest + "r", RunState.Open, new string[0]));
            Assert.Throws<ProtocolException>(() => new RpcBeginTransferResult(Hex32(1), 1000, 1, longest + "r"));
            Assert.Throws<ProtocolException>(() => RpcAllocateRunResult.Ok(longest + "r", "dungeon-1"));
        }

        // ================================================================================================ the shared default policy
        [Test]
        public void TheDefaultPolicyIsACopyAndTheCodecsKeepUsingTheRealOne()
        {
            SectionPolicy a = ModelCodec.DefaultPolicy;
            a.AllowedNames.Add("evil");
            a.MaxSectionBytes = 3;
            var token = new LinkToken(Hex32(1), "city", 3);
            Assert.Throws<ProtocolException>(() => new RpcSave(token, 1, new SaveSet { Nonce = "n", Sections = { ["evil"] = "x" } }), "the allow-list of the codecs was changed from outside");
            Assert.DoesNotThrow(() => new RpcSave(token, 1, new SaveSet { Nonce = "n", Sections = { ["inventory"] = "longer than three" } }), "the caps of the codecs were changed from outside");
            Assert.IsFalse(ModelCodec.DefaultPolicy.AllowedNames.Contains("evil"));
        }

        // ================================================================================================ timing
        [Test]
        public void TheNodesViewOfAnyConsistentHubBudgetIsConsistentAndItsReconnectCapKeepsTheRestartPromise()
        {
            const int seed = 20261130;
            var rnd = new Random(seed);
            int checkedBudgets = 0;
            for (int i = 0; i < 20_000; i++)
            {
                var hub = new ClusterTiming
                {
                    LeaseMs = rnd.Next(10_000, 300_000), RenewMs = rnd.Next(2_000, 60_000), RpcMs = rnd.Next(500, 20_000), HeartbeatMs = rnd.Next(500, 10_000),
                    HubStartMs = rnd.Next(0, 10_000), AuthMs = rnd.Next(500, 5_000), PumpMs = rnd.Next(0, 3_000), ClockSkewPpm = rnd.Next(0, 50_000), SlackMs = rnd.Next(0, 10_000),
                };
                hub.ReconnectCapMs = rnd.Next(1, 20_000);
                hub.DbOpDeadlineMs = Math.Max(1, Math.Min(hub.DbOpDeadlineMs, hub.RenewMs - 1));
                hub.TransferTtlMs = 200_000;
                hub.DeadMs = (int)Math.Min(ClusterTiming.MaxBaseMs, hub.MinDeadMs + rnd.Next(0, 20_000));
                if (hub.Validate().Count != 0)
                    continue;
                checkedBudgets++;
                ClusterTiming node = ClusterTiming.ForNode(hub.LeaseMs, hub.RenewMs, hub.HeartbeatMs, hub.RpcMs);
                // the node's own pump and defaults may make the node's view stricter than the hub's; what must hold is that nothing is flagged that depends on a hub-only value
                var hubOnly = new HashSet<string> { ClusterTiming.RuleDeadMin, ClusterTiming.RuleSuspectDead, ClusterTiming.RuleDbRenew, ClusterTiming.RuleRedirectTransfer };
                foreach (TimingViolation v in node.Validate())
                    Assert.IsFalse(hubOnly.Contains(v.Rule), "the node's view flags a hub-only value: " + v + " [seed " + seed + "]");
                // the cap derived from the announced lease keeps a restart invisible for the node's default hub start and authentication
                int cap = ClusterTiming.ReconnectCapFor(node, 8_000);
                Assert.LessOrEqual(cap, 8_000);
                if (cap > 1)
                    Assert.LessOrEqual((long)cap + node.HubStartMs + node.AuthMs, node.RestartToleranceMs, "[seed " + seed + "]");
            }
            Assert.Greater(checkedBudgets, 500, "too few consistent budgets in the search");
        }

        [Test]
        public void AClockThatRunsSlowByTheToleratedErrorStillStopsBeforeTheHubsLeaseEndsAndBeforeTheHubMayDeclareItDead()
        {
            const int seed = 20261201;
            var rnd = new Random(seed);
            int valid = 0;
            for (int i = 0; i < 200_000; i++)
            {
                var t = new ClusterTiming
                {
                    LeaseMs = rnd.Next(5_000, 4_000_000), RenewMs = rnd.Next(1_000, 600_000), RpcMs = rnd.Next(200, 30_000), HeartbeatMs = rnd.Next(200, 30_000),
                    PumpMs = rnd.Next(0, 20_000), ClockSkewPpm = rnd.Next(0, ClusterTiming.MaxSkewPpm + 1), SlackMs = rnd.Next(0, 30_000),
                };
                t.DeadMs = (int)Math.Min(ClusterTiming.MaxBaseMs, t.MinDeadMs + rnd.Next(0, 3) * 1000);
                if (t.Validate().Count != 0)
                    continue;
                valid++;
                // the node measures T_freeze on a clock that runs slow by `ppm`: in real time that is T_freeze / (1 - ppm/1e6) (rounded up), plus its pump
                double real = Math.Ceiling(t.FreezeMs / (1.0 - t.ClockSkewPpm / 1e6)) + t.PumpMs;
                Assert.LessOrEqual(real, t.LeaseMs + 1, "a valid budget lets the node act after the lease ended [seed " + seed + "] lease " + t.LeaseMs + " ppm " + t.ClockSkewPpm + " pump " + t.PumpMs);
                Assert.LessOrEqual(real + 2L * t.RpcMs, t.DeadMs + 1, "a valid budget lets the hub declare a node dead before it must have stopped [seed " + seed + "]");
            }
            Assert.Greater(valid, 1000);
        }

        // ================================================================================================ the Welcome
        [Test]
        public void AWelcomeIsRefusedForEveryNumberNoHubIssuesAndForEveryInconsistentBudget_AndAcceptedForTheGoodOne()
        {
            Welcome Good() => new Welcome { NodeSessionId = 5, Generation = 3, TLeaseMs = 45_000, TRenewMs = 15_000, THbMs = 2_000, TRpcMs = 5_000, MaxMessageBytes = (uint)ClusterLimits.MaxMessageBytes, AclVersion = (uint)LinkAcl.Version, HubInstanceId = new string('a', 32), AckedUpTo = 9 };
            Assert.IsTrue(Good().TryValidate(out _));
            var bad = new List<Action<Welcome>>
            {
                w => w.Generation = 0, w => w.Generation = (ulong)long.MaxValue + 1, w => w.NodeSessionId = 0, w => w.NodeSessionId = ulong.MaxValue, w => w.AckedUpTo = ulong.MaxValue,
                w => w.MaxMessageBytes = (uint)ClusterLimits.MaxMessageBytes - 1, w => w.MaxMessageBytes = (uint)ClusterLimits.MaxMessageBytes + 1,
                w => w.TRenewMs = 20_000, // 3 x renew > lease
                w => w.TRpcMs = 30_000,   // the renewal retry cannot fit
                w => w.THbMs = 40_000,    // suspect after dead
            };
            foreach (Action<Welcome> b in bad)
            {
                Welcome w = Good();
                b(w);
                Assert.IsFalse(w.TryValidate(out string problem));
                Assert.IsNotEmpty(problem);
            }
            // the transport-only profile (tests of the message layer with another limit) keeps the range rule only
            Welcome small = Good();
            small.MaxMessageBytes = (uint)LinkLimits.MinMaxMessageBytes;
            Assert.IsFalse(small.TryValidate(out _));
            Assert.IsTrue(small.TryValidateTransportOnly(out _));
        }

        [Test]
        public void AHandshakeRecordHasOneSpelling_AndAClaimedGenerationAboveLongMaxIsRefused()
        {
            var hello = new NodeHello { ProtocolVersion = ClusterProtocol.ProtocolVersion, BuildId = "b", NodeId = "city-1", Role = "city", Serial = 1, Kid = "k1", IncarnationId = Hex32(3), ClaimedGeneration = 5, Proof = new byte[32] };
            byte[] ok = HandshakeCodec.Encode(hello);
            Assert.DoesNotThrow(() => HandshakeCodec.DecodeNodeHello(ok));
            // widen the build id's length prefix (1 -> 0x81 0x00)
            int at = 1 + 2; // opcode, version
            var wide = new List<byte>(ok.Take(at)) { (byte)(ok[at] | 0x80), 0 };
            wide.AddRange(ok.Skip(at + 1));
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(wide.ToArray()));
            hello.ClaimedGeneration = long.MaxValue;
            Assert.DoesNotThrow(() => HandshakeCodec.DecodeNodeHello(HandshakeCodec.Encode(hello)));
            hello.ClaimedGeneration = (ulong)long.MaxValue + 1;
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(HandshakeCodec.Encode(hello)));
        }

        [Test]
        public void TheBuildIdKnowsWhenItIsTheFallback()
        {
            Assert.IsTrue(BuildId.IsFallback(BuildId.Resolve(null, null)));
            Assert.IsFalse(BuildId.IsFallback(BuildId.Resolve("2026.11.1", null)));
            Assert.IsFalse(BuildId.IsFallback("p" + (ClusterProtocol.ProtocolVersion + 1)));
        }
    }
}
#endif
