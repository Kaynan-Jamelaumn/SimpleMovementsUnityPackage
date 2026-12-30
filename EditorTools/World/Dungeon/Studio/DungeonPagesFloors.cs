#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    // How floors are laid out: their kinds, their sizes and heights, the ways and stairs, the rooms.
    internal sealed partial class DungeonPages
    {
        // ------------------------------------------------------------------ kinds of floors

        /// <summary>The weight and the settings of each way to lay out a floor.</summary>
        private static readonly (FloorStyle style, string weight, string settings)[] styles =
        {
            (FloorStyle.Rooms, "rooms", "rooms"), (FloorStyle.Bsp, "bsp", "bsp"), (FloorStyle.Caverns, "caverns", "caves"), (FloorStyle.Hybrid, "hybrid", "hybrid"),
            (FloorStyle.GridMaze, "gridMaze", "maze"), (FloorStyle.Citadel, "citadel", "citadel"), (FloorStyle.Catacombs, "catacombs", "catacombs"), (FloorStyle.Tower, "tower", "tower"),
            (FloorStyle.Undercity, "undercity", "undercity"), (FloorStyle.Hive, "hive", "hive"), (FloorStyle.Islands, "islands", "islands"), (FloorStyle.Den, "den", "den"), (FloorStyle.Astral, "astral", "astral"),
        };

        private int style = -1;
        private long mapsFor;

        private void MakeMaps()
        {
            if (Event.current.type != EventType.Repaint)
                return;
            long now = DungeonEdits.Of(profile, null);
            if (now == mapsFor)
                return;
            bool first = mapsFor == 0;
            mapsFor = now;
            DungeonProfile of = profile;
            maps.Make(styles.Select((s, i) => new SmallMaps.Wish(i, () => MapOf(of, s.style))), first ? 0.0 : 1.2);
        }

        /// <summary>A small floor laid out like this, with the profile's settings.</summary>
        private static (CompiledProfile, DungeonRequest) MapOf(DungeonProfile of, FloorStyle style) =>
            (CompiledProfile.Compile(of), new DungeonRequest { seed = 4711 + (int)style * 17, size = SizeClass.Small, floorCount = 1, overrideStyle = true, style = style });

        /// <summary>How the floors are laid out: every kind with a small map, how often there is one, and the settings of the chosen one.</summary>
        public void DrawStyles()
        {
            float sum = Mathf.Max(0f, profile.styles.Total);
            int used = styles.Count(s => profile.styles.Get(s.style) > 0f);
            if (!Section("Styles", "Kinds Of Floors", used == 1 ? "always " + DungeonWords.Of(styles.First(s => profile.styles.Get(s.style) > 0f).style) : $"{used} of {styles.Length} in use", "Each floor is laid out in one of these ways, picked by their weights."))
                return;
            MakeMaps();
            for (int i = 0; i < styles.Length; i++)
            {
                (FloorStyle s, string weight, string settings) = styles[i];
                if (DungeonFields.Weight(P("styles." + weight), sum, DungeonWords.Of(s), DungeonWords.MeaningOf(s), maps.Of(i), i, style == i, 50f))
                    style = style == i ? -1 : i;
                if (style != i)
                    continue;
                GUILayout.Space(2f);
                using (new EditorGUI.IndentLevelScope())
                {
                    if (s == FloorStyle.Rooms)
                        SMEditorGUI.Explain("Its rooms are the ordinary ones: see " + (go != null ? "\"Sizes And Shapes\" on the page for rooms." : "\"Sizes Of Rooms\" and \"Shapes Of Rooms\" below."));
                    else
                        DungeonFields.Children(P(settings));
                }
                GUILayout.Space(4f);
            }
            SMEditorGUI.Explain(style < 0 ? "Click one for its settings. The number is how often there is such a floor, compared with the others." : "Click it again to close its settings.");
            Heading("Which Follows Which");
            SerializedProperty deeper = P("naturalWeightPerFloor"), again = P("repeatStylePenalty");
            DungeonFields.Number(deeper, "More Caves Below", "more weight on each floor", least: -5f);
            DungeonFields.Chance(again, "Same As Above It");
            SMEditorGUI.Explain(again.floatValue <= 0f ? "Never the same kind twice in a row." : again.floatValue >= 1f ? "Whether the floor above was the same doesn't matter." : $"A kind is {again.floatValue * 100f:0} % as likely when the floor above was one.");
            DrawLastFloor();
        }

        private void DrawLastFloor()
        {
            SerializedProperty own = P("overrideLastFloorStyle"), last = P("lastFloorStyle");
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Last Floor", SMEditorGUI.TooltipOf(own)));
            if (!EditorGUI.DropdownButton(r, SMEditorGUI.Text(own.boolValue ? "Always " + DungeonWords.Of((FloorStyle)last.intValue) : "Like Any Other"), FocusType.Passive))
                return;
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Like Any Other"), !own.boolValue, () => SMEditorGUI.Change(profile, "Last floor", () => profile.overrideLastFloorStyle = false));
            menu.AddSeparator("");
            foreach (FloorStyle s in DungeonWords.Styles)
            {
                FloorStyle to = s;
                menu.AddItem(new GUIContent("Always " + DungeonWords.Of(s)), own.boolValue && profile.lastFloorStyle == s, () => SMEditorGUI.Change(profile, "Last floor", () =>
                {
                    profile.overrideLastFloorStyle = true;
                    profile.lastFloorStyle = to;
                }));
            }
            menu.DropDown(r);
        }

        // ------------------------------------------------------------------ sizes

        /// <summary>The two numbers of a Vector2Int on one line: from-to, or (with another <paramref name="sign"/>) two sides.</summary>
        private static Vector2Int Two(Rect first, Rect second, SerializedProperty of, int least, string tooltip, string sign = "-")
        {
            SMEditorGUI.Before(second, sign);
            Vector2Int v = of.vector2IntValue;
            EditorGUI.BeginChangeCheck();
            v.x = EditorGUI.IntField(SMEditorGUI.Middle(first), v.x);
            v.y = EditorGUI.IntField(SMEditorGUI.Middle(second), v.y);
            if (EditorGUI.EndChangeCheck())
                of.vector2IntValue = v = new Vector2Int(Mathf.Max(least, v.x), Mathf.Max(least, v.y));
            else if (sign == "-" && v.y < v.x && GUIUtility.keyboardControl == 0)
                of.vector2IntValue = v = new Vector2Int(v.x, v.x);
            SMEditorGUI.Tip(first, tooltip);
            SMEditorGUI.Tip(second, tooltip);
            return v;
        }

        private static string Openness(float a, float b) => b <= 0.34f ? "tight" : a >= 0.66f ? "wide open" : a <= 0.1f && b >= 0.9f ? "anything" : b <= 0.55f ? "rather tight" : a >= 0.45f ? "rather open" : "mixed";
        private static string Complexity(float a, float b) => b <= 0.34f ? "simple" : a >= 0.66f ? "winding" : a <= 0.1f && b >= 0.9f ? "anything" : b <= 0.55f ? "rather simple" : a >= 0.45f ? "rather winding" : "mixed";

        /// <summary>How many floors, and how large they are.</summary>
        public void DrawSizes()
        {
            Vector2Int floors = profile.floorCount;
            if (!Section("Sizes", "Floors And Sizes", floors.x == floors.y ? $"{floors.x} floor{(floors.x == 1 ? "" : "s")}" : $"{floors.x}-{floors.y} floors", "How many floors there are, and how large a small, a medium, a large dungeon is."))
                return;
            string tip = SMEditorGUI.TooltipOf(P("floorCount"));
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Floors", tip)));
            Two(row.Left(46f, 12f), row.Left(46f, 8f), P("floorCount"), 1, tip);
            GUI.Label(row.rest, "in a dungeon", SMEditorGUI.MutedLine);
            DungeonFields.Number(P("cellSize"), "One Cell", "metres (a wall is 1 cell thick)", least: 0.5f);

            Heading("Sizes To Ask For");
            SerializedProperty all = P("sizeClasses");
            for (int i = 0; i < all.arraySize; i++)
            {
                SerializedProperty s = all.GetArrayElementAtIndex(i), size = s.FindPropertyRelative("size"), cells = s.FindPropertyRelative("floorCells"), count = s.FindPropertyRelative("floorCount");
                Rect r = EditorGUILayout.GetControlRect(false, 22f);
                SMEditorGUI.Paint(r, i % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
                row = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y + 2f, r.width - 4f, 18f));
                string name = size.enumValueIndex >= 0 && size.enumValueIndex < size.enumDisplayNames.Length ? size.enumDisplayNames[size.enumValueIndex] : "?";
                GUI.Label(row.Left(50f), name, SMEditorGUI.RowName);
                string cellsTip = SMEditorGUI.TooltipOf(cells), countTip = "How many floors a dungeon of this size has (0-0 = as many as above).";
                Vector2Int sides = Two(row.Left(38f, 12f), row.Left(38f, 6f), cells, 20, cellsTip, "×");
                bool roomy = row.rest.width > 190f;
                GUI.Label(row.Left(roomy ? 92f : 44f), SMEditorGUI.Text((roomy ? "cells = " : "= ") + $"{sides.x * Cell:0} m", cellsTip), SMEditorGUI.MutedLine);
                Vector2Int of = Two(row.Left(28f, 12f), row.Left(28f, 4f), count, 0, countTip);
                GUI.Label(row.rest, SMEditorGUI.Text(of.y <= 0 ? "usual" : "floors", countTip), SMEditorGUI.MutedLine);
            }
            DungeonFields.Slider(P("footprintVariation"), "Not All Alike", 0f, 0.4f, null, SMEditorGUI.TooltipOf(P("footprintVariation")));

            Heading("What They Are Like");
            DungeonFields.Between(P("openness"), "Open", null, Openness);
            DungeonFields.Between(P("complexity"), "Winding", null, Complexity);
        }

        // ------------------------------------------------------------------ heights

        private static readonly (CeilingPreset preset, string name, string tip)[] heights =
        {
            (CeilingPreset.Classic, "Low", "Rooms 4 m, halls 6.5 m, corridors 3.2 m, no vaults."),
            (CeilingPreset.Standard, "Usual", "Rooms 5 m, halls 7.5 m, corridors 3.6 m, larger rooms higher, half the halls vaulted."),
            (CeilingPreset.Tall, "Tall", "Rooms 6.5 m, halls 10 m, corridors 4.5 m, high caves, most halls vaulted."),
            (CeilingPreset.Cathedral, "Cathedral", "Rooms 8 m, halls 14 m, corridors 5.5 m, huge vaults and caverns."),
        };

        /// <summary>How high the ceilings are, with a picture to compare them, and how far apart the floors.</summary>
        public void DrawHeights()
        {
            float scale = profile.ceilings.heightScale, spacing = profile.EffectiveFloorSpacing();
            if (!Section("Heights", "Ceilings", $"rooms {profile.rooms.roomCeiling * scale:0.#} m, halls {profile.rooms.hallCeiling * scale:0.#} m", "How high rooms, halls, corridors and caves are. Floors move apart to make room."))
                return;
            Rect all = EditorGUILayout.GetControlRect(false, 20f);
            for (int i = 0; i < heights.Length; i++)
            {
                (CeilingPreset preset, string name, string tip) = heights[i];
                GUIStyle look = i == 0 ? EditorStyles.miniButtonLeft : i == heights.Length - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                if (GUI.Button(new Rect(all.x + all.width / heights.Length * i, all.y, all.width / heights.Length, all.height), SMEditorGUI.Text(name, tip), look))
                    later += () => SMEditorGUI.Change(profile, "Ceiling heights", () => CeilingSettings.ApplyPreset(preset, profile.rooms, profile.caves, profile.ceilings));
            }
            DrawProfileView(EditorGUILayout.GetControlRect(false, 108f));
            DungeonFields.Slider(P("ceilings.heightScale"), "All Of Them", 0.5f, 3f, "times");
            DungeonFields.Number(P("rooms.roomCeiling"), "Rooms", "m", least: 2f);
            DungeonFields.Number(P("rooms.hallCeiling"), "Halls", "m", least: 2f);
            DungeonFields.Number(P("rooms.corridorCeiling"), "Corridors", "m", least: 2f);
            DungeonFields.Number(P("ceilings.doorHeight"), "Doorways", "m", least: 2f);
            DungeonFields.Range(P("caves.ceilingLimits"), "Caves", SMEditorGUI.TooltipOf(P("caves.ceilingLimits")), "m");
            DungeonFields.Chance(P("ceilings.vaultChance"), "Vaulted Halls");
            if (profile.ceilings.vaultChance > 0f)
                DungeonFields.Number(P("ceilings.vaultHeight"), "Vaults Rise By", "m in the middle");
            if (Finer("Heights.More"))
                using (new EditorGUI.IndentLevelScope())
                {
                    DungeonFields.Number(P("ceilings.extraPerRoomCell"), "Large Rooms", "m higher for each cell");
                    DungeonFields.Number(P("ceilings.sizeScalingFrom"), "... Wider Than", "cells", least: 1f);
                    DungeonFields.Number(P("ceilings.maxSizeBonus"), "... By At Most", "m");
                    DungeonFields.Number(P("ceilings.vaultMinCells"), "Vaults From", "cells of ground on");
                    DungeonFields.Number(P("ceilings.minHeadroom"), "Never Below", "m", least: 2f);
                    DungeonFields.Number(P("caves.ceilingBase"), "Caves: At Walls", "m");
                    DungeonFields.Number(P("caves.ceilingPerWallDistance"), "Caves: Rise By", "m with each cell inwards");
                }

            Heading("Between The Floors");
            SerializedProperty auto = P("ceilings.autoFloorSpacing");
            DungeonFields.Toggle(auto, "As Far As Needed");
            DungeonFields.Number(P("floorSpacing"), auto.boolValue ? "At Least" : "Always", "m from floor to floor", least: 5f);
            DungeonFields.Slider(P("maxStairSlope"), "Stairs Rise", 20f, 45f, "°");
            int stair = profile.StairLengthCells();
            SMEditorGUI.Explain($"The highest ceiling is {profile.TallestCeiling():0.#} m: floors are up to {spacing:0.#} m apart, with stairs {stair * Cell:0} m long.");
        }

        /// <summary>A cut through a corridor, rooms, a hall and a cave, with a person for the scale.</summary>
        private void DrawProfileView(Rect r)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            EditorGUI.DrawRect(r, new Color(0.17f, 0.16f, 0.17f));
            float scale = profile.ceilings.heightScale;
            CeilingSettings c = profile.ceilings;
            float corridor = profile.rooms.corridorCeiling * scale, room = profile.rooms.roomCeiling * scale, large = (profile.rooms.roomCeiling + c.SizeBonus(12)) * scale, hall = (profile.rooms.hallCeiling + c.SizeBonus(14)) * scale;
            float vault = c.vaultChance > 0f ? c.vaultHeight * scale : 0f, cave = profile.caves.ceilingLimits.max * scale, door = c.doorHeight;
            const float floor = 15f, top = 6f;
            // (Their widths in metres: a corridor, a room of 6 cells, of 12, a hall of 14, a cave.)
            float[] wide = { 4f, 9f, 16f, 20f, 18f };
            float tallest = Mathf.Max(corridor, Mathf.Max(large, Mathf.Max(hall + vault, cave))), gap = 1.5f, metres = wide.Sum() + gap * (wide.Length + 1);
            float px = Mathf.Min((r.width - 4f) / metres, (r.height - floor - top) / tallest), py = (r.height - floor - top) / Mathf.Max(tallest, 8f);
            px = Mathf.Max(px, (r.width - 4f) / metres);
            float ground = r.yMax - floor, x = r.x + 2f + gap * px;
            var stone = new Color(0.44f, 0.41f, 0.38f);
            var rock = new Color(0.38f, 0.36f, 0.33f);
            string[] names = { "", "Room", "Large Room", "Hall", "Cave" };
            float[] high = { corridor, room, large, hall, cave };
            for (int i = 0; i < wide.Length; i++)
            {
                float w = wide[i] * px;
                Color fill = i == 4 ? rock : stone;
                if (i == 4 || (i == 3 && vault > 0f))
                {
                    // An arch: the hall's vault, or the dome of the cave.
                    float low = i == 4 ? Mathf.Max(profile.caves.ceilingLimits.min, profile.caves.ceilingBase) * scale : hall, rise = i == 4 ? Mathf.Max(0f, cave - low) : vault;
                    int strips = Mathf.Max(6, Mathf.RoundToInt(w / 3f));
                    for (int k = 0; k < strips; k++)
                    {
                        float t = (k + 0.5f) / strips * 2f - 1f, h = (low + rise * Mathf.Sqrt(Mathf.Max(0f, 1f - t * t))) * py;
                        EditorGUI.DrawRect(new Rect(x + w * k / strips, ground - h, w / strips + 0.5f, h), fill);
                    }
                }
                else
                    EditorGUI.DrawRect(new Rect(x, ground - high[i] * py, w, high[i] * py), fill);
                // The doorway to the next one.
                if (i < wide.Length - 1)
                    EditorGUI.DrawRect(new Rect(x + w, ground - door * py, gap * px + 1f, door * py), i < 3 ? stone * 0.8f + new Color(0f, 0f, 0f, 0.2f) : rock * 0.8f + new Color(0f, 0f, 0f, 0.2f));
                Person(x + w * 0.5f, ground, py);
                float total = i == 3 ? hall + vault : high[i];
                string text = i == 0 ? $"{total:0.#} m" : $"{names[i]} {total:0.#} m";
                Vector2 size = SMEditorGUI.MutedLine.CalcSize(SMEditorGUI.Text(text));
                if (size.x < w + gap * px * 2f || i == 0)
                    GUI.Label(new Rect(Mathf.Max(r.x, x + w * 0.5f - size.x * 0.5f), ground, size.x + 2f, floor), text, SMEditorGUI.MutedLine);
                x += w + gap * px;
            }
        }

        private static void Person(float x, float ground, float metre)
        {
            var color = new Color(0.93f, 0.78f, 0.42f);
            float h = 1.8f * metre, w = Mathf.Max(2f, 0.5f * metre), head = Mathf.Max(2f, 0.34f * metre);
            EditorGUI.DrawRect(new Rect(x - w * 0.5f, ground - h * 0.8f, w, h * 0.8f), color);
            EditorGUI.DrawRect(new Rect(x - head * 0.5f, ground - h, head, h * 0.18f), color);
        }

        // ------------------------------------------------------------------ ways

        /// <summary>How wide corridors, doorways and the ways through rooms are, and how the rooms hang together.</summary>
        public void DrawWays()
        {
            SerializedProperty narrowest = P("connections.minPassageWidth"), clear = P("population.clearWay");
            float width = Mathf.Max(Cell, Mathf.Ceil(narrowest.floatValue / Cell - 0.01f) * Cell);
            if (!Section("Ways", "Corridors And Doors", $"at least {width:0.#} m wide", "How wide the ways are, for players and mobs alike, and how the rooms hang together."))
                return;
            DungeonFields.Slider(narrowest, "Narrowest Way", 1f, 6f, "m");
            GameObject widest = DungeonCheck.Widest(profile, out float mob);
            SMEditorGUI.Explain($"Corridors, tunnels and doorways are at least {width:0.#} m wide: {(width >= 3f ? "two players pass each other, and a mob of 2.5 m gets through" : width >= 2.2f ? "a player passes a mob of 1.2 m" : "one behind the other")}." +
                (widest != null ? $" Your widest mob: {widest.name}, {mob:0.#} m." : ""));
            DungeonFields.Cells(P("connections.corridorWidth"), "Corridors", Cell);
            DungeonFields.Chance(P("connections.wideCorridorChance"), "Of Them Wide");
            DungeonFields.Number(clear, "Free Way In Rooms", "m between the furniture");
            DungeonFields.Toggle(P("connections.doubleDoors"), "Double Doors");
            DungeonFields.Chance(P("build.doorChance"), "With A Door");
            if (profile.theme == null || profile.theme.door == null)
            {
                SerializedProperty builtIn = P("build.builtInDoors");
                DungeonFields.Toggle(builtIn, "Built-In Doors");
                SMEditorGUI.Explain(builtIn.boolValue ? "Every kind of dungeon has doors of its own. A door prefab of the look takes their place." : "Without them ordinary doorways stay open: the look has no door prefab.");
            }

            Heading("How They Hang Together");
            DungeonFields.Between(P("connections.loopChance"), "Ways Round", null, (a, b) => $"{a * 100f:0}-{b * 100f:0} %");
            DungeonFields.Between(P("connections.deadEndShare"), "Dead Ends", null, (a, b) => $"{a * 100f:0}-{b * 100f:0} %");
            DungeonFields.Chance(P("connections.secretChance"), "Secret Doors");
            DungeonFields.Chance(P("connections.nicheChance"), "Niches In Walls");
            if (Finer("Ways.More"))
                using (new EditorGUI.IndentLevelScope())
                {
                    DungeonFields.Number(P("connections.nicheSpacing"), "A Niche Every", "cells", least: 3f);
                    DungeonFields.Slider(P("connections.doorCentering"), "Centred Doors", 0f, 20f);
                    DungeonFields.Number(P("connections.turnPenalty"), "Straight Ways", "(0 = winding)");
                    DungeonFields.Slider(P("connections.reuseCost"), "New Ways", 0.05f, 1f);
                    DungeonFields.Cells(P("connections.maxConnectionLength"), "Longest", Cell);
                }
        }

        // ------------------------------------------------------------------ stairs

        /// <summary>The ways from floor to floor, and the first and the last room.</summary>
        public void DrawStairs()
        {
            if (!Section("Stairs", "Stairs, Way In, Way Out", null, "The ways from one floor to the next, and the rooms with the portals."))
                return;
            DungeonFields.Cells(P("links.stairWidth"), "Stairs Are Wide", Cell);
            DungeonFields.Between(P("links.departureDistance"), "How Far Apart", null, (a, b) => a >= 0.55f ? "far apart" : b <= 0.5f ? "close by" : "anywhere");
            DungeonFields.Chance(P("links.extraStairChance"), "A Second Stair");
            DungeonFields.Chance(P("links.dropChance"), "Pits To Jump Into");
            DungeonFields.Chance(P("links.climbChance"), "Roots To Climb");
            DungeonFields.Cells(P("links.entranceSize"), "First Room", Cell);
            DungeonFields.Cells(P("links.exitSize"), "Last Room", Cell);
            if (Finer("Stairs.More"))
                using (new EditorGUI.IndentLevelScope())
                {
                    DungeonFields.Cells(P("links.landingSize"), "Landings", Cell);
                    DungeonFields.Slider(P("links.maxExtraStairs"), "More Stairs", 0f, 3f, "at most");
                    DungeonFields.Cells(P("links.dropSize"), "Pits Are Wide", Cell);
                    DungeonFields.Cells(P("links.climbSize"), "Shafts Are Wide", Cell);
                    DungeonFields.Cells(P("links.edgeMargin"), "From The Edge", Cell);
                    DungeonFields.Cells(P("links.anchorSpacing"), "Between Them", Cell);
                }
        }

        // ------------------------------------------------------------------ the rooms of a floor

        /// <summary>How large ordinary rooms are, and how close together.</summary>
        public void DrawRoomSizes()
        {
            SerializedProperty all = P("rooms.sizes");
            if (!Section("RoomSizes", "Sizes Of Rooms", all.arraySize == 1 ? "1 size" : $"{all.arraySize} sizes", "The rooms on floors of the kinds Rooms, Hybrid and others that are built from single rooms."))
                return;
            float sum = 0f;
            for (int i = 0; i < all.arraySize; i++)
                sum += Mathf.Max(0f, all.GetArrayElementAtIndex(i).FindPropertyRelative("weight").floatValue);
            for (int i = 0; i < all.arraySize; i++)
                if (RoomSize(all.GetArrayElementAtIndex(i), i, sum))
                {
                    int at = i;
                    later += () => SMEditorGUI.Change(profile, "Take out a room size", () => profile.rooms.sizes = profile.rooms.sizes.Where((_, k) => k != at).ToArray());
                }
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (GUI.Button(row.Right(80f), SMEditorGUI.Text("Add A Size"), EditorStyles.miniButton))
                later += () => SMEditorGUI.Change(profile, "Add a room size", () => profile.rooms.sizes = profile.rooms.sizes.Append(new RoomSizeClass { name = "New Size", size = new IntRange(5, 8), weight = 0.5f }).ToArray());
            GUI.Label(row.rest, SMEditorGUI.Text("Halls are higher; bosses go there."), SMEditorGUI.MutedLine);

            Heading("On A Floor");
            DungeonFields.Between(P("rooms.coverage"), "Rooms Take Up", null, (a, b) => $"{a * 100f:0}-{b * 100f:0} %");
            DungeonFields.Cells(P("rooms.spacing"), "Rock Between", Cell);
            DungeonFields.Chance(P("rooms.tightPackingChance"), "Wall To Wall");
            DungeonFields.Chance(P("rooms.aspectVariation"), "Longer Than Wide", null, 0.8f);
            if (Finer("RoomSizes.More"))
                using (new EditorGUI.IndentLevelScope())
                {
                    DungeonFields.Number(P("rooms.placementAttempts"), "Tries", "to fit rooms on a floor", least: 10f);
                    DungeonFields.Slider(P("rooms.spreadCandidates"), "Spread Evenly", 1f, 8f);
                }
        }

        /// <summary>A line with a size of rooms; returns whether it is to be taken out.</summary>
        private bool RoomSize(SerializedProperty s, int line, float sum)
        {
            SerializedProperty size = s.FindPropertyRelative("size"), weight = s.FindPropertyRelative("weight"), hall = s.FindPropertyRelative("hall"), bias = s.FindPropertyRelative("opennessBias");
            SerializedProperty min = size.FindPropertyRelative("min"), max = size.FindPropertyRelative("max");
            Rect r = EditorGUILayout.GetControlRect(false, 42f);
            SMEditorGUI.Paint(r, line % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
            var top = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y + 2f, r.width - 6f, 18f));
            var low = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y + 22f, r.width - 6f, 18f));
            bool gone = GUI.Button(top.Right(16f, 4f), SMEditorGUI.Text("×", "Take it out"), SMEditorGUI.Cross);
            SMEditorGUI.Number(top.Right(38f, 6f), weight, "How often, compared with the others. 0 = never.");
            float part = sum > 0f ? Mathf.Max(0f, weight.floatValue) / sum : 0f;
            SMEditorGUI.Bar(SMEditorGUI.Middle(top.Right(top.rest.width > 230f ? 74f : 46f, 6f), 15f), part, part > 0f ? SMEditorGUI.Percent(part) : "never", null, "How often it is picked.");
            EditorGUI.PropertyField(top.rest, s.FindPropertyRelative("name"), GUIContent.none);
            const string tip = "The length of its sides, in cells.";
            Rect from = low.Left(34f, 12f), to = low.Left(34f, 6f);
            SMEditorGUI.Before(to, "-");
            SMEditorGUI.Whole(from, min, 2, tip);
            SMEditorGUI.Whole(to, max, 2, tip);
            if (max.intValue < min.intValue && GUIUtility.keyboardControl == 0)
                max.intValue = min.intValue;
            GUI.Label(low.Left(low.rest.width > 220f ? 100f : 70f), SMEditorGUI.Text((low.rest.width > 220f ? "cells = " : "= ") + $"{min.intValue * Cell:0.#}-{max.intValue * Cell:0.#} m", tip), SMEditorGUI.MutedLine);
            hall.boolValue = GUI.Toggle(low.Left(44f, 6f), hall.boolValue, SMEditorGUI.Text(" hall", SMEditorGUI.TooltipOf(hall)));
            if (low.rest.width > 84f)
            {
                SMEditorGUI.Number(low.Right(38f, 6f), bias, SMEditorGUI.TooltipOf(bias));
                GUI.Label(low.rest, SMEditorGUI.Text(low.rest.width > 92f ? "on open floors +" : "open +", SMEditorGUI.TooltipOf(bias)), SMEditorGUI.MutedRight);
            }
            return gone;
        }

        private static readonly (RoomShape shape, string field, string name, string means, int w, int h)[] shapes =
        {
            (RoomShape.Rectangle, "rectangle", "Rectangle", "Four plain walls.", 9, 7), (RoomShape.LShape, "lShape", "L", "Goes round a corner.", 10, 10), (RoomShape.TShape, "tShape", "T", "One hall across another.", 11, 10),
            (RoomShape.Cross, "cross", "Cross", "Four arms.", 11, 11), (RoomShape.Circle, "circle", "Round", "A round chamber.", 11, 11), (RoomShape.Octagon, "octagon", "Octagon", "The corners cut off.", 10, 10),
            (RoomShape.Diamond, "diamond", "Diamond", "A square on its tip.", 11, 11), (RoomShape.Composite, "composite", "Several In One", "Rooms run together.", 12, 11), (RoomShape.PillaredHall, "pillaredHall", "Hall With Pillars", "Rows of pillars.", 13, 11),
            (RoomShape.Apse, "apse", "Nave With An Apse", "Ends in a half circle.", 8, 13), (RoomShape.Ring, "ring", "Cloister", "A ring round a solid core.", 12, 12), (RoomShape.Ruined, "ruined", "Ruin", "Broken walls, rubble.", 11, 10),
        };

        /// <summary>What shapes ordinary rooms have.</summary>
        public void DrawShapes()
        {
            SerializedProperty all = P("rooms.shapes");
            int used = shapes.Count(s => all.FindPropertyRelative(s.field).floatValue > 0f);
            if (!Section("Shapes", "Shapes Of Rooms", $"{used} of {shapes.Length} in use", "What the ordinary rooms look like from above."))
                return;
            float sum = shapes.Sum(s => Mathf.Max(0f, all.FindPropertyRelative(s.field).floatValue));
            for (int i = 0; i < shapes.Length; i++)
            {
                SerializedProperty p = all.FindPropertyRelative(shapes[i].field);
                DungeonFields.Weight(p, sum, shapes[i].name, shapes[i].means, PictureOf(i), i, false, 36f, tooltip: SMEditorGUI.TooltipOf(p));
            }
        }

        private static readonly Texture2D[] shapePictures = new Texture2D[shapes.Length];

        private static Texture PictureOf(int i)
        {
            if (shapePictures[i] != null)
                return shapePictures[i];
            if (shapePictures.All(p => p == null))
                AssemblyReloadEvents.beforeAssemblyReload += ForgetShapes;
            (RoomShape shape, string _, string _, string _, int w, int h) = shapes[i];
            ShapeMask mask = null;
            // (Rooms run together may come out as a plain square: that would not show what is meant.)
            for (ulong seed = 0; seed < 12 && (mask == null || shape == RoomShape.Composite && mask.Floor.Count(f => f) > mask.W * mask.H * 0.75f); seed++)
                mask = RoomShapes.Generate(shape, w, h, new DungeonRandom(11u + (ulong)i + seed * 97u));
            const int cell = 4, side = 16;
            var picture = new Texture2D(side * cell, side * cell, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            Color32 rock = new Color32(38, 36, 38, 255), ground = new Color32(196, 184, 164, 255), pillar = new Color32(96, 88, 80, 255);
            var dots = new Color32[side * cell * side * cell];
            int ox = (side - mask.W) / 2, oy = (side - mask.H) / 2;
            for (int y = 0; y < side * cell; y++)
                for (int x = 0; x < side * cell; x++)
                {
                    int cx = x / cell - ox, cy = y / cell - oy;
                    bool inside = cx >= 0 && cy >= 0 && cx < mask.W && cy < mask.H;
                    int c = inside ? cy * mask.W + cx : 0;
                    dots[y * side * cell + x] = inside && mask.Pillar[c] ? pillar : inside && mask.Floor[c] ? ground : rock;
                }
            picture.SetPixels32(dots);
            picture.Apply(false);
            return shapePictures[i] = picture;
        }

        private static void ForgetShapes()
        {
            for (int i = 0; i < shapePictures.Length; i++)
                if (shapePictures[i] != null)
                {
                    Object.DestroyImmediate(shapePictures[i]);
                    shapePictures[i] = null;
                }
        }
    }
}
#endif
