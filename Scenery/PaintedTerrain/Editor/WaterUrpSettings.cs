using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The switches of the URP asset the water looks best with: Depth Texture (foam around rocks and players, moving light on the
/// ground, haze under water), Depth Texture Mode after the opaque things, and Opaque Texture (what is under water looks bent).
/// Without them the water still works, drawn more simply.
/// </summary>
public static class WaterUrpSettings
{
    /// <summary>The project's URP assets: the default one and those of the quality levels.</summary>
    private static List<RenderPipelineAsset> Assets()
    {
        var assets = new List<RenderPipelineAsset> { GraphicsSettings.defaultRenderPipeline };
        for (int i = 0; i < QualitySettings.names.Length; i++)
            assets.Add(QualitySettings.GetRenderPipelineAssetAt(i));
        return assets.Where(a => a != null && IsUrp(a)).Distinct().ToList();
    }

    private static bool IsUrp(RenderPipelineAsset asset) => asset.GetType().Name == "UniversalRenderPipelineAsset";

    /// <summary>The game is drawn with URP.</summary>
    public static bool UsesUrp => GraphicsSettings.currentRenderPipeline != null && IsUrp(GraphicsSettings.currentRenderPipeline);

    /// <summary>What is off, one line for each URP asset; empty = all is well.</summary>
    public static List<string> Problems()
    {
        var lines = new List<string>();
        foreach (RenderPipelineAsset a in Assets())
        {
            var off = new List<string>();
            if (!WaterPipeline.HasDepth(a))
                off.Add(WaterPipeline.DepthComesLate(a) ? "Depth Texture (before the transparent things)" : "Depth Texture");
            if (!WaterPipeline.HasColors(a))
                off.Add("Opaque Texture");
            if (off.Count > 0)
                lines.Add(a.name + ": " + string.Join(" and ", off) + (off.Count == 1 ? " is off" : " are off"));
        }
        return lines;
    }

    /// <summary>Asks to switch on what is off. False when nothing was off.</summary>
    public static bool Ask()
    {
        if (!UsesUrp)
        {
            EditorUtility.DisplayDialog("Water", "This water is made for the Universal Render Pipeline (URP), and this project does not draw with URP at the moment " +
                "(Project Settings ▸ Graphics).", "OK");
            return true;
        }
        List<string> problems = Problems();
        if (problems.Count == 0)
            return false;
        if (EditorUtility.DisplayDialog("Water",
                "The water looks best with two switches of the URP asset, and some are off:\n\n• " + string.Join("\n• ", problems) + "\n\n" +
                "Depth Texture: foam around rocks and players, moving light on the ground, haze under water.\n" +
                "Opaque Texture: what is under water looks bent.\n\n" +
                "They cost a little graphics power in every scene. Switch them on?", "Switch On", "Not Now"))
            SwitchOn();
        return true;
    }

    /// <summary>Switches everything on, in every URP asset of the project.</summary>
    public static void SwitchOn()
    {
        foreach (RenderPipelineAsset a in Assets())
        {
            var asset = new SerializedObject(a);
            Set(asset, "m_RequireDepthTexture", p => p.boolValue = true);
            Set(asset, "m_RequireOpaqueTexture", p => p.boolValue = true);
            asset.ApplyModifiedProperties();
            AssetDatabase.SaveAssetIfDirty(a);
            SerializedProperty renderers = asset.FindProperty("m_RendererDataList");
            for (int i = 0; renderers != null && i < renderers.arraySize; i++)
            {
                Object data = renderers.GetArrayElementAtIndex(i).objectReferenceValue;
                if (data == null)
                    continue;
                var renderer = new SerializedObject(data);
                Set(renderer, "m_CopyDepthMode", p =>
                {
                    if (p.enumValueIndex >= 0 && p.enumValueIndex < p.enumNames.Length && p.enumNames[p.enumValueIndex] == "AfterTransparents")
                        p.enumValueIndex = System.Array.IndexOf(p.enumNames, "AfterOpaques");
                });
                renderer.ApplyModifiedProperties();
                AssetDatabase.SaveAssetIfDirty(data);
            }
        }
        SceneView.RepaintAll();
    }

    private static void Set(SerializedObject from, string name, System.Action<SerializedProperty> set)
    {
        SerializedProperty p = from.FindProperty(name);
        if (p != null)
            set(p);
    }
}
