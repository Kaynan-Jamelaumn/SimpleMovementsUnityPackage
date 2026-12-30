using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pictures of models made by code (<see cref="PropMesh"/>): the icon in the bag shows the very thing that lay on the table. They
/// are painted without a camera or a graphics card, so they are the same everywhere and can be painted on any thread.
/// </summary>
public static class PropIcon
{
    /// <summary>The side of an icon (pixels).</summary>
    public const int Side = 96;

    // Every pixel is looked at this many times each way: smooth edges.
    private const int Fine = 2;

    private static readonly Vector3 Sun = new Vector3(-0.45f, 0.75f, 0.62f).normalized, Sky = new Vector3(0.55f, 0.35f, 0.35f).normalized;
    private static readonly Color Edge = new Color(0.09f, 0.07f, 0.06f, 0.85f);

    /// <summary>
    /// Paints a model as it is seen from its front, a little from above and from the side (<paramref name="turn"/>: degrees down and
    /// round). The picture is see-through where nothing is; its rows go upwards, as a texture's do.
    /// </summary>
    public static Color32[] Paint(PropMesh model, int side = Side, Vector2? turn = null)
    {
        var picture = new Color32[side * side];
        if (model == null || model.IsEmpty)
            return picture;
        Vector2 look = turn ?? new Vector2(24f, -28f);
        Quaternion view = Quaternion.Euler(look.x, 0f, 0f) * Quaternion.Euler(0f, look.y, 0f);

        // Where every point is in the picture: right, up, and towards whoever looks.
        IReadOnlyList<Vector3> points = model.Points;
        var seen = new Vector3[points.Count];
        Vector3 low = Vector3.positiveInfinity, high = Vector3.negativeInfinity;
        for (int i = 0; i < seen.Length; i++)
        {
            // (Its front faces +z, towards the viewer: +x is on the viewer's left.)
            Vector3 p = view * points[i];
            seen[i] = new Vector3(-p.x, p.y, p.z);
            low = Vector3.Min(low, seen[i]);
            high = Vector3.Max(high, seen[i]);
        }
        int fine = side * Fine;
        float room = fine * 0.86f, scale = room / Mathf.Max(0.0001f, Mathf.Max(high.x - low.x, high.y - low.y));
        Vector3 middle = (low + high) * 0.5f;
        for (int i = 0; i < seen.Length; i++)
            seen[i] = new Vector3((seen[i].x - middle.x) * scale + fine * 0.5f, (seen[i].y - middle.y) * scale + fine * 0.5f, seen[i].z);

        var near = new float[fine * fine];
        var colors = new Color[fine * fine];
        for (int i = 0; i < near.Length; i++)
            near[i] = float.NegativeInfinity;
        for (int f = 0; f < PropMesh.Finishes; f++)
        {
            var finish = (PaintFinish)f;
            IReadOnlyList<int> corners = model.Triangles(finish);
            for (int i = 0; i + 2 < corners.Count; i += 3)
            {
                Vector3 normal = view * model.Normals[corners[i]];
                if (normal.z <= 0f)
                    continue;   // it looks away
                Fill(seen[corners[i]], seen[corners[i + 1]], seen[corners[i + 2]], Lit(PropPaint.At(model.UVs[corners[i]]), normal, finish), near, colors, fine);
            }
        }
        Shrink(near, colors, fine, picture, side);
        return picture;
    }

    private static Color Lit(Color color, Vector3 normal, PaintFinish finish)
    {
        if (finish == PaintFinish.Glow)
        {   // (Its colours are kept dark for the light they give.)
            float most = Mathf.Max(0.05f, color.maxColorComponent);
            return Color.Lerp(color / most, Color.white, 0.18f) * (0.68f + 0.36f * Mathf.Max(0f, Vector3.Dot(normal, Sun)));
        }
        float light = 0.5f + 0.52f * Mathf.Max(0f, Vector3.Dot(normal, Sun)) + 0.16f * Mathf.Max(0f, Vector3.Dot(normal, Sky));
        Color c = color * light;
        if (finish == PaintFinish.Glossy || finish == PaintFinish.Metal)
        {
            Vector3 half = (Sun + Vector3.forward).normalized;
            float shine = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(normal, half)), finish == PaintFinish.Metal ? 12f : 28f);
            c += Color.Lerp(Color.white, color, finish == PaintFinish.Metal ? 0.5f : 0f) * (shine * (finish == PaintFinish.Metal ? 0.55f : 0.4f));
        }
        return c;
    }

    /// <summary>A triangle in one colour, in front of what is farther away.</summary>
    private static void Fill(Vector3 a, Vector3 b, Vector3 c, Color color, float[] near, Color[] colors, int side)
    {
        float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
        if (Mathf.Abs(area) < 1e-6f)
            return;
        int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)))), x1 = Mathf.Min(side - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)))), y1 = Mathf.Min(side - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
        color.a = 1f;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float u = ((b.x - px) * (c.y - py) - (b.y - py) * (c.x - px)) / area, v = ((c.x - px) * (a.y - py) - (c.y - py) * (a.x - px)) / area, w = 1f - u - v;
                if (u < 0f || v < 0f || w < 0f)
                    continue;
                float z = u * a.z + v * b.z + w * c.z;
                int i = x + y * side;
                if (z <= near[i])
                    continue;
                near[i] = z;
                colors[i] = color;
            }
    }

    /// <summary>The finished picture: each pixel is what was seen in it, with a dark line round the thing.</summary>
    private static void Shrink(float[] near, Color[] colors, int fine, Color32[] picture, int side)
    {
        int line = Mathf.Max(1, Mathf.RoundToInt(side / 48f));
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                var sum = new Color(0f, 0f, 0f, 0f);
                for (int j = 0; j < Fine; j++)
                    for (int i = 0; i < Fine; i++)
                    {
                        int k = x * Fine + i + (y * Fine + j) * fine;
                        if (near[k] > float.NegativeInfinity)
                            sum += new Color(Mathf.Clamp01(colors[k].r), Mathf.Clamp01(colors[k].g), Mathf.Clamp01(colors[k].b), 1f);
                    }
                float full = sum.a / (Fine * Fine);
                Color c = full > 0f ? new Color(sum.r / sum.a, sum.g / sum.a, sum.b / sum.a, full) : Edge;
                if (full < 1f && Beside(near, fine, x * Fine, y * Fine, line * Fine))
                {   // under its edge, and round it
                    float a = full + (1f - full) * Edge.a;
                    c = new Color((c.r * full + Edge.r * Edge.a * (1f - full)) / a, (c.g * full + Edge.g * Edge.a * (1f - full)) / a, (c.b * full + Edge.b * Edge.a * (1f - full)) / a, a);
                }
                else if (full <= 0f)
                    c = new Color(0f, 0f, 0f, 0f);
                picture[x + y * side] = c;
            }
    }

    private static bool Beside(float[] near, int side, int x, int y, int reach)
    {
        for (int j = -reach; j < Fine + reach; j++)
            for (int i = -reach; i < Fine + reach; i++)
            {
                int px = x + i, py = y + j;
                if (px >= 0 && py >= 0 && px < side && py < side && near[px + py * side] > float.NegativeInfinity)
                    return true;
            }
        return false;
    }

    /// <summary>The icon of a model (main thread; null on a machine without a screen).</summary>
    public static Sprite Of(PropMesh model, string name, int side = Side, Vector2? turn = null)
    {
        if (model == null || model.IsEmpty || GameNet.NetAuthority.IsHeadless)
            return null;
        var texture = new Texture2D(side, side, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        texture.SetPixels32(Paint(model, side, turn));
        texture.Apply(false, true);
        Sprite icon = Sprite.Create(texture, new Rect(0f, 0f, side, side), new Vector2(0.5f, 0.5f), 100f);
        icon.name = name;
        icon.hideFlags = HideFlags.DontSave;
        return icon;
    }
}
