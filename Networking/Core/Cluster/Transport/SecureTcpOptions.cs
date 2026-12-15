#if SM_CLUSTER
using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// Every number the secure TCP transport needs, as plain fields (the layer that owns the timing budget, <c>ClusterTiming</c>, computes them and passes them in; this class knows nothing about leases). Used by BOTH ends:
    /// the hub's <see cref="SecureTcpServer"/> reads the "hub" and "link" groups, the node's <see cref="SecureTcpClient"/> the "node" and "link" groups. The defaults are PLACEHOLDERS (labelled as such in the documentation): the relations
    /// between them are what the tests protect, and <see cref="Validate"/> refuses the ones that make no sense.
    /// </summary>
    public sealed class SecureTcpOptions
    {
        // ---------------------------------------------------------------- identity of this build (both ends must agree: no N-1)
        /// <summary>The link protocol version (the single source is <see cref="ClusterProtocol.ProtocolVersion"/>). Hub and node must be equal.</summary>
        public ushort ProtocolVersion = ClusterProtocol.ProtocolVersion;
        /// <summary>The build id (the single source is <see cref="GameNet.Cluster.BuildId.Current"/>). Hub and node must be equal (the same-build rule).</summary>
        public string BuildId = GameNet.Cluster.BuildId.Current;
        /// <summary>The role ACL version this end was built with (<see cref="LinkAcl.Version"/>). A node refuses a hub whose Welcome announces another one: two builds that agree on the protocol version and (the fallback) build id could otherwise disagree silently on who may send what.</summary>
        public uint ExpectedAclVersion = (uint)LinkAcl.Version;

        // ---------------------------------------------------------------- hub: where to listen and who may come
        /// <summary>An IP literal. Default: loopback. A non-private address, or the unspecified address, is refused unless <see cref="AllowPublicBind"/>.</summary>
        public string BindAddress = "127.0.0.1";
        /// <summary>0 = any free port (tests); read the real one from <see cref="SecureTcpServer.LocalEndPoint"/>.</summary>
        public int Port;
        /// <summary>The operator's explicit statement that the hub listens on a public (or any) address: a warning is logged.</summary>
        public bool AllowPublicBind;
        public int Backlog = 32;
        /// <summary>Sockets that have not authenticated yet, at most this many at once; more are closed at once and counted.</summary>
        public int MaxUnauthenticated = 16;
        /// <summary>Unauthenticated sockets ONE source address may hold at once (the rest of <see cref="MaxUnauthenticated"/> stays for the other nodes): one allowed address, or one compromised process behind it, cannot pin the accept slots.</summary>
        public int MaxUnauthenticatedPerSource = 4;
        /// <summary>Authenticated links plus sockets in the handshake.</summary>
        public int MaxLinks = 128;
        /// <summary>The per-source connect budget: a bucket of this many connects...</summary>
        public double ConnectBurstPerSource = 8;
        /// <summary>...refilled at this many per second (must be above zero: a bucket that never refills locks a source out for good).</summary>
        public double ConnectPerSecondPerSource = 2;
        /// <summary>
        /// A connection from a source whose bucket is empty is not turned away blindly (the honest sibling process on the same host would be): it gets this long to deliver its NodeHello, which names who it claims to be, and is then judged
        /// by the per-node bucket below. A socket that does not get that far in time is counted as a refusal for the connect rate.
        /// </summary>
        public int ProbationMs = 1000;
        /// <summary>The per-(source address, claimed node id) connect bucket, applied once the NodeHello names the node: a restart storm of ONE node cannot starve the others behind the same address. Sized for a node that restarts a few times in a row.</summary>
        public double ConnectBurstPerNode = 16;
        public double ConnectPerSecondPerNode = 4;
        /// <summary>The table of sources is bounded: the least recently used source is forgotten beyond this many.</summary>
        public int MaxTrackedSources = 4096;

        // ---------------------------------------------------------------- link: timing, all in milliseconds
        /// <summary>How often a thread that waits on a socket or a queue wakes to look at its stop flag and its deadlines.</summary>
        public int PollIntervalMs = 50;
        /// <summary>The peer must deliver each pre-authentication frame (the hello, the NodeHello) within this long of the moment it was awaited.</summary>
        public int PreAuthTimeoutMs = 3000;
        /// <summary>The default of <see cref="IdleTimeoutMs"/>: 3 x the default heartbeat period (ClusterTiming). It is a SENTINEL: that value (and 0 on the node) means "3 x the heartbeat period the Welcome announces", see <see cref="EffectiveIdleMs"/>.</summary>
        public const int DefaultIdleTimeoutMs = 6000;
        /// <summary>
        /// An authenticated link that delivers no record for this long is closed. The DEFAULT value means "derive it": 3 x the heartbeat period the hub announces (the hub: the period its admitter put in <see cref="WelcomeInfo"/>; the node: the Welcome),
        /// so a hub that runs another heartbeat period is not disconnected by an idle limit nobody related to it. Any other value is an explicit override. 0 disables the limit on the hub and means "derive" on the node.
        /// </summary>
        public int IdleTimeoutMs = DefaultIdleTimeoutMs;

        /// <summary>The idle limit of a link for the heartbeat period <paramref name="announcedHeartbeatMs"/>: derived (3 x, bounded) when <paramref name="configuredMs"/> is the default or <paramref name="zeroMeansDerive"/> and it is 0, else the configured value (0 = none).</summary>
        public static int EffectiveIdleMs(int configuredMs, uint announcedHeartbeatMs, bool zeroMeansDerive)
        {
            bool derive = configuredMs == DefaultIdleTimeoutMs || (zeroMeansDerive && configuredMs == 0);
            if (!derive)
                return configuredMs;
            return (int)Math.Min(int.MaxValue / 4, 3L * announcedHeartbeatMs);
        }
        /// <summary>A write that makes no progress for this long closes the link.</summary>
        public int WriteTimeoutMs = 5000;
        /// <summary>A message that is only partly reassembled for this long closes the link (a slow drip).</summary>
        public int ReassemblyTimeoutMs = 30_000;
        /// <summary>How long <c>Dispose</c> waits for the threads.</summary>
        public int StopTimeoutMs = 5000;
        /// <summary>
        /// A link that was closed after its queue drained (<c>CloseAfterFlush</c>: the way a Shutdown gets out) is closed GRACEFULLY: the send side is shut down and the peer is given this long to read what is still in flight and close its end, instead of
        /// an abortive close that throws away what the kernel holds. 0 = abortive.
        /// </summary>
        public int GracefulCloseMs = 5000;
        /// <summary>How long a new link for a node waits for the link it supersedes to finish closing.</summary>
        public int SupersedeWaitMs = 5000;

        // ---------------------------------------------------------------- node: connecting
        public int ConnectTimeoutMs = 3000;
        /// <summary>From the connected socket to the Welcome (the hello, the reply, the NodeHello, the answer).</summary>
        public int HandshakeTimeoutMs = 5000;
        /// <summary>Reconnect backoff: the first ceiling (full jitter picks a delay between 0 and the ceiling)...</summary>
        public int ReconnectBaseMs = 250;
        /// <summary>...doubling up to this cap (the layer above derives it from the timing budget).</summary>
        public int ReconnectCapMs = 8_000;
        /// <summary>A link that lasted at least this long counts as stable: the next failure starts the backoff over.</summary>
        public int ReconnectStableMs = 30_000;

        // ---------------------------------------------------------------- link: messages
        public int MaxMessageBytes = LinkLimits.DefaultMaxMessageBytes;
        /// <summary>Bytes of queued, unsent messages per link beyond which the link is closed.</summary>
        public long MaxSendQueueBytes = 16L * 1024 * 1024;
        public int MaxSendQueueMessages = 4096;
        /// <summary>Extra room only <see cref="LinkPriority.Control"/> messages may use, so a full bulk queue cannot make a heartbeat fail.</summary>
        public long ControlReserveBytes = 256 * 1024;
        public int ControlReserveMessages = 256;
        /// <summary>The most records a link may deliver per second (a bucket of twice this; 0 = no limit).</summary>
        public int MaxRecordsPerSecond = 20_000;

        /// <summary>Throws <see cref="ArgumentException"/> naming the first value that makes no sense.</summary>
        public void Validate()
        {
            Check(!string.IsNullOrEmpty(BuildId) && NodeIds.IsBuildId(BuildId), "BuildId must be 1 to 64 characters of letters, digits, '.', '_', '-', '+', '/'");
            Check(Port >= 0 && Port <= 65535, "Port must be 0 to 65535");
            Check(Backlog >= 1 && Backlog <= 4096, "Backlog must be 1 to 4096");
            Check(MaxUnauthenticated >= 1 && MaxUnauthenticated <= 1024, "MaxUnauthenticated must be 1 to 1024");
            Check(MaxUnauthenticatedPerSource >= 1 && MaxUnauthenticatedPerSource <= 1024, "MaxUnauthenticatedPerSource must be 1 to 1024 (it is also bounded by MaxUnauthenticated)");
            Check(MaxLinks >= 1 && MaxLinks <= 65536, "MaxLinks must be 1 to 65536");
            Check(ConnectBurstPerSource >= 1 && ConnectBurstPerSource <= 1e6 && ConnectPerSecondPerSource > 0 && ConnectPerSecondPerSource <= 1e6, "the connect budget is out of range (the refill must be above zero: a bucket that never refills locks a source out for good)");
            Check(ConnectBurstPerNode >= 1 && ConnectBurstPerNode <= 1e6 && ConnectPerSecondPerNode > 0 && ConnectPerSecondPerNode <= 1e6, "the per-node connect budget is out of range");
            Check(ProbationMs >= 50 && ProbationMs <= 60_000, "ProbationMs must be 50 to 60000");
            Check(MaxTrackedSources >= 16 && MaxTrackedSources <= 1_000_000, "MaxTrackedSources must be 16 to 1,000,000");
            Check(PollIntervalMs >= 5 && PollIntervalMs <= 1000, "PollIntervalMs must be 5 to 1000");
            Check(PreAuthTimeoutMs >= 50 && PreAuthTimeoutMs <= 60_000, "PreAuthTimeoutMs must be 50 to 60000");
            Check(IdleTimeoutMs >= 0 && IdleTimeoutMs <= 3_600_000, "IdleTimeoutMs must be 0 to 3,600,000");
            Check(WriteTimeoutMs >= 100 && WriteTimeoutMs <= 600_000, "WriteTimeoutMs must be 100 to 600000");
            Check(ReassemblyTimeoutMs >= 100 && ReassemblyTimeoutMs <= 3_600_000, "ReassemblyTimeoutMs must be 100 to 3,600,000");
            Check(StopTimeoutMs >= 100 && StopTimeoutMs <= 600_000, "StopTimeoutMs must be 100 to 600000");
            Check(GracefulCloseMs >= 0 && GracefulCloseMs <= 600_000, "GracefulCloseMs must be 0 to 600000");
            Check(SupersedeWaitMs >= 50 && SupersedeWaitMs <= 600_000, "SupersedeWaitMs must be 50 to 600000");
            Check(ConnectTimeoutMs >= 50 && ConnectTimeoutMs <= 120_000, "ConnectTimeoutMs must be 50 to 120000");
            Check(HandshakeTimeoutMs >= 100 && HandshakeTimeoutMs <= 120_000, "HandshakeTimeoutMs must be 100 to 120000");
            Check(ReconnectBaseMs >= 1 && ReconnectBaseMs <= ReconnectCapMs && ReconnectCapMs <= 3_600_000, "the reconnect backoff needs 1 <= base <= cap <= 1 hour");
            Check(ReconnectStableMs >= 0, "ReconnectStableMs must not be negative");
            Check(MaxMessageBytes >= LinkLimits.MinMaxMessageBytes && MaxMessageBytes <= LinkLimits.CeilingMaxMessageBytes, "MaxMessageBytes is outside the supported range");
            Check(MaxSendQueueBytes >= MaxMessageBytes, "MaxSendQueueBytes must hold at least one largest message");
            Check(MaxSendQueueMessages >= 1 && ControlReserveBytes >= 0 && ControlReserveMessages >= 0, "the send queue limits are out of range");
            Check(MaxRecordsPerSecond >= 0, "MaxRecordsPerSecond must not be negative");
        }

        private static void Check(bool ok, string message)
        {
            if (!ok)
                throw new ArgumentException("SecureTcpOptions: " + message + ".");
        }

        public SecureTcpOptions Clone() => (SecureTcpOptions)MemberwiseClone();

        // ---------------------------------------------------------------- the bind rule
        /// <summary>
        /// Is this address one the hub may listen on WITHOUT the operator's explicit say-so? Loopback, RFC 1918 private ranges, link-local, the carrier-grade NAT range (100.64.0.0/10) and IPv6 unique-local and link-local addresses are private;
        /// the unspecified address (<c>0.0.0.0</c>, <c>::</c>) and every other address are not.
        /// </summary>
        public static bool IsPrivateBindAddress(IPAddress address)
        {
            if (!IpCidr.TryGetBytes(address, out byte[] b))
                return false;
            if (b.Length == 4)
            {
                if (b[0] == 0)
                    return false; // 0.0.0.0/8: "any"
                if (b[0] == 127 || b[0] == 10)
                    return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                    return true;
                if (b[0] == 192 && b[1] == 168)
                    return true;
                if (b[0] == 169 && b[1] == 254)
                    return true;
                if (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
                    return true;
                return false;
            }
            bool allZeroButLast = true;
            for (int i = 0; i < 15; i++)
                if (b[i] != 0)
                    allZeroButLast = false;
            if (allZeroButLast)
                return b[15] == 1; // ::1 is loopback, :: is "any"
            if ((b[0] & 0xFE) == 0xFC)
                return true; // fc00::/7
            if (b[0] == 0xFE && (b[1] & 0xC0) == 0x80)
                return true; // fe80::/10
            return false;
        }

        /// <summary>Parses <see cref="BindAddress"/> (an IP literal, strict forms only). False when it is not an address.</summary>
        public bool TryGetBindAddress(out IPAddress address)
        {
            address = null;
            if (!IpCidr.TryParseAddress(BindAddress, out IPAddress a))
                return false;
            address = a;
            return true;
        }

        public static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
    }
}
#endif
