using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Water that fills a hole in the ground: a pond, a lake, a moat dug into a Unity terrain. The object stands somewhere in the
/// hole and its height is the water level; everything lower that is connected to it is under water. Make one with
/// Tools ▸ Painted Terrain ▸ Fill a Hole With Water. Rotation and scale have no meaning here.
/// <para>
/// The shape of the water is worked out in the Editor and kept in the scene as a few kilobytes. It is used for the surface that
/// is drawn and for swimming (<see cref="SwimmableWater"/>), so characters swim exactly where there is water and never on dry
/// land next to it. The waves are only a picture: characters swim at the still level, the same on every computer.
/// </para>
/// If a game changes the level or the ground while it runs, call <see cref="Refill"/>.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Water Basin")]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(SwimmableWater))]
public sealed class WaterBasin : MonoBehaviour, IWaterShape
{
    [Tooltip("How big the waves are here, compared to what the water's material says. Small ponds get smaller waves by themselves.")]
    [SerializeField, Range(0f, 2f)] private float waves = 1f;
    [Tooltip("For a river: how fast the water runs (metres per second). 0 = it stands still. It needs a look that follows the current, such as Natural River.")]
    [SerializeField, Range(0f, 4f)] private float current;
    [Tooltip("Where the river runs to, in degrees: 0 = along the red X axis, 90 = along the blue Z axis. Roughly is enough: it follows its bed by itself. The arrows in the Scene view show it.")]
    [SerializeField, Range(-180f, 180f)] private float currentDirection;
    [Tooltip("How finely the shoreline is followed. 1 is right for nearly everything; higher makes a bigger mesh.")]
    [SerializeField, Range(0.25f, 4f)] private float detail = 1f;
    [Tooltip("Only if the ground is not a Unity terrain: the colliders of the ground the hole is in. Empty = the terrains of the scene.")]
    [SerializeField] private Collider[] ground = new Collider[0];
    [SerializeField, HideInInspector] private byte[] shape;
    [SerializeField, HideInInspector] private Vector3 filledAt;
    [SerializeField, HideInInspector] private bool overflows;
    [SerializeField, HideInInspector] private Shader underwater;

    private static readonly List<WaterBasin> all = new List<WaterBasin>();
    private WaterShape grid;
    private bool gridRead;
    private Mesh mesh;
    private MeshRenderer view;
    private WaveVariation[] variations;
    private WaterWaves.Settings waveSettings;
    private int wavesReadAt = -1;
    private int slot;      // place in the WaterWaveTable, 0 = none
    private float nearCell; // metres between the points of the surface close to the camera
    private Shader seen;
    private bool tessellated;
    private float[] flow; // of this shape and direction: takes a moment to work out
    private WaterShape flowShape;
    private float flowDirection;

    /// <summary>Every basin that is switched on.</summary>
    public static IReadOnlyList<WaterBasin> All => all;

    /// <summary>The shape of the water; null while there is none.</summary>
    public WaterShape Shape
    {
        get
        {
            if (!gridRead)
            {
                grid = WaterShape.Decode(shape);
                gridRead = true;
            }
            return grid;
        }
    }

    /// <summary>World height of the still water.</summary>
    public float Level => transform.position.y;

    /// <summary>The water reaches the end of the ground: it probably ran over the rim of the hole.</summary>
    public bool Overflows => overflows;

    /// <summary>The water was moved since it was filled: <see cref="Refill"/> is due.</summary>
    public bool Moved => (transform.position - filledAt).sqrMagnitude > 1e-6f || !Straight;

    /// <summary>The ground's own colliders; empty = the terrains of the scene.</summary>
    public Collider[] Ground
    {
        get => ground;
        set => ground = value ?? new Collider[0];
    }

    /// <summary>
    /// How fast the water of a river runs (metres per second, on average); 0 = it stands still. Only a picture: characters are not
    /// carried along. Drawn by materials with "Follow The Current" on.
    /// </summary>
    public float Current
    {
        get => current;
        set => SetCurrent(value, currentDirection);
    }

    /// <summary>Where a river runs to, in degrees: 0 = along +x, 90 = along +z. In a long, narrow shape it follows the bed from one
    /// end to the other, and this only says which end it comes from.</summary>
    public float CurrentDirection
    {
        get => currentDirection;
        set => SetCurrent(current, value);
    }

    /// <summary>Sets speed and direction of the current together. Makes the surface again: not for every frame.</summary>
    public void SetCurrent(float metresPerSecond, float degrees)
    {
        current = Mathf.Clamp(metresPerSecond, 0f, 4f);
        currentDirection = Mathf.DeltaAngle(0f, degrees);
        Build();
    }

    /// <summary>The current at a position of the world: x and z in metres per second; none where there is no water.</summary>
    public Vector2 CurrentAt(Vector3 position)
    {
        WaterShape s = Shape;
        if (s == null || current <= 0f || DepthAt(position) <= 0f)
            return Vector2.zero;
        Vector3 origin = transform.position;
        int x = Mathf.Clamp(Mathf.RoundToInt((position.x - origin.x - s.OriginX) / s.Cell), 0, s.Width - 1);
        int z = Mathf.Clamp(Mathf.RoundToInt((position.z - origin.z - s.OriginZ) / s.Cell), 0, s.Length - 1);
        float[] f = Flow();
        int i = (z * s.Width + x) * 2;
        return new Vector2(f[i], f[i + 1]) * current;
    }

    private float[] Flow()
    {
        if (flow == null || flowShape != Shape || !Mathf.Approximately(flowDirection, currentDirection))
        {
            flow = WaterCurrent.Follow(Shape, currentDirection);
            flowShape = Shape;
            flowDirection = currentDirection;
        }
        return flow;
    }

    /// <summary>The material of the water.</summary>
    public Material Material => View != null ? View.sharedMaterial : null;

    /// <summary>The look of the water with a mesh that gets finer near the camera.</summary>
    internal const string TessellatedShader = "SimpleMovements/Anime Water Tessellated";

    /// <summary>Place of its waves in the <see cref="WaterWaveTable"/>; 0 = none.</summary>
    internal int WaveSlot => slot;

    /// <summary>Metres between the points of the surface that is drawn close to the camera. Up to date after <see cref="ReadWaves"/>.</summary>
    internal float NearCell => nearCell;

    /// <summary>The shader of the view below the surface.</summary>
    internal Shader UnderwaterShader => underwater;

    private MeshRenderer View => view != null ? view : view = GetComponent<MeshRenderer>();

    /// <summary>Wave size of this water, 0-1 of what the material says: a pond of 10 m has a quarter, a lake of 40 m all of it.</summary>
    public float WaveSize => Shape == null ? 0f : Mathf.Clamp(Mathf.Sqrt(Shape.Area) / 35f, 0.25f, 1f) * waves;

    // ------------------------------------------------------------------------------------------------ filling

    /// <summary>
    /// Fills the hole again at the height the object has now: after moving it or changing the ground. False when nothing here
    /// is lower than the water.
    /// </summary>
    public bool Refill()
    {
        Straighten();
        filledAt = transform.position;
        WaterShape filled = HoleFill.Fill(new WaterGround(ground).HeightAt, filledAt.x, filledAt.z, filledAt.y, detail, out overflows);
        shape = filled?.Encode() ?? new byte[0];
        grid = filled;
        gridRead = true;
        FitBox();
        Build();
        return filled != null;
    }

    // The surface is level and measured in metres, whatever the object or its parents are turned or scaled by.
    private bool Straight => transform.rotation == Quaternion.identity && (transform.lossyScale - Vector3.one).sqrMagnitude < 1e-8f;

    private void Straighten()
    {
        if (Straight)
            return;
        transform.rotation = Quaternion.identity;
        Vector3 local = transform.localScale, world = transform.lossyScale;
        for (int i = 0; i < 3; i++)
            local[i] = Mathf.Abs(world[i]) > 1e-6f ? local[i] / world[i] : 1f;
        transform.localScale = local;
    }

    // The box only tells SwimmableWater that someone is near: where the water is exactly, TryGetWater says.
    private void FitBox()
    {
        if (!TryGetComponent(out BoxCollider box))
            return;
        box.isTrigger = true;
        WaterShape s = Shape;
        if (s == null)
        {
            box.center = Vector3.zero;
            box.size = Vector3.one * 0.01f;
            return;
        }
        float width = (s.Width - 1) * s.Cell, length = (s.Length - 1) * s.Cell, height = s.MaxDepth + 1f;
        box.center = new Vector3(s.OriginX + width * 0.5f, -height * 0.5f, s.OriginZ + length * 0.5f);
        box.size = new Vector3(width, height, length);
    }

    // ------------------------------------------------------------------------------------------------ asking

    /// <summary>The still water at a position (a character's feet): its surface and the ground under it.</summary>
    public bool TryGetWater(Vector3 position, out float surface, out float bottom)
    {
        surface = bottom = float.NaN;
        WaterShape s = Shape;
        if (s == null || this == null || !isActiveAndEnabled)
            return false;
        Vector3 origin = transform.position;
        if (position.y > origin.y + 2.5f || position.y < origin.y - s.MaxDepth - 2f)
            return false;
        float depth = s.DepthAt(position.x - origin.x, position.z - origin.z);
        if (depth <= 0f || position.y < origin.y - depth - 2f) // dry, or in a cave under the ground
            return false;
        surface = origin.y;
        bottom = origin.y - depth;
        return true;
    }

    /// <summary>Depth of the still water at a position (metres); 0 where there is none.</summary>
    public float DepthAt(Vector3 position)
    {
        WaterShape s = Shape;
        Vector3 origin = transform.position;
        return s == null ? 0f : s.DepthAt(position.x - origin.x, position.z - origin.z);
    }

    /// <summary>Height of the moving surface at a position, waves included: for something that floats on it.</summary>
    public float SurfaceAt(Vector3 position)
    {
        if (!ReadWaves(out WaterWaves.Settings s))
            return Level;
        return Level + WaterWaves.HeightAt(s, WaveSize, DepthAt(position), nearCell, position.x, position.z, Time.time);
    }

    /// <summary>
    /// The waves of this water as they are drawn now: those of its material, or its own ones (<see cref="WaterWaveVariations"/>),
    /// less what the player's graphics settings leave out. False when it has none (another shader).
    /// </summary>
    internal bool ReadWaves(out WaterWaves.Settings settings)
    {
        settings = waveSettings;
        if (Application.isPlaying && wavesReadAt == Time.frameCount) // many things may float on it
            return true;
        settings = default;
        Material m = Material;
        if (Shape == null || m == null || !m.HasProperty(Ids.WaveSharpness))
            return false;
        settings.Height = m.GetFloat(Ids.WaveHeight);
        settings.Length = WaterWaves.LengthIn(m.GetFloat(Ids.WaveLength), WaveSize);
        settings.Speed = m.GetFloat(Ids.WaveSpeed);
        settings.Sharpness = m.GetFloat(Ids.WaveSharpness);
        settings.Direction = m.GetFloat(Ids.WaveDirection);
        settings.CalmDepth = m.GetFloat(Ids.WaveFade);
        settings.Swell = m.GetFloat(Ids.Swell);
        settings.Less = Application.isPlaying ? GameSettings.WaterWavesLess : 0;
        settings.Variations = variations ?? (variations = new WaveVariation[WaveVariation.Count]);
        if (TryGetComponent(out WaterWaveVariations own) && own.isActiveAndEnabled)
            own.ReadShown(variations, out settings.Chaos);
        else if (WaveVariation.Has(m))
        {
            settings.Chaos = m.GetFloat(Ids.WaveChaos);
            for (int i = 0; i < variations.Length; i++)
                variations[i] = WaveVariation.Read(m, (WaveKind)i);
        }
        else
            return false;
        nearCell = Shape.Cell;
        if (m.shader != seen)
        {
            seen = m.shader;
            tessellated = seen.name == TessellatedShader;
        }
        if (tessellated && Shader.GetGlobalVector(Ids.Less).x < 0.5f) // the same as in AnimeWaterTessellation.hlsl
            nearCell = Mathf.Clamp(m.GetFloat(Ids.TessSpacing), nearCell / 48f, nearCell);
        waveSettings = settings;
        wavesReadAt = Time.frameCount;
        return true;
    }

    private static class Ids
    {
        public static readonly int WaveHeight = Shader.PropertyToID("_WaveHeight"), WaveLength = Shader.PropertyToID("_WaveLength"),
            WaveSpeed = Shader.PropertyToID("_WaveSpeed"), WaveSharpness = Shader.PropertyToID("_WaveSharpness"),
            WaveDirection = Shader.PropertyToID("_WaveDirection"), WaveFade = Shader.PropertyToID("_WaveFade"),
            WaveChaos = Shader.PropertyToID("_WaveChaos"), Swell = Shader.PropertyToID("_Swell"),
            TessSpacing = Shader.PropertyToID("_TessSpacing"), Less = Shader.PropertyToID("_SMWaterLess");
    }

    // ------------------------------------------------------------------------------------------------ drawing

    private void OnEnable()
    {
        all.Add(this);
        slot = WaterWaveTable.Take(this);
        UnderwaterView.Listen(true);
        if (TryGetComponent(out SwimmableWater water))
            water.Follow(this);
        Build();
    }

    // Called by the Editor when the component is added.
    private void Reset() => Prepare();

    /// <summary>Sets up what a new basin needs on its object. Only in the Editor.</summary>
    internal void Prepare()
    {
        underwater = Shader.Find("Hidden/SimpleMovements/Underwater");
        gameObject.layer = 2; // Ignore Raycast: aiming and picking things up must not stop at the water's box
        View.shadowCastingMode = ShadowCastingMode.Off;
        if (!TryGetComponent(out NavMeshModifier walking))
            walking = gameObject.AddComponent<NavMeshModifier>();
        walking.ignoreFromBuild = true; // mobs find their way over the ground, not over the water
    }

    private void OnDisable()
    {
        all.Remove(this);
        WaterWaveTable.Leave(this);
        slot = 0;
        if (all.Count == 0)
            UnderwaterView.Listen(false);
        Clear();
    }

    /// <summary>Makes the surface again from the stored shape: after changing the wave size or the current.</summary>
    internal void Build()
    {
        Clear();
        wavesReadAt = -1;
        if (!isActiveAndEnabled || Shape == null || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) // a server draws nothing
            return;
        WaterShape.Surface s = Shape.BuildSurface();
        int n = s.X.Count;
        var points = new Vector3[n];
        var up = new Vector3[n];
        var uv = new Vector2[n];
        var basin = new Vector4[n];
        var colors = new Color[n];
        float size = Mathf.Max(0.001f, WaveSize);
        for (int i = 0; i < n; i++)
        {
            points[i] = new Vector3(s.X[i], 0f, s.Z[i]);
            up[i] = Vector3.up;
            uv[i] = new Vector2(s.X[i], s.Z[i]) * 0.05f;
            basin[i] = new Vector4(s.Depth[i], s.Shore[i], size, Shape.Cell + 64f * slot); // the shader takes the two apart again
            colors[i] = new Color(Mathf.Clamp01(s.Depth[i] * 0.1f), 0.5f, 0f, 1f); // what the generated terrain's lakes have: fits its simpler shader too
        }
        mesh = new Mesh { name = "Water (made by WaterBasin)", hideFlags = HideFlags.DontSave };
        if (n > 65535)
            mesh.indexFormat = IndexFormat.UInt32;
        mesh.vertices = points;
        mesh.normals = up;
        mesh.uv = uv;
        mesh.SetUVs(2, basin);
        if (current > 0f)
        {
            float[] f = Flow();
            var runs = new Vector2[n];
            for (int i = 0; i < n; i++)
                runs[i] = new Vector2(f[s.Point[i] * 2], f[s.Point[i] * 2 + 1]) * current;
            mesh.SetUVs(1, runs);
        }
        mesh.colors = colors;
        mesh.SetTriangles(s.Triangles, 0, false);
        mesh.RecalculateBounds();
        Bounds bounds = mesh.bounds;
        bounds.Expand(new Vector3(6f, 8f, 6f)); // room for the waves
        mesh.bounds = bounds;
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }

    private void Clear()
    {
        if (mesh == null)
            return;
        if (TryGetComponent(out MeshFilter filter) && filter.sharedMesh == mesh)
            filter.sharedMesh = null;
        if (Application.isPlaying)
            Destroy(mesh);
        else
            DestroyImmediate(mesh);
        mesh = null;
    }
}
