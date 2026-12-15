#if SM_CLUSTER
using System;

namespace GameNet.Cluster
{
    /// <summary>Why the node might have to stop (or change what it does). The input of <see cref="NodeExitPolicy"/>.</summary>
    public enum NodeExitTrigger
    {
        None = 0,
        /// <summary>The hub fenced the node (a stale generation or incarnation, a Reject{Fenced}, a Shutdown{Fenced}, a Welcome that does not continue the node's own generation). TERMINAL: the node never registers again in place.</summary>
        Fenced,
        /// <summary>The node's allow-list entry was revoked (Shutdown{Revoked}). TERMINAL.</summary>
        Revoked,
        /// <summary>Shutdown{Drain}: store and release everybody through the hub, then exit.</summary>
        DrainRequested,
        /// <summary>Shutdown{Maintenance}: take no new players; nothing else changes.</summary>
        MaintenanceRequested,
        /// <summary>Shutdown{HubStopping}: the hub restarts; keep state and reconnect (do NOT exit).</summary>
        HubStopping,
        /// <summary>The peer that answered is not the hub the node pins (or holds none of the pinned keys). TERMINAL and loud: a key rotation nobody announced, or somebody in the middle.</summary>
        PinMismatch,
        /// <summary>No pinned key is configured: the node cannot know whom to trust. A configuration error.</summary>
        NoPinnedKey,
        /// <summary>The hub's role ACL version differs from the node's (the two were built from different tables). TERMINAL.</summary>
        AclMismatch,
        /// <summary>The hub speaks another version of the secure channel. TERMINAL.</summary>
        ChannelVersionMismatch,
        /// <summary>The hub refused the node itself (version or authentication) too many times in a row: a restart loop would only hammer it.</summary>
        RefusedByHub,
        /// <summary>No Welcome within the startup budget: the hub cannot be reached.</summary>
        StartupTimeout,
        /// <summary>The link thread failed in a way the node cannot recover from by itself (a bug): the supervisor restarts the process (a new generation).</summary>
        InternalFault,
    }

    /// <summary>What the process must do about one trigger: a plain value the (thin) Unity glue executes. Every field is explicit so that a test can pin the whole table.</summary>
    public sealed class NodeExitPlan
    {
        public NodeExitTrigger Trigger { get; }
        /// <summary>The process must end (after what the other fields say).</summary>
        public bool Exit { get; }
        /// <summary>The exit code (<see cref="ClusterExitCodes"/>); meaningful when <see cref="Exit"/>.</summary>
        public int ExitCode { get; }
        /// <summary>Stop acting on every character at once: make the players inert, store nothing new.</summary>
        public bool FreezePlayers { get; }
        /// <summary>Disconnect every client.</summary>
        public bool KickPlayers { get; }
        /// <summary>Store and release every character through the hub (a flush) BEFORE the exit. False after a fence: a fenced process holds no leases and every store would cost a timeout.</summary>
        public bool StoreAndRelease { get; }
        /// <summary>May new players be taken (new enters and redeems)? False: refuse them (a fixed answer to the client).</summary>
        public bool AcceptNewPlayers { get; }
        /// <summary>The link keeps (or resumes) its own reconnect loop and the node keeps its state.</summary>
        public bool Reconnect { get; }
        /// <summary>Arm a hard-exit watchdog: a hung main thread never reaches the normal exit.</summary>
        public bool Watchdog { get; }
        public int WatchdogMs { get; }
        /// <summary>A fixed phrase for the log (never a value).</summary>
        public string Reason { get; }

        public NodeExitPlan(NodeExitTrigger trigger, bool exit, int exitCode, bool freezePlayers, bool kickPlayers, bool storeAndRelease, bool acceptNewPlayers, bool reconnect, bool watchdog, int watchdogMs, string reason)
        {
            Trigger = trigger;
            Exit = exit;
            ExitCode = exitCode;
            FreezePlayers = freezePlayers;
            KickPlayers = kickPlayers;
            StoreAndRelease = storeAndRelease;
            AcceptNewPlayers = acceptNewPlayers;
            Reconnect = reconnect;
            Watchdog = watchdog;
            WatchdogMs = watchdogMs;
            Reason = reason ?? "";
        }

        public override string ToString() =>
            Trigger + ": " + (Exit ? "exit " + ExitCode : "stay") + (FreezePlayers ? ", freeze" : "") + (KickPlayers ? ", kick" : "") + (StoreAndRelease ? ", store+release" : "") + (AcceptNewPlayers ? "" : ", refuse new players") + (Reconnect ? ", reconnect" : "");
    }

    /// <summary>
    /// What the process must do on each terminal (or state-changing) event of the hub link, as ONE pure table (so the Unity glue is thin and a test pins every row):
    /// <list type="table">
    /// <item><b>Fenced / Revoked</b>: freeze and kick every player, store NOTHING (a fenced process holds no leases), exit <see cref="ClusterExitCodes.Fenced"/>, watchdog.</item>
    /// <item><b>DrainRequested</b>: refuse new players, store and release everybody through the hub, kick, exit 0 (watchdog = the drain deadline).</item>
    /// <item><b>MaintenanceRequested</b>: refuse new players, nothing else (no exit, the link stays).</item>
    /// <item><b>HubStopping</b>: keep everything and reconnect; players are untouched.</item>
    /// <item><b>PinMismatch / AclMismatch / ChannelVersionMismatch / RefusedByHub</b>: the hub is not the one this node was set up for: freeze, kick, exit <see cref="ClusterExitCodes.HubRefused"/> (the supervisor must not restart it).</item>
    /// <item><b>NoPinnedKey</b>: <see cref="ClusterExitCodes.Configuration"/>. <b>StartupTimeout</b>: <see cref="ClusterExitCodes.HubUnreachable"/> (no players exist yet). <b>InternalFault</b>: <see cref="ClusterExitCodes.HubUnreachable"/> too (a restart is the cure).</item>
    /// </list>
    /// Where the hub's refusal of the node is concerned, the code of <see cref="ClusterExitCodes.ForConnectOutcome"/> is the single source (a test pins that the two agree).
    /// <para>Threading: pure functions; any thread.</para>
    /// </summary>
    public static class NodeExitPolicy
    {
        /// <summary>The default hard-exit delay after a fence (PLACEHOLDER: long enough for a normal quit, short enough that a frozen process does not keep its sockets open).</summary>
        public const int DefaultFenceWatchdogMs = 5_000;
        /// <summary>The default time a drain may take before the watchdog ends the process (PLACEHOLDER).</summary>
        public const int DefaultDrainWatchdogMs = 60_000;

        public static NodeExitPlan For(NodeExitTrigger trigger, int fenceWatchdogMs = DefaultFenceWatchdogMs, int drainWatchdogMs = DefaultDrainWatchdogMs)
        {
            switch (trigger)
            {
                case NodeExitTrigger.Fenced:
                    return new NodeExitPlan(trigger, true, ClusterExitCodes.Fenced, true, true, false, false, false, true, fenceWatchdogMs, "fenced by the hub");
                case NodeExitTrigger.Revoked:
                    return new NodeExitPlan(trigger, true, ClusterExitCodes.Fenced, true, true, false, false, false, true, fenceWatchdogMs, "revoked by the hub");
                case NodeExitTrigger.DrainRequested:
                    return new NodeExitPlan(trigger, true, ClusterExitCodes.Ok, false, true, true, false, true, true, drainWatchdogMs, "drain requested by the hub");
                case NodeExitTrigger.MaintenanceRequested:
                    return new NodeExitPlan(trigger, false, ClusterExitCodes.Ok, false, false, false, false, true, false, 0, "maintenance requested by the hub");
                case NodeExitTrigger.HubStopping:
                    return new NodeExitPlan(trigger, false, ClusterExitCodes.Ok, false, false, false, true, true, false, 0, "the hub is restarting");
                case NodeExitTrigger.PinMismatch:
                    return new NodeExitPlan(trigger, true, ClusterExitCodes.HubRefused, true, true, false, false, false, true, fenceWatchdogMs, "the peer is not the pinned hub");
                case NodeExitTrigger.AclMismatch:
                    return new NodeExitPlan(trigger, true, ClusterExitCodes.HubRefused, true, true, false, false, false, true, fenceWatchdogMs, "the hub's role table differs from this node's");
                case NodeExitTrigger.ChannelVersionMismatch:
                    return new NodeExitPlan(trigger, true, ClusterExitCodes.HubRefused, true, true, false, false, false, true, fenceWatchdogMs, "the hub speaks another secure channel version");
                case NodeExitTrigger.RefusedByHub:
                    return new NodeExitPlan(trigger, true, ClusterExitCodes.HubRefused, true, true, false, false, false, true, fenceWatchdogMs, "the hub refused this node repeatedly");
                case NodeExitTrigger.NoPinnedKey:
                    return new NodeExitPlan(trigger, true, ClusterExitCodes.Configuration, true, true, false, false, false, true, fenceWatchdogMs, "no hub key is pinned");
                case NodeExitTrigger.StartupTimeout:
                    return new NodeExitPlan(trigger, true, ClusterExitCodes.HubUnreachable, true, true, false, false, false, true, fenceWatchdogMs, "the hub could not be reached at start");
                case NodeExitTrigger.InternalFault:
                    return new NodeExitPlan(trigger, true, ClusterExitCodes.HubUnreachable, true, true, false, false, false, true, fenceWatchdogMs, "the node's hub link failed internally");
                default:
                    return new NodeExitPlan(NodeExitTrigger.None, false, ClusterExitCodes.Ok, false, false, false, true, true, false, 0, "nothing to do");
            }
        }

        /// <summary>The trigger a shutdown message of the hub means.</summary>
        public static NodeExitTrigger TriggerFor(ShutdownReason reason)
        {
            switch (reason)
            {
                case ShutdownReason.Fenced: return NodeExitTrigger.Fenced;
                case ShutdownReason.Revoked: return NodeExitTrigger.Revoked;
                case ShutdownReason.Drain: return NodeExitTrigger.DrainRequested;
                case ShutdownReason.Maintenance: return NodeExitTrigger.MaintenanceRequested;
                case ShutdownReason.HubStopping: return NodeExitTrigger.HubStopping;
                default: return NodeExitTrigger.None;
            }
        }

        /// <summary>
        /// The trigger a failed connection attempt means, or <see cref="NodeExitTrigger.None"/> when the node should simply try again (a network error, a busy or restarting hub, a hub in maintenance). Refusals of the node itself
        /// (<see cref="ConnectOutcome.RejectedVersion"/>, <see cref="ConnectOutcome.RejectedAuth"/>) count only after <paramref name="refusalLimit"/> in a row (<paramref name="consecutiveRefusals"/>): 0 = never.
        /// </summary>
        public static NodeExitTrigger TriggerFor(ConnectOutcome outcome, HandshakeShutdownReason shutdown, int consecutiveRefusals, int refusalLimit)
        {
            switch (outcome)
            {
                case ConnectOutcome.RejectedFenced:
                    return NodeExitTrigger.Fenced;
                case ConnectOutcome.HubShutdown:
                    if (shutdown == HandshakeShutdownReason.Fenced)
                        return NodeExitTrigger.Fenced;
                    if (shutdown == HandshakeShutdownReason.Revoked)
                        return NodeExitTrigger.Revoked;
                    return NodeExitTrigger.None;
                case ConnectOutcome.NoPinnedKey:
                    return NodeExitTrigger.NoPinnedKey;
                case ConnectOutcome.PinMismatch:
                    return NodeExitTrigger.PinMismatch;
                case ConnectOutcome.ChannelVersionMismatch:
                    return NodeExitTrigger.ChannelVersionMismatch;
                case ConnectOutcome.AclMismatch:
                    return NodeExitTrigger.AclMismatch;
                case ConnectOutcome.RejectedVersion:
                case ConnectOutcome.RejectedAuth:
                    return refusalLimit > 0 && consecutiveRefusals >= refusalLimit ? NodeExitTrigger.RefusedByHub : NodeExitTrigger.None;
                default:
                    return NodeExitTrigger.None;
            }
        }

        /// <summary>Does this trigger end the link's reconnect loop for good (the node never tries again in this process)?</summary>
        public static bool IsTerminalForLink(NodeExitTrigger trigger)
        {
            switch (trigger)
            {
                case NodeExitTrigger.Fenced:
                case NodeExitTrigger.Revoked:
                case NodeExitTrigger.PinMismatch:
                case NodeExitTrigger.NoPinnedKey:
                case NodeExitTrigger.AclMismatch:
                case NodeExitTrigger.ChannelVersionMismatch:
                case NodeExitTrigger.RefusedByHub:
                case NodeExitTrigger.StartupTimeout:
                case NodeExitTrigger.InternalFault:
                    return true;
                default:
                    return false;
            }
        }
    }
}
#endif
