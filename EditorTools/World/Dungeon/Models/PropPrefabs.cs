#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// Makes prefabs of the built-in models: to put them into rooms and scenes of one's own, to change them (other materials, other
    /// parts, what they do), or to give them to a theme or a table. They are kept below <see cref="Folder"/>, one folder for each look,
    /// their meshes beside them. A prefab that is there already is used as it is - somebody may have changed it - unless it is asked
    /// for anew.
    /// </summary>
    public static class PropPrefabs
    {
        /// <summary>(Not in a Resources folder: only what a dungeon or a scene uses gets into the game.)</summary>
        public const string Folder = "Assets/Dungeon Models";

        /// <summary>The prefab of a built-in prop, made if there is none yet (null = there is no such model).</summary>
        public static GameObject Of(DungeonPrimitive kind, int version, PropLook look)
        {
            BuiltInModel model = BuiltInModel.Of(kind);
            return model != null ? Of(model, version, look) : null;
        }

        /// <summary>The prefabs of all versions of a built-in prop, made where there are none yet.</summary>
        public static GameObject[] AllOf(DungeonPrimitive kind, PropLook look)
        {
            BuiltInModel model = BuiltInModel.Of(kind);
            return model != null ? AllOf(model, look) : new GameObject[0];
        }

        /// <summary>Where the prefabs in these colours are kept.</summary>
        internal static string FolderOf(PropLook look) => $"{Folder}/{Clean(look.Name)}";

        /// <summary>Where the prefab of a model is kept.</summary>
        internal static string PathOf(BuiltInModel model, int version, PropLook look)
        {
            // (Every kind of dungeon has a cornice: those of another kind get a folder of their own.)
            string group = model.Wall != null && model.Wall.Type != look.Type ? $"{model.Group} ({DungeonWords.Of(model.Wall.Type)})" : model.Group;
            return $"{FolderOf(look)}/{Clean(group)}/{Clean(model.NameOf(Wrap(model, version)))}.prefab";
        }

        /// <summary>The prefab of a model if there is one.</summary>
        internal static GameObject Existing(BuiltInModel model, int version, PropLook look) => AssetDatabase.LoadAssetAtPath<GameObject>(PathOf(model, version, look));

        /// <summary>The prefab of a model, made if there is none yet (or <paramref name="again"/>, in place of the one there is).</summary>
        internal static GameObject Of(BuiltInModel model, int version, PropLook look, bool again = false)
        {
            GameObject there = again ? null : Existing(model, version, look);
            if (there != null)
                return there;
            var maker = new DungeonPrimitives(look.Theme, look.Type);
            try
            {
                return Make(maker, model, version, look);
            }
            finally
            {
                maker.Dispose();
            }
        }

        /// <summary>The prefabs of all versions of a model, made where there are none yet.</summary>
        internal static GameObject[] AllOf(BuiltInModel model, PropLook look)
        {
            var prefabs = new GameObject[model.Versions];
            for (int v = 0; v < prefabs.Length; v++)
                prefabs[v] = Of(model, v, look);
            return prefabs;
        }

        /// <summary>
        /// Makes the prefabs of many models that are not there yet, with a progress bar that can be stopped. Returns how many were made;
        /// <paramref name="stopped"/>: it was stopped before all of them were.
        /// </summary>
        internal static int Library(IReadOnlyList<BuiltInModel> models, bool allVersions, PropLook look, out bool stopped)
        {
            stopped = false;
            List<(BuiltInModel model, int version)> missing = Missing(models, allVersions, look);
            var maker = new DungeonPrimitives(look.Theme, look.Type);
            int made = 0;
            try
            {
                foreach ((BuiltInModel model, int version) in missing)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("Making prefabs", $"{model.Group}: {model.NameOf(version)}  ({made + 1} of {missing.Count})", made / (float)missing.Count))
                    {
                        stopped = true;
                        break;
                    }
                    try
                    {
                        Make(maker, model, version, look);
                        made++;
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);   // (one that fails does not keep the others from being made)
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                maker.Dispose();
            }
            return made;
        }

        /// <summary>Which prefabs of these models are not there yet.</summary>
        internal static List<(BuiltInModel model, int version)> Missing(IReadOnlyList<BuiltInModel> models, bool allVersions, PropLook look)
        {
            var missing = new List<(BuiltInModel, int)>();
            foreach (BuiltInModel m in models)
                for (int v = 0; v < (allVersions ? m.Versions : 1); v++)
                    if (Existing(m, v, look) == null)
                        missing.Add((m, v));
            return missing;
        }

        private static int Wrap(BuiltInModel model, int version) => ((version % model.Versions) + model.Versions) % model.Versions;

        private static string Clean(string name) => SMAssetsEditor.CleanFileName(name).Replace('/', '_');

        // ------------------------------------------------------------------ making one

        private static GameObject Make(DungeonPrimitives maker, BuiltInModel model, int version, PropLook look)
        {
            version = Wrap(model, version);
            string path = PathOf(model, version, look);
            GameObject go = Build(maker, model, version, look);
            try
            {
                // (Real books are put on their shelves when the game runs: they are not part of the prefab.)
                foreach (Transform t in go.GetComponentsInChildren<Transform>(true).Where(t => t != null && t != go.transform && (t.gameObject.hideFlags & HideFlags.DontSaveInEditor) != 0).ToArray())
                    if (t != null)
                        Object.DestroyImmediate(t.gameObject);
                int slash = path.LastIndexOf('/');
                KeepMeshes(go, path.Substring(0, slash) + "/Meshes", model.NameOf(version));
                KeepMaterials(go);
                SMAssetsEditor.EnsureFolder(path.Substring(0, slash));
                return PrefabUtility.SaveAsPrefabAsset(go, path);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>A model as the builder would make it, with everything the builder would add to it.</summary>
        private static GameObject Build(DungeonPrimitives maker, BuiltInModel model, int version, PropLook look)
        {
            string name = Clean(model.NameOf(version));
            const float door = PropPictures.DoorWidth, wide = PropPictures.DoubleDoorWidth, barrier = PropPictures.BarrierWidth, high = PropPictures.DoorHeight;
            GameObject go;
            if (model.Wall != null)
                return OnTheWall(model.Wall.Of(version, look), name, look);
            switch (model.Door)
            {
                case BuiltInDoor.Door:
                    go = maker.Door(name, door, high, version);
                    go.AddComponent<DungeonDoor>();
                    Fills(go, door, high);
                    return go;
                case BuiltInDoor.DoubleDoor:
                    go = maker.Door(name, wide, high, version, true);
                    go.AddComponent<DungeonDoor>();
                    Fills(go, wide, high);
                    return go;
                case BuiltInDoor.Gate:
                    go = maker.Barrier(DungeonPrimitive.Gate, name, barrier, high, version);
                    go.AddComponent<DungeonGate>();
                    Fills(go, barrier, high);
                    return go;
                case BuiltInDoor.VaultDoor:
                    go = maker.Barrier(DungeonPrimitive.LockedDoor, name, barrier, high, version);
                    Swings(go.AddComponent<DungeonLockedDoor>());
                    Fills(go, barrier, high);
                    return go;
                case BuiltInDoor.ShortcutDoor:
                    go = maker.Barrier(DungeonPrimitive.None, name, barrier, high, version);
                    Swings(go.AddComponent<DungeonShortcutDoor>());
                    Fills(go, barrier, high);
                    return go;
                case BuiltInDoor.ShiftingWall:
                    go = maker.Barrier(DungeonPrimitive.Debris, name, barrier, high, version);
                    go.AddComponent<DungeonShiftingWall>();
                    Fills(go, barrier, high);
                    return go;
                case BuiltInDoor.ClimbingRoot:
                {
                    // (As tall as a climb shaft from one floor to the next.)
                    const float shaft = 12f;
                    go = maker.ClimbingRoot(shaft, 1.5f, version);
                    go.name = name;
                    Lengthens(go, shaft, 1f, shaft - 1f);
                    return go;
                }
                case BuiltInDoor.StandingLever:
                    go = maker.Create(DungeonPrimitive.Lever, name, Color.white, 0f, version, 0);
                    maker.AddPost(go, PropPictures.LeverHeight);
                    go.AddComponent<DungeonLever>();
                    return go;
            }
            float size = model.Model.Sized ? PropPictures.DefaultSize(model.Model) : 0f;
            if (model.Kind == DungeonPrimitive.MovingPlatform)
                size = 1.5f;
            go = maker.Create(model.Kind, name, Color.white, size, version, 0);
            switch (model.Kind)
            {
                case DungeonPrimitive.Lever: go.AddComponent<DungeonLever>(); break;
                case DungeonPrimitive.Nest:
                {
                    var nest = go.AddComponent<DungeonNest>();
                    nest.uses = 0;
                    nest.cooldown = 0.6f;
                    nest.holdToUse = 1.4f;
                    nest.useDistance = 2.2f;
                    break;
                }
                case DungeonPrimitive.Teleporter: go.AddComponent<DungeonTeleporter>().style = DungeonTeleporter.Style.Pad; break;
                case DungeonPrimitive.MagicPainting: go.AddComponent<DungeonTeleporter>().style = DungeonTeleporter.Style.Painting; break;
                case DungeonPrimitive.EntrancePortal: go.AddComponent<DungeonPortal>().action = DungeonPortal.PortalAction.ReturnToWorld; break;
                case DungeonPrimitive.ExitPortal: go.AddComponent<DungeonPortal>().action = DungeonPortal.PortalAction.CompleteDungeon; break;
                case DungeonPrimitive.Tripwire: go.AddComponent<DungeonTripwire>().halfLength = size * 0.5f; break;
                case DungeonPrimitive.MovingPlatform:
                {
                    go.AddComponent<DungeonMovingPlatform>().halfSize = new Vector2(size * 0.48f, size * 0.48f);
                    var body = go.AddComponent<Rigidbody>();
                    body.isKinematic = true;
                    body.interpolation = RigidbodyInterpolation.Interpolate;
                    break;
                }
            }
            if (model.FitsItsPlace)
                Fit(go, model.Model, version, look, size);
            return go;
        }

        /// <summary>
        /// A piece of architecture, made for its place in a theme: one module, closed at both ends, in the theme's own wall material
        /// where it has one.
        /// </summary>
        private static GameObject OnTheWall(WallPiece w, string name, PropLook look)
        {
            var model = new PropMesh();
            var up = new Vector3(0f, -WallModel.FootOf(w), 0f);
            model.Add(w.Design.Mesh, up);
            model.Add(w.End(WallSet.LeftEnd), up);
            model.Add(w.End(WallSet.RightEnd), up);
            var go = new GameObject(name);
            Mesh mesh = look.MeshOf(model, name, out Material[] materials);
            if (w.Part == WallPart.Pillar)
                Widen(mesh, w.Cell / WallModel.Module);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = materials;
            if (w.Part != WallPart.Feature && w.Height > 0f)
                Lengthens(go, w.Height, w.StretchFrom, w.StretchTo);
            if (w.Part != WallPart.Pillar && w.Part != WallPart.HalfColumn && w.Part != WallPart.Corner)
                return go;
            // (For whoever puts one into a scene by hand. On a dungeon's walls these pieces are only seen: its own walls and pillars are in the way.)
            Bounds foot = default;
            bool any = false;
            foreach (Vector3 p in model.Points)
                if (p.y > 0.4f && p.y < 2.2f)
                {
                    if (any)
                        foot.Encapsulate(p);
                    else
                        foot = new Bounds(p, Vector3.zero);
                    any = true;
                }
            if (!any)
                foot = model.Bounds;
            float wide = mesh.bounds.size.x / Mathf.Max(0.01f, model.Bounds.size.x);
            var box = go.AddComponent<BoxCollider>();
            box.center = new Vector3(foot.center.x * wide, model.Bounds.center.y, foot.center.z * wide);
            box.size = new Vector3(foot.size.x * wide, model.Bounds.size.y, foot.size.z * wide);
            return go;
        }

        /// <summary>
        /// A pillar has the same size in every dungeon, but as a theme's prefab it is made as wide as the theme's modules and
        /// scaled down to the cells with everything else.
        /// </summary>
        private static void Widen(Mesh mesh, float by)
        {
            if (Mathf.Abs(by - 1f) < 0.005f)
                return;
            Vector3[] points = mesh.vertices, normals = mesh.normals;
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = new Vector3(points[i].x * by, points[i].y, points[i].z * by);
                normals[i] = new Vector3(normals[i].x / by, normals[i].y, normals[i].z / by).normalized;
            }
            mesh.vertices = points;
            mesh.normals = normals;
            mesh.RecalculateBounds();
        }

        // The built-in doors have a leaf on hinges; open, it stands along the passage's wall.
        private static void Swings(DungeonBarrier barrier)
        {
            barrier.opens = DungeonBarrier.OpenMode.Swing;
            barrier.openAngle = 92f;
        }

        // ------------------------------------------------------------------ as large as its place asks for

        private static void Fills(GameObject go, float width, float height)
        {
            var fit = go.AddComponent<DungeonFit>();
            fit.mode = DungeonFit.FitMode.Fill;
            fit.width = width;
            fit.height = height;
        }

        private static void Lengthens(GameObject go, float height, float from, float to)
        {
            var fit = go.AddComponent<DungeonFit>();
            fit.mode = DungeonFit.FitMode.Stretch;
            fit.height = height;
            fit.stretchFrom = from;
            fit.stretchTo = to;
        }

        /// <summary>What makes a prefab follow its place as the built-in model does, which is made anew for each: under low and high ceilings, across narrow and wide passages.</summary>
        private static void Fit(GameObject go, PropModels.Model model, int version, PropLook look, float size)
        {
            if (model.Spans)
            {
                Fills(go, size, Mathf.Max(0.1f, model.Box.Max.y));
                return;
            }
            if (model.Kind == DungeonPrimitive.BladeTrap || model.Kind == DungeonPrimitive.LogTrap)
            {
                Lengthens(go, size, 1.7f, size - 0.55f);   // its shaft
                return;
            }
            if (model.Box.Body != PropBody.Hanging)
            {
                Lengthens(go, size, 1f, size - 1f);   // the middle of a pillar
                return;
            }
            // It hangs. How far down it comes in a low room, in one like this and in a hall is seen from the model itself.
            PropDesign here = model.Design(look.Colors, version, size);
            float low = Lowest(here), inLow = Mathf.Min(low, Lowest(model.Design(look.Colors, version, 3f))), inHigh = Lowest(model.Design(look.Colors, version, 9f));
            var fit = go.AddComponent<DungeonFit>();
            fit.mode = DungeonFit.FitMode.Hang;
            fit.height = size;
            fit.bodyHeight = low;
            fit.bodyShare = Mathf.Clamp01(low / size);
            fit.bodyLowest = inLow;
            fit.bodyHighest = Mathf.Max(inLow, inHigh);
            fit.longest = Mathf.Max(0.1f, 9f - inHigh);
            (fit.stretchFrom, fit.stretchTo) = Chain(here, low, size);
            if (model.Kind == DungeonPrimitive.Chandelier)
            {   // It hangs at a share of the room's height (see DungeonPrimitives.ChandelierHeight), however long its chain gets.
                fit.bodyHeight = DungeonPrimitives.ChandelierHeight(size);
                fit.bodyShare = 0.55f;
                fit.bodyLowest = 2.9f;
                fit.bodyHighest = 5f;
                fit.longest = 0f;
            }
        }

        private static IEnumerable<Vector3> Points(PropDesign d)
        {
            foreach (Vector3 p in d.Mesh.Points)
                yield return p;
            foreach (PropPart part in d.Parts)
                foreach (Vector3 p in part.Mesh.Points)
                {
                    Vector3 at = p;
                    for (PropPart on = part; on != null; on = on.On)
                        at = on.Position + Quaternion.Euler(on.Euler) * at;
                    yield return at;
                }
        }

        private static float Lowest(PropDesign d)
        {
            float low = float.MaxValue;
            foreach (Vector3 p in Points(d))
                low = Mathf.Min(low, p.y);
            return low < float.MaxValue ? low : 0f;
        }

        /// <summary>
        /// The part of a hanging model that gets longer or shorter: the chain or rope above its body, found from the top down where it is
        /// no thicker than a chain. What has none (roots, icicles, vines) is stretched as a whole.
        /// </summary>
        private static (float from, float to) Chain(PropDesign d, float low, float ceiling)
        {
            const float step = 0.05f, thin = 0.09f;
            int n = Mathf.Max(1, Mathf.CeilToInt((ceiling - low) / step));
            var wide = new float[n];
            for (int i = 0; i < n; i++)
                wide[i] = -1f;
            foreach (Vector3 p in Points(d))
            {
                int i = Mathf.Clamp((int)((p.y - low) / step), 0, n - 1);
                wide[i] = Mathf.Max(wide[i], Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.z)));
            }
            // (Below the hook in the ceiling, which may be wider.)
            int top = n - 1;
            while (top > 0 && (n - 1 - top) * step < 0.2f && wide[top] > thin)
                top--;
            int foot = top;
            while (foot > 0 && wide[foot - 1] <= thin)
                foot--;
            // (A slice without points may be the middle of a bar: it belongs to the chain only between two thin ones.)
            while (foot < top && wide[foot] < 0f)
                foot++;
            float from = low + foot * step, to = low + (top + 1) * step;
            return to - from >= 0.25f ? (from + 0.01f, Mathf.Min(to, ceiling) - 0.01f) : (low, ceiling - 0.05f);
        }

        // ------------------------------------------------------------------ its meshes and materials

        /// <summary>Saves the meshes of an object that is about to become a prefab as one asset, and uses those.</summary>
        private static void KeepMeshes(GameObject go, string folder, string name)
        {
            var kept = new Dictionary<Mesh, Mesh>();
            string path = null;
            Mesh first = null;
            foreach (MeshFilter f in go.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = f.sharedMesh;
                if (mesh == null || EditorUtility.IsPersistent(mesh))
                    continue;
                if (!kept.TryGetValue(mesh, out Mesh copy))
                {
                    kept[mesh] = copy = Object.Instantiate(mesh);
                    copy.hideFlags = HideFlags.None;
                    copy.name = f.gameObject == go ? name : $"{name} ({f.name})";
                    if (first == null)
                    {
                        first = copy;
                        path = $"{SMAssetsEditor.EnsureFolder(folder)}/{Clean(name)}.asset";
                        AssetDatabase.CreateAsset(copy, path);
                    }
                    else
                        AssetDatabase.AddObjectToAsset(copy, first);
                }
                f.sharedMesh = copy;
            }
            if (kept.Count > 1)
                AssetDatabase.SaveAssetIfDirty(first);
        }

        /// <summary>In a project without the paint materials (another render pipeline) the made ones are saved too.</summary>
        private static void KeepMaterials(GameObject go)
        {
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] == null || EditorUtility.IsPersistent(materials[i]))
                        continue;
                    materials[i] = Kept(materials[i]);
                    changed = true;
                }
                if (changed)
                    r.sharedMaterials = materials;
            }
        }

        internal static Material Kept(Material made)
        {
            string path = $"{Folder}/Materials/{Clean(made.name)}.mat";
            var there = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (there != null)
                return there;
            SMAssetsEditor.EnsureFolder(Folder + "/Materials");
            var copy = new Material(made) { name = made.name, hideFlags = HideFlags.None };
            AssetDatabase.CreateAsset(copy, path);
            return copy;
        }
    }
}
#endif
