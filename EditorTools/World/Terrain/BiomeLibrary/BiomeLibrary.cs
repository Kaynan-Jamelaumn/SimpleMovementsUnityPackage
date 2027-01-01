#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralDungeon;
using UnityEngine;

/// <summary>Some ready-made biomes that go well together in one world.</summary>
public sealed class BiomeSet
{
    public string Name, Text;
    public string[] Biomes;
}

/// <summary>
/// The ready-made biomes, from grassland to the deep sea. Each one is complete: the shape of its land, its climate, water and weather, a
/// painted ground, and what grows and lies in it, with the rules that say where. The window (World ▸ Biome Library) and the menus of the
/// Terrain Generator show them, <see cref="BiomeMaker"/> makes them.
/// <para>To add one of your own, copy one of the recipes in BiomeLibrary.Land.cs, BiomeLibrary.Magic.cs or BiomeLibrary.Sea.cs and change it. The names are those of
/// your prefabs without the number, and it appears in the window and the menus by itself.</para>
/// </summary>
public static partial class BiomeLibrary
{
    /// <summary>The terrain's shader can tell this many biomes of one world apart.</summary>
    public const int MostBiomes = 32;

    private static List<BiomeRecipe> all;

    /// <summary>All of them, shelf by shelf.</summary>
    public static IReadOnlyList<BiomeRecipe> All => all ??= Land().Concat(Magic()).Concat(Sea()).OrderBy(r => r.Shelf).ToList();

    public static BiomeRecipe Named(string name) => All.FirstOrDefault(r => r.Name == name);

    public static string NameOf(BiomeShelf shelf)
    {
        switch (shelf)
        {
            case BiomeShelf.OpenLand: return "Open Land";
            case BiomeShelf.Woods: return "Woods";
            case BiomeShelf.Dry: return "Dry Land";
            case BiomeShelf.Cold: return "Cold And High";
            case BiomeShelf.Wet: return "Wet Land";
            case BiomeShelf.Magic: return "Magic";
            default: return "Beaches And Sea";
        }
    }

    public static readonly IReadOnlyList<BiomeSet> Sets = new[]
    {
        new BiomeSet { Name = "Natural World", Text = "Everything a believable world needs: grassland, plains, woods, desert, dunes, swamp, mountains, taiga, tundra, snow, beaches and a sea with a reef.",
            Biomes = new[] { "Grassland", "Plains", "Forest", "Desert", "Dunes", "Swamp", "Mountains", "Taiga", "Tundra", "Snowy Plains", "Beach", "Rocky Shore", "Deep Sea", "Coral Reef" } },
        new BiomeSet { Name = "Natural And Magic", Text = "The natural world, and in it an enchanted, a mushroom and a corrupted dark forest.",
            Biomes = new[] { "Grassland", "Plains", "Forest", "Desert", "Dunes", "Swamp", "Mountains", "Taiga", "Tundra", "Snowy Plains", "Enchanted Forest", "Mushroom Forest", "Corrupted Dark Forest",
                "Beach", "Rocky Shore", "Deep Sea", "Coral Reef" } },
        new BiomeSet { Name = "Warm Islands", Text = "Jungle, savanna and bamboo behind white beaches, and before them lagoons, reefs, meadows of seagrass and a sunken town.",
            Biomes = new[] { "Jungle", "Savanna", "Bamboo Grove", "Flower Meadow", "Volcanic", "Beach", "Tropical Lagoon", "Coral Reef", "Seagrass Meadow", "Sunken Ruins", "Deep Sea" } },
        new BiomeSet { Name = "Frozen North", Text = "Taiga, snowy woods, tundra and glaciers by a cold sea with icebergs and forests of kelp.",
            Biomes = new[] { "Taiga", "Snowy Forest", "Snowy Plains", "Tundra", "Glacier Valleys", "Mountains", "Rocky Shore", "Frozen Sea", "Kelp Sea", "Sea Ravines" } },
        new BiomeSet { Name = "Fairy Tale", Text = "Blossoms, giant mushrooms, crystals and an enchanted forest - and a corrupted one.",
            Biomes = new[] { "Flower Meadow", "Blossom Grove", "Enchanted Forest", "Mushroom Forest", "Crystal Grove", "Corrupted Dark Forest", "Autumn Forest", "Beach", "Tropical Lagoon", "Coral Reef", "Glowing Deep" } },
    };

    // ------------------------------------------------------------------ the words the recipes are written in

    // Object presets.
    private const string Wood = "Forest Tree", Lone = "Lone Tree", Dead = "Dead Tree", Bank = "Riverside Tree", Seaside = "Palm / Beach Tree", Ancient = "Ancient Tree", Log = "Fallen Log", Stump = "Stump",
        Shrub = "Bush", Berries = "Berry Bush", Herb = "Wild Herb", Cactus = "Cactus", Lily = "Water Lily", Kelp = "Seaweed / Kelp", Coral = "Coral", Shells = "Sea Shells", Driftwood = "Beach Driftwood",
        Rock = "Small Rock", Boulder = "Boulder", Scree = "Scree", Hilltop = "Hilltop Structure", Valley = "Valley Landmark";

    /// <summary>Plants with these rules: painted trees where they can be, else copies of their prefabs.</summary>
    private static BiomePart Grow(string preset, float amount, params string[] plants) => new BiomePart { Preset = preset, Amount = amount, Plants = plants };

    /// <summary>The library's own grass, as ground cover.</summary>
    private static BiomePart Grass(string preset, float amount, params string[] kinds) => new BiomePart { Preset = preset, Amount = amount, Grasses = kinds, IsCover = true };

    /// <summary>Small plants that cover the ground. (Drawn as they were modelled, so there must not be too many of them.)</summary>
    private static BiomePart Cover(string preset, float amount, params string[] plants) => new BiomePart { Preset = preset, Amount = amount, Plants = plants, IsCover = true };

    /// <summary>Rocks and other things without a prefab of their own.</summary>
    private static BiomePart Put(string preset, float amount, StoneLook stone, params DungeonPrimitive[] props) => new BiomePart { Preset = preset, Amount = amount, Stone = stone, Props = props };

    /// <summary>The usual stones of a biome: small ones, and a boulder here and there. (Two of the five have a cap of moss, snow or sand.)</summary>
    private static BiomePart[] Stones(StoneLook stone, float small, float large) => new[]
    {
        Put(Rock, small, stone, DungeonPrimitive.Boulder).Only(0, 2, 4).Sized(0.25f, 0.8f),
        Put(Boulder, large, stone, DungeonPrimitive.Boulder).Only(0, 1, 2, 3).Sized(1.2f, 3.2f),
    };

    private static BiomePart[] Parts(params object[] parts) => parts.SelectMany(p => p is BiomePart one ? new[] { one } : (BiomePart[])p).ToArray();

    // Grounds: what lies over the first texture. (A cliff's picture is made larger, so that one does not see it again and again on a mountain.)
    private static GroundPart[] Over(params GroundPart[] layers) => layers;

    private static GroundPart Lay(string texture, GroundLayer layer) => new GroundPart { Texture = texture, Layer = layer };

    /// <summary>In patches about so large that cover this share of the ground.</summary>
    private static GroundPart Patch(string texture, float share, float size, float softness = 0.35f) => Lay(texture, GroundLayer.Patches(null, share, size, softness));

    /// <summary>On ground steeper than this (degrees).</summary>
    private static GroundPart Cliff(string texture, float from = 30f, float to = 42f, float scale = 1.7f) => Lay(texture, GroundLayer.At(GroundPlace.Slopes, null, from, to, 1f, 7f, scale));

    /// <summary>On the heights (world Y).</summary>
    private static GroundPart Peak(string texture, float from, float to) => Lay(texture, GroundLayer.At(GroundPlace.High, null, from, to, 1f, 14f));

    /// <summary>In the hollows (world Y): all of it below the first height, none above the second.</summary>
    private static GroundPart Hollow(string texture, float from, float to, float amount = 1f) => Lay(texture, GroundLayer.At(GroundPlace.Low, null, from, to, amount, 9f));

    /// <summary>By the water, from this wet on (0-1).</summary>
    private static GroundPart Shore(string texture, float from, float to) => Lay(texture, GroundLayer.At(GroundPlace.Wet, null, from, to, 1f, 5f));

    private static Color Rgb(int hex) => new Color((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f, 1f);

    private static WaterTint Tint(int shallow, int deep, float waves = 1f) => new WaterTint { Shallow = Rgb(shallow), Deep = Rgb(deep), Waves = waves };

    // ------------------------------------------------------------------ rules that come up again and again

    /// <summary>In valleys and on the lower slopes: below the tree line.</summary>
    private static void BelowTheTreeLine(BiomeObject o)
    {
        o.altitude.terrainPosition = TerrainPosition.LowerSlopes;
        o.altitude.positionStrength = 0.75f;
        o.altitude.reliefRadius = 60f;
    }

    /// <summary>Flowers not only in clearings: in large patches over all of it.</summary>
    private static void EverywhereInPatches(GroundCover c)
    {
        c.pattern.clearings = ClearingResponse.Ignores;
        c.densityNoise.coverage = 0.7f;
    }

    /// <summary>Only on dry sand, behind the reach of the waves.</summary>
    private static void BehindTheSurf(BiomeObject o)
    {
        o.water.placement = WaterPlacement.AwayFromWater;
        o.water.bodies = WaterBodyMask.Ocean;
        o.water.minWaterDistance = 12f;
    }
}
#endif
