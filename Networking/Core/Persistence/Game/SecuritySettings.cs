using System.Collections.Generic;
using GameNet.Accounts;
using GameNet.Security;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// What a game trusts and how it defends itself: which server keys a client believes, how strict a server is with strangers. Put the asset at
    /// <c>Resources/SimpleMovements/Settings/SecuritySettings</c> (Tools ▸ SimpleMovements ▸ Network ▸ Security ▸ Create Security Settings).
    /// <para><b>Nothing here is a secret.</b> The asset is built into the game and read by anybody who has it: it holds PUBLIC keys only. A server's private key
    /// lives in the environment (<c>SM_SERVER_KEY</c>) or a protected file, never here; <c>Check Setup</c> and the build refuse an asset that contains one.</para>
    /// <para>Without the asset the defaults below apply (strict in a build, relaxed in the editor and in development builds so a quick local run needs no setup).</para>
    /// </summary>
    [CreateAssetMenu(fileName = AssetName, menuName = "SimpleMovements/Networking/Security Settings", order = 12)]
    public class SecuritySettings : ScriptableObject
    {
        public const string AssetName = "SecuritySettings";

        [Header("Who a CLIENT trusts")]
        [Tooltip("The PUBLIC keys of your server (smpub1:...). A client connects only to a server that proves it holds one of them (several: a key being replaced). Get yours from Security ▸ Generate Server Identity. Never a private key (smprv1:...).")]
        public List<string> pinnedServerKeys = new List<string>();

        [Tooltip("When no key is pinned, remember the first key a server shows and refuse a different one later ('trust on first use'). Convenient for development and a LAN, weaker than pinning because the very first connection could be intercepted. Leave it OFF in a game you ship.")]
        public bool allowTrustOnFirstUse;

        [Tooltip("Where a server may send this client when it moves between servers: host names the client will accept (besides the one it is connected to).")]
        public List<string> redirectAllowedHosts = new List<string>();

        [Tooltip("Domain suffixes the client will accept for a redirect, such as .mygame.example")]
        public List<string> redirectAllowedSuffixes = new List<string>();

        [Tooltip("Accept redirects to private addresses (127.x, 10.x, 192.168.x...). For a LAN or development only: a public game must leave it off.")]
        public bool redirectAllowPrivateAddresses;

        [Header("A SERVER's defences")]
        [Tooltip("Tick this when the game's network traffic is encrypted by something else: a DTLS/TLS transport, a relay service, a VPN or a tunnel. Passwords are ALWAYS protected by the secure login channel, but the rest of the game (trades, item moves) travels over the transport: on a plain UDP transport a person on the network path can read it and inject messages for a connected player. A production dedicated server refuses to start without this (or the command line option -allowunencryptedtransport).")]
        public bool transportIsEncrypted;

        [Tooltip("A server that faces players refuses to open accounts without a password pepper (the secret in the environment variable SM_PASSWORD_PEPPER that makes a stolen database useless). Hosts and the editor are exempt.")]
        public bool requirePepperOnDedicatedServers = true;

        [Tooltip("Seconds a new connection has to send its FIRST frame. A client that has not said anything by then is disconnected (it is a socket held open for nothing).")]
        [Min(1f)] public float firstFrameTimeoutSeconds = 3f;

        [Tooltip("Seconds a new connection has to bring its secure channel up, counted from the moment it connected.")]
        [Min(2f)] public float helloTimeoutSeconds = 5f;

        [Tooltip("Seconds a client has to log in once its secure channel is up (a person types a password). A logged-in client that sends nothing at all for 5 minutes, and a character that stays 'entering' for 45 seconds, are disconnected too.")]
        [Min(10f)] public float loginTimeoutSeconds = 60f;

        [Tooltip("Seconds a LOGGED-IN client may send nothing at all (the game sends a keep-alive ping every minute by itself, so a player who looks at the character list or the character creator for a long time is never thrown out; a client that really stopped is).")]
        [Min(60f)] public float loggedInIdleSeconds = 300f;

        [Tooltip("Seconds the server has to open a chosen character before the connection is dropped.")]
        [Min(10f)] public float enteringTimeoutSeconds = 45f;

        [Tooltip("The share of ONE processor core that strangers' secure handshakes (three elliptic-curve operations each) may use. The server times a handshake when it starts and sizes its budget from that, so the limit is the same on a fast and a slow machine.")]
        [Range(5, 100)] public int helloCpuPercent = 25;

        [Tooltip("Answer a client's first hello with a small retry cookie and do the handshake's elliptic-curve work only for a hello that comes back with it. That proves the sender can receive at the address it came from (a spoofed source cannot), so strikes and bans are only ever counted against addresses that did. Leave it ON. Switch it OFF only when the network transport itself verifies where connections come from (a DTLS/TLS transport or a relay service): the version check, the hello budgets and the handshake slots still apply, a client just saves one round trip.")]
        public bool requireRetryCookie = true;

        [Tooltip("Worker threads for password checks and handshakes (0 = half the processor cores, at least one). They run below normal priority; the queue behind them is as long as their number, and a server that is out of room answers 'busy, try again' instead of queueing.")]
        [Range(0, 32)] public int authWorkerThreads;

        [Tooltip("Connections one address may hold. A household shares an address, so keep this above a few.")]
        [Range(1, 64)] public int maxConnectionsPerAddress = 8;

        [Tooltip("Connections from one address that have not logged in yet (a household of six that presses Play together is not refused). When this is reached, a newcomer from the same address replaces its oldest connection that has not proven it can receive.")]
        [Range(1, 32)] public int maxUnauthenticatedPerAddress = 6;

        [Tooltip("Connections of everybody that have not logged in yet.")]
        [Range(8, 2000)] public int maxUnauthenticatedTotal = 200;

        [Tooltip("When a client's address cannot be read (the network library changed), everybody shares one 'unknown' address: this many connections are allowed for it.")]
        [Range(8, 1000)] public int maxConnectionsUnknownAddress = 64;

        [Tooltip("What the server does with a client call that is too fast, too big or made before logging in. Enforce = drop it (and kick a connection that keeps doing it). Report Only = let everything through but count what would have been dropped: ONLY while calibrating the limits with a load test. Off = no checks (tests).")]
        public RpcGuardMode rpcGuardMode = RpcGuardMode.Enforce;

        [Tooltip("Stop a build when a [ServerRpc] handler anywhere in the project does not start with the shared gate (if (!NetRpcGuard.Enter(...)) return;). Leave it ON: an unguarded handler can be called by a stranger that has not logged in. A handler that must stay open carries the comment  // rpc-guard-ok: reason  above its attribute.")]
        public bool enforceRpcGuardAtBuild = true;

        [Tooltip("Strike points at which a connection that keeps abusing server calls is disconnected (one sustained second over the rate is a fraction of a point; a call before logging in is one point).")]
        [Min(2f)] public float rpcKickScore = 6f;

        [Tooltip("Disconnect a connection that stays far over a call's RATE for many seconds. ON (the default): a flood is removed. Every limit is modelled from how often the client sends the call, not yet measured with real players: while you calibrate them, you may switch this OFF - calls over the rate are still dropped, and a call before logging in or an oversized payload still collects strikes, but nobody is disconnected for rate alone. Switch it back ON before you publish.")]
        public bool rpcKickOnRate = true;

        [Header("What the server pushes at ONE client (output budget)")]
        [Tooltip("What the server does with a reply that would push a connection over its output budget (a whole field, workshop, carcass or housing picture is what one request of a few bytes can make the server send). Enforce = the reply is dropped (the clients ask again by themselves). Report Only = everything is sent but what would have been dropped is counted and shown on the server's status line: ONLY while calibrating the two numbers below with a load test. Off = no budget (tests).")]
        public RpcGuardMode outputBudgetMode = RpcGuardMode.Enforce;

        [Tooltip("Kilobytes one connection may be sent in one burst (a district's worth of pictures arriving at once). A placeholder until a load test says what honest players receive: run it in Report Only first.")]
        [Range(64, 65536)] public int outputBurstKiB = 2048;

        [Tooltip("Kilobytes per second one connection may be sent of these replies in the long run (the game's own state sync is not counted here). A placeholder until a load test says what honest players receive.")]
        [Range(16, 16384)] public int outputKiBPerSecond = 256;

        [Header("The network library's message size")]
        [Tooltip("The most the server allows the network library to accept from a client in one packet, in kilobytes. A server call's argument is decoded by the network library BEFORE the call's own size limit can look at it, so the library's cap is the only bound on what a stranger's first message may cost. Fish-Net's own default is 20 KiB (Transport Manager > Maximum Client Packet Size), which honest traffic fits in (two secure frames, about 16.5 KiB): leave it. When a server starts, NetBootstrap LOWERS the library's cap to this if it is higher or unlimited (it never raises it), and the server's self-check reads it back and says when it is not in force. Raise this only if you raised the library's cap on purpose, for example to upload big harvest results.")]
        [Range(MinClientMessageKiB, MaxClientMessageKiB)] public int maxClientMessageKiB = DefaultClientMessageKiB;

        /// <summary>The smallest client message limit that still lets honest traffic through: two secure channel frames (about 16.5 KiB), rounded up to Fish-Net's own default.</summary>
        public const int MinClientMessageKiB = 20;
        /// <summary>The largest client message limit a game may set: above it a single stranger's message can cost the server real memory and work.</summary>
        public const int MaxClientMessageKiB = 256;
        public const int DefaultClientMessageKiB = 64;

        [Tooltip("Password attempts one address may make in a burst (every attempt costs the server a slow hash), then one per 2 seconds.")]
        [Range(3, 100)] public int passwordAttemptsBurst = 20;

        private static SecuritySettings instance;
        private static bool searched;

        /// <summary>The asset, or null (then <see cref="Defaults"/> apply).</summary>
        public static SecuritySettings Instance
        {
            get
            {
                if (instance == null && !searched)
                {
                    searched = true;
                    instance = SMAssets.Load<SecuritySettings>(SMAssets.Settings, AssetName);
                }
                return instance;
            }
        }

        /// <summary>The settings in force: the asset, or a relaxed set in the editor and development builds and a strict set in a release build.</summary>
        public static SecuritySettings Active
        {
            get
            {
                SecuritySettings s = Instance;
                if (s != null)
                    return s;
                if (fallback == null)
                {
                    fallback = CreateInstance<SecuritySettings>();
                    fallback.hideFlags = HideFlags.HideAndDontSave;
                    // relaxed ONLY where a developer is clearly in control (see SecurityProfile): never because a build carries the debug flag
                    fallback.allowTrustOnFirstUse = SecurityProfile.InsecureDevActive;
                    fallback.redirectAllowPrivateAddresses = SecurityProfile.InsecureDevActive;
                }
                return fallback;
            }
        }

        private static SecuritySettings fallback;

        public static void Override(SecuritySettings settings)
        {
            instance = settings;
            searched = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            searched = false;
            fallback = null;
        }

        /// <summary>What is wrong with these settings (empty = fine). Used by Check Setup and the build step.</summary>
        public List<string> Problems()
        {
            var problems = new List<string>();
            foreach (string key in pinnedServerKeys)
            {
                if (string.IsNullOrWhiteSpace(key))
                    continue;
                if (!KeyText.TryParsePublic(key, out _, out string error))
                    problems.Add("A pinned server key is not usable: " + error);
            }
            if (allowTrustOnFirstUse && pinnedServerKeys.Count > 0)
                problems.Add("Trust On First Use is on but a key is pinned: the pinned key wins and first-use trust is never used. Turn it off.");
            if (allowTrustOnFirstUse)
                problems.Add("Trust On First Use is on: fine for development, but a shipped game should pin its server's public key (Security ▸ Generate Server Identity).");
            if (redirectAllowPrivateAddresses)
                problems.Add("Redirects to private addresses are allowed: fine for a LAN or development, not for a public game.");
            if (!requireRetryCookie && !transportIsEncrypted)
                problems.Add("The retry cookie is OFF and the transport is not marked as encrypted: on a plain UDP transport a source address can be forged, so a stranger could make the server spend handshake work for it and its address could not be trusted. Turn the cookie back on, or tick Transport Is Encrypted only if a DTLS/TLS transport or a relay service really verifies where connections come from.");
            if (outputBudgetMode != RpcGuardMode.Enforce)
                problems.Add("The output budget is " + outputBudgetMode + ": a few bytes of request can make the server send a whole picture of a field, a workshop or a carcass. Fine while calibrating with a load test; a published game should Enforce.");
            if (rpcGuardMode != RpcGuardMode.Enforce)
                problems.Add("The RPC guard is " + rpcGuardMode + ": client calls are not refused. Fine while calibrating the limits with a load test; a published game should Enforce.");
            if (!rpcKickOnRate)
                problems.Add("Kick On Rate is off: a flood of server calls is dropped but its sender is never disconnected. Fine while calibrating the limits with a load test; a published game should switch it on.");
            if (maxClientMessageKiB > MaxClientMessageKiB || maxClientMessageKiB < MinClientMessageKiB)
                problems.Add("Max Client Message (" + maxClientMessageKiB + " KiB) is outside " + MinClientMessageKiB + "-" + MaxClientMessageKiB + " KiB: below it honest split payloads would be refused, above it one stranger's message can cost the server too much.");
            if (KeyText.ContainsPrivateKey(JsonUtility.ToJson(this)))
                problems.Add("This asset contains a PRIVATE key (smprv1:...). Remove it NOW and treat that key as stolen: it is built into the game.");
            return problems;
        }

        /// <summary>The client's key trust for a server (pinned keys, first-use memory in PlayerPrefs).</summary>
        public ServerTrust BuildTrust() => new ServerTrust(pinnedServerKeys, allowTrustOnFirstUse, new PlayerPrefsKeyStore());

        public RedirectPolicy BuildRedirectPolicy(RedirectPolicy into)
        {
            into.AllowPrivateAddresses = redirectAllowPrivateAddresses;
            foreach (string h in redirectAllowedHosts)
                if (!string.IsNullOrWhiteSpace(h))
                    into.AllowedHosts.Add(h.Trim());
            foreach (string s in redirectAllowedSuffixes)
                if (!string.IsNullOrWhiteSpace(s))
                    into.AllowedHostSuffixes.Add(s.Trim());
            return into;
        }
    }

    /// <summary>Remembers the server keys a client trusts in the player's own preferences (trust on first use). An index of the endpoints is kept so they can all be forgotten.</summary>
    public sealed class PlayerPrefsKeyStore : IKeyStore
    {
        private const string Prefix = "SimpleMovements.ServerKey.";
        private const string IndexKey = "SimpleMovements.ServerKeys.Index";
        private const int MaxRemembered = 64;

        public string Get(string endpoint)
        {
            try
            {
                string v = PlayerPrefs.GetString(Prefix + endpoint, "");
                return string.IsNullOrEmpty(v) ? null : v;
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        public void Set(string endpoint, string publicKeyText)
        {
            try
            {
                var index = new List<string>(ReadIndex());
                if (!index.Contains(endpoint ?? ""))
                {
                    if (index.Count >= MaxRemembered)
                    {
                        PlayerPrefs.DeleteKey(Prefix + index[0]); // the oldest goes: the list is bounded
                        index.RemoveAt(0);
                    }
                    index.Add(endpoint ?? "");
                    PlayerPrefs.SetString(IndexKey, string.Join("\n", index));
                }
                PlayerPrefs.SetString(Prefix + endpoint, publicKeyText ?? "");
                PlayerPrefs.Save();
            }
            catch (System.Exception)
            {
            }
        }

        /// <summary>Forgets every remembered server key; returns how many.</summary>
        public int ForgetAll()
        {
            int n = 0;
            try
            {
                foreach (string endpoint in ReadIndex())
                {
                    PlayerPrefs.DeleteKey(Prefix + endpoint);
                    n++;
                }
                PlayerPrefs.DeleteKey(IndexKey);
                PlayerPrefs.Save();
            }
            catch (System.Exception)
            {
            }
            return n;
        }

        private static string[] ReadIndex()
        {
            string v = PlayerPrefs.GetString(IndexKey, "");
            return string.IsNullOrEmpty(v) ? new string[0] : v.Split(new[] { '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
