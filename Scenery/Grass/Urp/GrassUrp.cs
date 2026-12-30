using System;
using UnityEngine;
#if SM_GRASS_URP
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
#endif

/// <summary>
/// The one part of the grass that talks to the Universal Render Pipeline: how large and how far it draws, and the depth of
/// what it drew. It has an assembly of its own that names URP's, so the rest of the package needs no reference to them:
/// without URP (or with one older than Unity 6's) this still compiles and answers "nothing known".
/// </summary>
public static class GrassUrp
{
    /// <summary>Is this camera drawn on top of another one's picture (an Overlay camera of a stack)?</summary>
    public static bool IsOverlay(Camera cam)
    {
#if SM_GRASS_URP
        return cam.TryGetComponent(out UniversalAdditionalCameraData data) && data.renderType == CameraRenderType.Overlay;
#else
        return false;
#endif
    }

    /// <summary>Pixels drawn per pixel of the screen, along one side.</summary>
    public static float RenderScale
    {
        get
        {
#if SM_GRASS_URP
            UniversalRenderPipelineAsset asset = UniversalRenderPipeline.asset;
            return asset != null ? asset.renderScale : 1f;
#else
            return 1f;
#endif
        }
    }

    /// <summary>How far away this camera shows shadows, metres: 0 when it shows none.</summary>
    public static float ShadowDistance(Camera cam)
    {
#if SM_GRASS_URP
        UniversalRenderPipelineAsset asset = UniversalRenderPipeline.asset;
        if (asset == null || !asset.supportsMainLightShadows && !asset.supportsAdditionalLightShadows) return 0f;
        if (cam.cameraType == CameraType.Game && cam.TryGetComponent(out UniversalAdditionalCameraData data) && !data.renderShadows) return 0f;
#if UNITY_7000_0_OR_NEWER // a volume component says it there
        VolumeStack volumes = UnityEngine.Rendering.VolumeManager.instance.stack;
        ShadowsVolumeOverride shadows = volumes != null ? volumes.GetComponent<ShadowsVolumeOverride>() : null;
        return shadows != null ? shadows.maxShadowDistance.value : 50f;
#else
        return asset.shadowDistance;
#endif
#else
        return float.MaxValue;
#endif
    }

    /// <summary>Can the depth of a picture be had at all with the current settings?</summary>
    public static bool CanCapture
    {
        get
        {
#if SM_GRASS_URP
            if (UniversalRenderPipeline.asset == null) return false;
#if !SM_GRASS_URP_17_3 || URP_COMPATIBILITY_MODE
#pragma warning disable CS0618 // gone from Unity 6000.4 on, together with the mode
            // The compatibility mode has no render graph to take the depth from.
            var graph = GraphicsSettings.GetRenderPipelineSettings<RenderGraphSettings>();
            if (graph != null && graph.enableRenderCompatibilityMode) return false;
#pragma warning restore CS0618
#endif
            return true;
#else
            return false;
#endif
        }
    }

    /// <summary>
    /// Takes the depth of one camera's pictures: after its solid objects are drawn, the farthest thing in every square of
    /// the picture goes into a small texture (the kernel "Keep" of SimpleMovementsGrassDepth.compute).
    /// </summary>
    public sealed class Capture : IDisposable
    {
        /// <summary>Has a picture been taken since the start, or since <see cref="Forget"/>?</summary>
        public bool Taken { get; private set; }
        /// <summary>Time.renderedFrameCount of the last one.</summary>
        public int Frame { get; private set; }
        /// <summary>How its camera saw the world: Camera.worldToCameraMatrix and Camera.projectionMatrix of that moment.</summary>
        public Matrix4x4 View { get; private set; }
        public Matrix4x4 Projection { get; private set; }

#if SM_GRASS_URP
        private readonly KeepPass pass;
        private RenderTexture texture;
        private RTHandle handle;
#endif

        public Capture(ComputeShader shader, int kernel)
        {
#if SM_GRASS_URP
            pass = new KeepPass(this, shader, kernel);
#endif
        }

        /// <summary>
        /// Takes the picture this camera is about to draw. Call it in RenderPipelineManager.beginCameraRendering. False when
        /// it cannot be had, or only by drawing everything twice.
        /// </summary>
        public bool Request(Camera cam, RenderTexture into)
        {
#if SM_GRASS_URP
            UniversalRenderPipelineAsset asset = UniversalRenderPipeline.asset;
            if (cam == null || into == null || asset == null) return false;
            // Where multisampled depth cannot be copied, URP would draw a depth prepass just for this.
            if (cam.allowMSAA && asset.msaaSampleCount > 1 &&
                (SystemInfo.supportsMultisampledTextures == 0 || SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3)) return false;
            ScriptableRenderer renderer = cam.cameraType != CameraType.SceneView && cam.TryGetComponent(out UniversalAdditionalCameraData data)
                ? data.scriptableRenderer : asset.scriptableRenderer;
            if (renderer == null) return false;
            if (handle == null || texture != into)
            {
                handle?.Release();
                handle = RTHandles.Alloc(into);
                texture = into;
            }
            pass.Camera = cam;
            renderer.EnqueuePass(pass);
            return true;
#else
            return false;
#endif
        }

        /// <summary>What was taken so far is of no use any more (a cut to another place, another texture).</summary>
        public void Forget() => Taken = false;

        public void Dispose()
        {
            Taken = false;
#if SM_GRASS_URP
            handle?.Release(); // the texture belongs to somebody else
            handle = null;
            texture = null;
            pass.Camera = null;
#endif
        }

#if SM_GRASS_URP
        private sealed class KeepPass : ScriptableRenderPass
        {
            private sealed class Data
            {
                public ComputeShader Shader;
                public int Kernel;
                public TextureHandle Depth, Kept;
                public int Width, Height;
                public readonly int[] Source = new int[4], Level = new int[4];
            }

            private static readonly int
                SourceId = Shader.PropertyToID("_GrassSource"), LevelId = Shader.PropertyToID("_GrassLevel"),
                SourceSizeId = Shader.PropertyToID("_GrassSourceSize"), LevelSizeId = Shader.PropertyToID("_GrassLevelSize");

            private readonly Capture owner;
            private readonly ComputeShader shader;
            private readonly int kernel;
            public Camera Camera;

            public KeepPass(Capture owner, ComputeShader shader, int kernel)
            {
                this.owner = owner;
                this.shader = shader;
                this.kernel = kernel;
                // Here URP has just copied the depth of everything solid; asking for it earlier would cost a depth prepass.
                renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
                ConfigureInput(ScriptableRenderPassInput.Depth);
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var cameraData = frameData.Get<UniversalCameraData>();
                if (Camera == null || cameraData.camera != Camera || owner.handle == null || owner.texture == null) return;
                TextureHandle depth = frameData.Get<UniversalResourceData>().cameraDepthTexture;
                if (!depth.IsValid()) return;

                using (var builder = renderGraph.AddComputePass("Grass Occlusion", out Data data))
                {
                    data.Shader = shader;
                    data.Kernel = kernel;
                    data.Depth = depth;
                    data.Kept = renderGraph.ImportTexture(owner.handle);
                    RenderTextureDescriptor picture = cameraData.cameraTargetDescriptor;
                    data.Width = picture.width;
                    data.Height = picture.height;
                    if (Camera.allowDynamicResolution)
                    {
                        data.Width = Mathf.Max(1, (int)(data.Width * ScalableBufferManager.widthScaleFactor));
                        data.Height = Mathf.Max(1, (int)(data.Height * ScalableBufferManager.heightScaleFactor));
                    }
                    data.Level[0] = owner.texture.width;
                    data.Level[1] = owner.texture.height;
                    builder.UseTexture(data.Depth, AccessFlags.Read);
                    builder.UseTexture(data.Kept, AccessFlags.WriteAll);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (Data d, ComputeGraphContext context) => Keep(d, context));
                }
                owner.View = cameraData.GetViewMatrix();
                owner.Projection = cameraData.GetProjectionMatrix();
                owner.Frame = Time.renderedFrameCount;
                owner.Taken = true;
            }

            private static void Keep(Data d, ComputeGraphContext context)
            {
                bool topFirst = false;
#if SM_GRASS_URP_17_3
                topFirst = context.GetTextureUVOrigin(d.Depth) == TextureUVOrigin.TopLeft;
#endif
                d.Source[0] = d.Width;
                d.Source[1] = d.Height;
                d.Source[2] = topFirst ? 1 : 0;
                d.Source[3] = SystemInfo.usesReversedZBuffer ? 1 : 0;
                context.cmd.SetComputeIntParams(d.Shader, SourceSizeId, d.Source);
                context.cmd.SetComputeIntParams(d.Shader, LevelSizeId, d.Level);
                context.cmd.SetComputeTextureParam(d.Shader, d.Kernel, SourceId, d.Depth);
                context.cmd.SetComputeTextureParam(d.Shader, d.Kernel, LevelId, d.Kept);
                context.cmd.DispatchCompute(d.Shader, d.Kernel, (d.Level[0] + 7) / 8, (d.Level[1] + 7) / 8, 1);
            }
        }
#endif
    }
}
