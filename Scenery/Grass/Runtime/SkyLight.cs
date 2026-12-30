using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The light of the sky for grass and trees. Unity hands it to the shaders of ordinary objects by itself, but not to what is
/// drawn from lists: there the side away from the sun would be black. The shaders read it in SimpleMovementsSky.hlsl.
/// </summary>
internal static class SkyLight
{
    private static readonly int SkyId = Shader.PropertyToID("_SimpleMovementsSky");
    private static readonly Vector4[] sky = new Vector4[7];

    /// <summary>Before every picture: day and night, weather and the inspector may have changed it.</summary>
    public static void Set()
    {
        // The way Unity's shaders want it: unity_SHAr, SHAg, SHAb, SHBr, SHBg, SHBb, SHC.
        SphericalHarmonicsL2 probe = RenderSettings.ambientProbe;
        for (int c = 0; c < 3; c++)
        {
            sky[c] = new Vector4(probe[c, 3], probe[c, 1], probe[c, 2], probe[c, 0] - probe[c, 6]);
            sky[c + 3] = new Vector4(probe[c, 4], probe[c, 5], probe[c, 6] * 3f, probe[c, 7]);
        }
        sky[6] = new Vector4(probe[0, 8], probe[1, 8], probe[2, 8], 1f); // w: it is known
        Shader.SetGlobalVectorArray(SkyId, sky);
    }
}
