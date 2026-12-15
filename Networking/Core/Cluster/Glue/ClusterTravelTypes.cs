#if SM_CLUSTER
using System;

namespace GameNet.Cluster
{
    public enum TravelKind
    {
        /// <summary>Inside this process: no hub involved (a city to world hop, the next floor of a run).</summary>
        Local = 0,
        /// <summary>To another process: the redirect saga.</summary>
        Remote,
        /// <summary>Not possible here: show <see cref="TravelDecision.Text"/>.</summary>
        Refuse,
    }

    /// <summary>Why a player object is removed. A despawn NEVER saves: what was stored is what the hub holds.</summary>
    public enum DespawnReason
    {
        /// <summary>The character was handed to another node (accepted).</summary>
        Moved = 0,
        Left,
        Fenced,
        Kicked,
    }

    public enum RunCloseReason
    {
        Completed = 0,
        Empty,
        Expired,
        Operator,
        Fenced,
    }

    /// <summary>
    /// Where a player wants to go: the realm they are in and the one they want (<c>city</c>, <c>world</c>, <c>dungeon:</c> + run id, or the bare word <c>dungeon</c> for a run that is not allocated yet).
    /// <para>Threading: a plain value; copy freely.</para>
    /// </summary>
    public struct TravelIntent
    {
        public string FromRealm;
        public string ToRealm;
        /// <summary>The run id when it is known apart from <see cref="ToRealm"/> (a party member follows its leader's run).</summary>
        public string RunId;
        /// <summary>The traveller is a party MEMBER that follows a leader: it never starts a run of its own, it arrives with the leader's run id.</summary>
        public bool IsPartyMember;

        public TravelIntent(string from, string to, string runId = "", bool isPartyMember = false)
        {
            FromRealm = from;
            ToRealm = to;
            RunId = runId ?? "";
            IsPartyMember = isPartyMember;
        }
    }

    /// <summary>
    /// What <see cref="ClusterRealmRouter.Decide"/> answers.
    /// <para>Threading: immutable; any thread.</para>
    /// </summary>
    public sealed class TravelDecision
    {
        public TravelKind Kind { get; }
        /// <summary>For Remote: the role of the node that takes the character (City or Dungeon).</summary>
        public NodeRole DestRole { get; }
        /// <summary>For a Remote travel to a run: the run id (empty when it still has to be allocated, or when the destination is the city).</summary>
        public string RunId { get; }
        /// <summary>For Refuse: the text to show (never contains an id or a secret).</summary>
        public string Text { get; }

        private TravelDecision(TravelKind kind, NodeRole role, string runId, string text)
        {
            Kind = kind;
            DestRole = role;
            RunId = runId ?? "";
            Text = text ?? "";
        }

        public static TravelDecision Local() => new TravelDecision(TravelKind.Local, NodeRole.None, "", "");
        public static TravelDecision Remote(NodeRole role, string runId = "") => new TravelDecision(TravelKind.Remote, role, runId, "");
        public static TravelDecision Refuse(string text) => new TravelDecision(TravelKind.Refuse, NodeRole.None, "", text);

        public override string ToString() => Kind + (Kind == TravelKind.Remote ? " " + NodeRoles.Name(DestRole) : "") + (Text.Length > 0 ? ": " + Text : "");
    }

    /// <summary>
    /// What the saga needs to start a remote travel: the destination role, a run (for a dungeon: allocated by the hub already, see <see cref="IRunAllocator"/>), the arrival realm and an optional hand-off hint.
    /// <para>Threading: plain data, built by the caller and read by one saga on the main thread.</para>
    /// </summary>
    public sealed class RemoteTravelRequest
    {
        public NodeRole DestRole;
        /// <summary>The realm the character arrives in: <c>city</c>, <c>world</c> (the city node decides on arrival) or <c>dungeon:</c> + run id.</summary>
        public string DestRealm = "";
        /// <summary>The key of the preset catalog (the run's mode) the portal resolved: used to ALLOCATE the run, not by the saga.</summary>
        public string PresetKey = "";
        /// <summary>The portal's share key (the idempotency key of the allocation), used to allocate, not by the saga.</summary>
        public string ShareKey = "";
        /// <summary>The hub's run id for a dungeon destination.</summary>
        public string RunId = "";
        /// <summary>What the destination needs to place the character (return pose, cycle, how the run ended).</summary>
        public TravelHint Hint;
        /// <summary>A short reason for the log (never shown to players, never a secret).</summary>
        public string Reason = "";
        /// <summary>The text the player sees while the redirect is under way (optional).</summary>
        public string PlayerText = "";

        /// <summary>Is this request one the saga may start? Pure; <paramref name="why"/> is a fixed phrase.</summary>
        public bool Validate(out string why)
        {
            why = "";
            if (DestRole != NodeRole.City && DestRole != NodeRole.Dungeon)
            {
                why = "the destination role is not a node role";
                return false;
            }
            if (DestRole == NodeRole.Dungeon)
            {
                if (!RealmRoute.IsRunId(RunId))
                {
                    why = "a dungeon destination needs the hub's run id";
                    return false;
                }
                if (DestRealm.Length > 0 && DestRealm != RealmRoute.DungeonRealm(RunId))
                {
                    why = "the destination realm does not name the run";
                    return false;
                }
            }
            else
            {
                if (RunId.Length != 0)
                {
                    why = "a city destination has no run";
                    return false;
                }
                if (DestRealm.Length > 0 && DestRealm != RealmRoute.City && DestRealm != RealmRoute.World)
                {
                    why = "the destination realm is not a city realm";
                    return false;
                }
            }
            return true;
        }
    }
}
#endif
