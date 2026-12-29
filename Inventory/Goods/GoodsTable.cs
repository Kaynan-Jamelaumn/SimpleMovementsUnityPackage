using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A project's everyday things: what a loaf of bread weighs and stills, and what a jar or a flask that stands about turns out to be. Put
/// one in Resources/SimpleMovements/Settings and name it "GoodsTable" (Tools > SimpleMovements > Inventory > Everyday Things does it).
/// Everything that is not in it is as built in.
/// </summary>
[CreateAssetMenu(fileName = "GoodsTable", menuName = "SimpleMovements/Items/Everyday Things", order = 44)]
public class GoodsTable : ScriptableObject
{
    public const string ResourcesName = "GoodsTable";

    [Tooltip("Things as items: what they are called, weigh, cost and do when they are eaten or drunk. One with the id of a built-in one takes its place.")]
    public List<Good> goods = new List<Good>();
    [Tooltip("What stands about in dungeons (a jar, a flask, a sword on a rack), whether players may take it, and what it turns out to be.")]
    public List<LooseThing> things = new List<LooseThing>();

    private static GoodsTable instance;
    private static bool searched;

    /// <summary>The project's table (null = there is none: everything is as built in).</summary>
    public static GoodsTable Instance
    {
        get
        {
            if (instance == null && !searched)
            {
                searched = true;
                instance = SMAssets.Load<GoodsTable>(SMAssets.Settings, ResourcesName);
            }
            return instance;
        }
    }

    /// <summary>Uses this table from now on (tests, a game's own loading). Null = look for it again.</summary>
    public static void Override(GoodsTable table)
    {
        instance = table;
        searched = table != null;
        Goods.Reload();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        searched = false;
    }

    private void OnValidate() => Goods.Reload();

    /// <summary>A table with everything that is built in, to change.</summary>
    public void Fill()
    {
        goods = GoodsDefaults.Goods();
        things = GoodsDefaults.Things();
        Goods.Reload();
    }
}
