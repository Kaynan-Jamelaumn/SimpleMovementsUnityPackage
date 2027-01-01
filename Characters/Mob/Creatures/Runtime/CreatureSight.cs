/// <summary>
/// How much of a creature the camera can see, found out one look at a time: a ring of points on its body, each marked seen or
/// covered when it was last looked at. Plain numbers, no scene.
/// </summary>
public struct CreatureSight
{
    public const int MaxPoints = 16;

    private int points;
    private int next;
    private uint looked;        // points looked at since the last reset
    private uint seen;          // those that were seen
    private float unseenFor;    // seconds since any point was seen

    /// <summary>Starts again: nothing is known, so it counts as seen.</summary>
    public void Reset(int count)
    {
        points = count < 0 ? 0 : count > MaxPoints ? MaxPoints : count;
        next = 0;
        looked = seen = 0u;
        unseenFor = 0f;
    }

    public int Points => points;

    /// <summary>The point to look at next.</summary>
    public int Next => next;

    /// <summary>Every point was looked at at least once.</summary>
    public bool Complete => points > 0 && looked == (points >= 32 ? uint.MaxValue : (1u << points) - 1u);

    /// <summary>The share of the points that were seen at their last look (1 while they were not all looked at).</summary>
    public float Share
    {
        get
        {
            if (!Complete)
                return 1f;
            int n = 0;
            for (uint s = seen; s != 0u; s &= s - 1u) n++;
            return n / (float)points;
        }
    }

    /// <summary>Notes what the look at <see cref="Next"/> found, and moves on to the next point.</summary>
    public void Look(bool visible)
    {
        if (points == 0)
            return;
        uint bit = 1u << next;
        looked |= bit;
        if (visible)
        {
            seen |= bit;
            unseenFor = 0f;
        }
        else
            seen &= ~bit;
        next = (next + 1) % points;
    }

    /// <summary>Lets <paramref name="seconds"/> pass.</summary>
    public void Wait(float seconds)
    {
        if (Complete && seen == 0u)
            unseenFor += seconds;
        else
            unseenFor = 0f;
    }

    /// <summary>No point has been seen for <paramref name="seconds"/>.</summary>
    public bool Hidden(float seconds) => Complete && seen == 0u && unseenFor >= seconds;

    // ------------------------------------------------------------------ levels
    /// <summary>
    /// The level a LOD Group picks for something that fills <paramref name="height"/> of the screen's height (its quality bias
    /// included), or -1 when it is too small to be drawn. <paramref name="heights"/>: from which height on each level is used.
    /// </summary>
    public static int LevelFor(float height, float[] heights)
    {
        if (heights == null)
            return 0;
        for (int i = 0; i < heights.Length; i++)
            if (height >= heights[i])
                return i;
        return -1;
    }

    /// <summary>
    /// The level to draw instead of <paramref name="level"/> (the LOD Group's choice), or -1 to leave it: the coarsest of
    /// <paramref name="levels"/> when it is hidden, one coarser when only <paramref name="coveredShare"/> of it or less is seen.
    /// </summary>
    public static int Choose(int level, int levels, bool hidden, float share, float coveredShare)
    {
        int last = levels - 1;
        if (level < 0 || level >= last)
            return -1;
        if (hidden)
            return last;
        return share <= coveredShare ? level + 1 : -1;
    }
}
