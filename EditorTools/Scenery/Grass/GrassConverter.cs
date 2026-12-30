#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Grass that a scene has in another form: painted on a Terrain, or placed as objects.</summary>
public sealed class GrassSource
{
    public enum Form { Details, Trees, Objects }

    public Form Is;
    /// <summary>The Terrain it is painted on and its number in that Terrain's list (Details, Trees).</summary>
    public Terrain Terrain;
    public int Index;
    /// <summary>What was painted or placed: a prefab or model, or the first of the objects when they are no prefab's.</summary>
    public GameObject Tuft;
    /// <summary>The placed ones (Objects).</summary>
    public List<GameObject> Objects;
    public int Count;
    /// <summary>A tuft of blades, that is something the levels of detail can be built for.</summary>
    public bool IsTuft;
    /// <summary>Convert it.</summary>
    public bool Use;
    public string Note = "";
}

/// <summary>What happens to placed objects after their conversion.</summary>
public enum GrassOriginals { SwitchOff, Delete }

/// <summary>
/// Finds the grass a scene already has - Terrain details, Terrain trees, placed prefabs - and turns it into painted fields:
/// every tuft in the same place, as large and turned the same way as before. The originals are hidden, switched off or
/// deleted; one Undo brings all of it back.
/// </summary>
public static class GrassConverter
{
    private const string UndoName = "Convert to Grass Field";

    /// <summary>A tuft as it stands in the world. Yaw in radians; Height and Width: factors on the model.</summary>
    private struct Placed
    {
        public Vector3 Position, Normal;
        public float Yaw, Height, Width;
    }

    // ================================================================== finding

    /// <summary>All grass of the open scenes that can be converted, the most common first.</summary>
    public static List<GrassSource> Find()
    {
        var found = new List<GrassSource>();
        var known = new Dictionary<GameObject, bool>(ReferenceComparer<GameObject>.Instance);
        foreach (Terrain terrain in UnityVersionCompat.FindObjectsByType<Terrain>(FindObjectsInactive.Exclude))
            if (terrain.terrainData != null) FindOn(terrain, known, found);
        FindObjects(known, found);
        found.Sort((a, b) => b.Count.CompareTo(a.Count));
        return found;
    }

    /// <summary>Is it a tuft, and surely one? A lamp post must not end up as a blade of grass.</summary>
    internal static bool IsTuft(GameObject asset, Dictionary<GameObject, bool> known)
    {
        if (known.TryGetValue(asset, out bool tuft)) return tuft;
        if (GrassTypeBuilder.TrianglesOf(asset) <= GrassTypeBuilder.MostTriangles)
        {
            GrassTypeBuilder.Shape shape = GrassTypeBuilder.Read(asset);
            tuft = shape.IsTuft && shape.Blades.LikeGrass;
        }
        return known[asset] = tuft;
    }

    private static void FindOn(Terrain terrain, Dictionary<GameObject, bool> known, List<GrassSource> to)
    {
        TerrainData data = terrain.terrainData;
        DetailPrototype[] details = data.detailPrototypes;
        bool hidden = terrain.detailObjectDensity <= 0f;
        for (int i = 0; i < details.Length; i++)
        {
            GameObject prefab = details[i].usePrototypeMesh ? details[i].prototype : null;
            if (prefab == null) continue; // a texture on cards
            int count = 0;
            foreach (Placed _ in Details(terrain, i)) count++;
            if (count == 0) continue;
            bool tuft = IsTuft(prefab, known);
            to.Add(new GrassSource
            {
                Is = GrassSource.Form.Details, Terrain = terrain, Index = i, Tuft = prefab, Count = count, IsTuft = tuft, Use = tuft && !hidden,
                Note = hidden ? "Hidden now (the Terrain's Detail Density is 0): converted before?"
                    : !details[i].useInstancing ? "Drawn with the Terrain's own shader now; it will look like its prefab, with that one's wind." : ""
            });
        }

        TreePrototype[] trees = data.treePrototypes;
        if (trees.Length == 0) return;
        var counts = new int[trees.Length];
        foreach (TreeInstance tree in data.treeInstances)
            if (tree.prototypeIndex >= 0 && tree.prototypeIndex < counts.Length) counts[tree.prototypeIndex]++;
        for (int i = 0; i < trees.Length; i++)
            if (counts[i] > 0 && trees[i].prefab != null && IsTuft(trees[i].prefab, known))
                to.Add(new GrassSource { Is = GrassSource.Form.Trees, Terrain = terrain, Index = i, Tuft = trees[i].prefab, Count = counts[i], IsTuft = true, Use = true });
    }

    private static void FindObjects(Dictionary<GameObject, bool> known, List<GrassSource> to)
    {
        var byAsset = new Dictionary<GameObject, GrassSource>(ReferenceComparer<GameObject>.Instance);
        var byMesh = new Dictionary<Mesh, GrassSource>(ReferenceComparer<Mesh>.Instance);
        var done = new HashSet<GameObject>(ReferenceComparer<GameObject>.Instance);
        foreach (MeshFilter filter in UnityVersionCompat.FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude))
        {
            GameObject o = filter.gameObject;
            if (filter.sharedMesh == null || o.hideFlags != HideFlags.None || EditorUtility.IsPersistent(o)) continue;
            GameObject root = PrefabUtility.GetNearestPrefabInstanceRoot(o), asset = root != null ? GrassTypeBuilder.AssetOf(root) : null;
            if (asset != null && IsTuft(asset, known))
            {
                if (done.Add(root) && OnlyLooks(root)) Put(byAsset, asset, asset, root, to);
                continue;
            }
            // An object of its own, or a piece of something larger.
            if (o.transform.childCount > 0 || !OnlyLooks(o)) continue;
            Mesh mesh = filter.sharedMesh;
            if (byMesh.TryGetValue(mesh, out GrassSource same))
            {
                if (same != null) Put(byMesh, mesh, same.Tuft, o, to);
                continue;
            }
            byMesh[mesh] = null; // looked at, and no tuft until found to be one
            if (!IsTuft(o, known)) continue;
            byMesh.Remove(mesh);
            Put(byMesh, mesh, o, o, to);
        }
    }

    private static void Put<T>(Dictionary<T, GrassSource> groups, T key, GameObject tuft, GameObject placed, List<GrassSource> to)
    {
        if (!groups.TryGetValue(key, out GrassSource source))
        {
            groups[key] = source = new GrassSource { Is = GrassSource.Form.Objects, Tuft = tuft, Objects = new List<GameObject>(), IsTuft = true, Use = true };
            to.Add(source);
        }
        source.Objects.Add(placed);
        source.Count++;
    }

    /// <summary>Is there nothing on it but what shows it? (A plant that can be harvested stays a plant.)</summary>
    private static bool OnlyLooks(GameObject o)
    {
        foreach (Component c in o.GetComponentsInChildren<Component>(true))
            if (!(c is Transform || c is MeshFilter || c is MeshRenderer || c is LODGroup)) return false;
        return true;
    }

    // ================================================================== where every tuft stands

    private static IEnumerable<Placed> PlacesOf(GrassSource source) =>
        source.Is == GrassSource.Form.Details ? Details(source.Terrain, source.Index)
        : source.Is == GrassSource.Form.Trees ? Trees(source.Terrain, source.Index) : Objects(source.Objects);

    private static IEnumerable<Placed> Details(Terrain terrain, int index)
    {
        TerrainData data = terrain.terrainData;
        Vector3 origin = terrain.GetPosition(), size = data.size;
        float density = terrain.detailObjectDensity > 0f ? terrain.detailObjectDensity : 1f;
        int patches = data.detailPatchCount;
        for (int y = 0; y < patches; y++)
            for (int x = 0; x < patches; x++)
                foreach (DetailInstanceTransform t in data.ComputeDetailInstanceTransforms(x, y, index, density, out Bounds _))
                    yield return new Placed
                    {
                        Position = origin + new Vector3(t.posX, t.posY, t.posZ), Yaw = t.rotationY, Height = t.scaleY, Width = t.scaleXZ,
                        Normal = data.GetInterpolatedNormal(t.posX / size.x, t.posZ / size.z)
                    };
    }

    private static IEnumerable<Placed> Trees(Terrain terrain, int index)
    {
        TerrainData data = terrain.terrainData;
        Vector3 origin = terrain.GetPosition(), size = data.size;
        foreach (TreeInstance t in data.treeInstances)
            if (t.prototypeIndex == index)
                yield return new Placed
                {
                    Position = origin + Vector3.Scale(t.position, size), Yaw = t.rotation, Height = t.heightScale, Width = t.widthScale,
                    Normal = data.GetInterpolatedNormal(t.position.x, t.position.z)
                };
    }

    private static IEnumerable<Placed> Objects(List<GameObject> objects)
    {
        foreach (GameObject o in objects)
        {
            if (o == null) continue;
            Transform t = o.transform;
            Vector3 forward = t.forward, up = t.up, scale = t.lossyScale;
            yield return new Placed
            {
                Position = t.position, Yaw = Mathf.Atan2(forward.x, forward.z), Height = Mathf.Abs(scale.y),
                Width = 0.5f * (Mathf.Abs(scale.x) + Mathf.Abs(scale.z)), Normal = up.y > 0.1f ? up : Vector3.up
            };
        }
    }

    // ================================================================== converting

    /// <summary>
    /// Converts every source that is set to <see cref="GrassSource.Use"/>. Grass from a Terrain goes to a field of that
    /// Terrain, placed objects to <paramref name="forObjects"/> (null: a new field). Returns what was done, line by line.
    /// </summary>
    public static string Convert(List<GrassSource> sources, GrassField forObjects, GrassOriginals originals)
    {
        var log = new StringBuilder();
        var sessions = new Dictionary<GrassField, GrassEditSession>(ReferenceComparer<GrassField>.Instance);
        var details = new Dictionary<Terrain, List<int>>(ReferenceComparer<Terrain>.Instance);
        var trees = new Dictionary<Terrain, List<int>>(ReferenceComparer<Terrain>.Instance);
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        int all = 0;
        try
        {
            for (int i = 0; i < sources.Count; i++)
            {
                GrassSource source = sources[i];
                if (!source.Use || source.Tuft == null) continue;
                EditorUtility.DisplayProgressBar(UndoName, source.Tuft.name, i / (float)sources.Count);

                var places = new List<Placed>(PlacesOf(source));
                float largest = 0f;
                foreach (Placed p in places) largest = Mathf.Max(largest, Mathf.Max(p.Height, p.Width));
                if (places.Count == 0 || largest <= 0f) continue;
                // Factors on the size are kept from 0 to 4, in steps of 1/64: a model of another size keeps them near 1.
                float scale = largest > 0.6f && largest < 3.9f ? 1f : largest * 0.5f;
                GrassType type = GrassTypeBuilder.FindOrMake(source.Tuft, scale, log);
                if (type == null) continue;

                GrassField field = source.Is != GrassSource.Form.Objects ? GrassEditSession.FieldOf(source.Terrain) : forObjects;
                if (field == null)
                    field = GrassEditSession.CreateField(source.Is != GrassSource.Form.Objects ? source.Terrain.gameObject.scene : source.Objects[0].scene, source.Terrain);
                if (source.Is == GrassSource.Form.Objects) forObjects = field;
                if (field.Data == null) field.Data = GrassEditSession.CreateData(field.gameObject.scene.name);
                if (!sessions.TryGetValue(field, out GrassEditSession session)) sessions[field] = session = new GrassEditSession(field.Data, UndoName);

                int index = GrassEditSession.Use(field.Data, type);
                var space = new GrassSpace(field);
                int lost = 0;
                foreach (Placed p in places)
                    if (!session.Canvas.Add(space.Tuft(p.Position, p.Yaw, p.Height / type.SourceScale, p.Width / type.SourceScale, p.Normal), index)) lost++;
                all += places.Count - lost;
                log.AppendLine("• " + source.Tuft.name + ": " + (places.Count - lost).ToString("N0") + " tufts"
                    + (source.Terrain != null ? " from " + source.Terrain.name : " that were objects") + " are now in " + field.name + "."
                    + (lost > 0 ? " " + lost.ToString("N0") + " did not fit (more than 1,000 per square metre)." : ""));

                if (source.Is == GrassSource.Form.Objects) PutAway(source.Objects, originals, UndoName);
                else Note(source.Is == GrassSource.Form.Details ? details : trees, source.Terrain, source.Index);
            }
            foreach (KeyValuePair<Terrain, List<int>> t in details) HideDetails(t.Key, t.Value, log);
            foreach (KeyValuePair<Terrain, List<int>> t in trees) TakeOffTrees(t.Key, t.Value, UndoName);
        }
        finally
        {
            foreach (GrassEditSession session in sessions.Values) session.Finish();
            Undo.SetCurrentGroupName(UndoName);
            Undo.CollapseUndoOperations(group);
            EditorUtility.ClearProgressBar();
            foreach (KeyValuePair<GrassField, GrassEditSession> s in sessions)
            {
                AssetDatabase.SaveAssetIfDirty(s.Value.Data);
                EditorSceneManager.MarkSceneDirty(s.Key.gameObject.scene);
            }
        }
        if (all == 0) return log.Length > 0 ? log.ToString().TrimEnd() : "Nothing was chosen.";
        return log.ToString().TrimEnd();
    }

    private static void Note(Dictionary<Terrain, List<int>> to, Terrain terrain, int index)
    {
        if (!to.TryGetValue(terrain, out List<int> list)) to[terrain] = list = new List<int>();
        list.Add(index);
    }

    /// <summary>Would converting these take kinds of grass off a Terrain, instead of only hiding them? (Other kinds stay to be seen.)</summary>
    public static bool ChangesTerrains(List<GrassSource> sources)
    {
        var details = new Dictionary<Terrain, List<int>>(ReferenceComparer<Terrain>.Instance);
        foreach (GrassSource s in sources)
        {
            if (!s.Use) continue;
            if (s.Is == GrassSource.Form.Trees) return true;
            if (s.Is == GrassSource.Form.Details) Note(details, s.Terrain, s.Index);
        }
        foreach (KeyValuePair<Terrain, List<int>> t in details)
            if (!CanHide(t.Key, t.Value)) return true;
        return false;
    }

    /// <summary>Is this all the Terrain shows? Then its details can be hidden as a whole, and nothing painted is lost.</summary>
    private static bool CanHide(Terrain terrain, List<int> converted)
    {
        bool quality = (QualitySettings.terrainQualityOverrides & TerrainQualityOverrides.DetailDensity) != 0 && !terrain.ignoreQualitySettings;
        if (quality) return false; // the quality level's density counts, not the Terrain's
        TerrainData data = terrain.terrainData;
        for (int i = 0; i < data.detailPrototypes.Length; i++)
        {
            if (converted.Contains(i)) continue;
            foreach (int amount in data.GetDetailLayer(0, 0, data.detailWidth, data.detailHeight, i))
                if (amount > 0) return false;
        }
        return true;
    }

    private static void HideDetails(Terrain terrain, List<int> converted, StringBuilder log)
    {
        if (CanHide(terrain, converted))
        {
            Undo.RecordObject(terrain, UndoName);
            terrain.detailObjectDensity = 0f;
            EditorUtility.SetDirty(terrain);
            log.AppendLine("• " + terrain.name + ": its own grass is hidden (Detail Density 0) and still there.");
            return;
        }
        TerrainData data = terrain.terrainData;
        Undo.RegisterCompleteObjectUndo(data, UndoName);
        foreach (int i in converted) data.SetDetailLayer(0, 0, i, new int[data.detailHeight, data.detailWidth]);
        EditorUtility.SetDirty(data);
        log.AppendLine("• " + terrain.name + ": the converted kinds were taken off it; its other details stay.");
    }

    /// <summary>Takes all trees of these kinds off a Terrain.</summary>
    internal static void TakeOffTrees(Terrain terrain, List<int> converted, string undoName)
    {
        TerrainData data = terrain.terrainData;
        Undo.RegisterCompleteObjectUndo(data, undoName);
        data.SetTreeInstances(Array.FindAll(data.treeInstances, t => !converted.Contains(t.prototypeIndex)), false);
        EditorUtility.SetDirty(data);
    }

    internal static void PutAway(List<GameObject> objects, GrassOriginals how, string undoName)
    {
        foreach (GameObject o in objects)
        {
            if (o == null) continue;
            if (how == GrassOriginals.Delete) Undo.DestroyObjectImmediate(o);
            else
            {
                Undo.RecordObject(o, undoName);
                o.SetActive(false);
            }
        }
    }
}
#endif
