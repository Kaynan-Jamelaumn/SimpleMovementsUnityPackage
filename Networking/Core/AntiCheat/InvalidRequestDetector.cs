using System.Threading;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// Turns "the server's validation refused this request" into evidence, with the one rule that keeps it honest: a client of ANOTHER protocol or content version is never struck.
    /// After every patch honest clients send ids and enums the new server does not know, a mass restart makes every client reconnect at once, and none of that is an attack.
    /// <list type="bullet">
    /// <item><b>Impossible tier</b>: a request an unmodified client of the SAME protocol and content version cannot produce (NaN or infinity, an undefined enum value, a foreign or out-of-range slot id, text longer
    /// than the client allows, a failed MAC). Weight 2 (<see cref="AntiCheatSettings.ImpossibleWeight"/>); it is the only signal here that can lead to a kick or a ban, and only when the versions match.</item>
    /// <item><b>Possible tier</b>: possible under lag or a race (a stale sequence number, a slot that just moved, a target that just died). Weight 0.1; its score is capped below the flag threshold, so it can never act alone.</item>
    /// </list>
    /// <para><b>The announced version is a field the attacker writes</b>, so it cannot switch the detector off: a request that is impossible whatever the version (<see cref="InvalidRequestEvent.VersionIndependent"/>: NaN, a failed MAC,
    /// text longer than any client allows) is counted regardless. Every other request of a client that announced ANOTHER version is never a strike (after a patch honest clients send ids and enums the new server does not know), but it is
    /// not forgotten either: it adds the small weight of the lag-tolerant tier under the reason <c>version_skew</c> (a score an operator can read, capped below the flag threshold, never an action), and it is counted in
    /// <see cref="VersionSkewIgnored"/>. Bind the announced version to a server-verified build id in the glue to close this for good.</para>
    /// <para><b>What it cannot see:</b> an attacker who speaks the protocol correctly (every request valid, just unfair), a modified client that is careful never to send an invalid value, a client that lies about its version
    /// and sticks to version-dependent errors (evidence only, never an action: the cost of never striking honest skew, and why the cheats that matter are caught by the other detectors), and anything the handlers do not validate in the first
    /// place. Which requests are "impossible" is decided by the glue at each validation site, not here: a wrong classification at a site is a false positive nobody here can detect, which is why every kick or ban rule
    /// ships in Shadow first.</para>
    /// Stateless apart from two counters; thread-safe.
    /// </summary>
    public sealed class InvalidRequestDetector
    {
        private readonly int serverProtocol;
        private readonly long serverContent;
        private readonly double impossibleWeight;
        private readonly double possibleWeight;
        private long skewed;
        private long counted;
        private long ignored;

        public InvalidRequestDetector(AntiCheatSettings settings)
        {
            AntiCheatSettings s = (settings ?? new AntiCheatSettings()).Normalized();
            serverProtocol = s.ServerProtocolVersion;
            serverContent = s.ServerContentVersion;
            impossibleWeight = s.ImpossibleWeight;
            possibleWeight = s.PossibleWeight;
        }

        /// <summary>Requests that were NOT counted because the client announced another protocol or content version.</summary>
        public long VersionSkewIgnored => Interlocked.Read(ref skewed);

        /// <summary>Requests that became findings.</summary>
        public long Counted => Interlocked.Read(ref counted);

        /// <summary>Events dropped as malformed (no subject).</summary>
        public long Ignored => Interlocked.Read(ref ignored);

        /// <summary>True when the client announced exactly the server's protocol and content version.</summary>
        public bool IsSameVersion(int protocolVersion, long contentVersion) => protocolVersion == serverProtocol && contentVersion == serverContent;

        /// <summary>Judges one refused request. Returns false (no finding) for a malformed event; a client of another version yields the evidence-only <c>version_skew</c> finding (see the class remarks).</summary>
        public bool Observe(in InvalidRequestEvent e, out Finding finding)
        {
            finding = default(Finding);
            string subject = AntiCheatSubject.Normalize(e.Subject);
            if (subject == null)
            {
                Interlocked.Increment(ref ignored);
                return false;
            }
            bool impossible = e.Tier == InvalidRequestTier.Impossible;
            if (!IsSameVersion(e.ProtocolVersion, e.ContentVersion) && !(e.VersionIndependent && impossible))
            {
                // version skew is never a strike, whichever tier the glue chose; it is evidence: the lag-tolerant tier's weight (capped below any flag), under its own reason
                Interlocked.Increment(ref skewed);
                if (!(possibleWeight > 0))
                    return false;
                finding.Component = ScoreComponent.InvalidPossible;
                finding.Weight = possibleWeight;
                finding.Reason = AntiCheatReasons.VersionSkew;
                finding.Subject = subject;
                finding.ConnKey = e.ConnKey;
                finding.Key = AntiCheatSubject.BoundedKey(e.RpcId, 48);
                finding.L1 = e.ProtocolVersion;
                finding.L2 = e.ContentVersion;
                return true;
            }
            double weight = impossible ? impossibleWeight : possibleWeight;
            if (!(weight > 0))
                return false;
            Interlocked.Increment(ref counted);
            finding.Component = impossible ? ScoreComponent.InvalidImpossible : ScoreComponent.InvalidPossible;
            finding.Weight = weight;
            finding.Reason = impossible ? AntiCheatReasons.ImpossibleRequest : AntiCheatReasons.PossibleRequest;
            finding.Subject = subject;
            finding.ConnKey = e.ConnKey;
            finding.Key = AntiCheatSubject.BoundedKey(e.RpcId, 48);
            finding.L1 = e.ProtocolVersion;
            finding.L2 = e.ContentVersion;
            return true;
        }
    }
}
