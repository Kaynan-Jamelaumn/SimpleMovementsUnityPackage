using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Draws every <see cref="GrassField"/> for every camera of the render pipeline. Nothing here is done per tuft by the CPU:
/// <list type="number">
/// <item>the CPU finds the 8 x 8 m cells a camera may see (<see cref="GrassCuller"/>);</item>
/// <item>the graphics card looks at each of their tufts: outside the picture, hidden behind something
/// (<see cref="GrassOcclusion"/>), thinned out in the distance, how much detail is left to see (<see cref="GrassView"/>);</item>
/// <item>what remains is drawn with a few draw calls.</item>
/// </list>
/// Devices without compute shaders draw whole cells instead (<see cref="GrassInstances"/>).
/// <para>The player's settings apply in Play Mode: Level of Detail (distances), Occlusion Culling and shadows on or off.</para>
/// </summary>
public static class GrassRenderer
{
    /// <summary>What one camera drew in one picture, all fields together (see <see cref="Measure"/>).</summary>
    public struct Numbers
    {
        /// <summary>Tufts painted, tufts in the cells the camera may see, tufts drawn, tufts drawn into the shadow maps.</summary>
        public int Painted, LookedAt, Drawn, Shadows;
        /// <summary>Triangles drawn, and in the shadow maps (every shadow cascade that sees a tuft draws it again).</summary>
        public long Triangles, ShadowTriangles;
        /// <summary>What everything painted in the cells in view would take with the original meshes, up to the same distance.</summary>
        public long OriginalTriangles;
    }

    private sealed class Eye : IDisposable
    {
        public readonly Dictionary<GrassField, GrassView> Views = new Dictionary<GrassField, GrassView>(ReferenceComparer<GrassField>.Instance);
        public int LastPicture;

        public void Dispose()
        {
            foreach (GrassView view in Views.Values) view.Dispose();
            Views.Clear();
        }
    }

    /// <summary>Pictures after which the memory of a camera that stopped drawing is given back.</summary>
    private const int KeepFor = 300;

    private static readonly List<GrassField> fields = new List<GrassField>();
    private static readonly Dictionary<Camera, Eye> eyes = new Dictionary<Camera, Eye>(ReferenceComparer<Camera>.Instance);
    private static readonly Dictionary<GrassField, GrassInstances> instances = new Dictionary<GrassField, GrassInstances>(ReferenceComparer<GrassField>.Instance);
    private static readonly List<Camera> gone = new List<Camera>();
    private static readonly Plane[] planes = new Plane[6];

    private static CommandBuffer cmd;
    private static ComputeShader cull;
    private static int cullKernel, hiddenKernel;
    private static bool hooked, looked, able, gpu;
    private static int picture, cleaned, blownFrame = -1;
    private static float blownTime;

    /// <summary>Does the graphics card pick the tufts? (Otherwise whole cells are drawn; null: no picture yet.)</summary>
    public static bool? OnGraphicsCard => looked ? able && gpu : (bool?)null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        // Play Mode without a domain reload: what belonged to the last one's cameras goes, fields say themselves whether they are there.
        Release();
        GrassOcclusion.ForgetAll();
        fields.RemoveAll(field => field == null);
        blownFrame = -1;
    }

    internal static void Add(GrassField field)
    {
        if (!fields.Contains(field)) fields.Add(field);
        if (hooked) return;
        hooked = true;
        GrassOcclusion.Use();
        RenderPipelineManager.beginContextRendering += BeginPicture;
        RenderPipelineManager.beginCameraRendering += BeginCamera;
    }

    internal static void Remove(GrassField field)
    {
        fields.Remove(field);
        instances.Remove(field);
        foreach (Eye eye in eyes.Values)
            if (eye.Views.TryGetValue(field, out GrassView view))
            {
                view.Dispose();
                eye.Views.Remove(field);
            }
        if (fields.Count > 0 || !hooked) return;
        hooked = false;
        RenderPipelineManager.beginContextRendering -= BeginPicture;
        RenderPipelineManager.beginCameraRendering -= BeginCamera;
        Release();
        GrassOcclusion.Leave();
    }

    private static void Release()
    {
        foreach (Eye eye in eyes.Values) eye.Dispose();
        eyes.Clear();
        instances.Clear();
        cmd?.Release();
        cmd = null;
        looked = false;
        GrassTreading.Release();
    }

    /// <summary>Looks once at what this device can do.</summary>
    private static bool Able()
    {
        if (looked) return able;
        looked = true;
        able = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null && SystemInfo.supportsInstancing;
        gpu = false;
        if (!able || !SystemInfo.supportsComputeShaders || !SystemInfo.supportsIndirectArgumentsBuffer ||
            SystemInfo.maxComputeBufferInputsVertex < 1 || SystemInfo.maxComputeBufferInputsCompute < 6) return able;
        cull = Resources.Load<ComputeShader>("SimpleMovementsGrassCull");
        if (cull == null) return able;
        cullKernel = cull.FindKernel("Cull");
        hiddenKernel = cull.FindKernel("CullHidden");
        gpu = cull.IsSupported(cullKernel);
        return able;
    }

    // ================================================================== a picture

    private static void BeginPicture(ScriptableRenderContext context, List<Camera> cameras)
    {
        picture++;
        SkyLight.Set();
        GrassTreading.Step(cameras);
        if (picture - cleaned <= KeepFor / 4) return;
        cleaned = picture;
        gone.Clear();
        foreach (KeyValuePair<Camera, Eye> entry in eyes)
            if (entry.Key == null || picture - entry.Value.LastPicture > KeepFor) gone.Add(entry.Key);
        foreach (Camera cam in gone)
        {
            eyes[cam].Dispose();
            eyes.Remove(cam);
        }
    }

    private static void BeginCamera(ScriptableRenderContext context, Camera cam)
    {
        if (cam == null || cam.cameraType == CameraType.Preview || fields.Count == 0 || !Able()) return;
        // The picture shakes and sways with the character's eyes: what is in view depends on it.
        SightCamera.Begin(cam);
        Blow();

        GrassEye eye = Look(cam);
        Eye state = null;
        GrassOcclusion hides = null;
        bool any = false;
        if (gpu) (cmd ??= new CommandBuffer { name = "Grass" }).Clear();
        for (int i = 0; i < fields.Count; i++)
        {
            GrassField field = fields[i];
            if (field == null || field.Data == null || !Shows(cam, field.gameObject) || !Sync(field)) continue;
            state ??= StateOf(cam);
            if (!state.Views.TryGetValue(field, out GrassView view) || view.Buffers != field.Buffers)
            {
                view?.Dispose();
                state.Views[field] = view = new GrassView(field);
            }
            if (!view.Find(eye)) continue;
            if (!gpu)
            {
                if (!instances.TryGetValue(field, out GrassInstances cells)) instances[field] = cells = new GrassInstances();
                cells.Draw(view, eye, picture);
                continue;
            }
            // Once per camera, and only when there is grass in its view.
            if (!any && cull.IsSupported(hiddenKernel)) hides = GrassOcclusion.Aimed(cmd, cam);
            if (!any) hides?.Bind(cmd, cull, hiddenKernel);
            any = true;
            view.Draw(cmd, eye, cull, hides != null && field.Occlusion ? hiddenKernel : cullKernel);
        }
        if (!any) return;
        context.ExecuteCommandBuffer(cmd);
        // This picture's depth, for the next one.
        GrassOcclusion.Keep(cam);
    }

    /// <summary>Brings a field up to date with its assets. False when there is nothing to draw.</summary>
    private static bool Sync(GrassField field)
    {
        if (field.Buffers == null || field.Buffers.ForGpu != gpu)
        {
            field.Buffers?.Dispose();
            field.Buffers = new GrassFieldBuffers(gpu);
        }
        // The materials first: how far their wind reaches belongs to the size of everything.
        IReadOnlyList<GrassType> types = field.Data.Types;
        for (int t = 0; t < types.Count; t++)
            if (types[t] != null) types[t].Follow(gpu);
        return field.Buffers.Sync(field.Data, field.Scale);
    }

    private static Eye StateOf(Camera cam)
    {
        if (!eyes.TryGetValue(cam, out Eye state)) eyes[cam] = state = new Eye();
        state.LastPicture = picture;
        return state;
    }

    /// <summary>Does this camera show what a field draws?</summary>
    internal static bool Shows(Camera cam, GameObject field)
    {
        if ((cam.cullingMask & (1 << field.layer)) == 0) return false;
#if UNITY_EDITOR
        // Prefab Mode, isolated scenes and the eye icons of the Hierarchy.
        if (!UnityEditor.SceneManagement.StageUtility.IsGameObjectRenderedByCamera(field, cam)) return false;
        if (cam.cameraType == CameraType.SceneView && UnityEditor.SceneVisibilityManager.instance.IsHidden(field)) return false;
#endif
        return true;
    }

    internal static GrassEye Look(Camera cam)
    {
        GeometryUtility.CalculateFrustumPlanes(cam.cullingMatrix, planes);
        float lines = cam.pixelHeight * (cam.cameraType == CameraType.Game ? GrassUrp.RenderScale : 1f);
        return new GrassEye
        {
            Camera = cam,
            Position = cam.cameraToWorldMatrix.GetColumn(3),
            Planes = planes,
            Lens = GrassLens.FromProjection(lines, cam.projectionMatrix.m11, cam.orthographic, 1f),
            Quality = Application.isPlaying ? SettingsMath.LodBiasFactor(GameSettings.LodDetail) : 1f,
            Far = cam.farClipPlane,
            ShadowDistance = GrassUrp.ShadowDistance(cam),
            ShadowMargin = ShadowMargin()
        };
    }

    /// <summary>How far a tuft's shadow falls, metres: long when the sun is low.</summary>
    private static float ShadowMargin()
    {
        Light sun = RenderSettings.sun;
        if (sun == null) return 2f;
        float down = Mathf.Clamp(-sun.transform.forward.y, 0.05f, 1f);
        return Mathf.Clamp(Mathf.Sqrt(1f - down * down) / down, 0.5f, 6f); // for a tuft a metre tall
    }

    /// <summary>The wind goes on once a frame, however many cameras look; it stops with the game when that is paused.</summary>
    private static void Blow()
    {
        if (Application.isPlaying && GameSettings.Wind == 0) return; // the player switched it off: the shader does not look at it
        float seconds;
        if (Application.isPlaying)
        {
            if (blownFrame == Time.frameCount) return;
            blownFrame = Time.frameCount;
            seconds = Time.deltaTime;
        }
        else
        {
            float now = Time.realtimeSinceStartup;
            seconds = Mathf.Clamp(now - blownTime, 0f, 0.1f);
            blownTime = now;
        }
        for (int i = 0; i < fields.Count; i++)
            if (fields[i] != null && fields[i].Data != null) fields[i].Buffers?.Blow(fields[i].Data, fields[i].FollowWeather, seconds);
    }

    // ================================================================== numbers

    /// <summary>
    /// Counts what <paramref name="cam"/> drew in its last picture. The graphics card answers a few pictures later. False
    /// when there is nothing to count.
    /// </summary>
    public static bool Measure(Camera cam, Action<Numbers> done)
    {
        if (cam == null || done == null || !gpu || !SystemInfo.supportsAsyncGPUReadback || !eyes.TryGetValue(cam, out Eye state)) return false;
        var total = new Numbers();
        int waiting = 0;
        foreach (GrassView view in state.Views.Values)
        {
            GrassFieldData data = view.Field != null ? view.Field.Data : null;
            if (data == null || view.Args == null || !view.Args.IsValid()) continue;
            total.Painted += view.Buffers.Count;
            if (view.Candidates == 0) continue;
            total.LookedAt += view.Candidates;
            total.OriginalTriangles += view.OriginalTriangles;
            waiting++;
            AsyncGPUReadback.Request(view.Args, request =>
            {
                if (!request.hasError) view.Count(request.GetData<uint>(), ref total);
                if (--waiting == 0) done(total);
            });
        }
        return waiting > 0;
    }
}
