#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>The Black Market in the menus: its dealer, its check and its page of help (its window is Items ▸ Black Market...).</summary>
internal static class BlackMarketMenus
{
    [MenuItem("GameObject/SimpleMovements/NPC/Black Market Dealer", false, 22)]
    private static void CreateFromHierarchy(MenuCommand command) => CreateDealer(command.context as GameObject);

    [MenuItem(SMMenu.NPCs + "Create Black Market Dealer (or make the selection one)", false, SMMenu.Order.NPCs + 2)]
    private static void CreateFromTools()
    {
        GameObject go = Selection.activeGameObject;
        CreateDealer(go != null && !EditorUtility.IsPersistent(go) ? go : null);
    }

    /// <summary>
    /// Makes <paramref name="target"/> a dealer: an NPC keeps what it does and gets one option more, any other model becomes an NPC. Without one a
    /// new NPC stands where the Scene view looks, on the ground, in the City scene when that is open. Undoable.
    /// </summary>
    public static BlackMarketDealer CreateDealer(GameObject target)
    {
        NPC was = target != null ? target.GetComponentInParent<NPC>(true) : null;
        GameObject go = was != null ? was.gameObject : NPCSetupMenu.CreateNPC(target, false);
        if (was == null)
        {
            foreach (NPCDialogue talk in go.GetComponents<NPCDialogue>())
                Undo.DestroyObjectImmediate(talk);
            if (target == null)
            {
                go.name = "Black Market Dealer";
                go.transform.position = HousingEditors.GroundAt(go.transform.position, go.transform);
                if (AssetDatabase.Contains(HubWorld.HubWorldSettings.Instance))   // (a hub world makes its other scenes again and again)
                    HousingEditors.InCity(go, "Black Market", "NPCs that are to stay belong");
            }
            var so = new SerializedObject(go.GetComponent<NPC>());
            so.FindProperty("displayName").stringValue = go.name;
            so.FindProperty("title").stringValue = "Black Market";
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        BlackMarketDealer dealer = go.GetComponent<BlackMarketDealer>();
        if (dealer == null)
            dealer = Undo.AddComponent<BlackMarketDealer>(go);
        BlackMarketChecks.Again();
        Selection.activeGameObject = go;
        EditorGUIUtility.PingObject(go);
        return dealer;
    }

    [MenuItem(SMMenu.Validate + "Black Market", false, SMMenu.Order.Validate + 26)]
    private static void Validate()
    {
        BlackMarketSettings s = BlackMarketSettings.Instance;
        int bad = 0;
        foreach (BlackMarketCheck c in BlackMarketChecks.Look())
        {
            if (c.ok)
                continue;
            bad++;
            if (c.onlyANote) Debug.Log("[Black Market] " + c.text, c.show != null ? c.show : s);
            else Debug.LogWarning("[Black Market] " + c.text, c.show != null ? c.show : s);
        }
        string text = !BlackMarket.IsOn ? "The Black Market is off: every drop table gives what stands in it. Nothing to check."
            : bad == 0 ? "Everything is there." : $"{bad} thing{(bad == 1 ? "" : "s")} to look at, listed in the Console.";
        if (EditorUtility.DisplayDialog("Black Market", text, "Open Its Window", "OK"))
            BlackMarketEditorWindow.Open();
    }

    [MenuItem(SMMenu.Help + "Black Market", false, SMMenu.Order.Help + 23)]
    private static void Help()
    {
        EditorUtility.DisplayDialog("Black Market",
            "Weapons and armour in chests and on mobs can be pieces that players made, as in Albion Online. Off until you turn it on.\n\n" +
            "1. Items ▸ Black Market... ▸ Turn On, and press the buttons of the list until every line is green.\n" +
            "2. Play. In the window: Give Me A Piece To Sell, sell it to the dealer (or Sell It For Me), Into The Loot Now, Open A Chest Here. Your piece lies in front of you.\n" +
            "3. Who makes the loot: Players First, Half And Half or Only Players - for the whole game, or for one drop table in its inspector.\n\n" +
            "The dealer pays more for what loot asks for and players do not bring, and less for what he has plenty of.\n\n" +
            "Full guide: Documentation/Inventory/15-Black-Market.md", "OK");
    }
}

/// <summary>The dealer's inspector: what he is, whether the market is on, and the way to its window.</summary>
[CustomEditor(typeof(BlackMarketDealer))]
internal sealed class BlackMarketDealerEditor : Editor
{
    public override void OnInspectorGUI()
    {
        SMEditorGUI.Explain("Buys what players made with their own hands. It comes out of chests and mobs again. What he buys and pays is set for the whole game, not for each dealer.");
        if (SMEditorGUI.Note(BlackMarket.IsOn ? "The Black Market is on." : "The Black Market is off: he is closed.", BlackMarket.IsOn ? MessageType.Info : MessageType.Warning, "Black Market...", "Opens its window."))
            BlackMarketEditorWindow.Open();
        serializedObject.Update();
        DrawPropertiesExcluding(serializedObject, "m_Script");
        serializedObject.ApplyModifiedProperties();
    }
}
#endif
