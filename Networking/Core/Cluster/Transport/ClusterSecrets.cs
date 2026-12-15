#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>Reads the Unix permission bits of a file, where the runtime can (a hub runs on .NET 8; the Unity profile has no API for it). Tests plug in their own.</summary>
    public interface IFileModeProbe
    {
        /// <summary>True with the permission bits (<c>0644</c> is 420) when they can be read.</summary>
        bool TryGetMode(string path, out int mode);
    }

    /// <summary>
    /// The default probe: calls <c>File.GetUnixFileMode</c> by REFLECTION when the runtime has it (.NET 7 and later on a Unix host), because the netstandard 2.1 profile the node code compiles against does not.
    /// It reports "cannot tell" on every other runtime and on Windows.
    /// </summary>
    public sealed class ReflectionFileModeProbe : IFileModeProbe
    {
        public static readonly ReflectionFileModeProbe Instance = new ReflectionFileModeProbe();

        private static readonly MethodInfo Method = typeof(File).GetMethod("GetUnixFileMode", new[] { typeof(string) });

        public bool TryGetMode(string path, out int mode)
        {
            mode = 0;
            if (Method == null)
                return false;
            try
            {
                object value = Method.Invoke(null, new object[] { path });
                mode = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// The cluster secrets of the HUB: a key id (kid) and 32 secret bytes for the CURRENT secret and, during a rotation, the PREVIOUS one (a node whose node secret was made from the previous secret keeps working until that secret is removed).
    /// The hub derives a node's secret from one of them (<see cref="DeriveNodeSecret"/>: the operator verb that mints a node secret); a node never sees them. They are loaded from a file by path (never from argv), the file's permissions are
    /// tightened to owner-only and checked where the runtime can, and the secret bytes appear in no message, no log line and no <see cref="ToString"/>.
    /// <para>File format: plain text, <c>#</c> comments, one secret per line: <c>kid&lt;space&gt;64 hex digits</c>. The FIRST line is the current secret, the second (optional) the previous one.</para>
    /// </summary>
    public sealed class ClusterSecrets : IDisposable
    {
        private readonly Dictionary<string, byte[]> byKid = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        public string CurrentKid { get; }

        /// <summary>The previous kid, or null.</summary>
        public string PreviousKid { get; }

        /// <summary>True when the file's permissions were checked (the owner-only bits were present after tightening). False means they could not be checked here: say so in the log.</summary>
        public bool PermissionsVerified { get; private set; }

        private ClusterSecrets(string currentKid, byte[] current, string previousKid, byte[] previous)
        {
            CurrentKid = currentKid;
            PreviousKid = previousKid;
            byKid[currentKid] = (byte[])current.Clone();
            if (previousKid != null)
                byKid[previousKid] = (byte[])previous.Clone();
        }

        /// <summary>Throws <see cref="ArgumentException"/> for a bad kid, a secret that is not 32 bytes, or the same kid twice.</summary>
        public static ClusterSecrets Create(string currentKid, byte[] current, string previousKid = null, byte[] previous = null)
        {
            if (!NodeIds.IsKid(currentKid) || current == null || current.Length != NodeAuth.SecretSize)
                throw new ArgumentException("A cluster secret needs a kid and 32 bytes.");
            if (previousKid != null)
            {
                if (!NodeIds.IsKid(previousKid) || previous == null || previous.Length != NodeAuth.SecretSize)
                    throw new ArgumentException("The previous cluster secret needs a kid and 32 bytes.");
                if (string.Equals(previousKid, currentKid, StringComparison.Ordinal))
                    throw new ArgumentException("The previous secret has the same kid as the current one.");
            }
            return new ClusterSecrets(currentKid, current, previousKid, previous);
        }

        public bool HasKid(string kid) => kid != null && byKid.ContainsKey(kid);

        public bool IsCurrent(string kid) => kid != null && string.Equals(kid, CurrentKid, StringComparison.Ordinal);

        /// <summary>The secret of a kid (the stored array: callers must not keep or change it). False for a kid that is not loaded.</summary>
        internal bool TryGetSecret(string kid, out byte[] secret)
        {
            secret = null;
            return kid != null && byKid.TryGetValue(kid, out secret);
        }

        /// <summary>The node secret for a node (the operator's <c>mint-node-secret</c>): derived from the secret of <paramref name="kid"/>. Throws <see cref="ArgumentException"/> for a kid that is not loaded or an identifier that is not valid.</summary>
        public byte[] DeriveNodeSecret(string kid, string nodeId, NodeRole role, uint serial)
        {
            if (!TryGetSecret(kid, out byte[] secret))
                throw new ArgumentException("That key id is not loaded.", nameof(kid));
            if (!NodeIds.IsNodeId(nodeId) || role == NodeRole.None)
                throw new ArgumentException("Not a valid node id or role.");
            return NodeAuth.DeriveNodeSecret(secret, nodeId, NodeRoles.Name(role), serial);
        }

        /// <summary>Never shows a secret.</summary>
        public override string ToString() => "ClusterSecrets(current=" + CurrentKid + (PreviousKid != null ? ", previous=" + PreviousKid : "") + ", secrets redacted)";

        public void Dispose()
        {
            foreach (byte[] s in byKid.Values)
                Array.Clear(s, 0, s.Length);
        }

        /// <summary>Parses the file format. The problem text never echoes a secret.</summary>
        public static bool TryParse(string text, out ClusterSecrets secrets, out string problem)
        {
            secrets = null;
            problem = "";
            if (text == null)
            {
                problem = "no cluster secrets";
                return false;
            }
            var kids = new List<string>();
            var keys = new List<byte[]>();
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int hash = line.IndexOf('#');
                if (hash >= 0)
                    line = line.Substring(0, hash);
                line = line.Trim();
                if (line.Length == 0)
                    continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                int number = i + 1;
                if (parts.Length != 2)
                {
                    problem = "line " + number + ": expected a key id and a secret (64 hex digits)";
                    return false;
                }
                if (!NodeIds.IsKid(parts[0]))
                {
                    problem = "line " + number + ": the key id must be 1 to 32 characters of letters, digits, '.', '_' or '-'";
                    return false;
                }
                if (parts[1].Length != 2 * NodeAuth.SecretSize || !Hex.TryDecode(parts[1], out byte[] secret))
                {
                    problem = "line " + number + ": the secret must be exactly 64 hex digits";
                    return false;
                }
                if (kids.Contains(parts[0]))
                {
                    problem = "line " + number + ": the key id appears twice";
                    return false;
                }
                kids.Add(parts[0]);
                keys.Add(secret);
            }
            if (kids.Count == 0)
            {
                problem = "the file holds no secret";
                return false;
            }
            if (kids.Count > 2)
            {
                problem = "at most two secrets are accepted (current and previous)";
                return false;
            }
            secrets = Create(kids[0], keys[0], kids.Count > 1 ? kids[1] : null, kids.Count > 1 ? keys[1] : null);
            foreach (byte[] k in keys)
                Array.Clear(k, 0, k.Length);
            return true;
        }

        /// <summary>
        /// Loads the secrets from a file by path. First the file's permissions are tightened to owner-only (best effort, <see cref="FilePermissions"/>); then, where the runtime can read them (<paramref name="probe"/>), a file that is still readable by
        /// its group or by others is REFUSED unless <paramref name="allowInsecurePermissions"/> (a development convenience). Where the permissions cannot be read, the file loads and <see cref="PermissionsVerified"/> is false (the caller logs it).
        /// </summary>
        public static bool TryLoadFile(string path, out ClusterSecrets secrets, out string problem, IFileModeProbe probe = null, bool allowInsecurePermissions = false)
        {
            secrets = null;
            problem = "";
            if (string.IsNullOrEmpty(path))
            {
                problem = "no cluster secret file was named";
                return false;
            }
            try
            {
                if (!File.Exists(path))
                {
                    problem = "the cluster secret file does not exist";
                    return false;
                }
                FilePermissions.TryRestrict(path, FilePermissions.OwnerOnlyFile);
                bool verified = false;
                if ((probe ?? ReflectionFileModeProbe.Instance).TryGetMode(path, out int mode))
                {
                    verified = true;
                    if ((mode & 0x3F) != 0 && !allowInsecurePermissions)
                    {
                        problem = "the cluster secret file is readable by its group or by others and could not be restricted: make it owner-only (0600)";
                        return false;
                    }
                }
                byte[] raw = ReadBounded(path, 4096);
                if (raw == null)
                {
                    problem = "the cluster secret file is larger than expected";
                    return false;
                }
                string text;
                try
                {
                    text = new UTF8Encoding(false, true).GetString(raw);
                }
                catch (ArgumentException)
                {
                    problem = "the cluster secret file is not text";
                    return false;
                }
                finally
                {
                    Array.Clear(raw, 0, raw.Length);
                }
                if (text.Length > 0 && text[0] == (char)0xFEFF)
                    text = text.Substring(1);
                if (!TryParse(text, out secrets, out problem))
                    return false;
                secrets.PermissionsVerified = verified;
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                problem = "the cluster secret file could not be read";
                return false;
            }
        }

        private static byte[] ReadBounded(string path, int max)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var buffer = new byte[max + 1];
                int total = 0;
                while (total < buffer.Length)
                {
                    int n = stream.Read(buffer, total, buffer.Length - total);
                    if (n <= 0)
                        break;
                    total += n;
                }
                if (total > max)
                    return null;
                var result = new byte[total];
                Buffer.BlockCopy(buffer, 0, result, 0, total);
                Array.Clear(buffer, 0, buffer.Length);
                return result;
            }
        }
    }

    /// <summary>
    /// What a NODE holds: its identity and its node secret (never the cluster secret). The operator's <c>mint-node-secret</c> writes it as text (<c>smnode1:nodeId:role:serial:kid:64hex</c>); the node loads it from an environment variable or a file,
    /// never from its arguments. The secret appears in no <see cref="ToString"/>, log line or exception.
    /// </summary>
    public sealed class NodeCredentials : IDisposable
    {
        public const string TextPrefix = "smnode1:";

        private readonly byte[] secret;

        public string NodeId { get; }
        public NodeRole Role { get; }
        public uint Serial { get; }
        public string Kid { get; }

        private NodeCredentials(string nodeId, NodeRole role, uint serial, string kid, byte[] secret)
        {
            NodeId = nodeId;
            Role = role;
            Serial = serial;
            Kid = kid;
            this.secret = (byte[])secret.Clone();
        }

        public static NodeCredentials Create(string nodeId, NodeRole role, uint serial, string kid, byte[] nodeSecret)
        {
            if (!NodeIds.IsNodeId(nodeId) || role == NodeRole.None || !NodeIds.IsKid(kid) || nodeSecret == null || nodeSecret.Length != NodeAuth.SecretSize)
                throw new ArgumentException("Not valid node credentials.");
            return new NodeCredentials(nodeId, role, serial, kid, nodeSecret);
        }

        /// <summary>The proof for the NodeHello on a channel.</summary>
        public byte[] ComputeProof(byte[] channelBinding) => NodeAuth.ComputeProof(secret, channelBinding, NodeId, NodeRoles.Name(Role), Serial);

        /// <summary>The text the operator hands to the node (it contains the node secret: protect it like a key).</summary>
        public string ToText() => TextPrefix + NodeId + ":" + NodeRoles.Name(Role) + ":" + Serial.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Kid + ":" + Hex.Encode(secret);

        public static bool TryParse(string text, out NodeCredentials credentials, out string problem)
        {
            credentials = null;
            problem = "";
            string t = (text ?? "").Trim();
            if (!t.StartsWith(TextPrefix, StringComparison.Ordinal))
            {
                problem = "node credentials start with " + TextPrefix;
                return false;
            }
            string[] parts = t.Substring(TextPrefix.Length).Split(':');
            if (parts.Length != 5)
            {
                problem = "node credentials are smnode1:nodeId:role:serial:kid:secret";
                return false;
            }
            if (!NodeIds.IsNodeId(parts[0]) || !NodeRoles.TryParse(parts[1], out NodeRole role) || !NodeIds.IsKid(parts[3]))
            {
                problem = "the node id, role or key id of the credentials is not valid";
                return false;
            }
            if (parts[2].Length == 0 || parts[2].Length > 10 || !uint.TryParse(parts[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out uint serial))
            {
                problem = "the serial of the credentials is not a number";
                return false;
            }
            if (parts[4].Length != 2 * NodeAuth.SecretSize || !Hex.TryDecode(parts[4], out byte[] secretBytes))
            {
                problem = "the secret of the credentials must be exactly 64 hex digits";
                return false;
            }
            credentials = new NodeCredentials(parts[0], role, serial, parts[3], secretBytes);
            Array.Clear(secretBytes, 0, secretBytes.Length);
            return true;
        }

        /// <summary>
        /// Finds the credentials: the FILE (owner-only permissions are applied and checked as for <see cref="ClusterSecrets.TryLoadFile"/>); a launcher that has the text itself (stdin) calls <see cref="TryParse"/>.
        /// An ENVIRONMENT VARIABLE is read only when <paramref name="allowDevelopmentEnvironment"/> is set (a development launcher): an environment is readable by every process of the same user (<c>/proc/PID/environ</c>) and is inherited by every
        /// child the game server spawns, so DESIGN2 section 7 keeps node secrets out of it. A variable that is set but not allowed is ignored (the file is used) and the problem says so. False with a problem that never echoes the secret.
        /// </summary>
        public static bool TryLoad(Func<string, string> getEnvironment, string environmentName, string filePath, out NodeCredentials credentials, out string problem, IFileModeProbe probe = null, bool allowInsecurePermissions = false, bool allowDevelopmentEnvironment = false)
        {
            credentials = null;
            problem = "";
            try
            {
                string fromEnvironment = getEnvironment != null && !string.IsNullOrEmpty(environmentName) ? getEnvironment(environmentName) : null;
                bool environmentIgnored = false;
                if (!string.IsNullOrWhiteSpace(fromEnvironment))
                {
                    if (allowDevelopmentEnvironment)
                        return TryParse(fromEnvironment, out credentials, out problem);
                    environmentIgnored = true;
                }
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                {
                    problem = environmentIgnored
                        ? "node credentials are not read from the " + environmentName + " environment variable (an environment is readable by every process of the same user and inherited by every child): name a file with owner-only permissions"
                        : "no node credentials: name a file with owner-only permissions" + (string.IsNullOrEmpty(environmentName) ? "" : " (the " + environmentName + " environment variable is read only by a development launcher)");
                    return false;
                }
                FilePermissions.TryRestrict(filePath, FilePermissions.OwnerOnlyFile);
                if ((probe ?? ReflectionFileModeProbe.Instance).TryGetMode(filePath, out int mode) && (mode & 0x3F) != 0 && !allowInsecurePermissions)
                {
                    problem = "the node credentials file is readable by its group or by others and could not be restricted: make it owner-only (0600)";
                    return false;
                }
                FileInfo info = new FileInfo(filePath);
                if (info.Length > 1024)
                {
                    problem = "the node credentials file is larger than expected";
                    return false;
                }
                string text = File.ReadAllText(filePath);
                foreach (string line in text.Split('\n'))
                {
                    string l = line.Trim();
                    if (l.Length == 0 || l.StartsWith("#", StringComparison.Ordinal))
                        continue;
                    return TryParse(l, out credentials, out problem);
                }
                problem = "the node credentials file holds no credentials";
                return false;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                problem = "the node credentials file could not be read";
                return false;
            }
        }

        public override string ToString() => "NodeCredentials(" + NodeId + ", " + NodeRoles.Name(Role) + ", serial " + Serial.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", secret redacted)";

        public void Dispose() => Array.Clear(secret, 0, secret.Length);
    }
}
#endif
