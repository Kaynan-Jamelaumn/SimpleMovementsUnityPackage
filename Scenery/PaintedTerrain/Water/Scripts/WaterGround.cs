using UnityEngine;

/// <summary>
/// The height of the ground a hole was dug in: the Unity terrains of the scene, or meshes with colliders. What
/// <see cref="HoleFill"/> pours its water on.
/// </summary>
public sealed class WaterGround
{
    private struct Tile
    {
        public Terrain Terrain;
        public Vector3 Corner, Size;
    }

    private readonly Tile[] tiles;
    private readonly Collider[] colliders;
    private readonly float top, height;
    private int last;

    /// <param name="colliders">The ground's own colliders when it is not a Unity terrain. Empty = the scene's terrains.</param>
    public WaterGround(Collider[] colliders)
    {
        var meshes = new System.Collections.Generic.List<Collider>();
        float low = float.PositiveInfinity;
        top = float.NegativeInfinity;
        if (colliders != null)
            foreach (Collider c in colliders)
                if (c != null && !(c is TerrainCollider))
                {
                    meshes.Add(c);
                    low = Mathf.Min(low, c.bounds.min.y);
                    top = Mathf.Max(top, c.bounds.max.y);
                }
        if (meshes.Count > 0)
        {
            this.colliders = meshes.ToArray();
            top += 1f;
            height = top - low + 1f;
            return;
        }
        Terrain[] terrains = Terrain.activeTerrains;
        var found = new System.Collections.Generic.List<Tile>();
        foreach (Terrain t in terrains)
            if (t != null && t.terrainData != null)
                found.Add(new Tile { Terrain = t, Corner = t.transform.position, Size = t.terrainData.size });
        tiles = found.ToArray();
    }

    /// <summary>World height of the ground at a world x, z; NaN where there is none.</summary>
    public float HeightAt(float x, float z)
    {
        if (colliders != null)
        {
            float best = float.NaN;
            var ray = new Ray(new Vector3(x, top, z), Vector3.down);
            foreach (Collider c in colliders)
                if (c.Raycast(ray, out RaycastHit hit, height) && !(hit.point.y <= best))
                    best = hit.point.y;
            return best;
        }
        // Neighbouring points are nearly always on the same terrain.
        for (int i = 0; i < tiles.Length; i++)
        {
            int k = (last + i) % tiles.Length;
            Tile t = tiles[k];
            float dx = x - t.Corner.x, dz = z - t.Corner.z;
            if (dx < 0f || dz < 0f || dx > t.Size.x || dz > t.Size.z)
                continue;
            last = k;
            return t.Corner.y + t.Terrain.SampleHeight(new Vector3(x, 0f, z));
        }
        return float.NaN;
    }
}
