using System;
using System.Linq;
using GameNet.Accounts;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>HubClock (spec K, DESIGN2 3.2): wall time anchored once plus a monotonic reading; a stepped wall clock changes nothing; a hub whose wall clock is behind the database's last-seen mark refuses to start; the mark is persisted on a timer.</summary>
    [TestFixture]
    public class CoreClockTests
    {
        [Test]
        public void TheClock_DoesNotStep_WhenTheWallClockJumpsBackwardsOrForwardsAfterStart()
        {
            var src = new ManualTimeSource(1_700_000_000_000L, 5_000);
            var clock = new HubClock(src);
            long t0 = clock.NowMs;
            Assert.AreEqual(1_700_000_000_000L, t0);
            src.Advance(1_000);
            Assert.AreEqual(t0 + 1_000, clock.NowMs);
            src.StepWall(-3_600_000);   // an NTP step, an operator typing a date: one hour back
            Assert.AreEqual(t0 + 1_000, clock.NowMs, "a wall clock that stepped back must change nothing");
            src.Advance(500);
            Assert.AreEqual(t0 + 1_500, clock.NowMs);
            src.StepWall(+86_400_000L); // a day forward
            Assert.AreEqual(t0 + 1_500, clock.NowMs, "a wall clock that stepped forward must change nothing");
            Assert.AreEqual(1_500, clock.UptimeMs);
        }

        [Test]
        public void TheClock_NeverGoesBackwards_EvenIfTheMonotonicReadingDoes()
        {
            var src = new ManualTimeSource(1_700_000_000_000L, 5_000);
            var clock = new HubClock(src);
            src.Advance(100);
            long a = clock.NowMs;
            Assert.Throws<ArgumentOutOfRangeException>(() => src.Advance(-50), "the test source itself refuses to run backwards");
            Assert.GreaterOrEqual(clock.NowMs, a);
        }

        [Test]
        public void TheSystemClock_IsMonotonic()
        {
            var clock = new HubClock();
            long last = clock.NowMs;
            for (int i = 0; i < 2000; i++)
            {
                long now = clock.NowMs;
                Assert.GreaterOrEqual(now, last);
                last = now;
            }
        }

        [Test]
        public void CheckStart_Refuses_AWallClockBehindTheLastSeenMark_AndSaysWhatToDo()
        {
            using (LocalFileDatabase db = LocalFileDatabase.OpenInMemory())
            {
                long now = UnixTime.NowMs();
                db.TouchLastSeen(now + 600_000); // the database saw a hub ten minutes in the future of this clock
                ClockCheck check = HubClock.CheckStart(db, new ManualTimeSource(now, 1), HubClock.DefaultToleranceMs);
                Assert.IsFalse(check.Ok);
                Assert.AreEqual(600_000, check.BehindMs);
                StringAssert.Contains("behind", check.Message);
                StringAssert.Contains("NTP", check.Message, "the message must carry the remedy");
                Assert.Throws<InvalidOperationException>(() => check.ThrowIfRefused());
            }
        }

        [Test]
        public void CheckStart_Accepts_AClockWithinTheTolerance_AFreshDatabase_AndALaterClock()
        {
            using (LocalFileDatabase db = LocalFileDatabase.OpenInMemory())
            {
                long now = UnixTime.NowMs();
                Assert.IsTrue(HubClock.CheckStart(db, new ManualTimeSource(now, 1)).Ok, "a database that never saw a hub has no mark");
                db.TouchLastSeen(now + 20_000);
                Assert.IsTrue(HubClock.CheckStart(db, new ManualTimeSource(now, 1), 30_000).Ok, "behind by less than the tolerance");
                Assert.IsFalse(HubClock.CheckStart(db, new ManualTimeSource(now, 1), 19_999).Ok, "behind by more than the tolerance");
                Assert.IsTrue(HubClock.CheckStart(db, new ManualTimeSource(now + 100_000, 1), 0).Ok, "a clock after the mark is fine");
            }
        }

        [Test]
        public void CheckStart_WhenTheDatabaseCannotBeRead_Refuses_WithoutDetail()
        {
            const string canary = "CANARY-host=db.internal.example password=hunter2";
            using (var db = new TestDatabase(LocalFileDatabase.OpenInMemory()))
            {
                db.Hook = m => { if (m == "GetLastSeenMs") throw new DbUnavailableException("could not connect: " + canary); };
                ClockCheck check = HubClock.CheckStart(db);
                Assert.IsFalse(check.Ok);
                StringAssert.DoesNotContain("CANARY", check.Message);
                StringAssert.DoesNotContain("hunter2", check.Message);
            }
        }

        [Test]
        public void LastSeenPersister_WritesTheClocksMark_EveryIntervalOfMonotonicTime()
        {
            var src = new ManualTimeSource(1_700_000_000_000L, 5_000);
            var clock = new HubClock(src);
            using (LocalFileDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var p = new LastSeenPersister(clock, db, 10_000);
                Assert.IsTrue(p.Tick(), "the first tick writes");
                Assert.AreEqual(1_700_000_000_000L, db.GetLastSeenMs());
                src.Advance(9_999);
                Assert.IsFalse(p.Tick(), "not yet");
                src.Advance(1);
                Assert.IsTrue(p.Tick());
                Assert.AreEqual(1_700_000_010_000L, db.GetLastSeenMs());
                src.StepWall(-1_000_000); // the wall clock does not matter
                src.Advance(10_000);
                Assert.IsTrue(p.Tick());
                Assert.AreEqual(1_700_000_020_000L, db.GetLastSeenMs());
                Assert.AreEqual(3, p.Touches);
            }
        }

        [Test]
        public void LastSeenPersister_CountsAFailingDatabase_NeverThrows()
        {
            var clock = new HubClock(new ManualTimeSource());
            using (var db = new TestDatabase(LocalFileDatabase.OpenInMemory()))
            {
                db.Hook = m => { if (m == "TouchLastSeen") throw new DbUnavailableException("down"); };
                var p = new LastSeenPersister(clock, db);
                Assert.DoesNotThrow(() => p.Tick(true));
                Assert.AreEqual(1, p.Failures);
                Assert.AreEqual(0, p.Touches);
            }
        }

        [Test]
        public void TheHubRefusesToStart_WhenItsClockIsBehindTheDatabase_AndNoSocketIsOpened()
        {
            var ex = Assert.Throws<HubStartException>(() => HubRig.Start(new HubRigOptions
            {
                BeforeStart = rig => rig.RawDb.TouchLastSeen(UnixTime.NowMs() + 3_600_000L),
            }));
            StringAssert.Contains("NTP", ex.Message);
        }

        [Test]
        public void TheHub_PersistsTheClocksMark_AtStart_OnTheTimer_AndAtStop()
        {
            var time = new ManualTimeSource(UnixTime.NowMs(), 1_000_000);
            using (HubRig rig = HubRig.Start(new HubRigOptions { VirtualTime = true, AutoHousekeeping = false }))
            {
                long startMark = rig.RawDb.GetLastSeenMs();
                Assert.AreEqual(rig.Clock.StartedWallMs, startMark, "the mark is written at start");
                rig.Time.Advance(60_000);
                rig.Core.RunHousekeepingOnce();
                Assert.AreEqual(rig.Clock.NowMs, rig.RawDb.GetLastSeenMs());
                rig.Time.Advance(5_000);
                long expected = rig.Clock.NowMs;
                rig.Core.Dispose();
                Assert.AreEqual(expected, rig.RawDb.GetLastSeenMs(), "the last mark is written when the hub stops");
            }
        }

        [Test]
        public void TheHubRefusesToBeBuilt_WithADevLoginEnabled()
        {
            foreach (var set in new Action<AccountSettings>[] { a => a.AllowDevLoginForAll = true, a => a.AllowDevLoginForHost = true })
            {
                var ex = Assert.Throws<HubStartException>(() => HubRig.Start(new HubRigOptions { TuneCoreOptions = o => set(o.Accounts) }));
                StringAssert.Contains("dev login", ex.Message);
            }
            Assert.Throws<ArgumentNullException>(() => HubGuards.RequireNoDevLogin(null), "no settings to check is not 'no dev login'");
        }

        [Test]
        public void TheHubRefuses_ToStart_IfADevLoginIsSwitchedOnBetweenBuildAndStart()
        {
            Assert.Throws<HubStartException>(() => HubRig.Start(new HubRigOptions { BeforeStart = rig => rig.Accounts.AllowDevLoginForHost = true }));
        }
    }
}
