#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProceduralDungeon;
using UnityEngine;

/// <summary>
/// Edit Mode tests of the ready-made biomes (<see cref="BiomeLibrary"/>): each one is complete, everything it names is in the project, and the ready-made worlds are made of them.
/// None of them makes an asset.
/// </summary>
public class BiomeLibraryTests
{
    private static IEnumerable<string> Names => BiomeLibrary.All.Select(r => r.Name);
    private static IEnumerable<string> Worlds => BiomeLibrary.Sets.Select(s => s.Name);

    [Test]
    public void ThereIsOneOfEverythingThatWasAskedFor()
    {
        foreach (string name in new[] { "Grassland", "Plains", "Mountains", "Desert", "Dunes", "Beach", "Swamp", "Forest", "Snowy Plains", "Tundra", "Taiga", "Enchanted Forest", "Mushroom Forest", "Corrupted Dark Forest" })
            Assert.IsNotNull(BiomeLibrary.Named(name), name);
        Assert.GreaterOrEqual(BiomeLibrary.All.Count(r => r.Placement == BiomePlacement.Ocean), 5, "seas");
        Assert.AreEqual(BiomeLibrary.All.Count, Names.Distinct().Count(), "every name once");
    }

    [TestCaseSource(nameof(Names))]
    public void ABiomeIsComplete(string name)
    {
        BiomeRecipe recipe = BiomeLibrary.Named(name);
        Assert.IsNotEmpty(recipe.Text);
        Assert.IsNotEmpty(recipe.Parts);
        Assert.IsNotNull(PatternPresets.Named(recipe.Growth), recipe.Growth);
        Assert.Greater(recipe.Weight, 0f);
        Assert.AreEqual(recipe.Placement == BiomePlacement.Beach, recipe.Beach != null);
        foreach (BiomePart part in recipe.Parts)
        {
            Assert.IsTrue(part.IsCover ? CoverPresets.Named(part.Preset) != null : ObjectPresets.Named(part.Preset) != null, "there are no rules called " + part.Preset);
            Assert.Greater(part.Plants.Length + part.Grasses.Length + part.Props.Length, 0, part.Preset + " is empty");
            Assert.Greater(part.Amount, 0f);
            foreach (DungeonPrimitive prop in part.Props)
                Assert.Greater(WorldProps.VersionsOf(prop), 0, "there is no model of " + prop);
        }
    }

    [TestCaseSource(nameof(Names))]
    public void WhatItNamesIsInTheProject(string name)
    {
        BiomeMaker.Forget();
        BiomeRecipe recipe = BiomeLibrary.Named(name);
        foreach (string plant in recipe.Parts.SelectMany(p => p.Plants).Distinct())
            Assert.IsNotEmpty(BiomeMaker.PlantsOf(plant), "no prefab is called " + plant);
        Assert.IsNotNull(BiomeMaker.GroundOf(recipe.Ground), "there is no ground called " + recipe.Ground);
        foreach (GroundPart layer in recipe.Layers)
            Assert.IsNotNull(BiomeMaker.GroundOf(layer.Texture), "there is no ground called " + layer.Texture);
    }

    [TestCaseSource(nameof(Names))]
    public void ItsGroundIsMixedFromSeveralTextures(string name)
    {
        BiomeRecipe recipe = BiomeLibrary.Named(name);
        Assert.GreaterOrEqual(recipe.Layers.Length, 2, "one texture alone is seen to repeat");
        Assert.LessOrEqual(recipe.Layers.Length, GroundLayer.Most, "the shader draws no more");
        float covered = 0f;
        foreach (GroundPart part in recipe.Layers)
        {
            GroundLayer layer = part.Layer;
            Assert.That(layer.amount, Is.InRange(0.01f, 1f));
            Assert.That(layer.scale, Is.InRange(0.25f, 4f));
            if (layer.place == GroundPlace.Patches)
                covered = 1f - (1f - covered) * (1f - layer.amount);
            else
                Assert.Less(layer.from, layer.to, part.Texture);
        }
        Assert.Less(covered, 0.75f, "of the first texture nothing is left");
    }

    [Test]
    public void ARecipeGivesABiomeItsLandAndGround()
    {
        var biome = ScriptableObject.CreateInstance<Biome>();
        try
        {
            biome.name = "Mine";
            BiomeRecipe mountains = BiomeLibrary.Named("Mountains");
            mountains.Shape(biome);
            BiomeMaker.GiveGround(mountains, biome, null, GroundStyles.Painted);
            Assert.AreEqual("Mine", biome.name);
            Assert.AreEqual(LandformType.Mountains, biome.landform);
            Assert.AreEqual(mountains.Amplitude, biome.amplitude);
            Assert.AreEqual(mountains.Ground, biome.texture.name);
            CollectionAssert.AreEqual(mountains.Layers.Select(l => l.Texture), biome.groundLayers.Select(l => l.texture.name));
            Assert.IsTrue(biome.groundLayers.Exists(l => l.place == GroundPlace.High), "snow on the peaks");

            // Its layers are its own: what is changed there does not change the recipe.
            biome.groundLayers[0].amount = 0.99f;
            Assert.AreNotEqual(0.99f, mountains.Layers[0].Layer.amount);
        }
        finally
        {
            Object.DestroyImmediate(biome);
        }
    }

    /// <summary>In a world with chunks half as wide hills are as wide and as high as in others: the generator counts them per chunk.</summary>
    [Test]
    public void HillsAreAsWideInAnyWorld()
    {
        var small = ScriptableObject.CreateInstance<Biome>();
        var large = ScriptableObject.CreateInstance<Biome>();
        try
        {
            BiomeLibrary.Named("Forest").Shape(small, 120f);
            BiomeLibrary.Named("Forest").Shape(large, 240f);
            Assert.AreEqual(120f / small.frequency, 240f / large.frequency, 1e-3f);
            Assert.AreEqual(small.amplitude, large.amplitude);
        }
        finally
        {
            Object.DestroyImmediate(small);
            Object.DestroyImmediate(large);
        }
    }

    [TestCaseSource(nameof(Worlds))]
    public void AReadyMadeWorldIsMadeOfBiomesThereAre(string name)
    {
        BiomeSet set = BiomeLibrary.Sets.First(s => s.Name == name);
        foreach (string biome in set.Biomes)
            Assert.IsNotNull(BiomeLibrary.Named(biome), biome);
        Assert.AreEqual(set.Biomes.Length, set.Biomes.Distinct().Count());
        Assert.LessOrEqual(set.Biomes.Length, BiomeLibrary.MostBiomes);
        Assert.IsTrue(set.Biomes.Any(b => BiomeLibrary.Named(b).Placement == BiomePlacement.Land), "land");
        Assert.IsTrue(set.Biomes.Any(b => BiomeLibrary.Named(b).Placement == BiomePlacement.Beach), "a beach");
        Assert.IsTrue(set.Biomes.Any(b => BiomeLibrary.Named(b).Placement == BiomePlacement.Ocean), "a sea");
    }

    [TestCaseSource(nameof(Names))]
    public void ThereIsAPictureOfIt(string name)
    {
        Texture2D picture = BiomePictures.Of(BiomeLibrary.Named(name));
        Assert.IsNotNull(picture);
        Assert.AreEqual(name, picture.name, "its own picture, not its ground");
    }
}
#endif
