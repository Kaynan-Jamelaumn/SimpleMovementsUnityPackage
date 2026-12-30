#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// Everything that stands, lies and hangs in a dungeon as one list with pictures: the entries of a prop table and what the
    /// dungeon adds by itself (built-in props for rooms the table has nothing for, the props of its theme). Each can be switched
    /// off, changed or given a prefab; what is chosen is shown large, with its settings in plain words. Used by the inspector of
    /// a <see cref="DungeonPropTable"/> and by the Dungeon Studio.
    /// </summary>
    public sealed partial class DungeonPropBrowser : IDisposable
    {
        private const float RowHeight = 44f;

        private enum From
        {
            Table,
            BuiltIn,
            Theme,
            /// <summary>Built in, but not used: the table has others for these rooms.</summary>
            LeftOut,
        }

        /// <summary>One prop of the list.</summary>
        private sealed class Line
        {
            public From from;
            /// <summary>Its place in the table, or in the list of those that come by themselves.</summary>
            public int index;
            public string name;
            /// <summary>Belongs in this kind of dungeon.</summary>
            public bool here = true;
            /// <summary>How well it fits the room that is asked for (0 = not at all).</summary>
            public int fits = 1;
            public bool Used => from != From.LeftOut;
        }

        private readonly Action repaint;
        private readonly SMListView list = new SMListView(RowHeight);
        private readonly SearchField field = new SearchField();
        private readonly PropTurntable turntable = new PropTurntable();
        private readonly List<Line> lines = new List<Line>(), shown = new List<Line>();

        private DungeonPropTable table;
        private DungeonProfile profile;
        private SerializedObject own, others;
        /// <summary>What comes by itself (and after that what is left out), as a table that is never saved: so it is drawn like one.</summary>
        private DungeonPropTable otherTable;
        /// <summary>How many of <see cref="otherTable"/> come by themselves.</summary>
        private int coming;
        private bool dirty = true;
        private int seenEdits = -1, seenProfile = -1;

        private string search = "";
        private int room, show;
        private From chosenFrom;
        private string chosenName;
        private int chosenIndex = -1, version;
        private Vector2 detailsScroll;

        /// <summary>Built-in props that no longer come by themselves since the last change.</summary>
        private readonly List<PropEntry> gone = new List<PropEntry>();
        private bool keepAll;

        /// <summary>How many of each a dungeon got when it was last counted (null = not counted).</summary>
        private Dictionary<string, float> counts;
        private string countNote;

        /// <param name="repaint">Draws the window or inspector it is in again.</param>
        public DungeonPropBrowser(Action repaint)
        {
            this.repaint = repaint;
            PropPictures.Made += repaint;
        }

        public void Dispose()
        {
            PropPictures.Made -= repaint;
            turntable.Dispose();
            if (otherTable != null)
                Object.DestroyImmediate(otherTable);
        }

        // ------------------------------------------------------------------ what is shown

        private static int kindForTables = (int)DungeonType.Classic;

        private DungeonType Kind => profile != null ? DungeonTypes.Of(profile) : (DungeonType)kindForTables;
        private DungeonTheme Theme => profile != null ? profile.theme : null;
        private PropLook Look => PropLook.Of(Kind, Theme);

        /// <summary>Shows the props of a profile (with <paramref name="of"/> null: its table), or a table by itself.</summary>
        public void Set(DungeonProfile profile, DungeonPropTable of = null)
        {
            DungeonPropTable t = of != null ? of : profile != null && profile.population != null ? profile.population.props : null;
            if (profile == this.profile && t == table && (own == null || own.targetObject != null))
                return;
            this.profile = profile;
            table = t;
            own = t != null ? new SerializedObject(t) : null;
            gone.Clear();
            counts = null;
            dirty = true;
        }

        private PropEntry EntryOf(Line l)
        {
            List<PropEntry> all = l == null ? null : l.from == From.Table ? table != null ? table.entries : null : otherTable != null ? otherTable.entries : null;
            return all != null && l.index < all.Count ? all[l.index] : null;
        }

        private PopulationSettings Population => profile != null ? profile.population : null;

        /// <summary>Reads the list again when something was changed, here or anywhere else.</summary>
        private void Refresh()
        {
            // (Only between two passes: what a pass shows must stay as it was laid out.)
            if (Event.current.type != EventType.Layout && otherTable != null)
                return;
            int edits = table != null ? EditorUtility.GetDirtyCount(table) : 0, profileEdits = profile != null ? EditorUtility.GetDirtyCount(profile) : 0;
            if (!dirty && edits == seenEdits && profileEdits == seenProfile && otherTable != null)
                return;
            bool sameTable = !dirty || seenEdits >= 0;
            dirty = false;
            seenEdits = edits;
            seenProfile = profileEdits;

            List<PropEntry> before = otherTable != null && sameTable ? otherTable.entries.Take(coming).ToList() : null;
            List();
            if (before == null || table == null)
                return;
            // Built-in props come for rooms the table has nothing for: one new thing for the library, and its shelves are gone.
            for (int turn = 0; turn < 6; turn++)
            {
                var have = new HashSet<string>(table.entries.Where(e => e != null).Select(e => e.name).Concat(otherTable.entries.Take(coming).Select(e => e.name)), StringComparer.OrdinalIgnoreCase);
                gone.RemoveAll(e => have.Contains(e.name));
                gone.AddRange(before.Where(e => !have.Contains(e.name) && !gone.Exists(g => g.name == e.name)));
                if (!keepAll || gone.Count == 0)
                    break;
                KeepThem();
                List();
            }
            keepAll = false;
        }

        private void KeepThem()
        {
            SMEditorGUI.Change(table, "Keep built-in props", () => table.entries.AddRange(gone));
            gone.Clear();
            seenEdits = EditorUtility.GetDirtyCount(table);
        }

        /// <summary>Makes the list: the table's entries, then what comes by itself, then the built-in props that are left out.</summary>
        private void List()
        {
            lines.Clear();
            if (otherTable == null)
            {
                otherTable = ScriptableObject.CreateInstance<DungeonPropTable>();
                otherTable.hideFlags = HideFlags.HideAndDontSave;
            }
            otherTable.entries.Clear();
            DungeonType kind = Kind;
            if (table != null)
                for (int i = 0; i < table.entries.Count; i++)
                    if (table.entries[i] != null)
                        lines.Add(new Line { from = From.Table, index = i, name = table.entries[i].name, here = table.entries[i].types.Allows(kind) });

            PopulationSettings population = Population ?? new PopulationSettings { props = table };
            foreach (PropInfo p in CompiledProfile.PropsOf(population, Theme, kind, false))
            {
                if (p.Entry >= 0)
                    continue;
                lines.Add(new Line { from = p.Dressing ? From.Theme : From.BuiltIn, index = otherTable.entries.Count, name = p.Name });
                otherTable.entries.Add(DungeonSetupMenu.ToEntry(p, kind));
            }
            coming = otherTable.entries.Count;
            if (table != null)
            {
                var have = new HashSet<string>(lines.Select(l => l.name ?? ""), StringComparer.OrdinalIgnoreCase);
                foreach (PropInfo p in DungeonDefaults.Props(Theme))
                    if (have.Add(p.Name))
                    {
                        lines.Add(new Line { from = From.LeftOut, index = otherTable.entries.Count, name = p.Name });
                        otherTable.entries.Add(DungeonSetupMenu.ToEntry(p));
                    }
            }
            // Everything keeps its place when it is taken into the table: what is known by name in the order of the built-in lists,
            // new things before it.
            Dictionary<string, int> places = Places();
            Order(lines, l => places.TryGetValue(l.name ?? "", out int at) ? at : -1);
            others = new SerializedObject(otherTable);
            own?.Update();
            Filter();
        }

        private static Dictionary<string, int> knownPlaces;

        private static Dictionary<string, int> Places()
        {
            if (knownPlaces != null)
                return knownPlaces;
            var places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (PropInfo p in DungeonDefaults.Props(null).Concat(DungeonThemeProps.All()))
                if (!places.ContainsKey(p.Name))
                    places[p.Name] = places.Count;
            return knownPlaces = places;
        }

        // ------------------------------------------------------------------ search and filters

        private static readonly string[] showNames = { "All", "Only Yours", "Comes By Itself", "Not Used", "With Your Prefabs", "Lights", "Traps" };
        private static string[] roomNames;
        private static List<(int role, string tag, int special)> roomValues;

        private const int Corridors = 1, Caves = 2, OnTables = 3;

        private static void LoadRooms()
        {
            if (roomNames != null)
                return;
            var names = new List<string>();
            roomValues = new List<(int, string, int)>();
            void Add(string name, int role, string tag, int special = 0)
            {
                names.Add(name);
                roomValues.Add((role, tag, special));
            }
            Add("Every Place", -1, null);
            Add("Corridors And Tunnels", -1, null, Corridors);
            Add("Caves", -1, null, Caves);
            Add("On Tables", -1, null, OnTables);
            Add("Plain Halls", (int)AreaRole.None, "");
            foreach ((string group, string[] tags) in DungeonWords.Tags)
                foreach (string t in tags)
                    Add($"{group}/{DungeonWords.OfTag(t)}", (int)AreaRole.None, t);
            foreach ((string group, AreaRole[] roles) in DungeonWords.Roles)
                foreach (AreaRole r in roles)
                    Add($"{group}/{DungeonWords.Of(r)}", (int)r, "");
            roomNames = names.ToArray();
        }

        /// <summary>Shows the props of a room with this role and tag: those made for it first.</summary>
        public void ShowRoom(AreaRole role, string tag)
        {
            LoadRooms();
            tag ??= "";
            int at = roomValues.FindIndex(r => r.special == 0 && r.role == (int)role && r.tag == (role == AreaRole.None ? tag : ""));
            show = 0;
            room = Mathf.Max(0, at);
            // (A room of one's own is known by its tag only.)
            search = at < 0 || role == AreaRole.Custom ? tag : "";
            list.scroll = Vector2.zero;
            if (otherTable != null)
                Filter();
            repaint();
        }

        private void Filter()
        {
            LoadRooms();
            shown.Clear();
            string[] words = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            (int role, string tag, int special) = roomValues[Mathf.Clamp(room, 0, roomValues.Count - 1)];
            foreach (Line l in lines)
            {
                PropEntry e = EntryOf(l);
                if (e == null || !Shows(l, e))
                    continue;
                l.fits = room == 0 ? 1 : Fits(e, role, tag, special);
                if (l.fits > 0 && (words.Length == 0 || Says(l, e, words)))
                    shown.Add(l);
            }
            if (words.Length > 0)
                Order(shown, l => NameSays(l.name ?? "", words));
            if (room != 0)
                Order(shown, l => -l.fits);
        }

        /// <summary>How well a name fits what is searched: 0 = that is its name, 1 = it begins with it, 2 = it has the words, 3 = no.</summary>
        private int NameSays(string name, string[] words)
        {
            string asked = search.Trim();
            if (name.StartsWith(asked, StringComparison.OrdinalIgnoreCase))
                return name.Length == asked.Length ? 0 : 1;
            return Array.TrueForAll(words, w => name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) ? 2 : 3;
        }

        private static void Order(List<Line> all, Func<Line, int> by)
        {
            List<Line> sorted = all.OrderBy(by).ToList();   // (stable)
            all.Clear();
            all.AddRange(sorted);
        }

        private bool Shows(Line l, PropEntry e) => show switch
        {
            1 => l.from == From.Table,
            2 => l.from == From.BuiltIn || l.from == From.Theme,
            3 => e.chance <= 0f || !l.Used,
            4 => PropPictures.PrefabOf(e.prefab, e.variants) != null,
            5 => e.kind == PlacementKind.Light,
            6 => e.kind == PlacementKind.Hazard,
            _ => true,
        };

        /// <summary>2 = made for this room, 1 = may be there as in any other, 0 = never.</summary>
        private static int Fits(PropEntry e, int role, string tag, int special)
        {
            bool corridor = DungeonWords.InCorridors(e.placement);
            if (special == Corridors)
                return corridor ? 2 : 0;
            if (special == OnTables)
                return e.placement == PropPlacement.OnFurniture ? 2 : 0;
            if (special == Caves)
                return e.styles == ZoneMask.Cavern ? 2 : (e.styles & ZoneMask.Cavern) != 0 || e.styles == ZoneMask.None ? 1 : 0;
            if (corridor)
                return 0;
            bool roles = e.roles != null && e.roles.Count > 0, tags = !string.IsNullOrWhiteSpace(e.areaTag);
            if (!roles && !tags)
                return 1;
            bool roleFits = !roles || e.roles.Contains((AreaRole)role), tagFits = !tags || DungeonWords.Split(e.areaTag).Contains(string.IsNullOrEmpty(tag) ? DungeonWords.PlainHall : tag);
            return (roles && tags && e.roleOrTag ? roleFits || tagFits : roleFits && tagFits) ? 2 : 0;
        }

        private static bool Says(Line l, PropEntry e, string[] words)
        {
            string model = PropModels.TryGet(e.placeholder, out PropModels.Model m) ? m.Name + " " + m.Group : "", sentence = null;
            foreach (string w in words)
            {
                bool Has(string s) => s != null && s.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!Has(l.name) && !Has(model) && !Has(sentence ??= DungeonWords.Sentence(e) + " " + DungeonWords.Rooms(e, 99)))
                    return false;
            }
            return true;
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>The list with the chosen prop under it: for an inspector.</summary>
        public void DrawStacked()
        {
            Refresh();
            DrawHead();
            float height = Mathf.Max(RowHeight * 2f, Mathf.Min(RowHeight * 9f, shown.Count * RowHeight));
            DrawList(EditorGUILayout.GetControlRect(false, height));
            DrawFoot();
            GUILayout.Space(4f);
            DrawDetails();
        }

        /// <summary>The list on the left, the chosen prop beside it: for a window.</summary>
        public void DrawSideBySide(float width, float height)
        {
            Refresh();
            float left = Mathf.Clamp(width * 0.46f, 300f, 520f);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(left)))
                using (new SMEditorGUI.Column(left - 8f))
                {
                    DrawHead();
                    DrawList(EditorGUILayout.GetControlRect(false, 60f, GUILayout.ExpandHeight(true)));
                    DrawFoot();
                }
                GUILayout.Space(6f);
                detailsScroll = EditorGUILayout.BeginScrollView(detailsScroll, GUILayout.ExpandWidth(true));
                using (new SMEditorGUI.Column(width - left - 34f))
                    DrawDetails();
                EditorGUILayout.EndScrollView();
            }
        }

        private void DrawHead()
        {
            if (profile == null)
            {
                int k = EditorGUILayout.Popup(SMEditorGUI.Text("Shown For", "The kind of dungeon to look at: what it adds to this table by itself depends on it. (Nothing is saved.)"), kindForTables, KindNames);
                if (k != kindForTables)
                {
                    kindForTables = k;
                    counts = null;
                    gone.Clear();
                    seenEdits = -1;
                    dirty = true;
                }
            }
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            bool narrow = row.rest.width < 330f;
            int s = EditorGUI.Popup(row.Right(narrow ? 74f : 104f), show, showNames);
            LoadRooms();
            int r = EditorGUI.Popup(row.Right(narrow ? 92f : 128f), room, roomNames);
            string text = field.OnGUI(row.rest, search);
            if (s != show || r != room || text != search)
            {
                show = s;
                room = r;
                search = text;
                list.scroll = Vector2.zero;
                Filter();
                if (shown.Count > 0 && !shown.Exists(IsChosen))
                    Choose(shown[0]);
            }
        }

        private static string[] kindNames;
        internal static string[] KindNames => kindNames ??= Enum.GetNames(typeof(DungeonType)).Select(ObjectNames.NicifyVariableName).ToArray();

        private static readonly int ListHint = "DungeonPropBrowser".GetHashCode();

        private void DrawList(Rect area)
        {
            SMEditorGUI.Paint(area, SMEditorGUI.GrooveColor);
            int id = GUIUtility.GetControlID(ListHint, FocusType.Keyboard, area);
            if (shown.Count == 0)
            {
                GUI.Label(area, lines.Count == 0 ? "No props: every room stays empty." : "Nothing like that. (Look at the search field and the two filters.)", SMEditorGUI.Centred);
            }
            else
            {
                int click = -1, menu = -1, toggle = -1;
                Event e = Event.current;
                list.Draw(area, shown.Count, (i, r) =>
                {
                    if (DrawRow(shown[i], i, r))
                        toggle = i;
                    if (!list.UnderMouse || !r.Contains(e.mousePosition))
                        return;
                    if (e.type == EventType.MouseDown && e.button == 0)
                        click = i;
                    else if (e.type == EventType.ContextClick)
                        menu = i;
                });
                if (toggle >= 0)
                    SwitchOn(shown[toggle], !On(shown[toggle]));
                else if (click >= 0)
                {
                    GUIUtility.keyboardControl = id;
                    Choose(shown[click]);
                    e.Use();
                }
                else if (menu >= 0)
                {
                    Choose(shown[menu]);
                    LineMenu(shown[menu]);
                    e.Use();
                }
                else if (e.type == EventType.KeyDown && GUIUtility.keyboardControl == id && (e.keyCode == KeyCode.DownArrow || e.keyCode == KeyCode.UpArrow))
                {
                    int at = Mathf.Clamp(shown.FindIndex(IsChosen) + (e.keyCode == KeyCode.DownArrow ? 1 : -1), 0, shown.Count - 1);
                    Choose(shown[at]);
                    list.Reveal(at, area.height);
                    e.Use();
                }
            }
            List<GameObject> prefabs = SMEditorGUI.Dropped<GameObject>(area, g => EditorUtility.IsPersistent(g));
            if (prefabs != null)
                DropMenu(prefabs);
        }

        private bool On(Line l) => l.Used && EntryOf(l) is PropEntry e && e.chance > 0f;

        private bool IsChosen(Line l) => l.from == chosenFrom && l.index == chosenIndex && l.name == chosenName;

        private void Choose(Line l)
        {
            if (!IsChosen(l))
                version = 0;
            chosenFrom = l.from;
            chosenIndex = l.index;
            chosenName = l.name;
            detailsScroll = Vector2.zero;
        }

        /// <summary>The chosen line (it may have moved, or been taken into the table).</summary>
        private Line Chosen()
        {
            Line l = lines.Find(IsChosen) ?? lines.Find(o => o.name == chosenName && o.from == From.Table) ?? lines.Find(o => o.name == chosenName);
            if (l == null && chosenFrom == From.Table && chosenIndex >= 0)
                l = lines.Find(o => o.from == From.Table && o.index == chosenIndex);   // renamed
            if (l == null)
                l = shown.Count > 0 ? shown[0] : null;
            if (l != null && !IsChosen(l))
            {
                chosenFrom = l.from;
                chosenIndex = l.index;
                chosenName = l.name;
            }
            return l;
        }

        private static GUIStyle ownName;
        private static GUIStyle OwnName => ownName ??= new GUIStyle(SMEditorGUI.RowName) { fontStyle = FontStyle.Bold };

        /// <summary>Draws a row; returns whether it was switched on or off.</summary>
        private bool DrawRow(Line l, int i, Rect r)
        {
            PropEntry e = EntryOf(l);
            if (e == null)
                return false;
            SMEditorGUI.Paint(r, IsChosen(l) ? SMEditorGUI.SelectedColor : i % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
            if (l.from == From.Table)
                SMEditorGUI.Paint(new Rect(r.x, r.y + 3f, 3f, r.height - 6f), SMEditorGUI.Accent);
            bool on = On(l);
            Color before = GUI.color;
            if (!on || !l.here)
                GUI.color = new Color(before.r, before.g, before.b, before.a * 0.5f);
            var row = new SMEditorGUI.Row(new Rect(r.x + 6f, r.y, r.width - 10f, r.height));
            PropPictures.Draw(SMEditorGUI.Middle(row.Left(38f, 7f), 38f), PropPictures.Of(e, Look));

            bool switched = GUI.Toggle(SMEditorGUI.Middle(row.Right(17f, 3f), 17f), on, SMEditorGUI.Text("", on ? "Switches it off: it is not placed any more." : l.Used ? "Switches it on again." : "Switches it on: puts it into the table.")) != on;
            Rect bar = SMEditorGUI.Middle(row.Right(row.rest.width > 330f ? 78f : 46f, 6f), 15f);
            if (counts != null && l.here && on)
            {
                counts.TryGetValue(l.name, out float n);
                GUI.Label(bar, SMEditorGUI.Text(n <= 0f ? "none" : $"{n:0.#}×", "How many of them a dungeon had, on average."), n <= 0f ? SMEditorGUI.Centred : CountStyle);
            }
            else
                SMEditorGUI.Bar(bar, on ? e.chance : 0f, !on ? "off" : SMEditorGUI.Percent(e.chance), SMEditorGUI.Good, ChanceMeans(e));

            string wrong = l.from == From.Table && on ? PieceFit.ProblemOf(e) : null;
            if (wrong != null)
                GUI.Label(SMEditorGUI.Middle(row.Right(18f), 18f), SMEditorGUI.Text("", wrong, SMEditorGUI.UnityIcon("console.warnicon.sml")));
            string more = !l.Used ? "not used · " : !l.here ? "not in this kind of dungeon · " : "";
            GUI.Label(new Rect(row.rest.x, r.y + 4f, row.rest.width, 18f), SMEditorGUI.Text(l.name, OriginOf(l)), l.from == From.Table ? OwnName : SMEditorGUI.RowName);
            GUI.Label(new Rect(row.rest.x, r.y + 22f, row.rest.width, 16f), more + DungeonWords.Sentence(e), SMEditorGUI.MutedLine);
            GUI.color = before;
            return switched;
        }

        private static GUIStyle countStyle;
        private static GUIStyle CountStyle => countStyle ??= new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter };

        private string OriginOf(Line l) => l.from switch
        {
            From.Table => "An entry of the table.",
            From.LeftOut => "Built in, but not used: the table has other props for these rooms.",
            From.Theme => $"Comes with the theme: every dungeon of the kind {ObjectNames.NicifyVariableName(Kind.ToString())} has it.",
            _ => table != null ? "Built in: it comes by itself because the table has nothing for these rooms." : "Built in.",
        };

        private static string ChanceMeans(PropEntry e)
        {
            string of = e.placement == PropPlacement.OnFurniture ? "piece of furniture" : e.placement == PropPlacement.Around ? "one of those things" : DungeonWords.InCorridors(e.placement) ? "corridor" : "room it suits";
            return $"The chance that a {of} has any.";
        }

        private void DrawFoot()
        {
            int mine = lines.Count(l => l.from == From.Table), used = lines.Count(On), shownUsed = shown.Count(On);
            var foot = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (GUI.Button(foot.Right(60f), SMEditorGUI.Text("Tools"), EditorStyles.miniPullDown))
                ToolsMenu();
            Rect add = foot.Right(56f);
            if (GUI.Button(add, SMEditorGUI.Text("Add", "Adds a prop. (Prefabs can be dropped on the list.)"), EditorStyles.miniPullDown))
                AddMenu(add);
            GUI.Label(foot.rest, SMEditorGUI.Text($"{(shownUsed == used ? "" : shownUsed + " of ")}{used} props in use · {mine} in the table", "The ones with a blue mark are entries of the table; the others come by themselves."), SMEditorGUI.MutedLine);
            if (countNote != null && counts != null)
                SMEditorGUI.Explain(countNote);
            if (table == null)
            {
                if (SMEditorGUI.Note("This profile has no prop table of its own: it has all the built-in props. To change one, make a table.", MessageType.Info, "Make A Table", "Makes a prop table with all the built-in props in it and gives it to the profile."))
                    MakeTable();
            }
            else if (gone.Count > 0)
            {
                string names = string.Join(", ", gone.Take(4).Select(e => e.name)) + (gone.Count > 4 ? $" and {gone.Count - 4} more" : "");
                if (SMEditorGUI.Note($"The table now has something for these rooms, so the built-in props for them stay away: {names}.", MessageType.Warning, "Keep Them", "Puts them into the table."))
                {
                    KeepThem();
                    dirty = true;
                }
            }
        }
    }
}
#endif
