using System;
using System.IO;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using GameNet.Telemetry;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The character database of a running server: opens it when a host or a dedicated server starts (as the Persistence Settings and the
    /// command line say), holds the session manager and the account service the network layer uses, pumps leases and retries, and
    /// closes everything - every player stored - when the server stops or the game quits.
    /// <para>No <see cref="PersistenceSettings"/> asset (or <c>-nodb</c>): nothing here runs and the game works as it did before accounts.
    /// A database that is configured but cannot be opened keeps the gate CLOSED (<see cref="PersistenceHooks.ServerManaged"/>): nobody can log
    /// in, rather than everybody playing without being saved.</para>
    /// </summary>
    public static class PersistenceService
    {
        private static PersistenceSettings settings;
        private static ICharacterDatabase database;
        private static SessionManager sessions;
        private static AccountService accounts;
        private static string serverId = "main";
        private static string problem = "";
        private static string backendName = "";
        private static bool wanted;
        private static bool wasWalletSavesEnabled = true;
        private static Runner runner;
        private static bool installed;
        private static ISessionExecutor executor;
        private static ExecutorChoice executorChoice;
        private static PumpPlan pumpPlan = new PumpPlan();
        private static IDisposable serviceHandle;
        private static IDisposable telemetryHandle;
        private static ServerIdentity identity;
        private static LocalAccountGateway gateway;

        /// <summary>Persistence is configured for this process (a Persistence Settings asset that is on, and no <c>-nodb</c>).</summary>
        public static bool Wanted => wanted;

        /// <summary>
        /// This process uses accounts (a Persistence Settings asset that is on, and no <c>-nodb</c> on the command line). A client asks this
        /// before it connects: with accounts it does not need a character of its own, the server gives it one after the login.
        /// </summary>
        public static bool IsConfiguredForThisProcess
        {
            get
            {
                if (!PersistenceSettings.IsConfigured)
                    return false;
                try
                {
                    return !PersistenceLaunchOptions.Parse(Environment.GetCommandLineArgs()).Disabled;
                }
                catch (NotSupportedException)
                {
                    return true;
                }
            }
        }

        /// <summary>The database is open: accounts and characters work.</summary>
        public static bool IsActive => sessions != null;

        /// <summary>Why it is not active though configured (empty otherwise).</summary>
        public static string Problem => problem;

        public static PersistenceSettings Settings => settings;
        public static ICharacterDatabase Database => database;
        public static SessionManager Sessions => sessions;
        public static AccountService Accounts => accounts;
        public static string ServerId => serverId;
        public static string BackendName => backendName;

        /// <summary>
        /// The account gateway: terminates every client's secure channel and runs the account conversation (login, characters, password change). The login relay only passes it opaque frames,
        /// so the game server's code never handles a password. Null until the database is open.
        /// </summary>
        public static LocalAccountGateway Gateway => gateway;

        /// <summary>This server's identity (its private key never leaves the process; clients pin the public half).</summary>
        public static ServerIdentity Identity => identity;

        /// <summary>
        /// Where metrics are counted. Until something installs a registry the server starts the telemetry module's own (see <see cref="EnsureTelemetry"/>, called when the server starts), so the security metrics
        /// (<c>sm_defense_level</c>, <c>sm_guard_*</c>, <c>sm_account_*</c>) are counted in a running game and not thrown away. Read when the gateway is built.
        /// </summary>
        public static IMetrics Metrics = NullMetrics.Instance;

        private static TelemetryHost telemetry;

        /// <summary>
        /// Starts the telemetry host (a registry, the process sampler thread, NO network endpoint) and makes its registry <see cref="Metrics"/>, unless something else has installed a registry already. A failure here must
        /// never stop the server: the metrics are then simply not kept.
        /// </summary>
        private static void EnsureTelemetry()
        {
            if (!ReferenceEquals(Metrics, NullMetrics.Instance) || telemetry != null)
                return;
            try
            {
                var host = new TelemetryHost(new TelemetryOptions { LogSink = UnityLogSink.Instance, Slo = null });
                host.Start();
                telemetry = host;
                telemetryHandle = ServiceHost.Register("telemetry", host); // stopped on quit / leaving play mode / before an assembly reload, after the persistence service (registered later)
                PersistenceService.Metrics = host.Metrics; // (every security metric of the gateway, the guard and the handlers is counted here from now on)
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Persistence] The metrics registry could not be started, so security metrics are not kept: " + e.Message);
                telemetry = null;
            }
        }

        /// <summary>The server is stopping: every player must be captured and stored now (raised before the database closes).</summary>
        public static event Action BeforeStop;

        /// <summary>The database opened.</summary>
        public static event Action Started;

        /// <summary>A character's session was lost to another host (the player must be stopped).</summary>
        public static event Action<LiveCharacter> SessionLost;

        /// <summary>A queued save finished (a pooled executor saves behind the call): how it ended. Raised on the main thread, from the pump.</summary>
        public static event Action<LiveCharacter, SaveOutcome> SaveCompleted;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Stop();
            settings = null;
            database = null;
            sessions = null;
            accounts = null;
            identity = null;
            gateway = null;
            problem = "";
            wanted = false;
            runner = null;
            installed = false;
            BeforeStop = null;
            Started = null;
            SessionLost = null;
            SaveCompleted = null;
            executor = null;
            executorChoice = null;
            serviceHandle = null;
            telemetryHandle = null;
            pumpPlan = new PumpPlan();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            if (installed)
                return;
            installed = true;
            NetAuthority.ModeChanged += OnModeChanged;
            OnModeChanged(NetAuthority.Mode);
        }

        private static void OnModeChanged(NetMode mode)
        {
            if (mode == NetMode.Host || mode == NetMode.Server)
                TryStart();
            else
                Stop();
        }

        // ------------------------------------------------------------------ opening
        /// <summary>Opens the database for this process (idempotent). False when persistence is off or the database could not be opened (<see cref="Problem"/>).</summary>
        public static bool TryStart()
        {
            if (sessions != null)
                return true;
            PersistenceLaunchOptions launch = PersistenceLaunchOptions.Parse(Environment.GetCommandLineArgs(), Environment.GetEnvironmentVariable);
            settings = PersistenceSettings.Instance;
            wanted = settings != null && settings.useDatabase && !launch.Disabled;
            PersistenceHooks.ServerManaged = wanted;
            PersistenceHooks.AllowUnorderedFlows = settings != null && settings.allowUnorderedFlows;
            if (!wanted)
            {
                problem = "";
                if (NetAuthority.Mode == NetMode.Server)
                {
                    // A production server without accounts would let every client bring its own character: refuse unless the operator said so explicitly (-allowunauthenticatedcharacters).
                    DeploymentDecision open = DeploymentPolicy.Evaluate(SecurityProfile.Facts(NetAuthority.Mode, false, false, false, SecuritySettings.Active, settings));
                    SecurityProfile.Report(open, Debug.LogWarning, Debug.LogError);
                    if (!open.CanStart)
                    {
                        problem = string.Join(" ", open.Violations);
                        wanted = true;
                        PersistenceHooks.ServerManaged = true; // fail closed: nobody can log in, nobody is spawned
                        SecurityProfile.ExitIfBatch("the server is not configured safely: " + open.Violations[0]);
                    }
                }
                return false;
            }
            if (!(PersistenceHooks.LoginRelayPresent != null && PersistenceHooks.LoginRelayPresent()))
            {
                Debug.LogError("[Persistence] The Bootstrap scene has no Net Login relay (on its own 'Network Login' object), so nobody could log in. " +
                               "Run Tools > SimpleMovements > Network > Add Missing Relays To Network World (open scenes) with the Bootstrap scene open, and save it.");
#if UNITY_EDITOR
                Debug.LogWarning("[Persistence] In the editor this run goes on WITHOUT accounts, so you can still play.");
                PersistenceHooks.ServerManaged = false;
                wanted = false;
                problem = "";
                return false;
#endif
            }
            problem = "";
            try
            {
                serverId = PersistenceLaunchOptions.CleanServerId(!string.IsNullOrEmpty(launch.ServerId) ? launch.ServerId : settings.serverId, "main");
                database = OpenDatabase(settings, launch, Log, out backendName);
                executorChoice = ExecutorPlan.Choose(Application.isEditor, Application.isBatchMode, NetAuthority.Mode == NetMode.Server,
                    ExecutorPlan.OverrideFrom(Environment.GetCommandLineArgs(), Environment.GetEnvironmentVariable), SystemInfo.processorCount);
                executor = executorChoice.Kind == ExecutorKind.Pooled ? new PooledSessionExecutor(executorChoice.CellThreads, executorChoice.BlockingThreads) : null;
                sessions = new SessionManager(database, serverId, SystemClock.Instance, settings.ToOptions(), null, executor) { Log = Log };
                sessions.SessionLost += OnSessionLost;
                sessions.SaveCompleted += OnSaveCompleted;
                sessions.Alarm += OnAlarm;
                pumpPlan = new PumpPlan();
                EnsureTelemetry(); // before the gateway exists: it takes its metrics from here
                OpenAccounts(launch);
                wasWalletSavesEnabled = WalletSaves.Enabled;
                if (settings.keepWalletInDatabase)
                    WalletSaves.Enabled = false; // the money lives in the character record now
                PersistenceHooks.StatusLine = StatusLine;
                EnsureRunner();
                Log($"Character database open: {backendName}, server '{serverId}' (generation {sessions.Generation}), session executor {executorChoice}.");
                serviceHandle = ServiceHost.Register("persistence", StopForHost, bounded: false); // stores every player, then stops the work queues, the pool and the database
                NetSelfChecks.RunForServer();
                Started?.Invoke();
                return true;
            }
            catch (Exception e)
            {
                problem = e.Message;
                Debug.LogError("[Persistence] The character database could not be opened: " + e.Message + "\nNobody can log in until it can (turn the Persistence Settings off, or use -nodb, to play without accounts).");
                if (executor != null)
                    try { executor.Dispose(); } catch (Exception) { }
                executor = null;
                if (database != null)
                    try { database.Dispose(); } catch (Exception) { }
                database = null;
                sessions = null;
                accounts = null;
                identity = null;
                gateway = null;
                return false;
            }
        }

        // ------------------------------------------------------------------ security: identity, pepper, gateway
        /// <summary>
        /// Builds what keeps accounts safe: the server's identity key (clients verify it before sending a password), the password pepper, the account service
        /// with its hashing budget, and the gateway. Anything missing that a server facing players needs makes this throw: the server then refuses logins
        /// (fail closed) instead of running with weaker protection.
        /// </summary>
        private static void OpenAccounts(PersistenceLaunchOptions launch)
        {
            SecuritySettings security = SecuritySettings.Active;

            // 0. the deployment decision: what this process may relax, and whether it may start at all
            string keyFile = Environment.GetEnvironmentVariable("SM_SERVER_KEY_FILE");
            if (string.IsNullOrWhiteSpace(keyFile))
                keyFile = Path.Combine(Application.persistentDataPath, "Security", "server-identity.key");
            if (!StaticPepper.TryFromEnvironmentOrFile(Environment.GetEnvironmentVariable, out IPepperProvider pepper, out string pepperProblem))
                throw new InvalidOperationException(pepperProblem);
            bool keyProvided = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ServerIdentity.DefaultEnvironmentName)) || File.Exists(keyFile);
            DeploymentDecision decision = DeploymentPolicy.Evaluate(SecurityProfile.Facts(NetAuthority.Mode, true, pepper.HasPepper, keyProvided, security, settings));
            SecurityProfile.Report(decision, Debug.LogWarning, Debug.LogError);
            if (!decision.CanStart)
            {
                SecurityProfile.ExitIfBatch("the server is not configured safely: " + decision.Violations[0]);
                throw new InvalidOperationException(string.Join(" ", decision.Violations));
            }

            // 0b. the cryptography of THIS runtime must compute the right answers (and tell how fast it is): a build that cannot is refused, not trusted
            SelfTestResult crypto = SelfTest.Run(true);
            Log(crypto.Summary());
            if (!crypto.Ok)
            {
                SecurityProfile.ExitIfBatch("the cryptography self-test failed");
                throw new InvalidOperationException("The security self-test failed on this runtime, so logins are refused: " + string.Join("; ", crypto.Failures));
            }
            double hashMs = crypto.EstimatePasswordHashMs(PasswordHasher.DefaultIterations);
            if (hashMs > 1500)
                Debug.LogWarning("[Security] On this runtime one password check costs about " + hashMs.ToString("0") + " ms of one core (measured: PBKDF2 x80000 = " + crypto.Pbkdf2Ms80000.ToString("0") + " ms). " +
                                 "Logins will be slow and a few at once can use all the hashing capacity: use a server build with a faster scripting backend or fewer players per process.");

            // 1. identity
            if (!ServerIdentity.TryLoad(Environment.GetEnvironmentVariable, ServerIdentity.DefaultEnvironmentName, keyFile, decision.MayCreateServerKey, out ServerIdentity loaded, out string identityProblem, out bool created, EnvironmentFlag("SM_ALLOW_INSECURE_KEY_FILE")))
                throw new InvalidOperationException(identityProblem + " (Tools > SimpleMovements > Network > Security > Generate Server Identity makes one.)");
            identity = loaded;
            Log((created ? "Made a new server identity (saved to " + keyFile + "). " : "Server identity loaded. ") + "Clients pin this PUBLIC key: " + identity.PublicKeyText + "  (fingerprint " + identity.Fingerprint + ")");

            // 2. pepper
            bool requirePepper = decision.PepperRequired;
            if (!pepper.HasPepper)
                Debug.LogWarning("[Security] No password pepper (SM_PASSWORD_PEPPER_FILE or SM_PASSWORD_PEPPER): stored password hashes are the weaker kind. Fine for a local run, not for a server other people use.");

            // 3. accounts: slow hashing under a CPU budget, never below the iteration floor
            AccountPolicy accountPolicy = AccountPolicyDefaults.ForHashing(settings.passwordIterations, pepper, requirePepper); // the same base the editor's account tool uses
            accountPolicy.AllowRegistration = settings.allowRegistration;
            accountPolicy.Gate = HashingGate.CreateDefault();
            accountPolicy.HashAttemptsBurst = security.passwordAttemptsBurst;
            if (launch != null)
            {
                // the operator's password list file and token policy (command line or environment). A value that is not understood stops the start: a mistyped security option never silently means the default.
                // The problems name the option and what it accepts, never the value.
                if (launch.Problems.Count > 0)
                    throw new InvalidOperationException("Launch options not understood: " + string.Join(" ", launch.Problems));
                launch.ApplyTo(accountPolicy); // a password list file that cannot be read stops the start in the service constructor: never a silently weaker policy
            }
            accounts = new AccountService(database, SystemClock.Instance, accountPolicy);
            Log(accounts.Policy.Describe()); // the account policy knobs and why (no secret is ever in it)

            // 4. the gateway
            var accountSettings = new AccountSettings
            {
                ServerName = serverId,
                AllowRegistration = settings.allowRegistration,
                AllowDevLoginForHost = decision.DevLoginForHostHonoured,
                AllowDevLoginForAll = decision.DevLoginForAllHonoured,
                DevAccountName = string.IsNullOrWhiteSpace(settings.devAccountName) ? "dev" : settings.devAccountName.Trim(),
                AutoEnterLastCharacter = settings.autoEnterLastCharacter,
                MaxCharactersPerAccount = settings.maxCharactersPerAccount,
                InviteCodeRequired = settings.inviteCodeRequired || EnvironmentFlag("SM_INVITE_REQUIRED"),
            };
            // The game builds that may log in (empty: every build). The server's own build when "only the same build" is on, the listed ones, and those of SM_ACCEPTED_BUILDS (an operator's rollout, no rebuild needed).
            accountSettings.AcceptedClientBuilds = AcceptedBuilds(settings.onlySameBuild ? Application.version : "", settings.acceptedBuilds, Environment.GetEnvironmentVariable("SM_ACCEPTED_BUILDS"));
            if (accountSettings.AcceptedClientBuilds.Count > 0)
                Log("Only these game builds may log in: " + string.Join(", ", accountSettings.AcceptedClientBuilds) + " (an older game is told to update; the dev login is not checked).");
            // The invitation codes are the OPERATOR's secret: they come from the environment (never from an asset), are kept only as keyed hashes in memory, and are compared in constant time.
            string inviteText = Environment.GetEnvironmentVariable("SM_INVITE_CODES");
            if (!string.IsNullOrWhiteSpace(inviteText))
                foreach (string code in inviteText.Split(','))
                    accountSettings.InviteCodes.Add(code.Trim());
            if (accountSettings.InviteCodeRequired)
                Log(accountSettings.InviteCodes.Count > 0
                    ? "Registration needs an invitation code (" + accountSettings.InviteCodes.Count + " code(s) loaded from SM_INVITE_CODES)."
                    : "Registration needs an invitation code, but SM_INVITE_CODES is empty: nobody can register until codes are set.");
            var guardOptions = new ConnectionGuardOptions
            {
                MaxConnectionsPerIp = security.maxConnectionsPerAddress,
                MaxPreAuthPerIp = security.maxUnauthenticatedPerAddress,
                MaxPreAuthTotal = security.maxUnauthenticatedTotal,
                MaxConnectionsUnknownAddress = security.maxConnectionsUnknownAddress,
                FirstFrameDeadlineMs = (long)(security.firstFrameTimeoutSeconds * 1000f),
                ChannelUpDeadlineMs = (long)(security.helloTimeoutSeconds * 1000f),
                LoginDeadlineMs = (long)(security.loginTimeoutSeconds * 1000f),
                LoggedInIdleMs = (long)(security.loggedInIdleSeconds * 1000f),
                EnteringDeadlineMs = (long)(security.enteringTimeoutSeconds * 1000f),
            };
            // The network library is told to accept the player cap PLUS room for connections that have not logged in yet (NetBootstrap): the guard's pre-authentication ceiling stays inside that room, so its caps,
            // deadlines and eviction act BEFORE the library starts refusing connections.
            Func<int> inWorldCap = PersistenceHooks.InWorldCap;
            if (inWorldCap != null)
            {
                int cap = inWorldCap();
                guardOptions.MaxPreAuthTotal = Mathf.Min(guardOptions.MaxPreAuthTotal, ConnectionGuardOptions.PreAuthPoolSize(cap));
                // ...and the guard itself limits ALL connections to the number it expects (the library is told twice that), so a newcomer is always seen by the guard, which evicts the oldest idle character-list
                // connection for it instead of the library refusing it before any limit of ours can act
                guardOptions.MaxTotalConnections = ConnectionGuardOptions.TotalConnectionLimit(cap);
            }
            // How handshakes are admitted: the retry cookie (on unless the settings say the transport already proves where clients come from), and a budget sized from what a hello COSTS on this machine and
            // runtime (three X25519 multiplications, timed once now): at most a quarter of one core by default.
            var handshake = new HandshakeAdmissionOptions
            {
                RequireRetryCookie = security.requireRetryCookie,
                MaxCoreFraction = Mathf.Clamp(security.helloCpuPercent, 5, 100) / 100.0,
            };
            HelloCost helloCost = HelloCostProbe.Cached;
            HelloBudget hellos = handshake.CreateBudget(helloCost);
            Log($"Handshake budget: {hellos.PerSecond:0} hellos/s (burst {hellos.Burst:0}) = {Mathf.Clamp(security.helloCpuPercent, 5, 100)}% of one core at {helloCost.HelloMicros:0} us per hello (measured here)." +
                (handshake.RequireRetryCookie ? "" : " The retry cookie is OFF (the settings say the transport proves where clients come from)."));
            gateway = LocalAccountGateway.Create(database, accounts, identity, accountSettings, new UnityProfileValidator(), UnityLogSink.Instance, Metrics, null, new AccountWorkQueue(false, Mathf.Max(0, security.authWorkerThreads)), null, guardOptions, null, hellos, handshake);
        }

        /// <summary>
        /// Opens the database the settings and the launch options describe (the command line and the environment win over the asset).
        /// Throws when it cannot be opened; the caller disposes it. Used by the running server and by the editor's account tool.
        /// </summary>
        public static ICharacterDatabase OpenDatabase(PersistenceSettings settings, PersistenceLaunchOptions launch, Action<string> log, out string name)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));
            if (launch == null)
                launch = new PersistenceLaunchOptions();
            if (launch.Problems.Count > 0)
                throw new InvalidOperationException("Launch options not understood: " + string.Join(" ", launch.Problems)); // before any connection is made with what was given
            string chosen = PersistenceLaunchOptions.NormalizeBackend(launch.Backend);
            PersistenceBackend backend = settings.backend;
            if (chosen == "local") backend = PersistenceBackend.LocalFile;
            else if (chosen == "postgres") backend = PersistenceBackend.PostgreSql;
            else if (chosen == "sqlite") backend = PersistenceBackend.Sqlite;
            string connection = !string.IsNullOrEmpty(launch.Connection) ? launch.Connection : settings.connectionString;
            string folder = !string.IsNullOrEmpty(launch.Path) ? launch.Path : settings.ResolveFolder();
            switch (backend)
            {
                case PersistenceBackend.PostgreSql:
                    if (string.IsNullOrWhiteSpace(connection))
                        throw new InvalidOperationException("PostgreSQL needs a connection string (Persistence Settings, the SM_DB_CONNECTION environment variable or -dbconn).");
                    name = "PostgreSQL";
                    return new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection, CreateSchema = settings.createSchema, Log = log });
                case PersistenceBackend.Sqlite:
                    if (string.IsNullOrWhiteSpace(connection))
                    {
                        System.IO.Directory.CreateDirectory(folder);
                        connection = "Data Source=" + System.IO.Path.Combine(folder, "characters.db");
                    }
                    name = "SQLite";
                    return new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = connection, CreateSchema = settings.createSchema, Log = log });
                default:
                    name = "local file (" + folder + ")";
                    return LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = settings.flushToDisk, Log = log });
            }
        }

        // ------------------------------------------------------------------ closing
        /// <summary>Stores every player and closes the database (idempotent).</summary>
        public static void Stop()
        {
            if (serviceHandle != null)
            {
                serviceHandle.Dispose(); // (the service host stops what is registered once: this call is that stop, or an earlier one)
                serviceHandle = null;
            }
            if (sessions == null && database == null)
            {
                StopTelemetry();
                PersistenceHooks.ServerManaged = false;
                return;
            }
            try
            {
                Action before = BeforeStop;
                if (before != null)
                    before();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            try
            {
                if (sessions != null)
                {
                    int failed = sessions.CloseAll(null);
                    if (failed > 0)
                        Debug.LogError($"[Persistence] {failed} character(s) could not be stored while the server stopped (the database did not answer): their last saved state stands.");
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            // The gateway (and with it the work queue, whose worker threads may be inside a database call) stops FIRST: it refuses new work and joins its workers (within one overall deadline) before the database
            // they use is disposed. The sessions were closed above while it could still answer.
            try
            {
                if (gateway != null)
                    gateway.Dispose();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            // the pool's threads call the database: they leave before it is disposed
            try
            {
                if (executor != null)
                    executor.Dispose();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            try
            {
                if (database != null)
                    database.Dispose();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            if (sessions != null)
            {
                sessions.SessionLost -= OnSessionLost;
                sessions.SaveCompleted -= OnSaveCompleted;
                sessions.Alarm -= OnAlarm;
            }
            executor = null;
            executorChoice = null;
            StopTelemetry();
            gateway = null;
            identity = null;
            sessions = null;
            accounts = null;
            database = null;
            PersistenceHooks.ServerManaged = false;
            PersistenceHooks.StatusLine = null;
            WalletSaves.Enabled = wasWalletSavesEnabled;
            Log("Character database closed.");
        }

        /// <summary>Stops the sampler thread of the telemetry host this service started (play mode ends: a thread must not outlive it) and goes back to counting nothing until the next start.</summary>
        private static void StopTelemetry()
        {
            if (telemetry == null)
                return;
            if (telemetryHandle != null)
            {
                telemetryHandle.Dispose();
                telemetryHandle = null;
            }
            try
            {
                telemetry.Stop();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            if (ReferenceEquals(Metrics, telemetry.Metrics))
                Metrics = NullMetrics.Instance;
            telemetry = null;
        }

        private static void OnSessionLost(LiveCharacter session)
        {
            Action<LiveCharacter> handler = SessionLost;
            if (handler != null)
                handler(session);
        }

        private static void OnSaveCompleted(LiveCharacter session, SaveOutcome outcome)
        {
            Action<LiveCharacter, SaveOutcome> handler = SaveCompleted;
            if (handler != null)
                handler(session, outcome);
        }

        /// <summary>Something is wrong that a person must look at (two writers on one character, a logout that cannot be stored, a job that threw): an error line, never swallowed.</summary>
        private static void OnAlarm(LiveCharacter session, string text)
        {
            Debug.LogError(ConsoleLine.Seal("[Persistence] ALARM for '" + (session != null ? session.Name : "?") + "': " + text, ConsoleLine.MaxErrorLineChars));
        }

        /// <summary>The service host's stop: stores every player and closes everything. False only when something is still open afterwards.</summary>
        private static bool StopForHost()
        {
            Stop();
            return sessions == null && database == null;
        }

        // ------------------------------------------------------------------ status
        /// <summary>One line for the server's log.</summary>
        public static string StatusLine()
        {
            if (sessions == null)
                return null;
            string line = OperatorStatus.Format(sessions.Gauges(), sessions.Stats, executorChoice != null ? executorChoice.Kind : ExecutorKind.Inline, backendName);
            long left = UnityLogSink.Instance.LinesLeftOut;
            return left > 0 ? line + " · log lines left out " + left : line;
        }

        private static void Log(string text) => Debug.Log("[Persistence] " + text);

        /// <summary>The builds that may log in: the server's own (when given), the listed ones and the environment's, cleaned, without repeats (see <see cref="GameNet.Accounts.ClientBuildGate.ParseAccepted"/>).</summary>
        public static System.Collections.Generic.List<string> AcceptedBuilds(string ownBuild, string listed, string environment)
        {
            string own = GameNet.Accounts.ClientBuildGate.Clean(ownBuild);
            var all = GameNet.Accounts.ClientBuildGate.ParseAccepted((own.Length > 0 ? own + "," : "") + (listed ?? "") + "," + (environment ?? ""));
            return all;
        }

        private static bool EnvironmentFlag(string name)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return !string.IsNullOrWhiteSpace(v) && (v.Trim() == "1" || string.Equals(v.Trim(), "true", StringComparison.OrdinalIgnoreCase));
        }

        // ------------------------------------------------------------------ runner
        private static void EnsureRunner()
        {
            if (runner != null || !Application.isPlaying)
                return;
            var go = new GameObject("[Persistence]") { hideFlags = HideFlags.HideInHierarchy };
            UnityEngine.Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<Runner>();
        }

        /// <summary>Keeps leases alive, retries what could not be stored, and stores everything when the game quits.</summary>
        private sealed class Runner : MonoBehaviour
        {
            private void Update()
            {
                SessionManager m = sessions;
                if (m == null)
                    return;
                // a long counting milliseconds on the monotonic clock: a float such as Time.unscaledTime loses its resolution after days of uptime, and a server stays up for weeks
                PumpStep step = pumpPlan.Next(MonotonicClock.NowMs());
                try
                {
                    // the continuations of value moves and the save results of a pool are raised only here: every frame (within a small budget), not once a second
                    if (step.RaiseEvents)
                        m.RaiseEvents(pumpPlan.EventBudgetMs);
                    if (step.FullPump)
                        m.Pump();
                    if (step.Housekeeping)
                        UnityLogSink.Instance.Flush();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }

            private void OnApplicationQuit()
            {
                Stop();
            }
        }
    }
}
