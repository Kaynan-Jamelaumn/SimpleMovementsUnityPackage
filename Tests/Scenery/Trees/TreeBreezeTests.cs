#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using NUnit.Framework;

/// <summary>TreeBreeze (pure C#): the foot of a tree stays where it is, nothing gets farther than the culling thinks, nothing jumps.</summary>
public class TreeBreezeTests
{
    private static readonly TreeBreeze.Give Give = new TreeBreeze.Give { Bend = 0.03f, Sway = 0.12f, Flutter = 0.04f, FlutterSpeed = 5f };

    private static TreeBreeze Breeze(float strength) => new TreeBreeze { DirectionX = 0.6f, DirectionZ = 0.8f, Strength = strength, GustSize = 40f, Gusty = 0.6f };

    [Test]
    public void Move_StaysWithinReach()
    {
        uint state = 1;
        foreach (float strength in new[] { 0f, 1f, 3f })
        {
            TreeBreeze b = Breeze(strength);
            float reach = b.Reach(Give, 10f, 1.5f), most = 0f;
            for (int i = 0; i < 20000; i++)
            {
                b.Blow(0.05f, 6f);
                float up = GrassScatter.Next(ref state), x = 5f * GrassScatter.Next(ref state), z = 5f * GrassScatter.Next(ref state);
                b.Move(Give, 100 + x, 7 + up * 10f, 50 + z, 100, 7, 50, GrassScatter.Next(ref state), GrassScatter.Next(ref state), GrassScatter.Next(ref state), up,
                    GrassScatter.Next(ref state), 1.5f, 1f, out float mx, out float my, out float mz);
                most = Math.Max(most, (float)Math.Sqrt(mx * mx + my * my + mz * mz));
            }
            Assert.That(most, Is.LessThanOrEqualTo(reach), $"at strength {strength}");
            Assert.That(most, Is.GreaterThan(reach * 0.3f), "and the reach is no wild guess");
        }
    }

    private static readonly TreeMovement[] LeafMovements = { TreeMovement.Flutter, TreeMovement.Shimmer, TreeMovement.Waves, TreeMovement.Hanging, TreeMovement.Swirl };

    [Test]
    public void EveryMovement_StaysWithinReach_AndMovesItsOwnWay([ValueSource(nameof(LeafMovements))] TreeMovement movement)
    {
        // Nothing but the leaves: their reach is what differs.
        TreeBreeze.Give leaves = new TreeBreeze.Give { Flutter = 0.1f, FlutterSpeed = 5f }.As(movement, 1f), plain = leaves.As(TreeMovement.Flutter, 1f);
        TreeBreeze b = Breeze(3f);
        float most = 0f, apart = 0f, reach = b.Reach(leaves, 0f, 1f);
        uint state = 5;
        for (int i = 0; i < 60000; i++)
        {
            b.Blow(0.05f, 6f);
            float x = 9f * GrassScatter.Next(ref state), z = 9f * GrassScatter.Next(ref state), number = GrassScatter.Next(ref state), shake = i % 2;
            b.Move(leaves, x, 5, z, 4, 0, 4, 1, number, 0, 0, 0.3f, 1, shake, out float mx, out float my, out float mz);
            b.Move(plain, x, 5, z, 4, 0, 4, 1, number, 0, 0, 0.3f, 1, shake, out float px, out float py, out float pz);
            most = Math.Max(most, (float)Math.Sqrt(mx * mx + my * my + mz * mz));
            apart = Math.Max(apart, Math.Abs(mx - px) + Math.Abs(my - py) + Math.Abs(mz - pz));
        }
        Assert.That(most, Is.LessThanOrEqualTo(reach));
        Assert.That(most, Is.GreaterThan(reach * 0.5f));
        Assert.That(apart, movement == TreeMovement.Flutter ? Is.EqualTo(0f) : Is.GreaterThan(0.05f));
    }

    [Test]
    public void EveryMovement_IsSmooth([ValueSource(nameof(LeafMovements))] TreeMovement movement)
    {
        TreeBreeze.Give leaves = Give.As(movement, 1f);
        TreeBreeze b = Breeze(1f);
        float bx = 0, by = 0, bz = 0;
        for (int i = 0; i < 3000; i++)
        {
            // The wind turns and gets stronger, as with the weather.
            b.DirectionX = (float)Math.Sin(i * 0.001);
            b.DirectionZ = (float)Math.Cos(i * 0.001);
            b.Strength = 1f + i / 1500f;
            b.Blow(1f / 60f, 6f);
            b.Move(leaves, 300, 9, 200, 298, 0, 199, 1, 0.2f, 1, 1, 0.7f, 1, 0, out float x, out float y, out float z);
            if (i > 0) Assert.That(Math.Abs(x - bx) + Math.Abs(y - by) + Math.Abs(z - bz), Is.LessThan(0.06f), "in one frame");
            (bx, by, bz) = (x, y, z);
        }
    }

    [Test]
    public void None_StandsStillInAStorm_AndBranchesOnlyKeepsTheLeaves()
    {
        TreeBreeze b = Breeze(4f);
        b.Blow(3f, 6f);
        b.Move(Give.As(TreeMovement.None, 3f), 12, 8, 10, 10, 0, 10, 1, 0.4f, 1, 1, 0.3f, 1, 0, out float x, out float y, out float z);
        Assert.That(Math.Abs(x) + Math.Abs(y) + Math.Abs(z), Is.EqualTo(0f));
        TreeBreeze.Give wood = Give.As(TreeMovement.BranchesOnly, 1f);
        b.Move(wood, 12, 8, 10, 10, 0, 10, 1, 0.4f, 1, 1, 0.3f, 1, 0, out x, out y, out z);
        b.Move(Give, 12, 8, 10, 10, 0, 10, 0, 0.4f, 1, 1, 0.3f, 1, 0, out float wx, out float wy, out float wz);
        Assert.That(Math.Abs(x - wx) + Math.Abs(y - wy) + Math.Abs(z - wz), Is.EqualTo(0f), "a leaf goes where wood would go");
        Assert.That(Math.Abs(x), Is.GreaterThan(0.01f));
    }

    [Test]
    public void TheFootStands_AndStillAirIsStill()
    {
        TreeBreeze b = Breeze(2f);
        b.Blow(3f, 6f);
        b.Move(Give, 10, 0, 10, 10, 0, 10, 0, 0, 0, 0, 0.3f, 1, 0, out float x, out float y, out float z);
        Assert.That(Math.Abs(x) + Math.Abs(y) + Math.Abs(z), Is.EqualTo(0f).Within(1e-6f));
        b = Breeze(0f);
        b.Blow(3f, 6f);
        b.Move(Give, 12, 8, 10, 10, 0, 10, 1, 0.4f, 1, 1, 0.3f, 1, 0, out x, out y, out z);
        Assert.That(Math.Abs(x) + Math.Abs(y) + Math.Abs(z), Is.EqualTo(0f).Within(1e-5f));
    }

    [Test]
    public void Gusts_TravelAndAverageToTheStrength()
    {
        TreeBreeze b = Breeze(1f);
        double sum = 0;
        float low = 9f, high = 0f;
        for (int i = 0; i < 300; i++)
            for (int j = 0; j < 300; j++)
            {
                float g = b.Gust(i * 7.3f, j * 7.7f);
                sum += g;
                low = Math.Min(low, g);
                high = Math.Max(high, g);
            }
        Assert.That(sum / 90000, Is.EqualTo(1).Within(0.05));
        Assert.That(low, Is.InRange(0.39f, 0.6f));
        Assert.That(high, Is.InRange(1.4f, 1.61f));
        float here = b.Gust(5f, 9f);
        b.Blow(2f, 6f);
        Assert.That(b.Gust(5f + 0.6f * 12f, 9f + 0.8f * 12f), Is.EqualTo(here).Within(1e-3f), "with the wind");
    }

    [Test]
    public void Blow_IsSmooth_AlsoWhenTheWeatherChanges()
    {
        TreeBreeze b = Breeze(1f);
        float bx = 0, by = 0, bz = 0;
        for (int i = 0; i < 3000; i++)
        {
            b.Strength = 1f + i / 1500f;
            b.Blow(1f / 60f, 6f);
            b.Move(Give, 3, 9, 2, 0, 0, 0, 1, 0.2f, 1, 1, 0.7f, 1, 0, out float x, out float y, out float z);
            if (i > 0) Assert.That(Math.Abs(x - bx) + Math.Abs(y - by) + Math.Abs(z - bz), Is.LessThan(0.06f), "in one frame");
            (bx, by, bz) = (x, y, z);
        }
    }
}
#endif
