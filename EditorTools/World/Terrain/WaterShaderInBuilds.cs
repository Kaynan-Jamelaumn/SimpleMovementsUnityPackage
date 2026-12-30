#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Build;
#if UNITY_7000_0_OR_NEWER
using UnityEditor.Build.Content;
#else
using UnityEditor.Build.Reporting;
#endif
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Puts the shader of the view below the water's surface into builds: in the Editor a <see cref="TerrainGenerator"/> finds it by its name,
/// in a build it is only there if something in the scene refers to it. Works by itself; the scene's file is not changed.
/// </summary>
#if UNITY_7000_0_OR_NEWER
public sealed class WaterShaderInBuilds : AssetPostprocessor
{
    public override uint GetVersion() => 1;

    private void OnProcessScene(Scene scene, SceneImportContext sceneContext) => Process(scene);
#else
public sealed class WaterShaderInBuilds : IProcessSceneWithReport
{
    public int callbackOrder => 0;

    public void OnProcessScene(Scene scene, BuildReport report) => Process(scene);
#endif

    private static void Process(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (TerrainGenerator generator in root.GetComponentsInChildren<TerrainGenerator>(true))
                generator.FindUnderwaterShader();
    }
}
#endif
