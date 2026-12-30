using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lightning: a jagged channel from the clouds to the ground with branches, in two or three strokes, and the sparks on the ground that
/// announce a strike at a player. Drawn by the <see cref="WeatherView"/>.
/// </summary>
internal sealed class WeatherBolts
{
    private sealed class Bolt
    {
        public Mesh Mesh;
        public Vector3 Ground;
        public Bounds Bounds;
        public float Since, Seconds, Bright;
        public bool Sparks;
        public readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
    }

    private static readonly int ColorAId = Shader.PropertyToID("_ColorA"), ColorBId = Shader.PropertyToID("_ColorB");
    private static readonly Color Core = new Color(1f, 1f, 1f, 1f), Glow = new Color(0.42f, 0.5f, 1.15f, 1f), SparkGlow = new Color(0.3f, 0.5f, 1.2f, 1f);

    private readonly WeatherView view;
    private readonly List<Bolt> bolts = new List<Bolt>();
    private readonly List<Vector3> points = new List<Vector3>(), ways = new List<Vector3>(), path = new List<Vector3>();
    private readonly List<Vector4> corners = new List<Vector4>();
    private readonly List<int> triangles = new List<int>();
    private float now;

    // Sparks before a strike.
    private Vector3 chargedAt;
    private float chargedUntil, nextSpark;

    internal WeatherBolts(WeatherView view)
    {
        this.view = view;
        view.Extras.Add(Draw);
    }

    /// <summary>
    /// How bright lightning is, a time after it struck: two or three strokes that die away within half a second (one soft one for players
    /// who want less motion on the screen).
    /// </summary>
    internal static float Flicker(float age, float own)
    {
        if (age < 0f || age > 0.6f)
            return 0f;
        if (GameSettings.ReduceMotion)
            return 0.35f * Mathf.Sin(Mathf.Clamp01(age / 0.5f) * Mathf.PI);
        float second = 0.07f + 0.05f * own, third = 0.19f + 0.09f * own;
        float light = Mathf.Exp(-age * 22f);
        if (age > second)
            light += 0.85f * Mathf.Exp(-(age - second) * 18f);
        if (age > third && own > 0.35f)
            light += 0.55f * Mathf.Exp(-(age - third) * 12f);
        return Mathf.Clamp01(light);
    }

    /// <summary>Lightning strikes at a place on the ground.</summary>
    internal void Strike(Vector3 ground, float distance)
    {
        Begin();
        float high = UnityEngine.Random.Range(260f, 380f);
        var top = new Vector3(UnityEngine.Random.Range(-70f, 70f), high, UnityEngine.Random.Range(-70f, 70f));
        float wide = Mathf.Lerp(1.6f, 6.5f, distance / 600f); // far ones would be hairs
        Jagged(top, Vector3.zero, 6, 0.09f);
        var channel = path.ToArray();
        Ribbon(wide, wide * 0.8f, 1f, 1f);
        int branches = UnityEngine.Random.Range(4, 8);
        for (int i = 0; i < branches; i++)
        {
            int at = UnityEngine.Random.Range(channel.Length / 10, channel.Length * 7 / 10);
            Vector3 from = channel[at];
            float turn = UnityEngine.Random.value * Mathf.PI * 2f, far = high * UnityEngine.Random.Range(0.12f, 0.34f);
            var to = from + new Vector3(Mathf.Cos(turn) * far, -far * UnityEngine.Random.Range(0.35f, 1.1f), Mathf.Sin(turn) * far);
            to.y = Mathf.Max(to.y, 12f);
            Jagged(from, to, 4, 0.12f);
            Ribbon(wide * 0.55f, wide * 0.12f, 0.55f, 0.05f);
        }
        Finish(ground, 0.6f, 1f, false);
    }

    /// <summary>The air crackles at a place: lightning will strike there in <paramref name="seconds"/>.</summary>
    internal void Charge(Vector3 ground, float seconds)
    {
        chargedAt = ground;
        chargedUntil = now + seconds;
        nextSpark = now;
    }

    internal void Tick(float dt)
    {
        now += dt;
        for (int i = bolts.Count - 1; i >= 0; i--)
            if (now - bolts[i].Since > bolts[i].Seconds)
            {
                WeatherView.Destroy(bolts[i].Mesh);
                bolts.RemoveAt(i);
            }
        if (now >= chargedUntil || now < nextSpark)
            return;
        // Small arcs jump over the ground, more and more of them, and reach up at the end.
        float left = Mathf.Clamp01((chargedUntil - now) / 1.5f);
        nextSpark = now + Mathf.Lerp(0.03f, 0.13f, left);
        Begin();
        for (int i = 0; i < 3; i++)
        {
            float a = UnityEngine.Random.value * Mathf.PI * 2f, b = a + UnityEngine.Random.Range(0.6f, 2.2f), r = UnityEngine.Random.Range(0.3f, 1.7f);
            var from = new Vector3(Mathf.Cos(a) * r, 0.05f, Mathf.Sin(a) * r);
            var to = new Vector3(Mathf.Cos(b) * r, UnityEngine.Random.Range(0.05f, Mathf.Lerp(2.6f, 0.5f, left)), Mathf.Sin(b) * r);
            Jagged(from, to, 4, 0.2f);
            Ribbon(0.075f, 0.04f, 0.9f, 0.5f);
        }
        Finish(chargedAt, 0.09f, Mathf.Lerp(1f, 0.5f, left), true);
    }

    private void Draw(Camera camera, Material material)
    {
        foreach (Bolt bolt in bolts)
        {
            float age = now - bolt.Since, light = bolt.Sparks ? 1f - age / bolt.Seconds : Mathf.Max(Flicker(age, bolt.Bright * 0.7f % 1f), 0f);
            if (light < 0.02f)
                continue;
            bolt.Block.SetVector(ColorAId, Core);
            bolt.Block.SetVector(ColorBId, bolt.Sparks ? SparkGlow : Glow);
            view.Submit(camera, bolt.Block, WeatherView.Bolt, bolt.Ground, new Vector4(1f, 1f, 1f, light * bolt.Bright), bolt.Mesh, bolt.Bounds);
        }
    }

    internal void Delete()
    {
        view.Extras.Remove(Draw);
        foreach (Bolt bolt in bolts)
            WeatherView.Destroy(bolt.Mesh);
        bolts.Clear();
    }

    // ------------------------------------------------------------------ making them

    private void Begin()
    {
        points.Clear();
        ways.Clear();
        corners.Clear();
        triangles.Clear();
    }

    // A line that is broken in the middle again and again, each time a little to the side.
    private void Jagged(Vector3 from, Vector3 to, int times, float aside)
    {
        path.Clear();
        path.Add(from);
        path.Add(to);
        float off = Vector3.Distance(from, to) * aside;
        for (int n = 0; n < times; n++, off *= 0.55f)
            for (int i = path.Count - 1; i > 0; i--)
                path.Insert(i, (path[i - 1] + path[i]) * 0.5f + UnityEngine.Random.insideUnitSphere * off);
    }

    private void Ribbon(float wide, float wideEnd, float bright, float brightEnd)
    {
        int first = points.Count, n = path.Count;
        for (int i = 0; i < n; i++)
        {
            Vector3 way = (path[Mathf.Min(i + 1, n - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
            float t = i / (float)(n - 1);
            for (int side = -1; side <= 1; side += 2)
            {
                points.Add(path[i]);
                ways.Add(way);
                corners.Add(new Vector4(side, t, Mathf.Lerp(wide, wideEnd, t), Mathf.Lerp(bright, brightEnd, t)));
            }
            if (i == 0)
                continue;
            int v = first + i * 2;
            triangles.Add(v - 2);
            triangles.Add(v);
            triangles.Add(v - 1);
            triangles.Add(v - 1);
            triangles.Add(v);
            triangles.Add(v + 1);
        }
    }

    private void Finish(Vector3 ground, float seconds, float bright, bool sparks)
    {
        var mesh = new Mesh { name = sparks ? "Weather Sparks" : "Weather Lightning", hideFlags = HideFlags.HideAndDontSave };
        mesh.SetVertices(points);
        mesh.SetUVs(0, corners);
        mesh.SetUVs(1, ways);
        mesh.SetTriangles(triangles, 0);
        var bounds = new Bounds(ground, Vector3.one);
        foreach (Vector3 p in points)
            bounds.Encapsulate(ground + p);
        bounds.Expand(8f);
        bolts.Add(new Bolt { Mesh = mesh, Ground = ground, Bounds = bounds, Since = now, Seconds = seconds, Bright = bright, Sparks = sparks });
    }
}

/// <summary>A tornado: the wall of its funnel in three layers, and what whirls round its foot. Drawn by the <see cref="WeatherView"/>.</summary>
internal sealed class WeatherFunnel
{
    private static readonly int PhaseId = Shader.PropertyToID("_Phase"), VelocityId = Shader.PropertyToID("_Velocity"), SizeId = Shader.PropertyToID("_Size"),
        FadeId = Shader.PropertyToID("_Fade"), ColorAId = Shader.PropertyToID("_ColorA"), ColorBId = Shader.PropertyToID("_ColorB");
    private const float High = 200f;

    private readonly WeatherView view;
    private readonly MaterialPropertyBlock wall = new MaterialPropertyBlock(), things = new MaterialPropertyBlock(), dust = new MaterialPropertyBlock();
    private Mesh mesh;
    private Vector3 foot;
    private Vector4 size;
    private float strength;

    internal WeatherFunnel(WeatherView view)
    {
        this.view = view;
        view.Extras.Add(Draw);
    }

    /// <summary>Where it stands now; strength 0 = not there.</summary>
    internal void Tick(Vector3 at, float strong, Vector3 lean, Color light, Color ground)
    {
        foot = at;
        strength = strong;
        if (strong <= 0.01f)
            return;
        size = new Vector4(Mathf.Lerp(3f, 8f, strong), Mathf.Lerp(30f, 62f, strong), High, Mathf.Clamp01(strong * 1.6f));
        var phase = new Vector4(0f, 0f, 0f, view.Time);
        foreach (MaterialPropertyBlock block in new[] { wall, things, dust })
            block.SetVector(PhaseId, phase);

        wall.SetVector(VelocityId, new Vector4(lean.x, 0f, lean.z, 0.42f));
        wall.SetVector(SizeId, Vector4.one);
        wall.SetVector(FadeId, new Vector4(1f, 3f, 1f, 1f));
        wall.SetVector(ColorAId, WeatherView.Lit(new Color(0.5f, 0.49f, 0.48f), light, 0.93f));
        wall.SetVector(ColorBId, WeatherView.Lit(new Color(0.24f, 0.235f, 0.235f), light, 1f));

        things.SetVector(VelocityId, new Vector4(lean.x, 0f, lean.z, 4.2f));
        things.SetVector(SizeId, new Vector4(0.3f, 0f, 1.2f, 0.3f));
        things.SetVector(FadeId, new Vector4(1f, 3f, 1f, 1f));
        things.SetVector(ColorAId, WeatherView.Lit(new Color(0.34f, 0.27f, 0.17f), light, 1f));
        things.SetVector(ColorBId, WeatherView.Lit(new Color(0.2f, 0.23f, 0.12f), light, 1f));

        dust.SetVector(VelocityId, new Vector4(lean.x, 0f, lean.z, 1.7f));
        dust.SetVector(SizeId, new Vector4(11f, 0.7f, 0.3f, 0.13f));
        dust.SetVector(FadeId, new Vector4(3f, 10f, 1f, 2f));
        dust.SetVector(ColorAId, WeatherView.Lit(ground, light, 0.6f));
        dust.SetVector(ColorBId, WeatherView.Lit(ground * 0.55f, light, 1f));
    }

    private void Draw(Camera camera, Material material)
    {
        if (strength <= 0.01f || WeatherNoise.Picture == null)
            return;
        if (mesh == null)
            mesh = Wall(40, 36);
        var bounds = new Bounds(foot + Vector3.up * High * 0.5f, new Vector3(260f, High * 1.2f, 260f));
        view.Submit(camera, dust, WeatherView.Skirt, foot, size, 150f * size.w, bounds);
        view.Submit(camera, wall, WeatherView.Funnel, foot, size, mesh, bounds);
        view.Submit(camera, things, WeatherView.Whirl, foot, size, 700f * size.w, bounds);
    }

    internal void Delete()
    {
        view.Extras.Remove(Draw);
        WeatherView.Destroy(mesh);
        mesh = null;
    }

    // Around (0-1), up (0-1), which layer (0 = outside): the shader bends it.
    private static Mesh Wall(int around, int up)
    {
        var points = new List<Vector3>();
        var triangles = new List<int>();
        for (int layer = 2; layer >= 0; layer--)
        {
            int first = points.Count;
            for (int y = 0; y <= up; y++)
                for (int x = 0; x <= around; x++)
                    points.Add(new Vector3(x / (float)around, y / (float)up, layer));
            for (int y = 0; y < up; y++)
                for (int x = 0; x < around; x++)
                {
                    int i = first + y * (around + 1) + x, j = i + around + 1;
                    triangles.AddRange(new[] { i, j, i + 1, i + 1, j, j + 1 });
                }
        }
        var mesh = new Mesh { name = "Weather Funnel", hideFlags = HideFlags.HideAndDontSave };
        mesh.SetVertices(points);
        mesh.SetTriangles(triangles, 0);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
        return mesh;
    }
}
