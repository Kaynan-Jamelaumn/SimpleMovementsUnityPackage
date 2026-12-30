#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// A test dungeon to walk through before the game does: its map; the room one clicks on it, built as in the game, and what is
    /// in it; what the dungeon comes to; and many dungeons at once, to see whether the settings always work. The Dungeon Studio
    /// and the Dungeon Preview window show it.
    /// </summary>
    internal sealed class DungeonTestView : IDisposable
    {
        private readonly Action repaint;
        private readonly DungeonMapView map;
        private readonly bool ownMap;
        private readonly DungeonRoomView rooms;
        private DungeonProfile profile;
        private Vector2 scroll;
        private int many = 50;
        private DungeonTrial trial;
        private Area followed;

        /// <summary>Goes to the settings, or to the props, of rooms with this role and tag (null = there is no place for it here).</summary>
        public Action<AreaRole, string> showRoom, showProps;

        /// <param name="shared">A map that is shown elsewhere too (null = it makes one of its own).</param>
        public DungeonTestView(Action repaint, DungeonMapView shared = null)
        {
            this.repaint = repaint;
            ownMap = shared == null;
            map = shared ?? new DungeonMapView(repaint);
            rooms = new DungeonRoomView(repaint);
            PropPictures.Made += repaint;
        }

        public void Dispose()
        {
            PropPictures.Made -= repaint;
            if (ownMap)
                map.Dispose();
            rooms.Dispose();
        }

        /// <summary>The map, and the dungeon on it.</summary>
        public DungeonMapView Map => map;

        public void Set(DungeonProfile of)
        {
            if (profile != of)
                trial = null;
            profile = of;
        }

        // ------------------------------------------------------------------ all of it

        /// <summary>The map at the left, the room at the right; one below the other where it is narrow.</summary>
        public void Draw(float width, float height)
        {
            DrawRequest(width);
            GUILayout.Space(2f);
            if (width < 720f)
            {
                scroll = EditorGUILayout.BeginScrollView(scroll);
                using (new SMEditorGUI.Column(width - 22f))
                {
                    DrawMap(EditorGUILayout.GetControlRect(false, Mathf.Clamp(width * 0.8f, 220f, 460f)), true);
                    DrawRoom(Mathf.Clamp(width * 0.5f, 150f, 300f));
                    DrawFigures();
                }
                EditorGUILayout.EndScrollView();
                return;
            }
            float left = Mathf.Round(Mathf.Max(width - 560f, width * 0.52f)), right = width - left - 8f;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(left)))
                using (new SMEditorGUI.Column(left - 6f))
                {
                    map.DrawFloors();
                    DrawMarks();
                    map.Draw(EditorGUILayout.GetControlRect(false, 120f, GUILayout.ExpandHeight(true)), profile);
                    SMEditorGUI.Caption(map.Caption);
                }
                GUILayout.Space(4f);
                scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.ExpandWidth(true));
                using (new SMEditorGUI.Column(right - 24f))
                {
                    DrawRoom(Mathf.Clamp(right * 0.56f, 150f, Mathf.Max(170f, height * 0.42f)));
                    DrawFigures();
                }
                EditorGUILayout.EndScrollView();
            }
        }

        private void DrawMap(Rect r, bool bars)
        {
            // (The bars stand below the map here: they were laid out after it.)
            map.Draw(r, profile);
            if (!bars)
                return;
            map.DrawFloors();
            DrawMarks();
        }

        // ------------------------------------------------------------------ which dungeon

        private static readonly GUIContent[] sizes = Enum.GetNames(typeof(SizeClass)).Select(s => new GUIContent(s)).ToArray();

        private void DrawRequest(float width)
        {
            DungeonRequest q = map.Dungeon.Request;
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
            if (GUI.Button(row.Right(92f), SMEditorGUI.Text("Build In Scene", "Builds this very dungeon into the open scene, to look at it in the Scene view."), EditorStyles.miniButton))
                DungeonSceneBuild.Build(profile, q);
            if (DungeonSceneBuild.Exists && GUI.Button(row.Right(62f), SMEditorGUI.Text("Take Out", "Takes the dungeon that was built out of the scene."), EditorStyles.miniButton))
                DungeonSceneBuild.Clear();
            q.size = (SizeClass)EditorGUI.Popup(SMEditorGUI.Middle(row.Left(72f)), (int)q.size, SizeNames());
            if (GUI.Button(row.Left(22f, 0f), SMEditorGUI.Text("‹", "The seed before."), EditorStyles.miniButtonLeft))
                q.seed--;
            q.seed = EditorGUI.IntField(SMEditorGUI.Middle(row.Left(Mathf.Min(78f, row.rest.width * 0.3f), 0f)), q.seed);
            if (GUI.Button(row.Left(22f), SMEditorGUI.Text("›", "The next seed."), EditorStyles.miniButtonRight))
                q.seed++;
            if (GUI.Button(row.Left(64f), SMEditorGUI.Text("Another", "Any other dungeon."), EditorStyles.miniButton))
                map.Dungeon.Another();
            if (width < 560f)
                row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));

            Rect floors = SMEditorGUI.Middle(row.Left(92f));
            if (EditorGUI.DropdownButton(floors, SMEditorGUI.Text(q.floorCount == 0 ? "Any Floors" : q.floorCount == 1 ? "1 Floor" : q.floorCount + " Floors", "How many floors: any number its settings allow, or this many."), FocusType.Passive, EditorStyles.miniPullDown))
            {
                var menu = new GenericMenu();
                for (int n = 0; n <= 8; n++)
                {
                    int to = n;
                    menu.AddItem(new GUIContent(n == 0 ? "As Many As It Likes" : n.ToString()), q.floorCount == n, () => Change(() => q.floorCount = to));
                }
                menu.DropDown(floors);
            }
            Rect kind = SMEditorGUI.Middle(row.Left(Mathf.Clamp(row.rest.width - 110f, 80f, 130f)));
            if (EditorGUI.DropdownButton(kind, SMEditorGUI.Text(q.overrideStyle ? "Only " + DungeonWords.Of(q.style) : "Any Layout", "How the floors are laid out: as its settings say, or all of them like this."), FocusType.Passive, EditorStyles.miniPullDown))
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent("As Its Settings Say"), !q.overrideStyle, () => Change(() => q.overrideStyle = false));
                menu.AddSeparator("");
                foreach (FloorStyle s in DungeonWords.Styles)
                {
                    FloorStyle to = s;
                    menu.AddItem(new GUIContent("Only " + DungeonWords.Of(s)), q.overrideStyle && q.style == s, () => Change(() =>
                    {
                        q.overrideStyle = true;
                        q.style = to;
                    }));
                }
                menu.DropDown(kind);
            }
            GUI.Label(row.Left(50f, 0f), SMEditorGUI.Text("Difficulty", "1 = normal. More mobs and better chests from there on."), SMEditorGUI.MutedLine);
            q.difficulty = Mathf.Clamp(EditorGUI.FloatField(SMEditorGUI.Middle(row.Left(34f)), q.difficulty), 0.1f, 10f);
        }

        private void Change(Action what)
        {
            what();
            repaint();
        }

        private static string[] sizeNames;

        private static string[] SizeNames() => sizeNames ??= Enum.GetNames(typeof(SizeClass));

        // ------------------------------------------------------------------ what is on the map

        private static readonly (PreviewMode mode, string name, string tip)[] modes =
        {
            (PreviewMode.Roles, "Rooms", "By what the rooms are."),
            (PreviewMode.Distance, "The Way In", "By how far it is from the way in: green is near, purple far. Red can't be reached."),
            (PreviewMode.Ceilings, "Ceilings", "By how high they are: dark is low, bright is high."),
            (PreviewMode.Heights, "Ground", "By how high the ground is: blue is low, yellow is high."),
            (PreviewMode.WallDistance, "Width", "By how much room there is: dark is narrow, bright is wide."),
            (PreviewMode.Styles, "Walls", "By what they are: masonry, ruins, natural rock."),
            (PreviewMode.Zones, "Zones", "By the zones of a hybrid floor."),
        };

        private void DrawMarks()
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 19f));
            (PreviewMode mode, string name, string tip) now = modes.First(m => m.mode == map.Mode);
            Rect by = row.Left(Mathf.Min(104f, row.rest.width * 0.26f));
            if (EditorGUI.DropdownButton(by, SMEditorGUI.Text(now.name, "What the map is coloured by. " + now.tip), FocusType.Passive, EditorStyles.miniPullDown))
            {
                var menu = new GenericMenu();
                foreach ((PreviewMode mode, string name, string tip) m in modes)
                    menu.AddItem(new GUIContent(m.name), map.Mode == m.mode, () => Change(() => map.Mode = m.mode));
                menu.DropDown(by);
            }
            const int count = 6;
            float w = Mathf.Min(66f, row.rest.width / count);
            bool Mark(int i, bool on, string name, string tip)
            {
                GUIStyle style = i == 0 ? EditorStyles.miniButtonLeft : i == count - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                return GUI.Toggle(new Rect(row.rest.x + i * w, row.rest.y, w, row.rest.height), on, SMEditorGUI.Text(name, tip), style);
            }
            map.Names = Mark(0, map.Names, "Names", "What the rooms are called.");
            map.Path = Mark(1, map.Path, "Way", "The way from the entrance to the exit.");
            void Things(int i, PreviewThings what, string name, string tip)
            {
                bool on = (map.Things & what) != 0;
                if (Mark(i, on, name, tip) != on)
                    map.Things ^= what;
            }
            Things(2, PreviewThings.Mobs, "Mobs", "Red dots; the boss dark red, nests green.");
            Things(3, PreviewThings.Chests, "Chests", "Gold dots.");
            Things(4, PreviewThings.Mechanics, "Traps...", "Traps (orange), keys (yellow), gates, levers, portals, teleporters.");
            Things(5, PreviewThings.Props, "Props", "Furniture and lamps: grey and pale dots.");
        }

        // ------------------------------------------------------------------ the room

        private void DrawRoom(float height)
        {
            if (map.Layout == null)
                return;
            // The picture follows the map, and the map the picture.
            rooms.Set(map.Dungeon, map.Floor);
            if (rooms.Layout == map.Layout && Event.current.type == EventType.Layout)
            {
                if (map.Chosen != followed && map.Chosen != null)
                {
                    if (rooms.Show(map.Chosen))
                        followed = map.Chosen;
                }
                else if (rooms.Shown != null && rooms.Shown != map.Chosen && rooms.Shown.Floor == map.Floor)
                {
                    map.Choose(rooms.Shown);
                    followed = rooms.Shown;
                }
            }
            Area a = map.Chosen;
            if (SMEditorGUI.Section("Test.Inside", a != null ? "Inside: " + DungeonWords.Of(a) : "Inside", null, true, "The room that was clicked on the map, as in the game."))
            {
                rooms.DrawBar();
                rooms.Draw(EditorGUILayout.GetControlRect(false, height));
                SMEditorGUI.Caption(rooms.Caption);
            }
            if (a == null)
                return;
            if (!SMEditorGUI.Section("Test.Contents", "What Is In It", Count(a)))
                return;
            string meaning = a.Role != AreaRole.None && a.Role != AreaRole.Custom ? DungeonWords.Meaning(a.Role) : !string.IsNullOrEmpty(a.Tag) ? DungeonWords.MeaningOf(a.Tag) : null;
            SMEditorGUI.Explain($"{DungeonWords.Sentence(a, map.Layout.CellSize)}. {meaning}");
            if (showRoom != null || showProps != null)
            {
                var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
                if (showRoom != null && (a.Role != AreaRole.None || !string.IsNullOrEmpty(a.Tag)) && GUI.Button(row.Left(110f), SMEditorGUI.Text("Settings Of It", "How often there is such a room, where, how large..."), EditorStyles.miniButton))
                    showRoom(a.Role, a.Tag);
                if (showProps != null && GUI.Button(row.Left(110f), SMEditorGUI.Text("Props Of It", "Everything that may stand in such a room."), EditorStyles.miniButton))
                    showProps(a.Role, a.Tag);
            }
            DrawThings();
        }

        /// <summary>Things of one sort in the chosen room.</summary>
        private sealed class Thing
        {
            public string Name;
            public PreviewThings Sort;
            public int Count;
            public Func<Texture> Picture;
        }

        private readonly List<Thing> things = new List<Thing>();
        private (int version, Area area) listed;

        private string Count(Area a)
        {
            if (listed.version != map.Dungeon.Version || listed.area != a)
            {
                listed = (map.Dungeon.Version, a);
                ListThings(a);
            }
            int mobs = things.Where(t => t.Sort == PreviewThings.Mobs).Sum(t => t.Count), chests = things.Where(t => t.Sort == PreviewThings.Chests).Sum(t => t.Count), all = things.Sum(t => t.Count);
            string Say(int n, string one) => n == 0 ? "" : n == 1 ? $"1 {one}, " : $"{n} {one}s, ";
            return $"{Say(mobs, "mob")}{Say(chests, "chest")}{all - mobs - chests} other things";
        }

        private void ListThings(Area a)
        {
            things.Clear();
            CompiledProfile c = map.Dungeon.Compiled;
            PropLook look = PropLook.Of(c.Type, c.Theme);
            var known = new Dictionary<string, Thing>();
            foreach (Placement p in map.Layout.Placements)
            {
                if (p.Floor != a.Floor || p.Area != a.Id || p.Kind == PlacementKind.RoomController)
                    continue;
                (string name, GameObject prefab, DungeonPrimitive model) = p.Table switch
                {
                    PlacementTable.Encounters when p.Entry >= 0 && p.Entry < c.Encounters.Count => (c.Encounters[p.Entry].Name, c.Encounters[p.Entry].Prefab, c.Encounters[p.Entry].Placeholder),
                    PlacementTable.Loot when p.Entry >= 0 && p.Entry < c.Loot.Count => (c.Loot[p.Entry].Name, c.Loot[p.Entry].Prefab, c.Loot[p.Entry].Placeholder),
                    PlacementTable.Props when p.Entry >= 0 && p.Entry < c.Props.Count => (c.Props[p.Entry].Name, c.Props[p.Entry].Prefab, c.Props[p.Entry].Placeholder),
                    _ => (DungeonWords.Of(p.Kind), null, SignOf(p.Kind)),
                };
                if (string.IsNullOrEmpty(name))
                    name = DungeonWords.Of(p.Kind);
                PreviewThings sort = DungeonPreviewTexture.ThingsOf(p.Kind);
                string key = sort + name;
                if (!known.TryGetValue(key, out Thing t))
                {
                    BuiltInDoor door = DoorOf(p.Kind);
                    known[key] = t = new Thing
                    {
                        Name = p.Kind == PlacementKind.Boss ? name + " (boss)" : name, Sort = sort,
                        Picture = prefab != null ? () => PropPictures.Of(prefab) : door != BuiltInDoor.None ? () => PropPictures.Of(door, look) : model != DungeonPrimitive.None ? () => PropPictures.Of(model, 0, look) : (Func<Texture>)(() => null),
                    };
                    things.Add(t);
                }
                t.Count++;
            }
            int Rank(PreviewThings s) => s == PreviewThings.Mobs ? 0 : s == PreviewThings.Chests ? 1 : s == PreviewThings.Mechanics ? 2 : 3;
            things.Sort((x, y) => Rank(x.Sort) != Rank(y.Sort) ? Rank(x.Sort).CompareTo(Rank(y.Sort)) : x.Count != y.Count ? y.Count.CompareTo(x.Count) : string.CompareOrdinal(x.Name, y.Name));
        }

        private static DungeonPrimitive SignOf(PlacementKind kind) => kind switch
        {
            PlacementKind.EntrancePortal => DungeonPrimitive.EntrancePortal,
            PlacementKind.ExitPortal => DungeonPrimitive.ExitPortal,
            PlacementKind.Key => DungeonPrimitive.Key,
            PlacementKind.Switch => DungeonPrimitive.PressurePlate,
            PlacementKind.Teleporter => DungeonPrimitive.Teleporter,
            PlacementKind.MovingPlatform => DungeonPrimitive.MovingPlatform,
            PlacementKind.Tripwire => DungeonPrimitive.Tripwire,
            PlacementKind.ArrowLauncher => DungeonPrimitive.DartTrap,
            PlacementKind.Lever => DungeonPrimitive.Lever,
            PlacementKind.Nest => DungeonPrimitive.Nest,
            _ => DungeonPrimitive.None,
        };

        private static BuiltInDoor DoorOf(PlacementKind kind) => kind switch
        {
            PlacementKind.Gate => BuiltInDoor.Gate,
            PlacementKind.LockedDoor => BuiltInDoor.VaultDoor,
            PlacementKind.Shortcut => BuiltInDoor.ShortcutDoor,
            PlacementKind.ShiftingWall => BuiltInDoor.ShiftingWall,
            _ => BuiltInDoor.None,
        };

        private void DrawThings()
        {
            float width = SMEditorGUI.Width;
            int columns = width > 420f ? 2 : 1, lines = (things.Count + columns - 1) / columns;
            Rect area = EditorGUILayout.GetControlRect(false, lines * 26f);
            float w = area.width / columns;
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                var r = new Rect(area.x + i / lines * w, area.y + i % lines * 26f, w - 6f, 25f);
                var row = new SMEditorGUI.Row(r);
                PropPictures.Draw(row.Left(24f, 6f), t.Picture());
                SMEditorGUI.Paint(new Rect(r.x, r.y, 2f, 24f), t.Sort == PreviewThings.Mobs ? SMEditorGUI.Bad : t.Sort == PreviewThings.Chests ? SMEditorGUI.Warn : t.Sort == PreviewThings.Mechanics ? SMEditorGUI.Accent : Color.clear);
                GUI.Label(row.Right(34f), t.Count > 1 ? "× " + t.Count : "", SMEditorGUI.MutedRight);
                GUI.Label(row.rest, SMEditorGUI.Text(t.Name, t.Name), SMEditorGUI.RowName);
            }
        }

        // ------------------------------------------------------------------ what it comes to

        private (int version, int floor, int cell) detailed = (-1, -1, -1);
        private string details;

        /// <summary>Everything the generator knows about the cell under the mouse.</summary>
        private string Details(DungeonLayout l)
        {
            var now = (map.Dungeon.Version, map.Floor, map.CellUnder);
            if (details != null && now == detailed)
                return details;
            detailed = now;
            FloorLayout f = map.Shown;
            TileGrid g = f.Grid;
            int c = map.CellUnder;
            if (c < 0 || c >= g.Count)
                return details = "Move the mouse over the map.";
            var text = new StringBuilder();
            text.AppendLine($"Cell ({g.X(c)}, {g.Y(c)}): {g.Type[c]}, flags: {g.Flags[c]}");
            if (g.IsWalkable(c))
            {
                int steps = f.DistanceFromArrival != null ? f.DistanceFromArrival[c] : -1;
                text.AppendLine($"Ground at {g.FloorHeight[c]:0.00} m, ceiling at {g.CeilingHeight[c]:0.00} m, {(f.WallDistance != null ? f.WallDistance[c] : 0f):0.0} cells to a wall");
                text.AppendLine(steps < 0 ? "Can't be reached on foot" : $"{steps} cells to walk from where one arrives, {f.GlobalDistanceOffset + steps} from the entrance");
            }
            Area a = f.AreaAt(c);
            if (a != null)
            {
                text.AppendLine(a.ToString());
                text.AppendLine($"Style {a.Style}, depth {a.Depth}, progress {a.Progress:0.00}, main path: {a.OnMainPath}, dead end: {a.IsLeaf}, hub: {a.IsHub}");
                text.Append($"{a.Connections.Count} connections, {a.Links.Count} stairs or drops, openness {a.Openness:0.00}, difficulty {a.Difficulty:0.00}");
            }
            else if (g.Connection[c] >= 0)
                text.Append(f.Connections[g.Connection[c]].ToString());
            return details = text.ToString();
        }

        private void DrawFigures()
        {
            DungeonLayout l = map.Layout;
            if (l != null && SMEditorGUI.Section("Test.Dungeon", "This Dungeon", $"made in {map.Dungeon.Took:0} ms"))
            {
                int line = 0;
                float way = DungeonFigures.WayThrough(l);
                DungeonTrial.Line(line++, "Floors", string.Join(", ", l.Floors.Select(f => DungeonWords.Of(f.Spec.Style) + (f.Spec.Modifier != FloorModifier.None ? " (" + DungeonWords.Of(f.Spec.Modifier).ToLowerInvariant() + ")" : ""))));
                DungeonTrial.Line(line++, "Rooms", $"{l.Floors.Sum(f => f.Areas.Count)}, {l.Floors.Sum(f => f.Areas.Count(a => a.Role > AreaRole.DropLanding))} of them special");
                DungeonTrial.Line(line++, "From the entrance to the exit", $"{way:#,0} m, about {Mathf.Max(1f, way / 3f / 60f):0} min without a stop");
                DungeonTrial.Line(line++, "Mobs", DungeonFigures.Of(l, PreviewThings.Mobs).ToString("#,0"));
                DungeonTrial.Line(line++, "Chests", DungeonFigures.Of(l, PreviewThings.Chests).ToString("#,0"));
                DungeonTrial.Line(line++, "Traps, keys, gates...", DungeonFigures.Of(l, PreviewThings.Mechanics).ToString("#,0"));
                DungeonTrial.Line(line, "Props", DungeonFigures.Of(l, PreviewThings.Props).ToString("#,0"));
                foreach (string w in map.Dungeon.Compiled.Warnings.Distinct().Take(6))
                    SMEditorGUI.Explain("<color=#d9a340>●</color> " + w);
            }
            if (l != null && SMEditorGUI.Section("Test.Cell", "The Cell Under The Mouse", null, false, "What the generator knows about the place under the mouse: for looking into a dungeon that came out wrong."))
            {
                GUILayout.Label(Details(l), SMEditorGUI.Muted, GUILayout.MinHeight(104f));
                if (l.Report.Warnings.Count > 0)
                    SMEditorGUI.Explain("What did not work out at first (the dungeon is whole all the same):\n" + string.Join("\n", l.Report.Warnings.Distinct().Take(8)));
            }
            if (!SMEditorGUI.Section("Test.Many", "Many Dungeons", trial != null ? $"{trial.Made} of {trial.Count} made" : null, true, "Makes many dungeons and counts what is in them: whether the settings always work, and how often there is what."))
                return;
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
            many = Mathf.Clamp(EditorGUI.IntField(SMEditorGUI.Middle(row.Left(46f)), many), 1, 2000);
            GUI.Label(row.Left(60f), "dungeons", SMEditorGUI.MutedLine);
            if (GUI.Button(row.Left(80f), SMEditorGUI.Text("Try Them", "Makes them one after the other, from this seed on."), EditorStyles.miniButton))
            {
                trial = DungeonTrial.Run(profile, map.Dungeon.Request, many);
                GUIUtility.ExitGUI();
            }
            trial?.Draw();
        }
    }

    /// <summary>A test dungeon that is built into the open scene.</summary>
    internal static class DungeonSceneBuild
    {
        private const string Name = "Dungeon Preview (editor)";

        private static GameObject Built => GameObject.Find(Name);
        public static bool Exists => Built != null;

        public static void Build(DungeonProfile profile, DungeonRequest request)
        {
            Clear();
            var go = new GameObject(Name);
            Undo.RegisterCreatedObjectUndo(go, "Build dungeon preview");
            var manager = go.AddComponent<DungeonManager>();
            manager.profile = profile;
            try
            {
                DungeonInstance instance = manager.GenerateImmediate(request);
                Selection.activeGameObject = instance.gameObject;
                SceneView.lastActiveSceneView?.Frame(new Bounds(instance.PlayerSpawn.position, Vector3.one * 30f), false);
            }
            catch (DungeonGenerationException e)
            {
                Clear();
                EditorUtility.DisplayDialog("Build in scene", "No dungeon could be made with these settings.\n\n" + e.Message, "OK");
            }
        }

        public static void Clear()
        {
            GameObject existing = Built;
            if (existing == null)
                return;
            // OnDestroy doesn't run in edit mode: release the generated meshes and materials first.
            var manager = existing.GetComponent<DungeonManager>();
            if (manager != null)
                manager.Clear();
            Undo.DestroyObjectImmediate(existing);
        }
    }
}
#endif
