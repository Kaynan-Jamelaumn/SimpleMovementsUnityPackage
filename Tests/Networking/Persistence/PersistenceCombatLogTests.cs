#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Leaving the world during a fight: who waits, for how long, and when a leave is called off.</summary>
    public class PersistenceCombatLogTests
    {
        private const double Never = double.NegativeInfinity;
        private static readonly CombatLogRule Rule = new CombatLogRule(true, 10, 60);

        [Test]
        public void ACharacterThatIsNotFighting_LeavesAtOnce()
        {
            Assert.That(Rule.Decide(100, 100, Never, Never), Is.EqualTo(LeaveDecision.Leave));
            Assert.That(Rule.InFight(100, Never), Is.False);
            // the last hit was exactly the calm time ago: the fight is over
            Assert.That(Rule.Decide(100, 100, 90, Never), Is.EqualTo(LeaveDecision.Leave));
            Assert.That(Rule.InFight(100, 90), Is.False);
            Assert.That(Rule.LeaveAt(100, 90), Is.EqualTo(100));
            Assert.That(Rule.SecondsLeft(100, 100, 90), Is.EqualTo(0));
            // never before the request, however long ago the last fight was
            Assert.That(Rule.LeaveAt(100, 20), Is.EqualTo(100));
            Assert.That(Rule.LeaveAt(100, Never), Is.EqualTo(100));
        }

        [Test]
        public void ACharacterInAFight_WaitsUntilItHasNotFoughtForTheCalmTime()
        {
            // hit 3 s before asking: it leaves 10 s after that hit
            Assert.That(Rule.InFight(100, 97), Is.True);
            Assert.That(Rule.LeaveAt(100, 97), Is.EqualTo(107));
            Assert.That(Rule.Decide(100, 100, 97, Never), Is.EqualTo(LeaveDecision.Wait));
            Assert.That(Rule.Decide(106.9, 100, 97, Never), Is.EqualTo(LeaveDecision.Wait));
            Assert.That(Rule.Decide(107, 100, 97, Never), Is.EqualTo(LeaveDecision.Leave));
            Assert.That(Rule.SecondsLeft(100, 100, 97), Is.EqualTo(7));
            Assert.That(Rule.SecondsLeft(106.2, 100, 97), Is.EqualTo(1), "rounded up: a player is never told 0 s while still waiting");
        }

        [Test]
        public void BeingHitAgain_MovesTheLeaveLater_ButNeverPastTheLatestTime()
        {
            // asked at 100 while fighting; hit again at 105: now it leaves at 115
            Assert.That(Rule.Decide(110, 100, 105, Never), Is.EqualTo(LeaveDecision.Wait));
            Assert.That(Rule.LeaveAt(100, 105), Is.EqualTo(115));
            // somebody keeps hitting the character: it still leaves 60 s after it asked
            Assert.That(Rule.LeaveAt(100, 158), Is.EqualTo(160));
            Assert.That(Rule.Decide(159.9, 100, 159.5, Never), Is.EqualTo(LeaveDecision.Wait));
            Assert.That(Rule.Decide(160, 100, 159.5, Never), Is.EqualTo(LeaveDecision.Leave));
            Assert.That(Rule.LingerOver(160, 100, 159.9), Is.True);
            Assert.That(Rule.LingerOver(159, 100, 159), Is.False);
        }

        [Test]
        public void AttackingAfterAskingToLeave_CallsTheLeaveOff()
        {
            // the character's own hit lands after the request: it changed its mind
            Assert.That(Rule.Decide(103, 100, 102, 102), Is.EqualTo(LeaveDecision.CalledOff));
            // even when the time to leave has come by the time anyone looks
            Assert.That(Rule.Decide(500, 100, 102, 102), Is.EqualTo(LeaveDecision.CalledOff));
            // an attack BEFORE the request (what made it a fight) calls nothing off; neither does an attack in the same moment
            Assert.That(Rule.Decide(103, 100, 99, 99), Is.EqualTo(LeaveDecision.Wait));
            Assert.That(Rule.Decide(103, 100, 100, 100), Is.EqualTo(LeaveDecision.Wait));
            // being hit after the request only delays it
            Assert.That(Rule.Decide(103, 100, 102, 95), Is.EqualTo(LeaveDecision.Wait));
            // a character that was not fighting leaves at once: there is no pending leave for a later attack to call off
            Assert.That(Rule.Decide(100, 100, Never, Never), Is.EqualTo(LeaveDecision.Leave));
        }

        [Test]
        public void ADroppedConnection_StaysUntilTheFightIsOver_AndCannotBeCalledOff()
        {
            Assert.That(Rule.LingerOver(100, 100, 95), Is.False, "dropped 5 s after a hit: the body stays");
            Assert.That(Rule.LingerOver(104.9, 100, 95), Is.False);
            Assert.That(Rule.LingerOver(105, 100, 95), Is.True);
            Assert.That(Rule.LingerOver(100, 100, Never), Is.True, "not fighting: the body goes at once");
            // a player that asked to leave and then pulled the plug: the wait still counts from the request, not from the drop
            Assert.That(Rule.LingerOver(160, 100, 159), Is.True);
        }

        [Test]
        public void WithTheRuleOff_EverybodyLeavesAtOnce()
        {
            foreach (CombatLogRule off in new[] { CombatLogRule.Off, new CombatLogRule(false, 10, 60), new CombatLogRule(true, 0, 60), new CombatLogRule(true, 10, 0), new CombatLogRule(true, -5, 60) })
            {
                Assert.That(off.Enabled, Is.False);
                Assert.That(off.InFight(100, 99.9), Is.False);
                Assert.That(off.Decide(100, 100, 99.9, 99.95), Is.EqualTo(LeaveDecision.Leave));
                Assert.That(off.LingerOver(100, 100, 99.9), Is.True);
                Assert.That(off.LeaveAt(100, 99.9), Is.EqualTo(100));
                // nothing is ever called off (there is no wait to call off), and no body is kept, whatever the times say
                Assert.That(off.Decide(105, 100, 104, 104), Is.EqualTo(LeaveDecision.Leave));
                Assert.That(off.LingerOver(100, 101, 99.9), Is.True);
            }
        }

        [Test]
        public void BrokenSettingsAndTimes_NeverKeepABodyForEver()
        {
            // a settings file with absurd times: held to ten minutes; NaN is the default
            var huge = new CombatLogRule(true, double.PositiveInfinity, 1e12);
            Assert.That(huge.CalmSeconds, Is.EqualTo(CombatLogRule.LimitSeconds));
            Assert.That(huge.MaxSeconds, Is.EqualTo(CombatLogRule.LimitSeconds));
            Assert.That(huge.LingerOver(100 + CombatLogRule.LimitSeconds, 100, 100 + CombatLogRule.LimitSeconds), Is.True);
            var nan = new CombatLogRule(true, double.NaN, double.NaN);
            Assert.That(nan.CalmSeconds, Is.EqualTo(CombatLogRule.DefaultCalmSeconds));
            Assert.That(nan.MaxSeconds, Is.EqualTo(CombatLogRule.DefaultMaxSeconds));
            // a last hit "in the future" (or infinitely far in it) still ends at the latest time
            Assert.That(Rule.LeaveAt(100, double.PositiveInfinity), Is.EqualTo(160));
            Assert.That(Rule.LingerOver(160, 100, double.PositiveInfinity), Is.True);
            // a last hit that is not a number is "never"; a request time that is not a finite number lets the character go
            Assert.That(Rule.InFight(100, double.NaN), Is.False);
            Assert.That(Rule.Decide(100, 100, double.NaN, double.NaN), Is.EqualTo(LeaveDecision.Leave));
            Assert.That(Rule.Decide(100, double.NaN, 99, Never), Is.EqualTo(LeaveDecision.Leave));
            Assert.That(Rule.LingerOver(100, double.PositiveInfinity, 99), Is.True);
            Assert.That(Rule.LingerOver(100, double.NegativeInfinity, 99), Is.True);
            Assert.That(Rule.SecondsLeft(100, double.NaN, 99), Is.EqualTo(0));
        }

        [Test]
        public void ThePlayerIsToldTheTimes()
        {
            Assert.That(Rule.WaitText(), Is.EqualTo("You are in a fight: you leave the world after 10 s without fighting, in 60 s at the latest. Attacking calls it off."));
            Assert.That(new CombatLogRule(true, 7.5, 30).WaitText(), Does.Contain("after 7.5 s").And.Contain("in 30 s at the latest"));
            Assert.That(CombatLogRule.CalledOffText, Does.Contain("stay in the world"));
        }
    }
}
#endif
