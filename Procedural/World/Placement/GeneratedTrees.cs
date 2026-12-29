using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Draws the painted trees of the generated world: those of all chunks that are shown are in one <see cref="TreeField"/>, so
/// their number of draw calls does not grow with the view distance. A chunk's trees join it when their places are decided
/// and leave it with the chunk; everything that takes time was done on a worker thread (<see cref="ChunkTrees"/>).
/// <para>Their colliders are objects of the chunk (see <see cref="PlacementInstantiator"/>). Owned by
/// <see cref="EndlessTerrain"/>. Main thread only.</para>
/// </summary>
public sealed class GeneratedTrees
{
    private readonly TerrainGenerator generator;
    private readonly Transform parent;
    private TreeField treeField;
    private TreeFieldData data;

    /// <param name="generator">Whose settings (Painted Trees) they are drawn with.</param>
    /// <param name="parent">Where the field goes in the hierarchy (it stays where it is in the world).</param>
    public GeneratedTrees(TerrainGenerator generator, Transform parent)
    {
        this.generator = generator;
        this.parent = parent;
    }

    /// <summary>The field that draws the trees; null as long as there are none.</summary>
    public TreeField Field => treeField;

    /// <summary>Trees that are shown now, whether a camera sees them or not.</summary>
    public int Count
    {
        get
        {
            int count = 0;
            if (treeField != null)
                foreach (TreeBatch group in treeField.Groups)
                    count += group.Count;
            return count;
        }
    }

    /// <summary>
    /// Shows a chunk's trees except the ones with the placement indices in <paramref name="removed"/>.
    /// <paramref name="fell"/> is told the placement index when a script takes one away (<see cref="TreeField.SetStanding"/>).
    /// </summary>
    public void Show(ChunkTrees trees, HashSet<int> removed, Action<int> fell)
    {
        trees.Group.PutBackAll();
        if (removed != null)
            foreach (int placement in removed)
                trees.Group.SetStanding(trees.NumberOf(placement), false);
        trees.Group.Felled = number => fell(trees.PlacementOf(number));
        MakeField();
        treeField.Add(trees.Group);
    }

    public void Hide(ChunkTrees trees)
    {
        if (treeField != null)
            treeField.Remove(trees.Group);
        trees.Group.Felled = null;
    }

    /// <summary>The object with a placement index is gone: if it is a tree, it is not drawn any more.</summary>
    public void TakeAway(ChunkTrees trees, int placement)
    {
        int number = trees.NumberOf(placement);
        if (number < 0)
            return;
        TreeBatch group = trees.Group;
        if (group.Field != null && group.Field.Stand != null)
            group.Field.Stand.SetStanding(group.First + number, false);
        else
            group.SetStanding(number, false);
    }

    /// <summary>Once a frame: the generator's settings apply at once.</summary>
    public void Update()
    {
        if (treeField == null)
            return;
        treeField.Distance = generator.PaintedTreeDistance;
        treeField.Detail = generator.PaintedTreeDetail;
        treeField.Shadows = generator.PaintedTreeShadows;
        treeField.FallingLeaves = generator.PaintedTreeLeaves;
        treeField.FollowWeather = generator.VegetationFollowsWeather;
    }

    /// <summary>Takes the field away; the chunks' trees must have been hidden.</summary>
    public void Clear()
    {
        Discard(treeField != null ? treeField.gameObject : null);
        Discard(data);
        treeField = null;
        data = null;
    }

    private void MakeField()
    {
        if (treeField != null)
            return;
        if (data == null)
        {
            data = ScriptableObject.CreateInstance<TreeFieldData>();
            data.name = "Generated Trees";
            data.hideFlags = HideFlags.DontSave;
        }
        var holder = new GameObject("Generated Trees") { hideFlags = parent != null ? parent.gameObject.hideFlags : HideFlags.None };
        holder.SetActive(false);
        holder.transform.SetParent(parent, true);
        treeField = holder.AddComponent<TreeField>();
        treeField.Colliders = TreeColliderTime.None;
        treeField.Data = data;
        Update();
        holder.SetActive(true);
    }

    private static void Discard(Object o)
    {
        if (o == null)
            return;
        if (Application.isPlaying)
            Object.Destroy(o);
        else
            Object.DestroyImmediate(o);
    }
}
