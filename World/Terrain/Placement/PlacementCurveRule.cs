using UnityEngine;

/// <summary>
/// A ready-made <see cref="PlacementRule"/>: how likely something is, as a curve over one property of the spot - a tree
/// line that thins out with height, ferns that fade with the distance to water, flowers that like medium slopes. Create
/// one with Create ▸ SimpleMovements ▸ World ▸ Placement Curve and add it to an object's or a ground cover's Own Rules.
/// </summary>
[CreateAssetMenu(menuName = "SimpleMovements/World/Placement Curve", fileName = "PlacementCurve")]
public class PlacementCurveRule : PlacementRule
{
    /// <summary>The property of the spot the curve runs over.</summary>
    public enum Input
    {
        /// <summary>World height (Y) in world units.</summary>
        Height,
        /// <summary>Height above the nearest water level, world units.</summary>
        HeightAboveWater,
        /// <summary>Slope in degrees.</summary>
        Slope,
        /// <summary>Distance to the nearest water, world units.</summary>
        WaterDistance,
        /// <summary>Depth of the water (0 on dry land), world units.</summary>
        WaterDepth,
        /// <summary>Distance to the nearest cliff, world units.</summary>
        CliffDistance,
        /// <summary>0 cold - 1 hot.</summary>
        Temperature,
        /// <summary>0 dry - 1 wet.</summary>
        Moisture,
        /// <summary>Wetness of the ground near water, 0 - 1.</summary>
        GroundWetness,
        /// <summary>0 = grown over, 1 = inside one of the biome's clearings.</summary>
        Clearing,
    }

    private const int Samples = 256;

    [Tooltip("The property of the spot the curve runs over (its horizontal axis).")]
    public Input over = Input.Height;
    [Tooltip("How likely it is there: 1 = as likely as the other rules make it, 0 = never. Horizontal axis: world units for heights and distances, degrees for Slope, 0-1 for the others. Outside the curve its first and last value count.")]
    public AnimationCurve chance = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(100f, 1f), new Keyframe(140f, 0f));

    // The curve as a table: a curve remembers where it was read last, so the worker threads must not share it.
    [System.NonSerialized] private float[] table;
    [System.NonSerialized] private float from, step;

    public override void Prepare()
    {
        var values = new float[Samples];
        float first = 0f, last = 1f;
        if (chance != null && chance.length > 0)
        {
            first = chance[0].time;
            last = Mathf.Max(first + 1e-4f, chance[chance.length - 1].time);
        }
        float width = (last - first) / (Samples - 1);
        for (int i = 0; i < Samples; i++)
            values[i] = chance != null && chance.length > 0 ? Mathf.Clamp01(chance.Evaluate(first + i * width)) : 1f;
        from = first;
        step = width;
        table = values;
    }

    public override float Evaluate(in PlacementSpot spot)
    {
        float[] values = table;
        if (values == null)
            return 1f;
        float at = Mathf.Clamp((Read(spot) - from) / step, 0f, Samples - 1);
        int i = Mathf.Min(Samples - 2, (int)at);
        return Mathf.Lerp(values[i], values[i + 1], at - i);
    }

    private float Read(in PlacementSpot spot)
    {
        switch (over)
        {
            case Input.HeightAboveWater: return spot.HeightAboveWater;
            case Input.Slope: return spot.Slope;
            case Input.WaterDistance: return spot.WaterDistance();
            case Input.WaterDepth: return spot.WaterDepth;
            case Input.CliffDistance: return spot.CliffDistance;
            case Input.Temperature:
                spot.Climate(out float temperature, out _);
                return temperature;
            case Input.Moisture:
                spot.Climate(out _, out float moisture);
                return moisture;
            case Input.GroundWetness: return spot.GroundWetness;
            case Input.Clearing: return spot.Clearing;
            default: return spot.Height;
        }
    }
}
