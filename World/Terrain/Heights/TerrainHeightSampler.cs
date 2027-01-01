using System.Collections.Generic;
using UnityEngine;
using System.Linq;

/// <summary>
/// Samples the deterministic base terrain (biome-blended land height, then ocean/coast shaping and
/// volcanoes) at any world position. <see cref="HeightGenerator"/> builds each chunk from exactly these
/// functions, and the water feature generators (<see cref="LakeGenerator"/>, <see cref="RiverGenerator"/>)
/// use the same ones to pick lake sites and trace rivers - so a feature is always placed against the
/// same terrain it ends up carved into, no matter which chunk asks first.
///
/// Biomes come in placement roles (<see cref="BiomePlacement"/>): land biomes form the normal Voronoi
/// layout; ocean biomes form their own, separate layout under the sea (which shapes the seafloor and, via
/// <see cref="GetTextureBlend"/>, takes over texturing at the coastline); beach biomes are painted along the
/// sandy stretches of the coast (see <see cref="Beaches"/>); a volcanic biome is painted over volcanoes.
/// </summary>
public sealed class TerrainHeightSampler
{
    // The ocean biome layout is the same Voronoi layout function, looked up this far east, so it gets its
    // own independent cells (and cache entries). It is looked up at a reduced scale so ocean provinces
    // are a few times larger than land biome cells, as seafloor regions are.
    private const float OceanLayerOffset = 262144f;
    private const float OceanLayerScale = 2.5f;

    private readonly TerrainGenerator terrainGenerator;
    private readonly List<Biome> availableBiomes;
    private readonly List<Biome> oceanBiomes;
    private readonly Biome volcanicBiome;
    private readonly Beaches beaches;
    private readonly float inverseChunkSize;
    private readonly float boundaryMaxSlopeTangent;
    private readonly WaterSettings water;
    private readonly LandformSettings landforms;
    private readonly VoronoiBiomeGenerator.LayoutOptions layout;
    private readonly VoronoiBiomeGenerator.LayoutOptions oceanLayout;

    public TerrainHeightSampler(TerrainGenerator terrainGenerator, WaterSettings water)
    {
        this.terrainGenerator = terrainGenerator;
        this.water = water;
        // An entry without its Biome asset (just added in the inspector) is left out until it has one.
        List<Biome> all = terrainGenerator.BiomeDefinitions.Where(d => d != null && d.BiomePrefab != null).Select(d => d.BiomePrefab).ToList();
        availableBiomes = all.Where(b => b.placement == BiomePlacement.Land).ToList();
        if (availableBiomes.Count == 0)
            availableBiomes = all;

        List<Biome> ocean = all.Where(b => b.placement == BiomePlacement.Ocean).ToList();
        oceanBiomes = ocean.Count > 0 && water != null && water.OceansEnabled ? ocean : null;
        volcanicBiome = all.FirstOrDefault(b => b.placement == BiomePlacement.Volcanic);

        inverseChunkSize = 1f / terrainGenerator.ChunkSize;
        boundaryMaxSlopeTangent = terrainGenerator.BiomeBoundaryMaxSlopeTangent;
        landforms = LandformSettings.From(terrainGenerator);
        beaches = Beaches.Create(terrainGenerator, all, water, landforms);
        layout = terrainGenerator.BiomeLayout;
        // The ocean layout is looked up at shifted positions, where the terrain climate would read the wrong place.
        oceanLayout = layout != null ? layout.WithoutClimate() : null;
        massifs = MountainMassifs.Create(terrainGenerator, availableBiomes, landforms, NearestLandBiome, LandBiomesInArea);
        landforms.Massifs = massifs;
    }

    private readonly MountainMassifs massifs;

    /// <summary>The land biome owning a position (nearest Voronoi point of the land layout).</summary>
    private Biome NearestLandBiome(float x, float y)
    {
        TerrainGenerator tg = terrainGenerator;
        return VoronoiBiomeGenerator.GetBiomeAtPosition(new Vector2(x, y), tg.VoronoiScale, tg.NumVoronoiPoints, availableBiomes, tg.VoronoiSeed,
            tg.useWeightedBiome, tg.UseNaturalClimatePlacement, tg.ClimateNoiseScale, tg.VoronoiWarpStrength, tg.VoronoiWarpScale,
            tg.BiomeClusterStrength, tg.BiomeClusterRadius, tg.BiomeRepeatPenalty, layout);
    }

    private void LandBiomesInArea(Vector2 min, Vector2 max, HashSet<Biome> into)
    {
        TerrainGenerator tg = terrainGenerator;
        VoronoiBiomeGenerator.GetBiomesInArea(min, max, tg.VoronoiScale, tg.NumVoronoiPoints, availableBiomes, tg.VoronoiSeed,
            tg.useWeightedBiome, tg.UseNaturalClimatePlacement, tg.ClimateNoiseScale, tg.VoronoiWarpStrength, tg.VoronoiWarpScale,
            tg.BiomeClusterStrength, tg.BiomeClusterRadius, tg.BiomeRepeatPenalty, layout, into);
    }

    /// <summary>Signed distance to the edge of the mountain territory (world units, + inside); float.MinValue without mountains.</summary>
    public float MountainDepth(float x, float y)
    {
        return massifs != null ? massifs.Depth(x, y) : float.MinValue;
    }

    /// <summary>True when ocean, beach or volcanic biomes change texturing (see <see cref="GetTextureBlend"/>).</summary>
    public bool HasSpecialBiomes => oceanBiomes != null || beaches != null || (volcanicBiome != null && landforms.VolcanoesEnabled);

    /// <summary>The land biome blend (the normal Voronoi layout) at a world position.</summary>
    public List<VoronoiBiomeGenerator.BiomeWeight> GetBlend(float x, float y)
    {
        var blend = new List<VoronoiBiomeGenerator.BiomeWeight>(2);
        GetBlend(x, y, blend);
        return blend;
    }

    /// <summary>
    /// <see cref="GetBlend(float, float)"/> written into <paramref name="into"/> (cleared first). For code that looks up
    /// many positions: it reuses one list (<see cref="VoronoiBiomeGenerator.BlendLists"/>) instead of getting a new one each time.
    /// </summary>
    public void GetBlend(float x, float y, List<VoronoiBiomeGenerator.BiomeWeight> into)
    {
        Layout(into, false, out _, availableBiomes, new Vector2(x, y), layout);
    }

    /// <summary>
    /// For each land biome near a position, how much farther its nearest Voronoi point is than the nearest one
    /// (0 for the biome owning the position); half of it is roughly the distance to that biome's border.
    /// See <see cref="VoronoiBiomeGenerator.GetBiomeGaps"/>.
    /// </summary>
    public void GetBiomeGaps(float x, float y, List<KeyValuePair<Biome, float>> into)
    {
        TerrainGenerator tg = terrainGenerator;
        VoronoiBiomeGenerator.GetBiomeGaps(new Vector2(x, y), tg.VoronoiScale, tg.NumVoronoiPoints, availableBiomes, tg.VoronoiSeed,
            tg.useWeightedBiome, tg.UseNaturalClimatePlacement, tg.ClimateNoiseScale, tg.VoronoiWarpStrength, tg.VoronoiWarpScale,
            tg.BiomeClusterStrength, tg.BiomeClusterRadius, tg.BiomeRepeatPenalty, layout, into);
    }

    private void GetOceanBlend(float x, float y, List<VoronoiBiomeGenerator.BiomeWeight> into)
    {
        Layout(into, false, out _, oceanBiomes, new Vector2(x / OceanLayerScale + OceanLayerOffset, y / OceanLayerScale), oceanLayout);
    }

    /// <summary>
    /// The blend of a biome layout at a position, written into <paramref name="into"/>. With <paramref name="findNearest"/>,
    /// <paramref name="nearest"/> is also the biome owning the position (what GetBiomeAtPosition returns for this layout).
    /// </summary>
    private void Layout(List<VoronoiBiomeGenerator.BiomeWeight> into, bool findNearest, out Biome nearest, List<Biome> biomes, Vector2 position,
        VoronoiBiomeGenerator.LayoutOptions options)
    {
        TerrainGenerator tg = terrainGenerator;
        VoronoiBiomeGenerator.GetBiomeBlend(
            into,
            findNearest,
            out nearest,
            position,
            tg.VoronoiScale,
            tg.NumVoronoiPoints,
            biomes,
            tg.VoronoiSeed,
            tg.useWeightedBiome,
            tg.UseNaturalClimatePlacement,
            tg.ClimateNoiseScale,
            tg.VoronoiWarpStrength,
            tg.VoronoiWarpScale,
            tg.BiomeBlendRange,
            tg.BiomeClusterStrength,
            tg.BiomeClusterRadius,
            tg.BiomeRepeatPenalty,
            tg.Octaves,
            boundaryMaxSlopeTangent,
            options
        );
    }

    public float LandHeight(List<VoronoiBiomeGenerator.BiomeWeight> blend, float x, float y, out float relief)
    {
        float height = LandformGenerator.LandHeight(blend, x, y, landforms, out relief);
        if (massifs != null)
        {
            // Mountain massifs rise out of whatever land is there (their foothills reach past the territory's edge).
            float mountain = massifs.Height(x, y);
            height += mountain;
            relief += mountain;
        }
        return height;
    }

    /// <summary>
    /// Everything applied on top of the biome-blended land height: ocean/coast shaping (cliffs, sea stacks,
    /// an ocean biome's seafloor) and volcanoes. <paramref name="landSide"/> is the continent field
    /// (<see cref="OceanGenerator.LandSide"/>), float.MaxValue when oceans are off.
    /// </summary>
    public float ShapeLand(float x, float y, float land, float relief, out float landSide)
    {
        float height = ShapeCoast(x, y, land, relief, out landSide);
        return VolcanoGenerator.Apply(landforms, this, x, y, height, landSide < float.MaxValue ? landSide / CoastStrip : 1f);
    }

    /// <summary>How far (in units of the continent field) the land takes to go over from the beach into its own shape; 0 = no oceans.</summary>
    internal float CoastStrip => water != null && water.OceansEnabled ? water.CoastBlendWidth * water.ContinentGradient : 0f;

    private float ShapeCoast(float x, float y, float land, float relief, out float landSide)
    {
        landSide = float.MaxValue;
        if (water == null || !water.OceansEnabled)
            return land;

        landSide = OceanGenerator.LandSide(water, x, y);
        float seafloor = float.NaN;
        if (landSide < 0f && oceanBiomes != null)
        {
            List<VoronoiBiomeGenerator.BiomeWeight> ocean = VoronoiBiomeGenerator.BlendLists.Rent();
            try
            {
                GetOceanBlend(x, y, ocean);
                seafloor = LandformGenerator.LandHeight(ocean, x, y, landforms, out _);
            }
            finally
            {
                VoronoiBiomeGenerator.BlendLists.Return(ocean);
            }
        }
        if (beaches == null || landSide <= 0f)
            return OceanGenerator.ShapeHeight(water, x, y, land, relief, landSide, seafloor, 0f, beaches != null && beaches.OnIslands);
        float coast = OceanGenerator.ShapeHeight(water, x, y, land, relief, landSide, seafloor, beaches.HeldBack(x, y, landSide));
        return beaches.WithDunes(x, y, landSide, coast);
    }

    /// <summary>The continent field (<see cref="OceanGenerator.LandSide"/>) exactly as <see cref="ShapeLand"/> reports it.</summary>
    public float LandSideAt(float x, float y)
    {
        if (water == null || !water.OceansEnabled)
            return float.MaxValue;
        return OceanGenerator.LandSide(water, x, y);
    }

    /// <summary>Terrain height before erosion and before any lake/river carving.</summary>
    public float SampleBaseHeight(float x, float y)
    {
        float land = BlendedLandHeight(x, y, out float relief);
        return ShapeLand(x, y, land, relief, out _);
    }

    /// <summary>Base terrain without volcanoes - what a volcano is built on top of.</summary>
    public float SamplePreVolcanoHeight(float x, float y)
    {
        float land = BlendedLandHeight(x, y, out float relief);
        return ShapeCoast(x, y, land, relief, out _);
    }

    /// <summary><see cref="LandHeight"/> of the land blend at a position (looked up into a reused list).</summary>
    private float BlendedLandHeight(float x, float y, out float relief)
    {
        List<VoronoiBiomeGenerator.BiomeWeight> blend = VoronoiBiomeGenerator.BlendLists.Rent();
        try
        {
            GetBlend(x, y, blend);
            return LandHeight(blend, x, y, out relief);
        }
        finally
        {
            VoronoiBiomeGenerator.BlendLists.Return(blend);
        }
    }

    /// <summary>
    /// Biome blend for texturing and objects: the land layout, handing over to the ocean biome layout
    /// along the coastline (within about 10 units of the waterline) when there are ocean biomes, to the
    /// beach biomes along sandy coasts and round islands, and to the volcanic biome over volcanoes. Sorted
    /// by weight, largest first; identical to <see cref="GetBlend"/> when there are no ocean, beach or
    /// volcanic biomes.
    /// </summary>
    public List<VoronoiBiomeGenerator.BiomeWeight> GetTextureBlend(float x, float y)
    {
        var result = new List<VoronoiBiomeGenerator.BiomeWeight>(4);
        GetTextureBlend(x, y, result);
        return result;
    }

    /// <summary>
    /// <see cref="GetTextureBlend(float, float)"/> written into <paramref name="into"/> (cleared first), for code that
    /// looks up many positions and reuses one list (<see cref="VoronoiBiomeGenerator.BlendLists"/>).
    /// </summary>
    public void GetTextureBlend(float x, float y, List<VoronoiBiomeGenerator.BiomeWeight> into)
    {
        if (HasSpecialBiomes)
            SpecialTextureBlend(x, y, into);
        else
            GetBlend(x, y, into);
    }

    /// <summary>
    /// Both of a cell's biome lookups at once: fills <paramref name="into"/> as <see cref="GetTextureBlend(float, float, List{VoronoiBiomeGenerator.BiomeWeight})"/>
    /// does and returns what <see cref="SampleBiome"/> returns. Without ocean or volcanic biomes those are two
    /// searches of the same Voronoi points from the same (warped) position - done here as one.
    /// </summary>
    public Biome GetTextureBlendAndBiome(float x, float y, List<VoronoiBiomeGenerator.BiomeWeight> into)
    {
        if (HasSpecialBiomes)
        {
            SpecialTextureBlend(x, y, into);
            return into.Count > 0 ? into[0].Biome : null;
        }

        Layout(into, true, out Biome nearest, availableBiomes, new Vector2(x, y), layout);
        return nearest;
    }

    // The texture blend's working list of (biome, weight), one per thread.
    [System.ThreadStatic] private static List<KeyValuePair<Biome, float>> scratchWeights;

    /// <summary>The texture blend with ocean, beach and/or volcanic biomes (see <see cref="GetTextureBlend(float, float)"/>).</summary>
    private void SpecialTextureBlend(float x, float y, List<VoronoiBiomeGenerator.BiomeWeight> into)
    {
        List<KeyValuePair<Biome, float>> weights = scratchWeights ?? new List<KeyValuePair<Biome, float>>(8);
        scratchWeights = null;   // taken while in use: a lookup made from inside this one would get its own
        List<VoronoiBiomeGenerator.BiomeWeight> blend = VoronoiBiomeGenerator.BlendLists.Rent();
        try
        {
            weights.Clear();
            GetBlend(x, y, blend);
            float landFactor = 1f, beach = 0f;
            float[] cover = null;
            if (oceanBiomes != null || beaches != null)
            {
                float side = OceanGenerator.LandSide(water, x, y), inland = 0f;
                if (beaches != null)
                    beach = beaches.At(this, x, y, side, out cover, out inland);
                // (Behind the beach of an island there is land again, not the seabed it rises from.)
                if (oceanBiomes != null)
                    landFactor = Mathf.Max(WaterGenerator.SmoothStep01((side / water.ContinentGradient + 10f) / 20f), inland);
            }
            float rest = 1f - beach;
            for (int i = 0; i < blend.Count; i++)
                AddWeight(weights, blend[i].Biome, blend[i].Weight * landFactor * rest);
            if (landFactor < 1f && rest > 0f)
            {
                // The land blend is in weights by now, so its list takes the ocean layout's blend.
                GetOceanBlend(x, y, blend);
                for (int i = 0; i < blend.Count; i++)
                    AddWeight(weights, blend[i].Biome, blend[i].Weight * (1f - landFactor) * rest);
            }
            if (beach > 0f)
            {
                for (int i = 0; i < beaches.Biomes.Count; i++)
                    AddWeight(weights, beaches.Biomes[i], cover[i]);
            }

            if (volcanicBiome != null)
            {
                float volcanic = VolcanoGenerator.SurfaceMask(landforms, this, x, y);
                if (volcanic > 0f)
                {
                    for (int i = 0; i < weights.Count; i++)
                        weights[i] = new KeyValuePair<Biome, float>(weights[i].Key, weights[i].Value * (1f - volcanic));
                    AddWeight(weights, volcanicBiome, volcanic);
                }
            }

            weights.Sort((a, b) => b.Value.CompareTo(a.Value));
            into.Clear();
            for (int i = 0; i < weights.Count; i++)
            {
                if (weights[i].Value > 0f)
                    into.Add(new VoronoiBiomeGenerator.BiomeWeight(weights[i].Key, weights[i].Value));
            }
        }
        finally
        {
            VoronoiBiomeGenerator.BlendLists.Return(blend);
            scratchWeights = weights;
        }
    }

    private static void AddWeight(List<KeyValuePair<Biome, float>> weights, Biome biome, float weight)
    {
        for (int i = 0; i < weights.Count; i++)
        {
            if (weights[i].Key == biome)
            {
                weights[i] = new KeyValuePair<Biome, float>(biome, weights[i].Value + weight);
                return;
            }
        }
        weights.Add(new KeyValuePair<Biome, float>(biome, weight));
    }

    /// <summary>The biome used for a cell's objects/texture (nearest land biome, or the top of <see cref="GetTextureBlend"/>).</summary>
    public Biome SampleBiome(float x, float y)
    {
        if (HasSpecialBiomes)
        {
            List<VoronoiBiomeGenerator.BiomeWeight> blend = VoronoiBiomeGenerator.BlendLists.Rent();
            try
            {
                SpecialTextureBlend(x, y, blend);
                return blend.Count > 0 ? blend[0].Biome : null;
            }
            finally
            {
                VoronoiBiomeGenerator.BlendLists.Return(blend);
            }
        }

        TerrainGenerator tg = terrainGenerator;
        return VoronoiBiomeGenerator.GetBiomeAtPosition(
            new Vector2(x, y),
            tg.VoronoiScale,
            tg.NumVoronoiPoints,
            availableBiomes,
            tg.VoronoiSeed,
            tg.useWeightedBiome,
            tg.UseNaturalClimatePlacement,
            tg.ClimateNoiseScale,
            tg.VoronoiWarpStrength,
            tg.VoronoiWarpScale,
            tg.BiomeClusterStrength,
            tg.BiomeClusterRadius,
            tg.BiomeRepeatPenalty,
            layout
        );
    }
}
