using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What the weather does to the players, as one sees it around the camera: their breath in the cold, rain that bursts on head and
/// shoulders, water dripping from wet clothes, and what their feet throw up - snow, spray from a wet meadow, dust from a dry one. Drawn by
/// the <see cref="WeatherView"/>; every machine works it out for the players near its own camera.
/// </summary>
internal sealed class WeatherBodies
{
    private const float Far = 30f;
    private const int Most = 480, MostBodies = 8;
    private const float Drop = 0f, Breath = 1f, Powder = 2f;

    /// <summary>What the weather is like this frame.</summary>
    internal struct Now
    {
        public WeatherState State;
        public Vector3 Air;
        public Color Light;
        public float SnowCover, Wetness;
        /// <summary>How sandy the ground is (0-1).</summary>
        public float Dust;
        public WeatherCover Cover;
    }

    private struct Bit
    {
        public Vector3 At, Velocity;
        public float Age, Life, Size, Grows, Shows, Long, Kind, Own, Falls, Drag, Floor;
    }

    private sealed class Body
    {
        public CombatEntity Entity;
        public CharacterController Controller;
        public PlayerMovementModel Movement;
        public Transform Turns;         // the part that looks where the player goes
        public Vector3 Last, Velocity;
        public float Wet, NextBreath, Walked, Hits, Drips;
        public bool Left, Seen, Placed;
    }

    private static readonly int ColorAId = Shader.PropertyToID("_ColorA"), ColorBId = Shader.PropertyToID("_ColorB"), PowderId = Shader.PropertyToID("_Extra"), FadeId = Shader.PropertyToID("_Fade");
    private static readonly Color Water = new Color(0.86f, 0.92f, 1f), White = new Color(0.96f, 0.98f, 1f), Sand = new Color(0.8f, 0.66f, 0.46f);

    private readonly WeatherView view;
    private readonly List<Bit> bits = new List<Bit>();
    private readonly List<Body> bodies = new List<Body>();
    private readonly List<Vector3> places = new List<Vector3>(), how = new List<Vector3>();
    private readonly List<Vector4> corners = new List<Vector4>();
    private readonly List<int> triangles = new List<int>();
    private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
    private readonly System.Random random = new System.Random(11);
    private Mesh mesh;
    private Vector3 origin;
    private float clock;

    internal WeatherBodies(WeatherView view)
    {
        this.view = view;
        view.Extras.Add(Draw);
        for (int i = 0; i < Most; i++)
        {
            int v = i * 4;
            triangles.Add(v);
            triangles.Add(v + 2);
            triangles.Add(v + 1);
            triangles.Add(v + 1);
            triangles.Add(v + 2);
            triangles.Add(v + 3);
        }
    }

    /// <summary>How many are in the air.</summary>
    internal int Count => bits.Count;

    /// <summary>How wet a player looks (0-1; 0 when they are too far away to be seen).</summary>
    internal float WetnessOf(CombatEntity player)
    {
        foreach (Body b in bodies)
            if (b.Entity == player)
                return b.Wet;
        return 0f;
    }

    internal void Tick(in Now now, Vector3 eye, float dt)
    {
        clock += dt;
        Move(now, dt);
        float busy = GameSettings.WeatherQuality == 0 ? 0.5f : 1f;
        foreach (Body b in bodies)
            b.Seen = false;
        IReadOnlyList<CombatEntity> players = CombatEntity.Players;
        for (int i = 0; i < players.Count; i++)
        {
            CombatEntity p = players[i];
            if (p == null || !p.isActiveAndEnabled || (p.Position - eye).sqrMagnitude > Far * Far)
                continue;
            Body b = Find(p);
            if (b == null)
                continue;
            b.Seen = true;
            Show(b, now, busy, dt);
        }
        for (int i = bodies.Count - 1; i >= 0; i--)
            if (!bodies[i].Seen)
                bodies.RemoveAt(i);
        Build(now, eye);
    }

    private Body Find(CombatEntity p)
    {
        foreach (Body b in bodies)
            if (b.Entity == p)
                return b;
        if (bodies.Count >= MostBodies)
            return null;
        var made = new Body
        {
            Entity = p, Controller = p.GetComponentInChildren<CharacterController>(), Movement = p.GetComponentInChildren<PlayerMovementModel>(), NextBreath = clock + Next() * 2f,
        };
        made.Turns = made.Movement != null && made.Movement.PlayerTransform != null ? made.Movement.PlayerTransform : p.transform;
        bodies.Add(made);
        return made;
    }

    private void Show(Body b, in Now now, float busy, float dt)
    {
        Vector3 at = b.Entity.Position;
        float high = 1.8f, wide = 0.3f, feet = at.y;
        CharacterController c = b.Controller;
        if (c != null)
        {
            float scale = Mathf.Abs(c.transform.lossyScale.y);
            high = Mathf.Max(0.5f, c.height * scale);
            wide = Mathf.Max(0.1f, c.radius * scale);
            feet = c.transform.position.y + (c.center.y - c.height * 0.5f) * scale;
            at = new Vector3(c.transform.position.x, feet, c.transform.position.z);
        }
        if (!b.Placed || (at - b.Last).sqrMagnitude > 25f)
        {
            b.Placed = true;
            b.Last = at;
        }
        if (dt > 1e-4f)
            b.Velocity = Vector3.Lerp(b.Velocity, (at - b.Last) / dt, 1f - Mathf.Exp(-dt * 12f));
        b.Last = at;

        Vector3 head = at + Vector3.up * high;
        float open = now.Cover != null && now.Cover.Ready ? now.Cover.Open(head, 0.4f) : 1f;
        float rain = now.State.Rain * open, air = Mathf.Lerp(Mathf.Lerp(now.State.Temperature, 15f, 0.4f), now.State.Temperature, open);
        bool swims = b.Movement != null && b.Movement.IsSwimming, under = b.Movement != null && b.Movement.HeadUnderwater;

        // Clothes get wet within seconds and take half a minute to dry, less in the heat.
        b.Wet = Mathf.Clamp01(b.Wet + (rain > 0.05f ? rain * dt / 5f : -dt / Mathf.Lerp(36f, 12f, Mathf.InverseLerp(8f, 30f, air))));
        if (swims)
            b.Wet = 1f;
        else if (b.Movement != null && b.Movement.WaterSurface > feet) // wades (not a number out of the water)
            b.Wet = Mathf.Max(b.Wet, Mathf.Clamp01((b.Movement.WaterSurface - feet) / high));

        Vector3 ahead = b.Turns.forward;
        float runs = new Vector2(b.Velocity.x, b.Velocity.z).magnitude;
        if (!under && clock >= b.NextBreath)
        {
            float cold = Mathf.InverseLerp(8f, -4f, air);
            b.NextBreath = clock + (runs > 12f ? 0.9f : runs > 4f ? 1.6f : 2.9f) * (0.85f + 0.3f * Next());
            if (cold > 0.02f)
                for (int i = 0; i < 5; i++)
                    Add(new Bit
                    {
                        At = at + Vector3.up * (high * 0.9f) + ahead * (wide * 0.55f + 0.04f * i) + Around() * 0.02f, Velocity = ahead * (0.35f + 0.16f * i) + Vector3.up * (0.05f + 0.1f * Next()) + b.Velocity * 0.75f + Around() * 0.08f,
                        Life = 1.1f + 0.8f * Next(), Size = 0.045f, Grows = 0.2f + 0.1f * Next(), Shows = 0.2f + 0.3f * cold, Kind = Breath, Long = 1f, Drag = 2.2f, Falls = -0.06f, Floor = feet,
                    });
        }
        if (swims || under)
            return;

        // Rain bursts on whoever stands in it.
        b.Hits += rain * 60f * busy * dt;
        while (b.Hits >= 1f)
        {
            b.Hits -= 1f;
            bool top = Next() < 0.45f;
            float turn = Next() * Mathf.PI * 2f, off = wide * (top ? 0.35f * Next() : 0.75f + 0.3f * Next());
            var side = new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn));
            Add(new Bit
            {
                At = at + side * off + Vector3.up * (high * (top ? 1f : 0.8f + 0.03f * Next())), Velocity = side * (0.35f + 0.9f * Next()) + Vector3.up * (0.7f + 1.1f * Next()) + b.Velocity * 0.6f,
                Life = 0.2f + 0.14f * Next(), Size = 0.0065f + 0.004f * Next(), Shows = 0.85f, Kind = Drop, Long = 1f, Falls = 9.8f, Floor = feet,
            });
        }
        // Wet clothes drip, unless it freezes.
        b.Drips += (b.Wet > 0.15f && air > -1f ? b.Wet * 16f * busy : 0f) * dt;
        while (b.Drips >= 1f)
        {
            b.Drips -= 1f;
            float turn = Next() * Mathf.PI * 2f, off = wide * (0.5f + 0.4f * Next());
            Add(new Bit
            {
                At = at + new Vector3(Mathf.Cos(turn) * off, high * (0.3f + 0.5f * Next()), Mathf.Sin(turn) * off), Velocity = b.Velocity * 0.7f,
                Life = 1f, Size = 0.0055f + 0.0035f * Next(), Shows = 0.8f, Kind = Drop, Long = 2.4f, Falls = 9.8f, Floor = feet,
            });
        }

        // Every step throws something up, out on the land.
        if (runs < 1.5f || now.Cover == null || !now.Cover.TryGet(at.x, at.z, out float ground, out bool water) || water || Mathf.Abs(feet - ground) > 0.4f)
            return;
        b.Walked += runs * dt;
        float stride = Mathf.Lerp(0.9f, 2.4f, Mathf.InverseLerp(3f, 20f, runs));
        if (b.Walked < stride)
            return;
        b.Walked = 0f;
        b.Left = !b.Left;
        Vector3 goes = new Vector3(b.Velocity.x, 0f, b.Velocity.z) / runs, sideways = new Vector3(goes.z, 0f, -goes.x);
        Vector3 foot = new Vector3(at.x, feet + 0.04f, at.z) + sideways * (wide * (b.Left ? -0.4f : 0.4f));
        float hard = Mathf.InverseLerp(2f, 16f, runs);
        if (now.SnowCover > 0.2f)
            for (int i = 0; i < 10; i++)
                Add(new Bit
                {
                    At = foot + Around() * 0.06f, Velocity = goes * (runs * (0.15f + 0.3f * Next())) + Vector3.up * ((0.5f + 1.3f * Next()) * (0.6f + hard)) + Around() * (0.4f + 0.6f * hard),
                    Life = 0.5f + 0.5f * Next(), Size = 0.035f + 0.05f * Next(), Grows = 0.14f + 0.2f * hard, Shows = 0.85f * Mathf.Clamp01(now.SnowCover * 1.4f), Kind = Powder, Long = 1f, Drag = 2f, Falls = 4f, Floor = feet,
                });
        else if (now.Wetness > 0.35f)
            for (int i = 0; i < 9; i++)
                Add(new Bit
                {
                    At = foot + Around() * 0.05f, Velocity = goes * (runs * (0.1f + 0.35f * Next())) + Vector3.up * ((0.8f + 1.5f * Next()) * (0.55f + hard)) + Around() * (0.5f + 0.9f * hard),
                    Life = 0.7f, Size = 0.006f + 0.006f * Next(), Shows = 0.9f * now.Wetness, Kind = Drop, Long = 1.3f, Falls = 9.8f, Floor = feet,
                });
        else if (now.Dust > 0.2f)
            for (int i = 0; i < 4; i++)
                Add(new Bit
                {
                    At = foot + Around() * 0.08f, Velocity = goes * (runs * 0.2f) + Vector3.up * (0.25f + 0.4f * Next()) + Around() * 0.3f,
                    Life = 0.7f + 0.6f * Next(), Size = 0.07f, Grows = 0.22f + 0.2f * hard, Shows = 0.22f * now.Dust * (0.4f + hard), Kind = Powder, Long = 1f, Drag = 2.6f, Falls = 0.2f, Floor = feet,
                });
    }

    private float Next() => (float)random.NextDouble();
    private Vector3 Around() => new Vector3(Next() * 2f - 1f, Next() * 2f - 1f, Next() * 2f - 1f);

    private void Add(Bit bit)
    {
        if (bits.Count >= Most)
            return;
        bit.Own = Next();
        bits.Add(bit);
    }

    private void Move(in Now now, float dt)
    {
        for (int i = bits.Count - 1; i >= 0; i--)
        {
            Bit b = bits[i];
            b.Age += dt;
            b.Velocity.y -= b.Falls * dt;
            if (b.Drag > 0f) // light things end up going with the wind
                b.Velocity = Vector3.Lerp(b.Velocity, new Vector3(now.Air.x * 0.35f, b.Velocity.y, now.Air.z * 0.35f), 1f - Mathf.Exp(-b.Drag * dt));
            b.At += b.Velocity * dt;
            b.Size += b.Grows * dt;
            if (b.Age >= b.Life || b.At.y < b.Floor - 0.02f)
            {
                bits[i] = bits[bits.Count - 1];
                bits.RemoveAt(bits.Count - 1);
            }
            else
                bits[i] = b;
        }
    }

    private void Build(in Now now, Vector3 eye)
    {
        if (bits.Count == 0)
            return;
        origin = new Vector3(Mathf.Floor(eye.x), Mathf.Floor(eye.y), Mathf.Floor(eye.z));
        places.Clear();
        corners.Clear();
        how.Clear();
        foreach (Bit b in bits)
        {
            Vector3 at = b.At - origin;
            float t = b.Age / b.Life, shows = b.Kind < 0.5f ? b.Shows * Mathf.Clamp01((1f - t) * 4f) : b.Shows * Mathf.Clamp01(t * 8f) * (1f - t) * (1f - t);
            for (int c = 0; c < 4; c++)
            {
                places.Add(at);
                corners.Add(new Vector4((c & 1) * 2 - 1, (c >> 1) * 2 - 1, b.Size, b.Own));
                how.Add(new Vector3(shows, b.Kind, b.Long));
            }
        }
        if (mesh == null)
        {
            mesh = new Mesh { name = "Weather Bodies", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
        }
        mesh.Clear();
        mesh.SetVertices(places);
        mesh.SetUVs(0, corners);
        mesh.SetUVs(1, how);
        mesh.SetTriangles(triangles, 0, bits.Count * 6, 0, false);

        // White things in the air stand out against snow and a bright sky only when they are a little brighter than the air itself.
        block.SetVector(ColorAId, Bright(WeatherView.Lit(White, now.Light, 1f), 1.5f));
        block.SetVector(ColorBId, Bright(WeatherView.Lit(Water, now.Light, 1f), 1.35f));
        block.SetVector(PowderId, now.SnowCover > 0.2f ? Bright(WeatherView.Lit(White, now.Light, 1f), 1.75f) : Bright(WeatherView.Lit(Sand, now.Light, 1f), 1.15f));
        block.SetVector(FadeId, new Vector4(0.12f, 0.45f, 1f, 0.08f));
    }

    private static Color Bright(Color c, float times) => new Color(c.r * times, c.g * times, c.b * times, c.a);

    private void Draw(Camera camera, Material material)
    {
        if (bits.Count == 0 || mesh == null || (camera.transform.position - origin).sqrMagnitude > 4f * Far * Far)
            return;
        view.Submit(camera, block, WeatherView.Bit, origin, new Vector4(1f, 1f, 1f, 1f), mesh, new Bounds(origin, Vector3.one * (Far * 2.4f)));
    }

    internal void Delete()
    {
        view.Extras.Remove(Draw);
        WeatherView.Destroy(mesh);
        mesh = null;
        bits.Clear();
        bodies.Clear();
    }
}
