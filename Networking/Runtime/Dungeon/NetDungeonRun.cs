#if FISHNET
using System;
using System.Collections;
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using GameNet.Security;
using ProceduralDungeon;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameNet
{
    /// <summary>One published state of a dungeon element, as sent to clients (see <see cref="DungeonNet"/>).</summary>
    public struct DungeonElementStateMsg
    {
        /// <summary>The element's id (see <see cref="DungeonNetIds"/>).</summary>
        public int id;
        /// <summary>The <see cref="DungeonNet.Channel"/>.</summary>
        public byte channel;
        /// <summary>The state.</summary>
        public int state;
        /// <summary>Optional data (null or empty for most states).</summary>
        public byte[] payload;
    }

    /// <summary>
    /// The network relay of one dungeon run. It lives on a scene NetworkObject in the dungeon instance template scene
    /// (<see cref="DungeonInstanceSceneMarker"/>), so every stacked copy of that scene - one per run - has its own, and
    /// only the clients whose player is in that run observe it.
    /// </summary>
    /// <remarks>
    /// <para><b>Server.</b> Finds the run of its scene (<see cref="DungeonSession.RunAt"/>) and, whenever the run's
    /// dungeon changes (a new one, or the next one of a chain), sends the run header (profile name, origin, grid size,
    /// floor count - never the seed) and then the floors as the party reaches them: the arrival floor at once, the floor
    /// below when a player of the run comes close to a way down (stairs, drop, climb) or stands on a floor whose chasm
    /// falls lead there. Each floor packet carries its keyed build seed (<see cref="DungeonBuildSeed"/>). Element states
    /// (<see cref="DungeonNet.Publish"/>) go to the run's clients for floors they have, and with the floor otherwise.
    /// Clients that arrive later get everything sent so far. A client's request to use an element is checked (its player
    /// is alive, in this run and close enough, the element exists on a floor it was sent) before the element's own
    /// server code runs. Players who arrive keep their controls frozen until their client reports the floor they stand on
    /// built (<see cref="DungeonSession.ArrivalHold"/>), at most <see cref="ArrivalTimeout"/> seconds.</para>
    /// <para><b>Clients.</b> Build a presentation-only copy (<see cref="DungeonInstance.IsReplica"/>) with
    /// <see cref="DungeonBuilder.BeginReplica"/>: each floor is meshed on a worker thread and built in order, the
    /// server-only components are switched off, and received states are applied (or kept until their floor exists).</para>
    /// <para>Nothing here runs offline: without a session the dungeon is the single-player one.</para>
    /// <para><b>What a client may tell it.</b> The four calls a client makes (floor built, use, hold, choice) are gated by <see cref="NetRpcGuard"/> before anything else, and only a connection that belongs to the run (it has the run's scene loaded - the only
    /// ones that see this relay - or its player takes part in the run) is listened to at all; what the relay keeps per client is bounded and forgotten when the client leaves.</para>
    /// </remarks>
    [DisallowMultipleComponent]
    public class NetDungeonRun : NetworkBehaviour
    {
        /// <summary>Seconds a held player waits for their client before getting the controls back anyway.</summary>
        public const float ArrivalTimeout = 30f;
        /// <summary>Fewest seconds between two use requests of one client.</summary>
        public const float InteractInterval = 0.2f;
        /// <summary>Slack added to an element's use range (metres): positions on the server lag a little.</summary>
        public const float RangeTolerance = 0.75f;

        /// <summary>Clients whose per-run state is kept: a run holds a party, so this is far above any real one. A table that is full takes no more clients (entries of clients that left are dropped first); nothing is cleared to make room.</summary>
        private const int MaxTrackedClients = 64;

        /// <summary>
        /// A client tells the relay a floor of the dungeon is built: once per floor, when its worker has meshed it and the builder has placed it (BuildFloors, below), so at most the dungeon's floors (two to four by default,
        /// seven for the largest size, DungeonProfile.cs:33-40) over the first seconds after it arrives - and all of them at once for a client that cannot show the dungeon (it tells at once for each floor it receives, ClientFloor).
        /// Four a second sustained is far above floors that take a few frames each to build; 24 at once cover a dungeon three times the largest default, and a second arrival.
        /// </summary>
        private static readonly RpcId FloorBuiltRpc = NetRpcGuard.Define("dungeon.floorbuilt", burst: 24, perSecond: 4);

        /// <summary>
        /// A use of a dungeon element: the client itself holds one request back until <see cref="InteractInterval"/> (0.2 s) has passed since its last (ClientRequestInteract, below), so an unmodified client sends five a second
        /// at the very most, and the relay keeps the same spacing per client behind the guard. Ten a second sustained is twice that; ten at once cover two seconds of presses that queued behind a lag spike.
        /// </summary>
        private static readonly RpcId InteractRpc = NetRpcGuard.Define("dungeon.interact", burst: 10, perSecond: 10);

        /// <summary>
        /// The player starts (true) or stops (false) holding Interact on an element that takes time to use: one call for each press that begins a hold and each release that cancels it (PlayerInteractor.cs:772, 790; an
        /// element that is used at once reports nothing, and a hold that is completed is told by the use itself). A hand mashing the key at its fastest (eight presses a second) makes sixteen, so the guard allows thirty a second
        /// sustained and forty at once: the call costs one dictionary write, so nothing here is worth turning an honest, frustrated player away for. Nothing the call says is believed: the relay times the hold itself, and a use
        /// still has to pass every check of <see cref="ServerUsable"/>.
        /// </summary>
        private static readonly RpcId HoldRpc = NetRpcGuard.Define("dungeon.hold", burst: 40, perSecond: 30);

        /// <summary>
        /// A choice at a dungeon element (a book of a shelf read or taken): one call for each tap or completed hold of the Interact key, spaced like <see cref="InteractRpc"/> by the client itself (ClientRequestChoice, below)
        /// and per client behind the guard.
        /// </summary>
        private static readonly RpcId ChooseRpc = NetRpcGuard.Define("dungeon.choose", burst: 10, perSecond: 10);

        [Tooltip("How close (metres) a player of the run must come to a way down (stairs, drop, climb) before the floor below is sent to the run's clients.")]
        [Min(4f)] public float revealDistance = 18f;
        [Tooltip("Seconds between two checks of which floors the party has reached (server).")]
        [Min(0.05f)] public float revealInterval = 0.25f;

        private static readonly List<NetDungeonRun> all = new List<NetDungeonRun>();
        private static readonly Relay relay = new Relay();
        private static Func<global::Player, Interactable, bool> chainedInteract;
        private static Func<global::Player, Interactable, bool> interactRoute;

        /// <summary>The relays of every run scene loaded here.</summary>
        public static IReadOnlyList<NetDungeonRun> All => all;

        /// <summary>The relay of the run scene <paramref name="scene"/>, or null.</summary>
        public static NetDungeonRun ForScene(Scene scene)
        {
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null && all[i].gameObject.scene == scene)
                    return all[i];
            return null;
        }

        /// <summary>The generation of the dungeon shown (server: built; client: received). 0 = none yet.</summary>
        public int Generation => IsServerInitialized ? serverGeneration : clientGeneration;

        /// <summary>Server: the deepest floor sent to the run's clients (-1 = none).</summary>
        public int RevealedFloor => serverFloors.Count - 1;

        /// <summary>Client: the presentation-only copy of the run's dungeon, or null.</summary>
        public DungeonInstance Replica => replicaBuilder != null ? replicaBuilder.Instance : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            all.Clear();
            chainedInteract = null;
            interactRoute = null;
        }

        // ================================================================== lifetime

        public override void OnStartNetwork()
        {
            base.OnStartNetwork();
            if (!all.Contains(this))
                all.Add(this);
            DungeonNet.Relay = relay;
        }

        public override void OnStopNetwork()
        {
            base.OnStopNetwork();
            all.Remove(this);
            if (all.Count == 0 && ReferenceEquals(DungeonNet.Relay, relay))
                DungeonNet.Relay = null;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            DungeonSession.ArrivalHold = HoldArrival;
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            // Whoever is still held gets their controls back (the run is going away with its scene).
            foreach (Hold h in holds)
                if (h.player != null)
                    DungeonSession.SetControls(h.player, true);
            holds.Clear();
            builtByClient.Clear();
            useHolds.Clear();
            deferredUses.Clear();
            bool another = false;
            foreach (NetDungeonRun r in all)
                another |= r != null && r != this && r.IsServerInitialized;
            if (!another && DungeonSession.ArrivalHold == (Func<DungeonRun, GameObject, bool>)HoldArrival)
                DungeonSession.ArrivalHold = null;
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (IsServerInitialized)
                return;   // the host's client shows the server's own dungeon
            InstallInteractRoute();
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            if (!IsServerInitialized)
                ClearReplica();
        }

        private void OnDestroy()
        {
            all.Remove(this);
            ClearReplica();
        }

        private void Update()
        {
            if (IsServerInitialized)
                ServerUpdate();
            else if (IsClientInitialized && interactRoute != null && global::Player.NetInteractHandler != interactRoute)
                InstallInteractRoute();   // another module put its handler there (its player respawned): stay in front of it
        }

        // ================================================================== server

        private struct Hold
        {
            public DungeonRun run;
            public GameObject player;
            public NetworkConnection conn;
            public float until;
        }

        private struct StoredState
        {
            public DungeonElementStateMsg msg;
            public int floor;
        }

        private struct Built
        {
            public int generation;
            public int floor;
        }

        private DungeonRun serverRun;
        private DungeonInstance serverInstance;
        private int serverGeneration;
        private byte[] serverHeader;
        private readonly List<byte[]> serverFloors = new List<byte[]>();
        private readonly Dictionary<long, StoredState> serverStates = new Dictionary<long, StoredState>();
        private readonly Dictionary<int, Built> builtByClient = new Dictionary<int, Built>();
        // Per client, bounded (least recently used clients are forgotten), on the monotonic clock: a bucket of two that refills one per InteractInterval.
        private readonly KeyedRateLimiter<int> interactSpacing = new KeyedRateLimiter<int>(2, 1.0 / InteractInterval, MaxTrackedClients, MonotonicClock.Source);
        private readonly List<Hold> holds = new List<Hold>();
        // What each client says its player holds Interact on (an element of this generation), and since when (server time).
        private struct UseHold
        {
            public int element;
            public double since;
        }
        private readonly Dictionary<int, UseHold> useHolds = new Dictionary<int, UseHold>();
        private readonly List<int> pruneBuffer = new List<int>();
        private bool[] floorHasFall;
        private double nextReveal;
        private bool warnedUnkeyedSeeds;

        private void ServerUpdate()
        {
            DungeonRun run = DungeonSession.RunAt(this);
            if (run != null && run.SceneLease != null && run.Scene != gameObject.scene)
                run = null;
            DungeonInstance instance = run != null ? run.Instance : null;
            if (run != serverRun || instance != serverInstance)
            {
                serverRun = run;
                serverInstance = instance;
                if (instance != null)
                    StartGeneration(run, instance);
            }
            double now = Time.unscaledTimeAsDouble;
            if (serverInstance != null && now >= nextReveal)
            {
                nextReveal = now + revealInterval;
                RevealReached();
            }
            UpdateHolds();
            RunDeferredUses();
        }

        /// <summary>The run's dungeon is new: the header and the arrival floor go to every client of the run.</summary>
        private void StartGeneration(DungeonRun run, DungeonInstance instance)
        {
            serverGeneration++;
            serverFloors.Clear();
            serverStates.Clear();
            builtByClient.Clear();
            useHolds.Clear();
            deferredUses.Clear();
            DungeonManager manager = run.Manager;
            var header = new DungeonNetHeader
            {
                Generation = serverGeneration,
                Profile = manager != null && manager.profile != null ? manager.profile.name : "",
                Label = run.Request != null && !string.IsNullOrEmpty(run.Request.label) ? run.Request.label : "Dungeon",
                Origin = instance.transform.position,
                Rotation = instance.transform.rotation,
                CellSize = instance.Layout.CellSize,
                FloorSpacing = instance.Layout.FloorSpacing,
                Width = instance.Layout.Width,
                Height = instance.Layout.Height,
                FloorCount = instance.FloorCount,
                ExitAction = (byte)(manager != null ? manager.exitPortalAction : DungeonPortal.PortalAction.CompleteDungeon),
                Slot = run.SceneLease != null ? run.SceneLease.Slot : -1,
                SlotSize = run.SceneLease != null ? run.SceneLease.Bounds.size.x : 0f,
                OwnPhysics = run.SceneLease != null && run.SceneLease.OwnPhysics,
                Depth = run.Request != null ? Mathf.Max(0, run.Request.depth) : 0,
                Difficulty = run.Request != null && run.Request.difficulty > 0f ? run.Request.difficulty : 1f,
            };
            serverHeader = DungeonLayoutCodec.EncodeHeader(header);

            // States the dungeon's objects published while it was being built.
            foreach (DungeonElement e in instance.Elements)
            {
                if (e.HasState)
                    Store(e, DungeonNet.Channel.State, e.State, e.StatePayload);
                if (e.HasPresence)
                    Store(e, DungeonNet.Channel.Presence, e.Presence, e.PresencePayload);
                if (e.HasContents)
                    Store(e, DungeonNet.Channel.Contents, 0, e.ContentsPayload);
                if (e.HasThings)
                    Store(e, DungeonNet.Channel.Things, 0, e.ThingsPayload);
            }

            // Floors whose chasm falls lead to the floor below.
            RoomEventSettings m = instance.Profile != null ? instance.Profile.Mechanics : null;
            ChasmFall rule = m != null ? m.chasmFallRule : ChasmFall.Death;
            floorHasFall = new bool[instance.FloorCount];
            for (int f = 0; f < instance.FloorCount - 1; f++)
            {
                if (rule == ChasmFall.Death)
                    break;
                TileGrid g = instance.Layout.Floors[f].Grid;
                for (int c = 0; c < g.Count && !floorHasFall[f]; c++)
                    floorHasFall[f] = g.IsChasm(c);
            }

            RpcHeader(serverHeader);
            int arrival = instance.Layout.PlayerSpawn.Valid ? instance.Layout.PlayerSpawn.Floor : 0;
            RevealUpTo(Mathf.Max(0, arrival));
            nextReveal = 0.0;
        }

        /// <summary>Sends the floors the party has reached (and the one below a way down they are close to).</summary>
        private void RevealReached()
        {
            DungeonInstance d = serverInstance;
            DungeonRun run = serverRun;
            if (d == null || run == null || d.Layout == null)
                return;
            int want = -1;
            IReadOnlyList<GameObject> group = run.Participants;
            for (int i = 0; i < group.Count; i++)
            {
                GameObject p = group[i];
                if (p == null || p.scene != gameObject.scene)
                    continue;
                Vector3 pos = p.transform.position;
                int f = d.FloorAt(pos);
                want = Mathf.Max(want, f);
                if (f + 1 >= d.FloorCount)
                    continue;
                if (floorHasFall != null && f < floorHasFall.Length && floorHasFall[f])
                {
                    want = Mathf.Max(want, f + 1);
                    continue;
                }
                foreach (VerticalLink link in d.Layout.Links)
                {
                    if (link == null || link.UpperFloor != f)
                        continue;
                    RectInt fp = link.Footprint;
                    Vector3 centre = d.CellToWorld(f, new Vector2(fp.x + fp.width * 0.5f, fp.y + fp.height * 0.5f), 0f);
                    float reach = revealDistance + Mathf.Max(fp.width, fp.height) * d.CellSize * 0.5f;
                    Vector2 flat = new Vector2(pos.x - centre.x, pos.z - centre.z);
                    if (flat.sqrMagnitude <= reach * reach)
                    {
                        want = Mathf.Max(want, Mathf.Min(link.LowerFloor, f + 1));
                        break;
                    }
                }
            }
            if (want >= 0)
                RevealUpTo(want);
        }

        private void RevealUpTo(int floor)
        {
            DungeonInstance d = serverInstance;
            if (d == null)
                return;
            floor = Mathf.Min(floor, d.FloorCount - 1);
            CompiledProfile profile = d.Profile;
            while (serverFloors.Count <= floor)
            {
                int f = serverFloors.Count;
                byte[] packet;
                try
                {
                    packet = DungeonLayoutCodec.EncodeFloor(d.Layout, f, KeyedBuildSeed(d.Layout, f), p => DungeonBuilder.BuiltOnClients(p, profile));
                }
                catch (Exception e)
                {
                    Debug.LogException(e, this);
                    return;
                }
                serverFloors.Add(packet);
                RpcFloor(serverGeneration, f, packet);
                List<DungeonElementStateMsg> states = StatesUpTo(f, f);
                if (states.Count > 0)
                    RpcStates(serverGeneration, states.ToArray());
                // The floor's mobs and item pickups kept back until now are network-spawned (see DungeonNet.SpawnContent).
                DungeonNet.FloorRevealed(d, f);
            }
        }

        /// <summary>
        /// The build seed sent with floor <paramref name="floor"/>: the keyed one the server meshed with. A layout without
        /// keyed seeds (generated before the session started) would otherwise send a seed derived from the dungeon seed, so
        /// a keyed one is sent instead - its cave walls may differ slightly from the server's, its seed stays secret.
        /// </summary>
        private int KeyedBuildSeed(DungeonLayout layout, int floor)
        {
            if (layout.FloorBuildSeeds != null && floor < layout.FloorBuildSeeds.Length)
                return layout.FloorBuildSeeds[floor];
            if (!warnedUnkeyedSeeds)
            {
                warnedUnkeyedSeeds = true;
                Debug.LogWarning("[Net] This dungeon was meshed without network build seeds (generated outside a session?): its " +
                                 "clients get keyed seeds, so cave walls may differ slightly from the server's.", this);
            }
            return DungeonBuildSeed.ForFloor(layout.AttemptSeed, floor);
        }

        private List<DungeonElementStateMsg> StatesUpTo(int fromFloor, int toFloor)
        {
            var list = new List<DungeonElementStateMsg>();
            foreach (StoredState s in serverStates.Values)
                if (s.floor >= fromFloor && s.floor <= toFloor)
                    list.Add(s.msg);
            return list;
        }

        private static long Key(int id, DungeonNet.Channel channel) => ((long)id << 8) | (byte)channel;

        private void Store(DungeonElement e, DungeonNet.Channel channel, int state, byte[] payload)
        {
            serverStates[Key(e.Id, channel)] = new StoredState
            {
                msg = new DungeonElementStateMsg { id = e.Id, channel = (byte)channel, state = state, payload = payload ?? Array.Empty<byte>() },
                floor = e.Floor,
            };
        }

        /// <summary>Server: an element of this run changed (see <see cref="DungeonNet.Publish"/>).</summary>
        private void ServerPublish(DungeonElement e, DungeonNet.Channel channel, int state, byte[] payload)
        {
            if (!IsServerInitialized || e == null || e.Dungeon == null || e.Dungeon != serverInstance)
                return;
            Store(e, channel, state, payload);
            if (e.Floor < serverFloors.Count)
                RpcState(serverGeneration, new DungeonElementStateMsg { id = e.Id, channel = (byte)channel, state = state, payload = payload ?? Array.Empty<byte>() });
        }

        /// <summary>A client of the run sees this object: it gets the dungeon as far as it was sent.</summary>
        public override void OnSpawnServer(NetworkConnection connection)
        {
            base.OnSpawnServer(connection);
            if (connection == null || connection.IsLocalClient || serverHeader == null || serverInstance == null)
                return;
            builtByClient.Remove(connection.ClientId);
            TargetHeader(connection, serverHeader);
            for (int f = 0; f < serverFloors.Count; f++)
                TargetFloor(connection, serverGeneration, f, serverFloors[f]);
            List<DungeonElementStateMsg> states = StatesUpTo(0, serverFloors.Count - 1);
            if (states.Count > 0)
                TargetStates(connection, serverGeneration, states.ToArray());
        }

        public override void OnDespawnServer(NetworkConnection connection)
        {
            base.OnDespawnServer(connection);
            if (connection == null)
                return;
            builtByClient.Remove(connection.ClientId);
            interactSpacing.Remove(connection.ClientId);
            useHolds.Remove(connection.ClientId);
            deferredUses.Remove(connection.ClientId);
        }

        /// <summary>
        /// Is this connection one of the run's? It has the run's scene loaded - the only clients that see this relay, and so the only ones that can have anything to tell it - or its player is a participant of the run
        /// (the way <see cref="ServerUsable"/> judges one). A stranger is neither, and nothing it says is written down.
        /// </summary>
        private bool BelongsToRun(NetworkConnection conn)
        {
            if (conn == null)
                return false;
            if (conn.Scenes.Contains(gameObject.scene))
                return true;
            CombatEntity player = NetObjects.PlayerOf(conn);
            GameObject mover = player != null ? PlayerLocator.MovableRoot(player) : null;
            return mover != null && serverRun != null && serverRun.IsParticipant(mover);
        }

        /// <summary>
        /// Is there room in a per-client table for this client (one that is in it already always has)? Entries of connections that are gone are dropped first; a table that is still full takes no more clients:
        /// nothing is cleared to make room.
        /// </summary>
        private bool HasRoom<T>(Dictionary<int, T> table, int clientId)
        {
            if (table.ContainsKey(clientId) || table.Count < MaxTrackedClients)
                return true;
            pruneBuffer.Clear();
            foreach (int id in table.Keys)
                if (!ServerManager.Clients.TryGetValue(id, out NetworkConnection c) || c == null || !c.IsActive)
                    pruneBuffer.Add(id);
            foreach (int id in pruneBuffer)
                table.Remove(id);
            return table.Count < MaxTrackedClients;
        }

        /// <summary>Server: may <paramref name="player"/>'s controls wait for their client (installed as <see cref="DungeonSession.ArrivalHold"/>)?</summary>
        private static bool HoldArrival(DungeonRun run, GameObject player)
        {
            if (run == null || player == null || run.SceneLease == null)
                return false;
            NetworkObject nob = NetObjects.Of(player);
            NetworkConnection owner = nob != null && nob.IsSpawned ? nob.Owner : null;
            if (owner == null || !owner.IsActive || owner.IsLocalClient)
                return false;   // unowned, or the host's own player: it sees the server's dungeon
            NetDungeonRun relayHere = ForScene(run.SceneLease.Scene);
            if (relayHere == null || !relayHere.IsServerInitialized)
                return false;   // nobody would give the controls back
            relayHere.holds.RemoveAll(h => h.player == player);
            relayHere.holds.Add(new Hold { run = run, player = player, conn = owner, until = Time.unscaledTime + ArrivalTimeout });
            return true;
        }

        private void UpdateHolds()
        {
            for (int i = holds.Count - 1; i >= 0; i--)
            {
                Hold h = holds[i];
                if (h.player == null || h.run == null || h.run.State == DungeonRunState.Ended || !h.run.IsParticipant(h.player))
                {
                    holds.RemoveAt(i);
                    continue;
                }
                if (h.run.State != DungeonRunState.Inside || serverInstance == null)
                    continue;   // still generating (next dungeon): keep waiting
                bool ready = false;
                if (h.conn != null && h.conn.IsActive && builtByClient.TryGetValue(h.conn.ClientId, out Built b) && b.generation == serverGeneration)
                    ready = b.floor >= serverInstance.FloorAt(h.player.transform.position);
                bool late = Time.unscaledTime >= h.until || h.conn == null || !h.conn.IsActive;
                if (!ready && !late)
                    continue;
                if (late && !ready)
                    Debug.LogWarning($"[Net] The client of '{h.player.name}' did not report its dungeon floor built within {ArrivalTimeout:0}s - giving the controls back anyway.", this);
                holds.RemoveAt(i);
                DungeonSession.ReleaseArrival(h.run, h.player);
            }
        }

        [ServerRpc(RequireOwnership = false)]
        private void ServerFloorBuilt(int generation, int floor, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, FloorBuiltRpc))
                return;
            // Only a connection that belongs to the run can have been sent a floor, and what is kept per client is bounded: a stranger's report is never written down.
            if (generation != serverGeneration || floor < 0 || floor >= serverFloors.Count || !BelongsToRun(conn))
                return;
            if (builtByClient.TryGetValue(conn.ClientId, out Built b) && b.generation == generation && b.floor >= floor)
                return;
            if (!HasRoom(builtByClient, conn.ClientId))
                return;
            builtByClient[conn.ClientId] = new Built { generation = generation, floor = floor };
        }

        [ServerRpc(RequireOwnership = false)]
        private void ServerInteract(int generation, int elementId, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, InteractRpc))
                return;
            if (generation != serverGeneration || serverInstance == null || serverRun == null || !serverRun.IsInside || !BelongsToRun(conn))
                return;
            if (!interactSpacing.TryTake(conn.ClientId))
                return;   // spam
            double now = Time.unscaledTimeAsDouble;
            if (!ServerUsable(conn, elementId, out CombatEntity player, out DungeonElement element, out IDungeonNetInteract target))
                return;
            // Used by holding Interact: only after the hold this client reported on this very element lasted long enough.
            float hold = HoldOf(target);
            if (hold > 0f)
            {
                bool reported = useHolds.TryGetValue(conn.ClientId, out UseHold h) && h.element == elementId;
                bool heldLongEnough = reported && now - h.since >= hold - NetInteractor.HoldTolerance;
                useHolds.Remove(conn.ClientId);
                deferredUses.Remove(conn.ClientId);
                if (!heldLongEnough)
                {
                    // No hold reported at all (a client without the interaction relay): the server times the hold from now.
                    if (!reported && HasRoom(deferredUses, conn.ClientId))
                        deferredUses[conn.ClientId] = new DeferredUse { element = elementId, generation = serverGeneration, at = now + hold };
                    return;
                }
            }
            Use(target, player, element);
        }

        /// <summary>A client's player chose a part of an element (a book of a shelf): checked like a use, then the element decides.</summary>
        [ServerRpc(RequireOwnership = false)]
        private void ServerChoose(int generation, int elementId, int choice, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, ChooseRpc))
                return;
            if (generation != serverGeneration || serverInstance == null || serverRun == null || !serverRun.IsInside || !BelongsToRun(conn))
                return;
            if (!interactSpacing.TryTake(conn.ClientId) || !ServerKnows(conn, elementId, out CombatEntity player, out DungeonElement element))
                return;
            // (A desk has books and loose things: each part knows its own choices.)
            foreach (IDungeonNetChoice target in element.GetComponentsInChildren<IDungeonNetChoice>(true))
            {
                if (!InReach(player, element, target.NetChoiceRange))
                    continue;
                try
                {
                    if (target.NetChoose(player, choice))
                        return;
                }
                catch (Exception e)
                {
                    Debug.LogException(e, element);
                    return;
                }
            }
        }

        /// <summary>
        /// Server: may the player of <paramref name="conn"/> use element <paramref name="elementId"/> now - alive, a participant
        /// of this run and in its scene, the element known, sent to the clients and shown, and within its range of the
        /// server's positions?
        /// </summary>
        private bool ServerUsable(NetworkConnection conn, int elementId, out CombatEntity player, out DungeonElement element, out IDungeonNetInteract target)
        {
            target = null;
            if (!ServerKnows(conn, elementId, out player, out element))
                return false;
            target = element.GetComponentInChildren<IDungeonNetInteract>(true);
            return target != null && InReach(player, element, target.NetInteractRange);
        }

        /// <summary>Near enough, by the server's positions?</summary>
        private static bool InReach(CombatEntity player, DungeonElement element, float range)
        {
            Vector3 d = player.transform.position - element.transform.position;
            range = Mathf.Max(0f, range) + RangeTolerance;
            return Mathf.Abs(d.y) <= 3f && new Vector2(d.x, d.z).sqrMagnitude <= range * range;
        }

        /// <summary>Server: is the player of <paramref name="conn"/> alive, in this run and its scene, and element <paramref name="elementId"/> one they were sent and can see?</summary>
        private bool ServerKnows(NetworkConnection conn, int elementId, out CombatEntity player, out DungeonElement element)
        {
            element = null;
            player = conn != null ? NetObjects.PlayerOf(conn) : null;
            if (player == null || !player.IsAlive || serverInstance == null || serverRun == null || !serverRun.IsInside)
                return false;
            GameObject mover = PlayerLocator.MovableRoot(player);
            if (mover == null || !serverRun.IsParticipant(mover) || player.gameObject.scene != gameObject.scene)
                return false;   // only the players of this run, inside it
            element = serverInstance.Element(elementId);
            return element != null && element.Floor < serverFloors.Count && element.gameObject.activeInHierarchy;   // not unknown, on a floor the client was never sent, or hidden
        }

        private static void Use(IDungeonNetInteract target, CombatEntity player, DungeonElement element)
        {
            try
            {
                target.NetInteract(player);
            }
            catch (Exception e)
            {
                Debug.LogException(e, element);
            }
        }

        // A use whose hold the server times itself (no hold was reported), per client.
        private struct DeferredUse
        {
            public int element, generation;
            public double at;
        }
        private readonly Dictionary<int, DeferredUse> deferredUses = new Dictionary<int, DeferredUse>();
        private readonly List<int> dueUses = new List<int>();

        /// <summary>Server: the deferred uses whose time came, checked again (alive, in the run, in range) now.</summary>
        private void RunDeferredUses()
        {
            if (deferredUses.Count == 0)
                return;
            double now = Time.unscaledTimeAsDouble;
            dueUses.Clear();
            foreach (KeyValuePair<int, DeferredUse> kv in deferredUses)
                if (now >= kv.Value.at)
                    dueUses.Add(kv.Key);
            foreach (int clientId in dueUses)
            {
                DeferredUse use = deferredUses[clientId];
                deferredUses.Remove(clientId);
                if (use.generation != serverGeneration || !ServerManager.Clients.TryGetValue(clientId, out NetworkConnection conn))
                    continue;
                if (ServerUsable(conn, use.element, out CombatEntity player, out DungeonElement element, out IDungeonNetInteract target))
                    Use(target, player, element);
            }
        }

        private static float HoldOf(IDungeonNetInteract target)
        {
            if (!(target is IDungeonNetHold h))
                return 0f;
            try
            {
                return Mathf.Max(0f, h.NetHoldDuration);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return 0f;
            }
        }

        /// <summary>A client's player started or stopped holding Interact on an element: the server times the hold itself.</summary>
        [ServerRpc(RequireOwnership = false)]
        private void ServerHold(int generation, int elementId, bool holding, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, HoldRpc))
                return;
            if (generation != serverGeneration || serverInstance == null || !BelongsToRun(conn))
                return;
            if (!holding)
            {
                if (useHolds.TryGetValue(conn.ClientId, out UseHold h) && h.element == elementId)
                    useHolds.Remove(conn.ClientId);
                return;
            }
            // (The old spacing between two reports is the guard's now: a report only starts the clock of a hold the server times itself, so sending more of them only moves that start later.)
            if (!HasRoom(useHolds, conn.ClientId))
                return;
            useHolds[conn.ClientId] = new UseHold { element = elementId, since = Time.unscaledTimeAsDouble };
            deferredUses.Remove(conn.ClientId);
        }

        // ================================================================== client

        private int clientGeneration;
        private DungeonNetHeader clientHeader;
        private DungeonLayout replicaLayout;
        private CompiledProfile replicaProfile;
        private DungeonBuilder replicaBuilder;
        private DungeonObjectPool replicaPool;
        private GameObject replicaParent;
        private bool replicaBroken;
        private readonly SortedDictionary<int, DungeonNetFloor> pendingFloors = new SortedDictionary<int, DungeonNetFloor>();
        private readonly Dictionary<long, DungeonElementStateMsg> pendingStates = new Dictionary<long, DungeonElementStateMsg>();
        private Coroutine buildRoutine;
        private double lastClientInteract;

        [ObserversRpc(ExcludeServer = true)]
        private void RpcHeader(byte[] data) => ClientHeader(data);

        [TargetRpc]
        private void TargetHeader(NetworkConnection conn, byte[] data) => ClientHeader(data);

        [ObserversRpc(ExcludeServer = true)]
        private void RpcFloor(int generation, int floor, byte[] data) => ClientFloor(generation, floor, data);

        [TargetRpc]
        private void TargetFloor(NetworkConnection conn, int generation, int floor, byte[] data) => ClientFloor(generation, floor, data);

        [ObserversRpc(ExcludeServer = true)]
        private void RpcState(int generation, DungeonElementStateMsg state) => ClientState(generation, state);

        [ObserversRpc(ExcludeServer = true)]
        private void RpcStates(int generation, DungeonElementStateMsg[] states) => ClientStates(generation, states);

        [TargetRpc]
        private void TargetStates(NetworkConnection conn, int generation, DungeonElementStateMsg[] states) => ClientStates(generation, states);

        [ObserversRpc(ExcludeServer = true)]
        private void RpcMessage(string text, bool important)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 512)
                return;
            CombatEntity local = PlayerLocator.Local;
            if (local == null || local.gameObject.scene == gameObject.scene)
                DungeonMessages.Show(text, important);
        }

        private void ClientHeader(byte[] data)
        {
            if (IsServerInitialized)
                return;
            DungeonNetHeader h = DungeonLayoutCodec.DecodeHeader(data);
            if (h == null)
            {
                Debug.LogError("[Net] Received a malformed dungeon header.", this);
                return;
            }
            if (h.Generation == clientGeneration && replicaBuilder != null)
                return;   // already building this one (a late-join copy of what arrived)
            ClearReplica();
            clientGeneration = h.Generation;
            clientHeader = h;
            replicaBroken = false;
            DungeonScenes.PlaceRemote(gameObject.scene, h.Slot, h.Origin, h.SlotSize);

            DungeonProfile profile = string.IsNullOrEmpty(h.Profile) ? null : DungeonProfile.FindLoaded(h.Profile);
            if (!string.IsNullOrEmpty(h.Profile) && profile == null)
            {
                replicaBroken = true;
                Debug.LogError($"[Net] The dungeon profile '{h.Profile}' is not loaded on this client, so the dungeon cannot be shown. " +
                               "Keep the profile referenced by a loaded scene or asset, or put it in a Resources folder.", this);
                return;
            }
            replicaProfile = CompiledProfile.Compile(profile);
            replicaLayout = DungeonLayoutCodec.CreateReplicaLayout(h);
            replicaPool = new DungeonObjectPool();
            replicaParent = new GameObject("Dungeon (network copy)");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(replicaParent, gameObject.scene);
            replicaParent.transform.SetPositionAndRotation(h.Origin, h.Rotation);
            replicaBuilder = new DungeonBuilder(replicaProfile, replicaLayout, new List<FloorMeshData>(), replicaPool);
            replicaBuilder.BeginReplica(replicaParent.transform, h.FloorCount, h.Label, new DungeonBuilder.Settings
            {
                Replica = true,
                ExitAction = (DungeonPortal.PortalAction)h.ExitAction,
            });
        }

        private void ClientFloor(int generation, int floor, byte[] data)
        {
            if (IsServerInitialized || generation != clientGeneration || clientHeader == null)
                return;
            if (replicaBroken)
            {
                // Nothing can be shown, but the player must not stay frozen waiting for it.
                ServerFloorBuilt(generation, floor);
                return;
            }
            if (replicaLayout == null || floor < replicaLayout.Floors.Count || pendingFloors.ContainsKey(floor))
                return;   // already have it
            DungeonNetFloor decoded = DungeonLayoutCodec.DecodeFloor(data, clientHeader.Width, clientHeader.Height);
            if (decoded == null || decoded.Floor.Index != floor || floor >= clientHeader.FloorCount)
            {
                Debug.LogError($"[Net] Received a malformed dungeon floor ({floor}).", this);
                return;
            }
            pendingFloors[floor] = decoded;
            if (buildRoutine == null)
                buildRoutine = StartCoroutine(BuildFloors(generation));
        }

        /// <summary>Builds the received floors in order: merged into the layout, meshed on a worker thread, then built.</summary>
        private IEnumerator BuildFloors(int generation)
        {
            while (generation == clientGeneration && replicaBuilder != null && pendingFloors.TryGetValue(replicaLayout.Floors.Count, out DungeonNetFloor next))
            {
                int f = next.Floor.Index;
                pendingFloors.Remove(f);
                if (!DungeonLayoutCodec.Merge(replicaLayout, next))
                    break;

                // Mesh the floor away from the main thread; nothing touches the layout meanwhile (floors build one by one).
                var job = new MeshJob { Layout = replicaLayout, Profile = replicaProfile, Floor = f };
                if (Application.isPlaying)
                    DungeonWorkers.Pool.Enqueue(job.Run);
                else
                    job.Run();
                while (!job.Done)
                    yield return null;
                if (generation != clientGeneration || replicaBuilder == null)
                    break;
                FloorMeshData meshes = job.Result;
                if (job.Error != null || meshes == null)
                {
                    Debug.LogException(job.Error ?? new InvalidOperationException("No mesh data."), this);
                    ServerFloorBuilt(generation, f);
                    break;
                }

                replicaBuilder.SetFloorMeshes(f, meshes);
                IEnumerator build = replicaBuilder.BuildReplicaFloor(f);
                while (true)
                {
                    bool more;
                    try
                    {
                        more = build.MoveNext();
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e, this);
                        more = false;
                    }
                    if (!more)
                        break;
                    yield return build.Current;
                    if (generation != clientGeneration || replicaBuilder == null)
                        yield break;
                }
                ApplyPendingStates();
                ServerFloorBuilt(generation, f);
            }
            buildRoutine = null;
            // A floor that arrived while the last one was finishing.
            if (generation == clientGeneration && replicaBuilder != null && replicaLayout != null &&
                pendingFloors.ContainsKey(replicaLayout.Floors.Count))
                buildRoutine = StartCoroutine(BuildFloors(generation));
        }

        /// <summary>One floor's meshing on a worker thread.</summary>
        private sealed class MeshJob
        {
            public DungeonLayout Layout;
            public CompiledProfile Profile;
            public int Floor;
            public FloorMeshData Result;
            public Exception Error;
            private volatile bool done;

            public bool Done => done;

            public void Run()
            {
                try
                {
                    Result = DungeonMeshing.BuildFloor(Layout, Profile, Floor);
                }
                catch (Exception e)
                {
                    Error = e;
                }
                finally
                {
                    done = true;
                }
            }
        }

        private void ClientState(int generation, DungeonElementStateMsg state)
        {
            if (IsServerInitialized || generation != clientGeneration)
                return;
            ApplyOrKeep(state);
        }

        private void ClientStates(int generation, DungeonElementStateMsg[] states)
        {
            if (IsServerInitialized || generation != clientGeneration || states == null)
                return;
            foreach (DungeonElementStateMsg s in states)
                ApplyOrKeep(s);
        }

        private void ApplyOrKeep(DungeonElementStateMsg s)
        {
            if (s.channel > (byte)DungeonNet.Channel.Things)
                return;
            DungeonInstance replica = Replica;
            DungeonElement e = replica != null ? replica.Element(s.id) : null;
            if (e == null || !replicaBuilder.IsFloorBuilt(e.Floor))
            {
                pendingStates[Key(s.id, (DungeonNet.Channel)s.channel)] = s;   // its floor is not built yet
                return;
            }
            DungeonNet.Apply(e, (DungeonNet.Channel)s.channel, s.state, s.payload);
        }

        private void ApplyPendingStates()
        {
            if (pendingStates.Count == 0 || Replica == null)
                return;
            var ready = new List<long>();
            foreach (KeyValuePair<long, DungeonElementStateMsg> kv in pendingStates)
            {
                DungeonElement e = Replica.Element(kv.Value.id);
                if (e != null && replicaBuilder.IsFloorBuilt(e.Floor))
                    ready.Add(kv.Key);
            }
            foreach (long key in ready)
            {
                DungeonElementStateMsg s = pendingStates[key];
                pendingStates.Remove(key);
                DungeonNet.Apply(Replica.Element(s.id), (DungeonNet.Channel)s.channel, s.state, s.payload);
            }
        }

        /// <summary>Removes the client's copy (a new dungeon replaces it, or the run's scene goes).</summary>
        private void ClearReplica()
        {
            if (buildRoutine != null)
            {
                StopCoroutine(buildRoutine);
                buildRoutine = null;
            }
            pendingFloors.Clear();
            pendingStates.Clear();
            if (replicaBuilder != null)
                replicaBuilder.Teardown();
            replicaBuilder = null;
            if (replicaParent != null)
                Destroy(replicaParent);
            replicaParent = null;
            replicaPool?.Clear();
            replicaPool = null;
            replicaLayout = null;
            replicaProfile = null;
            clientHeader = null;
        }

        /// <summary>Client: asks the server to use <paramref name="element"/> for this machine's player.</summary>
        private bool ClientRequestInteract(DungeonElement element)
        {
            if (IsServerInitialized || !IsClientInitialized || element == null || element.Dungeon != Replica || clientGeneration == 0)
                return false;
            double now = Time.unscaledTimeAsDouble;
            if (now - lastClientInteract < InteractInterval)
                return true;   // just sent one
            lastClientInteract = now;
            ServerInteract(clientGeneration, element.Id);
            return true;
        }

        /// <summary>Client: asks the server for a choice of this machine's player at <paramref name="element"/>.</summary>
        private bool ClientRequestChoice(DungeonElement element, int choice)
        {
            if (IsServerInitialized || !IsClientInitialized || element == null || element.Dungeon != Replica || clientGeneration == 0)
                return false;
            double now = Time.unscaledTimeAsDouble;
            if (now - lastClientInteract < InteractInterval)
                return true;   // just sent one
            lastClientInteract = now;
            ServerChoose(clientGeneration, element.Id, choice);
            return true;
        }

        /// <summary>Client: tells the server this machine's player started or stopped holding Interact on <paramref name="element"/>.</summary>
        private bool ClientRequestHold(DungeonElement element, bool holding)
        {
            if (IsServerInitialized || !IsClientInitialized || element == null || element.Dungeon != Replica || clientGeneration == 0)
                return false;
            ServerHold(clientGeneration, element.Id, holding);
            return true;
        }

        /// <summary>
        /// Puts the dungeon in front of the player's interaction relay (<see cref="global::Player.NetInteractHandler"/>):
        /// a dungeon element goes to its run's relay, anything else to the handler that was there before.
        /// </summary>
        private static void InstallInteractRoute()
        {
            if (interactRoute == null)
                interactRoute = RouteInteract;
            if (global::Player.NetInteractHandler == interactRoute)
                return;
            chainedInteract = global::Player.NetInteractHandler;
            global::Player.NetInteractHandler = interactRoute;
        }

        private static bool RouteInteract(global::Player player, Interactable target)
        {
            if (target != null && DungeonNet.TryRelayInteract(target, player != null ? player.gameObject : null))
                return true;
            Func<global::Player, Interactable, bool> next = chainedInteract;
            return next != null && next != interactRoute && next(player, target);
        }

        // ================================================================== the relay

        /// <summary>Routes <see cref="DungeonNet"/>'s calls to the relay of the element's run scene.</summary>
        private sealed class Relay : DungeonNet.IRelay
        {
            public void PublishState(DungeonElement element, DungeonNet.Channel channel, int state, byte[] payload)
            {
                if (element == null || element.Dungeon == null)
                    return;
                NetDungeonRun r = ForScene(element.Dungeon.gameObject.scene);
                if (r != null)
                    r.ServerPublish(element, channel, state, payload);
            }

            public void Message(DungeonInstance dungeon, string text, bool important)
            {
                if (dungeon == null || string.IsNullOrEmpty(text))
                    return;
                NetDungeonRun r = ForScene(dungeon.gameObject.scene);
                if (r != null && r.IsServerInitialized && r.serverInstance == dungeon)
                    r.RpcMessage(text.Length > 512 ? text.Substring(0, 512) : text, important);
            }

            public bool RequestInteract(DungeonElement element, GameObject player)
            {
                if (element == null || element.Dungeon == null)
                    return false;
                NetDungeonRun r = ForScene(element.Dungeon.gameObject.scene);
                return r != null && r.ClientRequestInteract(element);
            }

            public bool RequestChoice(DungeonElement element, GameObject player, int choice)
            {
                if (element == null || element.Dungeon == null)
                    return false;
                NetDungeonRun r = ForScene(element.Dungeon.gameObject.scene);
                return r != null && r.ClientRequestChoice(element, choice);
            }

            public bool RequestHold(DungeonElement element, GameObject player, bool holding)
            {
                if (element == null || element.Dungeon == null)
                    return false;
                NetDungeonRun r = ForScene(element.Dungeon.gameObject.scene);
                return r != null && r.ClientRequestHold(element, holding);
            }

            public bool IsFloorRevealed(DungeonInstance dungeon, int floor)
            {
                if (dungeon == null)
                    return true;
                NetDungeonRun r = ForScene(dungeon.gameObject.scene);
                if (r == null || !r.IsServerInitialized)
                    return true;   // no relay serves this scene: nothing would ever reveal the floor
                // A dungeon the relay has not taken up yet (it is still being built) has no floor sent yet.
                return r.serverInstance == dungeon && floor >= 0 && floor < r.serverFloors.Count;
            }
        }
    }
}
#endif
