using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Something that warms the players around it: a campfire, a stove, a brazier, a lava pool (or cools them, with Degrees below 0: a block
/// of ice). Put it on the fire. <see cref="PlayerWeatherEffects"/> adds it to the air each player feels, so somebody freezing in the
/// tundra comes round next to a fire. Only counts while the object is active: switch it off with the flames.
/// </summary>
[AddComponentMenu("SimpleMovements/Heat Source")]
[DisallowMultipleComponent]
public class HeatSource : MonoBehaviour
{
    [Tooltip("How much warmer the air is close to it (°C). Below 0 it cools.")]
    public float degrees = 45f;
    [Tooltip("This close it warms fully (metres).")]
    [Min(0f)] public float fullWithin = 1.5f;
    [Tooltip("This far away nothing is left of it (metres).")]
    [Min(0.1f)] public float reach = 8f;
    [Tooltip("It warms the air up to this temperature and no further (°C); a cooling one, down to it.")]
    public float upTo = 24f;
    [Tooltip("Rain and snow keep it down when it stands under the open sky: half as warm in a downpour.")]
    public bool weakerInRain = true;
    [Tooltip("What it stands under counts as a roof over it.")]
    public LayerMask roofLayers = ~0;

    private static readonly List<HeatSource> all = new List<HeatSource>();
    private float nextRoofLook;
    private bool roofed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => all.Clear();

    /// <summary>Every fire that burns right now.</summary>
    public static IReadOnlyList<HeatSource> All => all;

    private void OnEnable() => all.Add(this);
    private void OnDisable() => all.Remove(this);

    /// <summary>How many degrees it adds at a place: all of them close by, none beyond its reach.</summary>
    public float GivenAt(Vector3 at)
    {
        float t = Mathf.InverseLerp(reach, Mathf.Min(fullWithin, reach - 0.01f), Vector3.Distance(transform.position, at));
        return degrees * t * (2f - t);
    }

    /// <summary>What air of <paramref name="celsius"/> feels like at a place, with every heat source around it.</summary>
    /// <param name="rain">How hard it rains or snows there (0-1).</param>
    public static float Warm(Vector3 at, float celsius, float rain = 0f)
    {
        float up = 0f, down = 0f, most = float.MinValue, least = float.MaxValue;
        for (int i = 0; i < all.Count; i++)
        {
            HeatSource s = all[i];
            if (s == null)
                continue;
            float gives = s.GivenAt(at);
            if (gives == 0f)
                continue;
            if (gives > 0f)
            {
                up += gives * (rain > 0f && s.weakerInRain && !s.UnderRoof() ? 1f - 0.5f * Mathf.Clamp01(rain) : 1f);
                most = Mathf.Max(most, s.upTo);
            }
            else
            {
                down += gives;
                least = Mathf.Min(least, s.upTo);
            }
        }
        if (up > 0f && celsius < most)
            celsius = Mathf.Min(celsius + up, most);
        if (down < 0f && celsius > least)
            celsius = Mathf.Max(celsius + down, least);
        return celsius;
    }

    private bool UnderRoof()
    {
        if (Time.time >= nextRoofLook)
        {
            nextRoofLook = Time.time + 5f;
            roofed = ScenePhysics.Of(gameObject).Raycast(transform.position + Vector3.up * 0.8f, Vector3.up, out RaycastHit hit, 25f, roofLayers, QueryTriggerInteraction.Ignore)
                     && !hit.transform.IsChildOf(transform);
        }
        return roofed;
    }

    private void OnValidate() => reach = Mathf.Max(reach, fullWithin + 0.1f);

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = degrees >= 0f ? new Color(1f, 0.55f, 0.2f, 0.8f) : new Color(0.4f, 0.75f, 1f, 0.8f);
        Gizmos.DrawWireSphere(transform.position, fullWithin);
        Gizmos.color = new Color(Gizmos.color.r, Gizmos.color.g, Gizmos.color.b, 0.35f);
        Gizmos.DrawWireSphere(transform.position, reach);
    }
}
