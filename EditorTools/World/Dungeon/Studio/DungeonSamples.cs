#if UNITY_EDITOR
using System;
using UnityEditor;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>A handful of dungeons made from a profile, to see what its settings come to.</summary>
    internal static class DungeonSamples
    {
        /// <summary>
        /// Makes dungeons (always the same ones, so that two tries can be compared) and hands each of them over. Returns how many
        /// could be made; when none could, it says so.
        /// </summary>
        public static int Make(DungeonProfile profile, int count, Action<DungeonLayout, CompiledProfile> each, SizeClass size = SizeClass.Medium)
        {
            int made = 0;
            string why = "";
            try
            {
                CompiledProfile compiled = CompiledProfile.Compile(profile);
                DungeonPipeline pipeline = DungeonPipeline.CreateDefault(compiled.CustomStages);
                for (int i = 0; i < count; i++)
                {
                    EditorUtility.DisplayProgressBar("Trying it", $"Dungeon {i + 1} of {count}", i / (float)count);
                    try
                    {
                        each(pipeline.Generate(new DungeonRequest { seed = 4001 + i * 7919, size = size }, compiled), compiled);
                        made++;
                    }
                    catch (DungeonGenerationException e)
                    {
                        why = e.Message.Split('\n')[0];
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            if (made == 0)
                EditorUtility.DisplayDialog("Trying it", "No dungeon could be made with these settings.\n\n" + why, "OK");
            return made;
        }
    }
}
#endif
