using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>
    /// The uniqueness key of a CHARACTER name. Two names with the same key cannot both exist among living characters, so "Maria", "MARIA", "Mar\u00EDa", "M\u0430ria" (with a Cyrillic a) and "M0ria" (a zero)
    /// are one name where a person would take them for the same.
    /// <para>The key is the SKELETON of the Security v2 work (<see cref="NameSkeleton.Of"/>, algorithm <see cref="NameSkeletonAlgorithmId"/>). The earlier INTERIM function
    /// (<see cref="InterimSkeleton"/>, <see cref="InterimAlgorithmId"/>) is kept so that databases whose keys it made can be recognised and re-keyed: a database remembers which algorithm made
    /// its keys (<see cref="MetaKeys.NameKeyAlgo"/>); opened with another one it says so in its log and in <c>Verify</c>, and the migrator's re-key step recomputes them and reports the names
    /// that now collide instead of failing. Both are assigned through <see cref="Skeleton"/> and <see cref="AlgorithmId"/> together (<see cref="Use"/>).</para>
    /// </summary>
    public static class NameKeys
    {
        /// <summary>Names the function in use; stored in the database next to the keys it made.</summary>
        public static string AlgorithmId = NameSkeletonAlgorithmId;

        /// <summary>The id of the Security v2 skeleton (<see cref="NameSkeleton.Of"/>).</summary>
        public const string NameSkeletonAlgorithmId = "name-skeleton-1";

        /// <summary>The id of the interim function this code used before the Security v2 skeleton existed.</summary>
        public const string InterimAlgorithmId = "interim-skeleton-1";

        /// <summary>The key function (see the class summary). Never null; never throws.</summary>
        public static Func<string, string> Skeleton = NameSkeleton.Of;

        /// <summary>Switches the key function and its id together (before any database is opened).</summary>
        public static void Use(string algorithmId, Func<string, string> skeleton)
        {
            AlgorithmId = string.IsNullOrEmpty(algorithmId) ? NameSkeletonAlgorithmId : algorithmId;
            Skeleton = skeleton ?? NameSkeleton.Of;
        }

        /// <summary>The uniqueness key of a character name ("" for a blank name).</summary>
        public static string ForCharacter(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "";
            try
            {
                Func<string, string> f = Skeleton ?? NameSkeleton.Of;
                return f(name) ?? "";
            }
            catch (Exception)
            {
                return NameRules.Key(name);
            }
        }

        private static readonly Dictionary<char, string> Confusables = BuildConfusables();

        private static Dictionary<char, string> BuildConfusables()
        {
            var d = new Dictionary<char, string>();
            void Add(int codePoint, string latin) => d[(char)codePoint] = latin;
            // Cyrillic (both cases where the shapes agree; capitals only where only the capital looks like the Latin letter)
            Add(0x0410, "a"); Add(0x0430, "a"); Add(0x0412, "b"); Add(0x0415, "e"); Add(0x0435, "e"); Add(0x041A, "k"); Add(0x043A, "k");
            Add(0x041C, "m"); Add(0x041D, "h"); Add(0x041E, "o"); Add(0x043E, "o"); Add(0x0420, "p"); Add(0x0440, "p"); Add(0x0421, "c"); Add(0x0441, "c");
            Add(0x0422, "t"); Add(0x0423, "y"); Add(0x0443, "y"); Add(0x0425, "x"); Add(0x0445, "x"); Add(0x0406, "i"); Add(0x0456, "i");
            Add(0x0408, "j"); Add(0x0458, "j"); Add(0x0405, "s"); Add(0x0455, "s"); Add(0x04BA, "h"); Add(0x04BB, "h"); Add(0x0501, "d"); Add(0x051B, "q"); Add(0x051D, "w");
            // Greek
            Add(0x0391, "a"); Add(0x03B1, "a"); Add(0x0392, "b"); Add(0x0395, "e"); Add(0x0396, "z"); Add(0x0397, "h"); Add(0x0399, "i"); Add(0x03B9, "i");
            Add(0x039A, "k"); Add(0x03BA, "k"); Add(0x039C, "m"); Add(0x039D, "n"); Add(0x03BD, "v"); Add(0x039F, "o"); Add(0x03BF, "o"); Add(0x03A1, "p");
            Add(0x03C1, "p"); Add(0x03A4, "t"); Add(0x03A5, "y"); Add(0x03C5, "u"); Add(0x03A7, "x"); Add(0x03C7, "x"); Add(0x03C9, "w");
            // Latin letters that carry a stroke instead of an accent (NFD does not take those apart) and ligatures
            Add(0x0131, "i"); Add(0x0142, "l"); Add(0x0141, "l"); Add(0x0111, "d"); Add(0x0110, "d"); Add(0x00F8, "o"); Add(0x00D8, "o");
            Add(0x0127, "h"); Add(0x0126, "h"); Add(0x00DF, "ss"); Add(0x00E6, "ae"); Add(0x00C6, "ae"); Add(0x0153, "oe"); Add(0x0152, "oe");
            return d;
        }

        /// <summary>The interim skeleton (see the class summary). Deterministic, idempotent, never throws.</summary>
        public static string InterimSkeleton(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "";
            string s = name.Trim();
            try { s = s.Normalize(NormalizationForm.FormKC); } catch (Exception) { /* no normalisation tables on this runtime: carry on without */ }
            // decompose FIRST and drop the marks, so a precomposed look-alike with an accent (Greek omicron with tonos) reaches the confusable table as its bare letter: the order
            // "map, then strip" left such a letter unmapped and made the key of a key differ from the key (not idempotent)
            try { s = s.Normalize(NormalizationForm.FormD); } catch (Exception) { }
            var sb = new StringBuilder(s.Length + 4);
            foreach (char ch in s)
            {
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.SpacingCombiningMark || category == UnicodeCategory.EnclosingMark)
                    continue;
                if (Confusables.TryGetValue(ch, out string replacement))
                    sb.Append(replacement);
                else
                    sb.Append(ch);
            }
            string mapped = sb.ToString();
            sb.Clear();
            bool space = false;
            foreach (char ch in mapped)
            {
                if (char.IsWhiteSpace(ch))
                {
                    space = true;
                    continue;
                }
                if (space && sb.Length > 0)
                    sb.Append(' ');
                space = false;
                if (ch == '0') sb.Append('o');
                else if (ch == '1') sb.Append('l');
                else sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Plans the recomputation of character name keys (the migration, and any later change of the key function): a pure function over what the database holds, so every provider
    /// plans the same way. The character created FIRST keeps the skeleton key; a later one whose skeleton is the same keeps the key it had (or, if that is taken, a quarantine key
    /// of its own) and is REPORTED - nothing is lost, nothing is renamed, nothing fails.
    /// </summary>
    public static class NameKeyPlanner
    {
        public sealed class Entry
        {
            public string Id = "";
            public string Name = "";
            /// <summary>The key it has now.</summary>
            public string OldKey = "";
            public long CreatedMs;
            public bool Deleted;
        }

        public sealed class Plan
        {
            /// <summary>Character id -> the key it gets (every entry is in it).</summary>
            public readonly Dictionary<string, string> NewKeys = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly List<NameCollision> Collisions = new List<NameCollision>();
        }

        public static Plan Make(IEnumerable<Entry> entries, Func<string, string> keyOf)
        {
            var plan = new Plan();
            var order = new List<Entry>(entries);
            order.Sort((a, b) => a.CreatedMs != b.CreatedMs ? a.CreatedMs.CompareTo(b.CreatedMs) : string.CompareOrdinal(a.Id, b.Id));
            var owner = new Dictionary<string, Entry>(StringComparer.Ordinal);
            var losers = new List<Entry>();
            foreach (Entry e in order)
            {
                string key = keyOf != null ? keyOf(e.Name) : NameKeys.ForCharacter(e.Name);
                if (string.IsNullOrEmpty(key))
                    key = NameRules.Key(e.Name);
                if (e.Deleted)
                {
                    plan.NewKeys[e.Id] = key; // a deleted character's key is not unique-checked: its name is free
                    continue;
                }
                if (owner.TryGetValue(key, out Entry winner))
                {
                    plan.Collisions.Add(new NameCollision { CharacterId = e.Id, Name = e.Name, SkeletonKey = key, WinnerId = winner.Id, WinnerName = winner.Name });
                    losers.Add(e);
                    continue;
                }
                plan.NewKeys[e.Id] = key;
                owner[key] = e;
            }
            for (int i = 0; i < losers.Count; i++)
            {
                Entry e = losers[i];
                string kept = e.OldKey;
                if (string.IsNullOrEmpty(kept) || owner.ContainsKey(kept))
                    kept = "~" + e.Id; // a key no real name reduces to
                plan.NewKeys[e.Id] = kept;
                owner[kept] = e;
                plan.Collisions[i].KeptKey = kept;
            }
            return plan;
        }
    }
}
