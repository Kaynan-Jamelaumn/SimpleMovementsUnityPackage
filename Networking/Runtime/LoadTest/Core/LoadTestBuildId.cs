#if SM_LOADTEST
using System;
using System.Text;

namespace GameNet.LoadTest
{
    /// <summary>
    /// The build id a load report carries and the capacity file later compares against. When the cluster code is compiled (SM_CLUSTER) it is that code's own <c>BuildId.Current</c>, so the hub, the nodes and the kit agree. Without it the rule is the same idea:
    /// the environment variable <c>SM_BUILD_ID</c> (what a build pipeline sets), else <c>v</c> + the game version, else "unversioned". The Editor menu (LoadTestMenu) repeats this rule: keep the two in step.
    /// </summary>
    public static class LoadTestBuildId
    {
        public const string EnvironmentVariable = "SM_BUILD_ID";
        public const int MaxChars = 64;

        /// <summary>
        /// The ids that name no build: "unversioned" (nothing was set) and the version strings a new Unity project starts with and that nobody bumps for a code change ("v0.1.0", "v0.1", "v1.0", "v1.0.0"). A report that carries one proves nothing about the code it was measured on,
        /// so the kit refuses to produce a usable report with it (set <c>SM_BUILD_ID</c> to something that changes with the code, for example the git commit).
        /// </summary>
        public static bool IsUsable(string id) => !string.IsNullOrWhiteSpace(id) && !IsDefaultLooking(id);

        public static bool IsDefaultLooking(string id) =>
            string.Equals(id, GameNet.Capacity.LoadReportValidator.UnversionedBuildId, StringComparison.Ordinal) || id == "v0.1.0" || id == "v0.1" || id == "v1.0" || id == "v1.0.0";

        /// <summary>The message that says why an id is not usable and what to do (print it next to the id the kit used).</summary>
        public static string Explain(string id) =>
            "the build id is '" + id + "', which names no build (every code state would have the same id, so a report measured on an old build would be accepted for a new one): set the environment variable " + EnvironmentVariable
            + " to something that changes with the code (for example the git commit) before you build and before you run the test";

        public static string Resolve(string environmentValue, string gameVersion)
        {
            string s = Sanitize(environmentValue);
            if (s.Length > 0)
                return s;
            s = Sanitize(gameVersion);
            return s.Length > 0 ? Cut("v" + s) : "unversioned";
        }

        /// <summary>Letters, digits and <c>. _ + : -</c> are kept, anything else becomes <c>_</c>; the value is trimmed and cut to <see cref="MaxChars"/>.</summary>
        public static string Sanitize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "";
            var sb = new StringBuilder();
            foreach (char c in raw.Trim())
            {
                if (sb.Length >= MaxChars)
                    break;
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '+' || c == ':' || c == '-';
                sb.Append(ok ? c : '_');
            }
            return sb.ToString();
        }

        private static string Cut(string s) => s.Length <= MaxChars ? s : s.Substring(0, MaxChars);

        public static string Current(string gameVersion)
        {
            string env;
            try
            {
                env = Environment.GetEnvironmentVariable(EnvironmentVariable);
            }
            catch (Exception)
            {
                env = null;
            }
#if SM_CLUSTER
            return GameNet.Cluster.BuildId.Current;
#else
            return Resolve(env, gameVersion);
#endif
        }
    }
}
#endif
