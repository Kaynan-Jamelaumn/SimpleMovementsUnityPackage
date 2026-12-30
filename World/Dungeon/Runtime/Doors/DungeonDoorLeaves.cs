using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The hinged leaves of a door: the parts chosen for it, else its children whose name begins with "Leaf", reaching across the
    /// doorway (along the door's X). Each turns round its own pivot when that is at one of its edges, else round the edge that is
    /// farther from the middle (see <see cref="DungeonHinge"/>). A door without leaves turns as a whole round its left edge.
    /// Turns them together, to either side.
    /// </summary>
    public sealed class DungeonDoorLeaves
    {
        private struct Leaf
        {
            public DungeonHinge Hinge;
            /// <summary>The way it reaches from its hinge, in its own space.</summary>
            public Vector3 Along;
        }

        private readonly List<Leaf> leaves = new List<Leaf>();
        private readonly Transform frame, whole;
        private readonly float halfWidth;
        private readonly Vector3 wholePosition, hinge;
        private readonly Quaternion wholeRotation;

        /// <summary>The leaves' own colliders (all solid colliders of a door that turns as a whole).</summary>
        public readonly List<Collider> Colliders = new List<Collider>();

        /// <param name="chosen">The parts that swing (null or empty = those whose name begins with "Leaf").</param>
        public DungeonDoorLeaves(Transform door, IReadOnlyList<Transform> chosen = null)
        {
            frame = door;
            float scale = Mathf.Abs(door.lossyScale.x);
            List<Transform> parts = Find(door, chosen);
            foreach (Transform t in parts)
            {
                DungeonHinge at = DungeonHinge.Leaf(t, door, parts.Count == 1, out float reach);
                leaves.Add(new Leaf { Hinge = at, Along = Quaternion.Inverse(t.rotation) * (door.rotation * new Vector3(reach, 0f, 0f)) });
                halfWidth = Mathf.Max(halfWidth, Mathf.Abs(door.InverseTransformPoint(at.Position).x) * scale);
                foreach (Collider c in t.GetComponentsInChildren<Collider>(true))
                    if (!c.isTrigger)
                        Colliders.Add(c);
            }
            if (leaves.Count > 0)
                return;
            whole = door;
            wholePosition = door.localPosition;
            wholeRotation = door.localRotation;
            DungeonModelParts.TryMeasure(door, door, out Bounds b);
            halfWidth = b.extents.x * scale;
            hinge = wholePosition + wholeRotation * Vector3.Scale(new Vector3(b.min.x, 0f, 0f), door.localScale);
            foreach (Collider c in door.GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger)
                    Colliders.Add(c);
        }

        /// <summary>The parts of a door that swing: the <paramref name="chosen"/> ones, else those whose name begins with "Leaf" (none = it turns as a whole).</summary>
        public static List<Transform> Find(Transform door, IReadOnlyList<Transform> chosen = null)
        {
            var parts = new List<Transform>();
            for (int i = 0; chosen != null && i < chosen.Count; i++)
                if (chosen[i] != null && chosen[i] != door && chosen[i].IsChildOf(door) && !parts.Contains(chosen[i]))
                    parts.Add(chosen[i]);
            if (parts.Count > 0)
                return parts;
            foreach (Transform t in door.GetComponentsInChildren<Transform>(true))
                if (t != door && t.name.StartsWith("Leaf", StringComparison.OrdinalIgnoreCase) && !InsideAnother(t, door))
                    parts.Add(t);
            return parts;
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
                leaf.Hinge.Turn(angle);
        }

        /// <summary>The point of leaf <paramref name="i"/> that is <paramref name="reach"/> metres from its hinge, where it is now (world).</summary>
        public Vector3 Middle(int i, float reach)
        {
            if (whole != null)
                return whole.position;
            Leaf leaf = leaves[i];
            return leaf.Hinge.Part != null ? leaf.Hinge.Position + leaf.Hinge.Part.rotation * leaf.Along * reach : Vector3.zero;
        }

        public int Count => whole != null ? 1 : leaves.Count;

        /// <summary>How far somebody at <paramref name="who"/> stands from the middle of the doorway, or of the nearest part of a wide one (meters, on the ground).</summary>
        public float DistanceTo(Vector3 who)
        {
            Vector3 middle = frame.position;
            Quaternion facing = frame.rotation;
            if (whole != null)
            {
                // (It has moved out of the doorway.)
                Transform parent = whole.parent;
                middle = parent != null ? parent.TransformPoint(wholePosition) : wholePosition;
                facing = parent != null ? parent.rotation * wholeRotation : wholeRotation;
            }
            Vector3 d = Quaternion.Inverse(facing) * (who - middle);
            float beside = Mathf.Max(0f, Mathf.Abs(d.x) - Mathf.Max(0f, halfWidth - 0.6f));
            return Mathf.Sqrt(beside * beside + d.z * d.z);
        }

        private static bool InsideAnother(Transform t, Transform door)
        {
            for (Transform p = t.parent; p != null && p != door; p = p.parent)
                if (p.name.StartsWith("Leaf", StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }
}
