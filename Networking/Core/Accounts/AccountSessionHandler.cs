using System;
using System.Collections.Generic;
using System.Text;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Accounts
{
    public enum HandlerState
    {
        /// <summary>Nothing but a key query or a hello is accepted.</summary>
        NeedHello = 0,
        /// <summary>The channel is up; only login, registration, redeeming a redirect and pings are accepted.</summary>
        Secure,
        LoggedIn,
        /// <summary>A character was chosen; the game server is opening it.</summary>
        Entering,
        InWorld,
        /// <summary>The client was told to continue elsewhere.</summary>
        Redirecting,
        Closed,
    }

    /// <summary>
    /// The server side of ONE client's account conversation: the secure handshake, then a small state machine (login, characters, entering the world). It lives wherever the
    /// account service lives (in the game process in single-process mode, in the hub in cluster mode) and is driven by opaque frames, so the process that relays them
    /// learns nothing. Every operation is allowed only in its states, rate limited per operation, bounded by <see cref="AccountLimits"/> and counted: too many violations close the session.
    /// Slow work (hashing, the handshake, database calls) goes through <see cref="AccountWorkQueue"/>; results are applied later, so a caller never waits, and when the queue is full the client is told
    /// "busy" and stays connected.
    /// <para><b>The handshake costs the server nothing until the client has proven it can receive at its address.</b> A first hello is answered with a retry cookie (one HMAC, a reply shorter than the hello);
    /// only a hello that comes back inside a <c>TypeCookieHello</c> with that cookie is checked against the version, the hello budget (a global one sized from a measured cost, and one per address) and a
    /// handshake slot, and only then are the three elliptic-curve operations done. Every refusal on the way is ONE byte (<c>TypeOutdated</c>, <c>TypeBusy</c>, <c>TypeReject</c>) and nothing else: no reply to a peer
    /// that has not proven itself is ever larger than the request that caused it. (<see cref="HandshakeAdmissionOptions.RequireRetryCookie"/> may be switched off for a transport that already proves the
    /// sender's address: then a first hello goes straight to the budgets and the slot, and the connection counts as proven only once it has sent a frame that opens under the new keys.)</para>
    /// </summary>
    public sealed class AccountSessionHandler
    {
        /// <summary>A secure frame before logging in may be this long (the largest honest one is a login or a registration: a few hundred bytes).</summary>
        public const int PreLoginFrameCap = 2 * 1024;
        /// <summary>
        /// A secure frame after logging in may be this many BYTES on the wire (the largest honest one is a character: up to <see cref="AccountLimits.ProfileText"/> characters of text, normally 4 KiB). The channel itself
        /// carries <see cref="SecureChannelProtocol.MaxPlaintext"/> (also 8 KiB) of plaintext, which is up to <see cref="SecureChannelProtocol.DataFrameOverhead"/> bytes more on the wire: a client keeps its requests
        /// within <see cref="AccountLimits.MaxRequestPlaintext"/>, which is what fits under this cap.
        /// </summary>
        public const int LoggedInFrameCap = 8 * 1024;

        private const double MaxViolations = 6.0;
        /// <summary>A wrong redirect secret is somebody guessing: two of them (even a few seconds apart, after the small decay) end the session.</summary>
        private const double FailedRedeemWeight = 3.5;
        /// <summary>Violation points forgiven per millisecond (0.05 a second): a long, honest session that now and then double-clicks is never worn down.</summary>
        private const double ViolationDecayPerMs = 0.05 / 1000.0;
        /// <summary>An operation sent before its minimum interval has passed is worth this many violation points (a double-click is a quarter of a point and is forgiven within seconds).</summary>
        private const double TooFastWeight = 0.25;
        /// <summary>"Too fast" requests are counted with a score that drops by one every second. Only when the score reaches this (a PACE of about eight early requests with next to no pause: a script, not a hand) does a further early request count as a full violation.</summary>
        private const double SustainedTooFastScore = 8.0;
        private const double TooFastDecayPerMs = 1.0 / 1000.0;

        private enum Violations
        {
            EmptyFrame = 0,
            KeyQuery,
            UnexpectedFirstFrame,
            FrameBeforeChannel,
            SecondHello,
            BadHello,
            Malformed,
            UnknownOperation,
            WrongState,
            TooFast,
            BadId,
            LeaveOutsideWorld,
            BadRedeem,
            FailedRedeem,
            HelloSpam,
        }

        private static readonly string[] ViolationLabels =
        {
            "empty_frame", "key_query", "unexpected_first_frame", "frame_before_channel", "second_hello", "bad_hello", "malformed", "unknown_operation",
            "wrong_state", "too_fast", "bad_id", "leave_outside_world", "bad_redeem", "failed_redeem", "hello_spam",
        };

        private readonly AccountHandlerContext ctx;
        private readonly SMLog log;
        private readonly long connKey;
        private readonly string addressKey;
        private readonly AddressKind addressKind;
        private readonly bool isLocalHost;
        private readonly Action<byte[]> send;
        private readonly Action<GatewayEvent> raise;
        private readonly Action<HandlerState> stateChanged;
        private readonly long[] nextAllowed = new long[256];

        private SecureSession session;
        private bool busy;
        private double violations;
        private long violationsAt;
        private int keyQueries;
        private int cookieRequests;
        private double tooFastScore;
        private long tooFastAt;
        private int helloFailures;
        private int outdatedAnswers;
        private int handshakeAttempts;
        private bool closeRaised;
        private bool provenReported;
        /// <summary>The stored lookup key of the resume token this session was made with or last rotated to ("" = none): a logout revokes it. Not the token, never logged.</summary>
        private string deviceKey = "";
        /// <summary>The account's session generation this session was made under: a ban, a reset or "end all sessions" anywhere (another process too) raises it, and the session then ends at its next revalidation.</summary>
        private long sessionGen;
        private long lastValidatedMs;
        /// <summary>This session was opened with a resume token and not with the password: what is destructive asks for the password.</summary>
        private bool resumedSession;
        /// <summary>The stored key of the token this session's resume handed out, until the client shows it has it (its next request): then <see cref="AccountService.ConfirmResume"/> retires the token it replaced.</summary>
        private string confirmKey = "";

        /// <summary>How often a logged-in session re-reads its account (one indexed read) to learn it was banned or its sessions revoked, whatever process did it. The keep-alive ping of an idle player (once a minute) is the cadence.</summary>
        public const long RevalidateMs = 60_000;

        public HandlerState State { get; private set; } = HandlerState.NeedHello;
        public string AccountId { get; private set; } = "";
        public string AccountName { get; private set; } = "";
        public string CharacterId { get; private set; } = "";
        public bool IsClosed => State == HandlerState.Closed;
        public long ConnKey => connKey;
        /// <summary>The address key this connection is filed under (<see cref="AddressKey"/>).</summary>
        public string AddressKeyText => addressKey;

        public AccountSessionHandler(AccountHandlerContext ctx, long connKey, string remoteIp, bool isLocalHost, Action<byte[]> send, Action<GatewayEvent> raise, Action<HandlerState> stateChanged = null)
        {
            this.ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
            this.connKey = connKey;
            this.isLocalHost = isLocalHost;
            AddressInfo address = AddressKey.ForConnection(remoteIp, isLocalHost);
            addressKey = address.Key;
            addressKind = address.Kind;
            this.send = send ?? throw new ArgumentNullException(nameof(send));
            this.raise = raise ?? throw new ArgumentNullException(nameof(raise));
            this.stateChanged = stateChanged;
            log = new SMLog(ctx.Sink, "accounts");
            // the first handler of a service connects its counters (resumes, tokens, spraying penalties) to the metrics sink and the log; the same code runs in the game process and in the hub
            if (ctx.Accounts != null)
            {
                AccountHandlerContext context = ctx;
                SMLog sprayLog = log;
                ctx.Accounts.AttachTelemetry(ctx.Metrics, address =>
                {
                    string[] fields = LogSanitizer.Fields(new[] { "address", address ?? "", "distinct_accounts", context.Accounts.Throttle.SprayDistinctAccounts.ToString(System.Globalization.CultureInfo.InvariantCulture) });
                    if (context.LogLimiter != null)
                        context.LogLimiter.Security(sprayLog, "spray_penalty", "password spraying: a source address failed with many distinct accounts and is locked for a while", fields);
                    else
                        sprayLog.Security("password spraying: a source address failed with many distinct accounts and is locked for a while", fields);
                }, accountKey =>
                {
                    // the operator alert of a distributed guess: the name is written only when the account exists (a player may have typed a password into the name field)
                    string shown = "unknown-name:" + LogSanitizer.Keyed(accountKey);
                    try
                    {
                        AccountRecord known = context.Db.FindAccountByName(accountKey);
                        if (known != null)
                            shown = AccountLogName(known.Name);
                    }
                    catch (Exception)
                    {
                    }
                    string[] fields = LogSanitizer.Fields(new[] { "account", shown });
                    const string text = "an account is under a distributed guess: strangers get one attempt per interval, and its owner on a new device may be held out (a password reset by the operator helps)";
                    if (context.LogLimiter != null)
                        context.LogLimiter.Security(sprayLog, "account_rate_limited", text, fields);
                    else
                        sprayLog.Security(text, fields);
                });
            }
        }

        // ================================================================== frame size
        /// <summary>
        /// May a frame of this length arrive in the CURRENT state? Checked by the gateway on the raw array BEFORE anything is copied, queued or MAC-checked: while the channel is not up the only frames are a
        /// padded key query, a hello and a cookie hello (exactly those sizes); before logging in a secure frame is at most <see cref="PreLoginFrameCap"/>; afterwards at most <see cref="LoggedInFrameCap"/>.
        /// </summary>
        public bool IsFrameSizeAllowed(int length)
        {
            switch (State)
            {
                case HandlerState.NeedHello:
                    return length == SecureChannelProtocol.KeyQuerySize || length == SecureChannelProtocol.HelloSize || length == SecureChannelProtocol.CookieHelloSize;
                case HandlerState.Secure:
                    return length >= 1 && length <= PreLoginFrameCap;
                case HandlerState.Closed:
                    return false;
                default:
                    return length >= 1 && length <= LoggedInFrameCap;
            }
        }

        /// <summary>Does this frame (whose size this state does not allow) start like a hello or a key query and is it no longer than the largest honest frame? That is an older client's; anything longer is a frame of a size nobody ever sent.</summary>
        public bool LooksLikeOlderClient(byte[] frame) =>
            !IsClosed && State == HandlerState.NeedHello && frame != null && frame.Length > 0
            && (frame[0] == SecureChannelProtocol.TypeHello || frame[0] == SecureChannelProtocol.TypeKeyQuery)
            && frame.Length <= Math.Max(SecureChannelProtocol.KeyQuerySize, SecureChannelProtocol.CookieHelloSize);

        /// <summary>The most frames of an unknown size that start like a hello or a key query that are answered "outdated" on one connection (after that the size gate treats the connection as abusive).</summary>
        private const int MaxOutdatedAnswers = 3;

        /// <summary>
        /// A frame whose size this state does not allow, but whose FIRST BYTE says it is a hello or a key query: it is a client of another wire layout (an older game with an 85-byte hello and a 1-byte key query),
        /// and the one thing it needs is to be told to update. Answers with the one-byte <see cref="SecureChannelProtocol.TypeOutdated"/> (never larger than the request, no strike, no kick, no work); false when the frame
        /// is something else, or when this connection has had its few answers already (the caller then strikes and kicks as for any frame of a size that is not allowed).
        /// </summary>
        public bool TryAnswerOutdated(byte[] frame)
        {
            if (!LooksLikeOlderClient(frame))
                return false;
            if (++outdatedAnswers > MaxOutdatedAnswers)
                return false;
            HelloCount("outdated");
            SendUnproven(new[] { SecureChannelProtocol.TypeOutdated }, frame.Length);
            return true;
        }

        // ================================================================== frames from the client
        public void OnFrame(byte[] frame)
        {
            if (IsClosed)
                return;
            if (frame == null || frame.Length == 0)
            {
                Violation(Violations.EmptyFrame);
                return;
            }
            if (State == HandlerState.NeedHello)
            {
                switch (frame[0])
                {
                    case SecureChannelProtocol.TypeKeyQuery:
                        HandleKeyQuery(frame);
                        return;
                    case SecureChannelProtocol.TypeHello:
                        HandleFirstHello(frame);
                        return;
                    case SecureChannelProtocol.TypeCookieHello:
                        HandleCookieHello(frame);
                        return;
                    default:
                        Violation(Violations.UnexpectedFirstFrame);
                        return;
                }
            }
            if (session == null)
            {
                // cannot happen (a session exists in every state but NeedHello); refuse rather than guess
                Violation(Violations.FrameBeforeChannel);
                return;
            }
            if (!session.TryOpen(frame, null, out byte[] plain))
            {
                LogSecurity("channel_failed", "secure frame refused", "conn", connKey.ToString(), "address", addressKey);
                ctx.Metrics.Counter("sm_account_channel_failures_total", "Secure frames that failed to open").Inc();
                CloseAbuse("The secure channel failed.");
                return;
            }
            ReportProven(); // a frame that opened under keys only the receiver of OUR reply can derive: the sender really is at its address
            Dispatch(plain);
        }

        /// <summary>
        /// This connection completed a round trip: it echoed a retry cookie, or sent a frame that opens under the new keys (which are derived from an ephemeral key the server only ever sent to the claimed address). Only from
        /// here may its misbehaviour be counted against its address (see <see cref="ConnectionGuard.OnProven"/>); before it, a spoofed source could use it to frame a victim.
        /// </summary>
        private void ReportProven()
        {
            if (provenReported)
                return;
            provenReported = true;
            ctx.Guard?.OnProven(connKey);
        }

        // ------------------------------------------------------------------ before the channel: nothing here costs more than an HMAC until the cookie came back
        private void HandleKeyQuery(byte[] frame)
        {
            if (frame.Length != SecureChannelProtocol.KeyQuerySize)
            {
                Violation(Violations.KeyQuery); // the padded form is the only one: a short query could not be answered without answering MORE than was asked
                return;
            }
            if (++keyQueries > 3)
            {
                Violation(Violations.KeyQuery);
                return;
            }
            List<byte[]> offered = ctx.AcceptedPublicKeys != null && ctx.AcceptedPublicKeys.Count > 0 ? ctx.AcceptedPublicKeys : new List<byte[]> { ctx.ServerPublicKey };
            int count = Math.Min(Math.Min(4, offered.Count), (frame.Length - 2) / Curve25519.KeySize);
            var answer = new byte[2 + Curve25519.KeySize * count];
            answer[0] = SecureChannelProtocol.TypeKeyQuery;
            answer[1] = (byte)count;
            for (int i = 0; i < count; i++)
                Buffer.BlockCopy(offered[i], 0, answer, 2 + i * Curve25519.KeySize, Curve25519.KeySize);
            SendUnproven(answer, frame.Length);
        }

        /// <summary>
        /// A first hello: a wrong version is told to update; anything else gets a retry cookie (one HMAC) and nothing more. With <see cref="HandshakeAdmissionOptions.RequireRetryCookie"/> switched off the hello
        /// goes straight to admission (the budgets, a slot, then the elliptic-curve work).
        /// </summary>
        private void HandleFirstHello(byte[] frame)
        {
            if (frame.Length != SecureChannelProtocol.HelloSize)
            {
                Violation(Violations.BadHello);
                return;
            }
            if (frame[1] != SecureChannelProtocol.VersionByte)
            {
                HelloCount("outdated");
                SendUnproven(new[] { SecureChannelProtocol.TypeOutdated }, frame.Length);
                return;
            }
            if (!ctx.Handshake.RequireRetryCookie)
            {
                AdmitHello(frame, 0, frame.Length);
                return;
            }
            if (!CountCookieRequest())
                return;
            HelloCount("cookie");
            SendUnproven(SecureChannelProtocol.BuildCookieReply(ctx.Cookies.Issue(connKey, addressKey)), frame.Length);
        }

        private bool CountCookieRequest()
        {
            GuardVerdict v = ctx.Guard != null ? ctx.Guard.OnCookieRequest(connKey) : (++cookieRequests > 4 ? GuardVerdict.Kick : GuardVerdict.Allow);
            if (v == GuardVerdict.Allow)
                return true;
            Violation(Violations.HelloSpam);
            CloseAbuse("Too many handshake requests.");
            return false;
        }

        private void HandleCookieHello(byte[] frame)
        {
            if (frame.Length != SecureChannelProtocol.CookieHelloSize || frame[1 + SecureChannelProtocol.CookieSize] != SecureChannelProtocol.TypeHello)
            {
                Violation(Violations.BadHello);
                return;
            }
            if (frame[2 + SecureChannelProtocol.CookieSize] != SecureChannelProtocol.VersionByte)
            {
                HelloCount("outdated");
                SendUnproven(new[] { SecureChannelProtocol.TypeOutdated }, frame.Length);
                return;
            }
            if (busy || session != null)
            {
                Violation(Violations.SecondHello);
                return;
            }
            if (ctx.Handshake.RequireRetryCookie)
            {
                if (!ctx.Cookies.Verify(frame, 1, connKey, addressKey))
                {
                    // forged, or only stale (the secret rotated while the cookie was on its way): a fresh cookie is cheap
                    HelloCount("bad_cookie");
                    if (CountCookieRequest())
                        SendUnproven(SecureChannelProtocol.BuildCookieReply(ctx.Cookies.Issue(connKey, addressKey)), frame.Length);
                    return;
                }
                ReportProven(); // the cookie came back: a round trip happened, this connection really is at its address
            }
            // with cookies switched off the cookie (if the client has one) is simply ignored
            AdmitHello(frame, 1 + SecureChannelProtocol.CookieSize, frame.Length);
        }

        /// <summary>
        /// A hello that may now ask for elliptic-curve work (its cookie came back, or cookies are off): it must fit the per-connection attempt limit, the hello budgets (the server's share of a core, and this address's
        /// own) and a handshake slot, in that order, cheapest first; every refusal is ONE byte and costs nothing else.
        /// </summary>
        private void AdmitHello(byte[] frame, int helloOffset, int requestLength)
        {
            if (busy || session != null)
            {
                Violation(Violations.SecondHello);
                return;
            }
            if (!ctx.Responder.HoldsKeyOf(frame, helloOffset))
            {
                // a hello for a key this server does not hold cannot succeed, and the key id is public: refusing it needs no elliptic-curve work, so it must not spend any of the handshake budget either
                // (a client that pins several keys during a rotation tries them one after the other and would otherwise use up its own address's budget on the ones that cannot work)
                RefuseHello(requestLength);
                return;
            }
            bool upstream = ctx.TakeUpstreamHandshake != null;
            if (upstream && !ctx.TakeUpstreamHandshake(connKey))
            {
                HelloCount("busy_upstream");
                SendBusy(requestLength);
                return;
            }
            bool trusted = isLocalHost || addressKind == AddressKind.Loopback || (ctx.Guard != null && ctx.Guard.HasRecentAuthentication(addressKey));
            bool shared = ctx.Guard != null && ctx.Guard.IsShared(addressKey);
            HelloVerdict budget = ctx.Hellos.TryAcquire(addressKey, trusted, shared, ctx.Defense.Level, isLocalHost);
            if (budget != HelloVerdict.Allow)
            {
                if (upstream)
                    ctx.RefundUpstreamHandshake?.Invoke(connKey); // refused for nothing: the upstream budget is not spent by a hello that cost no elliptic-curve work
                HelloCount(budget == HelloVerdict.BusyAddress ? "busy_address" : "busy_global");
                SendBusy(requestLength);
                return;
            }
            // Only a hello that is about to cost elliptic-curve work counts against the connection's attempts: a refusal for a key this server does not hold, or a "busy" the client was told to retry after, is not
            // an attempt (an honest client with three pinned keys during a rotation, or one that retries after "busy" as it was told, must never be closed for abuse)
            GuardVerdict attempt = ctx.Guard != null ? ctx.Guard.OnHandshakeAttempt(connKey) : (++handshakeAttempts > 3 ? GuardVerdict.Kick : GuardVerdict.Allow);
            if (attempt != GuardVerdict.Allow)
            {
                CloseAbuse("Too many handshakes.");
                return;
            }
            var hello = new byte[SecureChannelProtocol.HelloSize];
            Buffer.BlockCopy(frame, helloOffset, hello, 0, hello.Length);
            StartHandshake(hello, requestLength);
        }

        private void StartHandshake(byte[] hello, int requestLength)
        {
            busy = true;
            try
            {
                ctx.Work.Run(() =>
                {
                    SecureSession s = null;
                    byte[] reply = null;
                    bool ok;
                    Func<bool> accept = () => ctx.Responder.TryAccept(hello, out reply, out s);
                    if (!ctx.HandshakeGate.TryRun(accept, out ok))
                        return new HandshakeResult { Busy = true };
                    return new HandshakeResult { Ok = ok, Reply = reply, Session = s };
                }, r =>
                {
                    busy = false;
                    if (IsClosed)
                        return;
                    if (r.Busy)
                    {
                        // every handshake slot is taken: the client is told so (and may try once more), it is NOT kicked
                        HelloCount("busy_slot");
                        ctx.Metrics.Counter("sm_account_handshake_busy_total", "Handshakes refused because the server was busy").Inc();
                        SendBusy(requestLength);
                        return;
                    }
                    if (!r.Ok)
                    {
                        RefuseHello(requestLength);
                        return;
                    }
                    session = r.Session;
                    HelloCount("accepted");
                    SetState(HandlerState.Secure); // (the connection is PROVEN by its cookie, or, with cookies off, by its first frame that opens under the new keys: see ReportProven)
                    send(r.Reply);
                    bool dev = ctx.Settings.AllowDevLoginForAll || (ctx.Settings.AllowDevLoginForHost && isLocalHost);
                    SendSecure(AccountCodec.ServerInfo(new ServerInfoMessage
                    {
                        ServerName = ctx.Settings.ServerName,
                        AllowRegistration = ctx.Settings.AllowRegistration && ctx.Defense.Level != DefenseLevel.UnderAttack,
                        DevLogin = dev,
                        AutoEnter = ctx.Settings.AutoEnterLastCharacter,
                        MaxCharacters = ctx.Settings.MaxCharactersPerAccount,
                        InviteRequired = ctx.Settings.InviteCodeRequired && ctx.Settings.AllowRegistration,
                    }));
                    // the server info is byte for byte what it always was (an older client rejects an extra byte there); resume tokens and the build check are announced in the frame behind it, which an older client ignores
                    byte features = (byte)((ctx.Accounts.Policy.ResumeTokens ? AccountCodec.ServerFeatureResume : 0)
                        | (ClientBuildGate.IsOn(ctx.Settings.AcceptedClientBuilds) ? AccountCodec.ServerFeatureBuildCheck : 0));
                    if (features != 0)
                        SendSecure(AccountCodec.ServerFeatures(features));
                }, e => { busy = false; CloseAbuse("The secure handshake failed."); });
            }
            catch (BusyException)
            {
                busy = false;
                HelloCount("busy_queue");
                ctx.Metrics.Counter("sm_account_handshake_busy_total", "Handshakes refused because the server was busy").Inc();
                SendBusy(requestLength);
            }
        }

        /// <summary>
        /// A hello the server cannot answer (a key it does not hold, a damaged or altered hello): a ONE-byte refusal. A client that pins several keys (a rotation) may try the next one on this connection; only a few
        /// refusals are allowed before the session is closed.
        /// </summary>
        private void RefuseHello(int requestLength)
        {
            LogSecurity("handshake_refused", "handshake refused", "conn", connKey.ToString(), "address", addressKey);
            ctx.Metrics.Counter("sm_account_handshake_failures_total", "Secure hellos that were refused").Inc();
            HelloCount("refused");
            SendUnproven(new[] { SecureChannelProtocol.TypeReject }, requestLength);
            if (++helloFailures >= 3)
            {
                // a connection that never reached any elliptic-curve work (every hello was for a key this server does not hold) is a client with too many pinned keys, not an abuser: it is closed, but not counted against its address
                if (handshakeAttempts == 0)
                    Close("The secure handshake failed.");
                else
                    CloseAbuse("The secure handshake failed.");
            }
        }

        private sealed class HandshakeResult
        {
            public bool Ok;
            public bool Busy;
            public byte[] Reply;
            public SecureSession Session;
        }

        /// <summary>
        /// "Busy": one byte, and the client is expected to retry once after 2.5 to 3 seconds (<see cref="AccountClient.BusyRetryDelayMs"/>), so the connection's channel-up deadline is moved to leave room for that retry
        /// on a slow link (the guard bounds how far).
        /// </summary>
        private void SendBusy(int requestLength)
        {
            ctx.Guard?.OnBusyAnswered(connKey);
            SendUnproven(new[] { SecureChannelProtocol.TypeBusy }, requestLength);
        }

        /// <summary>A reply to a peer that has not proven itself: never larger than what it sent (a spoofed source must not be able to aim the server at a victim).</summary>
        private void SendUnproven(byte[] reply, int requestLength)
        {
            if (reply.Length > requestLength)
            {
                ctx.Metrics.Counter("sm_account_amplification_blocked_total", "Replies that were withheld because they were larger than the request").Inc();
                return;
            }
            send(reply);
        }

        private void HelloCount(string result) => ctx.Metrics.Counter("sm_account_hello_total{result=\"" + result + "\"}", "Hellos by what became of them").Inc();

        // ================================================================== operations
        private void Dispatch(byte[] plain)
        {
            byte op;
            FrameReader r;
            try
            {
                r = new FrameReader(plain);
                op = r.U8();
            }
            catch (ProtocolException)
            {
                Violation(Violations.Malformed);
                return;
            }
            if (ctx.OpAllowed != null && !ctx.OpAllowed(connKey, op))
            {
                Violation(Violations.WrongState); // the link this connection lives on may not relay this operation (its role table says so)
                return;
            }
            if (op != AccountOps.Logout && (State == HandlerState.LoggedIn || State == HandlerState.Entering || State == HandlerState.InWorld))
                AfterLoggedInFrame();
            try
            {
                switch (op)
                {
                    case AccountOps.Ping:
                        if (Allow(op, 200))
                        {
                            uint nonce = r.U32();
                            if (nonce == AccountCodec.ClientBuildNonce && !r.AtEnd)
                            {
                                // the client's build (it saw the build check in the feature announcement): kept for the login; the first one before the login counts, no answer
                                string build = r.String(ClientBuildGate.MaxBuildChars);
                                r.ExpectEnd();
                                if (!clientBuildSeen && State == HandlerState.Secure)
                                {
                                    clientBuildSeen = true;
                                    clientBuild = ClientBuildGate.Clean(build);
                                }
                                break;
                            }
                            r.ExpectEnd();
                            SendSecure(AccountCodec.Pong(nonce));
                        }
                        break;
                    case AccountOps.Login:
                        Login(r, false);
                        break;
                    case AccountOps.Register:
                        Login(r, true);
                        break;
                    case AccountOps.DevLogin:
                        DevLogin(r);
                        break;
                    case AccountOps.Redeem:
                        Redeem(r);
                        break;
                    case AccountOps.ListCharacters:
                        List(r);
                        break;
                    case AccountOps.CreateCharacter:
                        Create(r);
                        break;
                    case AccountOps.DeleteCharacter:
                        Delete(r);
                        break;
                    case AccountOps.EnterWorld:
                        Enter(r);
                        break;
                    case AccountOps.LeaveWorld:
                        Leave(r);
                        break;
                    case AccountOps.ChangePassword:
                        ChangePassword(r);
                        break;
                    case AccountOps.Resume:
                        Resume(r);
                        break;
                    case AccountOps.LogOutEverywhere:
                        LogOutEverywhere(r);
                        break;
                    case AccountOps.Logout:
                        Logout(r);
                        break;
                    default:
                        Violation(Violations.UnknownOperation, "operation " + op);
                        break;
                }
            }
            catch (ProtocolException)
            {
                Violation(Violations.Malformed, "operation " + op);
            }
        }

        /// <summary>
        /// A frame of a logged-in session arrived. (1) A session that was made with a resume token has now shown that it HOLDS the token it was given (it is talking): the token it replaced stops working at once
        /// (<see cref="AccountService.ConfirmResume"/>), so the replay grace covers only an answer that never arrived. (2) About once a minute the session re-reads its account: a ban or a revocation made by another process (the
        /// operator's console, another hub) ends it; this is also what bounds how long a banned player's character stays leased.
        /// </summary>
        private void AfterLoggedInFrame()
        {
            if (confirmKey.Length > 0)
            {
                string key = confirmKey;
                confirmKey = "";
                try
                {
                    ctx.Work.RunPriority(() => ctx.Accounts.ConfirmResume(key), ok => { }, e => { });
                }
                catch (BusyException)
                {
                    confirmKey = key; // the next frame tries again
                }
            }
            long now = ctx.MonotonicMs();
            if (AccountId.Length > 0 && (now - lastValidatedMs >= RevalidateMs || now < lastValidatedMs))
            {
                lastValidatedMs = now;
                string accountId = AccountId;
                long generation = sessionGen;
                try
                {
                    ctx.Work.RunPriority(() => ctx.Db.GetAccount(accountId), a =>
                    {
                        if (IsClosed)
                            return;
                        if (a != null && generation == 0 && sessionGen == 0 && !a.IsBannedAt(ctx.NowMs()))
                        {
                            sessionGen = a.SessionGen; // a session that arrived with a redirect secret has no generation yet: it takes the current one (a ban or a revocation after this moment ends it)
                            return;
                        }
                        if (a == null || a.IsBannedAt(ctx.NowMs()) || a.SessionGen != generation)
                        {
                            bool banned = a != null && a.IsBannedAt(ctx.NowMs());
                            LogSecurity("session_revoked", "a session ended: its account was banned or its sessions were revoked", "account", AccountLogName(AccountName), "address", addressKey);
                            Close(banned ? "banned" : "sessions revoked", banned ? "This account is banned (ref " + AccountService.BanReference(a.Id) + ")." : AccountSessions.SessionEndedText);
                        }
                    }, e => { });
                }
                catch (BusyException)
                {
                    lastValidatedMs = now - RevalidateMs + 10_000; // shed: look again in ten seconds
                }
            }
        }

        /// <summary>The operation may run now: the right state, nothing else pending, not too soon after the last one of its kind.</summary>
        private bool Gate(byte op, int minIntervalMs, params HandlerState[] states)
        {
            bool stateOk = false;
            foreach (HandlerState s in states)
                if (State == s)
                    stateOk = true;
            if (!stateOk)
            {
                Violation(Violations.WrongState, "operation " + op + " in state " + State);
                return false;
            }
            if (busy)
                return false; // the client is waiting for an answer; a repeat is ignored (not even a strike: UIs can double-click)
            return Allow(op, minIntervalMs);
        }

        private bool Allow(byte op, int minIntervalMs)
        {
            long now = ctx.MonotonicMs();
            if (now < nextAllowed[op])
            {
                TooFast(op, now);
                return false;
            }
            nextAllowed[op] = now + minIntervalMs;
            return true;
        }

        /// <summary>
        /// A request that came before its minimum interval was over is NOT CARRIED OUT and counted lightly: a quarter of a violation point, forgiven within seconds, so a
        /// double-click or a hitch that delivers two requests at once is nothing. Only a SUSTAINED pace (the early-request score, which falls by one per second, reaching
        /// <see cref="SustainedTooFastScore"/>: a script holding the key down, not a hand) turns each further early request into a full violation. The first early requests of a burst are told so (<see cref="AnswerEarly"/>:
        /// a client waits for the answer to what it sent); a sustained pace gets no answer at all.
        /// </summary>
        private void TooFast(byte op, long now)
        {
            tooFastScore = Math.Max(0.0, tooFastScore - Math.Max(0L, now - tooFastAt) * TooFastDecayPerMs) + 1.0;
            tooFastAt = now;
            Strike(Violations.TooFast, "too fast " + op, tooFastScore >= SustainedTooFastScore ? 1.0 : TooFastWeight);
            if (!IsClosed && op != AccountOps.Ping && tooFastScore <= AnsweredEarlyScore)
                AnswerEarly(op);
        }

        /// <summary>The early-request score up to which an early request is still ANSWERED (a double click, a retry a moment after a refusal: a person). Above it the connection is a script: silence and strikes, as before.</summary>
        private const double AnsweredEarlyScore = 3.0;

        private const string EarlyText = "Please wait a moment and try again.";

        /// <summary>
        /// An early request is not carried out, but its sender is told so. A client that sent it has marked itself busy and waits for the answer to THIS request: without a word it would wait for ever (a player who clicks Enter again a few hundred milliseconds
        /// after a refusal would be left with a button that never answers). The answer has the shape the client expects for the operation (a failed login result, a refused enter, a notice) and carries no information about the account.
        /// </summary>
        private void AnswerEarly(byte op)
        {
            switch (op)
            {
                case AccountOps.Login:
                case AccountOps.Register:
                    SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = EarlyText, RetryAfterMs = 1000 }));
                    break;
                case AccountOps.Resume:
                    SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = "", RetryAfterMs = 1000, Outcome = LoginOutcome.Wait }));
                    break;
                case AccountOps.EnterWorld:
                    SendSecure(AccountCodec.EnterResult(new EnterResultMessage { Ok = false, Message = EarlyText }));
                    break;
                default:
                    SendSecure(AccountCodec.Notice(EarlyText));
                    break;
            }
        }

        /// <summary>
        /// Queues work. False (and <paramref name="onBusy"/> was called, <c>busy</c> is cleared) when the queue is full: the client is told so and stays connected.
        /// </summary>
        private bool Enqueue<T>(string op, Func<T> work, Action<T> done, Action<Exception> failed, Action onBusy, bool priority = false)
        {
            try
            {
                if (priority)
                    ctx.Work.RunPriority(work, done, failed);
                else
                    ctx.Work.Run(work, done, failed);
                return true;
            }
            catch (BusyException)
            {
                busy = false;
                ctx.Metrics.Counter("sm_account_busy_total{op=\"" + op + "\"}", "Requests answered with 'busy' because the work queue was full").Inc();
                onBusy();
                return false;
            }
        }

        private const string BusyText = "The server is busy: try again in a moment.";

        /// <summary>The build the client said it is (see <see cref="ClientBuildGate"/>); "" = it said nothing (an older game, or the gate is off and the client was not asked).</summary>
        private string clientBuild = "";
        private bool clientBuildSeen;

        /// <summary>
        /// The build gate (see <see cref="ClientBuildGate"/>): true, with the refusal sent, when the server checks builds and the client's is not one it accepts. A login and a registration are refused with the text of a
        /// failed login (what every client, old or new, shows); a resume with the same text and no outcome code, so the client KEEPS its token (it works again once the game is updated) and shows the text.
        /// The dev login and a redirect's redeem are not checked (see the class).
        /// </summary>
        private bool RefusedByBuild(byte op)
        {
            List<string> accepted = ctx.Settings.AcceptedClientBuilds;
            if (ClientBuildGate.Admits(accepted, clientBuild))
                return false;
            ctx.Metrics.Counter("sm_account_build_refused_total", "Logins refused because the game build is not one the server accepts").Inc();
            // through the limiter: a flood of logins from an old game is one line now and then, not one line each (the build text is the client's, so it is sanitized like every field)
            LogSecurity("build_refused", "login refused: the game build is not one this server accepts", "build", clientBuild.Length == 0 ? "(none)" : clientBuild, "accepted", string.Join(",", accepted), "address", addressKey);
            SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = ClientBuildGate.RefusalText(accepted, clientBuild) }));
            return true;
        }

        private void Login(FrameReader r, bool register)
        {
            byte op = register ? AccountOps.Register : AccountOps.Login;
            if (!Gate(op, register ? 1500 : 750, HandlerState.Secure))
                return;
            string account = r.String(AccountLimits.AccountText);
            string password = r.String(AccountLimits.PasswordText);
            string invite = register && !r.AtEnd ? r.String(AccountLimits.InviteCodeText) : ""; // an optional trailing field of a registration
            bool remember = !r.AtEnd && r.Bool(); // an optional trailing byte: remember this device (a login: right after the password; a registration: after the invitation code)
            AccountCodec.SkipPadding(r); // an optional last field: the client's padding (the size of the frame does not tell the password's length)
            r.ExpectEnd();
            if (RefusedByBuild(op))
                return;
            if (register && !ctx.Settings.AllowRegistration)
            {
                SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = "New accounts are made by the server's operator." }));
                return;
            }
            if (register && ctx.Defense.Level == DefenseLevel.UnderAttack)
            {
                // registration is the first thing a flood of strangers uses: closed while the server is under attack
                ctx.Metrics.Counter("sm_account_busy_total{op=\"register_closed\"}", "Requests answered with 'busy' because the work queue was full").Inc();
                SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = "New accounts cannot be made right now: try again later.", RetryAfterMs = 60_000 }));
                return;
            }
            busy = true;
            string ip = addressKey;
            InviteCodeBook invites = register && ctx.Settings.InviteCodeRequired ? (ctx.Settings.InviteCodes ?? new InviteCodeBook()) : null; // required but no book: nobody gets in (fail closed)
            long epochAtStart = ctx.Sessions.Epoch; // a password changed while this login is being checked must not be overtaken by it
            bool sharedAddress = ctx.Guard != null && ctx.Guard.IsShared(addressKey); // a household, a classroom or a carrier's NAT gets a larger registration budget and a higher spraying limit
            // an account's owner at an address the account was logged in from before is served from the priority lane: a flood of strangers' logins is shed first
            bool priority = !register && ctx.Accounts.Throttle.IsKnownAddress(NameRules.Key(account), addressKey);
            Enqueue(register ? "register" : "login", () =>
            {
                AccountResult res = register ? ctx.Accounts.Register(account, password, ip, invite, invites, sharedAddress) : ctx.Accounts.Login(account, password, ip, sharedAddress, remember);
                if (register && remember)
                    ctx.Accounts.RememberDevice(res, ip);
                List<CharacterListEntry> list = res.Ok ? ListFor(res.Account.Id) : null;
                return new AuthWork { Result = res, List = list };
            }, w =>
            {
                busy = false;
                if (IsClosed)
                    return;
                AccountResult res = w.Result;
                if (res.Ok && ctx.Sessions.ChangedSince(res.Account.Id, epochAtStart))
                {
                    WipeToken(res.ResumeToken); // a token made for a login that is discarded reaches nobody
                    res = AccountResult.Fail("Your password was changed: please log in again.", 0, "throttle");
                }
                if (!res.Ok)
                {
                    // the client gets res.Message (a fixed text); the log gets the account (only if it is a valid name), the reason word and the evidence an operator needs (never the password)
                    LogSecurity(register ? "registration_refused" : "login_refused", register ? "registration refused" : "login refused", "account", FailedAccountLogName(account, res), "address", ip, "reason", res.Message, "why", res.Reason, "detail", res.Evidence);
                    ctx.Metrics.Counter("sm_account_login_failures_total", "Logins and registrations that failed").Inc();
                    if (register)
                        ctx.Metrics.Counter("sm_account_registration_refused_total{reason=\"" + RegistrationReasonLabel(res.Reason) + "\"}", "Registrations that were refused, by reason").Inc();
                    SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = res.Message, RetryAfterMs = res.RetryAfterMs }));
                    return;
                }
                BecomeLoggedIn(res.Account, register ? "Account created." : "", w.List, res.ResumeToken, res.DeviceKey);
            }, e => { busy = false; Fail("The server could not check the account."); },
            () => SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = BusyText, RetryAfterMs = 2000 })), priority);
        }

        /// <summary>A metric label from a fixed set (never text that came from a client).</summary>
        private static string RegistrationReasonLabel(string reason)
        {
            switch (reason)
            {
                case "busy": case "address": case "network": case "ceiling": case "invite": case "taken": case "closed": case "throttle": case "invalid": case "unavailable":
                    return reason;
                default:
                    return "other";
            }
        }

        private sealed class AuthWork
        {
            public AccountResult Result;
            public List<CharacterListEntry> List;
        }

        private void DevLogin(FrameReader r)
        {
            if (!Gate(AccountOps.DevLogin, 500, HandlerState.Secure))
                return;
            r.ExpectEnd();
            bool allowed = ctx.Settings.AllowDevLoginForAll || (ctx.Settings.AllowDevLoginForHost && isLocalHost);
            if (!allowed)
            {
                LogSecurity("devlogin_refused", "dev login refused", "address", addressKey);
                SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = "Passwordless login is not allowed here." }));
                return;
            }
            busy = true;
            string name = string.IsNullOrWhiteSpace(ctx.Settings.DevAccountName) ? "dev" : ctx.Settings.DevAccountName;
            Enqueue("devlogin", () =>
            {
                AccountResult res = ctx.Accounts.DevLogin(name);
                return new AuthWork { Result = res, List = res.Ok ? ListFor(res.Account.Id) : null };
            }, w =>
            {
                busy = false;
                if (IsClosed)
                    return;
                if (!w.Result.Ok)
                {
                    SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = w.Result.Message }));
                    return;
                }
                BecomeLoggedIn(w.Result.Account, "", w.List);
            }, e => { busy = false; Fail("The server could not check the account."); },
            () => SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = BusyText, RetryAfterMs = 2000 })));
        }

        /// <param name="resumeToken">The token to hand the client (a remembered login, or a resume that rotated it); zeroed after it is sealed. Never logged.</param>
        /// <param name="newDeviceKey">Its stored lookup key (what a logout revokes).</param>
        /// <param name="resumed">The session was opened with a resume token (no password was shown).</param>
        private void BecomeLoggedIn(AccountRecord account, string message, List<CharacterListEntry> list, byte[] resumeToken = null, string newDeviceKey = "", bool resumed = false)
        {
            AccountId = account.Id;
            AccountName = account.Name;
            sessionGen = account.SessionGen;
            lastValidatedMs = ctx.MonotonicMs();
            resumedSession = resumed;
            if (!string.IsNullOrEmpty(newDeviceKey))
                deviceKey = newDeviceKey;
            if (resumed)
                confirmKey = newDeviceKey ?? ""; // retired as soon as the client shows it holds it
            SetState(HandlerState.LoggedIn);
            ctx.Metrics.Counter("sm_account_logins_total", "Successful logins and registrations").Inc();
            LogInfo("logged in", "account", AccountLogName(account.Name), "address", addressKey, "remembered", resumeToken != null ? "yes" : "no");
            SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = true, Message = message, AccountName = account.Name, ResumeToken = resumeToken }));
            WipeToken(resumeToken);
            long minAge = ctx.Guard != null ? ctx.Guard.Options.SharedAccountMinAgeMs : 0;
            raise(new GatewayEvent { Kind = GatewayEventKind.Authenticated, ConnKey = connKey, AccountId = account.Id, AccountName = account.Name, AccountEstablished = account.CreatedMs > 0 && ctx.NowMs() - account.CreatedMs >= minAge });
            SendSecure(AccountCodec.Characters(new CharactersMessage { Entries = list ?? new List<CharacterListEntry>() }));
        }

        private List<CharacterListEntry> ListFor(string accountId)
        {
            var entries = new List<CharacterListEntry>();
            foreach (CharacterSummary c in ctx.Db.ListCharacters(accountId, ctx.NowMs()))
                entries.Add(new CharacterListEntry { Id = c.Id, Name = c.Name, Card = c.Card ?? "", LastPlayedMs = c.LastPlayedMs, Online = c.Online });
            return entries;
        }

        private void SendList(string message)
        {
            string accountId = AccountId;
            try
            {
                ctx.Work.RunPriority(() => ListFor(accountId), list =>
                {
                    if (IsClosed)
                        return;
                    SendSecure(AccountCodec.Characters(new CharactersMessage { Entries = list, Message = message ?? "" }));
                }, e => Fail("The character list is not available."));
            }
            catch (BusyException)
            {
                ctx.Metrics.Counter("sm_account_busy_total{op=\"list\"}", "Requests answered with 'busy' because the work queue was full").Inc();
                SendSecure(AccountCodec.Notice(BusyText));
            }
        }

        private void List(FrameReader r)
        {
            if (!Gate(AccountOps.ListCharacters, 500, HandlerState.LoggedIn))
                return;
            r.ExpectEnd();
            SendList("");
        }

        private void Create(FrameReader r)
        {
            if (!Gate(AccountOps.CreateCharacter, 1000, HandlerState.LoggedIn))
                return;
            string name = r.String(AccountLimits.CharacterName);
            string profile = r.String(AccountLimits.ProfileText);
            r.ExpectEnd();
            if (!NameRules.IsValidCharacterName(name, out string reason) || !Validate.DisplayName(name.Trim(), NameRules.MinCharacterChars, NameRules.MaxCharacterChars))
            {
                SendList(string.IsNullOrEmpty(reason) ? "That name cannot be used." : reason);
                return;
            }
            if (!ctx.Profiles.TryValidate(name.Trim(), profile, out string normalized, out string card, out string error))
            {
                SendList(string.IsNullOrEmpty(error) ? "That character could not be made." : error);
                return;
            }
            if (!ctx.Sessions.TryCreateCharacter(AccountId, out long createWait))
            {
                SendList("You have made too many characters today: try again in " + WaitText(createWait) + ".");
                return;
            }
            busy = true;
            string accountId = AccountId;
            int max = ctx.Settings.MaxCharactersPerAccount;
            Enqueue("create", () =>
            {
                var sections = new Dictionary<string, string> { { SectionNames.Profile, normalized }, { SectionNames.Card, card ?? "" } };
                DbResult<CharacterRecord> made = ctx.Db.CreateCharacter(accountId, name.Trim(), sections, max, ctx.NowMs());
                return new CreateWork { Status = made.Status, Message = made.Message, List = ListFor(accountId) };
            }, w =>
            {
                busy = false;
                if (IsClosed)
                    return;
                string text;
                switch (w.Status)
                {
                    case DbStatus.Ok: text = "Character created."; break;
                    case DbStatus.Exists: text = "That name is taken."; break;
                    case DbStatus.LimitReached: text = "You already have the most characters an account may have."; break;
                    default: text = string.IsNullOrEmpty(w.Message) ? "The character could not be made." : w.Message; break;
                }
                if (w.Status == DbStatus.Ok)
                    LogInfo("character created", "account", AccountLogName(AccountName));
                SendSecure(AccountCodec.Characters(new CharactersMessage { Entries = w.List, Message = text }));
            }, e => { busy = false; Fail("The character could not be made."); },
            () =>
            {
                ctx.Sessions.RefundCreateCharacter(accountId); // the work was never started: it must not cost the day's budget
                SendSecure(AccountCodec.Notice(BusyText));
            }, true);
        }

        private sealed class CreateWork
        {
            public DbStatus Status;
            public string Message;
            public List<CharacterListEntry> List;
        }

        private void Delete(FrameReader r)
        {
            if (!Gate(AccountOps.DeleteCharacter, 1000, HandlerState.LoggedIn))
                return;
            string id = r.String(AccountLimits.IdText);
            r.ExpectEnd();
            if (!Validate.Id(id, AccountLimits.IdText))
            {
                Violation(Violations.BadId, "bad character id");
                return;
            }
            if (resumedSession)
            {
                // a session opened with a copied token never showed the password: it cannot destroy anything (a deleted character is recoverable by the operator, but not by the player who never asked)
                SendList("Log in with your password to delete a character.");
                return;
            }
            if (!ctx.Sessions.TryDeleteCharacter(AccountId, out long deleteWait))
            {
                SendList("You have deleted too many characters today: try again in " + WaitText(deleteWait) + ".");
                return;
            }
            busy = true;
            string accountId = AccountId;
            Enqueue("delete", () =>
            {
                DbStatus s = ctx.Db.DeleteCharacter(accountId, id, ctx.NowMs());
                return new CreateWork { Status = s, List = ListFor(accountId) };
            }, w =>
            {
                busy = false;
                if (IsClosed)
                    return;
                string text = w.Status == DbStatus.Ok ? "Character deleted." : w.Status == DbStatus.Held ? "That character is being played right now." : "That character could not be deleted.";
                if (w.Status == DbStatus.Ok)
                    LogSecurity("character_deleted", "character deleted", "account", AccountLogName(AccountName), "character", id);
                SendSecure(AccountCodec.Characters(new CharactersMessage { Entries = w.List, Message = text }));
            }, e => { busy = false; Fail("The character could not be deleted."); },
            () =>
            {
                ctx.Sessions.RefundDeleteCharacter(accountId);
                SendSecure(AccountCodec.Notice(BusyText));
            }, true);
        }

        private void Enter(FrameReader r)
        {
            if (!Gate(AccountOps.EnterWorld, 1000, HandlerState.LoggedIn))
                return;
            string id = r.String(AccountLimits.IdText);
            r.ExpectEnd();
            if (!Validate.Id(id, AccountLimits.IdText))
            {
                Violation(Violations.BadId, "bad character id");
                return;
            }
            if (!ctx.Sessions.TryEnter(AccountId, out long enterWait))
            {
                // a budget per ACCOUNT (not per connection): cycling Enter and Leave is the cheapest way to keep the game server and the database busy. No strike: this is a limit, not a violation.
                SendSecure(AccountCodec.EnterResult(new EnterResultMessage { Ok = false, Message = "You are entering and leaving too quickly: wait " + WaitText(enterWait) + "." }));
                return;
            }
            busy = true;
            string accountId = AccountId;
            Enqueue("enter", () =>
            {
                CharacterRecord c = ctx.Db.GetCharacter(id);
                if (c == null || c.IsDeleted || c.AccountId != accountId)
                    return false;
                ctx.Grants?.Authorize(accountId, id, null);
                return true;
            }, ok =>
            {
                busy = false;
                if (IsClosed)
                    return;
                if (!ok)
                {
                    SendSecure(AccountCodec.EnterResult(new EnterResultMessage { Ok = false, Message = "That character is not available." }));
                    return;
                }
                CharacterId = id;
                SetState(HandlerState.Entering);
                raise(new GatewayEvent { Kind = GatewayEventKind.EnterWorld, ConnKey = connKey, AccountId = AccountId, AccountName = AccountName, CharacterId = id });
            }, e => { busy = false; Fail("The character could not be opened."); },
            () =>
            {
                ctx.Sessions.RefundEnter(accountId);
                SendSecure(AccountCodec.EnterResult(new EnterResultMessage { Ok = false, Message = BusyText }));
            }, true);
        }

        private void Leave(FrameReader r)
        {
            r.ExpectEnd();
            if (State != HandlerState.InWorld)
            {
                Violation(Violations.LeaveOutsideWorld);
                return;
            }
            if (!Allow(AccountOps.LeaveWorld, 1000))
                return;
            ctx.Sessions.NoteLeave(AccountId);
            raise(new GatewayEvent { Kind = GatewayEventKind.LeaveWorld, ConnKey = connKey, AccountId = AccountId, AccountName = AccountName, CharacterId = CharacterId });
        }

        private void ChangePassword(FrameReader r)
        {
            if (!Gate(AccountOps.ChangePassword, 2000, HandlerState.LoggedIn, HandlerState.InWorld))
                return;
            string oldPassword = r.String(AccountLimits.PasswordText);
            string newPassword = r.String(AccountLimits.PasswordText);
            AccountCodec.SkipPadding(r);
            r.ExpectEnd();
            busy = true;
            string accountId = AccountId, ip = addressKey;
            Enqueue("password", () => ctx.Accounts.ChangePassword(accountId, oldPassword, newPassword, ip), res =>
            {
                busy = false;
                if (IsClosed)
                    return;
                if (res.Ok)
                {
                    LogSecurity("password_changed", "password changed", "account", AccountLogName(AccountName), "address", ip);
                    if (res.SessionGen > 0)
                        sessionGen = res.SessionGen; // this session stays: it was made by the owner who just proved the password, under the new generation
                    resumedSession = false; // the password was just shown
                    ctx.Sessions.PasswordChanged(accountId, connKey); // everybody else who is logged in as this account is ended
                }
                else
                    LogSecurity("password_change_refused", "password change refused", "account", AccountLogName(AccountName), "address", ip);
                SendSecure(AccountCodec.PasswordChanged(new SimpleResultMessage { Ok = res.Ok, Message = res.Message }));
            }, e => { busy = false; Fail("The password could not be changed."); },
            () => SendSecure(AccountCodec.PasswordChanged(new SimpleResultMessage { Ok = false, Message = BusyText })), true);
        }

        private static void WipeToken(byte[] token)
        {
            if (token != null)
                Array.Clear(token, 0, token.Length);
        }

        /// <summary>
        /// A resume token: ONE code path with the password login (the same state gate, interval, admission, bounded work queue and completion), but no password hashing. The client hears one of three things: logged in (with the
        /// rotated token), "show the login form" (<see cref="LoginOutcome.NeedPassword"/>, the same for every refusal) or "wait". Nothing about the token or why it failed reaches the client, the log or a metric label.
        /// </summary>
        private void Resume(FrameReader r)
        {
            if (!Gate(AccountOps.Resume, 750, HandlerState.Secure))
                return;
            byte[] token = r.Bytes(AccountLimits.ResumeTokenBytes); // longer is malformed; a shorter one is simply a token that matches nothing
            r.ExpectEnd();
            if (RefusedByBuild(AccountOps.Resume))
                return; // (the token is not looked at, so it is not spent: it still works once the game is updated)
            busy = true;
            string ip = addressKey;
            long epochAtStart = ctx.Sessions.Epoch;
            bool sharedAddress = ctx.Guard != null && ctx.Guard.IsShared(addressKey); // a household, a classroom or a carrier's NAT reconnecting together after a restart
            bool trusted = ctx.Guard != null && ctx.Guard.HasRecentAuthentication(addressKey); // somebody logged in from here lately: it may use the reserved share of the server-wide resume budget
            Enqueue("resume", () =>
            {
                AccountResult res = ctx.Accounts.Resume(token, ip, sharedAddress, trusted);
                WipeToken(token);
                List<CharacterListEntry> list = res.Ok ? ListFor(res.Account.Id) : null;
                return new AuthWork { Result = res, List = list };
            }, w =>
            {
                busy = false;
                if (IsClosed)
                {
                    WipeToken(w.Result.ResumeToken);
                    return;
                }
                AccountResult res = w.Result;
                if (res.Ok && ctx.Sessions.ChangedSince(res.Account.Id, epochAtStart))
                {
                    WipeToken(res.ResumeToken);
                    res = new AccountResult { Ok = false, Message = AccountService.NeedPasswordText, Reason = "need_password", Outcome = LoginOutcome.NeedPassword };
                }
                ctx.Accounts.CountResume(res);
                if (!res.Ok)
                {
                    ctx.Metrics.Counter("sm_account_login_failures_total", "Logins and registrations that failed").Inc();
                    if (res.Replayed)
                        LogSecurity("resume_replayed", "a resume token that was already replaced was presented again: every resume token of the account was revoked", "account", res.AccountExists && res.Account != null ? AccountLogName(res.Account.Name) : "unknown", "address", ip);
                    else
                        LogSecurity("resume_refused", "resume refused", "address", ip, "why", res.Reason);
                    SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = res.Message, RetryAfterMs = res.RetryAfterMs, Outcome = res.Outcome == LoginOutcome.None ? LoginOutcome.NeedPassword : res.Outcome }));
                    return;
                }
                BecomeLoggedIn(res.Account, "", w.List, res.ResumeToken, res.DeviceKey, true);
            }, e => { busy = false; WipeToken(token); Fail("The server could not check the account."); },
            () =>
            {
                WipeToken(token);
                ctx.Accounts.CountResume(new AccountResult { Outcome = LoginOutcome.Wait });
                SendSecure(AccountCodec.LoginResult(new LoginResultMessage { Ok = false, Message = BusyText, RetryAfterMs = 2000, Outcome = LoginOutcome.Wait }));
            }, true);
        }

        /// <summary>The owner, logged in, re-sends the CURRENT password: every session and resume token of the account dies, the other live sessions are ended through the registry, this one stays.</summary>
        private void LogOutEverywhere(FrameReader r)
        {
            if (!Gate(AccountOps.LogOutEverywhere, 2000, HandlerState.LoggedIn, HandlerState.InWorld))
                return;
            string password = r.String(AccountLimits.PasswordText);
            AccountCodec.SkipPadding(r);
            r.ExpectEnd();
            busy = true;
            string accountId = AccountId, ip = addressKey;
            Enqueue("logout_everywhere", () => ctx.Accounts.LogOutEverywhere(accountId, password, ip), res =>
            {
                busy = false;
                if (IsClosed)
                    return;
                if (res.Ok)
                {
                    LogSecurity("logged_out_everywhere", "logged out everywhere", "account", AccountLogName(AccountName), "address", ip);
                    if (res.SessionGen > 0)
                        sessionGen = res.SessionGen;
                    resumedSession = false;
                    ctx.Sessions.LoggedOutEverywhere(accountId, connKey);
                    deviceKey = "";
                }
                else
                    LogSecurity("logout_everywhere_refused", "log out everywhere refused", "account", AccountLogName(AccountName), "address", ip);
                SendSecure(AccountCodec.LoggedOutEverywhere(new SimpleResultMessage { Ok = res.Ok, Message = res.Message }));
            }, e => { busy = false; Fail("The sessions could not be ended."); },
            () => SendSecure(AccountCodec.LoggedOutEverywhere(new SimpleResultMessage { Ok = false, Message = BusyText })), true);
        }

        /// <summary>
        /// Logout: the session ends. A logout that PRESENTS a resume token ("forget this device") revokes it, and the token this session was made with (the client may have lost the answer that carried the newest one);
        /// a plain logout (an older client, or a player who only switches away) leaves the device remembered. A full queue sends the revocation to the background lane; it never runs on the caller's thread.
        /// </summary>
        private void Logout(FrameReader r)
        {
            byte[] presented = r.AtEnd ? null : r.Bytes(AccountLimits.ResumeTokenBytes);
            r.ExpectEnd();
            if (presented != null && presented.Length != AccountLimits.ResumeTokenBytes)
                throw new ProtocolException("A malformed resume token.");
            string key = presented != null ? deviceKey : "", ip = addressKey;
            deviceKey = "";
            if ((key.Length > 0 || presented != null) && ctx.Accounts != null)
            {
                try
                {
                    // The priority lane is for people who have shown who they are (a login, a remembered owner); a connection that has only finished the handshake and presents a token to be revoked uses the background lane.
                    if (State != HandlerState.LoggedIn && State != HandlerState.Entering && State != HandlerState.InWorld && State != HandlerState.Redirecting)
                        ctx.Work.RunBackground(() => ctx.Accounts.RevokeResume(key, presented, ip), revoked => WipeToken(presented), e => WipeToken(presented));
                    else
                        ctx.Work.RunPriority(() => ctx.Accounts.RevokeResume(key, presented, ip), revoked => WipeToken(presented), e => WipeToken(presented));
                }
                catch (BusyException)
                {
                    // The queue is full. The revocation is NEVER run here (this is the game's main thread, under the gateway's lock: a stalled database would stall the server tick, once per logout): it goes to the
                    // background lane (its own bounded places); when even that is full it is dropped and counted (the token then lives until it expires, which is bounded) rather than blocking anybody.
                    try
                    {
                        ctx.Work.RunBackground(() => ctx.Accounts.RevokeResume(key, presented, ip), revoked => WipeToken(presented), e => WipeToken(presented));
                    }
                    catch (BusyException)
                    {
                        ctx.Metrics.Counter("sm_account_logout_revocations_dropped_total", "Logout token revocations dropped because every queue was full (the token lives until it expires)").Inc();
                        WipeToken(presented);
                    }
                }
            }
            Close("logout");
        }

        /// <summary>A wait as a few words for a player: "5 seconds", "3 minutes", "2 hours".</summary>
        private static string WaitText(long ms)
        {
            long s = Math.Max(1, (ms + 999) / 1000);
            if (s < 120)
                return s + " seconds";
            long m = (s + 59) / 60;
            if (m < 120)
                return m + " minutes";
            return ((m + 59) / 60) + " hours";
        }

        private void Redeem(FrameReader r)
        {
            if (!Gate(AccountOps.Redeem, 1000, HandlerState.Secure))
                return;
            string transferId = r.String(AccountLimits.IdText);
            byte[] secret = r.Bytes(AccountLimits.SecretBytes);
            r.ExpectEnd();
            if (ctx.Redeemer == null || !Validate.Id(transferId, AccountLimits.IdText) || secret.Length != AccountLimits.SecretBytes)
            {
                SendSecure(AccountCodec.RedeemResult(new SimpleResultMessage { Ok = false, Message = "That redirect cannot be used." }));
                Strike(Violations.BadRedeem, "bad redeem", 2);
                return;
            }
            busy = true;
            Enqueue("redeem", () => ctx.Redeemer.Redeem(transferId, secret), o =>
            {
                busy = false;
                if (IsClosed)
                    return;
                if (!o.Ok)
                {
                    LogSecurity("redirect_refused", "redirect refused", "address", addressKey, "reason", o.Message);
                    ctx.Metrics.Counter("sm_account_redeem_failures_total", "Redirect secrets that were refused").Inc();
                    SendSecure(AccountCodec.RedeemResult(new SimpleResultMessage { Ok = false, Message = "That redirect cannot be used." }));
                    Strike(Violations.FailedRedeem, "failed redeem", FailedRedeemWeight);
                    return;
                }
                AccountId = o.AccountId;
                AccountName = o.AccountName;
                CharacterId = o.CharacterId;
                SetState(HandlerState.Entering);
                SendSecure(AccountCodec.RedeemResult(new SimpleResultMessage { Ok = true }));
                raise(new GatewayEvent { Kind = GatewayEventKind.Authenticated, ConnKey = connKey, AccountId = o.AccountId, AccountName = o.AccountName });
                raise(new GatewayEvent { Kind = GatewayEventKind.Redeemed, ConnKey = connKey, AccountId = o.AccountId, AccountName = o.AccountName, CharacterId = o.CharacterId, TransferId = transferId });
            }, e => { busy = false; Fail("That redirect could not be checked."); },
            () => SendSecure(AccountCodec.RedeemResult(new SimpleResultMessage { Ok = false, Message = BusyText })), true);
        }

        // ================================================================== calls from the game server
        /// <summary>The game server's answer to an enter request.</summary>
        public void ReportEnter(bool ok, string message)
        {
            if (IsClosed || State != HandlerState.Entering)
                return;
            if (ok)
            {
                SetState(HandlerState.InWorld);
                SendSecure(AccountCodec.EnterResult(new EnterResultMessage { Ok = true }));
                return;
            }
            SetState(HandlerState.LoggedIn);
            CharacterId = "";
            SendSecure(AccountCodec.EnterResult(new EnterResultMessage { Ok = false, Message = message }));
            SendList("");
        }

        /// <summary>The player was removed from the world: back to the list.</summary>
        public void ReportWorldLeft()
        {
            if (IsClosed || (State != HandlerState.InWorld && State != HandlerState.Entering))
                return;
            SetState(HandlerState.LoggedIn);
            CharacterId = "";
            SendList("");
        }

        /// <summary>Tells the client to continue on another server (the redirect service of the hub calls this).</summary>
        public bool SendRedirect(RedirectMessage m)
        {
            if (IsClosed || session == null || (State != HandlerState.InWorld && State != HandlerState.Entering && State != HandlerState.LoggedIn))
                return false;
            SendSecure(AccountCodec.Redirect(m));
            SetState(HandlerState.Redirecting);
            return true;
        }

        public void SendNotice(string text)
        {
            if (!IsClosed && session != null)
                SendSecure(AccountCodec.Notice(text));
        }

        /// <summary>Ends the session (the caller disconnects the client). A reason is sent to the client when the channel is up.</summary>
        public void Close(string reason) => Close(reason, false, null);

        /// <summary>
        /// Ends the session with TWO texts: <paramref name="evidence"/> goes to the log and to the relay (<see cref="GatewayEvent.Reason"/>: it may say why in detail), <paramref name="clientText"/> is the short FIXED
        /// sentence the client is shown. Nothing a relay or an attacker chose is ever echoed to the client.
        /// </summary>
        public void Close(string evidence, string clientText) => Close(evidence, false, clientText);

        private void CloseAbuse(string reason) => Close(reason, true, null);

        private void Close(string reason, bool abuse, string clientText)
        {
            if (IsClosed)
                return;
            string shown = string.IsNullOrEmpty(clientText) ? reason : clientText;
            if (session != null && !session.IsClosed && !string.IsNullOrEmpty(shown) && reason != "logout")
            {
                try
                {
                    send(session.Seal(AccountCodec.Kick(shown)));
                }
                catch (InvalidOperationException)
                {
                }
            }
            SetState(HandlerState.Closed);
            session?.Dispose();
            if (!closeRaised)
            {
                closeRaised = true;
                raise(new GatewayEvent { Kind = GatewayEventKind.Closed, ConnKey = connKey, AccountId = AccountId, AccountName = AccountName, CharacterId = CharacterId, Reason = reason ?? "", Abuse = abuse });
            }
        }

        /// <summary>The connection is gone: ends the session without sending anything.</summary>
        public void Abort(string reason)
        {
            if (IsClosed)
                return;
            SetState(HandlerState.Closed);
            session?.Dispose();
            if (!closeRaised)
            {
                closeRaised = true;
                raise(new GatewayEvent { Kind = GatewayEventKind.Closed, ConnKey = connKey, AccountId = AccountId, AccountName = AccountName, CharacterId = CharacterId, Reason = reason ?? "", ByRelay = true });
            }
        }

        // ================================================================== helpers
        private void SetState(HandlerState state)
        {
            if (State == state)
                return;
            State = state;
            stateChanged?.Invoke(state);
        }

        private void SendSecure(byte[] plain)
        {
            if (session == null || session.IsClosed)
                return;
            try
            {
                send(session.Seal(plain));
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void Fail(string message)
        {
            if (IsClosed)
                return;
            SendSecure(AccountCodec.Notice(message));
        }

        /// <summary>A line about abuse or refusal: rate limited per reason (a flood must not become a log flood) and every field value sanitised by <see cref="LogSanitizer"/> (escaped, at most 96 characters).</summary>
        private void LogSecurity(string reason, string message, params string[] fields)
        {
            fields = LogSanitizer.Fields(fields);
            if (ctx.LogLimiter != null)
                ctx.LogLimiter.Security(log, reason, message, fields);
            else
                log.Security(message, fields);
        }

        private void LogInfo(string message, params string[] fields) => log.Info(message, LogSanitizer.Fields(fields));

        /// <summary>
        /// An account name fit for a log. A valid account name is logged as it is. Anything else (a password typed into the name field, a line of injected log text, a megabyte of garbage) is NEVER echoed: the
        /// log gets <c>invalid-name:</c> and eight hex digits of a keyed hash (<see cref="LogSanitizer.Keyed"/>), enough to see that two lines are the same text and nothing more.
        /// </summary>
        internal static string AccountLogName(string name)
        {
            if (Validate.AccountName(name))
                return name; // only a name that passes the account-name rule is ever written as it is
            return "invalid-name:" + LogSanitizer.Keyed(name);
        }

        /// <summary>
        /// The account name for the log line of a FAILED login or registration. The text came from a client that did not get in, and players do type their PASSWORD into the name field (a password of letters, digits and
        /// . _ - is a perfectly valid name): the real text is written only when the account is known to exist (the login failed on its password, so the name is a name); every other failure gets the keyed-hash
        /// stand-in, which shows that two lines are the same text and nothing more.
        /// </summary>
        internal static string FailedAccountLogName(string name, AccountResult result) =>
            result != null && result.AccountExists ? AccountLogName(name) : "invalid-name:" + LogSanitizer.Keyed(name);

        private void Violation(Violations kind, string detail = "")
        {
            LogSecurity("violation_" + ViolationLabels[(int)kind], "protocol violation", "what", string.IsNullOrEmpty(detail) ? ViolationLabels[(int)kind] : detail, "conn", connKey.ToString(), "address", addressKey);
            Strike(kind, detail, 1);
        }

        /// <summary>
        /// Adds violation points. Fractions stay fractions (nothing rounds them up: six double-clicks of 0.5 are three points, not six) and the score decays with time, so an honest session that now and then
        /// sends something too soon is never worn down; six points close the session.
        /// </summary>
        private void Strike(Violations kind, string detail, double weight)
        {
            ctx.Metrics.Counter("sm_account_violations_total{reason=\"" + ViolationLabels[(int)kind] + "\"}", "Invalid or unexpected account messages").Inc();
            long now = ctx.MonotonicMs();
            violations = Math.Max(0.0, violations - Math.Max(0L, now - violationsAt) * ViolationDecayPerMs) + weight;
            violationsAt = now;
            if (violations >= MaxViolations)
                CloseAbuse("Too many invalid requests.");
        }
    }
}
