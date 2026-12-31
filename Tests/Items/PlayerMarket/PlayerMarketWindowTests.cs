#if UNITY_INCLUDE_TESTS
using System.Linq;
using NUnit.Framework;
using RuneMagic;
using UnityEngine;

/// <summary>Edit Mode tests of the player market's window: it is built whole, in the look of the markets (<see cref="LedgerTests"/>).</summary>
[Category("RequiresEngine")]
public class PlayerMarketWindowTests
{
    private GameObject canvas;

    [SetUp]
    public void Begin()
    {
        canvas = new GameObject("Canvas (test)", typeof(RectTransform));
        canvas.AddComponent<Canvas>();
    }

    [TearDown]
    public void End() => Object.DestroyImmediate(canvas);

    [Test]
    public void ItIsBuiltWhole()
    {
        PlayerMarketWindow w = PlayerMarketWindow.Create(canvas.transform);
        LedgerTests.IsWhole(w);
        RuneButton[] buttons = w.GetComponentsInChildren<RuneButton>(true);
        CollectionAssert.AreEqual(new[] { "Buy", "Sell", "My Offers", "Waiting For You" }, buttons.Where(b => b.transform.parent.name == "Tabs").Select(b => b.Text));
        foreach (string label in new[] { "All Kinds", "For Sale", "Wanted", "Everything", "By Name", "All", "Take Back" })
            Assert.IsTrue(buttons.Any(b => b.Text == label), label);
    }

    [Test]
    public void EveryPartIsMadeOnce()
    {
        PlayerMarketWindow w = PlayerMarketWindow.Create(canvas.transform);
        foreach (string part in new[] { "Details", "About", "Offers", "Amount", "Price", "Total", "Facts" })
            Assert.AreEqual(1, w.GetComponentsInChildren<RectTransform>(true).Count(t => t.name == part), part);
    }
}
#endif
