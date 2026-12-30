using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A river as it was traced, on its own: where it runs, how wide it is and how high its water may stand. What becomes of it once it
/// is known which rivers meet - where it ends, its real water level, its waterfalls - is its <see cref="RiverPath"/>
/// (see RiverGenerator.Junctions.cs).
/// </summary>
internal sealed class RiverCourse
{
    public Vector2[] Points;
    /// <summary>Distance along the river to every point.</summary>
    public float[] Arc;
    public float[] HalfWidth, Depth;
    /// <summary>The untouched ground in the middle of it.</summary>
    public float[] Natural;
    /// <summary>Points still in the lake it flows out of, and the level of that one (+infinity: none).</summary>
    public bool[] InSource;
    public float SurfaceCap;
    /// <summary>Points in the lake it flows out of or in the water it flows into: they have the level of that water.</summary>
    public bool[] Held;
    /// <summary>The box of its points (not of its valley).</summary>
    public Vector2 Min, Max;
    public WaterBodyType MouthType;
    /// <summary>Level of the sea or lake it flows into.</summary>
    public float MouthLevel;
    /// <summary>The lake it flows out of, and the one of its own that it ends in; null = none.</summary>
    public LakeFeature SourceLake, TerminalLake;
    /// <summary>The lake it flows into, its own or one of the lake grid; null = the sea.</summary>
    public LakeFeature MouthLake;
    public float Length;
    /// <summary>Distance along the river to where it reaches the water it flows into.</summary>
    public float MouthArc;
    /// <summary>Stable number of the river (from its source cell).</summary>
    public int Rank;

    // Worked out once, when somebody asks (see RiverGenerator.Junctions.cs). For most rivers that are traced nobody does: they are too far away.
    internal Lazy<RiverBanks> Banks;
    internal Lazy<RiverEnd> End;
    internal Lazy<RiverWater> Water;
    internal Lazy<RiverPath> Path;

    /// <summary>Does the box of its points, <paramref name="room"/> wider on every side, reach into this rectangle?</summary>
    public bool IsNear(Vector2 min, Vector2 max, float room) =>
        Max.x + room >= min.x && Min.x - room <= max.x && Max.y + room >= min.y && Min.y - room <= max.y;

    /// <summary>Does one of its points lie in this rectangle, made <paramref name="room"/> wider on every side?</summary>
    public bool ComesNear(Vector2 min, Vector2 max, float room)
    {
        foreach (Vector2 p in Points)
            if (p.x >= min.x - room && p.y >= min.y - room && p.x <= max.x + room && p.y <= max.y + room)
                return true;
        return false;
    }

    /// <summary>
    /// Which of two rivers goes on where they meet: the one that reaches lower water, so that nothing has to flow uphill; then the
    /// longer one. Below 0: <paramref name="a"/>. The same order for everyone, and no two rivers are equal.
    /// </summary>
    public static int Compare(RiverCourse a, RiverCourse b)
    {
        int order = a.MouthLevel.CompareTo(b.MouthLevel);
        if (order == 0)
            order = b.Length.CompareTo(a.Length);
        if (order == 0)
            order = a.Rank.CompareTo(b.Rank);
        if (order == 0)
            order = a.Points[0].x.CompareTo(b.Points[0].x);
        return order != 0 ? order : a.Points[0].y.CompareTo(b.Points[0].y);
    }
}

/// <summary>The land beside a traced river, and how high its water may stand there.</summary>
internal sealed class RiverBanks
{
    /// <summary>The highest of the untouched ground beside the water, and how steeply the land rises to that side of the river (per unit).</summary>
    public float[] HighGround, SideSlope;
    /// <summary>
    /// How high the water may stand: below the ground on both sides, never rising downstream, never lower than the water it flows into.
    /// </summary>
    public float[] Highest;
}

/// <summary>Where a traced river ends once other rivers are taken into account.</summary>
internal sealed class RiverEnd
{
    /// <summary>It meets nobody: it runs all the way to its own mouth.</summary>
    public static readonly RiverEnd Own = new RiverEnd();
    /// <summary>Nothing of it is left that is worth a river.</summary>
    public static readonly RiverEnd Gone = new RiverEnd();

    /// <summary>The river it flows into, or into whose lake it flows; null = its own mouth.</summary>
    public RiverCourse Into;
    /// <summary>It flows into the lake that <see cref="Into"/> ends in.</summary>
    public bool InLake;
    /// <summary>Its last point that is kept, and the point of <see cref="Into"/> next to it.</summary>
    public int Last, At;
}

/// <summary>What the rivers that flow into it make of a river's water: it is as low, as wide and as deep as they are from there on.</summary>
internal sealed class RiverWater
{
    /// <summary>The river begins at this point. Not 0: another one flows into its first few steps, and is its upper course.</summary>
    public int First;
    /// <summary>That other one; null = the river has a spring or a lake of its own.</summary>
    public RiverCourse Upper;
    /// <summary>How high it may stand (see <see cref="RiverBanks.Highest"/>), and the shape that goes with it.</summary>
    public float[] Highest, HalfWidth, Depth, HighGround, SideSlope;

    public RiverWater(RiverCourse river, RiverBanks banks)
    {
        Highest = banks.Highest;
        HalfWidth = river.HalfWidth;
        Depth = river.Depth;
        HighGround = banks.HighGround;
        SideSlope = banks.SideSlope;
    }
}

/// <summary>A river while it is given its shape: a list of points that others can be put between.</summary>
internal sealed class RiverLine
{
    public readonly List<Vector2> Points;
    public readonly List<float> HalfWidth, Depth, HighGround, SideSlope, Level;
    public readonly List<bool> Held;
    /// <summary>Distance along the river to every point; see <see cref="Measure"/>.</summary>
    public float[] Arc = Array.Empty<float>();

    public RiverLine(int room)
    {
        Points = new List<Vector2>(room);
        HalfWidth = new List<float>(room);
        Depth = new List<float>(room);
        HighGround = new List<float>(room);
        SideSlope = new List<float>(room);
        Level = new List<float>(room);
        Held = new List<bool>(room);
    }

    public int Count => Points.Count;

    public void Add(Vector2 point, float halfWidth, float depth, float highGround, float sideSlope, float level, bool held)
    {
        Points.Add(point);
        HalfWidth.Add(halfWidth);
        Depth.Add(depth);
        HighGround.Add(highGround);
        SideSlope.Add(sideSlope);
        Level.Add(level);
        Held.Add(held);
    }

    /// <summary>Puts a point between two others: at <paramref name="point"/>, with the values in between at <paramref name="t"/> (0-1).</summary>
    public void Insert(int after, float t, Vector2 point)
    {
        int next = after + 1;
        Points.Insert(next, point);
        InsertBetween(HalfWidth, after, t);
        InsertBetween(Depth, after, t);
        InsertBetween(HighGround, after, t);
        InsertBetween(SideSlope, after, t);
        InsertBetween(Level, after, t);
        Held.Insert(next, Held[after] && Held[next]);
    }

    private static void InsertBetween(List<float> values, int after, float t) =>
        values.Insert(after + 1, Mathf.Lerp(values[after], values[after + 1], t));

    /// <summary>Works out <see cref="Arc"/> again. Returns the length.</summary>
    public float Measure()
    {
        if (Arc.Length != Points.Count)
            Arc = new float[Points.Count];
        for (int i = 1; i < Points.Count; i++)
            Arc[i] = Arc[i - 1] + Vector2.Distance(Points[i - 1], Points[i]);
        return Points.Count > 0 ? Arc[Points.Count - 1] : 0f;
    }
}
