#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

// TerrainGeneratorEditor: how much of the world each biome gets, measured, and a button that gives each its part (see BiomeBalance and TerrainGeneratorEditor.cs).
public partial class TerrainGeneratorEditor
{
    private Dictionary<Biome, float> biomeShares;

    /// <summary>The shares as bars, when they have been measured.</summary>
    private void DrawBiomeShares(TerrainGenerator generator)
    {
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Measure Shares", "Looks at some four thousand places within 9 km of the start, and shows how much of the land and of the sea each biome gets there.")))
            Measure(() => biomeShares = BiomeBalance.Shares(generator));
        if (GUILayout.Button(new GUIContent("Give Every Biome Its Part", "Changes the Weight of every biome until all of them get about as much of the land (or the sea) as the others. Most of a world has a medium climate: without " +
                "weights a hot, dry desert or a very wet swamp hardly ever turns up in it. Turns on Use Weighted Biome. Undo brings the old weights back.")) &&
            EditorUtility.DisplayDialog("Balance Biomes", "Change the Weight of every biome so that each gets about as much of the world as the others?\n\nThe world changes: other biomes will be in most places. Undo brings the old weights back.", "Balance", "Cancel"))
            Measure(() =>
            {
                BiomeMaker.Set(generator, so => so.FindProperty("useWeightedBiome").boolValue = true);
                biomeShares = BiomeBalance.Balance(generator, generator.BiomeDefinitions.Where(d => d?.BiomePrefab != null).Select(d => d.BiomePrefab).Distinct().ToDictionary(b => b, PartOf),
                    part => !EditorUtility.DisplayCancelableProgressBar("Balance Biomes", "Measuring the world", part));
                settingsChangedByButton = true;
            });
        EditorGUILayout.EndHorizontal();
        if (biomeShares == null)
            return;
        foreach (IGrouping<BiomePlacement, KeyValuePair<Biome, float>> group in biomeShares.Where(b => b.Key != null).GroupBy(b => b.Key.placement).OrderBy(g => g.Key))
        {
            EditorGUILayout.LabelField(group.Key == BiomePlacement.Ocean ? "Of the sea" : "Of the land", EditorStyles.miniBoldLabel);
            float most = Mathf.Max(0.01f, group.Max(b => b.Value));
            foreach (KeyValuePair<Biome, float> b in group.OrderByDescending(b => b.Value))
            {
                Rect r = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect(false, 16f));
                float name = Mathf.Min(140f, r.width * 0.36f);
                GUI.Label(new Rect(r.x, r.y, name, r.height), b.Key.name, SMEditorGUI.RowName);
                SMEditorGUI.Bar(new Rect(r.x + name + 4f, r.y + 1f, r.width - name - 4f, 14f), b.Value / most, SMEditorGUI.Percent(b.Value), b.Value < 0.015f ? SMEditorGUI.Warn : SMEditorGUI.Good,
                    $"Weight {b.Key.weight:0.###}." + (b.Value < 0.015f ? " Hardly any of it: raise its Weight, or press Give Every Biome Its Part." : ""));
            }
        }
    }

    /// <summary>A ready-made biome says how large its part is to be; any other counts as one.</summary>
    private static float PartOf(Biome biome) => BiomeLibrary.Named(biome.name)?.Part ?? 1f;

    private static void Measure(System.Action work)
    {
        try
        {
            work();
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }
}
#endif
