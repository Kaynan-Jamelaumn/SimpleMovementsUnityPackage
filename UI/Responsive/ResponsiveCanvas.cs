using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Makes a root screen-space canvas follow the game's scaling rule (<see cref="ResponsiveUI"/>):
/// <list type="bullet">
/// <item>"Scale With Screen Size" canvases keep their reference size, but always fit all of it on the screen
/// (Screen Match Mode: Expand), then grow or shrink with the player's UI scale;</item>
/// <item>"Constant Pixel Size" canvases (fixed pixels: tiny on a 4K screen, cut off on a small one) become "Scale
/// With Screen Size" with a reference size that looks exactly the same on a 1920x1080 screen;</item>
/// <item>"Constant Physical Size" canvases (made for real-world size) are left as they are.</item>
/// </list>
/// The canvas scaler's own values are remembered: switching to Keep As Made, or removing the component, puts them
/// back. Code that sets the scaler again later is followed (its values become the new design). Large windows centred
/// on the canvas get a <see cref="UIWindowFit"/> so they shrink and stay on the screen when there is not enough room.
/// Only acts in Play Mode, so it never changes a scene while editing.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("UI/Responsive Canvas")]
public sealed class ResponsiveCanvas : MonoBehaviour
{
    public enum Mode
    {
        /// <summary>Follow the scaling rule and the UI scale.</summary>
        Responsive,
        /// <summary>Leave the canvas scaler exactly as it was made.</summary>
        KeepAsMade
    }

    [Tooltip("Responsive: fits the screen and follows the UI scale (Settings ▸ Interface). Keep As Made: the Canvas Scaler is left exactly as set up.")]
    public Mode mode = Mode.Responsive;

    [Tooltip("Large windows centred on this canvas shrink and stay inside the screen when there is not enough room.")]
    public bool fitWindows = true;

    private CanvasScaler scaler;

    // The scaler as it was made (or as other code last set it).
    private bool captured;
    private CanvasScaler.ScaleMode madeMode;
    private Vector2 madeReference;
    private float madeScaleFactor;
    private CanvasScaler.ScreenMatchMode madeMatchMode;
    private float madeMatch;

    // What this component last wrote (to notice when other code changes the scaler).
    private bool wrote;
    private CanvasScaler.ScaleMode wroteMode;
    private Vector2 wroteReference;
    private CanvasScaler.ScreenMatchMode wroteMatchMode;

    private float nextWindowScan;

    private void OnEnable()
    {
        if (!Application.isPlaying)
            return;
        if (!TryGetComponent(out scaler))
        {
            enabled = false;
            return;
        }
        ResponsiveUI.Changed += Apply;
        Apply();
        ScanWindows();
    }

    private void OnDisable()
    {
        ResponsiveUI.Changed -= Apply;
        Restore();
    }

    private void OnTransformChildrenChanged()
    {
        if (Application.isPlaying && isActiveAndEnabled)
            ScanWindows();
    }

    private void LateUpdate()
    {
        if (scaler == null)
            return;
        if (mode != Mode.Responsive)
        {
            Restore();
            return;
        }
        if (!wrote)
        {
            Apply();
        }
        else if (scaler.uiScaleMode != wroteMode || scaler.referenceResolution != wroteReference || scaler.screenMatchMode != wroteMatchMode)
        {
            // Other code set the scaler after us: those values are the design now.
            captured = false;
            Apply();
        }
        if (fitWindows && Time.unscaledTime >= nextWindowScan)
            ScanWindows();
    }

    /// <summary>Applies the scaling rule and the current UI scale to the canvas scaler.</summary>
    public void Apply()
    {
        if (scaler == null || mode != Mode.Responsive || !Application.isPlaying)
            return;
        if (!captured)
            Capture();
        float ui = ResponsiveUI.Scale;
        switch (madeMode)
        {
            case CanvasScaler.ScaleMode.ScaleWithScreenSize:
            {
                SettingsMath.ScaledReference(madeReference.x, madeReference.y, ui, out float w, out float h);
                Write(new Vector2(w, h));
                break;
            }
            case CanvasScaler.ScaleMode.ConstantPixelSize:
            {
                SettingsMath.PixelSizeReference(madeScaleFactor, out float pw, out float ph);
                SettingsMath.ScaledReference(pw, ph, ui, out float w, out float h);
                Write(new Vector2(w, h));
                break;
            }
            default:
                // Constant Physical Size: made for real-world size, left alone.
                wrote = false;
                break;
        }
    }

    private void Capture()
    {
        madeMode = scaler.uiScaleMode;
        madeReference = scaler.referenceResolution;
        madeScaleFactor = scaler.scaleFactor;
        madeMatchMode = scaler.screenMatchMode;
        madeMatch = scaler.matchWidthOrHeight;
        captured = true;
    }

    private void Write(Vector2 reference)
    {
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        scaler.referenceResolution = reference;
        wrote = true;
        wroteMode = scaler.uiScaleMode;
        wroteReference = scaler.referenceResolution;
        wroteMatchMode = scaler.screenMatchMode;
    }

    /// <summary>Puts the canvas scaler back as it was made.</summary>
    private void Restore()
    {
        if (!wrote || !captured || scaler == null)
            return;
        scaler.uiScaleMode = madeMode;
        scaler.referenceResolution = madeReference;
        scaler.scaleFactor = madeScaleFactor;
        scaler.screenMatchMode = madeMatchMode;
        scaler.matchWidthOrHeight = madeMatch;
        wrote = false;
    }

    /// <summary>Gives every window-like panel of this canvas a <see cref="UIWindowFit"/> (once).</summary>
    public void ScanWindows()
    {
        nextWindowScan = Time.unscaledTime + 1f;
        if (!fitWindows)
            return;
        Scan(transform, 0);
    }

    private static void Scan(Transform parent, int depth)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            if (!(parent.GetChild(i) is RectTransform child))
                continue;
            if (UIWindowFit.LooksLikeWindow(child))
            {
                if (!child.TryGetComponent(out UIWindowFit _))
                    child.gameObject.AddComponent<UIWindowFit>();
                continue; // never inside a window
            }
            // Look through full-screen holders (backdrops, roots), not through layouts.
            if (depth < 2 && IsFullScreen(child) && !child.TryGetComponent(out Canvas _))
                Scan(child, depth + 1);
        }
    }

    private static bool IsFullScreen(RectTransform rt) => rt.anchorMin == Vector2.zero && rt.anchorMax == Vector2.one;
}
