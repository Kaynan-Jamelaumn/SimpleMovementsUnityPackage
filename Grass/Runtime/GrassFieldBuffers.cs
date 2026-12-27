using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// A field on the graphics card: all of its tufts and cells, sent once and again only where something was painted. Also
/// keeps what the CPU needs to find the cells a camera may see (<see cref="Culler"/>).
/// </summary>
internal sealed class GrassFieldBuffers : IDisposable
{
    /// <summary>GrassCellData in SimpleMovementsGrassCommon.hlsl.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CellData
    {
        public Vector3 Origin;
        public float RangeY;
        public uint Start, Count, Unused0, Unused1;
        public const int Size = 32;
    }

    private struct Slot
    {
        public GrassTileData Tile;
        public int Version, Start, Room, Count;
    }

    public readonly GrassCuller Culler = new GrassCuller();
    /// <summary>One per grass type; every view sets them up for itself before it uses them.</summary>
    public GrassLodProfile[] Lods { get; private set; } = Array.Empty<GrassLodProfile>();
    public GraphicsBuffer Cells { get; private set; }
    public GraphicsBuffer Tufts { get; private set; }
    /// <summary>The cells of all tiles; their starts count over the whole field.</summary>
    public GrassCell[] CellList { get; private set; } = Array.Empty<GrassCell>();
    public int CellCount { get; private set; }
    /// <summary>Tufts in the field.</summary>
    public int Count { get; private set; }
    /// <summary>Grows whenever the tufts or cells change.</summary>
    public int Version { get; private set; }

    /// <summary>Per type: metres the gusts have travelled (x, y), factor on their strength (z).</summary>
    public Vector4[] Wind { get; private set; } = Array.Empty<Vector4>();
    /// <summary>Where the weather's wind makes the blades lean (x, y), 1 = use it (w).</summary>
    public Vector4 WindLean { get; private set; }

    private readonly List<Slot> slots = new List<Slot>();
    private int[] tileFirst = Array.Empty<int>();
    private CellData[] cellData = Array.Empty<CellData>();
    private GrassTypeShape[] shapes = Array.Empty<GrassTypeShape>();
    private GrassType[] typesSeen = Array.Empty<GrassType>();
    private int[] typeVersions = Array.Empty<int>();
    private GrassFieldData seen;
    private float seenScale;
    private readonly bool gpu;

    /// <param name="gpu">False: the CPU draws the grass, nothing is sent to the graphics card.</param>
    public GrassFieldBuffers(bool gpu) => this.gpu = gpu;

    public bool ForGpu => gpu;

    /// <summary>The box around everything painted, in the field's own space; wind included.</summary>
    public Bounds Bounds { get; private set; }

    /// <summary>The same around one cell.</summary>
    public Bounds CellBounds(int cell)
    {
        Culler.CellBounds(cell, box);
        return Box();
    }

    private static readonly float[] box = new float[6];

    private static Bounds Box()
    {
        var bounds = new Bounds();
        bounds.SetMinMax(new Vector3(box[0], box[1], box[2]), new Vector3(box[3], box[4], box[5]));
        return bounds;
    }

    /// <summary>Brings everything up to date with the asset. False when there is nothing to draw.</summary>
    public bool Sync(GrassFieldData data, float scale)
    {
        if (data == null) return false;
        bool moved = SyncTiles(data);
        bool changed = SyncTypes(data, scale);
        if (moved || changed)
        {
            Culler.SetField(CellList, CellCount, tileFirst, slots.Count, shapes);
            Bounds = Culler.FieldBounds(box) ? Box() : default;
            Version++;
        }
        return Count > 0;
    }

    // ------------------------------------------------------------------ tiles

    private bool SyncTiles(GrassFieldData data)
    {
        IReadOnlyList<GrassTileData> tiles = data.Tiles;
        bool same = data == seen && (!gpu || Count == 0 || Tufts != null && Tufts.IsValid() && Cells != null && Cells.IsValid());
        bool fits = same && tiles.Count == slots.Count, any = !fits;
        for (int i = 0; fits && i < slots.Count; i++)
        {
            GrassTileData tile = tiles[i];
            if (!ReferenceEquals(tile, slots[i].Tile)) { fits = false; any = true; }
            else if (tile != null && tile.Version != slots[i].Version)
            {
                any = true;
                if (tile.Count > slots[i].Room) fits = false;
            }
        }
        if (!any) return false;
        seen = data;

        if (!fits)
        {
            // Every tile gets its place in one long list. While painting there is room to grow in.
            slots.Clear();
            int at = 0;
            for (int i = 0; i < tiles.Count; i++)
            {
                GrassTileData tile = tiles[i];
                int count = tile != null ? tile.Count : 0, room = count;
                if (!Application.isPlaying && count > 0) room += Math.Max(2048, count / 4);
                slots.Add(new Slot { Tile = tile, Version = -1, Start = at, Room = room });
                at += room;
            }
            if (gpu) Tufts = Fit(Tufts, at, GrassPacking.Stride * sizeof(uint), true);
        }

        int cells = 0;
        Count = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            Slot s = slots[i];
            if (s.Tile != null)
            {
                cells += s.Tile.Cells.Length;
                if (s.Version != s.Tile.Version)
                {
                    s.Count = s.Tile.Count;
                    if (gpu && s.Count > 0)
                        Tufts.SetData(s.Tile.Packed, 0, s.Start * GrassPacking.Stride, s.Count * GrassPacking.Stride);
                    s.Version = s.Tile.Version;
                    slots[i] = s;
                }
            }
            Count += s.Count;
        }

        if (CellList.Length < cells) CellList = new GrassCell[cells + cells / 8];
        if (tileFirst.Length < slots.Count + 1) tileFirst = new int[slots.Count + 8];
        CellCount = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            tileFirst[i] = CellCount;
            Slot s = slots[i];
            if (s.Tile == null) continue;
            foreach (GrassCell c in s.Tile.Cells)
            {
                GrassCell cell = c;
                if (cell.count <= 0 || cell.start < 0 || cell.count > s.Count - cell.start) continue; // damaged
                cell.start += s.Start;
                CellList[CellCount++] = cell;
            }
        }
        if (gpu && CellCount > 0)
        {
            if (cellData.Length < CellCount) cellData = new CellData[CellList.Length];
            for (int i = 0; i < CellCount; i++)
            {
                GrassCell c = CellList[i];
                cellData[i] = new CellData
                {
                    Origin = new Vector3(c.x * GrassPacking.CellSize, c.minY, c.z * GrassPacking.CellSize),
                    RangeY = c.rangeY, Start = (uint)c.start, Count = (uint)c.count
                };
            }
            Cells = Fit(Cells, CellCount, CellData.Size, false);
            Cells.SetData(cellData, 0, 0, CellCount);
        }
        return true;
    }

    /// <summary>The packed tufts a cell of <see cref="CellList"/> is in, and where in them its first one is.</summary>
    public uint[] PackedOf(int cell, out int first)
    {
        int slot = 0;
        while (slot + 1 < slots.Count && tileFirst[slot + 1] <= cell) slot++;
        first = CellList[cell].start - slots[slot].Start;
        return slots[slot].Tile.Packed;
    }

    /// <summary>A buffer with room for <paramref name="count"/>; <paramref name="tight"/>: not much more than that.</summary>
    private static GraphicsBuffer Fit(GraphicsBuffer buffer, int count, int stride, bool tight)
    {
        count = Math.Max(1, count);
        if (buffer != null && buffer.IsValid() && buffer.count >= count && (!tight || buffer.count <= count + count / 2 + 65536)) return buffer;
        buffer?.Dispose();
        return new GraphicsBuffer(GraphicsBuffer.Target.Structured, tight ? count : count + count / 4, stride);
    }

    // ------------------------------------------------------------------ types

    private bool SyncTypes(GrassFieldData data, float scale)
    {
        IReadOnlyList<GrassType> types = data.Types;
        bool changed = types.Count != shapes.Length || !Mathf.Approximately(scale, seenScale);
        for (int i = 0; !changed && i < typeVersions.Length; i++)
            changed = !ReferenceEquals(typesSeen[i], types[i]) || typeVersions[i] != VersionOf(types[i]);
        if (!changed) return false;
        seenScale = scale;
        if (types.Count != shapes.Length)
        {
            shapes = new GrassTypeShape[types.Count];
            typesSeen = new GrassType[types.Count];
            typeVersions = new int[types.Count];
            Lods = new GrassLodProfile[types.Count];
            Vector4[] before = Wind;
            Wind = new Vector4[types.Count];
            Array.Copy(before, Wind, Math.Min(before.Length, Wind.Length));
        }
        for (int i = 0; i < types.Count; i++)
        {
            GrassType type = types[i];
            typesSeen[i] = type;
            typeVersions[i] = VersionOf(type);
            bool ready = type != null && type.Ready;
            // A type that cannot be drawn has no levels: the culler leaves its cells out.
            Lods[i] = ready ? Lods[i] ?? new GrassLodProfile() : null;
            shapes[i] = new GrassTypeShape
            {
                Lods = Lods[i],
                Height = ready ? type.Height : 0f,
                Radius = ready ? type.Radius : 0f,
                Reach = ready ? type.Wind.Farthest(MaxGust) / scale : 0f,
                Lie = ready ? type.Bending * GrassTreading.Reach : 0f
            };
        }
        return true;
    }

    private static int VersionOf(GrassType type) => type == null ? -1 : type.Ready ? type.Version : -2;

    // ------------------------------------------------------------------ wind

    /// <summary>The strongest the weather makes the wind of a material.</summary>
    public const float MaxGust = 2.5f;
    /// <summary>The weather's wind speed at which the grass moves as its material says (a calm day).</summary>
    private const float WeatherAverage = 3f;

    /// <summary>Lets the gusts travel on by <paramref name="seconds"/>.</summary>
    public void Blow(GrassFieldData data, bool followWeather, float seconds)
    {
        float speed = 1f, strength = 1f;
        Vector2 to = Vector2.zero;
        WeatherSystem weather = followWeather ? WeatherSystem.Instance : null;
        if (weather != null)
        {
            WeatherState now = weather.Current;
            float share = Mathf.Max(0f, now.WindSpeed) / WeatherAverage;
            strength = Mathf.Clamp(0.35f + 0.65f * share, 0.35f, MaxGust);
            speed = Mathf.Clamp(0.5f + 0.5f * share, 0.5f, 3f);
            to = now.WindDirection.sqrMagnitude > 1e-6f ? now.WindDirection.normalized : Vector2.zero;
        }
        bool own = to == Vector2.zero;
        WindLean = own ? Vector4.zero : new Vector4(to.x, to.y, 0f, 1f);
        for (int i = 0; i < Wind.Length; i++)
        {
            GrassType type = data.Types[i];
            if (type == null) continue;
            Vector2 step = (own ? type.WindVelocity : to * type.WindVelocity.magnitude) * (speed * seconds);
            // The noise repeats: staying near 0 keeps the numbers exact however long the game runs.
            float repeat = type.WindRepeat;
            Wind[i] = new Vector4(Mathf.Repeat(Wind[i].x + step.x, repeat), Mathf.Repeat(Wind[i].y + step.y, repeat), strength, 1f);
        }
    }

    public void Dispose()
    {
        Cells?.Dispose();
        Tufts?.Dispose();
        Cells = Tufts = null;
        slots.Clear();
        seen = null;
    }
}
