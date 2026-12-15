#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// What <c>PrepareRun</c> tells a dungeon node: the hub's run id, the preset key (<see cref="Mode"/>, a key of the catalog both processes ship), the members as THIS node's pseudonyms, the run's capacity (the hub chooses it, spec O8)
    /// and how long the run may stay unopened (a duration on the node's own monotonic clock). <see cref="Validate"/> applies the wire's caps and charsets again: a node trusts the message only because it came over the authenticated hub link, but a
    /// confused hub must still not be able to put an unbounded or malformed value into the run table.
    /// <para>Threading: a plain value, built on the main thread and read-only afterwards.</para>
    /// </summary>
    public sealed class RunSpec
    {
        public string RunId = "";
        public string Mode = "";
        public IReadOnlyList<string> Members = new string[0];
        public int MaxPlayers;
        public uint ExpiresInMs;

        public RunSpec()
        {
        }

        public RunSpec(string runId, string mode, IReadOnlyList<string> members, int maxPlayers, uint expiresInMs)
        {
            RunId = runId ?? "";
            Mode = mode ?? "";
            Members = members != null ? Copy(members) : new string[0];   // a copy: a list the caller changes later must not change who may enter
            MaxPlayers = maxPlayers;
            ExpiresInMs = expiresInMs;
        }

        private static string[] Copy(IReadOnlyList<string> members)
        {
            var copy = new string[members.Count];
            for (int i = 0; i < copy.Length; i++)
                copy[i] = members[i];
            return copy;
        }

        public static RunSpec FromLink(LinkPrepareRun m)
        {
            if (m == null)
                throw new ArgumentNullException(nameof(m));
            return new RunSpec(m.RunId, m.Mode, m.Members, m.MaxPlayers, m.ExpiresInMs);
        }

        /// <summary>Is the spec within the wire's limits? <paramref name="why"/> is a fixed phrase (never an echo of the value).</summary>
        public bool Validate(out string why)
        {
            why = "";
            if (!RealmRoute.IsRunId(RunId))
            {
                why = "the run id is not valid";
                return false;
            }
            if (!Validate_Id(Mode, ClusterLimits.MaxRunKeyChars))
            {
                why = "the preset key is not valid";
                return false;
            }
            if (Members == null || Members.Count == 0 || Members.Count > ClusterLimits.MaxRunMembers)
            {
                why = "a run has 1 to " + ClusterLimits.MaxRunMembers.ToString(CultureInfo.InvariantCulture) + " members";
                return false;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string m in Members)
            {
                if (!Validate_Id(m, ClusterLimits.MaxIdChars))
                {
                    why = "a member pseudonym is not valid";
                    return false;
                }
                if (!seen.Add(m))
                {
                    why = "a member is listed twice";
                    return false;
                }
            }
            if (MaxPlayers < Members.Count || MaxPlayers > ClusterLimits.MaxRunPlayers)
            {
                why = "the capacity must be at least the members and at most " + ClusterLimits.MaxRunPlayers.ToString(CultureInfo.InvariantCulture);
                return false;
            }
            if (ExpiresInMs == 0 || ExpiresInMs > ClusterLimits.MaxDurationMs)
            {
                why = "the expiry is out of range";
                return false;
            }
            return true;
        }

        private static bool Validate_Id(string s, int max) => GameNet.Security.Validate.Id(s, max);

        /// <summary>Same run for the idempotence rule: the same preset, capacity and member SET (the order and the expiry of a repeated message do not matter).</summary>
        public bool SameRunAs(RunSpec other)
        {
            if (other == null || !string.Equals(RunId, other.RunId, StringComparison.Ordinal) || !string.Equals(Mode, other.Mode, StringComparison.Ordinal) || MaxPlayers != other.MaxPlayers)
                return false;
            if (Members.Count != other.Members.Count)
                return false;
            var set = new HashSet<string>(Members, StringComparer.Ordinal);
            foreach (string m in other.Members)
                if (!set.Contains(m))
                    return false;
            return true;
        }
    }
}
#endif
