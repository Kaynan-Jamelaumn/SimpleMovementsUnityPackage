using System;
using System.Text;

/// <summary>
/// Pure numbers for LOD Groups: how many triangles each level keeps, at which
/// screen height each level hands over to the next, and safe file names for
/// generated meshes. It uses no UnityEngine types, so it is unit-tested outside
/// Unity (see LodPlanTests).
/// </summary>
public static class LodPlan
{
    /// <summary>Most levels a generated LOD Group gets (LOD0 included).</summary>
    public const int MaxLevels = 6;

    /// <summary>Smallest fraction of the triangles any level keeps.</summary>
    public const float MinKeepRatio = 0.02f;

    /// <summary>Smallest gap between two transition heights, so Unity keeps them in order.</summary>
    public const float MinGap = 0.005f;

    /// <summary>Longest file name (without the extension) <see cref="AssetFileName"/> returns.</summary>
    public const int MaxFileNameLength = 80;

    /// <summary>
    /// Fraction of the original triangles level <paramref name="level"/> keeps:
    /// 1 for LOD0, then <paramref name="perLevel"/> to the power of the level
    /// (0.5 gives 1, 0.5, 0.25, 0.125...). Never below <see cref="MinKeepRatio"/>.
    /// </summary>
    public static float KeepRatio(int level, float perLevel)
    {
        if (level <= 0) return 1f;
        if (float.IsNaN(perLevel) || perLevel <= 0f) perLevel = MinKeepRatio;
        if (perLevel > 1f) perLevel = 1f;
        double ratio = Math.Pow(perLevel, level);
        return (float)Math.Max(MinKeepRatio, Math.Min(1.0, ratio));
    }

    /// <summary>
    /// Screen-relative transition heights for a LOD Group with
    /// <paramref name="levels"/> levels (LOD0 included), in the order Unity's
    /// LOD array wants them. Entry i is the screen height (0..1) below which
    /// level i stops drawing. LOD0 hands over at <paramref name="firstHeight"/>,
    /// each next level at the previous height times <paramref name="factor"/>,
    /// and the last level at <paramref name="cullHeight"/> (0 means it never
    /// disappears). The heights always fall by at least <see cref="MinGap"/>.
    /// </summary>
    public static float[] TransitionHeights(int levels, float firstHeight, float factor, float cullHeight)
    {
        levels = Math.Max(1, Math.Min(MaxLevels, levels));
        cullHeight = Clamp(cullHeight, 0f, 0.5f, 0.01f);
        firstHeight = Clamp(firstHeight, 0.01f, 1f, 0.5f);
        factor = Clamp(factor, 0.1f, 0.9f, 0.5f);

        var heights = new float[levels];
        heights[levels - 1] = cullHeight;
        float height = firstHeight;
        for (int i = 0; i < levels - 1; i++)
        {
            heights[i] = height;
            height *= factor;
        }

        // Walk back from the end so every height sits above the next one.
        for (int i = levels - 2; i >= 0; i--)
        {
            float lowest = heights[i + 1] + MinGap;
            if (heights[i] < lowest) heights[i] = lowest;
        }
        return heights;
    }

    /// <summary>
    /// A file name for a generated LOD mesh: the mesh name with every character
    /// that is not a letter, digit, space, '-', '_' or '.' replaced by '_',
    /// then the key (when given) and "_LOD" plus the level. Never empty, never
    /// starts with a dot and never longer than <see cref="MaxFileNameLength"/>.
    /// </summary>
    public static string AssetFileName(string meshName, string key, int level)
    {
        string suffix = (string.IsNullOrEmpty(key) ? "" : "_" + Clean(key)) + "_LOD" + Math.Max(0, level);
        string name = Clean(meshName);
        if (name.Length == 0) name = "Mesh";
        int room = Math.Max(1, MaxFileNameLength - suffix.Length);
        if (name.Length > room) name = name.Substring(0, room);
        string result = name + suffix;
        if (result.Length > MaxFileNameLength) result = result.Substring(0, MaxFileNameLength);
        return result;
    }

    static string Clean(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                      || c == '-' || c == '_' || c == '.' || c == ' ';
            sb.Append(ok ? c : '_');
        }
        string cleaned = sb.ToString().Trim();
        while (cleaned.StartsWith(".", StringComparison.Ordinal)) cleaned = cleaned.Substring(1);
        return cleaned;
    }

    static float Clamp(float value, float min, float max, float fallback)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
        return value < min ? min : value > max ? max : value;
    }
}
