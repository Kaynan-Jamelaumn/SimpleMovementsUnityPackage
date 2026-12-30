using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A small deterministic random generator (xorshift32): the same seed gives the same tree on every platform and Unity
/// version, without touching UnityEngine.Random's global state.
/// </summary>
public sealed class TreeRandom
{
    private uint state;

    public TreeRandom(int seed)
    {
        uint z = Scramble(unchecked((uint)seed + 0x9E3779B9u));
        state = z == 0 ? 0x6D2B79F5u : z;
    }

    public uint NextUInt()
    {
        uint x = state;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        state = x;
        return x;
    }

    /// <summary>A number in [0, 1).</summary>
    public float Value => (NextUInt() >> 8) * (1f / 16777216f);

    /// <summary>A number in [min, max).</summary>
    public float Range(float min, float max) => min + (max - min) * Value;

    /// <summary>An integer in [min, max) (max excluded, like UnityEngine.Random.Range).</summary>
    public int Range(int min, int max) => max <= min ? min : min + (int)(NextUInt() % (uint)(max - min));

    public bool Chance(float probability) => Value < probability;

    /// <summary>A horizontal unit vector at a random angle.</summary>
    public Vector3 OnCircle()
    {
        float angle = Range(0f, Mathf.PI * 2f);
        return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
    }

    /// <summary>Combines numbers into one well-mixed seed.</summary>
    public static int Hash(int a, int b, int c)
    {
        uint h = Scramble(unchecked((uint)a * 0x9E3779B1u));
        h = Scramble(h ^ unchecked((uint)b * 0x85EBCA77u));
        h = Scramble(h ^ unchecked((uint)c * 0xC2B2AE3Du));
        return unchecked((int)h);
    }

    private static uint Scramble(uint z)
    {
        z = (z ^ (z >> 16)) * 0x85EBCA6Bu;
        z = (z ^ (z >> 13)) * 0xC2B2AE35u;
        return z ^ (z >> 16);
    }
}

/// <summary>
/// A closed surface with shared vertices (a trunk, a branch, a leaf cluster...), before it is flattened into the tree's
/// mesh. Faces use Unity's winding: Cross(b - a, c - a) points out of the shell.
/// </summary>
public sealed class TreeShell
{
    public readonly List<Vector3> Points = new List<Vector3>();
    public readonly List<int> Faces = new List<int>();

    public int FaceCount => Faces.Count / 3;

    public int Add(Vector3 point)
    {
        Points.Add(point);
        return Points.Count - 1;
    }

    public void Face(int a, int b, int c)
    {
        Faces.Add(a);
        Faces.Add(b);
        Faces.Add(c);
    }

    /// <summary>
    /// Turns every face over if the shell faces inwards (its faces enclose a negative volume), so a closed shell built
    /// either way round faces out.
    /// </summary>
    public void FaceOutwards()
    {
        double volume = 0;
        for (int f = 0; f < Faces.Count; f += 3)
            volume += Vector3.Dot(Points[Faces[f]], Vector3.Cross(Points[Faces[f + 1]], Points[Faces[f + 2]]));
        if (volume >= 0)
            return;
        for (int f = 0; f < Faces.Count; f += 3)
        {
            int b = Faces[f + 1];
            Faces[f + 1] = Faces[f + 2];
            Faces[f + 2] = b;
        }
    }

    /// <summary>Lifts every point below the ground up to it (roots and trunk feet end flat on y = 0).</summary>
    public void ClampAboveGround()
    {
        for (int i = 0; i < Points.Count; i++)
        {
            Vector3 p = Points[i];
            if (p.y < 0f)
                Points[i] = new Vector3(p.x, 0f, p.z);
        }
    }
}

/// <summary>The closed building blocks of the trees: lofted tubes and blades, and jittered icospheres.</summary>
public static class TreeShapes
{
    /// <summary>
    /// A closed surface through rings of points (all with the same number of points), like a tube or a blade. Ring i
    /// sits around <paramref name="centres"/>[i]; the start is closed by a fan around the first centre, the end by a
    /// fan around the last centre or by a point (<paramref name="tip"/>). The rings may go either way round: the faces
    /// are turned to face out.
    /// </summary>
    public static TreeShell Loft(IList<Vector3[]> rings, IList<Vector3> centres, bool capStart, bool capEnd, Vector3? tip)
    {
        var shell = new TreeShell();
        int count = rings.Count;
        int sides = rings[0].Length;

        // The faces below are written for rings whose area vector (the sum of Cross(p[k] - centre, p[k+1] - centre))
        // points back along the path; reverse the rings when they turn the other way. The path's direction is taken
        // from the first centre that has moved (rings can start flat, like the rings of a cut face).
        Vector3 forward = tip.HasValue ? tip.Value - centres[0] : Vector3.up;
        for (int i = 1; i < count; i++)
        {
            if ((centres[i] - centres[0]).sqrMagnitude > 1e-10f)
            {
                forward = centres[i] - centres[0];
                break;
            }
        }
        Vector3 area = Vector3.zero;
        Vector3[] first = rings[0];
        for (int k = 0; k < sides; k++)
            area += Vector3.Cross(first[k] - centres[0], first[(k + 1) % sides] - centres[0]);
        bool reverse = Vector3.Dot(area, forward) > 0f;

        var index = new int[count, sides];
        for (int i = 0; i < count; i++)
            for (int k = 0; k < sides; k++)
                index[i, k] = shell.Add(rings[i][reverse ? sides - 1 - k : k]);

        for (int i = 0; i < count - 1; i++)
        {
            for (int k = 0; k < sides; k++)
            {
                int k1 = (k + 1) % sides;
                int a = index[i, k], b = index[i, k1], c = index[i + 1, k1], d = index[i + 1, k];
                shell.Face(a, c, b);
                shell.Face(a, d, c);
            }
        }

        if (capStart)
        {
            int centre = shell.Add(centres[0]);
            for (int k = 0; k < sides; k++)
                shell.Face(centre, index[0, k], index[0, (k + 1) % sides]);
        }

        int last = count - 1;
        if (tip.HasValue)
        {
            int point = shell.Add(tip.Value);
            for (int k = 0; k < sides; k++)
                shell.Face(index[last, k], point, index[last, (k + 1) % sides]);
        }
        else if (capEnd)
        {
            int centre = shell.Add(centres[last]);
            for (int k = 0; k < sides; k++)
                shell.Face(centre, index[last, (k + 1) % sides], index[last, k]);
        }
        return shell;
    }

    /// <summary>
    /// A tapering tube along a path (a trunk, a branch, a root): a ring of <paramref name="sides"/> points around every
    /// path point, its radius jittered by up to <paramref name="jitter"/> (a share of it). The rings follow the path
    /// without twisting. Closed at both ends, or ending in a point when <paramref name="pointed"/> (the last path point
    /// is then the tip). <paramref name="profile"/> (one factor per side) shapes the cross-section, like a cactus's ribs.
    /// </summary>
    public static TreeShell Tube(IList<Vector3> path, IList<float> radii, int sides, float jitter, TreeRandom rng, bool pointed = false, float[] profile = null)
    {
        int ringCount = pointed ? path.Count - 1 : path.Count;
        var rings = new List<Vector3[]>(ringCount);
        var centres = new List<Vector3>(ringCount);
        float twist = rng.Range(0f, Mathf.PI * 2f);
        Vector3 u = Vector3.zero;
        for (int i = 0; i < ringCount; i++)
        {
            Vector3 d = Tangent(path, i);
            if (i == 0)
                u = AnyPerpendicular(d);
            else
            {
                // Parallel transport: keep the previous ring's orientation, bent onto this ring's plane.
                u -= d * Vector3.Dot(u, d);
                u = u.sqrMagnitude < 1e-8f ? AnyPerpendicular(d) : u.normalized;
            }
            Vector3 w = Vector3.Cross(u, d);
            var ring = new Vector3[sides];
            for (int k = 0; k < sides; k++)
            {
                float angle = twist + k * Mathf.PI * 2f / sides;
                float radius = radii[i] * (1f + rng.Range(-jitter, jitter)) * (profile != null ? profile[k % profile.Length] : 1f);
                ring[k] = path[i] + (u * Mathf.Cos(angle) + w * Mathf.Sin(angle)) * radius;
            }
            rings.Add(ring);
            centres.Add(path[i]);
        }
        return Loft(rings, centres, true, !pointed, pointed ? path[path.Count - 1] : (Vector3?)null);
    }

    /// <summary>
    /// A closed surface of revolution (a mushroom's cap, a skirt): the outline <paramref name="profile"/> - (distance from
    /// the axis, height along it) pairs, from a point on the axis round to another point on the axis - turned round the
    /// axis through <paramref name="origin"/> along the unit <paramref name="up"/>, with <paramref name="sides"/> points a
    /// ring, each pushed in or out by up to <paramref name="jitter"/> (a share of its distance from the axis). The first
    /// and last profile points are the poles (their distance from the axis is ignored). Faces out either way round.
    /// </summary>
    public static TreeShell Revolve(Vector3 origin, Vector3 up, IList<Vector2> profile, int sides, float jitter, TreeRandom rng)
    {
        var shell = new TreeShell();
        Vector3 u = AnyPerpendicular(up);
        Vector3 w = Vector3.Cross(up, u);
        float twist = rng.Range(0f, Mathf.PI * 2f);
        int rings = profile.Count - 2;
        int bottom = shell.Add(origin + up * profile[0].y);
        var index = new int[rings, sides];
        for (int i = 0; i < rings; i++)
        {
            Vector2 p = profile[i + 1];
            for (int k = 0; k < sides; k++)
            {
                float angle = twist + k * Mathf.PI * 2f / sides;
                float r = p.x * (1f + rng.Range(-jitter, jitter));
                index[i, k] = shell.Add(origin + up * p.y + (u * Mathf.Cos(angle) + w * Mathf.Sin(angle)) * r);
            }
        }
        int top = shell.Add(origin + up * profile[profile.Count - 1].y);
        for (int k = 0; k < sides; k++)
        {
            int k1 = (k + 1) % sides;
            shell.Face(bottom, index[0, k1], index[0, k]);
            for (int i = 0; i < rings - 1; i++)
            {
                shell.Face(index[i, k], index[i, k1], index[i + 1, k1]);
                shell.Face(index[i, k], index[i + 1, k1], index[i + 1, k]);
            }
            shell.Face(top, index[rings - 1, k], index[rings - 1, k1]);
        }
        shell.FaceOutwards();
        return shell;
    }

    /// <summary>
    /// A box round <paramref name="centre"/> along the axes <paramref name="x"/>, <paramref name="y"/> and
    /// <paramref name="z"/> (unit vectors at right angles, z = Cross(x, y)), <paramref name="half"/> its half-size along
    /// each, its edges and corners rounded off by <paramref name="bevel"/> in <paramref name="steps"/> facets a side: 0, a
    /// sharp box (12 triangles); 1, two facets an edge (108 triangles); 2, four facets an edge (300 triangles). Its faces
    /// stay where the sharp box's are, so it fills the same box at every step.
    /// </summary>
    public static TreeShell RoundedBox(Vector3 centre, Vector3 x, Vector3 y, Vector3 z, Vector3 half, float bevel, int steps)
    {
        var shell = new TreeShell();
        float smallest = Mathf.Min(half.x, Mathf.Min(half.y, half.z));
        bevel = steps <= 0 ? 0f : Mathf.Clamp(bevel, 0f, 0.45f * smallest);
        if (bevel <= 0f)
            steps = 0;
        // The grid lines along each axis: the faces, the edges of the flat middles and the lines between the facets of
        // the rounding (spaced so the facets turn by equal angles).
        var lines = new float[3][];
        for (int a = 0; a < 3; a++)
        {
            float h = half[a], inner = h - bevel;
            var list = new List<float> { -h };
            if (steps > 0)
            {
                for (int i = steps - 1; i >= 1; i--)
                    list.Add(-inner - bevel * Mathf.Tan(i * Mathf.PI * 0.25f / steps));
                list.Add(-inner);
                list.Add(inner);
                for (int i = 1; i < steps; i++)
                    list.Add(inner + bevel * Mathf.Tan(i * Mathf.PI * 0.25f / steps));
            }
            list.Add(h);
            lines[a] = list.ToArray();
        }
        int nx = lines[0].Length, ny = lines[1].Length, nz = lines[2].Length;
        var index = new Dictionary<int, int>();
        int Corner(int i, int j, int k)
        {
            int key = (i * ny + j) * nz + k;
            if (index.TryGetValue(key, out int found))
                return found;
            // On the surface of the sharp box, pulled onto the rounded one: the nearest point of the box shrunk by the
            // bevel, pushed out by the bevel towards the grid point.
            var p = new Vector3(lines[0][i], lines[1][j], lines[2][k]);
            var core = new Vector3(Mathf.Clamp(p.x, bevel - half.x, half.x - bevel), Mathf.Clamp(p.y, bevel - half.y, half.y - bevel), Mathf.Clamp(p.z, bevel - half.z, half.z - bevel));
            Vector3 d = p - core;
            if (d.sqrMagnitude > 1e-12f)
                p = core + d.normalized * bevel;
            found = shell.Add(centre + x * p.x + y * p.y + z * p.z);
            index.Add(key, found);
            return found;
        }
        int[] counts = { nx, ny, nz };
        // Each face: the axis it faces along (a, at its low or high end) and the two axes across it (b, c), turning the
        // right way round so that b then c winds out of the box.
        for (int a = 0; a < 3; a++)
        {
            int b = (a + 1) % 3, c = (a + 2) % 3;
            for (int end = 0; end < 2; end++)
            {
                int fixedLine = end == 0 ? 0 : counts[a] - 1;
                for (int u = 0; u < counts[b] - 1; u++)
                {
                    for (int v = 0; v < counts[c] - 1; v++)
                    {
                        int Q(int du, int dv)
                        {
                            var g = new int[3];
                            g[a] = fixedLine;
                            g[b] = u + du;
                            g[c] = v + dv;
                            return Corner(g[0], g[1], g[2]);
                        }
                        int p00 = Q(0, 0), p10 = Q(1, 0), p11 = Q(1, 1), p01 = Q(0, 1);
                        if (end == 1)
                        {
                            shell.Face(p00, p10, p11);
                            shell.Face(p00, p11, p01);
                        }
                        else
                        {
                            shell.Face(p00, p11, p10);
                            shell.Face(p00, p01, p11);
                        }
                    }
                }
            }
        }
        shell.FaceOutwards();
        return shell;
    }

    /// <summary>
    /// The outline of a regular polygon of <paramref name="sides"/> corners on the unit circle, counter-clockwise from
    /// the angle <paramref name="twist"/>. With <paramref name="round"/> above 0 each corner is cut back a share
    /// <paramref name="cut"/> of its sides and rounded by <paramref name="round"/> + 1 points.
    /// </summary>
    public static Vector2[] Polygon(int sides, float twist = 0f, float cut = 0f, int round = 0)
    {
        var corners = new Vector2[sides];
        for (int k = 0; k < sides; k++)
        {
            float angle = twist + k * Mathf.PI * 2f / sides;
            corners[k] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        if (round <= 0 || cut <= 0f)
            return corners;
        var outline = new Vector2[sides * (round + 1)];
        for (int k = 0; k < sides; k++)
        {
            Vector2 corner = corners[k];
            Vector2 a = corner + (corners[(k + sides - 1) % sides] - corner) * cut;
            Vector2 b = corner + (corners[(k + 1) % sides] - corner) * cut;
            for (int i = 0; i <= round; i++)
            {
                // A curve from a to b with the corner as its control point.
                float t = i / (float)round;
                outline[k * (round + 1) + i] = a * ((1f - t) * (1f - t)) + corner * (2f * t * (1f - t)) + b * (t * t);
            }
        }
        return outline;
    }

    /// <summary>
    /// A closed solid of stacked outlines (a block, a column, a pyramid, a crystal): for each ring (scale, height) the
    /// <paramref name="outline"/> (see <see cref="Polygon"/>) scaled and set that high along the unit
    /// <paramref name="up"/> from <paramref name="origin"/>, its x towards the unit <paramref name="right"/> (at right
    /// angles to up). Closed flat at the first ring, and flat at the last or with a point <paramref name="tip"/> up the
    /// axis.
    /// </summary>
    public static TreeShell Stack(Vector3 origin, Vector3 up, Vector3 right, IList<Vector2> outline, IList<Vector2> rings, float? tip = null)
    {
        Vector3 forward = Vector3.Cross(right, up);
        var sections = new List<Vector3[]>(rings.Count);
        var centres = new List<Vector3>(rings.Count);
        foreach (Vector2 ring in rings)
        {
            Vector3 centre = origin + up * ring.y;
            var section = new Vector3[outline.Count];
            for (int k = 0; k < outline.Count; k++)
                section[k] = centre + (right * outline[k].x + forward * outline[k].y) * ring.x;
            sections.Add(section);
            centres.Add(centre);
        }
        return Loft(sections, centres, true, !tip.HasValue, tip.HasValue ? origin + up * tip.Value : (Vector3?)null);
    }

    /// <summary>A unit icosphere: 20 faces, times 4 per subdivision (0: 20, 1: 80, 2: 320).</summary>
    public static TreeShell Icosphere(int subdivisions)
    {
        var shell = new TreeShell();
        float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
        Vector3[] corners =
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
        };
        foreach (Vector3 c in corners)
            shell.Add(c.normalized);
        int[] faces =
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
            1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
            4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };
        shell.Faces.AddRange(faces);

        for (int s = 0; s < subdivisions; s++)
        {
            var midpoints = new Dictionary<long, int>();
            var next = new List<int>(shell.Faces.Count * 4);
            for (int f = 0; f < shell.Faces.Count; f += 3)
            {
                int a = shell.Faces[f], b = shell.Faces[f + 1], c = shell.Faces[f + 2];
                int ab = Midpoint(shell, midpoints, a, b);
                int bc = Midpoint(shell, midpoints, b, c);
                int ca = Midpoint(shell, midpoints, c, a);
                next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
            }
            shell.Faces.Clear();
            shell.Faces.AddRange(next);
        }
        return shell;
    }

    /// <summary>
    /// A leaf cluster: an icosphere with radii <paramref name="radii"/>, every corner pushed in or out by up to
    /// <paramref name="jitter"/> (a share of the radius) and a flatter underside, turned by <paramref name="yaw"/>
    /// (radians) around the vertical. <paramref name="lumps"/> rounded swellings (mostly on its top and sides, each up
    /// to <paramref name="lumpHeight"/> of the radius) make it a lumpy clump of leaves rather than a ball. Still closed:
    /// the corners are shared by their faces.
    /// </summary>
    public static TreeShell Blob(Vector3 centre, Vector3 radii, int subdivisions, float jitter, float yaw, TreeRandom rng, int lumps = 0, float lumpHeight = 0.25f)
    {
        TreeShell shell = Icosphere(subdivisions);
        var lobes = new Vector3[lumps];
        var heights = new float[lumps];
        for (int l = 0; l < lumps; l++)
        {
            Vector3 d = rng.OnCircle();
            d.y = rng.Range(-0.25f, 1.1f);
            lobes[l] = d.normalized;
            heights[l] = lumpHeight * rng.Range(0.55f, 1.15f);
        }
        for (int i = 0; i < shell.Points.Count; i++)
        {
            Vector3 p = shell.Points[i];
            float swell = 0f;
            for (int l = 0; l < lumps; l++)
            {
                float c = Vector3.Dot(p, lobes[l]);
                if (c > 0f)
                    swell += heights[l] * c * c * c;
            }
            Vector3 q = p * (1f + swell + rng.Range(-jitter, jitter));
            if (q.y < -0.35f)
                q.y = -0.35f + (q.y + 0.35f) * 0.55f;
            q = new Vector3(q.x * radii.x, q.y * radii.y, q.z * radii.z);
            shell.Points[i] = centre + RotateY(q, yaw);
        }
        return shell;
    }

    /// <summary>A unit vector in a random direction.</summary>
    public static Vector3 RandomDirection(TreeRandom rng)
    {
        float y = rng.Range(-1f, 1f);
        float r = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
        float angle = rng.Range(0f, Mathf.PI * 2f);
        return new Vector3(Mathf.Cos(angle) * r, y, Mathf.Sin(angle) * r);
    }

    /// <summary>
    /// Turns <paramref name="v"/> by <paramref name="radians"/> around the unit <paramref name="axis"/> (right-handed
    /// about the axis in a right-handed frame; Unity's frame is left-handed, so seen from the axis's tip it turns
    /// clockwise - the sense does not matter where it is used: random spreads).
    /// </summary>
    public static Vector3 Rotate(Vector3 v, Vector3 axis, float radians)
    {
        float c = Mathf.Cos(radians), s = Mathf.Sin(radians);
        return v * c + Vector3.Cross(axis, v) * s + axis * (Vector3.Dot(axis, v) * (1f - c));
    }

    /// <summary>A point on a quadratic Bezier curve.</summary>
    public static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, float t)
    {
        float u = 1f - t;
        return a * (u * u) + b * (2f * u * t) + c * (t * t);
    }

    public static Vector3 RotateY(Vector3 v, float radians)
    {
        float c = Mathf.Cos(radians), s = Mathf.Sin(radians);
        return new Vector3(v.x * c - v.z * s, v.y, v.x * s + v.z * c);
    }

    /// <summary>A unit vector perpendicular to <paramref name="d"/>.</summary>
    public static Vector3 AnyPerpendicular(Vector3 d)
    {
        Vector3 other = Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right;
        return Vector3.Cross(other, d).normalized;
    }

    /// <summary>The direction of a path at one of its points (averaged over its two neighbours).</summary>
    public static Vector3 Tangent(IList<Vector3> path, int i)
    {
        Vector3 d;
        if (path.Count < 2)
            d = Vector3.up;
        else if (i == 0)
            d = path[1] - path[0];
        else if (i == path.Count - 1)
            d = path[i] - path[i - 1];
        else
            d = path[i + 1] - path[i - 1];
        return d.sqrMagnitude < 1e-10f ? Vector3.up : d.normalized;
    }

    /// <summary>The point of a path (whose heights only rise) at height <paramref name="y"/>.</summary>
    public static Vector3 PointAtHeight(IList<Vector3> path, float y)
    {
        if (y <= path[0].y)
            return new Vector3(path[0].x, y, path[0].z);
        for (int i = 1; i < path.Count; i++)
        {
            if (y <= path[i].y)
            {
                float span = path[i].y - path[i - 1].y;
                float t = span <= 1e-6f ? 1f : (y - path[i - 1].y) / span;
                Vector3 p = Vector3.Lerp(path[i - 1], path[i], t);
                return new Vector3(p.x, y, p.z);
            }
        }
        Vector3 last = path[path.Count - 1];
        return new Vector3(last.x, y, last.z);
    }

    private static int Midpoint(TreeShell shell, Dictionary<long, int> cache, int a, int b)
    {
        long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        if (cache.TryGetValue(key, out int index))
            return index;
        index = shell.Add(((shell.Points[a] + shell.Points[b]) * 0.5f).normalized);
        cache[key] = index;
        return index;
    }
}
