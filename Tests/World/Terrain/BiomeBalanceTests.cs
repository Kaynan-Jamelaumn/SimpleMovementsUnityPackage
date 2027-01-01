#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

/// <summary>
/// Edit Mode tests of <see cref="BiomeBalance"/>: how much of a world each biome gets is measured, and biomes with a rare climate get their part of it.
/// </summary>
public class BiomeBalanceTests
{
    private GeneratedWorld world;
    private Biome meadow, forest, desert;

    [SetUp]
    public void MakeWorld()
    {
        world = new GeneratedWorld(77);
        meadow = Add("Meadow", 0.52f, 0.45f, 0.3f);
        forest = Add("Forest", 0.48f, 0.58f, 0.3f);
        desert = Add("Desert", 0.95f, 0.05f, 0.25f);
    }

    [TearDown]
    public void RemoveWorld() => world.Dispose();

    private Biome Add(string name, float temperature, float moisture, float tolerance)
    {
        Biome biome = world.AddBiome(name).BiomePrefab;
        biome.idealTemperature = temperature;
        biome.idealMoisture = moisture;
        biome.temperatureTolerance = biome.moistureTolerance = tolerance;
        return biome;
    }

    [Test]
    public void TheSharesAreAllOfTheLand()
    {
        Dictionary<Biome, float> shares = BiomeBalance.Shares(world.Generator);
        CollectionAssert.AreEquivalent(new[] { meadow, forest, desert }, shares.Keys);
        Assert.AreEqual(1f, shares.Values.Sum(), 1e-3f);
        Assert.Less(shares[desert], 0.08f, "its climate is rare: this is what there is to balance");
    }

    [Test]
    public void ARareClimateGetsItsPart()
    {
        Dictionary<Biome, float> shares = BiomeBalance.Balance(world.Generator, new Dictionary<Biome, float> { { meadow, 1f }, { forest, 1f }, { desert, 1f } });
        Assert.That(shares.Values, Is.All.InRange(0.2f, 0.5f));
        Assert.Greater(desert.weight, 2f * meadow.weight);
        // What is said is what the world is like now.
        Assert.AreEqual(shares[desert], BiomeBalance.Shares(world.Generator)[desert], 0.03f);
    }

    [Test]
    public void OthersKeepTheirWeight()
    {
        meadow.weight = 1.3f;
        Dictionary<Biome, float> shares = BiomeBalance.Balance(world.Generator, new Dictionary<Biome, float> { { desert, 0.5f } });
        Assert.AreEqual(1.3f, meadow.weight);
        Assert.AreEqual(1f, forest.weight);
        // Half as much as each of the two others: a fifth.
        Assert.That(shares[desert], Is.InRange(0.13f, 0.3f));
    }

    [Test]
    public void ItCanBeStopped()
    {
        BiomeBalance.Balance(world.Generator, new Dictionary<Biome, float> { { desert, 1f } }, part => false);
        Assert.AreEqual(1f, desert.weight);
    }

    [Test]
    public void EveryReadyMadeBiomeTurnsUpInAWorldWithAllTheOthers()
    {
        world.Set("biomeDefinitions", new BiomeInstance[0]);
        var parts = new Dictionary<Biome, float>();
        var all = new List<BiomeInstance>();
        foreach (BiomeRecipe recipe in BiomeLibrary.All.Where(r => r.Placement == BiomePlacement.Land))
        {
            Biome biome = world.Keep(UnityEngine.ScriptableObject.CreateInstance<Biome>());
            biome.name = recipe.Name;
            recipe.Shape(biome);
            biome.weight = recipe.Weight;
            parts[biome] = recipe.Part;
            all.Add(new BiomeInstance { BiomePrefab = biome });
        }
        world.Set("biomeDefinitions", all.ToArray());
        Dictionary<Biome, float> shares = BiomeBalance.Balance(world.Generator, parts);
        foreach (KeyValuePair<Biome, float> b in shares)
            Assert.Greater(b.Value, 0.3f * parts[b.Key] / parts.Values.Sum(), b.Key.name + " is hardly ever found");
    }
}
#endif
