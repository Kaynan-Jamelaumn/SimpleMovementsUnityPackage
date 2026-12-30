#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using NUnit.Framework;

/// <summary>LeafFall (pure C#): leaves come down on the ground and stay there for a while, and never more than there may be.</summary>
public class LeafFallTests
{
    private static readonly TreeBreeze Air = new TreeBreeze { DirectionX = 1f, Strength = 1f, GustSize = 40f, Gusty = 0.5f };

    private static bool Hill(float x, float y, float z, out float height, out float ux, out float uy, out float uz)
    {
        height = 0.1f * x;
        float l = (float)Math.Sqrt(1.01);
        ux = -0.1f / l;
        uy = 1f / l;
        uz = 0f;
        return height <= y;
    }

    private static bool Nothing(float x, float y, float z, out float height, out float ux, out float uy, out float uz)
    {
        height = ux = uy = uz = 0f;
        return false;
    }

    [Test]
    public void Leaves_LandOnTheGround_LieAndVanish()
    {
        var fall = new LeafFall(50) { Lies = 3f };
        for (int i = 0; i < 50; i++) Assert.That(fall.Drop(i * 0.3f, 6f, 0f, 7u, 0.1f, 1.5f));
        Assert.That(fall.Drop(0, 0, 0, 0, 0.1f, 1f), Is.False, "full");
        int lying = 0;
        float seconds = 0f;
        while (fall.Count > 0 && seconds < 60f)
        {
            fall.Step(1f / 30f, Air, 1.2f, Hill);
            seconds += 1f / 30f;
            int now = 0;
            for (int i = 0; i < fall.Count; i++)
            {
                LeafFall.Leaf leaf = fall.Leaves[i];
                Assert.That(leaf.Shown, Is.InRange(0f, 1f));
                Assert.That(leaf.Y, Is.GreaterThan(0.1f * leaf.X - 0.06f), "never in the ground");
                if (!leaf.Lies) continue;
                now++;
                Assert.That(leaf.Y, Is.EqualTo(0.1f * leaf.X).Within(0.05f));
                Assert.That(leaf.UpX, Is.LessThan(0f), "along the slope");
            }
            lying = Math.Max(lying, now);
        }
        Assert.That(lying, Is.GreaterThan(20));
        Assert.That(seconds, Is.InRange(5f, 30f), "all gone in the end");
    }

    [Test]
    public void WithoutGround_TheyFallAndAreGone()
    {
        var fall = new LeafFall(10);
        for (int i = 0; i < 10; i++) fall.Drop(0, 5, 0, 0, 0.1f, 1f);
        for (int i = 0; i < 30 * 120 && fall.Count > 0; i++) fall.Step(1f / 30f, Air, 1f, Nothing);
        Assert.That(fall.Count, Is.EqualTo(0));
    }

    [Test]
    public void TheWindTakesThemAlong_AndFeetStirThemUp()
    {
        var fall = new LeafFall(100) { Lies = 1000f };
        for (int i = 0; i < 100; i++) fall.Drop(0, 5, 0, 0, 0.1f, 1f);
        for (int i = 0; i < 30 * 15; i++) fall.Step(1f / 30f, Air, 1.5f, (float x, float y, float z, out float h, out float ux, out float uy, out float uz) =>
        {
            h = ux = uz = 0f;
            uy = 1f;
            return true;
        });
        double drift = 0;
        for (int i = 0; i < fall.Count; i++)
        {
            Assert.That(fall.Leaves[i].Lies);
            drift += fall.Leaves[i].X / fall.Count;
        }
        Assert.That(drift, Is.InRange(2, 12), "downwind");
        LeafFall.Leaf one = fall.Leaves[0];
        fall.Stir(one.X, 0f, one.Z, 1f, 0.5f, 0f);
        Assert.That(fall.Leaves[0].Lies, "nobody runs");
        fall.Stir(one.X, 0f, one.Z, 1f, 6f, 0f);
        Assert.That(fall.Leaves[0].Lies, Is.False);
        Assert.That(fall.Leaves[0].SpeedX, Is.GreaterThan(1f));
        Assert.That(fall.Leaves[0].SpeedY, Is.GreaterThan(0.5f));
    }
}
#endif
