#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Which executor a process uses, how often the main thread pumps, what the operator's status line says, and the session layer's gauges.</summary>
    public class PersistenceOperationsTests
    {
        // ------------------------------------------------------------------ the executor choice
        [Test]
        public void ADedicatedOrHeadlessServerUsesThePool_TheEditorAndAHostStayInline()
        {
            Assert.AreEqual(ExecutorKind.Pooled, ExecutorPlan.Choose(false, false, true, null, 8).Kind, "a dedicated server");
            Assert.AreEqual(ExecutorKind.Pooled, ExecutorPlan.Choose(false, true, false, null, 8).Kind, "a headless process");
            Assert.AreEqual(ExecutorKind.Inline, ExecutorPlan.Choose(true, false, true, null, 8).Kind, "the Editor, even as a dedicated server");
            Assert.AreEqual(ExecutorKind.Inline, ExecutorPlan.Choose(true, true, true, null, 8).Kind, "the Editor in batch mode");
            Assert.AreEqual(ExecutorKind.Inline, ExecutorPlan.Choose(false, false, false, null, 8).Kind, "a host with a window");
            Assert.AreEqual(ExecutorKind.Inline, ExecutorPlan.Choose(false, false, false, null, 1).Kind, "single player / nothing");
            StringAssert.Contains("dedicated", ExecutorPlan.Choose(false, false, true, null, 8).Reason);
        }

        [TestCase("inline", ExecutorKind.Inline)]
        [TestCase("INLINE", ExecutorKind.Inline)]
        [TestCase(" pooled ", ExecutorKind.Pooled)]
        [TestCase("Pool", ExecutorKind.Pooled)]
        public void TheOperatorCanForceEither(string text, ExecutorKind expected)
        {
            Assert.AreEqual(expected, ExecutorPlan.Choose(true, false, false, text, 8).Kind, "even in the Editor");
            Assert.AreEqual(expected, ExecutorPlan.Choose(false, true, true, text, 8).Kind, "even on a dedicated server");
        }

        [Test]
        public void AnUnknownOverrideIsIgnored_AndSaidSo()
        {
            ExecutorChoice c = ExecutorPlan.Choose(false, false, true, "turbo", 8);
            Assert.AreEqual(ExecutorKind.Pooled, c.Kind);
            StringAssert.Contains("ignored", c.Reason);
        }

        [TestCase(1, 2, 2)]
        [TestCase(2, 2, 2)]
        [TestCase(4, 2, 2)]
        [TestCase(8, 4, 4)]
        [TestCase(64, 4, 6)]
        [TestCase(100000, 4, 6)]
        [TestCase(0, 2, 2)]
        [TestCase(-5, 2, 2)]
        public void ThreadCountsAreBounded(int cpus, int cells, int blocking)
        {
            ExecutorChoice c = ExecutorPlan.Choose(false, false, true, null, cpus);
            Assert.AreEqual(cells, c.CellThreads);
            Assert.AreEqual(blocking, c.BlockingThreads);
        }

        [Test]
        public void TheOverrideIsReadFromTheCommandLineThenTheEnvironment()
        {
            Func<string, string> env = name => name == ExecutorPlan.EnvironmentName ? "pooled" : null;
            Assert.AreEqual("inline", ExecutorPlan.OverrideFrom(new[] { "game.exe", "-sessionexecutor", "inline" }, env), "the command line wins");
            Assert.AreEqual("inline", ExecutorPlan.OverrideFrom(new[] { "-SessionExecutor=inline" }, env));
            Assert.AreEqual("pooled", ExecutorPlan.OverrideFrom(new[] { "game.exe" }, env));
            Assert.IsNull(ExecutorPlan.OverrideFrom(new[] { "game.exe" }, name => null));
            Assert.IsNull(ExecutorPlan.OverrideFrom(null, null));
            Assert.AreEqual("", ExecutorPlan.OverrideFrom(new[] { "-sessionexecutor" }, null), "a missing value is an unknown value, which is ignored");
            Assert.AreEqual(ExecutorKind.Pooled, ExecutorPlan.Choose(false, false, true, "", 8).Kind);
        }

        // ------------------------------------------------------------------ the pump
        [Test]
        public void EventsAreRaisedEveryFrame_TheFullPumpFourTimesASecond()
        {
            var plan = new PumpPlan();
            int full = 0, house = 0, frames = 0;
            for (long t = 1000; t < 6000; t += 16)
            {
                PumpStep s = plan.Next(t);
                frames++;
                Assert.IsTrue(s.RaiseEvents, "every frame");
                if (s.FullPump) full++;
                if (s.Housekeeping) house++;
            }
            Assert.Greater(frames, 300);
            Assert.That(full, Is.InRange(19, 21), "about 4 a second for 5 seconds");
            Assert.That(house, Is.InRange(5, 6));
        }

        [Test]
        public void TheFirstFrameDoesEverything_AndAClockThatGoesBackDoesNotStallThePump()
        {
            var plan = new PumpPlan();
            PumpStep first = plan.Next(5000);
            Assert.IsTrue(first.FullPump && first.Housekeeping);
            Assert.IsFalse(plan.Next(5016).FullPump);
            PumpStep back = plan.Next(10); // a monotonic clock must not do this; the plan recovers anyway
            Assert.IsTrue(back.FullPump);
        }

        // ------------------------------------------------------------------ the operator's line
        [Test]
        public void TheStatusLineCarriesWhatAnOperatorNeeds()
        {
            var g = new SessionGauges { Active = 40, Closing = 2, Lost = 1, InEscrow = 3, UnansweredWrites = 4, CellJobs = 5, PoolQueue = 6, PoolBlockingQueue = 1, EventsQueued = 7, UnsettledGroups = 1, Pooled = true };
            var s = new PersistenceStats { Saves = 1000, TotalSaveMs = 5000, MaxSaveMs = 42.5, BytesWritten = 5 * 1024 * 1024, AtomicSaves = 9, ValueMoves = 20, ValueMovesUnknown = 2, SaveFailures = 3, Fenced = 1, Alarms = 1 };
            string line = OperatorStatus.Format(g, s, ExecutorKind.Pooled, "PostgreSQL", databaseFailures: 4);
            StringAssert.StartsWith("[Persistence] 43 session(s)", line);
            StringAssert.Contains("40 active", line);
            StringAssert.Contains("2 closing", line);
            StringAssert.Contains("LOST!", line);
            StringAssert.Contains("pooled PostgreSQL", line);
            StringAssert.Contains("4 write(s), queue 12, events 7", line);
            StringAssert.Contains("escrow 3!", line);
            StringAssert.Contains("unsettled trades 1!", line);
            StringAssert.Contains("1000 saves (avg 5.0 ms, max 42.5 ms, 5120 KB)", line);
            StringAssert.Contains("20 value moves (2 unknown)", line);
            StringAssert.Contains("failures 7", line);
            StringAssert.Contains("fenced 1", line);
            Assert.IsFalse(line.Contains("\n"));
        }

        [Test]
        public void ACalmServerHasAQuietLine_AndTheTextIsCultureIndependent()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = OperatorStatus.Format(new SessionGauges { Active = 2 }, new PersistenceStats { Saves = 3, TotalSaveMs = 4.5, MaxSaveMs = 2.5 }, ExecutorKind.Inline, "");
                StringAssert.Contains("2 session(s) · inline", line);
                StringAssert.Contains("escrow 0 ", line.Replace("escrow 0 ·", "escrow 0 "));
                Assert.IsFalse(line.Contains("!"), line);
                StringAssert.Contains("avg 1.5 ms, max 2.5 ms", line);
                Assert.DoesNotThrow(() => OperatorStatus.Format(default, null, ExecutorKind.Inline, null));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }
    }

    /// <summary>The gauges and the budgeted event raise on a real session manager (the in-memory database, a manual executor so that nothing runs until the test says so).</summary>
    public class SessionGaugeTests
    {
        private ManualClock clock;
        private ICharacterDatabase db;
        private AccountRecord account;

        [SetUp]
        public void SetUp()
        {
            clock = new ManualClock();
            db = LocalFileDatabase.OpenInMemory();
            account = db.CreateAccount("gauges", "hash", clock.NowMs).Value;
        }

        [TearDown]
        public void TearDown() => db.Dispose();

        private string NewChar(string name) =>
            db.CreateCharacter(account.Id, name, new Dictionary<string, string> { { "inv", "10" }, { "card", name } }, 0, clock.NowMs).Value.Id;

        [Test]
        public void TheGaugesCountSessionsByState_AndEscrow()
        {
            var sm = new SessionManager(db, "srv", clock, new PersistenceOptions());
            LiveCharacter a = sm.Open(account.Id, NewChar("Aria"), RealmIds.City).Session;
            LiveCharacter b = sm.Open(account.Id, NewChar("Bryn"), RealmIds.City).Session;
            SessionGauges g = sm.Gauges();
            Assert.AreEqual(2, g.Active);
            Assert.AreEqual(2, g.Total);
            Assert.AreEqual(0, g.InEscrow);
            Assert.IsFalse(g.Pooled);
            sm.Close(b, null);
            g = sm.Gauges();
            Assert.AreEqual(1, g.Active);
            Assert.AreEqual(0, g.Closing + g.Lost, "closed sessions are forgotten");
            Assert.IsNotNull(a);
        }

        [Test]
        public void AValueMoveInEscrowShowsInTheGauge_UntilItIsSettled()
        {
            string id = NewChar("Cora");
            var flaky = new FlakyDatabase(db);
            var sm = new SessionManager(flaky, "srv", clock, new PersistenceOptions());
            LiveCharacter s = sm.Open(account.Id, id, RealmIds.City).Session;
            flaky.Decide = op => op == "SaveMany" ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.None; // the commit was stored but its answer is lost: the move is UNKNOWN and stays in escrow
            ValueMoveResult r = ValueMove.Run(sm, new[] { new SessionManager.Part { Session = s, Sections = new Dictionary<string, string> { { "inv", "7" } } } }, 3, () => { }, () => { });
            flaky.Decide = null;
            Assert.AreEqual(ValueMoveStatus.Unknown, r.Status);
            Assert.AreEqual(1, sm.Gauges().InEscrow);
            for (int i = 0; i < 50 && sm.Gauges().InEscrow > 0; i++)
            {
                clock.Advance(3000);
                sm.Pump();
            }
            Assert.AreEqual(0, sm.Gauges().InEscrow, "the pump settled the move");
        }

        [Test]
        public void ThePoolShowsItsQueue()
        {
            var manual = new ManualSessionExecutor();
            var sm = new SessionManager(db, "srv", clock, new PersistenceOptions(), null, manual);
            Assert.IsTrue(sm.Gauges().Pooled);
            Assert.AreEqual(0, sm.Gauges().PoolQueue, "a manual executor is not a pool: no queue is shown");
            using (var pool = new PooledSessionExecutor(2, 2))
            {
                var sm2 = new SessionManager(db, "srv2", clock, new PersistenceOptions(), null, pool);
                Assert.AreEqual(0, sm2.Gauges().PoolQueue);
                Assert.AreEqual(0, sm2.Gauges().PoolBlockingQueue);
                Assert.AreEqual(0, pool.BlockingPending);
            }
        }

        [Test]
        public void EventsAreRaisedWithinABudget_AndAtLeastOneIsAlwaysRaised()
        {
            var sm = new SessionManager(db, "srv", clock, new PersistenceOptions());
            int raised = 0;
            for (int i = 0; i < 50; i++)
                sm.PostEvent(() => raised++);
            Assert.AreEqual(50, sm.PendingEvents);
            int left = sm.RaiseEvents(0); // a zero budget still raises one event
            Assert.AreEqual(49, left);
            Assert.AreEqual(1, raised);
            left = sm.RaiseEvents(1000);
            Assert.AreEqual(0, left);
            Assert.AreEqual(50, raised);
            Assert.AreEqual(0, sm.RaiseEvents(5));
        }

        [Test]
        public void ASlowHandlerStopsTheBudgetedRaise_TheRestWaitsForTheNextFrame()
        {
            var sm = new SessionManager(db, "srv", clock, new PersistenceOptions());
            int raised = 0;
            for (int i = 0; i < 20; i++)
                sm.PostEvent(() => { raised++; Thread.Sleep(15); });
            int left = sm.RaiseEvents(10);
            Assert.Greater(left, 0, "the budget ended the frame's work");
            Assert.Less(raised, 20);
            while (sm.RaiseEvents(10) > 0) { }
            Assert.AreEqual(20, raised, "every event is raised exactly once");
        }

        [Test]
        public void ARaiseFromInsideAnEventDoesNothing_NoRecursion()
        {
            var sm = new SessionManager(db, "srv", clock, new PersistenceOptions());
            int depth = 0, max = 0;
            for (int i = 0; i < 5; i++)
                sm.PostEvent(() => { depth++; max = Math.Max(max, depth); sm.RaiseEvents(5); depth--; });
            sm.RaiseEvents(1000);
            Assert.AreEqual(1, max);
        }
    }
}
#endif
