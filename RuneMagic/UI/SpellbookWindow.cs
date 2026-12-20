using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RuneMagic
{
    /// <summary>
    /// The Spellbook (design spec 16.4): the spells a rune user has synthesized, and which of the player's ability keys each one is
    /// on. Spells are put on the <b>same ability keys</b> as every other ability (there is no second set of slots): pick a spell, pick
    /// a key, and the spell is cast with that key's input (the Input System actions named Ability1, Ability2... in your Input Actions
    /// asset) and shown on the ability bar, with its cooldown and its costs in the tooltip. Choosing a key that holds another spell
    /// swaps them; "Take off key" returns a spell to the book; "Dismiss" frees the runes that anchor it.
    /// <para>The window only <b>asks</b>: assigning, unassigning and dismissing are requests the server checks again
    /// (<see cref="RuneSoul.RequestAssignSpell"/> and friends).</para>
    /// Opened from the Rune Soul window's Spellbook button, or by the input action named in Settings ▸ Spellbook Action ("Spellbook")
    /// of the Input Actions asset (no key is fixed in code). Only rune users can open it. Created automatically.
    /// It looks like an open book in a green leather cover: the spells on the left page, the chosen spell and its keys on the right
    /// (<see cref="RuneUI"/>).
    /// </summary>
    public class SpellbookWindow : MonoBehaviour, IGameplayPanel
    {
        private static SpellbookWindow instance;

        private GlobalInputBinding toggle;
        private Canvas canvas;
        private CanvasGroup group;
        private RuneWindow window;
        private SocialPanelHandle handle;
        private bool open;

        private RuneMessage message;
        private RectTransform soulChips, listContent, topContent, rightContent;
        private TextMeshProUGUI pageTitle;
        private GameObject actions;
        private RuneButton removeButton, dismissButton;

        private RuneSoul soul;
        private string selected = "";
        private int shownRunes = -1;
        private string shownSignature = "";
        private string shownSoul = "";
        private int seenMessage;
        private float nextPoll;
        private float dismissUntil;
        private readonly List<SpellSlotInfo> keys = new List<SpellSlotInfo>();
        private readonly StringBuilder signature = new StringBuilder();

        private static RuneInk Ink => RuneUI.OnPaper;

        public string PanelName => "Spellbook";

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

        private void OnEnable()
        {
            instance = this;
            if (!Application.isBatchMode) // a headless server has no player to open it
                toggle = RuneMagicInput.Global(RuneMagicInput.SpellbookAction, "Spellbook", this);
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
            if (dismissUntil > 0f && Time.unscaledTime > dismissUntil)
            {
                dismissUntil = 0f;
                UpdateButtons();
            }
            if (Time.unscaledTime < nextPoll)
                return;
            nextPoll = Time.unscaledTime + 0.2f;
            Refresh(false);
        }

        // ------------------------------------------------------------------ open / close
        public void Open()
        {
            RuneSoul s = RuneSoul.Local;
            if (s == null || !s.View.runeUser)
            {
                PlayerActions.Say("Only rune users (Mages) keep a spellbook.");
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
            seenMessage = soul.View.messageSeq;
            message.Show("");
            dismissUntil = 0f;
            shownSoul = "";
            Refresh(true);
        }

        public void Close()
        {
            open = false;
            if (group != null) SocialUI.Show(group, false);
            if (canvas != null) canvas.gameObject.SetActive(false);
            handle?.Close();
        }

        // ------------------------------------------------------------------ refreshing
        private void Refresh(bool force)
        {
            soul.GetSpellSlots(keys);
            signature.Clear();
            foreach (SpellSlotInfo k in keys)
                signature.Append(k.slot).Append(':').Append(k.spellId).Append(':').Append(k.holds).Append(k.locked ? 'L' : '-').Append('|');
            signature.Append(soul.View.conditionId).Append(selected);
            string sig = signature.ToString();

            RuneSoulView v = soul.View;
            if (v.messageSeq != seenMessage)
            {
                seenMessage = v.messageSeq;
                message.Show(v.message);
            }
            ShowSoul(v);

            if (!force && soul.RunesVersion == shownRunes && sig == shownSignature)
                return;
            shownRunes = soul.RunesVersion;
            shownSignature = sig;
            if (SpellRulesFind(selected) == null)
                selected = soul.Spells.Count > 0 ? soul.Spells[0].spellId : "";
            Rebuild();
        }

        /// <summary>The soul as it bears on casting, as chips under the title (rebuilt only when it changes).</summary>
        private void ShowSoul(RuneSoulView v)
        {
            string state = $"{v.integrity:0.#}|{v.maxIntegrity:0.#}|{v.conditionName}|{v.castingDebuff}|{v.collapseLocked}";
            if (state == shownSoul) return;
            shownSoul = state;
            SocialUI.Clear(soulChips);
            RuneUI.Chip(soulChips, $"Soul {v.integrity:0.#} / {v.maxIntegrity:0.#}" + (string.IsNullOrEmpty(v.conditionName) ? "" : " · " + v.conditionName),
                v.collapseLocked ? RuneUI.Bad : RuneUI.Arcane, false, RuneIcon.Soul);
            if (!string.IsNullOrEmpty(v.castingDebuff))
                RuneUI.Chip(soulChips, v.castingDebuff, RuneUI.Warn, false, RuneIcon.Diamond);
            if (v.collapseLocked)
                RuneUI.Chip(soulChips, "Collapsed: you cannot cast", RuneUI.Bad, false, RuneIcon.Lock);
        }

        private SpellRecord SpellRulesFind(string id) => string.IsNullOrEmpty(id) ? null : soul.FindSpell(id);

        private void Select(string spellId)
        {
            selected = spellId;
            dismissUntil = 0f;
            message.Show("");
            shownSignature = "";
            Refresh(true);
        }

        // ------------------------------------------------------------------ building
        private void Rebuild()
        {
            SocialUI.Clear(listContent);
            SocialUI.Clear(topContent);
            SocialUI.Clear(rightContent);
            RuneCatalog c = Catalog;

            IReadOnlyList<SpellRecord> spells = soul.Spells;
            int onKeys = 0;
            foreach (SpellRecord sp in spells)
                if (soul.SpellSlotOf(sp.spellId) >= 0) onKeys++;
            RuneInk dark = RuneUI.OnDark;
            window.Subtitle.text = spells.Count == 0
                ? dark.Muted("No spells yet: Rune Synthesis turns runes into spells.")
                : dark.Muted($"{spells.Count} spell{(spells.Count == 1 ? "" : "s")} in your book · ") +
                  (onKeys > 0 ? dark.Good($"{onKeys} on ability keys") : dark.Muted("none on a key yet"));

            if (spells.Count == 0)
            {
                RuneUI.Empty(listContent, RuneIcon.Book, "Your spellbook is empty.", true,
                    "Synthesize a spell: the Rune Synthesis window (the Synthesis button of the Rune Soul window) turns runes into spells. " +
                    "A spell you make appears here, ready to be put on an ability key.");
                RectTransform row = UITheme.Row("Open Synthesis", listContent, 44f, 0f);
                row.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
                UITheme.Spacer(row);
                RuneButton go = RuneUI.Button(row, "Open Rune Synthesis", () => { Close(); SynthesisWindow.Show(); }, RuneButtonKind.Primary, true, 250f, 42f,
                    RuneIcon.Sparkle);
                go.name = "Synthesis";
                UITheme.Spacer(row);
            }
            foreach (SpellRecord sp in spells)
            {
                string id = sp.spellId;
                int slot = soul.SpellSlotOf(id);
                CompiledSpell cs = soul.CompiledSpellOf(id);
                SpellFormDef form = cs != null ? c.SpellForm(cs.formId) : null;
                RuneButton b = RuneUI.Row(listContent, 58f, () => Select(id), true, 10f);
                b.Chosen = id == selected;
                b.name = "Spell " + sp.name;
                SpellSeal(b.face, sp, 34f, 0.22f);
                RectTransform text = UITheme.Column("Text", b.face, 0, 1f);
                InventoryUIFactory.Size(text, -1f, 44f, 1f);
                TextMeshProUGUI name = RuneUI.Label(text, sp.name, 16f, RuneUI.Ink, FontStyles.Bold);
                name.textWrappingMode = TextWrappingModes.NoWrap;
                name.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(name, -1f, 21f, 1f);
                TextMeshProUGUI info = RuneUI.Label(text, $"rank {sp.rank}{(form != null ? " · " + form.Name : "")}", 13f, RuneUI.InkMuted);
                info.textWrappingMode = TextWrappingModes.NoWrap;
                info.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(info, -1f, 17f, 1f);
                if (sp.flawed) RuneUI.Chip(b.face, "flawed", Ink.warn, true);
                if (slot >= 0) RuneUI.Chip(b.face, KeyName(slot), Ink.good, true, RuneIcon.Key);
            }

            SpellRecord current = SpellRulesFind(selected);
            if (current != null)
            {
                pageTitle.text = current.name;
                BuildSpell(current);
            }
            else
            {
                pageTitle.text = "";
                if (spells.Count > 0) RuneUI.Empty(rightContent, RuneIcon.Book, "Choose a spell.", true);
                else RuneUI.Empty(rightContent, RuneIcon.Sparkle, "A spell you make will be written here.", true);
            }
            UpdateButtons();
        }

        /// <summary>
        /// A spell's seal: the sigil of the first rune it was made from, in that rune's colour (a spell made from nothing known
        /// shows a spark).
        /// </summary>
        private static void SpellSeal(Transform parent, SpellRecord sp, float size, float glow)
        {
            string runeId = sp.ingredients != null && sp.ingredients.Count > 0 && sp.ingredients[0] != null ? sp.ingredients[0].runeId : "";
            if (string.IsNullOrEmpty(runeId))
            {
                RectTransform box = InventoryUIFactory.Rect("Seal", parent);
                InventoryUIFactory.Size(box, size, size, 0f);
                Image i = RuneUI.Img("Icon", box, RuneUIArt.Icon(RuneIcon.Sparkle), RuneUI.Gilded);
                UITheme.Place(i.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-size * 0.32f, -size * 0.32f),
                    new Vector2(size * 0.32f, size * 0.32f));
                return;
            }
            Color tint = RuneUI.Readable(RuneUI.RuneColor(Catalog, runeId), true);
            RuneUI.Sigil(parent, size, true, size >= 48f).Show(runeId, tint, glow);
        }

        private string KeyName(int slot)
        {
            foreach (SpellSlotInfo k in keys)
                if (k.slot == slot) return string.IsNullOrEmpty(k.key) ? $"Slot {slot + 1}" : k.key;
            return $"Slot {slot + 1}";
        }

        private void BuildSpell(SpellRecord sp)
        {
            RuneCatalog c = Catalog;
            CompiledSpell cs = soul.CompiledSpellOf(sp.spellId);
            SpellFormDef form = cs != null ? c.SpellForm(cs.formId) : null;
            int slot = soul.SpellSlotOf(sp.spellId);

            // The spell at a glance: its seal, what it does, its rank, form, quality and key.
            RectTransform top = UITheme.Row("Spell", topContent, 80f, 16f);
            HorizontalLayoutGroup th = top.GetComponent<HorizontalLayoutGroup>();
            th.childForceExpandHeight = false;
            th.padding = new RectOffset(0, 44, 0, 0); // clear of the bookmark
            SpellSeal(top, sp, 64f, 0.3f);
            RectTransform naming = UITheme.Column("Naming", top, 0, 6f);
            InventoryUIFactory.Size(naming, -1f, 72f, 1f);
            naming.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
            IntentionDef intention = c.Intention(sp.intentionId);
            DesiredEffectDef effect = c.Effect(sp.effectId);
            TextMeshProUGUI what = RuneUI.Label(naming, $"{(intention != null ? intention.Name : sp.intentionId)} → {(effect != null ? effect.Name : sp.effectId)}",
                17f, RuneUI.Ink, FontStyles.Italic);
            what.textWrappingMode = TextWrappingModes.NoWrap;
            what.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(what, -1f, 24f, 1f);
            RectTransform chips = RuneUI.ChipRow(naming);
            RuneUI.Chip(chips, $"Rank {sp.rank}", RuneUI.Gilded, true);
            if (form != null) RuneUI.Chip(chips, form.Name, Ink.arcane, true);
            RuneUI.Chip(chips, $"Quality {sp.quality:0.#}%", RuneUI.InkMuted, true);
            if (slot >= 0) RuneUI.Chip(chips, KeyName(slot), Ink.good, true, RuneIcon.Key);
            if (sp.flawed) RuneUI.Chip(chips, "flawed", Ink.warn, true);

            // How it casts (the soul's own description of it), then what it was made from.
            var sb = new StringBuilder();
            RuneUI.Section(sb, Ink, "How it casts");
            string described = soul.DescribeSpell(sp.spellId);
            string[] lines = string.IsNullOrEmpty(described) ? new string[0] : described.Split('\n');
            for (int i = 1; i < lines.Length; i++) // the first line (rank and form) is in the chips
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                if (line.StartsWith("Cannot be cast now")) line = Ink.Bad(line);
                else if (line.StartsWith("Flaws") || line.StartsWith("Side effects") || line.StartsWith("Casting debuff")) line = Ink.Warn(line);
                RuneUI.Bullet(sb, Ink, line);
            }
            RuneUI.Fact(sb, Ink, "Synthesis", $"quality {sp.quality:0.#}% · power {sp.power:0.#}");
            if (sp.ingredients != null && sp.ingredients.Count > 0)
            {
                RuneUI.Section(sb, Ink, "Made from");
                var names = new List<string>();
                foreach (SynthesisIngredient ing in sp.ingredients)
                {
                    if (ing == null) continue;
                    RuneDef def = c.Rune(ing.runeId);
                    string n = def != null ? def.Name : ing.runeId;
                    names.Add(ing.rank > 0 ? $"{n} {Ink.Muted($"(rank {ing.rank})")}" : n);
                }
                sb.Append(string.Join(Ink.Faint("  ·  "), names)).Append('\n');
            }
            RuneUI.Paragraph(rightContent, sb.ToString().TrimEnd('\n'), 15f, RuneUI.Ink);
            if (sp.ingredients != null && sp.ingredients.Count > 1) Formula(rightContent, sp);

            // The ability keys: choosing one puts the spell on it (a key holding another spell swaps them).
            RuneUI.Header(rightContent, "Put it on a key", true);
            if (keys.Count == 0)
                RuneUI.Paragraph(rightContent, Ink.Muted("This character has no ability keys (the player needs Ability State Machine components)."),
                    14.5f, RuneUI.Ink, FontStyles.Italic);
            foreach (SpellSlotInfo k in keys)
            {
                SpellSlotInfo captured = k;
                string keyName = string.IsNullOrEmpty(k.key) ? $"Slot {k.slot + 1}" : k.key;
                SpellRecord on = string.IsNullOrEmpty(k.spellId) ? null : soul.FindSpell(k.spellId);
                bool mine = k.spellId == sp.spellId;
                string holds = !string.IsNullOrEmpty(k.spellId) ? (mine ? "<b>this spell</b>" : on != null ? on.name : "a spell")
                    : !string.IsNullOrEmpty(k.holds) ? Ink.Muted(k.holds + (k.locked ? " (an ability: cannot be replaced)" : ""))
                    : Ink.Faint("empty");
                RuneButton b = RuneUI.Row(rightContent, 44f, () => Assign(sp.spellId, captured.slot), true, 12f);
                b.name = "Key " + keyName;
                b.Chosen = mine;
                b.interactable = !k.locked && !mine;
                KeyCap(b.face, keyName, mine);
                TextMeshProUGUI t = RuneUI.Label(b.face, holds, 15f, RuneUI.Ink);
                t.textWrappingMode = TextWrappingModes.NoWrap;
                t.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(t, -1f, 22f, 1f);
                if (k.locked)
                {
                    RuneUI.Icon(b.face, RuneIcon.Lock, RuneUI.A(RuneUI.InkFaint, 0.9f), 15f);
                }
                else if (!mine && !string.IsNullOrEmpty(k.spellId))
                {
                    TextMeshProUGUI swap = RuneUI.Label(b.face, "swap", 13f, RuneUI.InkFaint, FontStyles.Italic, TextAlignmentOptions.MidlineRight);
                    InventoryUIFactory.Size(swap, 44f, 20f, 0f);
                }
            }
        }

        /// <summary>The runes of the formula in order, as a line of small sigils joined by dots.</summary>
        private static void Formula(Transform parent, SpellRecord sp)
        {
            RectTransform row = UITheme.Row("Formula", parent, 28f, 4f);
            HorizontalLayoutGroup h = row.GetComponent<HorizontalLayoutGroup>();
            h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            int shown = 0;
            foreach (SynthesisIngredient ing in sp.ingredients)
            {
                if (ing == null || string.IsNullOrEmpty(ing.runeId)) continue;
                if (shown == 12)
                {
                    TextMeshProUGUI more = RuneUI.Label(row, $"+{sp.ingredients.Count - shown}", 13f, RuneUI.InkMuted, FontStyles.Bold);
                    InventoryUIFactory.Size(more, 30f, 20f, 0f);
                    break;
                }
                if (shown > 0) RuneUI.Icon(row, RuneIcon.Dot, RuneUI.A(RuneUI.Gilded, 0.6f), 8f);
                Color tint = RuneUI.Readable(RuneUI.RuneColor(Catalog, ing.runeId), true);
                RuneUI.Sigil(row, 26f, true).Show(ing.runeId, tint, 0.18f);
                shown++;
            }
        }

        /// <summary>A key cap: the key's name on a small raised tile, lit when it holds the spell shown.</summary>
        private static void KeyCap(Transform parent, string keyName, bool lit)
        {
            Image cap = RuneUI.Rounded("Key Cap", parent, lit ? RuneUI.Ink : RuneUI.A(RuneUI.PaperEdge, 0.9f), 7);
            RuneUI.OutlineOver(cap.transform, lit ? RuneUI.A(RuneUI.Gilded, 0.9f) : RuneUI.A(RuneUI.InkMuted, 0.45f), 7, 1.5f);
            TextMeshProUGUI t = RuneUI.Label(cap.transform, keyName, 14f, lit ? RuneUI.Paper : RuneUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.enableAutoSizing = true;
            t.fontSizeMin = 10f;
            t.fontSizeMax = 14f;
            InventoryUIFactory.Stretch(t.rectTransform, 4f, 1f);
            float w = Mathf.Clamp(Mathf.Ceil(t.GetPreferredValues(keyName).x) + 16f, 34f, 96f);
            InventoryUIFactory.Size(cap, w, 30f, 0f);
        }

        private void Assign(string spellId, int slot)
        {
            message.Show("");
            soul.RequestAssignSpell(spellId, slot);
            shownSignature = "";
        }

        private void UpdateButtons()
        {
            int slot = soul.SpellSlotOf(selected);
            bool any = !string.IsNullOrEmpty(selected);
            actions.SetActive(any);
            removeButton.gameObject.SetActive(any);
            removeButton.interactable = slot >= 0;
            dismissButton.gameObject.SetActive(any);
            dismissButton.Text = dismissUntil > 0f ? "Really dismiss?" : "Dismiss spell";
        }

        private void RemoveFromKey()
        {
            int slot = soul.SpellSlotOf(selected);
            if (slot < 0) return;
            message.Show("");
            soul.RequestUnassignSpell(slot);
            shownSignature = "";
        }

        private void Dismiss()
        {
            if (string.IsNullOrEmpty(selected)) return;
            if (dismissUntil <= 0f)
            {
                dismissUntil = Time.unscaledTime + 4f;
                message.Show("Dismissing frees the runes that anchor this spell (they keep their energy). The spell is lost. Click again to confirm.",
                    RuneMessage.Tone.Warn);
                UpdateButtons();
                return;
            }
            dismissUntil = 0f;
            message.Show("");
            soul.RequestDismissSpell(selected);
            shownSignature = "";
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
            canvas = RuneUI.Canvas("Spellbook Window", 73);
            window = RuneUI.Window(canvas.transform, "Spellbook", new Vector2(1120f, 760f), "Spellbook", Close, RuneUI.SpellbookCover, RuneIcon.Book);
            group = window.Group;

            window.Extras.gameObject.SetActive(true);
            soulChips = RuneUI.ChipRow(window.Extras);

            RuneUI.Book(window.Content, out RectTransform leftPage, out RectTransform rightPage, 1f, 1.3f);
            RuneUI.Header(leftPage, "Spells", true);
            listContent = RuneUI.Scroll(leftPage, "Spells", out _, 4f, true);

            RuneUI.Bookmark(rightPage, 40f, 120f, RuneUI.C(RuneArtPixels.Tokens.InkArcane));
            pageTitle = RuneUI.Label(rightPage, "", 22f, RuneUI.Ink, FontStyles.Bold);
            pageTitle.textWrappingMode = TextWrappingModes.NoWrap;
            pageTitle.overflowMode = TextOverflowModes.Ellipsis;
            pageTitle.margin = new Vector4(0f, 0f, 60f, 0f); // clear of the bookmark
            InventoryUIFactory.Size(pageTitle, -1f, 30f, 1f);
            topContent = UITheme.Column("Top", rightPage, 0, 0f);
            rightContent = RuneUI.Scroll(rightPage, "Selected spell", out _, 8f, true, 4);

            // The selected spell's actions, at the foot of its page.
            RectTransform bottom = UITheme.Row("Actions", rightPage, 40f, 10f);
            bottom.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            actions = bottom.gameObject;
            removeButton = RuneUI.Button(bottom, "Take off key", RemoveFromKey, RuneButtonKind.Secondary, true, 0f, 38f, RuneIcon.Key);
            removeButton.name = "Remove";
            dismissButton = RuneUI.Button(bottom, "Dismiss spell", Dismiss, RuneButtonKind.Danger, true, 0f, 38f);
            dismissButton.name = "Dismiss";

            message = RuneUI.Message(window.Footer);
            RuneUI.Button(window.Footer, "Synthesis", () => { Close(); SynthesisWindow.Show(); }, RuneButtonKind.Secondary, false, 150f, 40f, RuneIcon.Sparkle);
            RuneUI.Button(window.Footer, "Rune Soul", () => { Close(); RuneSoulWindow.Toggle(); }, RuneButtonKind.Secondary, false, 150f, 40f, RuneIcon.Soul);

            SocialUI.Show(group, false);
            canvas.gameObject.SetActive(false);
        }
    }
}
