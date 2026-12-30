using System;
using System.Collections.Generic;

/// <summary>
/// One tree of a field, in the field's space: where its foot is, how it is turned (a quaternion: trees may stand at an
/// angle) and how large it is along each of its own axes. Everything a placed object has, so that converting keeps it.
/// </summary>
[Serializable]
public struct PlacedTree
{
    public float x, y, z;
    public float turnX, turnY, turnZ, turnW;
    public float sizeX, sizeY, sizeZ;
    /// <summary>The colour its leaves are painted (red in the lowest byte, then green, blue); the highest byte: how much, 0 = as they are.</summary>
    public uint tint;
    /// <summary>A number of its own, for everything that should differ between trees.</summary>
    public byte random;
    /// <summary>The number of its kind in the field.</summary>
    public int kind;

    /// <summary>
    /// Turned by <paramref name="yaw"/> around itself, then leaned over until it stands along the direction up.
    /// </summary>
    public void Stand(float upX, float upY, float upZ, float yaw)
    {
        double l = Math.Sqrt(upX * upX + upY * upY + upZ * upZ);
        if (!(l > 1e-6)) Stand(0f, 1f, 0f, yaw);
        else
        {
            double ux = upX / l, uy = upY / l, uz = upZ / l;
            // From straight up to there (half the angle), times the turn.
            double w = Math.Sqrt(Math.Max(0.0, 0.5 * (1 + uy))), ax, az;
            if (w < 1e-3)
            {
                w = 0;
                ax = 1;
                az = 0;
            }
            else
            {
                ax = uz / (2 * w);
                az = -ux / (2 * w);
            }
            double whole = 1.0 / Math.Sqrt(w * w + ax * ax + az * az), s = Math.Sin(yaw * 0.5) * whole, c = Math.Cos(yaw * 0.5) * whole;
            turnX = (float)(ax * c - az * s);
            turnY = (float)(w * s);
            turnZ = (float)(az * c + ax * s);
            turnW = (float)(w * c);
        }
    }

    /// <summary>The direction it stands along.</summary>
    public void Up(out float upX, out float upY, out float upZ)
    {
        upX = 2f * (turnX * turnY - turnW * turnZ);
        upY = 1f - 2f * (turnX * turnX + turnZ * turnZ);
        upZ = 2f * (turnY * turnZ + turnW * turnX);
    }

    public static uint Colour(float r, float g, float b, float much) =>
        Byte(r) | Byte(g) << 8 | Byte(b) << 16 | Byte(much) << 24;

    private static uint Byte(float v) => (uint)Math.Round(255f * GrassMath.Saturate(v));
}

/// <summary>A kind the planter may plant: how often, and between which sizes.</summary>
public struct TreeSeed
{
    public int Kind;
    public float Weight;
    public float SizeMin, SizeMax;
    /// <summary>Its height and its width are chosen apart: the height between the sizes above, the width between these.</summary>
    public bool Apart;
    public float WidthMin, WidthMax;
}

/// <summary>
/// The trees of a field as the painting tools work on them: they stand apart from each other, and everything the brush does
/// happens in a circle. Works on a copy; <see cref="Trees"/> is what the field gets back. Pure C#, unit-tested outside
/// Unity (see TreeGroveTests).
/// </summary>
public sealed class TreeGrove
{
    private const float CellSize = 8f;

    private readonly List<PlacedTree> trees;
    private readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
    private readonly List<GrassScatter.Place> places = new List<GrassScatter.Place>();
    private readonly List<float> weights = new List<float>();
    private readonly List<int> near = new List<int>();

    // ------------------------------------------------------------------ how new trees stand
    /// <summary>Metres between trees.</summary>
    public float Spacing = 6f;
    /// <summary>0: even, 1: groves with clearings between them.</summary>
    public float Patchiness;
    public float PatchSize = 30f;
    /// <summary>Largest angle a tree stands off from upright by itself, radians.</summary>
    public float Lean;
    /// <summary>0: trees grow straight up, 1: at right angles to the ground.</summary>
    public float FollowSlope;
    /// <summary>Metres its foot goes into the ground, for a tree of size 1: no gap on a slope.</summary>
    public float Sink = 0.05f;
    public readonly List<TreeSeed> Seeds = new List<TreeSeed>();

    public TreeGrove(IEnumerable<PlacedTree> from)
    {
        trees = new List<PlacedTree>(from);
        for (int i = 0; i < trees.Count; i++) Remember(i);
    }

    public IReadOnlyList<PlacedTree> Trees => trees;

    private static long Key(float x, float z) => ((long)(int)Math.Floor(x / CellSize) << 32) | (uint)(int)Math.Floor(z / CellSize);

    private void Remember(int tree)
    {
        long key = Key(trees[tree].x, trees[tree].z);
        if (!cells.TryGetValue(key, out List<int> cell)) cells[key] = cell = new List<int>();
        cell.Add(tree);
    }

    /// <summary>The numbers of the trees whose foot is in a circle.</summary>
    private List<int> In(float x, float z, float radius)
    {
        near.Clear();
        int x0 = (int)Math.Floor((x - radius) / CellSize), x1 = (int)Math.Floor((x + radius) / CellSize);
        int z0 = (int)Math.Floor((z - radius) / CellSize), z1 = (int)Math.Floor((z + radius) / CellSize);
        for (int i = x0; i <= x1; i++)
            for (int j = z0; j <= z1; j++)
            {
                if (!cells.TryGetValue(((long)i << 32) | (uint)j, out List<int> cell)) continue;
                foreach (int t in cell)
                {
                    float dx = trees[t].x - x, dz = trees[t].z - z;
                    if (dx * dx + dz * dz <= radius * radius) near.Add(t);
                }
            }
        return near;
    }

    /// <summary>The tree whose foot is nearest to a place, or -1 when there is none within the radius.</summary>
    public int Nearest(float x, float z, float radius)
    {
        int best = -1;
        float least = float.PositiveInfinity;
        foreach (int t in In(x, z, radius))
        {
            float dx = trees[t].x - x, dz = trees[t].z - z, d = dx * dx + dz * dz;
            if (d >= least) continue;
            least = d;
            best = t;
        }
        return best;
    }

    // ================================================================== planting

    /// <summary>
    /// Plants trees in a circle, up to the spacing: the places are fixed, so painting over the same ground adds none.
    /// <paramref name="strength"/> below 1 leaves some of the places empty. Returns how many were planted.
    /// </summary>
    public int Plant(float x, float z, float radius, float softness, float strength, GrassGround ground)
    {
        places.Clear();
        GrassScatter.Circle(x, z, radius, Density, Pattern, places);
        int planted = 0;
        foreach (GrassScatter.Place place in places)
        {
            float dx = place.X - x, dz = place.Z - z;
            if (place.Order < strength * GrassScatter.Brush((float)Math.Sqrt(dx * dx + dz * dz), radius, softness) && Plant(place, ground)) planted++;
        }
        return planted;
    }

    /// <summary>The same for a rectangle; <paramref name="share"/>: how much of the places at a point are filled, 0..1.</summary>
    public int Plant(float minX, float minZ, float maxX, float maxZ, Func<float, float, float> share, GrassGround ground)
    {
        places.Clear();
        GrassScatter.Rectangle(minX, minZ, maxX, maxZ, Density, Pattern, places);
        int planted = 0;
        foreach (GrassScatter.Place place in places)
            if (place.Order < share(place.X, place.Z) && Plant(place, ground)) planted++;
        return planted;
    }

    // The places are a little closer than the spacing: some of them fall out because they are too near to a tree.
    private float Density => 1.35f / Math.Max(0.04f, Spacing * Spacing);
    private const uint Pattern = 0x7ee5u;

    private bool Plant(in GrassScatter.Place place, GrassGround ground)
    {
        uint state = place.Seed;
        float roll = GrassScatter.Next(ref state), patch = GrassScatter.Next(ref state);
        if (Patchiness > 0f && patch > 1f - Patchiness * (1f - GrassScatter.Patches(place.X, place.Z, PatchSize, 5u))) return false;
        if (In(place.X, place.Z, Spacing * 0.78f).Count > 0) return false;
        return PlantOne(place.X, place.Z, roll, state, ground);
    }

    /// <summary>Plants one tree right there, however near others are. False: there is no ground for it.</summary>
    public bool PlantOne(float x, float z, uint seed, GrassGround ground)
    {
        uint state = seed;
        return PlantOne(x, z, GrassScatter.Next(ref state), state, ground);
    }

    private bool PlantOne(float x, float z, float roll, uint state, GrassGround ground)
    {
        weights.Clear();
        foreach (TreeSeed s in Seeds) weights.Add(s.Weight);
        int pick = GrassScatter.Pick(weights, roll);
        if (pick < 0 || !ground(x, z, out float y, out float nx, out float nz)) return false;
        TreeSeed seed = Seeds[pick];
        float size = Math.Max(0.01f, seed.SizeMin + (seed.SizeMax - seed.SizeMin) * GrassScatter.Next(ref state));
        // A tall one is not simply a larger one.
        float other = GrassScatter.Next(ref state), tall = 1f + 0.12f * (other - 0.5f), height = size * (seed.SizeMax > seed.SizeMin ? tall : 1f);
        if (seed.Apart)
        {
            height = size;
            size = Math.Max(0.01f, seed.WidthMin + (seed.WidthMax - seed.WidthMin) * other);
        }
        float yaw = GrassScatter.Next(ref state) * 6.2831853f, way = GrassScatter.Next(ref state) * 6.2831853f, lean = Lean * GrassScatter.Next(ref state);
        float ny = (float)Math.Sqrt(Math.Max(0f, 1f - nx * nx - nz * nz));
        var tree = new PlacedTree
        {
            x = x, y = y - Sink * height, z = z, sizeX = size, sizeY = height, sizeZ = size,
            kind = seed.Kind, random = (byte)(GrassScatter.Next(ref state) * 255.99f)
        };
        float slope = GrassMath.Saturate(FollowSlope);
        tree.Stand(nx * slope + (float)(Math.Sin(way) * Math.Tan(lean)), 1f + (ny - 1f) * slope, nz * slope + (float)(Math.Cos(way) * Math.Tan(lean)), yaw);
        Add(tree);
        return true;
    }

    /// <summary>Adds a tree as it is.</summary>
    public void Add(in PlacedTree tree)
    {
        trees.Add(tree);
        Remember(trees.Count - 1);
    }

    // ================================================================== changing what is there

    /// <summary>
    /// Takes trees out of a circle (<paramref name="only"/>: of these kinds). A strength below 1 thins them out. Returns
    /// how many are gone.
    /// </summary>
    public int Erase(float x, float z, float radius, float strength, ICollection<int> only, uint stamp)
    {
        var gone = new HashSet<int>();
        foreach (int t in In(x, z, radius))
        {
            if (only != null && !only.Contains(trees[t].kind)) continue;
            uint state = GrassScatter.Hash((uint)t, stamp, 3u);
            if (strength >= 1f || GrassScatter.Next(ref state) < strength * 0.5f) gone.Add(t);
        }
        return Remove(gone);
    }

    /// <summary>Takes out all trees for which this says yes. Returns how many.</summary>
    public int RemoveAll(Predicate<PlacedTree> which)
    {
        var gone = new HashSet<int>();
        for (int i = 0; i < trees.Count; i++)
            if (which(trees[i])) gone.Add(i);
        return Remove(gone);
    }

    private int Remove(HashSet<int> gone)
    {
        if (gone.Count == 0) return 0;
        int to = 0;
        for (int i = 0; i < trees.Count; i++)
            if (!gone.Contains(i)) trees[to++] = trees[i];
        trees.RemoveRange(to, trees.Count - to);
        cells.Clear();
        for (int i = 0; i < trees.Count; i++) Remember(i);
        return gone.Count;
    }

    /// <summary>Brings trees nearer to a size: 1 = as modelled. What was wider than tall stays so. Returns how many changed.</summary>
    public int Resize(float x, float z, float radius, float softness, float strength, float size, ICollection<int> only) =>
        Change(x, z, radius, softness, only, (ref PlacedTree tree, float share) =>
        {
            float now = (float)Math.Pow(Math.Max(1e-9, Math.Abs((double)tree.sizeX * tree.sizeY * tree.sizeZ)), 1.0 / 3.0), factor = 1f + (size / now - 1f) * share * strength;
            tree.sizeX *= factor;
            tree.sizeY *= factor;
            tree.sizeZ *= factor;
        });

    /// <summary>
    /// Brings every tree nearer to a height and a width of its own between these (1 = as modelled), the same ones however
    /// often the brush comes by. Returns how many changed.
    /// </summary>
    public int Vary(float x, float z, float radius, float softness, float strength, float tallMin, float tallMax, float wideMin, float wideMax, ICollection<int> only) =>
        Change(x, z, radius, softness, only, (ref PlacedTree tree, float share) =>
        {
            uint state = GrassScatter.Hash((uint)BitConverter.SingleToInt32Bits(tree.x), (uint)BitConverter.SingleToInt32Bits(tree.z), 11u);
            float tall = tallMin + (tallMax - tallMin) * GrassScatter.Next(ref state), wide = wideMin + (wideMax - wideMin) * GrassScatter.Next(ref state);
            float Factor(double now, float to) => 1f + (to / (float)Math.Max(1e-3, now) - 1f) * share * strength;
            float across = Factor(Math.Sqrt(Math.Abs((double)tree.sizeX * tree.sizeZ)), wide);
            tree.sizeY *= Factor(Math.Abs(tree.sizeY), tall);
            tree.sizeX *= across;
            tree.sizeZ *= across;
        });

    /// <summary>Paints the leaves. <paramref name="much"/>: 0 takes the paint off again. Returns how many trees changed.</summary>
    public int Tint(float x, float z, float radius, float softness, float strength, float r, float g, float b, float much, ICollection<int> only) =>
        Change(x, z, radius, softness, only, (ref PlacedTree tree, float share) =>
        {
            share *= strength;
            float had = (tree.tint >> 24) / 255f, has = had + (much - had) * share;
            // From nothing the new colour comes at once; one colour turns into another step by step.
            float turn = had < 0.01f || much < 0.01f ? (much < 0.01f ? 0f : 1f) : share;
            uint before = tree.tint;
            float Mix(int shift, float to)
            {
                float now = (before >> shift & 255) / 255f;
                return now + (to - now) * turn;
            }
            tree.tint = PlacedTree.Colour(Mix(0, r), Mix(8, g), Mix(16, b), Math.Abs(has - much) < 0.004f ? much : has);
        });

    /// <summary>Puts trees back on the ground; where there is none they stay. Returns how many moved.</summary>
    public int Settle(float x, float z, float radius, GrassGround ground)
    {
        int moved = 0;
        foreach (int t in In(x, z, radius)) moved += Settle(t, ground) ? 1 : 0;
        return moved;
    }

    public bool Settle(int index, GrassGround ground)
    {
        PlacedTree tree = trees[index];
        if (!ground(tree.x, tree.z, out float y, out float _, out float _)) return false;
        y -= Sink * tree.sizeY;
        if (Math.Abs(y - tree.y) < 1e-3f) return false;
        tree.y = y;
        trees[index] = tree;
        return true;
    }

    private delegate void Edit(ref PlacedTree tree, float share);

    private int Change(float x, float z, float radius, float softness, ICollection<int> only, Edit edit)
    {
        int changed = 0;
        foreach (int t in In(x, z, radius))
        {
            PlacedTree tree = trees[t];
            if (only != null && !only.Contains(tree.kind)) continue;
            float dx = tree.x - x, dz = tree.z - z, share = GrassScatter.Brush((float)Math.Sqrt(dx * dx + dz * dz), radius, softness);
            if (!(share > 0f)) continue;
            edit(ref tree, share);
            trees[t] = tree;
            changed++;
        }
        return changed;
    }
}
