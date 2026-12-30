#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace CombatSystem.Tests
{
    /// <summary>
    /// Which body part a hit lands on (<see cref="BodyPartController.Locate"/>): a struck hitbox, a blow the character's
    /// capsule stopped before the body, an aimed attack, broad and exact part names, and simple profiles.
    /// Window ▸ General ▸ Test Runner ▸ EditMode.
    /// </summary>
    public class HitLocationTests
    {
        // 2 m tall, half a metre wide (a Combat Entity's measures before it has a body), facing +z: its right is +x.
        private static readonly Vector3 Origin = new Vector3(100f, 50f, 100f);
        private const float BodyRadius = 0.5f;

        private readonly List<Object> created = new List<Object>();
        private BodyPartController body;

        private T Track<T>(T obj) where T : Object
        {
            created.Add(obj);
            return obj;
        }

        [TearDown]
        public void Cleanup()
        {
            foreach (Object o in created)
                if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        private void Character(BodyPartProfile profile)
        {
            var go = Track(new GameObject("Struck"));
            go.transform.position = Origin;
            go.AddComponent<CombatEntity>();
            body = go.AddComponent<BodyPartController>();
            body.Profile = profile;
            // Edit Mode does not start it.
            typeof(BodyPartController).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(body, null);
        }

        private BodyPartHitbox Hitbox(string part, float x, float y, float radius)
        {
            var go = new GameObject("Hitbox_" + part);
            go.transform.SetParent(body.transform, false);
            go.transform.localPosition = new Vector3(x, y, 0f);
            go.AddComponent<SphereCollider>().radius = radius;
            var hitbox = go.AddComponent<BodyPartHitbox>();
            hitbox.part = part;
            body.RegisterHitbox(hitbox);
            Physics.SyncTransforms();
            return hitbox;
        }

        private static BodyPartProfile Simple()
        {
            var p = ScriptableObject.CreateInstance<BodyPartProfile>();
            p.parts = new List<BodyPartDefinition>
            {
                new BodyPartDefinition { name = "Head", heightRange = new Vector2(0.86f, 1f) },
                new BodyPartDefinition { name = "Torso", heightRange = new Vector2(0.45f, 0.86f) },
                new BodyPartDefinition { name = "Arms", heightRange = new Vector2(0.45f, 0.83f), side = BodySide.EitherSide },
                new BodyPartDefinition { name = "Legs", heightRange = new Vector2(0f, 0.45f) },
            };
            p.defaultPart = "Torso";
            return p;
        }

        private static DamageInfo Blow(float x, float y, float z, Vector3 direction, Collider struck = null) => new DamageInfo
        {
            amount = 10f, delivery = DamageDelivery.Melee, point = Origin + new Vector3(x, y, z), direction = direction, hitCollider = struck,
        };

        // ------------------------------------------------------------------ names
        [Test]
        public void Names_FindTheirOwnPart_AndSegmentsThePartThatHoldsThem()
        {
            BodyPartProfile detailed = Track(BodyPartProfile.CreateHumanoid()), simple = Track(Simple());
            Assert.AreEqual("LeftForearm", detailed.FindNamed("leftforearm").name);
            Assert.IsNull(detailed.FindNamed("Arms"), "only an alias there: not a part of its own");
            Assert.AreEqual("Arms", simple.FindNamed("Arms").name);
            foreach ((string segment, string part) in new[]
                     { ("Neck", "Head"), ("UpperTorso", "Torso"), ("Groin", "Torso"), ("LeftUpperArm", "Arms"), ("RightHand", "Arms"), ("LeftThigh", "Legs"), ("RightFoot", "Legs") })
                Assert.AreEqual(part, simple.FindHolding(segment)?.name, segment);
        }

        // ------------------------------------------------------------------ a struck hitbox
        [Test]
        public void AStruckHitbox_IsWhereTheHitLands()
        {
            Character(Track(BodyPartProfile.CreateHumanoid()));
            foreach (string part in new[] { "Head", "Neck", "LeftForearm", "RightForearm", "RightHand", "LeftShin", "RightFoot" })
            {
                // Raised over the head: the height says nothing, the hitbox does.
                BodyPartHitbox h = Hitbox(part, 0f, 1.9f, 0.05f);
                Assert.AreEqual(part, body.Locate(Blow(0f, 1.9f, 0.05f, Vector3.back, h.Collider)).name);
                h.Collider.enabled = false;
            }
        }

        [Test]
        public void ABroadlyNamedHitbox_IsTheSegmentWhereItWasStruck_OnItsSide()
        {
            Character(Track(BodyPartProfile.CreateHumanoid()));
            BodyPartHitbox right = Hitbox("Arms", 0.45f, 1.1f, 0.08f), left = Hitbox("Arms", -0.45f, 1.1f, 0.08f);
            Assert.AreEqual("RightForearm", body.Locate(Blow(0.45f, 1.1f, 0.08f, Vector3.back, right.Collider)).name);
            Assert.AreEqual("LeftForearm", body.Locate(Blow(-0.45f, 1.1f, 0.08f, Vector3.back, left.Collider)).name, "not the first arm listed");
        }

        [Test]
        public void ASimpleProfile_TakesHitboxesOfSegments()
        {
            Character(Track(Simple()));
            Assert.AreEqual("Arms", body.Locate(Blow(0.45f, 1.1f, 0.08f, Vector3.back, Hitbox("RightForearm", 0.45f, 1.1f, 0.08f).Collider)).name);
            Assert.AreEqual("Legs", body.Locate(Blow(0.1f, 0.1f, 0.08f, Vector3.back, Hitbox("RightFoot", 0.1f, 0.1f, 0.08f).Collider)).name);
            Assert.AreEqual("Head", body.Locate(Blow(0f, 1.65f, 0.08f, Vector3.back, Hitbox("Neck", 0f, 1.65f, 0.08f).Collider)).name);
        }

        // ------------------------------------------------------------------ a blow stopped by the capsule
        [Test]
        public void ABlowStoppedByTheCapsule_GoesOnIntoTheBody()
        {
            Character(Track(BodyPartProfile.CreateHumanoid()));
            Hitbox("UpperTorso", 0f, 1.4f, 0.18f);
            Hitbox("LeftUpperArm", -0.3f, 1.35f, 0.07f);
            Hitbox("RightUpperArm", 0.3f, 1.35f, 0.07f);
            Hitbox("LeftShin", -0.12f, 0.5f, 0.07f);
            Hitbox("RightShin", 0.12f, 0.5f, 0.07f);

            Assert.AreEqual("UpperTorso", body.Locate(Blow(0f, 1.4f, BodyRadius, Vector3.back)).name, "from the front");
            Assert.AreEqual("LeftUpperArm", body.Locate(Blow(-BodyRadius, 1.38f, 0f, Vector3.right)).name, "from the left: the arm is in the way");
            Assert.AreEqual("RightUpperArm", body.Locate(Blow(0.3f, 1.38f, 0.4f, Vector3.back)).name);
            Assert.AreEqual("LeftShin", body.Locate(Blow(-0.12f, 0.5f, 0.48f, Vector3.back)).name, "the shin stands far inside the capsule");
            Assert.AreEqual("RightShin", body.Locate(Blow(0.12f, 0.5f, 0.48f, Vector3.back)).name);
            Assert.AreEqual("RightShin", body.Locate(Blow(0.25f, 0.5f, 0.43f, Vector3.back)).name, "a near miss of a few centimetres");
            Assert.AreEqual("RightShin", body.Locate(Blow(BodyRadius, 0.8f, 0f, new Vector3(-0.38f, -0.3f, 0f))).name, "aimed down at it");
        }

        [Test]
        public void ABlowPastEveryHitbox_IsLocatedByItsHeight()
        {
            Character(Track(BodyPartProfile.CreateHumanoid()));
            Hitbox("Head", 0f, 1.85f, 0.12f);
            Assert.AreEqual(body.Profile.Locate(0.6f, 0f).name, body.Locate(Blow(0f, 1.2f, BodyRadius, Vector3.back)).name);
            Assert.AreEqual(body.Profile.Locate(0.6f, 0f).name, body.Locate(Blow(0f, 1.2f, BodyRadius, Vector3.zero)).name, "no direction known");
        }

        // ------------------------------------------------------------------ aimed attacks
        [Test]
        public void AnAttackAimedAtTheLegs_HitsTheLegAndTheHalfOfItThatItReached()
        {
            Character(Track(BodyPartProfile.CreateHumanoid()));
            string At(float x, float y)
            {
                DamageInfo sweep = Blow(x, y, 0.4f, Vector3.back);
                sweep.aimedBodyPart = "Legs";
                return body.Locate(sweep).name;
            }
            Assert.AreEqual("RightShin", At(0.2f, 0.4f));
            Assert.AreEqual("LeftShin", At(-0.2f, 0.4f));
            Assert.AreEqual("RightThigh", At(0.2f, 0.75f));
            Assert.AreEqual("LeftFoot", At(-0.2f, 0.02f));
            StringAssert.EndsWith("Thigh", At(0.2f, 1.9f), "however high the swing went");
        }

        [Test]
        public void WithoutAPlace_TheDefaultPartTakesIt()
        {
            Character(Track(BodyPartProfile.CreateHumanoid()));
            Hitbox("Head", 0f, 1.85f, 0.12f);
            BodyPartDefinition standard = body.Profile.Default;
            Assert.AreSame(standard, body.Locate(new DamageInfo { amount = 5f, delivery = DamageDelivery.Melee }), "no point");
            DamageInfo poison = Blow(0f, 1.85f, 0.1f, Vector3.back);
            poison.isPeriodic = true;
            Assert.AreSame(standard, body.Locate(poison), "damage over time");
        }
    }
}
#endif
