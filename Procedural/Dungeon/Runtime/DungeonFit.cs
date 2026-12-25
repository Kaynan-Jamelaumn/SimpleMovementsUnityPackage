using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Lets a model fit places of different height: a door frame made for 3 m doors in a dungeon with 4 m doors, a pilaster
    /// in a low corridor and in a tall hall, a chandelier under any ceiling. Without it a piece keeps its size (doors,
    /// lamps) or is simply scaled (the theme's wall pieces). The builder calls <see cref="Fit"/>.
    /// <list type="bullet">
    /// <item><b>Stretch</b>: the part of the model between Stretch From and Stretch To gets longer or shorter; what is below
    /// stays, what is above moves up or down (the foot and the head of a column keep their shape). Box and mesh colliders
    /// follow.</item>
    /// <item><b>Hang</b>: the model hangs from the ceiling. What is made above Stretch To (hook, pivot) moves with the
    /// ceiling; what is below Stretch To (the lamp, the blade) goes to its own height (Body...); every child whose name begins
    /// with "Stretch" (chain, rope, shaft; its pivot at its upper end) is lengthened to join them.</item>
    /// <item><b>Scale</b>: the whole model is scaled in height (a root from floor to ceiling).</item>
    /// </list>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonFit : MonoBehaviour
    {
        public enum FitMode
        {
            Stretch,
            Hang,
            Scale,
        }

        [Tooltip("Stretch: the band below gets longer (columns, doors). Hang: hangs from the ceiling, children named \"Stretch...\" are lengthened. Scale: scaled in height.")]
        public FitMode mode = FitMode.Stretch;
        [Tooltip("The height the model is made for (meters): of the doorway or wall it fills, or of the ceiling it hangs from.")]
        [Min(0.01f)] public float height = 3f;
        [Tooltip("Lower end of the band that is stretched (meters above the pivot).")]
        [Min(0f)] public float stretchFrom = 1f;
        [Tooltip("Upper end of the band that is stretched (meters above the pivot). Hang: what is made above this moves with the ceiling.")]
        [Min(0f)] public float stretchTo = 2f;
        [Tooltip("Hang: the height the hanging part is made for (meters above the floor).")]
        [Min(0f)] public float bodyHeight = 1f;
        [Tooltip("Hang: the hanging part's height as a share of the room's height, kept between Body Lowest and Body Highest. 0 = always at Body Height.")]
        [Range(0f, 1f)] public float bodyShare;
        [Tooltip("Hang: the hanging part is never lower than this (meters above the floor).")]
        [Min(0f)] public float bodyLowest = 2.9f;
        [Tooltip("Hang: the hanging part is never higher than this (meters above the floor).")]
        [Min(0f)] public float bodyHighest = 5f;

        /// <summary>
        /// Where height <paramref name="y"/> of something made for <paramref name="height"/> goes when it has to fill
        /// <paramref name="target"/>. A band too short to give way means the whole is scaled.
        /// </summary>
        public static float Map(float y, float height, float from, float to, float target)
        {
            float extra = target - height, band = to - from;
            if (band < 0.01f || band + extra < band * 0.1f)
                return y * target / Mathf.Max(0.01f, height);
            if (y <= from)
                return y;
            return y >= to ? y + extra : from + (y - from) * (band + extra) / band;
        }

        // The model as it was made (a pooled copy is fitted again to another place).
        private List<(MeshFilter filter, Mesh mesh)> filters;
        private List<(BoxCollider box, Vector3 center, Vector3 size)> boxes;
        private List<(MeshCollider collider, Mesh mesh)> meshColliders;
        private List<(Transform t, Vector3 position, Vector3 scale, float y)> parts;
        private float ownScale = 1f;

        /// <summary>Fits it to <paramref name="target"/> meters (its doorway's or its room's height).</summary>
        public void Fit(float target)
        {
            if (target <= 0.1f)
                return;
            Remember();
            switch (mode)
            {
                case FitMode.Hang: Hang(target); break;
                case FitMode.Scale: transform.localScale = new Vector3(transform.localScale.x, ownScale * target / Mathf.Max(0.01f, height), transform.localScale.z); break;
                default: Stretch(target); break;
            }
        }

        private void Remember()
        {
            if (parts != null)
                return;
            ownScale = transform.localScale.y;
            parts = new List<(Transform, Vector3, Vector3, float)>();
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != transform)
                    parts.Add((t, t.localPosition, t.localScale, transform.InverseTransformPoint(t.position).y));
            filters = new List<(MeshFilter, Mesh)>();
            boxes = new List<(BoxCollider, Vector3, Vector3)>();
            meshColliders = new List<(MeshCollider, Mesh)>();
            if (mode != FitMode.Stretch)
                return;
            foreach (MeshFilter f in GetComponentsInChildren<MeshFilter>(true))
                if (f.sharedMesh != null)
                    filters.Add((f, f.sharedMesh));
            foreach (BoxCollider b in GetComponentsInChildren<BoxCollider>(true))
                boxes.Add((b, b.center, b.size));
            foreach (MeshCollider c in GetComponentsInChildren<MeshCollider>(true))
                if (c.sharedMesh != null)
                    meshColliders.Add((c, c.sharedMesh));
        }

        private float MapTo(float y, float target) => Map(y, height, stretchFrom, stretchTo, target);

        private void Stretch(float target)
        {
            bool same = Mathf.Abs(target - height) < 0.005f;
            // Parts first (a handle on a door leaf, a lamp on a frame): each keeps its shape and moves to its new height.
            foreach ((Transform t, Vector3 position, _, float y) in parts)
                if (t != null)
                    t.localPosition = position + Vector3.up * (same ? 0f : MapTo(y, target) - y - ParentShift(t, target));
            foreach ((MeshFilter f, Mesh mesh) in filters)
                if (f != null)
                    f.sharedMesh = same ? mesh : Fitted(mesh, OriginalY(f.transform), target);
            foreach ((BoxCollider b, Vector3 center, Vector3 size) in boxes)
            {
                if (b == null)
                    continue;
                float at = OriginalY(b.transform), shift = same ? 0f : MapTo(at, target) - at;
                float low = MapTo(at + center.y - size.y * 0.5f, target) - at - shift, high = MapTo(at + center.y + size.y * 0.5f, target) - at - shift;
                b.center = same ? center : new Vector3(center.x, (low + high) * 0.5f, center.z);
                b.size = same ? size : new Vector3(size.x, high - low, size.z);
            }
            foreach ((MeshCollider c, Mesh mesh) in meshColliders)
                if (c != null)
                    c.sharedMesh = same ? mesh : Fitted(mesh, OriginalY(c.transform), target);
        }

        private float OriginalY(Transform t)
        {
            foreach ((Transform part, _, _, float y) in parts)
                if (part == t)
                    return y;
            return 0f;
        }

        private float ParentShift(Transform t, float target)
        {
            if (t.parent == null || t.parent == transform)
                return 0f;
            float y = OriginalY(t.parent);
            return MapTo(y, target) - y;
        }

        // Stretched meshes, shared by everything of the same kind and height (a dungeon has one door height).
        private static readonly Dictionary<(Mesh mesh, int at, int from, int to, int height, int target), Mesh> fitted =
            new Dictionary<(Mesh, int, int, int, int, int), Mesh>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => fitted.Clear();

        /// <summary>A copy of a mesh (its object's pivot <paramref name="at"/> meters above the root's) stretched to <paramref name="target"/>.</summary>
        private Mesh Fitted(Mesh mesh, float at, float target)
        {
            if (!mesh.isReadable)
                return mesh;
            int Cm(float v) => Mathf.RoundToInt(v * 100f);
            var key = (mesh, Cm(at), Cm(stretchFrom), Cm(stretchTo), Cm(height), Cm(target));
            if (fitted.TryGetValue(key, out Mesh done) && done != null)
                return done;
            Mesh copy = Instantiate(mesh);
            copy.name = mesh.name + " (fitted)";
            copy.hideFlags = HideFlags.DontSave;
            Vector3[] vertices = copy.vertices;
            float shift = MapTo(at, target);
            for (int i = 0; i < vertices.Length; i++)
                vertices[i].y = MapTo(at + vertices[i].y, target) - shift;
            copy.vertices = vertices;
            copy.RecalculateBounds();
            fitted[key] = copy;
            return copy;
        }

        private void Hang(float ceiling)
        {
            float body = bodyHeight;
            if (bodyShare > 0f)
                body = Mathf.Min(ceiling - (height - stretchTo) - 0.1f, Mathf.Clamp(ceiling * bodyShare, bodyLowest, Mathf.Max(bodyLowest, bodyHighest)));
            float up = ceiling - height, down = Mathf.Min(body - bodyHeight, up + (stretchTo - stretchFrom) * 0.9f);
            float length = Mathf.Max(0.01f, stretchTo - stretchFrom);
            float Shift(float y) => y >= stretchTo - 0.005f ? up : down;
            foreach ((Transform t, Vector3 position, Vector3 scale, float y) in parts)
            {
                if (t == null)
                    continue;
                float parent = t.parent == null || t.parent == transform ? 0f : Shift(OriginalY(t.parent));
                t.localPosition = position + Vector3.up * (Shift(y) - parent);
                if (t.name.StartsWith("Stretch", System.StringComparison.OrdinalIgnoreCase))
                    t.localScale = new Vector3(scale.x, scale.y * (length + up - down) / length, scale.z);
            }
        }
    }
}
