using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RuneMagic
{
    /// <summary>
    /// The concept discovery window (design spec 17.1): opens when a knowledge source starts a discovery for the local player.
    /// <list type="bullet">
    /// <item><b>Minigame (rune tracing):</b> a marker runs around a rune circle; the player seals each glyph by clicking
    /// <i>Seal</i> while the marker is inside the lit arc. The clicks are reported to the server, which replays them.</item>
    /// <item><b>Riddle:</b> the riddle, its step, and the answers to choose from. The answer is never on this machine.</item>
    /// <item><b>Result:</b> what was learned, or why the source is lost.</item>
    /// </list>
    /// Input is the pointer on the window (UI buttons): no key is read, so nothing is bound in code. Escape (or whatever
    /// closes gameplay panels, or the window's close button) only hides the window; <i>Give up</i> leaves for good (a riddle
    /// left unanswered counts as wrong). Walking away from the source or running out of time ends it on the server. Created
    /// automatically. It looks like the other Runebound windows (<see cref="RuneUI"/>): the glyph circle sits inside a slowly
    /// turning ring of runes.
    /// </summary>
    public class DiscoveryWindow : MonoBehaviour, IGameplayPanel
    {
        private const float Radius = 120f;

        private Canvas canvas;
        private CanvasGroup group;
        private RuneWindow window;
        private SocialPanelHandle handle;
        private bool open;
        private RuneSoul soul;

        private TextMeshProUGUI status, body, footer;
        private RectTransform ringRoot, optionList, resultRoot, sealRow;
        private RuneButton sealButton, closeButton, giveUpButton;
        private RectTransform marker;
        private readonly List<Image> arcs = new List<Image>();
        private readonly List<Image> dots = new List<Image>();

        private int shownVersion = -1;
        private int hiddenVersion = -1;
        private MinigameChallenge challenge;
        private float startedAt;
        private readonly List<float> presses = new List<float>();
        private bool submitted;

        public string PanelName => "Discovery";

        public static bool IsOpen => instance != null && instance.open;
        private static DiscoveryWindow instance;

        private static RuneInk Ink => RuneUI.OnDark;

        /// <summary>Hides the window (Escape): the discovery goes on; the source can be used again to show it.</summary>
        public void ClosePanel()
        {
            if (!open) return;
            hiddenVersion = soul != null ? soul.DiscoveryVersion : -1;
            Hide();
        }

        private void OnEnable() => instance = this;

        private void OnDisable()
        {
            if (instance == this) instance = null;
            if (open) Hide();
        }

        private void OnDestroy()
        {
            if (canvas == null) return;
            if (Application.isPlaying) Destroy(canvas.gameObject);
            else DestroyImmediate(canvas.gameObject);
        }

        // ------------------------------------------------------------------ driving
        private void Update()
        {
            RuneSoul s = RuneSoul.Local;
            if (s != soul)
            {
                soul = s;
                shownVersion = -1;
            }
            if (soul == null || !soul.View.runeUser)
            {
                if (open) Hide();
                return;
            }
            DiscoveryView v = soul.DiscoveryView;
            if (v.phase == DiscoveryPhase.None)
            {
                if (open) Hide();
                hiddenVersion = -1;
                return;
            }
            if (!open)
            {
                // A new discovery (or a re-shown one) opens the window; one the player hid stays hidden until it changes.
                if (v.version == hiddenVersion) return;
                Show();
            }
            if (v.version != shownVersion) Rebuild(v);
            if (v.phase == DiscoveryPhase.Minigame && challenge != null) AnimateMinigame(v);
        }

        private void Show()
        {
            if (canvas == null) Build();
            open = true;
            canvas.gameObject.SetActive(true);
            SocialUI.Show(group, true);
            window.Play();
            if (handle == null) handle = new SocialPanelHandle(this);
            handle.Open();
            shownVersion = -1;
        }

        private void Hide()
        {
            open = false;
            if (group != null) SocialUI.Show(group, false);
            if (canvas != null) canvas.gameObject.SetActive(false);
            handle?.Close();
            if (soul != null && !soul.IsDiscovering) soul.DismissDiscovery();
        }

        // ------------------------------------------------------------------ content per phase
        private void Rebuild(DiscoveryView v)
        {
            shownVersion = v.version;
            window.Title.text = string.IsNullOrEmpty(v.sourceName) ? "Discovery" : v.sourceName;
            window.Subtitle.text = string.IsNullOrEmpty(v.tierName) ? "A source of knowledge" : v.tierName;
            ringRoot.gameObject.SetActive(v.phase == DiscoveryPhase.Minigame);
            sealRow.gameObject.SetActive(v.phase == DiscoveryPhase.Minigame);
            optionList.gameObject.SetActive(v.phase == DiscoveryPhase.Riddle);
            resultRoot.gameObject.SetActive(!v.Active);
            giveUpButton.gameObject.SetActive(v.Active);
            closeButton.gameObject.SetActive(!v.Active);
            SocialUI.Clear(optionList);
            SocialUI.Clear(resultRoot);
            submitted = false;
            presses.Clear();
            challenge = null;
            switch (v.phase)
            {
                case DiscoveryPhase.Minigame:
                    BuildMinigame(v);
                    break;
                case DiscoveryPhase.Riddle:
                    SetStatus(v.steps > 1 ? $"Riddle {v.step} of {v.steps}" : "Riddle", RuneUI.Accent);
                    body.text = v.text;
                    for (int i = 0; i < v.options.Count; i++)
                    {
                        int index = i;
                        RuneButton b = RuneUI.Row(optionList, 54f, null, false, 12f);
                        b.onClick.AddListener(() => Answer(index, b));
                        b.name = "Option " + (i + 1);
                        Letter(b.face, i);
                        TextMeshProUGUI t = RuneUI.Label(b.face, v.options[i], 17f, RuneUI.Text);
                        t.textWrappingMode = TextWrappingModes.Normal;
                        t.overflowMode = TextOverflowModes.Ellipsis;
                        t.enableAutoSizing = true;
                        t.fontSizeMin = 12.5f;
                        t.fontSizeMax = 17f;
                        InventoryUIFactory.Size(t, -1f, 44f, 1f);
                    }
                    footer.text = "Choose carefully: a wrong answer burns this source for this concept. " +
                                  "Escape only hides this window; walking away or giving up counts as a wrong answer.";
                    break;
                case DiscoveryPhase.Learned:
                    SetStatus("Discovered", RuneUI.Good);
                    Medallion(RuneUI.Good, RuneIcon.Sparkle, true);
                    if (!string.IsNullOrEmpty(v.learnedName))
                    {
                        TextMeshProUGUI name = RuneUI.Label(resultRoot, v.learnedName, 30f, RuneUI.Text, FontStyles.Bold, TextAlignmentOptions.Center);
                        name.textWrappingMode = TextWrappingModes.Normal;
                        InventoryUIFactory.Size(name, -1f, 40f, 1f);
                        RuneUI.Glow(name, RuneUI.A(RuneUI.Good, 0.4f));
                    }
                    body.text = v.result;
                    footer.text = "The concept is yours for good. It is available for synthesis.";
                    break;
                default:
                    SetStatus("The source falls silent", RuneUI.Bad);
                    Medallion(RuneUI.Faint, v.burned ? RuneIcon.Lock : RuneIcon.Close, false);
                    body.text = v.result;
                    footer.text = v.burned ? "Seek another dungeon with the same kind of knowledge." : "";
                    break;
            }
        }

        private void SetStatus(string text, Color color)
        {
            status.text = text;
            status.color = color;
        }

        /// <summary>A riddle answer's letter (A, B, C...) in a small gold circle.</summary>
        private static void Letter(Transform parent, int index)
        {
            Image circle = RuneUI.Rounded("Letter", parent, RuneUI.A(RuneUI.Accent, 0.14f), 13);
            InventoryUIFactory.Size(circle, 26f, 26f, 0f);
            RuneUI.OutlineOver(circle.transform, RuneUI.A(RuneUI.Accent, 0.6f), 13, 1.3f);
            TextMeshProUGUI t = RuneUI.Label(circle.transform, ((char)('A' + index % 26)).ToString(), 14f, RuneUI.Accent, FontStyles.Bold,
                TextAlignmentOptions.Center);
            InventoryUIFactory.Stretch(t.rectTransform);
        }

        /// <summary>The ending's medallion: a ring of runes around an icon (turning and with rising motes when something was learned).</summary>
        private void Medallion(Color color, RuneIcon icon, bool alive)
        {
            RectTransform holder = InventoryUIFactory.Rect("Medallion", resultRoot);
            InventoryUIFactory.Size(holder, -1f, 150f, 1f);
            if (alive)
            {
                RuneMotes motes = UITheme.Area("Motes", holder, Vector2.zero, Vector2.one).gameObject.AddComponent<RuneMotes>();
                motes.color = RuneUI.Good;
                motes.maxAlpha = 0.3f;
            }
            Image glow = RuneUI.Img("Glow", holder, HudStyle.Glow(), RuneUI.A(color, alive ? 0.22f : 0.08f));
            UITheme.Place(glow.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-90f, -90f), new Vector2(90f, 90f));
            Image ring = RuneUI.Img("Ring", holder, RuneUIArt.RuneRing, RuneUI.A(color, alive ? 0.7f : 0.35f));
            UITheme.Place(ring.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-66f, -66f), new Vector2(66f, 66f));
            if (alive) ring.gameObject.AddComponent<RuneSpin>().degreesPerSecond = 8f;
            Image mark = RuneUI.Img("Icon", holder, RuneUIArt.Icon(icon), color);
            UITheme.Place(mark.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-24f, -24f), new Vector2(24f, 24f));
            if (!alive) return;
            RunePulse p = mark.gameObject.AddComponent<RunePulse>();
            p.target = mark;
            p.low = 0.75f;
            p.high = 1f;
            p.grow = 0.08f;
        }

        private void BuildMinigame(DiscoveryView v)
        {
            challenge = v.challenge;
            startedAt = Time.unscaledTime;
            SetStatus("Seal the glyphs", RuneUI.Accent);
            status.text = "Seal the glyphs  " + Ink.Muted($"<size=75%>({v.attemptsLeft} {(v.attemptsLeft == 1 ? "try" : "tries")} left)</size>");
            body.text = "A marker circles the rune. Click <b>Seal</b> while it is inside the lit arc.";
            footer.text = "Only the clicks you make here are reported; the server checks the timing.";
            foreach (Image a in arcs) if (a != null) Destroy(a.gameObject);
            foreach (Image d in dots) if (d != null) Destroy(d.gameObject);
            arcs.Clear();
            dots.Clear();
            if (challenge == null || challenge.nodes == null) return;
            for (int i = 0; i < challenge.nodes.Count; i++)
            {
                TraceNode n = challenge.nodes[i];
                Image arc = HudStyle.Image("Target " + i, ringRoot, RuneUI.A(RuneUI.Arcane, 0.9f), HudStyle.Ring());
                arc.raycastTarget = false;
                Center(arc.rectTransform);
                arc.rectTransform.sizeDelta = new Vector2(Radius * 2f + 24f, Radius * 2f + 24f);
                arc.rectTransform.anchoredPosition = Vector2.zero;
                arc.type = Image.Type.Filled;
                arc.fillMethod = Image.FillMethod.Radial360;
                arc.fillOrigin = (int)Image.Origin360.Top;
                arc.fillClockwise = true;
                arc.fillAmount = Mathf.Clamp(n.width, 0.01f, 1f);
                arc.rectTransform.localEulerAngles = new Vector3(0f, 0f, -(n.center - n.width * 0.5f) * 360f);
                arcs.Add(arc);
                // A glyph mark at the target's centre numbers the glyphs.
                Image dot = RuneUI.Img("Glyph " + i, ringRoot, RuneUIArt.Icon(RuneIcon.Diamond), Color.white);
                Center(dot.rectTransform);
                dot.rectTransform.sizeDelta = new Vector2(18f, 18f);
                dot.rectTransform.anchoredPosition = OnCircle(n.center, Radius + 30f);
                dots.Add(dot);
            }
            marker.SetAsLastSibling(); // the marker passes over the arcs
            RefreshArcs();
        }

        private void RefreshArcs()
        {
            for (int i = 0; i < arcs.Count; i++)
            {
                bool current = i == presses.Count;
                bool done = i < presses.Count;
                arcs[i].color = done ? RuneUI.A(RuneUI.Faint, 0.25f) : current ? RuneUI.Arcane : RuneUI.A(RuneUI.Arcane, 0.25f);
                if (i < dots.Count) dots[i].color = done ? RuneUI.Good : current ? RuneUI.Text : RuneUI.A(RuneUI.Text, 0.3f);
            }
            sealButton.Text = presses.Count < (challenge != null ? challenge.nodes.Count : 0)
                ? $"Seal glyph {presses.Count + 1} / {challenge.nodes.Count}" : "Judging…";
        }

        private void AnimateMinigame(DiscoveryView v)
        {
            float t = Time.unscaledTime - startedAt;
            marker.anchoredPosition = OnCircle(RuneTraceMinigame.MarkerAt(challenge, t), Radius);
            bool waiting = submitted || presses.Count >= challenge.nodes.Count;
            sealButton.interactable = !waiting && t < challenge.timeLimit;
            if (t >= challenge.timeLimit && !submitted) Submit(); // time is up: report what was sealed (a short report fails the try)
        }

        private static void Center(RectTransform rt)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
        }

        private static Vector2 OnCircle(float fraction, float radius)
        {
            float a = fraction * Mathf.PI * 2f;
            return new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * radius;
        }

        // ------------------------------------------------------------------ actions
        private void Seal()
        {
            if (challenge == null || submitted || presses.Count >= challenge.nodes.Count) return;
            presses.Add(Time.unscaledTime - startedAt);
            RefreshArcs();
            if (presses.Count >= challenge.nodes.Count) Submit();
        }

        private void Submit()
        {
            if (submitted || soul == null) return;
            submitted = true;
            RefreshArcs();
            // A report shorter than the challenge is judged as it is: a failed try.
            if (presses.Count == 0) presses.Add(challenge != null ? challenge.timeLimit : 0f);
            soul.RequestDiscoveryMinigame(presses);
        }

        private void Answer(int index, RuneButton chosen)
        {
            if (soul == null) return;
            if (chosen != null) chosen.Chosen = true; // the answer given stays lit while the server judges it
            foreach (Button b in optionList.GetComponentsInChildren<Button>()) b.interactable = false;
            soul.RequestDiscoveryAnswer(index);
        }

        private void GiveUp()
        {
            if (soul != null) soul.RequestDiscoveryAbandon();
        }

        private void CloseResult()
        {
            if (soul != null) soul.DismissDiscovery();
            Hide();
        }

        // ------------------------------------------------------------------ building
        /// <summary>Builds the window without opening it (Edit Mode tests check that it builds).</summary>
        internal Canvas BuildForTests()
        {
            if (canvas == null) Build();
            return canvas;
        }

        private void Build()
        {
            canvas = RuneUI.Canvas("Discovery Window", 73);
            window = RuneUI.Window(canvas.transform, "Discovery", new Vector2(800f, 760f), "Discovery", ClosePanel, null, RuneIcon.Key);
            group = window.Group;

            RectTransform page = RuneUI.Scroll(window.Content, "Discovery", out _, 10f, false, 8);
            page.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.UpperCenter;

            status = RuneUI.Label(page, "", 21f, RuneUI.Accent, FontStyles.SmallCaps | FontStyles.Bold, TextAlignmentOptions.Center);
            status.characterSpacing = 3f;
            InventoryUIFactory.Size(status, -1f, 30f, 1f);
            body = RuneUI.Paragraph(page, "", 18f, RuneUI.Text, FontStyles.Normal, TextAlignmentOptions.Top);

            // The glyph circle: a slow ring of runes, the track, the lit arcs, the glyph marks and the marker.
            ringRoot = InventoryUIFactory.Rect("Ring", page);
            InventoryUIFactory.Size(ringRoot, -1f, 340f, 1f);
            Image runes = RuneUI.Img("Rune Ring", ringRoot, RuneUIArt.RuneRing, RuneUI.A(RuneUI.Arcane, 0.2f));
            Center(runes.rectTransform);
            runes.rectTransform.sizeDelta = new Vector2(Radius * 2f + 96f, Radius * 2f + 96f);
            runes.gameObject.AddComponent<RuneSpin>().degreesPerSecond = 3f;
            Image back = RuneUI.Img("Back", ringRoot, HudStyle.Ring(), RuneUI.A(RuneUI.Line, 0.1f));
            Center(back.rectTransform);
            back.rectTransform.sizeDelta = new Vector2(Radius * 2f + 24f, Radius * 2f + 24f);
            Image heart = RuneUI.Img("Heart", ringRoot, RuneUIArt.Icon(RuneIcon.Key), RuneUI.A(RuneUI.Arcane, 0.45f));
            Center(heart.rectTransform);
            heart.rectTransform.sizeDelta = new Vector2(44f, 44f);
            RunePulse beat = heart.gameObject.AddComponent<RunePulse>();
            beat.target = heart;
            beat.low = 0.3f;
            beat.high = 0.6f;
            marker = InventoryUIFactory.Rect("Marker", ringRoot);
            Center(marker);
            marker.sizeDelta = new Vector2(24f, 24f);
            Image halo = RuneUI.Img("Glow", marker, HudStyle.Glow(), RuneUI.A(RuneUI.Energy, 0.55f));
            Center(halo.rectTransform);
            halo.rectTransform.sizeDelta = new Vector2(64f, 64f);
            Image dotImage = RuneUI.Img("Dot", marker, HudStyle.Circle(), RuneUI.Energy);
            InventoryUIFactory.Stretch(dotImage.rectTransform);

            sealRow = UITheme.Row("Seal Row", page, 58f, 0f);
            sealRow.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            UITheme.Spacer(sealRow);
            sealButton = RuneUI.Button(sealRow, "Seal", Seal, RuneButtonKind.Primary, false, 380f, 54f, RuneIcon.Sparkle);
            sealButton.name = "Seal";
            if (sealButton.label is TextMeshProUGUI sl) sl.fontSizeMax = 21f;
            UITheme.Spacer(sealRow);

            optionList = UITheme.Column("Options", page, 0, 8f);
            resultRoot = UITheme.Column("Result", page, 0, 8f);

            footer = RuneUI.Label(window.Footer, "", 14f, RuneUI.Muted, FontStyles.Italic);
            footer.textWrappingMode = TextWrappingModes.Normal;
            footer.overflowMode = TextOverflowModes.Ellipsis;
            footer.enableAutoSizing = true;
            footer.fontSizeMin = 11.5f;
            footer.fontSizeMax = 14f;
            InventoryUIFactory.Size(footer, -1f, 44f, 1f);
            giveUpButton = RuneUI.Button(window.Footer, "Give up", GiveUp, RuneButtonKind.Danger, false, 150f);
            giveUpButton.name = "Give Up";
            closeButton = RuneUI.Button(window.Footer, "Close", CloseResult, RuneButtonKind.Primary, false, 150f);
            closeButton.name = "Close";

            SocialUI.Show(group, false);
            canvas.gameObject.SetActive(false);
        }
    }
}
