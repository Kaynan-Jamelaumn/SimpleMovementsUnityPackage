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
    /// with "Stretch" (chain, rope, shaft; its pivot at its upper end) is lengthened to join them, and so is a model that is
    /// one mesh, between Stretch From and Stretch To.</item>
    /// <item><b>Scale</b>: the whole model is scaled in height (a root from floor to ceiling).</item>
    /// <item><b>Fill</b>: a door or a gate, scaled in width and height to fill the opening of its doorway, whatever size
    /// the dungeon's cells and doorways have.</item>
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
            Fill,
        }

        [Tooltip("Stretch: the band below gets longer (columns, doors). Hang: hangs from the ceiling, children named \"Stretch...\" are lengthened. Scale: scaled in height. Fill: doors and gates, scaled to the width and height of the opening they stand in.")]
        public FitMode mode = FitMode.Stretch;
        [Tooltip("The height the model is made for (meters): of the doorway or wall it fills, or of the ceiling it hangs from.")]
        [Min(0.01f)] public float height = 3f;
        [Tooltip("Fill: the width the model is made for (meters): of the opening it fills.")]
        [Min(0.01f)] public float width = 1.5f;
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
        [Tooltip("Hang: it never hangs further down from the ceiling than this (meters): roots and icicles stay up there in a tall cavern. 0 = as far as it takes.")]
        [Min(0f)] public float longest;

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
        private Vector3 ownScale = Vector3.one;

        /// <summary>Fits it to <paramref name="target"/> meters (its doorway's or its room's height).</summary>
        public void Fit(float target)
        {
            if (target <= 0.1f)
                return;
            Remember();
            switch (mode)
            {
                case FitMode.Hang: Hang(target); break;
                case FitMode.Scale:
                case FitMode.Fill: transform.localScale = new Vector3(transform.localScale.x, ownScale.y * target / Mathf.Max(0.01f, height), transform.localScale.z); break;
                default: Stretch(target); break;
            }
        }

        /// <summary>Scales it to fill an opening <paramref name="across"/> by <paramref name="high"/> meters (mode Fill).</summary>
        public void Fill(float across, float high)
        {
            Remember();
            transform.localScale = new Vector3(ownScale.x * across / Mathf.Max(0.01f, width), ownScale.y * high / Mathf.Max(0.01f, height), ownScale.z);
        }

        private void Remember()
        {
            if (parts != null)
                return;
            ownScale = transform.localScale;
            parts = new List<(Transform, Vector3, Vector3, float)>();
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != transform)
                    parts.Add((t, t.localPosition, t.localScale, transform.InverseTransformPoint(t.position).y));
            filters = new List<(MeshFilter, Mesh)>();
            boxes = new List<(BoxCollider, Vector3, Vector3)>();
            meshColliders = new List<(MeshCollider, Mesh)>();
            if (mode == FitMode.Scale || mode == FitMode.Fill)
                return;
            // (What hangs consists of parts that keep their shape: only a mesh on the model itself is lengthened.)
            bool all = mode == FitMode.Stretch;
            foreach (MeshFilter f in all ? GetComponentsInChildren<MeshFilter>(true) : GetComponents<MeshFilter>())
                if (f.sharedMesh != null)
                    filters.Add((f, f.sharedMesh));
            foreach (BoxCollider b in all ? GetComponentsInChildren<BoxCollider>(true) : GetComponents<BoxCollider>())
                boxes.Add((b, b.center, b.size));
            foreach (MeshCollider c in all ? GetComponentsInChildren<MeshCollider>(true) : GetComponents<MeshCollider>())
                if (c.sharedMesh != null)
                    meshColliders.Add((c, c.sharedMesh));
        }

        // Where the hanging part of a model that hangs has moved to (0 for one that stands).
        private float lowered;

        private float MapTo(float y, float target)
        {
            if (mode != FitMode.Hang)
                return Map(y, height, stretchFrom, stretchTo, target);
            float up = target - height;
            if (y >= stretchTo - 0.005f)
                return y + up;
            return y <= stretchFrom ? y + lowered : y + Mathf.Lerp(lowered, up, (y - stretchFrom) / Mathf.Max(0.01f, stretchTo - stretchFrom));
        }

        /// <summary>How far an object whose pivot was made at height <paramref name="at"/> has moved (a model that hangs keeps its own pivot on the floor).</summary>
        private float Moved(float at, float target) => mode == FitMode.Hang ? 0f : MapTo(at, target) - at;

        private void Stretch(float target)
        {
            bool same = Mathf.Abs(target - height) < 0.005f;
            // Parts first (a handle on a door leaf, a lamp on a frame): each keeps its shape and moves to its new height.
            foreach ((Transform t, Vector3 position, _, float y) in parts)
                if (t != null)
                    t.localPosition = position + Vector3.up * (same ? 0f : MapTo(y, target) - y - ParentShift(t, target));
            Lengthen(target, same);
        }

        /// <summary>Meshes and colliders: what is in the band gets longer or shorter.</summary>
        private void Lengthen(float target, bool same)
        {
            foreach ((MeshFilter f, Mesh mesh) in filters)
                if (f != null)
                    f.sharedMesh = same ? mesh : Fitted(mesh, OriginalY(f.transform), target);
            foreach ((BoxCollider b, Vector3 center, Vector3 size) in boxes)
            {
                if (b == null)
                    continue;
                float at = OriginalY(b.transform), shift = same ? 0f : Moved(at, target);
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
        private static readonly Dictionary<(Mesh mesh, int at, int from, int to, int height, int target, int lowered), Mesh> fitted =
            new Dictionary<(Mesh, int, int, int, int, int, int), Mesh>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => fitted.Clear();

        /// <summary>A copy of a mesh (its object's pivot <paramref name="at"/> meters above the root's) stretched to <paramref name="target"/>.</summary>
        private Mesh Fitted(Mesh mesh, float at, float target)
        {
            if (!mesh.isReadable)
                return mesh;
            int Cm(float v) => Mathf.RoundToInt(v * 100f);
            var key = (mesh, Cm(at), Cm(stretchFrom), Cm(stretchTo), Cm(height), Cm(target), Cm(lowered));
            if (fitted.TryGetValue(key, out Mesh done) && done != null)
                return done;
            Mesh copy = Instantiate(mesh);
            copy.name = mesh.name + " (fitted)";
            copy.hideFlags = HideFlags.DontSave;
            Vector3[] vertices = copy.vertices;
            float pivot = at + Moved(at, target);
            for (int i = 0; i < vertices.Length; i++)
                vertices[i].y = MapTo(at + vertices[i].y, target) - pivot;
            copy.vertices = vertices;
            copy.RecalculateBounds();
            fitted[key] = copy;
            return copy;
        }

        private void Hang(float ceiling)
        {
            // (A cave's ceiling is never twice the same: ten centimetres more or less, or every root would get a mesh of its own.)
            if (filters.Count > 0)
                ceiling = Mathf.Ceil(ceiling * 10f - 0.01f) / 10f;
            float body = bodyHeight;
            if (bodyShare > 0f)
                body = Mathf.Min(ceiling - (height - stretchTo) - 0.1f, Mathf.Clamp(ceiling * bodyShare, bodyLowest, Mathf.Max(bodyLowest, bodyHighest)));
            if (longest > 0f)
                body = Mathf.Max(body, ceiling - longest);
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
            lowered = down;
            Lengthen(ceiling, Mathf.Abs(up) < 0.005f && Mathf.Abs(down) < 0.005f);
        }
    }
}
