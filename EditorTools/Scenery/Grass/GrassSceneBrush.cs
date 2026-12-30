#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>What the painter's brush does, and how. The window keeps it between sessions.</summary>
[Serializable]
public sealed class GrassPaintSettings
{
    public enum Mode { Paint, Erase, Size, Colour, Ground }

    public Mode mode = Mode.Paint;
    public float radius = 3f, softness = 0.3f, strength = 0.5f;
    // new grass
    public float density = 8f, patchiness, patchSize = 6f;
    public float maxSlope = 45f, headroom = 2f;
    public bool oneSurface = true;
    // what is there
    public bool onlyChosen;
    public float height = 1f, width = 1f;
    public Color colour = Color.white;
    public float brightness = 1f;

    /// <summary>The colour factors of <see cref="colour"/> and <see cref="brightness"/>.</summary>
    public Vector3 Tint => new Vector3(colour.r, colour.g, colour.b) * brightness;

    /// <summary>Sets a planter up for new grass. <paramref name="scale"/>: metres in the world per metre of the field.</summary>
    public void SetUp(GrassPlanter planter, List<GrassSeed> seeds, float scale)
    {
        planter.Density = density * scale * scale;
        planter.Patchiness = patchiness;
        planter.PatchSize = patchSize / scale;
        planter.Seeds.Clear();
        foreach (GrassSeed seed in seeds)
        {
            GrassSeed own = seed;
            own.HeightMin /= scale;
            own.HeightMax /= scale;
            own.WidthMin /= scale;
            own.WidthMax /= scale;
            planter.Seeds.Add(own);
        }
    }
}

/// <summary>
/// The painter's brush in the Scene view: finds the ground under the mouse, draws the brush on it and paints while the left
/// button is held. Shift erases everything, Ctrl (Cmd) only the chosen kinds, [ and ] change the size.
/// </summary>
public sealed class GrassSceneBrush
{
    private const float MinRadius = 0.2f, MaxRadius = 60f;
    private const int RingPoints = 48;
    private static readonly int ControlHint = "GrassSceneBrush".GetHashCode();
    private static readonly string[] UndoNames = { "Paint Grass", "Erase Grass", "Size Grass", "Colour Grass", "Put Grass on the Ground" };

    private readonly GrassPlanter planter = new GrassPlanter();
    private readonly GrassBrush brush = new GrassBrush();
    private readonly Vector3[] ring = new Vector3[RingPoints + 1], inner = new Vector3[RingPoints + 1];

    private GrassEditSession stroke;
    private GrassSurface surface;
    private GrassSpace space;
    private GrassPaintSettings.Mode doing;
    private bool onlyChosen, full;
    private Vector3 last;
    private uint stamps;

    /// <summary>Runs on every event of a Scene view while painting is on. True when a setting changed (a key).</summary>
    public bool OnScene(SceneView view, GrassField field, GrassPaintSettings settings, List<GrassSeed> seeds)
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
    private void Begin(Event e, GrassField field, GrassPaintSettings settings, List<GrassSeed> seeds)
    {
        End();
        if (!Aim(e, field, null, out Vector3 at, out Vector3 _, out Collider on)) return;
        // Shift: everything goes; Ctrl or Cmd: only the chosen kinds.
        bool erase = e.shift || EditorGUI.actionKey;
        doing = erase ? GrassPaintSettings.Mode.Erase : settings.mode;
        onlyChosen = erase ? !e.shift : settings.onlyChosen;
        full = erase;
        space = new GrassSpace(field);
        surface = Surface(field, settings, on);
        stroke = new GrassEditSession(field.Data, UndoNames[(int)doing]);
        last = at;
        Stamp(at, settings, seeds);
        stroke.Apply();
    }

    private void Drag(Event e, GrassField field, GrassPaintSettings settings, List<GrassSeed> seeds, bool ending)
    {
        if (stroke == null || !Aim(e, field, surface.Only, out Vector3 at, out Vector3 _, out Collider _)) return;
        // Stamps along the way, close enough to look like one stroke.
        float step = Mathf.Max(0.05f, settings.radius * 0.35f), way = Vector3.Distance(last, at);
        int count = Mathf.Min(24, Mathf.FloorToInt(way / step));
        Vector3 from = last;
        for (int i = 1; i <= count; i++) Stamp(last = Vector3.Lerp(from, at, i * Mathf.Max(step, way / 24f) / way), settings, seeds);
        // And it reaches the place where the mouse let go.
        bool rest = ending && Vector3.Distance(last, at) > step * 0.25f;
        if (rest) Stamp(last = at, settings, seeds);
        if (rest || count > 0) stroke.Apply();
    }

    private void Stamp(Vector3 at, GrassPaintSettings settings, List<GrassSeed> seeds)
    {
        Vector3 middle = space.ToField.MultiplyPoint3x4(at);
        brush.X = middle.x;
        brush.Z = middle.z;
        brush.Radius = settings.radius / space.Scale;
        brush.Softness = settings.softness;
        brush.Strength = full ? 1f : settings.strength;
        brush.Only = null;
        if (onlyChosen)
        {
            var kinds = new HashSet<int>();
            foreach (GrassSeed seed in seeds) kinds.Add(seed.Type);
            brush.Only = kinds;
        }
        surface.Top = middle.y + Rise(settings) / space.Scale;
        switch (doing)
        {
            case GrassPaintSettings.Mode.Paint:
                settings.SetUp(planter, seeds, space.Scale);
                brush.Strength = 1f;
                planter.Circle(stroke.Canvas, brush, surface.Find);
                break;
            case GrassPaintSettings.Mode.Erase:
                brush.Erase(stroke.Canvas, ++stamps);
                break;
            case GrassPaintSettings.Mode.Size:
                brush.Resize(stroke.Canvas, settings.height / space.Scale, settings.width / space.Scale);
                break;
            case GrassPaintSettings.Mode.Colour:
                brush.Tint(stroke.Canvas, settings.Tint.x, settings.Tint.y, settings.Tint.z);
                break;
            case GrassPaintSettings.Mode.Ground:
                brush.Strength = 1f;
                brush.Settle(stroke.Canvas, surface.Find);
                break;
        }
    }

    // ------------------------------------------------------------------ the ground under the mouse
    /// <summary>How far above the middle of the brush the ground may lie at its edge.</summary>
    private static float Rise(GrassPaintSettings settings) =>
        settings.headroom + settings.radius * Mathf.Tan(Mathf.Min(settings.maxSlope, 60f) * Mathf.Deg2Rad);

    private static GrassSurface Surface(GrassField field, GrassPaintSettings settings, Collider on) => new GrassSurface(field)
    {
        Only = settings.oneSurface ? on : null, MaxSlope = settings.maxSlope, Headroom = settings.headroom
    };

    private static bool Aim(Event e, GrassField field, Collider only, out Vector3 point, out Vector3 normal, out Collider on)
    {
        if (only == null) Physics.SyncTransforms(); // objects moved a moment ago
        Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
        RaycastHit hit;
        bool found = only != null ? only.Raycast(ray, out hit, Mathf.Infinity)
            : field.gameObject.scene.GetPhysicsScene().Raycast(ray.origin, ray.direction, out hit, Mathf.Infinity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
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
    private void Draw(Event e, GrassField field, GrassPaintSettings settings)
    {
        if (GroundAreaHandles.Viewing || !Aim(e, field, surface != null ? surface.Only : null, out Vector3 at, out Vector3 normal, out Collider on)) return;
        bool erase = stroke != null ? doing == GrassPaintSettings.Mode.Erase : e.shift || EditorGUI.actionKey || settings.mode == GrassPaintSettings.Mode.Erase;
        var place = new GrassSpace(field);
        GrassSurface ground = surface ?? Surface(field, settings, on);
        Vector3 middle = place.ToField.MultiplyPoint3x4(at);
        ground.Top = middle.y + Rise(settings) / place.Scale;
        float radius = settings.radius / place.Scale, hard = radius * (1f - settings.softness);
        for (int i = 0; i < RingPoints; i++)
        {
            float angle = i * Mathf.PI * 2f / RingPoints;
            var way = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            ring[i] = OnGround(ground, place, middle, way * radius);
            if (settings.softness > 0.01f) inner[i] = OnGround(ground, place, middle, way * hard);
        }
        ring[RingPoints] = ring[0];
        inner[RingPoints] = inner[0];
        Color old = Handles.color;
        Color colour = erase ? new Color(1f, 0.35f, 0.25f, 1f) : new Color(0.5f, 1f, 0.35f, 1f);
        Handles.color = colour;
        Handles.DrawAAPolyLine(4f, ring);
        Handles.DrawLine(at, at + normal * Mathf.Min(1f, settings.radius * 0.5f));
        colour.a = 0.4f;
        Handles.color = colour;
        if (settings.softness > 0.01f) Handles.DrawAAPolyLine(2f, inner);
        Handles.color = old;
    }

    private static Vector3 OnGround(GrassSurface ground, in GrassSpace space, Vector3 middle, Vector2 offset)
    {
        const float lift = 0.05f;
        if (ground.Drop(middle.x + offset.x, middle.z + offset.y, out Vector3 point, out Vector3 _, out Collider _)) return point + Vector3.up * lift;
        return space.ToWorld.MultiplyPoint3x4(new Vector3(middle.x + offset.x, middle.y, middle.z + offset.y));
    }
}
#endif
