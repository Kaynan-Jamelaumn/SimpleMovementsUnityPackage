#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace SurvivalSystem.Tests
{
    /// <summary>
    /// The player's status bars stepped by hand: what brings each one back and when, what drains it, and that the frame
    /// rate, a poison or a class change in between do not disturb it. Window ▸ General ▸ Test Runner ▸ EditMode.
    /// </summary>
    public class PlayerStatusTests
    {
        private readonly List<GameObject> created = new List<GameObject>();

        private T Make<T>(GameObject on = null) where T : Component
        {
            if (on == null)
            {
                on = new GameObject(typeof(T).Name);
                created.Add(on);
            }
            return on.AddComponent<T>();
        }

        [TearDown]
        public void Cleanup()
        {
            foreach (GameObject go in created)
                if (go != null) Object.DestroyImmediate(go);
            created.Clear();
        }

        // ------------------------------------------------------------------ regeneration
        [Test]
        public void Health_ComesBackAfterThePause_AndEveryHitStartsThePauseAgain()
        {
            HealthManager hp = Make<HealthManager>();
            hp.SetCurrentValue(hp.MaxValue);
            hp.ConsumeHP(40f);
            float hurt = hp.CurrentValue;
            Assert.AreEqual(hp.MaxValue - 40f, hurt, 1e-3f);

            hp.TickRegen(hp.RegenerationPause - 0.5f);
            Assert.AreEqual(hurt, hp.CurrentValue, 1e-3f, "still waiting");
            hp.ConsumeHP(1f);
            hp.TickRegen(hp.RegenerationPause - 0.5f);
            Assert.AreEqual(hurt - 1f, hp.CurrentValue, 1e-3f, "the second hit started the wait again");
            hp.TickRegen(0.6f);
            Assert.Greater(hp.CurrentValue, hurt - 1f, "unhurt long enough: it heals");
            Assert.IsTrue(hp.IsRegenerating);

            for (int i = 0; i < 1000; i++)
                hp.TickRegen(0.1f);
            Assert.AreEqual(hp.MaxValue, hp.CurrentValue, 1e-3f, "all the way");
            Assert.IsFalse(hp.IsRegenerating);
        }

        [Test]
        public void Health_OfTheDeadAndTheUnconsciousDoesNotComeBack()
        {
            HealthManager hp = Make<HealthManager>();
            hp.SetCurrentValue(10f);
            hp.ConsumeHP(25f);
            Assert.AreEqual(-15f, hp.CurrentValue, 1e-3f, "how far below 0 decides between a knock-out and death");
            hp.TickRegen(1000f);
            Assert.AreEqual(-15f, hp.CurrentValue, 1e-3f);

            hp.SetCurrentValue(5f);
            hp.RegenerationBlocked = true;
            hp.TickRegen(1000f);
            Assert.AreEqual(5f, hp.CurrentValue, 1e-3f);
            hp.RegenerationBlocked = false;
            hp.TickRegen(0.1f);
            Assert.Greater(hp.CurrentValue, 5f, "awake again, and the wait was long over");
        }

        [Test]
        public void Mana_ComesBackAfterItsPause()
        {
            ManaManager mana = Make<ManaManager>();
            mana.SetCurrentValue(mana.MaxValue);
            mana.ConsumeMana(50f);
            float left = mana.CurrentValue;
            mana.TickRegen(mana.RegenerationPause - 0.1f);
            Assert.AreEqual(left, mana.CurrentValue, 1e-3f);
            mana.TickRegen(0.2f);
            Assert.Greater(mana.CurrentValue, left);
        }

        [Test]
        public void Regeneration_IsTheSameAtEveryFrameRate()
        {
            foreach (int fps in new[] { 15, 60, 240 })
            {
                HealthManager hp = Make<HealthManager>();
                ManaManager mana = Make<ManaManager>();
                StaminaManager stamina = Make<StaminaManager>();
                hp.SetCurrentValue(10f);
                mana.SetCurrentValue(10f);
                stamina.SetCurrentValue(10f);
                // A quarter of a tick more than ten seconds, so no amount falls right on the last frame.
                int frames = Mathf.RoundToInt((10f + hp.TickRate * 0.25f) * fps);
                for (int i = 0; i < frames; i++)
                {
                    hp.TickRegen(1f / fps);
                    mana.TickRegen(1f / fps);
                    stamina.TickRegen(1f / fps);
                }
                float expected = 10f + hp.RegenTickAmount * (1f + 10f / hp.TickRate);
                Assert.AreEqual(expected, hp.CurrentValue, 1e-2f, $"health at {fps} fps");
                Assert.AreEqual(expected, mana.CurrentValue, 1e-2f, $"mana at {fps} fps");
                Assert.AreEqual(expected, stamina.CurrentValue, 1e-2f, $"stamina at {fps} fps");
            }
        }

        [Test]
        public void Regeneration_ReducedBelowNothingByACurse_NeverTakesHealth()
        {
            HealthManager hp = Make<HealthManager>();
            hp.SetCurrentValue(50f);
            hp.ModifyIncrementValue(-hp.IncrementValue - 3f);
            hp.TickRegen(1000f);
            Assert.AreEqual(50f, hp.CurrentValue, 1e-3f);
            Assert.IsFalse(hp.IsRegenerating);
        }

        // ------------------------------------------------------------------ gains and losses
        [Test]
        public void Changes_UseTheRightFactor_AndStayInRange()
        {
            ManaManager mana = Make<ManaManager>();
            mana.ModifyIncrementFactor(100f); // gains twice as big
            mana.ModifyDecrementFactor(-50f); // losses half as big
            mana.SetCurrentValue(50f);
            mana.AddCurrentValue(10f);
            Assert.AreEqual(70f, mana.CurrentValue, 1e-3f);
            mana.AddCurrentValue(-20f);
            Assert.AreEqual(60f, mana.CurrentValue, 1e-3f, "taken away: the loss factor");
            Assert.Greater(mana.RegenPauseLeft, 0f, "and it counts as a loss");
            mana.AddCurrentValue(-1000f);
            Assert.AreEqual(0f, mana.CurrentValue, 1e-3f);
            mana.AddCurrentValue(1000f);
            Assert.AreEqual(mana.MaxValue, mana.CurrentValue, 1e-3f);
        }

        [Test]
        public void ANewMaximum_KeepsTheFraction()
        {
            HealthManager hp = Make<HealthManager>();
            hp.SetCurrentValue(hp.MaxValue);
            hp.SetMaxKeepingFraction(150f);
            Assert.AreEqual(150f, hp.CurrentValue, 1e-3f, "a healthy character stays healthy when its class gives it 150");
            hp.SetCurrentValue(75f);
            hp.SetMaxKeepingFraction(200f);
            Assert.AreEqual(100f, hp.CurrentValue, 1e-3f, "half stays half");
            hp.SetMaxKeepingFraction(float.NaN);
            Assert.AreEqual(200f, hp.MaxValue, 1e-3f);
        }

        [Test]
        public void TimedEffect_GivesItsFirstShareAtOnce_AndOneWithoutLengthEverything()
        {
            float given = 0f;
            bool ended = false;
            // 20 over 4 s, a share every second. The clock stands still in here, so only the first share is due.
            IEnumerator tonic = StatusManager.RunTimedEffect(20f, 4f, 1f, true, v => given += v, null, _ => ended = true);
            Assert.IsTrue(tonic.MoveNext());
            Assert.AreEqual(5f, given, 1e-3f);
            Assert.IsTrue(tonic.MoveNext());
            Assert.AreEqual(5f, given, 1e-3f, "the shares follow the clock, not the frames");
            Assert.IsFalse(ended);

            given = 0f;
            IEnumerator instant = StatusManager.RunTimedEffect(20f, 0f, 1f, true, v => given += v, v => given += v, _ => ended = true);
            Assert.IsFalse(instant.MoveNext());
            Assert.AreEqual(20f, given, 1e-3f);
            Assert.IsTrue(ended);

            Assert.AreEqual(StatusManager.DefaultEffectTick, StatusManager.EffectTick(0f), "a tick left at 0 seconds");
            Assert.AreEqual(StatusManager.DefaultEffectTick, StatusManager.EffectTick(float.NaN));
            Assert.AreEqual(StatusManager.MinTickSeconds, StatusManager.EffectTick(0.0001f));
            Assert.AreEqual(2f, StatusManager.EffectTick(2f));
        }

        // ------------------------------------------------------------------ breath
        [Test]
        public void Breath_IsLostUnderWater_AndComesBackInTheAir()
        {
            OxygenManager oxygen = Make<OxygenManager>();
            oxygen.SetCurrentValue(oxygen.MaxValue);
            oxygen.TickBreath(1f);
            Assert.AreEqual(oxygen.MaxValue, oxygen.CurrentValue, 1e-3f, "good air");

            oxygen.SetUnderwater(true);
            for (int i = 0; i < 40; i++)
                oxygen.TickBreath(0.1f);
            float left = oxygen.CurrentValue;
            Assert.Less(left, oxygen.MaxValue);
            Assert.IsTrue(oxygen.IsConsuming);

            oxygen.SetUnderwater(false);
            for (int i = 0; i < 20; i++)
                oxygen.TickBreath(0.1f);
            Assert.Greater(oxygen.CurrentValue, left);

            // Lost any other way (a poison, an attack) it comes back just the same.
            oxygen.SetCurrentValue(10f);
            oxygen.TickBreath(2f);
            Assert.Greater(oxygen.CurrentValue, 10f);
        }

        [Test]
        public void Breath_RunOut_Hurts_AndAPotionUnderWaterRunsOutAgain()
        {
            HealthManager hp = Make<HealthManager>();
            OxygenManager oxygen = Make<OxygenManager>(hp.gameObject);
            hp.SetCurrentValue(hp.MaxValue);
            oxygen.SetCurrentValue(0f);
            oxygen.SetUnderwater(true);
            oxygen.TickBreath(0.1f);
            Assert.Less(hp.CurrentValue, hp.MaxValue, "suffocating");

            oxygen.SetCurrentValue(30f);
            float health = hp.CurrentValue;
            oxygen.TickBreath(0.1f);
            Assert.AreEqual(health, hp.CurrentValue, 1e-3f, "breathing again");
            for (int i = 0; i < 1000 && oxygen.CurrentValue > 0f; i++)
                oxygen.TickBreath(0.1f);
            Assert.AreEqual(0f, oxygen.CurrentValue, "the potion's breath is used up as well");
        }

        // ------------------------------------------------------------------ rest, weight, speed
        [Test]
        public void ACollapsedCharacter_CannotWakeUpBeforeItHasRested()
        {
            SleepManager sleep = Make<SleepManager>();
            Assert.IsFalse(sleep.CanWake, "not asleep");
            sleep.SetReplica(true); // the states a client is told
            sleep.ApplyReplicated(5f, 100f);
            sleep.ApplyReplicatedState(true, false);
            Assert.IsTrue(sleep.CanWake, "one that lay down gets up when it wants");
            sleep.ApplyReplicatedState(true, true);
            Assert.IsFalse(sleep.CanWake, "one that collapsed does not");
            sleep.ApplyReplicated(60f, 100f);
            Assert.IsTrue(sleep.CanWake, "rested enough");
        }

        [Test]
        public void Weight_SlowsOnlyWhatIsCarried_AndNeverGoesBelowNothing()
        {
            WeightManager weight = Make<WeightManager>();
            Assert.AreEqual(10f, weight.CalculateSpeedBasedOnWeight(10f), 1e-4f, "empty-handed");
            weight.AddWeight(5f);
            weight.ConsumeWeight(8f);
            Assert.AreEqual(0f, weight.CurrentValue, 1e-4f);
            float last = 10f;
            foreach (float carried in new[] { 10f, 40f, 90f, 100f, 150f, 300f })
            {
                weight.SetCurrentValue(0f);
                weight.AddWeight(carried);
                float speed = weight.CalculateSpeedBasedOnWeight(10f);
                Assert.Less(speed, last, $"{carried} carried");
                Assert.Greater(speed, 0f);
                last = speed;
            }
            weight.MaxValue = 0f;
            Assert.AreEqual(0f, weight.CalculateSpeedBasedOnWeight(10f), "no number that breaks the movement");
        }

        [Test]
        public void ANewBaseSpeed_CountsAtOnce_AndASlowStaysOnTopOfIt()
        {
            SpeedManager speed = Make<SpeedManager>();
            speed.BaseSpeed = 5f;
            speed.ResetToBaseSpeed();
            speed.ModifySpeed(-2f);
            speed.BaseSpeed = 8f;
            Assert.AreEqual(8f, speed.BaseSpeed, 1e-4f);
            Assert.AreEqual(6f, speed.Speed, 1e-4f);
        }
    }
}
#endif
