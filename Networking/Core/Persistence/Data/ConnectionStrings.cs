using System;
using System.Collections.Generic;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>
    /// What this package needs to know about a database connection string, read the way the DRIVER reads it (a <c>key=value;key=value</c> list: keys without case, spaces or underscores, white space around the <c>=</c>, values in single or
    /// double quotes with the quote doubled to write it): is a password in it (a build must never carry one, a command line must not), and is a link to ANOTHER machine protected by TLS. A substring search for <c>password=</c> misses
    /// <c>Password = x</c>, <c>PSW=x</c> and a tab before the <c>=</c>, all of which the driver reads as a password.
    /// </summary>
    public static class ConnectionStrings
    {
        /// <summary>The keys whose value is a secret (after <see cref="NormalizeKey"/>): the driver's <c>Password</c> and its synonyms <c>Pwd</c> and <c>Psw</c>, and the password of a client key.</summary>
        private static readonly string[] SecretKeys = { "password", "pwd", "psw", "sslpassword" };

        /// <summary>A key as it is compared: lower case, with spaces, tabs, underscores and hyphens removed (<c>SSL Mode</c> = <c>sslmode</c> = <c>ssl_mode</c>).</summary>
        public static string NormalizeKey(string key)
        {
            var sb = new StringBuilder(key == null ? 0 : key.Length);
            foreach (char c in key ?? "")
            {
                if (char.IsWhiteSpace(c) || c == '_' || c == '-')
                    continue;
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>The pairs of a connection string, keys normalised, values unquoted. A malformed tail is read as far as it goes (never throws).</summary>
        public static List<KeyValuePair<string, string>> Parse(string text)
        {
            var list = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrEmpty(text))
                return list;
            int i = 0;
            int n = text.Length;
            while (i < n)
            {
                while (i < n && (text[i] == ';' || char.IsWhiteSpace(text[i])))
                    i++;
                int keyStart = i;
                while (i < n && text[i] != '=' && text[i] != ';')
                    i++;
                string key = text.Substring(keyStart, i - keyStart);
                if (i >= n || text[i] == ';')
                {
                    if (NormalizeKey(key).Length > 0)
                        list.Add(new KeyValuePair<string, string>(NormalizeKey(key), ""));
                    continue;
                }
                i++; // '='
                while (i < n && char.IsWhiteSpace(text[i]))
                    i++;
                string value;
                if (i < n && (text[i] == '"' || text[i] == '\''))
                {
                    char quote = text[i++];
                    var sb = new StringBuilder();
                    while (i < n)
                    {
                        if (text[i] == quote)
                        {
                            if (i + 1 < n && text[i + 1] == quote)
                            {
                                sb.Append(quote);
                                i += 2;
                                continue;
                            }
                            i++;
                            break;
                        }
                        sb.Append(text[i++]);
                    }
                    value = sb.ToString();
                    while (i < n && text[i] != ';')
                        i++;
                }
                else
                {
                    int valueStart = i;
                    while (i < n && text[i] != ';')
                        i++;
                    value = text.Substring(valueStart, i - valueStart).Trim();
                }
                list.Add(new KeyValuePair<string, string>(NormalizeKey(key), value));
            }
            return list;
        }

        /// <summary>The value of the last pair whose normalised key is one of <paramref name="names"/> (the driver lets a later duplicate win); null when none.</summary>
        public static string Get(string text, params string[] names)
        {
            string found = null;
            foreach (KeyValuePair<string, string> kv in Parse(text))
                foreach (string name in names)
                    if (kv.Key == name)
                        found = kv.Value;
            return found;
        }

        /// <summary>Does the connection string carry a non-empty password (under any spelling the driver accepts)?</summary>
        public static bool HasPassword(string connectionString)
        {
            foreach (KeyValuePair<string, string> kv in Parse(connectionString))
                foreach (string secret in SecretKeys)
                    if (kv.Key == secret && kv.Value.Length > 0)
                        return true;
            return false;
        }

        /// <summary>Is this host this machine (a loopback address, <c>localhost</c>, or a Unix socket folder)? A link to it never leaves the machine.</summary>
        public static bool IsLoopbackHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
                return true; // no host: the driver's local default
            foreach (string part in host.Split(','))
            {
                string h = part.Trim().Trim('[', ']');
                if (h.Length == 0)
                    continue;
                bool local = h.StartsWith("/", StringComparison.Ordinal) || string.Equals(h, "localhost", StringComparison.OrdinalIgnoreCase) || h == "::1" || h.StartsWith("127.", StringComparison.Ordinal);
                if (!local)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// A reason (a fixed sentence, never the connection string) when this PostgreSQL connection string reaches ANOTHER machine without verified TLS, else null. The driver's default (<c>SSL Mode=Prefer</c>) asks for TLS,
        /// does not check the certificate and falls back to plain text, so a person on the path could read every password hash and token hash of the game and write any password hash (a takeover). Accepted: <c>VerifyFull</c>,
        /// <c>VerifyCA</c>, or <c>Require</c> with the certificate checked (no <c>Trust Server Certificate</c>). A loopback host is not checked.
        /// </summary>
        public static string TlsProblem(string connectionString)
        {
            string host = Get(connectionString, "host", "server");
            if (IsLoopbackHost(host))
                return null;
            string mode = (Get(connectionString, "sslmode") ?? "").Trim().ToLowerInvariant();
            bool trust = IsTrue(Get(connectionString, "trustservercertificate"));
            if (mode == "verifyfull" || mode == "verify-full" || mode == "verifyca" || mode == "verify-ca")
                return null;
            if (mode == "require" && !trust)
                return null;
            return "The database is on another machine and the connection is not protected by verified TLS (the driver's default, SSL Mode=Prefer, falls back to plain text and does not check the certificate): add 'SSL Mode=VerifyFull' (and 'Root Certificate=<ca file>' for a private CA) to the connection string, " +
                   "or set SM_DB_ALLOW_INSECURE=1 to accept the risk on a network you trust.";
        }

        private static bool IsTrue(string v)
        {
            v = (v ?? "").Trim().ToLowerInvariant();
            return v == "true" || v == "yes" || v == "1" || v == "on";
        }
    }
}
