using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// The trees of one field ready for drawing: their matrices to the world, in the order of the culling's squares, on the
/// graphics card and (for devices without compute shaders) here. Made anew when the field, its trees or their kinds change.
/// </summary>
internal sealed class TreeStand : IDisposable
{
    /// <summary>TreePlaced in SimpleMovementsTreeCommon.hlsl.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Placed
    {
        public Vector4 X, Y, Z;
        public uint Tint;
        public float Random, Size, Unused;
        public const int Bytes = 64;
    }

    /// <summary>Seconds a tree shakes after it was hit.</summary>
    private const float ShakesFor = 1.3f;

    private readonly TreeField field;
    private readonly HashSet<int> gone = new HashSet<int>();
    private readonly List<TreeCuller.Spot> spots = new List<TreeCuller.Spot>();
    // Trees that shake right now, by their spot: when they were hit and how hard.
    private readonly Dictionary<int, (float since, float strength)> shaken = new Dictionary<int, (float, float)>();
    private TreeKind[] kindsSeen = Array.Empty<TreeKind>();
    private float[] reachSeen = Array.Empty<float>();
    private int[] versionsSeen = Array.Empty<int>();
    private TreeFieldData dataSeen;
    private int versionSeen;
    private Matrix4x4 placeSeen;
    private int[] spotOf = Array.Empty<int>();

    public TreeStand(TreeField field)
    {
        this.field = field;
    }

    public TreeCuller Culler { get; } = new TreeCuller();
    /// <summary>One per spot of the culler.</summary>
    public Placed[] Trees { get; private set; } = Array.Empty<Placed>();
    public GraphicsBuffer Buffer { get; private set; }
    /// <summary>The tallest kind, metres in the world, at the size of the largest tree.</summary>
    public float Tallest { get; private set; }

    /// <summary>A tree's place in the space of its field.</summary>
    public static Matrix4x4 Place(in PlacedTree tree) =>
        Matrix4x4.TRS(new Vector3(tree.x, tree.y, tree.z), Turn(tree), new Vector3(tree.sizeX, tree.sizeY, tree.sizeZ));

    public static Quaternion Turn(in PlacedTree tree)
    {
        float l = tree.turnX * tree.turnX + tree.turnY * tree.turnY + tree.turnZ * tree.turnZ + tree.turnW * tree.turnW;
        return l > 1e-6f ? new Quaternion(tree.turnX, tree.turnY, tree.turnZ, tree.turnW).normalized : Quaternion.identity;
    }

    /// <summary>Brings everything up to date. False when there is nothing to draw.</summary>
    public bool Sync(bool gpu)
    {
        TreeFieldData data = field.Data;
        IReadOnlyList<TreeKind> kinds = data.Kinds;
        Matrix4x4 place = field.transform.localToWorldMatrix;
        bool changed = !ReferenceEquals(dataSeen, data) || versionSeen != data.Version || placeSeen != place || kindsSeen.Length != kinds.Count || (Buffer != null) != gpu && Trees.Length > 0;
        for (int k = 0; !changed && k < kindsSeen.Length; k++) changed = !ReferenceEquals(kindsSeen[k], kinds[k]) || versionsSeen[k] != VersionOf(kinds[k]) || reachSeen[k] != ReachOf(kinds[k]);
        if (changed) Take(data, place, gpu);
        return Trees.Length > 0;
    }

    private static int VersionOf(TreeKind kind) => kind == null ? -1 : kind.Ready ? kind.Version : -2;

    /// <summary>How far anything of a tree of size 1 can get from its place in the strongest wind.</summary>
    private static float ReachOf(TreeKind kind) => kind == null ? 0f : new TreeBreeze { Strength = TreeWind.Strongest, Gusty = 1f }.Reach(kind.Give, kind.Height, 1f);

    private void Take(TreeFieldData data, in Matrix4x4 place, bool gpu)
    {
        if (!ReferenceEquals(dataSeen, data) || versionSeen != data.Version) shaken.Clear();
        if (!ReferenceEquals(dataSeen, data)) gone.Clear();
        dataSeen = data;
        versionSeen = data.Version;
        placeSeen = place;
        int count = data.Kinds.Count;
        if (kindsSeen.Length != count)
        {
            kindsSeen = new TreeKind[count];
            versionsSeen = new int[count];
            reachSeen = new float[count];
        }
        for (int k = 0; k < count; k++)
        {
            kindsSeen[k] = data.Kinds[k];
            versionsSeen[k] = VersionOf(kindsSeen[k]);
            reachSeen[k] = ReachOf(kindsSeen[k]);
        }

        IReadOnlyList<PlacedTree> trees = data.Trees;
        spots.Clear();
        Tallest = 0f;
        for (int t = 0; t < trees.Count; t++)
        {
            PlacedTree tree = trees[t];
            // One of a kind that cannot be drawn keeps its number, and is left out.
            if ((uint)tree.kind >= (uint)count || versionsSeen[tree.kind] < 0) continue;
            TreeKind kind = kindsSeen[tree.kind];
            Matrix4x4 m = place * Place(tree);
            float size = SizeOf(m);
            Vector3 centre = m.MultiplyPoint3x4(kind.Bounds.center);
            spots.Add(new TreeCuller.Spot
            {
                X = centre.x, Y = centre.y, Z = centre.z, Radius = kind.Bounds.extents.magnitude * size + reachSeen[tree.kind] * Mathf.Max(1f, size),
                Size = gone.Contains(t) ? 0f : size, Kind = tree.kind, Tree = t
            });
            Tallest = Mathf.Max(Tallest, kind.Height * size);
        }
        Culler.SetTrees(spots, count);

        TreeCuller.Spot[] sorted = Culler.Spots;
        Trees = new Placed[sorted.Length];
        spotOf = new int[trees.Count];
        for (int t = 0; t < spotOf.Length; t++) spotOf[t] = -1;
        for (int i = 0; i < sorted.Length; i++)
        {
            PlacedTree tree = trees[sorted[i].Tree];
            Matrix4x4 m = place * Place(tree);
            spotOf[sorted[i].Tree] = i;
            Trees[i] = new Placed { X = m.GetRow(0), Y = m.GetRow(1), Z = m.GetRow(2), Tint = tree.tint, Random = tree.random * (1f / 255f), Size = SizeOf(m) };
        }
        if (!gpu || Trees.Length == 0)
        {
            Buffer?.Dispose();
            Buffer = null;
            return;
        }
        if (Buffer == null || !Buffer.IsValid() || Buffer.count < Trees.Length || Buffer.count > Trees.Length * 2 + 64)
        {
            Buffer?.Dispose();
            Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Trees.Length + Trees.Length / 4, Placed.Bytes);
        }
        Buffer.SetData(Trees);
    }

    /// <summary>The largest factor a matrix has on anything's size.</summary>
    private static float SizeOf(in Matrix4x4 m) =>
        Mathf.Sqrt(Mathf.Max(((Vector3)m.GetColumn(0)).sqrMagnitude, Mathf.Max(((Vector3)m.GetColumn(1)).sqrMagnitude, ((Vector3)m.GetColumn(2)).sqrMagnitude)));

    // ================================================================== single trees

    /// <summary>The spot of a tree in the culler, or -1: it is not drawn.</summary>
    public int SpotOf(int tree) => (uint)tree < (uint)spotOf.Length ? spotOf[tree] : -1;

    public void SetStanding(int tree, bool standing)
    {
        if (standing ? !gone.Remove(tree) : !gone.Add(tree)) return;
        int spot = SpotOf(tree);
        if (spot >= 0) Culler.Spots[spot].Size = standing ? Trees[spot].Size : 0f;
    }

    public bool IsStanding(int tree) => !gone.Contains(tree);

    public void Shake(int tree, float strength)
    {
        int spot = SpotOf(tree);
        if (spot < 0 || strength <= ShakeOf(spot)) return;
        shaken[spot] = (Time.time, strength);
    }

    /// <summary>How much a tree shakes now: dies away within a second.</summary>
    public float ShakeOf(int spot)
    {
        if (shaken.Count == 0 || !shaken.TryGetValue(spot, out (float since, float strength) hit)) return 0f;
        float left = 1f - (Time.time - hit.since) / ShakesFor;
        if (left > 0f) return hit.strength * left * left;
        shaken.Remove(spot);
        return 0f;
    }

    public void Dispose()
    {
        Buffer?.Dispose();
        Buffer = null;
        dataSeen = null;
        Trees = Array.Empty<Placed>();
    }
}
