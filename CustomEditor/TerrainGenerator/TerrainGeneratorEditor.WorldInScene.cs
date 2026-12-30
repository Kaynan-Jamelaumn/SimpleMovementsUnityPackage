#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

// TerrainGeneratorEditor: the section "See The World In The Scene" (see WorldInScene).
public partial class TerrainGeneratorEditor
{
    private bool showWorldInScene = true;

    /// <summary>Contents of the "See The World In The Scene" section.</summary>
    private void DrawWorldInSceneSection(TerrainGenerator generator)
    {
        if (Application.isPlaying)
        {
            EditorGUILayout.HelpBox("The game is running: its world is around the viewer of the Endless Terrain. Open the Scene view beside the Game view to see it from outside.", MessageType.None);
            return;
        }
        EditorGUILayout.HelpBox(
            "Generates the real world right in the Scene view, without Play mode and without a player: the same ground, textures, water, trees, objects and grass as in the game.\n\n" +
            "Fly around in the Scene view (hold the right mouse button and use W A S D, Shift = faster) and it is generated ahead of you. " +
            "Nothing of it is saved with your scene, and it goes away by itself when you press Play.",
            MessageType.None);

        WorldInScene.ViewDistance = EditorGUILayout.Slider(new GUIContent("View Distance",
            "How far around the camera the world is generated (world units). More shows more of the land at once, and takes longer."), WorldInScene.ViewDistance, 100f, 3000f);
        WorldInScene.ObjectDistance = EditorGUILayout.Slider(new GUIContent("Objects Within",
            "Only chunks this near to the camera get trees, objects and grass; beyond, there is bare ground and water. " +
            "For a wide view of the land keep this small: a dense forest has thousands of objects in every chunk. 0 = no objects at all but in the chunk you are in."), WorldInScene.ObjectDistance, 0f, 3000f);
        float side = Mathf.Max(1f, (generator.ChunkSize - 1) * Mathf.Max(0.01f, generator.ScaleFactor));
        EditorGUILayout.LabelField($"About {ChunksWithin(WorldInScene.ViewDistance, side)} chunks, {ChunksWithin(Mathf.Min(WorldInScene.ObjectDistance, WorldInScene.ViewDistance), side)} of them with objects.", EditorStyles.miniLabel);
        WorldInScene.FollowCamera = EditorGUILayout.Toggle(new GUIContent("Follow The Camera",
            "On: the world is generated around the Scene view's camera as you fly. Off: it stays where it was made."), WorldInScene.FollowCamera);
        bool moves = EditorGUILayout.Toggle(new GUIContent("Water And Wind Move",
            "Lets the Scene view draw all the time (its Always Refresh), so that waves, grass and leaves move. Off is easier on the graphics card."), WorldInScene.Moves);
        if (moves != WorldInScene.Moves)
            WorldInScene.Moves = moves;
        WorldInScene.RebuildsItself = EditorGUILayout.Toggle(new GUIContent("Rebuild After Changes",
            "Generates the world again by itself, a second after a setting of this Terrain Generator changed."), WorldInScene.RebuildsItself);

        bool shown = WorldInScene.Generator == generator;
        EditorGUILayout.BeginHorizontal();
        using (new EditorGUI.DisabledScope(!HasBiomes(generator)))
        {
            if (GUILayout.Button(new GUIContent(shown ? "Rebuild World" : "Show World In Scene",
                shown ? "Generates it again with the settings as they are now." : "Generates the world around the place the Scene view looks at."), GUILayout.Height(26)))
            {
                if (shown)
                    WorldInScene.Rebuild();
                else
                    WorldInScene.Show(generator);
            }
        }
        using (new EditorGUI.DisabledScope(!shown))
        {
            if (GUILayout.Button(new GUIContent("From Above", "Looks down on the generated world."), GUILayout.Height(26), GUILayout.Width(90)))
                WorldInScene.LookFromAbove();
            if (GUILayout.Button(new GUIContent("Remove", "Takes the world out of the scene again."), GUILayout.Height(26), GUILayout.Width(70)))
                WorldInScene.Remove();
        }
        EditorGUILayout.EndHorizontal();

        if (!HasBiomes(generator))
            EditorGUILayout.HelpBox("Add a biome first (Biomes section): without one there is nothing to generate.", MessageType.Info);
        else if (WorldInScene.Generator == generator)
            EditorGUILayout.HelpBox(WorldInScene.IsOutdated ? "Settings changed since it was made: press Rebuild World. Until then nothing more of it is generated, because it would not fit to the rest." : WorldInScene.Status,
                WorldInScene.IsOutdated ? MessageType.Warning : MessageType.None);
    }

    /// <summary>About how many square chunks of this size lie within a distance of a place.</summary>
    private static int ChunksWithin(float distance, float side)
    {
        float r = distance / side;
        return Mathf.Max(1, Mathf.RoundToInt(Mathf.PI * r * r + 4f * r + 1f));
    }
}
#endif
