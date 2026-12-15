using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the hub core, round 2, part 3: the SURFACE of a link a compromised node controls: the opcode and operation tables as the wire document states them (an independent table, not the code's own), opcode confusion with well formed bodies,
    /// text a node supplies against logs, metrics and labels, the hub's tables against a million invented ids, and what the bytes the hub counts for a queued request really cost in memory. A test that FAILS is a finding. Names start with Verify_.
    /// Every number printed comes from the run that printed it (4-core shared container, .NET 8 JIT).
    /// </summary>
    [TestFixture]
    public class VerifyHostileNodeSurfaceTests
    {
        private UnitHub hub;

        [TearDown]
        public void TearDown()
        {
            hub?.Dispose();
            hub = null;
        }

        private const string ZoneAllow = "node zone-1 role=zone serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7201 kid=k1\n";

        private UnitHub NewHub(Action<HubConfig> tune = null, bool wrapDb = false, Action<HubCoreOptions> tuneOptions = null)
        {
            var h = UnitHub.Create(cfg => { cfg.RequireProvenDeath = false; tune?.Invoke(cfg); }, wrapDb, tuneOptions);
            Assert.IsTrue(h.Allow.TryLoadText(UnitHub.DefaultAllow + ZoneAllow, out _), "the zone node could not be added to the allow-list");
            h.StartWorkers();
            return h;
        }

        // ====================================================================== the opcode and operation tables, from the wire document
        private static readonly string[] AllRoles = { "city", "dungeon", "zone" };

        /// <summary>CLUSTER_WIRE.md section 2, column "Roles allowed to SEND", for the node-to-hub messages of an established link (and section 3, column "Roles", for the operations): written down here independently of <c>LinkAcl</c>.</summary>
        private static bool WireDocAllows(string role, string what)
        {
            switch (what)
            {
                case "RunReady":
                case "RunEnded":
                    return role == "dungeon";
                case "WorldLeft":
                case "Request:AcquireLease":
                case "Request:AllocateRun":
                    return role == "city";
                default:
                    return true;
            }
        }

        private FakeNode ConnectRole(string role)
        {
            switch (role)
            {
                case "city": return FakeNode.Connect(hub, "city-1", NodeRole.City);
                case "dungeon": return FakeNode.Connect(hub, "dungeon-1", NodeRole.Dungeon);
                default: return FakeNode.Connect(hub, "zone-1", NodeRole.Zone);
            }
        }

        /// <summary>Waits until the hub has nothing queued and the database has been asked nothing for a few milliseconds, so that a count taken next belongs to what is sent next (a loaded machine delays the workers that answer an earlier request).</summary>
        private void Settle()
        {
            int last = -1, steady = 0;
            Wait.Until(() =>
            {
                int now = hub.TestDb.Calls.Values.Sum();
                steady = now == last && hub.Core.Database.QueueDepth == 0 ? steady + 1 : 0;
                last = now;
                return steady >= 5;
            }, 3000, 2);
        }

        /// <summary>
        /// For every role (city, dungeon, zone) and every node-to-hub message of the established link, and every one of the 11 database operations, with a WELL FORMED body: what the wire document says the role may send leaves the link open, everything else ends it (reason
        /// WrongState) and nothing reaches the database. A dungeon or zone link can never run AcquireLease or AllocateRun (a character is granted only at a city), a city can never announce a run, a dungeon can never say a world was left.
        /// </summary>
        [Test]
        public void Verify_EveryNodeMessageAndOperation_IsAcceptedOrRefusedForEachRole_AsTheWireDocumentStatesIt()
        {
            hub = NewHub(wrapDb: true);
            AccountRecord acct = Seed.Account(hub.RawDb);
            var bad = new List<string>();
            foreach (string role in AllRoles)
            {
                // each case on a fresh link: (name, builder of the bytes for that link)
                var cases = new List<KeyValuePair<string, Func<FakeNode, byte[]>>>();
                void Add(string name, Func<FakeNode, ClusterMessage> make) => cases.Add(new KeyValuePair<string, Func<FakeNode, byte[]>>(name, n => LinkCodec.Encode(make(n))));
                string ch = Ids.New();
                var token = new LinkToken(ch, "city", 1);
                var item = new LinkSaveItem(token, 1, Seed.Set());
                Add("Heartbeat", n => new LinkHeartbeat(1, 0, new LinkLoad(1, 0, 5, 0)));
                Add("NodeReport", n => new LinkNodeReport(n.Session.Incarnation, n.Session.Generation, null, null, new LinkCapacity(10, 1)));
                Add("ResolveRequest", n => new LinkResolveRequest(77, RpcOp.Save));
                Add("RunReady", n => new LinkRunReady("run:abc"));
                Add("RunEnded", n => new LinkRunEnded("run:abc", RunEndKind.Completed));
                Add("ClientOpen", n => new LinkClientOpen(n.NextConnKey(), "10.0.0.9"));
                Add("ClientFrame", n => new LinkClientFrame(5, new byte[] { 1, 2, 3 }));
                Add("ClientClosed", n => new LinkClientClosed(5));
                Add("ClientViolation", n => new LinkClientViolation(5, "bad", 100));
                Add("EnterResult", n => new LinkEnterResult(5, LinkEnterReason.Ok));
                Add("WorldLeft", n => new LinkWorldLeft(5));
                var bodies = new Dictionary<string, RpcBody>
                {
                    { "AcquireLease", new RpcAcquireLease(ch, "city") },
                    { "RenewLease", new RpcRenewLease(token) },
                    { "Save", new RpcSave(token, 1, Seed.Set()) },
                    { "Release", new RpcRelease(token, 1, null) },
                    { "SaveMany", new RpcSaveMany(new[] { item }) },
                    { "BeginTransfer", new RpcBeginTransfer(token, 1, Seed.Set(), "city-2", "") },
                    { "AcceptTransfer", new RpcAcceptTransfer(ch, Ids.New()) },
                    { "AbortTransfer", new RpcAbortTransfer(token, Ids.New()) },
                    { "GetCharacterHeader", new RpcGetCharacterHeader(ch) },
                    { "Report", new RpcReport(ReportKind.Info, "", "x") },
                    { "AllocateRun", new RpcAllocateRun("share-1", "crypt", new[] { "p1" }) },
                };
                foreach (KeyValuePair<string, RpcBody> kv in bodies)
                {
                    RpcBody body = kv.Value;
                    cases.Add(new KeyValuePair<string, Func<FakeNode, byte[]>>("Request:" + kv.Key, n => LinkCodec.Encode(new LinkRequest(n.NextRequestId, 5000, 0, body))));
                }
                foreach (KeyValuePair<string, Func<FakeNode, byte[]>> c in cases)
                {
                    FakeNode node = ConnectRole(role);
                    Settle(); // the hub answers an allowed request on its own workers: what an EARLIER case started must be over, so a call counted below belongs to the message sent below
                    var callsAt = new Dictionary<string, int>(hub.TestDb.Calls, StringComparer.Ordinal);
                    int callsBefore = callsAt.Values.Sum();
                    ulong requestId = node.NextRequestId;
                    node.SendBytes(c.Value(node));
                    bool allowed = WireDocAllows(role, c.Key);
                    if (allowed && c.Key.StartsWith("Request:", StringComparison.Ordinal))
                        node.WaitResponse(requestId, 5000); // an allowed request is over when it is answered
                    if (allowed && !node.Link.IsOpen)
                        bad.Add(role + " " + c.Key + ": the wire document allows it but the link was closed (" + node.Link.CloseReason + ")");
                    if (!allowed)
                    {
                        if (node.Link.IsOpen)
                            bad.Add(role + " " + c.Key + ": the wire document forbids it but the link stayed open");
                        else if (node.Link.CloseReason != LinkCloseReason.WrongState)
                            bad.Add(role + " " + c.Key + ": refused with " + node.Link.CloseReason + " (expected WrongState)");
                        if (hub.TestDb.Calls.Values.Sum() != callsBefore)
                        {
                            // name the calls, so a failure shows WHAT the database was asked (a refused message itself never reaches it: the opcode table refuses it while decoding)
                            string which = string.Join(",", hub.TestDb.Calls.Where(kv => kv.Value != (callsAt.TryGetValue(kv.Key, out int was) ? was : 0)).Select(kv => kv.Key + "+" + (kv.Value - (callsAt.TryGetValue(kv.Key, out int w2) ? w2 : 0))));
                            bad.Add(role + " " + c.Key + ": the database was called for a message the role may not send (" + which + ")");
                        }
                    }
                }
            }
            Assert.IsEmpty(bad, string.Join("\n", bad.Take(30)));
        }

        /// <summary>
        /// OPCODE CONFUSION with well formed bodies: every message that travels hub-to-node (Shutdown, HeartbeatAck, Response, Resolved, ReleaseCharacter, TransferResolved, PrepareRun, CloseRun, Policy, ToClient, GatewayEvent) and the three handshake messages
        /// (NodeHello, Welcome, Reject), sent BY a node of every role: the link ends with WrongState, nothing runs, nothing is answered.
        /// </summary>
        [Test]
        public void Verify_EveryHubToNodeMessage_SentByANode_EndsTheLink_AndNothingRuns()
        {
            hub = NewHub(wrapDb: true);
            var messages = new List<KeyValuePair<string, byte[]>>
            {
                new KeyValuePair<string, byte[]>("Shutdown", LinkCodec.Encode(new LinkShutdown(ShutdownReason.Drain))),
                new KeyValuePair<string, byte[]>("HeartbeatAck", LinkCodec.Encode(new LinkHeartbeatAck(1, 1))),
                new KeyValuePair<string, byte[]>("Response", LinkCodec.Encode(LinkResponse.NotRun(1, RpcOp.Save, RpcOutcome.Busy))),
                new KeyValuePair<string, byte[]>("Resolved", LinkCodec.Encode(new LinkResolved(1, ResolveState.NotExecuted, null))),
                new KeyValuePair<string, byte[]>("ReleaseCharacter", LinkCodec.Encode(new LinkReleaseCharacter(Ids.New(), 5))),
                new KeyValuePair<string, byte[]>("TransferResolved", LinkCodec.Encode(new LinkTransferResolved(Ids.New(), Ids.New(), TransferResolution.Accepted))),
                new KeyValuePair<string, byte[]>("PrepareRun", LinkCodec.Encode(new LinkPrepareRun("run:abc", "crypt", new[] { "p1" }, 4, 60_000))),
                new KeyValuePair<string, byte[]>("CloseRun", LinkCodec.Encode(new LinkCloseRun("run:abc"))),
                new KeyValuePair<string, byte[]>("Policy", LinkCodec.Encode(new LinkPolicy(1, false, false, new string[0]))),
                new KeyValuePair<string, byte[]>("ToClient", LinkCodec.Encode(new LinkToClient(1, new byte[] { 1, 2, 3 }))),
                new KeyValuePair<string, byte[]>("GatewayEvent", LinkCodec.Encode(new LinkGatewayEvent(1, LinkGatewayKind.Kick, "", "", "", "", 0, "x", false))),
            };
            foreach (byte opcode in new byte[] { 0x01, 0x81, 0x82 })
            {
                var body = new byte[48];
                new Random(opcode).NextBytes(body);
                body[0] = opcode;
                messages.Add(new KeyValuePair<string, byte[]>("handshake 0x" + opcode.ToString("x2"), body));
            }
            var bad = new List<string>();
            foreach (string role in AllRoles)
                foreach (KeyValuePair<string, byte[]> m in messages)
                {
                    FakeNode node = ConnectRole(role);
                    int callsBefore = hub.TestDb.Calls.Values.Sum();
                    int answersBefore = node.Link.SentCount;
                    node.SendBytes(m.Value);
                    if (node.Link.IsOpen)
                        bad.Add(role + " " + m.Key + ": the link stayed open");
                    else if (node.Link.CloseReason != LinkCloseReason.WrongState)
                        bad.Add(role + " " + m.Key + ": closed with " + node.Link.CloseReason + " (expected WrongState)");
                    if (hub.TestDb.Calls.Values.Sum() != callsBefore || node.Link.SentCount != answersBefore)
                        bad.Add(role + " " + m.Key + ": the hub acted on it (database calls or an answer)");
                }
            Assert.IsEmpty(bad, string.Join("\n", bad.Take(30)));
        }

        /// <summary>
        /// The account operations a CLIENT may relay through a node, for every one of the 256 possible op bytes and every role, against CLUSTER_WIRE.md section 5 written down here: login, register, list, create, delete, enter, leave, change password, resume and log out
        /// everywhere only through a CITY; logout, ping and redeem through any node; the dev login, every server-to-client op and every byte that is not an operation through nobody. (The account front must ask <c>NodeSession.MayRelayAccountOp</c> for every frame it decrypts.)
        /// </summary>
        [Test]
        public void Verify_MayRelayAccountOp_MatchesTheWireDocumentForEveryByteAndRole()
        {
            var allowed = new Dictionary<byte, string>
            {
                { 0x01, "c" }, { 0x02, "c" }, { 0x04, "c" }, { 0x05, "c" }, { 0x06, "c" }, { 0x07, "c" }, { 0x08, "c" }, { 0x09, "c" },
                { 0x0A, "cdz" }, { 0x0B, "cdz" }, { 0x0C, "cdz" }, { 0x0D, "c" }, { 0x0E, "c" },
            };
            hub = NewHub();
            var bad = new List<string>();
            foreach (string role in AllRoles)
            {
                FakeNode node = ConnectRole(role);
                for (int b = 0; b < 256; b++)
                {
                    bool expected = allowed.TryGetValue((byte)b, out string roles) && roles.IndexOf(role[0]) >= 0;
                    if (node.Session.MayRelayAccountOp((byte)b) != expected)
                        bad.Add(role + " 0x" + b.ToString("x2") + ": the hub says " + !expected + ", the wire document says " + expected);
                }
            }
            for (int b = 0; b < 256; b++)
                if (LinkAcl.MayRelayAccountOp(LinkRole.None, (byte)b) || LinkAcl.MayRelayAccountOp(LinkRole.City | LinkRole.Dungeon, (byte)b))
                    bad.Add("a link without exactly one role may relay 0x" + b.ToString("x2"));
            Assert.IsEmpty(bad, string.Join("\n", bad.Take(30)));
        }

        // ====================================================================== text a node supplies
        /// <summary>
        /// Every free text field a node controls (the claimed address, a violation reason, a report's detail, a share key, a preset key, a member, a nonce, a section's text, a run id, an opaque client frame, even bytes of a message the hub refuses) carries a unique marker. The
        /// marker must reach the audit trail only where the design puts it (a report's detail) and NEVER the hub's log or its metric series: a node cannot write into the operator's log, and cannot make a new series.
        /// </summary>
        [Test]
        public void Verify_TextANodeSupplies_NeverReachesTheLogOrTheMetricNames()
        {
            hub = NewHub(wrapDb: true);
            string tag = "CANARY" + Guid.NewGuid().ToString("N").Substring(0, 12);
            FakeNode city = FakeNode.Connect(hub, "city-1");
            FakeNode dungeon = FakeNode.Connect(hub, "dungeon-1", NodeRole.Dungeon);
            long k = city.NextConnKey();
            city.SendMessage(new LinkClientOpen(k, tag + "-claimed-address"));
            city.SendMessage(new LinkClientViolation(k, tag + " violation reason", 500));
            city.SendMessage(new LinkClientFrame(k, Encoding.ASCII.GetBytes(tag + " frame")));
            Assert.IsNotNull(city.Call(new RpcReport(ReportKind.Evidence, "", tag + " report detail")));
            Assert.IsNotNull(city.Call(new RpcAllocateRun(tag + "-share", tag + "-preset", new[] { tag + "-member" })));
            Assert.IsNotNull(city.Call(new RpcSave(new LinkToken(Ids.New(), "city", 1), 1, Seed.Set("profile", tag + " section text", tag + "-nonce"))));
            Assert.IsNotNull(city.Call(new RpcBeginTransfer(new LinkToken(Ids.New(), "city", 1), 1, Seed.Set(), "city-2", "")));
            Assert.IsNotNull(city.Call(new RpcBeginTransfer(new LinkToken(Ids.New(), "city", 1), 1, Seed.Set(), "", "", LinkRole.City)));
            dungeon.SendMessage(new LinkRunReady(tag + "-run"));
            dungeon.SendMessage(new LinkRunEnded(tag + "-run", RunEndKind.Failed));
            // a message the hub refuses: the marker is in its bytes (a ClientFrame with a trailing byte)
            byte[] refused = LinkCodec.Encode(new LinkClientFrame(k, Encoding.ASCII.GetBytes(tag + " refused")));
            FakeNode refusedNode = FakeNode.Connect(hub, "city-2");
            refusedNode.SendBytes(refused.Concat(Encoding.ASCII.GetBytes(tag)).ToArray());
            Assert.IsFalse(refusedNode.Link.IsOpen, "a message with trailing bytes was accepted");
            Assert.IsTrue(Wait.Until(() => hub.Core.Database.QueueDepth == 0 && city.Session.SystemItems == 0 && dungeon.Session.SystemItems == 0, 8000));
            Thread.Sleep(200);
            hub.Core.Context.FlushLog();
            string log = hub.Log.All();
            string series = string.Join("\n", hub.Metrics.Names());
            Assert.IsFalse(log.Contains(tag), "a node's text reached the hub's log:\n" + string.Join("\n", log.Split('\n').Where(l => l.Contains(tag)).Take(5)));
            Assert.IsFalse(series.Contains(tag), "a node's text became a metric series name");
            Assert.IsTrue(hub.RawDb.ReadAudit(10_000, null).Any(a => a.Detail.Contains(tag)), "the report's detail is the one place the marker is expected (the test would prove nothing otherwise)");
        }

        /// <summary>
        /// "Printable text" is what every free text field of the link may hold (a claimed address, a violation reason, a report's detail): the check refuses control characters, line separators, zero-width characters and bidirectional overrides. It does NOT refuse the
        /// other characters that print as nothing (Unicode TAG characters, which can carry a hidden message, variation selectors, fillers, a private-use character): a node can put text into an audit row or a log line that an operator reading it cannot see.
        /// </summary>
        [Test]
        public void Verify_InvisibleUnicode_IsRefusedInTheTextANodeSupplies()
        {
            var invisible = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("a TAG letter (U+E0041)", char.ConvertFromUtf32(0xE0041)),
                new KeyValuePair<string, string>("a TAG begin (U+E0001)", char.ConvertFromUtf32(0xE0001)),
                new KeyValuePair<string, string>("variation selector 16 (U+FE0F)", char.ConvertFromUtf32(0xFE0F)),
                new KeyValuePair<string, string>("Mongolian vowel separator (U+180E)", char.ConvertFromUtf32(0x180E)),
                new KeyValuePair<string, string>("Hangul filler (U+3164)", char.ConvertFromUtf32(0x3164)),
                new KeyValuePair<string, string>("Braille blank (U+2800)", char.ConvertFromUtf32(0x2800)),
                new KeyValuePair<string, string>("combining grapheme joiner (U+034F)", char.ConvertFromUtf32(0x034F)),
                new KeyValuePair<string, string>("a private-use character (U+E000)", char.ConvertFromUtf32(0xE000)),
            };
            var accepted = new List<string>();
            foreach (KeyValuePair<string, string> kv in invisible)
            {
                try { new LinkClientOpen(1, "10.0.0." + kv.Value + "1"); accepted.Add(kv.Key + " in a claimed address"); } catch (ProtocolException) { }
                try { new LinkClientViolation(1, "reason" + kv.Value, 100); accepted.Add(kv.Key + " in a violation reason"); } catch (ProtocolException) { }
                try { new RpcReport(ReportKind.Info, "", "detail" + kv.Value); accepted.Add(kv.Key + " in a report detail"); } catch (ProtocolException) { }
            }
            Assert.IsEmpty(accepted, "text that prints as nothing was accepted from a node:\n" + string.Join("\n", accepted));
        }

        /// <summary>The metric series do not grow with the ids a node invents: after a warm-up that touches every operation, five thousand more requests with fresh request ids, lane keys, character ids, transfer ids, tokens, connection keys and texts add no series.</summary>
        [Test]
        public void Verify_MetricSeries_DoNotGrowWithTheIdsANodeInvents()
        {
            hub = NewHub();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            var rng = new Random(77);
            void Drive(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    string id = Ids.New();
                    var token = new LinkToken(id, rng.Next(2) == 0 ? "city" : "dungeon:" + Ids.New().Substring(0, 8), 1 + rng.Next(5));
                    RpcBody body;
                    switch (rng.Next(9))
                    {
                        case 0: body = new RpcRenewLease(token); break;
                        case 1: body = new RpcSave(token, rng.Next(5), Seed.Set("profile", "{\"i\":" + i + "}")); break;
                        case 2: body = new RpcRelease(token, rng.Next(5), null); break;
                        case 3: body = new RpcGetCharacterHeader(id); break;
                        case 4: body = new RpcReport(ReportKind.Info, "", "detail " + Ids.New()); break;
                        case 5: body = new RpcAcceptTransfer(id, Ids.New()); break;
                        case 6: body = new RpcAbortTransfer(token, Ids.New()); break;
                        case 7: body = new RpcAcquireLease(id, "city"); break;
                        default: body = new RpcBeginTransfer(token, 1, Seed.Set(), "city-2", ""); break;
                    }
                    node.AckedUpTo = node.NextRequestId - 1;
                    node.Send(body, 30_000);
                    if (i % 150 == 149)
                        Assert.IsTrue(Wait.Until(() => node.Session.Outstanding == 0, 15_000), "the hub did not answer");
                    if (i % 7 == 0)
                    {
                        long key = node.NextConnKey();
                        node.SendMessage(new LinkClientOpen(key, "10.9." + rng.Next(255) + "." + rng.Next(255)));
                        node.SendMessage(new LinkClientClosed(key));
                    }
                }
                Assert.IsTrue(Wait.Until(() => node.Session.Outstanding == 0, 30_000));
            }
            Drive(600);
            int warm = hub.Metrics.Names().Count;
            Drive(5000);
            int after = hub.Metrics.Names().Count;
            TestContext.Out.WriteLine("MEASURE metric series after 600 requests: " + warm + ", after 5,600: " + after + " (4-core shared container, .NET 8 JIT)");
            Assert.LessOrEqual(after, warm + 3, "the metric series grew from " + warm + " to " + after + " while a node invented ids: " + string.Join(", ", hub.Metrics.Names().Where(n => n.Contains("{")).Take(12)));
            Assert.Less(after, 300, "more than 300 metric series");
        }

        // ====================================================================== a million invented ids through the real handler
        private sealed class CountingLink : ILink
        {
            private long messages, bytes;
            private int closeReason;
            private volatile bool open = true;

            public CountingLink(ulong id, string nodeId)
            {
                LinkId = id;
                NodeId = nodeId;
            }

            public ulong LinkId { get; }
            public string NodeId { get; }
            public bool IsOpen => open;
            public long QueuedBytes => 0;
            public int QueuedMessages => 0;
            public LinkCloseReason CloseReason => (LinkCloseReason)Volatile.Read(ref closeReason);
            public long Messages => Interlocked.Read(ref messages);
            public long Bytes => Interlocked.Read(ref bytes);

            public EnqueueResult Send(byte[] message, LinkPriority priority)
            {
                if (!open)
                    return EnqueueResult.Closed;
                Interlocked.Increment(ref messages);
                Interlocked.Add(ref bytes, message.Length);
                return EnqueueResult.Queued;
            }

            public void Close(LinkCloseReason reason)
            {
                Interlocked.CompareExchange(ref closeReason, (int)reason, 0);
                open = false;
            }

            public void CloseAfterFlush(LinkCloseReason reason, int flushMs) => Close(reason);
        }

        /// <summary>
        /// ONE MILLION MESSAGES with invented ids through the real handler (decode, ledger, scheduler, database service) on one link that sends nothing but junk with fresh keys: requests with rising ids and a lagging acknowledgement, requests with random 64-bit ids,
        /// resolves of ids nobody sent, heartbeats that acknowledge numbers from the future, renewals with a new lane key each. Afterwards: the managed heap is where it was, the ledger holds no more than its bounds, the scheduler and the grant table hold nothing,
        /// and nobody else's state moved.
        /// </summary>
        [Test]
        public void Verify_AMillionInventedIds_ThroughTheHandler_GrowNothing()
        {
            hub = NewHub();
            FakeNode neighbour = FakeNode.Connect(hub, "city-1");
            AuthenticatedNode auth = FakeNodes.Auth("rogue-1", NodeRole.City);
            if (hub.Allow.Current.TryGet("rogue-1", out NodeEntry entry))
                auth.Entry = entry;
            NodeAdmission admission = hub.Core.Registry.Admit(auth);
            Assert.IsTrue(admission.Accepted);
            var link = new CountingLink(auth.LinkId, "rogue-1");
            NodeSession s = hub.Core.Registry.Attach(link);
            Assert.IsNotNull(s);
            s.AcceptReport(new LinkCapacity(100, 4));
            hub.Core.Database.OpenGate(s, false);
            ILinkListener handler = hub.Core.Handler;
            var rng = new Random(2026);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long heapBefore = GC.GetTotalMemory(true);
            const int total = 1_000_000;
            const int phaseA = 600_000;
            ulong nextId = 1;
            ulong hbSeq = 0;
            long conn = 0;
            long peakHeap = heapBefore;
            var sw = Stopwatch.StartNew();
            int sent = 0;
            for (int i = 0; i < total; i++)
            {
                if (!link.IsOpen)
                    break; // nothing in this mix is a reason for the hub to end the link: the assertion below says so
                bool jump = i >= phaseA; // phase B: ids and acknowledgements that jump to the top of the number range (the node burns its own id space)
                byte[] m;
                int kind = rng.Next(20);
                if (kind < 9)
                {
                    // a request with a rising id and an acknowledgement that lags 200 behind
                    m = LinkCodec.Encode(new LinkRequest(nextId, 100, nextId > 200 ? nextId - 200 : 0, new RpcRenewLease(new LinkToken(Ids.New(), "city", 1))));
                    nextId++;
                }
                else if (kind < 12)
                {
                    // a request with a lane key (the character) of its own every time
                    m = LinkCodec.Encode(new LinkRequest(nextId, 100, nextId > 200 ? nextId - 200 : 0, new RpcGetCharacterHeader(Ids.New())));
                    nextId++;
                }
                else if (kind < 14)
                {
                    // a report (a database door with a budget)
                    m = LinkCodec.Encode(new LinkRequest(nextId, 100, nextId > 200 ? nextId - 200 : 0, new RpcReport(ReportKind.Info, "", "junk " + i)));
                    nextId++;
                }
                else if (kind < 17)
                {
                    // a resolve of an id nobody sent (a tombstone); in phase B of a random 64-bit one
                    ulong id = jump ? (ulong)rng.NextInt64(1, long.MaxValue) : nextId + (ulong)rng.Next(1, 500);
                    m = LinkCodec.Encode(new LinkResolveRequest(id, RpcOp.Save));
                }
                else if (kind == 17)
                {
                    // a duplicate of a recent id (the stored answer is sent again, nothing runs again)
                    ulong id = nextId > 50 ? nextId - 1 - (ulong)rng.Next(0, 40) : 1;
                    m = LinkCodec.Encode(new LinkRequest(id, 100, 0, new RpcRenewLease(new LinkToken(Ids.New(), "city", 1))));
                }
                else if (kind == 18)
                {
                    // client plane churn with keys that increase (a connection opened and closed at once)
                    long key = ++conn;
                    handler.OnMessage(link, LinkCodec.Encode(new LinkClientOpen(key, "10.8." + rng.Next(255) + "." + rng.Next(255))));
                    m = LinkCodec.Encode(new LinkClientClosed(key));
                }
                else
                {
                    // a heartbeat: an acknowledgement that is honest in phase A and comes from the future in phase B
                    m = LinkCodec.Encode(new LinkHeartbeat(++hbSeq, jump ? ulong.MaxValue : (nextId > 100 ? nextId - 100 : 0), new LinkLoad(1, 0, 5, 0)));
                }
                if (jump && rng.Next(10) == 0)
                {
                    // and now and then a request with a random 64-bit id
                    m = LinkCodec.Encode(new LinkRequest((ulong)rng.NextInt64(2, long.MaxValue), 100, 0, new RpcGetCharacterHeader(Ids.New())));
                }
                handler.OnMessage(link, m);
                sent++;
                if (i % 2000 == 0)
                {
                    while (hub.Core.Database.QueueDepth > 2000)
                        Thread.Sleep(1); // the sender is one thread: let the workers keep up so that the queue is not what is measured
                    if (i % 100_000 == 0)
                        peakHeap = Math.Max(peakHeap, GC.GetTotalMemory(false));
                }
            }
            long sendMs = sw.ElapsedMilliseconds;
            bool linkOpen = link.IsOpen;
            Wait.Until(() => hub.Core.Database.QueueDepth == 0 && s.Outstanding == 0, 60_000);
            Thread.Sleep(300);
            int entries = s.Ledger.Count;
            int tombs = s.Ledger.Tombstones;
            long ledgerBytes = s.Ledger.Bytes;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long heapAfter = GC.GetTotalMemory(true);
            TestContext.Out.WriteLine("MEASURE one link, " + total + " junk messages with invented ids in " + sendMs / 1000.0 + " s: link still open " + linkOpen + (linkOpen ? "" : " (closed: " + link.CloseReason + ")") + "; hub answered " + link.Messages + " messages (" + link.Bytes / (1024 * 1024) + " MiB); ledger entries " + entries + ", tombstones " + tombs + ", ledger bytes " + ledgerBytes + "; managed heap " + heapBefore / (1024 * 1024) + " MiB -> " + heapAfter / (1024 * 1024) + " MiB retained (peak sampled without a collection: " + peakHeap / (1024 * 1024) + " MiB); messages the hub executed " + hub.Core.Database.Stats.Executed + ", duplicates " + hub.Core.Database.Stats.Duplicates + ", replays " + hub.Core.Database.Stats.Replays + ", busy " + hub.Core.Database.Stats.Busy + " (4-core shared container, .NET 8 JIT)");
            Assert.LessOrEqual(entries, hub.Core.Context.Limits.MaxDedupeEntriesPerNode, "the ledger holds more results than its bound");
            Assert.LessOrEqual(tombs, hub.Core.Context.Limits.MaxTombstonesPerNode, "the ledger holds more tombstones than its bound");
            Assert.Less(heapAfter - heapBefore, 48L * 1024 * 1024, "the managed heap grew by " + (heapAfter - heapBefore) / (1024 * 1024) + " MiB over " + total + " invented ids (PLACEHOLDER bound 48 MiB: the ledger's own bounds)");
            Assert.AreEqual(0, hub.Core.Database.QueueDepth);
            Assert.AreEqual(0, hub.Core.Grants.Outstanding);
            Assert.AreEqual(0UL, neighbour.Session.Ledger.Floor, "the neighbour's ledger floor moved");
            Assert.AreEqual(0, neighbour.Session.Ledger.Count + neighbour.Session.Ledger.Tombstones, "the neighbour's ledger gained entries");
            Assert.IsNotNull(neighbour.Call(new RpcReport(ReportKind.Info, "", "still served")), "the neighbour is no longer served");
            Assert.AreEqual(0, hub.Core.Database.Stats.Faults, "a worker faulted");
            Assert.IsTrue(linkOpen, "the hub ended the link after " + sent + " messages (" + link.CloseReason + ") although nothing in the mix is a violation");
            Assert.AreEqual(total, sent, "the loop stopped early");
        }

        // ====================================================================== what the counted bytes of a queued request really cost
        /// <summary>
        /// The per-link bound on queued requests is in WIRE bytes (32 MiB), but a request waits as decoded .NET objects (UTF-16 strings, dictionaries). With the database stalled (every worker blocked in a call), one link fills the bound with maximum-size saves (512 KiB each);
        /// this measures what the hub holds then, per link: the number to multiply by the number of nodes that can be compromised at once. The bound itself is checked: the request that would pass 32 MiB is answered Busy.
        /// </summary>
        [Test]
        public void Verify_QueuedRequests_WhatOneLinkPinsInMemory_WhenTheDatabaseStalls()
        {
            var gate = new ManualResetEventSlim(false);
            try
            {
                hub = NewHub(wrapDb: true, tuneOptions: o => o.TimeSource = SystemTimeSource.Instance);
                hub.TestDb.Hook = m =>
                {
                    if (m == "Save")
                        gate.Wait(60_000);
                };
                FakeNode node = FakeNode.Connect(hub, "rogue-1");
                var rng = new Random(3);
                string a = Noise(rng, 262_000), b = Noise(rng, 262_000);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long before = GC.GetTotalMemory(true);
                long wire = 0;
                int sent = 0;
                for (int i = 0; i < 90; i++)
                {
                    var set = SaveSet.Of(Seed.Nonce(), new Dictionary<string, string> { { "inventory", a }, { "wallet", b } });
                    byte[] bytes = LinkCodec.Encode(new LinkRequest(node.NextRequestId, 60_000, 0, new RpcSave(new LinkToken(Ids.New(), "city", 1), 1, set)));
                    node.Send(new RpcSave(new LinkToken(Ids.New(), "city", 1), 1, set), 60_000);
                    wire += bytes.Length;
                    sent++;
                }
                long busy = hub.Core.Database.Stats.Busy;
                long admitted = sent - busy;
                long queuedWire = admitted * (wire / sent);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                long after = GC.GetTotalMemory(true);
                long retained = after - before;
                TestContext.Out.WriteLine("MEASURE the database stalled: one link had " + admitted + " of " + sent + " maximum-size saves admitted (" + queuedWire / (1024 * 1024) + " MiB of wire bytes counted against the bound of " + hub.Core.Context.Limits.MaxQueuedBytesPerLink / (1024 * 1024) + " MiB), " + busy + " answered Busy; the managed heap holds " + retained / (1024 * 1024) + " MiB more: " + (retained / (double)Math.Max(1, queuedWire)).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " bytes of heap per counted wire byte (4-core shared container, .NET 8 JIT)");
                Assert.Greater(busy, 0, "the per-link bound never answered Busy");
                Assert.LessOrEqual(queuedWire, hub.Core.Context.Limits.MaxQueuedBytesPerLink + wire / sent, "the link queued more wire bytes than its bound");
                // PLACEHOLDER: a counted byte may cost at most 3 bytes of heap (UTF-16 text alone is 2)
                Assert.LessOrEqual(retained, 3 * queuedWire, "the heap holds " + retained / (1024 * 1024) + " MiB for " + queuedWire / (1024 * 1024) + " MiB of counted wire bytes");
            }
            finally
            {
                gate.Set();
            }
        }

        private static string Noise(Random rng, int chars)
        {
            var bytes = new byte[chars * 3 / 4 + 3];
            rng.NextBytes(bytes);
            string s = Convert.ToBase64String(bytes);
            return s.Substring(0, Math.Min(chars, s.Length));
        }
    }
}
