using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One <see cref="GroundCover"/> of a biome, compiled for the worker threads: where it grows
/// (<see cref="SiteRules"/>), and what the Grass Painter's planter needs to plant it. Read-only once built.
/// </summary>
public sealed class CoverLayer
{
    /// <summary>Most tufts per square metre a cover can ask for, whatever multiplies its density.</summary>
    public const float DensestGrass = 100f;

    /// <summary>Its number in <see cref="PlacementPlan.Covers"/>.</summary>
    public readonly int Index;
    public readonly GroundCover Def;
    /// <summary>The biome that lists it.</summary>
    public readonly Biome Owner;
    public readonly int Seed, Salt;
    public readonly SiteRules Site;
    /// <summary>Its kinds of grass; <see cref="GrassSeed.Type"/> is a number in <see cref="PlacementPlan.GrassTypes"/>.</summary>
    public readonly List<GrassSeed> Seeds = new List<GrassSeed>();
    /// <summary>Tufts per square metre in the thickest spots; shares (see <see cref="CoverMap"/>) are parts of this.</summary>
    public readonly float Density;
    /// <summary>What the clearings, patches and noise multiply its density with at most: a share of 1 / this is the density as set.</summary>
    public readonly float Peak = 1f;
    /// <summary>Colour factors of its tufts.</summary>
    public readonly Color Tint;

    /// <param name="key">A stable identity for its random numbers: its biome and name (and which copy).</param>
    /// <param name="density">The generator's factor on every cover's density.</param>
    public CoverLayer(PlacementPlan plan, Biome owner, GroundCover def, string key, int index, float density)
    {
        Index = index;
        Def = def;
        Owner = owner;
        Seed = def.seed.useWorldSeed ? plan.WorldSeed : def.seed.fixedSeed;
        Salt = PlacementRandom.StableHash("cover/" + key) ^ def.seed.seedOffset * 0x3C6EF372;
        Site = SiteRules.From(plan, owner, def);
        Tint = def.tint;

        for (int b = 0; b < plan.Biomes.Count; b++)
            if (Site.AllowedBiome[b])
                Peak = Mathf.Max(Peak, plan.Patterns[b].HighestFactor(def.pattern));
        Density = Mathf.Clamp(def.density * density * Peak, 0.01f, DensestGrass);

        foreach (GroundCoverKind kind in def.kinds)
        {
            if (kind == null || kind.type == null || !kind.type.Ready || kind.share <= 0f)
                continue;
            int number = plan.GrassTypes.IndexOf(kind.type);
            if (number < 0)
            {
                number = plan.GrassTypes.Count;
                plan.GrassTypes.Add(kind.type);
            }
            Vector2 height = Vector2.Scale(kind.type.heightRange, kind.height), width = Vector2.Scale(kind.type.widthRange, kind.width);
            Seeds.Add(new GrassSeed
            {
                Type = number, Weight = kind.share,
                HeightMin = Mathf.Max(0.02f, height.x), HeightMax = Mathf.Max(0.02f, height.y),
                WidthMin = Mathf.Max(0.02f, width.x), WidthMax = Mathf.Max(0.02f, width.y),
            });
        }
    }

    /// <summary>Sets the Grass Painter's planter up for this cover.</summary>
    public void SetUp(GrassPlanter planter)
    {
        planter.Density = Density;
        planter.Patchiness = Mathf.Clamp01(Def.patchiness);
        planter.PatchSize = Mathf.Max(0.5f, Def.patchSize);
        planter.R = Tint.r;
        planter.G = Tint.g;
        planter.B = Tint.b;
        planter.Seed = GrassScatter.Hash((uint)Seed, (uint)Salt, 0x51F15EEDu);
        planter.Seeds.Clear();
        planter.Seeds.AddRange(Seeds);
    }
}

/// <summary>
/// How much of each ground cover grows where in a chunk: a grid of shares per cover, worked out together with the chunk's
/// objects (<see cref="ObjectPlacementEngine.Cover"/>) and kept with them. The grass itself is only planted around the
/// viewer (see <see cref="GroundCoverStreamer"/>), from these maps.
/// </summary>
public sealed class CoverMap
{
    /// <summary>World units between two values: fine enough for a belt of reeds, coarse enough to be small.</summary>
    public const int Step = 2;

    public readonly int OriginX, OriginZ;
    /// <summary>Values per side; the last ones lie on the next chunk's edge.</summary>
    public readonly int Side;
    /// <summary>Per cover (as in <see cref="PlacementPlan.Covers"/>), row by row: 0 = none, 255 = its full density. Null = none of it in this chunk.</summary>
    public readonly byte[][] Shares;

    public CoverMap(int originX, int originZ, int span, int covers)
    {
        OriginX = originX;
        OriginZ = originZ;
        Side = (span + Step - 1) / Step + 1;
        Shares = new byte[covers][];
    }

    /// <summary>The share of a cover at a world position (0-1), read between the values.</summary>
    public float Share(int cover, float x, float z)
    {
        byte[] shares = Shares[cover];
        if (shares == null)
            return 0f;
        float u = Mathf.Clamp((x - OriginX) / Step, 0f, Side - 1), v = Mathf.Clamp((z - OriginZ) / Step, 0f, Side - 1);
        int x0 = Mathf.Min((int)u, Side - 2), z0 = Mathf.Min((int)v, Side - 2);
        float fx = u - x0, fz = v - z0;
        int at = z0 * Side + x0;
        float low = shares[at] + (shares[at + 1] - shares[at]) * fx;
        float high = shares[at + Side] + (shares[at + Side + 1] - shares[at + Side]) * fx;
        return (low + (high - low) * fz) * (1f / 255f);
    }

    /// <summary>
    /// The part of a rectangle (world x, z) in which a cover has any share at all; false when there is none. The area is
    /// a little too large rather than too small.
    /// </summary>
    public bool Part(int cover, ref float minX, ref float minZ, ref float maxX, ref float maxZ)
    {
        byte[] shares = Shares[cover];
        if (shares == null)
            return false;
        int x0 = Mathf.Clamp(Mathf.FloorToInt((minX - OriginX) / Step), 0, Side - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - OriginX) / Step), 0, Side - 1);
        int z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - OriginZ) / Step), 0, Side - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - OriginZ) / Step), 0, Side - 1);
        int left = int.MaxValue, right = int.MinValue, low = int.MaxValue, high = int.MinValue;
        for (int j = z0; j <= z1; j++)
        {
            for (int i = x0; i <= x1; i++)
            {
                if (shares[j * Side + i] == 0)
                    continue;
                if (i < left) left = i;
                if (i > right) right = i;
                if (j < low) low = j;
                high = j;
            }
        }
        if (left > right)
            return false;
        // Between a value and its neighbour without any there is still some.
        minX = Mathf.Max(minX, OriginX + (left - 1) * Step);
        maxX = Mathf.Min(maxX, OriginX + (right + 1) * Step);
        minZ = Mathf.Max(minZ, OriginZ + (low - 1) * Step);
        maxZ = Mathf.Min(maxZ, OriginZ + (high + 1) * Step);
        return minX < maxX && minZ < maxZ;
    }

    /// <summary>The average share of a cover over the chunk.</summary>
    public float Average(int cover)
    {
        byte[] shares = Shares[cover];
        if (shares == null)
            return 0f;
        long sum = 0;
        foreach (byte share in shares)
            sum += share;
        return sum / (255f * shares.Length);
    }
}
