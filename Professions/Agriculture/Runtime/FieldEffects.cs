using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The work shows in a field worked in the world (<see cref="FieldHands"/>): soil thrown up by a hoe or a shovel, stones
/// lifted out, water poured from the can, seeds dropped, a material scattered, clippings falling from shears, pests
/// flicked off, pollen drifting, a picked fruit flying to the hand. Small bits drawn with the plant meshes, on this
/// machine only (what was done is seen by everyone in the field itself).
/// </summary>
[AddComponentMenu("")]
public class FieldEffects : MonoBehaviour
{
    private enum Shape { Clod, Drop, Grain, Leaf }
    private enum Motion { Fall, Float, Flutter, Home }

    private struct Bit
    {
        public Vector3 pos, vel, spin, to;
        public Quaternion rot;
        public float size, age, life, floor;
        public Shape shape;
        public Motion motion;
        public Color color;
        public bool landed;
    }

    private struct Batch
    {
        public Mesh mesh;
        public Material material;
        public List<Matrix4x4> matrices;
    }

    private const int MaxBits = 600;
    private const float Gravity = 9.8f;
    private static readonly Color SoilDark = new Color(0.27f, 0.19f, 0.12f);
    private static readonly Color SoilLight = new Color(0.42f, 0.31f, 0.2f);
    private static readonly Color Stone = new Color(0.55f, 0.53f, 0.5f);
    private static readonly Color Water = new Color(0.45f, 0.65f, 0.95f);
    private static readonly Color Seed = new Color(0.72f, 0.6f, 0.42f);
    private static readonly Color Pollen = new Color(1f, 0.85f, 0.25f);
    private static readonly Color Pest = new Color(0.16f, 0.14f, 0.1f);
    private static readonly Color Mist = new Color(0.85f, 0.92f, 0.9f);
    private static readonly Color Spark = new Color(1f, 0.95f, 0.7f);

    private readonly List<Bit> bits = new List<Bit>(128);
    private readonly Dictionary<int, Batch> batches = new Dictionary<int, Batch>();
    private static readonly Dictionary<int, Material> materials = new Dictionary<int, Material>();
    private float streamDebt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => materials.Clear();

    // ------------------------------------------------------------------ what each piece of work throws up
    /// <summary>Done: shows <paramref name="c"/> at <paramref name="world"/> (the spot or the plant's foot); <paramref name="hand"/> catches what was picked.</summary>
    public void Play(SoilField f, FieldChoice c, FieldAim aim, Vector3 world, Transform hand)
    {
        if (f == null) return;
        PlantState p = aim.plant;
        Vector3 top = world + Vector3.up * PlantHeight(p, 0.25f) * 0.8f;
        float r = Mathf.Max(0.05f, c.radius);
        switch (c.kind)
        {
            case FarmActionKind.Till:
                Burst(world, 16, Shape.Clod, Motion.Fall, SoilDark, SoilLight, 0.025f, 0.055f, 1.4f, 0.9f, r * 0.6f);
                break;
            case FarmActionKind.Dig:
                Burst(world, 20, Shape.Clod, Motion.Fall, SoilDark, SoilLight, 0.03f, 0.06f, 2.2f, 0.8f, 0.05f);
                break;
            case FarmActionKind.ClearStones:
                Burst(world, 7, Shape.Clod, Motion.Fall, Stone, Stone * 0.8f, 0.03f, 0.06f, 2.2f, 1.2f, r * 0.5f);
                Burst(world, 8, Shape.Clod, Motion.Fall, SoilDark, SoilLight, 0.02f, 0.04f, 1.2f, 0.8f, r * 0.5f);
                break;
            case FarmActionKind.Cover:
                Burst(world, 9, Shape.Clod, Motion.Fall, SoilDark, SoilLight, 0.02f, 0.04f, 0.7f, 0.5f, 0.04f);
                break;
            case FarmActionKind.Sow:
                Rain(world + Vector3.up * 0.45f, world.y, 4, Shape.Grain, Seed, Seed * 0.85f, 0.012f, 0.018f, 0.03f);
                break;
            case FarmActionKind.Water:
                Burst(world, 10, Shape.Drop, Motion.Fall, Water, Water * 0.9f, 0.012f, 0.02f, 1.2f, 0.8f, r * 0.4f);
                break;
            case FarmActionKind.Amend:
            {
                Color m = MaterialColor(c.item);
                Rain(world + Vector3.up * 0.6f, world.y, Mathf.Clamp(Mathf.RoundToInt(r * 60f), 10, 40), Shape.Grain, m, m * 0.8f, 0.01f, 0.02f, r);
                break;
            }
            case FarmActionKind.Treat:
                Burst(top, 18, Shape.Grain, Motion.Float, Mist, Mist * 0.9f, 0.012f, 0.02f, 0.25f, 0.4f, Mathf.Max(0.1f, PlantWidth(p) * 0.5f));
                break;
            case FarmActionKind.Prune:
                Burst(top, 9, Shape.Leaf, Motion.Flutter, LeafColor(p), LeafColor(p) * 0.8f, 0.03f, 0.05f, 0.6f, 0.6f, PlantWidth(p) * 0.3f);
                break;
            case FarmActionKind.HarvestPlant:
            case FarmActionKind.Uproot:
                // Grain is cut (straw falls); everything else comes up with its roots (soil is thrown up).
                bool cut = c.kind == FarmActionKind.HarvestPlant && p != null && p.data != null && p.data.Produce.part == ProducePart.Grain;
                if (!cut) Burst(world, 14, Shape.Clod, Motion.Fall, SoilDark, SoilLight, 0.025f, 0.05f, 1.5f, 0.7f, 0.05f);
                Burst(cut ? top : world + Vector3.up * 0.1f, cut ? 10 : 5, Shape.Leaf, Motion.Flutter, LeafColor(p), LeafColor(p) * 0.8f, 0.03f, 0.05f, 0.8f, 0.5f, cut ? PlantWidth(p) * 0.3f : 0.05f);
                break;
            case FarmActionKind.Harvest:
            case FarmActionKind.CollectSeeds:
            {
                Vector3 from = PiecePoint(f, aim, top);
                Color col = p != null && p.data != null ? p.data.Produce.colorRipe : Seed;
                float size = aim.piece != null && p != null && p.data != null ? Mathf.Clamp(p.data.Produce.pieceSize, 0.03f, 0.12f) : 0.05f;
                if (hand != null) Fly(from, hand.position, size, c.kind == FarmActionKind.CollectSeeds ? Seed : col);
                Burst(from, 6, Shape.Grain, Motion.Float, Spark, Spark, 0.008f, 0.014f, 0.5f, 0.5f, 0.03f);
                break;
            }
            case FarmActionKind.RemovePests:
                Burst(top, 7, Shape.Grain, Motion.Fall, Pest, Pest, 0.01f, 0.016f, 0.9f, 0.9f, PlantWidth(p) * 0.3f);
                break;
            case FarmActionKind.CollectPollen:
            case FarmActionKind.Pollinate:
                Burst(PiecePoint(f, aim, top), 16, Shape.Grain, Motion.Float, Pollen, Pollen * 0.9f, 0.006f, 0.011f, 0.25f, 0.35f, 0.06f);
                break;
            case FarmActionKind.Support:
                Burst(world, 8, Shape.Clod, Motion.Fall, SoilDark, SoilLight, 0.02f, 0.035f, 0.9f, 0.5f, 0.04f);
                break;
            case FarmActionKind.Measure:
                Burst(world + Vector3.up * 0.05f, 5, Shape.Grain, Motion.Float, Spark, Spark, 0.006f, 0.01f, 0.3f, 0.2f, 0.04f);
                break;
        }
    }

    /// <summary>While a piece of work is held: water poured from the hand, soil thrown up by digging, a material shaken out.</summary>
    public void While(FieldChoice c, Vector3 world, Vector3 hand, float dt)
    {
        float rate;
        switch (c.kind)
        {
            case FarmActionKind.Water: rate = 45f; break;
            case FarmActionKind.Dig: rate = 9f; break;
            case FarmActionKind.Amend: rate = 22f; break;
            default: return;
        }
        streamDebt += rate * dt;
        int n = Mathf.Min(12, Mathf.FloorToInt(streamDebt));
        streamDebt -= n;
        for (int i = 0; i < n; i++)
        {
            switch (c.kind)
            {
                case FarmActionKind.Water:
                {
                    Vector2 jitter = Random.insideUnitCircle * Mathf.Max(0.03f, c.radius * 0.4f);
                    Vector3 to = world + new Vector3(jitter.x, 0f, jitter.y);
                    Vector3 from = hand + Random.insideUnitSphere * 0.02f;
                    Add(Shape.Drop, Motion.Fall, from, Arc(from, to, 0.38f), Random.Range(0.012f, 0.018f), Water, world.y, 1.2f);
                    break;
                }
                case FarmActionKind.Dig:
                    Burst(world, 1, Shape.Clod, Motion.Fall, SoilDark, SoilLight, 0.025f, 0.05f, 1.8f, 0.7f, 0.04f);
                    break;
                case FarmActionKind.Amend:
                {
                    Color m = MaterialColor(c.item);
                    Vector2 jitter = Random.insideUnitCircle * Mathf.Max(0.05f, c.radius);
                    Vector3 to = world + new Vector3(jitter.x, 0f, jitter.y);
                    Vector3 from = hand + Random.insideUnitSphere * 0.03f;
                    Add(Shape.Grain, Motion.Fall, from, Arc(from, to, 0.45f), Random.Range(0.008f, 0.016f), m, world.y, 1.4f);
                    break;
                }
            }
        }
    }

    // ------------------------------------------------------------------ making bits
    private void Burst(Vector3 at, int count, Shape shape, Motion motion, Color a, Color b, float minSize, float maxSize, float up, float spread, float radius)
    {
        for (int i = 0; i < count; i++)
        {
            Vector2 d = Random.insideUnitCircle;
            Vector3 pos = at + new Vector3(d.x, 0f, d.y) * radius + Vector3.up * 0.02f;
            Vector3 vel = new Vector3(d.x, 0f, d.y) * spread * Random.Range(0.4f, 1f) + Vector3.up * up * Random.Range(0.6f, 1f);
            float life = motion == Motion.Float ? Random.Range(0.9f, 1.5f) : motion == Motion.Flutter ? Random.Range(1.2f, 1.8f) : Random.Range(0.8f, 1.2f);
            Add(shape, motion, pos, vel, Random.Range(minSize, maxSize), Color.Lerp(a, b, Random.value), at.y, life);
        }
    }

    private void Rain(Vector3 from, float floor, int count, Shape shape, Color a, Color b, float minSize, float maxSize, float radius)
    {
        for (int i = 0; i < count; i++)
        {
            Vector2 d = Random.insideUnitCircle * radius;
            Vector3 pos = from + new Vector3(d.x * 0.3f, Random.Range(-0.05f, 0.05f), d.y * 0.3f);
            Vector3 vel = new Vector3(d.x, 0f, d.y) * 1.6f + Vector3.up * Random.Range(0.2f, 0.6f);
            Add(shape, Motion.Fall, pos, vel, Random.Range(minSize, maxSize), Color.Lerp(a, b, Random.value), floor, 1.4f);
        }
    }

    private void Fly(Vector3 from, Vector3 to, float size, Color c)
    {
        Add(Shape.Grain, Motion.Home, from, Vector3.up * 1.2f, size, c, float.MinValue, 0.45f);
        Bit b = bits[bits.Count - 1];
        b.to = to;
        bits[bits.Count - 1] = b;
    }

    private void Add(Shape shape, Motion motion, Vector3 pos, Vector3 vel, float size, Color color, float floor, float life)
    {
        if (bits.Count >= MaxBits) bits.RemoveAt(0);
        bits.Add(new Bit
        {
            pos = pos,
            vel = vel,
            rot = Random.rotation,
            spin = Random.insideUnitSphere * (shape == Shape.Leaf ? 240f : 400f),
            size = size,
            life = life,
            floor = floor,
            shape = shape,
            motion = motion,
            color = color,
        });
    }

    /// <summary>The start speed that carries a bit from <paramref name="from"/> to <paramref name="to"/> in <paramref name="t"/> seconds.</summary>
    private static Vector3 Arc(Vector3 from, Vector3 to, float t) => (to - from) / t + Vector3.up * (0.5f * Gravity * t);

    // ------------------------------------------------------------------ moving and drawing
    private void LateUpdate()
    {
        if (bits.Count == 0) return;
        float dt = Mathf.Min(Time.deltaTime, 0.05f);
        for (int i = bits.Count - 1; i >= 0; i--)
        {
            Bit b = bits[i];
            b.age += dt;
            if (b.age >= b.life)
            {
                bits.RemoveAt(i);
                continue;
            }
            if (!b.landed)
            {
                switch (b.motion)
                {
                    case Motion.Fall:
                        b.vel.y -= Gravity * dt;
                        break;
                    case Motion.Float:
                        b.vel *= 1f - Mathf.Min(1f, 2.5f * dt);
                        b.vel.y += 0.15f * dt;
                        break;
                    case Motion.Flutter:
                        b.vel *= 1f - Mathf.Min(1f, 3f * dt);
                        b.vel.y -= 1.5f * dt;
                        b.vel.x += Mathf.Sin((b.age + i) * 6f) * 0.8f * dt;
                        break;
                    case Motion.Home:
                    {
                        float k = Mathf.Clamp01(b.age / b.life);
                        b.pos = Vector3.Lerp(b.pos, b.to, Mathf.Min(1f, dt * (4f + 18f * k)));
                        b.size *= 1f - Mathf.Min(0.9f, dt * 2.2f);
                        break;
                    }
                }
                if (b.motion != Motion.Home) b.pos += b.vel * dt;
                b.rot = Quaternion.Euler(b.spin * dt) * b.rot;
                if (b.pos.y <= b.floor && b.motion != Motion.Float)
                {
                    b.pos.y = b.floor;
                    if (b.shape == Shape.Drop)
                    {
                        bits.RemoveAt(i);
                        continue;
                    }
                    b.landed = true;
                    b.age = Mathf.Max(b.age, b.life - 0.45f);
                }
            }
            bits[i] = b;
        }
        Draw();
    }

    private void Draw()
    {
        foreach (Batch batch in batches.Values) batch.matrices.Clear();
        for (int i = 0; i < bits.Count; i++)
        {
            Bit b = bits[i];
            float fade = Mathf.Clamp01((b.life - b.age) / 0.3f);
            float s = b.size * Mathf.Lerp(0.2f, 1f, fade);
            Vector3 scale;
            switch (b.shape)
            {
                case Shape.Drop: scale = new Vector3(s * 0.7f, s, s * 0.7f); break;
                case Shape.Leaf: scale = new Vector3(s, s * 0.12f, s * 0.55f); break;
                default: scale = new Vector3(s, s, s); break;
            }
            int key = ((int)b.shape << 24) | ColorKey(b.color);
            if (!batches.TryGetValue(key, out Batch batch))
            {
                Material m = MaterialFor(b.color);
                if (m == null) continue;
                batch = new Batch { mesh = MeshFor(b.shape), material = m, matrices = new List<Matrix4x4>(32) };
                batches[key] = batch;
            }
            batch.matrices.Add(Matrix4x4.TRS(b.pos - b.rot * new Vector3(0f, scale.y * 0.5f, 0f), b.rot, scale));
        }
        foreach (Batch batch in batches.Values)
            if (batch.matrices.Count > 0 && batch.mesh != null)
                Graphics.DrawMeshInstanced(batch.mesh, 0, batch.material, batch.matrices, null, ShadowCastingMode.Off, false);
    }

    private static Mesh MeshFor(Shape s)
    {
        switch (s)
        {
            case Shape.Clod: return PlantArt.Box;
            case Shape.Leaf: return PlantArt.Disc;
            default: return PlantArt.Sphere;
        }
    }

    private static int ColorKey(Color c) =>
        (Mathf.Clamp(Mathf.RoundToInt(c.r * 31f), 0, 31) << 10) | (Mathf.Clamp(Mathf.RoundToInt(c.g * 31f), 0, 31) << 5) | Mathf.Clamp(Mathf.RoundToInt(c.b * 31f), 0, 31);

    /// <summary>A lit, instanced material of (about) <paramref name="c"/>, shared.</summary>
    private static Material MaterialFor(Color c)
    {
        int key = ColorKey(c);
        if (materials.TryGetValue(key, out Material m) && m != null) return m;
        Shader shader = PlantArt.Lit;
        if (shader == null) return null;
        var q = new Color((key >> 10 & 31) / 31f, (key >> 5 & 31) / 31f, (key & 31) / 31f);
        m = new Material(shader) { name = "Field Bits " + key, hideFlags = HideFlags.DontSave, color = q, enableInstancing = true };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", q);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.2f);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.2f);
        materials[key] = m;
        return m;
    }

    // ------------------------------------------------------------------ where
    private static float PlantHeight(PlantState p, float fallback)
    {
        if (p == null || p.data == null || p.IsSeed) return fallback;
        SoilFieldView.Measure(p, p.data, out float h, out _, out float droop);
        return Mathf.Max(0.05f, h * droop);
    }

    private static float PlantWidth(PlantState p)
    {
        if (p == null || p.data == null || p.IsSeed) return 0.1f;
        SoilFieldView.Measure(p, p.data, out _, out float w, out _);
        return Mathf.Max(0.05f, w);
    }

    private static Color LeafColor(PlantState p) => p != null && p.data != null ? p.data.Look.leaf : new Color(0.24f, 0.52f, 0.2f);

    private static Vector3 PiecePoint(SoilField f, FieldAim aim, Vector3 fallback)
    {
        PlantState p = aim.plant;
        if (p == null || p.data == null || aim.piece == null || p.IsSeed) return fallback;
        SoilFieldView.Measure(p, p.data, out float h, out float w, out float droop);
        Vector3 foot = new Vector3(p.position.x, f.GroundHeight(p.position) + f.groundOffset, p.position.y);
        return SoilFieldView.PiecePlace(p, p.data, aim.piece, foot, h, w, droop, out _, out _, out Vector3 center)
            ? f.transform.TransformPoint(center)
            : fallback;
    }

    private static Color MaterialColor(string id)
    {
        SoilAmendmentData a = string.IsNullOrEmpty(id) ? null : AgricultureDatabase.Instance.Amendment(id);
        return a != null ? a.color : new Color(0.55f, 0.5f, 0.42f);
    }
}
