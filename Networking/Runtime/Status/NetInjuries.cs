#if FISHNET
using FishNet.Connection;
using FishNet.Object;
using GameNet.Security;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Networks a character's injuries (<see cref="InjuryController"/>): the server runs every injury rule and sends the
    /// state whenever it changes - at most every Send Interval.
    /// <list type="bullet">
    /// <item>The character's own client gets everything (body-part condition, injuries and illnesses, missing limbs, the
    /// treatment being applied): its Health tab, HUD and screen effects show it, and it uses it for what it predicts
    /// itself (movement limits, the hands).</item>
    /// <item>Everyone else gets what they can see of someone else's body: which limbs are missing and how impaired each
    /// part is (enough to limp, hop and crawl, and to pick up a lost limb) - a few dozen bytes, sent only when that
    /// changes, not on every tick of healing. Turn Share Injuries With Everyone on to send them everything too (a game
    /// where players examine each other).</item>
    /// </list>
    /// The owner's treatments (Health tab, medical items from the hotbar) are sent to the server as requests, checked
    /// there like local ones.
    /// <para>Put it on the player prefab root next to the NetworkObject (Network ▸ Make Selected Networked ▸ Player adds it).
    /// Offline, or with the injury system off, it does nothing.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public class NetInjuries : NetworkBehaviour
    {
        [Tooltip("Least seconds between two state updates while the injuries change (bleeding, healing progress).")]
        [SerializeField, Min(0.05f)] private float sendInterval = 0.25f;
        [Tooltip("Least seconds between two treatment requests of the owner.")]
        [SerializeField, Min(0f)] private float requestInterval = 0.3f;
        [Tooltip("Every client is sent every character's injuries. Off (less traffic): only the character's own client is; the " +
                 "others get the missing limbs and how impaired each part is.")]
        [SerializeField] private bool shareInjuriesWithEveryone = false;

        // The gate in front of every client call (per connection). The numbers follow how often an honest client really sends each call:
        // - state: AskForState runs once when the client starts and once when it becomes the owner (OnStartClient, OnOwnershipClient), so two calls
        //   close together at the very most. It makes the server capture and send a whole injury snapshot (up to 64 KiB), so it has a small bucket
        //   of its own: a burst of 3, then one call every 2 seconds.
        // - treat: a click on a treatment of the Health tab, a medical item of the quick slots or "Stop All Bleeding" (InjuryController.Treatment.cs
        //   RequestTreatment, RequestQuick, TreatAllBleeding): about 2 a second when clicking about, rate 6 is 3 times that.
        //   Strings: a part id is at most StatusReplication.MaxNameLength characters, an item id at most MaxItemIdLength.
        private const int MaxItemIdLength = 128;
        private static readonly RpcId StateRpc = NetRpcGuard.Define("injuries.state", burst: 3, perSecond: 0.5, strikeOnDeny: 0.5);
        private static readonly RpcId TreatRpc = NetRpcGuard.Define("injuries.treat", burst: 8, perSecond: 6, maxPayloadBytes: MaxItemIdLength);

        private InjuryController injuries;
        private int sentVersion = int.MinValue;
        private long nextSendMs;
        // The size of the last snapshot sent to the owner (up to 64 KiB): asked of the output budget BEFORE the next one is captured.
        private int ownerSnapshotBytes;
        // The last accepted request of each kind (monotonic milliseconds, 0 = never): two longs, nothing grows.
        private long lastRequestMs;
        private long lastStateRequestMs;
        private bool requestHooked;
        private bool soundsHooked;
        private byte[] lastPublic;

        private InjuryController Injuries
        {
            get
            {
                if (injuries == null)
                    injuries = GetComponentInChildren<InjuryController>(true);
                return injuries;
            }
        }

        // ------------------------------------------------------------------ server
        public override void OnStartServer()
        {
            base.OnStartServer();
            sentVersion = int.MinValue;
            lastPublic = null;
            HookSounds(true);
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            HookSounds(false);
        }

        /// <summary>The server repeats the sounds of treatments to the clients (it plays them only for itself).</summary>
        private void HookSounds(bool on)
        {
            InjuryController c = Injuries;
            if (c == null || soundsHooked == on)
                return;
            soundsHooked = on;
            if (on) c.ItemSoundPlayed += OnItemSound;
            else c.ItemSoundPlayed -= OnItemSound;
        }

        private void OnItemSound(ItemSO item)
        {
            if (!IsServerInitialized || item == null)
                return;
            string id = ItemDatabase.Id(item);
            if (!string.IsNullOrEmpty(id))
                ObserversItemSound(id);
        }

        /// <summary>A medical item was used on the character: its sound, on every client that sees it.</summary>
        [ObserversRpc(ExcludeServer = true)]
        private void ObserversItemSound(string itemId)
        {
            InjuryController c = Injuries;
            if (c == null || string.IsNullOrEmpty(itemId) || itemId.Length > 128)
                return;
            c.PresentItemSound(ItemDatabase.Item(itemId));
        }

        private void Update()
        {
            if (!IsServerInitialized)
            {
                HookRequests();
                return;
            }
            InjuryController c = Injuries;
            if (c != null && !soundsHooked)
                HookSounds(true); // the controller can appear after the spawn
            long now = MonotonicClock.NowMs();
            if (c == null || c.Version == sentVersion || now < nextSendMs)
                return;
            int previousVersion = sentVersion;
            sentVersion = c.Version;
            nextSendMs = now + (long)(sendInterval * 1000f);
            if (shareInjuriesWithEveryone)
            {
                ObserversInjuries(c.CaptureSnapshot());
                return;
            }
            NetworkConnection owner = Owner;
            if (owner != null && owner.IsActive)
            {
                // The owner's snapshot is up to 64 KiB, so it is charged to the connection's output budget like every other reply a request can make due (a flood of treatments changes the injuries each time). Over
                // budget - by the size of the last one, before anything is captured - nothing is sent and nothing counts as sent: the same pass is tried again a second later.
                byte[] own = ownerSnapshotBytes > 0 && !NetPayloadBudget.CanSpend(owner, ownerSnapshotBytes) ? null : c.CaptureSnapshot();
                if (own != null)
                    ownerSnapshotBytes = own.Length;
                if (own == null || !NetPayloadBudget.TrySpend(owner, own.Length))
                {
                    sentVersion = previousVersion;
                    nextSendMs = now + (long)(NetPayloadBudget.BackoffSeconds * 1000.0);
                    return;
                }
                TargetInjuries(owner, own);
            }
            // What the others may know changes far less often than the injuries heal: sent only when it did.
            byte[] visible = c.CapturePublicSnapshot();
            if (!Same(visible, lastPublic))
            {
                lastPublic = visible;
                ObserversVisibleInjuries(visible);
            }
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }

        /// <summary>The whole injury state, to every client that sees the character (the last one is kept for late joiners).</summary>
        [ObserversRpc(ExcludeServer = true, BufferLast = true)]
        private void ObserversInjuries(byte[] state) => Apply(state);

        /// <summary>What everyone may know of the character's body, to the clients that are not its own (kept for late joiners).</summary>
        [ObserversRpc(ExcludeServer = true, ExcludeOwner = true, BufferLast = true)]
        private void ObserversVisibleInjuries(byte[] state) => Apply(state);

        /// <summary>The whole injury state, to the character's own client.</summary>
        [TargetRpc]
        private void TargetInjuries(NetworkConnection conn, byte[] state) => Apply(state);

        private void Apply(byte[] state)
        {
            InjuryController c = Injuries;
            if (c != null && state != null && state.Length <= 65536)
                c.ApplySnapshot(state);
        }

        /// <summary>
        /// The owner's client asks for the whole state (it just started, or just became the owner): nothing is kept for
        /// it the way the observers' last state is.
        /// </summary>
        [ServerRpc]
        private void ServerRequestState(NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, StateRpc))
                return;
            if (!AllowAfter(ref lastStateRequestMs, 1000))
                return;
            sentVersion = int.MinValue;
            nextSendMs = 0;
        }

        // Per object: at least gapMs between two accepted requests of one kind (true, and the clock moves on, when it is accepted).
        private static bool AllowAfter(ref long lastMs, long gapMs)
        {
            long now = MonotonicClock.NowMs();
            if (lastMs != 0 && now - lastMs < gapMs)
                return false;
            lastMs = now;
            return true;
        }

        // ------------------------------------------------------------------ owner requests
        public override void OnStartClient()
        {
            base.OnStartClient();
            HookRequests();
            AskForState();
        }

        public override void OnOwnershipClient(NetworkConnection prevOwner)
        {
            base.OnOwnershipClient(prevOwner);
            AskForState();
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            if (injuries != null && requestHooked)
                injuries.TreatmentRequest = null;
            requestHooked = false;
        }

        private void AskForState()
        {
            if (IsClientInitialized && IsOwner && !IsServerInitialized)
                ServerRequestState();
        }

        /// <summary>The owner's client copy sends its treatments to the server (the controller may appear after the spawn).</summary>
        private void HookRequests()
        {
            if (requestHooked || !IsClientInitialized || IsServerInitialized || !IsOwner)
                return;
            InjuryController c = Injuries;
            if (c == null)
                return;
            c.TreatmentRequest = SendTreatment;
            requestHooked = true;
        }

        private void SendTreatment(InjuryTreatmentRequest r)
        {
            if (!IsClientInitialized || !IsOwner)
                return;
            ServerTreat(r.partId ?? "", r.injuryUid, r.itemId ?? "", r.treatmentIndex);
        }

        /// <summary>The owner asks for a treatment with a medical item; the server checks everything as for a local player.</summary>
        [ServerRpc]
        private void ServerTreat(string partId, int injuryUid, string itemId, int treatmentIndex, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, TreatRpc, Mathf.Max(partId != null ? partId.Length : 0, itemId != null ? itemId.Length : 0)))
                return;
            InjuryController c = Injuries;
            if (c == null || !c.Settings.enabled)
                return;
            if (!AllowAfter(ref lastRequestMs, (long)(Mathf.Max(0f, requestInterval) * 1000f)))
                return;
            if (partId != null && partId.Length > StatusReplication.MaxNameLength)
                return;
            // The numbers: an injury id is 0 (the part's missing limb) or positive; the index is a position in the item's treatments, or one
            // of the two negative codes (Quick, AllBleeding). Anything else is not something an unmodified client sends.
            if (injuryUid < 0 || treatmentIndex < InjuryTreatmentRequest.AllBleeding)
                return;
            // Treating every bleeding wound names no item; every other request must.
            bool allBleeding = treatmentIndex == InjuryTreatmentRequest.AllBleeding;
            if (!allBleeding && (string.IsNullOrEmpty(itemId) || itemId.Length > MaxItemIdLength))
                return;
            c.ServerHandleRequest(new InjuryTreatmentRequest { partId = partId, injuryUid = injuryUid, itemId = allBleeding ? "" : itemId, treatmentIndex = treatmentIndex });
        }
    }
}
#endif
