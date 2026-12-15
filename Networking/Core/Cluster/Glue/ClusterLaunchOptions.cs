#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// The cluster choices of a process, read from its command line and environment (the pure twin of <c>PersistenceLaunchOptions</c>): which ROLE this process plays, where the hub is, which hub key it pins, where its node credentials are.
    /// <list type="bullet">
    /// <item><c>-role single|city|dungeon</c> (env <c>SM_ROLE</c>): absent or <c>single</c> = today's one-process game, byte for byte. <c>zone</c> is a Problem (deferred).</item>
    /// <item><c>-hub host:port</c> (env <c>SM_HUB</c>): the hub's link endpoint; an IPv6 address is written in brackets (<c>[::1]:7000</c>).</item>
    /// <item><c>-nodeid id</c> / <c>-serverid id</c> (env <c>SM_NODE_ID</c>, <c>SM_SERVER_ID</c>): this node's id; the credentials are the source of truth and a mismatch is a Problem (<see cref="CheckCredentials"/>).</item>
    /// <item><c>-hubkey smpub1:...|file</c> (env <c>SM_HUB_KEY</c>, <c>SM_HUB_KEY_FILE</c>): the hub's PUBLIC key to pin (current and retired ones may be repeated). A node never trusts a key on first use.</item>
    /// <item><c>-nodecred file</c> (env <c>SM_NODE_CRED_FILE</c>): the file that holds the node credentials; <c>-nodecredenv NAME</c> (env <c>SM_NODE_CRED_ENV</c>, default <c>SM_NODE_CRED</c>) names an environment variable a DEVELOPMENT launcher fills.</item>
    /// <item><c>-maxruns n</c> (env <c>SM_MAX_RUNS</c>): the runs a dungeon node hosts at once (the hub's capacity input).</item>
    /// </list>
    /// A SECRET on the command line (<c>-nodesecret=...</c>, <c>-dbpassword ...</c>, the credentials text itself, a private key) is a Problem, and its VALUE is never echoed: Problems name the option by a fixed word, never by what the caller typed.
    /// <para>Threading: <c>Parse</c> is pure and thread-safe; an instance is plain data (read it from one thread or do not change it).</para>
    /// </summary>
    public sealed class ClusterLaunchOptions
    {
        /// <summary>The environment variable a development launcher puts the node credentials TEXT in (the name; the value is read only by <see cref="NodeCredentials.TryLoad"/>, and only for a development launcher).</summary>
        public const string DefaultCredentialsEnvironmentName = "SM_NODE_CRED";

        /// <summary>The runs a dungeon node hosts when nothing says otherwise (a PLACEHOLDER: one concurrent run per host, DESIGN2 4.12).</summary>
        public const int DefaultMaxRuns = 1;

        /// <summary>The most runs a node may host: what one NodeReport can carry.</summary>
        public const int MaxMaxRuns = ClusterLimits.MaxReportRuns;

        /// <summary><see cref="NodeRole.None"/> = single process (today's game).</summary>
        public NodeRole Role;
        /// <summary>The hub's host name or address, without brackets.</summary>
        public string HubHost = "";
        public int HubPort;
        /// <summary>The node id given on the command line or environment (may be empty: the credentials name it).</summary>
        public string NodeId = "";
        /// <summary>Pinned hub key sources: literal <c>smpub1:</c> texts or file paths.</summary>
        public List<string> HubKeySources = new List<string>();
        /// <summary>The NAME of the environment variable that holds credentials text for a development launcher.</summary>
        public string NodeCredEnv = DefaultCredentialsEnvironmentName;
        public string NodeCredPath = "";
        /// <summary>Dungeon capacity (0 = not given: <see cref="DefaultMaxRuns"/> applies).</summary>
        public int MaxRuns;

        /// <summary>Problems found while reading the arguments (see <see cref="Problems"/> for the complete list).</summary>
        public readonly List<string> ParseProblems = new List<string>();

        /// <summary>Set by <see cref="Parse"/> when the options came with an environment that has a value for <see cref="NodeCredEnv"/> (only the presence is recorded, never the value).</summary>
        public bool CredentialsEnvironmentPresent;

        /// <summary>True when the role is city, dungeon or zone (anything but single).</summary>
        public bool IsCluster => Role != NodeRole.None;

        /// <summary>The runs this node may host: the option, or the default for a dungeon, 0 for any other role.</summary>
        public int EffectiveMaxRuns => Role == NodeRole.Dungeon ? (MaxRuns > 0 ? MaxRuns : DefaultMaxRuns) : 0;

        /// <summary>The hub endpoint as text (<c>host:port</c>, brackets around an IPv6 address), empty when none.</summary>
        public string HubEndpointText => HubHost.Length == 0 ? "" : (HubHost.IndexOf(':') >= 0 ? "[" + HubHost + "]" : HubHost) + ":" + HubPort.ToString(CultureInfo.InvariantCulture);

        private static readonly string[] SecretWords = { "secret", "password", "passwd", "pepper", "privatekey", "apikey", "token", "credential" };
        private static readonly string[] ForbiddenInCluster = { "host", "offline", "client", "nodb", "nopersistence" };

        /// <summary>Reads the cluster options. Never throws; unknown arguments are not this module's business and are skipped.</summary>
        public static ClusterLaunchOptions Parse(IList<string> args, Func<string, string> env)
        {
            var o = new ClusterLaunchOptions();
            string roleText = null;
            string nodeIdFromArg = null, serverIdFromArg = null;
            string hubText = null, maxRunsText = null;
            bool roleGiven = false, forbiddenSeen = false;
            var forbidden = new List<string>();
            var secretWordsSeen = new List<string>();
            var clusterSecretWordsSeen = new List<string>();
            var clusterOnlyGiven = new List<string>();
            bool roleMissingValue = false;
            if (args != null)
            {
                for (int i = 0; i < args.Count; i++)
                {
                    string raw = args[i];
                    if (string.IsNullOrEmpty(raw) || (raw[0] != '-' && raw[0] != '+'))
                        continue;
                    string name = raw.TrimStart('-', '+');
                    string value = null;
                    bool hasEquals = false;
                    int eq = name.IndexOf('=');
                    if (eq >= 0)
                    {
                        value = name.Substring(eq + 1);
                        name = name.Substring(0, eq);
                        hasEquals = true;
                    }
                    name = name.ToLowerInvariant();
                    if (name.Length == 0)
                        continue;
                    // the value of a space-separated option: the next token unless it is itself an option
                    bool TakeNext(out string v)
                    {
                        v = value;
                        if (hasEquals)
                            return true;
                        if (i + 1 < args.Count && !string.IsNullOrEmpty(args[i + 1]) && args[i + 1][0] != '-' && args[i + 1][0] != '+')
                        {
                            v = args[++i];
                            return true;
                        }
                        v = null;
                        return false;
                    }

                    string word = SecretWordOf(name);
                    if (word != null)
                    {
                        // consume the value so it is never mistaken for something else; remember only the fixed word
                        TakeNext(out string _);
                        secretWordsSeen.Add(word);
                        if (name.StartsWith("node", StringComparison.Ordinal) || name.StartsWith("hub", StringComparison.Ordinal) || name.StartsWith("cluster", StringComparison.Ordinal))
                            clusterSecretWordsSeen.Add(word);
                        continue;
                    }

                    switch (name)
                    {
                        case "role":
                            roleGiven = true;
                            if (TakeNext(out string r) && !string.IsNullOrWhiteSpace(r))
                            {
                                if (roleText != null && !string.Equals(roleText, r, StringComparison.Ordinal))
                                    o.ParseProblems.Add("-role was given twice with different values");
                                roleText = r;
                            }
                            else
                                roleMissingValue = true;
                            break;
                        case "hub":
                            clusterOnlyGiven.Add("-hub");
                            if (TakeNext(out string h))
                                hubText = h;
                            else
                                o.ParseProblems.Add("-hub needs a value (host:port)");
                            break;
                        case "nodeid":
                            if (TakeNext(out string n))
                                nodeIdFromArg = n;
                            else
                                o.ParseProblems.Add("-nodeid needs a value");
                            break;
                        case "serverid":
                            if (TakeNext(out string s))
                                serverIdFromArg = s;
                            else
                                o.ParseProblems.Add("-serverid needs a value");
                            break;
                        case "hubkey":
                            clusterOnlyGiven.Add("-hubkey");
                            if (TakeNext(out string k))
                                AddKeySources(o, k);
                            else
                                o.ParseProblems.Add("-hubkey needs a value (an smpub1: key or a file)");
                            break;
                        case "nodecred":
                            clusterOnlyGiven.Add("-nodecred");
                            if (TakeNext(out string c))
                            {
                                string cTrimmed = c.Trim();   // the credentials parser trims too: a leading blank must not hide the text
                                if (cTrimmed.StartsWith(NodeCredentials.TextPrefix, StringComparison.OrdinalIgnoreCase))
                                    o.ParseProblems.Add("node credentials must not be passed on the command line (name a file with -nodecred; the text holds a secret)");
                                else
                                    o.NodeCredPath = cTrimmed;
                            }
                            else
                                o.ParseProblems.Add("-nodecred needs a value (a file)");
                            break;
                        case "nodecredenv":
                            clusterOnlyGiven.Add("-nodecredenv");
                            if (TakeNext(out string ce))
                            {
                                if (IsEnvironmentVariableName(ce.Trim()))
                                    o.NodeCredEnv = ce.Trim();
                                else
                                    o.ParseProblems.Add("-nodecredenv names an environment variable (letters, digits and '_' only); it must not hold the credentials themselves");
                            }
                            else
                                o.ParseProblems.Add("-nodecredenv needs a value (an environment variable NAME)");
                            break;
                        case "maxruns":
                            clusterOnlyGiven.Add("-maxruns");
                            if (TakeNext(out string m))
                                maxRunsText = m;
                            else
                                o.ParseProblems.Add("-maxruns needs a value");
                            break;
                        default:
                            if (IsForbiddenInCluster(name))
                            {
                                forbiddenSeen = true;
                                string canonical = "-" + (name.StartsWith("db", StringComparison.Ordinal) ? "db*" : name);
                                if (!forbidden.Contains(canonical))
                                    forbidden.Add(canonical);
                                // its value (if any) is not ours: do not consume it (a flag such as -offline has none)
                            }
                            break;
                    }
                }
            }

            // ---- environment fallbacks (a value given on the command line wins)
            Func<string, string> get = name =>
            {
                try { return env != null ? (env(name) ?? "") : ""; }
                catch (Exception) { return ""; }
            };
            if (!roleGiven && roleText == null)
                roleText = NullIfEmpty(get("SM_ROLE"));
            if (hubText == null)
                hubText = NullIfEmpty(get("SM_HUB"));
            if (nodeIdFromArg == null && serverIdFromArg == null)
            {
                nodeIdFromArg = NullIfEmpty(get("SM_NODE_ID"));
                serverIdFromArg = NullIfEmpty(get("SM_SERVER_ID"));
            }
            if (o.HubKeySources.Count == 0)
            {
                string lit = get("SM_HUB_KEY");
                if (lit.Length > 0)
                    AddKeySources(o, lit);
                string file = get("SM_HUB_KEY_FILE").Trim();
                if (file.Length > 0)
                    o.HubKeySources.Add(file);
            }
            if (o.NodeCredPath.Length == 0)
                o.NodeCredPath = get("SM_NODE_CRED_FILE").Trim();
            if (string.Equals(o.NodeCredEnv, DefaultCredentialsEnvironmentName, StringComparison.Ordinal))
            {
                string named = get("SM_NODE_CRED_ENV").Trim();
                if (named.Length > 0)
                {
                    if (IsEnvironmentVariableName(named))
                        o.NodeCredEnv = named;
                    else
                        o.ParseProblems.Add("SM_NODE_CRED_ENV names an environment variable (letters, digits and '_' only); it must not hold the credentials themselves");
                }
            }
            if (maxRunsText == null)
                maxRunsText = NullIfEmpty(get("SM_MAX_RUNS"));
            o.CredentialsEnvironmentPresent = o.NodeCredEnv.Length > 0 && get(o.NodeCredEnv).Trim().Length > 0;

            // ---- the role
            if (roleMissingValue && string.IsNullOrEmpty(roleText))
                o.ParseProblems.Add("-role needs a value (single, city or dungeon)");
            else if (!string.IsNullOrEmpty(roleText))
            {
                string rt = roleText.Trim().ToLowerInvariant();
                if (rt == "single" || rt == "none")
                    o.Role = NodeRole.None;
                else if (NodeRoles.TryParse(rt, out NodeRole parsed))
                {
                    if (parsed == NodeRole.Zone)
                        o.ParseProblems.Add("-role zone is not supported yet (zone servers are deferred)");
                    else
                        o.Role = parsed;
                }
                else
                    o.ParseProblems.Add("-role must be single, city or dungeon");
            }

            // ---- node id (the persistence option -serverid names the same thing)
            string id = nodeIdFromArg ?? serverIdFromArg ?? "";
            if (nodeIdFromArg != null && serverIdFromArg != null && !string.Equals(nodeIdFromArg.Trim(), serverIdFromArg.Trim(), StringComparison.Ordinal))
                o.ParseProblems.Add("-nodeid and -serverid name different ids");
            id = id.Trim();
            if (id.Length > 0 && !NodeIds.IsNodeId(id))
                o.ParseProblems.Add("the node id must be 1 to 64 characters of letters, digits, '.', '_' and '-'");
            else
                o.NodeId = id;

            // ---- hub endpoint
            if (!string.IsNullOrEmpty(hubText))
            {
                if (TryParseEndpoint(hubText, out string host, out int port, out string why))
                {
                    o.HubHost = host;
                    o.HubPort = port;
                }
                else
                    o.ParseProblems.Add("-hub: " + why);
            }

            // ---- capacity
            if (!string.IsNullOrEmpty(maxRunsText))
            {
                string t = maxRunsText.Trim();
                if (t.Length > 0 && t.Length <= 6 && int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 1 && n <= MaxMaxRuns)
                    o.MaxRuns = n;
                else
                    o.ParseProblems.Add("-maxruns must be a number from 1 to " + MaxMaxRuns.ToString(CultureInfo.InvariantCulture));
            }

            // ---- cross-field rules that depend on what was typed (the rest is Validate())
            if (o.IsCluster)
            {
                if (forbiddenSeen)
                    foreach (string f in forbidden)
                        o.ParseProblems.Add(f + " cannot be combined with -role " + NodeRoles.Name(o.Role) + " (database credentials exist only in the hub)");
                foreach (string w in secretWordsSeen)
                    AddOnce(o.ParseProblems, "a " + w + " was passed on the command line: secrets are never taken from arguments (name a file)");
            }
            else
            {
                foreach (string c in clusterOnlyGiven)
                    AddOnce(o.ParseProblems, c + " is only used with -role city or -role dungeon");
                // outside cluster mode only the options that are cluster secrets by their own name are refused (single = today's game, byte for byte)
                foreach (string w in clusterSecretWordsSeen)
                    AddOnce(o.ParseProblems, "a " + w + " was passed on the command line: secrets are never taken from arguments (name a file)");
            }
            return o;
        }

        private static void AddOnce(List<string> list, string text)
        {
            if (!list.Contains(text))
                list.Add(text);
        }

        /// <summary>An environment variable NAME: 1 to 128 ASCII letters, digits and '_' (so a credentials text, which holds ':' and a secret, can never be taken for one).</summary>
        internal static bool IsEnvironmentVariableName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 128)
                return false;
            for (int i = 0; i < name.Length; i++)
            {
                char ch = name[i];
                bool ok = (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_';
                if (!ok)
                    return false;
            }
            return true;
        }

        private static string NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

        /// <summary>Which fixed secret word an option NAME contains, or null. Only the fixed word is ever echoed.</summary>
        private static string SecretWordOf(string lowerName)
        {
            foreach (string w in SecretWords)
                if (lowerName.IndexOf(w, StringComparison.Ordinal) >= 0)
                    return w;
            return null;
        }

        private static bool IsForbiddenInCluster(string lowerName)
        {
            foreach (string f in ForbiddenInCluster)
                if (lowerName == f)
                    return true;
            return lowerName.StartsWith("db", StringComparison.Ordinal);
        }

        private static void AddKeySources(ClusterLaunchOptions o, string value)
        {
            foreach (string part in value.Split(',', ';', ' '))
            {
                string p = part.Trim();
                if (p.Length == 0)
                    continue;
                if (p.StartsWith(KeyText.PrivatePrefix, StringComparison.Ordinal))
                {
                    AddOnce(o.ParseProblems, "-hubkey takes the hub's PUBLIC key (smpub1:...), never a private key");
                    continue;
                }
                if (o.HubKeySources.Count >= 8)
                {
                    AddOnce(o.ParseProblems, "-hubkey: at most 8 keys");
                    continue;
                }
                o.HubKeySources.Add(p);
            }
        }

        /// <summary>
        /// <c>host:port</c> with a host name, an IPv4 address or an IPv6 address in brackets; the port is 1 to 65535. No scheme, path, user info or spaces. The reason (never an echo of the text) is returned on failure.
        /// </summary>
        public static bool TryParseEndpoint(string text, out string host, out int port, out string why)
        {
            host = "";
            port = 0;
            why = "";
            if (string.IsNullOrWhiteSpace(text) || text.Length > 300)
            {
                why = "expected host:port";
                return false;
            }
            string t = text.Trim();
            string portText;
            if (t[0] == '[')
            {
                int close = t.IndexOf(']');
                if (close < 2 || close + 2 > t.Length - 1 || t[close + 1] != ':')
                {
                    why = "an IPv6 address is written [address]:port";
                    return false;
                }
                host = t.Substring(1, close - 1);
                portText = t.Substring(close + 2);
                if (!System.Net.IPAddress.TryParse(host, out System.Net.IPAddress ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6 || host.IndexOf('%') >= 0)
                {
                    why = "not an IPv6 address";
                    host = "";
                    return false;
                }
            }
            else
            {
                int colon = t.LastIndexOf(':');
                if (colon <= 0 || colon != t.IndexOf(':'))
                {
                    why = "expected host:port (an IPv6 address needs brackets)";
                    return false;
                }
                host = t.Substring(0, colon);
                portText = t.Substring(colon + 1);
                if (!IsHostName(host))
                {
                    why = "not a host name or IPv4 address";
                    host = "";
                    return false;
                }
            }
            if (portText.Length == 0 || portText.Length > 5 || !int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
            {
                why = "the port must be a number from 1 to 65535";
                host = "";
                port = 0;
                return false;
            }
            return true;
        }

        private static bool IsHostName(string host)
        {
            if (host.Length == 0 || host.Length > 253 || host[0] == '.' || host[host.Length - 1] == '.' || host[0] == '-')
                return false;
            char prev = '\0';
            foreach (char c in host)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '.';
                if (!ok || (c == '.' && prev == '.'))
                    return false;
                prev = c;
            }
            return true;
        }

        /// <summary>Every Problem with these options: what <see cref="Parse"/> found plus the rules that need the whole picture. Empty = the process may start. Pure; call it again after changing a field.</summary>
        public List<string> Validate()
        {
            var list = new List<string>(ParseProblems);
            if (!IsCluster)
                return list;
            if (HubHost.Length == 0)
                AddOnce(list, "-hub host:port is required for a " + NodeRoles.Name(Role) + " node");
            if (HubKeySources.Count == 0)
                AddOnce(list, "-hubkey is required for a " + NodeRoles.Name(Role) + " node: a node pins the hub's public key and never trusts one on first use");
            else
            {
                var literals = new List<string>();
                foreach (string src in HubKeySources)
                    if (src.StartsWith(KeyText.PublicPrefix, StringComparison.Ordinal))
                        literals.Add(src);
                    else if (src.Length > 4096 || src.IndexOf('\0') >= 0)
                        AddOnce(list, "-hubkey: not a key and not a usable file name");
                if (literals.Count > 0 && !SecureTcpClient.TryParsePins(literals, out List<byte[]> _, out string pinProblem))
                    AddOnce(list, "-hubkey: " + SafeLine(pinProblem));
            }
            if (NodeCredPath.Length == 0 && !CredentialsEnvironmentPresent)
                AddOnce(list, "no node credentials: name a file with -nodecred (owner-only permissions)");
            if (NodeCredPath.IndexOf('\0') >= 0 || NodeCredPath.Length > 4096)
                AddOnce(list, "-nodecred: not a usable file name");
            if (MaxRuns != 0 && Role != NodeRole.Dungeon)
                AddOnce(list, "-maxruns is only used with -role dungeon");
            return list;
        }

        private static string SafeLine(string s)
        {
            if (string.IsNullOrEmpty(s))
                return "invalid";
            var sb = new System.Text.StringBuilder(Math.Min(s.Length, 120));
            foreach (char c in s)
            {
                if (sb.Length >= 120)
                    break;
                sb.Append(c >= 0x20 && c < 0x7f ? c : '?');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Reads the pinned hub keys: literals are parsed, files are read with <paramref name="readAllText"/> (default <see cref="File.ReadAllText(string)"/>), one key or several per file, <c>#</c> lines ignored. The keys are PUBLIC; a problem never echoes file contents.
        /// </summary>
        public bool TryLoadHubKeys(out List<byte[]> pins, out string problem, Func<string, string> readAllText = null)
        {
            pins = null;
            problem = "";
            var texts = new List<string>();
            foreach (string src in HubKeySources)
            {
                if (src.StartsWith(KeyText.PublicPrefix, StringComparison.Ordinal))
                {
                    texts.Add(src);
                    continue;
                }
                string content;
                try
                {
                    content = (readAllText ?? File.ReadAllText)(src);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
                {
                    problem = "a -hubkey file could not be read";
                    return false;
                }
                if (content == null || content.Length > 16 * 1024)
                {
                    problem = "a -hubkey file is empty or larger than expected";
                    return false;
                }
                foreach (string line in content.Split('\n'))
                {
                    string l = line.Trim();
                    if (l.Length == 0 || l[0] == '#')
                        continue;
                    if (l.StartsWith(KeyText.PrivatePrefix, StringComparison.Ordinal))
                    {
                        problem = "a -hubkey file holds a PRIVATE key: pin the public one";
                        return false;
                    }
                    texts.Add(l);
                }
            }
            if (texts.Count == 0)
            {
                problem = "no hub key to pin";
                return false;
            }
            if (!SecureTcpClient.TryParsePins(texts, out pins, out string p))
            {
                problem = "a hub key is not valid: " + SafeLine(p);
                pins = null;
                return false;
            }
            if (pins.Count == 0)
            {
                problem = "no hub key to pin";
                return false;
            }
            return true;
        }

        /// <summary>Loads the node credentials (file; the environment variable only for a development launcher, see <see cref="NodeCredentials.TryLoad"/>). The problem never echoes the secret.</summary>
        public bool TryLoadCredentials(Func<string, string> getEnvironment, out NodeCredentials credentials, out string problem, IFileModeProbe probe = null, bool allowInsecurePermissions = false, bool allowDevelopmentEnvironment = false)
        {
            if (!NodeCredentials.TryLoad(getEnvironment, NodeCredEnv, NodeCredPath, out credentials, out problem, probe, allowInsecurePermissions, allowDevelopmentEnvironment))
                return false;
            if (!CheckCredentials(credentials, out problem))
            {
                credentials.Dispose();
                credentials = null;
                return false;
            }
            return true;
        }

        /// <summary>The credentials are the source of truth: their role must be this process's role and, when an id was given, the same id.</summary>
        public bool CheckCredentials(NodeCredentials credentials, out string problem)
        {
            problem = "";
            if (credentials == null)
            {
                problem = "no node credentials";
                return false;
            }
            if (credentials.Role != Role)
            {
                problem = "the node credentials are for another role than -role";
                return false;
            }
            if (NodeId.Length > 0 && !string.Equals(NodeId, credentials.NodeId, StringComparison.Ordinal))
            {
                problem = "the node id differs from the node credentials' id (the credentials decide: remove -nodeid or fix it)";
                return false;
            }
            return true;
        }
    }
}
#endif
