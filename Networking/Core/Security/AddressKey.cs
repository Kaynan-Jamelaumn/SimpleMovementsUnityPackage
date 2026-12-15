using System;
using System.Text;

namespace GameNet.Security
{
    /// <summary>What an address text turned out to be.</summary>
    public enum AddressKind
    {
        /// <summary>No usable address (empty, garbage, too long, the unspecified address). Everybody in this class shares ONE bucket with its own limits: never exempt, never banned.</summary>
        Unknown = 0,
        /// <summary>127.0.0.0/8 or ::1. An address that CLAIMS to be loopback is not thereby exempt from anything: only the connection flag "this is the host's own client" is.</summary>
        Loopback,
        V4,
        V6,
    }

    /// <summary>What an address text turned out to be: the <see cref="Key"/> every per-address table is indexed by, and the <see cref="Coarse"/> network it belongs to.</summary>
    public readonly struct AddressInfo
    {
        /// <summary>IPv4: <c>a.b.c.d</c>. IPv6: the first 64 bits, <c>xxxx:xxxx:xxxx:xxxx/64</c> (one subscriber owns a whole /64, so an attacker cannot mint addresses by rotating the lower half). <c>loopback</c> and <c>?</c> for the special classes.</summary>
        public readonly string Key;
        /// <summary>IPv4: <c>a.b.c.0/24</c>. IPv6: the first 48 bits, <c>xxxx:xxxx:xxxx/48</c>. The same text as <see cref="Key"/> for the special classes.</summary>
        public readonly string Coarse;
        /// <summary>Which class of address this is (see <see cref="AddressKind"/>).</summary>
        public readonly AddressKind Kind;

        public AddressInfo(string key, string coarse, AddressKind kind)
        {
            Key = key;
            Coarse = coarse;
            Kind = kind;
        }

        /// <summary>A real (routable-looking) address: IPv4 or IPv6.</summary>
        public bool IsNetwork => Kind == AddressKind.V4 || Kind == AddressKind.V6;

        /// <summary>The key (so that an <see cref="AddressInfo"/> can be used where a text is wanted, in a log line for instance).</summary>
        public override string ToString() => Key;
    }

    /// <summary>
    /// One normalisation for every place that keys something by "where a client comes from" (connection caps, connect rates, hello budgets, login throttles, bans). Before this each table
    /// used whatever text the network library produced, which meant an IPv6 attacker owned 2^64 addresses per subscription, <c>::ffff:1.2.3.4</c> and <c>1.2.3.4</c> had separate quotas
    /// and bans, a port or zone id made every connection a new "address", and an EMPTY address was treated as loopback and exempt from every limit.
    /// <para>The parser is strict and total: it never throws, whatever it is given, and anything it does not recognise is <see cref="AddressKind.Unknown"/>. It does not use
    /// <c>System.Net.IPAddress</c> on purpose: that class accepts forms (<c>"1"</c>, <c>"127.1"</c>, hexadecimal and octal parts) that different platforms read differently, and a key must mean the same thing everywhere.</para>
    /// </summary>
    public static class AddressKey
    {
        /// <summary>The key of every address that could not be read.</summary>
        public const string UnknownKey = "?";
        /// <summary>The key of every loopback address (127.0.0.0/8, ::1) that was not flagged as the host's own client.</summary>
        public const string LoopbackKey = "loopback";
        /// <summary>The key of the host's own client (the connection flag, not an address): exempt from per-address caps.</summary>
        public const string LocalKey = "local";
        /// <summary>Longer texts are not addresses.</summary>
        public const int MaxLength = 64;

        /// <summary>No usable address.</summary>
        public static readonly AddressInfo Unknown = new AddressInfo(UnknownKey, UnknownKey, AddressKind.Unknown);
        /// <summary>A loopback address.</summary>
        public static readonly AddressInfo Loopback = new AddressInfo(LoopbackKey, LoopbackKey, AddressKind.Loopback);
        /// <summary>The host's own client.</summary>
        public static readonly AddressInfo Local = new AddressInfo(LocalKey, LocalKey, AddressKind.Loopback);

        /// <summary>The identity the guard uses for a connection: the host's own client is <see cref="Local"/> whatever address text it reports; everybody else is parsed.</summary>
        public static AddressInfo ForConnection(string raw, bool isLocalClient) => isLocalClient ? Local : Parse(raw);

        /// <summary>Keys that stand for MANY clients (or for none): they may be limited but never banned, because a ban would lock out everybody behind them.</summary>
        public static bool IsUnbannable(string key) =>
            string.IsNullOrEmpty(key) || key == UnknownKey || key == LoopbackKey || key == LocalKey;

        /// <summary>
        /// The network an address KEY belongs to: <c>a.b.c.d</c> gives <c>a.b.c.0/24</c>, <c>h:h:h:h/64</c> gives <c>h:h:h/48</c> (the same texts <see cref="AddressInfo.Coarse"/> has), for code that is handed
        /// the key text (not the raw address). The special keys, and any text that is not a key of this class, are returned as they are (they form a network of their own).
        /// </summary>
        public static string CoarseOfKey(string key)
        {
            if (string.IsNullOrEmpty(key))
                return UnknownKey;
            if (key.Length > MaxLength || key == UnknownKey || key == LoopbackKey || key == LocalKey)
                return key;
            if (key.EndsWith("/64", StringComparison.Ordinal))
            {
                int c1 = key.IndexOf(':');
                int c2 = c1 >= 0 ? key.IndexOf(':', c1 + 1) : -1;
                int c3 = c2 >= 0 ? key.IndexOf(':', c2 + 1) : -1;
                return c3 > 0 ? key.Substring(0, c3) + "/48" : key;
            }
            if (key.IndexOf(':') < 0)
            {
                int dots = 0;
                foreach (char c in key)
                    if (c == '.')
                        dots++;
                int last = key.LastIndexOf('.');
                if (dots == 3 && last > 0 && last < key.Length - 1)
                    return key.Substring(0, last) + ".0/24";
            }
            return key;
        }

        public static AddressInfo Parse(string raw)
        {
            if (raw == null || raw.Length > 4 * MaxLength)
                return Unknown;
            string s = raw.Trim();
            if (s.Length == 0 || s.Length > MaxLength)
                return Unknown;

            string host;
            if (s[0] == '[')
            {
                int close = s.IndexOf(']');
                if (close < 2)
                    return Unknown;
                host = s.Substring(1, close - 1);
                int after = close + 1;
                if (after < s.Length && (s[after] != ':' || !IsPort(s, after + 1)))
                    return Unknown;
                if (host.IndexOf(':') < 0)
                    return Unknown; // brackets are for IPv6 only
            }
            else
            {
                int first = s.IndexOf(':');
                if (first < 0)
                    host = s; // a.b.c.d
                else if (first == s.LastIndexOf(':'))
                {
                    // exactly one colon: a.b.c.d:port (an IPv6 address has at least two)
                    if (!IsPort(s, first + 1))
                        return Unknown;
                    host = s.Substring(0, first);
                }
                else
                    host = s; // IPv6 without brackets: no port is possible
            }

            int percent = host.IndexOf('%');
            if (percent >= 0)
            {
                if (host.IndexOf(':') < 0 || !IsZone(host, percent + 1))
                    return Unknown; // a zone id belongs to IPv6 and must look like an interface name
                host = host.Substring(0, percent);
            }
            if (host.Length == 0)
                return Unknown;
            if (host.IndexOf(':') >= 0)
                return FromV6(host);
            if (TryParseV4(host, 0, host.Length, out uint v4))
                return FromV4(v4);
            return Unknown;
        }

        // ------------------------------------------------------------------ results
        private static AddressInfo FromV4(uint v)
        {
            if (v == 0)
                return Unknown; // 0.0.0.0 is "no address", not a client
            if ((v >> 24) == 127)
                return Loopback;
            string a = ((v >> 24) & 255).ToString();
            string b = ((v >> 16) & 255).ToString();
            string c = ((v >> 8) & 255).ToString();
            string d = (v & 255).ToString();
            return new AddressInfo(a + "." + b + "." + c + "." + d, a + "." + b + "." + c + ".0/24", AddressKind.V4);
        }

        private static AddressInfo FromV6(string host)
        {
            var g = new int[8];
            if (!TryParseV6(host, g))
                return Unknown;
            if (g[0] == 0 && g[1] == 0 && g[2] == 0 && g[3] == 0 && g[4] == 0 && g[5] == 0xffff)
                return FromV4((uint)((g[6] << 16) | g[7])); // ::ffff:a.b.c.d is the IPv4 address a.b.c.d
            if (g[0] == 0 && g[1] == 0 && g[2] == 0 && g[3] == 0 && g[4] == 0 && g[5] == 0 && g[6] == 0)
            {
                if (g[7] == 1)
                    return Loopback; // ::1
                if (g[7] == 0)
                    return Unknown; // ::
            }
            // An IPv4 client behind a gateway that writes its address into an IPv6 source (NAT64 64:ff9b::/96, 6to4 2002::/16) is that IPv4 address: filed by the gateway's /64 and /48 every client of the internet behind it would be
            // one household. (An embedded loopback or all-zero address is nobody's: Unknown, never Loopback, which a guard may treat as trusted.)
            if (g[0] == 0x0064 && g[1] == 0xff9b && g[2] == 0 && g[3] == 0 && g[4] == 0 && g[5] == 0)
                return EmbeddedV4((uint)((g[6] << 16) | g[7]));
            if (g[0] == 0x2002)
                return EmbeddedV4((uint)((g[1] << 16) | g[2]));
            string h0 = Hex4(g[0]), h1 = Hex4(g[1]), h2 = Hex4(g[2]);
            return new AddressInfo(h0 + ":" + h1 + ":" + h2 + ":" + Hex4(g[3]) + "/64", h0 + ":" + h1 + ":" + h2 + "/48", AddressKind.V6);
        }

        private static AddressInfo EmbeddedV4(uint v) => (v >> 24) == 127 || v == 0 ? Unknown : FromV4(v);

        private static string Hex4(int v)
        {
            const string digits = "0123456789abcdef";
            var c = new char[4];
            c[0] = digits[(v >> 12) & 15];
            c[1] = digits[(v >> 8) & 15];
            c[2] = digits[(v >> 4) & 15];
            c[3] = digits[v & 15];
            return new string(c);
        }

        // ------------------------------------------------------------------ pieces
        private static bool IsPort(string s, int start)
        {
            int n = s.Length - start;
            if (n < 1 || n > 5)
                return false;
            int value = 0;
            for (int i = start; i < s.Length; i++)
            {
                char c = s[i];
                if (c < '0' || c > '9')
                    return false;
                value = value * 10 + (c - '0');
            }
            return value <= 65535;
        }

        private static bool IsZone(string s, int start)
        {
            int n = s.Length - start;
            if (n < 1 || n > 32)
                return false;
            for (int i = start; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.' || c == '~';
                if (!ok)
                    return false;
            }
            return true;
        }

        /// <summary>Strict dotted quad: four decimal numbers of one to three digits, 0 to 255, no sign, no spaces, and no leading zero (<c>010</c> means 8 to some parsers and 10 to others).</summary>
        private static bool TryParseV4(string s, int start, int end, out uint address)
        {
            address = 0;
            uint result = 0;
            int parts = 0;
            int i = start;
            while (true)
            {
                int partStart = i;
                int value = 0;
                while (i < end && s[i] >= '0' && s[i] <= '9')
                {
                    value = value * 10 + (s[i] - '0');
                    i++;
                    if (i - partStart > 3)
                        return false;
                }
                int length = i - partStart;
                if (length == 0 || value > 255 || (length > 1 && s[partStart] == '0'))
                    return false;
                result = (result << 8) | (uint)value;
                parts++;
                if (parts == 4)
                {
                    if (i != end)
                        return false;
                    address = result;
                    return true;
                }
                if (i >= end || s[i] != '.')
                    return false;
                i++;
            }
        }

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9')
                return c - '0';
            if (c >= 'a' && c <= 'f')
                return c - 'a' + 10;
            if (c >= 'A' && c <= 'F')
                return c - 'A' + 10;
            return -1;
        }

        /// <summary>Eight 16-bit groups from the text forms of RFC 4291: full, with one "::", and with a dotted quad in the last 32 bits.</summary>
        private static bool TryParseV6(string s, int[] groups)
        {
            int n = s.Length;
            if (n < 2)
                return false;
            var left = new int[8];
            var right = new int[8];
            int leftCount = 0, rightCount = 0;
            bool compressed = false;
            int i = 0;
            if (s[0] == ':')
            {
                if (s[1] != ':')
                    return false;
                compressed = true;
                i = 2;
            }
            while (i < n)
            {
                int tokenEnd = i;
                bool dot = false;
                while (tokenEnd < n && s[tokenEnd] != ':')
                {
                    if (s[tokenEnd] == '.')
                        dot = true;
                    tokenEnd++;
                }
                if (dot)
                {
                    // an embedded IPv4 address: only as the last thing in the text, and it fills two groups
                    if (tokenEnd != n || !TryParseV4(s, i, tokenEnd, out uint v4))
                        return false;
                    if (!Put(compressed, left, right, ref leftCount, ref rightCount, (int)(v4 >> 16))
                        || !Put(compressed, left, right, ref leftCount, ref rightCount, (int)(v4 & 0xffff)))
                        return false;
                    i = tokenEnd;
                    break;
                }
                int length = tokenEnd - i;
                if (length < 1 || length > 4)
                    return false;
                int value = 0;
                for (int k = i; k < tokenEnd; k++)
                {
                    int h = HexValue(s[k]);
                    if (h < 0)
                        return false;
                    value = (value << 4) | h;
                }
                if (!Put(compressed, left, right, ref leftCount, ref rightCount, value))
                    return false;
                i = tokenEnd;
                if (i == n)
                    break;
                // s[i] is ':'
                if (i + 1 < n && s[i + 1] == ':')
                {
                    if (compressed)
                        return false; // two "::"
                    compressed = true;
                    i += 2;
                    continue;
                }
                i++;
                if (i == n)
                    return false; // a single trailing ':'
            }
            int total = leftCount + rightCount;
            if (compressed ? total > 7 : total != 8)
                return false;
            for (int k = 0; k < 8; k++)
                groups[k] = 0;
            for (int k = 0; k < leftCount; k++)
                groups[k] = left[k];
            for (int k = 0; k < rightCount; k++)
                groups[8 - rightCount + k] = right[k];
            return true;
        }

        private static bool Put(bool compressed, int[] left, int[] right, ref int leftCount, ref int rightCount, int value)
        {
            if (compressed)
            {
                if (rightCount >= 8)
                    return false;
                right[rightCount++] = value;
            }
            else
            {
                if (leftCount >= 8)
                    return false;
                left[leftCount++] = value;
            }
            return true;
        }
    }
}
