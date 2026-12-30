using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The player's active statuses under the status frame: everything that helps or hurts for a while - Soaked, Frostbite, Heatstroke and
/// Windswept from the weather, Freezing or Warm from the body, Hungry, Tired, a blessing, a curse - each as a small label with its
/// picture, its name and, when it runs out, the seconds left. Bad ones first. Works for clients of a network session too (the server's
/// list is sent to them). Built by <b>Player HUD ▸ Build Status Effects</b> or when the game starts.
/// </summary>
public class HudStatusEffects : MonoBehaviour
{
    [Tooltip("The labels are put in here, line by line.")]
    public RectTransform list;
    [Tooltip("Labels in one line are broken after this width.")]
    [Min(100f)] public float width = 420f;
    [Tooltip("No more labels than this; the rest is counted (+3).")]
    [Range(1, 24)] public int most = 10;
    [Tooltip("Height of a label.")]
    [Range(18f, 48f)] public float labelHeight = 26f;
    [Tooltip("Stay under the status frame and its needs gauges, wherever those end.")]
    public bool followStatusFrame = true;

    private sealed class Label
    {
        public RectTransform Root;
        public Image Border, Fill, Icon, Time;
        public TextMeshProUGUI Name, Seconds;
    }

    /// <summary>What is known about a status while it is shown.</summary>
    private sealed class Seen
    {
        public string Name;
        public bool Bad;
        public ElementType Element;
        public int Count;
        public float Until, Duration, First, Renewed;
        public bool Now;
    }

    private readonly List<Label> labels = new List<Label>();
    private readonly List<Seen> seen = new List<Seen>();
    private HudPalette palette = new HudPalette();
    private GameObject player;
    private TimedStatModifiers timed;
    private HudStatusFrame frame;
    private float nextLook, nextFind;
    private TextMeshProUGUI more;
    private Vector2 margin;
    private bool changed = true;

    public static HudStatusEffects Build(Transform parent, PlayerHUD hud)
    {
        RectTransform root = HudStyle.Rect("HUD Status Effects", parent);
        HudStyle.Place(root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(hud.margin.x, -250f), new Vector2(420f, 60f));
        var e = root.gameObject.AddComponent<HudStatusEffects>();
        e.list = root;
        return e;
    }

    /// <summary>Connects the strip to the player (the game started).</summary>
    public void Bind(PlayerHUD hud, GameObject playerRoot, HudStatusFrame statusFrame)
    {
        palette = hud.palette;
        margin = hud.margin;
        player = playerRoot;
        frame = statusFrame;
        if (list == null)
            list = (RectTransform)transform;
        Watch(null);
        nextFind = 0f;
    }

    private void OnDestroy() => Watch(null);

    private void Watch(TimedStatModifiers to)
    {
        if (timed == to)
            return;
        if (timed != null)
            timed.Changed -= OnChanged;
        timed = to;
        if (to != null)
            to.Changed += OnChanged;
        changed = true;
    }

    private void OnChanged() => changed = true;

    /// <summary>Called every frame by the Player HUD.</summary>
    public void Tick()
    {
        if (player == null)
            return;
        // It comes with the first status a character gets.
        if (timed == null && Time.unscaledTime >= nextFind)
        {
            nextFind = Time.unscaledTime + 0.5f;
            Watch(player.GetComponentInChildren<TimedStatModifiers>(true));
        }
        if (followStatusFrame)
            Place();
        if (!changed && Time.unscaledTime < nextLook)
            return;
        changed = false;
        nextLook = Time.unscaledTime + 0.2f;
        Look();
        Show();
    }

    private void Place()
    {
        float y = -margin.x;
        if (frame != null && frame.gameObject.activeInHierarchy)
        {
            var rt = (RectTransform)frame.transform;
            y = rt.anchoredPosition.y - rt.rect.height - 10f;
            if (frame.needsRoot != null)
                foreach (HudNeedGauge g in frame.needGauges)
                    if (g != null && g.gameObject.activeSelf)
                    {
                        y -= frame.needsRoot.rect.height + 6f;
                        break;
                    }
        }
        var own = (RectTransform)transform;
        if (Mathf.Abs(own.anchoredPosition.y - y) > 0.5f)
            own.anchoredPosition = new Vector2(own.anchoredPosition.x, y);
    }

    private void Look()
    {
        foreach (Seen s in seen)
        {
            s.Now = false;
            s.Count = 0;
        }
        if (timed != null)
            foreach (TimedStatModifiers.Active a in timed.All)
            {
                if (a == null || string.IsNullOrEmpty(a.name) || a.Remaining <= 0f)
                    continue;
                Seen s = seen.Find(x => x.Name == a.name && x.Bad == a.debuff);
                if (s == null)
                {
                    s = new Seen { Name = a.name, Bad = a.debuff, First = Time.time, Renewed = -100f };
                    seen.Add(s);
                }
                else if (a.until > s.Until + 0.3f)
                    s.Renewed = Time.time;   // it goes on: the weather, the cold
                s.Element = a.element;
                if (s.Count == 0 || a.until > s.Until)
                {
                    s.Until = a.until;
                    s.Duration = a.duration;
                }
                s.Count++;
                s.Now = true;
            }
        seen.RemoveAll(s => !s.Now);
        seen.Sort((a, b) => a.Bad != b.Bad ? (a.Bad ? -1 : 1) : a.First.CompareTo(b.First));
    }

    private void Show()
    {
        int n = Mathf.Min(seen.Count, most);
        while (labels.Count < n)
            labels.Add(Make());
        float x = 0f, y = 0f;
        for (int i = 0; i < labels.Count; i++)
        {
            Label l = labels[i];
            bool on = i < n;
            if (l.Root.gameObject.activeSelf != on)
                l.Root.gameObject.SetActive(on);
            if (!on)
                continue;
            Seen s = seen[i];
            Color of = WeatherIcons.ColorOf(s.Element, s.Bad);
            l.Icon.sprite = WeatherIcons.For(s.Element, s.Bad);
            l.Icon.color = of;
            Color edge = s.Bad ? Color.Lerp(palette.warning, of, 0.45f) : Color.Lerp(palette.experience, of, 0.45f);
            edge.a = 0.55f;
            l.Border.color = edge;
            Set(l.Name, s.Count > 1 ? $"{s.Name} x{s.Count}" : s.Name);

            // Statuses that are renewed all the time (it still rains) have no end yet: seconds would jump up and down.
            float left = Mathf.Max(0f, s.Until - Time.time);
            bool ends = Time.time - s.Renewed > 2.6f && (s.Duration > 14f || Time.time - s.First > 2.6f);
            Set(l.Seconds, ends ? left >= 60f ? $"{Mathf.CeilToInt(left / 60f)}m" : $"{Mathf.CeilToInt(left)}s" : "");
            l.Time.color = new Color(of.r, of.g, of.b, 0.75f);
            l.Time.rectTransform.anchorMax = new Vector2(ends && s.Duration > 0.1f ? Mathf.Clamp01(left / s.Duration) : 1f, 0f);
            l.Time.enabled = ends;

            float name = l.Name.GetPreferredValues(l.Name.text).x, seconds = l.Seconds.text.Length > 0 ? l.Seconds.GetPreferredValues(l.Seconds.text).x + 6f : 0f;
            float w = labelHeight + 4f + name + seconds + 10f;
            if (x > 0f && x + w > width)
            {
                x = 0f;
                y -= labelHeight + 5f;
            }
            HudStyle.Place(l.Root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(w, labelHeight));
            HudStyle.Place(l.Name.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(labelHeight + 2f, 0f), new Vector2(name + 2f, labelHeight));
            x += w + 6f;
        }
        int rest = seen.Count - n;
        if (rest > 0 && more == null)
        {
            more = HudStyle.Text("More", list, "", 13f, palette.muted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        }
        if (more == null)
            return;
        Set(more, rest > 0 ? $"+{rest}" : "");
        HudStyle.Place(more.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x + 2f, y), new Vector2(40f, labelHeight));
    }

    private Label Make()
    {
        var l = new Label { Border = HudStyle.Image("Status", list, palette.panelBorder, UITheme.RoundedSprite(9), true) };
        l.Root = l.Border.rectTransform;
        l.Fill = HudStyle.Image("Fill", l.Root, palette.panel, UITheme.RoundedSprite(8), true);
        HudStyle.Stretch(l.Fill.rectTransform, 1.2f);
        l.Icon = HudStyle.Image("Icon", l.Root, Color.white, WeatherIcons.For(ElementType.Water, true));
        HudStyle.Place(l.Icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(labelHeight * 0.55f, 0f), new Vector2(labelHeight * 0.62f, labelHeight * 0.62f));
        l.Icon.preserveAspect = true;
        l.Name = HudStyle.Text("Name", l.Root, "", 14f, palette.text, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        l.Seconds = HudStyle.Text("Seconds", l.Root, "", 12f, palette.muted, TextAlignmentOptions.MidlineRight);
        HudStyle.Place(l.Seconds.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(40f, labelHeight));
        l.Time = HudStyle.Image("Time", l.Root, palette.accent);
        l.Time.rectTransform.anchorMin = Vector2.zero;
        l.Time.rectTransform.anchorMax = new Vector2(1f, 0f);
        l.Time.rectTransform.pivot = new Vector2(0f, 0f);
        l.Time.rectTransform.offsetMin = new Vector2(8f, 2f);
        l.Time.rectTransform.offsetMax = new Vector2(-8f, 4f);
        return l;
    }

    private static void Set(TextMeshProUGUI line, string text)
    {
        if (line.text != text)
            line.text = text;
    }
}
