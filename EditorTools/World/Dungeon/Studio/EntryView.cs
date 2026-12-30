#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>What one line of an <see cref="EntryView"/> shows.</summary>
    internal struct EntryRow
    {
        public string Name, Sentence;
        public Texture Picture;
        /// <summary>A strip at the left edge.</summary>
        public Color Strip;
        public bool On;
        /// <summary>A word in front of the bar ("boss"), and what it means.</summary>
        public string Mark, MarkTip;
        public Color MarkColor;
        public float Bar;
        public string BarText, BarTip;
        public Color BarColor;
        /// <summary>What is wrong with it (null = nothing).</summary>
        public string Problem;
    }

    /// <summary>
    /// The entries of a list in an asset, one line each with a picture and what it means in words; the chosen one is shown with all
    /// its settings under the list (inspectors) or beside it (windows). What the entries are is up to the classes made from this:
    /// special rooms, chests, mobs.
    /// </summary>
    internal abstract class EntryView : IDisposable
    {
        protected const float RowHeight = 42f;
        /// <summary>From this many on there is a search field.</summary>
        private const int Many = 10;

        protected readonly Action Repaint;
        private readonly SMListView list = new SMListView(RowHeight);
        private readonly SearchField field = new SearchField();
        private readonly List<int> shown = new List<int>();
        private string path, search = "";
        private Vector2 scroll;
        private Action later;

        /// <summary>How many of each a dungeon had on average when it was last tried (null = not tried).</summary>
        private Dictionary<string, float> counts;
        private string countNote;

        protected EntryView(Action repaint)
        {
            Repaint = repaint;
            PropPictures.Made += repaint;
        }

        public virtual void Dispose() => PropPictures.Made -= Repaint;

        /// <summary>The asset the list is in.</summary>
        protected SerializedObject Owner { get; private set; }
        protected Object Target => Owner != null ? Owner.targetObject : null;
        protected int Chosen { get; private set; }

        protected void SetOwner(Object owner, string listPath)
        {
            if (Target == owner && path == listPath && (owner != null || Owner == null))
                return;
            Owner = owner != null ? new SerializedObject(owner) : null;
            path = listPath;
            Chosen = 0;
            search = "";
            shown.Clear();
            ForgetCounts();
        }

        // ------------------------------------------------------------------ what the entries are

        /// <summary>The list itself (null = there is none).</summary>
        protected abstract IList Entries { get; }
        protected abstract EntryRow RowOf(int index);
        /// <summary>All settings of the chosen entry.</summary>
        protected abstract void DrawEntry(SerializedProperty entry, int index);
        protected abstract string NameOf(object entry);
        protected abstract void Rename(object entry, string name);
        /// <summary>Is it used, and how is it switched on and off?</summary>
        protected abstract void Switch(object entry, bool on);
        protected abstract string Nothing { get; }
        protected virtual string Tip => "";
        protected virtual void DrawNotes()
        {
        }
        protected abstract void Add(GenericMenu menu, Rect under);
        protected abstract void Tools(GenericMenu menu);
        protected virtual string Summary => $"{Entries?.Count ?? 0} entries";
        /// <summary>Is it only there to be looked at?</summary>
        protected virtual bool ReadOnly => false;
        /// <summary>Prefabs that were dropped on the list.</summary>
        protected virtual void Drop(List<GameObject> prefabs)
        {
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>The list with the chosen entry under it.</summary>
        public void DrawStacked(float mostRows = 9f)
        {
            if (Target == null)
                return;
            Filter();
            DrawSearch();
            DrawList(EditorGUILayout.GetControlRect(false, Mathf.Clamp(shown.Count, 2f, mostRows) * RowHeight));
            DrawFoot();
            GUILayout.Space(4f);
            DrawChosen();
            RunLater();
        }

        /// <summary>The list at the left, the chosen entry at the right.</summary>
        public void DrawSideBySide(float width, float height)
        {
            if (Target == null)
                return;
            Filter();
            float left = Mathf.Clamp(width * 0.46f, 290f, 500f);
            using (new EditorGUILayout.HorizontalScope(GUILayout.Height(height)))
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(left)))
                using (new SMEditorGUI.Column(left - 8f))
                {
                    DrawSearch();
                    DrawList(EditorGUILayout.GetControlRect(false, 60f, GUILayout.ExpandHeight(true)));
                    DrawFoot();
                }
                GUILayout.Space(6f);
                scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.ExpandWidth(true));
                using (new SMEditorGUI.Column(width - left - 34f))
                    DrawChosen();
                EditorGUILayout.EndScrollView();
            }
            RunLater();
        }

        private void Filter()
        {
            if (Event.current.type != EventType.Layout && shown.Count > 0)
                return;
            shown.Clear();
            IList all = Entries;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                if (all[i] == null)
                    continue;
                if (search.Length > 0)
                {
                    EntryRow r = RowOf(i);
                    if (((r.Name ?? "") + " " + r.Sentence).IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                }
                shown.Add(i);
            }
            if (all != null)
                Chosen = Mathf.Clamp(Chosen, 0, Mathf.Max(0, all.Count - 1));
        }

        private void DrawSearch()
        {
            if (Entries == null || Entries.Count < Many)
                return;
            string s = field.OnGUI(EditorGUILayout.GetControlRect(), search);
            if (s == search)
                return;
            search = s;
            list.scroll = Vector2.zero;
        }

        private static readonly int Hint = "EntryView".GetHashCode();

        private void DrawList(Rect area)
        {
            SMEditorGUI.Paint(area, SMEditorGUI.GrooveColor);
            int id = GUIUtility.GetControlID(Hint, FocusType.Keyboard, area);
            Event e = Event.current;
            if (shown.Count == 0)
                GUI.Label(area, Entries == null || Entries.Count == 0 ? Nothing : "Nothing is called that.", SMEditorGUI.Centred);
            else
            {
                int click = -1, menu = -1, toggle = -1;
                list.Draw(area, shown.Count, (k, r) =>
                {
                    if (shown[k] >= Entries.Count || Entries[shown[k]] == null)
                        return;
                    if (DrawRow(shown[k], k, r))
                        toggle = shown[k];
                    if (!list.UnderMouse || !r.Contains(e.mousePosition))
                        return;
                    if (e.type == EventType.MouseDown && e.button == 0)
                        click = shown[k];
                    else if (e.type == EventType.ContextClick)
                        menu = shown[k];
                });
                if (toggle >= 0)
                {
                    bool on = !RowOf(toggle).On;
                    Change("Switch " + (on ? "on" : "off"), () => Switch(Entries[toggle], on));
                }
                else if (click >= 0 || menu >= 0)
                {
                    GUIUtility.keyboardControl = id;
                    Choose(Mathf.Max(click, menu));
                    if (menu >= 0 && !ReadOnly)
                        LineMenu(menu);
                    e.Use();
                }
                else if (e.type == EventType.KeyDown && GUIUtility.keyboardControl == id && (e.keyCode == KeyCode.DownArrow || e.keyCode == KeyCode.UpArrow))
                {
                    int at = Mathf.Clamp(shown.IndexOf(Chosen) + (e.keyCode == KeyCode.DownArrow ? 1 : -1), 0, shown.Count - 1);
                    Choose(shown[at]);
                    list.Reveal(at, area.height);
                    e.Use();
                }
            }
            List<GameObject> prefabs = ReadOnly ? null : SMEditorGUI.Dropped<GameObject>(area, EditorUtility.IsPersistent);
            if (prefabs != null && prefabs.Count > 0)
                Drop(prefabs);
        }

        /// <summary>Shows this entry.</summary>
        protected void Choose(int index)
        {
            if (index != Chosen)
            {
                scroll = Vector2.zero;
                GUI.FocusControl(null);
            }
            Chosen = index;
        }

        /// <summary>Shows this entry, and scrolls to it.</summary>
        protected void Reveal(int index)
        {
            search = "";
            Choose(index);
            list.scroll.y = Mathf.Max(0f, (index - 2) * RowHeight);
        }

        private static GUIStyle nameStyle, markStyle;
        private static GUIStyle NameStyle => nameStyle ??= new GUIStyle(SMEditorGUI.RowName) { fontStyle = FontStyle.Bold };
        private static GUIStyle MarkStyle => markStyle ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };

        /// <summary>Draws a line; returns whether it was switched on or off.</summary>
        private bool DrawRow(int index, int line, Rect r)
        {
            EntryRow of = RowOf(index);
            SMEditorGUI.Paint(r, index == Chosen ? SMEditorGUI.SelectedColor : line % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
            if (of.Strip.a > 0f)
                SMEditorGUI.Paint(new Rect(r.x, r.y + 3f, 4f, r.height - 6f), of.Strip);
            Color before = GUI.color;
            if (!of.On)
                GUI.color = new Color(before.r, before.g, before.b, before.a * 0.5f);
            var row = new SMEditorGUI.Row(new Rect(r.x + 7f, r.y, r.width - 11f, r.height));
            PropPictures.Draw(SMEditorGUI.Middle(row.Left(36f, 7f), 36f), of.Picture);
            bool switched = false;
            Rect box = SMEditorGUI.Middle(row.Right(17f, 3f), 17f);
            using (new EditorGUI.DisabledScope(ReadOnly))
                switched = GUI.Toggle(box, of.On, SMEditorGUI.Text("", of.On ? "Switches it off." : "Switches it on.")) != of.On;
            SMEditorGUI.Bar(SMEditorGUI.Middle(row.Right(row.rest.width > 300f ? 74f : 46f, 6f), 15f), of.On ? of.Bar : 0f, of.On ? of.BarText : "off", of.BarColor, of.BarTip);
            var name = new SMEditorGUI.Row(new Rect(row.rest.x, r.y + 4f, row.rest.width, 18f));
            if (!string.IsNullOrEmpty(of.Mark))
            {
                GUIContent mark = SMEditorGUI.Text(of.Mark, of.MarkTip);
                Rect at = SMEditorGUI.Middle(name.Right(MarkStyle.CalcSize(mark).x + 8f), 14f);
                SMEditorGUI.Paint(at, of.MarkColor);
                GUI.Label(at, SMEditorGUI.Text(of.Mark, of.MarkTip), MarkStyle);
            }
            if (of.Problem != null)
                GUI.Label(SMEditorGUI.Middle(name.Right(18f), 18f), SMEditorGUI.Text("", of.Problem, SMEditorGUI.UnityIcon("console.warnicon.sml")));
            GUI.Label(name.rest, of.Name, NameStyle);
            GUI.Label(new Rect(row.rest.x, r.y + 21f, row.rest.width, 16f), SMEditorGUI.Text(of.Sentence, of.Sentence), SMEditorGUI.MutedLine);
            GUI.color = before;
            return switched;
        }

        private void DrawFoot()
        {
            var foot = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (ReadOnly)
            {
                GUI.Label(foot.rest, Summary, SMEditorGUI.MutedLine);
                return;
            }
            Rect tools = foot.Right(60f), add = foot.Right(56f);
            if (GUI.Button(tools, SMEditorGUI.Text("Tools"), EditorStyles.miniPullDown))
            {
                var menu = new GenericMenu();
                Tools(menu);
                menu.DropDown(tools);
            }
            if (GUI.Button(add, SMEditorGUI.Text("Add", Tip), EditorStyles.miniPullDown))
            {
                var menu = new GenericMenu();
                Add(menu, add);
                menu.DropDown(add);
            }
            GUI.Label(foot.rest, Summary, SMEditorGUI.MutedLine);
            if (counts != null)
                SMEditorGUI.Explain(countNote);
            DrawNotes();
        }

        private void DrawChosen()
        {
            if (Entries == null || Chosen >= Entries.Count || Entries[Chosen] == null)
                return;
            Owner.Update();
            SerializedProperty all = Owner.FindProperty(path);
            if (all == null || Chosen >= all.arraySize)
                return;
            using (new EditorGUI.DisabledScope(ReadOnly))
                DrawEntry(all.GetArrayElementAtIndex(Chosen), Chosen);
            if (!ReadOnly && Owner.ApplyModifiedProperties())
                Changed();
        }

        // ------------------------------------------------------------------ changing the list

        /// <summary>To be done when the fields of this pass are through.</summary>
        protected void Later(Action what) => later = what;

        private void RunLater()
        {
            if (later == null)
                return;
            Action now = later;
            later = null;
            now();
        }

        /// <summary>Something was changed.</summary>
        protected virtual void Changed() => ForgetCounts();

        protected void Change(string what, Action how)
        {
            SMEditorGUI.Change(Target, what, how);
            Owner.Update();
            Changed();
            Repaint();
        }

        /// <summary>Puts entries at the end and shows the last of them.</summary>
        protected void AddEntries(params object[] more)
        {
            if (more.Length == 0)
                return;
            Change("Add " + NameOf(more[more.Length - 1]), () =>
            {
                foreach (object e in more)
                    Entries.Add(e);
            });
            Reveal(Entries.Count - 1);
        }

        /// <summary>"Chest", or "Chest 2" when there is a chest.</summary>
        protected string Free(string name)
        {
            string free = name;
            for (int n = 2; Taken(free); n++)
                free = $"{name} {n}";
            return free;

            bool Taken(string wanted)
            {
                foreach (object e in Entries)
                    if (e != null && string.Equals(NameOf(e), wanted, StringComparison.OrdinalIgnoreCase))
                        return true;
                return false;
            }
        }

        private void LineMenu(int index)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(RowOf(index).On ? "Switch It Off" : "Switch It On"), false, () =>
            {
                bool on = !RowOf(index).On;
                Change("Switch " + (on ? "on" : "off"), () => Switch(Entries[index], on));
            });
            menu.AddItem(new GUIContent("Duplicate"), false, () =>
            {
                object copy = Copy(Entries[index]);
                Rename(copy, Free(NameOf(copy)));
                Change("Duplicate", () => Entries.Insert(index + 1, copy));
                Choose(index + 1);
            });
            Move("Move Up", index, -1);
            Move("Move Down", index, 1);
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Take It Out"), false, () => Change("Take out", () => Entries.RemoveAt(index)));
            menu.ShowAsContext();

            void Move(string name, int from, int by)
            {
                int to = from + by;
                if (to < 0 || to >= Entries.Count)
                {
                    menu.AddDisabledItem(new GUIContent(name));
                    return;
                }
                menu.AddItem(new GUIContent(name), false, () =>
                {
                    Change(name, () =>
                    {
                        object moved = Entries[from];
                        Entries.RemoveAt(from);
                        Entries.Insert(to, moved);
                    });
                    Choose(to);
                });
            }
        }

        /// <summary>A copy of a plain serialized object.</summary>
        protected static object Copy(object entry)
        {
            object copy = Activator.CreateInstance(entry.GetType());
            EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(entry), copy);
            return copy;
        }

        // ------------------------------------------------------------------ trying it

        private const int Dungeons = 12;

        /// <summary>The profile to try the list with; one that was only made for it is destroyed afterwards.</summary>
        protected abstract DungeonProfile ToTry(out bool madeForIt);

        /// <summary>Says which of the entries are in a dungeon, by name, once for each time.</summary>
        protected abstract void Find(DungeonLayout layout, CompiledProfile profile, Action<string> found);

        /// <summary>What they are tried in.</summary>
        protected virtual string Tried => "dungeon";

        protected void ForgetCounts() => counts = null;

        /// <summary>Makes a few dungeons and counts what is in them.</summary>
        protected void Try()
        {
            DungeonProfile profile = ToTry(out bool madeForIt);
            var found = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            int made = DungeonSamples.Make(profile, Dungeons, (layout, compiled) => Find(layout, compiled, name =>
            {
                found.TryGetValue(name, out float n);
                found[name] = n + 1f;
            }));
            if (madeForIt)
                Object.DestroyImmediate(profile);
            if (made == 0)
                return;
            foreach (string name in new List<string>(found.Keys))
                found[name] /= made;
            counts = found;
            countNote = $"In {made} {Tried}s of medium size. The numbers in the list are for one {Tried}, on average.";
            Repaint();
        }

        /// <summary>Lets the bar of a line show how many of it there were (when that was tried).</summary>
        protected void ShowCount(ref EntryRow row, string name)
        {
            if (counts == null || !row.On)
                return;
            counts.TryGetValue(name ?? "", out float n);
            row.Bar = Mathf.Clamp01(n);
            row.BarText = n <= 0f ? "never" : n < 10f ? $"{n:0.0}×" : $"{n:0}×";
            row.BarTip = n <= 0f ? $"In none of the {Tried}s that were tried." : n < 0.95f ? $"In about one {Tried} of {Mathf.RoundToInt(1f / n)}." : $"{n:0.#} in each {Tried}, on average.";
            row.BarColor = n <= 0f ? SMEditorGUI.Bad : SMEditorGUI.Good;
        }

        // ------------------------------------------------------------------ parts the views share

        /// <summary>
        /// The chosen one, large and turning, with its name and what it is beside it. <paramref name="button"/> draws one control
        /// under the name.
        /// </summary>
        protected static void Portrait(PropTurntable turntable, GameObject prefab, DungeonPrimitive model, PropLook look, SerializedProperty name, string about, Action<Rect> button) =>
            Portrait(r =>
            {
                if (prefab != null)
                    turntable.Draw(r, prefab);
                else
                    turntable.Draw(r, model, 0, look);
            }, name, about, button);

        /// <summary>The same with a picture of one's own.</summary>
        protected static void Portrait(Action<Rect> drawPicture, SerializedProperty name, string about, Action<Rect> button)
        {
            float side = Mathf.Clamp(SMEditorGUI.Width * 0.38f, 100f, 170f);
            Rect area = EditorGUILayout.GetControlRect(false, side);
            var picture = new Rect(area.x, area.y, side, side);
            drawPicture(picture);
            var right = new Rect(picture.xMax + 8f, area.y, area.width - side - 8f, 18f);
            NameField(right, name, "Its name in this list and in reports.");
            button?.Invoke(new Rect(right.x, right.y + 22f, right.width, 20f));
            GUI.Label(new Rect(right.x, right.y + 46f, right.width, side - 46f), about, SMEditorGUI.Muted);
        }

        /// <summary>The name field (a name is only taken when it is one).</summary>
        protected static void NameField(Rect r, SerializedProperty name, string tooltip)
        {
            EditorGUI.BeginChangeCheck();
            string text = EditorGUI.DelayedTextField(r, name.stringValue);
            if (EditorGUI.EndChangeCheck() && !string.IsNullOrWhiteSpace(text))
                name.stringValue = text.Trim();
            SMEditorGUI.Tip(r, tooltip);
        }

        /// <summary>A menu item that is grey while there is nothing to do.</summary>
        protected static void Item(GenericMenu menu, string name, bool works, GenericMenu.MenuFunction run)
        {
            if (works)
                menu.AddItem(new GUIContent(name), false, run);
            else
                menu.AddDisabledItem(new GUIContent(name));
        }
    }
}
#endif
