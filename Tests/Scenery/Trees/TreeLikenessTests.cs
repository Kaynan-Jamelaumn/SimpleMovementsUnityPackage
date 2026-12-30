#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using NUnit.Framework;

/// <summary>Comparing what a tree's own shader draws with what the tree material does.</summary>
public class TreeLikenessTests
{
    [Test]
    public void Tint_KeepsItsFactor()
    {
        Assert.That(TreeTint.Unpack(TreeTint.None), Is.EqualTo(1f));
        Assert.That(TreeTint.Pack(1f), Is.EqualTo(TreeTint.None));
        Assert.That(TreeTint.Pack(-1f), Is.EqualTo(0));
        Assert.That(TreeTint.Pack(float.NaN), Is.EqualTo(0));
        Assert.That(TreeTint.Pack(100f), Is.EqualTo(255));
        for (float f = 0.02f; f < 3.9f; f *= 1.1f) Assert.That(TreeTint.Unpack(TreeTint.Pack(f)), Is.EqualTo(f).Within(0.03f * f + 0.002f));
    }

    /// <summary>Two triangles with four pixels each, and two pixels that belong to none.</summary>
    private static TreeLikeness Compare(float[] theirs, float[] ours) => new TreeLikeness(theirs, ours, new[] { 0, 0, 0, 0, 1, 1, 1, 1, -1, -1 }, 2);

    private static float[] Picture(params (float r, float g, float b, float there)[] pixels)
    {
        var p = new float[pixels.Length * 4];
        for (int i = 0; i < pixels.Length; i++) (p[i * 4], p[i * 4 + 1], p[i * 4 + 2], p[i * 4 + 3]) = pixels[i];
        return p;
    }

    [Test]
    public void Likeness_FindsTheTint()
    {
        (float, float, float, float) a = (0.4f, 0.4f, 0.4f, 1f), b = (0.8f, 0.8f, 0.8f, 1f), x = (0.1f, 0.3f, 0.05f, 1f), y = (0.2f, 0.6f, 0.1f, 1f), none = (9f, 9f, 9f, 1f);
        TreeLikeness l = Compare(Picture(x, x, x, x, y, y, y, y, none, none), Picture(a, a, a, a, b, b, b, b, none, none));
        Assert.That(l.Known);
        Assert.That(l.HoleError, Is.EqualTo(0f));
        Assert.That(l.Gain[0], Is.EqualTo(0.25f).Within(0.01f));
        Assert.That(l.Gain[1], Is.EqualTo(0.75f).Within(0.01f));
        Assert.That(l.Gain[2], Is.EqualTo(0.125f).Within(0.01f));
        Assert.That(l.ColourError, Is.LessThan(0.02f), "one tint explains it all");
        Assert.That(l.Distance, Is.GreaterThan(0.5f));
    }

    [Test]
    public void Likeness_SaysHowManyTimesBrighter()
    {
        (float, float, float, float) dark = (0.05f, 0.1f, 0.05f, 1f), pale = (0.2f, 0.4f, 0.2f, 1f), none = default;
        TreeLikeness l = Compare(Picture(pale, pale, pale, none, pale, pale, pale, pale, none, none), Picture(dark, dark, dark, dark, dark, dark, dark, dark, none, none));
        Assert.That(l.Brightness, Is.EqualTo(4f).Within(0.05f));
        Assert.That(l.ColourError, Is.LessThan(0.02f), "that is all there is between them");
    }

    [Test]
    public void Tint_GivesEveryTriangleItsColour()
    {
        (float, float, float, float) white = (1f, 1f, 1f, 1f), green = (0.1f, 0.5f, 0.1f, 1f), brown = (0.3f, 0.2f, 0.1f, 1f), none = default;
        TreeLikeness l = Compare(Picture(green, green, none, green, brown, brown, brown, brown, none, none), Picture(white, white, white, white, white, white, white, white, none, none));
        Assert.That(l.ColourError, Is.GreaterThan(0.2f), "no single tint does");
        var factors = new float[7 * 3];
        l.Tint(new[] { 0, 1, 2, 3, 4, 5 }, factors);
        for (int v = 0; v < 3; v++) Assert.That(factors[v * 3 + 1], Is.EqualTo(0.5f).Within(0.01f));
        for (int v = 3; v < 6; v++) Assert.That(factors[v * 3], Is.EqualTo(0.3f).Within(0.01f));
        Assert.That(factors[18], Is.EqualTo(0f), "a vertex of another part");
        Assert.That(l.Solid(true), Is.EqualTo(new[] { false, true }));
        Assert.That(l.Solid(false), Is.EqualTo(new[] { true, true }));
        Assert.That(l.HoleError, Is.EqualTo(1f / 8f));
    }

    [Test]
    public void Likeness_SaysWhenNothingWasDrawn()
    {
        TreeLikeness l = Compare(new float[40], Picture((1f, 1f, 1f, 1f), default, default, default, default, default, default, default, default, default));
        Assert.That(l.Known, Is.False);
        Assert.That(l.Gain, Is.EqualTo(new[] { 1f, 1f, 1f }));
    }
}
#endif
