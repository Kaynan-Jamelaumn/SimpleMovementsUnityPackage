using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    public enum RigDb
    {
        LocalFile,
        /// <summary>PostgreSQL through the pooled database (skipped when <c>SM_TEST_POSTGRES</c> is unset).</summary>
        Postgres,
        Sqlite,
    }

    public sealed class HubRigOptions
    {
        public RigDb Db = RigDb.LocalFile;
        /// <summary>The hub's clock follows a manual time source (the transport keeps real time).</summary>
        public bool VirtualTime;
        public bool AutoHousekeeping = true;
        public Action<HubConfig> TuneConfig;
        public Action<SecureTcpOptions> TuneTransport;
        /// <summary>Wraps the database the hub uses (a test double that delays or fails calls).</summary>
        public Func<IHubDatabase, TestDatabase> WrapDb;
        public IHubServices Services;
        public string Allow;
        public bool ClaimHubEpoch = true;
        public bool RequireProvenDeath = true;
        /// <summary>Runs after the database is open and the hub is built, before it starts (a test that prepares the database or the clock).</summary>
        public Action<HubRig> BeforeStart;
        public Action<HubCoreOptions> TuneCoreOptions;
    }

    /// <summary>
    /// A hub on a real loopback socket with a real database, everything recorded: the log, the metrics, the seams. <see cref="Start"/> builds it, <see cref="Node"/> makes scriptable nodes, <see cref="RestartHub"/> stops the hub and starts another on the SAME database, identity and port
    /// (a hub restart). The fast-polling transport options keep tests quick; nothing else differs from production.
    /// </summary>
    public sealed class HubRig : IDisposable
    {
        public const string DefaultAllow =
            "# the nodes of the test cluster\n" +
            "node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1\n" +
            "node city-2 role=city serial=2 cidr=127.0.0.0/8 advertise=127.0.0.1:7002 kid=k1\n" +
            "node dungeon-1 role=dungeon serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7101 kid=k1\n" +
            "node rogue-1 role=city serial=3 cidr=127.0.0.0/8 advertise=127.0.0.1:7003 kid=k1\n" +
            "node gone-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7301 kid=k1 revoked\n";

        private readonly HubRigOptions options;
        private readonly string tempFolder;
        private readonly List<TestNode> nodes = new List<TestNode>();
        private string pgConnection;
        private bool disposed;

        public HubCore Core { get; private set; }
        public IHubDatabase RawDb { get; private set; }
        /// <summary>What the hub uses: a <see cref="TestDatabase"/> around <see cref="RawDb"/> when <see cref="HubRigOptions.WrapDb"/> was given, else <see cref="RawDb"/>.</summary>
        public IHubDatabase Db { get; private set; }
        public TestDatabase TestDb { get; private set; }
        public CapturingSink Log { get; } = new CapturingSink();
        public CapturingMetrics Metrics { get; } = new CapturingMetrics();
        /// <summary>What the hub emits through: <see cref="Metrics"/> behind the catalog check (a name or label the catalog does not know is counted: a test asserts there is none).</summary>
        public GameNet.Telemetry.CatalogCheckedMetrics Checked { get; }
        public RecordingServices Services { get; private set; }
        public ManualTimeSource Time { get; private set; }
        public ServerIdentity Identity { get; } = ServerIdentity.Generate();
        public ClusterSecrets Secrets { get; }
        public NodeAllowListHolder Allow { get; }
        public AccountSettings Accounts { get; } = new AccountSettings();
        public PseudonymService Pseudonyms { get; } = PseudonymService.CreateRandom();
        public int Port { get; }
        public HubClock Clock => Core.Clock;

        private HubRig(HubRigOptions o)
        {
            options = o;
            Checked = new GameNet.Telemetry.CatalogCheckedMetrics(Metrics);
            Secrets = ClusterSecrets.Create("k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray(), "k0", Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray());
            Allow = new NodeAllowListHolder();
            if (!Allow.TryLoadText(o.Allow ?? DefaultAllow, out IReadOnlyList<NodeAllowListError> errors))
                throw new InvalidOperationException(string.Join("; ", errors.Select(e => e.ToString())));
            tempFolder = Path.Combine(Path.GetTempPath(), "smhub-" + Guid.NewGuid().ToString("N"));
            Port = FreePort();
        }

        public static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        public static bool PostgresAvailable => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SM_TEST_POSTGRES")) && SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql);

        public static StoragePolicy HubStoragePolicy() => new StoragePolicy { Sections = SectionPolicy.ForGame(), RequireTransferSecret = true };

        public static HubRig Start(HubRigOptions o = null)
        {
            o = o ?? new HubRigOptions();
            var rig = new HubRig(o);
            try
            {
                rig.OpenDatabase(true);
                rig.BuildHub();
                o.BeforeStart?.Invoke(rig);
                rig.Core.Start();
            }
            catch
            {
                rig.Dispose();
                throw;
            }
            return rig;
        }

        private void OpenDatabase(bool fresh)
        {
            StoragePolicy policy = HubStoragePolicy();
            switch (options.Db)
            {
                case RigDb.Postgres:
                    pgConnection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
                    if (!PostgresAvailable)
                        Assert.Ignore("Set SM_TEST_POSTGRES (an empty test database) and have Npgsql to run the PostgreSQL variant.");
                    if (fresh)
                    {
                        SqlCharacterDatabase.DropAll(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = pgConnection });
                        using (new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = pgConnection, Policy = policy })) { }
                    }
                    RawDb = new PooledCharacterDatabase(i => new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = pgConnection, Policy = policy }),
                        new PoolOptions { Lanes = 4, OpDeadlineMs = 2500 });
                    break;
                case RigDb.Sqlite:
                    if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                        Assert.Ignore("No SQLite driver.");
                    Directory.CreateDirectory(tempFolder);
                    string file = Path.Combine(tempFolder, "hub.db");
                    var so = new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + file, Policy = policy };
                    if (fresh)
                        using (new SqlCharacterDatabase(so)) { }
                    RawDb = new PooledCharacterDatabase(i => new SqlCharacterDatabase(so), new PoolOptions { Lanes = 1, OpDeadlineMs = 2500 }); // SQLite has one writer: one lane (as HubDatabases.Open does)
                    break;
                default:
                    Directory.CreateDirectory(tempFolder);
                    RawDb = LocalFileDatabase.Open(Path.Combine(tempFolder, "db"), new LocalFileOptions { Policy = policy });
                    break;
            }
            Db = RawDb;
            if (options.WrapDb != null)
            {
                TestDb = options.WrapDb(RawDb);
                Db = TestDb;
            }
        }

        private void BuildHub()
        {
            var cfg = new HubConfig { ListenAddress = "127.0.0.1", ListenPort = Port, RequireProvenDeath = options.RequireProvenDeath };
            options.TuneConfig?.Invoke(cfg);
            if (options.VirtualTime && Time == null)
                Time = new ManualTimeSource(UnixTime.NowMs(), 1_000_000);
            Services = options.Services != null ? null : new RecordingServices();
            var core = new HubCoreOptions
            {
                Config = cfg, Database = Db, OwnsDatabase = false, Identity = Identity, Secrets = Secrets, AllowList = Allow, Accounts = Accounts, Pseudonyms = Pseudonyms,
                Services = options.Services ?? Services, Metrics = Checked, LogSink = Log, TimeSource = options.VirtualTime ? Time : null, AutoHousekeeping = options.AutoHousekeeping,
                ClaimHubEpoch = options.ClaimHubEpoch,
                TuneTransport = t =>
                {
                    t.PollIntervalMs = 10;
                    t.PreAuthTimeoutMs = 3000;
                    t.IdleTimeoutMs = 0;
                    t.WriteTimeoutMs = 3000;
                    t.StopTimeoutMs = 5000;
                    t.SupersedeWaitMs = 3000;
                    t.ConnectBurstPerSource = 1_000_000;
                    t.ConnectPerSecondPerSource = 1_000_000;
                    t.ConnectBurstPerNode = 1_000_000;
                    t.ConnectPerSecondPerNode = 1_000_000;
                    t.MaxRecordsPerSecond = 0;
                    options.TuneTransport?.Invoke(t);
                },
            };
            options.TuneCoreOptions?.Invoke(core);
            Core = new HubCore(core);
        }

        /// <summary>
        /// Stops the hub and starts another on the same database, identity, allow-list and port (the nodes' links break and they reconnect). <paramref name="reopenDatabase"/>: the database is closed and OPENED AGAIN from what is on disk too
        /// (a hub PROCESS that was killed and restarted: what was acknowledged must be there).
        /// </summary>
        public void RestartHub(bool reopenDatabase = false)
        {
            Core.Dispose();
            if (reopenDatabase)
            {
                RawDb.Dispose();
                OpenDatabase(false);
            }
            BuildHub();
            Core.Start();
        }

        public NodeCredentials Mint(string nodeId, NodeRole role, uint serial = 1, string kid = "k1") =>
            NodeCredentials.Create(nodeId, role, serial, kid, Secrets.DeriveNodeSecret(kid, nodeId, role, serial));

        public SecureTcpOptions NodeOptions(Action<SecureTcpOptions> tune = null)
        {
            var o = new SecureTcpOptions
            {
                // IdleTimeoutMs: on a NODE, 0 (and the default) mean "3 x the heartbeat the Welcome announces" (6 s): a scriptable node that does not heartbeat would close its own link in a long test. One hour = never.
                PollIntervalMs = 10, PreAuthTimeoutMs = 3000, IdleTimeoutMs = 3_600_000, WriteTimeoutMs = 3000, StopTimeoutMs = 5000, ConnectTimeoutMs = 2000, HandshakeTimeoutMs = 4000,
                ReconnectBaseMs = 5, ReconnectCapMs = 50, MaxRecordsPerSecond = 0,
            };
            tune?.Invoke(o);
            return o;
        }

        /// <summary>A scriptable node with the credentials the allow-list expects for <paramref name="nodeId"/> (not connected yet).</summary>
        public TestNode Node(string nodeId, NodeRole? role = null, uint? serial = null, string incarnation = null)
        {
            NodeRole r = role ?? (nodeId.StartsWith("dungeon", StringComparison.Ordinal) ? NodeRole.Dungeon : NodeRole.City);
            uint s = serial ?? (nodeId == "city-2" ? 2u : nodeId == "rogue-1" ? 3u : 1u);
            var n = new TestNode(Mint(nodeId, r, s), "127.0.0.1", Port, new[] { Identity.Current.Public }, NodeOptions(), incarnation);
            lock (nodes)
                nodes.Add(n);
            return n;
        }

        /// <summary>A node that connected, got its Welcome, sent its report and whose request gate is open.</summary>
        public TestNode ConnectedNode(string nodeId, NodeRole? role = null, uint? serial = null)
        {
            TestNode n = Node(nodeId, role, serial);
            ConnectResult r = n.Connect();
            Assert.IsTrue(r.Connected, nodeId + " could not connect: " + r.Outcome + " " + r.Detail);
            WaitGate(nodeId);
            return n;
        }

        public NodeSession Session(string nodeId) => Core.Registry.GetSession(nodeId);

        /// <summary>Time passes for the hub (virtual time only) and the in-memory pass runs once: node states, the request gates' deadlines, expired grants.</summary>
        public void Advance(long ms)
        {
            if (Time == null)
                throw new InvalidOperationException("The rig was not started with VirtualTime.");
            Time.Advance(ms);
            Core.Registry.Sweep();
            Core.Grants.Sweep();
        }

        public void WaitGate(string nodeId)
        {
            Assert.IsTrue(Wait.Until(() => Session(nodeId) != null && Session(nodeId).GateOpen && Session(nodeId).ReportAccepted), "the request gate of " + nodeId + " did not open");
        }

        // ====================================================================== data
        public AccountRecord NewAccount(string name = null)
        {
            DbResult<AccountRecord> a = RawDb.CreateAccount(name ?? "acct" + Guid.NewGuid().ToString("N").Substring(0, 8), "hash", UnixTime.NowMs());
            Assert.IsTrue(a.IsOk, a.ToString());
            return a.Value;
        }

        public CharacterRecord NewCharacter(AccountRecord account, string name = null, Dictionary<string, string> sections = null)
        {
            var s = sections ?? new Dictionary<string, string> { { "profile", "{\"n\":1}" }, { "card", "level 1" } };
            DbResult<CharacterRecord> c = RawDb.CreateCharacter(account.Id, name ?? "Hero" + Guid.NewGuid().ToString("N").Substring(0, 8), s, 5, UnixTime.NowMs());
            Assert.IsTrue(c.IsOk, c.ToString());
            return c.Value;
        }

        /// <summary>Opens a client connection on the node and issues the hub's grant for it (what the account front would do), returning the grant.</summary>
        public HubGrant Grant(TestNode node, long connKey, AccountRecord account, CharacterRecord character, long ttlMs = 30_000)
        {
            node.SendMessage(new LinkClientOpen(connKey, "10.1.2.3"));
            Assert.IsTrue(Wait.Until(() => Session(node.NodeId) != null && Session(node.NodeId).Clients.IsOpen(connKey)),
                "the client connection " + connKey + " of " + node.NodeId + " did not open: hub session " + (Session(node.NodeId) == null ? "none" : Session(node.NodeId).ToString()) + ", node connected " + node.IsConnected + ", last close " + node.LastClose + "\nlog:\n" + Log.All());
            GrantIssue g = Core.Grants.Issue(Session(node.NodeId), connKey, account.Id, character.Id, ttlMs);
            Assert.IsTrue(g.Issued, g.Refusal.ToString());
            return g.Grant;
        }

        /// <summary>Gives a character to a node the way a player's enter does: the grant, then AcquireLease; returns the grant the hub answered.</summary>
        public LinkGrant Enter(TestNode node, AccountRecord account, CharacterRecord character, long connKey = 1)
        {
            Grant(node, connKey, account, character);
            LinkResponse r = node.Call(new RpcAcquireLease(character.Id, RealmIds.City));
            return TestNode.GrantOf(r);
        }

        /// <summary>The text of every audit row the database holds.</summary>
        public string AuditText() => string.Join("\n", RawDb.ReadAudit(100000, null).Select(a => a.ToString()));

        /// <summary>The bytes of every file the database keeps (the local-file database's folder; the SQLite file and its journal): what a scan for a secret reads. Empty for PostgreSQL.</summary>
        public IEnumerable<byte[]> DataFileContents()
        {
            if (!Directory.Exists(tempFolder))
                yield break;
            foreach (string path in Directory.GetFiles(tempFolder, "*", SearchOption.AllDirectories))
            {
                byte[] data;
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var ms = new MemoryStream())
                    {
                        fs.CopyTo(ms);
                        data = ms.ToArray();
                    }
                }
                catch (IOException)
                {
                    continue;
                }
                yield return data;
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            lock (nodes)
                foreach (TestNode n in nodes)
                    try { n.Dispose(); } catch (Exception) { }
            try { Core?.Dispose(); } catch (Exception) { }
            try { RawDb?.Dispose(); } catch (Exception) { }
            try { Secrets?.Dispose(); } catch (Exception) { }
            try
            {
                if (Directory.Exists(tempFolder))
                    Directory.Delete(tempFolder, true);
            }
            catch (Exception)
            {
            }
        }
    }
}
