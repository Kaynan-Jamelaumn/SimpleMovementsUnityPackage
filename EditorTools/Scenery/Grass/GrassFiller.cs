#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Paints whole areas at once: a Terrain, where its texture layers, heights and slopes ask for grass; and what is done to a
/// whole field.
/// </summary>
public static class GrassFiller
{
    /// <summary>Where on a Terrain grass grows.</summary>
    public sealed class Area
    {
        public Terrain Terrain;
        /// <summary>Texture layers with grass (null: everywhere). Where a layer fades out, so does the grass.</summary>
        public bool[] Layers;
        /// <summary>Heights in the world, metres.</summary>
        public float Lowest = float.NegativeInfinity, Highest = float.PositiveInfinity;
    }

    /// <summary>Fills a Terrain up to the density of the settings. Returns how many tufts were planted.</summary>
    public static int Fill(GrassField field, Area area, GrassPaintSettings settings, List<GrassSeed> seeds, out bool stopped)
    {
        stopped = false;
        Terrain terrain = area.Terrain;
        TerrainData data = terrain.terrainData;
        var collider = terrain.GetComponent<TerrainCollider>();
        if (collider == null) throw new InvalidOperationException(terrain.name + " has no Terrain Collider: the painter finds the ground with it.");
        var space = new GrassSpace(field);
        Vector3 origin = terrain.GetPosition(), size = data.size;
        float[,,] layers = area.Layers != null ? data.GetAlphamaps(0, 0, data.alphamapWidth, data.alphamapHeight) : null;
        var surface = new GrassSurface(field) { Only = collider, MaxSlope = settings.maxSlope, Headroom = settings.headroom };

        float Share(float x, float z)
        {
            Vector3 at = space.ToWorld.MultiplyPoint3x4(new Vector3(x, 0f, z));
            float u = (at.x - origin.x) / size.x, v = (at.z - origin.z) / size.z;
            if (!(u >= 0f && u <= 1f && v >= 0f && v <= 1f)) return 0f;
            return layers != null ? Cover(layers, area.Layers, u, v) : 1f;
        }

        bool Ground(float x, float z, out float y, out float normalX, out float normalZ)
        {
            if (!surface.Find(x, z, out y, out normalX, out normalZ)) return false;
            float high = space.ToWorld.MultiplyPoint3x4(new Vector3(x, y, z)).y;
            return high >= area.Lowest && high <= area.Highest;
        }

        // The Terrain's square as the field sees it.
        Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
        for (int i = 0; i < 4; i++)
        {
            Vector3 corner = space.ToField.MultiplyPoint3x4(origin + new Vector3((i & 1) * size.x, 0f, (i >> 1) * size.z));
            min = Vector2.Min(min, new Vector2(corner.x, corner.z));
            max = Vector2.Max(max, new Vector2(corner.x, corner.z));
        }

        var planter = new GrassPlanter();
        settings.SetUp(planter, seeds, space.Scale);
        int planted = 0;
        InTiles(field, "Fill with Grass", min, max, (session, x, z) => planted += planter.Rectangle(session.Canvas,
            Mathf.Max(min.x, x * GrassTile.Size), Mathf.Max(min.y, z * GrassTile.Size),
            Mathf.Min(max.x, (x + 1) * GrassTile.Size), Mathf.Min(max.y, (z + 1) * GrassTile.Size), Share, Ground), ref stopped);
        return planted;
    }

    /// <summary>How much of the chosen layers lies at a place of a Terrain (u, v: 0..1), read between the pixels.</summary>
    internal static float Cover(float[,,] maps, bool[] chosen, float u, float v)
    {
        int high = maps.GetLength(0), wide = maps.GetLength(1), count = Mathf.Min(maps.GetLength(2), chosen.Length);
        float x = u * (wide - 1), y = v * (high - 1);
        int x0 = Mathf.Min((int)x, wide - 1), y0 = Mathf.Min((int)y, high - 1), x1 = Mathf.Min(x0 + 1, wide - 1), y1 = Mathf.Min(y0 + 1, high - 1);
        float fx = x - x0, fy = y - y0, sum = 0f;
        for (int l = 0; l < count; l++)
            if (chosen[l])
                sum += Mathf.Lerp(Mathf.Lerp(maps[y0, x0, l], maps[y0, x1, l], fx), Mathf.Lerp(maps[y1, x0, l], maps[y1, x1, l], fx), fy);
        return Mathf.Clamp01(sum);
    }

    /// <summary>
    /// Puts every tuft of a field back on the ground, after that was changed. Returns how many moved. The grass of a Terrain
    /// goes to that Terrain; other grass looks for the ground near the place where it stood, then higher up.
    /// </summary>
    public static int Settle(GrassField field, out bool stopped)
    {
        stopped = false;
        var terrain = field.GetComponentInParent<Terrain>();
        var surface = new GrassSurface(field) { Only = terrain != null ? terrain.GetComponent<TerrainCollider>() : null, MaxSlope = 90f, Headroom = 0f };
        int moved = 0;
        if (!Extent(field, out Vector2 min, out Vector2 max)) return 0;
        InTiles(field, "Put Grass on the Ground", min, max, (session, x, z) => moved += session.Canvas.EditTile(x, z, (ref GrassTuft tuft, int _) =>
        {
            float old = tuft.Y;
            surface.Top = old + 2f;
            GrassChange done = GrassBrush.Settle(ref tuft, surface.Find);
            if (done != GrassChange.Keep || surface.Find(tuft.X, tuft.Z, out float _, out float _, out float _)) return done;
            surface.Top = old + 50f;
            return GrassBrush.Settle(ref tuft, surface.Find);
        }), ref stopped);
        return moved;
    }

    /// <summary>Takes all tufts of these kinds out of a field (null: every kind). Returns how many.</summary>
    public static int Clear(GrassField field, ICollection<int> kinds, out bool stopped)
    {
        stopped = false;
        int gone = 0;
        if (!Extent(field, out Vector2 min, out Vector2 max)) return 0;
        InTiles(field, "Clear Grass", min, max, (session, x, z) => gone += session.Canvas.EditTile(x, z, (ref GrassTuft _, int type) =>
            kinds == null || kinds.Contains(type) ? GrassChange.Remove : GrassChange.Keep), ref stopped);
        return gone;
    }

    /// <summary>The square of all tiles with grass.</summary>
    private static bool Extent(GrassField field, out Vector2 min, out Vector2 max)
    {
        min = Vector2.positiveInfinity;
        max = Vector2.negativeInfinity;
        foreach (GrassTileData tile in field.Data.Tiles)
        {
            if (tile == null || tile.Count == 0) continue;
            min = Vector2.Min(min, new Vector2(tile.X, tile.Z) * GrassTile.Size);
            max = Vector2.Max(max, new Vector2(tile.X + 0.5f, tile.Z + 0.5f) * GrassTile.Size);
        }
        return max.x > min.x;
    }

    private delegate void Work(GrassEditSession session, int x, int z);

    /// <summary>One undoable change of a whole area, tile by tile, with a progress bar that can stop it.</summary>
    private static void InTiles(GrassField field, string name, Vector2 min, Vector2 max, Work work, ref bool stopped)
    {
        var session = new GrassEditSession(field.Data, name);
        int tx0 = GrassTile.TileOf(min.x), tx1 = GrassTile.TileOf(max.x), tz0 = GrassTile.TileOf(min.y), tz1 = GrassTile.TileOf(max.y);
        int total = (tx1 - tx0 + 1) * (tz1 - tz0 + 1), at = 0;
        try
        {
            for (int tz = tz0; tz <= tz1 && !stopped; tz++)
                for (int tx = tx0; tx <= tx1 && !stopped; tx++)
                {
                    stopped = EditorUtility.DisplayCancelableProgressBar(name, field.name, at++ / (float)total);
                    if (stopped) break;
                    work(session, tx, tz);
                    session.Apply();
                    session.Canvas.Close();
                }
        }
        finally
        {
            session.Finish();
            EditorUtility.ClearProgressBar();
            AssetDatabase.SaveAssetIfDirty(field.Data);
            EditorSceneManager.MarkSceneDirty(field.gameObject.scene);
        }
    }
}
#endif
