#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>The 3D stones: each comes exactly over its picture, once, and lies on the ground.</summary>
public class PaintedStonesTests
{
    private const int Rows = 4;
    private static readonly StoneMesher.Tiling Tiles = new StoneMesher.Tiling { Size = new Vector2(8f, 8f), Offset = Vector2.zero, Rows = Rows };

    /// <summary>A slope with one ground painted where x is smaller than a border.</summary>
    private sealed class Slope : StoneMesher.IGround
    {
        public float Rise = 0f, Border = 1000f;
        public float HeightAt(float x, float z) => 5f + x * Rise;
        public float PaintedAt(float x, float z) => x < Border ? 1f : 0f;
    }

    /// <summary>One square stone in the middle of every row of the picture, each at another place along it.</summary>
    private static StoneShapes Shapes()
    {
        var stones = new StoneShapes.Stone[Rows];
        for (int i = 0; i < Rows; i++)
        {
            float x = 0.2f + i * 0.2f, y = (i + 0.5f) / Rows;
            stones[i] = new StoneShapes.Stone
            {
                height = 0.05f, edge = 0.02f,
                corners = new[] { new Vector2(x - 0.05f, y - 0.05f), new Vector2(x - 0.05f, y + 0.05f), new Vector2(x + 0.05f, y + 0.05f), new Vector2(x + 0.05f, y - 0.05f) }
            };
        }
        return StoneShapes.Create(null, 8f, stones);
    }

    private static StoneMesher.Lists Build(Rect area, in StoneMesher.Tiling tiling, StoneMesher.IGround ground, float height = 1f)
    {
        var lists = new StoneMesher.Lists();
        StoneMesher.Add(Shapes(), tiling, area, height, ground, lists);
        return lists;
    }

    /// <summary>The middle of every stone in the lists, from above.</summary>
    private static List<Vector2> Middles(StoneMesher.Lists lists)
    {
        var found = new List<Vector2>();
        for (int i = 0; i < lists.Positions.Count; i += 8)
        {
            float x = 0f, z = 0f;
            for (int k = 4; k < 8; k++) // the foot
            {
                x += lists.Positions[i + k].x / 4f;
                z += lists.Positions[i + k].z / 4f;
            }
            found.Add(new Vector2(x, z));
        }
        return found;
    }

    [Test]
    public void EveryRowOfThePictureIsUsedAndNoneIsFavoured([Values(2, 3, 4, 7, 16)] int rows)
    {
        var used = new int[rows];
        for (int row = 0; row < 89; row++)
        {
            int which = StoneMesher.RowOf(row, rows, out float shift);
            Assert.That(which, Is.InRange(0, rows - 1));
            Assert.That(shift, Is.InRange(0f, 1f));
            used[which]++;
            Assert.That(StoneMesher.RowOf(row - 89, rows, out float before), Is.EqualTo(which), "also left of and below the corner of the terrain");
            Assert.That(before, Is.EqualTo(shift));
        }
        Assert.That(used.Max() - used.Min(), Is.LessThanOrEqualTo(1));
    }

    [Test]
    public void EveryStoneLiesOverItsPicture()
    {
        StoneMesher.Lists lists = Build(new Rect(0f, 0f, 48f, 48f), Tiles, new Slope());
        List<Vector2> middles = Middles(lists);
        Assert.That(middles.Count, Is.EqualTo(24 * 6).Within(24), "one in 8 m of each 2 m row");
        for (int i = 0; i < middles.Count; i++)
        {
            // What the terrain's shader shows at this place.
            float v = middles[i].y / 2f, row = Mathf.Floor(v);
            int which = StoneMesher.RowOf((int)row, Rows, out float shift);
            float u = middles[i].x / 8f + shift;
            Assert.That(u - Mathf.Floor(u), Is.EqualTo(0.2f + which * 0.2f).Within(0.001f));
            Assert.That(v - row, Is.EqualTo(0.5f).Within(0.001f));
            Assert.That(lists.Uvs[i * 8].x, Is.EqualTo(0.2f + which * 0.2f).Within(0.06f), "with the colours of the same stone");
        }
    }

    [Test]
    public void NeighbouringSquaresShareNoStone()
    {
        int all = Middles(Build(new Rect(0f, 0f, 32f, 32f), Tiles, new Slope())).Count, parts = 0;
        for (int z = 0; z < 2; z++)
            for (int x = 0; x < 2; x++)
                parts += Middles(Build(new Rect(x * 16f, z * 16f, 16f, 16f), Tiles, new Slope())).Count;
        Assert.That(parts, Is.EqualTo(all));
        Assert.That(all, Is.GreaterThan(50));
    }

    [Test]
    public void ThePictureCanStayAsItIs()
    {
        var plain = new StoneMesher.Tiling { Size = new Vector2(8f, 8f), Offset = new Vector2(1f, 0f), Rows = 0 };
        List<Vector2> middles = Middles(Build(new Rect(0f, 0f, 8f, 8f), plain, new Slope()));
        Assert.That(middles.Count, Is.EqualTo(Rows));
        Assert.That(middles.Select(m => m.x).OrderBy(x => x).ToArray(), Is.EqualTo(new[] { 0.6f, 2.2f, 3.8f, 5.4f }).Within(0.001f));
    }

    [Test]
    public void StonesStandOnlyOnTheirGround()
    {
        List<Vector2> middles = Middles(Build(new Rect(0f, 0f, 32f, 32f), Tiles, new Slope { Border = 10f }));
        Assert.That(middles.Count, Is.GreaterThan(5));
        Assert.That(middles.Max(m => m.x), Is.LessThan(10f - 0.39f), "not half on the grass");
    }

    [Test]
    public void OnASlopeTheTopIsAboveTheGroundAndTheFootBelow()
    {
        var slope = new Slope { Rise = 0.5f };
        StoneMesher.Lists lists = Build(new Rect(0f, 0f, 32f, 32f), Tiles, slope);
        for (int i = 0; i < lists.Positions.Count; i++)
        {
            float over = lists.Positions[i].y - slope.HeightAt(lists.Positions[i].x, lists.Positions[i].z);
            Assert.That(over, i % 8 < 4 ? Is.InRange(0.03f, 0.07f) : Is.LessThan(-0.05f));
        }
    }

    [Test]
    public void AllSidesLookOutwards()
    {
        StoneMesher.Lists lists = Build(new Rect(0f, 0f, 8f, 8f), Tiles, new Slope());
        List<Vector2> middles = Middles(lists);
        for (int t = 0; t < lists.Triangles.Count; t += 3)
        {
            Vector3 a = lists.Positions[lists.Triangles[t]], b = lists.Positions[lists.Triangles[t + 1]], c = lists.Positions[lists.Triangles[t + 2]];
            Vector2 middle = middles[lists.Triangles[t] / 8];
            Vector3 ab = b - a, ac = c - a;
            var normal = new Vector3(ab.y * ac.z - ab.z * ac.y, ab.z * ac.x - ab.x * ac.z, ab.x * ac.y - ab.y * ac.x);
            float outwards = normal.x * (a.x + b.x + c.x - middle.x * 3f) + normal.z * (a.z + b.z + c.z - middle.y * 3f);
            Assert.That(normal.y > 0f && (outwards > 0f || Mathf.Abs(normal.y) > Mathf.Abs(normal.x) + Mathf.Abs(normal.z)), Is.True);
        }
    }

    [Test]
    public void WithoutHeightThereAreNone()
    {
        Assert.That(Build(new Rect(0f, 0f, 32f, 32f), Tiles, new Slope(), 0f).Positions, Is.Empty);
    }
}
#endif
