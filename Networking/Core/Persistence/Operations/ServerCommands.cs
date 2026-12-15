using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>Who typed a command: the server's own console (stdin of a dedicated server, the editor's Server Console window), or a staff member in the game.</summary>
    public enum CommandSource { Console, Staff }

    /// <summary>
    /// What a staff member may do in the game. A <b>moderator</b> sees who is online, kicks, speaks to everyone and bans for at most <see cref="ServerCommandRunner.ModeratorMaxBanDays"/> days;
    /// an <b>admin</b> also bans for good, lifts bans, ends every session of an account, saves everyone and restarts the server. The server's own console may do everything. A staff member never acts
    /// on an account whose role is the same as theirs or higher.
    /// </summary>
    public enum StaffRole { None = 0, Moderator = 1, Admin = 2 }

    /// <summary>A connection as the operator sees it.</summary>
    public sealed class OnlinePlayer
    {
        public int ClientId;
        /// <summary>The account it logged in with ("" before the login).</summary>
        public string Account = "";
        /// <summary>The character it plays ("" outside the world).</summary>
        public string Character = "";
        public bool InWorld;
        /// <summary>Seconds since its character last moved (0 when not in the world).</summary>
        public double IdleSeconds;
    }

    /// <summary>What the command runner needs from the running server (the Unity side implements it; the tests use a fake).</summary>
    public interface IServerCommandHost
    {
        long NowMs { get; }
        /// <summary>The account service, or false when the server keeps no accounts (no database): bans need it.</summary>
        bool HasAccounts { get; }
        IReadOnlyList<OnlinePlayer> Online();
        /// <summary>The staff role of an account (from the server's staff lists).</summary>
        StaffRole RoleOf(string account);
        /// <summary>Disconnects that connection; the player is stored as at any disconnect. False when it is not connected any more.</summary>
        bool Kick(OnlinePlayer target, string reason);
        AccountResult Ban(string account, long untilMs, string reason, string operatorName);
        AccountResult Unban(string account, string operatorName);
        AccountResult EndSessions(string account, string reason);
        /// <summary>A message every player sees.</summary>
        void Broadcast(string text);
        /// <summary>Stores every character in the world now; returns how many saves were started.</summary>
        int SaveAll();
        /// <summary>Stores everyone, ends every session and stops the server process.</summary>
        void Shutdown(string reason);
        /// <summary>A line for the server's log (every staff command and its outcome is written there).</summary>
        void Log(string line);
    }

    /// <summary>
    /// The operator's commands for a RUNNING server: the console of a dedicated server, the editor's Server Console window, and the staff commands players with a staff role type in the game.
    /// Everything that decides is here, plain C#, tested in a container: the parsing, who may do what, the text that is sent, the restart countdown. The Unity side only reads lines and implements
    /// <see cref="IServerCommandHost"/>.
    /// <para>Commands: <c>help</c>, <c>players</c> (<c>who</c>), <c>status</c>, <c>kick &lt;player&gt; [reason]</c>, <c>ban &lt;account&gt; &lt;days|perm&gt; &lt;reason&gt;</c>, <c>unban &lt;account&gt;</c>,
    /// <c>endsessions &lt;account&gt;</c>, <c>say &lt;message&gt;</c> (<c>announce</c>), <c>save</c> (<c>save-all</c>), <c>stop [seconds] [reason]</c> (<c>restart</c>, <c>shutdown</c>), <c>cancel</c>.
    /// A player is named by account, by character, or as <c>#clientId</c>.</para>
    /// </summary>
    public sealed class ServerCommandRunner
    {
        public const int MaxLineChars = 512;
        public const int MaxMessageChars = 200;
        public const int MaxReasonChars = 200;
        public const int DefaultStopSeconds = 60;
        public const int MaxStopSeconds = 3600;
        /// <summary>The longest ban a moderator may give (a tuning value: a permanent ban is an admin's decision).</summary>
        public const int ModeratorMaxBanDays = 7;
        /// <summary>The countdown's warnings, in seconds before the stop (those below the countdown's length are said).</summary>
        public static readonly int[] WarningMarks = { 1800, 900, 600, 300, 120, 60, 30, 10, 5, 4, 3, 2, 1 };

        private readonly IServerCommandHost host;
        private long stopAtMs = -1;
        private string stopReason = "";
        private int nextMark;
        private bool stopped;

        public ServerCommandRunner(IServerCommandHost host)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>A restart is counting down.</summary>
        public bool StopPending => stopAtMs >= 0 && !stopped;
        /// <summary>Seconds left before the restart (0 when none is pending).</summary>
        public double StopSecondsLeft => StopPending ? Math.Max(0, (stopAtMs - host.NowMs) / 1000.0) : 0;
        /// <summary>The server was told to stop (the countdown ran out, or <c>stop 0</c>).</summary>
        public bool Stopped => stopped;

        private sealed class Verb
        {
            public string Name;
            public string[] Aliases;
            public StaffRole Needs;
            public string Usage;
            public string Help;
        }

        private static readonly Verb[] Verbs =
        {
            new Verb { Name = "help", Aliases = new[] { "?" }, Needs = StaffRole.Moderator, Usage = "help", Help = "this list" },
            new Verb { Name = "players", Aliases = new[] { "who", "list" }, Needs = StaffRole.Moderator, Usage = "players", Help = "who is online" },
            new Verb { Name = "status", Aliases = new string[0], Needs = StaffRole.Moderator, Usage = "status", Help = "players online and any restart that is counting down" },
            new Verb { Name = "kick", Aliases = new string[0], Needs = StaffRole.Moderator, Usage = "kick <player> [reason]", Help = "disconnects a player (stored as at any disconnect)" },
            new Verb { Name = "say", Aliases = new[] { "announce", "broadcast" }, Needs = StaffRole.Moderator, Usage = "say <message>", Help = "a message every player sees" },
            new Verb { Name = "ban", Aliases = new string[0], Needs = StaffRole.Moderator, Usage = "ban <account> <days|perm> <reason>", Help = "bans an account and ends its sessions now (moderators: at most " + ModeratorMaxBanDays + " days)" },
            new Verb { Name = "unban", Aliases = new string[0], Needs = StaffRole.Admin, Usage = "unban <account>", Help = "lifts a ban" },
            new Verb { Name = "endsessions", Aliases = new string[0], Needs = StaffRole.Admin, Usage = "endsessions <account>", Help = "ends every session and remembered login of an account (an incident)" },
            new Verb { Name = "save", Aliases = new[] { "save-all", "saveall" }, Needs = StaffRole.Admin, Usage = "save", Help = "stores every character now" },
            new Verb { Name = "stop", Aliases = new[] { "restart", "shutdown" }, Needs = StaffRole.Admin, Usage = "stop [seconds] [reason]", Help = "warns everyone, stores everyone and stops the server after the countdown (default " + DefaultStopSeconds + " s)" },
            new Verb { Name = "cancel", Aliases = new string[0], Needs = StaffRole.Admin, Usage = "cancel", Help = "calls off a restart that is counting down" },
        };

        private static Verb Find(string word)
        {
            foreach (Verb v in Verbs)
            {
                if (string.Equals(v.Name, word, StringComparison.OrdinalIgnoreCase))
                    return v;
                foreach (string a in v.Aliases)
                    if (string.Equals(a, word, StringComparison.OrdinalIgnoreCase))
                        return v;
            }
            return null;
        }

        private static bool Allowed(Verb v, CommandSource source, StaffRole role) => source == CommandSource.Console || (role != StaffRole.None && role >= v.Needs);

        // ------------------------------------------------------------------ text
        /// <summary>
        /// Text that is sent to players or written in the log: control characters (line breaks, escapes) become spaces, runs of spaces become one, the ends are trimmed, and it is cut to
        /// <paramref name="max"/> characters (never between the two halves of a character outside the basic plane).
        /// </summary>
        public static string CleanText(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || max <= 0)
                return "";
            var sb = new StringBuilder(Math.Min(text.Length, max + 8));
            bool space = false;
            for (int i = 0; i < text.Length && sb.Length < max; i++)
            {
                char c = text[i];
                // marks that reorder or hide text (direction overrides and isolates, invisible direction marks) are dropped: what one player reads must be what was typed
                if ((c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069') || c == '\u200e' || c == '\u200f' || c == '\u061c')
                    continue;
                bool control = c < ' ' || (c >= '\u007f' && c <= '\u009f') || c == '\u2028' || c == '\u2029';
                if (control || char.IsWhiteSpace(c))
                {
                    space = sb.Length > 0;
                    continue;
                }
                if (char.IsLowSurrogate(c))
                    continue; // a half without its first half
                if (char.IsHighSurrogate(c) && (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1])))
                    continue; // a half without its second half
                int need = (space ? 1 : 0) + (char.IsHighSurrogate(c) ? 2 : 1);
                if (sb.Length + need > max)
                    break;
                if (space)
                    sb.Append(' ');
                space = false;
                sb.Append(c);
                if (char.IsHighSurrogate(c))
                    sb.Append(text[++i]);
            }
            return sb.ToString();
        }

        /// <summary>Splits a line into the verb and the rest (the rest is kept as typed: a message or a reason is free text).</summary>
        public static bool Split(string line, out string verb, out string rest)
        {
            verb = "";
            rest = "";
            if (string.IsNullOrWhiteSpace(line))
                return false;
            string t = line.Trim();
            if (t.StartsWith("/", StringComparison.Ordinal))
                t = t.Substring(1).TrimStart();
            int i = 0;
            while (i < t.Length && !char.IsWhiteSpace(t[i]))
                i++;
            verb = t.Substring(0, i);
            rest = i < t.Length ? t.Substring(i).Trim() : "";
            return verb.Length > 0;
        }

        /// <summary>The first word of <paramref name="text"/> and what follows it.</summary>
        public static string NextWord(string text, out string after)
        {
            after = "";
            if (string.IsNullOrWhiteSpace(text))
                return "";
            string t = text.TrimStart();
            int i = 0;
            while (i < t.Length && !char.IsWhiteSpace(t[i]))
                i++;
            after = i < t.Length ? t.Substring(i).Trim() : "";
            return t.Substring(0, i);
        }

        /// <summary>A ban's length: a whole number of days (1 to <see cref="OperatorTools.MaxBanDays"/>), or <c>perm</c> / <c>permanent</c> / <c>forever</c> / <c>0</c> for good (returned as 0).</summary>
        public static bool TryBanDays(string word, out int days)
        {
            days = -1;
            if (string.IsNullOrEmpty(word))
                return false;
            string w = word.Trim().ToLowerInvariant();
            if (w == "perm" || w == "permanent" || w == "forever" || w == "0")
            {
                days = 0;
                return true;
            }
            if (w.EndsWith("d", StringComparison.Ordinal))
                w = w.Substring(0, w.Length - 1);
            if (w.Length == 0 || w.Length > 6)
                return false;
            foreach (char c in w)
                if (c < '0' || c > '9')
                    return false;
            int d = int.Parse(w, NumberStyles.None, CultureInfo.InvariantCulture);
            if (d < 1 || d > OperatorTools.MaxBanDays)
                return false;
            days = d;
            return true;
        }

        // ------------------------------------------------------------------ running a command
        /// <summary>
        /// Runs one line. <paramref name="who"/> is the account of the staff member (for the log and the audit trail; ignored for the console). Returns the lines to show to whoever typed it.
        /// A staff member who types a command they may not use is told "Unknown command" (a player does not learn the staff verbs by trying them).
        /// </summary>
        public List<string> Run(string line, CommandSource source, StaffRole role, string who)
        {
            var reply = new List<string>();
            if (source == CommandSource.Staff && role == StaffRole.None)
            {
                reply.Add("Unknown command.");
                return reply;
            }
            if (line != null && line.Length > MaxLineChars)
            {
                reply.Add($"That line is too long (at most {MaxLineChars} characters).");
                return reply;
            }
            if (!Split(line, out string word, out string rest))
            {
                reply.Add("Type 'help' for the commands.");
                return reply;
            }
            Verb v = Find(word);
            if (v == null || !Allowed(v, source, role))
            {
                reply.Add("Unknown command. Type 'help' for the commands.");
                return reply;
            }
            string by = source == CommandSource.Console ? "console" : "staff:" + CleanText(who, NameRules.MaxAccountChars);
            switch (v.Name)
            {
                case "help": Help(reply, source, role); break;
                case "players": Players(reply); break;
                case "status": Status(reply); break;
                case "kick": Kick(rest, source, role, by, reply); break;
                case "say": Say(rest, reply); break;
                case "ban": Ban(rest, source, role, by, reply); break;
                case "unban": Unban(rest, source, role, by, reply); break;
                case "endsessions": EndSessions(rest, source, role, by, reply); break;
                case "save": reply.Add($"Saving: {host.SaveAll()} character(s) are being stored."); break;
                case "stop": Stop(rest, reply); break;
                case "cancel": Cancel(reply); break;
            }
            if (source == CommandSource.Staff || (v.Name != "help" && v.Name != "players" && v.Name != "status"))
                host.Log($"[Operator] {by}: {CleanText(line, MaxLineChars)} -> {CleanText(string.Join(" | ", reply), 400)}");
            return reply;
        }

        private static void Help(List<string> reply, CommandSource source, StaffRole role)
        {
            reply.Add("Commands (a player is an account, a character, or #clientId):");
            foreach (Verb v in Verbs)
                if (Allowed(v, source, role))
                    reply.Add($"  {v.Usage} - {v.Help}");
        }

        private void Players(List<string> reply)
        {
            IReadOnlyList<OnlinePlayer> online = host.Online();
            int inWorld = 0;
            foreach (OnlinePlayer p in online)
                if (p != null && p.InWorld)
                    inWorld++;
            reply.Add($"{online.Count} connected, {inWorld} in the world.");
            int shown = 0;
            foreach (OnlinePlayer p in online)
            {
                if (p == null)
                    continue;
                if (shown++ >= 100)
                {
                    reply.Add($"  ... and {online.Count - 100} more.");
                    break;
                }
                string account = p.Account.Length > 0 ? p.Account : "(not logged in)";
                string where = p.InWorld ? $"playing {p.Character}" + (p.IdleSeconds >= 60 ? $", idle {(int)(p.IdleSeconds / 60)} min" : "") : "outside the world";
                reply.Add($"  #{p.ClientId} {account} - {where}");
            }
        }

        private void Status(List<string> reply)
        {
            IReadOnlyList<OnlinePlayer> online = host.Online();
            int inWorld = 0;
            foreach (OnlinePlayer p in online)
                if (p != null && p.InWorld)
                    inWorld++;
            reply.Add($"{online.Count} connected, {inWorld} in the world. Accounts: {(host.HasAccounts ? "on" : "off")}.");
            reply.Add(StopPending ? $"A restart is counting down: {Math.Ceiling(StopSecondsLeft)} s left ({stopReason})." : "No restart is pending.");
        }

        /// <summary>The connections <paramref name="target"/> names: <c>#id</c>, else every connection of that account, else the one playing that character (case-insensitive).</summary>
        public static List<OnlinePlayer> Resolve(IReadOnlyList<OnlinePlayer> online, string target)
        {
            var found = new List<OnlinePlayer>();
            if (online == null || string.IsNullOrWhiteSpace(target))
                return found;
            string t = target.Trim();
            if (t.StartsWith("#", StringComparison.Ordinal))
            {
                if (int.TryParse(t.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                    foreach (OnlinePlayer p in online)
                        if (p != null && p.ClientId == id)
                            found.Add(p);
                return found;
            }
            string key = NameRules.Key(t);
            foreach (OnlinePlayer p in online)
                if (p != null && p.Account.Length > 0 && NameRules.Key(p.Account) == key)
                    found.Add(p);
            if (found.Count > 0)
                return found;
            foreach (OnlinePlayer p in online)
                if (p != null && p.Character.Length > 0 && NameRules.Key(p.Character) == key)
                    found.Add(p);
            return found;
        }

        /// <summary>A staff member may act on an account only when its role is lower than theirs (the console always may).</summary>
        private bool MayActOn(string account, CommandSource source, StaffRole role, List<string> reply)
        {
            if (source == CommandSource.Console || string.IsNullOrEmpty(account))
                return true;
            if (host.RoleOf(account) >= role)
            {
                reply.Add("You cannot do that to a member of staff of your rank or higher.");
                return false;
            }
            return true;
        }

        private void Kick(string rest, CommandSource source, StaffRole role, string by, List<string> reply)
        {
            string target = NextWord(rest, out string reasonText);
            if (target.Length == 0)
            {
                reply.Add("Usage: kick <player> [reason]");
                return;
            }
            List<OnlinePlayer> found = Resolve(host.Online(), target);
            if (found.Count == 0)
            {
                reply.Add($"No player '{CleanText(target, 40)}' is online.");
                return;
            }
            foreach (OnlinePlayer p in found)
                if (!MayActOn(p.Account, source, role, reply))
                    return;
            string reason = CleanText(reasonText, MaxReasonChars);
            int kicked = 0;
            foreach (OnlinePlayer p in found)
                if (host.Kick(p, reason.Length > 0 ? reason : "Disconnected by " + (source == CommandSource.Console ? "the server" : "a moderator") + "."))
                    kicked++;
            reply.Add(kicked > 0 ? $"Kicked {kicked} connection(s) of '{CleanText(target, 40)}'." : "Nobody was disconnected (they had already left).");
        }

        private void Say(string rest, List<string> reply)
        {
            string text = CleanText(rest, MaxMessageChars);
            if (text.Length == 0)
            {
                reply.Add("Usage: say <message>");
                return;
            }
            host.Broadcast(text);
            reply.Add("Said to everyone: " + text);
        }

        private bool AccountArgument(string word, string usage, List<string> reply)
        {
            if (word.Length == 0)
            {
                reply.Add("Usage: " + usage);
                return false;
            }
            if (!NameRules.IsValidAccountName(word, out string why))
            {
                reply.Add(why);
                return false;
            }
            if (!host.HasAccounts)
            {
                reply.Add("This server keeps no accounts (no character database): there is nothing to ban.");
                return false;
            }
            return true;
        }

        private void Ban(string rest, CommandSource source, StaffRole role, string by, List<string> reply)
        {
            const string usage = "ban <account> <days|perm> <reason>";
            string account = NextWord(rest, out string after);
            string daysWord = NextWord(after, out string reasonText);
            if (!AccountArgument(account, usage, reply))
                return;
            if (!TryBanDays(daysWord, out int days))
            {
                reply.Add($"How long? A number of days (1 to {OperatorTools.MaxBanDays}) or 'perm'. Usage: {usage}");
                return;
            }
            string reason = CleanText(reasonText, MaxReasonChars);
            if (reason.Length == 0)
            {
                reply.Add("Give a reason: it is kept in the audit trail. Usage: " + usage);
                return;
            }
            if (source == CommandSource.Staff && role < StaffRole.Admin && (days == 0 || days > ModeratorMaxBanDays))
            {
                reply.Add($"A moderator bans for at most {ModeratorMaxBanDays} days; a longer or permanent ban is an admin's decision.");
                return;
            }
            if (!MayActOn(account, source, role, reply))
                return;
            AccountResult r = host.Ban(account, OperatorTools.BanUntil(host.NowMs, days), reason, by);
            reply.Add(r != null && r.Ok ? $"{account}: {r.Message} " + (days == 0 ? "For good." : $"For {days} day(s).") : $"{account}: {(r != null ? r.Message : "not banned")}");
        }

        private void Unban(string rest, CommandSource source, StaffRole role, string by, List<string> reply)
        {
            string account = NextWord(rest, out _);
            if (!AccountArgument(account, "unban <account>", reply) || !MayActOn(account, source, role, reply))
                return;
            AccountResult r = host.Unban(account, by);
            reply.Add($"{account}: {(r != null ? r.Message : "no answer")}");
        }

        private void EndSessions(string rest, CommandSource source, StaffRole role, string by, List<string> reply)
        {
            string account = NextWord(rest, out _);
            if (!AccountArgument(account, "endsessions <account>", reply) || !MayActOn(account, source, role, reply))
                return;
            AccountResult r = host.EndSessions(account, "ended by " + by);
            reply.Add($"{account}: {(r != null ? r.Message : "no answer")}");
        }

        private void Stop(string rest, List<string> reply)
        {
            int seconds = DefaultStopSeconds;
            string first = NextWord(rest, out string after);
            string reasonText = rest;
            if (first.Length > 0 && first.Length <= 5 && IsDigits(first.TrimEnd('s')))
            {
                seconds = int.Parse(first.TrimEnd('s'), NumberStyles.None, CultureInfo.InvariantCulture);
                reasonText = after;
            }
            if (seconds > MaxStopSeconds)
            {
                reply.Add($"At most {MaxStopSeconds} seconds.");
                return;
            }
            if (StopPending)
            {
                reply.Add($"A restart is already counting down ({Math.Ceiling(StopSecondsLeft)} s left). 'cancel' calls it off.");
                return;
            }
            if (stopped)
            {
                reply.Add("The server is already stopping.");
                return;
            }
            stopReason = CleanText(reasonText, MaxReasonChars);
            if (stopReason.Length == 0)
                stopReason = "maintenance";
            stopAtMs = host.NowMs + seconds * 1000L;
            nextMark = 0;
            while (nextMark < WarningMarks.Length && WarningMarks[nextMark] >= seconds)
                nextMark++;
            if (seconds > 0)
                host.Broadcast($"The server restarts in {Words(seconds)} ({stopReason}). Your character is stored.");
            reply.Add(seconds > 0 ? $"Restart in {seconds} s. 'cancel' calls it off." : "Stopping now.");
            Tick();
        }

        private void Cancel(List<string> reply)
        {
            if (!StopPending)
            {
                reply.Add("No restart is counting down.");
                return;
            }
            stopAtMs = -1;
            host.Broadcast("The restart was called off.");
            reply.Add("The restart was called off.");
        }

        /// <summary>Advances the restart countdown: says each warning once, and at zero stores everyone and stops the server (once). Call it every frame.</summary>
        public void Tick()
        {
            if (!StopPending)
                return;
            long now = host.NowMs;
            double left = (stopAtMs - now) / 1000.0;
            if (left <= 0)
            {
                stopped = true;
                host.Broadcast("The server is restarting now.");
                host.SaveAll();
                host.Shutdown(stopReason);
                return;
            }
            int sayMark = -1;
            while (nextMark < WarningMarks.Length && left <= WarningMarks[nextMark])
                sayMark = WarningMarks[nextMark++];
            if (sayMark > 0)
                host.Broadcast($"The server restarts in {Words(sayMark)}.");
        }

        private static bool IsDigits(string s)
        {
            if (string.IsNullOrEmpty(s))
                return false;
            foreach (char c in s)
                if (c < '0' || c > '9')
                    return false;
            return true;
        }

        /// <summary>"90 seconds" → "1 minute 30 seconds"; "1" → "1 second".</summary>
        public static string Words(int seconds)
        {
            if (seconds < 60)
                return seconds == 1 ? "1 second" : seconds + " seconds";
            int m = seconds / 60, s = seconds % 60;
            string min = m == 1 ? "1 minute" : m + " minutes";
            return s == 0 ? min : min + " " + Words(s);
        }
    }

    /// <summary>The server's staff lists: account names, from the settings and the environment (<c>SM_STAFF_ACCOUNTS</c> for moderators, <c>SM_ADMIN_ACCOUNTS</c> for admins).</summary>
    public sealed class StaffList
    {
        public const int MaxEntries = 64;
        private readonly Dictionary<string, StaffRole> roles = new Dictionary<string, StaffRole>(StringComparer.Ordinal);

        /// <summary>How many accounts have a role.</summary>
        public int Count => roles.Count;

        /// <summary>Builds the list. An account in both lists is an admin. A name that is not a valid account name is ignored (and reported in <paramref name="ignored"/>).</summary>
        public static StaffList From(IEnumerable<string> moderators, IEnumerable<string> admins, List<string> ignored = null)
        {
            var list = new StaffList();
            list.Add(moderators, StaffRole.Moderator, ignored);
            list.Add(admins, StaffRole.Admin, ignored);
            return list;
        }

        /// <summary>Names separated by commas, semicolons, spaces or lines.</summary>
        public static List<string> ParseNames(string text)
        {
            var names = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
                return names;
            foreach (string part in text.Split(new[] { ',', ';', ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                if (names.Count < MaxEntries)
                    names.Add(part.Trim());
            return names;
        }

        private void Add(IEnumerable<string> names, StaffRole role, List<string> ignored)
        {
            if (names == null)
                return;
            foreach (string n in names)
            {
                if (string.IsNullOrWhiteSpace(n))
                    continue;
                string name = n.Trim();
                if (!NameRules.IsValidAccountName(name, out _) || (roles.Count >= MaxEntries && !roles.ContainsKey(NameRules.Key(name))))
                {
                    ignored?.Add(name);
                    continue;
                }
                string key = NameRules.Key(name);
                if (!roles.TryGetValue(key, out StaffRole had) || had < role)
                    roles[key] = role;
            }
        }

        public StaffRole RoleOf(string account)
        {
            if (string.IsNullOrEmpty(account))
                return StaffRole.None;
            return roles.TryGetValue(NameRules.Key(account), out StaffRole r) ? r : StaffRole.None;
        }

        /// <summary>The lists as an operator writes them: the settings' text and the environment's (each a list of names, see <see cref="ParseNames"/>).</summary>
        public static StaffList FromText(string moderators, string admins, string environmentModerators, string environmentAdmins, List<string> ignored = null)
        {
            var mods = ParseNames(moderators);
            mods.AddRange(ParseNames(environmentModerators));
            var adms = ParseNames(admins);
            adms.AddRange(ParseNames(environmentAdmins));
            return From(mods, adms, ignored);
        }
    }

    /// <summary>When the server takes a staff command that arrived over the game's network connection.</summary>
    public static class StaffCommandPolicy
    {
        /// <summary>The command-line option that accepts staff commands over a transport that is not encrypted (see <see cref="Refusal"/>).</summary>
        public const string PlainTransportFlag = "-allowstaffcommandsunencrypted";

        /// <summary>
        /// Null when a staff command from this connection is taken, else what to tell the staff member. Gameplay traffic is only as safe as the transport (a person on the network path of a plain UDP
        /// transport can inject messages AS a connected player), and a staff command can ban people or stop the server, so it is taken only from the host's own player, over a transport the operator
        /// declared encrypted, in the editor or an explicitly allowed development build, or when the operator accepted the risk with <see cref="PlainTransportFlag"/>. The server's console always works.
        /// </summary>
        public static string Refusal(bool hostsOwnClient, bool transportEncrypted, bool insecureDevActive, bool plainTransportAccepted)
        {
            if (hostsOwnClient || transportEncrypted || insecureDevActive || plainTransportAccepted)
                return null;
            return "Staff commands need an encrypted connection to this server (Transport Is Encrypted in the Security Settings, or " + PlainTransportFlag + "). The server's console still works.";
        }

        /// <summary>The longest reply sent back to a staff member's game.</summary>
        public const int MaxReplyChars = 8000;

        /// <summary>The reply's lines as one text of at most <paramref name="maxChars"/> characters (whole lines; a note says when lines were left out).</summary>
        public static string JoinReply(IReadOnlyList<string> lines, int maxChars = MaxReplyChars)
        {
            if (lines == null || lines.Count == 0 || maxChars <= 0)
                return "";
            string all = string.Join("\n", lines);
            if (all.Length <= maxChars)
                return all;
            const string cut = "(the rest is cut)";
            var sb = new StringBuilder();
            foreach (string l in lines)
            {
                string line = l ?? "";
                int sep = sb.Length > 0 ? 1 : 0;
                if (sb.Length + sep + line.Length + 1 + cut.Length > maxChars)
                    break;
                if (sep == 1)
                    sb.Append('\n');
                sb.Append(line);
            }
            if (sb.Length + (sb.Length > 0 ? 1 : 0) + cut.Length <= maxChars)
                sb.Append(sb.Length > 0 ? "\n" : "").Append(cut);
            return sb.ToString();
        }
    }
}
