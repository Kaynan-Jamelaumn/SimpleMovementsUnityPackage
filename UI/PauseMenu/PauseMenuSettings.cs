using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Audio;
using TMPro;
using System;
using System.Reflection;

public class PauseMenuSettings : MonoBehaviour
{
    [Header("UI Audio Clips")]
    public AudioClip buttonClickSound;
    public AudioClip sliderChangeSound;

    [Header("Settings UI")]
    public GameObject mainMenuPanel;
    public GameObject settingsPanel;
    public GameObject settingsMainContent;
    public GameObject audioPanel;
    public GameObject graphicsPanel;
    public GameObject controlsPanel;
    [Tooltip("Key bindings page (Key Rebinding Menu).")]
    public GameObject keyBindingsPanel;
    [Tooltip("Character page (Character Sheet Menu): class, race, stats, traits, abilities.")]
    public GameObject characterPanel;
    [Tooltip("Interface page: UI scale.")]
    public GameObject interfacePanel;

    [Header("Audio Settings")]
    public AudioMixerGroup masterMixer;
    public Slider masterVolumeSlider;
    public Slider musicVolumeSlider;
    public Slider sfxVolumeSlider;
    public TextMeshProUGUI masterVolumeText;
    public TextMeshProUGUI musicVolumeText;
    public TextMeshProUGUI sfxVolumeText;
    public Slider ambientVolumeSlider;
    public Slider voiceVolumeSlider;
    public TextMeshProUGUI ambientVolumeText;
    public TextMeshProUGUI voiceVolumeText;

    [Header("Graphics Settings")]
    public TMP_Dropdown qualityDropdown;
    public TMP_Dropdown resolutionDropdown;
    public Toggle fullscreenToggle;
    public Toggle vsyncToggle;
    public Slider brightnessSlider;
    public TextMeshProUGUI brightnessText;

    [Header("Advanced Graphics Settings")]
    public Slider fpsLimitSlider;
    public TextMeshProUGUI fpsLimitText;
    public Toggle showFpsToggle;
    public Slider renderDistanceSlider;
    public TextMeshProUGUI renderDistanceText;
    public Toggle motionBlurToggle;
    public Toggle antiAliasingToggle;
    public TMP_Dropdown shadowQualityDropdown;
    [Tooltip("Level of detail: how far away detailed models are kept (Low, Medium, High, Ultra).")]
    public TMP_Dropdown lodDetailDropdown;
    [Tooltip("Water effects: refraction, reflections, moving light, foam (Low, Medium, High).")]
    public TMP_Dropdown waterQualityDropdown;
    [Tooltip("How many waves overlap on the water (Off, Simple, Medium, Full).")]
    public TMP_Dropdown waterWavesDropdown;
    [Tooltip("Painted grass: light, shadows and how far away it is detailed (Low, Medium, High).")]
    public TMP_Dropdown grassQualityDropdown;
    [Tooltip("Painted trees: light, shadows and falling leaves (Low, Medium, High).")]
    public TMP_Dropdown leafQualityDropdown;
    [Tooltip("How the wind moves grass and trees (Off, Simple, Full).")]
    public TMP_Dropdown windDropdown;
    [Tooltip("Rain, snow, hail and sand: how much of it is drawn (Low, Medium, High).")]
    public TMP_Dropdown weatherQualityDropdown;
    [Tooltip("Resolution of the 3D image, 50%-150% (the menus stay sharp).")]
    public Slider renderScaleSlider;
    public TextMeshProUGUI renderScaleText;
    [Tooltip("Skip drawing what walls hide (baked occlusion data and generated dungeons).")]
    public Toggle occlusionCullingToggle;

    [Header("Interface Settings")]
    [Tooltip("Size of every menu and the HUD, 70%-150%.")]
    public Slider uiScaleSlider;
    public TextMeshProUGUI uiScaleText;
    public Button resetInterfaceButton;
    [Tooltip("Tones down the shaking, spinning and jolting of the view that the character's eyes and body cause (never removes it).")]
    public Toggle reduceMotionToggle;

    [Header("Controls Settings")]
    public Slider mouseSensitivitySlider;
    public TextMeshProUGUI mouseSensitivityText;
    public Toggle invertMouseToggle;
    public Button resetControlsButton;

    [Header("FPS Counter")]
    public GameObject fpsCounterObject; // Reference to FPS counter UI element
    public TextMeshProUGUI fpsCounterText;
    // Cache frequently accessed components and data for better performance
    private Resolution[] availableResolutions;
    private bool isInitialized = false;
    private MonoBehaviour cachedPlayerController;

    // FPS tracking for display
    private float deltaTime = 0.0f;
    private bool showFps = false;

    // PlayerPrefs keys organized as constants to prevent typos and improve maintainability
    // The graphics settings themselves (keys, defaults, applying them at start) live in GameSettings.
    private const string MASTER_VOLUME_KEY = "MasterVolume";
    private const string MUSIC_VOLUME_KEY = "MusicVolume";
    private const string SFX_VOLUME_KEY = "SFXVolume";
    private const string AMBIENT_VOLUME_KEY = "AmbientVolume";
    private const string VOICE_VOLUME_KEY = "VoiceVolume";
    private const string FULLSCREEN_KEY = "Fullscreen";
    private const string MOUSE_SENSITIVITY_KEY = "MouseSensitivity";
    private const string INVERT_MOUSE_KEY = "InvertMouse";
    private const string RESOLUTION_INDEX_KEY = "ResolutionIndex";
    private const string SHOW_FPS_KEY = "ShowFPS";

    // AudioMixer parameter names - must match the exposed parameters in the AudioMixer
    private const string MASTER_VOLUME_PARAM = "MasterVolume";
    private const string MUSIC_VOLUME_PARAM = "MusicVolume";
    private const string SFX_VOLUME_PARAM = "SFXVolume";
    private const string AMBIENT_VOLUME_PARAM = "AmbientVolume";
    private const string VOICE_VOLUME_PARAM = "VoiceVolume";

    // Centralized default values for consistency across the application
    private struct DefaultSettings
    {
        public const float Volume = 0.75f;
        public const float AmbientVolume = 0.5f; // the Sound Manager's own defaults when it is in the scene
        public const float VoiceVolume = 0.8f;
        public const float MouseSensitivity = 2.0f;
        public const bool Fullscreen = true;
        public const bool InvertMouse = false;

        // New Graphics Defaults
        public const int FPSLimitIndex = SettingsMath.DefaultFpsLimitIndex; // 60 FPS
        public const bool ShowFPS = false;
    }

    // Unity Lifecycle Events
    void Start()
    {
        InitializeSettings();
        LoadSettings();
        isInitialized = true; // Prevent sound effects during initialization
    }

    void Update()
    {
        if (showFps)
        {
            UpdateFPSCounter();
        }
    }

    // Auto-save settings when application loses focus or is paused
    void OnApplicationPause(bool pauseStatus)
    {
        if (pauseStatus) SaveAllSettings();
    }

    void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus) SaveAllSettings();
    }

    void OnDestroy()
    {
        SaveAllSettings();
        RemoveAllListeners(); // Prevent memory leaks
    }

    // Initialization Methods
    private void InitializeSettings()
    {
        InitializeResolutionDropdown();
        InitializeQualityDropdown();
        InitializeShadowQualityDropdown();
        InitializeLodDetailDropdown();
        InitializeNatureDropdowns();
        InitializeFPSLimitSlider();
        InitializeRenderScaleSlider();
        InitializeUiScaleSlider();
        SetupUIListeners();
        CachePlayerController();
    }

    // Populate resolution dropdown with all available screen resolutions
    private void InitializeResolutionDropdown()
    {
        if (resolutionDropdown == null) return;

        availableResolutions = Screen.resolutions;
        resolutionDropdown.ClearOptions();

        int currentResolutionIndex = 0;
        for (int i = 0; i < availableResolutions.Length; i++)
        {
            var resolution = availableResolutions[i];
            string option = $"{resolution.width} x {resolution.height} @ {resolution.refreshRateRatio.value:F0}Hz";
            resolutionDropdown.options.Add(new TMP_Dropdown.OptionData(option));

            // Find and mark the current resolution as selected
            if (IsCurrentResolution(resolution))
            {
                currentResolutionIndex = i;
            }
        }

        resolutionDropdown.value = currentResolutionIndex;
        resolutionDropdown.RefreshShownValue();
    }

    private bool IsCurrentResolution(Resolution resolution)
    {
        return resolution.width == Screen.currentResolution.width &&
               resolution.height == Screen.currentResolution.height;
    }

    // Populate quality dropdown with Unity's built-in quality level names
    private void InitializeQualityDropdown()
    {
        if (qualityDropdown == null) return;

        qualityDropdown.ClearOptions();
        string[] qualityNames = QualitySettings.names;

        for (int i = 0; i < qualityNames.Length; i++)
        {
            qualityDropdown.options.Add(new TMP_Dropdown.OptionData(qualityNames[i]));
        }

        qualityDropdown.value = QualitySettings.GetQualityLevel();
        qualityDropdown.RefreshShownValue();
    }

    // Initialize shadow quality dropdown
    private void InitializeShadowQualityDropdown()
    {
        if (shadowQualityDropdown == null) return;

        shadowQualityDropdown.ClearOptions();
        for (int i = 0; i < SettingsMath.ShadowNames.Length; i++)
        {
            shadowQualityDropdown.options.Add(new TMP_Dropdown.OptionData(SettingsMath.ShadowNames[i]));
        }

        shadowQualityDropdown.SetValueWithoutNotify(GameSettings.ShadowQuality);
        shadowQualityDropdown.RefreshShownValue();
    }

    // Water, grass, trees, wind and weather: how simple they are drawn
    private void InitializeNatureDropdowns()
    {
        // A menu saved in a scene before these options existed gets them now, on the page that has the level of detail.
        if (lodDetailDropdown != null && waterQualityDropdown == null && waterWavesDropdown == null && grassQualityDropdown == null &&
            leafQualityDropdown == null && windDropdown == null)
        {
            Transform row = lodDetailDropdown.transform.parent, list = row != null ? row.parent : null;
            if (list != null && list.GetComponent<LayoutGroup>() != null)
                GameMenuFactory.AddNatureOptions(list, this);
        }
        // The same for the weather, which came later: under the wind.
        if (windDropdown != null && weatherQualityDropdown == null)
        {
            Transform row = windDropdown.transform.parent, list = row != null ? row.parent : null;
            if (list != null && list.GetComponent<LayoutGroup>() != null)
                weatherQualityDropdown = GameMenuFactory.AddWeatherOption(list, row.GetSiblingIndex() + 1);
        }
        FillDropdown(waterQualityDropdown, SettingsMath.NatureQualityNames, GameSettings.WaterQuality);
        FillDropdown(waterWavesDropdown, SettingsMath.WaterWavesNames, GameSettings.WaterWaves);
        FillDropdown(grassQualityDropdown, SettingsMath.NatureQualityNames, GameSettings.GrassQuality);
        FillDropdown(leafQualityDropdown, SettingsMath.NatureQualityNames, GameSettings.LeafQuality);
        FillDropdown(windDropdown, SettingsMath.WindNames, GameSettings.Wind);
        FillDropdown(weatherQualityDropdown, SettingsMath.NatureQualityNames, GameSettings.WeatherQuality);
    }

    private static void FillDropdown(TMP_Dropdown dropdown, string[] names, int value)
    {
        if (dropdown == null) return;

        dropdown.ClearOptions();
        foreach (string name in names)
        {
            dropdown.options.Add(new TMP_Dropdown.OptionData(name));
        }
        ShowDropdownValue(dropdown, value);
    }

    private static void ShowDropdownValue(TMP_Dropdown dropdown, int value)
    {
        if (dropdown == null) return;

        dropdown.SetValueWithoutNotify(value);
        dropdown.RefreshShownValue();
    }

    // Level of detail: Low, Medium, High, Ultra
    private void InitializeLodDetailDropdown()
    {
        if (lodDetailDropdown == null) return;

        lodDetailDropdown.ClearOptions();
        for (int i = 0; i < SettingsMath.LodDetailNames.Length; i++)
        {
            lodDetailDropdown.options.Add(new TMP_Dropdown.OptionData(SettingsMath.LodDetailNames[i]));
        }

        lodDetailDropdown.SetValueWithoutNotify(GameSettings.LodDetail);
        lodDetailDropdown.RefreshShownValue();
    }

    // Initialize FPS limit slider with discrete values
    private void InitializeFPSLimitSlider()
    {
        if (fpsLimitSlider == null) return;

        fpsLimitSlider.minValue = 0;
        fpsLimitSlider.maxValue = SettingsMath.FpsLimits.Length - 1;
        fpsLimitSlider.wholeNumbers = true;
        fpsLimitSlider.SetValueWithoutNotify(GameSettings.FpsLimitIndex);
    }

    // Render scale: steps of 5% from 50% to 150%
    private void InitializeRenderScaleSlider()
    {
        if (renderScaleSlider == null) return;

        renderScaleSlider.minValue = 0;
        renderScaleSlider.maxValue = SettingsMath.RenderScaleSteps;
        renderScaleSlider.wholeNumbers = true;
        renderScaleSlider.SetValueWithoutNotify(SettingsMath.RenderScaleToStep(GameSettings.RenderScale));
        UpdatePercentText(renderScaleText, GameSettings.RenderScale);
    }

    // UI scale: steps of 5% from 70% to 150%, applied when the slider is let go (the window resizes with it)
    private void InitializeUiScaleSlider()
    {
        if (uiScaleSlider == null) return;

        uiScaleSlider.minValue = 0;
        uiScaleSlider.maxValue = SettingsMath.UiScaleSteps;
        uiScaleSlider.wholeNumbers = true;
        uiScaleSlider.SetValueWithoutNotify(SettingsMath.UiScaleToStep(ResponsiveUI.Scale));
        UpdatePercentText(uiScaleText, ResponsiveUI.Scale);
        if (!uiScaleSlider.TryGetComponent(out UISliderCommit commit))
            commit = uiScaleSlider.gameObject.AddComponent<UISliderCommit>();
        commit.Committed -= SetUIScale;
        commit.Committed += SetUIScale;
        if (reduceMotionToggle != null) reduceMotionToggle.SetIsOnWithoutNotify(GameSettings.ReduceMotion);
    }

    // Wire up all UI element event listeners
    private void SetupUIListeners()
    {
        // Audio sliders
        if (masterVolumeSlider != null)
            masterVolumeSlider.onValueChanged.AddListener(SetMasterVolume);
        if (musicVolumeSlider != null)
            musicVolumeSlider.onValueChanged.AddListener(SetMusicVolume);
        if (sfxVolumeSlider != null)
            sfxVolumeSlider.onValueChanged.AddListener(SetSFXVolume);
        if (ambientVolumeSlider != null)
            ambientVolumeSlider.onValueChanged.AddListener(SetAmbientVolume);
        if (voiceVolumeSlider != null)
            voiceVolumeSlider.onValueChanged.AddListener(SetVoiceVolume);

        // Interface
        if (uiScaleSlider != null)
            uiScaleSlider.onValueChanged.AddListener(PreviewUIScale);
        if (resetInterfaceButton != null)
            resetInterfaceButton.onClick.AddListener(ResetInterfaceSettings);
        if (reduceMotionToggle != null)
            reduceMotionToggle.onValueChanged.AddListener(SetReduceMotion);

        // Graphics controls
        if (brightnessSlider != null)
            brightnessSlider.onValueChanged.AddListener(SetBrightness);
        if (qualityDropdown != null)
            qualityDropdown.onValueChanged.AddListener(SetQuality);
        if (resolutionDropdown != null)
            resolutionDropdown.onValueChanged.AddListener(SetResolution);
        if (fullscreenToggle != null)
            fullscreenToggle.onValueChanged.AddListener(SetFullscreen);
        if (vsyncToggle != null)
            vsyncToggle.onValueChanged.AddListener(SetVSync);

        // New Graphics controls
        if (fpsLimitSlider != null)
            fpsLimitSlider.onValueChanged.AddListener(SetFPSLimit);
        if (showFpsToggle != null)
            showFpsToggle.onValueChanged.AddListener(SetShowFPS);
        if (renderDistanceSlider != null)
            renderDistanceSlider.onValueChanged.AddListener(SetRenderDistance);
        if (motionBlurToggle != null)
            motionBlurToggle.onValueChanged.AddListener(SetMotionBlur);
        if (antiAliasingToggle != null)
            antiAliasingToggle.onValueChanged.AddListener(SetAntiAliasing);
        if (shadowQualityDropdown != null)
            shadowQualityDropdown.onValueChanged.AddListener(SetShadowQuality);
        if (lodDetailDropdown != null)
            lodDetailDropdown.onValueChanged.AddListener(SetLodDetail);
        if (waterQualityDropdown != null)
            waterQualityDropdown.onValueChanged.AddListener(SetWaterQuality);
        if (waterWavesDropdown != null)
            waterWavesDropdown.onValueChanged.AddListener(SetWaterWaves);
        if (grassQualityDropdown != null)
            grassQualityDropdown.onValueChanged.AddListener(SetGrassQuality);
        if (leafQualityDropdown != null)
            leafQualityDropdown.onValueChanged.AddListener(SetLeafQuality);
        if (windDropdown != null)
            windDropdown.onValueChanged.AddListener(SetWind);
        if (weatherQualityDropdown != null)
            weatherQualityDropdown.onValueChanged.AddListener(SetWeatherQuality);
        if (renderScaleSlider != null)
            renderScaleSlider.onValueChanged.AddListener(SetRenderScale);
        if (occlusionCullingToggle != null)
            occlusionCullingToggle.onValueChanged.AddListener(SetOcclusionCulling);

        // Control settings
        if (mouseSensitivitySlider != null)
            mouseSensitivitySlider.onValueChanged.AddListener(SetMouseSensitivity);
        if (invertMouseToggle != null)
            invertMouseToggle.onValueChanged.AddListener(SetInvertMouse);
        if (resetControlsButton != null)
            resetControlsButton.onClick.AddListener(ResetControls);
    }

    // Clean up event listeners to prevent memory leaks
    private void RemoveAllListeners()
    {
        if (masterVolumeSlider != null) masterVolumeSlider.onValueChanged.RemoveAllListeners();
        if (musicVolumeSlider != null) musicVolumeSlider.onValueChanged.RemoveAllListeners();
        if (sfxVolumeSlider != null) sfxVolumeSlider.onValueChanged.RemoveAllListeners();
        if (ambientVolumeSlider != null) ambientVolumeSlider.onValueChanged.RemoveAllListeners();
        if (voiceVolumeSlider != null) voiceVolumeSlider.onValueChanged.RemoveAllListeners();
        if (uiScaleSlider != null)
        {
            uiScaleSlider.onValueChanged.RemoveListener(PreviewUIScale);
            if (uiScaleSlider.TryGetComponent(out UISliderCommit commit)) commit.Committed -= SetUIScale;
        }
        if (resetInterfaceButton != null) resetInterfaceButton.onClick.RemoveAllListeners();
        if (reduceMotionToggle != null) reduceMotionToggle.onValueChanged.RemoveAllListeners();
        if (lodDetailDropdown != null) lodDetailDropdown.onValueChanged.RemoveAllListeners();
        if (waterQualityDropdown != null) waterQualityDropdown.onValueChanged.RemoveAllListeners();
        if (waterWavesDropdown != null) waterWavesDropdown.onValueChanged.RemoveAllListeners();
        if (grassQualityDropdown != null) grassQualityDropdown.onValueChanged.RemoveAllListeners();
        if (leafQualityDropdown != null) leafQualityDropdown.onValueChanged.RemoveAllListeners();
        if (windDropdown != null) windDropdown.onValueChanged.RemoveAllListeners();
        if (weatherQualityDropdown != null) weatherQualityDropdown.onValueChanged.RemoveAllListeners();
        if (renderScaleSlider != null) renderScaleSlider.onValueChanged.RemoveAllListeners();
        if (occlusionCullingToggle != null) occlusionCullingToggle.onValueChanged.RemoveAllListeners();
        if (brightnessSlider != null) brightnessSlider.onValueChanged.RemoveAllListeners();
        if (mouseSensitivitySlider != null) mouseSensitivitySlider.onValueChanged.RemoveAllListeners();
        if (qualityDropdown != null) qualityDropdown.onValueChanged.RemoveAllListeners();
        if (resolutionDropdown != null) resolutionDropdown.onValueChanged.RemoveAllListeners();
        if (fullscreenToggle != null) fullscreenToggle.onValueChanged.RemoveAllListeners();
        if (vsyncToggle != null) vsyncToggle.onValueChanged.RemoveAllListeners();
        if (invertMouseToggle != null) invertMouseToggle.onValueChanged.RemoveAllListeners();
        if (resetControlsButton != null) resetControlsButton.onClick.RemoveAllListeners();

        // New Graphics listeners cleanup
        if (fpsLimitSlider != null) fpsLimitSlider.onValueChanged.RemoveAllListeners();
        if (showFpsToggle != null) showFpsToggle.onValueChanged.RemoveAllListeners();
        if (renderDistanceSlider != null) renderDistanceSlider.onValueChanged.RemoveAllListeners();
        if (motionBlurToggle != null) motionBlurToggle.onValueChanged.RemoveAllListeners();
        if (antiAliasingToggle != null) antiAliasingToggle.onValueChanged.RemoveAllListeners();
        if (shadowQualityDropdown != null) shadowQualityDropdown.onValueChanged.RemoveAllListeners();
    }

    // Find and cache the player controller for performance optimization
    private void CachePlayerController()
    {
        cachedPlayerController = FindPlayerController();
    }

    // Settings Loading Methods
    private void LoadSettings()
    {
        LoadAudioSettings();
        LoadGraphicsSettings();
        LoadControlSettings();
    }

    private void LoadAudioSettings()
    {
        if (SoundManager.Instance != null)
        {
            // Load from SoundManager
            if (masterVolumeSlider != null)
            {
                float volume = SoundManager.Instance.GetMasterVolume();
                masterVolumeSlider.value = volume;
                UpdateVolumeText(masterVolumeText, volume);
            }

            if (musicVolumeSlider != null)
            {
                float volume = SoundManager.Instance.GetMusicVolume();
                musicVolumeSlider.value = volume;
                UpdateVolumeText(musicVolumeText, volume);
            }

            if (sfxVolumeSlider != null)
            {
                float volume = SoundManager.Instance.GetSFXVolume();
                sfxVolumeSlider.value = volume;
                UpdateVolumeText(sfxVolumeText, volume);
            }
        }
        else
        {
            // Fallback to original loading method
            LoadVolumeSlider(masterVolumeSlider, MASTER_VOLUME_KEY, DefaultSettings.Volume, SetMasterVolume);
            LoadVolumeSlider(musicVolumeSlider, MUSIC_VOLUME_KEY, DefaultSettings.Volume, SetMusicVolume);
            LoadVolumeSlider(sfxVolumeSlider, SFX_VOLUME_KEY, DefaultSettings.Volume, SetSFXVolume);
        }

        // Ambient and voice: shown as they are now (saved, or the SoundManager's defaults); loading changes nothing.
        ShowVolume(ambientVolumeSlider, ambientVolumeText,
            SoundManager.Instance != null ? SoundManager.Instance.GetAmbientVolume() : GameAudio.GetVolume(AudioBus.Ambient));
        ShowVolume(voiceVolumeSlider, voiceVolumeText,
            SoundManager.Instance != null ? SoundManager.Instance.GetVoiceVolume() : GameAudio.GetVolume(AudioBus.Voice));
    }

    private void ShowVolume(Slider slider, TextMeshProUGUI text, float volume)
    {
        if (slider == null) return;
        slider.SetValueWithoutNotify(volume);
        UpdateVolumeText(text, volume);
    }



    // Generic method to load volume settings and apply them consistently
    private void LoadVolumeSlider(Slider slider, string key, float defaultValue, System.Action<float> setter)
    {
        if (slider == null) return;

        float volume = PlayerPrefs.GetFloat(key, defaultValue);
        slider.value = volume;
        setter(volume);
    }

    private void LoadGraphicsSettings()
    {
        // Load existing graphics settings
        if (fullscreenToggle != null)
        {
            bool isFullscreen = PlayerPrefs.GetInt(FULLSCREEN_KEY, DefaultSettings.Fullscreen ? 1 : 0) == 1;
            fullscreenToggle.isOn = isFullscreen;
            Screen.fullScreen = isFullscreen;
        }

        // Everything below was applied when the game started (GameSettings): the controls only show it.
        if (vsyncToggle != null)
            vsyncToggle.SetIsOnWithoutNotify(GameSettings.VSync);

        if (brightnessSlider != null)
        {
            brightnessSlider.SetValueWithoutNotify(GameSettings.Brightness);
            UpdatePercentText(brightnessText, GameSettings.Brightness);
        }

        if (qualityDropdown != null)
        {
            qualityDropdown.SetValueWithoutNotify(QualitySettings.GetQualityLevel());
            qualityDropdown.RefreshShownValue();
        }

        int savedResolutionIndex = PlayerPrefs.GetInt(RESOLUTION_INDEX_KEY, -1);
        if (savedResolutionIndex >= 0 && savedResolutionIndex < availableResolutions.Length)
        {
            var resolution = availableResolutions[savedResolutionIndex];
            Screen.SetResolution(resolution.width, resolution.height, Screen.fullScreen);
            if (resolutionDropdown != null)
            {
                resolutionDropdown.value = savedResolutionIndex;
            }
        }

        // Load new graphics settings
        LoadNewGraphicsSettings();
    }

    private void LoadNewGraphicsSettings()
    {
        // Load FPS limit
        if (fpsLimitSlider != null)
        {
            fpsLimitSlider.SetValueWithoutNotify(GameSettings.FpsLimitIndex);
            if (fpsLimitText != null) fpsLimitText.text = SettingsMath.FpsLimitText(GameSettings.FpsLimitIndex);
        }

        // Load show FPS setting
        if (showFpsToggle != null)
        {
            bool showFpsEnabled = PlayerPrefs.GetInt(SHOW_FPS_KEY, DefaultSettings.ShowFPS ? 1 : 0) == 1;
            showFpsToggle.isOn = showFpsEnabled;
            SetShowFPS(showFpsEnabled);
        }

        ShowGraphicsValues();
    }

    /// <summary>The graphics controls show GameSettings' current values (nothing is applied again).</summary>
    private void ShowGraphicsValues()
    {
        if (renderDistanceSlider != null)
        {
            renderDistanceSlider.SetValueWithoutNotify(GameSettings.ViewDistance);
            if (renderDistanceText != null) renderDistanceText.text = $"{Mathf.RoundToInt(GameSettings.ViewDistance)}m";
        }
        if (motionBlurToggle != null) motionBlurToggle.SetIsOnWithoutNotify(GameSettings.MotionBlur);
        if (antiAliasingToggle != null) antiAliasingToggle.SetIsOnWithoutNotify(GameSettings.AntiAliasing);
        if (shadowQualityDropdown != null)
        {
            shadowQualityDropdown.SetValueWithoutNotify(GameSettings.ShadowQuality);
            shadowQualityDropdown.RefreshShownValue();
        }
        if (lodDetailDropdown != null)
        {
            lodDetailDropdown.SetValueWithoutNotify(GameSettings.LodDetail);
            lodDetailDropdown.RefreshShownValue();
        }
        ShowDropdownValue(waterQualityDropdown, GameSettings.WaterQuality);
        ShowDropdownValue(waterWavesDropdown, GameSettings.WaterWaves);
        ShowDropdownValue(grassQualityDropdown, GameSettings.GrassQuality);
        ShowDropdownValue(leafQualityDropdown, GameSettings.LeafQuality);
        ShowDropdownValue(windDropdown, GameSettings.Wind);
        ShowDropdownValue(weatherQualityDropdown, GameSettings.WeatherQuality);
        if (renderScaleSlider != null)
        {
            renderScaleSlider.SetValueWithoutNotify(SettingsMath.RenderScaleToStep(GameSettings.RenderScale));
            UpdatePercentText(renderScaleText, GameSettings.RenderScale);
        }
        if (occlusionCullingToggle != null) occlusionCullingToggle.SetIsOnWithoutNotify(GameSettings.OcclusionCulling);
        if (fpsLimitSlider != null)
        {
            fpsLimitSlider.SetValueWithoutNotify(GameSettings.FpsLimitIndex);
            if (fpsLimitText != null) fpsLimitText.text = SettingsMath.FpsLimitText(GameSettings.FpsLimitIndex);
        }
        if (vsyncToggle != null) vsyncToggle.SetIsOnWithoutNotify(GameSettings.VSync);
        if (brightnessSlider != null)
        {
            brightnessSlider.SetValueWithoutNotify(GameSettings.Brightness);
            UpdatePercentText(brightnessText, GameSettings.Brightness);
        }
    }

    private void LoadControlSettings()
    {
        // Load mouse sensitivity
        if (mouseSensitivitySlider != null)
        {
            float sensitivity = PlayerPrefs.GetFloat(MOUSE_SENSITIVITY_KEY, DefaultSettings.MouseSensitivity);
            mouseSensitivitySlider.value = sensitivity;
            SetMouseSensitivity(sensitivity);
        }

        // Load invert mouse setting
        if (invertMouseToggle != null)
        {
            bool invertMouse = PlayerPrefs.GetInt(INVERT_MOUSE_KEY, DefaultSettings.InvertMouse ? 1 : 0) == 1;
            invertMouseToggle.isOn = invertMouse;
            UpdatePlayerControllerSetting(INVERT_MOUSE_KEY.ToLower(), invertMouse);
        }
    }

    // Audio Setting Methods
    public void SetMasterVolume(float volume)
    {
        if (!ValidateVolumeSlider(masterVolumeSlider, volume)) return;

        // Update SoundManager if available
        if (SoundManager.Instance != null)
        {
            SoundManager.Instance.SetMasterVolume(volume);
        }
        else
        {
            // Fallback to original method if SoundManager not available
            SetAudioMixerVolume(MASTER_VOLUME_PARAM, volume);
            PlayerPrefs.SetFloat(MASTER_VOLUME_KEY, volume);
        }

        UpdateVolumeText(masterVolumeText, volume);
        PlayButtonSoundIfInitialized();
    }


    public void SetMusicVolume(float volume)
    {
        if (!ValidateVolumeSlider(musicVolumeSlider, volume)) return;

        // Update SoundManager if available
        if (SoundManager.Instance != null)
        {
            SoundManager.Instance.SetMusicVolume(volume);
        }
        else
        {
            // Fallback to original method
            SetAudioMixerVolume(MUSIC_VOLUME_PARAM, volume);
            PlayerPrefs.SetFloat(MUSIC_VOLUME_KEY, volume);
        }

        UpdateVolumeText(musicVolumeText, volume);
        PlayButtonSoundIfInitialized();
    }

    public void SetSFXVolume(float volume)
    {
        if (!ValidateVolumeSlider(sfxVolumeSlider, volume)) return;

        // Update SoundManager if available
        if (SoundManager.Instance != null)
        {
            SoundManager.Instance.SetSFXVolume(volume);
        }
        else
        {
            // Fallback to original method
            SetAudioMixerVolume(SFX_VOLUME_PARAM, volume);
            PlayerPrefs.SetFloat(SFX_VOLUME_KEY, volume);
        }

        UpdateVolumeText(sfxVolumeText, volume);
        PlayButtonSoundIfInitialized();
    }

    public void SetAmbientVolume(float volume)
    {
        if (!ValidateVolumeSlider(ambientVolumeSlider, volume)) return;

        if (SoundManager.Instance != null)
        {
            SoundManager.Instance.SetAmbientVolume(volume);
        }
        else
        {
            SetAudioMixerVolume(AMBIENT_VOLUME_PARAM, volume);
            PlayerPrefs.SetFloat(AMBIENT_VOLUME_KEY, volume);
        }

        UpdateVolumeText(ambientVolumeText, volume);
        PlayButtonSoundIfInitialized();
    }

    public void SetVoiceVolume(float volume)
    {
        if (!ValidateVolumeSlider(voiceVolumeSlider, volume)) return;

        if (SoundManager.Instance != null)
        {
            SoundManager.Instance.SetVoiceVolume(volume);
        }
        else
        {
            SetAudioMixerVolume(VOICE_VOLUME_PARAM, volume);
            PlayerPrefs.SetFloat(VOICE_VOLUME_KEY, volume);
        }

        UpdateVolumeText(voiceVolumeText, volume);
        PlayButtonSoundIfInitialized();
    }

    private bool ValidateVolumeSlider(Slider slider, float volume)
    {
        return slider != null && volume >= 0f && volume <= 1f;
    }

    // Convert linear volume (0-1) to logarithmic decibel scale for AudioMixer
    private void SetAudioMixerVolume(string parameter, float volume)
    {
        bool handledByMixer = false;
        // Not "?.": an unassigned serialized field is a Unity fake-null object that "?." does not catch.
        if (masterMixer != null && masterMixer.audioMixer != null)
        {
            // Silence is -80 dB (the mixer's floor) rather than minus infinity.
            float dbValue = SettingsMath.LinearToDecibels(volume);
            // False when the mixer has no exposed parameter of this name.
            handledByMixer = masterMixer.audioMixer.SetFloat(parameter, dbValue);
        }
        // The sounds follow the slider either way: GameAudio scales them itself when no mixer does.
        AudioBus bus = parameter == MUSIC_VOLUME_PARAM ? AudioBus.Music
            : parameter == SFX_VOLUME_PARAM ? AudioBus.SFX
            : parameter == AMBIENT_VOLUME_PARAM ? AudioBus.Ambient
            : parameter == VOICE_VOLUME_PARAM ? AudioBus.Voice
            : AudioBus.Master;
        GameAudio.SetVolume(bus, volume, handledByMixer);
    }

    // Update volume percentage display text
    private void UpdateVolumeText(TextMeshProUGUI volumeText, float volume)
    {
        UpdatePercentText(volumeText, volume);
    }

    private static void UpdatePercentText(TextMeshProUGUI text, float value)
    {
        if (text != null)
        {
            text.text = SettingsMath.Percent(value);
        }
    }

    // Graphics Setting Methods (Existing)
    public void SetQuality(int qualityIndex)
    {
        if (qualityIndex < 0 || qualityIndex >= QualitySettings.names.Length) return;

        GameSettings.SetQualityLevel(qualityIndex);
        PlayButtonSoundIfInitialized();
    }

    public void SetResolution(int resolutionIndex)
    {
        if (availableResolutions == null || resolutionIndex < 0 || resolutionIndex >= availableResolutions.Length)
            return;

        Resolution resolution = availableResolutions[resolutionIndex];
        Screen.SetResolution(resolution.width, resolution.height, Screen.fullScreen);
        PlayerPrefs.SetInt(RESOLUTION_INDEX_KEY, resolutionIndex);
        PlayButtonSoundIfInitialized();
    }

    public void SetFullscreen(bool isFullscreen)
    {
        Screen.fullScreen = isFullscreen;
        PlayerPrefs.SetInt(FULLSCREEN_KEY, isFullscreen ? 1 : 0);
        PlayButtonSoundIfInitialized();
    }

    public void SetVSync(bool vsync)
    {
        GameSettings.SetVSync(vsync);
        PlayButtonSoundIfInitialized();
    }

    public void SetBrightness(float brightness)
    {
        if (brightnessSlider != null && (brightness < brightnessSlider.minValue || brightness > brightnessSlider.maxValue))
            return;

        // Update brightness percentage display
        UpdatePercentText(brightnessText, brightness);

        // A factor on each scene's own ambient light.
        GameSettings.SetBrightness(brightness);
        PlayButtonSoundIfInitialized();
    }

    // New Graphics Setting Methods
    public void SetFPSLimit(float sliderValue)
    {
        int fpsLimitIndex = Mathf.RoundToInt(sliderValue);
        if (fpsLimitIndex < 0 || fpsLimitIndex >= SettingsMath.FpsLimits.Length) return;

        GameSettings.SetFpsLimit(fpsLimitIndex);
        if (fpsLimitText != null)
            fpsLimitText.text = SettingsMath.FpsLimitText(fpsLimitIndex);
        PlayButtonSoundIfInitialized();
    }

    public void SetShowFPS(bool showFpsEnabled)
    {
        showFps = showFpsEnabled;

        if (fpsCounterObject != null)
        {
            fpsCounterObject.SetActive(showFpsEnabled);

            // Cache the text component when enabling for the first time
            if (showFpsEnabled && fpsCounterText == null)
            {
                fpsCounterText = fpsCounterObject.GetComponent<TextMeshProUGUI>();
            }
        }

        PlayerPrefs.SetInt(SHOW_FPS_KEY, showFpsEnabled ? 1 : 0);
        PlayButtonSoundIfInitialized();
    }
    public void SetRenderDistance(float distance)
    {
        if (renderDistanceSlider != null &&
            (distance < renderDistanceSlider.minValue || distance > renderDistanceSlider.maxValue))
            return;

        // Every main camera, also ones spawned later (the player's own camera).
        GameSettings.SetViewDistance(distance);

        // Update display text
        if (renderDistanceText != null)
        {
            renderDistanceText.text = $"{Mathf.RoundToInt(GameSettings.ViewDistance)}m";
        }

        PlayButtonSoundIfInitialized();
    }

    public void SetMotionBlur(bool enabled)
    {
        // Off: a global Volume override turns the render pipeline's motion blur down to nothing.
        GameSettings.SetMotionBlur(enabled);
        PlayButtonSoundIfInitialized();
    }

    public void SetAntiAliasing(bool enabled)
    {
        // MSAA of the render pipeline asset and the main camera's post-process anti-aliasing.
        GameSettings.SetAntiAliasing(enabled);
        PlayButtonSoundIfInitialized();
    }

    public void SetShadowQuality(int qualityIndex)
    {
        if (qualityIndex < 0 || qualityIndex >= SettingsMath.ShadowNames.Length) return;

        // Off: the main camera renders no shadows. Low: half the render pipeline's shadow distance. High: as made.
        GameSettings.SetShadowQuality(qualityIndex);
        PlayButtonSoundIfInitialized();
    }

    public void SetWaterQuality(int index)
    {
        if (index < 0 || index >= SettingsMath.NatureQualityNames.Length) return;

        GameSettings.SetWaterQuality(index);
        PlayButtonSoundIfInitialized();
    }

    public void SetWaterWaves(int index)
    {
        if (index < 0 || index >= SettingsMath.WaterWavesNames.Length) return;

        GameSettings.SetWaterWaves(index);
        PlayButtonSoundIfInitialized();
    }

    public void SetGrassQuality(int index)
    {
        if (index < 0 || index >= SettingsMath.NatureQualityNames.Length) return;

        GameSettings.SetGrassQuality(index);
        PlayButtonSoundIfInitialized();
    }

    public void SetLeafQuality(int index)
    {
        if (index < 0 || index >= SettingsMath.NatureQualityNames.Length) return;

        GameSettings.SetLeafQuality(index);
        PlayButtonSoundIfInitialized();
    }

    public void SetWind(int index)
    {
        if (index < 0 || index >= SettingsMath.WindNames.Length) return;

        GameSettings.SetWind(index);
        PlayButtonSoundIfInitialized();
    }

    public void SetWeatherQuality(int index)
    {
        if (index < 0 || index >= SettingsMath.NatureQualityNames.Length) return;

        GameSettings.SetWeatherQuality(index);
        PlayButtonSoundIfInitialized();
    }

    public void SetLodDetail(int detail)
    {
        if (detail < 0 || detail >= SettingsMath.LodDetailNames.Length) return;

        GameSettings.SetLodDetail(detail);
        PlayButtonSoundIfInitialized();
    }

    public void SetRenderScale(float sliderValue)
    {
        float scale = SettingsMath.RenderScaleFromStep(Mathf.RoundToInt(sliderValue));
        GameSettings.SetRenderScale(scale);
        UpdatePercentText(renderScaleText, scale);
        PlaySliderSoundIfInitialized();
    }

    public void SetOcclusionCulling(bool enabled)
    {
        GameSettings.SetOcclusionCulling(enabled);
        PlayButtonSoundIfInitialized();
    }

    // Interface Setting Methods
    /// <summary>While the UI scale slider moves: only the label follows (the scale is applied when it is let go).</summary>
    public void PreviewUIScale(float sliderValue)
    {
        UpdatePercentText(uiScaleText, SettingsMath.UiScaleFromStep(Mathf.RoundToInt(sliderValue)));
    }

    /// <summary>Applies and saves the UI scale of a slider step (every menu and the HUD resize at once).</summary>
    public void SetUIScale(float sliderValue)
    {
        float scale = SettingsMath.UiScaleFromStep(Mathf.RoundToInt(sliderValue));
        ResponsiveUI.SetScale(scale);
        UpdatePercentText(uiScaleText, ResponsiveUI.Scale);
        PlaySliderSoundIfInitialized();
    }

    public void SetReduceMotion(bool on)
    {
        // The view's motion from the character's eyes and body at about a third (never none).
        GameSettings.SetReduceMotion(on);
        PlayButtonSoundIfInitialized();
    }

    public void ResetInterfaceSettings()
    {
        ResponsiveUI.SetScale(1f);
        if (uiScaleSlider != null) uiScaleSlider.SetValueWithoutNotify(SettingsMath.UiScaleToStep(1f));
        UpdatePercentText(uiScaleText, 1f);
        PlayButtonSoundIfInitialized();
    }

    // FPS Counter Update
    private void UpdateFPSCounter()
    {
        deltaTime += (Time.unscaledDeltaTime - deltaTime) * 0.1f;

        // Use direct reference if available, otherwise try to find it
        TextMeshProUGUI fpsText = fpsCounterText;
        if (fpsText == null && fpsCounterObject != null)
        {
            fpsText = fpsCounterObject.GetComponent<TextMeshProUGUI>();
        }

        if (fpsText != null)
        {
            float fps = 1.0f / deltaTime;
            fpsText.text = $"FPS: {Mathf.Ceil(fps)}";
        }
    }

    // Control Setting Methods
    public void SetMouseSensitivity(float sensitivity)
    {
        if (mouseSensitivitySlider != null &&
            (sensitivity < mouseSensitivitySlider.minValue || sensitivity > mouseSensitivitySlider.maxValue))
            return;

        if (mouseSensitivityText != null)
        {
            mouseSensitivityText.text = sensitivity.ToString("F1");
        }

        PlayerPrefs.SetFloat(MOUSE_SENSITIVITY_KEY, sensitivity);
        LookSettings.Sensitivity = sensitivity; // read by the player camera
        UpdatePlayerControllerSetting("mouseSensitivity", sensitivity);
        PlayButtonSoundIfInitialized();
    }

    public void SetInvertMouse(bool invert)
    {
        PlayerPrefs.SetInt(INVERT_MOUSE_KEY, invert ? 1 : 0);
        LookSettings.InvertY = invert; // read by the player camera
        UpdatePlayerControllerSetting("invertMouse", invert);
        PlayButtonSoundIfInitialized();
    }

    public void ResetControls()
    {
        // Reset mouse sensitivity
        if (mouseSensitivitySlider != null)
        {
            mouseSensitivitySlider.value = DefaultSettings.MouseSensitivity;
            SetMouseSensitivity(DefaultSettings.MouseSensitivity);
        }

        // Reset invert mouse
        if (invertMouseToggle != null)
        {
            invertMouseToggle.isOn = DefaultSettings.InvertMouse;
            SetInvertMouse(DefaultSettings.InvertMouse);
        }

        PlayButtonSoundIfInitialized();
    }

    // Player Controller Integration Methods
    // Attempt to find the player controller using common naming conventions
    private MonoBehaviour FindPlayerController()
    {
        string[] commonControllerNames = { "PlayerController", "FirstPersonController", "FPSController", "MouseLook" };

        foreach (string controllerName in commonControllerNames)
        {
            var controller = FindAnyObjectByType<MonoBehaviour>();
            if (controller != null && controller.GetType().Name.Contains(controllerName))
            {
                return controller;
            }
        }

        return FindAnyObjectByType<MonoBehaviour>();
    }

    // Use reflection to dynamically update player controller settings
    private void UpdatePlayerControllerSetting(string fieldName, object value)
    {
        if (cachedPlayerController == null) return;

        try
        {
            Type controllerType = cachedPlayerController.GetType();
            FieldInfo field = controllerType.GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            if (field != null && field.FieldType == value.GetType())
            {
                field.SetValue(cachedPlayerController, value);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"Failed to update player controller setting '{fieldName}': {ex.Message}");
        }
    }

    // Panel Navigation Methods
    public void ShowSettingsPanel()
    {
        SetPanelActive(mainMenuPanel, false);
        SetPanelActive(settingsPanel, true);
        ShowMainSettingsContent();
        PlayButtonSoundIfInitialized();
    }

    public void ShowAudioPanel()
    {
        ShowSubPanel(audioPanel);
    }

    public void ShowGraphicsPanel()
    {
        ShowSubPanel(graphicsPanel);
    }

    public void ShowControlsPanel()
    {
        ShowSubPanel(controlsPanel);
    }

    public void ShowKeyBindingsPanel()
    {
        ShowSubPanel(keyBindingsPanel);
    }

    public void ShowCharacterPanel()
    {
        ShowSubPanel(characterPanel);
    }

    public void ShowInterfacePanel()
    {
        ShowSubPanel(interfacePanel);
    }

    /// <summary>Opens the settings straight on the character page (the pause menu's Character button).</summary>
    public void OpenCharacterSheet()
    {
        ShowSettingsPanel();
        ShowSubPanel(characterPanel);
    }

    /// <summary>True while the settings window is open.</summary>
    public bool IsSettingsOpen => settingsPanel != null && settingsPanel.activeInHierarchy;

    /// <summary>
    /// The pause key pressed in the settings: a page goes back to the settings list, the list goes back to the pause
    /// menu. Returns false when the settings are not open (the pause menu then resumes the game).
    /// </summary>
    public bool HandleBack()
    {
        if (!IsSettingsOpen)
            return false;
        bool onPage = (audioPanel != null && audioPanel.activeSelf) || (graphicsPanel != null && graphicsPanel.activeSelf) ||
                      (controlsPanel != null && controlsPanel.activeSelf) || (keyBindingsPanel != null && keyBindingsPanel.activeSelf) ||
                      (characterPanel != null && characterPanel.activeSelf) || (interfacePanel != null && interfacePanel.activeSelf);
        if (onPage && settingsMainContent != null)
            BackToSettings();
        else
            BackToMainMenu();
        return true;
    }

    // Helper method to switch between settings sub-panels
    private void ShowSubPanel(GameObject targetPanel)
    {
        SetPanelActive(settingsMainContent, false);
        SetPanelActive(audioPanel, false);
        SetPanelActive(graphicsPanel, false);
        SetPanelActive(controlsPanel, false);
        SetPanelActive(keyBindingsPanel, false);
        SetPanelActive(characterPanel, false);
        SetPanelActive(interfacePanel, false);
        SetPanelActive(targetPanel, true);
        PlayButtonSoundIfInitialized();
    }

    public void BackToSettings()
    {
        ShowMainSettingsContent();
        PlayButtonSoundIfInitialized();
    }

    public void BackToMainMenu()
    {
        SetPanelActive(settingsPanel, false);
        SetPanelActive(mainMenuPanel, true);
        PlayButtonSoundIfInitialized();
    }

    private void ShowMainSettingsContent()
    {
        SetPanelActive(settingsMainContent, true);
        SetPanelActive(audioPanel, false);
        SetPanelActive(graphicsPanel, false);
        SetPanelActive(controlsPanel, false);
        SetPanelActive(keyBindingsPanel, false);
        SetPanelActive(characterPanel, false);
        SetPanelActive(interfacePanel, false);
    }

    // Utility Methods
    private void SetPanelActive(GameObject panel, bool active)
    {
        if (panel != null) panel.SetActive(active);
    }

    // Only play button sounds after initialization to avoid sounds during setup
    private void PlayButtonSoundIfInitialized()
    {
        if (!isInitialized) return;

        // Use SoundManager if available
        if (SoundManager.Instance != null)
        {
            // Try to play the assigned clip, otherwise use fallback
            if (buttonClickSound != null)
            {
                SoundManager.Instance.PlaySFX(buttonClickSound);
            }
            else
            {
                SoundManager.Instance.PlayUISound("ButtonClick"); // Fallback to named sound
            }
        }
        else
        {
            // Fallback to original method
            PauseMenuManager.Instance?.PlayButtonSound();
        }
    }
    private void PlaySliderSoundIfInitialized()
    {
        if (!isInitialized) return;

        // Use SoundManager if available
        if (SoundManager.Instance != null)
        {
            if (sliderChangeSound != null)
            {
                SoundManager.Instance.PlaySFX(sliderChangeSound, volume: 0.5f); // Quieter for sliders
            }
            else
            {
                SoundManager.Instance.PlayUISound("SliderChange"); // Fallback to named sound
            }
        }
    }
    // Save all settings to PlayerPrefs with error handling
    private void SaveAllSettings()
    {
        try
        {
            PlayerPrefs.Save();
        }
        catch (Exception ex)
        {
            Debug.LogError($"Failed to save settings: {ex.Message}");
        }
    }

    // Public utility methods for external access
    public float GetCurrentMouseSensitivity()
    {
        return PlayerPrefs.GetFloat(MOUSE_SENSITIVITY_KEY, DefaultSettings.MouseSensitivity);
    }

    public bool GetInvertMouseSetting()
    {
        return PlayerPrefs.GetInt(INVERT_MOUSE_KEY, DefaultSettings.InvertMouse ? 1 : 0) == 1;
    }

    // New public getters for the new graphics settings
    public int GetCurrentFPSLimit()
    {
        return SettingsMath.FpsLimit(GameSettings.FpsLimitIndex);
    }

    public bool GetShowFPSSetting()
    {
        return PlayerPrefs.GetInt(SHOW_FPS_KEY, DefaultSettings.ShowFPS ? 1 : 0) == 1;
    }

    public float GetCurrentRenderDistance()
    {
        return GameSettings.ViewDistance;
    }

    public bool GetMotionBlurSetting()
    {
        return GameSettings.MotionBlur;
    }

    public bool GetAntiAliasingSetting()
    {
        return GameSettings.AntiAliasing;
    }

    public int GetShadowQualitySetting()
    {
        return GameSettings.ShadowQuality;
    }

    // Reset all settings to their default values
    public void ResetAllSettings()
    {
        // Audio settings reset
        if (masterVolumeSlider != null) { masterVolumeSlider.value = DefaultSettings.Volume; SetMasterVolume(DefaultSettings.Volume); }
        if (musicVolumeSlider != null) { musicVolumeSlider.value = DefaultSettings.Volume; SetMusicVolume(DefaultSettings.Volume); }
        if (sfxVolumeSlider != null) { sfxVolumeSlider.value = DefaultSettings.Volume; SetSFXVolume(DefaultSettings.Volume); }
        float ambientDefault = SoundManager.Instance != null ? SoundManager.Instance.defaultAmbientVolume : DefaultSettings.AmbientVolume;
        float voiceDefault = SoundManager.Instance != null ? SoundManager.Instance.defaultVoiceVolume : DefaultSettings.VoiceVolume;
        if (ambientVolumeSlider != null) { ambientVolumeSlider.value = ambientDefault; SetAmbientVolume(ambientDefault); }
        if (voiceVolumeSlider != null) { voiceVolumeSlider.value = voiceDefault; SetVoiceVolume(voiceDefault); }

        // Graphics and interface
        ResetGraphicsSettings();
        ResetInterfaceSettings();
        GameSettings.SetReduceMotion(GameSettings.DefaultReduceMotion);
        if (reduceMotionToggle != null) reduceMotionToggle.SetIsOnWithoutNotify(GameSettings.DefaultReduceMotion);

        // Controls reset
        ResetControls();
        PlayButtonSoundIfInitialized();
    }

    // Reset only graphics settings
    public void ResetGraphicsSettings()
    {
        GameSettings.ResetGraphics();
        if (fullscreenToggle != null) { fullscreenToggle.isOn = DefaultSettings.Fullscreen; SetFullscreen(DefaultSettings.Fullscreen); }
        if (showFpsToggle != null) { showFpsToggle.isOn = DefaultSettings.ShowFPS; SetShowFPS(DefaultSettings.ShowFPS); }
        ShowGraphicsValues();

        PlayButtonSoundIfInitialized();
    }
}