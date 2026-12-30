#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// A <see cref="DungeonProfile"/> as others show it that lead to it (a manager, a portal): a field that opens it in the Dungeon
    /// Studio or makes a new one, a picture, what it is like in a line, and whether something is wrong with it.
    /// </summary>
    internal static class DungeonCard
    {
        private struct Facts
        {
            public double until;
            public DungeonType kind;
            public string about, wrong;
        }

        private static readonly Dictionary<DungeonProfile, Facts> known = new Dictionary<DungeonProfile, Facts>();

        /// <summary>
        /// The field, with Open or New beside it. What changes later (a kind was chosen in a menu) is written into the property
        /// itself.
        /// </summary>
        public static void Field(SerializedProperty property, string label, string tooltip = null)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            var profile = property.objectReferenceValue as DungeonProfile;
            Rect button = SMEditorGUI.Middle(row.Right(46f));
            EditorGUI.ObjectField(row.rest, property, SMEditorGUI.Text(label, tooltip ?? SMEditorGUI.TooltipOf(property)));
            if (profile == null)
            {
                if (GUI.Button(button, SMEditorGUI.Text("New", "Asks what kind of dungeon it should be, makes it and puts it here."), EditorStyles.miniButton))
                    NewMenu(button, Into(property));
            }
            else if (GUI.Button(button, SMEditorGUI.Text("Open", "Opens it in the Dungeon Studio: its floors, rooms, props, chests, mobs and look."), EditorStyles.miniButton))
                DungeonStudioWindow.Open(profile);
        }

        /// <summary>Puts a dungeon into a property after the event is over.</summary>
        private static Action<DungeonProfile> Into(SerializedProperty property)
        {
            SerializedObject so = property.serializedObject;
            string path = property.propertyPath;
            return made =>
            {
                so.Update();
                SerializedProperty p = so.FindProperty(path);
                if (p == null)
                    return;
                p.objectReferenceValue = made;
                so.ApplyModifiedProperties();
            };
        }

        /// <summary>Asks which kind of dungeon to make, and hands it over.</summary>
        public static void NewMenu(Rect under, Action<DungeonProfile> made)
        {
            var menu = new GenericMenu();
            foreach (DungeonType t in DungeonWords.Types)
            {
                DungeonType kind = t;
                menu.AddItem(new GUIContent(DungeonWords.Of(kind)), false, () =>
                {
                    DungeonProfile p = DungeonSetupMenu.CreateProfile(kind);
                    if (p != null)
                        made(p);
                });
            }
            menu.DropDown(under);
        }

        /// <summary>What the dungeon is like: a picture, its kind, floors and rooms, and what is wrong with it.</summary>
        public static void Draw(DungeonProfile profile, float side = 44f)
        {
            Facts f = Of(profile);
            Rect r = EditorGUILayout.GetControlRect(false, side);
            DrawIn(r, profile, f, DungeonWords.Of(f.kind));
        }

        /// <summary>The same in a rectangle, with a name of one's own.</summary>
        public static void Draw(Rect r, DungeonProfile profile, string name) => DrawIn(r, profile, Of(profile), name);

        private static void DrawIn(Rect r, DungeonProfile profile, Facts f, string name)
        {
            float side = r.height;
            PropPictures.Draw(new Rect(r.x, r.y, side, side), PropPictures.Of(DungeonWords.SignOf(f.kind), 0, PropLook.Of(f.kind, profile.theme)));
            var words = new Rect(r.x + side + 7f, r.y + (side - 32f) * 0.5f, r.width - side - 7f, 17f);
            GUI.Label(words, SMEditorGUI.Text(name, DungeonTypes.Describe(f.kind)), EditorStyles.boldLabel);
            words.y += 16f;
            if (f.wrong == null)
            {
                GUI.Label(words, SMEditorGUI.Text(f.about, f.about), SMEditorGUI.MutedLine);
                return;
            }
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(new Rect(words.x, words.y + 1f, 14f, 14f), SMEditorGUI.UnityIcon("console.warnicon.sml"), ScaleMode.ScaleToFit);
            words.xMin += 17f;
            GUI.Label(words, SMEditorGUI.Text(f.wrong.Split('\n').Length == 1 ? f.wrong : $"{f.wrong.Split('\n').Length} things to look at", f.wrong + "\n\n(Open it to put it right.)"), SMEditorGUI.MutedLine);
        }

        private static Facts Of(DungeonProfile p)
        {
            bool have = known.TryGetValue(p, out Facts f);
            if (have && (Event.current.type != EventType.Layout || EditorApplication.timeSinceStartup < f.until))
                return f;
            if (known.Count > 64)
                known.Clear();
            int rooms = p.roles != null ? p.roles.Count(r => r != null && r.enabled && r.maxTotal != 0) : 0;
            f.until = EditorApplication.timeSinceStartup + 1.5;
            f.kind = DungeonTypes.Of(p);
            f.about = $"{Range(p.floorCount)}, {rooms} kind{(rooms == 1 ? "" : "s")} of special rooms";
            f.wrong = string.Join("\n", DungeonCheck.Of(p, null).Where(c => c.Type != MessageType.Info).Select(c => c.Text));
            if (f.wrong.Length == 0)
                f.wrong = null;
            known[p] = f;
            return f;
        }

        public static string Range(Vector2Int floors) => floors.x == floors.y ? $"{floors.x} floor{(floors.x == 1 ? "" : "s")}" : $"{floors.x}-{floors.y} floors";
    }

    /// <summary>
    /// The dungeons something leads to (a portal, a cave entrance), as a list of cards to add to, to drop on and to take out of. They
    /// are kept in two fields: the only one, and a list that is filled when there are several and each place gets one of them.
    /// </summary>
    internal sealed class DungeonsBehind
    {
        private const float Side = 44f;

        private readonly SerializedObject of;
        private readonly string one, several;
        private readonly Predicate<DungeonProfile> takes;
        private readonly Action changed;
        private List<DungeonProfile> list = new List<DungeonProfile>();

        /// <param name="one">The field for the only one.</param>
        /// <param name="several">The list for several.</param>
        /// <param name="takes">Which dungeons may be behind it (null = any).</param>
        /// <param name="changed">Told after the list was changed.</param>
        public DungeonsBehind(SerializedObject of, string one, string several, Predicate<DungeonProfile> takes = null, Action changed = null)
        {
            this.of = of;
            this.one = one;
            this.several = several;
            this.takes = takes;
            this.changed = changed;
        }

        public int Count => list.Count;
        public IReadOnlyList<DungeonProfile> All => list;
        public DungeonProfile First => list.Count > 0 ? list[0] : null;

        /// <summary>Looks what there is (once for each pass: while things are laid out).</summary>
        public void Read()
        {
            var now = new List<DungeonProfile>();
            SerializedProperty all = of.FindProperty(several);
            for (int i = 0; i < all.arraySize; i++)
                if (all.GetArrayElementAtIndex(i).objectReferenceValue is DungeonProfile p && p != null)
                    now.Add(p);
            if (now.Count == 0 && of.FindProperty(one).objectReferenceValue is DungeonProfile only && only != null)
                now.Add(only);
            list = now;
        }

        private void Write(List<DungeonProfile> to)
        {
            of.Update();
            of.FindProperty(one).objectReferenceValue = to.Count > 0 ? to[0] : null;
            SerializedProperty all = of.FindProperty(several);
            all.arraySize = to.Count > 1 ? to.Count : 0;
            for (int i = 0; i < all.arraySize; i++)
                all.GetArrayElementAtIndex(i).objectReferenceValue = to[i];
            of.ApplyModifiedProperties();
            changed?.Invoke();
        }

        public void Add(params DungeonProfile[] more)
        {
            Read();
            Write(list.Concat(more.Where(p => p != null && !list.Contains(p))).ToList());
        }

        private void TakeOut(DungeonProfile p)
        {
            Read();
            Write(list.Where(b => b != p).ToList());
        }

        /// <summary>A card for each. What is pressed is done <paramref name="later"/>, when the fields of this pass are drawn.</summary>
        public void DrawCards(ref Action later)
        {
            for (int i = 0; i < list.Count; i++)
            {
                DungeonProfile p = list[i];
                Rect r = EditorGUILayout.GetControlRect(false, Side);
                if (i % 2 == 0)
                    SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
                var row = new SMEditorGUI.Row(r);
                if (GUI.Button(SMEditorGUI.Middle(row.Right(18f, 2f)), SMEditorGUI.Text("×", "Not behind it any more. (The dungeon itself stays.)"), SMEditorGUI.Cross))
                    later += () => TakeOut(p);
                if (GUI.Button(SMEditorGUI.Middle(row.Right(46f)), SMEditorGUI.Text("Open", "Opens it in the Dungeon Studio."), EditorStyles.miniButton))
                    later += () => DungeonStudioWindow.Open(p);
                DungeonCard.Draw(row.rest, p, p.name);
            }
        }

        /// <summary>
        /// The button for another one and the place to drop them on. <paramref name="makeNew"/> puts the items that make a new one
        /// at the end of the button's menu.
        /// </summary>
        public void DrawAdd(ref Action later, string dropHere, Action<GenericMenu> makeNew)
        {
            var buttons = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 26f));
            Rect add = SMEditorGUI.Middle(buttons.Right(96f, 6f), 20f);
            if (GUI.Button(add, SMEditorGUI.Text(list.Count == 0 ? "Choose One" : "+ Another", "One of the project's, or a new one.")))
                Menu(add, makeNew);
            List<DungeonProfile> dropped = SMEditorGUI.Dropped<DungeonProfile>(buttons.rest, p => takes == null || takes(p));
            GUI.Label(buttons.rest, dropHere, SMEditorGUI.DropStyle);
            if (dropped != null)
                later += () => Add(dropped.ToArray());
        }

        private void Menu(Rect under, Action<GenericMenu> makeNew)
        {
            var menu = new GenericMenu();
            foreach (DungeonProfile p in SMEditorGUI.All<DungeonProfile>())
            {
                if (takes != null && !takes(p))
                    continue;
                DungeonProfile it = p;
                bool on = list.Contains(it);
                menu.AddItem(new GUIContent(it.name.Replace('/', '-')), on, () =>
                {
                    if (on)
                        TakeOut(it);
                    else
                        Add(it);
                });
            }
            if (menu.GetItemCount() > 0)
                menu.AddSeparator("");
            makeNew(menu);
            menu.DropDown(under);
        }
    }

    /// <summary>Which one of its dungeons a profile makes: the seed, size, difficulty and floors, as rows that say what they come to.</summary>
    internal static class RequestFields
    {
        private static readonly string[] sizes = { "Small", "Medium", "Large", "Huge" };

        /// <summary>The seed. <paramref name="none"/>: what it means that there is none (0).</summary>
        public static void Seed(SerializedProperty p, string none)
        {
            string tip = SMEditorGUI.TooltipOf(p);
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Seed", tip)));
            SMEditorGUI.Whole(row.Left(Mathf.Min(84f, row.rest.width - 40f)), p, int.MinValue, tip);
            if (GUI.Button(row.Left(34f, 6f), SMEditorGUI.Text("New", "Any other seed: the same dungeon every time, until you take another one."), EditorStyles.miniButton))
            {
                GUIUtility.keyboardControl = 0;
                p.intValue = UnityEngine.Random.Range(1, 1000000);
            }
            if (p.intValue != 0 && row.rest.width > 56f && GUI.Button(row.Left(20f, 6f), SMEditorGUI.Text("×", $"0: {none}."), SMEditorGUI.Cross))
            {
                GUIUtility.keyboardControl = 0;
                p.intValue = 0;
            }
            string means = p.intValue == 0 ? none : "always this one";
            GUI.Label(row.rest, SMEditorGUI.Text(means, means), SMEditorGUI.MutedLine);
        }

        /// <summary>How large, and what that comes to in the dungeon (null = not known which).</summary>
        public static void Size(SerializedProperty p, DungeonProfile of)
        {
            string tip = SMEditorGUI.TooltipOf(p);
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Size", tip)));
            p.enumValueIndex = EditorGUI.Popup(row.Left(74f, 8f), Mathf.Clamp(p.enumValueIndex, 0, sizes.Length - 1), sizes);
            string means = of != null ? SizeOf(of, (SizeClass)p.enumValueIndex) : "";
            GUI.Label(row.rest, SMEditorGUI.Text(means, means), SMEditorGUI.MutedLine);
        }

        /// <summary>What a size comes to in a dungeon: "2-4 floors, 96 x 96 m".</summary>
        public static string SizeOf(DungeonProfile of, SizeClass size)
        {
            SizeClassSettings s = of.GetSize(size);
            if (s == null)
                return "";
            return $"{DungeonCard.Range(s.floorCount.y > 0 ? s.floorCount : of.floorCount)}, {s.floorCells.x * of.cellSize:0} × {s.floorCells.y * of.cellSize:0} m";
        }

        /// <summary>How hard: 1 is normal.</summary>
        public static void Difficulty(SerializedProperty p, string label = "Difficulty")
        {
            float d = p.floatValue;
            DungeonFields.Slider(p, label, 0.25f, 3f, d < 0.8f ? "easy" : d < 1.25f ? "normal" : d < 1.8f ? "hard" : "very hard");
        }

        /// <summary>How many floors, when it is not left to the dungeon (0).</summary>
        public static void Floors(SerializedProperty p, DungeonProfile of, SizeClass size)
        {
            string tip = SMEditorGUI.TooltipOf(p);
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Floors", tip)));
            SMEditorGUI.Whole(row.Left(40f, 8f), p, 0, tip);
            SizeClassSettings s = of != null ? of.GetSize(size) : null;
            string means = p.intValue > 0 ? "always" : of == null ? "0 = as it says" : $"0 = {DungeonCard.Range(s != null && s.floorCount.y > 0 ? s.floorCount : of.floorCount)}";
            GUI.Label(row.rest, SMEditorGUI.Text(means, tip), SMEditorGUI.MutedLine);
        }

        private static string[] layouts;

        /// <summary>One layout for every floor, or those of the dungeon.</summary>
        public static void Layout(SerializedProperty only, SerializedProperty style)
        {
            layouts ??= new[] { "As The Dungeon Says" }.Concat(DungeonWords.Styles.Select(DungeonWords.Of)).ToArray();
            string tip = SMEditorGUI.TooltipOf(only);
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Layout", tip));
            int at = only.boolValue ? Array.IndexOf(DungeonWords.Styles, (FloorStyle)style.enumValueIndex) + 1 : 0, now = EditorGUI.Popup(r, at, layouts);
            if (now == at)
                return;
            only.boolValue = now > 0;
            if (now > 0)
                style.enumValueIndex = (int)DungeonWords.Styles[now - 1];
        }
    }
}
#endif
