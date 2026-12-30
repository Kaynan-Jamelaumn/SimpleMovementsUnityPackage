using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace RuneMagic
{
    /// <summary>
    /// The Rune Synthesis window (design spec 11.1): the nine steps of a synthesis for a rune user.
    /// <list type="number">
    /// <item>Purpose (intention) · 2. Desired effect · 3. Input runes · 4. One concept from each rune · 5. Order · 6. Energy of
    /// each rune · 7. Review of the estimated requirements · 8. Confirm · 9. Result.</item>
    /// </list>
    /// Each rune shows its energy, rank, quality and the concepts the player has discovered; the soul's condition and what it
    /// asks (how many runes, how complex an effect) are shown; a synthesis that could destroy runes or collapse the soul asks
    /// for a second confirmation. A rank advancement of seven runes of one kind needs no formula, so it skips to the energy.
    /// <para>The window only <b>asks</b>: every choice is made in a <see cref="SynthesisDraft"/> (pure, tested), previewed with
    /// <see cref="RuneSoul.PreviewSynthesis"/> (exactly what the server will say) and sent with
    /// <see cref="RuneSoul.RequestSynthesis"/>; the server decides, chooses the chance and answers with a result.</para>
    /// Opened from the Rune Soul window's Synthesis button, or by the input action named in Settings ▸ Synthesis Action
    /// ("Synthesis") of the Input Actions asset (no key is fixed in code). Pointer UI; Escape closes it. Only rune users can
    /// open it. Created automatically.
    /// It looks like an enchanter's table (<see cref="RuneUI"/>): the steps as a row of numbered marks at the top, the step on
    /// the left, and the formula so far written on a parchment note on the right.
    /// </summary>
    public class SynthesisWindow : MonoBehaviour, IGameplayPanel
    {
        private static SynthesisWindow instance;

        private GlobalInputBinding toggle;
        private Canvas canvas;
        private CanvasGroup group;
        private RuneWindow window;
        private SocialPanelHandle handle;
        private bool open;

        private TextMeshProUGUI stepKicker, stepTitle, sideMaking, sideSoul;
        private RuneMessage message;
        private RectTransform modeBar, stepBar, content, sideRunes;
        private RuneButton backButton, nextButton;
        private readonly List<RuneButton> modeButtons = new List<RuneButton>();
        private static readonly SynthesisMode[] Modes = { SynthesisMode.Spell, SynthesisMode.CompositeRune, SynthesisMode.RankAdvancement };

        // state
        private RuneSoul soul;
        private SynthesisDraft draft = new SynthesisDraft();
        private SynthesisStep step = SynthesisStep.Intention;
        private SynthesisEnv env;
        private SynthesisPreview preview;
        private bool previewDirty = true;
        private bool onlySupported = true;
        private int shownRunes = -1, shownVersion = -1;
        private string stepBarKey = "";
        private string shownCondition = "";
        private bool waiting;
        private float waitUntil;
        private int seenReport, seenMessage;
        private float confirmUntil;
        private string note = "";
        private bool builtOnce;
        private SynthesisStep builtStep;
        private string sideKey = "";
        private readonly List<TextMeshProUGUI> sideEnergy = new List<TextMeshProUGUI>();

        // widgets of the step being shown (rebuilt with it)
        private readonly List<EnergyRow> energyRows = new List<EnergyRow>();
        private TextMeshProUGUI reviewText, confirmWarning, estimateLabel;
        private GameObject estimateBlock;
        private RectTransform estimateBand;
        private RuneButton confirmButton;

        private sealed class EnergyRow
        {
            public int index;
            public Slider slider;
            public TextMeshProUGUI value, status;
        }

        public string PanelName => "Rune Synthesis";

        /// <summary>Is the window open?</summary>
        public static bool IsOpen => instance != null && instance.open;

        /// <summary>Opens or closes the window for the local player.</summary>
        public static void Toggle()
        {
            if (instance == null) return;
            if (instance.open) instance.Close();
            else instance.Open();
        }

        /// <summary>Opens the window for the local player (the Rune Soul window's button).</summary>
        public static void Show()
        {
            if (instance != null && !instance.open) instance.Open();
        }

        public void ClosePanel() => Close();

        private static RuneCatalog Catalog => RuneMagicDatabase.Instance.Catalog;

        private static RuneInk Ink => RuneUI.OnDark;

        private void OnEnable()
        {
            instance = this;
            if (!Application.isBatchMode) // a headless server has no player to open it
                toggle = RuneMagicInput.Global(RuneMagicInput.SynthesisAction, "Rune Synthesis", this);
        }

        private void OnDisable()
        {
            if (instance == this) instance = null;
            toggle?.Dispose();
            toggle = null;
            if (open) Close();
        }

        private void OnDestroy()
        {
            if (canvas == null) return;
            if (Application.isPlaying) Destroy(canvas.gameObject);
            else DestroyImmediate(canvas.gameObject);
        }

        private void Update()
        {
            if (toggle != null && toggle.Pressed)
                Toggle();
            if (!open)
                return;
            if (soul == null || !soul.View.runeUser)
            {
                Close();
                return;
            }
            Refresh(false);
        }

        // ------------------------------------------------------------------ open / close
        public void Open()
        {
            RuneSoul s = RuneSoul.Local;
            if (s == null || !s.View.runeUser)
            {
                PlayerActions.Say("Only rune users (Mages) can synthesize runes.");
                return;
            }
            soul = s;
            if (canvas == null) Build();
            RuneSoulWindow.CloseWindow();
            open = true;
            canvas.gameObject.SetActive(true);
            SocialUI.Show(group, true);
            window.Play();
            if (handle == null) handle = new SocialPanelHandle(this);
            handle.Open();
            seenReport = soul.LastReport.seq;
            seenMessage = soul.View.messageSeq;
            waiting = false;
            note = "";
            message.Show("");
            env = MakeEnv();
            draft.Sanitize(env);
            if (step == SynthesisStep.Result) step = draft.FirstIncomplete(env); // a result is not kept across openings
            if (!draft.Steps(env).Contains(step)) step = draft.Steps(env)[0];
            builtOnce = false;
            Refresh(true);
        }

        public void Close()
        {
            open = false;
            waiting = false;
            if (group != null) SocialUI.Show(group, false);
            if (canvas != null) canvas.gameObject.SetActive(false);
            handle?.Close();
        }

        private SynthesisEnv MakeEnv() => new SynthesisEnv(Catalog, soul.SynthesisSnapshot(), soul.BuildSynthesisContext());

        // ------------------------------------------------------------------ refreshing
        private void Refresh(bool force)
        {
            RuneSoulView v = soul.View;
            if (soul.LastReport.seq != seenReport)
            {
                // The server answered: the result (also when it arrives after another message).
                seenReport = soul.LastReport.seq;
                waiting = false;
                step = SynthesisStep.Result;
                force = true;
            }
            else if (waiting)
            {
                if (v.messageSeq != seenMessage)
                {
                    // Refused: nothing was spent; the reason is the soul's latest message.
                    waiting = false;
                    seenMessage = v.messageSeq;
                    note = v.message;
                    step = SynthesisStep.Confirm;
                    force = true;
                }
                else if (Time.unscaledTime > waitUntil)
                {
                    waiting = false;
                    note = "The server did not answer. Check your connection and try again.";
                    step = SynthesisStep.Confirm;
                    force = true;
                }
            }
            if (confirmUntil > 0f && Time.unscaledTime > confirmUntil)
            {
                // The second confirmation lapsed: only the button's label changes (the name field must keep what is typed in it).
                confirmUntil = 0f;
                UpdateDynamic();
            }
            bool runesChanged = force || soul.RunesVersion != shownRunes;
            bool viewChanged = force || soul.Version != shownVersion;
            if (!runesChanged && !viewChanged)
                return;
            shownRunes = soul.RunesVersion;
            shownVersion = soul.Version;
            env = MakeEnv();
            // What the steps offer depends on the runes and on the soul's condition (which effects, how many runes); the rest of
            // the soul's view (integrity ticking up) only updates texts, so that a slider being dragged is never rebuilt under the hand.
            string condition = soul.View.conditionId ?? "";
            bool conditionChanged = condition != shownCondition;
            shownCondition = condition;
            if (runesChanged && step != SynthesisStep.Result)
                draft.Sanitize(env);
            if (!draft.Steps(env).Contains(step)) step = draft.Steps(env)[0];
            previewDirty = true;
            if (runesChanged || conditionChanged)
                Rebuild();
            Apply();
        }

        /// <summary>Updates what changes without rebuilding the step: texts, the step bar, the buttons, the preview.</summary>
        private void Apply()
        {
            RuneSoulView v = soul.View;
            string t = Ink.textHex;
            window.Subtitle.text = $"Soul <color={t}>{v.integrity:0.#} / {v.maxIntegrity:0.#}</color>" +
                                   (string.IsNullOrEmpty(v.conditionName) ? "" : " · " + v.conditionName) +
                                   (v.collapseLocked ? " " + Ink.Bad("(collapsed)") : "") +
                                   $"   ·   Slots <color={t}>{v.usedSlots} / {v.capacity}</color>";
            if (previewDirty)
            {
                preview = draft.runes.Count > 0 ? soul.PreviewSynthesis(draft.BuildRequest(env)) : null;
                previewDirty = false;
            }
            UpdateSide();
            UpdateModes();
            UpdateStepBar();
            UpdateFooter();
            UpdateDynamic();
        }

        private void UpdateModes()
        {
            for (int i = 0; i < modeButtons.Count && i < Modes.Length; i++)
                modeButtons[i].Chosen = Modes[i] == draft.mode;
        }

        private void MarkChanged()
        {
            previewDirty = true;
            Apply();
        }

        // ------------------------------------------------------------------ navigation
        private void GoTo(SynthesisStep target)
        {
            step = target;
            confirmUntil = 0f;
            note = "";
            Rebuild();
            previewDirty = true;
            Apply();
        }

        private bool CanGo(SynthesisStep target)
        {
            if (target == SynthesisStep.Result || waiting) return false;
            foreach (SynthesisStep s in draft.Steps(env))
            {
                if (s == target) return true;
                if (s == SynthesisStep.Review || s == SynthesisStep.Confirm || s == SynthesisStep.Result) break;
                if (!draft.Check(env, s, out _)) return false;
            }
            return false;
        }

        private bool CanNext(out string why)
        {
            why = "";
            if (step == SynthesisStep.Review)
            {
                if (preview != null && preview.CanAttempt) return true;
                why = preview != null ? preview.message : "Choose the runes first.";
                return false;
            }
            return draft.Check(env, step, out why);
        }

        private void Next()
        {
            if (!CanNext(out string why))
            {
                note = why;
                message.Show(why, RuneMessage.Tone.Warn);
                return;
            }
            GoTo(draft.Next(env, step));
        }

        private void Back() => GoTo(draft.Previous(env, step));

        private void NewSynthesis(bool keepFormula)
        {
            SynthesisEnv e = MakeEnv();
            if (!keepFormula)
            {
                draft = new SynthesisDraft { mode = draft.mode };
                step = draft.Steps(e)[0];
            }
            else
            {
                draft.name = "";
                draft.Sanitize(e);
                step = draft.Steps(e).Contains(SynthesisStep.Runes) ? SynthesisStep.Runes : draft.Steps(e)[0];
            }
            note = "";
            Refresh(true);
        }

        private void UpdateFooter()
        {
            bool result = step == SynthesisStep.Result;
            bool confirm = step == SynthesisStep.Confirm;
            backButton.gameObject.SetActive(!result && draft.Previous(env, step) != step && !waiting);
            nextButton.gameObject.SetActive(!result && !confirm);
            if (nextButton.gameObject.activeSelf)
            {
                bool can = CanNext(out string why);
                nextButton.interactable = can;
                nextButton.Text = step == SynthesisStep.Review ? "Continue" : "Next";
                if (note.Length > 0) message.Show(note, RuneMessage.Tone.Warn);
                else message.Show(can ? "" : why);
            }
            else message.Show(note, RuneMessage.Tone.Warn);
        }

        /// <summary>The steps as a row of numbered marks joined by lines: done, the current one, the ones to come.</summary>
        private void UpdateStepBar()
        {
            List<SynthesisStep> steps = draft.Steps(env);
            var key = new StringBuilder();
            foreach (SynthesisStep s in steps) key.Append((int)s).Append(s == step ? '*' : CanGo(s) ? '+' : '-');
            key.Append(waiting ? 'w' : 'n');
            if (key.ToString() != stepBarKey)
            {
                stepBarKey = key.ToString();
                SocialUI.Clear(stepBar);
                int current = steps.IndexOf(step);
                for (int i = 0; i < steps.Count; i++)
                {
                    SynthesisStep s = steps[i];
                    SynthesisStep captured = s;
                    if (i > 0)
                    {
                        Image link = RuneUI.Img("Link", stepBar, null, i <= current ? RuneUI.A(RuneUI.Accent, 0.55f) : RuneUI.A(RuneUI.Line, 0.16f));
                        LayoutElement le = InventoryUIFactory.Size(link, 8f, 2f, 1f);
                        le.minWidth = 6f;
                    }
                    bool isCurrent = s == step;
                    StepMark(stepBar, i + 1, StepName(s), isCurrent, i < current, !isCurrent && CanGo(s), () => GoTo(captured));
                }
            }
            bool early = step == SynthesisStep.Intention || step == SynthesisStep.Effect || step == SynthesisStep.Runes;
            modeBar.gameObject.SetActive(early && !waiting);
        }

        private static void StepMark(Transform parent, int number, string name, bool current, bool done, bool reachable, UnityAction onClick)
        {
            RuneButton b = RuneUI.Row(parent, 34f, onClick, false, 8f);
            b.kind = RuneButtonKind.Quiet; // a mark, not a card: it lights up only under the pointer
            b.Refresh();
            b.interactable = reachable;
            b.name = "Step " + name;
            HorizontalLayoutGroup h = b.face.GetComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(5, 10, 0, 0);
            h.childAlignment = TextAnchor.MiddleLeft;

            Color ring = current ? RuneUI.Accent : done ? RuneUI.A(RuneUI.Accent, 0.7f) : RuneUI.A(RuneUI.Line, reachable ? 0.5f : 0.18f);
            Image circle = RuneUI.Rounded("Mark", b.face, current ? RuneUI.Accent : done ? RuneUI.A(RuneUI.Accent, 0.16f) : RuneUI.A(RuneUI.Sunken, 0.9f), 12);
            InventoryUIFactory.Size(circle, 24f, 24f, 0f);
            RuneUI.OutlineOver(circle.transform, ring, 12, 1.5f);
            if (done && !current)
            {
                Image check = RuneUI.Img("Check", circle.transform, RuneUIArt.Icon(RuneIcon.Check), RuneUI.Accent);
                InventoryUIFactory.Stretch(check.rectTransform, 5f, 5f);
            }
            else
            {
                TextMeshProUGUI n = RuneUI.Label(circle.transform, number.ToString(), 13f,
                    current ? RuneUI.C(RuneArtPixels.Tokens.PrimaryLabel) : reachable ? RuneUI.Text : RuneUI.Faint, FontStyles.Bold, TextAlignmentOptions.Center);
                InventoryUIFactory.Stretch(n.rectTransform);
            }
            TextMeshProUGUI label = RuneUI.Label(b.face, name, 14.5f, current ? RuneUI.Accent : done || reachable ? RuneUI.Text : RuneUI.Faint,
                current ? FontStyles.Bold : FontStyles.Normal);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            float w = Mathf.Ceil(label.GetPreferredValues(name).x) + 2f;
            InventoryUIFactory.Size(label, w, 20f, 0f);
            LayoutElement le = InventoryUIFactory.Size(b, 5f + 24f + 8f + w + 10f, 34f, 0f);
            le.minHeight = 34f;
        }

        private static string StepName(SynthesisStep s)
        {
            switch (s)
            {
                case SynthesisStep.Intention: return "Purpose";
                case SynthesisStep.Effect: return "Effect";
                case SynthesisStep.Runes: return "Runes";
                case SynthesisStep.Concepts: return "Concepts";
                case SynthesisStep.Order: return "Order";
                case SynthesisStep.Energy: return "Energy";
                case SynthesisStep.Review: return "Review";
                case SynthesisStep.Confirm: return "Confirm";
                default: return "Result";
            }
        }

        private static RuneIcon ModeIcon(SynthesisMode m) =>
            m == SynthesisMode.Spell ? RuneIcon.Sparkle : m == SynthesisMode.CompositeRune ? RuneIcon.Diamond : RuneIcon.ChevronUp;

        // ------------------------------------------------------------------ the side note: the formula so far
        private void UpdateSide()
        {
            RuneCatalog c = Catalog;
            RuneInk ink = RuneUI.OnPaper;
            bool pure = draft.IsPure(env);
            var sb = new StringBuilder();
            RuneUI.Fact(sb, ink, "Making", "<b>" + SynthesisDraft.ModeName(draft.mode) + "</b>");
            if (!pure)
            {
                IntentionDef intention = c.Intention(draft.intentionId);
                DesiredEffectDef effect = c.Effect(draft.effectId);
                RuneUI.Fact(sb, ink, "Purpose", intention != null ? intention.Name : ink.Faint("not chosen"));
                RuneUI.Fact(sb, ink, "Effect", effect != null ? effect.Name : ink.Faint("not chosen"));
            }
            else sb.Append(ink.Muted("Seven runes of one kind need no formula.")).Append('\n');
            RuneUI.Section(sb, ink, "Runes, in order");
            if (draft.runes.Count == 0) sb.Append(ink.Faint("none yet"));
            sideMaking.text = sb.ToString().TrimEnd('\n');

            // The runes, one line each with its sigil; rebuilt only when the formula changes (energies are updated in place).
            var key = new StringBuilder();
            key.Append(pure ? 'p' : 'f').Append(shownRunes).Append('|');
            foreach (DraftRune d in draft.runes) key.Append(d.runeInstanceId).Append(':').Append(d.conceptId).Append('|');
            if (key.ToString() != sideKey)
            {
                sideKey = key.ToString();
                SocialUI.Clear(sideRunes);
                sideEnergy.Clear();
                for (int i = 0; i < draft.runes.Count; i++)
                {
                    DraftRune d = draft.runes[i];
                    RuneInstance r = env.s.Rune(d.runeInstanceId);
                    RectTransform row = UITheme.Row("Rune " + (i + 1), sideRunes, 40f, 8f);
                    row.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
                    TextMeshProUGUI n = RuneUI.Label(row, (i + 1).ToString(), 14f, RuneUI.Gilded, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
                    InventoryUIFactory.Size(n, 16f, 20f, 0f);
                    if (r != null) RuneUI.Sigil(row, 26f, true).Show(r.runeId, RuneUI.Readable(ColorOf(r), true), 0.2f);
                    RectTransform text = UITheme.Column("Text", row, 0, 0f);
                    InventoryUIFactory.Size(text, -1f, 38f, 1f);
                    text.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
                    TextMeshProUGUI name = RuneUI.Label(text, r != null ? RuneRules.DisplayName(c, r) : "?", 14.5f, RuneUI.Ink, FontStyles.Bold);
                    name.textWrappingMode = TextWrappingModes.NoWrap;
                    name.overflowMode = TextOverflowModes.Ellipsis;
                    InventoryUIFactory.Size(name, -1f, 19f, 1f);
                    string concept = ConceptName(d);
                    if (concept.Length > 0)
                    {
                        TextMeshProUGUI cn = RuneUI.Label(text, concept, 12.5f, RuneUI.InkMuted, FontStyles.Italic);
                        cn.textWrappingMode = TextWrappingModes.NoWrap;
                        cn.overflowMode = TextOverflowModes.Ellipsis;
                        InventoryUIFactory.Size(cn, -1f, 16f, 1f);
                    }
                    TextMeshProUGUI e = RuneUI.Label(row, "", 14f, ink.energy, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
                    InventoryUIFactory.Size(e, 52f, 20f, 0f);
                    sideEnergy.Add(e);
                }
            }
            for (int i = 0; i < sideEnergy.Count && i < draft.runes.Count; i++)
                sideEnergy[i].text = $"{draft.runes[i].energy:N0}";

            var soulLines = new StringBuilder();
            foreach (string line in SynthesisDraft.SoulRequirementLines(env)) soulLines.Append(line).Append('\n');
            sideSoul.text = soulLines.ToString().TrimEnd('\n');
        }

        private Color ColorOf(RuneInstance r) => RuneUI.RuneColor(Catalog, r.runeId, r.IsComposite ? r.composite.alignments : null);

        /// <summary>The name of the concept chosen for a rune of the formula ("" when none or a pure advancement).</summary>
        private string ConceptName(DraftRune d)
        {
            if (draft.IsPure(env) || string.IsNullOrEmpty(d.conceptId)) return "";
            ConceptChoice k = draft.Concepts(env, d.runeInstanceId).Find(x => x.id == d.conceptId);
            return k != null ? k.name : "";
        }

        // ------------------------------------------------------------------ building a step
        private void Rebuild()
        {
            SocialUI.Clear(content);
            energyRows.Clear();
            reviewText = confirmWarning = estimateLabel = null;
            estimateBlock = null;
            estimateBand = null;
            confirmButton = null;
            int number = draft.Steps(env).IndexOf(step) + 1;
            int count = draft.Steps(env).Count;
            stepKicker.text = $"Step {number} of {count}";
            stepTitle.text = StepHeading(step);
            switch (step)
            {
                case SynthesisStep.Intention: BuildIntention(); break;
                case SynthesisStep.Effect: BuildEffect(); break;
                case SynthesisStep.Runes: BuildRunes(); break;
                case SynthesisStep.Concepts: BuildConcepts(); break;
                case SynthesisStep.Order: BuildOrder(); break;
                case SynthesisStep.Energy: BuildEnergy(); break;
                case SynthesisStep.Review: BuildReview(); break;
                case SynthesisStep.Confirm: BuildConfirm(); break;
                default: BuildResult(); break;
            }
            // A new step starts at its top; the same step rebuilt (a choice made) keeps its place in the list.
            if (!builtOnce || builtStep != step)
            {
                content.anchoredPosition = Vector2.zero;
                builtOnce = true;
                builtStep = step;
            }
            stepBarKey = "";
        }

        private static string StepHeading(SynthesisStep s)
        {
            switch (s)
            {
                case SynthesisStep.Intention: return "What are you trying to accomplish?";
                case SynthesisStep.Effect: return "What exactly should the magic do?";
                case SynthesisStep.Runes: return "Choose the runes";
                case SynthesisStep.Concepts: return "Choose a concept from each rune";
                case SynthesisStep.Order: return "Arrange the order";
                case SynthesisStep.Energy: return "How much energy does each rune give?";
                case SynthesisStep.Review: return "Review";
                case SynthesisStep.Confirm: return "Confirm";
                default: return "Result";
            }
        }

        private void Intro(string text) => RuneUI.Paragraph(content, text, 15.5f, RuneUI.Muted);

        private static string Clip(string s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s.Substring(0, max - 1).TrimEnd() + "…";

        /// <summary>
        /// A choice of a list: a card with a round mark (filled when chosen), a name with a line or two under it, and an
        /// optional tag at the end.
        /// </summary>
        private RuneButton ChoiceRow(Transform parent, string title, string detail, bool chosen, bool enabled, UnityAction onClick, float height = 68f)
        {
            RuneButton b = RuneUI.Row(parent, height, onClick, false, 12f);
            b.Chosen = chosen;
            b.interactable = enabled;
            Radio(b.face, chosen, enabled);
            RectTransform text = UITheme.Column("Text", b.face, 0, 2f);
            InventoryUIFactory.Size(text, -1f, height - 12f, 1f);
            text.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
            TextMeshProUGUI t = RuneUI.Label(text, title, 16.5f, enabled ? RuneUI.Text : RuneUI.Faint, FontStyles.Bold);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(t, -1f, 21f, 1f);
            if (!string.IsNullOrEmpty(detail))
            {
                bool twoLines = height >= 64f;
                TextMeshProUGUI d = RuneUI.Label(text, detail, 13.5f, RuneUI.Muted, FontStyles.Normal, TextAlignmentOptions.TopLeft);
                d.textWrappingMode = twoLines ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
                d.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(d, -1f, twoLines ? 34f : 18f, 1f);
            }
            return b;
        }

        /// <summary>A round mark: a ring, with a dot in it when chosen.</summary>
        private static void Radio(Transform parent, bool on, bool enabled)
        {
            RectTransform box = InventoryUIFactory.Rect("Mark", parent);
            InventoryUIFactory.Size(box, 20f, 20f, 0f);
            Image ring = RuneUI.Img("Ring", box, RuneUIArt.Outline(8, 1.6f), on ? RuneUI.Accent : RuneUI.A(RuneUI.Line, enabled ? 0.5f : 0.2f), Image.Type.Sliced);
            InventoryUIFactory.Stretch(ring.rectTransform);
            if (!on) return;
            Image dot = RuneUI.Rounded("Dot", box, RuneUI.Accent, 5);
            UITheme.Place(dot.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-5f, -5f), new Vector2(5f, 5f));
        }

        /// <summary>A square mark: a box, with a check in it when chosen (runes are picked several at a time).</summary>
        private static void CheckMark(Transform parent, bool on, bool enabled)
        {
            Image box = RuneUI.Rounded("Mark", parent, on ? RuneUI.A(RuneUI.Accent, 0.18f) : RuneUI.A(RuneUI.Sunken, 0.9f), 6);
            InventoryUIFactory.Size(box, 22f, 22f, 0f);
            RuneUI.OutlineOver(box.transform, on ? RuneUI.Accent : RuneUI.A(RuneUI.Line, enabled ? 0.45f : 0.18f), 6, 1.5f);
            if (!on) return;
            Image check = RuneUI.Img("Check", box.transform, RuneUIArt.Icon(RuneIcon.Check), RuneUI.Accent);
            InventoryUIFactory.Stretch(check.rectTransform, 3f, 3f);
        }

        /// <summary>A rune's place in the formula: its number in a small gold circle.</summary>
        private static void Badge(Transform parent, int number)
        {
            Image circle = RuneUI.Rounded("Badge", parent, RuneUI.A(RuneUI.Accent, 0.14f), 11);
            InventoryUIFactory.Size(circle, 22f, 22f, 0f);
            RuneUI.OutlineOver(circle.transform, RuneUI.A(RuneUI.Accent, 0.55f), 11, 1.2f);
            TextMeshProUGUI n = RuneUI.Label(circle.transform, number.ToString(), 12.5f, RuneUI.Accent, FontStyles.Bold, TextAlignmentOptions.Center);
            InventoryUIFactory.Stretch(n.rectTransform);
        }

        /// <summary>A soft, tinted note across the list (how many runes, a hint).</summary>
        private void Callout(string text, Color color, RuneIcon icon)
        {
            Image bg = RuneUI.Rounded("Callout", content, RuneUI.A(color, 0.08f), RuneUI.RadiusButton);
            RuneUI.OutlineOver(bg.transform, RuneUI.A(color, 0.3f), RuneUI.RadiusButton, 1.2f);
            HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(bg.gameObject, 10f);
            h.padding = new RectOffset(12, 14, 8, 8);
            h.childForceExpandHeight = false;
            RuneUI.Icon(bg.transform, icon, color, 16f);
            TextMeshProUGUI t = RuneUI.Paragraph(bg.transform, text, 15f, color);
            t.lineSpacing = 2f;
            InventoryUIFactory.Size(t, 10f, -1f, 1f); // takes the free width and wraps in it
        }

        private void BuildIntention()
        {
            Intro("The purpose decides which results make sense. Choose one.");
            foreach (IntentionDef it in SynthesisDraft.Intentions(env.c))
            {
                IntentionDef captured = it;
                RuneButton b = ChoiceRow(content, it.Name, Clip(it.description, 150), draft.intentionId == it.id, true, () =>
                {
                    draft.intentionId = captured.id;
                    if (!string.IsNullOrEmpty(draft.effectId) && env.c.IntentionSupport(captured.id, draft.effectId) <= 0f) draft.effectId = "";
                    Rebuild();
                    MarkChanged();
                });
                b.name = "Purpose " + it.id;
            }
        }

        private void BuildEffect()
        {
            RuneUI.Toggle(content, "Show only the effects this purpose supports", onlySupported, x =>
            {
                onlySupported = x;
                Rebuild();
                MarkChanged();
            });
            EffectCategory? last = null;
            foreach (EffectChoice ch in draft.Effects(env, onlySupported))
            {
                if (last != ch.def.category)
                {
                    last = ch.def.category;
                    RuneUI.Header(content, SynthesisDraft.CategoryName(ch.def.category), false, 30f);
                }
                EffectChoice captured = ch;
                string detail = ch.available ? Clip(ch.def.description, 150) : Ink.Bad(ch.reason);
                RuneButton b = ChoiceRow(content, ch.def.Name, detail, draft.effectId == ch.def.id, ch.available, () =>
                {
                    draft.effectId = captured.def.id;
                    Rebuild();
                    MarkChanged();
                });
                b.name = "Effect " + ch.def.id;
                if (ch.available)
                    RuneUI.Chip(b.face, ch.SupportLabel, ch.support >= 0.999f ? RuneUI.Good : ch.support > 0f ? RuneUI.Energy : RuneUI.Bad);
            }
        }

        private void BuildRunes()
        {
            Callout(draft.CountText(env) + $"  Chosen: {draft.runes.Count}.", RuneUI.Accent, RuneIcon.Sparkle);
            List<RuneChoice> choices = draft.RuneChoices(env);
            if (choices.Count == 0)
                RuneUI.Empty(content, RuneIcon.Soul, "You have no runes.", false, "Defeat monsters to find runes and absorb them in the Rune Soul window.");
            RuneCatalog c = env.c;
            foreach (RuneChoice ch in choices)
            {
                RuneChoice captured = ch;
                bool enabled = ch.usable || ch.chosen;
                RuneButton b = RuneUI.Row(content, 64f, () =>
                {
                    if (captured.chosen) draft.Remove(draft.IndexOf(captured.instanceId));
                    else if (!draft.Add(env, captured.instanceId, out string why))
                    {
                        note = why;
                        message.Show(why, RuneMessage.Tone.Warn);
                        return;
                    }
                    note = "";
                    Rebuild();
                    MarkChanged();
                }, false, 12f);
                b.Chosen = ch.chosen;
                b.interactable = enabled;
                b.name = "Rune " + ch.name;
                CheckMark(b.face, ch.chosen, enabled);
                RuneInstance r = env.s.Rune(ch.instanceId);
                if (r != null)
                {
                    Color tint = RuneUI.Readable(RuneUI.RuneColor(c, r.runeId, r.IsComposite ? r.composite.alignments : null), false, false, true);
                    RuneUI.Sigil(b.face, 38f, true).Show(r.runeId, RuneUI.A(tint, enabled ? 1f : 0.5f), ch.chosen ? 0.6f : 0.3f);
                }
                RectTransform text = UITheme.Column("Text", b.face, 0, 2f);
                InventoryUIFactory.Size(text, -1f, 50f, 1f);
                text.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
                TextMeshProUGUI name = RuneUI.Label(text, ch.name, 16.5f, enabled ? RuneUI.Text : RuneUI.Faint, FontStyles.Bold);
                name.textWrappingMode = TextWrappingModes.NoWrap;
                name.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(name, -1f, 21f, 1f);
                string concepts = ch.composite ? "essence" : $"{ch.knownConcepts}/{ch.totalConcepts} concepts known";
                string anchors = ch.anchors.Count > 0 ? $" · anchors {string.Join(", ", ch.anchors)}" : "";
                string line2 = ch.usable ? $"R{ch.rank} · Q{ch.quality:0} · energy {ch.energy:N0}/{ch.maxEnergy:N0} · {concepts}{anchors}" : Ink.Bad(ch.reason);
                TextMeshProUGUI info = RuneUI.Label(text, line2, 13.5f, RuneUI.Muted);
                info.textWrappingMode = TextWrappingModes.NoWrap;
                info.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(info, -1f, 18f, 1f);
            }
        }

        private void BuildConcepts()
        {
            if (draft.IsPure(env))
            {
                RuneUI.Empty(content, RuneIcon.Sparkle, "No concepts to choose: seven runes of one kind only need energy.");
                return;
            }
            Intro("Each rune contributes one concept you have discovered. The concept, not only the rune, decides what it does.");
            for (int i = 0; i < draft.runes.Count; i++)
            {
                int index = i;
                DraftRune d = draft.runes[i];
                RuneInstance r = env.s.Rune(d.runeInstanceId);
                RuneHeading(i, r, "");
                List<ConceptChoice> options = draft.Concepts(env, d.runeInstanceId);
                if (options.Count == 0)
                    RuneUI.Paragraph(content, "You have not discovered any concept of this rune yet. Find knowledge sources in dungeons.", 14.5f, RuneUI.Bad,
                        FontStyles.Italic);
                foreach (ConceptChoice k in options)
                {
                    ConceptChoice captured = k;
                    string desc = k.usable ? Clip(k.description, 150) : Ink.Bad(k.reason);
                    RuneButton b = ChoiceRow(content, k.name, desc, d.conceptId == k.id, k.usable, () =>
                    {
                        draft.SetConcept(env, index, captured.id);
                        Rebuild();
                        MarkChanged();
                    }, 64f);
                    b.name = "Concept " + k.id;
                }
            }
        }

        /// <summary>A rune of the formula as a heading: its number, its sigil, its name and rank, and what follows.</summary>
        private void RuneHeading(int index, RuneInstance r, string extra)
        {
            RectTransform row = UITheme.Row("Rune " + (index + 1), content, 38f, 10f);
            HorizontalLayoutGroup h = row.GetComponent<HorizontalLayoutGroup>();
            h.childForceExpandHeight = false;
            h.padding = new RectOffset(2, 2, 8, 0);
            Badge(row, index + 1);
            if (r != null) RuneUI.Sigil(row, 28f, true).Show(r.runeId, RuneUI.Readable(ColorOf(r), false), 0.4f);
            TextMeshProUGUI t = RuneUI.Label(row, $"<b>{(r != null ? RuneRules.DisplayName(env.c, r) : "?")}</b>  {Ink.Muted($"R{(r != null ? r.rank : 0)}")}{extra}",
                17f, RuneUI.Text);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(t, -1f, 24f, 1f);
        }

        private void BuildOrder()
        {
            Intro("The runes act one after another, first to last. The right sequence is part of your research: swapping runes changes the outcome.");
            for (int i = 0; i < draft.runes.Count; i++)
            {
                int index = i;
                DraftRune d = draft.runes[i];
                RuneInstance r = env.s.Rune(d.runeInstanceId);
                RectTransform row = RuneUI.Tile(content, 56f, false, 12f);
                row.name = "Order Row";
                Badge(row, i + 1);
                if (r != null) RuneUI.Sigil(row, 32f, true).Show(r.runeId, RuneUI.Readable(ColorOf(r), false), 0.35f);
                RectTransform text = UITheme.Column("Text", row, 0, 1f);
                InventoryUIFactory.Size(text, -1f, 44f, 1f);
                text.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
                TextMeshProUGUI name = RuneUI.Label(text, r != null ? RuneRules.DisplayName(env.c, r) : "?", 16.5f, RuneUI.Text, FontStyles.Bold);
                name.textWrappingMode = TextWrappingModes.NoWrap;
                name.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(name, -1f, 21f, 1f);
                string concept = ConceptName(d);
                if (concept.Length > 0)
                {
                    TextMeshProUGUI cn = RuneUI.Label(text, concept, 13.5f, RuneUI.Muted, FontStyles.Italic);
                    cn.textWrappingMode = TextWrappingModes.NoWrap;
                    cn.overflowMode = TextOverflowModes.Ellipsis;
                    InventoryUIFactory.Size(cn, -1f, 18f, 1f);
                }
                RuneButton up = RuneUI.IconButton(row, RuneIcon.ChevronUp, () => { draft.Move(index, -1); Rebuild(); MarkChanged(); }, false, 34f,
                    RuneButtonKind.Secondary);
                up.name = "Up";
                up.interactable = i > 0;
                RuneButton down = RuneUI.IconButton(row, RuneIcon.ChevronDown, () => { draft.Move(index, 1); Rebuild(); MarkChanged(); }, false, 34f,
                    RuneButtonKind.Secondary);
                down.name = "Down";
                down.interactable = i < draft.runes.Count - 1;
            }
        }

        private void BuildEnergy()
        {
            Intro("Runes need not be fully charged. Giving more is not always better: too little cannot work, too much makes a rune overpower the others.");
            for (int i = 0; i < draft.runes.Count; i++)
            {
                int index = i;
                DraftRune d = draft.runes[i];
                RuneInstance r = env.s.Rune(d.runeInstanceId);
                float held = r != null ? r.energy : 0f;
                RectTransform card = RuneUI.Card(content, "Energy " + (i + 1), 14, 6f);

                RectTransform head = UITheme.Row("Head", card, 32f, 10f);
                head.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
                Badge(head, i + 1);
                if (r != null) RuneUI.Sigil(head, 28f, true).Show(r.runeId, RuneUI.Readable(ColorOf(r), false, false, true), 0.4f);
                string concept = ConceptName(d);
                TextMeshProUGUI name = RuneUI.Label(head, $"<b>{(r != null ? RuneRules.DisplayName(env.c, r) : "?")}</b>" +
                                                          (concept.Length > 0 ? "  " + Ink.Muted("— " + concept) : "") + "  " + Ink.Faint($"holds {held:N0}"),
                    16f, RuneUI.Text);
                name.textWrappingMode = TextWrappingModes.NoWrap;
                name.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(name, -1f, 22f, 1f);
                TextMeshProUGUI value = RuneUI.Label(head, "", 19f, RuneUI.Energy, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
                InventoryUIFactory.Size(value, 80f, 24f, 0f);

                RectTransform controls = UITheme.Row("Controls", card, 34f, 10f);
                controls.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
                float max = Mathf.Max(1f, Mathf.Floor(held));
                Slider slider = RuneUI.Slider(controls, 0f, max, 0f, true);
                slider.SetValueWithoutNotify(Mathf.Clamp(d.energy, 0f, slider.maxValue));
                slider.name = "Energy";
                var er = new EnergyRow { index = i, slider = slider, value = value };
                slider.onValueChanged.AddListener(x =>
                {
                    draft.SetEnergy(env, index, x);
                    MarkChanged();
                });
                RuneButton least = RuneUI.Button(controls, "Least", () =>
                {
                    if (preview != null && index < preview.requirements.Count) draft.SetEnergy(env, index, preview.requirements[index].minEnergy);
                    MarkChanged();
                }, RuneButtonKind.Quiet, false, 84f, 32f);
                least.name = "Min";
                RuneButton all = RuneUI.Button(controls, "All", () => { draft.SetEnergy(env, index, held); MarkChanged(); }, RuneButtonKind.Secondary, false, 64f, 32f);
                all.name = "All";

                er.status = RuneUI.Label(card, "", 14f, RuneUI.Muted);
                er.status.textWrappingMode = TextWrappingModes.Normal;
                InventoryUIFactory.Size(er.status, -1f, 18f, 1f);
                energyRows.Add(er);
            }
        }

        private void BuildReview()
        {
            // The estimate as a band on a scale of 0 to 100, then everything the preview can tell.
            RectTransform est = UITheme.Column("Estimate", content, 0, 6f);
            est.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(0, 0, 2, 6);
            estimateBlock = est.gameObject;
            RectTransform head = UITheme.Row("Head", est, 24f, 8f);
            head.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            TextMeshProUGUI l = RuneUI.Label(head, "Estimated result", 14f, RuneUI.Muted, FontStyles.SmallCaps | FontStyles.Bold);
            l.characterSpacing = 4f;
            InventoryUIFactory.Size(l, -1f, 20f, 1f);
            estimateLabel = RuneUI.Label(head, "", 19f, RuneUI.Accent, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            InventoryUIFactory.Size(estimateLabel, 200f, 24f, 0f);
            Image track = RuneUI.Rounded("Scale", est, RuneUI.Sunken, 7);
            InventoryUIFactory.Size(track, -1f, 14f, 1f);
            RuneUI.OutlineOver(track.transform, RuneUI.A(RuneUI.Line, 0.12f), 7, 1f);
            for (int q = 1; q < 4; q++)
            {
                Image tick = RuneUI.Img("Tick", track.transform, null, RuneUI.A(RuneUI.Line, 0.14f));
                UITheme.Place(tick.rectTransform, new Vector2(q * 0.25f, 0f), new Vector2(q * 0.25f, 1f), new Vector2(-0.5f, 2f), new Vector2(0.5f, -2f));
            }
            Image band = RuneUI.Rounded("Band", track.transform, RuneUI.Accent, 6);
            estimateBand = band.rectTransform;
            Image gloss = RuneUI.Img("Gloss", band.transform, RuneUIArt.Sheen, new Color(1f, 1f, 1f, 0.25f));
            UITheme.Place(gloss.rectTransform, new Vector2(0f, 0.45f), Vector2.one, new Vector2(2f, 0f), new Vector2(-2f, -1f));
            reviewText = RuneUI.Paragraph(content, "", 15.5f, RuneUI.Text);
        }

        private void BuildConfirm()
        {
            Intro("Everything is decided. The result depends on the magic as well as on your choices.");
            if (!draft.IsPure(env))
            {
                TextMeshProUGUI l = RuneUI.Label(content, "Give it a name (optional)", 14f, RuneUI.Muted, FontStyles.SmallCaps | FontStyles.Bold);
                l.characterSpacing = 3f;
                InventoryUIFactory.Size(l, -1f, 22f, 1f);
                TMP_InputField field = RuneUI.Input(content, "A name for the result", 40, 46f);
                field.name = "Name";
                field.SetTextWithoutNotify(draft.name ?? "");
                field.onValueChanged.AddListener(x => draft.name = x ?? "");
            }
            confirmWarning = RuneUI.Paragraph(content, "", 15.5f, RuneUI.Bad);
            RectTransform row = UITheme.Row("Synthesize Row", content, 58f, 0f);
            row.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            UITheme.Spacer(row);
            confirmButton = RuneUI.Button(row, "Synthesize", Confirm, RuneButtonKind.Primary, false, 420f, 54f, RuneIcon.Sparkle);
            confirmButton.name = "Synthesize";
            if (confirmButton.label is TextMeshProUGUI cl) cl.fontSizeMax = 20f;
            UITheme.Spacer(row);
        }

        private void BuildResult()
        {
            SynthesisReport r = soul.LastReport;
            if (waiting || !r.HasResult)
            {
                RectTransform box = UITheme.Column("Waiting", content, 0, 14f);
                VerticalLayoutGroup v = box.GetComponent<VerticalLayoutGroup>();
                v.childAlignment = TextAnchor.UpperCenter;
                v.padding = new RectOffset(0, 0, 36, 0);
                if (waiting)
                {
                    // A rune circle turning while the server decides.
                    RectTransform holder = InventoryUIFactory.Rect("Circle", box);
                    InventoryUIFactory.Size(holder, -1f, 130f, 1f);
                    Image circle = RuneUI.Img("Ring", holder, RuneUIArt.RuneRing, RuneUI.A(RuneUI.Accent, 0.55f));
                    UITheme.Place(circle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-62f, -62f), new Vector2(62f, 62f));
                    circle.gameObject.AddComponent<RuneSpin>().degreesPerSecond = 40f;
                    Image spark = RuneUI.Img("Spark", holder, RuneUIArt.Icon(RuneIcon.Sparkle), RuneUI.Accent);
                    UITheme.Place(spark.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-16f, -16f), new Vector2(16f, 16f));
                    RunePulse p = spark.gameObject.AddComponent<RunePulse>();
                    p.target = spark;
                    p.low = 0.5f;
                    p.high = 1f;
                    p.seconds = 1.6f;
                    p.grow = 0.12f;
                }
                RuneUI.Paragraph(box, waiting ? "Waiting for the result…" : "No synthesis yet.", 18f, RuneUI.Muted, FontStyles.Italic, TextAlignmentOptions.Top);
                return;
            }
            Color tier = TierColor(r.Tier);
            string title = r.Tier == SynthesisTier.Perfect ? "Perfect synthesis" : r.Tier == SynthesisTier.Successful ? "Successful synthesis"
                : r.Tier == SynthesisTier.Flawed ? "Flawed synthesis" : "Complete failure" + (string.IsNullOrEmpty(r.severity) ? "" : $" ({r.severity.ToLowerInvariant()})");

            // The outcome: a medallion in the tier's colour, the title, the score and a meter that fills to it.
            RectTransform top = UITheme.Row("Outcome", content, 92f, 18f);
            top.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            RectTransform medal = InventoryUIFactory.Rect("Medallion", top);
            InventoryUIFactory.Size(medal, 84f, 84f, 0f);
            Image ring = RuneUI.Img("Ring", medal, RuneUIArt.RuneRing, RuneUI.A(tier, 0.6f));
            InventoryUIFactory.Stretch(ring.rectTransform);
            if (r.Tier == SynthesisTier.Perfect || r.Tier == SynthesisTier.Successful) ring.gameObject.AddComponent<RuneSpin>().degreesPerSecond = 6f;
            RuneIcon icon = r.Tier == SynthesisTier.Perfect ? RuneIcon.Sparkle : r.Tier == SynthesisTier.Successful ? RuneIcon.Check
                : r.Tier == SynthesisTier.Flawed ? RuneIcon.Diamond : RuneIcon.Close;
            Image mark = RuneUI.Img("Icon", medal, RuneUIArt.Icon(icon), tier);
            UITheme.Place(mark.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-20f, -20f), new Vector2(20f, 20f));
            RectTransform naming = UITheme.Column("Naming", top, 0, 4f);
            InventoryUIFactory.Size(naming, -1f, 84f, 1f);
            naming.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
            TextMeshProUGUI head = RuneUI.Label(naming, title, 27f, tier, FontStyles.Bold | FontStyles.SmallCaps);
            head.characterSpacing = 2f;
            head.textWrappingMode = TextWrappingModes.NoWrap;
            head.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(head, -1f, 34f, 1f);
            RuneUI.Glow(head, RuneUI.A(tier, 0.45f));
            TextMeshProUGUI score = RuneUI.Label(naming, $"Synthesis Quality Score <b>{r.score:0.#}%</b>" + (r.faltered ? "  " + Ink.Warn("(the magic faltered)") : ""),
                17f, RuneUI.Text);
            InventoryUIFactory.Size(score, -1f, 24f, 1f);
            RuneMeter meter = RuneUI.Meter(content, tier, 10f);
            meter.Value = Mathf.Clamp01(r.score / 100f);

            var sb = new StringBuilder();
            if (r.Output == SynthesisOutput.Spell) sb.Append($"You made the spell <b>{r.name}</b> (rank {r.rank}). Its runes stay in your soul and anchor it.\n");
            else if (r.Output == SynthesisOutput.Rune) sb.Append($"You made the rune <b>{r.name}</b> (rank {r.rank}). The runes you used are gone.\n");
            else sb.Append("Nothing was made.\n");
            if (r.Output != SynthesisOutput.None)
            {
                sb.Append(Ink.Muted("Power ")).Append($"{r.power:0}").Append(Ink.Muted(" · stability ")).Append($"{r.stability:0}")
                    .Append(Ink.Muted(" · energy cost ")).Append($"×{r.energyCost:0.##}").Append(Ink.Muted(" · quality ")).Append($"{r.quality:0}");
                if (r.controlPenalty > 0f) sb.Append(Ink.Muted(" · ")).Append(Ink.Warn($"harder to control ({r.controlPenalty * 100f:0}%)"));
                sb.Append('\n');
            }
            if (r.flaws.Count > 0) sb.Append(Ink.Warn("Flaws:")).Append(' ').Append(string.Join(", ", r.flaws)).Append('\n');
            if (r.sideEffects.Count > 0) sb.Append(Ink.Warn("Side effects:")).Append(' ').Append(string.Join(", ", r.sideEffects)).Append('\n');
            sb.Append(Ink.Muted("Energy used ")).Append($"{r.energyConsumed:N0}");
            if (r.energyLost > 0.5f) sb.Append(Ink.Muted(" · ")).Append(Ink.Bad($"lost {r.energyLost:N0}"));
            sb.Append('\n');
            if (r.soulDamage > 0.05f)
                sb.Append(Ink.Muted("Soul Integrity lost: ")).Append(Ink.Bad($"{r.soulDamage:0.#}"))
                    .Append(r.deepDamage > 0.05f ? Ink.Muted($" (deep damage {r.deepDamage:0.#})") : "").Append('\n');
            if (r.collapsed) sb.Append(Ink.Bad("<b>Your soul collapsed.</b>")).Append('\n');
            if (r.destroyedRunes.Count > 0) sb.Append(Ink.Bad("Destroyed:")).Append(' ').Append(string.Join(", ", r.destroyedRunes)).Append('\n');
            if (r.lostSpells.Count > 0) sb.Append(Ink.Bad("Lost with them:")).Append(' ').Append(string.Join(", ", r.lostSpells)).Append('\n');
            if (!string.IsNullOrEmpty(r.hint))
            {
                RuneUI.Section(sb, Ink, "What held it back");
                sb.Append(r.hint).Append('\n');
            }
            RuneUI.Paragraph(content, sb.ToString().TrimEnd('\n'), 16f, RuneUI.Text);
            Callout("Experiment, and write down what works: the best formulas are found by research.", RuneUI.Arcane, RuneIcon.Quill);

            RectTransform buttons = UITheme.Row("Again Row", content, 46f, 12f);
            buttons.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            RuneButton again = RuneUI.Button(buttons, "Try again with the same formula", () => NewSynthesis(true), RuneButtonKind.Secondary, false, 0f, 44f,
                RuneIcon.Quill);
            again.name = "Again";
            RuneButton fresh = RuneUI.Button(buttons, "Start a new synthesis", () => NewSynthesis(false), RuneButtonKind.Primary, false, 0f, 44f,
                RuneIcon.Sparkle);
            fresh.name = "New";
        }

        private static Color TierColor(SynthesisTier t) =>
            t == SynthesisTier.Perfect ? RuneUI.Accent : t == SynthesisTier.Successful ? RuneUI.Good : t == SynthesisTier.Flawed ? RuneUI.Warn : RuneUI.Bad;

        // ------------------------------------------------------------------ what changes with the preview
        private void UpdateDynamic()
        {
            foreach (EnergyRow er in energyRows)
            {
                DraftRune d = draft.runes[er.index];
                er.slider.SetValueWithoutNotify(Mathf.Clamp(d.energy, 0f, er.slider.maxValue));
                er.value.text = $"{d.energy:N0}";
                SlotRequirement req = preview != null && er.index < preview.requirements.Count ? preview.requirements[er.index] : null;
                if (req == null) { er.status.text = ""; continue; }
                switch (req.shown)
                {
                    case EnergyState.Insufficient: er.status.text = Ink.Bad($"Not enough: it needs at least {req.minEnergy:N0}."); break;
                    case EnergyState.Excessive: er.status.text = Ink.Warn("Far too much for its place: it will interfere."); break;
                    case EnergyState.Low: er.status.text = Ink.Energy("Low.") + $" Needs at least {req.minEnergy:N0}."; break;
                    case EnergyState.High: er.status.text = Ink.Energy("High."); break;
                    default: er.status.text = $"Needs at least {req.minEnergy:N0}."; break;
                }
            }
            if (reviewText != null) reviewText.text = ReviewText();
            if (estimateBand != null)
            {
                bool any = preview != null && preview.CanAttempt;
                estimateBlock.SetActive(any);
                if (any)
                {
                    float lo = Mathf.Clamp01(preview.estimateLow / 100f), hi = Mathf.Clamp01(preview.estimateHigh / 100f);
                    if (hi < lo) { float t = lo; lo = hi; hi = t; }
                    if (hi - lo < 0.02f)
                    {
                        float mid = (lo + hi) * 0.5f;
                        lo = Mathf.Max(0f, mid - 0.01f);
                        hi = Mathf.Min(1f, mid + 0.01f);
                    }
                    estimateBand.anchorMin = new Vector2(lo, 0f);
                    estimateBand.anchorMax = new Vector2(hi, 1f);
                    estimateBand.offsetMin = new Vector2(0f, 1f);
                    estimateBand.offsetMax = new Vector2(0f, -1f);
                    Color c = TierColor(preview.tierHigh);
                    estimateBand.GetComponent<Image>().color = c;
                    estimateLabel.color = c;
                    estimateLabel.text = $"{preview.estimateLow:0}–{preview.estimateHigh:0}%";
                }
            }
            if (confirmButton != null)
            {
                bool allowed = soul.CanSynthesize(out string whyNot); // in combat, meditating, collapsed... (the server checks again)
                bool can = allowed && preview != null && preview.CanAttempt && !waiting;
                bool risky = preview != null && (preview.destructionPossible || preview.soulCouldCollapse);
                confirmButton.interactable = can;
                bool armed = confirmUntil > Time.unscaledTime;
                confirmButton.Text = !can ? (!allowed || (preview != null && !preview.CanAttempt) ? "Cannot synthesize now" : "Synthesize")
                    : armed ? (preview.soulCouldCollapse ? "Confirm: your soul could collapse!" : "Confirm: runes could be destroyed!")
                    : risky ? "Synthesize (risky)" : "Synthesize";
                RuneButtonKind kind = can && armed ? RuneButtonKind.Danger : RuneButtonKind.Primary; // armed, it turns the colour of danger
                if (confirmButton.kind != kind)
                {
                    confirmButton.kind = kind;
                    confirmButton.Refresh();
                }
                var w = new StringBuilder();
                if (!allowed) w.Append(whyNot).Append('\n');
                if (preview != null)
                {
                    if (!preview.CanAttempt) w.Append(preview.message).Append('\n');
                    if (preview.destructionPossible) w.Append("<b>Warning:</b> if this goes badly, runes you put in can be destroyed.\n");
                    if (preview.soulCouldCollapse) w.Append("<b>Warning:</b> a bad outcome could collapse your soul.\n");
                    foreach (string line in preview.warnings)
                        if (!line.Contains("destroyed") && !line.Contains("collapse")) w.Append(line).Append('\n');
                }
                confirmWarning.text = w.ToString().TrimEnd('\n');
            }
        }

        private string ReviewText()
        {
            if (preview == null) return Ink.Faint("Choose the runes first.");
            var sb = new StringBuilder();
            sb.Append(Ink.Muted("You are making")).Append("  <b>").Append(SynthesisDraft.ModeName(draft.mode)).Append("</b>")
                .Append(preview.output == SynthesisOutput.Rune ? $" — a rune of rank {preview.resultRank}"
                    : preview.output == SynthesisOutput.Spell ? $" — a spell of rank {preview.resultRank}" : "").Append('\n');
            sb.Append(preview.CanAttempt ? Ink.Good("This can be attempted.") : Ink.Bad("This cannot be attempted yet:") + " " + preview.message).Append('\n');
            RuneUI.Section(sb, Ink, "Requirements");
            foreach (SlotRequirement r in preview.requirements)
            {
                string state = r.shown == EnergyState.Insufficient ? "  " + Ink.Bad("not enough") : r.shown == EnergyState.Excessive ? "  " + Ink.Warn("far too much")
                    : r.shown == EnergyState.Low ? "  " + Ink.Energy("low") : r.shown == EnergyState.High ? "  " + Ink.Energy("high") : "";
                RuneUI.Bullet(sb, Ink, $"{r.index + 1}. <b>{r.runeName}</b>{(string.IsNullOrEmpty(r.conceptName) ? "" : " — " + r.conceptName)}" +
                                       Ink.Muted($": gives {r.allocated:N0} · needs at least {r.minEnergy:N0} · holds {r.available:N0}") + state);
            }
            if (preview.CanAttempt)
            {
                RuneUI.Section(sb, Ink, "Outlook");
                RuneUI.Fact(sb, Ink, "Estimated result", $"<b>{preview.estimateLow:0}–{preview.estimateHigh:0}%</b>  " +
                    Ink.Muted($"({TierName(preview.tierLow)}{(preview.tierLow != preview.tierHigh ? " to " + TierName(preview.tierHigh) : "")}; only an estimate: the exact formula is for you to find)"));
                RuneUI.Fact(sb, Ink, "Risk", $"<b>{preview.riskLevel}</b>  " + Ink.Muted($"· chance the magic falters {preview.failureChance * 100f:0}%"));
                RuneUI.Fact(sb, Ink, "Soul Damage", $"<b>{preview.soulDamageLow:0.#}–{preview.soulDamageHigh:0.#}</b>  " +
                    Ink.Muted($"(of {env.ctx.maxIntegrity:0} Soul Integrity)"));
                sb.Append(Ink.Muted(draft.mode == SynthesisMode.Spell
                    ? "The runes stay in your soul and anchor the spell; the energy you give is used up."
                    : "The runes you use are used up, and so is any energy they still hold beyond what you give.")).Append('\n');
            }
            if (preview.warnings.Count > 0)
            {
                RuneUI.Section(sb, Ink, "Warnings");
                foreach (string w in preview.warnings) RuneUI.Bullet(sb, Ink, Ink.Warn(w));
            }
            RuneUI.Section(sb, Ink, "Your soul");
            foreach (string line in SynthesisDraft.SoulRequirementLines(env)) sb.Append(Ink.Muted(line)).Append('\n');
            return sb.ToString().TrimEnd('\n');
        }

        private static string TierName(SynthesisTier t) =>
            t == SynthesisTier.Perfect ? "perfect" : t == SynthesisTier.Successful ? "successful" : t == SynthesisTier.Flawed ? "flawed" : "failure";

        // ------------------------------------------------------------------ confirming
        private void Confirm()
        {
            if (preview == null || !preview.CanAttempt || waiting || !soul.CanSynthesize(out _)) return;
            bool risky = preview.destructionPossible || preview.soulCouldCollapse;
            if (risky && confirmUntil <= Time.unscaledTime)
            {
                // A synthesis that can destroy runes or collapse the soul asks twice.
                confirmUntil = Time.unscaledTime + 5f;
                UpdateDynamic();
                return;
            }
            confirmUntil = 0f;
            SynthesisRequest req = draft.BuildRequest(env);
            seenReport = soul.LastReport.seq;
            seenMessage = soul.View.messageSeq;
            waiting = true;
            waitUntil = Time.unscaledTime + 12f;
            note = "";
            if (!soul.RequestSynthesis(req) && !soul.IsAuthority)
            {
                waiting = false;
                note = "The request could not be sent.";
                UpdateDynamic();
                UpdateFooter();
                return;
            }
            step = SynthesisStep.Result;
            Rebuild();
            MarkChanged();
        }

        // ------------------------------------------------------------------ building the window
        /// <summary>Builds the window without opening it (Edit Mode tests check that it builds).</summary>
        internal Canvas BuildForTests()
        {
            if (canvas == null) Build();
            return canvas;
        }

        private void Build()
        {
            canvas = RuneUI.Canvas("Rune Synthesis Window", 73);
            window = RuneUI.Window(canvas.transform, "Rune Synthesis", new Vector2(1200f, 820f), "Rune Synthesis", Close, null, RuneIcon.Sparkle);
            group = window.Group;

            // Under the title: what to make (the early steps only), then the steps.
            window.Extras.gameObject.SetActive(true);
            modeBar = UITheme.Row("Mode", window.Extras, 36f, 8f);
            modeBar.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            TextMeshProUGUI make = RuneUI.Label(modeBar, "Make", 14f, RuneUI.Muted, FontStyles.SmallCaps | FontStyles.Bold);
            make.characterSpacing = 4f;
            InventoryUIFactory.Size(make, 56f, 34f, 0f);
            foreach (SynthesisMode m in Modes)
            {
                SynthesisMode captured = m;
                RuneButton b = RuneUI.Button(modeBar, SynthesisDraft.ModeName(m), () => SetMode(captured), RuneButtonKind.Secondary, false, 200f, 34f, ModeIcon(m));
                b.name = "Mode " + m;
                modeButtons.Add(b);
            }
            stepBar = UITheme.Row("Steps", window.Extras, 38f, 0f);
            stepBar.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;

            HorizontalLayoutGroup columns = InventoryUIFactory.Horizontal(window.Content.gameObject, 18f);
            columns.childForceExpandHeight = true;

            // Left: the step.
            RectTransform card = RuneUI.Card(window.Content, "Step", 22, 4f);
            LayoutElement cardLe = InventoryUIFactory.Size(card, -1f, -1f, 1f);
            cardLe.flexibleHeight = 1f;
            stepKicker = RuneUI.Label(card, "", 13f, RuneUI.Faint, FontStyles.SmallCaps | FontStyles.Bold);
            stepKicker.characterSpacing = 4f;
            InventoryUIFactory.Size(stepKicker, -1f, 16f, 1f);
            stepTitle = RuneUI.Label(card, "", 23f, RuneUI.Text, FontStyles.Bold);
            stepTitle.textWrappingMode = TextWrappingModes.NoWrap;
            stepTitle.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(stepTitle, -1f, 32f, 1f);
            content = RuneUI.Scroll(card, "Step Content", out _, 8f, false, 2);

            // Right: the formula so far, on a parchment note.
            RectTransform side = RuneUI.Page(window.Content, "Your Formula", 24, 22, 6f);
            LayoutElement sideLe = InventoryUIFactory.Size(side, 360f, -1f, 0f);
            sideLe.flexibleHeight = 1f;
            RuneUI.Header(side, "Your formula", true);
            sideMaking = RuneUI.Paragraph(side, "", 15f, RuneUI.Ink);
            sideRunes = RuneUI.Scroll(side, "Runes", out _, 4f, true, 0);
            sideSoul = RuneUI.Paragraph(side, "", 13.5f, RuneUI.InkMuted, FontStyles.Italic);

            // Footer: messages, then back, next and the Rune Soul window.
            message = RuneUI.Message(window.Footer);
            backButton = RuneUI.Button(window.Footer, "Back", Back, RuneButtonKind.Secondary, false, 130f, 40f, RuneIcon.ChevronLeft);
            backButton.name = "Back";
            nextButton = RuneUI.Button(window.Footer, "Next", Next, RuneButtonKind.Primary, false, 150f, 40f, RuneIcon.ChevronRight);
            nextButton.name = "Next";
            if (nextButton.icon != null) nextButton.icon.transform.SetAsLastSibling(); // the arrow after the word
            RuneUI.Button(window.Footer, "Rune Soul", () => { Close(); RuneSoulWindow.Toggle(); }, RuneButtonKind.Secondary, false, 150f, 40f, RuneIcon.Soul);

            SocialUI.Show(group, false);
            canvas.gameObject.SetActive(false);
        }

        private void SetMode(SynthesisMode m)
        {
            if (waiting) return;
            draft.SetMode(env, m);
            if (!draft.Steps(env).Contains(step)) step = draft.Steps(env)[0];
            Rebuild();
            MarkChanged();
        }
    }
}
