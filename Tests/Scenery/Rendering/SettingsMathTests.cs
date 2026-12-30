#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using NUnit.Framework;

/// <summary>
/// SettingsMath (pure C#): UI scale steps, the canvas scaling rule (and that the
/// UI scale multiplies it), windows that fit the screen, and the graphics presets.
/// </summary>
public class SettingsMathTests
{
    [Test]
    public void UiScale_StepsRoundTripAndStayInRange()
    {
        Assert.That(SettingsMath.UiScaleFromStep(0), Is.EqualTo(0.7f));
        Assert.That(SettingsMath.UiScaleFromStep(6), Is.EqualTo(1f), "100% is exactly 1");
        Assert.That(SettingsMath.UiScaleFromStep(16), Is.EqualTo(1.5f));
        Assert.That(SettingsMath.UiScaleFromStep(-3), Is.EqualTo(0.7f));
        Assert.That(SettingsMath.UiScaleFromStep(99), Is.EqualTo(1.5f));
        for (int step = 0; step <= SettingsMath.UiScaleSteps; step++)
            Assert.That(SettingsMath.UiScaleToStep(SettingsMath.UiScaleFromStep(step)), Is.EqualTo(step));
        Assert.That(SettingsMath.UiScaleToStep(1.02f), Is.EqualTo(6));
        Assert.That(SettingsMath.UiScaleToStep(0.1f), Is.EqualTo(0), "below the slider");
        Assert.That(SettingsMath.ClampUiScale(float.NaN), Is.EqualTo(1f));
        Assert.That(SettingsMath.ClampUiScale(float.PositiveInfinity), Is.EqualTo(1f));
        Assert.That(SettingsMath.ClampUiScale(9f), Is.EqualTo(SettingsMath.MaxUiScale));
        Assert.That(SettingsMath.ClampUiScale(0.01f), Is.EqualTo(SettingsMath.MinUiScale));
        Assert.That(SettingsMath.Percent(1.25f), Is.EqualTo("125%"));
    }

    [Test]
    public void ScaleFactor_MatchesTheCanvasScalerRules()
    {
        // Same aspect as the reference: every mode agrees.
        foreach (SettingsMath.MatchMode mode in Enum.GetValues(typeof(SettingsMath.MatchMode)))
            Assert.That(SettingsMath.ScaleFactor(3840, 2160, 1920, 1080, mode, 0.5f), Is.EqualTo(2f).Within(1e-5f), mode.ToString());
        // Ultrawide 2560x1080: Expand keeps the height (1), Shrink fills the width (1.333).
        Assert.That(SettingsMath.ScaleFactor(2560, 1080, 1920, 1080, SettingsMath.MatchMode.Expand, 0), Is.EqualTo(1f).Within(1e-5f));
        Assert.That(SettingsMath.ScaleFactor(2560, 1080, 1920, 1080, SettingsMath.MatchMode.Shrink, 0), Is.EqualTo(4f / 3f).Within(1e-5f));
        // Match 0.5 is the geometric mean of the two ratios.
        Assert.That(SettingsMath.ScaleFactor(2560, 1080, 1920, 1080, SettingsMath.MatchMode.MatchWidthOrHeight, 0.5f),
            Is.EqualTo((float)Math.Sqrt(4.0 / 3.0)).Within(1e-5f));
        Assert.That(SettingsMath.ScaleFactor(2560, 1080, 1920, 1080, SettingsMath.MatchMode.MatchWidthOrHeight, 0f), Is.EqualTo(4f / 3f).Within(1e-5f));
        Assert.That(SettingsMath.ScaleFactor(0, 1080, 1920, 1080, SettingsMath.MatchMode.Expand, 0), Is.EqualTo(1f), "no screen yet");
    }

    [Test]
    public void Expand_AlwaysFitsTheWholeReferenceOnScreen()
    {
        // The responsive rule: with Expand, a window made for 1920x1080 fits on any screen shape.
        var rng = new Random(11);
        for (int i = 0; i < 500; i++)
        {
            float w = 640 + (float)rng.NextDouble() * 6000, h = 480 + (float)rng.NextDouble() * 3000;
            float s = SettingsMath.ScaleFactor(w, h, 1920, 1080, SettingsMath.MatchMode.Expand, 0.5f);
            Assert.That(w / s, Is.GreaterThanOrEqualTo(1920f - 0.01f));
            Assert.That(h / s, Is.GreaterThanOrEqualTo(1080f - 0.01f));
        }
    }

    [Test]
    public void UiScale_MultipliesTheCanvasScale()
    {
        foreach (float ui in new[] { 0.7f, 1f, 1.25f, 1.5f })
        {
            SettingsMath.ScaledReference(1920, 1080, ui, out float rw, out float rh);
            float baseScale = SettingsMath.ScaleFactor(2560, 1440, 1920, 1080, SettingsMath.MatchMode.Expand, 0.5f);
            float scaled = SettingsMath.ScaleFactor(2560, 1440, rw, rh, SettingsMath.MatchMode.Expand, 0.5f);
            Assert.That(scaled, Is.EqualTo(baseScale * ui).Within(1e-4f), "UI scale " + ui);
        }
        // A constant-pixel-size canvas looks the same at 1920x1080 once converted.
        SettingsMath.PixelSizeReference(1.25f, out float pw, out float ph);
        Assert.That(SettingsMath.ScaleFactor(1920, 1080, pw, ph, SettingsMath.MatchMode.Expand, 0.5f), Is.EqualTo(1.25f).Within(1e-5f));
        SettingsMath.PixelSizeReference(0f, out pw, out ph);
        Assert.That(pw, Is.EqualTo(1920f));
    }

    [Test]
    public void FitScale_ShrinksOnlyWhatDoesNotFit()
    {
        Assert.That(SettingsMath.FitScale(1240, 760, 1920, 1080), Is.EqualTo(1f));
        Assert.That(SettingsMath.FitScale(1240, 760, 1280, 700), Is.EqualTo(700f / 760f).Within(1e-5f));
        Assert.That(SettingsMath.FitScale(1240, 760, 600, 300), Is.EqualTo(SettingsMath.MinWindowScale), "never below the minimum");
        Assert.That(SettingsMath.FitScale(0, 760, 600, 300), Is.EqualTo(1f), "no size yet");
    }

    [Test]
    public void ShiftInside_KeepsWindowsOnScreenTitleFirst()
    {
        Assert.That(SettingsMath.ShiftInside(10, 50, 0, 100, true), Is.EqualTo(0f));
        Assert.That(SettingsMath.ShiftInside(-20, 30, 0, 100, true), Is.EqualTo(20f));
        Assert.That(SettingsMath.ShiftInside(80, 130, 0, 100, true), Is.EqualTo(-30f));
        // Taller than the screen: the top stays visible (keepHigh) or the left edge (low end).
        Assert.That(SettingsMath.ShiftInside(-100, 200, 0, 100, true), Is.EqualTo(-100f));
        Assert.That(SettingsMath.ShiftInside(-100, 200, 0, 100, false), Is.EqualTo(100f));
    }

    [Test]
    public void GraphicsPresets()
    {
        Assert.That(SettingsMath.LodBias(2, 1.5f), Is.EqualTo(1.5f), "High is the quality level as made");
        Assert.That(SettingsMath.LodBias(0, 2f), Is.EqualTo(1f));
        Assert.That(SettingsMath.LodBias(3, 1f), Is.EqualTo(1.5f));
        Assert.That(SettingsMath.LodBias(1, -4f), Is.EqualTo(0.75f), "a bad authored bias counts as 1");
        Assert.That(SettingsMath.LodBias(42, 1f), Is.EqualTo(1f), "unknown level = default (High)");
        Assert.That(SettingsMath.MaximumLodLevel(0, 0), Is.EqualTo(1));
        Assert.That(SettingsMath.MaximumLodLevel(0, 2), Is.EqualTo(2));
        Assert.That(SettingsMath.MaximumLodLevel(3, 0), Is.EqualTo(0));

        Assert.That(SettingsMath.ShadowDistance(0, 50f), Is.EqualTo(0f));
        Assert.That(SettingsMath.ShadowDistance(1, 50f), Is.EqualTo(25f));
        Assert.That(SettingsMath.ShadowDistance(2, 50f), Is.EqualTo(50f));
        Assert.That(SettingsMath.ShadowDistance(7, 50f), Is.EqualTo(50f), "unknown index = default (High)");

        Assert.That(SettingsMath.GrassDetail(SettingsMath.DefaultNatureQuality), Is.EqualTo(1f), "High is everything");
        Assert.That(SettingsMath.GrassDetail(0), Is.LessThan(SettingsMath.GrassDetail(1)));
        Assert.That(SettingsMath.GrassShadows(0), Is.EqualTo(0f), "on Low grass casts no shadows");
        Assert.That(SettingsMath.TreeDetail(42), Is.EqualTo(1f), "unknown index = default (High)");
        Assert.That(SettingsMath.TreeShadows(0), Is.InRange(0.1f, 0.9f), "trees always cast some");
        Assert.That(SettingsMath.FallingLeaves(0), Is.EqualTo(0f), "on Low no leaves fall");
        Assert.That(SettingsMath.WaterWavesNames[SettingsMath.DefaultWaterWaves], Is.EqualTo("Full"));
        Assert.That(SettingsMath.WindNames[SettingsMath.DefaultWind], Is.EqualTo("Full"));

        Assert.That(SettingsMath.ShadowMapResolution(1, 2048), Is.EqualTo(1024), "Low halves the shadow map");
        Assert.That(SettingsMath.ShadowMapResolution(1, 256), Is.EqualTo(256), "never below the smallest");
        Assert.That(SettingsMath.ShadowMapResolution(2, 2048), Is.EqualTo(2048));
        Assert.That(SettingsMath.ShadowMapResolution(0, 2048), Is.EqualTo(2048), "Off turns shadows off elsewhere");
        Assert.That(SettingsMath.ShadowMapResolution(1, -1), Is.EqualTo(-1), "unknown stays unknown");

        Assert.That(SettingsMath.MsaaSamples(false, 8), Is.EqualTo(1));
        Assert.That(SettingsMath.MsaaSamples(true, 8), Is.EqualTo(8), "on keeps the project's own MSAA");
        Assert.That(SettingsMath.MsaaSamples(true, 1), Is.EqualTo(1), "on adds no MSAA the project does not use");
        Assert.That(SettingsMath.MsaaSamples(true, 3), Is.EqualTo(1));

        Assert.That(SettingsMath.BrightnessToExposure(1f), Is.EqualTo(0f));
        Assert.That(SettingsMath.BrightnessToExposure(2f), Is.EqualTo(1f).Within(1e-6));
        Assert.That(SettingsMath.BrightnessToExposure(0.5f), Is.EqualTo(-1f).Within(1e-6));
        Assert.That(SettingsMath.BrightnessToExposure(0f), Is.EqualTo(0f), "a bad value is as made");
        Assert.That(SettingsMath.BrightnessToExposure(float.NaN), Is.EqualTo(0f));

        Assert.That(SettingsMath.RenderScaleFromStep(10), Is.EqualTo(1f));
        for (int step = 0; step <= SettingsMath.RenderScaleSteps; step++)
            Assert.That(SettingsMath.RenderScaleToStep(SettingsMath.RenderScaleFromStep(step)), Is.EqualTo(step));
        Assert.That(SettingsMath.ClampRenderScale(5f), Is.EqualTo(SettingsMath.MaxRenderScale));
        Assert.That(SettingsMath.ClampRenderScale(float.NaN), Is.EqualTo(1f));

        Assert.That(SettingsMath.FpsLimit(3), Is.EqualTo(-1));
        Assert.That(SettingsMath.FpsLimit(-2), Is.EqualTo(60), "bad saved index = default");
        Assert.That(SettingsMath.FpsLimitText(3), Is.EqualTo("Unlimited"));
        Assert.That(SettingsMath.FpsLimitText(0), Is.EqualTo("30 FPS"));

        Assert.That(SettingsMath.ClampViewDistance(10f), Is.EqualTo(SettingsMath.MinViewDistance));
        Assert.That(SettingsMath.ClampViewDistance(float.NaN), Is.EqualTo(SettingsMath.DefaultViewDistance));
    }

    [Test]
    public void LinearToDecibels()
    {
        Assert.That(SettingsMath.LinearToDecibels(1f), Is.EqualTo(0f).Within(1e-6f));
        Assert.That(SettingsMath.LinearToDecibels(0.5f), Is.EqualTo(-6.0206f).Within(1e-3f));
        Assert.That(SettingsMath.LinearToDecibels(0f), Is.EqualTo(-80f));
        Assert.That(SettingsMath.LinearToDecibels(float.NaN), Is.EqualTo(-80f));
        Assert.That(SettingsMath.LinearToDecibels(3f), Is.EqualTo(0f).Within(1e-6f), "never louder than the mix");
    }
}
#endif
