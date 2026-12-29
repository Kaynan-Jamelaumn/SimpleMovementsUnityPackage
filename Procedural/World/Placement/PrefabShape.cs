using UnityEngine;

/// <summary>
/// The measured size of a placeable prefab, in its root's local space: the box around its renderers, the box
/// around its colliders and the box around its base (the part resting on the ground). Measured once on the
/// main thread (see <see cref="PrefabShapeCache"/>) and then read by object placement on worker threads,
/// which is why it is plain data.
/// </summary>
public sealed class PrefabShape
{
    /// <summary>Box around the renderers (root local space, before the root's own scale).</summary>
    public Vector3 RendererMin, RendererMax;
    /// <summary>Box around the colliders (root local space, before the root's own scale).</summary>
    public Vector3 ColliderMin, ColliderMax;
    /// <summary>
    /// Box around the base: the mesh vertices in the bottom tenth of the object's height (a tree's trunk rather
    /// than its canopy). Only measured when every mesh has Read/Write enabled (see <see cref="HasBase"/>).
    /// </summary>
    public Vector3 BaseMin, BaseMax;
    public bool HasRenderers, HasColliders, HasBase;
    /// <summary>The prefab root's own scale, applied (times the placement scale) when spawning.</summary>
    public Vector3 RootScale = Vector3.one;

    /// <summary>Height slices in <see cref="Outline"/>.</summary>
    public const int OutlineSlices = 16;
    /// <summary>
    /// How wide the object is at each height: per slice, from its bottom to its top, how far it reaches sideways from
    /// (<see cref="OutlineX"/>, <see cref="OutlineZ"/>); below 0 = nothing there. A tree's lower slices are its trunk and
    /// the upper ones its crown, which is what lets a bush stand under a tree but not in it. World units at placement
    /// scale 1 (the root's own scale included). Null without any measurements.
    /// </summary>
    public float[] Outline;
    /// <summary>The outline's axis: the middle of the object's base (root local space).</summary>
    public float OutlineX, OutlineZ;
    /// <summary>Lowest and highest point of the outline relative to the pivot (world units at placement scale 1).</summary>
    public float OutlineBottom, OutlineTop;

    /// <summary>A shape with no measurements: the pivot is treated as a point on the ground.</summary>
    public static PrefabShape Unknown()
    {
        return new PrefabShape();
    }

    /// <summary>
    /// The footprint box for a footprint source, falling back when that kind of box is missing (Automatic: the
    /// base, then the colliders, then the renderers). False when there is no box at all.
    /// </summary>
    public bool TryGetBox(FootprintSource source, out Vector3 min, out Vector3 max)
    {
        switch (source)
        {
            case FootprintSource.Automatic:
                if (HasBase)
                {
                    min = BaseMin;
                    max = BaseMax;
                    return true;
                }
                if (HasColliders)
                {
                    min = ColliderMin;
                    max = ColliderMax;
                    return true;
                }
                break;
            case FootprintSource.Colliders:
                if (HasColliders)
                {
                    min = ColliderMin;
                    max = ColliderMax;
                    return true;
                }
                break;
        }
        return TryGetSizeBox(out min, out max);
    }

    /// <summary>The box around the whole object: its renderers, or its colliders when it has no renderers.</summary>
    public bool TryGetSizeBox(out Vector3 min, out Vector3 max)
    {
        if (HasRenderers)
        {
            min = RendererMin;
            max = RendererMax;
            return true;
        }
        if (HasColliders)
        {
            min = ColliderMin;
            max = ColliderMax;
            return true;
        }
        min = max = Vector3.zero;
        return false;
    }

    /// <summary>
    /// Works out <see cref="Outline"/> from the measured boxes alone, for objects whose meshes can't be read: as wide as
    /// the whole object, but only as wide as its colliders (a tree's trunk) in the part under the crown when those are
    /// clearly narrower.
    /// </summary>
    public void OutlineFromBoxes()
    {
        Outline = null;
        if (!TryGetSizeBox(out Vector3 min, out Vector3 max))
            return;
        TryGetBox(FootprintSource.Automatic, out Vector3 baseMin, out Vector3 baseMax);
        BeginOutline((baseMin.x + baseMax.x) * 0.5f, (baseMin.z + baseMax.z) * 0.5f, min.y, max.y);
        float whole = BoxReach(min, max);
        float lower = HasColliders && HasRenderers ? Mathf.Min(whole, BoxReach(ColliderMin, ColliderMax)) : whole;
        // Without the meshes there is no telling where a crown starts: a third of the way up is typical.
        float crownFrom = lower < whole * 0.6f ? OutlineBottom + (OutlineTop - OutlineBottom) * 0.35f : OutlineBottom;
        for (int i = 0; i < OutlineSlices; i++)
        {
            float middle = OutlineBottom + (i + 0.5f) * (OutlineTop - OutlineBottom) / OutlineSlices;
            Outline[i] = middle < crownFrom ? lower : whole;
        }
    }

    /// <summary>Starts an empty outline around an axis (root local x, z) between two heights (root local y).</summary>
    public void BeginOutline(float x, float z, float bottomY, float topY)
    {
        OutlineX = x;
        OutlineZ = z;
        float scaleY = RootScale.y;
        OutlineBottom = Mathf.Min(bottomY * scaleY, topY * scaleY);
        OutlineTop = Mathf.Max(OutlineBottom + 0.01f, Mathf.Max(bottomY * scaleY, topY * scaleY));
        Outline = new float[OutlineSlices];
        for (int i = 0; i < OutlineSlices; i++)
            Outline[i] = -1f;
    }

    /// <summary>Widens the outline by a straight edge of the object's surface between two points (root local space).</summary>
    public void AddOutlineEdge(Vector3 a, Vector3 b)
    {
        float ax = (a.x - OutlineX) * RootScale.x, az = (a.z - OutlineZ) * RootScale.z, ay = a.y * RootScale.y;
        float bx = (b.x - OutlineX) * RootScale.x, bz = (b.z - OutlineZ) * RootScale.z, by = b.y * RootScale.y;
        if (ay > by)
        {
            float t = ax; ax = bx; bx = t;
            t = ay; ay = by; by = t;
            t = az; az = bz; bz = t;
        }
        float slice = (OutlineTop - OutlineBottom) / OutlineSlices;
        int first = Mathf.Clamp(Mathf.FloorToInt((ay - OutlineBottom) / slice), 0, OutlineSlices - 1);
        int last = Mathf.Clamp(Mathf.FloorToInt((by - OutlineBottom) / slice), 0, OutlineSlices - 1);
        float height = by - ay;
        for (int i = first; i <= last; i++)
        {
            // The part of the edge inside this slice; the farthest point of a straight line from an axis is one of its ends.
            float from = i == first || height < 1e-6f ? 0f : Mathf.Clamp01((OutlineBottom + i * slice - ay) / height);
            float to = i == last || height < 1e-6f ? 1f : Mathf.Clamp01((OutlineBottom + (i + 1) * slice - ay) / height);
            float x0 = Mathf.Lerp(ax, bx, from), z0 = Mathf.Lerp(az, bz, from), x1 = Mathf.Lerp(ax, bx, to), z1 = Mathf.Lerp(az, bz, to);
            float reach = Mathf.Sqrt(Mathf.Max(x0 * x0 + z0 * z0, x1 * x1 + z1 * z1));
            if (reach > Outline[i])
                Outline[i] = reach;
        }
    }

    /// <summary>How far a box reaches from the outline's axis: to the middle of its farther side (a crown fills a circle in its box, not the corners).</summary>
    private float BoxReach(Vector3 min, Vector3 max)
    {
        float x = Mathf.Max(Mathf.Abs(min.x - OutlineX), Mathf.Abs(max.x - OutlineX)) * Mathf.Abs(RootScale.x);
        float z = Mathf.Max(Mathf.Abs(min.z - OutlineZ), Mathf.Abs(max.z - OutlineZ)) * Mathf.Abs(RootScale.z);
        return Mathf.Max(x, z);
    }
}
