#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace CombatSystem.Tests
{
    /// <summary>
    /// Edit Mode tests (Window ▸ General ▸ Test Runner) of what an exploding projectile does when it lands: whoever it strikes takes
    /// the hit - once - and its blast is for everybody around.
    /// </summary>
    public class ProjectileBlastTests
    {
        /// <summary>Counts whom it reaches, and how often.</summary>
        private sealed class Tally : AbilityEffect
        {
            public readonly List<string> reached = new List<string>();
            public override void Apply(ref EffectContext ctx) => reached.Add(ctx.target.name);
        }

        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void Cleanup()
        {
            foreach (Object o in created)
                if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        private CombatEntity Someone(string name)
        {
            var go = new GameObject(name);
            created.Add(go);
            return go.AddComponent<CombatEntity>();
        }

        private static ProjectileAction Bolt(float blast, out Tally tally)
        {
            tally = new Tally();
            return new ProjectileAction { explosionRadius = blast, explodeAtEnd = true, hit = new HitSettings(TargetFilter.All, tally) { blockedByObstacles = false } };
        }

        private AbilityCastInstance Cast()
        {
            AbilityDefinition def = ScriptableObject.CreateInstance<AbilityDefinition>();
            created.Add(def);
            return new AbilityCastInstance(null, null, null, def, null, AbilityStats.Identity);
        }

        [Test]
        public void WhomeverItStrikes_IsHit_WithAndWithoutABlast([Values(0f, 2.5f)] float blast)
        {
            CombatEntity struck = Someone("Struck");
            ProjectileAction bolt = Bolt(blast, out Tally tally);
            var touched = new HashSet<CombatEntity> { struck }; // as the flight leaves it: on the list the moment it is touched
            bolt.Impact(Cast(), new Vector3(0f, 1f, 0f), Vector3.forward, struck, touched, 1f, false);
            CollectionAssert.AreEqual(new[] { "Struck" }, tally.reached, "exactly once");
            Assert.IsTrue(touched.Contains(struck));
        }

        [Test]
        public void AtTheEndOfItsFlight_NobodyIsStruck()
        {
            ProjectileAction bolt = Bolt(0f, out Tally tally);
            bolt.Impact(Cast(), new Vector3(0f, 1f, 0f), Vector3.forward, null, new HashSet<CombatEntity>(), 1f, true);
            Assert.IsEmpty(tally.reached);
        }
    }
}
#endif
