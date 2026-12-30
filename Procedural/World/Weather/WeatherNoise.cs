using System;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// The one picture the weather is drawn with (_SMWeatherNoise), made when it is first needed, so there is no asset to assign: it repeats
/// without a seam and holds falling streaks (red), flakes (green), billows for clouds of any kind (blue) and finer billows (alpha).
/// It is worked out beside the game, in a few frames; until then there are no far curtains and clouds.
/// </summary>
internal static class WeatherNoise
{
    internal const int Size = 256;
    private static readonly int NoiseId = Shader.PropertyToID("_SMWeatherNoise");

    private static Texture2D picture;
    private static Task<Color32[]> making;

    /// <summary>The picture, or null while it is still being worked out.</summary>
    public static Texture2D Picture
    {
        get
        {
            if (picture != null)
                return picture;
            making ??= Start();
            if (!making.IsCompleted)
                return null;
            if (making.IsFaulted)
            {
                Debug.LogException(making.Exception);
                making = Task.FromResult(new Color32[Size * Size]);
            }
            picture = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true)
            {
                name = "Weather Noise",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            picture.SetPixels32(making.Result);
            picture.Apply(true, true);
            making = null;
            Shader.SetGlobalTexture(NoiseId, picture);
            return picture;
        }
    }

    public static void Delete()
    {
        making = null;
        if (picture == null)
            return;
        Shader.SetGlobalTexture(NoiseId, null);
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(picture);
        else
            UnityEngine.Object.DestroyImmediate(picture);
        picture = null;
    }

    private static Task<Color32[]> Start()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return Task.FromResult(Make()); // no threads there
#else
        return Task.Run(Make);
#endif
    }

    // Touches nothing of Unity but plain numbers: it runs on another thread.
    internal static Color32[] Make()
    {
        var streaks = new float[Size * Size];
        var flakes = new float[Size * Size];
        var random = new System.Random(7);
        for (int i = 0; i < 120; i++)
            Dab(streaks, Next(random) * Size, Next(random) * Size, 0.55f + 0.5f * Next(random), Mathf.Lerp(9f, 34f, Next(random)), Mathf.Lerp(0.35f, 1f, Next(random)));
        for (int i = 0; i < 190; i++)
        {
            float radius = Mathf.Lerp(0.7f, 2f, Next(random) * Next(random));
            Dab(flakes, Next(random) * Size, Next(random) * Size, radius, radius, Mathf.Lerp(0.45f, 1f, Next(random)));
        }
        float[] billows = Billows(4, 5, 11), fine = Billows(9, 4, 23);
        var made = new Color32[Size * Size];
        for (int i = 0; i < made.Length; i++)
            made[i] = new Color32(Byte(streaks[i]), Byte(flakes[i]), Byte(billows[i]), Byte(fine[i]));
        return made;
    }

    private static float Next(System.Random random) => (float)random.NextDouble();

    private static byte Byte(float v) => (byte)(Mathf.Clamp01(v) * 255f + 0.5f);

    // A soft dab of the brush, over the edges and in again on the other side.
    private static void Dab(float[] on, float x, float y, float wide, float high, float bright)
    {
        int w = Mathf.CeilToInt(wide * 2.5f), h = Mathf.CeilToInt(high * 1.6f);
        for (int dy = -h; dy <= h; dy++)
            for (int dx = -w; dx <= w; dx++)
            {
                int px = Mathf.FloorToInt(x) + dx, py = Mathf.FloorToInt(y) + dy;
                float a = (px + 0.5f - x) / wide, b = (py + 0.5f - y) / high, v = bright * Mathf.Exp(-a * a - b * b * b * b);
                int at = Wrap(py, Size) * Size + Wrap(px, Size);
                on[at] = Mathf.Max(on[at], v);
            }
    }

    // Round, heaped shapes: several layers of folded noise, stretched so that they use everything from 0 to 1.
    private static float[] Billows(int squares, int layers, int seed)
    {
        var made = new float[Size * Size];
        float strength = 1f;
        for (int layer = 0; layer < layers; layer++, squares *= 2, strength *= 0.52f)
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float n = Smooth((x + 0.5f) * squares / Size, (y + 0.5f) * squares / Size, squares, seed + layer * 101);
                    made[y * Size + x] += strength * (layer == 0 ? n : 1f - Mathf.Abs(2f * n - 1f));
                }
        float low = float.MaxValue, high = float.MinValue;
        for (int i = 0; i < made.Length; i++)
        {
            low = Mathf.Min(low, made[i]);
            high = Mathf.Max(high, made[i]);
        }
        for (int i = 0; i < made.Length; i++)
            made[i] = (made[i] - low) / Mathf.Max(1e-5f, high - low);
        return made;
    }

    private static float Smooth(float x, float y, int squares, int seed)
    {
        int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
        fy = fy * fy * fy * (fy * (fy * 6f - 15f) + 10f);
        float a = Corner(ix, iy, squares, seed), b = Corner(ix + 1, iy, squares, seed), c = Corner(ix, iy + 1, squares, seed), d = Corner(ix + 1, iy + 1, squares, seed);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    private static float Corner(int x, int y, int squares, int seed)
    {
        unchecked
        {
            uint h = (uint)Wrap(x, squares) * 0x8DA6B343u ^ (uint)Wrap(y, squares) * 0xD8163841u ^ (uint)seed * 0xCB1AB31Fu;
            h ^= h >> 13;
            h *= 0x5BD1E995u;
            h ^= h >> 15;
            return (h & 0xFFFF) / 65535f;
        }
    }

    private static int Wrap(int i, int n) => (i % n + n) % n;
}
