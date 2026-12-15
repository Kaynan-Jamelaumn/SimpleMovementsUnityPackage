#if FISHNET
using System;
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using GameNet.Security;
using HubWorld;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Makes a <see cref="HarvestableCreature"/> part of a network session, with the server deciding everything. Put it on
    /// the mob prefab next to the creature (Tools ▸ SimpleMovements ▸ Harvesting ▸ Make Selected Mob Harvestable, and
    /// Make Selected Prefab Networked ▸ Mob for a harvestable mob, add it).
    /// <list type="bullet">
    /// <item><b>The server keeps the body</b>: where the hits landed, the carcass, every harvest. Its carcass goes to every
    /// client watching the mob after each change (and now and then, to set their clocks right); the copies spoil on their
    /// own in between.</item>
    /// <item><b>Harvesting</b> is an interaction (relayed by the player's <see cref="NetInteractor"/>): the server opens the
    /// carcass window on the player's screen and sends their skills. Starting a material asks the server, which plans the
    /// work from its own carcass, the player's tools and skills, and sends the plan back: the player's hands play exactly
    /// that plan. What the minigames measured comes back and is held to the plan (<see cref="HarvestRequestGuard"/>)
    /// before the server works out the pieces, gives them and sends the report.</item>
    /// <item>A player who walks away, dies or leaves frees what they were working on.</item>
    /// </list>
    /// Offline it does nothing.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(HarvestableCreature))]
    public class NetCarcass : NetworkBehaviour, IHarvestNet
    {
        /// <summary>Longest message sent to a client.</summary>
        public const int MaxMessageLength = 200;
        /// <summary>Largest harvest result a client may send (bytes, unpacked).</summary>
        public const int MaxResultSize = 256 * 1024;
        private const int MaxResultParts = 8;
        private const int MaxIdLength = 64;
        private const int MaxUnits = 256;
        /// <summary>The largest piece index a request may name (indices count from 0 within one carcass; nothing real is anywhere near this).</summary>
        private const int MaxUnitIndex = 65535;
        /// <summary>A carcass has a handful of workers (one lock per material): this many clients may have work planned or a result half received on it at once; nobody is evicted to make room.</summary>
        private const int MaxWorkers = 32;
        /// <summary>Clients whose limiter state is kept per mob (the least recently used are forgotten).</summary>
        private const int MaxTrackedClients = 128;
        /// <summary>A plan that was never finished is forgotten after this long (the lock on the carcass lasts 600 s).</summary>
        private const long PlanKeepMs = 11 * 60 * 1000;
        /// <summary>Metres within which a client counts as watching the mob and may be sent its carcass on request: the farthest the realm observer can show a mob (<see cref="RealmObserverCondition.MaxObservedDistance"/>, 140 m by default) and a little more.</summary>
        private const float AskRange = RealmObserverCondition.MaxObservedDistance + 10f;
        private const byte CarcassData = 0, PlanData = 1, ReportData = 2, SkillsData = 3;

        // The guard's numbers. The harvest window does ONE thing at a time and waits for its answer before the next (HarvestWindow.cs:478-500 a start waits for the plan, 527-550 a result for the report, 574-581 a
        // hide strip for its report), and a task is several seconds of minigames, so an honest client sends about one call a second at the very most. These are about three times that, with room for the window
        // closing (a release and a cancel together) and for calls the network delivered together after a stall. They are PER CONNECTION across every mob; each mob keeps its own finer per-client interval below.
        private static readonly RpcId CarcassRpc = NetRpcGuard.Define("carcass.get", burst: 60, perSecond: 12); // a client asks at most every 5 s PER MOB (Update, below), and only for a mob that died where it looks and whose carcass has not come: a battlefield of 60 deaths in a lag spike asks 60 at once, then 12 a second
        private static readonly RpcId BeginRpc = NetRpcGuard.Define("carcass.begin", burst: 6, perSecond: 3, maxPayloadBytes: MaxIdLength + MaxUnits * sizeof(int));
        private static readonly RpcId CancelRpc = NetRpcGuard.Define("carcass.cancel", burst: 6, perSecond: 3, maxPayloadBytes: MaxIdLength);
        private static readonly RpcId StripRpc = NetRpcGuard.Define("carcass.strip", burst: 4, perSecond: 2);
        private static readonly RpcId ReleaseRpc = NetRpcGuard.Define("carcass.release", burst: 6, perSecond: 3);
        // A result goes as up to 8 parts of at most 48 KiB, all in the same frame (IHarvestNet.SendSubmit, below), and a task takes several seconds: the burst is two whole results, the rate one whole result a second.
        private static readonly RpcId ResultRpc = NetRpcGuard.Define("carcass.result", burst: 2 * MaxResultParts, perSecond: MaxResultParts, maxPayloadBytes: NetPayload.MaxPart);

        /// <summary>
        /// The fastest the whole carcass is broadcast to everyone who watches it, whatever the inspector says. A start and a cancel from one worker each change the carcass (a lock), so a modified client in reach could make
        /// the server send the whole carcass to every observer as often as the interval allows: at one second that is one broadcast a second per carcass, however many calls come in.
        /// </summary>
        public const float MinSendInterval = 1f;

        [Tooltip("Least seconds between two carcass updates sent to the clients (changes in between go together). Never less than 1: a request can make the server send the whole carcass to everyone who watches it.")]
        [SerializeField, Range(1f, 5f)] private float sendInterval = 1f;
        [Tooltip("Metres a player may be beyond the carcass's reach (server positions) and still work on it.")]
        [SerializeField, Range(0f, 5f)] private float rangeTolerance = 1.5f;

        private HarvestableCreature creature;

        // Server
        private bool dirty;
        private double nextSend, nextWatch;
        private int transfer;
        // Per mob and client (by client id): bounded and least-recently-used, nothing here clears itself when it grows.
        private KeyedRateLimiter<int> askLimiter, beginLimiter, stripLimiter, releaseLimiter;
        /// <summary>The clients the server planned work for on this carcass and that have not finished or cancelled it: only they may send a result, and only they get anything kept for them.</summary>
        private readonly Dictionary<int, long> planned = new Dictionary<int, long>();
        /// <summary>The parts of results being received: only for planned clients in reach, at most <see cref="MaxWorkers"/>, released when the result is whole, when the work ends and when the client leaves.</summary>
        private readonly Dictionary<int, NetPayloadAssembler> resultParts = new Dictionary<int, NetPayloadAssembler>();
        private readonly List<int> lockers = new List<int>();
        private readonly List<int> scratch = new List<int>();

        // Clients
        private readonly NetPayloadAssembler observerParts = new NetPayloadAssembler();
        private readonly NetPayloadAssembler targetParts = new NetPayloadAssembler();
        private bool openWhenReady;
        private int sentResults;
        private float deadSince = -1f, askAgainAt;

        private HarvestableCreature Creature => creature != null ? creature : (creature = GetComponent<HarvestableCreature>());

        public bool RunsRules => IsServerInitialized; // not "IsServer": Fish-Net's NetworkBehaviour already has one

        // ------------------------------------------------------------------ lifecycle
        public override void OnStartServer()
        {
            base.OnStartServer();
            Creature.Net = this;
            dirty = creature.IsCarcass;
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            if (creature != null && ReferenceEquals(creature.Net, this))
                creature.Net = null;
            askLimiter = beginLimiter = stripLimiter = releaseLimiter = null;
            planned.Clear();
            resultParts.Clear();
        }

        /// <summary>The per-client intervals: a carcass is asked for once a second, a start and a release every 0.2 s, a hide strip once a second. Made on first use (a world has hundreds of mobs and few ask).</summary>
        private void EnsureLimiters()
        {
            if (askLimiter != null) return;
            askLimiter = new KeyedRateLimiter<int>(1, 1.0, MaxTrackedClients, MonotonicClock.Source);
            beginLimiter = new KeyedRateLimiter<int>(1, 5.0, MaxTrackedClients, MonotonicClock.Source);
            stripLimiter = new KeyedRateLimiter<int>(1, 1.0, MaxTrackedClients, MonotonicClock.Source);
            releaseLimiter = new KeyedRateLimiter<int>(1, 5.0, MaxTrackedClients, MonotonicClock.Source);
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (IsServerInitialized)
                return; // the host runs the rules itself
            Creature.Net = this;
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            if (IsServerInitialized || creature == null)
                return;
            HarvestWindow.Close(creature);
            if (ReferenceEquals(creature.Net, this))
                creature.Net = null;
            openWhenReady = false;
        }

        /// <summary>A client that starts watching the mob after it died gets its carcass.</summary>
        public override void OnSpawnServer(NetworkConnection connection)
        {
            base.OnSpawnServer(connection);
            if (connection != null && !connection.IsLocalClient && Creature.IsCarcass)
                SendText(CarcassData, creature.ExportCarcass(), connection);
        }

        // ------------------------------------------------------------------ server: the carcass for everyone
        void IHarvestNet.CarcassChanged()
        {
            if (IsServerInitialized)
                dirty = true;
        }

        private void LateUpdate()
        {
            if (!IsServerInitialized)
                return;
            double now = Time.unscaledTimeAsDouble;
            if (dirty && now >= nextSend)
            {
                dirty = false;
                nextSend = now + Math.Max(sendInterval, MinSendInterval);
                SendText(CarcassData, Creature.ExportCarcass(), null);
            }
            if (now >= nextWatch)
            {
                nextWatch = now + 1.0;
                WatchWorkers();
            }
        }

        /// <summary>
        /// Sends text in parts: to everyone watching (<paramref name="to"/> null: the server's own broadcast, throttled by Send Interval) or to one client. A reply to ONE client is charged to that connection's output
        /// budget (<see cref="NetPayloadBudget"/>): over it the reply is dropped, never queued (the client asks again, or its window times out).
        /// </summary>
        private void SendText(byte kind, string json, NetworkConnection to)
        {
            byte[] packed = NetPayload.Pack(json ?? "");
            if (to != null && !NetPayloadBudget.TrySpend(to, packed.Length))
                return;
            List<byte[]> parts = NetPayload.Split(packed);
            int id = ++transfer;
            for (int i = 0; i < parts.Count; i++)
            {
                if (to == null)
                    ObserversData(kind, id, (short)i, (short)parts.Count, parts[i]);
                else
                    TargetData(to, kind, id, (short)i, (short)parts.Count, parts[i]);
            }
        }

        /// <summary>Remote players working on the carcass who walked away, died or left: what they held is free again.</summary>
        private void WatchWorkers()
        {
            ForgetGoneWorkers();
            HarvestCarcass k = Creature.Carcass;
            if (k == null || k.locks.Count == 0)
                return;
            lockers.Clear();
            foreach (HarvestLock l in k.locks)
                if (!lockers.Contains(l.player))
                    lockers.Add(l.player);
            foreach (int key in lockers)
            {
                CombatEntity p = PlayerIds.Find(key);
                if (p != null && CardTable.IsLocalPlayer(p))
                    continue; // the host's own player: its window watches itself
                NetworkConnection conn = p != null ? NetObjects.OwnerOf(p) : null;
                if (p != null && conn != null && conn.IsActive && p.isActiveAndEnabled && p.IsAlive && InReach(p))
                    continue;
                creature.Release(key);
                if (conn != null)
                    ForgetWorker(conn.ClientId);
                if (conn != null && conn.IsActive && !conn.IsLocalClient)
                    TargetClose(conn);
            }
        }

        /// <summary>What was kept for a client here (a plan, the parts of a result) is released.</summary>
        private void ForgetWorker(int clientId)
        {
            planned.Remove(clientId);
            resultParts.Remove(clientId);
        }

        /// <summary>Plans that never ended and clients that left: what was kept for them is released (called every second).</summary>
        private void ForgetGoneWorkers()
        {
            if (planned.Count == 0 && resultParts.Count == 0)
                return;
            long now = MonotonicClock.NowMs();
            scratch.Clear();
            foreach (KeyValuePair<int, long> kv in planned)
                if (now - kv.Value > PlanKeepMs || !IsConnected(kv.Key))
                    scratch.Add(kv.Key);
            foreach (int clientId in resultParts.Keys)
                if (!planned.ContainsKey(clientId))
                    scratch.Add(clientId);
            foreach (int clientId in scratch)
                ForgetWorker(clientId);
            scratch.Clear();
        }

        private static bool IsConnected(int clientId)
        {
            NetSession session = NetSession.Instance;
            return session != null && session.Manager != null && session.Manager.ServerManager.Clients.TryGetValue(clientId, out NetworkConnection c) && c != null && c.IsActive;
        }

        /// <summary>The server planned work for this client here: from now on it may send the result (a handful of workers at most; a carcass never makes room by evicting one).</summary>
        private void NotePlanned(int clientId)
        {
            if (planned.ContainsKey(clientId) || planned.Count < MaxWorkers)
                planned[clientId] = MonotonicClock.NowMs();
        }

        private bool InReach(CombatEntity player)
        {
            HarvestableCreature c = Creature;
            if (player == null || player.gameObject.scene != c.gameObject.scene)
                return false;
            Vector3 a = c.InteractionPoint.position, b = player.Position;
            a.y = b.y = 0f;
            float reach = c.InteractionRange * 1.6f + 0.5f + rangeTolerance;
            return (a - b).sqrMagnitude <= reach * reach;
        }

        // ------------------------------------------------------------------ server: to one player
        private NetworkConnection RemoteOf(CombatEntity player)
        {
            if (!IsServerInitialized || player == null)
                return null;
            NetworkConnection conn = NetObjects.OwnerOf(player);
            return conn != null && conn.IsActive && !conn.IsLocalClient ? conn : null;
        }

        bool IHarvestNet.Open(CombatEntity player)
        {
            NetworkConnection conn = RemoteOf(player);
            if (conn == null || !Creature.IsCarcass)
                return false;
            SendText(CarcassData, creature.ExportCarcass(), conn);
            TargetOpen(conn);
            return true;
        }

        void IHarvestNet.SendPlan(CombatEntity player, HarvestPlan plan)
        {
            NetworkConnection conn = RemoteOf(player);
            if (conn == null || plan == null)
                return;
            NotePlanned(conn.ClientId); // work was planned (and the carcass locked) for this client: it may now send the result
            SendText(PlanData, JsonUtility.ToJson(plan), conn);
        }

        void IHarvestNet.SendReport(CombatEntity player, HarvestReport report)
        {
            NetworkConnection conn = RemoteOf(player);
            if (conn != null && report != null)
                SendText(ReportData, report.ToJson(), conn);
        }

        void IHarvestNet.SendSkills(CombatEntity player, string json)
        {
            NetworkConnection conn = RemoteOf(player);
            if (conn != null && !string.IsNullOrEmpty(json))
                SendText(SkillsData, json, conn);
        }

        void IHarvestNet.Tell(CombatEntity player, string text)
        {
            NetworkConnection conn = RemoteOf(player);
            if (conn != null && !string.IsNullOrEmpty(text))
                TargetMessage(conn, Clip(text));
        }

        private static string Clip(string text) => text.Length > MaxMessageLength ? text.Substring(0, MaxMessageLength) : text;

        // ------------------------------------------------------------------ server: requests
        /// <summary>
        /// The player behind a request, alive and by the carcass; null otherwise (<paramref name="player"/> is still the
        /// connection's player when there is one, and <paramref name="why"/> says what is wrong).
        /// </summary>
        private CombatEntity Worker(NetworkConnection conn, out CombatEntity player, out string why)
        {
            why = "";
            player = conn != null && conn.IsActive ? NetObjects.PlayerOf(conn) : null;
            if (player == null)
                return null;
            if (!player.IsAlive)
                why = "You cannot work on it now.";
            else if (!Creature.IsCarcass)
                why = "There is nothing to harvest.";
            else if (!InReach(player))
                why = "Too far away to work on it.";
            return why.Length == 0 ? player : null;
        }

        /// <summary>Tells a remote player their request was refused (their window is waiting for an answer).</summary>
        private void Refuse(CombatEntity player, string material, string why, string what = "the work")
        {
            HarvestMaterial m = Creature.Anatomy?.Material(material);
            ((IHarvestNet)this).SendReport(player, HarvestReport.Refused(material ?? "", m != null ? m.Name : what, why));
        }

        private static bool ValidId(string id) => !string.IsNullOrEmpty(id) && id.Length <= MaxIdLength;

        /// <summary>
        /// Is <paramref name="player"/> where a client that sees this mob can be: in its realm and scene and within <see cref="AskRange"/> metres? The whole carcass is only sent to such a player (what the mob's
        /// observers have been sent already, again): a stranger far away, or in another realm, is answered nothing.
        /// </summary>
        private bool IsWatching(CombatEntity player)
        {
            HarvestableCreature c = Creature;
            if (player == null || c == null || c.Entity == null)
                return false;
            if (CombatRules.AreSeparated(player, c.Entity) || player.gameObject.scene != c.gameObject.scene)
                return false;
            Vector3 a = c.transform.position, b = player.Position;
            a.y = b.y = 0f;
            return (a - b).sqrMagnitude <= AskRange * AskRange;
        }

        [ServerRpc(RequireOwnership = false)]
        private void ServerCarcass(NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, CarcassRpc))
                return;
            // The carcass goes only to a player where the mob can be seen, and to one client once a second at the most: not a request any stranger can make this mob answer with its whole body.
            if (!IsWatching(NetObjects.PlayerOf(conn)))
                return;
            EnsureLimiters();
            if (!askLimiter.TryTake(conn.ClientId))
                return;
            SendText(CarcassData, Creature.ExportCarcass(), conn);
        }

        [ServerRpc(RequireOwnership = false)]
        private void ServerBegin(string material, int[] units, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, BeginRpc, (material != null ? material.Length : 0) + (units != null ? units.Length * sizeof(int) : 0)))
                return;
            if (!ValidId(material) || units != null && units.Length > MaxUnits)
                return;
            // A piece is named by its index in the carcass: nothing negative or absurd can name one.
            if (units != null)
                for (int i = 0; i < units.Length; i++)
                    if (units[i] < 0 || units[i] > MaxUnitIndex)
                        return;
            if (NetObjects.PlayerOf(conn) == null)
                return; // nobody to answer, nothing kept
            EnsureLimiters();
            if (!beginLimiter.TryTake(conn.ClientId))
                return;
            if (Worker(conn, out CombatEntity player, out string why) == null)
            {
                if (player != null)
                    Refuse(player, material, why);
                return;
            }
            creature.BeginFromRemote(player, material, units != null ? new List<int>(units) : new List<int>());
        }

        [ServerRpc(RequireOwnership = false)]
        private void ServerCancel(string material, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, CancelRpc, material != null ? material.Length : 0))
                return;
            // Only a client the server planned work for here has anything to cancel. (A cancel changes the carcass for everybody who watches it: a stranger's must not.)
            if (!ValidId(material) || !planned.Remove(conn.ClientId))
                return;
            resultParts.Remove(conn.ClientId);
            CombatEntity player = NetObjects.PlayerOf(conn);
            HarvestAnatomyData a = Creature.Anatomy;
            if (player != null && a != null)
                creature.Cancel(player, a.MaterialIndex(material));
        }

        [ServerRpc(RequireOwnership = false)]
        private void ServerStrip(NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, StripRpc))
                return;
            if (NetObjects.PlayerOf(conn) == null)
                return;
            EnsureLimiters();
            if (!stripLimiter.TryTake(conn.ClientId))
                return;
            if (Worker(conn, out CombatEntity player, out string why) != null)
                creature.StripHide(player);
            else if (player != null)
                Refuse(player, "", why, "the hide");
        }

        /// <summary>The client's window closed: whatever its player was working on here is free again.</summary>
        [ServerRpc(RequireOwnership = false)]
        private void ServerRelease(NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, ReleaseRpc))
                return;
            CombatEntity player = NetObjects.PlayerOf(conn);
            if (player == null)
                return;
            EnsureLimiters();
            if (!releaseLimiter.TryTake(conn.ClientId))
                return;
            ForgetWorker(conn.ClientId);
            Creature.CancelAll(player);
        }

        /// <summary>A part of a client's harvest result; the whole is checked against the work the server planned for them.</summary>
        [ServerRpc(RequireOwnership = false)]
        private void ServerResult(int id, short index, short count, byte[] part, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, ResultRpc, part != null ? part.Length : 0))
                return;
            if (part == null || count < 1 || count > MaxResultParts || index < 0 || index >= count)
                return;
            // Nothing is kept for anybody the server did not plan work for here: a stranger's parts are dropped at once. (Before this, parts were assembled for any connection that sent them, for any mob,
            // before any check of the player: a few dozen connections could make a server hold hundreds of megabytes.)
            if (!planned.ContainsKey(conn.ClientId))
                return;
            if (Worker(conn, out CombatEntity player, out string why) == null)
            {
                // Gone too far (or dead, or the carcass is gone): the work is lost, and what it held is free again - as when the whole result had come.
                ForgetWorker(conn.ClientId);
                if (player != null)
                {
                    Creature.CancelAll(player);
                    Refuse(player, "", why.Length > 0 ? why + " The work was lost." : "The work was lost.");
                }
                return;
            }
            if (!resultParts.TryGetValue(conn.ClientId, out NetPayloadAssembler parts))
            {
                if (resultParts.Count >= MaxWorkers)
                    return; // a carcass has a handful of workers: nobody is evicted (and nothing is cleared) to make room
                resultParts[conn.ClientId] = parts = new NetPayloadAssembler();
            }
            if (!parts.Add(id, index, count, part, out byte[] whole))
                return;
            // The whole result is here: what was kept for it is released, and the plan is used up whatever came of it.
            ForgetWorker(conn.ClientId);
            HarvestTaskResult result = null;
            if (NetPayload.TryUnpack(whole, out string json, MaxResultSize))
            {
                try { result = JsonUtility.FromJson<HarvestTaskResult>(json); }
                catch (Exception) { result = null; }
            }
            if (result == null || !ValidId(result.material) || result.stages == null || result.stages.Count > 512)
            {
                // Unreadable: the work is lost, and what the player held is free again.
                Creature.CancelAll(player);
                Refuse(player, result != null && ValidId(result.material) ? result.material : "", "The work could not be read: it was lost.");
                return;
            }
            creature.Submit(player, result);
        }

        // ------------------------------------------------------------------ clients: requests
        private bool IsRemoteClient => IsClientInitialized && !IsServerInitialized;

        void IHarvestNet.SendBegin(string material, List<int> units)
        {
            if (IsRemoteClient)
                ServerBegin(material, units != null ? units.ToArray() : Array.Empty<int>());
        }

        void IHarvestNet.SendCancel(string material)
        {
            if (IsRemoteClient)
                ServerCancel(material);
        }

        void IHarvestNet.SendStrip()
        {
            if (IsRemoteClient)
                ServerStrip();
        }

        void IHarvestNet.SendRelease()
        {
            if (IsRemoteClient)
                ServerRelease();
        }

        void IHarvestNet.SendSubmit(HarvestTaskResult result)
        {
            if (!IsRemoteClient || result == null)
                return;
            List<byte[]> parts = NetPayload.Split(NetPayload.Pack(JsonUtility.ToJson(result)));
            if (parts.Count > MaxResultParts)
            {
                ServerCancel(result.material);
                Creature.ReceiveReport(LocalPlayer(), HarvestReport.Refused(result.material, result.material, "The work was too large to send."));
                return;
            }
            int id = ++sentResults;
            for (int i = 0; i < parts.Count; i++)
                ServerResult(id, (short)i, (short)parts.Count, parts[i]);
        }

        // ------------------------------------------------------------------ clients: receiving
        private void Update()
        {
            // The mob died here but its carcass has not come (it normally follows the death at once): ask for it.
            if (!IsRemoteClient || creature == null || creature.IsCarcass || creature.Anatomy == null || creature.Entity == null || !creature.Entity.IsDead)
            {
                deadSince = -1f;
                return;
            }
            float now = Time.unscaledTime;
            if (deadSince < 0f)
                deadSince = now;
            else if (now - deadSince > 2f && now >= askAgainAt)
            {
                askAgainAt = now + 5f;
                ServerCarcass();
            }
        }

        [ObserversRpc(ExcludeServer = true)]
        private void ObserversData(byte kind, int id, short index, short count, byte[] part) => ReceivePart(observerParts, kind, id, index, count, part);

        [TargetRpc]
        private void TargetData(NetworkConnection conn, byte kind, int id, short index, short count, byte[] part) => ReceivePart(targetParts, kind, id, index, count, part);

        private void ReceivePart(NetPayloadAssembler parts, byte kind, int id, short index, short count, byte[] part)
        {
            if (IsServerInitialized || Creature == null)
                return;
            if (!parts.Add(id, index, count, part, out byte[] whole) || !NetPayload.TryUnpack(whole, out string json))
                return;
            switch (kind)
            {
                case CarcassData:
                    creature.ApplyReplicated(json);
                    if (openWhenReady && creature.IsCarcass)
                        OpenWindow();
                    break;
                case PlanData:
                {
                    HarvestPlan plan;
                    try { plan = JsonUtility.FromJson<HarvestPlan>(json); }
                    catch (Exception) { return; }
                    creature.ReceivePlan(LocalPlayer(), plan);
                    break;
                }
                case ReportData:
                    creature.ReceiveReport(LocalPlayer(), HarvestReport.FromJson(json));
                    break;
                case SkillsData:
                {
                    CombatEntity me = LocalPlayer();
                    if (me != null)
                        HarvestKnowledge.For(me)?.ReceiveFromServer(json);
                    break;
                }
            }
        }

        [TargetRpc]
        private void TargetOpen(NetworkConnection conn)
        {
            openWhenReady = true;
            if (creature != null && creature.IsCarcass)
                OpenWindow();
        }

        private void OpenWindow()
        {
            openWhenReady = false;
            CombatEntity me = LocalPlayer();
            if (me != null && creature != null && creature.IsCarcass)
                HarvestWindow.Show(creature, me);
        }

        [TargetRpc]
        private void TargetClose(NetworkConnection conn)
        {
            openWhenReady = false;
            if (creature != null)
                HarvestWindow.Close(creature);
        }

        [TargetRpc]
        private void TargetMessage(NetworkConnection conn, string text)
        {
            if (IsServerInitialized || string.IsNullOrEmpty(text) || text.Length > MaxMessageLength)
                return;
            CombatEntity me = LocalPlayer();
            if (me != null)
                InventoryManager.For(me)?.ShowMessage(text, InventoryFeedback.Kind.Info);
        }

        private static CombatEntity LocalPlayer()
        {
            IReadOnlyList<CombatEntity> players = CombatEntity.Players;
            for (int i = 0; i < players.Count; i++)
                if (players[i] != null && CardTable.IsLocalPlayer(players[i]))
                    return players[i];
            return null;
        }
    }
}
#endif
