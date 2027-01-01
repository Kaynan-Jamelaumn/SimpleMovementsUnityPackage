#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Makes <see cref="GrassType"/> assets from the prefabs and models of tufts: reads the mesh (of a LOD Group the most
/// detailed level), builds the simpler levels of detail (<see cref="GrassBlades"/>) and a material that looks like the
/// tuft's own (<see cref="GrassMaterials"/>). The prefab stays as it is.
/// </summary>
public static class GrassTypeBuilder
{
    /// <summary>What an object is made of, in the space of its root.</summary>
    public sealed class Shape
    {
        public Vector3[] Positions;
        /// <summary>Null when the meshes have none.</summary>
        public Vector2[] Uvs;
        public int[] Triangles;
        public Material Material;
        /// <summary>Its blades and their levels of detail (not Ok: it is no tuft of blades).</summary>
        public GrassBlades.Result Blades;
        /// <summary>Why nothing can be made of it, or null.</summary>
        public string Problem;
        public bool IsTuft => Problem == null && Blades.Ok;
        public int TriangleCount => Triangles.Length / 3;
    }

    /// <summary>Tufts have a few hundred triangles. Anything above this is not even looked at when a scene is searched.</summary>
    public const int MostTriangles = 6000;

    /// <summary>Reads an object: a prefab, a model or an object in a scene. <paramref name="scale"/>: a factor on its size.</summary>
    public static Shape Read(GameObject root, float scale = 1f)
    {
        var shape = new Shape();
        if (root == null)
        {
            shape.Problem = "nothing to read.";
            return shape;
        }
        var positions = new List<Vector3>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();
        var points = new List<Vector3>();
        var coords = new List<Vector2>();
        var indices = new List<int>();
        bool hasUvs = false;
        int most = 0;
        Matrix4x4 toRoot = Matrix4x4.Scale(Vector3.one * scale) * root.transform.worldToLocalMatrix;
        foreach (MeshRenderer renderer in Parts(root))
        {
            var filter = renderer.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || mesh.vertexCount == 0) continue; // (a mushroom that is all fruit has an empty stem)
            shape.Problem = MeshLodBuilder.WhyNot(mesh);
            if (shape.Problem != null) return shape;

            Matrix4x4 place = toRoot * renderer.transform.localToWorldMatrix;
            bool mirrored = place.determinant < 0f;
            int first = positions.Count, before = triangles.Count;
            mesh.GetVertices(points);
            mesh.GetUVs(0, coords);
            hasUvs |= coords.Count > 0;
            for (int i = 0; i < points.Count; i++)
            {
                positions.Add(place.MultiplyPoint3x4(points[i]));
                uvs.Add(i < coords.Count ? coords[i] : Vector2.zero);
            }
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                mesh.GetTriangles(indices, s);
                for (int i = 0; i + 2 < indices.Count; i += 3)
                {
                    triangles.Add(first + indices[i]);
                    triangles.Add(first + indices[mirrored ? i + 2 : i + 1]);
                    triangles.Add(first + indices[mirrored ? i + 1 : i + 2]);
                }
            }
            if (triangles.Count - before <= most) continue;
            most = triangles.Count - before;
            shape.Material = null;
            foreach (Material m in renderer.sharedMaterials)
                if (m != null && shape.Material == null) shape.Material = m;
        }
        if (triangles.Count == 0)
        {
            shape.Problem = "it has no mesh (a Mesh Filter with a Mesh Renderer).";
            return shape;
        }
        shape.Positions = positions.ToArray();
        shape.Uvs = hasUvs ? uvs.ToArray() : null;
        shape.Triangles = triangles.ToArray();
        shape.Blades = GrassBlades.Build(Numbers(shape.Positions), hasUvs ? Numbers(shape.Uvs) : null, shape.Triangles);
        return shape;
    }

    /// <summary>The renderers that show an object from close by: all of them but the simpler levels of its LOD Groups.</summary>
    public static List<MeshRenderer> Parts(GameObject root)
    {
        var simpler = new HashSet<Renderer>(ReferenceComparer<Renderer>.Instance);
        foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] lods = group.GetLODs();
            for (int l = 1; l < lods.Length; l++)
                foreach (Renderer r in lods[l].renderers)
                    if (r != null) simpler.Add(r);
            if (lods.Length > 0)
                foreach (Renderer r in lods[0].renderers) simpler.Remove(r);
        }
        var parts = new List<MeshRenderer>();
        foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>(true))
            if (r.enabled && !simpler.Contains(r)) parts.Add(r);
        return parts;
    }

    /// <summary>Triangles an object shows from close by, without reading its meshes.</summary>
    public static int TrianglesOf(GameObject root)
    {
        long count = 0;
        foreach (MeshRenderer r in Parts(root))
        {
            var filter = r.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            for (int s = 0; s < filter.sharedMesh.subMeshCount; s++) count += filter.sharedMesh.GetIndexCount(s) / 3;
        }
        return (int)Mathf.Min(count, int.MaxValue);
    }

    // ------------------------------------------------------------------ assets
    /// <summary>
    /// The prefab or model a grass type is made from: for an object in a scene the asset it is an instance of; null when
    /// there is none.
    /// </summary>
    public static GameObject AssetOf(GameObject o)
    {
        if (o == null) return null;
        if (EditorUtility.IsPersistent(o)) return o.transform.root.gameObject;
        // One in a larger prefab is first an object of that prefab, then one of its own.
        do o = PrefabUtility.GetCorrespondingObjectFromSource(o);
        while (o != null && o.transform.parent != null);
        return o;
    }

    /// <summary>The asset a type was made from, or null.</summary>
    public static GameObject SourceOf(GrassType type) =>
        type == null || string.IsNullOrEmpty(type.SourceGuid) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(type.SourceGuid));

    /// <summary>The project's type that was made from this prefab or model at this scale, or null.</summary>
    public static GrassType FindFor(GameObject asset, float scale = 1f)
    {
        string guid = GuidOf(asset);
        if (string.IsNullOrEmpty(guid)) return null;
        foreach (string found in AssetDatabase.FindAssets("t:" + nameof(GrassType)))
        {
            var type = AssetDatabase.LoadAssetAtPath<GrassType>(AssetDatabase.GUIDToAssetPath(found));
            if (type != null && type.SourceGuid == guid && Mathf.Abs(type.SourceScale - scale) < 0.01f * scale) return type;
        }
        return null;
    }

    /// <summary>
    /// The grass type of a tuft: the one made from it before, else a new asset in the project's grass folder. Null when
    /// nothing can be made of it; <paramref name="log"/> says why, and what was made.
    /// </summary>
    public static GrassType FindOrMake(GameObject tuft, float scale, StringBuilder log)
    {
        GameObject asset = AssetOf(tuft);
        GrassType type = FindFor(asset, scale);
        if (type != null) return type;
        Shape shape = Read(asset != null ? asset : tuft, scale);
        if (shape.Problem != null)
        {
            log.AppendLine("• " + tuft.name + ": " + shape.Problem);
            return null;
        }
        string name = tuft.name + (Mathf.Abs(scale - 1f) < 0.01f ? "" : " x" + scale.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        type = ScriptableObject.CreateInstance<GrassType>();
        SetShape(type, shape, GuidOf(asset), scale);
        type.material = GrassMaterials.For(shape.Material, tuft.name, out bool newMaterial);
        AssetDatabase.CreateAsset(type, SMAssetsEditor.UniquePath(SMAssets.Grass, name + ".asset"));
        log.AppendLine("• " + name + ": " + Describe(type, shape) + (newMaterial ? " New material: " + type.material.name + "." : ""));
        return type;
    }

    /// <summary>Reads the asset of a type again (after its model changed). Its settings, material and painted tufts stay.</summary>
    public static bool Rebuild(GrassType type, StringBuilder log)
    {
        GameObject asset = SourceOf(type);
        Shape shape = asset != null ? Read(asset, type.SourceScale) : new Shape { Problem = "the prefab it was made from is gone." };
        if (shape.Problem != null)
        {
            log.AppendLine("• " + type.name + ": " + shape.Problem);
            return false;
        }
        Undo.RegisterCompleteObjectUndo(type, "Rebuild Grass Type");
        SetShape(type, shape, type.SourceGuid, type.SourceScale);
        EditorUtility.SetDirty(type);
        log.AppendLine("• " + type.name + ": " + Describe(type, shape));
        return true;
    }

    private static void SetShape(GrassType type, Shape shape, string guid, float scale)
    {
        if (shape.Blades.Ok) type.SetShape(shape.Blades, shape.TriangleCount, guid, scale);
        else type.SetShape(shape.Positions, shape.Uvs, shape.Triangles, guid, scale);
    }

    private static string Describe(GrassType type, Shape shape)
    {
        if (type.Solid)
            return "no tuft of blades (" + shape.Blades.Problem + "), so it is drawn as modelled at every distance, " + type.SourceTriangles + " triangles.";
        var text = new StringBuilder(shape.Blades.Levels[0].Blades + " blades, ");
        for (int l = 0; l < type.LevelCount; l++) text.Append(l == 0 ? "" : " / ").Append(type.GetLevel(l).TriangleCount);
        return text.Append(" triangles from near to far.").ToString();
    }

    private static string GuidOf(GameObject asset) => asset != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset)) : "";

    private static float[] Numbers(Vector3[] from)
    {
        var to = new float[from.Length * 3];
        for (int i = 0; i < from.Length; i++)
        {
            to[i * 3] = from[i].x;
            to[i * 3 + 1] = from[i].y;
            to[i * 3 + 2] = from[i].z;
        }
        return to;
    }

    private static float[] Numbers(Vector2[] from)
    {
        var to = new float[from.Length * 2];
        for (int i = 0; i < from.Length; i++)
        {
            to[i * 2] = from[i].x;
            to[i * 2 + 1] = from[i].y;
        }
        return to;
    }
}
#endif
