#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>The player market in the menus: its clerk, its check and its page of help (its window is Items ▸ Player Market...).</summary>
internal static class PlayerMarketMenus
{
    [MenuItem("GameObject/SimpleMovements/NPC/Market Clerk", false, 23)]
    private static void CreateFromHierarchy(MenuCommand command) => CreateClerk(command.context as GameObject);

    [MenuItem(SMMenu.NPCs + "Create Market Clerk (or make the selection one)", false, SMMenu.Order.NPCs + 3)]
    private static void CreateFromTools()
    {
        GameObject go = Selection.activeGameObject;
        CreateClerk(go != null && !EditorUtility.IsPersistent(go) ? go : null);
    }

    /// <summary>
    /// Makes <paramref name="target"/> a market clerk: an NPC keeps what it does and gets one option more, any other model becomes an NPC. Without one a
    /// new NPC stands where the Scene view looks, on the ground, in the City scene when that is open. Undoable.
    /// </summary>
    public static PlayerMarketClerk CreateClerk(GameObject target)
    {
        NPC was = target != null ? target.GetComponentInParent<NPC>(true) : null;
        GameObject go = was != null ? was.gameObject : NPCSetupMenu.CreateNPC(target, false);
        if (was == null)
        {
            foreach (NPCDialogue talk in go.GetComponents<NPCDialogue>())
                Undo.DestroyObjectImmediate(talk);
            if (target == null)
            {
                go.name = "Market Clerk";
                go.transform.position = HousingEditors.GroundAt(go.transform.position, go.transform);
                if (AssetDatabase.Contains(HubWorld.HubWorldSettings.Instance))   // (a hub world makes its other scenes again and again)
                    HousingEditors.InCity(go, "Player Market", "NPCs that are to stay belong");
            }
            var so = new SerializedObject(go.GetComponent<NPC>());
            so.FindProperty("displayName").stringValue = go.name;
            so.FindProperty("title").stringValue = "Player Market";
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        PlayerMarketClerk clerk = go.GetComponent<PlayerMarketClerk>();
        if (clerk == null)
            clerk = Undo.AddComponent<PlayerMarketClerk>(go);
        PlayerMarketChecks.Again();
        Selection.activeGameObject = go;
        EditorGUIUtility.PingObject(go);
        return clerk;
    }

    [MenuItem(SMMenu.Validate + "Player Market", false, SMMenu.Order.Validate + 27)]
    private static void Validate()
    {
        PlayerMarketSettings s = PlayerMarketSettings.Instance;
        List<PlayerMarketCheck> bad = PlayerMarketChecks.Look(false).Where(c => !c.ok && !c.goodToKnow).ToList();
        foreach (PlayerMarketCheck c in bad)
        {
            if (c.onlyANote) Debug.Log("[Player Market] " + c.text, c.show != null ? c.show : s);
            else Debug.LogWarning("[Player Market] " + c.text, c.show != null ? c.show : s);
        }
        string text = !PlayerMarket.IsOn ? "The player market is off: every clerk is closed. Nothing to check."
            : bad.Count == 0 ? "Everything is there." : $"{bad.Count} thing{(bad.Count == 1 ? "" : "s")} to look at, listed in the Console.";
        if (EditorUtility.DisplayDialog("Player Market", text, "Open Its Window", "OK"))
            PlayerMarketEditorWindow.Open();
    }

    [MenuItem(SMMenu.Help + "Player Market", false, SMMenu.Order.Help + 24)]
    private static void Help()
    {
        EditorUtility.DisplayDialog("Player Market",
            "Players sell to each other at a market clerk, as at Albion Online's marketplace - also while the other one is away. Off until you turn it on.\n\n" +
            "1. Items ▸ Player Market... ▸ Turn On, and press the buttons of the list until its title says yes (blue lines are only good to know).\n" +
            "2. Play. In the window: Give Me Things And Money. Then talk to the clerk and put something up for sale.\n" +
            "3. Alone? A Stranger Buys What I Offer, Sells Something, Orders What I Carry: the window pretends a second player. Send The Strangers Away when you are done: they are saved with the world.\n\n" +
            "The city takes a small fee and a tax: Normal, Like Albion, Among Friends, or your own numbers. Money and goods wait for their owner at the clerk.\n\n" +
            "Full guide: Documentation/Inventory/16-Player-Market.md", "OK");
    }
}

/// <summary>The clerk's inspector: what they are, whether the market is on, and the way to its window.</summary>
[CustomEditor(typeof(PlayerMarketClerk))]
internal sealed class PlayerMarketClerkEditor : Editor
{
    public override void OnInspectorGUI()
    {
        SMEditorGUI.Explain("Here players sell to each other. All clerks serve the same market: fee, tax and everything else are set for the whole game, not for each clerk.");
        if (SMEditorGUI.Note(PlayerMarket.IsOn ? "The player market is on." : "The player market is off: this clerk is closed.", PlayerMarket.IsOn ? MessageType.Info : MessageType.Warning, "Player Market...", "Opens its window."))
            PlayerMarketEditorWindow.Open();
        serializedObject.Update();
        DrawPropertiesExcluding(serializedObject, "m_Script");
        serializedObject.ApplyModifiedProperties();
    }
}
#endif
