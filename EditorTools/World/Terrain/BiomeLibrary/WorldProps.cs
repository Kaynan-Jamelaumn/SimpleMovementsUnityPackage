#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using ProceduralDungeon;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>The colour of the rock in a ready-made biome.</summary>
public enum StoneLook { Grey, Mossy, Sandstone, Red, Basalt, Frosted, Shore, Shadow, Crystal, Ice }

/// <summary>
/// Rocks, shells, coral, bones, ice and crystals for the open world. The dungeon's builder knows models of all of them; this makes
/// prefabs of those that also belong outdoors: one mesh, a collider in its shape, no lights and nothing that only works in a dungeon, and
/// nothing is drawn of them any more once they are too small to be seen. A prefab that is there already is used as it is, because somebody
/// may have changed it.
/// </summary>
public static class WorldProps
{
    // Smaller than this on the screen (as a share of its height) they are not drawn.
    private const float TooSmall = 0.012f;

    /// <summary>What has the shape of its own mesh to bump into, and what is only walked over or through. (The rest keeps its box.)</summary>
    private static readonly HashSet<DungeonPrimitive> Solid = new HashSet<DungeonPrimitive>
    {
        DungeonPrimitive.Boulder, DungeonPrimitive.Debris, DungeonPrimitive.Cairn, DungeonPrimitive.Menhir, DungeonPrimitive.Obsidian, DungeonPrimitive.IceSpikes, DungeonPrimitive.IceBlocks,
        DungeonPrimitive.Crystal, DungeonPrimitive.CrystalCluster, DungeonPrimitive.Runestone,
    };
    private static readonly HashSet<DungeonPrimitive> Soft = new HashSet<DungeonPrimitive>
    {
        DungeonPrimitive.SeaShells, DungeonPrimitive.Seaweed, DungeonPrimitive.Rubble, DungeonPrimitive.SnowHeap, DungeonPrimitive.AshHeap, DungeonPrimitive.Bones, DungeonPrimitive.MossPatch,
    };

    /// <summary>Is there a model of it, and how many versions does it have?</summary>
    public static int VersionsOf(DungeonPrimitive kind) => ProceduralDungeon.EditorTools.BuiltInModel.Of(kind)?.Versions ?? 0;

    /// <summary>The prefab of a prop, made if there is none yet. Null: there is no such model.</summary>
    public static GameObject Of(DungeonPrimitive kind, int version, StoneLook stone)
    {
        int versions = VersionsOf(kind);
        if (versions == 0)
            return null;
        version %= versions;
        string folder = SMAssetsEditor.Folder(SMAssets.WorldProps + "/" + ObjectNames.NicifyVariableName(stone.ToString()));
        string name = $"{stone} {ObjectNames.NicifyVariableName(kind.ToString())} {version + 1}", path = $"{folder}/{name}.prefab";
        var there = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        return there != null ? there : Make(kind, version, stone, name, path);
    }

    private static GameObject Make(DungeonPrimitive kind, int version, StoneLook stone, string name, string path)
    {
        DungeonTheme theme = Theme(stone, out DungeonType type, out Color? cap);
        var maker = new DungeonPrimitives(theme, type);
        GameObject model = null, made = null;
        try
        {
            model = maker.Create(kind, name, Color.white, 0f, version, 0);
            made = new GameObject(name);
            Mesh mesh = Combined(model, name, cap, out Material[] materials);
            string meshes = SMAssetsEditor.EnsureFolder(path.Substring(0, path.LastIndexOf('/')) + "/Meshes");
            AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath($"{meshes}/{name}.asset"));
            made.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = made.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            Bump(kind, model, made, mesh);
            var group = made.AddComponent<LODGroup>();
            group.SetLODs(new[] { new LOD(TooSmall, new Renderer[] { renderer }) });
            group.RecalculateBounds();
            return PrefabUtility.SaveAsPrefabAsset(made, path);
        }
        finally
        {
            if (model != null)
                Object.DestroyImmediate(model);
            if (made != null)
                Object.DestroyImmediate(made);
            maker.Dispose();
            Object.DestroyImmediate(theme);
        }
    }

    /// <summary>All of a model's parts as one mesh, with a part of its own for each material. <paramref name="cap"/>: the colour of what is moss on it.</summary>
    private static Mesh Combined(GameObject model, string name, Color? cap, out Material[] materials)
    {
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var used = new List<Material>();
        var triangles = new List<List<int>>();
        Matrix4x4 toRoot = model.transform.worldToLocalMatrix;
        foreach (MeshFilter part in model.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = part.sharedMesh;
            if (mesh == null || !part.TryGetComponent(out MeshRenderer renderer))
                continue;
            Matrix4x4 at = toRoot * part.transform.localToWorldMatrix;
            Vector3[] p = mesh.vertices, n = mesh.normals;
            Vector2[] u = mesh.uv;
            int first = points.Count;
            for (int i = 0; i < p.Length; i++)
            {
                points.Add(at.MultiplyPoint3x4(p[i]));
                normals.Add(at.MultiplyVector(n[i]).normalized);
                uvs.Add(cap.HasValue && IsMoss(PropPaint.At(u[i])) ? PropPaint.UV(cap.Value) : u[i]);
            }
            Material[] own = renderer.sharedMaterials;
            for (int s = 0; s < mesh.subMeshCount && s < own.Length; s++)
            {
                int m = used.IndexOf(own[s]);
                if (m < 0)
                {
                    m = used.Count;
                    used.Add(own[s]);
                    triangles.Add(new List<int>());
                }
                foreach (int i in mesh.GetTriangles(s))
                    triangles[m].Add(first + i);
            }
        }
        var made = new Mesh { name = name };
        made.SetVertices(points);
        made.SetNormals(normals);
        made.SetUVs(0, uvs);
        made.subMeshCount = used.Count;
        for (int m = 0; m < used.Count; m++)
            made.SetTriangles(triangles[m], m);
        made.RecalculateBounds();
        materials = used.ConvertAll(m => m == null || EditorUtility.IsPersistent(m) ? m : ProceduralDungeon.EditorTools.PropPrefabs.Kept(m)).ToArray();
        return made;
    }

    private static bool IsMoss(Color c) => c.g > 1.15f * c.r && c.g > 1.5f * c.b;

    /// <summary>What one bumps into.</summary>
    private static void Bump(DungeonPrimitive kind, GameObject model, GameObject made, Mesh mesh)
    {
        if (Soft.Contains(kind))
            return;
        if (Solid.Contains(kind))
        {
            var hull = made.AddComponent<MeshCollider>();
            hull.convex = true;
            hull.sharedMesh = mesh;
            return;
        }
        if (!model.TryGetComponent(out BoxCollider from) || from.isTrigger)
            return;
        var box = made.AddComponent<BoxCollider>();
        box.center = from.center;
        box.size = from.size;
    }

    /// <summary>
    /// A dungeon's theme in the colours of this rock, only for making models with it. <paramref name="cap"/>: what lies on the stones where moss
    /// does not grow - sand, snow, ash; null = moss.
    /// </summary>
    private static DungeonTheme Theme(StoneLook stone, out DungeonType type, out Color? cap)
    {
        type = DungeonType.Classic;
        cap = null;
        Color rock;
        switch (stone)
        {
            case StoneLook.Mossy: rock = new Color(0.42f, 0.46f, 0.38f); type = DungeonType.OvergrownRuins; break;
            case StoneLook.Sandstone: rock = new Color(0.84f, 0.67f, 0.45f); cap = new Color(0.93f, 0.8f, 0.58f); break;
            case StoneLook.Red: rock = new Color(0.72f, 0.38f, 0.24f); cap = new Color(0.82f, 0.5f, 0.33f); break;
            case StoneLook.Basalt: rock = new Color(0.24f, 0.21f, 0.22f); type = DungeonType.VolcanicForge; cap = new Color(0.45f, 0.42f, 0.41f); break;
            case StoneLook.Frosted: rock = new Color(0.62f, 0.7f, 0.8f); type = DungeonType.FrozenDepths; cap = new Color(0.96f, 0.98f, 1f); break;
            case StoneLook.Shore: rock = new Color(0.46f, 0.52f, 0.54f); type = DungeonType.SunkenTemple; break;
            case StoneLook.Shadow: rock = new Color(0.22f, 0.15f, 0.28f); type = DungeonType.AstralVoid; cap = new Color(0.5f, 0.24f, 0.66f); break;
            case StoneLook.Crystal: rock = new Color(0.42f, 0.48f, 0.72f); type = DungeonType.AstralVoid; cap = new Color(0.68f, 0.86f, 0.98f); break;
            case StoneLook.Ice: rock = new Color(0.72f, 0.88f, 0.97f); type = DungeonType.FrozenDepths; cap = new Color(0.97f, 0.99f, 1f); break;
            default: rock = new Color(0.58f, 0.58f, 0.6f); break;
        }
        var theme = ScriptableObject.CreateInstance<DungeonTheme>();
        theme.hideFlags = HideFlags.HideAndDontSave;
        theme.name = stone.ToString();
        theme.caveWallColor = rock;
        theme.builtWallColor = Color.Lerp(rock, new Color(0.6f, 0.58f, 0.54f), 0.25f);
        return theme;
    }
}
#endif
