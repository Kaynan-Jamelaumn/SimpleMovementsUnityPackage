using System;
using UnityEngine;

/// <summary>
/// One kind of grass: the shape of its tuft at every level of detail, its material, how far it is drawn and how it is
/// painted. The Grass Painter window (Tools ▸ SimpleMovements ▸ Scene) makes one from a tuft's prefab.
/// <para>The levels are kept as plain numbers and turned into meshes when they are first drawn: what the build and import
/// settings do to mesh assets (vertex compression, Optimize Mesh Data) would throw away what the grass shader reads.</para>
/// </summary>
public sealed class GrassType : ScriptableObject
{
    /// <summary>One level of detail (see <see cref="GrassBlades"/>).</summary>
    [Serializable]
    public sealed class Level
    {
        public Vector3[] positions;
        /// <summary>From the middle of the blade to the vertex.</summary>
        public Vector3[] sides;
        /// <summary>The same two in the next level's shape.</summary>
        public Vector3[] nextPositions, nextSides;
        /// <summary>u, v, height 0..1 as the colours and the wind use it, a number 0..1 for the blade.</summary>
        public Vector4[] coords;
        public int[] triangles;
        /// <summary>Effective distance (see <see cref="GrassMath"/>) at which the next level takes over with Detail 1.</summary>
        public float handOver;
        /// <summary>Average width of a blade, metres.</summary>
        public float bladeWidth;

        public int TriangleCount => triangles != null ? triangles.Length / 3 : 0;
    }

    [Header("Look")]
    [Tooltip("A material with the SimpleMovements/Grass shader: colours and wind.")]
    public Material material;
    [Tooltip("Width of the blades: 1 = as modelled. Wider blades cover the ground with fewer tufts.")]
    [Range(0.5f, 3f)] public float bladeWidth = 1f;

    [Header("Distance")]
    [Tooltip("Where the grass ends, metres. The last quarter of the way it thins out to nothing.")]
    [Range(10f, 500f)] public float maxDistance = 110f;
    [Tooltip("Tufts cast shadows up to this distance (metres). 0 = none. Every tuft that casts one is drawn again for each shadow cascade it is in, and farther away the shadows of blades are too thin to see.")]
    [Range(0f, 100f)] public float shadowDistance = 15f;

    [Header("Detail")]
    [Tooltip("How long tufts keep their full shape. 1 = simpler shapes take over where nobody can tell them apart (less than a pixel); 2 = twice as far away.")]
    [Range(0.25f, 4f)] public float detail = 1f;
    [Tooltip("Where blades get thinner than this many pixels, fewer and wider tufts are drawn instead. Thinner blades only flicker. Larger = fewer tufts far away.")]
    [Range(0.5f, 4f)] public float thinnestBlade = 1f;
    [Tooltip("Smallest share of the tufts that is kept far away.")]
    [Range(0.02f, 1f)] public float minDensity = 0.1f;

    [Header("Painting")]
    [Tooltip("Height of new tufts: a random factor between these two (1 = as modelled).")]
    public Vector2 heightRange = new Vector2(0.85f, 1.2f);
    [Tooltip("Width of new tufts: a random factor between these two (1 = as modelled).")]
    public Vector2 widthRange = new Vector2(0.9f, 1.15f);

    [SerializeField, HideInInspector] private Level[] levels = Array.Empty<Level>();
    [SerializeField, HideInInspector] private bool solid;
    [SerializeField, HideInInspector] private float height, radius;
    [SerializeField, HideInInspector] private int sourceTriangles;
    [SerializeField, HideInInspector] private string sourceGuid;
    [SerializeField, HideInInspector] private float sourceScale = 1f;
    [SerializeField, HideInInspector] private int shape; // stands for the levels: the old number again after an undo

    /// <summary>Levels of detail (0: not built yet).</summary>
    public int LevelCount => levels != null ? Mathf.Min(levels.Length, GrassMath.MaxLods) : 0;
    /// <summary>Not a tuft of blades: drawn as modelled, and shrinks away in the distance instead of thinning out.</summary>
    public bool Solid => solid;
    /// <summary>Size as modelled, metres: the top of the tuft, and its farthest point from its middle.</summary>
    public float Height => height;
    public float Radius => radius;
    /// <summary>Triangles of the mesh it was made from.</summary>
    public int SourceTriangles => sourceTriangles;
    /// <summary>The asset it was made from (its GUID; empty: none), and the factor on its size.</summary>
    public string SourceGuid => sourceGuid;
    public float SourceScale => sourceScale > 0f ? sourceScale : 1f;
    /// <summary>Can it be drawn?</summary>
    public bool Ready => LevelCount > 0 && material != null;

    /// <summary>Another number after every change of its shape, size or wind (never negative).</summary>
    public int Version => unchecked(shape + winds * 7919) & int.MaxValue;

    public Level GetLevel(int level) => levels[level];

    /// <summary>
    /// Takes in a tuft of blades. <paramref name="guid"/>: the asset it came from, <paramref name="scale"/>: how much larger
    /// it was made.
    /// </summary>
    public void SetShape(GrassBlades.Result blades, int trianglesBefore, string guid, float scale)
    {
        var made = new Level[blades.Levels.Length];
        for (int l = 0; l < made.Length; l++)
        {
            GrassBlades.Level from = blades.Levels[l];
            var coords = new Vector4[from.VertexCount];
            for (int i = 0; i < coords.Length; i++)
                coords[i] = new Vector4(from.Coords[i * 4], from.Coords[i * 4 + 1], from.Coords[i * 4 + 1], from.Coords[i * 4 + 3]);
            made[l] = new Level
            {
                positions = Vectors(from.Positions), sides = Vectors(from.Sides), nextPositions = Vectors(from.NextPositions),
                nextSides = Vectors(from.NextSides), coords = coords, triangles = from.Triangles, handOver = from.HandOver, bladeWidth = from.BladeWidth
            };
        }
        Take(made, false, blades.Height, blades.Radius, trianglesBefore, guid, scale);
    }

    /// <summary>Takes in a mesh that is no tuft of blades (flowers, plants on cards): drawn as it is. <paramref name="uvs"/> may be null.</summary>
    public void SetShape(Vector3[] positions, Vector2[] uvs, int[] triangles, string guid, float scale)
    {
        float top = 0.001f, reach = 0.001f;
        foreach (Vector3 p in positions)
        {
            top = Mathf.Max(top, p.y);
            reach = Mathf.Max(reach, Mathf.Sqrt(p.x * p.x + p.z * p.z));
        }
        var coords = new Vector4[positions.Length];
        for (int i = 0; i < coords.Length; i++)
        {
            Vector2 uv = uvs != null && i < uvs.Length ? uvs[i] : Vector2.zero;
            coords[i] = new Vector4(uv.x, uv.y, Mathf.Clamp01(positions[i].y / top), 0.5f);
        }
        var none = new Vector3[positions.Length];
        var level = new Level { positions = positions, sides = none, nextPositions = positions, nextSides = none, coords = coords, triangles = triangles };
        Take(new[] { level }, true, top, reach, triangles.Length / 3, guid, scale);
    }

    private static Vector3[] Vectors(float[] from)
    {
        var to = new Vector3[from.Length / 3];
        for (int i = 0; i < to.Length; i++) to[i] = new Vector3(from[i * 3], from[i * 3 + 1], from[i * 3 + 2]);
        return to;
    }

    private void Take(Level[] newLevels, bool isSolid, float top, float reach, int trianglesBefore, string guid, float scale)
    {
        levels = newLevels;
        solid = isSolid;
        height = Mathf.Max(0.001f, top);
        radius = Mathf.Max(0.001f, reach);
        sourceTriangles = trianglesBefore;
        sourceGuid = guid;
        sourceScale = scale;
        shape = trianglesBefore;
        unchecked
        {
            foreach (Level l in newLevels)
            {
                foreach (Vector3 p in l.positions) shape = shape * 31 + p.GetHashCode();
                foreach (Vector3 s in l.sides) shape = shape * 31 + s.GetHashCode();
                foreach (int t in l.triangles) shape = shape * 31 + t;
            }
        }
        Forget();
    }

    // ================================================================== drawing

    private static readonly int WindLean = Shader.PropertyToID("_WindLean"), WindStrength = Shader.PropertyToID("_WindStrength"),
        WindCalm = Shader.PropertyToID("_WindCalm"), WindGradient = Shader.PropertyToID("_WindGradient"),
        WindStretch = Shader.PropertyToID("_WindStretch"), WindUneven = Shader.PropertyToID("_WindUneven"),
        WindFlutter = Shader.PropertyToID("_WindFlutter"), WindDirection = Shader.PropertyToID("_WindDirection"),
        WindSpeed = Shader.PropertyToID("_WindSpeed"), WindScale = Shader.PropertyToID("_WindScale");
    private static readonly int BendingId = Shader.PropertyToID("_Bending");
    private const string IndirectKeyword = "_GRASS_INDIRECT";

    [NonSerialized] private Mesh[] meshes;
    [NonSerialized] private int meshesOf, winds;
    [NonSerialized] private Material drawn;
    [NonSerialized] private bool drawnIndirect;
    [NonSerialized] private int drawnCrc;

    /// <summary>The wind of the material, as of the last <see cref="Follow"/>.</summary>
    internal GrassWind Wind;
    /// <summary>How much it bends when somebody walks on it, 0..1.</summary>
    internal float Bending { get; private set; }
    /// <summary>Metres per second the gusts travel (x, z), and the size of one repeat of their noise in metres.</summary>
    internal Vector2 WindVelocity { get; private set; }
    internal float WindRepeat { get; private set; } = 1f;

    /// <summary>
    /// The mesh of a level, made on first use. Its normals are the way from the middle of the blade to the vertex; its other
    /// texture coordinates the vertex's place in the next level (see SimpleMovementsGrass.hlsl).
    /// </summary>
    internal Mesh GetMesh(int level)
    {
        if (meshes == null || meshes.Length != LevelCount || meshesOf != shape)
        {
            ForgetMeshes(); // of the shape before an undo
            meshes = new Mesh[LevelCount];
            meshesOf = shape;
        }
        if (meshes[level] != null) return meshes[level];
        Level l = levels[level];
        var mesh = new Mesh { name = name + " " + level, hideFlags = HideFlags.HideAndDontSave };
        mesh.SetVertices(l.positions);
        mesh.SetNormals(l.sides);
        mesh.SetUVs(0, l.coords);
        mesh.SetUVs(1, l.nextPositions);
        mesh.SetUVs(2, l.nextSides);
        mesh.SetTriangles(l.triangles, 0, false);
        mesh.bounds = new Bounds(new Vector3(0f, height * 0.5f, 0f), new Vector3(radius * 2f, height, radius * 2f));
        mesh.UploadMeshData(true);
        return meshes[level] = mesh;
    }

    /// <summary>The material it is drawn with: a copy of the original (see <see cref="Follow"/>).</summary>
    internal Material Drawn => drawn;

    /// <summary>
    /// Makes the drawn material follow the original, whoever changes that, whenever: called for every picture. The copy
    /// reads the culling's lists (<paramref name="indirect"/>) or instances.
    /// </summary>
    internal void Follow(bool indirect)
    {
        if (material == null) return;
        int crc = material.ComputeCRC();
        if (drawn != null && drawnIndirect == indirect && drawnCrc == crc && drawn.shader == material.shader) return;

        if (drawn == null) drawn = new Material(material) { name = material.name + " (Grass)", hideFlags = HideFlags.HideAndDontSave };
        else
        {
            drawn.shader = material.shader;
            drawn.CopyPropertiesFromMaterial(material);
        }
        if (indirect) drawn.EnableKeyword(IndirectKeyword);
        else drawn.DisableKeyword(IndirectKeyword);
        drawn.enableInstancing = !indirect;
        drawnIndirect = indirect;
        drawnCrc = crc;
        // Colours change nothing about where grass is; the wind and the feet on it do.
        GrassWind before = Wind;
        float bent = Bending;
        ReadWind();
        Bending = Mathf.Clamp01(Read(BendingId, 0f));
        if (!Wind.Equals(before) || bent != Bending) winds++;
    }

    private void ReadWind()
    {
        Vector4 lean = Read(WindLean, Vector4.zero), direction = Read(WindDirection, Vector4.zero);
        Wind = new GrassWind
        {
            LeanX = lean.x, LeanZ = lean.y, Strength = Read(WindStrength, 0f), Calm = Read(WindCalm, 0f), Gradient = Read(WindGradient, 0f),
            Stretch = Read(WindStretch, 0f), Uneven = Read(WindUneven, 0f), Flutter = Read(WindFlutter, 0f)
        };
        WindVelocity = new Vector2(direction.x, direction.y).normalized * GrassMath.Clamp(Read(WindSpeed, 0f), -1000f, 1000f, 0f);
        WindRepeat = 1f / Mathf.Clamp(Mathf.Abs(Read(WindScale, 1f)), 1e-4f, 1e4f);
    }

    private float Read(int id, float otherwise) => material.HasProperty(id) ? material.GetFloat(id) : otherwise;
    private Vector4 Read(int id, Vector4 otherwise) => material.HasProperty(id) ? material.GetVector(id) : otherwise;

    /// <summary>
    /// Sets up the levels of detail for one view: its <paramref name="lens"/>, and factors on the distances of the type.
    /// Distances to the end of the grass are real metres; what decides about detail is the size on the screen.
    /// </summary>
    internal void SetLods(GrassLodProfile to, GrassLens lens, float detailFactor, float distance, float shadows)
    {
        int count = Mathf.Max(1, LevelCount);
        for (int i = 0; i < Switches.Length; i++)
            Switches[i] = i < count - 1 ? levels[i].handOver * detail * detailFactor : float.NaN;
        float last = LevelCount > 0 && !solid ? levels[count - 1].bladeWidth * bladeWidth : 0f;
        // A solid mesh has no blades to make wider: all of it stays until the end.
        float thin = last > 0f ? last * GrassMath.ReferenceFocal * detailFactor / Mathf.Max(0.05f, thinnestBlade) : GrassMath.Never;
        bool flat = !(lens.Scale > 0f); // an orthographic view has no far away
        to.Set(count, Switches, 0.3f, thin, minDensity, flat ? 1e5f : Mathf.Max(1f, lens.Effective(distance)), 0.25f,
            shadows <= 0f ? 0f : flat ? 1e5f : lens.Effective(shadows));
    }

    private static readonly float[] Switches = new float[GrassMath.MaxLods - 1];

    // ================================================================== life

    private void ForgetMeshes()
    {
        if (meshes != null)
            foreach (Mesh m in meshes) Discard(m);
        meshes = null;
    }

    private void Forget()
    {
        ForgetMeshes();
        Discard(drawn);
        drawn = null;
    }

    internal static void Discard(UnityEngine.Object o)
    {
        if (o == null) return;
        if (Application.isPlaying) Destroy(o);
        else DestroyImmediate(o);
    }

    private void OnDisable() => Forget();

#if UNITY_EDITOR
    private void OnValidate()
    {
        heightRange = Ordered(heightRange);
        widthRange = Ordered(widthRange);
    }

    private static Vector2 Ordered(Vector2 range)
    {
        float low = Mathf.Clamp(Mathf.Min(range.x, range.y), 0.05f, GrassPacking.MaxScale);
        return new Vector2(low, Mathf.Clamp(Mathf.Max(range.x, range.y), low, GrassPacking.MaxScale));
    }
#endif
}
