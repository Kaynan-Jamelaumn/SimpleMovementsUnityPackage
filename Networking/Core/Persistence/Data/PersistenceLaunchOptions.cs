using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    /// <summary>
    /// The database choices of a process, read from its command line (and environment): what lets one build run as a quick local server
    /// on a developer's machine (<c>-db local</c>, the default), as a server on PostgreSQL (<c>-db postgres -dbconn "Host=...;..."</c>), or
    /// with no database at all (<c>-nodb</c>: the game as it was before accounts).
    /// <list type="bullet">
    /// <item><c>-nodb</c>: no accounts, no saved characters (the old behaviour).</item>
    /// <item><c>-db local|postgres|sqlite</c>: which database.</item>
    /// <item><c>-dbpath &lt;folder&gt;</c>: the folder of the local database (or the SQLite file's folder).</item>
    /// <item><c>-dbconn &lt;connection string&gt;</c>: PostgreSQL / SQLite connection string (also the environment variable <c>SM_DB_CONNECTION</c>:
    /// keep passwords out of command lines and assets).</item>
    /// <item><c>-serverid &lt;id&gt;</c>: this server's name in the database ("city-1", "dungeon-host-3"): leases are held under it, and
    /// a restart of the same id voids its earlier leases at once.</item>
    /// <item><c>-passwordlist &lt;file&gt;</c>: the operator's list of passwords that may not be chosen (one per line, at most 5 MB; also the environment variable
    /// <c>SM_PASSWORD_LIST</c>), merged on top of the embedded 10,000. A file that cannot be read is a startup problem.</item>
    /// <item><c>-resume on|off</c> (<c>SM_RESUME_TOKENS</c>): remembered-device (resume) tokens. Off: none is issued or accepted and the wire is unchanged.</item>
    /// <item><c>-resumedays &lt;1..366&gt;</c> (<c>SM_RESUME_TTL_DAYS</c>): how long a token lives after its last use (sliding).</item>
    /// <item><c>-resumegrace &lt;seconds&gt;</c> (<c>SM_RESUME_GRACE_SECONDS</c>): how long a replaced token still works after a rotation (a lost answer); a longer grace only helps a thief with a copy.</item>
    /// <item><c>-tokenbinding prefix|none</c> (<c>SM_TOKEN_BINDING</c>): <c>prefix</c> (default) binds a token to the network it was issued to; <c>none</c> is weaker.</item>
    /// </list>
    /// A value that is not understood is a PROBLEM (<see cref="Problems"/>) and the server refuses to start with it: a mistyped security option must never silently mean the default. A problem names the OPTION and what it accepts, never the value
    /// it was given (a value might be a password somebody typed in the wrong place).
    /// </summary>
    public sealed class PersistenceLaunchOptions
    {
        public bool Disabled;
        public string Backend = "";
        public string Path = "";
        public string Connection = "";
        /// <summary>A file that holds the connection string (<c>-dbconnfile</c>, <c>SM_DB_CONNECTION_FILE</c>): the place for a password. Read when the options are parsed; owner-only where the runtime can say.</summary>
        public string ConnectionFile = "";
        public string ServerId = "";
        /// <summary>The operator's password list file (<c>-passwordlist</c>, <c>SM_PASSWORD_LIST</c>); "" = none. See <see cref="AccountPolicy.PasswordListFile"/>.</summary>
        public string PasswordListFile = "";

        /// <summary>Resume tokens on/off when the operator said so; null = the policy's default.</summary>
        public bool? ResumeTokens;
        /// <summary>The token lifetime in days (1 to 366) when given; null = the policy's default.</summary>
        public int? ResumeTokenDays;
        /// <summary>The replay grace in seconds (0 to 3600) when given; null = the policy's default.</summary>
        public int? ResumeGraceSeconds;
        /// <summary>The token binding when given; null = the policy's default.</summary>
        public TokenBinding? TokenBinding;
        /// <summary>What was wrong with the options (an option name and what it accepts; never a value). A server that has any must not start.</summary>
        public readonly List<string> Problems = new List<string>();
        private readonly HashSet<string> GivenOnCommandLine = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Puts the operator's resume-token choices (and the password list file) into <paramref name="policy"/>; what was not given stays as it is.</summary>
        public void ApplyTo(AccountPolicy policy)
        {
            if (policy == null)
                throw new ArgumentNullException(nameof(policy));
            if (ResumeTokens.HasValue)
                policy.ResumeTokens = ResumeTokens.Value;
            if (ResumeTokenDays.HasValue)
                policy.ResumeTokenTtlMs = ResumeTokenDays.Value * 86_400_000L;
            if (ResumeGraceSeconds.HasValue)
                policy.ResumeReplayGraceMs = ResumeGraceSeconds.Value * 1000L;
            if (TokenBinding.HasValue)
                policy.TokenBinding = TokenBinding.Value;
            if (!string.IsNullOrEmpty(PasswordListFile))
                policy.PasswordListFile = PasswordListFile;
        }

        private static bool TryOnOff(string text, out bool value)
        {
            value = false;
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "on":
                case "true":
                case "1":
                case "yes":
                    value = true;
                    return true;
                case "off":
                case "false":
                case "0":
                case "no":
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryNumber(string text, int min, int max, out int value)
        {
            value = 0;
            text = (text ?? "").Trim();
            return text.Length > 0 && text.Length <= 6 && int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
        }

        private void ReadResumeOption(string option, string text, bool fromEnvironment)
        {
            string where = fromEnvironment ? option : "-" + option;
            bool ok;
            switch (option)
            {
                case "resume":
                case "SM_RESUME_TOKENS":
                    ok = TryOnOff(text, out bool on);
                    if (ok)
                        ResumeTokens = on;
                    else
                        Problems.Add(where + " takes on or off.");
                    break;
                case "resumedays":
                case "SM_RESUME_TTL_DAYS":
                    ok = TryNumber(text, 1, 366, out int days);
                    if (ok)
                        ResumeTokenDays = days;
                    else
                        Problems.Add(where + " takes a whole number of days from 1 to 366.");
                    break;
                case "resumegrace":
                case "SM_RESUME_GRACE_SECONDS":
                    ok = TryNumber(text, 0, 3600, out int seconds);
                    if (ok)
                        ResumeGraceSeconds = seconds;
                    else
                        Problems.Add(where + " takes a whole number of seconds from 0 to 3600.");
                    break;
                case "tokenbinding":
                case "SM_TOKEN_BINDING":
                    string t = (text ?? "").Trim().ToLowerInvariant();
                    if (t == "prefix")
                        TokenBinding = GameNet.Persistence.TokenBinding.Prefix;
                    else if (t == "none")
                        TokenBinding = GameNet.Persistence.TokenBinding.None;
                    else
                        Problems.Add(where + " takes prefix or none.");
                    break;
            }
        }

        public static PersistenceLaunchOptions Parse(IList<string> args, Func<string, string> environment = null)
        {
            var o = new PersistenceLaunchOptions();
            if (args != null)
                for (int i = 0; i < args.Count; i++)
                {
                    string raw = args[i];
                    if (string.IsNullOrEmpty(raw) || (raw[0] != '-' && raw[0] != '+'))
                        continue;
                    string name = raw.TrimStart('-', '+');
                    string value = null;
                    int eq = name.IndexOf('=');
                    if (eq >= 0)
                    {
                        value = name.Substring(eq + 1);
                        name = name.Substring(0, eq);
                    }
                    name = name.ToLowerInvariant();
                    string Next()
                    {
                        if (value != null)
                            return value;
                        return i + 1 < args.Count && !string.IsNullOrEmpty(args[i + 1]) && args[i + 1][0] != '-' ? args[++i] : null;
                    }
                    switch (name)
                    {
                        case "nodb":
                        case "nopersistence":
                            o.Disabled = true;
                            break;
                        case "db":
                        case "dbtype":
                            o.Backend = (Next() ?? "").Trim().ToLowerInvariant();
                            break;
                        case "dbpath":
                            o.Path = (Next() ?? "").Trim();
                            break;
                        case "dbconn":
                        case "dbconnection":
                            o.Connection = (Next() ?? "").Trim();
                            if (ConnectionStrings.HasPassword(o.Connection))
                                o.Problems.Add("-dbconn carries a database password: a command line is visible to every user of the machine (/proc/<pid>/cmdline) and stays in shell history. Put the connection string in SM_DB_CONNECTION, or in a file named by -dbconnfile (SM_DB_CONNECTION_FILE).");
                            break;
                        case "dbconnfile":
                            o.ConnectionFile = (Next() ?? "").Trim();
                            break;
                        case "serverid":
                            o.ServerId = (Next() ?? "").Trim();
                            break;
                        case "passwordlist":
                            o.PasswordListFile = (Next() ?? "").Trim();
                            break;
                        case "resume":
                        case "resumedays":
                        case "resumegrace":
                        case "tokenbinding":
                            o.GivenOnCommandLine.Add(name); // a wrong command-line value is a problem, not a reason to fall back to the environment
                            o.ReadResumeOption(name, Next(), false);
                            break;
                    }
                }
            if (environment != null)
            {
                if (string.IsNullOrEmpty(o.ConnectionFile))
                    o.ConnectionFile = (environment("SM_DB_CONNECTION_FILE") ?? "").Trim();
                if (string.IsNullOrEmpty(o.Connection))
                    o.Connection = environment("SM_DB_CONNECTION") ?? "";
                if (string.IsNullOrEmpty(o.Backend))
                    o.Backend = (environment("SM_DB_TYPE") ?? "").Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(o.ServerId))
                    o.ServerId = environment("SM_SERVER_ID") ?? "";
                if (string.IsNullOrEmpty(o.PasswordListFile))
                    o.PasswordListFile = (environment("SM_PASSWORD_LIST") ?? "").Trim();
                // the command line wins: an environment value is read only for an option the command line did not give
                string env;
                if (!o.ResumeTokens.HasValue && !o.GivenOnCommandLine.Contains("resume") && !string.IsNullOrWhiteSpace(env = environment("SM_RESUME_TOKENS")))
                    o.ReadResumeOption("SM_RESUME_TOKENS", env, true);
                if (!o.ResumeTokenDays.HasValue && !o.GivenOnCommandLine.Contains("resumedays") && !string.IsNullOrWhiteSpace(env = environment("SM_RESUME_TTL_DAYS")))
                    o.ReadResumeOption("SM_RESUME_TTL_DAYS", env, true);
                if (!o.ResumeGraceSeconds.HasValue && !o.GivenOnCommandLine.Contains("resumegrace") && !string.IsNullOrWhiteSpace(env = environment("SM_RESUME_GRACE_SECONDS")))
                    o.ReadResumeOption("SM_RESUME_GRACE_SECONDS", env, true);
                if (!o.TokenBinding.HasValue && !o.GivenOnCommandLine.Contains("tokenbinding") && !string.IsNullOrWhiteSpace(env = environment("SM_TOKEN_BINDING")))
                    o.ReadResumeOption("SM_TOKEN_BINDING", env, true);
            }
            if (!string.IsNullOrEmpty(o.ConnectionFile))
                o.ReadConnectionFile();
            return o;
        }

        private void ReadConnectionFile()
        {
            try
            {
                if (!System.IO.File.Exists(ConnectionFile))
                {
                    Problems.Add("The file named by -dbconnfile / SM_DB_CONNECTION_FILE does not exist.");
                    return;
                }
                GameNet.Security.FilePermissions.TryRestrict(ConnectionFile, GameNet.Security.FilePermissions.OwnerOnlyFile);
                if (GameNet.Security.FilePermissions.TryGetMode(ConnectionFile, out int mode) && (mode & 0x3F) != 0)
                {
                    Problems.Add("The database connection file is readable by its group or by others and could not be restricted: make it owner-only (chmod 600).");
                    return;
                }
                string text = System.IO.File.ReadAllText(ConnectionFile).Trim();
                if (text.Length == 0)
                {
                    Problems.Add("The database connection file is empty.");
                    return;
                }
                Connection = text; // the file wins over SM_DB_CONNECTION: it is the place meant for a password
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                Problems.Add("The database connection file cannot be read.");
            }
        }

        /// <summary>Maps "local" / "file" / "postgres" / "postgresql" / "pg" / "sqlite" to a backend name; null when it is none of them.</summary>
        public static string NormalizeBackend(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "local":
                case "file":
                case "localfile":
                case "local-file":
                    return "local";
                case "postgres":
                case "postgresql":
                case "pg":
                    return "postgres";
                case "sqlite":
                    return "sqlite";
                default:
                    return null;
            }
        }

        /// <summary>A server id that is safe to store and to put in a lease (letters, digits, '-', '_', '.', at most 48).</summary>
        public static string CleanServerId(string id, string fallback)
        {
            if (string.IsNullOrWhiteSpace(id))
                return fallback;
            var sb = new System.Text.StringBuilder();
            foreach (char ch in id.Trim())
            {
                if (sb.Length >= 48)
                    break;
                if (ch < 128 && (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == '.'))
                    sb.Append(ch);
            }
            return sb.Length > 0 ? sb.ToString() : fallback;
        }
    }
}
