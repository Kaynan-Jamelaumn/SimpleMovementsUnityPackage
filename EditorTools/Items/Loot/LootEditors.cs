#if UNITY_EDITOR
using System;
using UnityEditor;

/// <summary>
/// Room in the editors of the drop tables for an optional system that changes loot (the Black Market): it puts its own part into the Item Drop
/// Manager and into every drop table, and says whether it is on. The editors themselves do not know who that is.
/// </summary>
public static class LootEditors
{
    /// <summary>Draws a section of the Item Drop Manager's inspector.</summary>
    public static Action<ItemDropManager> InManager;

    /// <summary>Draws a section of a drop table's inspector (its fields are applied by the inspector).</summary>
    public static Action<ItemDropTable, SerializedObject> InTable;

    /// <summary>Do players bring some of the loot in this project now?</summary>
    public static Func<bool> PlayersBringLoot;

    public static bool PlayersDo => PlayersBringLoot != null && PlayersBringLoot();

    /// <summary>Does nothing ever come out of a table, as the project is now? (One that has only a player's piece in it is empty while players bring nothing.)</summary>
    public static bool GivesNothing(ItemDropTable t) => t.IsEmpty && !(t.playersChance > 0f && PlayersDo);
}
#endif
