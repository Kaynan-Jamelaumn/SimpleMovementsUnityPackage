#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>Puts a Character Vision in the open scene, to change its settings (it is created by itself otherwise).</summary>
public static class CharacterVisionMenu
{
    [MenuItem(SMMenu.Player + "Create Character Vision (open scene)", false, SMMenu.Order.Player + 41)]
    private static void Create()
    {
        CharacterVision[] existing = UnityVersionCompat.FindObjectsByType<CharacterVision>(FindObjectsInactive.Include);
        if (existing.Length > 0)
        {
            Selection.activeGameObject = existing[0].gameObject;
            EditorUtility.DisplayDialog("Character Vision", "This scene already has a Character Vision (selected).", "OK");
            return;
        }
        var go = new GameObject("Character Vision");
        go.AddComponent<CharacterVision>();
        Undo.RegisterCreatedObjectUndo(go, "Create Character Vision");
        Selection.activeGameObject = go;
        EditorUtility.DisplayDialog("Character Vision",
            "Created 'Character Vision'. Put it in a scene that stays loaded (the City, or the Bootstrap scene); it keeps " +
            "itself across scene changes. Without it one is created at runtime with the default settings, so this is only " +
            "needed to change them: who is hidden (enemies, neutral characters), the sense radius, the sight range, the " +
            "memory and the cost.\n\n" +
            "Characters your character cannot see are not drawn on that player's screen. Walls, rock, closed doors and " +
            "terrain block sight as set in Combat Settings ▸ Obstacle Layers (the same as the mobs' sight). To go without " +
            "it, untick the component.", "OK");
    }
}
#endif
