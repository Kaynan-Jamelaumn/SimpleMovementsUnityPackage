#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Tests written WITH the fixes of the second verification round (task F) for the Transport folder: what the new limits, budgets and callbacks promise, tried from the hostile side on real loopback sockets.
    /// </summary>
    [TestFixture]
    public class ClusterFixTransportTests
    {
        // ================================================================================================ idle limit derivation
        [Test]
        public void TheIdleLimitFollowsTheAnnouncedHeartbeatUnlessItWasSetExplicitly()
        {
            const int Default = SecureTcpOptions.DefaultIdleTimeoutMs;
            Assert.AreEqual(Default, new SecureTcpOptions().IdleTimeoutMs);
            // the default means "derive": 3 x the heartbeat period, on both ends
            Assert.AreEqual(21_000, SecureTcpOptions.EffectiveIdleMs(Default, 7_000, false));
            Assert.AreEqual(21_000, SecureTcpOptions.EffectiveIdleMs(Default, 7_000, true));
            // 0 derives on the node and stays "no limit" on the hub
            Assert.AreEqual(6_000, SecureTcpOptions.EffectiveIdleMs(0, 2_000, true));
            Assert.AreEqual(0, SecureTcpOptions.EffectiveIdleMs(0, 2_000, false));
            // anything else is an explicit override
            Assert.AreEqual(500, SecureTcpOptions.EffectiveIdleMs(500, 7_000, false));
            Assert.AreEqual(500, SecureTcpOptions.EffectiveIdleMs(500, 7_000, true));
            // a hostile heartbeat period cannot overflow the arithmetic
            Assert.Greater(SecureTcpOptions.EffectiveIdleMs(Default, uint.MaxValue, true), 0);
        }

        // ================================================================================================ per-source concurrency, probation and the per-node bucket
        [Test, Timeout(60000)]
        public void OneSourceHoldsAtMostItsShareOfTheUnauthenticatedSlots_AndTheRestOfTheSlotsStayFree()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.MaxUnauthenticated = 16;
                o.MaxUnauthenticatedPerSource = 3;
                o.PreAuthTimeoutMs = 5000;
            }))
            {
                var held = new List<RawNode>();
                try
                {
                    for (int i = 0; i < 12; i++)
                        held.Add(RawNode.Connect(rig.Port));
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.UnauthLimit) >= 9, 3000), "the sockets above the share were not refused: " + rig.Rejected(NodeRejectReason.UnauthLimit));
                    Assert.AreEqual(3, rig.Server.UnauthenticatedCount);
                    int open = held.Count(n => !n.PeerClosed(30));
                    Assert.AreEqual(3, open);
                    // an honest node is not shut out by the three: its slot comes back when one of the three ends
                    held[0].Dispose();
                    ConnectResult r = null;
                    Assert.IsTrue(ClusterKit.WaitFor(() =>
                    {
                        r = rig.Connect(rig.City1(), new ClusterTestClientListener());
                        return r.Outcome == ConnectOutcome.Connected;
                    }, 8000), "an honest node could not connect once one of the three slots was free");
                    r.Link.Close(LinkCloseReason.Application);
                }
                finally
                {
                    foreach (RawNode n in held)
                        n.Dispose();
                }
            }
        }

        [Test, Timeout(60000)]
        public void AConnectionFromAnOverBudgetSourceThatNeverNamesItselfIsCutAtTheProbationDeadline()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.ConnectBurstPerSource = 1;
                o.ConnectPerSecondPerSource = 0.001;
                o.ProbationMs = 400;
                o.PreAuthTimeoutMs = 20_000;
                o.MaxUnauthenticatedPerSource = 8;
            }))
            {
                using (RawNode first = RawNode.Connect(rig.Port)) // the one token
                using (RawNode second = RawNode.Connect(rig.Port)) // probation
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    Assert.IsTrue(second.PeerClosed(3000), "a probation socket that says nothing must be closed");
                    Assert.Less(sw.ElapsedMilliseconds, 2500, "closed at the probation deadline, not at the pre-auth timeout");
                    Assert.IsTrue(ClusterKit.WaitFor(() => rig.Rejected(NodeRejectReason.ConnectRate) >= 1, 2000), "counted as a refusal for the connect rate");
                    Assert.IsFalse(first.PeerClosed(50), "the socket that had its token keeps the whole pre-auth window");
                }
            }
        }

        [Test, Timeout(60000)]
        public void ARestartStormOfOneNodeIsRefusedByItsOwnBucketWhileASiblingBehindTheSameAddressStillConnects()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start(o =>
            {
                o.ConnectBurstPerNode = 2;
                o.ConnectPerSecondPerNode = 0.001;
            }))
            {
                int connected = 0, busy = 0;
                for (int i = 0; i < 6; i++)
                {
                    ConnectResult r = rig.Connect(rig.City1(), new ClusterTestClientListener());
                    if (r.Outcome == ConnectOutcome.Connected)
                    {
                        connected++;
                        r.Link.Close(LinkCloseReason.Application);
                        r.Link.WaitClosed(2000);
                    }
                    else if (r.Outcome == ConnectOutcome.RejectedBusy)
                        busy++;
                }
                Assert.AreEqual(2, connected, "the per-node burst");
                Assert.AreEqual(4, busy, "the rest are told to back off (Busy)");
                Assert.GreaterOrEqual(rig.Rejected(NodeRejectReason.ConnectRate), 4);
                ConnectResult sibling = rig.Connect(rig.Mint("city-2", NodeRole.City, 2), new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.Connected, sibling.Outcome, "city-2 shares only the address with the flood");
                sibling.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test]
        public void TheOptionsRefuseABucketThatNeverRefillsAndAShareAboveTheWhole()
        {
            Assert.Throws<ArgumentException>(() => new SecureTcpOptions { ConnectPerSecondPerNode = 0 }.Validate());
            Assert.Throws<ArgumentException>(() => new SecureTcpOptions { MaxUnauthenticatedPerSource = 0 }.Validate());
            Assert.DoesNotThrow(() => new SecureTcpOptions { MaxUnauthenticated = 4, MaxUnauthenticatedPerSource = 5 }.Validate(), "a share above the whole is allowed and simply capped by the whole");
            Assert.Throws<ArgumentException>(() => new SecureTcpOptions { ProbationMs = 1 }.Validate());
            Assert.DoesNotThrow(() => new SecureTcpOptions().Validate());
        }

        // ================================================================================================ the log hand-off
        private sealed class BlockedSink : ILogSink
        {
            public readonly ManualResetEventSlim Gate = new ManualResetEventSlim(false);
            private int writes;

            public int Writes => Volatile.Read(ref writes);

            public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
            {
                Interlocked.Increment(ref writes);
                Gate.Wait(20_000);
            }
        }

        [Test, Timeout(60000)]
        public void ABlockedSinkNeverStallsACallerForLong_ExtraLinesAreDroppedAndCounted_AndTheCountersAreExact()
        {
            var sink = new BlockedSink();
            var diag = new ClusterDiagnostics(sink);
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                const int n = 2000;
                for (int i = 0; i < n; i++)
                    diag.RejectedAsync(NodeRejectReason.Address, "10.0.0." + (i % 250));
                // the first call waits at most the hand-off, the others do not wait at all
                Assert.Less(sw.ElapsedMilliseconds, 3000, "2000 refusals took " + sw.ElapsedMilliseconds + " ms with a blocked sink");
                Assert.AreEqual(n, diag.RejectedCount(NodeRejectReason.Address), "a counter is never lost");
                Assert.Greater(diag.DroppedLogLines, 0, "lines beyond the ring are dropped, not queued without bound");
                Assert.AreEqual(1, sink.Writes, "one write is stuck in the sink; the limiter and the ring hold the rest");
            }
            finally
            {
                sink.Gate.Set();
            }
            Assert.IsTrue(diag.WaitLogsWritten(10_000), "the ring drains once the sink answers again");
        }

        [Test]
        public void ALineHandedToTheLogThreadIsWrittenBeforeTheCallReturnsWhenTheSinkIsFast()
        {
            var log = new ClusterTestLog();
            var diag = new ClusterDiagnostics(log);
            diag.RejectedAsync(NodeRejectReason.Address, "10.1.2.3");
            Assert.IsTrue(log.Lines.Any(l => l.Contains("reason=address")), "the line was not written when the call returned");
            Assert.AreEqual(1, diag.RejectedCount(NodeRejectReason.Address));
        }

        // ================================================================================================ the allow-list
        private static string Entry(string cidr) => "node n-1 role=city serial=1 cidr=" + cidr + " advertise=127.0.0.1:7001 kid=k1\n";

        [Test]
        public void TheWidestNetworkAnEntryMayNameIsASlash8ForIPv4AndASlash32ForIPv6()
        {
            foreach (string ok in new[] { "10.0.0.0/8", "10.1.0.0/16", "10.1.2.3/32", "fd00::/32", "fd00:1::/48", "::ffff:10.0.0.0/104" })
                Assert.IsTrue(NodeAllowListParser.Parse(Entry(ok)).IsValid, ok);
            foreach (string wide in new[] { "0.0.0.0/0", "10.0.0.0/7", "128.0.0.0/1", "::/0", "fd00::/31", "::ffff:10.0.0.0/103", "::ffff:0.0.0.0/96" })
                Assert.IsFalse(NodeAllowListParser.Parse(Entry(wide)).IsValid, wide);
        }

        [Test]
        public void TheAllocationFreeMembershipAgreesWithTheAddressFormForEveryRandomNetworkAndAddress()
        {
            var rnd = new Random(20261202);
            for (int i = 0; i < 5000; i++)
            {
                bool v6 = rnd.Next(3) == 0;
                var b = new byte[v6 ? 16 : 4];
                rnd.NextBytes(b);
                int prefix = rnd.Next(0, b.Length * 8 + 1);
                Assert.IsTrue(IpCidr.TryParse(new IPAddress(b) + "/" + prefix, out IpCidr c, out _));
                var probe = (byte[])b.Clone();
                if (rnd.Next(2) == 0)
                    probe[rnd.Next(probe.Length)] ^= (byte)(1 << rnd.Next(8));
                var ip = new IPAddress(probe);
                Assert.IsTrue(IpCidr.TryGetBytes(ip, out byte[] bytes));
                Assert.AreEqual(c.Contains(ip), c.ContainsBytes(bytes));
            }
            Assert.IsFalse(IpCidr.TryParse("10.0.0.0/8", out IpCidr v4, out _) ? v4.ContainsBytes(new byte[16]) : true);
            Assert.IsFalse(v4.ContainsBytes(null));
        }

        [Test]
        public void AuthorizationOfALiveLinkAlsoLooksAtItsSourceAddress()
        {
            var holder = new NodeAllowListHolder();
            Assert.IsTrue(holder.TryLoadText("node n-1 role=city serial=1 cidr=10.1.0.0/16 advertise=10.1.0.9:7001 kid=k1\n", out _));
            Assert.IsTrue(holder.IsAuthorized("n-1", NodeRole.City, 1, IPAddress.Parse("10.1.2.3")));
            Assert.IsFalse(holder.IsAuthorized("n-1", NodeRole.City, 1, IPAddress.Parse("10.2.2.3")), "an address outside the entry");
            Assert.IsFalse(holder.IsAuthorized("n-1", NodeRole.City, 2, IPAddress.Parse("10.1.2.3")), "serial bumped");
            Assert.IsFalse(holder.IsAuthorized("n-1", NodeRole.City, 1, null), "no address");
            Assert.IsTrue(holder.TryLoadText("node n-1 role=city serial=1 cidr=10.9.0.0/16 advertise=10.1.0.9:7001 kid=k1\n", out _));
            Assert.IsFalse(holder.IsAuthorized("n-1", NodeRole.City, 1, IPAddress.Parse("10.1.2.3")), "the entry was moved: the old address is out");
        }

        // ================================================================================================ credentials
        [Test]
        public void NodeCredentialsComeFromAFileOrFromTheCallerButTheEnvironmentOnlyInADevelopmentLauncher()
        {
            string text = NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()).ToText();
            Func<string, string> env = name => name == "SM_NODE" ? text : null;
            Assert.IsFalse(NodeCredentials.TryLoad(env, "SM_NODE", null, out _, out string problem));
            StringAssert.DoesNotContain(text.Substring(text.LastIndexOf(':') + 1), problem, "the problem must not echo the secret");
            Assert.IsTrue(NodeCredentials.TryLoad(env, "SM_NODE", null, out NodeCredentials c, out _, null, false, allowDevelopmentEnvironment: true));
            c.Dispose();
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cfix-cred-" + Guid.NewGuid().ToString("N"));
            try
            {
                System.IO.File.WriteAllText(path, text + "\n");
                // an ignored environment variable falls back to the file
                Assert.IsTrue(NodeCredentials.TryLoad(env, "SM_NODE", path, out c, out _, null, true));
                c.Dispose();
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        // ================================================================================================ the node side of the Welcome
        [Test, Timeout(60000)]
        public void ANodeRefusesAHubWhoseAclVersionDiffersAndTreatsItAsTerminal()
        {
            using (ClusterHubRig rig = ClusterHubRig.Start())
            {
                ConnectResult r = rig.Connect(rig.City1(), new ClusterTestClientListener(), o => o.ExpectedAclVersion = (uint)LinkAcl.Version + 1);
                Assert.AreEqual(ConnectOutcome.AclMismatch, r.Outcome);
                Assert.IsTrue(r.Terminal);
                ConnectResult ok = rig.Connect(rig.City1(), new ClusterTestClientListener());
                Assert.AreEqual(ConnectOutcome.Connected, ok.Outcome);
                Assert.AreEqual((uint)LinkAcl.Version, ok.Welcome.AclVersion, "the transport announces the ACL version of the code, whatever the admitter says");
                ok.Link.Close(LinkCloseReason.Application);
            }
        }

        [Test]
        public void TheReconnectCapFollowsTheAnnouncedLeaseAndNeverGrows()
        {
            var policy = new ReconnectPolicy(250, 8_000);
            var w = new Welcome { TLeaseMs = 30_000, TRenewMs = 10_000, THbMs = 2_000, TRpcMs = 5_000 };
            policy.ApplyWelcome(w);
            // freeze 24 s - renew 10 s - pump 1 s = 13 s of tolerance; minus the default hub start (5 s) and authentication (3 s) = 5 s
            Assert.AreEqual(5_000, policy.CapMs);
            policy.ApplyWelcome(new Welcome { TLeaseMs = 3_600_000, TRenewMs = 15_000, THbMs = 2_000, TRpcMs = 5_000 });
            Assert.AreEqual(5_000, policy.CapMs, "a longer lease never raises the cap again");
            policy.ApplyWelcome(new Welcome { TLeaseMs = 1_000, TRenewMs = 900, THbMs = 100, TRpcMs = 100 });
            Assert.GreaterOrEqual(policy.CapMs, 250, "never below the base");
            policy.ApplyWelcome(null);
            for (int i = 0; i < 20; i++)
                Assert.LessOrEqual(policy.NextDelayMs(), policy.CapMs);
        }
    }
}
#endif
