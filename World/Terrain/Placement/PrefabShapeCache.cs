using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Measures placeable prefabs (see <see cref="PrefabShape"/>) once each, on the main thread - reading
/// renderers, meshes and colliders is only allowed there. Works on prefab assets that were never
/// instantiated: it uses each part's mesh or collider box and its transform relative to the root, not
/// Renderer.bounds (which is empty for prefab assets).
/// </summary>
public static class PrefabShapeCache
{
    /// <summary>The base is the part of the meshes within this share of the object's height from its bottom.</summary>
    private const float BaseSlice = 0.1f;

    /// <summary>A mesh with more triangles than this is measured from every second, third... one: plenty for an outline.</summary>
    private const int TrianglesRead = 40000;

    /// <summary>One visible mesh of a prefab and where it sits in the root's space.</summary>
    private struct Part
    {
        public Mesh Mesh;
        public Matrix4x4 ToRoot;
    }

    private static readonly Dictionary<GameObject, PrefabShape> Shapes = new Dictionary<GameObject, PrefabShape>();
    private static readonly Dictionary<TreeKind, PrefabShape> TreeShapes = new Dictionary<TreeKind, PrefabShape>();
    private static readonly List<Vector3> Vertices = new List<Vector3>();
    private static readonly List<int> Indices = new List<int>();

    public static void Clear()
    {
        Shapes.Clear();
        TreeShapes.Clear();
    }

    /// <summary>The measured shape of a prefab (main thread only). <see cref="PrefabShape.Unknown"/> for null.</summary>
    public static PrefabShape Get(GameObject prefab)
    {
        if (prefab == null)
            return PrefabShape.Unknown();

        if (Shapes.TryGetValue(prefab, out PrefabShape cached))
            return cached;

        PrefabShape shape = Measure(prefab);
        Shapes[prefab] = shape;
        return shape;
    }

    /// <summary>The shape of a painted kind of tree, in the space of its foot (main thread only). It keeps its own mesh data, so it can always be read.</summary>
    public static PrefabShape Get(TreeKind kind)
    {
        if (kind == null)
            return PrefabShape.Unknown();
        if (!TreeShapes.TryGetValue(kind, out PrefabShape shape))
            TreeShapes[kind] = shape = Measure(kind);
        return shape;
    }

    private static PrefabShape Measure(TreeKind kind)
    {
        Bounds bounds = kind.Bounds;
        var shape = new PrefabShape { HasRenderers = kind.LevelCount > 0, RendererMin = bounds.min, RendererMax = bounds.max };
        foreach (TreeShape collider in kind.UsedShapes())
            if (!collider.trigger)
                Encapsulate(ref shape.HasColliders, ref shape.ColliderMin, ref shape.ColliderMax,
                    Matrix4x4.TRS(collider.position, collider.rotation, collider.scale), LocalBounds(collider));
        if (shape.HasRenderers)
        {
            kind.ReadShape(Vertices, Indices);
            float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
            foreach (Vector3 vertex in Vertices)
            {
                bottom = Mathf.Min(bottom, vertex.y);
                top = Mathf.Max(top, vertex.y);
            }
            if (bottom < top)
            {
                float sliceTop = bottom + Mathf.Max(0.001f, (top - bottom) * BaseSlice);
                bool has = false;
                Vector3 min = Vector3.zero, max = Vector3.zero;
                foreach (Vector3 vertex in Vertices)
                {
                    if (vertex.y > sliceTop)
                        continue;
                    min = has ? Vector3.Min(min, vertex) : vertex;
                    max = has ? Vector3.Max(max, vertex) : vertex;
                    has = true;
                }
                shape.HasBase = true;
                shape.BaseMin = new Vector3(min.x, bottom, min.z);
                shape.BaseMax = new Vector3(max.x, sliceTop, max.z);
                shape.BeginOutline((min.x + max.x) * 0.5f, (min.z + max.z) * 0.5f, bottom, top);
                AddOutlineTriangles(Indices, 3, shape);
            }
            Vertices.Clear();
            Indices.Clear();
        }
        if (shape.Outline == null)
            shape.OutlineFromBoxes();
        return shape;
    }

    private static Bounds LocalBounds(TreeShape collider)
    {
        switch (collider.form)
        {
            case TreeShape.Form.Box: return new Bounds(collider.centre, collider.size);
            case TreeShape.Form.Sphere: return new Bounds(collider.centre, Vector3.one * (collider.radius * 2f));
            case TreeShape.Form.Capsule:
                Vector3 size = Vector3.one * (collider.radius * 2f);
                size[Mathf.Clamp(collider.direction, 0, 2)] = Mathf.Max(collider.height, collider.radius * 2f);
                return new Bounds(collider.centre, size);
            default:
                if (collider.mesh != null)
                    return collider.mesh.bounds;
                var bounds = new Bounds();
                if (collider.points != null && collider.points.Length > 0)
                {
                    bounds = new Bounds(collider.points[0], Vector3.zero);
                    foreach (Vector3 point in collider.points)
                        bounds.Encapsulate(point);
                }
                return bounds;
        }
    }

    private static PrefabShape Measure(GameObject prefab)
    {
        var shape = new PrefabShape { RootScale = prefab.transform.localScale };
        Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;

        bool hasRenderer = false;
        Vector3 rMin = Vector3.zero, rMax = Vector3.zero;
        foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null || filter.GetComponent<MeshRenderer>() == null || !IsActive(filter.transform, prefab.transform))
                continue;
            Encapsulate(ref hasRenderer, ref rMin, ref rMax, toRoot * filter.transform.localToWorldMatrix, filter.sharedMesh.bounds);
        }
        foreach (SkinnedMeshRenderer skinned in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (skinned.sharedMesh == null || !IsActive(skinned.transform, prefab.transform))
                continue;
            Encapsulate(ref hasRenderer, ref rMin, ref rMax, toRoot * skinned.transform.localToWorldMatrix, skinned.sharedMesh.bounds);
        }
        shape.HasRenderers = hasRenderer;
        shape.RendererMin = rMin;
        shape.RendererMax = rMax;

        bool hasCollider = false;
        Vector3 cMin = Vector3.zero, cMax = Vector3.zero;
        foreach (Collider collider in prefab.GetComponentsInChildren<Collider>(true))
        {
            if (collider.isTrigger || !IsActive(collider.transform, prefab.transform))
                continue;
            Matrix4x4 matrix = toRoot * collider.transform.localToWorldMatrix;
            if (collider is BoxCollider)
            {
                var box = (BoxCollider)collider;
                Encapsulate(ref hasCollider, ref cMin, ref cMax, matrix, new Bounds(box.center, box.size));
            }
            else if (collider is SphereCollider)
            {
                var sphere = (SphereCollider)collider;
                Encapsulate(ref hasCollider, ref cMin, ref cMax, matrix, new Bounds(sphere.center, Vector3.one * (2f * sphere.radius)));
            }
            else if (collider is CapsuleCollider)
            {
                var capsule = (CapsuleCollider)collider;
                float diameter = 2f * capsule.radius, length = Mathf.Max(capsule.height, diameter);
                int axis = Mathf.Clamp(capsule.direction, 0, 2);
                var size = new Vector3(axis == 0 ? length : diameter, axis == 1 ? length : diameter, axis == 2 ? length : diameter);
                Encapsulate(ref hasCollider, ref cMin, ref cMax, matrix, new Bounds(capsule.center, size));
            }
            else if (collider is MeshCollider && ((MeshCollider)collider).sharedMesh != null)
            {
                Encapsulate(ref hasCollider, ref cMin, ref cMax, matrix, ((MeshCollider)collider).sharedMesh.bounds);
            }
        }
        shape.HasColliders = hasCollider;
        shape.ColliderMin = cMin;
        shape.ColliderMax = cMax;

        if (hasRenderer)
            MeasureMeshes(prefab, toRoot, shape);
        if (shape.Outline == null)
            shape.OutlineFromBoxes();
        return shape;
    }

    /// <summary>
    /// The box around the mesh vertices near the bottom of the object (root space), and how wide the object is at each
    /// height (<see cref="PrefabShape.Outline"/>). Skipped - leaving the other boxes to stand in for it - when a mesh
    /// can't be read (Read/Write disabled in its import settings).
    /// </summary>
    private static void MeasureMeshes(GameObject prefab, Matrix4x4 toRoot, PrefabShape shape)
    {
        List<Part> parts = FullDetailParts(prefab, toRoot);
        foreach (Part part in parts)
        {
            if (!part.Mesh.isReadable)
                return;
        }

        float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
        foreach (Part part in parts)
        {
            part.Mesh.GetVertices(Vertices);
            foreach (Vector3 vertex in Vertices)
            {
                float y = part.ToRoot.MultiplyPoint3x4(vertex).y;
                bottom = Mathf.Min(bottom, y);
                top = Mathf.Max(top, y);
            }
        }
        if (float.IsInfinity(bottom))
            return;

        float sliceTop = bottom + Mathf.Max(0.001f, (top - bottom) * BaseSlice);
        bool has = false;
        Vector3 min = Vector3.zero, max = Vector3.zero;
        foreach (Part part in parts)
        {
            part.Mesh.GetVertices(Vertices);
            foreach (Vector3 vertex in Vertices)
            {
                Vector3 p = part.ToRoot.MultiplyPoint3x4(vertex);
                if (p.y > sliceTop)
                    continue;
                if (!has)
                {
                    min = max = p;
                    has = true;
                }
                else
                {
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
        }
        if (!has)
        {
            Vertices.Clear();
            return;
        }
        shape.HasBase = true;
        shape.BaseMin = new Vector3(min.x, bottom, min.z);
        shape.BaseMax = new Vector3(max.x, sliceTop, max.z);

        shape.BeginOutline((min.x + max.x) * 0.5f, (min.z + max.z) * 0.5f, bottom, top);
        foreach (Part part in parts)
            AddOutline(part, shape);
        Vertices.Clear();
        Indices.Clear();
    }

    /// <summary>Widens the shape's outline by every triangle of a mesh.</summary>
    private static void AddOutline(Part part, PrefabShape shape)
    {
        Mesh mesh = part.Mesh;
        mesh.GetVertices(Vertices);
        for (int i = 0; i < Vertices.Count; i++)
            Vertices[i] = part.ToRoot.MultiplyPoint3x4(Vertices[i]);
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            MeshTopology topology = mesh.GetTopology(s);
            int corners = topology == MeshTopology.Triangles ? 3 : topology == MeshTopology.Quads ? 4 : 0;
            if (corners == 0)
                continue;   // lines and points take no room
            mesh.GetIndices(Indices, s);
            AddOutlineTriangles(Indices, corners, shape);
        }
    }

    /// <summary>Widens the shape's outline by triangles (or quads) between the points in <see cref="Vertices"/>.</summary>
    private static void AddOutlineTriangles(List<int> indices, int corners, PrefabShape shape)
    {
        int step = corners * Mathf.Max(1, indices.Count / corners / TrianglesRead);
        for (int i = 0; i + corners <= indices.Count; i += step)
            for (int k = 0; k < corners; k++)
                shape.AddOutlineEdge(Vertices[indices[i + k]], Vertices[indices[i + (k + 1) % corners]]);
    }

    /// <summary>
    /// The prefab's visible meshes at full detail: the lower levels of its LOD Groups are left out, because a crossed-quads
    /// tree picture is as wide at the ground as at the crown and would hide where the trunk is.
    /// </summary>
    private static List<Part> FullDetailParts(GameObject prefab, Matrix4x4 toRoot)
    {
        HashSet<Renderer> coarse = null;
        foreach (LODGroup group in prefab.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] levels = group.GetLODs();
            for (int level = 1; level < levels.Length; level++)
            {
                if (levels[level].renderers == null)
                    continue;
                foreach (Renderer renderer in levels[level].renderers)
                {
                    if (renderer == null || Array.IndexOf(levels[0].renderers ?? Array.Empty<Renderer>(), renderer) >= 0)
                        continue;
                    if (coarse == null)
                        coarse = new HashSet<Renderer>();
                    coarse.Add(renderer);
                }
            }
        }

        var parts = new List<Part>();
        foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
            if (filter.sharedMesh != null && renderer != null && (coarse == null || !coarse.Contains(renderer)) && IsActive(filter.transform, prefab.transform))
                parts.Add(new Part { Mesh = filter.sharedMesh, ToRoot = toRoot * filter.transform.localToWorldMatrix });
        }
        foreach (SkinnedMeshRenderer skinned in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (skinned.sharedMesh != null && (coarse == null || !coarse.Contains(skinned)) && IsActive(skinned.transform, prefab.transform))
                parts.Add(new Part { Mesh = skinned.sharedMesh, ToRoot = toRoot * skinned.transform.localToWorldMatrix });
        }
        return parts;
    }

    /// <summary>
    /// Whether a part of the prefab is switched on (it and every parent up to the root): switched-off parts don't
    /// show when the object is created, so they don't count toward its size. (Prefab assets aren't in a scene, so
    /// activeInHierarchy can't tell.)
    /// </summary>
    private static bool IsActive(Transform part, Transform root)
    {
        for (Transform t = part; t != null; t = t.parent)
        {
            if (!t.gameObject.activeSelf && t != root)
                return false;
            if (t == root)
                break;
        }
        return true;
    }

    /// <summary>Grows a box (root space) by the 8 corners of a local box transformed by <paramref name="matrix"/>.</summary>
    private static void Encapsulate(ref bool has, ref Vector3 min, ref Vector3 max, Matrix4x4 matrix, Bounds local)
    {
        Vector3 c = local.center, e = local.extents;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = new Vector3(
                c.x + ((i & 1) != 0 ? e.x : -e.x),
                c.y + ((i & 2) != 0 ? e.y : -e.y),
                c.z + ((i & 4) != 0 ? e.z : -e.z));
            Vector3 p = matrix.MultiplyPoint3x4(corner);
            if (!has)
            {
                min = max = p;
                has = true;
            }
            else
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }
    }
}
