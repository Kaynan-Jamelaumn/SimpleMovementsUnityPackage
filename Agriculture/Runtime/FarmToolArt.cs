using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The models of the farming items made at runtime (when an Agriculture Database binds no asset to them): a hoe, a
/// shovel, shears and the other tools; the instruments; a watering can, a bucket, a flask; a seed pouch; a sack, a
/// bottle or a jar of a material; the produce. Each is built of simple parts at its real size, with one box collider on
/// its root (dropped in the world it can be picked up; in the hand the collider goes) and a root scale of 1, so it looks
/// right both in the hand and on the ground.
/// <para>Held with the item's default hand rotation, the model's +Y points forward from the hand and +Z down: long tools
/// run along +Y from the grip at the origin with their blade turned to +Z, and cans, buckets and sacks hang along +Z.</para>
/// </summary>
public static class FarmToolArt
{
    private static readonly Dictionary<string, GameObject> templates = new Dictionary<string, GameObject>();
    private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
    private static GameObject root;

    private static readonly Color Wood = new Color(0.55f, 0.38f, 0.22f);
    private static readonly Color DarkWood = new Color(0.36f, 0.24f, 0.14f);
    private static readonly Color PaleWood = new Color(0.78f, 0.66f, 0.46f);
    private static readonly Color Steel = new Color(0.66f, 0.68f, 0.72f);
    private static readonly Color Iron = new Color(0.32f, 0.33f, 0.35f);
    private static readonly Color Brass = new Color(0.8f, 0.63f, 0.3f);
    private static readonly Color Red = new Color(0.72f, 0.2f, 0.16f);
    private static readonly Color Glass = new Color(0.72f, 0.86f, 0.9f);
    private static readonly Color Twine = new Color(0.78f, 0.68f, 0.46f);
    private static readonly Color Burlap = new Color(0.68f, 0.57f, 0.4f);
    private static readonly Color Paper = new Color(0.92f, 0.88f, 0.76f);
    private static readonly Color CanGreen = new Color(0.36f, 0.52f, 0.42f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        templates.Clear();
        materials.Clear();
        root = null;
    }

    // ------------------------------------------------------------------ the items
    public static GameObject Tool(FarmToolKind kind) => Make("tool:" + kind, m => BuildTool(m, kind));

    public static GameObject Instrument(InstrumentKind kind) => Make("instr:" + kind, m => BuildInstrument(m, kind));

    public static GameObject Container(ContainerPreset p)
    {
        string id = p != null ? p.id : "";
        return Make("water:" + id, m => BuildContainer(m, p));
    }

    public static GameObject SeedPouch(PlantSpeciesData d)
    {
        Color band = d != null ? (d.Produce.part == ProducePart.Flower ? d.Look.flower : d.Produce.colorRipe) : new Color(0.5f, 0.6f, 0.3f);
        return Make("seed:" + (d != null ? d.id : ""), m =>
        {
            Sphere(m, new Vector3(0f, 0f, 0.075f), new Vector3(0.085f, 0.07f, 0.1f), Burlap);
            Rod(m, new Vector3(0f, 0f, 0.03f), new Vector3(0f, 0f, 0.0f), 0.03f, Burlap * 0.9f);
            Rod(m, new Vector3(0f, 0f, 0.022f), new Vector3(0f, 0f, 0.012f), 0.034f, Twine);
            // A painted label of what grows from it.
            Box(m, new Vector3(0f, -0.036f, 0.075f), new Vector3(0.05f, 0.004f, 0.04f), Quaternion.identity, band);
        });
    }

    public static GameObject Amendment(SoilAmendmentData a)
    {
        Color c = a != null ? a.color : new Color(0.4f, 0.3f, 0.2f);
        AmendmentKind kind = a != null ? a.kind : AmendmentKind.Fertilizer;
        return Make("amend:" + (a != null ? a.id : ""), m =>
        {
            switch (kind)
            {
                case AmendmentKind.Treatment:
                    // A bottle of it, held by the neck.
                    Rod(m, new Vector3(0f, 0f, 0.07f), new Vector3(0f, 0f, 0.24f), 0.09f, Glass);
                    Rod(m, new Vector3(0f, 0f, 0.1f), new Vector3(0f, 0f, 0.235f), 0.08f, c);
                    Rod(m, new Vector3(0f, 0f, 0.02f), new Vector3(0f, 0f, 0.07f), 0.035f, Glass);
                    Rod(m, new Vector3(0f, 0f, -0.01f), new Vector3(0f, 0f, 0.025f), 0.038f, DarkWood);
                    Box(m, new Vector3(0f, -0.046f, 0.16f), new Vector3(0.06f, 0.004f, 0.06f), Quaternion.identity, Paper);
                    break;
                case AmendmentKind.Beneficial:
                    // A jar of little helpers.
                    Rod(m, new Vector3(0f, 0f, 0.03f), new Vector3(0f, 0f, 0.16f), 0.1f, Glass);
                    Rod(m, new Vector3(0f, 0f, 0.005f), new Vector3(0f, 0f, 0.035f), 0.105f, Brass);
                    for (int i = 0; i < 6; i++)
                    {
                        float a2 = i * 1.05f;
                        Sphere(m, new Vector3(Mathf.Cos(a2) * 0.03f, Mathf.Sin(a2) * 0.03f, 0.07f + (i % 3) * 0.03f), Vector3.one * 0.014f, c);
                    }
                    break;
                default:
                    // A sack, open at the top, the material heaped in it.
                    Box(m, new Vector3(0f, 0f, 0.2f), new Vector3(0.22f, 0.15f, 0.3f), Quaternion.identity, Burlap);
                    Box(m, new Vector3(0f, -0.076f, 0.2f), new Vector3(0.16f, 0.004f, 0.08f), Quaternion.identity, c);
                    Sphere(m, new Vector3(0f, 0f, 0.055f), new Vector3(0.2f, 0.13f, 0.06f), c);
                    Rod(m, new Vector3(-0.08f, 0f, 0.05f), new Vector3(0.08f, 0f, 0.05f), 0.02f, Burlap * 0.85f);
                    break;
            }
        });
    }

    /// <summary>A piece of produce (round, or a root with its leaves).</summary>
    public static GameObject Produce(PlantSpeciesData d)
    {
        ProduceSpec p = d != null ? d.Produce : null;
        float size = p != null ? Mathf.Clamp(p.pieceSize * 1.6f, 0.05f, 0.35f) : 0.08f;
        Color c = p != null ? p.colorRipe : new Color(0.8f, 0.2f, 0.1f);
        Color leaf = d != null ? d.Look.leaf : new Color(0.24f, 0.52f, 0.2f);
        bool root = p != null && p.part == ProducePart.Root;
        return Make("produce:" + (d != null ? d.id : ""), m =>
        {
            if (root)
            {
                // The root tapering away from its leaves.
                Part(m, PlantArt.Cone, new Vector3(0f, -size * 0.3f, 0f), Quaternion.identity, new Vector3(size * 0.5f, size * 1.4f, size * 0.5f), c);
                for (int i = 0; i < 3; i++)
                    Part(m, PlantArt.Blade, new Vector3(0f, -size * 0.3f, 0f), Quaternion.Euler(180f + (i - 1) * 18f, i * 60f, 0f), new Vector3(size * 0.12f, size * 0.9f, size * 0.12f), leaf);
            }
            else
            {
                Sphere(m, Vector3.zero, Vector3.one * size, c);
                Rod(m, new Vector3(0f, size * 0.45f, 0f), new Vector3(0f, size * 0.62f, 0f), Mathf.Max(0.006f, size * 0.08f), leaf * 0.7f);
            }
        });
    }

    // ------------------------------------------------------------------ tools
    private static void BuildTool(Transform m, FarmToolKind kind)
    {
        switch (kind)
        {
            case FarmToolKind.Hoe:
                Rod(m, new Vector3(0f, -0.3f, 0f), new Vector3(0f, 0.95f, 0f), 0.032f, Wood);
                Rod(m, new Vector3(0f, 0.93f, 0f), new Vector3(0f, 0.97f, 0.05f), 0.02f, Iron);
                Box(m, new Vector3(0f, 0.95f, 0.1f), new Vector3(0.17f, 0.012f, 0.1f), Quaternion.Euler(-15f, 0f, 0f), Steel);
                break;
            case FarmToolKind.Shovel:
                Rod(m, new Vector3(0f, -0.3f, 0f), new Vector3(0f, 0.78f, 0f), 0.034f, Wood);
                Rod(m, new Vector3(-0.065f, -0.3f, 0f), new Vector3(0.065f, -0.3f, 0f), 0.03f, DarkWood);
                Rod(m, new Vector3(0f, 0.74f, 0f), new Vector3(0f, 0.83f, 0f), 0.046f, Iron);
                Box(m, new Vector3(0f, 0.95f, 0.012f), new Vector3(0.2f, 0.24f, 0.012f), Quaternion.Euler(8f, 0f, 0f), Steel);
                Sphere(m, new Vector3(0f, 1.065f, 0.03f), new Vector3(0.2f, 0.08f, 0.012f), Steel);
                break;
            case FarmToolKind.Trowel:
                Rod(m, new Vector3(0f, -0.07f, 0f), new Vector3(0f, 0.07f, 0f), 0.03f, Red);
                Rod(m, new Vector3(0f, 0.07f, 0f), new Vector3(0f, 0.095f, 0.01f), 0.014f, Steel);
                Box(m, new Vector3(0f, 0.16f, 0.018f), new Vector3(0.075f, 0.13f, 0.006f), Quaternion.identity, Steel);
                Sphere(m, new Vector3(0f, 0.225f, 0.018f), new Vector3(0.075f, 0.06f, 0.006f), Steel);
                break;
            case FarmToolKind.Dibber:
                Rod(m, new Vector3(-0.05f, -0.06f, 0f), new Vector3(0.05f, -0.06f, 0f), 0.028f, Wood);
                Rod(m, new Vector3(0f, -0.06f, 0f), new Vector3(0f, 0.06f, 0f), 0.034f, Wood);
                Part(m, PlantArt.Cone, new Vector3(0f, 0.06f, 0f), Quaternion.identity, new Vector3(0.034f, 0.19f, 0.034f), Wood);
                break;
            case FarmToolKind.PruningShears:
                Rod(m, new Vector3(0.016f, -0.08f, 0f), new Vector3(0.006f, 0.04f, 0f), 0.018f, Red);
                Rod(m, new Vector3(-0.016f, -0.08f, 0f), new Vector3(-0.006f, 0.04f, 0f), 0.018f, Red);
                Part(m, PlantArt.Disc, new Vector3(0f, 0.045f, -0.006f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.02f, 0.012f, 0.02f), Iron);
                Box(m, new Vector3(0.004f, 0.085f, 0f), new Vector3(0.014f, 0.075f, 0.004f), Quaternion.Euler(0f, 0f, -4f), Steel);
                Box(m, new Vector3(-0.004f, 0.08f, 0.003f), new Vector3(0.018f, 0.06f, 0.004f), Quaternion.Euler(0f, 0f, 6f), Iron);
                break;
            case FarmToolKind.Sickle:
            {
                Rod(m, new Vector3(0f, -0.09f, 0f), new Vector3(0f, 0.08f, 0f), 0.03f, Wood);
                // A hooked blade, from the handle up, over and down.
                Vector3 c = new Vector3(0f, 0.08f, 0.11f);
                Vector3 prev = c + new Vector3(0f, 0f, -0.11f);
                const int steps = 9;
                for (int i = 1; i <= steps; i++)
                {
                    float a = i / (float)steps * 230f * Mathf.Deg2Rad;
                    Vector3 p = c + new Vector3(0f, Mathf.Sin(a) * 0.11f, -Mathf.Cos(a) * 0.11f);
                    float width = Mathf.Lerp(0.026f, 0.008f, i / (float)steps);
                    Blade(m, prev, p, width, 0.004f, Steel);
                    prev = p;
                }
                break;
            }
            case FarmToolKind.PollinationBrush:
                Rod(m, new Vector3(0f, -0.1f, 0f), new Vector3(0f, 0.09f, 0f), 0.012f, PaleWood);
                Rod(m, new Vector3(0f, 0.09f, 0f), new Vector3(0f, 0.11f, 0f), 0.015f, Brass);
                Rod(m, new Vector3(0f, 0.11f, 0f), new Vector3(0f, 0.145f, 0f), 0.019f, Twine);
                Part(m, PlantArt.Cone, new Vector3(0f, 0.145f, 0f), Quaternion.identity, new Vector3(0.019f, 0.035f, 0.019f), Twine);
                break;
            case FarmToolKind.Tweezers:
                Box(m, new Vector3(0.004f, 0.01f, 0f), new Vector3(0.005f, 0.13f, 0.0025f), Quaternion.Euler(0f, 0f, -2.5f), Steel);
                Box(m, new Vector3(-0.004f, 0.01f, 0f), new Vector3(0.005f, 0.13f, 0.0025f), Quaternion.Euler(0f, 0f, 2.5f), Steel);
                break;
            case FarmToolKind.Stakes:
                Rod(m, new Vector3(0f, -0.3f, 0f), new Vector3(0f, 0.6f, 0f), 0.014f, PaleWood);
                Rod(m, new Vector3(0.016f, -0.28f, 0.006f), new Vector3(0.016f, 0.58f, 0.006f), 0.013f, PaleWood);
                Rod(m, new Vector3(-0.012f, -0.27f, 0.012f), new Vector3(-0.012f, 0.6f, 0.012f), 0.013f, PaleWood);
                Rod(m, new Vector3(0f, 0.05f, 0.004f), new Vector3(0f, 0.09f, 0.004f), 0.05f, Twine);
                break;
            default:
                Rod(m, new Vector3(0f, -0.2f, 0f), new Vector3(0f, 0.6f, 0f), 0.03f, Wood);
                break;
        }
    }

    // ------------------------------------------------------------------ instruments
    private static void BuildInstrument(Transform m, InstrumentKind kind)
    {
        switch (kind)
        {
            case InstrumentKind.PhProbe:
                Rod(m, new Vector3(0f, -0.07f, 0f), new Vector3(0f, 0.06f, 0f), 0.03f, new Color(0.25f, 0.4f, 0.32f));
                Rod(m, new Vector3(0f, 0.06f, 0f), new Vector3(0f, 0.19f, 0f), 0.007f, Steel);
                Sphere(m, new Vector3(0f, 0.195f, 0f), Vector3.one * 0.014f, Glass);
                break;
            case InstrumentKind.SoilAnalysisKit:
                Box(m, new Vector3(0f, 0.02f, 0.05f), new Vector3(0.16f, 0.11f, 0.07f), Quaternion.identity, DarkWood);
                Box(m, new Vector3(0f, -0.036f, 0.05f), new Vector3(0.03f, 0.004f, 0.02f), Quaternion.identity, Brass);
                Rod(m, new Vector3(-0.04f, 0.02f, 0.015f), new Vector3(-0.04f, 0.02f, -0.03f), 0.018f, new Color(0.8f, 0.25f, 0.25f));
                Rod(m, new Vector3(0f, 0.02f, 0.015f), new Vector3(0f, 0.02f, -0.03f), 0.018f, new Color(0.3f, 0.45f, 0.85f));
                Rod(m, new Vector3(0.04f, 0.02f, 0.015f), new Vector3(0.04f, 0.02f, -0.03f), 0.018f, new Color(0.9f, 0.8f, 0.3f));
                break;
            case InstrumentKind.MoistureMeter:
                Box(m, new Vector3(0f, 0f, 0f), new Vector3(0.06f, 0.09f, 0.025f), Quaternion.identity, new Color(0.2f, 0.22f, 0.25f));
                Part(m, PlantArt.Disc, new Vector3(0f, 0.01f, -0.0125f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.045f, 0.003f, 0.045f), Paper);
                Rod(m, new Vector3(0.012f, 0.045f, 0f), new Vector3(0.012f, 0.17f, 0f), 0.004f, Steel);
                Rod(m, new Vector3(-0.012f, 0.045f, 0f), new Vector3(-0.012f, 0.17f, 0f), 0.004f, Steel);
                break;
            case InstrumentKind.Thermometer:
                Rod(m, new Vector3(0f, -0.08f, 0f), new Vector3(0f, -0.06f, 0f), 0.016f, Brass);
                Rod(m, new Vector3(0f, -0.06f, 0f), new Vector3(0f, 0.12f, 0f), 0.012f, Glass);
                Rod(m, new Vector3(0f, -0.04f, 0f), new Vector3(0f, 0.11f, 0f), 0.004f, Red);
                Sphere(m, new Vector3(0f, 0.125f, 0f), Vector3.one * 0.02f, Red);
                break;
            case InstrumentKind.LightMeter:
                Rod(m, new Vector3(0f, -0.07f, 0f), new Vector3(0f, 0.05f, 0f), 0.024f, Brass);
                Part(m, PlantArt.Cone, new Vector3(0f, 0.05f, 0f), Quaternion.identity, new Vector3(0.05f, 0.05f, 0.05f), new Color(0.95f, 0.9f, 0.55f));
                Part(m, PlantArt.Cone, new Vector3(0f, 0.05f, 0f), Quaternion.Euler(180f, 0f, 0f), new Vector3(0.05f, 0.02f, 0.05f), new Color(0.95f, 0.9f, 0.55f));
                break;
            case InstrumentKind.Hygrometer:
                Part(m, PlantArt.Disc, new Vector3(0f, 0.04f, 0.012f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.09f, 0.024f, 0.09f), Brass);
                Part(m, PlantArt.Disc, new Vector3(0f, 0.04f, -0.0125f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.075f, 0.002f, 0.075f), Paper);
                Rod(m, new Vector3(0f, -0.06f, 0f), new Vector3(0f, -0.005f, 0f), 0.014f, Brass);
                break;
            case InstrumentKind.CompactionTester:
                Rod(m, new Vector3(-0.07f, -0.08f, 0f), new Vector3(0.07f, -0.08f, 0f), 0.024f, Red);
                Rod(m, new Vector3(0f, -0.08f, 0f), new Vector3(0f, 0.02f, 0f), 0.03f, Iron);
                Rod(m, new Vector3(0f, 0.02f, 0f), new Vector3(0f, 0.4f, 0f), 0.01f, Steel);
                Part(m, PlantArt.Cone, new Vector3(0f, 0.4f, 0f), Quaternion.identity, new Vector3(0.014f, 0.03f, 0.014f), Steel);
                break;
            case InstrumentKind.BotanicalHandbook:
                Box(m, new Vector3(0f, 0.05f, 0.02f), new Vector3(0.15f, 0.2f, 0.035f), Quaternion.identity, new Color(0.24f, 0.4f, 0.26f));
                Box(m, new Vector3(0.006f, 0.05f, 0.02f), new Vector3(0.145f, 0.19f, 0.04f), Quaternion.identity, Paper);
                Box(m, new Vector3(0f, 0.05f, 0.0005f), new Vector3(0.04f, 0.05f, 0.002f), Quaternion.identity, Brass);
                break;
            case InstrumentKind.AdvancedAnalyzer:
                Box(m, new Vector3(0f, 0.04f, 0.06f), new Vector3(0.18f, 0.12f, 0.08f), Quaternion.identity, Brass);
                Sphere(m, new Vector3(0f, 0.04f, 0.0f), new Vector3(0.09f, 0.09f, 0.07f), Glass);
                Part(m, PlantArt.Disc, new Vector3(-0.06f, -0.021f, 0.06f), Quaternion.identity, new Vector3(0.03f, 0.004f, 0.03f), Paper);
                Part(m, PlantArt.Disc, new Vector3(0.06f, -0.021f, 0.06f), Quaternion.identity, new Vector3(0.03f, 0.004f, 0.03f), Paper);
                Rod(m, new Vector3(0f, -0.05f, 0.03f), new Vector3(0f, -0.02f, 0.03f), 0.02f, Iron);
                break;
            case InstrumentKind.DepthGauge:
                Box(m, new Vector3(0f, 0.1f, 0f), new Vector3(0.02f, 0.32f, 0.008f), Quaternion.identity, PaleWood);
                for (int i = 0; i < 6; i++)
                    Box(m, new Vector3(0.006f, -0.02f + i * 0.05f, -0.0045f), new Vector3(0.01f, 0.003f, 0.002f), Quaternion.identity, DarkWood);
                break;
            case InstrumentKind.Magnifier:
                Rod(m, new Vector3(0f, -0.08f, 0f), new Vector3(0f, 0.04f, 0f), 0.018f, DarkWood);
                Part(m, PlantArt.Disc, new Vector3(0f, 0.085f, -0.004f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.085f, 0.008f, 0.085f), Brass);
                Part(m, PlantArt.Disc, new Vector3(0f, 0.085f, -0.005f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.072f, 0.01f, 0.072f), Glass);
                break;
            default:
                Box(m, new Vector3(0f, 0f, 0f), new Vector3(0.08f, 0.12f, 0.03f), Quaternion.identity, Brass);
                break;
        }
    }

    // ------------------------------------------------------------------ containers
    private static void BuildContainer(Transform m, ContainerPreset p)
    {
        string id = p != null ? p.id : "";
        float capacity = p != null ? p.capacity : 5f;
        if (id == "flask" || capacity <= 1.5f)
        {
            // A glass flask held by its neck.
            Sphere(m, new Vector3(0f, 0f, 0.115f), new Vector3(0.1f, 0.1f, 0.1f), Glass);
            Sphere(m, new Vector3(0f, 0f, 0.125f), new Vector3(0.085f, 0.085f, 0.07f), new Color(0.45f, 0.65f, 0.9f));
            Rod(m, new Vector3(0f, 0f, 0.07f), new Vector3(0f, 0f, 0.0f), 0.028f, Glass);
            Rod(m, new Vector3(0f, 0f, 0.012f), new Vector3(0f, 0f, -0.018f), 0.03f, DarkWood);
            return;
        }
        if (id == "bucket" || (p != null && p.spread >= 0.6f))
        {
            // A wooden bucket hanging from its bail.
            Rod(m, new Vector3(0f, 0f, 0.1f), new Vector3(0f, 0f, 0.38f), 0.26f, Wood);
            Rod(m, new Vector3(0f, 0f, 0.13f), new Vector3(0f, 0f, 0.15f), 0.265f, Iron);
            Rod(m, new Vector3(0f, 0f, 0.33f), new Vector3(0f, 0f, 0.35f), 0.265f, Iron);
            Rod(m, new Vector3(0f, 0f, 0.105f), new Vector3(0f, 0f, 0.115f), 0.235f, new Color(0.42f, 0.6f, 0.85f));
            Arc(m, new Vector3(0f, 0f, 0.11f), 0.132f, 0.01f, Iron);
            return;
        }
        // A watering can: the body under the hand, the handle over it, the spout and its rose forward.
        Rod(m, new Vector3(0f, 0f, 0.06f), new Vector3(0f, 0f, 0.28f), 0.2f, CanGreen);
        Part(m, PlantArt.Disc, new Vector3(0f, 0f, 0.06f), Quaternion.Euler(-90f, 0f, 0f), new Vector3(0.12f, 0.01f, 0.12f), CanGreen * 0.8f);
        Arc(m, new Vector3(0f, 0f, 0.07f), 0.07f, 0.014f, CanGreen * 0.85f, true);
        Vector3 spoutFrom = new Vector3(0f, 0.07f, 0.24f);
        Vector3 spoutTo = new Vector3(0f, 0.32f, 0.04f);
        Rod(m, spoutFrom, spoutTo, 0.022f, CanGreen * 0.9f);
        Vector3 dir = (spoutTo - spoutFrom).normalized;
        Part(m, PlantArt.Cone, spoutTo + dir * 0.05f, Quaternion.FromToRotation(Vector3.up, -dir), new Vector3(0.065f, 0.05f, 0.065f), Brass);
    }

    // ------------------------------------------------------------------ building
    private static GameObject Make(string key, System.Action<Transform> build)
    {
        if (templates.TryGetValue(key, out GameObject t) && t != null) return t;
        if (root == null)
        {
            root = new GameObject("[Agriculture Item Models]") { hideFlags = HideFlags.DontSave };
            root.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(root);
        }
        var go = new GameObject("Agri " + key);
        go.transform.SetParent(root.transform, false);
        build(go.transform);
        FitCollider(go);
        templates[key] = go;
        return go;
    }

    /// <summary>One box around all the parts (in the model's own space).</summary>
    private static void FitCollider(GameObject go)
    {
        bool any = false;
        var b = new Bounds();
        foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            Bounds mb = mf.sharedMesh.bounds;
            Matrix4x4 m = go.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 p = m.MultiplyPoint3x4(corner);
                if (!any)
                {
                    b = new Bounds(p, Vector3.zero);
                    any = true;
                }
                else b.Encapsulate(p);
            }
        }
        var box = go.AddComponent<BoxCollider>();
        if (!any) return;
        box.center = b.center;
        box.size = Vector3.Max(b.size, Vector3.one * 0.02f);
    }

    private static Transform Part(Transform parent, Mesh mesh, Vector3 basePos, Quaternion rot, Vector3 scale, Color c)
    {
        var go = new GameObject(mesh != null ? mesh.name : "Part");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = basePos;
        go.transform.localRotation = rot;
        go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = MaterialFor(c);
        return go.transform;
    }

    /// <summary>A round rod from <paramref name="a"/> to <paramref name="b"/>.</summary>
    private static void Rod(Transform parent, Vector3 a, Vector3 b, float diameter, Color c)
    {
        Vector3 d = b - a;
        float length = d.magnitude;
        if (length < 1e-5f) return;
        Part(parent, PlantArt.Cylinder, a, Quaternion.FromToRotation(Vector3.up, d / length), new Vector3(diameter, length, diameter), c);
    }

    /// <summary>A flat blade from <paramref name="a"/> to <paramref name="b"/>, thin across X.</summary>
    private static void Blade(Transform parent, Vector3 a, Vector3 b, float width, float thickness, Color c)
    {
        Vector3 d = b - a;
        float length = d.magnitude;
        if (length < 1e-5f) return;
        Quaternion rot = Quaternion.LookRotation(Vector3.right, d / length) * Quaternion.Euler(0f, -90f, 0f);
        Vector3 center = (a + b) * 0.5f;
        Box(parent, center, new Vector3(thickness, length * 1.15f, width), rot, c);
    }

    /// <summary>A box centred on <paramref name="center"/>.</summary>
    private static void Box(Transform parent, Vector3 center, Vector3 size, Quaternion rot, Color c) =>
        Part(parent, PlantArt.Box, center - rot * new Vector3(0f, size.y * 0.5f, 0f), rot, size, c);

    /// <summary>A sphere (or a squashed one) centred on <paramref name="center"/>.</summary>
    private static void Sphere(Transform parent, Vector3 center, Vector3 size, Color c) =>
        Part(parent, PlantArt.Sphere, center - new Vector3(0f, size.y * 0.5f, 0f), Quaternion.identity, size, c);

    /// <summary>A half ring over <paramref name="center"/> (towards -Z, up), across X - or along Y when <paramref name="alongY"/>.</summary>
    private static void Arc(Transform parent, Vector3 center, float radius, float diameter, Color c, bool alongY = false)
    {
        const int steps = 8;
        Vector3 prev = center + (alongY ? new Vector3(0f, -radius, 0f) : new Vector3(-radius, 0f, 0f));
        for (int i = 1; i <= steps; i++)
        {
            float a = i / (float)steps * Mathf.PI;
            float across = -Mathf.Cos(a) * radius, up = Mathf.Sin(a) * radius;
            Vector3 p = center + (alongY ? new Vector3(0f, across, -up) : new Vector3(across, 0f, -up));
            Rod(parent, prev, p, diameter, c);
            prev = p;
        }
    }

    private static Material MaterialFor(Color c)
    {
        c.a = 1f;
        string key = ColorUtility.ToHtmlStringRGB(c);
        if (materials.TryGetValue(key, out Material m) && m != null) return m;
        Shader shader = PlantArt.Lit;
        if (shader == null) return null;
        bool metal = Mathf.Abs(c.r - c.g) < 0.06f && Mathf.Abs(c.g - c.b) < 0.08f && c.r > 0.25f || c == Brass;
        m = new Material(shader) { name = "Agri Item " + key, hideFlags = HideFlags.DontSave, color = c };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        float smooth = metal ? 0.55f : 0.2f;
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
        if (metal && m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.6f);
        materials[key] = m;
        return m;
    }
}
