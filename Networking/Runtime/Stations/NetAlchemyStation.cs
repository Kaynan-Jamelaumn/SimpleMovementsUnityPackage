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
    /// Makes an <see cref="AlchemyStation"/> part of a network session, with the server deciding everything. Put it on
    /// the station's root next to a NetworkObject (the station's inspector has a Make Networked button).
    /// <list type="bullet">
    /// <item><b>The server runs the preparation</b>: it takes the ingredients and fuel from the player's inventory,
    /// gives the bottles and harvests and keeps the player's journal. A client never adds or removes items.</item>
    /// <item><b>Every client keeps a copy</b> that follows the server's (the preparation is deterministic: the server
    /// sends the operations, numbered, and its clock), so the liquid, the bubbles and the steam show the same everywhere.
    /// A client that joins, or falls out of step, gets the preparation whole.</item>
    /// <item><b>Using it</b> is an interaction: one player at a time; their window opens on their screen and their
    /// journal is sent. Requests are checked against that player, the range and an <see cref="AlchemyRequestGuard"/>
    /// (stirring, the bellows and grinding take real time) before the station runs them.</item>
    /// </list>
    /// Offline it does nothing.
    /// <para>Everything a client can call here is gated by <see cref="NetRpcGuard"/> before it is looked at (a stranger, an oversized request or a flood is dropped; a connection that keeps abusing is kicked). What the
    /// server SENDS back - a snapshot is a whole preparation, captured, compressed and cut in parts - is bounded per connection (<see cref="NetPayloadBudget"/>), and only a client that has the station's scene loaded (the
    /// only ones that see the station at all) is answered.</para>
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AlchemyStation))]
    public class NetAlchemyStation : NetworkBehaviour, IAlchemyStationNet
    {
        /// <summary>Longest message sent to a client.</summary>
        public const int MaxMessageLength = 200;
        private const byte Packet = 0, Snapshot = 1, Journal = 2;

        /// <summary>Clients whose per-station state is kept (the least recently used are forgotten; nothing ever clears itself).</summary>
        private const int MaxTrackedClients = 512;
        /// <summary>Request guards kept (one per player that has used this station; a player who leaves is forgotten at once, the least recently used is forgotten when the table is full, the whole table is never cleared).</summary>
        private const int MaxGuards = 64;
        /// <summary>The most a request carries: its three ids (<see cref="AlchemyRequestGuard.MaxIdLength"/> characters each).</summary>
        private const int MaxRequestBytes = 3 * AlchemyRequestGuard.MaxIdLength;

        /// <summary>
        /// The window opening (true) and closing (false) on this player's screen: a click each, so one open and one close a second is already a busy brewer. Three a second sustained is well above that, and six cover a few
        /// windows opened and closed in a row behind a lag spike. Opening costs the server a whole snapshot and the journal, so it is not left open-ended.
        /// </summary>
        private static readonly RpcId TendRpc = NetRpcGuard.Define("alchemy.tend", burst: 6, perSecond: 3);

        /// <summary>
        /// The window CLOSING (<c>tending == false</c>): a click, answered with one comparison and a release (no snapshot, no journal). It has a bucket of its own and a generous one - twelve at once, twelve a second - because a
        /// stop that is dropped leaves the station "taken" for everybody else until this player walks away or dies, and a quick run of opens must never use up what the close needs. Opening keeps the strict bucket above.
        /// </summary>
        private static readonly RpcId StopTendRpc = NetRpcGuard.Define("alchemy.tend.stop", burst: 12, perSecond: 12);

        /// <summary>
        /// "Show me the preparation whole": a client's copy of EVERY station it sees asks once when the station appears on its machine (Update: StationFollowState starts out wanting one), so walking into a district asks once
        /// for each cauldron in it in one go (96 at once cover far more than any town holds), and a copy that falls out of step asks again, at most every <see cref="StationMirror.ResyncInterval"/> (2 s) per station
        /// (StationMirror.cs:20, 85-91): sixteen a second sustained is the copies of thirty-two stations all out of step together, which an honest client never is. What does not fit is simply asked again two seconds later,
        /// and a run of such drops is a weak strike (0.1): only a client that keeps on is kicked. Each answer is a whole preparation, so this is also bounded per station and per connection (one a second), and by the
        /// connection's output budget.
        /// </summary>
        private static readonly RpcId SnapshotRpc = NetRpcGuard.Define("alchemy.snapshot", burst: 96, perSecond: 16, strikeOnDeny: 0.1);

        /// <summary>
        /// What the player does at the station. The station already holds a remote player to 20 requests a second and 30 at once (AlchemyStationRequests.cs:42, "Slow down."), and an unmodified client stays under it: the heat
        /// and the damper go out at most ten times a second (AlchemyStationUI.cs:600, 505), the stirring four times a second (AlchemyStationUI.cs:543, AlchemyHandsOn.cs:406), the bellows once a squeeze. The guard allows half as
        /// much again (30 a second, 40 at once) so that it never turns away what the station would have taken; the station's own pace is still the finer rule. The payload is a request: three short ids.
        /// </summary>
        private static readonly RpcId RequestRpc = NetRpcGuard.Define("alchemy.request", burst: 40, perSecond: 30, maxPayloadBytes: MaxRequestBytes);

        [Tooltip("Seconds between two clock updates while someone uses the station or something is brewing.")]
        [SerializeField, Range(0.05f, 1f)] private float busyInterval = 0.1f;
        [Tooltip("Seconds between two clock updates otherwise (the copies simulate in between).")]
        [SerializeField, Range(0.1f, 5f)] private float idleInterval = 0.5f;
        [Tooltip("A checksum goes with every Nth clock update; a copy that differs asks for the workshop again.")]
        [SerializeField, Range(1, 100)] private int checksumEvery = 10;
        [Tooltip("Metres a player may be beyond the station's reach (server positions) and still use it.")]
        [SerializeField, Range(0f, 5f)] private float rangeTolerance = 1.5f;
        [Tooltip("Least seconds between two journal updates sent to the player using the station.")]
        [SerializeField, Range(0.2f, 10f)] private float journalInterval = 1f;

        private AlchemyStation station;

        // Server
        private readonly AlchemyBrewFeed feed = new AlchemyBrewFeed();
        private Beat beat;
        private bool replaced;
        private int sentMeta = int.MinValue;
        private int transfer;

        /// <summary>A player's request guard (its allowances: stirring, the bellows, grinding) and when it was last used.</summary>
        private sealed class GuardEntry
        {
            public readonly AlchemyRequestGuard Guard = new AlchemyRequestGuard();
            public long LastUsedMs;
        }

        private readonly Dictionary<int, GuardEntry> guards = new Dictionary<int, GuardEntry>();
        private NetSession session;
        // Per client (and per station), bounded (least recently used clients are forgotten), on the monotonic clock.
        private KeyedRateLimiter<int> snapshotSpacing;
        // "Why a request was refused": four a second at the most to one client (a held button does not flood the screen).
        private KeyedRateLimiter<int> refusals;
        private AlchemyKnowledge watchedJournal;
        private NetworkConnection journalTo;
        private bool journalDirty;
        // Whole milliseconds of the monotonic clock: a float of seconds since the process started has no room for a tenth of a second after a few weeks.
        private long nextJournalMs, nextWatchMs;

        /// <summary>
        /// When the server sends the preparation's clock: <see cref="StationBeat"/>'s rule (every Busy Interval while someone uses the station or something brews, every Idle Interval otherwise, at once when there are
        /// operations to send, a checksum with every Nth beat) on the monotonic clock in whole milliseconds - a beat that is "due" because a float of seconds can no longer tell a tenth of a second would be sent every frame.
        /// </summary>
        private struct Beat
        {
            public long BusyMs, IdleMs;
            public int ChecksumEvery;
            private long next;
            private int beats;

            public bool Due(long now, bool pendingOperations) => pendingOperations || now >= next;

            /// <summary>A beat was sent at <paramref name="now"/>; true when it should carry a checksum.</summary>
            public bool Sent(long now, bool busy)
            {
                next = now + (busy ? BusyMs : IdleMs);
                beats++;
                return ChecksumEvery <= 1 || beats % ChecksumEvery == 0;
            }
        }

        // Clients
        private AlchemyBrewFollower follower;
        private readonly NetPayloadAssembler observerParts = new NetPayloadAssembler();
        private readonly NetPayloadAssembler targetParts = new NetPayloadAssembler();
        private bool openWhenReady;

        private AlchemyStation Station => station != null ? station : (station = GetComponent<AlchemyStation>());

        public bool RunsStationRules => IsServerInitialized; // not "IsServer": Fish-Net's NetworkBehaviour already has one

        // ------------------------------------------------------------------ lifecycle
        public override void OnStartServer()
        {
            base.OnStartServer();
            AlchemyStation s = Station;
            s.Net = this;
            s.BrewReplaced += OnBrewReplaced;
            feed.Attach(s.Brew);
            beat = new Beat { BusyMs = (long)Math.Round(busyInterval * 1000.0), IdleMs = (long)Math.Round(idleInterval * 1000.0), ChecksumEvery = checksumEvery };
            sentMeta = int.MinValue;
            session = NetSession.Instance;
            if (session != null)
                session.ClientLeft += OnClientLeft; // a player who leaves takes their guard with them
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            if (station != null)
            {
                station.BrewReplaced -= OnBrewReplaced;
                if (ReferenceEquals(station.Net, this))
                    station.Net = null;
            }
            feed.Attach(null);
            WatchJournal(null, null);
            if (session != null)
                session.ClientLeft -= OnClientLeft;
            session = null;
            guards.Clear();
            snapshotSpacing = null;
            refusals = null;
        }

        private void OnClientLeft(NetworkConnection conn)
        {
            if (conn == null)
                return;
            guards.Remove(conn.ClientId);
            snapshotSpacing?.Remove(conn.ClientId);
            refusals?.Remove(conn.ClientId);
        }

        private KeyedRateLimiter<int> SnapshotSpacing =>
            snapshotSpacing ?? (snapshotSpacing = new KeyedRateLimiter<int>(1, 1.0, MaxTrackedClients, MonotonicClock.Source));

        private KeyedRateLimiter<int> Refusals =>
            refusals ?? (refusals = new KeyedRateLimiter<int>(4, 4.0, MaxTrackedClients, MonotonicClock.Source));

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (IsServerInitialized)
                return; // the host runs the station itself
            AlchemyStation s = Station;
            s.Net = this;
            follower = new AlchemyBrewFollower(s.Rules);
            follower.Replaced += OnCopyReplaced;
            s.SetMirror(null); // an empty vessel until the server's preparation arrives
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            if (IsServerInitialized || station == null)
                return;
            AlchemyStationUI.Close(station);
            station.ClearMirror();
            if (ReferenceEquals(station.Net, this))
                station.Net = null;
            follower = null;
            openWhenReady = false;
        }

        // ------------------------------------------------------------------ server: the feed
        private void OnBrewReplaced()
        {
            if (!IsServerInitialized)
                return;
            feed.Attach(station.Brew);
            replaced = true; // everyone gets it whole at the end of the frame
        }

        private void LateUpdate()
        {
            if (IsServerInitialized)
                ServerLateUpdate();
        }

        private void ServerLateUpdate()
        {
            AlchemyStation s = Station;
            long now = MonotonicClock.NowMs();
            if (now >= nextWatchMs)
            {
                nextWatchMs = now + 500;
                WatchTender();
            }
            if (journalDirty && journalTo != null && now >= nextJournalMs)
                SendJournal(watchedJournal, journalTo, now);
            if (feed.Brew != s.Brew)
                OnBrewReplaced();
            bool metaChanged = s.MetaVersion != sentMeta;
            if (replaced)
            {
                replaced = false;
                feed.DropPending(); // the snapshot has them
                sentMeta = s.MetaVersion;
                SendText(Snapshot, feed.Snapshot(Meta()).ToJson(), null);
                beat.Sent(now, Busy);
                return;
            }
            if (!beat.Due(now, feed.HasPending || metaChanged))
                return;
            bool checksum = beat.Sent(now, Busy);
            AlchemyMirrorPacket p = feed.TakePacket(checksum, metaChanged ? Meta() : null);
            sentMeta = s.MetaVersion;
            SendText(Packet, p.ToJson(), null);
        }

        private bool Busy
        {
            get
            {
                AlchemyBrew b = station != null ? station.Brew : null;
                return station != null && station.Tender != null || b != null && !b.IsSuspended && !b.IsEmpty;
            }
        }

        private AlchemyStationMeta Meta()
        {
            AlchemyStation s = Station;
            var m = new AlchemyStationMeta { version = s.MetaVersion, tender = s.Tender != null ? PlayerIds.Of(s.Tender) : 0 };
            m.residue.AddRange(s.Residue);
            return m;
        }

        /// <summary>
        /// Sends text in parts: to everyone watching (<paramref name="to"/> null) or to one client. False when that client's connection is over its output budget (<see cref="NetPayloadBudget"/>): nothing is sent or
        /// queued, the client asks again by itself (a copy that is out of step asks every two seconds).
        /// </summary>
        private bool SendText(byte kind, string json, NetworkConnection to)
        {
            byte[] packed = NetPayload.Pack(json);
            if (to != null && !NetPayloadBudget.TrySpend(to, packed.Length))
                return false;
            List<byte[]> parts = NetPayload.Split(packed);
            int id = ++transfer;
            for (int i = 0; i < parts.Count; i++)
            {
                if (to == null)
                    ObserversData(kind, id, (short)i, (short)parts.Count, parts[i]);
                else
                    TargetData(to, kind, id, (short)i, (short)parts.Count, parts[i]);
            }
            return true;
        }

        private void SendSnapshot(NetworkConnection conn) => SendText(Snapshot, feed.Snapshot(Meta()).ToJson(), conn);

        // ------------------------------------------------------------------ server: who works here
        /// <summary>The player working here walked away, died or left: the station is free again.</summary>
        private void WatchTender()
        {
            AlchemyStation s = Station;
            CombatEntity t = s.Tender;
            if (t == null || CardTable.IsLocalPlayer(t))
            {
                WatchJournal(null, null); // nobody, or the host's own player (its window watches itself)
                return;
            }
            NetworkConnection conn = NetObjects.OwnerOf(t);
            if (conn == null || !conn.IsActive || !t.isActiveAndEnabled || !t.IsAlive || !InReach(t))
            {
                s.EndTending(t);
                if (conn != null && conn.IsActive)
                    TargetClose(conn);
                WatchJournal(null, null);
                return;
            }
            WatchJournal(AlchemyKnowledge.For(t), conn);
        }

        private bool InReach(CombatEntity player)
        {
            AlchemyStation s = Station;
            if (player == null || player.gameObject.scene != s.gameObject.scene)
                return false;
            Vector3 a = s.InteractionPoint.position, b = player.Position;
            a.y = b.y = 0f;
            float reach = s.InteractionRange * 1.6f + 0.5f + rangeTolerance;
            return (a - b).sqrMagnitude <= reach * reach;
        }

        bool IAlchemyStationNet.Open(CombatEntity player)
        {
            if (!IsServerInitialized)
                return false;
            NetworkConnection conn = NetObjects.OwnerOf(player);
            if (conn == null || !conn.IsActive || conn.IsLocalClient)
                return false;
            SendSnapshot(conn);
            SendJournal(AlchemyKnowledge.For(player), conn, MonotonicClock.NowMs());
            TargetOpen(conn);
            return true;
        }

        void IAlchemyStationNet.SendTending(bool tending)
        {
            if (IsClientInitialized && !IsServerInitialized)
                ServerTend(tending);
        }

        [ServerRpc(RequireOwnership = false)]
        private void ServerTend(bool tending, NetworkConnection conn = null)
        {
            // Stopping is never held back by an open (a quick open and close must not leave the station taken): it has its own, generous bucket.
            if (!NetRpcGuard.Enter(conn, tending ? TendRpc : StopTendRpc))
                return;
            CombatEntity player = NetObjects.PlayerOf(conn);
            AlchemyStation s = Station;
            if (player == null)
                return;
            if (!tending)
            {
                if (s.Tender == player)
                    s.EndTending(player);
                return;
            }
            if (s.Tender == player)
                return;
            if (!player.IsAlive || !InReach(player))
            {
                TargetClose(conn);
                return;
            }
            if (s.Tender != null && s.Tender.isActiveAndEnabled)
            {
                TargetMessage(conn, "Someone is using it.");
                TargetClose(conn);
                return;
            }
            s.BeginTending(player);
            SendJournal(AlchemyKnowledge.For(player), conn, MonotonicClock.NowMs());
        }

        // ------------------------------------------------------------------ server: the journal of the player using the station
        private void WatchJournal(AlchemyKnowledge k, NetworkConnection conn)
        {
            if (k == watchedJournal && conn == journalTo)
                return;
            if (watchedJournal != null)
                watchedJournal.Changed -= OnJournalChanged;
            watchedJournal = k;
            journalTo = conn;
            if (watchedJournal != null)
                watchedJournal.Changed += OnJournalChanged;
        }

        private void OnJournalChanged() => journalDirty = true;

        private void SendJournal(AlchemyKnowledge k, NetworkConnection conn, long now)
        {
            journalDirty = false;
            nextJournalMs = now + (long)Math.Round(journalInterval * 1000.0);
            if (k != null && conn != null && conn.IsActive && !conn.IsLocalClient && !SendText(Journal, k.Export(), conn))
                journalDirty = true; // over the connection's output budget: nothing was sent, it is tried again at the next look
        }

        // ------------------------------------------------------------------ server: requests
        [ServerRpc(RequireOwnership = false)]
        private void ServerSnapshot(NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, SnapshotRpc))
                return;
            // Only a client that sees this station (below) is sent its picture, and once a second at the most: a snapshot is a whole preparation.
            if (!Sees(conn) || !SnapshotSpacing.TryTake(conn.ClientId))
                return;
            SendSnapshot(conn);
        }

        /// <summary>Does this connection see the station - the only ones that have anything to ask about it? It has the station's scene loaded (the observer rule), or its player stands in that scene.</summary>
        private bool Sees(NetworkConnection conn)
        {
            if (conn.Scenes.Contains(gameObject.scene))
                return true;
            CombatEntity player = NetObjects.PlayerOf(conn);
            return player != null && player.gameObject.scene == gameObject.scene;
        }

        /// <summary>The size of a request as the guard measures a payload: its three ids.</summary>
        private static int RequestBytes(in AlchemyNetRequest m) => Length(m.itemId) + Length(m.form) + Length(m.id);

        private static int Length(string text) => text != null ? text.Length : 0;

        /// <summary>A client's player did something at the station; the server checks it and runs it like a local player's action.</summary>
        [ServerRpc(RequireOwnership = false)]
        private void ServerRequest(AlchemyNetRequest m, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, RequestRpc, RequestBytes(m)))
                return;
            CombatEntity player = NetObjects.PlayerOf(conn);
            AlchemyStation s = Station;
            if (player == null || !player.IsAlive)
                return;
            if (s.Tender != player)
            {
                Refuse(conn, "You are not using this station.");
                return;
            }
            if (!InReach(player))
            {
                Refuse(conn, "Too far away to use it.");
                return;
            }
            AlchemyRequest r = m.ToRequest();
            if (!GuardOf(conn).Check(ref r, Time.unscaledTimeAsDouble, out string reason))
            {
                Refuse(conn, reason);
                return;
            }
            if (!s.Request(player, r, out reason))
                Refuse(conn, reason);
        }

        /// <summary>Why a request was refused - a few times a second at most (a held button does not flood the screen).</summary>
        private void Refuse(NetworkConnection conn, string reason)
        {
            if (!string.IsNullOrEmpty(reason) && Refusals.TryTake(conn.ClientId))
                TargetMessage(conn, Clip(reason));
        }

        /// <summary>
        /// The player's request guard: made for a player that is working this station (the checks before it passed), kept while they play, forgotten when they leave. A table that is full forgets the guard used least
        /// recently - never everybody's at once: a fresh guard has full allowances (grinding in particular), so clearing the table would hand them to every player at a moment somebody else chose.
        /// </summary>
        private AlchemyRequestGuard GuardOf(NetworkConnection conn)
        {
            long now = MonotonicClock.NowMs();
            if (!guards.TryGetValue(conn.ClientId, out GuardEntry e))
            {
                if (guards.Count >= MaxGuards)
                    ForgetLeastRecentGuard();
                e = new GuardEntry();
                guards[conn.ClientId] = e;
            }
            e.LastUsedMs = now;
            return e.Guard;
        }

        private void ForgetLeastRecentGuard()
        {
            int oldest = 0;
            long at = long.MaxValue;
            bool found = false;
            foreach (KeyValuePair<int, GuardEntry> kv in guards)
            {
                if (kv.Value.LastUsedMs >= at)
                    continue;
                at = kv.Value.LastUsedMs;
                oldest = kv.Key;
                found = true;
            }
            if (found)
                guards.Remove(oldest);
        }

        void IAlchemyStationNet.Tell(CombatEntity player, string text)
        {
            if (!IsServerInitialized || string.IsNullOrEmpty(text))
                return;
            NetworkConnection conn = NetObjects.OwnerOf(player);
            if (conn != null && conn.IsActive && !conn.IsLocalClient)
                TargetMessage(conn, Clip(text));
        }

        private static string Clip(string text) => text.Length > MaxMessageLength ? text.Substring(0, MaxMessageLength) : text;

        // ------------------------------------------------------------------ clients
        void IAlchemyStationNet.SendRequest(AlchemyRequest r)
        {
            if (!IsClientInitialized || IsServerInitialized)
                return;
            string itemId = r.item != null ? ItemDatabase.Id(r.item) : r.itemId;
            if (r.item != null && string.IsNullOrEmpty(itemId))
            {
                Station.ShowLocalMessage($"{r.item.Name} is not in the Item Database: it cannot be used in a network session.");
                return;
            }
            ServerRequest(AlchemyNetRequest.From(r, itemId));
        }

        private void Update()
        {
            if (follower != null && !IsServerInitialized && IsClientInitialized && follower.State.ShouldAsk(Time.unscaledTime))
                ServerSnapshot();
        }

        [ObserversRpc(ExcludeServer = true)]
        private void ObserversData(byte kind, int id, short index, short count, byte[] part) => ReceivePart(observerParts, kind, id, index, count, part);

        [TargetRpc]
        private void TargetData(NetworkConnection conn, byte kind, int id, short index, short count, byte[] part) => ReceivePart(targetParts, kind, id, index, count, part);

        private void ReceivePart(NetPayloadAssembler parts, byte kind, int id, short index, short count, byte[] part)
        {
            if (IsServerInitialized || follower == null)
                return;
            if (!parts.Add(id, index, count, part, out byte[] whole) || !NetPayload.TryUnpack(whole, out string json))
                return;
            switch (kind)
            {
                case Snapshot:
                {
                    AlchemyMirrorSnapshot s = AlchemyMirrorSnapshot.FromJson(json);
                    if (s == null)
                        return;
                    follower.Restore(s);
                    ShowMeta(follower.Meta);
                    if (openWhenReady)
                        OpenWindow();
                    break;
                }
                case Packet:
                {
                    AlchemyMirrorPacket p = AlchemyMirrorPacket.FromJson(json);
                    if (p == null)
                        return;
                    FollowResult r = follower.Apply(p);
                    if (p.hasMeta)
                        ShowMeta(follower.Meta);
                    if (r != FollowResult.Waiting)
                        station.MirrorChanged();
                    break;
                }
                case Journal:
                {
                    CombatEntity me = LocalPlayer();
                    if (me != null)
                        AlchemyKnowledge.For(me)?.ReceiveFromServer(json);
                    break;
                }
            }
        }

        private void OnCopyReplaced(AlchemyBrew copy)
        {
            if (station != null)
                station.SetMirror(copy);
        }

        private void ShowMeta(AlchemyStationMeta m)
        {
            if (m != null && station != null)
                station.SetMirrorMeta(m.tender > 0 ? PlayerIds.Find(m.tender) : null, m.residue);
        }

        [TargetRpc]
        private void TargetOpen(NetworkConnection conn)
        {
            openWhenReady = true;
            if (follower != null && follower.State.Ready)
                OpenWindow();
        }

        private void OpenWindow()
        {
            openWhenReady = false;
            CombatEntity me = LocalPlayer();
            if (me != null && station != null)
                AlchemyStationUI.Show(station, me);
        }

        [TargetRpc]
        private void TargetClose(NetworkConnection conn)
        {
            openWhenReady = false;
            if (station != null)
                AlchemyStationUI.Close(station);
        }

        [TargetRpc]
        private void TargetMessage(NetworkConnection conn, string text)
        {
            if (!IsServerInitialized && station != null && !string.IsNullOrEmpty(text) && text.Length <= MaxMessageLength)
                station.ShowLocalMessage(text);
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
