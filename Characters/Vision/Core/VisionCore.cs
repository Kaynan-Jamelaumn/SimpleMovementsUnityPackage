using System;

/// <summary>How a character stands to the local player, as far as the local player's vision cares.</summary>
public enum VisionStanding
{
    /// <summary>The local player's own character.</summary>
    Self,
    /// <summary>Party members, allies, your own summons: always shown.</summary>
    Friendly,
    /// <summary>Neither friend nor foe.</summary>
    Neutral,
    /// <summary>Can fight you here.</summary>
    Enemy,
}

/// <summary>What a vision check has to do with one character, before any line of sight is tested.</summary>
public enum VisionVerdict
{
    /// <summary>Not hidden by the vision at all (a friend, or a standing the settings leave alone): always shown.</summary>
    AlwaysShown,
    /// <summary>Close enough to be sensed (heard, felt): seen with no line of sight.</summary>
    Sensed,
    /// <summary>Farther than the sight range: not seen, with no line of sight tested.</summary>
    TooFar,
    /// <summary>Seen only if a straight line from the eyes reaches it.</summary>
    NeedsLineOfSight,
}

/// <summary>
/// The rules of the local player's character vision (pure C#, no Unity, unit-tested outside it): which characters it
/// hides when they are out of sight, and which are seen or not seen without testing a line of sight.
/// </summary>
public static class VisionRules
{
    /// <summary>
    /// Is a character of <paramref name="standing"/> hidden while the local player's character cannot see it?
    /// Enemies when <paramref name="hideEnemies"/>, neutral characters when <paramref name="hideNeutral"/>; never the
    /// player's own character or friends.
    /// </summary>
    public static bool HiddenWhenUnseen(VisionStanding standing, bool hideEnemies, bool hideNeutral)
    {
        switch (standing)
        {
            case VisionStanding.Enemy: return hideEnemies;
            case VisionStanding.Neutral: return hideNeutral;
            default: return false;
        }
    }

    /// <summary>
    /// What a check does with a character of <paramref name="standing"/> <paramref name="distance"/> metres away (from
    /// the eyes to its body): always shown, sensed (within <paramref name="senseRadius"/>, which wins over the sight
    /// range), too far (beyond <paramref name="sightRange"/>; 0 or less = no limit) or a line of sight to test.
    /// </summary>
    public static VisionVerdict Classify(VisionStanding standing, double distance, bool hideEnemies, bool hideNeutral,
                                         double senseRadius, double sightRange)
    {
        if (!HiddenWhenUnseen(standing, hideEnemies, hideNeutral))
            return VisionVerdict.AlwaysShown;
        if (double.IsNaN(distance))
            return VisionVerdict.NeedsLineOfSight;
        if (senseRadius > 0.0 && distance <= senseRadius)
            return VisionVerdict.Sensed;
        if (sightRange > 0.0 && distance > sightRange)
            return VisionVerdict.TooFar;
        return VisionVerdict.NeedsLineOfSight;
    }
}

/// <summary>
/// What the line-of-sight checks of one character have shown so far (pure C#, no Unity): it is shown while a line from
/// the eyes reaches it and for <c>memory</c> seconds after the last one did, so a character stepping behind a pillar
/// for a moment does not blink out; hidden after that. Seen again: shown at once, with no wait. A new one (default)
/// is shown until its first check says otherwise.
/// </summary>
public struct VisionMemory
{
    private bool hidden;
    private bool everSeen;
    private double lastSeen;

    /// <summary>The sample point (<see cref="VisionSamples"/>) that saw the character last: it is tried first next time.</summary>
    public int PreferredSample;

    /// <summary>Shown on the screen.</summary>
    public bool Shown => !hidden;

    /// <summary>A line of sight (or the sense radius) has reached the character at least once.</summary>
    public bool EverSeen => everSeen;

    /// <summary>When it was last seen (seconds, the clock given to <see cref="Observe"/>); only meaningful with <see cref="EverSeen"/>.</summary>
    public double LastSeen => lastSeen;

    /// <summary>
    /// A check at <paramref name="now"/> (seconds): <paramref name="seen"/> says whether it was seen. Returns true when
    /// <see cref="Shown"/> changed. A negative or NaN <paramref name="memory"/> counts as 0.
    /// </summary>
    public bool Observe(double now, bool seen, double memory)
    {
        if (!(memory > 0.0))
            memory = 0.0;
        bool hide;
        if (seen)
        {
            everSeen = true;
            lastSeen = now;
            hide = false;
        }
        else
            hide = !everSeen || now - lastSeen > memory;
        bool changed = hide != hidden;
        hidden = hide;
        return changed;
    }

    /// <summary>Forgets everything: shown, as if never checked.</summary>
    public void Reset() => this = default;
}

/// <summary>
/// The points of a character that lines of sight are tested against (pure C#, no Unity): its aim point (the chest),
/// head, middle, both shoulders and knees. Heights are fractions of the character's height above its feet; sideways
/// offsets are fractions of its radius, across the line of sight, so the shoulders sit just inside the edges of the
/// body as the eyes see it. A character counts as seen when any one line reaches it; the point that saw it last is
/// tried first (it most likely still does), so a character in plain sight costs one ray.
/// </summary>
public static class VisionSamples
{
    /// <summary>How many points each character has.</summary>
    public const int Count = 6;

    /// <summary>The point that is the character's own aim point when it has one (else 70% of its height, its chest).</summary>
    public const int AimPoint = 0;

    private static readonly float[] heights = { 0.7f, 0.9f, 0.5f, 0.7f, 0.7f, 0.25f };
    private static readonly float[] sides = { 0f, 0f, 0f, -0.85f, 0.85f, 0f };

    /// <summary>Height of point <paramref name="sample"/> as a fraction of the character's height above its feet.</summary>
    public static float Height(int sample) => heights[Wrap(sample)];

    /// <summary>Sideways offset of point <paramref name="sample"/> as a fraction of the character's radius (negative = left as the eyes see it).</summary>
    public static float Side(int sample) => sides[Wrap(sample)];

    /// <summary>
    /// The point to test on try number <paramref name="attempt"/> (0 = first) when <paramref name="preferred"/> saw
    /// the character last: that one first, then the others in their usual order. An out-of-range preferred point
    /// counts as 0.
    /// </summary>
    public static int Order(int attempt, int preferred)
    {
        if ((uint)preferred >= Count)
            preferred = 0;
        if (attempt <= 0)
            return preferred;
        int i = Math.Min(attempt, Count - 1) - 1;
        return i < preferred ? i : i + 1;
    }

    /// <summary>
    /// Tests the points in <see cref="Order"/> with <paramref name="clear"/> (true = a line reaches that point) until
    /// one is reached. On success <paramref name="preferred"/> becomes that point. <paramref name="rays"/> = how many
    /// were tested.
    /// </summary>
    public static bool AnyClear(Func<int, bool> clear, ref int preferred, out int rays)
    {
        rays = 0;
        if (clear == null)
            return false;
        for (int attempt = 0; attempt < Count; attempt++)
        {
            int sample = Order(attempt, preferred);
            rays++;
            if (clear(sample))
            {
                preferred = sample;
                return true;
            }
        }
        return false;
    }

    private static int Wrap(int sample) => (uint)sample < Count ? sample : 0;
}

/// <summary>
/// When characters are checked (pure C#, no Unity): close ones often, far ones less often, and never more lines per
/// frame than the budget allows. Each frame <see cref="Run"/> walks the characters from where the last frame stopped
/// and checks those that are due until the budget is spent or every character was looked at once, so nobody waits
/// forever: one skipped for lack of budget is first in line the next frame.
/// </summary>
public sealed class VisionScheduler
{
    private int cursor;

    /// <summary>Where the next frame starts (for tests).</summary>
    public int Cursor => cursor;

    /// <summary>
    /// Seconds between two checks of a character <paramref name="distance"/> metres away: <paramref name="nearInterval"/>
    /// right by the eyes, growing evenly to <paramref name="farInterval"/> at <paramref name="farDistance"/> and beyond.
    /// </summary>
    public static double Interval(double distance, double nearInterval, double farInterval, double farDistance)
    {
        if (!(nearInterval > 0.0))
            nearInterval = 0.0;
        if (!(farInterval > nearInterval))
            farInterval = nearInterval;
        if (!(farDistance > 0.0) || double.IsNaN(distance))
            return farInterval;
        double t = distance <= 0.0 ? 0.0 : Math.Min(1.0, distance / farDistance);
        return nearInterval + (farInterval - nearInterval) * t;
    }

    /// <summary>
    /// One frame of checks over <paramref name="count"/> characters: <paramref name="due"/>(i) says whether character
    /// i is due, <paramref name="check"/>(i) checks it and returns the lines it tested. Stops once
    /// <paramref name="budget"/> lines (at least 1) are spent or all were visited once. Returns the lines spent.
    /// </summary>
    public int Run(int count, Func<int, bool> due, Func<int, int> check, int budget)
    {
        if (count <= 0 || due == null || check == null)
        {
            cursor = 0;
            return 0;
        }
        if (budget < 1)
            budget = 1;
        if (cursor >= count || cursor < 0)
            cursor = 0;
        int spent = 0;
        for (int visited = 0; visited < count && spent < budget; visited++)
        {
            int i = cursor;
            cursor = cursor + 1 < count ? cursor + 1 : 0;
            if (!due(i))
                continue;
            int rays = check(i);
            if (rays > 0)
                spent += rays;
        }
        return spent;
    }
}
