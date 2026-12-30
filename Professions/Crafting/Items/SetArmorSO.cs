using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Armour or a shield with jewels fixed on it (a helmet's brow, a shield's boss, a belt's buckle): a copy of the piece as it
/// was - its defence, its slot, its model - that adds each jewel's effects when worn (<see cref="SetGearParts"/>). A runtime
/// item ("set:" and the hash of its definition, see <see cref="CraftSetGearItems"/>): never an asset.
/// </summary>
public class SetArmorSO : ArmorSO, IRuntimeItem, ISetGear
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
