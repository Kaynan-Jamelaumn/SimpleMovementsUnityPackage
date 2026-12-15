#if SM_CLUSTER
using System;
using System.Threading;

namespace GameNet.Cluster
{
    /// <summary>
    /// The process-wide cluster facts every hook reads: which role this process plays, whether it was fenced, whether it is draining. The ONE static of the glue (everything else is instance state that a test can build freely);
    /// <see cref="ResetForTests"/> puts it back to "single process".
    /// <para>Threading: every member is safe to read from any thread (the values are published with volatile writes; the RPC guard reads <see cref="Fenced"/> and <see cref="Draining"/> from the network thread). The setters are meant for the main thread and are idempotent.</para>
    /// </summary>
    public static class ClusterRuntime
    {
        private static ClusterLaunchOptions options = new ClusterLaunchOptions();
        private static int role;        // NodeRole as int (volatile read/write through Volatile)
        private static int fenced;
        private static int draining;

        /// <summary>The options this process was configured with (never null).</summary>
        public static ClusterLaunchOptions Options => Volatile.Read(ref options);

        /// <summary>The role (<see cref="NodeRole.None"/> = single process).</summary>
        public static NodeRole Role => (NodeRole)Volatile.Read(ref role);

        public static bool IsCluster => Role != NodeRole.None;

        /// <summary>Does this process load the City (and the open world)? Single and city: yes; a dungeon node never does.</summary>
        public static bool LoadsCity => Role != NodeRole.Dungeon && Role != NodeRole.Zone;

        /// <summary>Does this process host dungeon runs? Single (in process) and dungeon: yes; a city node never does.</summary>
        public static bool HostsRuns => Role == NodeRole.None || Role == NodeRole.Dungeon;

        /// <summary>The node was fenced or revoked: players are frozen and kicked and NOTHING may be stored (a fenced process holds no leases).</summary>
        public static bool Fenced => Volatile.Read(ref fenced) != 0;

        /// <summary>The node was told to drain (or to stop taking players): no new enters or redeems.</summary>
        public static bool Draining => Volatile.Read(ref draining) != 0;

        /// <summary>The realm name a Location capture writes: <c>city</c> on a city node, <c>dungeon</c> on a dungeon node, empty in a single process (the game names its own realms there).</summary>
        public static string CurrentRealmName
        {
            get
            {
                switch (Role)
                {
                    case NodeRole.City: return RealmRoute.City;
                    case NodeRole.Dungeon: return RealmRoute.DungeonPrefixName;
                    default: return "";
                }
            }
        }

        /// <summary>Sets the process up from its options. The options must be free of Problems (the caller refuses to start otherwise); configuring twice replaces the first. It NEVER clears <see cref="Fenced"/>: a fenced node stays fenced across a second boot step, a scene reload or a repeated mode event (only <see cref="ResetForTests"/> does).</summary>
        public static void Configure(ClusterLaunchOptions o)
        {
            if (o == null)
                throw new ArgumentNullException(nameof(o));
            Volatile.Write(ref options, o);
            Volatile.Write(ref role, (int)o.Role);
            Volatile.Write(ref draining, 0);
        }

        /// <summary>The node was fenced: from now on nothing is stored. Idempotent and never undone (the process exits).</summary>
        public static void MarkFenced() => Volatile.Write(ref fenced, 1);

        public static void SetDraining(bool value) => Volatile.Write(ref draining, value ? 1 : 0);

        /// <summary>Back to a single process with nothing fenced or draining (tests).</summary>
        public static void ResetForTests()
        {
            Volatile.Write(ref options, new ClusterLaunchOptions());
            Volatile.Write(ref role, 0);
            Volatile.Write(ref fenced, 0);
            Volatile.Write(ref draining, 0);
        }
    }
}
#endif
