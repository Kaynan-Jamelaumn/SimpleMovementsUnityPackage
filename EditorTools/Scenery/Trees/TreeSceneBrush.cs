#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>What the tree painter's brush does, and how. The window keeps it between sessions.</summary>
[Serializable]
public sealed class TreePaintSettings
{
    public enum Mode { Paint, Single, Erase, Size, Colour, Ground }

    public Mode mode = Mode.Paint;
    public float radius = 15f, softness = 0.2f, strength = 0.5f;
    // new trees
    public float spacing = 6f, patchiness, patchSize = 30f;
    public float lean = 3f, followSlope, sink = 0.05f;
    public float maxSlope = 40f, headroom = 4f;
    /// <summary>Heights and widths of their own (least, most; 1 = as modelled) in place of each kind's Size Range.</summary>
    public bool randomSize;
    public Vector2 tall = new Vector2(0.8f, 1.3f), wide = new Vector2(0.8f, 1.2f);
    public bool oneSurface = true;
    // what is there
    public bool onlyChosen;
    public float size = 1f;
    public Color colour = new Color(0.85f, 0.45f, 0.12f);
    public float much = 1f;

    /// <summary>Sets a grove up for new trees. <paramref name="scale"/>: metres in the world per metre of the field.</summary>
    public void SetUp(TreeGrove grove, List<TreeSeed> seeds, float scale)
    {
        grove.Spacing = spacing / scale;
        grove.Patchiness = patchiness;
        grove.PatchSize = patchSize / scale;
        grove.Lean = lean * Mathf.Deg2Rad;
        grove.FollowSlope = followSlope;
        grove.Sink = sink;
        grove.Seeds.Clear();
        foreach (TreeSeed seed in seeds)
        {
            TreeSeed own = seed;
            if (randomSize)
            {
                own.Apart = true;
                own.SizeMin = tall.x;
                own.SizeMax = tall.y;
                own.WidthMin = wide.x / scale;
                own.WidthMax = wide.y / scale;
            }
            own.SizeMin /= scale;
            own.SizeMax /= scale;
            grove.Seeds.Add(own);
        }
    }
}

/// <summary>
/// The tree painter's brush in the Scene view: finds the ground under the mouse, draws the brush on it and paints while the
/// left button is held. Shift erases everything, Ctrl (Cmd) only the chosen kinds, [ and ] change the size.
/// </summary>
public sealed class TreeSceneBrush
{
    private const float MinRadius = 0.5f, MaxRadius = 150f;
    private const int RingPoints = 48;
    private static readonly int ControlHint = "TreeSceneBrush".GetHashCode();
    private static readonly string[] UndoNames = { "Paint Trees", "Plant Tree", "Erase Trees", "Size Trees", "Colour Trees", "Put Trees on the Ground" };

    private readonly Vector3[] ring = new Vector3[RingPoints + 1], inner = new Vector3[RingPoints + 1];
    private TreeEditSession stroke;
    private GrassSurface surface;
    private GrassSpace space;
    private TreePaintSettings.Mode doing;
    private HashSet<int> only;
    private bool full;
    private Vector3 last;
    private uint stamps;

    /// <summary>Runs on every event of a Scene view while painting is on. True when a setting changed (a key).</summary>
    public bool OnScene(SceneView view, TreeField field, TreePaintSettings settings, List<TreeSeed> seeds)
    {
        Event e = Event.current;
        int id = GUIUtility.GetControlID(ControlHint, FocusType.Passive);
        switch (e.GetTypeForControl(id))
        {
            case EventType.Layout:
                if (!GroundAreaHandles.Viewing) HandleUtility.AddDefaultControl(id);
                break;
            case EventType.MouseMove:
                view.Repaint();
                break;
            case EventType.MouseDown:
                if (!GroundAreaHandles.GroundClick(e, id)) break;
                Begin(e, field, settings, seeds);
                GroundAreaHandles.TakeClick(e, id);
                break;
            case EventType.MouseDrag:
                if (GUIUtility.hotControl != id) break;
                Drag(e, field, settings, seeds, false);
                e.Use();
                break;
            case EventType.MouseUp:
                if (GUIUtility.hotControl == id)
                {
                    Drag(e, field, settings, seeds, true);
                    End();
                }
                GroundAreaHandles.ReleaseClick(e, id);
                break;
            case EventType.KeyDown:
                float factor = e.keyCode == KeyCode.LeftBracket ? 1f / 1.15f : e.keyCode == KeyCode.RightBracket ? 1.15f : 0f;
                if (factor <= 0f) break;
                settings.radius = Mathf.Clamp(settings.radius * factor, MinRadius, MaxRadius);
                e.Use();
                view.Repaint();
                return true;
            case EventType.Repaint:
                Draw(e, field, settings);
                break;
        }
        return false;
    }

    /// <summary>Ends a stroke that is still going on.</summary>
    public void End()
    {
        stroke?.Finish();
        stroke = null;
        surface = null;
    }

    // ------------------------------------------------------------------ strokes
    private void Begin(Event e, TreeField field, TreePaintSettings settings, List<TreeSeed> seeds)
    {
        End();
        if (!Aim(e, field, null, out Vector3 at, out Vector3 _, out Collider on)) return;
        // Shift: everything goes; Ctrl or Cmd: only the chosen kinds.
        bool erase = e.shift || EditorGUI.actionKey;
        doing = erase ? TreePaintSettings.Mode.Erase : settings.mode;
        full = erase;
        only = null;
        if (erase ? !e.shift : settings.onlyChosen)
        {
            only = new HashSet<int>();
            foreach (TreeSeed seed in seeds) only.Add(seed.Kind);
        }
        space = TreeEditSession.SpaceOf(field);
        surface = Surface(field, settings, on, doing);
        stroke = new TreeEditSession(field, UndoNames[(int)doing]);
        last = at;
        if (Stamp(at, settings, seeds) > 0) stroke.Apply();
    }

    private void Drag(Event e, TreeField field, TreePaintSettings settings, List<TreeSeed> seeds, bool ending)
    {
        if (stroke == null || doing == TreePaintSettings.Mode.Single || !Aim(e, field, surface.Only, out Vector3 at, out Vector3 _, out Collider _)) return;
        // Stamps along the way, close enough to look like one stroke.
        float step = Mathf.Max(0.2f, settings.radius * 0.35f), way = Vector3.Distance(last, at);
        int count = Mathf.Min(16, Mathf.FloorToInt(way / step)), changed = 0;
        Vector3 from = last;
        for (int i = 1; i <= count; i++) changed += Stamp(last = Vector3.Lerp(from, at, i * Mathf.Max(step, way / 16f) / way), settings, seeds);
        // And it reaches the place where the mouse let go.
        if (ending && Vector3.Distance(last, at) > step * 0.25f) changed += Stamp(last = at, settings, seeds);
        if (changed > 0) stroke.Apply();
    }

    /// <summary>What the brush does at one place. Returns how many trees it changed.</summary>
    private int Stamp(Vector3 at, TreePaintSettings settings, List<TreeSeed> seeds)
    {
        Vector3 middle = space.ToField.MultiplyPoint3x4(at);
        TreeGrove grove = stroke.Grove;
        float radius = settings.radius / space.Scale, strength = full ? 1f : settings.strength;
        surface.Top = middle.y + Rise(settings) / space.Scale;
        settings.SetUp(grove, seeds, space.Scale);
        switch (doing)
        {
            case TreePaintSettings.Mode.Paint:
                return grove.Plant(middle.x, middle.z, radius, settings.softness, 1f, surface.Find);
            case TreePaintSettings.Mode.Single:
                // Somebody points at this very place: right where the mouse is.
                surface.Top = middle.y + 0.5f;
                return grove.PlantOne(middle.x, middle.z, (uint)(EditorApplication.timeSinceStartup * 1000.0) + ++stamps, surface.Find) ? 1 : 0;
            case TreePaintSettings.Mode.Erase:
                return grove.Erase(middle.x, middle.z, radius, strength, only, ++stamps);
            case TreePaintSettings.Mode.Size when settings.randomSize:
                return grove.Vary(middle.x, middle.z, radius, settings.softness, strength, settings.tall.x / space.Scale, settings.tall.y / space.Scale,
                    settings.wide.x / space.Scale, settings.wide.y / space.Scale, only);
            case TreePaintSettings.Mode.Size:
                return grove.Resize(middle.x, middle.z, radius, settings.softness, strength, settings.size / space.Scale, only);
            case TreePaintSettings.Mode.Colour:
                return grove.Tint(middle.x, middle.z, radius, settings.softness, strength, settings.colour.r, settings.colour.g, settings.colour.b, settings.much, only);
            default:
                return grove.Settle(middle.x, middle.z, radius, surface.Find);
        }
    }

    // ------------------------------------------------------------------ the ground under the mouse
    /// <summary>How far above the middle of the brush the ground may lie at its edge.</summary>
    private static float Rise(TreePaintSettings settings) =>
        settings.headroom + settings.radius * Mathf.Tan(Mathf.Min(settings.maxSlope, 60f) * Mathf.Deg2Rad);

    private static GrassSurface Surface(TreeField field, TreePaintSettings settings, Collider on, TreePaintSettings.Mode mode)
    {
        GrassSurface surface = TreeEditSession.SurfaceOf(field);
        surface.Only = settings.oneSurface ? on : null;
        bool picky = mode == TreePaintSettings.Mode.Paint;
        surface.MaxSlope = picky ? settings.maxSlope : 90f;
        surface.Headroom = picky ? settings.headroom : 0f;
        return surface;
    }

    private static bool Aim(Event e, TreeField field, Collider only, out Vector3 point, out Vector3 normal, out Collider on)
    {
        if (only == null) Physics.SyncTransforms(); // objects moved a moment ago
        Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
        RaycastHit hit;
        bool found = only != null ? only.Raycast(ray, out hit, Mathf.Infinity)
            : GrassSurface.Raycast(field.gameObject.scene.GetPhysicsScene(), ray.origin, ray.direction, Mathf.Infinity, Physics.DefaultRaycastLayers, TreeEditSession.IsTree, out hit);
        point = hit.point;
        normal = hit.normal;
        on = hit.collider;
        if (!found) return false;
        // A tree of a Terrain is a part of its collider: the brush stays on the ground.
        if (on is TerrainCollider terrain && GrassSurface.OnTerrain(terrain, point, out Vector3 below, out Vector3 up))
        {
            point = below;
            normal = up;
        }
        return true;
    }

    // ------------------------------------------------------------------ drawing
    private void Draw(Event e, TreeField field, TreePaintSettings settings)
    {
        if (GroundAreaHandles.Viewing || !Aim(e, field, surface != null ? surface.Only : null, out Vector3 at, out Vector3 normal, out Collider on)) return;
        bool erase = stroke != null ? doing == TreePaintSettings.Mode.Erase : e.shift || EditorGUI.actionKey || settings.mode == TreePaintSettings.Mode.Erase;
        bool single = !erase && settings.mode == TreePaintSettings.Mode.Single;
        GrassSpace place = TreeEditSession.SpaceOf(field);
        GrassSurface ground = surface ?? Surface(field, settings, on, settings.mode);
        Vector3 middle = place.ToField.MultiplyPoint3x4(at);
        ground.Top = middle.y + Rise(settings) / place.Scale;
        float radius = (single ? Mathf.Max(0.5f, settings.spacing * 0.5f) : settings.radius) / place.Scale, hard = radius * (1f - settings.softness);
        bool soft = settings.softness > 0.01f && !single && !erase;
        for (int i = 0; i < RingPoints; i++)
        {
            float angle = i * Mathf.PI * 2f / RingPoints;
            var way = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            ring[i] = OnGround(ground, place, middle, way * radius);
            if (soft) inner[i] = OnGround(ground, place, middle, way * hard);
        }
        ring[RingPoints] = ring[0];
        inner[RingPoints] = inner[0];
        Color old = Handles.color;
        Color colour = erase ? new Color(1f, 0.35f, 0.25f, 1f) : new Color(0.5f, 1f, 0.35f, 1f);
        Handles.color = colour;
        Handles.DrawAAPolyLine(4f, ring);
        Handles.DrawLine(at, at + normal * Mathf.Min(3f, settings.radius * 0.5f));
        colour.a = 0.4f;
        Handles.color = colour;
        if (soft) Handles.DrawAAPolyLine(2f, inner);
        Handles.color = old;
    }

    private static Vector3 OnGround(GrassSurface ground, in GrassSpace space, Vector3 middle, Vector2 offset)
    {
        const float lift = 0.1f;
        if (ground.Drop(middle.x + offset.x, middle.z + offset.y, out Vector3 point, out Vector3 _, out Collider _)) return point + Vector3.up * lift;
        return space.ToWorld.MultiplyPoint3x4(new Vector3(middle.x + offset.x, middle.y, middle.z + offset.y));
    }
}
#endif
