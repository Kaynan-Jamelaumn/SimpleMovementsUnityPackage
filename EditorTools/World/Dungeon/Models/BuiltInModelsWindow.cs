#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// Everything the dungeons bring along to build with, in pictures and in the colours of any dungeon: furniture, statues, plants,
    /// traps, doors, gates, and the architecture on the walls. Dragged into a scene, a theme or a table a model becomes a prefab
    /// (<see cref="PropPrefabs"/>) that can be changed like any other; whole groups are made into prefabs with one button.
    /// </summary>
    public sealed class BuiltInModelsWindow : EditorWindow
    {
        private const float CellWidth = 94f, CellHeight = 116f, GroupsWidth = 194f, DetailsWidth = 264f, FootHeight = 30f;
        private const string Everything = "", Here = "*", Elsewhere = "**";
        private static readonly int CellHint = "BuiltInModelCell".GetHashCode();

        [SerializeField] private DungeonProfile profile;
        [SerializeField] private DungeonType type = DungeonType.Classic;
        [SerializeField] private string search = "", group = Everything;
        [SerializeField] private DungeonPrimitive kind = DungeonPrimitive.Chest;
        [SerializeField] private BuiltInDoor door;
        /// <summary>The <see cref="WallModel.Key"/> of the chosen piece of architecture (empty = something else is chosen).</summary>
        [SerializeField] private string wall = "";
        [SerializeField] private int version;

        private readonly SMListView grid = new SMListView(CellHeight), side = new SMListView(20f);
        private readonly List<BuiltInModel> shown = new List<BuiltInModel>();
        /// <summary>What a dungeon of the kind that is shown may have, and the architecture of all the other kinds.</summary>
        private readonly List<BuiltInModel> models = new List<BuiltInModel>(), elsewhere = new List<BuiltInModel>();
        private readonly List<(string id, string name, int count)> groups = new List<(string, string, int)>();
        private readonly HashSet<DungeonPrimitive> used = new HashSet<DungeonPrimitive>();
        private readonly HashSet<string> there = new HashSet<string>();
        private PropTurntable turntable;
        private SearchField field;
        private int listedLook = int.MinValue, edits = -1, across = 1;
        private bool stale = true, reveal = true, dressed;
        private Vector2 pressed, detailsScroll;
        private Action later;

        // ------------------------------------------------------------------ opening

        [MenuItem(SMMenu.Dungeon + "Built-In Models...", false, SMMenu.Order.Dungeon + 2)]
        private static void OpenFromTools() => Open(Selection.activeObject as DungeonProfile);

        /// <summary>Shows the models in the colours of a dungeon (null = those it was opened with last).</summary>
        public static void Open(DungeonProfile profile = null) => OpenAt(profile, null);

        internal static void OpenAt(DungeonProfile profile, BuiltInModel model, int version = 0)
        {
            var w = GetWindow<BuiltInModelsWindow>("Built-In Models");
            w.minSize = new Vector2(360f, 320f);
            if (profile != null)
                w.profile = profile;
            if (model != null)
            {
                w.Choose(model, version);
                w.search = "";
                w.group = Everything;
                w.reveal = true;
            }
            w.stale = true;
            w.Show();
            w.Repaint();
        }

        private void OnEnable()
        {
            field = new SearchField();
            turntable = new PropTurntable();
            PropPictures.Made += Repaint;
            stale = true;
        }

        private void OnDisable()
        {
            PropPictures.Made -= Repaint;
            turntable?.Dispose();
        }

        private void OnProjectChange()
        {
            stale = true;
            Repaint();
        }

        // ------------------------------------------------------------------ what is shown

        private DungeonType Kind => profile != null ? DungeonTypes.Of(profile) : type;
        private PropLook Look => PropLook.Of(Kind, profile != null ? profile.theme : null);
        private BuiltInModel Chosen => BuiltInModel.OfWall(wall) ?? (door != BuiltInDoor.None ? BuiltInModel.Of(door) : BuiltInModel.Of(kind)) ?? BuiltInModel.All[0];
        private string NameOfKind => ObjectNames.NicifyVariableName(Kind.ToString());

        private void Choose(BuiltInModel model, int which = 0)
        {
            kind = model.Kind;
            door = model.Door;
            wall = model.Wall != null ? model.Wall.Key : "";
            version = which;
            detailsScroll = Vector2.zero;
        }

        /// <summary>Reads what the dungeon uses and which prefabs there are, when either may have changed.</summary>
        private void Refresh()
        {
            if (Event.current.type != EventType.Layout)
                return;
            int now = profile != null ? EditorUtility.GetDirtyCount(profile) + (profile.population != null && profile.population.props != null ? EditorUtility.GetDirtyCount(profile.population.props) : 0) : 0;
            if (!stale && now == edits && Look.Key == listedLook && groups.Count > 0)
                return;
            stale = false;
            edits = now;
            listedLook = Look.Key;

            used.Clear();
            PopulationSettings population = profile != null && profile.population != null ? profile.population : new PopulationSettings();
            foreach (PropInfo p in CompiledProfile.PropsOf(population, profile != null ? profile.theme : null, Kind, false))
                if (!p.HasPrefab)
                    used.Add(p.Placeholder);
            foreach (LootInfo l in DungeonDefaults.Loot())
                used.Add(l.Placeholder);
            BuildSettings build = profile != null ? profile.build : null;
            dressed = build == null || (build.architecture && build.builtInWalls != BuiltInWalls.Never);

            models.Clear();
            models.AddRange(BuiltInModel.All);
            models.AddRange(BuiltInModel.WallsOf(Kind));
            elsewhere.Clear();
            foreach (DungeonType other in DungeonWords.Types)
                if (other != Kind)
                    elsewhere.AddRange(BuiltInModel.WallsOf(other));

            groups.Clear();
            groups.Add((Everything, "Everything", models.Count));
            groups.Add((Here, "Used In " + (profile != null ? profile.name : NameOfKind), models.Count(IsHere)));
            foreach (IGrouping<string, BuiltInModel> g in models.GroupBy(m => m.Group).OrderBy(g => Order(g.Key)).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                groups.Add((g.Key, g.Key, g.Count()));
                if (g.Key == BuiltInModel.Architecture)
                    groups.Add((Elsewhere, "... Of Other Dungeons", elsewhere.Count));
            }
            if (!groups.Exists(g => g.id == group))
                group = Everything;
            FindPrefabs();
            Filter(false);
        }

        /// <summary>What a dungeon is built of comes first.</summary>
        private static int Order(string name) => name == BuiltInModel.Doorways ? 0 : name == BuiltInModel.Architecture ? 1 : 2;

        /// <summary>The doors and gates are in every dungeon, and what is on its walls; else what its lists name.</summary>
        private bool IsHere(BuiltInModel m) => m.Wall != null ? dressed && m.Wall.Type == Kind : m.Model == null || used.Contains(m.Kind);

        private void FindPrefabs()
        {
            there.Clear();
            string folder = PropPrefabs.FolderOf(Look);
            if (!AssetDatabase.IsValidFolder(folder))
                return;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
                there.Add(AssetDatabase.GUIDToAssetPath(guid));
        }

        private bool IsThere(BuiltInModel m, int v) => there.Contains(PropPrefabs.PathOf(m, v, Look));

        private void Filter(bool toTheTop = true)
        {
            shown.Clear();
            string[] words = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool Found(BuiltInModel m) => words.All(w => Has(m.Name, w) || Has(m.Group, w) || (m.Model != null && Has(m.Kind.ToString(), w)) || (m.Wall != null && Has(DungeonWords.Of(m.Wall.Type), w)));
            if (words.Length > 0)
            {
                shown.AddRange(models.Where(Found));
                shown.AddRange(elsewhere.Where(Found));
            }
            else
                shown.AddRange(group == Elsewhere ? elsewhere : models.Where(m => group == Everything || (group == Here ? IsHere(m) : m.Group == group)));
            if (toTheTop)
                grid.scroll = Vector2.zero;
        }

        private static bool Has(string text, string word) => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        // ------------------------------------------------------------------ the window

        private void OnGUI()
        {
            Refresh();
            var all = new Rect(0f, 0f, position.width, position.height);
            bool withGroups = all.width >= 640f, beside = all.width >= 560f;
            float y = DrawTop(all, withGroups);
            var foot = new Rect(0f, all.yMax - FootHeight, all.width, FootHeight);
            var middle = new Rect(6f, y, all.width - 12f, foot.y - y);
            Rect details;
            if (beside)
            {
                details = new Rect(middle.xMax - DetailsWidth, middle.y, DetailsWidth, middle.height);
                middle.width -= DetailsWidth + 8f;
            }
            else
            {
                float high = Mathf.Min(208f, middle.height * 0.5f);
                details = new Rect(middle.x, middle.yMax - high, middle.width, high);
                middle.height -= high + 6f;
            }
            if (withGroups)
            {
                side.Draw(new Rect(middle.x, middle.y, GroupsWidth, middle.height), groups.Count, DrawGroup);
                middle.xMin += GroupsWidth + 6f;
            }
            DrawGrid(middle);
            if (beside)
                DrawDetails(details);
            else
                DrawDetailsBelow(details);
            DrawFoot(foot);
            Keys();
            if (later != null && Event.current.type == EventType.Repaint)
            {
                // (After the pass: making a prefab may bring other windows up.)
                Action now = later;
                later = null;
                EditorApplication.delayCall += () =>
                {
                    now();
                    if (this != null)
                        Repaint();
                };
            }
        }

        /// <summary>Whose colours, the search, and on a narrow window the groups. Returns where it ends.</summary>
        private float DrawTop(Rect all, bool withGroups)
        {
            var row = new SMEditorGUI.Row(new Rect(8f, 7f, all.width - 16f, 18f));
            Rect colours = row.Right(Mathf.Clamp(all.width * 0.34f, 130f, 210f), 0f);
            Rect name = row.Right(all.width >= 480f ? 72f : 0f);
            if (name.width > 1f)
                GUI.Label(name, "Colours Of", SMEditorGUI.MutedRight);
            if (GUI.Button(colours, SMEditorGUI.Text(profile != null ? profile.name : NameOfKind, "Whose colours the models have: those of a kind of dungeon, or of one of your own dungeons with its theme."), EditorStyles.popup))
                ColoursMenu(colours);
            string s = field.OnGUI(row.rest, search);
            if (s != search)
            {
                search = s;
                Filter();
            }
            if (withGroups)
                return 32f;
            var second = new Rect(8f, 30f, all.width - 16f, 18f);
            (string id, string name, int count) g = groups.Find(x => x.id == group);
            if (GUI.Button(second, search.Length > 0 ? "Everything (what is searched for)" : $"{g.name} ({g.count})", EditorStyles.popup))
            {
                var menu = new GenericMenu();
                foreach ((string id, string text, int count) in groups)
                {
                    string to = id;
                    menu.AddItem(new GUIContent($"{text} ({count})"), id == group, () => ShowGroup(to));
                }
                menu.DropDown(second);
            }
            return 54f;
        }

        private void ColoursMenu(Rect under)
        {
            var menu = new GenericMenu();
            foreach (DungeonType t in Enum.GetValues(typeof(DungeonType)))
            {
                DungeonType to = t;
                menu.AddItem(new GUIContent(ObjectNames.NicifyVariableName(t.ToString())), profile == null && type == t, () => ShowColours(null, to));
            }
            List<DungeonProfile> own = SMEditorGUI.All<DungeonProfile>().ToList();
            if (own.Count > 0)
                menu.AddSeparator("");
            foreach (DungeonProfile p in own)
            {
                DungeonProfile to = p;
                menu.AddItem(new GUIContent("My Dungeons/" + p.name.Replace('/', '-')), profile == p, () => ShowColours(to, DungeonTypes.Of(to)));
            }
            menu.DropDown(under);
        }

        private void ShowColours(DungeonProfile of, DungeonType kindOfIt)
        {
            profile = of;
            type = kindOfIt;
            stale = true;
            Repaint();
        }

        private void ShowGroup(string id)
        {
            group = id;
            search = "";
            GUIUtility.keyboardControl = 0;
            Filter();
            Repaint();
        }

        private void DrawGroup(int i, Rect r)
        {
            (string id, string name, int count) = groups[i];
            if (search.Length == 0 && id == group)
                SMEditorGUI.Paint(r, SMEditorGUI.SelectedColor);
            var row = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y, r.width - 8f, r.height));
            GUI.Label(row.Right(26f), count.ToString(), SMEditorGUI.MutedRight);
            GUI.Label(row.rest, name, SMEditorGUI.RowName);
            if (side.UnderMouse && GUI.Button(r, GUIContent.none, GUIStyle.none))
                ShowGroup(id);
        }

        // ------------------------------------------------------------------ the pictures

        private void DrawGrid(Rect r)
        {
            if (shown.Count == 0)
            {
                GUI.Label(r, "No model is called that.", SMEditorGUI.Centred);
                return;
            }
            across = Mathf.Max(1, Mathf.FloorToInt((r.width - 14f) / CellWidth));
            if (reveal && Event.current.type == EventType.Repaint)
            {
                reveal = false;
                int at = shown.IndexOf(Chosen);
                if (at >= 0)
                    grid.Reveal(at / across, r.height);
            }
            float wide = Mathf.Floor((r.width - 14f) / across);
            grid.Draw(r, (shown.Count + across - 1) / across, (row, line) =>
            {
                for (int c = 0; c < across && row * across + c < shown.Count; c++)
                    DrawCell(shown[row * across + c], new Rect(line.x + c * wide + (wide - CellWidth) * 0.5f, line.y, CellWidth, CellHeight));
            });
        }

        private void DrawCell(BuiltInModel m, Rect r)
        {
            var frame = new Rect(r.x + 2f, r.y + 2f, r.width - 4f, r.height - 4f);
            bool isChosen = m == Chosen;
            if (isChosen)
                SMEditorGUI.Paint(frame, SMEditorGUI.SelectedColor);
            var picture = new Rect(frame.x + 3f, frame.y + 3f, frame.width - 6f, frame.width - 6f);
            PropPictures.Draw(picture, m.Picture(isChosen ? version : 0, Look));
            bool any = false;
            for (int v = 0; v < m.Versions && !any; v++)
                any = IsThere(m, v);
            if (any)
                SMEditorGUI.Paint(new Rect(picture.xMax - 9f, picture.y + 3f, 6f, 6f), SMEditorGUI.Accent);
            string of = m.Wall != null && m.Wall.Type != Kind ? "\n" + From(m) : "";
            string tip = $"{m.Name}{(m.Versions > 1 ? $" ({m.Versions} versions)" : "")}{of}{(m.Does != null ? "\n" + m.Does : "")}{(any ? "\nThere is a prefab of it." : "")}\n\nDrag it into the scene, a theme or a table: it becomes a prefab.";
            GUI.Label(new Rect(frame.x, picture.yMax + 1f, frame.width, frame.yMax - picture.yMax - 1f), SMEditorGUI.Text(m.Name, tip), SMEditorGUI.Centred);
            GUI.Label(picture, SMEditorGUI.Text("", tip));

            int id = GUIUtility.GetControlID(CellHint, FocusType.Passive, frame);
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && grid.UnderMouse && frame.Contains(e.mousePosition):
                    GUIUtility.hotControl = id;
                    GUIUtility.keyboardControl = 0;
                    pressed = e.mousePosition;
                    if (!isChosen)
                        Choose(m);
                    if (e.clickCount == 2)
                        PutIntoScene(m, version);
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    if ((e.mousePosition - pressed).magnitude > 6f)
                    {
                        GUIUtility.hotControl = 0;
                        Drag(m, version);
                    }
                    e.Use();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
                case EventType.ContextClick when grid.UnderMouse && frame.Contains(e.mousePosition):
                    if (!isChosen)
                        Choose(m);
                    ModelMenu(m, version).ShowAsContext();
                    e.Use();
                    Repaint();
                    break;
            }
        }

        /// <summary>The arrow keys go from picture to picture.</summary>
        private void Keys()
        {
            Event e = Event.current;
            if (e.type != EventType.KeyDown || shown.Count == 0 || GUIUtility.keyboardControl != 0)
                return;
            int step = e.keyCode == KeyCode.LeftArrow ? -1 : e.keyCode == KeyCode.RightArrow ? 1 : e.keyCode == KeyCode.UpArrow ? -across : e.keyCode == KeyCode.DownArrow ? across : 0;
            if (step == 0)
                return;
            int at = shown.IndexOf(Chosen), to = at < 0 ? 0 : at + step;
            if (to >= 0 && to < shown.Count)
            {
                Choose(shown[to]);
                reveal = true;
            }
            e.Use();
            Repaint();
        }

        // ------------------------------------------------------------------ the chosen one

        private void DrawDetails(Rect r)
        {
            BuiltInModel m = Chosen;
            var view = new Rect(r.x, r.y, r.width, Mathf.Min(r.width * 0.86f, r.height * 0.5f));
            m.Draw(turntable, view, version, Look);
            GUILayout.BeginArea(new Rect(r.x, view.yMax + 6f, r.width, r.yMax - view.yMax - 6f));
            detailsScroll = GUILayout.BeginScrollView(detailsScroll);
            using (new SMEditorGUI.Column(r.width - (detailsScroll.y > 0f ? 14f : 0f)))
                About(m, true);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawDetailsBelow(Rect r)
        {
            BuiltInModel m = Chosen;
            float side = Mathf.Min(r.height, r.width * 0.38f);
            var view = new Rect(r.x, r.y, side, r.height);
            m.Draw(turntable, view, version, Look);
            GUILayout.BeginArea(new Rect(view.xMax + 8f, r.y, r.xMax - view.xMax - 8f, r.height));
            detailsScroll = GUILayout.BeginScrollView(detailsScroll);
            using (new SMEditorGUI.Column(r.xMax - view.xMax - 22f))
                About(m, false);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        /// <summary>Which kind of dungeon a piece of architecture comes from.</summary>
        private static string From(BuiltInModel m) => $"From the walls of {DungeonWords.Of(m.Wall.Type)}.";

        private void About(BuiltInModel m, bool wide)
        {
            GUILayout.Label(m.Name, SMEditorGUI.Title);
            PropMesh piece = m.Wall?.Of(version, Look).Design.Mesh;
            Vector3 size = piece != null ? piece.Bounds.size : m.Model != null && !m.FitsItsPlace ? SizeOf(m.Model) : turntable.Size;
            int triangles = piece != null ? piece.UsedFinishes().Sum(f => piece.Triangles(f).Count) / 3 : turntable.Triangles;
            SMEditorGUI.Caption($"{PropModelPicker.SizeOf(size)}, {triangles} triangles");
            if (m.Versions > 1)
            {
                Rect chips = EditorGUILayout.GetControlRect(false, 20f);
                var names = new GUIContent[m.Versions];
                for (int v = 0; v < names.Length; v++)
                    names[v] = new GUIContent((v + 1).ToString(), IsThere(m, v) ? "There is a prefab of this version." : "Shows this version.");
                version = GUI.Toolbar(new Rect(chips.x, chips.y, Mathf.Min(chips.width, m.Versions * 34f), 18f), Mathf.Clamp(version, 0, m.Versions - 1), names, EditorStyles.miniButton);
            }
            else
                version = 0;
            string about = m.Wall != null && m.Wall.Type != Kind ? From(m) + " " + m.Does : m.Does;
            string fits = FitOf(m);
            if (fits != null)
                about = about != null ? about + " " + fits : fits;
            if (m.Model != null && m.Model.Books)
                about = (about != null ? about + " " : "") + "With real books on it: players read them and take them along.";
            if (m.Model != null && m.Model.Top > 0f)
                about = (about != null ? about + " " : "") + "Small things may stand on it.";
            if (about != null)
                GUILayout.Label(about, SMEditorGUI.Wrapped);
            GUILayout.Space(4f);

            bool own = IsThere(m, version);
            if (GUILayout.Button(SMEditorGUI.Text("Put Into The Scene", "Makes a prefab of it, if there is none yet, and puts one where the Scene view looks. (Or drag its picture there.)")))
                PutIntoScene(m, version);
            if (own)
            {
                if (GUILayout.Button(SMEditorGUI.Text("Show Its Prefab", "Selects it in the Project window: change it as you like, it stays as you left it.")))
                    SMEditorGUI.Show(PropPrefabs.Existing(m, version, Look));
            }
            else if (GUILayout.Button(SMEditorGUI.Text("Save As Prefab", "Makes a prefab of it that you can change: other materials, other parts, another drop table.")))
                Save(m, version);
            if (m.Versions > 1)
            {
                int missing = 0;
                for (int v = 0; v < m.Versions; v++)
                    missing += IsThere(m, v) ? 0 : 1;
                using (new EditorGUI.DisabledScope(missing == 0))
                    if (GUILayout.Button(SMEditorGUI.Text(missing == 0 ? $"All {m.Versions} Versions Are Prefabs" : $"Save All {m.Versions} Versions", "A prefab of each version. A line of a prop table can have several: every place gets one of them.")))
                        later += () =>
                        {
                            PropPrefabs.AllOf(m, Look);
                            stale = true;
                            SMEditorGUI.Show(PropPrefabs.Existing(m, 0, Look));
                        };
            }
        }

        private static Vector3 SizeOf(PropModels.Model m) => new Vector3(m.Box.Width, m.Box.Max.y - Mathf.Min(0f, m.Box.Min.y), m.Box.Depth);

        private static string FitOf(BuiltInModel m)
        {
            if (!m.FitsItsPlace)
                return null;
            if (m.Wall != null)
                return m.Wall.Part == WallPart.DoorFrame || m.Wall.Part == WallPart.WideDoorFrame ? "It is made as high as its doorway." : "It is made as tall as its room.";
            if (m.Door == BuiltInDoor.ClimbingRoot)
                return "It is made as long as its shaft.";
            if (m.Door != BuiltInDoor.None)
                return "It is made to fill its doorway, whatever size that has.";
            return m.Model.Spans ? "It is made as wide as its passage." : m.Model.Box.Body == PropBody.Hanging && m.Kind != DungeonPrimitive.BladeTrap && m.Kind != DungeonPrimitive.LogTrap ? "It hangs from any ceiling." : "It is made as tall as its room.";
        }

        // ------------------------------------------------------------------ what can be done with it

        private GenericMenu ModelMenu(BuiltInModel m, int v)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Put Into The Scene"), false, () => PutIntoScene(m, v));
            if (IsThere(m, v))
            {
                menu.AddItem(new GUIContent("Show Its Prefab"), false, () => SMEditorGUI.Show(PropPrefabs.Existing(m, v, Look)));
                menu.AddItem(new GUIContent("Make Its Prefab Anew..."), false, () => Again(m, v));
            }
            else
                menu.AddItem(new GUIContent("Save As Prefab"), false, () => Save(m, v));
            return menu;
        }

        private void Drag(BuiltInModel m, int v)
        {
            GameObject prefab = PropPrefabs.Of(m, v, Look);
            stale = true;
            if (prefab == null)
                return;
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = new UnityEngine.Object[] { prefab };
            DragAndDrop.StartDrag(m.NameOf(v));
        }

        private void Save(BuiltInModel m, int v) => later += () =>
        {
            SMEditorGUI.Show(PropPrefabs.Of(m, v, Look));
            stale = true;
        };

        private void Again(BuiltInModel m, int v)
        {
            if (!EditorUtility.DisplayDialog("Make Its Prefab Anew?", $"{PropPrefabs.PathOf(m, v, Look)}\n\nWhat was changed in this prefab is lost: it becomes the built-in model again. Dungeons, scenes and tables that use it keep it.", "Make It Anew", "Cancel"))
                return;
            PropPrefabs.Of(m, v, Look, true);
            stale = true;
            Repaint();
        }

        private void PutIntoScene(BuiltInModel m, int v) => later += () =>
        {
            GameObject prefab = PropPrefabs.Of(m, v, Look);
            stale = true;
            if (prefab == null)
                return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            SceneView view = SceneView.lastActiveSceneView;
            if (view != null)
            {
                // Where the view looks, on the ground there (if there is any).
                Vector3 at = view.pivot;
                if (Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out RaycastHit ground, 40f, ~0, QueryTriggerInteraction.Ignore))
                    at = ground.point;
                go.transform.position = at;
            }
            Undo.RegisterCreatedObjectUndo(go, "Put " + m.Name + " Into The Scene");
            Selection.activeGameObject = go;
        };

        // ------------------------------------------------------------------ many at once

        private void DrawFoot(Rect r)
        {
            SMEditorGUI.Paint(new Rect(r.x, r.y + 2f, r.width, 1f), SMEditorGUI.LineColor);
            var row = new SMEditorGUI.Row(new Rect(r.x + 8f, r.y + 7f, r.width - 16f, 19f));
            string what = shown.Count == 1 ? "Make A Prefab Of This One..." : $"Make Prefabs Of These {shown.Count}...";
            Rect button = row.Right(Mathf.Min(row.rest.width, 210f));
            using (new EditorGUI.DisabledScope(shown.Count == 0))
                if (GUI.Button(button, SMEditorGUI.Text(what, "Saves every model shown here as a prefab, in the colours chosen above."), EditorStyles.miniButton))
                    MakeAll();
            if (row.rest.width > 270f)
                GUI.Label(row.rest, SMEditorGUI.Text("Drag a picture into a scene, a theme or a table.", "It becomes a prefab at that moment, in " + PropPrefabs.FolderOf(Look) + ". A double click puts it where the Scene view looks."), SMEditorGUI.MutedLine);
        }

        private void MakeAll()
        {
            PropLook look = Look;
            List<BuiltInModel> models = shown.ToList();
            int one = PropPrefabs.Missing(models, false, look).Count, every = PropPrefabs.Missing(models, true, look).Count;
            string folder = PropPrefabs.FolderOf(look);
            if (every == 0)
            {
                EditorUtility.DisplayDialog("Make Prefabs", $"There is a prefab of each of them already, in {folder}.", "OK");
                return;
            }
            string had = models.Sum(m => m.Versions) - every is int n && n > 0 ? $" {n} {(n == 1 ? "is" : "are")} there already and stay as they are." : "";
            int answer = one == 0
                ? EditorUtility.DisplayDialog("Make Prefabs", $"{every} versions of these models, in the colours of {look.Name}.{had}\n\nThey go to {folder}.", "Make Them", "Cancel") ? 2 : 1
                : EditorUtility.DisplayDialogComplex("Make Prefabs", $"{(models.Count == 1 ? models[0].Name : models.Count + " models")}, in the colours of {look.Name}.{had}\n\nThey go to {folder}.", $"One Of Each ({one})", "Cancel", $"All Versions ({every})");
            if (answer == 1)
                return;
            later += () =>
            {
                int made = PropPrefabs.Library(models, answer == 2, look, out bool stopped);
                stale = true;
                ShowNotification(new GUIContent(stopped ? $"Stopped: {made} prefabs are made." : $"{made} prefabs are in\n{folder}"));
                UnityEngine.Object at = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(folder);
                if (at != null)
                    EditorGUIUtility.PingObject(at);
            };
        }
    }
}
#endif
