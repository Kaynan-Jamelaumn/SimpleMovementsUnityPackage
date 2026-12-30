#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using GameNet.Accounts;
using GameNet.Capacity;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// FINAL VERIFY, lens 2 (invade): tests that go with the fixes of F1, F2, F4, F5, F6, F8, F9 and F10. Pure code, fake clocks.
    /// </summary>
    public class FinalVerifyInvadeFixTests
    {
        private static ConnectionGuard Guard(ManualClock clock, Action<ConnectionGuardOptions> tune)
        {
            var o = new ConnectionGuardOptions { ConnectBurstPerAddress = 1000, ConnectBurstPerCoarse = 100_000, ConnectPerSecondPerCoarse = 1000 };
            tune?.Invoke(o);
            return new ConnectionGuard(o, () => clock.NowMs);
        }

        private static void LogIn(ConnectionGuard g, long key, string address, string account, ConnectionStage stage = ConnectionStage.LoggedIn)
        {
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(key, address, false, out _), "connection " + key);
            g.OnProven(key);
            g.OnStateChanged(key, ConnectionStage.Secure);
            g.OnAuthenticated(key, account, true);
            g.OnStateChanged(key, stage);
        }

        // ================================================================== F2: the connection table
        [Test]
        public void Verify_FullTable_EvictsTheOldestIdleLoggedInConnection_OfTheAddressThatHoldsTheMost_ForANewcomer()
        {
            var clock = new ManualClock();
            ConnectionGuard g = Guard(clock, o => { o.MaxTotalConnections = 20; o.MaxPreAuthTotal = 100; });
            long key = 1;
            for (int a = 1; a <= 4; a++)
                for (int i = 0; i < (a == 1 ? 8 : 4); i++)
                {
                    clock.Advance(100);
                    LogIn(g, key++, "203.0.113." + a, "acct" + key);
                }
            Assert.AreEqual(20, g.Connections);
            clock.Advance(100);
            GuardVerdict v = g.Admit(1000, "198.51.100.7", false, out long evicted);
            Assert.AreEqual(GuardVerdict.Allow, v, "a newcomer is not refused while idle logged-in connections hold the table");
            Assert.AreEqual(1L, evicted, "the oldest idle connection of the address that holds the most (203.0.113.1)");
            Assert.AreEqual(20, g.Connections);
        }

        [Test]
        public void Verify_FullTable_NeverEvictsACharacterInAWorld_OrAnEnteringOne()
        {
            var clock = new ManualClock();
            ConnectionGuard g = Guard(clock, o => { o.MaxTotalConnections = 10; o.MaxPreAuthTotal = 100; });
            for (int i = 1; i <= 10; i++)
            {
                clock.Advance(10);
                LogIn(g, i, "203.0.113." + i, "acct" + i, i % 2 == 0 ? ConnectionStage.InWorld : ConnectionStage.Entering);
            }
            GuardVerdict v = g.Admit(99, "198.51.100.7", false, out long evicted);
            Assert.AreEqual(GuardVerdict.RejectTooManyPreAuth, v, "nothing idle to give way: the newcomer is refused, nobody is evicted");
            Assert.AreEqual(ConnectionGuard.NoEviction, evicted);
            Assert.AreEqual(10, g.Connections);
        }

        [Test]
        public void Verify_FullTable_ANewcomerWhoseAddressHoldsAsManyIsNotGivenAnotherAddresssSocket()
        {
            var clock = new ManualClock();
            ConnectionGuard g = Guard(clock, o => { o.MaxTotalConnections = 6; o.MaxPreAuthTotal = 100; });
            for (int i = 1; i <= 3; i++) { clock.Advance(10); LogIn(g, i, "203.0.113.1", "a" + i); }
            for (int i = 4; i <= 6; i++) { clock.Advance(10); LogIn(g, i, "203.0.113.2", "b" + i); }
            // a newcomer from .1, which already holds three, may not evict .2's three (a swap between equals)
            GuardVerdict v = g.Admit(50, "203.0.113.1", false, out long evicted);
            Assert.AreEqual(GuardVerdict.RejectTooManyPreAuth, v);
            Assert.AreEqual(ConnectionGuard.NoEviction, evicted);
        }

        [Test]
        public void Verify_AConnectionThatPingsForeverAtTheCharacterList_IsStillEndedAtTheHardLimit()
        {
            var clock = new ManualClock();
            ConnectionGuard g = Guard(clock, o => { o.LoggedInMaxMs = 600_000; o.LoggedInIdleMs = 300_000; });
            LogIn(g, 1, "203.0.113.1", "idler");
            LogIn(g, 2, "203.0.113.2", "player", ConnectionStage.InWorld);
            bool idlerGone = false;
            for (int t = 0; t < 40 && !idlerGone; t++)
            {
                clock.Advance(30_000);
                g.OnFrame(1, 20); // a ping every 30 s: the 5-minute idle deadline never fires
                g.OnFrame(2, 20);
                idlerGone = g.Overdue().Contains(1L);
                if (idlerGone)
                    Assert.GreaterOrEqual(clock.NowMs, 600_000, "not before the limit");
            }
            Assert.IsTrue(idlerGone, "a socket that pings at the character list is not kept for ever");
            clock.Advance(3_600_000);
            g.OnFrame(2, 20);
            CollectionAssert.DoesNotContain(g.Overdue(), 2L, "a character in a world has no such limit");
        }

        [Test]
        public void Verify_TheHardLimit_IsShorterWhileTheTableIsNearlyFull()
        {
            var clock = new ManualClock();
            ConnectionGuard g = Guard(clock, o => { o.MaxTotalConnections = 10; o.LoggedInMaxMs = 900_000; o.LoggedInMaxUnderPressureMs = 100_000; o.LoggedInIdleMs = 60_000; o.MaxPreAuthTotal = 100; });
            for (int i = 1; i <= 9; i++)
                LogIn(g, i, "203.0.113." + i, "acct" + i);
            clock.Advance(50_000);
            for (int i = 1; i <= 9; i++)
                g.OnFrame(i, 20);
            clock.Advance(55_000); // 105 s at the list, pinging: the table is 90% full, so the short limit (100 s, never below the idle limit of 60 s) applies
            for (int i = 1; i <= 9; i++)
                g.OnFrame(i, 20);
            Assert.AreEqual(9, g.Overdue().Count);
        }

        // ================================================================== F1: details of the new admission rules
        [Test]
        public void Verify_ABusyAnswer_MovesTheChannelUpDeadlineOnce_AndNotAtAllAfterAHandshakeWasTried()
        {
            var clock = new ManualClock();
            ConnectionGuard g = Guard(clock, o => { });
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(1, "203.0.113.1", false, out _));
            g.OnFrame(1, 86);
            clock.Advance(4_000);
            g.OnBusyAnswered(1); // deadline moves to 9 s
            clock.Advance(4_000);
            g.OnBusyAnswered(1); // t = 8 s: a second answer moves nothing
            clock.Advance(1_100); // t = 9.1 s
            CollectionAssert.Contains(g.Overdue(), 1L, "one extension per connection, however often it is answered busy");

            var clock2 = new ManualClock();
            ConnectionGuard g2 = Guard(clock2, o => { });
            Assert.AreEqual(GuardVerdict.Allow, g2.Admit(1, "203.0.113.2", false, out _));
            g2.OnFrame(1, 86);
            Assert.AreEqual(GuardVerdict.Allow, g2.OnHandshakeAttempt(1)); // it already cost elliptic-curve work
            clock2.Advance(4_000);
            g2.OnBusyAnswered(1);
            clock2.Advance(1_100);
            CollectionAssert.Contains(g2.Overdue(), 1L, "no extension at all for a connection that already tried a handshake");
        }

        [Test]
        public void Verify_OneAddress_CannotHoldMoreThanItsShareOfThePool()
        {
            var clock = new ManualClock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 64; o.MaxPreAuthPerIp = 50; o.MaxConnectionsPerIp = 100; o.MaxPreAuthPerCoarse = 1000; });
            long key = 1;
            for (int i = 0; i < 60; i++)
            {
                if (g.Admit(key, "203.0.113.9", false, out long ev) == GuardVerdict.Allow)
                    g.OnProven(key); // proven half-open sockets
                key++;
                clock.Advance(1_500);
            }
            Assert.LessOrEqual(g.PreAuthOf("203.0.113.9"), 16, "a quarter of the pool of 64");
            Assert.AreEqual(GuardVerdict.Allow, g.Admit(key, "198.51.100.1", false, out _), "and everybody else still gets in");
        }

        [Test]
        public void Verify_UnderAttack_APartOfThePoolIsKeptForAddressesWhereAnAccountAuthenticatedLately()
        {
            var clock = new ManualClock();
            ConnectionGuard g = Guard(clock, o => { o.MaxPreAuthTotal = 64; o.MaxPreAuthPerCoarse = 100_000; });
            LogIn(g, 1, "198.51.100.7", "returning");
            g.OnDisconnect(1);
            Assert.IsTrue(g.HasRecentAuthentication("198.51.100.7"));
            g.Defense.Set(DefenseLevel.Elevated);
            int ceiling = DefenseControl.Scale(64, DefenseControl.CapDivisor(DefenseLevel.Elevated));
            long key = 100;
            for (int i = 0; i < 400; i++)
            {
                if (g.Admit(key, "203." + (i / 250) + "." + (i % 250) + ".1", false, out _) == GuardVerdict.Allow)
                    g.OnProven(key);
                key++;
                clock.Advance(20);
            }
            Assert.Less(g.PreAuthConnections, ceiling, "strangers never take the last places (pre-auth " + g.PreAuthConnections + " of " + ceiling + ")");
            GuardVerdict v = g.Admit(key, "198.51.100.7", false, out long evicted);
            Assert.AreEqual(GuardVerdict.Allow, v);
            Assert.AreEqual(ConnectionGuard.NoEviction, evicted, "the returning address takes a reserved place: nobody had to give way");
        }

        // ================================================================== F6: names
        [TestCase("Bob\u202Eevil", "Bobevil")]
        [TestCase("a\u200Bb\u2028c\ufeffd", "abcd")]
        [TestCase("<b>Mia</b>", "<b>Mia</b>")] // (Strip leaves markup alone: the caller removes the brackets)
        [TestCase("Zo\u00EB", "Zo\u00EB")]
        [TestCase("\uD83D\uDE00Hi", "\uD83D\uDE00Hi")]
        [TestCase("tab\tand\nnewline", "tabandnewline")]
        public void Verify_Strip_RemovesEverythingValidateTextRefuses(string input, string expected)
        {
            string stripped = Validate.Strip(input, 20);
            Assert.AreEqual(expected, stripped);
            Assert.IsTrue(stripped.Length == 0 || Validate.Text(stripped, 0, 400));
        }

        [Test]
        public void Verify_Strip_RemovesALoneSurrogate()
        {
            // built here, not as a [TestCase] argument: a lone surrogate does not survive the test adapter's serialisation of arguments
            string input = "lone" + (char)0xD800 + "surrogate";
            Assert.AreEqual("lonesurrogate", Validate.Strip(input, 20));
            Assert.AreEqual("ab", Validate.Strip("a" + (char)0xDC00 + "b", 20), "a lone low surrogate goes as well");
        }

        [Test]
        public void Verify_Strip_IsBounded_AndNeverThrows()
        {
            var rnd = new Random(7);
            for (int i = 0; i < 20_000; i++)
            {
                var c = new char[rnd.Next(0, 600)];
                for (int k = 0; k < c.Length; k++)
                    c[k] = (char)rnd.Next(0, 0x2100 + (rnd.Next(5) == 0 ? 0xDF00 : 0));
                string s = Validate.Strip(new string(c), rnd.Next(-2, 25));
                Assert.LessOrEqual(s.Length, 24);
                Assert.IsTrue(s.Length == 0 || Validate.Text(s, 0, 100), "stripped text is acceptable text");
            }
            Assert.AreEqual("", Validate.Strip(null, 10));
            Assert.AreEqual("ab", Validate.Strip("abcdef", 2));
            Assert.AreEqual("a", Validate.Strip("a\uD83D\uDE00", 2), "a surrogate pair is kept whole or not at all");
        }

        // ================================================================== F9: the live guard has a memory
        private static List<LoadSloVerdict> Verdicts(params LoadVerdictOutcome[] outcomes)
        {
            var list = new List<LoadSloVerdict>();
            for (int i = 0; i < outcomes.Length; i++)
                list.Add(new LoadSloVerdict("obj" + i, outcomes[i], 1.0));
            return list;
        }

        [Test]
        public void Verify_LiveGuardTracker_OneBadReadingChangesNothing_APersistentBreachLowers_AndHealthRestoresStepByStep()
        {
            var alarms = new List<string>();
            var t = new LiveGuardTracker { Alarm = alarms.Add };
            Assert.AreEqual(1.0, t.Step(Verdicts(LoadVerdictOutcome.Fail)).Factor, "one failing evaluation: nothing yet");
            t.Step(Verdicts(LoadVerdictOutcome.Pass));
            Assert.AreEqual(1.0, t.Factor);
            t.Step(Verdicts(LoadVerdictOutcome.Fail));
            double lowered = t.Step(Verdicts(LoadVerdictOutcome.Fail)).Factor;
            Assert.AreEqual(LiveGuard.StepFactor, lowered, 1e-9, "two failing evaluations in a row lower one step");
            Assert.AreEqual(1, alarms.Count);
            for (int i = 0; i < 60; i++)
                t.Step(Verdicts(LoadVerdictOutcome.Fail));
            Assert.GreaterOrEqual(t.Factor, LiveGuard.MinFactor - 1e-9, "never below the floor");
            Assert.AreEqual(LiveGuard.MinFactor, t.Factor, 1e-9);
            // the attack is over: ten healthy evaluations restore one step each time, NoData counts for nothing
            double before = t.Factor;
            for (int i = 0; i < 9; i++)
                t.Step(Verdicts(LoadVerdictOutcome.Pass));
            Assert.AreEqual(before, t.Factor, 1e-9);
            t.Step(Verdicts(LoadVerdictOutcome.NoData));
            Assert.AreEqual(before, t.Factor, 1e-9, "NoData is not health");
            t.Step(Verdicts(LoadVerdictOutcome.Pass));
            Assert.Greater(t.Factor, before);
            for (int i = 0; i < 400; i++)
                t.Step(Verdicts(LoadVerdictOutcome.Pass));
            Assert.AreEqual(1.0, t.Factor, 1e-9, "back at the validated limits, and never above them");
            Assert.IsTrue(alarms.Count >= 3);
        }

        [Test]
        public void Verify_LiveGuardTracker_ABreachInterruptsRecovery_AndAThrowingAlarmDoesNotBreakIt()
        {
            var t = new LiveGuardTracker { Alarm = s => throw new InvalidOperationException("alarm sink down") };
            t.Step(Verdicts(LoadVerdictOutcome.Fail));
            t.Step(Verdicts(LoadVerdictOutcome.Fail));
            Assert.Less(t.Factor, 1.0);
            for (int i = 0; i < 9; i++)
                t.Step(Verdicts(LoadVerdictOutcome.Pass));
            t.Step(Verdicts(LoadVerdictOutcome.Fail)); // the ninth healthy reading is not followed by a tenth
            double f = t.Factor;
            for (int i = 0; i < 9; i++)
                t.Step(Verdicts(LoadVerdictOutcome.Pass));
            Assert.AreEqual(f, t.Factor, 1e-9, "the healthy count starts again after a breach");
        }

        // ================================================================== F10: the local database deletes only its own files
        [Test]
        public void Verify_LocalFileDatabase_Open_LeavesForeignFilesAlone_AndRemovesItsOwnLeftovers()
        {
            string folder = Path.Combine(Path.GetTempPath(), "fv2-lfd-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string[] foreign = { "wal-notes.log", "wal-.log", "wal-12x.log", "holiday.tmp", "report.tmp", "wal-5.log.bak" };
                foreach (string f in foreign)
                    File.WriteAllText(Path.Combine(folder, f), "mine");
                File.WriteAllText(Path.Combine(folder, "snapshot.bin.tmp"), "leftover");
                using (ICharacterDatabase db = LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false }))
                {
                    Assert.IsNotNull(db);
                }
                foreach (string f in foreign)
                    Assert.IsTrue(File.Exists(Path.Combine(folder, f)), "somebody else's file '" + f + "' was deleted by opening a database in its folder");
                Assert.IsFalse(File.Exists(Path.Combine(folder, "snapshot.bin.tmp")), "the database's own half-written snapshot is cleaned up");
            }
            finally
            {
                try { Directory.Delete(folder, true); } catch (Exception) { }
            }
        }

        // ================================================================== F8: the background lane of the account work queue
        [Test]
        public void Verify_WorkQueue_BackgroundLane_NeverRunsOnTheCaller_HasItsOwnBound_AndTakesNoPlaceOfTheOtherLanes()
        {
            using (var q = new AccountWorkQueue(false, 1, 1))
            {
                var started = new ManualResetEventSlim(false);
                var release = new ManualResetEventSlim(false);
                q.RunPriority(() => { started.Set(); release.Wait(10_000); return 0; }, r => { });
                Assert.IsTrue(started.Wait(10_000));
                int caller = Thread.CurrentThread.ManagedThreadId;
                int ranOn = -1;
                int done = 0;
                for (int i = 0; i < AccountWorkQueue.BackgroundCapacity; i++)
                    q.RunBackground(() => { ranOn = Thread.CurrentThread.ManagedThreadId; return 1; }, r => Interlocked.Increment(ref done));
                Assert.Throws<BusyException>(() => q.RunBackground(() => 1, r => { }), "the background lane is bounded");
                Assert.AreEqual(1, q.Pending, "background work takes no place of the other lanes");
                q.Run(() => 2, r => { }); // the bulk lane still has its place
                release.Set();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (Volatile.Read(ref done) < AccountWorkQueue.BackgroundCapacity && sw.ElapsedMilliseconds < 20_000)
                {
                    q.Pump(1000, 0);
                    Thread.Sleep(5);
                }
                Assert.AreEqual(AccountWorkQueue.BackgroundCapacity, Volatile.Read(ref done));
                Assert.AreNotEqual(caller, ranOn, "it ran on a worker thread, never on the caller's");
            }
        }

        [Test]
        public void Verify_WorkQueue_BackgroundLane_InlineMode_RunsAtOnce()
        {
            using (var q = new AccountWorkQueue(true))
            {
                int result = 0;
                q.RunBackground(() => 41, r => result = r + 1);
                Assert.AreEqual(42, result);
                bool failed = false;
                q.RunBackground<int>(() => throw new InvalidOperationException("x"), r => { }, e => failed = true);
                Assert.IsTrue(failed);
            }
        }

#if NET7_0_OR_GREATER
        // ================================================================== F5: pg_dump's file name never leaves the backup folder
        [Test]
        public void Verify_PgDumpBackup_DumpFileNameFromTheDatabaseName_NeverLeavesTheBackupFolder_AndQuotesAreSurvived()
        {
            if (!(Environment.OSVersion.Platform == PlatformID.Unix))
                Assert.Ignore("needs a shell script as the fake pg_dump");
            string dir = Path.Combine(Path.GetTempPath(), "fv2-pgdump2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string argsFile = Path.Combine(dir, "args.txt");
                string script = Path.Combine(dir, "fake_pg_dump.sh");
                File.WriteAllText(script, "#!/bin/sh\nfor a in \"$@\"; do printf '%s\\n' \"$a\" >> '" + argsFile + "'; done\nexit 1\n");
                File.SetUnixFileMode(script, (UnixFileMode)0x1C0);
                string backups = Path.Combine(dir, "backups");
                var backup = new PgDumpBackup(backups, script, 20_000);
                string nasty = "../../../etc/cron.d/x\" -f \"/tmp/y \\\" z";
                backup.Backup(new BackupRequest { Dialect = SqlDialectKind.PostgreSql, ConnectionString = "Host=db.internal;Username=game;Password=secret;Database=" + nasty, NowMs = 1_700_000_000_000L });
                string[] args = File.Exists(argsFile) ? File.ReadAllLines(argsFile) : new string[0];
                TestContext.Progress.WriteLine("pg_dump arguments: " + string.Join(" | ", args));
                int f = Array.IndexOf(args, "-f");
                Assert.GreaterOrEqual(f, 0);
                Assert.AreEqual(1, args.Count(a => a == "-f"), "one -f only");
                Assert.AreEqual(Path.GetFullPath(backups), Path.GetDirectoryName(Path.GetFullPath(args[f + 1])), "the dump stays in the backup folder");
                int d = Array.IndexOf(args, "-d");
                Assert.AreEqual(nasty, args[d + 1], "the database name arrives as exactly one argument, byte for byte");
                Assert.IsFalse(args.Any(a => a.Contains("secret")), "the password is never an argument");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }
#endif
    }
}
#endif
