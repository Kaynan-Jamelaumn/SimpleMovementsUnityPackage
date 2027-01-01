#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Edit Mode tests of the ground of a biome that is made of several textures (<see cref="GroundLayer"/>): how much of it each of them covers and where, and
/// the table that tells the terrain's shader about them (<see cref="GroundTable"/>).
/// </summary>
public class GroundLayerTests
{
    private readonly List<Object> made = new List<Object>();

    [TearDown]
    public void RemoveWhatWasMade()
    {
        foreach (Object item in made)
            Object.DestroyImmediate(item);
        made.Clear();
    }

    private Texture2D Picture(string name)
    {
        var texture = new Texture2D(4, 4) { name = name };
        made.Add(texture);
        return texture;
    }

    private BiomeInstance Ground(string name, Texture2D first, params GroundLayer[] layers)
    {
        var biome = ScriptableObject.CreateInstance<Biome>();
        made.Add(biome);
        biome.name = name;
        biome.texture = first;
        biome.groundLayers = layers.ToList();
        return new BiomeInstance { BiomePrefab = biome };
    }

    /// <summary>How much of a layer shows on average, over a large piece of land.</summary>
    private static float Average(GroundLayer layer, float slope, float height, float wet, int biome = 0, int number = 0)
    {
        double sum = 0;
        const int side = 260;
        for (int i = 0; i < side; i++)
            for (int j = 0; j < side; j++)
                sum += GroundTable.ShareOf(layer, new Vector3(i * 7.3f, height, j * 7.3f), slope, wet, biome, number);
        return (float)(sum / (side * side));
    }

    // ------------------------------------------------------------------ how much, and where

    [TestCase(0.1f)]
    [TestCase(0.35f)]
    [TestCase(0.6f)]
    [TestCase(0.9f)]
    public void PatchesCoverTheShareTheyAskFor(float share)
    {
        GroundLayer layer = GroundLayer.Patches(Picture("Moss"), share, 14f, 0.3f);
        Assert.AreEqual(share, Average(layer, 3f, 10f, 0f), 0.05f);
        Assert.AreEqual(share, Average(layer, 3f, 10f, 0f, 5, 3), 0.05f, "another biome has other patches, and as many");
    }

    [Test]
    public void NothingOrAllOfAPatchMeansThat()
    {
        Assert.AreEqual(0f, Average(GroundLayer.Patches(Picture("Moss"), 0f, 14f, 1f), 3f, 10f, 0f), 1e-6f);
        Assert.AreEqual(1f, Average(GroundLayer.Patches(Picture("Moss"), 1f, 14f, 1f), 3f, 10f, 0f), 1e-6f);
    }

    [Test]
    public void TwoLayersOfOneBiomeLieInDifferentPlaces()
    {
        GroundLayer layer = GroundLayer.Patches(Picture("Moss"), 0.3f, 14f, 0.1f);
        float both = 0f, one = 0f;
        for (int i = 0; i < 40000; i++)
        {
            var at = new Vector3(i % 200 * 6.1f, 0f, i / 200 * 6.1f);
            float a = GroundTable.ShareOf(layer, at, 0f, 0f, 2, 0), b = GroundTable.ShareOf(layer, at, 0f, 0f, 2, 1);
            both += a * b;
            one += a;
        }
        // (As often together as chance has it.)
        Assert.AreEqual(0.3f, both / one, 0.06f);
    }

    [Test]
    public void RockLiesOnSteepGroundOnly()
    {
        GroundLayer rock = GroundLayer.At(GroundPlace.Slopes, Picture("Rock"), 30f, 42f);
        Assert.AreEqual(0f, Average(rock, 12f, 5f, 0f), 1e-3f);
        Assert.AreEqual(1f, Average(rock, 60f, 5f, 0f), 1e-3f);
        Assert.AreEqual(0.5f, Average(rock, 36f, 5f, 0f), 0.08f);
    }

    [Test]
    public void SnowLiesOnThePeaksAndMudInTheHollows()
    {
        GroundLayer snow = GroundLayer.At(GroundPlace.High, Picture("Snow"), 60f, 80f), mud = GroundLayer.At(GroundPlace.Low, Picture("Mud"), -2f, 2f);
        Assert.AreEqual(0f, Average(snow, 0f, 40f, 0f), 1e-3f);
        Assert.AreEqual(1f, Average(snow, 0f, 100f, 0f), 1e-3f);
        Assert.AreEqual(1f, Average(mud, 0f, -12f, 0f), 1e-3f);
        Assert.AreEqual(0f, Average(mud, 0f, 14f, 0f), 1e-3f);
    }

    [Test]
    public void WetGroundIsNearWater()
    {
        GroundLayer wet = GroundLayer.At(GroundPlace.Wet, Picture("Mud"), 0.4f, 0.8f);
        Assert.AreEqual(0f, Average(wet, 0f, 0f, 0f), 1e-3f);
        Assert.AreEqual(1f, Average(wet, 0f, 0f, 1.1f), 0.02f);
        Assert.Less(Average(wet, 0f, 0f, 0.4f), Average(wet, 0f, 0f, 0.7f));
    }

    [Test]
    public void ItNeverShowsMoreThanItMay()
    {
        GroundLayer rock = GroundLayer.At(GroundPlace.Slopes, Picture("Rock"), 30f, 42f, 0.6f);
        Assert.AreEqual(0.6f, Average(rock, 70f, 5f, 0f), 1e-3f);
    }

    /// <summary>On a cliff the patches have a height, too: they are no stripes from its top to its foot.</summary>
    [Test]
    public void PatchesChangeAlongACliff()
    {
        GroundLayer layer = GroundLayer.Patches(Picture("Moss"), 0.5f, 6f, 0.1f);
        int changes = 0;
        for (int x = 0; x < 50; x++)
        {
            bool before = false;
            for (int y = 0; y < 60; y++)
            {
                bool now = GroundTable.ShareOf(layer, new Vector3(x * 9f, y, 0f), 89f, 0f, 0, 0) > 0.5f;
                changes += y > 0 && now != before ? 1 : 0;
                before = now;
            }
        }
        Assert.Greater(changes, 100);
    }

    /// <summary>The noise must not run out of digits where a player can walk to.</summary>
    [Test]
    public void ItIsTheSameFarFromTheMiddleOfTheWorld()
    {
        GroundLayer layer = GroundLayer.Patches(Picture("Moss"), 0.4f, 12f, 0.3f);
        double sum = 0;
        for (int i = 0; i < 60000; i++)
            sum += GroundTable.ShareOf(layer, new Vector3(80000f + i % 300 * 5f, 0f, -60000f + i / 300 * 5f), 0f, 0f, 1, 0);
        Assert.AreEqual(0.4, sum / 60000, 0.06);
    }

    // ------------------------------------------------------------------ what the shader is told

    [Test]
    public void EveryTextureIsInTheArrayOnce()
    {
        Texture2D grass = Picture("Grass"), rock = Picture("Rock"), sand = Picture("Sand"), snow = Picture("Snow");
        var biomes = new[]
        {
            Ground("Meadow", grass, GroundLayer.Patches(sand, 0.2f, 10f), GroundLayer.At(GroundPlace.Slopes, rock, 30f, 40f)),
            Ground("Desert", sand, GroundLayer.At(GroundPlace.Slopes, rock, 32f, 44f, 0.9f, 8f, 2f)),
            Ground("Peaks", rock, GroundLayer.At(GroundPlace.High, snow, 60f, 80f)),
        };
        List<Texture2D> textures = GroundTable.Collect(biomes, true, out Color[] table);
        CollectionAssert.AreEqual(new[] { grass, sand, rock, snow }, textures);
        Assert.AreEqual(3 * GroundTable.Rows, table.Length);

        Color At(int biome, int row) => table[row * 3 + biome];
        for (int b = 0; b < 3; b++)
            Assert.AreSame(biomes[b].BiomePrefab.texture, textures[(int)At(b, 0).r]);
        Assert.AreEqual(2f, At(0, 0).g);
        Assert.AreSame(sand, textures[(int)At(0, 1).r]);
        Assert.AreEqual((float)GroundPlace.Patches, At(0, 1).g);
        Assert.AreEqual(GroundTable.ThresholdFor(0.2f), At(0, 1).b, 1e-6f);
        Assert.AreEqual(10f, At(0, 1).a);
        Assert.AreSame(rock, textures[(int)At(1, 1).r]);
        Assert.AreEqual((float)GroundPlace.Slopes, At(1, 1).g);
        Assert.AreEqual(0.9f, At(1, 1).b, 1e-6f);
        Assert.AreEqual(32f, At(1, 2).g);
        Assert.AreEqual(44f, At(1, 2).b);
        Assert.AreEqual(2f, At(1, 2).a);
    }

    [Test]
    public void WithoutTextureVariationsEveryBiomeHasItsFirstTextureOnly()
    {
        Texture2D grass = Picture("Grass"), rock = Picture("Rock");
        List<Texture2D> textures = GroundTable.Collect(new[] { Ground("Meadow", grass, GroundLayer.At(GroundPlace.Slopes, rock, 30f, 40f)) }, false, out Color[] table);
        CollectionAssert.AreEqual(new[] { grass }, textures);
        Assert.AreEqual(0f, table[0].g);
    }

    /// <summary>"More of the same kind" shares the ground equally: with two of them each of the three textures gets a third.</summary>
    [Test]
    public void VariationsShareTheGroundEqually()
    {
        BiomeInstance meadow = Ground("Meadow", Picture("A"));
        meadow.BiomePrefab.textureVariations = new[] { Picture("B"), null, Picture("C") };
        List<GroundLayer> layers = GroundTable.LayersOf(meadow.BiomePrefab);
        Assert.AreEqual(2, layers.Count);
        float first = 0f, second = 0f, third = 0f;
        const int count = 60000;
        for (int i = 0; i < count; i++)
        {
            var at = new Vector3(i % 300 * 6.7f, 0f, i / 300 * 6.7f);
            float b = GroundTable.ShareOf(layers[0], at, 0f, 0f, 0, 0), c = GroundTable.ShareOf(layers[1], at, 0f, 0f, 0, 1);
            third += c;
            second += b * (1f - c);
            first += (1f - b) * (1f - c);
        }
        Assert.AreEqual(1f / 3f, first / count, 0.05f);
        Assert.AreEqual(1f / 3f, second / count, 0.05f);
        Assert.AreEqual(1f / 3f, third / count, 0.05f);
    }

    [Test]
    public void NoMoreLayersThanTheShaderDraws()
    {
        BiomeInstance meadow = Ground("Meadow", Picture("Grass"), Enumerable.Range(0, 9).Select(i => GroundLayer.Patches(Picture("Layer " + i), 0.1f, 10f)).ToArray());
        meadow.BiomePrefab.groundLayers[1].amount = 0f;
        meadow.BiomePrefab.groundLayers[2].texture = null;
        List<GroundLayer> layers = GroundTable.LayersOf(meadow.BiomePrefab);
        CollectionAssert.AreEqual(new[] { "Layer 0", "Layer 3", "Layer 4", "Layer 5", "Layer 6" }, layers.Select(l => l.texture.name));
    }

    [Test]
    public void ABiomeWithoutAnyTextureDoesNoHarm()
    {
        List<Texture2D> textures = GroundTable.Collect(new[] { Ground("Bare", null), null, new BiomeInstance() }, true, out Color[] table);
        Assert.AreEqual(1, textures.Count);
        Assert.IsNull(textures[0]);
        Assert.AreEqual(3 * GroundTable.Rows, table.Length);
    }
}
#endif
