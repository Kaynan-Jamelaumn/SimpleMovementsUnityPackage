using System;

namespace GameNet.Persistence
{
    public enum ExecutorKind
    {
        /// <summary>Stage 1 behaviour: every database call runs on the caller's thread (the game's main thread) and returns its real outcome. Zero setup, no thread of ours.</summary>
        Inline,
        /// <summary>Dedicated background threads drain one mailbox per character: the main thread never waits for a save, and waits at most the value-move deadline for a trade or a drop.</summary>
        Pooled,
    }

    /// <summary>The decision: which executor, how many threads, and WHY (a line for the log and for the operator who asks).</summary>
    public sealed class ExecutorChoice
    {
        public ExecutorKind Kind;
        public int CellThreads;
        public int BlockingThreads;
        public string Reason = "";

        public override string ToString() => Kind + (Kind == ExecutorKind.Pooled ? " (" + CellThreads + "+" + BlockingThreads + " threads)" : "") + ": " + Reason;
    }

    /// <summary>
    /// Which session executor a process uses (DESIGN2 3.6). A dedicated or headless production server uses the POOL: a database that answers slowly (a network PostgreSQL) must never freeze the game loop, and a trade or a drop waits for it at most the
    /// value-move deadline instead of the database's own timeout. The Editor, a Host (one process that is also a player) and single player keep INLINE: nothing to start, nothing to leak between play sessions, and every call returns its real outcome
    /// where a developer can step through it. The operator can force either with <c>-sessionexecutor inline|pooled</c> or <c>SM_SESSION_EXECUTOR</c>.
    /// </summary>
    public static class ExecutorPlan
    {
        public const string OptionName = "-sessionexecutor";
        public const string EnvironmentName = "SM_SESSION_EXECUTOR";
        public const int MinThreads = 2;
        public const int MaxCellThreads = 4;
        public const int MaxBlockingThreads = 6;

        /// <summary>The operator's text (<c>inline</c> / <c>pooled</c>, whatever case) from the command line, else the environment; null when neither is set.</summary>
        public static string OverrideFrom(string[] args, Func<string, string> getenv)
        {
            if (args != null)
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a == null)
                        continue;
                    if (string.Equals(a, OptionName, StringComparison.OrdinalIgnoreCase))
                        return i + 1 < args.Length ? args[i + 1] : "";
                    if (a.StartsWith(OptionName + "=", StringComparison.OrdinalIgnoreCase))
                        return a.Substring(OptionName.Length + 1);
                }
            string env = getenv != null ? getenv(EnvironmentName) : null;
            return string.IsNullOrWhiteSpace(env) ? null : env;
        }

        public static ExecutorChoice Choose(bool isEditor, bool isBatchMode, bool isDedicatedServer, string overrideText, int cpuCount)
        {
            int cpu = Math.Max(1, Math.Min(cpuCount, 256));
            int cells = Math.Max(MinThreads, Math.Min(MaxCellThreads, cpu / 2));
            int blocking = Math.Max(MinThreads, Math.Min(MaxBlockingThreads, cpu / 2));
            string note = "";
            if (overrideText != null)
            {
                string t = overrideText.Trim();
                if (string.Equals(t, "inline", StringComparison.OrdinalIgnoreCase))
                    return new ExecutorChoice { Kind = ExecutorKind.Inline, Reason = "the operator asked for it (" + OptionName + " / " + EnvironmentName + ")" };
                if (string.Equals(t, "pooled", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "pool", StringComparison.OrdinalIgnoreCase))
                    return new ExecutorChoice { Kind = ExecutorKind.Pooled, CellThreads = cells, BlockingThreads = blocking, Reason = "the operator asked for it (" + OptionName + " / " + EnvironmentName + ")" };
                note = " (an unknown " + OptionName + " value was ignored)";
            }
            if (isEditor)
                return new ExecutorChoice { Kind = ExecutorKind.Inline, Reason = "the Editor runs inline: nothing to start, nothing to leak between play sessions" + note };
            if (isDedicatedServer)
                return new ExecutorChoice { Kind = ExecutorKind.Pooled, CellThreads = cells, BlockingThreads = blocking, Reason = "a dedicated server must not wait for its database on the game thread" + note };
            if (isBatchMode)
                return new ExecutorChoice { Kind = ExecutorKind.Pooled, CellThreads = cells, BlockingThreads = blocking, Reason = "a headless process has nobody to notice a stalled frame, and a slow database must not cause one" + note };
            return new ExecutorChoice { Kind = ExecutorKind.Inline, Reason = "a host (server and player in one process) runs inline: zero setup" + note };
        }
    }
}
