#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>One line of the allow-list: a node the hub is willing to talk to, and everything it must match.</summary>
    public sealed class NodeEntry
    {
        public string NodeId { get; }
        public NodeRole Role { get; }
        /// <summary>Part of the node secret's derivation: bump it and the old node secret (and the live link) is dead.</summary>
        public uint Serial { get; }
        /// <summary>The networks this node may connect from.</summary>
        public IReadOnlyList<IpCidr> Cidrs { get; }
        /// <summary>The address clients are sent to for this node (the hub, not the node, says where a node lives).</summary>
        public string AdvertiseHost { get; }
        public int AdvertisePort { get; }
        /// <summary>The key id the node's secret was minted from (informational: the hub accepts any loaded key id).</summary>
        public string Kid { get; }
        public bool Revoked { get; }
        /// <summary>The line of the file (0 when made in code).</summary>
        public int Line { get; }
        /// <summary>The operator wrote the bare word <c>wide</c>: the entry's networks may be wider than /8 (IPv4) or /32 (IPv6) on purpose.</summary>
        public bool Wide { get; }

        public NodeEntry(string nodeId, NodeRole role, uint serial, IReadOnlyList<IpCidr> cidrs, string advertiseHost, int advertisePort, string kid, bool revoked, int line = 0, bool wide = false)
        {
            Wide = wide;
            NodeId = nodeId;
            Role = role;
            Serial = serial;
            Cidrs = cidrs;
            AdvertiseHost = advertiseHost;
            AdvertisePort = advertisePort;
            Kid = kid;
            Revoked = revoked;
            Line = line;
        }

        public bool AllowsAddress(IPAddress address) => IpCidr.TryGetBytes(address, out byte[] b) && AllowsBytes(b);

        private bool AllowsBytes(byte[] b)
        {
            for (int i = 0; i < Cidrs.Count; i++)
                if (Cidrs[i].ContainsBytes(b))
                    return true;
            return false;
        }
    }

    /// <summary>An error in an allow-list file: the 1-based line (0 = the file as a whole) and a message that never echoes more than a short, cleaned token.</summary>
    public sealed class NodeAllowListError
    {
        public int Line { get; }
        public string Message { get; }

        public NodeAllowListError(int line, string message)
        {
            Line = line;
            Message = message;
        }

        public override string ToString() => Line > 0 ? "line " + Line.ToString(CultureInfo.InvariantCulture) + ": " + Message : Message;
    }

    /// <summary>An immutable picture of the allow-list. A reload makes a NEW snapshot and swaps it in atomically (see <see cref="NodeAllowListHolder"/>); a reader that holds one never sees a half-applied file.</summary>
    public sealed class NodeAllowListSnapshot
    {
        public static readonly NodeAllowListSnapshot Empty = new NodeAllowListSnapshot(new NodeEntry[0], 0);

        private readonly Dictionary<string, NodeEntry> byId;
        private readonly IpCidr[] allowedNetworks;

        public IReadOnlyList<NodeEntry> Entries { get; }

        /// <summary>Counts snapshots made by one holder (1 for the first file that loaded).</summary>
        public long Version { get; }

        public int Count => Entries.Count;

        public NodeAllowListSnapshot(IReadOnlyList<NodeEntry> entries, long version)
        {
            Entries = entries;
            Version = version;
            byId = new Dictionary<string, NodeEntry>(entries.Count, StringComparer.Ordinal);
            var nets = new List<IpCidr>();
            foreach (NodeEntry e in entries)
            {
                byId[e.NodeId] = e;
                if (!e.Revoked)
                    nets.AddRange(e.Cidrs);
            }
            allowedNetworks = nets.ToArray();
        }

        public bool TryGet(string nodeId, out NodeEntry entry)
        {
            entry = null;
            return nodeId != null && byId.TryGetValue(nodeId, out entry);
        }

        /// <summary>
        /// Is this source address inside the networks of ANY node that is not revoked? This is the check the accept loop makes BEFORE a byte is read. The address is normalised first (an IPv4-mapped IPv6 address is the IPv4 address); an address
        /// that is not an address at all (null, unspecified, unreadable by <see cref="AddressKey"/>) is refused.
        /// </summary>
        public bool AllowsAddress(IPAddress address)
        {
            if (address == null || AddressKey.Parse(address.ToString()).Kind == AddressKind.Unknown)
                return false;
            if (!IpCidr.TryGetBytes(address, out byte[] b)) // normalised ONCE: nothing below allocates, whatever the length of the list
                return false;
            for (int i = 0; i < allowedNetworks.Length; i++)
                if (allowedNetworks[i].ContainsBytes(b))
                    return true;
            return false;
        }

        /// <summary>True when the node is unknown or revoked: nothing may stay connected under that id.</summary>
        public bool IsRevoked(string nodeId) => !TryGet(nodeId, out NodeEntry e) || e.Revoked;

        /// <summary>
        /// May a live link that authenticated with this role and serial stay up? False when the node was removed, revoked, or its role or serial changed (the node secret it proved is no longer the one the operator minted).
        /// </summary>
        public bool IsAuthorized(string nodeId, NodeRole role, uint serial) => TryGet(nodeId, out NodeEntry e) && !e.Revoked && e.Role == role && e.Serial == serial;

        /// <summary>
        /// The same, and the link's SOURCE ADDRESS must still be inside the networks of the node's entry. An operator cuts a compromised host off by revoking the node, bumping its serial OR moving/narrowing its <c>cidr=</c>; the last of the
        /// three must end a link that is already up, not only stop the next connect.
        /// </summary>
        public bool IsAuthorized(string nodeId, NodeRole role, uint serial, IPAddress sourceAddress) =>
            TryGet(nodeId, out NodeEntry e) && !e.Revoked && e.Role == role && e.Serial == serial && e.AllowsAddress(sourceAddress);
    }

    public sealed class NodeAllowListParseResult
    {
        public NodeAllowListSnapshot Snapshot { get; }
        public IReadOnlyList<NodeAllowListError> Errors { get; }
        public bool IsValid => Errors.Count == 0;

        public NodeAllowListParseResult(NodeAllowListSnapshot snapshot, IReadOnlyList<NodeAllowListError> errors)
        {
            Snapshot = snapshot;
            Errors = errors;
        }
    }

    /// <summary>
    /// A hand-written parser of the allow-list file the operator edits:
    /// <code>
    /// # a comment
    /// node city-1 role=city serial=1 cidr=10.0.0.0/24,fd00::/48 advertise=play.example.com:7777 kid=k1
    /// node dungeon-3 role=dungeon serial=4 cidr=10.0.1.7/32 advertise=10.0.1.7:7778 kid=k1 revoked
    /// </code>
    /// One entry per line; every key is required exactly once; <c>revoked</c> and <c>wide</c> are optional bare words (<c>wide</c> says a network shorter than /8 (IPv4) or /32 (IPv6) is meant); <c>#</c> starts a comment. A file with ANY error is refused as a whole (the errors carry line numbers), so a half-valid file never
    /// becomes the allow-list. Duplicate node ids (compared without regard to case) are refused. The parser is bounded (file, line, entry and network counts) and never throws.
    /// </summary>
    public static class NodeAllowListParser
    {
        public const int MaxFileBytes = 1024 * 1024;
        public const int MaxLineChars = 2048;
        public const int MaxEntries = 1024;
        public const int MaxCidrsPerEntry = 16;
        public const int MaxErrors = 50;
        /// <summary>The widest network an entry may name: the accept-time filter is the only defence that runs before any cryptography, and a network shorter than this (a typo, a copy-paste from a development file) turns it into "everybody".</summary>
        public const int MinPrefixV4 = 8;
        public const int MinPrefixV6 = 32;

        public static NodeAllowListParseResult Parse(string text, long version = 1)
        {
            var errors = new List<NodeAllowListError>();
            var entries = new List<NodeEntry>();
            if (text == null)
            {
                errors.Add(new NodeAllowListError(0, "no allow-list text"));
                return new NodeAllowListParseResult(NodeAllowListSnapshot.Empty, errors);
            }
            if (text.Length > MaxFileBytes)
            {
                errors.Add(new NodeAllowListError(0, "the file is larger than " + MaxFileBytes.ToString(CultureInfo.InvariantCulture) + " bytes"));
                return new NodeAllowListParseResult(NodeAllowListSnapshot.Empty, errors);
            }
            if (text.Length > 0 && text[0] == (char)0xFEFF)
                text = text.Substring(1);
            var seenIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (errors.Count >= MaxErrors)
                {
                    errors.Add(new NodeAllowListError(0, "too many errors: the rest of the file was not read"));
                    break;
                }
                int number = i + 1;
                string line = lines[i];
                if (line.Length > MaxLineChars)
                {
                    errors.Add(new NodeAllowListError(number, "the line is longer than " + MaxLineChars.ToString(CultureInfo.InvariantCulture) + " characters"));
                    continue;
                }
                int hash = line.IndexOf('#');
                string body = (hash >= 0 ? line.Substring(0, hash) : line).Trim(' ', '\t', '\r');
                if (body.Length == 0)
                    continue;
                if (!ControlFree(body))
                {
                    errors.Add(new NodeAllowListError(number, "the line holds a control character"));
                    continue;
                }
                if (entries.Count >= MaxEntries)
                {
                    errors.Add(new NodeAllowListError(number, "more than " + MaxEntries.ToString(CultureInfo.InvariantCulture) + " nodes"));
                    break;
                }
                NodeEntry entry = ParseLine(body, number, errors);
                if (entry == null)
                    continue;
                if (seenIds.TryGetValue(entry.NodeId, out int firstLine))
                {
                    errors.Add(new NodeAllowListError(number, "the node id '" + entry.NodeId + "' is already defined on line " + firstLine.ToString(CultureInfo.InvariantCulture) + " (ids are compared without regard to case)"));
                    continue;
                }
                seenIds[entry.NodeId] = number;
                entries.Add(entry);
            }
            if (errors.Count > 0)
                return new NodeAllowListParseResult(NodeAllowListSnapshot.Empty, errors);
            return new NodeAllowListParseResult(new NodeAllowListSnapshot(entries, version), errors);
        }

        private static bool ControlFree(string s)
        {
            for (int i = 0; i < s.Length; i++)
                if ((s[i] < 0x20 && s[i] != '\t') || s[i] == 0x7f)
                    return false;
            return true;
        }

        private static string Shorten(string token)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < token.Length && i < 24; i++)
            {
                char c = token[i];
                sb.Append(c >= 0x20 && c < 0x7f ? c : '?');
            }
            if (token.Length > 24)
                sb.Append("...");
            return sb.ToString();
        }

        private static NodeEntry ParseLine(string body, int number, List<NodeAllowListError> errors)
        {
            string[] tokens = body.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (!string.Equals(tokens[0], "node", StringComparison.Ordinal))
            {
                errors.Add(new NodeAllowListError(number, "unknown directive '" + Shorten(tokens[0]) + "' (a line starts with 'node')"));
                return null;
            }
            if (tokens.Length < 2)
            {
                errors.Add(new NodeAllowListError(number, "a node line needs an id"));
                return null;
            }
            int before = errors.Count;
            string id = tokens[1];
            if (!NodeIds.IsNodeId(id))
                errors.Add(new NodeAllowListError(number, "the node id '" + Shorten(id) + "' must be 1 to 64 characters of letters, digits, '.', '_' or '-'"));

            string roleText = null, serialText = null, cidrText = null, advertiseText = null, kidText = null;
            bool revoked = false;
            bool sawRevoked = false;
            bool wide = false;
            for (int t = 2; t < tokens.Length; t++)
            {
                string token = tokens[t];
                if (string.Equals(token, "wide", StringComparison.Ordinal))
                {
                    if (wide)
                        errors.Add(new NodeAllowListError(number, "'wide' appears twice"));
                    wide = true;
                    continue;
                }
                if (string.Equals(token, "revoked", StringComparison.Ordinal))
                {
                    if (sawRevoked)
                        errors.Add(new NodeAllowListError(number, "'revoked' appears twice"));
                    sawRevoked = true;
                    revoked = true;
                    continue;
                }
                int eq = token.IndexOf('=');
                if (eq <= 0)
                {
                    errors.Add(new NodeAllowListError(number, "unexpected '" + Shorten(token) + "' (expected key=value or 'revoked')"));
                    continue;
                }
                string key = token.Substring(0, eq);
                string value = token.Substring(eq + 1);
                switch (key)
                {
                    case "role": roleText = Assign(roleText, value, key, number, errors); continue;
                    case "serial": serialText = Assign(serialText, value, key, number, errors); continue;
                    case "cidr": cidrText = Assign(cidrText, value, key, number, errors); continue;
                    case "advertise": advertiseText = Assign(advertiseText, value, key, number, errors); continue;
                    case "kid": kidText = Assign(kidText, value, key, number, errors); continue;
                    default:
                        errors.Add(new NodeAllowListError(number, "unknown key '" + Shorten(key) + "'"));
                        continue;
                }
            }
            if (roleText == null) errors.Add(new NodeAllowListError(number, "missing role=..."));
            if (serialText == null) errors.Add(new NodeAllowListError(number, "missing serial=..."));
            if (cidrText == null) errors.Add(new NodeAllowListError(number, "missing cidr=..."));
            if (advertiseText == null) errors.Add(new NodeAllowListError(number, "missing advertise=host:port"));
            if (kidText == null) errors.Add(new NodeAllowListError(number, "missing kid=..."));

            NodeRole role = NodeRole.None;
            if (roleText != null && !NodeRoles.TryParse(roleText, out role))
                errors.Add(new NodeAllowListError(number, "the role '" + Shorten(roleText) + "' is not city, dungeon or zone"));
            uint serial = 0;
            if (serialText != null && !TryParseSerial(serialText, out serial))
                errors.Add(new NodeAllowListError(number, "the serial must be a number from 0 to 4294967295"));
            var cidrs = new List<IpCidr>();
            if (cidrText != null)
            {
                string[] parts = cidrText.Split(',');
                if (parts.Length > MaxCidrsPerEntry)
                    errors.Add(new NodeAllowListError(number, "more than " + MaxCidrsPerEntry.ToString(CultureInfo.InvariantCulture) + " networks"));
                else
                    foreach (string part in parts)
                    {
                        if (!IpCidr.TryParse(part, out IpCidr c, out string why))
                            errors.Add(new NodeAllowListError(number, "the network '" + Shorten(part) + "': " + why));
                        else if (!wide && c.PrefixLength < (c.IsV4 ? MinPrefixV4 : MinPrefixV6))
                            errors.Add(new NodeAllowListError(number, "the network '" + Shorten(part) + "' is wider than any node's host can need (at least /" + MinPrefixV4.ToString(CultureInfo.InvariantCulture) + " for IPv4, /" + MinPrefixV6.ToString(CultureInfo.InvariantCulture) + " for IPv6): the filter at accept would let (almost) everybody in; a node is a host, use /24 to /32 (/64 to /128), or write the word 'wide' on the line if this is meant"));
                        else
                            cidrs.Add(c);
                    }
            }
            string host = null;
            int port = 0;
            if (advertiseText != null && !TryParseAdvertise(advertiseText, out host, out port))
                errors.Add(new NodeAllowListError(number, "advertise must be host:port (a name or address, a port from 1 to 65535)"));
            if (kidText != null && !NodeIds.IsKid(kidText))
                errors.Add(new NodeAllowListError(number, "the kid must be 1 to 32 characters of letters, digits, '.', '_' or '-'"));
            if (errors.Count > before)
                return null;
            return new NodeEntry(id, role, serial, cidrs, host, port, kidText, revoked, number, wide);
        }

        private static string Assign(string current, string value, string key, int number, List<NodeAllowListError> errors)
        {
            if (current != null)
            {
                errors.Add(new NodeAllowListError(number, "'" + key + "' appears twice"));
                return current;
            }
            if (value.Length == 0)
            {
                errors.Add(new NodeAllowListError(number, "'" + key + "' has no value"));
                return "";
            }
            return value;
        }

        private static bool TryParseSerial(string text, out uint serial)
        {
            serial = 0;
            if (text.Length == 0 || text.Length > 10 || (text.Length > 1 && text[0] == '0'))
                return false;
            return uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out serial);
        }

        /// <summary><c>host:port</c> or <c>[ipv6]:port</c>: a host name (letters, digits, '.', '-', '_') or a strict IP address, and a port from 1 to 65535.</summary>
        public static bool TryParseAdvertise(string text, out string host, out int port)
        {
            host = null;
            port = 0;
            if (string.IsNullOrEmpty(text) || text.Length > 300)
                return false;
            int colon = text.LastIndexOf(':');
            if (colon <= 0 || colon == text.Length - 1)
                return false;
            string h = text.Substring(0, colon);
            string p = text.Substring(colon + 1);
            if (p.Length > 5 || (p.Length > 1 && p[0] == '0'))
                return false;
            int value = 0;
            for (int i = 0; i < p.Length; i++)
            {
                if (p[i] < '0' || p[i] > '9')
                    return false;
                value = value * 10 + (p[i] - '0');
            }
            if (value < 1 || value > 65535)
                return false;
            if (h[0] == '[')
            {
                if (h[h.Length - 1] != ']' || h.Length < 4)
                    return false;
                string inner = h.Substring(1, h.Length - 2);
                if (inner.IndexOf(':') < 0 || !IpCidr.TryParseAddress(inner, out _))
                    return false;
                host = h;
                port = value;
                return true;
            }
            if (h.Length > 253)
                return false;
            bool allDigitsAndDots = true;
            for (int i = 0; i < h.Length; i++)
            {
                char c = h[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_';
                if (!ok)
                    return false;
                if (!((c >= '0' && c <= '9') || c == '.'))
                    allDigitsAndDots = false;
            }
            if (h[0] == '.' || h[0] == '-' || h[h.Length - 1] == '.' || h[h.Length - 1] == '-' || h.IndexOf("..", StringComparison.Ordinal) >= 0)
                return false;
            if (allDigitsAndDots && !IpCidr.TryParseAddress(h, out _))
                return false; // it looks like an address and is not a strict one (1.2.3, 999.1.1.1)
            host = h;
            port = value;
            return true;
        }
    }

    /// <summary>
    /// The live allow-list: holds the current <see cref="NodeAllowListSnapshot"/> and swaps in a new one ATOMICALLY when a file loads cleanly. A file with errors changes nothing (the old list stays: fail closed on reload, never half applied).
    /// Readers call <see cref="Current"/> once per decision. The hub calls <see cref="IsRevoked"/> on every heartbeat (and the transport on every message): a revocation takes effect on the NEXT message of a live link.
    /// </summary>
    public sealed class NodeAllowListHolder
    {
        private NodeAllowListSnapshot current;
        private long versionCounter;
        private byte[] lastHash;
        private byte[] lastFailedHash;
        private readonly object reloadGate = new object();

        public NodeAllowListHolder(NodeAllowListSnapshot initial = null)
        {
            current = initial ?? NodeAllowListSnapshot.Empty;
            versionCounter = current.Version;
        }

        public NodeAllowListSnapshot Current => Volatile.Read(ref current);

        public bool IsRevoked(string nodeId) => Current.IsRevoked(nodeId);

        public bool IsAuthorized(string nodeId, NodeRole role, uint serial) => Current.IsAuthorized(nodeId, role, serial);

        public bool IsAuthorized(string nodeId, NodeRole role, uint serial, IPAddress sourceAddress) => Current.IsAuthorized(nodeId, role, serial, sourceAddress);

        /// <summary>Parses <paramref name="text"/> and, when it is valid, makes it the allow-list (one atomic swap). Returns false and leaves the old list when it has errors.</summary>
        public bool TryLoadText(string text, out IReadOnlyList<NodeAllowListError> errors)
        {
            lock (reloadGate)
            {
                NodeAllowListParseResult result = NodeAllowListParser.Parse(text, versionCounter + 1);
                errors = result.Errors;
                if (!result.IsValid)
                    return false;
                versionCounter++;
                Volatile.Write(ref current, result.Snapshot);
                return true;
            }
        }

        /// <summary>Loads a file (bounded read, strict UTF-8). Returns false with the errors when it cannot be read or is not valid; the old list stays.</summary>
        public bool TryLoadFile(string path, out IReadOnlyList<NodeAllowListError> errors)
        {
            string text = ReadText(path, out errors, out byte[] hash);
            if (text == null)
                return false;
            if (!TryLoadText(text, out errors))
            {
                lock (reloadGate)
                    lastFailedHash = hash;
                return false;
            }
            lock (reloadGate)
            {
                lastHash = hash;
                lastFailedHash = null;
            }
            return true;
        }

        /// <summary>
        /// For a periodic call: reloads the file only when its CONTENT changed since the last successful (or last failed) load. <paramref name="changed"/> says whether the list was swapped. A file that is unchanged and was invalid reports no errors
        /// again (the caller already saw them). Returns false only for a file that cannot be read or is invalid.
        /// </summary>
        public bool ReloadIfChanged(string path, out IReadOnlyList<NodeAllowListError> errors, out bool changed)
        {
            changed = false;
            string text = ReadText(path, out errors, out byte[] hash);
            if (text == null)
                return false;
            lock (reloadGate)
            {
                if (lastHash != null && ConstantTime.AreEqual(lastHash, hash))
                    return true;
                if (lastFailedHash != null && ConstantTime.AreEqual(lastFailedHash, hash))
                {
                    errors = new NodeAllowListError[0];
                    return true;
                }
            }
            if (!TryLoadText(text, out errors))
            {
                lock (reloadGate)
                    lastFailedHash = hash;
                return false;
            }
            lock (reloadGate)
            {
                lastHash = hash;
                lastFailedHash = null;
            }
            changed = true;
            return true;
        }

        private static string ReadText(string path, out IReadOnlyList<NodeAllowListError> errors, out byte[] hash)
        {
            hash = null;
            errors = new NodeAllowListError[0];
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    errors = new[] { new NodeAllowListError(0, "the allow-list file does not exist") };
                    return null;
                }
                byte[] raw;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var buffer = new byte[NodeAllowListParser.MaxFileBytes + 1];
                    int total = 0;
                    while (total < buffer.Length)
                    {
                        int n = stream.Read(buffer, total, buffer.Length - total);
                        if (n <= 0)
                            break;
                        total += n;
                    }
                    if (total > NodeAllowListParser.MaxFileBytes)
                    {
                        errors = new[] { new NodeAllowListError(0, "the file is larger than " + NodeAllowListParser.MaxFileBytes.ToString(CultureInfo.InvariantCulture) + " bytes") };
                        return null;
                    }
                    raw = new byte[total];
                    Buffer.BlockCopy(buffer, 0, raw, 0, total);
                }
                using (SHA256 sha = SHA256.Create())
                    hash = sha.ComputeHash(raw);
                try
                {
                    return new UTF8Encoding(false, true).GetString(raw);
                }
                catch (ArgumentException)
                {
                    errors = new[] { new NodeAllowListError(0, "the file is not valid UTF-8 text") };
                    return null;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                errors = new[] { new NodeAllowListError(0, "the allow-list file could not be read") };
                return null;
            }
        }
    }
}
#endif
