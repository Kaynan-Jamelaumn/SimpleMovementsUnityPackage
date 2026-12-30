using UnityEngine;

/// <summary>
/// How far the cells of a chunk are from the coastline. The coast field (<see cref="OceanGenerator.LandSide"/>) only tells which side of it a place
/// is on: right at the coast it may change several times faster than usual, and slower again a few units further out.
/// </summary>
internal static class CoastDistance
{
    /// <summary>The distance of every cell in units; exact up to <paramref name="reach"/>, more than that means it is further away. Null = no coast in the area.</summary>
    public static float[] Measure(float[] landSide, int size, float reach)
    {
        bool land = false, sea = false;
        for (int i = 0; i < landSide.Length && !(land && sea); i++)
            if (landSide[i] < 0f)
                sea = true;
            else
                land = true;
        if (!land || !sea)
            return null;

        // The cells beside the coastline: it runs between them and the next cell, nearer to the one with the smaller value.
        var distance = new float[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = y * size + x;
                float nearest = reach + 1f;
                if (x > 0) nearest = Mathf.Min(nearest, Crossing(landSide[i], landSide[i - 1]));
                if (x < size - 1) nearest = Mathf.Min(nearest, Crossing(landSide[i], landSide[i + 1]));
                if (y > 0) nearest = Mathf.Min(nearest, Crossing(landSide[i], landSide[i - size]));
                if (y < size - 1) nearest = Mathf.Min(nearest, Crossing(landSide[i], landSide[i + size]));
                distance[i] = nearest;
            }

        // From there on, step by step: once down the grid and once up again.
        const float Diagonal = 1.41421356f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = y * size + x;
                float d = distance[i];
                if (x > 0) d = Mathf.Min(d, distance[i - 1] + 1f);
                if (y > 0) d = Mathf.Min(d, distance[i - size] + 1f);
                if (x > 0 && y > 0) d = Mathf.Min(d, distance[i - size - 1] + Diagonal);
                if (x < size - 1 && y > 0) d = Mathf.Min(d, distance[i - size + 1] + Diagonal);
                distance[i] = d;
            }
        for (int y = size - 1; y >= 0; y--)
            for (int x = size - 1; x >= 0; x--)
            {
                int i = y * size + x;
                float d = distance[i];
                if (x < size - 1) d = Mathf.Min(d, distance[i + 1] + 1f);
                if (y < size - 1) d = Mathf.Min(d, distance[i + size] + 1f);
                if (x < size - 1 && y < size - 1) d = Mathf.Min(d, distance[i + size + 1] + Diagonal);
                if (x > 0 && y < size - 1) d = Mathf.Min(d, distance[i + size - 1] + Diagonal);
                distance[i] = d;
            }
        return distance;
    }

    // How far from the first of two neighbouring cells the coastline is, if it runs between them.
    private static float Crossing(float here, float there) =>
        here < 0f == there < 0f ? float.PositiveInfinity : Mathf.Abs(here) / Mathf.Max(1e-9f, Mathf.Abs(here) + Mathf.Abs(there));
}
