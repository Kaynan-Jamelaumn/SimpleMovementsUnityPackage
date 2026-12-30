using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RuneMagic
{
    /// <summary>
    /// The Grimoire: the book a Mage starts with. Its pages hold <b>prints</b>, copies of runes of a Mage's soul.
    /// <list type="bullet">
    /// <item>On a blank page the book's author <b>imprints</b> a rune of their soul: a copy is written and the rune loses part of its energy
    /// (the window shows the cost; a rune that does not hold that much cannot be imprinted).</item>
    /// <item>A Mage who holds the book <b>absorbs</b> the print of a page: it becomes a rune of their soul with no energy, if the soul has
    /// room; the page is then used (a print is absorbed once).</item>
    /// <item>A Mage who holds <b>another Mage's grimoire</b> (a trade, a drop, a loot) reads it and absorbs from it the same way.</item>
    /// <item>The author may erase a print (nothing is given back).</item>
    /// </list>
    /// The window only <b>asks</b>: every action is a request the server checks again (<see cref="RuneSoul.RequestImprint"/> and friends).
    /// Opened by using a grimoire item, from the Rune Soul window's Grimoire button, or by the input action named in Settings ▸ Grimoire
    /// Action ("Grimoire") of the Input Actions asset (no key is fixed in code). Only rune users can open it. Created automatically.
    /// It looks like an open book in a leather cover: the contents on the left page, the chosen page on the right (<see cref="RuneUI"/>).
    /// </summary>
    public class GrimoireWindow : MonoBehaviour, IGameplayPanel
    {
        private static GrimoireWindow instance;

        private GlobalInputBinding toggle;
        private Canvas canvas;
        private CanvasGroup group;
        private RuneWindow window;
        private SocialPanelHandle handle;
        private bool open;

        private RuneMessage message;
        private RectTransform booksRow, pagesContent, rightContent;
        private TextMeshProUGUI pageTitle;

        private RuneSoul soul;
        private int selectedPage = -1;
        private int shownVersion = -1, shownRunes = -1;
        private string shownSignature = "";
        private int seenOpenSeq;
        private int seenMessage;
        private float nextPoll;
        private float nextWatch;
        private float eraseUntil;
        private int lastFree = -1;
        private readonly List<GrimoireItemSO> held = new List<GrimoireItemSO>();
        private readonly StringBuilder signature = new StringBuilder();

        private static RuneInk Ink => RuneUI.OnPaper;

        public string PanelName => "Grimoire";

        /// <summary>Is the window open?</summary>
        public static bool IsOpen => instance != null && instance.open;

        /// <summary>Opens or closes the window for the local player.</summary>
        public static void Toggle()
        {
            if (instance == null) return;
            if (instance.open) instance.Close();
            else instance.RequestOpen();
        }

        /// <summary>Opens the player's grimoire (the Rune Soul window's button): the book is asked for, and the window opens when it arrives.</summary>
        public static void Show()
        {
            if (instance != null && !instance.open) instance.RequestOpen();
        }

        public void ClosePanel() => Close();

        private static RuneCatalog Catalog => RuneMagicDatabase.Instance.Catalog;

        private void OnEnable()
        {
            instance = this;
            if (!Application.isBatchMode) // a headless server has no player to open it
                toggle = RuneMagicInput.Global(RuneMagicInput.GrimoireAction, "Grimoire", this);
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
            {
                // A grimoire item was used (or the button asked): the server answered with the book. Looked for four times a second,
                // and never on a headless server (nobody there opens a window).
                if (Application.isBatchMode || Time.unscaledTime < nextWatch) return;
                nextWatch = Time.unscaledTime + 0.25f;
                RuneSoul s = RuneSoul.Local;
                if (s != null && s.GrimoireView.openSeq != seenOpenSeq)
                {
                    seenOpenSeq = s.GrimoireView.openSeq;
                    if (s.View.runeUser && s.GrimoireView.itemId.Length > 0) Open(s);
                }
                return;
            }
            // The book left the inventory (traded, dropped) or the player is no Mage any more: the server emptied the view.
            if (soul == null || !soul.View.runeUser || soul.GrimoireView.itemId.Length == 0)
            {
                Close();
                return;
            }
            if (eraseUntil > 0f && Time.unscaledTime > eraseUntil)
            {
                eraseUntil = 0f;
                shownSignature = "";
            }
            if (Time.unscaledTime < nextPoll)
                return;
            nextPoll = Time.unscaledTime + 0.2f;
            Refresh(false);
        }

        // ------------------------------------------------------------------ open / close
        private void RequestOpen()
        {
            RuneSoul s = RuneSoul.Local;
            if (s == null || !s.View.runeUser)
            {
                PlayerActions.Say("Only rune users (Mages) read a grimoire.");
                return;
            }
            s.HeldGrimoires(held);
            if (held.Count == 0)
            {
                PlayerActions.Say("You hold no grimoire.");
                return;
            }
            s.RequestOpenGrimoire(Preferred(s).RuntimeId);
        }

        /// <summary>The book to open: the one already open if still held, else the player's own (by the author's name), else the first.</summary>
        private GrimoireItemSO Preferred(RuneSoul s)
        {
            string current = s.GrimoireView.itemId;
            foreach (GrimoireItemSO g in held)
                if (g.RuntimeId == current) return g;
            CombatEntity e = s.Entity;
            string own = e != null ? GrimoireIds.CleanTag(PartySystem.NameOf(e)) : "";
            foreach (GrimoireItemSO g in held)
                if (g.Author == own) return g;
            return held[0];
        }

        private void Open(RuneSoul s)
        {
            soul = s;
            if (canvas == null) Build();
            RuneSoulWindow.CloseWindow();
            open = true;
            canvas.gameObject.SetActive(true);
            SocialUI.Show(group, true);
            window.Play();
            if (handle == null) handle = new SocialPanelHandle(this);
            handle.Open();
            seenOpenSeq = soul.GrimoireView.openSeq;
            seenMessage = soul.View.messageSeq;
            message.Show("");
            eraseUntil = 0f;
            selectedPage = -1;
            shownSignature = "";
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
            GrimoireView v = soul.GrimoireView;
            soul.HeldGrimoires(held);

            RuneSoulView sv = soul.View;
            if (sv.messageSeq != seenMessage)
            {
                seenMessage = sv.messageSeq;
                message.Show(sv.message);
            }
            RuneInk dark = RuneUI.OnDark;
            if (v.itemId.Length == 0)
            {
                window.Title.text = "Grimoire";
                window.Subtitle.text = dark.Muted("Opening the grimoire…");
            }
            else
            {
                window.Title.text = string.IsNullOrEmpty(v.title) ? "Grimoire" : v.title;
                window.Subtitle.text = $"{v.Filled} of {v.pages.Count} pages written · " +
                                       (v.isAuthor ? dark.Good("your own book") : dark.Energy("another Mage's book: you can read it and absorb from it")) +
                                       dark.Muted($" · soul {soul.UsedSlots} / {soul.Capacity} slots");
            }

            signature.Clear();
            signature.Append(soul.GrimoireVersion).Append('|').Append(selectedPage).Append('|').Append(v.itemId).Append('|');
            foreach (GrimoireItemSO g in held) signature.Append(g.RuntimeId).Append(',');
            string sig = signature.ToString();
            if (!force && sig == shownSignature && soul.RunesVersion == shownRunes && soul.FreeSlots == lastFree)
                return;
            shownSignature = sig;
            shownRunes = soul.RunesVersion;
            lastFree = soul.FreeSlots;
            if (selectedPage < 0 || selectedPage >= v.pages.Count) selectedPage = FirstUseful(v);
            Rebuild();
        }

        /// <summary>The page to show first: a blank one to write on for the author, else the first print.</summary>
        private static int FirstUseful(GrimoireView v)
        {
            for (int i = 0; i < v.pages.Count; i++)
                if (v.pages[i].filled) return i;
            if (v.canWrite)
                for (int i = 0; i < v.pages.Count; i++)
                    if (!v.pages[i].spent) return i;
            return v.pages.Count > 0 ? 0 : -1;
        }

        private void Select(int page)
        {
            selectedPage = page;
            eraseUntil = 0f;
            message.Show("");
            shownSignature = "";
            Refresh(true);
        }

        // ------------------------------------------------------------------ building
        private void Rebuild()
        {
            SocialUI.Clear(booksRow);
            SocialUI.Clear(pagesContent);
            SocialUI.Clear(rightContent);
            GrimoireView v = soul.GrimoireView;
            RuneCatalog c = Catalog;

            // The books held: the open one is lit; another can be opened.
            booksRow.gameObject.SetActive(held.Count > 1);
            foreach (GrimoireItemSO g in held)
            {
                GrimoireItemSO captured = g;
                bool shown = g.RuntimeId == v.itemId;
                RuneButton b = RuneUI.Button(booksRow, g.Name, () => soul.RequestOpenGrimoire(captured.RuntimeId), RuneButtonKind.Secondary,
                    false, 210f, 34f, RuneIcon.Book);
                b.Chosen = shown;
                b.interactable = !shown;
                b.name = "Book " + g.Serial;
            }

            if (v.itemId.Length == 0)
            {
                RuneUI.Empty(pagesContent, RuneIcon.Book, "Nothing is open yet.", true);
                pageTitle.text = "";
                return;
            }

            for (int i = 0; i < v.pages.Count; i++)
            {
                GrimoirePageView p = v.pages[i];
                int index = i;
                RuneButton row = RuneUI.Row(pagesContent, p.filled ? 54f : 40f, () => Select(index), true, 10f);
                row.Chosen = i == selectedPage;
                row.name = "Page " + (i + 1);
                TextMeshProUGUI number = RuneUI.Label(row.face, $"{i + 1}", 16f, RuneUI.Gilded, FontStyles.Bold, TextAlignmentOptions.MidlineRight);
                InventoryUIFactory.Size(number, 26f, 22f, 0f);
                if (p.filled)
                {
                    Color tint = RuneUI.Readable(RuneUI.RuneColor(c, p.runeId), true);
                    RuneUI.Sigil(row.face, 30f, true).Show(p.runeId, tint, 0.22f);
                    RectTransform text = UITheme.Column("Text", row.face, 0, 1f);
                    InventoryUIFactory.Size(text, -1f, 42f, 1f);
                    TextMeshProUGUI name = RuneUI.Label(text, p.name, 16f, RuneUI.Ink, FontStyles.Bold);
                    name.textWrappingMode = TextWrappingModes.NoWrap;
                    name.overflowMode = TextOverflowModes.Ellipsis;
                    InventoryUIFactory.Size(name, -1f, 20f, 1f);
                    TextMeshProUGUI info = RuneUI.Label(text, $"rank {p.rank} · {p.qualityName}{(p.composite ? " · composite" : "")}" +
                                                             (string.IsNullOrEmpty(p.note) ? "" : " · " + p.note), 13f, RuneUI.InkMuted);
                    info.textWrappingMode = TextWrappingModes.NoWrap;
                    info.overflowMode = TextOverflowModes.Ellipsis;
                    InventoryUIFactory.Size(info, -1f, 17f, 1f);
                }
                else
                {
                    RuneUI.Icon(row.face, p.spent ? RuneIcon.Lock : RuneIcon.Quill, RuneUI.A(RuneUI.InkFaint, 0.8f), 16f);
                    TextMeshProUGUI t = RuneUI.Label(row.face, p.spent ? "spent page" : "blank", 15f, RuneUI.InkMuted, FontStyles.Italic);
                    InventoryUIFactory.Size(t, -1f, 20f, 1f);
                }
            }

            GrimoirePageView current = v.Page(selectedPage);
            if (current == null)
            {
                pageTitle.text = "";
                RuneUI.Empty(rightContent, RuneIcon.Book, "Choose a page.", true);
                return;
            }
            pageTitle.text = $"Page {current.index + 1}";
            if (current.filled) BuildPrint(v, current);
            else BuildBlank(v, current);
        }

        private void BuildPrint(GrimoireView v, GrimoirePageView p)
        {
            GrimoireBalance g = Catalog.Grimoire;
            RectTransform top = UITheme.Row("Print", rightContent, 84f, 16f);
            HorizontalLayoutGroup th = top.GetComponent<HorizontalLayoutGroup>();
            th.childForceExpandHeight = false;
            th.padding = new RectOffset(0, 44, 0, 0); // clear of the bookmark
            Color tint = RuneUI.Readable(RuneUI.RuneColor(Catalog, p.runeId), true);
            RuneUI.Sigil(top, 72f, true, true).Show(p.runeId, tint, 0.3f);
            RectTransform naming = UITheme.Column("Naming", top, 0, 6f);
            InventoryUIFactory.Size(naming, -1f, 76f, 1f);
            naming.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.MiddleLeft;
            TextMeshProUGUI name = RuneUI.Label(naming, p.name, 24f, RuneUI.Ink, FontStyles.Bold);
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.overflowMode = TextOverflowModes.Ellipsis;
            InventoryUIFactory.Size(name, -1f, 30f, 1f);
            RectTransform chips = RuneUI.ChipRow(naming);
            RuneUI.Chip(chips, $"Rank {p.rank}", RuneUI.Gilded, true);
            RuneUI.Chip(chips, $"Quality {p.quality:0}{(string.IsNullOrEmpty(p.qualityName) ? "" : " · " + p.qualityName)}", RuneUI.C(RuneArtPixels.Tokens.InkArcane), true);
            RuneUI.Chip(chips, $"{p.slots} soul slot{(p.slots == 1 ? "" : "s")}", RuneUI.InkMuted, true);

            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(p.by)) sb.Append(Ink.Muted("Imprinted by")).Append(' ').Append("<b>").Append(p.by).Append("</b>\n\n");
            sb.Append("A print is only what the rune is: absorbed, it becomes a rune of your soul <b>with no energy</b>; you must give it energy yourself. " +
                      (g != null && g.pageFreeAfterAbsorb ? "The page is blank again." : "The page is used up.") + " A print can be absorbed once.");
            RuneUI.Paragraph(rightContent, sb.ToString(), 15.5f, RuneUI.Ink);
            UITheme.Spacer(rightContent, false);

            bool fits = soul.CanFit(p.slots);
            int index = p.index;
            RuneButton absorb = RuneUI.Button(rightContent, fits ? "Absorb into my soul" : $"No room (needs {p.slots} slot{(p.slots == 1 ? "" : "s")}, {soul.FreeSlots} free)",
                () => { message.Show(""); soul.RequestAbsorbPrint(v.itemId, index); shownSignature = ""; },
                RuneButtonKind.Primary, true, 0f, 42f, fits ? RuneIcon.Soul : (RuneIcon?)null);
            absorb.interactable = fits;
            absorb.name = "Absorb";

            if (v.canErase)
            {
                RuneButton erase = RuneUI.Button(rightContent, eraseUntil > 0f ? "Really erase? (nothing is given back)" : "Erase this print", () =>
                {
                    if (eraseUntil <= 0f)
                    {
                        eraseUntil = Time.unscaledTime + 4f;
                        message.Show("Erasing destroys the print: the rune you imprinted does not get its energy back. Click again to confirm.",
                            RuneMessage.Tone.Warn);
                        shownSignature = "";
                        return;
                    }
                    eraseUntil = 0f;
                    message.Show("");
                    soul.RequestErasePrint(v.itemId, index);
                    shownSignature = "";
                }, RuneButtonKind.Danger, true, 0f, 36f);
                erase.name = "Erase";
            }
        }

        private void BuildBlank(GrimoireView v, GrimoirePageView p)
        {
            if (p.spent)
            {
                RuneUI.Empty(rightContent, RuneIcon.Lock, "This page is spent: nothing can be written on it again.", true);
                return;
            }
            if (!v.canWrite)
            {
                RuneUI.Empty(rightContent, RuneIcon.Quill, "This page is blank.", true,
                    "Only the author writes in this grimoire: you can read it and absorb the prints on its pages.");
                return;
            }
            GrimoireBalance g = Catalog.Grimoire;
            RuneUI.Paragraph(rightContent, "<b>Imprint a rune on this page.</b>\n" + Ink.Muted("A copy of the rune is written; the rune stays in your soul and ") +
                                           "<b>loses the energy shown</b>" + Ink.Muted(". A rune that does not hold that much energy cannot be imprinted: give it energy first."),
                15.5f, RuneUI.Ink);
            IReadOnlyList<RuneInstance> runes = soul.Runes;
            if (runes.Count == 0)
            {
                RuneUI.Empty(rightContent, RuneIcon.Soul, "You hold no runes in your soul.", true);
                return;
            }
            RuneCatalog c = Catalog;
            RectTransform list = RuneUI.Scroll(rightContent, "Runes", out _, 6f, true);
            for (int i = 0; i < runes.Count; i++)
            {
                RuneInstance r = runes[i];
                if (r == null) continue;
                float cost = RuneSoul.ImprintCostOf(r);
                float max = c.Balance.MaxEnergy(r.rank, r.quality);
                bool allowed = !(r.IsComposite && g != null && !g.allowComposite);
                bool enough = r.energy + 1e-3f >= cost;
                string state = !allowed ? Ink.Bad("cannot be imprinted")
                    : enough ? Ink.Good($"cost {cost:N0}")
                    : Ink.Bad($"cost {cost:N0}: needs {cost - r.energy:N0} more");
                string runeId = r.instanceId;
                int page = p.index;
                RuneButton b = RuneUI.Row(list, 56f, () =>
                {
                    message.Show("");
                    soul.RequestImprint(v.itemId, page, runeId);
                    shownSignature = "";
                }, true, 10f);
                b.interactable = allowed && enough;
                b.name = "Imprint " + r.runeId;
                Color tint = RuneUI.Readable(RuneUI.RuneColor(c, r.runeId, r.IsComposite ? r.composite.alignments : null), true);
                RuneUI.Sigil(b.face, 32f, true).Show(r.runeId, RuneUI.A(tint, allowed && enough ? 1f : 0.55f), 0.2f);
                RectTransform text = UITheme.Column("Text", b.face, 0, 1f);
                InventoryUIFactory.Size(text, -1f, 44f, 1f);
                TextMeshProUGUI name = RuneUI.Label(text, $"<b>{RuneRules.DisplayName(c, r)}</b>  {Ink.Muted($"rank {r.rank} · energy {r.energy:N0} / {max:N0}")}",
                    15f, RuneUI.Ink);
                name.textWrappingMode = TextWrappingModes.NoWrap;
                name.overflowMode = TextOverflowModes.Ellipsis;
                InventoryUIFactory.Size(name, -1f, 20f, 1f);
                TextMeshProUGUI st = RuneUI.Label(text, state, 13.5f, RuneUI.Ink, FontStyles.Bold);
                InventoryUIFactory.Size(st, -1f, 18f, 1f);
                if (allowed && enough) RuneUI.Icon(b.face, RuneIcon.Quill, RuneUI.Gilded, 18f);
            }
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
            canvas = RuneUI.Canvas("Grimoire Window", 74);
            window = RuneUI.Window(canvas.transform, "Grimoire", new Vector2(1160f, 780f), "Grimoire", Close, RuneUI.GrimoireCover, RuneIcon.Quill);
            group = window.Group;

            window.Extras.gameObject.SetActive(true);
            booksRow = UITheme.Row("Books", window.Extras, 36f, 8f);
            booksRow.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;

            RuneUI.Book(window.Content, out RectTransform leftPage, out RectTransform rightPage, 1f, 1.3f);
            RuneUI.Header(leftPage, "Contents", true);
            pagesContent = RuneUI.Scroll(leftPage, "Pages", out _, 4f, true);

            RuneUI.Bookmark(rightPage, 40f, 120f, RuneUI.Heading);
            pageTitle = RuneUI.Label(rightPage, "", 15f, RuneUI.Heading, FontStyles.SmallCaps | FontStyles.Bold);
            pageTitle.characterSpacing = 4f;
            InventoryUIFactory.Size(pageTitle, -1f, 24f, 1f);
            rightContent = UITheme.Column("Page", rightPage, 0, 12f);
            LayoutElement rle = InventoryUIFactory.Size(rightContent, -1f, 60f, 1f);
            rle.flexibleHeight = 1f;

            message = RuneUI.Message(window.Footer);
            RuneUI.Button(window.Footer, "Rune Soul", () => { Close(); RuneSoulWindow.Toggle(); }, RuneButtonKind.Secondary, false, 170f, 40f, RuneIcon.Soul);

            SocialUI.Show(group, false);
            canvas.gameObject.SetActive(false);
        }
    }
}
