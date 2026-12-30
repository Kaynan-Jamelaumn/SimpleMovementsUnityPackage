using System;

/// <summary>
/// Sizes and matrices of the depth pyramid the GPU tests grass against (see SimpleMovementsGrassDepth.compute). Pure C#,
/// unit-tested outside Unity (see GrassDepthMathTests).
/// </summary>
public static class GrassDepthMath
{
    /// <summary>Longest side of the first level: enough for tufts, and the same cost on every screen.</summary>
    public const int MaxSide = 512;

    /// <summary>
    /// How much larger to make a tuft's box when testing it, metres: things that move (doors, characters, leaves) are where
    /// they were in the last picture. With the coarse squares of the pyramid it is enough for a car at 20 m/s and 60
    /// pictures a second; at 30 a few pixels of grass can come one picture late beside it.
    /// </summary>
    public const float Margin = 0.05f;

    /// <summary>One side of the pyramid's first level: the largest power of two up to half the picture's side.</summary>
    public static int Side(int pixels)
    {
        int side = 1;
        while (side * 4 <= pixels && side < MaxSide) side *= 2;
        return side;
    }

    /// <summary>Levels down to a single texel.</summary>
    public static int Levels(int width, int height)
    {
        int levels = 1;
        for (int side = Math.Max(width, height); side > 1; side /= 2) levels++;
        return levels;
    }

    // Matrices are 16 numbers, column after column, as in Unity's Matrix4x4 (m[row + 4 * column]). In double precision:
    // far from the world's origin, floats lose the centimetres.

    /// <summary>
    /// The matrix from the world to a camera's picture as the pyramid has it: x and y from -1 to 1 (up), z 1 at the near
    /// plane and 0 at the far plane. <paramref name="projection"/> as Camera.projectionMatrix gives it (the same on every
    /// graphics API: z from -1 to 1), <paramref name="view"/> as Camera.worldToCameraMatrix does.
    /// </summary>
    public static void Picture(double[] projection, double[] view, double[] to)
    {
        for (int c = 0; c < 4; c++)
        {
            double v0 = view[c * 4], v1 = view[c * 4 + 1], v2 = view[c * 4 + 2], v3 = view[c * 4 + 3];
            double x = 0, y = 0, z = 0, w = 0;
            for (int k = 0; k < 4; k++)
            {
                double v = k == 0 ? v0 : k == 1 ? v1 : k == 2 ? v2 : v3;
                x += projection[k * 4] * v;
                y += projection[k * 4 + 1] * v;
                z += projection[k * 4 + 2] * v;
                w += projection[k * 4 + 3] * v;
            }
            to[c * 4] = x;
            to[c * 4 + 1] = y;
            to[c * 4 + 2] = 0.5 * (w - z);
            to[c * 4 + 3] = w;
        }
    }

    /// <summary>From one picture's places to another's: <paramref name="to"/> times the inverse of <paramref name="from"/>. False when there is none.</summary>
    public static bool Between(double[] from, double[] to, double[] result)
    {
        // Solves result * from = to, row by row: from' * result' = to' with row swaps. Rows of eight: from', then to'.
        Span<double> a = stackalloc double[32];
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
            {
                a[r * 8 + c] = from[r * 4 + c];
                a[r * 8 + c + 4] = to[r * 4 + c];
            }
        for (int i = 0; i < 4; i++)
        {
            int best = i;
            for (int r = i + 1; r < 4; r++)
                if (Math.Abs(a[r * 8 + i]) > Math.Abs(a[best * 8 + i])) best = r;
            double pivot = a[best * 8 + i];
            if (!(Math.Abs(pivot) > 1e-300) || double.IsInfinity(pivot)) return false;
            for (int c = 0; c < 8; c++)
            {
                double swap = a[i * 8 + c];
                a[i * 8 + c] = a[best * 8 + c] / pivot;
                if (best != i) a[best * 8 + c] = swap;
            }
            for (int r = 0; r < 4; r++)
            {
                double f = a[r * 8 + i];
                if (r == i || f == 0) continue;
                for (int c = 0; c < 8; c++) a[r * 8 + c] -= f * a[i * 8 + c];
            }
        }
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 4; c++)
            {
                double v = a[r * 8 + c + 4];    // result'
                if (double.IsNaN(v) || double.IsInfinity(v)) return false;
                result[r * 4 + c] = v;
            }
        return true;
    }
}
