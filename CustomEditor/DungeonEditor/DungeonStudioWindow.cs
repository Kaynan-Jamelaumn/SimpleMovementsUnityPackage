#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// Window > SimpleMovements > Dungeon Studio: everything about a dungeon in one window. Pages at the left - how it is laid out,
    /// its rooms, props, chests, mobs, look, books and rules - and, beside the settings, a map of a dungeon made from them that
    /// follows every change. Without a dungeon it shows the kinds there are, to begin with one of them.
    /// </summary>
    public sealed class DungeonStudioWindow : EditorWindow
    {
        [SerializeField] private DungeonProfile profile;
        [SerializeField] private StudioPage page;
        [SerializeField] private DungeonRequest request = new DungeonRequest { seed = 12345 };
        [SerializeField] private int roomsTab, chestsTab, mobsTab;
        [SerializeField] private bool starting;

        // What is on the pages. (Made when a page is shown first.)
        private DungeonPages pages;
        private DungeonMapView map;
        private DungeonTestView test;
        private DungeonPropBrowser props;
        private DungeonRoomList special;
        private DungeonLootList chests;
        private DungeonMobList mobs;
        private DungeonThemeView look;
        private DungeonRoomView inside;
        private RoomPlanShelf plans;
        private DungeonKinds kinds;
        private Vector2 scroll, startScroll;
        private Action later;

        private static readonly (StudioPage page, string name, string tip)[] all =
        {
            (StudioPage.Overview, "Overview", "What kind of dungeon it is, what it is made of, and whether something is wrong with it."),
            (StudioPage.Floors, "Floors", "How floors are laid out, how many there are, how large and high they are, how wide the ways."),
            (StudioPage.Rooms, "Rooms", "Special rooms - boss, treasure, library... - and ordinary ones: how often, where, what shape."),
            (StudioPage.Props, "Props", "Everything that stands in the rooms, in pictures."),
            (StudioPage.Things, "Things", "What players can take along from tables and shelves, and gather from the ground."),
            (StudioPage.Chests, "Chests", "The chests, what is in them, and how many there are."),
            (StudioPage.Mobs, "Mobs", "Who lives there, and how many."),
            (StudioPage.Look, "Look", "Walls and floors, light and fog, doors and other special objects."),
            (StudioPage.Sound, "Sound", "Its theme song, the mood of floors and rooms, the music of fights, doors and traps."),
            (StudioPage.Books, "Books", "What there is to read on its shelves."),
            (StudioPage.Rules, "Rules", "Doors that lock, waves of mobs, traps, floors with a twist, speed."),
            (StudioPage.Test, "Test", "Makes dungeons to look at: the map, any room from the inside, and what many of them come to."),
        };

        // ------------------------------------------------------------------ opening

        [MenuItem("Window/SimpleMovements/Dungeon Studio")]
        private static void OpenFromWindowMenu() => Open(Selection.activeObject as DungeonProfile);

        [MenuItem(SMMenu.Root + "Dungeon/Dungeon Studio...", false, SMMenu.Dungeon - 1)]
        private static void OpenFromTools() => Open(Selection.activeObject as DungeonProfile);

        /// <summary>Opens the Studio with this dungeon (null = the one it had).</summary>
        public static void Open(DungeonProfile profile) => Open(profile, null);

        internal static void Open(DungeonProfile profile, StudioPage? page)
        {
            var w = GetWindow<DungeonStudioWindow>("Dungeon Studio");
            if (profile != null)
                w.Take(profile);
            if (page.HasValue)
                w.page = page.Value;
            w.Show();
            w.Repaint();
        }

        private void OnEnable()
        {
            minSize = new Vector2(380f, 340f);
            wantsMouseMove = true;
            request ??= new DungeonRequest { seed = 12345 };
            Undo.undoRedoPerformed += Repaint;
            map = new DungeonMapView(Repaint);
            map.Dungeon.Request = request;
            pages = new DungeonPages(Repaint, "Studio", true) { go = Go, tried = map.Dungeon };
            if (profile == null)
                profile = Selection.activeObject as DungeonProfile;
            if (profile == null && !starting)
                profile = SMEditorGUI.All<DungeonProfile>().FirstOrDefault();
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= Repaint;
            foreach (IDisposable d in new IDisposable[] { pages, test, map, props, special, chests, mobs, look, inside, kinds })
                d?.Dispose();
            pages = null;
            test = null;
            map = null;
            props = null;
            special = null;
            chests = null;
            mobs = null;
            look = null;
            inside = null;
            kinds = null;
            plans = null;
        }

        /// <summary>The dungeon that is chosen in the project is the one to work on.</summary>
        private void OnSelectionChange()
        {
            if (Selection.activeObject is DungeonProfile p && p != profile)
            {
                Take(p);
                Repaint();
            }
        }

        private void Take(DungeonProfile p)
        {
            profile = p;
            starting = false;
            scroll = Vector2.zero;
        }

        private void Go(StudioPage to)
        {
            if (page != to)
                scroll = Vector2.zero;
            page = to;
            GUI.FocusControl(null);
            Repaint();
        }

        // ------------------------------------------------------------------ the window

        /// <summary>How wide the list of pages is, and how wide a page has to be for two things side by side.</summary>
        private const float Side = 112f, Beside = 600f;

        private void OnGUI()
        {
            if (pages == null)
                return;
            float width = position.width, height = position.height;
            DrawTop(width);
            height -= 27f;
            if (profile == null || starting)
            {
                (kinds ??= new DungeonKinds(Repaint)).Draw(ref startScroll, width, profile != null ? () => starting = false : (Action)null, made =>
                {
                    if (made != null)
                        Take(made);
                });
                return;
            }
            pages.Set(profile);
            bool narrow = width < 600f;
            if (narrow)
                height -= DrawPagesAcross(width);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (!narrow)
                {
                    DrawPagesDown(height);
                    width -= Side + 2f;
                }
                GUILayout.Space(6f);
                using (new EditorGUILayout.VerticalScope())
                {
                    GUILayout.Space(4f);
                    DrawPage(width - 12f, height - 8f);
                }
                GUILayout.Space(6f);
            }
            if (later != null)
            {
                Action now = later;
                later = null;
                now();
                Repaint();
            }
        }

        private void DrawTop(float width)
        {
            Rect bar = GUILayoutUtility.GetRect(width, 25f, GUILayout.ExpandWidth(true));
            SMEditorGUI.Paint(bar, SMEditorGUI.HeaderColor);
            var row = new SMEditorGUI.Row(new Rect(bar.x + 6f, bar.y + 3f, bar.width - 12f, 19f));
            Rect which = row.Left(Mathf.Clamp(width * 0.4f, 150f, 300f));
            if (EditorGUI.DropdownButton(which, SMEditorGUI.Text(profile != null && !starting ? profile.name : "New Dungeon", "Which dungeon this is about."), FocusType.Passive))
                DungeonMenu(which);
            if (profile == null || starting)
                return;
            if (GUI.Button(row.Left(58f), SMEditorGUI.Text("Find It", "Shows its profile in the Project window."), EditorStyles.miniButton))
                SMEditorGUI.Show(profile);
            // (The page for tests has a button like it.)
            if (page != StudioPage.Test && GUI.Button(row.Right(Mathf.Min(92f, row.rest.width)), SMEditorGUI.Text("Build In Scene", "Builds the dungeon of the map into the open scene, to look at it in the Scene view."), EditorStyles.miniButton))
                later = () => DungeonSceneBuild.Build(profile, request);
            if (page != StudioPage.Test && DungeonSceneBuild.Exists && row.rest.width > 60f && GUI.Button(row.Right(62f), SMEditorGUI.Text("Take Out", "Takes the dungeon that was built out of the scene."), EditorStyles.miniButton))
                later = DungeonSceneBuild.Clear;
        }

        private void DungeonMenu(Rect under)
        {
            var menu = new GenericMenu();
            foreach (DungeonProfile p in SMEditorGUI.All<DungeonProfile>())
            {
                DungeonProfile to = p;
                menu.AddItem(new GUIContent(p.name.Replace('/', '-')), profile == p && !starting, () =>
                {
                    Take(to);
                    Repaint();
                });
            }
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("New Dungeon..."), starting, () =>
            {
                starting = true;
                Repaint();
            });
            menu.DropDown(under);
        }

        private static GUIStyle pageStyle;
        private static GUIStyle PageStyle => pageStyle ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(10, 4, 0, 0), fontSize = 12 };

        private void DrawPagesDown(float height)
        {
            Rect area = GUILayoutUtility.GetRect(Side, height, GUILayout.Width(Side), GUILayout.ExpandHeight(true));
            SMEditorGUI.Paint(area, SMEditorGUI.GrooveColor);
            for (int i = 0; i < all.Length; i++)
            {
                var r = new Rect(area.x, area.y + 4f + i * 27f, area.width, 26f);
                bool here = all[i].page == page;
                if (here)
                {
                    SMEditorGUI.Paint(r, SMEditorGUI.SelectedColor);
                    SMEditorGUI.Paint(new Rect(r.x, r.y, 3f, r.height), SMEditorGUI.Accent);
                }
                if (GUI.Button(r, SMEditorGUI.Text(all[i].name, all[i].tip), PageStyle) && !here)
                    later = Later(all[i].page);
                Dot(all[i].page, new Rect(r.xMax - 16f, r.y + 9f, 8f, 8f));
            }
        }

        private Action Later(StudioPage to) => () => Go(to);

        private void Dot(StudioPage of, Rect at)
        {
            MessageType worst = pages.WorstOf(of);
            if (worst >= MessageType.Warning)
                SMEditorGUI.Paint(at, worst == MessageType.Error ? SMEditorGUI.Bad : SMEditorGUI.Warn);
        }

        /// <summary>The pages as tabs: in a narrow window. Returns how high they are.</summary>
        private float DrawPagesAcross(float width)
        {
            int rows = width < 540f ? 2 : 1;
            Rect r = EditorGUILayout.GetControlRect(false, rows * 21f);
            int now = Array.FindIndex(all, p => p.page == page), next = GUI.SelectionGrid(r, now, PageNames, (all.Length + rows - 1) / rows, EditorStyles.miniButton);
            if (next != now && next >= 0)
                later = Later(all[next].page);
            return rows * 21f + 2f;
        }

        private static string[] pageNames;
        private static string[] PageNames => pageNames ??= all.Select(p => p.name).ToArray();

        // ------------------------------------------------------------------ the pages

        private void DrawPage(float width, float height)
        {
            pages.Begin();
            StudioPage now = page;
            if (now != StudioPage.Overview && now != StudioPage.Test)
                using (new SMEditorGUI.Column(width))
                    pages.DrawChecks(now);
            switch (now)
            {
                case StudioPage.Overview:
                    WithMap(width, height, () =>
                    {
                        pages.DrawKind();
                        GUILayout.Space(4f);
                        pages.DrawChecks();
                        pages.DrawParts();
                        pages.DrawInShort();
                    });
                    break;
                case StudioPage.Floors:
                    WithMap(width, height, () =>
                    {
                        pages.DrawStyles();
                        pages.DrawSizes();
                        pages.DrawHeights();
                        pages.DrawWays();
                        pages.DrawStairs();
                    });
                    break;
                case StudioPage.Rooms:
                    DrawRooms(width, height);
                    break;
                case StudioPage.Props:
                    pages.End();
                    props ??= new DungeonPropBrowser(Repaint);
                    props.Set(profile);
                    if (width < Beside)
                        Scrolled(width, props.DrawStacked);
                    else
                        props.DrawSideBySide(width, height);
                    return;
                case StudioPage.Things:
                    map.Dungeon.Keep(profile);
                    TwoColumns(width, pages.DrawThings, pages.DrawThingsHere);
                    break;
                case StudioPage.Sound:
                    Scrolled(Mathf.Min(width, 620f), pages.DrawSound);
                    break;
                case StudioPage.Chests:
                    DrawChests(width, height);
                    break;
                case StudioPage.Mobs:
                    DrawMobs(width, height);
                    break;
                case StudioPage.Look:
                    pages.End();
                    DrawLook(width, height);
                    return;
                case StudioPage.Books:
                    WithRoom(width, height, pages.DrawBooks, AreaRole.Library);
                    break;
                case StudioPage.Rules:
                    TwoColumns(width, pages.DrawRules, () =>
                    {
                        pages.DrawTwists();
                        pages.DrawBuilding();
                        pages.DrawEverything();
                    });
                    break;
                default:
                    pages.End();
                    test ??= new DungeonTestView(Repaint, map) { showRoom = ShowRoom, showProps = ShowProps };
                    test.Set(profile);
                    test.Draw(width, height);
                    return;
            }
            pages.End();
        }

        /// <summary>Settings at the left, the map at the right (below them where it is narrow).</summary>
        private void WithMap(float width, float height, Action settings)
        {
            if (width < Beside)
            {
                scroll = EditorGUILayout.BeginScrollView(scroll);
                using (new SMEditorGUI.Column(width - 18f))
                {
                    settings();
                    GUILayout.Space(6f);
                    DrawMap(Mathf.Clamp(width * 0.8f, 220f, 420f));
                }
                EditorGUILayout.EndScrollView();
                return;
            }
            float left = Mathf.Round(Mathf.Clamp(width * 0.46f, 350f, 470f));
            using (new EditorGUILayout.HorizontalScope(GUILayout.Height(height)))
            {
                scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.Width(left));
                using (new SMEditorGUI.Column(left - 18f))
                    settings();
                EditorGUILayout.EndScrollView();
                GUILayout.Space(6f);
                using (new EditorGUILayout.VerticalScope())
                using (new SMEditorGUI.Column(width - left - 12f))
                    DrawMap(0f);
            }
        }

        /// <summary>The map of a test dungeon; <paramref name="height"/> 0 = as high as there is space.</summary>
        private void DrawMap(float height)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 19f));
            Area a = map.Chosen;
            if (GUI.Button(row.Right(64f), SMEditorGUI.Text("Another", "Another dungeon from the same settings."), EditorStyles.miniButton))
                map.Dungeon.Another();
            if (a != null && GUI.Button(row.Right(74f), SMEditorGUI.Text("Look Inside", "Shows this room as it is in the game."), EditorStyles.miniButton))
                later = Later(StudioPage.Test);
            DungeonLayout l = map.Layout;
            string sum = l == null ? "" : $"{l.Floors.Count} floor{(l.Floors.Count == 1 ? "" : "s")}, {l.Floors.Sum(f => f.Areas.Count)} rooms, {DungeonFigures.WayThrough(l):#,0} m to the exit, {DungeonFigures.Of(l, PreviewThings.Mobs)} mobs, {DungeonFigures.Of(l, PreviewThings.Chests)} chests, {DungeonFigures.Of(l, PreviewThings.Props):#,0} props";
            GUI.Label(row.rest, SMEditorGUI.Text(sum, sum), SMEditorGUI.MutedLine);
            map.DrawFloors();
            map.Draw(height > 0f ? EditorGUILayout.GetControlRect(false, height) : EditorGUILayout.GetControlRect(false, 120f, GUILayout.ExpandHeight(true)), profile);
            SMEditorGUI.Caption(map.Caption);
        }

        private void TwoColumns(float width, Action left, Action right)
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (width < Beside)
            {
                using (new SMEditorGUI.Column(width - 18f))
                {
                    left();
                    right();
                }
            }
            else
            {
                float w = Mathf.Min(520f, Mathf.Floor((width - 26f) * 0.5f));
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUILayout.VerticalScope(GUILayout.Width(w)))
                    using (new SMEditorGUI.Column(w - 4f))
                        left();
                    GUILayout.Space(8f);
                    using (new EditorGUILayout.VerticalScope(GUILayout.Width(w)))
                    using (new SMEditorGUI.Column(w - 4f))
                        right();
                    GUILayout.FlexibleSpace();
                }
            }
            EditorGUILayout.EndScrollView();
        }

        private static int Tabs(int now, string[] names, float width)
        {
            Rect r = EditorGUILayout.GetControlRect(false, 21f);
            r.width = Mathf.Min(r.width, names.Length * 130f);
            int next = GUI.Toolbar(r, Mathf.Clamp(now, 0, names.Length - 1), names, EditorStyles.miniButton);
            if (next != now)
                GUI.FocusControl(null);
            GUILayout.Space(3f);
            return next;
        }

        // ------------------------------------------------------------------ rooms

        private static readonly string[] roomTabs = { "Special Rooms", "Ordinary Rooms", "Sizes And Shapes", "Room Plans" };

        private void DrawRooms(float width, float height)
        {
            int next = Tabs(roomsTab, roomTabs, width);
            if (next != roomsTab)
                later = () =>
                {
                    roomsTab = next;
                    scroll = Vector2.zero;
                };
            height -= 26f;
            switch (roomsTab)
            {
                case 0:
                    pages.End();
                    special ??= new DungeonRoomList(Repaint) { showProps = ShowProps };
                    special.Set(profile);
                    if (width < Beside)
                        Scrolled(width, () => special.DrawStacked(6f));
                    else
                        special.DrawSideBySide(width, height);
                    pages.Begin();
                    break;
                case 1:
                    WithMap(width, height, () =>
                    {
                        pages.DrawPurposes(ShowProps);
                        pages.DrawFurnishing();
                    });
                    break;
                case 2:
                    WithMap(width, height, () =>
                    {
                        pages.DrawRoomSizes();
                        pages.DrawShapes();
                    });
                    break;
                default:
                    Scrolled(width, () => (plans ??= new RoomPlanShelf()).Draw(profile, (role, tag) => later = () => ShowRoom(role, tag)));
                    break;
            }
        }

        private void Scrolled(float width, Action what)
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            using (new SMEditorGUI.Column(width - 18f))
                what();
            EditorGUILayout.EndScrollView();
        }

        /// <summary>Goes to the settings of rooms with this role and tag.</summary>
        private void ShowRoom(AreaRole role, string tag) => later = () =>
        {
            Go(StudioPage.Rooms);
            // (Rooms without a role are the ordinary ones, whatever they are used for.)
            roomsTab = role == AreaRole.None ? 1 : 0;
            if (roomsTab == 1)
                return;
            special ??= new DungeonRoomList(Repaint) { showProps = ShowProps };
            special.Set(profile);
            special.Show(role, tag);
        };

        private void ShowProps(AreaRole role, string tag) => later = () =>
        {
            Go(StudioPage.Props);
            props ??= new DungeonPropBrowser(Repaint);
            props.Set(profile);
            props.ShowRoom(role, tag);
        };

        // ------------------------------------------------------------------ chests, mobs

        private static readonly string[] chestTabs = { "The Chests", "How Many" }, mobTabs = { "The Mobs", "How Many" };

        private void DrawChests(float width, float height)
        {
            int next = Tabs(chestsTab, chestTabs, width);
            if (next != chestsTab)
                later = () => chestsTab = next;
            if (chestsTab == 1)
            {
                WithMap(width, height - 26f, pages.DrawChestAmounts);
                return;
            }
            DungeonLootTable table = profile.population.loot;
            if (table == null)
            {
                WithMap(width, height - 26f, pages.DrawNoChests);
                return;
            }
            pages.End();
            chests ??= new DungeonLootList(Repaint);
            chests.Set(table, profile);
            if (width < Beside)
                Scrolled(width, () => chests.DrawStacked(6f));
            else
                chests.DrawSideBySide(width, height - 26f);
            pages.Begin();
        }

        private void DrawMobs(float width, float height)
        {
            int next = Tabs(mobsTab, mobTabs, width);
            if (next != mobsTab)
                later = () => mobsTab = next;
            if (mobsTab == 1)
            {
                WithMap(width, height - 26f, pages.DrawMobAmounts);
                return;
            }
            DungeonEncounterTable table = profile.population.encounters;
            if (table == null)
            {
                WithMap(width, height - 26f, pages.DrawNoMobs);
                return;
            }
            pages.End();
            mobs ??= new DungeonMobList(Repaint);
            mobs.Set(table, profile);
            if (width < Beside)
                Scrolled(width, () => mobs.DrawStacked(6f));
            else
                mobs.DrawSideBySide(width, height - 26f);
            pages.Begin();
        }

        // ------------------------------------------------------------------ look, books

        private void DrawLook(float width, float height)
        {
            if (profile.theme == null)
            {
                pages.Begin();
                WithRoom(width, height, pages.DrawNoLook, AreaRole.None);
                pages.End();
                return;
            }
            look ??= new DungeonThemeView(Repaint);
            look.Set(profile.theme, profile);
            if (width < Beside)
                Scrolled(width, look.Draw);
            else
                look.DrawSideBySide(width, height);
        }

        /// <summary>Settings at the left; at the right a room of this dungeon, from the inside.</summary>
        private void WithRoom(float width, float height, Action settings, AreaRole role)
        {
            if (width < Beside)
            {
                Scrolled(width, () =>
                {
                    settings();
                    GUILayout.Space(6f);
                    DrawInside(role, Mathf.Clamp(width * 0.6f, 180f, 340f));
                });
                return;
            }
            float left = Mathf.Round(Mathf.Clamp(width * 0.46f, 350f, 470f));
            using (new EditorGUILayout.HorizontalScope(GUILayout.Height(height)))
            {
                scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.Width(left));
                using (new SMEditorGUI.Column(left - 18f))
                    settings();
                EditorGUILayout.EndScrollView();
                GUILayout.Space(6f);
                using (new EditorGUILayout.VerticalScope())
                using (new SMEditorGUI.Column(width - left - 12f))
                    DrawInside(role, 0f);
            }
        }

        /// <summary>A room of this dungeon with this role; <paramref name="height"/> 0 = as high as there is space.</summary>
        private void DrawInside(AreaRole role, float height)
        {
            inside ??= new DungeonRoomView(Repaint);
            inside.Set(profile, DungeonTypes.Of(profile), profile.theme);
            inside.Ask(role, "");
            inside.DrawBar();
            inside.Draw(height > 0f ? EditorGUILayout.GetControlRect(false, height) : EditorGUILayout.GetControlRect(false, 150f, GUILayout.ExpandHeight(true)));
            SMEditorGUI.Caption(inside.Caption);
        }
    }

    /// <summary>The kinds of dungeons there are, each with a small map, to begin a new dungeon with.</summary>
    internal sealed class DungeonKinds : IDisposable
    {
        private readonly Action repaint;
        private readonly SmallMaps maps;
        private bool asked, bare;

        public DungeonKinds(Action repaint)
        {
            this.repaint = repaint;
            maps = new SmallMaps(repaint);
            PropPictures.Made += repaint;
        }

        public void Dispose()
        {
            PropPictures.Made -= repaint;
            maps.Dispose();
        }

        /// <summary>A small floor that is typical of a kind.</summary>
        private static (CompiledProfile, DungeonRequest) MapOf(DungeonType kind)
        {
            var p = ScriptableObject.CreateInstance<DungeonProfile>();
            try
            {
                if (kind != DungeonType.Classic)
                    DungeonTypes.Apply(p, kind);
                FloorStyle typical = DungeonWords.Styles.OrderByDescending(s => p.styles.Get(s)).First();
                return (CompiledProfile.Compile(p), new DungeonRequest { seed = 77 + (int)kind, size = SizeClass.Small, floorCount = 1, overrideStyle = true, style = typical });
            }
            finally
            {
                Object.DestroyImmediate(p);
            }
        }

        /// <param name="back">Goes back to the dungeon that was shown (null = there is none).</param>
        /// <param name="made">Is told of the new dungeon.</param>
        public void Draw(ref Vector2 scroll, float width, Action back, Action<DungeonProfile> made)
        {
            if (!asked && Event.current.type == EventType.Repaint)
            {
                asked = true;
                maps.Make(DungeonWords.Types.Select(t => new SmallMaps.Wish((int)t, () => MapOf(t))));
            }
            DungeonType? chosen = null;
            bool leave = false;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            using (new SMEditorGUI.Column(width - 20f))
            {
                GUILayout.Space(6f);
                var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 22f));
                row.Left(4f, 0f);
                if (back != null)
                    leave = GUI.Button(row.Right(60f), "Cancel", EditorStyles.miniButton);
                GUI.Label(row.rest, "What Kind Of Dungeon Shall It Be?", SMEditorGUI.Title);
                SMEditorGUI.Explain(bare
                    ? "Click one: you choose a name, and get its profile. Everything else is built in until you make a part of your own."
                    : "Click one: you choose a folder, and get a dungeon that is ready to be played - its profile, its look, its chests and props, a manager and a portal that leads into it. Everything can be changed afterwards.");
                bare = EditorGUILayout.ToggleLeft(SMEditorGUI.Text("Only its profile", "No look, no tables, no manager and no portal: for a project that has them already."), bare);
                GUILayout.Space(4f);
                int columns = Mathf.Max(1, Mathf.FloorToInt((width - 14f) / 300f)), lines = (DungeonWords.Types.Length + columns - 1) / columns;
                const float high = 76f;
                Rect area = EditorGUILayout.GetControlRect(false, lines * (high + 6f));
                float w = area.width / columns;
                for (int i = 0; i < DungeonWords.Types.Length; i++)
                    if (Card(new Rect(area.x + i % columns * w, area.y + i / columns * (high + 6f), w - 6f, high), DungeonWords.Types[i]))
                        chosen = DungeonWords.Types[i];
            }
            EditorGUILayout.EndScrollView();
            if (leave)
                back();
            if (chosen.HasValue)
            {
                made(bare ? DungeonSetupMenu.CreateProfile(chosen.Value) : DungeonSetupMenu.CreateSetup(chosen.Value));
                GUIUtility.ExitGUI();
            }
        }

        private bool Card(Rect r, DungeonType kind)
        {
            bool over = r.Contains(Event.current.mousePosition);
            SMEditorGUI.Paint(r, over ? SMEditorGUI.SelectedColor : SMEditorGUI.StripeColor);
            var row = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y + 4f, r.width - 8f, r.height - 8f));
            PropPictures.Draw(row.Left(r.height - 8f, 4f), maps.Of((int)kind));
            PropPictures.Draw(row.Left(r.height - 8f, 8f), PropPictures.Of(DungeonWords.SignOf(kind), 0, PropLook.Of(kind, null)));
            GUI.Label(new Rect(row.rest.x, r.y + 5f, row.rest.width, 18f), DungeonWords.Of(kind), SMEditorGUI.Title);
            string about = DungeonTypes.Describe(kind);
            GUI.Label(new Rect(row.rest.x, r.y + 23f, row.rest.width, r.height - 25f), SMEditorGUI.Text(about, about), SMEditorGUI.Muted);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }
    }

    /// <summary>The room templates of the project, and which rooms of a dungeon have their shape.</summary>
    internal sealed class RoomPlanShelf
    {
        private List<RoomTemplate> plans;

        /// <param name="showRoom">Goes to the settings of a room.</param>
        public void Draw(DungeonProfile of, Action<AreaRole, string> showRoom)
        {
            SMEditorGUI.Explain("Rooms you painted, or made as prefabs. A special room gets the shape of one of its plans (Special Rooms > What It Is Built Like); a plan can also give a role to ordinary rooms.");
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
            if (GUI.Button(row.Left(110f), SMEditorGUI.Text("Paint A New One", "Makes a room template beside the dungeon and opens it in the Inspector."), EditorStyles.miniButton))
            {
                var t = ScriptableObject.CreateInstance<RoomTemplate>();
                t.shapeMask = RoomPlan.Shapes[0].make(9, 9).Write();
                AssetDatabase.CreateAsset(t, DungeonParts.PathFor(of, of.name + " Room"));
                plans = null;
                SMEditorGUI.Show(t);
            }
            if (plans == null || Event.current.type == EventType.Layout && plans.Exists(p => p == null))
                plans = SMEditorGUI.All<RoomTemplate>();
            if (GUI.Button(row.Left(66f), SMEditorGUI.Text("Refresh", "Looks for room templates again."), EditorStyles.miniButton))
                plans = SMEditorGUI.All<RoomTemplate>();
            GUI.Label(row.rest, plans.Count == 0 ? "There are none yet." : plans.Count == 1 ? "1 in the project" : $"{plans.Count} in the project", SMEditorGUI.MutedLine);
            GUILayout.Space(4f);
            int columns = Mathf.Max(1, Mathf.FloorToInt((SMEditorGUI.Width + 6f) / 280f)), lines = (plans.Count + columns - 1) / columns;
            const float high = 72f;
            Rect area = EditorGUILayout.GetControlRect(false, lines * (high + 6f));
            float w = area.width / columns;
            for (int i = 0; i < plans.Count; i++)
                Card(new Rect(area.x + i % columns * w, area.y + i / columns * (high + 6f), w - 6f, high), plans[i], of, showRoom);
        }

        private static void Card(Rect r, RoomTemplate t, DungeonProfile of, Action<AreaRole, string> showRoom)
        {
            if (t == null)
                return;
            SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
            var row = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y + 4f, r.width - 8f, r.height - 8f));
            PropPictures.Draw(row.Left(r.height - 8f, 8f), RoomPlan.PictureOf(t));
            var line = new Rect(row.rest.x, r.y + 4f, row.rest.width, 17f);
            GUI.Label(line, SMEditorGUI.Text(t.name, t.name), SMEditorGUI.RowName);
            line.y += 16f;
            GUI.Label(line, RoomPlan.Describe(t), SMEditorGUI.MutedLine);
            line.y += 16f;
            RoleRule by = of.roles?.Find(u => u != null && u.templates != null && Array.IndexOf(u.templates, t) >= 0);
            GUI.Label(line, by != null ? "Shape of: " + DungeonWords.NameOf(by) : "No room of this dungeon has it.", SMEditorGUI.MutedLine);
            var buttons = new SMEditorGUI.Row(new Rect(row.rest.x, r.yMax - 20f, row.rest.width, 16f));
            if (GUI.Button(buttons.Left(48f), SMEditorGUI.Text("Paint", "Shows it in the Inspector, to paint on."), EditorStyles.miniButton))
                SMEditorGUI.Show(t);
            if (by != null && GUI.Button(buttons.Left(76f), SMEditorGUI.Text("Its Room", "Goes to the settings of the room that has this shape."), EditorStyles.miniButton))
                showRoom(by.role, string.IsNullOrEmpty(by.tag) && by.role == AreaRole.Custom ? by.name : by.tag);
        }
    }
}
#endif
