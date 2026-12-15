#if SM_CLUSTER
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>What a realm string names (see <see cref="RealmRoute.Classify"/>).</summary>
    public enum RealmRouteKind
    {
        /// <summary>Not a realm this module knows (empty, too long, a bad character, a dungeon realm with a malformed run id).</summary>
        Invalid = 0,
        City,
        World,
        /// <summary>A dungeon realm that names a run: <c>dungeon:</c> + the hub's run id.</summary>
        DungeonRun,
        /// <summary>The bare word <c>dungeon</c>: "a dungeon run that is not allocated yet" (only a travel intent uses it).</summary>
        DungeonAny,
    }

    /// <summary>
    /// The realm strings of the cluster, in one place. The lease realms are <c>city</c>, <c>world</c> and <c>dungeon:</c> + the hub's run id (<see cref="RealmIds.Dungeon"/>; the hub allocates run ids as <c>run:&lt;guid&gt;</c>, so a run realm reads
    /// <c>dungeon:run:...</c>). A run id is an identifier (<see cref="Validate.Id(string,int)"/>) of at most <see cref="ClusterLimits.MaxRunIdChars"/> characters that starts with a letter or digit, so that "dungeon:" + it is a legal realm (at most 64 characters).
    /// <para>Threading: pure functions; any thread.</para>
    /// </summary>
    public static class RealmRoute
    {
        public const string City = RealmIds.City;
        public const string World = RealmIds.World;
        /// <summary>The word <c>dungeon</c> (what <see cref="ClusterRuntime.CurrentRealmName"/> says on a dungeon node).</summary>
        public const string DungeonPrefixName = "dungeon";
        /// <summary>The prefix of a run realm.</summary>
        public const string DungeonPrefix = "dungeon:";

        /// <summary>Is this a run id the wire accepts and a realm can carry?</summary>
        public static bool IsRunId(string id)
        {
            if (!Validate.Id(id, ClusterLimits.MaxRunIdChars))
                return false;
            char c = id[0];
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
        }

        /// <summary>The lease realm of a run, or null when the id is not a run id.</summary>
        public static string DungeonRealm(string runId) => IsRunId(runId) ? RealmIds.Dungeon(runId) : null;

        public static bool TryParseRunId(string realm, out string runId)
        {
            runId = "";
            if (realm == null || realm.Length <= DungeonPrefix.Length || realm.Length > ClusterLimits.MaxIdChars || !realm.StartsWith(DungeonPrefix, System.StringComparison.Ordinal))
                return false;
            string id = realm.Substring(DungeonPrefix.Length);
            if (!IsRunId(id))
                return false;
            runId = id;
            return true;
        }

        public static RealmRouteKind Classify(string realm)
        {
            if (realm == null || realm.Length == 0 || realm.Length > ClusterLimits.MaxIdChars)
                return RealmRouteKind.Invalid;
            if (realm == City)
                return RealmRouteKind.City;
            if (realm == World)
                return RealmRouteKind.World;
            if (realm == DungeonPrefixName)
                return RealmRouteKind.DungeonAny;
            return TryParseRunId(realm, out _) ? RealmRouteKind.DungeonRun : RealmRouteKind.Invalid;
        }
    }
}
#endif
