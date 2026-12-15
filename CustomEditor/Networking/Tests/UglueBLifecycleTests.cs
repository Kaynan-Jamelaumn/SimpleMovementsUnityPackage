#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GameNet.Lifecycle;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The service registry (CH43): every owner of a thread, a socket or a timer registers how to stop it, and everything is stopped on quit, on leaving play mode and before an assembly reload: last registered first,
    /// once, from any thread, with a log of what did not stop.
    /// </summary>
    public class ServiceRegistryTests
    {
        private sealed class Spy : IStoppable
        {
            public int Stops;
            public bool Result = true;
            public bool Stop()
            {
                Interlocked.Increment(ref Stops);
                return Result;
            }

            public void Dispose() => Stop();
        }

        [Test]
        public void ServicesAreStoppedInTheReverseOfTheirRegistration()
        {
            var order = new List<string>();
            var r = new ServiceRegistry();
            foreach (string n in new[] { "telemetry", "database", "executor", "gateway" })
            {
                string name = n;
                r.Register(name, () => { lock (order) order.Add(name); return true; });
            }
            StopReport report = r.StopAll();
            CollectionAssert.AreEqual(new[] { "gateway", "executor", "database", "telemetry" }, order);
            CollectionAssert.AreEqual(order, report.Results.Select(x => x.Name).ToList());
            Assert.IsTrue(report.AllStopped);
            Assert.AreEqual(0, r.Count);
        }

        [Test]
        public void InlineServicesRunOnTheCallingThread_BoundedOnesDoNot()
        {
            int caller = Thread.CurrentThread.ManagedThreadId;
            int inlineThread = -1, boundedThread = -1;
            var r = new ServiceRegistry();
            r.Register("bounded", () => { boundedThread = Thread.CurrentThread.ManagedThreadId; return true; }, bounded: true);
            r.Register("inline", () => { inlineThread = Thread.CurrentThread.ManagedThreadId; return true; }, bounded: false);
            r.StopAll();
            Assert.AreEqual(caller, inlineThread, "a service that touches the main thread runs on the caller");
            Assert.AreNotEqual(caller, boundedThread);
        }

        [Test]
        public void StopAllIsIdempotent_AndALaterRegistrationIsStoppedByTheNextCall()
        {
            var a = new Spy();
            var r = new ServiceRegistry();
            r.Register("a", a);
            Assert.IsTrue(r.StopAll().AllStopped);
            Assert.AreEqual(1, a.Stops);
            StopReport second = r.StopAll();
            Assert.AreEqual(0, second.Results.Count);
            Assert.AreEqual(1, a.Stops, "a service is stopped once");
            var b = new Spy();
            r.Register("b", b); // the next play session
            r.StopAll();
            Assert.AreEqual(1, b.Stops);
            Assert.AreEqual(1, a.Stops);
        }

        [Test]
        public void AServiceThatReturnsFalse_ThrowsOrHangs_IsReportedAndTheOthersAreStillStopped()
        {
            var logged = new List<string>();
            var good = new Spy();
            using (var hang = new ManualResetEventSlim(false))
            {
                var r = new ServiceRegistry(logged.Add);
                r.Register("good-first", good);
                r.Register("hangs", () => { hang.Wait(); return true; });
                r.Register("throws", () => throw new InvalidOperationException("boom"));
                r.Register("false", () => false);
                var watch = Stopwatch.StartNew();
                StopReport report = r.StopAll(timeoutMs: 300);
                long took = watch.ElapsedMilliseconds;
                Assert.Less(took, 5000, "a hung service does not hang the shutdown");
                Dictionary<string, StopOutcome> by = report.Results.ToDictionary(x => x.Name, x => x.Outcome);
                Assert.AreEqual(StopOutcome.StillRunning, by["false"]);
                Assert.AreEqual(StopOutcome.Threw, by["throws"]);
                Assert.AreEqual(StopOutcome.TimedOut, by["hangs"]);
                Assert.AreEqual(StopOutcome.Stopped, by["good-first"]);
                Assert.AreEqual(1, good.Stops, "the ones registered before the failures were still stopped");
                Assert.IsFalse(report.AllStopped);
                StringAssert.Contains("boom", report.Results.First(x => x.Name == "throws").Error);
                Assert.AreEqual(1, logged.Count);
                StringAssert.Contains("DID NOT STOP", logged[0]);
                StringAssert.Contains("hangs", logged[0]);
                StringAssert.Contains("throws", logged[0]);
                hang.Set(); // let the abandoned helper thread finish
            }
        }

        [Test]
        public void AnInlineServiceThatThrowsIsReportedToo()
        {
            var r = new ServiceRegistry();
            r.Register("inline-throws", () => throw new Exception("x"), bounded: false);
            r.Register("inline-false", () => false, bounded: false);
            StopReport report = r.StopAll();
            Assert.AreEqual(StopOutcome.StillRunning, report.Results[0].Outcome);
            Assert.AreEqual(StopOutcome.Threw, report.Results[1].Outcome);
        }

        [Test]
        public void UnregisteringRemovesTheService_AndDoingItTwiceIsHarmless()
        {
            var a = new Spy();
            var r = new ServiceRegistry();
            IDisposable h = r.Register("a", a);
            Assert.IsTrue(r.Contains("a"));
            h.Dispose();
            h.Dispose();
            Assert.IsFalse(r.Contains("a"));
            r.StopAll();
            Assert.AreEqual(0, a.Stops, "an owner that stopped itself is not stopped again");
        }

        [Test]
        public void AStopThatRegistersSomethingElse_HasItStoppedInAFurtherRound()
        {
            var late = new Spy();
            var r = new ServiceRegistry();
            r.Register("starter", () => { r.Register("late", late); return true; });
            StopReport report = r.StopAll();
            Assert.AreEqual(1, late.Stops);
            Assert.AreEqual(2, report.Results.Count);
        }

        [Test]
        public void AStopThatAsksToStopEverythingDoesNotDeadlock()
        {
            StopReport inner = null;
            var r = new ServiceRegistry();
            r.Register("reentrant", () => { inner = r.StopAll(); return true; }, bounded: false);
            r.StopAll();
            Assert.IsNotNull(inner);
            Assert.IsTrue(inner.AlreadyRunning);
            Assert.AreEqual(0, inner.Results.Count);
        }

        [Test]
        public void ManyThreadsRegisteringAndStopping_NeverStopAServiceTwice_NorLoseOne()
        {
            const int threads = 8, each = 150;
            var r = new ServiceRegistry();
            var stops = new int[threads * each];
            var accepted = new bool[threads * each];
            var start = new ManualResetEventSlim(false);
            var workers = new List<Thread>();
            for (int t = 0; t < threads; t++)
            {
                int tt = t;
                var th = new Thread(() =>
                {
                    start.Wait();
                    for (int i = 0; i < each; i++)
                    {
                        int id = tt * each + i;
                        // (a registry that is full refuses: the owner then stops itself; here that means "never stopped by the registry")
                        accepted[id] = r.Register("s" + id, () => { Interlocked.Increment(ref stops[id]); return true; }, bounded: false) != null;
                        if (i % 10 == 0)
                            r.StopAll();
                    }
                });
                workers.Add(th);
                th.Start();
            }
            start.Set();
            foreach (Thread th in workers)
                th.Join();
            r.StopAll();
            int registered = 0;
            for (int i = 0; i < stops.Length; i++)
            {
                Assert.AreEqual(accepted[i] ? 1 : 0, stops[i], "service " + i + (accepted[i] ? " was registered and is stopped exactly once" : " was refused and never stopped by the registry"));
                if (accepted[i])
                    registered++;
            }
            Assert.Greater(registered, 0);
            Assert.AreEqual(0, r.Count);
        }

        [Test]
        public void TheRegistryIsBounded_AndNamesAreCleaned()
        {
            var r = new ServiceRegistry();
            for (int i = 0; i < ServiceRegistry.MaxServices; i++)
                Assert.IsNotNull(r.Register("s", () => true));
            Assert.IsNull(r.Register("one too many", () => true), "a registry something keeps adding to is full, not unbounded");
            r.StopAll();
            r.Register("evil\nname\u0000" + new string('x', 500), () => true);
            string n = r.Names()[0];
            Assert.LessOrEqual(n.Length, 64);
            Assert.IsFalse(n.Contains("\n"));
            Assert.AreEqual("(unnamed)", ((Func<string>)(() => { var q = new ServiceRegistry(); q.Register(null, () => true); return q.Names()[0]; }))());
        }

        [Test]
        public void AnEmptyReportIsCleanAndSaysSo()
        {
            StopReport report = new ServiceRegistry().StopAll();
            Assert.IsTrue(report.AllStopped);
            StringAssert.Contains("none were running", report.Summary());
        }

        [Test]
        public void ALoggerThatThrowsDoesNotBreakTheShutdown()
        {
            var s = new Spy();
            var r = new ServiceRegistry(_ => throw new Exception("log is broken"));
            r.Register("s", s);
            Assert.DoesNotThrow(() => r.StopAll());
            Assert.AreEqual(1, s.Stops);
        }

        [Test]
        public void ARealWorker_ThreadsAreGoneAfterStopAll()
        {
            // an owner with a real thread, the way the sampler and the executor pool are
            var stop = new ManualResetEventSlim(false);
            var thread = new Thread(() => stop.Wait()) { IsBackground = true, Name = "uglueB-worker" };
            thread.Start();
            var r = new ServiceRegistry();
            r.Register("worker", () => { stop.Set(); return thread.Join(2000); });
            Assert.IsTrue(r.StopAll().AllStopped);
            Assert.IsFalse(thread.IsAlive);
        }
    }
}
#endif
