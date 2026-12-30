#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Makes <see cref="TreeKind"/> assets from the prefabs and models of trees: reads the meshes (of a LOD Group the most
/// detailed level), the materials and the colliders, tells wood from leaves, and builds the simpler levels of detail
/// (<see cref="TreeModel"/>) and materials that look like the tree's own (<see cref="TreeMaterials"/>). The prefab stays as
/// it is.
/// </summary>
public static class TreeKindBuilder
{
    /// <summary>What a tree is made of, upright and with its foot at the origin.</summary>
    public sealed class Reading
    {
        public TreeSource Source;
        /// <summary>One per part of the source, as the tree has them.</summary>
        public Material[] Materials;
        /// <summary>What else the vertices have, for the tree's own shader: colours and three more sets of coordinates.</summary>
        public Color[] Colours;
        public Vector4[] Second, Third, Fourth;
        public TreeShape[] Shapes;
        public int Layer;
        /// <summary>From the model's root to the upright tree.</summary>
        public Quaternion Turn = Quaternion.identity;
        public Vector3 Scale = Vector3.one;
        /// <summary>Why nothing can be made of it, or null.</summary>
        public string Problem;
    }

    /// <summary>Triangles of the mesh collider that follows the wood.</summary>
    private const int WoodTriangles = 400;

    // ================================================================== reading

    /// <summary>
    /// Reads a tree: a prefab, a model or an object in a scene. <paramref name="turn"/> and <paramref name="scale"/>: from
    /// its root to the upright tree. <paramref name="roles"/>: what its materials are, where somebody said so.
    /// </summary>
    public static Reading Read(GameObject root, Quaternion turn, Vector3 scale, IReadOnlyList<TreeRole> roles = null)
    {
        var reading = new Reading { Turn = turn, Scale = scale };
        if (root == null)
        {
            reading.Problem = "nothing to read.";
            return reading;
        }
        reading.Layer = root.layer;
        Matrix4x4 toTree = Matrix4x4.TRS(Vector3.zero, turn, scale) * root.transform.worldToLocalMatrix;
        int wooden = WoodOf(root);
        float step = StepOf(root, toTree);
        HashSet<(int, int, int)> wood = wooden > 0 ? null : WoodPoints(root, toTree, step);

        var positions = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();
        var tangents = new List<float>();
        var materials = new List<Material>();
        var parts = new List<List<int>>();
        var woods = new List<List<bool>>();
        bool hasNormals = true, hasTangents = false;
        var points = new List<Vector3>();
        var directions = new List<Vector3>();
        var coords = new List<Vector2>();
        var sides = new List<Vector4>();
        var indices = new List<int>();
        var tints = new List<Color>();
        var ownTints = new List<Color>();
        var more = new[] { new List<Vector4>(), new List<Vector4>(), new List<Vector4>() };
        var ownMore = new List<Vector4>();
        foreach (MeshRenderer renderer in GrassTypeBuilder.Parts(root))
        {
            var filter = renderer.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null) continue;
            reading.Problem = MeshLodBuilder.WhyNot(mesh);
            if (reading.Problem != null) return reading;

            Matrix4x4 place = toTree * renderer.transform.localToWorldMatrix;
            bool mirrored = place.determinant < 0f;
            float sign = mirrored ? -1f : 1f;
            Vector3 x = place.GetColumn(0), y = place.GetColumn(1), z = place.GetColumn(2);
            int first = positions.Count / 3;
            mesh.GetVertices(points);
            mesh.GetNormals(directions);
            mesh.GetUVs(0, coords);
            mesh.GetTangents(sides);
            mesh.GetColors(ownTints);
            for (int i = 0; i < points.Count; i++) tints.Add(i < ownTints.Count ? ownTints[i] : Color.white);
            for (int c = 0; c < more.Length; c++)
            {
                mesh.GetUVs(c + 1, ownMore);
                for (int i = 0; i < points.Count; i++) more[c].Add(i < ownMore.Count ? ownMore[i] : Vector4.zero);
            }
            hasNormals &= directions.Count == points.Count;
            hasTangents |= sides.Count == points.Count;
            for (int i = 0; i < points.Count; i++)
            {
                Add(positions, place.MultiplyPoint3x4(points[i]));
                // At right angles to a surface that is stretched, too.
                Vector3 n = i < directions.Count ? directions[i] : Vector3.up;
                Add(normals, ((Vector3.Cross(y, z) * n.x + Vector3.Cross(z, x) * n.y + Vector3.Cross(x, y) * n.z) * sign).normalized);
                Vector2 uv = i < coords.Count ? coords[i] : Vector2.zero;
                uvs.Add(uv.x);
                uvs.Add(uv.y);
                Vector4 t = i < sides.Count ? sides[i] : new Vector4(1f, 0f, 0f, 1f);
                Add(tangents, place.MultiplyVector(t).normalized);
                tangents.Add(t.w * sign);
            }
            Material[] own = renderer.sharedMaterials;
            int number = 0; // of the triangle in its mesh
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                Material material = own.Length > 0 ? own[Mathf.Min(s, own.Length - 1)] : null;
                int part = materials.FindIndex(m => ReferenceEquals(m, material));
                if (part < 0)
                {
                    part = materials.Count;
                    materials.Add(material);
                    parts.Add(new List<int>());
                    woods.Add(new List<bool>());
                }
                mesh.GetTriangles(indices, s);
                for (int i = 0; i + 2 < indices.Count; i += 3, number++)
                {
                    int a = first + indices[i], b = first + indices[mirrored ? i + 2 : i + 1], c = first + indices[mirrored ? i + 1 : i + 2];
                    parts[part].Add(a);
                    parts[part].Add(b);
                    parts[part].Add(c);
                    woods[part].Add(wooden > 0 ? number < wooden : wood != null && Known(a) && Known(b) && Known(c));
                }
            }
        }
        bool Known(int vertex) => wood.Contains(Key(new Vector3(positions[vertex * 3], positions[vertex * 3 + 1], positions[vertex * 3 + 2]), step));

        int triangles = 0, inWood = 0;
        for (int p = 0; p < parts.Count; p++)
        {
            triangles += woods[p].Count;
            foreach (bool one in woods[p]) inWood += one ? 1 : 0;
        }
        if (triangles == 0)
        {
            reading.Problem = "it has no mesh (a Mesh Filter with a Mesh Renderer).";
            return reading;
        }
        // A collider around everything says nothing about the wood.
        bool tells = wooden > 0 || inWood > triangles / 200 && inWood < triangles * 0.95f;
        reading.Materials = materials.ToArray();
        reading.Colours = tints.ToArray();
        reading.Second = more[0].ToArray();
        reading.Third = more[1].ToArray();
        reading.Fourth = more[2].ToArray();
        reading.Source = new TreeSource
        {
            Positions = positions.ToArray(), Normals = hasNormals ? normals.ToArray() : null, Uvs = uvs.ToArray(),
            Tangents = hasTangents && materials.Exists(NeedsTangents) ? tangents.ToArray() : null, Parts = new TreeSource.Part[parts.Count]
        };
        for (int p = 0; p < parts.Count; p++)
        {
            TreeRole role = roles != null && p < roles.Count ? roles[p] : TreeRole.Auto;
            // A whole tree with one material: its name says nothing about its parts.
            if (role == TreeRole.Auto && parts.Count > 1) role = TreeMaterials.RoleOf(materials[p]);
            reading.Source.Parts[p] = new TreeSource.Part { Triangles = parts[p].ToArray(), Role = role, Opaque = !TreeMaterials.HasHoles(materials[p]), Wood = tells ? woods[p].ToArray() : null };
        }
        reading.Shapes = ShapesOf(root, toTree);
        return reading;
    }

    private static bool NeedsTangents(Material m)
    {
        if (m == null) return false;
        if (TreeMaterials.IsTree(m)) return m.IsKeywordEnabled("_NORMALMAP");
        foreach (string name in m.GetTexturePropertyNames())
            if ((name.IndexOf("normal", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("bump", StringComparison.OrdinalIgnoreCase) >= 0) && m.GetTexture(name) != null) return true;
        return false;
    }

    private static void Add(List<float> to, Vector3 v)
    {
        to.Add(v.x);
        to.Add(v.y);
        to.Add(v.z);
    }

    // ------------------------------------------------------------------ what is wood

    /// <summary>A tree of the project's own generator says how many of its first triangles are wood. 0: it is none.</summary>
    private static int WoodOf(GameObject root)
    {
        foreach (MonoBehaviour script in root.GetComponents<MonoBehaviour>())
        {
            // By its name: that generator is a package of its own, which may not be there.
            if (script == null || script.GetType().Name != "LowPolyTree") continue;
            SerializedProperty count = new SerializedObject(script).FindProperty("woodTriangles");
            return count != null ? count.intValue : 0;
        }
        return 0;
    }

    /// <summary>Corners nearer to each other than this are the same.</summary>
    private static float StepOf(GameObject root, in Matrix4x4 toTree)
    {
        float size = 0f;
        foreach (MeshRenderer renderer in GrassTypeBuilder.Parts(root))
            if (renderer.GetComponent<MeshFilter>() is MeshFilter filter && filter != null && filter.sharedMesh != null)
                size = Mathf.Max(size, (toTree * renderer.transform.localToWorldMatrix).MultiplyVector(filter.sharedMesh.bounds.size).magnitude);
        return Mathf.Max(1e-5f, size * 1e-4f);
    }

    private static (int, int, int) Key(Vector3 v, float step) => (Mathf.RoundToInt(v.x / step), Mathf.RoundToInt(v.y / step), Mathf.RoundToInt(v.z / step));

    /// <summary>
    /// The corners of the tree's exact mesh collider: such a collider usually covers the trunk and the branches, and what it
    /// covers is wood. Null when there is none.
    /// </summary>
    private static HashSet<(int, int, int)> WoodPoints(GameObject root, in Matrix4x4 toTree, float step)
    {
        HashSet<(int, int, int)> found = null;
        var points = new List<Vector3>();
        foreach (MeshCollider collider in root.GetComponentsInChildren<MeshCollider>(true))
        {
            if (collider.convex || collider.isTrigger || collider.sharedMesh == null || !MeshLodBuilder.CanRead(collider.sharedMesh)) continue;
            bool leaves = false;
            foreach (string word in TreeWords.In(collider.name + " " + collider.sharedMesh.name)) leaves |= word.StartsWith("lea", StringComparison.Ordinal) || word == "foliage" || word == "crown";
            if (leaves) continue;
            found ??= new HashSet<(int, int, int)>();
            Matrix4x4 place = toTree * collider.transform.localToWorldMatrix;
            collider.sharedMesh.GetVertices(points);
            foreach (Vector3 p in points) found.Add(Key(place.MultiplyPoint3x4(p), step));
        }
        return found;
    }

    // ------------------------------------------------------------------ colliders

    /// <summary>The colliders of a tree, each where it is on it.</summary>
    private static TreeShape[] ShapesOf(GameObject root, in Matrix4x4 toTree)
    {
        var shapes = new List<TreeShape>();
        foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
        {
            if (!collider.enabled || !IsOn(collider.transform, root.transform)) continue;
            Split(toTree * collider.transform.localToWorldMatrix, out Vector3 position, out Quaternion rotation, out Vector3 scale, out bool _);
            var shape = new TreeShape { position = position, rotation = rotation, scale = scale, trigger = collider.isTrigger, material = collider.sharedMaterial, layer = collider.gameObject.layer };
            switch (collider)
            {
                case BoxCollider box:
                    shape.form = TreeShape.Form.Box;
                    shape.centre = box.center;
                    shape.size = box.size;
                    break;
                case SphereCollider sphere:
                    shape.form = TreeShape.Form.Sphere;
                    shape.centre = sphere.center;
                    shape.radius = sphere.radius;
                    break;
                case CapsuleCollider capsule:
                    shape.form = TreeShape.Form.Capsule;
                    shape.centre = capsule.center;
                    shape.radius = capsule.radius;
                    shape.height = capsule.height;
                    shape.direction = capsule.direction;
                    break;
                case MeshCollider exact when exact.sharedMesh != null:
                    shape.form = TreeShape.Form.Mesh;
                    shape.convex = exact.convex;
                    // Colliders made while the game runs need a mesh a build can read; of others the points are kept.
                    if (exact.sharedMesh.isReadable && EditorUtility.IsPersistent(exact.sharedMesh)) shape.mesh = exact.sharedMesh;
                    else if (MeshLodBuilder.WhyNot(exact.sharedMesh) == null)
                    {
                        shape.points = exact.sharedMesh.vertices;
                        shape.triangles = exact.sharedMesh.triangles;
                    }
                    else continue;
                    break;
                default:
                    continue;
            }
            shapes.Add(shape);
        }
        return shapes.ToArray();
    }

    /// <summary>Is everything from here up to the root switched on? (The root itself may be off: it is about to be converted.)</summary>
    private static bool IsOn(Transform at, Transform root)
    {
        for (; at != null && at != root; at = at.parent)
            if (!at.gameObject.activeSelf) return false;
        return true;
    }

    /// <summary>
    /// Takes a matrix apart. <paramref name="exact"/>: position, rotation and scale say all of it. A mirrored one has a
    /// negative x scale.
    /// </summary>
    public static void Split(in Matrix4x4 m, out Vector3 position, out Quaternion rotation, out Vector3 scale, out bool exact)
    {
        position = m.GetColumn(3);
        Vector3 x = m.GetColumn(0), y = m.GetColumn(1), z = m.GetColumn(2);
        scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
        rotation = Quaternion.identity;
        exact = scale.x > 1e-6f && scale.y > 1e-6f && scale.z > 1e-6f;
        if (!exact) return;
        if (Vector3.Dot(Vector3.Cross(x, y), z) < 0f)
        {
            scale.x = -scale.x;
            x = -x;
        }
        rotation = Quaternion.LookRotation(z, y);
        float skew = Mathf.Max(Mathf.Abs(Vector3.Dot(x.normalized, y.normalized)), Mathf.Max(Mathf.Abs(Vector3.Dot(y.normalized, z.normalized)), Mathf.Abs(Vector3.Dot(z.normalized, x.normalized))));
        exact = skew < 2e-3f;
        // Nothing but rounding: say so.
        for (int i = 0; i < 3; i++)
            if (Mathf.Abs(scale[i] - 1f) < 1e-5f) scale[i] = 1f;
        if (position.sqrMagnitude < 1e-10f) position = Vector3.zero;
        if (Quaternion.Dot(rotation, Quaternion.identity) is float same && Mathf.Abs(same) > 1f - 1e-7f) rotation = Quaternion.identity;
    }

    // ================================================================== assets

    /// <summary>What a kind made from this prefab or model writes down about where it comes from.</summary>
    public static string SourceOf(GameObject asset) => asset != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset)) : "";

    /// <summary>The asset a kind was made from, or null.</summary>
    public static GameObject AssetOf(TreeKind kind)
    {
        if (kind == null || string.IsNullOrEmpty(kind.Source)) return null;
        string guid = kind.Source.Split('#')[0];
        return guid.Length > 0 ? AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid)) : null;
    }

    /// <summary>Was it made from trees in a scene that were different from their prefab?</summary>
    public static bool IsVariant(TreeKind kind) => kind.Source != null && kind.Source.IndexOf('#') >= 0;

    /// <summary>The project's kind that was made from this, or null.</summary>
    public static TreeKind Find(string source)
    {
        if (string.IsNullOrEmpty(source)) return null;
        foreach (string found in AssetDatabase.FindAssets("t:" + nameof(TreeKind)))
        {
            var kind = AssetDatabase.LoadAssetAtPath<TreeKind>(AssetDatabase.GUIDToAssetPath(found));
            if (kind != null && kind.Source == source) return kind;
        }
        return null;
    }

    /// <summary>
    /// The kind of a prefab or model: the one made from it before, else a new asset in the project's tree folder. Null when
    /// nothing can be made of it; <paramref name="log"/> says why, and what was made.
    /// </summary>
    public static TreeKind FindOrMake(GameObject tree, StringBuilder log)
    {
        GameObject asset = GrassTypeBuilder.AssetOf(tree);
        GameObject from = asset != null ? asset : tree;
        TreeKind kind = Find(SourceOf(asset));
        if (kind != null) return UpToDate(kind, log);
        return Make(from, from.name, SourceOf(asset), from.transform.localRotation, from.transform.localScale, 1f, log);
    }

    /// <summary>Was it built by an earlier version, which made worse trees?</summary>
    public static bool IsOld(TreeKind kind)
    {
        if (kind == null || kind.LevelCount == 0) return false;
        return kind.Rules < TreeMaterials.Rules || Array.Exists(kind.materials, TreeMaterials.IsOld);
    }

    /// <summary>The kind, built again when an earlier version made it.</summary>
    internal static TreeKind UpToDate(TreeKind kind, StringBuilder log)
    {
        if (IsOld(kind)) Rebuild(kind, log);
        return kind;
    }

    /// <summary>Builds kinds again from their prefabs, with their materials, as one step to undo. Returns how many worked.</summary>
    public static int RebuildAll(IReadOnlyList<TreeKind> kinds, StringBuilder log)
    {
        var again = new HashSet<Material>();
        int done = 0;
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Build Trees Again");
        int group = Undo.GetCurrentGroup();
        try
        {
            for (int i = 0; i < kinds.Count; i++)
            {
                EditorUtility.DisplayProgressBar("Tree Painter", kinds[i].name, i / (float)kinds.Count);
                try
                {
                    if (Rebuild(kinds[i], log, again)) done++;
                }
                catch (Exception problem)
                {
                    // One tree that cannot be built must not keep the others from it.
                    log.AppendLine("• " + kinds[i].name + ": failed: " + problem.Message);
                    Debug.LogException(problem, kinds[i]);
                }
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        Undo.CollapseUndoOperations(group);
        AssetDatabase.SaveAssets();
        return done;
    }

    /// <summary>
    /// Makes a kind from any object. <paramref name="typical"/>: the size its trees will mostly have (1 = as modelled, after
    /// <paramref name="scale"/>).
    /// </summary>
    internal static TreeKind Make(GameObject from, string name, string source, Quaternion turn, Vector3 scale, float typical, StringBuilder log)
    {
        Reading reading = Read(from, turn, scale);
        var notes = new StringBuilder();
        int made = 0;
        Material[] materials = null;
        if (reading.Problem == null)
        {
            materials = new Material[reading.Materials.Length];
            var created = new bool[materials.Length];
            for (int m = 0; m < materials.Length; m++)
            {
                materials[m] = TreeMaterials.For(reading.Materials[m], name, out created[m]);
                made += created[m] ? 1 : 0;
            }
            TreeMatcher.Match(reading, materials, created, notes);
        }
        TreeModel model = reading.Problem == null ? TreeModel.Build(reading.Source) : null;
        if (model == null || !model.Ok)
        {
            log.AppendLine("• " + name + ": " + (reading.Problem ?? model.Problem));
            return null;
        }
        var kind = ScriptableObject.CreateInstance<TreeKind>();
        kind.materials = materials;
        SetShape(kind, reading, model, source);
        Suggest(kind, model, name, typical);
        AssetDatabase.CreateAsset(kind, SMAssetsEditor.UniquePath(SMAssets.Trees, name + ".asset"));
        log.AppendLine("• " + name + ": " + Describe(kind) + (made > 0 ? " New materials: " + made + "." : ""));
        log.Append(notes);
        return kind;
    }

    /// <summary>
    /// Reads the asset of a kind again: after its model changed, or after somebody said what its materials are. Its settings,
    /// painted trees stay.
    /// </summary>
    /// <param name="again">
    /// Null: its materials stay as they are. Else they are made to look like the prefab's once more, each once for all kinds
    /// that share it.
    /// </param>
    public static bool Rebuild(TreeKind kind, StringBuilder log, HashSet<Material> again = null)
    {
        GameObject asset = AssetOf(kind);
        Matrix4x4 from = kind.FromSource;
        Reading reading = asset != null ? Read(asset, from.rotation, from.lossyScale, kind.roles) : new Reading { Problem = "the prefab it was made from is gone." };
        var notes = new StringBuilder();
        var materials = new Material[reading.Problem == null ? reading.Materials.Length : 0];
        if (materials.Length > 0)
        {
            var created = new bool[materials.Length];
            for (int m = 0; m < materials.Length; m++)
            {
                Material now = m < kind.materials.Length ? kind.materials[m] : null, from1 = TreeMaterials.SourceOf(now);
                // Trees of a scene may have had other materials than their prefab.
                if (from1 != null) reading.Materials[m] = from1;
                bool stays = now != null && (from1 == null || again == null && !TreeMaterials.IsOld(now));
                materials[m] = stays ? now : TreeMaterials.For(reading.Materials[m], kind.name, out created[m], again);
                // Somebody's own choice is no copy of the prefab's: nothing to compare it with.
                if (stays && from1 == null) reading.Materials[m] = now;
            }
            TreeMatcher.Match(reading, materials, created, notes);
        }
        TreeModel model = reading.Problem == null ? TreeModel.Build(reading.Source) : null;
        if (model == null || !model.Ok)
        {
            log.AppendLine("• " + kind.name + ": " + (reading.Problem ?? model.Problem));
            return false;
        }
        // One that was made from trees in a scene keeps the colliders those had.
        if (IsVariant(kind))
        {
            reading.Shapes = new List<TreeShape>(kind.Shapes).ToArray();
            reading.Layer = kind.Layer;
        }
        Undo.RegisterCompleteObjectUndo(kind, "Rebuild Tree Kind");
        kind.materials = materials;
        SetShape(kind, reading, model, kind.Source);
        EditorUtility.SetDirty(kind);
        log.AppendLine("• " + kind.name + ": " + Describe(kind));
        log.Append(notes);
        return true;
    }

    private static void SetShape(TreeKind kind, Reading reading, TreeModel model, string source) => kind.SetShape(model, new TreeKind.Extras
    {
        Shapes = reading.Shapes, Leaves = LeavesOf(model, reading.Source, kind.materials), Layer = reading.Layer, Source = source, Rules = TreeMaterials.Rules, Turn = reading.Turn, Scale = reading.Scale, WoodTriangles = WoodTriangles
    });

    /// <summary>The places leaves fall from, each with the colour of the texture there.</summary>
    private static TreeKind.LeafPoint[] LeavesOf(TreeModel model, TreeSource source, Material[] materials)
    {
        var pixels = new TreePixels[materials.Length];
        for (int m = 0; m < materials.Length; m++)
            if (materials[m] != null && Array.Exists(model.Leaves, leaf => leaf.Part == m)) pixels[m] = TreePixels.Read(materials[m].GetTexture("_BaseMap"));
        var leaves = new TreeKind.LeafPoint[model.Leaves.Length];
        for (int i = 0; i < leaves.Length; i++)
        {
            TreeLeafPoint from = model.Leaves[i];
            Color colour = Color.white;
            if (pixels[from.Part] != null)
            {
                Vector2 tiles = materials[from.Part].GetTextureScale("_BaseMap"), offset = materials[from.Part].GetTextureOffset("_BaseMap");
                colour = pixels[from.Part].At(from.U * tiles.x + offset.x, from.V * tiles.y + offset.y);
            }
            if (source.Colours != null)
            {
                Color c = colour.linear;
                for (int k = 0; k < 3; k++) c[k] *= TreeTint.Unpack(source.Colours[from.Vertex * 3 + k]);
                colour = c.gamma;
            }
            leaves[i] = new TreeKind.LeafPoint { position = new Vector3(from.X, from.Y, from.Z), colour = colour, material = from.Part };
        }
        return leaves;
    }

    // ------------------------------------------------------------------ settings that suit it

    private static readonly string[] Conifers = { "pine", "fir", "spruce", "conifer", "larch", "cedar", "cypress", "redwood", "sequoia", "pinheiro", "xmas", "christmas" };
    /// <summary>These are losing their leaves right now, or their petals.</summary>
    private static readonly string[] Shedding = { "autumn", "fall", "herbst", "outono", "automne", "blossom", "sakura" };
    private static readonly string[] Bare = { "palm", "cactus", "dead", "bare", "coconut", "bamboo", "banana", "palmeira" };

    private static void Suggest(TreeKind kind, TreeModel model, string name, float typical)
    {
        kind.maxDistance = DistanceFor(model.Size * typical);
        kind.shadowDistance = Mathf.Round(Mathf.Clamp(kind.maxDistance * 0.4f, 40f, 250f));
        kind.sway = Mathf.Clamp(0.012f * model.Height, 0f, 0.35f);
        // A low poly crown has no small leaves: tiny ones falling from it would look lost.
        if (kind.LeafPoints.Count > 0 && !TreeMaterials.HasHoles(kind.materials[kind.LeafPoints[0].material])) kind.leafSize = 0.16f;
        if (model.LeafTriangleCount == 0 || kind.LeafPoints.Count == 0) kind.leavesPerMinute = 0f;
        if (kind.Shapes.Count == 0) kind.colliders = kind.Trunk != null ? TreeColliderKind.Trunk : TreeColliderKind.None;
        // Nobody walks into a bush and stops at a stick in it.
        if (kind.Shapes.Count == 0 && model.Height * typical < 1.5f) kind.colliders = TreeColliderKind.None;
        foreach (string word in TreeWords.In(name))
        {
            if (Array.IndexOf(Conifers, word) >= 0)
            {
                kind.leavesPerMinute *= 0.4f;
                kind.leafSize = 0.02f;
                kind.leafLong = 8f;
            }
            if (Array.IndexOf(Shedding, word) >= 0) kind.leavesPerMinute *= 2.5f;
            if (Array.IndexOf(Bare, word) >= 0) kind.leavesPerMinute = 0f;
        }
        // A bush has fewer to lose than an oak.
        kind.leavesPerMinute *= Mathf.Clamp(model.Size * typical / 7f, 0.1f, 1.6f);
    }

    /// <summary>Where trees of a size (metres) end when nobody says otherwise: some six pixels high on a screen of 1080 lines.</summary>
    internal static float DistanceFor(float size) => Mathf.Round(Mathf.Clamp(size * 150f, 80f, 1500f));

    public static string Describe(TreeKind kind)
    {
        var text = new StringBuilder();
        text.Append(kind.SourceTriangles.ToString("N0")).Append(" triangles as modelled; now ");
        for (int l = 0; l < kind.LevelCount; l++) text.Append(l == 0 ? "" : " / ").Append(kind.GetLevel(l).TriangleCount.ToString("N0"));
        text.Append(" from near to far.");
        if (kind.HiddenTriangles > 0) text.Append(" ").Append(kind.HiddenTriangles.ToString("N0")).Append(" were inside, where nobody sees them.");
        int shapes = kind.Shapes.Count;
        text.Append(shapes > 0 ? " Its " + (shapes == 1 ? "collider" : shapes + " colliders") + " came along."
            : kind.colliders == TreeColliderKind.Trunk ? " It had no collider: it got one around its trunk." : " It has no collider.");
        if (kind.LeafPoints.Count == 0) text.Append(" No leaves were found.");
        return text.ToString();
    }
}
#endif
