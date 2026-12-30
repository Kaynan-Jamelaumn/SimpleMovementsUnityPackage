using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What has to be known about a kind of tree to find its trees in a picture. Read on the main thread, used on any.</summary>
internal readonly struct TreeKindLook
{
    /// <summary>Of its shape. Below 0: there is nothing to draw.</summary>
    public readonly int Version;
    /// <summary>The ball around a tree of size 1, and its height.</summary>
    public readonly Vector3 Centre;
    public readonly float Radius, Height;
    /// <summary>How far anything of it can get from its place in the strongest wind.</summary>
    public readonly float Reach;

    public TreeKindLook(TreeKind kind)
    {
        Version = kind == null ? -1 : kind.Ready ? kind.Version : -2;
        Centre = kind == null ? Vector3.zero : kind.Bounds.center;
        Radius = kind == null ? 0f : kind.Bounds.extents.magnitude;
        Height = kind == null ? 0f : kind.Height;
        Reach = kind == null ? 0f : new TreeBreeze { Strength = TreeWind.Strongest, Gusty = 1f }.Reach(kind.Give, kind.Height, 1f);
    }

    public static TreeKindLook[] Of(IReadOnlyList<TreeKind> kinds)
    {
        var looks = new TreeKindLook[kinds.Count];
        for (int k = 0; k < looks.Length; k++) looks[k] = new TreeKindLook(kinds[k]);
        return looks;
    }

    public bool Same(in TreeKindLook other) => Version == other.Version && Reach == other.Reach;
}

/// <summary>
/// Trees that are drawn by a field and come and go together. The painted ones of a field are one group; others can join them
/// while the game runs (<see cref="TreeField.Add"/>), like the trees of a chunk of a generated world. Everything that takes
/// time is done when a group is made, on any thread: joining a field is a matter of copying.
/// </summary>
internal sealed class TreeBatch
{
    private readonly IReadOnlyList<PlacedTree> trees;
    private readonly IReadOnlyList<TreeKind> kinds;
    private TreeKindLook[] looks;
    private Matrix4x4 place;
    private HashSet<int> gone;

    /// <param name="trees">Not changed any more. Their kinds are numbers in <paramref name="kinds"/>.</param>
    /// <param name="looks">Of the <paramref name="kinds"/> (<see cref="TreeKindLook.Of"/>).</param>
    /// <param name="place">Of the field in the world.</param>
    /// <param name="gone">The numbers of the trees that are not there any more, or null.</param>
    public TreeBatch(IReadOnlyList<PlacedTree> trees, IReadOnlyList<TreeKind> kinds, TreeKindLook[] looks, in Matrix4x4 place, HashSet<int> gone = null)
    {
        this.trees = trees;
        this.kinds = kinds;
        this.gone = gone;
        Prepare(looks, place);
    }

    public IReadOnlyList<PlacedTree> Trees => trees;
    public IReadOnlyList<TreeKind> Kinds => kinds;
    public int Count => trees.Count;

    /// <summary>For the culling, those of one square after the other; the numbers are the group's own. Size 0: not there.</summary>
    public TreeCuller.Spot[] Spots { get; private set; }
    public TreeCuller.Cell[] Squares { get; private set; }
    /// <summary>For the graphics card: one per spot.</summary>
    public TreeStand.Placed[] Drawn { get; private set; }
    /// <summary>The tallest of them, metres.</summary>
    public float Tallest { get; private set; }

    /// <summary>The field it stands in, and the number its first tree has there.</summary>
    public TreeField Field;
    public int First;

    /// <summary>What to do when a script takes one of them away (<see cref="TreeField.SetStanding"/>); null: nothing more than that.</summary>
    public Action<int> Felled;

    private int[] spotOf;

    private void Prepare(TreeKindLook[] with, in Matrix4x4 at)
    {
        looks = with;
        place = at;
        var spots = new List<TreeCuller.Spot>(trees.Count);
        Tallest = 0f;
        for (int t = 0; t < trees.Count; t++)
        {
            PlacedTree tree = trees[t];
            // One of a kind that cannot be drawn keeps its number, and is left out.
            if ((uint)tree.kind >= (uint)looks.Length || looks[tree.kind].Version < 0) continue;
            TreeKindLook look = looks[tree.kind];
            Matrix4x4 m = place * TreeStand.Place(tree);
            float size = SizeOf(m);
            Vector3 centre = m.MultiplyPoint3x4(look.Centre);
            spots.Add(new TreeCuller.Spot
            {
                X = centre.x, Y = centre.y, Z = centre.z, Radius = look.Radius * size + look.Reach * Mathf.Max(1f, size),
                Size = IsStanding(t) ? size : 0f, Kind = tree.kind, Tree = t
            });
            Tallest = Mathf.Max(Tallest, look.Height * size);
        }
        TreeCuller.Sort(spots, out TreeCuller.Spot[] sorted, out TreeCuller.Cell[] squares);
        Spots = sorted;
        Squares = squares;

        Drawn = new TreeStand.Placed[sorted.Length];
        spotOf = new int[trees.Count];
        for (int t = 0; t < spotOf.Length; t++) spotOf[t] = -1;
        for (int i = 0; i < sorted.Length; i++)
        {
            PlacedTree tree = trees[sorted[i].Tree];
            Matrix4x4 m = place * TreeStand.Place(tree);
            spotOf[sorted[i].Tree] = i;
            Drawn[i] = new TreeStand.Placed { X = m.GetRow(0), Y = m.GetRow(1), Z = m.GetRow(2), Tint = tree.tint, Random = tree.random * (1f / 255f), Size = SizeOf(m) };
        }
    }

    /// <summary>Brings it up to date with its kinds and the place of its field, which hardly ever change.</summary>
    public void Follow(in Matrix4x4 at)
    {
        bool same = Near(place, at);
        for (int k = 0; same && k < looks.Length; k++) same = looks[k].Same(new TreeKindLook(kinds[k]));
        if (!same) Prepare(TreeKindLook.Of(kinds), at);
    }

    /// <summary>Within a millimetre: a field below another object is hardly ever exactly at zero.</summary>
    private static bool Near(in Matrix4x4 a, in Matrix4x4 b)
    {
        for (int i = 0; i < 12; i++)
            if (Mathf.Abs(a[i] - b[i]) > 1e-6f) return false;
        for (int i = 12; i < 15; i++)
            if (Mathf.Abs(a[i] - b[i]) > 1e-3f) return false;
        return true;
    }

    /// <summary>The largest factor a matrix has on anything's size.</summary>
    private static float SizeOf(in Matrix4x4 m) =>
        Mathf.Sqrt(Mathf.Max(((Vector3)m.GetColumn(0)).sqrMagnitude, Mathf.Max(((Vector3)m.GetColumn(1)).sqrMagnitude, ((Vector3)m.GetColumn(2)).sqrMagnitude)));

    /// <summary>The spot of one of its trees, or -1: it is not drawn.</summary>
    public int SpotOf(int tree) => (uint)tree < (uint)spotOf.Length ? spotOf[tree] : -1;

    public bool IsStanding(int tree) => gone == null || !gone.Contains(tree);

    /// <summary>All its trees stand again.</summary>
    public void PutBackAll()
    {
        if (gone == null || gone.Count == 0) return;
        foreach (int tree in gone)
            if (spotOf[tree] >= 0) Spots[spotOf[tree]].Size = Drawn[spotOf[tree]].Size;
        gone.Clear();
    }

    /// <summary>Takes one of its trees away or puts it back. False: nothing changed.</summary>
    public bool SetStanding(int tree, bool standing)
    {
        if ((uint)tree >= (uint)trees.Count || standing == IsStanding(tree)) return false;
        if (standing) gone.Remove(tree);
        else (gone ??= new HashSet<int>()).Add(tree);
        int spot = spotOf[tree];
        if (spot >= 0) Spots[spot].Size = standing ? Drawn[spot].Size : 0f;
        return true;
    }
}
