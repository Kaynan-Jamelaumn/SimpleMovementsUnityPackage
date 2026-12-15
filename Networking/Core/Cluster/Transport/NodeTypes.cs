#if SM_CLUSTER
using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// What a node is for. The role is part of the secure channel's prologue, of the node secret and of the proof, so a node cannot pass for another role.
    /// The numbers are the BIT VALUES of <see cref="LinkRole"/> (the link's ACL takes that enumeration): a cast between the two is then harmless, but the supported conversion is <see cref="LinkAcl.FromNodeRole"/>, which answers
    /// <see cref="LinkRole.None"/> (refused everywhere) for a role that is not one of the three.
    /// </summary>
    public enum NodeRole
    {
        None = 0,
        City = 1,
        Dungeon = 2,
        /// <summary>Deferred (no zone servers this stage), but the allow-list and the handshake already know the name. Bit value 4, like <see cref="LinkRole.Zone"/>.</summary>
        Zone = 4,
    }

    public static class NodeRoles
    {
        /// <summary>Every role, in the order the hub tries their prologues.</summary>
        public static readonly NodeRole[] All = { NodeRole.City, NodeRole.Dungeon, NodeRole.Zone };

        public static string Name(NodeRole role)
        {
            switch (role)
            {
                case NodeRole.City: return "city";
                case NodeRole.Dungeon: return "dungeon";
                case NodeRole.Zone: return "zone";
                default: return "none";
            }
        }

        /// <summary>Exactly <c>city</c>, <c>dungeon</c> or <c>zone</c> (lower case, nothing else).</summary>
        public static bool TryParse(string text, out NodeRole role)
        {
            role = NodeRole.None;
            if (text == null)
                return false;
            foreach (NodeRole r in All)
                if (string.Equals(text, Name(r), StringComparison.Ordinal))
                {
                    role = r;
                    return true;
                }
            return false;
        }

        /// <summary>The handshake prologue of a role: ASCII <c>SMHUB1|link|</c> and the role name. Both ends mix it into the handshake hash, so a handshake made for one role never verifies for another.</summary>
        public static byte[] Prologue(NodeRole role) => Encoding.ASCII.GetBytes("SMHUB1|link|" + Name(role));
    }

    /// <summary>The shape of every identifier that crosses the node link. Printable ASCII and a small alphabet: nothing here needs escaping in a log line, a file or a length-prefixed field.</summary>
    public static class NodeIds
    {
        public const int MaxNodeId = 64;
        public const int MaxKid = 32;
        public const int MaxBuildId = 64;
        public const int MaxRole = 16;
        public const int MaxHubInstanceId = 64;
        public const int IncarnationChars = 32;

        private static bool Alphabet(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.';

        private static bool Check(string s, int max, Func<char, bool> ok)
        {
            if (s == null || s.Length == 0 || s.Length > max)
                return false;
            for (int i = 0; i < s.Length; i++)
                if (!ok(s[i]))
                    return false;
            return true;
        }

        /// <summary>1 to 64 characters of <c>A-Z a-z 0-9 . _ -</c> (operator assigned: <c>city-1</c>, <c>dungeon-3</c>).</summary>
        public static bool IsNodeId(string s) => Check(s, MaxNodeId, Alphabet);

        /// <summary>The id of a cluster secret: 1 to 32 characters of the same alphabet.</summary>
        public static bool IsKid(string s) => Check(s, MaxKid, Alphabet);

        /// <summary>A build id: 1 to 64 characters of the alphabet plus <c>+</c>, <c>/</c> and <c>:</c> (a version, a commit). Every value <c>BuildId.Sanitize</c> can make passes.</summary>
        public static bool IsBuildId(string s) => Check(s, MaxBuildId, c => Alphabet(c) || c == '+' || c == '/' || c == ':');

        /// <summary>1 to 16 lower case letters.</summary>
        public static bool IsRoleText(string s) => Check(s, MaxRole, c => c >= 'a' && c <= 'z');

        public static bool IsHubInstanceId(string s) => Check(s, MaxHubInstanceId, Alphabet);

        /// <summary>Exactly 32 LOWER CASE hexadecimal digits (128 random bits).</summary>
        public static bool IsIncarnation(string s)
        {
            if (s == null || s.Length != IncarnationChars)
                return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                    return false;
            }
            return true;
        }

        /// <summary>A fresh incarnation id: 128 random bits as 32 lower case hex digits (a process makes one at start).</summary>
        public static string NewIncarnationId(IRandomSource rng = null)
        {
            var b = new byte[16];
            (rng ?? SystemRandom.Instance).GetBytes(b);
            return Hex.Encode(b);
        }
    }

    /// <summary>
    /// A network in CIDR notation (<c>10.0.0.0/8</c>, <c>fd00:1::/48</c>). The address part must be a plain address that <see cref="AddressKey"/> reads (no port, no brackets, no zone: the same strict forms as everywhere else);
    /// an IPv4-mapped IPv6 network (<c>::ffff:10.0.0.0/104</c>) is turned into the IPv4 network it names, and an IPv4-mapped IPv6 ADDRESS is matched as the IPv4 address, so every spelling of one host is one host. Host bits are cleared.
    /// </summary>
    public sealed class IpCidr
    {
        private readonly byte[] network;

        private IpCidr(byte[] network, int prefix)
        {
            this.network = network;
            PrefixLength = prefix;
        }

        public bool IsV4 => network.Length == 4;

        public int PrefixLength { get; }

        /// <summary>The bytes of an address as the allow-list compares them: 4 for IPv4 (an IPv4-mapped IPv6 address is unmapped), 16 for IPv6. False for null.</summary>
        public static bool TryGetBytes(IPAddress address, out byte[] bytes)
        {
            bytes = null;
            if (address == null)
                return false;
            if (address.AddressFamily == AddressFamily.InterNetworkV6 && address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();
            if (address.AddressFamily != AddressFamily.InterNetwork && address.AddressFamily != AddressFamily.InterNetworkV6)
                return false;
            bytes = address.GetAddressBytes();
            return bytes.Length == 4 || bytes.Length == 16;
        }

        /// <summary>
        /// Reads an address TEXT the way <see cref="AddressKey"/> does (strict forms only) and returns it as an <see cref="IPAddress"/>. False for anything else, including the forms that different platforms read differently (<c>1</c>, <c>127.1</c>,
        /// hexadecimal or octal parts), a port, brackets and a zone id. <c>0.0.0.0</c> and <c>::</c> are accepted here (a network may start there) although <see cref="AddressKey"/> calls them "no address".
        /// </summary>
        public static bool TryParseAddress(string text, out IPAddress address)
        {
            address = null;
            if (string.IsNullOrEmpty(text) || text.Length > AddressKey.MaxLength)
                return false;
            int colons = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F') || c == ':' || c == '.';
                if (!ok)
                    return false;
                if (c == ':')
                    colons++;
            }
            if (colons == 1)
                return false; // a.b.c.d:port is not an address
            bool unspecified = text == "0.0.0.0" || text == "::";
            if (!unspecified && AddressKey.Parse(text).Kind == AddressKind.Unknown)
                return false;
            return IPAddress.TryParse(text, out address);
        }

        public static bool TryParse(string text, out IpCidr cidr, out string error)
        {
            cidr = null;
            error = "";
            if (string.IsNullOrEmpty(text))
            {
                error = "empty network";
                return false;
            }
            int slash = text.IndexOf('/');
            if (slash <= 0 || slash != text.LastIndexOf('/') || slash == text.Length - 1)
            {
                error = "a network is written address/length";
                return false;
            }
            string addressText = text.Substring(0, slash);
            string lengthText = text.Substring(slash + 1);
            if (lengthText.Length > 3 || (lengthText.Length > 1 && lengthText[0] == '0'))
            {
                error = "the prefix length is not a plain number";
                return false;
            }
            int prefix = 0;
            for (int i = 0; i < lengthText.Length; i++)
            {
                char c = lengthText[i];
                if (c < '0' || c > '9')
                {
                    error = "the prefix length is not a number";
                    return false;
                }
                prefix = prefix * 10 + (c - '0');
            }
            if (!TryParseAddress(addressText, out IPAddress address))
            {
                error = "not an address (plain IPv4 or IPv6 only: no port, brackets or zone)";
                return false;
            }
            bool mapped = address.AddressFamily == AddressFamily.InterNetworkV6 && address.IsIPv4MappedToIPv6;
            if (!TryGetBytes(address, out byte[] bytes))
            {
                error = "not an address";
                return false;
            }
            if (mapped)
            {
                if (prefix < 96)
                {
                    error = "an IPv4-mapped network needs a prefix of at least 96";
                    return false;
                }
                prefix -= 96;
            }
            if (prefix > bytes.Length * 8)
            {
                error = "the prefix length is longer than the address";
                return false;
            }
            var masked = (byte[])bytes.Clone();
            for (int bit = prefix; bit < masked.Length * 8; bit++)
                masked[bit >> 3] &= (byte)~(0x80 >> (bit & 7));
            cidr = new IpCidr(masked, prefix);
            return true;
        }

        public bool Contains(IPAddress address) => TryGetBytes(address, out byte[] b) && ContainsBytes(b);

        /// <summary>
        /// Membership for an address that was already turned into bytes (<see cref="TryGetBytes"/>): nothing is allocated, so judging an address against a long list costs the list's length in comparisons, not in garbage.
        /// </summary>
        public bool ContainsBytes(byte[] b)
        {
            if (b == null || b.Length != network.Length)
                return false;
            int full = PrefixLength >> 3;
            for (int i = 0; i < full; i++)
                if (b[i] != network[i])
                    return false;
            int rest = PrefixLength & 7;
            if (rest == 0)
                return true;
            int mask = (0xFF << (8 - rest)) & 0xFF;
            return (b[full] & mask) == (network[full] & mask);
        }

        public override string ToString()
        {
            string text = new IPAddress(network).ToString();
            return text + "/" + PrefixLength.ToString(CultureInfo.InvariantCulture);
        }
    }
}
#endif
