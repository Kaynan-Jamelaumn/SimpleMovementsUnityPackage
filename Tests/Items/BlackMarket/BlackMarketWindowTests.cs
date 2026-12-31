#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using UnityEngine;

/// <summary>Edit Mode test of the dealer's window: it is built whole, in the look of the markets (<see cref="LedgerTests"/>).</summary>
[Category("RequiresEngine")]
public class BlackMarketWindowTests
{
    [Test]
    public void ItIsBuiltWhole()
    {
        var canvas = new GameObject("Canvas (test)", typeof(RectTransform));
        try
        {
            canvas.AddComponent<Canvas>();
            LedgerTests.IsWhole(BlackMarketWindow.Create(canvas.transform));
        }
        finally
        {
            Object.DestroyImmediate(canvas);
        }
    }
}
#endif
