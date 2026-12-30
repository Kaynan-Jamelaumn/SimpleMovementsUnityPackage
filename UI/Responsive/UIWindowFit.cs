using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Keeps a window on the screen: when it is bigger than the room left (a large UI scale, a small game window, a
/// phone-shaped screen) it shrinks to fit, down to <see cref="SettingsMath.MinWindowScale"/>, and when part of it
/// is outside the screen's safe area it moves back in (a window taller than the screen keeps its top visible).
/// It only ever shrinks: a window that fits is left at the size and place it was made with, and goes back there
/// once there is room again. Moving or scaling the window from code (dragging it, an opening animation) still
/// works: those become the window's new place and size.
/// <para>Added by <see cref="UITheme.Window"/> and, on canvases that follow <see cref="ResponsiveUI"/>, to any
/// large panel centred on the screen. Only acts in Play Mode.</para>
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("UI/Window Fit")]
[RequireComponent(typeof(RectTransform))]
public sealed class UIWindowFit : MonoBehaviour
{
    /// <summary>Panels at least this big (canvas units) count as windows for <see cref="LooksLikeWindow"/>.</summary>
    public const float MinWindowWidth = 320f;
    public const float MinWindowHeight = 200f;

    [Tooltip("Room kept between the window and the edge of the screen (canvas units).")]
    public float margin = 12f;

    [Tooltip("Shrink the window when it is bigger than the screen.")]
    public bool shrinkToFit = true;

    [Tooltip("Move the window back inside the screen when part of it is outside.")]
    public bool keepInside = true;

    private RectTransform rt;
    private Canvas rootCanvas;
    private RectTransform canvasRt;

    // The window as made (or as other code last placed it), and what this component last wrote.
    private bool hasBase;
    private Vector3 baseScale;
    private Vector2 basePosition;
    private bool wrote;
    private Vector3 writtenScale;
    private Vector2 writtenPosition;

    /// <summary>
    /// A panel that is a window: centred on its parent (both anchors in the middle), at least
    /// <see cref="MinWindowWidth"/> x <see cref="MinWindowHeight"/>, and not placed by a layout group.
    /// </summary>
    public static bool LooksLikeWindow(RectTransform rect)
    {
        if (rect == null || rect.anchorMin != rect.anchorMax || rect.anchorMin != new Vector2(0.5f, 0.5f))
            return false;
        Vector2 size = rect.rect.size;
        if (size.x < MinWindowWidth || size.y < MinWindowHeight)
            return false;
        return !PlacedByLayout(rect);
    }

    /// <summary>A layout group places this panel (its parent has one, and the panel does not opt out of it).</summary>
    private static bool PlacedByLayout(RectTransform rect)
    {
        Transform parent = rect.parent;
        return parent != null && parent.TryGetComponent(out LayoutGroup _)
            && !(rect.TryGetComponent(out LayoutElement element) && element.ignoreLayout);
    }

    private void OnEnable()
    {
        rt = (RectTransform)transform;
        rootCanvas = null;
    }

    private void OnTransformParentChanged()
    {
        rootCanvas = null;
    }

    private void LateUpdate()
    {
        Fit();
    }

    /// <summary>Shrinks and moves the window now so it fits on the screen.</summary>
    public void Fit()
    {
        if (rt == null)
            rt = (RectTransform)transform;
        Transform parent = rt.parent;
        // A layout group decides where its children go: moving or scaling one would fight it.
        if (parent == null || PlacedByLayout(rt))
            return;
        if (rootCanvas == null)
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas == null)
                return;
            rootCanvas = canvas.rootCanvas;
            canvasRt = rootCanvas.transform as RectTransform;
        }
        if (canvasRt == null || rootCanvas.renderMode == RenderMode.WorldSpace)
            return;

        // What the window shows now is its design unless it is exactly what this component wrote last.
        if (!hasBase)
        {
            baseScale = rt.localScale;
            basePosition = rt.anchoredPosition;
            hasBase = true;
        }
        else if (wrote)
        {
            if (rt.localScale != writtenScale) baseScale = rt.localScale;
            if (rt.anchoredPosition != writtenPosition) basePosition = rt.anchoredPosition;
        }

        if (!AvailableArea(out Rect area))
            return;

        // Size of the window at its design scale, in canvas units.
        Vector3 ux = canvasRt.InverseTransformVector(parent.TransformVector(Vector3.right));
        Vector3 uy = canvasRt.InverseTransformVector(parent.TransformVector(Vector3.up));
        Vector2 size = rt.rect.size;
        float width = size.x * Mathf.Abs(baseScale.x) * ux.magnitude;
        float height = size.y * Mathf.Abs(baseScale.y) * uy.magnitude;
        float fit = shrinkToFit ? SettingsMath.FitScale(width, height, area.width, area.height) : 1f;
        Vector3 targetScale = new Vector3(baseScale.x * fit, baseScale.y * fit, baseScale.z);

        Vector2 targetPosition = basePosition;
        if (keepInside && rt.anchorMin == rt.anchorMax && parent is RectTransform parentRt)
        {
            // Where the window's corners land in canvas units at that scale and its design position.
            Rect pr = parentRt.rect;
            Vector2 pivotAt = pr.position + Vector2.Scale(pr.size, rt.anchorMin) + basePosition;
            Vector2 scaled = new Vector2(size.x * targetScale.x, size.y * targetScale.y);
            Vector2 lo = pivotAt - Vector2.Scale(rt.pivot, scaled);
            Vector2 hi = lo + scaled;
            Vector3 a = canvasRt.InverseTransformPoint(parent.TransformPoint(lo));
            Vector3 b = canvasRt.InverseTransformPoint(parent.TransformPoint(hi));
            float dx = SettingsMath.ShiftInside(Mathf.Min(a.x, b.x), Mathf.Max(a.x, b.x), area.xMin, area.xMax, false);
            float dy = SettingsMath.ShiftInside(Mathf.Min(a.y, b.y), Mathf.Max(a.y, b.y), area.yMin, area.yMax, true);
            if (dx != 0f || dy != 0f)
            {
                Vector3 shift = parent.InverseTransformVector(canvasRt.TransformVector(new Vector3(dx, dy, 0f)));
                targetPosition += new Vector2(shift.x, shift.y);
            }
        }

        // Only touch the transform when something changed (a change re-batches the canvas).
        if (rt.localScale != targetScale) rt.localScale = targetScale;
        if (rt.anchoredPosition != targetPosition) rt.anchoredPosition = targetPosition;
        writtenScale = rt.localScale;
        writtenPosition = rt.anchoredPosition;
        wrote = true;
    }

    /// <summary>The screen's safe area (no notch, no rounded corners) inside the canvas, less the margin, in canvas units.</summary>
    private bool AvailableArea(out Rect area)
    {
        Rect canvasRect = canvasRt.rect;
        Rect safe = Screen.safeArea;
        Camera cam = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
        float xMin = canvasRect.xMin, yMin = canvasRect.yMin, xMax = canvasRect.xMax, yMax = canvasRect.yMax;
        if (safe.width > 0f && safe.height > 0f
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRt, safe.min, cam, out Vector2 s0)
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRt, safe.max, cam, out Vector2 s1))
        {
            xMin = Mathf.Max(xMin, Mathf.Min(s0.x, s1.x));
            yMin = Mathf.Max(yMin, Mathf.Min(s0.y, s1.y));
            xMax = Mathf.Min(xMax, Mathf.Max(s0.x, s1.x));
            yMax = Mathf.Min(yMax, Mathf.Max(s0.y, s1.y));
        }
        float m = Mathf.Max(0f, margin);
        area = Rect.MinMaxRect(xMin + m, yMin + m, xMax - m, yMax - m);
        return area.width > 0f && area.height > 0f;
    }
}
