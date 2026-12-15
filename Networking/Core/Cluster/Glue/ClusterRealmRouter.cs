#if SM_CLUSTER
using System;

namespace GameNet.Cluster
{
    /// <summary>
    /// Decides where a travel is served. The table (a city node hosts the city and the open world; a dungeon node hosts only the runs it has booked; a single process hosts everything):
    /// <code>
    /// role     to city/world           to dungeon:RUN                  to dungeon (not allocated)
    /// single   Local                   Local                           Local
    /// city     Local                   Remote(dungeon, RUN)            Remote(dungeon)  (allocate, then travel)
    /// dungeon  Remote(city)            Local if booked, else Refuse    Refuse (only a city allocates)
    /// zone     Refuse                  Refuse                          Refuse           (deferred)
    /// </code>
    /// Malformed realm ids are refused, never guessed. The property the tests hold: <see cref="Decide"/> never answers Local for a realm <see cref="IsLocalRealm"/> says this role cannot host.
    /// <para>Threading: main thread (the run lookup it is given is the run table's). It holds no state of its own.</para>
    /// </summary>
    public sealed class ClusterRealmRouter
    {
        public const string TextInvalid = "That destination is not valid.";
        public const string TextNotHere = "That place is not reachable from here.";
        public const string TextFollowLeader = "Join your party's run through its leader.";
        public const string TextUnsupported = "This server cannot send you there.";

        private readonly NodeRole role;
        private readonly Func<string, bool> hostsRun;

        /// <param name="role"><see cref="NodeRole.None"/> = single process.</param>
        /// <param name="hostsRun">For a dungeon node: does this node host (have booked and not closed) the run? Null = none.</param>
        public ClusterRealmRouter(NodeRole role, Func<string, bool> hostsRun = null)
        {
            this.role = role;
            this.hostsRun = hostsRun ?? (_ => false);
        }

        public NodeRole Role => role;

        /// <summary>The lease realm of a run (<c>dungeon:</c> + the hub's run id), null for a malformed id.</summary>
        public static string DungeonRealm(string runId) => RealmRoute.DungeonRealm(runId);

        public static bool TryParseRunId(string realm, out string runId) => RealmRoute.TryParseRunId(realm, out runId);

        /// <summary>Can THIS process host a character that is in this realm (the realm is served here)?</summary>
        public bool IsLocalRealm(string realmId)
        {
            RealmRouteKind kind = RealmRoute.Classify(realmId);
            switch (role)
            {
                case NodeRole.None:
                    return kind == RealmRouteKind.City || kind == RealmRouteKind.World || kind == RealmRouteKind.DungeonRun || kind == RealmRouteKind.DungeonAny;   // a single process hosts the bare word too (Decide answers Local for it)
                case NodeRole.City:
                    return kind == RealmRouteKind.City || kind == RealmRouteKind.World;
                case NodeRole.Dungeon:
                    return kind == RealmRouteKind.DungeonRun && RealmRoute.TryParseRunId(realmId, out string id) && SafeHosts(id);
                default:
                    return false;
            }
        }

        private bool SafeHosts(string runId)
        {
            try { return hostsRun(runId); }
            catch (Exception) { return false; } // a lookup that throws hosts nothing
        }

        /// <summary>Where does this travel go? Never throws; never answers Local for a realm this role cannot host.</summary>
        public TravelDecision Decide(TravelIntent i)
        {
            RealmRouteKind from = RealmRoute.Classify(i.FromRealm);
            RealmRouteKind to = RealmRoute.Classify(i.ToRealm);
            string runId = i.RunId ?? "";
            if (from == RealmRouteKind.Invalid || from == RealmRouteKind.DungeonAny || to == RealmRouteKind.Invalid)
                return TravelDecision.Refuse(TextInvalid);
            if (runId.Length != 0 && !RealmRoute.IsRunId(runId))
                return TravelDecision.Refuse(TextInvalid);
            string toRun = "";
            if (to == RealmRouteKind.DungeonRun)
            {
                RealmRoute.TryParseRunId(i.ToRealm, out toRun);
                if (runId.Length != 0 && !string.Equals(runId, toRun, StringComparison.Ordinal))
                    return TravelDecision.Refuse(TextInvalid); // two different runs named at once
            }
            bool toDungeon = to == RealmRouteKind.DungeonRun || to == RealmRouteKind.DungeonAny;
            string effectiveRun = toRun.Length != 0 ? toRun : runId;
            if (toDungeon && to == RealmRouteKind.DungeonAny && effectiveRun.Length != 0)
                to = RealmRouteKind.DungeonRun; // the run id came apart from the realm

            switch (role)
            {
                case NodeRole.None:
                    return TravelDecision.Local();
                case NodeRole.City:
                    if (!toDungeon)
                        return from == RealmRouteKind.DungeonRun ? TravelDecision.Refuse(TextNotHere) : TravelDecision.Local();
                    if (from == RealmRouteKind.DungeonRun)
                        return TravelDecision.Refuse(TextNotHere); // a city node never hosts a run: nobody is "in" one here
                    if (i.IsPartyMember && effectiveRun.Length == 0)
                        return TravelDecision.Refuse(TextFollowLeader);
                    return TravelDecision.Remote(NodeRole.Dungeon, effectiveRun);
                case NodeRole.Dungeon:
                    if (!toDungeon)
                        return TravelDecision.Remote(NodeRole.City); // the World-versus-City decision runs on the city on arrival
                    if (to == RealmRouteKind.DungeonRun && SafeHosts(effectiveRun))
                        return TravelDecision.Local(); // the next floor of a run this node hosts
                    return TravelDecision.Refuse(TextNotHere);
                default:
                    return TravelDecision.Refuse(TextUnsupported);
            }
        }
    }
}
#endif
