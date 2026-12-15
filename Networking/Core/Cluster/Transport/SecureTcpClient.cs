#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>The node's callbacks for an established link, called on the link's reader thread.</summary>
    public interface IClientLinkListener
    {
        void OnMessage(ILink link, byte[] message);

        /// <summary>The link ended (exactly once). The node then reconnects with its <see cref="ReconnectPolicy"/>, or exits when the reason is terminal for it.</summary>
        void OnClosed(ILink link, LinkCloseReason reason);
    }

    public enum ConnectOutcome
    {
        Connected = 0,
        /// <summary>No pinned hub key was given: a node never trusts a key on first use.</summary>
        NoPinnedKey,
        /// <summary>The address could not be resolved, nothing listens there, or the connection dropped before the hub answered.</summary>
        NetworkError,
        ConnectTimeout,
        HandshakeTimeout,
        /// <summary>The peer is not the hub the node pins: it does not hold a pinned key, or its reply did not verify. Distinct from every network error and TERMINAL for the attempt: the node never falls back to another key.</summary>
        PinMismatch,
        /// <summary>The hub answered that it speaks another version of the secure channel.</summary>
        ChannelVersionMismatch,
        /// <summary>The hub (or something that answers for it) sent bytes that are not a valid answer.</summary>
        HubProtocolError,
        RejectedVersion,
        RejectedAuth,
        RejectedBusy,
        /// <summary>The node's generation is stale. TERMINAL for the process: freeze, kick, exit.</summary>
        RejectedFenced,
        RejectedMaintenance,
        /// <summary>The hub answered with a Shutdown (see <see cref="ConnectResult.ShutdownReason"/>).</summary>
        HubShutdown,
        Cancelled,
        /// <summary>The Welcome announces a role ACL version other than this node's (<see cref="LinkAcl.Version"/>): the hub and the node were built from different tables. Terminal: retrying cannot help.</summary>
        AclMismatch,
    }

    /// <summary>The result of one <see cref="SecureTcpClient.Connect"/>.</summary>
    public sealed class ConnectResult
    {
        public ConnectOutcome Outcome { get; internal set; }
        /// <summary>The established link (only when <see cref="Connected"/>).</summary>
        public ClientLink Link { get; internal set; }
        public Welcome Welcome { get; internal set; }
        public HandshakeShutdownReason ShutdownReason { get; internal set; }
        /// <summary>A short fixed phrase for logs; never a secret.</summary>
        public string Detail { get; internal set; } = "";
        public long ElapsedMs { get; internal set; }

        public bool Connected => Outcome == ConnectOutcome.Connected;

        /// <summary>
        /// Retrying with the same configuration cannot succeed and the node must stop (or restart under its supervisor): a hub that is not the pinned one, a missing pin, a fenced generation (also as a Shutdown{Fenced}).
        /// Everything else is retried with the backoff.
        /// </summary>
        public bool Terminal =>
            Outcome == ConnectOutcome.PinMismatch || Outcome == ConnectOutcome.NoPinnedKey || Outcome == ConnectOutcome.RejectedFenced || Outcome == ConnectOutcome.AclMismatch
            || (Outcome == ConnectOutcome.HubShutdown && ShutdownReason == HandshakeShutdownReason.Fenced);

        /// <summary>The hub refused the node itself (as opposed to a network problem): worth a louder alarm than a retry.</summary>
        public bool RefusedByHub => Outcome >= ConnectOutcome.RejectedVersion && Outcome <= ConnectOutcome.HubShutdown;
    }

    /// <summary>
    /// Full-jitter exponential backoff: after the n-th consecutive failure wait a random time between 0 and <c>min(cap, base x 2^n)</c> (a fleet of nodes that lost the hub together does not come back together). The random source is
    /// injected, so a test replays the exact delays. A link that lasted at least <c>stableMs</c> counts as healthy and the next failure starts again at the base; a link that flaps open-and-shut does NOT reset it.
    /// </summary>
    public sealed class ReconnectPolicy
    {
        private readonly int baseMs;
        private int capMs;
        private readonly int stableMs;
        private readonly IRandomSource rng;
        private readonly Func<long> nowMs;
        private int attempt;
        private long connectedAt = -1;

        public ReconnectPolicy(int baseMs, int capMs, IRandomSource rng = null, int stableMs = 30_000, Func<long> nowMs = null)
        {
            if (baseMs < 1 || capMs < baseMs || stableMs < 0)
                throw new ArgumentOutOfRangeException(nameof(baseMs), "A reconnect policy needs 1 <= base <= cap.");
            this.baseMs = baseMs;
            this.capMs = capMs;
            this.stableMs = stableMs;
            this.rng = rng ?? SystemRandom.Instance;
            this.nowMs = nowMs ?? MonotonicClock.Source;
        }

        /// <summary>Consecutive failures so far.</summary>
        public int Attempt => attempt;

        /// <summary>The current cap of the delay.</summary>
        public int CapMs => capMs;

        /// <summary>Lowers the cap (never below the base, never raises it).</summary>
        public void LimitCap(int newCapMs) => capMs = Math.Max(baseMs, Math.Min(capMs, newCapMs));

        /// <summary>
        /// Limits the cap to what the lease the hub ANNOUNCED allows (<see cref="ClusterTiming.ReconnectCapFor"/>): a hub restart is only invisible when reconnect cap + hub start + authentication fit the announced lease, and the hub
        /// cannot tell the node its own start time, so the node assumes the default. Call it with every Welcome.
        /// </summary>
        public void ApplyWelcome(Welcome welcome)
        {
            if (welcome == null)
                return;
            ClusterTiming t = ClusterTiming.ForNode((int)Math.Min(int.MaxValue, welcome.TLeaseMs), (int)Math.Min(int.MaxValue, welcome.TRenewMs), (int)Math.Min(int.MaxValue, welcome.THbMs), (int)Math.Min(int.MaxValue, welcome.TRpcMs));
            LimitCap(ClusterTiming.ReconnectCapFor(t, capMs));
        }

        /// <summary>The upper bound of the NEXT delay.</summary>
        public int CurrentCeilingMs
        {
            get
            {
                long ceiling = baseMs;
                for (int i = 0; i < attempt && ceiling < capMs; i++)
                    ceiling *= 2;
                return (int)Math.Min(ceiling, capMs);
            }
        }

        /// <summary>The delay before the next attempt, uniformly random in [0, ceiling]; counts the failure.</summary>
        public int NextDelayMs()
        {
            int ceiling = CurrentCeilingMs;
            if (attempt < 62)
                attempt++;
            var b = new byte[8];
            rng.GetBytes(b);
            ulong bits = 0;
            for (int i = 0; i < 8; i++)
                bits = (bits << 8) | b[i];
            double u = (bits >> 11) / 9007199254740992.0; // 53 random bits in [0, 1)
            return (int)Math.Min(ceiling, Math.Floor(u * ((double)ceiling + 1.0)));
        }

        /// <summary>A link was established.</summary>
        public void NoteConnected() => connectedAt = nowMs();

        /// <summary>The link ended: when it had been up long enough the backoff starts over.</summary>
        public void NoteLinkEnded()
        {
            if (connectedAt >= 0 && nowMs() - connectedAt >= stableMs)
                attempt = 0;
            connectedAt = -1;
        }

        public void Reset()
        {
            attempt = 0;
            connectedAt = -1;
        }
    }

    /// <summary>An established link of a node (the node's end of what the hub sees as a <see cref="ServerLink"/>).</summary>
    public sealed class ClientLink : ILink
    {
        private readonly LinkCore core;
        private readonly IClientLinkListener listener;
        private readonly Thread reader;
        private readonly FrameAssembler assembler;
        private readonly ManualResetEventSlim finished = new ManualResetEventSlim(false);
        private readonly Action<LinkCloseReason> onEnded;

        internal ClientLink(LinkCore core, FrameAssembler assembler, Welcome welcome, string nodeId, IClientLinkListener listener, Action<LinkCloseReason> onEnded)
        {
            this.core = core;
            this.assembler = assembler;
            this.listener = listener;
            this.onEnded = onEnded;
            Welcome = welcome;
            NodeId = nodeId;
            reader = new Thread(ReaderMain, 1024 * 1024) { IsBackground = true, Name = "SM-Node-Link-" + welcome.NodeSessionId.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        }

        public Welcome Welcome { get; }

        public ulong LinkId => Welcome.NodeSessionId;

        public string NodeId { get; }

        public bool IsOpen => !core.IsClosing;

        public long QueuedBytes => core.Sender.QueuedBytes;

        public int QueuedMessages => core.Sender.QueuedMessages;

        public LinkCloseReason CloseReason => core.Reason;

        public EnqueueResult Send(byte[] message, LinkPriority priority) => core.Send(message, priority);

        public void Close(LinkCloseReason reason) => core.TryClose(reason);

        public void CloseAfterFlush(LinkCloseReason reason, int flushMs) => core.CloseAfterFlush(reason, flushMs);

        /// <summary>Waits until the link has finished (both threads gone, the listener told).</summary>
        public bool WaitClosed(int ms) => finished.Wait(ms);

        internal void Start()
        {
            core.StartWriter("SM-Node-Write-" + LinkId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            reader.Start();
        }

        private void ReaderMain()
        {
            try
            {
                core.RunReader(assembler, message => listener.OnMessage(this, message), null, null);
            }
            catch (Exception)
            {
                core.TryClose(LinkCloseReason.ReadFailed);
            }
            finally
            {
                try
                {
                    core.Teardown(5000);
                }
                catch (Exception)
                {
                }
                LinkCloseReason reason = core.Reason;
                try
                {
                    onEnded?.Invoke(reason);
                    listener.OnClosed(this, reason);
                }
                catch (Exception)
                {
                    // the node's callback must not take the thread down
                }
                finished.Set();
            }
        }
    }

    /// <summary>
    /// The node's side of the secure link: connect (with a timeout), pin the hub's identity key, do the secure handshake, send the NodeHello, read Welcome, Reject or Shutdown. A call to <see cref="Connect"/> never blocks its caller beyond
    /// <c>ConnectTimeoutMs + HandshakeTimeoutMs</c> (and returns at once when <c>shouldStop</c> says so): every wait is a short poll.
    /// <para><b>The pin.</b> The node holds one or more PUBLIC keys of the hub (the current one and retired ones). It never trusts a key on first use and has no key query: a hub that answers with a refusal to every pinned key, or with a reply that
    /// does not verify, is a <see cref="ConnectOutcome.PinMismatch"/>, reported as itself (not as a network error) and terminal.</para>
    /// </summary>
    public sealed class SecureTcpClient
    {
        private readonly SecureTcpOptions options;
        private readonly NodeCredentials credentials;
        private readonly List<byte[]> pins;
        private readonly IRandomSource rng;
        private readonly SMLog log;

        public SecureTcpClient(SecureTcpOptions options, NodeCredentials credentials, IEnumerable<byte[]> pinnedHubKeys, ILogSink sink = null, IRandomSource rng = null)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            this.options = options.Clone();
            this.options.Validate();
            this.credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
            pins = new List<byte[]>();
            if (pinnedHubKeys != null)
                foreach (byte[] k in pinnedHubKeys)
                {
                    if (k == null || k.Length != Curve25519.KeySize)
                        throw new ArgumentException("A pinned hub key is 32 bytes.", nameof(pinnedHubKeys));
                    pins.Add((byte[])k.Clone());
                }
            this.rng = rng ?? SystemRandom.Instance;
            log = new SMLog(sink, "node.link");
        }

        /// <summary>Turns <c>smpub1:...</c> texts into pins. A PRIVATE key is refused with the message of <see cref="KeyText"/> (a node must never hold the hub's private key).</summary>
        public static bool TryParsePins(IEnumerable<string> texts, out List<byte[]> pins, out string problem)
        {
            pins = new List<byte[]>();
            problem = "";
            if (texts == null)
                return true;
            foreach (string t in texts)
            {
                if (string.IsNullOrWhiteSpace(t))
                    continue;
                if (!KeyText.TryParsePublic(t, out byte[] key, out string error))
                {
                    problem = error;
                    pins = null;
                    return false;
                }
                pins.Add(key);
            }
            return true;
        }

        public int PinCount => pins.Count;

        /// <summary>
        /// One attempt to establish a link. <paramref name="incarnationId"/> is the node's per-process random id (see <see cref="NodeIds.NewIncarnationId"/>), <paramref name="claimedGeneration"/> the generation it holds (0 for a node that just started).
        /// <paramref name="listener"/> receives the link's messages on its reader thread.
        /// </summary>
        public ConnectResult Connect(string host, int port, string incarnationId, ulong claimedGeneration, IClientLinkListener listener, Func<bool> shouldStop = null)
        {
            long start = MonotonicClock.NowMs();
            ConnectResult result = ConnectCore(host, port, incarnationId, claimedGeneration, listener, shouldStop, start);
            result.ElapsedMs = MonotonicClock.NowMs() - start;
            return result;
        }

        private static ConnectResult Fail(ConnectOutcome outcome, string detail) => new ConnectResult { Outcome = outcome, Detail = detail };

        private ConnectResult ConnectCore(string host, int port, string incarnationId, ulong claimedGeneration, IClientLinkListener listener, Func<bool> shouldStop, long start)
        {
            if (pins.Count == 0)
                return Fail(ConnectOutcome.NoPinnedKey, "no pinned hub key");
            if (string.IsNullOrEmpty(host) || port < 1 || port > 65535 || !NodeIds.IsIncarnation(incarnationId) || listener == null)
                throw new ArgumentException("Connect needs a host, a port, a valid incarnation id and a listener.");
            long deadline = start + options.ConnectTimeoutMs + options.HandshakeTimeoutMs;
            ConnectResult last = Fail(ConnectOutcome.PinMismatch, "the hub holds none of the pinned keys");
            for (int i = 0; i < pins.Count; i++)
            {
                if (shouldStop != null && shouldStop())
                    return Fail(ConnectOutcome.Cancelled, "cancelled");
                if (MonotonicClock.NowMs() >= deadline)
                    return Fail(ConnectOutcome.ConnectTimeout, "out of time");
                ConnectResult r = Attempt(pins[i], host, port, incarnationId, claimedGeneration, listener, shouldStop, deadline);
                if (r.Outcome == ConnectOutcome.Connected)
                    return r;
                if (r.Outcome != ConnectOutcome.PinMismatch)
                    return r;
                last = r; // another pinned key may be the one the hub holds
            }
            return last;
        }

        private ConnectResult Attempt(byte[] pin, string host, int port, string incarnationId, ulong claimedGeneration, IClientLinkListener listener, Func<bool> shouldStop, long deadline)
        {
            int poll = options.PollIntervalMs;
            long connectDeadline = Math.Min(deadline, MonotonicClock.NowMs() + options.ConnectTimeoutMs);
            Socket socket = OpenSocket(host, port, connectDeadline, shouldStop, out ConnectOutcome failure);
            if (socket == null)
                return Fail(failure, failure == ConnectOutcome.ConnectTimeout ? "the connection timed out" : failure == ConnectOutcome.Cancelled ? "cancelled" : "could not connect");
            var io = new LinkIo(socket);
            SecureSession session = null;
            bool handedOver = false;
            try
            {
                long handshakeDeadline = Math.Min(deadline, MonotonicClock.NowMs() + options.HandshakeTimeoutMs);
                var assembler = new FrameAssembler(LinkLimits.AwaitReplyFrameMax);
                var initiator = new SecureInitiator(pin, NodeRoles.Prologue(credentials.Role), rng);
                byte[] hello = initiator.CreateHello();
                if (io.WriteAll(Framing.Wrap(hello), (int)Math.Max(50, handshakeDeadline - MonotonicClock.NowMs()), poll, () => Stop(shouldStop)) != IoWrite.Ok)
                    return Fail(Stop(shouldStop) ? ConnectOutcome.Cancelled : ConnectOutcome.NetworkError, "could not send the hello");

                // ---- the hub's reply (81 bytes), or a one byte refusal
                IoRead status = ReadUntil(io, assembler, handshakeDeadline, shouldStop, out byte[] reply);
                if (status != IoRead.Frame)
                    return Fail(MapRead(status, shouldStop), status == IoRead.NoData ? "no answer to the hello" : "the connection closed before the hub answered");
                if (reply.Length == 1)
                {
                    if (reply[0] == SecureChannelProtocol.TypeReject)
                        return Fail(ConnectOutcome.PinMismatch, "the hub does not hold this pinned key");
                    if (reply[0] == SecureChannelProtocol.TypeOutdated)
                        return Fail(ConnectOutcome.ChannelVersionMismatch, "the hub speaks another secure channel version");
                    return Fail(ConnectOutcome.HubProtocolError, "an unknown one byte answer");
                }
                if (!initiator.TryFinish(reply, out session))
                    return Fail(ConnectOutcome.PinMismatch, "the hub's reply did not verify against the pinned key");

                // ---- the NodeHello
                var nodeHello = new NodeHello
                {
                    ProtocolVersion = options.ProtocolVersion,
                    BuildId = options.BuildId,
                    NodeId = credentials.NodeId,
                    Role = NodeRoles.Name(credentials.Role),
                    Serial = credentials.Serial,
                    Kid = credentials.Kid,
                    IncarnationId = incarnationId,
                    ClaimedGeneration = claimedGeneration,
                    Proof = credentials.ComputeProof(session.ChannelBinding),
                };
                byte[] sealedHello = session.Seal(HandshakeCodec.Encode(nodeHello));
                if (io.WriteAll(Framing.Wrap(sealedHello), (int)Math.Max(50, handshakeDeadline - MonotonicClock.NowMs()), poll, () => Stop(shouldStop)) != IoWrite.Ok)
                    return Fail(Stop(shouldStop) ? ConnectOutcome.Cancelled : ConnectOutcome.NetworkError, "could not send the node hello");

                // ---- Welcome, Reject or Shutdown
                assembler.MaxBody = LinkLimits.AwaitWelcomeFrameMax;
                status = ReadUntil(io, assembler, handshakeDeadline, shouldStop, out byte[] answer);
                if (status != IoRead.Frame)
                    return Fail(MapRead(status, shouldStop), status == IoRead.NoData ? "no answer to the node hello" : "the connection closed before the hub answered the node hello");
                if (!session.TryOpen(answer, null, out byte[] plain))
                    return Fail(ConnectOutcome.HubProtocolError, "the hub's answer did not open");
                ConnectResult decided = Decide(plain);
                if (decided != null)
                    return decided;
                Welcome welcome = HandshakeCodec.DecodeWelcome(plain);
                bool linkProfile = options.MaxMessageBytes == ClusterLimits.MaxMessageBytes;
                if (!(linkProfile ? welcome.TryValidate(out string problem) : welcome.TryValidateTransportOnly(out problem)) || welcome.MaxMessageBytes > (uint)options.MaxMessageBytes)
                    return Fail(ConnectOutcome.HubProtocolError, "the Welcome announces values this node does not accept");
                if (welcome.AclVersion != options.ExpectedAclVersion)
                    return Fail(ConnectOutcome.AclMismatch, "the hub's role ACL version differs from this node's");

                // ---- established
                int idle = SecureTcpOptions.EffectiveIdleMs(options.IdleTimeoutMs, welcome.THbMs, true);
                var core = new LinkCore(options, io, session, (int)welcome.MaxMessageBytes, idle);
                var link = new ClientLink(core, assembler, welcome, credentials.NodeId, listener, null);
                handedOver = true;
                link.Start();
                return new ConnectResult { Outcome = ConnectOutcome.Connected, Link = link, Welcome = welcome, Detail = "connected" };
            }
            catch (ProtocolException)
            {
                return Fail(ConnectOutcome.HubProtocolError, "the hub's answer could not be read");
            }
            finally
            {
                if (!handedOver)
                {
                    try
                    {
                        session?.Dispose();
                    }
                    catch (Exception)
                    {
                    }
                    io.CloseNow();
                }
            }
        }

        private ConnectResult Decide(byte[] plain)
        {
            byte op = HandshakeCodec.PeekOp(plain);
            if (op == HandshakeOps.Welcome)
                return null;
            if (op == HandshakeOps.Reject)
            {
                Reject reject = HandshakeCodec.DecodeReject(plain);
                switch (reject.Reason)
                {
                    case RejectReason.Version: return Fail(ConnectOutcome.RejectedVersion, "the hub refused this build or protocol version");
                    case RejectReason.Auth: return Fail(ConnectOutcome.RejectedAuth, "the hub did not authenticate this node");
                    case RejectReason.Busy: return Fail(ConnectOutcome.RejectedBusy, "the hub is busy");
                    case RejectReason.Fenced: return Fail(ConnectOutcome.RejectedFenced, "this node's generation is stale: it must exit");
                    default: return Fail(ConnectOutcome.RejectedMaintenance, "the hub is in maintenance");
                }
            }
            if (op == HandshakeOps.Shutdown)
            {
                HandshakeShutdown s = HandshakeCodec.DecodeShutdown(plain);
                return new ConnectResult { Outcome = ConnectOutcome.HubShutdown, ShutdownReason = s.Reason, Detail = "the hub answered with a shutdown" };
            }
            return Fail(ConnectOutcome.HubProtocolError, "an unexpected answer");
        }

        private static bool Stop(Func<bool> shouldStop) => shouldStop != null && shouldStop();

        private static ConnectOutcome MapRead(IoRead status, Func<bool> shouldStop)
        {
            if (Stop(shouldStop))
                return ConnectOutcome.Cancelled;
            switch (status)
            {
                case IoRead.NoData: return ConnectOutcome.HandshakeTimeout;
                case IoRead.BadFrame: return ConnectOutcome.HubProtocolError;
                default: return ConnectOutcome.NetworkError;
            }
        }

        private IoRead ReadUntil(LinkIo io, FrameAssembler assembler, long deadline, Func<bool> shouldStop, out byte[] frame)
        {
            frame = null;
            while (true)
            {
                if (Stop(shouldStop))
                    return IoRead.Failed;
                long remaining = deadline - MonotonicClock.NowMs();
                if (remaining <= 0)
                    return IoRead.NoData;
                IoRead status = io.ReadFrame(assembler, (int)Math.Min(options.PollIntervalMs, remaining), out frame);
                if (status != IoRead.NoData)
                    return status;
            }
        }

        // ------------------------------------------------------------------ connecting without ever blocking for long
        private Socket OpenSocket(string host, int port, long deadline, Func<bool> shouldStop, out ConnectOutcome failure)
        {
            failure = ConnectOutcome.NetworkError;
            IPAddress[] addresses;
            if (IPAddress.TryParse(host, out IPAddress literal))
                addresses = new[] { literal };
            else
            {
                IAsyncResult dns;
                try
                {
                    dns = Dns.BeginGetHostAddresses(host, null, null);
                }
                catch (Exception)
                {
                    return null;
                }
                if (!WaitFor(dns.AsyncWaitHandle, deadline, shouldStop, out failure))
                    return null;
                try
                {
                    addresses = Dns.EndGetHostAddresses(dns);
                }
                catch (Exception)
                {
                    return null;
                }
            }
            var ordered = new List<IPAddress>();
            foreach (IPAddress a in addresses)
                if (a.AddressFamily == AddressFamily.InterNetwork)
                    ordered.Add(a);
            foreach (IPAddress a in addresses)
                if (a.AddressFamily == AddressFamily.InterNetworkV6)
                    ordered.Add(a);
            foreach (IPAddress address in ordered)
            {
                Socket socket;
                IAsyncResult connect;
                try
                {
                    socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                }
                catch (Exception)
                {
                    continue;
                }
                try
                {
                    connect = socket.BeginConnect(address, port, null, null);
                }
                catch (Exception)
                {
                    socket.Close();
                    continue;
                }
                if (!WaitFor(connect.AsyncWaitHandle, deadline, shouldStop, out failure))
                {
                    socket.Close();
                    return null;
                }
                try
                {
                    socket.EndConnect(connect);
                    failure = ConnectOutcome.Connected;
                    return socket;
                }
                catch (Exception)
                {
                    socket.Close();
                    failure = ConnectOutcome.NetworkError;
                }
            }
            return null;
        }

        private bool WaitFor(WaitHandle handle, long deadline, Func<bool> shouldStop, out ConnectOutcome failure)
        {
            failure = ConnectOutcome.NetworkError;
            while (true)
            {
                if (Stop(shouldStop))
                {
                    failure = ConnectOutcome.Cancelled;
                    return false;
                }
                long remaining = deadline - MonotonicClock.NowMs();
                if (remaining <= 0)
                {
                    failure = ConnectOutcome.ConnectTimeout;
                    return false;
                }
                if (handle.WaitOne((int)Math.Min(options.PollIntervalMs, remaining)))
                    return true;
            }
        }
    }
}
#endif
