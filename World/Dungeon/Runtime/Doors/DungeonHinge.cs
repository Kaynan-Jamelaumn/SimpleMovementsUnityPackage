using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The moving parts of a model: found by what they are called ("Lid" is also found in "Chest_Lid_01"), measured, and turned
    /// round an edge of theirs, wherever their own pivot is.
    /// </summary>
    public static class DungeonModelParts
    {
        /// <summary>
        /// The part of a model that is called so: a child with just that name, else any part below it that has the word in its
        /// name. Null when there is none.
        /// </summary>
        public static Transform Find(Transform model, string word)
        {
            Transform exact = model.Find(word);
            if (exact != null)
                return exact;
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
                if (t != model && HasWord(t.name, word))
                    return t;
            return null;
        }

        /// <summary>Is <paramref name="word"/> one of the words of a name ("Lid" in "chest_lid" or "ChestLid01", not in "Slide")?</summary>
        public static bool HasWord(string name, string word)
        {
            for (int at = name.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = name.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
            {
                int end = at + word.Length;
                bool begins = at == 0 || !char.IsLetter(name[at - 1]) || (char.IsUpper(name[at]) && char.IsLower(name[at - 1]));
                bool ends = end == name.Length || !char.IsLetter(name[end]) || (char.IsUpper(name[end]) && char.IsLower(name[end - 1]));
                if (begins && ends)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The box round everything that is seen of <paramref name="part"/>, in the space of <paramref name="space"/> (null = the
        /// world). False when nothing is.
        /// </summary>
        public static bool TryMeasure(Transform part, Transform space, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
            {
                Bounds own;
                if (r is SkinnedMeshRenderer)
                    own = r.localBounds;
                else if (r is MeshRenderer && r.TryGetComponent(out MeshFilter f) && f.sharedMesh != null)
                    own = f.sharedMesh.bounds;
                else
                    continue;   // particles and trails have no shape of their own
                for (int k = 0; k < 8; k++)
                {
                    Vector3 corner = own.center + Vector3.Scale(own.extents, new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f));
                    Vector3 p = r.transform.TransformPoint(corner);
                    if (space != null)
                        p = space.InverseTransformPoint(p);
                    if (any)
                        bounds.Encapsulate(p);
                    else
                        bounds = new Bounds(p, Vector3.zero);
                    any = true;
                }
            }
            return any;
        }
    }

    /// <summary>
    /// A part of a model that turns round an edge of it, like the lid of a chest or the leaf of a door. Its own pivot is used when it
    /// lies at that edge; when it does not (many models have theirs in the middle, or at the foot of the whole model), the edge is
    /// measured from what is seen of it.
    /// </summary>
    public sealed class DungeonHinge
    {
        private readonly Transform part;
        private readonly Vector3 rest, hinge, axis;   // in the space of its parent
        private readonly Quaternion closed;

        /// <summary>The part that turns.</summary>
        public Transform Part => part;

        /// <summary>Where it turns, in the world.</summary>
        public Vector3 Position => part.parent != null ? part.parent.TransformPoint(hinge) : hinge;

        /// <summary>Was the edge measured, because the pivot is somewhere else?</summary>
        public bool Measured { get; }

        private DungeonHinge(Transform part, Transform model, Vector3 at, Vector3 axis, bool measured)
        {
            this.part = part;
            Transform parent = part.parent;
            Vector3 world = model.TransformPoint(at), along = model.TransformDirection(axis);
            hinge = parent != null ? parent.InverseTransformPoint(world) : world;
            this.axis = parent != null ? parent.InverseTransformDirection(along) : along;
            rest = part.localPosition;
            closed = part.localRotation;
            Measured = measured;
        }

        /// <summary>A lid of <paramref name="model"/> (which faces +z): it turns round its back edge, and opens with angles above 0.</summary>
        public static DungeonHinge Lid(Transform lid, Transform model)
        {
            Vector3 pivot = model.InverseTransformPoint(lid.position);
            bool elsewhere = DungeonModelParts.TryMeasure(lid, model, out Bounds b) && (Mathf.Abs(pivot.z - b.min.z) > b.size.z * 0.2f + 0.01f || pivot.y < b.min.y - b.size.y * 0.5f - 0.03f);
            return new DungeonHinge(lid, model, elsewhere ? new Vector3(b.center.x, b.min.y, b.min.z) : pivot, Vector3.left, elsewhere);
        }

        /// <summary>
        /// A leaf of <paramref name="door"/> (which spans along x): it turns round the edge that is farther from the middle of the
        /// doorway, a single leaf round its left one. Angles above 0 open it towards the door's +z side.
        /// <paramref name="reach"/>: +1 when it reaches along +x from there, -1 along -x.
        /// </summary>
        public static DungeonHinge Leaf(Transform leaf, Transform door, bool single, out float reach)
        {
            Vector3 pivot = door.InverseTransformPoint(leaf.position);
            if (!DungeonModelParts.TryMeasure(leaf, door, out Bounds b))
            {
                reach = pivot.x > 0f ? -1f : 1f;
                return new DungeonHinge(leaf, door, pivot, Vector3.down * reach, false);
            }
            float slack = b.size.x * 0.2f + 0.01f;
            bool left = Mathf.Abs(pivot.x - b.min.x) <= slack, right = Mathf.Abs(pivot.x - b.max.x) <= slack;
            bool elsewhere = !left && !right;
            if (elsewhere)
                left = single || b.center.x <= 0f;
            reach = left ? 1f : -1f;
            Vector3 at = elsewhere ? new Vector3(left ? b.min.x : b.max.x, b.min.y, b.center.z) : pivot;
            return new DungeonHinge(leaf, door, at, Vector3.down * reach, elsewhere);
        }

        /// <summary>Turns it <paramref name="angle"/> degrees open, counted from how it was at first.</summary>
        public void Turn(float angle)
        {
            if (part == null)
                return;
            Quaternion turn = Quaternion.AngleAxis(angle, axis);
            part.localPosition = hinge + turn * (rest - hinge);
            part.localRotation = turn * closed;
        }
    }
}
