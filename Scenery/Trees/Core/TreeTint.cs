using System;

/// <summary>
/// The colour a vertex adds to its material, in three bytes: the factor on the material's (not sRGB) colour, 0 to nearly 4,
/// finer for dark ones. 128 stands for 1: no change. The shader reads it the same way (TreeTinted in SimpleMovementsTree.hlsl).
/// Pure C# (no UnityEngine types), unit-tested outside Unity.
/// </summary>
public static class TreeTint
{
    public const byte None = 128;

    public static byte Pack(float factor)
    {
        if (!(factor > 0f)) return 0;
        return (byte)Math.Min(255.0, Math.Round(128.0 * Math.Sqrt(factor)));
    }

    public static float Unpack(byte packed) => packed / 128f * (packed / 128f);
}

/// <summary>
/// Compares two pictures of the same triangles, each triangle in a square of its own: what the tree's own shader makes of its
/// colours, and what the tree material does. Says how far they are apart and which colour each vertex has to add.
/// Pure C# (no UnityEngine types), unit-tested outside Unity.
/// </summary>
public sealed class TreeLikeness
{
    /// <summary>Four numbers per pixel: colour (not sRGB) and whether anything is there.</summary>
    private readonly float[] theirs, ours;
    /// <summary>The triangle every pixel belongs to; -1: none.</summary>
    private readonly int[] triangle;
    private readonly int count;

    /// <summary>Their colour as a whole / ours, where both are.</summary>
    public readonly float[] Gain = { 1f, 1f, 1f };
    /// <summary>Share of the pixels where only one of them has a hole.</summary>
    public float HoleError { get; private set; }
    /// <summary>What is left between the colours after the gain, as a share of their brightness.</summary>
    public float ColourError { get; private set; }
    /// <summary>What is between them without any gain.</summary>
    public float Distance { get; private set; }
    /// <summary>How many times brighter theirs is, all colours together.</summary>
    public float Brightness { get; private set; } = 1f;
    /// <summary>Is there anything of theirs at all? Shaders without such a picture show nothing.</summary>
    public bool Known { get; private set; }

    public TreeLikeness(float[] theirs, float[] ours, int[] triangle, int triangles)
    {
        this.theirs = theirs;
        this.ours = ours;
        this.triangle = triangle;
        count = triangles;
        double[] a = new double[3], b = new double[3];
        int all = 0, wrong = 0, both = 0, any = 0;
        for (int i = 0; i < triangle.Length; i++)
        {
            if (triangle[i] < 0) continue;
            all++;
            bool t = theirs[i * 4 + 3] > 0.5f, o = ours[i * 4 + 3] > 0.5f;
            any += t ? 1 : 0;
            if (t != o) wrong++;
            if (!t || !o) continue;
            both++;
            for (int k = 0; k < 3; k++)
            {
                a[k] += Fine(theirs[i * 4 + k]);
                b[k] += Fine(ours[i * 4 + k]);
            }
        }
        Known = any > 0;
        HoleError = all > 0 ? wrong / (float)all : 0f;
        if (both == 0) return;
        for (int k = 0; k < 3; k++) Gain[k] = Factor(a[k], b[k], both);
        Brightness = Factor(a[0] + a[1] + a[2], b[0] + b[1] + b[2], both);
        double left = 0, before = 0, bright = 0;
        for (int i = 0; i < triangle.Length; i++)
        {
            if (triangle[i] < 0 || !(theirs[i * 4 + 3] > 0.5f) || !(ours[i * 4 + 3] > 0.5f)) continue;
            for (int k = 0; k < 3; k++)
            {
                float t = Fine(theirs[i * 4 + k]), o = Fine(ours[i * 4 + k]);
                left += Math.Abs(t - o * Gain[k]);
                before += Math.Abs(t - o);
                bright += t;
            }
        }
        ColourError = (float)(left / Math.Max(1e-4 * both, bright));
        Distance = (float)(before / Math.Max(1e-4 * both, bright));
    }

    /// <summary>The smaller, the better they fit once the gain is applied.</summary>
    public float Score => ColourError + 4f * HoleError;

    private static float Fine(float v) => v > 0f && v < 1000f ? v : 0f;

    private static float Factor(double theirs, double ours, int pixels) =>
        (float)Math.Max(0.002, Math.Min(8.0, (theirs + 0.0005 * pixels) / (ours + 0.0005 * pixels)));

    /// <summary>
    /// Which triangles have no hole in <paramref name="ofTheirs"/> picture (else in ours).
    /// </summary>
    public bool[] Solid(bool ofTheirs)
    {
        float[] of = ofTheirs ? theirs : ours;
        var solid = new bool[count];
        for (int t = 0; t < count; t++) solid[t] = true;
        for (int i = 0; i < triangle.Length; i++)
            if (triangle[i] >= 0 && !(of[i * 4 + 3] > 0.5f)) solid[triangle[i]] = false;
        return solid;
    }

    /// <summary>
    /// The factor every vertex needs on top of our colour: that of the triangles around it. Three numbers per vertex are
    /// written, only for vertices of these triangles.
    /// </summary>
    public void Tint(int[] corners, float[] factors)
    {
        double[] a = new double[count * 3], b = new double[count * 3];
        var pixels = new int[count];
        for (int i = 0; i < triangle.Length; i++)
        {
            int t = triangle[i];
            if (t < 0 || !(theirs[i * 4 + 3] > 0.5f) || !(ours[i * 4 + 3] > 0.5f)) continue;
            pixels[t]++;
            for (int k = 0; k < 3; k++)
            {
                a[t * 3 + k] += Fine(theirs[i * 4 + k]);
                b[t * 3 + k] += Fine(ours[i * 4 + k]);
            }
        }
        var sum = new float[factors.Length];
        var weight = new int[factors.Length / 3];
        for (int t = 0; t < count; t++)
        {
            if (pixels[t] == 0) continue;
            for (int c = 0; c < 3; c++)
            {
                int v = corners[t * 3 + c];
                weight[v] += pixels[t];
                for (int k = 0; k < 3; k++) sum[v * 3 + k] += pixels[t] * Factor(a[t * 3 + k], b[t * 3 + k], pixels[t]);
            }
        }
        // Where nothing was seen (all hole): as the whole.
        foreach (int v in corners)
            for (int k = 0; k < 3; k++) factors[v * 3 + k] = weight[v] > 0 ? sum[v * 3 + k] / weight[v] : Gain[k];
    }
}
