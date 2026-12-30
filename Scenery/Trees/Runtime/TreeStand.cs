using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// The trees of one field ready for drawing: their matrices to the world, in the order of the culling's squares, on the
/// graphics card and (for devices without compute shaders) here. Made anew when the field, its trees or their kinds change.
/// Groups that join while the game runs (<see cref="TreeBatch"/>) get a place behind the painted ones and keep it: only
/// theirs is sent to the graphics card.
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
    private readonly HashSet<int> gone = new HashSet<int>(); // of the painted ones
    // Trees that shake right now, by their spot: when they were hit and how hard.
    private readonly Dictionary<int, (float since, float strength)> shaken = new Dictionary<int, (float, float)>();
    private readonly List<int> scratch = new List<int>();
    private TreeKind[] kindsSeen = Array.Empty<TreeKind>();
    private TreeKindLook[] looks = Array.Empty<TreeKindLook>();
    private TreeFieldData dataSeen;
    private int versionSeen;
    private Matrix4x4 placeSeen;

    private TreeBatch painted;
    // The other groups by their numbers, and those of them whose trees are not among the ones below yet.
    private readonly List<TreeBatch> groups = new List<TreeBatch>(), waiting = new List<TreeBatch>();
    private bool regrouped;
    // Once there are such groups: all trees together, with gaps where groups were.
    private TreeCuller.Spot[] spots;
    private Placed[] placed;
    private TreeCuller.Cell[] squares = Array.Empty<TreeCuller.Cell>();
    private int[] numbers = Array.Empty<int>();
    private int end; // of what is used of the lists

    public TreeStand(TreeField field)
    {
        this.field = field;
        foreach (TreeBatch group in field.Groups) Add(group);
    }

    public TreeCuller Culler { get; } = new TreeCuller();
    /// <summary>One per spot of the culler.</summary>
    public Placed[] Trees { get; private set; } = Array.Empty<Placed>();
    public GraphicsBuffer Buffer { get; private set; }
    /// <summary>The tallest kind, metres in the world, at the size of the largest tree.</summary>
    public float Tallest { get; private set; }

    /// <summary>Trees of the field, all groups together.</summary>
    public int Count
    {
        get
        {
            int count = Painted;
            foreach (TreeBatch group in groups) count += group.Count;
            return count;
        }
    }

    // (this.field: in a property, C# 14 takes the bare word for a keyword.)
    private int Painted => this.field.Data != null ? this.field.Data.Trees.Count : 0;

    /// <summary>A tree's place in the space of its field.</summary>
    public static Matrix4x4 Place(in PlacedTree tree) =>
        Matrix4x4.TRS(new Vector3(tree.x, tree.y, tree.z), Turn(tree), new Vector3(tree.sizeX, tree.sizeY, tree.sizeZ));

    public static Quaternion Turn(in PlacedTree tree)
    {
        float l = tree.turnX * tree.turnX + tree.turnY * tree.turnY + tree.turnZ * tree.turnZ + tree.turnW * tree.turnW;
        return l > 1e-6f ? new Quaternion(tree.turnX, tree.turnY, tree.turnZ, tree.turnW).normalized : Quaternion.identity;
    }

    // ================================================================== groups

    /// <summary>Gives a group its numbers: the smallest gap that is large enough, or behind all others.</summary>
    public void Add(TreeBatch group)
    {
        int from = -1, before = 0, least = int.MaxValue, at = Painted;
        for (int i = 0; i < groups.Count; i++)
        {
            int gap = groups[i].First - at;
            if (gap >= group.Count && gap < least)
            {
                from = at;
                before = i;
                least = gap;
            }
            at = groups[i].First + groups[i].Count;
        }
        group.First = from >= 0 ? from : at;
        groups.Insert(from >= 0 ? before : groups.Count, group);
        waiting.Add(group);
    }

    public void Remove(TreeBatch group)
    {
        if (!groups.Remove(group)) return;
        regrouped = true;
        if (waiting.Remove(group)) return;
        // Whoever remembers a spot of it finds nothing there.
        for (int i = group.First; i < group.First + group.Count; i++) spots[i].Size = 0f;
        scratch.Clear();
        foreach (int spot in shaken.Keys)
            if (spot >= group.First && spot < group.First + group.Count) scratch.Add(spot);
        foreach (int spot in scratch) shaken.Remove(spot);
    }

    /// <summary>The group a tree came with, and its number there; null: it is one of the painted ones.</summary>
    public TreeBatch GroupOf(int tree, out int number)
    {
        int low = 0, high = groups.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            TreeBatch group = groups[middle];
            if (tree < group.First) high = middle - 1;
            else if (tree >= group.First + group.Count) low = middle + 1;
            else
            {
                number = tree - group.First;
                return group;
            }
        }
        number = tree;
        return null;
    }

    /// <summary>The tree with a number; false: there is none.</summary>
    public bool TryGet(int tree, out PlacedTree found)
    {
        TreeBatch group = GroupOf(tree, out int number);
        IReadOnlyList<PlacedTree> trees = group != null ? group.Trees : field.Data != null ? field.Data.Trees : null;
        bool there = trees != null && (uint)number < (uint)trees.Count;
        found = there ? trees[number] : default;
        return there;
    }

    // ================================================================== up to date

    /// <summary>Brings everything up to date. False when there is nothing to draw.</summary>
    public bool Sync(bool gpu)
    {
        TreeFieldData data = field.Data;
        IReadOnlyList<TreeKind> kinds = data.Kinds;
        Matrix4x4 place = field.transform.localToWorldMatrix;
        bool changed = !ReferenceEquals(dataSeen, data) || versionSeen != data.Version || placeSeen != place || kindsSeen.Length != kinds.Count || (Buffer != null) != (gpu && end > 0);
        for (int k = 0; !changed && k < kindsSeen.Length; k++) changed = !ReferenceEquals(kindsSeen[k], kinds[k]) || !looks[k].Same(new TreeKindLook(kinds[k]));
        if (changed) Take(data, place);
        if (changed || regrouped || waiting.Count > 0) Arrange(gpu, changed);
        return painted.Spots.Length > 0 || groups.Count > 0;
    }

    /// <summary>The painted trees, and what is to be known about all kinds.</summary>
    private void Take(TreeFieldData data, in Matrix4x4 place)
    {
        if (!ReferenceEquals(dataSeen, data) || versionSeen != data.Version) shaken.Clear();
        // (Not before the first picture: a game that was loaded says which trees are gone as soon as it starts.)
        if (!(dataSeen is null) && !ReferenceEquals(dataSeen, data)) gone.Clear();
        dataSeen = data;
        versionSeen = data.Version;
        placeSeen = place;
        kindsSeen = new TreeKind[data.Kinds.Count];
        for (int k = 0; k < kindsSeen.Length; k++) kindsSeen[k] = data.Kinds[k];
        looks = TreeKindLook.Of(kindsSeen);
        painted = new TreeBatch(data.Trees, kindsSeen, looks, place, gone);
        // Painting while the game runs: more of them than there were numbers for.
        for (int i = 0, at = painted.Count; i < groups.Count && groups[i].First < at; at += groups[i++].Count) groups[i].First = at;
    }

    /// <summary>Puts all groups into one list. <paramref name="all"/>: anew; otherwise only the ones that are waiting.</summary>
    private void Arrange(bool gpu, bool all)
    {
        regrouped = false;
        TreeCuller.Cell[] use;
        int count;
        if (groups.Count == 0 && spots == null)
        {
            // The painted ones alone, as they are.
            Trees = painted.Drawn;
            end = Trees.Length;
            use = painted.Squares;
            count = use.Length;
            Tallest = painted.Tallest;
        }
        else
        {
            end = groups.Count > 0 ? groups[groups.Count - 1].First + groups[groups.Count - 1].Count : painted.Count;
            if (all)
            {
                waiting.Clear();
                waiting.AddRange(groups);
            }
            all |= spots == null;
            if (spots == null || spots.Length < end)
            {
                // Everything keeps its place, with room for the next ones.
                int room = Math.Max(1024, end + end / 2);
                Array.Resize(ref spots, room);
                Array.Resize(ref placed, room);
            }
            if (all) Copy(painted, 0);
            foreach (TreeBatch group in waiting)
            {
                group.Follow(placeSeen);
                Copy(group, group.First);
            }

            count = painted.Squares.Length;
            foreach (TreeBatch group in groups) count += group.Squares.Length;
            if (squares.Length < count) squares = new TreeCuller.Cell[count + count / 2];
            use = squares;
            count = 0;
            Tallest = 0f;
            Join(painted, 0, ref count);
            foreach (TreeBatch group in groups) Join(group, group.First, ref count);
            Trees = placed;
        }
        Culler.SetTrees(ReferenceEquals(Trees, placed) ? spots : painted.Spots, use, count, kindsSeen.Length);
        Send(gpu, all);
        waiting.Clear();
    }

    private void Copy(TreeBatch group, int first)
    {
        if (numbers.Length < group.Kinds.Count) numbers = new int[group.Kinds.Count];
        for (int k = 0; k < group.Kinds.Count; k++) numbers[k] = Array.IndexOf(kindsSeen, group.Kinds[k]);
        for (int i = 0; i < group.Spots.Length; i++)
        {
            TreeCuller.Spot spot = group.Spots[i];
            spot.Kind = numbers[spot.Kind];
            spot.Tree += first;
            if (spot.Kind < 0) spot.Kind = 0; // cannot be: a field knows the kinds of its groups
            spots[first + i] = spot;
        }
        // The rest are trees of kinds that cannot be drawn.
        Array.Clear(spots, first + group.Spots.Length, group.Count - group.Spots.Length);
        Array.Copy(group.Drawn, 0, placed, first, group.Drawn.Length);
    }

    private void Join(TreeBatch group, int first, ref int count)
    {
        foreach (TreeCuller.Cell square in group.Squares)
        {
            squares[count] = square;
            squares[count++].First += first;
        }
        Tallest = Mathf.Max(Tallest, group.Tallest);
    }

    /// <summary>Sends what is new to the graphics card.</summary>
    private void Send(bool gpu, bool all)
    {
        if (!gpu || end == 0)
        {
            Buffer?.Dispose();
            Buffer = null;
            return;
        }
        bool together = ReferenceEquals(Trees, placed);
        int room = together ? Trees.Length : Trees.Length + Trees.Length / 4;
        if (Buffer == null || !Buffer.IsValid() || Buffer.count < Trees.Length || Buffer.count > room * 2 + 64)
        {
            Buffer?.Dispose();
            Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, room, Placed.Bytes);
            all = true;
        }
        if (all) Buffer.SetData(Trees, 0, 0, end);
        else
            foreach (TreeBatch group in waiting)
                if (group.Drawn.Length > 0) Buffer.SetData(group.Drawn, 0, group.First, group.Drawn.Length);
    }

    // ================================================================== single trees

    /// <summary>The spot of a tree in the culler, or -1: it is not drawn.</summary>
    public int SpotOf(int tree)
    {
        TreeBatch group = GroupOf(tree, out int number);
        if (group == null) return painted != null ? painted.SpotOf(number) : -1;
        int spot = waiting.Contains(group) ? -1 : group.SpotOf(number);
        return spot < 0 ? -1 : group.First + spot;
    }

    public void SetStanding(int tree, bool standing)
    {
        TreeBatch group = GroupOf(tree, out int number) ?? painted;
        if (group == null ? standing ? !gone.Remove(tree) : !gone.Add(tree) : !group.SetStanding(number, standing)) return;
        int spot = SpotOf(tree);
        if (spot >= 0) Culler.Spots[spot].Size = standing ? Trees[spot].Size : 0f;
    }

    public bool IsStanding(int tree)
    {
        TreeBatch group = GroupOf(tree, out int number);
        return group != null ? group.IsStanding(number) : !gone.Contains(tree);
    }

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
        groups.Clear();
        waiting.Clear();
    }
}
