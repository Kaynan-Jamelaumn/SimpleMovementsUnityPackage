using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>A link that goes nowhere: what the hub sends is recorded and decoded, so a unit test can look at it. No socket, no thread.</summary>
    public sealed class FakeLink : ILink
    {
        private static long nextId = 1_000_000;
        private readonly ConcurrentQueue<KeyValuePair<byte[], LinkPriority>> sent = new ConcurrentQueue<KeyValuePair<byte[], LinkPriority>>();
        private int closeReason;

        public FakeLink(string nodeId, ulong linkId = 0)
        {
            LinkId = linkId != 0 ? linkId : (ulong)Interlocked.Increment(ref nextId);
            NodeId = nodeId;
        }

        public ulong LinkId { get; }
        public string NodeId { get; }
        public volatile bool Open = true;
        public bool IsOpen => Open;
        public long QueuedBytes => 0;
        public int QueuedMessages => 0;
        public LinkCloseReason CloseReason => (LinkCloseReason)Volatile.Read(ref closeReason);

        public EnqueueResult Send(byte[] message, LinkPriority priority)
        {
            if (!Open)
                return EnqueueResult.Closed;
            sent.Enqueue(new KeyValuePair<byte[], LinkPriority>(message, priority));
            return EnqueueResult.Queued;
        }

        public void Close(LinkCloseReason reason)
        {
            Interlocked.CompareExchange(ref closeReason, (int)reason, 0);
            Open = false;
        }

        public void CloseAfterFlush(LinkCloseReason reason, int flushMs) => Close(reason);

        public int SentCount => sent.Count;

        private readonly List<ClusterMessage> decoded = new List<ClusterMessage>();
        private readonly List<byte[]> raw = new List<byte[]>();
        private int consumed;

        private void Catch()
        {
            KeyValuePair<byte[], LinkPriority>[] all = sent.ToArray();
            for (; consumed < all.Length; consumed++)
            {
                byte[] bytes = all[consumed].Key;
                raw.Add(bytes);
                if (LinkCodec.TryDecodeDirectionOnly(bytes, 0, bytes.Length, LinkDirection.HubToNode, null, out ClusterMessage m, out LinkDecodeError e))
                    decoded.Add(m);
            }
        }

        /// <summary>Every message the hub queued on this link, decoded (hub to node direction), in order.</summary>
        public IReadOnlyList<ClusterMessage> Messages()
        {
            lock (decoded)
            {
                Catch();
                return decoded.ToList();
            }
        }

        public IReadOnlyList<T> Messages<T>() where T : ClusterMessage => Messages().OfType<T>().ToList();

        /// <summary>The raw bytes of everything the hub queued (a canary test searches them).</summary>
        public IReadOnlyList<byte[]> RawMessages()
        {
            lock (decoded)
            {
                Catch();
                return raw.ToList();
            }
        }
    }

    /// <summary>
    /// A hub core with a real in-memory database, a manual clock and recording services, built but NOT started: no socket, no housekeeping thread. Unit tests of the hub's tables and of the database service use it with <see cref="FakeNodes"/>
    /// (sessions that live in the registry like real ones). <see cref="StartWorkers"/> starts the database service's workers when a test runs requests.
    /// </summary>
    public sealed class UnitHub : IDisposable
    {
        public HubCore Core { get; }
        public IHubDatabase RawDb { get; }
        public IHubDatabase Db { get; }
        public TestDatabase TestDb { get; }
        public ManualTimeSource Time { get; }
        public CapturingMetrics Metrics { get; } = new CapturingMetrics();
        public CapturingSink Log { get; } = new CapturingSink();
        public RecordingServices Services { get; } = new RecordingServices();
        public GameNet.Telemetry.CatalogCheckedMetrics Checked { get; }
        /// <summary>The nodes the unit hub's allow-list knows (the handler checks a heartbeat against it).</summary>
        public const string DefaultAllow =
            "node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1\n" +
            "node city-2 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7002 kid=k1\n" +
            "node rogue-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7003 kid=k1\n" +
            "node dungeon-1 role=dungeon serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7101 kid=k1\n" +
            "node dungeon-2 role=dungeon serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7102 kid=k1\n";

        private readonly ClusterSecrets secrets;
        private readonly NodeAllowListHolder allow = new NodeAllowListHolder();
        public NodeAllowListHolder Allow => allow;
        private bool started;

        private UnitHub(Action<HubConfig> tune, bool wrapDb, Action<HubCoreOptions> tuneOptions, Func<IHubDatabase, TestDatabase> wrap)
        {
            RawDb = LocalFileDatabase.OpenInMemory(HubRig.HubStoragePolicy());
            if (wrap != null)
            {
                TestDb = wrap(RawDb);
                Db = TestDb;
            }
            else if (wrapDb)
            {
                TestDb = new TestDatabase(RawDb);
                Db = TestDb;
            }
            else
                Db = RawDb;
            Time = new ManualTimeSource(UnixTime.NowMs(), 1_000_000);
            Checked = new GameNet.Telemetry.CatalogCheckedMetrics(Metrics);
            secrets = ClusterSecrets.Create("k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray(), null, null);
            allow.TryLoadText(DefaultAllow, out _);
            var cfg = new HubConfig { ListenAddress = "127.0.0.1", ListenPort = 0 };
            tune?.Invoke(cfg);
            var o = new HubCoreOptions
            {
                Config = cfg, Database = Db, OwnsDatabase = false, Identity = ServerIdentity.Generate(), Secrets = secrets, AllowList = allow, Accounts = new AccountSettings(),
                Pseudonyms = PseudonymService.CreateRandom(), Services = Services, Metrics = Checked, LogSink = Log, TimeSource = Time, AutoHousekeeping = false, ClaimHubEpoch = false,
            };
            tuneOptions?.Invoke(o);
            Core = new HubCore(o);
        }

        public static UnitHub Create(Action<HubConfig> tune = null, bool wrapDb = false, Action<HubCoreOptions> tuneOptions = null, Func<IHubDatabase, TestDatabase> wrap = null) => new UnitHub(tune, wrapDb, tuneOptions, wrap);

        /// <summary>How many times the hub called this database method (needs <c>wrapDb</c>); -1 without the wrapper.</summary>
        public int TestDbCalls(string method) => TestDb != null ? TestDb.Count(method) : -1;

        /// <summary>Starts the workers of the database service (idempotent).</summary>
        public void StartWorkers()
        {
            if (started)
                return;
            started = true;
            Core.Database.Start();
        }

        public void Dispose()
        {
            try { Core.Dispose(); } catch (Exception) { }
            try { RawDb.Dispose(); } catch (Exception) { }
            try { secrets.Dispose(); } catch (Exception) { }
        }
    }

    /// <summary>
    /// A node without a socket: it speaks to the hub's link handler directly (the hub's <see cref="ILinkListener"/>, the very code a link's reader thread calls) and reads what the hub queued on its <see cref="FakeLink"/>. Deterministic and fast: the unit tests of the
    /// handler and of the database service use it; the tests with real sockets use <see cref="TestNode"/>.
    /// </summary>
    public sealed class FakeNode
    {
        private ulong nextRequestId = 1;
        private readonly object gate = new object();

        public UnitHub Hub { get; }
        public NodeSession Session { get; }
        public FakeLink Link => (FakeLink)Session.Link;
        public string NodeId => Session.NodeId;
        public ulong AckedUpTo { get; set; }
        private long connKey;

        /// <summary>The next client connection key of this node (strictly increasing, never reused: the hub refuses anything else).</summary>
        public long NextConnKey() => Interlocked.Increment(ref connKey);

        private FakeNode(UnitHub hub, NodeSession session, ulong firstRequestId)
        {
            Hub = hub;
            Session = session;
            nextRequestId = firstRequestId;
        }

        /// <summary>The id the next request will carry (a node that reconnects as the same process keeps counting).</summary>
        public ulong NextRequestId => nextRequestId;

        /// <summary>Connects a node. <paramref name="after"/>: this node is the SAME PROCESS as that one on a new link (same incarnation and generation, the request ids go on).</summary>
        public static FakeNode Connect(UnitHub hub, string nodeId, NodeRole role = NodeRole.City, bool report = true, bool openGate = true, long capacity = 100, string incarnation = null, ulong claimedGeneration = 0, FakeNode after = null)
        {
            if (after != null)
            {
                incarnation = after.Session.Incarnation;
                claimedGeneration = (ulong)after.Session.Generation;
            }
            return new FakeNode(hub, FakeNodes.Connect(hub, nodeId, role, incarnation, claimedGeneration, report, openGate, capacity), after != null ? after.NextRequestId : 1)
            {
                AckedUpTo = after != null ? after.AckedUpTo : 0,
            };
        }

        public void SendMessage(ClusterMessage message) => Hub.Core.Handler.OnMessage(Link, LinkCodec.Encode(message));

        public void SendBytes(byte[] bytes) => Hub.Core.Handler.OnMessage(Link, bytes);

        /// <summary>Sends a request with the next id (or <paramref name="id"/>: a duplicate, an old id, an out-of-order id); returns the id used.</summary>
        public ulong Send(RpcBody body, uint deadlineMs = 5000, ulong? id = null, ulong? ackedUpTo = null)
        {
            ulong use;
            lock (gate)
            {
                use = id ?? nextRequestId++;
                if (id.HasValue && id.Value >= nextRequestId)
                    nextRequestId = id.Value + 1;
            }
            ulong ack = ackedUpTo ?? AckedUpTo;
            if (ack >= use)
                ack = use - 1;
            SendMessage(new LinkRequest(use, deadlineMs, ack, body));
            return use;
        }

        /// <summary>Sends a request carrying a section the game does not write (see <see cref="Seed.RenameSection"/>): <paramref name="honest"/> is built with the section <paramref name="stand"/>, which is renamed to <paramref name="wild"/> in the bytes. Returns the id used.</summary>
        public ulong SendWild(RpcBody honest, string stand, string wild, uint deadlineMs = 5000)
        {
            ulong use;
            lock (gate)
                use = nextRequestId++;
            ulong ack = AckedUpTo >= use ? use - 1 : AckedUpTo;
            SendBytes(Seed.RenameSection(LinkCodec.Encode(new LinkRequest(use, deadlineMs, ack, honest)), stand, wild));
            return use;
        }

        public LinkResponse CallWild(RpcBody honest, string stand, string wild, int waitMs = 8000) => WaitResponse(SendWild(honest, stand, wild), waitMs);

        public void Resolve(ulong id, RpcOp op) => SendMessage(new LinkResolveRequest(id, op));

        public void Heartbeat(ulong seq, ulong? ackedUpTo = null, LinkLoad load = null) => SendMessage(new LinkHeartbeat(seq, ackedUpTo ?? AckedUpTo, load ?? new LinkLoad(1, 0, 5, 0)));

        public void Report(IReadOnlyList<LinkSessionInfo> sessions = null, IReadOnlyList<LinkRunInfo> runs = null, LinkCapacity capacity = null) =>
            SendMessage(new LinkNodeReport(Session.Incarnation, Session.Generation, sessions, runs, capacity ?? new LinkCapacity(100, 4)));

        public LinkResponse WaitResponse(ulong id, int ms = 8000)
        {
            LinkResponse found = null;
            Wait.Until(() => (found = Link.Messages<LinkResponse>().FirstOrDefault(r => r.RequestId == id)) != null, ms, 2);
            return found;
        }

        public IReadOnlyList<LinkResponse> ResponsesFor(ulong id) => Link.Messages<LinkResponse>().Where(r => r.RequestId == id).ToList();

        public LinkResponse Call(RpcBody body, uint deadlineMs = 5000, int waitMs = 8000) => WaitResponse(Send(body, deadlineMs), waitMs);

        public LinkResolved ResolveAndWait(ulong id, RpcOp op, int ms = 8000)
        {
            int before = Link.Messages<LinkResolved>().Count(r => r.RequestId == id);
            Resolve(id, op);
            LinkResolved found = null;
            Wait.Until(() =>
            {
                IReadOnlyList<LinkResolved> l = Link.Messages<LinkResolved>().Where(r => r.RequestId == id).ToList();
                if (l.Count > before)
                    found = l[before];
                return found != null;
            }, ms, 2);
            return found;
        }

        public T Find<T>(Func<T, bool> where = null) where T : ClusterMessage => Link.Messages<T>().FirstOrDefault(m => where == null || where(m));

        public IReadOnlyList<T> All<T>(Func<T, bool> where = null) where T : ClusterMessage => Link.Messages<T>().Where(m => where == null || where(m)).ToList();
    }

    /// <summary>Sessions without sockets: a node that was ADMITTED (the registry registered its incarnation in the database) and attached to a <see cref="FakeLink"/>, exactly the path a real link takes.</summary>
    public static class FakeNodes
    {
        private static long nextLinkId = 5_000_000;

        public static AuthenticatedNode Auth(string nodeId, NodeRole role, string incarnation = null, ulong claimedGeneration = 0, ulong linkId = 0) => new AuthenticatedNode
        {
            LinkId = linkId != 0 ? linkId : (ulong)Interlocked.Increment(ref nextLinkId), NodeId = nodeId, Role = role, Serial = 1, Kid = "k1", KidIsCurrent = true,
            BuildId = BuildId.Current, IncarnationId = incarnation ?? NodeIds.NewIncarnationId(), ClaimedGeneration = claimedGeneration, RemoteKey = "127.0.0.1",
        };

        /// <summary>Admits and attaches a node. <paramref name="report"/>: the NodeReport was accepted (so the node is placeable); <paramref name="openGate"/>: its request gate is open (the workers take its requests).</summary>
        public static NodeSession Connect(UnitHub hub, string nodeId, NodeRole role = NodeRole.City, string incarnation = null, ulong claimedGeneration = 0, bool report = true, bool openGate = true, long capacity = 100)
        {
            AuthenticatedNode auth = Auth(nodeId, role, incarnation, claimedGeneration);
            if (hub.Allow.Current.TryGet(nodeId, out NodeEntry entry))
                auth.Entry = entry; // what the transport hands the hub: the allow-list's word on where the node lives
            NodeAdmission a = hub.Core.Registry.Admit(auth);
            Assert.IsTrue(a.Accepted, "the node was refused: " + (a.Accepted ? "" : a.Reason.ToString()));
            var link = new FakeLink(nodeId, auth.LinkId); // the registry keys its pending admission by the id of the link
            NodeSession s = hub.Core.Registry.Attach(link);
            Assert.IsNotNull(s, "the registry did not attach the session");
            if (report)
                s.AcceptReport(new LinkCapacity((uint)capacity, 4));
            if (openGate)
                hub.Core.Database.OpenGate(s, false);
            return s;
        }

        public static FakeLink LinkOf(NodeSession s) => (FakeLink)s.Link;
    }
}
