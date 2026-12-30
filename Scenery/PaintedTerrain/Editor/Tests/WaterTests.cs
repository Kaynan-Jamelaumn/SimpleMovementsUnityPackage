#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// The water that fills holes: the level it gets (a little under the lowest place of the rim, wherever in the hole one clicks),
/// that it stays in the hole, what is kept in the scene, the surface that is drawn, the waves, and that a <see cref="WaterBasin"/>
/// in a terrain says exactly where characters swim.
/// </summary>
public class WaterTests
{
    // ------------------------------------------------------------------------------------------------ grounds
    private static float Smooth(double a, double b, double x)
    {
        double t = Math.Min(1.0, Math.Max(0.0, (x - a) / (b - a)));
        return (float)(t * t * (3.0 - 2.0 * t));
    }

    private static double Far(float x, float z) => Math.Sqrt(x * x + z * z);

    /// <summary>1 in the middle of a round hole, 0 outside it.</summary>
    private static float Hole(float x, float z, double flatTo, double endsAt) => 1f - Smooth(flatTo, endsAt, Far(x, z));

    private static double Hash(double x, double y)
    {
        double h = Math.Sin(x * 127.1 + y * 311.7) * 43758.5453;
        return h - Math.Floor(h);
    }

    private static double Bumps(double x, double y)
    {
        double ix = Math.Floor(x), iy = Math.Floor(y), u = x - ix, v = y - iy;
        u = u * u * (3 - 2 * u);
        v = v * v * (3 - 2 * v);
        return (Hash(ix, iy) * (1 - u) + Hash(ix + 1, iy) * u) * (1 - v) + (Hash(ix, iy + 1) * (1 - u) + Hash(ix + 1, iy + 1) * u) * v - 0.5;
    }

    /// <summary>A ground that ends at some distance from its middle.</summary>
    private static HoleFill.Ground Land(Func<float, float, double> height, float half = 300f) =>
        (x, z) => Mathf.Abs(x) > half || Mathf.Abs(z) > half ? float.NaN : (float)height(x, z);

    private static readonly HoleFill.Ground Soft = Land((x, z) => 20 - 5 * Hole(x, z, 0, 20));
    private static readonly HoleFill.Ground Bumpy = Land((x, z) => 20 + 2.4 * Bumps(x / 26, z / 26) + 0.7 * Bumps(x / 9, z / 9) - 5 * Hole(x, z, 6, 18));

    private static IEnumerable<TestCaseData> Holes()
    {
        TestCaseData Case(string name, HoleFill.Ground g, float x, float z, float low, float high) => new TestCaseData(g, x, z, low, high).SetName("FindsTheRim_" + name);
        yield return Case("SoftHole", Soft, 3, 2, 19.7f, 20f);
        yield return Case("ClickOnTheSlope", Soft, 14, 3, 19.7f, 20f);
        yield return Case("FlatBottom", Land((x, z) => 20 - 4 * Hole(x, z, 15, 17)), 3, 2, 19.7f, 20f);
        yield return Case("BumpyGround", Bumpy, 1, 1, 18.6f, 20f);
        yield return Case("OnASlope", Land((x, z) => 50 + 0.15 * x - 6 * Hole(x, z, 0, 16)), 0, 0, 47f, 49.5f);
        yield return Case("Puddle", Land((x, z) => 5 - 0.5 * Hole(x, z, 0, 2.2)), 0, 0, 4.9f, 5f);
        yield return Case("ValleyFloor", Land((x, z) => 20 + 60 * Smooth(120, 280, Far(x, z)) - 5 * Hole(x, z, 5, 25)), 0, 0, 19.7f, 20.3f);
        yield return Case("RaisedRim", Land((x, z) => 20 + 3 * Math.Exp(-Math.Pow((Far(x, z) - 20) / 2.5, 2)) - 3 * Hole(x, z, 4, 18)), 1, 1, 22.7f, 23f);
        yield return Case("NarrowGapInTheRim", Land((x, z) => Math.Abs(z) < 0.6 && x > 5 && x < 250 ? 17.5 : 20 - 5 * Hole(x, z, 4, 16)), 1, 1, 17.2f, 17.7f);
    }

    // ------------------------------------------------------------------------------------------------ the level
    [TestCaseSource(nameof(Holes))]
    public void FindsTheRim(HoleFill.Ground ground, float x, float z, float low, float high)
    {
        Assert.That(HoleFill.FindLevels(ground, x, z, out HoleFill.Levels hole), "there is a hole");
        Assert.That(hole.Rim, Is.InRange(low, high), "the lowest place of the rim");
        Assert.That(hole.Suggested, Is.InRange(hole.Bottom, hole.Rim), "the water stays in the hole");
        Assert.That(hole.Highest, Is.GreaterThanOrEqualTo(hole.Rim));
        Assert.That(ground(hole.BottomX, hole.BottomZ), Is.EqualTo(hole.Bottom).Within(0.01f), "the deepest place");

        WaterShape water = HoleFill.Fill(ground, hole.BottomX, hole.BottomZ, hole.Suggested, 1f, out bool reachesEnd);
        Assert.That(water, Is.Not.Null);
        Assert.That(reachesEnd, Is.False, "the water does not run away");
        Assert.That(water.MaxDepth, Is.EqualTo(hole.Suggested - hole.Bottom).Within(0.1f));
    }

    [Test]
    public void FindsNoHoleWhereWaterRunsAway()
    {
        Assert.That(HoleFill.FindLevels(Land((x, z) => 20), 0, 0, out _), Is.False, "flat ground");
        Assert.That(HoleFill.FindLevels(Land((x, z) => 20 + 5 * Hole(x, z, 0, 20)), 0, 0, out _), Is.False, "the top of a hill");
        Assert.That(HoleFill.FindLevels(Land((x, z) => 20, 50f), 80, 0, out _), Is.False, "beside the ground");
        Assert.That(HoleFill.FindLevels(Soft, 60, 10, out _), Is.False, "flat ground with a hole further away");
    }

    [Test]
    public void EveryClickInAHoleFindsTheSameWater()
    {
        float lowest = float.MaxValue, highest = float.MinValue;
        for (int i = 0; i < 16; i++)
        {
            float angle = i * 2.4f, far = 13f * Mathf.Sqrt(i / 16f);
            Assert.That(HoleFill.FindLevels(Bumpy, far * Mathf.Cos(angle), far * Mathf.Sin(angle), out HoleFill.Levels hole), "click " + i);
            lowest = Mathf.Min(lowest, hole.Suggested);
            highest = Mathf.Max(highest, hole.Suggested);
        }
        Assert.That(highest - lowest, Is.LessThan(0.35f));
    }

    // ------------------------------------------------------------------------------------------------ the shape
    [Test]
    public void WaterIsWhereTheGroundIsLower()
    {
        const float level = 18f;
        WaterShape water = HoleFill.Fill(Soft, 0, 0, level, 1f, out _);
        for (float x = -25f; x <= 25f; x += 1.7f)
            for (float z = -25f; z <= 25f; z += 1.7f)
                Assert.That(water.DepthAt(x, z), Is.EqualTo(Mathf.Max(0f, level - Soft(x, z))).Within(0.06f), $"depth at {x:0.0}, {z:0.0}");
        Assert.That(water.DepthAt(500f, 0f), Is.Zero, "far away");
    }

    [Test]
    public void DryGroundInTheMiddleStaysDry()
    {
        // An island, and a second hole nearby that the water cannot reach.
        HoleFill.Ground ground = Land((x, z) => 20 - 5 * Hole(x, z, 8, 20) + 6 * Hole(x, z, 1, 5) - 4 * Hole(x - 60, z, 2, 10));
        WaterShape water = HoleFill.Fill(ground, 10, 0, 18f, 1f, out _);
        Assert.That(water.DepthAt(-10f, 0f), Is.Zero, "the island");
        Assert.That(water.DepthAt(0f, 0f), Is.GreaterThan(1f), "around it");
        Assert.That(water.DepthAt(50f, 0f), Is.Zero, "the other hole");
    }

    [Test]
    public void TellsWhenItReachesTheEndOfTheGround()
    {
        HoleFill.Fill(Soft, 0, 0, 21f, 1f, out bool reachesEnd);
        Assert.That(reachesEnd);
        Assert.That(HoleFill.Fill(Soft, 0, 0, 14f, 1f, out _), Is.Null, "no ground is lower than this");
    }

    [Test]
    public void IsTheSameAfterBeingStored()
    {
        WaterShape made = HoleFill.Fill(Bumpy, 0, 0, 18f, 1f, out _), read = WaterShape.Decode(made.Encode());
        Assert.That((read.Width, read.Length, read.Cell, read.OriginX, read.OriginZ, read.MaxDepth), Is.EqualTo((made.Width, made.Length, made.Cell, made.OriginX, made.OriginZ, made.MaxDepth)));
        for (int z = 0; z < made.Length; z++)
            for (int x = 0; x < made.Width; x++)
                Assert.That(read.DepthOf(x, z), Is.EqualTo(made.DepthOf(x, z)));
        Assert.That(WaterShape.Decode(null), Is.Null);
        Assert.That(WaterShape.Decode(new byte[0]), Is.Null);
        Assert.That(WaterShape.Decode(new byte[] { 1, 2, 3, 4 }), Is.Null, "damaged");
    }

    [Test]
    public void SurfaceCoversTheWaterAndFacesUp()
    {
        WaterShape water = HoleFill.Fill(Bumpy, 0, 0, 18f, 1f, out _);
        WaterShape.Surface s = water.BuildSurface();
        Assert.That(s.Triangles.Count, Is.GreaterThan(0));
        double area = 0;
        for (int i = 0; i < s.Triangles.Count; i += 3)
        {
            int a = s.Triangles[i], b = s.Triangles[i + 1], c = s.Triangles[i + 2];
            double twice = (double)(s.Z[b] - s.Z[a]) * (s.X[c] - s.X[a]) - (double)(s.X[b] - s.X[a]) * (s.Z[c] - s.Z[a]);
            Assert.That(twice, Is.GreaterThan(0), "faces up");
            area += twice * 0.5;
        }
        Assert.That(area, Is.InRange(water.Area, water.Area * 1.35), "all of the water, and a little of the bank");
        for (int i = 0; i < s.Shore.Count; i++)
            Assert.That(s.Shore[i], Is.InRange(0f, 40f), "distance to the shore");
    }

    // ------------------------------------------------------------------------------------------------ waves
    private static WaterWaves.Settings Waves() => new WaterWaves.Settings
    {
        Height = 0.5f, Length = 8f, Speed = 1f, Sharpness = 1.2f, Direction = 35f, CalmDepth = 1.2f, Swell = 0f, Chaos = 1f, Variations = WaveVariation.Defaults()
    };

    private static float HeightAt(in WaterWaves.Settings waves, float x, float z, float time) => WaterWaves.HeightAt(waves, 1f, 5f, 0.25f, x, z, time);

    [Test]
    public void WavesMoveButStayLowAndEndAtTheShore()
    {
        WaterWaves.Settings waves = Waves();
        float lowest = 0f, highest = 0f;
        for (int i = 0; i < 400; i++)
        {
            float h = WaterWaves.HeightAt(waves, 1f, 5f, 0.25f, i * 0.77f, i * 0.31f, i * 0.13f);
            lowest = Mathf.Min(lowest, h);
            highest = Mathf.Max(highest, h);
        }
        Assert.That(highest, Is.InRange(0.2f, 0.65f));
        Assert.That(lowest, Is.InRange(-0.65f, -0.2f));
        Assert.That(WaterWaves.Highest(waves, 1f), Is.GreaterThan(highest));
        Assert.That(WaterWaves.HeightAt(waves, 1f, 5f, 0.25f, 3f, 4f, 1f), Is.Not.EqualTo(WaterWaves.HeightAt(waves, 1f, 5f, 0.25f, 3f, 4f, 1.5f)).Within(0.001f), "they move");
        Assert.That(WaterWaves.HeightAt(waves, 1f, 0f, 0.25f, 3f, 4f, 1f), Is.Zero.Within(0.0001f), "calm at the shore");
    }

    [Test]
    public void EveryVariationCanBeSwitchedOffAlone()
    {
        WaterWaves.Settings all = Waves();
        for (int i = 0; i < WaveVariation.Count; i++)
        {
            WaterWaves.Settings without = Waves(), alone = Waves();
            for (int k = 0; k < WaveVariation.Count; k++)
            {
                without.Variations[k].enabled = k != i;
                alone.Variations[k].enabled = k == i;
            }
            float changed = 0f, own = 0f;
            for (int k = 0; k < 60; k++)
            {
                changed = Mathf.Max(changed, Mathf.Abs(HeightAt(all, k * 1.7f, k * 0.6f, 3f) - HeightAt(without, k * 1.7f, k * 0.6f, 3f)));
                own = Mathf.Max(own, Mathf.Abs(HeightAt(alone, k * 1.7f, k * 0.6f, 3f)));
            }
            Assert.That(changed, Is.GreaterThan(0.005f), (WaveKind)i + " is missing when it is off");
            Assert.That(own, Is.InRange(0.005f, WaterWaves.Highest(alone, 1f) + 1e-4f), (WaveKind)i + " alone");
        }
        for (int i = 0; i < WaveVariation.Count; i++)
            all.Variations[i].enabled = false;
        Assert.That(HeightAt(all, 3f, 4f, 5f), Is.Zero, "flat without any");
        Assert.That(WaterWaves.Highest(all, 1f), Is.Zero);
    }

    [Test]
    public void ChaosBendsTheRowsOfWaves()
    {
        // One variation without spread and chaos: the same height all along a crest. With chaos: not.
        WaterWaves.Settings waves = Waves();
        for (int i = 0; i < WaveVariation.Count; i++)
            waves.Variations[i].enabled = i == 0;
        waves.Variations[0].spread = 0f;
        waves.Direction = 0f; // to +x: the crests run along z
        waves.Chaos = 0f;
        float straight = 0f, bent = 0f, first = HeightAt(waves, 2f, 0f, 1f);
        for (int i = 1; i < 40; i++)
            straight = Mathf.Max(straight, Mathf.Abs(HeightAt(waves, 2f, i * 1.3f, 1f) - first));
        waves.Chaos = 1f;
        first = HeightAt(waves, 2f, 0f, 1f);
        for (int i = 1; i < 40; i++)
            bent = Mathf.Max(bent, Mathf.Abs(HeightAt(waves, 2f, i * 1.3f, 1f) - first));
        Assert.That(straight, Is.LessThan(0.001f));
        Assert.That(bent, Is.GreaterThan(0.1f));
    }

    [Test]
    public void ThePlayersSettingLeavesOutWaves()
    {
        WaterWaves.Settings waves = Waves(), three = Waves();
        for (int i = 3; i < WaveVariation.Count; i++)
            three.Variations[i].enabled = false;
        waves.Less = 1;
        Assert.That(HeightAt(waves, 3f, 4f, 5f), Is.EqualTo(HeightAt(three, 3f, 4f, 5f)), "Medium: the first three that are on");
        waves.Variations[0].enabled = false;
        three.Variations[0].enabled = false;
        three.Variations[3].enabled = true;
        Assert.That(HeightAt(waves, 3f, 4f, 5f), Is.EqualTo(HeightAt(three, 3f, 4f, 5f)), "one that is off does not count");
        waves.Less = 2;
        Assert.That(HeightAt(waves, 3f, 4f, 5f), Is.Not.Zero, "Simple");
        waves.Less = 3;
        waves.Swell = 0.1f;
        Assert.That(HeightAt(waves, 3f, 4f, 5f), Is.Zero, "Off");
    }

    /// <summary>
    /// The shader adds up what is in the wave table. Done here in the same way (SM_WaveOffset in AnimeWaterWaves.hlsl), the sum is
    /// the waves that things float on.
    /// </summary>
    [Test]
    public void TheWaveTableHoldsTheSameWaves()
    {
        for (int less = 0; less <= 3; less++)
        {
            WaterWaves.Settings waves = Waves();
            waves.Chaos = 0f; // straight waves: the bending is not in the table
            waves.Less = less;
            waves.Variations[1].enabled = false;
            var rows = new Vector4[WaterWaveTable.Rows * 2];
            WaterWaves.Prepare(waves, rows, WaterWaveTable.Rows); // in the second place
            Assert.That(rows[0], Is.EqualTo(Vector4.zero), "the first place is not touched");
            Vector4 first = rows[WaterWaveTable.Rows];
            Assert.That(first.x, less == 3 ? Is.EqualTo(1f) : Is.GreaterThan(1f), "1 = no waves");
            float round = Mathf.Min(first.w, 0.85f / Mathf.Max(first.z * waves.Height, 1e-4f));
            for (int i = 0; i < 40; i++)
            {
                float x = i * 1.37f - 20f, z = i * -0.73f + 11f, time = 3f + i, up = 0f, along = 0f;
                for (int w = 0; w < WaveVariation.Count * 2; w++)
                {
                    Vector4 a = rows[WaterWaveTable.Rows + 3 + w * 2], b = rows[WaterWaveTable.Rows + 4 + w * 2];
                    float height = b.x * waves.Height * Mathf.Clamp01(6.2831853f * b.w / (0.25f * 2f) - 1f), phase = a.x * x + a.y * z - a.z * time + a.w;
                    up += height * Mathf.Sin(phase);
                    along += a.x * b.w * height * round * b.y * Mathf.Cos(phase);
                }
                WaterWaves.Offset(waves, waves.Height, 0.25f, x, z, time, out float dx, out float dy, out _);
                Assert.That(up, Is.EqualTo(dy).Within(0.0005f), "height, less " + less);
                Assert.That(along, Is.EqualTo(dx).Within(0.0005f), "sideways, less " + less);
            }
        }
    }

    [Test]
    public void OnlySomeWatersHaveAPlaceInTheWaveTable()
    {
        var ponds = new List<GameObject>();
        try
        {
            var places = new HashSet<int>();
            for (int i = 0; i < WaterWaveTable.Slots + 2; i++)
            {
                var pond = new GameObject("Pond " + i);
                ponds.Add(pond);
                int place = pond.AddComponent<WaterBasin>().WaveSlot;
                Assert.That(place, Is.InRange(0, WaterWaveTable.Slots));
                Assert.That(place == 0 || places.Add(place), "nobody else's");
            }
            WaterBasin last = ponds[ponds.Count - 1].GetComponent<WaterBasin>(), one = ponds.ConvertAll(p => p.GetComponent<WaterBasin>()).Find(w => w.WaveSlot > 0);
            Assert.That(last.WaveSlot, Is.Zero, "no place left: the shader works its waves out");
            int free = one.WaveSlot;
            one.enabled = false;
            last.enabled = false;
            last.enabled = true;
            Assert.That(last.WaveSlot, Is.EqualTo(free), "it gets the one that was given back");
        }
        finally
        {
            foreach (GameObject pond in ponds)
                UnityEngine.Object.DestroyImmediate(pond);
        }
    }

    /// <summary>The grid covers the screen without a gap, and every speck is a whole square.</summary>
    [Test]
    public void TheMeshesOfTheViewUnderWaterAreWhole()
    {
        Mesh grid = UnderwaterView.Grid(32, 18), specks = UnderwaterView.Squares(20, 16);
        try
        {
            Vector3[] p = grid.vertices;
            int[] t = grid.triangles;
            float area = 0f;
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = p[t[i + 1]] - p[t[i]], b = p[t[i + 2]] - p[t[i]];
                float twice = a.x * b.y - a.y * b.x;
                Assert.That(twice, Is.LessThan(0f), "all the same way round");
                area -= twice * 0.5f;
            }
            Assert.That(area, Is.EqualTo(4f).Within(0.001f), "from -1 to 1 in both directions");

            Vector3[] seeds = specks.vertices;
            var corners = new List<Vector4>();
            specks.GetUVs(0, corners);
            Assert.That(seeds.Length, Is.EqualTo(36 * 4));
            Assert.That(corners.Count, Is.EqualTo(seeds.Length));
            Assert.That(specks.triangles.Length, Is.EqualTo(36 * 6));
            for (int i = 0; i < seeds.Length; i += 4)
            {
                Vector4 sum = corners[i] + corners[i + 1] + corners[i + 2] + corners[i + 3];
                Assert.That(new Vector2(sum.x, sum.y), Is.EqualTo(Vector2.zero), "four different corners");
                Assert.That(seeds[i] == seeds[i + 1] && seeds[i] == seeds[i + 2] && seeds[i] == seeds[i + 3], "round the same place");
                Assert.That(corners[i].z, Is.EqualTo(i / 4 < 20 ? 0f : 1f), "the bubbles come last");
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(grid);
            UnityEngine.Object.DestroyImmediate(specks);
        }
    }

    [Test]
    public void OneClickSwitchesOnTheUnderwaterEffects()
    {
        var look = new Material(Shader.Find("SimpleMovements/Anime Water"));
        try
        {
            WaterBasinEditor.SwitchOnUnderwater(look);
            foreach (string effect in new[] { "_BeamShadows", "_DepthLight", "_UnderwaterWobble", "_Specks", "_Bubbles" })
                Assert.That(look.GetFloat(effect), Is.GreaterThan(0f).And.LessThanOrEqualTo(1f), effect);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(look);
        }
    }

    /// <summary>The two water shaders have the same settings, so a material can go from one to the other; and the table is as large as the shaders think.</summary>
    [Test]
    public void TheShaderFilesFitTogether()
    {
        string folder = System.IO.Path.GetDirectoryName(UnityEditor.AssetDatabase.GetAssetPath(Shader.Find("SimpleMovements/Anime Water")));
        string Read(string file) => System.IO.File.ReadAllText(System.IO.Path.Combine(folder, file)).Replace("\r", "");
        string Settings(string file)
        {
            string text = Read(file);
            int from = text.IndexOf("Properties", StringComparison.Ordinal);
            return text.Substring(from, text.IndexOf("PackageRequirements", StringComparison.Ordinal) - from);
        }
        Assert.That(Settings("AnimeWaterTessellated.shader"), Is.EqualTo(Settings("AnimeWater.shader")));
        string table = Read("AnimeWaterWaveSettings.hlsl");
        Assert.That(table, Does.Contain("#define SM_WAVE_SLOTS " + WaterWaveTable.Slots + "\n"));
        Assert.That(table, Does.Contain("#define SM_WAVE_ROWS " + WaterWaveTable.Rows + "\n"));
    }

    [Test]
    public void ScriptsSetTheVariationsOfOneWater()
    {
        var pond = new GameObject("Pond", typeof(MeshRenderer));
        try
        {
            WaterWaveVariations waves = pond.AddComponent<WaterWaveVariations>();
            for (int i = 0; i < WaveVariation.Count; i++)
                Assert.That(waves.Get((WaveKind)i), Is.EqualTo(WaveVariation.Default((WaveKind)i)), "starts with the standard ones");

            waves.SetEnabled(WaveKind.Chop, false);
            Assert.That(waves.IsEnabled(WaveKind.Chop), Is.False);
            Assert.That(waves.IsEnabled(WaveKind.WindWaves), "the others stay");
            WaveVariation v = waves.Get(WaveKind.WindWaves);
            v.height = 0.5f;
            v.direction = 999f;
            waves.Set(WaveKind.WindWaves, v);
            Assert.That(waves.Get(WaveKind.WindWaves).direction, Is.EqualTo(180f), "brought into its range");
            waves.Strength = 2f;

            var shown = new WaveVariation[WaveVariation.Count];
            waves.ReadShown(shown, out float chaos);
            Assert.That(shown[(int)WaveKind.WindWaves].height, Is.EqualTo(1f).Within(1e-5f), "twice as strong");
            Assert.That(shown[(int)WaveKind.Chop].enabled, Is.False);
            Assert.That(chaos, Is.EqualTo(1f));

            waves.SetAllEnabled(false);
            waves.ReadShown(shown, out _);
            Assert.That(Array.TrueForAll(shown, s => !s.enabled));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(pond);
        }
    }

    // ------------------------------------------------------------------------------------------------ rivers
    // A winding river 160 m long, 8 m wide and narrower in the middle, that runs along z.
    private static readonly HoleFill.Ground River = Land((x, z) =>
    {
        float middle = 14f * Mathf.Sin(z / 22f), width = Mathf.Abs(z) < 12f ? 2.5f : 4f;
        return 20 - 3 * Hole(x - middle, 0, width * 0.4f, width * 1.4f) * (1 - Smooth(74, 80, Mathf.Abs(z)));
    });

    [Test]
    public void RiversFollowTheirBed()
    {
        WaterShape river = HoleFill.Fill(River, 0, 0, 19f, 1f, out _);
        float[] down = WaterCurrent.Follow(river, 60f), up = WaterCurrent.Follow(river, -100f); // roughly downstream, roughly upstream
        float slow = 0f, quick = 0f;
        for (float z = -60f; z <= 60f; z += 5f)
        {
            int row = Mathf.RoundToInt((z - river.OriginZ) / river.Cell), wet = 0;
            float through = 0f, back = 0f;
            for (int x = 0; x < river.Width; x++)
            {
                int i = (row * river.Width + x) * 2;
                if (river.DepthOf(x, row) <= 0f)
                {
                    Assert.That(down[i] == 0f && down[i + 1] == 0f, "no current on land");
                    continue;
                }
                wet++;
                through += down[i + 1];
                back += up[i + 1];
            }
            Assert.That(through / wet, Is.GreaterThan(0.2f), "downstream at " + z);
            Assert.That(back / wet, Is.LessThan(-0.2f), "the other way round at " + z);
            if (Mathf.Abs(z) < 8f)
                quick = Mathf.Max(quick, through / wet);
            else if (Mathf.Abs(z) > 25f && Mathf.Abs(z) < 45f)
                slow = Mathf.Max(slow, through / wet);
        }
        Assert.That(quick, Is.GreaterThan(slow), "quicker where it is narrow");
    }

    [Test]
    public void ACurrentInALakeGoesWhereItIsSent()
    {
        HoleFill.Ground ground = Land((x, z) => 20 - 5 * Hole(x, z, 20, 40) + 6 * Hole(x - 5, z, 3, 8)); // with an island
        WaterShape lake = HoleFill.Fill(ground, -15, 0, 18f, 1f, out _);
        foreach (float direction in new[] { 0f, 90f, -135f })
        {
            float[] flow = WaterCurrent.Follow(lake, direction);
            float along = 0f, across = 0f, all = 0f;
            float dx = Mathf.Cos(direction * Mathf.Deg2Rad), dz = Mathf.Sin(direction * Mathf.Deg2Rad);
            for (int i = 0; i < flow.Length; i += 2)
            {
                along += flow[i] * dx + flow[i + 1] * dz;
                across += flow[i] * dz - flow[i + 1] * dx;
                all += Mathf.Sqrt(flow[i] * flow[i] + flow[i + 1] * flow[i + 1]);
            }
            Assert.That(along, Is.GreaterThan(all * 0.6f), "to " + direction);
            Assert.That(Mathf.Abs(across), Is.LessThan(all * 0.15f), "not sideways, to " + direction);
        }
    }

    // ------------------------------------------------------------------------------------------------ in a terrain
    [Test]
    public void CharactersSwimInTheHoleAndNotBesideIt()
    {
        var corner = new Vector3(7000f, 50f, 7000f); // away from everything else
        TerrainData data = null;
        GameObject land = null, pond = null;
        try
        {
            data = new TerrainData { heightmapResolution = 129 };
            data.size = new Vector3(128f, 40f, 128f);
            var heights = new float[129, 129];
            for (int z = 0; z < 129; z++)
                for (int x = 0; x < 129; x++)
                    heights[z, x] = (20f - 6f * Hole(x - 64f, z - 64f, 4, 22)) / 40f;
            data.SetHeights(0, 0, heights);
            land = Terrain.CreateTerrainGameObject(data);
            land.transform.position = corner;

            var middle = new Vector3(corner.x + 64f, corner.y + 19f, corner.z + 64f);
            pond = new GameObject("Pond");
            pond.transform.position = middle;
            WaterBasin water = pond.AddComponent<WaterBasin>();
            Assert.That(water.Refill(), "filled");
            Assert.That(water.Overflows, Is.False);
            Assert.That(water.Moved, Is.False);
            Assert.That(water.Shape.MaxDepth, Is.EqualTo(5f).Within(0.1f));

            // Standing on the bottom, swimming at the surface, jumping in.
            foreach (float feet in new[] { -5f, -1.3f, 1.5f })
            {
                Assert.That(water.TryGetWater(middle + Vector3.up * feet, out float surface, out float bottom), "water at " + feet);
                Assert.That(surface, Is.EqualTo(middle.y).Within(0.001f));
                Assert.That(bottom, Is.EqualTo(corner.y + 14f).Within(0.1f));
            }
            Assert.That(water.TryGetWater(middle + new Vector3(0f, -9f, 0f), out _, out _), Is.False, "in a cave under it");
            Assert.That(water.TryGetWater(middle + new Vector3(0f, 9f, 0f), out _, out _), Is.False, "high above it");
            Assert.That(water.TryGetWater(middle + new Vector3(30f, 0f, 0f), out _, out _), Is.False, "on dry land");

            // The corner of its box is over land: the shape counts, not the box.
            var box = pond.GetComponent<BoxCollider>();
            Assert.That(box.isTrigger);
            Vector3 boxCorner = middle + box.center + new Vector3(box.size.x * 0.48f, 0f, box.size.z * 0.48f);
            Assert.That(water.TryGetWater(new Vector3(boxCorner.x, middle.y - 0.1f, boxCorner.z), out _, out _), Is.False, "beside the round water, in its box");

            // Moved up: due again, and it runs over the rim.
            pond.transform.position += Vector3.up * 3f;
            Assert.That(water.Moved);
            Assert.That(water.Refill());
            Assert.That(water.Overflows);
        }
        finally
        {
            if (pond != null) UnityEngine.Object.DestroyImmediate(pond);
            if (land != null) UnityEngine.Object.DestroyImmediate(land);
            if (data != null) UnityEngine.Object.DestroyImmediate(data);
        }
    }
}
#endif
