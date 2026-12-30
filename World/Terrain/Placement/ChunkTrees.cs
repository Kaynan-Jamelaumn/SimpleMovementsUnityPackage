using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The painted trees among a chunk's placements (<see cref="PlacedObjectDrawing.PaintedTree"/>), ready to be drawn by the
/// world's <see cref="TreeField"/>. Made on a worker thread right after the placements, and kept with them.
/// </summary>
public sealed class ChunkTrees
{
    // What the hash of a tree's place is for.
    private const int StreamRandom = 71, StreamPaint = 72, StreamPaintGroups = 73;

    internal readonly TreeBatch Group;
    private readonly int[] placements;

    private ChunkTrees(TreeBatch group, int[] placements)
    {
        Group = group;
        this.placements = placements;
    }

    public int Count => placements.Length;

    /// <summary>The number of the tree with a placement index, or -1: that placement is no painted tree.</summary>
    public int NumberOf(int placement) => Math.Max(-1, Array.BinarySearch(placements, placement));

    /// <summary>The placement index of a tree.</summary>
    public int PlacementOf(int number) => placements[number];

    /// <summary>The painted trees of a chunk; null when it has none. On any thread.</summary>
    public static ChunkTrees From(PlacementResult result)
    {
        PlacementPlan plan = result?.Plan;
        if (plan == null || plan.TreeKinds.Length == 0)
            return null;
        int count = 0;
        foreach (ObjectPlacement placed in result.Objects)
            if (plan.Types[placed.Type].TreeNumber >= 0)
                count++;
        if (count == 0)
            return null;

        var trees = new PlacedTree[count];
        var placements = new int[count];
        count = 0;
        for (int i = 0; i < result.Objects.Count; i++)
        {
            ObjectPlacement placed = result.Objects[i];
            PlacementType type = plan.Types[placed.Type];
            if (type.TreeNumber < 0)
                continue;
            // The place decides, not the number: a tree looks the same whatever stands before it in the list.
            int x = Mathf.RoundToInt(placed.Position.x * 16f), z = Mathf.RoundToInt(placed.Position.z * 16f);
            placements[count] = i;
            trees[count++] = new PlacedTree
            {
                x = placed.Position.x, y = placed.Position.y, z = placed.Position.z,
                turnX = placed.Rotation.x, turnY = placed.Rotation.y, turnZ = placed.Rotation.z, turnW = placed.Rotation.w,
                sizeX = placed.Scale.x, sizeY = placed.Scale.y, sizeZ = placed.Scale.z,
                random = (byte)(PlacementRandom.Hash(type.Seed, type.Salt, x, z, StreamRandom) & 255),
                tint = Paint(type, x, z, placed.Position),
                kind = type.TreeNumber,
            };
        }
        return new ChunkTrees(new TreeBatch(trees, plan.TreeKinds, plan.TreeLooks, Matrix4x4.identity), placements);
    }

    /// <summary>The colour a tree's leaves are painted.</summary>
    private static uint Paint(PlacementType type, int x, int z, Vector3 at)
    {
        LeafPaintRules paint = type.Def.leafPaint;
        if (paint == null || !(paint.amount > 0f))
            return 0u;
        float mix = PlacementRandom.Value(type.Seed, type.Salt, x, z, StreamPaint);
        if (paint.groupSize > 0f)
        {
            float group = PlacementRandom.Noise(at.x / paint.groupSize, at.z / paint.groupSize, type.Seed, type.Salt ^ StreamPaintGroups, 2);
            // Noise keeps to the middle: spread out, so that both colours come up.
            mix = Mathf.Clamp01((group - 0.5f) * 2f + 0.5f + (mix - 0.5f) * 0.3f);
        }
        Color colour = Color.Lerp(paint.from, paint.to, mix);
        return PlacedTree.Colour(colour.r, colour.g, colour.b, paint.amount);
    }
}
