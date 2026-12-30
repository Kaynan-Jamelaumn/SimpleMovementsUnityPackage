#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The dungeon node's run table: idempotent prepare, capacity, expiry on the injected monotonic clock, admission only for listed pseudonyms, close, snapshot, and the PrepareRun handler.</summary>
    public class ClusterGlueRunBookTests
    {
        private static DictionaryRunPresetCatalog Catalog() => new DictionaryRunPresetCatalog()
            .Add(new RunPreset { Key = "crypt-1", ProfileName = "Crypt", ManagerId = "m1", Label = "Crypt", Size = 3, FloorCount = 2, Depth = 1, MaxPlayers = 4, Difficulty = 1f })
            .Add(new RunPreset { Key = "cave-solo", ProfileName = "Cave", Size = 1, FloorCount = 1, MaxPlayers = 1, Difficulty = 0.5f });

        private static RunSpec Spec(string id = "run:a", string mode = "crypt-1", int max = 2, uint ttl = 30_000, params string[] members) =>
            new RunSpec(id, mode, members.Length == 0 ? new[] { "ps-1", "ps-2" } : members, max, ttl);

        private static (RunBook Book, GlueClock Clock) Make(int maxRuns = 2)
        {
            var clock = new GlueClock();
            return (new RunBook(maxRuns, clock.Source, Catalog()), clock);
        }

        // ================================================================== prepare
        [Test]
        public void Prepare_IsIdempotentPerRunId_AndDoesNotExtendTheExpiry()
        {
            (RunBook book, GlueClock clock) = Make();
            RunPrepare first = book.Prepare(Spec());
            Assert.IsTrue(first.Ok);
            Assert.IsFalse(first.AlreadyPrepared);
            clock.Advance(20_000);
            RunPrepare again = book.Prepare(Spec(members: new[] { "ps-2", "ps-1" })); // the same run, members in another order
            Assert.IsTrue(again.Ok);
            Assert.IsTrue(again.AlreadyPrepared);
            Assert.AreEqual(1, book.Count, "one run, not two");
            clock.Advance(10_000);
            Assert.AreEqual(1, book.Sweep(), "the second message did not give the run a new life: it expires 30 s after the FIRST");
            Assert.AreEqual(0, book.Count);
        }

        [Test]
        public void Prepare_RefusesTheSameRunIdWithAnotherDescription_AndAClosedRunId()
        {
            (RunBook book, _) = Make();
            Assert.IsTrue(book.Prepare(Spec()).Ok);
            RunPrepare other = book.Prepare(Spec(mode: "cave-solo", max: 1, members: new[] { "ps-1" }));
            Assert.IsFalse(other.Ok);
            Assert.AreEqual(RunPrepareRefusal.Conflict, other.Refusal);
            Assert.IsFalse(book.Prepare(Spec(max: 3)).Ok, "another capacity is another description");
            Assert.IsFalse(book.Prepare(Spec(members: new[] { "ps-1", "ps-3" })).Ok);
            Assert.IsTrue(book.Close("run:a", RunCloseReason.Completed));
            RunPrepare closed = book.Prepare(Spec());
            Assert.IsFalse(closed.Ok);
            Assert.AreEqual(RunPrepareRefusal.Closed, closed.Refusal, "a run id is never used twice");
        }

        [Test]
        public void Prepare_UnknownPreset_IsRefused_AndABrokenCatalogIsAnUnknownPreset()
        {
            (RunBook book, _) = Make();
            RunPrepare p = book.Prepare(Spec(mode: "no-such-preset"));
            Assert.IsFalse(p.Ok);
            Assert.AreEqual(RunPrepareRefusal.UnknownPreset, p.Refusal);
            Assert.AreEqual(0, book.Count);
            var throwing = new RunBook(1, () => 0, new ThrowingCatalog());
            Assert.AreEqual(RunPrepareRefusal.UnknownPreset, throwing.Prepare(Spec()).Refusal);
        }

        private sealed class ThrowingCatalog : IRunPresetCatalog
        {
            public bool TryGet(string key, out RunPreset preset) => throw new InvalidOperationException();
        }

        [Test]
        public void Prepare_RefusesMoreThanThePresetHolds()
        {
            (RunBook book, _) = Make();
            RunPrepare p = book.Prepare(Spec(mode: "cave-solo", max: 2, members: new[] { "ps-1", "ps-2" }));
            Assert.IsFalse(p.Ok);
            Assert.AreEqual(RunPrepareRefusal.Invalid, p.Refusal);
        }

        [Test]
        public void Capacity_IsMaxRuns_AndCloseFreesIt()
        {
            (RunBook book, _) = Make(maxRuns: 2);
            Assert.IsTrue(book.Prepare(Spec("run:a")).Ok);
            Assert.IsTrue(book.Prepare(Spec("run:b")).Ok);
            RunPrepare third = book.Prepare(Spec("run:c"));
            Assert.IsFalse(third.Ok);
            Assert.AreEqual(RunPrepareRefusal.NoCapacity, third.Refusal);
            Assert.IsTrue(book.Prepare(Spec("run:a")).AlreadyPrepared, "a repeat needs no capacity");
            Assert.IsTrue(book.Close("run:a", RunCloseReason.Completed));
            Assert.IsFalse(book.Close("run:a", RunCloseReason.Completed), "idempotent");
            Assert.IsTrue(book.Prepare(Spec("run:c")).Ok, "closing freed the slot");
            Assert.Throws<ArgumentOutOfRangeException>(() => new RunBook(0, () => 0, Catalog()));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RunBook(ClusterLimits.MaxReportRuns + 1, () => 0, Catalog()));
            Assert.Throws<ArgumentNullException>(() => new RunBook(1, null, Catalog()));
            Assert.Throws<ArgumentNullException>(() => new RunBook(1, () => 0, null));
        }

        // ================================================================== expiry
        [Test]
        public void ARunNobodyEntered_ExpiresAfterTheHubsDuration_OnTheMonotonicClock()
        {
            (RunBook book, GlueClock clock) = Make();
            book.Prepare(Spec("run:a", ttl: 10_000));
            book.Prepare(Spec("run:b", ttl: 20_000));
            clock.Advance(9_999);
            Assert.AreEqual(0, book.Sweep());
            Assert.IsTrue(book.Has("run:a"));
            clock.Advance(1);
            var closed = new List<string>();
            Assert.AreEqual(1, book.Sweep(closed));
            CollectionAssert.AreEqual(new[] { "run:a" }, closed);
            Assert.IsFalse(book.Has("run:a"));
            Assert.IsTrue(book.Has("run:b"));
            clock.Advance(10_000);
            Assert.IsFalse(book.Has("run:b"), "an unopened run past its expiry is closed by any read too");
            Assert.AreEqual(0, book.Count);
        }

        [Test]
        public void TheFirstAdmit_EndsTheExpiry_TheRunIsActive()
        {
            (RunBook book, GlueClock clock) = Make();
            book.Prepare(Spec(ttl: 10_000));
            Assert.AreEqual(RunState.Open, book.Snapshot().Single().State);
            Assert.IsTrue(book.Admit("run:a", "ps-1", out string why), why);
            Assert.AreEqual(RunState.Active, book.Snapshot().Single().State);
            clock.Advance(3_600_000);
            Assert.AreEqual(0, book.Sweep(), "a run that was entered is ended by its dungeon, not by the clock");
            Assert.IsTrue(book.Has("run:a"));
            Assert.IsTrue(book.Admit("run:a", "ps-2", out why), "a member may still arrive");
        }

        [Test]
        public void AnAdmitAfterTheExpiry_IsRefused_EvenBeforeTheSweepRan()
        {
            (RunBook book, GlueClock clock) = Make();
            book.Prepare(Spec(ttl: 5_000));
            clock.Advance(5_000);
            Assert.IsFalse(book.Admit("run:a", "ps-1", out string why));
            StringAssert.DoesNotContain("ps-1", why);
            Assert.AreEqual(0, book.Count);
        }

        [Test]
        public void TheWallClock_IsNeverConsulted()
        {
            long mono = 5_000;
            var book = new RunBook(1, () => mono, Catalog());
            book.Prepare(Spec(ttl: 1_000));
            var wallJump = DateTime.UtcNow.AddYears(5); // (irrelevant by design: nothing reads it)
            mono += 999;
            Assert.IsTrue(book.Has("run:a"));
            mono += 1;
            Assert.IsFalse(book.Has("run:a"));
        }

        // ================================================================== admit
        [Test]
        public void Admit_OnlyForListedMembers_WithRoom_AndIdempotent()
        {
            (RunBook book, _) = Make();
            book.Prepare(Spec(max: 2));
            Assert.IsTrue(book.Admit("run:a", "ps-1", out string why));
            Assert.IsTrue(book.Admit("run:a", "ps-1", out why), "the same pseudonym again changes nothing");
            Assert.AreEqual(1, book.Snapshot().Single().Players);
            Assert.IsFalse(book.Admit("run:a", "ps-STRANGER", out why));
            Assert.IsFalse(book.Admit("run:a", "", out why));
            Assert.IsFalse(book.Admit("run:a", null, out why));
            Assert.IsFalse(book.Admit("run:none", "ps-1", out why));
            Assert.IsFalse(book.Admit(null, "ps-1", out why));
            Assert.IsTrue(book.Admit("run:a", "ps-2", out why));
            Assert.AreEqual(2, book.Snapshot().Single().Players);
        }

        [Test]
        public void Leave_CountsThePlayersInside_AndAMemberMayComeBack()
        {
            (RunBook book, _) = Make();
            book.Prepare(new RunSpec("run:a", "crypt-1", new[] { "ps-1", "ps-2", "ps-3" }, 3, 30_000));
            Assert.IsTrue(book.Admit("run:a", "ps-1", out _));
            Assert.IsTrue(book.Admit("run:a", "ps-2", out _));
            Assert.IsTrue(book.Admit("run:a", "ps-3", out _));
            Assert.IsFalse(book.Admit("run:a", "ps-4", out _), "capacity is never below the member list, so only the list can fill a run");
            Assert.AreEqual(2, book.Leave("run:a", "ps-1"));
            Assert.AreEqual(2, book.Snapshot().Single().Players);
            Assert.IsTrue(book.Admit("run:a", "ps-1", out _), "a member that left may come back");
            Assert.AreEqual(-1, book.Leave("run:zzz", "ps-1"));
            Assert.AreEqual(3, book.Leave("run:a", "nobody"));
            Assert.AreEqual(3, book.Leave("run:a", null));
        }

        [Test]
        public void CanAdmit_ChangesNothing()
        {
            (RunBook book, _) = Make();
            book.Prepare(Spec());
            Assert.IsTrue(book.CanAdmit("run:a", "ps-1", out _));
            Assert.AreEqual(RunState.Open, book.Snapshot().Single().State);
            Assert.AreEqual(0, book.Snapshot().Single().Players);
        }

        // ================================================================== the fallback lookup
        [Test]
        public void FindByMember_IsAFallback_ThatNeedsExactlyOneRun()
        {
            (RunBook book, _) = Make(4);
            book.Prepare(Spec("run:a", members: new[] { "ps-1", "ps-2" }));
            book.Prepare(Spec("run:b", members: new[] { "ps-3", "ps-4" }));
            Assert.IsTrue(book.FindByMember("ps-3", out string run));
            Assert.AreEqual("run:b", run);
            Assert.IsFalse(book.FindByMember("ps-9", out run));
            Assert.AreEqual("", run);
            Assert.IsFalse(book.FindByMember(null, out run));
            book.Prepare(Spec("run:c", members: new[] { "ps-3", "ps-5" })); // a hub that broke "one run per account"
            Assert.IsFalse(book.FindByMember("ps-3", out run), "ambiguous: no guess");
            Assert.IsTrue(book.FindByMember("ps-5", out run));
        }

        // ================================================================== snapshot
        [Test]
        public void Snapshot_IsSorted_Bounded_AndMatchesTheTable()
        {
            (RunBook book, _) = Make(4);
            foreach (string id in new[] { "run:c", "run:a", "run:b" })
                Assert.IsTrue(book.Prepare(Spec(id)).Ok);
            book.Admit("run:b", "ps-1", out _);
            IReadOnlyList<RunSummary> snap = book.Snapshot();
            CollectionAssert.AreEqual(new[] { "run:a", "run:b", "run:c" }, snap.Select(s => s.RunId));
            Assert.AreEqual(1, snap.Single(s => s.RunId == "run:b").Players);
            Assert.AreEqual(RunState.Active, snap.Single(s => s.RunId == "run:b").State);
            CollectionAssert.AreEquivalent(new[] { "ps-1", "ps-2" }, snap[0].Members);
            book.Close("run:a", RunCloseReason.Empty);
            Assert.AreEqual(2, book.Snapshot().Count);
            // a report fits the wire: every summary can be made into the link's own record
            foreach (RunSummary s in book.Snapshot())
                Assert.DoesNotThrow(() => new LinkRunInfo(s.RunId, s.State, s.Members));
        }

        [Test]
        public void TheBook_NeverExceedsTheReportLimit_WhateverTheCapacity()
        {
            var clock = new GlueClock();
            var book = new RunBook(ClusterLimits.MaxReportRuns, clock.Source, Catalog());
            for (int i = 0; i < ClusterLimits.MaxReportRuns; i++)
                Assert.IsTrue(book.Prepare(Spec("run:" + i.ToString("D4"))).Ok);
            Assert.IsFalse(book.Prepare(Spec("run:overflow")).Ok);
            Assert.AreEqual(ClusterLimits.MaxReportRuns, book.Snapshot().Count);
        }

        [Test]
        public void ClosedMemory_IsBounded()
        {
            var clock = new GlueClock();
            var book = new RunBook(1, clock.Source, Catalog());
            for (int i = 0; i < RunBook.ClosedMemory + 50; i++)
            {
                Assert.IsTrue(book.Prepare(Spec("run:" + i)).Ok);
                book.Close("run:" + i, RunCloseReason.Completed);
            }
            Assert.IsFalse(book.Prepare(Spec("run:" + (RunBook.ClosedMemory + 49))).Ok, "recent closed ids are remembered");
            Assert.IsTrue(book.Prepare(Spec("run:0")).Ok, "the oldest were forgotten: the memory does not grow without bound");
        }

        // ================================================================== RunSpec and presets
        [Test]
        public void RunSpec_Validate_AppliesTheWireCaps()
        {
            Assert.IsTrue(Spec().Validate(out _));
            Assert.IsTrue(Spec(id: new string('a', 56)).Validate(out _));
            Assert.IsFalse(Spec(id: new string('a', 57)).Validate(out _));
            Assert.IsFalse(Spec(id: "").Validate(out _));
            Assert.IsFalse(Spec(id: "run a").Validate(out _));
            Assert.IsFalse(Spec(mode: new string('m', 65)).Validate(out _));
            Assert.IsFalse(Spec(mode: "").Validate(out _));
            Assert.IsFalse(Spec(mode: "bad mode").Validate(out _));
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", new string[0], 1, 1000).Validate(out _));
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", Enumerable.Range(0, 17).Select(i => "p" + i).ToArray(), 17, 1000).Validate(out _));
            Assert.IsTrue(new RunSpec("run:a", "crypt-1", Enumerable.Range(0, 16).Select(i => "p" + i).ToArray(), 16, 1000).Validate(out _));
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", new[] { "p1", "p1" }, 2, 1000).Validate(out _));
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", new[] { "p 1" }, 1, 1000).Validate(out _));
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", new[] { new string('p', 65) }, 1, 1000).Validate(out _));
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", new string[] { null }, 1, 1000).Validate(out _));
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", null, 1, 1000).Validate(out _));
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", new[] { "p1", "p2" }, 1, 1000).Validate(out _), "capacity below the members");
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", new[] { "p1" }, 65, 1000).Validate(out _));
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", new[] { "p1" }, 1, 0).Validate(out _));
            Assert.IsFalse(new RunSpec("run:a", "crypt-1", new[] { "p1" }, 1, (uint)ClusterLimits.MaxDurationMs + 1).Validate(out _));
            Assert.IsTrue(new RunSpec("run:a", "crypt-1", new[] { "p1" }, 1, (uint)ClusterLimits.MaxDurationMs).Validate(out _));
            Assert.IsTrue(new RunSpec { RunId = "run:a", Mode = "crypt-1", Members = new[] { "p1" }, MaxPlayers = 1, ExpiresInMs = 5 }.Validate(out _));
            Assert.IsFalse(new RunSpec().Validate(out _));
        }

        [Test]
        public void RunSpec_FromLink_AndTheWireAgreeOnWhatIsValid()
        {
            var m = new LinkPrepareRun("run:abc", "crypt-1", new[] { "ps-1", "ps-2" }, 3, 45_000);
            RunSpec s = RunSpec.FromLink(m);
            Assert.IsTrue(s.Validate(out string why), why);
            Assert.AreEqual(3, s.MaxPlayers);
            Assert.AreEqual(45_000u, s.ExpiresInMs);
            Assert.Throws<ArgumentNullException>(() => RunSpec.FromLink(null));
        }

        [Test]
        public void RunSpec_Fuzz_200k_AgreesWithTheWireConstructor_OnWhatTheWireAccepts()
        {
            // The spec is at least as strict as the wire: every spec it accepts, the link message constructor accepts too (the node never builds a run the hub could not have sent),
            // and every random failure is a fixed phrase. 200,000 seeded specs, the seed is printed on failure.
            const int N = 200_000;
            const string idChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_:. !/é\u0000";
            int accepted = 0;
            for (int seed = 1; seed <= N; seed++)
            {
                var rnd = new Random(seed);
                string Id(int max)
                {
                    int len = rnd.Next(0, max + 3);
                    var sb = new StringBuilder();
                    for (int i = 0; i < len; i++)
                        sb.Append(idChars[rnd.Next(rnd.Next(3) == 0 ? idChars.Length : 63)]);
                    return sb.ToString();
                }
                int members = rnd.Next(0, 19);
                var list = new List<string>();
                for (int i = 0; i < members; i++)
                    list.Add(rnd.Next(12) == 0 && list.Count > 0 ? list[0] : (rnd.Next(2) == 0 ? "ps-" + rnd.Next(30) : Id(66)));
                var spec = new RunSpec(rnd.Next(3) == 0 ? "run:" + rnd.Next(100) : Id(58), rnd.Next(3) == 0 ? "crypt-1" : Id(66), list, rnd.Next(-1, 70), (uint)(rnd.Next(5) == 0 ? 0 : rnd.Next(1, 100_000)));
                bool ok;
                string why;
                try { ok = spec.Validate(out why); }
                catch (Exception e) { Assert.Fail("seed " + seed + " threw " + e.GetType().Name); return; }
                if (!ok)
                {
                    Assert.IsNotEmpty(why, "seed " + seed);
                    continue;
                }
                accepted++;
                try
                {
                    new LinkPrepareRun(spec.RunId, spec.Mode, spec.Members, spec.MaxPlayers, spec.ExpiresInMs);
                }
                catch (Exception e)
                {
                    Assert.Fail("seed " + seed + ": the spec was accepted but the wire constructor refuses it (" + e.GetType().Name + "): " + spec.RunId + " / " + spec.Mode);
                }
            }
            TestContext.WriteLine("runspec fuzz: " + N + " specs, " + accepted + " accepted");
            Assert.Greater(accepted, 200, "the fuzzer must produce valid specs too");
        }

        [Test]
        public void RunPreset_Validate_AndTheDictionaryCatalogRefusesDuplicatesAndGarbage()
        {
            Assert.IsTrue(new RunPreset { Key = "k", ProfileName = "P", FloorCount = 1, MaxPlayers = 1 }.Validate(out _));
            Assert.IsFalse(new RunPreset { Key = "bad key", ProfileName = "P", FloorCount = 1, MaxPlayers = 1 }.Validate(out _));
            Assert.IsFalse(new RunPreset { Key = "k", ProfileName = "", FloorCount = 1, MaxPlayers = 1 }.Validate(out _));
            Assert.IsFalse(new RunPreset { Key = "k", ProfileName = "P", FloorCount = 0, MaxPlayers = 1 }.Validate(out _));
            Assert.IsFalse(new RunPreset { Key = "k", ProfileName = "P", FloorCount = 1, MaxPlayers = 0 }.Validate(out _));
            Assert.IsFalse(new RunPreset { Key = "k", ProfileName = "P", FloorCount = 1, MaxPlayers = 65 }.Validate(out _));
            Assert.IsFalse(new RunPreset { Key = "k", ProfileName = "P", FloorCount = 1, MaxPlayers = 1, Difficulty = float.NaN }.Validate(out _));
            Assert.IsFalse(new RunPreset { Key = "k", ProfileName = "P", FloorCount = 1, MaxPlayers = 1, Difficulty = -1f }.Validate(out _));
            DictionaryRunPresetCatalog c = Catalog();
            Assert.AreEqual(2, c.Count);
            Assert.Throws<ArgumentException>(() => c.Add(new RunPreset { Key = "crypt-1", ProfileName = "Again", FloorCount = 1, MaxPlayers = 1 }));
            Assert.Throws<ArgumentException>(() => c.Add(new RunPreset { Key = "", ProfileName = "x", FloorCount = 1, MaxPlayers = 1 }));
            Assert.Throws<ArgumentNullException>(() => c.Add(null));
            Assert.IsFalse(c.TryGet(null, out _));
            Assert.IsTrue(c.TryGet("cave-solo", out RunPreset p));
            Assert.AreEqual("Cave", p.ProfileName);
        }

        // ================================================================== the PrepareRun handler
        private sealed class BuildHost : IRunHost
        {
            public bool Builds = true;
            public bool Throws;
            public int Built;
            public int MaxRuns => 4;
            public bool BuildRun(RunSpec spec, out string whyNot)
            {
                if (Throws)
                    throw new InvalidOperationException("secret detail");
                Built++;
                whyNot = Builds ? "" : "the profile is missing on this node";
                return Builds;
            }
            public bool CanAdmit(string runId, string pseudonym, out string whyNot) { whyNot = ""; return true; }
            public bool Admit(string runId, string pseudonym, string characterId, long connKey, int entrance, out string whyNot) { whyNot = ""; return true; }
            public bool TryFindRunByMember(string pseudonym, out string runId) { runId = ""; return false; }
            public void CloseRun(string runId, RunCloseReason why) { }
            public IReadOnlyList<RunSummary> Snapshot() => new RunSummary[0];
            public event Action<string, RunEndKind> RunEnded { add { } remove { } }
        }

        [Test]
        public void PrepareHandler_BooksBuildsAndAnswersOnce_AndRollsBackWhenTheHostCannotBuild()
        {
            (RunBook book, _) = Make();
            var host = new BuildHost();
            var handler = new RunPrepareHandler(book, host);
            var msg = new LinkPrepareRun("run:abc", "crypt-1", new[] { "ps-1" }, 2, 30_000);
            Assert.IsTrue(handler.OnPrepareRun(msg, out string why), why);
            Assert.IsTrue(handler.OnPrepareRun(msg, out why), "a repeated message is answered again");
            Assert.AreEqual(1, host.Built, "but the run is built once");
            Assert.IsTrue(book.Has("run:abc"));

            var unknown = new LinkPrepareRun("run:u", "nope", new[] { "ps-1" }, 1, 30_000);
            Assert.IsFalse(handler.OnPrepareRun(unknown, out why));
            Assert.IsFalse(book.Has("run:u"));

            host.Builds = false;
            var unbuildable = new LinkPrepareRun("run:v", "crypt-1", new[] { "ps-1" }, 1, 30_000);
            Assert.IsFalse(handler.OnPrepareRun(unbuildable, out why));
            Assert.IsFalse(book.Has("run:v"), "the booking was rolled back: no capacity leaks");
            host.Throws = true;
            Assert.IsFalse(handler.OnPrepareRun(new LinkPrepareRun("run:w", "crypt-1", new[] { "ps-1" }, 1, 30_000), out why));
            StringAssert.DoesNotContain("secret detail", why, "an exception text is never passed on");
            Assert.IsFalse(book.Has("run:w"));
            Assert.IsFalse(handler.OnPrepareRun(null, out why));
        }
    }
}
#endif
