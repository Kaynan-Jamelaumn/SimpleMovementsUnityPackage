#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Persistence;

namespace GameNet.Cluster
{
    public enum SagaState
    {
        /// <summary>Nothing started.</summary>
        Idle = 0,
        /// <summary>Interactions cancelled, the character is inert, the writes in flight are being settled, the final state is being captured. No hand-off exists yet.</summary>
        Quiescing,
        /// <summary>The hand-off was sent to the hub; its answer is awaited. From here on the character is NEVER written again by this node (a commit may exist).</summary>
        Committing,
        /// <summary>The hand-off is committed (or may be: see <see cref="RedirectSaga.TransferIdKnown"/>). The client is on its way; the session waits for the hub's resolution or for the ticket deadline.</summary>
        Parked,
        /// <summary>TERMINAL: the destination took the character (the session was detached).</summary>
        Accepted,
        /// <summary>TERMINAL: the hub aborted the hand-off (or an abort completed after it was reported aborted); the character is back here.</summary>
        Aborted,
        /// <summary>TERMINAL: the ticket ran out unredeemed (the hub said so, or the deadline did); the character is back here.</summary>
        Expired,
        /// <summary>TERMINAL: the travel did not happen (refused before the commit, or the session was lost).</summary>
        Failed,
    }

    /// <summary>
    /// The saga's timing. The defaults are the design's PLACEHOLDERS (not measurements); <see cref="FromTiming"/> derives them from the cluster timing budget.
    /// <para>Threading: plain data, set before use.</para>
    /// </summary>
    public sealed class SagaOptions
    {
        /// <summary>The safety net: a client that has not left this long after the hand-off was committed is disconnected (so the departure path runs).</summary>
        public long ClientLeaveKickMs = 10_000;
        /// <summary>How long a ticket lives when the hub's answer does not say (the redirect TTL).</summary>
        public long TicketTtlMs = 20_000;
        /// <summary>Slack after the ticket's life before the node gives the hand-off up on its own (the session layer's <c>ParkedGraceMs</c>).</summary>
        public long ParkGraceMs = 5_000;
        /// <summary>The longest the quiesce phase (settle) may take before the travel is given up (nothing was committed yet, so this is safe).</summary>
        public long QuiesceTimeoutMs = 15_000;
        /// <summary>How long to wait before repeating an abort that could not be answered.</summary>
        public long AbortRetryMs = 2_000;
        public int MaxAbortAttempts = 30;
        /// <summary>The most a hub-announced ticket life may be trusted for.</summary>
        public long MaxTicketTtlMs = 120_000;
        /// <summary>The longest the saga waits for the answer of the hand-off request (at least T_rpc plus a margin: the RPC layer has its own timeout, this is the backstop for an answer that is never delivered). Then the outcome is UNKNOWN: the character stays frozen and the hub's word or the deadline decides.</summary>
        public long BeginAnswerTimeoutMs = 30_000;
        /// <summary>The longest one abort request may stay unanswered before it counts as a failed attempt.</summary>
        public long AbortAnswerTimeoutMs = 10_000;
        /// <summary>The longest the saga tries to take a hand-off back (all attempts together) before it gives up: the session layer's own deadline is then the only thing left to decide (Failed, the player is kicked).</summary>
        public long AbortGiveUpMs = 120_000;

        public static SagaOptions FromTiming(ClusterTiming t)
        {
            if (t == null)
                throw new ArgumentNullException(nameof(t));
            return new SagaOptions
            {
                TicketTtlMs = t.RedirectTtlMs,
                QuiesceTimeoutMs = 3L * t.RpcMs,
                AbortRetryMs = Math.Max(250, t.RpcMs / 2),
                BeginAnswerTimeoutMs = 3L * t.RpcMs + t.SlackMs,
                AbortAnswerTimeoutMs = 2L * t.RpcMs,
                AbortGiveUpMs = Math.Max(60_000L, 12L * t.RpcMs),
            };
        }

        public bool Validate(out string why)
        {
            why = "";
            if (ClientLeaveKickMs < 1 || TicketTtlMs < 1 || ParkGraceMs < 0 || QuiesceTimeoutMs < 1 || AbortRetryMs < 1 || MaxAbortAttempts < 1 || MaxTicketTtlMs < TicketTtlMs
                || BeginAnswerTimeoutMs < 1 || AbortAnswerTimeoutMs < 1 || AbortGiveUpMs < 1)
                why = "a saga time is out of range";
            return why.Length == 0;
        }
    }

    /// <summary>The words a player reads about a travel (fixed text: never an id, a secret or an account name).
    /// <para>Threading: constants and pure functions; any thread.</para></summary>
    public static class TravelTexts
    {
        public const string Busy = "You cannot travel right now.";
        public const string SettleFailed = "Something is still being saved. Try again in a moment.";
        public const string ServerBusy = "The server is busy right now. Try again in a moment.";
        public const string NotPossible = "That journey is not possible right now.";
        public const string Lost = "The connection to your character was lost.";
        public const string Aborted = "The journey could not be completed. You are still here.";
        public const string NoCapacity = "All dungeons are busy right now. Try again in a moment.";
        public const string MemberInRun = "A member of your party is already in a dungeon.";
        public const string MemberNotConnected = "A member of your party is not connected.";
        public const string BadPreset = "That dungeon is not available.";
        public const string NotStarting = "The server is not starting dungeons right now.";
        public const string TooMany = "Too many dungeon requests. Wait a moment.";
        public const string AllocateUnknown = "The dungeon could not be confirmed. Try again in a moment.";

        public static string ForBeginStatus(DbStatus status)
        {
            switch (status)
            {
                case DbStatus.Throttled:
                case DbStatus.Unavailable:
                    return ServerBusy;
                case DbStatus.Fenced:
                case DbStatus.NotFound:
                    return Lost;
                default:
                    return NotPossible;
            }
        }

        public static string ForAllocate(AllocateOutcome outcome, AllocateRefusal refusal)
        {
            switch (outcome)
            {
                case AllocateOutcome.NoCapacity:
                    return NoCapacity;
                case AllocateOutcome.Unknown:
                    return AllocateUnknown;
                case AllocateOutcome.Refused:
                    switch (refusal)
                    {
                        case AllocateRefusal.MemberNotConnected: return MemberNotConnected;
                        case AllocateRefusal.MemberInRun: return MemberInRun;
                        case AllocateRefusal.BadPreset: return BadPreset;
                        case AllocateRefusal.Draining:
                        case AllocateRefusal.Maintenance: return NotStarting;
                        case AllocateRefusal.Budget: return TooMany;
                        default: return NotPossible;
                    }
                default:
                    return NotPossible;
            }
        }
    }

    /// <summary>The answer of <see cref="IRunAllocator.Allocate"/> (the hub's <c>AllocateRun</c>).
    /// <para>Threading: plain data handed to the main thread.</para></summary>
    public sealed class AllocateResult
    {
        public AllocateOutcome Outcome;
        public AllocateRefusal Refusal;
        public string RunId = "";
        public string DestNodeId = "";

        public bool IsOk => Outcome == AllocateOutcome.Ok && RealmRoute.IsRunId(RunId);
    }

    /// <summary>
    /// What a city node needs to book a dungeon run before its players travel (spec O2): the hub allocates the run, picks the dungeon node and replies with the run id; the same share key returns the same run. The portal facade calls it ONCE per party,
    /// then starts one <see cref="RedirectSaga"/> per member with the run id. Callback shaped like the other node interfaces.
    /// <para>Threading: main thread only.</para>
    /// </summary>
    public interface IRunAllocator
    {
        void Allocate(string shareKey, string presetKey, IReadOnlyList<string> memberPseudonyms, Action<AllocateResult> done);
    }

    /// <summary>
    /// ONE active saga per session (so per character): a second travel request while the first is in flight (portal spam, a hostile client) is refused at <see cref="RedirectSaga.Begin"/>. With the asynchronous session executor a session stays
    /// <c>Active</c> until the first hand-off request has RUN, so the session state alone cannot exclude it; this guard can. Keyed by the session OBJECT (weakly: it never keeps a session alive).
    /// <para>Threading: thread safe (one lock); the sagas themselves are main-thread only.</para>
    /// </summary>
    internal static class SagaGuard
    {
        private static readonly object Gate = new object();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LiveCharacter, RedirectSaga> Active = new System.Runtime.CompilerServices.ConditionalWeakTable<LiveCharacter, RedirectSaga>();

        /// <summary>True when the saga now owns the session; false while another saga that is not finished owns it.</summary>
        public static bool TryAcquire(LiveCharacter session, RedirectSaga saga)
        {
            lock (Gate)
            {
                if (Active.TryGetValue(session, out RedirectSaga other) && !ReferenceEquals(other, saga) && !other.IsTerminal)
                    return false;
                Active.Remove(session);
                Active.Add(session, saga);
                return true;
            }
        }

        public static void Release(LiveCharacter session, RedirectSaga saga)
        {
            if (session == null)
                return;
            lock (Gate)
            {
                if (Active.TryGetValue(session, out RedirectSaga cur) && ReferenceEquals(cur, saga))
                    Active.Remove(session);
            }
        }
    }

    /// <summary>
    /// The SOURCE side of a redirect: one per travelling character and attempt (and only ONE at a time per session: see <see cref="SagaGuard"/>). It owns the order of the steps that make a hand-off safe:
    /// <list type="number">
    /// <item>cancel the character's trade, duel and windows;</item>
    /// <item>make the character INERT (it can neither act nor be hurt) BEFORE anything is captured;</item>
    /// <item>settle the writes in flight, and only then capture the final state;</item>
    /// <item>send the hand-off to the hub. From the moment it is sent this node never writes the character again: no save, no second commit, no capture (the one exception is a hand-off the hub REFUSED for certain: the capture is then stored like a normal logout);</item>
    /// <item>when the client leaves (in either event order) the session is PARKED (<c>Close(s, null)</c>), never aborted: the client is on its way to redeem the ticket;</item>
    /// <item>the hub resolves: <c>Accepted</c> detaches the session (and never aborts it); <c>Aborted</c>/<c>Expired</c> abort the hand-off and then resume the player (still connected) or release the character (gone);</item>
    /// <item>on its own the saga gives the hand-off up only at ticket expiry plus a grace (the node's monotonic clock), and kicks a client that does not leave.</item>
    /// </list>
    /// What the saga believes about the database is never taken from a status code alone: an answer of <c>Invalid</c> ("no hand-off is pending") is read together with the SESSION'S STATE (<c>Active</c> = the character is back here; <c>Lost</c> or <c>Closed</c> = it is
    /// NOT: the destination owns it or the manager already ended the session, so the player is kicked and removed, never resumed), and a hand-off whose answer was lost (the id is unknown) is RECONCILED through <see cref="IClusterSessions.Settle"/> (the manager adopts the stored hand-off) before
    /// anything is detached or aborted. A hub resolution is accepted for an unknown hand-off only when the session layer confirms the transfer id.
    /// Every failure before the commit leaves inert and ends in <see cref="SagaState.Failed"/>. The state machine is CALLBACK driven and single threaded: the Unity glue calls it from the main thread (events, <see cref="Tick"/>); the interfaces it uses may complete synchronously
    /// (a fake) or later (the asynchronous session facade) and the saga is re-entrancy safe in both cases. Exactly one terminal state is reached and <see cref="Finished"/> is raised once. A callback that never fires is given up by <see cref="Tick"/>
    /// (<see cref="SagaOptions.BeginAnswerTimeoutMs"/>, <see cref="SagaOptions.AbortAnswerTimeoutMs"/>, <see cref="SagaOptions.AbortGiveUpMs"/>).
    /// <para>Threading: main thread only. The saga owns no thread and never calls application code from any thread but the caller's.</para>
    /// </summary>
    public sealed class RedirectSaga
    {
        /// <summary>How many resolutions heard before their hand-off is known are kept (a hub that sends more is hostile or confused: the oldest is dropped).</summary>
        private const int MaxHeard = 8;

        private readonly IClusterSessions sessions;
        private readonly IClusterHost host;
        private readonly Func<long> monoMs;
        private readonly SagaOptions o;

        private LiveCharacter s;
        private long connKey;
        private string characterId = "";
        private string hintText = "";
        private TransferTarget target;

        private SagaState state = SagaState.Idle;
        private string failure = "";
        private bool retryable;
        private int attempt;            // invalidates the callbacks of an attempt that was abandoned
        private bool inertOn;
        private bool clientGone;
        private bool beginInvoked;
        private bool beginAnswered;
        private bool beginRefused;      // the request was refused FOR CERTAIN: nothing was committed
        private bool closedForPark;
        private bool closeInFlight;
        private long nextCloseMs;
        private bool kicked;
        private bool detached;
        private bool abortCalled;
        private bool aborting;
        private bool abortRetryPending;
        private bool abortInFlight;
        private TransferResolution abortKind;
        private int abortAttempts;
        private long nextAbortMs, abortAskedMs, abortStartedMs;
        private string transferId = "";
        private bool idUnknown;
        private long startedMs, commitSentMs, parkedAtMs, deadlineMs;
        private IDictionary<string, string> captured;           // the capture taken for the hand-off (stored only if the request is refused for certain)
        private bool closedWithCapture;
        private readonly Dictionary<string, TransferResolution> heard = new Dictionary<string, TransferResolution>(StringComparer.Ordinal);
        private readonly List<string> heardOrder = new List<string>();
        private bool reconciling, deadlineHit;
        private long nextReconcileMs;
        private int reconcileAttempts;
        private int anomalies;

        /// <summary>Test seam (see <see cref="GlueMutations"/>).</summary>
        internal GlueMutations Mutations { get; set; }

        /// <summary>Called once when a terminal state is reached (the owner logs and drops the saga). Raised on the main thread from inside the call that ended it.</summary>
        public event Action<RedirectSaga> Finished;

        /// <summary>Optional trace sink (fixed phrases and ids: never a secret, never an account name).</summary>
        public Action<string> Log;

        public RedirectSaga(IClusterSessions sessions, IClusterHost host, Func<long> monoMs, SagaOptions options = null)
        {
            this.sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.monoMs = monoMs ?? throw new ArgumentNullException(nameof(monoMs));
            o = options ?? new SagaOptions();
            if (!o.Validate(out string why))
                throw new ArgumentException(why, nameof(options));
        }

        public SagaState State => state;
        public bool IsTerminal => IsTerminalState(state);
        public string TransferId => transferId;
        /// <summary>False when the hand-off's answer was lost: it MAY be committed but its id is not known; the session layer's reconcile (or the hub's resolution, confirmed by the session) names it.</summary>
        public bool TransferIdKnown => !idUnknown && transferId.Length > 0;
        /// <summary>Why a <see cref="SagaState.Failed"/> saga failed (a fixed phrase).</summary>
        public string Failure => failure;
        /// <summary>A failure before the commit that may succeed if tried again (the server was busy).</summary>
        public bool Retryable => retryable;
        public bool ClientGone => clientGone;
        public bool InertEntered => inertOn;
        public string CharacterId => characterId;
        /// <summary>The monotonic time at which a parked hand-off is given up (0 before the commit).</summary>
        public long DeadlineMs => deadlineMs;
        /// <summary>Events that made no sense (a resolution for another transfer or character, a conflicting second resolution): counted, never acted on.</summary>
        public int Anomalies => anomalies;

        /// <summary>
        /// True from the moment the hand-off was sent until it is known to have been refused: the player's departure path must then NOT capture or save the character (pass null to <c>Close</c>); the session manager parks it. The Unity glue asks this in
        /// <c>OnPlayerStopping</c>. After a certain refusal it is false again (nothing was handed off: the normal logout stores the character).
        /// </summary>
        public bool CaptureForbidden => beginInvoked && !beginRefused;

        private static bool IsTerminalState(SagaState st) => st == SagaState.Accepted || st == SagaState.Aborted || st == SagaState.Expired || st == SagaState.Failed;

        private void Note(string text)
        {
            try { Log?.Invoke(text); }
            catch (Exception) { /* a logger that throws must not break the machine */ }
        }

        private bool Enter(SagaState next)
        {
            if (IsTerminalState(state))
                return false;
            state = next;
            if (IsTerminalState(next))
            {
                attempt++;
                if (s != null)
                    SagaGuard.Release(s, this);
                Note("saga " + characterId + ": " + next + (failure.Length > 0 ? " (" + failure + ")" : ""));
                Action<RedirectSaga> h = Finished;
                if (h != null)
                {
                    try { h(this); }
                    catch (Exception e) { Note("saga finish handler threw " + e.GetType().Name); }
                }
            }
            return true;
        }

        // ================================================================== begin
        /// <summary>
        /// Starts a travel. False (with a fixed phrase for the player) when it cannot start NOW: the saga is not idle, another saga of this session is still running, the session is not Active, the request is not valid, the node may not send anybody
        /// (draining, fenced, no hub link) or the player is not connected. True means the quiesce has begun; the outcome is <see cref="State"/> and <see cref="Finished"/>.
        /// </summary>
        public bool Begin(LiveCharacter session, long connectionKey, RemoteTravelRequest request, out string refusal)
        {
            refusal = "";
            if (state != SagaState.Idle)
            {
                refusal = TravelTexts.Busy;
                return false;
            }
            if (session == null || request == null || string.IsNullOrEmpty(session.CharacterId) || !request.Validate(out _))
            {
                refusal = TravelTexts.NotPossible;
                return false;
            }
            if (session.State != SessionState.Active)
            {
                refusal = TravelTexts.Busy;
                return false;
            }
            string why;
            bool can;
            try { can = host.CanBeginTravel(out why); }
            catch (Exception) { can = false; why = TravelTexts.NotPossible; }
            if (!can)
            {
                refusal = string.IsNullOrEmpty(why) ? TravelTexts.NotPossible : why;
                return false;
            }
            bool connected;
            try { connected = host.IsConnected(connectionKey); }
            catch (Exception) { connected = false; }
            if (!connected)
            {
                refusal = TravelTexts.NotPossible;
                return false;
            }
            if (!SagaGuard.TryAcquire(session, this))
            {
                refusal = TravelTexts.Busy;   // a travel of this character is already under way: this one neither captures nor touches the character's inert state
                return false;
            }

            s = session;
            connKey = connectionKey;
            characterId = session.CharacterId;
            hintText = request.Hint != null ? request.Hint.ToText() : "";
            target = new TransferTarget
            {
                DestRole = request.DestRole,
                RunId = request.RunId ?? "",
                DestRealm = request.DestRole == NodeRole.Dungeon ? RealmRoute.DungeonRealm(request.RunId) : (string.IsNullOrEmpty(request.DestRealm) ? RealmRoute.City : request.DestRealm),
            };
            startedMs = monoMs();
            attempt++;
            int token = attempt;
            state = SagaState.Quiescing;

            try
            {
                host.CancelInteractions(characterId);
                if ((Mutations & GlueMutations.SagaInertAfterBegin) == 0)
                    EnterInert();
                sessions.Settle(s, (ok, reason) => OnSettled(token, ok));
            }
            catch (Exception e)
            {
                if (state == SagaState.Quiescing && token == attempt)
                    FailBeforeCommit(TravelTexts.NotPossible, false, tell: true);
                Note("saga begin threw " + e.GetType().Name);
            }
            return true;
        }

        private void EnterInert()
        {
            if (inertOn)
                return;
            inertOn = true;
            host.MakeInert(characterId);
        }

        private void ExitInert()
        {
            if (!inertOn)
                return;
            inertOn = false;
            try { host.ResumeFromInert(characterId); }
            catch (Exception e) { Note("resume from inert threw " + e.GetType().Name); }
        }

        private void FailBeforeCommit(string text, bool canRetry, bool tell)
        {
            if (IsTerminalState(state))
                return;
            ExitInert();
            failure = text;
            retryable = canRetry;
            bool say = tell && !clientGone;
            Enter(SagaState.Failed);
            if (say)
            {
                try { host.Tell(characterId, text); }
                catch (Exception) { }
            }
        }

        private void OnSettled(int token, bool ok)
        {
            if (token != attempt || state != SagaState.Quiescing)
                return; // an attempt that was abandoned (the client left, the quiesce timed out)
            if (!ok)
            {
                FailBeforeCommit(TravelTexts.SettleFailed, true, tell: true);
                return;
            }
            IDictionary<string, string> sections;
            bool got;
            try { got = host.TryCaptureFinalState(characterId, hintText, out sections); }
            catch (Exception) { got = false; sections = null; }
            if (!got || sections == null)
            {
                FailBeforeCommit(TravelTexts.NotPossible, false, tell: true);
                return;
            }
            captured = sections;
            state = SagaState.Committing;
            beginInvoked = true;
            beginAnswered = false;
            commitSentMs = monoMs();
            try
            {
                sessions.BeginTransfer(s, target, sections, OnBegun);
                if ((Mutations & GlueMutations.SagaInertAfterBegin) != 0)
                    EnterInert(); // the defect: the freeze comes after the request left
            }
            catch (Exception e)
            {
                Note("begin transfer threw " + e.GetType().Name);
                // the call may or may not have reached the hub: treat it as an unknown outcome (the safe direction: stay frozen)
                OnBegun(BeginTransferResult.Fail(DbStatus.Unavailable, "", unknown: true));
            }
        }

        private void OnBegun(BeginTransferResult r)
        {
            if (state != SagaState.Committing || beginAnswered)
                return;
            beginAnswered = true;
            if (r == null)
                r = BeginTransferResult.Fail(DbStatus.Unavailable, "", unknown: true);
            long now = monoMs();
            if (r.IsOk || r.OutcomeUnknown)
            {
                long ttl = r.IsOk && r.TicketTtlMs > 0 ? Math.Min(r.TicketTtlMs, o.MaxTicketTtlMs) : o.TicketTtlMs;
                transferId = r.IsOk ? (r.TransferId ?? "") : "";
                idUnknown = transferId.Length == 0;
                parkedAtMs = now;
                deadlineMs = now + ttl + o.ParkGraceMs;
                nextCloseMs = 0;
                nextReconcileMs = 0;
                Enter(SagaState.Parked);
                Note("saga " + characterId + ": hand-off " + (idUnknown ? "outcome unknown" : "committed " + transferId));
                if (!idUnknown)
                {
                    // a resolution that overtook the answer and names this transfer is applied now
                    if (heard.TryGetValue(transferId, out TransferResolution kind))
                    {
                        ForgetHeard();
                        ApplyResolution(kind);
                    }
                    ForgetHeard();
                }
                else if (heard.Count > 0)
                    StartReconcile();   // the hub already spoke: find out (through the session layer) whether it was about this hand-off
                if (!IsTerminalState(state) && clientGone)
                    ParkClose();
                return;
            }
            // refused or failed for certain: nothing was committed
            ForgetHeard();
            beginRefused = true;
            ExitInert();
            failure = TravelTexts.ForBeginStatus(r.Status);
            retryable = r.Status == DbStatus.Throttled || r.Status == DbStatus.Unavailable;
            bool lost = r.Status == DbStatus.Fenced || r.Status == DbStatus.NotFound;
            bool gone = clientGone || !SafeConnected();
            Enter(SagaState.Failed);
            if (lost)
            {
                SafeKick("session lost");
                return;
            }
            if (gone)
            {
                // the player left while the request was out and nothing was handed off: the capture holds the progress since the last autosave, so it is stored like a normal logout (never done for an unknown outcome)
                if (!closedWithCapture)
                    SafeClose(captured);
                return;
            }
            try { host.Tell(characterId, failure); }
            catch (Exception) { }
        }

        private bool SafeConnected()
        {
            try { return host.IsConnected(connKey); }
            catch (Exception) { return false; }
        }

        private void SafeKick(string reason)
        {
            try { host.KickConnection(connKey, reason); }
            catch (Exception e) { Note("kick threw " + e.GetType().Name); }
        }

        private void SafeClose(IDictionary<string, string> finalSections)
        {
            try { sessions.Close(s, finalSections, r => { }); }
            catch (Exception e) { Note("close threw " + e.GetType().Name); }
        }

        private void SafeDespawn(DespawnReason why)
        {
            try { host.Despawn(characterId, why); }
            catch (Exception e) { Note("despawn threw " + e.GetType().Name); }
        }

        private void ForgetHeard()
        {
            heard.Clear();
            heardOrder.Clear();
        }

        private void Hear(string id, TransferResolution kind)
        {
            if (heard.ContainsKey(id))
            {
                anomalies++;   // a repeat, or a conflicting second word for one transfer: the first stands
                return;
            }
            if (heardOrder.Count >= MaxHeard)
            {
                heard.Remove(heardOrder[0]);
                heardOrder.RemoveAt(0);
                anomalies++;
            }
            heard[id] = kind;
            heardOrder.Add(id);
        }

        // ================================================================== the client leaves
        /// <summary>
        /// The player's connection is gone (the network library's event OR the despawn, whichever comes first; the second is a no-op). Before the request is sent the saga abandons the travel (the normal logout closes the character); while the request
        /// is out the capture is queued behind it for the session layer to decide (it stores it if the request is refused and ignores it if a redirect is out); after the commit the session is PARKED: the client is on its way to the destination and the
        /// hand-off must not be aborted.
        /// </summary>
        public void OnClientGone()
        {
            if (clientGone)
            {
                if (state == SagaState.Parked && !aborting && !detached && !closedForPark && !closeInFlight)
                    ParkClose(); // a second event is also a retry of a close that did not complete
                return;
            }
            clientGone = true;
            switch (state)
            {
                case SagaState.Quiescing:
                    attempt++;
                    ExitInert();
                    failure = "the player left before the travel started";
                    Enter(SagaState.Failed);
                    break;
                case SagaState.Committing:
                    if (!closedWithCapture && captured != null)
                    {
                        // queued behind the request in the session's serial order: a refused request then stores the capture and releases the character; a request that went through parks the session and the manager ignores the sections
                        closedWithCapture = true;
                        SafeClose(captured);
                    }
                    break;
                case SagaState.Parked:
                    if (!aborting && !detached)
                        ParkClose();
                    break;
            }
        }

        private void ParkClose()
        {
            if (closedForPark || closeInFlight || IsTerminalState(state))
                return;
            closeInFlight = true;
            int token = attempt;
            try
            {
                if ((Mutations & GlueMutations.SagaCloseAbortsParked) != 0)
                {
                    sessions.AbortTransfer(s, r => closeInFlight = false); // the original defect
                    closedForPark = true;
                    return;
                }
                IDictionary<string, string> final = null;
                if ((Mutations & GlueMutations.SagaSecondSaveOnDespawn) != 0)
                    host.TryCaptureFinalState(characterId, hintText, out final); // the defect: a second write after the hand-off began
                sessions.Close(s, final, r =>
                {
                    closeInFlight = false;
                    if (r != null && (r.Status == DbStatus.Ok || r.Queued))
                        closedForPark = true;
                    else
                        nextCloseMs = monoMs() + o.AbortRetryMs;
                });
            }
            catch (Exception e)
            {
                closeInFlight = false;
                nextCloseMs = monoMs() + o.AbortRetryMs;
                Note("park close threw " + e.GetType().Name);
            }
        }

        // ================================================================== the hub resolves
        /// <summary>
        /// The hub says how the redirect ended, WITHOUT saying whose it was. Prefer <see cref="OnTransferResolved(string,string,TransferResolution)"/> (the hub's message names the character): a saga whose hand-off id is unknown applies a resolution only when the session
        /// layer confirms the id, so a node that routes every resolution to every saga stays correct, but it costs a reconcile per stray message.
        /// </summary>
        public void OnTransferResolved(string resolvedTransferId, TransferResolution resolution) => Resolved(resolvedTransferId, resolution);

        /// <summary>
        /// The hub says how the redirect of <paramref name="resolvedCharacterId"/> ended (what <c>NodeTransferResolved</c> carries). A resolution for ANOTHER character changes nothing (counted in <see cref="Anomalies"/>). Repeats, late events and events for another transfer
        /// change nothing either; a resolution that arrives before the hand-off's own answer is kept (a small bounded set, one per transfer id) and applied when the answer names the same transfer.
        /// </summary>
        public void OnTransferResolved(string resolvedCharacterId, string resolvedTransferId, TransferResolution resolution)
        {
            if (!string.Equals(resolvedCharacterId, characterId, StringComparison.Ordinal))
            {
                anomalies++;
                return;
            }
            Resolved(resolvedTransferId, resolution);
        }

        private void Resolved(string resolvedTransferId, TransferResolution resolution)
        {
            if (!Enum.IsDefined(typeof(TransferResolution), resolution))
            {
                anomalies++;
                return;
            }
            switch (state)
            {
                case SagaState.Committing:
                    if (!string.IsNullOrEmpty(resolvedTransferId))
                        Hear(resolvedTransferId, resolution);
                    else
                        anomalies++;
                    return;
                case SagaState.Parked:
                    if (string.IsNullOrEmpty(resolvedTransferId))
                    {
                        anomalies++;
                        return;
                    }
                    if (!idUnknown)
                    {
                        if (!string.Equals(resolvedTransferId, transferId, StringComparison.Ordinal))
                        {
                            anomalies++;
                            return;
                        }
                        ApplyResolution(resolution);
                        return;
                    }
                    // the id of this hand-off is not known: the word is kept and checked against what the session layer says is stored
                    Hear(resolvedTransferId, resolution);
                    StartReconcile();
                    return;
                default:
                    anomalies++; // Idle, Quiescing: nothing of ours; terminal: a repeat or a conflicting second word
                    return;
            }
        }

        // ---- reconciling a hand-off whose answer was lost
        /// <summary>
        /// Asks the session layer to reconcile (<see cref="IClusterSessions.Settle"/>: the manager reads the character and ADOPTS a hand-off that was stored although its answer was lost). Nothing is detached or aborted for an unknown hand-off before this ran:
        /// the manager's Detach and Abort do nothing for a session that has not adopted it.
        /// </summary>
        private void StartReconcile()
        {
            if (reconciling || IsTerminalState(state) || detached || aborting || !idUnknown)
                return;
            if (monoMs() < nextReconcileMs)
                return;   // a reconcile just found nothing: stray words do not make the session layer read the database again at once (Tick tries again)
            reconciling = true;
            int token = attempt;
            try
            {
                sessions.Settle(s, (ok, reason) => OnReconciled(token, ok));
            }
            catch (Exception e)
            {
                reconciling = false;
                Note("reconcile threw " + e.GetType().Name);
                ScheduleReconcileRetry();
            }
        }

        private void ScheduleReconcileRetry()
        {
            reconcileAttempts++;   // only an inconclusive reconcile counts: stray words never use the attempts up
            if (reconcileAttempts >= o.MaxAbortAttempts)
            {
                // the session layer cannot be asked: its own deadline decides; this saga stops pretending to know
                failure = "the hand-off could not be settled";
                Enter(SagaState.Failed);
                SafeKick("hand-off unresolved");
                SafeClose(null);   // park the session: the manager then ends the hand-off at its own deadline, whether or not the departure event ever comes
                return;
            }
            nextReconcileMs = monoMs() + o.AbortRetryMs;
        }

        private void OnReconciled(int token, bool ok)
        {
            if (token != attempt || IsTerminalState(state) || !reconciling)
                return;
            reconciling = false;
            if (!idUnknown)
                return;
            SessionState st = s.State;
            if (st == SessionState.Lost || st == SessionState.Closed)
            {
                // the destination owns the character (Lost) or the manager already ended the session (Closed): when the hub said Accepted this is the Accepted end
                SessionEnded(heard.ContainsValue(TransferResolution.Accepted));
                return;
            }
            string stored = s.TransferId ?? "";
            if ((st == SessionState.InTransit || st == SessionState.Parked) && stored.Length > 0)
            {
                // the manager adopted the stored hand-off: its id is known now
                transferId = stored;
                idUnknown = false;
                Note("saga " + characterId + ": the unanswered hand-off was found stored as " + transferId);
                if (heard.TryGetValue(transferId, out TransferResolution kind))
                {
                    anomalies += heard.Count - 1;
                    ForgetHeard();
                    ApplyResolution(kind);
                    return;
                }
                anomalies += heard.Count;
                ForgetHeard();
                if (deadlineHit)
                    ApplyResolution(TransferResolution.Expired);
                return;
            }
            if (st == SessionState.Active && ok)
            {
                // settled and still ours: nothing of this hand-off is stored
                anomalies += heard.Count;
                ForgetHeard();
                nextReconcileMs = monoMs() + o.AbortRetryMs;
                if (deadlineHit)
                    NoHandOffStored();
                return;
            }
            ScheduleReconcileRetry(); // the database could not be asked (or the session is closing): try again
        }

        /// <summary>The deadline passed, the hand-off's answer was lost and the session layer found nothing stored: there is no hand-off, the character is here.</summary>
        private void NoHandOffStored()
        {
            Note("saga " + characterId + ": no hand-off is stored; the character stays here");
            CharacterIsBack(SagaState.Expired);
        }

        /// <summary>The session ended without this saga's word (lost to the destination, or closed): the character is NOT here. The player is kicked and removed, never resumed; a lost session is forgotten. <paramref name="accepted"/>: the hub said the destination took it.</summary>
        private void SessionEnded(bool accepted = false)
        {
            aborting = false;
            reconciling = false;
            abortInFlight = false;
            ForgetHeard();
            if (accepted)
            {
                detached = true;
                Enter(SagaState.Accepted);
            }
            else
            {
                failure = "the session ended";
                Enter(SagaState.Failed);
            }
            if (s.State == SessionState.Lost)
                SafeClose(null);   // the manager forgets a lost session on its close
            SafeKick(accepted ? "moved" : "session lost");
            SafeDespawn(accepted ? DespawnReason.Moved : DespawnReason.Kicked);
        }

        private void CharacterIsBack(SagaState terminal)
        {
            aborting = false;
            bool gone = clientGone || !SafeConnected();
            Enter(terminal);
            if (gone)
            {
                SafeClose(null); // a parked session was released by the abort; this is the idempotent backstop for one that was not
                SafeDespawn(DespawnReason.Left);
            }
            else
            {
                ExitInert();
                try { host.Tell(characterId, TravelTexts.Aborted); }
                catch (Exception) { }
            }
        }

        private void ApplyResolution(TransferResolution resolution)
        {
            if (detached || abortCalled || IsTerminalState(state))
            {
                anomalies++;
                return;
            }
            if (resolution == TransferResolution.Accepted)
            {
                detached = true;
                sessions.Detach(s);
                if ((Mutations & GlueMutations.SagaDetachAndAbort) != 0)
                    sessions.AbortTransfer(s, r => { });
                Enter(SagaState.Accepted);
                // the player object (if the client is slow to leave) is removed WITHOUT a save: the database holds the truth
                if (SafeConnected())
                    SafeKick("moved");
                SafeDespawn(DespawnReason.Moved);
                return;
            }
            abortCalled = true;
            aborting = true;
            abortKind = resolution;
            abortAttempts = 0;
            abortStartedMs = monoMs();
            CallAbort();
        }

        private void CallAbort()
        {
            abortRetryPending = false;
            abortAttempts++;
            abortInFlight = true;
            abortAskedMs = monoMs();
            int token = attempt;
            try
            {
                sessions.AbortTransfer(s, r => OnAborted(token, r));
            }
            catch (Exception e)
            {
                abortInFlight = false;
                Note("abort threw " + e.GetType().Name);
                ScheduleAbortRetry();
            }
        }

        private void ScheduleAbortRetry()
        {
            if (abortAttempts >= o.MaxAbortAttempts)
            {
                AbortGiveUp();
                return;
            }
            abortRetryPending = true;
            nextAbortMs = monoMs() + o.AbortRetryMs;
        }

        private void AbortGiveUp()
        {
            aborting = false;
            abortInFlight = false;
            failure = "the hand-off could not be taken back";
            Enter(SagaState.Failed);
            SafeKick("hand-off unresolved");
            SafeClose(null);   // park the session: the manager then takes the character back at its own deadline, whether or not the departure event ever comes (a kicked client that never reports its departure must not leave the character in transit)
        }

        private void OnAborted(int token, TransferOutcome r)
        {
            if (!aborting || token != attempt || IsTerminalState(state))
                return;
            abortInFlight = false;
            DbStatus status = r != null ? r.Status : DbStatus.Unavailable;
            if (status == DbStatus.Ok)
            {
                CharacterIsBack(abortKind == TransferResolution.Expired ? SagaState.Expired : SagaState.Aborted);
                return;
            }
            if (status == DbStatus.Invalid)
            {
                // "no hand-off is pending" is NOT proof that the character is back: the manager says it for an Active session (back), but also for a session that is Lost (the destination owns the character) or Closed (the manager already applied
                // the hub's Accepted or released it). Only the session's own state tells which.
                SessionState st = s.State;
                if (st == SessionState.Active)
                {
                    CharacterIsBack(abortKind == TransferResolution.Expired ? SagaState.Expired : SagaState.Aborted);
                    return;
                }
                if (st == SessionState.InTransit || st == SessionState.Parked)
                {
                    ScheduleAbortRetry(); // the state moved on while the answer travelled: ask again
                    return;
                }
                SessionEnded();
                return;
            }
            if (status == DbStatus.Fenced || status == DbStatus.NotFound)
            {
                aborting = false;
                failure = "the session is lost";
                Enter(SagaState.Failed);
                SafeKick("session lost");
                SafeDespawn(DespawnReason.Kicked);
                return;
            }
            ScheduleAbortRetry(); // Unavailable, Throttled, Denied, Conflict...: not terminal for the character; try again
        }

        // ================================================================== time
        /// <summary>Drives the timers (the main loop calls it about once a second): the quiesce timeout, the hand-off answer timeout, the ticket deadline, the safety-net kick, retries (and timeouts) of a close, a reconcile or an abort, and a backstop that notices a vanished connection.</summary>
        public void Tick()
        {
            if (state == SagaState.Idle || IsTerminalState(state))
                return;
            long now = monoMs();
            if (!clientGone && !SafeConnected())
                OnClientGone();
            if (IsTerminalState(state))
                return;
            switch (state)
            {
                case SagaState.Quiescing:
                    if (now - startedMs >= o.QuiesceTimeoutMs)
                    {
                        attempt++;
                        FailBeforeCommit(TravelTexts.ServerBusy, true, tell: true);
                    }
                    break;
                case SagaState.Committing:
                    if (!beginAnswered && now - commitSentMs >= o.BeginAnswerTimeoutMs)
                    {
                        // no answer ever came: the request may have been committed. The character stays frozen and the hub's word or the deadline decides (a late answer is ignored).
                        Note("saga " + characterId + ": the hand-off request got no answer in time");
                        OnBegun(BeginTransferResult.Fail(DbStatus.Unavailable, "", unknown: true));
                    }
                    break;
                case SagaState.Parked:
                    if (detached)
                        break;
                    if (aborting)
                    {
                        if (abortInFlight && now - abortAskedMs >= o.AbortAnswerTimeoutMs)
                        {
                            abortInFlight = false;   // no answer: a failed attempt (a late answer is still accepted)
                            ScheduleAbortRetry();
                        }
                        if (aborting && now - abortStartedMs >= o.AbortGiveUpMs)
                        {
                            AbortGiveUp();
                            break;
                        }
                        if (aborting && abortRetryPending && now >= nextAbortMs)
                            CallAbort();
                        break;
                    }
                    if ((Mutations & GlueMutations.SagaDeadlineIgnored) == 0 && now >= deadlineMs)
                    {
                        if (idUnknown)
                        {
                            // the id was never learned: reconcile first, so that the abort (or the finding that nothing is stored) is based on what the session layer knows
                            if (!deadlineHit)
                                Note("saga " + characterId + ": the ticket deadline passed with no resolution (hand-off id unknown)");
                            deadlineHit = true;
                            if (!reconciling && now >= nextReconcileMs)
                                StartReconcile();
                            break;
                        }
                        Note("saga " + characterId + ": the ticket deadline passed with no resolution");
                        ApplyResolution(TransferResolution.Expired);
                        break;
                    }
                    if (idUnknown && heard.Count > 0 && !reconciling && now >= nextReconcileMs)
                        StartReconcile();   // a retry: the database could not be asked when the hub spoke
                    if (!clientGone && !kicked && now - parkedAtMs >= o.ClientLeaveKickMs)
                    {
                        kicked = true;
                        SafeKick("the redirect was not followed");
                    }
                    if (clientGone && !closedForPark && !closeInFlight && now >= nextCloseMs)
                        ParkClose();
                    break;
            }
        }

        public override string ToString() => "RedirectSaga(" + state + (transferId.Length > 0 ? " " + transferId : "") + ")";
    }
}
#endif
