#if FISHNET
using System;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using GameNet.Security;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameNet
{
    /// <summary>
    /// Networks a player's inventory (<see cref="InventoryManager"/>): the server's copy is the truth.
    /// <list type="bullet">
    /// <item>Server to owner: the whole inventory (<see cref="InventorySnapshot"/>) after every change - a burst of changes
    /// is one message, and a slow poll catches changes made without an inventory event (durability, rounds). Only the
    /// owner receives it. Its client shows it without running gameplay.</item>
    /// <item>Owner to server: every inventory action as a request (<see cref="InventoryRequest"/>): drag and drop, split,
    /// turn, hotbar selection, use, quickslots, armor commands, picking items up, opening and closing storages. The server
    /// checks it (ownership, the item still in that slot, alive, range to world objects, how long a pickup was held, rate
    /// limits) and repeats it through the inventory's own code, so every rule applies. Rearranging is shown on the client
    /// at once; the snapshot confirms or corrects it.</item>
    /// <item>Server to everyone watching: what the player holds and wears (<see cref="InventoryAppearance"/>), shown with the
    /// normal equipment visuals on their copies.</item>
    /// <item>Items made at runtime (a forged sword, a worked piece): a client that meets an id it does not know asks the
    /// server for its definition through its own player's inventory, so they show in inventories, on other players, on
    /// the ground and in trades (see NetInventory.Definitions.cs).</item>
    /// </list>
    /// Put it on the player prefab root next to the NetworkObject (the inventory UI must be part of the player prefab).
    /// Offline it does nothing and the inventory works exactly as before.
    /// <para>What the owner's requests cost the server is bounded three ways: <see cref="NetRpcGuard"/> (what a connection may SEND, before anything is looked at), a few finer buckets per player (below), and what the
    /// server sends BACK - the snapshot every request makes due - is limited per connection, not per request: a bucket of snapshots a second per player and the connection's output budget (<see cref="NetPayloadBudget"/>).
    /// "Send the whole inventory again" is not free: it has a bucket of its own and is dropped before it is acknowledged.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public partial class NetInventory : NetworkBehaviour, IInventoryNetBridge
    {
        /// <summary>Seconds a pickup's hold may be shorter than its Pick Up Time (network jitter).</summary>
        public const float HoldTolerance = 0.25f;
        /// <summary>Longest feedback message forwarded to the owner.</summary>
        public const int MaxMessageLength = 200;

        [Tooltip("The inventory to network. Empty = the player's InventoryManager (on this object, its children or its UI).")]
        [SerializeField] private InventoryManager inventory;
        [Tooltip("Shortest time between two inventory snapshots sent to the owner (a burst of changes is one message).")]
        [SerializeField, Range(0f, 0.5f)] private float minSendInterval = 0.05f;
        [Tooltip("Seconds between checks for changes made without an inventory event (durability, rounds loaded).")]
        [SerializeField, Range(0.1f, 5f)] private float pollInterval = 0.5f;
        [Tooltip("Furthest an item may be from the player (server positions) to be picked up, in metres.")]
        [SerializeField, Range(1f, 20f)] private float maxPickupDistance = 6f;
        [Tooltip("Furthest a storage may be from the player to be opened; further away an open storage closes.")]
        [SerializeField, Range(1f, 20f)] private float maxStorageDistance = 6f;

        /// <summary>
        /// The owner's inventory actions: drag and drop, split, turn, hotbar selection, use, quickslots, armor commands, drawn or sheathed. They are button presses and drags; the busiest honest source is the mouse wheel
        /// choosing a hotbar slot (every tick that changes the slot is a request), and the finer bucket below (30 a second, 20 at once) has always been what the server lets one player do - nothing an unmodified client does
        /// goes past it. The guard sits a half above it (45 a second) and holds two seconds of the busiest honest play (60) for requests that queued behind a lag spike. The payload is one item id (<see cref="InventoryNetRules.MaxItemIdLength"/>).
        /// </summary>
        private static readonly RpcId RequestRpc = NetRpcGuard.Define("inventory.request", burst: 60, perSecond: 45, maxPayloadBytes: InventoryNetRules.MaxItemIdLength);

        /// <summary>
        /// Picking up an item, starting to hold the key on one, opening a storage: a press of the interact key each (InventoryManager.cs:1792, 2110), a few a second at the very most. The finer bucket below lets 10 a
        /// second through (6 at once), the guard 15 (12 at once). The payload is an item id and, for an object without a network identity, its scene path (<see cref="InventoryNetRules.MaxPathLength"/>).
        /// </summary>
        private static readonly RpcId WorldRpc = NetRpcGuard.Define("inventory.world", burst: 12, perSecond: 15, maxPayloadBytes: InventoryNetRules.MaxItemIdLength + InventoryNetRules.MaxPathLength);

        /// <summary>Longest "send it all again" a player may make: the owner asks when it spawns (and again if its ownership changes), and never again by itself (nothing calls RequestResync): three at once, one every two seconds.</summary>
        private const int ResyncBurst = 3;
        private const double ResyncPerSecond = 0.5;
        /// <summary>
        /// Snapshots one player may be sent: 20 at once (a second of the fastest the schedule allows), then 8 a second. The schedule (Min Send Interval) already lets a burst of changes be ONE message; this is what bounds the
        /// capture and the send per player when requests - honest drags or a flood of refused ones, each of which makes a snapshot due - keep coming. A snapshot that is not sent now stays due and goes out as soon as there is room.
        /// </summary>
        private const int SnapshotBurst = 20;
        private const double SnapshotsPerSecond = 8;

        private readonly SyncVar<InventoryAppearance> appearance = new SyncVar<InventoryAppearance>();

        // Server
        private InventorySendSchedule schedule = new InventorySendSchedule(0.05f, 0.5f);
        private InventorySnapshot lastSent;
        private uint handledSeq;
        private bool ownerReady;
        private bool serverHooked;
        // Whole milliseconds of the monotonic clock (a float of seconds since the process started loses its fractions after a few weeks); the send schedule is pure float timing, so it gets seconds since this relay started.
        private long nextAppearanceCheckMs;
        private long nextStorageCheckMs;
        private long scheduleOriginMs;
        private GameObject holdTarget;
        private float holdStartedAt;
        // Per player (one set of buckets per inventory: bounded by the players), on the monotonic clock. TokenBucket(capacity, perSecond).
        private readonly TokenBucket requestLimiter = new TokenBucket(20, 30, MonotonicClock.Source);
        private readonly TokenBucket useLimiter = new TokenBucket(4, 8, MonotonicClock.Source);
        private readonly TokenBucket worldLimiter = new TokenBucket(6, 10, MonotonicClock.Source);
        private readonly TokenBucket messageLimiter = new TokenBucket(3, 4, MonotonicClock.Source);
        private readonly TokenBucket resyncLimiter = new TokenBucket(ResyncBurst, ResyncPerSecond, MonotonicClock.Source);
        private readonly TokenBucket snapshotLimiter = new TokenBucket(SnapshotBurst, SnapshotsPerSecond, MonotonicClock.Source);

        // Clients
        private uint sentSeq;
        // The newest acknowledgement any snapshot carried (shown or not) and when the owner last sent a request: if the server has not acknowledged what was sent within StuckSeconds, a request was lost on the way
        // (a gate refused it) and the view would stay frozen, so the owner asks for the inventory again (the Resync bucket on the server allows far more than this ever asks).
        private uint newestAck;
        private double lastRequestAt, nextWatchdogAt;
        private const double StuckSeconds = 3.0;
        private bool remoteDirty;
        private EquipmentVisuals ownerVisuals;

        /// <summary>The inventory this component networks.</summary>
        public InventoryManager Inventory => inventory;

        /// <summary>What the other players see of this inventory.</summary>
        public InventoryAppearance Appearance => appearance.Value;

        private void Awake()
        {
            Resolve();
        }

        private void Resolve()
        {
            if (inventory == null)
                inventory = GetComponentInChildren<InventoryManager>(true);
            if (inventory == null)
                inventory = InventoryManager.For(this);
        }

        // ------------------------------------------------------------------ lifecycle
        public override void OnStartServer()
        {
            base.OnStartServer();
            Resolve();
            schedule = new InventorySendSchedule(minSendInterval, pollInterval);
            scheduleOriginMs = MonotonicClock.NowMs();
            HookServer(true);
            HookServerDefinitions(true);
            UpdateAppearance();
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            HookServer(false); // nothing is replicated any more
            HookServerDefinitions(false);
            // The player leaves: the storage it had open is saved (while its items still exist) and freed for the others.
            if (inventory != null)
                inventory.CloseStorageIf(null);
            ownerReady = false;
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            Resolve();
            appearance.OnChange += OnAppearanceChanged;
            if (!IsServerInitialized)
            {
                SetBridge(true);
                remoteDirty = true;
                HookClientDefinitions(true);
                if (IsOwner)
                    AskForSnapshot();
            }
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            appearance.OnChange -= OnAppearanceChanged;
            HookOwnerVisuals(false);
            HookClientDefinitions(false);
            SetBridge(false);
        }

        public override void OnOwnershipClient(NetworkConnection prevOwner)
        {
            base.OnOwnershipClient(prevOwner);
            if (IsServerInitialized)
                return;
            remoteDirty = true;
            HookClientDefinitions(false);
            HookClientDefinitions(true); // the owner asks the server for unknown runtime items
            if (IsOwner)
                AskForSnapshot();
            else
                HookOwnerVisuals(false);
        }

        private void SetBridge(bool on)
        {
            if (inventory == null)
                return;
            if (on)
                inventory.NetBridge = this;
            else if (ReferenceEquals(inventory.NetBridge, this))
                inventory.NetBridge = null;
        }

        private void AskForSnapshot()
        {
            // The server's first snapshot is sent when the client says it is ready (an RPC before the spawn would be lost).
            if (inventory != null)
                ((IInventoryNetBridge)this).Send(inventory, new InventoryRequest { kind = (byte)InventoryRequestKind.Resync });
        }

        private void HookServer(bool on)
        {
            if (inventory == null || on == serverHooked)
                return;
            serverHooked = on;
            if (on)
            {
                inventory.InventoryChanged += OnServerInventoryChanged;
                inventory.HotbarSelectionChanged += OnServerInventoryChanged;
                inventory.MessageShown += OnServerMessage;
            }
            else
            {
                inventory.InventoryChanged -= OnServerInventoryChanged;
                inventory.HotbarSelectionChanged -= OnServerInventoryChanged;
                inventory.MessageShown -= OnServerMessage;
            }
        }

        private void OnDestroy()
        {
            HookServer(false);
            HookServerDefinitions(false);
            HookClientDefinitions(false);
            HookOwnerVisuals(false);
            SetBridge(false);
        }

        private void Update()
        {
            if (inventory == null)
                return;
            if (IsServerInitialized)
            {
                ServerUpdate();
                return;
            }
            if (!IsClientInitialized)
                return;
            AskAgain();
            if (IsOwner)
            {
                HookOwnerVisuals(true);
                WatchForLostRequests();
            }
            else if (remoteDirty && inventory.ApplyAppearance(appearance.Value))
            {
                remoteDirty = false; // shown once the copy's inventory has built its slots
            }
        }

        /// <summary>The owner sent requests the server never acknowledged: ask for the inventory again (once every few seconds at the most) so that its view is not left behind a request that was lost.</summary>
        private void WatchForLostRequests()
        {
            if (IsServerInitialized || (int)(sentSeq - newestAck) <= 0)
                return;
            double now = Time.unscaledTimeAsDouble;
            if (now - lastRequestAt < StuckSeconds || now < nextWatchdogAt)
                return;
            nextWatchdogAt = now + StuckSeconds;
            AskForSnapshot();
        }

        // ------------------------------------------------------------------ server: sending
        private void ServerUpdate()
        {
            long nowMs = MonotonicClock.NowMs();
            if (nowMs >= nextAppearanceCheckMs)
            {
                nextAppearanceCheckMs = nowMs + 200;
                UpdateAppearance(); // drawn / sheathed changes without an inventory event
            }
            if (nowMs >= nextStorageCheckMs)
            {
                nextStorageCheckMs = nowMs + 500;
                CheckOpenStorage();
            }
            NetworkConnection owner = Owner;
            if (!ownerReady || owner == null || !owner.IsValid || owner.IsLocalClient)
                return; // the host's own player is the server's copy itself
            float now = (nowMs - scheduleOriginMs) * 0.001f;
            switch (schedule.Evaluate(now))
            {
                case InventorySendSchedule.Decision.Send:
                    // What the server sends ONE connection is limited here, not per request: the capture is not even made while the player's snapshots a second are used up (the snapshot stays due).
                    if (snapshotLimiter.TryTake())
                        SendSnapshot(owner, inventory.CaptureSnapshot(handledSeq), now);
                    break;
                case InventorySendSchedule.Decision.Poll:
                    InventorySnapshot s = inventory.CaptureSnapshot(handledSeq);
                    if (lastSent != null && s.SameState(lastSent))
                        schedule.Polled(now);
                    else if (snapshotLimiter.TryTake())
                        SendSnapshot(owner, s, now);
                    else
                        schedule.Polled(now); // no room now: looked at again at the next poll
                    break;
            }
        }

        private void SendSnapshot(NetworkConnection owner, InventorySnapshot s, float now)
        {
            // The connection's output budget (bytes a second for everything the server pushes at one client): over it the snapshot is not sent now, and - the schedule is not told it went - it is due again at the next look.
            if (!NetPayloadBudget.TrySpend(owner, SnapshotBytes(s)))
                return;
            TargetInventorySnapshot(owner, s);
            lastSent = s;
            schedule.Sent(now);
        }

        /// <summary>About what a snapshot takes on the wire (its stacks and texts), for the output budget: every occupied slot is listed, so a full bag costs the most.</summary>
        private static int SnapshotBytes(InventorySnapshot s)
        {
            if (s == null)
                return 0;
            long n = 32 + (s.storageName != null ? s.storageName.Length : 0);
            if (s.quickSlots != null)
                for (int i = 0; i < s.quickSlots.Length; i++)
                    n += 2 + (s.quickSlots[i] != null ? s.quickSlots[i].Length : 0);
            if (s.stacks != null)
                for (int i = 0; i < s.stacks.Length; i++)
                    n += 28 + (s.stacks[i].itemId != null ? s.stacks[i].itemId.Length : 0) + (s.stacks[i].durabilities != null ? 4L * s.stacks[i].durabilities.Length : 0);
            return (int)Math.Min(int.MaxValue / 2, n);
        }

        private void OnServerInventoryChanged()
        {
            schedule.MarkDirty();
            UpdateAppearance();
        }

        private void UpdateAppearance()
        {
            if (!IsServerInitialized || inventory == null)
                return;
            InventoryAppearance a = inventory.CaptureAppearance();
            if (!a.Equals(appearance.Value))
                appearance.Value = a;
        }

        private void OnServerMessage(string text, InventoryFeedback.Kind kind)
        {
            NetworkConnection owner = Owner;
            if (!IsServerInitialized || owner == null || !owner.IsValid || owner.IsLocalClient || string.IsNullOrEmpty(text))
                return;
            if (!messageLimiter.TryTake())
                return;
            TargetInventoryMessage(owner, text.Length > MaxMessageLength ? text.Substring(0, MaxMessageLength) : text, (byte)kind);
        }

        /// <summary>The server closes a storage the player walked away from, can no longer use (dead), or that is gone.</summary>
        private void CheckOpenStorage()
        {
            if (!inventory.IsStorageOpened)
                return;
            bool alive = IsAlive;
            Vector3 at = PlayerPosition;
            Scene scene = PlayerScene;
            float max = maxStorageDistance * maxStorageDistance;
            // ... or that the player may no longer open (a room whose stay ended).
            inventory.CloseStorageIf(s => !alive || !s.isActiveAndEnabled || s.gameObject.scene != scene || (s.transform.position - at).sqrMagnitude > max || s.Denied(inventory) != null);
        }

        // ------------------------------------------------------------------ server: requests
        private void Acknowledge(uint seq)
        {
            // Every request is answered by a snapshot, refused ones too: the client then shows the server's truth.
            ownerReady = true;
            AcknowledgeSeq(seq);
            schedule.MarkDirty();
        }

        /// <summary>
        /// Counts a request as seen WITHOUT making a snapshot due (a field assignment, nothing to flood). The owner's client ignores every snapshot whose acknowledgement is older than the last request it sent, so a request the
        /// gate or a bucket refused before <see cref="Acknowledge"/> would leave its view frozen until the next request that is accepted; this keeps the next snapshot (whatever made it due) showable.
        /// </summary>
        private void AcknowledgeSeq(uint seq)
        {
            if ((int)(seq - handledSeq) > 0)
                handledSeq = seq;
        }

        /// <summary>The size of a request as the guard measures a payload: its item id and its path (the only texts it carries).</summary>
        private static int RequestBytes(in InventoryRequest request) =>
            (request.itemId != null ? request.itemId.Length : 0) + (request.path != null ? request.path.Length : 0);

        [ServerRpc]
        private void CmdInventoryRequest(InventoryRequest request)
        {
            if (!NetRpcGuard.Enter(this, null, RequestRpc, RequestBytes(request)))
            {
                AcknowledgeSeq(request.seq); // refused, but the owner's view must not freeze behind it (see AcknowledgeSeq)
                return;
            }
            if (inventory == null)
                return;
            InventoryRequestKind kind = request.Kind;
            // "Send it all again" is a few bytes in and a whole snapshot out, and an acknowledgement is what makes that snapshot due: it has its own bucket and, over it, it is dropped BEFORE it makes one due
            // (it is still counted as seen, so the owner's view is not frozen by it).
            if (kind == InventoryRequestKind.Resync && !resyncLimiter.TryTake())
            {
                AcknowledgeSeq(request.seq);
                return;
            }
            Acknowledge(request.seq);
            if (!InventoryNetRules.IsWellFormed(request) || IsWorldKind(kind))
                return;
            if (kind != InventoryRequestKind.Resync && !requestLimiter.TryTake())
                return;
            bool use = kind == InventoryRequestKind.UseSelected || kind == InventoryRequestKind.UseItem;
            if (use && !useLimiter.TryTake())
                return;
            if (!IsAlive && !AllowedWhileDead(kind))
                return;
            if (!inventory.ApplyRequest(request, out string reason) && !string.IsNullOrEmpty(reason))
                OnServerMessage(reason, InventoryFeedback.Kind.Warning);
        }

        [ServerRpc]
        private void CmdInventoryWorldRequest(InventoryRequest request, NetworkObject target)
        {
            if (!NetRpcGuard.Enter(this, null, WorldRpc, RequestBytes(request)))
            {
                AcknowledgeSeq(request.seq);
                return;
            }
            if (inventory == null)
                return;
            Acknowledge(request.seq);
            if (!InventoryNetRules.IsWellFormed(request) || !IsWorldKind(request.Kind))
                return;
            if (!worldLimiter.TryTake() || !IsAlive)
                return;
            GameObject go = ResolveTarget(target, request.path);
            if (go == null || go.scene != PlayerScene)
                return;
            switch (request.Kind)
            {
                case InventoryRequestKind.PickupHold:
                    holdTarget = go;
                    holdStartedAt = Time.time;
                    break;
                case InventoryRequestKind.Pickup:
                    ServerPickup(go, request.itemId);
                    break;
                case InventoryRequestKind.OpenStorage:
                    ServerOpenStorage(go);
                    break;
            }
        }

        private static bool IsWorldKind(InventoryRequestKind kind) =>
            kind == InventoryRequestKind.Pickup || kind == InventoryRequestKind.PickupHold || kind == InventoryRequestKind.OpenStorage;

        private static bool AllowedWhileDead(InventoryRequestKind kind) =>
            kind == InventoryRequestKind.SelectHotbar || kind == InventoryRequestKind.CloseStorage || kind == InventoryRequestKind.Resync
            || kind == InventoryRequestKind.SetDrawn || kind == InventoryRequestKind.AssignQuickSlot;

        private GameObject ResolveTarget(NetworkObject target, string path)
        {
            if (target != null)
                return NetObjects.IsSpawned(target) && target != NetworkObject ? target.gameObject : null;
            if (string.IsNullOrEmpty(path))
                return null;
            Transform t = SceneObjectPath.Find(PlayerScene, path);
            // A path names only objects without a network identity of their own (networked ones are sent by reference).
            return t != null && t.GetComponent<NetworkObject>() == null ? t.gameObject : null;
        }

        private void ServerPickup(GameObject go, string expectedItemId)
        {
            ItemPickable p = go.GetComponent<ItemPickable>();
            if (p == null)
                p = go.GetComponentInChildren<ItemPickable>();
            if (p == null || !p.isActiveAndEnabled || p.Taken || p.itemScriptableObject == null)
                return;
            if (!string.IsNullOrEmpty(expectedItemId) && ItemDatabase.Id(p.itemScriptableObject) != expectedItemId)
                return; // it changed meanwhile
            if ((p.transform.position - PlayerPosition).sqrMagnitude > maxPickupDistance * maxPickupDistance)
            {
                OnServerMessage("Too far away to pick that up.", InventoryFeedback.Kind.Info);
                return;
            }
            if (p.InteractionTime > 0f)
            {
                bool heldLongEnough = holdTarget == go && Time.time - holdStartedAt >= p.InteractionTime - HoldTolerance;
                holdTarget = null;
                if (!heldLongEnough)
                    return;
            }
            inventory.ItemPicked(p.gameObject);
        }

        private void ServerOpenStorage(GameObject go)
        {
            Storage storage = go.GetComponent<Storage>();
            if (storage == null)
                storage = go.GetComponentInParent<Storage>();
            if (storage == null)
                storage = go.GetComponentInChildren<Storage>();
            if (storage == null || !storage.isActiveAndEnabled || storage.gameObject.scene != PlayerScene)
                return;
            if ((storage.transform.position - PlayerPosition).sqrMagnitude > maxStorageDistance * maxStorageDistance)
            {
                OnServerMessage("Too far away to open that.", InventoryFeedback.Kind.Info);
                return;
            }
            if (inventory.IsStorageOpened && inventory.OpenedStorage == storage)
                return;
            inventory.TryOpenStorage(storage, out _);
        }

        private bool IsAlive
        {
            get
            {
                CombatEntity e = inventory != null ? inventory.PlayerEntity : null;
                return e == null || e.IsAlive;
            }
        }

        private Vector3 PlayerPosition
        {
            get
            {
                CombatEntity e = inventory != null ? inventory.PlayerEntity : null;
                if (e != null)
                    return e.Position;
                return inventory != null && inventory.Player != null ? inventory.Player.transform.position : transform.position;
            }
        }

        private Scene PlayerScene => inventory != null && inventory.Player != null ? inventory.Player.scene : gameObject.scene;

        // ------------------------------------------------------------------ server: scene items without a network identity
        /// <summary>
        /// A scene item without a network identity was picked up by this player on the server: every client watching the
        /// player removes (or updates) its own copy of that item.
        /// </summary>
        internal void ServerSceneItemTaken(string path, int remaining)
        {
            if (!IsServerInitialized || string.IsNullOrEmpty(path) || path.Length > InventoryNetRules.MaxPathLength)
                return;
            RpcSceneItemTaken(path, remaining);
        }

        [ObserversRpc(ExcludeServer = true)]
        private void RpcSceneItemTaken(string path, int remaining)
        {
            Transform t = SceneObjectPath.Find(gameObject.scene, path);
            ItemPickable p = t != null ? t.GetComponent<ItemPickable>() : null;
            if (p == null || p.GetComponent<NetworkObject>() != null)
                return;
            if (remaining <= 0)
                Destroy(p.gameObject);
            else
                p.quantity = remaining;
        }

        // ------------------------------------------------------------------ clients
        void IInventoryNetBridge.Send(InventoryManager from, InventoryRequest request)
        {
            if (!IsClientInitialized || !IsOwner || IsServerInitialized)
                return;
            request.seq = ++sentSeq;
            lastRequestAt = Time.unscaledTimeAsDouble;
            CmdInventoryRequest(request);
        }

        void IInventoryNetBridge.SendWorld(InventoryManager from, InventoryRequest request, GameObject target)
        {
            if (!IsClientInitialized || !IsOwner || IsServerInitialized || target == null)
                return;
            NetworkObject nob = NetObjects.Of(target);
            // A networked object is named by reference - when the target is that object (not a plain child of it).
            bool byReference = nob != null && NetObjects.IsSpawned(nob) && nob != NetworkObject
                               && (nob.gameObject == target || nob.GetComponent<ItemPickable>() != null || nob.GetComponent<Storage>() != null);
            if (byReference)
            {
                request.path = null;
            }
            else
            {
                nob = null;
                request.path = SceneObjectPath.Of(target.transform);
                if (string.IsNullOrEmpty(request.path) || request.path.Length > InventoryNetRules.MaxPathLength)
                    return;
            }
            request.seq = ++sentSeq;
            lastRequestAt = Time.unscaledTimeAsDouble;
            CmdInventoryWorldRequest(request, nob);
        }

        [TargetRpc]
        private void TargetInventorySnapshot(NetworkConnection conn, InventorySnapshot snapshot)
        {
            if (IsServerInitialized || inventory == null || snapshot == null)
                return;
            if ((int)(snapshot.ack - newestAck) > 0)
                newestAck = snapshot.ack;
            // Sent before the server had our latest request: a newer one is on its way (this one would undo what is shown).
            if (!InventoryNetRules.ShouldApply(snapshot.ack, sentSeq))
                return;
            lastSnapshot = snapshot; // shown again when the definition of a runtime item in it arrives
            inventory.ApplySnapshot(snapshot);
        }

        [TargetRpc]
        private void TargetInventoryMessage(NetworkConnection conn, string text, byte kind)
        {
            if (IsServerInitialized || inventory == null)
                return;
            inventory.ShowMessage(text, kind <= (byte)InventoryFeedback.Kind.Error ? (InventoryFeedback.Kind)kind : InventoryFeedback.Kind.Warning);
        }

        private void OnAppearanceChanged(InventoryAppearance previous, InventoryAppearance next, bool asServer)
        {
            if (asServer || IsServerInitialized)
                return;
            remoteDirty = true; // shown in Update (the copy's inventory may still be building its slots)
        }

        /// <summary>The owner's weapons were drawn or sheathed (its key, or a fight): the server and the others follow.</summary>
        private void HookOwnerVisuals(bool on)
        {
            EquipmentVisuals v = on && inventory != null ? inventory.Visuals : null;
            if (v == ownerVisuals)
                return;
            if (ownerVisuals != null)
                ownerVisuals.DrawnChanged -= OnOwnerDrawnChanged;
            ownerVisuals = v;
            if (ownerVisuals != null)
                ownerVisuals.DrawnChanged += OnOwnerDrawnChanged;
        }

        private void OnOwnerDrawnChanged(bool drawn)
        {
            if (inventory != null && IsOwner && !IsServerInitialized)
                inventory.SendDrawnState(drawn);
        }
    }
}
#endif
