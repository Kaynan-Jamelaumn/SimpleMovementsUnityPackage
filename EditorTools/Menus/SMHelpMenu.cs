#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>Help ▸ SimpleMovements: the documentation and what each menu is for.</summary>
public static class SMHelpMenu
{
    [MenuItem(SMMenu.Help + "Open Documentation", false, SMMenu.Order.Help)]
    private static void OpenDocs()
    {
        string path = FindDocs("README.md");
        if (path == null)
        {
            EditorUtility.DisplayDialog("Documentation", "The Documentation folder (with README.md) was not found in the project.", "OK");
            return;
        }
        EditorUtility.OpenWithDefaultApp(path);
    }

    [MenuItem(SMMenu.Help + "Show Documentation Folder", false, SMMenu.Order.Help + 1)]
    private static void ShowDocsFolder()
    {
        string path = FindDocs("README.md");
        Object folder = path != null ? AssetDatabase.LoadAssetAtPath<Object>(System.IO.Path.GetDirectoryName(path).Replace('\\', '/')) : null;
        if (folder == null)
        {
            EditorUtility.DisplayDialog("Documentation", "The Documentation folder was not found in the project.", "OK");
            return;
        }
        Selection.activeObject = folder;
        EditorGUIUtility.PingObject(folder);
    }

    [MenuItem(SMMenu.Help + "What Is In The Menus", false, SMMenu.Order.Help + 2)]
    private static void MenuOverview()
    {
        int choice = EditorUtility.DisplayDialogComplex("The menus",
            "Menus that begin with " + SMMenu.Mark.Trim() + " belong to this package; the others are Unity's or another package's.\n\n" +
            "SETUP - the project\n" +
            "• Project Validator: every check of the project, with Fix buttons. Check Everything: open scenes + all prefabs + assets.\n" +
            "• Scenes and Prefabs: one page per scene / prefab the game needs (Bootstrap, Hub City, World, Dungeon scenes; Player, Mob, " +
            "Item prefabs) - what it is for, what it needs, why, and a button that adds what is missing.\n" +
            "• Create Settings and Databases: every settings asset and database of the game. Input: missing input actions, saved key bindings.\n" +
            "• Validate: one check per system. Auto-Assign: fill empty references (selection, open scenes, all prefabs).\n\n" +
            "CHARACTERS - Player, Player HUD, Mobs, NPCs; Abilities and Traits, Injuries, Rune Magic.\n\n" +
            "ITEMS - Everyday Things, Armor Set Wizard, Attack Preview; the inventory UI; starter items, item drops, the Black Market, the Player Market; Books.\n\n" +
            "PROFESSIONS - Alchemy, Crafting, Harvesting, Agriculture, Animals.\n\n" +
            "WORLD - Hub World, Dungeon, Caves, Weather; Housing, Medieval Houses, Minigames; grass, trees, painted ground and water; " +
            "Sound, level of detail, Generation Stats.\n\n" +
            "NETWORK - bootstrap scene, networked prefabs; playing, running and building; accounts, persistence, security, load test.\n\n" +
            "Where things go: a tool is in the menu of the thing it makes or changes; every check is in Setup ▸ Validate. " +
            "Asset templates: Assets ▸ Create ▸ SimpleMovements; scene objects: GameObject ▸ SimpleMovements.",
            "Open Scenes and Prefabs", "Close", "Open Documentation");
        if (choice == 0)
            SimpleMovements.Setup.SceneAndPrefabSetupWindow.ShowOverview();
        else if (choice == 2)
            OpenDocs();
    }

    private static string FindDocs(string file)
    {
        foreach (string guid in AssetDatabase.FindAssets("README"))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (p.EndsWith("Documentation/" + file))
                return p;
        }
        return null;
    }
}
#endif
