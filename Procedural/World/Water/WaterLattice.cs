using System;
using UnityEngine;

/// <summary>
/// Water and ground at the corners of a chunk's mesh squares, and of a strip of squares around the chunk: what
/// <see cref="WaterMeshBuilder"/> needs to make a surface that fits those of the neighbouring chunks (where the shore is just beyond the
/// border, where another kind of water begins). Corners are counted in squares from the chunk's corner; those of the strip
/// before it are negative.
/// </summary>
public sealed class WaterLattice
{
    /// <summary>Cells between two corners: the terrain mesh's vertex spacing.</summary>
    public readonly int Step;
    /// <summary>Squares along a side of the chunk, and of the strip around it.</summary>
    public readonly int Squares, Ring;
    /// <summary>Corners along a side, with the strip.</summary>
    public readonly int Side;
    /// <summary>Height of the water mesh at every corner: the surface, or at a dry one the lower of the nearby water's level and the ground.</summary>
    public readonly float[] Water;
    /// <summary>How deep the ground is below that; 0 or less = dry.</summary>
    public readonly float[] Depth;
    /// <summary>The kind of water at every corner.</summary>
    public readonly WaterBodyType[] Type;
    /// <summary>Lakes and ponds that reach into it.</summary>
    public LakeFeature[] Lakes = Array.Empty<LakeFeature>();

    public WaterLattice(int step, int squares, int ring)
    {
        Step = Mathf.Max(1, step);
        Squares = squares;
        Ring = ring;
        Side = squares + 2 * ring + 1;
        Water = new float[Side * Side];
        Depth = new float[Side * Side];
        Type = new WaterBodyType[Side * Side];
    }

    /// <summary>Number of a corner in the arrays.</summary>
    public int Index(int x, int y) => (y + Ring) * Side + x + Ring;

    /// <summary>Notes a corner: its ground, its kind of water, the water's surface, and at a dry one the level of water nearby (NaN = none).</summary>
    public void Set(int x, int y, float ground, WaterBodyType type, float surface, float shoreLevel)
    {
        int i = Index(x, y);
        float water = type != WaterBodyType.None ? surface : float.IsNaN(shoreLevel) ? ground : Mathf.Min(shoreLevel, ground);
        Water[i] = water;
        // A dry corner never lies under water, a wet one always does: the shore runs between them.
        Depth[i] = type != WaterBodyType.None ? Mathf.Max(1e-4f, water - ground) : Mathf.Min(0f, water - ground);
        Type[i] = type;
    }

    /// <summary>The corners of a chunk alone, without what lies around it.</summary>
    public static WaterLattice Of(float[,] heights, WaterMapData map, int step)
    {
        step = Mathf.Max(1, step);
        var lattice = new WaterLattice(step, (map.Size - 2) / step, 0);
        lattice.Fill(heights, 0, map);
        return lattice;
    }

    /// <summary>Notes the corners inside the chunk. <paramref name="padding"/>: cells of <paramref name="heights"/> before the chunk's first one.</summary>
    internal void Fill(float[,] heights, int padding, WaterMapData map)
    {
        for (int y = 0; y <= Squares; y++)
            for (int x = 0; x <= Squares; x++)
            {
                int cx = x * Step, cy = y * Step;
                Set(x, y, heights[cx + padding, cy + padding], map.Type[cx, cy], map.Surface[cx, cy], map.ShoreLevel[cx, cy]);
            }
    }
}
