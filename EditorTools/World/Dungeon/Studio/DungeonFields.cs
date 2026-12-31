#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>Fields the dungeon's editors share: the rooms something belongs in, its floors, its stretch of the way through.</summary>
    internal static class DungeonFields
    {
        // ------------------------------------------------------------------ rooms

        private static readonly List<string> chips = new List<string>();

        /// <summary>
        /// The rooms something belongs in, as chips with a menu for more. <paramref name="tag"/> may be null (a table that knows
        /// roles only). Returns whether something was changed.
        /// </summary>
        public static bool Rooms(SerializedProperty roles, SerializedProperty tag, string none, IEnumerable<string> ownTags = null)
        {
            chips.Clear();
            for (int i = 0; i < roles.arraySize; i++)
                chips.Add(DungeonWords.Of((AreaRole)roles.GetArrayElementAtIndex(i).intValue));
            int count = chips.Count;
            List<string> tags = tag != null ? DungeonWords.Split(tag.stringValue) : new List<string>();
            foreach (string t in tags)
                chips.Add(DungeonWords.OfTag(t));
            int hit = SMEditorGUI.Chosen(chips, "+ Room", out Rect at, none, "The rooms it belongs in. None = all of them.");
            if (hit >= count)
            {
                tags.RemoveAt(hit - count);
                tag.stringValue = string.Join(", ", tags);
                return true;
            }
            if (hit >= 0)
            {
                roles.DeleteArrayElementAtIndex(hit);
                return true;
            }
            if (hit == -2)
                RoomMenu(at, roles, tag, ownTags);
            return false;
        }

        private static void RoomMenu(Rect under, SerializedProperty roles, SerializedProperty tag, IEnumerable<string> ownTags)
        {
            // (The menu answers after this event: by then the property may be gone.)
            SerializedObject of = roles.serializedObject;
            string rolesPath = roles.propertyPath, tagPath = tag?.propertyPath, either = null;
            if (tag != null)
            {
                string flag = tagPath.Substring(0, tagPath.LastIndexOf('.') + 1) + "roleOrTag";
                either = of.FindProperty(flag) != null ? flag : null;
            }
            var menu = new GenericMenu();
            var chosen = new HashSet<int>();
            for (int i = 0; i < roles.arraySize; i++)
                chosen.Add(roles.GetArrayElementAtIndex(i).intValue);
            List<string> tags = tag != null ? DungeonWords.Split(tag.stringValue) : new List<string>();

            void Tag(string path, string t) => menu.AddItem(new GUIContent(path), tags.Contains(t), () => Toggle(of, rolesPath, tagPath, either, -1, t));
            if (tag != null)
            {
                Tag("Plain Halls (No Use, No Role)", DungeonWords.PlainHall);
                foreach (string t in DungeonWords.Tags[0].tags)
                    Tag($"{DungeonWords.Tags[0].group}/{DungeonWords.OfTag(t)}", t);
            }
            foreach ((string group, AreaRole[] list) in DungeonWords.Roles)
                foreach (AreaRole role in list)
                {
                    int r = (int)role;
                    menu.AddItem(new GUIContent($"{group}/{DungeonWords.Of(role)}"), chosen.Contains(r), () => Toggle(of, rolesPath, tagPath, either, r, null));
                }
            if (tag != null)
            {
                foreach (string t in DungeonWords.Tags[1].tags)
                    Tag($"{DungeonWords.Tags[1].group}/{DungeonWords.OfTag(t)}", t);
                var known = new HashSet<string>(DungeonWords.Tags.SelectMany(g => g.tags));
                foreach (string t in (ownTags ?? Enumerable.Empty<string>()).Concat(tags).Where(t => t != DungeonWords.PlainHall && known.Add(t)))
                    Tag("Your Tags/" + t, t);
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("Another Tag..."), false, () => TextPopup.Open(under, "The tag of your role rules or room templates", t => Toggle(of, rolesPath, tagPath, either, -1, t)));
            }
            menu.DropDown(under);
        }

        private static void Toggle(SerializedObject of, string rolesPath, string tagPath, string either, int role, string tag)
        {
            if (of == null || of.targetObject == null)
                return;
            of.Update();
            SerializedProperty roles = of.FindProperty(rolesPath), tags = tagPath != null ? of.FindProperty(tagPath) : null;
            if (roles == null)
                return;
            List<string> words = tags != null ? DungeonWords.Split(tags.stringValue) : new List<string>();
            bool both = roles.arraySize > 0 && words.Count > 0;
            if (role >= 0)
            {
                int at = -1;
                for (int i = 0; i < roles.arraySize; i++)
                    if (roles.GetArrayElementAtIndex(i).intValue == role)
                        at = i;
                if (at >= 0)
                    roles.DeleteArrayElementAtIndex(at);
                else
                {
                    roles.InsertArrayElementAtIndex(roles.arraySize);
                    roles.GetArrayElementAtIndex(roles.arraySize - 1).intValue = role;
                }
            }
            else if (tags != null && !string.IsNullOrWhiteSpace(tag))
            {
                foreach (string t in DungeonWords.Split(tag))
                    if (!words.Remove(t))
                        words.Add(t);
                tags.stringValue = string.Join(", ", words);
            }
            // A library and studies: somebody who chooses both means the one or the other.
            if (either != null && !both && roles.arraySize > 0 && words.Count > 0)
                of.FindProperty(either).boolValue = true;
            of.ApplyModifiedProperties();
        }

        /// <summary>
        /// A menu of all roles a room may get, in groups. <paramref name="none"/>: what no role is called (null = there has to be
        /// one). <paramref name="chosen"/> is told after the property was changed.
        /// </summary>
        public static void Role(SerializedProperty role, string label, string tooltip, string none, Action<AreaRole> chosen = null)
        {
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, tooltip));
            var now = (AreaRole)role.intValue;
            if (!EditorGUI.DropdownButton(r, SMEditorGUI.Text(now == AreaRole.None && none != null ? none : DungeonWords.Of(now), DungeonWords.Meaning(now)), FocusType.Keyboard))
                return;
            SerializedObject of = role.serializedObject;
            string path = role.propertyPath;
            var menu = new GenericMenu();
            if (none != null)
                menu.AddItem(new GUIContent(none), now == AreaRole.None, () => Set(AreaRole.None));
            foreach ((string group, AreaRole[] list) in DungeonWords.RolesToGive)
                foreach (AreaRole a in list)
                    menu.AddItem(new GUIContent($"{group}/{DungeonWords.Of(a)}"), now == a, () => Set(a));
            menu.DropDown(r);

            void Set(AreaRole to)
            {
                if (of.targetObject == null)
                    return;
                of.Update();
                of.FindProperty(path).intValue = (int)to;
                of.ApplyModifiedProperties();
                chosen?.Invoke(to);
            }
        }

        /// <summary>Everything in a property, without its own name above it.</summary>
        public static void Children(SerializedProperty of)
        {
            SerializedProperty p = of.Copy(), end = of.GetEndProperty();
            for (bool more = p.NextVisible(true); more && !SerializedProperty.EqualContents(p, end); more = p.NextVisible(false))
                EditorGUILayout.PropertyField(p, true);
        }

        /// <summary>Makes a drop table for something and gives it back.</summary>
        public static Object NewDropTable(string of) => ItemDropMenu.CreateTable(ItemDropManager.Instance, of + " Drops", false);

        private static readonly HashSet<ItemSO> items = new HashSet<ItemSO>();

        /// <summary>
        /// The drop table of something that opens or breaks, with pictures of what may come out. <paramref name="usual"/>: the one
        /// it has when it is given none.
        /// </summary>
        public static void Drops(SerializedProperty table, string of, ItemDropTable usual, string usualName)
        {
            SMEditorGUI.AssetField(table, new GUIContent("Drops", SMEditorGUI.TooltipOf(table)), () => NewDropTable(of), "Makes a drop table for it.");
            var its = table.objectReferenceValue as ItemDropTable;
            ItemDropTable t = its != null ? its : usual;
            if (t == null)
            {
                SMEditorGUI.Note($"It is empty: it has no drop table, and the Item Drop Manager has none for {usualName} either.", MessageType.Warning);
                return;
            }
            items.Clear();
            t.CollectItems(items);
            if (items.Count == 0 && t.playersChance > 0f && LootEditors.PlayersDo)
            {
                SMEditorGUI.Explain($"{SMEditorGUI.Percent(t.playersChance)} a piece a player made, from '{t.Name}'.");
                return;
            }
            if (items.Count == 0)
            {
                if (SMEditorGUI.Note($"It is empty: there is nothing in '{t.Name}' yet.", MessageType.Warning, "Open", "Shows the drop table, to put items into it."))
                    SMEditorGUI.Show(t);
                return;
            }
            const float side = 26f;
            Rect area = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect(false, side));
            int most = Mathf.Max(1, Mathf.FloorToInt((area.width + 2f) / (side + 2f))), i = 0;
            foreach (ItemSO item in items)
            {
                var at = new Rect(area.x + i * (side + 2f), area.y, side, side);
                if (i == most - 1 && items.Count > most)
                {
                    GUI.Label(at, SMEditorGUI.Text($"+{items.Count - i}", string.Join(", ", items.Skip(i).Take(30).Select(o => o.Name))), SMEditorGUI.Centred);
                    break;
                }
                SMEditorGUI.Paint(at, SMEditorGUI.GrooveColor);
                SMEditorGUI.Icon(at, item.Icon);
                SMEditorGUI.Tip(at, item.Name);
                i++;
            }
            if (its == null)
                SMEditorGUI.Explain($"From '{t.Name}', the Item Drop Manager's table for {usualName}.");
        }

        // ------------------------------------------------------------------ floors, progress, ranges

        private const string FloorTip = "The first and the last floor it may be on: 0 = the top floor, ∞ = no last one.";

        /// <summary>"Floors 0 - ∞" on one line.</summary>
        public static void Floors(SerializedProperty first, SerializedProperty last)
        {
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Floors", FloorTip)));
            using (new EditorGUI.IndentLevelScope(-EditorGUI.indentLevel))
            {
                SMEditorGUI.Whole(row.Left(46f, 12f), first, 0, FloorTip);
                Rect to = row.Left(46f, 8f);
                SMEditorGUI.Before(to, "-");
                SMEditorGUI.Last(to, last, first.intValue, FloorTip);
                GUI.Label(row.rest, first.intValue == 0 && last.intValue < 0 ? "every floor" : first.intValue == 0 && last.intValue == 0 ? "only the top floor" : "0 = the top floor", SMEditorGUI.MutedLine);
            }
        }

        /// <summary>A stretch of the way from the entrance to the exit.</summary>
        public static void Progress(SerializedProperty range)
        {
            Between(range, "Along The Way", "Where between the entrance (0) and the exit (1) of the dungeon it may be.",
                (a, b) => a <= 0f && b >= 1f ? "all the way" : a <= 0f ? $"first {b * 100f:0} %" : b >= 1f ? $"last {(1f - a) * 100f:0} %" : $"{a * 100f:0}-{b * 100f:0} %");
        }

        /// <summary>"How Many 1 - 3" on one line.</summary>
        public static void Range(SerializedProperty range, string label, string tooltip, string note = null, int least = 0)
        {
            SerializedProperty min = range.FindPropertyRelative("min"), max = range.FindPropertyRelative("max");
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, tooltip)));
            Rect from = row.Left(46f, 12f), to = row.Left(46f, 8f);
            SMEditorGUI.Before(to, "-");
            if (min.propertyType == SerializedPropertyType.Integer)
            {
                SMEditorGUI.Whole(from, min, least, tooltip);
                SMEditorGUI.Whole(to, max, least, tooltip);
                if (max.intValue < min.intValue && GUIUtility.keyboardControl == 0)
                    max.intValue = min.intValue;
            }
            else
            {
                SMEditorGUI.Number(from, min, tooltip);
                SMEditorGUI.Number(to, max, tooltip);
            }
            if (note != null)
                GUI.Label(row.rest, note, SMEditorGUI.MutedLine);
        }

        // ------------------------------------------------------------------ zone styles

        private static readonly string[] zoneNames = { "Built Rooms", "Caves", "Ruins" };
        private static readonly string[] zoneTips = { "Rooms and corridors of masonry.", "Natural caves and tunnels.", "Broken masonry where rooms and caves meet." };

        /// <summary>Built rooms, caves, ruins: things to tick. (Nothing ticked means all of them.)</summary>
        public static void Zones(SerializedProperty mask, string label = "In")
        {
            Rect all = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label));
            int now = mask.intValue == 0 ? (int)ZoneMask.All : mask.intValue;
            for (int i = 0; i < 3; i++)
            {
                GUIStyle style = i == 0 ? EditorStyles.miniButtonLeft : i == 1 ? EditorStyles.miniButtonMid : EditorStyles.miniButtonRight;
                bool on = (now & (1 << i)) != 0;
                float from = i == 0 ? 0f : i == 1 ? 0.4f : 0.7f;
                if (GUI.Toggle(new Rect(all.x + all.width * from, all.y, all.width * (i == 0 ? 0.4f : 0.3f), all.height), on, SMEditorGUI.Text(zoneNames[i], zoneTips[i]), style) == on)
                    continue;
                int next = now ^ (1 << i);
                mask.intValue = next == 0 ? 1 << i : next;
            }
        }

        // ------------------------------------------------------------------ numbers in words

        /// <summary>A slider for a chance or a share, in percent.</summary>
        public static void Chance(SerializedProperty p, string label, string tooltip = null, float most = 1f)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            GUI.Label(row.Right(13f, 1f), "%", SMEditorGUI.MutedLine);
            EditorGUI.BeginChangeCheck();
            float v = EditorGUI.Slider(row.rest, SMEditorGUI.Text(label, tooltip ?? SMEditorGUI.TooltipOf(p)), Mathf.Round(p.floatValue * 1000f) / 10f, 0f, most * 100f);
            if (EditorGUI.EndChangeCheck())
                p.floatValue = (v < 5f ? Mathf.Round(v * 10f) / 10f : Mathf.Round(v)) / 100f;
        }

        /// <summary>A slider between two numbers, with their unit behind it.</summary>
        public static void Slider(SerializedProperty p, string label, float from, float to, string unit = null, string tooltip = null)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (unit != null)
                GUI.Label(row.Right(SMEditorGUI.MutedLine.CalcSize(SMEditorGUI.Text(unit)).x + 1f, 1f), unit, SMEditorGUI.MutedLine);
            GUIContent text = SMEditorGUI.Text(label, tooltip ?? SMEditorGUI.TooltipOf(p));
            EditorGUI.BeginChangeCheck();
            if (p.propertyType == SerializedPropertyType.Integer)
            {
                int v = EditorGUI.IntSlider(row.rest, text, p.intValue, Mathf.RoundToInt(from), Mathf.RoundToInt(to));
                if (EditorGUI.EndChangeCheck())
                    p.intValue = v;
                return;
            }
            float f = EditorGUI.Slider(row.rest, text, p.floatValue, from, to);
            if (EditorGUI.EndChangeCheck())
                p.floatValue = Mathf.Round(f * 100f) / 100f;
        }

        /// <summary>A switch.</summary>
        public static void Toggle(SerializedProperty p, string label, string tooltip = null)
        {
            EditorGUI.BeginChangeCheck();
            bool on = EditorGUI.Toggle(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, tooltip ?? SMEditorGUI.TooltipOf(p)), p.boolValue);
            if (EditorGUI.EndChangeCheck())
                p.boolValue = on;
        }

        /// <summary>
        /// A choice in words of one's own (one for each value of an enum, in its order), with what the chosen one means below.
        /// Gives back which one it is.
        /// </summary>
        public static int Choice(SerializedProperty p, string label, string[] names, string[] means = null, string tooltip = null)
        {
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, tooltip ?? SMEditorGUI.TooltipOf(p)));
            int at = Mathf.Clamp(p.enumValueIndex, 0, names.Length - 1), now = EditorGUI.Popup(r, at, names);
            if (now != at)
                p.enumValueIndex = now;
            if (means != null && !string.IsNullOrEmpty(means[at]))
                SMEditorGUI.Explain(means[at]);
            return at;
        }

        /// <summary>From how many to how many of something, both numbers that are not below 0 ("20 - 45 seconds").</summary>
        public static Vector2 FromTo(string label, Vector2 v, string unit, string tooltip = null)
        {
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, tooltip)));
            float x = Mathf.Max(0f, EditorGUI.FloatField(row.Left(42f, 12f), v.x));
            Rect to = row.Left(42f, 6f);
            SMEditorGUI.Before(to, "-");
            float y = EditorGUI.FloatField(to, v.y);
            GUI.Label(row.rest, SMEditorGUI.Text(unit, tooltip), SMEditorGUI.MutedLine);
            // (The one that was changed takes the other one along.)
            return x > y ? (x != v.x ? new Vector2(x, x) : new Vector2(Mathf.Max(0f, y), Mathf.Max(0f, y))) : new Vector2(x, y);
        }

        /// <summary>A line of text.</summary>
        public static void Words(SerializedProperty p, string label, string tooltip = null)
        {
            EditorGUI.BeginChangeCheck();
            string v = EditorGUI.TextField(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, tooltip ?? SMEditorGUI.TooltipOf(p)), p.stringValue);
            if (EditorGUI.EndChangeCheck())
                p.stringValue = v;
        }

        /// <summary>A number with its unit behind it ("3 m").</summary>
        public static void Number(SerializedProperty p, string label, string unit, string tooltip = null, float least = 0f)
        {
            tooltip ??= SMEditorGUI.TooltipOf(p);
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, tooltip)));
            if (p.propertyType == SerializedPropertyType.Integer)
                SMEditorGUI.Whole(row.Left(46f, 8f), p, Mathf.RoundToInt(least), tooltip);
            else
            {
                float before = p.floatValue;
                SMEditorGUI.Number(row.Left(46f, 8f), p, tooltip);
                if (!Mathf.Approximately(before, p.floatValue) && p.floatValue < least)
                    p.floatValue = least;
            }
            GUI.Label(row.rest, unit, SMEditorGUI.MutedLine);
        }

        /// <summary>A number or a range of cells, and how many metres that is.</summary>
        public static void Cells(SerializedProperty p, string label, float cell, string tooltip = null)
        {
            if (p.propertyType == SerializedPropertyType.Integer || p.propertyType == SerializedPropertyType.Float)
            {
                float n = p.propertyType == SerializedPropertyType.Integer ? p.intValue : p.floatValue;
                Number(p, label, $"{Cells()}{n * cell:0.#} m", tooltip);
                return;
            }
            SerializedProperty min = p.FindPropertyRelative("min"), max = p.FindPropertyRelative("max");
            float a = min.propertyType == SerializedPropertyType.Integer ? min.intValue : min.floatValue, b = max.propertyType == SerializedPropertyType.Integer ? max.intValue : max.floatValue;
            Range(p, label, tooltip ?? SMEditorGUI.TooltipOf(p), Cells() + (a == b ? $"{a * cell:0.#} m" : $"{a * cell:0.#}-{b * cell:0.#} m"));
        }

        /// <summary>What stands before the metres a number of cells comes to.</summary>
        private static string Cells() => SMEditorGUI.Width > 340f ? "cells = " : "= ";

        /// <summary>From where to where between 0 and 1, with words for what that means at the right.</summary>
        public static void Between(SerializedProperty range, string label, string tooltip, Func<float, float, string> words, float wordsWidth = 90f)
        {
            SerializedProperty min = range.FindPropertyRelative("min"), max = range.FindPropertyRelative("max");
            float a = min.floatValue, b = max.floatValue;
            Rect r = EditorGUILayout.GetControlRect();
            var row = new SMEditorGUI.Row(r);
            Rect said = row.Right(Mathf.Clamp(r.width * 0.24f, 62f, wordsWidth));
            EditorGUI.BeginChangeCheck();
            EditorGUI.MinMaxSlider(row.rest, SMEditorGUI.Text(label, tooltip ?? SMEditorGUI.TooltipOf(range)), ref a, ref b, 0f, 1f);
            if (EditorGUI.EndChangeCheck())
            {
                min.floatValue = Mathf.Round(a * 20f) / 20f;
                max.floatValue = Mathf.Round(b * 20f) / 20f;
            }
            string what = words(a, b);
            GUI.Label(said, SMEditorGUI.Text(what, what), SMEditorGUI.MutedLine);
        }

        /// <summary>
        /// One of several things of which one is picked by their weights: its picture, its name, what it is, its share and its
        /// weight. Returns whether the line was clicked.
        /// </summary>
        public static bool Weight(SerializedProperty weight, float sum, string name, string meaning, Texture picture, int line, bool chosen = false, float height = 34f, Color? color = null, string tooltip = null)
        {
            Rect r = EditorGUILayout.GetControlRect(false, height);
            float now = Mathf.Max(0f, weight.floatValue);
            SMEditorGUI.Paint(r, chosen ? SMEditorGUI.SelectedColor : line % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
            var row = new SMEditorGUI.Row(r);
            if (picture != null || height > 34f)
                PropPictures.Draw(SMEditorGUI.Middle(row.Left(height - 2f, 7f), height - 2f), picture);
            else
                row.Left(2f, 2f);
            row.Right(2f, 0f);
            Rect number = row.Right(38f, 6f), bar = row.Right(row.rest.width > 260f ? 74f : 46f, 6f);
            Color before = GUI.color;
            if (now <= 0f)
                GUI.color = new Color(before.r, before.g, before.b, before.a * 0.55f);
            // (What it is goes on two lines where there is no space beside it, but below.)
            bool two = height >= 46f && SMEditorGUI.MutedLine.CalcSize(SMEditorGUI.Text(meaning)).x > row.rest.width;
            float middle = r.y + height * 0.5f - (two ? 7f : 0f);
            GUI.Label(new Rect(row.rest.x, middle - 16f, row.rest.width, 17f), name, SMEditorGUI.RowName);
            GUI.Label(new Rect(row.rest.x, middle, row.rest.width, two ? 28f : 15f), SMEditorGUI.Text(meaning, tooltip ?? meaning), two ? SMEditorGUI.Muted : SMEditorGUI.MutedLine);
            GUI.color = before;
            SMEditorGUI.Bar(SMEditorGUI.Middle(bar, 15f), sum > 0f ? now / sum : 0f, now > 0f && sum > 0f ? SMEditorGUI.Percent(now / sum) : "never", color, "How often it is picked.");
            SMEditorGUI.Number(number, weight, "How often, compared with the others. 0 = never.");
            Event e = Event.current;
            if (e.type != EventType.MouseDown || e.button != 0 || !r.Contains(e.mousePosition) || number.Contains(e.mousePosition))
                return false;
            GUI.FocusControl(null);
            e.Use();
            return true;
        }
    }

    /// <summary>A tiny window that asks for one word.</summary>
    internal sealed class TextPopup : PopupWindowContent
    {
        private readonly string question;
        private readonly Action<string> done;
        private string text;
        private bool begun;

        public static void Open(Rect under, string question, Action<string> done, string text = "") => PopupWindow.Show(under, new TextPopup(question, done, text));

        private TextPopup(string question, Action<string> done, string text)
        {
            this.question = question;
            this.done = done;
            this.text = text;
        }

        public override Vector2 GetWindowSize() => new Vector2(270f, 70f);

        public override void OnGUI(Rect rect)
        {
            Event e = Event.current;
            bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
                editorWindow.Close();
            GUI.Label(new Rect(8f, 6f, rect.width - 16f, 16f), question, SMEditorGUI.MutedLine);
            GUI.SetNextControlName("TextPopup");
            text = EditorGUI.TextField(new Rect(8f, 24f, rect.width - 16f, 18f), text);
            if (!begun)
            {
                begun = true;
                EditorGUI.FocusTextInControl("TextPopup");
            }
            if (!GUI.Button(new Rect(rect.width - 68f, 46f, 60f, 18f), "OK") && !enter)
                return;
            editorWindow.Close();
            if (!string.IsNullOrWhiteSpace(text))
                done(text.Trim());
        }
    }
}
#endif
