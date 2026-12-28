using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>Lists all painted grounds with a picture: tick the ones a terrain should get, and press Add.</summary>
public class PaintedGroundWindow : EditorWindow
{
    private const float RowHeight = 44f;

    [SerializeField] private List<TerrainLayer> ticked = new List<TerrainLayer>();
    [SerializeField] private Vector2 scroll;
    [SerializeField] private string result = "";
    private TerrainLayer[] all = new TerrainLayer[0];

    public static void Open()
    {
        var window = GetWindow<PaintedGroundWindow>(true, "Painted Grounds");
        window.minSize = new Vector2(340f, 420f);
        window.result = "";
        window.Find();
        // Grounds that are selected in the Project window are ticked already.
        window.ticked = Selection.GetFiltered<TerrainLayer>(SelectionMode.Assets).Where(l => window.all.Contains(l)).ToList();
        window.Show();
    }

    private void OnEnable() => Find();
    private void OnProjectChange() { Find(); Repaint(); }
    private void OnSelectionChange() => Repaint();
    private void OnHierarchyChange() => Repaint();

    private void Find()
    {
        all = PaintedTerrainMenu.AllGrounds();
        ticked.RemoveAll(l => l == null);
    }

    private void OnGUI()
    {
        Terrain[] terrains = PaintedTerrainMenu.SelectedOrAllTerrains();
        if (all.Length == 0)
        {
            EditorGUILayout.HelpBox("No grounds were found in " + PaintedTerrainMenu.Folder() + "/Ground/Layers. Copy the whole PaintedTerrain folder into the project.", MessageType.Warning);
            return;
        }
        if (terrains.Length == 0)
            EditorGUILayout.HelpBox("There is no terrain in the open scenes. Make one with GameObject ▸ 3D Object ▸ Terrain.", MessageType.Warning);
        else
            EditorGUILayout.HelpBox("Tick the grounds you want and press Add. They go to: " + string.Join(", ", terrains.Take(4).Select(t => t.name)) +
                (terrains.Length > 4 ? " and " + (terrains.Length - 4) + " more" : "") + ". What is painted already stays.", MessageType.Info);

        scroll = EditorGUILayout.BeginScrollView(scroll);
        foreach (TerrainLayer layer in all)
            Row(layer, terrains);
        EditorGUILayout.EndScrollView();

        TerrainLayer[] add = ticked.Where(l => l != null && !OnAll(l, terrains)).ToArray();
        int most = terrains.Length == 0 ? 0 : terrains.Max(t => t.terrainData.terrainLayers.Union(add).Count());
        if (most > 4)
            EditorGUILayout.HelpBox("That makes " + most + " grounds on one terrain. Fine for testing; with 4 or fewer they meet more nicely and draw faster.", MessageType.None);
        if (result.Length > 0)
            EditorGUILayout.HelpBox(result, MessageType.Info);
        using (new EditorGUI.DisabledScope(add.Length == 0 || terrains.Length == 0 || Application.isPlaying))
            if (GUILayout.Button(add.Length == 0 ? "Add" : "Add " + add.Length + (add.Length == 1 ? " Ground" : " Grounds"), GUILayout.Height(32f)))
            {
                result = PaintedTerrainMenu.Add(terrains, add);
                ticked.Clear();
            }
        EditorGUILayout.Space();
    }

    private void Row(TerrainLayer layer, Terrain[] terrains)
    {
        Rect row = EditorGUILayout.GetControlRect(false, RowHeight);
        var picture = new Rect(row.x, row.y + 2f, RowHeight - 4f, RowHeight - 4f);
        if (layer.diffuseTexture != null)
            EditorGUI.DrawPreviewTexture(picture, layer.diffuseTexture);
        var name = new Rect(picture.xMax + 8f, row.y, row.xMax - picture.xMax - 8f, row.height);
        if (OnAll(layer, terrains))
        {
            using (new EditorGUI.DisabledScope(true))
                EditorGUI.ToggleLeft(name, layer.name + "   (on the terrain)", true);
            return;
        }
        bool was = ticked.Contains(layer), now = EditorGUI.ToggleLeft(name, layer.name, was);
        if (now && !was)
            ticked.Add(layer);
        else if (was && !now)
            ticked.Remove(layer);
    }

    private static bool OnAll(TerrainLayer layer, Terrain[] terrains) => terrains.Length > 0 && terrains.All(t => t.terrainData.terrainLayers.Contains(layer));
}
