#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobSystem.Tests
{
    /// <summary>
    /// Edit Mode tests (Window ▸ General ▸ Test Runner) of the creature collection (Characters/Mob/Creatures): every prefab is a
    /// complete mob whose every body part can be hit, hurt and harvested on its own; fewer triangles are drawn far away and
    /// behind things; what is cut off is missing from the carcass; every special attack is a valid ability.
    /// </summary>
    public class CreatureTests
    {
        private const int Collection = 170;

        private static InjurySettings Rules()
        {
            var s = ScriptableObject.CreateInstance<InjurySettings>();
            InjuryDefaults.Fill(s);
            return s;
        }

        private static HarvestAnatomyData Anatomy(string id) => HarvestDefaults.Anatomies().First(a => a.id == id);

        // ------------------------------------------------------------------ seen and hidden
        [Test]
        public void Hidden_OnlyWhenNoPointWasSeenForAWhile()
        {
            var sight = new CreatureSight();
            sight.Reset(4);
            Assert.AreEqual(1f, sight.Share, "nothing is known yet: it counts as seen");
            for (int i = 0; i < 4; i++) sight.Look(false);
            Assert.AreEqual(0f, sight.Share);
            Assert.IsFalse(sight.Hidden(0.25f), "only just: passing a tree changes nothing");
            sight.Wait(0.2f);
            Assert.IsFalse(sight.Hidden(0.25f));
            sight.Wait(0.1f);
            Assert.IsTrue(sight.Hidden(0.25f));
            sight.Look(true);
            Assert.IsFalse(sight.Hidden(0.25f), "one point in view brings it back at once");
            Assert.AreEqual(0.25f, sight.Share, 1e-4f);
        }

        [Test]
        public void Levels_GetCoarserWithDistance_AndBehindThings()
        {
            float[] heights = { 0.9f, 0.42f, 0.17f, 0.02f };
            Assert.AreEqual(0, CreatureSight.LevelFor(1.4f, heights));
            Assert.AreEqual(1, CreatureSight.LevelFor(0.5f, heights));
            Assert.AreEqual(3, CreatureSight.LevelFor(0.05f, heights));
            Assert.AreEqual(-1, CreatureSight.LevelFor(0.01f, heights), "too small to be drawn");
            Assert.AreEqual(-1, CreatureSight.Choose(0, 4, false, 1f, 0.34f), "in the open the LOD Group decides");
            Assert.AreEqual(3, CreatureSight.Choose(0, 4, true, 0f, 0.34f), "hidden: the coarsest");
            Assert.AreEqual(2, CreatureSight.Choose(1, 4, false, 0.2f, 0.34f), "mostly covered: one coarser");
            Assert.AreEqual(-1, CreatureSight.Choose(3, 4, true, 0f, 0.34f), "nothing coarser is left");
        }

        // ------------------------------------------------------------------ the ground
        [Test]
        public void Footing_FollowsTheSlope_ButNoFurtherThanItMay()
        {
            CreatureFooting.Slope(0f, 0f, 0f, 0f, 1f, 1f, 0.3f, 35f, out float pitch, out float roll, out float lift);
            Assert.AreEqual(0f, pitch, 1e-4f);
            Assert.AreEqual(0f, roll, 1e-4f);
            Assert.AreEqual(0f, lift, 1e-4f);
            CreatureFooting.Slope(0.5f, -0.5f, 0f, 0f, 1f, 1f, 0.3f, 35f, out pitch, out roll, out lift);
            Assert.AreEqual(Mathf.Atan2(1f, 2f) * Mathf.Rad2Deg, pitch, 0.01f, "uphill: its nose goes up");
            CreatureFooting.Slope(5f, -5f, 0f, 0f, 1f, 1f, 0.3f, 35f, out pitch, out roll, out lift);
            Assert.AreEqual(35f, pitch, 1e-3f);
        }

        // ------------------------------------------------------------------ the body
        [Test]
        public void EveryRegionIsAPartOfItsOwn_AndLegsAreLegs()
        {
            InjurySettings rules = Rules();
            try
            {
                HarvestAnatomyData griffin = Anatomy("griffin");
                List<InjuryBodyPart> parts = CreatureBody.Parts(griffin, rules, 380f, 0.3f, null);
                Assert.AreEqual(griffin.regions.Count, parts.Count);
                Assert.AreEqual(parts.Count, parts.Select(p => p.id).Distinct().Count());
                Assert.AreEqual(4, parts.Count(p => p.kind == BodyPartKind.Leg));
                Assert.AreEqual(2, parts.Count(p => p.id.Contains("Wing")));
                Assert.IsTrue(parts.All(p => !p.limbLoss.canBeLost), "nothing comes off without bones to hide");
                var wing = new CreatureBody.Limb { part = "LeftWing", bones = new List<string> { "Wing2_L" } };
                parts = CreatureBody.Parts(griffin, rules, 380f, 0.3f, new[] { wing });
                Assert.AreEqual("LeftWing", parts.Single(p => p.limbLoss.canBeLost).id);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rules);
            }
        }

        [Test]
        public void ASnakesTrunk_IsNotTheWholeBody()
        {
            InjurySettings rules = Rules();
            try
            {
                List<InjuryBodyPart> parts = CreatureBody.Parts(Anatomy("giant_serpent"), rules, 190f, 0.3f, null);
                InjuryBodyPart whole = rules.FindWholeBody();
                Assert.IsNotNull(whole);
                Assert.IsFalse(parts.Any(p => string.Equals(p.id, whole.id, StringComparison.OrdinalIgnoreCase)));
                InjuryBodyPart trunk = parts.Single(p => p.id == CreatureBody.Trunk);
                Assert.IsTrue(trunk.ReceivesHitsOfExactly(new BodyPartDefinition { name = "Body" }), "a hit on its trunk still hurts the trunk");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rules);
            }
        }

        [Test]
        public void WhatHangsOnALimb_GoesWithIt()
        {
            InjurySettings rules = Rules();
            try
            {
                HarvestAnatomyData armed = Anatomy("armed_skeleton");
                var arm = new CreatureBody.Limb { part = "LeftArm", bones = new List<string> { "UpperArm_L" } };
                rules.bodyParts = CreatureBody.Parts(armed, rules, 90f, 0.3f, new[] { arm }, new Dictionary<string, string> { { "Shield", "LeftArm" } });
                InjuryBodyPart left = rules.bodyParts.Single(p => p.id == "LeftArm");
                Assert.AreEqual(BodyPartKind.Arm, left.kind);
                Assert.IsTrue(left.limbLoss.canBeLost);
                var with = new List<InjuryBodyPart>();
                rules.CollectAttached(left, with);
                Assert.AreEqual("Shield", with.Single().id);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rules);
            }
        }

        [Test]
        public void TwoHeads_AreTwoParts()
        {
            InjurySettings rules = Rules();
            try
            {
                List<InjuryBodyPart> parts = CreatureBody.Parts(Anatomy("twin_skeleton"), rules, 170f, 0.3f, null);
                CollectionAssert.AreEquivalent(new[] { "LeftHead", "RightHead" }, parts.Where(p => p.kind == BodyPartKind.Head).Select(p => p.id));
                Assert.AreEqual(2, parts.Count(p => p.kind == BodyPartKind.Leg));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rules);
            }
        }

        [Test]
        public void EveryMonstersAnatomy_IsValid()
        {
            foreach (HarvestAnatomyData monster in HarvestDefaults.Monsters().Concat(HarvestDefaults.Bestiary()))
            {
                HarvestAnatomyData built = Anatomy(monster.id);
                Assert.AreEqual(monster.regions.Count, built.regions.Count, monster.id + " is among the built-in creatures");
                Assert.AreEqual(built.regions.Count, built.regions.Select(HarvestBodyParts.PartName).Distinct().Count(), monster.id + ": every region is a part of its own");
                Assert.IsNotEmpty(built.materials, monster.id);
                Assert.IsNotEmpty(built.mobTypes, monster.id);
            }
        }

        [Test]
        public void EveryMobType_BelongsToOneAnatomy()
        {
            var of = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (HarvestAnatomyData creature in HarvestDefaults.Anatomies())
                foreach (string type in creature.mobTypes)
                {
                    Assert.IsFalse(of.TryGetValue(type, out string other), $"{type} is both {other} and {creature.id}");
                    of[type] = creature.id;
                }
        }

        [Test]
        public void EveryHideThatIsTanned_FitsTheTannery()
        {
            CraftContent content = CraftDefaults.Content();
            content.hides.AddRange(HarvestCraftHides.All());
            CraftRules rules = CraftRules.Compile(new CraftSimulationSettings(), content);
            foreach (HarvestAnatomyData creature in HarvestDefaults.Creatures().Concat(HarvestDefaults.Monsters()).Concat(HarvestDefaults.Bestiary()))
                foreach (HarvestMaterial hide in creature.materials.Where(m => !string.IsNullOrWhiteSpace(m.craftHide)))
                {
                    CraftHideDefinition tanned = rules.Hide(hide.craftHide);
                    Assert.IsNotNull(tanned, $"{creature.id}/{hide.id}: the tannery knows no '{hide.craftHide}'");
                    Assert.AreEqual(new Vector2Int(tanned.height, tanned.width), new Vector2Int(creature.peltSize.x, creature.peltSize.y), $"{creature.id}/{hide.id}: as large as the {tanned.id} hide");
                }
        }

        [Test]
        public void WhatIsCutOff_IsMissingFromTheCarcass_AndNothingElse()
        {
            HarvestAnatomyData griffin = Anatomy("griffin");
            HarvestCondition whole = HarvestCondition.Create(griffin, 7), cut = HarvestCondition.Create(griffin, 7);
            CreatureBody.Remove(cut, griffin, "LeftWing");
            int wing = griffin.regions.FindIndex(r => HarvestBodyParts.PartName(r) == "LeftWing");
            Assert.GreaterOrEqual(wing, 0);
            Assert.AreEqual(0f, cut.regions[wing].meat);
            Assert.AreEqual(0f, cut.regions[wing].bone);
            Assert.IsTrue(cut.units.Where(u => u.region == wing).All(u => u.taken));
            for (int i = 0; i < griffin.regions.Count; i++)
                if (i != wing)
                {
                    Assert.AreEqual(whole.regions[i].meat, cut.regions[i].meat, griffin.regions[i].id);
                    Assert.AreEqual(whole.regions[i].bone, cut.regions[i].bone, griffin.regions[i].id);
                }
            Assert.AreEqual(whole.units.Count(u => u.region != wing && u.taken), cut.units.Count(u => u.region != wing && u.taken));
        }

        // ------------------------------------------------------------------ special attacks
        /// <summary>What calls, hardens or cheers on instead of striking.</summary>
        private static readonly CreatureSpecial[] Harmless = { CreatureSpecial.WarCry, CreatureSpecial.Summon, CreatureSpecial.StoneSkin };

        [Test]
        public void EverySpecialAttack_IsAValidAbility([Values] CreatureSpecial kind)
        {
            if (kind == CreatureSpecial.None)
                return;
            var somebody = new GameObject("Somebody to call");
            AbilityDefinition d = CreatureSpecialAttack.Create(kind, 30f, 4f, 10f, 6f, null, null, somebody);
            try
            {
                var errors = new List<string>();
                d.Validate(errors, new List<string>());
                Assert.IsEmpty(errors, string.Join("\n", errors));
                Assert.AreEqual(CreatureSpecialAttack.Trigger, d.presentation.castTrigger);
                Assert.IsNotEmpty(d.actions);
                if (!Harmless.Contains(kind))
                    Assert.Greater(d.actions.Sum(a => a.EstimateDamage(AbilityStats.Identity)), 0f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(somebody);
                UnityEngine.Object.DestroyImmediate(d);
            }
        }

        [Test]
        public void ASpecialAttack_CanBeMadeOfAnotherElement()
        {
            foreach (CreatureSpecial kind in new[] { CreatureSpecial.SoulBolt, CreatureSpecial.SwordWave, CreatureSpecial.ShadowStep })
            {
                AbilityDefinition usual = CreatureSpecialAttack.MadeOf(ElementType.None, CreatureSpecialAttack.Create(kind, 30f, 8f, 10f, 6f));
                AbilityDefinition wind = CreatureSpecialAttack.MadeOf(ElementType.Wind, CreatureSpecialAttack.Create(kind, 30f, 8f, 10f, 6f));
                try
                {
                    Assert.IsFalse(Elements(usual).Contains(ElementType.Wind), kind.ToString());
                    Assert.IsTrue(Elements(wind).Contains(ElementType.Wind), kind.ToString());
                    Assert.IsFalse(Elements(wind).Any(e => e != ElementType.Wind && e != ElementType.None), kind.ToString());
                    Assert.AreEqual(usual.actions.Sum(a => a.EstimateDamage(AbilityStats.Identity)), wind.actions.Sum(a => a.EstimateDamage(AbilityStats.Identity)), 1e-3f);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(usual);
                    UnityEngine.Object.DestroyImmediate(wind);
                }
            }
        }

        private static List<ElementType> Elements(AbilityDefinition d)
        {
            var all = new List<ElementType>();
            foreach (CastAction action in d.actions)
                foreach (System.Reflection.FieldInfo f in action.GetType().GetFields().Where(f => f.FieldType == typeof(HitSettings)))
                    all.AddRange(((HitSettings)f.GetValue(action)).effects.OfType<DamageEffect>().Select(e => e.element));
            return all;
        }

        [Test]
        public void AWarCry_MakesItStronger_ForAWhile()
        {
            var go = new GameObject("Creature");
            try
            {
                var body = go.AddComponent<CreatureBody>();
                Assert.IsFalse(body.Rallied);
                float before = ((IDamageDealtModifier)body).ModifyDamageDealt(new DamageInfo { amount = 10f }, 10f);
                body.Rally(0.3f, 0.2f, 5f);
                Assert.IsTrue(body.Rallied);
                Assert.AreEqual(before * 1.3f, ((IDamageDealtModifier)body).ModifyDamageDealt(new DamageInfo { amount = 10f }, 10f), 1e-3f);
                body.Rally(0.1f, 0.1f, 5f);
                Assert.AreEqual(before * 1.3f, ((IDamageDealtModifier)body).ModifyDamageDealt(new DamageInfo { amount = 10f }, 10f), 1e-3f, "a weaker cry takes nothing away");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ------------------------------------------------------------------ things that grow
        [Test]
        public void Roots_ComeUp_Stand_AndSinkBack()
        {
            Assert.Less(CreatureProp.Size(0f, 0.2f, 1.5f).y, 0.01f);
            Assert.AreEqual(1f, CreatureProp.Size(1f, 0.2f, 1.5f).y, 1e-3f);
            Assert.Less(CreatureProp.Size(2.2f, 0.2f, 1.5f).y, 0.01f);
            Assert.Greater(CreatureProp.Size(0f, 0.2f, 1.5f).y, 0f, "never turned inside out");
        }

        // ------------------------------------------------------------------ the prefabs
        [Test]
        public void TheCollection_IsComplete()
        {
            List<GameObject> prefabs = CreatureTools.Prefabs();
            Assert.AreEqual(Collection, prefabs.Count, string.Join(", ", prefabs.Select(p => p.name)));
            foreach (CreatureDrawStyle style in Enum.GetValues(typeof(CreatureDrawStyle)))
                Assert.AreEqual(style, CreatureStyles.StyleOf(CreatureStyles.MaterialOf(style)), $"the material of {style}");
        }

        [Test]
        public void EveryPrefab_IsAMobTheValidatorAccepts()
        {
            foreach (GameObject prefab in CreatureTools.Prefabs())
            {
                string errors = string.Join("; ", MobSetupValidator.Check(prefab).Where(i => i.severity == MobSetupValidator.Severity.Error).Select(i => i.message));
                Assert.IsEmpty(errors, prefab.name + ": " + errors);
            }
        }

        [Test]
        public void EveryPrefab_ShowsItsSpecialAttack_AndItsAnimatorCanPlayIt()
        {
            foreach (GameObject prefab in CreatureTools.Prefabs())
            {
                var animator = prefab.GetComponentInChildren<Animator>(true).runtimeAnimatorController as UnityEditor.Animations.AnimatorController;
                Assert.IsNotNull(animator, prefab.name + " has no animator controller");
                var triggers = new HashSet<string>(animator.parameters.Select(p => p.name));
                var special = prefab.GetComponent<CreatureSpecialAttack>();
                if (special != null && special.Kind != CreatureSpecial.None)
                    Assert.IsTrue(triggers.Contains(CreatureSpecialAttack.Trigger), prefab.name + ": no animation for " + special.Kind);
                // Two legs that can be cut off, and arms to pull itself along with: it must be able to crawl.
                List<string> limbs = prefab.GetComponent<CreatureBody>().Limbs.Select(l => l.part).ToList();
                if (limbs.Count(l => l.EndsWith("Leg", StringComparison.Ordinal)) == 2 && limbs.Any(l => l.EndsWith("Arm", StringComparison.Ordinal)))
                    Assert.IsTrue(triggers.Contains("Crawling"), prefab.name + " can not crawl");
            }
        }

        [Test]
        public void EveryFurtherAttack_IsCompleteToo()
        {
            foreach (GameObject prefab in CreatureTools.Prefabs())
            {
                var special = prefab.GetComponent<CreatureSpecialAttack>();
                if (special == null)
                    continue;
                string id = new UnityEditor.SerializedObject(prefab.GetComponent<HarvestableCreature>()).FindProperty("anatomyId").stringValue;
                var parts = new HashSet<string>(Anatomy(id).regions.Select(HarvestBodyParts.PartName));
                var kinds = new HashSet<CreatureSpecial> { special.Kind };
                foreach (CreatureExtraAttack extra in special.More)
                {
                    Assert.AreNotEqual(CreatureSpecial.None, extra.kind, prefab.name);
                    Assert.IsTrue(kinds.Add(extra.kind), $"{prefab.name} has {extra.kind} twice");
                    Assert.Greater(extra.cooldown, 0f, $"{prefab.name}: {extra.kind}");
                    Assert.IsTrue(extra.needs.All(parts.Contains), $"{prefab.name}: {extra.kind} needs a part it does not have");
                    if (extra.kind == CreatureSpecial.Summon)
                        Assert.IsNotNull(extra.summons == null ? null : extra.summons.GetComponent<Mob>(), prefab.name + " calls nobody");
                }
                if (special.Kind == CreatureSpecial.Summon)
                    Assert.IsNotNull(special.Make().actions.OfType<SummonAction>().Single().prefab, prefab.name + " calls nobody");
            }
        }

        [Test]
        public void EveryPrefab_HasFourLevels_EachLighterThanTheLast()
        {
            foreach (GameObject prefab in CreatureTools.Prefabs())
            {
                LOD[] levels = prefab.GetComponentInChildren<LODGroup>(true).GetLODs();
                Assert.AreEqual(4, levels.Length, prefab.name);
                long last = long.MaxValue;
                foreach (LOD level in levels)
                {
                    var skin = (SkinnedMeshRenderer)level.renderers.Single();
                    Assert.IsNotNull(skin.sharedMesh, $"{prefab.name}: {skin.name} has no mesh (Characters ▸ Mobs ▸ Creatures ▸ Check And Repair)");
                    long triangles = skin.sharedMesh.GetIndexCount(0) / 3;
                    Assert.Less(triangles, last * 0.6, $"{prefab.name}: {skin.name}");
                    last = triangles;
                }
                Assert.Less(last, 3000, prefab.name + ": far away");
            }
        }

        [Test]
        public void EveryBodyPart_CanBeHitAndHarvested()
        {
            foreach (GameObject prefab in CreatureTools.Prefabs())
            {
                var body = prefab.GetComponent<HarvestableCreature>();
                string id = new UnityEditor.SerializedObject(body).FindProperty("anatomyId").stringValue;
                var parts = new HashSet<string>(Anatomy(id).regions.Select(HarvestBodyParts.PartName));
                var hit = new HashSet<string>();
                foreach (BodyPartHitbox box in prefab.GetComponentsInChildren<BodyPartHitbox>(true))
                {
                    Assert.IsTrue(parts.Contains(box.part), $"{prefab.name}: {box.name} is a part ({box.part}) its anatomy does not have");
                    var shape = box.GetComponent<MeshCollider>();
                    Assert.IsNotNull(shape.sharedMesh, $"{prefab.name}: {box.name} has no shape");
                    Assert.IsTrue(shape.convex, $"{prefab.name}: {box.name}");
                    hit.Add(box.part);
                }
                Assert.IsEmpty(parts.Except(hit), prefab.name + ": these parts cannot be hit");
                var bones = new HashSet<string>(prefab.GetComponentsInChildren<Transform>(true).Select(t => t.name));
                foreach (CreatureBody.Limb limb in prefab.GetComponent<CreatureBody>().Limbs)
                {
                    Assert.IsTrue(parts.Contains(limb.part), $"{prefab.name}: limb {limb.part}");
                    Assert.IsNotNull(limb.model, $"{prefab.name}: {limb.part} has no model to drop");
                    Assert.IsTrue(limb.bones.All(bones.Contains), $"{prefab.name}: {limb.part}");
                }
            }
        }
    }
}
#endif
