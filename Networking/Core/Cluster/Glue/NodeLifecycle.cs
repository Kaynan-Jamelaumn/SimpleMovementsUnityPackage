#if SM_CLUSTER
using System;

namespace GameNet.Cluster
{
    /// <summary>
    /// What a node does for a hub <c>Shutdown</c>: the plan, as plain data. The numbers are the contract the exit codes and the node agent rely on:
    /// <list type="bullet">
    /// <item><c>Fenced</c> / <c>Revoked</c>: the node holds no leases any more. Freeze and kick everybody, store NOTHING (a store over a dead authority is refused at best and a second writer at worst), exit <see cref="ClusterExitCodes.Fenced"/>, with a watchdog because a hung main thread never reaches the quit.</item>
    /// <item><c>Drain</c>: stop taking players, store and release everybody through the hub, kick, exit <see cref="ClusterExitCodes.Ok"/>, with a watchdog (the drain deadline) so that a hung drain still ends.</item>
    /// <item><c>Maintenance</c>: stop taking new logins (the wire's own words); players already in the world keep playing. <c>maintenanceDrains</c> makes it behave as Drain (a deployment that wants maintenance to empty the node).</item>
    /// <item><c>HubStopping</c>: keep everything and reconnect; do NOT exit.</item>
    /// </list>
    /// With the link down nothing can be stored or released: a Drain is then deferred (the plan keeps the latch "no new players" and asks to reconnect; the node agent asks again when the link is back).
    /// <para>Threading: pure; any thread.</para>
    /// </summary>
    public sealed class ShutdownPlan
    {
        public ShutdownReason Reason { get; }
        /// <summary>Store every player and release it through the hub before leaving.</summary>
        public bool Store { get; }
        /// <summary>Freeze and disconnect every player.</summary>
        public bool Kick { get; }
        /// <summary>May new enters and redeems still be accepted?</summary>
        public bool AcceptNew { get; }
        /// <summary>Does the process end?</summary>
        public bool Exit { get; }
        /// <summary>The exit code when <see cref="Exit"/> (-1 otherwise).</summary>
        public int ExitCode { get; }
        /// <summary>Arm the watchdog that ends the process by itself after <see cref="WatchdogMs"/> (a hung main thread never reaches a normal quit).</summary>
        public bool Watchdog { get; }
        /// <summary>The watchdog's delay (0 without a watchdog): short after a fence, the drain deadline for a drain.</summary>
        public int WatchdogMs { get; }
        /// <summary>The node should (keep) reconnect(ing) to the hub.</summary>
        public bool Reconnect { get; }
        /// <summary>The plan cannot run until the link is up (a drain with the link down): the agent applies it again after the next Welcome.</summary>
        public bool DeferUntilLink { get; }

        internal ShutdownPlan(ShutdownReason reason, bool store, bool kick, bool acceptNew, bool exit, int exitCode, bool watchdog, int watchdogMs, bool reconnect, bool defer)
        {
            Reason = reason;
            Store = store;
            Kick = kick;
            AcceptNew = acceptNew;
            Exit = exit;
            ExitCode = exitCode;
            Watchdog = watchdog;
            WatchdogMs = watchdogMs;
            Reconnect = reconnect;
            DeferUntilLink = defer;
        }

        public override string ToString() => Reason + ": store=" + Store + " kick=" + Kick + " acceptNew=" + AcceptNew + " exit=" + (Exit ? ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) : "no") + " watchdog=" + (Watchdog ? WatchdogMs.ToString(System.Globalization.CultureInfo.InvariantCulture) : "no") + " reconnect=" + Reconnect + (DeferUntilLink ? " (deferred until the link is up)" : "");
    }

    /// <summary>
    /// The shutdown plans. There is ONE table of what a node does: <see cref="NodeExitPolicy"/> (the node agent's). This class only adds what depends on the state of the link (a drain with the link down is deferred, a stopping hub is no
    /// reason to accept players while the link is down) and the deployment's choice that maintenance drains; every other field is read from that table, so the two can never disagree (a test pins it).
    /// <para>Threading: pure and stateless; any thread.</para>
    /// </summary>
    public static class NodeLifecycle
    {
        /// <summary>How long after a fence the watchdog ends the process by itself (the plan's value; the quit normally comes first). Equal to <see cref="NodeExitPolicy.DefaultFenceWatchdogMs"/>.</summary>
        public const int WatchdogMs = NodeExitPolicy.DefaultFenceWatchdogMs;

        public static ShutdownPlan For(ShutdownReason reason, bool linkUp, bool maintenanceDrains = false)
        {
            NodeExitTrigger trigger = reason == ShutdownReason.Maintenance && maintenanceDrains ? NodeExitTrigger.DrainRequested : NodeExitPolicy.TriggerFor(reason);
            if (trigger == NodeExitTrigger.None)
            {
                // an unknown reason (a newer hub): the safe direction is to stop taking players and keep what we have
                return new ShutdownPlan(reason, store: false, kick: false, acceptNew: false, exit: false, exitCode: -1, watchdog: false, watchdogMs: 0, reconnect: !linkUp, defer: false);
            }
            NodeExitPlan basis = NodeExitPolicy.For(trigger);
            if (trigger == NodeExitTrigger.DrainRequested && !linkUp)
            {
                // nothing can be stored or released over a dead link: the drain waits for the link (the latch "no new players" holds)
                return new ShutdownPlan(reason, store: false, kick: false, acceptNew: false, exit: false, exitCode: -1, watchdog: false, watchdogMs: 0, reconnect: true, defer: true);
            }
            bool acceptNew = trigger == NodeExitTrigger.HubStopping ? basis.AcceptNewPlayers && linkUp : basis.AcceptNewPlayers;
            return new ShutdownPlan(reason, basis.StoreAndRelease, basis.KickPlayers, acceptNew, basis.Exit, basis.Exit ? basis.ExitCode : -1, basis.Watchdog, basis.Watchdog ? basis.WatchdogMs : 0, basis.Reconnect, defer: false);
        }
    }
}
#endif
