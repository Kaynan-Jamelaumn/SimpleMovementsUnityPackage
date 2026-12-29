using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The water at a point, for swimming and drowning: the generated terrain's oceans, lakes, ponds and rivers (exact
/// per cell, from the loaded chunks' water maps) and hand-placed <see cref="SwimmableWater"/> volumes (pools, a lake in a
/// city or a dungeon). Main thread only.
/// </summary>
public static class WaterQuery
{
    private static readonly List<SwimmableWater> volumes = new List<SwimmableWater>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => volumes.Clear();

    internal static void Register(SwimmableWater volume)
    {
        if (volume != null && !volumes.Contains(volume))
            volumes.Add(volume);
    }

    internal static void Unregister(SwimmableWater volume) => volumes.Remove(volume);

    /// <summary>
    /// The water around <paramref name="position"/> (a character's feet), if any: its surface height and the height
    /// of the bottom under it. <paramref name="who"/> is the character asking - the terrain's water only counts for
    /// characters on the streamed terrain (not inside a dungeon standing over a lake of the world above).
    /// </summary>
    public static bool TryGetWater(Vector3 position, GameObject who, out float surface, out float bottom)
    {
        surface = float.NaN;
        bottom = float.NaN;

        // Hand-placed volumes first (they are where they are, in any scene).
        for (int i = volumes.Count - 1; i >= 0; i--)
        {
            SwimmableWater v = volumes[i];
            if (v == null)
            {
                volumes.RemoveAt(i);
                continue;
            }
            if (who != null && v.gameObject.scene != who.scene)
                continue;
            if (v.TryGetWater(position, out surface, out bottom))
                return true;
        }

        if (!StreamedGround.Applies(who))
            return false;
        if (LoadedTerrain.WaterAt(position.x, position.z, out surface) == WaterBodyType.None || float.IsNaN(surface))
            return false;
        if (!LoadedTerrain.TryGetHeight(position.x, position.z, out bottom))
            bottom = surface - 100f;
        // Below the bottom (in a cave, under the terrain): not in this water.
        if (position.y < bottom - 2f)
            return false;
        return true;
    }

    /// <summary>
    /// Height of the water's moving surface at a position, waves included: for something that floats on it. The same water as
    /// <see cref="TryGetWater"/> finds, which only knows the still one. Water without waves of the custom water system stands still here, too.
    /// </summary>
    public static bool TryGetMovingSurface(Vector3 position, GameObject who, out float surface)
    {
        if (!TryGetWater(position, who, out surface, out _))
            return false;
        for (int i = 0; i < WaterBasin.All.Count; i++)
        {
            WaterBasin basin = WaterBasin.All[i];
            if (basin != null && (who == null || basin.gameObject.scene == who.scene) && basin.TryGetWater(position, out float level, out _) && level == surface)
            {
                surface = basin.SurfaceAt(position);
                return true;
            }
        }
        if (GeneratedWater.TryGetSurface(position.x, position.z, out float moving) && LoadedTerrain.WaterAt(position.x, position.z, out float still) != WaterBodyType.None && still == surface)
            surface = moving;
        return true;
    }

    /// <summary>True when <paramref name="point"/> (a head, an eye) is under the water surface.</summary>
    public static bool IsUnderwater(Vector3 point, GameObject who) =>
        TryGetWater(point, who, out float surface, out _) && point.y < surface;
}
