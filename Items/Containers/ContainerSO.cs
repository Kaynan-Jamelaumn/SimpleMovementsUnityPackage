using System.Collections.Generic;
using UnityEngine;

/// <summary>Where a container can be worn (it can always be carried in the bag or the hotbar).</summary>
public enum ContainerWear
{
    /// <summary>Carried in the bag or the hotbar (a pouch, a sack, a box).</summary>
    Carried,
    /// <summary>Also worn in the Back equipment slot (a backpack, a quiver), where it takes no room in the bag.</summary>
    Back,
}

/// <summary>
/// A bag, pouch, quiver, sack or box: an item that holds other items. The asset is the EMPTY container; one with something in
/// it is an item of its own, made at runtime by <see cref="ContainerItems"/> from the empty one and its contents, named by the
/// hash of what it holds - so a packed bag moves through slots, chests, trades, the ground and saves like any other item, its
/// contents with it, and the same contents are the same item on every machine. Right-click one in the inventory to open it,
/// drop items on it (or on its open window) to pack them, click a stack in the window to take it out.
/// <list type="bullet">
/// <item>Its weight is its own weight plus the weight of what is in it; it holds <see cref="Slots"/> stacks, each up to the
/// packed item's own Stack Max, and, when set, up to <see cref="MaxLoad"/> of weight and items no bigger than
/// <see cref="LargestItem"/>, of the kinds it <see cref="Holds"/>.</item>
/// <item>Containers go in containers (a pouch in a backpack) at most three levels deep; a packed one can be packed whole.</item>
/// <item>What spoils keeps spoiling while packed: it is aged when the container is next opened, by the time since it was last
/// aged, at the world's default temperature (a bag keeps the weather off it).</item>
/// <item>Merchants buy only empty containers (empty it first): a packed one is never sold with what it holds by accident.</item>
/// </list>
/// </summary>
[CreateAssetMenu(fileName = "Container", menuName = "SimpleMovements/Items/Container (Bag, Pouch, Quiver)", order = 8)]
public class ContainerSO : ItemSO, IRuntimeItem
{
    [Header("Container")]
    [Tooltip("How many stacks it holds (each stack up to the packed item's own Stack Max).")]
    [SerializeField, Range(1, ContainerLimits.MaxEntries)] private int slots = 8;
    [Tooltip("Most weight it carries, in the unit of the items' Weight (0 = no limit beyond its room). Take it from the real " +
             "thing you model (a maker's rated load): no figure is built in.")]
    [SerializeField, Min(0f)] private float maxLoad;
    [Tooltip("Most items it holds in all, every unit counted (0 = only its room limits it): a quiver that takes a sheaf of 24 arrows.")]
    [SerializeField, Min(0)] private int maxItems;
    [Tooltip("Largest item it takes, in grid cells (width x height; an item that fits when turned fits). 0 x 0 = any size. A belt " +
             "pouch takes 1x1 things, a quiver 1x3 arrows and bolts.")]
    [SerializeField] private Vector2Int largestItem = Vector2Int.zero;
    [Tooltip("The kinds of items it takes (a quiver: Ammunition; a herb pouch: Materials and Food).")]
    [SerializeField] private ContainerKinds holds = ContainerKinds.Everything;
    [Tooltip("Other containers may go in it (a pouch in a backpack): never more than three levels deep.")]
    [SerializeField] private bool takesContainers = true;
    [Tooltip("Carried = in the bag or the hotbar; Back = also worn in the Back equipment slot (a backpack, a quiver), where it takes " +
             "no room in the bag (the equipment panel needs a Back slot: the Inventory UI Builder adds one). A worn container gives no " +
             "stats: it holds what is packed in it.")]
    [SerializeField] private ContainerWear worn = ContainerWear.Carried;

    // A packed container (made by ContainerItems): never saved with an asset, never copied by Instantiate.
    [System.NonSerialized] private string runtimeId;
    [System.NonSerialized] private ContainerContents contents;
    [System.NonSerialized] private ContainerSO emptyItem;
    [System.NonSerialized] private int levels = 1;
    // The packed containers inside this one: held here so the runtime items they are stay alive while this one is.
    [System.NonSerialized] private List<ContainerSO> inside;

    public ContainerSO()
    {
        itemType = ItemType.Container;
        stackMax = 1;
    }

    public int Slots => Mathf.Clamp(slots, 1, ContainerLimits.MaxEntries);
    public float MaxLoad => Mathf.Max(0f, maxLoad);
    public int MaxItems => Mathf.Clamp(maxItems, 0, ContainerLimits.MaxCount);
    public Vector2Int LargestItem => new Vector2Int(Mathf.Max(0, largestItem.x), Mathf.Max(0, largestItem.y));
    public ContainerKinds Holds => holds;
    public bool TakesContainers => takesContainers;
    public ContainerWear Worn => worn;
    public bool WornOnBack => worn == ContainerWear.Back;

    /// <summary>The id of a packed container ("box:" and a hash), null for the empty asset (the Item Database names it).</summary>
    public string RuntimeId => string.IsNullOrEmpty(runtimeId) ? null : runtimeId;

    /// <summary>Does it hold anything?</summary>
    public bool IsPacked => contents != null && !contents.IsEmpty;

    /// <summary>What it holds (null when empty). Shared: copy it before changing anything (<see cref="ContainerContents.Copy"/>).</summary>
    public ContainerContents Contents => IsPacked ? contents : null;

    /// <summary>The empty container this one is (the asset itself when it is empty).</summary>
    public ContainerSO EmptyItem => emptyItem != null ? emptyItem : this;

    /// <summary>Container levels it is with what it holds: 1 empty or flat, 2 with a container in it, and so on.</summary>
    public int Levels => IsPacked ? Mathf.Max(1, levels) : 1;

    /// <summary>The rules every packing into it follows.</summary>
    public ContainerRules Rules
    {
        get
        {
            ContainerSO e = EmptyItem;
            return new ContainerRules
            {
                Slots = e.Slots,
                MaxLoadMg = ContainerItems.ToMicro(e.MaxLoad),
                MaxUnits = e.MaxItems,
                MaxItemWidth = e.LargestItem.x,
                MaxItemHeight = e.LargestItem.y,
                Kinds = e.holds,
                MaxLevels = e.takesContainers ? ContainerLimits.MaxLevels : 1,
            };
        }
    }

    public override bool ShowsDurability => false;

    /// <summary>
    /// Makes this copy of <paramref name="empty"/> the container holding <paramref name="packed"/> (<see cref="ContainerItems"/> only):
    /// its weight is the empty container's plus the contents', it never stacks, and merchants do not buy it.
    /// </summary>
    internal void BecomePacked(ContainerSO empty, string id, ContainerContents packed, int depth, List<ContainerSO> containersInside)
    {
        emptyItem = empty;
        runtimeId = id;
        contents = packed;
        levels = Mathf.Max(1, depth);
        inside = containersInside;
        weight = empty.Weight + (float)(packed.ContentsMg / 1_000_000.0);
        canBeSold = false;
        stackMax = 1;
        name = empty.Name;
        ((Object)this).name = ((Object)empty).name + " (packed)";
    }

    public override void AppendTooltip(List<string> lines)
    {
        ContainerSO e = EmptyItem;
        string room = $"Holds {e.Slots} stack{(e.Slots == 1 ? "" : "s")}";
        if (e.MaxItems > 0)
            room += $", {e.MaxItems} item{(e.MaxItems == 1 ? "" : "s")} in all";
        if (e.MaxLoad > 0f)
            room += $", up to {e.MaxLoad:0.##} weight";
        lines.Add(room);
        if (e.holds != ContainerKinds.Everything)
            lines.Add("Takes: " + ContainerItems.KindsText(e.holds));
        Vector2Int big = e.LargestItem;
        if (big.x > 0 && big.y > 0)
            lines.Add($"Items up to {big.x}x{big.y}");
        if (!e.takesContainers)
            lines.Add("Takes no other containers");
        if (e.WornOnBack)
            lines.Add("Worn on the back");
        if (!IsPacked)
        {
            lines.Add("Empty");
        }
        else
        {
            lines.Add($"Holds {contents.UnitCount} item{(contents.UnitCount == 1 ? "" : "s")} in {contents.Entries.Count} stack{(contents.Entries.Count == 1 ? "" : "s")} ({contents.ContentsMg / 1_000_000.0:0.##} weight)");
            int shown = 0;
            foreach (ContainerEntry entry in contents.Entries)
            {
                if (shown == 6)
                {
                    lines.Add($"  ...and {contents.Entries.Count - shown} more");
                    break;
                }
                lines.Add($"  {ContainerItems.NameOf(entry.ItemId)} x{entry.Count}");
                shown++;
            }
        }
        lines.Add("Right-click to open it. Drop items on it to pack them.");
        base.AppendTooltip(lines);
    }

    public override void ValidateItem(List<string> errors, List<string> warnings)
    {
        base.ValidateItem(errors, warnings);
        if (holds == ContainerKinds.None)
            errors.Add("Holds is empty: nothing can be packed in it.");
        if (largestItem.x > 0 != largestItem.y > 0)
            warnings.Add("Largest Item has one side 0: both sides are needed for a size limit (0 x 0 = any size).");
    }

    protected override void OnValidate()
    {
        base.OnValidate();
        itemType = ItemType.Container;
        stackMax = 1; // one stack of containers would share one content
        slots = Mathf.Clamp(slots, 1, ContainerLimits.MaxEntries);
        if (maxLoad < 0f) maxLoad = 0f;
        maxItems = Mathf.Clamp(maxItems, 0, ContainerLimits.MaxCount);
        largestItem = new Vector2Int(Mathf.Clamp(largestItem.x, 0, 10), Mathf.Clamp(largestItem.y, 0, 10));
    }
}
