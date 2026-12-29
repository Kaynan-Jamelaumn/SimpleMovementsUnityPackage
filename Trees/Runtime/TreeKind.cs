using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>What stops the player at a painted tree.</summary>
public enum TreeColliderKind
{
    [InspectorName("As In The Prefab")] FromPrefab,
    [InspectorName("Trunk (a capsule)")] Trunk,
    [InspectorName("Wood (follows trunk and branches)")] Wood,
    None
}

/// <summary>A collider of a tree, as its prefab (or the placed tree it was made from) had it.</summary>
[Serializable]
public sealed class TreeShape
{
    public enum Form { Box, Sphere, Capsule, Mesh }

    public Form form;
    /// <summary>The object the collider was on, in the space of the tree's foot.</summary>
    public Vector3 position;
    public Quaternion rotation = Quaternion.identity;
    public Vector3 scale = Vector3.one;
    public Vector3 centre, size = Vector3.one;
    public float radius = 0.5f, height = 2f;
    public int direction = 1;
    /// <summary>A mesh asset, or when none can be used in a build, its points and triangles.</summary>
    public Mesh mesh;
    public Vector3[] points;
    public int[] triangles;
    public bool convex, trigger;
    public PhysicsMaterial material;
    public int layer;
}

/// <summary>
/// One kind of tree: its shape at every level of detail, its materials, how it moves in the wind, what its colliders are,
/// how many leaves it loses and how it is painted. The Tree Painter window (Tools ▸ SimpleMovements ▸ Scene) makes one from
/// a tree's prefab (see <see cref="TreeModel"/>); the prefab stays as it is.
/// <para>The levels are kept as plain numbers and turned into meshes when they are first drawn: what the build and import
/// settings do to mesh assets (vertex compression, Optimize Mesh Data) would throw away what the tree shader reads.</para>
/// </summary>
[PreferBinarySerialization]
public sealed class TreeKind : ScriptableObject
{
    /// <summary>One level of detail: the vertices as the graphics card gets them (see <see cref="Layout"/>).</summary>
    [Serializable]
    public sealed class Level
    {
        public byte[] vertices;
        /// <summary>Four bytes per vertex: its colour on top of the material's (<see cref="TreeTint"/>). Empty: none has any.</summary>
        public byte[] colours;
        public int vertexCount;
        /// <summary>The triangles of all materials, one after the other.</summary>
        public int[] indices;
        /// <summary>Per material: how many of the indices.</summary>
        public int[] counts;
        /// <summary>Effective distance (see <see cref="GrassMath"/>) at which the next level takes over, for a tree of size 1 with Detail 1.</summary>
        public float handOver;

        public int TriangleCount => indices != null ? indices.Length / 3 : 0;
    }

    /// <summary>A place in the crown a leaf falls from, and the leaf's colour there (sRGB, without the material's own colour).</summary>
    [Serializable]
    public struct LeafPoint
    {
        public Vector3 position;
        public Color32 colour;
        public int material;
    }

    [Header("Look")]
    [Tooltip("Materials with the SimpleMovements/Tree shader, in the order of the prefab's.")]
    public Material[] materials = Array.Empty<Material>();

    [Header("Distance")]
    [Tooltip("Where trees of this kind end, metres. The last bit of the way they fade out.")]
    [Range(20f, 5000f)] public float maxDistance = 600f;
    [Tooltip("They cast shadows up to this distance (metres), if the render pipeline shows shadows that far. 0 = none.")]
    [Range(0f, 1000f)] public float shadowDistance = 200f;
    [Tooltip("How long they keep their full shape. 1 = simpler shapes take over where nobody can tell them apart; 2 = twice as far away.")]
    [Range(0.25f, 4f)] public float detail = 1f;

    [Header("Wind")]
    [Tooltip("How it moves in the wind. None: it stands still, whatever blows.")]
    public TreeMovement movement = TreeMovement.Flutter;
    [Tooltip("Factor on all of the movement: 0 = none, 1 = as set below, 3 = three times as far.")]
    [Range(0f, 3f)] public float windFactor = 1f;
    [Tooltip("How far the top leans over in a breeze, as a share of the tree's height.")]
    [Range(0f, 0.1f)] public float bend = 0.015f;
    [Tooltip("How far the ends of the branches move up and down, metres.")]
    [Range(0f, 1f)] public float sway = 0.1f;
    [Tooltip("How far leaves (or the clumps of a low poly crown) shake, metres.")]
    [Range(0f, 0.3f)] public float flutter = 0.035f;
    [Range(0f, 15f)] public float flutterSpeed = 5f;

    [Header("Falling Leaves")]
    [Tooltip("Leaves a tree loses in a minute in a breeze, more in a gust. 0 = none. Only trees near the camera lose any, the nearest ones the most.")]
    [Range(0f, 300f)] public float leavesPerMinute = 30f;
    [Tooltip("Width of a falling leaf, metres.")]
    [Range(0.01f, 0.5f)] public float leafSize = 0.1f;
    [Tooltip("How long a leaf is for its width: 1.5 = a beech, 12 = a needle.")]
    [Range(0.5f, 20f)] public float leafLong = 1.5f;

    [Header("Colliders")]
    [Tooltip("As In The Prefab: exactly the colliders the tree had. Trunk: a capsule around the trunk, the cheapest. Wood: a mesh that follows the trunk and every branch.")]
    public TreeColliderKind colliders = TreeColliderKind.FromPrefab;
    [Tooltip("A body that runs or drives into the tree makes it shake and lose leaves.")]
    public bool shakes = true;

    [Header("Painting")]
    [Tooltip("Size of new trees: a random factor between these two (1 = as modelled). Random Height and Width in the Tree Painter goes before it.")]
    public Vector2 sizeRange = new Vector2(0.85f, 1.2f);

    /// <summary>What each material is, where <see cref="TreeRole.Auto"/> guesses wrong. Shorter than the list of materials: the rest is Auto.</summary>
    [HideInInspector] public TreeRole[] roles = Array.Empty<TreeRole>();

    [SerializeField, HideInInspector] private Level[] levels = Array.Empty<Level>();
    [SerializeField, HideInInspector] private bool tangents;
    [SerializeField, HideInInspector] private Bounds bounds;
    [SerializeField, HideInInspector] private float height, crownRadius;
    [SerializeField, HideInInspector] private TreeShape[] shapes = Array.Empty<TreeShape>();
    [SerializeField, HideInInspector] private TreeShape trunk, wood;
    [SerializeField, HideInInspector] private LeafPoint[] leafPoints = Array.Empty<LeafPoint>();
    [SerializeField, HideInInspector] private int layer;
    [SerializeField, HideInInspector] private int sourceTriangles, hiddenTriangles;
    [SerializeField, HideInInspector] private string source;
    [SerializeField, HideInInspector] private Quaternion sourceTurn = Quaternion.identity;
    [SerializeField, HideInInspector] private Vector3 sourceScale = Vector3.one;
    [SerializeField, HideInInspector] private int rules;
    [SerializeField, HideInInspector] private int shape; // stands for the levels: the old number again after an undo

    /// <summary>Levels of detail (0: not built yet).</summary>
    public int LevelCount => levels != null ? Mathf.Min(levels.Length, TreeLods.Most) : 0;
    /// <summary>The box around it as modelled, in the space of its foot.</summary>
    public Bounds Bounds => bounds;
    public float Height => height;
    /// <summary>How far its crown reaches from its middle, metres. 0: it has no leaves.</summary>
    public float CrownRadius => crownRadius;
    /// <summary>The colliders its prefab had.</summary>
    public IReadOnlyList<TreeShape> Shapes => shapes;
    /// <summary>A capsule around the trunk, and a mesh around all wood. Null: it has none.</summary>
    public TreeShape Trunk => trunk != null && trunk.radius > 0f ? trunk : null;
    public TreeShape Wood => wood != null && wood.triangles != null && wood.triangles.Length > 0 ? wood : null;
    public IReadOnlyList<LeafPoint> LeafPoints => leafPoints;
    /// <summary>The layer the prefab was on.</summary>
    public int Layer => layer;
    /// <summary>Triangles of the model it was made from, and how many of them nobody could see.</summary>
    public int SourceTriangles => sourceTriangles;
    public int HiddenTriangles => hiddenTriangles;
    /// <summary>What it was made from, as the Tree Painter writes it down: the asset's GUID, and what was different about the placed trees.</summary>
    public string Source => source;
    /// <summary>Which version of the Tree Painter's rules built it. 0: one before they were counted.</summary>
    public int Rules => rules;
    /// <summary>From the space of the model it was made from to the space of the tree: upright, its foot at the origin.</summary>
    public Matrix4x4 FromSource => Matrix4x4.TRS(Vector3.zero, sourceTurn, sourceScale);
    /// <summary>Can it be drawn?</summary>
    public bool Ready => LevelCount > 0 && materials != null && materials.Length > 0;
    /// <summary>Another number after every change of its shape (never negative).</summary>
    public int Version => shape & int.MaxValue;

    public Level GetLevel(int level) => levels[level];

    internal TreeBreeze.Give Give => new TreeBreeze.Give { Bend = bend, Sway = sway, Flutter = flutter, FlutterSpeed = flutterSpeed }.As(movement, windFactor);

    /// <summary>The colliders its trees get.</summary>
    public IEnumerable<TreeShape> UsedShapes()
    {
        switch (colliders)
        {
            case TreeColliderKind.FromPrefab:
                foreach (TreeShape s in shapes) yield return s;
                break;
            case TreeColliderKind.Trunk when Trunk != null:
                yield return trunk;
                break;
            case TreeColliderKind.Wood when Wood != null:
                yield return wood;
                break;
        }
    }

    /// <summary>Reads the points and triangles of its most detailed level, in the space of its foot.</summary>
    internal void ReadShape(List<Vector3> points, List<int> triangles)
    {
        points.Clear();
        triangles.Clear();
        if (LevelCount == 0) return;
        Level l = levels[0];
        int stride = Stride(tangents);
        for (int i = 0; i < l.vertexCount; i++)
            points.Add(new Vector3(BitConverter.ToSingle(l.vertices, i * stride), BitConverter.ToSingle(l.vertices, i * stride + 4), BitConverter.ToSingle(l.vertices, i * stride + 8)));
        triangles.AddRange(l.indices);
    }

    // ================================================================== made from a model

    /// <summary>What the Tree Painter found out about a tree besides its shape.</summary>
    public struct Extras
    {
        public TreeShape[] Shapes;
        public LeafPoint[] Leaves;
        public int Layer;
        public string Source;
        public int Rules;
        public Quaternion Turn;
        public Vector3 Scale;
        /// <summary>Most triangles of the collider that follows the wood.</summary>
        public int WoodTriangles;
    }

    /// <summary>Takes in a tree. Its settings stay as they are.</summary>
    public void SetShape(TreeModel model, Extras extras)
    {
        levels = new Level[model.Levels.Length];
        tangents = model.Levels[0].Tangents != null;
        shape = model.SourceTriangles;
        for (int l = 0; l < levels.Length; l++) levels[l] = Pack(model.Levels[l], ref shape);
        bounds = new Bounds();
        bounds.SetMinMax(new Vector3(model.MinX, model.MinY, model.MinZ), new Vector3(model.MaxX, model.MaxY, model.MaxZ));
        height = model.Height;
        crownRadius = model.CrownRadius;
        sourceTriangles = model.SourceTriangles;
        hiddenTriangles = model.HiddenTriangles;
        shapes = extras.Shapes ?? Array.Empty<TreeShape>();
        leafPoints = extras.Leaves ?? Array.Empty<LeafPoint>();
        layer = extras.Layer;
        source = extras.Source;
        rules = extras.Rules;
        sourceTurn = extras.Turn;
        sourceScale = extras.Scale;

        TreeTrunk t = model.Trunk;
        trunk = null;
        if (t.Found)
        {
            Vector3 low = new Vector3(t.BottomX, t.BottomY, t.BottomZ), high = new Vector3(t.TopX, t.TopY, t.TopZ), along = high - low;
            trunk = new TreeShape
            {
                form = TreeShape.Form.Capsule, position = (low + high) * 0.5f, rotation = Quaternion.FromToRotation(Vector3.up, along),
                radius = t.Radius, height = along.magnitude + t.Radius * 0.5f, direction = 1, layer = extras.Layer
            };
        }
        wood = null;
        model.WoodMesh(Mathf.Max(12, extras.WoodTriangles), out float[] points, out int[] triangles);
        if (triangles != null && triangles.Length > 0)
        {
            wood = new TreeShape { form = TreeShape.Form.Mesh, points = new Vector3[points.Length / 3], triangles = triangles, layer = extras.Layer };
            for (int i = 0; i < wood.points.Length; i++) wood.points[i] = new Vector3(points[i * 3], points[i * 3 + 1], points[i * 3 + 2]);
        }
        Forget();
    }

    // As stored: position 3 floats, normal 4 x 16 bits, tangent 4 x 16 bits (when there is one), uv 2 floats, wind 4 x 8 bits.
    // A mesh has the colour, 4 x 8 bits, before the uv (the order Unity wants).
    private static int Stride(bool withTangents) => withTangents ? 40 : 32;

    private static Level Pack(TreeLevel from, ref int hash)
    {
        bool withTangents = from.Tangents != null;
        int stride = Stride(withTangents), at = 0, total = 0;
        var level = new Level { vertexCount = from.VertexCount, vertices = new byte[from.VertexCount * stride], counts = new int[from.Triangles.Length], handOver = from.HandOver };
        byte[] to = level.vertices;
        void Float(float v)
        {
            BitConverter.TryWriteBytes(new Span<byte>(to, at, 4), v);
            at += 4;
        }
        void Signed(float v)
        {
            BitConverter.TryWriteBytes(new Span<byte>(to, at, 2), (short)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 32767f));
            at += 2;
        }
        for (int i = 0; i < from.VertexCount; i++)
        {
            for (int k = 0; k < 3; k++) Float(from.Positions[i * 3 + k]);
            for (int k = 0; k < 3; k++) Signed(from.Normals[i * 3 + k]);
            Signed(0f);
            if (withTangents)
                for (int k = 0; k < 4; k++) Signed(from.Tangents[i * 4 + k]);
            for (int k = 0; k < 2; k++) Float(from.Uvs[i * 2 + k]);
            for (int k = 0; k < 4; k++) to[at++] = from.Wind[i * 4 + k];
        }
        for (int p = 0; p < from.Triangles.Length; p++) total += level.counts[p] = from.Triangles[p].Length;
        level.colours = Array.Empty<byte>();
        if (from.Colours != null)
        {
            level.colours = new byte[from.VertexCount * 4];
            for (int i = 0; i < from.VertexCount; i++)
            {
                for (int k = 0; k < 3; k++) level.colours[i * 4 + k] = from.Colours[i * 3 + k];
                level.colours[i * 4 + 3] = 255;
            }
        }
        level.indices = new int[total];
        total = 0;
        foreach (int[] part in from.Triangles)
        {
            part.CopyTo(level.indices, total);
            total += part.Length;
        }
        unchecked
        {
            foreach (byte b in to) hash = hash * 31 + b;
            foreach (byte b in level.colours) hash = hash * 31 + b;
            foreach (int i in level.indices) hash = hash * 31 + i;
        }
        return level;
    }

    /// <summary>What a vertex is made of.</summary>
    private static VertexAttributeDescriptor[] Layout(bool withTangents)
    {
        var position = new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3);
        var normal = new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm16, 4);
        var tangent = new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.SNorm16, 4);
        var colour = new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4);
        var uv = new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2);
        var wind = new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.UNorm8, 4);
        return withTangents ? new[] { position, normal, tangent, colour, uv, wind } : new[] { position, normal, colour, uv, wind };
    }

    /// <summary>The vertices of a level with their colours between them.</summary>
    private static byte[] WithColours(Level l, bool withTangents)
    {
        int stride = Stride(withTangents), before = stride - 12;
        var to = new byte[l.vertexCount * (stride + 4)];
        bool own = l.colours != null && l.colours.Length == l.vertexCount * 4;
        for (int i = 0, at = 0; i < l.vertexCount; i++, at += stride + 4)
        {
            Buffer.BlockCopy(l.vertices, i * stride, to, at, before);
            for (int k = 0; k < 4; k++) to[at + before + k] = own ? l.colours[i * 4 + k] : TreeTint.None;
            Buffer.BlockCopy(l.vertices, i * stride + before, to, at + before + 4, 12);
        }
        return to;
    }

    /// <summary>A new mesh of a level: one submesh per material. The caller owns it.</summary>
    public Mesh MakeMesh(int level)
    {
        Level l = levels[level];
        var mesh = new Mesh { name = name + " " + level };
        const MeshUpdateFlags quick = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        mesh.SetVertexBufferParams(l.vertexCount, Layout(tangents));
        byte[] vertices = WithColours(l, tangents);
        mesh.SetVertexBufferData(vertices, 0, 0, vertices.Length, 0, quick);
        if (l.vertexCount <= 65535)
        {
            var small = new ushort[l.indices.Length];
            for (int i = 0; i < small.Length; i++) small[i] = (ushort)l.indices[i];
            mesh.SetIndexBufferParams(small.Length, IndexFormat.UInt16);
            mesh.SetIndexBufferData(small, 0, 0, small.Length, quick);
        }
        else
        {
            mesh.SetIndexBufferParams(l.indices.Length, IndexFormat.UInt32);
            mesh.SetIndexBufferData(l.indices, 0, 0, l.indices.Length, quick);
        }
        mesh.subMeshCount = l.counts.Length;
        for (int p = 0, first = 0; p < l.counts.Length; first += l.counts[p++])
            mesh.SetSubMesh(p, new SubMeshDescriptor(first, l.counts[p]) { bounds = bounds, vertexCount = l.vertexCount }, quick);
        mesh.bounds = bounds;
        return mesh;
    }

    // ================================================================== drawing

    private const string IndirectKeyword = "_TREE_INDIRECT", FadeKeyword = "_TREE_FADE";

    private sealed class Copy
    {
        public Material Solid, Fading;
        public int Crc;
        public bool Indirect;

        public void Discard()
        {
            GrassType.Discard(Solid);
            GrassType.Discard(Fading);
        }
    }

    // Kinds share their materials: one pair of copies per material is enough for all of them.
    private static readonly Dictionary<Material, Copy> copies = new Dictionary<Material, Copy>(ReferenceComparer<Material>.Instance);

    [NonSerialized] private Mesh[] meshes;
    [NonSerialized] private int meshesOf;
    [NonSerialized] private float tintScale;
    [NonSerialized] private int tintOf = -1;

    /// <summary>The mesh of a level, made on first use.</summary>
    internal Mesh GetMesh(int level)
    {
        if (meshes == null || meshes.Length != LevelCount || meshesOf != shape)
        {
            ForgetMeshes(); // of the shape before an undo
            meshes = new Mesh[LevelCount];
            meshesOf = shape;
        }
        if (meshes[level] != null) return meshes[level];
        Mesh mesh = MakeMesh(level);
        mesh.hideFlags = HideFlags.HideAndDontSave;
        mesh.UploadMeshData(true);
        return meshes[level] = mesh;
    }

    /// <summary>
    /// The copy of a material that trees are drawn with; <paramref name="fading"/>: where two levels share the pixels. The
    /// copies follow the original, whoever changes that, whenever (<see cref="Follow"/>, for every picture). Null: no
    /// material there.
    /// </summary>
    internal static Material Drawn(Material original, bool fading) =>
        original != null && copies.TryGetValue(original, out Copy copy) ? fading ? copy.Fading : copy.Solid : null;

    /// <summary>Makes the drawn materials follow the originals. The copies read lists (<paramref name="indirect"/>) or instances.</summary>
    internal void Follow(bool indirect)
    {
        foreach (Material original in materials)
        {
            if (original == null) continue;
            int crc = original.ComputeCRC();
            if (copies.TryGetValue(original, out Copy copy) && copy.Solid != null && copy.Fading != null)
            {
                if (copy.Crc == crc && copy.Indirect == indirect && copy.Solid.shader == original.shader) continue;
                copy.Discard();
            }
            copies[original] = new Copy { Solid = CopyOf(original, indirect, false), Fading = CopyOf(original, indirect, true), Crc = crc, Indirect = indirect };
        }
        if (tintOf != Version) FindTintScale();
    }

    private static Material CopyOf(Material original, bool indirect, bool fading)
    {
        var copy = new Material(original) { name = original.name + (fading ? " (Tree, fading)" : " (Tree)"), hideFlags = HideFlags.HideAndDontSave, enableInstancing = !indirect };
        if (indirect) copy.EnableKeyword(IndirectKeyword);
        if (fading) copy.EnableKeyword(FadeKeyword);
        return copy;
    }

    internal static void ForgetCopies()
    {
        foreach (Copy copy in copies.Values) copy.Discard();
        copies.Clear();
    }

    /// <summary>1 / how bright the leaves are: what makes painted ones as bright as the paint.</summary>
    internal float TintScale => tintScale;

    private void FindTintScale()
    {
        tintOf = Version;
        float sum = 0f;
        foreach (LeafPoint leaf in leafPoints)
        {
            Color c = LeafColour(leaf).linear;
            sum += c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f;
        }
        tintScale = leafPoints.Length > 0 ? 1f / Mathf.Clamp(sum / leafPoints.Length, 0.02f, 1f) : 1f;
    }

    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    /// <summary>The colour of a leaf there as it is drawn (sRGB).</summary>
    internal Color LeafColour(in LeafPoint leaf)
    {
        Color colour = leaf.colour;
        Material m = (uint)leaf.material < (uint)materials.Length ? materials[leaf.material] : null;
        if (m != null && m.HasProperty(BaseColor)) colour *= m.GetColor(BaseColor);
        colour.a = 1f;
        return colour;
    }

    private static readonly float[] handOvers = new float[TreeLods.Most];

    /// <summary>Sets up the levels of detail for one view. Factors: on how long detail is kept, on distances.</summary>
    internal void SetLods(TreeLods to, float detailFactor, float distance, float shadows)
    {
        for (int l = 0; l < LevelCount; l++) handOvers[l] = levels[l].handOver;
        to.Set(handOvers, LevelCount, detail * detailFactor, distance, shadows);
    }

    // ================================================================== life

    private void ForgetMeshes()
    {
        if (meshes != null)
            foreach (Mesh m in meshes) GrassType.Discard(m);
        meshes = null;
    }

    private void Forget()
    {
        ForgetMeshes();
        tintOf = -1;
    }

    private void OnDisable() => Forget();

#if UNITY_EDITOR
    private void OnValidate()
    {
        float low = Mathf.Clamp(Mathf.Min(sizeRange.x, sizeRange.y), 0.05f, 20f);
        sizeRange = new Vector2(low, Mathf.Clamp(Mathf.Max(sizeRange.x, sizeRange.y), low, 20f));
        tintOf = -1;
    }
#endif
}
