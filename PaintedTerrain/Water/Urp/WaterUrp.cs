using UnityEngine;
#if SM_WATER_URP
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
#endif

/// <summary>
/// The one part of the water that talks to the Universal Render Pipeline: adds what the view below the surface cannot do with a
/// plain mesh. The beams of light are drawn into a picture of half the width and height, which costs a quarter; specks and bubbles
/// are drawn over the haze; and the finished picture is bent for the wobble. It has an assembly of its own that names URP's, so the
/// rest of the package needs no reference to them: without URP 17 (Unity 6) it still compiles and answers "not possible".
/// </summary>
public static class WaterUrp
{
    /// <summary>What to draw for one camera.</summary>
    public struct Job
    {
        public Camera Camera;
        /// <summary>"Hidden/SimpleMovements/Underwater", and the settings of this water.</summary>
        public Material Material;
        public MaterialPropertyBlock Settings;
        /// <summary>The grid over the screen, and the squares of the specks and bubbles.</summary>
        public Mesh Screen, SpecksMesh;
        public bool Beams, Specks, Wobble;
    }

    /// <summary>The passes of Underwater.shader.</summary>
    internal const int BeamsPass = 1, SpecksPass = 2, WobblePass = 3;

    /// <summary>
    /// Adds the passes to the picture this camera is about to draw. Call it in RenderPipelineManager.beginCameraRendering, once for
    /// each camera. False when it is not possible: then there are no specks and no wobble, and the beams are drawn at full size.
    /// </summary>
    public static bool Request(in Job job)
    {
#if SM_WATER_URP
        Camera cam = job.Camera;
        UniversalRenderPipelineAsset asset = UniversalRenderPipeline.asset;
        if (asset == null || cam == null || cam.stereoEnabled) // in VR the wobble makes people sick, and the picture has two halves
            return false;
#if !SM_WATER_URP_17_3 || URP_COMPATIBILITY_MODE
#pragma warning disable CS0618 // gone from Unity 6000.4 on, together with the mode
        var graph = GraphicsSettings.GetRenderPipelineSettings<RenderGraphSettings>();
        if (graph != null && graph.enableRenderCompatibilityMode)
            return false;
#pragma warning restore CS0618
#endif
        ScriptableRenderer renderer = cam.cameraType != CameraType.SceneView && cam.TryGetComponent(out UniversalAdditionalCameraData data)
            ? data.scriptableRenderer : asset.scriptableRenderer;
        if (renderer == null)
            return false;
        if (job.Beams)
        {
            beams ??= new Beams();
            beams.Job = job;
            renderer.EnqueuePass(beams);
        }
        if (job.Specks || job.Wobble)
        {
            after ??= new After();
            after.Job = job;
            after.requiresIntermediateTexture = job.Wobble; // the picture is read again: it must not go to the screen right away
            renderer.EnqueuePass(after);
        }
        return true;
#else
        return false;
#endif
    }

#if SM_WATER_URP
    private static Beams beams;
    private static After after;

    private static readonly int BeamsId = Shader.PropertyToID("_SMUnderwaterBeams"), BeamsSizeId = Shader.PropertyToID("_SMUnderwaterBeamsSize"),
        SceneId = Shader.PropertyToID("_SMUnderwaterScene");

    private sealed class Data
    {
        public Mesh Mesh;
        public Material Material;
        public MaterialPropertyBlock Settings;
        public int Pass;
        public Vector4 Size;
        public TextureHandle From;
    }

    // Before the transparent things, so before pass 0 of the shader needs them.
    private sealed class Beams : ScriptableRenderPass
    {
        public Job Job;

        public Beams()
        {
            renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
            ConfigureInput(ScriptableRenderPassInput.Depth); // also when this camera has its own Depth Texture switched off
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            var resources = frameData.Get<UniversalResourceData>();
            if (cameraData.camera != Job.Camera || Job.Material == null || Job.Screen == null || !resources.cameraDepthTexture.IsValid())
                return;
            RenderTextureDescriptor picture = cameraData.cameraTargetDescriptor;
            int width = Mathf.Max(1, (picture.width + 1) / 2), height = Mathf.Max(1, (picture.height + 1) / 2);
            var size = new Vector4(width, height, (float)picture.width / width, (float)picture.height / height);
            picture.width = width;
            picture.height = height;
            picture.msaaSamples = 1;
            picture.depthStencilFormat = GraphicsFormat.None;
            picture.graphicsFormat = SystemInfo.IsFormatSupported(GraphicsFormat.R16G16_SFloat, GraphicsFormatUsage.Render) ? GraphicsFormat.R16G16_SFloat : GraphicsFormat.R16G16B16A16_SFloat;
            TextureHandle small = UniversalRenderer.CreateRenderGraphTexture(renderGraph, picture, "_SMUnderwaterBeams", false, FilterMode.Point);
            using (var builder = renderGraph.AddRasterRenderPass("Underwater Beams", out Data data))
            {
                Fill(data, Job, Job.Screen, BeamsPass);
                data.Size = size;
                builder.SetRenderAttachment(small, 0, AccessFlags.WriteAll);
                builder.UseTexture(resources.cameraDepthTexture);
                if (resources.mainShadowsTexture.IsValid())
                    builder.UseTexture(resources.mainShadowsTexture);
                builder.SetGlobalTextureAfterPass(small, BeamsId);
                builder.AllowGlobalStateModification(true);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data d, RasterGraphContext context) =>
                {
                    context.cmd.SetGlobalVector(BeamsSizeId, d.Size); // UnderwaterView sets it back to 0 for every camera
                    context.cmd.DrawMesh(d.Mesh, Matrix4x4.identity, d.Material, 0, d.Pass, d.Settings);
                });
            }
        }
    }

    // After the transparent things, the haze (pass 0) among them.
    private sealed class After : ScriptableRenderPass
    {
        public Job Job;

        public After() => renderPassEvent = RenderPassEvent.AfterRenderingTransparents;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            var resources = frameData.Get<UniversalResourceData>();
            if (cameraData.camera != Job.Camera || Job.Material == null)
                return;
            TextureHandle color = resources.activeColorTexture, depth = resources.activeDepthTexture;
            if (Job.Specks && Job.SpecksMesh != null)
                using (var builder = renderGraph.AddRasterRenderPass("Underwater Specks", out Data data))
                {
                    Fill(data, Job, Job.SpecksMesh, SpecksPass);
                    builder.SetRenderAttachment(color, 0, AccessFlags.ReadWrite);
                    builder.SetRenderAttachmentDepth(depth, AccessFlags.Read);
                    builder.SetRenderFunc(static (Data d, RasterGraphContext context) => context.cmd.DrawMesh(d.Mesh, Matrix4x4.identity, d.Material, 0, d.Pass, d.Settings));
                }
            if (!Job.Wobble || Job.Screen == null || resources.isActiveTargetBackBuffer)
                return;
            RenderTextureDescriptor picture = cameraData.cameraTargetDescriptor;
            picture.msaaSamples = 1;
            picture.depthStencilFormat = GraphicsFormat.None;
            TextureHandle copy = UniversalRenderer.CreateRenderGraphTexture(renderGraph, picture, "_SMUnderwaterScene", false, FilterMode.Bilinear);
            using (var builder = renderGraph.AddRasterRenderPass("Underwater Copy", out Data data))
            {
                data.From = color;
                builder.UseTexture(color);
                builder.SetRenderAttachment(copy, 0, AccessFlags.WriteAll);
                builder.SetGlobalTextureAfterPass(copy, SceneId);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data d, RasterGraphContext context) => Blitter.BlitTexture(context.cmd, d.From, new Vector4(1f, 1f, 0f, 0f), 0f, false));
            }
            using (var builder = renderGraph.AddRasterRenderPass("Underwater Wobble", out Data data))
            {
                Fill(data, Job, Job.Screen, WobblePass);
                builder.UseTexture(copy);
                builder.SetRenderAttachment(color, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(depth, AccessFlags.Read);
                builder.SetRenderFunc(static (Data d, RasterGraphContext context) => context.cmd.DrawMesh(d.Mesh, Matrix4x4.identity, d.Material, 0, d.Pass, d.Settings));
            }
        }
    }

    private static void Fill(Data data, in Job job, Mesh mesh, int pass)
    {
        data.Mesh = mesh;
        data.Material = job.Material;
        data.Settings = job.Settings;
        data.Pass = pass;
    }
#endif
}
