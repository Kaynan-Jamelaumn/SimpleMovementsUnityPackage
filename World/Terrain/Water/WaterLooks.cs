using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// How the water of the generated terrain looks: the material of every kind of water (Terrain Generator > Water) and of the
/// lakes and ponds that a biome has its own for (<see cref="Biome.lakeWater"/>), with what a mesh needs to know to show their waves and foam.
/// Read once on the main thread, because worker threads may not ask materials. The meshes are made for these looks
/// (<see cref="WaterMeshBuilder"/>), so a world keeps them until its settings are read again.
/// </summary>
public sealed class WaterLooks : IWaterView
{
    /// <summary>One look: a material, and how its waves are drawn.</summary>
    public sealed class Look
    {
        /// <summary>The kind of water it is for.</summary>
        public readonly WaterBodyType Type;
        /// <summary>Its material; null = the built-in one of its type.</summary>
        public readonly Material Material;
        /// <summary>How big its waves are, compared with what the material says.</summary>
        public readonly float WaveSize;
        /// <summary>
        /// The material belongs to the custom water system ("SimpleMovements/Anime Water"): it wants to know depth, distance to the
        /// shore and wave size of every point, and points close enough together to show its waves.
        /// </summary>
        public readonly bool IsDetailed;
        /// <summary>Cells between two points of its surface; at least 1, and never more than between those of the terrain.</summary>
        public readonly int Spacing;
        /// <summary>How many cells away from the shore a point still has to know how far it is (its foam goes that far).</summary>
        public readonly float Reach;
        /// <summary>How many times as far from the shore its points seem to be: the foam at the shore is as much narrower.</summary>
        public readonly float ShoreScale;
        /// <summary>The waves of this look, shared by all looks that move the same way; null = it stands still, or moves in its own way.</summary>
        internal readonly LookWaves Waves;

        internal Look(WaterBodyType type, Material material, float waveSize, bool isDetailed, int spacing, float reach, float shoreScale, LookWaves waves)
        {
            Type = type;
            Material = material;
            WaveSize = waveSize;
            IsDetailed = isDetailed;
            Spacing = spacing;
            Reach = reach;
            ShoreScale = shoreScale;
            Waves = waves;
        }
    }

    // Waters of less waves than this (metres) need no finer mesh for them.
    private const float FlatWaves = 0.03f;
    // The foam at the shore gets at most this much wider than its material says (see WaterFrag in AnimeWater.hlsl).
    private const float WidestFoam = 1.7f;
    // A pond is small, and has no surf: with the foam of a lake it would be all foam.
    private const float PondShore = 2f;
    // A chunk never looks further around itself than so many cells.
    internal const int WidestMargin = 36;
    // Places in the wave table that are always left for water made by hand.
    private const int LeftForBasins = 2;
    // A mesh notes the look of each of its squares in a byte (see DrawnWater).
    private const int MostLooks = 254;

    private readonly List<Look> looks = new List<Look>();
    private readonly List<LookWaves> waves = new List<LookWaves>();
    private readonly Dictionary<Biome, int> lakes = new Dictionary<Biome, int>(), ponds = new Dictionary<Biome, int>();
    private readonly Material[] materials = new Material[WaterMeshData.SubmeshCount];
    private readonly float[] sizes = new float[WaterMeshData.SubmeshCount];
    private readonly float detail, scale;

    /// <summary>The looks: first one for every kind of water (see <see cref="WaterMeshData.SubmeshIndex"/>), then those that biomes have for themselves.</summary>
    public IReadOnlyList<Look> All => looks;

    /// <summary>Cells between two points of the terrain's mesh.</summary>
    public int LodFactor { get; }

    /// <summary>Some look belongs to the custom water system. Without one, water meshes are just the terrain's grid.</summary>
    public bool IsDetailed { get; private set; }

    /// <summary>Some biome has a look of its own for its lakes or ponds.</summary>
    public bool HasOwn => lakes.Count > 0 || ponds.Count > 0;

    /// <summary>How many cells around a chunk its water mesh has to know, so it fits those of its neighbours.</summary>
    public int Margin { get; private set; }

    /// <summary>The same for a chunk with a river near: different kinds of water meet there, and one look goes over into the other.</summary>
    public int MarginNearRivers { get; private set; }

    /// <summary>The shader of the view below the surface; null = there is none.</summary>
    internal Shader Underwater { get; }

    /// <summary>Reads the looks of a generator. <paramref name="before"/>: the ones it had, which are given back.</summary>
    internal WaterLooks(TerrainGenerator generator, WaterLooks before = null)
    {
        LodFactor = generator.LevelOfDetail > 0 ? generator.LevelOfDetail * 2 : 1;
        Underwater = generator.UnderwaterShader;
        detail = generator.WaterMeshDetail;
        scale = Mathf.Max(0.01f, generator.ScaleFactor);
        for (int i = 0; i < WaterMeshData.SubmeshCount; i++)
        {
            WaterBodyType type = WaterMeshData.SubmeshType(i);
            materials[i] = generator.GetWaterMaterial(type);
            sizes[i] = generator.WaveSizeOf(type);
            looks.Add(Read(type, materials[i], sizes[i], before));
        }
        if (generator.BiomeDefinitions != null)
            foreach (BiomeInstance instance in generator.BiomeDefinitions)
            {
                Biome biome = instance != null ? instance.BiomePrefab : null;
                if (biome == null)
                    continue;
                AddOwn(lakes, biome, WaterBodyType.Lake, biome.lakeWater, before);
                AddOwn(ponds, biome, WaterBodyType.Pond, biome.pondWater, before);
            }

        float reach = 0f;
        foreach (Look look in looks)
        {
            IsDetailed |= look.IsDetailed;
            if (look.Waves != null)
                reach = Mathf.Max(reach, look.Reach);
        }
        Margin = Squares(reach);
        MarginNearRivers = Squares(reach > 0f ? Mathf.Max(reach, WaterMeshBuilder.BlendLength + WaterMeshBuilder.CalmingLength + LodFactor) : 0f);

        before?.Release(waves);
        foreach (LookWaves w in waves)
            if (WaterWaveTable.Free > LeftForBasins)
                w.TakePlace();
        if (IsDetailed && Underwater != null)
            UnderwaterView.Listen(this, true);
    }

    /// <summary>Gives back what these looks have from the water system.</summary>
    internal void Release() => Release(null);

    private void Release(List<LookWaves> kept)
    {
        UnderwaterView.Listen(this, false);
        foreach (LookWaves w in waves)
            if (kept == null || !kept.Contains(w))
                w.LeavePlace();
    }

    /// <summary>Does the generator still have the materials and wave sizes these looks were read from?</summary>
    internal bool Fit(TerrainGenerator generator)
    {
        if (detail != generator.WaterMeshDetail)
            return false;
        for (int i = 0; i < materials.Length; i++)
        {
            WaterBodyType type = WaterMeshData.SubmeshType(i);
            if (!ReferenceEquals(materials[i], generator.GetWaterMaterial(type)) || sizes[i] != generator.WaveSizeOf(type))
                return false;
        }
        return true;
    }

    private bool FallsLikeRiver
    {
        get
        {
            Look river = looks[WaterMeshData.SubmeshIndex(WaterBodyType.River)];
            return river.IsDetailed && ReferenceEquals(river.Material, looks[WaterMeshData.SubmeshIndex(WaterBodyType.Waterfall)].Material);
        }
    }

    /// <summary>The number of the look (in <see cref="All"/>) that a kind of water has; for a lake or pond, in this biome. Any thread.</summary>
    public int NumberOf(WaterBodyType type, Biome biome = null)
    {
        if (!ReferenceEquals(biome, null) && (type == WaterBodyType.Lake ? lakes : type == WaterBodyType.Pond ? ponds : null) is Dictionary<Biome, int> own
            && own.TryGetValue(biome, out int number))
            return number;
        // Falls that look like the river are part of its surface: the shader draws steep water white by itself.
        if (type == WaterBodyType.Waterfall && FallsLikeRiver)
            type = WaterBodyType.River;
        return WaterMeshData.SubmeshIndex(type);
    }

    bool IWaterView.TryGetView(Vector3 eye, out WaterView water) => GeneratedWater.TryGetView(eye, out water);

    private void AddOwn(Dictionary<Biome, int> into, Biome biome, WaterBodyType type, BiomeWater water, WaterLooks before)
    {
        if (water == null || water.LooksUsual)
            return;
        int usual = WaterMeshData.SubmeshIndex(type);
        Material material = water.look != null ? water.look : materials[usual];
        float size = sizes[usual] * water.waves;
        int number = looks.FindIndex(l => l.Type == type && ReferenceEquals(l.Material, material) && l.WaveSize == size);
        if (number < 0)
        {
            if (looks.Count == MostLooks)
                return;
            number = looks.Count;
            looks.Add(Read(type, material, size, before));
        }
        into[biome] = number;
    }

    private Look Read(WaterBodyType type, Material material, float size, WaterLooks before)
    {
        if (!WaveReader.Has(material))
            return new Look(type, material, size, false, LodFactor, 0f, 1f, null);

        int spacing = SpacingFor(LodFactor, material, size, scale, detail);
        float shoreScale = type == WaterBodyType.Pond ? PondShore : 1f;
        float reach = Mathf.Min(Mathf.Max(4f, WidestFoam * FoamOf(material) / (scale * shoreScale) + 1.5f * spacing + 1f), MostMargin);
        return new Look(type, material, size, true, spacing, reach, shoreScale, WavesOf(material, size, spacing * scale, before));
    }

    private int MostMargin => Mathf.Max(1, WidestMargin / LodFactor) * LodFactor;

    // Whole squares of the terrain's mesh, as cells.
    private int Squares(float reach) => Mathf.Min(Mathf.CeilToInt(reach / LodFactor) * LodFactor, MostMargin);

    // One for all looks that move the same way. Those of before are kept, with their place in the table: chunks that are there have it in their meshes.
    private LookWaves WavesOf(Material material, float size, float cell, WaterLooks before)
    {
        LookWaves found = waves.Find(w => w.Is(material, size, cell));
        if (found == null)
        {
            found = before?.waves.Find(w => w.Is(material, size, cell)) ?? new LookWaves(material, size, cell);
            waves.Add(found);
        }
        return found;
    }

    // How wide the foam at the shore is, metres.
    private static float FoamOf(Material look) => look.HasProperty(FoamWidth) ? Mathf.Max(0f, look.GetFloat(FoamWidth)) : 0f;

    /// <summary>Cells between the points of a surface with this look of the custom water system.</summary>
    /// <param name="lodFactor">Cells between the points of the terrain's mesh.</param>
    /// <param name="size">How big its waves are, compared with what the material says.</param>
    /// <param name="scale">Metres to a cell.</param>
    /// <param name="detail">Water Mesh Detail.</param>
    internal static int SpacingFor(int lodFactor, Material look, float size, float scale, float detail)
    {
        bool tessellated = WaveReader.IsTessellated(look);
        bool waves = !tessellated && look.GetFloat(WaveHeight) * size >= FlatWaves;
        return SpacingFor(lodFactor, waves ? WaterWaves.LengthIn(look.GetFloat(WaveLength), size) / scale : 0f, FoamOf(look) / scale, detail, tessellated);
    }

    /// <summary>
    /// Cells between the points of a surface: eight to a wave, and close enough for the foam at the shore; a whole part of the
    /// terrain's own spacing, so the water keeps its shoreline.
    /// </summary>
    /// <param name="lodFactor">Cells between the points of the terrain's mesh.</param>
    /// <param name="waveLength">Cells from crest to crest; 0 = no waves to show.</param>
    /// <param name="foamWidth">Cells that the foam at the shore is wide; 0 = none.</param>
    /// <param name="detail">Water Mesh Detail: 0 = the terrain's own spacing, 1 = as described, 2 = twice as fine.</param>
    /// <param name="tessellated">The graphics card makes the surface finer by itself.</param>
    internal static int SpacingFor(int lodFactor, float waveLength, float foamWidth, float detail, bool tessellated)
    {
        if (lodFactor <= 1 || detail <= 0f)
            return Mathf.Max(1, lodFactor);
        float wanted = lodFactor;
        if (waveLength > 0f)
            wanted = Mathf.Min(wanted, waveLength / 8f);
        if (foamWidth > 0.01f)
            wanted = Mathf.Min(wanted, Mathf.Max(tessellated ? 2f : 1f, foamWidth));
        wanted = Mathf.Max(1f, wanted / detail);
        int best = lodFactor;
        for (int part = lodFactor - 1; part >= 1; part--)
            if (lodFactor % part == 0 && Math.Abs(Math.Log(part / wanted)) < Math.Abs(Math.Log(best / wanted)))
                best = part;
        return best;
    }

    private static readonly int WaveHeight = Shader.PropertyToID("_WaveHeight"), WaveLength = Shader.PropertyToID("_WaveLength"), FoamWidth = Shader.PropertyToID("_FoamWidth");
}

/// <summary>The waves of one or more looks of the generated terrain's water, with their place in the <see cref="WaterWaveTable"/>.</summary>
internal sealed class LookWaves : IWaveSource
{
    private readonly Material material;
    private readonly WaveReader reader = new WaveReader();
    private WaterWaves.Settings settings;
    private float nearCell;
    private int readAt = -1;
    private bool found;

    /// <summary>Wave size compared with what the material says, and metres between the points of the mesh.</summary>
    internal readonly float Size, Cell;

    /// <summary>Place in the table; 0 = none, then the shader works its waves out. It is part of the meshes.</summary>
    internal int Slot { get; private set; }

    internal LookWaves(Material material, float size, float cell)
    {
        this.material = material;
        Size = size;
        Cell = cell;
    }

    internal bool Is(Material look, float size, float cell) => ReferenceEquals(material, look) && Size == size && Cell == cell;

    internal void TakePlace()
    {
        if (Slot == 0 && Size > 0f)
            Slot = WaterWaveTable.Take(this);
    }

    internal void LeavePlace()
    {
        if (Slot > 0)
            WaterWaveTable.Leave(this);
        Slot = 0;
    }

    /// <summary>The waves as they are drawn now, and metres between the points that are drawn close to the camera.</summary>
    internal bool Read(out WaterWaves.Settings waves, out float near)
    {
        if (!Application.isPlaying || readAt != Time.frameCount) // many things may float on it
        {
            found = reader.Read(material, Size, Cell, null, out settings, out nearCell);
            readAt = Time.frameCount;
        }
        waves = settings;
        near = nearCell;
        return found;
    }

    bool IWaveSource.ReadWaves(out WaterWaves.Settings waves) => Read(out waves, out _);
}
