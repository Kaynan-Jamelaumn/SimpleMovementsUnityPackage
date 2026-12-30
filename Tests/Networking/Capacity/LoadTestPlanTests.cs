#if SM_LOADTEST && (UNITY_INCLUDE_TESTS || UNITY_EDITOR)
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Capacity;
using GameNet.LoadTest;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class LoadTestPlanTests
    {
        private static RunVerdict Pass => RunVerdict.Of(false, true, false);
        private static RunVerdict Break => RunVerdict.Of(true, true, false);
        private static RunVerdict Invalid => RunVerdict.Of(false, false, true);
        private static RunVerdict NoData => RunVerdict.Of(false, false, false);

        /// <summary>Plays a plan against a function that says how each load behaves; returns the runs made.</summary>
        private static List<PlannedRun> Play(RampPlan plan, Func<PlannedRun, RunVerdict> world)
        {
            var made = new List<PlannedRun>();
            int guard = 0;
            while (plan.TryNext(out PlannedRun run))
            {
                made.Add(run);
                plan.Record(run, world(run));
                Assert.Less(++guard, 100, "the plan must terminate");
            }
            return made;
        }

        [Test]
        public void TheStepsAreAQuarterAHalfNAndTwiceN()
        {
            CollectionAssert.AreEqual(new[] { 4, 8, 16, 32 }, RampPlan.BuildSteps(16));
            CollectionAssert.AreEqual(new[] { 1, 2 }, RampPlan.BuildSteps(1));
            CollectionAssert.AreEqual(new[] { 1, 2, 4 }, RampPlan.BuildSteps(2));
            CollectionAssert.AreEqual(new[] { 500, 1000, 2000 }, RampPlan.BuildSteps(2000), "capped at the maximum, no duplicates");
            CollectionAssert.AreEqual(new[] { 375, 750, 1500, 2000 }, RampPlan.BuildSteps(1500));
        }

        [Test]
        public void WhenNothingBreaksTheClaimIsALowerBoundAtTheTopStep()
        {
            var plan = new RampPlan(16, 3);
            List<PlannedRun> made = Play(plan, r => Pass);
            Assert.AreEqual(RampOutcome.LowerBound, plan.Outcome);
            Assert.AreEqual(32, plan.ClaimLoad);
            Assert.AreEqual(BoundKind.Lower, plan.Bound);
            Assert.AreEqual(-1, plan.BreakLoad);
            CollectionAssert.AreEqual(new[] { 4, 8, 16, 32, 32, 32 }, made.Select(r => r.Load).ToArray(), "four steps, then two repeats: three runs at the claimed load");
            Assert.AreEqual(3, made.Count(r => r.Load == 32));
            StringAssert.Contains("LOWER BOUND", plan.Explanation);
        }

        [Test]
        public void ABreakAboveTheClaimThatRecoversMakesItKnown()
        {
            var plan = new RampPlan(16, 3);
            List<PlannedRun> made = Play(plan, r => r.Load >= 32 ? Break : Pass);
            Assert.AreEqual(RampOutcome.Known, plan.Outcome);
            Assert.AreEqual(16, plan.ClaimLoad);
            Assert.AreEqual(BoundKind.Known, plan.Bound);
            Assert.AreEqual(32, plan.BreakLoad);
            CollectionAssert.AreEqual(new[] { 4, 8, 16, 32, 16, 16 }, made.Select(r => r.Load).ToArray(), "the ramp stops at the break; the first repeat at the claim is the recovery run");
            Assert.AreEqual(PlanRole.Confirm, made[4].Role);
            Assert.AreEqual(3, made.Count(r => r.Load == 16), "the validator needs three runs at exactly the claimed load");
        }

        [Test]
        public void ABreakThatDoesNotRecoverIsNotKnown()
        {
            var plan = new RampPlan(16, 3);
            int seen16 = 0;
            List<PlannedRun> made = Play(plan, r => r.Load >= 32 ? Break : (r.Load == 16 && ++seen16 >= 2 ? Break : Pass));
            Assert.AreEqual(RampOutcome.NotRecovered, plan.Outcome);
            Assert.AreEqual(BoundKind.Lower, plan.Bound, "a claim that does not hold again is only a lower bound");
            Assert.AreEqual(16, plan.ClaimLoad);
            Assert.AreEqual(5, made.Count, "the plan stops at the failed recovery run");
            StringAssert.Contains("not repeatable", plan.Explanation);
        }

        [Test]
        public void ABreakAtTheSmallestStepClaimsNothing()
        {
            var plan = new RampPlan(16, 3);
            List<PlannedRun> made = Play(plan, r => Break);
            Assert.AreEqual(RampOutcome.NothingHolds, plan.Outcome);
            Assert.AreEqual(0, plan.ClaimLoad);
            Assert.AreEqual(1, made.Count);
        }

        [Test]
        public void ARunWithNoObjectiveDataProvesNothing()
        {
            var plan = new RampPlan(16, 3);
            Play(plan, r => NoData);
            Assert.AreEqual(RampOutcome.NothingHolds, plan.Outcome);
        }

        [Test]
        public void AnInvalidStepStopsTheRampWithoutBlamingTheServer()
        {
            var plan = new RampPlan(16, 3);
            List<PlannedRun> made = Play(plan, r => r.Load >= 16 ? Invalid : Pass);
            Assert.AreEqual(RampOutcome.LowerBound, plan.Outcome, "an invalid run is a limit of the kit, not a break");
            Assert.AreEqual(8, plan.ClaimLoad);
            Assert.AreEqual(-1, plan.BreakLoad);
            Assert.AreEqual(3, made.Count(r => r.Load == 8));
        }

        [Test]
        public void AnInvalidRepeatMakesTheClaimUnrepeatable()
        {
            var plan = new RampPlan(16, 3);
            int n = 0;
            Play(plan, r => r.Role == PlanRole.Confirm && ++n == 1 ? Invalid : Pass);
            Assert.AreEqual(RampOutcome.LowerBound, plan.Outcome, "no break was seen, so there is no knee evidence: a lower bound that is flagged as not repeatable");
            Assert.AreEqual(BoundKind.Lower, plan.Bound);
            StringAssert.Contains("not repeatable", plan.Explanation);
        }

        [Test]
        public void OneHeadlineRunIsEnoughForThePlanButAlwaysAtLeastOneRecoveryRun()
        {
            var plan = new RampPlan(16, 1);
            List<PlannedRun> made = Play(plan, r => Pass);
            Assert.AreEqual(4, made.Count, "no break, one headline run: the ascend run at the claim is it");
            plan = new RampPlan(16, 1);
            made = Play(plan, r => r.Load >= 16 ? Break : Pass);
            Assert.AreEqual(RampOutcome.Known, plan.Outcome);
            Assert.AreEqual(8, plan.ClaimLoad);
            Assert.AreEqual(1, made.Count(r => r.Role == PlanRole.Confirm), "after a break there is always the recovery run");
        }

        [Test]
        public void AFinishedPlanIgnoresLateResults()
        {
            var plan = new RampPlan(4, 3);
            Play(plan, r => Break);
            RampOutcome before = plan.Outcome;
            plan.Record(new PlannedRun(1, PlanRole.Ascend, 99), Pass);
            Assert.AreEqual(before, plan.Outcome);
            Assert.IsFalse(plan.TryNext(out _));
            plan.Record(null, Pass);
        }

        [Test]
        public void ForAnyWorldThePlanTerminatesWithAnHonestOutcome_Property()
        {
            var rng = new Random(777);
            for (int i = 0; i < 4000; i++)
            {
                int bots = rng.Next(1, 120);
                int headline = rng.Next(1, 6);
                var plan = new RampPlan(bots, headline);
                int knee = rng.Next(0, 4) == 0 ? int.MaxValue : rng.Next(1, 300); // loads at or above the knee break
                int flaky = rng.Next(0, 5);
                int invalidAt = rng.Next(0, 3) == 0 ? rng.Next(1, 300) : int.MaxValue;
                var made = new List<PlannedRun>();
                int guard = 0;
                while (plan.TryNext(out PlannedRun run))
                {
                    made.Add(run);
                    RunVerdict v = run.Load >= invalidAt ? Invalid : run.Load >= knee ? Break : (flaky > 0 && rng.Next(0, 40) == 0 ? NoData : Pass);
                    plan.Record(run, v);
                    Assert.Less(++guard, 60);
                }
                Assert.AreNotEqual(RampOutcome.InProgress, plan.Outcome);
                Assert.LessOrEqual(made.Count, plan.RunsPlannedAtMost + 1, "never more runs than the steps plus the headline runs (+1 for the recovery run)");
                if (plan.ClaimLoad > 0)
                {
                    Assert.Contains(plan.ClaimLoad, plan.Steps.ToArray(), "the claim is always a tested step");
                    Assert.IsTrue(made.Any(r => r.Load == plan.ClaimLoad));
                }
                else
                    Assert.AreEqual(RampOutcome.NothingHolds, plan.Outcome);
                if (plan.Outcome == RampOutcome.Known)
                {
                    Assert.Greater(plan.BreakLoad, plan.ClaimLoad, "Known needs a break ABOVE the claim");
                    Assert.AreEqual(BoundKind.Known, plan.Bound);
                    Assert.GreaterOrEqual(made.Count(r => r.Load == plan.ClaimLoad), Math.Min(headline, 2));
                }
                else
                    Assert.AreEqual(BoundKind.Lower, plan.Bound, "nothing but Known may claim a found knee");
                int[] asc = made.Where(r => r.Role == PlanRole.Ascend).Select(r => r.Load).ToArray();
                CollectionAssert.AreEqual(asc.OrderBy(x => x).ToArray(), asc, "steps ascend");
            }
        }
    }
}
#endif
