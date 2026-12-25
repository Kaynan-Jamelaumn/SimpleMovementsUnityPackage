using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The hinged leaves of a door: its children whose name begins with "Leaf", each with its pivot at the hinge and
    /// reaching across the doorway (along the door's X). A door without such children turns as a whole round its left edge.
    /// Turns them together, to either side.
    /// </summary>
    public sealed class DungeonDoorLeaves
    {
        private struct Leaf
        {
            public Transform T;
            public Quaternion Closed;
            /// <summary>+1: it reaches along +x from its hinge, -1: along -x.</summary>
            public float Reach;
        }

        private readonly List<Leaf> leaves = new List<Leaf>();
        private readonly Transform whole;
        private readonly Vector3 wholePosition, hinge;
        private readonly Quaternion wholeRotation;

        /// <summary>The leaves' own colliders (all solid colliders of a door that turns as a whole).</summary>
        public readonly List<Collider> Colliders = new List<Collider>();

        public DungeonDoorLeaves(Transform door)
        {
            foreach (Transform t in door.GetComponentsInChildren<Transform>(true))
            {
                if (t == door || !t.name.StartsWith("Leaf", System.StringComparison.OrdinalIgnoreCase) || InsideAnother(t, door))
                    continue;
                leaves.Add(new Leaf { T = t, Closed = t.localRotation, Reach = ReachOf(t, door) });
                foreach (Collider c in t.GetComponentsInChildren<Collider>(true))
                    if (!c.isTrigger)
                        Colliders.Add(c);
            }
            if (leaves.Count > 0)
                return;
            whole = door;
            wholePosition = door.localPosition;
            wholeRotation = door.localRotation;
            Bounds b = LocalBounds(door, door);
            hinge = wholePosition + wholeRotation * Vector3.Scale(new Vector3(b.min.x, 0f, 0f), door.localScale);
            foreach (Collider c in door.GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger)
                    Colliders.Add(c);
        }

        /// <summary>Has it leaves of its own (rather than turning as a whole)?</summary>
        public bool HasLeaves => leaves.Count > 0;

        /// <summary>Turns the leaves <paramref name="angle"/> degrees open: positive towards the door's +z side, negative towards -z.</summary>
        public void Set(float angle)
        {
            if (whole != null)
            {
                Quaternion turn = wholeRotation * Quaternion.Euler(0f, -angle, 0f) * Quaternion.Inverse(wholeRotation);
                whole.localPosition = hinge + turn * (wholePosition - hinge);
                whole.localRotation = turn * wholeRotation;
                return;
            }
            foreach (Leaf leaf in leaves)
                if (leaf.T != null)
                    leaf.T.localRotation = leaf.Closed * Quaternion.Euler(0f, -angle * leaf.Reach, 0f);
        }

        /// <summary>Where the middle of leaf <paramref name="i"/>'s far half is now (world).</summary>
        public Vector3 Middle(int i, float reach)
        {
            if (whole != null)
                return whole.position;
            Leaf leaf = leaves[i];
            return leaf.T != null ? leaf.T.TransformPoint(new Vector3(leaf.Reach * reach, 0f, 0f)) : Vector3.zero;
        }

        public int Count => whole != null ? 1 : leaves.Count;

        private static bool InsideAnother(Transform t, Transform door)
        {
            for (Transform p = t.parent; p != null && p != door; p = p.parent)
                if (p.name.StartsWith("Leaf", System.StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static float ReachOf(Transform leaf, Transform door)
        {
            Bounds b = LocalBounds(leaf, leaf);
            if (Mathf.Abs(b.center.x) > 0.01f)
                return Mathf.Sign(b.center.x);
            float side = door.InverseTransformPoint(leaf.position).x;
            return side > 0f ? -1f : 1f;
        }

        /// <summary>The bounds of everything seen of <paramref name="part"/>, in the space of <paramref name="space"/>.</summary>
        private static Bounds LocalBounds(Transform part, Transform space)
        {
            var bounds = new Bounds();
            bool any = false;
            foreach (MeshFilter f in part.GetComponentsInChildren<MeshFilter>(true))
            {
                if (f.sharedMesh == null)
                    continue;
                Bounds m = f.sharedMesh.bounds;
                for (int k = 0; k < 8; k++)
                {
                    var corner = m.center + Vector3.Scale(m.extents, new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f));
                    Vector3 p = space.InverseTransformPoint(f.transform.TransformPoint(corner));
                    if (!any)
                        bounds = new Bounds(p, Vector3.zero);
                    else
                        bounds.Encapsulate(p);
                    any = true;
                }
            }
            return bounds;
        }
    }
}
