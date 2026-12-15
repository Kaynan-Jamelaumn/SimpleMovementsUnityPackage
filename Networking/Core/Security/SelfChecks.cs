using System;
using System.Collections.Generic;
using System.Text;

namespace GameNet.Security
{
    public enum CheckLevel
    {
        Ok = 0,
        /// <summary>Works, but should be fixed before the game is published.</summary>
        Warn = 1,
        /// <summary>Wrong now: logins would fail or be unsafe.</summary>
        Fail = 2,
    }

    public sealed class CheckResult
    {
        public string Name = "";
        public CheckLevel Level;
        public string Message = "";
        /// <summary>One line: what to do about it.</summary>
        public string Remedy = "";

        public static CheckResult Ok(string name, string message = "") => new CheckResult { Name = name, Level = CheckLevel.Ok, Message = message };
        public static CheckResult Warn(string name, string message, string remedy) => new CheckResult { Name = name, Level = CheckLevel.Warn, Message = message, Remedy = remedy };
        public static CheckResult Fail(string name, string message, string remedy) => new CheckResult { Name = name, Level = CheckLevel.Fail, Message = message, Remedy = remedy };
    }

    /// <summary>
    /// A list of named checks that each answer OK, WARN or FAIL with a one-line remedy. The pure part of the setup self-check: the Unity layer registers probes that look at what only it can see
    /// (settings assets, scene objects, the network library's limits). A check that throws is a FAIL, never a crash. Run at server start, from the menu, and (the cheap ones) before the login screen,
    /// so the commonest first-run problems (a missing relay, a key that is not pinned, a packet limit below the secure frame size) say what is wrong instead of leaving a login screen on "Connecting".
    /// </summary>
    public sealed class SelfCheckRegistry
    {
        private readonly List<KeyValuePair<string, Func<CheckResult>>> checks = new List<KeyValuePair<string, Func<CheckResult>>>();

        public int Count => checks.Count;

        public SelfCheckRegistry Add(string name, Func<CheckResult> check)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A check needs a name.", nameof(name));
            checks.Add(new KeyValuePair<string, Func<CheckResult>>(name, check ?? throw new ArgumentNullException(nameof(check))));
            return this;
        }

        public List<CheckResult> RunAll()
        {
            var results = new List<CheckResult>();
            foreach (KeyValuePair<string, Func<CheckResult>> c in checks)
            {
                CheckResult r;
                try
                {
                    r = c.Value() ?? CheckResult.Fail(c.Key, "The check returned nothing.", "This is a bug in the check.");
                    if (string.IsNullOrEmpty(r.Name))
                        r.Name = c.Key;
                }
                catch (Exception e)
                {
                    r = CheckResult.Fail(c.Key, "The check threw " + e.GetType().Name + ": " + e.Message, "This is a bug in the check or the setup it looked at.");
                }
                results.Add(r);
            }
            return results;
        }

        public static CheckLevel Worst(IEnumerable<CheckResult> results)
        {
            CheckLevel worst = CheckLevel.Ok;
            foreach (CheckResult r in results)
                if (r.Level > worst)
                    worst = r.Level;
            return worst;
        }

        /// <summary>One line per check: OK / WARN / FAIL, the message and the remedy.</summary>
        public static string Format(IEnumerable<CheckResult> results)
        {
            var sb = new StringBuilder();
            foreach (CheckResult r in results)
            {
                sb.Append(r.Level == CheckLevel.Ok ? "OK    " : r.Level == CheckLevel.Warn ? "WARN  " : "FAIL  ").Append(r.Name);
                if (!string.IsNullOrEmpty(r.Message))
                    sb.Append(": ").Append(r.Message);
                if (r.Level != CheckLevel.Ok && !string.IsNullOrEmpty(r.Remedy))
                    sb.Append("  ->  ").Append(r.Remedy);
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
