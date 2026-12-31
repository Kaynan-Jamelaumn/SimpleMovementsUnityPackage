#if UNITY_INCLUDE_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// Edit Mode tests of the ledger look (<see cref="LedgerUI"/>, <see cref="LedgerArt"/>) the player market and the Black Market wear: every ink is read easily
/// on what it is written on, in every state of a button; the signs and coins have shapes; and a window is built whole.
/// </summary>
public class LedgerTests
{
    /// <summary>What WCAG asks of small text, and of large; and what the figures of a price have to have.</summary>
    private const double Small = 4.5, Large = 3.0, Figures = 7.0;
    /// <summary>The leather of the board and the plate of the purse, at their brightest.</summary>
    private const uint Leather = 0x4D3522, Plate = 0x4C3423;

    private readonly List<GameObject> made = new List<GameObject>();

    [TearDown]
    public void TakeAway()
    {
        foreach (GameObject g in made)
            if (g != null)
                Object.DestroyImmediate(g);
        made.Clear();
    }

    private Transform NewCanvas()
    {
        var g = new GameObject("Canvas (test)", typeof(RectTransform));
        made.Add(g);
        g.AddComponent<Canvas>();
        return g.transform;
    }

    private static void Read(Color ink, Color paper, double least, string what) =>
        Assert.GreaterOrEqual(RuneArtPixels.Contrast(RuneUI.U(ink), RuneUI.U(paper)), least, $"{what}: {RuneUI.Hex(ink)} on {RuneUI.Hex(paper)}");

    [Test]
    public void EveryInkIsReadOnItsPaper()
    {
        foreach (Color paper in new[] { LedgerUI.Paper, LedgerUI.Slip, LedgerUI.Lit })
        {
            Read(LedgerUI.Ink, paper, Figures, "names and prices");
            Read(LedgerUI.Soft, paper, Small, "what goes with them");
            Read(LedgerUI.Red, paper, Small, "what is wrong");
            Read(LedgerUI.Green, paper, Small, "what is good");
        }
        Read(LedgerUI.Cream, RuneUI.C(Leather), Figures, "what the clerk says");
        Read(LedgerUI.Gold, RuneUI.C(Plate), Figures, "the purse");
        Read(LedgerUI.Cream, LedgerUI.Band, Figures, "what is chosen");
    }

    [Test]
    [Category("RequiresEngine")]
    public void ButtonsAreReadInEveryState()
    {
        Transform canvas = NewCanvas();
        foreach (LedgerUI.Look look in Enum.GetValues(typeof(LedgerUI.Look)))
        {
            RuneButton b = LedgerUI.Button(canvas, "Put Up For Sale", null, look, 200f, 50f, 18f);
            Texture2D picture = b.fill.sprite.texture;
            for (int state = 0; state < 8; state++)
            {
                bool disabled = (state & 1) != 0, hover = (state & 2) != 0, chosen = (state & 4) != 0;
                b.Paint.Get(disabled, hover, false, chosen, out Color fill, out _, out Color label);
                // (The label stands on the middle third of the button.)
                foreach (float high in new[] { 0.36f, 0.5f, 0.64f })
                {
                    Color own = picture.GetPixel(picture.width / 2, Mathf.RoundToInt(picture.height * high)) * fill;
                    Color seen = Color.Lerp(LedgerUI.Paper, new Color(own.r, own.g, own.b), own.a), ink = Color.Lerp(seen, new Color(label.r, label.g, label.b), label.a);
                    Read(ink, seen, disabled ? Large : Small, $"{look}{(disabled ? ", cannot be used" : "")}{(hover ? ", under the pointer" : "")}{(chosen ? ", chosen" : "")}");
                }
            }
        }
    }

    [Test]
    public void ColoursOfADarkWindowAreMadeReadableOnPaper()
    {
        const string text = "Food\n<color=#8fd68f>+30 hunger sated</color> <color=#FFD27AFF>rare</color> <b>and</b> plain";
        string paper = LedgerUI.OnPaper(text);
        StringAssert.Contains("+30 hunger sated</color>", paper);
        StringAssert.Contains("<b>and</b> plain", paper);
        StringAssert.DoesNotContain("8fd68f", paper);
        foreach (string piece in paper.Split(new[] { "<color=#" }, StringSplitOptions.None).Skip(1))
            Assert.GreaterOrEqual(RuneArtPixels.Contrast(Convert.ToUInt32(piece.Substring(0, 6), 16), RuneUI.U(LedgerUI.Slip)), Small, piece);
        Assert.AreEqual("", LedgerUI.OnPaper(null));
        Assert.AreEqual("a < b", LedgerUI.OnPaper("a < b"));
    }

    [Test]
    [Category("RequiresEngine")]
    public void EverySignHasAShapeOfItsOwn()
    {
        var seen = new HashSet<string>();
        foreach (LedgerArt.Sign sign in Enum.GetValues(typeof(LedgerArt.Sign)))
        {
            Texture2D t = LedgerArt.Of(sign).texture;
            Color[] px = t.GetPixels();
            float ink = px.Average(c => c.a);
            Assert.That(ink, Is.InRange(0.08f, 0.75f), sign.ToString());
            for (int i = 0; i < t.width; i++)
                Assert.Less(Mathf.Max(Mathf.Max(t.GetPixel(i, 0).a, t.GetPixel(i, t.height - 1).a), Mathf.Max(t.GetPixel(0, i).a, t.GetPixel(t.width - 1, i).a)), 0.5f, $"{sign} is cut off at an edge");
            Assert.IsTrue(seen.Add(string.Concat(px.Where((c, i) => i % 7 == 0).Select(c => c.a > 0.5f ? '#' : '.'))), $"{sign} looks like another one");
        }
        Assert.AreEqual(LedgerArt.Sign.All, LedgerArt.For(""));
        Assert.AreEqual(LedgerArt.Sign.Weapon, LedgerArt.For("Weapons"));
        Assert.AreEqual(LedgerArt.Sign.Armor, LedgerArt.For("Armour"));
        Assert.AreEqual(LedgerArt.Sign.Flask, LedgerArt.For("Consumables"));
        Assert.AreEqual(LedgerArt.Sign.Pouch, LedgerArt.For("Quite another kind"));
    }

    [Test]
    [Category("RequiresEngine")]
    public void AMoneyHasACoinOfItsColour()
    {
        Color Middle(Color of) => LedgerArt.Coin(of).texture.GetPixel(20, 14);
        Color gold = Middle(new Color(1f, 0.84f, 0.35f)), silver = Middle(new Color(0.8f, 0.83f, 0.88f));
        Assert.Greater(gold.r - gold.b, 0.2f, "gold is yellow");
        Assert.Less(Mathf.Abs(silver.r - silver.b), 0.25f, "silver is grey");
        Assert.AreSame(LedgerArt.Coin(Color.red), LedgerArt.Coin(Color.red), "painted once");
        Assert.AreEqual("12,500", LedgerUI.Figures(12500, null));
        Assert.AreEqual("0", LedgerUI.Figures(-4, null));
    }

    [Test]
    [Category("RequiresEngine")]
    public void TheTypefacesAreThere()
    {
        foreach (LedgerUI.Face face in Enum.GetValues(typeof(LedgerUI.Face)))
            Assert.IsNotNull(LedgerUI.Font(face), $"{face}: UI/Ledger/Resources/Ledger");
    }

    /// <summary>A window in this look has all its parts, its pictures, and nothing in it is hard to read (the tests of the markets ask this of theirs).</summary>
    internal static void IsWhole(Component window)
    {
        string name = window.name;
        Assert.IsNotNull(window.GetComponent<CanvasGroup>(), name);
        Assert.IsNotNull(window.GetComponentInChildren<UIWindowFit>(true), $"{name} does not shrink to fit a small screen");
        Assert.IsNotNull(window.GetComponentInChildren<RuneMessage>(true), name);
        foreach (string part in new[] { "Header", "Purse", "Page", "Footer" })
            Assert.IsTrue(window.GetComponentsInChildren<RectTransform>(true).Any(t => t.name == part), $"{name} has no {part}");
        foreach (Image i in window.GetComponentsInChildren<Image>(true))
            Assert.IsTrue(i.type != Image.Type.Sliced || i.sprite != null, $"{name}: {i.name} has lost its picture");
        foreach (TMP_InputField f in window.GetComponentsInChildren<TMP_InputField>(true))
        {
            Read(f.textComponent.color, f.colors.normalColor, Figures, $"{name}: what is written into a field");
            Read(f.textComponent.color, f.colors.selectedColor, Figures, $"{name}: what is written into a field");
        }
        foreach (TextMeshProUGUI t in window.GetComponentsInChildren<TextMeshProUGUI>(true))
            Assert.GreaterOrEqual(t.enableAutoSizing ? t.fontSizeMax : t.fontSize, 14f, $"{name}: '{t.text}' is written too small");
    }

    [Test]
    [Category("RequiresEngine")]
    public void AWindowIsBuiltWhole()
    {
        LedgerUI.Window w = LedgerUI.NewWindow(NewCanvas(), "Counter", new Vector2(1200f, 800f), "Counter", "Here things change hands.");
        IsWhole(w.Layer);
        RuneButton tab = LedgerUI.Button(w.Tabs, "Buy", null, LedgerUI.Look.Tab, 160f, 44f, 18f, LedgerArt.Of(LedgerArt.Sign.Basket));
        Assert.AreEqual("Buy", tab.Text);
        w.Purse.Show(12500, null);
        Assert.AreEqual("12,500", w.Purse.Text);
        w.Purse.Show(-1, null);
        Assert.AreEqual("", w.Purse.Text);
        LedgerUI.Sum price = LedgerUI.NewSum(w.Page, 20f, LedgerUI.Ink, 0f, 30f);
        price.Show(35, null, "from");
        Assert.AreEqual("from 35", price.Text);
    }
}
#endif
