#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>What a place in a dungeon needs of the prefab that goes there.</summary>
    [Flags]
    internal enum PieceNeeds
    {
        None = 0,
        /// <summary>Its pivot at its foot.</summary>
        Foot = 1,
        /// <summary>Its pivot at the height of its top.</summary>
        Top = 2,
        /// <summary>Its pivot in the middle between left and right.</summary>
        Centred = 4,
        /// <summary>Its pivot in the middle between front and back.</summary>
        CentredDeep = 8,
        /// <summary>Its front at its pivot, the rest behind that.</summary>
        Front = 16,
        /// <summary>Its back at its pivot, the rest in front of that.</summary>
        Back = 32,
        /// <summary>Its wide side along X (it closes a doorway).</summary>
        Across = 64,
        Collider = 128,
        /// <summary>Its meshes can be read (Read/Write in the import settings): it is copied into the walls' mesh.</summary>
        Readable = 256,
        /// <summary>As wide as a module of the tile kit.</summary>
        Module = 512,
        /// <summary>It may hang higher than its pivot, but not reach below it (with <see cref="Foot"/>).</summary>
        Raised = 1024,
        /// <summary>Icicles or ivy on it may hang below its pivot (with <see cref="Foot"/>).</summary>
        Trailing = 2048,

        Middle = Foot | Centred | CentredDeep,
        Doorway = Middle | Across,
        OnWall = Foot | Centred | Back,
    }

    /// <summary>What puts a prefab right that does not fit.</summary>
    internal enum PieceCure
    {
        None,
        /// <summary>A copy with its pivot (and a collider) where they must be: <see cref="PieceFit.Copy"/>.</summary>
        Copy,
        /// <summary>Read/Write in the import settings: <see cref="PieceFit.MakeReadable"/>.</summary>
        Readable,
    }

    /// <summary>
    /// Whether a prefab fits the place a dungeon gives it - its pivot, which way it faces, its collider - and what puts it right.
    /// Models from an asset store or from Blender rarely have their pivot where a tile or a door needs it.
    /// </summary>
    internal static class PieceFit
    {
        internal sealed class Facts
        {
            /// <summary>The box round it in metres, seen from its pivot, the way the dungeon places it (without its root's own turn).</summary>
            public PropBox Box;
            public bool Empty, Solid;
            /// <summary>How its root is turned (degrees).</summary>
            public Vector3 Turned;
            /// <summary>Its meshes that cannot be read.</summary>
            public readonly List<Mesh> Locked = new List<Mesh>();
            public int Dirty;
            public double Until;

            public float Height => Box.Max.y - Box.Min.y;
            public bool IsTurned => Turned != Vector3.zero;
        }

        private static readonly Dictionary<GameObject, Facts> known = new Dictionary<GameObject, Facts>();

        /// <summary>What there is to know about a prefab (looked at again when it was changed, and every few seconds).</summary>
        public static Facts Of(GameObject prefab)
        {
            double now = EditorApplication.timeSinceStartup;
            int dirty = EditorUtility.GetDirtyCount(prefab);
            // (Only while the layout is made: what is drawn must not change between two events of one pass.)
            if (known.TryGetValue(prefab, out Facts f) && (f.Dirty == dirty && now < f.Until || Event.current != null && Event.current.type != EventType.Layout))
                return f;
            f = Look(prefab);
            f.Dirty = dirty;
            f.Until = now + 3.0;
            return known[prefab] = f;
        }

        private static Facts Look(GameObject prefab)
        {
            Quaternion turn = prefab.transform.localRotation;
            var f = new Facts
            {
                Box = PropBox.Measure(prefab, null, DungeonPrimitive.None, PropPlacement.Doorway, 0f),
                Turned = Quaternion.Angle(turn, Quaternion.identity) > 0.5f ? turn.eulerAngles : Vector3.zero,
                Solid = prefab.GetComponentsInChildren<Collider>(true).Any(c => !c.isTrigger),
                Empty = true,
            };
            foreach (MeshFilter m in prefab.GetComponentsInChildren<MeshFilter>(true))
                if (m.sharedMesh != null)
                {
                    f.Empty = false;
                    if (!m.sharedMesh.isReadable && !f.Locked.Contains(m.sharedMesh))
                        f.Locked.Add(m.sharedMesh);
                }
            foreach (SkinnedMeshRenderer s in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                f.Empty &= s.sharedMesh == null;
            return f;
        }

        /// <summary>The first thing about a prefab that does not suit its place; null when it fits.</summary>
        public static string ProblemOf(GameObject prefab, PieceNeeds needs, out PieceCure cure)
        {
            cure = PieceCure.None;
            Facts f = Of(prefab);
            if (f.Empty)
                return "There is nothing to see in it: no mesh.";
            string why = f.IsTurned && (needs & (PieceNeeds.Foot | PieceNeeds.Top)) != 0 ? $"Its root is turned by {Angles(f.Turned)}. The dungeon turns it back." : OffCentre(f, needs);
            if (why == null && (needs & PieceNeeds.Collider) != 0 && !f.Solid)
                why = "It has no collider: players would fall or walk through it.";
            if (why != null)
            {
                cure = PieceCure.Copy;
                return why;
            }
            if ((needs & PieceNeeds.Readable) != 0 && f.Locked.Count > 0)
            {
                cure = PieceCure.Readable;
                return "It is left out: Read/Write is off in its model's import settings.";
            }
            return null;
        }

        /// <summary>What the button that puts it right does.</summary>
        public static string Explain(PieceCure cure) => cure == PieceCure.Copy
            ? "Makes a copy that fits - the model in an empty object with its pivot (and a collider, where one is needed) in the right place - and uses that. The prefab itself stays as it is."
            : "Switches Read/Write on in the model's import settings.";

        private static string OffCentre(Facts f, PieceNeeds needs)
        {
            PropBox b = f.Box;
            bool Needs(PieceNeeds n) => (needs & n) == n;
            float x = (b.Min.x + b.Max.x) * 0.5f, z = (b.Min.z + b.Max.z) * 0.5f;
            // (A little is how models are made: a sill below the door, a stone that sticks out of the wall.)
            float high = Mathf.Max(0.08f, f.Height * 0.05f), wide = Mathf.Max(0.08f, b.Width * 0.08f), deep = Mathf.Max(0.12f, b.Depth * 0.1f);
            if (Needs(PieceNeeds.Across) && b.Depth > b.Width * 1.3f)
                return "Its wide side must be along X (it runs along Z).";
            if (Needs(PieceNeeds.Foot) && (b.Min.y < -high && !(Needs(PieceNeeds.Trailing) && b.Max.y > 0f) || b.Min.y > high && !Needs(PieceNeeds.Raised)))
                return b.Min.y < 0f ? $"Its pivot must be at its foot (it is {Metres(-b.Min.y)} above it)." : $"Its pivot must be at its foot (it is {Metres(b.Min.y)} below it).";
            if (Needs(PieceNeeds.Top) && Mathf.Abs(b.Max.y) > 0.05f)
                return b.Max.y > 0f ? $"Its top must be at its pivot (it is {Metres(b.Max.y)} above it)." : $"Its top must be at its pivot (it is {Metres(-b.Max.y)} below it).";
            if ((Needs(PieceNeeds.Centred) && Mathf.Abs(x) > wide) || (Needs(PieceNeeds.CentredDeep) && Mathf.Abs(z) > deep))
                return $"Its pivot must be in its middle (it is {Metres(Mathf.Max(Needs(PieceNeeds.Centred) ? Mathf.Abs(x) : 0f, Needs(PieceNeeds.CentredDeep) ? Mathf.Abs(z) : 0f))} beside it).";
            if (Needs(PieceNeeds.Front) && Mathf.Abs(b.Max.z) > 0.16f)
                return b.Max.z > 0f ? $"Its front must be at its pivot (it reaches {Metres(b.Max.z)} into the room)." : $"Its front must be at its pivot (it is {Metres(-b.Max.z)} behind it).";
            // (Masks, brackets and frames are let into the wall a little; about half of them has to stand out of it.)
            if (Needs(PieceNeeds.Back) && (b.Min.z > 0.12f || b.Min.z < -Mathf.Clamp(b.Depth * 0.55f, 0.12f, 0.3f)))
                return b.Min.z < 0f ? $"Its back must be at its pivot (it reaches {Metres(-b.Min.z)} into the wall)." : $"Its back must be at its pivot (it is {Metres(b.Min.z)} in front of it).";
            return null;
        }

        private static string Metres(float m) => m < 0.995f ? $"{m * 100f:0} cm" : $"{m:0.0} m";

        private static string Angles(Vector3 e)
        {
            float Short(float a) => Mathf.Round(a > 180f ? a - 360f : a);
            return $"({Short(e.x)}, {Short(e.y)}, {Short(e.z)})";
        }

        /// <summary>
        /// A prefab that fits: the model in an empty object whose pivot is where <paramref name="needs"/> says. It stands as one
        /// sees it in the Project window, turned if it must reach across a doorway. Saved in <paramref name="folder"/>.
        /// </summary>
        public static GameObject Copy(GameObject prefab, PieceNeeds needs, string folder, string called = "Fitted")
        {
            bool Needs(PieceNeeds n) => (needs & n) == n;
            var root = new GameObject(prefab.name) { layer = prefab.layer };
            try
            {
                Transform inside = ((GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform)).transform;
                inside.localPosition = Vector3.zero;
                inside.localRotation = prefab.transform.localRotation;
                inside.localScale = prefab.transform.localScale;
                PropBox b = Measure(root);
                if (Needs(PieceNeeds.Across) && b.Depth > b.Width * 1.3f)
                {
                    inside.localRotation = Quaternion.Euler(0f, 90f, 0f) * inside.localRotation;
                    b = Measure(root);
                }
                Vector3 to = Vector3.zero;
                if (Needs(PieceNeeds.Foot) && (b.Min.y < 0f || !Needs(PieceNeeds.Raised)))
                    to.y = -b.Min.y;
                if (Needs(PieceNeeds.Top))
                    to.y = -b.Max.y;
                if (Needs(PieceNeeds.Centred))
                    to.x = -(b.Min.x + b.Max.x) * 0.5f;
                if (Needs(PieceNeeds.CentredDeep))
                    to.z = -(b.Min.z + b.Max.z) * 0.5f;
                if (Needs(PieceNeeds.Front))
                    to.z = -b.Max.z;
                if (Needs(PieceNeeds.Back))
                    to.z = -b.Min.z;
                inside.localPosition = to;
                if (Needs(PieceNeeds.Collider) && !root.GetComponentsInChildren<Collider>(true).Any(c => !c.isTrigger))
                {
                    var box = root.AddComponent<BoxCollider>();
                    box.center = (b.Min + b.Max) * 0.5f + to;
                    box.size = Vector3.Max(b.Max - b.Min, new Vector3(0.05f, 0.05f, 0.05f));
                }
                if (prefab.TryGetComponent(out DungeonFit fit))
                    EditorUtility.CopySerialized(fit, root.AddComponent<DungeonFit>());
                string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{SMAssetsEditor.CleanFileName(prefab.name)} ({called}).prefab");
                return PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static PropBox Measure(GameObject go) => PropBox.Measure(go, null, DungeonPrimitive.None, PropPlacement.Doorway, 0f);

        /// <summary>Switches Read/Write on for the meshes of a prefab.</summary>
        public static void MakeReadable(GameObject prefab)
        {
            foreach (Mesh m in Of(prefab).Locked)
            {
                if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(m)) is ModelImporter model)
                {
                    model.isReadable = true;
                    model.SaveAndReimport();
                    continue;
                }
                var asset = new SerializedObject(m);
                SerializedProperty readable = asset.FindProperty("m_IsReadable");
                if (readable == null)
                    continue;
                readable.boolValue = true;
                asset.ApplyModifiedPropertiesWithoutUndo();
            }
            known.Remove(prefab);
        }

        /// <summary>Puts right what <see cref="ProblemOf"/> found; returns the prefab to use from now on.</summary>
        public static GameObject Fix(GameObject prefab, PieceNeeds needs, PieceCure cure, Object beside)
        {
            if (cure == PieceCure.Readable)
            {
                MakeReadable(prefab);
                return prefab;
            }
            string of = AssetDatabase.GetAssetPath(beside);
            string folder = string.IsNullOrEmpty(of) ? SMAssetsEditor.Folder(SMAssets.Dungeons) : of.Substring(0, of.LastIndexOf('/'));
            return Copy(prefab, needs, folder);
        }

        // ------------------------------------------------------------------ props

        /// <summary>
        /// What is wrong with the way a prefab stands in a room as a prop: deep in the floor or above it because its pivot is not
        /// at its foot, or on its side because its root is turned. Null = nothing.
        /// </summary>
        /// <param name="height">How far above the floor its pivot must be to put that right (NaN: only a copy that fits does).</param>
        public static string ProblemOf(PropEntry e, GameObject prefab, out float height)
        {
            height = float.NaN;
            Facts f = Of(prefab);
            if (f.Empty)
                return null;   // (a light or a cloud has no mesh)
            if (f.IsTurned)
                return $"Its root is turned by {Angles(f.Turned)}. The dungeon turns it back.";
            PropBox like = PropBox.Of(e.placeholder);
            if (like.Body == PropBody.Wall || like.Body == PropBody.Hanging)
                return null;
            float foot = f.Box.Min.y + e.heightOffset;
            string floor = e.placement == PropPlacement.OnFurniture ? "furniture" : "floor";
            // (Roots and rocks reach a little into the ground, and some built-in things do so on purpose.)
            if (foot < -Mathf.Max(0.08f, f.Height * 0.3f, 0.05f - like.Min.y))
            {
                height = Mathf.Ceil(-f.Box.Min.y * 100f) / 100f;
                return $"It is {Metres(-foot)} deep in the {floor}: its pivot is not at its foot.";
            }
            bool wall = e.placement == PropPlacement.WallAdjacent || e.placement == PropPlacement.CorridorWall || e.placement == PropPlacement.BackWall || e.placement == PropPlacement.Corner || e.placement == PropPlacement.Flanking;
            if (!wall && foot > Mathf.Max(0.1f, f.Height * 0.15f) && foot < 0.9f)
            {
                height = Mathf.Ceil(-f.Box.Min.y * 100f) / 100f;
                return $"It is {Metres(foot)} above the {floor}.";
            }
            return null;
        }

        /// <summary>The first thing that is wrong with the prefabs of a prop; null when there is none.</summary>
        public static string ProblemOf(PropEntry e)
        {
            string why = e.prefab != null ? ProblemOf(e, e.prefab, out _) : null;
            if (e.variants != null)
                for (int i = 0; i < e.variants.Count && why == null; i++)
                    if (e.variants[i] != null)
                        why = ProblemOf(e, e.variants[i], out _);
            return why;
        }

        /// <summary>Raises (or lowers) a prop with one prefab so that it stands on the floor, wherever its pivot is.</summary>
        public static void PutOnTheFloor(PropEntry e)
        {
            if (e.prefab != null && (e.variants == null || e.variants.Count == 0) && ProblemOf(e, e.prefab, out float height) != null && !float.IsNaN(height))
                e.heightOffset = height;
        }

        /// <summary>A copy of a prop's prefab that stands upright on the floor; what hangs on a wall keeps its pivot.</summary>
        public static GameObject CopyFor(PropEntry e, GameObject prefab, Object beside)
        {
            PropBody body = PropBox.Of(e.placeholder).Body;
            return Fix(prefab, body == PropBody.Wall || body == PropBody.Hanging ? PieceNeeds.None : PieceNeeds.Foot, PieceCure.Copy, beside);
        }
    }
}
#endif
