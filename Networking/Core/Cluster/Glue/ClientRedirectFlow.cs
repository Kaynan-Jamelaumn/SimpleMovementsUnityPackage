#if SM_CLUSTER
using System;
using GameNet.Accounts;

namespace GameNet.Cluster
{
    public enum ClientLinkState
    {
        Disconnected = 0,
        Connecting,
        Connected,
    }

    public enum TravelStage
    {
        /// <summary>No travel in progress.</summary>
        Idle = 0,
        Redirecting,
        Connecting,
        SecureChannel,
        Redeeming,
        Entering,
        InWorld,
        Failed,
    }

    /// <summary>
    /// The client's network connection as the redirect flow drives it (Unity: an endpoint over NetBootstrap/Fish-Net). <see cref="StateChanged"/> may be raised from inside the call that caused it or later; the flow handles both.
    /// <para>Threading: main thread only.</para>
    /// </summary>
    public interface IClientEndpoint
    {
        /// <summary>The address the client is connected (or was connected) to.</summary>
        string Host { get; }
        int Port { get; }
        ClientLinkState State { get; }
        void Disconnect();
        /// <summary>Drop everything of the old world (scenes, the mirror director, client players): a clean slate before the next connection.</summary>
        void ResetWorld();
        void Connect(string host, int port);
        event Action<ClientLinkState> StateChanged;
    }

    /// <summary>
    /// What the player sees while travelling. Every string is fixed text or a sanitised, capped server message; none ever contains the redirect secret.
    /// <para>Threading: main thread only.</para>
    /// </summary>
    public interface IClientTravelUi
    {
        void Show(string text, TravelStage stage);
        /// <summary>A failure with a way back: <paramref name="onReturn"/> reconnects to the ORIGIN endpoint (the front door the client came in by).</summary>
        void ShowFailure(string reason, Action onReturn);
        void Hide();
    }

    /// <summary>The secure account channel of the new connection (Unity: a thin wrapper over <c>AccountClient</c>).
    /// <para>Threading: main thread only.</para></summary>
    public interface IRedeemChannel
    {
        ClientPhase Phase { get; }
        /// <summary>The last thing the server said to show the player.</summary>
        string Message { get; }
        /// <summary>A request is out and its answer has not come (the channel is not free).</summary>
        bool Busy { get; }
        /// <summary>Sends the redeem request. False when the channel cannot take it now (not Secure yet, busy).</summary>
        bool Redeem(string transferId, byte[] secret);
        event Action Changed;
    }

    /// <summary>
    /// The client's time limits. The total budget is the redirect TTL plus the time a client needs to reconnect (<see cref="ClusterTiming.RedirectBudgetMs"/>): after that the ticket would be dead anyway.
    /// <para>Threading: plain data, set before use.</para>
    /// </summary>
    public sealed class ClientRedirectOptions
    {
        /// <summary>From the redirect until the new channel is Secure (disconnect, reset, connect, handshake).</summary>
        public long ConnectTimeoutMs = 25_000;
        /// <summary>From the redeem request until the hub's answer.</summary>
        public long RedeemTimeoutMs = 10_000;
        /// <summary>From the accepted redeem until the world (scene load, a dungeon's generation).</summary>
        public long EnterTimeoutMs = 60_000;
        /// <summary>From the redirect until the redeem was ACCEPTED (the ticket's life plus the reconnect).</summary>
        public long TotalBudgetMs = 50_000;
        /// <summary>The client's own check of where it may be sent (defense in depth: <c>AccountClient</c> applies it too). Null = no second check.</summary>
        public RedirectPolicy Policy;

        /// <summary>The times from the cluster budget and (recommended) the policy of where this client may be sent: with it the flow's own check is ON, not only <c>AccountClient</c>'s.</summary>
        public static ClientRedirectOptions FromTiming(ClusterTiming t, RedirectPolicy policy = null)
        {
            if (t == null)
                throw new ArgumentNullException(nameof(t));
            long total = t.RedirectBudgetMs;
            return new ClientRedirectOptions { TotalBudgetMs = total, ConnectTimeoutMs = Math.Max(1, total / 2 + t.RedirectTtlMs / 2), RedeemTimeoutMs = Math.Max(1, t.RedirectTtlMs / 2), Policy = policy };
        }

        public bool Validate(out string why)
        {
            why = "";
            if (ConnectTimeoutMs < 1 || RedeemTimeoutMs < 1 || EnterTimeoutMs < 1 || TotalBudgetMs < 1)
                why = "a client travel time is out of range";
            else if (ConnectTimeoutMs > TotalBudgetMs)
                why = "the connect time exceeds the total budget";
            return why.Length == 0;
        }
    }

    /// <summary>
    /// The CLIENT side of a redirect: Redirect received, require a PINNED hub key (a trust-on-first-use key is per address and cannot follow a redirect), keep {host, port, transferId, secret}, disconnect, reset the world, connect, wait for the secure channel,
    /// present the secret (<c>Redeem</c>) and wait for the world. Any failure ends in <c>ShowFailure</c> with a way back to the ORIGIN endpoint. The secret lives in one array that is cleared the moment it was presented (or the travel failed or was abandoned) and never
    /// reaches a UI string, a log line, an exception or <see cref="ToString"/>. After a redeem, <c>EnterResult(false)</c> (the channel falls back to the character list) is a failure, never a list screen.
    /// <para>Threading: main thread only; driven by the endpoint's and the channel's events and by <see cref="Tick"/>. All times come from the injected monotonic clock.</para>
    /// </summary>
    public sealed class ClientRedirectFlow
    {
        private enum Step
        {
            None,
            AwaitDisconnect,
            Resetting,
            AwaitConnect,
            AwaitSecure,
            AwaitRedeem,
            AwaitEnter,
            Done,
            Failed,
        }

        private readonly IClientEndpoint ep;
        private readonly IClientTravelUi ui;
        private readonly Func<long> monoMs;
        private readonly ClientRedirectOptions o;

        private Step step = Step.None;
        private TravelStage stage = TravelStage.Idle;
        private string host = "";
        private int port;
        private string transferId = "";
        private byte[] secret;
        private string originHost = "";
        private int originPort;
        private bool originSet;
        private IRedeemChannel channel;
        private bool sawConnecting;
        private bool redeemSent;
        private long startedMs, redeemSentMs, enterStartedMs;
        private string serverText = "";
        private string failureReason = "";

        /// <summary>Test seam (see <see cref="GlueMutations"/>).</summary>
        internal GlueMutations Mutations { get; set; }

        /// <summary>Optional trace sink: fixed phrases only (never the secret, never a server text that is not sanitised).</summary>
        public Action<string> Log;

        public ClientRedirectFlow(IClientEndpoint ep, IClientTravelUi ui, Func<long> monoMs, ClientRedirectOptions options = null)
        {
            this.ep = ep ?? throw new ArgumentNullException(nameof(ep));
            this.ui = ui ?? throw new ArgumentNullException(nameof(ui));
            this.monoMs = monoMs ?? throw new ArgumentNullException(nameof(monoMs));
            o = options ?? new ClientRedirectOptions();
            if (!o.Validate(out string why))
                throw new ArgumentException(why, nameof(options));
            ep.StateChanged += OnEndpointState;
        }

        /// <summary>Stops listening to the endpoint (when the flow is thrown away).</summary>
        public void Detach() => ep.StateChanged -= OnEndpointState;

        public TravelStage Stage => stage;
        public bool IsActive => step != Step.None && step != Step.Done && step != Step.Failed;
        public bool IsFailed => step == Step.Failed;
        public string FailureReason => failureReason;
        /// <summary>True while the secret is held (from the redirect until it was presented or the travel ended).</summary>
        public bool HasSecret => secret != null;
        public string OriginHost => originHost;
        public int OriginPort => originPort;

        /// <summary>The network library's "disconnected" event is EXPECTED now (the hook in the connection-state handler must not send the player to the menu): from the redirect until the new connection is up, and while a failure waits for the player's choice.</summary>
        public bool ExpectsDisconnect => step == Step.AwaitDisconnect || step == Step.Resetting || step == Step.AwaitConnect || step == Step.Failed;

        /// <summary>The flow must survive the reload of the first scene (keep the object in a static).</summary>
        public bool ResumeAfterReload => IsActive;

        private void Note(string text)
        {
            try { Log?.Invoke(text); }
            catch (Exception) { }
        }

        private void ZeroSecret()
        {
            if ((Mutations & GlueMutations.ClientSecretKept) != 0)
                return; // the defect: the secret stays in memory after it was used
            if (secret != null)
            {
                Array.Clear(secret, 0, secret.Length);
                secret = null;
            }
        }

        private static string Sanitize(string text, string fallback)
        {
            if (string.IsNullOrEmpty(text) || !GameNet.Security.Validate.Text(text, 1, AccountLimits.Message))
                return fallback;
            return text;
        }

        // ================================================================== the redirect
        /// <summary>
        /// The server sent this client elsewhere. True when the flow took the redirect over (also when it refused it: the player was told); false only for a null message. The message's secret array is cleared once it was copied.
        /// A redirect while another travel is in progress is ignored (and its secret cleared).
        /// </summary>
        public bool OnRedirect(RedirectMessage m, bool pinnedKeyPresent)
        {
            if (m == null)
                return false;
            if (IsActive || step == Step.Failed)
            {
                ClearMessage(m);
                Note("a redirect while travelling was ignored");
                return true;
            }
            step = Step.None;
            if (!originSet)
            {
                // the front door this client came in by: where "Return" goes (remembered before the first hop, even for a redirect that is refused)
                originHost = ep.Host ?? "";
                originPort = ep.Port;
                originSet = true;
            }
            string refusal = null;
            if (!pinnedKeyPresent)
                refusal = "This server cannot send you to another one: no key is pinned for it, and trust on first use cannot follow a redirect.";
            else if (string.IsNullOrEmpty(m.Host) || m.Port < 1 || string.IsNullOrEmpty(m.TransferId) || m.Secret == null || m.Secret.Length != AccountLimits.SecretBytes)
                refusal = "The server sent a redirect this game cannot follow.";
            else if (o.Policy != null && !o.Policy.IsAllowed(m.Host, m.Port, ep.Host ?? ""))
                refusal = "The server asked this game to connect to an address it does not trust. Not following it.";
            if (refusal != null)
            {
                ClearMessage(m);
                Fail(refusal);
                return true;
            }

            host = m.Host;
            port = m.Port;
            transferId = m.TransferId;
            secret = (byte[])m.Secret.Clone();
            ClearMessage(m);
            serverText = Sanitize(m.Message, "");
            failureReason = "";
            redeemSent = false;
            sawConnecting = false;
            channel = null;
            startedMs = monoMs();
            step = Step.AwaitDisconnect;
            Show(TravelStage.Redirecting, serverText.Length > 0 ? "Travelling: " + serverText : "Travelling...");
            Note("redirect received");
            try { ep.Disconnect(); }
            catch (Exception e)
            {
                Note("endpoint disconnect threw " + e.GetType().Name);
                Fail("The connection could not be changed over to the next server.");   // zeroes the secret
                return true;
            }
            if (step == Step.AwaitDisconnect && ep.State == ClientLinkState.Disconnected)
                OnEndpointState(ClientLinkState.Disconnected); // nothing was connected, or the endpoint answered without an event
            return true;
        }

        private void ClearMessage(RedirectMessage m)
        {
            if (m.Secret != null)
                Array.Clear(m.Secret, 0, m.Secret.Length);
        }

        private void Show(TravelStage s, string text)
        {
            stage = s;
            try { ui.Show(text, s); }
            catch (Exception e) { Note("ui threw " + e.GetType().Name); }
        }

        // ================================================================== the endpoint
        private void OnEndpointState(ClientLinkState st)
        {
            switch (step)
            {
                case Step.AwaitDisconnect:
                    if (st != ClientLinkState.Disconnected)
                        return;
                    step = Step.Resetting;
                    try { ep.ResetWorld(); }
                    catch (Exception e)
                    {
                        Note("endpoint reset threw " + e.GetType().Name);
                        Fail("The game could not be prepared for the next server.");
                        return;
                    }
                    step = Step.AwaitConnect;
                    sawConnecting = false;
                    Show(TravelStage.Connecting, "Connecting to the next server...");
                    try { ep.Connect(host, port); }
                    catch (Exception e)
                    {
                        Note("endpoint connect threw " + e.GetType().Name);
                        Fail("Could not connect to the next server.");
                        return;
                    }
                    if (step == Step.AwaitConnect && ep.State == ClientLinkState.Connected)
                        OnEndpointState(ClientLinkState.Connected);
                    return;
                case Step.AwaitConnect:
                    if (st == ClientLinkState.Connecting)
                        sawConnecting = true;
                    else if (st == ClientLinkState.Connected)
                    {
                        sawConnecting = true;
                        step = Step.AwaitSecure;
                        Show(TravelStage.SecureChannel, "Securing the connection...");
                        Evaluate();
                    }
                    else if (sawConnecting)
                        Fail("Could not connect to the next server.");
                    return;
                case Step.AwaitSecure:
                case Step.AwaitRedeem:
                case Step.AwaitEnter:
                    if (st == ClientLinkState.Disconnected)
                        Fail("The connection to the next server was lost.");
                    return;
            }
        }

        // ================================================================== the channel
        /// <summary>The new connection's account channel exists (the glue made it after the connection came up). The flow watches it from now on.</summary>
        public void OnChannelReady(IRedeemChannel ch)
        {
            if (ch == null)
                return;
            if (channel != null)
                channel.Changed -= OnChannelChanged;
            channel = ch;
            ch.Changed += OnChannelChanged;
            Evaluate();
        }

        private void OnChannelChanged() => Evaluate();

        /// <summary>The glue forwards a phase change of the channel (an alternative to the channel's own event).</summary>
        public void OnPhase(ClientPhase p)
        {
            Evaluate(p);
        }

        private void Evaluate()
        {
            if (channel == null)
                return;
            Evaluate(channel.Phase);
        }

        private void Evaluate(ClientPhase phase)
        {
            if (channel == null)
                return;
            bool busy = channel.Busy;
            string message = channel.Message ?? "";
            switch (step)
            {
                case Step.AwaitSecure:
                    if (phase == ClientPhase.Secure)
                    {
                        if (!busy)
                            SendRedeem();
                    }
                    else if (phase == ClientPhase.Failed || phase == ClientPhase.Closed)
                        Fail(Sanitize(message, "The secure connection to the next server could not be set up."));
                    return;
                case Step.AwaitRedeem:
                    if (phase == ClientPhase.Entering)
                    {
                        step = Step.AwaitEnter;
                        enterStartedMs = monoMs();
                        Show(TravelStage.Entering, "Entering the world...");
                    }
                    else if (phase == ClientPhase.InWorld)
                        Complete();
                    else if (phase == ClientPhase.Secure && !busy && redeemSent)
                        Fail(Sanitize(message, "The next server did not accept the journey."));
                    else if (phase == ClientPhase.LoggedIn)
                        Fail(Sanitize(message, "The next server could not take your character."));
                    else if (phase == ClientPhase.Failed || phase == ClientPhase.Closed)
                        Fail(Sanitize(message, "The connection to the next server failed."));
                    return;
                case Step.AwaitEnter:
                    if (phase == ClientPhase.InWorld)
                        Complete();
                    else if (phase == ClientPhase.LoggedIn)
                        Fail(Sanitize(message, "The next server could not take your character.")); // EnterResult(false): not a list screen
                    else if (phase == ClientPhase.Failed || phase == ClientPhase.Closed)
                        Fail(Sanitize(message, "The connection to the next server failed."));
                    return;
            }
        }

        private void SendRedeem()
        {
            if (secret == null)
            {
                Fail("The journey cannot continue.");
                return;
            }
            step = Step.AwaitRedeem;
            redeemSent = true;
            redeemSentMs = monoMs();
            Show(TravelStage.Redeeming, "Entering...");
            bool sent;
            try { sent = channel.Redeem(transferId, secret); }
            catch (Exception e)
            {
                Note("redeem threw " + e.GetType().Name);
                sent = false;
            }
            if (!sent)
            {
                // the channel could not take it now: wait for the next change (the secret is kept for that)
                if (step == Step.AwaitRedeem)
                {
                    step = Step.AwaitSecure;
                    redeemSent = false;
                }
                return;
            }
            ZeroSecret(); // presented: it must not stay in memory (the redeem request carries its own copy)
            if (step == Step.AwaitRedeem)
                Evaluate();
        }

        private void Complete()
        {
            if (step == Step.Done)
                return;
            ZeroSecret();
            step = Step.Done;
            Show(TravelStage.InWorld, "");
            try { ui.Hide(); }
            catch (Exception) { }
            Note("arrived");
        }

        // ================================================================== failure and the way back
        private void Fail(string reason)
        {
            if (step == Step.Done || step == Step.Failed)
                return;
            ZeroSecret();
            if (channel != null)
            {
                channel.Changed -= OnChannelChanged;
                channel = null;
            }
            step = Step.Failed;
            stage = TravelStage.Failed;
            failureReason = reason ?? "";
            Note("travel failed");
            try { ui.ShowFailure(failureReason, ReturnToOrigin); }
            catch (Exception e) { Note("ui threw " + e.GetType().Name); }
        }

        /// <summary>The way back (what the failure screen's button calls): disconnect, reset the world and connect to the ORIGIN endpoint (the front door); the player logs in again there. Safe to call twice.</summary>
        public void ReturnToOrigin()
        {
            ZeroSecret();
            if (channel != null)
            {
                channel.Changed -= OnChannelChanged;
                channel = null;
            }
            step = Step.None;
            stage = TravelStage.Idle;
            failureReason = "";
            try
            {
                if (ep.State != ClientLinkState.Disconnected)
                    ep.Disconnect();
                ep.ResetWorld();
                if (originSet && originHost.Length > 0 && originPort > 0)
                    ep.Connect(originHost, originPort);
                ui.Hide();
            }
            catch (Exception e)
            {
                Note("return threw " + e.GetType().Name);
            }
        }

        /// <summary>Abandon the travel without a message (the application is quitting or the player went to the menu).</summary>
        public void Cancel()
        {
            ZeroSecret();
            if (channel != null)
            {
                channel.Changed -= OnChannelChanged;
                channel = null;
            }
            step = Step.None;
            stage = TravelStage.Idle;
        }

        // ================================================================== time
        /// <summary>Checks the time limits (call it every frame or about once a second).</summary>
        public void Tick()
        {
            if (!IsActive)
                return;
            long now = monoMs();
            switch (step)
            {
                case Step.AwaitDisconnect:
                case Step.Resetting:
                case Step.AwaitConnect:
                case Step.AwaitSecure:
                    if (now - startedMs >= o.ConnectTimeoutMs)
                        Fail("The next server did not answer in time.");
                    else if (now - startedMs >= o.TotalBudgetMs)
                        Fail("The journey took too long.");
                    break;
                case Step.AwaitRedeem:
                    if (now - redeemSentMs >= o.RedeemTimeoutMs)
                        Fail("The next server did not accept the journey in time.");
                    else if (now - startedMs >= o.TotalBudgetMs)
                        Fail("The journey took too long.");
                    break;
                case Step.AwaitEnter:
                    if (now - enterStartedMs >= o.EnterTimeoutMs)
                        Fail("The next server took too long to let you in.");
                    break;
            }
        }

        public override string ToString() => "ClientRedirectFlow(" + step + ")";
    }
}
#endif
