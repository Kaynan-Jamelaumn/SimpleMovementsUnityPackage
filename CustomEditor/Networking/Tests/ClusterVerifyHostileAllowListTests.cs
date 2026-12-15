#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>ADVERSARIAL VERIFICATION of the allow-list, the source table and the bind rule (the checks that run BEFORE any cryptography). Names start with Verify_.</summary>
    [TestFixture]
    public class ClusterVerifyHostileAllowListTests
    {
        private static NodeAllowListSnapshot Parse(string text)
        {
            NodeAllowListParseResult r = NodeAllowListParser.Parse(text);
            Assert.IsTrue(r.IsValid, string.Join("; ", r.Errors.Select(e => e.ToString())));
            return r.Snapshot;
        }

        private static string Entry(string id, string cidr) => "node " + id + " role=city serial=1 cidr=" + cidr + " advertise=10.0.0.1:7000 kid=k1\n";

        // ======================================================================================================== bypass attempts
        [Test]
        public void Verify_AllowListBypassMatrix()
        {
            NodeAllowListSnapshot s = Parse(Entry("a", "10.0.0.0/24") + Entry("b", "192.168.7.77/32") + Entry("c", "fd00:1:2::/48") + Entry("d", "::ffff:172.16.0.0/108"));
            var failures = new List<string>();
            Action<string, bool> expect = (text, allowed) =>
            {
                IPAddress ip = IPAddress.Parse(text);
                bool got;
                try
                {
                    got = s.AllowsAddress(ip);
                }
                catch (Exception e)
                {
                    failures.Add(text + ": threw " + e.GetType().Name);
                    return;
                }
                if (got != allowed)
                    failures.Add(text + ": allowed=" + got + ", expected " + allowed);
            };
            // the boundary of /24, +/- 1
            expect("10.0.0.0", true);
            expect("10.0.0.1", true);
            expect("10.0.0.255", true);
            expect("10.0.1.0", false);
            expect("9.255.255.255", false);
            expect("10.0.0.256".Length > 0 ? "10.0.1.255" : "", false);
            // the /32
            expect("192.168.7.77", true);
            expect("192.168.7.76", false);
            expect("192.168.7.78", false);
            // IPv4-mapped IPv6 spellings of allowed and of disallowed v4 addresses
            expect("::ffff:10.0.0.5", true);
            expect("::ffff:10.0.1.5", false);
            expect("::ffff:192.168.7.77", true);
            expect("::ffff:192.168.7.78", false);
            expect("::ffff:a00:5", true); // the same address, hex groups
            expect("::ffff:a00:105", false);
            // a mapped NETWORK in the file (::ffff:172.16.0.0/108 = 172.16.0.0/12)
            expect("172.16.0.1", true);
            expect("172.31.255.255", true);
            expect("172.32.0.0", false);
            expect("172.15.255.255", false);
            // addresses that LOOK like an allowed v4 host but are other families / forms
            expect("::10.0.0.5", false); // IPv4-compatible (deprecated): not the IPv4 host
            expect("64:ff9b::a00:5", false); // NAT64
            expect("2002:a00:5::", false); // 6to4
            expect("::ffff:0:a00:5", false); // IPv4-translated
            // IPv6 /48
            expect("fd00:1:2::1", true);
            expect("fd00:1:2:ffff:ffff:ffff:ffff:ffff", true);
            expect("fd00:1:3::", false);
            expect("fd00:1:1:ffff:ffff:ffff:ffff:ffff", false);
            // scope ids never change the verdict
            expect("fd00:1:2::1%1", true);
            expect("fd00:1:2::1%4294967295", true);
            expect("fd00:1:3::1%1", false);
            // unspecified / any are never allowed, whatever the list says
            expect("0.0.0.0", false);
            expect("::", false);
            expect("255.255.255.255", false);
            Assert.IsEmpty(failures, string.Join("\n", failures));

            // even a list that allows everything never allows "no address"
            NodeAllowListSnapshot any = Parse((Entry("any", "0.0.0.0/0") + Entry("any6", "::/0")).Replace("\n", " wide\n")); // wide networks need the explicit word
            Assert.IsFalse(any.AllowsAddress(IPAddress.Any));
            Assert.IsFalse(any.AllowsAddress(IPAddress.IPv6Any));
            Assert.IsFalse(any.AllowsAddress(null));
        }

        /// <summary>Texts a hostile or careless operator (or an attacker who can write the file) could use: every one must be refused with a line number and none may throw.</summary>
        [Test]
        public void Verify_CidrAndLineTextsThatMustBeRefused()
        {
            string[] cidrs =
            {
                "010.0.0.0/8", "10.0.0.0/08", "10.0.0.0/ 8", "10.0.0.0/8/8", "10.0.0.0/33", "10.0.0.0/-1", "10.0.0.0/", "/8", "10.0.0/8", "10/8", "0x0a.0.0.0/8", "10.0.0.256/8", "10.0.0.0.0/8",
                "1.2.3.4:80/32", "[::1]/128", "fe80::1%eth0/64", "::1/129", "::ffff:10.0.0.0/64", "::ffff:10.0.0.0/95", "10.0.0.0/8,", ",10.0.0.0/8", "10.0.0.0/8,,10.0.1.0/24",
                ((char)0xFF11).ToString() + ((char)0xFF10).ToString() + ".0.0.0/8", "10.0.0.0/" + ((char)0x0661).ToString(), "10.0.0.0/8" + ((char)0).ToString(), "1e1.0.0.0/8", "::g/8", "1::2::3/64", "12345::/16", "1.2.3.4/32/32",
            };
            var failures = new List<string>();
            foreach (string c in cidrs)
            {
                NodeAllowListParseResult r;
                try
                {
                    r = NodeAllowListParser.Parse("node a role=city serial=1 cidr=" + c + " advertise=10.0.0.1:7000 kid=k1\n");
                }
                catch (Exception e)
                {
                    failures.Add("'" + c + "' threw " + e.GetType().Name);
                    continue;
                }
                if (r.IsValid)
                    failures.Add("'" + c + "' was accepted");
                else if (r.Errors.All(e => e.Line == 0))
                    failures.Add("'" + c + "' refused without a line number");
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        /// <summary>
        /// FINDING H7 (hardening). A <c>/0</c> network (a typo for <c>/8</c>, or a copy-paste from a dev file) silently turns the accept-time filter, the FIRST defence and the only one that runs before any cryptography, into "everybody". The parser accepts it
        /// without a word. The filter exists to keep the world away from the hub: a network wider than the operator can have meant (here: shorter than /8 for IPv4 or /32 for IPv6) should be refused or at least flagged.
        /// </summary>
        [Test]
        public void Verify_AllowListRefusesNetworksThatMakeTheFilterMeaningless()
        {
            var accepted = new List<string>();
            foreach (string c in new[] { "0.0.0.0/0", "0.0.0.0/1", "128.0.0.0/1", "::/0", "::/8", "2000::/3" })
            {
                NodeAllowListParseResult r = NodeAllowListParser.Parse(Entry("wide", c));
                if (r.IsValid)
                    accepted.Add(c);
            }
            Assert.IsEmpty(accepted, "the allow-list accepted networks that admit (almost) the whole Internet without any warning: " + string.Join(", ", accepted));
        }

        /// <summary>Differential test: the membership decision of IpCidr / the snapshot against an independent BigInteger implementation, over random networks and addresses concentrated at the boundaries.</summary>
        [Test]
        public void Verify_CidrMembershipAgreesWithAnIndependentImplementation()
        {
            const int seed = 20260401;
            var rng = new Random(seed);
            int checks = 0;
            for (int round = 0; round < 4000; round++)
            {
                bool v6 = rng.Next(3) == 0;
                bool mappedSpelling = !v6 && rng.Next(4) == 0;
                int bits = v6 ? 128 : 32;
                byte[] addr = new byte[bits / 8];
                rng.NextBytes(addr);
                int prefix = rng.Next(0, bits + 1);
                BigInteger value = new BigInteger(addr.Reverse().Concat(new byte[] { 0 }).ToArray());
                BigInteger mask = ((BigInteger.One << bits) - 1) ^ ((BigInteger.One << (bits - prefix)) - 1);
                BigInteger net = value & mask;
                string text;
                if (mappedSpelling)
                    text = "::ffff:" + new IPAddress(addr).ToString() + "/" + (prefix + 96);
                else
                    text = new IPAddress(addr).ToString() + "/" + prefix;
                if (!IpCidr.TryParse(text, out IpCidr cidr, out string why))
                {
                    // 0.0.0.0 and :: spellings are allowed as networks; anything else refused here would be a parser bug
                    Assert.Fail("a well-formed network was refused: " + text + " (" + why + ") [seed " + seed + "]");
                    return;
                }
                BigInteger last = net | ((BigInteger.One << (bits - prefix)) - 1);
                BigInteger[] probes = { net, net - 1, net + 1, last, last + 1, last - 1, value, net ^ (BigInteger.One << rng.Next(bits)) };
                foreach (BigInteger p in probes)
                {
                    if (p < 0 || p >= (BigInteger.One << bits))
                        continue;
                    byte[] pb = p.ToByteArray().Reverse().ToArray();
                    var padded = new byte[bits / 8];
                    for (int i = 0; i < pb.Length && i < padded.Length; i++)
                        padded[padded.Length - 1 - i] = pb[pb.Length - 1 - i];
                    var ip = new IPAddress(padded);
                    bool expected = (p & mask) == net;
                    IPAddress asked = ip;
                    if (!v6 && rng.Next(3) == 0)
                        asked = ip.MapToIPv6(); // the same host spelled as IPv4-mapped IPv6
                    bool got = cidr.Contains(asked);
                    checks++;
                    if (got != expected)
                        Assert.Fail("network " + text + " address " + asked + ": got " + got + ", expected " + expected + " [seed " + seed + "]");
                }
            }
            TestContext.Out.WriteLine(checks + " membership checks agreed");
        }

        // ======================================================================================================== accept path cost
        /// <summary>
        /// FINDING H8. Every accepted connection from an address that is NOT allowed is judged on the single accept thread, and judging walks every network of every entry; each step (<c>IpCidr.Contains</c>) allocates a fresh byte array
        /// (<c>GetAddressBytes</c>). With a 1,000-node list one refused connection allocates tens of kilobytes on the thread that every honest node needs; a flood from outside the allow-list turns into GC pressure on the accept thread.
        /// </summary>
        [Test]
        public void Verify_AcceptPathDoesNotAllocateInProportionToTheAllowList()
        {
            Func<int, string> build = n =>
            {
                var sb = new StringBuilder();
                for (int i = 0; i < n; i++)
                    sb.Append(Entry("n" + i, "10." + (i / 256) + "." + (i % 256) + ".0/24"));
                return sb.ToString();
            };
            NodeAllowListSnapshot small = Parse(build(1));
            NodeAllowListSnapshot big = Parse(build(1000));
            IPAddress attacker = IPAddress.Parse("203.0.113.9");
            if (HostileKit.AllocatedBytesOfThread() < 0)
                Assert.Ignore("this runtime cannot report the bytes a thread allocated");
            Func<NodeAllowListSnapshot, long> perCall = snapshot =>
            {
                for (int i = 0; i < 500; i++)
                    snapshot.AllowsAddress(attacker);
                long a0 = HostileKit.AllocatedBytesOfThread();
                for (int i = 0; i < 2000; i++)
                    snapshot.AllowsAddress(attacker);
                return (HostileKit.AllocatedBytesOfThread() - a0) / 2000;
            };
            long s = perCall(small);
            long b = perCall(big);
            TestContext.Out.WriteLine("bytes allocated per refused address: 1-node list " + s + ", 1000-node list " + b);
            Assert.LessOrEqual(b, s + 512, "judging one outside address allocates " + b + " bytes with 1000 nodes (" + s + " with 1): it must not grow with the list");
        }

        // ======================================================================================================== the source table
        [Test, Timeout(120000)]
        public void Verify_SourceTableStaysBoundedUnderAMillionInventedKeys()
        {
            var table = new SourceRateTable(8, 2, 4096);
            GC.Collect();
            long before = GC.GetTotalMemory(true);
            long start = 1000;
            var sw = Stopwatch.StartNew();
            int peakCount = 0;
            for (int i = 0; i < 1_000_000; i++)
            {
                table.TryTake("k" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), start + i / 100);
                if ((i & 0xFFFF) == 0)
                    peakCount = Math.Max(peakCount, table.Count);
            }
            peakCount = Math.Max(peakCount, table.Count);
            GC.Collect();
            long after = GC.GetTotalMemory(true);
            TestContext.Out.WriteLine("1,000,000 invented keys: table count " + table.Count + ", managed memory delta " + (after - before) + " bytes, " + sw.ElapsedMilliseconds + " ms");
            Assert.LessOrEqual(peakCount, 4096);
            Assert.LessOrEqual(table.Count, 4096);
            Assert.Less(after - before, 4L * 1024 * 1024, "the table retained memory for keys it should have forgotten");
        }

        [Test, Timeout(120000)]
        public void Verify_SourceTableConcurrentUseKeepsItsInvariants()
        {
            var table = new SourceRateTable(4, 1, 64);
            int stop = 0;
            var errors = new List<string>();
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                int seed = 77 + t;
                var th = new Thread(() =>
                {
                    var rng = new Random(seed);
                    long now = 5000;
                    try
                    {
                        for (int i = 0; i < 200_000; i++)
                        {
                            now += rng.Next(0, 3);
                            table.TryTake("k" + rng.Next(0, 300), now);
                            if (table.Count > 64)
                                lock (errors)
                                    errors.Add("count " + table.Count + " [seed " + seed + "]");
                        }
                    }
                    catch (Exception e)
                    {
                        lock (errors)
                            errors.Add(e.GetType().Name + ": " + e.Message + " [seed " + seed + "]");
                    }
                }) { IsBackground = true };
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(90_000), "a table operation hung");
            Assert.IsEmpty(errors, string.Join("\n", errors.Take(5)));
            Assert.LessOrEqual(table.Count, 64);
        }

        /// <summary>The bucket arithmetic: never more than the burst, refill proportional to elapsed time, and a clock that steps BACKWARDS neither mints tokens nor throws.</summary>
        [Test]
        public void Verify_SourceBucketArithmeticSurvivesHostileClocks()
        {
            var table = new SourceRateTable(8, 2, 16);
            for (int i = 0; i < 8; i++)
                Assert.IsTrue(table.TryTake("a", 1000), "burst token " + i);
            Assert.IsFalse(table.TryTake("a", 1000), "the 9th immediate connect must be refused");
            Assert.IsFalse(table.TryTake("a", 1400), "0.8 tokens after 400 ms");
            Assert.IsTrue(table.TryTake("a", 1500), "1 token after 500 ms at 2/s");
            // the clock steps back an hour, then forward: no free tokens
            Assert.IsFalse(table.TryTake("a", 1500 - 3_600_000));
            Assert.IsFalse(table.TryTake("a", 1500));
            // a huge forward jump refills to the burst, not beyond
            Assert.IsTrue(table.TryTake("a", long.MaxValue / 4));
            int granted = 1;
            while (table.TryTake("a", long.MaxValue / 4))
                granted++;
            Assert.AreEqual(8, granted, "after a long idle the bucket holds exactly the burst");
        }

        // ======================================================================================================== bind rule
        [Test]
        public void Verify_BindRuleRefusesPublicAndUnspecifiedAddressesInEverySpelling()
        {
            string[] privateAddresses = { "127.0.0.1", "127.9.9.9", "10.1.2.3", "172.16.0.1", "172.31.255.255", "192.168.1.1", "169.254.1.1", "100.64.0.1", "::1", "fd00::1", "fc00::1", "fe80::1", "::ffff:10.0.0.1", "::ffff:127.0.0.1" };
            string[] publicAddresses = { "0.0.0.0", "0.1.2.3", "172.15.255.255", "172.32.0.1", "8.8.8.8", "1.1.1.1", "224.0.0.1", "255.255.255.255", "::", "::ffff:0.0.0.0", "::ffff:8.8.8.8", "2001:db8::1", "2606:4700::1111", "fec0::1", "100.128.0.1", "192.169.0.1" };
            var failures = new List<string>();
            foreach (string a in privateAddresses)
                if (!SecureTcpOptions.IsPrivateBindAddress(IPAddress.Parse(a)))
                    failures.Add(a + " should be private");
            foreach (string a in publicAddresses)
                if (SecureTcpOptions.IsPrivateBindAddress(IPAddress.Parse(a)))
                    failures.Add(a + " should NOT be private");
            Assert.IsEmpty(failures, string.Join("\n", failures));
            // the server refuses to be built for them without the explicit flag, and builds with it
            foreach (string a in new[] { "0.0.0.0", "::", "8.8.8.8", "::ffff:8.8.8.8", "2001:db8::1" })
            {
                var o = new SecureTcpOptions { BindAddress = a };
                Assert.Throws<InvalidOperationException>(() => new SecureTcpServer(o, ServerIdentity.Generate(), new NodeAllowListHolder(), ClusterSecrets.Create("k1", new byte[32]), new ClusterTestListener(), new ClusterTestAdmitter()), a);
                o.AllowPublicBind = true;
                using (new SecureTcpServer(o, ServerIdentity.Generate(), new NodeAllowListHolder(), ClusterSecrets.Create("k1", new byte[32]), new ClusterTestListener(), new ClusterTestAdmitter()))
                {
                }
            }
            // bind texts that are not strict addresses are refused (not resolved)
            foreach (string a in new[] { "::ffff:0.0.0.0", "localhost", "127.1", "0x7f.0.0.1", "01.2.3.4", "1.2.3", "[::1]", "::1%1", "", " ", "127.0.0.1:80" })
            {
                var o = new SecureTcpOptions { BindAddress = a };
                Assert.Throws<ArgumentException>(() => new SecureTcpServer(o, ServerIdentity.Generate(), new NodeAllowListHolder(), ClusterSecrets.Create("k1", new byte[32]), new ClusterTestListener(), new ClusterTestAdmitter()), "'" + a + "'");
            }
        }

        // ======================================================================================================== parser: seeded structure-aware fuzz
        [Test, Timeout(120000)]
        public void Verify_AllowListParserNeverThrowsAndEveryAcceptedFileSatisfiesItsInvariants()
        {
            const int seed = 424242;
            var rng = new Random(seed);
            string valid = ClusterKit.DefaultAllow;
            string[] tokens = { "node", "role=city", "role=dungeon", "serial=4294967295", "serial=0", "cidr=1.2.3.4/32", "cidr=::/0", "advertise=host:1", "advertise=[::1]:65535", "kid=k1", "revoked", "#", "\r", "\t", " ", "=", "node a", "node A", ((char)0xE9).ToString(), ((char)0).ToString() };
            int accepted = 0;
            for (int i = 0; i < 20000; i++)
            {
                var sb = new StringBuilder(valid);
                int edits = 1 + rng.Next(6);
                for (int e = 0; e < edits; e++)
                {
                    int pos = rng.Next(sb.Length + 1);
                    switch (rng.Next(5))
                    {
                        case 0: sb.Insert(pos, tokens[rng.Next(tokens.Length)]); break;
                        case 1: if (pos < sb.Length) sb.Remove(pos, Math.Min(sb.Length - pos, 1 + rng.Next(20))); break;
                        case 2: if (pos < sb.Length) sb[pos] = (char)rng.Next(32, 127); break;
                        case 3: sb.Insert(pos, "\n"); break;
                        default: if (pos < sb.Length) sb.Insert(pos, sb.ToString(Math.Min(pos, sb.Length - 1), Math.Min(30, sb.Length - Math.Min(pos, sb.Length - 1)))); break;
                    }
                }
                NodeAllowListParseResult r;
                try
                {
                    r = NodeAllowListParser.Parse(sb.ToString());
                }
                catch (Exception ex)
                {
                    Assert.Fail("the parser threw " + ex.GetType().Name + " [seed " + seed + ", iteration " + i + "] input: " + sb.ToString().Replace("\n", "\\n"));
                    return;
                }
                if (!r.IsValid)
                {
                    Assert.AreEqual(0, r.Snapshot.Count, "a refused file produced entries [seed " + seed + ", iteration " + i + "]");
                    foreach (NodeAllowListError er in r.Errors)
                        Assert.LessOrEqual(er.Message.Length, 400, "an error message echoes too much [seed " + seed + ", iteration " + i + "]");
                    continue;
                }
                accepted++;
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (NodeEntry en in r.Snapshot.Entries)
                {
                    Assert.IsTrue(ids.Add(en.NodeId), "duplicate id accepted [seed " + seed + ", iteration " + i + "]");
                    Assert.IsTrue(NodeIds.IsNodeId(en.NodeId) && NodeIds.IsKid(en.Kid), "[seed " + seed + ", iteration " + i + "]");
                    Assert.IsTrue(en.Cidrs.Count >= 1 && en.Cidrs.Count <= NodeAllowListParser.MaxCidrsPerEntry);
                    Assert.IsTrue(en.AdvertisePort >= 1 && en.AdvertisePort <= 65535);
                    Assert.AreNotEqual(NodeRole.None, en.Role);
                }
            }
            TestContext.Out.WriteLine("20000 mutated files: " + accepted + " accepted, the rest refused, none threw");
        }

        // ======================================================================================================== timing of the verdict
        /// <summary>The verdict on a NodeHello must not take measurably longer or shorter depending on WHAT is wrong (unknown node, wrong proof, revoked, unknown kid, wrong source): medians over interleaved calls.</summary>
        [Test, Timeout(120000)]
        public void Verify_NodeAuthenticatorFailurePathsTakeTheSameTime()
        {
            byte[] k1 = Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray();
            ClusterSecrets secrets = ClusterSecrets.Create("k1", k1);
            NodeAllowListSnapshot list = Parse(
                "node city-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7001 kid=k1\n" +
                "node gone-1 role=city serial=1 cidr=127.0.0.0/8 advertise=127.0.0.1:7002 kid=k1 revoked\n" +
                "node far-1 role=city serial=1 cidr=10.0.0.0/8 advertise=10.0.0.9:7003 kid=k1\n");
            var auth = new NodeAuthenticator(secrets);
            byte[] binding = new byte[32];
            new Random(5).NextBytes(binding);
            IPAddress local = IPAddress.Loopback;
            Func<string, string, uint, string, byte[]> proof = (id, role, serial, kid) => NodeAuth.ComputeProof(secrets.DeriveNodeSecret("k1", id, NodeRoles.TryParse(role, out NodeRole r) ? r : NodeRole.City, serial), binding, id, role, serial);
            Func<string, string, uint, string, byte[], NodeHello> hello = (id, role, serial, kid, pr) => new NodeHello { ProtocolVersion = 1, BuildId = "b", NodeId = id, Role = role, Serial = serial, Kid = kid, IncarnationId = new string('a', 32), ClaimedGeneration = 0, Proof = pr };
            var cases = new List<KeyValuePair<string, NodeHello>>
            {
                new KeyValuePair<string, NodeHello>("valid", hello("city-1", "city", 1, "k1", proof("city-1", "city", 1, "k1"))),
                new KeyValuePair<string, NodeHello>("unknown node", hello("ghost-9", "city", 1, "k1", proof("city-1", "city", 1, "k1"))),
                new KeyValuePair<string, NodeHello>("wrong proof", hello("city-1", "city", 1, "k1", new byte[32])),
                new KeyValuePair<string, NodeHello>("revoked", hello("gone-1", "city", 1, "k1", proof("gone-1", "city", 1, "k1"))),
                new KeyValuePair<string, NodeHello>("unknown kid", hello("city-1", "city", 1, "k9", proof("city-1", "city", 1, "k1"))),
                new KeyValuePair<string, NodeHello>("wrong source", hello("far-1", "city", 1, "k1", proof("far-1", "city", 1, "k1"))),
                new KeyValuePair<string, NodeHello>("wrong serial", hello("city-1", "city", 2, "k1", proof("city-1", "city", 2, "k1"))),
                new KeyValuePair<string, NodeHello>("wrong role", hello("city-1", "dungeon", 1, "k1", proof("city-1", "dungeon", 1, "k1"))),
            };
            const int rounds = 4000;
            var samples = cases.ToDictionary(c => c.Key, c => new List<long>(rounds));
            for (int i = 0; i < 400; i++)
                foreach (KeyValuePair<string, NodeHello> c in cases)
                    auth.Verify(list, c.Value, binding, NodeRole.City, local, out _, out _);
            for (int i = 0; i < rounds; i++)
                foreach (KeyValuePair<string, NodeHello> c in cases)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    auth.Verify(list, c.Value, binding, NodeRole.City, local, out _, out _);
                    samples[c.Key].Add(Stopwatch.GetTimestamp() - t0);
                }
            double ticksPerUs = Stopwatch.Frequency / 1e6;
            var medians = samples.ToDictionary(kv => kv.Key, kv => { kv.Value.Sort(); return kv.Value[kv.Value.Count / 2] / ticksPerUs; });
            TestContext.Out.WriteLine("median microseconds per verdict (" + rounds + " interleaved rounds, 4 cores shared, .NET JIT): " + string.Join(", ", medians.Select(m => m.Key + " " + m.Value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture))));
            double min = medians.Values.Min(), max = medians.Values.Max();
            Assert.Less(max / min, 1.5, "the verdict time depends on what is wrong: " + string.Join(", ", medians.Select(m => m.Key + " " + m.Value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " us")));
        }

        // ======================================================================================================== cost of one bad hello (for the report, no assertion on the number)
        [Test, Timeout(120000)]
        public void Verify_MeasureTheHubCostOfOneBadHello()
        {
            ServerIdentity id = ServerIdentity.Generate();
            var responders = NodeRoles.All.Select(r => new SecureResponder(id.Accepted, NodeRoles.Prologue(r))).ToArray();
            byte[] helloForZone = new SecureInitiator(id.Current.Public, NodeRoles.Prologue(NodeRole.Zone)).CreateHello();
            byte[] helloForCity = new SecureInitiator(id.Current.Public, NodeRoles.Prologue(NodeRole.City)).CreateHello();
            byte[] helloForNobody = new SecureInitiator(id.Current.Public, NodeRoles.Prologue(NodeRole.None)).CreateHello();
            Func<byte[], int, double> time = (hello, n) =>
            {
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < n; i++)
                    foreach (SecureResponder r in responders)
                        if (r.TryAccept(hello, out _, out SecureSession s))
                        {
                            s.Dispose();
                            break;
                        }
                return sw.Elapsed.TotalMilliseconds / n;
            };
            time(helloForCity, 20);
            double city = time(helloForCity, 200);
            double zone = time(helloForZone, 200);
            double nobody = time(helloForNobody, 200);
            TestContext.Out.WriteLine("hub cost per hello (SecureResponder x3 prologues, " + Environment.ProcessorCount + " cores shared, .NET " + Environment.Version + " JIT): city " + city.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " ms, zone " + zone.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " ms, bad for every role " + nobody.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " ms");
            Assert.Greater(nobody, 0);
        }
    }
}
#endif
