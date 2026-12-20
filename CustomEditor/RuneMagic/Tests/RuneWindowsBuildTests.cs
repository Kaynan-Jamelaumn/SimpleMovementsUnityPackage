#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace RuneMagic.Tests
{
    /// <summary>
    /// Edit Mode smoke tests of the Runebound look: every window and the Spelling overlay builds its whole canvas (frame, pages,
    /// buttons, meters, keys) without a soul and without errors, and starts hidden. They run in the Unity Test Runner (category
    /// "RequiresEngine"). What the windows show for a real Mage is checked in play mode (see the docs); the art itself is tested
    /// without the engine in <see cref="RuneArtTests"/>.
    /// </summary>
    [Category("RequiresEngine")]
    public class RuneWindowsBuildTests
    {
        private readonly List<Object> made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            // Edit Mode does not run OnDestroy: the canvases are removed here.
            foreach (Object o in made)
                if (o != null) Object.DestroyImmediate(o);
            made.Clear();
        }

        private T Make<T>() where T : Component
        {
            var go = new GameObject(typeof(T).Name + " (test)");
            made.Add(go);
            return go.AddComponent<T>();
        }

        private Canvas Check(Canvas canvas, string name)
        {
            Assert.IsNotNull(canvas, name + ": no canvas");
            made.Add(canvas.gameObject);
            Assert.Greater(canvas.transform.childCount, 0, name + ": the canvas is empty");
            Assert.Greater(canvas.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Length, 0, name + ": no text");
            return canvas;
        }

        // A window starts closed: its layer is see-through and lets the pointer through.
        private void CheckClosedWindow(Canvas canvas, string name)
        {
            Check(canvas, name);
            CanvasGroup layer = canvas.GetComponentInChildren<CanvasGroup>(true);
            Assert.IsNotNull(layer, name + ": no window layer");
            Assert.AreEqual(0f, layer.alpha, name + ": shown before it was opened");
            Assert.IsFalse(layer.blocksRaycasts, name + ": catches the pointer while closed");
            Assert.Greater(canvas.GetComponentsInChildren<RuneButton>(true).Length, 0, name + ": no buttons");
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

        [Test]
        public void TheRuneSoulWindowBuildsClosed() => CheckClosedWindow(Make<RuneSoulWindow>().BuildForTests(), "Rune Soul");

        [Test]
        public void TheSynthesisWindowBuildsClosed() => CheckClosedWindow(Make<SynthesisWindow>().BuildForTests(), "Rune Synthesis");

        [Test]
        public void TheGrimoireWindowBuildsClosed() => CheckClosedWindow(Make<GrimoireWindow>().BuildForTests(), "Grimoire");

        [Test]
        public void TheSpellbookWindowBuildsClosed() => CheckClosedWindow(Make<SpellbookWindow>().BuildForTests(), "Spellbook");

        [Test]
        public void TheDiscoveryWindowBuildsClosed() => CheckClosedWindow(Make<DiscoveryWindow>().BuildForTests(), "Discovery");

        [Test]
        public void TheSpellingOverlayBuildsItsKeysHiddenAndNeverCatchesThePointer()
        {
            Canvas canvas = Check(Make<SpellingOverlay>().BuildForTests(), "Spelling");
            Assert.IsFalse(canvas.gameObject.activeSelf, "hidden until a sequence starts");
            Assert.IsFalse(SpellingOverlay.IsActive);

            Transform letters = FindDeep(canvas.transform, "Letters");
            Assert.IsNotNull(letters, "no row of keys");
            int keys = 0;
            foreach (Transform t in letters)
                if (t.name.StartsWith("Letter ")) keys++;
            Assert.AreEqual(4, keys, "one key per letter");

            foreach (UnityEngine.UI.Graphic g in canvas.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
                Assert.IsFalse(g.raycastTarget, g.name + " would catch the pointer during play");
        }
    }
}
#endif
