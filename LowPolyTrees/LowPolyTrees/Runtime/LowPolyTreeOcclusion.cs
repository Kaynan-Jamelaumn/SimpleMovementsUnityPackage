using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Ray queries against a tree's triangles, for the shading baked into its colours: how much of the open sky around a
/// face is blocked by the rest of the tree or the ground (ambient occlusion - faces deep in the canopy, under a branch
/// or at the foot of the trunk come out darker), and whether anything is straight above a face (snow only settles
/// where it can fall). A bounding volume hierarchy keeps it fast. Deterministic: the same triangles give the same
/// answers everywhere. Once built it is only read, so several threads can ask it at once.
/// </summary>
public sealed class TreeOcclusion
{
    private const int LeafSize = 4;
    private const int Rays = 14;
    private const float Nudge = 0.015f;
    private const float GroundWeight = 0.45f;

    private readonly Vector3[] origin;
    private readonly Vector3[] edge1;
    private readonly Vector3[] edge2;
    private readonly int[] order;
    private readonly Node[] nodes;

    // The traversal stack of each thread (the hierarchy is read only, so threads can share it).
    [ThreadStatic] private static int[] stack;

    // Cosine-weighted directions over a hemisphere around +z (x, y across, z along the normal).
    private static readonly Vector3[] Hemisphere = MakeHemisphere();

    private struct Node
    {
        public Vector3 Min, Max;
        public int Left, Right;   // children (inner node)
        public int Start, Count;  // triangles order[Start .. Start + Count) (leaf: Count > 0)
    }

    /// <summary>Builds the hierarchy over the triangles (vertex indices, three per triangle).</summary>
    public TreeOcclusion(IList<Vector3> vertices, IList<int> triangles)
    {
        int count = triangles.Count / 3;
        origin = new Vector3[count];
        edge1 = new Vector3[count];
        edge2 = new Vector3[count];
        order = new int[count];
        var centres = new Vector3[count];
        for (int t = 0; t < count; t++)
        {
            Vector3 a = vertices[triangles[t * 3]], b = vertices[triangles[t * 3 + 1]], c = vertices[triangles[t * 3 + 2]];
            origin[t] = a;
            edge1[t] = b - a;
            edge2[t] = c - a;
            centres[t] = (a + b + c) / 3f;
            order[t] = t;
        }
        var built = new List<Node>(Mathf.Max(1, count / 2));
        if (count > 0)
            Build(built, 0, count, centres, new float[count]);
        nodes = built.ToArray();
    }

    public int TriangleCount => origin.Length;

    /// <summary>The centre of a triangle.</summary>
    public Vector3 Centre(int triangle) => origin[triangle] + (edge1[triangle] + edge2[triangle]) / 3f;

    /// <summary>The outward normal of a triangle (Unity's clockwise winding).</summary>
    public Vector3 Normal(int triangle)
    {
        Vector3 n = Vector3.Cross(edge1[triangle], edge2[triangle]);
        float length = n.magnitude;
        return length > 1e-12f ? n / length : Vector3.up;
    }

    /// <summary>
    /// The share (0 = open, 1 = enclosed) of a triangle's sky that is blocked within <paramref name="reach"/> metres:
    /// rays spread over the half sphere the face looks into, stopped by any triangle or (a little less) by the ground.
    /// </summary>
    public float Occlusion(int triangle, float reach)
    {
        Vector3 normal = Normal(triangle);
        Vector3 start = Centre(triangle) + normal * Nudge;
        Vector3 tangent = TreeShapes.AnyPerpendicular(normal);
        Vector3 bitangent = Vector3.Cross(normal, tangent);
        // Turn the pattern a different amount on every face, so neighbours sample different directions.
        float spin = triangle * 2.39996323f;
        float cos = Mathf.Cos(spin), sin = Mathf.Sin(spin);
        float blocked = 0f;
        for (int i = 0; i < Rays; i++)
        {
            Vector3 h = Hemisphere[i];
            float x = h.x * cos - h.y * sin;
            float y = h.x * sin + h.y * cos;
            Vector3 direction = (tangent * x + bitangent * y + normal * h.z).normalized;
            if (Hits(start, direction, reach))
                blocked += 1f;
            else if (direction.y < -1e-4f && start.y >= 0f && -start.y / direction.y < reach)
                blocked += GroundWeight;
        }
        return blocked / Rays;
    }

    /// <summary>True when nothing of the tree is straight above the triangle (snow can fall on it).</summary>
    public bool SeesSky(int triangle)
    {
        Vector3 start = Centre(triangle) + Normal(triangle) * Nudge;
        return !Hits(start, Vector3.up, 1000f);
    }

    /// <summary>True when the ray from <paramref name="from"/> meets any triangle closer than <paramref name="maxDistance"/>.</summary>
    public bool Hits(Vector3 from, Vector3 direction, float maxDistance)
    {
        if (nodes.Length == 0)
            return false;
        int[] stack = TreeOcclusion.stack ?? (TreeOcclusion.stack = new int[128]);
        var inverse = new Vector3(
            Mathf.Abs(direction.x) > 1e-12f ? 1f / direction.x : 1e12f,
            Mathf.Abs(direction.y) > 1e-12f ? 1f / direction.y : 1e12f,
            Mathf.Abs(direction.z) > 1e-12f ? 1f / direction.z : 1e12f);
        int top = 0;
        stack[top++] = 0;
        while (top > 0)
        {
            ref Node node = ref nodes[stack[--top]];
            if (!Overlaps(ref node, from, inverse, maxDistance))
                continue;
            if (node.Count > 0)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                    if (HitsTriangle(order[i], from, direction, maxDistance))
                        return true;
            }
            else if (top + 2 <= stack.Length)
            {
                stack[top++] = node.Left;
                stack[top++] = node.Right;
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ hierarchy

    private int Build(List<Node> built, int start, int count, Vector3[] centres, float[] keys)
    {
        int index = built.Count;
        built.Add(default);
        Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
        Vector3 cmin = Vector3.positiveInfinity, cmax = Vector3.negativeInfinity;
        for (int i = start; i < start + count; i++)
        {
            int t = order[i];
            Vector3 a = origin[t], b = a + edge1[t], c = a + edge2[t];
            min = Vector3.Min(min, Vector3.Min(a, Vector3.Min(b, c)));
            max = Vector3.Max(max, Vector3.Max(a, Vector3.Max(b, c)));
            cmin = Vector3.Min(cmin, centres[t]);
            cmax = Vector3.Max(cmax, centres[t]);
        }
        var node = new Node { Min = min, Max = max };
        Vector3 extent = cmax - cmin;
        int axis = extent.x >= extent.y && extent.x >= extent.z ? 0 : extent.y >= extent.z ? 1 : 2;
        if (count <= LeafSize || extent[axis] < 1e-6f)
        {
            node.Start = start;
            node.Count = count;
            built[index] = node;
            return index;
        }
        for (int i = start; i < start + count; i++)
            keys[i] = centres[order[i]][axis];
        Array.Sort(keys, order, start, count);
        int half = count / 2;
        node.Left = Build(built, start, half, centres, keys);
        node.Right = Build(built, start + half, count - half, centres, keys);
        built[index] = node;
        return index;
    }

    private static bool Overlaps(ref Node node, Vector3 from, Vector3 inverse, float maxDistance)
    {
        float t1 = (node.Min.x - from.x) * inverse.x, t2 = (node.Max.x - from.x) * inverse.x;
        float near = Mathf.Min(t1, t2), far = Mathf.Max(t1, t2);
        t1 = (node.Min.y - from.y) * inverse.y;
        t2 = (node.Max.y - from.y) * inverse.y;
        near = Mathf.Max(near, Mathf.Min(t1, t2));
        far = Mathf.Min(far, Mathf.Max(t1, t2));
        t1 = (node.Min.z - from.z) * inverse.z;
        t2 = (node.Max.z - from.z) * inverse.z;
        near = Mathf.Max(near, Mathf.Min(t1, t2));
        far = Mathf.Min(far, Mathf.Max(t1, t2));
        return far >= Mathf.Max(near, 0f) && near <= maxDistance;
    }

    /// <summary>Möller-Trumbore, both sides of the triangle.</summary>
    private bool HitsTriangle(int t, Vector3 from, Vector3 direction, float maxDistance)
    {
        Vector3 e1 = edge1[t], e2 = edge2[t];
        Vector3 p = Vector3.Cross(direction, e2);
        float det = Vector3.Dot(e1, p);
        if (Mathf.Abs(det) < 1e-10f)
            return false;
        float inv = 1f / det;
        Vector3 s = from - origin[t];
        float u = Vector3.Dot(s, p) * inv;
        if (u < 0f || u > 1f)
            return false;
        Vector3 q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(direction, q) * inv;
        if (v < 0f || u + v > 1f)
            return false;
        float distance = Vector3.Dot(e2, q) * inv;
        return distance > 1e-4f && distance < maxDistance;
    }

    private static Vector3[] MakeHemisphere()
    {
        var directions = new Vector3[Rays];
        for (int i = 0; i < Rays; i++)
        {
            float u = (i + 0.5f) / Rays;
            float angle = i * 2.39996323f;
            float r = Mathf.Sqrt(u);
            directions[i] = new Vector3(r * Mathf.Cos(angle), r * Mathf.Sin(angle), Mathf.Sqrt(Mathf.Max(0f, 1f - u)));
        }
        return directions;
    }
}
