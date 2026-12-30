using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RuneMagic
{
    /// <summary>
    /// The Rune Soul window (design spec 2, 3.2, 4.2, 5): a rune user's runes and soul.
    /// <list type="bullet">
    /// <item>The soul: Soul Integrity and condition, slots used of the Soul Rune Capacity, magical energy waiting for a rune.</item>
    /// <item>Every absorbed rune, with its sigil: name and rank, quality, energy / maximum, slot cost.</item>
    /// <item>The selected rune: alignment, magical properties, known concepts (unknown ones stay hidden), synthesis
    /// history, origin. Give it pending energy (the player chooses the rune; a full rune takes none), or release it
    /// (confirmed; its energy is lost).</item>
    /// <item>The runes in the bag, ready to absorb when the soul has room.</item>
    /// </list>
    /// Opened by the input action named in Settings ▸ Rune Soul Action ("RuneSoul") of the Input Actions asset (no key is
    /// fixed in code), or <see cref="Toggle"/>. Escape closes it; it frees the cursor while open. Only rune users can open it.
    /// Created automatically. Its look comes from <see cref="RuneUI"/>.
    /// </summary>
    public class RuneSoulWindow : MonoBehaviour, IGameplayPanel
    {
        private static RuneSoulWindow instance;

        private GlobalInputBinding toggle;
        private Canvas canvas;
        private CanvasGroup group;
        private RuneWindow window;
        private RectTransform runeList, bagList;
        private TextMeshProUGUI details, energyLabel, bagHint;
        private RuneMessage message;
        private RuneMeter energyMeter;
        private Slider amount;
        private RuneButton giveButton, giveAllButton, releaseButton;
        private SocialPanelHandle handle;
        private bool open;

        // The soul's stats under the title.
        private TextMeshProUGUI soulValue, slotsValue, energyWaiting;
        private RuneMeter soulMeter;
        private RectTransform slotPips;
        private string shownPips = "";

        // The selected rune's card.
        private GameObject detailTop, energyBlock;
        private RuneSigilView detailSigil;
        private TextMeshProUGUI detailName;
        private RectTransform detailChips;
        private string shownDetail;

        private RuneSoul soul;
        private string selected;
        private int shownVersion = -1, shownRunes = -1;
        private string shownBag = "";
        private float nextBagLook;
        private float confirmUntil;
        private int seenMessage = -1;
        private readonly List<InventoryItem> bagScratch = new List<InventoryItem>();

        private static RuneInk Ink => RuneUI.OnDark;

        public string PanelName => "Rune Soul";

        /// <summary>Is the window open?</summary>
        public static bool IsOpen => instance != null && instance.open;

        /// <summary>Opens or closes the window for the local player.</summary>
        public static void Toggle()
        {
            if (instance == null) return;
            if (instance.open) instance.Close();
            else instance.Open();
        }

        public void ClosePanel() => Close();

        /// <summary>Closes the window if it is open (another window takes its place).</summary>
        public static void CloseWindow()
        {
            if (instance != null && instance.open) instance.Close();
        }

        private void OnEnable()
        {
            instance = this;
            if (!Application.isBatchMode) // a headless server has no player to open it
                toggle = RuneMagicInput.Global(RuneMagicInput.RuneSoulAction, "Rune Soul", this);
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
                PlayerActions.Say("Only rune users (Mages) have a Rune Soul.");
                return;
            }
            soul = s;
            if (canvas == null) Build();
            open = true;
            canvas.gameObject.SetActive(true);
            SocialUI.Show(group, true);
            window.Play();
            if (handle == null) handle = new SocialPanelHandle(this);
            handle.Open();
            seenMessage = soul.View.messageSeq;
            message.Show("");
            Refresh(true);
        }

        public void Close()
        {
            open = false;
            if (group != null) SocialUI.Show(group, false);
            if (canvas != null) canvas.gameObject.SetActive(false);
            handle?.Close();
        }

        // ------------------------------------------------------------------ content
        private void Refresh(bool force)
        {
            RuneSoulView v = soul.View;
            RuneCatalog c = RuneMagicDatabase.Instance.Catalog;
            if (v.messageSeq != seenMessage)
            {
                seenMessage = v.messageSeq;
                message.Show(v.message);
            }
            if (Time.unscaledTime >= nextBagLook || force)
            {
                nextBagLook = Time.unscaledTime + 0.5f;
                string bag = BagKey();
                if (bag != shownBag || force)
                {
                    shownBag = bag;
                    FillBag(c, v);
                }
            }
            if (!force && soul.Version == shownVersion && soul.RunesVersion == shownRunes && confirmUntil <= 0f)
                return;
            if (confirmUntil > 0f && Time.unscaledTime > confirmUntil)
            {
                confirmUntil = 0f;
                releaseButton.Text = "Release";
            }
            bool runesChanged = force || soul.RunesVersion != shownRunes;
            shownVersion = soul.Version;
            shownRunes = soul.RunesVersion;

            FillStats(v);
            if (runesChanged)
                FillRunes(c);
            FillDetails(c, v);
        }

        /// <summary>Soul Integrity and condition, slots, and the magical energy waiting for a rune.</summary>
        private void FillStats(RuneSoulView v)
        {
            soulValue.text = $"{v.integrity:0.#} <size=80%>{Ink.Muted($"/ {v.maxIntegrity:0.#}")}</size>  " +
                             Ink.Muted("· " + v.conditionName) + (v.collapseLocked ? "  " + Ink.Bad("(collapsed)") : "");
            soulMeter.Value = v.maxIntegrity > 0f ? v.integrity / v.maxIntegrity : 0f;
            soulMeter.Color = v.collapseLocked ? RuneUI.Bad : RuneUI.Arcane;
            slotsValue.text = $"{v.usedSlots} <size=80%>{Ink.Muted($"/ {v.capacity}")}</size>";
            string pips = v.usedSlots + "/" + v.capacity;
            if (pips != shownPips)
            {
                shownPips = pips;
                SocialUI.Clear(slotPips);
                if (v.capacity > 0 && v.capacity <= 16)
                    for (int i = 0; i < v.capacity; i++)
                        RuneUI.Icon(slotPips, RuneIcon.Diamond, i < v.usedSlots ? RuneUI.Accent : RuneUI.A(RuneUI.Line, 0.25f), 13f);
            }
            energyWaiting.text = $"{Ink.Energy($"{v.pendingEnergy:N0}")} <size=80%>{Ink.Muted("waiting")}</size>";
        }

        private void FillRunes(RuneCatalog c)
        {
            SocialUI.Clear(runeList);
            IReadOnlyList<RuneInstance> runes = soul.Runes;
            if (runes.Count == 0)
            {
                RuneUI.Empty(runeList, RuneIcon.Soul, "No runes absorbed yet.", false,
                    "Defeat monsters to find runes, then absorb them from your bag below.");
                selected = null;
                return;
            }
            if (selected == null || soul.FindRune(selected) == null)
                selected = runes[0].instanceId;
            foreach (RuneInstance r in runes)
            {
                if (r == null) continue;
                RuneInstance captured = r;
                float max = c.Balance.MaxEnergy(r.rank, r.quality);
                QualityTier tier = c.Balance.QualityTierOf(r.quality);
                int slots = RuneRules.SlotCost(c, r);
                bool isSelected = r.instanceId == selected;

                RuneButton row = RuneUI.Row(runeList, 68f, () =>
                {
                    selected = captured.instanceId;
                    confirmUntil = 0f;
                    releaseButton.Text = "Release";
                    FillRunes(RuneMagicDatabase.Instance.Catalog);
                    FillDetails(RuneMagicDatabase.Instance.Catalog, soul.View);
                });
                row.Chosen = isSelected;
                Color tint = RuneUI.Readable(RuneUI.RuneColor(c, r.runeId, r.IsComposite ? r.composite.alignments : null), false, false, true);
                RuneUI.Sigil(row.face, 40f).Show(r.runeId, tint, isSelected ? 0.6f : 0.3f);

                RectTransform text = UITheme.Column("Text", row.face, 0, 2f);
                InventoryUIFactory.Size(text, -1f, 54f, 1f);
                TextMeshProUGUI name = RuneUI.Label(text, RuneRules.DisplayName(c, r), 17f, RuneUI.Text, FontStyles.Bold);
                name.textWrappingMode = TextWrappingModes.NoWrap;
                name.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(name, -1f, 21f, 1f);
                TextMeshProUGUI info = RuneUI.Label(text, $"R{r.rank} · Q{r.quality:0} {tier?.name} · {slots} slot{(slots == 1 ? "" : "s")}" +
                                                         (r.flawed ? "  " + Ink.Warn("flawed") : ""), 13.5f, RuneUI.Muted);
                info.textWrappingMode = TextWrappingModes.NoWrap;
                info.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(info, -1f, 17f, 1f);
                RectTransform energyRow = UITheme.Row("Energy", text, 14f, 8f);
                energyRow.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
                RuneMeter m = RuneUI.Meter(energyRow, RuneUI.Energy, 6f);
                m.Snap(max > 0f ? r.energy / max : 0f);
                TextMeshProUGUI e = RuneUI.Label(energyRow, $"{r.energy:N0}/{max:N0}", 12.5f, RuneUI.Faint, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
                InventoryUIFactory.Size(e, 86f, 14f, 0f);
            }
        }

        private void FillDetails(RuneCatalog c, RuneSoulView v)
        {
            RuneInstance r = selected != null ? soul.FindRune(selected) : null;
            bool has = r != null;
            giveButton.interactable = giveAllButton.interactable = releaseButton.interactable = has;
            amount.interactable = has;
            detailTop.SetActive(has);
            energyBlock.SetActive(has);
            releaseButton.gameObject.SetActive(has);
            if (!has)
            {
                details.text = Ink.Muted("<i>Select a rune.</i>");
                energyLabel.text = "";
                energyMeter.Snap(0f);
                shownDetail = null;
                return;
            }
            RuneDef def = c.Rune(r.runeId);
            float max = c.Balance.MaxEnergy(r.rank, r.quality);
            QualityTier tier = c.Balance.QualityTierOf(r.quality);
            bool newRune = shownDetail != r.instanceId;
            shownDetail = r.instanceId;

            // The rune itself: its sigil, name and tags.
            Color tint = RuneUI.RuneColor(c, r.runeId, r.IsComposite ? r.composite.alignments : null);
            detailSigil.Show(r.runeId, RuneUI.Readable(tint, false, false, true), 0.6f);
            detailName.text = RuneRules.DisplayName(c, r);
            SocialUI.Clear(detailChips);
            RuneUI.Chip(detailChips, $"Rank {r.rank}", RuneUI.Accent);
            RuneUI.Chip(detailChips, $"Quality {r.quality:0}{(tier != null ? $" · {tier.name}" : "")}", RuneUI.Arcane);
            int slotCost = RuneRules.SlotCost(c, r);
            RuneUI.Chip(detailChips, $"{slotCost} soul slot{(slotCost == 1 ? "" : "s")}", RuneUI.Muted);
            if (def != null) RuneUI.Chip(detailChips, def.rarity.ToString(), RuneUI.Good);
            else if (r.IsComposite) RuneUI.Chip(detailChips, "Composite", RuneUI.Ember);
            if (r.flawed) RuneUI.Chip(detailChips, "Flawed", RuneUI.Warn);

            var sb = new StringBuilder();
            if (def != null)
            {
                var al = new List<string>();
                foreach (string id in def.alignments)
                {
                    AlignmentDef a = c.Alignment(id);
                    al.Add(a != null ? (string.IsNullOrEmpty(a.domain) ? a.Name : $"{a.Name} {Ink.Muted("— " + a.domain)}") : id);
                }
                if (al.Count > 0)
                {
                    RuneUI.Section(sb, Ink, "Alignment");
                    sb.Append(string.Join("; ", al)).Append('\n');
                }
                if (!string.IsNullOrEmpty(def.magicalProperties))
                {
                    RuneUI.Section(sb, Ink, "Properties");
                    sb.Append(def.magicalProperties).Append('\n');
                }
                IReadOnlyList<string> known = soul.KnownConcepts(def.id);
                int total = def.concepts.Count, knownCount = 0;
                var lines = new StringBuilder();
                foreach (ConceptDef k in def.concepts)
                {
                    if (k == null) continue;
                    if (Contains(known, k.id))
                    {
                        knownCount++;
                        RuneUI.Bullet(lines, Ink, $"<b>{k.Name}</b> {Ink.Muted("— " + k.description)}");
                    }
                }
                RuneUI.Section(sb, Ink, "Concepts");
                sb.Append(Ink.Muted($"{knownCount} known, {total - knownCount} unknown")).Append('\n');
                sb.Append(lines);
                if (total - knownCount > 0)
                    RuneUI.Bullet(sb, Ink, Ink.Faint($"<i>??? ×{total - knownCount} (discover them in dungeons)</i>"));
            }
            else if (r.IsComposite) AppendComposite(sb, c, r);
            else sb.Append(Ink.Bad("This rune is not in the Rune Magic Database.")).Append('\n');
            RuneUI.Section(sb, Ink, "Synthesis history");
            sb.Append(r.history.Count == 0 ? Ink.Muted("none yet") : r.history.Count + " synthesis(es)").Append('\n');
            var anchors = new List<string>();
            foreach (SpellRecord sp in soul.Spells)
                if (sp != null && sp.anchors.Contains(r.instanceId)) anchors.Add(sp.name);
            if (anchors.Count > 0)
            {
                RuneUI.Section(sb, Ink, "Anchors");
                sb.Append(string.Join(", ", anchors)).Append(' ').Append(Ink.Faint("(dismiss the spell to use or release this rune)")).Append('\n');
            }
            if (r.flawed)
            {
                RuneUI.Section(sb, Ink, "Flawed");
                sb.Append(Ink.Warn(FlawNames(c, r.flaws))).Append('\n');
            }
            string from = string.IsNullOrEmpty(r.origin?.source) ? r.origin?.kind : $"{r.origin.kind}: {r.origin.source}";
            if (!string.IsNullOrEmpty(from))
            {
                RuneUI.Section(sb, Ink, "Origin");
                sb.Append(from).Append('\n');
            }
            details.text = sb.ToString();

            bool full = r.energy >= max - 0.001f;
            float level = max > 0f ? Mathf.Clamp01(r.energy / max) : 0f;
            if (newRune) energyMeter.Snap(level);
            else energyMeter.Value = level;
            energyLabel.text = $"{r.energy:N0} {Ink.Muted($"/ {max:N0}")}" + (full ? "  " + Ink.Energy("<b>FULL</b>") : "");
            float space = Mathf.Max(0f, max - r.energy);
            float canGive = Mathf.Min(space, v.pendingEnergy);
            amount.minValue = 0f;
            amount.maxValue = Mathf.Max(1f, Mathf.Floor(canGive));
            if (amount.value > amount.maxValue) amount.value = amount.maxValue;
            bool canAssign = canGive >= 1f;
            giveButton.interactable = giveAllButton.interactable = amount.interactable = canAssign;
        }

        /// <summary>What a composite rune is (made by synthesis, not in the database): its purpose, essence and ingredients.</summary>
        private static void AppendComposite(StringBuilder sb, RuneCatalog c, RuneInstance r)
        {
            CompositeProfile p = r.composite;
            if (!string.IsNullOrEmpty(p.description)) sb.Append("<i>").Append(p.description).Append("</i>\n");
            var al = new List<string>();
            foreach (string id in p.alignments)
            {
                AlignmentDef a = c.Alignment(id);
                al.Add(a != null ? a.Name : id);
            }
            if (al.Count > 0)
            {
                RuneUI.Section(sb, Ink, "Alignment");
                sb.Append(string.Join("; ", al)).Append('\n');
            }
            IntentionDef intention = c.Intention(p.intentionId);
            DesiredEffectDef effect = c.Effect(p.effectId);
            if (effect != null)
            {
                RuneUI.Section(sb, Ink, "Made for");
                sb.Append(intention != null ? intention.Name + " " + Ink.Muted("—") + " " : "").Append(effect.Name).Append('\n');
            }
            if (p.aspects.Count > 0)
            {
                var essence = new List<string>();
                foreach (AspectWeight w in p.aspects)
                {
                    AspectDef a = c.Aspect(w.aspect);
                    essence.Add($"{(a != null ? a.Name : w.aspect)} {Ink.Muted($"{w.weight:0.##}")}");
                }
                RuneUI.Section(sb, Ink, "Essence");
                sb.Append(string.Join(", ", essence)).Append('\n');
            }
            var counts = new List<KeyValuePair<string, int>>();
            foreach (SynthesisIngredient ing in p.ingredients)
            {
                string name = RuneRules.DisplayName(c, ing.runeId, ing.rank);
                int at = counts.FindIndex(kv => kv.Key == name);
                if (at < 0) counts.Add(new KeyValuePair<string, int>(name, 1));
                else counts[at] = new KeyValuePair<string, int>(name, counts[at].Value + 1);
            }
            if (counts.Count > 0)
            {
                var parts = new List<string>();
                foreach (KeyValuePair<string, int> kv in counts) parts.Add(kv.Value > 1 ? $"{kv.Key} ×{kv.Value}" : kv.Key);
                RuneUI.Section(sb, Ink, "Made from");
                sb.Append(string.Join(", ", parts)).Append('\n');
            }
            RuneUI.Section(sb, Ink, "Synthesis score");
            sb.Append($"{p.score:0.#}%\n");
        }

        private static string FlawNames(RuneCatalog c, List<string> ids)
        {
            var names = new List<string>();
            foreach (string id in ids)
            {
                SynthesisFlawDef f = c.Flaw(id);
                names.Add(f != null ? f.Name : id);
            }
            return string.Join(", ", names);
        }

        private void FillBag(RuneCatalog c, RuneSoulView v)
        {
            SocialUI.Clear(bagList);
            InventoryManager inv = InventoryManager.For(soul);
            bagScratch.Clear();
            if (inv != null) inv.GetBagItems(bagScratch, true);
            var counts = new Dictionary<RuneItemSO, int>();
            foreach (InventoryItem it in bagScratch)
                if (it != null && it.itemScriptableObject is RuneItemSO ri)
                    counts[ri] = (counts.TryGetValue(ri, out int n) ? n : 0) + Mathf.Max(1, it.stackCurrent);
            string refusal = null;
            foreach (KeyValuePair<RuneItemSO, int> kv in counts)
            {
                RuneItemSO item = kv.Key;
                RuneDrop d = item.Drop;
                float max = c.Balance.MaxEnergy(d.rank, d.quality);
                bool fits = soul.CanAbsorb(d, out string why);
                if (!fits && refusal == null) refusal = why;

                RectTransform row = RuneUI.Tile(bagList, 56f, false, 10f);
                Color tint = RuneUI.Readable(RuneUI.RuneColor(c, d.runeId), false, false, true);
                RuneUI.Sigil(row, 32f).Show(d.runeId, tint, 0.3f);
                RectTransform text = UITheme.Column("Text", row, 0, 1f);
                InventoryUIFactory.Size(text, -1f, 44f, 1f);
                TextMeshProUGUI name = RuneUI.Label(text, $"{item.Name} {Ink.Muted($"×{kv.Value}")}", 15.5f, RuneUI.Text, FontStyles.Bold);
                name.textWrappingMode = TextWrappingModes.NoWrap;
                name.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(name, -1f, 20f, 1f);
                TextMeshProUGUI info = RuneUI.Label(text, $"Q{d.quality:0} · {Mathf.Min(d.energy, max):N0}/{max:N0} · {RuneRules.SlotCost(c, d.runeId)} slot(s)",
                    13f, RuneUI.Muted);
                info.textWrappingMode = TextWrappingModes.NoWrap;
                info.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(info, -1f, 17f, 1f);
                RuneButton absorb = RuneUI.Button(row, fits ? "Absorb" : "No room", () => soul.RequestAbsorb(item),
                    fits ? RuneButtonKind.Primary : RuneButtonKind.Secondary, false, 104f, 34f);
                absorb.interactable = fits;
            }
            if (counts.Count == 0)
                bagHint.text = Ink.Faint("No runes in your bag.");
            else
                bagHint.text = refusal != null ? Ink.Warn(refusal) : Ink.Muted($"{v.FreeSlots} free slot(s): absorbing binds the rune to your soul.");
        }

        private string BagKey()
        {
            InventoryManager inv = InventoryManager.For(soul);
            if (inv == null) return "";
            bagScratch.Clear();
            inv.GetBagItems(bagScratch, true);
            var sb = new StringBuilder();
            foreach (InventoryItem it in bagScratch)
                if (it != null && it.itemScriptableObject is RuneItemSO ri)
                    sb.Append(ItemDatabase.Id(ri)).Append('x').Append(it.stackCurrent).Append(';');
            sb.Append('|').Append(soul.View.usedSlots).Append('/').Append(soul.View.capacity);
            return sb.ToString();
        }

        private static bool Contains(IReadOnlyList<string> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] == id) return true;
            return false;
        }

        // ------------------------------------------------------------------ actions
        private void Give(bool all)
        {
            if (selected == null) return;
            soul.RequestAssignEnergy(selected, all ? 0f : Mathf.Max(1f, amount.value));
        }

        private void Release()
        {
            if (selected == null) return;
            if (confirmUntil <= 0f)
            {
                RuneInstance r = soul.FindRune(selected);
                confirmUntil = Time.unscaledTime + 4f;
                releaseButton.Text = r != null && r.energy > 0f ? $"Confirm: lose {r.energy:N0} energy?" : "Confirm release?";
                return;
            }
            confirmUntil = 0f;
            releaseButton.Text = "Release";
            soul.RequestRelease(selected);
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
            canvas = RuneUI.Canvas("Rune Soul Window", 72);
            window = RuneUI.Window(canvas.transform, "Rune Soul", new Vector2(1160f, 800f), "Rune Soul", Close, null, RuneIcon.Soul);
            group = window.Group;
            window.Subtitle.text = "The runes bound to your soul, and the ones waiting in your bag.";

            // The soul at a glance: integrity, slots, energy waiting.
            window.Extras.gameObject.SetActive(true);
            RectTransform stats = UITheme.Row("Stats", window.Extras, 70f, 12f);
            RectTransform soulCard = StatCard(stats, RuneIcon.Soul, "Soul integrity", RuneUI.Arcane, out soulValue);
            soulMeter = RuneUI.Meter(soulCard, RuneUI.Arcane, 6f);
            RectTransform slotCard = StatCard(stats, RuneIcon.Diamond, "Soul slots", RuneUI.Accent, out slotsValue);
            slotPips = UITheme.Row("Pips", slotCard, 13f, 4f);
            slotPips.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            RectTransform energyCard = StatCard(stats, RuneIcon.Sparkle, "Magical energy", RuneUI.Energy, out energyWaiting);
            TextMeshProUGUI energyHint = RuneUI.Label(energyCard, "Choose a rune to give it to.", 12.5f, RuneUI.Faint, FontStyles.Italic);
            InventoryUIFactory.Size(energyHint, -1f, 14f, 1f);

            HorizontalLayoutGroup columns = InventoryUIFactory.Horizontal(window.Content.gameObject, 18f);
            columns.childForceExpandHeight = true;

            // Left: the runes in the soul, and under them the ones in the bag.
            RectTransform left = UITheme.Column("Left", window.Content, 0, 6f);
            LayoutElement lle = InventoryUIFactory.Size(left, 420f, -1f, 0f);
            lle.flexibleHeight = 1f;
            RuneUI.Header(left, "Runes in your soul");
            runeList = RuneUI.Scroll(left, "Runes", out _, 6f);
            RuneUI.Header(left, "In your bag");
            bagHint = RuneUI.Label(left, "", 13.5f, RuneUI.Muted, FontStyles.Italic);
            bagHint.textWrappingMode = TextWrappingModes.Normal;
            InventoryUIFactory.Size(bagHint, -1f, 32f, 1f);
            bagList = RuneUI.Scroll(left, "Bag", out _, 6f);
            LayoutElement ble = bagList.parent.parent.GetComponent<LayoutElement>();
            ble.flexibleHeight = 0f;
            ble.minHeight = ble.preferredHeight = 140f;

            // Right: the selected rune.
            RectTransform card = RuneUI.Card(window.Content, "Rune", 20, 10f);
            LayoutElement cardLe = InventoryUIFactory.Size(card, -1f, -1f, 1f);
            cardLe.flexibleHeight = 1f;
            RuneMotes motes = UITheme.Area("Motes", card, Vector2.zero, Vector2.one).gameObject.AddComponent<RuneMotes>();
            motes.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            motes.transform.SetAsFirstSibling();

            RectTransform top = UITheme.Row("Top", card, 84f, 16f);
            top.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            detailTop = top.gameObject;
            detailSigil = RuneUI.Sigil(top, 72f, true, true);
            RectTransform naming = UITheme.Column("Naming", top, 0, 6f);
            InventoryUIFactory.Size(naming, -1f, 70f, 1f);
            naming.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
            detailName = RuneUI.Label(naming, "", 25f, RuneUI.Text, FontStyles.Bold);
            detailName.textWrappingMode = TextWrappingModes.NoWrap;
            detailName.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(detailName, -1f, 32f, 1f);
            detailChips = RuneUI.ChipRow(naming);

            // Energy: the meter, and giving it some of the soul's waiting energy.
            RectTransform energy = UITheme.Column("Energy", card, 0, 8f);
            energyBlock = energy.gameObject;
            RectTransform energyHead = UITheme.Row("Energy Head", energy, 20f, 8f);
            energyHead.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            TextMeshProUGUI energyTitle = RuneUI.Label(energyHead, "Energy", 14f, RuneUI.Muted, FontStyles.SmallCaps | FontStyles.Bold);
            energyTitle.characterSpacing = 4f;
            InventoryUIFactory.Size(energyTitle, -1f, 20f, 1f);
            energyLabel = RuneUI.Label(energyHead, "", 16f, RuneUI.Text, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
            InventoryUIFactory.Size(energyLabel, 240f, 20f, 0f);
            energyMeter = RuneUI.Meter(energy, RuneUI.Energy, 12f);
            RectTransform give = UITheme.Row("Give", energy, 40f, 10f);
            give.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            amount = RuneUI.Slider(give, 0f, 1f, 0f, true);
            giveButton = RuneUI.Button(give, "Give", () => Give(false), RuneButtonKind.Secondary, false, 124f);
            giveAllButton = RuneUI.Button(give, "Give all", () => Give(true), RuneButtonKind.Primary, false, 124f, 40f, RuneIcon.Sparkle);
            amount.onValueChanged.AddListener(x => giveButton.Text = $"Give {x:N0}");

            RuneUI.Divider(card, false, 12f);
            RectTransform about = RuneUI.Scroll(card, "About", out _, 4f, false, 4);
            details = RuneUI.Paragraph(about, "", 15.5f, RuneUI.Text);

            RectTransform bottom = UITheme.Row("Bottom", card, 40f, 10f);
            bottom.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
            UITheme.Spacer(bottom);
            releaseButton = RuneUI.Button(bottom, "Release", Release, RuneButtonKind.Danger, false, 280f);

            // Footer: messages on the left, the other rune windows on the right.
            message = RuneUI.Message(window.Footer);
            RuneUI.Button(window.Footer, "Synthesis", SynthesisWindow.Show, RuneButtonKind.Secondary, false, 150f, 40f, RuneIcon.Sparkle);
            RuneUI.Button(window.Footer, "Spellbook", SpellbookWindow.Show, RuneButtonKind.Secondary, false, 150f, 40f, RuneIcon.Book);
            RuneUI.Button(window.Footer, "Grimoire", GrimoireWindow.Show, RuneButtonKind.Secondary, false, 150f, 40f, RuneIcon.Quill);

            SocialUI.Show(group, false);
            canvas.gameObject.SetActive(false);
        }

        /// <summary>A small card with an icon, a small-caps label and a value under it; returns its column (for a meter or a hint).</summary>
        private static RectTransform StatCard(Transform parent, RuneIcon icon, string label, Color color, out TextMeshProUGUI value)
        {
            Image bg = RuneUI.Rounded(label, parent, RuneUI.A(RuneUI.Panel, 0.85f), RuneUI.RadiusCard);
            RuneUI.OutlineOver(bg.transform, RuneUI.A(RuneUI.Line, 0.1f));
            HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(bg.gameObject, 12f);
            h.padding = new RectOffset(14, 14, 8, 8);
            h.childForceExpandHeight = false;
            InventoryUIFactory.Size(bg, -1f, 70f, 1f);
            Image i = RuneUI.Icon(bg.transform, icon, color, 26f);
            i.gameObject.name = "Icon";
            RectTransform col = UITheme.Column("Column", bg.transform, 0, 3f);
            InventoryUIFactory.Size(col, -1f, 54f, 1f);
            col.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
            TextMeshProUGUI l = RuneUI.Label(col, label, 12.5f, RuneUI.Muted, FontStyles.SmallCaps | FontStyles.Bold);
            l.characterSpacing = 4f;
            InventoryUIFactory.Size(l, -1f, 15f, 1f);
            value = RuneUI.Label(col, "", 19f, RuneUI.Text, FontStyles.Bold);
            value.textWrappingMode = TextWrappingModes.NoWrap;
            value.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(value, -1f, 22f, 1f);
            return col;
        }
    }
}
