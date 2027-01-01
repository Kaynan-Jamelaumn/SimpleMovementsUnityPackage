using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

/// <summary>
/// Builds the fruit meshes of all trees while the game runs, a few fruit a frame, one tree after the other: a tree in full
/// fruit is some ten thousand triangles, too many to make in the frame in which somebody picks an apple or walks up to it. The
/// tree goes on showing what it showed until its new mesh is ready, a few frames later. What was picked or fell, and the
/// trees close by, come first.
/// </summary>
internal static class LowPolyFruitWorkshop
{
    // The time a frame gives to it (milliseconds), while something urgent waits and otherwise.
    private const double UrgentMs = 2.0, OtherMs = 0.8;

    private static readonly List<LowPolyTreeFruit> urgent = new List<LowPolyTreeFruit>(), other = new List<LowPolyTreeFruit>();
    private static readonly LowPolyFruitMesh shape = new LowPolyFruitMesh();
    private static readonly Stopwatch watch = new Stopwatch();
    // The tree being worked on, the next of its spots, and what was drawn of it so far.
    private static LowPolyTreeFruit tree;
    private static int next;
    private static FruitLook[] looks = new FruitLook[0];
    private static TreeDetail detail;
    private static int frame = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        urgent.Clear();
        other.Clear();
        tree = null;
        frame = -1;
    }

    /// <summary>How many trees wait for a mesh.</summary>
    public static int Waiting => urgent.Count + other.Count;

    /// <summary>A tree wants a new mesh of what it shows now. One that is being made is begun afresh.</summary>
    public static void Ask(LowPolyTreeFruit who, bool isUrgent)
    {
        if (ReferenceEquals(tree, who))
            tree = null;
        if (isUrgent)
        {
            other.Remove(who);
            if (!urgent.Contains(who))
                urgent.Add(who);
        }
        else if (!urgent.Contains(who) && !other.Contains(who))
            other.Add(who);
    }

    /// <summary>A tree needs no mesh any more.</summary>
    public static void Forget(LowPolyTreeFruit who)
    {
        if (ReferenceEquals(tree, who))
            tree = null;
        urgent.Remove(who);
        other.Remove(who);
    }

    /// <summary>A frame's work: every tree calls it, the first one of the frame does it.</summary>
    public static void Work()
    {
        if (frame == Time.frameCount)
            return;
        frame = Time.frameCount;
        if (urgent.Count == 0 && other.Count == 0)
            return;
        watch.Restart();
        double most = urgent.Count > 0 ? UrgentMs : OtherMs;
        do
        {
            // (Something urgent has come in: the other one is begun again later.)
            LowPolyTreeFruit first = urgent.Count > 0 ? urgent[0] : other.Count > 0 ? other[0] : null;
            if (first == null)
            {
                if (urgent.Count > 0)
                    urgent.RemoveAt(0);
                else if (other.Count > 0)
                    other.RemoveAt(0);
                else
                    return;
                continue;
            }
            if (!ReferenceEquals(tree, first))
                Begin(first);
            if (next < looks.Length)
            {
                looks[next] = tree.ToDraw(next);
                LowPolyFruitBuilder.Add(shape, tree.Kind, tree.Variety, detail, tree.Points[next], looks[next], tree.Seed, next);
                next++;
                continue;
            }
            Forget(first);
            first.Take(shape, looks, detail);
        }
        while (watch.Elapsed.TotalMilliseconds < most);
    }

    private static void Begin(LowPolyTreeFruit who)
    {
        tree = who;
        next = 0;
        shape.Clear();
        detail = who.DrawnDetail;
        if (looks.Length != who.Count)
            looks = new FruitLook[who.Count];
    }
}
