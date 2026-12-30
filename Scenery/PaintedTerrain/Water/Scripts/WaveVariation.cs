using System;
using UnityEngine;

/// <summary>The six wave variations a water has. They overlap; each can be switched off and set by itself.</summary>
public enum WaveKind
{
    /// <summary>The long waves that go the main way.</summary>
    MainSwell,
    /// <summary>Long waves that cross them from the side.</summary>
    CrossSwell,
    /// <summary>Waves that come back, as from a far shore.</summary>
    BackSwell,
    /// <summary>Shorter waves the wind drives.</summary>
    WindWaves,
    /// <summary>Short waves that run into each other.</summary>
    Chop,
    /// <summary>The smallest ones, from all sides.</summary>
    SmallWaves
}

/// <summary>
/// The settings of one wave variation. Height, length, speed and sharpness are shares of the water's own settings, so a bigger
/// Wave Height on the material makes all variations bigger.
/// </summary>
[Serializable]
public struct WaveVariation : IEquatable<WaveVariation>
{
    /// <summary>How many variations a water has: one of every <see cref="WaveKind"/>.</summary>
    public const int Count = 6;

    [Tooltip("Switches this variation on or off.")]
    public bool enabled;
    [Tooltip("Height, as a share of the Wave Height.")]
    [Range(0f, 2f)] public float height;
    [Tooltip("Length from crest to crest, as a share of the Wave Length.")]
    [Range(0.05f, 3f)] public float length;
    [Tooltip("Where these waves go, in degrees off the main direction.")]
    [Range(-180f, 180f)] public float direction;
    [Tooltip("Every variation is two waves that go apart by this angle (degrees). At 180 they run against each other, and the water slaps up and down in place.")]
    [Range(0f, 180f)] public float spread;
    [Tooltip("Speed, as a share of the Wave Speed. 1 is right for real water: long waves are faster than short ones by themselves.")]
    [Range(0f, 3f)] public float speed;
    [Tooltip("How pointed the crests are, as a share of the Wave Sharpness.")]
    [Range(0f, 2f)] public float sharpness;
    [Tooltip("0: straight, even waves. 1: bent crests, and waves that grow and fade from place to place.")]
    [Range(0f, 1f)] public float chaos;

    /// <summary>The settings a variation starts with, the same as in AnimeWater.shader.</summary>
    public static WaveVariation Default(WaveKind kind)
    {
        switch (kind)
        {
            case WaveKind.MainSwell: return Make(0.60f, 1.00f, 0f, 35f, 1f, 0.6f);
            case WaveKind.CrossSwell: return Make(0.42f, 0.71f, 74f, 50f, 1f, 0.7f);
            case WaveKind.BackSwell: return Make(0.28f, 0.53f, -105f, 60f, 1f, 0.7f);
            case WaveKind.WindWaves: return Make(0.24f, 0.31f, -38f, 80f, 1.1f, 0.8f);
            case WaveKind.Chop: return Make(0.14f, 0.21f, 152f, 120f, 1f, 0.9f);
            default: return Make(0.05f, 0.12f, 35f, 140f, 1f, 1f);
        }
    }

    /// <summary>All six as they start.</summary>
    public static WaveVariation[] Defaults()
    {
        var all = new WaveVariation[Count];
        for (int i = 0; i < Count; i++)
            all[i] = Default((WaveKind)i);
        return all;
    }

    private static WaveVariation Make(float height, float length, float direction, float spread, float sharpness, float chaos) => new WaveVariation
    {
        enabled = true, height = height, length = length, direction = direction, spread = spread, speed = 1f, sharpness = sharpness, chaos = chaos
    };

    /// <summary>With every number inside its range.</summary>
    public WaveVariation Checked() => new WaveVariation
    {
        enabled = enabled, height = Within(height, 0f, 2f, 0f), length = Within(length, 0.05f, 3f, 1f), direction = Within(direction, -180f, 180f, 0f),
        spread = Within(spread, 0f, 180f, 0f), speed = Within(speed, 0f, 3f, 1f), sharpness = Within(sharpness, 0f, 2f, 1f), chaos = Within(chaos, 0f, 1f, 0f)
    };

    private static float Within(float v, float low, float high, float otherwise) => float.IsNaN(v) ? otherwise : v < low ? low : v > high ? high : v;

    public bool Equals(WaveVariation o) => enabled == o.enabled && height == o.height && length == o.length && direction == o.direction && spread == o.spread &&
        speed == o.speed && sharpness == o.sharpness && chaos == o.chaos;
    public override bool Equals(object o) => o is WaveVariation w && Equals(w);
    public override int GetHashCode() => (enabled, height, length, direction, spread, speed, sharpness, chaos).GetHashCode();

    // ------------------------------------------------------------------------------------------------ in a material

    private static readonly int[] A = Ids("A"), B = Ids("B");

    private static int[] Ids(string half)
    {
        var ids = new int[Count];
        for (int i = 0; i < Count; i++)
            ids[i] = Shader.PropertyToID("_Wave" + (i + 1) + half);
        return ids;
    }

    /// <summary>The two numbers a material keeps a variation in: _Wave1A and _Wave1B for the first one.</summary>
    internal static void Pack(in WaveVariation v, out Vector4 a, out Vector4 b)
    {
        a = new Vector4(v.enabled ? 1f : 0f, v.height, v.length, v.direction);
        b = new Vector4(v.spread, v.speed, v.sharpness, v.chaos);
    }

    internal static WaveVariation Unpack(Vector4 a, Vector4 b) => new WaveVariation
    {
        enabled = a.x > 0.5f, height = a.y, length = a.z, direction = a.w, spread = b.x, speed = b.y, sharpness = b.z, chaos = b.w
    };

    /// <summary>Does this material's shader have wave variations ("SimpleMovements/Anime Water")?</summary>
    public static bool Has(Material material) => material != null && material.HasProperty(A[0]);

    /// <summary>The settings of a variation in a water material.</summary>
    public static WaveVariation Read(Material material, WaveKind kind) =>
        Has(material) ? Unpack(material.GetVector(A[(int)kind]), material.GetVector(B[(int)kind])) : default;

    /// <summary>
    /// Changes a variation in a water material: for all water that uses the material, such as that of the generated world. In the
    /// Editor this changes the asset for good; for one water only, use <see cref="WaterWaveVariations"/>.
    /// </summary>
    public static void Write(Material material, WaveKind kind, WaveVariation settings)
    {
        if (!Has(material))
            return;
        Pack(settings.Checked(), out Vector4 a, out Vector4 b);
        material.SetVector(A[(int)kind], a);
        material.SetVector(B[(int)kind], b);
    }

    internal static void Write(MaterialPropertyBlock block, WaveKind kind, in WaveVariation settings)
    {
        Pack(settings, out Vector4 a, out Vector4 b);
        block.SetVector(A[(int)kind], a);
        block.SetVector(B[(int)kind], b);
    }
}
