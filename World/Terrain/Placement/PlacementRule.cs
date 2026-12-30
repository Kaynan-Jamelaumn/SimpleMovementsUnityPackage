using UnityEngine;

/// <summary>
/// A placement rule of your own, as an asset: derive from this, create the asset, and add it to an object's or a ground
/// cover's Own Rules in the Terrain Generator - nothing in the placement system has to change. It is asked for every
/// spot that passed the built-in rules, and answers how suitable the spot is.
/// <code>
/// [CreateAssetMenu(menuName = "My Game/Placement/Near The Equator")]
/// public class NearTheEquator : PlacementRule
/// {
///     public float width = 2000f;
///     public override float Evaluate(in PlacementSpot spot) => 1f - Mathf.Clamp01(Mathf.Abs(spot.Z) / width);
/// }
/// </code>
/// <see cref="Evaluate"/> runs on worker threads, for several chunks at once: it may only read plain fields and the
/// spot, never call Unity objects (textures, transforms, Random) - copy what it needs from those in
/// <see cref="Prepare"/>. It must always give the same answer for the same spot, or the world would differ between
/// visits and between players.
/// </summary>
public abstract class PlacementRule : ScriptableObject
{
    /// <summary>Called on the main thread whenever the rules are compiled, before any <see cref="Evaluate"/>: read textures, bake curves.</summary>
    public virtual void Prepare()
    {
    }

    /// <summary>How suitable the spot is: 0 = never here, 1 = as likely as the other rules make it, values between make it rarer.</summary>
    public abstract float Evaluate(in PlacementSpot spot);
}

/// <summary>What a <see cref="PlacementRule"/> gets to know about a spot.</summary>
public readonly struct PlacementSpot
{
    private readonly PlacementPlan plan;
    private readonly PlacementEnvironment environment;
    private readonly int biomeIndex;
    private readonly SiteInfo site;

    /// <summary>World position.</summary>
    public readonly float X, Z;

    internal PlacementSpot(PlacementPlan plan, PlacementEnvironment environment, int biomeIndex, in SiteInfo site, float x, float z)
    {
        this.plan = plan;
        this.environment = environment;
        this.biomeIndex = biomeIndex;
        this.site = site;
        X = x;
        Z = z;
    }

    /// <summary>Height of the ground (world Y).</summary>
    public float Height => site.Ground;
    public Vector3 Normal => site.Normal;
    /// <summary>Slope of the ground in degrees.</summary>
    public float Slope => site.Slope;
    public Biome Biome => biomeIndex >= 0 ? plan.Biomes[biomeIndex] : null;
    /// <summary>The water covering the spot (None on dry land).</summary>
    public WaterBodyType Water => site.Water;
    /// <summary>Depth of the water here (0 on dry land).</summary>
    public float WaterDepth => site.WaterDepth;
    /// <summary>The world's seed, for rules with a pattern of their own (see <see cref="Noise"/>).</summary>
    public int WorldSeed => plan.WorldSeed;

    /// <summary>Distance to the nearest water of these kinds (0 on it, very far when there is none near).</summary>
    public float WaterDistance(WaterBodyMask bodies = WaterBodyMask.All) => environment.WaterDistance(X, Z, bodies);

    /// <summary>In water: how far out from the shore. 0 on land.</summary>
    public float ShoreDistance => environment.ShoreDistance(X, Z);

    /// <summary>Distance to the nearest ground steeper than the generator's Cliff Angle.</summary>
    public float CliffDistance => environment.CliffDistance(X, Z);

    /// <summary>Height above the nearest water level, very high when there is none near.</summary>
    public float HeightAboveWater
    {
        get
        {
            float level = environment.NearestWaterLevel(X, Z);
            return float.IsNaN(level) ? PlacementFields.FarDistance : site.Ground - level;
        }
    }

    /// <summary>How wet the ground is from water near it (0-1).</summary>
    public float GroundWetness => environment.GroundWetness(X, Z);

    /// <summary>Climate: temperature (0 cold - 1 hot) and moisture (0 dry - 1 wet), with the terrain's influence.</summary>
    public void Climate(out float temperature, out float moisture) => environment.Climate(X, Z, out temperature, out moisture);

    /// <summary>How open the biome is here: 0 = grown over, 1 = inside a clearing (see <see cref="VegetationPattern"/>).</summary>
    public float Clearing => biomeIndex >= 0 && plan.Patterns != null ? plan.Patterns[biomeIndex].Clearing(X, Z, plan.WorldSeed) : 0f;

    /// <summary>Smooth noise in 0-1 with patches of about <paramref name="size"/> world units, the same for everyone in this world.</summary>
    public float Noise(float size, int salt = 0, int octaves = 2) =>
        PlacementRandom.Noise(X / Mathf.Max(0.5f, size), Z / Mathf.Max(0.5f, size), plan.WorldSeed, salt ^ 0x5D1F0A7, octaves);
}
