#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>A window to choose a built-in model in: all of them in pictures, group by group, with a search field.</summary>
    public sealed class PropModelPicker : PopupWindowContent
    {
        private const float CellWidth = 94f, CellHeight = 116f, GroupsWidth = 172f;
        private const int Across = 5;
        private static string lastGroup = "";

        private readonly DungeonPrimitive now;
        private readonly PropLook look;
        private readonly Action<DungeonPrimitive> chosen;
        private readonly SearchField field = new SearchField();
        private readonly SMListView grid = new SMListView(CellHeight), side = new SMListView(20f);
        private readonly List<PropModels.Model> shown = new List<PropModels.Model>();
        private readonly List<(string name, int count)> groups = new List<(string, int)>();
        private string search = "", group = lastGroup;
        private bool found;

        /// <summary>Opens it under a button; <paramref name="chosen"/> gets the model that is clicked (None = "my prefab only").</summary>
        public static void Open(Rect under, DungeonPrimitive now, PropLook look, Action<DungeonPrimitive> chosen) =>
            PopupWindow.Show(under, new PropModelPicker(now, look, chosen));

        private PropModelPicker(DungeonPrimitive now, PropLook look, Action<DungeonPrimitive> chosen)
        {
            this.now = now;
            this.look = look;
            this.chosen = chosen;
            groups.Add(("", PropModels.All.Count));
            foreach (PropModels.Model m in PropModels.All)
            {
                int at = groups.FindIndex(g => g.name == m.Group);
                if (at < 0)
                    groups.Add((m.Group, 1));
                else
                    groups[at] = (m.Group, groups[at].count + 1);
            }
            groups.Sort(1, groups.Count - 1, Comparer<(string name, int count)>.Create((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase)));
            if (!groups.Exists(g => g.name == group))
                group = "";
            Filter();
        }

        public override Vector2 GetWindowSize() => new Vector2(GroupsWidth + CellWidth * Across + 30f, 520f);

        public override void OnOpen()
        {
            PropPictures.Made += Repaint;
            field.SetFocus();
        }

        public override void OnClose() => PropPictures.Made -= Repaint;

        private void Repaint()
        {
            if (editorWindow != null)
                editorWindow.Repaint();
        }

        public override void OnGUI(Rect rect)
        {
            string s = field.OnGUI(new Rect(rect.x + 6f, rect.y + 7f, rect.width - 12f, 18f), search);
            if (s != search)
            {
                search = s;
                Filter();
            }
            var left = new Rect(rect.x + 4f, rect.y + 32f, GroupsWidth, rect.height - 36f);
            var right = new Rect(left.xMax + 6f, left.y, rect.xMax - left.xMax - 10f, left.height);
            side.Draw(left, groups.Count, DrawGroup);
            int cells = shown.Count + (ShowsNothing ? 1 : 0);
            if (!found)
            {
                // Opens where the model it has now is.
                found = true;
                int at = shown.FindIndex(m => m.Kind == now);
                if (at >= 0)
                    grid.scroll.y = Mathf.Max(0f, ((at + (ShowsNothing ? 1 : 0)) / Across - 1) * CellHeight);
            }
            if (cells == 0)
                GUI.Label(right, "No model is called that.", SMEditorGUI.Centred);
            else
                grid.Draw(right, (cells + Across - 1) / Across, (row, r) =>
                {
                    for (int c = 0; c < Across && row * Across + c < cells; c++)
                        DrawCell(row * Across + c, new Rect(r.x + c * CellWidth, r.y, CellWidth, CellHeight));
                });
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
                editorWindow.Close();
        }

        private bool ShowsNothing => group.Length == 0 && search.Length == 0;

        private void DrawGroup(int i, Rect r)
        {
            (string name, int count) = groups[i];
            if (search.Length == 0 && name == group)
                SMEditorGUI.Paint(r, SMEditorGUI.SelectedColor);
            var row = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y, r.width - 8f, r.height));
            GUI.Label(row.Right(26f), count.ToString(), SMEditorGUI.MutedRight);
            GUI.Label(row.rest, name.Length > 0 ? name : "Everything", SMEditorGUI.RowName);
            if (!GUI.Button(r, GUIContent.none, GUIStyle.none))
                return;
            lastGroup = group = name;
            search = "";
            GUIUtility.keyboardControl = 0;
            Filter();
        }

        private void DrawCell(int i, Rect r)
        {
            PropModels.Model m = null;
            if (!ShowsNothing)
                m = shown[i];
            else if (i > 0)
                m = shown[i - 1];
            DungeonPrimitive kind = m?.Kind ?? DungeonPrimitive.None;
            var frame = new Rect(r.x + 2f, r.y + 2f, r.width - 4f, r.height - 4f);
            if (kind == now)
                SMEditorGUI.Paint(frame, SMEditorGUI.SelectedColor);
            var picture = new Rect(frame.x + 3f, frame.y + 3f, frame.width - 6f, frame.width - 6f);
            if (m != null)
                PropPictures.Draw(picture, PropPictures.Of(kind, 0, look));
            else
                SMEditorGUI.Paint(picture, SMEditorGUI.GrooveColor);
            string tip = m == null
                ? "No built-in model: your prefab only, without the mechanics of any."
                : $"{m.Name} ({m.Group})\n{SizeOf(m)}{(m.Versions > 1 ? $"\n{m.Versions} versions" : "")}{(m.Books ? "\nWith real books on it." : "")}{(m.Top > 0f ? "\nSmall things may stand on it." : "")}";
            GUI.Label(new Rect(frame.x, picture.yMax + 1f, frame.width, frame.yMax - picture.yMax - 1f), SMEditorGUI.Text(m?.Name ?? "Nothing", tip), SMEditorGUI.Centred);
            if (!GUI.Button(frame, SMEditorGUI.Text("", tip), GUIStyle.none))
                return;
            chosen(kind);
            editorWindow.Close();
        }

        /// <summary>"1.6 × 0.4 × 2.3 m" (wide, deep, high).</summary>
        public static string SizeOf(PropModels.Model m)
        {
            PropBox b = m.Box;
            return SizeOf(new Vector3(b.Width, b.Max.y - Mathf.Min(0f, b.Min.y), b.Depth));
        }

        /// <summary>"1.6 × 0.4 × 2.3 m" (wide, deep, high).</summary>
        public static string SizeOf(Vector3 size) => $"{size.x:0.##} × {size.z:0.##} × {size.y:0.##} m";

        private void Filter()
        {
            shown.Clear();
            string[] words = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (PropModels.Model m in PropModels.All)
                if (words.Length > 0 ? words.All(w => Has(m.Name, w) || Has(m.Group, w) || Has(m.Kind.ToString(), w)) : group.Length == 0 || m.Group == group)
                    shown.Add(m);
            grid.scroll = Vector2.zero;
        }

        private static bool Has(string text, string word) => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
#endif
