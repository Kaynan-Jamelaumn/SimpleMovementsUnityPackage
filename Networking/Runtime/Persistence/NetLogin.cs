#if FISHNET
using System;
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using UnityEngine;
using AccountPhase = GameNet.Accounts.ClientPhase;

namespace GameNet
{
    /// <summary>What a server tells a client that has just connected (and verified the server).</summary>
    public struct LoginInfo
    {
        /// <summary>The server keeps accounts and characters (false: the network game as it was before - characters come from each machine).</summary>
        public bool usesAccounts;
        /// <summary>The character database is open (false: <see cref="message"/> says why; nobody can log in).</summary>
        public bool available;
        public string message;
        public bool allowRegistration;
        /// <summary>Making an account needs an invitation code (the operator's switch): the login screen asks for one.</summary>
        public bool inviteRequired;
        /// <summary>This connection may log in with no password (the quick local run).</summary>
        public bool devLogin;
        /// <summary>Enter the character played last without showing the list.</summary>
        public bool autoEnter;
        public string serverName;
    }

    /// <summary>One line of the character list.</summary>
    public struct CharacterEntry
    {
        public string id;
        public string name;
        public string card;
        public long lastPlayedMs;
        public bool online;
    }

    /// <summary>
    /// Login and character choice over the network: a relay that lives on an object of its own, "Network Login", in the Bootstrap scene (never on the "Network World" object with the game relays: it is the one object a connection that has not logged in observes) and that is deliberately BLIND.
    /// <para>A client and the server's account gateway (<see cref="PersistenceService.Gateway"/>) talk through an encrypted, authenticated channel that the client
    /// opens only after it has verified the server's identity key (pinned in the game, see <see cref="SecuritySettings"/>). This relay only carries opaque frames between
    /// them (<c>ServerSecure</c> / <c>TargetSecure</c>): <b>it never sees a password</b>, a login, or anything else of the account conversation, so a bug here, a modified game server
    /// or a sniffer on the network learns nothing about other players' passwords. What the relay does see is what the game server must act on: that a connection logged in as
    /// an account, that it wants to enter the world with a character (which the server then opens and spawns, see <see cref="NetPlayerSpawner"/>, <see cref="PlayerPersistence"/>),
    /// and that it left.</para>
    /// <para>With no database configured the relay only says so (<see cref="LoginInfo.usesAccounts"/> false) and the old flow runs. A client cannot name an account or a character
    /// it does not own: the gateway checks every request against the logged-in account.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public class NetLogin : NetworkBehaviour
    {
        public static NetLogin Instance { get; private set; }

        /// <summary>This client's server keeps accounts (known once the server answered; false before that and without a database).</summary>
        public static bool ClientUsesAccounts { get; private set; }

        public enum ClientPhase { Connecting, NeedLogin, LoggedIn, Entering, InWorld, Unavailable }

        // ------------------------------------------------------------------ client state (read by the login screen)
        public ClientPhase Phase { get; private set; } = ClientPhase.Connecting;
        public LoginInfo Info { get; private set; }
        public string AccountName { get; private set; } = "";
        public CharacterEntry[] Characters { get; private set; } = new CharacterEntry[0];
        public string Message { get; private set; } = "";
        public bool Busy => client != null && client.Busy;

        /// <summary>The fingerprint of the key the server proved it holds (a player can compare it with the one the game's publisher gives out); empty before the channel is up.</summary>
        public string ServerFingerprint => client != null ? client.ServerFingerprint : "";

        /// <summary>Why the connection to the server's account service failed (a changed server key, a tampered channel...); empty while it works.</summary>
        public string FailureReason => client != null ? client.FailureReason : "";

        /// <summary>Something the login screen shows changed.</summary>
        public event Action Changed;

        /// <summary>First-use trust remembered a server key (development, LAN): the fingerprint to show.</summary>
        public event Action<string> ServerKeyLearned;

        /// <summary>
        /// This connection may offer "Stay logged in on this device": the server has resume tokens on AND this game pins the server's key (never for first-use trust, never for a host's own client, never in batch mode).
        /// </summary>
        public bool CanRemember => client != null && tokenStore != null && client.ResumeSupported;

        /// <summary>This device holds a resume token for the server it is connected to (the login screen then offers "Forget this device"). The token itself is never exposed.</summary>
        public bool DeviceRemembered => deviceRemembered;

        /// <summary>The one automatic resume of this connection is out and unanswered: the login screen says "signing you in" instead of showing the form.</summary>
        public bool Resuming => resuming;

        /// <summary>The server did not accept this device's token (or has none for it): show the login form with a neutral "please sign in again". Not an error, and never says why.</summary>
        public bool NeedsPassword => client != null && client.NeedsPassword;

        /// <summary>The server answered "log out everywhere" (ok, a fixed message). On success every session and token of the account is ended; this device's own token is already forgotten.</summary>
        public event Action<bool, string> LogOutEverywhereFinished;

        /// <summary>The server answered a password change (ok, message).</summary>
        public event Action<bool, string> PasswordChangeFinished;

        /// <summary>The server sent this client to another server (the client already checked the address against its redirect policy). Whoever moves the connection subscribes (the cluster glue).</summary>
        public event Action<RedirectMessage> RedirectRequested;

        /// <summary>This client's staff role on its server (the server tells it after the login; None for players). The staff console (F8) is shown only when it is not None.</summary>
        public StaffRole ClientStaffRole { get; private set; }

        /// <summary>The server answered a staff command (the reply's lines, joined by new lines).</summary>
        public event Action<string> StaffReplyReceived;

        /// <summary>The player asked to leave the world and the server makes them wait because they are in a fight (true until they leave or the leave is called off). A menu can show it.</summary>
        public bool LeaveWaiting { get; private set; }

        /// <summary>True from <see cref="RequestLeave"/> until the player is at the character list again or the leave is called off.</summary>
        public bool Leaving => LeaveWaiting || (leaveAsked && Time.unscaledTime - leaveAskedAt < LeaveAnswerSeconds);

        /// <summary>
        /// How long a leave request waits for the server's answer (the list, or "wait: you are in a fight") before it may be sent again. The answer comes within a round trip; the only request the
        /// server leaves without one is a second request less than a second after the first (it says "please wait"), and that must not lock the menu.
        /// </summary>
        private const float LeaveAnswerSeconds = 5f;

        /// <summary>The server's word on a leave during a fight: the player waits (true, with what they are told) or the leave was called off (false).</summary>
        public event Action<bool, string> LeaveWaitChanged;

        /// <summary>What the server said when it disconnected this client on purpose (a kick, a restart), shown by the start screen; empty otherwise. Read it with <see cref="TakeServerNotice"/>.</summary>
        public static string LastServerNotice { get; private set; } = "";

        /// <summary>Returns <see cref="LastServerNotice"/> and forgets it.</summary>
        public static string TakeServerNotice()
        {
            string notice = LastServerNotice;
            LastServerNotice = "";
            return notice;
        }

        // ------------------------------------------------------------------ server state
        private enum Stage { Joined, LoggedIn, Ready, InWorld }

        private sealed class ConnState
        {
            public long Key;
            public int ClientId;
            public NetworkConnection Conn;
            public Stage Stage;
            public bool Opened;
            public bool HelloSent;
            public string AccountId = "";
            public string AccountName = "";
            public LiveCharacter Session;
            public CharacterRecord Record;
            public PlayerPersistence Player;
            /// <summary>Where the character stood at the last activity sample, and since when it has not moved (server time, seconds): the AFK clock, used only when the server is full.</summary>
            public Vector3 LastPosition;
            public float LastMovedAt;
            /// <summary>The player asked to leave the world during a fight and is waiting (<see cref="CombatLogRule"/>): since when (server game time), and when its own hit last landed (minus infinity: not since the request).</summary>
            public bool LeaveWaiting;
            public double LeaveAskedAt;
            public double AttackedAt = double.NegativeInfinity;
        }

        /// <summary>A character whose connection dropped during a fight: it stays in the world, owned by nobody, until the fight is over for it (<see cref="CombatLogRule"/>).</summary>
        private sealed class Lingering
        {
            public NetworkObject Body;
            public PlayerPersistence Player;
            /// <summary>When its player asked to leave or its connection dropped (server game time): the longest stay counts from then.</summary>
            public double Since;
            public string Name = "";
        }

        /// <summary>
        /// A character in the world that has not moved for this long is "away from keyboard": when the server is FULL and somebody wants in, the longest-idle such character is disconnected (its state is stored as for any
        /// disconnect) instead of the newcomer being refused for as long as the idle ones stay (a few accounts that enter and idle would otherwise hold the whole world for good). Nobody is removed while there is room.
        /// </summary>
        private const float AfkSeconds = 600f;
        private float nextActivitySample;

        private readonly Dictionary<int, ConnState> states = new Dictionary<int, ConnState>();
        private readonly Dictionary<long, ConnState> byKey = new Dictionary<long, ConnState>();
        // leaving during a fight: players who asked and wait, and bodies whose connection is gone
        private readonly List<ConnState> waitingLeaves = new List<ConnState>();
        private readonly List<Lingering> lingering = new List<Lingering>();
        private readonly List<ConnState> leaveScratch = new List<ConnState>();
        private long nextKey;
        private NetPlayerSpawner spawner;
        private bool serverHooked;
        private LocalAccountGateway gateway;

        private const int MaxIdText = AccountLimits.IdText;
        private const int MaxFrame = SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead + 64;

        // The only calls a client may make before it has logged in. The gateway's connection guard limits frames too; this is the same gate every server call passes.
        private static readonly RpcId HelloRpc = NetRpcGuard.Define("login.hello", burst: 2, perSecond: 0.5, strikeOnDeny: 1.0, requiresLogin: false);
        private static readonly RpcId SecureRpc = NetRpcGuard.Define("login.secure", burst: 30, perSecond: 10, strikeOnDeny: 0.25, requiresLogin: false, maxPayloadBytes: MaxFrame);
        // A staff command typed in the game: rare, one short line at a time, only from a connection that logged in.
        private static readonly RpcId StaffRpc = NetRpcGuard.Define("login.staff", burst: 4, perSecond: 1, strikeOnDeny: 0.5, requiresLogin: true, maxPayloadBytes: ServerCommandRunner.MaxLineChars);

        // the operator's commands on this server (the terminal, the editor window, staff in the game)
        private ServerConsole console;

        // ------------------------------------------------------------------ client side
        private AccountClient client;
        private bool worldVisible;
        private bool leaveAsked;
        private float leaveAskedAt;
        private bool devTried;
        // "Stay logged in on this device": the token store (null = this connection never remembers anyone), whether this client has already checked the server's identity against it and tried its ONE automatic resume
        private ResumeTokenStore tokenStore;
        private bool resumeChecked;
        private bool resuming;
        private bool deviceRemembered;
        private AccountPhase lastClientPhase = AccountPhase.Idle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            ClientUsesAccounts = false;
            LastServerNotice = "";
            selfTestDone = false;
            selfTestFailure = "";
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
                Debug.LogWarning($"[Net] Two NetLogin relays ('{Instance.name}', '{name}') - keep one, on the 'Network Login' object.", this);
            Instance = this;
            PersistenceHooks.LoginRelayPresent = () => Instance != null;
            PersistenceHooks.LoginRelayPlacementProblem = () => Instance != null ? Instance.PlacementProblem() : null;
        }

        /// <summary>
        /// What is wrong with where this relay sits, or null. It is the one NetworkObject a connection that has not logged in observes (the object's observer ignores the realm rule, so that a stranger can talk to it), so
        /// nothing else may share it: a game relay on the same object (the Network World of an older Bootstrap scene had them all together) would replicate its state - every party, every duel, every door's lock - to
        /// anybody holding a socket open.
        /// </summary>
        public string PlacementProblem()
        {
            var shared = new List<string>();
            foreach (NetworkBehaviour b in GetComponentsInChildren<NetworkBehaviour>(true))
                if (b != null && b != this && b.NetworkObject == NetworkObject) // children belong to this NetworkObject too, unless they have one of their own
                    shared.Add(b.GetType().Name);
            return shared.Count == 0 ? null : "the login relay shares its NetworkObject ('" + name + "') with " + string.Join(", ", shared) + ": a connection that has not logged in observes this object, so it would receive their state";
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
                PersistenceHooks.LoginRelayPresent = null;
                PersistenceHooks.LoginRelayPlacementProblem = null;
            }
            HookServer(false);
            CloseConsole();
            DropClient();
        }

        private void CloseConsole()
        {
            if (console != null)
                console.Close();
            console = null;
        }

        // ================================================================== lifecycle
        public override void OnStartServer()
        {
            base.OnStartServer();
            states.Clear();
            byKey.Clear();
            waitingLeaves.Clear();
            lingering.Clear();
            HookServer(true);
            console = ServerConsole.Start(this);
            string placement = PlacementProblem();
            if (placement != null)
                Debug.LogError("[Security] " + placement + ". Open the Bootstrap scene and run Tools > SimpleMovements > Network > Add Missing Relays To Network World (it gives the login relay an object of its own), then save the scene.", this);
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            HookServer(false);
            CloseConsole();
            states.Clear();
            byKey.Clear();
            waitingLeaves.Clear();
            lingering.Clear(); // the network library removes every object with the server; StoreEveryPlayer stored them first
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            DropClient();
            Phase = ClientPhase.Connecting;
            Message = "";
            Characters = new CharacterEntry[0];
            AccountName = "";
            ClientStaffRole = StaffRole.None;
            Info = default(LoginInfo);
            worldVisible = false;
            leaveAsked = false;
            LeaveWaiting = false;
            devTried = false;
            ClientUsesAccounts = false;
            ServerHello();
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            DropClient();
            Phase = ClientPhase.Connecting;
            ClientUsesAccounts = false;
            ClientStaffRole = StaffRole.None;
            leaveAsked = false;
            LeaveWaiting = false;
            Changed?.Invoke();
        }

        private void HookServer(bool on)
        {
            if (on == serverHooked)
                return;
            serverHooked = on;
            if (on)
            {
                if (NetSession.Instance != null)
                {
                    NetSession.Instance.ClientJoined += OnClientJoined;
                    NetSession.Instance.ClientLeft += OnClientLeft;
                }
                spawner = FindAnyObjectByType<NetPlayerSpawner>();
                if (spawner != null)
                {
                    spawner.SpawnGate = IsReadyToSpawn;
                    spawner.PlayerSpawned += OnPlayerSpawned;
                }
                PersistenceService.SessionLost += OnSessionLost;
                PersistenceHooks.TradeGuard = PlayerPersistence.GuardTrade;
                PersistenceHooks.TradeCompleted = PlayerPersistence.TradeDone;
                PersistenceHooks.ValueMoveGuard = PlayerPersistence.GuardValueMove;
                PersistenceHooks.ValueMoveCommit = PlayerPersistence.CommitValueMove;
                PersistenceHooks.ValueMoveSnapshot = PlayerPersistence.SnapshotForMove;
                PersistenceHooks.ValueMoveRestore = PlayerPersistence.RestoreMoveSnapshot;
                PersistenceHooks.ValueMoveRestoreVerified = PlayerPersistence.RestoreVerifiedSnapshot;
                PersistenceHooks.IsPersistent = go => go != null && go.GetComponentInParent<PlayerPersistence>() != null;
                PersistenceHooks.CharacterChanged = entity => { PlayerPersistence p = PlayerPersistence.Of(entity); if (p != null) p.MarkDirty(); }; // an injury, a rune: stored in a moment
                PersistenceHooks.ConnectionAuthenticated = IsAuthenticatedConnection;
                PersistenceService.BeforeStop += StoreEveryPlayer;
                CombatEvents.Damaged += OnAnyDamage;
                SyncGateway();
            }
            else
            {
                if (NetSession.Instance != null)
                {
                    NetSession.Instance.ClientJoined -= OnClientJoined;
                    NetSession.Instance.ClientLeft -= OnClientLeft;
                }
                if (spawner != null)
                {
                    spawner.SpawnGate = null;
                    spawner.PlayerSpawned -= OnPlayerSpawned;
                }
                spawner = null;
                PersistenceService.SessionLost -= OnSessionLost;
                PersistenceService.BeforeStop -= StoreEveryPlayer;
                CombatEvents.Damaged -= OnAnyDamage;
                PersistenceHooks.TradeGuard = null;
                PersistenceHooks.TradeCompleted = null;
                PersistenceHooks.ValueMoveGuard = null;
                PersistenceHooks.ValueMoveCommit = null;
                PersistenceHooks.ValueMoveSnapshot = null;
                PersistenceHooks.ValueMoveRestore = null;
                PersistenceHooks.ValueMoveRestoreVerified = null;
                PersistenceHooks.IsPersistent = null;
                PersistenceHooks.CharacterChanged = null;
                PersistenceHooks.ConnectionAuthenticated = null;
                if (gateway != null)
                {
                    gateway.SendToClient -= OnGatewaySend;
                    gateway.Event -= OnGatewayEvent;
                    gateway = null;
                }
            }
        }

        /// <summary>Follows the service's gateway (it is made when the server starts, possibly after this relay): subscribes to a new one and drops an old one.</summary>
        private bool SyncGateway()
        {
            LocalAccountGateway current = PersistenceService.Gateway;
            if (current == gateway)
                return gateway != null;
            if (gateway != null)
            {
                gateway.SendToClient -= OnGatewaySend;
                gateway.Event -= OnGatewayEvent;
            }
            gateway = current;
            if (gateway != null)
            {
                gateway.SendToClient += OnGatewaySend;
                gateway.Event += OnGatewayEvent;
                foreach (ConnState st in new List<ConnState>(states.Values))
                    OpenInGateway(st); // connections that were here before the gateway existed
            }
            return gateway != null;
        }

        /// <summary>The server is stopping: every player's final state is stored (while the players still exist) and their leases released.</summary>
        private static void StoreEveryPlayer()
        {
            foreach (PlayerPersistence p in new List<PlayerPersistence>(PlayerPersistence.All))
                if (p != null)
                    p.OnPlayerStopping();
        }

        private void Update()
        {
            if (IsServerInitialized && SyncGateway())
            {
                gateway.Pump(); // finished password checks, the handshake budget, deadlines of connections that never logged in
                if (Time.unscaledTime >= nextActivitySample)
                {
                    nextActivitySample = Time.unscaledTime + 1f;
                    SampleActivity();
                }
            }
            if (IsServerInitialized && (waitingLeaves.Count > 0 || lingering.Count > 0))
                TickLeaving(); // leaving during a fight: players waiting to leave, bodies whose connection is gone
            if (IsServerInitialized && console != null)
                console.Tick(); // lines typed in the server's terminal, and a restart that is counting down
            if (client != null)
                client.Tick(); // the ONE retry a few seconds after the server answered a hello with "busy"
        }

        // ================================================================== server: who a connection is
        private ConnState StateOf(NetworkConnection conn)
        {
            if (conn == null || !conn.IsValid)
                return null;
            if (!states.TryGetValue(conn.ClientId, out ConnState st))
            {
                st = new ConnState { Key = ++nextKey, ClientId = conn.ClientId, Conn = conn, Stage = Stage.Joined };
                states[conn.ClientId] = st;
                byKey[st.Key] = st;
            }
            st.Conn = conn;
            OpenInGateway(st);
            return st;
        }

        private void OpenInGateway(ConnState st)
        {
            if (st.Opened || gateway == null || st.Conn == null)
                return;
            st.Opened = true;
            gateway.OpenClient(st.Key, ConnectionAddress.Of(st.Conn), st.Conn.IsLocalClient);
        }

        private bool Usable(NetworkConnection conn, out ConnState st)
        {
            st = null;
            if (!IsServerInitialized || conn == null || !conn.IsActive)
                return false;
            SyncGateway();
            st = StateOf(conn);
            return st != null;
        }

        private void Violation(ConnState st, string reason, double weight)
        {
            if (gateway != null && st != null)
                gateway.Violation(st.Key, reason, weight);
        }

        private void OnClientJoined(NetworkConnection conn)
        {
            if (conn != null && conn.IsActive)
                StateOf(conn); // opens the connection in the gateway at once: its caps and deadlines apply from the first moment, not from the first message
        }

        // ================================================================== client -> server
        /// <summary>The first thing a client asks: does this server keep accounts, and is its database up. Public facts only; everything else is said inside the secure channel.</summary>
        [ServerRpc(RequireOwnership = false)]
        private void ServerHello(NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, HelloRpc))
                return;
            if (!Usable(conn, out ConnState st))
                return;
            if (st.HelloSent)
            {
                Violation(st, "repeated hello", 1.0);
                return;
            }
            st.HelloSent = true;
            bool uses = PersistenceHooks.ServerManaged;
            bool available = PersistenceService.IsActive && gateway != null;
            // What is wrong is for the operator's log, not for a stranger: a database error can name hosts and users.
            TargetHello(conn, uses, available, available ? "" : "The character database is not available.");
            if (!uses)
                TellStaffRole(st); // no accounts: only the host's own player can have a role (it counts as the server's console)
            if (uses && !available)
                Debug.LogWarning("[Persistence] A client asked to log in but the database is not available: " + (string.IsNullOrEmpty(PersistenceService.Problem) ? "(no reason given)" : PersistenceService.Problem));
        }

        /// <summary>A frame of the secure channel (a key query, a hello, or an encrypted request). Opaque to this relay: it is handed to the gateway unread.</summary>
        [ServerRpc(RequireOwnership = false)]
        private void ServerSecure(byte[] frame, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, SecureRpc, frame != null ? frame.Length : 0))
                return;
            if (!Usable(conn, out ConnState st) || gateway == null)
                return;
            if (frame == null || frame.Length == 0)
            {
                Violation(st, "bad frame size", 5.0);
                return;
            }
            // How long a frame may be depends on the connection's state (a key query or a hello, a login, a logged-in request): the gateway judges it on this raw array, before anything is copied or
            // authenticated, and an oversized frame is a strike of 5 and a kick. (The RPC gate above only bounds what the network library hands over at all: MaxFrame.)
            gateway.OnClientFrame(st.Key, frame);
        }

        // ================================================================== gateway -> relay
        private void OnGatewaySend(long key, byte[] bytes)
        {
            if (bytes != null && byKey.TryGetValue(key, out ConnState st) && st.Conn != null && st.Conn.IsActive)
                TargetSecure(st.Conn, bytes);
        }

        private void OnGatewayEvent(GatewayEvent e)
        {
            byKey.TryGetValue(e.ConnKey, out ConnState st);
            switch (e.Kind)
            {
                case GatewayEventKind.Authenticated:
                    if (st != null)
                    {
                        st.AccountId = e.AccountId;
                        st.AccountName = e.AccountName;
                        st.Stage = Stage.LoggedIn;
                        Debug.Log($"[Persistence] Client {st.ClientId} logged in as '{st.AccountName}'.");
                        TellStaffRole(st);
                    }
                    break;
                case GatewayEventKind.EnterWorld:
                    if (st != null)
                        HandleEnter(st, e.CharacterId);
                    break;
                case GatewayEventKind.LeaveWorld:
                    if (st != null)
                        AskToLeave(st);
                    break;
                case GatewayEventKind.Kick:
                    if (st != null && st.Conn != null && st.Conn.IsActive)
                    {
                        Debug.LogWarning($"[Security] Disconnecting client {st.ClientId}: {e.Reason}");
                        st.Conn.Disconnect(true);
                    }
                    break;
                case GatewayEventKind.Closed:
                    if (st != null)
                        st.Opened = false;
                    break;
            }
        }

        /// <summary>Once a second: remembers when each character in the world last MOVED (see <see cref="AfkSeconds"/>).</summary>
        private void SampleActivity()
        {
            float now = Time.unscaledTime;
            CombatEntity anyone = null;
            foreach (ConnState c in states.Values)
            {
                if (c.Stage != Stage.InWorld || c.Player == null)
                    continue;
                Vector3 p = c.Player.transform.position;
                if (c.LastMovedAt <= 0f || (p - c.LastPosition).sqrMagnitude > 0.01f)
                {
                    c.LastPosition = p;
                    c.LastMovedAt = now;
                }
                if (anyone == null)
                    anyone = c.Player.Entity;
            }
            // keeps the fight tracker watching every character (a summon's hits count for its player only from the moment it watches them): the rule for leaving during a fight asks it
            if (anyone != null && FightRule().Enabled)
                CombatActivity.SecondsSinceCombat(anyone);
        }

        /// <summary>The in-world connection that has not moved the longest and for at least <see cref="AfkSeconds"/> (never the host's own client, never <paramref name="except"/>); null when there is none.</summary>
        private ConnState LongestIdleInWorld(ConnState except)
        {
            float now = Time.unscaledTime;
            ConnState best = null;
            foreach (ConnState c in states.Values)
            {
                if (c == except || c.Stage != Stage.InWorld || c.Player == null || c.Conn == null || !c.Conn.IsActive || c.Conn.IsLocalClient || c.LastMovedAt <= 0f)
                    continue;
                if (now - c.LastMovedAt >= AfkSeconds && (best == null || c.LastMovedAt < best.LastMovedAt))
                    best = c;
            }
            return best;
        }

        /// <summary>Connections other than <paramref name="except"/> whose character is in the world (or being spawned).</summary>
        private int InWorldCount(ConnState except)
        {
            int n = 0;
            foreach (ConnState other in states.Values)
                if (other != except && (other.Stage == Stage.Ready || other.Stage == Stage.InWorld))
                    n++;
            return n;
        }

        private void HandleEnter(ConnState st, string characterId)
        {
            if (st.Stage != Stage.LoggedIn || !PersistenceService.IsActive)
            {
                gateway.ReportEnter(st.Key, false, "That cannot be done right now.");
                return;
            }
            if (string.IsNullOrEmpty(characterId) || characterId.Length > MaxIdText)
            {
                gateway.ReportEnter(st.Key, false, "That character does not exist.");
                return;
            }
            // The network library accepts a few more connections than the player cap (room for players who are still logging in): the number of characters IN THE WORLD is held to the cap here.
            NetBootstrap boot = NetBootstrap.Instance;
            if (boot != null && InWorldCount(st) >= Mathf.Max(1, boot.maxPlayers))
            {
                // full: a character that has been standing still for ten minutes makes room (it is disconnected and stored like any other disconnect); the newcomer is told to try again in a moment
                ConnState away = LongestIdleInWorld(st);
                if (away != null)
                {
                    Debug.LogWarning($"[Security] Disconnecting client {away.ClientId}: away from keyboard while the server is full.");
                    away.Conn.Disconnect(true);
                }
                gateway.ReportEnter(st.Key, false, "The server is full right now. Try again in a moment.");
                return;
            }
            SessionManager sessions = PersistenceService.Sessions;
            OpenResult r = sessions.Open(st.AccountId, characterId, RealmIds.City);
            if (r.Status == DbStatus.Held && r.HeldHere && EvictStaleHolder(characterId))
                r = sessions.Open(st.AccountId, characterId, RealmIds.City);
            if (!r.IsOk)
            {
                string why = r.Status == DbStatus.Held ? "That character is already in the world (in another window?). Try again in a moment."
                    : r.Status == DbStatus.InTransit ? "That character is moving between realms. Try again in a moment."
                    : r.Status == DbStatus.NotFound ? "That character does not exist."
                    : r.Status == DbStatus.Banned ? "This account is banned."
                    : (r.Status == DbStatus.Throttled || r.Status == DbStatus.Unavailable) ? "The server is busy right now. Try again in a moment."
                    : "The character could not be loaded.";
                if (r.Status != DbStatus.Held && r.Status != DbStatus.InTransit && r.Status != DbStatus.NotFound && r.Status != DbStatus.Banned
                    && r.Status != DbStatus.Throttled && r.Status != DbStatus.Unavailable)
                    Debug.LogWarning($"[Persistence] '{st.AccountName}' could not load a character: {r.Message}"); // the detail stays in the server's log
                gateway.ReportEnter(st.Key, false, why);
                return;
            }
            st.Session = r.Session;
            st.Record = r.Record;
            st.Stage = Stage.Ready;
            Debug.Log($"[Persistence] '{st.AccountName}' enters the world as '{r.Session.Name}'.");
            gateway.ReportEnter(st.Key, true, "");
            // With accounts the City is loaded for a connection only now (a stranger that never logs in never gets it); the player is spawned as soon as the client is in it.
            if (st.Conn != null && NetRealmScenes.Instance != null)
                NetRealmScenes.Instance.EnterCity(st.Conn);
            if (spawner != null && st.Conn != null)
                spawner.SpawnNowIfWaiting(st.Conn);
        }

        private void HandleLeave(ConnState st)
        {
            if (st.Stage == Stage.Ready && st.Player == null && st.Session != null)
            {
                // chose a character but was not spawned yet: let it go
                PersistenceService.Sessions.Close(st.Session, null);
                st.Session = null;
                st.Stage = Stage.LoggedIn;
                gateway.ReportWorldLeft(st.Key);
                return;
            }
            if (st.Stage == Stage.InWorld && st.Player != null)
            {
                NetworkObject nob = st.Player.GetComponent<NetworkObject>();
                st.Stage = Stage.LoggedIn;
                st.Player = null;
                st.Session = null;
                if (nob != null && NetSession.Instance != null)
                    NetSession.Instance.Manager.ServerManager.Despawn(nob.gameObject, DespawnType.Destroy); // NetPlayer.OnStopServer stores and releases the character
            }
            if (gateway != null)
                gateway.ReportWorldLeft(st.Key); // also brings the gateway's idea of the connection back in step when the relay's was different
        }

        // ================================================================== server: leaving during a fight (CombatLogRule)
        private static CombatLogRule FightRule()
        {
            PersistenceSettings s = PersistenceSettings.Instance;
            return s != null ? s.FightRule : CombatLogRule.Off;
        }

        /// <summary>When <paramref name="e"/> last hit or was hit (its summons' hits count for it), in server game time (the clock of the rule); minus infinity when never.</summary>
        private static double LastFight(CombatEntity e)
        {
            if (e == null)
                return double.NegativeInfinity;
            float since = CombatActivity.SecondsSinceCombat(e);
            return float.IsNaN(since) || float.IsInfinity(since) ? double.NegativeInfinity : (double)Time.time - since;
        }

        /// <summary>The player asked to go back to the character list: at once, or - during a fight - once the fight is over for it (it is told how long at most; landing a hit calls the leave off).</summary>
        private void AskToLeave(ConnState st)
        {
            if (st.LeaveWaiting)
                return; // asked again while waiting: the first request stands
            PlayerPersistence pp = st.Player;
            if (st.Stage == Stage.InWorld && pp != null && pp.CurrentPhase == PlayerPersistence.Phase.Active)
            {
                CombatLogRule rule = FightRule();
                double now = Time.time;
                if (rule.InFight(now, LastFight(pp.Entity)))
                {
                    st.LeaveWaiting = true;
                    st.LeaveAskedAt = now;
                    st.AttackedAt = double.NegativeInfinity;
                    waitingLeaves.Add(st);
                    if (st.Conn != null && st.Conn.IsActive)
                        TargetLeaveWaiting(st.Conn, true, rule.WaitText());
                    return;
                }
            }
            HandleLeave(st);
        }

        private void StopWaiting(ConnState st)
        {
            st.LeaveWaiting = false;
            st.AttackedAt = double.NegativeInfinity;
            waitingLeaves.Remove(st);
        }

        /// <summary>A hit landed: a player waiting to leave whose OWN direct hit it was has changed their mind. Damage over time and reflected damage are not a new attack, and neither are a summon's hits.</summary>
        private void OnAnyDamage(DamageInfo info)
        {
            if (waitingLeaves.Count == 0 || info.source == null || info.source == info.target || info.isPeriodic || info.isReflected || info.sourceInferred)
                return;
            for (int i = 0; i < waitingLeaves.Count; i++)
            {
                ConnState st = waitingLeaves[i];
                if (st.Player != null && st.Player.Entity == info.source)
                    st.AttackedAt = Time.time;
            }
        }

        /// <summary>Every frame while somebody waits to leave or a body stays: who leaves now, whose leave is called off, which bodies go.</summary>
        private void TickLeaving()
        {
            CombatLogRule rule = FightRule();
            double now = Time.time;
            if (waitingLeaves.Count > 0)
            {
                leaveScratch.Clear();
                leaveScratch.AddRange(waitingLeaves);
                foreach (ConnState st in leaveScratch)
                {
                    PlayerPersistence pp = st.Player;
                    LeaveDecision decision = st.Stage != Stage.InWorld || pp == null || pp.CurrentPhase != PlayerPersistence.Phase.Active
                        ? LeaveDecision.Leave // the character is no longer played (lost, failed, gone): nothing to wait for
                        : rule.Decide(now, st.LeaveAskedAt, LastFight(pp.Entity), st.AttackedAt);
                    if (decision == LeaveDecision.Wait)
                        continue;
                    StopWaiting(st);
                    if (decision == LeaveDecision.Leave)
                        HandleLeave(st);
                    else if (st.Conn != null && st.Conn.IsActive)
                        TargetLeaveWaiting(st.Conn, false, CombatLogRule.CalledOffText);
                }
                leaveScratch.Clear();
            }
            for (int i = lingering.Count - 1; i >= 0; i--)
            {
                Lingering l = lingering[i];
                if (l.Body == null || !l.Body.IsSpawned)
                {
                    lingering.RemoveAt(i); // removed some other way (the server stopping, a relog that took the character back): its despawn stored it
                    continue;
                }
                bool played = l.Player != null && l.Player.CurrentPhase == PlayerPersistence.Phase.Active;
                if (played && !rule.LingerOver(now, l.Since, LastFight(l.Player.Entity)))
                    continue;
                lingering.RemoveAt(i);
                EndLinger(l);
            }
        }

        /// <summary>
        /// A connection dropped while its character was in a fight: the character stays in the world, owned by nobody, until the fight is over for it (<see cref="CombatLogRule"/>), then it is stored
        /// and removed like any other. This runs BEFORE the network library removes the connection's objects (it raises "client left" first, then despawns what the connection still owns), so taking
        /// the ownership away here is what keeps the body. Should a version of the library remove it anyway, nothing is lost: its despawn stores the character as for any disconnect.
        /// </summary>
        private void StayIfFighting(ConnState st, NetworkConnection conn)
        {
            PlayerPersistence pp = st.Player;
            if (!IsServerInitialized || conn.IsLocalClient || pp == null || pp.CurrentPhase != PlayerPersistence.Phase.Active)
                return; // (the host's own player leaves only when the server stops)
            CombatLogRule rule = FightRule();
            double now = Time.time;
            double since = st.LeaveWaiting ? Math.Min(st.LeaveAskedAt, now) : now; // a player who asked to leave and then pulled the plug: the wait still counts from the request
            if (rule.LingerOver(now, since, LastFight(pp.Entity)))
                return; // not in a fight: it goes with its connection, as always
            NetworkObject body = pp.GetComponent<NetworkObject>();
            if (body == null || !body.IsSpawned || body.Owner == null || body.Owner.ClientId != conn.ClientId)
                return;
            try
            {
                foreach (NetworkObject part in body.GetComponentsInChildren<NetworkObject>(true))
                    if (part != body && part.Owner != null && part.Owner.ClientId == conn.ClientId)
                        part.RemoveOwnership();
                body.RemoveOwnership();
            }
            catch (Exception e)
            {
                Debug.LogException(e); // then the body goes with its connection: stored as for any disconnect
                return;
            }
            string name = st.Session != null ? st.Session.Name ?? "" : "";
            lingering.Add(new Lingering { Body = body, Player = pp, Since = since, Name = name });
            Debug.Log($"[Persistence] '{name}' dropped during a fight: the character stays in the world until the fight is over for it ({rule.MaxSeconds:0} s at most).");
        }

        /// <summary>Removes a body that stayed after its connection dropped: its despawn stores and releases the character (NetPlayer.OnStopServer), as for any player who leaves.</summary>
        private static void EndLinger(Lingering l)
        {
            Debug.Log($"[Persistence] '{l.Name}' leaves the world (its connection had dropped during a fight).");
            if (l.Body != null && l.Body.IsSpawned && NetSession.Instance != null)
                NetSession.Instance.Manager.ServerManager.Despawn(l.Body.gameObject, DespawnType.Destroy);
            if (l.Player != null && l.Player.CurrentPhase != PlayerPersistence.Phase.Closed)
                l.Player.ForceClose(); // stored and released even if the despawn did not reach it
        }

        // ================================================================== server: spawning
        /// <summary>Has this connection logged in (stage LoggedIn or later)? Until it has, it sees no scene and no object but this relay.</summary>
        private bool IsAuthenticatedConnection(int clientId)
        {
            return states.TryGetValue(clientId, out ConnState st) && st.Stage != Stage.Joined;
        }

        /// <summary>True for the network object of this relay: the only thing a connection that has not logged in may observe.</summary>
        public bool IsRelayObject(NetworkObject nob)
        {
            return nob != null && nob == NetworkObject;
        }

        private bool IsReadyToSpawn(NetworkConnection conn)
        {
            return conn != null && states.TryGetValue(conn.ClientId, out ConnState st) && st.Stage == Stage.Ready && st.Session != null;
        }

        private void OnPlayerSpawned(NetworkConnection conn, NetworkObject nob)
        {
            if (conn == null || nob == null || !states.TryGetValue(conn.ClientId, out ConnState st) || st.Session == null)
                return;
            PlayerPersistence pp = nob.gameObject.GetComponent<PlayerPersistence>();
            if (pp == null)
                pp = nob.gameObject.AddComponent<PlayerPersistence>();
            st.Player = pp;
            st.Stage = Stage.InWorld;
            pp.Begin(st.Session, st.Record, conn);
        }

        /// <summary>A connection that left: its character is stored and released (the player object does that itself when it despawns).</summary>
        private void OnClientLeft(NetworkConnection conn)
        {
            if (conn == null || !states.TryGetValue(conn.ClientId, out ConnState st))
                return;
            states.Remove(conn.ClientId);
            byKey.Remove(st.Key);
            waitingLeaves.Remove(st);
            if (gateway != null && st.Opened)
                gateway.CloseClient(st.Key);
            if (st.Stage == Stage.Ready && st.Player == null && st.Session != null && PersistenceService.Sessions != null)
                PersistenceService.Sessions.Close(st.Session, null); // chosen but never spawned: nothing to store, only the lease to give back
            else if (st.Stage == Stage.InWorld && st.Player != null)
                StayIfFighting(st, conn); // in a fight: the character stays in the world for a while (else it goes with the connection, as always)
        }

        /// <summary>The database says this server no longer holds a character: its player is stopped and sent away.</summary>
        private void OnSessionLost(LiveCharacter session)
        {
            PlayerPersistence pp = session != null ? session.Tag as PlayerPersistence : null;
            if (pp != null)
                pp.OnSessionLost(session.LostReason);
        }

        /// <summary>
        /// A character that this server still holds for a connection that is gone (or never spawned): let it go so its owner can come back.
        /// False when its connection is alive (then it really is in the world).
        /// </summary>
        private bool EvictStaleHolder(string characterId)
        {
            LiveCharacter held = PersistenceService.Sessions.Find(characterId);
            if (held == null)
                return false;
            foreach (KeyValuePair<int, ConnState> kv in states)
            {
                ConnState other = kv.Value;
                if (other.Session == held && other.Conn != null && other.Conn.IsActive)
                    return false;
            }
            PlayerPersistence pp = held.Tag as PlayerPersistence;
            Lingering staying = pp != null ? lingering.Find(l => l.Player == pp) : null;
            if (staying != null)
            {
                // its player came back while the body still stood after a drop during a fight: the body goes now (stored and released by its despawn) and the player enters again, where it stood
                lingering.Remove(staying);
                EndLinger(staying);
            }
            else if (pp != null)
                pp.ForceClose();
            else
                PersistenceService.Sessions.Close(held, null);
            return PersistenceService.Sessions.Find(characterId) == null;
        }

        // ================================================================== server: the operator's commands (ServerConsole)
        /// <summary>Every connection as the operator sees it (for "players" and "kick").</summary>
        internal void CollectOnline(List<OnlinePlayer> into)
        {
            float now = Time.unscaledTime;
            foreach (ConnState c in states.Values)
            {
                if (c.Conn == null || !c.Conn.IsActive)
                    continue;
                bool inWorld = c.Stage == Stage.InWorld && c.Player != null;
                into.Add(new OnlinePlayer
                {
                    ClientId = c.ClientId,
                    Account = c.AccountName ?? "",
                    Character = c.Session != null ? c.Session.Name ?? "" : "",
                    InWorld = inWorld,
                    IdleSeconds = inWorld && c.LastMovedAt > 0f ? Mathf.Max(0f, now - c.LastMovedAt) : 0d,
                });
            }
            into.Sort((a, b) => a.ClientId.CompareTo(b.ClientId));
        }

        /// <summary>Disconnects a connection on the operator's word: it is told why, and its character is stored as at any disconnect. False when it is gone already.</summary>
        internal bool KickClient(int clientId, string reason)
        {
            if (!states.TryGetValue(clientId, out ConnState st) || st.Conn == null || !st.Conn.IsActive)
                return false;
            string text = ServerCommandRunner.CleanText(string.IsNullOrEmpty(reason) ? "Disconnected by the server." : reason, ServerCommandRunner.MaxReasonChars);
            Debug.LogWarning($"[Operator] Disconnecting client {clientId}: {text}");
            TargetNotice(st.Conn, text);
            st.Conn.Disconnect(false); // at the end of this tick, so the notice goes out first
            return true;
        }

        /// <summary>A connection that has a staff role (or is the host's own player) is told so, and its game shows the staff console. A player is told nothing.</summary>
        private void TellStaffRole(ConnState st)
        {
            if (console == null || st == null || st.Conn == null || !st.Conn.IsActive)
                return;
            StaffRole role = console.RoleFor(st.AccountName, st.Conn.IsLocalClient);
            if (role != StaffRole.None)
                TargetStaffRole(st.Conn, (int)role);
        }

        /// <summary>
        /// A staff command typed in the game. What the connection may do comes from the server's own staff lists and the account it logged in with (never from the client), and over the network the
        /// command is taken only as <see cref="StaffCommandPolicy"/> allows. A player with no role is told "Unknown command."
        /// </summary>
        [ServerRpc(RequireOwnership = false)]
        private void ServerStaffCommand(string line, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, StaffRpc, line != null ? line.Length : 0))
                return;
            if (!Usable(conn, out ConnState st) || console == null)
                return;
            bool hostsOwnClient = conn.IsLocalClient;
            if (!hostsOwnClient && PersistenceHooks.ServerManaged && st.Stage == Stage.Joined)
                return; // not logged in
            List<string> reply = console.RunStaff(st.AccountName, hostsOwnClient, line);
            TargetStaffReply(conn, StaffCommandPolicy.JoinReply(reply));
        }

        // ================================================================== server -> client
        [TargetRpc]
        private void TargetHello(NetworkConnection conn, bool usesAccounts, bool available, string message)
        {
            ClientUsesAccounts = usesAccounts;
            Message = available ? "" : message ?? "";
            Info = new LoginInfo { usesAccounts = usesAccounts, available = available, message = message ?? "", serverName = "" };
            if (!usesAccounts)
            {
                Phase = ClientPhase.InWorld; // the old flow: nothing to log in to
                Changed?.Invoke();
                return;
            }
            if (!available)
            {
                Phase = ClientPhase.Unavailable;
                Changed?.Invoke();
                if (NetAuthority.HasLocalPlayer && !Application.isBatchMode)
                    ServerLoginScreen.Show(this);
                return;
            }
            Phase = ClientPhase.Connecting;
            Changed?.Invoke();
            if (NetAuthority.HasLocalPlayer && !Application.isBatchMode)
                ServerLoginScreen.Show(this);
            StartSecureChannel();
        }

        [TargetRpc]
        private void TargetSecure(NetworkConnection conn, byte[] frame)
        {
            if (client != null)
                client.OnFrame(frame);
        }

        [TargetRpc]
        private void TargetStaffRole(NetworkConnection conn, int role)
        {
            ClientStaffRole = role >= (int)StaffRole.Admin ? StaffRole.Admin : role == (int)StaffRole.Moderator ? StaffRole.Moderator : StaffRole.None;
            if (ClientStaffRole == StaffRole.None || !NetAuthority.HasLocalPlayer || Application.isBatchMode)
                return;
            StaffConsoleScreen.Show(this);
            HubWorld.HubWorldMessages.DeliverLocal(null, "Staff console: press " + StaffConsoleScreen.ToggleKey + ".", HubWorld.HubMessageKind.Info);
        }

        [TargetRpc]
        private void TargetStaffReply(NetworkConnection conn, string text)
        {
            try
            {
                StaffReplyReceived?.Invoke(text ?? "");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        /// <summary>The server's last word before it disconnects this client on purpose (a kick): kept for the start screen.</summary>
        /// <summary>The server's word on a leave asked during a fight: the player waits (and is told how long at most), or the leave was called off because they attacked.</summary>
        [TargetRpc]
        private void TargetLeaveWaiting(NetworkConnection conn, bool waiting, string text)
        {
            LeaveWaiting = waiting;
            if (!waiting)
                leaveAsked = false;
            string clean = ServerCommandRunner.CleanText(text, ServerCommandRunner.MaxReasonChars);
            if (clean.Length > 0 && NetAuthority.HasLocalPlayer && !Application.isBatchMode)
                HubWorld.HubWorldMessages.DeliverLocal(null, clean, waiting ? HubWorld.HubMessageKind.Warning : HubWorld.HubMessageKind.Info);
            Changed?.Invoke();
            LeaveWaitChanged?.Invoke(waiting, clean);
        }

        [TargetRpc]
        private void TargetNotice(NetworkConnection conn, string text)
        {
            LastServerNotice = ServerCommandRunner.CleanText(text, ServerCommandRunner.MaxReasonChars);
        }

        /// <summary>Sends a staff command to the server (the staff console calls it). The server decides what this account may do; the answer arrives as <see cref="StaffReplyReceived"/>.</summary>
        public void SendStaffCommand(string line)
        {
            if (!IsClientInitialized || string.IsNullOrWhiteSpace(line))
                return;
            if (line.Length > ServerCommandRunner.MaxLineChars)
                line = line.Substring(0, ServerCommandRunner.MaxLineChars);
            ServerStaffCommand(line);
        }

        // ================================================================== client: the secure channel
        // the client checks once per run that this build's cryptography is right before it sends anything to log in
        private static bool selfTestDone;
        private static string selfTestFailure = "";

        private static bool CryptoWorks(out string failure)
        {
            if (!selfTestDone)
            {
                selfTestDone = true;
                SelfTestResult result = SelfTest.Run(false);
                selfTestFailure = result.Ok ? "" : string.Join("; ", result.Failures);
                if (!result.Ok)
                    Debug.LogError("[Security] " + result.Summary());
            }
            failure = selfTestFailure;
            return selfTestFailure.Length == 0;
        }

        private void StartSecureChannel()
        {
            DropClient();
            if (!CryptoWorks(out string cryptoFailure))
            {
                FailClient("This build cannot log in securely, so it will not try (" + cryptoFailure + ").");
                return;
            }
            SecuritySettings security = SecuritySettings.Active;
            string host = NetBootstrap.Instance != null ? NetBootstrap.Instance.ServerAddress : "";
            int port = NetBootstrap.Instance != null ? NetBootstrap.Instance.ServerPort : 0;
            ServerTrust trust;
            string trustId;
            LocalAccountGateway local = IsServerInitialized ? PersistenceService.Gateway : null;
            try
            {
                if (local != null)
                {
                    // This process IS the server (a host): its own key is certain, no pin or first-use trust is needed to talk to yourself.
                    trust = new ServerTrust(new[] { KeyText.Public(local.ServerPublicKey) }, false, null);
                    trustId = "local";
                    host = "127.0.0.1";
                }
                else
                {
                    trust = security.BuildTrust();
                    trustId = security.pinnedServerKeys.Count > 0 ? "game" : "tofu@" + host + ":" + port;
                }
            }
            catch (FormatException e)
            {
                FailClient("This game's server key setting is not valid: " + e.Message);
                return;
            }
            client = new AccountClient(trustId, trust, null, host);
            security.BuildRedirectPolicy(client.RedirectPolicy);
            client.Send = frame => ServerSecure(frame);
            client.Build = Application.version; // sent only to a server that checks the build (see ClientBuildGate)
            client.Changed += OnClientChanged;
            client.KeyLearned += OnKeyLearned;
            client.RedirectReceived += OnRedirectReceived;
            client.PasswordChanged += OnPasswordChanged;
            client.LoggedOutEverywhere += OnLoggedOutEverywhere;
            // "Stay logged in" only for a server whose key THIS GAME pins: a first-use or unpinned server is never offered a stored token (and never given one), a host's own client talks to itself, a headless client has nobody to ask.
            if (local == null && trust.HasPinnedKeys && !Application.isBatchMode)
            {
                tokenStore = ResumeTokenStore.Shared;
                client.TokenStore = tokenStore;
            }
            client.Start();
        }

        private void FailClient(string reason)
        {
            Phase = ClientPhase.Unavailable;
            Message = reason;
            Changed?.Invoke();
        }

        private void DropClient()
        {
            if (client == null)
                return;
            client.Changed -= OnClientChanged;
            client.KeyLearned -= OnKeyLearned;
            client.RedirectReceived -= OnRedirectReceived;
            client.PasswordChanged -= OnPasswordChanged;
            client.LoggedOutEverywhere -= OnLoggedOutEverywhere;
            client.TokenStore = null;
            client.Send = null;
            client = null;
            tokenStore = null;
            resumeChecked = false;
            resuming = false;
            deviceRemembered = false;
            lastClientPhase = AccountPhase.Idle;
        }

        private void OnKeyLearned(string fingerprint)
        {
            ServerKeyLearned?.Invoke(fingerprint);
        }

        private void OnRedirectReceived(RedirectMessage message)
        {
            if (RedirectRequested == null)
            {
                client?.Fail("The server asked this game to continue on another server, and this game cannot.");
                return;
            }
            RedirectRequested(message);
        }

        private void OnPasswordChanged(SimpleResultMessage result)
        {
            PasswordChangeFinished?.Invoke(result.Ok, result.Message);
        }

        /// <summary>Copies what the account client knows into the state the login screen reads.</summary>
        private void OnClientChanged()
        {
            if (client == null)
                return;
            ServerInfoMessage si = client.Info;
            if (si != null)
                Info = new LoginInfo
                {
                    usesAccounts = true,
                    available = true,
                    message = "",
                    allowRegistration = si.AllowRegistration,
                    inviteRequired = si.InviteRequired,
                    devLogin = si.DevLogin,
                    autoEnter = si.AutoEnter,
                    serverName = si.ServerName ?? "",
                };
            AccountName = client.AccountName ?? "";
            CharacterListEntry[] list = client.Characters;
            var entries = new CharacterEntry[list.Length];
            for (int i = 0; i < list.Length; i++)
                entries[i] = new CharacterEntry { id = list[i].Id, name = list[i].Name, card = list[i].Card, lastPlayedMs = list[i].LastPlayedMs, online = list[i].Online };
            Characters = entries;
            Message = client.Message ?? "";
            switch (client.Phase)
            {
                case AccountPhase.Idle:
                case AccountPhase.QueryingKey:
                case AccountPhase.Handshaking:
                    Phase = ClientPhase.Connecting;
                    break;
                case AccountPhase.Secure:
                    Phase = si == null ? ClientPhase.Connecting : ClientPhase.NeedLogin;
                    break;
                case AccountPhase.LoggedIn:
                    worldVisible = false;
                    Phase = ClientPhase.LoggedIn;
                    break;
                case AccountPhase.Entering:
                case AccountPhase.Redirecting:
                    Phase = ClientPhase.Entering;
                    break;
                case AccountPhase.InWorld:
                    Phase = worldVisible ? ClientPhase.InWorld : ClientPhase.Entering;
                    break;
                default: // Closed, Failed
                    Phase = ClientPhase.Unavailable;
                    if (string.IsNullOrEmpty(Message))
                        Message = client.FailureReason ?? "The connection to the account service ended.";
                    break;
            }
            if (resuming && !client.Busy && !client.ResumeWaiting)
                resuming = false; // the answer to the automatic resume came (a login, or "please sign in again"); a WAIT keeps "signing you in" up: the client tries again by itself after the time the server named
            if (client.Phase != lastClientPhase)
            {
                bool backFromWorld = lastClientPhase == AccountPhase.InWorld && client.Phase == AccountPhase.LoggedIn; // the server sends the list after a leave only
                lastClientPhase = client.Phase;
                if (lastClientPhase == AccountPhase.Secure || lastClientPhase == AccountPhase.LoggedIn)
                    RefreshRemembered(); // a token saved by the login that just finished, or forgotten by a refused resume
                if (lastClientPhase != AccountPhase.InWorld)
                {
                    leaveAsked = false;
                    LeaveWaiting = false;
                }
                if (backFromWorld && NetAuthority.HasLocalPlayer && !Application.isBatchMode)
                    ServerLoginScreen.Show(this).BackFromWorld(); // the character list again (the screen closed itself when the player appeared)
            }
            Changed?.Invoke();
            // the quick local run: the host's own client logs in by itself
            if (!devTried && client != null && client.Phase == AccountPhase.Secure && si != null && si.DevLogin)
            {
                devTried = true;
                client.DevLogin();
            }
            else if (!resumeChecked && client != null && client.Phase == AccountPhase.Secure && si != null && !si.DevLogin && client.FeaturesKnown)
                TryResumeOnce(); // (only once the server's feature announcement arrived, or did not: a stored token is never thrown away because the announcement was still on its way)
        }

        /// <summary>
        /// A freshly verified connection to a server whose key this game pins: (1) tokens exist only for the key the server proves NOW (a server whose key changed loses its token: nobody is offered a token of another identity);
        /// (2) a server that no longer issues tokens loses this device's token too; (3) otherwise ONE automatic resume is sent before the login form is shown. A refused resume only shows the form: it is never retried by itself.
        /// </summary>
        private void TryResumeOnce()
        {
            resumeChecked = true;
            if (tokenStore == null || client == null)
                return;
            string fingerprint = client.ServerFingerprint;
            if (string.IsNullOrEmpty(fingerprint))
                return;
            try
            {
                tokenStore.RetainOnly(new[] { fingerprint });
                if (!client.ResumeSupported)
                {
                    tokenStore.Clear(fingerprint);
                    RefreshRemembered();
                    return;
                }
                resuming = true; // set BEFORE the request leaves: the screen must not flash the login form while the answer is on its way
                if (!client.TryAutoResume())
                    resuming = false;
            }
            catch (Exception)
            {
                resuming = false; // a store that fails only means the player types the password
            }
        }

        private void RefreshRemembered()
        {
            bool had = deviceRemembered;
            string fingerprint = client != null ? client.ServerFingerprint : "";
            try
            {
                deviceRemembered = tokenStore != null && !string.IsNullOrEmpty(fingerprint) && tokenStore.Has(fingerprint);
            }
            catch (Exception)
            {
                deviceRemembered = false;
            }
            if (had != deviceRemembered)
                Changed?.Invoke();
        }

        private void OnLoggedOutEverywhere(SimpleResultMessage result)
        {
            RefreshRemembered();
            LogOutEverywhereFinished?.Invoke(result.Ok, result.Message);
        }

        // ================================================================== client API (the login screen calls these)
        /// <param name="remember">"Stay logged in on this device": asks the server for a resume token (only honoured when <see cref="CanRemember"/>; the token is stored under the server's verified key only after the login succeeded).</param>
        public void RequestLogin(string account, string password, bool remember = false)
        {
            if (!IsClientInitialized || client == null || Phase != ClientPhase.NeedLogin || resuming)
                return;
            client.Login(account ?? "", password ?? "", remember && CanRemember);
        }

        public void RequestRegister(string account, string password, string inviteCode = "", bool remember = false)
        {
            if (!IsClientInitialized || client == null || Phase != ClientPhase.NeedLogin || resuming)
                return;
            client.Register(account ?? "", password ?? "", inviteCode ?? "", remember && CanRemember);
        }

        /// <summary>
        /// "Forget this device" (and log out): the server is told to revoke this device's token, the token is deleted here, the session ends. The caller then leaves the server (the connection is no longer logged in).
        /// False when there is no logged-in session to end.
        /// </summary>
        public bool RequestSignOut(bool forgetDevice = true)
        {
            if (!IsClientInitialized || client == null || Phase != ClientPhase.LoggedIn)
                return false;
            client.Logout(forgetDevice);
            RefreshRemembered();
            return true;
        }

        /// <summary>
        /// "Log out everywhere": the account's CURRENT password is sent (inside the secure channel) and the server ends every session and token of the account except this session. The answer arrives as
        /// <see cref="LogOutEverywhereFinished"/>. False when the server does not offer it or a request is pending.
        /// </summary>
        public bool RequestLogOutEverywhere(string password)
        {
            return IsClientInitialized && client != null && (Phase == ClientPhase.LoggedIn || Phase == ClientPhase.InWorld) && client.LogOutEverywhere(password ?? "");
        }

        public void RequestDevLogin()
        {
            if (!IsClientInitialized || client == null || Phase != ClientPhase.NeedLogin)
                return;
            client.DevLogin();
        }

        /// <summary>Asks the server for the character list again (it is sent after every change by itself).</summary>
        public void RequestCharacters()
        {
            if (IsClientInitialized && client != null && Phase == ClientPhase.LoggedIn)
                client.RefreshCharacters();
        }

        /// <summary>Makes a character. The server checks every rule again (race, class, points, name): what is sent is a request.</summary>
        public void RequestCreate(CharacterSave character)
        {
            if (!IsClientInitialized || client == null || Phase != ClientPhase.LoggedIn || character == null)
                return;
            client.CreateCharacter(character.characterName ?? "", character.Encode());
        }

        public void RequestDelete(string characterId)
        {
            if (IsClientInitialized && client != null && Phase == ClientPhase.LoggedIn && !string.IsNullOrEmpty(characterId))
                client.DeleteCharacter(characterId);
        }

        public void RequestEnter(string characterId)
        {
            if (!IsClientInitialized || client == null || Phase != ClientPhase.LoggedIn || string.IsNullOrEmpty(characterId))
                return;
            client.EnterWorld(characterId);
        }

        /// <summary>Changes this account's password (the old one is checked by the server; both travel only inside the secure channel). The result arrives as <see cref="PasswordChangeFinished"/>.</summary>
        public bool RequestChangePassword(string oldPassword, string newPassword)
        {
            return IsClientInitialized && client != null && client.ChangePassword(oldPassword ?? "", newPassword ?? "");
        }

        /// <summary>
        /// Leaves the world and goes back to the character list (the player is stored and removed; the list is shown when the server answers). During a fight the server makes the player wait until
        /// the fight is over for them, at most a set time (<see cref="LeaveWaiting"/>, <see cref="LeaveWaitChanged"/>); landing a hit meanwhile calls the leave off.
        /// </summary>
        public void RequestLeave()
        {
            if (!IsClientInitialized || client == null || Leaving)
                return;
            if (client.LeaveWorld())
            {
                leaveAsked = true;
                leaveAskedAt = Time.unscaledTime;
                Changed?.Invoke();
            }
        }

        /// <summary>The login screen saw this machine's player appear: the game starts.</summary>
        public void NotifyInWorld()
        {
            worldVisible = true;
            if (Phase != ClientPhase.InWorld)
            {
                Phase = ClientPhase.InWorld;
                Changed?.Invoke();
            }
        }
    }
}
#endif
