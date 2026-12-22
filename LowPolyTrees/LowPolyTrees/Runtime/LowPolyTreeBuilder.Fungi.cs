using System.Collections.Generic;
using UnityEngine;

// More fantasy fungi, each standing alone with no small mushrooms round its foot: a giant morel, a clump of giant shaggy
// ink caps, a giant funnel mushroom, a giant coral fungus and a tiered mushroom. Stems and feet are wood; caps, funnels
// and fingers are leaves - solid ones, which get a collider of their own by default (LowPolyTreeCatalog.HasSolidLeaves).
public static partial class LowPolyTreeBuilder
{
    // ------------------------------------------------------------------ giant morel

    private static void BuildGiantMorel(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        float stemHeight = rng.Range(1.4f, 1.8f);
        float stemRadius = rng.Range(0.42f, 0.52f);
        float capHeight = rng.Range(3.0f, 3.6f);
        float capRadius = rng.Range(1.1f, 1.35f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.1f, 0.35f);
        // Now and then a second, smaller morel grows beside it; the pair stands with its middle at the pivot.
        bool pair = rng.Chance(0.35f);
        Vector3 outward = rng.OnCircle();
        float scale = rng.Range(0.55f, 0.72f);
        Vector3 offset = pair ? outward * ((stemRadius * 2.2f + capRadius * scale * 0.9f) * 0.5f) : Vector3.zero;
        AddMorel(tree, -offset, lean, stemHeight, stemRadius, capHeight, capRadius);
        RootFlares(tree, -offset, stemRadius * 1.3f, rng.Range(4, 6), stemRadius * 1.2f + 0.3f, TreeSwatch.MushroomStem, Assembly.Paint.Stem);
        if (pair)
            AddMorel(tree, offset, outward * rng.Range(0.25f, 0.5f), stemHeight * scale, stemRadius * scale, capHeight * scale, capRadius * scale);
    }

    /// <summary>
    /// A morel: a thick, pale stem from <paramref name="foot"/> (its top <paramref name="lean"/> off to the side) under a
    /// tall honeycombed cap.
    /// </summary>
    private static void AddMorel(Assembly tree, Vector3 foot, Vector3 lean, float stemHeight, float stemRadius, float capHeight, float capRadius)
    {
        TreeRandom rng = tree.Shape;
        float[] at = { 0f, 0.15f, 0.5f, 0.85f, 1f };
        float[] shape = { 1.3f, 1.08f, 0.96f, 0.98f, 1.06f };
        Vector3 sway = rng.OnCircle() * (stemHeight * rng.Range(0.02f, 0.06f));
        var path = new List<Vector3>(at.Length + 1);
        var radii = new List<float>(at.Length + 1);
        for (int i = 0; i < at.Length; i++)
        {
            float t = at[i];
            path.Add(foot + Vector3.up * (stemHeight * t) + lean * (t * t) + sway * Mathf.Sin(Mathf.PI * t));
            radii.Add(stemRadius * shape[i]);
        }
        Vector3 capBase = path[path.Count - 1];
        Vector3 capUp = (TreeShapes.Tangent(path, path.Count - 1) + Vector3.up * 2f).normalized;
        // The stem goes on up inside the cap.
        path.Add(capBase + capUp * (capHeight * 0.25f));
        radii.Add(stemRadius * 0.9f);
        tree.AddStem(Tube(tree, path, radii, 10, 0.08f));
        tree.AddFlesh(MorelCap(tree, capBase - capUp * (capHeight * 0.02f), capUp, capRadius, capHeight), TreeSwatch.MorelCap, TreeSwatch.GlowAmber, 0f, tree.High);
    }

    /// <summary>
    /// A morel's cap: a tall, rounded cone about <paramref name="radius"/> wide and <paramref name="height"/> tall on
    /// <paramref name="centre"/> along the unit <paramref name="up"/>, its surface a net of ridges round deep pits (a
    /// staggered lattice of diamonds, each pressed in to a point). At High and Ultra detail the pits are smaller and more,
    /// and each has a flat rim of ridge round it (so the paint can keep the ridges light and the pits dark). The
    /// outline is the same at every detail.
    /// </summary>
    private static TreeShell MorelCap(Assembly tree, Vector3 centre, Vector3 up, float radius, float height)
    {
        int columns = tree.Ultra ? 16 : tree.High ? 11 : 7;
        int rows = tree.Ultra ? 14 : tree.High ? 10 : 6; // ridge rows 0..rows; even, so the first and last line up
        bool rims = tree.High;
        var shell = new TreeShell();
        Vector3 u = TreeShapes.AnyPerpendicular(up), w = Vector3.Cross(up, u);
        float twist = tree.Fine.Range(0f, Mathf.PI * 2f);
        float step = Mathf.PI * 2f / columns;
        const float bottom = 0.03f, top = 0.9f;

        // The outline: widest a little above its foot, rounding to a blunt point.
        float Radius(float t) => radius * Mathf.Sin(Mathf.Lerp(1.05f, Mathf.PI, t)) * (1f - 0.3f * t);
        float RowHeight(int row) => Mathf.Lerp(bottom, top, row / (float)rows);
        Vector3 Surface(float t, float angle, float depth = 0f) =>
            centre + up * (height * t) + (u * Mathf.Cos(angle) + w * Mathf.Sin(angle)) * (Radius(t) - depth);

        // The ridge lattice: row r has its points at angles of (j + r % 2 / 2) steps.
        var ridge = new int[rows + 1, columns];
        for (int r = 0; r <= rows; r++)
            for (int j = 0; j < columns; j++)
                ridge[r, j] = shell.Add(Surface(RowHeight(r), twist + (j + 0.5f * (r % 2)) * step));

        // A pit in every diamond of four ridge points: below, right, above and left of its middle (counter-clockwise seen
        // from outside).
        var corners = new int[4];
        var cornerT = new float[4];
        var cornerAngle = new float[4];
        var inset = new int[4];
        for (int r = 1; r < rows; r++)
        {
            bool odd = r % 2 == 1;
            float tc = RowHeight(r);
            for (int j = 0; j < columns; j++)
            {
                float c = twist + (j + (odd ? 0f : 0.5f)) * step;
                corners[0] = ridge[r - 1, j];
                corners[1] = ridge[r, odd ? j : (j + 1) % columns];
                corners[2] = ridge[r + 1, j];
                corners[3] = ridge[r, odd ? (j + columns - 1) % columns : j];
                cornerT[0] = RowHeight(r - 1);
                cornerT[1] = tc;
                cornerT[2] = RowHeight(r + 1);
                cornerT[3] = tc;
                cornerAngle[0] = c;
                cornerAngle[1] = c + step * 0.5f;
                cornerAngle[2] = c;
                cornerAngle[3] = c - step * 0.5f;
                float depth = 0.3f * Mathf.Min(Radius(tc) * step, height * (cornerT[2] - cornerT[0]));
                int pit = shell.Add(Surface(tc, c, depth));
                if (!rims)
                {
                    for (int k = 0; k < 4; k++)
                        shell.Face(corners[k], corners[(k + 1) % 4], pit);
                    continue;
                }
                for (int k = 0; k < 4; k++)
                    inset[k] = shell.Add(Surface(Mathf.Lerp(tc, cornerT[k], 0.68f), Mathf.Lerp(c, cornerAngle[k], 0.68f)));
                for (int k = 0; k < 4; k++)
                {
                    int k1 = (k + 1) % 4;
                    shell.Face(corners[k], corners[k1], inset[k1]);
                    shell.Face(corners[k], inset[k1], inset[k]);
                    shell.Face(inset[k], inset[k1], pit);
                }
            }
        }
        // The half diamonds along the bottom and top rows.
        for (int j = 0; j < columns; j++)
        {
            int j1 = (j + 1) % columns;
            shell.Face(ridge[0, j], ridge[0, j1], ridge[1, j]);
            shell.Face(ridge[rows - 1, j], ridge[rows, j1], ridge[rows, j]);
        }
        // Under the cap: a lip turning in to a flat foot (the stem comes up through it); on top, a blunt point.
        var lip = new int[columns];
        for (int j = 0; j < columns; j++)
            lip[j] = shell.Add(centre + (u * Mathf.Cos(twist + j * step) + w * Mathf.Sin(twist + j * step)) * (Radius(bottom) * 0.62f));
        int foot = shell.Add(centre);
        int point = shell.Add(Surface(1f, 0f));
        for (int j = 0; j < columns; j++)
        {
            int j1 = (j + 1) % columns;
            shell.Face(lip[j], lip[j1], ridge[0, j1]);
            shell.Face(lip[j], ridge[0, j1], ridge[0, j]);
            shell.Face(foot, lip[j1], lip[j]);
            shell.Face(ridge[rows, j], ridge[rows, j1], point);
        }
        shell.FaceOutwards();
        return shell;
    }

    // ------------------------------------------------------------------ shaggy ink caps

    private static void BuildInkCap(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // A clump: a tall one and a few shorter ones round it, the middle of their feet at the pivot.
        int count = rng.Range(2, 5);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        var feet = new Vector3[count];
        var heights = new float[count];
        Vector3 mean = Vector3.zero;
        for (int i = 0; i < count; i++)
        {
            if (i == 0)
                heights[i] = rng.Range(4.6f, 5.4f);
            else
            {
                yaw += GoldenAngle + rng.Range(-0.4f, 0.4f);
                feet[i] = Horizontal(yaw) * rng.Range(0.8f, 1.25f);
                heights[i] = rng.Range(2.4f, 3.9f);
            }
            mean += feet[i];
        }
        mean /= count;
        for (int i = 0; i < count; i++)
        {
            Vector3 outward = i == 0 ? rng.OnCircle() : Horizontal(Mathf.Atan2(feet[i].z, feet[i].x));
            // Young caps stand closed and upright; older ones lean out, their rims opening and melting into ink.
            float age = i == 0 ? rng.Range(0.1f, 0.6f) : rng.Range(0f, 1f);
            Vector3 lean = outward * (heights[i] * rng.Range(0.04f, 0.1f) * (i == 0 ? 0.5f : 1f));
            AddInkCap(tree, feet[i] - mean, lean, heights[i], age);
        }
    }

    /// <summary>
    /// A shaggy ink cap <paramref name="height"/> tall: a slender white stem with a loose ring, under a tall white bell
    /// covered in shaggy scales, its gills black and its rim melting into black ink. The older (<paramref name="age"/>
    /// towards 1), the wider open the rim, the more of it black and the more drips hang off it.
    /// </summary>
    private static void AddInkCap(Assembly tree, Vector3 foot, Vector3 lean, float height, float age)
    {
        TreeRandom rng = tree.Shape;
        float capHeight = height * rng.Range(0.42f, 0.48f);
        float capRadius = capHeight * rng.Range(0.33f, 0.38f);
        float stemHeight = height - capHeight;
        float rs = height * rng.Range(0.05f, 0.058f);
        float[] at = { 0f, 0.1f, 0.45f, 0.8f, 1f };
        float[] shape = { 1.45f, 1.1f, 1f, 0.92f, 0.86f };
        Vector3 sway = rng.OnCircle() * (stemHeight * rng.Range(0.01f, 0.04f));
        var path = new List<Vector3>(at.Length + 1);
        var radii = new List<float>(at.Length + 1);
        for (int i = 0; i < at.Length; i++)
        {
            float t = at[i];
            path.Add(foot + Vector3.up * (stemHeight * t) + lean * (t * t) + sway * Mathf.Sin(Mathf.PI * t));
            radii.Add(rs * shape[i]);
        }
        Vector3 capBase = path[path.Count - 1];
        Vector3 capUp = (TreeShapes.Tangent(path, path.Count - 1) + Vector3.up * 2f).normalized;
        // The stem runs on up inside the bell, into the top of its hollow.
        path.Add(capBase + capUp * (capHeight * 0.6f));
        radii.Add(rs * 0.8f);
        tree.AddStem(Tube(tree, path, radii, 8, 0.04f));

        // A loose ring low on the stem.
        {
            const float t = 0.32f;
            Vector3 centre = foot + Vector3.up * (stemHeight * t) + lean * (t * t) + sway * Mathf.Sin(Mathf.PI * t);
            Vector3 axis = (lean * (2f * t) + sway * (Mathf.PI * Mathf.Cos(Mathf.PI * t)) + Vector3.up * stemHeight).normalized;
            float r = rs * 1.02f;
            var ring = new List<Vector2>
            {
                new Vector2(0f, 0f),
                new Vector2(r, 0f),
                new Vector2(r * 1.32f, -r * 0.12f),
                new Vector2(r * 1.38f, -r * 0.5f),
                new Vector2(r * 1.05f, -r * 0.62f),
                new Vector2(0f, -r * 0.62f),
            };
            int sides = tree.Ultra ? 24 : tree.High ? 16 : 8;
            tree.AddStem(TreeShapes.Revolve(centre, axis, ring, sides, 0.05f, tree.Fine));
        }

        // The bell: its hollow (the black gills) from high inside down to the rim, then up the outside to the top.
        int inner = tree.Ultra ? 5 : tree.High ? 3 : 2;
        int outer = tree.Ultra ? 12 : tree.High ? 8 : 5;
        float open = Mathf.Clamp01(age);
        var profile = new List<Vector2> { new Vector2(0f, 0.6f) };
        for (int i = 1; i <= inner; i++)
        {
            float s = i / (float)(inner + 1);
            profile.Add(new Vector2((0.9f + 0.2f * open * s) * Mathf.Pow(Mathf.Sin(s * Mathf.PI * 0.5f), 0.8f), 0.6f * Mathf.Pow(1f - s, 1.1f) + 0.03f * s));
        }
        profile.Add(new Vector2(0.92f + 0.25f * open, 0.02f + 0.02f * open));
        profile.Add(new Vector2(0.99f + 0.3f * open, 0.04f * open));
        float flare = 0.18f * open;
        for (int i = 0; i < outer; i++)
        {
            float phi = i / (float)outer * Mathf.PI * 0.5f;
            float s = i / (float)outer;
            profile.Add(new Vector2((1f + flare * (1f - s) * (1f - s)) * Mathf.Pow(Mathf.Cos(phi), 0.55f), 0.1f + 0.9f * Mathf.Sin(phi)));
        }
        profile.Add(new Vector2(0f, 1f));
        for (int i = 0; i < profile.Count; i++)
            profile[i] = new Vector2(profile[i].x * capRadius, profile[i].y * capHeight);
        int capSides = tree.Ultra ? 30 : tree.High ? 20 : 10;
        float ink = capHeight * (0.08f + 0.17f * open);
        tree.AddCap(TreeShapes.Revolve(capBase, capUp, profile, capSides, 0.03f, tree.Fine), TreeSwatch.InkCapWhite, tree.GlowHue(), 0.24f,
            TreeSwatch.InkBlack, capBase + capUp * ink, capUp);

        // Shaggy scales over the white part, pointing down; drawn where they are the same at every detail.
        Vector3 u = TreeShapes.AnyPerpendicular(capUp), w = Vector3.Cross(capUp, u);
        int scales = Mathf.Max(8, Mathf.RoundToInt(rng.Range(40f, 56f) * capRadius * capHeight / 1.8f));
        int scaleSides = tree.Ultra ? 6 : tree.High ? 5 : 3;
        float lowest = Mathf.Asin(Mathf.Clamp01((ink / capHeight + 0.06f - 0.1f) / 0.9f));
        for (int i = 0; i < scales; i++)
        {
            float phi = rng.Range(Mathf.Max(0.12f, lowest), 1.42f);
            float angle = rng.Range(0f, Mathf.PI * 2f);
            float size = capRadius * rng.Range(0.09f, 0.15f);
            Vector3 outward = u * Mathf.Cos(angle) + w * Mathf.Sin(angle);
            float x = Mathf.Pow(Mathf.Cos(phi), 0.55f) * capRadius, y = (0.1f + 0.9f * Mathf.Sin(phi)) * capHeight;
            // The way the bell faces there: across the outline's slope.
            float x2 = Mathf.Pow(Mathf.Cos(phi + 0.01f), 0.55f) * capRadius, y2 = (0.1f + 0.9f * Mathf.Sin(phi + 0.01f)) * capHeight;
            Vector3 along = (outward * (x2 - x) + capUp * (y2 - y)).normalized;
            Vector3 normal = (outward * (y2 - y) - capUp * (x2 - x)).normalized;
            Vector3 surface = capBase + capUp * y + outward * (x * 0.98f);
            Vector3 root = surface - normal * (size * 0.3f) + along * (size * 0.4f);
            Vector3 tip = surface + normal * (size * 0.45f) - along * (size * 1.2f);
            tree.AddSpot(TreeShapes.Tube(new[] { root, tip }, new[] { size * 0.6f }, scaleSides, 0.1f, tree.Fine, true), TreeSwatch.ParasolCap, -0.24f);
        }

        // Drops of ink hanging off an old rim.
        int drips = Mathf.Max(0, Mathf.RoundToInt((open - 0.4f) * 10f));
        int dripSides = tree.Ultra ? 6 : tree.High ? 5 : 3;
        float rimRadius = (0.99f + 0.3f * open) * capRadius, rimHeight = 0.04f * open * capHeight;
        for (int i = 0; i < drips; i++)
        {
            float angle = rng.Range(0f, Mathf.PI * 2f);
            Vector3 outward = u * Mathf.Cos(angle) + w * Mathf.Sin(angle);
            Vector3 hang = capBase + capUp * rimHeight + outward * (rimRadius * 0.96f);
            float length = capHeight * rng.Range(0.05f, 0.11f);
            TreeShell drop = TreeShapes.Tube(new[] { hang + Vector3.up * 0.03f, hang - Vector3.up * length }, new[] { capRadius * rng.Range(0.04f, 0.06f) }, dripSides, 0.1f, tree.Fine, true);
            tree.AddCap(drop, TreeSwatch.InkBlack, TreeSwatch.InkBlack, 0f, TreeSwatch.InkBlack, Vector3.zero, Vector3.zero);
        }
    }

    // ------------------------------------------------------------------ giant funnel mushroom

    private static void BuildFunnelMushroom(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch glow = tree.GlowHue();
        float footRadius = rng.Range(0.5f, 0.62f);
        float footHeight = rng.Range(0.4f, 0.55f);
        // A short, thick foot the trumpets rise from.
        tree.AddWood(Tube(tree, new[] { Vector3.zero, Vector3.up * (footHeight * 0.5f), Vector3.up * footHeight }, new[] { footRadius * 1.25f, footRadius, footRadius * 0.85f }, 9, 0.08f),
            TreeSwatch.Chanterelle, Assembly.Paint.Stem, -0.12f);
        int count = rng.Range(3, 6);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            float lead = i == 0 ? 1f : rng.Range(0.55f, 0.8f);
            float tilt = i == 0 ? rng.Range(0.05f, 0.15f) : rng.Range(0.5f, 0.8f);
            yaw += GoldenAngle + rng.Range(-0.3f, 0.3f);
            Vector3 outward = Horizontal(yaw);
            Vector3 axis = (Vector3.up + outward * tilt).normalized;
            float length = rng.Range(3.6f, 4.2f) * lead;
            float rim = rng.Range(1.2f, 1.5f) * Mathf.Lerp(0.55f, 1f, lead);
            Vector3 start = Vector3.up * (footHeight * 0.6f) + outward * (i == 0 ? 0f : footRadius * 0.55f);
            AddFunnel(tree, start, axis, length, rim, footRadius * 0.5f * Mathf.Lerp(0.75f, 1f, lead), glow);
        }
    }

    /// <summary>
    /// One trumpet: a stem from <paramref name="start"/> along <paramref name="axis"/> widening into a funnel whose wavy
    /// rim (about <paramref name="rim"/> across from the axis) is <paramref name="length"/> up; its underside ridged at
    /// High and Ultra detail.
    /// </summary>
    private static void AddFunnel(Assembly tree, Vector3 start, Vector3 axis, float length, float rim, float stemRadius, TreeSwatch glow)
    {
        TreeRandom rng = tree.Shape;
        int lobes = rng.Range(5, 8);
        float phase = rng.Range(0f, Mathf.PI * 2f);
        float waveHeight = rim * rng.Range(0.08f, 0.13f);
        // The stem (wood) up to where the funnel begins.
        tree.AddWood(Tube(tree, new[] { start, start + axis * (length * 0.25f), start + axis * (length * 0.45f) }, new[] { stemRadius, stemRadius * 0.86f, stemRadius * 0.8f }, 8, 0.05f),
            TreeSwatch.Chanterelle, Assembly.Paint.Stem, -0.12f);

        int sides = tree.Ultra ? 30 : tree.High ? 20 : 10;
        int under = tree.Ultra ? 9 : tree.High ? 6 : 3;
        int hollow = tree.Ultra ? 4 : tree.High ? 3 : 2;
        Vector3 u = TreeShapes.AnyPerpendicular(axis), w = Vector3.Cross(axis, u);
        float twist = tree.Fine.Range(0f, Mathf.PI * 2f);
        var rings = new List<Vector3[]>();
        var centres = new List<Vector3>();
        void Ring(float along, float radius, float wave, float lift, float ribs)
        {
            var ring = new Vector3[sides];
            Vector3 sum = Vector3.zero;
            for (int k = 0; k < sides; k++)
            {
                float angle = twist + k * Mathf.PI * 2f / sides;
                float swell = 1f + wave * Mathf.Sin(lobes * angle + phase);
                float rib = k % 2 == 1 ? 1f - ribs : 1f;
                float y = along + lift * Mathf.Sin(lobes * angle + phase + 0.9f);
                ring[k] = start + axis * y + (u * Mathf.Cos(angle) + w * Mathf.Sin(angle)) * (radius * swell * rib);
                sum += ring[k];
            }
            rings.Add(ring);
            centres.Add(start + axis * along);
        }
        // The underside: flaring out from the stem (inside it at first) to the rim, ridged along its outer part.
        for (int i = 0; i <= under; i++)
        {
            float s = i / (float)under;
            float flare = Mathf.Pow(s, 2.2f);
            Ring(length * Mathf.Lerp(0.32f, 0.98f, s), Mathf.Lerp(stemRadius * 0.85f, rim * 0.97f, flare), 0.1f * flare * s, waveHeight * flare * s * 0.8f,
                tree.High && s > 0.3f && s < 1f ? 0.035f : 0f);
        }
        // The rim and the lip over it, then down into the hollow of the funnel.
        Ring(length, rim, 0.1f, waveHeight, 0f);
        Ring(length + rim * 0.06f, rim * 0.93f, 0.1f, waveHeight * 0.95f, 0f);
        for (int i = 1; i <= hollow; i++)
        {
            float s = i / (float)(hollow + 1);
            Ring(length + rim * 0.04f - rim * 0.3f * Mathf.Pow(s, 1.5f), rim * 0.93f * (1f - s), 0.1f * (1f - s), waveHeight * (1f - s) * 0.8f, 0f);
        }
        Vector3 bottom = start + axis * (length - rim * 0.3f);
        tree.AddCap(TreeShapes.Loft(rings, centres, true, false, bottom), TreeSwatch.Chanterelle, glow, 0f, TreeSwatch.Chanterelle, Vector3.zero, Vector3.zero);
    }

    // ------------------------------------------------------------------ giant coral fungus

    private static void BuildCoralFungus(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch glow = tree.GlowHue();
        float footHeight = rng.Range(0.45f, 0.65f);
        float r0 = rng.Range(0.4f, 0.52f);
        // A pale foot, branching into pink arms that fork twice and end in fingers.
        tree.AddStem(Tube(tree, new[] { Vector3.zero, Vector3.up * (footHeight * 0.5f), Vector3.up * footHeight }, new[] { r0 * 1.35f, r0 * 1.05f, r0 * 0.92f }, 9, 0.1f));
        int arms = rng.Range(4, 6);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < arms; i++)
        {
            Vector3 outward = Horizontal(yaw + i * Mathf.PI * 2f / arms + rng.Range(-0.3f, 0.3f));
            Vector3 direction = (outward * rng.Range(0.6f, 0.95f) + Vector3.up).normalized;
            Vector3 start = Vector3.up * (footHeight * 0.8f) + outward * (r0 * 0.3f);
            CoralBranch(tree, start, direction, rng.Range(1.0f, 1.3f), r0 * rng.Range(0.42f, 0.5f), 0, glow);
        }
        CoralBranch(tree, Vector3.up * (footHeight * 0.9f), (Vector3.up + rng.OnCircle() * 0.15f).normalized, rng.Range(1.1f, 1.4f), r0 * 0.45f, 0, glow);
    }

    /// <summary>
    /// One branch of a coral fungus from <paramref name="start"/>, bending up as it grows: at depth 2 a finger with a
    /// rounded tip, otherwise an arm forking into two or three thinner branches.
    /// </summary>
    private static void CoralBranch(Assembly tree, Vector3 start, Vector3 direction, float length, float radius, int depth, TreeSwatch glow)
    {
        TreeRandom rng = tree.Shape;
        Vector3 bent = (direction + Vector3.up * 0.45f).normalized;
        Vector3 mid = start + direction * (length * 0.5f);
        Vector3 end = mid + bent * (length * 0.5f);
        if (depth >= 2)
        {
            Vector3 tip = end + bent * (radius * 0.75f);
            tree.AddFlesh(Tube(tree, new[] { start, mid, end, tip }, new[] { radius, radius * 0.9f, radius * 0.78f }, 5, 0.06f, true), TreeSwatch.CoralPink, glow, 0.1f);
            return;
        }
        tree.AddFlesh(Tube(tree, new[] { start, mid, end }, new[] { radius, radius * 0.88f, radius * 0.8f }, 6, 0.06f), TreeSwatch.CoralPink, glow, -0.05f * (2 - depth));
        int forks = rng.Range(2, 4);
        float spin = rng.Range(0f, Mathf.PI * 2f);
        Vector3 side = TreeShapes.AnyPerpendicular(bent);
        for (int k = 0; k < forks; k++)
        {
            Vector3 across = TreeShapes.Rotate(side, bent, spin + k * Mathf.PI * 2f / forks + rng.Range(-0.3f, 0.3f));
            Vector3 child = (bent + across * rng.Range(0.45f, 0.8f) + Vector3.up * 0.2f).normalized;
            CoralBranch(tree, end - bent * (radius * 0.4f), child, length * rng.Range(0.68f, 0.8f), radius * rng.Range(0.68f, 0.76f), depth + 1, glow);
        }
    }

    // ------------------------------------------------------------------ tiered mushroom

    private static void BuildTieredMushroom(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        TreeSwatch glow = tree.GlowHue();
        float height = rng.Range(6.0f, 7.0f);
        float r0 = rng.Range(0.26f, 0.32f);
        Vector3 lean = rng.OnCircle() * rng.Range(0.3f, 0.8f);
        Vector3 sway = rng.OnCircle() * rng.Range(0.15f, 0.35f);
        // A stalk curving gently up and thinning towards the top.
        const int segments = 6;
        var path = new List<Vector3>(segments + 1);
        var radii = new List<float>(segments + 1);
        for (int j = 0; j <= segments; j++)
        {
            float t = j / (float)segments;
            path.Add(Vector3.up * (height * t) + lean * (t * t) + sway * Mathf.Sin(Mathf.PI * t));
            radii.Add(r0 * Mathf.Lerp(1.55f, 0.5f, Mathf.Pow(t, 0.8f)));
        }
        tree.AddStem(Tube(tree, path, radii, 9, 0.05f));
        RootFlares(tree, Vector3.zero, r0 * 1.3f, rng.Range(4, 6), r0 * 1.8f + 0.3f, TreeSwatch.MushroomStem, Assembly.Paint.Stem);

        // Flat caps stacked up the stalk like the roofs of a pagoda, wide at the bottom, up to a small dome on top.
        int tiers = rng.Range(4, 6);
        float widest = rng.Range(2.1f, 2.5f);
        for (int i = 0; i < tiers; i++)
        {
            float f = i / (float)(tiers - 1);
            float t = Mathf.Lerp(0.34f, 1f, Mathf.Pow(f, 0.9f));
            Vector3 at = Vector3.up * (height * t) + lean * (t * t) + sway * Mathf.Sin(Mathf.PI * t);
            Vector3 tangent = (Vector3.up * height + lean * (2f * t) + sway * (Mathf.PI * Mathf.Cos(Mathf.PI * t))).normalized;
            Vector3 capUp = (tangent + Vector3.up * 1.5f).normalized;
            float r = widest * Mathf.Lerp(1f, 0.32f, f) * rng.Range(0.92f, 1.06f);
            AddTier(tree, at, capUp, r, i == tiers - 1, glow, i % 2 == 0 ? 0.05f : -0.05f);
        }
    }

    /// <summary>
    /// One cap of a tiered mushroom round <paramref name="centre"/>, facing <paramref name="up"/>: a flat underside of
    /// gills, an upturned lip, and a roof rising to the stalk - hollowed like a pagoda's, or (<paramref name="top"/>)
    /// domed.
    /// </summary>
    private static void AddTier(Assembly tree, Vector3 centre, Vector3 up, float r, bool top, TreeSwatch glow, float shade)
    {
        int under = tree.Ultra ? 4 : tree.High ? 3 : 1;
        int over = tree.Ultra ? 8 : tree.High ? 5 : 2;
        float lift = top ? 0.6f : 0.32f;
        var p = new List<Vector2> { new Vector2(0f, 0.08f) };
        for (int i = 1; i <= under; i++)
        {
            float s = i / (float)(under + 1);
            p.Add(new Vector2(s * 0.9f, 0.08f * (1f - s) - 0.01f * s));
        }
        p.Add(new Vector2(0.97f, -0.01f));
        p.Add(new Vector2(1f, 0.04f));
        p.Add(new Vector2(0.96f, 0.09f));
        for (int j = 1; j <= over; j++)
        {
            float s = j / (float)(over + 1);
            p.Add(new Vector2(0.9f * (1f - s), 0.08f + lift * Mathf.Pow(s, top ? 0.7f : 1.6f)));
        }
        p.Add(new Vector2(0f, 0.08f + lift));
        for (int i = 0; i < p.Count; i++)
            p[i] *= r;
        int sides = tree.Ultra ? 36 : tree.High ? 24 : 12;
        tree.AddCap(TreeShapes.Revolve(centre, up, p, Smaller(sides, r, 1.2f), 0.03f, tree.Fine), TreeSwatch.TieredCap, glow, shade);
    }
}
