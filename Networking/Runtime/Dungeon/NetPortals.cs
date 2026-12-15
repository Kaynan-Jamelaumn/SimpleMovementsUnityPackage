#if FISHNET
using FishNet.Connection;
using FishNet.Object;
using GameNet.Security;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Dungeon portal slots over the network: a client's <see cref="Portal.Slots"/> asks the server (through
    /// <see cref="Portal.ClientSlotsRequest"/>) and this relay answers that client only with the server's
    /// <see cref="Portal.ComputeSlots"/> - the player limit (the spawner type's, which only the server knows), the players
    /// inside the portal's running shared or linked dungeon, whether it is open, and its difficulty. Put it on the
    /// "Network World" object of the Bootstrap scene, next to <see cref="NetHubWorld"/> (Tools ▸ SimpleMovements ▸
    /// Network ▸ Add Missing Relays To Network World).
    /// </summary>
    /// <remarks>
    /// Only portals that are network objects (world portals spawned by the server's <see cref="PortalSpawner"/>, or
    /// scene network objects) can be asked about; for others a client shows its own copy's settings. Requests are
    /// rate-limited per client (by <see cref="NetRpcGuard"/> first, then by the Request Interval below) and answered only for portals near the asking player.
    /// </remarks>
    [DisallowMultipleComponent]
    public class NetPortals : NetworkBehaviour
    {
        [Tooltip("Fewest seconds between two answers to the same client (extra requests are dropped).")]
        [SerializeField, Min(0.05f)] private float requestInterval = 0.2f;
        [Tooltip("Only portals within this distance (metres) of the asking player are answered.")]
        [SerializeField, Min(5f)] private float maxDistance = 120f;

        /// <summary>The relay of this session (null outside one).</summary>
        public static NetPortals Instance { get; private set; }

        /// <summary>Clients whose spacing is kept (the least recently used are forgotten; nothing ever clears itself).</summary>
        private const int MaxTrackedClients = 256;

        /// <summary>
        /// The slots of a portal are read by ONE place, the info panel of the portal the player has selected (PortalInfoPanel.cs:77), and a portal asks at most once a second while it is read (Portal.cs:241-244): about
        /// one call a second for an honest client, a few when the selection jumps from portal to portal. Four a second sustained is far above that; eight cover two seconds of them queued behind a lag spike. The finer
        /// rule (Request Interval, per client) stays behind it.
        /// </summary>
        private static readonly RpcId SlotsRpc = NetRpcGuard.Define("portal.slots", burst: 8, perSecond: 4);

        /// <summary>A bucket of two per client that refills one per Request Interval: bounded (least recently used clients are forgotten), on the monotonic clock.</summary>
        private KeyedRateLimiter<int> spacing;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Instance = null;

        private void Awake()
        {
            if (Instance != null && Instance != this)
                Debug.LogWarning($"[Net] Two NetPortals relays ('{Instance.name}', '{name}') - keep one on the Network World object.", this);
            Instance = this;
        }

        private void OnDestroy()
        {
            UninstallHook();
            if (Instance == this)
                Instance = null;
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (!IsServerInitialized)
                Portal.ClientSlotsRequest = SendRequest;
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            UninstallHook();
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            spacing = null;
        }

        private KeyedRateLimiter<int> Spacing =>
            spacing ?? (spacing = new KeyedRateLimiter<int>(2, 1.0 / Mathf.Max(0.05f, requestInterval), MaxTrackedClients, MonotonicClock.Source));

        private void UninstallHook()
        {
            if (Portal.ClientSlotsRequest == (System.Action<Portal>)SendRequest)
                Portal.ClientSlotsRequest = null;
        }

        /// <summary><see cref="Portal.ClientSlotsRequest"/>: asks about a portal by its network object.</summary>
        private void SendRequest(Portal portal)
        {
            if (!IsClientInitialized || portal == null)
                return;
            NetworkObject nob = NetObjects.Of(portal.gameObject);
            if (!NetObjects.IsSpawned(nob))
                return;
            ServerSlotsRequest(nob);
        }

        [ServerRpc(RequireOwnership = false)]
        private void ServerSlotsRequest(NetworkObject portalObject, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, SlotsRpc))
                return;
            if (portalObject == null || !Spacing.TryTake(conn.ClientId))
                return;

            Portal portal = portalObject.GetComponentInChildren<Portal>(true);
            CombatEntity me = NetObjects.PlayerOf(conn);
            if (portal == null || me == null || (me.Position - portal.transform.position).sqrMagnitude > maxDistance * maxDistance)
                return;
            // the portal must be in the caller's own scene (realm / dungeon instance): standing at the same coordinates in another instance reveals nothing about this one
            if (portal.gameObject.scene != me.gameObject.scene)
                return;
            PortalSlots s = portal.ComputeSlots();
            TargetSlots(conn, portalObject, s.open, s.maxPlayers, s.inside, s.shared, s.running, s.difficulty);
        }

        [TargetRpc]
        private void TargetSlots(NetworkConnection conn, NetworkObject portalObject, bool open, int maxPlayers, int inside, bool shared, bool running, float difficulty)
        {
            Portal portal = portalObject != null ? portalObject.GetComponentInChildren<Portal>(true) : null;
            if (portal == null)
                return;
            portal.ApplyReplicatedSlots(new PortalSlots
            {
                known = true,
                open = open,
                maxPlayers = Mathf.Max(0, maxPlayers),
                inside = Mathf.Max(0, inside),
                shared = shared,
                running = running,
                difficulty = float.IsNaN(difficulty) || float.IsInfinity(difficulty) ? 1f : difficulty,
            });
        }
    }
}
#endif
