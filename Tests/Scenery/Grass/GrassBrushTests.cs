#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>GrassCanvas, GrassPlanter and GrassBrush (pure C#): what the painting tools do with a field's tufts.</summary>
public class GrassBrushTests
{
    /// <summary>A field in memory: tiles go in and out packed, as in a real one.</summary>
    private sealed class Field
    {
        public readonly Dictionary<(int, int), (GrassCell[] cells, uint[] packed)> Tiles = new Dictionary<(int, int), (GrassCell[] cells, uint[] packed)>();
        public int Written;
        public GrassCanvas Open() => new GrassCanvas((x, z) => Tiles.TryGetValue((x, z), out var t) ? GrassTile.Read(t.cells, t.packed) : null);
        public void Save(GrassCanvas canvas) => canvas.Flush((x, z, tile) =>
        {
            tile.Write(out GrassCell[] cells, out uint[] packed);
            Tiles[(x, z)] = (cells, packed);
            Written++;
        });
        public List<(GrassTuft tuft, int type)> All()
        {
            var all = new List<(GrassTuft, int)>();
            foreach (var t in Tiles.Values) GrassTile.Read(t.cells, t.packed).Visit(-1e4f, -1e4f, 1e4f, 1e4f, (tuft, type) => all.Add((tuft, type)));
            return all;
        }
    }

    private static GrassSeed Seed(int type, float weight = 1f) =>
        new GrassSeed { Type = type, Weight = weight, HeightMin = 0.8f, HeightMax = 1.3f, WidthMin = 0.9f, WidthMax = 1.1f };

    private static bool Slope(float x, float z, out float y, out float normalX, out float normalZ)
    {
        y = 3f + x * 0.25f;
        normalX = -0.2425f;
        normalZ = 0f;
        return true;
    }

    private static GrassPlanter Planter(float density, params GrassSeed[] seeds)
    {
        var planter = new GrassPlanter { Density = density, Seed = 4 };
        planter.Seeds.AddRange(seeds);
        return planter;
    }

    [Test]
    public void Paint_FillsUpToTheDensityAndNoFurther()
    {
        var field = new Field();
        GrassPlanter planter = Planter(8f, Seed(0), Seed(1, 3f));
        var brush = new GrassBrush { X = 63f, Z = -2f, Radius = 5f, Softness = 0f }; // over four tiles
        GrassCanvas canvas = field.Open();
        int first = planter.Circle(canvas, brush, Slope);
        Assert.That(first, Is.EqualTo(Math.PI * 25 * 8).Within(45));
        Assert.That(planter.Circle(canvas, brush, Slope), Is.EqualTo(0), "again on the open tiles");
        field.Save(canvas);
        Assert.That(field.Tiles.Count, Is.EqualTo(4));
        canvas = field.Open();
        Assert.That(planter.Circle(canvas, brush, Slope), Is.EqualTo(0), "again after packing");
        field.Save(canvas);
        Assert.That(field.Written, Is.EqualTo(4), "nothing changed, nothing written");

        List<(GrassTuft tuft, int type)> all = field.All();
        Assert.That(all.Count, Is.EqualTo(first));
        int second = 0;
        foreach ((GrassTuft t, int type) in all)
        {
            Assert.That((t.X - 63) * (t.X - 63) + (t.Z + 2) * (t.Z + 2), Is.LessThan(25.02));
            Assert.That(t.Y, Is.EqualTo(3f + t.X * 0.25f).Within(0.002f));
            Assert.That(t.NormalX, Is.EqualTo(-0.2425f).Within(0.005f));
            Assert.That(t.Height, Is.InRange(0.78f, 1.32f));
            Assert.That(t.Width, Is.InRange(0.88f, 1.12f));
            second += type;
        }
        Assert.That(second / (double)first, Is.EqualTo(0.75).Within(0.06), "kinds follow their weights");
    }

    [Test]
    public void Paint_FillsTheGapsOfThinGrass()
    {
        var field = new Field();
        GrassCanvas canvas = field.Open();
        var brush = new GrassBrush { X = 20f, Z = 20f, Radius = 8f, Softness = 0f };
        int thin = Planter(2f, Seed(0)).Circle(canvas, brush, Slope);
        int more = Planter(8f, Seed(0)).Circle(canvas, brush, Slope);
        double full = Math.PI * 64 * 8;
        Assert.That(thin + more, Is.EqualTo(full).Within(full * 0.06));
        int flowers = Planter(1f, Seed(5)).Circle(canvas, brush, Slope);
        Assert.That(flowers, Is.EqualTo(Math.PI * 64).Within(20), "another kind of plant is not in the way");
        Assert.That(Planter(1f, Seed(0)).Circle(canvas, brush, Slope), Is.LessThan(8), "a lower density adds next to nothing to a full field");
    }

    [Test]
    public void Paint_AnotherKindDoesNotStandOnTheTuftsThatAreThere()
    {
        var field = new Field();
        GrassCanvas canvas = field.Open();
        var brush = new GrassBrush { X = 20f, Z = 20f, Radius = 8f, Softness = 0f };
        GrassPlanter meadow = Planter(8f, Seed(0), Seed(1)), tall = Planter(8f, Seed(2));
        int first = meadow.Circle(canvas, brush, Slope), second = tall.Circle(canvas, brush, Slope);
        Assert.That(second, Is.EqualTo(first).Within(60));
        field.Save(canvas);

        List<(GrassTuft tuft, int type)> all = field.All();
        int close = 0, turned = 0;
        foreach ((GrassTuft a, int kind) in all)
            foreach ((GrassTuft b, int other) in all)
                if (kind != 2 && other == 2 && Math.Abs(a.X - b.X) < 0.01f && Math.Abs(a.Z - b.Z) < 0.01f)
                {
                    close++;
                    if (Math.Abs(a.Yaw - b.Yaw) < 0.01f) turned++;
                }
        Assert.That(close, Is.LessThan(first * 0.02), "in the same place");
        Assert.That(turned, Is.LessThan(3), "and turned the same way");
        Assert.That(meadow.Circle(canvas, brush, Slope) + tall.Circle(canvas, brush, Slope), Is.EqualTo(0), "each of them again");

        // Bare patches belong to the ground: they are in the same places for every kind.
        meadow.Patchiness = tall.Patchiness = 1f;
        int together = 0, apart = 0;
        canvas = new Field().Open();
        meadow.Rectangle(canvas, 0f, 0f, 60f, 60f, null, Slope);
        tall.Rectangle(canvas, 0f, 0f, 60f, 60f, null, Slope);
        for (int z = 0; z < 60; z += 4)
            for (int x = 0; x < 60; x += 4)
            {
                int low = 0, high = 0;
                canvas.Visit(x, z, x + 4f, z + 4f, (t, type) => { if (type == 2) high++; else low++; });
                if (low > 64 == high > 64) together++;
                else apart++;
            }
        Assert.That(together, Is.GreaterThan(apart * 4));
    }

    [Test]
    public void Paint_StopsWhereNoGrassCanStand()
    {
        var field = new Field();
        GrassCanvas canvas = field.Open();
        bool Half(float x, float z, out float y, out float nx, out float nz)
        {
            Slope(x, z, out y, out nx, out nz);
            return x > 10f;
        }
        Planter(10f, Seed(0)).Circle(canvas, new GrassBrush { X = 10f, Z = 10f, Radius = 4f }, Half);
        field.Save(canvas);
        List<(GrassTuft tuft, int type)> all = field.All();
        Assert.That(all.Count, Is.GreaterThan(100));
        foreach ((GrassTuft t, int _) in all) Assert.That(t.X, Is.GreaterThan(9.999f));
        Assert.That(Planter(10f).Circle(canvas, new GrassBrush(), Slope), Is.EqualTo(0), "nothing chosen");
        Assert.That(Planter(10f, Seed(0, 0f)).Circle(canvas, new GrassBrush(), Slope), Is.EqualTo(0), "no weight");
    }

    [Test]
    public void Fill_TilesJoinWithoutSeamsAndFollowTheMask()
    {
        var field = new Field();
        GrassCanvas canvas = field.Open();
        GrassPlanter planter = Planter(4f, Seed(0));
        int count = 0;
        for (int z = -1; z < 1; z++)
            for (int x = -1; x < 1; x++)
                count += planter.Rectangle(canvas, x * 64f, z * 64f, (x + 1) * 64f, (z + 1) * 64f, (px, pz) => px < 0f ? 1f : 0.25f, Slope);
        Assert.That(count, Is.EqualTo(64 * 128 * 4 * 1.25).Within(900));
        field.Save(canvas);
        Assert.That(field.All().Count, Is.EqualTo(count));
        Assert.That(planter.Rectangle(field.Open(), -64f, -64f, 64f, 64f, null, Slope), Is.EqualTo(64 * 128 * 4 * 0.75).Within(900), "the rest, not all of it again");

        GrassPlanter patchy = Planter(4f, Seed(0));
        patchy.Patchiness = 1f;
        Assert.That(patchy.Rectangle(new Field().Open(), 0f, 0f, 64f, 64f, null, Slope), Is.EqualTo(64 * 64 * 4 * 0.5).Within(64 * 64 * 4 * 0.12));
    }

    [Test]
    public void Erase_TakesOutWhatItIsTold()
    {
        var field = new Field();
        GrassCanvas canvas = field.Open();
        Planter(8f, Seed(0), Seed(1)).Rectangle(canvas, 0f, 0f, 60f, 60f, null, Slope);
        field.Save(canvas);
        int all = field.All().Count;

        canvas = field.Open();
        var brush = new GrassBrush { X = 30f, Z = 30f, Radius = 10f, Softness = 0f, Strength = 0.5f };
        int half = brush.Erase(canvas, 1);
        double inside = Math.PI * 100 * 8;
        Assert.That(half, Is.EqualTo(inside / 2).Within(130));
        Assert.That(brush.Erase(canvas, 2), Is.EqualTo(inside / 4).Within(110), "another half of the rest");
        brush.Strength = 1f;
        brush.Only = new HashSet<int> { 1 };
        brush.Erase(canvas, 3);
        field.Save(canvas);
        int left = 0;
        foreach ((GrassTuft t, int type) in field.All())
            if ((t.X - 30) * (t.X - 30) + (t.Z - 30) * (t.Z - 30) < 99.9)
            {
                Assert.That(type, Is.EqualTo(0));
                left++;
            }
        Assert.That(left, Is.EqualTo(inside / 8).Within(90));
        brush.Only = null;
        brush.Erase(canvas, 4);
        field.Save(canvas);
        Assert.That(field.All().Count, Is.EqualTo(all - inside).Within(90));
    }

    [Test]
    public void Resize_Tint_Settle_ChangeOnlyWhatIsUnderTheBrush()
    {
        var field = new Field();
        GrassCanvas canvas = field.Open();
        Planter(6f, Seed(0)).Rectangle(canvas, 0f, 0f, 40f, 40f, null, Slope);
        field.Save(canvas);
        canvas = field.Open();
        var brush = new GrassBrush { X = 20f, Z = 20f, Radius = 6f, Softness = 0.5f };
        Assert.That(brush.Settle(canvas, Slope), Is.EqualTo(0), "they stand on the ground already");
        brush.Resize(canvas, 0.3f, 1.5f, 0.2f);
        brush.Tint(canvas, 1.4f, 0.9f, 5f);
        bool Lower(float x, float z, out float y, out float nx, out float nz)
        {
            y = -1f;
            nx = nz = 0f;
            return x < 20f;
        }
        brush.Settle(canvas, Lower);
        field.Save(canvas);
        int inside = 0;
        foreach ((GrassTuft t, int _) in field.All())
        {
            double far = Math.Sqrt((t.X - 20) * (t.X - 20) + (t.Z - 20) * (t.Z - 20));
            if (far > 6.01)
            {
                Assert.That(t.Height, Is.GreaterThan(0.75f));
                Assert.That(t.R, Is.EqualTo(1f).Within(0.01f));
                Assert.That(t.Y, Is.EqualTo(3f + t.X * 0.25f).Within(0.002f));
            }
            else if (far < 2.9)
            {
                inside++;
                Assert.That(t.Height, Is.InRange(0.26f, 0.34f));
                Assert.That(t.Width, Is.InRange(1.33f, 1.67f));
                Assert.That(t.R, Is.EqualTo(1.4f).Within(0.01f));
                Assert.That(t.B, Is.EqualTo(GrassPacking.MaxTint).Within(0.01f), "as far as packing can store it");
                Assert.That(t.Y, Is.EqualTo(t.X < 20f ? -1f : 3f + t.X * 0.25f).Within(0.002f), "where there is ground");
            }
        }
        Assert.That(inside, Is.GreaterThan(100));
    }
}
#endif
