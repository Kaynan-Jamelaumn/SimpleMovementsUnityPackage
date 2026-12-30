#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The node allow-list (CLUSTER_SPEC D1): the hand-written text parser (every error with its line number, a file with ANY error refused as a whole, duplicates, bounds), CIDR matching in every spelling of an address, and the holder that
    /// swaps an immutable snapshot atomically (hot reload, revocation of a live node). No sockets here.
    /// </summary>
    public class ClusterTransportAllowListTests
    {
        private const string Good =
            "# nodes\n" +
            "node city-1 role=city serial=1 cidr=10.0.0.0/24,fd00:1::/48 advertise=play.example.com:7777 kid=k1\n" +
            "\n" +
            "   node dungeon-3\trole=dungeon  serial=4 cidr=10.0.1.7/32 advertise=10.0.1.7:7778 kid=k2 revoked  # retired\n";

        private static NodeAllowListParseResult P(string text) => NodeAllowListParser.Parse(text);

        private static string Errors(NodeAllowListParseResult r) => string.Join(" | ", r.Errors.Select(e => e.ToString()));

        private static string Line(string id = "city-1", string role = "city", string serial = "1", string cidr = "10.0.0.0/8", string advertise = "10.0.0.1:7001", string kid = "k1", string extra = "") =>
            "node " + id + " role=" + role + " serial=" + serial + " cidr=" + cidr + " advertise=" + advertise + " kid=" + kid + extra;

        // ------------------------------------------------------------------ the format

        [Test]
        public void AGoodFile_ParsesEveryFieldIncludingCommentsTabsAndTheRevokedWord()
        {
            NodeAllowListParseResult r = P(Good);
            Assert.IsTrue(r.IsValid, Errors(r));
            Assert.AreEqual(2, r.Snapshot.Count);
            Assert.IsTrue(r.Snapshot.TryGet("city-1", out NodeEntry c));
            Assert.AreEqual(NodeRole.City, c.Role);
            Assert.AreEqual(1u, c.Serial);
            Assert.AreEqual("play.example.com", c.AdvertiseHost);
            Assert.AreEqual(7777, c.AdvertisePort);
            Assert.AreEqual("k1", c.Kid);
            Assert.IsFalse(c.Revoked);
            Assert.AreEqual(2, c.Cidrs.Count);
            Assert.AreEqual(2, c.Line, "the line number of the entry");
            Assert.IsTrue(r.Snapshot.TryGet("dungeon-3", out NodeEntry d));
            Assert.AreEqual(NodeRole.Dungeon, d.Role);
            Assert.AreEqual(4u, d.Serial);
            Assert.IsTrue(d.Revoked);
            Assert.AreEqual(4, d.Line);
            Assert.IsFalse(r.Snapshot.TryGet("nobody", out _));
            Assert.IsFalse(r.Snapshot.TryGet(null, out _));
        }

        [Test]
        public void WindowsLineEndings_ABom_AndNoFinalNewline_AreFine()
        {
            string text = "﻿" + Line("a-1") + "\r\n" + Line("b-1") + "\r\n" + Line("c-1");
            NodeAllowListParseResult r = P(text);
            Assert.IsTrue(r.IsValid, Errors(r));
            Assert.AreEqual(3, r.Snapshot.Count);
        }

        [Test]
        public void AnEmptyFileOrOnlyComments_IsAValidEmptyList_ThatAllowsNobody()
        {
            foreach (string t in new[] { "", "\n\n", "# only a comment\n   \t\n" })
            {
                NodeAllowListParseResult r = P(t);
                Assert.IsTrue(r.IsValid);
                Assert.AreEqual(0, r.Snapshot.Count);
                Assert.IsFalse(r.Snapshot.AllowsAddress(IPAddress.Parse("10.0.0.1")));
            }
            Assert.IsFalse(P(null).IsValid);
        }

        [Test]
        public void EveryError_CarriesItsLineNumber_AndAFileWithAnyErrorIsRefusedAsAWhole()
        {
            string text = Line("ok-1") + "\n" +                                            // 1 good
                          "bogus directive\n" +                                           // 2
                          Line("ok-2") + "\n" +                                           // 3 good
                          "node\n" +                                                      // 4
                          "node bad id role=city serial=1 cidr=10.0.0.0/8 advertise=a:1 kid=k\n" + // 5 (splits into tokens: stray words)
                          Line("ok-3", serial: "x") + "\n";                               // 6
            NodeAllowListParseResult r = P(text);
            Assert.IsFalse(r.IsValid);
            Assert.AreEqual(0, r.Snapshot.Count, "no half-valid list is ever produced");
            var lines = r.Errors.Select(e => e.Line).Distinct().OrderBy(l => l).ToList();
            CollectionAssert.AreEqual(new[] { 2, 4, 5, 6 }, lines, Errors(r));
            Assert.IsTrue(r.Errors.All(e => e.Line > 0));
        }

        [Test]
        public void MissingKeys_RepeatedKeys_UnknownKeys_AndEmptyValues_AreEachReported()
        {
            Assert.IsTrue(Errors(P("node a-1 serial=1 cidr=10.0.0.0/8 advertise=a:1 kid=k")).Contains("missing role"));
            Assert.IsTrue(Errors(P("node a-1 role=city cidr=10.0.0.0/8 advertise=a:1 kid=k")).Contains("missing serial"));
            Assert.IsTrue(Errors(P("node a-1 role=city serial=1 advertise=a:1 kid=k")).Contains("missing cidr"));
            Assert.IsTrue(Errors(P("node a-1 role=city serial=1 cidr=10.0.0.0/8 kid=k")).Contains("missing advertise"));
            Assert.IsTrue(Errors(P("node a-1 role=city serial=1 cidr=10.0.0.0/8 advertise=a:1")).Contains("missing kid"));
            Assert.IsTrue(Errors(P(Line(extra: " role=dungeon"))).Contains("'role' appears twice"));
            Assert.IsTrue(Errors(P(Line(extra: " revoked revoked"))).Contains("'revoked' appears twice"));
            Assert.IsTrue(Errors(P(Line(extra: " colour=red"))).Contains("unknown key"));
            Assert.IsTrue(Errors(P(Line(extra: " wat"))).Contains("expected key=value"));
            Assert.IsTrue(Errors(P("node a-1 role= serial=1 cidr=10.0.0.0/8 advertise=a:1 kid=k")).Contains("no value"));
            Assert.IsTrue(Errors(P(Line(extra: " =x"))).Contains("expected key=value"));
            Assert.IsTrue(Errors(P("Node a-1 role=city serial=1 cidr=10.0.0.0/8 advertise=a:1 kid=k")).Contains("unknown directive"), "case matters");
        }

        [Test]
        public void TheFieldsAreValidated_Role_Serial_Id_Kid()
        {
            foreach (string role in new[] { "City", "CITY", "hub", "none", "city1", "ci ty" })
                Assert.IsFalse(P(Line(role: role)).IsValid, role);
            foreach (string serial in new[] { "01", "-1", "+1", "4294967296", "1.5", "0x10", "1e3", "", "99999999999", "٣" })
                Assert.IsFalse(P(Line(serial: serial)).IsValid, "serial [" + serial + "]");
            foreach (string serial in new[] { "0", "1", "4294967295" })
                Assert.IsTrue(P(Line(serial: serial)).IsValid, "serial " + serial);
            foreach (string id in new[] { "a/b", "a:b", "a|b", "café", new string('x', 65), "a=b" })
                Assert.IsFalse(P(Line(id: id)).IsValid, "id [" + id + "]");
            Assert.IsTrue(P(Line(id: new string('x', 64))).IsValid);
            foreach (string kid in new[] { "k 1", "k/1", new string('k', 33), "k:1" })
                Assert.IsFalse(P(Line(kid: kid)).IsValid, "kid [" + kid + "]");
            Assert.IsTrue(P(Line(kid: new string('k', 32))).IsValid);
        }

        [Test]
        public void DuplicateNodeIds_AreRefused_WithoutRegardToCase_NamingTheFirstLine()
        {
            NodeAllowListParseResult r = P(Line("city-1") + "\n" + Line("dungeon-1", "dungeon") + "\n" + Line("CITY-1"));
            Assert.IsFalse(r.IsValid);
            Assert.AreEqual(1, r.Errors.Count, Errors(r));
            Assert.AreEqual(3, r.Errors[0].Line);
            StringAssert.Contains("line 1", r.Errors[0].Message);
            Assert.IsFalse(P(Line("a-1") + "\n" + Line("a-1")).IsValid);
        }

        [Test]
        public void TheAdvertiseField_IsAHostOrAddressAndAPort()
        {
            string[] good = { "play.example.com:7777", "10.0.0.1:1", "host_name:65535", "[fd00::1]:7777", "a:1", "1.2.3.4:80", "my-host.example:443" };
            foreach (string g in good)
            {
                Assert.IsTrue(NodeAllowListParser.TryParseAdvertise(g, out string h, out int p), g);
                Assert.IsNotEmpty(h);
                Assert.Greater(p, 0);
            }
            string[] bad =
            {
                "", "host", "host:", ":80", "host:0", "host:65536", "host:070", "host:8a", "host:-1", "host:123456", "ho st:80", "host:80:90", "[fd00::1]", "[fd00::1]:", "[::1:80", "[1.2.3.4]:80",
                "1.2.3:80", "999.1.1.1:80", "-host:80", "host-:80", ".host:80", "host.:80", "ho..st:80", "http://host:80", "host/x:80", "café:80", new string('h', 254) + ":80", "[]:80", "[x]:80",
            };
            foreach (string b in bad)
                Assert.IsFalse(NodeAllowListParser.TryParseAdvertise(b, out _, out _), "[" + b + "]");
            Assert.IsFalse(NodeAllowListParser.TryParseAdvertise(null, out _, out _));
            Assert.IsFalse(NodeAllowListParser.TryParseAdvertise(new string('a', 400), out _, out _));
        }

        [Test]
        public void ErrorMessages_NeverEchoMoreThanAShortCleanedToken()
        {
            string longToken = new string('Z', 5000);
            string text = "node a-1 role=city serial=1 cidr=10.0.0.0/8 advertise=a:1 kid=k " + longToken.Substring(0, 1500) + "\n" +
                          "wat" + (char)7 + (char)0x1b + "[31mred\n";
            NodeAllowListParseResult r = P(text);
            Assert.IsFalse(r.IsValid);
            foreach (NodeAllowListError e in r.Errors)
            {
                Assert.Less(e.Message.Length, 200, e.Message);
                Assert.IsTrue(e.Message.All(c => c >= 0x20 && c < 0x7f), "printable ASCII only: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ bounds

        [Test]
        public void TheParserIsBounded_FileLineEntryNetworkAndErrorCounts()
        {
            Assert.IsFalse(P(new string('#', NodeAllowListParser.MaxFileBytes + 1)).IsValid, "file");
            Assert.IsFalse(P("# " + new string('x', NodeAllowListParser.MaxLineChars)).IsValid, "line");
            Assert.IsTrue(P("# " + new string('x', NodeAllowListParser.MaxLineChars - 3)).IsValid);

            var sb = new StringBuilder();
            for (int i = 0; i < NodeAllowListParser.MaxEntries; i++)
                sb.Append(Line("n-" + i)).Append('\n');
            Assert.IsTrue(P(sb.ToString()).IsValid, "exactly MaxEntries is fine");
            sb.Append(Line("one-too-many")).Append('\n');
            NodeAllowListParseResult many = P(sb.ToString());
            Assert.IsFalse(many.IsValid);
            Assert.AreEqual(0, many.Snapshot.Count);

            string tooManyNets = string.Join(",", Enumerable.Range(0, NodeAllowListParser.MaxCidrsPerEntry + 1).Select(i => "10." + i + ".0.0/16"));
            Assert.IsFalse(P(Line(cidr: tooManyNets)).IsValid);
            string okNets = string.Join(",", Enumerable.Range(0, NodeAllowListParser.MaxCidrsPerEntry).Select(i => "10." + i + ".0.0/16"));
            Assert.IsTrue(P(Line(cidr: okNets)).IsValid);

            var bad = new StringBuilder();
            for (int i = 0; i < 5000; i++)
                bad.Append("garbage ").Append(i).Append('\n');
            NodeAllowListParseResult errs = P(bad.ToString());
            Assert.IsFalse(errs.IsValid);
            Assert.LessOrEqual(errs.Errors.Count, NodeAllowListParser.MaxErrors + 1, "the error list is capped");
        }

        [Test]
        public void AControlCharacterInALine_IsRefused()
        {
            foreach (char c in new[] { (char)0, (char)1, (char)8, (char)11, (char)0x1b, (char)0x7f })
            {
                NodeAllowListParseResult r = P(Line(advertise: "a" + c + ":1"));
                Assert.IsFalse(r.IsValid, "char " + (int)c);
            }
        }

        // ------------------------------------------------------------------ CIDR

        private static IpCidr Cidr(string text)
        {
            Assert.IsTrue(IpCidr.TryParse(text, out IpCidr c, out string why), text + ": " + why);
            return c;
        }

        [Test]
        public void Cidr_ClearsHostBits_AndMatchesBoundaries()
        {
            IpCidr c = Cidr("10.1.2.3/24");
            Assert.AreEqual("10.1.2.0/24", c.ToString(), "host bits are cleared");
            Assert.IsTrue(c.Contains(IPAddress.Parse("10.1.2.0")));
            Assert.IsTrue(c.Contains(IPAddress.Parse("10.1.2.255")));
            Assert.IsFalse(c.Contains(IPAddress.Parse("10.1.3.0")));
            Assert.IsFalse(c.Contains(IPAddress.Parse("10.1.1.255")));
            IpCidr odd = Cidr("10.0.0.0/13");
            Assert.IsTrue(odd.Contains(IPAddress.Parse("10.7.255.255")));
            Assert.IsFalse(odd.Contains(IPAddress.Parse("10.8.0.0")));
            Assert.IsTrue(Cidr("10.1.2.3/32").Contains(IPAddress.Parse("10.1.2.3")));
            Assert.IsFalse(Cidr("10.1.2.3/32").Contains(IPAddress.Parse("10.1.2.4")));
            Assert.IsTrue(Cidr("0.0.0.0/0").Contains(IPAddress.Parse("203.0.113.9")));
            Assert.IsFalse(Cidr("0.0.0.0/0").Contains(IPAddress.Parse("::1")), "an IPv4 network never matches a (non-mapped) IPv6 address");
        }

        [Test]
        public void Cidr_IPv6_AndIPv4MappedIPv6_AreOneHostInEverySpelling()
        {
            IpCidr v6 = Cidr("fd00:1::/48");
            Assert.IsTrue(v6.Contains(IPAddress.Parse("fd00:1::5")));
            Assert.IsTrue(v6.Contains(IPAddress.Parse("fd00:1:0:ffff::1")));
            Assert.IsFalse(v6.Contains(IPAddress.Parse("fd00:2::5")));
            Assert.IsFalse(v6.Contains(IPAddress.Parse("10.0.0.1")));
            Assert.IsTrue(Cidr("::1/128").Contains(IPAddress.IPv6Loopback));
            Assert.IsTrue(Cidr("fe80::/10").Contains(IPAddress.Parse("febf::1")));
            Assert.IsFalse(Cidr("fe80::/10").Contains(IPAddress.Parse("fec0::1")));

            IpCidr v4 = Cidr("10.0.0.0/8");
            Assert.IsTrue(v4.Contains(IPAddress.Parse("::ffff:10.1.2.3")), "an IPv4-mapped IPv6 ADDRESS is the IPv4 address");
            Assert.IsFalse(v4.Contains(IPAddress.Parse("::ffff:11.1.2.3")));
            IpCidr mapped = Cidr("::ffff:10.0.0.0/104");
            Assert.IsTrue(mapped.IsV4, "an IPv4-mapped IPv6 NETWORK is the IPv4 network");
            Assert.AreEqual("10.0.0.0/8", mapped.ToString());
            Assert.IsTrue(mapped.Contains(IPAddress.Parse("10.9.9.9")));
            Assert.IsTrue(mapped.Contains(IPAddress.Parse("::ffff:10.9.9.9")));
            Assert.IsFalse(mapped.Contains(IPAddress.Parse("::ffff:11.0.0.1")));
            Assert.IsFalse(IpCidr.TryParse("::ffff:10.0.0.0/64", out _, out _), "a mapped network shorter than /96 would name more than IPv4");
            Assert.IsFalse(Cidr("10.0.0.0/8").Contains(null));
            Assert.IsFalse(IpCidr.TryGetBytes(null, out _));
        }

        [Test]
        public void Cidr_RefusesEveryAmbiguousOrMalformedSpelling()
        {
            string[] bad =
            {
                "", null, "10.0.0.0", "10.0.0.0/", "/8", "10.0.0.0/33", "10.0.0.0/-1", "10.0.0.0/08", "10.0.0.0/8/8", "10.0.0.0/abc", "10.0.0.0/1000", "10.0.0.0/ 8",
                "10.0.0/8", "10.0.0.0.0/8", "256.0.0.0/8", "1/8", "127.1/8", "0x7f.0.0.1/8", "0177.0.0.1/8", "010.0.0.0/8", "10.0.0.0:80/8", "[::1]/128", "fe80::1%eth0/64", "::1/129", "fd00::/-3",
                " 10.0.0.0/8", "10.0.0.0/8 ", "10.0.0.0 /8", "localhost/8", "10.0.0.x/8", "::ffff:10.0.0.0.1/104", "1::2::3/64",
            };
            foreach (string b in bad)
                Assert.IsFalse(IpCidr.TryParse(b, out IpCidr c, out string why) , "[" + b + "] -> " + c);
            foreach (string good in new[] { "10.0.0.0/0", "10.0.0.0/32", "::/0", "::1/128", "fd00::/8" })
                Assert.IsTrue(IpCidr.TryParse(good, out _, out string w), good + " " + w);
        }

        [Test]
        public void TryParseAddress_IsStrict_ButAcceptsTheUnspecifiedAddresses()
        {
            Assert.IsTrue(IpCidr.TryParseAddress("0.0.0.0", out _));
            Assert.IsTrue(IpCidr.TryParseAddress("::", out _));
            Assert.IsTrue(IpCidr.TryParseAddress("10.1.2.3", out _));
            Assert.IsTrue(IpCidr.TryParseAddress("fd00::1", out _));
            foreach (string bad in new[] { "", null, "1", "127.1", "1.2.3", "1.2.3.4.5", "1.2.3.4:80", "[::1]", "::1%eth0", "0x7f.0.0.1", "01.2.3.4", "1.2.3.4 ", "a.b.c.d", new string('1', 70) })
                Assert.IsFalse(IpCidr.TryParseAddress(bad, out _), "[" + bad + "]");
        }

        [Test]
        public void AllowsAddress_RefusesNullUnspecifiedAndAddressesOfNoNetwork_AndNormalisesMapped()
        {
            NodeAllowListSnapshot s = P(Line("a-1", cidr: "10.0.0.0/8") + "\n" + Line("b-1", cidr: "0.0.0.0/0", extra: " revoked wide") + "\n" + Line("c-1", cidr: "fd00::/8", extra: " wide")).Snapshot;
            Assert.IsTrue(s.AllowsAddress(IPAddress.Parse("10.1.1.1")));
            Assert.IsTrue(s.AllowsAddress(IPAddress.Parse("::ffff:10.1.1.1")));
            Assert.IsTrue(s.AllowsAddress(IPAddress.Parse("fd12::1")));
            Assert.IsFalse(s.AllowsAddress(IPAddress.Parse("11.1.1.1")), "the 0.0.0.0/0 entry is revoked: its networks do not count");
            Assert.IsFalse(s.AllowsAddress(null));
            Assert.IsFalse(s.AllowsAddress(IPAddress.Any), "0.0.0.0 is no address");
            Assert.IsFalse(s.AllowsAddress(IPAddress.IPv6Any));
            Assert.IsFalse(s.AllowsAddress(IPAddress.Parse("2001:db8::1")));
            Assert.IsFalse(NodeAllowListSnapshot.Empty.AllowsAddress(IPAddress.Parse("10.1.1.1")));
        }

        [Test]
        public void Entry_AllowsAddress_UsesOnlyItsOwnNetworks()
        {
            NodeAllowListSnapshot s = P(Line("a-1", cidr: "10.0.0.0/8") + "\n" + Line("b-1", cidr: "192.168.0.0/16")).Snapshot;
            s.TryGet("a-1", out NodeEntry a);
            s.TryGet("b-1", out NodeEntry b);
            Assert.IsTrue(a.AllowsAddress(IPAddress.Parse("10.2.2.2")));
            Assert.IsFalse(a.AllowsAddress(IPAddress.Parse("192.168.1.1")));
            Assert.IsTrue(b.AllowsAddress(IPAddress.Parse("::ffff:192.168.1.1")));
        }

        // ------------------------------------------------------------------ authorization and revocation

        [Test]
        public void Authorization_NeedsTheEntryToExistBeUnrevokedAndMatchRoleAndSerial()
        {
            NodeAllowListSnapshot s = P(Line("a-1", "city", "5") + "\n" + Line("b-1", "dungeon", "1", extra: " revoked")).Snapshot;
            Assert.IsTrue(s.IsAuthorized("a-1", NodeRole.City, 5));
            Assert.IsFalse(s.IsAuthorized("a-1", NodeRole.City, 6), "serial bumped: the old node secret is dead");
            Assert.IsFalse(s.IsAuthorized("a-1", NodeRole.Dungeon, 5));
            Assert.IsFalse(s.IsAuthorized("b-1", NodeRole.Dungeon, 1), "revoked");
            Assert.IsFalse(s.IsAuthorized("zz", NodeRole.City, 5), "unknown");
            Assert.IsFalse(s.IsAuthorized(null, NodeRole.City, 5));
            Assert.IsFalse(s.IsRevoked("a-1"));
            Assert.IsTrue(s.IsRevoked("b-1"));
            Assert.IsTrue(s.IsRevoked("zz"), "an id that is not in the list must not stay connected");
            Assert.IsTrue(s.IsRevoked(null));
        }

        // ------------------------------------------------------------------ the holder

        [Test]
        public void TheHolder_SwapsOnAValidFile_KeepsTheOldListOnAnInvalidOne_AndCountsVersions()
        {
            var h = new NodeAllowListHolder();
            Assert.AreEqual(0, h.Current.Count);
            Assert.IsTrue(h.TryLoadText(Line("a-1"), out IReadOnlyList<NodeAllowListError> e), string.Join(";", e));
            NodeAllowListSnapshot first = h.Current;
            Assert.AreEqual(1, first.Count);
            Assert.AreEqual(1, first.Version);
            Assert.IsFalse(h.TryLoadText(Line("a-1") + "\nrubbish", out e));
            Assert.IsNotEmpty(e);
            Assert.AreSame(first, h.Current, "an invalid file changes nothing");
            Assert.IsTrue(h.TryLoadText(Line("a-1") + "\n" + Line("b-1"), out _));
            Assert.AreEqual(2, h.Current.Count);
            Assert.AreEqual(2, h.Current.Version);
            Assert.AreEqual(1, first.Count, "a reader that holds an old snapshot still sees the old list");
            Assert.IsFalse(h.TryLoadText(null, out _));
        }

        [Test]
        public void ARevocationReachesALiveNode_OnTheNextCheck_AndAChangedSerialOrRoleToo()
        {
            var h = new NodeAllowListHolder();
            h.TryLoadText(Line("a-1", "city", "1") + "\n" + Line("b-1", "dungeon", "1"), out _);
            Assert.IsTrue(h.IsAuthorized("a-1", NodeRole.City, 1));
            Assert.IsFalse(h.IsRevoked("a-1"));
            h.TryLoadText(Line("a-1", "city", "1", extra: " revoked") + "\n" + Line("b-1", "dungeon", "2"), out _);
            Assert.IsTrue(h.IsRevoked("a-1"));
            Assert.IsFalse(h.IsAuthorized("a-1", NodeRole.City, 1));
            Assert.IsFalse(h.IsAuthorized("b-1", NodeRole.Dungeon, 1), "the serial changed: the live link's secret is no longer the minted one");
            Assert.IsTrue(h.IsAuthorized("b-1", NodeRole.Dungeon, 2));
            h.TryLoadText("", out _);
            Assert.IsTrue(h.IsRevoked("b-1"), "removed from the file = revoked");
        }

        [Test]
        public void HotReload_NeverShowsAHalfAppliedFile_UnderConcurrentReaders()
        {
            // two lists whose entries are all-A or all-B: a reader must never see a mixture within ONE snapshot
            string a = string.Join("\n", Enumerable.Range(0, 50).Select(i => Line("a-" + i, serial: "1")));
            string b = string.Join("\n", Enumerable.Range(0, 50).Select(i => Line("b-" + i, serial: "2")));
            var h = new NodeAllowListHolder();
            h.TryLoadText(a, out _);
            int stop = 0;
            int torn = 0;
            long reads = 0;
            var readers = Enumerable.Range(0, 3).Select(_ => new Thread(() =>
            {
                while (Volatile.Read(ref stop) == 0)
                {
                    NodeAllowListSnapshot s = h.Current;
                    bool anyA = false, anyB = false;
                    foreach (NodeEntry e in s.Entries)
                    {
                        if (e.NodeId[0] == 'a') anyA = true;
                        else anyB = true;
                    }
                    if (anyA && anyB || s.Count != 50)
                        Interlocked.Increment(ref torn);
                    Interlocked.Increment(ref reads);
                }
            })).ToList();
            readers.ForEach(t => t.Start());
            for (int i = 0; i < 400; i++)
                h.TryLoadText(i % 2 == 0 ? b : a, out _);
            Volatile.Write(ref stop, 1);
            readers.ForEach(t => t.Join());
            Assert.AreEqual(0, torn, "no reader saw a half-applied file");
            Assert.Greater(Interlocked.Read(ref reads), 0);
            Assert.AreEqual(401, h.Current.Version);
        }

        private static string TempFile(string content)
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "smallow-" + Guid.NewGuid().ToString("N"));
            System.IO.File.WriteAllText(path, content);
            return path;
        }

        [Test]
        public void ReloadIfChanged_ReloadsOnlyOnAChangedContent_AndReportsABadFileOnce()
        {
            string path = TempFile(Line("a-1"));
            try
            {
                var h = new NodeAllowListHolder();
                Assert.IsTrue(h.ReloadIfChanged(path, out var errors, out bool changed), string.Join(";", errors));
                Assert.IsTrue(changed);
                NodeAllowListSnapshot v1 = h.Current;
                Assert.IsTrue(h.ReloadIfChanged(path, out _, out changed));
                Assert.IsFalse(changed, "same content: nothing to do");
                Assert.AreSame(v1, h.Current);

                System.IO.File.WriteAllText(path, Line("a-1") + "\n" + Line("b-1"));
                Assert.IsTrue(h.ReloadIfChanged(path, out _, out changed));
                Assert.IsTrue(changed);
                Assert.AreEqual(2, h.Current.Count);

                System.IO.File.WriteAllText(path, "this is not a node line");
                Assert.IsFalse(h.ReloadIfChanged(path, out errors, out changed));
                Assert.IsFalse(changed);
                Assert.IsNotEmpty(errors);
                Assert.AreEqual(2, h.Current.Count, "the good list stays");
                Assert.IsTrue(h.ReloadIfChanged(path, out errors, out changed), "the same bad file is not reported again every poll");
                Assert.IsEmpty(errors);
                Assert.IsFalse(changed);

                System.IO.File.WriteAllText(path, Line("c-1"));
                Assert.IsTrue(h.ReloadIfChanged(path, out _, out changed));
                Assert.IsTrue(changed);
                Assert.AreEqual(1, h.Current.Count);
                Assert.IsTrue(h.Current.TryGet("c-1", out _));
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Test]
        public void TryLoadFile_RefusesMissingOversizedAndNonUtf8Files_AndKeepsTheOldList()
        {
            var h = new NodeAllowListHolder();
            h.TryLoadText(Line("keep-1"), out _);
            Assert.IsFalse(h.TryLoadFile("/nonexistent/" + Guid.NewGuid().ToString("N"), out var errors));
            Assert.AreEqual(1, errors.Count);
            Assert.IsFalse(h.TryLoadFile(null, out errors));
            string big = TempFile(new string('#', NodeAllowListParser.MaxFileBytes + 10));
            string bin = TempFile("x");
            try
            {
                Assert.IsFalse(h.TryLoadFile(big, out errors));
                StringAssert.Contains("larger", errors[0].Message);
                System.IO.File.WriteAllBytes(bin, new byte[] { 0x6e, 0xff, 0xfe, 0xc3, 0x28 });
                Assert.IsFalse(h.TryLoadFile(bin, out errors));
                StringAssert.Contains("UTF-8", errors[0].Message);
            }
            finally
            {
                System.IO.File.Delete(big);
                System.IO.File.Delete(bin);
            }
            Assert.IsTrue(h.Current.TryGet("keep-1", out _));
        }

        [Test]
        public void TheDirectoryIsNotAFile()
        {
            var h = new NodeAllowListHolder();
            Assert.IsFalse(h.TryLoadFile(System.IO.Path.GetTempPath(), out _));
        }

        // ------------------------------------------------------------------ fuzz

        [Test]
        public void Fuzz_RandomAndMutatedText_NeverThrows_AndValidMeansNoErrors()
        {
            int seed = Environment.TickCount;
            var rng = new Random(seed);
            string[] seeds = { Good, Line("a-1") + "\n" + Line("b-1", "dungeon"), "# c\n" };
            const string alphabet = "node role=serial cidr,advertise:kid#\n\t\r 0123456789abcdef:./[]%-_revoked";
            int valid = 0;
            for (int i = 0; i < 20_000; i++)
            {
                string text;
                if (rng.Next(3) == 0)
                {
                    var sb = new StringBuilder();
                    int n = rng.Next(0, 300);
                    for (int k = 0; k < n; k++)
                        sb.Append(rng.Next(5) == 0 ? (char)rng.Next(0, 300) : alphabet[rng.Next(alphabet.Length)]);
                    text = sb.ToString();
                }
                else
                {
                    var chars = seeds[rng.Next(seeds.Length)].ToCharArray();
                    int flips = rng.Next(0, 4);
                    for (int f = 0; f < flips && chars.Length > 0; f++)
                        chars[rng.Next(chars.Length)] = rng.Next(3) == 0 ? (char)rng.Next(0, 256) : alphabet[rng.Next(alphabet.Length)];
                    text = new string(chars);
                    if (rng.Next(5) == 0)
                        text = text.Substring(0, rng.Next(text.Length + 1));
                }
                try
                {
                    NodeAllowListParseResult r = P(text);
                    Assert.AreEqual(r.Errors.Count == 0, r.IsValid, ClusterKit.Seeded(seed));
                    if (!r.IsValid)
                        Assert.AreEqual(0, r.Snapshot.Count, "no entries from a refused file" + ClusterKit.Seeded(seed));
                    else
                    {
                        valid++;
                        foreach (NodeEntry e in r.Snapshot.Entries)
                        {
                            Assert.IsTrue(NodeIds.IsNodeId(e.NodeId), ClusterKit.Seeded(seed));
                            Assert.AreNotEqual(NodeRole.None, e.Role);
                            Assert.IsTrue(e.Cidrs.Count > 0 && e.Cidrs.Count <= NodeAllowListParser.MaxCidrsPerEntry);
                        }
                    }
                }
                catch (AssertionException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    Assert.Fail("the parser must never throw: " + e.GetType().Name + " on [" + text.Replace("\n", "\\n") + "]" + ClusterKit.Seeded(seed));
                }
            }
            Assert.Greater(valid, 0, "the fuzz also reaches valid files" + ClusterKit.Seeded(seed));
        }

        [Test]
        public void Fuzz_CidrAndAddressForms_NeverThrow_AndAContainsAnswerNeverThrowsEither()
        {
            int seed = Environment.TickCount;
            var rng = new Random(seed);
            const string alphabet = "0123456789abcdefABCDEF:./[]%x-";
            for (int i = 0; i < 40_000; i++)
            {
                int n = rng.Next(0, 50);
                var sb = new StringBuilder();
                for (int k = 0; k < n; k++)
                    sb.Append(alphabet[rng.Next(alphabet.Length)]);
                string t = sb.ToString();
                try
                {
                    if (IpCidr.TryParse(t, out IpCidr c, out string why))
                    {
                        c.Contains(IPAddress.Parse("10.1.2.3"));
                        c.Contains(IPAddress.Parse("fd00::1"));
                        Assert.IsNotEmpty(c.ToString());
                    }
                    else
                        Assert.IsNotEmpty(why);
                    IpCidr.TryParseAddress(t, out _);
                    NodeAllowListParser.TryParseAdvertise(t, out _, out _);
                }
                catch (AssertionException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    Assert.Fail("threw " + e.GetType().Name + " on [" + t + "]" + ClusterKit.Seeded(seed));
                }
            }
        }
    }
}
#endif
