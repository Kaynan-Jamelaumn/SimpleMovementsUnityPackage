#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Helpers of the node-side tests (test code only; every name starts with Node so that it cannot collide with the other cluster test files).</summary>
    internal static class NodeKit
    {
        public static bool WaitFor(Func<bool> condition, int timeoutMs = 10_000, int stepMs = 2)
        {
            long end = MonotonicClock.NowMs() + timeoutMs;
            while (MonotonicClock.NowMs() < end)
            {
                if (condition())
                    return true;
                Thread.Sleep(stepMs);
            }
            return condition();
        }

        public const string Allow =
            "node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1\n" +
            "node city-2 role=city serial=2 cidr=127.0.0.0/8 advertise=127.0.0.1:7002 kid=k1\n" +
            "node dungeon-1 role=dungeon serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7101 kid=k1\n";

        public static SaveSet Set(string nonce, string section, string text)
        {
            var s = new SaveSet { Nonce = nonce };
            s.Sections[section] = text;
            return s;
        }

        public static string Nonce() => Ids.New();

        /// <summary>The folder <c>parts</c> of the repository (found from this test file's own location: the harness compiles it from the repository).</summary>
        public static string FindRepoFolder(params string[] parts) => FindRepoFolderFrom(null, parts);

        private static string FindRepoFolderFrom(string unused, string[] parts, [System.Runtime.CompilerServices.CallerFilePath] string here = "")
        {
            string dir = Path.GetDirectoryName(here);
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = Path.Combine(new[] { dir }.Concat(parts).ToArray());
                if (Directory.Exists(candidate))
                    return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        public static ClusterTiming FastTiming() => new ClusterTiming { RpcMs = 300, HeartbeatMs = 500 };
    }

    internal sealed class NodeTestLog : ILogSink
    {
        public readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();

        public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            string line = level + " " + category + ": " + message;
            if (fields != null)
                foreach (KeyValuePair<string, string> kv in fields)
                    line += " " + kv.Key + "=" + kv.Value;
            Lines.Enqueue(line);
        }

        public string All() => string.Join("\n", Lines.ToArray());

        public bool Contains(string text) => All().IndexOf(text, StringComparison.Ordinal) >= 0;
    }

    internal sealed class NodeTestMetrics : IMetrics
    {
        private sealed class C : ICounter
        {
            public long Value;
            public void Inc(double by = 1.0) => Interlocked.Add(ref Value, (long)by);
        }

        private sealed class G : IGauge
        {
            public double Value;
            public void Set(double value) => Value = value;
            public void Add(double delta) => Value += delta;
        }

        private sealed class H : IHistogram
        {
            public long Count;
            public void Observe(double value) => Interlocked.Increment(ref Count);
        }

        private readonly ConcurrentDictionary<string, C> counters = new ConcurrentDictionary<string, C>();
        private readonly ConcurrentDictionary<string, G> gauges = new ConcurrentDictionary<string, G>();
        private readonly ConcurrentDictionary<string, H> hists = new ConcurrentDictionary<string, H>();

        public ICounter Counter(string name, string help = "") => counters.GetOrAdd(name, _ => new C());

        public IGauge Gauge(string name, string help = "") => gauges.GetOrAdd(name, _ => new G());

        public IHistogram Histogram(string name, string help = "", double[] bounds = null) => hists.GetOrAdd(name, _ => new H());

        public long Count(string name) => counters.TryGetValue(name, out C c) ? Interlocked.Read(ref c.Value) : 0;

        public double GaugeValue(string name) => gauges.TryGetValue(name, out G g) ? g.Value : double.NaN;

        public long HistCount(string name) => hists.TryGetValue(name, out H h) ? Interlocked.Read(ref h.Count) : 0;

        public IReadOnlyList<string> Names() => counters.Keys.Concat(gauges.Keys).Concat(hists.Keys).OrderBy(k => k, StringComparer.Ordinal).ToList();
    }

    // ====================================================================== the fake hub
    public enum HubFaultKind
    {
        None = 0,
        /// <summary>The request is never seen (no entry): a later Resolve says NotExecuted.</summary>
        DropRequest,
        /// <summary>It executes and is stored, but the response is never sent.</summary>
        ExecuteDropResponse,
        /// <summary>It executes at once; the response is sent after Ms.</summary>
        DelayResponse,
        /// <summary>The link is closed before the request runs (it never runs).</summary>
        CloseBeforeExecute,
        /// <summary>It runs, is stored, and the link is closed without the response.</summary>
        CloseAfterExecute,
        /// <summary>It runs, the response is sent, then the link is closed.</summary>
        CloseAfterResponse,
        /// <summary>The request stays in flight for Ms and then runs and answers (a Resolve meanwhile says InFlight).</summary>
        Hold,
        /// <summary>The request is executed twice by the hub's own mistake (a defect the node must survive: never used to test the node's correctness, only the detector).</summary>
        ExecuteTwice,
        /// <summary>The hub answers that the request did NOT run (Outcome and Refuse say how: busy, expired, refused...) and tombstones it. Nothing executes.</summary>
        AnswerNotRun,
        /// <summary>The hub answers a request that ran with this database status and no result (nothing executes: a scripted verdict).</summary>
        AnswerStatus,
        /// <summary>The hub answers with whatever <see cref="HubFault.Override"/> builds (a hostile or broken hub): nothing executes.</summary>
        Override,
        /// <summary>It runs once and the SAME response is delivered twice (a duplicate delivery the node must ignore).</summary>
        DuplicateResponse,
    }

    internal sealed class HubFault
    {
        public HubFaultKind Kind;
        public int Ms;
        public RpcOutcome Outcome = RpcOutcome.Busy;
        public RefuseReason Refuse = RefuseReason.None;
        public DbStatus Status = DbStatus.Ok;
        public Func<LinkRequest, LinkResponse> Override;
        public static readonly HubFault None = new HubFault();
        public static HubFault Of(HubFaultKind kind, int ms = 0) => new HubFault { Kind = kind, Ms = ms };
    }

    internal sealed class HubRequestInfo
    {
        public string NodeId = "";
        public ulong LinkId;
        public LinkRequest Request;
        /// <summary>1-based count of requests this rig received (all nodes, all links).</summary>
        public int Ordinal;
    }

    /// <summary>The record of one execution of a request at the hub (what the soak checks).</summary>
    internal sealed class HubExecution
    {
        public string NodeId = "";
        public string Incarnation = "";
        public ulong RequestId;
        public RpcOp Op;
        public string CharacterId = "";
        public string Nonce = "";
        public DbStatus Status;
        public long Version;
        /// <summary>Which instance of the hub executed it (1 = the first; every <see cref="NodeHubRig.Restart"/> makes a new one) and the order of executions in the rig.</summary>
        public int HubInstance;
        public long Seq;
    }

    /// <summary>
    /// A hub for the node-side tests: the REAL secure transport (<see cref="SecureTcpServer"/>) and the real codecs, with a real database (<see cref="LocalFileDatabase"/>) behind it and the exactly-once rules of CLUSTER_SPEC E2/E3 in front of it
    /// (a dedupe table per node incarnation, in-order processing on the link's thread, Resolve answers, tombstones for ids it never saw, Unknown after a restart). Every behaviour that is hostile or faulty is SCRIPTED per test: <see cref="Script"/> decides what
    /// happens to each request, <see cref="Restart"/> forgets the hub's memory like a killed process, <see cref="KillLinks"/> drops the connections.
    /// </summary>
    internal sealed class NodeHubRig : IDisposable, ILinkListener, INodeAdmitter
    {
        public sealed class Slot
        {
            public string NodeId = "";
            public string Incarnation = "";
            public long Generation;
            public readonly Dictionary<ulong, Entry> Entries = new Dictionary<ulong, Entry>();
            public ulong UnknownBelow = ulong.MaxValue;
            public bool SawRequest;
            public ulong AckedUpTo;
            public bool ReportSeen;
            /// <summary>The instance of the hub that made this slot: after a <see cref="Restart"/> the slot is a dead process's memory and nothing may execute for it.</summary>
            public int Instance;
        }

        public sealed class Entry
        {
            public int State; // 0 in flight, 1 done, 2 tombstone
            public LinkResponse Response;
            public RpcOp Op;
        }

        public readonly ServerIdentity Identity;
        public readonly ClusterSecrets Secrets;
        public readonly NodeAllowListHolder AllowList = new NodeAllowListHolder();
        public SecureTcpOptions Options;
        public SecureTcpServer Server;
        public readonly LocalFileDatabase Db;
        public readonly string Folder;
        public readonly NodeTestLog Log = new NodeTestLog();
        private readonly object gate = new object();
        private readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        private readonly Dictionary<ulong, ILink> links = new Dictionary<ulong, ILink>();
        private readonly Dictionary<ulong, string> linkNode = new Dictionary<ulong, string>();
        private readonly Dictionary<ulong, LinkRole> linkRole = new Dictionary<ulong, LinkRole>();
        public readonly List<ClusterMessage> Received = new List<ClusterMessage>();
        public readonly List<HubExecution> Executions = new List<HubExecution>();
        public readonly List<ClusterMessage> Sent = new List<ClusterMessage>();
        private int ordinal;
        private int hubInstance = 1;
        private readonly object execGate = new object();
        private long executionSeq;
        private long welcomes;
        private bool disposed;
        public long HubClockOffsetMs;
        public int Port;
        public readonly List<string> ReportsSeen = new List<string>();
        /// <summary>The most requests the hub had accepted and not answered at the same moment (for the node's outstanding cap).</summary>
        public int MaxHeldSeen;
        /// <summary>
        /// Does the hub still show the HEADER of a character to the node that released it? (CLUSTER_WIRE: the header is shown "only for a character the node holds a lease, ticket or grant for"; whether a character the node has JUST released still counts is the hub's
        /// choice.) True: it does (so the node can prove that a Release whose answer was lost landed). False: it answers Refused(NotHeld).
        /// </summary>
        public bool ShowHeaderAfterRelease = true;
        private readonly HashSet<string> released = new HashSet<string>(StringComparer.Ordinal);

        // ---- the trail: a bounded, timestamped record of what the hub saw and did (links, requests, resolves, executions, answers), printed when a check of a soak fails so that a duplicate can be explained, not guessed at
        private readonly ConcurrentQueue<string> trail = new ConcurrentQueue<string>();
        private readonly System.Diagnostics.Stopwatch trailClock = System.Diagnostics.Stopwatch.StartNew();
        private int trailCount;
        public const int TrailLimit = 60_000;

        public void Note(string line)
        {
            trail.Enqueue(trailClock.ElapsedMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + "ms t" + Thread.CurrentThread.ManagedThreadId + " " + line);
            if (Interlocked.Increment(ref trailCount) > TrailLimit && trail.TryDequeue(out _))
                Interlocked.Decrement(ref trailCount);
        }

        /// <summary>The trail lines that mention any of <paramref name="needles"/> (request ids are written as <c>#id</c>, nonces and character ids as they are), oldest first.</summary>
        public List<string> TrailMentioning(params string[] needles)
        {
            var found = new List<string>();
            foreach (string line in trail.ToArray())
                foreach (string n in needles)
                    if (!string.IsNullOrEmpty(n) && line.IndexOf(n, StringComparison.Ordinal) >= 0)
                    {
                        found.Add(line);
                        break;
                    }
            return found;
        }

        /// <summary>Everything the trail holds from <paramref name="pad"/> lines before the first line that mentions a needle to <paramref name="pad"/> lines after the last one (at most <paramref name="cap"/> lines, the interesting ones kept).</summary>
        public List<string> TrailSlice(string[] needles, int pad = 6, int cap = 300)
        {
            string[] all = trail.ToArray();
            int first = -1, last = -1;
            for (int i = 0; i < all.Length; i++)
                foreach (string n in needles)
                    if (!string.IsNullOrEmpty(n) && all[i].IndexOf(n, StringComparison.Ordinal) >= 0)
                    {
                        if (first < 0)
                            first = i;
                        last = i;
                        break;
                    }
            var slice = new List<string>();
            if (first < 0)
                return slice;
            for (int i = Math.Max(0, first - pad); i <= Math.Min(all.Length - 1, last + pad); i++)
                slice.Add(all[i]);
            if (slice.Count > cap)
                slice = slice.Take(cap / 2).Concat(new[] { "... (" + (slice.Count - cap) + " lines left out) ..." }).Concat(slice.Skip(slice.Count - cap / 2)).ToList();
            return slice;
        }

        // ---- scripting
        public Func<HubRequestInfo, HubFault> Script = r => HubFault.None;
        /// <summary>Admission override: a non-null answer refuses (or accepts) the node whatever the registry says.</summary>
        public Func<AuthenticatedNode, NodeAdmission> AdmitOverride;
        public Func<AuthenticatedNode, WelcomeInfo, WelcomeInfo> WelcomeOverride;
        /// <summary>Called on the link's reader thread for every message that is not a request (heartbeat, report, client plane...).</summary>
        public Action<ILink, ClusterMessage> OnOther;
        public Func<LinkAllocateScript, RpcAllocateRunResult> AllocateScript;
        public int TRpcMs = 300;
        public int THbMs = 500;
        public bool AnswerHeartbeats = true;

        public sealed class LinkAllocateScript
        {
            public RpcAllocateRun Body;
        }

        public NodeHubRig(Action<SecureTcpOptions> tune = null)
        {
            Identity = ServerIdentity.Generate();
            Secrets = ClusterSecrets.Create("k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray(), "k0", Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray());
            Assert.IsTrue(AllowList.TryLoadText(NodeKit.Allow, out IReadOnlyList<NodeAllowListError> errors), string.Join("; ", errors.Select(e => e.ToString())));
            Folder = Path.Combine(Path.GetTempPath(), "smnode-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Folder);
            Db = LocalFileDatabase.Open(Folder, new LocalFileOptions { FlushToDisk = false });
            Options = new SecureTcpOptions
            {
                PollIntervalMs = 10, PreAuthTimeoutMs = 2000, IdleTimeoutMs = 0, WriteTimeoutMs = 3000, StopTimeoutMs = 5000, SupersedeWaitMs = 3000, ConnectTimeoutMs = 2000, HandshakeTimeoutMs = 4000,
                ConnectBurstPerSource = 1_000_000, ConnectPerSecondPerSource = 1_000_000, ConnectBurstPerNode = 1_000_000, ConnectPerSecondPerNode = 1_000_000, MaxRecordsPerSecond = 0,
                ReconnectBaseMs = 5, ReconnectCapMs = 50,
            };
            tune?.Invoke(Options);
            StartServer();
        }

        private void StartServer()
        {
            Server = new SecureTcpServer(Options, Identity, AllowList, Secrets, this, this, new ClusterDiagnostics(Log, null));
            Server.Start();
            Port = Server.LocalEndPoint.Port;
            Options.Port = Port;
        }

        public NodeCredentials Mint(string nodeId, NodeRole role, uint serial, string kid = "k1") =>
            NodeCredentials.Create(nodeId, role, serial, kid, Secrets.DeriveNodeSecret(kid, nodeId, role, serial));

        public NodeCredentials City1() => Mint("city-1", NodeRole.City, 1);

        public long HubNow => UnixTime.NowMs() + HubClockOffsetMs;

        /// <summary>A NodeOptions for a node of this rig with fast timers (everything else default).</summary>
        public NodeOptions NodeOptionsFor(NodeCredentials creds, Action<NodeOptions> tune = null, IEnumerable<byte[]> pins = null)
        {
            var o = new NodeOptions
            {
                Hubs = new List<NodeEndpoint> { new NodeEndpoint("127.0.0.1", Port) },
                PinnedHubKeys = (pins ?? new[] { Identity.Current.Public }).ToList(),
                Credentials = new StaticNodeCredentialsProvider(creds),
                BuildId = BuildId.Current,
                TickMs = 5,
                StartupBudgetMs = 0,
                RefusalLimit = 0,
                WriteCallBudgetMs = 4000,
                OrphanTtlMs = 4000,
                SnapshotRefreshMs = 10,
            };
            o.Transport = Options.Clone();
            // an EXPLICIT idle limit: the default derives 3 x the announced heartbeat (1.5 s with the rig's 500 ms), which a loaded machine can overrun and which would then close a healthy link under a test. Tests of the idle limit set their own.
            o.Transport.IdleTimeoutMs = 60_000;
            o.Transport.BuildId = o.BuildId;
            tune?.Invoke(o);
            return o;
        }

        public NodeAgent StartAgent(NodeCredentials creds, Action<NodeOptions> tune = null, IMonotonicClock clock = null, bool waitWelcome = true)
        {
            var agent = new NodeAgent(NodeOptionsFor(creds, tune), clock);
            agent.Start();
            if (waitWelcome)
                Assert.IsTrue(agent.WaitForWelcome(10_000), "the node did not get a Welcome");
            return agent;
        }

        // ------------------------------------------------------------------ database helpers
        private int accountCounter;

        public CharacterRecord NewCharacter(string name = null, IDictionary<string, string> sections = null)
        {
            int n = Interlocked.Increment(ref accountCounter);
            AccountRecord a = Db.CreateAccount("acct" + n, "hash-" + n, HubNow).Value;
            DbResult<CharacterRecord> r = Db.CreateCharacter(a.Id, name ?? "Hero" + n, sections ?? new Dictionary<string, string> { { "inventory", "{}" }, { "card", "c" } }, 0, HubNow);
            Assert.AreEqual(DbStatus.Ok, r.Status, r.ToString());
            return r.Value;
        }

        /// <summary>A character of the hub's database with a lease taken THROUGH the node under test.</summary>
        public sealed class Leased
        {
            public string CharacterId = "";
            public LeaseToken Token;
            public HostRef Host;
            public long Version;
        }

        public Leased Lease(NodeAgent agent, string realm = "city")
        {
            CharacterRecord c = NewCharacter();
            HostIdentity id = agent.Identity;
            Assert.IsNotNull(id, "the node has no identity yet");
            var host = new HostRef(id.ServerId, id.Generation, realm);
            DbResult<LeaseGrant> g = agent.Database.AcquireLease(c.Id, "acct", host, 0, 0);
            Assert.IsTrue(g.IsOk, g.ToString());
            return new Leased { CharacterId = c.Id, Token = g.Value.Token, Host = host, Version = g.Value.Record.Version };
        }

        public Slot SlotOf(string nodeId)
        {
            lock (gate)
                return slots.TryGetValue(nodeId, out Slot s) ? s : null;
        }

        /// <summary>The reports the hub received (a copy; thread-safe).</summary>
        public List<string> ReportsCopy()
        {
            lock (gate)
                return ReportsSeen.ToList();
        }

        /// <summary>How many executed results of this node up to request id <paramref name="upTo"/> the hub still remembers (the ack lets it forget them).</summary>
        public int RememberedResults(string nodeId, ulong upTo)
        {
            lock (gate)
                return slots.TryGetValue(nodeId, out Slot s) ? s.Entries.Count(e => e.Key <= upTo && e.Value.State == 1) : 0;
        }

        public IReadOnlyList<ClusterMessage> ReceivedCopy()
        {
            lock (gate)
                return Received.ToList();
        }

        public int CountReceived<T>() where T : ClusterMessage
        {
            lock (gate)
                return Received.OfType<T>().Count();
        }

        public IReadOnlyList<T> ReceivedOf<T>() where T : ClusterMessage
        {
            lock (gate)
                return Received.OfType<T>().ToList();
        }

        public IReadOnlyList<HubExecution> ExecutionsCopy()
        {
            lock (gate)
                return Executions.ToList();
        }

        public long WelcomeCount => Interlocked.Read(ref welcomes);

        public int RequestCount => Volatile.Read(ref ordinal);

        public ILink LiveLink(string nodeId) => Server != null && Server.TryGetLink(nodeId, out ILink l) ? l : null;

        /// <summary>
        /// The live link of a node, waiting for it when it is not there yet (a node that has just been welcomed may not be registered at the transport for a moment, and one that was cut off is on its way back). A test that wants to SEND on the link asks for it
        /// here, so that a slow machine costs time and never a <see cref="NullReferenceException"/>.
        /// </summary>
        public ILink AwaitLiveLink(string nodeId, int timeoutMs = 10_000)
        {
            ILink found = null;
            Assert.IsTrue(NodeKit.WaitFor(() => (found = LiveLink(nodeId)) != null, timeoutMs), "no live link for " + nodeId + " within " + timeoutMs + " ms");
            return found;
        }

        public void KillLinks()
        {
            foreach (ILink l in Server.SnapshotLinks())
                l.Close(LinkCloseReason.Application);
        }

        /// <summary>
        /// Kills the links after making sure the node's link is registered at the transport: a node that has just been welcomed may not be (the Welcome is delivered before the listener hears of the link), and killing then would kill nothing: the test would wait for a flap
        /// that never comes. For a test that expects a flap right after the start; the chaos loops of the soaks use <see cref="KillLinks"/> (they must not wait).
        /// </summary>
        public void KillLiveLinks(string nodeId = "city-1")
        {
            AwaitLiveLink(nodeId);
            KillLinks();
        }

        /// <summary>A killed hub process: every connection drops and the hub's MEMORY (dedupe tables, tombstones, node slots) is gone; the database survives. The new instance listens on the same port.</summary>
        public void Restart(int downMs = 0)
        {
            Note("RESTART begins (instance " + Volatile.Read(ref hubInstance) + ")");
            Server.Dispose();
            lock (execGate)
            {
                // an execution that had started is finished first (the database write of the dead process was already under way); what had not started never will: Execute refuses a slot of an older instance
                lock (gate)
                {
                    slots.Clear();
                    links.Clear();
                    linkNode.Clear();
                    linkRole.Clear();
                    hubInstance++;
                    // (what the hub can say about a release it already did comes from the DATABASE, so a restart does not make it forget)
                }
            }
            if (downMs > 0)
                Thread.Sleep(downMs);
            StartServer();
            Note("RESTART done (instance " + Volatile.Read(ref hubInstance) + ")");
        }

        /// <summary>Stops the listener and every link and keeps the memory: the hub is "down" until <see cref="Resume"/>.</summary>
        public void Stop()
        {
            Server.Dispose();
        }

        public void Resume() => StartServer();

        // ------------------------------------------------------------------ admission
        private WelcomeInfo MakeWelcome(HostRegistration reg)
        {
            var w = new WelcomeInfo
            {
                Generation = (ulong)reg.Generation, Resumed = reg.Resumed, TLeaseMs = 45_000, TRenewMs = 15_000, THbMs = (uint)THbMs, TRpcMs = (uint)TRpcMs, AclVersion = (uint)LinkAcl.Version,
                HubInstanceId = "hub-test-" + hubInstance, AckedUpTo = 0,
            };
            return w;
        }

        public NodeAdmission Admit(AuthenticatedNode node)
        {
            NodeAdmission over = AdmitOverride?.Invoke(node);
            if (over != null)
                return over;
            DbResult<HostRegistration> r = Db.RegisterIncarnation(node.NodeId, node.IncarnationId, (long)node.ClaimedGeneration, HubNow);
            if (r.Status == DbStatus.Fenced)
                return NodeAdmission.Refuse(RejectReason.Fenced);
            if (!r.IsOk)
                return NodeAdmission.Refuse(RejectReason.Busy);
            lock (gate)
            {
                if (!slots.TryGetValue(node.NodeId, out Slot slot) || slot.Incarnation != node.IncarnationId)
                {
                    slot = new Slot { NodeId = node.NodeId, Incarnation = node.IncarnationId, Generation = r.Value.Generation, Instance = hubInstance };
                    slots[node.NodeId] = slot;
                }
                slot.Generation = r.Value.Generation;
            }
            WelcomeInfo w = MakeWelcome(r.Value);
            if (WelcomeOverride != null)
                w = WelcomeOverride(node, w);
            Interlocked.Increment(ref welcomes);
            return NodeAdmission.Accept(w);
        }

        public NodeAdmission Screen(AuthenticatedNode node)
        {
            NodeAdmission over = AdmitOverride?.Invoke(node);
            if (over != null && !over.Accepted)
                return over;
            HostInfo h = Db.GetHost(node.NodeId);
            if (h != null && node.ClaimedGeneration != 0 && ((long)node.ClaimedGeneration < h.Generation || (long)node.ClaimedGeneration == h.Generation && h.Incarnation != node.IncarnationId))
                return NodeAdmission.Refuse(RejectReason.Fenced);
            return null;
        }

        // ------------------------------------------------------------------ the link
        public void OnLinkOpen(ILink link)
        {
            Note("LINK open " + link.LinkId + " " + link.NodeId);
            lock (gate)
            {
                links[link.LinkId] = link;
                linkNode[link.LinkId] = link.NodeId;
                if (Server.TryGetLink(link.NodeId, out ILink _))
                { }
            }
            var s = link as ServerLink;
            lock (gate)
                linkRole[link.LinkId] = s != null && s.Node != null ? LinkAcl.FromNodeRole(s.Node.Role) : LinkRole.City;
        }

        public void OnLinkClosed(ILink link, LinkCloseReason reason)
        {
            Note("LINK closed " + link.LinkId + " " + reason);
            lock (gate)
            {
                links.Remove(link.LinkId);
                linkNode.Remove(link.LinkId);
                linkRole.Remove(link.LinkId);
            }
        }

        public void OnMessage(ILink link, byte[] bytes)
        {
            LinkRole role;
            lock (gate)
                role = linkRole.TryGetValue(link.LinkId, out LinkRole r) ? r : LinkRole.City;
            if (!LinkCodec.TryDecodeFromNode(bytes, role, null, out ClusterMessage m, out LinkDecodeError error))
            {
                lock (gate)
                    Log.Lines.Enqueue("rig: undecodable message " + error);
                link.Close(LinkCloseReason.MalformedMessage);
                return;
            }
            lock (gate)
                Received.Add(m);
            switch (m)
            {
                case LinkRequest request:
                    HandleRequest(link, request);
                    break;
                case LinkResolveRequest resolve:
                    HandleResolve(link, resolve);
                    break;
                case LinkHeartbeat hb:
                    lock (gate)
                    {
                        if (linkNode.TryGetValue(link.LinkId, out string nid) && slots.TryGetValue(nid, out Slot sl))
                            DropAcked(sl, hb.AckedUpTo);
                    }
                    if (AnswerHeartbeats)
                        SendTo(link, new LinkHeartbeatAck(hb.Seq, hb.Seq));
                    OnOther?.Invoke(link, m);
                    break;
                case LinkNodeReport report:
                    lock (gate)
                    {
                        if (linkNode.TryGetValue(link.LinkId, out string nid2) && slots.TryGetValue(nid2, out Slot sl2))
                            sl2.ReportSeen = true;
                    }
                    OnOther?.Invoke(link, m);
                    break;
                default:
                    OnOther?.Invoke(link, m);
                    break;
            }
        }

        private void DropAcked(Slot slot, ulong acked)
        {
            if (acked <= slot.AckedUpTo)
                return;
            slot.AckedUpTo = acked;
            var remove = new List<ulong>();
            foreach (KeyValuePair<ulong, Entry> kv in slot.Entries)
                if (kv.Key <= acked && kv.Value.State == 1)
                    remove.Add(kv.Key);
            foreach (ulong id in remove)
                slot.Entries.Remove(id);
        }

        public bool SendTo(ILink link, ClusterMessage m)
        {
            if (link == null)
                return false;   // no link (it was lost, or never registered): a test that must send waits for one with AwaitLiveLink
            try
            {
                byte[] bytes = LinkCodec.Encode(m);
                lock (gate)
                    Sent.Add(m);
                EnqueueResult sendResult = link.Send(bytes, (LinkPriority)(byte)m.TrafficClass);
                if (m is LinkResponse sentResponse)
                    Note("ANSWER link=" + link.LinkId + " #" + sentResponse.RequestId + " " + sentResponse.Outcome + " " + sentResponse.Status + " (" + sendResult + ")");
                return sendResult == EnqueueResult.Queued;
            }
            catch (ProtocolException)
            {
                return false;
            }
        }

        public bool SendRaw(ILink link, byte[] bytes, LinkPriority priority) => link != null && link.Send(bytes, priority) == EnqueueResult.Queued;

        /// <summary>What the real hub does to a node it fences or revokes: a Shutdown, then a close once the queue has drained, back to back (the node's reader thread then sees the message AND the end together).</summary>
        public void SendShutdownAndClose(string nodeId, ShutdownReason reason)
        {
            ILink l = AwaitLiveLink(nodeId);
            SendTo(l, new LinkShutdown(reason));
            l.CloseAfterFlush(reason == ShutdownReason.Fenced ? LinkCloseReason.Fenced : LinkCloseReason.Revoked, 1000);
        }

        public void SendShutdown(string nodeId, ShutdownReason reason)
        {
            ILink l = LiveLink(nodeId);
            Assert.IsNotNull(l, "no live link for " + nodeId);
            SendTo(l, new LinkShutdown(reason));
        }

        // ------------------------------------------------------------------ requests
        private Slot SlotFor(ILink link)
        {
            lock (gate)
                return linkNode.TryGetValue(link.LinkId, out string nid) && slots.TryGetValue(nid, out Slot s) ? s : null;
        }

        private void HandleRequest(ILink link, LinkRequest request)
        {
            Slot slot = SlotFor(link);
            if (slot == null)
                return;
            int ord = Interlocked.Increment(ref ordinal);
            HubFault fault = Script(new HubRequestInfo { NodeId = slot.NodeId, LinkId = link.LinkId, Request = request, Ordinal = ord }) ?? HubFault.None;
            Note("REQ link=" + link.LinkId + " #" + request.RequestId + " " + request.Op + " lane=" + request.LaneKey + " nonce=" + NonceOf(request) + " acked=" + request.AckedUpTo + " fault=" + fault.Kind);
            Entry existing;
            lock (gate)
            {
                DropAcked(slot, request.AckedUpTo);
                if (!slot.SawRequest)
                {
                    slot.SawRequest = true;
                    slot.UnknownBelow = request.RequestId;
                }
                slot.Entries.TryGetValue(request.RequestId, out existing);
                if (existing == null && fault.Kind != HubFaultKind.DropRequest && fault.Kind != HubFaultKind.CloseBeforeExecute)
                    slot.Entries[request.RequestId] = new Entry { State = 0, Op = request.Op };
                int held = 0;
                foreach (KeyValuePair<ulong, Entry> kv in slot.Entries)
                    if (kv.Value.State == 0)
                        held++;
                if (held > MaxHeldSeen)
                    MaxHeldSeen = held;
            }
            if (existing != null)
            {
                Note("REQ #" + request.RequestId + " is a DUPLICATE delivery (entry state " + existing.State + ")");
                // a duplicate delivery: the stored answer is repeated, nothing runs again
                if (existing.State == 1)
                    SendTo(link, existing.Response);
                else if (existing.State == 2)
                    SendTo(link, LinkResponse.NotRun(request.RequestId, request.Op, RpcOutcome.NotExecuted));
                return;
            }
            switch (fault.Kind)
            {
                case HubFaultKind.DropRequest:
                    return;
                case HubFaultKind.CloseBeforeExecute:
                    link.Close(LinkCloseReason.Application);
                    return;
                case HubFaultKind.Hold:
                    After(fault.Ms, () => Complete(slot, link, request, true, 0));
                    return;
                case HubFaultKind.ExecuteDropResponse:
                    Complete(slot, link, request, false, 0);
                    return;
                case HubFaultKind.DelayResponse:
                    {
                        LinkResponse r = Execute(slot, request);
                        if (r == null)
                            return;
                        Store(slot, request, r);
                        After(fault.Ms, () => SendTo(link, r));
                        return;
                    }
                case HubFaultKind.CloseAfterExecute:
                    Complete(slot, link, request, false, 0);
                    link.Close(LinkCloseReason.Application);
                    return;
                case HubFaultKind.CloseAfterResponse:
                    Complete(slot, link, request, true, 0);
                    link.CloseAfterFlush(LinkCloseReason.Application, 1000);
                    return;
                case HubFaultKind.ExecuteTwice:
                    Execute(slot, request);
                    Complete(slot, link, request, true, 0);
                    return;
                case HubFaultKind.DuplicateResponse:
                    {
                        LinkResponse r = Execute(slot, request);
                        if (r == null)
                            return;
                        Store(slot, request, r);
                        SendTo(link, r);
                        SendTo(link, r);
                        return;
                    }
                case HubFaultKind.AnswerNotRun:
                    {
                        LinkResponse r = LinkResponse.NotRun(request.RequestId, request.Op, fault.Outcome, fault.Outcome == RpcOutcome.Refused ? (fault.Refuse == RefuseReason.None ? RefuseReason.Frozen : fault.Refuse) : RefuseReason.None);
                        lock (gate)
                            if (slot.Entries.TryGetValue(request.RequestId, out Entry e))
                                e.State = 2;
                        SendTo(link, r);
                        return;
                    }
                case HubFaultKind.AnswerStatus:
                    {
                        LinkResponse r = LinkResponse.Executed(request.RequestId, request.Op, fault.Status, fault.Status != DbStatus.Ok && request.Op == RpcOp.SaveMany ? new RpcSaveManyFailure(-1) : null);
                        Store(slot, request, r);
                        SendTo(link, r);
                        return;
                    }
                case HubFaultKind.Override:
                    {
                        // a hostile or broken answer: it is NOT remembered as the request's result. The request is tombstoned (a later Resolve says NotExecuted, so a retry runs it for real) when the answer carries its id,
                        // and stays "in flight" forever when the answer is for another id (a Resolve says InFlight).
                        LinkResponse r = fault.Override(request);
                        if (r.RequestId == request.RequestId)
                            lock (gate)
                                if (slot.Entries.TryGetValue(request.RequestId, out Entry e2))
                                    e2.State = 2;
                        SendTo(link, r);
                        return;
                    }
                default:
                    Complete(slot, link, request, true, 0);
                    return;
            }
        }

        /// <summary>Runs <paramref name="action"/> after <paramref name="ms"/> milliseconds WITHOUT blocking a thread meanwhile (a pool thread that sleeps would starve the callers that wait for the very answer it holds back).</summary>
        private void After(int ms, Action action)
        {
            Timer timer = null;
            timer = new Timer(_ =>
            {
                try
                {
                    if (!disposed)
                        action();
                }
                catch (Exception)
                {
                    // the rig was torn down while the request was held
                }
                finally
                {
                    Timer t = timer;
                    if (t != null)
                        t.Dispose();
                }
            }, null, Math.Max(0, ms), Timeout.Infinite);
        }

        private void Store(Slot slot, LinkRequest request, LinkResponse r)
        {
            lock (gate)
            {
                if (slot.Entries.TryGetValue(request.RequestId, out Entry e))
                {
                    e.State = 1;
                    e.Response = r;
                }
            }
        }

        private void Complete(Slot slot, ILink link, LinkRequest request, bool send, int unused)
        {
            LinkResponse r = Execute(slot, request);
            if (r == null)
                return;
            Store(slot, request, r);
            if (send)
                SendTo(link, r);
        }

        private void HandleResolve(ILink link, LinkResolveRequest resolve)
        {
            Slot slot = SlotFor(link);
            if (slot == null)
                return;
            ClusterMessage answer;
            lock (gate)
            {
                if (slot.Entries.TryGetValue(resolve.RequestId, out Entry e))
                {
                    if (e.State == 1)
                        answer = new LinkResolved(resolve.RequestId, ResolveState.Executed, e.Response);
                    else if (e.State == 0)
                        answer = new LinkResolved(resolve.RequestId, ResolveState.InFlight, null);
                    else
                        answer = new LinkResolved(resolve.RequestId, ResolveState.NotExecuted, null);
                }
                else if (resolve.RequestId < slot.UnknownBelow)
                    answer = new LinkResolved(resolve.RequestId, ResolveState.Unknown, null);
                else
                {
                    slot.Entries[resolve.RequestId] = new Entry { State = 2 };
                    answer = new LinkResolved(resolve.RequestId, ResolveState.NotExecuted, null);
                }
            }
            Note("RESOLVE link=" + link.LinkId + " #" + resolve.RequestId + " -> " + ((LinkResolved)answer).State);
            SendTo(link, answer);
        }

        public static string NonceOf(LinkRequest request)
        {
            switch (request.Body)
            {
                case RpcSave s: return s.Set.Nonce;
                case RpcRelease r: return r.FinalSet != null ? r.FinalSet.Nonce : "";
                case RpcBeginTransfer b: return b.FinalSet.Nonce;
                case RpcSaveMany m: return string.Join(",", m.Items.Select(i => i.Set.Nonce));
                default: return "";
            }
        }

        // ------------------------------------------------------------------ executing operations against the real database
        private static string Pseudonym(string accountId) => "p" + (accountId.Length > 12 ? accountId.Substring(0, 12) : accountId);

        private LinkResponse Execute(Slot slot, LinkRequest request)
        {
            lock (execGate)
            {
                // a request held by a hub that has since been killed never runs: a dead process executes nothing (the node learns by Unknown, then by reading)
                if (slot.Instance != Volatile.Read(ref hubInstance))
                    return null;
                return ExecuteLocked(slot, request);
            }
        }

        private LinkResponse ExecuteLocked(Slot slot, LinkRequest request)
        {
            long now = HubNow;
            string nodeId = slot.NodeId;
            long gen = slot.Generation;
            LinkResponse response;
            string characterId = request.LaneKey;
            string nonce = "";
            long version = 0;
            DbStatus status = DbStatus.Ok;
            switch (request.Body)
            {
                case RpcAcquireLease a:
                    {
                        CharacterRecord rec = Db.GetCharacter(a.CharacterId);
                        var host = new HostRef(nodeId, gen, a.Realm);
                        DbResult<LeaseGrant> g = rec == null ? DbResult<LeaseGrant>.Fail(DbStatus.NotFound) : Db.AcquireLease(a.CharacterId, rec.AccountId, host, now, 45_000);
                        if (!g.IsOk && g.Status == DbStatus.Held && rec != null && rec.Lease != null && rec.Lease.Host.Same(host))
                            g = DbResult<LeaseGrant>.Ok(new LeaseGrant { Token = new LeaseToken(a.CharacterId, rec.Lease.Host.Clone(), rec.Lease.Epoch), Record = Db.GetCharacter(a.CharacterId) });
                        status = g.Status;
                        response = g.IsOk
                            ? LinkResponse.Executed(request.RequestId, request.Op, DbStatus.Ok, new RpcGrantResult(LinkGrant.FromLeaseGrant(g.Value, Pseudonym(g.Value.Record.AccountId), now)))
                            : LinkResponse.Executed(request.RequestId, request.Op, g.Status, null);
                        break;
                    }
                case RpcRenewLease r:
                    {
                        DbStatus st = Db.RenewLease(r.Token.ToLeaseToken(nodeId, gen), now, 45_000);
                        status = st;
                        response = st == DbStatus.Ok
                            ? LinkResponse.Executed(request.RequestId, request.Op, DbStatus.Ok, new RpcRenewResult(Remaining(r.Token.CharacterId, now)))
                            : LinkResponse.Executed(request.RequestId, request.Op, st, null);
                        break;
                    }
                case RpcSave s:
                    {
                        nonce = s.Set.Nonce;
                        DbResult<long> res = Db.Save(s.Token.ToLeaseToken(nodeId, gen), s.ExpectedVersion, s.Set, now, 45_000);
                        status = res.Status;
                        version = res.IsOk ? res.Value : 0;
                        response = res.IsOk
                            ? LinkResponse.Executed(request.RequestId, request.Op, DbStatus.Ok, new RpcSaveResult(res.Value, Remaining(s.Token.CharacterId, now)))
                            : LinkResponse.Executed(request.RequestId, request.Op, res.Status, null);
                        break;
                    }
                case RpcRelease rel:
                    {
                        nonce = rel.FinalSet != null ? rel.FinalSet.Nonce : "";
                        DbStatus st = Db.Release(rel.Token.ToLeaseToken(nodeId, gen), rel.ExpectedVersion, rel.FinalSet, now);
                        status = st;
                        if (st == DbStatus.Ok)
                            lock (gate)
                                released.Add(nodeId + "|" + rel.Token.CharacterId);
                        response = LinkResponse.Executed(request.RequestId, request.Op, st, null);
                        break;
                    }
                case RpcSaveMany many:
                    {
                        nonce = string.Join(",", many.Items.Select(i => i.Set.Nonce));
                        var items = many.Items.Select(i => i.ToSaveItem(nodeId, gen)).ToList();
                        DbResult<List<long>> res = Db.SaveMany(items, now, 45_000);
                        status = res.Status;
                        response = res.IsOk
                            ? LinkResponse.Executed(request.RequestId, request.Op, DbStatus.Ok, new RpcSaveManyResult(res.Value))
                            : LinkResponse.Executed(request.RequestId, request.Op, res.Status, new RpcSaveManyFailure(res.Index));
                        break;
                    }
                case RpcBeginTransfer b:
                    {
                        nonce = b.FinalSet.Nonce;
                        string dest = b.DestNodeId.Length > 0 ? b.DestNodeId : "city-2";
                        HostInfo destHost = Db.GetHost(dest);
                        long destGen = destHost != null ? destHost.Generation : 1;
                        string realm = b.RunId.Length > 0 ? "dungeon:" + b.RunId : "city";
                        DbResult<TransferTicket> res = Db.BeginTransfer(b.Token.ToLeaseToken(nodeId, gen), b.ExpectedVersion, b.FinalSet, new HostRef(dest, destGen, realm), now, 20_000, null);
                        status = res.Status;
                        if (res.IsOk)
                        {
                            CharacterRecord rec = Db.GetCharacterHeader(b.Token.CharacterId);
                            version = rec != null ? rec.Version : 0;
                            response = LinkResponse.Executed(request.RequestId, request.Op, DbStatus.Ok, new RpcBeginTransferResult(res.Value.TransferId, 20_000, rec.Epoch, b.RunId));
                        }
                        else
                            response = LinkResponse.Executed(request.RequestId, request.Op, res.Status, null);
                        break;
                    }
                case RpcAcceptTransfer acc:
                    {
                        var host = new HostRef(nodeId, gen, "city");
                        CharacterRecord before = Db.GetCharacterHeader(acc.CharacterId);
                        if (before != null && before.Transfer != null)
                            host = new HostRef(nodeId, gen, before.Transfer.ToRealm);
                        DbResult<LeaseGrant> g = Db.AcceptTransfer(acc.CharacterId, acc.TransferId, host, now, 45_000);
                        status = g.Status;
                        response = g.IsOk
                            ? LinkResponse.Executed(request.RequestId, request.Op, DbStatus.Ok, new RpcGrantResult(LinkGrant.FromLeaseGrant(g.Value, Pseudonym(g.Value.Record.AccountId), now)))
                            : LinkResponse.Executed(request.RequestId, request.Op, g.Status, null);
                        break;
                    }
                case RpcAbortTransfer ab:
                    {
                        DbResult<LeaseGrant> g = Db.AbortTransfer(ab.Token.ToLeaseToken(nodeId, gen), ab.TransferId, now, 45_000);
                        status = g.Status;
                        response = g.IsOk
                            ? LinkResponse.Executed(request.RequestId, request.Op, DbStatus.Ok, new RpcGrantResult(LinkGrant.FromLeaseGrant(g.Value, Pseudonym(g.Value.Record.AccountId), now)))
                            : LinkResponse.Executed(request.RequestId, request.Op, g.Status, null);
                        break;
                    }
                case RpcGetCharacterHeader h:
                    {
                        CharacterRecord rec = Db.GetCharacterHeader(h.CharacterId);
                        bool justReleased;
                        lock (gate)
                            justReleased = ShowHeaderAfterRelease && rec != null && rec.Lease == null && released.Contains(nodeId + "|" + h.CharacterId);
                        bool holds = rec != null && (justReleased || (rec.Lease != null && rec.Lease.Host.SameProcess(new HostRef(nodeId, gen, ""))) || (rec.Transfer != null && rec.Transfer.ToServer == nodeId));
                        if (rec == null || rec.IsDeleted)
                            response = LinkResponse.Executed(request.RequestId, request.Op, DbStatus.NotFound, null);
                        else if (!holds)
                            response = LinkResponse.NotRun(request.RequestId, request.Op, RpcOutcome.Refused, RefuseReason.NotHeld);
                        else
                            response = LinkResponse.Executed(request.RequestId, request.Op, DbStatus.Ok, new RpcHeaderResult(LinkCharacter.FromRecord(rec, Pseudonym(rec.AccountId), now, false)));
                        break;
                    }
                case RpcReport report:
                    lock (gate)
                        ReportsSeen.Add(report.Kind + "|" + report.CharacterId + "|" + report.Detail);
                    response = LinkResponse.Executed(request.RequestId, request.Op, DbStatus.Ok, null);
                    break;
                case RpcAllocateRun alloc:
                    {
                        RpcAllocateRunResult r = AllocateScript != null ? AllocateScript(new LinkAllocateScript { Body = alloc }) : RpcAllocateRunResult.Ok("run:" + Ids.New().Substring(0, 8), "dungeon-1");
                        response = LinkResponse.Executed(request.RequestId, request.Op, DbStatus.Ok, r);
                        break;
                    }
                default:
                    response = LinkResponse.NotRun(request.RequestId, request.Op, RpcOutcome.Refused, RefuseReason.Invalid);
                    break;
            }
            lock (gate)
                Executions.Add(new HubExecution { NodeId = nodeId, Incarnation = slot.Incarnation, RequestId = request.RequestId, Op = request.Op, CharacterId = characterId, Nonce = nonce, Status = status, Version = version, HubInstance = slot.Instance, Seq = ++executionSeq });
            if (request.Op == RpcOp.Save || request.Op == RpcOp.Release || request.Op == RpcOp.SaveMany || request.Op == RpcOp.BeginTransfer)
                Note("EXEC #" + request.RequestId + " " + request.Op + " lane=" + characterId + " nonce=" + nonce + " -> " + status + " v" + version + " (hub instance " + slot.Instance + ")");
            return response;
        }

        private uint Remaining(string characterId, long now)
        {
            CharacterRecord rec = Db.GetCharacterHeader(characterId);
            long r = rec != null && rec.Lease != null ? rec.Lease.ExpiresMs - now : 0;
            return (uint)Math.Max(0, Math.Min(ClusterLimits.MaxDurationMs, r));
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            try
            {
                Server.Dispose();
            }
            catch (Exception)
            {
            }
            try
            {
                Db.Dispose();
            }
            catch (Exception)
            {
            }
            try
            {
                Directory.Delete(Folder, true);
            }
            catch (Exception)
            {
            }
        }
    }
}
#endif
