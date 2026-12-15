using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// Grants (spec G1, DESIGN2 4.6): permission for one client connection of one node incarnation to take one character. Single use, hub-monotonic expiry, at most two outstanding per account, one per character, dies with its connection, its link and its account's session,
    /// bounded. The lease call that spends a grant is tested end to end in CoreRpcTests.
    /// </summary>
    [TestFixture]
    public class CoreGrantTests
    {
        private UnitHub hub;
        private long clock;
        private GrantTable table;
        private NodeSession a;
        private NodeSession b;

        [SetUp]
        public void SetUp()
        {
            clock = 1_000_000;
            hub = UnitHub.Create();
            a = FakeNodes.Connect(hub, "city-1");
            b = FakeNodes.Connect(hub, "city-2");
            table = new GrantTable(() => Interlocked.Read(ref clock), 59_999);
        }

        [TearDown]
        public void TearDown() => hub.Dispose();

        private void Advance(long ms) => Interlocked.Add(ref clock, ms);

        [Test]
        public void AGrantIsSingleUse_ReserveThenConsume_AndASecondReserveIsRefused()
        {
            GrantIssue i = table.Issue(a, 1, "acct-1", "char-1", 30_000);
            Assert.IsTrue(i.Issued);
            Assert.AreNotEqual(0UL, i.Grant.Id);
            HubGrant g = table.TryReserve(a, "char-1");
            Assert.AreSame(i.Grant, g);
            Assert.IsNull(table.TryReserve(a, "char-1"), "reserved: a second request cannot use it at the same time");
            Assert.IsTrue(table.Consume(g));
            Assert.IsNull(table.TryReserve(a, "char-1"), "consumed: gone");
            Assert.IsFalse(table.Consume(g), "consuming twice is refused");
            Assert.AreEqual(0, table.Outstanding);
        }

        [Test]
        public void Unreserve_AfterARetryableFailure_LetsTheNodeTryAgain_UntilItExpires()
        {
            table.Issue(a, 1, "acct-1", "char-1", 30_000);
            HubGrant g = table.TryReserve(a, "char-1");
            table.Unreserve(g);
            Assert.AreSame(g, table.TryReserve(a, "char-1"), "the database was down: the grant is still good");
            table.Unreserve(g);
            Advance(30_001);
            Assert.IsNull(table.TryReserve(a, "char-1"), "but not after its time");
        }

        [Test]
        public void TwoRequestsRacingForOneGrant_OnlyOneWins()
        {
            for (int round = 0; round < 200; round++)
            {
                string c = "char-race-" + round;
                table.Issue(a, 100 + round, "acct-r" + round, c, 30_000);
                int wins = 0;
                var go = new ManualResetEventSlim(false);
                var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
                {
                    go.Wait();
                    if (table.TryReserve(a, c) != null)
                        Interlocked.Increment(ref wins);
                })).ToList();
                threads.ForEach(t => t.Start());
                go.Set();
                threads.ForEach(t => Assert.IsTrue(t.Join(10_000)));
                Assert.AreEqual(1, wins, "round " + round);
            }
        }

        [Test]
        public void TheTtlIsClamped_ToFiveSecondsAtLeast_AndJustUnderTheTicketTtlAtMost()
        {
            HubGrant tiny = table.Issue(a, 1, "acct-1", "c1", 1).Grant;
            Assert.AreEqual(5_000, tiny.ExpiresMs - tiny.IssuedMs, "spec G1: not below 5 s");
            HubGrant huge = table.Issue(a, 2, "acct-2", "c2", long.MaxValue / 4).Grant;
            Assert.AreEqual(59_999, huge.ExpiresMs - huge.IssuedMs, "and below the ticket TTL");
            HubGrant negative = table.Issue(a, 3, "acct-3", "c3", -5).Grant;
            Assert.AreEqual(5_000, negative.ExpiresMs - negative.IssuedMs);
        }

        [Test]
        public void TheExpiryFollowsTheHubClock_NotTheWallClock()
        {
            // the hub's grant table is made with the HUB clock (HubContext): a stepped wall clock cannot extend or cut a grant
            var src = new ManualTimeSource(1_700_000_000_000L, 5_000);
            var hubClock = new HubClock(src);
            var t = new GrantTable(() => hubClock.NowMs, 59_999);
            t.Issue(a, 1, "acct-1", "char-1", 10_000);
            src.StepWall(-86_400_000L);
            src.Advance(9_000);
            Assert.IsNotNull(t.TryReserve(a, "char-1"), "a day back on the wall clock: nothing changed, 9 s of the 10 s are gone");
            t.Unreserve(t.Find("char-1"));
            src.StepWall(+86_400_000L);
            src.Advance(1_001);
            Assert.IsNull(t.TryReserve(a, "char-1"), "a day forward: nothing changed either, the 10 s are over");
        }

        [Test]
        public void AtMostTwoOutstandingPerAccount_AndOnePerCharacter_ANewerGrantReplacesTheOlder()
        {
            Assert.IsTrue(table.Issue(a, 1, "acct-1", "c1", 30_000).Issued);
            Assert.IsTrue(table.Issue(a, 2, "acct-1", "c2", 30_000).Issued);
            GrantIssue third = table.Issue(a, 3, "acct-1", "c3", 30_000);
            Assert.AreEqual(GrantRefusal.AccountLimit, third.Refusal);
            Assert.AreEqual(2, table.OutstandingForAccount("acct-1"));
            HubGrant old = table.Find("c1");
            GrantIssue again = table.Issue(a, 4, "acct-1", "c1", 30_000);
            Assert.IsTrue(again.Issued, "the same character again replaces the older grant: it is not a third");
            Assert.AreSame(old, again.Replaced);
            Assert.AreEqual(2, table.OutstandingForAccount("acct-1"));
            Assert.AreEqual(4, table.Find("c1").ConnKey);
        }

        [Test]
        public void ARefusedIssue_PutsBackTheGrantItReplaced()
        {
            // the old grant for c1 was made for another account (a bug upstream); the new one is for an account that is full: the refusal must not cost anybody the grant they had
            table.Issue(a, 1, "acct-X", "c1", 30_000);
            table.Issue(a, 2, "acct-1", "c2", 30_000);
            table.Issue(a, 3, "acct-1", "c3", 30_000);
            HubGrant before = table.Find("c1");
            GrantIssue refused = table.Issue(a, 4, "acct-1", "c1", 30_000);
            Assert.AreEqual(GrantRefusal.AccountLimit, refused.Refusal);
            Assert.AreSame(before, table.Find("c1"), "put back");
            Assert.AreEqual(1, table.OutstandingForAccount("acct-X"));
            Assert.AreEqual(2, table.OutstandingForAccount("acct-1"));
            Assert.IsNotNull(table.TryReserve(a, "c1"), "and still usable");
        }

        [Test]
        public void AnExpiredGrant_DoesNotCountAgainstTheAccount_AndAFullTableLooksForExpiredOnes()
        {
            var t = new GrantTable(() => Interlocked.Read(ref clock), 59_999, maxPerAccount: 2, maxTotal: 2);
            Assert.IsTrue(t.Issue(a, 1, "acct-1", "c1", 5_000).Issued);
            Assert.IsTrue(t.Issue(a, 2, "acct-1", "c2", 5_000).Issued);
            Assert.AreEqual(GrantRefusal.AccountLimit, t.Issue(a, 3, "acct-1", "c3", 5_000).Refusal);
            Advance(6_000);
            Assert.IsTrue(t.Issue(a, 3, "acct-1", "c3", 5_000).Issued, "the two old ones ran out: the account may enter again");
            Assert.IsTrue(t.Issue(a, 4, "acct-2", "c4", 5_000).Issued);
            Assert.AreEqual(GrantRefusal.TableFull, t.Issue(a, 5, "acct-3", "c5", 5_000).Refusal);
            Advance(6_000);
            Assert.IsTrue(t.Issue(a, 5, "acct-3", "c5", 5_000).Issued, "a full table sweeps its expired grants");
        }

        [Test]
        public void AGrantDiesWithItsConnection_ItsLink_AndItsAccountSession()
        {
            table.Issue(a, 1, "acct-1", "c1", 30_000);
            table.Issue(a, 2, "acct-2", "c2", 30_000);
            table.Issue(a, 3, "acct-3", "c3", 30_000);
            table.Issue(b, 1, "acct-4", "c4", 30_000);
            Assert.AreEqual(1, table.RevokeConnection(a.Id, 1), "the connection ended");
            Assert.IsNull(table.TryReserve(a, "c1"));
            Assert.AreEqual(1, table.RevokeAccount("acct-2"), "the account's session ended (logout, kick, ban)");
            Assert.IsNull(table.TryReserve(a, "c2"));
            Assert.IsTrue(table.RevokeCharacter("c3"), "an enter that failed elsewhere");
            Assert.IsFalse(table.RevokeCharacter("c3"));
            Assert.AreEqual(1, table.Outstanding);
            Assert.AreEqual(1, table.RevokeSession(b.Id), "the link ended");
            Assert.AreEqual(0, table.Outstanding);
            Assert.AreEqual(0, table.RevokeSession(b.Id));
        }

        [Test]
        public void AGrantIsUsefulOnlyToTheLinkAndTheIncarnationItWasMadeFor()
        {
            table.Issue(a, 1, "acct-1", "c1", 30_000);
            Assert.IsNull(table.TryReserve(b, "c1"), "another node cannot spend it");
            Assert.IsNotNull(table.TryReserve(a, "c1"));
            using (UnitHub h2 = UnitHub.Create(c => c.RequireProvenDeath = false))
            {
                NodeSession first = FakeNodes.Connect(h2, "city-1");
                var t2 = new GrantTable(() => 0, 59_999);
                t2.Issue(first, 1, "acct-1", "c1", 30_000);
                NodeSession second = FakeNodes.Connect(h2, "city-1"); // a new process of the same node id
                Assert.AreNotEqual(first.Incarnation, second.Incarnation);
                Assert.IsNull(t2.TryReserve(second, "c1"), "a grant made for one process is useless to another");
                Assert.IsNotNull(t2.TryReserve(first, "c1"));
            }
        }

        [Test]
        public void HasOutstanding_IsTrueOnlyForThatIncarnation_UntilItExpires()
        {
            table.Issue(a, 1, "acct-1", "c1", 30_000);
            Assert.IsTrue(table.HasOutstanding(a.Incarnation, "c1"));
            Assert.IsFalse(table.HasOutstanding(b.Incarnation, "c1"));
            Assert.IsFalse(table.HasOutstanding(a.Incarnation, "c2"));
            Advance(30_001);
            Assert.IsFalse(table.HasOutstanding(a.Incarnation, "c1"));
        }

        [Test]
        public void Sweep_DropsExpiredGrants_ButNotOneWhoseLeaseCallIsRunning()
        {
            table.Issue(a, 1, "acct-1", "c1", 5_000);
            table.Issue(a, 2, "acct-2", "c2", 5_000);
            HubGrant running = table.TryReserve(a, "c2");
            Advance(6_000);
            Assert.AreEqual(1, table.Sweep());
            Assert.IsNull(table.Find("c1"));
            Assert.IsNotNull(table.Find("c2"), "a grant that a lease call holds stays until the call ends");
            Assert.IsTrue(table.Consume(running));
        }

        [Test]
        public void TheOutstandingGauge_FollowsTheTable()
        {
            var seen = new List<int>();
            var t = new GrantTable(() => 0, 59_999, outstandingChanged: n => seen.Add(n));
            t.Issue(a, 1, "acct-1", "c1", 30_000);
            t.Issue(a, 2, "acct-2", "c2", 30_000);
            t.RevokeConnection(a.Id, 1);
            CollectionAssert.AreEqual(new[] { 1, 2, 1 }, seen);
        }

        [Test]
        public void ArgumentsThatCannotBeAGrant_AreInvalid()
        {
            Assert.AreEqual(GrantRefusal.Invalid, table.Issue(null, 1, "a", "c", 1).Refusal);
            Assert.AreEqual(GrantRefusal.Invalid, table.Issue(a, 0, "a", "c", 1).Refusal);
            Assert.AreEqual(GrantRefusal.Invalid, table.Issue(a, 1, "", "c", 1).Refusal);
            Assert.AreEqual(GrantRefusal.Invalid, table.Issue(a, 1, "a", null, 1).Refusal);
            StringAssert.DoesNotContain("acct", table.Issue(a, 1, "acct-secret", "c-secret", 1).Grant.ToString(), "a log line must not link a grant to an account or a character");
        }

        [Test]
        public void ANodeThatAsksForAMillionGrants_CannotGrowTheTable()
        {
            var t = new GrantTable(() => Interlocked.Read(ref clock), 59_999, maxPerAccount: 2, maxTotal: 1000);
            int issued = 0;
            for (int i = 0; i < 1_000_000; i++)
            {
                // many accounts, many characters: only the total bound stops it
                if (t.Issue(a, i + 1, "acct-" + i, "char-" + i, 30_000).Issued)
                    issued++;
                if (i % 10_000 == 0)
                    Assert.LessOrEqual(t.Outstanding, 1000);
            }
            Assert.LessOrEqual(t.Outstanding, 1000);
            Assert.AreEqual(1000, issued);
            // and one account with a million characters: two at a time, the rest refused
            var one = new GrantTable(() => Interlocked.Read(ref clock), 59_999);
            int ok = 0;
            for (int i = 0; i < 100_000; i++)
                if (one.Issue(a, i + 1, "acct-single", "ch-" + i, 30_000).Issued)
                    ok++;
            Assert.AreEqual(2, ok);
        }
    }
}
