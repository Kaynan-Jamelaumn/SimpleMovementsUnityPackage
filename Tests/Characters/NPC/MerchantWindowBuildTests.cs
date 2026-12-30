#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using RuneMagic;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace InventorySystem.Tests
{
    /// <summary>
    /// Edit Mode tests of the generated shop window and NPC conversation window in the warm look
    /// (<see cref="MerchantUIBuilder"/>, <see cref="NPCDialogueWindow.Create"/>): the shop builds hidden on a full-screen
    /// layer around its framed window, every button and tab in it is a warm button, a tab lights up in the skin's colours
    /// when chosen, a tinted button picks the more readable label, a skin made with the old cool look takes the warm one
    /// and keeps what somebody changed, the skin's font scale grows each text once, laid out everything fits the window,
    /// the confirmation veils the whole window, and the conversation window is a warm card whose options are rows and
    /// whose Continue button says Done (with a check) on the last line. They run in the Unity Test Runner (category
    /// "RequiresEngine"); a real shop and a real conversation are checked in play mode (see the docs).
    /// </summary>
    [Category("RequiresEngine")]
    public class MerchantWindowBuildTests
    {
        private readonly List<Object> made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in made)
                if (o != null) Object.DestroyImmediate(o);
            made.Clear();
        }

        private MerchantUISkin Skin()
        {
            var skin = ScriptableObject.CreateInstance<MerchantUISkin>();
            made.Add(skin);
            return skin;
        }

        private Transform NewCanvas()
        {
            var go = new GameObject("Shop canvas (test)", typeof(RectTransform));
            made.Add(go);
            go.AddComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            return go.transform;
        }

        private MerchantWindow BuildShop(MerchantUISkin skin)
        {
            MerchantWindow w = MerchantUIBuilder.BuildWindow(NewCanvas(), skin);
            Assert.IsNotNull(w, "no window");
            return w;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                Transform found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private static RuneButton Named(Component root, string name)
        {
            foreach (RuneButton b in root.GetComponentsInChildren<RuneButton>(true))
                if (b.name == name) return b;
            Assert.Fail("no button " + name);
            return null;
        }

        private static void AssertColor(Color expected, Color actual, string message)
        {
            Assert.AreEqual(expected.r, actual.r, 0.002f, message + " (red)");
            Assert.AreEqual(expected.g, actual.g, 0.002f, message + " (green)");
            Assert.AreEqual(expected.b, actual.b, 0.002f, message + " (blue)");
            Assert.AreEqual(expected.a, actual.a, 0.002f, message + " (alpha)");
        }

        /// <summary>
        /// The label is the more readable of the dark and the cream one, and at least 3:1 on the fill (WCAG's floor for
        /// large text, such as these bold labels; no fill leaves both labels under 3.4:1).
        /// </summary>
        private static void AssertReadable(RuneButton b, string where)
        {
            uint fill = RuneUI.U(b.fill.color);
            double dark = RuneArtPixels.Contrast(RuneArtPixels.Tokens.PrimaryLabel, fill);
            double cream = RuneArtPixels.Contrast(RuneArtPixels.Tokens.Text, fill);
            double label = RuneArtPixels.Contrast(RuneUI.U(b.label.color), fill);
            Assert.AreEqual(System.Math.Max(dark, cream), label, 0.01, "the label is not the more readable one " + where);
            Assert.GreaterOrEqual(label, 3.0, "the label is hard to read " + where);
        }

        // ------------------------------------------------------------------ the shop
        [Test]
        public void TheShopBuildsHiddenOnAFullScreenLayerAroundTheFramedWindow()
        {
            MerchantUISkin skin = Skin();
            MerchantWindow w = BuildShop(skin);
            var layer = (RectTransform)w.transform;
            Assert.IsFalse(w.gameObject.activeSelf, "hidden until a merchant is opened");
            Assert.AreEqual(Vector2.zero, layer.anchorMin, "the layer covers the screen");
            Assert.AreEqual(Vector2.one, layer.anchorMax, "the layer covers the screen");

            RectTransform frame = w.Frame;
            Assert.AreNotSame(layer, frame, "the window inside the layer is the one that is sized and fitted");
            Assert.AreSame(layer, frame.parent, "the window sits on the layer");
            Assert.AreEqual(skin.windowSize, frame.sizeDelta, "the window has the skin's size");
            Assert.IsNotNull(frame.GetComponent<UIWindowFit>(), "the window does not shrink to fit a small screen");
            var motion = frame.GetComponent<RuneWindowMotion>();
            Assert.IsNotNull(motion, "no opening motion");
            Assert.IsTrue(motion.playOnEnable, "the window settles in each time it opens");
            foreach (string part in new[] { "Crest", "Purse", "Tools", "Categories", "Subcategories", "Items", "Details", "Confirm" })
                Assert.IsNotNull(FindDeep(layer, part), "no " + part);
            Assert.IsFalse(FindDeep(layer, "PortraitFrame").gameObject.activeSelf, "the crest shows until a merchant with a portrait opens");
        }

        [Test]
        public void EveryButtonAndTabOfTheShopIsAWarmButton()
        {
            MerchantWindow w = BuildShop(Skin());
            UnityEngine.UI.Button[] buttons = w.GetComponentsInChildren<UnityEngine.UI.Button>(true);
            Assert.Greater(buttons.Length, 8, "too few buttons");
            foreach (UnityEngine.UI.Button b in buttons)
                Assert.IsInstanceOf<RuneButton>(b, b.name + " is a plain button of the old look");
            MerchantTabButton[] tabs = w.GetComponentsInChildren<MerchantTabButton>(true);
            Assert.AreEqual(4, tabs.Length, "Buy, Sell, Affordable and In stock");
            foreach (MerchantTabButton tab in tabs)
                Assert.IsInstanceOf<RuneButton>(tab.Button, tab.name + " is not a warm button");
        }

        [Test]
        public void ATabLightsUpInTheSkinsColoursWhenChosen()
        {
            MerchantUISkin skin = Skin();
            MerchantWindow w = BuildShop(skin);
            MerchantTabButton buy = null;
            foreach (MerchantTabButton t in w.GetComponentsInChildren<MerchantTabButton>(true))
                if (t.GetComponentInChildren<TextMeshProUGUI>(true).text == "Buy") buy = t;
            Assert.IsNotNull(buy, "no Buy tab");
            var b = (RuneButton)buy.Button;
            Assert.IsNotNull(b.icon, "Buy has no picture");

            Assert.IsFalse(b.Chosen);
            AssertColor(skin.tabColor, b.fill.color, "a tab that is not chosen has the skin's tab colour");
            AssertColor(skin.mutedTextColor, b.label.color, "and a quiet label");

            buy.SetSelected(true, skin);
            Assert.IsTrue(b.Chosen, "SetSelected marks the warm button as chosen");
            AssertColor(skin.tabSelectedColor, b.fill.color, "the chosen tab has the skin's selected tab colour");
            AssertColor(skin.accentColor, b.label.color, "the chosen tab's label lights up");
            AssertColor(skin.accentColor, b.icon.color, "its picture lights up with its label");

            buy.SetSelected(false, skin);
            Assert.IsFalse(b.Chosen);
            AssertColor(skin.tabColor, b.fill.color, "back to the skin's tab colour");
        }

        [Test]
        public void ATintedButtonPicksTheMoreReadableLabel()
        {
            MerchantUISkin skin = Skin();
            MerchantWindow w = BuildShop(skin);
            RuneButton action = Named(w, "Action");
            AssertColor(skin.buyButtonColor, action.fill.color, "the Buy button has the skin's buy colour");
            AssertReadable(action, "on the buy colour");
            Color[] colors =
            {
                skin.sellButtonColor,
                new Color(0.25f, 0.55f, 0.3f, 1f), // the old look's green: a middle tone
                new Color(0.2f, 0.15f, 0.1f, 1f),
                new Color(0.95f, 0.95f, 0.9f, 1f),
            };
            foreach (Color c in colors)
            {
                action.Tint(c);
                AssertColor(c, action.fill.color, "the tint is the fill");
                AssertReadable(action, "on " + c);
            }
        }

        [Test]
        public void AnOldSkinTakesTheWarmLookAndKeepsWhatSomebodyChanged()
        {
            MerchantUISkin fresh = Skin();
            Assert.AreEqual(2, new SerializedObject(fresh).FindProperty("lookVersion").intValue, "a new skin is made with today's look");
            AssertColor(RuneUI.Accent, fresh.accentColor, "a new skin is warm");

            MerchantUISkin old = Skin();
            var so = new SerializedObject(old);
            so.FindProperty("lookVersion").intValue = 0;
            so.FindProperty("windowColor").colorValue = new Color(0.06f, 0.07f, 0.09f, 0.97f);
            so.FindProperty("accentColor").colorValue = new Color(0.35f, 0.6f, 1f, 1f);
            so.FindProperty("tabSelectedColor").colorValue = new Color(0.35f, 0.6f, 1f, 0.55f);
            so.FindProperty("buyButtonColor").colorValue = new Color(0.9f, 0.1f, 0.1f, 1f); // somebody's own
            so.FindProperty("windowSize").vector2Value = new Vector2(1180f, 720f);
            so.FindProperty("spacing").floatValue = 4f;
            so.FindProperty("detailsWidth").floatValue = 500f; // somebody's own
            so.ApplyModifiedPropertiesWithoutUndo();

            old.UpgradeLook();
            AssertColor(fresh.windowColor, old.windowColor, "the old default window colour becomes the warm one");
            AssertColor(fresh.accentColor, old.accentColor, "the old default accent becomes the warm one");
            AssertColor(fresh.tabSelectedColor, old.tabSelectedColor, "the old default selected tab becomes the warm one");
            AssertColor(new Color(0.9f, 0.1f, 0.1f, 1f), old.buyButtonColor, "a colour somebody chose stays");
            Assert.AreEqual(fresh.windowSize, old.windowSize, "the old default size becomes the new one");
            Assert.AreEqual(fresh.spacing, old.spacing, 0.0001f, "the old default spacing becomes the new one");
            Assert.AreEqual(500f, old.detailsWidth, 0.0001f, "a size somebody chose stays");

            // Once upgraded, a colour set to an old default on purpose stays: the upgrade runs once.
            old.accentColor = new Color(0.35f, 0.6f, 1f, 1f);
            old.UpgradeLook();
            AssertColor(new Color(0.35f, 0.6f, 1f, 1f), old.accentColor, "the upgrade ran twice");
        }

        [Test]
        public void TheSkinsFontScaleGrowsEachGeneratedTextOnce()
        {
            MerchantUISkin skin = Skin();
            skin.fontScale = 1.5f;
            MerchantWindow w = BuildShop(skin);
            TextMeshProUGUI title = w.Frame.Find("Sheet/Layout/Header/Titles").GetComponentInChildren<TextMeshProUGUI>(true);
            Assert.AreEqual(28f * 1.5f, title.fontSize, 0.01f, "the shop's name");
            TextMeshProUGUI amount = FindDeep(w.transform, "Amount").GetComponent<TextMeshProUGUI>();
            Assert.AreEqual(19f * 1.5f, amount.fontSize, 0.01f, "the purse");
            RuneButton sort = Named(w, "Sort");
            Assert.AreEqual(15f * 1.5f, sort.label.fontSizeMax, 0.01f, "a button's label (it shrinks from this size)");
            MerchantItemEntryUI entry = MerchantUIBuilder.CreateEntry(w.transform, skin, false);
            Assert.AreEqual(12f * 1.5f, entry.transform.Find("Price").GetComponent<TextMeshProUGUI>().fontSize, 0.01f, "an entry made later");
        }

        [Test]
        public void LaidOutEverythingFitsTheShopWindow()
        {
            MerchantUISkin skin = Skin();
            MerchantWindow w = BuildShop(skin);
            w.gameObject.SetActive(true);
            // The details card as when an item is selected.
            MerchantDetailsPanel details = w.GetComponentInChildren<MerchantDetailsPanel>(true);
            var detailsContent = (RectTransform)details.transform.Find("Content");
            detailsContent.gameObject.SetActive(true);
            details.transform.Find("Empty").gameObject.SetActive(false);
            Canvas.ForceUpdateCanvases();
            MerchantWindow.RebuildLayout(w.Frame);

            var content = (RectTransform)w.Frame.Find("Sheet/Layout/Content");
            Assert.IsNotNull(content, "no content");
            Assert.LessOrEqual(UnityEngine.UI.LayoutUtility.GetMinHeight(content), content.rect.height + 0.5f, "the window's parts need more height than it has");
            foreach (string row in new[] { "Header", "Footer" })
            {
                var r = (RectTransform)w.Frame.Find("Sheet/Layout/" + row);
                Assert.LessOrEqual(UnityEngine.UI.LayoutUtility.GetPreferredWidth(r), r.rect.width + 0.5f, "the " + row + " does not fit across");
            }
            var tools = (RectTransform)content.Find("Tools");
            Assert.LessOrEqual(UnityEngine.UI.LayoutUtility.GetPreferredWidth(tools), tools.rect.width + 0.5f, "the tools do not fit in one row");

            var detailsCard = (RectTransform)details.transform;
            Assert.AreEqual(skin.detailsWidth, detailsCard.rect.width, 0.5f, "the details card has the skin's width");
            Assert.LessOrEqual(UnityEngine.UI.LayoutUtility.GetMinHeight(detailsContent), detailsCard.rect.height + 0.5f,
                "the selected item's parts (up to the Buy button) need more height than the card has");
            var items = (RectTransform)FindDeep(w.transform, "Items");
            Assert.Greater(items.rect.width, 500f, "the goods get too little of the window");
        }

        [Test]
        public void TheConfirmationVeilsTheWholeWindow()
        {
            MerchantUISkin skin = Skin();
            MerchantWindow w = BuildShop(skin);
            MerchantConfirmDialog dialog = w.GetComponentInChildren<MerchantConfirmDialog>(true);
            Assert.IsNotNull(dialog, "no confirmation");
            Assert.IsFalse(dialog.gameObject.activeSelf, "hidden until a trade asks");
            var rt = (RectTransform)dialog.transform;
            Assert.AreSame(w.Frame.Find("Sheet"), rt.parent, "the veil lies on the window's sheet");
            Assert.AreEqual(rt.parent.childCount - 1, rt.GetSiblingIndex(), "the veil is over everything else in the window");
            Assert.AreEqual(Vector2.zero, rt.anchorMin, "the veil covers the window");
            Assert.AreEqual(Vector2.one, rt.anchorMax, "the veil covers the window");
            Assert.IsTrue(dialog.GetComponent<UnityEngine.UI.Image>().raycastTarget, "clicks reach the window under the veil");
            RuneButton confirm = Named(dialog, "Confirm");
            AssertColor(skin.buyButtonColor, confirm.fill.color, "Confirm has the buy colour");
            AssertReadable(confirm, "on Confirm");
            Assert.IsNotNull(Named(dialog, "Cancel"), "no Cancel");
        }

        [Test]
        public void TheGoodsCellsAndHeadingsHaveTheWarmLook()
        {
            MerchantUISkin skin = Skin();
            Transform parent = NewCanvas();
            MerchantItemEntryUI slot = MerchantUIBuilder.CreateEntry(parent, skin, false);
            var bg = slot.GetComponent<UnityEngine.UI.Image>();
            AssertColor(skin.slotColor, bg.color, "a slot is a sunken well");
            Assert.IsNotNull(bg.sprite, "a slot is not rounded");
            Assert.IsTrue(bg.raycastTarget, "a slot does not take the pointer");
            Assert.IsFalse(slot.transform.Find("Selected").gameObject.activeSelf, "selected before anything is chosen");
            Assert.IsFalse(slot.transform.Find("Hover").gameObject.activeSelf, "lit before the pointer comes");
            Assert.IsNotNull(slot.transform.Find("PriceBack"), "the price has no plate");
            Assert.IsFalse(slot.transform.Find("Badge").gameObject.activeSelf, "a badge before there is anything to say");

            MerchantItemEntryUI block = MerchantUIBuilder.CreateEntry(parent, skin, true);
            AssertColor(skin.gridItemColor, block.GetComponent<UnityEngine.UI.Image>().color, "a block of the grid has the skin's grid colour");

            UnityEngine.UI.Image cell = MerchantUIBuilder.CreateCell(parent, skin);
            AssertColor(skin.slotColor, cell.color, "a cell is a sunken well");
            Assert.IsFalse(cell.raycastTarget, "a cell takes the pointer from the items over it");

            TextMeshProUGUI heading = MerchantUIBuilder.CreateSectionLabel(parent, skin);
            AssertColor(skin.accentColor, heading.color, "a heading is in the accent colour");
            Assert.AreNotEqual(0, (int)(heading.fontStyle & FontStyles.SmallCaps), "a heading is not in small capitals");
            Assert.IsNotNull(heading.transform.Find("Line"), "a heading has no hairline");
        }

        // ------------------------------------------------------------------ the conversation
        [Test]
        public void TheConversationWindowIsAWarmCardAtTheBottomOfTheScreen()
        {
            NPCDialogueWindow d = NPCDialogueWindow.Create(NewCanvas());
            var rt = (RectTransform)d.transform;
            Assert.IsFalse(d.gameObject.activeSelf, "hidden until an NPC talks");
            Assert.AreEqual(new Vector2(0.5f, 0f), rt.anchorMin, "at the bottom of the screen");
            Assert.AreEqual(new Vector2(0.5f, 0f), rt.anchorMax, "at the bottom of the screen");
            Transform sheet = d.transform.Find("Sheet");
            Assert.IsNotNull(sheet, "no sheet");
            var motion = d.GetComponent<RuneWindowMotion>();
            Assert.IsNotNull(motion, "no opening motion");
            Assert.IsTrue(motion.playOnEnable, "the window settles in each time it opens");
            Assert.AreSame(sheet, motion.sheet, "the motion moves the sheet");
            var body = sheet.Find("Body").GetComponent<UnityEngine.UI.Image>();
            Assert.IsTrue(body.raycastTarget, "clicks fall through the window");
            Assert.IsTrue(body.GetComponent<UnityEngine.UI.LayoutElement>().ignoreLayout, "the body is laid out with the text");
            foreach (UnityEngine.UI.Button b in d.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                Assert.IsInstanceOf<RuneButton>(b, b.name + " is a plain button of the old look");
            Assert.AreEqual(RuneButtonKind.Primary, Named(d, "Continue").kind, "Continue is the main button");
        }

        [Test]
        public void TheConversationShowsLinesThenItsOptionsAsRows()
        {
            NPCDialogueWindow d = NPCDialogueWindow.Create(NewCanvas());
            var npcObject = new GameObject("NPC (test)");
            made.Add(npcObject);
            NPC npc = npcObject.AddComponent<NPC>();
            var so = new SerializedObject(npc);
            so.FindProperty("displayName").stringValue = "Mira";
            so.FindProperty("title").stringValue = "Merchant";
            so.ApplyModifiedPropertiesWithoutUndo();
            var session = new NPCInteractionSession(npc, null, null);

            // Lines first: they make no option rows, so nothing is destroyed (Destroy is for play mode).
            bool finished = false;
            d.ShowLines(session, new[] { "Welcome, traveller.", "Mind the step." }, () => finished = true);
            Assert.IsTrue(d.gameObject.activeSelf, "the window is not shown");
            Assert.AreEqual("Mira", FindDeep(d.transform, "Name").GetComponent<TextMeshProUGUI>().text);
            Assert.AreEqual("Welcome, traveller.", FindDeep(d.transform, "Speech").GetComponent<TextMeshProUGUI>().text);
            Transform footer = FindDeep(d.transform, "Footer");
            Assert.IsTrue(footer.gameObject.activeSelf, "no Continue while lines are read");
            RuneButton next = Named(d, "Continue");
            Assert.AreEqual("Continue", next.label.text);
            Assert.AreSame(RuneUIArt.Icon(RuneIcon.ChevronRight), next.icon.sprite, "Continue has an arrow");

            d.Continue();
            Assert.AreEqual("Mind the step.", FindDeep(d.transform, "Speech").GetComponent<TextMeshProUGUI>().text);
            Assert.AreEqual("Done", next.label.text, "the last line's button says Done");
            Assert.AreSame(RuneUIArt.Icon(RuneIcon.Check), next.icon.sprite, "Done has a check");
            d.Continue();
            Assert.IsTrue(finished, "after the last line the lines are not done");

            d.ShowMenu(session, "What can I do for you?", null, null);
            Assert.IsFalse(footer.gameObject.activeSelf, "a Continue row under the options");
            Transform options = FindDeep(d.transform, "Options");
            Assert.AreEqual(1, options.childCount, "Goodbye should be the only option");
            var goodbye = options.GetChild(0).GetComponent<RuneButton>();
            Assert.IsNotNull(goodbye, "the option is not a warm row");
            Assert.AreEqual(RuneButtonKind.Row, goodbye.kind);
            Assert.AreEqual("Goodbye", goodbye.label.text);
            Assert.IsTrue(goodbye.interactable);
            Assert.IsNotNull(goodbye.transform.Find("Face/Arrow"), "the option has no arrow");
        }
    }
}
#endif
