using System;
using System.Collections.Generic;

/// <summary>
/// The ground under a place of a field: its height and its normal, in the field's space. False: no grass can stand there
/// (no ground, too steep, something in the way).
/// </summary>
public delegate bool GrassGround(float x, float z, out float y, out float normalX, out float normalZ);

/// <summary>One of the kinds of grass a brush plants.</summary>
public struct GrassSeed
{
    /// <summary>Its number in the field's list of types.</summary>
    public int Type;
    /// <summary>How often it is picked, next to the others.</summary>
    public float Weight;
    /// <summary>Sizes of new tufts: random factors between these.</summary>
    public float HeightMin, HeightMax, WidthMin, WidthMax;
}

/// <summary>The tiles of a field that are open for editing, and which of them changed. Pure C#.</summary>
public sealed class GrassCanvas
{
    private readonly Func<int, int, GrassTile> open;
    private readonly Dictionary<(int x, int z), GrassTile> tiles = new Dictionary<(int x, int z), GrassTile>();
    private readonly HashSet<(int x, int z)> changed = new HashSet<(int x, int z)>();

    /// <param name="open">Reads a tile of the field: null when nothing is there.</param>
    public GrassCanvas(Func<int, int, GrassTile> open)
    {
        this.open = open ?? throw new ArgumentNullException(nameof(open));
    }

    /// <summary>The tile at this place, or null when nothing is there.</summary>
    public GrassTile Find(int x, int z)
    {
        if (!tiles.TryGetValue((x, z), out GrassTile tile)) tiles[(x, z)] = tile = open(x, z);
        return tile;
    }

    /// <summary>The tile at this place: an empty one when nothing is there yet.</summary>
    public GrassTile Make(int x, int z) => Find(x, z) ?? (tiles[(x, z)] = new GrassTile());

    /// <summary>Adds a tuft to the tile it stands on. False when there is no room.</summary>
    public bool Add(in GrassTuft tuft, int type)
    {
        int x = GrassTile.TileOf(tuft.X), z = GrassTile.TileOf(tuft.Z);
        if (!Make(x, z).Add(tuft, type)) return false;
        changed.Add((x, z));
        return true;
    }

    /// <summary>Shows every tuft in the rectangle to <paramref name="edit"/> (see <see cref="GrassTile.Edit"/>). Returns how many changed or went.</summary>
    public int Edit(float minX, float minZ, float maxX, float maxZ, GrassEdit edit)
    {
        int count = 0;
        for (int z = GrassTile.TileOf(minZ); z <= GrassTile.TileOf(maxZ); z++)
            for (int x = GrassTile.TileOf(minX); x <= GrassTile.TileOf(maxX); x++)
            {
                int here = Find(x, z)?.Edit(minX, minZ, maxX, maxZ, -1, edit) ?? 0;
                if (here > 0) changed.Add((x, z));
                count += here;
            }
        return count;
    }

    /// <summary>Shows every tuft of one tile to <paramref name="edit"/>. Returns how many changed or went.</summary>
    public int EditTile(int x, int z, GrassEdit edit)
    {
        int count = Find(x, z)?.Edit(float.MinValue, float.MinValue, float.MaxValue, float.MaxValue, -1, edit) ?? 0;
        if (count > 0) changed.Add((x, z));
        return count;
    }

    /// <summary>Calls <paramref name="visit"/> for every tuft in the rectangle.</summary>
    public void Visit(float minX, float minZ, float maxX, float maxZ, Action<GrassTuft, int> visit)
    {
        for (int z = GrassTile.TileOf(minZ); z <= GrassTile.TileOf(maxZ); z++)
            for (int x = GrassTile.TileOf(minX); x <= GrassTile.TileOf(maxX); x++)
                Find(x, z)?.Visit(minX, minZ, maxX, maxZ, visit);
    }

    /// <summary>Hands every tile that changed since the last call to <paramref name="write"/>.</summary>
    public void Flush(Action<int, int, GrassTile> write)
    {
        foreach ((int x, int z) at in changed) write(at.x, at.z, tiles[at]);
        changed.Clear();
    }

    /// <summary>Closes all tiles (after <see cref="Flush"/>): the next look reads them again.</summary>
    public void Close()
    {
        tiles.Clear();
        changed.Clear();
    }
}

/// <summary>
/// Plants tufts at the places of <see cref="GrassScatter"/>: inside a brush, or all over a rectangle. Density counts the
/// tufts of the kinds that are being planted, so flowers can be painted into grass that is already there. Pure C#,
/// unit-tested outside Unity (see GrassBrushTests).
/// </summary>
public sealed class GrassPlanter
{
    /// <summary>Tufts per square metre.</summary>
    public float Density = 8f;
    /// <summary>0: even. 1: soft bare patches in between, about <see cref="PatchSize"/> metres across.</summary>
    public float Patchiness;
    public float PatchSize = 6f;
    /// <summary>Colour factors of new tufts.</summary>
    public float R = 1f, G = 1f, B = 1f;
    public uint Seed = 1;
    /// <summary>What is planted.</summary>
    public readonly List<GrassSeed> Seeds = new List<GrassSeed>();

    private readonly List<GrassScatter.Place> places = new List<GrassScatter.Place>();
    private readonly List<float> weights = new List<float>();
    private readonly GrassSquares squares = new GrassSquares();
    private readonly HashSet<int> kinds = new HashSet<int>();

    /// <summary>Fills the brush's circle up to the density. Returns how many tufts were planted.</summary>
    public int Circle(GrassCanvas canvas, GrassBrush brush, GrassGround ground)
    {
        places.Clear();
        GrassScatter.Circle(brush.X, brush.Z, brush.Radius, Density, PlaceSeed(), places);
        return Plant(canvas, brush.X - brush.Radius, brush.Z - brush.Radius, brush.X + brush.Radius, brush.Z + brush.Radius, brush.At, ground);
    }

    /// <summary>
    /// Fills a rectangle; <paramref name="share"/> says how much of the density belongs at a place (0..1; null: all of it).
    /// </summary>
    public int Rectangle(GrassCanvas canvas, float minX, float minZ, float maxX, float maxZ, Func<float, float, float> share, GrassGround ground)
    {
        places.Clear();
        GrassScatter.Rectangle(minX, minZ, maxX, maxZ, Density, PlaceSeed(), places);
        return Plant(canvas, minX, minZ, maxX, maxZ, share, ground);
    }

    /// <summary>
    /// Every choice of kinds has its own places. With the same ones for all, a kind that is painted over another one would
    /// stand exactly on its tufts, turned the same way. (The bare patches belong to the ground: they stay where they are.)
    /// </summary>
    private uint PlaceSeed()
    {
        uint seed = Seed;
        foreach (GrassSeed kind in Seeds)
            if (kind.Weight > 0f) seed = unchecked(seed + GrassScatter.Hash((uint)kind.Type, 0x6D2B79F5u, Seed));
        return seed;
    }

    private int Plant(GrassCanvas canvas, float minX, float minZ, float maxX, float maxZ, Func<float, float, float> share, GrassGround ground)
    {
        weights.Clear();
        kinds.Clear();
        foreach (GrassSeed seed in Seeds)
        {
            weights.Add(seed.Weight);
            kinds.Add(seed.Type);
        }
        if (places.Count == 0 || GrassScatter.Pick(weights, 0f) < 0) return 0;

        // What already stands here, and in the squares that reach over the edge.
        squares.Reset(Density);
        float edge = GrassScatter.Spacing(Density);
        canvas.Visit(minX - edge, minZ - edge, maxX + edge, maxZ + edge, (t, type) =>
        {
            if (kinds.Contains(type)) squares.Take(t.X, t.Z);
        });

        int planted = 0;
        foreach (GrassScatter.Place place in places)
        {
            float much = share != null ? share(place.X, place.Z) : 1f;
            if (Patchiness > 0f) much *= 1f - GrassMath.Saturate(Patchiness) * (1f - GrassScatter.Patches(place.X, place.Z, PatchSize, Seed));
            if (!(place.Order < much) || !squares.Take(place.X, place.Z)) continue;
            uint state = place.Seed;
            GrassSeed seed = Seeds[GrassScatter.Pick(weights, GrassScatter.Next(ref state))];
            if (!ground(place.X, place.Z, out float y, out float normalX, out float normalZ)) continue;
            GrassTuft tuft = GrassTuft.At(place.X, y, place.Z);
            tuft.NormalX = normalX;
            tuft.NormalZ = normalZ;
            tuft.Yaw = GrassScatter.Next(ref state) * 6.2831855f;
            tuft.Height = seed.HeightMin + (seed.HeightMax - seed.HeightMin) * GrassScatter.Next(ref state);
            tuft.Width = seed.WidthMin + (seed.WidthMax - seed.WidthMin) * GrassScatter.Next(ref state);
            tuft.Random = GrassScatter.Next(ref state);
            tuft.R = R;
            tuft.G = G;
            tuft.B = B;
            if (canvas.Add(tuft, seed.Type)) planted++;
        }
        return planted;
    }
}

/// <summary>
/// A round brush on a field, and what it does with the tufts under it. Pure C#, unit-tested outside Unity (see
/// GrassBrushTests).
/// </summary>
public sealed class GrassBrush
{
    /// <summary>Its middle and radius, metres in the field's space.</summary>
    public float X, Z, Radius = 3f;
    /// <summary>0: a hard edge. 1: soft from the middle on.</summary>
    public float Softness = 0.3f;
    /// <summary>What it does at its middle, 0..1.</summary>
    public float Strength = 1f;
    /// <summary>Only these types (null: all).</summary>
    public ICollection<int> Only;

    /// <summary>Its strength at a place.</summary>
    public float At(float x, float z)
    {
        float dx = x - X, dz = z - Z;
        return Strength * GrassScatter.Brush((float)Math.Sqrt(dx * dx + dz * dz), Radius, Softness);
    }

    /// <summary>Takes tufts out: with less than full strength only a part of them, chosen anew for every <paramref name="roll"/>.</summary>
    public int Erase(GrassCanvas canvas, uint roll) => Each(canvas, (ref GrassTuft t, float much) =>
    {
        uint state = GrassScatter.Hash((uint)(int)(t.X * 1000f), (uint)(int)(t.Z * 1000f), roll);
        return GrassScatter.Next(ref state) < much ? GrassChange.Remove : GrassChange.Keep;
    });

    /// <summary>
    /// Brings tufts to a size: factors on the modelled one. Each keeps being a little taller or shorter than its neighbours
    /// (<paramref name="vary"/>: how much, 0..1).
    /// </summary>
    public int Resize(GrassCanvas canvas, float height, float width, float vary = 0.35f) => Each(canvas, (ref GrassTuft t, float much) =>
    {
        float own = 1f + (t.Random - 0.5f) * vary;
        t.Height = Towards(t.Height, Limit(height * own, GrassPacking.MaxScale), much);
        t.Width = Towards(t.Width, Limit(width * own, GrassPacking.MaxScale), much);
        return GrassChange.Changed;
    });

    /// <summary>Brings tufts to a colour: factors on the type's own colours.</summary>
    public int Tint(GrassCanvas canvas, float r, float g, float b) => Each(canvas, (ref GrassTuft t, float much) =>
    {
        t.R = Towards(t.R, Limit(r, GrassPacking.MaxTint), much);
        t.G = Towards(t.G, Limit(g, GrassPacking.MaxTint), much);
        t.B = Towards(t.B, Limit(b, GrassPacking.MaxTint), much);
        return GrassChange.Changed;
    });

    /// <summary>Puts tufts back on the ground (after that changed). Where there is none they stay as they are.</summary>
    public int Settle(GrassCanvas canvas, GrassGround ground) => Each(canvas, (ref GrassTuft t, float much) => Settle(ref t, ground));

    /// <summary>Puts one tuft back on the ground.</summary>
    public static GrassChange Settle(ref GrassTuft t, GrassGround ground)
    {
        if (!ground(t.X, t.Z, out float y, out float normalX, out float normalZ)) return GrassChange.Keep;
        if (Math.Abs(t.Y - y) < 0.002f && Math.Abs(t.NormalX - normalX) < 0.01f && Math.Abs(t.NormalZ - normalZ) < 0.01f) return GrassChange.Keep;
        t.Y = y;
        t.NormalX = normalX;
        t.NormalZ = normalZ;
        return GrassChange.Changed;
    }

    private delegate GrassChange Touch(ref GrassTuft tuft, float much);

    private int Each(GrassCanvas canvas, Touch touch)
    {
        return canvas.Edit(X - Radius, Z - Radius, X + Radius, Z + Radius, (ref GrassTuft t, int type) =>
        {
            if (Only != null && !Only.Contains(type)) return GrassChange.Keep;
            float much = At(t.X, t.Z);
            return much > 0f ? touch(ref t, much) : GrassChange.Keep;
        });
    }

    private static float Towards(float from, float to, float much) => from + (to - from) * GrassMath.Saturate(much);
    private static float Limit(float v, float most) => GrassMath.Clamp(v, 0.02f, most, 1f);
}
