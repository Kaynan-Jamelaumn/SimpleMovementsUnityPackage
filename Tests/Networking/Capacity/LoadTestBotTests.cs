#if SM_LOADTEST && (UNITY_INCLUDE_TESTS || UNITY_EDITOR)
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.LoadTest;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class LoadTestBotTests
    {
        private const float Dt = 1f / 30f;
        private const float Speed = 5f;

        /// <summary>A perfect walker: moves along the heading the brain asked for at Speed metres per second.</summary>
        private sealed class Walker
        {
            public float X, Z;

            public void Apply(BotIntent i, float dt)
            {
                if (i.MoveY <= 0)
                    return;
                double yaw = i.CameraYawDegrees * Math.PI / 180.0;
                X += (float)Math.Sin(yaw) * Speed * dt;
                Z += (float)Math.Cos(yaw) * Speed * dt;
            }
        }

        [Test]
        public void TheRandomGeneratorIsDeterministicAndSeedDependent()
        {
            var a = new BotRandom(5, 3);
            var b = new BotRandom(5, 3);
            var c = new BotRandom(6, 3);
            var d = new BotRandom(5, 4);
            bool differ = false, differ2 = false;
            for (int i = 0; i < 100; i++)
            {
                ulong x = a.Next();
                Assert.AreEqual(x, b.Next());
                differ |= x != c.Next();
                differ2 |= x != d.Next();
            }
            Assert.IsTrue(differ && differ2, "a different seed or stream gives a different sequence");
            var r = new BotRandom(1, 1);
            for (int i = 0; i < 5000; i++)
            {
                double v = r.NextDouble();
                Assert.IsTrue(v >= 0 && v < 1);
                float f = r.Range(2, 5);
                Assert.IsTrue(f >= 2 && f <= 5);
            }
        }

        [Test]
        public void TheSameSeedGivesTheSameBehaviour_AndAnotherSeedDoesNot()
        {
            List<BotIntent> Run(int seed)
            {
                var brain = new BotBrain(seed, 4, BotRole.Movement, 0, 0, 25);
                var w = new Walker();
                var list = new List<BotIntent>();
                for (int i = 0; i < 600; i++)
                {
                    brain.Step(Dt, w.X, w.Z);
                    w.Apply(brain.Intent, Dt);
                    list.Add(brain.Intent);
                }
                return list;
            }
            List<BotIntent> a = Run(11), b = Run(11), c = Run(12);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.AreEqual(a[i].CameraYawDegrees, b[i].CameraYawDegrees);
                Assert.AreEqual(a[i].JumpPressed, b[i].JumpPressed);
            }
            Assert.IsTrue(Enumerable.Range(0, a.Count).Any(i => a[i].CameraYawDegrees != c[i].CameraYawDegrees), "another seed walks another way");
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void AMovementBotStaysNearItsSpawnPoint(int index)
        {
            var brain = new BotBrain(9, index, BotRole.Movement, 100, -50, 25);
            var w = new Walker { X = 100, Z = -50 };
            float far = 0;
            int jumps = 0;
            for (int i = 0; i < 30 * 600; i++)
            {
                brain.Step(Dt, w.X, w.Z);
                w.Apply(brain.Intent, Dt);
                jumps += brain.Intent.JumpPressed ? 1 : 0;
                far = Math.Max(far, (float)Math.Sqrt((w.X - 100) * (w.X - 100) + (w.Z + 50) * (w.Z + 50)));
                Assert.IsTrue(brain.Intent.CameraYawDegrees >= 0 && brain.Intent.CameraYawDegrees < 360.0001f);
                Assert.IsTrue(brain.Intent.MoveX == 0 && (brain.Intent.MoveY == 0 || brain.Intent.MoveY == 1));
            }
            Assert.Less(far, 25 * 1.5f, "ten minutes of walking never left the area by much (index " + index + ")");
            Assert.Greater(far, 3f, "and it really walked");
            Assert.Greater(jumps, 0, "an occasional jump is part of the movement");
        }

        [Test]
        public void AStuckBotPicksANewWaypoint()
        {
            var brain = new BotBrain(1, 0, BotRole.Movement, 0, 0, 25);
            var seen = new HashSet<int>();
            for (int i = 0; i < 30 * 60; i++)
            {
                brain.Step(Dt, 0, 0); // never moves: a wall in front of it
                seen.Add((int)(brain.Intent.CameraYawDegrees / 10));
            }
            Assert.Greater(seen.Count, 3, "a bot that cannot move keeps changing its mind instead of pushing one way forever");
        }

        [Test]
        public void ACombatBotAttacksOnlyWithATarget_AtMostOncePerCooldown()
        {
            var brain = new BotBrain(3, 0, BotRole.Combat, 0, 0, 25);
            var w = new Walker();
            int attacks = 0;
            for (int i = 0; i < 300; i++)
            {
                brain.Step(Dt, w.X, w.Z);
                w.Apply(brain.Intent, Dt);
                attacks += brain.WantAttack ? 1 : 0;
            }
            Assert.AreEqual(0, attacks, "no mob in sight: no attack");

            brain = new BotBrain(3, 0, BotRole.Combat, 0, 0, 25);
            attacks = 0;
            var times = new List<float>();
            for (int i = 0; i < 30 * 20; i++)
            {
                brain.SetTarget(true, 0, 2.5f); // a mob 2.5 m ahead of a bot that stays put
                brain.Step(Dt, 0, 0);
                if (brain.WantAttack)
                {
                    attacks++;
                    times.Add(i * Dt);
                }
            }
            Assert.Greater(attacks, 10);
            Assert.LessOrEqual(attacks, 20 / (BotBrain.AttackIntervalSeconds * 0.9f) + 1, "never faster than the cooldown allows");
            for (int i = 1; i < times.Count; i++)
                Assert.GreaterOrEqual(times[i] - times[i - 1], BotBrain.AttackIntervalSeconds * 0.9f - Dt, "attacks are spaced by the cooldown");
        }

        [Test]
        public void ACombatBotWalksTowardsAMobAndStopsAtMeleeRange()
        {
            var brain = new BotBrain(3, 0, BotRole.Combat, 0, 0, 25);
            var w = new Walker();
            float mobX = 0, mobZ = 12;
            bool attacked = false;
            for (int i = 0; i < 30 * 10; i++)
            {
                brain.SetTarget(true, mobX, mobZ);
                brain.Step(Dt, w.X, w.Z);
                w.Apply(brain.Intent, Dt);
                attacked |= brain.WantAttack;
            }
            float d = Math.Abs(mobZ - w.Z);
            Assert.Less(d, BotBrain.AttackRange, "it closed in");
            Assert.Greater(d, 0.5f, "and stopped instead of walking through the mob");
            Assert.IsTrue(attacked);
            Assert.AreEqual(0, brain.Intent.MoveY, "standing still in melee range");
        }

        [Test]
        public void AMovementBotNeverAttacks()
        {
            var brain = new BotBrain(3, 0, BotRole.Movement, 0, 0, 25);
            for (int i = 0; i < 600; i++)
            {
                brain.SetTarget(true, 0, 1);
                brain.Step(Dt, 0, 0);
                Assert.IsFalse(brain.WantAttack);
            }
        }

        [Test]
        public void ADungeonBotWalksToThePortalEntersStaysAndLeaves()
        {
            var brain = new BotBrain(5, 1, BotRole.Dungeon, 0, 0, 25);
            var w = new Walker();
            var phases = new List<BotPhase>();
            int entered = 0, left = 0;
            for (int i = 0; i < 30 * 200 && left == 0; i++)
            {
                brain.SetPortal(!brain.InDungeon, 40, 0);
                brain.Step(Dt, w.X, w.Z);
                w.Apply(brain.Intent, Dt);
                if (phases.Count == 0 || phases[phases.Count - 1] != brain.Phase)
                    phases.Add(brain.Phase);
                if (brain.WantEnterPortal)
                {
                    brain.NotifyEntered(true, w.X, w.Z);
                    entered++;
                }
                else if (brain.WantLeaveDungeon)
                {
                    brain.NotifyLeft(w.X, w.Z);
                    left++;
                }
            }
            phases.Add(brain.Phase); // the phase after the last answer
            Assert.AreEqual(1, entered);
            Assert.AreEqual(1, left);
            CollectionAssert.AreEqual(new[] { BotPhase.Wander, BotPhase.ToPortal, BotPhase.EnterRequest, BotPhase.Inside, BotPhase.LeaveRequest, BotPhase.Wander }, phases);
            Assert.Less(Math.Abs(w.X - 40), 40, "it went towards the portal");
        }

        [Test]
        public void ARefusedPortalSendsTheBotBackToWanderingForAWhile()
        {
            var brain = new BotBrain(5, 1, BotRole.Dungeon, 0, 0, 25);
            brain.SetPortal(true, 1, 0);
            int guard = 0;
            while (!brain.WantEnterPortal && guard++ < 1000)
                brain.Step(Dt, 0, 0);
            Assert.IsTrue(brain.WantEnterPortal);
            brain.NotifyEntered(false, 0, 0);
            Assert.AreEqual(BotPhase.Wander, brain.Phase);
            Assert.IsFalse(brain.InDungeon);
        }

        [Test]
        public void ADriverThatNeverAnswersDoesNotFreezeTheBot()
        {
            var brain = new BotBrain(5, 1, BotRole.Dungeon, 0, 0, 25);
            brain.SetPortal(true, 1, 0);
            int guard = 0;
            while (!brain.WantEnterPortal && guard++ < 1000)
                brain.Step(Dt, 0, 0);
            for (int i = 0; i < 30 * 10; i++)
                brain.Step(Dt, 0, 0);
            Assert.AreNotEqual(BotPhase.EnterRequest, brain.Phase, "after the timeout it gives up and wanders");
        }

        [Test]
        public void ADungeonBotWithoutAPortalJustWanders()
        {
            var brain = new BotBrain(5, 1, BotRole.Dungeon, 0, 0, 25);
            var w = new Walker();
            for (int i = 0; i < 30 * 60; i++)
            {
                brain.SetPortal(false, 0, 0);
                brain.Step(Dt, w.X, w.Z);
                w.Apply(brain.Intent, Dt);
                Assert.IsFalse(brain.WantEnterPortal);
            }
            Assert.AreEqual(BotPhase.Wander, brain.Phase);
        }

        [Test]
        public void BadNumbersAreIgnored()
        {
            var brain = new BotBrain(1, 0, BotRole.Combat, 0, 0, 25);
            brain.Step(Dt, 0, 0);
            BotIntent before = brain.Intent;
            brain.Step(float.NaN, 0, 0);
            brain.Step(Dt, float.NaN, 0);
            brain.Step(-1f, 0, 0);
            brain.Step(0f, 0, 0);
            Assert.AreEqual(before.CameraYawDegrees, brain.Intent.CameraYawDegrees);
            brain.Step(1000f, 0, 0); // a huge frame is clamped, not obeyed
            Assert.IsFalse(float.IsNaN(brain.Intent.CameraYawDegrees));
        }

        [Test]
        public void TheMixIsFourMovementFiveCombatOneDungeonInTen()
        {
            var counts = new int[3];
            for (int i = 0; i < 10; i++)
                counts[(int)BotMix.RoleFor(LoadProfile.Mixed, i)]++;
            CollectionAssert.AreEqual(new[] { 4, 5, 1 }, counts);
            for (int i = 0; i < 50; i++)
            {
                Assert.AreEqual(BotRole.Movement, BotMix.RoleFor(LoadProfile.Movement, i));
                Assert.AreEqual(BotRole.Combat, BotMix.RoleFor(LoadProfile.Combat, i));
                Assert.AreEqual(BotRole.Dungeon, BotMix.RoleFor(LoadProfile.Dungeon, i));
            }
            Assert.DoesNotThrow(() => BotMix.RoleFor(LoadProfile.Mixed, -7));
        }
    }
}
#endif
