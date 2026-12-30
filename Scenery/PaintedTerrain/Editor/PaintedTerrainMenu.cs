using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>The menu of the Painted Terrain pack (World ▸ Painted Terrain) and where its files are.</summary>
public static class PaintedTerrainMenu
{

    /// <summary>The painted grounds, in the order they are added to a terrain (the first one covers a new terrain).</summary>
    private static readonly string[] Grounds = { "Grass", "Dirt", "Road", "Pebbles", "StoneBricks" };

    // ------------------------------------------------------------------------------------------------ files
    /// <summary>The pack's folder, wherever it was copied to ("Assets/Scripts/Scenery/PaintedTerrain"), or null.</summary>
    public static string Folder()
    {
        foreach (string guid in AssetDatabase.FindAssets(nameof(PaintedTerrainMenu) + " t:MonoScript"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) != nameof(PaintedTerrainMenu))
                continue;
            return Path.GetDirectoryName(Path.GetDirectoryName(path))?.Replace('\\', '/');
        }
        return null;
    }

    /// <summary>One of the pack's files, or null.</summary>
    public static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder() + "/" + path);

    /// <summary>The ready-made looks of the water.</summary>
    public static Material[] Waters()
    {
        string folder = Folder() + "/Water/Materials";
        if (!AssetDatabase.IsValidFolder(folder))
            return new Material[0];
        return AssetDatabase.FindAssets("t:Material", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath)
            .OrderBy(p => p, System.StringComparer.Ordinal).Select(AssetDatabase.LoadAssetAtPath<Material>).Where(m => m != null).ToArray();
    }

    // ------------------------------------------------------------------------------------------------ menu
    [MenuItem(SMMenu.PaintedTerrain + "Fill A Hole With Water", false, SMMenu.Order.PaintedTerrain)]
    private static void FillHole() => FillHoleTool.Begin();

    [MenuItem(SMMenu.PaintedTerrain + "Fill A Hole With Water", true)]
    [MenuItem(SMMenu.PaintedTerrain + "Add The Painted Ground To The Terrain", true)]
    [MenuItem(SMMenu.PaintedTerrain + "Make The Stones 3D", true)]
    private static bool NotPlaying() => !Application.isPlaying; // what is made while playing is gone afterwards

    [MenuItem(SMMenu.PaintedTerrain + "Add The Painted Ground To The Terrain", false, SMMenu.Order.PaintedTerrain + 20)]
    private static void AddGround() => PaintedGroundWindow.Open();

    /// <summary>All grounds of the pack: the first five in their order, then the others by name.</summary>
    public static TerrainLayer[] AllGrounds()
    {
        string folder = Folder() + "/Ground/Layers";
        if (!AssetDatabase.IsValidFolder(folder))
            return new TerrainLayer[0];
        return AssetDatabase.FindAssets("t:TerrainLayer", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath)
            .Select(AssetDatabase.LoadAssetAtPath<TerrainLayer>).Where(l => l != null)
            .OrderBy(l => System.Array.IndexOf(Grounds, l.name) is int i && i >= 0 ? i : Grounds.Length).ThenBy(l => l.name, System.StringComparer.Ordinal).ToArray();
    }

    /// <summary>Gives the terrains these grounds, the material and the 3D stones. Returns what was done, in words.</summary>
    public static string Add(Terrain[] terrains, TerrainLayer[] layers)
    {
        var added = new List<string>();
        var failed = new List<string>();
        foreach (TerrainData data in terrains.Select(t => t.terrainData).Distinct())
        {
            TerrainLayer[] had = data.terrainLayers;
            TerrainLayer[] missing = layers.Where(l => !had.Contains(l)).ToArray();
            if (missing.Length == 0)
                continue;
            data.SetTerrainLayersRegisterUndo(had.Concat(missing).ToArray(), "Add Painted Ground"); // never reorder: what is painted refers to the places in this list
            EditorUtility.SetDirty(data);
            TerrainLayer[] has = data.terrainLayers;
            added.AddRange(missing.Where(l => has.Contains(l)).Select(l => l.name));
            failed.AddRange(missing.Where(l => !has.Contains(l)).Select(l => l.name));
        }
        int others = UseMaterial(terrains);
        AddStones(terrains, layers);
        Selection.activeGameObject = terrains[0].gameObject;
        if (failed.Count > 0)
            return "Unity did not accept: " + string.Join(", ", failed.Distinct()) + ". Is the terrain's data file read-only?";
        if (added.Count == 0)
            return "Nothing to add: the terrain has these grounds already.";
        return "Added: " + string.Join(", ", added.Distinct()) + ".\nTo paint: the terrain is selected now. In its Inspector click the brush (Paint Terrain), choose Paint Texture, click a ground under Terrain Layers and paint in the Scene view." + Kept(others);
    }

    [MenuItem(SMMenu.PaintedTerrain + "Make The Stones 3D", false, SMMenu.Order.PaintedTerrain + 21)]
    private static void MakeStones()
    {
        const string title = "3D Stones";
        Terrain[] terrains = Chosen(title);
        if (terrains.Length == 0)
            return;
        int others = UseMaterial(terrains);
        if (AddStones(terrains, null) == 0)
        {
            EditorUtility.DisplayDialog(title, "The stones were not found in " + Folder() + "/Ground/Stones.", "OK");
            return;
        }
        Selection.activeGameObject = terrains[0].gameObject;
        EditorUtility.DisplayDialog(title,
            "Done. The slabs and stones of the painted grounds now stand out of the ground near the camera. " +
            "Height and distance are on the terrain, under Painted Stones." + Kept(others), "OK");
    }

    /// <summary>The selected terrains, or else all of the open scenes.</summary>
    public static Terrain[] SelectedOrAllTerrains()
    {
        Terrain[] terrains = Selection.GetFiltered<Terrain>(SelectionMode.Editable | SelectionMode.ExcludePrefab);
        if (terrains.Length == 0)
            terrains = Terrain.activeTerrains;
        terrains = terrains.Where(t => t != null && t.terrainData != null).ToArray();
        return terrains;
    }

    /// <summary>The selected terrains, or else all of the open scenes. Says so if there are none.</summary>
    private static Terrain[] Chosen(string title)
    {
        Terrain[] terrains = SelectedOrAllTerrains();
        if (terrains.Length == 0)
            EditorUtility.DisplayDialog(title, "There is no terrain in the open scenes. Make one with GameObject ▸ 3D Object ▸ Terrain.", "OK");
        return terrains;
    }

    /// <summary>Gives terrains the pack's material. Returns how many keep one of their own.</summary>
    private static int UseMaterial(Terrain[] terrains)
    {
        Material painted = Load<Material>("Ground/Materials/Terrain_Painted.mat");
        int others = 0;
        foreach (Terrain t in terrains)
        {
            Material now = t.materialTemplate;
            if (painted == null || now == painted || (now != null && now.shader != null && now.shader.name == painted.shader.name))
                continue;
            // Only instead of URP's own material, which cannot be changed.
            if (now != null && !AssetDatabase.GetAssetPath(now).StartsWith("Packages/"))
            {
                others++;
                continue;
            }
            Undo.RecordObject(t, "Painted Ground");
            t.materialTemplate = painted;
            EditorUtility.SetDirty(t);
        }
        return others;
    }

    private static string Kept(int others) => others == 0 ? "" :
        "\n\n" + (others == 1 ? "One terrain keeps its" : others + " terrains keep their") + " own material. The grounds repeat less with Terrain_Painted: Terrain Settings (the gear) ▸ Material.";

    /// <summary>
    /// The stones of all painted grounds, for terrains that do not have them yet. Terrains that have some keep them and get the missing
    /// ones: those of the grounds in <paramref name="only"/>, or all if it is null. Returns how many kinds there are.
    /// </summary>
    private static int AddStones(Terrain[] terrains, TerrainLayer[] only)
    {
        string folder = Folder() + "/Ground/Stones";
        StoneShapes[] shapes = !AssetDatabase.IsValidFolder(folder) ? new StoneShapes[0] : AssetDatabase.FindAssets("t:" + nameof(StoneShapes), new[] { folder })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p, System.StringComparer.Ordinal).Select(AssetDatabase.LoadAssetAtPath<StoneShapes>).Where(s => s != null).ToArray();
        Material material = Load<Material>("Ground/Materials/Painted_Stones.mat");
        if (shapes.Length == 0 || material == null)
            return 0;
        foreach (Terrain t in terrains)
        {
            if (t.TryGetComponent(out PaintedStones has))
            {
                StoneShapes[] missing = shapes.Where(s => !has.Stones.Contains(s) && (only == null || only.Contains(s.Ground))).ToArray();
                if (missing.Length == 0)
                    continue;
                Undo.RecordObject(has, "Painted Stones");
                has.Use(has.Stones.Where(s => s != null).Concat(missing).ToArray(), material);
                EditorUtility.SetDirty(has);
                continue;
            }
            Undo.AddComponent<PaintedStones>(t.gameObject).Use(shapes, material);
            EditorUtility.SetDirty(t.gameObject);
        }
        return shapes.Length;
    }

    [MenuItem(SMMenu.PaintedTerrain + "Check The URP Settings For The Water", false, SMMenu.Order.PaintedTerrain + 40)]
    private static void CheckUrp()
    {
        if (!WaterUrpSettings.Ask())
            EditorUtility.DisplayDialog("Water", "Everything the water needs is switched on.", "OK");
    }

    [MenuItem(SMMenu.Help + "Painted Terrain", false, SMMenu.Order.Help + 65)]
    private static void Help()
    {
        var readme = Load<TextAsset>("README.md");
        if (readme == null)
            EditorUtility.DisplayDialog("Painted Terrain", "README.md was not found in " + Folder() + ".", "OK");
        else
            EditorUtility.OpenWithDefaultApp(AssetDatabase.GetAssetPath(readme));
    }
}
