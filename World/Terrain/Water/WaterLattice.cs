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
    /// <summary>Is the square beyond this corner cut in two the other way (see <see cref="MeshGenerator.CutOtherWay(float, float, float, float, float)"/>)?</summary>
    public readonly bool[] OtherWay;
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
        OtherWay = new bool[Side * Side];
    }

    /// <summary>Notes how the terrain's squares are cut, those of the strip too. <paramref name="padding"/>: cells of <paramref name="heights"/> before the chunk's first one.</summary>
    internal void NoteCuts(float[,] heights, int padding)
    {
        for (int y = -Ring; y < Squares + Ring; y++)
            for (int x = -Ring; x < Squares + Ring; x++)
                OtherWay[Index(x, y)] = MeshGenerator.CutOtherWay(heights, x * Step + padding, y * Step + padding, Step);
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

    /// <summary>
    /// The dry corners of the strip that touch water get the level of that water, as those of the chunks have it in their maps. (The outermost
    /// ones don't know all they touch.)
    /// </summary>
    internal void LevelShores()
    {
        for (int y = 1; y < Side - 1; y++)
            for (int x = 1; x < Side - 1; x++)
            {
                int i = y * Side + x;
                if (Type[i] != WaterBodyType.None)
                    continue;
                float highest = float.NegativeInfinity;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int k = i + dy * Side + dx;
                        if (Type[k] != WaterBodyType.None)
                            highest = Mathf.Max(highest, Water[k]);
                    }
                if (highest == float.NegativeInfinity || Water[i] <= highest)
                    continue;
                // (Water is the lower one of the nearby water's level and the ground.)
                Depth[i] = Mathf.Min(0f, Depth[i] + highest - Water[i]);
                Water[i] = highest;
            }
    }

    /// <summary>The corners of a chunk alone, without what lies around it.</summary>
    public static WaterLattice Of(float[,] heights, WaterMapData map, int step)
    {
        step = Mathf.Max(1, step);
        var lattice = new WaterLattice(step, (map.Size - 2) / step, 0);
        lattice.Fill(heights, 0, map);
        lattice.NoteCuts(heights, 0);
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
