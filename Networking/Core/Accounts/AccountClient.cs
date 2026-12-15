using System;
using System.Collections.Generic;
using System.Text;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Accounts
{
    public enum ClientPhase
    {
        Idle = 0,
        /// <summary>Trust on first use: asked the server for its public key.</summary>
        QueryingKey,
        /// <summary>The hello was sent; waiting for the server's proof that it holds the pinned key.</summary>
        Handshaking,
        /// <summary>The channel is up (and verified): log in or register.</summary>
        Secure,
        LoggedIn,
        /// <summary>A character was chosen; waiting for the world.</summary>
        Entering,
        InWorld,
        /// <summary>The server sent this client to another server.</summary>
        Redirecting,
        Closed,
        Failed,
    }

    /// <summary>
    /// The client side of the account conversation, as plain C# (the Unity relay only moves bytes in and out). It verifies the server against pinned keys (or first-use trust),
    /// runs the handshake, and then offers the operations; results arrive as state and events. A refused or tampered frame fails the whole session: there is no downgrade
    /// and no way to send a password before the channel is verified.
    /// </summary>
    public sealed class AccountClient
    {
        private readonly string trustId;
        private readonly string currentHost;
        private readonly ServerTrust trust;
        private readonly IRandomSource rng;

        private readonly Func<long> nowMs;

        private List<byte[]> keys = new List<byte[]>();
        private int keyIndex;
        private byte[] usedKey;
        private SecureInitiator initiator;
        private SecureSession session;
        // the handshake: the hello made for the key being tried, the retry cookie the server gave for it, and the single retry after a "busy"
        private byte[] pendingHello;
        private byte[] cookie;
        private long cookieAtMs;
        private int cookieRounds;
        private int busyRetries;
        private long retryAtMs;

        /// <summary>A cookie is good for at least a minute on the server; a client reuses it (for the next pinned key, for the retry after "busy") for this long.</summary>
        private const long CookieReuseMs = 45_000;
        /// <summary>After a "busy" the client tries ONCE more, this long after (plus up to <see cref="RetryJitterMs"/>): a busy server must not be hammered by everybody it turned away.</summary>
        public const long BusyRetryDelayMs = 2_500;
        public const long RetryJitterMs = 500;

        /// <summary>Where the client's frames go (the relay RPC). Must be set before <see cref="Start"/>.</summary>
        public Action<byte[]> Send;

        public ClientPhase Phase { get; private set; } = ClientPhase.Idle;
        public string FailureReason { get; private set; } = "";
        public ServerInfoMessage Info { get; private set; }
        public string AccountName { get; private set; } = "";
        public CharacterListEntry[] Characters { get; private set; } = new CharacterListEntry[0];
        /// <summary>The last thing the server said to show the player.</summary>
        public string Message { get; private set; } = "";
        /// <summary>A request is out and its answer has not come.</summary>
        public bool Busy { get; private set; }
        /// <summary>When a login must wait: milliseconds from the last answer.</summary>
        public long RetryAfterMs { get; private set; }
        /// <summary>The fingerprint of the server key the channel was verified with.</summary>
        public string ServerFingerprint => usedKey != null ? Fingerprints.Of(usedKey) : "";
        public SecureSession Session => session;

        /// <summary>Where the resume token of this server is kept (the Unity side supplies the storage). Null = this client never remembers anyone.</summary>
        public IResumeTokenStore TokenStore { get; set; }
        /// <summary>
        /// This game's build (the Unity side sets Application.version). Sent to a server that announces the build check (<see cref="AccountCodec.ServerFeatureBuildCheck"/>), right when the announcement arrives and before
        /// anything that announcement lets happen (a resume): see <see cref="ClientBuildGate"/>. Empty = nothing is sent, and such a server refuses the login as it would an older game's.
        /// </summary>
        public string Build { get; set; } = "";
        /// <summary>The server announced the build check and this client sent its build.</summary>
        public bool BuildSent { get; private set; }
        /// <summary>The failure code of the last login or resume: <see cref="LoginOutcome.NeedPassword"/> means "show the login form" (NOT an error: <see cref="Message"/> is empty), <see cref="LoginOutcome.Wait"/> that the server asked to try again later.</summary>
        public LoginOutcome Outcome { get; private set; }
        /// <summary>The server does not know this device (any more): show the login form. Cleared by the next successful login.</summary>
        public bool NeedsPassword { get; private set; }
        /// <summary>The server has resume tokens on (it said so in the feature announcement that follows its server info).</summary>
        public bool ResumeSupported => Info != null && Info.ResumeSupported;

        /// <summary>
        /// How long after the server info the client waits for the feature announcement before it concludes the server has none (an older server, or one with tokens off, never sends one). A newer server sends it right behind
        /// the server info, in the same moment.
        /// </summary>
        public const long FeaturesWaitMs = 2_000;

        /// <summary>
        /// The server's features are known: its announcement arrived, or it did not come within <see cref="FeaturesWaitMs"/> of the server info. Decide about a stored resume token (use it, or forget it because the server has
        /// no tokens) only when this is true: a token must never be thrown away because an announcement was still on its way. <see cref="Changed"/> is raised when the wait ends.
        /// </summary>
        public bool FeaturesKnown => featuresReceived || (Info != null && nowMs() - infoAtMs >= FeaturesWaitMs);
        /// <summary>This client has already sent its one resume of the connection.</summary>
        public bool ResumeAttempted => resumeAttempts > 0;

        private int resumeAttempts;
        private int resumeWaits;
        private long resumeRetryAtMs;
        private long resumeJitterMs;
        private bool resumeInFlight;
        private bool pendingResumeSupported;
        private bool featuresReceived;
        private bool featuresWaitRaised;
        private long infoAtMs;
        private bool rememberRequested;
        /// <summary>The most resumes one connection may send that the server ANSWERED (a login or a refusal): ONE. A refused token is never retried by the client on its own (a loop of dialogs, and failed resumes count against the player's address).</summary>
        public const int MaxResumesPerConnection = 1;
        /// <summary>
        /// The most times one connection's resume is told to WAIT (the address's budget, a busy queue, a database coming back) and tries again after the time the server named plus a little jitter. A wait spends nothing: the token is kept
        /// and the player is not sent to the password form (typing the password costs the server the hash the token was meant to spare). After this many waits the form is shown.
        /// </summary>
        public const int MaxResumeWaits = 3;

        /// <summary>The resume was told to wait and will be tried again by itself (<see cref="Tick"/>) or by the next <see cref="TryAutoResume"/>: show "signing you in", not the password form.</summary>
        public bool ResumeWaiting => resumeRetryAtMs != 0 && Phase == ClientPhase.Secure;

        /// <summary>Anything that changed (phase, message, characters).</summary>
        public event Action Changed;
        public event Action<RedirectMessage> RedirectReceived;
        public event Action<SimpleResultMessage> PasswordChanged;
        /// <summary>The answer to <see cref="LogOutEverywhere"/>: every session and resume token of the account is ended (this device's stored token has been forgotten).</summary>
        public event Action<SimpleResultMessage> LoggedOutEverywhere;
        /// <summary>First-use trust learned a key: show its fingerprint (a player can compare it with the server operator's).</summary>
        public event Action<string> KeyLearned;

        /// <summary>Where this client may be sent by a redirect (the server is not trusted to name any address). The default allows only the host it is connected to.</summary>
        public RedirectPolicy RedirectPolicy { get; set; } = new RedirectPolicy();

        /// <param name="trustId">The LOGICAL identity of the account service this client trusts ("hub", the game's name): it keys first-use trust. NOT the address of a node the client happens to be connected to: every server of a game relays to the same account service, and a redirect moves the client to another address without changing who it trusts.</param>
        /// <param name="currentHost">The host this client is connected to (for <see cref="RedirectPolicy"/>).</param>
        /// <param name="nowMs">The clock the single retry after a "busy" waits on (default: the monotonic clock). <see cref="Tick"/> must be called regularly for the retry to happen.</param>
        public AccountClient(string trustId, ServerTrust trust, IRandomSource rng = null, string currentHost = "", Func<long> nowMs = null)
        {
            this.trustId = trustId ?? "";
            this.currentHost = currentHost ?? "";
            this.trust = trust ?? throw new ArgumentNullException(nameof(trust));
            this.rng = rng ?? SystemRandom.Instance;
            this.nowMs = nowMs ?? MonotonicClock.Source;
        }

        private void Raise() => Changed?.Invoke();

        private void SetPhase(ClientPhase p)
        {
            Phase = p;
            Raise();
        }

        // ================================================================== starting
        public void Start()
        {
            if (Phase != ClientPhase.Idle)
                return;
            switch (trust.Candidates(trustId, out keys))
            {
                case TrustOutcome.Known:
                    // Keys are pinned (or remembered): go straight to the handshake. Nobody on the path is asked anything: the server proves it holds a key this game knows,
                    // or the handshake fails. (A key query answered by a relay could only be believed if it matched a pin, which tells us nothing new.)
                    keyIndex = 0;
                    SendHello(keys[0]);
                    break;
                case TrustOutcome.NeedsFirstUse:
                    // Development and LANs: ask for the key, remember it (trust on first use, weaker; the fingerprint is shown), refuse a different one later.
                    SetPhase(ClientPhase.QueryingKey);
                    Send(SecureChannelProtocol.BuildKeyQuery()); // padded to the size of the answer: a server never replies to a stranger with more than the stranger sent
                    break;
                default:
                    Fail("This server cannot be verified: no key is pinned for it and first-use trust is off.");
                    break;
            }
        }

        private void SendHello(byte[] serverKey)
        {
            usedKey = serverKey;
            initiator = new SecureInitiator(serverKey, null, rng);
            pendingHello = initiator.CreateHello();
            cookieRounds = 0;
            SetPhase(ClientPhase.Handshaking);
            SendPendingHello();
        }

        /// <summary>The hello for the key being tried: inside a cookie hello when the server gave a cookie recently (it stays valid for a minute or more), as a plain first hello (to be answered with a cookie) otherwise.</summary>
        private void SendPendingHello()
        {
            if (cookie != null && nowMs() - cookieAtMs < CookieReuseMs)
                Send(SecureChannelProtocol.BuildCookieHello(cookie, pendingHello));
            else
            {
                cookie = null;
                Send(pendingHello);
            }
        }

        /// <summary>
        /// Gives the client a chance to act on time: the ONE retry after a "busy" answer happens here, a few seconds later (a client that retried at once, or in a loop, would turn a busy server into a dead one).
        /// While logged in it also sends a keep-alive ping once a minute (<see cref="KeepAliveMs"/>). Call it every frame (or every second or so) from the moment the client starts until it ends; it costs a comparison.
        /// </summary>
        public void Tick()
        {
            if (Phase >= ClientPhase.LoggedIn && Phase <= ClientPhase.InWorld)
            {
                KeepAlive();
                return;
            }
            if (Phase == ClientPhase.Secure && resumeRetryAtMs != 0 && !Busy && nowMs() >= resumeRetryAtMs + resumeJitterMs)
            {
                TryAutoResume(); // the server said "wait this long" to the resume: the time is up
                return;
            }
            if (Phase == ClientPhase.Secure && Info != null && !featuresReceived && !featuresWaitRaised && FeaturesKnown)
            {
                featuresWaitRaised = true;
                Raise(); // no announcement came: this server has no tokens (whoever waited for the answer may decide now)
                return;
            }
            if (Phase != ClientPhase.Handshaking || retryAtMs == 0 || nowMs() < retryAtMs)
                return;
            retryAtMs = 0;
            Message = "";
            SendPendingHello();
            Raise();
        }

        /// <summary>How often a logged-in client that is otherwise silent pings the server (the server disconnects a logged-in connection that sends no frame at all for five minutes by default: a player who looks at the character list or the character creator that long must not be thrown out).</summary>
        public const long KeepAliveMs = 60_000;

        private long lastKeepAliveMs;
        private uint keepAliveNonce;

        /// <summary>While logged in (at the list, entering, in the world) sends a ping about once a minute. Costs one comparison per call.</summary>
        private void KeepAlive()
        {
            long now = nowMs();
            if (lastKeepAliveMs == 0)
            {
                lastKeepAliveMs = now == 0 ? 1 : now; // the first tick after logging in starts the interval
                return;
            }
            if (now - lastKeepAliveMs < KeepAliveMs && now >= lastKeepAliveMs)
                return;
            lastKeepAliveMs = now == 0 ? 1 : now;
            Ping(++keepAliveNonce);
        }

        // ================================================================== frames from the server
        public void OnFrame(byte[] frame)
        {
            if (Phase == ClientPhase.Closed || Phase == ClientPhase.Failed || Phase == ClientPhase.Idle)
                return;
            if (frame == null || frame.Length == 0)
            {
                Fail("The server sent an empty message.");
                return;
            }
            switch (Phase)
            {
                case ClientPhase.QueryingKey:
                    OnKey(frame);
                    return;
                case ClientPhase.Handshaking:
                    if (frame.Length == SecureChannelProtocol.CookieReplySize && frame[0] == SecureChannelProtocol.TypeCookie)
                    {
                        OnCookie(frame);
                        return;
                    }
                    if (frame.Length == 1 && frame[0] == SecureChannelProtocol.TypeOutdated)
                    {
                        // another version of the secure protocol: trying another key cannot help, only an update can
                        Fail("This game and the server do not speak the same version of the secure login protocol. Update the game (or ask the server's operator to update the server).");
                        return;
                    }
                    if (frame.Length == 1 && frame[0] == SecureChannelProtocol.TypeBusy)
                    {
                        OnBusy();
                        return;
                    }
                    if (frame.Length == 1 && frame[0] == SecureChannelProtocol.TypeReject)
                    {
                        if (keyIndex + 1 < keys.Count)
                        {
                            keyIndex++; // a rotation: another pinned key may be the one the server holds
                            SendHello(keys[keyIndex]);
                            return;
                        }
                        Fail("The server refused the secure handshake: it does not recognise the key this game has for it (it may have been replaced: update the game, or clear the remembered key).");
                        return;
                    }
                    OnReply(frame);
                    return;
            }
            if (session == null || !session.TryOpen(frame, null, out byte[] plain))
            {
                Fail("The secure channel failed: the connection may have been tampered with.");
                return;
            }
            try
            {
                Handle(plain);
            }
            catch (ProtocolException)
            {
                Fail("The server sent a message that could not be understood.");
            }
        }

        /// <summary>The server answered the hello with a retry cookie: send the same hello again inside it (this is what lets the server do its elliptic-curve work for us and for nobody who cannot receive replies).</summary>
        private void OnCookie(byte[] frame)
        {
            if (++cookieRounds > 2)
            {
                Fail("The server did not accept the secure handshake (it kept asking for a new retry cookie).");
                return;
            }
            cookie = new byte[SecureChannelProtocol.CookieSize];
            Buffer.BlockCopy(frame, 1, cookie, 0, cookie.Length);
            cookieAtMs = nowMs();
            Send(SecureChannelProtocol.BuildCookieHello(cookie, pendingHello));
        }

        /// <summary>The server has no handshake budget for us right now: say so, and try again ONCE after a few seconds (see <see cref="Tick"/>); a second "busy" ends the attempt.</summary>
        private void OnBusy()
        {
            if (busyRetries >= 1)
            {
                Fail("The server is busy right now. Try again in a minute.");
                return;
            }
            busyRetries++;
            var jitter = new byte[2];
            rng.GetBytes(jitter);
            retryAtMs = nowMs() + BusyRetryDelayMs + ((jitter[0] << 8) | jitter[1]) % (RetryJitterMs + 1);
            if (retryAtMs == 0)
                retryAtMs = 1;
            Message = "The server is busy: trying again in a moment...";
            Raise();
        }

        private void OnKey(byte[] frame)
        {
            int count = frame.Length >= 2 ? frame[1] : 0;
            if (frame[0] != SecureChannelProtocol.TypeKeyQuery || count < 1 || count > 4 || frame.Length != 2 + count * Curve25519.KeySize)
            {
                Fail("The server did not answer the key request properly.");
                return;
            }
            var offered = new List<byte[]>();
            for (int i = 0; i < count; i++)
            {
                var key = new byte[Curve25519.KeySize];
                Buffer.BlockCopy(frame, 2 + i * Curve25519.KeySize, key, 0, key.Length);
                offered.Add(key);
            }
            if (!trust.Choose(trustId, offered, out byte[] chosen, out bool changed, out bool learned))
            {
                Fail(changed
                    ? "The server's identity does NOT match the one this game knows for it (it changed, or this is not the real server). Do not log in. If the operator replaced the server key, update the game or clear the remembered key."
                    : "This server cannot be verified.");
                return;
            }
            if (learned)
                KeyLearned?.Invoke(Fingerprints.Of(chosen));
            SendHello(chosen);
        }

        private void OnReply(byte[] frame)
        {
            if (!initiator.TryFinish(frame, out SecureSession s))
            {
                Fail("The server could not prove its identity: this is not the server this game was set up for.");
                return;
            }
            session = s;
            initiator = null;
            SetPhase(ClientPhase.Secure);
        }

        private void Handle(byte[] plain)
        {
            var r = new FrameReader(plain);
            byte op = r.U8();
            switch (op)
            {
                case AccountOps.ServerInfo:
                    Info = AccountCodec.ReadServerInfo(r);
                    Info.ResumeSupported |= pendingResumeSupported;
                    infoAtMs = nowMs();
                    featuresReceived |= Info.ResumeSupported; // (a server info that carries the feature byte itself says it all)
                    if (Info.Version != AccountLimits.ProtocolVersion)
                    {
                        Fail("The server speaks another version of the account protocol.");
                        return;
                    }
                    Raise();
                    break;
                case AccountOps.LoginResult:
                {
                    LoginResultMessage m = AccountCodec.ReadLoginResult(r);
                    Busy = false;
                    Message = m.Message;
                    RetryAfterMs = m.RetryAfterMs;
                    Outcome = m.Outcome;
                    if (m.Ok)
                    {
                        AccountName = m.AccountName;
                        NeedsPassword = false;
                        SaveToken(m.ResumeToken); // BEFORE anything else happens: a lost token is a player who types the password again, a kept one is a rotation that worked
                        Phase = ClientPhase.LoggedIn;
                    }
                    else if (m.Outcome == LoginOutcome.NeedPassword)
                    {
                        // not an error: the server does not know this device (any more). Forget the token (it will never work again), show the login form, say nothing.
                        NeedsPassword = true;
                        Message = "";
                        ClearToken();
                    }
                    else if (m.Outcome == LoginOutcome.Wait && resumeInFlight && resumeWaits < MaxResumeWaits)
                    {
                        // the server could not look at the token yet (budget, busy, database): it says nothing about the token. The resume is NOT spent; it is tried again after the time named (and a little jitter).
                        resumeAttempts = Math.Max(0, resumeAttempts - 1);
                        resumeWaits++;
                        var jitter = new byte[2];
                        rng.GetBytes(jitter);
                        // the time the server named is when a caller MAY try again (TryAutoResume); the jitter only spreads the retries that the client makes BY ITSELF (Tick), so a hub restart's herd does not come back in one beat
                        resumeRetryAtMs = nowMs() + Math.Max(0, Math.Min(m.RetryAfterMs, 60_000));
                        if (resumeRetryAtMs == 0)
                            resumeRetryAtMs = 1;
                        resumeJitterMs = ((jitter[0] << 8) | jitter[1]) % (RetryJitterMs + 1);
                    }
                    resumeInFlight = false;
                    rememberRequested = false;
                    if (m.ResumeToken != null)
                        Array.Clear(m.ResumeToken, 0, m.ResumeToken.Length);
                    Raise();
                    break;
                }
                case AccountOps.Characters:
                {
                    CharactersMessage m = AccountCodec.ReadCharacters(r);
                    Busy = false;
                    Characters = m.Entries.ToArray();
                    Message = m.Message;
                    if (Phase == ClientPhase.Entering || Phase == ClientPhase.InWorld)
                        Phase = ClientPhase.LoggedIn; // the server only sends a list when this client is at the list (after leaving the world, or a failed enter)
                    Raise();
                    break;
                }
                case AccountOps.EnterResult:
                {
                    EnterResultMessage m = AccountCodec.ReadEnterResult(r);
                    Busy = false;
                    Message = m.Message;
                    Phase = m.Ok ? ClientPhase.InWorld : ClientPhase.LoggedIn;
                    Raise();
                    break;
                }
                case AccountOps.RedeemResult:
                {
                    SimpleResultMessage m = AccountCodec.ReadSimpleResult(r);
                    Busy = false;
                    Message = m.Message;
                    if (m.Ok)
                        Phase = ClientPhase.Entering;
                    Raise();
                    break;
                }
                case AccountOps.Redirect:
                {
                    RedirectMessage m = AccountCodec.ReadRedirect(r);
                    if (!RedirectPolicy.IsAllowed(m.Host, m.Port, currentHost))
                    {
                        Fail("The server asked this game to connect to an address it does not trust (" + m.Host + ":" + m.Port + "). Not following it.");
                        return;
                    }
                    Phase = ClientPhase.Redirecting;
                    Raise();
                    RedirectReceived?.Invoke(m);
                    break;
                }
                case AccountOps.PasswordChanged:
                {
                    SimpleResultMessage m = AccountCodec.ReadSimpleResult(r);
                    Busy = false;
                    Message = m.Message;
                    Raise();
                    PasswordChanged?.Invoke(m);
                    break;
                }
                case AccountOps.LoggedOutEverywhere:
                {
                    SimpleResultMessage m = AccountCodec.ReadSimpleResult(r);
                    Busy = false;
                    Message = m.Message;
                    if (m.Ok)
                        ClearToken(); // every token of the account is dead, ours included
                    Raise();
                    LoggedOutEverywhere?.Invoke(m);
                    break;
                }
                case AccountOps.Notice:
                    Message = r.String(AccountLimits.Message);
                    r.ExpectEnd();
                    Busy = false;
                    Raise();
                    break;
                case AccountOps.Kick:
                    FailureReason = r.String(AccountLimits.Message);
                    Message = FailureReason;
                    Busy = false;
                    SetPhase(ClientPhase.Closed);
                    break;
                case AccountOps.Pong:
                    if (AccountCodec.TryReadPong(r, out byte features))
                    {
                        // the server's feature announcement (a pong with the reserved nonce): resume tokens are on, the build is checked
                        bool resume = (features & AccountCodec.ServerFeatureResume) != 0;
                        if ((features & AccountCodec.ServerFeatureBuildCheck) != 0 && !BuildSent && ClientBuildGate.Clean(Build).Length > 0 && session != null && !session.IsClosed)
                        {
                            BuildSent = true; // BEFORE Raise: whatever the announcement lets the game do next (a resume) goes out behind the build
                            session.SealAndSend(AccountCodec.ClientBuild(Build), null, Send);
                        }
                        featuresReceived = true;
                        if (Info != null)
                            Info.ResumeSupported |= resume;
                        else
                            pendingResumeSupported |= resume;
                        Raise();
                    }
                    break;
                default:
                    Fail("The server sent an unknown message.");
                    break;
            }
        }

        // ================================================================== requests
        /// <summary>
        /// Sends a request when this client is in one of the <paramref name="allowed"/> phases and nothing else is pending. State is set BEFORE the frame leaves: in process
        /// the answer can arrive during the send, and must find the client already waiting for it.
        /// </summary>
        /// <param name="secret">The frame holds a password or a token: it is ZEROED once it has been sealed and sent (or refused).</param>
        private bool Request(byte[] plain, ClientPhase? thenPhase, params ClientPhase[] allowed) => Request(plain, false, thenPhase, allowed);

        private bool Request(byte[] plain, bool secret, ClientPhase? thenPhase, params ClientPhase[] allowed)
        {
            try
            {
                if (session == null || session.IsClosed || Busy)
                    return false;
                bool ok = false;
                foreach (ClientPhase p in allowed)
                    if (Phase == p)
                        ok = true;
                if (!ok)
                    return false;
                if (plain == null || plain.Length > AccountLimits.MaxRequestPlaintext)
                {
                    // a request the server would refuse (and strike) before reading it: it never leaves this machine (the channel itself could not seal much more than this either)
                    Message = "That request is too large to send.";
                    Raise();
                    return false;
                }
                Busy = true;
                Message = "";
                if (thenPhase.HasValue)
                    Phase = thenPhase.Value;
                Raise();
                session.SealAndSend(plain, null, Send);
                return true;
            }
            finally
            {
                if (secret && plain != null)
                    Array.Clear(plain, 0, plain.Length);
            }
        }

        // ------------------------------------------------------------------ frames that hold a secret: built here, in buffers this class owns and zeroes
        private static byte[] LengthPrefixed(byte[] utf8)
        {
            int n = utf8.Length;
            int prefix = n < 0x80 ? 1 : n < 0x4000 ? 2 : n < 0x200000 ? 3 : 4;
            var field = new byte[prefix + n];
            int pos = 0;
            int v = n;
            while (v >= 0x80)
            {
                field[pos++] = (byte)(v | 0x80);
                v >>= 7;
            }
            field[pos++] = (byte)v;
            Buffer.BlockCopy(utf8, 0, field, pos, n);
            return field;
        }

        private static byte[] TextField(string text, int maxChars)
        {
            text = text ?? "";
            if (text.Length > maxChars)
                throw new ProtocolException("Text longer than " + maxChars + " characters.");
            return LengthPrefixed(new UTF8Encoding(false, true).GetBytes(text));
        }

        private static byte[] SecretField(char[] secret, int maxChars)
        {
            secret = secret ?? new char[0];
            if (secret.Length > maxChars)
                throw new ProtocolException("Text longer than " + maxChars + " characters.");
            byte[] utf8 = new UTF8Encoding(false, true).GetBytes(secret);
            byte[] field = LengthPrefixed(utf8);
            Array.Clear(utf8, 0, utf8.Length);
            return field;
        }

        /// <summary>One buffer: the opcode and the fields (each field array is zeroed after it is copied).</summary>
        private static byte[] Frame(byte op, params byte[][] fields)
        {
            int length = 1;
            foreach (byte[] f in fields)
                length += f.Length;
            var frame = new byte[length];
            frame[0] = op;
            int pos = 1;
            foreach (byte[] f in fields)
            {
                Buffer.BlockCopy(f, 0, frame, pos, f.Length);
                pos += f.Length;
                Array.Clear(f, 0, f.Length);
            }
            return frame;
        }

        /// <summary>
        /// Logs in. <paramref name="password"/> is zeroed when the call returns and this client keeps no copy of it (the frame it is sealed in is zeroed too); a caller whose password lives in a string cannot wipe that string: prefer
        /// the overload that takes a <c>char[]</c>. <paramref name="remember"/>: ask the server for a resume token (only sent when the server advertised them; the token is saved through <see cref="TokenStore"/>).
        /// </summary>
        public bool Login(string account, char[] password, bool remember = false)
        {
            try
            {
                bool flag = remember && ResumeSupported;
                byte[] frame = flag
                    ? Frame(AccountOps.Login, TextField(account, AccountLimits.AccountText), SecretField(password, AccountLimits.PasswordText), new byte[] { 1 })
                    : Frame(AccountOps.Login, TextField(account, AccountLimits.AccountText), SecretField(password, AccountLimits.PasswordText));
                bool sent = Request(frame, true, null, ClientPhase.Secure);
                if (sent)
                {
                    rememberRequested = flag;
                    NeedsPassword = false;
                }
                return sent;
            }
            finally
            {
                if (password != null)
                    Array.Clear(password, 0, password.Length);
            }
        }

        /// <summary>See <see cref="Login(string, char[], bool)"/>. The client keeps no copy of <paramref name="password"/>; the caller's own string stays the caller's.</summary>
        public bool Login(string account, string password, bool remember = false) => Login(account, (password ?? "").ToCharArray(), remember);

        /// <param name="inviteCode">The invitation code the server asks for (<see cref="ServerInfoMessage.InviteRequired"/>); empty when it does not.</param>
        /// <param name="remember">Ask for a resume token with the new account (only sent when the server advertised them).</param>
        public bool Register(string account, char[] password, string inviteCode = "", bool remember = false)
        {
            try
            {
                bool flag = remember && ResumeSupported;
                byte[] frame;
                if (flag)
                    frame = Frame(AccountOps.Register, TextField(account, AccountLimits.AccountText), SecretField(password, AccountLimits.PasswordText), TextField(inviteCode, AccountLimits.InviteCodeText), new byte[] { 1 });
                else if (!string.IsNullOrEmpty(inviteCode))
                    frame = Frame(AccountOps.Register, TextField(account, AccountLimits.AccountText), SecretField(password, AccountLimits.PasswordText), TextField(inviteCode, AccountLimits.InviteCodeText));
                else
                    frame = Frame(AccountOps.Register, TextField(account, AccountLimits.AccountText), SecretField(password, AccountLimits.PasswordText));
                bool sent = Request(frame, true, null, ClientPhase.Secure);
                if (sent)
                {
                    rememberRequested = flag;
                    NeedsPassword = false;
                }
                return sent;
            }
            finally
            {
                if (password != null)
                    Array.Clear(password, 0, password.Length);
            }
        }

        public bool Register(string account, string password, string inviteCode = "", bool remember = false) => Register(account, (password ?? "").ToCharArray(), inviteCode, remember);

        /// <summary>
        /// Presents a resume token (the one the player's device holds). At most ONE resume per connection (<see cref="MaxResumesPerConnection"/>): a second call returns false. The answer is a login, or
        /// <see cref="NeedsPassword"/> (show the login form; the token is forgotten), or a wait. The array passed in is zeroed.
        /// </summary>
        public bool Resume(byte[] token)
        {
            try
            {
                if (token == null || token.Length != AccountLimits.ResumeTokenBytes || !ResumeSupported || resumeAttempts >= MaxResumesPerConnection || Phase != ClientPhase.Secure || Busy)
                    return false;
                if (resumeRetryAtMs != 0 && nowMs() < resumeRetryAtMs)
                    return false; // told to wait: not yet
                byte[] frame = AccountCodec.Resume(token);
                resumeAttempts++;
                resumeRetryAtMs = 0;
                resumeJitterMs = 0;
                resumeInFlight = true;
                bool sent = Request(frame, true, null, ClientPhase.Secure);
                if (!sent)
                    resumeInFlight = false;
                return sent;
            }
            finally
            {
                if (token != null)
                    Array.Clear(token, 0, token.Length);
            }
        }

        /// <summary>
        /// The automatic resume of a freshly connected client: when the server has resume tokens on and <see cref="TokenStore"/> holds one for THIS server's verified key, presents it (once per connection). False when there is nothing to try
        /// or it was tried already; the caller then shows the login form.
        /// </summary>
        public bool TryAutoResume()
        {
            if (TokenStore == null || !ResumeSupported || resumeAttempts >= MaxResumesPerConnection || Phase != ClientPhase.Secure || Busy)
                return false;
            if (resumeRetryAtMs != 0 && nowMs() < resumeRetryAtMs)
                return false; // told to wait: not yet
            byte[] token = null;
            try
            {
                token = TokenStore.Load(ServerFingerprint);
            }
            catch (Exception)
            {
                return false; // a store that fails is a player who types the password
            }
            return Resume(token);
        }

        private void SaveToken(byte[] token)
        {
            if (token == null || token.Length != AccountLimits.ResumeTokenBytes || TokenStore == null)
                return;
            try
            {
                TokenStore.Save(ServerFingerprint, token);
            }
            catch (Exception)
            {
                // the player simply logs in with the password next time
            }
        }

        private void ClearToken()
        {
            if (TokenStore == null)
                return;
            try
            {
                TokenStore.Clear(ServerFingerprint);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>The owner, logged in, sends the CURRENT password to end every session and resume token of the account (<see cref="LoggedOutEverywhere"/> reports it). The password is zeroed.</summary>
        public bool LogOutEverywhere(char[] password)
        {
            try
            {
                if (!ResumeSupported)
                    return false;
                return Request(Frame(AccountOps.LogOutEverywhere, SecretField(password, AccountLimits.PasswordText)), true, null, ClientPhase.LoggedIn, ClientPhase.InWorld);
            }
            finally
            {
                if (password != null)
                    Array.Clear(password, 0, password.Length);
            }
        }

        public bool LogOutEverywhere(string password) => LogOutEverywhere((password ?? "").ToCharArray());

        public bool DevLogin() => Request(AccountCodec.DevLogin(), null, ClientPhase.Secure);

        public bool RefreshCharacters() => Request(AccountCodec.ListCharacters(), null, ClientPhase.LoggedIn);

        public bool CreateCharacter(string name, string profile) => Request(AccountCodec.CreateCharacter(name ?? "", profile ?? ""), null, ClientPhase.LoggedIn);

        public bool DeleteCharacter(string id) => Request(AccountCodec.DeleteCharacter(id ?? ""), null, ClientPhase.LoggedIn);

        public bool EnterWorld(string id) => Request(AccountCodec.EnterWorld(id ?? ""), ClientPhase.Entering, ClientPhase.LoggedIn);

        public bool Redeem(string transferId, byte[] secret) => Request(AccountCodec.Redeem(transferId ?? "", secret), null, ClientPhase.Secure);

        public bool ChangePassword(string oldPassword, string newPassword)
        {
            bool sent = Request(AccountCodec.ChangePassword(oldPassword ?? "", newPassword ?? ""), true, null, ClientPhase.LoggedIn, ClientPhase.InWorld);
            if (sent)
                ClearToken(); // a password change ends every resume token of the account (this device's too): do not keep presenting a dead one
            return sent;
        }

        /// <summary>Back to the list (the server stores the player and removes it). Not a <see cref="Busy"/> request: the answer is the new list.</summary>
        public bool LeaveWorld()
        {
            if (session == null || session.IsClosed || Phase != ClientPhase.InWorld)
                return false;
            session.SealAndSend(AccountCodec.LeaveWorld(), null, Send);
            return true;
        }

        public void Ping(uint nonce)
        {
            if (session != null && !session.IsClosed && Phase >= ClientPhase.Secure && Phase <= ClientPhase.InWorld)
                session.SealAndSend(AccountCodec.Ping(nonce), null, Send);
        }

        /// <summary>Ends the session. <paramref name="forgetDevice"/> (the default): this device's resume token is revoked on the server (it is sent with the logout) and forgotten here, so the next start asks for the password; false keeps it (the player only switched away).</summary>
        public void Logout(bool forgetDevice = true)
        {
            byte[] token = null;
            if (forgetDevice && TokenStore != null && ResumeSupported)
            {
                try
                {
                    token = TokenStore.Load(ServerFingerprint);
                }
                catch (Exception)
                {
                }
            }
            if (session != null && !session.IsClosed && Phase >= ClientPhase.Secure && Phase <= ClientPhase.InWorld)
            {
                byte[] frame = AccountCodec.Logout(token != null && token.Length == AccountLimits.ResumeTokenBytes ? token : null);
                session.SealAndSend(frame, null, Send);
                Array.Clear(frame, 0, frame.Length);
            }
            if (token != null)
                Array.Clear(token, 0, token.Length);
            if (forgetDevice)
                ClearToken();
            SetPhase(ClientPhase.Closed);
        }

        public void Fail(string reason)
        {
            if (Phase == ClientPhase.Failed)
                return;
            FailureReason = reason;
            Message = reason;
            Busy = false;
            session?.Close();
            SetPhase(ClientPhase.Failed);
        }
    }

    /// <summary>
    /// Where a client may be redirected. A redirect names an address, and the client will connect to it and present a one-time secret there: so the client decides, not the
    /// server (a compromised game server could otherwise send players to a hostile host, or use them to scan or flood addresses). Only the host the client is already
    /// connected to, listed hosts and listed domain suffixes are allowed; loopback and private addresses only when the game is set up for a LAN or development.
    /// </summary>
    public sealed class RedirectPolicy
    {
        public readonly List<string> AllowedHosts = new List<string>();
        /// <summary>Domain suffixes such as ".example.com" (the host must end with it).</summary>
        public readonly List<string> AllowedHostSuffixes = new List<string>();
        public bool AllowSameHost = true;
        public bool AllowPrivateAddresses;
        public int MinPort = 1024;
        public int MaxPort = 65535;

        public bool IsAllowed(string host, int port, string currentHost)
        {
            if (string.IsNullOrEmpty(host) || host.Length > AccountLimits.HostText || port < MinPort || port > MaxPort)
                return false;
            foreach (char c in host)
                if (!(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == ':' || c == '[' || c == ']'))
                    return false;
            bool isIp = System.Net.IPAddress.TryParse(host.Trim('[', ']'), out System.Net.IPAddress ip);
            if (isIp && IsPrivate(ip) && !AllowPrivateAddresses)
                return false;
            string h = host.ToLowerInvariant();
            if (AllowSameHost && !string.IsNullOrEmpty(currentHost) && string.Equals(h, currentHost.ToLowerInvariant(), StringComparison.Ordinal))
                return true;
            foreach (string allowed in AllowedHosts)
                if (string.Equals(h, (allowed ?? "").ToLowerInvariant(), StringComparison.Ordinal))
                    return true;
            if (!isIp)
                foreach (string suffix in AllowedHostSuffixes)
                {
                    string sfx = (suffix ?? "").ToLowerInvariant();
                    if (sfx.Length > 1 && sfx[0] == '.' && h.EndsWith(sfx, StringComparison.Ordinal))
                        return true;
                }
            // private addresses may be used when allowed, even when not listed (a LAN game)
            return isIp && IsPrivate(ip) && AllowPrivateAddresses;
        }

        private static bool IsPrivate(System.Net.IPAddress ip)
        {
            if (System.Net.IPAddress.IsLoopback(ip))
                return true;
            byte[] b = ip.GetAddressBytes();
            if (b.Length == 4)
                return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || b[0] == 0;
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal)
                return true;
            return b.Length == 16 && (b[0] & 0xfe) == 0xfc; // unique local fc00::/7
        }
    }
}
