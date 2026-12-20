using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RuneMagic
{
    /// <summary>
    /// The Spelling System's overlay (design spec 16.5): the letters a spell asks for, shown large above the ability bar while the player
    /// presses them. It is a HUD-level canvas, not a window: gameplay input stays live (the keys it asks for are never movement or
    /// ability keys), nothing is blocked and the cursor is not touched.
    /// <list type="bullet">
    /// <item><b>Accessible:</b> big letters on keys; the state of every letter is shown by a shape and a word (<c>&gt;</c> now, <c>OK</c>, <c>X</c> wrong key,
    /// <c>MISS</c> with the letter struck through) and by an outline style (thick around the key to press now), besides a colour-blind-safe
    /// blue / orange; a key that was hit sits pressed down; the time left is a bar and a number; optional short tones for right and wrong
    /// keys (Spelling Balance ▸ Sound Cues, generated, no assets).</item>
    /// <item><b>Layout-safe:</b> the keys are physical Key values; the letter shown is the one on the player's own layout.</item>
    /// <item><b>Only reads the keys of the sequence:</b> any other key (walking, other actions) is ignored, so moving while casting is not a mistake.</item>
    /// </list>
    /// It only records: the key presses (relative to the first prompt) go to the server, which validates and scores them
    /// (<see cref="RuneSoul.SubmitSpelling"/>); what it shows of the result is what the server says. Created automatically. The look is the
    /// Runebound one (<see cref="RuneUI"/>): a warm card with a gold frame, the keys as keycaps on it.
    /// </summary>
    public class SpellingOverlay : MonoBehaviour
    {
        // Blue and orange read the same for the common colour vision deficiencies; every state also has a word and an outline style.
        private static readonly Color Blue = new Color(0.20f, 0.52f, 1f, 1f);
        private static readonly Color Orange = new Color(1f, 0.62f, 0.10f, 1f);
        // A missed key: orange dimmed into the card (opaque, so the key's lip never shows through it).
        private static readonly Color MissedKey = Color.Lerp(RuneUI.Base, Orange, 0.5f);

        // The keys: a cap on a darker lip, like a key on a keyboard; a key that was hit sits down on its lip.
        private const float KeyHeight = 120f;
        private const float Lip = 6f;
        private const float Pressed = 4f;
        private const int KeyRadius = RuneUI.RadiusCard;
        private const float KeyGap = 12f;
        private const float RowWidth = 860f; // what the letters may take of the card, with room for the outline and the larger current key

        private Canvas canvas;
        private CanvasGroup group;
        private RuneFadeIn fade;
        private TextMeshProUGUI title, status, timeText, footer;
        private RectTransform cellRow, limitFill, windowFill, beatDot;
        private Image focus;
        private readonly List<Cell> cells = new List<Cell>();

        private RuneSoul soul;
        private bool running;
        private int runSeq;
        private float startedAt;
        private SpellingParams view;
        private List<string> letters;
        private List<string> pool;
        private SpellingTracker tracker;
        private readonly List<SpellingPress> presses = new List<SpellingPress>();
        private bool submitted;
        private float hideAt;
        private float wrongFlashUntil;
        private int lastWrong = -1;
        private AudioSource audioSource;
        private AudioClip hitCue, wrongCue, goodCue, badCue;

        private sealed class Cell
        {
            public RectTransform root;
            public Image box, lip, ring;
            public TextMeshProUGUI letter, mark;
            public float ringWidth = -1f;
            public bool pressed;
        }

        private static RuneCatalog Catalog => RuneMagicDatabase.Instance.Catalog;

        /// <summary>Is a sequence being asked for on this machine?</summary>
        public static bool IsActive { get; private set; }

        private void OnDisable()
        {
            IsActive = false;
            running = false;
            if (canvas != null) canvas.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (canvas == null) return;
            if (Application.isPlaying) Destroy(canvas.gameObject);
            else DestroyImmediate(canvas.gameObject);
        }

        private void Update()
        {
            soul = RuneSoul.Local;
            if (soul == null || !soul.View.runeUser)
            {
                Hide();
                return;
            }
            SpellingView v = soul.SpellingView;
            if (v.state == SpellingState.Active && v.seq != runSeq && v.letters.Count > 0)
                StartRun(v);
            if (running) Run(v);
            else if (canvas != null && canvas.gameObject.activeSelf && Time.unscaledTime >= hideAt) Hide();
        }

        // ------------------------------------------------------------------ a sequence
        private void StartRun(SpellingView v)
        {
            if (canvas == null) Build();
            runSeq = v.seq;
            letters = new List<string>(v.letters);
            pool = new List<string>(soul.SpellingPoolKeys);
            foreach (string l in letters) if (!pool.Contains(l)) pool.Add(l); // the asked-for letters are always accepted
            view = new SpellingParams
            {
                letters = letters.Count, windows = new List<float>(v.windows), totalLimit = v.totalLimit, rhythm = v.rhythm, tempo = v.tempo,
                tolerance = v.tolerance, model = v.model, maxMistakes = v.maxMistakes,
            };
            tracker = new SpellingTracker(view, letters);
            presses.Clear();
            submitted = false;
            lastWrong = -1;
            startedAt = Time.realtimeSinceStartup;
            running = true;
            IsActive = true;
            BuildCells(letters.Count);
            title.text = string.IsNullOrEmpty(v.spellName) ? "Spell it!" : $"<b>{v.spellName}</b><color={RuneUI.Hex(RuneUI.Muted)}>  —  spell it!</color>";
            canvas.gameObject.SetActive(true);
            fade.Play(); // a quick fade in (at once with reduced motion)
            hideAt = float.MaxValue;
            status.text = "";
            status.color = RuneUI.Accent;
            footer.text = "";
            footer.color = RuneUI.Muted;
            EnsureAudio(v.soundCues);
        }

        private void Run(SpellingView v)
        {
            float now = Time.realtimeSinceStartup - startedAt;
            if (v.seq == runSeq && v.state != SpellingState.Active)
            {
                // The server has the last word (it cancelled the sequence, or it has already scored it).
                Finish(v);
                return;
            }
            CombatEntity e = soul.Entity;
            if (e != null && (e.IsDead || e.IsStunned || e.IsSilenced))
            {
                status.text = "Your concentration is broken.";
                status.color = RuneUI.Warn;
                running = false;
                IsActive = false;
                hideAt = Time.unscaledTime + 1f;
                return;
            }
            if (!submitted)
            {
                tracker.Advance(now);
                bool typing = UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject != null &&
                              UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject.GetComponent<TMP_InputField>() != null;
                int before = tracker.Outcome.wrongKeys;
                foreach (string key in pool)
                {
                    if (typing || !SpellingKeyProvider.PressedThisFrame(key)) continue; // a text field has the keys (chat, a name field)
                    // One key at a time, and never two closer than the server accepts (two keys in one frame, a bounce): the first counts.
                    float last = presses.Count > 0 ? presses[presses.Count - 1].t : 0f;
                    if (now - last < Catalog.Spelling.minPressInterval + 0.01f) break;
                    int stepBefore = tracker.Step;
                    int hitsBefore = tracker.Outcome.hits;
                    presses.Add(new SpellingPress(key, now));
                    tracker.Press(key, now);
                    if (tracker.Outcome.hits > hitsBefore) Cue(hitCue);
                    else if (tracker.Outcome.wrongKeys > before)
                    {
                        lastWrong = stepBefore;
                        wrongFlashUntil = Time.unscaledTime + 0.25f;
                        Cue(wrongCue);
                    }
                    before = tracker.Outcome.wrongKeys;
                    if (tracker.Over) break;
                }
                bool outOfTime = now > tracker.Limit + SpellingEvaluator.TimingSlack;
                if (tracker.Over || outOfTime)
                {
                    tracker.Finish();
                    submitted = true;
                    float end = Mathf.Max(now, presses.Count > 0 ? presses[presses.Count - 1].t : 0f);
                    soul.SubmitSpelling(runSeq, end, presses);
                }
            }
            Draw(now);
        }

        private void Finish(SpellingView v)
        {
            running = false;
            IsActive = false;
            Draw(float.MaxValue);
            status.text = v.message;
            if (v.state == SpellingState.Succeeded)
            {
                footer.text = $"Performance {v.performance * 100f:0}%" + (v.speedBonus ? "   FAST BONUS" : "");
                status.color = RuneUI.Good;
                footer.color = RuneUI.Energy;
                Cue(goodCue);
            }
            else if (v.state == SpellingState.Failed)
            {
                footer.text = "The spell failed.";
                status.color = RuneUI.Bad;
                footer.color = RuneUI.Bad;
                Cue(badCue);
            }
            else
            {
                footer.text = "";
                status.color = RuneUI.Muted;
            }
            hideAt = Time.unscaledTime + 1.6f;
        }

        private void Hide()
        {
            running = false;
            IsActive = false;
            if (canvas != null && canvas.gameObject.activeSelf) canvas.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ drawing
        private void Draw(float now)
        {
            SpellingOutcome o = tracker.Outcome;
            int focusIndex = -1;
            bool focusWrong = false;
            for (int i = 0; i < cells.Count; i++)
            {
                SpellingStep s = o.steps[i];
                bool current = running && i == tracker.Step && !tracker.Over;
                Cell c = cells[i];
                string label = SpellingKeyProvider.Label(letters[i]);
                Color key, text, ring;
                string mark;
                float outline;
                bool pressed = false;
                if (s.state == SpellingStepState.Hit)
                {
                    key = Blue; text = Color.white; mark = s.offBeat ? "OK (off beat)" : "OK"; outline = 2f; ring = RuneUI.A(RuneUI.Text, 0.6f);
                    pressed = true;
                    c.letter.text = label;
                }
                else if (s.state == SpellingStepState.Missed)
                {
                    key = MissedKey; text = RuneUI.Text; mark = "MISS"; outline = 2f; ring = Orange;
                    c.letter.text = "<s>" + label + "</s>";
                }
                else if (current)
                {
                    bool wrong = lastWrong == i && Time.unscaledTime < wrongFlashUntil;
                    key = wrong ? Orange : RuneUI.Paper;
                    text = RuneUI.Ink;
                    mark = wrong ? "X" : ">";
                    outline = 6f; // thick: the letter to press now
                    ring = wrong ? RuneUI.Text : Blue;
                    c.letter.text = label;
                    focusIndex = i;
                    focusWrong = wrong;
                }
                else
                {
                    key = RuneUI.PanelHi; text = RuneUI.Muted; mark = ""; outline = 1f; ring = RuneUI.A(RuneUI.Faint, 0.55f);
                    c.letter.text = label;
                }
                c.box.color = key;
                c.lip.color = new Color(key.r * 0.55f, key.g * 0.55f, key.b * 0.55f, 1f);
                c.letter.color = text;
                c.mark.text = mark;
                c.mark.color = text;
                SetRing(c, outline);
                c.ring.color = ring;
                SetPressed(c, pressed);
                c.root.localScale = current ? new Vector3(1.12f, 1.12f, 1f) : Vector3.one;
            }

            // A soft light behind the key to press now (orange while it flashes for a wrong key).
            focus.gameObject.SetActive(focusIndex >= 0);
            if (focusIndex >= 0)
            {
                focus.rectTransform.anchoredPosition = cells[focusIndex].root.anchoredPosition;
                Color g = focusWrong ? Orange : Blue;
                focus.color = new Color(g.r, g.g, g.b, focus.color.a);
            }

            float limit = Mathf.Max(0.01f, tracker.Limit == float.MaxValue ? view.EffectiveLimit : tracker.Limit);
            float left = Mathf.Max(0f, limit - Mathf.Min(now, limit));
            limitFill.anchorMax = new Vector2(Mathf.Clamp01(left / limit), 1f);
            if (running && !tracker.Over)
            {
                float window = Mathf.Max(0.01f, view.WindowOf(tracker.Step));
                float inWindow = Mathf.Clamp01(1f - (now - tracker.StepOpen) / window);
                windowFill.anchorMax = new Vector2(inWindow, 1f);
                timeText.text = $"{left:0.0} s";
            }
            else
            {
                windowFill.anchorMax = new Vector2(0f, 1f);
                timeText.text = "";
            }
            int mistakes = o.Mistakes;
            string allowed = view.model == SpellingFailureModel.Strict ? "no mistakes allowed" : $"{mistakes} / {view.maxMistakes} mistakes allowed";
            if (running)
            {
                status.text = view.model == SpellingFailureModel.Strict ? $"Strict: one mistake fails the spell ({mistakes} so far)" : $"Mistakes {mistakes} of {view.maxMistakes} allowed";
                footer.text = view.rhythm ? "Keep the beat" : "";
            }
            else if (string.IsNullOrEmpty(status.text)) status.text = allowed;
            // The beat marker: a dot that moves along the time bar, for spells that ask for rhythm.
            beatDot.gameObject.SetActive(running && view.rhythm);
            if (running && view.rhythm)
            {
                float phase = Mathf.Repeat(now, Mathf.Max(0.05f, view.tempo)) / Mathf.Max(0.05f, view.tempo);
                beatDot.anchorMin = beatDot.anchorMax = new Vector2(phase, 0.5f);
            }
        }

        // The outline around a whole key, its line just outside the key's edge (the sprite's line starts one pixel in).
        private static void SetRing(Cell c, float width)
        {
            if (Mathf.Approximately(c.ringWidth, width)) return;
            c.ringWidth = width;
            c.ring.sprite = RuneUIArt.Outline(KeyRadius + Mathf.RoundToInt(width * 0.5f), width);
            float pad = 1f + width;
            c.ring.rectTransform.offsetMin = new Vector2(-pad, -pad);
            c.ring.rectTransform.offsetMax = new Vector2(pad, pad);
        }

        private static void SetPressed(Cell c, bool pressed)
        {
            if (c.pressed == pressed) return;
            c.pressed = pressed;
            RectTransform r = c.box.rectTransform;
            r.offsetMin = new Vector2(0f, pressed ? Lip - Pressed : Lip);
            r.offsetMax = new Vector2(0f, pressed ? -Pressed : 0f);
        }

        // ------------------------------------------------------------------ building
        private void Build()
        {
            canvas = UITheme.Canvas("Spelling Overlay", 60, null);
            if (Application.isPlaying) DontDestroyOnLoad(canvas.gameObject);

            RectTransform card = InventoryUIFactory.Rect("Spelling", canvas.transform);
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 0.30f);
            card.pivot = new Vector2(0.5f, 0f);
            card.sizeDelta = new Vector2(960f, 324f);
            card.anchoredPosition = Vector2.zero;
            group = card.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false; // never in the way of the mouse
            group.interactable = false;
            fade = card.gameObject.AddComponent<RuneFadeIn>();
            fade.group = group;

            // The card: a soft shadow, the warm body with a fine grain and a sheen on top, a fine gold frame. Nothing catches the pointer.
            Image shadow = RuneUI.Img("Shadow", card, RuneUIArt.Shadow, new Color(0f, 0f, 0f, 0.5f), Image.Type.Sliced);
            float inset = RuneArtPixels.ShadowInset;
            UITheme.Place(shadow.rectTransform, Vector2.zero, Vector2.one, new Vector2(-inset, -inset - 8f), new Vector2(inset, inset - 8f));
            Image body = RuneUI.Rounded("Body", card, RuneUI.A(RuneUI.Base, 0.95f), RuneUI.RadiusWindow);
            InventoryUIFactory.Stretch(body.rectTransform);
            Image grain = RuneUI.Img("Grain", card, RuneUIArt.Grain, new Color(1f, 0.95f, 0.85f, 0.035f), Image.Type.Tiled);
            InventoryUIFactory.Stretch(grain.rectTransform, 6f, 6f);
            Image sheen = RuneUI.Img("Sheen", card, RuneUIArt.Sheen, RuneUI.A(RuneUI.Accent, 0.07f));
            UITheme.Place(sheen.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(3f, -120f), new Vector2(-3f, -3f));
            Image frame = RuneUI.Img("Frame", card, RuneUIArt.Frame, RuneUI.A(RuneUI.Line, 0.45f), Image.Type.Sliced);
            InventoryUIFactory.Stretch(frame.rectTransform, 8f, 8f);

            RectTransform layout = InventoryUIFactory.Rect("Layout", card);
            InventoryUIFactory.Stretch(layout);
            VerticalLayoutGroup v = InventoryUIFactory.Vertical(layout.gameObject, 0, 8f, false);
            v.padding = new RectOffset(30, 30, 18, 18);

            // The title between two fading gold lines: "Spell name — spell it!".
            RectTransform head = UITheme.Row("Header", layout, 36f, 10f);
            HorizontalLayoutGroup hh = head.GetComponent<HorizontalLayoutGroup>();
            hh.childForceExpandHeight = false;
            hh.childAlignment = TextAnchor.MiddleCenter;
            Image leftLine = RuneUI.Img("Line", head, RuneUIArt.FadeLine, RuneUI.A(RuneUI.Line, 0.35f));
            InventoryUIFactory.Size(leftLine, 40f, 3f, 1f);
            RuneUI.Icon(head, RuneIcon.Sparkle, RuneUI.Accent, 16f);
            title = RuneUI.Label(head, "", 24f, RuneUI.Accent, FontStyles.SmallCaps, TextAlignmentOptions.Center);
            title.name = "Title";
            title.characterSpacing = 2f;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(title, -1f, 34f, 0f); // as wide as its text: the lines take the rest
            RuneUI.Glow(title, RuneUI.A(RuneUI.Amber, 0.5f));
            RuneUI.Icon(head, RuneIcon.Sparkle, RuneUI.Accent, 16f);
            Image rightLine = RuneUI.Img("Line", head, RuneUIArt.FadeLine, RuneUI.A(RuneUI.Line, 0.35f));
            rightLine.rectTransform.localScale = new Vector3(-1f, 1f, 1f); // bright next to the title
            InventoryUIFactory.Size(rightLine, 40f, 3f, 1f);

            // The keys, centred (placed by BuildCells), with the light behind the current one.
            cellRow = InventoryUIFactory.Rect("Letters", layout);
            InventoryUIFactory.Size(cellRow, -1f, 138f, 1f);
            focus = RuneUI.Img("Focus", cellRow, HudStyle.Glow(), RuneUI.A(Blue, 0.4f));
            focus.rectTransform.anchorMin = focus.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            focus.rectTransform.sizeDelta = new Vector2(200f, KeyHeight + 90f);
            RunePulse pulse = focus.gameObject.AddComponent<RunePulse>();
            pulse.target = focus;
            pulse.low = 0.22f;
            pulse.high = 0.5f;
            pulse.seconds = 1.6f;
            pulse.grow = 0.05f;
            focus.gameObject.SetActive(false);

            // The time: the current key's window (blue) over the total time (gold), the seconds left beside them.
            RectTransform timing = UITheme.Row("Timing", layout, 30f, 14f);
            HorizontalLayoutGroup th = timing.GetComponent<HorizontalLayoutGroup>();
            th.childForceExpandHeight = false;
            RectTransform bars = InventoryUIFactory.Rect("Bars", timing);
            VerticalLayoutGroup bv = InventoryUIFactory.Vertical(bars.gameObject, 0, 6f, false);
            bv.childAlignment = TextAnchor.MiddleCenter;
            InventoryUIFactory.Size(bars, -1f, 30f, 1f);
            windowFill = Bar(bars, "This key", Blue, 12f, out _);
            limitFill = Bar(bars, "Total time", RuneUI.A(RuneUI.Accent, 0.9f), 8f, out RectTransform limitTrack);
            timeText = RuneUI.Label(timing, "", 24f, RuneUI.Text, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            timeText.name = "Time";
            timeText.textWrappingMode = TextWrappingModes.NoWrap;
            InventoryUIFactory.Size(timeText, 96f, 30f, 0f);

            status = RuneUI.Label(layout, "", 19f, RuneUI.Accent, FontStyles.Normal, TextAlignmentOptions.Center);
            status.name = "Status";
            status.enableAutoSizing = true;
            status.fontSizeMin = 12f;
            status.fontSizeMax = 19f;
            InventoryUIFactory.Size(status, -1f, 26f, 1f);
            footer = RuneUI.Label(layout, "", 17f, RuneUI.Muted, FontStyles.Italic, TextAlignmentOptions.Center);
            footer.name = "Footer";
            footer.enableAutoSizing = true;
            footer.fontSizeMin = 11f;
            footer.fontSizeMax = 17f;
            InventoryUIFactory.Size(footer, -1f, 22f, 1f);

            // The beat: an orange dot with a dark rim, riding along the total time bar.
            beatDot = InventoryUIFactory.Rect("Beat", limitTrack);
            beatDot.sizeDelta = new Vector2(20f, 20f);
            Image rim = RuneUI.Img("Rim", beatDot, HudStyle.Circle(), RuneUI.Base);
            InventoryUIFactory.Stretch(rim.rectTransform);
            Image dot = RuneUI.Img("Dot", beatDot, HudStyle.Circle(), Orange);
            InventoryUIFactory.Stretch(dot.rectTransform, 4f, 4f);
            beatDot.gameObject.SetActive(false);
            canvas.gameObject.SetActive(false);
        }

        // A bar that empties to the left: a sunken rounded track and a fill whose right anchor is the share left.
        private static RectTransform Bar(Transform parent, string name, Color fill, float height, out RectTransform track)
        {
            int radius = Mathf.Max(2, Mathf.RoundToInt(height * 0.5f));
            Image back = RuneUI.Rounded(name + " bar", parent, RuneUI.Sunken, radius);
            InventoryUIFactory.Size(back, -1f, height, 1f);
            RuneUI.OutlineOver(back.transform, RuneUI.A(RuneUI.Line, 0.12f), radius, 1f);
            RectTransform area = InventoryUIFactory.Rect("Fill Area", back.transform);
            InventoryUIFactory.Stretch(area, 1f, 1f);
            Image f = RuneUI.Rounded(name, area, fill, Mathf.Max(2, radius - 1));
            RectTransform r = f.rectTransform;
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
            track = back.rectTransform;
            return r;
        }

        private void BuildCells(int count)
        {
            for (int i = cellRow.childCount - 1; i >= 0; i--)
            {
                GameObject old = cellRow.GetChild(i).gameObject;
                if (focus != null && old == focus.gameObject) continue;
                old.SetActive(false);
                if (Application.isPlaying) Destroy(old);
                else DestroyImmediate(old);
            }
            cells.Clear();
            int n = Mathf.Max(1, count);
            float size = Mathf.Clamp((RowWidth - KeyGap * (n - 1)) / n, 44f, 120f);
            float step = size + KeyGap;
            for (int i = 0; i < count; i++)
            {
                RectTransform root = InventoryUIFactory.Rect("Letter " + (i + 1), cellRow);
                root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
                root.sizeDelta = new Vector2(size, KeyHeight);
                root.anchoredPosition = new Vector2((i - (count - 1) * 0.5f) * step, 0f);

                Image ring = RuneUI.Img("Outline", root, null, Color.clear, Image.Type.Sliced);
                ring.rectTransform.anchorMin = Vector2.zero;
                ring.rectTransform.anchorMax = Vector2.one;
                Image lip = RuneUI.Rounded("Lip", root, RuneUI.Sunken, KeyRadius);
                InventoryUIFactory.Stretch(lip.rectTransform);
                Image box = RuneUI.Rounded("Key", root, RuneUI.PanelHi, KeyRadius);
                RectTransform br = box.rectTransform;
                br.anchorMin = Vector2.zero;
                br.anchorMax = Vector2.one;
                br.offsetMin = new Vector2(0f, Lip);
                br.offsetMax = Vector2.zero;
                Image gloss = RuneUI.Img("Gloss", box.transform, RuneUIArt.Sheen, new Color(1f, 1f, 1f, 0.12f));
                UITheme.Place(gloss.rectTransform, new Vector2(0f, 0.5f), Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, -5f));

                TextMeshProUGUI letter = RuneUI.Label(box.transform, "", size * 0.62f, RuneUI.Muted, FontStyles.Bold, TextAlignmentOptions.Center);
                letter.name = "Letter";
                letter.textWrappingMode = TextWrappingModes.NoWrap;
                RectTransform lr = letter.rectTransform;
                lr.anchorMin = new Vector2(0f, 0.28f);
                lr.anchorMax = Vector2.one;
                lr.offsetMin = lr.offsetMax = Vector2.zero;
                TextMeshProUGUI mark = RuneUI.Label(box.transform, "", 17f, RuneUI.Muted, FontStyles.Bold, TextAlignmentOptions.Center);
                mark.name = "Mark";
                mark.enableAutoSizing = true; // "OK (off beat)" on a narrow key
                mark.fontSizeMin = 9f;
                mark.fontSizeMax = 17f;
                RectTransform mr = mark.rectTransform;
                mr.anchorMin = Vector2.zero;
                mr.anchorMax = new Vector2(1f, 0.28f);
                mr.offsetMin = new Vector2(3f, 2f);
                mr.offsetMax = new Vector2(-3f, 0f);

                var cell = new Cell { root = root, box = box, lip = lip, ring = ring, letter = letter, mark = mark };
                SetRing(cell, 1f);
                cells.Add(cell);
            }
            focus.rectTransform.sizeDelta = new Vector2(size + 90f, KeyHeight + 90f);
            focus.transform.SetAsFirstSibling(); // behind every key
        }

        /// <summary>Builds the overlay with four keys, hidden, without a soul (Edit Mode tests: it must build without errors).</summary>
        internal Canvas BuildForTests()
        {
            if (canvas == null) Build();
            BuildCells(4);
            return canvas;
        }

        // ------------------------------------------------------------------ sound cues (generated: no assets)
        private void EnsureAudio(bool enabled)
        {
            if (!enabled) { audioSource = null; return; }
            if (audioSource == null)
            {
                if (!gameObject.TryGetComponent(out audioSource)) audioSource = gameObject.AddComponent<AudioSource>();
                audioSource.spatialBlend = 0f;
                audioSource.playOnAwake = false;
            }
            if (hitCue == null)
            {
                hitCue = Tone("spelling-hit", 880f, 0.07f);
                wrongCue = Tone("spelling-wrong", 196f, 0.16f);
                goodCue = Tone("spelling-good", 1320f, 0.22f);
                badCue = Tone("spelling-bad", 130f, 0.30f);
            }
        }

        private void Cue(AudioClip clip)
        {
            if (audioSource != null && clip != null) GameAudio.PlayOn(audioSource, clip, 0.5f, AudioCategory.UI);
        }

        private static AudioClip Tone(string name, float hz, float seconds)
        {
            const int rate = 44100;
            int n = Mathf.Max(1, (int)(rate * seconds));
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float fade = Mathf.Min(1f, i / (rate * 0.005f)) * Mathf.Min(1f, (n - i) / (rate * 0.03f));
                data[i] = Mathf.Sin(2f * Mathf.PI * hz * i / rate) * 0.4f * fade;
            }
            AudioClip clip = AudioClip.Create(name, n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
