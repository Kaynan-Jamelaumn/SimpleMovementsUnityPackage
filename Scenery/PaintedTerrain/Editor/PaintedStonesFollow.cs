using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Keeps the 3D stones on the painted ground: they are made again right after a brush stroke, and after an undo.</summary>
[InitializeOnLoad]
internal static class PaintedStonesFollow
{
    // What a brush changes is on the graphics card only until the stroke ends.
    private static readonly Dictionary<Terrain, Rect> changed = new Dictionary<Terrain, Rect>();
    private static double when;
    private static bool waiting;

    static PaintedStonesFollow()
    {
        TerrainCallbacks.heightmapChanged += Sculpted;
        TerrainCallbacks.textureChanged += Painted;
        Undo.undoRedoPerformed += Undone;
    }

    private static void Sculpted(Terrain terrain, RectInt area, bool synced)
    {
        if (!synced && Has(terrain))
            Wait(terrain, PaintedStones.Metres(terrain.terrainData, area, terrain.terrainData.heightmapResolution - 1));
    }

    private static void Painted(Terrain terrain, string texture, RectInt area, bool synced)
    {
        if (!synced && Has(terrain))
            Wait(terrain, PaintedStones.Metres(terrain.terrainData, area, texture == TerrainData.AlphamapTextureName ? terrain.terrainData.alphamapResolution - 1 : terrain.terrainData.holesResolution));
    }

    private static bool Has(Terrain terrain) => !Application.isPlaying && terrain != null && terrain.terrainData != null && terrain.TryGetComponent(out PaintedStones _);

    private static void Wait(Terrain terrain, Rect area)
    {
        if (changed.TryGetValue(terrain, out Rect before))
            area = Rect.MinMaxRect(Mathf.Min(area.xMin, before.xMin), Mathf.Min(area.yMin, before.yMin), Mathf.Max(area.xMax, before.xMax), Mathf.Max(area.yMax, before.yMax));
        changed[terrain] = area;
        when = EditorApplication.timeSinceStartup + 0.15;
        if (waiting)
            return;
        waiting = true;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        double now = EditorApplication.timeSinceStartup;
        if (now < when || (GUIUtility.hotControl != 0 && now < when + 1.0)) // not in the middle of a stroke
            return;
        waiting = false;
        EditorApplication.update -= Tick;
        var ready = new List<KeyValuePair<Terrain, Rect>>(changed);
        changed.Clear();
        foreach (KeyValuePair<Terrain, Rect> entry in ready)
        {
            if (!Has(entry.Key))
                continue;
            entry.Key.terrainData.SyncHeightmap();
            entry.Key.terrainData.SyncTexture(TerrainData.AlphamapTextureName);
            entry.Key.GetComponent<PaintedStones>().Refresh(entry.Value);
        }
        SceneView.RepaintAll();
    }

    /// <summary>Unity does not say what an undo changed.</summary>
    private static void Undone()
    {
        if (Application.isPlaying)
            return;
        foreach (PaintedStones stones in PaintedStones.All)
            if (stones != null)
                stones.Refresh();
    }
}
