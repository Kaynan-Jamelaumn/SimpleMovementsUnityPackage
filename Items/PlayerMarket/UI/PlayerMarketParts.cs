using System;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>"Amount  - 12 +  All": a number between 1 and the most there is. With Shift the buttons go in tens.</summary>
internal sealed class PlayerMarketAmount
{
    internal readonly RectTransform Row;
    private readonly TMP_InputField input;
    private readonly Action changed;
    private readonly RuneButton all;
    private int most = 1;

    internal int Value { get; private set; } = 1;

    internal PlayerMarketAmount(Transform parent, Action changed)
    {
        this.changed = changed;
        Row = LedgerUI.Row("Amount", parent, 42f, 6f);
        LedgerUI.Label(Row, "Amount", 17f, LedgerUI.Soft);
        LedgerUI.Button(Row, "−", () => Take(Value - Step), LedgerUI.Look.Paper, 42f, 42f, 22f);
        input = LedgerUI.Field(Row, "", 6, 92f, 42f, 20f, null, true);
        input.onValidateInput = HousingUI.NumberChar;   // (a field for whole numbers would read "12.50" as 1250: this one takes what is typed)
        input.onValueChanged.AddListener(t =>
        {
            if (HousingUI.ParseAmount(t, out long n))
                Take((int)Math.Min(int.MaxValue, n));   // (the sum beside it is always that of the number one sees)
        });
        input.onEndEdit.AddListener(t => Take(HousingUI.ParseAmount(t, out long n) ? (int)Math.Min(int.MaxValue, n) : Value));
        LedgerUI.Button(Row, "+", () => Take(Value + Step), LedgerUI.Look.Paper, 42f, 42f, 22f);
        all = LedgerUI.Button(Row, "All", () => Take(most), LedgerUI.Look.Paper, 62f, 42f, 17f);
    }

    private static int Step => Keyboard.current != null && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed) ? 10 : 1;

    /// <summary>There are so many: the number stays when it still fits. <paramref name="bounded"/>: "All" means something.</summary>
    internal void Within(int count, bool bounded = true)
    {
        most = Mathf.Max(1, count);
        all.gameObject.SetActive(bounded);
        Value = Mathf.Clamp(Value, 1, most);
        Write();
    }

    internal void Set(int n)
    {
        Value = Mathf.Clamp(n, 1, most);
        Write();
    }

    private void Take(int n)
    {
        Set(n);
        changed();
    }

    private void Write()
    {
        if (!input.isFocused)
            input.SetTextWithoutNotify(Value.ToString());
    }
}

/// <summary>"Price each  [ 1,250 ]": a whole amount of money the player writes.</summary>
internal sealed class PlayerMarketPriceField
{
    internal readonly RectTransform Row;
    private readonly TMP_InputField input;

    /// <summary>What was written (0 = nothing that can be read: <see cref="Problem"/> says why).</summary>
    internal int Value => HousingUI.ParseAmount(input.text, out long n) ? (int)Math.Min(int.MaxValue, n) : 0;

    internal string Problem => HousingUI.ParseAmount(input.text, out _, out string why) ? "" : why;

    internal PlayerMarketPriceField(Transform parent, string text, Action changed)
    {
        Row = LedgerUI.Row("Price", parent, 42f, 6f);
        LedgerUI.Label(Row, text, 17f, LedgerUI.Soft);
        input = LedgerUI.Field(Row, "", 14, 188f, 42f, 20f, null, true);
        input.onValidateInput = HousingUI.NumberChar;
        input.onValueChanged.AddListener(_ => changed());
    }

    internal void Set(int price) => input.SetTextWithoutNotify(price > 0 ? price.ToString() : "");
}
