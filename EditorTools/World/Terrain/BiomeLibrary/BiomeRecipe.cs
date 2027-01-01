#if UNITY_EDITOR
using System;
using ProceduralDungeon;
using UnityEngine;

/// <summary>The shelves of the biome library.</summary>
public enum BiomeShelf { OpenLand, Woods, Dry, Cold, Wet, Magic, Sea }

/// <summary>
/// One ready-made biome: its land, climate, water and weather, its ground, and everything that grows and lies in it. Plants and pictures are
/// given by name, so that a recipe is only text and numbers until it is made (<see cref="BiomeMaker"/>). All of them are in <see cref="BiomeLibrary"/>.
/// </summary>
public sealed class BiomeRecipe
{
    /// <summary>What the biome is called. Its sounds, and the grass and trees that suit it, are chosen from the words in it.</summary>
    public string Name;
    /// <summary>What it is like, in a sentence.</summary>
    public string Text;
    public BiomeShelf Shelf;
    /// <summary>The texture that lies everywhere on its ground: a file name, without its ending.</summary>
    public string Ground;
    /// <summary>More textures of its ground, and where they show. A later one lies over the ones before it.</summary>
    public GroundPart[] Layers = new GroundPart[0];

    // The land.
    public BiomePlacement Placement = BiomePlacement.Land;
    public LandformType Landform;
    public float Amplitude, Frequency = 1f, Persistence = 0.4f, BaseElevation;

    // Where it is found: 0 = coldest and driest, 1 = hottest and wettest.
    public float Temperature = 0.5f, Moisture = 0.5f, TemperatureTolerance = 0.3f, MoistureTolerance = 0.3f;
    /// <summary>How often it is chosen where several biomes suit the climate. What it needs in a given world depends on the others there: see <see cref="Part"/>.</summary>
    public float Weight = 1f;
    /// <summary>How much of a world it is to have, next to the others: 1 = as much as each of them. The library weighs it so when it adds it (<see cref="BiomeBalance"/>).</summary>
    public float Part = 1f;

    public float ErosionResistance = 0.5f, RainfallErosion = 1f;

    // Water: how often there are lakes, ponds and springs, and the colours of the lakes and ponds (null = as everywhere).
    public float Lakes = 1f, Ponds = 1f, Springs = 1f;
    public WaterTint Water;

    public BiomeWeatherPreset Weather = BiomeWeatherPreset.FromClimate;
    /// <summary>How far it reaches along the sea (beaches only).</summary>
    public BiomeBeach Beach;

    /// <summary>How much of it stays open: a name of <see cref="PatternPresets"/>.</summary>
    public string Growth = PatternPresets.Woodland;
    /// <summary>What grows and lies in it.</summary>
    public BiomePart[] Parts = new BiomePart[0];

    /// <summary>The numbers of the land are for chunks this wide, the generator's usual size.</summary>
    private const float UsualChunk = 240f;

    /// <summary>
    /// Gives a biome this one's land, climate, water rules and weather. Its picture, its name and everything placed in it stay.
    /// <paramref name="chunk"/>: how wide the chunks of its world are. (The generator counts hills per chunk: with smaller ones they
    /// would be smaller, too, and as high as before.)
    /// </summary>
    public void Shape(Biome biome, float chunk = UsualChunk)
    {
        biome.placement = Placement;
        biome.landform = Landform;
        biome.amplitude = Amplitude;
        biome.frequency = Frequency * Mathf.Max(1f, chunk) / UsualChunk;
        biome.persistence = Persistence;
        biome.baseElevation = BaseElevation;
        biome.idealTemperature = Temperature;
        biome.idealMoisture = Moisture;
        biome.temperatureTolerance = TemperatureTolerance;
        biome.moistureTolerance = MoistureTolerance;
        biome.erosionResistance = ErosionResistance;
        biome.rainfallErosionMultiplier = RainfallErosion;
        biome.allowsWaterBodies = Lakes > 0f || Ponds > 0f || Springs > 0f;
        biome.lakeLikelihood = Lakes;
        biome.pondLikelihood = Ponds;
        biome.riverSpringLikelihood = Springs;
        biome.beach = Beach != null ? Beach.Copy() : new BiomeBeach();
        biome.weather ??= new BiomeWeather();
        biome.weather.ApplyPreset(Weather);
    }

    /// <summary>The heights that mobs of this biome live at: from below its hollows to above its peaks.</summary>
    public Vector2 Heights
    {
        get
        {
            switch (Placement)
            {
                case BiomePlacement.Ocean: return new Vector2(-80f, 0f);
                case BiomePlacement.Beach: return new Vector2(-4f, 12f);
                default: return new Vector2(Mathf.Min(0f, BaseElevation), Mathf.Max(20f, BaseElevation + 2.5f * Amplitude));
            }
        }
    }
}

/// <summary>A layer of a ready-made biome's ground: a texture by its file name, and where it shows.</summary>
public sealed class GroundPart
{
    public string Texture;
    public GroundLayer Layer;
}

/// <summary>The colours of a biome's own lakes and ponds.</summary>
public sealed class WaterTint
{
    public Color Shallow, Deep;
    /// <summary>How high their waves are, next to those of other lakes.</summary>
    public float Waves = 1f;
}

/// <summary>
/// Some of what is in a ready-made biome: things that follow the rules of one preset and share its density. Several of them with the same
/// preset stand side by side: a wood of oaks, and a tenth as many crystal trees in it.
/// </summary>
public sealed class BiomePart
{
    /// <summary>The rules it starts with: a name of <see cref="ObjectPresets"/>, or of <see cref="CoverPresets"/> for ground cover.</summary>
    public string Preset;
    /// <summary>How much of it there is, next to what the preset says.</summary>
    public float Amount = 1f;
    /// <summary>Plants, by the names of their prefabs without the number: "Oak" stands for Oak_01, Oak_02 and Oak_03.</summary>
    public string[] Plants = new string[0];
    /// <summary>Kinds of the library's own grass: see <see cref="BiomeGrass"/>.</summary>
    public string[] Grasses = new string[0];
    /// <summary>Rocks, shells and other things without a prefab: see <see cref="WorldProps"/>.</summary>
    public DungeonPrimitive[] Props = new DungeonPrimitive[0];
    /// <summary>Which versions of the <see cref="Props"/>; null = the first three.</summary>
    public int[] Versions;
    public StoneLook Stone;
    /// <summary>The <see cref="Props"/> are drawn as painted plants are: hundreds of them cost what a few prefabs do. For what nothing has to happen to.</summary>
    public bool Painted;
    /// <summary>... and move in the water like weed.</summary>
    public bool Sways;
    /// <summary>Grass and small plants that cover the ground, and no objects.</summary>
    public bool IsCover;
    /// <summary>The name others use for it in their relationships; null = the usual one of the preset.</summary>
    public string Tag;
    /// <summary>What is different from the preset.</summary>
    public Action<BiomeObject> Rules;
    public Action<GroundCover> CoverRules;

    /// <summary>Smaller or larger than the preset says.</summary>
    public BiomePart Sized(float from, float to) => With(o => o.scaleRange = new Vector2(from, to));

    /// <summary>Painted trees with leaves of other colours, between these two.</summary>
    public BiomePart Leaves(Color from, Color to, float amount = 0.85f, float groups = 22f) =>
        With(o => o.leafPaint = new LeafPaintRules { amount = amount, from = from, to = to, groupSize = groups });

    /// <summary>Props drawn as painted plants, so that there can be many of them.</summary>
    public BiomePart AsPlants(bool sways = false)
    {
        Painted = true;
        Sways = sways;
        return this;
    }

    public BiomePart Tagged(string tag)
    {
        Tag = tag;
        return this;
    }

    /// <summary>Only these versions of its props.</summary>
    public BiomePart Only(params int[] versions)
    {
        Versions = versions;
        return this;
    }

    public BiomePart With(Action<BiomeObject> rules)
    {
        Rules += rules;
        return this;
    }

    /// <summary>Ground cover in other colours: they multiply its own.</summary>
    public BiomePart Tinted(float r, float g, float b) => WithCover(c => c.tint = new Color(r, g, b, 1f));

    /// <summary>Larger or smaller ground cover (1 = as the plants are).</summary>
    public BiomePart Large(float from, float to) => WithCover(c =>
    {
        foreach (GroundCoverKind kind in c.kinds)
            kind.height = kind.width = new Vector2(from, to);
    });

    /// <summary>Taller or shorter ground cover (1 = as the grass is).</summary>
    public BiomePart Tall(float from, float to) => WithCover(c =>
    {
        foreach (GroundCoverKind kind in c.kinds)
            kind.height = new Vector2(from, to);
    });

    public BiomePart WithCover(Action<GroundCover> rules)
    {
        CoverRules += rules;
        return this;
    }
}
#endif
