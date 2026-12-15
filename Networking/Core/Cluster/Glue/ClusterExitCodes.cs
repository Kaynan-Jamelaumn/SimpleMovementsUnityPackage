#if SM_CLUSTER
using System;

namespace GameNet.Cluster
{
    /// <summary>
    /// The process exit codes of a cluster node (the supervisor's contract, one place). They are distinct and stable: a unit file reads them
    /// (<c>RestartPreventExitStatus=2 4</c>), so renumbering one is a deployment change.
    /// <para>Threading: constants and pure functions; any thread.</para>
    /// </summary>
    public static class ClusterExitCodes
    {
        /// <summary>A clean drain: everybody was stored and released.</summary>
        public const int Ok = 0;
        /// <summary>The configuration is wrong (the same number as <c>SecurityProfile.ExitConfiguration</c>, which the pure code cannot reference).</summary>
        public const int Configuration = 2;
        /// <summary>The node was fenced or revoked: players were frozen and kicked, nothing was stored. The supervisor restarts it (a new process gets a new generation).</summary>
        public const int Fenced = 3;
        /// <summary>The hub refused the node (version, authentication, a key that is not the pinned one): a restart loop would only hammer the hub, so the supervisor must NOT restart it.</summary>
        public const int HubRefused = 4;
        /// <summary>The hub could not be reached at start (no Welcome within the budget).</summary>
        public const int HubUnreachable = 5;

        /// <summary>Every code, for the tests that pin their distinctness.</summary>
        public static System.Collections.Generic.IReadOnlyList<int> All { get; } = Array.AsReadOnly(new[] { Ok, Configuration, Fenced, HubRefused, HubUnreachable });

        /// <summary>Should a supervisor start the process again? Configuration and refusal errors do not heal by restarting; a fence does (new generation); an unreachable hub is retried by the supervisor's own backoff.</summary>
        public static bool SupervisorShouldRestart(int code) => code == Fenced || code == HubUnreachable;

        /// <summary>A fixed phrase for logs (never carries a value of the configuration).</summary>
        public static string Describe(int code)
        {
            switch (code)
            {
                case Ok: return "clean drain";
                case Configuration: return "configuration error";
                case Fenced: return "fenced or revoked";
                case HubRefused: return "refused by the hub";
                case HubUnreachable: return "hub unreachable";
                default: return "unknown exit code";
            }
        }

        /// <summary>
        /// The exit code for a link attempt that ended the process, or -1 when the node should keep trying (a network error, a busy or restarting hub). Terminal outcomes (the hub is not the pinned one, no pin, a fenced generation, an ACL version mismatch)
        /// and refusals of the node itself (version, authentication) must not be retried in a loop.
        /// </summary>
        public static int ForConnectOutcome(ConnectOutcome outcome, HandshakeShutdownReason shutdown = default)
        {
            switch (outcome)
            {
                case ConnectOutcome.RejectedFenced:
                    return Fenced;
                case ConnectOutcome.HubShutdown:
                    return shutdown == HandshakeShutdownReason.Fenced || shutdown == HandshakeShutdownReason.Revoked ? Fenced : -1;
                case ConnectOutcome.NoPinnedKey:
                    return Configuration;
                case ConnectOutcome.PinMismatch:
                case ConnectOutcome.ChannelVersionMismatch:
                case ConnectOutcome.RejectedVersion:
                case ConnectOutcome.RejectedAuth:
                case ConnectOutcome.AclMismatch:
                    return HubRefused;
                default:
                    return -1;
            }
        }
    }
}
#endif
