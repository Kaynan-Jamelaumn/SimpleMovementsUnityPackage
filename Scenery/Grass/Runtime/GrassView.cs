using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>What a view of a camera looks like, once per picture.</summary>
internal struct GrassEye
{
    public Camera Camera;
    public Vector3 Position;
    /// <summary>The six sides of the view, world space, inside where positive.</summary>
    public Plane[] Planes;
    /// <summary>The camera's size on the screen, without anybody's wishes for more or less detail.</summary>
    public GrassLens Lens;
    /// <summary>Factor on all distances (the player's Level of Detail setting).</summary>
    public float Quality;
    /// <summary>The camera shows nothing beyond this, metres.</summary>
    public float Far;
    /// <summary>The render pipeline shows no shadows beyond this, metres (0: none at all).</summary>
    public float ShadowDistance;
    /// <summary>How far outside the view a tuft's shadow may still fall into it, metres.</summary>
    public float ShadowMargin;
}

/// <summary>
/// One field as one camera sees it. Every picture: finds the cells in view (<see cref="GrassCuller"/>), has the graphics
/// card look at their tufts (SimpleMovementsGrassCull.compute) and draws what is left, with one draw call per grass type
/// and level of detail, and the same again for shadows near the camera.
/// <para>The lists: every type has eight, one per level for the view, then one per level for the shadows. They share one
/// buffer; the CPU knows how many tufts a list can get at most and gives it that much room.</para>
/// </summary>
internal sealed class GrassView : IDisposable
{
    /// <summary>GrassTypeData in SimpleMovementsGrassCommon.hlsl.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct TypeData
    {
        public Vector4 Switches, Morphs, Ends, Shadow, Shape, WindLow, WindHigh;
        public UInt4 ViewStart, ViewRoom, ShadowStart, ShadowRoom;
        public const int Size = 176;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UInt4
    {
        public uint X, Y, Z, W;
        public static UInt4 From(int[] v, int at) => new UInt4 { X = (uint)v[at], Y = (uint)v[at + 1], Z = (uint)v[at + 2], W = (uint)v[at + 3] };
    }

    /// <summary>Bytes of GrassDrawn in SimpleMovementsGrassCommon.hlsl, and of a <see cref="GrassChunk"/>.</summary>
    private const int DrawnSize = 32, ChunkSize = 16;
    /// <summary>Numbers of a draw call: index count, instance count, first index, base vertex, first instance.</summary>
    private const int ArgsPerList = 5;
    /// <summary>Most thread groups of one dispatch.</summary>
    private const int MaxGroups = 65535;

    /// <summary>
    /// The kind of buffer SimpleMovementsGrassCull.compute writes the draw calls' numbers to: a plain one wherever there
    /// is such a thing, because Direct3D 11 takes them from no structured buffer.
    /// </summary>
    private static readonly GraphicsBuffer.Target ArgsTarget = SystemInfo.graphicsDeviceType switch
    {
        GraphicsDeviceType.WebGPU => GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
        GraphicsDeviceType.OpenGLES3 => GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
        GraphicsDeviceType.OpenGLCore => GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
        _ => GraphicsBuffer.Target.IndirectArguments
    };

    internal static readonly int
        CellsId = Shader.PropertyToID("_GrassCells"), TuftsId = Shader.PropertyToID("_GrassTufts"), TypesId = Shader.PropertyToID("_GrassTypes"),
        ChunksId = Shader.PropertyToID("_GrassChunks"), DrawnId = Shader.PropertyToID("_GrassDrawn"), ArgsId = Shader.PropertyToID("_GrassArgs"),
        ToWorldId = Shader.PropertyToID("_GrassToWorld"), FieldId = Shader.PropertyToID("_GrassField"), EyeId = Shader.PropertyToID("_GrassEye"),
        LensId = Shader.PropertyToID("_GrassLens"), PlanesId = Shader.PropertyToID("_GrassPlanes"), ListStartId = Shader.PropertyToID("_GrassListStart"),
        WindId = Shader.PropertyToID("_GrassWind"), WindLeanId = Shader.PropertyToID("_GrassWindLean");

    private GraphicsBuffer types, chunks, drawn, args;
    private TypeData[] typeData = Array.Empty<TypeData>();
    private uint[] argData = Array.Empty<uint>();
    private int[] listStart = Array.Empty<int>();
    private MaterialPropertyBlock[] blocks = Array.Empty<MaterialPropertyBlock>();

    // Only used while a view is being prepared: shared.
    private static GrassChunk[] chunkData = Array.Empty<GrassChunk>();
    private static readonly Vector4[] planeData = new Vector4[6];

    private readonly GrassField grass; // not "field": inside a property that is a word of C# 14's own
    private readonly GrassFieldBuffers buffers;

    public GrassView(GrassField grass)
    {
        this.grass = grass;
        buffers = grass.Buffers;
    }

    public GrassField Field => grass;
    public GrassFieldBuffers Buffers => buffers;
    /// <summary>The field's space to the world, as of the last <see cref="Find"/>, and the size of its metres.</summary>
    public Matrix4x4 ToWorld { get; private set; }
    public float Scale { get; private set; } = 1f;
    /// <summary>Of the last picture: tufts in the cells it found, and the draw calls' numbers on the graphics card.</summary>
    public int Candidates { get; private set; }
    public GraphicsBuffer Args => args;

    /// <summary>What the player's Grass setting does to how far away grass is drawn, as a factor (Level of Detail comes on top).</summary>
    internal static float PlayerReach => 0.5f + 0.5f * SettingsMath.GrassDetail(GameSettings.GrassQuality);

    /// <summary>Finds the cells of the field a camera may see. False when there are none.</summary>
    public bool Find(in GrassEye eye)
    {
        Matrix4x4 toWorld = ToWorld = grass.transform.localToWorldMatrix;
        float scale = Scale = grass.Scale;
        float detail = Mathf.Max(0.01f, grass.Detail), quality = Mathf.Max(0.01f, eye.Quality), far = quality, dark = quality;
        if (Application.isPlaying)
        {
            // The player's Grass setting: fewer blades and shadows, and the grass ends a little nearer.
            detail *= SettingsMath.GrassDetail(GameSettings.GrassQuality);
            far *= PlayerReach;
            dark *= SettingsMath.GrassShadows(GameSettings.GrassQuality);
        }
        GrassLens lens = eye.Lens;

        // Planes and distances in the field's metres.
        GrassCuller culler = buffers.Culler;
        for (int i = 0; i < 6; i++)
        {
            Vector3 n = eye.Planes[i].normal;
            float x = Vector3.Dot(n, toWorld.GetColumn(0)), y = Vector3.Dot(n, toWorld.GetColumn(1)), z = Vector3.Dot(n, toWorld.GetColumn(2));
            float w = Vector3.Dot(n, toWorld.GetColumn(3)) + eye.Planes[i].distance;
            culler.SetPlane(i, x / scale, y / scale, z / scale, w / scale);
        }
        Vector3 at = grass.transform.InverseTransformPoint(eye.Position);
        culler.SetEye(at.x, at.y, at.z, new GrassLens(lens.Scale * scale, lens.Constant));

        bool shadows = false;
        for (int t = 0; t < buffers.Lods.Length; t++)
        {
            if (buffers.Lods[t] == null) continue;
            GrassType type = grass.Data.Types[t];
            float distance = Mathf.Min(type.maxDistance * grass.Distance * far, eye.Far);
            float shadow = grass.Shadows ? Mathf.Min(type.shadowDistance * dark, eye.ShadowDistance) : 0f;
            shadows |= shadow > 0f;
            type.SetLods(buffers.Lods[t], lens, detail * quality, distance, shadow);
        }
        culler.Cull(shadows ? eye.ShadowMargin / scale : -1f);
        return (Candidates = culler.Candidates) > 0;
    }

    /// <summary>
    /// Adds the graphics card's look at the tufts of those cells to <paramref name="cmd"/> and hands the draw calls to
    /// Unity. Right after <see cref="Find"/>: the field finds only one camera's cells at a time.
    /// </summary>
    public void Draw(CommandBuffer cmd, in GrassEye eye, ComputeShader shader, int kernel)
    {
        GrassCuller culler = buffers.Culler;
        int typeCount = buffers.Lods.Length, lists = typeCount * GrassCuller.ListsPerType;
        int chunkCount = FillChunks(typeCount);
        if (listStart.Length != lists + 1)
        {
            listStart = new int[lists + 1];
            argData = new uint[lists * ArgsPerList];
            typeData = new TypeData[typeCount];
            blocks = new MaterialPropertyBlock[lists];
        }
        for (int i = 0; i < lists; i++) listStart[i + 1] = listStart[i] + culler.ListRoom[i];
        FillTypes();

        types = Fit(types, typeCount, TypeData.Size, GraphicsBuffer.Target.Structured);
        chunks = Fit(chunks, chunkCount, ChunkSize, GraphicsBuffer.Target.Structured);
        drawn = Fit(drawn, listStart[lists], DrawnSize, GraphicsBuffer.Target.Structured);
        args = Fit(args, lists * ArgsPerList, sizeof(uint), ArgsTarget);

        // Through the command buffer: in order with the pictures before this one.
        cmd.SetBufferData(types, typeData, 0, 0, typeCount);
        cmd.SetBufferData(chunks, chunkData, 0, 0, chunkCount);
        cmd.SetBufferData(args, argData, 0, 0, argData.Length);
        cmd.SetComputeBufferParam(shader, kernel, CellsId, buffers.Cells);
        cmd.SetComputeBufferParam(shader, kernel, TuftsId, buffers.Tufts);
        cmd.SetComputeBufferParam(shader, kernel, TypesId, types);
        cmd.SetComputeBufferParam(shader, kernel, ChunksId, chunks);
        cmd.SetComputeBufferParam(shader, kernel, DrawnId, drawn);
        cmd.SetComputeBufferParam(shader, kernel, ArgsId, args);
        cmd.SetComputeMatrixParam(shader, ToWorldId, ToWorld);
        cmd.SetComputeVectorParam(shader, EyeId, eye.Position);
        cmd.SetComputeVectorParam(shader, GrassTreading.TreadId, GrassTreading.Tread);
        cmd.SetComputeVectorParam(shader, LensId, new Vector4(eye.Lens.Scale, eye.Lens.Constant, eye.ShadowMargin, 0f));
        for (int i = 0; i < 6; i++)
        {
            Vector3 n = eye.Planes[i].normal;
            planeData[i] = new Vector4(n.x, n.y, n.z, eye.Planes[i].distance);
        }
        cmd.SetComputeVectorArrayParam(shader, PlanesId, planeData);
        float turn = Mathf.Atan2(ToWorld.m02, ToWorld.m22);
        for (int first = 0; first < chunkCount; first += MaxGroups)
        {
            cmd.SetComputeVectorParam(shader, FieldId, new Vector4(Scale, turn, first, 0f));
            cmd.DispatchCompute(shader, kernel, Mathf.Min(MaxGroups, chunkCount - first), 1, 1);
        }

        Render(eye);
    }

    private int FillChunks(int typeCount)
    {
        GrassCuller culler = buffers.Culler;
        int total = 0;
        for (int t = 0; t < typeCount; t++) total += culler.ChunkCount(t);
        if (chunkData.Length < total) chunkData = new GrassChunk[total + total / 4];
        if (inView.Length != typeCount) inView = new int[typeCount];
        int n = 0;
        for (int t = 0; t < typeCount; t++)
        {
            inView[t] = 0;
            for (int i = culler.TypeFirstCell[t]; i < culler.TypeFirstCell[t + 1]; i++)
            {
                GrassCuller.Found cell = culler.Cells[i];
                GrassCell painted = buffers.CellList[cell.Cell];
                if ((cell.Flags & GrassCuller.InView) != 0) inView[t] += painted.count;
                for (int k = 0; k < cell.Count; k += GrassCuller.ChunkSize)
                    chunkData[n++] = new GrassChunk
                    {
                        First = (uint)(painted.start + k),
                        Packed = (uint)Math.Min(GrassCuller.ChunkSize, cell.Count - k) | cell.Flags,
                        Cell = (uint)cell.Cell,
                        Type = (uint)t
                    };
            }
        }
        return n;
    }

    private void FillTypes()
    {
        for (int t = 0; t < typeData.Length; t++)
        {
            int list = t * GrassCuller.ListsPerType;
            GrassLodProfile lods = buffers.Lods[t];
            GrassType type = grass.Data.Types[t];
            for (int l = 0; l < GrassMath.MaxLods; l++)
            {
                uint indices = lods != null && l < lods.LodCount ? (uint)type.GetLevel(l).triangles.Length : 0u;
                for (int k = 0; k < 2; k++)
                {
                    int at = (list + k * GrassMath.MaxLods + l) * ArgsPerList;
                    argData[at] = indices;
                    argData[at + 1] = argData[at + 2] = argData[at + 3] = argData[at + 4] = 0;
                }
            }
            if (lods == null) continue;
            type.Wind.Reach(buffers.Wind[t].z, out float x0, out float y0, out float z0, out float x1, out float y1, out float z1);
            if (buffers.WindLean.w > 0f)
            {
                // The weather turns the blades: the box of every direction.
                float most = Mathf.Max(Mathf.Max(-x0, x1), Mathf.Max(-z0, z1)) * 1.4143f;
                x0 = z0 = -most;
                x1 = z1 = most;
            }
            typeData[t] = new TypeData
            {
                Switches = new Vector4(lods.Switch[0], lods.Switch[1], lods.Switch[2], GrassMath.Never),
                Morphs = new Vector4(lods.MorphStart[0], lods.MorphStart[1], lods.MorphStart[2], GrassMath.Never),
                Ends = new Vector4(lods.ThinStart, lods.MinDensity, lods.FadeStart, lods.FadeEnd),
                Shadow = new Vector4(lods.ShadowStart, lods.ShadowEnd, lods.LodCount, type.Solid ? 1f : 0f),
                Shape = new Vector4(type.Height, type.Radius, type.bladeWidth, type.Bending),
                WindLow = new Vector4(x0, y0, z0, 0f),
                WindHigh = new Vector4(x1, y1, z1, 0f),
                ViewStart = UInt4.From(listStart, list),
                ViewRoom = UInt4.From(buffers.Culler.ListRoom, list),
                ShadowStart = UInt4.From(listStart, list + GrassMath.MaxLods),
                ShadowRoom = UInt4.From(buffers.Culler.ListRoom, list + GrassMath.MaxLods)
            };
        }
    }

    private void Render(in GrassEye eye)
    {
        Bounds all = ToWorldBounds(buffers.Bounds, ToWorld);
        float reach = Mathf.Max(1f, eye.ShadowMargin) + 2f;
        for (int t = 0; t < buffers.Lods.Length; t++)
        {
            GrassLodProfile lods = buffers.Lods[t];
            if (lods == null) continue;
            GrassType type = grass.Data.Types[t];
            var rp = new RenderParams(type.Drawn) { camera = eye.Camera, layer = grass.gameObject.layer, receiveShadows = true };
            // Shadows only around the camera, so that only the nearest shadow cascades draw them.
            float radius = eye.Lens.RealDistance(lods.ShadowEnd);
            Bounds near = radius > 1e5f ? all : Within(all, eye.Position, radius + reach);
            for (int l = 0; l < GrassCuller.ListsPerType; l++)
            {
                int list = t * GrassCuller.ListsPerType + l;
                if (buffers.Culler.ListRoom[list] == 0) continue;
                MaterialPropertyBlock block = blocks[list] ??= new MaterialPropertyBlock();
                block.SetBuffer(DrawnId, drawn);
                block.SetFloat(ListStartId, listStart[list]);
                block.SetVector(WindId, buffers.Wind[t]);
                block.SetVector(WindLeanId, buffers.WindLean);
                bool shadow = l >= GrassMath.MaxLods;
                rp.matProps = block;
                rp.shadowCastingMode = shadow ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.Off;
                rp.worldBounds = shadow ? near : all;
                Graphics.RenderMeshIndirect(rp, type.GetMesh(l % GrassMath.MaxLods), args, 1, list);
            }
        }
    }

    /// <summary>The box around a turned box.</summary>
    internal static Bounds ToWorldBounds(Bounds local, in Matrix4x4 toWorld)
    {
        Vector3 e = local.extents, x = toWorld.GetColumn(0), y = toWorld.GetColumn(1), z = toWorld.GetColumn(2);
        var extents = new Vector3(
            Mathf.Abs(x.x) * e.x + Mathf.Abs(y.x) * e.y + Mathf.Abs(z.x) * e.z,
            Mathf.Abs(x.y) * e.x + Mathf.Abs(y.y) * e.y + Mathf.Abs(z.y) * e.z,
            Mathf.Abs(x.z) * e.x + Mathf.Abs(y.z) * e.y + Mathf.Abs(z.z) * e.z);
        return new Bounds(toWorld.MultiplyPoint3x4(local.center), extents * 2f);
    }

    /// <summary>The part of the bounds within a distance of a point.</summary>
    private static Bounds Within(Bounds b, Vector3 point, float radius)
    {
        Vector3 r = Vector3.one * radius, low = Vector3.Max(b.min, point - r), high = Vector3.Min(b.max, point + r);
        high = Vector3.Max(low, high);
        var part = new Bounds();
        part.SetMinMax(low, high);
        return part;
    }

    private static GraphicsBuffer Fit(GraphicsBuffer buffer, int count, int stride, GraphicsBuffer.Target target)
    {
        count = Math.Max(1, count);
        if (buffer != null && buffer.IsValid() && buffer.count >= count) return buffer;
        buffer?.Dispose();
        return new GraphicsBuffer(target, count + count / 4, stride);
    }

    // ------------------------------------------------------------------ numbers

    // Tufts painted in the cells in view, per type.
    private int[] inView = Array.Empty<int>();

    /// <summary>What the cells in view would take with the meshes the types were made from.</summary>
    public long OriginalTriangles
    {
        get
        {
            long sum = 0;
            for (int t = 0; t < inView.Length && t < grass.Data.Types.Count; t++)
                if (grass.Data.Types[t] != null) sum += (long)inView[t] * grass.Data.Types[t].SourceTriangles;
            return sum;
        }
    }

    /// <summary>Adds up the draw calls' numbers, back from the graphics card.</summary>
    public void Count(NativeArray<uint> numbers, ref GrassRenderer.Numbers to)
    {
        int lists = inView.Length * GrassCuller.ListsPerType;
        for (int list = 0; list < lists && (list + 1) * ArgsPerList <= numbers.Length; list++)
        {
            int tufts = (int)numbers[list * ArgsPerList + 1];
            long triangles = tufts * (long)(numbers[list * ArgsPerList] / 3);
            if (list % GrassCuller.ListsPerType < GrassMath.MaxLods)
            {
                to.Drawn += tufts;
                to.Triangles += triangles;
            }
            else
            {
                to.Shadows += tufts;
                to.ShadowTriangles += triangles;
            }
        }
    }

    public void Dispose()
    {
        types?.Dispose();
        chunks?.Dispose();
        drawn?.Dispose();
        args?.Dispose();
        types = chunks = drawn = args = null;
    }
}
