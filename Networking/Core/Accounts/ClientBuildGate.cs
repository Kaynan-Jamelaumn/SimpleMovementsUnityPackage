using System;
using System.Collections.Generic;
using System.Text;

namespace GameNet.Accounts
{
    /// <summary>
    /// Which builds of the game a server lets log in. A new build of the game changes things an older one cannot know: items, abilities, the network objects, the rules. An older game that logs in anyway sees missing
    /// items and wrong prices and sends requests the server refuses, and the player blames the server. With this gate on, the server says so at the login, in words: "this game is version 1.3.0; the server accepts 1.4.0".
    /// <para><b>How it travels.</b> The server's feature announcement (<see cref="AccountCodec.ServerFeatures"/>) carries the bit <see cref="AccountCodec.ServerFeatureBuildCheck"/>; a client that sees it sends its build at once
    /// (<see cref="AccountCodec.ClientBuild"/>: a ping with the reserved nonce <see cref="BuildNonce"/> and the text behind it, so the cluster's role table, which already lets every client ping, needs no change). A client of a
    /// build older than this feature never sends one: the server treats that as "an older game" and refuses its login with a text the older client already shows (the text of a failed login).</para>
    /// <para><b>What is checked.</b> A password login, a registration and a resume. Not the dev login (the host's own client, the same project by definition) and not the hand-off between the servers of a cluster (the
    /// client brings a one-time secret it was given moments ago, after it passed the check at its login).</para>
    /// <para><b>What it is not.</b> The build text is written by the client: a modified client can claim any build it likes. The gate stops honest players with an old game from logging in to a world their game does not
    /// understand; it is not an anti-cheat measure, and nothing about it is secret.</para>
    /// <para>Plain C#: the rules below are tested in a container.</para>
    /// </summary>
    public static class ClientBuildGate
    {
        /// <summary>The longest build text: enough for "1.12.3-beta.4+build.20261212" and the like.</summary>
        public const int MaxBuildChars = 40;

        /// <summary>The most builds one server accepts at the same time (a release and its hotfixes during a rollout).</summary>
        public const int MaxAccepted = 16;

        /// <summary>The nonce of the ping that carries the client's build ("SMB1"). A keep-alive ping counts up from one and never reaches it.</summary>
        public const uint BuildNonce = 0x534D4231;

        /// <summary>
        /// The build as the server compares it: printable ASCII only (anything else is dropped), no spaces at either end, at most <see cref="MaxBuildChars"/> characters. "" when nothing is left.
        /// Unity's Application.version is a free text field: a build named with an accent or a stray newline still compares the same on both sides.
        /// </summary>
        public static string Clean(string build)
        {
            if (string.IsNullOrEmpty(build))
                return "";
            var sb = new StringBuilder(Math.Min(build.Length, MaxBuildChars));
            foreach (char c in build)
                if (c >= ' ' && c <= '~')
                    sb.Append(c);
            string s = sb.ToString().Trim();
            return s.Length > MaxBuildChars ? s.Substring(0, MaxBuildChars).TrimEnd() : s;
        }

        /// <summary>
        /// The builds an operator wrote ("1.4.0", or several: "1.4.0, 1.4.1"): split at commas, semicolons and line breaks, each cleaned, empty ones and repeats dropped, at most <see cref="MaxAccepted"/>.
        /// An empty result means the gate is off: every build may log in (the default, so a project runs with no setup).
        /// </summary>
        public static List<string> ParseAccepted(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
                return list;
            foreach (string part in text.Split(',', ';', '\n', '\r'))
            {
                string b = Clean(part);
                if (b.Length == 0 || list.Contains(b))
                    continue;
                list.Add(b);
                if (list.Count >= MaxAccepted)
                    break;
            }
            return list;
        }

        /// <summary>True when the gate is on (<paramref name="accepted"/> holds at least one build).</summary>
        public static bool IsOn(IReadOnlyCollection<string> accepted) => accepted != null && accepted.Count > 0;

        /// <summary>
        /// May a client of <paramref name="clientBuild"/> log in? Always when the gate is off. Otherwise only an exact (ordinal) match of the cleaned build: "1.4" is not "1.4.0", and a client that sent no build
        /// (an older game) is refused.
        /// </summary>
        public static bool Admits(IReadOnlyCollection<string> accepted, string clientBuild)
        {
            if (!IsOn(accepted))
                return true;
            string b = Clean(clientBuild);
            if (b.Length == 0)
                return false;
            foreach (string a in accepted)
                if (string.Equals(a, b, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>
        /// What the player reads when the login is refused: the two versions, and what to do. It never says which side is newer (the server cannot know whether "1.10" comes after "1.9" in the operator's scheme), so it
        /// names both remedies. Fits the account protocol's message limit.
        /// </summary>
        public static string RefusalText(IReadOnlyList<string> accepted, string clientBuild)
        {
            string wanted = Wanted(accepted);
            string b = Clean(clientBuild);
            string text = b.Length == 0
                ? "This game is older than the server: the server accepts version " + wanted + ". Update the game to play here."
                : "This game is version " + b + " and the server accepts " + wanted + ". Update the game (or, if yours is the newer one, wait until the server is updated).";
            return text.Length <= AccountLimits.Message ? text : text.Substring(0, AccountLimits.Message);
        }

        /// <summary>"1.4.0", "1.4.0 or 1.4.1", "1.4.0, 1.4.1 or 1.4.2", at most three named.</summary>
        private static string Wanted(IReadOnlyList<string> accepted)
        {
            if (accepted == null || accepted.Count == 0)
                return "(any)";
            int n = Math.Min(3, accepted.Count);
            var sb = new StringBuilder();
            for (int i = 0; i < n; i++)
            {
                if (i > 0)
                    sb.Append(i == n - 1 && accepted.Count <= 3 ? " or " : ", ");
                sb.Append(accepted[i]);
            }
            if (accepted.Count > 3)
                sb.Append(" or another listed build");
            return sb.ToString();
        }
    }
}
