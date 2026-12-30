using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

/// <summary>
/// What hides grass and trees from one camera, without baking anything: the depth of the camera's last picture, moved to where the
/// camera looks now, as a pyramid the culling can ask "is everything here nearer than this tuft?". See
/// SimpleMovementsGrassDepth.compute, which does the work, and <see cref="GrassUrp"/>, which takes the depth from the
/// render pipeline.
/// <para>There is one per camera, whoever asks: <see cref="GrassRenderer"/> and <see cref="TreeRenderer"/> share it, and it
/// is built once per picture.</para>
/// </summary>
internal sealed class GrassOcclusion : IDisposable
{
    private static readonly int
        SourceId = Shader.PropertyToID("_GrassSource"), FinerId = Shader.PropertyToID("_GrassFiner"), LevelId = Shader.PropertyToID("_GrassLevel"),
        MovedId = Shader.PropertyToID("_GrassMoved"), MoveId = Shader.PropertyToID("_GrassMove"), LevelSizeId = Shader.PropertyToID("_GrassLevelSize"),
        PyramidId = Shader.PropertyToID("_GrassPyramid"), PyramidMatrixId = Shader.PropertyToID("_GrassPyramidMatrix"),
        PyramidSizeId = Shader.PropertyToID("_GrassPyramidSize");

    /// <summary>A picture older than this many frames says nothing about what moves.</summary>
    private const int MaxAge = 3;

    private readonly ComputeShader shader;
    private readonly int clear, move, settle, next;
    private readonly GrassUrp.Capture capture;
    private RenderTexture kept, pyramid;
    private GraphicsBuffer moved;
    private int width, height, levels;
    private Matrix4x4 matrix;

    private static readonly double[] projection = new double[16], view = new double[16], before = new double[16], now = new double[16], between = new double[16];
    private static readonly int[] size = new int[4];

    // ================================================================== one per camera

    private sealed class Shared
    {
        public GrassOcclusion Occlusion;
        public bool Tried, Aims;
        public int LastUsed, Aimed = -1, Kept = -1;
    }

    /// <summary>Pictures after which the memory of a camera nobody asks for any more is given back.</summary>
    private const int KeepFor = 300;

    private static readonly Dictionary<Camera, Shared> cameras = new Dictionary<Camera, Shared>(ReferenceComparer<Camera>.Instance);
    private static readonly List<Camera> gone = new List<Camera>();
    private static int users, picture;

    /// <summary>Somebody starts to ask, and stops. Everything is given back with the last one.</summary>
    internal static void Use()
    {
        if (users++ == 0) RenderPipelineManager.beginContextRendering += BeginPicture;
    }

    internal static void Leave()
    {
        if (--users > 0) return;
        RenderPipelineManager.beginContextRendering -= BeginPicture;
        ForgetAll();
    }

    /// <summary>Forgets every camera's picture.</summary>
    internal static void ForgetAll()
    {
        foreach (Shared shared in cameras.Values) shared.Occlusion?.Dispose();
        cameras.Clear();
    }

    private static void BeginPicture(ScriptableRenderContext context, List<Camera> all)
    {
        picture++;
        if (picture % (KeepFor / 4) != 0) return;
        gone.Clear();
        foreach (KeyValuePair<Camera, Shared> entry in cameras)
            if (entry.Key == null || picture - entry.Value.LastUsed > KeepFor) gone.Add(entry.Key);
        foreach (Camera cam in gone)
        {
            cameras[cam].Occlusion?.Dispose();
            cameras.Remove(cam);
        }
    }

    /// <summary>
    /// Only for cameras that show one picture after the other on the screen: in the editor's views nobody knows when the
    /// next picture comes, and a small texture is not worth it.
    /// </summary>
    private static bool Wanted(Camera cam) =>
        Application.isPlaying && GameSettings.OcclusionCulling && cam.cameraType == CameraType.Game && cam.targetTexture == null &&
        !cam.stereoEnabled && !GrassUrp.IsOverlay(cam);

    private static Shared Of(Camera cam)
    {
        if (!cameras.TryGetValue(cam, out Shared shared)) cameras[cam] = shared = new Shared();
        shared.LastUsed = picture;
        if (shared.Tried) return shared;
        shared.Tried = true;
        shared.Occlusion = Create(Resources.Load<ComputeShader>("SimpleMovementsGrassDepth"));
        return shared;
    }

    /// <summary>
    /// What hides things from this camera now. The first one to ask in a picture gets the work added to
    /// <paramref name="cmd"/>, which has to run before the next one asks. Null when nobody knows: then everything is drawn.
    /// </summary>
    internal static GrassOcclusion Aimed(CommandBuffer cmd, Camera cam)
    {
        if (!Wanted(cam)) return null;
        Shared shared = Of(cam);
        if (shared.Occlusion == null) return null;
        if (shared.Aimed != picture)
        {
            shared.Aimed = picture;
            shared.Aims = shared.Occlusion.Aim(cmd, cam.worldToCameraMatrix, cam.projectionMatrix);
        }
        return shared.Aims ? shared.Occlusion : null;
    }

    /// <summary>Keeps the depth of the picture this camera is about to draw, for the next one.</summary>
    internal static void Keep(Camera cam)
    {
        if (!Wanted(cam)) return;
        Shared shared = Of(cam);
        if (shared.Occlusion == null || shared.Kept == picture) return;
        shared.Kept = picture;
        float scale = GrassUrp.RenderScale;
        shared.Occlusion.Request(cam, Mathf.RoundToInt(cam.pixelWidth * scale), Mathf.RoundToInt(cam.pixelHeight * scale));
    }

    // ================================================================== the work

    private GrassOcclusion(ComputeShader shader)
    {
        this.shader = shader;
        clear = shader.FindKernel("Clear");
        move = shader.FindKernel("Move");
        settle = shader.FindKernel("Settle");
        next = shader.FindKernel("Next");
        capture = new GrassUrp.Capture(shader, shader.FindKernel("Keep"));
    }

    /// <summary>Null where the graphics card or the render pipeline cannot do it.</summary>
    private static GrassOcclusion Create(ComputeShader shader)
    {
        const GraphicsFormatUsage needed = GraphicsFormatUsage.LoadStore | GraphicsFormatUsage.Sample;
        if (shader == null || !GrassUrp.CanCapture || !SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, needed)) return null;
        var made = new GrassOcclusion(shader);
        foreach (int kernel in new[] { made.clear, made.move, made.settle, made.next })
            if (!shader.IsSupported(kernel)) return null;
        return made;
    }

    /// <summary>Asks for the depth of the picture this camera is about to draw.</summary>
    private void Request(Camera cam, int pixelWidth, int pixelHeight)
    {
        int w = GrassDepthMath.Side(pixelWidth), h = GrassDepthMath.Side(pixelHeight);
        if (kept == null || !kept.IsCreated() || w != width || h != height)
        {
            Release();
            width = w;
            height = h;
            levels = GrassDepthMath.Levels(w, h);
            kept = Texture("Grass Depth", false);
            pyramid = Texture("Grass Depth Pyramid", true);
            moved = new GraphicsBuffer(GraphicsBuffer.Target.Structured, w * h, sizeof(uint));
        }
        capture.Request(cam, kept);
    }

    private RenderTexture Texture(string name, bool mipmaps)
    {
        var texture = new RenderTexture(width, height, 0, GraphicsFormat.R32_SFloat)
        {
            name = name, hideFlags = HideFlags.HideAndDontSave, enableRandomWrite = true, filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp, useMipMap = mipmaps, autoGenerateMips = false
        };
        texture.Create();
        return texture;
    }

    /// <summary>
    /// Builds the pyramid for a camera that looks at the world this way. False when there is no recent picture to build it
    /// from: then nothing counts as hidden.
    /// </summary>
    private bool Aim(CommandBuffer cmd, in Matrix4x4 viewMatrix, in Matrix4x4 projectionMatrix)
    {
        if (kept == null || pyramid == null || !kept.IsCreated() || !pyramid.IsCreated() || moved == null || !moved.IsValid()) return false;
        if (!capture.Taken || Time.renderedFrameCount - capture.Frame > MaxAge) return false;
        Copy(capture.Projection, projection);
        Copy(capture.View, view);
        GrassDepthMath.Picture(projection, view, before);
        Copy(projectionMatrix, projection);
        Copy(viewMatrix, view);
        GrassDepthMath.Picture(projection, view, now);
        if (!GrassDepthMath.Between(before, now, between)) return false;
        matrix = Matrix(now);

        int x = (width + 7) / 8, y = (height + 7) / 8;
        cmd.SetComputeMatrixParam(shader, MoveId, Matrix(between));
        SetSize(cmd, width, height, 0, 0);
        cmd.SetComputeBufferParam(shader, clear, MovedId, moved);
        cmd.DispatchCompute(shader, clear, (width * height + 63) / 64, 1, 1);
        cmd.SetComputeTextureParam(shader, move, SourceId, kept);
        cmd.SetComputeBufferParam(shader, move, MovedId, moved);
        cmd.DispatchCompute(shader, move, x, y, 1);
        cmd.SetComputeBufferParam(shader, settle, MovedId, moved);
        cmd.SetComputeTextureParam(shader, settle, LevelId, pyramid, 0);
        cmd.DispatchCompute(shader, settle, x, y, 1);
        for (int level = 1; level < levels; level++)
        {
            int w = Mathf.Max(1, width >> level), h = Mathf.Max(1, height >> level);
            SetSize(cmd, w, h, Mathf.Max(1, width >> (level - 1)), Mathf.Max(1, height >> (level - 1)));
            cmd.SetComputeTextureParam(shader, next, FinerId, pyramid, level - 1);
            cmd.SetComputeTextureParam(shader, next, LevelId, pyramid, level);
            cmd.DispatchCompute(shader, next, (w + 7) / 8, (h + 7) / 8, 1);
        }
        return true;
    }

    private void SetSize(CommandBuffer cmd, int w, int h, int finerW, int finerH)
    {
        size[0] = w;
        size[1] = h;
        size[2] = finerW;
        size[3] = finerH;
        cmd.SetComputeIntParams(shader, LevelSizeId, size);
    }

    /// <summary>Gives the pyramid to the culling's kernel.</summary>
    public void Bind(CommandBuffer cmd, ComputeShader culling, int kernel)
    {
        cmd.SetComputeTextureParam(culling, kernel, PyramidId, pyramid);
        cmd.SetComputeMatrixParam(culling, PyramidMatrixId, matrix);
        cmd.SetComputeVectorParam(culling, PyramidSizeId, new Vector4(width, height, levels, GrassDepthMath.Margin));
    }

    private static void Copy(in Matrix4x4 from, double[] to)
    {
        for (int i = 0; i < 16; i++) to[i] = from[i];
    }

    private static Matrix4x4 Matrix(double[] from)
    {
        var to = new Matrix4x4();
        for (int i = 0; i < 16; i++) to[i] = (float)from[i];
        return to;
    }

    private void Release()
    {
        capture.Forget();
        Discard(ref kept);
        Discard(ref pyramid);
        moved?.Dispose();
        moved = null;
    }

    private static void Discard(ref RenderTexture texture)
    {
        if (texture != null)
        {
            texture.Release();
            GrassType.Discard(texture);
        }
        texture = null;
    }

    public void Dispose()
    {
        Release();
        capture.Dispose();
    }
}
