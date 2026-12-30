using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// The game's graphics settings, saved between sessions and applied when the game starts (before the first scene
/// loads), whether or not the settings menu is ever opened. The settings menu (<see cref="PauseMenuSettings"/>)
/// changes them through here, and so can any other code.
/// <list type="bullet">
/// <item>Quality level, VSync and FPS limit;</item>
/// <item>Brightness: an exposure change of the whole image (a Color Adjustments Volume override), so it works in
/// every scene and together with the weather and day-night lighting;</item>
/// <item>Level of detail: Low, Medium, High (the quality level as made) or Ultra, a factor on the quality level's own
/// LOD bias; Low also skips the full-detail models of LOD Groups;</item>
/// <item>Render scale (resolution of the 3D image, 50%-150% of the render pipeline asset's own), MSAA and shadow
/// detail, on the render pipeline asset (URP);</item>
/// <item>Anti-aliasing, shadows on or off, view distance and occlusion culling on the main camera (every camera tagged
/// MainCamera that draws to the screen, also ones spawned later); motion blur off through a Volume override;</item>
/// <item>Water effects, water waves, grass, trees and leaves, the wind that moves them, and the weather's rain, snow and sand:
/// each can be made simpler or (waves and wind) switched off, for a higher frame rate. Only the picture changes, so players of
/// one game may differ;</item>
/// <item>Reduce Camera Motion: the view's shaking, spinning and jolting from what the character's body does (shaking
/// eyes, vertigo, hiccups) at about a third, for players prone to motion sickness.</item>
/// </list>
/// Other systems use the same render pipeline plumbing through <see cref="CreatePostVolume"/> (a hidden Volume with any
/// overrides), <see cref="RequestPostProcessing"/> and <see cref="MatchPipelineCamera"/>.
/// Settings at their defaults leave the project as it was made, with one exception: Anti-Aliasing On adds SMAA to the
/// main camera when the project uses no anti-aliasing at all. The cameras keep their own far plane until the player
/// picks a view distance. In the Editor, what Play Mode changed on the render pipeline asset and the quality levels is
/// put back when Play Mode ends, so trying settings never changes the project. A dedicated server (batch mode)
/// touches nothing.
/// <para>Render pipeline features are found by name at runtime (no compile-time dependency on URP): a feature your
/// URP version does not have is skipped and logged once.</para>
/// </summary>
public static class GameSettings
{
    // PlayerPrefs keys. The first ones are the settings menu's original keys, so saved choices carry over.
    public const string QualityKey = "QualityLevel";
    public const string VSyncKey = "VSync";
    public const string FpsLimitKey = "FPSLimit";
    public const string BrightnessKey = "Brightness";
    public const string ViewDistanceKey = "RenderDistance";
    public const string MotionBlurKey = "MotionBlur";
    public const string AntiAliasingKey = "AntiAliasing";
    public const string ShadowQualityKey = "ShadowQuality";
    public const string LodDetailKey = "LodDetail";
    public const string RenderScaleKey = "RenderScale";
    public const string OcclusionCullingKey = "OcclusionCulling";
    public const string ReduceMotionKey = "ReduceMotion";
    public const string WaterQualityKey = "WaterQuality";
    public const string WaterWavesKey = "WaterWaves";
    public const string GrassQualityKey = "GrassQuality";
    public const string LeafQualityKey = "LeafQuality";
    public const string WindKey = "WindAnimation";
    public const string WeatherQualityKey = "WeatherQuality";

    public const bool DefaultVSync = true;
    public const float DefaultBrightness = 1f;
    public const float MinBrightness = 0.2f;
    public const float MaxBrightness = 2f;
    public const bool DefaultMotionBlur = true;
    public const bool DefaultAntiAliasing = true;
    public const bool DefaultOcclusionCulling = true;
    public const bool DefaultReduceMotion = false;

    /// <summary>What is left of the view's motion with Reduce Camera Motion on (never none: it is not a way to cancel a disability).</summary>
    public const float ReducedMotion = 0.35f;

    /// <summary>Raised after any setting changed.</summary>
    public static event Action Changed;

    private static bool loaded;
    private static bool hooked;
    private static int fpsLimitIndex;
    private static bool vSync;
    private static float brightness;
    private static float viewDistance;
    private static bool viewDistanceChosen;
    private static bool motionBlur;
    private static bool antiAliasing;
    private static int shadowQuality;
    private static int lodDetail;
    private static float renderScale;
    private static bool occlusionCulling;
    private static bool reduceMotion;
    private static int waterQuality;
    private static int waterWaves;
    private static int grassQuality;
    private static int leafQuality;
    private static int wind;
    private static int weatherQuality;
#if UNITY_EDITOR
    private static int editorQualityLevel = -1; // the Editor's quality level before Play Mode switched it
#endif

    public static int FpsLimitIndex { get { EnsureLoaded(); return fpsLimitIndex; } }
    public static bool VSync { get { EnsureLoaded(); return vSync; } }
    /// <summary>1 = as made; 0.5 is one stop darker, 2 one stop brighter.</summary>
    public static float Brightness { get { EnsureLoaded(); return brightness; } }
    public static bool MotionBlur { get { EnsureLoaded(); return motionBlur; } }
    public static bool AntiAliasing { get { EnsureLoaded(); return antiAliasing; } }
    /// <summary>0 Off, 1 Low, 2 High (<see cref="SettingsMath.ShadowNames"/>).</summary>
    public static int ShadowQuality { get { EnsureLoaded(); return shadowQuality; } }
    /// <summary>0 Low, 1 Medium, 2 High, 3 Ultra (<see cref="SettingsMath.LodDetailNames"/>).</summary>
    public static int LodDetail { get { EnsureLoaded(); return lodDetail; } }
    public static float RenderScale { get { EnsureLoaded(); return renderScale; } }
    /// <summary>Baked occlusion culling on the main camera, and the runtime culling of generated dungeons.</summary>
    public static bool OcclusionCulling { get { EnsureLoaded(); return occlusionCulling; } }
    /// <summary>
    /// The view's motion from what the character's body does (shaking eyes, vertigo, jolts, a dizzy sway) is cut to
    /// <see cref="ReducedMotion"/>, and shimmering effects slow down: for players prone to motion sickness.
    /// </summary>
    public static bool ReduceMotion { get { EnsureLoaded(); return reduceMotion; } }

    /// <summary>How much of the view's motion to show: 1, or <see cref="ReducedMotion"/> with Reduce Camera Motion on.</summary>
    public static float MotionScale => ReduceMotion ? ReducedMotion : 1f;

    /// <summary>How the water is drawn: 0 Low, 1 Medium, 2 High (<see cref="SettingsMath.NatureQualityNames"/>).</summary>
    public static int WaterQuality { get { EnsureLoaded(); return waterQuality; } }
    /// <summary>0 Off (flat water), 1 Simple, 2 Medium, 3 Full (<see cref="SettingsMath.WaterWavesNames"/>).</summary>
    public static int WaterWaves { get { EnsureLoaded(); return waterWaves; } }
    /// <summary>How painted grass is drawn: 0 Low, 1 Medium, 2 High (<see cref="SettingsMath.NatureQualityNames"/>).</summary>
    public static int GrassQuality { get { EnsureLoaded(); return grassQuality; } }
    /// <summary>How painted trees and their leaves are drawn: 0 Low, 1 Medium, 2 High (<see cref="SettingsMath.NatureQualityNames"/>).</summary>
    public static int LeafQuality { get { EnsureLoaded(); return leafQuality; } }
    /// <summary>How the wind moves grass and trees: 0 Off, 1 Simple, 2 Full (<see cref="SettingsMath.WindNames"/>).</summary>
    public static int Wind { get { EnsureLoaded(); return wind; } }
    /// <summary>How thick rain, snow, hail and sand are drawn: 0 Low, 1 Medium, 2 High (<see cref="SettingsMath.NatureQualityNames"/>).</summary>
    public static int WeatherQuality { get { EnsureLoaded(); return weatherQuality; } }

    /// <summary>What the waves setting leaves out, as the shaders count it: 0 = nothing, up to 3 = all waves.</summary>
    public static int WaterWavesLess => SettingsMath.WaterWavesNames.Length - 1 - WaterWaves;

    /// <summary>True once the player picked a view distance (until then every camera keeps its own far plane).</summary>
    public static bool ViewDistanceChosen { get { EnsureLoaded(); return viewDistanceChosen; } }

    /// <summary>
    /// The main camera's far plane in metres: the player's choice, or (before they made one) the main camera's own
    /// far plane, within the slider's range.
    /// </summary>
    public static float ViewDistance
    {
        get
        {
            EnsureLoaded();
            if (viewDistanceChosen)
                return viewDistance;
            Camera main = Camera.main;
            if (main != null && cameraStates.TryGetValue(main, out CameraState st) && st.farChanged)
                return SettingsMath.ClampViewDistance(st.madeFar);
            return main != null ? SettingsMath.ClampViewDistance(main.farClipPlane) : SettingsMath.DefaultViewDistance;
        }
    }

    // ================================================================== start-up

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        // Enter Play Mode without a domain reload keeps statics and Unity's own events: start clean.
        Unhook();
        loaded = false;
        Changed = null;
        madeLevels.Clear();
        cameraStates.Clear();
        cameraVersion = 0;
        Pipeline.Forget();
        exposure = null;
        exposureMissing = false;
        blurOff = null;
        blurMissing = false;
        postRequests.Clear();
        ambientScene = default;
        warned.Clear();
#if UNITY_EDITOR
        editorQualityLevel = -1;
#endif
        ShowAllNature();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ApplyAtStart()
    {
        if (Application.isBatchMode)
            return; // a dedicated server draws nothing
        ApplySaved();
    }

    /// <summary>Loads every saved setting and applies it (done once when the game starts).</summary>
    public static void ApplySaved()
    {
        EnsureLoaded();
        Hook();
        int savedQuality = GetInt(QualityKey, -1);
        if (savedQuality >= 0 && savedQuality < QualitySettings.names.Length && savedQuality != QualitySettings.GetQualityLevel())
            SwitchQualityLevel(savedQuality);
        ApplyQualityDependent();
        Application.targetFrameRate = SettingsMath.FpsLimit(fpsLimitIndex);
        ApplyBrightness();
        ApplyMotionBlur();
        ApplyNature();
    }

    private static void EnsureLoaded()
    {
        if (loaded)
            return;
        loaded = true;
        fpsLimitIndex = SettingsMath.ClampIndex(GetInt(FpsLimitKey, SettingsMath.DefaultFpsLimitIndex), SettingsMath.FpsLimits.Length, SettingsMath.DefaultFpsLimitIndex);
        vSync = GetInt(VSyncKey, DefaultVSync ? 1 : 0) == 1;
        brightness = ClampBrightness(GetFloat(BrightnessKey, DefaultBrightness));
        viewDistanceChosen = HasKey(ViewDistanceKey);
        viewDistance = SettingsMath.ClampViewDistance(GetFloat(ViewDistanceKey, SettingsMath.DefaultViewDistance));
        motionBlur = GetInt(MotionBlurKey, DefaultMotionBlur ? 1 : 0) == 1;
        antiAliasing = GetInt(AntiAliasingKey, DefaultAntiAliasing ? 1 : 0) == 1;
        shadowQuality = SettingsMath.ClampIndex(GetInt(ShadowQualityKey, SettingsMath.DefaultShadowQuality), SettingsMath.ShadowNames.Length, SettingsMath.DefaultShadowQuality);
        lodDetail = SettingsMath.ClampIndex(GetInt(LodDetailKey, SettingsMath.DefaultLodDetail), SettingsMath.LodDetailNames.Length, SettingsMath.DefaultLodDetail);
        renderScale = SettingsMath.ClampRenderScale(GetFloat(RenderScaleKey, 1f));
        occlusionCulling = GetInt(OcclusionCullingKey, DefaultOcclusionCulling ? 1 : 0) == 1;
        reduceMotion = GetInt(ReduceMotionKey, DefaultReduceMotion ? 1 : 0) == 1;
        waterQuality = LoadIndex(WaterQualityKey, SettingsMath.NatureQualityNames, SettingsMath.DefaultNatureQuality);
        waterWaves = LoadIndex(WaterWavesKey, SettingsMath.WaterWavesNames, SettingsMath.DefaultWaterWaves);
        grassQuality = LoadIndex(GrassQualityKey, SettingsMath.NatureQualityNames, SettingsMath.DefaultNatureQuality);
        leafQuality = LoadIndex(LeafQualityKey, SettingsMath.NatureQualityNames, SettingsMath.DefaultNatureQuality);
        wind = LoadIndex(WindKey, SettingsMath.WindNames, SettingsMath.DefaultWind);
        weatherQuality = LoadIndex(WeatherQualityKey, SettingsMath.NatureQualityNames, SettingsMath.DefaultNatureQuality);
    }

    private static int LoadIndex(string key, string[] names, int fallback) => SettingsMath.ClampIndex(GetInt(key, fallback), names.Length, fallback);

    private static void Hook()
    {
        if (hooked)
            return;
        hooked = true;
        QualitySettings.activeQualityLevelChanged += OnQualityLevelChanged;
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
#if !UNITY_7000_0_OR_NEWER
        Camera.onPreCull += ApplyCamera; // the Built-in render pipeline (gone from Unity 7000 on)
#endif
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
#if UNITY_EDITOR
        Application.quitting += RestoreProject;
#endif
    }

    private static void Unhook()
    {
        hooked = false;
        QualitySettings.activeQualityLevelChanged -= OnQualityLevelChanged;
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
#if !UNITY_7000_0_OR_NEWER
        Camera.onPreCull -= ApplyCamera;
#endif
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
#if UNITY_EDITOR
        Application.quitting -= RestoreProject;
#endif
    }

    // ================================================================== setters (each saves and applies)

    public static void SetQualityLevel(int index)
    {
        if (index < 0 || index >= QualitySettings.names.Length)
            return;
        EnsureLoaded();
        Hook();
        if (index != QualitySettings.GetQualityLevel())
            SwitchQualityLevel(index);
        PlayerPrefs.SetInt(QualityKey, index);
        ApplyQualityDependent();
        RaiseChanged();
    }

    public static void SetVSync(bool on)
    {
        EnsureLoaded();
        MadeLevel();
        vSync = on;
        PlayerPrefs.SetInt(VSyncKey, on ? 1 : 0);
        QualitySettings.vSyncCount = on ? 1 : 0;
        RaiseChanged();
    }

    public static void SetFpsLimit(int index)
    {
        EnsureLoaded();
        fpsLimitIndex = SettingsMath.ClampIndex(index, SettingsMath.FpsLimits.Length, SettingsMath.DefaultFpsLimitIndex);
        PlayerPrefs.SetInt(FpsLimitKey, fpsLimitIndex);
        Application.targetFrameRate = SettingsMath.FpsLimit(fpsLimitIndex);
        RaiseChanged();
    }

    public static void SetBrightness(float value)
    {
        EnsureLoaded();
        Hook();
        brightness = ClampBrightness(value);
        PlayerPrefs.SetFloat(BrightnessKey, brightness);
        ApplyBrightness();
        RaiseChanged();
    }

    public static void SetViewDistance(float metres)
    {
        EnsureLoaded();
        Hook();
        viewDistance = SettingsMath.ClampViewDistance(metres);
        viewDistanceChosen = true;
        PlayerPrefs.SetFloat(ViewDistanceKey, viewDistance);
        ApplyAllCameras();
        RaiseChanged();
    }

    /// <summary>Forgets the player's view distance: every camera gets its own far plane back.</summary>
    public static void UseCamerasOwnViewDistance()
    {
        EnsureLoaded();
        viewDistanceChosen = false;
        viewDistance = SettingsMath.DefaultViewDistance;
        try { PlayerPrefs.DeleteKey(ViewDistanceKey); }
        catch (Exception) { /* PlayerPrefs unavailable */ }
        ApplyAllCameras();
        RaiseChanged();
    }

    public static void SetMotionBlur(bool on)
    {
        EnsureLoaded();
        Hook();
        motionBlur = on;
        PlayerPrefs.SetInt(MotionBlurKey, on ? 1 : 0);
        ApplyMotionBlur();
        ApplyAllCameras(); // a new override goes on a layer the main camera's Volumes use
        RaiseChanged();
    }

    public static void SetAntiAliasing(bool on)
    {
        EnsureLoaded();
        Hook();
        antiAliasing = on;
        PlayerPrefs.SetInt(AntiAliasingKey, on ? 1 : 0);
        Pipeline.Apply();
        ApplyAllCameras();
        RaiseChanged();
    }

    public static void SetShadowQuality(int index)
    {
        EnsureLoaded();
        Hook();
        shadowQuality = SettingsMath.ClampIndex(index, SettingsMath.ShadowNames.Length, SettingsMath.DefaultShadowQuality);
        PlayerPrefs.SetInt(ShadowQualityKey, shadowQuality);
        Pipeline.Apply();
        ApplyAllCameras();
        RaiseChanged();
    }

    public static void SetLodDetail(int detail)
    {
        EnsureLoaded();
        lodDetail = SettingsMath.ClampIndex(detail, SettingsMath.LodDetailNames.Length, SettingsMath.DefaultLodDetail);
        PlayerPrefs.SetInt(LodDetailKey, lodDetail);
        ApplyLod();
        RaiseChanged();
    }

    public static void SetRenderScale(float scale)
    {
        EnsureLoaded();
        renderScale = SettingsMath.ClampRenderScale(scale);
        PlayerPrefs.SetFloat(RenderScaleKey, renderScale);
        Pipeline.Apply();
        RaiseChanged();
    }

    public static void SetOcclusionCulling(bool on)
    {
        EnsureLoaded();
        Hook();
        occlusionCulling = on;
        PlayerPrefs.SetInt(OcclusionCullingKey, on ? 1 : 0);
        ApplyAllCameras();
        RaiseChanged();
    }

    public static void SetReduceMotion(bool on)
    {
        EnsureLoaded();
        reduceMotion = on;
        PlayerPrefs.SetInt(ReduceMotionKey, on ? 1 : 0);
        RaiseChanged();
    }

    public static void SetWaterQuality(int index) => SetNature(ref waterQuality, WaterQualityKey, index, SettingsMath.NatureQualityNames, SettingsMath.DefaultNatureQuality);
    public static void SetWaterWaves(int index) => SetNature(ref waterWaves, WaterWavesKey, index, SettingsMath.WaterWavesNames, SettingsMath.DefaultWaterWaves);
    public static void SetGrassQuality(int index) => SetNature(ref grassQuality, GrassQualityKey, index, SettingsMath.NatureQualityNames, SettingsMath.DefaultNatureQuality);
    public static void SetLeafQuality(int index) => SetNature(ref leafQuality, LeafQualityKey, index, SettingsMath.NatureQualityNames, SettingsMath.DefaultNatureQuality);
    public static void SetWind(int index) => SetNature(ref wind, WindKey, index, SettingsMath.WindNames, SettingsMath.DefaultWind);
    public static void SetWeatherQuality(int index) => SetNature(ref weatherQuality, WeatherQualityKey, index, SettingsMath.NatureQualityNames, SettingsMath.DefaultNatureQuality);

    private static void SetNature(ref int setting, string key, int index, string[] names, int fallback)
    {
        EnsureLoaded();
        Hook();
        setting = SettingsMath.ClampIndex(index, names.Length, fallback);
        PlayerPrefs.SetInt(key, setting);
        ApplyNature();
        RaiseChanged();
    }

    /// <summary>
    /// Every graphics setting back to its default (the quality level and resolution are left as they are, and the
    /// cameras get their own far plane back).
    /// </summary>
    public static void ResetGraphics()
    {
        SetVSync(DefaultVSync);
        SetFpsLimit(SettingsMath.DefaultFpsLimitIndex);
        SetBrightness(DefaultBrightness);
        UseCamerasOwnViewDistance();
        SetMotionBlur(DefaultMotionBlur);
        SetAntiAliasing(DefaultAntiAliasing);
        SetShadowQuality(SettingsMath.DefaultShadowQuality);
        SetLodDetail(SettingsMath.DefaultLodDetail);
        SetRenderScale(1f);
        SetOcclusionCulling(DefaultOcclusionCulling);
        SetWaterQuality(SettingsMath.DefaultNatureQuality);
        SetWaterWaves(SettingsMath.DefaultWaterWaves);
        SetGrassQuality(SettingsMath.DefaultNatureQuality);
        SetLeafQuality(SettingsMath.DefaultNatureQuality);
        SetWind(SettingsMath.DefaultWind);
        SetWeatherQuality(SettingsMath.DefaultNatureQuality);
    }

    private static void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception e) { Debug.LogException(e); }
    }

    // ================================================================== applying

    private static void OnQualityLevelChanged(int previous, int current)
    {
        // The new level brings its own LOD bias, VSync and render pipeline asset: apply the settings on top again.
        ApplyQualityDependent();
    }

    // What the water, grass and tree shaders leave out: 0 = nothing. They branch on these numbers, which are the same for the whole
    // picture, so what is left out is not computed, and no shader variants are needed.
    private static readonly int WaterLess = Shader.PropertyToID("_SMWaterLess");     // x effects 0-2, y waves 0-3
    private static readonly int FoliageLess = Shader.PropertyToID("_SMFoliageLess"); // x grass 0-2, y trees and leaves 0-2, z wind 0-2

    private static void ApplyNature()
    {
        int most = SettingsMath.NatureQualityNames.Length - 1;
        Shader.SetGlobalVector(WaterLess, new Vector4(most - waterQuality, WaterWavesLess, 0f, 0f));
        Shader.SetGlobalVector(FoliageLess, new Vector4(most - grassQuality, most - leafQuality, SettingsMath.WindNames.Length - 1 - wind, 0f));
    }

    private static void ShowAllNature()
    {
        Shader.SetGlobalVector(WaterLess, Vector4.zero);
        Shader.SetGlobalVector(FoliageLess, Vector4.zero);
    }

    private static void ApplyQualityDependent()
    {
        MadeLevel();
        QualitySettings.vSyncCount = vSync ? 1 : 0;
        ApplyLod();
        Pipeline.Apply();
        ApplyAllCameras();
    }

    /// <summary>Leaves the current level as it was made, then switches (the Editor's own level is remembered).</summary>
    private static void SwitchQualityLevel(int index)
    {
        RestoreLevel();
#if UNITY_EDITOR
        if (editorQualityLevel < 0)
            editorQualityLevel = QualitySettings.GetQualityLevel();
#endif
        QualitySettings.SetQualityLevel(index, true);
    }

    // ---------------------------------------------------------------- quality level values

    /// <summary>A quality level's own values, read the first time the level is seen (before any change).</summary>
    private struct LevelValues
    {
        public float lodBias;
        public int maximumLodLevel;
        public int vSyncCount;
        public int antiAliasing;
#if !UNITY_7000_0_OR_NEWER
        public int shadows;
        public float shadowDistance;
#endif
    }

    private static readonly Dictionary<int, LevelValues> madeLevels = new Dictionary<int, LevelValues>();
    private static MethodInfo setLodSettings;
    private static bool lookedForSetLod;

    private static LevelValues MadeLevel()
    {
        int level = QualitySettings.GetQualityLevel();
        if (!madeLevels.TryGetValue(level, out LevelValues made))
        {
            made = new LevelValues
            {
                lodBias = QualitySettings.lodBias,
                maximumLodLevel = QualitySettings.maximumLODLevel,
                vSyncCount = QualitySettings.vSyncCount,
                antiAliasing = QualitySettings.antiAliasing,
#if !UNITY_7000_0_OR_NEWER
                shadows = (int)QualitySettings.shadows,
                shadowDistance = QualitySettings.shadowDistance,
#endif
            };
            madeLevels[level] = made;
        }
        return made;
    }

    private static void ApplyLod()
    {
        LevelValues made = MadeLevel();
        SetLod(SettingsMath.LodBias(lodDetail, made.lodBias), SettingsMath.MaximumLodLevel(lodDetail, made.maximumLodLevel));
    }

    /// <summary>Puts the current quality level's values back as they were made.</summary>
    private static void RestoreLevel()
    {
        if (!madeLevels.TryGetValue(QualitySettings.GetQualityLevel(), out LevelValues made))
            return;
        SetLod(made.lodBias, made.maximumLodLevel);
        QualitySettings.vSyncCount = made.vSyncCount;
        QualitySettings.antiAliasing = made.antiAliasing;
#if !UNITY_7000_0_OR_NEWER
        QualitySettings.shadows = (UnityEngine.ShadowQuality)made.shadows;
        QualitySettings.shadowDistance = made.shadowDistance;
#endif
    }

    private static void SetLod(float bias, int maxLevel)
    {
        if (Mathf.Approximately(QualitySettings.lodBias, bias) && QualitySettings.maximumLODLevel == maxLevel)
            return;
        // Newer Unity versions can change them for this session only (not saved into the project's quality settings).
        if (!lookedForSetLod)
        {
            lookedForSetLod = true;
            setLodSettings = typeof(QualitySettings).GetMethod("SetLODSettings", BindingFlags.Public | BindingFlags.Static,
                null, new[] { typeof(float), typeof(int), typeof(bool) }, null);
        }
        if (setLodSettings != null)
        {
            try
            {
                setLodSettings.Invoke(null, new object[] { bias, maxLevel, false });
                return;
            }
            catch (Exception) { /* fall back to the properties */ }
        }
        QualitySettings.lodBias = bias;
        QualitySettings.maximumLODLevel = maxLevel;
    }

    // ---------------------------------------------------------------- brightness

    private static Pipeline.OverrideVolume exposure;
    private static bool exposureMissing;
    // Without URP: a factor on the active scene's own ambient light.
    private static Scene ambientScene;
    private static float madeAmbient = 1f;

    private static float ClampBrightness(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return DefaultBrightness;
        return Mathf.Clamp(value, MinBrightness, MaxBrightness);
    }

    private static bool BrightnessIsNeutral => Mathf.Approximately(brightness, DefaultBrightness);

    /// <summary>The exposure override is in use (the main camera then has to run post-processing).</summary>
    private static bool ExposureActive => exposure != null && exposure.IsActive;

    private static void ApplyBrightness()
    {
        if (exposure != null && !exposure.Exists)
            exposure = null; // destroyed by other code: made again when needed
        if (exposure == null && !exposureMissing && !BrightnessIsNeutral)
        {
            // An exposure change of the whole image: unlike the ambient light, which the weather and the day-night
            // cycle rewrite every frame, it adds up with everything the scene does to its lighting.
            exposure = Pipeline.CreateOverrideVolume("Settings: Brightness", "UnityEngine.Rendering.Universal.ColorAdjustments", "postExposure", 0f);
            exposureMissing = exposure == null;
        }
        if (exposure != null)
        {
            exposure.Set(SettingsMath.BrightnessToExposure(brightness));
            exposure.SetActive(!BrightnessIsNeutral);
            ApplyAllCameras();
            return;
        }
        ApplyAmbientBrightness();
    }

    private static void ApplyAmbientBrightness()
    {
        Scene active = SceneManager.GetActiveScene();
        if (!active.IsValid() || !active.isLoaded)
            return;
        if (active != ambientScene)
        {
            // The scene's own ambient light, read once: brightness is a factor on it.
            ambientScene = active;
            madeAmbient = RenderSettings.ambientIntensity;
        }
        float target = madeAmbient * brightness;
        if (!Mathf.Approximately(RenderSettings.ambientIntensity, target))
            RenderSettings.ambientIntensity = target;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (exposure == null)
            ApplyAmbientBrightness();
        ApplyAllCameras();
    }

    private static void OnActiveSceneChanged(Scene previous, Scene next)
    {
        if (exposure == null)
            ApplyAmbientBrightness();
    }

    // ---------------------------------------------------------------- cameras

    private sealed class CameraState
    {
        public int version = -1;
        public Component data;
        public bool farChanged;
        public float madeFar;
        public bool msaaChanged, madeMsaa;
        public bool occlusionChanged, madeOcclusion;
        public bool shadowsChanged, madeShadows;
        public bool postChanged, madePost;
        public bool aaChanged;
        public object madeAa;
    }

    private static readonly Dictionary<Camera, CameraState> cameraStates = new Dictionary<Camera, CameraState>(ReferenceComparer<Camera>.Instance);
    private static readonly List<Camera> deadCameras = new List<Camera>();
    private static int cameraVersion;

    /// <summary>The cameras the settings apply to: game cameras tagged MainCamera that draw to the screen.</summary>
    public static bool IsMainView(Camera cam) =>
        cam != null && cam.cameraType == CameraType.Game && cam.targetTexture == null && cam.CompareTag("MainCamera");

    private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        ApplyCamera(cam);
    }

    /// <summary>Every main camera applies the settings again: the enabled ones now, the others before they next render.</summary>
    private static void ApplyAllCameras()
    {
        cameraVersion++;
        Camera[] cams = Camera.allCameras;
        for (int i = 0; i < cams.Length; i++)
            ApplyCamera(cams[i]);
        // Forget cameras that were destroyed.
        deadCameras.Clear();
        foreach (KeyValuePair<Camera, CameraState> kv in cameraStates)
            if (kv.Key == null)
                deadCameras.Add(kv.Key);
        for (int i = 0; i < deadCameras.Count; i++)
            cameraStates.Remove(deadCameras[i]);
    }

    /// <summary>
    /// Applies the camera settings to <paramref name="cam"/> (called before every camera renders, but it only works
    /// when a setting changed or the camera is new). Only what a setting changes is touched, and it is put back once
    /// the setting returns to its default.
    /// </summary>
    private static void ApplyCamera(Camera cam)
    {
        if (!IsMainView(cam))
            return;
        EnsureLoaded();
        if (!cameraStates.TryGetValue(cam, out CameraState st))
        {
            st = new CameraState();
            cameraStates[cam] = st;
        }
        // URP gives a camera its additional data when it first renders: pick it up then.
        if (st.data == null && Pipeline.CameraDataType != null && cam.TryGetComponent(Pipeline.CameraDataType, out Component data))
        {
            st.data = data;
            st.version = -1;
        }
        if (st.version == cameraVersion)
            return;
        st.version = cameraVersion;

        // View distance, once the player picked one: the far plane.
        if (viewDistanceChosen)
        {
            if (!st.farChanged) { st.madeFar = cam.farClipPlane; st.farChanged = true; }
            float far = Mathf.Max(viewDistance, cam.nearClipPlane + 0.01f);
            if (!Mathf.Approximately(cam.farClipPlane, far)) cam.farClipPlane = far;
        }
        else if (st.farChanged)
        {
            cam.farClipPlane = st.madeFar;
            st.farChanged = false;
        }

        // MSAA off on the camera when anti-aliasing is off.
        if (!antiAliasing)
        {
            if (!st.msaaChanged) { st.madeMsaa = cam.allowMSAA; st.msaaChanged = true; }
            if (cam.allowMSAA) cam.allowMSAA = false;
        }
        else if (st.msaaChanged)
        {
            cam.allowMSAA = st.madeMsaa;
            st.msaaChanged = false;
        }

#pragma warning disable CS0618 // Baked occlusion culling is deprecated from Unity 6000.7 on, and still honoured where baked data exists.
        if (!occlusionCulling)
        {
            if (!st.occlusionChanged) { st.madeOcclusion = cam.useOcclusionCulling; st.occlusionChanged = true; }
            if (cam.useOcclusionCulling) cam.useOcclusionCulling = false;
        }
        else if (st.occlusionChanged)
        {
            cam.useOcclusionCulling = st.madeOcclusion;
            st.occlusionChanged = false;
        }
#pragma warning restore CS0618

        if (st.data == null)
            return;

        // URP camera: shadows off.
        if (shadowQuality == 0)
        {
            if (Pipeline.TryGetBool(Pipeline.RenderShadows, st.data, out bool shadows))
            {
                if (!st.shadowsChanged) { st.madeShadows = shadows; st.shadowsChanged = true; }
                if (shadows) Pipeline.SetBool(Pipeline.RenderShadows, st.data, false);
            }
        }
        else if (st.shadowsChanged)
        {
            Pipeline.SetBool(Pipeline.RenderShadows, st.data, st.madeShadows);
            st.shadowsChanged = false;
        }

        // Brightness other than 100% is an exposure change in post-processing, which this camera then has to run; so
        // do the sight effects of the local player's eyes while they show (RequestPostProcessing).
        if (PostWanted)
        {
            if (Pipeline.TryGetBool(Pipeline.RenderPostProcessing, st.data, out bool post))
            {
                if (!st.postChanged) { st.madePost = post; st.postChanged = true; }
                if (!post) Pipeline.SetBool(Pipeline.RenderPostProcessing, st.data, true);
            }
        }
        else if (st.postChanged)
        {
            Pipeline.SetBool(Pipeline.RenderPostProcessing, st.data, st.madePost);
            st.postChanged = false;
        }

        // Post-process anti-aliasing: none with the setting off, SMAA when on and nothing else smooths edges.
        if (Pipeline.TryGetCameraAntialiasing(st.data, out object aa))
        {
            object made = st.aaChanged ? st.madeAa : aa;
            object want = made;
            if (!antiAliasing) want = Pipeline.AntialiasingNone;
            else if (Pipeline.IsNone(made) && Pipeline.MsaaSamples <= 1) want = Pipeline.AntialiasingSmaa;
            if (want != null && !Equals(want, made))
            {
                if (!st.aaChanged) { st.madeAa = aa; st.aaChanged = true; }
                if (!Equals(aa, want)) Pipeline.SetCameraAntialiasing(st.data, want);
            }
            else if (st.aaChanged)
            {
                Pipeline.SetCameraAntialiasing(st.data, st.madeAa);
                st.aaChanged = false;
            }
        }

        // The settings' Volume overrides go on a layer this camera's Volumes use.
        Pipeline.MatchVolumeLayers(st.data);
    }

    // ---------------------------------------------------------------- for other systems

    private static readonly HashSet<object> postRequests = new HashSet<object>();

    private static bool PostWanted => ExposureActive || postRequests.Count > 0;

    /// <summary>
    /// Asks the main camera to run post-processing while <paramref name="on"/> for <paramref name="key"/> (the sight
    /// effects of the local player's eyes need it while they show). The camera's own setting comes back once no
    /// request and no setting needs it. Does nothing without URP.
    /// </summary>
    public static void RequestPostProcessing(object key, bool on)
    {
        if (key == null)
            return;
        bool changed = on ? postRequests.Add(key) : postRequests.Remove(key);
        if (!changed)
            return;
        Hook();
        ApplyAllCameras();
    }

    /// <summary>
    /// A hidden global Volume (URP) that other code drives: any Volume components (full type names, such as
    /// "UnityEngine.Rendering.Universal.DepthOfField"), any of their parameters. Found by name at runtime, so the game
    /// compiles without URP. Starts inactive, above the scene's Volumes (<paramref name="priority"/>), on a layer the
    /// main camera's Volumes use. Null where the render pipeline has no Volumes; a component this URP version lacks is
    /// skipped and logged once.
    /// </summary>
    public static PostVolume CreatePostVolume(string name, float priority, params string[] componentTypes)
    {
        PostVolume v = Pipeline.CreatePostVolume(name, priority, componentTypes);
        if (v != null)
        {
            Hook();
            ApplyAllCameras(); // its layer follows the main camera's Volume mask
        }
        return v;
    }

    /// <summary>
    /// Gives <paramref name="view"/> - an extra camera drawing the same scene into a texture - the URP camera settings
    /// of <paramref name="source"/> that change how its picture looks (post-processing, Volume mask, shadows), so both
    /// pictures match. No anti-aliasing on it. Nothing without URP.
    /// </summary>
    public static void MatchPipelineCamera(Camera source, Camera view)
    {
        if (source == null || view == null || Pipeline.CameraDataType == null)
            return;
        if (!source.TryGetComponent(Pipeline.CameraDataType, out Component from))
            return;
        if (!view.TryGetComponent(Pipeline.CameraDataType, out Component to))
            to = view.gameObject.AddComponent(Pipeline.CameraDataType);
        if (to == null)
            return;
        if (Pipeline.TryGetBool(Pipeline.RenderPostProcessing, from, out bool post))
            Pipeline.SetBool(Pipeline.RenderPostProcessing, to, post);
        if (Pipeline.TryGetBool(Pipeline.RenderShadows, from, out bool shadows))
            Pipeline.SetBool(Pipeline.RenderShadows, to, shadows);
        Pipeline.CopyVolumeMask(from, to);
        object none = Pipeline.AntialiasingNone;
        if (none != null)
            Pipeline.SetCameraAntialiasing(to, none);
    }

    /// <summary>
    /// A hidden global Volume made by <see cref="CreatePostVolume"/>: set its weight and any parameter of its
    /// components. Parameters the components do not have are skipped (logged once).
    /// </summary>
    public sealed class PostVolume
    {
        private sealed class Param
        {
            public object parameter;
            public MethodInfo overrideMethod;
            public PropertyInfo overrideState;
            public Type valueType;
        }

        private readonly GameObject gameObject;
        private readonly Component volume;
        private readonly Dictionary<string, object> components = new Dictionary<string, object>();
        private readonly Dictionary<string, Param> parameters = new Dictionary<string, Param>();
        private readonly object[] one = new object[1];
        private float weight = -1f;

        internal PostVolume(GameObject gameObject, Component volume)
        {
            this.gameObject = gameObject;
            this.volume = volume;
        }

        internal void AddComponent(string fullName, object component)
        {
            components[fullName] = component;
            int dot = fullName.LastIndexOf('.');
            if (dot >= 0)
                components[fullName.Substring(dot + 1)] = component;
        }

        public bool Exists => gameObject != null;
        public bool IsActive => gameObject != null && gameObject.activeSelf;

        /// <summary>Does it hold this component (short or full name)?</summary>
        public bool Has(string component) => component != null && components.ContainsKey(component);

        public void SetActive(bool on)
        {
            if (gameObject != null && gameObject.activeSelf != on)
                gameObject.SetActive(on);
        }

        /// <summary>How much it counts, 0-1: parameters that blend move from the scene's value toward this one's.</summary>
        public void SetWeight(float value)
        {
            value = Mathf.Clamp01(value);
            if (volume == null || Mathf.Abs(value - weight) < 0.0005f)
                return;
            weight = value;
            Pipeline.SetMemberValue(volume, "weight", value);
        }

        public void SetFloat(string component, string parameter, float value) => Set(component, parameter, typeof(float), value);
        public void SetInt(string component, string parameter, int value) => Set(component, parameter, typeof(int), value);
        public void SetBool(string component, string parameter, bool value) => Set(component, parameter, typeof(bool), value);
        public void SetColor(string component, string parameter, Color value) => Set(component, parameter, typeof(Color), value);

        /// <summary>An enum parameter by the name of its value ("Gaussian", "Bokeh", "Medium3"...).</summary>
        public void SetEnum(string component, string parameter, string valueName)
        {
            Param p = Find(component, parameter, null);
            if (p == null || p.valueType == null || !p.valueType.IsEnum)
                return;
            if (!Enum.IsDefined(p.valueType, valueName))
            {
                WarnOnce("volume.enum." + parameter + "." + valueName, $"{component}.{parameter} has no value {valueName}.");
                return;
            }
            Invoke(p, Enum.Parse(p.valueType, valueName), component, parameter);
        }

        /// <summary>Stops overriding a parameter: the scene's own value is used again.</summary>
        public void Release(string component, string parameter)
        {
            Param p = Find(component, parameter, null);
            if (p == null || p.overrideState == null)
                return;
            try
            {
                if ((bool)p.overrideState.GetValue(p.parameter))
                    p.overrideState.SetValue(p.parameter, false);
            }
            catch (Exception e) { WarnOnce("volume.release." + parameter, $"Could not release {component}.{parameter}: {e.Message}"); }
        }

        private void Set(string component, string parameter, Type type, object value)
        {
            Param p = Find(component, parameter, type);
            if (p != null)
                Invoke(p, value, component, parameter);
        }

        private void Invoke(Param p, object value, string component, string parameter)
        {
            try
            {
                one[0] = value;
                p.overrideMethod.Invoke(p.parameter, one);
            }
            catch (Exception e) { WarnOnce("volume.set." + component + "." + parameter, $"Could not change {component}.{parameter}: {e.Message}"); }
        }

        private Param Find(string component, string parameter, Type type)
        {
            string key = component + "." + parameter;
            if (parameters.TryGetValue(key, out Param found))
                return found != null && (type == null || found.valueType == type) ? found : null;
            Param made = null;
            if (components.TryGetValue(component ?? "", out object c) && c != null)
            {
                FieldInfo field = c.GetType().GetField(parameter, BindingFlags.Public | BindingFlags.Instance);
                object param = field != null ? field.GetValue(c) : null;
                if (param != null)
                {
                    foreach (MethodInfo m in param.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (m.Name != "Override") continue;
                        ParameterInfo[] ps = m.GetParameters();
                        if (ps.Length != 1) continue;
                        made = new Param
                        {
                            parameter = param,
                            overrideMethod = m,
                            valueType = ps[0].ParameterType,
                            overrideState = param.GetType().GetProperty("overrideState", BindingFlags.Public | BindingFlags.Instance),
                        };
                        break;
                    }
                }
            }
            parameters[key] = made;
            if (made == null)
                WarnOnce("volume.param." + key, $"This render pipeline has no {key}: that part of the effect is skipped.");
            return made != null && (type == null || made.valueType == type) ? made : null;
        }
    }

    // ---------------------------------------------------------------- motion blur

    private static Pipeline.OverrideVolume blurOff;
    private static bool blurMissing;

    private static void ApplyMotionBlur()
    {
        if (blurOff != null && !blurOff.Exists)
            blurOff = null;
        if (motionBlur)
        {
            if (blurOff != null) blurOff.SetActive(false);
            return;
        }
        if (blurOff == null && !blurMissing)
        {
            blurOff = Pipeline.CreateOverrideVolume("Settings: Motion Blur Off", "UnityEngine.Rendering.Universal.MotionBlur", "intensity", 0f);
            blurMissing = blurOff == null;
        }
        if (blurOff != null)
            blurOff.SetActive(true);
    }

#if UNITY_EDITOR
    /// <summary>
    /// End of Play Mode: the quality levels, the render pipeline assets and the Editor's quality level go back as they
    /// were made.
    /// </summary>
    private static void RestoreProject()
    {
        Unhook(); // nothing re-applies settings while the project is put back
        RestoreLevel();
        Pipeline.RestoreAll();
        ShowAllNature();
        if (editorQualityLevel >= 0 && editorQualityLevel < QualitySettings.names.Length && editorQualityLevel != QualitySettings.GetQualityLevel())
            QualitySettings.SetQualityLevel(editorQualityLevel, false);
        editorQualityLevel = -1;
    }
#endif

    // ================================================================== helpers

    private static readonly HashSet<string> warned = new HashSet<string>();

    internal static void WarnOnce(string key, string message)
    {
        if (warned.Add(key))
            Debug.Log("[Settings] " + message);
    }

    private static int GetInt(string key, int fallback)
    {
        try { return PlayerPrefs.GetInt(key, fallback); }
        catch (Exception) { return fallback; }
    }

    private static float GetFloat(string key, float fallback)
    {
        try { return PlayerPrefs.GetFloat(key, fallback); }
        catch (Exception) { return fallback; }
    }

    private static bool HasKey(string key)
    {
        try { return PlayerPrefs.HasKey(key); }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// The render pipeline (URP) features the settings use, found by name so the game compiles without URP: render
    /// scale, MSAA, shadow map sizes and shadow distance on the pipeline asset; shadows, post-processing, Volume layers
    /// and post-process anti-aliasing on the camera; Volume overrides. Only public members are used. Values changed on
    /// a pipeline asset are remembered and put back in the Editor.
    /// </summary>
    private static class Pipeline
    {
        private sealed class Made
        {
            public float renderScale = float.NaN;
            public float shadowDistance = float.NaN;
            public int msaa = -1;
            public int mainShadowMap = -1;
            public int additionalShadowMap = -1;
        }

        /// <summary>A hidden global Volume that overrides one float of one Volume component.</summary>
        public sealed class OverrideVolume
        {
            public readonly GameObject gameObject;
            private readonly string name;
            private readonly object parameter;
            private readonly MethodInfo overrideMethod;

            public OverrideVolume(GameObject gameObject, object parameter, MethodInfo overrideMethod)
            {
                this.gameObject = gameObject;
                name = gameObject.name;
                this.parameter = parameter;
                this.overrideMethod = overrideMethod;
            }

            public bool Exists => gameObject != null;
            public bool IsActive => gameObject != null && gameObject.activeSelf;

            public void SetActive(bool on)
            {
                if (gameObject != null && gameObject.activeSelf != on)
                    gameObject.SetActive(on);
            }

            public void Set(float value)
            {
                try { overrideMethod.Invoke(parameter, new object[] { value }); }
                catch (Exception e) { WarnOnce("volume.set." + name, "Could not change " + name + ": " + e.Message); }
            }
        }

        private static readonly Dictionary<UnityEngine.Object, Made> made = new Dictionary<UnityEngine.Object, Made>(ReferenceComparer<UnityEngine.Object>.Instance);
        private static readonly Dictionary<string, Type> types = new Dictionary<string, Type>();
        private static readonly List<GameObject> volumes = new List<GameObject>();
        private static bool lookedForCamera;
        private static Type cameraDataType;
        private static PropertyInfo antialiasingProperty;
        private static PropertyInfo volumeLayerMaskProperty;
        private static PropertyInfo volumeLayerMaskWritable;

        /// <summary>The URP camera's "render shadows" switch (null without URP).</summary>
        public static PropertyInfo RenderShadows { get; private set; }

        /// <summary>The URP camera's "post processing" switch (null without URP).</summary>
        public static PropertyInfo RenderPostProcessing { get; private set; }

        public static void Forget()
        {
            made.Clear();
            volumes.Clear();
        }

        public static Type CameraDataType
        {
            get
            {
                if (!lookedForCamera)
                {
                    lookedForCamera = true;
                    cameraDataType = FindType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData");
                    if (cameraDataType != null)
                    {
                        RenderShadows = Writable(cameraDataType, "renderShadows", typeof(bool));
                        RenderPostProcessing = Writable(cameraDataType, "renderPostProcessing", typeof(bool));
                        volumeLayerMaskProperty = Readable(cameraDataType, "volumeLayerMask", typeof(LayerMask));
                        volumeLayerMaskWritable = Writable(cameraDataType, "volumeLayerMask", typeof(LayerMask));
                        antialiasingProperty = cameraDataType.GetProperty("antialiasing", BindingFlags.Public | BindingFlags.Instance);
                        if (antialiasingProperty != null && (!antialiasingProperty.PropertyType.IsEnum || antialiasingProperty.GetGetMethod() == null || antialiasingProperty.GetSetMethod() == null))
                            antialiasingProperty = null;
                    }
                }
                return cameraDataType;
            }
        }

        public static object AntialiasingNone => EnumValue("None");
        public static object AntialiasingSmaa => EnumValue("SubpixelMorphologicalAntiAliasing");

        public static bool IsNone(object mode) => mode != null && Equals(mode, AntialiasingNone);

        private static object EnumValue(string name)
        {
            Type t = antialiasingProperty != null ? antialiasingProperty.PropertyType : null;
            return t != null && Enum.IsDefined(t, name) ? Enum.Parse(t, name) : null;
        }

        public static bool TryGetBool(PropertyInfo property, Component data, out bool value)
        {
            value = false;
            if (property == null || data == null) return false;
            try { value = (bool)property.GetValue(data); return true; }
            catch (Exception) { return false; }
        }

        public static void SetBool(PropertyInfo property, Component data, bool value)
        {
            if (property == null || data == null) return;
            try { property.SetValue(data, value); }
            catch (Exception e) { WarnOnce("cam." + property.Name, "Camera " + property.Name + " could not be changed: " + e.Message); }
        }

        public static bool TryGetCameraAntialiasing(Component data, out object mode)
        {
            mode = null;
            if (antialiasingProperty == null || data == null) return false;
            try { mode = antialiasingProperty.GetValue(data); return mode != null; }
            catch (Exception) { return false; }
        }

        public static void SetCameraAntialiasing(Component data, object mode)
        {
            if (antialiasingProperty == null || data == null || mode == null) return;
            try { antialiasingProperty.SetValue(data, mode); }
            catch (Exception e) { WarnOnce("camaa", "Camera anti-aliasing could not be changed: " + e.Message); }
        }

        /// <summary>The Volume mask of one URP camera onto another.</summary>
        public static void CopyVolumeMask(Component from, Component to)
        {
            if (volumeLayerMaskProperty == null || volumeLayerMaskWritable == null || from == null || to == null) return;
            try { volumeLayerMaskWritable.SetValue(to, volumeLayerMaskProperty.GetValue(from)); }
            catch (Exception e) { WarnOnce("cam.volumemask", "Camera Volume mask could not be copied: " + e.Message); }
        }

        /// <summary>Puts every settings override on a layer the camera's Volumes use (its Volume Mask).</summary>
        public static void MatchVolumeLayers(Component data)
        {
            if (volumeLayerMaskProperty == null || data == null || volumes.Count == 0) return;
            int mask;
            try { mask = ((LayerMask)volumeLayerMaskProperty.GetValue(data)).value; }
            catch (Exception) { return; }
            if (mask == 0) return; // this camera uses no Volumes at all
            int layer = 0;
            while (((mask >> layer) & 1) == 0) layer++;
            for (int i = volumes.Count - 1; i >= 0; i--)
            {
                GameObject go = volumes[i];
                if (go == null) { volumes.RemoveAt(i); continue; }
                if (((mask >> go.layer) & 1) == 0) go.layer = layer;
            }
        }

        /// <summary>MSAA samples of the active pipeline asset (1 or less when it has none).</summary>
        public static int MsaaSamples
        {
            get
            {
                RenderPipelineAsset asset = GraphicsSettings.currentRenderPipeline;
                return asset != null && TryGet(asset, "msaaSampleCount", out int samples) ? samples : QualitySettings.antiAliasing;
            }
        }

        /// <summary>Render scale, MSAA and shadow detail on the active pipeline asset (or the Built-in settings).</summary>
        public static void Apply()
        {
            RenderPipelineAsset asset = GraphicsSettings.currentRenderPipeline;
            if (asset == null)
            {
                ApplyBuiltIn();
                return;
            }
            if (!made.TryGetValue(asset, out Made m))
            {
                m = new Made();
                if (TryGet(asset, "renderScale", out float rs)) m.renderScale = rs;
                if (TryGet(asset, "shadowDistance", out float sd)) m.shadowDistance = sd;
                if (TryGet(asset, "msaaSampleCount", out int ms)) m.msaa = ms;
                if (TryGet(asset, "mainLightShadowmapResolution", out int mr)) m.mainShadowMap = mr;
                if (TryGet(asset, "additionalLightsShadowmapResolution", out int ar)) m.additionalShadowMap = ar;
                made[asset] = m;
            }
            if (!float.IsNaN(m.renderScale))
                Set(asset, "renderScale", Mathf.Clamp(m.renderScale * renderScale, 0.1f, 2f));
            else if (Math.Abs(renderScale - 1f) > 0.001f)
                WarnOnce("renderScale", "This render pipeline has no render scale: the Render Scale setting does nothing.");
            // The shadow distance is on the asset before Unity 7000 (from 7000 on it is a Volume setting: Lighting > Shadows).
            if (!float.IsNaN(m.shadowDistance))
                Set(asset, "shadowDistance", SettingsMath.ShadowDistance(shadowQuality, m.shadowDistance));
            if (m.mainShadowMap > 0)
                Set(asset, "mainLightShadowmapResolution", SettingsMath.ShadowMapResolution(shadowQuality, m.mainShadowMap));
            if (m.additionalShadowMap > 0)
                Set(asset, "additionalLightsShadowmapResolution", SettingsMath.ShadowMapResolution(shadowQuality, m.additionalShadowMap));
            if (m.msaa >= 1)
                Set(asset, "msaaSampleCount", SettingsMath.MsaaSamples(antiAliasing, m.msaa));
        }

        /// <summary>No render pipeline asset (the Built-in render pipeline of older Unity versions).</summary>
        private static void ApplyBuiltIn()
        {
            LevelValues level = MadeLevel();
            int samples = SettingsMath.MsaaSamples(antiAliasing, level.antiAliasing);
            QualitySettings.antiAliasing = samples > 1 ? samples : 0;
#if !UNITY_7000_0_OR_NEWER
            QualitySettings.shadows = shadowQuality == 0 ? UnityEngine.ShadowQuality.Disable : (UnityEngine.ShadowQuality)level.shadows;
            QualitySettings.shadowDistance = SettingsMath.ShadowDistance(shadowQuality, level.shadowDistance);
#endif
        }

        /// <summary>Every pipeline asset changed this session back as it was made.</summary>
        public static void RestoreAll()
        {
            foreach (KeyValuePair<UnityEngine.Object, Made> kv in made)
            {
                if (kv.Key == null) continue;
                Made m = kv.Value;
                if (!float.IsNaN(m.renderScale)) Set(kv.Key, "renderScale", m.renderScale);
                if (!float.IsNaN(m.shadowDistance)) Set(kv.Key, "shadowDistance", m.shadowDistance);
                if (m.msaa >= 1) Set(kv.Key, "msaaSampleCount", m.msaa);
                if (m.mainShadowMap > 0) Set(kv.Key, "mainLightShadowmapResolution", m.mainShadowMap);
                if (m.additionalShadowMap > 0) Set(kv.Key, "additionalLightsShadowmapResolution", m.additionalShadowMap);
            }
            made.Clear();
        }

        private static bool TryGet<T>(object target, string property, out T value)
        {
            value = default;
            PropertyInfo p = target.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
            if (p == null || p.PropertyType != typeof(T) || p.GetGetMethod() == null || p.GetIndexParameters().Length != 0) return false;
            try { value = (T)p.GetValue(target); return true; }
            catch (Exception) { return false; }
        }

        private static void Set<T>(object target, string property, T value)
        {
            PropertyInfo p = target.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
            if (p == null || p.PropertyType != typeof(T) || p.GetGetMethod() == null || p.GetSetMethod() == null) return;
            try
            {
                if (!Equals(p.GetValue(target), value))
                    p.SetValue(target, value);
            }
            catch (Exception e) { WarnOnce("set." + property, "Could not set " + property + " on the render pipeline asset: " + e.Message); }
        }

        private static PropertyInfo Readable(Type type, string name, Type propertyType)
        {
            PropertyInfo p = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            return p != null && p.PropertyType == propertyType && p.GetGetMethod() != null ? p : null;
        }

        private static PropertyInfo Writable(Type type, string name, Type propertyType)
        {
            PropertyInfo p = Readable(type, name, propertyType);
            return p != null && p.GetSetMethod() != null ? p : null;
        }

        /// <summary>
        /// A hidden global Volume (high priority) that overrides one float of one Volume component, for example the
        /// intensity of motion blur. Starts inactive. Null when the render pipeline has no such component.
        /// </summary>
        public static OverrideVolume CreateOverrideVolume(string name, string componentType, string parameter, float value)
        {
            try
            {
                Type volumeType = FindType("UnityEngine.Rendering.Volume");
                Type profileType = FindType("UnityEngine.Rendering.VolumeProfile");
                Type componentT = FindType(componentType);
                if (volumeType == null || profileType == null || componentT == null)
                {
                    WarnOnce("volume." + componentType, "This render pipeline has no " + componentType + ": that setting does nothing.");
                    return null;
                }
                MethodInfo add = profileType.GetMethod("Add", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Type), typeof(bool) }, null);
                if (add == null) return null;
                var profile = ScriptableObject.CreateInstance(profileType);
                profile.name = name;
                object component = add.Invoke(profile, new object[] { componentT, false });
                FieldInfo field = componentT.GetField(parameter, BindingFlags.Public | BindingFlags.Instance);
                object param = field != null && component != null ? field.GetValue(component) : null;
                MethodInfo overrideMethod = param != null ? param.GetType().GetMethod("Override", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(float) }, null) : null;
                if (overrideMethod == null)
                {
                    UnityEngine.Object.Destroy(profile);
                    WarnOnce("volume." + componentType + "." + parameter, componentType + " has no float " + parameter + ": that setting does nothing.");
                    return null;
                }
                overrideMethod.Invoke(param, new object[] { value });

                var go = new GameObject(name);
                go.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(go);
                Component volume = go.AddComponent(volumeType);
                SetMember(volume, "isGlobal", true);
                SetMember(volume, "priority", 10000f);
                SetMember(volume, "sharedProfile", profile);
                var result = new OverrideVolume(go, param, overrideMethod);
                volumes.Add(go);
                return result;
            }
            catch (Exception e)
            {
                WarnOnce("volume." + componentType, "Could not create the " + componentType + " override: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// A hidden global Volume with the given components (none of their parameters overridden yet). Null without
        /// Volumes or when none of the components exists.
        /// </summary>
        public static PostVolume CreatePostVolume(string name, float priority, string[] componentTypes)
        {
            try
            {
                Type volumeType = FindType("UnityEngine.Rendering.Volume");
                Type profileType = FindType("UnityEngine.Rendering.VolumeProfile");
                if (volumeType == null || profileType == null || componentTypes == null)
                    return null;
                MethodInfo add = profileType.GetMethod("Add", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Type), typeof(bool) }, null);
                if (add == null) return null;
                var profile = ScriptableObject.CreateInstance(profileType);
                profile.name = name;
                profile.hideFlags = HideFlags.DontSave;
                var go = new GameObject(name);
                go.SetActive(false);
                go.hideFlags = HideFlags.DontSave;
                UnityEngine.Object.DontDestroyOnLoad(go);
                Component volume = go.AddComponent(volumeType);
                var result = new PostVolume(go, volume);
                int found = 0;
                foreach (string typeName in componentTypes)
                {
                    Type t = string.IsNullOrEmpty(typeName) ? null : FindType(typeName);
                    if (t == null)
                    {
                        WarnOnce("volume." + typeName, "This render pipeline has no " + typeName + ": that part of the effect is skipped.");
                        continue;
                    }
                    object component = add.Invoke(profile, new object[] { t, false });
                    if (component == null) continue;
                    result.AddComponent(typeName, component);
                    found++;
                }
                if (found == 0)
                {
                    UnityEngine.Object.Destroy(go);
                    UnityEngine.Object.Destroy(profile);
                    return null;
                }
                SetMember(volume, "isGlobal", true);
                SetMember(volume, "priority", priority);
                SetMember(volume, "sharedProfile", profile);
                volumes.Add(go);
                return result;
            }
            catch (Exception e)
            {
                WarnOnce("volume." + name, "Could not create the " + name + " Volume: " + e.Message);
                return null;
            }
        }

        /// <summary>Sets a public property or field of a pipeline object, by name.</summary>
        public static void SetMemberValue(object target, string name, object value) => SetMember(target, name, value);

        private static void SetMember(object target, string name, object value)
        {
            Type t = target.GetType();
            PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p != null && p.GetSetMethod() != null && p.PropertyType.IsInstanceOfType(value)) { p.SetValue(target, value); return; }
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (f != null && f.FieldType.IsInstanceOfType(value)) f.SetValue(target, value);
        }

        private static Type FindType(string fullName)
        {
            if (types.TryGetValue(fullName, out Type found))
                return found;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t;
                try { t = assembly.GetType(fullName, false); }
                catch (Exception) { continue; }
                if (t != null) { found = t; break; }
            }
            types[fullName] = found;
            return found;
        }
    }
}
