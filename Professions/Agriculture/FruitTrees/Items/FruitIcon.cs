using System;
using UnityEngine;

/// <summary>
/// Paints the pictures of the fruit in the bag from the shapes of the fruit themselves, without a camera or a graphics card (so
/// they are the same everywhere). They are drawn as the fruit on the trees are, like a comic: light and shade with a hard edge,
/// a white spot on the skin, ink lines round the fruit and between its parts.
/// </summary>
public static class FruitIcon
{
    // Every pixel is looked at this many times each way: smooth edges.
    private const int Fine = 3;
    private static readonly Vector3 Sun = new Vector3(-0.52f, 0.66f, 0.62f).normalized;
    private static readonly Color Line = new Color(0.10f, 0.05f, 0.07f, 1f);

    /// <summary>The picture of a fruit, ripe: <paramref name="side"/> pixels each way, its rows going upwards as a texture's do.</summary>
    public static Color32[] Paint(TreeFruit fruit, int variety, int side)
    {
        var mesh = new LowPolyFruitMesh();
        LowPolyFruitBuilder.BuildItem(mesh, fruit, variety, 0.8f, onGround: false);
        return Paint(mesh, side, Look(fruit));
    }

    /// <summary>From where a fruit is looked at (degrees down, round, and leaning): a bunch hangs across the picture, corner to corner.</summary>
    private static Vector3 Look(TreeFruit fruit)
    {
        switch (fruit)
        {
            case TreeFruit.Cherry: return new Vector3(62f, 0f, -52f);
            case TreeFruit.Lemon: return new Vector3(26f, 16f, -24f);
            case TreeFruit.Starfruit: return new Vector3(38f, 12f, -34f);
            case TreeFruit.Emberfruit: return new Vector3(30f, 10f, -40f);
            case TreeFruit.Gemfruit: return new Vector3(26f, 14f, -46f);
            case TreeFruit.Redcurrant:
            case TreeFruit.Blueberry:
            case TreeFruit.Raspberry:
            case TreeFruit.Blackberry:
            case TreeFruit.Frostberry:
            case TreeFruit.Glowberry: return new Vector3(48f, 0f, -50f);
            case TreeFruit.Coconut: return new Vector3(34f, 30f, 8f);
            default: return new Vector3(20f, -28f, 6f);
        }
    }

    /// <summary>Paints any fruit shape, turned by <paramref name="look"/> (degrees: down, round, and leaning in the picture).</summary>
    public static Color32[] Paint(LowPolyFruitMesh mesh, int side, Vector3 look)
    {
        var picture = new Color32[side * side];
        if (mesh == null || mesh.TriangleCount == 0)
            return picture;
        Quaternion view = Quaternion.Euler(0f, 0f, look.z) * Quaternion.Euler(look.x, 0f, 0f) * Quaternion.Euler(0f, look.y, 0f);
        int points = mesh.Vertices.Count, fine = side * Fine;
        var seen = new Vector3[points];
        var faces = new Vector3[points];
        Vector3 low = Vector3.one * float.MaxValue, high = Vector3.one * float.MinValue;
        for (int i = 0; i < points; i++)
        {
            // (Its front faces +z, towards the viewer: +x is on the viewer's left.)
            Vector3 p = view * mesh.Vertices[i], n = view * mesh.Normals[i];
            seen[i] = new Vector3(-p.x, p.y, p.z);
            faces[i] = new Vector3(-n.x, n.y, n.z);
            low = Vector3.Min(low, seen[i]);
            high = Vector3.Max(high, seen[i]);
        }
        float scale = fine * 0.86f / Mathf.Max(0.0001f, Mathf.Max(high.x - low.x, high.y - low.y));
        Vector3 middle = (low + high) * 0.5f;
        for (int i = 0; i < points; i++)
            seen[i] = new Vector3((seen[i].x - middle.x) * scale + fine * 0.5f, (seen[i].y - middle.y) * scale + fine * 0.5f, seen[i].z * scale);

        var near = new float[fine * fine];
        var colours = new Color[fine * fine];
        var normals = new Vector3[fine * fine];
        for (int i = 0; i < near.Length; i++)
            near[i] = float.NegativeInfinity;
        for (int t = 0; t + 2 < mesh.Triangles.Count; t += 3)
            Fill(mesh, seen, faces, mesh.Triangles[t], mesh.Triangles[t + 1], mesh.Triangles[t + 2], near, colours, normals, fine);
        for (int i = 0; i < near.Length; i++)
            if (near[i] > float.NegativeInfinity)
                colours[i] = InkedBetween(near, normals[i], fine, i % fine, i / fine) ? Line : Lit(colours[i], normals[i], Shade(near, normals[i], fine, i % fine, i / fine));
        Shrink(near, colours, fine, picture, side);
        return picture;
    }

    private static void Fill(LowPolyFruitMesh mesh, Vector3[] seen, Vector3[] faces, int ia, int ib, int ic, float[] near, Color[] colours, Vector3[] normals, int side)
    {
        Vector3 a = seen[ia], b = seen[ib], c = seen[ic];
        float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
        if (Mathf.Abs(area) < 1e-6f)
            return;
        Color ca = Of(mesh, ia), cb = Of(mesh, ib), cc = Of(mesh, ic);
        // Cut like a gem: the facet's own normal, towards the viewer.
        bool cut = mesh.Colors[ia].a == LowPolyFruitMesh.CutSkin;
        Vector3 flat = Vector3.Cross(b - a, c - a);
        flat = (flat.z < 0f ? -flat : flat) / Mathf.Max(1e-6f, flat.magnitude);
        int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)))), x1 = Mathf.Min(side - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
        int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)))), y1 = Mathf.Min(side - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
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
                colours[i] = ca * u + cb * v + cc * w;
                Vector3 n = cut ? flat : faces[ia] * u + faces[ib] * v + faces[ic] * w;
                normals[i] = n / Mathf.Max(1e-6f, n.magnitude);
            }
    }

    /// <summary>A point's colour on the palette; its alpha: 0 stalk and leaves, 1 skin, 2 skin that gives light of its own.</summary>
    private static Color Of(LowPolyFruitMesh mesh, int i)
    {
        Color c = mesh.Colors[i];
        LowPolyFruitPalette.At(mesh.Uvs[i], out FruitRamp ramp, out _, out _);
        bool skin = mesh.Colors[i].a > 127;
        // (Stalks and leaves are shaded by the way they face already: a drawing shades them once.)
        float k = skin ? 1f : 1.22f;
        return new Color(c.r * k, c.g * k, c.b * k, !skin ? 0f : LowPolyFruitPalette.Glows(ramp) ? 2f : 1f);
    }

    /// <summary>Does another part of the fruit end right in front of this point? There is a line, as round the whole.</summary>
    private static bool InkedBetween(float[] near, Vector3 normal, int side, int x, int y)
    {
        float step = side * 0.03f;
        int reach = Mathf.Max(1, side / 110);
        for (int j = -reach; j <= reach; j++)
            for (int i = -reach; i <= reach; i++)
            {
                int px = x + i, py = y + j;
                if (i * i + j * j <= reach * reach && px >= 0 && py >= 0 && px < side && py < side && InFront(near, normal, side, x, y, px, py) > step)
                    return true;
            }
        return false;
    }

    /// <summary>
    /// How far what is seen at another point stands out in front of this one's surface, if that went on straight: 0 or less on a
    /// round body, however steeply it falls away.
    /// </summary>
    private static float InFront(float[] near, Vector3 normal, int side, int x, int y, int px, int py) =>
        near[px + py * side] - near[x + y * side] + (normal.x * (px - x) + normal.y * (py - y)) / Mathf.Max(0.08f, normal.z);

    /// <summary>How much of the light other parts of the fruit take from a point: hollows and gaps between berries are darker.</summary>
    private static float Shade(float[] near, Vector3 normal, int side, int x, int y)
    {
        float hidden = 0f;
        int reach = Mathf.Max(2, side / 34);
        for (int k = 0; k < 8; k++)
        {
            float a = k * Mathf.PI / 4f + 0.3f;
            for (int ring = 1; ring <= 2; ring++)
            {
                int px = x + Mathf.RoundToInt(Mathf.Cos(a) * reach * ring), py = y + Mathf.RoundToInt(Mathf.Sin(a) * reach * ring);
                if (px < 0 || py < 0 || px >= side || py >= side)
                    continue;
                float there = InFront(near, normal, side, x, y, px, py);
                if (there > reach * 0.25f && there < reach * 9f)
                    hidden += Mathf.Clamp01(there / (reach * 2.5f));
            }
        }
        return 1f - 0.52f * Mathf.Clamp01(hidden / 8f);
    }

    /// <summary>The colour of a place in a comic: in the shade, in the light, in the brightest patch, or the white spot.</summary>
    private static Color Lit(Color colour, Vector3 normal, float open)
    {
        float facing = Vector3.Dot(normal, Sun), mirror = Vector3.Dot(normal, (Sun + Vector3.forward).normalized);
        bool skin = colour.a > 0.5f, glows = colour.a > 1.5f, lit = facing > 0.06f && open > 0.74f;
        if (skin && lit && mirror > 0.966f)
            return new Color(1f, 0.985f, 0.95f, 1f);
        if (!lit && !glows)
            return new Color(colour.r * 0.66f, colour.g * 0.58f, colour.b * 0.74f, 1f);
        if (facing < 0.72f)
            return new Color(colour.r * 1.06f, colour.g * 1.04f, colour.b * 0.98f, 1f);
        const float Much = 0.55f;
        return new Color(Mathf.Lerp(colour.r * 1.06f, Mathf.Min(1f, colour.r * 1.22f + 0.05f), Much), Mathf.Lerp(colour.g * 1.04f, Mathf.Min(1f, colour.g * 1.22f + 0.05f), Much),
            Mathf.Lerp(colour.b * 0.98f, Mathf.Min(1f, colour.b * 1.22f + 0.05f), Much), 1f);
    }

    /// <summary>The finished picture: each pixel is what was seen in it, with a dark line round the fruit.</summary>
    private static void Shrink(float[] near, Color[] colours, int fine, Color32[] picture, int side)
    {
        float line = Mathf.Max(1f, side / 44f) * Fine;
        int reach = Mathf.CeilToInt(line);
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float r = 0f, g = 0f, b = 0f, full = 0f, ring = 0f;
                for (int j = 0; j < Fine; j++)
                    for (int i = 0; i < Fine; i++)
                    {
                        int px = x * Fine + i, py = y * Fine + j, k = px + py * fine;
                        if (near[k] > float.NegativeInfinity)
                        {
                            r += Mathf.Clamp01(colours[k].r);
                            g += Mathf.Clamp01(colours[k].g);
                            b += Mathf.Clamp01(colours[k].b);
                            full += 1f;
                        }
                        else if (Beside(near, fine, px, py, reach, line))
                            ring += 1f;
                    }
                const float Looks = Fine * Fine;
                float alpha = (full + ring * Line.a) / Looks;
                if (alpha <= 0f)
                    continue;
                float ink = ring * Line.a / Looks / alpha, own = 1f - ink;
                picture[x + y * side] = new Color(full > 0f ? r / full * own + Line.r * ink : Line.r, full > 0f ? g / full * own + Line.g * ink : Line.g,
                    full > 0f ? b / full * own + Line.b * ink : Line.b, alpha);
            }
    }

    private static bool Beside(float[] near, int side, int x, int y, int reach, float line)
    {
        float most = line * line;
        for (int j = -reach; j <= reach; j++)
            for (int i = -reach; i <= reach; i++)
            {
                int px = x + i, py = y + j;
                if (i * i + j * j <= most && px >= 0 && py >= 0 && px < side && py < side && near[px + py * side] > float.NegativeInfinity)
                    return true;
            }
        return false;
    }
}
