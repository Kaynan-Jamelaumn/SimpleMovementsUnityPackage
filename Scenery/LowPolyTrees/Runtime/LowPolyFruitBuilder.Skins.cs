using System;
using UnityEngine;

// The fruit of the trees and the berry bushes: apples with a dimple round the stalk and a lobed foot, necked pears, pairs of
// cherries, plums and peaches with their seam, oranges, lemons, three-sided coconuts, bunches of blueberries, trusses of
// raspberries and blackberries, strings of redcurrants, and the fantasy fruit. Their bodies are smooth - few triangles, points
// shared by the faces round them - and every point takes its colour from between the two sides of the fruit's skin
// (LowPolyFruitPalette.IsSkin): red cheeks run into gold, bloom lies on the plums, some berries of a bunch are not ripe yet.
public static partial class LowPolyFruitBuilder
{
    /// <summary>Finer than any tree's fruit: a fruit as an item, seen from close by (see <see cref="BuildItem"/>).</summary>
    private const TreeDetail Fine = (TreeDetail)3;

    private static int Steps(TreeDetail detail, int low, int high, int ultra, int fine) =>
        detail == TreeDetail.Low ? low : detail == TreeDetail.High ? high : detail == TreeDetail.Ultra ? ultra : fine;

    // ------------------------------------------------------------------ a fruit as an item

    /// <summary>
    /// Fills <paramref name="mesh"/> with one fruit as an item that lies in the world or in a hand: a single fruit standing with
    /// its stalk up, a bunch lying on its side, always with its leaf, its lowest point at y = 0, as big as a full-grown one on
    /// the tree. Finer than the fruit drawn on the trees. With <paramref name="onGround"/> the fruit itself lies on the ground and a
    /// leaf that would hold it up is pressed flat; without it the leaf hangs as it grew (for a picture of it).
    /// </summary>
    public static void BuildItem(LowPolyFruitMesh mesh, TreeFruit kind, int variety, float ripeness = 0.8f, bool onGround = true)
    {
        mesh.Clear();
        if (kind == TreeFruit.None)
            return;
        bool own = IsTreeFruit(kind);
        Template t = TemplateFor(kind, own ? Fine : TreeDetail.Ultra, own || LeafChance(kind) > 0f ? FormFruitWithLeaf : FormFor(kind, ripeness, 0f));
        // Standing: as it hangs. Lying: the side that turns up (z of a pair or a bunch) up, its stalk to one side.
        Vector3 bx = Vector3.right, by = Vector3.up, bz = Vector3.forward;
        if (t.RestsOnZ || kind == TreeFruit.Lemon || kind == TreeFruit.Starfruit || kind == TreeFruit.Emberfruit || kind == TreeFruit.Gemfruit || !own)
        {
            by = new Vector3(0.94f, 0.12f, 0.32f).normalized;
            bz = Vector3.Cross(Vector3.Cross(by, Vector3.up).normalized, by).normalized;
            bx = Vector3.Cross(by, bz);
        }
        Place(mesh, t, kind, variety, bx, by, bz, Vector3.zero, 1f, ripeness, FruitShow.Fruit);
        Vector3 min = Vector3.one * float.MaxValue, max = Vector3.one * float.MinValue;
        float skin = float.MaxValue;
        for (int i = 0; i < mesh.Vertices.Count; i++)
        {
            Vector3 v = mesh.Vertices[i];
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
            if (mesh.Colors[i].a > 0)
                skin = Mathf.Min(skin, v.y);
        }
        bool press = onGround && skin < float.MaxValue && skin > min.y;
        var move = new Vector3(-(min.x + max.x) * 0.5f, -(press ? skin : min.y), -(min.z + max.z) * 0.5f);
        for (int i = 0; i < mesh.Vertices.Count; i++)
            mesh.Vertices[i] += move;
        if (press)
            PressFlat(mesh);
    }

    /// <summary>What is below the ground comes to lie on it (a leaf; flat facets, three corners each).</summary>
    private static void PressFlat(LowPolyFruitMesh mesh)
    {
        const float above = 0.0015f;
        for (int t = 0; t < mesh.Triangles.Count; t += 3)
        {
            int a = mesh.Triangles[t], b = mesh.Triangles[t + 1], c = mesh.Triangles[t + 2];
            if (Mathf.Min(mesh.Vertices[a].y, Mathf.Min(mesh.Vertices[b].y, mesh.Vertices[c].y)) >= 0f)
                continue;
            foreach (int i in new[] { a, b, c })
                if (mesh.Vertices[i].y < above)
                    mesh.Vertices[i] = new Vector3(mesh.Vertices[i].x, above, mesh.Vertices[i].z);
            Vector3 n = Vector3.Cross(mesh.Vertices[b] - mesh.Vertices[a], mesh.Vertices[c] - mesh.Vertices[a]);
            float size = Mathf.Sqrt(n.sqrMagnitude);
            if (size > 1e-12f)
                mesh.Normals[a] = mesh.Normals[b] = mesh.Normals[c] = n / size;
        }
    }

    /// <summary>Is it the fruit of a tree or a berry bush (rather than a herb's, a flower's, a vegetable's produce)?</summary>
    public static bool IsTreeFruit(TreeFruit kind) =>
        kind > TreeFruit.None && kind < TreeFruit.Chamomile || kind >= TreeFruit.Moonfruit && kind <= TreeFruit.Glowberry;

    // ------------------------------------------------------------------ smooth bodies

    private static readonly System.Collections.Generic.List<Vector2> Outline = new System.Collections.Generic.List<Vector2>();
    private static readonly System.Collections.Generic.List<float> Along = new System.Collections.Generic.List<float>();

    /// <summary>
    /// A smooth body turned round <paramref name="axis"/>: <paramref name="profile"/> is its outline (distance from the axis,
    /// height, both in units of <paramref name="radius"/>) from its foot to its top, run through in a smooth curve of
    /// <paramref name="rings"/> steps, <paramref name="sides"/> points round. <paramref name="shape"/> moves each point (its angle
    /// round the body, how far up the outline it is, the point in those units); <paramref name="paint"/> says how it is coloured
    /// (angle, how far up, which way it faces): how much riper (or less) than the fruit it looks, and where it lies between
    /// the side the sun has coloured (0) and the side in the leaves (1). With <paramref name="knobbly"/> every other point round
    /// and up is a bump of its own: the faces between them meet in the hollows.
    /// </summary>
    private static void Round(Template t, Vector3 centre, Vector3 axis, float radius, Vector2[] profile, int rings, int sides,
        Func<float, float, Vector3, Vector3> shape, Func<float, float, Vector3, Vector2> paint, bool knobbly = false)
    {
        // The outline as a smooth curve, and how long it is up to each of its points.
        Outline.Clear();
        Along.Clear();
        const int Fineness = 6;
        for (int i = 0; i + 1 < profile.Length; i++)
        {
            Vector2 before = profile[Mathf.Max(0, i - 1)], a = profile[i], b = profile[i + 1], after = profile[Mathf.Min(profile.Length - 1, i + 2)];
            for (int k = 0; k < Fineness; k++)
            {
                float u = k / (float)Fineness, u2 = u * u, u3 = u2 * u;
                Vector2 p = (a * 2f + (b - before) * u + (before * 2f - a * 5f + b * 4f - after) * u2 + (a * 3f - before - b * 3f + after) * u3) * 0.5f;
                Outline.Add(new Vector2(Mathf.Max(0f, p.x), p.y));
            }
        }
        Outline.Add(profile[profile.Length - 1]);
        float length = 0f;
        for (int i = 0; i < Outline.Count; i++)
        {
            if (i > 0)
                length += (Outline[i] - Outline[i - 1]).magnitude;
            Along.Add(length);
        }

        axis = axis.normalized;
        Vector3 x = Mathf.Abs(axis.y) > 0.999f ? Vector3.right : TreeShapes.AnyPerpendicular(axis);
        Vector3 z = Vector3.Cross(x, axis);
        int first = t.Points.Count;
        int at = 0;
        for (int ring = 0; ring <= rings; ring++)
        {
            float want = length * ring / rings;
            while (at + 2 < Outline.Count && Along[at + 1] < want)
                at++;
            float part = Along[at + 1] > Along[at] ? Mathf.Clamp01((want - Along[at]) / (Along[at + 1] - Along[at])) : 0f;
            Vector2 o = Vector2.Lerp(Outline[at], Outline[at + 1], part);
            float up = ring / (float)rings;
            int points = ring == 0 || ring == rings ? 1 : sides;
            for (int k = 0; k < points; k++)
            {
                float angle = points == 1 ? 0f : k * Mathf.PI * 2f / sides;
                var p = new Vector3(Mathf.Cos(angle) * o.x, o.y, Mathf.Sin(angle) * o.x);
                if (points == 1)
                    p.x = p.z = 0f;
                if (shape != null)
                    p = shape(angle, up, p);
                t.Points.Add(centre + (x * p.x + axis * p.y + z * p.z) * radius);
                t.PointNormals.Add(Vector3.zero);
                t.Paint.Add(new Vector2(angle, up));
            }
        }
        // The faces: a fan at its foot, bands of two triangles each, a fan at its top.
        int pole = first + 1 + (rings - 1) * sides;
        int Index(int ring, int k) => first + 1 + (ring - 1) * sides + k % sides;
        for (int k = 0; k < sides; k++)
        {
            SkinFace(t, first, Index(1, k), Index(1, k + 1));
            for (int ring = 1; ring + 1 < rings; ring++)
            {
                int a = Index(ring, k), b = Index(ring, k + 1), c = Index(ring + 1, k), d = Index(ring + 1, k + 1);
                bool other = knobbly && (ring + k) % 2 != 0;
                SkinFace(t, a, c, other ? d : b);
                SkinFace(t, other ? a : b, other ? d : c, other ? b : d);
            }
            SkinFace(t, Index(rings - 1, k), pole, Index(rings - 1, k + 1));
        }
        for (int i = first; i < t.Points.Count; i++)
        {
            Vector3 n = t.PointNormals[i];
            float m = Mathf.Sqrt(n.sqrMagnitude);
            n = m > 0f ? n / m : axis;
            t.PointNormals[i] = n;
            Vector2 place = t.Paint[i];
            t.Paint[i] = paint != null ? paint(place.x, place.y, n) : new Vector2(0f, 0.3f);
        }
    }

    /// <summary>A face of the smooth skin; each of its corners' normals leans towards it, the larger it is the more.</summary>
    private static void SkinFace(Template t, int a, int b, int c)
    {
        Vector3 pa = t.Points[a];
        Vector3 n = Vector3.Cross(t.Points[b] - pa, t.Points[c] - pa);
        if (n.sqrMagnitude < 1e-18f)
            return;
        t.Faces.Add(a);
        t.Faces.Add(b);
        t.Faces.Add(c);
        t.PointNormals[a] += n;
        t.PointNormals[b] += n;
        t.PointNormals[c] += n;
    }

    /// <summary>0 below <paramref name="from"/>, 1 above <paramref name="to"/>, a smooth step between them.</summary>
    private static float Soft(float from, float to, float v)
    {
        float u = Mathf.Clamp01((v - from) / (to - from));
        return u * u * (3f - 2f * u);
    }

    /// <summary>A lasting random number (-1 to 1) for a point of a skin: the mottling of the fruit.</summary>
    private static float Mottle(int kind, float angle, float up)
    {
        int h = TreeRandom.Hash(kind * 977 + 13, Mathf.RoundToInt(angle * 40f), Mathf.RoundToInt(up * 60f));
        return ((h & 0xFFFF) / 65535f) * 2f - 1f;
    }

    /// <summary>How far an angle is from another, 0 to pi.</summary>
    private static float Away(float angle, float from)
    {
        float d = Mathf.Repeat(angle - from, Mathf.PI * 2f);
        return d > Mathf.PI ? Mathf.PI * 2f - d : d;
    }

    /// <summary>A bent stalk from the spot down into the fruit, thicker where it sits on the twig.</summary>
    private static void Stalk(Template t, TreeRandom rng, TreeDetail detail, Vector3 foot, float radius, Vector3 bow)
    {
        int sides = Steps(detail, 3, 4, 5, 7);
        Vector3 top = new Vector3(0f, 0.004f, 0f);
        Vector3 mid = (top + foot) * 0.5f + bow;
        t.Add(detail == TreeDetail.Low
            ? TreeShapes.Tube(new[] { top, foot }, new[] { radius * 1.3f, radius }, sides, 0f, rng)
            : TreeShapes.Tube(new[] { top, Vector3.Lerp(top, mid, 0.55f) + bow * 0.2f, mid, foot }, new[] { radius * 1.55f, radius * 1.1f, radius * 0.95f, radius * 1.05f }, sides, 0f, rng), FruitPart.Stem);
    }

    /// <summary>The leaves at a fruit's stalk, spread over it: one, and at the finer details smaller ones beside it.</summary>
    private static void StalkLeaves(Template t, TreeDetail detail, float length, bool more = true)
    {
        int sections = Steps(detail, 2, 3, 3, 6);
        Blade(t, new Vector3(0.001f, 0.001f, 0f), new Vector3(0.8f, 0.4f, 0.42f), new Vector3(-0.3f, 0.95f, 0f), length, length * 0.46f, sections, -0.8f, 0.32f, FruitPart.Leaf, 0.0014f, 0.42f, 0.04f);
        if (!more || detail == TreeDetail.Low)
            return;
        Blade(t, new Vector3(0f, 0.002f, -0.001f), new Vector3(0.42f, 0.34f, -0.82f), new Vector3(-0.1f, 0.95f, 0.25f), length * 0.8f, length * 0.38f, sections, -0.75f, 0.3f, FruitPart.Leaf, 0.0014f, 0.42f, 0.04f);
        if (detail == Fine)
            return;
        Blade(t, new Vector3(-0.001f, 0.002f, 0f), new Vector3(-0.6f, 0.42f, 0.66f), new Vector3(0.25f, 0.95f, -0.2f), length * 0.66f, length * 0.32f, 2, -0.6f, 0.3f, FruitPart.Leaf, 0.0014f, 0.42f, 0.04f);
    }

    /// <summary>The dried remains of the flower at a fruit's foot: a little dark star.</summary>
    private static void Star(Template t, TreeRandom rng, TreeDetail detail, Vector3 at, Vector3 out_, float radius, float height)
    {
        if (detail == TreeDetail.Low)
            return;
        t.Add(TreeShapes.Revolve(at, out_, new[] { V(0f, -height * 0.5f), V(radius, height * 0.35f), V(radius * 0.45f, height * 0.5f), V(0f, height * 0.15f) }, 5, 0f, rng), FruitPart.Calyx);
    }

    // ------------------------------------------------------------------ the fruit

    /// <summary>Makes the shape of a tree's or a bush's fruit, its stalk's top at the origin, hanging down the y axis.</summary>
    private static void MakeTreeFruit(Template t, TreeFruit kind, TreeDetail detail, bool leaf, TreeRandom rng)
    {
        switch (kind)
        {
            case TreeFruit.Apple: Apple(t, rng, detail, leaf); break;
            case TreeFruit.Pear: Pear(t, rng, detail, leaf); break;
            case TreeFruit.Cherry: Cherries(t, rng, detail, leaf); break;
            case TreeFruit.Plum: Plum(t, rng, detail, leaf); break;
            case TreeFruit.Peach: Peach(t, rng, detail, leaf); break;
            case TreeFruit.Orange: Orange(t, rng, detail, leaf); break;
            case TreeFruit.Lemon: Lemon(t, rng, detail, leaf); break;
            case TreeFruit.Coconut: Coconut(t, rng, detail); break;
            case TreeFruit.Blueberry: Bunch(t, rng, detail, leaf, kind, Steps(detail, 5, 7, 8, 13), 0.0145f, true); break;
            case TreeFruit.Raspberry: Truss(t, rng, detail, leaf, kind, 0.0168f, 1f); break;
            case TreeFruit.Blackberry: Truss(t, rng, detail, leaf, kind, 0.0172f, 1.14f); break;
            case TreeFruit.Redcurrant: Strig(t, rng, detail, leaf); break;
            case TreeFruit.Moonfruit: Moonfruit(t, rng, detail, leaf); break;
            case TreeFruit.Emberfruit: Emberfruit(t, rng, detail, leaf); break;
            case TreeFruit.Starfruit: Starfruit(t, rng, detail, leaf); break;
            case TreeFruit.Gemfruit:
                Gemfruit(t, rng, detail, leaf);
                t.CutLikeAGem();
                break;
            case TreeFruit.Frostberry:
                Frostberries(t, rng, detail, leaf);
                t.CutLikeAGem();
                break;
            default: Bunch(t, rng, detail, leaf, kind, Steps(detail, 5, 7, 8, 13), 0.0138f, false); break;
        }
    }

    private static void Apple(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.06f;
        var centre = new Vector3(0f, -0.064f, 0f);
        Round(t, centre, Vector3.up, R, new[]
            { V(0f, -0.68f), V(0.17f, -0.78f), V(0.44f, -0.87f), V(0.76f, -0.68f), V(0.95f, -0.28f), V(1f, 0.14f), V(0.93f, 0.5f), V(0.71f, 0.79f), V(0.43f, 0.86f), V(0.2f, 0.72f), V(0.06f, 0.52f), V(0f, 0.46f) },
            Steps(detail, 5, 7, 9, 18), Steps(detail, 7, 9, 12, 25),
            (a, up, p) =>
            {
                // Five bumps round its foot, faint ones on its shoulders, and it never grows quite straight.
                float lobes = Mathf.Cos(5f * a + 0.6f) * (0.055f * (1f - Soft(0.05f, 0.5f, up)) + 0.03f * Soft(0.6f, 0.75f, up));
                return new Vector3(p.x * (1f + lobes), p.y + 0.045f * p.x, p.z * (1f + lobes));
            },
            (a, up, n) =>
            {
                float dimple = Soft(0.74f, 0.96f, up), foot = 1f - Soft(0.04f, 0.3f, up);
                float side = 0.26f - 0.3f * Mathf.Cos(a) + 0.95f * dimple + 0.35f * foot + 0.13f * Mottle(1, a, 0f) + 0.05f * Mottle(2, a, up);
                return new Vector2(-0.05f * dimple - 0.02f * foot, side);
            });
        Stalk(t, rng, detail, new Vector3(0.004f, centre.y + 0.42f * R, 0f), 0.0032f, new Vector3(0.003f, 0f, 0.001f));
        Star(t, rng, detail, centre + Vector3.down * (0.73f * R), Vector3.down, 0.011f, 0.008f);
        if (leaf)
            StalkLeaves(t, detail, 0.088f);
        t.Centre = centre.y;
        t.Rest = R;
    }

    private static void Pear(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.047f;
        var centre = new Vector3(0f, -0.104f, 0f);
        Round(t, centre, Vector3.up, R, new[]
            { V(0f, -0.92f), V(0.18f, -0.99f), V(0.52f, -0.99f), V(0.86f, -0.7f), V(1f, -0.22f), V(0.94f, 0.24f), V(0.71f, 0.7f), V(0.49f, 1.1f), V(0.37f, 1.44f), V(0.25f, 1.64f), V(0f, 1.7f) },
            Steps(detail, 6, 8, 10, 20), Steps(detail, 7, 9, 11, 24),
            (a, up, p) =>
            {
                // Its neck leans over, its belly is a little fuller on one side.
                float lean = Soft(0.45f, 1f, up) * 0.17f;
                float full = 1f + 0.045f * Mathf.Cos(2f * a + 0.8f) * (1f - up);
                return new Vector3(p.x * full + lean, p.y, p.z * full);
            },
            (a, up, n) =>
            {
                float neck = Soft(0.6f, 1f, up), foot = 1f - Soft(0.02f, 0.2f, up);
                float side = 0.56f - 0.52f * Mathf.Cos(a) * (1f - neck * 0.7f) + 0.14f * Mottle(3, a, up);
                return new Vector2(-0.07f * neck + 0.06f * foot + 0.02f * Mottle(4, a, up), side);
            });
        Stalk(t, rng, detail, new Vector3(0.17f * R, centre.y + 1.64f * R, 0f), 0.0032f, new Vector3(0.003f, 0f, 0f));
        Star(t, rng, detail, centre + Vector3.down * (0.95f * R), Vector3.down, 0.009f, 0.007f);
        if (leaf)
            StalkLeaves(t, detail, 0.08f);
        t.Centre = centre.y;
        t.Rest = R;
    }

    /// <summary>Two cherries on long stalks from one bud, one a little lower than the other (a leaf over them now and then).</summary>
    private static void Cherries(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.0178f;
        int sides = Steps(detail, 6, 7, 9, 20), rings = Steps(detail, 4, 5, 6, 14);
        var heart = new[] { V(0f, -0.94f), V(0.36f, -0.9f), V(0.78f, -0.58f), V(1f, -0.02f), V(0.95f, 0.46f), V(0.66f, 0.8f), V(0.3f, 0.8f), V(0.09f, 0.66f), V(0f, 0.6f) };
        float middle = 0f;
        for (int k = 0; k < 2; k++)
        {
            float s = k == 0 ? 1f : -1f;
            var c = new Vector3(0.0225f * s, -0.0605f + 0.0052f * s, 0.0035f * s);
            Vector3 axis = (new Vector3(0f, 0.012f, 0f) - c).normalized;
            float riper = k == 0 ? 0.015f : -0.02f;
            Round(t, c, axis, R * (k == 0 ? 1f : 0.95f), heart, rings, sides,
                (a, up, p) =>
                {
                    // The seam down one side.
                    float seam = 1f - 0.07f * Mathf.Exp(-Mathf.Pow(Away(a, 1.6f) / 0.4f, 2f)) * Mathf.Sin(Mathf.PI * up);
                    return new Vector3(p.x * seam, p.y, p.z * seam);
                },
                (a, up, n) => new Vector2(riper, 0.08f + 0.62f * Soft(0.1f, 0.95f, n.y) + 0.35f * Soft(0.86f, 1f, up) + 0.05f * Mottle(5 + k, a, up)));
            Vector3 foot = c + axis * (0.63f * R);
            Vector3 bow = new Vector3(0.006f * s, 0.002f, 0f);
            Vector3 start = new Vector3(0.0012f * s, 0.002f, 0f);
            int around = Steps(detail, 3, 3, 4, 6);
            t.Add(TreeShapes.Tube(detail == TreeDetail.Low ? new[] { start, foot } : new[] { start, (start + foot) * 0.5f + bow, foot },
                detail == TreeDetail.Low ? new[] { 0.0016f, 0.0014f } : new[] { 0.0017f, 0.0014f, 0.0017f }, around, 0f, rng), FruitPart.Stem);
            middle += c.y * 0.5f;
        }
        // The bud they spring from.
        t.Add(TreeShapes.Revolve(new Vector3(0f, 0.002f, 0f), Vector3.up, new[] { V(0f, -0.004f), V(0.0038f, 0f), V(0.0026f, 0.004f), V(0f, 0.005f) }, Steps(detail, 4, 5, 6, 8), 0f, rng), FruitPart.Calyx);
        if (leaf)
            StalkLeaves(t, detail, 0.066f);
        t.Centre = middle;
        t.Rest = R;
        t.RestsOnZ = true;
    }

    private static void Plum(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.0415f;
        var centre = new Vector3(0f, -0.0525f, 0f);
        Round(t, centre, Vector3.up, R, new[]
            { V(0f, -1.12f), V(0.28f, -1.07f), V(0.66f, -0.84f), V(0.94f, -0.32f), V(1f, 0.16f), V(0.87f, 0.64f), V(0.54f, 0.97f), V(0.24f, 1.04f), V(0.08f, 0.97f), V(0f, 0.92f) },
            Steps(detail, 5, 7, 8, 17), Steps(detail, 7, 9, 12, 24),
            (a, up, p) =>
            {
                float seam = 1f - 0.1f * Mathf.Exp(-Mathf.Pow(Away(a, 1.57f) / 0.34f, 2f)) * Mathf.Sin(Mathf.PI * Mathf.Clamp01(up * 1.05f));
                return new Vector3(p.x * seam, p.y, p.z * seam);
            },
            // The bloom: a pale bluish film, thickest on its shoulders and rubbed off here and there.
            (a, up, n) => new Vector2(0.015f * Mottle(8, a, up), 0.12f + 0.62f * Soft(-0.35f, 0.9f, n.y) - 0.2f * Mathf.Cos(a) + 0.2f * Mottle(7, a, up)));
        Stalk(t, rng, detail, new Vector3(0f, centre.y + 0.9f * R, 0f), 0.0024f, new Vector3(0.0015f, 0f, 0f));
        if (leaf)
            StalkLeaves(t, detail, 0.066f);
        t.Centre = centre.y;
        t.Rest = R;
    }

    private static void Peach(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.056f;
        var centre = new Vector3(0f, -0.054f, 0f);
        Round(t, centre, Vector3.up, R, new[]
            { V(0f, -1.06f), V(0.1f, -0.99f), V(0.44f, -0.9f), V(0.84f, -0.52f), V(1f, 0f), V(0.95f, 0.42f), V(0.74f, 0.76f), V(0.44f, 0.89f), V(0.18f, 0.78f), V(0f, 0.68f) },
            Steps(detail, 5, 7, 9, 18), Steps(detail, 8, 10, 12, 25),
            (a, up, p) =>
            {
                // The cleft, from the stalk down to the little point at its foot.
                float cleft = 1f - 0.13f * Mathf.Exp(-Mathf.Pow(Away(a, 1.57f) / 0.32f, 2f)) * Mathf.Sin(Mathf.PI * Mathf.Clamp01(0.08f + up * 0.96f));
                return new Vector3(p.x * cleft, p.y, p.z * cleft);
            },
            (a, up, n) =>
            {
                float side = 0.52f - 0.6f * Mathf.Cos(a) * Mathf.Sin(Mathf.PI * Mathf.Clamp01(up)) + 0.16f * Mottle(9, a, up) + 0.3f * Soft(0.84f, 1f, up);
                return new Vector2(0.01f * Mottle(10, a, up), side);
            });
        Stalk(t, rng, detail, new Vector3(0f, centre.y + 0.66f * R, 0f), 0.003f, new Vector3(0.001f, 0f, 0f));
        if (leaf)
            StalkLeaves(t, detail, 0.098f);
        t.Centre = centre.y;
        t.Rest = R;
    }

    private static void Orange(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.061f;
        var centre = new Vector3(0f, -0.0665f, 0f);
        Round(t, centre, Vector3.up, R, new[]
            { V(0f, -0.9f), V(0.1f, -0.96f), V(0.42f, -0.9f), V(0.8f, -0.58f), V(0.98f, -0.1f), V(0.98f, 0.28f), V(0.79f, 0.65f), V(0.45f, 0.88f), V(0.16f, 0.93f), V(0f, 0.89f) },
            Steps(detail, 5, 7, 9, 20), Steps(detail, 8, 10, 12, 28),
            (a, up, p) => p * (1f + 0.012f * Mottle(12, a, up)),
            (a, up, n) => new Vector2(0.03f * Mottle(11, a, up) - 0.05f * Soft(0.9f, 1f, up), 0.36f + 0.34f * n.y - 0.14f * Mathf.Cos(a) + 0.2f * Mottle(13, a, up)));
        // A green star of sepals round the stalk, the navel at its foot.
        Stalk(t, rng, detail, new Vector3(0f, centre.y + 0.87f * R, 0f), 0.0028f, Vector3.zero);
        t.Add(TreeShapes.Revolve(new Vector3(0f, centre.y + 0.9f * R, 0f), Vector3.up, new[] { V(0f, -0.002f), V(0.0115f, 0f), V(0.0062f, 0.0042f), V(0f, 0.0055f) }, Steps(detail, 5, 5, 5, 10), 0f, rng), FruitPart.Calyx);
        Star(t, rng, detail, centre + Vector3.down * (0.915f * R), Vector3.down, 0.005f, 0.003f);
        if (leaf)
            StalkLeaves(t, detail, 0.09f);
        t.Centre = centre.y;
        t.Rest = R;
    }

    private static void Lemon(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.043f;
        var centre = new Vector3(0f, -0.062f, 0f);
        Round(t, centre, Vector3.up, R, new[]
            { V(0f, -1.55f), V(0.13f, -1.5f), V(0.24f, -1.28f), V(0.6f, -0.94f), V(0.93f, -0.42f), V(1f, 0.06f), V(0.9f, 0.52f), V(0.6f, 0.94f), V(0.3f, 1.14f), V(0.14f, 1.22f), V(0f, 1.22f) },
            Steps(detail, 6, 8, 10, 20), Steps(detail, 7, 9, 11, 24),
            (a, up, p) => new Vector3(p.x * (1f + 0.015f * Mottle(14, a, up)) + 0.05f * (0.5f - up), p.y, p.z * (1f + 0.015f * Mottle(14, a, up))),
            (a, up, n) =>
            {
                float ends = Mathf.Max(1f - Soft(0f, 0.12f, up), Soft(0.9f, 1f, up));
                return new Vector2(-0.09f * ends + 0.02f * Mottle(15, a, up), 0.34f + 0.36f * n.y - 0.16f * Mathf.Cos(a) + 0.18f * Mottle(16, a, up));
            });
        Stalk(t, rng, detail, new Vector3(0.001f, centre.y + 1.2f * R, 0f), 0.0026f, Vector3.zero);
        t.Add(TreeShapes.Revolve(new Vector3(0f, centre.y + 1.2f * R, 0f), Vector3.up, new[] { V(0f, -0.002f), V(0.0075f, 0f), V(0.0045f, 0.0034f), V(0f, 0.0045f) }, Steps(detail, 5, 5, 5, 10), 0f, rng), FruitPart.Calyx);
        if (leaf)
            StalkLeaves(t, detail, 0.078f);
        t.Centre = centre.y;
        t.Rest = R;
    }

    /// <summary>A coconut in its fibrous husk, three-sided, under the dry cap it hangs from; three dark eyes by the cap.</summary>
    private static void Coconut(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float R = 0.112f;
        var centre = new Vector3(0f, -0.118f, 0f);
        Round(t, centre, Vector3.up, R, new[]
            { V(0f, -1.16f), V(0.26f, -1.1f), V(0.66f, -0.86f), V(0.94f, -0.36f), V(1f, 0.1f), V(0.89f, 0.56f), V(0.58f, 0.9f), V(0.24f, 1.02f), V(0f, 1.02f) },
            Steps(detail, 5, 7, 9, 18), Steps(detail, 9, 12, 15, 30),
            (a, up, p) =>
            {
                float keel = 1f + 0.075f * Mathf.Cos(3f * a) * Mathf.Sin(Mathf.PI * up) + 0.012f * Mottle(17, a, 0f);
                return new Vector3(p.x * keel, p.y, p.z * keel);
            },
            // Fibres run from the cap to its point.
            (a, up, n) => new Vector2(0.02f * Mottle(18, a, up), 0.36f + 0.34f * Mottle(19, a, 0f) + 0.12f * n.y + 0.08f * Mottle(20, a, up)));
        t.Add(TreeShapes.Revolve(new Vector3(0f, centre.y + 0.985f * R, 0f), Vector3.up, new[] { V(0f, -0.004f), V(0.036f, -0.003f), V(0.026f, 0.009f), V(0f, 0.012f) }, Steps(detail, 5, 6, 9, 15), 0.08f, rng), FruitPart.Calyx);
        if (detail != TreeDetail.Low)
            for (int i = 0; i < 3; i++)
            {
                float a = 1.05f + i * Mathf.PI * 2f / 3f;
                Vector3 out_ = new Vector3(Mathf.Cos(a) * 0.62f, 0.78f, Mathf.Sin(a) * 0.62f).normalized;
                Vector3 at = centre + new Vector3(Mathf.Cos(a) * 0.55f, 0.9f, Mathf.Sin(a) * 0.55f) * R;
                t.Add(TreeShapes.Revolve(at, out_, new[] { V(0f, -0.006f), V(0.0105f, -0.001f), V(0.0075f, 0.0018f), V(0f, 0.0014f) }, Steps(detail, 5, 6, 8, 12), 0f, rng), FruitPart.Calyx);
            }
        t.Centre = centre.y;
        t.Rest = R;
    }

    /// <summary>
    /// A bunch of round berries on short stalks (blueberries, with their little crowns; glowberries): thick at the top, one or
    /// two at its tip, some of them behind the others in ripening.
    /// </summary>
    private static void Bunch(Template t, TreeRandom rng, TreeDetail detail, bool leaf, TreeFruit kind, int count, float radius, bool crowns)
    {
        int sides = Steps(detail, 5, 6, 7, 12), rings = Steps(detail, 3, 4, 4, 8);
        var ball = new[] { V(0f, -0.93f), V(0.5f, -0.84f), V(0.92f, -0.36f), V(0.99f, 0.18f), V(0.72f, 0.72f), V(0.34f, 0.92f), V(0f, 0.94f) };
        float middle = 0f, low = 0f;
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            float u = count == 1 ? 0f : i / (float)(count - 1);
            float spread = radius * Mathf.Lerp(1.42f, 0.15f, u * u) * (i == 0 ? 0.6f : 1f);
            float r = radius * rng.Range(0.86f, 1.08f) * Mathf.Lerp(1f, 0.9f, u);
            float a = yaw + i * 2.39996f;
            var c = new Vector3(Mathf.Cos(a) * spread, -0.02f - radius * 3.6f * u, Mathf.Sin(a) * spread);
            Vector3 out_ = (c - new Vector3(0f, -0.006f, 0f)).normalized;
            // Most are ripe together; one in five is late.
            float behind = rng.Chance(0.2f) ? rng.Range(-0.13f, -0.07f) : rng.Range(-0.03f, 0.03f);
            int own = i;
            Round(t, c, out_, r, ball, rings, sides, null,
                (angle, up, n) => new Vector2(behind, (crowns ? 0.22f : 0.12f) + 0.5f * Soft(-0.3f, 1f, n.y) + 0.16f * Mottle(40 + own, angle, up)));
            if (crowns && detail != TreeDetail.Low)
                t.Add(TreeShapes.Revolve(c + out_ * (r * 0.93f), out_, new[] { V(0f, -r * 0.12f), V(r * 0.42f, r * 0.05f), V(r * 0.2f, -r * 0.02f), V(0f, -r * 0.06f) }, 5, 0f, rng), FruitPart.Calyx);
            if (detail == TreeDetail.Ultra && i < 4 || detail == Fine)
                t.Add(TreeShapes.Tube(new[] { new Vector3(0f, -0.004f - 0.01f * u, 0f), c - out_ * (r * 0.85f) }, new[] { 0.0011f, 0.0009f }, 3, 0f, rng), FruitPart.Stem);
            middle += c.y / count;
            low = Mathf.Max(low, r - c.z);
        }
        t.Add(TreeShapes.Tube(new[] { new Vector3(0f, 0.004f, 0f), new Vector3(0.001f, -0.024f, 0f) }, new[] { 0.0021f, 0.0015f }, Steps(detail, 3, 3, 4, 6), 0f, rng), FruitPart.Stem);
        if (leaf)
            StalkLeaves(t, detail, 0.056f);
        t.Centre = middle;
        t.Rest = low;
        t.RestsOnZ = true;
    }

    /// <summary>
    /// Raspberries or blackberries: three hang from one stalk, each a cone of shining drupelets under a star of sepals, the
    /// lowest still a little behind.
    /// </summary>
    private static void Truss(Template t, TreeRandom rng, TreeDetail detail, bool leaf, TreeFruit kind, float radius, float stretch)
    {
        var body = new[] { V(0f, -1.18f), V(0.34f, -1.08f), V(0.74f, -0.72f), V(0.97f, -0.14f), V(1f, 0.32f), V(0.83f, 0.7f), V(0.42f, 0.88f), V(0f, 0.86f) };
        for (int i = 0; i < body.Length; i++)
            body[i] = new Vector2(body[i].x, body[i].y * stretch);
        // Bumps stand on every other point, so the points round are even.
        int sides = Steps(detail, 6, 8, 10, 14), rings = Steps(detail, 4, 5, 7, 11);
        int count = Steps(detail, 2, 3, 3, 3);
        Vector3[] ends = { new Vector3(0.0175f, -0.03f, 0.004f), new Vector3(-0.0165f, -0.036f, -0.005f), new Vector3(0.002f, -0.057f, 0.0085f) };
        float[] sizes = { 1f, 0.94f, 0.86f }, behind = { 0.01f, -0.015f, -0.075f };
        float middle = 0f, low = 0f;
        for (int i = 0; i < count; i++)
        {
            float r = radius * sizes[i];
            var from = new Vector3(0f, -0.007f - 0.012f * (i == 2 ? 1f : 0f), 0f);
            Vector3 c = ends[i];
            Vector3 axis = (from + Vector3.up * 0.012f - c).normalized;
            float late = behind[i];
            Vector3 top = c + axis * (0.86f * stretch * r);
            if (detail == Fine)
                Drupelets(t, rng, c, axis, r, body, late, kind);
            else
                Round(t, c, axis, r, body, rings, sides,
                    (a, up, p) =>
                    {
                        int k = Mathf.RoundToInt(a / (Mathf.PI * 2f) * sides), ring = Mathf.RoundToInt(up * rings);
                        float push = up <= 0.01f || up >= 0.99f ? 1f : (k + ring) % 2 == 0 ? 1.15f : 0.88f;
                        return new Vector3(p.x * push, p.y, p.z * push);
                    },
                    (a, up, n) =>
                    {
                        // The bumps catch the light, the gaps between them are dark.
                        int k = Mathf.RoundToInt(a / (Mathf.PI * 2f) * sides), ring = Mathf.RoundToInt(up * rings);
                        return new Vector2(late, (k + ring) % 2 == 0 ? 0.62f + 0.2f * n.y : 0f);
                    }, true);
            t.Add(TreeShapes.Tube(new[] { from, Vector3.Lerp(from, top, 0.55f) + Vector3.up * 0.002f, top }, new[] { 0.0014f, 0.0012f, 0.0013f }, Steps(detail, 3, 3, 4, 6), 0f, rng), FruitPart.Stem);
            // The sepals: a star of narrow leaves over its top.
            int sepals = detail == TreeDetail.Low ? 3 : 5;
            Vector3 sx = TreeShapes.AnyPerpendicular(axis), sz = Vector3.Cross(sx, axis);
            for (int s = 0; s < sepals; s++)
            {
                float a = s * Mathf.PI * 2f / sepals + 0.3f;
                Vector3 out_ = sx * Mathf.Cos(a) + sz * Mathf.Sin(a);
                Blade(t, top, out_ - axis * 0.12f, axis, r * 0.92f, r * 0.42f, 2, 0.35f, 0.15f, FruitPart.Leaf, 0.0009f, 0.35f, 0.03f);
            }
            middle += c.y / count;
            low = Mathf.Max(low, r * 1.05f - c.z);
        }
        t.Add(TreeShapes.Tube(new[] { new Vector3(0f, 0.004f, 0f), new Vector3(0f, -0.02f, 0f) }, new[] { 0.0021f, 0.0015f }, Steps(detail, 3, 3, 4, 6), 0f, rng), FruitPart.Stem);
        if (leaf)
            StalkLeaves(t, detail, 0.062f);
        t.Centre = middle;
        t.Rest = low;
        t.RestsOnZ = true;
    }

    /// <summary>A bramble's berry seen from close by: every drupelet a little ball of its own round a core.</summary>
    private static void Drupelets(Template t, TreeRandom rng, Vector3 centre, Vector3 axis, float radius, Vector2[] body, float late, TreeFruit kind)
    {
        Round(t, centre, axis, radius * 0.84f, body, 6, 9, null, (a, up, n) => new Vector2(late, 0f));
        Vector3 x = TreeShapes.AnyPerpendicular(axis), z = Vector3.Cross(x, axis);
        var dome = new[] { V(0f, -0.3f), V(1f, 0f), V(0.8f, 0.62f), V(0f, 1f) };
        const int rows = 6;
        for (int row = 0; row < rows; row++)
        {
            float h = Mathf.Lerp(body[0].y * 0.94f, body[body.Length - 1].y * 0.86f, (row + 0.35f) / rows);
            float wide = 0f;
            for (int i = 0; i + 1 < body.Length; i++)
                if (h >= Mathf.Min(body[i].y, body[i + 1].y) && h <= Mathf.Max(body[i].y, body[i + 1].y))
                    wide = Mathf.Max(wide, Mathf.Lerp(body[i].x, body[i + 1].x, Mathf.Clamp01((h - body[i].y) / (body[i + 1].y - body[i].y))));
            int round = Mathf.Max(3, Mathf.RoundToInt(wide * 9f));
            float size = radius * Mathf.Min(0.37f, 3.7f * wide / round);
            for (int k = 0; k < round; k++)
            {
                float a = (k + row % 2 * 0.5f) * Mathf.PI * 2f / round + 0.17f * row;
                Vector3 flat = x * Mathf.Cos(a) + z * Mathf.Sin(a);
                Vector3 out_ = (flat * wide + axis * (h * 0.42f)).normalized;
                Vector3 at = centre + (flat * (wide * 0.8f) + axis * h) * radius;
                float own = late + rng.Range(-0.025f, 0.025f);
                Round(t, at, out_, size * rng.Range(0.92f, 1.05f), dome, 3, 6, null, (a_, up, n) => new Vector2(own, up > 0.99f ? 0.95f : up > 0.5f ? 0.45f : 0f));
            }
        }
    }

    /// <summary>A string of redcurrants: a thin stem hanging in a curve, clear shining berries along it, smaller towards its tip.</summary>
    private static void Strig(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        var path = new[] { new Vector3(0f, 0.004f, 0f), new Vector3(0.004f, -0.03f, 0f), new Vector3(0.011f, -0.064f, 0.002f), new Vector3(0.021f, -0.094f, 0.004f) };
        t.Add(TreeShapes.Tube(path, new[] { 0.0019f, 0.0015f, 0.0012f, 0.0009f }, Steps(detail, 3, 3, 4, 6), 0f, rng), FruitPart.Stem);
        int berries = Steps(detail, 5, 8, 10, 13), sides = Steps(detail, 5, 6, 7, 12), rings = Steps(detail, 3, 3, 4, 8);
        var ball = new[] { V(0f, -0.98f), V(0.5f, -0.86f), V(0.93f, -0.36f), V(0.98f, 0.24f), V(0.68f, 0.76f), V(0.26f, 0.97f), V(0f, 0.98f) };
        float middle = 0f, low = 0f;
        for (int i = 0; i < berries; i++)
        {
            float u = (i + 0.5f) / berries;
            Vector3 on = Bezier(path, 0.16f + 0.84f * u);
            float r = Mathf.Lerp(0.0108f, 0.0072f, u) * rng.Range(0.94f, 1.05f);
            float a = i * 2.39996f;
            Vector3 c = on + new Vector3(Mathf.Cos(a), -0.25f, Mathf.Sin(a)) * (r * 0.98f);
            float late = -0.09f * u * u + rng.Range(-0.02f, 0.02f);
            int own = i;
            Round(t, c, Vector3.down, r, ball, rings, sides, null,
                (angle, up, n) => new Vector2(late, 0.1f + 0.66f * Soft(0f, 1f, n.y) + 0.1f * Mottle(60 + own, angle, up)));
            if (detail == Fine)
                t.Add(TreeShapes.Revolve(c + Vector3.down * (r * 0.96f), Vector3.down, new[] { V(0f, -r * 0.1f), V(r * 0.18f, 0f), V(r * 0.08f, r * 0.24f), V(0f, r * 0.26f) }, 5, 0f, rng), FruitPart.Calyx);
            middle += c.y / berries;
            low = Mathf.Max(low, r - c.z);
        }
        if (leaf)
            StalkLeaves(t, detail, 0.058f, false);
        t.Centre = middle;
        t.Rest = low;
        t.RestsOnZ = true;
    }

    // ------------------------------------------------------------------ the fantasy fruit

    /// <summary>A little dark cap where a fantasy fruit hangs from its stalk.</summary>
    private static void Cap(Template t, TreeRandom rng, TreeDetail detail, float y, float radius)
    {
        Stalk(t, rng, detail, new Vector3(0f, y, 0f), 0.0026f, new Vector3(0.002f, 0f, 0f));
        t.Add(TreeShapes.Revolve(new Vector3(0f, y, 0f), Vector3.up, new[] { V(0f, -0.004f), V(radius, -0.003f), V(radius * 0.62f, 0.004f), V(0f, 0.0065f) }, Steps(detail, 5, 6, 8, 12), 0f, rng), FruitPart.Calyx);
    }

    /// <summary>A moonfruit: a pale orb that glows, a bright crescent on one side of it.</summary>
    private static void Moonfruit(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.043f;
        var centre = new Vector3(0f, -0.0565f, 0f);
        Vector3 lit = new Vector3(0.62f, 0.5f, 0.6f).normalized;
        Round(t, centre, Vector3.up, R, new[]
            { V(0f, -1.02f), V(0.4f, -0.94f), V(0.82f, -0.58f), V(1f, -0.04f), V(0.93f, 0.44f), V(0.62f, 0.83f), V(0.24f, 0.98f), V(0f, 1f) },
            Steps(detail, 5, 7, 9, 20), Steps(detail, 8, 10, 13, 28),
            (a, up, p) => { float lobe = 1f + 0.028f * Mathf.Cos(6f * a) * Mathf.Sin(Mathf.PI * up); return new Vector3(p.x * lobe, p.y, p.z * lobe); },
            (a, up, n) =>
            {
                float disc = Vector3.Dot(n, lit), shadow = Vector3.Dot(n, (lit + new Vector3(-0.75f, -0.05f, 0.35f)).normalized);
                float crescent = Soft(-0.1f, 0.2f, disc) * (1f - Soft(0.45f, 0.72f, shadow));
                return new Vector2(0f, 0.05f + 0.95f * crescent + 0.07f * Mottle(80, a, up));
            });
        Cap(t, rng, detail, centre.y + 0.99f * R, 0.0125f);
        if (leaf)
            StalkLeaves(t, detail, 0.06f);
        t.Centre = centre.y;
        t.Rest = R;
    }

    /// <summary>An emberfruit: a ribbed, twisted teardrop like a flame, dark at its root and burning brighter to its tip.</summary>
    private static void Emberfruit(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.036f;
        var centre = new Vector3(0f, -0.052f, 0f);
        Round(t, centre, Vector3.up, R, new[]
            { V(0f, -2.1f), V(0.1f, -1.86f), V(0.34f, -1.36f), V(0.72f, -0.74f), V(0.98f, -0.12f), V(0.96f, 0.4f), V(0.66f, 0.82f), V(0.28f, 1.02f), V(0f, 1.04f) },
            Steps(detail, 6, 8, 10, 24), Steps(detail, 10, 10, 15, 35),
            (a, up, p) =>
            {
                float rib = 1f + 0.13f * Mathf.Cos(5f * a) * Mathf.Sin(Mathf.PI * Mathf.Clamp01(up));
                float turn = (1f - up) * 1.35f, c = Mathf.Cos(turn), s = Mathf.Sin(turn);
                var q = new Vector3(p.x * rib, p.y, p.z * rib);
                float sway = (1f - up) * (1f - up) * 0.34f;
                return new Vector3(q.x * c - q.z * s + sway, q.y, q.x * s + q.z * c);
            },
            (a, up, n) => new Vector2(0f, 1f - Soft(0.05f, 0.7f, up) * 0.95f + 0.2f * Mathf.Cos(5f * a) + 0.06f * Mottle(81, a, up)));
        Cap(t, rng, detail, centre.y + 1.02f * R, 0.0115f);
        if (leaf)
            StalkLeaves(t, detail, 0.055f);
        t.Centre = centre.y - 0.3f * R;
        t.Rest = R;
    }

    /// <summary>A starfruit: long, with five deep ridges, a star when it is cut across; its ridges pale gold.</summary>
    private static void Starfruit(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.04f;
        var centre = new Vector3(0f, -0.0705f, 0f);
        Round(t, centre, Vector3.up, R, new[]
            { V(0f, -1.6f), V(0.28f, -1.5f), V(0.68f, -1.04f), V(0.96f, -0.4f), V(1f, 0.16f), V(0.86f, 0.76f), V(0.52f, 1.24f), V(0.2f, 1.42f), V(0f, 1.44f) },
            Steps(detail, 5, 6, 8, 20), Steps(detail, 10, 15, 20, 40),
            (a, up, p) =>
            {
                float ridge = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(5f * a), 1.35f);
                float star = Mathf.Lerp(0.5f, 1.08f, ridge);
                return new Vector3(p.x * star, p.y, p.z * star);
            },
            (a, up, n) =>
            {
                float ridge = 0.5f + 0.5f * Mathf.Cos(5f * a), ends = Mathf.Max(1f - Soft(0f, 0.16f, up), Soft(0.86f, 1f, up));
                return new Vector2(-0.06f * ends + 0.015f * Mottle(82, a, up), 0.06f + 0.86f * ridge * ridge);
            });
        Stalk(t, rng, detail, new Vector3(0f, centre.y + 1.42f * R, 0f), 0.0026f, new Vector3(0.0015f, 0f, 0f));
        if (leaf)
            StalkLeaves(t, detail, 0.06f);
        t.Centre = centre.y;
        t.Rest = R * 0.9f;
    }

    /// <summary>A gemfruit: a cut crystal hanging from a small dark cap, a smaller one grown beside it; every facet flat.</summary>
    private static void Gemfruit(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.031f;
        int sides = Steps(detail, 5, 6, 8, 8);
        Vector2[] cut = detail == TreeDetail.Low
            ? new[] { V(0f, -0.108f), V(R * 0.94f, -0.072f), V(R, -0.04f), V(R * 0.5f, -0.012f), V(0f, -0.01f) }
            : new[] { V(0f, -0.112f), V(R * 0.5f, -0.096f), V(R * 0.96f, -0.066f), V(R, -0.042f), V(R * 0.78f, -0.021f), V(R * 0.34f, -0.0105f), V(0f, -0.0095f) };
        t.Add(TreeShapes.Revolve(Vector3.zero, Vector3.up, cut, sides, detail == TreeDetail.Low ? 0f : 0.05f, rng), FruitPart.Skin);
        if (detail != TreeDetail.Low)
        {
            Vector3 lean = new Vector3(0.62f, -1f, 0.3f).normalized;
            t.Add(TreeShapes.Revolve(new Vector3(0.006f, -0.014f, 0.003f), lean, new[] { V(0f, 0f), V(R * 0.4f, 0.012f), V(R * 0.42f, 0.032f), V(R * 0.2f, 0.049f), V(0f, 0.056f) }, 6, 0.04f, rng), FruitPart.Skin);
        }
        Cap(t, rng, detail, -0.0085f, 0.0135f);
        if (leaf)
            StalkLeaves(t, detail, 0.055f);
        t.Centre = -0.054f;
        t.Rest = R;
    }

    /// <summary>A bunch of frostberries: faceted like ice, a rim of frost needles round the topmost.</summary>
    private static void Frostberries(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        int count = Steps(detail, 4, 6, 7, 11), sides = Steps(detail, 5, 5, 6, 8);
        const float radius = 0.0142f;
        Vector2[] facets = detail == TreeDetail.Low
            ? new[] { V(0f, -1f), V(1f, -0.12f), V(0.7f, 0.62f), V(0f, 0.98f) }
            : new[] { V(0f, -1f), V(0.62f, -0.78f), V(1f, -0.14f), V(0.84f, 0.46f), V(0.4f, 0.88f), V(0f, 1f) };
        float middle = 0f, low = 0f, yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            float u = i / (float)(count - 1);
            float spread = radius * Mathf.Lerp(1.42f, 0.15f, u * u) * (i == 0 ? 0.6f : 1f);
            float r = radius * rng.Range(0.84f, 1.08f), a = yaw + i * 2.39996f;
            var c = new Vector3(Mathf.Cos(a) * spread, -0.02f - radius * 3.3f * u, Mathf.Sin(a) * spread);
            Vector3 out_ = (c - new Vector3(0f, -0.006f, 0f)).normalized;
            t.Add(TreeShapes.Revolve(c, out_, Scale(facets, r), sides, 0.05f, rng), FruitPart.Skin);
            middle += c.y / count;
            low = Mathf.Max(low, r - c.z);
        }
        int needles = Steps(detail, 0, 3, 5, 8);
        for (int i = 0; i < needles; i++)
        {
            float a = yaw + 0.5f + i * Mathf.PI * 2f / needles;
            var dir = new Vector3(Mathf.Cos(a), rng.Range(0.15f, 0.55f), Mathf.Sin(a)).normalized;
            t.Add(TreeShapes.Tube(new[] { new Vector3(0f, -0.01f, 0f), dir * rng.Range(0.019f, 0.028f) + Vector3.down * 0.01f }, new[] { 0.0021f }, 4, 0f, rng, true), FruitPart.Skin);
        }
        t.Add(TreeShapes.Tube(new[] { new Vector3(0f, 0.004f, 0f), new Vector3(0f, -0.022f, 0f) }, new[] { 0.0021f, 0.0015f }, Steps(detail, 3, 3, 4, 6), 0f, rng), FruitPart.Stem);
        if (leaf)
            StalkLeaves(t, detail, 0.042f);
        t.Centre = middle;
        t.Rest = low;
        t.RestsOnZ = true;
    }
}
