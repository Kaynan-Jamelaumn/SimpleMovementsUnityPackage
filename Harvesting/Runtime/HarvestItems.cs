using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The items harvesting gives: for each material of each creature, the item bound to it in the Harvest Database, else an
/// item made at runtime - a <see cref="HarvestedFoodSO"/> for what can be eaten, a <see cref="HarvestedMaterialSO"/> for
/// the rest - named "harvest:creature/material", so every machine makes the same item from the same id (saves, the
/// network and other players' inventories name it by that id). Hides with a tannery hide become worked hide pieces of
/// the crafting system (<see cref="HarvestHides"/>).
/// </summary>
public static class HarvestItems
{
    /// <summary>Prefix of the ids of harvested items made at runtime.</summary>
    public const string IdPrefix = "harvest:";

    private static readonly Dictionary<string, ItemSO> made = new Dictionary<string, ItemSO>(StringComparer.OrdinalIgnoreCase);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => made.Clear();

    /// <summary>
    /// Forgets the items made so far (made again on demand from the creatures as they are then); outside Play Mode they
    /// are destroyed. For tests and tools that change the creatures between uses.
    /// </summary>
    public static void ClearCaches()
    {
        if (!Application.isPlaying)
            foreach (ItemSO i in made.Values)
                if (i != null) UnityEngine.Object.DestroyImmediate(i);
        made.Clear();
    }

    private static readonly Source source = new Source();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterSource() => ItemDatabase.AddSource(source);

    private sealed class Source : IRuntimeItemSource
    {
        public bool Owns(string id) => IsHarvestId(id);
        public ItemSO Find(string id) => Resolve(id);
        // Every machine makes the item from the id and its own Harvest Database.
        public string Export(string id) => null;
        public ItemSO Import(string id, string definition) => Resolve(id);
    }

    public static bool IsHarvestId(string id) => !string.IsNullOrEmpty(id) && id.StartsWith(IdPrefix, StringComparison.Ordinal);

    public static string IdOf(string anatomy, string material) => IdPrefix + anatomy + "/" + material;

    /// <summary>
    /// The id of a piece kept with a treatment ("harvest:deer/haunch~salted"): its own item, so kept and fresh pieces never share a
    /// stack. The plain id for no treatment.
    /// </summary>
    public static string IdOf(string anatomy, string material, string treatment) =>
        HarvestPreservation.TreatedId(IdOf(anatomy, material), treatment);

    /// <summary>
    /// The item of a runtime id ("harvest:bear/claws", "harvest:deer/haunch~salted"), or null when the database has no such
    /// material (or no such treatment, or the treatment does not work on it).
    /// </summary>
    public static ItemSO Resolve(string id)
    {
        if (!IsHarvestId(id))
            return null;
        string rest = HarvestPreservation.SplitTreatment(id.Substring(IdPrefix.Length), out string treatmentId);
        int slash = rest.IndexOf('/');
        if (slash <= 0)
            return null;
        HarvestAnatomyData a = HarvestDatabase.Instance.Anatomy(rest.Substring(0, slash));
        HarvestMaterial m = a?.Material(rest.Substring(slash + 1));
        if (m == null)
            return null;
        if (treatmentId.Length == 0)
            return Made(a, m, null);
        HarvestTreatment t = HarvestDatabase.Instance.Settings.Treatment(treatmentId);
        return t != null && m.spoilMinutes > 0f && t.Applies(m.kind) ? Made(a, m, t) : null;
    }

    /// <summary>
    /// The piece <paramref name="fresh"/> becomes when kept with the treatment <paramref name="treatmentId"/>: the same material,
    /// as its own item. Null when <paramref name="fresh"/> is not a harvested piece, does not spoil, or the treatment does not
    /// work on it.
    /// </summary>
    public static ItemSO Treated(ItemSO fresh, string treatmentId)
    {
        if (!(fresh is IHarvestedItem h) || string.IsNullOrEmpty(treatmentId))
            return null;
        return Resolve(IdOf(h.AnatomyId, h.MaterialId, treatmentId));
    }

    /// <summary>
    /// The item given for <paramref name="m"/> of <paramref name="a"/>: the Harvest Database's asset for it, else the item
    /// made at runtime.
    /// </summary>
    public static ItemSO ItemFor(HarvestAnatomyData a, HarvestMaterial m)
    {
        if (a == null || m == null)
            return null;
        ItemSO bound = HarvestDatabase.Instance.BoundItem(a.id, m.id);
        return bound != null ? bound : Made(a, m, null);
    }

    private static ItemSO Made(HarvestAnatomyData a, HarvestMaterial m, HarvestTreatment t)
    {
        string id = IdOf(a.id, m.id, t != null ? t.id : null);
        if (made.TryGetValue(id, out ItemSO cached) && cached != null)
            return cached;
        // A kept piece looks like the fresh one (its asset's icon and model when the material has one), named and priced by its treatment.
        Sprite icon;
        GameObject template;
        if (t == null)
        {
            icon = HarvestArt.Icon(a, m);
            template = HarvestArt.Template(a, m);
        }
        else
        {
            ItemSO fresh = ItemFor(a, m);
            icon = fresh != null && fresh.Icon != null ? fresh.Icon : HarvestArt.Icon(a, m);
            template = fresh != null && fresh.Prefab != null ? fresh.Prefab : HarvestArt.Template(a, m);
        }
        ItemSO item;
        // A treatment that leaves nothing to eat (embalming) makes a material, not food.
        if (m.IsFood && (t == null || t.food > 0f))
        {
            var food = ScriptableObject.CreateInstance<HarvestedFoodSO>();
            food.Setup(a, m, icon, template, id, t);
            item = food;
        }
        else
        {
            var mat = ScriptableObject.CreateInstance<HarvestedMaterialSO>();
            mat.Setup(a, m, icon, template, id, t);
            item = mat;
        }
        item.hideFlags = HideFlags.DontSave;
        ((UnityEngine.Object)item).name = t == null ? $"{a.id}_{m.id}" : $"{a.id}_{m.id}~{t.id}";
        made[id] = item;
        return item;
    }

    /// <summary>The id of the treatment a harvested item was kept with ("salted"), or an empty string for a fresh piece.</summary>
    public static string TreatmentOf(ItemSO item) => item is IHarvestedTreatment t ? t.TreatmentId ?? "" : "";

    /// <summary>Does <paramref name="item"/> keep a value per copy (its quality and marks)?</summary>
    public static bool KeepsQuality(ItemSO item) => item is IHarvestedItem;

    /// <summary>The values of <paramref name="count"/> copies of a piece (one per copy), for an item that keeps them; else null.</summary>
    public static List<int> Codes(ItemSO item, int count, double quality, HarvestMarks marks)
    {
        if (!KeepsQuality(item) || count <= 0)
            return null;
        int code = HarvestItemCode.Encode(quality, marks);
        var list = new List<int>(count);
        for (int i = 0; i < count; i++) list.Add(code);
        return list;
    }

    /// <summary>
    /// The values of <paramref name="count"/> copies of a piece taken from a carcass whose material was <paramref name="freshness"/>
    /// fresh. A piece that spoils gets an aged value (it goes on spoiling in the bag, a chest or on the ground, and a reader sees the
    /// quality it was harvested with); one that does not, or any piece when the settings keep spoiling to the carcass, a plain one.
    /// </summary>
    public static List<int> Codes(ItemSO item, int count, double quality, HarvestMarks marks, double freshness)
    {
        if (!KeepsQuality(item) || count <= 0)
            return null;
        if (!HarvestAging.Spoils(item))
            return Codes(item, count, quality, marks);
        int code = HarvestFreshness.CodeForHarvested(quality, marks, freshness);
        var list = new List<int>(count);
        for (int i = 0; i < count; i++) list.Add(code);
        return list;
    }
}
