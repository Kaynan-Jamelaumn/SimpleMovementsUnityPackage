#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace PlayerMovement.Tests
{
    /// <summary>
    /// What the player counts as ground, and what keeps it there (<see cref="PlayerMovementController"/>): flat ground, the
    /// edge of a step, slopes, something too steep, the air, its own hitboxes. A place far from the open scene is used.
    /// Window ▸ General ▸ Test Runner ▸ EditMode.
    /// </summary>
    public class PlayerGroundTests
    {
        private static readonly Vector3 Origin = new Vector3(0f, 7000f, 0f);
        private const float Radius = 0.35f, Skin = 0.035f, StepHeight = 0.3f;

        private readonly List<GameObject> created = new List<GameObject>();
        private PlayerMovementModel model;
        private PlayerMovementController movement;

        [SetUp]
        public void MakeThePlayer()
        {
            var go = new GameObject("Player");
            created.Add(go);
            var cc = go.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = Radius;
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.skinWidth = Skin;
            cc.stepOffset = StepHeight;
            model = go.AddComponent<PlayerMovementModel>();
            model.Controller = cc;
            model.PlayerTransform = go.transform;
            model.PlayerShellObject = go;
            model.Gravity = -10f;
            model.GravityMultiplier = 1f;
            movement = go.AddComponent<PlayerMovementController>();
            movement.AutoAssignReferences();
        }

        [TearDown]
        public void Cleanup()
        {
            foreach (GameObject go in created)
                if (go != null) Object.DestroyImmediate(go);
            created.Clear();
        }

        /// <summary>A box whose top (turned by <paramref name="slope"/> degrees, going down along +z) passes through <paramref name="top"/>.</summary>
        private BoxCollider Ground(Vector3 top, Vector3 size, float slope = 0f)
        {
            var go = new GameObject("Ground");
            created.Add(go);
            var box = go.AddComponent<BoxCollider>();
            box.size = size;
            go.transform.rotation = Quaternion.AngleAxis(slope, Vector3.right);
            go.transform.position = Origin + top - go.transform.up * (size.y * 0.5f);
            Physics.SyncTransforms();
            return box;
        }

        /// <summary>Puts the feet at <paramref name="feet"/> (the capsule's end; standing, it keeps a Skin Width above the ground).</summary>
        private void Stand(float x, float y, float z)
        {
            model.transform.position = Origin + new Vector3(x, y, z);
            Physics.SyncTransforms();
        }

        private PlayerMovementController.Footing Footing() => movement.CheckGround(out _);

        // ------------------------------------------------------------------ what counts as ground
        [Test]
        public void OnFlatGround_ButNotAboveIt()
        {
            Ground(Vector3.zero, new Vector3(20f, 2f, 20f));
            Stand(0f, Skin, 0f);
            Assert.AreEqual(PlayerMovementController.Footing.Standing, Footing());
            Assert.IsTrue(movement.IsGrounded());
            Stand(0f, Skin + movement.GroundTolerance * 0.8f, 0f);
            Assert.IsTrue(movement.IsGrounded(), "a hair above it");
            Stand(0f, -0.02f, 0f);
            Assert.IsTrue(movement.IsGrounded(), "a little inside it");
            Stand(0f, 0.3f, 0f);
            Assert.IsFalse(movement.IsGrounded(), "in the air");
        }

        [Test]
        public void WithTheMiddleOfTheBodyPastAnEdge_ItStillStands()
        {
            Ground(new Vector3(0f, 0f, -5f), new Vector3(20f, 2f, 10f)); // ends at z = 0, nothing beyond
            Stand(0f, Skin, 0.15f);
            Assert.IsTrue(movement.IsGrounded(), "one thin ray from the middle of the feet missed this");
            Stand(0f, Skin, 0.6f);
            Assert.IsFalse(movement.IsGrounded(), "past it with the whole body");
        }

        [Test]
        public void Slopes_AreStoodOn_UntilTheyAreTooSteep()
        {
            foreach (float degrees in new[] { 10f, 30f, 45f, 55f })
            {
                BoxCollider slope = Ground(Vector3.zero, new Vector3(20f, 4f, 20f), degrees);
                // A round body touches a slope with its side: its feet end up higher than the ground right below them.
                Stand(0f, (Radius + Skin) / Mathf.Cos(degrees * Mathf.Deg2Rad) - Radius, 0f);
                Assert.AreEqual(PlayerMovementController.Footing.Standing, Footing(), $"{degrees} degrees");
                slope.enabled = false;
            }
            Ground(Vector3.zero, new Vector3(20f, 4f, 20f), 70f);
            Stand(0f, (Radius + Skin) / Mathf.Cos(70f * Mathf.Deg2Rad) - Radius, 0f);
            Assert.AreEqual(PlayerMovementController.Footing.Steep, Footing(), "it slides down this one");
            Assert.IsFalse(movement.IsGrounded());
        }

        [Test]
        public void ItsOwnCollidersAndTriggers_AreNoGround()
        {
            var foot = new GameObject("Hitbox_LeftFoot");
            foot.transform.SetParent(model.transform, false);
            foot.AddComponent<BoxCollider>().size = new Vector3(0.6f, 0.02f, 0.6f);
            Stand(0f, 0f, 0f);
            Assert.IsFalse(movement.IsGrounded(), "its own foot");

            Ground(Vector3.zero, new Vector3(20f, 2f, 20f)).isTrigger = true;
            Stand(0f, Skin, 0f);
            Assert.IsFalse(movement.IsGrounded(), "a trigger zone");
        }

        // ------------------------------------------------------------------ staying on it
        /// <summary>One movement step: from <paramref name="fromZ"/> to <paramref name="toZ"/> at the same height, then gravity.</summary>
        private float FallSpeedAfterAStep(float fromZ, float toZ, bool follow = true)
        {
            Stand(0f, Skin, fromZ);
            model.VerticalVelocity = -1f;
            movement.BeginStep(follow);
            Stand(0f, Skin, toZ);
            movement.ApplyGravity(0.05f);
            return model.VerticalVelocity;
        }

        [Test]
        public void WalkingOverAStep_StaysOnTheGround_ButOffALedgeItFalls()
        {
            Ground(new Vector3(0f, 0f, -5f), new Vector3(20f, 2f, 10f));
            BoxCollider below = Ground(new Vector3(0f, -0.25f, 5f), new Vector3(20f, 2f, 10f));
            Assert.AreEqual(-1f, FallSpeedAfterAStep(-0.2f, 0.7f), 1e-3f, "down a step of 25 cm: still walking");
            Assert.Less(FallSpeedAfterAStep(-0.2f, 0.7f, follow: false), -1.1f, "knocked over the edge, or leaping: not held down");

            movement.StaysOnGround = false;
            Assert.Less(FallSpeedAfterAStep(-0.2f, 0.7f), -1.1f, "switched off");
            movement.StaysOnGround = true;

            below.enabled = false;
            Ground(new Vector3(0f, -1.5f, 5f), new Vector3(20f, 2f, 10f));
            Assert.Less(FallSpeedAfterAStep(-0.2f, 0.7f), -1.1f, "a ledge of 1.5 m is a fall");
        }

        [Test]
        public void RunningDownASlope_StaysOnTheGround()
        {
            Ground(new Vector3(0f, 0f, -5f), new Vector3(20f, 2f, 10f));
            Ground(Vector3.zero, new Vector3(20f, 4f, 40f), 35f);
            Assert.AreEqual(-1f, FallSpeedAfterAStep(-0.1f, 0.9f), 1e-3f, "onto the slope, a whole metre in one step");
        }

        [Test]
        public void AJump_IsNotHeldDown()
        {
            Ground(Vector3.zero, new Vector3(20f, 2f, 20f));
            Stand(0f, Skin, 0f);
            model.VerticalVelocity = 5f;
            movement.BeginStep(true);
            movement.ApplyGravity(0.1f);
            Assert.AreEqual(4f, model.VerticalVelocity, 1e-3f, "only gravity slows it");
        }

        [Test]
        public void HoldingOnToAWall_NothingPullsItDown()
        {
            model.Climb(1f);
            Stand(0f, 3f, 0f);
            model.VerticalVelocity = 0f;
            movement.BeginStep(true);
            movement.ApplyGravity(0.1f);
            Assert.AreEqual(0f, model.VerticalVelocity);
            Assert.IsTrue(model.IsClimbing);
            model.SuspendGravity = false;
            Assert.IsFalse(model.IsClimbing, "letting go ends the climb");
            movement.ApplyGravity(0.1f);
            Assert.Less(model.VerticalVelocity, 0f);
        }
    }
}
#endif
