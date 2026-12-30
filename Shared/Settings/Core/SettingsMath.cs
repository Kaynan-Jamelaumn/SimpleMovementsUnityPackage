using System;

/// <summary>
/// The arithmetic behind the settings menu and the responsive UI: UI scale
/// steps, the canvas scaling rule, fitting windows on the screen, and the
/// graphics presets. Pure C# (no UnityEngine types), so it is unit-tested
/// outside Unity (see SettingsMathTests). <see cref="GameSettings"/>,
/// <see cref="ResponsiveCanvas"/> and <see cref="UIWindowFit"/> apply it.
/// </summary>
public static class SettingsMath
{
    // ================================================================== UI scale

    /// <summary>The UI scale is kept between these (a saved value outside is pulled back in).</summary>
    public const float MinUiScale = 0.5f;
    public const float MaxUiScale = 2f;

    /// <summary>The menu's slider: 70% to 150% in steps of 5%.</summary>
    public const float MenuMinUiScale = 0.7f;
    public const float MenuUiScaleStep = 0.05f;
    public const int UiScaleSteps = 16;

    /// <summary>A usable UI scale: 1 for a value that is not a number, else clamped to [0.5, 2].</summary>
    public static float ClampUiScale(float scale)
    {
        if (float.IsNaN(scale) || float.IsInfinity(scale)) return 1f;
        return Math.Max(MinUiScale, Math.Min(MaxUiScale, scale));
    }

    /// <summary>The UI scale of a slider step (0 = 70%, 6 = 100%, 16 = 150%).</summary>
    public static float UiScaleFromStep(int step)
    {
        step = Math.Max(0, Math.Min(UiScaleSteps, step));
        // Built from whole percents so 0.7 + 6 * 0.05 is exactly 1.
        return (70 + 5 * step) / 100f;
    }

    /// <summary>The slider step nearest to a UI scale.</summary>
    public static int UiScaleToStep(float scale)
    {
        scale = ClampUiScale(scale);
        int step = (int)Math.Round((scale - MenuMinUiScale) / MenuUiScaleStep);
        return Math.Max(0, Math.Min(UiScaleSteps, step));
    }

    /// <summary>"100%" for 1.</summary>
    public static string Percent(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return "-";
        return ((int)Math.Round(value * 100f)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
    }

    // ================================================================== canvas scaling

    /// <summary>The size every built-in window is made for.</summary>
    public const float ReferenceWidth = 1920f;
    public const float ReferenceHeight = 1080f;

    /// <summary>The three ways a canvas scaler fits its reference size on a screen.</summary>
    public enum MatchMode { MatchWidthOrHeight, Expand, Shrink }

    /// <summary>
    /// The scale factor of a "Scale With Screen Size" canvas (what Unity's CanvasScaler
    /// works out). Expand keeps the whole reference size on the screen; Shrink fills
    /// the screen with it; Match blends the width and height ratios (0 = width).
    /// </summary>
    public static float ScaleFactor(float screenWidth, float screenHeight, float referenceWidth, float referenceHeight, MatchMode mode, float match)
    {
        if (!(screenWidth > 0) || !(screenHeight > 0) || !(referenceWidth > 0) || !(referenceHeight > 0)) return 1f;
        double rx = screenWidth / (double)referenceWidth, ry = screenHeight / (double)referenceHeight;
        switch (mode)
        {
            case MatchMode.Expand: return (float)Math.Min(rx, ry);
            case MatchMode.Shrink: return (float)Math.Max(rx, ry);
            default:
                double t = float.IsNaN(match) ? 0.5 : Math.Max(0, Math.Min(1, match));
                double log = Math.Log(rx, 2) * (1 - t) + Math.Log(ry, 2) * t;
                return (float)Math.Pow(2, log);
        }
    }

    /// <summary>
    /// The reference size that makes a canvas <paramref name="uiScale"/> times bigger
    /// (a smaller reference size means bigger UI).
    /// </summary>
    public static void ScaledReference(float referenceWidth, float referenceHeight, float uiScale, out float width, out float height)
    {
        float s = ClampUiScale(uiScale);
        if (!(referenceWidth > 0)) referenceWidth = ReferenceWidth;
        if (!(referenceHeight > 0)) referenceHeight = ReferenceHeight;
        width = referenceWidth / s;
        height = referenceHeight / s;
    }

    /// <summary>
    /// The reference size that turns a "Constant Pixel Size" canvas into one that looks
    /// the same on a 1920x1080 screen and scales on every other screen.
    /// </summary>
    public static void PixelSizeReference(float scaleFactor, out float width, out float height)
    {
        float s = scaleFactor > 0 && !float.IsInfinity(scaleFactor) ? scaleFactor : 1f;
        width = ReferenceWidth / s;
        height = ReferenceHeight / s;
    }

    // ================================================================== windows that fit the screen

    /// <summary>Windows are never shrunk below this: smaller text cannot be read.</summary>
    public const float MinWindowScale = 0.4f;

    /// <summary>
    /// The scale that makes a window of <paramref name="width"/> x <paramref name="height"/>
    /// fit in the available area: 1 when it already fits, never below
    /// <see cref="MinWindowScale"/>.
    /// </summary>
    public static float FitScale(float width, float height, float availableWidth, float availableHeight)
    {
        if (!(width > 0) || !(height > 0)) return 1f;
        if (!(availableWidth > 0) || !(availableHeight > 0)) return MinWindowScale;
        double s = Math.Min(1.0, Math.Min(availableWidth / (double)width, availableHeight / (double)height));
        return (float)Math.Max(MinWindowScale, s);
    }

    /// <summary>
    /// How far to move the span [<paramref name="low"/>, <paramref name="high"/>] so it lies in
    /// [<paramref name="min"/>, <paramref name="max"/>]. A span longer than the room is lined up
    /// on its high end when <paramref name="keepHigh"/> (a window's title bar is at its top),
    /// else on its low end.
    /// </summary>
    public static float ShiftInside(float low, float high, float min, float max, bool keepHigh)
    {
        if (float.IsNaN(low) || float.IsNaN(high) || float.IsNaN(min) || float.IsNaN(max)) return 0f;
        if (high - low > max - min) return keepHigh ? max - high : min - low;
        if (low < min) return min - low;
        if (high > max) return max - high;
        return 0f;
    }

    // ================================================================== graphics presets

    public static readonly string[] LodDetailNames = { "Low", "Medium", "High", "Ultra" };
    public const int DefaultLodDetail = 2;

    /// <summary>
    /// How far away detailed models are kept, as a factor on the quality level's own
    /// LOD bias: Low 0.5, Medium 0.75, High 1 (the quality level as made), Ultra 1.5.
    /// </summary>
    public static float LodBiasFactor(int detail)
    {
        switch (ClampIndex(detail, LodDetailNames.Length, DefaultLodDetail))
        {
            case 0: return 0.5f;
            case 1: return 0.75f;
            case 3: return 1.5f;
            default: return 1f;
        }
    }

    /// <summary>The LOD bias for a detail level, from the quality level's own value.</summary>
    public static float LodBias(int detail, float authoredBias)
    {
        if (!(authoredBias > 0) || float.IsInfinity(authoredBias)) authoredBias = 1f;
        return authoredBias * LodBiasFactor(detail);
    }

    /// <summary>The most detailed LOD level used: Low also skips the full-detail models (LOD 0).</summary>
    public static int MaximumLodLevel(int detail, int authoredLevel)
    {
        int authored = Math.Max(0, authoredLevel);
        return ClampIndex(detail, LodDetailNames.Length, DefaultLodDetail) == 0 ? Math.Max(1, authored) : authored;
    }

    // ---- water, grass, trees and leaves, wind

    /// <summary>For the water effects, for grass, for trees and leaves, and for the weather. High is all of it.</summary>
    public static readonly string[] NatureQualityNames = { "Low", "Medium", "High" };
    public const int DefaultNatureQuality = 2;
    /// <summary>Off: flat water. Simple: two plain waves. Medium: three wave variations. Full: all of them.</summary>
    public static readonly string[] WaterWavesNames = { "Off", "Simple", "Medium", "Full" };
    public const int DefaultWaterWaves = 3;
    /// <summary>Off: grass and trees stand still. Simple: they sway, but blades and leaves do not flutter.</summary>
    public static readonly string[] WindNames = { "Off", "Simple", "Full" };
    public const int DefaultWind = 2;

    /// <summary>How far away detailed grass is kept, as a factor: less detail means far fewer blades to draw.</summary>
    public static float GrassDetail(int quality) => Pick(quality, 0.55f, 0.8f);

    /// <summary>How far away grass casts shadows, as a factor. Low: it casts none.</summary>
    public static float GrassShadows(int quality) => Pick(quality, 0f, 0.5f);

    /// <summary>How far away detailed trees are kept, as a factor.</summary>
    public static float TreeDetail(int quality) => Pick(quality, 0.6f, 0.85f);

    /// <summary>How far away trees cast shadows, as a factor.</summary>
    public static float TreeShadows(int quality) => Pick(quality, 0.35f, 0.65f);

    /// <summary>How many leaves fall from the trees, as a factor. Low: none.</summary>
    public static float FallingLeaves(int quality) => Pick(quality, 0f, 0.5f);

    private static float Pick(int quality, float low, float medium)
    {
        int q = ClampIndex(quality, NatureQualityNames.Length, DefaultNatureQuality);
        return q == 0 ? low : q == 1 ? medium : 1f;
    }

    public static readonly string[] ShadowNames = { "Off", "Low", "High" };
    public const int DefaultShadowQuality = 2;

    /// <summary>Shadow distance: Off 0, Low half of the render pipeline's own distance, High all of it.</summary>
    public static float ShadowDistance(int quality, float authoredDistance)
    {
        if (!(authoredDistance > 0) || float.IsInfinity(authoredDistance)) authoredDistance = 0f;
        switch (ClampIndex(quality, ShadowNames.Length, DefaultShadowQuality))
        {
            case 0: return 0f;
            case 1: return authoredDistance * 0.5f;
            default: return authoredDistance;
        }
    }

    /// <summary>Smallest shadow map the Low shadow setting goes down to (the smallest URP offers).</summary>
    public const int MinShadowMapResolution = 256;

    /// <summary>Shadow map resolution: Low halves the render pipeline's own (not below 256); Off and High keep it.</summary>
    public static int ShadowMapResolution(int quality, int authoredResolution)
    {
        if (authoredResolution <= 0 || ClampIndex(quality, ShadowNames.Length, DefaultShadowQuality) != 1)
            return authoredResolution;
        return Math.Max(Math.Min(MinShadowMapResolution, authoredResolution), authoredResolution / 2);
    }

    /// <summary>
    /// MSAA samples (1 = none, as URP counts them): off 1; on keeps the render pipeline's own count (1, 2, 4 or 8),
    /// anything else counts as none.
    /// </summary>
    public static int MsaaSamples(bool on, int authoredSamples)
    {
        if (!on) return 1;
        return authoredSamples == 2 || authoredSamples == 4 || authoredSamples == 8 ? authoredSamples : 1;
    }

    /// <summary>
    /// Brightness (1 = as made) as an exposure change in stops (EV): each doubling is one stop brighter, 50% is one
    /// stop darker. A bad value counts as 1.
    /// </summary>
    public static float BrightnessToExposure(float brightness)
    {
        if (float.IsNaN(brightness) || float.IsInfinity(brightness) || brightness <= 0f) return 0f;
        return (float)(Math.Log(brightness) / Math.Log(2.0));
    }

    /// <summary>Render scale (resolution of the 3D image): 50% to 150% in steps of 5%.</summary>
    public const float MinRenderScale = 0.5f;
    public const float MaxRenderScale = 1.5f;
    public const int RenderScaleSteps = 20;

    public static float ClampRenderScale(float scale)
    {
        if (float.IsNaN(scale) || float.IsInfinity(scale)) return 1f;
        return Math.Max(MinRenderScale, Math.Min(MaxRenderScale, scale));
    }

    public static float RenderScaleFromStep(int step)
    {
        step = Math.Max(0, Math.Min(RenderScaleSteps, step));
        return (50 + 5 * step) / 100f;
    }

    public static int RenderScaleToStep(float scale)
    {
        scale = ClampRenderScale(scale);
        int step = (int)Math.Round((scale - MinRenderScale) / 0.05f);
        return Math.Max(0, Math.Min(RenderScaleSteps, step));
    }

    /// <summary>Frame rate caps of the FPS slider; -1 = no cap.</summary>
    public static readonly int[] FpsLimits = { 30, 60, 120, -1 };
    public const int DefaultFpsLimitIndex = 1;

    public static int FpsLimit(int index) => FpsLimits[ClampIndex(index, FpsLimits.Length, DefaultFpsLimitIndex)];

    public static string FpsLimitText(int index)
    {
        int fps = FpsLimit(index);
        return fps < 0 ? "Unlimited" : fps.ToString(System.Globalization.CultureInfo.InvariantCulture) + " FPS";
    }

    /// <summary>How far the camera sees, in metres.</summary>
    public const float MinViewDistance = 100f;
    public const float MaxViewDistance = 3000f;
    public const float DefaultViewDistance = 1000f;

    public static float ClampViewDistance(float metres)
    {
        if (float.IsNaN(metres) || float.IsInfinity(metres)) return DefaultViewDistance;
        return Math.Max(MinViewDistance, Math.Min(MaxViewDistance, metres));
    }

    /// <summary>Slider value (0-1) to the decibels of an Audio Mixer: 0 dB at full, -80 dB (silent) at zero.</summary>
    public static float LinearToDecibels(float linear)
    {
        if (float.IsNaN(linear) || linear <= 0.0001f) return -80f;
        double db = 20.0 * Math.Log10(Math.Min(1f, linear));
        return (float)Math.Max(-80.0, db);
    }

    /// <summary>A saved index that may be out of range (an older version, a hand-edited file): the default then.</summary>
    public static int ClampIndex(int index, int count, int fallback)
    {
        if (count <= 0) return 0;
        if (index < 0 || index >= count) return Math.Max(0, Math.Min(count - 1, fallback));
        return index;
    }
}
