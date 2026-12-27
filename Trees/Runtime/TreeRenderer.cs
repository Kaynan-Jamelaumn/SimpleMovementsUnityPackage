using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Draws every <see cref="TreeField"/> for every camera of the render pipeline, the way <see cref="GrassRenderer"/> draws
/// grass:
/// <list type="number">
/// <item>the CPU finds the trees in the picture and the ones whose shadow falls into it, and how detailed each has to be
/// (<see cref="TreeCuller"/>);</item>
/// <item>the graphics card leaves out the ones that are hidden behind something (<see cref="GrassOcclusion"/>, shared with
/// the grass);</item>
/// <item>what remains is drawn with one draw call per kind, level of detail and material (<see cref="TreeFieldView"/>).</item>
/// </list>
/// <para>The player's settings apply in Play Mode: Level of Detail (distances), Occlusion Culling and shadows on or off.</para>
/// </summary>
public static class TreeRenderer
{
    /// <summary>What one camera drew in one picture, all fields together (see <see cref="Measure"/>).</summary>
    public struct Numbers
    {
        /// <summary>Trees painted, trees in the picture, trees drawn (one that fades counts twice), trees drawn into the shadow maps.</summary>
        public int Painted, InView, Drawn, Shadows, DrawCalls;
        /// <summary>Triangles drawn, and in the shadow maps (every shadow cascade that sees a tree draws it again).</summary>
        public long Triangles, ShadowTriangles;
        /// <summary>What the trees in the picture would take with their original models.</summary>
        public long OriginalTriangles;
    }

    private sealed class Eye : IDisposable
    {
        public readonly Dictionary<TreeField, TreeFieldView> Views = new Dictionary<TreeField, TreeFieldView>(ReferenceComparer<TreeField>.Instance);
        public int LastPicture;

        public void Dispose()
        {
            foreach (TreeFieldView view in Views.Values) view.Dispose();
            Views.Clear();
        }
    }

    /// <summary>Pictures after which the memory of a camera that stopped drawing is given back.</summary>
    private const int KeepFor = 300;

    private static readonly List<TreeField> fields = new List<TreeField>();
    private static readonly Dictionary<Camera, Eye> eyes = new Dictionary<Camera, Eye>(ReferenceComparer<Camera>.Instance);
    private static readonly List<Camera> gone = new List<Camera>();

    private static CommandBuffer cmd;
    private static ComputeShader cull;
    private static int hiddenKernel;
    private static bool hooked, looked, able, gpu;
    private static int picture, cleaned;
    private static Light light;
    private static float lookForLight;

    /// <summary>Are the trees drawn from lists on the graphics card? (Otherwise as instances from the CPU; null: no picture yet.)</summary>
    public static bool? OnGraphicsCard => looked ? able && gpu : (bool?)null;

    internal static List<TreeField> Fields => fields;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        // Play Mode without a domain reload: what belonged to the last one's cameras goes, fields say themselves whether they are there.
        Release();
        fields.RemoveAll(field => field == null);
    }

    internal static void Add(TreeField field)
    {
        if (!fields.Contains(field)) fields.Add(field);
        if (hooked) return;
        hooked = true;
        GrassOcclusion.Use();
        RenderPipelineManager.beginContextRendering += BeginPicture;
        RenderPipelineManager.beginCameraRendering += BeginCamera;
    }

    internal static void Remove(TreeField field)
    {
        fields.Remove(field);
        foreach (Eye eye in eyes.Values)
            if (eye.Views.TryGetValue(field, out TreeFieldView view))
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
        cmd?.Release();
        cmd = null;
        looked = false;
        light = null;
        lookForLight = 0f;
        TreeLeaves.Release();
        TreeKind.ForgetCopies();
        TreeWind.Forget();
    }

    /// <summary>The field whose colliders hang under this object, or null.</summary>
    internal static TreeField OwnerOf(Transform colliders)
    {
        foreach (TreeField field in fields)
            if (field != null && field.ColliderRoot == colliders) return field;
        return null;
    }

    /// <summary>Looks once at what this device can do.</summary>
    private static bool Able()
    {
        if (looked) return able;
        looked = true;
        able = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null && SystemInfo.supportsInstancing;
        gpu = false;
        if (!able || !SystemInfo.supportsComputeShaders || !SystemInfo.supportsIndirectArgumentsBuffer || SystemInfo.maxComputeBufferInputsVertex < 2) return able;
        gpu = true;
        cull = SystemInfo.maxComputeBufferInputsCompute >= 5 ? Resources.Load<ComputeShader>("SimpleMovementsTreeCull") : null;
        if (cull == null) return able;
        hiddenKernel = cull.FindKernel("CullHidden");
        if (!cull.IsSupported(hiddenKernel)) cull = null;
        return able;
    }

    // ================================================================== a picture

    private static void BeginPicture(ScriptableRenderContext context, List<Camera> cameras)
    {
        picture++;
        SkyLight.Set();
        foreach (TreeField field in fields)
        {
            if (field == null) continue;
            TreeWind.Blow(field);
            break;
        }
        if (Able()) TreeLeaves.Step(cameras);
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

        GrassEye eye = GrassRenderer.Look(cam);
        Vector3 sun = eye.ShadowDistance > 0f ? Sun() : Vector3.zero;
        Eye state = null;
        GrassOcclusion hides = null;
        bool any = false;
        if (gpu) (cmd ??= new CommandBuffer { name = "Trees" }).Clear();
        for (int i = 0; i < fields.Count; i++)
        {
            TreeField field = fields[i];
            if (field == null || field.Data == null || field.Stand == null || !GrassRenderer.Shows(cam, field.gameObject)) continue;
            for (int k = 0; k < field.Data.Kinds.Count; k++)
                if (field.Data.Kinds[k] != null) field.Data.Kinds[k].Follow(gpu);
            if (!field.Stand.Sync(gpu)) continue;
            state ??= StateOf(cam);
            if (!state.Views.TryGetValue(field, out TreeFieldView view) || view.Stand != field.Stand)
            {
                view?.Dispose();
                state.Views[field] = view = new TreeFieldView(field);
            }
            if (!view.Find(eye, sun)) continue;
            if (!gpu)
            {
                view.DrawInstances(eye);
                continue;
            }
            // Once per camera, and only when there are trees in its view.
            if (!any && cull != null)
            {
                hides = GrassOcclusion.Aimed(cmd, cam);
                hides?.Bind(cmd, cull, hiddenKernel);
            }
            any = true;
            view.Draw(cmd, eye, cull, hiddenKernel, hides != null && field.Occlusion);
        }
        TreeLeaves.Draw(cam);
        if (!any) return;
        context.ExecuteCommandBuffer(cmd);
        // This picture's depth, for the next one.
        if (cull != null) GrassOcclusion.Keep(cam);
    }

    private static Eye StateOf(Camera cam)
    {
        if (!eyes.TryGetValue(cam, out Eye state)) eyes[cam] = state = new Eye();
        state.LastPicture = picture;
        return state;
    }

    /// <summary>Which way the sun's light goes: that of the Lighting settings, or as the render pipeline does the brightest one.</summary>
    private static Vector3 Sun()
    {
        Light sun = RenderSettings.sun;
        if (sun == null || !sun.isActiveAndEnabled)
        {
            if (Time.realtimeSinceStartup >= lookForLight)
            {
                lookForLight = Time.realtimeSinceStartup + 2f;
                light = null;
                foreach (Light one in UnityVersionCompat.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
                    if (one.type == LightType.Directional && one.isActiveAndEnabled && (light == null || one.intensity > light.intensity)) light = one;
            }
            sun = light;
        }
        return sun != null && sun.shadows != LightShadows.None ? sun.transform.forward : Vector3.zero;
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
        foreach (TreeFieldView view in state.Views.Values)
        {
            TreeFieldData data = view.Field != null ? view.Field.Data : null;
            if (data == null || view.Args == null || !view.Args.IsValid()) continue;
            total.Painted += data.Trees.Count;
            total.InView += view.Found;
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
