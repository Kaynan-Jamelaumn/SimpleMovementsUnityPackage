using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The second picture of double vision: a camera of its own draws what the main camera draws, at half the
/// resolution, and the sight screen lays it over the picture a little to the side. The two images drift apart, hold,
/// and snap back together now and then (more apart the worse the eyes; always apart when very bad), so which enemy is
/// the real one is never quite sure. While they are together the extra camera is off and costs nothing.
/// </summary>
internal sealed class SightGhost
{
    private const int UILayer = 5;

    private readonly RawImage image;
    private Camera cam;
    private RenderTexture texture;
    private float apart;          // 0 together - 1 as far apart as they go
    private int phase;            // 0 together, 1 drifting apart, 2 apart, 3 coming together
    private float phaseEnds;
    private float side = 1f;
    private float nextMatch;

    public SightGhost(RawImage image)
    {
        this.image = image;
    }

    /// <summary>Moves the two pictures on and draws the second one (<paramref name="strength"/> 0-1 = the double vision shown).</summary>
    public void Tick(float strength, float now, float dt, Camera source)
    {
        if (strength < SenseMath.MinBlur || source == null)
        {
            apart = Mathf.MoveTowards(apart, 0f, dt * 3f);
            phase = 0;
            phaseEnds = 0f;
            if (apart <= 0.001f)
            {
                Off();
                return;
            }
        }
        else
        {
            Advance(strength, now, dt);
        }

        float shown = SenseMath.Smooth(apart);
        if (shown < 0.02f || source == null)
        {
            Off();
            return;
        }
        if (!Ensure(source))
        {
            Off();
            return;
        }
        // As far apart as a few percent of the screen; a slow wander while apart; a little higher or lower too.
        float reach = (0.012f + 0.048f * Mathf.Clamp01(strength)) * shown;
        float wander = 1f + 0.15f * Mathf.Sin(now * 0.8f);
        RectTransform rt = image.rectTransform;
        Vector2 size = ((RectTransform)rt.parent).rect.size;
        rt.anchoredPosition = new Vector2(side * reach * wander * size.x, 0.18f * reach * size.y);
        image.color = new Color(1f, 1f, 1f, 0.5f * Mathf.Clamp01(shown * 1.5f));
        if (!image.enabled)
            image.enabled = true;
    }

    private void Advance(float strength, float now, float dt)
    {
        bool always = strength >= 0.85f;
        if (phaseEnds <= 0f)
        {
            phase = always ? 1 : 0;
            phaseEnds = now + (always ? 0f : Lerp(5f, 1f, strength) * Wobble());
        }
        switch (phase)
        {
            case 0: // together
                apart = Mathf.MoveTowards(apart, 0f, dt * 3f);
                if (now >= phaseEnds || always)
                {
                    phase = 1;
                    side = Random.value < 0.5f ? -1f : 1f;
                }
                break;
            case 1: // drifting apart
                apart = Mathf.MoveTowards(apart, 1f, dt / 1.2f);
                if (apart >= 1f)
                {
                    phase = 2;
                    phaseEnds = now + Lerp(1.5f, 6f, strength) * Wobble();
                }
                break;
            case 2: // apart
                if (!always && now >= phaseEnds)
                    phase = 3;
                break;
            default: // snapping back together
                apart = Mathf.MoveTowards(apart, 0f, dt / 0.35f);
                if (apart <= 0f)
                {
                    phase = 0;
                    phaseEnds = now + Lerp(5f, 1f, strength) * Wobble();
                }
                break;
        }
    }

    private static float Wobble() => 0.6f + 0.8f * Random.value;

    private static float Lerp(float a, float b, float t) => a + (b - a) * Mathf.Clamp01(t);

    private bool Ensure(Camera source)
    {
        int w = Mathf.Max(64, Screen.width / 2), h = Mathf.Max(64, Screen.height / 2);
        if (texture != null && (texture.width != w || texture.height != h))
            ReleaseTexture();
        if (texture == null)
        {
            texture = new RenderTexture(w, h, 24, RenderTextureFormat.Default) { name = "Sight Double Vision", hideFlags = HideFlags.DontSave };
            if (!texture.Create())
            {
                ReleaseTexture();
                return false;
            }
        }
        if (cam == null)
        {
            var go = new GameObject("Sight Double Vision Camera") { hideFlags = HideFlags.DontSave };
            Object.DontDestroyOnLoad(go);
            go.tag = "Untagged"; // never taken for the main camera
            cam = go.AddComponent<Camera>();
            cam.enabled = false;
            nextMatch = 0f;
        }
        // The same view as the main camera, minus the interface layer (Screen Space - Camera canvases are not doubled).
        cam.CopyFrom(source);
        cam.cullingMask = source.cullingMask & ~(1 << UILayer);
        cam.targetTexture = texture;
        cam.depth = source.depth - 1f;
        cam.allowMSAA = false;
        if (Time.unscaledTime >= nextMatch)
        {
            nextMatch = Time.unscaledTime + 2f;
            GameSettings.MatchPipelineCamera(source, cam);
        }
        SightCamera.Ghost = cam;
        SightCamera.GhostSource = source;
        SightCamera.Hook();
        if (!cam.enabled)
            cam.enabled = true;
        if (image.texture != texture)
            image.texture = texture;
        return true;
    }

    /// <summary>One picture again; the extra camera stops drawing.</summary>
    public void Off()
    {
        if (cam != null && cam.enabled)
            cam.enabled = false;
        if (image != null && image.enabled)
            image.enabled = false;
    }

    /// <summary>Everything it made is destroyed.</summary>
    public void Destroy()
    {
        Off();
        if (SightCamera.Ghost == cam)
        {
            SightCamera.Ghost = null;
            SightCamera.GhostSource = null;
        }
        if (cam != null)
            Object.Destroy(cam.gameObject);
        cam = null;
        ReleaseTexture();
    }

    private void ReleaseTexture()
    {
        if (texture == null)
            return;
        if (cam != null && cam.targetTexture == texture)
            cam.targetTexture = null;
        if (image != null && image.texture == texture)
            image.texture = null;
        texture.Release();
        Object.Destroy(texture);
        texture = null;
    }
}
