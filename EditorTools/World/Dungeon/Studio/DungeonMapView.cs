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
    /// The map of a test dungeon, floor by floor, with the names of its rooms on it. One can drag it, zoom in and click a room.
    /// Made again in the background whenever the dungeon's settings change. Belongs to a window or an inspector, which disposes
    /// of it.
    /// </summary>
    internal sealed class DungeonMapView : IDisposable
    {
        private static readonly int Hint = "DungeonMapView".GetHashCode();

        private readonly Action repaint;
        public readonly TestDungeon Dungeon;

        /// <summary>What it is coloured by, and what is marked on it.</summary>
        public PreviewMode Mode = PreviewMode.Roles;
        public PreviewThings Things = PreviewThings.Mobs | PreviewThings.Chests | PreviewThings.Mechanics;
        public bool Path = true, Doors = true, Names = true;

        private int floor;
        private Texture2D texture;
        private (int version, int floor, PreviewMode mode, PreviewThings things, bool path, bool doors, int size) painted = (-1, 0, 0, 0, false, false, 0);

        /// <summary>1 = the whole floor.</summary>
        private float zoom = 1f;
        /// <summary>The cell in the middle of the picture (when zoomed in).</summary>
        private Vector2 middle;
        private Vector2 pressed;
        private bool moved;

        private int chosen = -1, chosenFloor, seen = -1;
        private string chosenName;

        public DungeonMapView(Action repaint)
        {
            this.repaint = repaint;
            Dungeon = new TestDungeon(repaint);
        }

        public void Dispose()
        {
            Dungeon.Dispose();
            if (texture != null)
                Object.DestroyImmediate(texture);
        }

        // ------------------------------------------------------------------ what is shown

        public DungeonLayout Layout => Dungeon.Layout;

        /// <summary>The floor that is shown (0 = the top one).</summary>
        public int Floor
        {
            get => Layout != null ? Mathf.Clamp(floor, 0, Layout.Floors.Count - 1) : 0;
            set
            {
                if (floor == value)
                    return;
                floor = value;
                zoom = 1f;
            }
        }

        public FloorLayout Shown => Layout != null ? Layout.Floors[Floor] : null;

        /// <summary>The room that was clicked last (null = none).</summary>
        public Area Chosen => Layout != null && chosen >= 0 && chosenFloor < Layout.Floors.Count && chosen < Layout.Floors[chosenFloor].Areas.Count ? Layout.Floors[chosenFloor].Areas[chosen] : null;

        /// <summary>The room under the mouse (null = none), and the cell.</summary>
        public Area Under { get; private set; }
        public int CellUnder { get; private set; } = -1;

        /// <summary>Shows a room and its floor.</summary>
        public void Choose(Area a)
        {
            chosen = a != null ? a.Id : -1;
            chosenName = a != null ? DungeonWords.Of(a) : null;
            if (a == null)
                return;
            chosenFloor = a.Floor;
            Floor = a.Floor;
        }

        /// <summary>The next dungeon has other rooms: what was chosen is kept only when it is still there.</summary>
        private void Follow()
        {
            if (seen == Dungeon.Version)
                return;
            seen = Dungeon.Version;
            Under = null;
            CellUnder = -1;
            Area a = Chosen;
            if (a == null || DungeonWords.Of(a) != chosenName)
                chosen = -1;
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>One tab for each floor.</summary>
        public void DrawFloors()
        {
            Rect r = EditorGUILayout.GetControlRect(false, 20f);
            if (Layout == null)
                return;
            int count = Layout.Floors.Count;
            float width = Mathf.Min(150f, r.width / count);
            for (int i = 0; i < count; i++)
            {
                FloorSpec spec = Layout.Floors[i].Spec;
                string name = DungeonWords.Of(spec.Style), twist = spec.Modifier != FloorModifier.None ? DungeonWords.Of(spec.Modifier) : null;
                string text = width > 84f ? $"{i} · {name}" : i.ToString();
                GUIStyle style = count == 1 ? EditorStyles.miniButton : i == 0 ? EditorStyles.miniButtonLeft : i == count - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
                if (GUI.Toggle(new Rect(r.x + i * width, r.y, width, r.height), i == Floor, SMEditorGUI.Text(text, $"Floor {i}: {name}{(twist != null ? ", " + twist.ToLowerInvariant() : "")}. {DungeonWords.MeaningOf(spec.Style)}"), style) && i != Floor)
                    Floor = i;
            }
        }

        /// <summary>The map. <paramref name="of"/>: the profile the dungeon is made from (null = the usual settings).</summary>
        public void Draw(Rect r, DungeonProfile of)
        {
            Dungeon.Keep(of);
            int id = GUIUtility.GetControlID(Hint, FocusType.Keyboard, r);
            SMEditorGUI.Paint(r, new Color(0.105f, 0.1f, 0.11f));
            if (Layout == null)
            {
                GUI.Label(new Rect(r.x + 12f, r.y, r.width - 24f, r.height), Dungeon.Problem != null ? "No dungeon could be made with these settings.\n\n" + Dungeon.Problem : "Making a test dungeon...", SMEditorGUI.Centred);
                return;
            }
            Follow();
            FloorLayout f = Shown;
            TileGrid g = f.Grid;
            RectInt foot = f.Spec.Footprint;
            float fit = Mathf.Min((r.width - 8f) / Mathf.Max(8, foot.width + 2), (r.height - 8f) / Mathf.Max(8, foot.height + 2)), scale = fit * zoom;
            if (zoom <= 1f)
                middle = new Vector2(foot.x + foot.width * 0.5f, foot.y + foot.height * 0.5f);
            var all = new Rect(r.width * 0.5f - middle.x * scale, r.height * 0.5f - (g.Height - middle.y) * scale, g.Width * scale, g.Height * scale);

            Handle(r, id, f, scale, all);
            if (Event.current.type == EventType.Repaint)
            {
                Paint(scale);
                GUI.BeginClip(r);
                GUI.DrawTexture(all, texture, ScaleMode.StretchToFill, false);
                if (Chosen != null && chosenFloor == Floor)
                    Outline(Chosen, g, all, scale, new Color(1f, 1f, 1f, 0.9f));
                if (Under != null && Under != Chosen)
                    Outline(Under, g, all, scale, new Color(1f, 1f, 1f, 0.35f));
                if (Names)
                    DrawNames(f, all, scale, r.size);
                GUI.EndClip();
            }
            if (Dungeon.Problem != null)
                Say(r, "These settings make no dungeon: " + Dungeon.Problem.Split('\n')[0]);
            else if (Dungeon.Busy)
                Say(new Rect(r.x, r.y, Mathf.Min(r.width, 90f), r.height), "changing...");
        }

        private static GUIStyle note, tag;
        private static GUIStyle Note => note ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft, wordWrap = true, padding = new RectOffset(5, 5, 0, 0), normal = { textColor = new Color(0.95f, 0.95f, 0.95f) } };
        private static GUIStyle Tag => tag ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(2, 2, 0, 0), margin = new RectOffset(), normal = { textColor = Color.white } };

        private static void Say(Rect r, string text)
        {
            float high = r.width > 100f ? 32f : 18f;
            var at = new Rect(r.x + 6f, r.yMax - high - 6f, r.width - 12f, high);
            SMEditorGUI.Paint(at, new Color(0f, 0f, 0f, 0.65f));
            GUI.Label(at, SMEditorGUI.Text(text, text), Note);
        }

        private void Paint(float scale)
        {
            int size = Mathf.Clamp(Mathf.RoundToInt(scale * EditorGUIUtility.pixelsPerPoint), 2, 12);
            var now = (Dungeon.Version, Floor, Mode, Things, Path, Doors, size);
            if (texture != null && now == painted)
                return;
            painted = now;
            Texture2D made = DungeonPreviewTexture.Draw(Layout, Floor, Mode, size, Path, Things, Doors, texture);
            if (texture != null && texture != made)
                Object.DestroyImmediate(texture);
            texture = made;
            texture.filterMode = FilterMode.Bilinear;
        }

        private static void Outline(Area a, TileGrid g, Rect all, float scale, Color color)
        {
            foreach (int c in a.Cells)
            {
                int x = g.X(c), y = g.Y(c);
                var at = new Rect(all.x + x * scale, all.y + (g.Height - 1 - y) * scale, scale, scale);
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(c, d);
                    if (nb >= 0 && g.Area[nb] == a.Id)
                        continue;
                    EditorGUI.DrawRect(d == 0 ? new Rect(at.x - 1f, at.y - 1f, scale + 2f, 2f) : d == 1 ? new Rect(at.xMax - 1f, at.y - 1f, 2f, scale + 2f) : d == 2 ? new Rect(at.x - 1f, at.yMax - 1f, scale + 2f, 2f) : new Rect(at.x - 1f, at.y - 1f, 2f, scale + 2f), color);
                }
            }
        }

        private readonly List<Rect> taken = new List<Rect>();

        /// <summary>The names of the rooms, the important ones first; one that would lie over another is left out.</summary>
        private void DrawNames(FloorLayout f, Rect all, float scale, Vector2 view)
        {
            taken.Clear();
            foreach (Area a in f.Areas.Where(a => a.Cells.Count > 0 && (a.Role != AreaRole.None || !string.IsNullOrEmpty(a.Tag))).OrderBy(a => a.Role == AreaRole.None ? 1 : 0).ThenByDescending(a => a.Cells.Count))
            {
                GUIContent text = SMEditorGUI.Text(DungeonWords.Of(a));
                Vector2 size = Tag.CalcSize(text);
                var at = new Rect(all.x + a.Center.x * scale - size.x * 0.5f, all.y + (f.Grid.Height - a.Center.y) * scale - 7f, size.x, 14f);
                if (at.xMax < 0f || at.yMax < 0f || at.x > view.x || at.y > view.y || taken.Exists(t => t.Overlaps(at)))
                    continue;
                // (Ordinary rooms only where their name fits in.)
                if (a.Role == AreaRole.None && size.x > (a.Bounds.width + 3) * scale)
                    continue;
                taken.Add(new Rect(at.x - 2f, at.y - 1f, at.width + 4f, at.height + 2f));
                EditorGUI.DrawRect(at, new Color(0f, 0f, 0f, a.Role == AreaRole.None ? 0.4f : 0.66f));
                GUI.Label(at, text, Tag);
            }
        }

        // ------------------------------------------------------------------ the mouse

        private void Handle(Rect r, int id, FloorLayout f, float scale, Rect all)
        {
            Event e = Event.current;
            TileGrid g = f.Grid;
            Vector2 Cell(Vector2 mouse) => new Vector2((mouse.x - r.x - all.x) / scale, g.Height - (mouse.y - r.y - all.y) / scale);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && r.Contains(e.mousePosition):
                    GUIUtility.hotControl = GUIUtility.keyboardControl = id;
                    pressed = e.mousePosition;
                    moved = false;
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    moved |= (e.mousePosition - pressed).sqrMagnitude > 9f;
                    if (moved && zoom > 1f)
                    {
                        middle += new Vector2(-e.delta.x, e.delta.y) / scale;
                        Bound(f);
                        repaint();
                    }
                    e.Use();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    if (!moved)
                        Choose(AreaAt(g, f, Cell(e.mousePosition), out _));
                    repaint();
                    e.Use();
                    break;
                case EventType.ScrollWheel when GUIUtility.keyboardControl == id && r.Contains(e.mousePosition):
                    Vector2 under = Cell(e.mousePosition);
                    float before = zoom;
                    zoom = Mathf.Clamp(zoom * (e.delta.y > 0f ? 1f / 1.25f : 1.25f), 1f, 8f);
                    if (zoom < 1.05f)
                        zoom = 1f;
                    // (What is under the mouse stays there.)
                    middle = under + (middle - under) * (before / zoom);
                    Bound(f);
                    repaint();
                    e.Use();
                    break;
                case EventType.MouseMove:
                {
                    int cell = -1;
                    Area a = r.Contains(e.mousePosition) ? AreaAt(g, f, Cell(e.mousePosition), out cell) : null;
                    if (cell != CellUnder)
                    {
                        Under = a;
                        CellUnder = cell;
                        repaint();
                    }
                    break;
                }
            }
        }

        private void Bound(FloorLayout f)
        {
            RectInt foot = f.Spec.Footprint;
            middle = new Vector2(Mathf.Clamp(middle.x, foot.xMin, foot.xMax), Mathf.Clamp(middle.y, foot.yMin, foot.yMax));
        }

        private static Area AreaAt(TileGrid g, FloorLayout f, Vector2 where, out int cell)
        {
            int x = Mathf.FloorToInt(where.x), y = Mathf.FloorToInt(where.y);
            cell = g.InBounds(x, y) ? g.Index(x, y) : -1;
            return cell >= 0 ? f.AreaAt(cell) : null;
        }

        /// <summary>What is under the mouse, or how to use the map.</summary>
        public string Caption
        {
            get
            {
                if (Layout == null)
                    return "";
                if (Under != null)
                    return DungeonWords.Sentence(Under, Layout.CellSize);
                return "Click a room to see what is in it. Then the mouse wheel zooms, dragging moves the map.";
            }
        }
    }
}
#endif
