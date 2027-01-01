#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Edit Mode tests of the styles of the painted grounds (<see cref="GroundStyles"/>): every ground of the ready-made biomes is there faceted, too, and a biome goes over from one to another
/// and back without losing anything.
/// </summary>
public class GroundStyleTests
{
    // (A style of one's own need not have every ground.)
    private const string Faceted = "Faceted";

    private readonly List<Object> made = new List<Object>();

    [SetUp]
    public void LookAgain() => BiomeMaker.Forget();

    [TearDown]
    public void RemoveWhatWasMade()
    {
        foreach (Object item in made)
            Object.DestroyImmediate(item);
        made.Clear();
    }

    private Biome Make(string recipe, string style)
    {
        var biome = ScriptableObject.CreateInstance<Biome>();
        made.Add(biome);
        biome.name = recipe;
        BiomeMaker.GiveGround(BiomeLibrary.Named(recipe), biome, null, style);
        return biome;
    }

    [Test]
    public void ThereArePaintedAndFacetedGrounds()
    {
        Assert.AreEqual(GroundStyles.Painted, GroundStyles.All[0]);
        CollectionAssert.Contains(GroundStyles.All, Faceted);
        Assert.IsNotNull(GroundStyles.SampleOf(GroundStyles.Painted));
        Assert.IsNotNull(GroundStyles.SampleOf(Faceted));
        Assert.AreNotSame(GroundStyles.SampleOf(GroundStyles.Painted), GroundStyles.SampleOf(Faceted));
    }

    [Test]
    public void EveryGroundOfTheLibraryIsFacetedToo()
    {
        foreach (string ground in BiomeLibrary.All.SelectMany(r => r.Layers.Select(l => l.Texture).Prepend(r.Ground)).Distinct())
            Assert.IsNotNull(BiomeMaker.GroundOf(GroundStyles.NameIn(ground, Faceted)), "there is no faceted " + ground);
    }

    [Test]
    public void EveryBiomeHasAPictureWithFacetedGround()
    {
        BiomePictures.Forget();
        foreach (BiomeRecipe recipe in BiomeLibrary.All)
        {
            StringAssert.Contains("/Pictures/Faceted/" + recipe.Name + ".", AssetDatabase.GetAssetPath(BiomePictures.Of(recipe, Faceted)));
            StringAssert.Contains("/Pictures/" + recipe.Name + ".", AssetDatabase.GetAssetPath(BiomePictures.Of(recipe, GroundStyles.Painted)));
        }
    }

    /// <summary>Textures of one size and format are copied to the graphics card as they are; one of another size would make all of them be converted.</summary>
    [Test]
    public void AllOfThemAreOfOneSize()
    {
        Texture2D first = BiomeMaker.GroundOf("Grass");
        foreach (string ground in BiomeLibrary.All.Select(r => r.Ground).Distinct())
        {
            Texture2D texture = BiomeMaker.GroundOf(ground, Faceted);
            Assert.AreEqual(first.width, texture.width, texture.name);
            Assert.AreEqual(first.height, texture.height, texture.name);
            Assert.AreEqual(first.format, texture.format, texture.name);
        }
    }

    [Test]
    public void ABiomeGoesOverToAnotherStyleAndBack()
    {
        Biome biome = Make("Mountains", GroundStyles.Painted);
        string first = biome.texture.name;
        List<(string, GroundPlace, float)> layers = biome.groundLayers.ConvertAll(l => (l.texture.name, l.place, l.amount));
        Assert.AreEqual(GroundStyles.Painted, GroundStyles.StyleOf(biome));
        Assert.IsTrue(GroundStyles.WouldChange(biome, Faceted));
        Assert.IsFalse(GroundStyles.WouldChange(biome, GroundStyles.Painted));

        var kept = new List<string>();
        Assert.IsTrue(GroundStyles.Change(biome, Faceted, kept));
        CollectionAssert.IsEmpty(kept);
        Assert.AreEqual(Faceted, GroundStyles.StyleOf(biome));
        Assert.AreEqual(GroundStyles.NameIn(first, Faceted), biome.texture.name);
        CollectionAssert.AreEqual(layers.Select(l => (GroundStyles.NameIn(l.Item1, Faceted), l.Item2, l.Item3)), biome.groundLayers.Select(l => (l.texture.name, l.place, l.amount)), "only the textures change, not where they show");
        Assert.IsFalse(GroundStyles.Change(biome, Faceted), "it has this style already");

        Assert.IsTrue(GroundStyles.Change(biome, GroundStyles.Painted));
        Assert.AreEqual(first, biome.texture.name);
        CollectionAssert.AreEqual(layers, biome.groundLayers.ConvertAll(l => (l.texture.name, l.place, l.amount)));
    }

    /// <summary>What is put into a biome later has the style of what is there, whatever is chosen for new ones.</summary>
    [Test]
    public void ANewGroundTakesTheStyleOfTheBiome()
    {
        Assert.AreEqual(Faceted, GroundStyles.StyleFor(Make("Forest", Faceted)));
        Assert.AreEqual(GroundStyles.Painted, GroundStyles.StyleFor(Make("Forest", GroundStyles.Painted)));
        var bare = ScriptableObject.CreateInstance<Biome>();
        made.Add(bare);
        Assert.AreEqual(GroundStyles.Chosen, GroundStyles.StyleFor(bare));
    }

    [Test]
    public void OneWorldCanHaveBoth()
    {
        Biome painted = Make("Forest", GroundStyles.Painted), faceted = Make("Forest", Faceted);
        Assert.AreNotSame(painted.texture, faceted.texture);
        List<Texture2D> textures = GroundTable.Collect(new[] { new BiomeInstance { BiomePrefab = painted }, new BiomeInstance { BiomePrefab = faceted } }, true, out _);
        Assert.AreEqual(2 * (1 + painted.groundLayers.Count), textures.Count);

        faceted.groundLayers[0].texture = painted.groundLayers[0].texture;
        Assert.IsNull(GroundStyles.StyleOf(faceted), "of both");
    }

    [Test]
    public void TexturesOfOnesOwnStay()
    {
        var own = new Texture2D(4, 4) { name = "MyGrass" };
        made.Add(own);
        Biome biome = Make("Grassland", GroundStyles.Painted);
        biome.texture = own;
        var kept = new List<string>();
        Assert.IsTrue(GroundStyles.Change(biome, Faceted, kept), "its layers change");
        Assert.AreSame(own, biome.texture);
        CollectionAssert.AreEqual(new[] { "MyGrass" }, kept);
        Assert.AreEqual(Faceted, GroundStyles.StyleOf(biome));
    }

    [Test]
    public void AStyleThatThereIsNotIsPainted()
    {
        Assert.AreSame(BiomeMaker.GroundOf("Snow"), BiomeMaker.GroundOf("Snow", "Nonsense"));
        Assert.IsNull(GroundStyles.In(BiomeMaker.GroundOf("Snow"), "Nonsense"));
    }
}
#endif
