#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Edit Mode tests of what a prefab becomes when it is dropped on a biome in the Terrain Generator (<see cref="ObjectChooser"/>,
/// <see cref="BiomeFiller"/>, <see cref="ObjectShaper"/>), and of the ready-made rules for objects, grass and clearings.
/// </summary>
public class BiomeFillingTests
{
    private GeneratedWorld world;

    [SetUp]
    public void MakeWorld() => world = new GeneratedWorld();

    [TearDown]
    public void RemoveWorld() => world.Dispose();

    // ------------------------------------------------------------------ what a prefab is taken for

    [TestCase("Oak_01", 4f, 5f, PlantForm.PaintedTree, "Forest Tree", "Tree")]
    [TestCase("Pine_Snowy_02", 4f, 11f, PlantForm.PaintedTree, "Forest Tree", "Tree")]
    [TestCase("SM_Env_Tree_Birch_03", 3f, 7f, PlantForm.PaintedTree, "Forest Tree", "Tree")]
    [TestCase("Acacia_01", 9f, 6f, PlantForm.PaintedTree, "Lone Tree", "Tree")]
    [TestCase("GoldenWillow_Autumn_01", 6f, 6f, PlantForm.PaintedTree, "Riverside Tree", "Tree")]
    [TestCase("Palm_02", 4f, 7f, PlantForm.PaintedTree, "Palm / Beach Tree", "Tree")]
    [TestCase("DeadTree_01", 3f, 5f, PlantForm.PaintedTree, "Dead Tree", "Tree")]
    [TestCase("AncientOak_01", 14f, 16f, PlantForm.PaintedTree, "Ancient Tree", null)]
    [TestCase("Bush_Blossom_02", 1f, 0.9f, PlantForm.PaintedTree, "Bush", "Bush")]
    [TestCase("BlueberryBush_01", 1f, 0.8f, PlantForm.PaintedTree, "Berry Bush", "Bush")]
    [TestCase("GiantMushroom_01", 3f, 7f, PlantForm.PaintedTree, "Forest Tree", "Mushroom")]
    [TestCase("GrassTuft_01", 0.4f, 0.4f, PlantForm.Cover, CoverPresets.Meadow, null)]
    [TestCase("Reeds_02", 0.6f, 1.4f, PlantForm.Cover, CoverPresets.Reeds, null)]
    [TestCase("Fern_Autumn_01", 0.8f, 0.5f, PlantForm.Cover, CoverPresets.ForestFloor, null)]
    [TestCase("Daisy_03", 0.3f, 0.4f, PlantForm.Cover, CoverPresets.Flowers, null)]
    [TestCase("WaterLily_01", 0.8f, 0.2f, PlantForm.Object, "Water Lily", null)]
    [TestCase("Lily_Pads_02", 1.2f, 0.1f, PlantForm.Object, "Water Lily", null)]
    [TestCase("FlyAgaric_01", 0.3f, 0.3f, PlantForm.Object, "Mushroom", "Mushroom")]
    [TestCase("FallenLog_01", 3.2f, 0.9f, PlantForm.Object, "Fallen Log", "Log")]
    [TestCase("Rock_Small_04", 0.8f, 0.6f, PlantForm.Object, "Small Rock", "Rock")]
    [TestCase("rock_large", 5f, 4f, PlantForm.Object, "Boulder", "Rock")]
    [TestCase("MH14_WizardTower", 9f, 20f, PlantForm.Object, "Hilltop Structure", null)]
    [TestCase("MH03_Farmhouse", 12f, 8f, PlantForm.Object, "Valley Landmark", null)]
    [TestCase("Thingamajig", 9f, 8f, PlantForm.Object, "Valley Landmark", null)]
    [TestCase("Thingamajig", 0.5f, 0.5f, PlantForm.Object, null, null)]
    public void APrefabIsTakenForWhatItIs(string name, float width, float height, PlantForm form, string preset, string tag)
    {
        PlantChoice choice = ObjectChooser.Choose(name, new Vector3(width, height, width));
        Assert.AreEqual(form, choice.Form, name + ", " + choice.What);
        Assert.AreEqual(preset, choice.Preset);
        Assert.AreEqual(tag, choice.Tag);
        Assert.IsNull(choice.Note);
    }

    // "MushroomTree" is a tree and a "TreeStump" a stump; a "TreeHouse" is a house and a "FlowerPot" a pot, whatever grows in it.
    [TestCase("MushroomTree_01", "Forest Tree")]
    [TestCase("Tree_Stump", "Stump")]
    [TestCase("TreeHouse", "Valley Landmark")]
    [TestCase("Flower Pot", null)]
    [TestCase("Stone_Wall_02", null)]
    [TestCase("StreetLamp", null)]
    [TestCase("Water Lily", "Water Lily")]
    [TestCase("Sea Grass", CoverPresets.Seagrass)]
    [TestCase("ShaggyInkCap", "Mushroom")]
    public void OfSeveralWordsTheOneThatNamesTheThingCounts(string name, string preset) =>
        Assert.AreEqual(preset, ObjectChooser.Choose(name, Vector3.one).Preset);

    [Test]
    public void TheBiomeDecidesOnTheWoodAndTheGrass()
    {
        string Wood(string biome) => ObjectChooser.Choose("Oak", new Vector3(4f, 5f, 4f), null, 0, biome).Preset;
        string Grass(string biome) => ObjectChooser.Choose("Grass", Vector3.one * 0.4f, null, 0, biome).Preset;
        Assert.AreEqual("Forest Tree", Wood("Autumn Forest"));
        Assert.AreEqual("Forest Tree", Wood(null));
        Assert.AreEqual("Lone Tree", Wood("Savanna"));
        Assert.AreEqual("Lone Tree", Wood("Flower Meadow"));
        Assert.AreEqual(CoverPresets.Woodland, Grass("PineForest"));
        Assert.AreEqual(CoverPresets.DryTufts, Grass("Red Desert"));
        Assert.AreEqual(CoverPresets.Alpine, Grass("Snowy Mountains"));
        Assert.AreEqual(CoverPresets.Meadow, Grass("Plains"));
    }

    [Test]
    public void WhatHasScriptsStaysAnObjectAndSaysWhy()
    {
        PlantChoice apple = ObjectChooser.Choose("AppleTree_01", new Vector3(3f, 4f, 3f), "LowPolyTreeFruit");
        Assert.AreEqual(PlantForm.Object, apple.Form);
        Assert.AreEqual("Lone Tree", apple.Preset, "copies of a prefab cost more than painted trees: not a whole wood of them");
        StringAssert.Contains("LowPolyTreeFruit", apple.Note);
        PlantChoice daisy = ObjectChooser.Choose("Daisy_01", Vector3.one * 0.3f, "LowPolyTreeFruit");
        Assert.AreEqual(PlantForm.Object, daisy.Form);
        Assert.AreEqual("Wild Herb", daisy.Preset);
        // Things that are objects anyway need no excuse.
        Assert.IsNull(ObjectChooser.Choose("Crate", Vector3.one, "Container").Note);
    }

    [Test]
    public void TallAndDetailedPlantsAreNoGroundCover()
    {
        Assert.AreEqual(PlantForm.Object, ObjectChooser.Choose("Corn Grass", new Vector3(1f, ObjectChooser.TallestCover + 1f, 1f)).Form);
        Assert.AreEqual(PlantForm.Object, ObjectChooser.Choose("Daisy", Vector3.one * 0.3f, null, GrassTypeBuilder.MostTriangles + 1).Form);
        Assert.AreEqual(PlantForm.Cover, ObjectChooser.Choose("Daisy", Vector3.one * 0.3f, null, GrassTypeBuilder.MostTriangles).Form);
    }

    // ------------------------------------------------------------------ putting them into the biome

    private BiomePlant Tree(string name, string biome = null)
    {
        TreeKind kind = world.Kind(name);
        return new BiomePlant { Name = name, Kind = kind, Choice = ObjectChooser.TreeFor(name, kind.Height, biome) };
    }

    private BiomePlant Object(string name, float radius, float height) =>
        new BiomePlant { Name = name, Prefab = world.Post(name, radius, height), Choice = ObjectChooser.Choose(name, new Vector3(2f * radius, height, 2f * radius)) };

    private BiomePlant Grass(string name) =>
        new BiomePlant { Name = name, Grass = world.Grass(name), Choice = new PlantChoice { Form = PlantForm.Cover, Preset = ObjectChooser.CoverFor(name, null), What = "grass" } };

    [Test]
    public void SeveralTreesMakeAWoodAsThickAsOneWould()
    {
        BiomeInstance alone = world.AddBiome("Alone"), mixed = world.AddBiome("Mixed");
        BiomeObject one = BiomeFiller.Add(alone, new[] { Tree("Oak") }).Single();
        List<BiomeObject> three = BiomeFiller.Add(mixed, new[] { Tree("Oak"), Tree("Birch"), Tree("Fir"), Object("Rock", 0.4f, 0.5f) });
        Assert.AreEqual(4, mixed.runtimeObjects.Count);
        Assert.AreEqual(one.probabilityToSpawn, three.Take(3).Sum(o => o.probabilityToSpawn), 1e-4f);
        Assert.IsTrue(three.Take(3).All(o => o.IsPaintedTree && o.groupTag == "Tree" && o.isClusterable));
        // The rock has its own rules, all of its density, and stays a prefab.
        Assert.AreEqual(ObjectPresets.Named("Small Rock").Make().probabilityToSpawn, three[3].probabilityToSpawn);
        Assert.IsFalse(three[3].IsPaintedTree);
        Assert.IsNotNull(three[3].terrainObject);
    }

    [Test]
    public void GrassOfOneSortGrowsAsOneMix()
    {
        BiomeInstance biome = world.AddBiome("Meadow");
        var report = new StringBuilder();
        BiomePlant tuft = Grass("Grass Tuft");
        BiomeFiller.Add(biome, new[] { tuft, Grass("Long Grass"), Grass("Daisy") }, report);
        Assert.AreEqual(2, biome.groundCover.Count, "grass, and flowers");
        GroundCover grass = biome.groundCover.Single(c => c.name == CoverPresets.Meadow);
        Assert.AreEqual(2, grass.kinds.Count);
        Assert.IsTrue(grass.HasGrass);
        Assert.AreEqual(3, report.ToString().Trim().Split('\n').Length, "one line for each");
        // Dropped again: it is in there already.
        BiomeFiller.Add(biome, new[] { tuft });
        Assert.AreEqual(2, biome.groundCover.Count);
        Assert.AreEqual(2, grass.kinds.Count);
    }

    [Test]
    public void ThingsOfUnknownNamesGetRulesFromTheirSize()
    {
        BiomeInstance biome = world.AddBiome("Plains");
        BiomeObject small = BiomeFiller.Add(biome, new[] { Object("Whatsit", 0.3f, 0.4f) }).Single();
        BiomeObject wide = BiomeFiller.Add(biome, new[] { Object("Whatsit", 2f, 1.5f) }).Single();
        BiomeObject pole = BiomeFiller.Add(biome, new[] { Object("Whatsit", 0.2f, 3f) }).Single();
        BiomeObject plate = BiomeFiller.Add(biome, new[] { Object("Whatsit", 1f, 0.1f) }).Single();
        Assert.Greater(small.probabilityToSpawn, 3f * wide.probabilityToSpawn);
        Assert.Greater(wide.probabilityToSpawn, 0f);
        Assert.Less(pole.orientation.terrainAlignment, 0.2f, "tall and thin: stays upright");
        Assert.AreEqual(1f, plate.orientation.terrainAlignment, "flat: lies on the ground");
        Assert.IsTrue(biome.runtimeObjects.All(o => o.groupTag.Length > 0), "others can refer to it");
    }

    [Test]
    public void WhatIsDroppedComesUp()
    {
        BiomeInstance biome = world.AddBiome("Forest");
        biome.pattern = PatternPresets.Named(PatternPresets.Woodland).Make();
        BiomeFiller.Add(biome, new[] { Tree("Oak", "Forest"), Tree("Bush"), Object("Rock", 0.4f, 0.5f), Object("Boulder", 1.6f, 2f), Object("Mushroom", 0.15f, 0.3f), Object("Tree Stump", 0.5f, 0.6f), Grass("Grass") });
        PlacementResult placed = world.Place(0, 0);
        for (int t = 0; t < placed.Plan.Types.Length; t++)
            Assert.Greater(placed.Accepted[t], 0, placed.Plan.Types[t].Def.SourceName + " (" + placed.Plan.Types[t].Tag + ")");
        Assert.AreEqual(6, placed.Plan.Types.Length);
        Assert.Greater(placed.Cover.Average(0), 0.05f);
        Assert.IsEmpty(placed.Plan.Warnings);
    }

    // ------------------------------------------------------------------ ready-made rules

    [Test]
    public void EveryObjectPresetIsAFreshSetOfRules()
    {
        CollectionAssert.AllItemsAreUnique(ObjectPresets.All.Select(p => p.Name));
        CollectionAssert.AllItemsAreUnique(ObjectPresets.All.Select(p => p.Menu));
        GameObject prefab = world.Post("Thing", 0.5f, 1f);
        BiomeInstance biome = world.AddBiome("Plains");
        foreach (ObjectPreset preset in ObjectPresets.All)
        {
            BiomeObject made = preset.Make(), again = preset.Make();
            Assert.AreNotSame(made.relations, again.relations, preset.Name);
            Assert.AreEqual(made.relations.Count, again.relations.Count, preset.Name + " adds to what it made before");
            Assert.Greater(made.probabilityToSpawn, 0f, preset.Name);
            Assert.LessOrEqual(made.slope.minSlope, made.slopeThreshold * made.slopeAvoidance, preset.Name + ": no slope is right for it");
            Assert.LessOrEqual(made.scaleRange.x, made.scaleRange.y, preset.Name);
            made.terrainObject = prefab;
            biome.runtimeObjects.Add(made);
        }
        PlacementPlan plan = PlacementPlan.Build(world.Generator, PrefabShapeCache.Get);
        Assert.AreEqual(ObjectPresets.All.Count, plan.Types.Length);
    }

    [Test]
    public void APresetChangesTheRulesAndNotTheThing()
    {
        var old = new BiomeObject { terrainObject = world.Post("Thing", 0.5f, 1f), drawnAs = PlacedObjectDrawing.PaintedTree, treeKind = world.Kind("Oak"), groupTag = "Mine", probabilityToSpawn = 77f };
        old.leafPaint.amount = 0.6f;
        old.relations.Add(new ObjectRelation { otherTag = "Rock" });
        BiomeObject made = ObjectPresets.Named("Boulder").Make(old);
        Assert.AreSame(old.terrainObject, made.terrainObject);
        Assert.AreSame(old.treeKind, made.treeKind);
        Assert.AreEqual(PlacedObjectDrawing.PaintedTree, made.drawnAs);
        Assert.AreEqual("Mine", made.groupTag);
        Assert.AreEqual(0.6f, made.leafPaint.amount);
        Assert.AreNotEqual(77f, made.probabilityToSpawn);
        Assert.IsFalse(made.relations.Exists(r => r.otherTag == "Rock"));

        var cover = new GroundCover { name = CoverPresets.Meadow, tint = Color.red, enabled = false, density = 33f };
        cover.kinds.Add(new GroundCoverKind { type = world.Grass("Grass") });
        GroundCover changed = CoverPresets.Named(CoverPresets.Reeds).Make(cover);
        Assert.AreEqual(CoverPresets.Reeds, changed.name, "it was called like the preset it had");
        Assert.AreSame(cover.kinds[0].type, changed.kinds[0].type);
        Assert.AreEqual(Color.red, changed.tint);
        Assert.IsFalse(changed.enabled);
        Assert.AreNotEqual(33f, changed.density);
        cover.name = "The big lawn";
        Assert.AreEqual("The big lawn", CoverPresets.Named(CoverPresets.Reeds).Make(cover).name);
    }

    [Test]
    public void EveryCoverPresetGrowsWhereItSaysItDoes()
    {
        CollectionAssert.AllItemsAreUnique(CoverPresets.All.Select(p => p.Name));
        CollectionAssert.AllItemsAreUnique(CoverPresets.All.Select(p => p.Menu));
        world.WithPonds();
        BiomeInstance biome = world.AddBiome("Plains");
        biome.BiomePrefab.pondLikelihood = 3f;
        biome.pattern = PatternPresets.Named(PatternPresets.Woodland).Make();
        GrassType grass = world.Grass("Grass");
        foreach (CoverPreset preset in CoverPresets.All)
        {
            GroundCover cover = preset.Make();
            cover.kinds.Add(new GroundCoverKind { type = grass });
            biome.groundCover.Add(cover);
        }
        var most = new float[CoverPresets.All.Count];
        // Two chunks, and more where these have next to no ponds.
        for (int chunk = 0; chunk < 2 || (chunk < 12 && most.Count(m => m <= 0.0005f) > 1); chunk++)
        {
            CoverMap map = world.Place(chunk % 2, chunk / 2).Cover;
            for (int c = 0; c < most.Length; c++)
                most[c] = Mathf.Max(most[c], map.Average(c));
        }
        for (int c = 0; c < most.Length; c++)
        {
            string name = CoverPresets.All[c].Name;
            if (name == CoverPresets.Seagrass)
                Assert.AreEqual(0f, most[c], name + " grows in the sea and in lakes, not in ponds");
            else
                Assert.Greater(most[c], 0.0005f, name);
        }
        Assert.Greater(most[0], 0.3f, "a meadow covers the ground");
    }

    [Test]
    public void ABiomeStartsAsNaturalWoodland()
    {
        CollectionAssert.AllItemsAreUnique(PatternPresets.All.Select(p => p.Name));
        VegetationPattern fresh = new BiomeInstance().pattern, woodland = PatternPresets.Named(PatternPresets.Woodland).Make();
        Assert.AreEqual(woodland.clearings, fresh.clearings);
        Assert.AreEqual(woodland.clearingSize, fresh.clearingSize);
        Assert.AreEqual(woodland.clearingEdge, fresh.clearingEdge);
        Assert.AreEqual(woodland.patchiness, fresh.patchiness);
        Assert.AreEqual(woodland.patchSize, fresh.patchSize);
        // "Even" leaves everything to each object's own rules.
        var even = new BiomePattern(PatternPresets.Named(PatternPresets.Even).Make(), "Any");
        for (int i = 0; i < 50; i++)
            Assert.AreEqual(1f, even.Factor(new PatternRules(), i * 13.7f, i * -7.1f, 5));
    }

    [Test]
    public void EveryChoiceStartsFromAPresetThereIs()
    {
        string[] names = { "Oak", "Palm", "Willow", "Dead Tree", "Ancient Tree", "Bush", "Raspberry Bush", "Raspberry", "Cactus", "Grass", "Rose", "Lily", "Fern", "Reeds", "Seagrass", "Mint", "Lotus",
            "Kelp", "Mushroom", "Rock", "Gravel", "Branch", "Stump", "Driftwood", "Tower", "House" };
        foreach (string name in names)
            foreach (float height in new[] { 0.4f, 1.8f, 8f })
                foreach (string script in new[] { null, "Pickup" })
                    foreach (string biome in new[] { "Forest", "Desert", "Snowy Peaks", "Beach" })
                    {
                        PlantChoice choice = ObjectChooser.Choose(name, new Vector3(height * 0.7f, height, height * 0.7f), script, 0, biome);
                        if (choice.Form == PlantForm.Cover)
                            Assert.IsNotNull(CoverPresets.Named(choice.Preset), name + ": " + choice.Preset);
                        else
                            Assert.IsNotNull(ObjectPresets.Named(choice.Preset), name + ": " + choice.Preset);
                        Assert.IsNotNull(CoverPresets.Named(ObjectChooser.CoverFor(name, biome)), name);
                        PlantChoice tree = ObjectChooser.TreeFor(name, height, biome);
                        Assert.AreEqual(PlantForm.PaintedTree, tree.Form, name);
                        Assert.IsNotNull(ObjectPresets.Named(tree.Preset), name + ": " + tree.Preset);
                    }
    }
}
#endif
