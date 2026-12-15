#if FISHNET
using System;
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using GameNet.Security;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Animal husbandry in a network session, with the server deciding everything. Put it on the "Network World" object
    /// (Tools ▸ SimpleMovements ▸ Network ▸ Add Missing Relays To Network World): one relay serves every pen, so pens
    /// need no NetworkObject of their own.
    /// <list type="bullet">
    /// <item><b>The server keeps the animals</b> (the <see cref="AnimalDirector"/>'s book): their genes, nutrition, toxins,
    /// the feeder's lots. Clients get a <b>picture</b> of each pen near their player (<see cref="AnimalPenView"/>: the
    /// animals as they look - coarse levels and signs, never the numbers -, the feeder, trough and grass as they look, and
    /// what that player may do there), when it changes and now and then, with the farm clock.</item>
    /// <item><b>Only to those near</b>: a client watches the pens within the rules' Show Radius of its player and forgets
    /// them beyond Hide Radius; the server checks where the player really is, sends pictures only to watchers, and drops
    /// a watcher that walked (or lied) away.</item>
    /// <item><b>Requests</b>: every action asks the server, which checks it - the player from the connection, not too
    /// many too fast, a well-formed request, the pen within reach of where the player really stands - and does it with the
    /// player's own items (<see cref="AnimalPen.PerformHere"/>). Every request is answered with its number; a request
    /// already done (a retry with the same token) is answered and never done again.</item>
    /// </list>
    /// Offline it does nothing (the animals live on the machine).
    /// </summary>
    [DisallowMultipleComponent]
    public class NetAnimals : NetworkBehaviour, IAnimalNetRelay
    {
        public static NetAnimals Instance { get; private set; }

        private const int MaxRequestLength = 4096;
        private const int MaxIdLength = 128;
        private const int MaxTextLength = 120;
        private const int MaxMessageLength = 200;
        private const int MaxWatchedPens = 64;
        private const byte ViewData = 0, AnswerData = 1;
        /// <summary>Metres beyond Hide Radius the server tolerates before it drops a watcher (lag, a fast mount).</summary>
        private const float WatcherSlack = 30f;
        /// <summary>The most a fee the player was shown can be (CallVet's expected fee).</summary>
        private const long MaxExpected = 1000000000L;
        /// <summary>Real seconds between two veterinarian visits one client may ask for.</summary>
        private const float VetInterval = 2f;
        /// <summary>Clients whose limiter state is kept (the least recently used are forgotten; a client that left is forgotten at once besides).</summary>
        private const int MaxTrackedClients = 256;

        /// <summary>
        /// A pen action: the pen window sends one request at a time and greys its buttons until the answer comes (AnimalPenWindow.cs:79,261,590-742; AnimalPen.cs:292), so an honest client sends a few a second at
        /// most. The guard allows about three times that sustained and two seconds of it as a burst; the finer per-client rule (Request Interval, below) still answers "Not so fast." to a client that is only slightly over.
        /// </summary>
        private static readonly RpcId RequestRpc = NetRpcGuard.Define("animals.request", burst: 12, perSecond: 8, maxPayloadBytes: MaxRequestLength);
        /// <summary>
        /// Watching a pen: AnimalDirector.ClientFrame (AnimalDirector.cs:311-345) runs every 0.5 s and sends ONE call per pen that came into view or went out of it, so a teleport into (or out of) a district
        /// sends one per pen - up to <see cref="MaxWatchedPens"/> (64) each way in the same tick. That is the burst; walking past pens is about one a second, and a pen whose picture has not come is asked for again
        /// every 5 s (up to 64 / 5 = 13 a second when none has come), so the busiest honest sustained rate is about 13 a second: 16 sustained leaves room, a flood is thousands. (Starting to watch is what costs: it is
        /// limited per client below and by the output budget besides.)
        /// </summary>
        private static readonly RpcId WatchRpc = NetRpcGuard.Define("animals.watch", burst: 128, perSecond: 16, maxPayloadBytes: MaxIdLength);

        [Tooltip("Least seconds between two pictures of a pen sent to one client (changes in between go together).")]
        [SerializeField, Range(0.1f, 5f)] private float sendInterval = 0.5f;
        [Tooltip("Seconds between pictures sent even when nothing changed (clocks, late changes).")]
        [SerializeField, Range(5f, 120f)] private float refreshInterval = 30f;
        [Tooltip("Seconds a client's requests must be apart on average (a few may come at once).")]
        [SerializeField, Range(0.02f, 1f)] private float requestInterval = 0.1f;

        // Server (by client id; bounded and least-recently-used: nothing here clears itself when it grows, and a client that leaves is forgotten at once)
        /// <summary>Requests: a burst of 8, then one per Request Interval.</summary>
        private KeyedRateLimiter<int> requestLimiter;
        /// <summary>"Not so fast." is answered once a second at most.</summary>
        private KeyedRateLimiter<int> refusalLimiter;
        /// <summary>Starting to watch a pen is what costs (a picture is built and sent): a street of pens comes into view at once - a burst, then a few a second.</summary>
        private KeyedRateLimiter<int> watchLimiter;
        /// <summary>Sending for the veterinarian: a visit costs money and work - a few, never a flood.</summary>
        private KeyedRateLimiter<int> vetLimiter;
        /// <summary>Who watches each pen: the connection, the picture's revision it holds, when it was sent.</summary>
        private readonly Dictionary<string, Dictionary<int, Watcher>> watchers = new Dictionary<string, Dictionary<int, Watcher>>(StringComparer.Ordinal);
        private readonly List<int> drop = new List<int>();
        private readonly List<string> emptyPens = new List<string>();
        private NetSession session;
        private double nextSend, nextPrune;
        private int transfer;

        private struct Watcher
        {
            public NetworkConnection conn;
            public int revision;
            public double sentAt;
            /// <summary>The packed size of the last picture sent (0 = none): asked of the output budget BEFORE the next one is built.</summary>
            public int bytes;
            /// <summary>Over its output budget a moment ago: left alone until then (the picture is not built for it).</summary>
            public double retryAt;
        }

        // Client
        private readonly NetPayloadAssembler parts = new NetPayloadAssembler();
        private string openWhenReady = "";

        [Serializable]
        private class Answer
        {
            public string pen = "";
            public AnimalResult result;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
                Debug.LogWarning("[Net] More than one NetAnimals: keep one, on the Network World object.", this);
        }

        // ------------------------------------------------------------------ lifecycle
        public override void OnStartServer()
        {
            base.OnStartServer();
            Instance = this;
            AnimalNet.Relay = this;
            EnsureLimiters();
            session = NetSession.Instance;
            if (session != null) session.ClientLeft += OnClientLeft;
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            if (session != null) session.ClientLeft -= OnClientLeft;
            session = null;
            requestLimiter = refusalLimiter = watchLimiter = vetLimiter = null;
            watchers.Clear();
            if (ReferenceEquals(AnimalNet.Relay, this)) AnimalNet.Relay = null;
            if (Instance == this) Instance = null;
        }

        /// <summary>The limiters, made once the Request Interval is known (the server started).</summary>
        private void EnsureLimiters()
        {
            if (requestLimiter != null) return;
            requestLimiter = new KeyedRateLimiter<int>(8, 1.0 / Mathf.Max(0.02f, requestInterval), MaxTrackedClients, MonotonicClock.Source);
            refusalLimiter = new KeyedRateLimiter<int>(1, 1.0, MaxTrackedClients, MonotonicClock.Source);
            watchLimiter = new KeyedRateLimiter<int>(16, 4.0, MaxTrackedClients, MonotonicClock.Source);
            vetLimiter = new KeyedRateLimiter<int>(1, 1.0 / VetInterval, MaxTrackedClients, MonotonicClock.Source);
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (IsServerInitialized) return; // the host runs the animals itself
            Instance = this;
            AnimalNet.Relay = this;
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            if (IsServerInitialized) return;
            if (ReferenceEquals(AnimalNet.Relay, this)) AnimalNet.Relay = null;
            parts.Reset();
            openWhenReady = "";
            // What this client was shown belongs to the session: it is forgotten with it.
            foreach (AnimalPen p in AnimalDirector.Pens) if (p != null) p.ForgetView();
            if (Instance == this) Instance = null;
        }

        private void OnDestroy()
        {
            if (session != null) session.ClientLeft -= OnClientLeft;
            if (ReferenceEquals(AnimalNet.Relay, this)) AnimalNet.Relay = null;
            if (Instance == this) Instance = null;
        }

        private void OnClientLeft(NetworkConnection conn)
        {
            if (conn == null) return;
            int id = conn.ClientId;
            requestLimiter?.Remove(id);
            refusalLimiter?.Remove(id);
            watchLimiter?.Remove(id);
            vetLimiter?.Remove(id);
            foreach (Dictionary<int, Watcher> w in watchers.Values) w.Remove(id);
        }

        private bool IsRemoteClient => IsClientInitialized && !IsServerInitialized;

        // ------------------------------------------------------------------ server: pictures
        private void LateUpdate()
        {
            if (!IsServerInitialized || watchers.Count == 0) return;
            double now = Time.unscaledTimeAsDouble;
            if (now >= nextPrune)
            {
                nextPrune = now + 1.0;
                Prune();
            }
            if (now < nextSend) return;
            nextSend = now + 0.25;
            foreach (KeyValuePair<string, Dictionary<int, Watcher>> kv in watchers)
            {
                if (kv.Value.Count == 0) continue;
                AnimalPen pen = AnimalDirector.FindPen(kv.Key);
                if (pen == null) continue;
                int revision = AnimalDirector.RevisionOf(kv.Key);
                drop.Clear();
                foreach (KeyValuePair<int, Watcher> w in kv.Value) drop.Add(w.Key);
                foreach (int id in drop)
                {
                    Watcher w = kv.Value[id];
                    bool due = (w.revision != revision && now - w.sentAt >= sendInterval) || now - w.sentAt >= refreshInterval;
                    if (!due || now < w.retryAt) continue;
                    CombatEntity player = NetObjects.PlayerOf(w.conn);
                    if (player == null) continue;
                    // Over its output budget the picture was not sent: it is still owed, not marked as held, and the connection is left alone for a while (the picture is not even built meanwhile).
                    bool sent = SendViewTo(w.conn, pen, player, ref w.bytes);
                    w.revision = sent ? AnimalDirector.RevisionOf(kv.Key) : int.MinValue;
                    w.sentAt = now;
                    w.retryAt = sent ? 0 : now + NetPayloadBudget.BackoffSeconds;
                    kv.Value[id] = w;
                }
            }
        }

        /// <summary>Drops watchers whose connection ended or whose player is far from the pen (where the server sees them).</summary>
        private void Prune()
        {
            float limit = AnimalDatabase.Instance.Rules.hideRadius + WatcherSlack;
            emptyPens.Clear();
            foreach (KeyValuePair<string, Dictionary<int, Watcher>> kv in watchers)
            {
                AnimalPen pen = AnimalDirector.FindPen(kv.Key);
                drop.Clear();
                foreach (KeyValuePair<int, Watcher> w in kv.Value)
                {
                    CombatEntity player = w.Value.conn != null && w.Value.conn.IsActive ? NetObjects.PlayerOf(w.Value.conn) : null;
                    bool apart = player != null && pen != null && player.gameObject.scene != pen.gameObject.scene &&
                                 MobRealms.AreScenesSeparated(player.gameObject.scene, pen.gameObject.scene);
                    if (pen == null || player == null || apart || pen.DistanceFromOutline(player.transform.position) > limit) drop.Add(w.Key);
                }
                foreach (int id in drop) kv.Value.Remove(id);
                if (kv.Value.Count == 0) emptyPens.Add(kv.Key);
            }
            foreach (string id in emptyPens) watchers.Remove(id);
        }

        /// <summary>Sends the pen's picture. False only when the connection is over its output budget (nothing was sent: the caller keeps it owed).</summary>
        private bool SendViewTo(NetworkConnection conn, AnimalPen pen, CombatEntity player, ref int lastBytes)
        {
            // A connection that cannot be sent a picture the size of the last one gets none built: the view, its JSON and its compression are what cost, the refusal is free.
            if (conn != null && conn.IsActive && !conn.IsLocalClient && lastBytes > 0 && !NetPayloadBudget.CanSpend(conn, lastBytes)) return false;
            AnimalPenView view = AnimalDirector.ViewFor(pen, player);
            if (view == null) return true;
            return SendText(conn, ViewData, view.ToJson(), ref lastBytes);
        }

        private void AddWatcher(NetworkConnection conn, AnimalPen pen, CombatEntity player)
        {
            int watched = 0;
            foreach (Dictionary<int, Watcher> w in watchers.Values) if (w.ContainsKey(conn.ClientId)) watched++;
            if (!watchers.TryGetValue(pen.PenId, out Dictionary<int, Watcher> list))
            {
                if (watched >= MaxWatchedPens) return;
                watchers[pen.PenId] = list = new Dictionary<int, Watcher>();
            }
            else if (!list.ContainsKey(conn.ClientId) && watched >= MaxWatchedPens) return;
            int bytes = 0;
            bool sent = SendViewTo(conn, pen, player, ref bytes);
            list[conn.ClientId] = new Watcher { conn = conn, revision = sent ? AnimalDirector.RevisionOf(pen.PenId) : int.MinValue, sentAt = Time.unscaledTimeAsDouble, bytes = bytes };
        }

        /// <summary>
        /// Sends text in parts to one client. False only when the connection is over its output budget (<see cref="NetPayloadBudget"/>): the reply is dropped, never queued. True when it was sent or
        /// there was nobody to send it to.
        /// </summary>
        private bool SendText(NetworkConnection conn, byte kind, string text)
        {
            int ignored = 0;
            return SendText(conn, kind, text, ref ignored);
        }

        /// <summary><see cref="SendText(NetworkConnection, byte, string)"/>, telling the caller what the packed text weighed (for the next look at the output budget).</summary>
        private bool SendText(NetworkConnection conn, byte kind, string text, ref int packedBytes)
        {
            if (conn == null || !conn.IsActive || conn.IsLocalClient) return true;
            byte[] packed = NetPayload.Pack(text ?? "");
            packedBytes = packed.Length;
            if (!NetPayloadBudget.TrySpend(conn, packed.Length)) return false;
            List<byte[]> list = NetPayload.Split(packed);
            int id = ++transfer;
            for (int i = 0; i < list.Count; i++) TargetData(conn, kind, id, (short)i, (short)list.Count, list[i]);
            return true;
        }

        private static NetworkConnection RemoteOf(CombatEntity player)
        {
            NetworkConnection conn = NetObjects.OwnerOf(player);
            return conn != null && conn.IsActive && !conn.IsLocalClient ? conn : null;
        }

        // ------------------------------------------------------------------ server: requests
        /// <summary>A request from its JSON (false when it is unreadable).</summary>
        private static bool TryRead(string json, out AnimalRequest request)
        {
            request = default;
            try
            {
                request = JsonUtility.FromJson<AnimalRequest>(json);
                return true;
            }
            catch (Exception)
            {
                request = default;
                return false;
            }
        }

        [ServerRpc(RequireOwnership = false)]
        private void ServerRequest(string json, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, RequestRpc, json != null ? json.Length : 0))
                return;
            if (conn.IsLocalClient) return;
            CombatEntity player = NetObjects.PlayerOf(conn);
            if (player == null) return; // nobody to answer
            if (string.IsNullOrEmpty(json) || json.Length > MaxRequestLength) return;
            EnsureLimiters();
            if (!requestLimiter.TryTake(conn.ClientId))
            {
                // Only a flood gets here (a window sends one request at a time): answered once a second at most, and only then is the request read, for its number. The rest is dropped unread.
                if (refusalLimiter.TryTake(conn.ClientId) && TryRead(json, out AnimalRequest flood))
                    SendAnswer(conn, Cut(flood.pen, MaxIdLength), new AnimalResult { ok = false, seq = flood.seq, message = "Not so fast." });
                return;
            }
            if (!TryRead(json, out AnimalRequest r)) return;
            string penId = Cut(r.pen, MaxIdLength);
            void Refuse(string why) => SendAnswer(conn, penId, new AnimalResult { ok = false, seq = r.seq, message = why });
            if (!Valid(ref r))
            {
                Refuse("That cannot be done.");
                return;
            }
            // Sending for the veterinarian: at most one every few seconds per client (each visit is real work and money). The
            // slot is taken whatever the request's outcome (a changed fee is refused too), so the text claims no visit.
            if (r.kind == AnimalActionKind.CallVet && !vetLimiter.TryTake(conn.ClientId))
            {
                Refuse("Wait a moment before sending for the veterinarian again.");
                return;
            }
            AnimalPen pen = AnimalDirector.FindPen(r.pen);
            if (pen == null || !pen.interactable)
            {
                Refuse("There is no such pen here.");
                return;
            }
            if (!player.IsAlive || (player.gameObject.scene != pen.gameObject.scene && MobRealms.AreScenesSeparated(player.gameObject.scene, pen.gameObject.scene)))
            {
                Refuse("You cannot tend animals now.");
                return;
            }
            // Where the player stands is the server's own: a request from afar is refused before anything is read.
            if (pen.DistanceFromOutline(player.transform.position) > pen.Rules.workRange + pen.extraReach + 2f)
            {
                Refuse("That is out of reach.");
                return;
            }
            pen.PerformHere(r, player); // answers through SendResult
            // That picture is the one this watcher holds now: the next goes with the next change, not the same one again (unless the connection was over its output budget: then it is still owed).
            if (watchers.TryGetValue(pen.PenId, out Dictionary<int, Watcher> list) && list.TryGetValue(conn.ClientId, out Watcher w))
            {
                bool sent = SendViewTo(conn, pen, player, ref w.bytes);
                w.revision = sent ? AnimalDirector.RevisionOf(pen.PenId) : int.MinValue;
                w.sentAt = Time.unscaledTimeAsDouble;
                w.retryAt = sent ? 0 : w.sentAt + NetPayloadBudget.BackoffSeconds;
                list[conn.ClientId] = w;
            }
            else
            {
                int bytes = 0;
                SendViewTo(conn, pen, player, ref bytes);
            }
        }

        /// <summary>
        /// A well-formed request: a known action, bounded ids, texts and counts, an expected fee within bounds (the rules check
        /// everything else: a care action's id - in the text, bounded like any text -, the fee itself, rights and items).
        /// </summary>
        private static bool Valid(ref AnimalRequest r)
        {
            if (!Enum.IsDefined(typeof(AnimalActionKind), r.kind)) return false;
            r.pen = Cut(r.pen, MaxIdLength);
            r.animal = Cut(r.animal, MaxIdLength);
            r.item = Cut(r.item, MaxIdLength);
            r.text = Cut(r.text, MaxTextLength);
            r.token = Cut(r.token, 64);
            if (string.IsNullOrEmpty(r.pen)) return false;
            if (r.count < 0 || r.count > 1000) return false;
            if (r.expected < 0L) r.expected = 0L;
            else if (r.expected > MaxExpected) r.expected = MaxExpected;
            return true;
        }

        private static string Cut(string s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length > max ? s.Substring(0, max) : s;

        [ServerRpc(RequireOwnership = false)]
        private void ServerWatch(string penId, bool watch, NetworkConnection conn = null)
        {
            if (!NetRpcGuard.Enter(conn, WatchRpc, penId != null ? penId.Length : 0))
                return;
            if (conn.IsLocalClient) return;
            if (string.IsNullOrEmpty(penId) || penId.Length > MaxIdLength) return;
            if (!watch)
            {
                if (watchers.TryGetValue(penId, out Dictionary<int, Watcher> list)) list.Remove(conn.ClientId);
                return;
            }
            EnsureLimiters();
            if (!watchLimiter.TryTake(conn.ClientId)) return; // a street of pens comes into view at once: a burst, then a few a second
            CombatEntity player = NetObjects.PlayerOf(conn);
            AnimalPen pen = AnimalDirector.FindPen(penId);
            if (player == null || pen == null) return;
            if (player.gameObject.scene != pen.gameObject.scene && MobRealms.AreScenesSeparated(player.gameObject.scene, pen.gameObject.scene)) return;
            if (pen.DistanceFromOutline(player.transform.position) > AnimalDatabase.Instance.Rules.hideRadius + WatcherSlack) return;
            AddWatcher(conn, pen, player);
        }

        private void SendAnswer(NetworkConnection conn, string penId, AnimalResult result) =>
            SendText(conn, AnswerData, JsonUtility.ToJson(new Answer { pen = penId ?? "", result = Visible(result) }));

        /// <summary>Only what the player is shown leaves the server.</summary>
        private static AnimalResult Visible(AnimalResult r)
        {
            if (r == null) return new AnimalResult { ok = false, message = "That cannot be done." };
            var v = new AnimalResult { ok = r.ok, seq = r.seq, message = Cut(r.message, 400), animal = Cut(r.animal, MaxIdLength), repeated = r.repeated };
            if (r.lines != null)
                for (int i = 0; i < r.lines.Count && i < 32; i++) v.lines.Add(Cut(r.lines[i], 400));
            return v;
        }

        // ------------------------------------------------------------------ IAnimalNetRelay
        bool IAnimalNetRelay.SendRequest(AnimalRequest request)
        {
            if (!IsRemoteClient) return false;
            request.text = Cut(request.text, MaxTextLength);
            ServerRequest(JsonUtility.ToJson(request));
            return true;
        }

        void IAnimalNetRelay.Watch(string penId, bool watching)
        {
            if (!IsRemoteClient || string.IsNullOrEmpty(penId)) return;
            ServerWatch(penId, watching);
        }

        void IAnimalNetRelay.SendView(CombatEntity player, AnimalPenView view)
        {
            if (!IsServerInitialized || view == null) return;
            NetworkConnection conn = RemoteOf(player);
            if (conn != null) SendText(conn, ViewData, view.ToJson());
        }

        void IAnimalNetRelay.SendResult(CombatEntity player, string penId, AnimalResult result)
        {
            if (!IsServerInitialized) return;
            NetworkConnection conn = RemoteOf(player);
            if (conn != null) SendAnswer(conn, penId, result);
        }

        void IAnimalNetRelay.Open(CombatEntity player, string penId)
        {
            if (!IsServerInitialized) return;
            NetworkConnection conn = RemoteOf(player);
            AnimalPen pen = AnimalDirector.FindPen(penId);
            if (conn == null || pen == null) return;
            // No picture can be made while the animals office is closed: the player is told why (as the host is), nothing opens.
            if (AnimalDirector.Book == null)
            {
                TargetMessage(conn, Cut(string.IsNullOrEmpty(AnimalDirector.Closed) ? "The animals are not kept here." : AnimalDirector.Closed, MaxMessageLength));
                return;
            }
            AddWatcher(conn, pen, player);
            // At the watch cap no picture went with the watch: the window opens with one all the same.
            if (!watchers.TryGetValue(penId, out Dictionary<int, Watcher> list) || !list.ContainsKey(conn.ClientId))
            {
                int bytes = 0;
                SendViewTo(conn, pen, player, ref bytes);
            }
            TargetOpen(conn, penId);
        }

        void IAnimalNetRelay.Tell(CombatEntity player, string text)
        {
            if (!IsServerInitialized || string.IsNullOrEmpty(text)) return;
            NetworkConnection conn = RemoteOf(player);
            if (conn != null) TargetMessage(conn, Cut(text, MaxMessageLength));
        }

        // ------------------------------------------------------------------ client: receiving
        [TargetRpc]
        private void TargetData(NetworkConnection conn, byte kind, int id, short index, short count, byte[] part)
        {
            if (IsServerInitialized) return;
            if (!parts.Add(id, index, count, part, out byte[] whole)) return;
            if (!NetPayload.TryUnpack(whole, out string json)) return;
            try
            {
                switch (kind)
                {
                    case ViewData:
                    {
                        AnimalPenView v = AnimalPenView.FromJson(json);
                        if (v == null) return;
                        FarmClock.FromServer(v.now);
                        AnimalPen pen = AnimalDirector.FindPen(v.id);
                        if (pen == null) return;
                        pen.ReceiveView(v);
                        if (openWhenReady == v.id)
                        {
                            openWhenReady = "";
                            CombatEntity me = AnimalDirector.LocalPlayer();
                            if (me != null) AnimalPenWindow.Show(pen, me);
                        }
                        break;
                    }
                    case AnswerData:
                    {
                        Answer a = JsonUtility.FromJson<Answer>(json);
                        AnimalPen pen = a != null ? AnimalDirector.FindPen(a.pen) : null;
                        CombatEntity me = AnimalDirector.LocalPlayer();
                        if (pen != null && me != null && a.result != null) pen.ReceiveAnswer(me, a.result);
                        else if (me != null && a?.result != null && !a.result.ok) InventoryManager.For(me)?.ShowMessage(a.result.message, InventoryFeedback.Kind.Warning);
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Net] A broken animal message ({e.Message}).");
            }
        }

        [TargetRpc]
        private void TargetOpen(NetworkConnection conn, string penId)
        {
            if (IsServerInitialized || string.IsNullOrEmpty(penId) || penId.Length > MaxIdLength) return;
            AnimalPen pen = AnimalDirector.FindPen(penId);
            CombatEntity me = AnimalDirector.LocalPlayer();
            if (pen == null || me == null) return;
            if (pen.View != null) AnimalPenWindow.Show(pen, me);
            else openWhenReady = penId; // it opens when the picture comes
        }

        [TargetRpc]
        private void TargetMessage(NetworkConnection conn, string text)
        {
            if (IsServerInitialized || string.IsNullOrEmpty(text)) return;
            CombatEntity me = AnimalDirector.LocalPlayer();
            if (me != null) InventoryManager.For(me)?.ShowMessage(text.Length > MaxMessageLength ? text.Substring(0, MaxMessageLength) : text, InventoryFeedback.Kind.Info);
        }
    }
}
#endif
