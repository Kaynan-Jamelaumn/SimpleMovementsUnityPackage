#if FISHNET
using FishNet.Connection;
using FishNet.Object;
using GameNet.Security;
using RuneMagic;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Networks a rune user's soul (<see cref="RuneSoul"/>): the server runs every soul rule (damage, recovery, meditation,
    /// rituals, collapse, absorbing and releasing runes, magical energy, saving) and sends the soul's view to the player's
    /// owner only, whenever it changes - at most every Send Interval - and the absorbed runes when they change. Other
    /// players never learn them (decision D18). The owner's client shows them (the HUD's Soul gauge, the Rune Soul window,
    /// the meditation screen, the debug panel) and sends its requests (meditate, absorb, release, give energy) to the
    /// server, which checks them again (after the shared gate, <see cref="NetRpcGuard"/>). What the server sends back is
    /// capped per connection too (<see cref="NetPayloadBudget"/>): a request that makes a big view change cannot be repeated into a flood.
    /// <para>Put it on the player prefab root next to the NetworkObject (Network ▸ Make Selected Networked ▸ Player adds it).
    /// Offline it does nothing. Players that are not rune users send nothing.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public class NetRuneMagic : NetworkBehaviour, IRuneMagicNet
    {
        [Tooltip("Least seconds between two soul updates while the soul changes (recovery, meditation progress).")]
        [SerializeField, Min(0.05f)] private float sendInterval = 0.25f;
        [Tooltip("Requests the owner may send per second (sustained) and at once (burst); more are dropped.")]
        [SerializeField, Min(0.5f)] private float requestsPerSecond = 4f;
        [SerializeField, Min(1)] private int requestBurst = 6;

        // The gate in front of the client's call (per connection); requestsPerSecond / requestBurst above are the finer rule of this soul. Every request
        // is one click of the rune windows, a key of the spelling system or a minigame result (RuneSoul.Runes.cs Send), so a hand makes about
        // 4 a second at the very most (the defaults above say 4 and 6): rate 12 is 3 times that, the burst of 12 is two seconds of 6.
        // The text is a rune item id or instance id (RuneNetLimits.MaxRequestText), a spelling pool or result, or a synthesis request as JSON:
        // the largest an honest client sends is RuneNetLimits.MaxSynthesisRequestText, and the handler narrows it per kind.
        private static readonly RpcId RequestRpc = NetRpcGuard.Define("runes.request", burst: 12, perSecond: 12, maxPayloadBytes: RuneNetLimits.MaxSynthesisRequestText);

        /// <summary>Largest magnitude of a request's amount that reaches the soul rules (energy, a page, a slot, an option): the rules clamp further.</summary>
        private const float MaxRequestAmount = 1000000f;

        private RuneSoul soul;
        private int sentVersion = int.MinValue;
        private int sentRunesVersion = int.MinValue;
        private int sentDiscoveryVersion = int.MinValue;
        private int sentSpellingVersion = int.MinValue;
        private int sentGrimoireVersion = int.MinValue;
        private int sentEnergyVersion = int.MinValue;
        private long nextSendMs;
        // What the last pass weighed (the characters of its JSON): asked of the output budget BEFORE the next one is built.
        private long lastPassBytes;
        // Made on first use and again for a new owner (the soul's own rules are finer than the gate, see above).
        private TokenBucket requests;

        private TokenBucket Requests => requests ?? (requests = new TokenBucket(Mathf.Max(1, requestBurst), Mathf.Max(0.5f, requestsPerSecond), MonotonicClock.Source));

        private RuneSoul Soul
        {
            get
            {
                if (soul == null)
                    soul = GetComponentInChildren<RuneSoul>(true);
                return soul;
            }
        }

        // ------------------------------------------------------------------ server
        public override void OnStartServer()
        {
            base.OnStartServer();
            sentVersion = int.MinValue;
            sentRunesVersion = int.MinValue;
            sentDiscoveryVersion = int.MinValue;
            sentSpellingVersion = int.MinValue;
            sentGrimoireVersion = int.MinValue;
            sentEnergyVersion = int.MinValue;
            requests = null;
            lastPassBytes = 0;
        }

        public override void OnOwnershipServer(NetworkConnection prevOwner)
        {
            base.OnOwnershipServer(prevOwner);
            sentVersion = int.MinValue; // a new owner gets the whole view and the runes
            sentRunesVersion = int.MinValue;
            sentDiscoveryVersion = int.MinValue;
            sentSpellingVersion = int.MinValue;
            sentGrimoireVersion = int.MinValue;
            sentEnergyVersion = int.MinValue;
            requests = null;
            lastPassBytes = 0;
        }

        private void Update()
        {
            if (!IsServerInitialized)
                return;
            RuneSoul s = Soul;
            NetworkConnection owner = Owner;
            long now = MonotonicClock.NowMs();
            if (s == null || owner == null || !owner.IsActive || now < nextSendMs)
                return;
            // The versions as they are now: a view counts as sent only once it really goes out (below).
            int version = s.Version, runesVersion = s.StructureVersion, energyVersion = s.EnergyVersion;
            int discoveryVersion = s.DiscoveryVersion, spellingVersion = s.SpellingVersion, grimoireVersion = s.GrimoireVersion;
            // The whole rune list goes when runes were gained, lost or changed; when only energy changed (a cast, giving energy, an imprint)
            // just the energies go.
            bool viewChanged = version != sentVersion, runesChanged = runesVersion != sentRunesVersion;
            bool energyChanged = !runesChanged && energyVersion != sentEnergyVersion;
            bool discoveryChanged = discoveryVersion != sentDiscoveryVersion;
            bool spellingChanged = spellingVersion != sentSpellingVersion;
            bool grimoireChanged = grimoireVersion != sentGrimoireVersion;
            if (!viewChanged && !runesChanged && !energyChanged && !discoveryChanged && !spellingChanged && !grimoireChanged)
                return;
            nextSendMs = now + (long)(sendInterval * 1000f);
            if (owner.IsLocalClient)
            {
                // the host's own player reads the server's soul directly
                MarkSent(version, runesVersion, energyVersion, discoveryVersion, spellingVersion, grimoireVersion);
                return;
            }
            // A pass is up to six JSON strings: over the owner's output budget by what the last pass weighed, none of them is built, and the owner is left alone for a while instead of paying for the build at every interval.
            if (lastPassBytes > 0 && !NetPayloadBudget.CanSpend(owner, (int)System.Math.Min(lastPassBytes, int.MaxValue)))
            {
                nextSendMs = now + (long)(NetPayloadBudget.BackoffSeconds * 1000.0);
                return;
            }
            string runes = runesChanged ? JsonUtility.ToJson(s.BuildRuneList()) : null;
            string energies = energyChanged ? JsonUtility.ToJson(s.BuildEnergyView()) : null;
            string view = viewChanged ? JsonUtility.ToJson(s.View) : null;
            // The discovery view holds no secret (no concept, no answer): it is the only thing of a discovery that is sent.
            string discovery = discoveryChanged ? JsonUtility.ToJson(s.DiscoveryView) : null;
            // The owner's key sequence (the letters it must press and how it ended): nobody else's.
            string spelling = spellingChanged ? JsonUtility.ToJson(s.SpellingView) : null;
            // The grimoire the owner has open (its pages, nothing of the soul): to the one who holds it and asked.
            string grimoire = grimoireChanged ? JsonUtility.ToJson(s.GrimoireView) : null;
            // One payment for the whole pass from the owner's output budget (the characters of the JSON are its bytes: ids and numbers). Over budget:
            // nothing goes and nothing is marked as sent, so the same pass is tried again after the next interval; the budget takes at most its
            // whole burst for one pass, so even the largest views (RuneNetLimits.Max*Length) can go out once it is full.
            long bytes = (long)Length(runes) + Length(energies) + Length(view) + Length(discovery) + Length(spelling) + Length(grimoire);
            lastPassBytes = bytes;
            if (!NetPayloadBudget.TrySpend(owner, (int)System.Math.Min(bytes, int.MaxValue)))
            {
                nextSendMs = now + (long)(NetPayloadBudget.BackoffSeconds * 1000.0);
                return;
            }
            MarkSent(version, runesVersion, energyVersion, discoveryVersion, spellingVersion, grimoireVersion);
            // The runes first, so the view that names their version finds them.
            if (runes != null)
                TargetRuneList(owner, runes);
            else if (energies != null)
                TargetRuneEnergies(owner, energies);
            if (view != null)
                TargetSoulView(owner, view);
            if (discovery != null)
                TargetDiscoveryView(owner, discovery);
            if (spelling != null)
                TargetSpellingView(owner, spelling);
            if (grimoire != null)
                TargetGrimoireView(owner, grimoire);
        }

        private static int Length(string text) => text != null ? text.Length : 0;

        private void MarkSent(int version, int runesVersion, int energyVersion, int discoveryVersion, int spellingVersion, int grimoireVersion)
        {
            sentVersion = version;
            sentRunesVersion = runesVersion;
            sentEnergyVersion = energyVersion;
            sentDiscoveryVersion = discoveryVersion;
            sentSpellingVersion = spellingVersion;
            sentGrimoireVersion = grimoireVersion;
        }

        /// <summary>The grimoire the owner has open (pages and their prints), to the owner only.</summary>
        [TargetRpc]
        private void TargetGrimoireView(NetworkConnection conn, string json)
        {
            if (IsServerInitialized || string.IsNullOrEmpty(json) || json.Length > RuneNetLimits.MaxGrimoireViewLength)
                return;
            RuneSoul s = Soul;
            if (s == null)
                { s = soul = gameObject.AddComponent<RuneSoul>(); Hook(); }
            GrimoireView v;
            try { v = JsonUtility.FromJson<GrimoireView>(json); }
            catch (System.ArgumentException) { return; }
            s.ApplyReplicatedGrimoire(v);
        }

        /// <summary>The owner's Spelling System sequence (letters, windows, result), to the owner only.</summary>
        [TargetRpc]
        private void TargetSpellingView(NetworkConnection conn, string json)
        {
            if (IsServerInitialized || string.IsNullOrEmpty(json) || json.Length > RuneNetLimits.MaxSpellingViewLength)
                return;
            RuneSoul s = Soul;
            if (s == null)
                { s = soul = gameObject.AddComponent<RuneSoul>(); Hook(); }
            SpellingView v;
            try { v = JsonUtility.FromJson<SpellingView>(json); }
            catch (System.ArgumentException) { return; }
            s.ApplyReplicatedSpelling(v);
        }

        /// <summary>The discovery in progress (minigame or riddle, never the answer), to the owner only.</summary>
        [TargetRpc]
        private void TargetDiscoveryView(NetworkConnection conn, string json)
        {
            if (IsServerInitialized || string.IsNullOrEmpty(json) || json.Length > RuneNetLimits.MaxDiscoveryViewLength)
                return;
            RuneSoul s = Soul;
            if (s == null)
                { s = soul = gameObject.AddComponent<RuneSoul>(); Hook(); }
            DiscoveryView v;
            try { v = JsonUtility.FromJson<DiscoveryView>(json); }
            catch (System.ArgumentException) { return; }
            s.ApplyReplicatedDiscovery(v);
        }

        /// <summary>The energy of the absorbed runes, to the owner only (when only energy changed).</summary>
        [TargetRpc]
        private void TargetRuneEnergies(NetworkConnection conn, string json)
        {
            if (IsServerInitialized || string.IsNullOrEmpty(json) || json.Length > RuneNetLimits.MaxRuneEnergiesLength)
                return;
            RuneSoul s = Soul;
            if (s == null)
                return; // no list has arrived yet: the full list will
            RuneEnergyView v;
            try { v = JsonUtility.FromJson<RuneEnergyView>(json); }
            catch (System.ArgumentException) { return; }
            s.ApplyReplicatedEnergies(v);
        }

        /// <summary>The absorbed runes and the concept knowledge, to the owner only (when they change).</summary>
        [TargetRpc]
        private void TargetRuneList(NetworkConnection conn, string json)
        {
            if (IsServerInitialized || string.IsNullOrEmpty(json) || json.Length > RuneNetLimits.MaxRuneListLength)
                return;
            RuneSoul s = Soul;
            if (s == null)
                { s = soul = gameObject.AddComponent<RuneSoul>(); Hook(); }
            RuneListView v;
            try { v = JsonUtility.FromJson<RuneListView>(json); }
            catch (System.ArgumentException) { return; }
            s.ApplyReplicatedRunes(v);
        }

        /// <summary>The soul's view, to the owner only.</summary>
        [TargetRpc]
        private void TargetSoulView(NetworkConnection conn, string json)
        {
            if (IsServerInitialized || string.IsNullOrEmpty(json) || json.Length > RuneNetLimits.MaxViewLength)
                return;
            RuneSoul s = Soul;
            if (s == null)
                { s = soul = gameObject.AddComponent<RuneSoul>(); Hook(); } // the prefab lacks it: the server added one there
            RuneSoulView v;
            try { v = JsonUtility.FromJson<RuneSoulView>(json); }
            catch (System.ArgumentException) { return; }
            s.ApplyReplicatedView(v);
        }

        // ------------------------------------------------------------------ owner requests
        public override void OnStartClient()
        {
            base.OnStartClient();
            Hook();
        }

        public override void OnOwnershipClient(NetworkConnection prevOwner)
        {
            base.OnOwnershipClient(prevOwner);
            Hook();
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            RuneSoul s = Soul;
            if (s != null && ReferenceEquals(s.Net, this))
                s.Net = null;
        }

        /// <summary>The owner's client copy sends its soul requests to the server (not the host: its rules run directly).</summary>
        private void Hook()
        {
            RuneSoul s = Soul;
            if (s == null)
                return;
            if (IsOwner && !IsServerInitialized) s.Net = this;
            else if (ReferenceEquals(s.Net, this)) s.Net = null;
        }

        bool IRuneMagicNet.Send(RuneSoulRequest request)
        {
            if (!IsClientInitialized || !IsOwner || request.kind == RuneRequestKind.None)
                return false;
            string text = request.text ?? "";
            if (text.Length > RuneNetLimits.MaxTextFor(request.kind))
                return false;
            ServerSoulRequest((byte)request.kind, request.seq, request.flag, text, request.amount);
            return true;
        }

        /// <summary>A request of the owner; the server checks everything as for a local player.</summary>
        [ServerRpc]
        private void ServerSoulRequest(byte kind, uint seq, bool flag, string text, float amount, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, RequestRpc, text != null ? text.Length : 0))
                return;
            if (!Requests.TryTake())
                return;
            RuneSoul s = Soul;
            if (s == null || kind == (byte)RuneRequestKind.None || kind > (byte)RuneNetLimits.LastKind)
                return;
            if (text != null && text.Length > RuneNetLimits.MaxTextFor((RuneRequestKind)kind))
                return;
            // The amount is an energy, a page, a slot or an option: not a number, or a huge one, is nothing an honest client sends.
            if (float.IsNaN(amount) || float.IsInfinity(amount))
                amount = 0f;
            else
                amount = Mathf.Clamp(amount, -MaxRequestAmount, MaxRequestAmount);
            s.ServerHandleRequest(new RuneSoulRequest { kind = (RuneRequestKind)kind, seq = seq, flag = flag, text = text ?? "", amount = amount });
        }
    }
}
#endif
