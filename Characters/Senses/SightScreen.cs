using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// What the local player's character sees, drawn into the camera's picture and never over the interface. Injuries
/// (<see cref="InjuryScreenEffect"/>) and disabilities (<see cref="DisabilityEffects"/>) hand it what they take from the
/// sight (<see cref="SetSight"/>); it keeps the strongest of each and shows it, easing in and out:
/// <list type="bullet">
/// <item>through the camera (URP post-processing, see <see cref="SightPost"/>): blur far away, up close or everywhere,
/// colours fading to grey, colour blindness, a haze, cataract yellow, nausea green, glare around lights, static, the
/// world bending;</item>
/// <item>by turning the picture while it draws (see <see cref="SightCamera"/>): shaking eyes, a spinning world, a dizzy
/// lean, the jolt of a hiccup or a sneeze (<see cref="Kick"/>) - the aim stays true, the picture moves around it;</item>
/// <item>on a canvas just above the camera's picture (<see cref="ScreenOrder.Sight"/>): a blind eye, tunnel vision, a
/// blind spot where the player looks, floaters, a migraine's shimmering arc, twitching and squinting eyelids, and the
/// second picture of double vision.</item>
/// </list>
/// The interface - HUD, inventory, containers, dialogue, menus - is drawn above all of it and stays readable whatever
/// the character's eyes do. Settings ▸ Interface ▸ Reduce Camera Motion tones the moving parts down.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class SightScreen : MonoBehaviour
{
    private const int FloaterCount = 5;
    private const float AuraPeriod = 30f;

    private struct Tic
    {
        public SenseMath.TicShape shape;
        public float startedAt;
        public float strength;
        public float yawSign, rollSign;
        public bool kicked;
    }

    private static SightScreen instance;
    private static readonly Dictionary<object, InjuryVision> sources = new Dictionary<object, InjuryVision>(ReferenceComparer<object>.Instance);
    private static readonly List<Tic> tics = new List<Tic>();
    private static InjuryVision target;
    private static bool dirty;
    private static bool warnedCameraCanvases;
    private static readonly Func<float> Random01 = () => UnityEngine.Random.value;

    private static readonly Color Dark = new Color(0.01f, 0.01f, 0.015f, 1f);
    private static readonly Color LidColor = new Color(0.035f, 0.012f, 0.01f, 1f);
    private static readonly Color HazeColor = new Color(0.78f, 0.8f, 0.82f, 1f);
    private static readonly Color GreyColor = new Color(0.5f, 0.5f, 0.5f, 1f);
    private static readonly Color AmberColor = new Color(1f, 0.78f, 0.4f, 1f);
    private static readonly Color NauseaColor = new Color(0.55f, 0.8f, 0.35f, 1f);
    private static readonly Color GlareColor = new Color(1f, 0.97f, 0.9f, 1f);
    private static readonly Color SpotColor = new Color(0.08f, 0.08f, 0.09f, 1f);
    private static readonly Color FloaterColor = new Color(0.14f, 0.14f, 0.16f, 1f);

    private InjuryVision shown;
    private Canvas canvas;
    private RectTransform area;
    private RawImage ghostImage, staticImage;
    private Image hazeVeil, greyVeil, tintVeil, glareVeil, blindSpot, leftEye, rightEye, blind, tunnel, upperLid, lowerLid, auraImage;
    private readonly Image[] floaterImages = new Image[FloaterCount];
    private readonly SenseMath.Floater[] floaters = new SenseMath.Floater[FloaterCount];
    private SenseMath.Lids lids;
    private SenseMath.Spring pitchKick, yawKick, rollKick;
    private SightPost post;
    private SightGhost ghost;
    private Quaternion lastLook;
    private bool hadLook;
    private float auraStartedAt = -1f, auraTurn;
    private int auraCycle = -1;
    private float nextStatic;
    private bool showing;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        sources.Clear();
        tics.Clear();
        target = default;
        dirty = false;
        warnedCameraCanvases = false;
    }

    // ================================================================== what others call

    /// <summary>
    /// Sets what <paramref name="key"/> (an injury controller, a disability) takes from the local player's sight; the same
    /// key replaces its own. Every field shows the strongest of all keys.
    /// </summary>
    public static void SetSight(object key, InjuryVision sight)
    {
        if (key == null || !Application.isPlaying)
            return;
        if (!sight.Any)
        {
            ClearSight(key);
            return;
        }
        sources[key] = sight;
        dirty = true;
        Ensure();
    }

    /// <summary>Removes what <paramref name="key"/> took from the sight.</summary>
    public static void ClearSight(object key)
    {
        if (key != null && sources.Remove(key))
            dirty = true;
    }

    /// <summary>
    /// The view jolts with something the body does (a hiccup, a sneeze, a cough, a stumble, a retch, a gasp), at
    /// <paramref name="strength"/> 0-1; the eyes narrow and shut with it as that tic does. Local player only.
    /// </summary>
    public static void Kick(EpisodeTic tic, float strength)
    {
        if (tic == EpisodeTic.None || strength <= 0.01f || !Application.isPlaying || GameNet.NetAuthority.IsHeadless)
            return;
        if (tics.Count >= 6)
            tics.RemoveAt(0);
        tics.Add(new Tic
        {
            shape = SenseMath.ShapeOf(tic),
            startedAt = Time.unscaledTime,
            strength = Mathf.Clamp01(strength),
            yawSign = UnityEngine.Random.value < 0.5f ? -1f : 1f,
            rollSign = UnityEngine.Random.value < 0.5f ? -1f : 1f,
        });
        Ensure();
    }

    /// <summary>What the local player's sight is on screen right now (eased; default = untouched).</summary>
    public static InjuryVision Seen => instance != null ? instance.shown : default;

    /// <summary>
    /// How far away the local player can still read a name or make out a face (metres; infinity = as far as anything
    /// is drawn): short with blurred or hazy sight, nothing at all when blind.
    /// </summary>
    public static float ReadableDistance
    {
        get
        {
            if (instance == null)
                return float.PositiveInfinity;
            InjuryVision s = instance.shown;
            if (Mathf.Min(s.left, s.right) >= 0.9f)
                return 0f;
            return SenseMath.ReadableDistance(s.farBlur, s.haze);
        }
    }

    /// <summary>A colour as the local player's eyes see it (colour blindness, colours fading): for labels over the world.</summary>
    public static Color AsSeen(Color c)
    {
        if (instance == null)
            return c;
        InjuryVision s = instance.shown;
        bool blindToColour = s.colourBlindness != ColourBlindness.None && s.colourBlindDegree > 0.002f;
        if (!blindToColour && s.colourLoss <= 0.002f)
            return c;
        float r = c.r, g = c.g, b = c.b;
        SenseMath.SeenColour(ref r, ref g, ref b, s.colourBlindness, s.colourBlindDegree, s.colourLoss);
        return new Color(r, g, b, c.a);
    }

    /// <summary>
    /// Where <paramref name="world"/> is drawn on the screen of <paramref name="cam"/>, with the picture turned as the
    /// eyes turn it (for labels over the world: they stay on what they label while the picture shakes).
    /// </summary>
    public static Vector3 ScreenPoint(Camera cam, Vector3 world) => SightCamera.ScreenPoint(cam, world);

    private static void Ensure()
    {
        if (instance != null || GameNet.NetAuthority.IsHeadless)
            return;
        var go = new GameObject("Sight Screen");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<SightScreen>();
    }

    // ================================================================== every frame

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        post = new SightPost();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
        post?.Off();
        ghost?.Destroy();
        SightCamera.Offset = Quaternion.identity;
        SightCamera.Settle();
        if (canvas != null)
            Destroy(canvas.gameObject);
    }

    private void Update()
    {
        // A turn left on the camera by a render that never ended is taken off before any script moves it.
        SightCamera.Settle();
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        float now = Time.unscaledTime;
        if (dirty)
        {
            dirty = false;
            target = default;
            foreach (InjuryVision v in sources.Values)
                target.Include(v);
        }
        Ease(dt);
        float motion = GameSettings.MotionScale;

        bool moving = Move(now, dt, motion);
        bool any = shown.Any || moving || tics.Count > 0 || lids.length > 0f;
        if (!any)
        {
            Hide();
            return;
        }
        if (!showing)
        {
            showing = true;
            WarnCameraCanvases();
        }
        Camera cam = Camera.main;
        bool postOn = post.Available;
        post.Apply(shown, target, now, motion);
        Draw(now, dt, motion, postOn, cam);
    }

    private void Hide()
    {
        if (!showing)
            return;
        showing = false;
        post.Off();
        ghost?.Off();
        SightCamera.Offset = Quaternion.identity;
        lids = default;
        auraStartedAt = -1f;
        hadLook = false;
        if (canvas != null && canvas.gameObject.activeSelf)
            canvas.gameObject.SetActive(false);
    }

    /// <summary>Moves what is shown toward the target, each part at its own pace (a faint greys out first, then goes dark).</summary>
    private void Ease(float dt)
    {
        InjuryVision t = target;
        shown.left = Toward(shown.left, t.left, 0.75f, 1.5f, dt);
        shown.right = Toward(shown.right, t.right, 0.75f, 1.5f, dt);
        shown.haze = Toward(shown.haze, t.haze, 0.6f, 0.6f, dt);
        shown.tunnel = Toward(shown.tunnel, t.tunnel, 0.9f, 0.6f, dt);
        shown.sway = Toward(shown.sway, t.sway, 0.6f, 0.6f, dt);
        shown.farBlur = Toward(shown.farBlur, t.farBlur, 0.5f, 0.7f, dt);
        shown.nearBlur = Toward(shown.nearBlur, t.nearBlur, 0.5f, 0.7f, dt);
        shown.doubleVision = Toward(shown.doubleVision, t.doubleVision, 0.6f, 0.6f, dt);
        shown.colourLoss = Toward(shown.colourLoss, t.colourLoss, 1.6f, 0.45f, dt);
        shown.yellowing = Toward(shown.yellowing, t.yellowing, 0.5f, 0.5f, dt);
        shown.nausea = Toward(shown.nausea, t.nausea, 0.5f, 0.5f, dt);
        shown.glare = Toward(shown.glare, t.glare, 1f, 0.6f, dt);
        shown.blindSpot = Toward(shown.blindSpot, t.blindSpot, 0.6f, 0.6f, dt);
        shown.floaters = Toward(shown.floaters, t.floaters, 0.6f, 0.6f, dt);
        shown.snow = Toward(shown.snow, t.snow, 0.6f, 0.6f, dt);
        shown.aura = Toward(shown.aura, t.aura, 0.5f, 0.5f, dt);
        shown.blinks = Toward(shown.blinks, t.blinks, 1f, 1f, dt);
        shown.squint = Toward(shown.squint, t.squint, 1.2f, 1.2f, dt);
        shown.shake = Toward(shown.shake, t.shake, 1f, 1f, dt);
        shown.spin = Toward(shown.spin, t.spin, 0.6f, 0.6f, dt);
        // Another kind of colour blindness only once the old one has faded out.
        if (t.colourBlindness != shown.colourBlindness)
        {
            shown.colourBlindDegree = Mathf.MoveTowards(shown.colourBlindDegree, 0f, 1.5f * dt);
            if (shown.colourBlindDegree <= 0.001f)
            {
                shown.colourBlindness = t.colourBlindness;
                shown.colourBlindDegree = 0f;
            }
        }
        else
        {
            shown.colourBlindDegree = Mathf.MoveTowards(shown.colourBlindDegree, t.colourBlindness == ColourBlindness.None ? 0f : t.colourBlindDegree, 1.5f * dt);
        }
    }

    private static float Toward(float current, float goal, float up, float down, float dt) =>
        Mathf.MoveTowards(current, goal, (goal > current ? up : down) * dt);

    /// <summary>The turn of the picture: the lean of dizziness, shaking eyes, a spinning world, the jolts of tics.</summary>
    private bool Move(float now, float dt, float motion)
    {
        // Tics push the springs at their moment, then are forgotten once over.
        for (int i = tics.Count - 1; i >= 0; i--)
        {
            Tic tic = tics[i];
            float t = now - tic.startedAt;
            if (!tic.kicked && t >= tic.shape.delay)
            {
                tic.kicked = true;
                pitchKick.v += tic.shape.pitch * tic.strength;
                yawKick.v += tic.shape.yaw * tic.strength * tic.yawSign;
                rollKick.v += tic.shape.roll * tic.strength * tic.rollSign;
                tics[i] = tic;
            }
            if (tic.kicked && t > tic.shape.length)
                tics.RemoveAt(i);
        }
        SenseMath.Step(ref pitchKick, dt);
        SenseMath.Step(ref yawKick, dt);
        SenseMath.Step(ref rollKick, dt);

        SenseMath.Sway(now, Mathf.Clamp01(shown.sway + shown.nausea * 0.45f), out float swayPitch, out float swayRoll);
        SenseMath.Shake(now, shown.shake, out float shakeYaw, out float shakePitch);
        SenseMath.Spin(now, shown.spin, out float spinYaw, out float spinPitch, out float spinRoll);
        float pitch = (swayPitch + shakePitch + spinPitch + pitchKick.x) * motion;
        float yaw = (shakeYaw + spinYaw + yawKick.x) * motion;
        float roll = (swayRoll + spinRoll + rollKick.x) * motion;
        bool moving = Mathf.Abs(pitch) > 0.001f || Mathf.Abs(yaw) > 0.001f || Mathf.Abs(roll) > 0.001f ||
                      pitchKick.v != 0f || yawKick.v != 0f || rollKick.v != 0f;
        SightCamera.Offset = moving ? Quaternion.Euler(pitch, yaw, roll) : Quaternion.identity;
        return moving;
    }

    // ================================================================== the canvas

    private void Draw(float now, float dt, float motion, bool postOn, Camera cam)
    {
        if (canvas == null)
            Build();
        if (!canvas.gameObject.activeSelf)
            canvas.gameObject.SetActive(true);
        InjuryVision s = shown;

        // Double vision: the second picture first, so everything the eyes do covers both.
        ghost.Tick(s.doubleVision, now, dt, cam);

        // Without URP's post-processing: plainer veils stand in for blur, faded colours, tints and glare.
        float haze = s.haze * (postOn ? 0.3f : 0.45f) + (postOn ? 0f : Mathf.Max(s.farBlur, s.nearBlur) * 0.15f);
        Show(hazeVeil, HazeColor, Mathf.Clamp01(haze));
        Show(greyVeil, GreyColor, postOn ? 0f : s.colourLoss * 0.35f);
        float amber = s.yellowing * 0.28f, sick = s.nausea * 0.2f;
        Color tint = amber + sick > 0.0001f ? Color.Lerp(AmberColor, NauseaColor, sick / (amber + sick)) : AmberColor;
        Show(tintVeil, tint, postOn ? 0f : Mathf.Max(amber, sick));
        Show(glareVeil, GlareColor, s.glare * (postOn ? 0.06f : 0.25f));
        DrawStatic(now, s.snow * (postOn ? 0.05f : 0.18f), motion);

        // A blind spot right where the player looks (the crosshair's target is what it hides).
        if (Show(blindSpot, SpotColor, Mathf.Min(0.95f, s.blindSpot * 1.05f)))
        {
            float size = (0.16f + 0.18f * s.blindSpot) * area.rect.height;
            RectTransform rt = blindSpot.rectTransform;
            rt.sizeDelta = new Vector2(size, size);
            rt.anchoredPosition = new Vector2(Mathf.Sin(now * 1.3f) * 3f, Mathf.Sin(now * 0.9f + 1f) * 2f);
        }
        DrawFloaters(s.floaters, dt, cam);

        // A blind eye darkens its half; both: only a glimmer is left.
        Show(leftEye, Dark, Mathf.Clamp01(s.left * 1.05f));
        Show(rightEye, Dark, Mathf.Clamp01(s.right * 1.05f));
        Show(blind, Dark, Mathf.Min(s.left, s.right) * 0.9f);
        float wave = s.sway * (0.5f + 0.5f * Mathf.Sin(now * 1.7f) * Mathf.Sin(now * 0.63f + 1.3f));
        float edges = Mathf.Clamp01(s.tunnel + wave * 0.35f);
        if (Show(tunnel, Dark, edges))
        {
            float reach = 1f + (1f - edges) * 0.35f;
            tunnel.rectTransform.localScale = new Vector3(reach, reach, 1f);
        }

        DrawLids(now);
        DrawAura(now, s.aura, motion);
    }

    private void DrawLids(float now)
    {
        float closed = SenseMath.Spasm(ref lids, now, shown.blinks, Random01);
        closed = Mathf.Max(closed, shown.squint * 0.42f + shown.glare * 0.12f);
        for (int i = 0; i < tics.Count; i++)
            closed = Mathf.Max(closed, SenseMath.TicLids(tics[i].shape, now - tics[i].startedAt) * tics[i].strength);
        closed = Mathf.Clamp01(closed);
        bool on = closed > 0.003f;
        Show(upperLid, LidColor, on ? 1f : 0f);
        Show(lowerLid, LidColor, on ? 1f : 0f);
        if (!on)
            return;
        // Each lid travels a little past the middle, so shut means shut.
        float bottom = 1f - closed * 0.95f - 0.1f;
        UITheme.Place(upperLid.rectTransform, new Vector2(-0.05f, bottom), new Vector2(1.05f, 1.15f), Vector2.zero, Vector2.zero);
        UITheme.Place(lowerLid.rectTransform, new Vector2(-0.05f, -0.15f), new Vector2(1.05f, 1f - bottom), Vector2.zero, Vector2.zero);
    }

    private void DrawStatic(float now, float alpha, float motion)
    {
        if (!Show(staticImage, Color.white, alpha))
            return;
        // New specks a dozen times a second (half as often with Reduce Camera Motion): a crawl, never a flash.
        if (now >= nextStatic)
        {
            nextStatic = now + (motion < 1f ? 1f / 6f : 1f / 12f);
            float zoom = area.rect.width / 128f / 2f;
            staticImage.uvRect = new Rect(UnityEngine.Random.value, UnityEngine.Random.value, zoom, zoom * area.rect.height / Mathf.Max(1f, area.rect.width));
        }
    }

    private void DrawFloaters(float amount, float dt, Camera cam)
    {
        bool on = amount > 0.004f;
        // They lag behind the eye: turning the view sends them the other way, then they drift back and sink.
        float lookX = 0f, lookY = 0f;
        if (cam != null)
        {
            Quaternion look = cam.transform.rotation;
            if (hadLook)
            {
                Vector3 d = (Quaternion.Inverse(lastLook) * look).eulerAngles;
                float vFov = Mathf.Max(1f, cam.fieldOfView);
                float hFov = Mathf.Max(1f, Camera.VerticalToHorizontalFieldOfView(vFov, Mathf.Max(0.1f, cam.aspect)));
                lookX = Mathf.DeltaAngle(0f, d.y) / hFov;
                lookY = -Mathf.DeltaAngle(0f, d.x) / vFov;
            }
            lastLook = look;
            hadLook = true;
        }
        Vector2 size = area.rect.size;
        for (int i = 0; i < FloaterCount; i++)
        {
            Image img = floaterImages[i];
            if (!Show(img, FloaterColor, on ? amount * 0.32f * (0.7f + 0.3f * i / (FloaterCount - 1f)) : 0f))
                continue;
            SenseMath.Drift(ref floaters[i], lookX, lookY, dt);
            img.rectTransform.anchoredPosition = new Vector2((floaters[i].x - 0.5f) * size.x, (floaters[i].y - 0.5f) * size.y);
        }
    }

    private void DrawAura(float now, float amount, float motion)
    {
        if (amount <= 0.004f)
        {
            auraStartedAt = -1f;
            Show(auraImage, Color.white, 0f);
            return;
        }
        if (auraStartedAt < 0f)
        {
            auraStartedAt = now;
            auraCycle = -1;
        }
        float elapsed = now - auraStartedAt;
        int cycle = (int)(elapsed / AuraPeriod);
        if (cycle != auraCycle)
        {
            auraCycle = cycle;
            auraTurn = UnityEngine.Random.Range(-35f, 35f); // each new arc comes in at its own angle
        }
        float progress = SenseMath.AuraProgress(elapsed, AuraPeriod);
        // The shimmer is slower with Reduce Camera Motion; never near the three flashes a second that trouble the photosensitive.
        float shimmer = SenseMath.Shimmer(motion < 1f ? now * 0.5f : now);
        if (!Show(auraImage, Color.white, amount * SenseMath.AuraFade(progress) * shimmer))
            return;
        float h = area.rect.height;
        float size = SenseMath.AuraScale(progress) * h;
        RectTransform rt = auraImage.rectTransform;
        rt.sizeDelta = new Vector2(size, size);
        rt.anchoredPosition = new Vector2(0.06f * h, 0.05f * h);
        rt.localRotation = Quaternion.Euler(0f, 0f, auraTurn);
    }

    private static bool Show(Graphic g, Color color, float alpha)
    {
        if (g == null)
            return false;
        bool on = alpha > 0.004f;
        if (g.enabled != on)
            g.enabled = on;
        if (on)
            g.color = new Color(color.r, color.g, color.b, Mathf.Clamp01(alpha));
        return on;
    }

    private void Build()
    {
        canvas = UITheme.Canvas("Sight Screen", ScreenOrder.Sight);
        DontDestroyOnLoad(canvas.gameObject);
        GraphicRaycaster raycaster = canvas.GetComponent<GraphicRaycaster>();
        if (raycaster != null)
            raycaster.enabled = false;
        area = (RectTransform)canvas.transform;
        Transform root = canvas.transform;
        Color clear = new Color(0f, 0f, 0f, 0f);

        // Bottom to top.
        ghostImage = Raw("Double Vision", root, null);
        ghostImage.texture = null;
        ghost = new SightGhost(ghostImage);
        hazeVeil = Full("Haze", root, null);
        greyVeil = Full("Colour Loss", root, null);
        tintVeil = Full("Tint", root, null);
        glareVeil = Full("Glare", root, null);
        staticImage = Raw("Static", root, SightSprites.Noise);

        blindSpot = HudStyle.Image("Blind Spot", root, clear, SightSprites.Blot);
        Centre(blindSpot.rectTransform);
        for (int i = 0; i < FloaterCount; i++)
        {
            floaterImages[i] = HudStyle.Image("Floater " + i, root, clear, SightSprites.Floater(i));
            Centre(floaterImages[i].rectTransform);
            float px = Mathf.Lerp(90f, 170f, (i * 37 % FloaterCount) / (float)FloaterCount);
            floaterImages[i].rectTransform.sizeDelta = new Vector2(px, px);
            floaterImages[i].rectTransform.localRotation = Quaternion.Euler(0f, 0f, i * 71f);
            float rx = 0.3f + 0.4f * ((i * 0.618f) % 1f), ry = 0.35f + 0.35f * ((i * 0.382f + 0.2f) % 1f);
            floaters[i] = new SenseMath.Floater { x = rx, y = ry, restX = rx, restY = ry };
        }

        leftEye = HudStyle.Image("Left Eye", root, clear, SightSprites.Side);
        UITheme.Place(leftEye.rectTransform, new Vector2(0f, 0f), new Vector2(0.64f, 1f), Vector2.zero, Vector2.zero);
        rightEye = HudStyle.Image("Right Eye", root, clear, SightSprites.Side);
        UITheme.Place(rightEye.rectTransform, new Vector2(0.36f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
        rightEye.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
        blind = Full("Blind", root, null);
        tunnel = Full("Tunnel", root, SightSprites.Vignette);

        upperLid = HudStyle.Image("Upper Eyelid", root, clear, SightSprites.Lid);
        lowerLid = HudStyle.Image("Lower Eyelid", root, clear, SightSprites.Lid);
        lowerLid.rectTransform.localScale = new Vector3(1f, -1f, 1f);
        // A migraine's aura is in the brain, not the eye: it shows even with the eyes shut.
        auraImage = HudStyle.Image("Migraine Aura", root, clear, SightSprites.Aura);
        Centre(auraImage.rectTransform);

        foreach (Graphic g in root.GetComponentsInChildren<Graphic>(true))
        {
            g.raycastTarget = false;
            g.enabled = false;
        }
    }

    private static Image Full(string name, Transform parent, Sprite sprite)
    {
        Image img = HudStyle.Image(name, parent, new Color(0f, 0f, 0f, 0f), sprite);
        HudStyle.Stretch(img.rectTransform);
        return img;
    }

    private static RawImage Raw(string name, Transform parent, Texture texture)
    {
        RectTransform rt = HudStyle.Rect(name, parent);
        var raw = rt.gameObject.AddComponent<RawImage>();
        raw.texture = texture;
        raw.color = new Color(1f, 1f, 1f, 0f);
        raw.raycastTarget = false;
        HudStyle.Stretch(rt);
        return raw;
    }

    private static void Centre(RectTransform rt)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
    }

    /// <summary>
    /// Once a session, when the sight first changes the picture: canvases set to Screen Space - Camera on the main
    /// camera are part of its picture, so blur, colours and shaking change them too. Named in the Console so they can
    /// be switched to Screen Space - Overlay (the game's own interface already is).
    /// </summary>
    private static void WarnCameraCanvases()
    {
        if (warnedCameraCanvases)
            return;
        warnedCameraCanvases = true;
        List<string> names = null;
        foreach (Canvas c in UnityVersionCompat.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
        {
            if (c == null || !c.isRootCanvas || c.renderMode != RenderMode.ScreenSpaceCamera || c.worldCamera == null || !GameSettings.IsMainView(c.worldCamera))
                continue;
            if (names == null)
                names = new List<string>();
            names.Add(c.name);
        }
        if (names != null)
            Debug.LogWarning("[Sight] These canvases are drawn as part of the camera's picture (Screen Space - Camera), so what the character's " +
                             "eyes do (blur, colours, shaking) changes them too: " + string.Join(", ", names) +
                             ". Set them to Screen Space - Overlay to keep them readable.");
    }
}
