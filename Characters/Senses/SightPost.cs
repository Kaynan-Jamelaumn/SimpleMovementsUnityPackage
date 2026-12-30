using UnityEngine;

/// <summary>
/// What the character's eyes do to the camera's picture through URP post-processing: blur (short sight, long sight,
/// very poor sight), colours fading to grey, colour blindness, a washed-out haze, the yellow of cataracts, the green of
/// nausea, glare around every light, static, the world bending. Each is a hidden global Volume of its own with a
/// weight, so they mix with each other and with the scene's own post-processing; none of it touches the interface,
/// which is drawn after the camera.
/// <para>URP is found by name at runtime (the game compiles without it). Without URP, or with post-processing off on
/// the URP Renderer, <see cref="Available"/> is false and the sight screen draws plainer stand-ins instead.</para>
/// </summary>
internal sealed class SightPost
{
    private const string DepthOfField = "UnityEngine.Rendering.Universal.DepthOfField";
    private const string ColorAdjustments = "UnityEngine.Rendering.Universal.ColorAdjustments";
    private const string ChannelMixer = "UnityEngine.Rendering.Universal.ChannelMixer";
    private const string Bloom = "UnityEngine.Rendering.Universal.Bloom";
    private const string FilmGrain = "UnityEngine.Rendering.Universal.FilmGrain";
    private const string LensDistortion = "UnityEngine.Rendering.Universal.LensDistortion";

    // Above the scene's Volumes and the settings' own (10000).
    private const float Priority = 12000f;

    private static readonly string[] MixerNames =
    {
        "redOutRedIn", "redOutGreenIn", "redOutBlueIn",
        "greenOutRedIn", "greenOutGreenIn", "greenOutBlueIn",
        "blueOutRedIn", "blueOutGreenIn", "blueOutBlueIn",
    };

    private GameSettings.PostVolume focus, haze, grey, yellow, green, colourBlind, glare, snow, warp;
    private bool made, requested;
    private SenseMath.FocusMode focusMode = SenseMath.FocusMode.Off;
    private ColourBlindness mixerKind = ColourBlindness.None;
    private readonly float[] matrix = new float[9];

    /// <summary>Is URP post-processing there to draw with?</summary>
    public bool Available
    {
        get
        {
            Make();
            return focus != null || grey != null;
        }
    }

    private void Make()
    {
        if (made && (focus == null || focus.Exists))
            return;
        made = true;
        focus = GameSettings.CreatePostVolume("Sight: Focus", Priority, DepthOfField);
        if (focus == null)
            return; // no Volumes: no URP
        haze = GameSettings.CreatePostVolume("Sight: Haze", Priority + 1, ColorAdjustments);
        yellow = GameSettings.CreatePostVolume("Sight: Yellowing", Priority + 2, ColorAdjustments);
        green = GameSettings.CreatePostVolume("Sight: Nausea", Priority + 3, ColorAdjustments);
        grey = GameSettings.CreatePostVolume("Sight: Colour Loss", Priority + 4, ColorAdjustments);
        colourBlind = GameSettings.CreatePostVolume("Sight: Colour Blindness", Priority + 5, ChannelMixer);
        glare = GameSettings.CreatePostVolume("Sight: Glare", Priority + 6, Bloom);
        snow = GameSettings.CreatePostVolume("Sight: Static", Priority + 7, FilmGrain);
        warp = GameSettings.CreatePostVolume("Sight: Warp", Priority + 8, LensDistortion);

        // The values that never change; the weights and the rest are set as the sight changes.
        haze?.SetFloat(ColorAdjustments, "contrast", -55f);
        haze?.SetFloat(ColorAdjustments, "saturation", -25f);
        yellow?.SetColor(ColorAdjustments, "colorFilter", new Color(1f, 0.82f, 0.55f, 1f));
        green?.SetColor(ColorAdjustments, "colorFilter", new Color(0.8f, 1f, 0.7f, 1f));
        green?.SetFloat(ColorAdjustments, "saturation", -20f);
        grey?.SetFloat(ColorAdjustments, "saturation", -100f);
        if (glare != null)
        {
            glare.SetFloat(Bloom, "threshold", 0.55f);
            glare.SetFloat(Bloom, "intensity", 2.5f);
            glare.SetFloat(Bloom, "scatter", 0.85f);
            glare.SetColor(Bloom, "tint", new Color(1f, 0.95f, 0.86f, 1f));
        }
        if (snow != null)
        {
            snow.SetEnum(FilmGrain, "type", "Thin2");
            snow.SetFloat(FilmGrain, "intensity", 1f);
            snow.SetFloat(FilmGrain, "response", 0.6f);
        }
        if (warp != null)
        {
            warp.SetFloat(LensDistortion, "xMultiplier", 1f);
            warp.SetFloat(LensDistortion, "yMultiplier", 1f);
            warp.SetFloat(LensDistortion, "scale", 1f);
            warp.SetWeight(1f);
        }
        if (focus != null)
            focus.SetWeight(1f); // absolute distances: a lower weight would blend them from the scene's
    }

    /// <summary>
    /// Shows <paramref name="shown"/> (the amounts on screen now); <paramref name="target"/> is where they are going
    /// (it picks the kind of blur, so a fading blur keeps its kind). <paramref name="motion"/> scales the bending
    /// (Reduce Camera Motion).
    /// </summary>
    public void Apply(in InjuryVision shown, in InjuryVision target, float time, float motion)
    {
        if (!Available)
            return;
        bool any = false;
        any |= Focus(shown, target);
        any |= Weight(haze, shown.haze);
        any |= Weight(yellow, shown.yellowing);
        any |= Weight(green, shown.nausea * (0.75f + 0.25f * Mathf.Sin(time * 0.7f)));
        any |= Weight(grey, shown.colourLoss);
        any |= ColourBlind(shown.colourBlindness, shown.colourBlindDegree);
        any |= Weight(glare, shown.glare);
        any |= Weight(snow, shown.snow);
        any |= Warp(Mathf.Max(shown.spin * 0.8f, shown.nausea * 0.6f) * motion, time);
        Request(any);
    }

    /// <summary>Everything off; the scene's own post-processing is back.</summary>
    public void Off()
    {
        Weight(haze, 0f);
        Weight(yellow, 0f);
        Weight(green, 0f);
        Weight(grey, 0f);
        Weight(colourBlind, 0f);
        Weight(glare, 0f);
        Weight(snow, 0f);
        if (warp != null) warp.SetActive(false);
        if (focus != null) focus.SetActive(false);
        focusMode = SenseMath.FocusMode.Off;
        Request(false);
    }

    private void Request(bool on)
    {
        if (on == requested)
            return;
        requested = on;
        GameSettings.RequestPostProcessing(this, on);
    }

    private static bool Weight(GameSettings.PostVolume v, float weight)
    {
        if (v == null)
            return false;
        bool on = weight > 0.002f;
        if (on)
            v.SetWeight(weight);
        v.SetActive(on);
        return on;
    }

    private bool Focus(in InjuryVision shown, in InjuryVision target)
    {
        if (focus == null)
            return false;
        SenseMath.FocusMode want = SenseMath.ModeFor(target.farBlur, target.nearBlur);
        // A new kind of blur only once the old one has faded out: the picture never jumps from one to the other.
        bool faded = SenseMath.ModeFor(shown.farBlur, shown.nearBlur) == SenseMath.FocusMode.Off;
        if (want != focusMode && (faded || focusMode == SenseMath.FocusMode.Off))
            focusMode = want;
        SenseMath.Focus f = SenseMath.FocusFor(focusMode, shown.farBlur, shown.nearBlur, target.nearBlur);
        if (f.mode == SenseMath.FocusMode.Off)
        {
            focus.SetActive(false);
            if (faded)
                focusMode = want;
            return false;
        }
        if (f.mode == SenseMath.FocusMode.Distance)
        {
            focus.SetEnum(DepthOfField, "mode", "Gaussian");
            focus.SetFloat(DepthOfField, "gaussianStart", f.start);
            focus.SetFloat(DepthOfField, "gaussianEnd", f.end);
            focus.SetFloat(DepthOfField, "gaussianMaxRadius", f.maxRadius);
            focus.SetBool(DepthOfField, "highQualitySampling", true);
        }
        else
        {
            focus.SetEnum(DepthOfField, "mode", "Bokeh");
            focus.SetFloat(DepthOfField, "focusDistance", f.focusDistance);
            focus.SetFloat(DepthOfField, "aperture", f.aperture);
            focus.SetFloat(DepthOfField, "focalLength", f.focalLength);
        }
        focus.SetActive(true);
        return true;
    }

    private bool ColourBlind(ColourBlindness kind, float degree)
    {
        if (colourBlind == null)
            return false;
        if (kind == ColourBlindness.None || degree <= 0.002f)
            return Weight(colourBlind, 0f);
        if (kind != mixerKind)
        {
            mixerKind = kind;
            // The full deficiency at weight 1; the weight blends it with the eye's normal colours (the identity).
            SenseMath.ColourMatrix(kind, 1f, matrix);
            for (int i = 0; i < 9; i++)
                colourBlind.SetFloat(ChannelMixer, MixerNames[i], matrix[i] * 100f);
        }
        return Weight(colourBlind, degree);
    }

    private bool Warp(float amount, float time)
    {
        if (warp == null)
            return false;
        if (amount <= 0.002f)
        {
            warp.SetActive(false);
            return false;
        }
        // The world swells and shrinks, slowly and never quite regularly.
        float bend = (Mathf.Sin(time * 0.9f) * 0.7f + Mathf.Sin(time * 0.37f + 1.2f) * 0.3f) * 0.22f * Mathf.Clamp01(amount);
        warp.SetFloat(LensDistortion, "intensity", bend);
        warp.SetActive(true);
        return true;
    }
}
