using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A weapon with jewels fixed on it (on its pommel, its guard): a copy of the weapon as it was - its damage, its handling, its
/// model - that adds each jewel's effects when wielded (<see cref="SetGearParts"/>). A runtime item ("set:" and the hash of its
/// definition, see <see cref="CraftSetGearItems"/>): never an asset.
/// </summary>
public class SetWeaponSO : WeaponSO, IRuntimeItem, ISetGear
{
    [System.NonSerialized] private SetGearParts parts;

    public SetGearParts Parts => parts;
    public string RuntimeId => parts != null ? parts.Id : "";

    /// <summary>Becomes the set gear <paramref name="p"/> describes (its fields are already the gear's, copied).</summary>
    public void Become(SetGearParts p)
    {
        parts = p;
        string display = p.Name;
        ((Object)this).name = display;
        name = display;
        weight = p.Weight;
        price = p.Price;
        stackMax = 1;
    }

    public override void CollectEquipEffects(List<EquipmentEffect> into)
    {
        base.CollectEquipEffects(into);
        parts?.CollectJewelEffects(into);
    }

    public override void AppendTooltip(List<string> lines)
    {
        if (parts != null) parts.AppendTooltip(lines, base.AppendTooltip);
        else base.AppendTooltip(lines);
    }
}
