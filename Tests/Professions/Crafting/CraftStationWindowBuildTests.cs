#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using RuneMagic;
using UnityEngine;

namespace CraftingSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of the craft station's window in the workshop look (<see cref="CraftStationUI"/>, <see cref="CraftStyle"/>):
    /// the whole window builds without a station and without errors - the three cards, the framed work surface, the title
    /// bar's practice plaque and Journal, the journal's book - and starts hidden; every button in it is a workshop button;
    /// laid out, the cards fit the window and the drawing gets exactly its own size (720 x 400, so at 1920 x 1080 it is shown
    /// pixel for pixel); and the colours the rest of the game names in its rich text are drawn in the workshop's ink while the
    /// text itself stays as it was written. They run in the Unity Test Runner (category "RequiresEngine"); what the window
    /// shows at a real station is checked in play mode (see the docs).
    /// </summary>
    [Category("RequiresEngine")]
    public class CraftStationWindowBuildTests
    {
        private readonly List<Object> made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            // Edit Mode runs no OnDestroy: the windows are removed here, and so is the work surface's texture (it is kept
            // out of scenes, so nothing removes it with its window).
            foreach (Object o in made)
                if (o != null) Object.DestroyImmediate(o);
            made.Clear();
        }

        private Canvas Build()
        {
            var go = new GameObject("Craft Station UI (test)");
            made.Add(go);
            Canvas canvas = go.AddComponent<CraftStationUI>().BuildForTests();
            Assert.IsNotNull(canvas, "no canvas");
            UnityEngine.UI.RawImage surface = Surface(canvas);
            if (surface.texture != null) made.Add(surface.texture);
            return canvas;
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

        private static UnityEngine.UI.RawImage Surface(Canvas canvas)
        {
            Transform t = FindDeep(canvas.transform, "Work Surface");
            Assert.IsNotNull(t, "no work surface");
            UnityEngine.UI.RawImage raw = t.GetComponent<UnityEngine.UI.RawImage>();
            Assert.IsNotNull(raw, "the work surface shows no picture");
            return raw;
        }

        [Test]
        public void TheWindowBuildsHiddenWithItsThreeCardsAndTheSurface()
        {
            Canvas canvas = Build();
            Assert.IsFalse(canvas.gameObject.activeSelf, "hidden until a station is opened");
            foreach (string card in new[] { "Materials", "Work", "Look" })
                Assert.IsNotNull(FindDeep(canvas.transform, card), "no " + card + " card");
            UnityEngine.UI.RawImage surface = Surface(canvas);
            Assert.IsNotNull(surface.texture, "the surface has nothing to draw on");
            Assert.AreEqual(CraftStationUI.SurfaceWidth, surface.texture.width);
            Assert.AreEqual(CraftStationUI.SurfaceHeight, surface.texture.height);
            Assert.IsTrue(surface.raycastTarget, "the work is done on the surface: it takes the pointer");
            Assert.Greater(canvas.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Length, 0, "no text");
        }

        [Test]
        public void EveryButtonIsAWorkshopButton()
        {
            Canvas canvas = Build();
            UnityEngine.UI.Button[] buttons = canvas.GetComponentsInChildren<UnityEngine.UI.Button>(true);
            Assert.Greater(buttons.Length, 0, "no buttons");
            foreach (UnityEngine.UI.Button b in buttons)
                Assert.IsInstanceOf<RuneButton>(b, b.name + " is a plain button of the old look");
        }

        [Test]
        public void TheTitleBarHasThePracticePlaqueHiddenAndOneJournalButton()
        {
            Canvas canvas = Build();
            Transform plaque = FindDeep(canvas.transform, "Practice");
            Assert.IsNotNull(plaque, "no practice plaque");
            Assert.IsFalse(plaque.gameObject.activeSelf, "the plaque waits for a work area to be open");
            int journal = 0;
            foreach (RuneButton b in plaque.parent.GetComponentsInChildren<RuneButton>(true))
                if (b.label != null && b.label.text == "Journal") journal++;
            Assert.AreEqual(1, journal, "one Journal button, in the title bar next to the plaque");
        }

        [Test]
        public void TheJournalIsAClosedBookWithItsSectionsOnTheLeftPage()
        {
            Canvas canvas = Build();
            Transform book = FindDeep(canvas.transform, "Book");
            Assert.IsNotNull(book, "no book");
            Assert.IsFalse(book.parent.gameObject.activeSelf, "the journal opens only from its button");
            Transform left = FindDeep(book, "Left Page");
            Transform right = FindDeep(book, "Right Page");
            Assert.IsNotNull(left, "no left page");
            Assert.IsNotNull(right, "no right page");
            int sections = 0;
            foreach (RuneButton b in left.GetComponentsInChildren<RuneButton>(true))
            {
                if (!b.name.StartsWith("Section ")) continue;
                sections++;
                Assert.IsNotNull(b.icon, b.name + " has no icon");
                Assert.IsNotNull(b.label, b.name + " has no label");
                Assert.IsNotEmpty(b.label.text, b.name + " has no words");
            }
            Assert.Greater(sections, 0, "no sections on the left page");
            Assert.Greater(right.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Length, 0, "nowhere to write a section");
        }

        [Test]
        public void LaidOutTheCardsFitTheWindowAndTheDrawingGetsExactlyItsSize()
        {
            Canvas canvas = Build();
            canvas.gameObject.SetActive(true);
            UnityEngine.UI.RawImage surface = Surface(canvas);

            // The window's layout: the outermost of the layout groups the surface's card sits in.
            Transform root = null;
            for (Transform t = surface.transform.parent.parent; t != null && t.GetComponent<UnityEngine.UI.LayoutGroup>() != null; t = t.parent)
                root = t;
            Assert.IsNotNull(root, "the work card is in no layout");
            Canvas.ForceUpdateCanvases();
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)root);

            Rect r = surface.rectTransform.rect;
            Assert.AreEqual(CraftStationUI.SurfaceWidth, r.width, 0.01f, "the drawing is stretched or squeezed sideways");
            Assert.AreEqual(CraftStationUI.SurfaceHeight, r.height, 0.01f, "the drawing is stretched or squeezed up and down");

            var content = (RectTransform)FindDeep(canvas.transform, "Look").parent;
            float height = content.rect.height;
            foreach (string name in new[] { "Materials", "Work", "Look" })
            {
                var card = (RectTransform)FindDeep(canvas.transform, name);
                Assert.AreSame(content, card.parent, name + " is not one of the window's cards");
                Assert.LessOrEqual(UnityEngine.UI.LayoutUtility.GetMinHeight(card), height + 0.5f, name + " needs more height than the window has");
                Assert.LessOrEqual(card.offsetMax.x, content.rect.width + 0.5f, name + " runs out of the window's side");
            }
        }

        // ------------------------------------------------------------------ rich text
        [Test]
        public void WarmRichSwapsTheOldLooksColoursForTheInkKeepingTheLength()
        {
            RuneInk ink = CraftStyle.Ink;
            const string said = "<color=#9aa0a6>(in the forge)</color> <COLOR=#FFCC61>hot</COLOR>";
            string drawn = CraftStyle.WarmRich(said, ink);
            Assert.AreEqual("<color=" + ink.mutedHex + ">(in the forge)</color> <COLOR=" + ink.accentHex + ">hot</COLOR>", drawn);
            Assert.AreEqual(said.Length, drawn.Length, "the text lays out as before");
        }

        [Test]
        public void WarmRichLeavesEveryOtherColourAndHalfATagAsTheyAre()
        {
            RuneInk ink = CraftStyle.Ink;
            foreach (string said in new[]
                     {
                         "<color=#7fa6ff>blue steel</color>", // a colour of the thing itself
                         "<color=#9aa0a6cc>with its own alpha</color>",
                         "<color=#9aa0",
                         "<color=#",
                         "no tags at all",
                         "",
                     })
                Assert.AreSame(said, CraftStyle.WarmRich(said, ink), "changed: " + said);
            Assert.IsNull(CraftStyle.WarmRich(null, ink));
        }

        [Test]
        public void WarmTagsDrawsTheOldGreyInTheInkWithoutChangingTheText()
        {
            const string grey = "<color=#9aa0a6>left</color>";
            Color32 warmed = FirstColour(grey, true, out string kept);
            Assert.AreEqual(grey, kept, "what code reads back from the text is not changed");
            Color32 ink = FirstColour("<color=" + CraftStyle.Ink.mutedHex + ">left</color>", false, out _);
            Color32 cool = FirstColour(grey, false, out _);
            Assert.AreEqual(Rgba(ink), Rgba(warmed), "the old grey is drawn in the workshop's muted ink");
            Assert.AreNotEqual(Rgba(cool), Rgba(warmed), "the old grey is still drawn as it was");
        }

        // The colour TextMeshPro draws the first letter of a text in (its own text on a canvas of its own).
        private Color32 FirstColour(string text, bool warm, out string kept)
        {
            var go = new GameObject("Ink (test)", typeof(RectTransform), typeof(Canvas));
            made.Add(go);
            var holder = new GameObject("Text", typeof(RectTransform));
            holder.transform.SetParent(go.transform, false);
            TMPro.TextMeshProUGUI t = holder.AddComponent<TMPro.TextMeshProUGUI>();
            if (t.font == null)
                Assert.Inconclusive("TextMeshPro has no default font here (its Essential Resources are not imported).");
            t.rectTransform.sizeDelta = new Vector2(400f, 60f);
            t.text = text;
            if (warm) CraftStyle.WarmTags(t);
            t.ForceMeshUpdate();
            Assert.Greater(t.textInfo.characterCount, 0, "nothing was drawn");
            kept = t.text;
            return t.textInfo.characterInfo[0].color;
        }

        private static string Rgba(Color32 c) => c.r + "," + c.g + "," + c.b + "," + c.a;
    }
}
#endif
