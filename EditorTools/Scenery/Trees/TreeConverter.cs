#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>Equal trees that a scene has in another form: painted on a Terrain, or placed as objects.</summary>
public sealed class FoundTrees
{
    /// <summary>The Terrain they are painted on and their number in that Terrain's list; null: placed objects.</summary>
    public Terrain Terrain;
    public int Index;
    /// <summary>The prefab or model, or the first of the objects when they are different from it or have none.</summary>
    public GameObject Tree;
    public string Name;
    /// <summary>The placed ones.</summary>
    public List<GameObject> Objects;
    public int Count;
    /// <summary>Convert them.</summary>
    public bool Use = true;
    public string Note = "";

    /// <summary>What a <see cref="TreeKind"/> made from them writes down (see <see cref="TreeKind.Source"/>).</summary>
    internal string Source;
    /// <summary>From the tree's root to the upright tree.</summary>
    internal Quaternion Turn = Quaternion.identity;
    internal Vector3 Scale = Vector3.one;
}

/// <summary>
/// Finds the trees a scene already has - Terrain trees and placed prefabs or models - and turns them into painted ones:
/// every tree in the same place, as large, turned and leaning the same way, with the colliders that very tree had. Placed
/// trees somebody gave colliders of their own become a kind of their own. The originals are switched off or deleted; one
/// Undo brings all of it back.
/// </summary>
public static class TreeConverter
{
    private const string UndoName = "Convert to Tree Field";

    private static readonly HashSet<string> TreeNames = new HashSet<string>
    {
        "tree", "trees", "oak", "birch", "pine", "fir", "spruce", "palm", "willow", "maple", "beech", "cedar", "cypress", "poplar", "aspen", "linden", "acacia", "baobab", "sequoia",
        "redwood", "eucalyptus", "larch", "elm", "conifer", "bush", "bushes", "shrub", "shrubs", "sapling", "arvore", "árvore", "arvores", "árvores", "arbusto", "carvalho", "pinheiro",
        "palmeira", "salgueiro", "arbol", "árbol", "arbre", "baum", "busch"
    };
    private static readonly HashSet<string> OtherNames = new HashSet<string>
    {
        "house", "stump", "log", "logs", "lamp", "light", "sign", "icon", "decal", "stand", "guard", "grate", "pot"
    };

    // ================================================================== finding

    /// <summary>All trees of the open scenes that can be converted, the most common first. <paramref name="staying"/>: which cannot, and why.</summary>
    public static List<FoundTrees> Find(out string staying)
    {
        var found = new List<FoundTrees>();
        var tufts = new Dictionary<GameObject, bool>(ReferenceComparer<GameObject>.Instance);
        foreach (Terrain terrain in UnityVersionCompat.FindObjectsByType<Terrain>(FindObjectsInactive.Exclude))
            if (terrain.terrainData != null) FindOn(terrain, tufts, found);
        var search = new Search(found);
        foreach (MeshRenderer renderer in UnityVersionCompat.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
        {
            GameObject root = Usable(renderer) ? RootOf(renderer.gameObject) : null;
            if (root != null) search.Take(root);
        }
        staying = search.Staying;
        search.Finish();
        found.Sort((a, b) => b.Count.CompareTo(a.Count));
        return found;
    }

    /// <summary>The same for the selected objects and what is in them, whatever their names are.</summary>
    public static List<FoundTrees> FindSelected(GameObject[] selected, out string staying)
    {
        var found = new List<FoundTrees>();
        var search = new Search(found);
        foreach (GameObject chosen in selected)
        {
            if (chosen == null || EditorUtility.IsPersistent(chosen)) continue;
            MeshRenderer[] renderers = chosen.GetComponentsInChildren<MeshRenderer>(false);
            foreach (MeshRenderer renderer in renderers)
            {
                if (!Usable(renderer)) continue;
                GameObject o = renderer.gameObject, prefab = PrefabUtility.GetNearestPrefabInstanceRoot(o);
                if (prefab != null && !IsWood(prefab))
                {
                    search.Take(prefab);
                    continue;
                }
                var group = o.GetComponentInParent<LODGroup>();
                if (group != null) search.Take(group.gameObject);
                // A few meshes under one object are the parts of one tree; many are a wood.
                else search.Take(renderers.Length <= 4 && !IsWood(chosen) ? chosen : o);
            }
        }
        staying = search.Staying;
        search.Finish();
        found.Sort((a, b) => b.Count.CompareTo(a.Count));
        return found;
    }

    private static bool Usable(MeshRenderer renderer) =>
        renderer.enabled && renderer.gameObject.hideFlags == HideFlags.None && !EditorUtility.IsPersistent(renderer) && renderer.GetComponent<MeshFilter>() is MeshFilter filter && filter != null &&
        filter.sharedMesh != null;

    private static void FindOn(Terrain terrain, Dictionary<GameObject, bool> tufts, List<FoundTrees> to)
    {
        TerrainData data = terrain.terrainData;
        TreePrototype[] trees = data.treePrototypes;
        if (trees.Length == 0) return;
        var counts = new int[trees.Length];
        foreach (TreeInstance tree in data.treeInstances)
            if (tree.prototypeIndex >= 0 && tree.prototypeIndex < counts.Length) counts[tree.prototypeIndex]++;
        for (int i = 0; i < trees.Length; i++)
        {
            GameObject prefab = trees[i].prefab;
            if (counts[i] == 0 || prefab == null || GrassConverter.IsTuft(prefab, tufts)) continue; // tufts: a matter for the Grass Painter
            to.Add(new FoundTrees
            {
                Terrain = terrain, Index = i, Tree = prefab, Name = prefab.name, Count = counts[i], Source = TreeKindBuilder.SourceOf(prefab), Turn = prefab.transform.localRotation,
                Scale = prefab.transform.localScale
            });
        }
    }

    // ------------------------------------------------------------------ which objects are trees

    private static bool IsTree(string name)
    {
        bool tree = false;
        foreach (string word in TreeWords.In(name))
        {
            if (OtherNames.Contains(word)) return false;
            tree |= IsTreeWord(word);
        }
        return tree;
    }

    /// <summary>Does a word (in small letters) name a tree or a bush?</summary>
    internal static bool IsTreeWord(string word) =>
        TreeNames.Contains(word) || (word.EndsWith("tree", StringComparison.Ordinal) || word.EndsWith("trees", StringComparison.Ordinal)) && word.IndexOf("street", StringComparison.Ordinal) < 0;

    /// <summary>The object that is the whole tree a mesh belongs to, or null: it belongs to none.</summary>
    private static GameObject RootOf(GameObject o)
    {
        GameObject prefab = PrefabUtility.GetNearestPrefabInstanceRoot(o);
        if (prefab != null && !IsWood(prefab))
        {
            GameObject asset = GrassTypeBuilder.AssetOf(prefab);
            return IsTree(prefab.name) || asset != null && IsTree(asset.name) ? prefab : null;
        }
        var group = o.GetComponentInParent<LODGroup>();
        Transform at = group != null ? group.transform : o.transform;
        while (at.parent != null && at.parent.gameObject != prefab && IsTree(at.parent.name) && !IsWood(at.parent.gameObject)) at = at.parent;
        return IsTree(at.name) ? at.gameObject : null;
    }

    /// <summary>Is it only what holds several trees? (The trunk and the crown of one tree stand in the same place.)</summary>
    private static bool IsWood(GameObject o)
    {
        if (o.GetComponent<LODGroup>() != null || o.GetComponent<MeshRenderer>() != null) return false;
        bool any = false;
        Vector3 first = default;
        foreach (Transform child in o.transform)
        {
            if (child.GetComponentInChildren<MeshRenderer>(true) == null) continue;
            Vector3 at = child.position;
            if (any && new Vector2(at.x - first.x, at.z - first.z).sqrMagnitude > 1f && IsTree(child.name)) return true;
            if (!any) first = at;
            any = true;
        }
        return false;
    }

    /// <summary>What a tree has that a painted one could not do, or null.</summary>
    internal static string Special(GameObject root)
    {
        foreach (Component c in root.GetComponentsInChildren<Component>(true))
        {
            if (c == null) return "a missing script";
            // The script of the project's own tree generator only says what the tree is.
            if (!(c is Transform || c is MeshFilter || c is MeshRenderer || c is LODGroup || c is BillboardRenderer || c is Tree
                || c is BoxCollider || c is SphereCollider || c is CapsuleCollider || c is MeshCollider || c.GetType().Name == "LowPolyTree")) return c.GetType().Name;
        }
        return null;
    }

    /// <summary>Puts equal trees together.</summary>
    private sealed class Search
    {
        private readonly List<FoundTrees> found;
        private readonly HashSet<GameObject> done = new HashSet<GameObject>(ReferenceComparer<GameObject>.Instance);
        private readonly Dictionary<string, FoundTrees> groups = new Dictionary<string, FoundTrees>();
        private readonly Dictionary<GameObject, string> assets = new Dictionary<GameObject, string>(ReferenceComparer<GameObject>.Instance);
        private readonly SortedDictionary<string, int> special = new SortedDictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<Object, int> nameless = new Dictionary<Object, int>(ReferenceComparer<Object>.Instance);

        public Search(List<FoundTrees> found)
        {
            this.found = found;
        }

        public string Staying
        {
            get
            {
                var text = new StringBuilder();
                foreach (KeyValuePair<string, int> s in special) text.Append(text.Length > 0 ? ", " : "").Append(s.Value.ToString("N0")).Append(" with ").Append(s.Key);
                return text.Length > 0 ? "These stay as they are, because a script or part of theirs needs the object: " + text + "." : "";
            }
        }

        public void Take(GameObject root)
        {
            if (!done.Add(root)) return;
            string why = Special(root);
            if (why != null)
            {
                special[why] = special.TryGetValue(why, out int n) ? n + 1 : 1;
                return;
            }
            GameObject asset = GrassTypeBuilder.AssetOf(root);
            bool lasting = true, own = asset == null;
            string looks = Signature(root, ref lasting);
            Quaternion turn = Quaternion.identity;
            Vector3 scale = Vector3.one, up = Quaternion.Inverse(root.transform.rotation) * Vector3.up;
            if (asset != null)
            {
                if (!assets.TryGetValue(asset, out string asModelled))
                {
                    bool _ = true;
                    assets[asset] = asModelled = Signature(asset, ref _);
                }
                own = looks != asModelled;
                turn = asset.transform.localRotation;
                scale = asset.transform.localScale;
            }
            // A model that lies on its side in its file was put upright by hand: that is how it stands.
            if (asset == null || Vector3.Angle(up, Quaternion.Inverse(turn) * Vector3.up) > 45f)
            {
                Vector3 axis = Mathf.Abs(up.y) >= Mathf.Abs(up.x) && Mathf.Abs(up.y) >= Mathf.Abs(up.z) ? new Vector3(0f, Mathf.Sign(up.y), 0f)
                    : Mathf.Abs(up.x) >= Mathf.Abs(up.z) ? new Vector3(Mathf.Sign(up.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(up.z));
                turn = axis.y > 0.5f ? Quaternion.identity : axis.y < -0.5f ? Quaternion.AngleAxis(180f, Vector3.right) : Quaternion.FromToRotation(axis, Vector3.up);
                scale = Vector3.one;
                own = true;
                looks += "|up " + axis;
            }
            string guid = TreeKindBuilder.SourceOf(asset), key = guid + (own ? "#" + looks : "");
            if (!groups.TryGetValue(key, out FoundTrees group))
            {
                groups[key] = group = new FoundTrees
                {
                    Tree = own ? root : asset, Name = PlainName(asset != null ? asset.name : root.name), Objects = new List<GameObject>(), Turn = turn, Scale = scale,
                    Source = !own ? guid : lasting ? guid + "#" + Hash(looks) : "",
                    Note = asset != null && own ? "Placed with colliders, materials or parts of their own, unlike the prefab: they become a kind of their own and keep them." : ""
                };
                found.Add(group);
            }
            group.Objects.Add(root);
            group.Count++;
        }

        /// <summary>Models of other units, where no prefab says how large they are meant to be: size 1 is what most of them have.</summary>
        public void Finish()
        {
            foreach (FoundTrees group in groups.Values)
            {
                if (group.Source.Length > 0 && group.Source[0] != '#') continue;
                float size = Median(group, out float _, out float _);
                if (size > 0f && (size < 0.3f || size > 3f)) group.Scale *= size;
            }
        }

        // What a tree is made of, but not where it stands and how large it is.
        private string Signature(GameObject root, ref bool lasting)
        {
            var text = new StringBuilder();
            Matrix4x4 toRoot = root.transform.worldToLocalMatrix;
            foreach (MeshRenderer r in GrassTypeBuilder.Parts(root))
            {
                var filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                Name(text, filter.sharedMesh, ref lasting);
                foreach (Material m in r.sharedMaterials) Name(text, m, ref lasting);
                Numbers(text, toRoot * r.transform.localToWorldMatrix);
            }
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            {
                if (!c.enabled || !c.gameObject.activeInHierarchy && root.activeInHierarchy) continue;
                text.Append(c.GetType().Name).Append(c.isTrigger ? 't' : 's').Append(c.gameObject.layer);
                if (c.sharedMaterial != null) Name(text, c.sharedMaterial, ref lasting);
                Numbers(text, toRoot * c.transform.localToWorldMatrix);
                switch (c)
                {
                    case BoxCollider box:
                        Numbers(text, box.center);
                        Numbers(text, box.size);
                        break;
                    case SphereCollider sphere:
                        Numbers(text, sphere.center);
                        Number(text, sphere.radius);
                        break;
                    case CapsuleCollider capsule:
                        Numbers(text, capsule.center);
                        Number(text, capsule.radius);
                        Number(text, capsule.height);
                        text.Append(capsule.direction);
                        break;
                    case MeshCollider exact:
                        Name(text, exact.sharedMesh, ref lasting);
                        text.Append(exact.convex ? 'c' : 'e');
                        break;
                }
            }
            return text.ToString();
        }

        private void Name(StringBuilder text, Object o, ref bool lasting)
        {
            string name = o == null ? "-" : TreeMaterials.Identity(o);
            if (name.Length == 0)
            {
                // It lives in the scene only: a number for as long as this search goes on.
                lasting = false;
                if (!nameless.TryGetValue(o, out int number)) nameless[o] = number = nameless.Count;
                name = "?" + number;
            }
            text.Append(name).Append(' ');
        }

        private static void Numbers(StringBuilder text, in Matrix4x4 m)
        {
            for (int i = 0; i < 4; i++) Numbers(text, m.GetColumn(i));
        }

        private static void Numbers(StringBuilder text, Vector3 v)
        {
            Number(text, v.x);
            Number(text, v.y);
            Number(text, v.z);
        }

        private static void Number(StringBuilder text, float v)
        {
            float round = Mathf.Round(v * 200f) / 200f;
            text.Append((round == 0f ? 0f : round).ToString("0.###", CultureInfo.InvariantCulture)).Append(' ');
        }

        private static string Hash(string text)
        {
            ulong hash = 14695981039346656037UL;
            unchecked
            {
                foreach (char c in text) hash = (hash ^ c) * 1099511628211UL;
            }
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>"Oak (12)" is an Oak.</summary>
    private static string PlainName(string name)
    {
        int at = name.LastIndexOf(" (", StringComparison.Ordinal);
        return at > 0 && name.EndsWith(")", StringComparison.Ordinal) ? name.Substring(0, at) : name;
    }

    // ================================================================== where every tree stands

    /// <summary>The trees' places in the world: from their own root to it.</summary>
    private static IEnumerable<Matrix4x4> PlacesOf(FoundTrees trees)
    {
        if (trees.Terrain == null)
        {
            foreach (GameObject o in trees.Objects) yield return o != null ? o.transform.localToWorldMatrix : Matrix4x4.zero;
            yield break;
        }
        TerrainData data = trees.Terrain.terrainData;
        Vector3 origin = trees.Terrain.GetPosition(), size = data.size;
        foreach (TreeInstance t in data.treeInstances)
            if (t.prototypeIndex == trees.Index)
                yield return Matrix4x4.TRS(origin + Vector3.Scale(t.position, size), Quaternion.AngleAxis(t.rotation * Mathf.Rad2Deg, Vector3.up), new Vector3(t.widthScale, t.heightScale, t.widthScale));
    }

    /// <summary>The size most of them have (1 = as modelled), and between which sizes nearly all of them are.</summary>
    private static float Median(FoundTrees trees, out float low, out float high)
    {
        Matrix4x4 from = Matrix4x4.TRS(Vector3.zero, trees.Turn, trees.Scale).inverse;
        var sizes = new List<float>();
        foreach (Matrix4x4 place in PlacesOf(trees))
        {
            float volume = Mathf.Abs((place * from).determinant);
            if (volume > 0f) sizes.Add(Mathf.Pow(volume, 1f / 3f));
        }
        low = high = 1f;
        if (sizes.Count == 0) return 1f;
        sizes.Sort();
        low = sizes[sizes.Count / 10];
        high = sizes[(sizes.Count - 1) * 9 / 10];
        return sizes[sizes.Count / 2];
    }

    /// <summary>A tree of a kind that stands at this place of the world. False: no painted tree can look like that.</summary>
    private static bool At(in Matrix4x4 place, in Matrix4x4 toField, TreeKind kind, int index, out PlacedTree tree)
    {
        TreeKindBuilder.Split(toField * place * kind.FromSource.inverse, out Vector3 position, out Quaternion turn, out Vector3 size, out bool exact);
        tree = new PlacedTree
        {
            x = position.x, y = position.y, z = position.z, turnX = turn.x, turnY = turn.y, turnZ = turn.z, turnW = turn.w, sizeX = size.x, sizeY = size.y, sizeZ = size.z, kind = index,
            // The same tree gets the same number again, whenever it is converted.
            random = (byte)(GrassScatter.Hash((uint)Mathf.RoundToInt(position.x * 100f), (uint)Mathf.RoundToInt(position.z * 100f), 17u) & 255u)
        };
        return exact && size.x > 0f; // not stretched askew, not a mirror image
    }

    // ================================================================== converting

    /// <summary>
    /// Converts all that are set to <see cref="FoundTrees.Use"/>. Trees from a Terrain go to a field of that Terrain, placed
    /// ones to <paramref name="forObjects"/> or, in another scene, to a field there. Returns what was done, line by line.
    /// </summary>
    public static string Convert(List<FoundTrees> found, TreeField forObjects, GrassOriginals originals)
    {
        var log = new StringBuilder();
        var sessions = new Dictionary<TreeField, TreeEditSession>(ReferenceComparer<TreeField>.Instance);
        var fields = new Dictionary<Scene, TreeField>();
        var offTerrain = new Dictionary<Terrain, List<int>>(ReferenceComparer<Terrain>.Instance);
        if (forObjects != null) fields[forObjects.gameObject.scene] = forObjects;
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        bool any = false;
        try
        {
            for (int i = 0; i < found.Count; i++)
            {
                FoundTrees trees = found[i];
                if (!trees.Use || trees.Tree == null || trees.Terrain == null && trees.Objects == null) continue;
                EditorUtility.DisplayProgressBar(UndoName, trees.Name + ": building its levels of detail", i / (float)found.Count);
                TreeKind kind = TreeKindBuilder.Find(trees.Source);
                if (kind != null) TreeKindBuilder.UpToDate(kind, log);
                else
                {
                    float typical = Median(trees, out float low, out float high);
                    kind = TreeKindBuilder.Make(trees.Tree, trees.Name, trees.Source, trees.Turn, trees.Scale, typical, log);
                    if (kind == null) continue;
                    // New ones will be like the ones that are there.
                    kind.sizeRange = new Vector2(Mathf.Clamp(Mathf.Round(low * 100f) / 100f, 0.05f, 20f), Mathf.Clamp(Mathf.Round(high * 100f) / 100f, 0.05f, 20f));
                    EditorUtility.SetDirty(kind);
                }

                TreeEditSession session = SessionFor(trees, fields, sessions);
                int index = TreeEditSession.Use(session.Field.Data, kind), count = 0, odd = 0;
                Matrix4x4 toField = session.Field.transform.worldToLocalMatrix;
                var converted = new List<GameObject>();
                int number = -1;
                foreach (Matrix4x4 place in PlacesOf(trees))
                {
                    number++;
                    if (trees.Terrain == null && trees.Objects[number] == null) continue;
                    if (!At(place, toField, kind, index, out PlacedTree tree))
                    {
                        odd++;
                        if (trees.Terrain == null) continue; // it stays as it is
                    }
                    session.Grove.Add(tree);
                    count++;
                    if (trees.Terrain == null) converted.Add(trees.Objects[number]);
                }
                any |= count > 0;
                log.AppendLine("• " + trees.Name + ": " + count.ToString("N0") + (count == 1 ? " tree" : " trees") + (trees.Terrain != null ? " from " + trees.Terrain.name : " that were objects")
                    + (count == 1 ? " is" : " are") + " now in " + session.Field.name + "."
                    + (odd > 0 && trees.Terrain == null ? " " + odd.ToString("N0") + " stay as they are: mirrored or stretched askew." : ""));
                if (trees.Terrain == null) GrassConverter.PutAway(converted, originals, UndoName);
                else
                {
                    if (!offTerrain.TryGetValue(trees.Terrain, out List<int> list)) offTerrain[trees.Terrain] = list = new List<int>();
                    list.Add(trees.Index);
                }
            }
            foreach (KeyValuePair<Terrain, List<int>> t in offTerrain) GrassConverter.TakeOffTrees(t.Key, t.Value, UndoName);
        }
        finally
        {
            foreach (TreeEditSession session in sessions.Values)
            {
                session.Apply();
                session.Finish();
            }
            Undo.SetCurrentGroupName(UndoName);
            Undo.CollapseUndoOperations(group);
            EditorUtility.ClearProgressBar();
            foreach (TreeEditSession session in sessions.Values) AssetDatabase.SaveAssetIfDirty(session.Field.Data);
            AssetDatabase.SaveAssets(); // new kinds and materials
        }
        return any || log.Length > 0 ? log.ToString().TrimEnd() : "Nothing was chosen.";
    }

    private static TreeEditSession SessionFor(FoundTrees trees, Dictionary<Scene, TreeField> fields, Dictionary<TreeField, TreeEditSession> sessions)
    {
        TreeField field;
        if (trees.Terrain != null)
        {
            field = TreeEditSession.FieldOf(trees.Terrain);
            if (field == null) field = TreeEditSession.CreateField(trees.Terrain.gameObject.scene, trees.Terrain);
        }
        else
        {
            Scene scene = trees.Objects.Find(o => o != null).scene;
            if (!fields.TryGetValue(scene, out field)) fields[scene] = field = TreeEditSession.CreateField(scene);
        }
        if (field.Data == null)
        {
            Undo.RecordObject(field, UndoName);
            field.Data = TreeEditSession.CreateData(field.gameObject.scene.name);
            EditorUtility.SetDirty(field);
        }
        if (!sessions.TryGetValue(field, out TreeEditSession session)) sessions[field] = session = new TreeEditSession(field, UndoName);
        return session;
    }
}
#endif
