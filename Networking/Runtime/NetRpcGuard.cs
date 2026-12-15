#if FISHNET
using System;
using System.Diagnostics;
using FishNet.Connection;
using FishNet.Object;
using GameNet.Security;
using Debug = UnityEngine.Debug;

namespace GameNet
{
    /// <summary>A client-callable server call, defined once as a static field next to its handler: <c>private static readonly RpcId TradeOffer = NetRpcGuard.Define("trade.offer", burst: 4, perSecond: 2);</c></summary>
    public readonly struct RpcId
    {
        internal readonly RpcDefinition Definition;

        internal RpcId(RpcDefinition definition)
        {
            Definition = definition;
        }

        public string Id => Definition != null ? Definition.Id : "";
    }

    /// <summary>
    /// THE gate of every client-callable server handler (every method marked <c>[ServerRpc]</c>): the first statement of the handler is
    /// <c>if (!NetRpcGuard.Enter(conn, MyRpcId)) return;</c>. It refuses, before the handler does anything:
    /// <list type="number">
    /// <item>a connection that has not logged in (a stranger holding a socket open may call NOTHING of the game, except the login relay's own calls);</item>
    /// <item>a payload larger than the call allows (when the handler passes its size);</item>
    /// <item>a connection calling faster than the call's rate (honest stalls and bursts are fine; sustained excess collects strikes);</item>
    /// <item>and kicks a connection that keeps abusing it.</item>
    /// </list>
    /// The limits live in one place (<see cref="RpcGuardCore"/>, tested in the container), use a monotonic clock, keep per-connection state in a table that cannot grow without bound, and never
    /// reset themselves. <c>Tools~/rpc_lint.py</c> and the build check (Tools &gt; SimpleMovements &gt; Network &gt; Security) fail when a handler skips it, so a new RPC cannot ship unguarded.
    /// The mode (<see cref="RpcGuardMode"/>) comes from the Security Settings: Enforce by default; Report Only counts what would be dropped while the limits are calibrated with a load test.
    /// <para><b>What it does not cover.</b> It gates the methods marked <c>[ServerRpc]</c>, which is every call a client can make by name. Fish-Net has one more client-to-server path that is not an RPC: the prediction input
    /// (<c>[Replicate]</c>, today only <c>NetPlayerMovement.PerformReplicate</c>). Only the owner of a spawned player can feed it, Fish-Net's own per-object queue bounds it (the Prediction Manager's limit on the replicates the server queues per
    /// client, "Maximum Server Replicates" in recent Fish-Net versions: check it in yours and keep it small) and the input is sanitised before it is used; the login gate and the output budget do not apply to it. <c>rpc_lint.py</c> and the build check flag every <c>[Replicate]</c> and <c>RegisterBroadcast</c>
    /// that is not marked <c>// rpc-guard-ok: reason</c>, so each stays a conscious decision.</para>
    /// </summary>
    public static class NetRpcGuard
    {
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static RpcGuardCore core;
        private static bool configured;
        private static IDisposable stopHandle;
        private static GameNet.Diagnostics.IMetrics metrics = GameNet.Diagnostics.NullMetrics.Instance;

        /// <summary>
        /// Where the guard counts (the telemetry module installs a registry). Assigning it moves the counters of every call already defined to the new registry (the guard is made by the first call that is defined, long
        /// before telemetry starts); what was counted before the assignment is not recorded anywhere.
        /// </summary>
        public static GameNet.Diagnostics.IMetrics Metrics
        {
            get => metrics;
            set
            {
                metrics = value ?? GameNet.Diagnostics.NullMetrics.Instance;
                if (core != null)
                    core.SetMetrics(metrics);
            }
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            // Definitions made by static fields live as long as their types (without a domain reload the fields are not initialised again): they stay, the settings are read again and every connection's state is
            // dropped - connection ids start from the beginning in a new play session, and a strike score must not be inherited by whoever gets an old id.
            configured = false;
            if (stopHandle != null)
            {
                stopHandle.Dispose();
                stopHandle = null;
            }
            if (core != null)
                core.ForgetAll();
        }

        /// <summary>
        /// The guard owns no thread, socket or timer, but its state (every connection's strikes and budgets) must not survive a play session: it is registered with the service host so that quitting, leaving play mode and an
        /// assembly reload drop it, like everything else that is started (<see cref="GameNet.ServiceHost"/>).
        /// </summary>
        private static bool ReleaseForHost()
        {
            stopHandle = null;
            configured = false;
            if (core != null)
                core.ForgetAll();
            return true;
        }

        /// <summary>
        /// The guard behind the static API (tests and status pages). Creating it touches no Unity API: <see cref="Define"/> runs from static field initialisers, which Unity may execute while a scene is being
        /// loaded, where loading an asset is forbidden. The Security Settings are read later, on the first call that arrives (<see cref="Enter"/>).
        /// </summary>
        public static RpcGuardCore Core
        {
            get
            {
                if (core == null)
                    core = new RpcGuardCore(() => Clock.ElapsedMilliseconds, new RpcGuardOptions(), metrics, UnityLogSink.Instance);
                return core;
            }
        }

        private static void Configure()
        {
            if (configured)
                return;
            configured = true;
            if (stopHandle == null)
                stopHandle = GameNet.ServiceHost.Register("rpc-guard", ReleaseForHost, bounded: false);
            SecuritySettings s = SecuritySettings.Active;
            Core.Mode = s.rpcGuardMode;
            Core.KickScore = s.rpcKickScore;
            Core.RateStrikes = s.rpcKickOnRate;
        }

        /// <summary>
        /// Defines a call. <paramref name="burst"/> calls may come at once, <paramref name="perSecond"/> in the long run. Pick them from how often an honest client really sends it (about three to five times
        /// the busiest honest rate); the load-test tools report what real players do. <paramref name="requiresLogin"/> is false only for the login relay.
        /// </summary>
        public static RpcId Define(string id, double burst = 8, double perSecond = 4, double strikeOnDeny = 0.25, bool requiresLogin = true, int maxPayloadBytes = 0)
        {
            return new RpcId(Core.Define(id, burst, perSecond, strikeOnDeny, requiresLogin, maxPayloadBytes));
        }

        /// <summary>
        /// Call first in a handler. <paramref name="conn"/> is the connection Fish-Net filled in for the call (a client cannot choose it); false = do nothing and return.
        /// <paramref name="payloadBytes"/> is the size of the call's biggest argument when it has a variable one (a string, an array), else 0.
        /// </summary>
        public static bool Enter(NetworkConnection conn, RpcId rpc, int payloadBytes = 0)
        {
            if (conn == null || !conn.IsActive || rpc.Definition == null)
                return false;
            Configure();
            bool loggedIn = PersistenceHooks.MayEnterWorld(conn.ClientId);
            switch (Core.Enter(conn.ClientId, rpc.Definition, loggedIn, payloadBytes))
            {
                case RpcVerdict.Allow:
                    return true;
                case RpcVerdict.Kick:
                    Debug.LogWarning("[Security] Disconnecting client " + conn.ClientId + ": it keeps abusing the server call '" + rpc.Id + "'.");
                    conn.Disconnect(true);
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>For owner-only calls that have no connection parameter: the connection is the owner of <paramref name="behaviour"/>.</summary>
        public static bool Enter(NetworkBehaviour behaviour, NetworkConnection conn, RpcId rpc, int payloadBytes = 0)
        {
            return Enter(conn ?? (behaviour != null ? behaviour.Owner : null), rpc, payloadBytes);
        }

        /// <summary>One line for the server's status log, or null while the guard has nothing to report (nothing dropped, nothing that Report Only would have dropped, nobody kicked).</summary>
        public static string StatusLine()
        {
            RpcGuardCore c = core;
            if (c == null)
                return null;
            long allowed = 0, dropped = 0, would = 0;
            foreach (RpcDefinition d in c.Definitions)
            {
                allowed += d.Allowed;
                dropped += d.Dropped;
                would += d.WouldDrop;
            }
            long kicks = c.Kicks;
            if (dropped == 0 && would == 0 && kicks == 0)
                return null;
            return "[Net] Call guard (" + c.Mode + "): " + allowed + " calls allowed, " + dropped + " dropped" + (would > 0 ? " (" + would + " that Enforce would drop, in Report Only)" : "") + ", " + kicks + " connection(s) kicked.";
        }

        /// <summary>A connection left: its limiter state is released.</summary>
        public static void Forget(NetworkConnection conn)
        {
            if (conn != null && core != null)
                core.Forget(conn.ClientId);
        }
    }
}
#endif
