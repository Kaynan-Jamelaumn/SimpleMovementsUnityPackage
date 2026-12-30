using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Tells the water's shaders which pictures of the scene URP has ready when transparent things are drawn: the depth (foam around
/// objects, light on the ground, haze under water) and the colours (refraction). It depends on two switches of the URP asset and on
/// one of its renderer. A picture that is not ready still has old content, with which the water would be all white; the shaders
/// then draw simpler water instead. Found by name, so the game compiles without URP. Works by itself.
/// </summary>
public static class WaterPipeline
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private static readonly int Scene = Shader.PropertyToID("_SMWaterScene"); // x = depth, y = colours: 1 ready, -1 not, 0 not known
    private static RenderPipelineAsset seen;
    private static Vector4 ready;

    /// <summary>The scene's depth can be read by the water in the pictures that are drawn now.</summary>
    internal static bool DepthReady => ready.x > 0f;

    private static Camera asked;
    private static float askedAt;
    private static bool overlay;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Listen()
    {
        seen = null;
        RenderPipelineManager.beginCameraRendering -= Tell;
        RenderPipelineManager.beginCameraRendering += Tell;
    }

    #if UNITY_EDITOR
    private static float again;

    [UnityEditor.InitializeOnLoadMethod]
    private static void ListenInEditor() => Listen();
    #endif

    private static void Tell(ScriptableRenderContext context, Camera camera)
    {
        RenderPipelineAsset asset = GraphicsSettings.currentRenderPipeline;
        bool look = asset != seen; // another quality level
        #if UNITY_EDITOR
        float now = Time.realtimeSinceStartup;
        look |= now >= again || now < again - 2f; // someone may be changing the switches
        again = look ? now + 1f : again;
        #endif
        if (look)
        {
            seen = asset;
            ready = new Vector4(HasDepth(asset) ? 1f : -1f, HasColors(asset) ? 1f : -1f, 0f, 0f);
        }
        Shader.SetGlobalVector(Scene, camera.cameraType == CameraType.Preview ? new Vector4(-1f, -1f, 0f, 0f) : ready);
    }

    /// <summary>The scene's depth can be read by the water. False with "Depth Texture" off or "Depth Texture Mode" After Transparents.</summary>
    public static bool HasDepth(RenderPipelineAsset asset) => IsOn(asset, "m_RequireDepthTexture", "supportsCameraDepthTexture") && !DepthComesLate(asset);

    /// <summary>The scene's colours can be read by the water. False with "Opaque Texture" off.</summary>
    public static bool HasColors(RenderPipelineAsset asset) => IsOn(asset, "m_RequireOpaqueTexture", "supportsCameraOpaqueTexture");

    /// <summary>The renderer copies the depth only after the transparent things ("Depth Texture Mode").</summary>
    public static bool DepthComesLate(RenderPipelineAsset asset)
    {
        if (!(Read(asset, "m_RendererDataList") is Array renderers) || renderers.Length == 0)
            return false;
        int main = Read(asset, "m_DefaultRendererIndex") is int index ? Mathf.Clamp(index, 0, renderers.Length - 1) : 0;
        object renderer = renderers.GetValue(main), mode = Read(renderer, "m_CopyDepthMode") ?? Read(renderer, "copyDepthMode");
        return mode != null && mode.ToString() == "AfterTransparents";
    }

    /// <summary>The camera draws on top of the picture of another one (URP's camera stack).</summary>
    internal static bool IsOverlay(Camera camera)
    {
        float now = Time.realtimeSinceStartup;
        if (camera != asked || Mathf.Abs(now - askedAt) > 1f)
        {
            asked = camera;
            askedAt = now;
            overlay = Read(camera.GetComponent("UniversalAdditionalCameraData"), "m_CameraType")?.ToString() == "Overlay";
        }
        return overlay;
    }

    // A switch that is not there (another version of URP) counts as on: the shader looks for itself too.
    private static bool IsOn(object asset, string field, string property) => !((Read(asset, field) ?? Read(asset, property)) is bool on) || on;

    private static object Read(object from, string member)
    {
        if (from == null || from is UnityEngine.Object o && o == null)
            return null;
        try
        {
            for (Type t = from.GetType(); t != null && t != typeof(object); t = t.BaseType)
            {
                FieldInfo f = t.GetField(member, Members);
                if (f != null)
                    return f.GetValue(from);
                PropertyInfo p = t.GetProperty(member, Members);
                if (p != null && p.CanRead && p.GetIndexParameters().Length == 0)
                    return p.GetValue(from);
            }
        }
        catch (Exception e) when (e is TargetInvocationException || e is MemberAccessException || e is NotSupportedException || e is AmbiguousMatchException)
        {
            // Not readable here: not known.
        }
        return null;
    }
}
