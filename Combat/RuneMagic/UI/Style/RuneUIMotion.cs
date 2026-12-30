using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RuneMagic
{
    // The small, slow motions of the Runebound windows. Every one of them runs on unscaled time (a paused game still
    // animates its menus) and calms down or stops with Settings > Reduce Camera Motion (GameSettings.ReduceMotion).

    /// <summary>
    /// A window settles into place when it opens: it fades in while growing from 97% to full size. It moves an inner
    /// "sheet", never the window itself, so it does not fight <see cref="UIWindowFit"/> (which scales the window to fit
    /// the screen). With reduced motion it only fades, faster.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class RuneWindowMotion : MonoBehaviour
    {
        public RectTransform sheet;
        public CanvasGroup fade;
        /// <summary>Plays the motion each time the window is shown (for windows whose code does not call <see cref="Play"/>).</summary>
        public bool playOnEnable;

        private float started = -1f;
        private const float Seconds = 0.2f, FromScale = 0.97f;

        /// <summary>Plays the opening motion from the start.</summary>
        public void Play()
        {
            if (!Application.isPlaying)
            {
                Finish();
                return;
            }
            started = Time.unscaledTime;
            Step();
        }

        private void OnEnable()
        {
            if (playOnEnable) Play();
        }

        private void OnDisable() => Finish();

        private void Update()
        {
            if (started >= 0f) Step();
        }

        private void Step()
        {
            float duration = GameSettings.ReduceMotion ? Seconds * 0.5f : Seconds;
            float t = Mathf.Clamp01((Time.unscaledTime - started) / duration);
            float k = 1f - (1f - t) * (1f - t) * (1f - t); // ease out
            if (fade != null) fade.alpha = k;
            if (sheet != null)
            {
                float s = GameSettings.ReduceMotion ? 1f : Mathf.LerpUnclamped(FromScale, 1f, k);
                sheet.localScale = new Vector3(s, s, 1f);
            }
            if (t >= 1f) Finish();
        }

        private void Finish()
        {
            started = -1f;
            if (fade != null) fade.alpha = 1f;
            if (sheet != null) sheet.localScale = Vector3.one;
        }
    }

    /// <summary>A soft breathing glow: the graphic's alpha (and a little of its size) rises and falls. Still with reduced motion.</summary>
    [AddComponentMenu("")]
    public sealed class RunePulse : MonoBehaviour
    {
        public Graphic target;
        public float low = 0.45f, high = 0.85f;
        public float seconds = 2.8f;
        public float grow = 0.04f;

        private float phase;

        private void OnEnable()
        {
            phase = Random.value * 6.2831853f;
        }

        private void Update()
        {
            if (target == null) return;
            Color c = target.color;
            if (GameSettings.ReduceMotion)
            {
                c.a = (low + high) * 0.5f;
                target.color = c;
                target.rectTransform.localScale = Vector3.one;
                return;
            }
            float w = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6.2831853f / Mathf.Max(0.1f, seconds) + phase);
            c.a = Mathf.Lerp(low, high, w);
            target.color = c;
            float s = 1f + grow * (w - 0.5f);
            target.rectTransform.localScale = new Vector3(s, s, 1f);
        }
    }

    /// <summary>A slow turn (a rune circle). Still with reduced motion.</summary>
    [AddComponentMenu("")]
    public sealed class RuneSpin : MonoBehaviour
    {
        public float degreesPerSecond = 4f;

        private void Update()
        {
            if (GameSettings.ReduceMotion) return;
            transform.localRotation = Quaternion.Euler(0f, 0f, transform.localEulerAngles.z - degreesPerSecond * Time.unscaledDeltaTime);
        }
    }

    /// <summary>
    /// A few warm motes drifting up through a panel, like embers over a hearth. Purely decorative (they never catch the
    /// pointer); hidden with reduced motion.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class RuneMotes : MonoBehaviour
    {
        public int count = 12;
        public Color color = new Color(1f, 0.82f, 0.48f, 1f);
        public float maxAlpha = 0.22f;

        private readonly List<Mote> motes = new List<Mote>();
        private RectTransform area;

        private sealed class Mote
        {
            public RectTransform rt;
            public Image img;
            public float x, y, speed, sway, phase, life, age, size;
        }

        private void OnEnable()
        {
            area = (RectTransform)transform;
            if (motes.Count == 0)
            {
                for (int i = 0; i < count; i++)
                {
                    var go = new GameObject("Mote", typeof(RectTransform));
                    go.transform.SetParent(transform, false);
                    var m = new Mote { rt = (RectTransform)go.transform, img = go.AddComponent<Image>() };
                    m.img.sprite = RuneUIArt.Icon(RuneIcon.Dot);
                    m.img.raycastTarget = false;
                    m.rt.anchorMin = m.rt.anchorMax = Vector2.zero;
                    Respawn(m, true);
                    motes.Add(m);
                }
            }
        }

        private void Respawn(Mote m, bool anywhere)
        {
            m.x = Random.value;
            m.y = anywhere ? Random.value : -0.05f;
            m.speed = Random.Range(0.025f, 0.06f);
            m.sway = Random.Range(4f, 12f);
            m.phase = Random.value * 6.2831853f;
            m.life = Random.Range(6f, 12f);
            m.age = anywhere ? Random.value * m.life : 0f;
            m.size = Random.Range(5f, 10f);
            m.rt.sizeDelta = new Vector2(m.size, m.size);
        }

        private void Update()
        {
            bool still = GameSettings.ReduceMotion;
            Rect r = area.rect;
            float dt = Time.unscaledDeltaTime;
            foreach (Mote m in motes)
            {
                if (still)
                {
                    m.img.enabled = false;
                    continue;
                }
                m.img.enabled = true;
                m.age += dt;
                m.y += m.speed * dt;
                if (m.age >= m.life || m.y > 1.05f) Respawn(m, false);
                float life01 = m.age / m.life;
                float a = Mathf.Sin(Mathf.Clamp01(life01) * Mathf.PI) * maxAlpha;
                Color c = color;
                c.a = a;
                m.img.color = c;
                float sway = Mathf.Sin(Time.unscaledTime * 0.7f + m.phase) * m.sway;
                m.rt.anchoredPosition = new Vector2(m.x * r.width + sway, m.y * r.height);
            }
        }
    }

    /// <summary>
    /// A meter (energy, soul integrity): a rounded fill that glides to its new value. Set <see cref="Value"/>; the fill
    /// follows over a third of a second (at once with reduced motion or when it is first shown).
    /// </summary>
    [AddComponentMenu("")]
    public sealed class RuneMeter : MonoBehaviour
    {
        public RectTransform fill;
        public Image fillImage;

        private float target, shown = -1f;

        /// <summary>The value shown, 0 to 1.</summary>
        public float Value
        {
            get => target;
            set
            {
                target = Mathf.Clamp01(value);
                if (shown < 0f || !Application.isPlaying || !isActiveAndEnabled || GameSettings.ReduceMotion)
                {
                    shown = target;
                    Apply();
                }
            }
        }

        /// <summary>Jumps to <paramref name="value"/> without gliding (a new rune was selected).</summary>
        public void Snap(float value)
        {
            target = shown = Mathf.Clamp01(value);
            Apply();
        }

        public Color Color
        {
            get => fillImage != null ? fillImage.color : Color.white;
            set { if (fillImage != null) fillImage.color = value; }
        }

        private void Update()
        {
            if (Mathf.Approximately(shown, target)) return;
            shown = Mathf.MoveTowards(shown, target, Mathf.Max(0.02f, Mathf.Abs(target - shown)) * Time.unscaledDeltaTime * 6f);
            Apply();
        }

        private void Apply()
        {
            if (fill == null) return;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(Mathf.Clamp01(shown), 1f);
            fill.offsetMin = fill.offsetMax = Vector2.zero;
            if (fillImage != null) fillImage.enabled = shown > 0.0005f;
        }
    }

    /// <summary>A line of text that fades in each time it gets a new message (window messages).</summary>
    [AddComponentMenu("")]
    public sealed class RuneFadeIn : MonoBehaviour
    {
        public CanvasGroup group;
        private float started = -1f;
        private const float Seconds = 0.35f;

        public void Play()
        {
            if (group == null) return;
            if (!Application.isPlaying || GameSettings.ReduceMotion)
            {
                group.alpha = 1f;
                return;
            }
            started = Time.unscaledTime;
            group.alpha = 0f;
        }

        private void OnDisable()
        {
            started = -1f;
            if (group != null) group.alpha = 1f;
        }

        private void Update()
        {
            if (started < 0f || group == null) return;
            float t = Mathf.Clamp01((Time.unscaledTime - started) / Seconds);
            group.alpha = t;
            if (t >= 1f) started = -1f;
        }
    }
}
