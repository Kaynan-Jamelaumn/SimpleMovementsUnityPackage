#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>Inspector of a dungeon theme: a real room in its look on top, everything it is made of below (see <see cref="DungeonThemeView"/>).</summary>
    [CustomEditor(typeof(DungeonTheme))]
    public sealed class DungeonThemeEditor : Editor
    {
        private DungeonThemeView view;
        private UsedBy users;

        private void OnEnable()
        {
            view = new DungeonThemeView(Repaint);
            users = new UsedBy(target, p => p.theme, (p, t) => p.theme = (DungeonTheme)t);
        }

        private void OnDisable() => view?.Dispose();

        public override void OnInspectorGUI()
        {
            view.Set((DungeonTheme)target, users.First);
            view.Draw();
            users.Draw();
        }
    }

    /// <summary>
    /// How a dungeon looks, with rooms to look round in while one changes it: surfaces, light and air, doors and other special
    /// objects, what dresses the walls, pieces of one's own. Every prefab is checked against the place it goes to, and what does
    /// not fit can be put right with a click.
    /// </summary>
    internal sealed class DungeonThemeView : IDisposable
    {
        // ------------------------------------------------------------------ what a theme is made of

        private static readonly (string material, string color, string name)[]
            built = { ("builtFloor", "builtFloorColor", "Floors"), ("builtWall", "builtWallColor", "Walls"), ("builtCeiling", "builtCeilingColor", "Ceilings") },
            caves = { ("caveFloor", "caveFloorColor", "Floors"), ("caveWall", "caveWallColor", "Walls"), ("caveCeiling", "caveCeilingColor", "Ceilings") },
            others = { ("stairs", "stairsColor", "Stairs"), ("trim", "trimColor", "Door Frames"), ("liquid", "liquidColor", "Water"), ("voidMaterial", "voidColor", "Depths") };

        /// <summary>A place for a prefab.</summary>
        private sealed class Slot
        {
            public readonly string Field, Name, Without;
            public readonly PieceNeeds Needs;
            /// <summary>What stands there without a prefab: a built-in model, something made to measure, or a piece of the architecture of the kind of dungeon.</summary>
            public readonly DungeonPrimitive Model;
            public readonly BuiltInDoor Door;
            public readonly WallPart? Part;

            public Slot(string field, string name, PieceNeeds needs, string without, DungeonPrimitive model = DungeonPrimitive.None, BuiltInDoor door = BuiltInDoor.None)
            {
                Field = field;
                Name = name;
                Needs = needs;
                Without = without;
                Model = model;
                Door = door;
            }

            public Slot(string field, string name, WallPart part, PieceNeeds needs, string without) : this(field, name, needs, without) => Part = part;
        }

        private static readonly Slot[]
            doors =
            {
                new Slot("door", "Door", PieceNeeds.Doorway, "Built in: suits the kind of dungeon.", door: BuiltInDoor.Door),
                new Slot("doubleDoor", "Double Door", PieceNeeds.Doorway, "Built in: suits the kind of dungeon.", door: BuiltInDoor.DoubleDoor),
                new Slot("gate", "Gate", PieceNeeds.Doorway, "Built in: shuts rooms during fights.", door: BuiltInDoor.Gate),
                new Slot("lockedDoor", "Vault Door", PieceNeeds.Doorway, "Built in: opens with the vault's key.", door: BuiltInDoor.VaultDoor),
                new Slot("shortcutDoor", "Shortcut Door", PieceNeeds.Doorway, "Built in: opens from one side only.", door: BuiltInDoor.ShortcutDoor),
                new Slot("secretDoor", "Secret Door", PieceNeeds.Doorway, "Built in: a block of the wall itself."),
                new Slot("shiftingWall", "Shifting Wall", PieceNeeds.Doorway, "Built in: rises out of a labyrinth's floor.", door: BuiltInDoor.ShiftingWall),
            },
            portals =
            {
                new Slot("entrancePortal", "Way In", PieceNeeds.Foot, "Built in.", DungeonPrimitive.EntrancePortal),
                new Slot("exitPortal", "Way Out", PieceNeeds.Foot, "Built in.", DungeonPrimitive.ExitPortal),
                new Slot("teleporter", "Teleport Pad", PieceNeeds.Middle, "Built in.", DungeonPrimitive.Teleporter),
                new Slot("magicPainting", "Magic Painting", PieceNeeds.OnWall | PieceNeeds.Raised, "Built in: in galleries.", DungeonPrimitive.MagicPainting),
            },
            things =
            {
                new Slot("key", "Vault Key", PieceNeeds.None, "Built in.", DungeonPrimitive.Key),
                new Slot("pressurePlate", "Pressure Plate", PieceNeeds.Middle, "Built in: of puzzles.", DungeonPrimitive.PressurePlate),
                new Slot("lever", "Lever", PieceNeeds.Back, "Built in: opens doors, shuts gas off.", DungeonPrimitive.Lever),
                new Slot("standingLever", "Lever On A Post", PieceNeeds.None, "The lever above, on a plain post.", door: BuiltInDoor.StandingLever),
                new Slot("tripwire", "Tripwire", PieceNeeds.Foot | PieceNeeds.Centred, "Built in.", DungeonPrimitive.Tripwire),
                new Slot("arrowLauncher", "Arrow Launcher", PieceNeeds.Foot | PieceNeeds.Raised | PieceNeeds.Back, "Built in: what a tripwire sets off.", DungeonPrimitive.DartTrap),
                new Slot("nest", "Nest", PieceNeeds.Middle | PieceNeeds.Collider, "Built in.", DungeonPrimitive.Nest),
                new Slot("movingPlatform", "Moving Platform", PieceNeeds.Top | PieceNeeds.Centred | PieceNeeds.CentredDeep | PieceNeeds.Collider, "Built in: across chasms.", DungeonPrimitive.MovingPlatform),
                new Slot("climb", "Climbing Root", PieceNeeds.Middle, "Built in: in climb shafts.", door: BuiltInDoor.ClimbingRoot),
            },
            onWalls =
            {
                new Slot("wallBase", "Foot Of The Walls", WallPart.Foot, PieceNeeds.OnWall | PieceNeeds.Readable | PieceNeeds.Module, "None (a plinth, one module wide)."),
                new Slot("wallBand", "Band On The Walls", WallPart.Band, PieceNeeds.OnWall | PieceNeeds.Trailing | PieceNeeds.Readable | PieceNeeds.Module, "None (a frieze above the doors)."),
                new Slot("wallTop", "Top Of The Walls", WallPart.Top, PieceNeeds.Top | PieceNeeds.Centred | PieceNeeds.Back | PieceNeeds.Readable | PieceNeeds.Module, "None (a cornice, one module wide)."),
                new Slot("pilaster", "Half Columns", WallPart.HalfColumn, PieceNeeds.OnWall | PieceNeeds.Readable, "None (between a room's bays)."),
                new Slot("ceilingBeam", "Ceiling Beams", WallPart.Beam, PieceNeeds.Top | PieceNeeds.Centred | PieceNeeds.CentredDeep | PieceNeeds.Readable, "None (between half columns)."),
                new Slot("wallCorner", "Corners", WallPart.Corner, PieceNeeds.Foot | PieceNeeds.Readable, "None (on corners that stick out)."),
                new Slot("pillar", "Pillars", WallPart.Pillar, PieceNeeds.Middle | PieceNeeds.Readable, "Built from the walls' material."),
                new Slot("doorFrame", "Door Frame", WallPart.DoorFrame, PieceNeeds.Middle | PieceNeeds.Readable, "Built from the door frames' material."),
                new Slot("doubleDoorFrame", "Wide Door Frame", WallPart.WideDoorFrame, PieceNeeds.Middle | PieceNeeds.Readable, "Built from the door frames' material."),
            },
            tiles =
            {
                new Slot("floorTile", "Floor Tile *", PieceNeeds.Top | PieceNeeds.Centred | PieceNeeds.CentredDeep | PieceNeeds.Collider | PieceNeeds.Module, "Needed."),
                new Slot("wallSegment", "Wall Segment *", PieceNeeds.Foot | PieceNeeds.Centred | PieceNeeds.Front | PieceNeeds.Collider | PieceNeeds.Module, "Needed."),
                new Slot("ceilingTile", "Ceiling Tile", PieceNeeds.Foot | PieceNeeds.Centred | PieceNeeds.CentredDeep | PieceNeeds.Module, "None: ceilings are built from their material."),
            };

        /// <summary>What the place of a theme is called whose field that is ("doubleDoor": "Double Door").</summary>
        internal static string NameOf(string field)
        {
            foreach (Slot[] group in new[] { doors, portals, things, onWalls, tiles })
                foreach (Slot s in group)
                    if (s.Field == field)
                        return s.Name.TrimEnd('*', ' ');
            return ObjectNames.NicifyVariableName(field);
        }

        private static readonly string[]
            surfaceFields = built.Concat(caves).Concat(others).Select(s => s.color).ToArray(),
            lightFields = { "torchColor", "torchIntensity", "torchRange", "crystalColor", "portalColor", "exitPortalColor" },
            airFields = { "applyAtmosphere", "ambientLight", "fog", "fogColor", "fogDensity" };

        /// <summary>How dark it is: the ambient light's brightness and the fog.</summary>
        private static readonly (string name, float light, float fog, string tip)[] darkness =
        {
            ("Clear", 0.32f, 0.012f, "One sees well everywhere, right across large halls."),
            ("Dim", 0.17f, 0.028f, "The far end of a hall is in the dark."),
            ("Dark", 0.11f, 0.045f, "Torches matter: between them one sees shapes."),
            ("Black", 0.045f, 0.075f, "Nothing without a light."),
        };

        // ------------------------------------------------------------------ state

        private readonly Action repaint;
        private readonly DungeonRoomView rooms;
        private DungeonTheme theme;
        private DungeonProfile usedIn, shownIn;
        private DungeonType kind;
        private bool chosen;
        private SerializedObject asset;
        private PropLook look;
        private Action later;
        private Vector2 scroll;

        public DungeonThemeView(Action repaint)
        {
            this.repaint = repaint;
            rooms = new DungeonRoomView(repaint);
            PropPictures.Made += repaint;
        }

        public void Dispose()
        {
            PropPictures.Made -= repaint;
            rooms.Dispose();
        }

        /// <summary>The theme to show; <paramref name="of"/> is a dungeon that uses it (null = none is known): its rooms are shown.</summary>
        public void Set(DungeonTheme t, DungeonProfile of)
        {
            if (theme != t)
            {
                theme = t;
                asset = t != null ? new SerializedObject(t) : null;
                chosen = false;
                kind = t != null ? KindOf(t) : DungeonType.Classic;
            }
            if (shownIn == null || usedIn != of)
                shownIn = chosen ? shownIn : of;
            usedIn = of;
        }

        /// <summary>The kind of dungeon a theme that is not used yet is probably meant for: its name says so, or its colours do.</summary>
        private static DungeonType KindOf(DungeonTheme t)
        {
            string name = new string(t.name.Where(char.IsLetter).ToArray());
            foreach (DungeonType type in DungeonWords.Types)
                if (name.IndexOf(type.ToString(), StringComparison.OrdinalIgnoreCase) >= 0)
                    return type;
            var other = ScriptableObject.CreateInstance<DungeonTheme>();
            try
            {
                foreach (DungeonType type in DungeonWords.Types)
                {
                    DungeonTypes.ApplyTheme(other, type);
                    if (other.builtWallColor == t.builtWallColor && other.fogColor == t.fogColor && other.torchColor == t.torchColor && other.caveWallColor == t.caveWallColor)
                        return type;
                }
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
            return DungeonType.Classic;
        }

        private DungeonType ShownKind => shownIn != null ? DungeonTypes.Of(shownIn) : kind;

        // ------------------------------------------------------------------ all of it

        public void Draw()
        {
            if (theme == null)
                return;
            Begin();
            DrawRooms(false);
            DrawSettings();
            End();
        }

        /// <summary>The room at the left, as large as there is space, and the settings at the right.</summary>
        public void DrawSideBySide(float width, float height)
        {
            if (theme == null)
                return;
            Begin();
            float left = Mathf.Round(Mathf.Max(width * 0.45f, width - 480f));
            using (new EditorGUILayout.HorizontalScope(GUILayout.Height(height)))
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(left)))
                using (new SMEditorGUI.Column(left - 6f))
                    DrawRooms(true);
                GUILayout.Space(6f);
                scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.ExpandWidth(true));
                using (new SMEditorGUI.Column(width - left - 34f))
                    DrawSettings();
                EditorGUILayout.EndScrollView();
            }
            End();
        }

        private void Begin()
        {
            asset.Update();
            look = PropLook.Of(ShownKind, theme);
        }

        private void End()
        {
            asset.ApplyModifiedProperties();
            Action now = later;
            later = null;
            now?.Invoke();
        }

        private void DrawSettings()
        {
            DrawSurfaces();
            DrawLight();
            DrawDoors();
            DrawWalls();
            DrawTiles();
        }

        private void DrawRooms(bool fill)
        {
            Rect line = EditorGUILayout.GetControlRect();
            var row = new SMEditorGUI.Row(line);
            Rect take = row.Right(Mathf.Min(136f, line.width * 0.45f));
            if (EditorGUI.DropdownButton(take, SMEditorGUI.Text("Look Like...", "Takes over the colours, the lights or the air of a kind of dungeon."), FocusType.Passive))
                LookMenu(take);
            if (EditorGUI.DropdownButton(row.rest, SMEditorGUI.Text("Shown In: " + (shownIn != null ? shownIn.name : DungeonWords.Of(kind)), "Whose rooms the picture shows: a dungeon of yours, or any one of a kind."), FocusType.Passive))
                ShowMenu(row.rest);

            rooms.Set(shownIn, kind, theme);
            rooms.DrawBar();
            float width = SMEditorGUI.Width;
            rooms.Draw(fill ? EditorGUILayout.GetControlRect(false, 150f, GUILayout.ExpandHeight(true)) : EditorGUILayout.GetControlRect(false, Mathf.Clamp(width * 0.56f, 150f, 400f)));
            SMEditorGUI.Caption(rooms.Caption);
        }

        private void ShowMenu(Rect under)
        {
            var menu = new GenericMenu();
            foreach (DungeonProfile p in SMEditorGUI.All<DungeonProfile>())
            {
                DungeonProfile of = p;
                menu.AddItem(new GUIContent((p.theme == theme ? "" : "Other Dungeons/") + p.name.Replace('/', '-')), shownIn == of, () => ShowIn(of, kind));
            }
            menu.AddSeparator("");
            foreach (DungeonType t in DungeonWords.Types)
            {
                DungeonType type = t;
                menu.AddItem(new GUIContent("Any/" + DungeonWords.Of(type)), shownIn == null && kind == type, () => ShowIn(null, type));
            }
            menu.DropDown(under);
        }

        private void ShowIn(DungeonProfile of, DungeonType type)
        {
            shownIn = of;
            kind = type;
            chosen = of != null;
            usedIn = of != null ? usedIn : null;
            repaint();
        }

        private void LookMenu(Rect under)
        {
            var menu = new GenericMenu();
            void Add(string group, string[] fields)
            {
                foreach (DungeonType t in DungeonWords.Types)
                {
                    DungeonType type = t;
                    menu.AddItem(new GUIContent($"{group}/{DungeonWords.Of(type)}"), false, () => TakeLook(type, fields));
                }
            }
            Add("Everything", surfaceFields.Concat(lightFields).Concat(airFields).ToArray());
            Add("Only The Surfaces", surfaceFields);
            Add("Only The Lights", lightFields);
            Add("Only The Air", airFields);
            menu.DropDown(under);
        }

        /// <summary>Takes over some of a kind's look; materials and prefabs stay.</summary>
        private void TakeLook(DungeonType type, string[] fields)
        {
            var from = ScriptableObject.CreateInstance<DungeonTheme>();
            try
            {
                DungeonTypes.ApplyTheme(from, type);
                var source = new SerializedObject(from);
                asset.Update();
                foreach (string f in fields)
                    asset.CopyFromSerializedProperty(source.FindProperty(f));
                asset.ApplyModifiedProperties();
                if (shownIn == null)
                    kind = type;
            }
            finally
            {
                Object.DestroyImmediate(from);
            }
            repaint();
        }

        // ------------------------------------------------------------------ surfaces

        private void DrawSurfaces()
        {
            int own = built.Concat(caves).Concat(others).Count(s => asset.FindProperty(s.material).objectReferenceValue != null);
            if (!SMEditorGUI.Section("Theme.Surfaces", "Walls, Floors, Ceilings", own == 0 ? "plain colours" : own == 1 ? "1 material" : own + " materials",
                    tooltip: "What the generated floors, walls and ceilings are made of. Drop a material on a line, or a texture: that makes a material of it."))
                return;
            Group("Built Rooms", built);
            Group("Caves", caves);
            Group("Everywhere", others);
            if (own > 0)
            {
                Rect r = EditorGUILayout.GetControlRect();
                SerializedProperty p = asset.FindProperty("textureScale");
                r = EditorGUI.PrefixLabel(r, SMEditorGUI.Text("One Texture Is", TooltipOf(p.name)));
                var row = new SMEditorGUI.Row(r);
                SMEditorGUI.Number(row.Left(48f), p, TooltipOf(p.name));
                GUI.Label(row.rest, "metres wide", SMEditorGUI.MutedLine);
                p.floatValue = Mathf.Max(0.1f, p.floatValue);
            }
        }

        private void Group(string title, (string material, string color, string name)[] surfaces)
        {
            GUILayout.Label(title, EditorStyles.miniBoldLabel);
            foreach ((string material, string color, string name) in surfaces)
            {
                SerializedProperty m = asset.FindProperty(material), c = asset.FindProperty(color);
                Rect r = EditorGUILayout.GetControlRect(false, 20f);
                List<Object> dropped = SMEditorGUI.Dropped<Object>(r, o => o is Material || o is Texture2D, "t:Material t:Texture2D");
                if (dropped != null)
                {
                    // (A folder of a texture pack holds normal maps and masks too: a material comes first, then what looks like the colour.)
                    Object best = dropped.Find(o => o is Material) ?? dropped.Find(IsColorMap) ?? dropped[0];
                    if (best is Material own)
                        m.objectReferenceValue = own;
                    else
                        later += () => MaterialOf((Texture2D)best, material, name);
                }
                var row = new SMEditorGUI.Row(r);
                var set = m.objectReferenceValue as Material;
                Rect picture = row.Left(20f, 6f);
                if (set != null)
                    PropPictures.Draw(picture, AssetPreview.GetAssetPreview(set) ?? (Texture)AssetPreview.GetMiniThumbnail(set));
                else
                    SMEditorGUI.Paint(picture, Opaque(c.colorValue));
                GUI.Label(row.Left(Mathf.Clamp(r.width * 0.28f, 64f, 130f)), SMEditorGUI.Text(name, TooltipOf(material)), SMEditorGUI.RowName);
                using (new EditorGUI.DisabledScope(set != null))
                    Color(SMEditorGUI.Middle(row.Right(54f)), c, set != null ? "Not used: there is a material." : TooltipOf(color));
                EditorGUI.ObjectField(SMEditorGUI.Middle(row.rest), m, GUIContent.none);
            }
        }

        private static bool IsColorMap(Object o)
        {
            string n = o.name.ToLowerInvariant();
            foreach (string w in new[] { "albedo", "basecolor", "base_color", "diffuse", "diff", "color", "_col" })
                if (n.Contains(w))
                    return true;
            return false;
        }

        private static readonly string[] normalWords = { "normal", "_nrm", "_nor", "_n." };

        /// <summary>A material with this texture on it, saved beside the theme, on the surface it was dropped on.</summary>
        private void MaterialOf(Texture2D texture, string field, string name)
        {
            var m = new Material(UnityVersionCompat.DefaultLitShader) { mainTexture = texture, color = UnityEngine.Color.white };
            foreach (string smooth in new[] { "_Smoothness", "_Glossiness" })
                if (m.HasProperty(smooth))
                    m.SetFloat(smooth, 0.15f);
            // The normal map of the same set, if it lies beside it.
            string path = AssetDatabase.GetAssetPath(texture);
            if (!string.IsNullOrEmpty(path) && m.HasProperty("_BumpMap"))
            {
                string start = NameWithoutKind(texture.name);
                foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { path.Substring(0, path.LastIndexOf('/')) }))
                {
                    var t = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(guid));
                    if (t == null || t == texture || !t.name.StartsWith(start, StringComparison.OrdinalIgnoreCase) || !normalWords.Any(w => (t.name + ".").IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                        continue;
                    m.SetTexture("_BumpMap", t);
                    m.EnableKeyword("_NORMALMAP");
                    break;
                }
            }
            string folder = AssetDatabase.GetAssetPath(theme);
            folder = string.IsNullOrEmpty(folder) ? SMAssetsEditor.Folder(SMAssets.Dungeons) : folder.Substring(0, folder.LastIndexOf('/'));
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{SMAssetsEditor.CleanFileName(texture.name)}.mat"));
            asset.Update();
            asset.FindProperty(field).objectReferenceValue = m;
            asset.ApplyModifiedProperties();
        }

        /// <summary>"Stone_Wall_01" of "Stone_Wall_01_Albedo".</summary>
        private static string NameWithoutKind(string name)
        {
            int cut = name.LastIndexOfAny(new[] { '_', '-', ' ' });
            return cut > 2 && IsKind(name.Substring(cut + 1)) ? name.Substring(0, cut) : name;
        }

        private static bool IsKind(string word) =>
            word.Length < 12 && new[] { "albedo", "basecolor", "color", "col", "diffuse", "diff", "d", "a", "bc", "c", "base" }.Contains(word.ToLowerInvariant());

        // ------------------------------------------------------------------ light and air

        private void DrawLight()
        {
            SerializedProperty air = asset.FindProperty("applyAtmosphere"), fog = asset.FindProperty("fog"), density = asset.FindProperty("fogDensity");
            string sight = !air.boolValue ? "the scene's own air" : !fog.boolValue || density.floatValue <= 0f ? "no fog" : $"one sees {Sight(density.floatValue)}";
            if (!SMEditorGUI.Section("Theme.Light", "Light And Air", sight))
                return;
            LightRow("Torches", "torchColor", "torchIntensity", "torchRange");
            Rect r = EditorGUILayout.GetControlRect();
            r = EditorGUI.PrefixLabel(r, SMEditorGUI.Text("Portals", "The glow of the portal players arrive through, and of the one at the end."));
            var row = new SMEditorGUI.Row(r);
            GUI.Label(row.Left(18f, 2f), "in", SMEditorGUI.MutedLine);
            Color(row.Left(54f, 10f), asset.FindProperty("portalColor"), TooltipOf("portalColor"));
            GUI.Label(row.Left(22f, 2f), "out", SMEditorGUI.MutedLine);
            Color(row.Left(54f), asset.FindProperty("exitPortalColor"), TooltipOf("exitPortalColor"));
            ColorLine("Crystals", "crystalColor");
            SMEditorGUI.Line(3f);

            Toggle("Its Own Air", air);
            if (!air.boolValue)
            {
                SMEditorGUI.Explain("Inside, the light and the fog of the scene stay as they are, the sun too.");
                return;
            }
            SerializedProperty ambient = asset.FindProperty("ambientLight");
            DrawDarkness(ambient, fog, density);
            ColorLine("Ambient Light", "ambientLight");
            Toggle("Fog", fog);
            if (!fog.boolValue)
                return;
            ColorLine("Its Colour", "fogColor");
            r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("How Thick", TooltipOf("fogDensity")));
            row = new SMEditorGUI.Row(r);
            if (row.rest.width > 190f)
                GUI.Label(row.Right(76f), Sight(density.floatValue), SMEditorGUI.MutedLine);
            Slider(row.rest, density, 0f, 0.15f, TooltipOf("fogDensity"));
        }

        /// <summary>How far one sees in squared exponential fog: until a twentieth is left of what is there.</summary>
        private static string Sight(float density) => density <= 0.0005f ? "for miles" : $"about {1.731f / density:0} m";

        private void DrawDarkness(SerializedProperty ambient, SerializedProperty fog, SerializedProperty density)
        {
            UnityEngine.Color.RGBToHSV(ambient.colorValue, out float hue, out float grey, out float bright);
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("How Dark It Is", "Sets the light between the lamps and how thick the fog is; its colours stay."));
            int now = Array.FindIndex(darkness, d => Mathf.Abs(d.light - bright) < 0.012f && Mathf.Abs(d.fog - density.floatValue) < 0.002f);
            float w = r.width / darkness.Length;
            for (int i = 0; i < darkness.Length; i++)
            {
                (string name, float light, float thick, string tip) = darkness[i];
                GUIStyle style = i == 0 ? EditorStyles.miniButtonLeft : i == darkness.Length - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                if (!GUI.Toggle(new Rect(r.x + w * i, r.y, w, r.height), i == now, SMEditorGUI.Text(name, tip), style) || i == now)
                    continue;
                ambient.colorValue = UnityEngine.Color.HSVToRGB(hue, grey, light);
                density.floatValue = thick;
                fog.boolValue = true;
            }
        }

        private void LightRow(string name, string color, string intensity, string range)
        {
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(name, TooltipOf(color)));
            Color(r, asset.FindProperty(color), TooltipOf(color));
            Line("  How Bright", intensity, 0f, 8f, null);
            Line("  Reach", range, 1f, 25f, "m");
        }

        private void Line(string name, string field, float least, float most, string unit)
        {
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(name, TooltipOf(field)));
            var row = new SMEditorGUI.Row(r);
            if (unit != null)
                GUI.Label(row.Right(14f), unit, SMEditorGUI.MutedLine);
            Slider(row.rest, asset.FindProperty(field), least, most, TooltipOf(field));
        }

        private void ColorLine(string name, string field) =>
            Color(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(name, TooltipOf(field))), asset.FindProperty(field), TooltipOf(field));

        private void Toggle(string name, SerializedProperty p)
        {
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(name, TooltipOf(p.name)));
            EditorGUI.BeginProperty(r, GUIContent.none, p);
            EditorGUI.BeginChangeCheck();
            bool value = EditorGUI.Toggle(r, p.boolValue);
            if (EditorGUI.EndChangeCheck())
                p.boolValue = value;
            EditorGUI.EndProperty();
        }

        private static void Slider(Rect r, SerializedProperty p, float least, float most, string tooltip)
        {
            EditorGUI.BeginProperty(r, GUIContent.none, p);
            EditorGUI.BeginChangeCheck();
            // (A value beyond the slider's end stays what it is until the slider is moved.)
            float value = EditorGUI.Slider(r, p.floatValue, least, Mathf.Max(most, p.floatValue));
            if (EditorGUI.EndChangeCheck())
                p.floatValue = value;
            EditorGUI.EndProperty();
            SMEditorGUI.Tip(r, tooltip);
        }

        private static void Color(Rect r, SerializedProperty p, string tooltip)
        {
            EditorGUI.BeginProperty(r, GUIContent.none, p);
            EditorGUI.BeginChangeCheck();
            Color value = EditorGUI.ColorField(r, GUIContent.none, p.colorValue);
            if (EditorGUI.EndChangeCheck())
                p.colorValue = value;
            EditorGUI.EndProperty();
            SMEditorGUI.Tip(r, tooltip);
        }

        private static Color Opaque(Color c) => new Color(c.r, c.g, c.b, 1f);

        // ------------------------------------------------------------------ prefabs

        private void DrawDoors()
        {
            int own = doors.Concat(portals).Concat(things).Count(HasOwn);
            if (!SMEditorGUI.Section("Theme.Objects", "Doors, Portals, Levers...", own == 0 ? "all built in" : own + " of your own", false,
                    "What the dungeon's mechanics look like. Everything has a built-in model; drop a prefab on a line to use that instead."))
                return;
            GUILayout.Label("Doors And Gates", EditorStyles.miniBoldLabel);
            foreach (Slot s in doors)
                Piece(s);
            if (!HasOwn(doors[0]) && !HasOwn(doors[1]) && !BuiltInDoors)
            {
                if (SMEditorGUI.Note($"The ordinary doorways of {shownIn.name} stay open: it has no doors.", MessageType.Info, "Use The Built-In Doors", "Switches on Built In Doors in the Build settings of this dungeon: every kind of dungeon has doors of its own."))
                    later += () => SMEditorGUI.Change(shownIn, "Use The Built-In Doors", () => shownIn.build.builtInDoors = true);
            }
            else if (shownIn != null && shownIn.build != null)
                SMEditorGUI.Explain($"{SMEditorGUI.Percent(shownIn.build.doorChance)} of the ordinary doorways of {shownIn.name} have a door (With A Door, on the Floors page of the Studio).");
            GUILayout.Label("Portals", EditorStyles.miniBoldLabel);
            foreach (Slot s in portals)
                Piece(s);
            GUILayout.Label("Things Players Use", EditorStyles.miniBoldLabel);
            foreach (Slot s in things)
                Piece(s);
            if (GUILayout.Button(SMEditorGUI.Text("All Built-In Models...", "A window with everything the dungeons bring along, in these colours. What is dragged from there onto a line here becomes a prefab.")))
                BuiltInModelsWindow.OpenAt(shownIn, null);
        }

        private bool HasOwn(Slot s) => asset.FindProperty(s.Field).objectReferenceValue != null;

        /// <summary>Have ordinary doorways the built-in doors where there is no prefab (new dungeons have them)?</summary>
        private bool BuiltInDoors => shownIn == null || shownIn.build == null || shownIn.build.builtInDoors;

        /// <summary>What stands in a place without a prefab.</summary>
        private string WithoutOf(Slot s)
        {
            if (s.Part != null)
                return StandsIn(s) && ModelOf(s) is BuiltInModel piece ? $"Built in: {piece.Name}{(s.Part == WallPart.HalfColumn && Architecture.Arches ? ", with arches" : "")}." : s.Without;
            if (s.Door == BuiltInDoor.DoubleDoor && HasOwn(doors[0]))
                return "None: two single doors instead.";
            return StandsIn(s) || s.Door == BuiltInDoor.StandingLever ? s.Without : "None: ordinary doorways stay open.";
        }

        /// <summary>Is the built-in model what stands there without a prefab?</summary>
        private bool StandsIn(Slot s)
        {
            switch (s.Part)
            {
                case null: break;
                // (They come from one hand, with the arches: see WallKitInfo.Fill.)
                case WallPart.HalfColumn:
                case WallPart.Beam: return fillsGaps && !HasOwn(pilaster) && !HasOwn(beam) && !asset.FindProperty("arches").boolValue;
                case WallPart.DoorFrame:
                case WallPart.WideDoorFrame: return fillsGaps && (shownIn == null || shownIn.build.doorFrames);
                default: return fillsGaps;
            }
            switch (s.Door)
            {
                case BuiltInDoor.Door: return BuiltInDoors;
                case BuiltInDoor.DoubleDoor: return BuiltInDoors && !HasOwn(doors[0]);
                case BuiltInDoor.StandingLever: return asset.FindProperty("lever").objectReferenceValue == null;
                default: return true;
            }
        }

        private BuiltInModel ModelOf(Slot s) =>
            s.Part != null ? BuiltInModel.Of(ShownKind, s.Part.Value) : s.Door != BuiltInDoor.None ? BuiltInModel.Of(s.Door) : BuiltInModel.Of(s.Model);

        /// <summary>A place for a prefab: its picture (or what stands there without one), what it is, whether it fits.</summary>
        private void Piece(Slot slot)
        {
            SerializedProperty p = asset.FindProperty(slot.Field);
            Object was = p.objectReferenceValue;
            Rect r = EditorGUILayout.GetControlRect(false, 42f);
            Take(r, p);
            var prefab = p.objectReferenceValue as GameObject;
            var row = new SMEditorGUI.Row(r);
            Rect picture = row.Left(42f, 8f);
            BuiltInModel model = ModelOf(slot);
            if (prefab != null || model == null || StandsIn(slot))
                PropPictures.Draw(picture, prefab != null ? PropPictures.Of(prefab) : model?.Picture(0, look));
            else
                PropPictures.Draw(picture, null);
            var line = new SMEditorGUI.Row(new Rect(row.rest.x, r.y + 2f, row.rest.width, 18f));
            EditorGUI.ObjectField(line.Right(Mathf.Max(96f, line.rest.width * 0.52f)), p, GUIContent.none);
            if (p.objectReferenceValue != was)
                FirstModule(slot, p.objectReferenceValue as GameObject);
            GUI.Label(line.rest, SMEditorGUI.Text(prefab != null ? $"<b>{slot.Name}</b>" : slot.Name, TooltipOf(slot.Field)), SMEditorGUI.RowName);
            var second = new SMEditorGUI.Row(new Rect(row.rest.x, r.y + 22f, row.rest.width, 18f));
            if (prefab == null && model != null)
            {
                BuiltInVersions.Button(second.Right(64f), model, look, made =>
                {
                    if (asset == null || asset.targetObject == null)
                        return;
                    asset.Update();
                    if (slot.Part != null)
                        Dress(slot, made);
                    else
                        asset.FindProperty(slot.Field).objectReferenceValue = made;
                    asset.ApplyModifiedProperties();
                    repaint();
                });
            }
            Fits(second.rest, prefab, slot.Needs, WithoutOf(slot), () => p.propertyPath);
        }

        /// <summary>
        /// The first prefab of the theme that has to be as wide as a module says how wide that is. (Later ones are compared with it:
        /// <see cref="Module"/>.)
        /// </summary>
        private void FirstModule(Slot slot, GameObject prefab)
        {
            if (prefab == null || WallModel.HasModules(theme, slot.Field))
                return;
            bool wide = (slot.Needs & PieceNeeds.Module) != 0 && !PieceFit.Of(prefab).Empty;
            if (!wide && !(slot.Part != null && WallModel.IsMade(prefab)))
                return;
            SerializedProperty module = asset.FindProperty("moduleSize");
            float before = module.floatValue, now = wide ? Mathf.Max(0.1f, Mathf.Round(PieceFit.Of(prefab).Box.Width * 100f) / 100f) : WallModel.Module;
            if (Mathf.Abs(now - before) < 0.005f)
                return;
            module.floatValue = now;
            // (Rooms with pieces of their own may have counted on the theme's size.)
            foreach (DungeonProfile p in SMEditorGUI.All<DungeonProfile>())
                if (p.theme == theme && p.roles != null && p.roles.Any(CountsOnIt))
                    SMEditorGUI.Change(p, "Keep The Size Of Its Rooms' Pieces", () =>
                    {
                        foreach (RoleRule role in p.roles.Where(CountsOnIt))
                            role.pieces.moduleSize = before;
                    });
        }

        private static bool CountsOnIt(RoleRule role) => role?.pieces != null && role.pieces.IsUsed && role.pieces.moduleSize <= 0f;

        /// <summary>The second line of a place: what is wrong with its prefab and a button that puts it right, else what it does.</summary>
        private void Fits(Rect r, GameObject prefab, PieceNeeds needs, string without, Func<string> path)
        {
            string text = without, tip = null;
            PieceCure cure = PieceCure.None;
            var row = new SMEditorGUI.Row(r);
            if (prefab != null)
            {
                string problem = PieceFit.ProblemOf(prefab, needs, out cure);
                text = problem != null ? $"<color=#E0A030>{problem}</color>" : SizeOf(prefab);
                tip = problem;
                if (cure != PieceCure.None && GUI.Button(row.Right(38f), SMEditorGUI.Text("Fix", PieceFit.Explain(cure)), EditorStyles.miniButton))
                {
                    string at = path();
                    PieceCure how = cure;
                    later += () =>
                    {
                        GameObject good = PieceFit.Fix(prefab, needs, how, theme);
                        asset.Update();
                        asset.FindProperty(at).objectReferenceValue = good;
                        asset.ApplyModifiedProperties();
                    };
                }
            }
            GUI.Label(row.rest, SMEditorGUI.Text(text, tip), SMEditorGUI.MutedLine);
        }

        private static string SizeOf(GameObject prefab)
        {
            PieceFit.Facts f = PieceFit.Of(prefab);
            return $"{f.Box.Width:0.0#} × {f.Box.Depth:0.0#} m, {f.Height:0.0#} m high";
        }

        private static void Take(Rect r, SerializedProperty p)
        {
            List<GameObject> dropped = SMEditorGUI.Dropped<GameObject>(r, EditorUtility.IsPersistent);
            if (dropped != null)
                p.objectReferenceValue = dropped[0];
        }

        // ------------------------------------------------------------------ what dresses the walls

        private static readonly Slot band = OnWall(WallPart.Band), pilaster = OnWall(WallPart.HalfColumn), beam = OnWall(WallPart.Beam);
        /// <summary>The values of <see cref="BuiltInWalls"/> in words.</summary>
        internal static readonly string[] BuiltInModes = { "If The Look Has None", "In Every Gap", "Never" };
        private static readonly string[] spots = { "Between Half Columns", "Above Doorways", "High In End Walls", "Here And There" };
        /// <summary>Do the built-in pieces go where the theme has none (in the dungeon that is shown, or in a new one)?</summary>
        private bool fillsGaps;

        private static Slot OnWall(WallPart part) => Array.Find(onWalls, s => s.Part == part);

        /// <summary>The whole built-in architecture of the kind that is shown.</summary>
        private WallSet Architecture => WallModel.SetOf(ShownKind, look);

        private bool HasOwnOnTheWalls => onWalls.Any(HasOwn) || asset.FindProperty("arches").boolValue || asset.FindProperty("wallFeatures").arraySize > 0;

        private void DrawWalls()
        {
            SerializedProperty features = asset.FindProperty("wallFeatures"), arches = asset.FindProperty("arches");
            int own = onWalls.Count(HasOwn) + features.arraySize + (arches.boolValue ? 1 : 0);
            BuildSettings build = shownIn != null ? shownIn.build : null;
            BuiltInWalls mode = build != null ? build.builtInWalls : BuiltInWalls.WhenTheThemeHasNone;
            fillsGaps = (build == null || build.architecture) && (mode == BuiltInWalls.InEveryGap || (mode == BuiltInWalls.WhenTheThemeHasNone && own == 0));
            if (!SMEditorGUI.Section("Theme.Walls", "On The Walls", own > 0 ? own + " of your own" : fillsGaps ? "all built in" : "nothing", false,
                    "Plinths, cornices, half columns, arches, windows: they dress the generated walls of rooms and corridors. Only seen, never in the way."))
                return;
            DrawBuiltInWalls(build, own);
            if (theme.HasTileKit && (build == null || build.useTileKit))
                SMEditorGUI.Note("Your own wall pieces (below) take the place of the generated walls: only the pillars and the door frames of this part are used with them.", MessageType.Info);
            foreach (Slot s in onWalls)
            {
                Piece(s);
                if (s == band && HasOwn(s))
                    Line("  How High", "bandHeight", 1f, 10f, "m");
            }
            Module(onWalls, false);
            Toggle("Arches", arches);
            if (arches.boolValue)
            {
                Line("  How Thick", "archWidth", 0.1f, 1f, "m");
                if (!HasOwn(pilaster))
                    SMEditorGUI.Note("Arches stand on half columns: there are none without a prefab for them.", MessageType.Warning);
            }
            if (HasOwn(pilaster))
            {
                Line("Half Columns Every", "bayLength", 1f, 12f, "m");
                Line("  In Corridors", "corridorBayLength", 1.5f, 20f, "m");
            }
            else if (HasOwn(beam))
                SMEditorGUI.Note("Beams go from half column to half column: there are none without a prefab for those.", MessageType.Warning);
            SMEditorGUI.Line(3f);
            DrawFeatures(features);
        }

        /// <summary>Whether the walls of the dungeon that is shown have built-in pieces where the theme has none, and what that means here.</summary>
        private void DrawBuiltInWalls(BuildSettings build, int own)
        {
            if (build == null)
            {
                SMEditorGUI.Explain(own == 0 ? "All built in. With the first prefab of your own the others go, unless the dungeon says otherwise (Built-In Pieces: In Every Gap)."
                    : "Only your own pieces are used, unless the dungeon says otherwise (Built-In Pieces: In Every Gap).");
                return;
            }
            if (!build.architecture)
            {
                if (SMEditorGUI.Note($"The walls of {shownIn.name} are plain: it does not dress them.", MessageType.Info, "Dress Them", "Switches on Architecture in the Build settings of this dungeon."))
                    later += () => SMEditorGUI.Change(shownIn, "Dress The Walls", () => shownIn.build.architecture = true);
                return;
            }
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Built-In Pieces", $"Of the dungeon that is shown, {shownIn.name}. Every kind of dungeon has architecture of its own: it can stand wherever there is no prefab."));
            int now = (int)build.builtInWalls, to = EditorGUI.Popup(r, now, BuiltInModes);
            if (to != now)
                later += () => SMEditorGUI.Change(shownIn, "Built-In Walls", () => shownIn.build.builtInWalls = (BuiltInWalls)to);
            if (now == (int)BuiltInWalls.WhenTheThemeHasNone && own > 0)
            {
                if (SMEditorGUI.Note("Only your own pieces are used, now that there are some.", MessageType.Info, "Fill The Gaps", "Built-In Pieces: In Every Gap. What you have no prefab for is built in again."))
                    later += () => FillTheGapsOf(new List<DungeonProfile> { shownIn });
            }
            else
                SMEditorGUI.Explain(now == (int)BuiltInWalls.Never ? "What has no prefab stays empty." : now == (int)BuiltInWalls.InEveryGap ? "What has no prefab is built in." :
                    "All built in. With the first prefab of your own the others go, unless you choose In Every Gap.");
        }

        /// <summary>The dungeons whose walls are dressed all built in, as long as this theme has no piece of its own.</summary>
        private List<DungeonProfile> AllBuiltIn() => HasOwnOnTheWalls ? new List<DungeonProfile>() :
            SMEditorGUI.All<DungeonProfile>().Where(p => p.theme == theme && p.build != null && p.build.architecture && p.build.builtInWalls == BuiltInWalls.WhenTheThemeHasNone).ToList();

        private static void FillTheGapsOf(List<DungeonProfile> dungeons)
        {
            foreach (DungeonProfile p in dungeons)
                SMEditorGUI.Change(p, "Fill The Gaps", () => p.build.builtInWalls = BuiltInWalls.InEveryGap);
        }

        /// <summary>A prefab of a built-in piece takes its place; everything else stays as it was.</summary>
        private void Dress(Slot slot, GameObject made)
        {
            List<DungeonProfile> others = AllBuiltIn();
            bool stood = StandsIn(slot);
            FirstModule(slot, made);
            asset.FindProperty(slot.Field).objectReferenceValue = made;
            if (slot == band)
                asset.FindProperty("bandHeight").floatValue = Architecture.BandHeight + (shownIn != null && shownIn.ceilings != null ? shownIn.ceilings.doorHeight - Architecture.Door : 0f);
            if (stood && (slot == pilaster || slot == beam))
            {
                // (Half columns, beams and arches are built in together or not at all.)
                Slot with = slot == pilaster ? beam : pilaster;
                if (ModelOf(with) is BuiltInModel model)
                    asset.FindProperty(with.Field).objectReferenceValue = PropPrefabs.Of(model, 0, look);
                asset.FindProperty("arches").boolValue = Architecture.Arches;
                asset.FindProperty("archWidth").floatValue = Architecture.ArchWidth;
                asset.FindProperty("bayLength").floatValue = Architecture.Bay;
                asset.FindProperty("corridorBayLength").floatValue = Architecture.CorridorBay;
            }
            FillTheGapsOf(others);
        }

        /// <summary>
        /// The windows, reliefs and marks this kind of dungeon has, in pictures: those that are on its walls now, and dimmed those the
        /// theme's own have taken the place of. A click makes one of them the theme's own.
        /// </summary>
        private void DrawBuiltInFeatures(SerializedProperty features)
        {
            const float size = 42f, step = size + 4f;
            List<BuiltInModel> all = BuiltInModel.WallsOf(ShownKind).Where(m => m.Wall.Part == WallPart.Feature).ToList();
            if (all.Count == 0)
                return;
            var own = new HashSet<int>();
            for (int i = 0; i < features.arraySize; i++)
                own.Add(features.GetArrayElementAtIndex(i).FindPropertyRelative("spot").enumValueIndex);
            int across = Mathf.Max(1, Mathf.FloorToInt((SMEditorGUI.Width - 2f) / step)), used = 0;
            Rect r = EditorGUILayout.GetControlRect(false, (all.Count + across - 1) / across * step - 4f);
            for (int i = 0; i < all.Count; i++)
            {
                BuiltInModel m = all[i];
                bool here = fillsGaps && !own.Contains((int)m.Wall.Spot);
                used += here ? 1 : 0;
                var picture = new Rect(r.x + i % across * step, r.y + i / across * step, size, size);
                PropPictures.Draw(picture, m.Picture(0, look));
                if (!here)
                    SMEditorGUI.Paint(picture, dim);
                if (!GUI.Button(picture, SMEditorGUI.Text("", $"{m.Name}\n{m.Does}{(here ? "" : "\nNot on the walls now.")}\n\nA click makes a prefab of it, to change, and puts that on the list."), GUIStyle.none))
                    continue;
                BuiltInVersions.Ask(picture, m, look, (version, made) =>
                {
                    if (asset != null && asset.targetObject != null)
                        TakeOver(new[] { m.Wall.Feature(version, look, made) });
                });
            }
            SMEditorGUI.Explain(used == 0 ? "Built-in ones, not used now. A click on one puts it on the list, as a prefab of your own." :
                used == all.Count ? "Built in. A click makes one your own: it takes the place of all that go to the same spot." :
                "Built in, but for the dark ones: you have your own there. A click makes one your own too.");
        }

        private static readonly Color dim = new Color(0f, 0f, 0f, 0.62f);

        private void TakeOver(IEnumerable<DungeonTheme.WallFeature> more)
        {
            asset.Update();
            List<DungeonProfile> others = AllBuiltIn();
            SMEditorGUI.Change(theme, "Add To The Walls", () => theme.wallFeatures.AddRange(more));
            FillTheGapsOf(others);
            asset.Update();
            repaint();
        }

        /// <summary>
        /// What a prefab that was dropped on the walls is told: one made of a built-in piece goes where that goes, any other between the
        /// half columns, on every wall that is high enough for it.
        /// </summary>
        private DungeonTheme.WallFeature FeatureOf(GameObject prefab)
        {
            string path = AssetDatabase.GetAssetPath(prefab);
            if (path.StartsWith(PropPrefabs.Folder + "/", StringComparison.Ordinal))
                foreach (DungeonType type in DungeonWords.Types.OrderBy(t => t == ShownKind ? 0 : 1))
                    foreach (BuiltInModel m in BuiltInModel.WallsOf(type))
                        for (int v = 0; m.Wall.Part == WallPart.Feature && v < m.Versions; v++)
                            if (PropPrefabs.PathOf(m, v, look) == path)
                                return m.Wall.Feature(v, look, prefab);
            var f = new DungeonTheme.WallFeature { prefab = prefab };
            PieceFit.Facts facts = PieceFit.Of(prefab);
            if (!facts.Empty)
                f.minWallHeight = Mathf.Ceil((f.bottom + facts.Box.Max.y + 0.3f) * 10f) / 10f;
            return f;
        }

        private void DrawFeatures(SerializedProperty features)
        {
            GUILayout.Label(SMEditorGUI.Text("Windows, Reliefs, Grilles, Marks", TooltipOf("wallFeatures")), EditorStyles.miniBoldLabel);
            DrawBuiltInFeatures(features);
            int gone = -1;
            for (int i = 0; i < features.arraySize; i++)
            {
                SerializedProperty f = features.GetArrayElementAtIndex(i), prefab = f.FindPropertyRelative("prefab");
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    Rect r = EditorGUILayout.GetControlRect(false, 42f);
                    Take(r, prefab);
                    var own = prefab.objectReferenceValue as GameObject;
                    var row = new SMEditorGUI.Row(r);
                    PropPictures.Draw(row.Left(42f, 8f), own != null ? PropPictures.Of(own) : null);
                    var line = new SMEditorGUI.Row(new Rect(row.rest.x, r.y + 2f, row.rest.width, 18f));
                    if (GUI.Button(line.Right(18f), SMEditorGUI.Text("×", "Takes it out."), SMEditorGUI.Cross))
                        gone = i;
                    EditorGUI.ObjectField(line.rest, prefab, GUIContent.none);
                    SerializedProperty at = f.FindPropertyRelative("spot"), bottom = f.FindPropertyRelative("bottom"), highest = f.FindPropertyRelative("highest");
                    var spot = (WallSpot)at.enumValueIndex;
                    bool gable = spot == WallSpot.Gables, anywhere = spot == WallSpot.Anywhere;
                    // (In a gable the pivot is the middle; a crack may be anywhere round it.)
                    PieceNeeds needs = PieceNeeds.Readable | (gable ? PieceNeeds.Centred | PieceNeeds.Back : anywhere ? PieceNeeds.Back : PieceNeeds.OnWall);
                    Fits(new Rect(row.rest.x, r.y + 22f, row.rest.width, 18f), own, needs, "Drop a window, a relief, a grille here.", () => prefab.propertyPath);

                    DungeonFields.Choice(at, "Where", spots, null, TooltipOf("spot"));
                    if (at.enumValueIndex != (int)spot)
                        Moved(f, anywhere, at.enumValueIndex == (int)WallSpot.Anywhere);
                    Pair(anywhere ? "On" : "In", f.FindPropertyRelative("chance"), anywhere ? "% of the walls' cells" : "% of the rooms", TooltipOf("chance"), true);
                    if (anywhere)
                        FromTo("Pivot", bottom, highest, "m up", TooltipOf("bottom") + "\n\n" + TooltipOf("highest"));
                    else if (!gable)
                        Pair("Pivot", bottom, "m above the floor", TooltipOf("bottom"), false);
                    if (!gable)
                        Pair("Walls From", f.FindPropertyRelative("minWallHeight"), "m on", TooltipOf("minWallHeight"), false);
                    if (features.arraySize > 1)
                        Pair("How Often", f.FindPropertyRelative("weight"), "beside the others", TooltipOf("weight"), false);
                    DungeonFields.Rooms(f.FindPropertyRelative("roles"), f.FindPropertyRelative("areaTag"), "In every kind of room.");
                    if (!gable)
                        Toggle("Corridors Too", f.FindPropertyRelative("corridors"));
                    if (spot == WallSpot.Bays && bottom.floatValue < 3.2f)
                        SMEditorGUI.Explain("Below 3.2 m it may be behind furniture and banners.");
                }
            }
            if (gone >= 0)
                later += () =>
                {
                    asset.Update();
                    asset.FindProperty("wallFeatures").DeleteArrayElementAtIndex(gone);
                    asset.ApplyModifiedProperties();
                };
            List<GameObject> more = SMEditorGUI.DropZone<GameObject>("Drop windows, reliefs, grilles here", 30f, EditorUtility.IsPersistent);
            if (more != null)
                later += () => TakeOver(more.Select(FeatureOf).ToList());
        }

        /// <summary>
        /// The numbers of something that hangs in a room and of marks on any piece of wall are worlds apart: seven tenths of the
        /// rooms are a few, seven tenths of all the walls' cells are all over the place.
        /// </summary>
        private static void Moved(SerializedProperty feature, bool wasAnywhere, bool anywhere)
        {
            if (wasAnywhere == anywhere)
                return;
            feature.FindPropertyRelative("chance").floatValue = anywhere ? 0.04f : 0.7f;
            feature.FindPropertyRelative("bottom").floatValue = anywhere ? 0.6f : 3.3f;
            feature.FindPropertyRelative("highest").floatValue = anywhere ? 2f : 0f;
        }

        private static void FromTo(string name, SerializedProperty from, SerializedProperty to, string unit, string tooltip)
        {
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(name, tooltip)));
            SMEditorGUI.Number(row.Left(48f), from, tooltip);
            GUI.Label(row.Left(14f), "to", SMEditorGUI.MutedLine);
            SMEditorGUI.Number(row.Left(48f), to, tooltip);
            GUI.Label(row.rest, unit, SMEditorGUI.MutedLine);
        }

        private static void Pair(string name, SerializedProperty p, string unit, string tooltip, bool percent)
        {
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(name, tooltip));
            var row = new SMEditorGUI.Row(r);
            if (percent)
                SMEditorGUI.Part(row.Left(48f), p, tooltip);
            else
                SMEditorGUI.Number(row.Left(48f), p, tooltip);
            GUI.Label(row.rest, unit, SMEditorGUI.MutedLine);
        }

        // ------------------------------------------------------------------ a tile kit

        private void DrawTiles()
        {
            bool complete = theme.HasTileKit, any = tiles.Any(HasOwn);
            if (!SMEditorGUI.Section("Theme.Tiles", "Your Own Floor And Wall Pieces", complete ? "in use" : any ? "not complete" : "none", false,
                    "A tile kit: built rooms and corridors are put together from your modular pieces instead of generated walls. Caves are always generated."))
                return;
            if (any && !complete)
                SMEditorGUI.Note("Not used yet: a kit needs at least a floor tile and a wall segment.", MessageType.Warning);
            else if (!any)
                SMEditorGUI.Explain("With a floor tile and a wall segment, built rooms are put together from your own pieces. Without them (the usual way) walls and floors are generated in the materials above.");
            foreach (DungeonProfile p in complete ? SMEditorGUI.All<DungeonProfile>() : new List<DungeonProfile>())
                if (p.theme == theme && p.build != null && !p.build.useTileKit && SMEditorGUI.Note($"{p.name} does not use them: its Use Tile Kit is off.", MessageType.Warning, "Turn On", "Turns on Build > Use Tile Kit in that dungeon."))
                    later += () => SMEditorGUI.Change(p, "Use Tile Kit", () => p.build.useTileKit = true);
            foreach (Slot s in tiles)
                Piece(s);
            if (any)
                Module(tiles, true);
        }

        /// <summary>The size of a module, what the pieces say about it, and how walls reach the ceiling.</summary>
        private void Module(Slot[] pieces, bool walls)
        {
            Slot told = pieces.LastOrDefault(s => (s.Needs & PieceNeeds.Module) != 0 && HasOwn(s) && s.Field != "ceilingTile") ?? pieces.FirstOrDefault(s => (s.Needs & PieceNeeds.Module) != 0 && HasOwn(s));
            if (told == null)
                return;
            SerializedProperty module = asset.FindProperty("moduleSize"), height = asset.FindProperty("wallPrefabHeight");
            PieceFit.Facts piece = PieceFit.Of((GameObject)asset.FindProperty(told.Field).objectReferenceValue);
            Measured("A Module Is", module, "m wide", piece.Empty ? 0f : piece.Box.Width);
            if (!walls)
                return;
            var wall = asset.FindProperty("wallSegment").objectReferenceValue as GameObject;
            Measured("A Wall Is", height, "m high", wall != null && !PieceFit.Of(wall).Empty ? PieceFit.Of(wall).Height : 0f);
            Toggle("Reaches The Ceiling", asset.FindProperty("scaleWallsToCeiling"));
            float cell = shownIn != null ? shownIn.cellSize : 1.5f;
            if (Mathf.Abs(module.floatValue - cell) > 0.01f)
                SMEditorGUI.Explain($"The pieces are made {cell / Mathf.Max(0.1f, module.floatValue):0.##} times as wide to fit the dungeon's cells of {cell:0.##} m.");
        }

        private static void Measured(string name, SerializedProperty p, string unit, float real)
        {
            string tip = TooltipOf(p.name);
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(name, tip)));
            SMEditorGUI.Number(row.Left(48f), p, tip);
            GUI.Label(row.Left(46f), unit, SMEditorGUI.MutedLine);
            real = Mathf.Round(real * 100f) * 0.01f;
            if (real > 0.05f && Mathf.Abs(real - p.floatValue) > 0.02f * real + 0.005f && GUI.Button(row.Left(Mathf.Min(110f, row.rest.width)), SMEditorGUI.Text($"It is {real:0.##} m", "Takes over the size that was measured."), EditorStyles.miniButton))
                p.floatValue = real;
            p.floatValue = Mathf.Max(0.1f, p.floatValue);
        }

        // ------------------------------------------------------------------ words

        private static readonly Dictionary<string, string> tooltips = new Dictionary<string, string>();

        /// <summary>What a field's own tooltip says.</summary>
        private static string TooltipOf(string field)
        {
            if (!tooltips.TryGetValue(field, out string text))
            {
                FieldInfo f = typeof(DungeonTheme).GetField(field) ?? typeof(DungeonTheme.WallFeature).GetField(field);
                tooltips[field] = text = f?.GetCustomAttribute<TooltipAttribute>()?.tooltip;
            }
            return text;
        }
    }
}
#endif
