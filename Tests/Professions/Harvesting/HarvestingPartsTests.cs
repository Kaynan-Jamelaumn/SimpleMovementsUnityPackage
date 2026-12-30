#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using static HarvestBuild;

namespace HarvestingSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of "real harvesting": blood drawn at the throat into vials (more of it from a bigger body), the carcass
    /// bled by it (its meat keeps longer), the cuts a big body gives (tenderloin, brisket, cheeks, tail, trimmings), the
    /// tendons (Achilles, neck ligament), marrow and suet, and the plan of the bleeding itself. Plain rules: no scene, no assets.
    /// </summary>
    public class HarvestingPartsTests
    {
        private static HarvestToolProfile Tool(string id, float skinning, float butchering, float fine, float saw, float scraper, float pliers, float chopping) =>
            new HarvestToolProfile
            {
                id = id, displayName = id, sharpness = 1f, quality = 1f, speed = 1f,
                fit = new HarvestToolFit(skinning, butchering, fine, saw, scraper, pliers, chopping),
            };

        private static List<HarvestToolProfile> Kit() => new List<HarvestToolProfile>
        {
            Tool("skinning_knife", 1f, 0.5f, 0.4f, 0f, 0.3f, 0f, 0f),
            Tool("butcher_knife", 0.4f, 1f, 0.2f, 0f, 0.2f, 0f, 0.5f),
            Tool("lancet", 0.3f, 0f, 1f, 0f, 0f, 0f, 0f),
            Tool("bone_saw", 0f, 0f, 0f, 1f, 0f, 0f, 0.3f),
            Tool("scraper", 0.2f, 0f, 0f, 0f, 1f, 0f, 0f),
            Tool("pliers", 0f, 0f, 0f, 0f, 0f, 1f, 0f),
        };

        private static HarvestWorker Worker(bool master = true, IEnumerable<HarvestToolProfile> tools = null)
        {
            HarvestSettings s = HarvestSettings.Defaults();
            var skills = new HarvestSkillData();
            if (master)
                foreach (HarvestSkill k in Enum.GetValues(typeof(HarvestSkill)))
                    skills.AddXp(k, HarvestSkills.XpFor(s, s.maxLevel) + 1f);
            return new HarvestWorker { settings = s, skills = skills, tools = new HarvestToolbox(tools ?? Kit()), player = 1, seed = 5 };
        }

        private static HarvestCarcass Fresh(HarvestAnatomyData a, int seed = 3, bool hideOff = false)
        {
            HarvestCarcass c = HarvestCarcass.From(a, HarvestCondition.Create(a, seed));
            c.hideOff = hideOff;
            return c;
        }

        /// <summary>The result of working <paramref name="plan"/> carefully: every stage done well.</summary>
        private static HarvestTaskResult Played(HarvestPlan plan)
        {
            var r = new HarvestTaskResult { material = plan.material, units = new List<int>(plan.units) };
            foreach (HarvestStageSpec st in plan.stages)
                r.stages.Add(new HarvestStageResult { kind = st.kind, unit = st.unit, precision = 0.9f, completeness = 1f, seconds = st.minSeconds + 2f, toolFitness = st.toolFitness });
            return r;
        }

        private static List<HarvestUnit> UnitsOf(HarvestCarcass c, int material, HarvestSettings s) =>
            c.condition.units.Where(u => u.material == material && !u.taken && u.integrity >= s.destroyedBelow).ToList();

        private static readonly Rect Surface = new Rect(-1f, -1f, HarvestPlanner.Width + 2f, HarvestPlanner.Height + 2f);

        // ------------------------------------------------------------------ blood: how much, and how it is kept
        [Test]
        public void BloodVials_FollowTheBodysMass()
        {
            Assert.AreEqual(0, HarvestDefaults.BloodVials(null));
            int last = 0;
            foreach (HarvestAnatomyData a in HarvestDefaults.Anatomies().OrderBy(x => x.mass))
            {
                int v = HarvestDefaults.BloodVials(a);
                Assert.That(v, Is.InRange(0, 12), a.id);
                Assert.GreaterOrEqual(v, last, $"{a.id}: a bigger body gives no fewer vials");
                last = v;
            }
            Assert.AreEqual(0, HarvestDefaults.BloodVials(HarvestDefaults.Anatomy("rabbit")), "nothing worth drawing from a rabbit");
            Assert.AreEqual(2, HarvestDefaults.BloodVials(HarvestDefaults.Anatomy("wolf")));
            Assert.AreEqual(3, HarvestDefaults.BloodVials(HarvestDefaults.Anatomy("deer")));
            Assert.AreEqual(5, HarvestDefaults.BloodVials(HarvestDefaults.Anatomy("bear")));
            Assert.AreEqual(8, HarvestDefaults.BloodVials(HarvestDefaults.Anatomy("cow")));
        }

        [Test]
        public void EveryBuiltInBlood_IsDrawnIntoVials_BeforeItClots()
        {
            int found = 0;
            foreach (HarvestAnatomyData a in HarvestDefaults.Anatomies())
                foreach (HarvestMaterial m in a.materials.Where(x => x.kind == HarvestMaterialKind.Blood))
                {
                    found++;
                    string what = $"{a.id}/{m.id}";
                    Assert.AreEqual(HarvestMethod.Organs, m.method, what);
                    Assert.IsTrue(m.countable, $"{what}: a vial each");
                    Assert.AreEqual(HarvestDefaults.Containers.Vial, m.container, what);
                    Assert.Greater(m.takeWithin, 0f, $"{what}: it clots");
                    Assert.Less(m.takeWithin, m.spoilMinutes, $"{what}: it clots before it spoils");
                    Assert.Greater(m.sources.Sum(z => z.units), 0, what);
                }
            Assert.GreaterOrEqual(found, 10, "the four-legged bodies, the troll...");
            foreach (string id in new[] { "wolf", "deer", "bear", "cow", "hydra" })
            {
                HarvestAnatomyData a = HarvestDefaults.Anatomy(id);
                Assert.AreEqual(HarvestDefaults.BloodVials(a), a.materials[a.MaterialIndex("blood")].sources.Sum(z => z.units), $"{id}: its vials follow its size");
            }
        }

        [Test]
        public void BloodIsNotInTheCavity_ItTakesNoRoomAmongTheOrgans()
        {
            HarvestWorker w = Worker();
            HarvestAnatomyData a = HarvestDefaults.Anatomy("cow");
            HarvestCarcass c = Fresh(a, 3, true);
            HarvestPlan heart = HarvestPlanner.Plan(a, c, a.MaterialIndex("heart"), null, w);
            Assert.IsTrue(heart.Valid, heart.refusal);
            HarvestStageSpec open = heart.stages.First(st => st.title == "Open the body");
            int blood = a.MaterialIndex("blood");
            Assert.IsFalse(open.scene.Any(sh => sh.unit >= 0 && sh.unit / 1000 == blood), "eight vials are not eight organs");
        }

        // ------------------------------------------------------------------ bleeding the carcass
        [Test]
        public void DrawingMostOfTheBlood_BleedsTheCarcass_AndItsMeatKeepsLonger()
        {
            HarvestSettings s = HarvestSettings.Defaults();
            HarvestAnatomyData a = HarvestDefaults.Anatomy("bear");
            HarvestCarcass c = Fresh(a);
            int blood = a.MaterialIndex("blood");
            HarvestMaterial haunch = a.materials[a.MaterialIndex("haunch")], heart = a.materials[a.MaterialIndex("heart")];
            List<HarvestUnit> vials = UnitsOf(c, blood, s);
            Assert.GreaterOrEqual(vials.Count, 3, "a bear has several vials");

            Assert.IsFalse(c.bled);
            Assert.AreEqual(1f, c.MeatSpoilFactor(s), 1e-6f);
            Assert.IsFalse(c.CheckBled(a, s), "nothing drawn yet");
            double meatBefore = c.MinutesUntilTurning(s, haunch), heartBefore = c.MinutesUntilTurning(s, heart);
            Assert.IsFalse(double.IsInfinity(meatBefore));

            int half = (vials.Count + 1) / 2;
            for (int i = 0; i < half - 1; i++) vials[i].taken = true;
            Assert.IsFalse(c.CheckBled(a, s), "less than half is not enough");
            vials[half - 1].taken = true;
            Assert.IsTrue(c.CheckBled(a, s), "half of them is bled");
            Assert.IsTrue(c.bled);
            Assert.IsFalse(c.CheckBled(a, s), "it is said once");

            Assert.Less(s.bledSpoilFactor, 1f);
            Assert.AreEqual(s.bledSpoilFactor, c.MeatSpoilFactor(s), 1e-6f);
            Assert.AreEqual(meatBefore / s.bledSpoilFactor, c.MinutesUntilTurning(s, haunch), meatBefore * 1e-6, "the meat keeps longer by the factor");
            Assert.AreEqual(heartBefore, c.MinutesUntilTurning(s, heart), 1e-9, "organs keep their own time: only meat, fat and hide gain");
        }

        [Test]
        public void BledAndGutted_SlowTheMeatTogether_ASoiledBodyHastensIt()
        {
            HarvestSettings s = HarvestSettings.Defaults();
            HarvestAnatomyData a = HarvestDefaults.Anatomy("deer");
            HarvestCarcass plain = Fresh(a), both = Fresh(a);
            both.bled = true;
            both.gutted = true;
            Assert.AreEqual(s.bledSpoilFactor * s.guttedSpoilFactor, both.MeatSpoilFactor(s), 1e-6f);
            plain.Tick(s, 3600, 20f);
            both.Tick(s, 3600, 20f);
            Assert.AreEqual(plain.clock, both.clock, 1e-9, "organs and blood go by the plain clock");
            Assert.AreEqual(plain.meatClock * both.MeatSpoilFactor(s), both.meatClock, 1e-6, "the meat's own clock runs slower");
            both.condition.regions[0].contamination = 0.5f;
            Assert.AreEqual(s.bledSpoilFactor * s.guttedSpoilFactor * s.soiledSpoilFactor, both.MeatSpoilFactor(s), 1e-6f);
        }

        [Test]
        public void TakingTheBlood_DoesNotOpenTheBody_AndSaysThatTheCarcassIsBled()
        {
            HarvestWorker w = Worker();
            HarvestSettings s = w.settings;
            HarvestAnatomyData a = HarvestDefaults.Anatomy("bear");
            HarvestCarcass c = Fresh(a);
            int blood = a.MaterialIndex("blood");
            int vials = UnitsOf(c, blood, s).Count;
            HarvestPlan plan = HarvestPlanner.Plan(a, c, blood, null, w);
            Assert.IsTrue(plan.Valid, plan.refusal);
            HarvestOutcome o = HarvestResolver.Resolve(a, s, c, Played(plan), w.skills, 1);
            Assert.IsTrue(o.accepted, o.refusal);
            Assert.AreEqual(vials, o.Count + o.discarded, "a vial for every piece");
            Assert.AreEqual(0, UnitsOf(c, blood, s).Count, "all drawn");
            Assert.IsFalse(c.cavityOpen, "the blood is drawn at the throat: the body stays shut");
            Assert.IsFalse(c.gutted);
            Assert.IsTrue(c.bled);
            Assert.IsTrue(o.lines.Any(l => l.Contains("bled")), string.Join(" | ", o.lines));

            HarvestPlan heart = HarvestPlanner.Plan(a, c, a.MaterialIndex("heart"), null, w);
            Assert.IsTrue(heart.Valid, heart.refusal);
            Assert.AreEqual("Open the body", heart.stages[0].title, "the organs still need the body opened");
        }

        // ------------------------------------------------------------------ the plan of the bleeding
        [Test]
        public void BleedPlan_CutsTheThroat_ThenFillsEachVialByHand()
        {
            HarvestWorker w = Worker();
            HarvestAnatomyData a = HarvestDefaults.Anatomy("bear");
            HarvestCarcass c = Fresh(a);
            int blood = a.MaterialIndex("blood");
            HarvestPlan p = HarvestPlanner.Plan(a, c, blood, null, w);
            Assert.IsTrue(p.Valid, p.refusal);
            Assert.AreEqual(1 + p.units.Count, p.stages.Count, "the cut, then a stage for each vial");
            Assert.AreEqual(HarvestStageKind.Trace, p.stages[0].kind);
            StringAssert.Contains("throat", p.stages[0].title.ToLowerInvariant());
            Assert.IsFalse(p.stages.Any(st => st.title == "Open the body"), "the body stays shut");
            Assert.AreEqual(p.units, p.stages.Skip(1).Select(st => st.unit).ToList(), "a vial stage for each piece, in order");
            foreach (HarvestStageSpec fill in p.stages.Skip(1))
            {
                Assert.AreEqual(HarvestStageKind.Steady, fill.kind);
                Assert.AreEqual(1, fill.targets.Count, "one mark: under the flow");
                Assert.IsEmpty(fill.hazards, "nothing is cut: a vial is held, not a knife");
                Assert.GreaterOrEqual(fill.toolFitness, 0.99f, "hands fill a vial as well as anything");
                Assert.Greater(fill.minSeconds, 0f);
            }

            // The cut crosses the neck.
            Rect r = HarvestPlanner.Fit(HarvestDiagram.Aspect(a.plan), HarvestPlanner.WorkArea);
            Rect neck = HarvestDiagram.Bounds(HarvestDiagram.RegionShape(a, a.Region("neck")).Select(poly => HarvestPlanner.Map(poly, r).ToArray()));
            HarvestPath cut = p.stages[0].paths[0];
            Assert.Greater(cut.Length, 55f);
            Vector2 mid = (cut.points[0] + cut.points[cut.points.Count - 1]) * 0.5f;
            Assert.IsTrue(new Rect(neck.x - 6f, neck.y - 6f, neck.width + 12f, neck.height + 12f).Contains(mid), "the middle of the cut is on the neck");
            Assert.IsTrue(cut.zones.Any(z => z.kind == HarvestZoneKind.Fiddly), "slow over the great vessels");
        }

        [Test]
        public void BleedPlan_NeedsABlade_ButNoToolForTheVials()
        {
            HarvestAnatomyData a = HarvestDefaults.Anatomy("deer");
            HarvestCarcass c = Fresh(a);
            int blood = a.MaterialIndex("blood");
            HarvestPlan bare = HarvestPlanner.Plan(a, c, blood, null, Worker(false, new HarvestToolProfile[0]));
            Assert.IsFalse(bare.Valid, "no blade, no throat to cut");
            StringAssert.Contains("tool", bare.refusal);
            HarvestPlan armed = HarvestPlanner.Plan(a, c, blood, null, Worker(false));
            Assert.IsTrue(armed.Valid, armed.refusal);
        }

        [Test]
        public void BleedPlan_TheThroatIsOpenOnceTheFirstVialIsFilled()
        {
            HarvestWorker w = Worker();
            HarvestAnatomyData a = HarvestDefaults.Anatomy("bear");
            HarvestCarcass c = Fresh(a);
            int blood = a.MaterialIndex("blood");
            HarvestPlan first = HarvestPlanner.Plan(a, c, blood, new List<int> { UnitsOf(c, blood, w.settings)[0].index }, w);
            Assert.AreEqual(2, first.stages.Count, "the cut and one vial");
            HarvestOutcome o = HarvestResolver.Resolve(a, w.settings, c, Played(first), w.skills, 1);
            Assert.IsTrue(o.accepted, o.refusal);
            HarvestPlan rest = HarvestPlanner.Plan(a, c, blood, null, w);
            Assert.IsTrue(rest.Valid, rest.refusal);
            Assert.IsTrue(rest.stages.All(st => st.kind == HarvestStageKind.Steady), "the later vials go straight under the flow");
            Assert.AreEqual(UnitsOf(c, blood, w.settings).Count, rest.stages.Count);
        }

        [Test]
        public void BleedPlan_CutsAcrossTheNeck_OrAcrossTheBloodsRegionWhereThereIsNone()
        {
            HarvestWorker w = Worker();
            // A turtle: a long level neck, cut top to bottom. A slime: no neck at all, so across the body.
            foreach ((string id, string region) in new[] { ("giant_turtle", "shell"), ("slime", "body"), ("troll", "chest"), ("eagle", "breast") })
            {
                HarvestAnatomyData a = HarvestDefaults.Anatomy(id);
                if (a.MaterialIndex("blood") < 0)
                    a.materials.Add(Material("blood", "Blood", HarvestMaterialKind.Blood, HarvestMethod.Organs, "gland").From(region, 3).Count().Hard(0.35f).Spoils(20f).TakeWithin(10f)
                        .Container(HarvestDefaults.Containers.Vial).Tint(new Color(0.5f, 0.05f, 0.08f)));
                HarvestCarcass c = Fresh(a, 3, true);
                HarvestPlan p = HarvestPlanner.Plan(a, c, a.MaterialIndex("blood"), null, w);
                Assert.IsTrue(p.Valid, $"{id}: {p.refusal}");
                Assert.AreEqual(HarvestStageKind.Trace, p.stages[0].kind, id);
                HarvestPath cut = p.stages[0].paths[0];
                Assert.Greater(cut.Length, 55f, id);
                foreach (HarvestStageSpec st in p.stages)
                {
                    IEnumerable<Vector2> pts = st.scene.SelectMany(sh => sh.points).Concat(st.paths.SelectMany(x => x.points)).Concat(st.targets.Select(t => t.at));
                    foreach (Vector2 pt in pts)
                        Assert.IsTrue(Surface.Contains(pt), $"{id} '{st.title}': ({pt.x:0}, {pt.y:0}) is off the work surface");
                }
            }
        }

        // ------------------------------------------------------------------ the cuts a big body gives
        [Test]
        public void BiggerBodies_GiveMoreCuts()
        {
            string[] extra = { "tenderloin", "brisket", "cheeks", "tail_meat", "trimmings" };
            int last = 0;
            foreach (HarvestAnatomyData a in HarvestDefaults.Anatomies().Where(x => x.MaterialIndex("haunch") >= 0).OrderBy(x => x.mass))
            {
                int n = extra.Count(id => a.MaterialIndex(id) >= 0);
                Assert.GreaterOrEqual(n, last, $"{a.id} ({a.mass} kg): a bigger body gives no fewer cuts");
                last = n;
            }
            foreach (string id in new[] { "bear", "deer", "cow", "horse", "pig" })
                foreach (string cut in extra)
                    Assert.GreaterOrEqual(HarvestDefaults.Anatomy(id).MaterialIndex(cut), 0, $"{id}/{cut}");
            foreach (string cut in extra)
                Assert.Less(HarvestDefaults.Anatomy("rabbit").MaterialIndex(cut), 0, $"a rabbit has no {cut}");
        }

        [Test]
        public void TheTenderloinAndTheSuet_LieInsideTheBody_SoItIsOpenedFirst()
        {
            HarvestWorker w = Worker();
            HarvestAnatomyData a = HarvestDefaults.Anatomy("bear");
            HarvestCarcass c = Fresh(a, 3, true);
            foreach (string id in new[] { "tenderloin", "suet" })
            {
                int m = a.MaterialIndex(id);
                Assert.AreEqual(HarvestAvailability.Blocked, c.Availability(a, w.settings, m, w.skills, 1, out string why), id);
                StringAssert.Contains("Open the body", why, id);
            }
            c.cavityOpen = true;
            foreach (string id in new[] { "tenderloin", "suet" })
            {
                HarvestAvailability av = c.Availability(a, w.settings, a.MaterialIndex(id), w.skills, 1, out string why);
                Assert.AreEqual(HarvestAvailability.Available, av, $"{id}: {why}");
                Assert.IsTrue(HarvestPlanner.Plan(a, c, a.MaterialIndex(id), null, w).Valid, id);
            }
        }

        [Test]
        public void Trimmings_AreWhatIsLeftOnceTheMainCutsAreOff()
        {
            HarvestWorker w = Worker();
            HarvestAnatomyData a = HarvestDefaults.Anatomy("deer");
            HarvestCarcass c = Fresh(a, 3, true);
            int trimmings = a.MaterialIndex("trimmings");
            Assert.AreEqual(HarvestAvailability.Blocked, c.Availability(a, w.settings, trimmings, w.skills, 1, out _), "the haunch, backstrap and shoulder first");
            foreach (string id in new[] { "haunch", "backstrap" })
                c.taken.Add(new HarvestTaken { material = a.MaterialIndex(id), share = 1f });
            Assert.AreEqual(HarvestAvailability.Blocked, c.Availability(a, w.settings, trimmings, w.skills, 1, out _), "and the shoulder");
            c.taken.Add(new HarvestTaken { material = a.MaterialIndex("shoulder"), share = 1f });
            Assert.AreEqual(HarvestAvailability.Available, c.Availability(a, w.settings, trimmings, w.skills, 1, out string why), why);
        }

        // ------------------------------------------------------------------ tendons, marrow
        [Test]
        public void TheAchillesTendonAndTheNeckLigament_AreTendonsOfTheirOwn()
        {
            foreach (HarvestAnatomyData a in HarvestDefaults.Anatomies().Where(x => x.MaterialIndex("leg_sinew") >= 0))
            {
                HarvestMaterial achilles = a.materials[a.MaterialIndex("achilles")], ligament = a.materials[a.MaterialIndex("neck_ligament")];
                Assert.AreEqual(HarvestMaterialKind.Tendon, achilles.kind, a.id);
                Assert.AreEqual(HarvestMethod.Tendons, achilles.method, a.id);
                Assert.AreEqual(2, achilles.sources.Sum(z => z.units), $"{a.id}: one off each hind leg");
                Assert.AreEqual(1, ligament.sources.Sum(z => z.units), $"{a.id}: one along the neck");
                Assert.Greater(achilles.value, a.materials[a.MaterialIndex("leg_sinew")].value, $"{a.id}: the strongest tendon is worth the most");
            }
            HarvestWorker w = Worker();
            HarvestAnatomyData deer = HarvestDefaults.Anatomy("deer");
            HarvestCarcass c = Fresh(deer, 3, true);
            foreach (string id in new[] { "achilles", "neck_ligament" })
            {
                HarvestPlan p = HarvestPlanner.Plan(deer, c, deer.MaterialIndex(id), null, w);
                Assert.IsTrue(p.Valid, $"{id}: {p.refusal}");
                Assert.AreEqual(new[] { HarvestStageKind.Steady, HarvestStageKind.Pull }, p.stages.Take(2).Select(st => st.kind).ToArray(), id);
            }
        }

        [Test]
        public void Marrow_IsReachedBySawingTheLongBonesOpen()
        {
            HarvestWorker w = Worker();
            HarvestAnatomyData a = HarvestDefaults.Anatomy("cow");
            HarvestMaterial marrow = a.materials[a.MaterialIndex("marrow")];
            Assert.AreEqual(HarvestMaterialKind.Fat, marrow.kind);
            Assert.AreEqual(HarvestMethod.Bones, marrow.method);
            Assert.AreEqual(4, marrow.sources.Sum(z => z.units), "one per leg bone");
            Assert.Greater(marrow.spoilMinutes, a.materials[a.MaterialIndex("haunch")].spoilMinutes, "marrow keeps longer than meat");
            HarvestCarcass c = Fresh(a, 3, true);
            HarvestPlan p = HarvestPlanner.Plan(a, c, a.MaterialIndex("marrow"), new List<int> { UnitsOf(c, a.MaterialIndex("marrow"), w.settings)[0].index }, w);
            Assert.IsTrue(p.Valid, p.refusal);
            Assert.AreEqual(new[] { HarvestStageKind.Saw, HarvestStageKind.Scrape }, p.stages.Select(st => st.kind).ToArray());
            HarvestOutcome o = HarvestResolver.Resolve(a, w.settings, c, Played(p), w.skills, 1);
            Assert.IsTrue(o.accepted, o.refusal);
            Assert.AreEqual(1, o.Count);
            Assert.IsTrue(o.lines.Any(l => l.Contains("tears up")), "cutting a bone open before the meat is off ruins that meat: " + string.Join(" | ", o.lines));
        }

        // ------------------------------------------------------------------ keeping blood
        [Test]
        public void Blood_CanBeDriedCookedOrEmbalmed_NotSaltedSmokedOrPickled()
        {
            HarvestAnatomyData a = HarvestDefaults.Anatomy("deer");
            HarvestMaterial blood = a.materials[a.MaterialIndex("blood")];
            int fresh = HarvestItemCode.EncodeAged(0.8, HarvestMarks.None, 60);
            foreach (string id in new[] { "dried", "cooked", "embalmed" })
                Assert.IsTrue(HarvestPreservation.CanTreat(HarvestPreservation.Builtin(id), blood, fresh, out string why), $"{id}: {why}");
            foreach (string id in new[] { "salted", "smoked", "pickled" })
                Assert.IsFalse(HarvestPreservation.CanTreat(HarvestPreservation.Builtin(id), blood, fresh, out _), id);
        }
    }
}
#endif
