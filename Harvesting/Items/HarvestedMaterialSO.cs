using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A piece harvested from a creature: a claw, a fang, a horn, a bone, a tendon, scales, feathers, a gland, a plain hide...
/// Every copy keeps its own quality and marks (in its copy's durability list, like a potion's strength): a stack of
/// claws remembers which are pristine and which cracked - in the fight or while being worked loose - and merchants pay
/// for each by its quality. Pieces with alchemy substances go into alchemy vessels.
/// <para>Made at runtime for every material of every creature (<see cref="HarvestItems"/>), or as an asset (Tools ▸
/// SimpleMovements ▸ Harvesting ▸ Create Items) to give it its own icon, model and price.</para>
/// </summary>
[CreateAssetMenu(fileName = "Harvested Material", menuName = "SimpleMovements/Harvesting/Harvested Material", order = 2)]
public class HarvestedMaterialSO : MaterialSO, IHarvestedItem, IHarvestedTreatment, IItemInstanceTooltip, IItemInstanceValue, IItemTimeAging, IItemPlayAging, IRuntimeItem, IAlchemyIngredient
{
    [Header("Harvesting")]
    [Tooltip("The creature it comes from (an anatomy id of the Harvest Database: bear, wolf...).")]
    [SerializeField] private string anatomyId = "";
    [Tooltip("The material of that creature it is (claws, fangs, femur...).")]
    [SerializeField] private string materialId = "";
    [Tooltip("Only for a piece that has been kept (salted, smoked, dried, pickled, cooked, embalmed): the id of that treatment in the " +
             "Harvest Settings. Its shelf life, price and weight follow it. Empty for a fresh piece.")]
    [SerializeField] private string treatmentId = "";

    [System.NonSerialized] private string runtimeId;
    [System.NonSerialized] private AlchemyIngredientProfile alchemy;

    public string AnatomyId => anatomyId;
    public string MaterialId => materialId;
    public string TreatmentId => treatmentId ?? "";

    /// <summary>Real seconds went by while this stack was away from the rules (a saved character logged out): ages its pieces.</summary>
    public bool AgeAway(IList<int> values, int count, double awaySeconds) => HarvestAging.AgeAway(this, values, count, awaySeconds);
    public bool AgesInPlay => HarvestAging.Spoils(this);
    public bool AgeInPlay(IList<int> values, int count, double seconds) => HarvestAging.AgeInPlay(this, values, count, seconds);

    /// <summary>The id of an item made at runtime ("harvest:bear/claws"); null for an asset (the Item Database names it).</summary>
    public string RuntimeId => runtimeId;

    public string AlchemyId => ((Object)this).name;
    public string AlchemyName => Name;
    public AlchemyIngredientProfile AlchemyProfile =>
        alchemy ??= HarvestedItemInfo.AlchemyProfile(HarvestedItemInfo.Material(this, out _)) ?? new AlchemyIngredientProfile();

    public override bool ShowsDurability => false;

    public HarvestedMaterialSO()
    {
        stackMax = 20;
        maxDurability = 1;
        durability = 1;
        durabilityReductionPerUse = 0;
        shouldBeDestroyedOn0UsesLeft = false;
    }

    /// <summary>
    /// Fills the item from a creature's material (name, description, kind, price, weight, icon, model); for a piece kept with
    /// <paramref name="treatment"/> its name, price and weight are the treatment's ("Dried tendon").
    /// </summary>
    public void Setup(HarvestAnatomyData a, HarvestMaterial m, Sprite itemIcon, GameObject model, string id = null, HarvestTreatment treatment = null)
    {
        anatomyId = a != null ? a.id : "";
        materialId = m != null ? m.id : "";
        treatmentId = treatment != null ? treatment.id : "";
        runtimeId = id;
        alchemy = null;
        if (m == null)
            return;
        name = HarvestedItemInfo.TreatedName(m, treatment);
        description = HarvestedItemInfo.TreatedDescription(a, m, treatment);
        SetMaterial(HarvestedItemInfo.MaterialKindOf(m.kind), m.tier);
        price = Mathf.Max(0.01f, m.value * (treatment != null ? treatment.value : 1f)); // never exactly 0: a discovery can raise it
        weight = m.weight * (treatment != null ? treatment.weight : 1f);
        stackMax = m.kind == HarvestMaterialKind.Hide && !m.countable ? 1 : m.countable ? 20 : 30;
        if (itemIcon != null) icon = itemIcon;
        if (model != null) prefab = model;
        SetGridSize(m.kind == HarvestMaterialKind.Hide && !m.countable ? new Vector2Int(2, 2) : m.Shape == "longbone" || m.Shape == "antler" || m.Shape == "horn" ? new Vector2Int(1, 2) : Vector2Int.one);
    }

    public float InstanceValueFactor(InventoryItem stack, int fromTop = 0) => HarvestedItemInfo.ValueFactor(stack, fromTop);

    public void AppendInstanceTooltip(InventoryItem item, List<string> lines) => HarvestedItemInfo.InstanceTooltip(item, lines);

    public override void AppendTooltip(List<string> lines)
    {
        base.AppendTooltip(lines);
        HarvestedItemInfo.ItemTooltip(this, lines);
    }

    public override void ValidateItem(List<string> errors, List<string> warnings)
    {
        base.ValidateItem(errors, warnings);
        if (string.IsNullOrWhiteSpace(anatomyId) || string.IsNullOrWhiteSpace(materialId))
            warnings.Add("It names no creature material (Anatomy Id, Material Id): its pieces show no origin.");
        else if (HarvestedItemInfo.Material(this, out _) == null)
            warnings.Add($"The Harvest Database has no material '{materialId}' on a creature '{anatomyId}'.");
    }
}
