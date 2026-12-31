#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The player market's switch and settings, drawn the same wherever one looks for them: in its window and in the inspector of the settings.
/// </summary>
internal static class PlayerMarketPage
{
    private static readonly (string name, float fee, bool onOrders, float tax, bool names, string tip)[] ways =
    {
        ("Normal", 0.01f, false, 0.05f, false, "Fee 1 %, orders free, tax 5 %, and nobody sees who sells. For servers of any size."),
        ("Like Albion", 0.025f, true, 0.08f, false, "Fee 2.5 %, for orders too, tax 8 %, and nobody sees who sells: what Albion Online takes without Premium."),
        ("Among Friends", 0f, false, 0f, true, "The city takes nothing, and everybody sees who sells."),
    };

    private static SerializedObject settings;
    private static Action later;
    private static bool listOpen;

    // ------------------------------------------------------------------ the whole page

    /// <summary>The switch, what is missing, and the settings.</summary>
    public static void Draw()
    {
        PlayerMarketSettings s = PlayerMarketSettings.Instance;
        bool on = s != null && s.enabled;
        Switch(s, on);
        if (on)
        {
            Checks();
            if (settings == null || settings.targetObject != s)
                settings = new SerializedObject(s);
            settings.Update();
            Settings(s);
            if (settings.ApplyModifiedProperties())
                Changed();
        }
        if (later == null || Event.current.type == EventType.Layout)
            return;
        Action now = later;
        later = null;
        now();
        Changed();
        GUIUtility.ExitGUI();
    }

    private static void Changed()
    {
        PlayerMarketChecks.Again();
        if (Application.isPlaying)
            PlayerMarket.Apply();
    }

    private static void Switch(PlayerMarketSettings s, bool on)
    {
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 24f));
            if (GUI.Button(SMEditorGUI.Middle(row.Right(96f), 22f), on ? "Turn Off" : "Turn On"))
                later = () => TurnOn(!on);
            SMEditorGUI.Paint(SMEditorGUI.Middle(row.Left(10f, 6f), 10f), on ? SMEditorGUI.Good : new Color(0.5f, 0.5f, 0.5f, 0.6f));
            GUI.Label(row.rest, on ? "The player market is ON" : "The player market is OFF", SMEditorGUI.Title);
            SMEditorGUI.Explain(on
                ? "At a market clerk players put up what they want to sell, buy from each other, and order what they look for. It goes on while they are away: money and goods wait for them."
                : "Players can only trade face to face. Turned on, they sell to each other at a market clerk, at prices they choose, also while the other one is away - as at Albion Online's marketplace." +
                  (s != null ? " What lies in it from before is kept until then." : ""));
        }
    }

    /// <summary>The switch. Turning it on makes the settings when the project has none.</summary>
    public static PlayerMarketSettings TurnOn(bool on)
    {
        PlayerMarketSettings s = PlayerMarketSettings.Instance;
        if (s == null)
        {
            if (!on)
                return null;
            s = SMAssetsEditor.FindOrCreate<PlayerMarketSettings>(SMAssets.Settings, PlayerMarketSettings.ResourcesName, null, false);
            PlayerMarketSettings.Override(null);
        }
        SMEditorGUI.Change(s, on ? "Turn the player market on" : "Turn the player market off", () => s.enabled = on);
        AssetDatabase.SaveAssets();
        Changed();
        return s;
    }

    /// <summary>The player market deals in this money (the project's default currency is meant by none).</summary>
    public static void Pay(CurrencyDefinition money)
    {
        PlayerMarketSettings s = PlayerMarketSettings.Instance;
        SMEditorGUI.Change(s, "Money of the player market", () => s.currency = money == CurrencyDefinition.Default ? null : money);
        AssetDatabase.SaveAssets();
        Changed();
    }

    private static void Checks()
    {
        IReadOnlyList<PlayerMarketCheck> list = PlayerMarketChecks.Now;
        int missing = list.Count(c => !c.ok && !c.goodToKnow);
        if (!SMEditorGUI.Section("PlayerMarket.Checks", "Is Everything There?", missing == 0 ? "yes" : $"{Some(missing, "thing")} to look at"))
            return;
        foreach (PlayerMarketCheck c in list)
            Line(c);
    }

    private static void Line(PlayerMarketCheck c)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            Rect mark = GUILayoutUtility.GetRect(14f, 18f, GUILayout.Width(14f));
            SMEditorGUI.Paint(new Rect(mark.x + 2f, mark.y + 5f, 8f, 8f), c.ok ? SMEditorGUI.Good : c.goodToKnow ? SMEditorGUI.Accent : SMEditorGUI.Warn);
            GUILayout.Label(c.text, SMEditorGUI.Wrapped, GUILayout.ExpandWidth(true));
            if (c.button != null && GUILayout.Button(new GUIContent(c.list != null && listOpen ? "Hide" : c.button, c.tooltip), EditorStyles.miniButton, GUILayout.ExpandWidth(false), GUILayout.MinHeight(19f)))
            {
                if (c.list != null)
                    later = () => listOpen = !listOpen;
                else if (c.show != null)
                    SMEditorGUI.Show(c.show);
                else
                    later = c.fix;
            }
        }
        if (c.list == null || !listOpen)
            return;
        foreach ((string text, UnityEngine.Object show) in c.list)
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(18f);
                if (GUILayout.Button(new GUIContent(text, "Click: shows this one in the scene."), SMEditorGUI.Wrapped, GUILayout.ExpandWidth(true)))
                    SMEditorGUI.Show(show);
            }
    }

    // ------------------------------------------------------------------ the settings

    private static SerializedProperty Field(string name) => settings.FindProperty(name);

    private static GUIContent Name(string label, SerializedProperty p) => new GUIContent(label, SMEditorGUI.TooltipOf(p));

    private static void Setting(string field, string label) => EditorGUILayout.PropertyField(Field(field), Name(label, Field(field)));

    private static void Settings(PlayerMarketSettings s)
    {
        if (SMEditorGUI.Section("PlayerMarket.City", "What The City Takes"))
        {
            Percent("fee", "Fee (%)", 20f);
            Setting("feeOnOrders", "Fee On Orders Too");
            Percent("tax", "Tax (%)", 50f);
            Ways();
            SMEditorGUI.Explain(Example(s));
            Setting("currency", "Currency");
            if (Application.isPlaying && PlayerMarket.OtherMoney is string other)
                SMEditorGUI.Note($"The money that lies in the player market is {other}, so it is closed now. The page What Happens Now has two ways out.", MessageType.Warning);
        }
        if (SMEditorGUI.Section("PlayerMarket.Offers", "Offers And Orders"))
        {
            Setting("orders", "Players May Order");
            // (Taken when it is typed to its end: the running game follows at once, and "200" begins with a 2.)
            SerializedProperty lasts = Field("lastsHours");
            EditorGUILayout.DelayedFloatField(lasts, Name("End After (hours)", lasts));
            if (lasts.floatValue < 0f)
                lasts.floatValue = 0f;
            Setting("mostOfOne", "Places Per Player");
            Setting("showNames", "Show Names");
            NotTraded(s);
        }
        if (SMEditorGUI.Section("PlayerMarket.Server", "For Who Runs The Game"))
            Setting("logDeals", "Log Every Deal");
    }

    /// <summary>A part (0-1) in percent, by tenths. It is only changed when it is moved.</summary>
    private static void Percent(string field, string label, float most)
    {
        SerializedProperty p = Field(field);
        float was = Mathf.Round(p.floatValue * 1000f) / 10f, now = EditorGUILayout.Slider(Name(label, p), was, 0f, most);
        if (!Mathf.Approximately(now, was))
            p.floatValue = Mathf.Round(now * 10f) / 1000f;
    }

    /// <summary>Three ways to set fee, tax and names at once.</summary>
    private static void Ways()
    {
        SerializedProperty fee = Field("fee"), onOrders = Field("feeOnOrders"), tax = Field("tax"), names = Field("showNames");
        bool Is(int i) => Mathf.Approximately(fee.floatValue, ways[i].fee) && Mathf.Approximately(tax.floatValue, ways[i].tax) && onOrders.boolValue == ways[i].onOrders && names.boolValue == ways[i].names;
        int c = SMEditorGUI.Chips(ways.Select(w => w.name).ToList(), Is, i => ways[i].tip, null, 14f);
        if (c < 0)
            return;
        fee.floatValue = ways[c].fee;
        onOrders.boolValue = ways[c].onOrders;
        tax.floatValue = ways[c].tax;
        names.boolValue = ways[c].names;
    }

    /// <summary>"You put up a sword for 100 g: 1 g at once, and 95 g are yours when it is sold."</summary>
    private static string Example(PlayerMarketSettings s)
    {
        PlayerMarketRules r = s.Rules;
        CurrencyDefinition c = s.Money;
        int fee = (int)r.Fee(100), order = (int)r.OrderFee(100), yours = 100 - (int)r.Tax(100);
        return $"You put up a sword for {c.Format(100)}: {(fee > 0 ? c.Format(fee) + " at once" : "that costs nothing")}, and {(yours < 100 ? c.Format(yours) : $"all {c.Format(100)}")} are yours when it is sold." +
               (order > 0 ? $" Who orders one pays {c.Format(order)} more." : "");
    }

    private static void NotTraded(PlayerMarketSettings s)
    {
        EditorGUILayout.LabelField(Name("Never Traded", Field("notTraded")));
        List<ItemSO> listed = s.notTraded.Where(i => i != null).ToList();
        int c = SMEditorGUI.Chosen(listed.Select(i => i.Name).ToList(), "+ Item", out Rect at, "only what merchants do not buy", null, 14f);
        if (c >= 0)
            later = () => SMEditorGUI.Change(s, "Let it be traded", () => s.notTraded.Remove(listed[c]));
        else if (c == -2)
            ItemPicker.Open(at, s.notTraded.Contains, (i, on) =>
            {
                SMEditorGUI.Change(s, on ? "Never trade it" : "Let it be traded", () =>
                {
                    s.notTraded.Remove(i);
                    if (on)
                        s.notTraded.Add(i);
                });
                Changed();
            });
    }

    // ------------------------------------------------------------------ words

    /// <summary>"1 offer", "12 offers".</summary>
    internal static string Some(long count, string thing) => $"{count:#,0} {thing}{(count == 1 ? "" : "s")}";

    /// <summary>"Bread, Rope and Iron Sword", "Bread, Rope, Iron Sword and 9 more".</summary>
    internal static string Names(IReadOnlyList<string> all, int most = 4) =>
        all.Count < 2 ? string.Concat(all) : all.Count > most + 1 ? $"{string.Join(", ", all.Take(most))} and {all.Count - most:#,0} more" : $"{string.Join(", ", all.Take(all.Count - 1))} and {all[all.Count - 1]}";
}
#endif
