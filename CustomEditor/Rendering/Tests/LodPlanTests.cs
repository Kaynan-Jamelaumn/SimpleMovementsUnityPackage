#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using NUnit.Framework;

/// <summary>
/// LodPlan (pure C#): triangles kept per level, LOD Group transition heights
/// and the file names of generated LOD meshes.
/// </summary>
public class LodPlanTests
{
    [Test]
    public void KeepRatio_HalvesPerLevelAndNeverDropsBelowTheFloor()
    {
        Assert.That(LodPlan.KeepRatio(0, 0.5f), Is.EqualTo(1f), "LOD0 is the original mesh");
        Assert.That(LodPlan.KeepRatio(-2, 0.5f), Is.EqualTo(1f));
        Assert.That(LodPlan.KeepRatio(1, 0.5f), Is.EqualTo(0.5f).Within(1e-6f));
        Assert.That(LodPlan.KeepRatio(2, 0.5f), Is.EqualTo(0.25f).Within(1e-6f));
        Assert.That(LodPlan.KeepRatio(3, 0.5f), Is.EqualTo(0.125f).Within(1e-6f));
        Assert.That(LodPlan.KeepRatio(20, 0.5f), Is.EqualTo(LodPlan.MinKeepRatio), "floor");
        Assert.That(LodPlan.KeepRatio(1, 2f), Is.EqualTo(1f), "ratios above 1 keep everything");
        Assert.That(LodPlan.KeepRatio(1, float.NaN), Is.EqualTo(LodPlan.MinKeepRatio));
        Assert.That(LodPlan.KeepRatio(1, -1f), Is.EqualTo(LodPlan.MinKeepRatio));
    }

    [Test]
    public void TransitionHeights_FollowTheFactorAndEndAtTheCullHeight()
    {
        float[] h = LodPlan.TransitionHeights(4, 0.5f, 0.5f, 0.01f);
        Assert.That(h, Is.EqualTo(new[] { 0.5f, 0.25f, 0.125f, 0.01f }).Within(1e-6f));

        float[] never = LodPlan.TransitionHeights(3, 0.6f, 0.5f, 0f);
        Assert.That(never[2], Is.EqualTo(0f), "0 means the last level never disappears");

        float[] single = LodPlan.TransitionHeights(1, 0.5f, 0.5f, 0.02f);
        Assert.That(single, Is.EqualTo(new[] { 0.02f }), "one level: LOD0, then culled");
    }

    [TestCase(2, 0.5f, 0.5f, 0.01f)]
    [TestCase(6, 0.3f, 0.1f, 0.2f)]
    [TestCase(6, 0.01f, 0.9f, 0.5f)]
    [TestCase(99, 2f, 5f, -1f)]
    [TestCase(-4, float.NaN, float.NaN, float.NaN)]
    public void TransitionHeights_AlwaysFallByTheMinimumGapAndStayInRange(int levels, float first, float factor, float cull)
    {
        float[] h = LodPlan.TransitionHeights(levels, first, factor, cull);
        Assert.That(h.Length, Is.InRange(1, LodPlan.MaxLevels));
        for (int i = 0; i < h.Length; i++)
        {
            Assert.That(h[i], Is.InRange(0f, 1f), "height " + i);
            if (i > 0) Assert.That(h[i - 1] - h[i], Is.GreaterThanOrEqualTo(LodPlan.MinGap - 1e-6f), "gap before " + i);
        }
    }

    [Test]
    public void AssetFileName_IsSafeShortAndKeyed()
    {
        Assert.That(LodPlan.AssetFileName("Rock_01", "ab12", 2), Is.EqualTo("Rock_01_ab12_LOD2"));
        Assert.That(LodPlan.AssetFileName("Rock_01", null, 1), Is.EqualTo("Rock_01_LOD1"));
        Assert.That(LodPlan.AssetFileName("a/b\\c:d*e?f\"g<h>i|j", "", 1), Is.EqualTo("a_b_c_d_e_f_g_h_i_j_LOD1"));
        Assert.That(LodPlan.AssetFileName("...hidden", "", 1), Is.EqualTo("hidden_LOD1"), "no leading dot");
        Assert.That(LodPlan.AssetFileName("", "", 1), Is.EqualTo("Mesh_LOD1"));
        Assert.That(LodPlan.AssetFileName(null, "k", 3), Is.EqualTo("Mesh_k_LOD3"));
        Assert.That(LodPlan.AssetFileName("../../etc/passwd", "", 1), Does.Not.Contain("/").And.Not.StartWith("."));

        string longName = LodPlan.AssetFileName(new string('x', 500), "0123456789abcdef", 4);
        Assert.That(longName.Length, Is.LessThanOrEqualTo(LodPlan.MaxFileNameLength));
        Assert.That(longName, Does.EndWith("_0123456789abcdef_LOD4"), "the key and level survive the cut");
    }
}
#endif
