using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Keeps the water in its holes up to date in the Editor: fills them again a moment after the terrain was sculpted there, and after
/// an undo that changed the ground or the water.
/// </summary>
[InitializeOnLoad]
internal static class WaterFollowsGround
{
    private static readonly HashSet<WaterBasin> due = new HashSet<WaterBasin>();
    private static readonly HashSet<TerrainData> notRead = new HashSet<TerrainData>(); // new heights still on the graphics card
    private static double when;
    private static bool waiting, undone;

    /// <summary>Water was filled again (true: because the ground changed): the Inspector looks again too.</summary>
    internal static event System.Action<bool> Filled;

    static WaterFollowsGround()
    {
        TerrainCallbacks.heightmapChanged += Sculpted;
        Undo.undoRedoPerformed += Undone;
    }

    private static void Sculpted(Terrain terrain, RectInt area, bool synced)
    {
        if (Application.isPlaying || WaterBasin.All.Count == 0 || terrain == null || terrain.terrainData == null)
            return;
        TerrainData data = terrain.terrainData;
        Vector3 corner = terrain.transform.position, size = data.size;
        float step = Mathf.Max(1, data.heightmapResolution - 1);
        var changed = Rect.MinMaxRect(corner.x + area.xMin / step * size.x, corner.z + area.yMin / step * size.z,
            corner.x + area.xMax / step * size.x, corner.z + area.yMax / step * size.z);
        foreach (WaterBasin water in WaterBasin.All)
            if (water != null && Reach(water).Overlaps(changed))
            {
                due.Add(water);
                if (!synced)
                    notRead.Add(data);
            }
        Wait();
    }

    /// <summary>The land around a body of water whose changes matter to it.</summary>
    private static Rect Reach(WaterBasin water)
    {
        Vector3 p = water.transform.position;
        WaterShape s = water.Shape;
        const float more = 6f;
        if (s == null)
            return new Rect(p.x - more, p.z - more, more * 2f, more * 2f);
        return Rect.MinMaxRect(p.x + s.OriginX - more, p.z + s.OriginZ - more, p.x + s.OriginX + s.Width * s.Cell + more, p.z + s.OriginZ + s.Length * s.Cell + more);
    }

    private static void Undone()
    {
        if (Application.isPlaying || WaterBasin.All.Count == 0)
            return;
        undone = true;
        Wait();
    }

    private static void Wait()
    {
        if (due.Count == 0 && !undone)
            return;
        when = EditorApplication.timeSinceStartup + 0.25;
        if (waiting)
            return;
        waiting = true;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        double now = EditorApplication.timeSinceStartup;
        if (now < when || (GUIUtility.hotControl != 0 && now < when + 1.0)) // not in the middle of a brush stroke
            return;
        waiting = false;
        EditorApplication.update -= Tick;

        // While the brush is down, the new heights are only on the graphics card.
        TerrainData[] sculpted = notRead.ToArray();
        notRead.Clear();
        foreach (TerrainData data in sculpted)
            if (data != null)
                data.SyncHeightmap();
        if (undone)
        {
            undone = false;
            foreach (WaterBasin water in WaterBasin.All)
                if (water != null && (water.Moved || Selection.Contains(water.gameObject) || !Fits(water))) // selected: one of its settings may be undone
                    due.Add(water);
        }
        WaterBasin[] fill = due.ToArray();
        due.Clear();
        foreach (WaterBasin water in fill)
            if (water != null)
                Fill(water, true);
    }

    /// <summary>The terrain under the water, and beside it, is still the one it was filled on. (Unity does not say when an undo changes it.)</summary>
    private static bool Fits(WaterBasin water)
    {
        WaterShape s = water.Shape;
        if (s == null)
            return false;
        if (water.Ground.Any(c => c != null))
            return true; // not a terrain
        const float exact = 0.03f;
        var ground = new WaterGround(null);
        Vector3 p = water.transform.position;
        for (int z = 1; z < s.Length - 1; z++)
            for (int x = 1; x < s.Width - 1; x++)
            {
                float depth = s.DepthOf(x, z);
                bool wet = depth > 0f;
                if (!wet && s.DepthOf(x - 1, z) <= 0f && s.DepthOf(x + 1, z) <= 0f && s.DepthOf(x, z - 1) <= 0f && s.DepthOf(x, z + 1) <= 0f)
                    continue; // land, and not at the shore
                float now = p.y - ground.HeightAt(p.x + s.OriginX + x * s.Cell, p.z + s.OriginZ + z * s.Cell);
                if (wet ? Mathf.Abs(now - depth) > exact : now > exact) // not true where there is no ground: a terrain that is switched off changes nothing
                    return false;
            }
        return true;
    }

    /// <summary>Fills it again and marks its scene as changed.</summary>
    internal static void Fill(WaterBasin water, bool groundChanged = false)
    {
        water.Refill();
        if (!Application.isPlaying)
        {
            EditorUtility.SetDirty(water);
            PrefabUtility.RecordPrefabInstancePropertyModifications(water);
            if (water.TryGetComponent(out BoxCollider box))
                PrefabUtility.RecordPrefabInstancePropertyModifications(box);
            if (water.gameObject.scene.IsValid())
                EditorSceneManager.MarkSceneDirty(water.gameObject.scene);
        }
        Filled?.Invoke(groundChanged);
        SceneView.RepaintAll();
    }
}
