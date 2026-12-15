using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Accounts
{
    public enum GatewayEventKind
    {
        /// <summary>The client logged in (or made an account).</summary>
        Authenticated = 0,
        /// <summary>The client chose a character and wants to play it: the game server opens it and answers with <see cref="IAccountGateway.ReportEnter"/>.</summary>
        EnterWorld,
        /// <summary>The client wants to go back to the character list: the game server stores the player, removes it and answers with <see cref="IAccountGateway.ReportWorldLeft"/>.</summary>
        LeaveWorld,
        /// <summary>The client arrived with a redirect secret that the hub verified: the game server accepts the transfer.</summary>
        Redeemed,
        /// <summary>The gateway wants this client disconnected (abuse, a failed channel, a timeout).</summary>
        Kick,
        /// <summary>The client's account session ended.</summary>
        Closed,
    }

    public sealed class GatewayEvent
    {
        public GatewayEventKind Kind;
        public long ConnKey;
        public string AccountId = "";
        public string AccountName = "";
        public string CharacterId = "";
        public string TransferId = "";
        public string Reason = "";
        /// <summary>For <see cref="GatewayEventKind.Authenticated"/>: the account is at least <see cref="ConnectionGuardOptions.SharedAccountMinAgeMs"/> old, so it may count toward "this address is shared".</summary>
        public bool AccountEstablished;
        /// <summary>For <see cref="GatewayEventKind.Closed"/>: the relay itself ended the session (the connection is gone), so there is nobody to disconnect.</summary>
        public bool ByRelay;
        /// <summary>For <see cref="GatewayEventKind.Closed"/>: the session was ended because the client misbehaved (too many invalid requests, a tampered channel, too many handshakes), not because it logged out or timed out.</summary>
        public bool Abuse;
    }

    /// <summary>
    /// What the game server's relay talks to. The gateway terminates the CLIENTS' secure channel: the relay hands it opaque frames and passes back opaque
    /// frames, so the game server never sees a password (nor anything else a client sends to the account service). The same interface is implemented in process
    /// (<see cref="LocalAccountGateway"/>: single-process mode) and by a client of the hub (cluster mode).
    /// <para>Calls may come from any thread. Results arrive through <see cref="SendToClient"/> and <see cref="Event"/>: the results of slow work (a login, a character list) on the thread that calls <see cref="Pump"/> (a game
    /// calls it from its main thread every frame); replies that are produced at once (the answer to a key query, a cookie, "busy", "outdated", a refusal or a kick) on the thread that called the gateway
    /// (<see cref="OnClientFrame"/>, <see cref="OpenClient"/>). Every callback runs while the gateway's own lock is held: a subscriber must not wait for another thread that calls into the gateway, and should hand
    /// Unity objects and slow work to its own thread. A subscriber that throws is isolated (logged and counted); it cannot break the conversation with the client.</para>
    /// </summary>
    public interface IAccountGateway : IDisposable
    {
        /// <summary>The server's identity public key (clients pin it).</summary>
        byte[] ServerPublicKey { get; }

        /// <summary>
        /// A client connected. <paramref name="remoteIp"/> is the address TEXT the network library reported (any form: <see cref="GameNet.Security.AddressKey"/> normalises it; empty or unreadable is a shared, limited
        /// pool, never an exemption). <paramref name="isLocalHost"/> is the ONE exemption from the per-address limits and must come from the library's own "this is the host's own client" flag, never from an address.
        /// </summary>
        void OpenClient(long connKey, string remoteIp, bool isLocalHost);

        /// <summary>
        /// A frame arrived from the client (a key query, a hello, a cookie hello, or a secure frame). Its LENGTH is checked first, against what the connection's state allows, before anything is copied, queued or
        /// authenticated: a frame of another size is a strike of 5 and a kick.
        /// </summary>
        void OnClientFrame(long connKey, byte[] frame);

        /// <summary>The client's connection ended.</summary>
        void CloseClient(long connKey);

        /// <summary>
        /// The relay saw this connection do something it should not (an RPC before logging in, a flood): adds strike points (fractions are fine), and the connection is kicked when they add up. Its ADDRESS is only
        /// ever banned when the connection had proven it (its secure channel came up), had not logged in, and the address is not a shared one: abuse in the world never bans an address.
        /// </summary>
        void Violation(long connKey, string reason, double weight);

        /// <summary>The answer to <see cref="GatewayEventKind.EnterWorld"/> (or <see cref="GatewayEventKind.Redeemed"/>): the character is open and the player is being spawned, or why not.</summary>
        void ReportEnter(long connKey, bool ok, string message);

        /// <summary>The answer to <see cref="GatewayEventKind.LeaveWorld"/>: the player was stored and removed.</summary>
        void ReportWorldLeft(long connKey);

        /// <summary>Runs finished work and timers on the calling thread.</summary>
        void Pump();

        event Action<long, byte[]> SendToClient;
        event Action<GatewayEvent> Event;
    }

    /// <summary>Checks (and may tidy) a character a player asks to make. The game process supplies one that knows the rules (races, classes...); the hub, which does not, uses <see cref="OpaqueProfileValidator"/>.</summary>
    public interface IProfileValidator
    {
        /// <param name="normalizedProfile">What is stored (possibly rewritten).</param>
        /// <param name="card">The one line for the character list.</param>
        bool TryValidate(string name, string profileCode, out string normalizedProfile, out string card, out string error);
    }

    /// <summary>Accepts a profile that is printable text up to the size limit and stores it as it is (the game server that loads the character applies its own rules then).</summary>
    public sealed class OpaqueProfileValidator : IProfileValidator
    {
        public bool TryValidate(string name, string profileCode, out string normalizedProfile, out string card, out string error)
        {
            normalizedProfile = null;
            card = "New character";
            error = "";
            if (!Validate.Text(profileCode, 2, AccountLimits.ProfileText, allowNewlines: true))
            {
                error = "That character could not be read.";
                return false;
            }
            normalizedProfile = profileCode;
            return true;
        }
    }

    /// <summary>Tells the database service that a client of a game server may now take a character (the grant a node needs before it can lease it). Null in single-process mode.</summary>
    public interface IEnterGrantSink
    {
        void Authorize(string accountId, string characterId, string transferId);
    }

    public sealed class RedeemOutcome
    {
        public bool Ok;
        public string Message = "";
        public string AccountId = "";
        public string AccountName = "";
        public string CharacterId = "";
    }

    /// <summary>Checks the secret a client brings after a redirect (the hub does, against the transfer in the database).</summary>
    public interface IRedeemService
    {
        RedeemOutcome Redeem(string transferId, byte[] secret);
    }

    /// <summary>What the server tells and allows clients.</summary>
    public sealed class AccountSettings
    {
        public string ServerName = "Server";
        public bool AllowRegistration = true;
        /// <summary>The host's own client may log in without a password (the quick local run).</summary>
        public bool AllowDevLoginForHost;
        /// <summary>Any client may use the dev login (never on a server other people can reach).</summary>
        public bool AllowDevLoginForAll;
        public string DevAccountName = "dev";
        public bool AutoEnterLastCharacter = true;
        public int MaxCharactersPerAccount = 5;
        /// <summary>
        /// An operator's switch for a launch, a closed beta or a flood: registering needs one of <see cref="InviteCodes"/>. With it on and no code in the book NOBODY can register (it fails closed). Existing accounts
        /// log in as always. Off by default: registration is open (still limited per address, per network and per server).
        /// </summary>
        public bool InviteCodeRequired;
        /// <summary>The operator's invitation codes, kept only as keyed hashes in memory (see <see cref="InviteCodeBook"/>). Used only while <see cref="InviteCodeRequired"/> is on.</summary>
        public InviteCodeBook InviteCodes = new InviteCodeBook();
        /// <summary>
        /// The builds of the game that may log in (see <see cref="ClientBuildGate"/>; parse an operator's text with <see cref="ClientBuildGate.ParseAccepted"/>). Empty (the default) = the gate is off and every build logs in.
        /// </summary>
        public List<string> AcceptedClientBuilds = new List<string>();
    }

    /// <summary>
    /// <see cref="AccountWorkQueue.Run"/> had no room: every worker is busy and the queue is full. The caller answers "the server is busy, try again in a moment" and KEEPS the client connected
    /// (a client that asks while the server is flooded is not an attacker). Thrown synchronously: nothing was queued.
    /// </summary>
    public sealed class BusyException : Exception
    {
        public BusyException() : base("The server is busy.")
        {
        }
    }

    /// <summary>
    /// Runs slow work (password hashing, the secure handshake, database calls) on a small FIXED set of dedicated background threads (<c>ThreadPriority.BelowNormal</c>: in a game process a flood of
    /// logins must not take the CPU the game's own threads need) and applies the results later, on the thread that calls <see cref="Pump"/>: a game's main thread never waits for a hash.
    /// <para><b>Why not the thread pool.</b> The pool is shared with everything else in the process (heartbeats, saves, the hub's links). A login flood that fills it, or parks threads waiting for a hashing slot,
    /// starves the persistence plane and every player pays for one attacker. Here the auth plane owns its threads: their number is the number of slots (<c>workers</c>, default half the cores) and the queue behind them is
    /// BOUNDED to the same number (<c>queueCapacity</c>): a deep queue only adds latency for the people waiting behind a flood.</para>
    /// <para><b>Two lanes.</b> <see cref="Run"/> is the BULK lane (handshakes, registrations, logins from addresses the account was never seen at): a stranger's work. <see cref="RunPriority"/> is the PRIORITY lane (a resume token, a
    /// login of an account from an address it is known at, and every request of an already logged-in session): work that costs one indexed read or belongs to a player who is already in. They share the same worker threads and a worker takes priority work first. The bulk lane is bounded to
    /// <c>workers + capacity</c> places as ever; the priority lane may take a quarter of that many EXTRA places (<see cref="PriorityReserve"/>: none for a queue of two or three places): a flood of strangers is shed (and told "busy") while a
    /// remembered owner, a known owner and a player in the world are still served. The total in flight never exceeds the bulk bound plus the reserve.</para>
    /// <para>The bound counts everything accepted whose result has not been applied yet: waiting, running AND finished-but-not-pumped (a stalled <see cref="Pump()"/>), so a hitch in the game's main thread cannot make results pile up without limit.</para>
    /// <para><see cref="Run"/> never blocks: when there is no room it throws <see cref="BusyException"/> at once. <see cref="Pump"/> has a budget per call (a count and milliseconds) so a burst of finished work
    /// cannot hitch a frame; whatever is left waits for the next call. <c>inline</c> runs everything at once on the caller (tests). <see cref="Dispose"/> stops the threads.</para>
    /// </summary>
    public sealed class AccountWorkQueue : IDisposable
    {
        public const int DefaultPumpCompletions = 64;
        public const long DefaultPumpMs = 2;

        private readonly bool inline;
        private readonly int workers;
        private readonly int capacity;
        private readonly Func<long> nowMs;
        private readonly Queue<Action> waiting = new Queue<Action>();
        private readonly Queue<Action> priorityWaiting = new Queue<Action>();
        private readonly Queue<Action> backgroundWaiting = new Queue<Action>();
        private readonly ConcurrentQueue<Action> completions = new ConcurrentQueue<Action>();
        private readonly List<Thread> threads = new List<Thread>();
        private readonly object gate = new object();
        private bool started;
        private bool disposed;
        private int running;
        private int pending;
        private int backgroundPending;
        private int errors;

        /// <summary>Called (on the thread that pumps) with the exception of a completion that threw: nothing may stop the other completions, but nothing may vanish without a trace either. Set by the gateway (it logs and counts).</summary>
        public Action<Exception> OnCompletionError;

        /// <summary>Completions that threw (they were isolated and reported through <see cref="OnCompletionError"/>).</summary>
        public int CompletionErrors => Volatile.Read(ref errors);

        /// <param name="inline">Run everything on the caller (tests).</param>
        /// <param name="workers">Worker threads (0 = half the cores, at least one: the same number as the default hashing slots).</param>
        /// <param name="queueCapacity">Work that may wait for a worker (0 = the same as <paramref name="workers"/>).</param>
        /// <param name="nowMs">The clock the pump budget is measured with (default: the monotonic clock).</param>
        public AccountWorkQueue(bool inline = false, int workers = 0, int queueCapacity = 0, Func<long> nowMs = null)
        {
            this.inline = inline;
            this.workers = workers > 0 ? workers : HashingGate.DefaultSlots;
            capacity = queueCapacity > 0 ? queueCapacity : this.workers;
            this.nowMs = nowMs ?? MonotonicClock.Source;
        }

        /// <summary>Work that has been accepted and whose result has not been applied yet (waiting, running, or finished and waiting for <see cref="Pump"/>), both lanes.</summary>
        public int Pending => Volatile.Read(ref pending);

        /// <summary>Work that has finished and waits for <see cref="Pump"/> to apply its result.</summary>
        public int Ready => completions.Count;

        /// <summary>
        /// Work waiting for a worker, beyond what the idle workers are about to take: never more than <see cref="QueueCapacity"/>. (Two requests that arrive in one tick both wait in the list for a moment before a
        /// worker wakes: that is two items "in flight", not a full queue.)
        /// </summary>
        public int Queued
        {
            get
            {
                lock (gate)
                    return Math.Max(0, waiting.Count + priorityWaiting.Count - Math.Max(0, workers - running));
            }
        }

        public int Workers => workers;

        public int QueueCapacity => capacity;

        /// <summary>The EXTRA places only the priority lane may use, on top of <c>workers + capacity</c>: a quarter of them, none for a queue of two or three places.</summary>
        public int PriorityReserve => (workers + capacity) / 4;

        /// <summary>
        /// Queues <paramref name="work"/> in the BULK lane for a worker; <paramref name="done"/> (or <paramref name="failed"/> when the work threw) runs later, on the thread that calls <see cref="Pump"/>.
        /// Throws <see cref="BusyException"/> when there is no room (nothing was queued, no callback will run).
        /// </summary>
        public void Run<T>(Func<T> work, Action<T> done, Action<Exception> failed = null) => Enqueue(false, work, done, failed);

        /// <summary>As <see cref="Run"/>, in the PRIORITY lane (see the class summary): a resume, a known owner's login, the requests of a logged-in session.</summary>
        public void RunPriority<T>(Func<T> work, Action<T> done, Action<Exception> failed = null) => Enqueue(true, work, done, failed);

        /// <summary>Places of the BACKGROUND lane (see <see cref="RunBackground"/>).</summary>
        public const int BackgroundCapacity = 256;

        /// <summary>
        /// The BACKGROUND lane: housekeeping that must happen but that nobody waits for (the revocation of a resume token at logout). Its own small bound (<see cref="BackgroundCapacity"/>, counting finished-but-not-pumped
        /// work too) that never takes a place of the other lanes; workers serve it last. Throws <see cref="BusyException"/> when full: the caller drops the work and says so, it never runs the work itself on a thread that must not wait for a database.
        /// </summary>
        public void RunBackground<T>(Func<T> work, Action<T> done, Action<Exception> failed = null)
        {
            if (inline)
            {
                T r;
                try
                {
                    r = work();
                }
                catch (Exception e)
                {
                    failed?.Invoke(e);
                    return;
                }
                done(r);
                return;
            }
            lock (gate)
            {
                if (disposed || Volatile.Read(ref backgroundPending) >= BackgroundCapacity)
                    throw new BusyException();
                EnsureStarted();
                Interlocked.Increment(ref backgroundPending);
                backgroundWaiting.Enqueue(() =>
                {
                    T result = default(T);
                    Exception error = null;
                    try
                    {
                        result = work();
                    }
                    catch (Exception e)
                    {
                        error = e;
                    }
                    completions.Enqueue(() =>
                    {
                        Interlocked.Decrement(ref backgroundPending);
                        if (error != null)
                            failed?.Invoke(error);
                        else
                            done(result);
                    });
                });
                Monitor.Pulse(gate);
            }
        }

        private void Enqueue<T>(bool priority, Func<T> work, Action<T> done, Action<Exception> failed)
        {
            if (inline)
            {
                T r;
                try
                {
                    r = work();
                }
                catch (Exception e)
                {
                    failed?.Invoke(e);
                    return;
                }
                done(r);
                return;
            }
            lock (gate)
            {
                if (disposed)
                    throw new BusyException(); // stopping: nothing more is accepted
                // The bound is on everything accepted whose result is not applied yet: a stalled pump holds the places too. Priority work may use the reserve beyond the bulk bound.
                int total = workers + capacity;
                if (Volatile.Read(ref pending) >= (priority ? total + PriorityReserve : total))
                    throw new BusyException();
                EnsureStarted();
                Interlocked.Increment(ref pending);
                Action item = () =>
                {
                    T result = default(T);
                    Exception error = null;
                    try
                    {
                        result = work();
                    }
                    catch (Exception e)
                    {
                        error = e;
                    }
                    completions.Enqueue(() =>
                    {
                        Interlocked.Decrement(ref pending);
                        if (error != null)
                            failed?.Invoke(error);
                        else
                            done(result);
                    });
                };
                (priority ? priorityWaiting : waiting).Enqueue(item);
                Monitor.Pulse(gate);
            }
        }

        private void EnsureStarted()
        {
            if (started)
                return;
            started = true;
            for (int i = 0; i < workers; i++)
            {
                var t = new Thread(Loop) { IsBackground = true, Name = "SM-AccountWorker-" + i, Priority = ThreadPriority.BelowNormal };
                threads.Add(t);
                t.Start();
            }
        }

        private void Loop()
        {
            while (true)
            {
                Action item;
                lock (gate)
                {
                    while (waiting.Count == 0 && priorityWaiting.Count == 0 && backgroundWaiting.Count == 0 && !disposed)
                        Monitor.Wait(gate);
                    if (disposed)
                        return;
                    item = priorityWaiting.Count > 0 ? priorityWaiting.Dequeue() : waiting.Count > 0 ? waiting.Dequeue() : backgroundWaiting.Dequeue(); // priority work first, housekeeping last
                    running++;
                }
                try
                {
                    item();
                }
                catch (Exception)
                {
                    // the item catches what the work throws; nothing may take a worker down
                }
                finally
                {
                    lock (gate)
                        running--;
                }
            }
        }

        /// <summary>Applies finished work with the default budget (<see cref="DefaultPumpCompletions"/> completions or <see cref="DefaultPumpMs"/> milliseconds, whichever comes first). Returns how many ran.</summary>
        public int Pump() => Pump(DefaultPumpCompletions, DefaultPumpMs);

        /// <summary>Applies finished work, at most <paramref name="maxCompletions"/> of it and for at most about <paramref name="maxMs"/> milliseconds (0 = no time limit); the rest waits for the next call. Returns how many ran.</summary>
        public int Pump(int maxCompletions, long maxMs)
        {
            int n = 0;
            long start = maxMs > 0 ? nowMs() : 0;
            while (n < maxCompletions && completions.TryDequeue(out Action a))
            {
                n++;
                try
                {
                    a();
                }
                catch (Exception e)
                {
                    // a completion must never stop the others, but it must leave a trace (a relay that throws would otherwise break logins in silence)
                    Interlocked.Increment(ref errors);
                    try
                    {
                        OnCompletionError?.Invoke(e);
                    }
                    catch (Exception)
                    {
                    }
                }
                if (maxMs > 0 && nowMs() - start >= maxMs)
                    break;
            }
            return n;
        }

        /// <summary>Stops the worker threads (work that was waiting is dropped; work that is running finishes) and refuses new work.</summary>
        public void Dispose()
        {
            List<Thread> toJoin;
            lock (gate)
            {
                if (disposed)
                    return;
                disposed = true;
                waiting.Clear();
                priorityWaiting.Clear();
                backgroundWaiting.Clear();
                Monitor.PulseAll(gate);
                toJoin = new List<Thread>(threads);
            }
            // ONE overall deadline for all the workers, not three seconds each: workers stuck in a database call that will not return must not freeze the caller (play-mode exit, quit) for 3 s times their number.
            // They are background threads: the ones still stuck when the time is up are abandoned and the process can still exit.
            var watch = System.Diagnostics.Stopwatch.StartNew(); // real time: the injected clock of a test must not decide how long a join lasts
            foreach (Thread t in toJoin)
            {
                long left = 3000 - watch.ElapsedMilliseconds;
                if (left <= 0)
                    break;
                t.Join((int)left);
            }
        }
    }

    /// <summary>
    /// Everything a client's session handler needs from the server it lives in. The pieces that bound the cost of a stranger (the work queue, the handshake gate, the hello budget, the retry cookies, the defence level)
    /// can no longer be null: asking for one that was never set creates the safe default (a bounded queue on dedicated threads, a handshake gate with NO waiting queue, a hello budget sized from a measured cost).
    /// </summary>
    public sealed class AccountHandlerContext
    {
        private static readonly Func<long> WallClock = () => SystemClock.Instance.NowMs;

        private readonly object lazy = new object();
        private AccountWorkQueue work;
        private HashingGate handshakeGate;
        private HandshakeAdmissionOptions handshake;
        private HelloBudget hellos;
        private bool hellosDerived;
        private RetryCookies cookies;
        private DefenseControl defense;
        private Func<long> nowMs;
        private Func<long> monotonicMs;

        private AccountSessions sessions;
        private AccountAbuseOptions abuse = new AccountAbuseOptions();

        public ICharacterDatabase Db;
        public AccountService Accounts;
        public AccountSettings Settings = new AccountSettings();
        public IProfileValidator Profiles = new OpaqueProfileValidator();
        public IEnterGrantSink Grants;
        public IRedeemService Redeemer;
        /// <summary>
        /// Optional: may this connection use this account operation at all? Asked for every DECRYPTED operation byte before the operation is looked at. The hub's account front asks the link's role table (a city node may relay every client
        /// operation, a dungeon node a redeem and nothing else: a compromised dungeon node must not become a way to guess passwords). A refusal is a wrong-state violation. Null (single-process mode) allows everything.
        /// </summary>
        public Func<long, byte, bool> OpAllowed;
        /// <summary>
        /// Optional: a handshake budget that belongs to something ABOVE the connection's address (the hub's account front: the NODE the connection is relayed through). Taken before the per-address and global hello budgets (a node that lies about its
        /// clients' addresses must not be able to spend the global budget on every one of them) and given back when those refuse the hello (a hello that costs nothing must not cost the node anything: one address cannot use up the node's budget). Both null = none.
        /// </summary>
        public Func<long, bool> TakeUpstreamHandshake;
        public Action<long> RefundUpstreamHandshake;
        public SecureResponder Responder;
        public byte[] ServerPublicKey;
        /// <summary>Every public key the server answers to (current first, then retired ones): what a key query returns, so a client that pins an older key can still verify the server during a rotation. Null = just <see cref="ServerPublicKey"/>.</summary>
        public List<byte[]> AcceptedPublicKeys;
        /// <summary>The connection guard (set by the gateway; handlers ask it which addresses are trusted and report handshake attempts and abuse). Null when a handler runs without a gateway.</summary>
        public ConnectionGuard Guard;
        public ILogSink Sink = NullLogSink.Instance;
        public IMetrics Metrics = NullMetrics.Instance;
        /// <summary>Rate-limits the log lines handlers and the gateway write about abuse (the gateway shares the guard's).</summary>
        public LogLimiter LogLimiter;

        /// <summary>Slow work runs here, on dedicated threads, in a bounded queue. Never null.</summary>
        public AccountWorkQueue Work
        {
            get { lock (lazy) return work ?? (work = new AccountWorkQueue()); }
            set { lock (lazy) work = value ?? throw new ArgumentNullException(nameof(value), "The work queue is mandatory."); }
        }

        /// <summary>Bounds the handshakes (three elliptic-curve operations each) that run at once. It must have NO waiting queue on this path. Never null.</summary>
        public HashingGate HandshakeGate
        {
            get { lock (lazy) return handshakeGate ?? (handshakeGate = HashingGate.CreateDefault()); }
            set { lock (lazy) handshakeGate = value ?? throw new ArgumentNullException(nameof(value), "The handshake gate is mandatory."); }
        }

        /// <summary>
        /// How handshakes are admitted: whether the retry cookie is required (default ON) and how the hello budget is sized. The cookie switch is read at every hello. A hello budget that was DERIVED from these options
        /// (not one assigned to <see cref="Hellos"/>) is rebuilt from the new object when it is assigned; mutating the same object in place does not resize a budget that already exists. Never null.
        /// </summary>
        public HandshakeAdmissionOptions Handshake
        {
            get { lock (lazy) return handshake ?? (handshake = new HandshakeAdmissionOptions()); }
            set
            {
                lock (lazy)
                {
                    handshake = value ?? throw new ArgumentNullException(nameof(value), "The handshake options are mandatory.");
                    if (hellosDerived)
                    {
                        hellos = null;
                        hellosDerived = false;
                    }
                }
            }
        }

        /// <summary>How many handshakes may start (sized from a measured cost, see <see cref="Handshake"/>). Never null.</summary>
        public HelloBudget Hellos
        {
            get
            {
                lock (lazy)
                {
                    if (hellos == null)
                    {
                        hellos = (handshake ?? (handshake = new HandshakeAdmissionOptions())).CreateBudget(HelloCostProbe.Cached, MonotonicMs);
                        hellosDerived = true;
                    }
                    return hellos;
                }
            }
            set
            {
                lock (lazy)
                {
                    hellos = value ?? throw new ArgumentNullException(nameof(value), "The hello budget is mandatory.");
                    hellosDerived = false;
                }
            }
        }

        /// <summary>Issues and checks the retry cookies. Never null.</summary>
        public RetryCookies Cookies
        {
            get { lock (lazy) return cookies ?? (cookies = new RetryCookies(MonotonicMs)); }
            set { lock (lazy) cookies = value ?? throw new ArgumentNullException(nameof(value), "The cookie service is mandatory."); }
        }

        /// <summary>How hard the server defends itself now. Never null.</summary>
        public DefenseControl Defense
        {
            get { lock (lazy) return defense ?? (defense = new DefenseControl()); }
            set { lock (lazy) defense = value ?? throw new ArgumentNullException(nameof(value), "The defence control is mandatory."); }
        }

        /// <summary>The per-account limits (sessions, enter/leave, character creates and deletes). Read live by <see cref="Sessions"/>: assigning a new object, or changing this one in place, takes effect at once. Placeholders to calibrate.</summary>
        public AccountAbuseOptions Abuse
        {
            get { lock (lazy) return abuse; }
            set
            {
                lock (lazy)
                {
                    abuse = value ?? throw new ArgumentNullException(nameof(value), "The account limits are mandatory.");
                    if (sessions != null)
                        sessions.Options = abuse; // the registry that already exists switches to the new limits (it used to keep the object it captured first and ignore this assignment)
                }
            }
        }

        /// <summary>The registry of authenticated sessions and the per-account budgets (the gateway connects its kicker). Never null.</summary>
        public AccountSessions Sessions
        {
            get { lock (lazy) return sessions ?? (sessions = new AccountSessions(abuse, MonotonicMs, Metrics)); }
            set { lock (lazy) sessions = value ?? throw new ArgumentNullException(nameof(value), "The session registry is mandatory."); }
        }

        /// <summary>The WALL clock (Unix milliseconds): what is written to the database (a lease, a last-played time). Tests replace it.</summary>
        public Func<long> NowMs
        {
            get => nowMs ?? WallClock;
            set => nowMs = value;
        }

        /// <summary>
        /// The clock for everything that is only an INTERVAL (operation rate limits, deadlines, cookies, budgets): the monotonic clock. A test that replaces <see cref="NowMs"/> (and nothing else) drives these
        /// too, so one manual clock steps the whole system.
        /// </summary>
        public Func<long> MonotonicMs
        {
            get => monotonicMs ?? nowMs ?? MonotonicClock.Source;
            set => monotonicMs = value;
        }
    }
}
