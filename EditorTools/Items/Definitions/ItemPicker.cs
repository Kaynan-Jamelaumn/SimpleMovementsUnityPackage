#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

/// <summary>
/// A small window to choose items in: every item of the project with its icon, a search field and a filter by kind. It stays
/// open while items are ticked and unticked, and closes with a click elsewhere.
/// </summary>
public sealed class ItemPicker : PopupWindowContent
{
    private readonly Func<ItemSO, bool> isIn;
    private readonly Action<ItemSO, bool> set;
    private readonly bool one;
    private readonly List<ItemSO> all = SMEditorGUI.All<ItemSO>(), shown = new List<ItemSO>();
    private readonly SMListView list = new SMListView(26f);
    private readonly SearchField field = new SearchField();
    private readonly string[] kinds;
    private readonly int[] kindValues;
    private string search = "", filtered;
    private int kind = -1, filteredKind = -1;

    private static int lastKind = -1;

    /// <summary>
    /// Opens it under a button. <paramref name="set"/> is called for every item that is ticked (true) or unticked (false);
    /// with <paramref name="one"/> the first click chooses and closes it.
    /// </summary>
    public static void Open(Rect under, Func<ItemSO, bool> isIn, Action<ItemSO, bool> set, bool one = false) =>
        PopupWindow.Show(under, new ItemPicker(isIn, set, one));

    private ItemPicker(Func<ItemSO, bool> isIn, Action<ItemSO, bool> set, bool one)
    {
        this.isIn = isIn;
        this.set = set;
        this.one = one;
        all.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        var used = new SortedDictionary<string, int>();
        foreach (ItemSO i in all)
            used[Kind(i.ItemType)] = (int)i.ItemType;
        var names = new List<string> { "Every kind" };
        var values = new List<int> { -1 };
        foreach (KeyValuePair<string, int> k in used)
        {
            names.Add(k.Key);
            values.Add(k.Value);
        }
        kinds = names.ToArray();
        kindValues = values.ToArray();
        kind = values.Contains(lastKind) ? lastKind : -1;
    }

    /// <summary>A kind of item as a word.</summary>
    public static string Kind(ItemType type) => ObjectNames.NicifyVariableName(type.ToString());

    public override Vector2 GetWindowSize() => new Vector2(340f, 430f);

    public override void OnOpen() => field.SetFocus();

    public override void OnGUI(Rect rect)
    {
        var row = new SMEditorGUI.Row(new Rect(rect.x + 6f, rect.y + 6f, rect.width - 12f, 20f));
        kind = EditorGUI.IntPopup(row.Right(104f), kind, kinds, kindValues);
        lastKind = kind;
        search = field.OnGUI(SMEditorGUI.Middle(row.rest), search);
        if (filtered != search || filteredKind != kind)
            Filter();

        var area = new Rect(rect.x + 4f, rect.y + 32f, rect.width - 8f, rect.height - 56f);
        if (all.Count == 0)
            GUI.Label(area, "This project has no items yet: make some with Assets ▸ Create ▸ SimpleMovements ▸ Items.", SMEditorGUI.Centred);
        else if (shown.Count == 0)
            GUI.Label(area, "No item is called that.", SMEditorGUI.Centred);
        else
            list.Draw(area, shown.Count, Draw);
        GUI.Label(new Rect(rect.x + 6f, rect.yMax - 21f, rect.width - 12f, 18f),
            $"{shown.Count} item{(shown.Count == 1 ? "" : "s")}: {(one ? "click one" : "click to add, click again to take out")}", SMEditorGUI.MutedLine);
        if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            editorWindow.Close();
        if (Event.current.type == EventType.MouseMove)
            editorWindow.Repaint();
    }

    private void Draw(int i, Rect r)
    {
        ItemSO item = shown[i];
        bool on = isIn != null && isIn(item);
        SMEditorGUI.Paint(r, on ? SMEditorGUI.SelectedColor : i % 2 == 1 ? SMEditorGUI.StripeColor : Color.clear);
        var row = new SMEditorGUI.Row(new Rect(r.x + 3f, r.y, r.width - 6f, r.height));
        SMEditorGUI.Icon(SMEditorGUI.Middle(row.Left(22f), 22f), item.Icon);
        GUI.Label(row.Right(100f), $"{Kind(item.ItemType)}{(item.Price > 0f ? $" · {item.Price:0.##}" : "")}", SMEditorGUI.MutedRight);
        GUI.Label(row.rest, SMEditorGUI.Text((on ? "✓ " : "") + item.Name, item.Prefab == null ? "It has no prefab, so it cannot lie in the world." : item.Description), SMEditorGUI.RowName);
        if (!GUI.Button(r, GUIContent.none, GUIStyle.none))
            return;
        set(item, !on);
        if (one)
            editorWindow.Close();
    }

    private void Filter()
    {
        filtered = search;
        filteredKind = kind;
        shown.Clear();
        string[] words = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (ItemSO i in all)
        {
            if (i == null || (kind >= 0 && (int)i.ItemType != kind))
                continue;
            bool fits = true;
            foreach (string w in words)
                fits &= i.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 || ((UnityEngine.Object)i).name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        Kind(i.ItemType).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
            if (fits)
                shown.Add(i);
        }
        list.scroll = Vector2.zero;
    }
}
#endif
