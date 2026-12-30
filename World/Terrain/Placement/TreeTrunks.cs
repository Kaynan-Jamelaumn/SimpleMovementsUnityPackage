using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// What a NavMesh is baked around in a chunk with painted trees: one mesh with the shapes of all their colliders, as simple
/// as possible. A NavMesh is baked around what is drawn by renderers, and painted trees have none. Main thread only.
/// </summary>
internal static class TreeTrunks
{
    private const int Sides = 8;

    /// <summary>
    /// The shapes of a chunk's painted trees, in the space of a chunk at <paramref name="origin"/>; null when there are none.
    /// The caller owns the mesh.
    /// </summary>
    /// <param name="removed">Is the object with a placement index gone?</param>
    public static Mesh Make(PlacementResult placements, Func<int, bool> removed, Vector3 origin)
    {
        PlacementPlan plan = placements?.Plan;
        if (plan == null || plan.TreeKinds.Length == 0)
            return null;
        var shapes = new Shape[plan.TreeKinds.Length];
        var points = new List<Vector3>();
        var triangles = new List<int>();
        for (int i = 0; i < placements.Objects.Count; i++)
        {
            ObjectPlacement placed = placements.Objects[i];
            int kind = plan.Types[placed.Type].TreeNumber;
            if (kind < 0 || removed != null && removed(i))
                continue;
            Shape shape = shapes[kind] ??= new Shape(plan.TreeKinds[kind]);
            if (shape.Triangles.Count == 0)
                continue;
            Matrix4x4 place = Matrix4x4.TRS(placed.Position - origin, placed.Rotation, placed.Scale);
            int first = points.Count;
            foreach (Vector3 point in shape.Points)
                points.Add(place.MultiplyPoint3x4(point));
            foreach (int corner in shape.Triangles)
                triangles.Add(first + corner);
        }
        if (triangles.Count == 0)
            return null;
        var mesh = new Mesh { name = "Tree Trunks", indexFormat = points.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(points);
        mesh.SetTriangles(triangles, 0);
        return mesh;
    }

    /// <summary>The colliders of one kind of tree as a few triangles, in the space of the tree.</summary>
    private sealed class Shape
    {
        public readonly List<Vector3> Points = new List<Vector3>();
        public readonly List<int> Triangles = new List<int>();

        public Shape(TreeKind kind)
        {
            if (kind == null)
                return;
            foreach (TreeShape shape in kind.UsedShapes())
            {
                if (shape.trigger)
                    continue;
                int first = Points.Count;
                switch (shape.form)
                {
                    case TreeShape.Form.Box:
                        Column(shape.centre, Vector3.up, shape.size.y * 0.5f, new Vector3(shape.size.x * 0.5f, 0f, 0f), new Vector3(0f, 0f, shape.size.z * 0.5f), 4);
                        break;
                    case TreeShape.Form.Sphere:
                        Column(shape.centre, Vector3.up, shape.radius, Vector3.right * shape.radius, Vector3.forward * shape.radius, Sides);
                        break;
                    case TreeShape.Form.Capsule:
                        Vector3 along = shape.direction == 0 ? Vector3.right : shape.direction == 1 ? Vector3.up : Vector3.forward;
                        Vector3 aside = shape.direction == 1 ? Vector3.right : Vector3.up;
                        Column(shape.centre, along, Mathf.Max(shape.radius, shape.height * 0.5f), aside * shape.radius, Vector3.Cross(aside, along) * shape.radius, Sides);
                        break;
                    default:
                        Exactly(shape);
                        break;
                }
                Matrix4x4 on = Matrix4x4.TRS(shape.position, shape.rotation, shape.scale);
                for (int i = first; i < Points.Count; i++)
                    Points[i] = on.MultiplyPoint3x4(Points[i]);
            }
        }

        /// <summary>
        /// A column around a middle: so far along its axis both ways, and so far to two sides (four corners: a box). Its ends
        /// are pointed, too steep for anybody to walk on.
        /// </summary>
        private void Column(Vector3 middle, Vector3 axis, float half, Vector3 aside, Vector3 ahead, int sides)
        {
            int first = Points.Count;
            // The corners lie outside of a round column, so that its flat sides touch it.
            float out_ = sides == 4 ? Mathf.Sqrt(2f) : 1f / Mathf.Cos(Mathf.PI / sides);
            for (int i = 0; i < sides; i++)
            {
                float turn = (i + 0.5f) * 2f * Mathf.PI / sides;
                Vector3 corner = middle + (aside * Mathf.Cos(turn) + ahead * Mathf.Sin(turn)) * out_;
                Points.Add(corner - axis * half);
                Points.Add(corner + axis * half);
            }
            float point = half + 2.2f * Mathf.Max(aside.magnitude, ahead.magnitude);
            Points.Add(middle - axis * point);
            Points.Add(middle + axis * point);
            int below = first + sides * 2, above = below + 1;
            // Seen from outside the corners of a triangle go round clockwise.
            bool turned = Vector3.Dot(Vector3.Cross(ahead, aside), axis) < 0f;
            for (int i = 0; i < sides; i++)
            {
                int a = first + i * 2, b = first + (i + 1) % sides * 2;
                Add(a, a + 1, b, turned);
                Add(b, a + 1, b + 1, turned);
                Add(a + 1, above, b + 1, turned);
                Add(b, below, a, turned);
            }
        }

        private void Add(int a, int b, int c, bool turned)
        {
            Triangles.Add(a);
            Triangles.Add(turned ? c : b);
            Triangles.Add(turned ? b : c);
        }

        /// <summary>A mesh collider: its own triangles, or the box around them when they cannot be read.</summary>
        private void Exactly(TreeShape shape)
        {
            int first = Points.Count;
            if (shape.mesh != null && !shape.mesh.isReadable)
            {
                Bounds box = shape.mesh.bounds;
                Column(box.center, Vector3.up, box.extents.y, new Vector3(box.extents.x, 0f, 0f), new Vector3(0f, 0f, box.extents.z), 4);
                return;
            }
            Vector3[] points = shape.mesh != null ? shape.mesh.vertices : shape.points;
            int[] triangles = shape.mesh != null ? shape.mesh.triangles : shape.triangles;
            if (points == null || triangles == null)
                return;
            Points.AddRange(points);
            foreach (int corner in triangles)
                Triangles.Add(first + corner);
        }
    }
}
