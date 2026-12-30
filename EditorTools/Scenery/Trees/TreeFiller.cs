#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Plants whole woods at once: on a Terrain, where its texture layers, heights and slopes ask for trees; and what is done to
/// a whole field.
/// </summary>
public static class TreeFiller
{
    /// <summary>Fills a Terrain up to the spacing of the settings. Returns how many trees were planted.</summary>
    public static int Fill(TreeField field, GrassFiller.Area area, TreePaintSettings settings, List<TreeSeed> seeds, out bool stopped)
    {
        stopped = false;
        Terrain terrain = area.Terrain;
        TerrainData data = terrain.terrainData;
        var collider = terrain.GetComponent<TerrainCollider>();
        if (collider == null) throw new InvalidOperationException(terrain.name + " has no Terrain Collider: the painter finds the ground with it.");
        GrassSpace space = TreeEditSession.SpaceOf(field);
        Vector3 origin = terrain.GetPosition(), size = data.size;
        float[,,] layers = area.Layers != null ? data.GetAlphamaps(0, 0, data.alphamapWidth, data.alphamapHeight) : null;
        GrassSurface surface = TreeEditSession.SurfaceOf(field);
        surface.Only = collider;
        surface.MaxSlope = settings.maxSlope;
        surface.Headroom = settings.headroom;

        float Share(float x, float z)
        {
            Vector3 at = space.ToWorld.MultiplyPoint3x4(new Vector3(x, 0f, z));
            float u = (at.x - origin.x) / size.x, v = (at.z - origin.z) / size.z;
            if (!(u >= 0f && u <= 1f && v >= 0f && v <= 1f)) return 0f;
            return layers != null ? GrassFiller.Cover(layers, area.Layers, u, v) : 1f;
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

        const float tile = 64f;
        const string name = "Fill with Trees";
        var session = new TreeEditSession(field, name);
        int planted = 0, wide = Mathf.Max(1, Mathf.CeilToInt((max.x - min.x) / tile)), deep = Mathf.Max(1, Mathf.CeilToInt((max.y - min.y) / tile));
        try
        {
            settings.SetUp(session.Grove, seeds, space.Scale);
            for (int i = 0; i < wide * deep && !stopped; i++)
            {
                stopped = EditorUtility.DisplayCancelableProgressBar(name, field.name, i / (float)(wide * deep));
                float x = min.x + i % wide * tile, z = min.y + i / wide * tile;
                if (!stopped) planted += session.Grove.Plant(x, z, Mathf.Min(max.x, x + tile), Mathf.Min(max.y, z + tile), Share, Ground);
            }
            if (planted > 0) session.Apply();
        }
        finally
        {
            End(session);
        }
        return planted;
    }

    /// <summary>
    /// Puts every tree of a field back on the ground, after that was changed. Returns how many moved. The trees of a Terrain
    /// go to that Terrain; others look for the ground near the place where they stood, then higher up.
    /// </summary>
    public static int Settle(TreeField field, float sink)
    {
        var terrain = field.GetComponentInParent<Terrain>();
        GrassSurface surface = TreeEditSession.SurfaceOf(field);
        surface.Only = terrain != null ? terrain.GetComponent<TerrainCollider>() : null;
        surface.MaxSlope = 90f;
        surface.Headroom = 0f;
        var session = new TreeEditSession(field, "Put Trees on the Ground");
        session.Grove.Sink = sink;
        int moved = 0;
        for (int t = 0; t < session.Grove.Trees.Count; t++)
        {
            PlacedTree tree = session.Grove.Trees[t];
            surface.Top = tree.y + 2f;
            if (!surface.Find(tree.x, tree.z, out float _, out float _, out float _)) surface.Top = tree.y + 100f;
            if (session.Grove.Settle(t, surface.Find)) moved++;
        }
        if (moved > 0) session.Apply();
        End(session);
        return moved;
    }

    /// <summary>Takes all trees of these kinds out of a field. Returns how many.</summary>
    public static int Clear(TreeField field, ICollection<int> kinds)
    {
        var session = new TreeEditSession(field, "Clear Trees");
        int gone = session.Grove.RemoveAll(tree => kinds.Contains(tree.kind));
        if (gone > 0) session.Apply();
        End(session);
        return gone;
    }

    private static void End(TreeEditSession session)
    {
        session.Finish();
        EditorUtility.ClearProgressBar();
        AssetDatabase.SaveAssetIfDirty(session.Field.Data);
    }
}
#endif
