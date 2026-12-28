using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Lets the slabs and stones of the painted grounds stand out of a terrain as real, low 3D shapes. Put it on the terrain
/// (Tools ▸ Painted Terrain ▸ Make The Stones 3D). It looks at what is painted: paint more road and more slabs stand up, sculpt the
/// terrain and they follow.
/// <para>
/// Only the stones near the camera exist; farther away the picture alone looks the same. Nothing is stored in the scene. They are only
/// a picture: characters walk on the terrain, the same on every computer.
/// </para>
/// If a game paints or sculpts the terrain while it runs, they follow by themselves; after a change of the terrain's layers or
/// material call <see cref="Refresh"/>.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(Terrain))]
[AddComponentMenu("SimpleMovements/Painted Stones")]
public sealed class PaintedStones : MonoBehaviour
{
    [Tooltip("How high the stones stand out: 1 = as made (slabs 3 to 4 cm), 0 = none.")]
    [SerializeField, Range(0f, 3f)] private float height = 1f;
    [Tooltip("Up to how far from the camera there are 3D stones (metres). The player's Level of Detail setting changes it, too.")]
    [SerializeField, Range(10f, 150f)] private float distance = 45f;
    [Tooltip("The stones of the painted grounds. Take one out, and that ground stays flat.")]
    [SerializeField] private StoneShapes[] stones = new StoneShapes[0];
    [SerializeField] private Material material;

    /// <summary>One square of the terrain with its stones, a mesh for each ground.</summary>
    private sealed class Square
    {
        public Mesh[] Meshes;
        public bool Due;
        public int LastPicture;
    }

    /// <summary>A painted ground of this terrain that has stones.</summary>
    private sealed class Painted
    {
        public StoneShapes Shapes;
        public TerrainLayer Layer;
        public int Index;
        public StoneMesher.Tiling Tiling;
        public Material Material;
    }

    private const float SquareSize = 16f;
    private const int KeepFor = 600; // pictures
    private const string TerrainShader = "SimpleMovements/Painted Terrain";

    private static readonly List<PaintedStones> all = new List<PaintedStones>();
    private static readonly StoneMesher.Lists lists = new StoneMesher.Lists();
    private static readonly List<Vector2Int> old = new List<Vector2Int>();
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap"), BaseColorId = Shader.PropertyToID("_BaseColor"), ReachId = Shader.PropertyToID("_Reach"),
        StrengthId = Shader.PropertyToID("_AreaStrength"), AreaSizeId = Shader.PropertyToID("_AreaSize"), HideId = Shader.PropertyToID("_HideRepetition");
    private static bool hooked;
    private static int picture;

    private readonly Dictionary<Vector2Int, Square> squares = new Dictionary<Vector2Int, Square>();
    private readonly List<Painted> grounds = new List<Painted>();
    private readonly GroundReader reader = new GroundReader();
    private Terrain terrain;
    private bool read;
    private int look; // of everything the stones depend on
    private int cleaned;

    /// <summary>All that are switched on.</summary>
    public static IReadOnlyList<PaintedStones> All => all;

    /// <summary>How high the stones stand out: 1 = as made.</summary>
    public float Height
    {
        get => height;
        set
        {
            height = Mathf.Clamp(value, 0f, 3f);
            Refresh();
        }
    }

    /// <summary>Up to how far from the camera there are 3D stones, in metres.</summary>
    public float Distance
    {
        get => distance;
        set => distance = Mathf.Clamp(value, 10f, 150f);
    }

    /// <summary>Which stones there are, and the material they are drawn with ("SimpleMovements/Painted Stones").</summary>
    public void Use(StoneShapes[] shapes, Material drawnWith)
    {
        stones = shapes ?? new StoneShapes[0];
        material = drawnWith;
        Refresh();
    }

    public IReadOnlyList<StoneShapes> Stones => stones;

    /// <summary>Looks at the terrain's layers and material again and makes all stones again.</summary>
    public void Refresh() => read = false;

    /// <summary>The ground changed in a part of the terrain (metres from its corner): its stones are made again.</summary>
    public void Refresh(Rect area)
    {
        foreach (KeyValuePair<Vector2Int, Square> entry in squares)
            if (Area(entry.Key, 2f).Overlaps(area))
                entry.Value.Due = true;
    }

    // ------------------------------------------------------------------------------------------------ on and off
    private void OnEnable()
    {
        terrain = GetComponent<Terrain>();
        read = false;
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            return; // a server without a screen
        all.Add(this);
        TerrainCallbacks.heightmapChanged += Sculpted;
        TerrainCallbacks.textureChanged += Repainted;
        if (hooked)
            return;
        hooked = true;
        RenderPipelineManager.beginCameraRendering += Draw;
    }

    private void OnDisable()
    {
        TerrainCallbacks.heightmapChanged -= Sculpted;
        TerrainCallbacks.textureChanged -= Repainted;
        all.Remove(this);
        Clear();
        if (all.Count > 0 || !hooked)
            return;
        hooked = false;
        RenderPipelineManager.beginCameraRendering -= Draw;
    }

    private void OnValidate() => read = false;

    // While a brush is down, the changes are only on the graphics card (synced: false). Then PaintedStonesFollow, in the Editor, says when.
    private void Sculpted(Terrain changed, RectInt area, bool synced)
    {
        if (synced && changed == terrain && terrain != null && terrain.terrainData != null)
            Refresh(Metres(terrain.terrainData, area, terrain.terrainData.heightmapResolution - 1));
    }

    private void Repainted(Terrain changed, string texture, RectInt area, bool synced)
    {
        if (synced && changed == terrain && terrain != null && terrain.terrainData != null)
            Refresh(Metres(terrain.terrainData, area, texture == TerrainData.AlphamapTextureName ? terrain.terrainData.alphamapResolution - 1 : terrain.terrainData.holesResolution));
    }

    /// <summary>A part of one of the terrain's maps, in metres from the corner of the terrain.</summary>
    public static Rect Metres(TerrainData data, RectInt area, int steps)
    {
        Vector3 size = data.size;
        float s = Mathf.Max(1, steps);
        return Rect.MinMaxRect((area.xMin - 1) / s * size.x, (area.yMin - 1) / s * size.z, (area.xMax + 1) / s * size.x, (area.yMax + 1) / s * size.z);
    }

    private static Rect Area(Vector2Int square, float more) =>
        new Rect(square.x * SquareSize - more, square.y * SquareSize - more, SquareSize + more * 2f, SquareSize + more * 2f);

    private void Clear()
    {
        foreach (Square square in squares.Values)
            Free(square);
        squares.Clear();
        foreach (Painted ground in grounds)
            Remove(ground.Material);
        grounds.Clear();
    }

    private static void Free(Square square)
    {
        if (square.Meshes == null)
            return;
        foreach (Mesh mesh in square.Meshes)
            Remove(mesh);
        square.Meshes = null;
    }

    private static void Remove(Object made)
    {
        if (made == null)
            return;
        if (Application.isPlaying)
            Destroy(made);
        else
            DestroyImmediate(made);
    }

    // ------------------------------------------------------------------------------------------------ the picture
    private static void Draw(ScriptableRenderContext context, Camera cam)
    {
        if (cam == null || cam.cameraType == CameraType.Preview || cam.cameraType == CameraType.Reflection)
            return;
        picture++;
        for (int i = 0; i < all.Count; i++)
            if (all[i] != null)
                all[i].DrawFor(cam);
    }

    private void DrawFor(Camera cam)
    {
        if (terrain == null || !terrain.enabled || !terrain.drawHeightmap || terrain.terrainData == null || material == null || height <= 0f || !GrassRenderer.Shows(cam, gameObject))
            return;
        TerrainData data = terrain.terrainData;
        float reach = distance * (Application.isPlaying ? SettingsMath.LodBiasFactor(GameSettings.LodDetail) : 1f);
        Vector3 corner = terrain.GetPosition(), size = data.size, eye = cam.transform.position - corner;
        if (eye.x < -reach || eye.z < -reach || eye.x > size.x + reach || eye.z > size.z + reach)
            return;
        float high = eye.y - data.GetInterpolatedHeight(eye.x / size.x, eye.z / size.z);
        if (high > reach + 30f) // hills may be higher than the ground right under the camera
            return;
        // In the Editor somebody may be changing the layers at this moment. In the game that is told with Refresh().
        if (!read || !Application.isPlaying)
            Read(data);
        if (grounds.Count == 0)
            return;

        var place = Matrix4x4.Translate(corner);
        bool first = squares.Count == 0;
        int left = Application.isPlaying && !first ? 1 : int.MaxValue; // at the start all at once, then one in each picture
        var from = new Vector2Int(Mathf.Max(0, Mathf.FloorToInt((eye.x - reach) / SquareSize)), Mathf.Max(0, Mathf.FloorToInt((eye.z - reach) / SquareSize)));
        var to = new Vector2Int(Mathf.Min(Mathf.CeilToInt(size.x / SquareSize) - 1, Mathf.FloorToInt((eye.x + reach) / SquareSize)),
            Mathf.Min(Mathf.CeilToInt(size.z / SquareSize) - 1, Mathf.FloorToInt((eye.z + reach) / SquareSize)));

        // The nearest missing one first.
        while (left > 0)
        {
            float best = float.MaxValue;
            Vector2Int which = default;
            for (int z = from.y; z <= to.y; z++)
                for (int x = from.x; x <= to.x; x++)
                {
                    var key = new Vector2Int(x, z);
                    float away = Away(key, eye);
                    if (away > reach || away >= best || (squares.TryGetValue(key, out Square known) && !known.Due))
                        continue;
                    best = away;
                    which = key;
                }
            if (best == float.MaxValue)
                break;
            Build(data, which);
            left--;
        }

        foreach (Painted ground in grounds)
            ground.Material.SetFloat(ReachId, reach * ground.Shapes.Reach);
        for (int z = from.y; z <= to.y; z++)
            for (int x = from.x; x <= to.x; x++)
            {
                var key = new Vector2Int(x, z);
                float away = Away(key, eye);
                if (away > reach || !squares.TryGetValue(key, out Square square))
                    continue;
                square.LastPicture = picture;
                if (square.Meshes == null)
                    continue;
                for (int g = 0; g < grounds.Count && g < square.Meshes.Length; g++)
                {
                    if (square.Meshes[g] == null || away > reach * grounds[g].Shapes.Reach)
                        continue;
                    var rp = new RenderParams(grounds[g].Material)
                    {
                        camera = cam,
                        layer = gameObject.layer,
                        renderingLayerMask = terrain.renderingLayerMask,
                        receiveShadows = true,
                        shadowCastingMode = ShadowCastingMode.Off // so low that nobody sees their shadows; a dark foot stands for it
                    };
                    Graphics.RenderMesh(rp, square.Meshes[g], 0, place);
                }
            }
        if (picture - cleaned > KeepFor / 4)
            Forget();
    }

    /// <summary>How far a square is from the camera, seen from above.</summary>
    private static float Away(Vector2Int square, Vector3 eye)
    {
        const float half = SquareSize * 0.5f;
        float x = Mathf.Max(Mathf.Abs(eye.x - square.x * SquareSize - half) - half, 0f), z = Mathf.Max(Mathf.Abs(eye.z - square.y * SquareSize - half) - half, 0f);
        return Mathf.Sqrt(x * x + z * z);
    }

    /// <summary>Gives back the memory of squares nobody saw for a while.</summary>
    private void Forget()
    {
        cleaned = picture;
        old.Clear();
        foreach (KeyValuePair<Vector2Int, Square> entry in squares)
            if (picture - entry.Value.LastPicture > KeepFor)
                old.Add(entry.Key);
        foreach (Vector2Int key in old)
        {
            Free(squares[key]);
            squares.Remove(key);
        }
    }

    // ------------------------------------------------------------------------------------------------ what is painted
    /// <summary>Finds the grounds with stones. If anything the stones depend on changed, all of them are made again.</summary>
    private void Read(TerrainData data)
    {
        TerrainLayer[] layers = data.terrainLayers;
        Material drawn = terrain.materialTemplate;
        // Only this shader moves the rows of a picture.
        bool moves = drawn != null && drawn.shader != null && drawn.shader.name == TerrainShader && drawn.GetFloat(HideId) > 0.5f;
        float strength = drawn != null && drawn.HasProperty(StrengthId) ? drawn.GetFloat(StrengthId) : 0f, areas = drawn != null && drawn.HasProperty(AreaSizeId) ? drawn.GetFloat(AreaSizeId) : 34f;

        int now = 17;
        unchecked
        {
            void Count(int value) => now = now * 31 + value;
            Count(moves ? 1 : 0);
            Count(height.GetHashCode());
            Count(material.GetHashCode());
            Count(data.GetHashCode());
            Count(data.size.GetHashCode());
            foreach (StoneShapes shapes in stones)
                Count(shapes == null ? 0 : shapes.GetHashCode());
            foreach (TerrainLayer layer in layers)
            {
                Count(layer == null ? 0 : layer.GetHashCode());
                if (layer == null)
                    continue;
                Count(layer.tileSize.GetHashCode());
                Count(layer.tileOffset.GetHashCode());
                Count(layer.maskMapRemapMax.x.GetHashCode());
            }
        }
        if (!read || now != look)
        {
            Clear();
            look = now;
            read = true;
            foreach (StoneShapes shapes in stones)
            {
                int index = shapes == null || shapes.Ground == null ? -1 : System.Array.IndexOf(layers, shapes.Ground);
                if (index < 0 || grounds.Exists(g => g.Index == index))
                    continue;
                TerrainLayer layer = layers[index];
                float way = layer.maskMapRemapMax.x - layer.maskMapRemapMin.x; // see PaintedGround.hlsl
                grounds.Add(new Painted
                {
                    Shapes = shapes, Layer = layer, Index = index,
                    Tiling = new StoneMesher.Tiling { Size = layer.tileSize, Offset = layer.tileOffset, Rows = moves && way > 1.5f ? Mathf.FloorToInt(way + 0.5f) : 0 },
                    Material = new Material(material) { name = shapes.name + " Stones", hideFlags = HideFlags.HideAndDontSave }
                });
            }
        }
        foreach (Painted ground in grounds)
        {
            ground.Material.SetTexture(BaseMapId, ground.Layer.diffuseTexture);
            Vector4 tint = ground.Layer.diffuseRemapMax - ground.Layer.diffuseRemapMin;
            ground.Material.SetColor(BaseColorId, new Color(tint.x, tint.y, tint.z, 1f));
            ground.Material.SetFloat(StrengthId, strength);
            ground.Material.SetFloat(AreaSizeId, areas);
        }
    }

    private void Build(TerrainData data, Vector2Int key)
    {
        if (!squares.TryGetValue(key, out Square square))
            squares[key] = square = new Square();
        square.Due = false;
        square.LastPicture = picture;
        Free(square);
        Rect area = Area(key, 0f);
        reader.Read(data, Area(key, 2f));
        for (int g = 0; g < grounds.Count; g++)
        {
            if (!reader.Choose(grounds[g].Index))
                continue; // not painted here
            lists.Clear();
            StoneMesher.Add(grounds[g].Shapes, grounds[g].Tiling, area, height, reader, lists);
            if (lists.Triangles.Count == 0)
                continue;
            var mesh = new Mesh { name = "Painted Stones", hideFlags = HideFlags.HideAndDontSave };
            if (lists.Positions.Count > 65535)
                mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(lists.Positions);
            mesh.SetUVs(0, lists.Uvs);
            mesh.SetColors(lists.Colors);
            mesh.SetTriangles(lists.Triangles, 0);
            mesh.UploadMeshData(true);
            square.Meshes ??= new Mesh[grounds.Count];
            square.Meshes[g] = mesh;
        }
    }

    /// <summary>Heights and painted grounds of a part of a terrain.</summary>
    private sealed class GroundReader : StoneMesher.IGround
    {
        private TerrainData data;
        private Vector3 size;
        private float[,,] painted;
        private int x0, z0, width, length, steps, holes, layer;

        public void Read(TerrainData from, Rect area)
        {
            data = from;
            size = data.size;
            steps = data.alphamapResolution - 1;
            holes = data.holesResolution;
            x0 = Mathf.Clamp(Mathf.FloorToInt(area.xMin / size.x * steps), 0, steps);
            z0 = Mathf.Clamp(Mathf.FloorToInt(area.yMin / size.z * steps), 0, steps);
            width = Mathf.Clamp(Mathf.CeilToInt(area.xMax / size.x * steps), 0, steps) - x0 + 1;
            length = Mathf.Clamp(Mathf.CeilToInt(area.yMax / size.z * steps), 0, steps) - z0 + 1;
            painted = data.GetAlphamaps(x0, z0, width, length);
        }

        /// <summary>Looks at one ground. False if there is too little of it here for a stone.</summary>
        public bool Choose(int index)
        {
            layer = index;
            if (index >= painted.GetLength(2))
                return false;
            for (int z = 0; z < length; z++)
                for (int x = 0; x < width; x++)
                    if (painted[z, x, index] >= 0.5f)
                        return true;
            return false;
        }

        public float HeightAt(float x, float z) => data.GetInterpolatedHeight(x / size.x, z / size.z);

        public float PaintedAt(float x, float z)
        {
            float u = x / size.x, v = z / size.z;
            if (u < 0f || v < 0f || u > 1f || v > 1f || data.IsHole(Mathf.Min((int)(u * holes), holes - 1), Mathf.Min((int)(v * holes), holes - 1)))
                return 0f;
            u = Mathf.Clamp(u * steps - x0, 0f, width - 1);
            v = Mathf.Clamp(v * steps - z0, 0f, length - 1);
            int i = Mathf.Min((int)u, Mathf.Max(0, width - 2)), j = Mathf.Min((int)v, Mathf.Max(0, length - 2)), i1 = Mathf.Min(i + 1, width - 1), j1 = Mathf.Min(j + 1, length - 1);
            return Mathf.Lerp(Mathf.Lerp(painted[j, i, layer], painted[j, i1, layer], u - i), Mathf.Lerp(painted[j1, i, layer], painted[j1, i1, layer], u - i), v - j);
        }
    }

#if UNITY_EDITOR
    /// <summary>Added by hand: takes the stones of the pack.</summary>
    private void Reset()
    {
        stones = System.Array.ConvertAll(UnityEditor.AssetDatabase.FindAssets("t:" + nameof(StoneShapes)),
            guid => UnityEditor.AssetDatabase.LoadAssetAtPath<StoneShapes>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid)));
        foreach (string guid in UnityEditor.AssetDatabase.FindAssets("Painted_Stones t:Material"))
            material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
        Refresh();
    }
#endif
}
