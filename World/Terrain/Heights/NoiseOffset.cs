using UnityEngine;

/// <summary>Where in the noise a world looks (see <see cref="Of"/>).</summary>
public static class NoiseOffset
{
    // Mathf.PerlinNoise repeats after so many units.
    private const float Period = 256f;

    /// <summary>
    /// An offset for Mathf.PerlinNoise that shows the same part of the noise, but is as small as it can be. With a large one a float has no digits left
    /// for the place itself: a world's seed can be any number (the hub world's go up to two billion), and coastlines, climate and the
    /// borders of biomes came out in steps of up to a hundred units. A small offset stays what it is.
    /// </summary>
    public static float Of(float offset) => offset >= 0f && offset <= Period ? offset : Mathf.Repeat(offset, Period) + Period;
}
