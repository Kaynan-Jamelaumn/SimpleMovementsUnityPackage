using UnityEngine;

/// <summary>
/// One river: a polyline plus, per point, its water surface, channel bed, channel half-width and
/// valley half-width. The surface never rises downstream.
/// </summary>
public sealed class RiverPath
{
    public Vector2[] Points;
    public float[] Surface;
    public float[] Bed;
    public float[] HalfWidth;
    public float[] ValleyHalfWidth;
    public Vector2 BoundsMin;
    public Vector2 BoundsMax;
    /// <summary>What it flows into: the ocean, a lake, or another river.</summary>
    public WaterBodyType MouthType;
    /// <summary>The lake it ends in that is there because of it, if any (lakes of the lake grid are not meant).</summary>
    public LakeFeature TerminalLake;
    /// <summary>The lake this river is the outlet of, if any.</summary>
    public LakeFeature SourceLake;
    public float Length;
    /// <summary>Waterfalls along this river (empty when none) - lip position and the water level above and below.</summary>
    public RiverFall[] Falls = new RiverFall[0];
    /// <summary>Stable per-river number (from its source cell).</summary>
    public int Rank;
    /// <summary>The river this one flows into, if it ends at a junction (see <see cref="RiverGenerator"/> junctions).</summary>
    public RiverPath JoinsRiver;

    // The traced river that it was made from, and how steep the valley's sides are at every point (rise per unit).
    internal RiverCourse Course;
    internal float[] ValleySlope;
    // The river it ends in, or in whose lake it ends: without that one, it would end on dry land.
    internal RiverPath EndsIn;
    // It begins where another river flows into it: that one is its upper course.
    internal bool GoesOn;
    internal RiverCourse Upper;

    public bool Intersects(Vector2 min, Vector2 max)
    {
        return BoundsMax.x >= min.x && BoundsMin.x <= max.x && BoundsMax.y >= min.y && BoundsMin.y <= max.y;
    }
}

/// <summary>One waterfall drop on a river.</summary>
public struct RiverFall
{
    /// <summary>Where the water goes over the lip.</summary>
    public Vector2 Position;
    /// <summary>Direction the river flows over the lip (unit length).</summary>
    public Vector2 Direction;
    /// <summary>Water level above and below the drop.</summary>
    public float Top;
    public float Bottom;
    /// <summary>Distance along the river from this lip to the next one (or to the end of the falls).</summary>
    public float Length;
}
