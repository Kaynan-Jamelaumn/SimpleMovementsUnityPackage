#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using GameNet.Diagnostics;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The address identity every per-address table is keyed by (<see cref="AddressKey"/>), the monotonic clock every limiter runs on, and the safe, rate-limited log. Plain C#.
    /// Every test here is an attack or a property: spellings that must not buy a second quota, inputs that must never throw, text that must not forge a log line.
    /// </summary>
    public class SecurityAddressTests
    {
        // ================================================================== AddressKey: known answers
        private static void Expect(string raw, AddressKind kind, string key, string coarse)
        {
            AddressInfo a = AddressKey.Parse(raw);
            Assert.AreEqual(kind, a.Kind, "kind of '" + raw + "'");
            Assert.AreEqual(key, a.Key, "key of '" + raw + "'");
            Assert.AreEqual(coarse, a.Coarse, "coarse of '" + raw + "'");
        }

        [Test]
        public void AddressKey_Ipv4_IsTheAddress_AndItsCoarseKeyIsTheSlash24()
        {
            Expect("1.2.3.4", AddressKind.V4, "1.2.3.4", "1.2.3.0/24");
            Expect("203.0.113.250", AddressKind.V4, "203.0.113.250", "203.0.113.0/24");
            Expect("255.255.255.255", AddressKind.V4, "255.255.255.255", "255.255.255.0/24");
            Expect("  8.8.4.4\t", AddressKind.V4, "8.8.4.4", "8.8.4.0/24");
            Expect("8.8.4.4:50123", AddressKind.V4, "8.8.4.4", "8.8.4.0/24");
            Expect("8.8.4.4:0", AddressKind.V4, "8.8.4.4", "8.8.4.0/24");
            Expect("10.0.0.1", AddressKind.V4, "10.0.0.1", "10.0.0.0/24");
        }

        [Test]
        public void AddressKey_Ipv6_IsTheFirst64Bits_AndItsCoarseKeyTheFirst48()
        {
            Expect("2001:db8:1:2:3:4:5:6", AddressKind.V6, "2001:0db8:0001:0002/64", "2001:0db8:0001/48");
            Expect("2001:DB8:1:2:ffff:ffff:ffff:ffff", AddressKind.V6, "2001:0db8:0001:0002/64", "2001:0db8:0001/48");
            Expect("2001:db8::1", AddressKind.V6, "2001:0db8:0000:0000/64", "2001:0db8:0000/48");
            Expect("[2001:db8::1]:443", AddressKind.V6, "2001:0db8:0000:0000/64", "2001:0db8:0000/48");
            Expect("[2001:db8::1]", AddressKind.V6, "2001:0db8:0000:0000/64", "2001:0db8:0000/48");
            Expect("fe80::1%eth0", AddressKind.V6, "fe80:0000:0000:0000/64", "fe80:0000:0000/48");
            Expect("[fe80::abcd%12]:80", AddressKind.V6, "fe80:0000:0000:0000/64", "fe80:0000:0000/48");
            Expect("2a00:1450:4001:81b::200e", AddressKind.V6, "2a00:1450:4001:081b/64", "2a00:1450:4001/48");
            Expect("2001:db8:0:0:0:0:0:1", AddressKind.V6, "2001:0db8:0000:0000/64", "2001:0db8:0000/48");
            Expect("::2", AddressKind.V6, "0000:0000:0000:0000/64", "0000:0000:0000/48");
        }

        [Test]
        public void AddressKey_AnIpv4MappedIpv6Address_IsTheIpv4Address_InEveryWritingOfIt()
        {
            foreach (string mapped in new[] { "::ffff:1.2.3.4", "::FFFF:1.2.3.4", "0:0:0:0:0:ffff:1.2.3.4", "::ffff:0102:0304", "[::ffff:1.2.3.4]:80", "::ffff:1.2.3.4%lo", "0000:0000:0000:0000:0000:ffff:0102:0304" })
                Expect(mapped, AddressKind.V4, "1.2.3.4", "1.2.3.0/24");
            Expect("::ffff:127.0.0.1", AddressKind.Loopback, "loopback", "loopback");
        }

        [Test]
        public void AddressKey_Loopback_IsOneClass_ButNeverBannableAndNeverExemptByItself()
        {
            foreach (string loop in new[] { "127.0.0.1", "127.0.0.2", "127.255.255.254", "::1", "[::1]:7777", "0:0:0:0:0:0:0:1", "::ffff:127.1.2.3" })
                Expect(loop, AddressKind.Loopback, "loopback", "loopback");
            Assert.IsTrue(AddressKey.IsUnbannable(AddressKey.LoopbackKey));
            Assert.IsTrue(AddressKey.IsUnbannable(AddressKey.UnknownKey));
            Assert.IsTrue(AddressKey.IsUnbannable(AddressKey.LocalKey));
            Assert.IsTrue(AddressKey.IsUnbannable(""));
            Assert.IsTrue(AddressKey.IsUnbannable(null));
            Assert.IsFalse(AddressKey.IsUnbannable("1.2.3.4"));
            Assert.IsFalse(AddressKey.IsUnbannable("2001:0db8:0000:0000/64"));
            // the host's own client is the ONLY exemption, and it is a flag of the connection, not an address
            Assert.AreEqual(AddressKey.LocalKey, AddressKey.ForConnection("8.8.8.8", true).Key, "whatever address the library reports for the host's client");
            Assert.AreEqual("8.8.8.8", AddressKey.ForConnection("8.8.8.8", false).Key);
            Assert.AreEqual(AddressKey.LoopbackKey, AddressKey.ForConnection("127.0.0.1", false).Key, "a remote connection that claims to be loopback is just 'loopback'");
        }

        [Test]
        public void AddressKey_EverythingElse_IsUnknown_NeverExempt()
        {
            string tooLong = new string('1', 65);
            string[] garbage =
            {
                null, "", " ", "\t\r\n", "garbage", "localhost", "example.com", "1", "127.1", "1.2", "1.2.3", "1.2.3.4.5", "256.1.1.1", "1.2.3.256", "-1.2.3.4", "+1.2.3.4", "1.2.3.4 5",
                "0x7f.0.0.1", "0x7f000001", "2130706433", "017700000001", "01.2.3.4", "1.02.3.4", "1.2.3.04", "1..3.4", ".1.2.3", "1.2.3.", "1.2.3.4.", "1.2.3.4:", "1.2.3.4:65536", "1.2.3.4:-1", "1.2.3.4:80:80",
                "1.2.3.4%eth0", "[1.2.3.4]", "[]", "[", "]", "[::1", "::1]", "[::1]x", "[::1]:", "[::1]:99999", ":::", "::::", "1::2::3", "1:2:3:4:5:6:7", "1:2:3:4:5:6:7:8:9", "1:2:3:4:5:6:7:8::", "12345::1", "::g", "::1%",
                "::1%a b", "::ffff:1.2.3", "::ffff:1.2.3.4.5", "::ffff:1.2.3.4:80", "1.2.3.4::1", "::1.2.3.4.5", "::1.2.3", ":1:2:3:4:5:6:7", "1:2:3:4:5:6:7:", "0.0.0.0", "::", "[::]:80", tooLong, new string(':', 70),
                "1.2.3.4" + (char)0, "ab" + (char)0x202e, (char)0xFF11 + ".2.3.4", "" + (char)0xFF11 + (char)0xFF12 + "." + (char)0xFF13 + "." + (char)0xFF14,
            };
            foreach (string g in garbage)
            {
                AddressInfo a = AddressKey.Parse(g);
                Assert.AreEqual(AddressKind.Unknown, a.Kind, "'" + g + "'");
                Assert.AreEqual(AddressKey.UnknownKey, a.Key);
                Assert.AreEqual(AddressKey.UnknownKey, a.Coarse);
                Assert.IsFalse(a.IsNetwork);
            }
        }

        // ================================================================== AddressKey: properties
        private static string Hex16(int g) => g.ToString("x4");

        /// <summary>The key an IPv6 address should get: its first 64 bits, four hex groups of four digits.</summary>
        private static string ExpectedV6Key(byte[] b) => Hex16((b[0] << 8) | b[1]) + ":" + Hex16((b[2] << 8) | b[3]) + ":" + Hex16((b[4] << 8) | b[5]) + ":" + Hex16((b[6] << 8) | b[7]) + "/64";

        private static string Spell(byte[] b, int style, bool upper)
        {
            // the same address written in different ways
            var groups = new int[8];
            for (int i = 0; i < 8; i++)
                groups[i] = (b[2 * i] << 8) | b[2 * i + 1];
            var sb = new StringBuilder();
            switch (style)
            {
                case 0: // full, no leading zeros dropped
                    for (int i = 0; i < 8; i++)
                        sb.Append(i > 0 ? ":" : "").Append(groups[i].ToString("x4"));
                    break;
                case 1: // leading zeros dropped
                    for (int i = 0; i < 8; i++)
                        sb.Append(i > 0 ? ":" : "").Append(groups[i].ToString("x"));
                    break;
                default: // compressed with the platform's own formatter
                    sb.Append(new System.Net.IPAddress(b).ToString());
                    break;
            }
            string text = sb.ToString();
            return upper ? text.ToUpperInvariant() : text;
        }

        [Test]
        public void AddressKey_EveryWritingOfAnIpv6Address_GivesTheSameKey_AndTheSystemFormatterIsOnlyAnOracle()
        {
            var rng = new DeterministicRandom("address-v6");
            var bytes = new byte[16];
            for (int round = 0; round < 3000; round++)
            {
                rng.GetBytes(bytes);
                if (round % 7 == 0) // many real addresses have runs of zeros: exercise the "::" forms
                    for (int i = 4 + (round % 5); i < 14; i++)
                        bytes[i] = 0;
                if (bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0 && bytes[3] == 0 && bytes[4] == 0 && bytes[5] == 0 && bytes[6] == 0 && bytes[7] == 0)
                    bytes[0] = 0x20; // not "::/64" (that is the unspecified/loopback range and is classified separately)
                string expected = ExpectedV6Key(bytes);
                for (int style = 0; style < 3; style++)
                    foreach (bool upper in new[] { false, true })
                    {
                        string text = Spell(bytes, style, upper);
                        Assert.AreEqual(expected, AddressKey.Parse(text).Key, text);
                        Assert.AreEqual(expected, AddressKey.Parse("[" + text + "]:" + (round % 65536)).Key, "bracketed with a port");
                        Assert.AreEqual(expected, AddressKey.Parse("  " + text + "%eth" + (round % 10) + " ").Key, "with a zone id");
                    }
            }
        }

        [Test]
        public void AddressKey_TwoAddressesInOneSlash64_ShareAKey_AndOneSlash48_AShareACoarseKey()
        {
            var rng = new DeterministicRandom("address-64");
            var a = new byte[16];
            var b = new byte[16];
            for (int round = 0; round < 500; round++)
            {
                rng.GetBytes(a);
                a[0] = 0x2a; // a global unicast address
                Array.Copy(a, b, 16);
                var lower = new byte[8];
                rng.GetBytes(lower);
                Array.Copy(lower, 0, b, 8, 8); // a subscriber rotating the interface identifier: 2^64 addresses
                AddressInfo ia = AddressKey.Parse(new System.Net.IPAddress(a).ToString());
                AddressInfo ib = AddressKey.Parse(new System.Net.IPAddress(b).ToString());
                Assert.AreEqual(AddressKind.V6, ia.Kind);
                Assert.AreEqual(ia.Key, ib.Key, "one /64 is one key");
                // another /64 inside the same /48 has another key but the same coarse key
                Array.Copy(a, b, 16);
                b[6] ^= 0x55;
                AddressInfo ic = AddressKey.Parse(new System.Net.IPAddress(b).ToString());
                Assert.AreNotEqual(ia.Key, ic.Key);
                Assert.AreEqual(ia.Coarse, ic.Coarse, "one /48 is one coarse key");
                // another /48 has another coarse key
                Array.Copy(a, b, 16);
                b[4] ^= 0x01;
                Assert.AreNotEqual(ia.Coarse, AddressKey.Parse(new System.Net.IPAddress(b).ToString()).Coarse);
            }
        }

        [Test]
        public void AddressKey_MappedAndPlainIpv4_GiveTheSameKey_ForEveryAddress()
        {
            var rng = new DeterministicRandom("address-map");
            var b = new byte[4];
            for (int round = 0; round < 4000; round++)
            {
                rng.GetBytes(b);
                string plain = b[0] + "." + b[1] + "." + b[2] + "." + b[3];
                if (b[0] == 127 || (b[0] == 0 && b[1] == 0 && b[2] == 0 && b[3] == 0))
                    continue;
                AddressInfo p = AddressKey.Parse(plain);
                Assert.AreEqual(AddressKind.V4, p.Kind, plain);
                Assert.AreEqual(plain, p.Key);
                Assert.AreEqual(b[0] + "." + b[1] + "." + b[2] + ".0/24", p.Coarse);
                string mapped = "::ffff:" + plain;
                string hex = "::ffff:" + ((b[0] << 8) | b[1]).ToString("x") + ":" + ((b[2] << 8) | b[3]).ToString("x");
                Assert.AreEqual(p.Key, AddressKey.Parse(mapped).Key, mapped);
                Assert.AreEqual(p.Key, AddressKey.Parse(hex).Key, hex);
                Assert.AreEqual(p.Key, AddressKey.Parse("[" + mapped + "]:9").Key);
                Assert.AreEqual(p.Key, AddressKey.Parse(plain + ":4000").Key);
                Assert.AreEqual(p.Key, AddressKey.Parse(new System.Net.IPAddress(b).MapToIPv6().ToString()).Key, "the system's own mapped form");
            }
        }

        [Test]
        public void AddressKey_NoInputCanThrow_AndEveryOutputIsCanonical()
        {
            var rng = new DeterministicRandom("address-fuzz");
            const string alphabet = "0123456789abcdefABCDEF:.[]%/ \t-_xg\u0000\r\n";
            var buf = new byte[2];
            var bytes = new byte[96];
            int unknown = 0, v4 = 0, v6 = 0, loop = 0;
            for (int round = 0; round < 60_000; round++)
            {
                rng.GetBytes(buf);
                int length = buf[0] % 80;
                var sb = new StringBuilder(length);
                rng.GetBytes(bytes);
                for (int i = 0; i < length; i++)
                {
                    int pick = bytes[i];
                    // mostly address-like characters, sometimes anything at all (including unpaired surrogates and long runs)
                    sb.Append(pick < 220 ? alphabet[pick % alphabet.Length] : (char)(bytes[(i + 1) % bytes.Length] << 8 | pick));
                }
                string text = sb.ToString();
                AddressInfo a = AddressKey.Parse(text); // must not throw
                switch (a.Kind)
                {
                    case AddressKind.Unknown:
                        unknown++;
                        Assert.AreEqual("?", a.Key);
                        Assert.AreEqual("?", a.Coarse);
                        break;
                    case AddressKind.Loopback:
                        loop++;
                        Assert.AreEqual("loopback", a.Key);
                        Assert.AreEqual("loopback", a.Coarse);
                        break;
                    case AddressKind.V4:
                        v4++;
                        Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch(a.Key, @"^(0|[1-9][0-9]{0,2})(\.(0|[1-9][0-9]{0,2})){3}$"), a.Key);
                        Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch(a.Coarse, @"^(0|[1-9][0-9]{0,2})(\.(0|[1-9][0-9]{0,2})){2}\.0/24$"), a.Coarse);
                        Assert.IsTrue(a.Key.StartsWith(a.Coarse.Substring(0, a.Coarse.Length - 4), StringComparison.Ordinal));
                        break;
                    default:
                        v6++;
                        Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch(a.Key, @"^([0-9a-f]{4}:){3}[0-9a-f]{4}/64$"), a.Key);
                        Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch(a.Coarse, @"^([0-9a-f]{4}:){2}[0-9a-f]{4}/48$"), a.Coarse);
                        Assert.IsTrue(a.Key.StartsWith(a.Coarse.Substring(0, a.Coarse.Length - 3), StringComparison.Ordinal));
                        break;
                }
            }
            Assert.Greater(unknown, 1000, "the fuzzer mostly produces garbage, which must be Unknown");
            // targeted: valid addresses surrounded by junk must be Unknown, and must never throw
            foreach (string suffix in new[] { "x", " x", "\u0000", "%", ":", "]", "/64", ".", "..", "::" })
                Assert.AreEqual(AddressKind.Unknown, AddressKey.Parse("1.2.3.4" + suffix).Kind, "1.2.3.4" + suffix);
            Assert.IsNotNull(v4 + v6 + loop);
        }

        [Test]
        public void AddressKey_AHugeInput_IsRefusedWithoutBeingScanned()
        {
            string huge = new string('1', 5_000_000);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 20_000; i++)
                Assert.AreEqual(AddressKind.Unknown, AddressKey.Parse(huge).Kind);
            watch.Stop();
            Assert.Less(watch.ElapsedMilliseconds, 500, "a long text is refused by its length alone");
        }

        // ================================================================== the monotonic clock
        [Test]
        public void MonotonicClock_NeverGoesBackwards_StartsAtAnHour_AndFollowsRealTime()
        {
            long first = MonotonicClock.NowMs();
            Assert.GreaterOrEqual(first, MonotonicClock.StartMs, "0 stays free to mean 'never'");
            long previous = first;
            for (int i = 0; i < 200_000; i++)
            {
                long now = MonotonicClock.NowMs();
                Assert.GreaterOrEqual(now, previous);
                previous = now;
            }
            Thread.Sleep(60);
            long after = MonotonicClock.NowMs();
            Assert.GreaterOrEqual(after - previous, 40, "it advances with real time");
            Assert.Less(after - first, 60_000, "and with nothing else (this process has only run for moments)");
            Assert.AreSame(MonotonicClock.Source, MonotonicClock.Source);
            Assert.GreaterOrEqual(MonotonicClock.Source(), after);
        }

        [Test]
        public void MonotonicClock_TheTickArithmetic_DoesNotOverflowAfterMonths_AtAnyTimerFrequency()
        {
            // Stopwatch ticks at 1 GHz on Linux: ticks * 1000 would overflow a long after about 106 days of uptime
            foreach (long frequency in new long[] { 10_000_000L, 1_000_000_000L, 3_579_545L, 2_648_437L })
            {
                long year = frequency * 86_400L * 365;
                Assert.AreEqual(365L * 86_400 * 1000, MonotonicClock.TicksToMs(year, frequency) - 0, "a year at " + frequency + " Hz");
                long previous = -1;
                for (long days = 0; days <= 4000; days += 37)
                {
                    long ms = MonotonicClock.TicksToMs(days * 86_400L * frequency + frequency / 3, frequency);
                    Assert.Greater(ms, previous);
                    Assert.AreEqual(days * 86_400_000L + 333, ms, 1, days + " days at " + frequency + " Hz");
                    previous = ms;
                }
            }
        }

        [Test]
        public void EveryDefaultClock_InTheSecurityModules_IsARealClockThatMoves()
        {
            // No clock is passed anywhere here: every class must be on the monotonic clock BY DEFAULT, and that clock must actually advance (a constant would freeze every limit and every deadline).
            // The checks only assert what a FROZEN clock could not do (refill, decay, expire) after a short real wait, so they cannot fail because a thread happened to be descheduled.
            var bucket = new TokenBucket(2, 100);
            for (int i = 0; i < 100 && bucket.TryTake(); i++) { }
            var limiter = new KeyedRateLimiter<string>(1, 100, 10);
            for (int i = 0; i < 100 && limiter.TryTake("a"); i++) { }
            var ledger = new StrikeLedger<string>(1000, 10);
            ledger.Add("a", 5.0);
            var bans = new IpBanList();
            Assert.AreEqual(20, bans.BanFixed("1.2.3.4", 20, "x"));
            var guard = new ConnectionGuard(new ConnectionGuardOptions { ConnectBurstPerAddress = 1, ConnectPerSecondPerAddress = 100, FirstFrameDeadlineMs = 10 });
            Assert.AreEqual(GuardVerdict.Allow, guard.OnConnect(1, "9.9.9.9"));
            for (int i = 2; i < 200 && guard.OnConnect(i, "9.9.9.9") == GuardVerdict.Allow; i++)
                guard.OnDisconnect(i);
            var hellos = new HelloBudget(1000, 1, 1, 100);
            for (int i = 0; i < 100 && hellos.TryAcquire("a", false, false, DefenseLevel.Normal) == HelloVerdict.Allow; i++) { }
            Assert.IsTrue(new RetryCookies().Issue(1, "x").Length == 16);
            Thread.Sleep(120);
            Assert.IsTrue(bucket.TryTake(), "the bucket refilled: its default clock moved");
            Assert.IsTrue(limiter.TryTake("a"), "the keyed limiter refilled");
            Assert.Less(ledger.Score("a"), 0.5, "the strikes decayed");
            Assert.IsFalse(bans.IsBanned("1.2.3.4", out _), "the ban expired");
            Assert.AreEqual(GuardVerdict.Allow, guard.OnConnect(500, "9.9.9.9"), "the guard's connect bucket refilled");
            CollectionAssert.Contains(guard.Overdue(), 1L, "and its deadlines run: connection 1 never said anything");
            Assert.AreEqual(HelloVerdict.Allow, hellos.TryAcquire("a", false, false, DefenseLevel.Normal), "the hello budget refilled");
            // the log limiter's window is a full second
            var sink = new ListSink();
            var log = new SMLog(sink, "t");
            var logLimiter = new LogLimiter(null, 1, 60_000);
            Assert.IsTrue(logLimiter.Security(log, "r", "one"));
            for (int i = 0; i < 50 && logLimiter.Security(log, "r", "again"); i++) { }
            Thread.Sleep(1100);
            Assert.IsTrue(logLimiter.Security(log, "r", "three"), "a new second: the log limiter's default clock moved");
        }

        // ================================================================== the safe log
        private sealed class ListSink : ILogSink
        {
            public readonly List<string> Lines = new List<string>();
            public readonly List<IReadOnlyList<KeyValuePair<string, string>>> Fields = new List<IReadOnlyList<KeyValuePair<string, string>>>();

            public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
            {
                lock (Lines)
                {
                    var sb = new StringBuilder(level + "|" + category + "|" + message);
                    foreach (KeyValuePair<string, string> f in fields)
                        sb.Append('|').Append(f.Key).Append('=').Append(f.Value);
                    Lines.Add(sb.ToString());
                    Fields.Add(fields);
                }
            }

            public int Count
            {
                get
                {
                    lock (Lines)
                        return Lines.Count;
                }
            }
        }

        [Test]
        public void LogText_EscapesControlCharacters_AndBoundsTheLength()
        {
            string esc = ((char)0x1b).ToString();
            string rlo = ((char)0x202e).ToString();
            string ls = ((char)0x2028).ToString();
            string zw = ((char)0x200b).ToString();
            Assert.AreEqual("a\\nb", LogText.Clean("a\nb"));
            Assert.AreEqual("a\\r\\nb", LogText.Clean("a\r\nb"));
            Assert.AreEqual("a\\tb", LogText.Clean("a\tb"));
            Assert.AreEqual("\\x1b[31mred", LogText.Clean(esc + "[31mred"), "an escape sequence cannot repaint a terminal");
            Assert.AreEqual("a\\x00b", LogText.Clean("a\u0000b"));
            Assert.AreEqual("evil\\u202e", LogText.Clean("evil" + rlo), "a bidirectional override cannot make a log read backwards");
            Assert.AreEqual("x\\u2028y", LogText.Clean("x" + ls + "y"), "a line separator cannot forge a second line");
            Assert.AreEqual("a\\u200bb", LogText.Clean("a" + zw + "b"));
            Assert.AreEqual("a\\x7fb", LogText.Clean("a\u007fb"));
            Assert.AreEqual("a\\x85b", LogText.Clean("a\u0085b"));
            Assert.AreEqual("plain text, 123 " + (char)0xE9 + (char)0x4E2D, LogText.Clean("plain text, 123 " + (char)0xE9 + (char)0x4E2D), "ordinary text, including other languages, is left alone");
            string pair = char.ConvertFromUtf32(0x1F600);
            Assert.AreEqual("ok " + pair, LogText.Clean("ok " + pair), "a valid surrogate pair is kept");
            Assert.AreEqual("a\\ud800b", LogText.Clean("a" + (char)0xD800 + "b"), "a lone surrogate is escaped");
            Assert.AreEqual("", LogText.Clean(null));
            Assert.AreEqual("", LogText.Clean(""));
            string clean = "nothing to change";
            Assert.AreSame(clean, LogText.Clean(clean), "clean text is returned as it is");
            string cut = LogText.Clean(new string('a', 10_000), 100);
            Assert.AreEqual(103, cut.Length);
            StringAssert.EndsWith("...", cut);
            Assert.LessOrEqual(LogText.Clean(new string('\n', 10_000), 50).Length, 60, "an escaped run is bounded too");
        }

        [Test]
        public void SMLog_SanitisesTheMessageAndEveryField_SoAClientCannotForgeALogLine()
        {
            var sink = new ListSink();
            var log = new SMLog(sink, "test");
            string attack = "bob\r\n[Security] forged: admin logged in" + (char)0x1b + "[0m" + (char)0x202e + new string('x', 5000);
            log.Security("login refused\nSECOND LINE", "account", attack, "ip\nkey", "1.2.3.4");
            Assert.AreEqual(1, sink.Count);
            string line = sink.Lines[0];
            Assert.IsFalse(line.Contains("\n"), "one event is one line");
            Assert.IsFalse(line.Contains("\r"));
            Assert.IsFalse(line.Contains(((char)0x1b).ToString()));
            Assert.IsFalse(line.Contains(((char)0x202e).ToString()));
            StringAssert.Contains("\\n[Security] forged", line, "the forged text is visible as text, not obeyed");
            Assert.Less(line.Length, 1200, "a 5,000 character field is bounded");
            Assert.AreEqual("ip\\nkey", sink.Fields[0][1].Key);
        }

        [Test]
        public void LogLimiter_WritesTheFirstFivePerSecondPerReason_ThenCounts_AndSummarisesOncePerMinute()
        {
            long now = 1_000_000;
            var sink = new ListSink();
            var log = new SMLog(sink, "guard");
            var limiter = new LogLimiter(() => now);
            int written = 0;
            for (int i = 0; i < 1000; i++)
                if (limiter.Security(log, "refused", "connection refused", "n", i.ToString()))
                    written++;
            Assert.AreEqual(5, written, "a flood in one second writes five lines");
            Assert.AreEqual(5, sink.Count);
            Assert.AreEqual(995, limiter.Suppressed);
            Assert.IsTrue(limiter.Security(log, "other", "another reason has its own five"));
            now += 1000;
            for (int i = 0; i < 100; i++)
                limiter.Security(log, "refused", "connection refused");
            Assert.AreEqual(5 + 1 + 5, sink.Count, "the next second allows five more");
            Assert.AreEqual(995 + 95, limiter.Suppressed);
            // the summary: one line per reason, after a minute, saying how many were left out
            int before = sink.Count;
            now += 61_000;
            Assert.GreaterOrEqual(limiter.Flush(), 1);
            Assert.AreEqual(before + 1, sink.Count);
            StringAssert.Contains("count=1090", sink.Lines[sink.Lines.Count - 1]);
            StringAssert.Contains("reason=refused", sink.Lines[sink.Lines.Count - 1]);
            now += 61_000;
            Assert.AreEqual(0, limiter.Flush(), "nothing new was left out: no summary");
        }

        [Test]
        public void LogLimiter_TheTableIsBounded_SoInventedReasonsCannotGrowIt()
        {
            long now = 1_000_000;
            var sink = new ListSink();
            var log = new SMLog(sink, "gateway");
            var limiter = new LogLimiter(() => now, 5, 60_000, 16);
            for (int i = 0; i < 100_000; i++)
            {
                limiter.Security(log, "reason-" + i, "x");
                now += 1;
            }
            Assert.Less(sink.Count, 16 * 5 + 20 + 1000, "reasons beyond the table share one overflow slot (and its five lines per second)");
            Assert.Greater(limiter.Suppressed, 90_000);
        }

        [Test]
        public void LogLimiter_IsThreadSafe_AndNeverWritesMoreThanItsBudget()
        {
            long now = 5_000_000;
            var sink = new ListSink();
            var log = new SMLog(sink, "t");
            var limiter = new LogLimiter(() => Interlocked.Read(ref now));
            var threads = new List<Thread>();
            for (int t = 0; t < 4; t++)
            {
                var th = new Thread(() =>
                {
                    for (int i = 0; i < 20_000; i++)
                        limiter.Security(log, "flood", "x");
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(20_000));
            Assert.AreEqual(5, sink.Count, "the clock never moved: one window, five lines, whatever the threads");
            Assert.AreEqual(80_000 - 5, limiter.Suppressed);
        }
    }
}
#endif
