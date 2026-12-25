using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The marks of what is aimed at in a field worked in the world (<see cref="FieldHands"/>): a ring on the soil as wide as
/// the work reaches (the cell for a press of the hands), a ring around a plant's foot, a ring around the fruit or flower
/// aimed at. Gold for what the item in hand will do, green for the hands, red for what cannot be done there.
/// </summary>
[AddComponentMenu("")]
public class FieldMarkers : MonoBehaviour
{
    public static readonly Color Ready = new Color(1f, 0.9f, 0.5f, 0.95f);
    public static readonly Color Hands = new Color(0.7f, 1f, 0.75f, 0.95f);
    public static readonly Color Refused = new Color(1f, 0.42f, 0.36f, 0.9f);

    private const int Segments = 32;
    private const float Lift = 0.025f;
    private readonly List<LineRenderer> lines = new List<LineRenderer>();
    private readonly Vector3[] buffer = new Vector3[Segments + 4];
    private int used;
    private static Material material;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => material = null;

    /// <summary>Starts a frame's marks (those not drawn again before <see cref="End"/> are hidden).</summary>
    public void Begin() => used = 0;

    public void End()
    {
        for (int i = used; i < lines.Count; i++)
            if (lines[i] != null && lines[i].enabled) lines[i].enabled = false;
    }

    public void Hide()
    {
        used = 0;
        End();
    }

    /// <summary>A ring on the soil around <paramref name="center"/> (field-local), following the ground; a square cell when <paramref name="cell"/>.</summary>
    public void GroundRing(SoilField f, Vector2 center, float radius, Color c, bool cell)
    {
        if (f == null) return;
        int n;
        if (cell && f.State != null && f.State.Grid.TryIndex(center, out int index))
        {
            Vector2 mid = f.State.Grid.Center(index);
            float h = f.State.Grid.CellSize * 0.5f;
            n = 0;
            Vector2[] corners = { new Vector2(-h, -h), new Vector2(h, -h), new Vector2(h, h), new Vector2(-h, h) };
            for (int side = 0; side < 4; side++)
            {
                Vector2 a = corners[side], b = corners[(side + 1) % 4];
                for (int k = 0; k < 8; k++)
                    buffer[n++] = f.World(mid + Vector2.Lerp(a, b, k / 8f), Lift);
            }
        }
        else
        {
            radius = Mathf.Max(0.05f, radius);
            n = Segments;
            for (int k = 0; k < n; k++)
            {
                float a = k * Mathf.PI * 2f / n;
                buffer[k] = f.World(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, Lift);
            }
        }
        Draw(n, c, Width(buffer[0]));
    }

    /// <summary>A ring around a plant's foot, as wide as it is drawn.</summary>
    public void PlantRing(SoilField f, PlantState p, Color c)
    {
        if (f == null || p?.data == null) return;
        SoilFieldView.Measure(p, p.data, out _, out float w, out _);
        GroundRing(f, p.position, Mathf.Max(0.07f, w * 0.5f) + 0.04f, c, false);
    }

    /// <summary>A ring around a piece of a plant, facing the camera.</summary>
    public void PieceRing(SoilField f, PlantState p, FruitState piece, Color c)
    {
        if (f == null || p?.data == null || piece == null) return;
        SoilFieldView.Measure(p, p.data, out float h, out float w, out float droop);
        Vector3 foot = new Vector3(p.position.x, f.GroundHeight(p.position) + f.groundOffset, p.position.y);
        if (!SoilFieldView.PiecePlace(p, p.data, piece, foot, h, w, droop, out _, out float size, out Vector3 center)) return;
        Vector3 world = f.transform.TransformPoint(center);
        Camera cam = Camera.main;
        Vector3 right = cam != null ? cam.transform.right : Vector3.right;
        Vector3 up = cam != null ? cam.transform.up : Vector3.up;
        float r = size * 0.65f + 0.025f;
        for (int k = 0; k < Segments; k++)
        {
            float a = k * Mathf.PI * 2f / Segments;
            buffer[k] = world + (right * Mathf.Cos(a) + up * Mathf.Sin(a)) * r;
        }
        Draw(Segments, c, Width(world) * 0.7f);
    }

    /// <summary>Lines keep about the same thickness on screen, near or far.</summary>
    private static float Width(Vector3 at)
    {
        Camera cam = Camera.main;
        float d = cam != null ? Vector3.Distance(cam.transform.position, at) : 4f;
        return Mathf.Clamp(d * 0.0045f, 0.01f, 0.06f);
    }

    private void Draw(int n, Color c, float width)
    {
        LineRenderer lr = Next();
        if (lr == null) return;
        lr.positionCount = n;
        lr.SetPositions(Slice(n));
        lr.startColor = lr.endColor = c;
        lr.widthMultiplier = width;
        lr.enabled = true;
    }

    private readonly Dictionary<int, Vector3[]> slices = new Dictionary<int, Vector3[]>();

    private Vector3[] Slice(int n)
    {
        if (!slices.TryGetValue(n, out Vector3[] a))
        {
            a = new Vector3[n];
            slices[n] = a;
        }
        System.Array.Copy(buffer, a, n);
        return a;
    }

    private LineRenderer Next()
    {
        if (used < lines.Count && lines[used] != null) return lines[used++];
        Material m = Material;
        if (m == null) return null;
        var go = new GameObject("Field Mark");
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.loop = true;
        lr.numCapVertices = 2;
        lr.numCornerVertices = 2;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.sharedMaterial = m;
        lr.textureMode = LineTextureMode.Stretch;
        if (used < lines.Count) lines[used] = lr;
        else lines.Add(lr);
        used++;
        return lr;
    }

    private static Material Material
    {
        get
        {
            if (material != null) return material;
            Shader s = Shader.Find("Sprites/Default");
            if (s == null) s = Shader.Find("Universal Render Pipeline/Unlit");
            if (s == null) s = Shader.Find("Unlit/Color");
            if (s == null) return null;
            material = new Material(s) { name = "Field Marks", hideFlags = HideFlags.DontSave, renderQueue = 3100 };
            return material;
        }
    }
}
