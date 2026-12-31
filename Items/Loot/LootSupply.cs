using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Who makes the weapons and armour a drop table gives, while something can bring players' own work into the loot (the Black Market).
/// Without that every table gives what stands in it. Saved as a number: add new ones at the END.
/// </summary>
public enum LootMakers
{
    /// <summary>What the settings of the whole game say.</summary>
    AsInTheSettings,
    /// <summary>What stands in the table, always.</summary>
    ServerMade,
    /// <summary>A piece a player made when there is one, else what stands in the table.</summary>
    PlayersFirst,
    /// <summary>Every other one like Players First, the rest what stands in the table.</summary>
    HalfAndHalf,
    /// <summary>Only pieces players made. (A thing stops dropping by itself once players have sold a few of its kind: chests are handed over, not emptied.)</summary>
    OnlyPlayers,
}

/// <summary>What players make and loot can give. Saved as a number: add new ones at the END.</summary>
[Flags]
public enum GearGroups
{
    None = 0,
    Weapons = 1,
    Tools = 2,
    Armour = 4,
    Shields = 8,
    Jewellery = 16,
    All = Weapons | Tools | Armour | Shields | Jewellery,
}

/// <summary>One drop: what was rolled, how good its source is, and for whom.</summary>
public readonly struct LootDrop
{
    public readonly ItemDropTable table;
    public readonly int tier;
    /// <summary>What every chance of the table was multiplied by (the manager's Drop Chance; elites and bosses have better ones).</summary>
    public readonly float chance;
    /// <summary>The chest, the urn or the mob.</summary>
    public readonly GameObject source;
    /// <summary>Who opened, broke or killed it (a player, or something fighting for one).</summary>
    public readonly CombatEntity looter;
    /// <summary>Every table that was rolled this time: the table itself and those inside it that came up.</summary>
    public readonly IReadOnlyList<ItemDropTable> rolled;

    public LootDrop(ItemDropTable table, int tier, float chance, GameObject source, CombatEntity looter, IReadOnlyList<ItemDropTable> rolled = null)
    {
        this.rolled = rolled ?? new[] { table };
        this.table = table;
        this.tier = tier;
        this.chance = chance;
        this.source = source;
        this.looter = looter;
    }
}

/// <summary>
/// Something that may change what a drop table gave before it lies in the world: it can put other things in place of what was rolled,
/// take some out, add some. Installed in <see cref="ItemDropManager.Supplier"/> (the Black Market does it while it is on; you can write
/// your own). It is only asked where the game rules run, and only for drops somebody caused: chests, breakables and mobs - never for a
/// tree or a rock, a quest's reward or a roll in the inspector.
/// </summary>
public interface ILootSupplier
{
    /// <summary>
    /// Changes <paramref name="items"/>, what the table gave. A thing of the supplier's own names it in <see cref="ItemStack.from"/> and is
    /// one pickup (no more than its item's stack); put it before what the table gave, for a thing that cannot be put down may end the drop. When
    /// this throws, what the table gave is dropped unchanged: take back what you gave out.
    /// </summary>
    void Supply(in LootDrop drop, List<ItemStack> items);

    /// <summary>One of the supplier's own things could not be put into the world. Take it back; what is returned drops instead (default = nothing).</summary>
    ItemStack Returned(in ItemStack stack);
}
