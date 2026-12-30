using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// One scaling rule for every screen-space canvas of the game, and the player's UI scale (Settings ▸ Interface).
/// <para>The rule: every root canvas scales with the screen so that the whole 1920x1080 layout it was made for is
/// always on the screen, whatever its size or shape (ultrawide, 16:10, 4:3, 4K, a small window), then by the UI
/// scale the player picked. Windows bigger than what is left (a large UI scale, a small window) shrink and stay
/// inside the screen's safe area (<see cref="UIWindowFit"/>).</para>
/// <para>Nothing has to be set up: canvases made by the game's UI code get a <see cref="ResponsiveCanvas"/> when
/// they are made, and a small helper adds it to any other screen-space canvas with a Canvas Scaler (scene canvases,
/// prefabs, third-party UI) when a scene loads and every couple of seconds. To keep a canvas exactly as made, add a
/// Responsive Canvas to it yourself and set it to Keep As Made.</para>
/// </summary>
public static class ResponsiveUI
{
    /// <summary>PlayerPrefs key of the UI scale (1 = 100%).</summary>
    public const string PrefKey = "UIScale";

    /// <summary>Seconds between two looks for canvases that do not follow the rule yet.</summary>
    public const float ScanInterval = 2f;

    private static float scale = float.NaN;
    private static Driver driver;

    /// <summary>Raised after the UI scale changed (every responsive canvas re-applies itself).</summary>
    public static event Action Changed;

    /// <summary>The player's UI scale (1 = 100%), saved between sessions.</summary>
    public static float Scale
    {
        get
        {
            if (float.IsNaN(scale))
            {
                float saved = 1f;
                try { saved = PlayerPrefs.GetFloat(PrefKey, 1f); }
                catch (Exception) { /* PlayerPrefs unavailable (a test runner): 100% */ }
                scale = SettingsMath.ClampUiScale(saved);
            }
            return scale;
        }
    }

    /// <summary>Changes and saves the UI scale (clamped to 50%-200%); every responsive canvas follows at once.</summary>
    public static void SetScale(float value)
    {
        float s = SettingsMath.ClampUiScale(value);
        if (Mathf.Approximately(Scale, s))
            return;
        scale = s;
        PlayerPrefs.SetFloat(PrefKey, s);
        Changed?.Invoke();
    }

    /// <summary>
    /// Makes <paramref name="canvas"/> follow the rule when it can (a root, screen-space canvas with a Canvas
    /// Scaler). Returns its <see cref="ResponsiveCanvas"/>, or null when it does not qualify.
    /// </summary>
    public static ResponsiveCanvas Attach(Canvas canvas)
    {
        if (canvas == null || !Qualifies(canvas))
            return null;
        if (canvas.TryGetComponent(out ResponsiveCanvas existing))
            return existing;
        return canvas.gameObject.AddComponent<ResponsiveCanvas>();
    }

    /// <summary>A root canvas drawn on the screen (not in the world) that has a Canvas Scaler.</summary>
    public static bool Qualifies(Canvas canvas)
    {
        if (canvas == null || canvas.renderMode == RenderMode.WorldSpace || !canvas.TryGetComponent(out CanvasScaler _))
            return false;
        // Root only: a nested canvas is scaled by its root. (Works for inactive objects too, unlike isRootCanvas.)
        Transform parent = canvas.transform.parent;
        return parent == null || parent.GetComponentsInParent<Canvas>(true).Length == 0;
    }

    /// <summary>Looks for screen-space canvases that do not follow the rule yet (also called on scene loads).</summary>
    public static void ScanNow()
    {
        CanvasScaler[] scalers = UnityVersionCompat.FindObjectsByType<CanvasScaler>(FindObjectsInactive.Include);
        for (int i = 0; i < scalers.Length; i++)
        {
            CanvasScaler s = scalers[i];
            if (s == null || s.TryGetComponent(out ResponsiveCanvas _))
                continue;
            if (s.TryGetComponent(out Canvas canvas))
                Attach(canvas);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        // Enter Play Mode without a domain reload keeps statics: start clean.
        scale = float.NaN;
        Changed = null;
        driver = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        // A dedicated server (batch mode) has no screen.
        if (Application.isBatchMode || driver != null)
            return;
        var go = new GameObject("Responsive UI");
        UnityEngine.Object.DontDestroyOnLoad(go);
        driver = go.AddComponent<Driver>();
    }

    /// <summary>Scans on scene loads and every <see cref="ScanInterval"/> seconds.</summary>
    private sealed class Driver : MonoBehaviour
    {
        private float next;

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            ScanNow();
            next = Time.unscaledTime + ScanInterval;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ScanNow();
        }

        private void Update()
        {
            if (Time.unscaledTime < next)
                return;
            next = Time.unscaledTime + ScanInterval;
            ScanNow();
        }
    }
}
