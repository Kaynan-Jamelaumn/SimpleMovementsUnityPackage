using UnityEditor;

/// <summary>Lends the water system's editor tools to the Terrain Generator's inspector, which is compiled before them (see <see cref="WaterLookTools"/>).</summary>
internal static class WaterLookToolsSetup
{
    [InitializeOnLoadMethod]
    private static void Lend()
    {
        WaterLookTools.ReadyMade = PaintedTerrainMenu.Waters;
        WaterLookTools.UsesUrp = () => WaterUrpSettings.UsesUrp;
        WaterLookTools.UrpProblems = WaterUrpSettings.Problems;
        WaterLookTools.SwitchOnUrp = WaterUrpSettings.SwitchOn;
        WaterLookTools.IsPlainUnderwater = WaterBasinEditor.PlainUnderwater;
        WaterLookTools.SwitchOnUnderwater = WaterBasinEditor.SwitchOnUnderwater;
    }
}
