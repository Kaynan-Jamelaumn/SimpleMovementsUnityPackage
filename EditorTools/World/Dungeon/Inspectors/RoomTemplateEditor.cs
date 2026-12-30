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
    /// Inspector of a <see cref="RoomTemplate"/>: its floor plan is painted cell by cell (floor, pillars, doors), with ready-made
    /// shapes, mirror painting and marks where it is too narrow or cut off. For a room that is a prefab, the doors are ticked at the
    /// edge of its picture from above.
    /// </summary>
    [CustomEditor(typeof(RoomTemplate))]
    public sealed class RoomTemplateEditor : Editor
    {
        private const float Edge = 22f, Highest = 430f;

        private static readonly (char cell, string name, string tip)[] Brushes =
        {
            (RoomPlan.Floor, "Floor", "Floor to walk on."),
            (RoomPlan.Pillar, "Pillar", "A pillar as high as the room. (Painted on a pillar: floor again.)"),
            (RoomPlan.Door, "Door", "Floor at the edge where a corridor may join the room: only the doors that are needed are opened. (Painted on a door: floor again.)"),
            (RoomPlan.Outside, "Nothing", "Not a part of the room: rock. The right mouse button paints this too."),
        };

        private static int brush;
        private static bool acrossToo = true, downToo;

        private RoomPlan plan;
        private string planText;
        private bool painted;
        private Texture2D picture;
        private readonly RoomSlice slice = new RoomSlice();

        /// <summary>The rooms of dungeons this one is used for.</summary>
        private List<(DungeonProfile profile, RoleRule rule)> uses;

        // While the mouse button is down.
        private static readonly int PaintHint = "RoomTemplateEditor".GetHashCode();
        private char painting;
        private Vector2Int last, corner;
        private bool rectangle;

        private RoomTemplate Template => (RoomTemplate)target;
        /// <summary>The width of a cell in the dungeon it is used in (metres).</summary>
        private float Metres => uses != null && uses.Count > 0 && uses[0].profile != null ? uses[0].profile.cellSize : 1.5f;

        private void OnEnable() => Undo.undoRedoPerformed += LookAgain;

        private void LookAgain() => uses = null;

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= LookAgain;
            if (picture != null)
                DestroyImmediate(picture);
            slice.Dispose();
        }

        public override void OnInspectorGUI()
        {
            uses ??= FindUses();
            serializedObject.Update();
            SerializedProperty mode = serializedObject.FindProperty("mode");
            using (new EditorGUILayout.HorizontalScope())
                for (int i = 0; i < 2; i++)
                {
                    bool on = mode.intValue == i;
                    GUIContent label = i == 0
                        ? SMEditorGUI.Text("Painted Plan", "Paint the floor: walls, floor and ceiling are made from it, like those of any other room.")
                        : SMEditorGUI.Text("My Own Prefab", "A room you built yourself, with its own walls and floor.");
                    if (GUILayout.Toggle(on, label, i == 0 ? EditorStyles.miniButtonLeft : EditorStyles.miniButtonRight) != on)
                        mode.intValue = i;
                }
            GUILayout.Space(4f);
            if (mode.intValue == (int)RoomTemplate.TemplateMode.ShapeMask)
                DrawPlan();
            else
                DrawPrefab();
            DrawUse();
            serializedObject.ApplyModifiedProperties();
            DrawUsedBy();
        }

        // ------------------------------------------------------------------ a painted plan

        private static readonly Color32 NarrowColor = new Color32(214, 158, 84, 255), CutOffColor = new Color32(205, 86, 78, 255);

        private void DrawPlan()
        {
            SerializedProperty mask = serializedObject.FindProperty("shapeMask");
            if (plan == null || planText != mask.stringValue)
                plan = RoomPlan.Read(planText = mask.stringValue);

            DrawBrushes();
            RoomPlan next = DrawGrid() ?? DrawShape();
            if (next != null || painted)
            {
                plan = next ?? plan;
                mask.stringValue = planText = plan.Write();
                painted = false;
            }
            DrawFaults();

            if (SMEditorGUI.Section("Room.Text", "As Text", "to copy and paste", false, "The plan as it is saved: '.' floor, 'P' pillar, 'D' door, '#' nothing."))
            {
                EditorGUI.BeginChangeCheck();
                string text = EditorGUILayout.TextArea(mask.stringValue, GUILayout.MinHeight(60f));
                if (EditorGUI.EndChangeCheck())
                    mask.stringValue = text;
            }
            SerializedProperty pieces = serializedObject.FindProperty("pieces");
            if (SMEditorGUI.Section("Room.Pieces", "Its Own Walls, Floor And Pillars", Template.pieces != null && Template.pieces.IsUsed ? "set" : "the theme's", false,
                    "Building pieces for this room only. Those left empty are the theme's, or made by the generator."))
                DungeonFields.Children(pieces);
        }

        private static void DrawBrushes()
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 22f));
            float wide = Mathf.Min(96f, row.rest.width / Brushes.Length);
            for (int i = 0; i < Brushes.Length; i++)
            {
                Rect r = row.Left(wide, 0f);
                GUIStyle style = i == 0 ? EditorStyles.miniButtonLeft : i == Brushes.Length - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                if (GUI.Toggle(r, brush == i, SMEditorGUI.Text((wide > 76f ? "    " : "  ") + Brushes[i].name, Brushes[i].tip), style) != (brush == i))
                    brush = i;
                var dot = new Rect(r.x + 5f, r.y + 5f, 9f, 9f);
                SMEditorGUI.Paint(dot, SMEditorGUI.LineColor);
                SMEditorGUI.Paint(new Rect(dot.x + 1f, dot.y + 1f, 7f, 7f), i == Brushes.Length - 1 ? SMEditorGUI.GrooveColor : RoomPlan.ColorOf(Brushes[i].cell));
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(SMEditorGUI.Text("Mirror", "What is painted on one side is painted on the other side too."), GUILayout.Width(44f));
                acrossToo = GUILayout.Toggle(acrossToo, SMEditorGUI.Text("Left - Right"), EditorStyles.miniButtonLeft, GUILayout.Width(82f));
                downToo = GUILayout.Toggle(downToo, SMEditorGUI.Text("Up - Down"), EditorStyles.miniButtonRight, GUILayout.Width(82f));
                GUILayout.FlexibleSpace();
            }
            SMEditorGUI.Explain("Hold Shift to paint a whole rectangle.");
        }

        /// <summary>The plan, to be painted on, with buttons at its sides that move them. Returns the new plan when a side was moved.</summary>
        private RoomPlan DrawGrid()
        {
            float size = SizeOfCells(plan.Width, plan.Height);
            Rect area = EditorGUILayout.GetControlRect(false, plan.Height * size + Edge * 2f);
            var grid = new Rect(Mathf.Round(area.x + (area.width - plan.Width * size) * 0.5f), area.y + Edge, plan.Width * size, plan.Height * size);
            RoomPlan next = null;
            for (int side = 0; side < 4; side++)
            {
                Vector2 at = side switch
                {
                    0 => new Vector2(grid.center.x, grid.y - Edge * 0.5f),
                    1 => new Vector2(grid.xMax + Edge * 0.5f, grid.center.y),
                    2 => new Vector2(grid.center.x, grid.yMax + Edge * 0.5f),
                    _ => new Vector2(grid.x - Edge * 0.5f, grid.center.y),
                };
                Vector2 apart = side % 2 == 0 ? new Vector2(9f, 0f) : new Vector2(0f, 9f);
                if (GUI.Button(Around(at - apart), SMEditorGUI.Text("+", "One cell longer on this side."), SideButton))
                    next = plan.Stretched((Dir4)side, true);
                if (GUI.Button(Around(at + apart), SMEditorGUI.Text("-", "One cell shorter on this side."), SideButton))
                    next = plan.Stretched((Dir4)side, false);
            }
            if (next == null)
                PaintOn(grid, size);

            if (Event.current.type == EventType.Repaint)
            {
                SMEditorGUI.Paint(grid, SMEditorGUI.GrooveColor);
                picture = plan.Paint(picture, NarrowColor, CutOffColor);
                GUI.DrawTexture(grid, picture, ScaleMode.StretchToFill, true);
                Lines(grid, plan.Width, plan.Height, size);
                for (int row = 0; row < plan.Height; row++)
                    for (int x = 0; x < plan.Width; x++)
                        if (plan[x, row] == RoomPlan.Door)
                            Doorway(new Rect(grid.x + x * size, grid.y + row * size, size, size), x, row);
                if (GUIUtility.hotControl != 0 && rectangle)
                    Outline(new Rect(grid.x + Mathf.Min(corner.x, last.x) * size, grid.y + Mathf.Min(corner.y, last.y) * size,
                        (Mathf.Abs(corner.x - last.x) + 1) * size, (Mathf.Abs(corner.y - last.y) + 1) * size), SMEditorGUI.Accent, 2f);
            }
            return next;

            static Rect Around(Vector2 at) => new Rect(at.x - 8f, at.y - 8f, 16f, 16f);
        }

        private static GUIStyle sideButton;
        private static GUIStyle SideButton => sideButton ??= new GUIStyle(EditorStyles.miniButton) { fixedHeight = 0f, padding = new RectOffset(0, 0, 0, 1), alignment = TextAnchor.MiddleCenter };

        private static float SizeOfCells(int width, int height) =>
            Mathf.Floor(Mathf.Clamp(Mathf.Min((SMEditorGUI.Width - Edge * 2f) / width, Highest / height), 5f, 26f));

        private static void Lines(Rect grid, int width, int height, float size)
        {
            Color thin = new Color(0f, 0f, 0f, size < 9f ? 0.12f : 0.22f);
            for (int x = 0; x <= width; x++)
                EditorGUI.DrawRect(new Rect(grid.x + x * size, grid.y, 1f, grid.height), thin);
            for (int y = 0; y <= height; y++)
                EditorGUI.DrawRect(new Rect(grid.x, grid.y + y * size, grid.width, 1f), thin);
        }

        private static void Outline(Rect r, Color color, float thick)
        {
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, thick), color);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - thick, r.width, thick), color);
            EditorGUI.DrawRect(new Rect(r.x, r.y, thick, r.height), color);
            EditorGUI.DrawRect(new Rect(r.xMax - thick, r.y, thick, r.height), color);
        }

        /// <summary>A bar where the corridor comes in; a frame round a door that leads nowhere.</summary>
        private void Doorway(Rect r, int x, int row)
        {
            float bar = Mathf.Max(2f, Mathf.Round(r.width * 0.2f));
            if (plan[x, row - 1] == RoomPlan.Outside)
                EditorGUI.DrawRect(new Rect(r.x, r.y - 1f, r.width, bar), Color.white);
            else if (plan[x + 1, row] == RoomPlan.Outside)
                EditorGUI.DrawRect(new Rect(r.xMax - bar + 1f, r.y, bar, r.height), Color.white);
            else if (plan[x, row + 1] == RoomPlan.Outside)
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - bar + 1f, r.width, bar), Color.white);
            else if (plan[x - 1, row] == RoomPlan.Outside)
                EditorGUI.DrawRect(new Rect(r.x - 1f, r.y, bar, r.height), Color.white);
            else
                Outline(r, SMEditorGUI.Bad, bar);
        }

        private void PaintOn(Rect grid, float size)
        {
            int id = GUIUtility.GetControlID(PaintHint, FocusType.Passive, grid);
            Event e = Event.current;
            var at = new Vector2Int(Mathf.FloorToInt((e.mousePosition.x - grid.x) / size), Mathf.FloorToInt((e.mousePosition.y - grid.y) / size));
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button <= 1 && GUI.enabled && grid.Contains(e.mousePosition):
                    GUIUtility.hotControl = id;
                    GUIUtility.keyboardControl = 0;   // (a text field would keep showing the old plan)
                    painting = e.button == 1 ? RoomPlan.Outside : Brushes[brush].cell;
                    if ((painting == RoomPlan.Pillar || painting == RoomPlan.Door) && plan[at.x, at.y] == painting && !e.shift)
                        painting = RoomPlan.Floor;
                    corner = last = at;
                    rectangle = e.shift;
                    if (!rectangle)
                        Dab(at);
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    at.x = Mathf.Clamp(at.x, 0, plan.Width - 1);
                    at.y = Mathf.Clamp(at.y, 0, plan.Height - 1);
                    if (!rectangle)
                        Stroke(last, at);
                    last = at;
                    GUI.changed = true;
                    e.Use();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    if (rectangle)
                        for (int row = Mathf.Min(corner.y, last.y); row <= Mathf.Max(corner.y, last.y); row++)
                            for (int x = Mathf.Min(corner.x, last.x); x <= Mathf.Max(corner.x, last.x); x++)
                                Dab(new Vector2Int(x, row));
                    rectangle = false;
                    e.Use();
                    break;
                case EventType.ContextClick when grid.Contains(e.mousePosition):
                    e.Use();
                    break;
            }
        }

        /// <summary>All cells between two of them: a fast hand leaves no gaps.</summary>
        private void Stroke(Vector2Int from, Vector2Int to)
        {
            int steps = Mathf.Max(1, Mathf.Max(Mathf.Abs(to.x - from.x), Mathf.Abs(to.y - from.y)));
            for (int i = 1; i <= steps; i++)
                Dab(new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(from.x, to.x, i / (float)steps)), Mathf.RoundToInt(Mathf.Lerp(from.y, to.y, i / (float)steps))));
        }

        private void Dab(Vector2Int c)
        {
            int mx = plan.Width - 1 - c.x, my = plan.Height - 1 - c.y;
            Put(c.x, c.y);
            if (acrossToo)
                Put(mx, c.y);
            if (downToo)
                Put(c.x, my);
            if (acrossToo && downToo)
                Put(mx, my);

            void Put(int x, int row)
            {
                if (!plan.Contains(x, row) || plan[x, row] == painting)
                    return;
                plan[x, row] = painting;
                painted = true;
            }
        }

        /// <summary>Its size, and the ready-made shapes. Returns the new plan when one was chosen.</summary>
        private RoomPlan DrawShape()
        {
            RoomPlan next = null;
            float cell = Metres;
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            GUI.Label(row.Left(30f), SMEditorGUI.Text("Size", $"In cells of {cell:0.##} m."));
            EditorGUI.BeginChangeCheck();
            int width = EditorGUI.DelayedIntField(row.Left(36f, 12f), plan.Width);
            Rect second = row.Left(36f, 8f);
            SMEditorGUI.Before(second, "×");
            int height = EditorGUI.DelayedIntField(second, plan.Height);
            if (EditorGUI.EndChangeCheck())
                next = Sized(width, height);
            GUI.Label(row.rest, $"cells = {plan.Width * cell:0.#} × {plan.Height * cell:0.#} m, {plan.Count(RoomPlan.Floor) + plan.Count(RoomPlan.Door)} of floor", SMEditorGUI.MutedLine);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (EditorGUILayout.DropdownButton(SMEditorGUI.Text("New Shape", "A ready-made room of this size."), FocusType.Passive))
                {
                    Rect under = GUILayoutUtility.GetLastRect();
                    var menu = new GenericMenu();
                    int w = Mathf.Max(plan.Width, 5), h = Mathf.Max(plan.Height, 5);
                    foreach ((string name, Func<int, int, RoomPlan> make) in RoomPlan.Shapes)
                        menu.AddItem(new GUIContent(name), false, () => SetPlan(make(w, h), "New room shape"));
                    menu.DropDown(under);
                }
                if (GUILayout.Button(SMEditorGUI.Text("Turn", "A quarter to the right.")))
                    next = plan.Turned();
                if (GUILayout.Button(SMEditorGUI.Text("Mirror", "Left becomes right.")))
                    next = plan.Flipped(false);
                if (GUILayout.Button(SMEditorGUI.Text("Trim", "Takes away empty rows round it.")))
                    next = plan.Trimmed();
            }
            return next;
        }

        /// <summary>The plan drawn out to this many cells, in turn on both sides.</summary>
        private RoomPlan Sized(int width, int height)
        {
            RoomPlan p = plan;
            width = Mathf.Clamp(width, RoomPlan.Least, RoomPlan.Most);
            height = Mathf.Clamp(height, RoomPlan.Least, RoomPlan.Most);
            for (bool other = false; p.Width != width; other = !other)
                p = p.Stretched(other ? Dir4.West : Dir4.East, width > p.Width);
            for (bool other = false; p.Height != height; other = !other)
                p = p.Stretched(other ? Dir4.North : Dir4.South, height > p.Height);
            return p;
        }

        private void SetPlan(RoomPlan p, string what)
        {
            SMEditorGUI.Change(target, what, () => Template.shapeMask = p.Write());
            Repaint();
        }

        /// <summary>What is wrong with the plan, in words.</summary>
        private void DrawFaults()
        {
            int doors = 0, closed = 0, narrow = 0, cut = 0;
            bool[] reached = plan.Reached();
            for (int row = 0; row < plan.Height; row++)
                for (int x = 0; x < plan.Width; x++)
                {
                    if (plan.Opens(x, row))
                        doors++;
                    else if (plan[x, row] == RoomPlan.Door)
                        closed++;
                    if (plan.Walkable(x, row) && !reached[row * plan.Width + x])
                        cut++;
                    else if (plan.Narrow(x, row))
                        narrow++;
                }
            if (plan.Count(RoomPlan.Floor) + plan.Count(RoomPlan.Door) == 0)
                SMEditorGUI.Note("There is no floor yet: paint some, or take a ready-made shape.", MessageType.Error);
            else if (doors == 0)
                SMEditorGUI.Note("No way in: paint a door on a floor cell at the edge. Until then no dungeon uses this room.", MessageType.Error);
            else if (cut > 0)
                SMEditorGUI.Note("The red cells can't be reached from any door.", MessageType.Warning);
            if (closed > 0)
                SMEditorGUI.Note($"{(closed == 1 ? "A door is" : closed + " doors are")} not at the edge of the room (red frame): no corridor gets there.", MessageType.Warning);
            if (narrow > 0)
                SMEditorGUI.Explain($"Orange: only {Metres:0.#} m wide. Broad mobs, and players side by side, don't get through there.");
        }

        // ------------------------------------------------------------------ a room of one's own

        private void DrawPrefab()
        {
            SerializedProperty prefab = serializedObject.FindProperty("prefab"), footprint = serializedObject.FindProperty("footprint"), pivot = serializedObject.FindProperty("pivot"),
                offset = serializedObject.FindProperty("prefabOffset"), old = serializedObject.FindProperty("legacyRoomBehaviour");
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.ObjectField(prefab, new GUIContent("Room", SMEditorGUI.TooltipOf(prefab)));
            bool chosen = EditorGUI.EndChangeCheck() && prefab.objectReferenceValue != null;
            var room = prefab.objectReferenceValue as GameObject;
            if (room == null)
            {
                SMEditorGUI.Note("Choose the prefab of a room: with floor, walls and colliders of its own, its floor at a height of 0, and openings where doors may be.", MessageType.Error);
                return;
            }
            float cell = Metres;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PropertyField(footprint, new GUIContent("Covers (Cells)"));
                if (GUILayout.Button(SMEditorGUI.Text("Measure", "Finds its size, its middle and the openings in its walls."), EditorStyles.miniButton, GUILayout.Width(62f)))
                    chosen = true;
            }
            if (chosen && RoomSlice.Measure(room, cell, out Vector2Int cells, out Vector2 middle))
            {
                footprint.vector2IntValue = cells;
                pivot.intValue = (int)RoomTemplate.Pivot.Center;
                offset.vector3Value = new Vector3(-middle.x, offset.vector3Value.y, -middle.y);
                old.boolValue = room.GetComponent<RoomBehaviour>() != null;
            }
            Vector2Int size = Vector2Int.Min(Vector2Int.Max(Vector2Int.one, footprint.vector2IntValue), Vector2Int.one * 80);
            SMEditorGUI.Explain($"= {size.x * cell:0.#} × {size.y * cell:0.#} m, with cells of {cell:0.##} m.");
            Texture from = slice.Of(room, size, cell, (RoomTemplate.Pivot)pivot.intValue, offset.vector3Value);
            if (chosen)
                FindDoors(serializedObject.FindProperty("sockets"));
            DrawDoors(room, from, size, old.boolValue);

            if (SMEditorGUI.Section("Room.Place", "Where It Stands", null, false, "When the picture does not fill the grid."))
            {
                EditorGUILayout.PropertyField(pivot, new GUIContent("Its Pivot Is"));
                EditorGUILayout.PropertyField(offset, new GUIContent("Moved By (m)"));
                EditorGUILayout.PropertyField(old, new GUIContent("Old Room Behaviour"));
            }
        }

        /// <summary>Makes a door of every opening in its walls that has none yet, and forgets those outside of it.</summary>
        private void FindDoors(SerializedProperty sockets)
        {
            Vector2Int size = serializedObject.FindProperty("footprint").vector2IntValue;
            for (int i = sockets.arraySize - 1; i >= 0; i--)
            {
                SerializedProperty s = sockets.GetArrayElementAtIndex(i);
                if (s.FindPropertyRelative("offset").intValue >= (s.FindPropertyRelative("side").intValue % 2 == 0 ? size.x : size.y))
                    sockets.DeleteArrayElementAtIndex(i);
            }
            foreach ((Dir4 side, int offset) in slice.Openings())
                if (SocketAt(sockets, side, offset) < 0)
                    AddSocket(sockets, side, offset);
        }

        /// <summary>The room from above; its doors are ticked at the edge.</summary>
        private void DrawDoors(GameObject room, Texture from, Vector2Int cells, bool old)
        {
            float size = SizeOfCells(cells.x, cells.y);
            Rect area = EditorGUILayout.GetControlRect(false, cells.y * size + 20f);
            var grid = new Rect(Mathf.Round(area.x + (area.width - cells.x * size) * 0.5f), area.y + 10f, cells.x * size, cells.y * size);
            SerializedProperty sockets = serializedObject.FindProperty("sockets");
            if (Event.current.type == EventType.Repaint)
            {
                SMEditorGUI.Paint(grid, SMEditorGUI.GrooveColor);
                if (from != null)
                    GUI.DrawTexture(grid, from, ScaleMode.StretchToFill, false);
                Lines(grid, cells.x, cells.y, size);
            }
            int doors = 0;
            for (int side = 0; side < 4; side++)
                for (int k = 0; k < (side % 2 == 0 ? cells.x : cells.y); k++)
                {
                    int at = old ? -1 : SocketAt(sockets, (Dir4)side, k);
                    bool open = old ? k == (side % 2 == 0 ? cells.x : cells.y) / 2 : at >= 0;
                    doors += open ? 1 : 0;
                    // (From the west for north and south, from the south for east and west.)
                    Rect r = side % 2 == 0
                        ? new Rect(grid.x + k * size + 1f, side == 0 ? grid.y - 9f : grid.yMax + 1f, size - 1f, 8f)
                        : new Rect(side == 1 ? grid.xMax + 1f : grid.x - 9f, grid.yMax - (k + 1) * size + 1f, 8f, size - 1f);
                    SMEditorGUI.Paint(r, open ? RoomPlan.ColorOf(RoomPlan.Door) : SMEditorGUI.HeaderColor);
                    if (old || !GUI.Button(r, SMEditorGUI.Text("", open ? "A door: click to close it for good." : "Click where the prefab has an opening."), GUIStyle.none))
                        continue;
                    if (at >= 0)
                        sockets.DeleteArrayElementAtIndex(at);
                    else
                        AddSocket(sockets, (Dir4)side, k);
                }
            if (old)
            {
                SMEditorGUI.Explain("It has a Room Behaviour: a door in the middle of each side, opened and closed by that.");
                return;
            }
            if (doors == 0)
                SMEditorGUI.Note("No way in: click at the edge of the picture wherever the prefab has an opening.", MessageType.Error);
            else
                SMEditorGUI.Explain("Click at the edge to set and clear doors. Several beside each other: an opening that wide - 3 m let everybody through.");
            DrawLeaves(sockets, room);
        }

        private static int SocketAt(SerializedProperty sockets, Dir4 side, int offset)
        {
            for (int i = 0; i < sockets.arraySize; i++)
            {
                SerializedProperty s = sockets.GetArrayElementAtIndex(i);
                if (s.FindPropertyRelative("side").intValue == (int)side && s.FindPropertyRelative("offset").intValue == offset)
                    return i;
            }
            return -1;
        }

        private static void AddSocket(SerializedProperty sockets, Dir4 side, int offset)
        {
            sockets.InsertArrayElementAtIndex(sockets.arraySize);
            SerializedProperty s = sockets.GetArrayElementAtIndex(sockets.arraySize - 1);
            s.FindPropertyRelative("side").intValue = (int)side;
            s.FindPropertyRelative("offset").intValue = offset;
            s.FindPropertyRelative("openChild").stringValue = "";
            s.FindPropertyRelative("closedChild").stringValue = "";
        }

        private static readonly string[] Sides = { "Top", "Right", "Bottom", "Left" };

        /// <summary>The parts of the prefab that open or close each door.</summary>
        private void DrawLeaves(SerializedProperty sockets, GameObject room)
        {
            if (sockets.arraySize == 0 || !SMEditorGUI.Section("Room.Leaves", "What Closes An Unused Door", null, false,
                    "A door no corridor leads to has to be closed: choose the part of the prefab that does that. It is hidden when the door is used."))
                return;
            for (int i = 0; i < sockets.arraySize; i++)
            {
                SerializedProperty s = sockets.GetArrayElementAtIndex(i), open = s.FindPropertyRelative("openChild"), closed = s.FindPropertyRelative("closedChild");
                var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                GUI.Label(row.Left(66f), $"{Sides[s.FindPropertyRelative("side").intValue & 3]} {s.FindPropertyRelative("offset").intValue + 1}", SMEditorGUI.RowName);
                float half = (row.rest.width - 4f) * 0.5f;
                PartField(row.Left(half), closed, room, "closed by: ", "Shown while no corridor joins here: a piece of wall.");
                PartField(row.rest, open, room, "open: ", "Shown when a corridor joins here: a door frame, an arch.");
            }
        }

        private void PartField(Rect r, SerializedProperty path, GameObject room, string label, string tooltip)
        {
            string now = path.stringValue;
            bool gone = now.Length > 0 && room.transform.Find(now) == null;
            GUIContent text = SMEditorGUI.Text(label + (now.Length == 0 ? "nothing" : (gone ? "missing " : "") + now.Substring(now.LastIndexOf('/') + 1)), gone ? $"The prefab has no part called {now}." : tooltip);
            if (!EditorGUI.DropdownButton(r, text, FocusType.Passive))
                return;
            var menu = new GenericMenu();
            string at = path.propertyPath;
            menu.AddItem(new GUIContent("Nothing"), now.Length == 0, () => SetPart(at, ""));
            menu.AddSeparator("");
            int most = 300;
            AddParts(menu, room.transform, "", at, now, ref most);
            menu.DropDown(r);
        }

        private void AddParts(GenericMenu menu, Transform of, string path, string property, string now, ref int most)
        {
            foreach (Transform child in of)
            {
                if (most-- <= 0)
                    return;
                string its = path + child.name;
                // (A part with parts of its own is a submenu: itself is the first thing in it.)
                menu.AddItem(new GUIContent(child.childCount > 0 ? its + "/(All Of It)" : its), now == its, () => SetPart(property, its));
                AddParts(menu, child, its + "/", property, now, ref most);
            }
        }

        private void SetPart(string property, string part)
        {
            serializedObject.Update();
            serializedObject.FindProperty(property).stringValue = part;
            serializedObject.ApplyModifiedProperties();
        }

        // ------------------------------------------------------------------ what it is

        private void DrawUse()
        {
            SerializedProperty role = serializedObject.FindProperty("role"), tag = serializedObject.FindProperty("tag");
            if (!SMEditorGUI.Section("Room.Use", "What It Is", role.intValue == 0 ? null : DungeonWords.Of((AreaRole)role.intValue)))
                return;
            DungeonFields.Role(role, "Makes The Room", "What a maze block of this shape becomes, or a room whose rule says nothing else.", "What Its Rule Says");
            EditorGUILayout.PropertyField(tag, new GUIContent("Tag"));
            DungeonFields.Zones(serializedObject.FindProperty("styles"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("weight"), new GUIContent("Weight"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("ceilingHeight"), new GUIContent("Ceiling (0 = Usual)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("allowPopulation"), new GUIContent("Mobs And Props"));
        }

        private List<(DungeonProfile, RoleRule)> FindUses()
        {
            var found = new List<(DungeonProfile, RoleRule)>();
            foreach (DungeonProfile p in SMEditorGUI.All<DungeonProfile>())
            {
                if (p.roles != null)
                    foreach (RoleRule r in p.roles)
                        if (r != null && r.templates != null && Array.IndexOf(r.templates, Template) >= 0)
                            found.Add((p, r));
                if (p.maze != null && p.maze.templates != null && p.maze.templates.Contains(Template))
                    found.Add((p, null));
            }
            return found;
        }

        private void DrawUsedBy()
        {
            if (!SMEditorGUI.Section("Room.UsedBy", "Used For", uses.Count == 0 ? "nothing yet" : uses.Count == 1 ? "1 room" : $"{uses.Count} rooms"))
                return;
            int gone = -1;
            for (int i = 0; i < uses.Count; i++)
            {
                (DungeonProfile profile, RoleRule rule) = uses[i];
                if (profile == null)
                    continue;
                var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                if (GUI.Button(row.Right(18f, 2f), SMEditorGUI.Text("×", "Not for this one any more."), SMEditorGUI.Cross))
                    gone = i;
                if (GUI.Button(row.Right(46f), SMEditorGUI.Text("Open", "Shows the dungeon in the Inspector."), EditorStyles.miniButton))
                    SMEditorGUI.Show(profile);
                GUI.Label(row.rest, $"<b>{(rule != null ? rule.name : "Maze Blocks")}</b> in {profile.name}", SMEditorGUI.RowName);
            }
            if (gone >= 0)
            {
                (DungeonProfile profile, RoleRule rule) = uses[gone];
                SMEditorGUI.Change(profile, "Take out a room template", () =>
                {
                    if (rule != null)
                        rule.templates = rule.templates.Where(t => t != Template).ToArray();
                    else
                        profile.maze.templates = profile.maze.templates.Where(t => t != Template).ToArray();
                });
                uses = FindUses();
            }
            if (uses.Count == 0)
                SMEditorGUI.Explain("No dungeon has this room yet. Give it to one of the special rooms of a dungeon: whenever there is place for it, the room gets this shape.");
            if (!EditorGUILayout.DropdownButton(SMEditorGUI.Text("Use It For..."), FocusType.Passive))
                return;
            Rect under = GUILayoutUtility.GetLastRect();
            var menu = new GenericMenu();
            List<DungeonProfile> profiles = SMEditorGUI.All<DungeonProfile>();
            if (profiles.Count == 0)
                menu.AddDisabledItem(new GUIContent("There Is No Dungeon Profile Yet"));
            foreach (DungeonProfile p in profiles)
            {
                foreach (RoleRule r in p.roles ?? new List<RoleRule>())
                    if (r != null && (r.templates == null || Array.IndexOf(r.templates, Template) < 0))
                        menu.AddItem(new GUIContent($"{p.name}/{DungeonWords.NameOf(r).Replace('/', '-')}"), false, () => UseFor(p, r));
                if (p.maze != null)
                    menu.AddItem(new GUIContent($"{p.name}/Blocks Of Maze Floors"), false, () => UseFor(p, null));
            }
            menu.DropDown(under);
        }

        private void UseFor(DungeonProfile p, RoleRule r)
        {
            SMEditorGUI.Change(p, "Use a room template", () =>
            {
                if (r != null)
                    r.templates = (r.templates ?? new RoomTemplate[0]).Append(Template).ToArray();
                else
                    p.maze.templates = (p.maze.templates ?? new RoomTemplate[0]).Append(Template).ToArray();
            });
            uses = FindUses();
            Repaint();
        }
    }
}
#endif
