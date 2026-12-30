#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace PlayerSetup.Tests
{
    /// <summary>
    /// The player that comes with the project (Characters/Player/Prefab/Player.prefab and its Animator Controller) fits the code that
    /// drives it: no state that folds the body into the floor, a hitbox for every body part, one solid collider, needs that
    /// last. Skipped in a project without these files. Window ▸ General ▸ Test Runner ▸ EditMode.
    /// </summary>
    public class PlayerPrefabTests
    {
        private const string PrefabGuid = "e105c5910d7936f4783a59327b472554";
        private const string ControllerGuid = "17941471764d4d045964aa909cdb9096";

        private static T Load<T>(string guid) where T : Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));
            if (asset == null)
                Assert.Ignore("The project's own player is not here.");
            return asset;
        }

        private static GameObject Player => Load<GameObject>(PrefabGuid);

        // ------------------------------------------------------------------ animation
        [Test]
        public void EveryStateOfTheFirstLayer_PlaysSomething()
        {
            List<string> empty = AnimatorClipCheck.StatesWithoutClip(Load<AnimatorController>(ControllerGuid));
            Assert.IsEmpty(empty, "the body folds into the floor while these play: " + string.Join(", ", empty));
        }

        [Test]
        public void TheController_HasWhatTheMovementAndTheAttacksSet()
        {
            var parameters = new Dictionary<string, AnimatorControllerParameter>();
            foreach (AnimatorControllerParameter p in Load<AnimatorController>(ControllerGuid).parameters)
                parameters[p.name] = p;
            foreach (string flag in new[] { "IsWalking", "IsRunning", "IsCrouching", "IsJumping", "IsDashing", "IsRolling", "IsClimbing", "IsSwimming",
                                            "IsFalling", "IsGrounded", "IsAttacking", "IsDead", "IsSleeping" })
                Assert.AreEqual(AnimatorControllerParameterType.Bool, parameters.TryGetValue(flag, out AnimatorControllerParameter p) ? p.type : 0, flag);
            foreach (string number in new[] { "MovementX", "MovementZ", "MovementSpeed", "AirTime", "SwimSpeed", "SwimPitch", "ClimbSpeed", "AttackSpeed" })
                Assert.AreEqual(AnimatorControllerParameterType.Float, parameters.TryGetValue(number, out AnimatorControllerParameter p) ? p.type : 0, number);
            // Speed multipliers: 0 would freeze the pose until the first value arrives.
            Assert.AreEqual(1f, parameters["ClimbSpeed"].defaultFloat);
            Assert.AreEqual(1f, parameters["AttackSpeed"].defaultFloat);
        }

        // ------------------------------------------------------------------ colliders
        [Test]
        public void EveryBodyPart_HasOneHitbox_OnItsOwnBone()
        {
            BodyPartHitbox[] hitboxes = Player.GetComponentsInChildren<BodyPartHitbox>(true);
            BodyPartProfile humanoid = BodyPartProfile.CreateHumanoid();
            try
            {
                foreach (BodyPartDefinition part in humanoid.parts)
                    Assert.AreEqual(1, hitboxes.Count(h => h.part == part.name), part.name);
                foreach (BodyPartHitbox h in hitboxes)
                {
                    Assert.IsNotNull(humanoid.FindNamed(h.part), h.name + " is named after no part: " + h.part);
                    Assert.IsTrue(h.Collider != null && h.Collider.enabled && h.Collider.isTrigger, h.name + ": a trigger, so it never pushes the player");
                    if (h.Segment.Length > 0)
                        Assert.AreEqual(h.part, h.Segment, h.name + " hangs on another bone");
                }
            }
            finally
            {
                Object.DestroyImmediate(humanoid);
            }
            Animator animator = Player.GetComponentInChildren<Animator>(true);
            Assert.AreEqual(AnimatorCullingMode.AlwaysAnimate, animator.cullingMode, "the hitboxes follow the bones off screen too");
        }

        [Test]
        public void OnlyTheCharacterController_IsSolid()
        {
            // Another solid collider inside it would push the player around, or into the ground.
            foreach (Collider c in Player.GetComponentsInChildren<Collider>(true))
                if (!(c is CharacterController))
                    Assert.IsTrue(c.isTrigger || !c.enabled, c.name);
            Assert.AreEqual(1, Player.GetComponentsInChildren<CharacterController>(true).Length);
        }

        // ------------------------------------------------------------------ statuses
        [Test]
        public void TheStatuses_ComeBackOrLast()
        {
            foreach (StatusManager s in new StatusManager[] { Player.GetComponentInChildren<HealthManager>(true), Player.GetComponentInChildren<StaminaManager>(true),
                                                              Player.GetComponentInChildren<ManaManager>(true), Player.GetComponentInChildren<OxygenManager>(true) })
                Assert.Greater(s.RegenTickAmount, 0f, s.GetType().Name + " comes back by itself");
            foreach (NeedStatusManager need in Player.GetComponentsInChildren<NeedStatusManager>(true))
                Assert.Greater(need.MaxValue / Mathf.Max(0.001f, need.DrainPerMinute), 5f, need.GetType().Name + ": minutes from full to empty");
        }
    }
}
#endif
