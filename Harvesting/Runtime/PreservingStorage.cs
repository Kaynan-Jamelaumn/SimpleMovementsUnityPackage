using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Turns a <see cref="Storage"/> (a chest, a crate, a barrel) into a place that keeps food: a salting barrel, a smokehouse, a
/// drying rack, a brine crock, a cooking pot, an alchemist's vat - or just a cold cellar or ice box that slows spoiling. It is
/// how a player preserves what they harvested: put the pieces in, come back later, take the kept ones out.
/// <list type="bullet">
/// <item>With a <b>Treatment</b> it keeps the fresh pieces that treatment works on (Harvest Settings ▸ Treatments: what each
/// works on, how much longer the piece keeps, what it costs in quality, how it changes the price, weight and food). A run takes
/// <b>Process Minutes</b> of the treatment (real time) and treats up to <b>Batch Size</b> pieces; a piece that is already too far
/// gone, or has spoiled, cannot be saved and stays as it is. A kept piece is its own item ("Salted deer haunch"), so kept and
/// fresh pieces never share a stack, and it spoils that many times slower from then on.</item>
/// <item>With a <b>Spoil Factor</b> below 1 whatever is inside spoils that much slower than in the open air (0.2 for a cold
/// cellar, 0 for a freezer: nothing spoils).</item>
/// </list>
/// It works where the rules run (offline, the server) by the <see cref="HarvestFreshnessService"/>, only while nobody has the
/// chest open, and uses the chest's own slots: a piece kept in place takes no room, one that has to be moved needs a free slot
/// (leave one) or a kept stack of its own kind with room. No setup beyond adding it: Tools ▸ SimpleMovements ▸ Harvesting ▸
/// Preserving Storage, or add it to any chest in the Inspector.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Storage))]
[AddComponentMenu("SimpleMovements/Harvesting/Preserving Storage")]
public class PreservingStorage : MonoBehaviour
{
    [Tooltip("The way it keeps what is inside: the id of a treatment of the Harvest Settings - salted (a salting barrel), smoked (a " +
             "smokehouse), dried (a drying rack), pickled (a brine crock), cooked (a cooking pot or stove), embalmed (an alchemist's vat). " +
             "Empty: it keeps nothing, it only slows the spoiling (a cold cellar).")]
    [SerializeField] private string treatment = "salted";

    [Tooltip("How fast what is inside spoils against the open air: 1 = as fast, 0.2 = a cold cellar, 0 = not at all (frozen).")]
    [SerializeField, Range(0f, 1f)] private float spoilFactor = 1f;

    [Tooltip("How many pieces one run treats (a run takes the treatment's Process Minutes).")]
    [SerializeField, Min(1)] private int batchSize = 8;

    [Tooltip("How fast it works against the treatment's Process Minutes: 2 = twice as fast (a big smokehouse), 0.5 = half as fast.")]
    [SerializeField, Min(0.1f)] private float speed = 1f;

    [NonSerialized] private Storage storage;
    [NonSerialized] private double carry;
    [NonSerialized] private int earned;

    /// <summary>The treatment's id ("salted"); empty when this place only slows spoiling.</summary>
    public string Treatment => treatment ?? "";

    /// <summary>How fast what is inside spoils against the open air (1 = as fast).</summary>
    public double SpoilFactor => Mathf.Clamp01(spoilFactor);

    /// <summary>Pieces one run treats.</summary>
    public int BatchSize => Mathf.Max(1, batchSize);

    /// <summary>The chest this place is.</summary>
    public Storage Storage => storage != null ? storage : (storage = GetComponent<Storage>());

    /// <summary>Sets it up from code (a script that builds a barrel).</summary>
    public void Configure(string treatmentId, float spoil = 1f, int batch = 8, float workSpeed = 1f)
    {
        treatment = treatmentId ?? "";
        spoilFactor = Mathf.Clamp01(spoil);
        batchSize = Mathf.Max(1, batch);
        speed = Mathf.Max(0.1f, workSpeed);
        carry = 0.0;
        earned = 0;
    }

    /// <summary>The treatment of this place in <paramref name="s"/>, or null (none named, or the settings do not have it).</summary>
    public HarvestTreatment TreatmentIn(HarvestSettings s) => s != null && !string.IsNullOrWhiteSpace(treatment) ? s.Treatment(treatment) : null;

    /// <summary>
    /// Works for <paramref name="minutes"/> of real time (where the rules run, the chest closed): treats the pieces the work
    /// earned, in slot order, the piece used next first. Returns how many pieces were treated.
    /// </summary>
    public int Process(HarvestSettings s, double minutes)
    {
        Storage st = Storage;
        HarvestTreatment t = TreatmentIn(s);
        if (st == null || t == null || st.items == null || minutes <= 0.0 || double.IsNaN(minutes))
            return 0;
        int treatable = 0;
        for (int i = 0; i < st.items.Count; i++)
            treatable += TreatableIn(st.items[i], t, out _);
        earned = Mathf.Min(earned, treatable); // pieces that were earned and are no longer here are not owed

        // The work done in this stretch: a run at a time, so a long stretch (a sleep) earns every run it spans.
        double left = minutes * Mathf.Max(0.1f, speed);
        double run = Math.Max(1.0, t.processMinutes);
        for (int guard = 0; left > 1e-9 && guard < 400; guard++)
        {
            double step = Math.Min(left, run);
            int more = HarvestPreservation.PiecesToTreat(ref carry, treatable - earned, step, t.processMinutes, BatchSize);
            earned += more;
            left -= step;
            if (treatable - earned <= 0)
            {
                carry = 0.0;
                break;
            }
        }
        if (earned <= 0)
            return 0;

        int done = 0;
        for (int i = 0; i < st.items.Count && earned > 0; i++)
            done += TreatSlot(st, i, t);
        return done;
    }

    // ------------------------------------------------------------------ the chest's slots
    /// <summary>How many pieces of a stored stack this treatment can keep (0: not a fresh piece it works on).</summary>
    private static int TreatableIn(StorageItem si, HarvestTreatment t, out HarvestMaterial material)
    {
        material = null;
        if (si == null || si.itemScriptableObject == null || si.currentStack <= 0)
            return 0;
        ItemSO item = si.itemScriptableObject;
        if (!HarvestAging.Describe(item, out material, out _) || HarvestItems.TreatmentOf(item).Length > 0)
            return 0; // not a harvested piece, or already kept
        if (material.spoilMinutes <= 0f || !t.Applies(material.kind))
            return 0;
        if (si.durabilities == null)
            si.durabilities = new List<int>();
        HarvestFreshness.Pad(si.durabilities, si.currentStack); // pieces with no value of their own count as fresh
        return HarvestPreservation.CountTreatable(si.durabilities, t, material);
    }

    private int TreatSlot(Storage st, int index, HarvestTreatment t)
    {
        StorageItem si = st.items[index];
        int can = TreatableIn(si, t, out HarvestMaterial m);
        if (can <= 0)
            return 0;
        ItemSO treated = HarvestItems.Treated(si.itemScriptableObject, t.id);
        if (treated == null)
            return 0;
        int take = Mathf.Min(can, earned);

        // Every piece of the stack is kept: the stack becomes the kept item where it lies (that needs no room).
        if (take == si.currentStack && can == si.durabilities.Count && can == si.currentStack)
        {
            for (int c = 0; c < si.durabilities.Count; c++)
                si.durabilities[c] = HarvestPreservation.Treat(t, si.durabilities[c]);
            si.itemScriptableObject = treated;
            earned -= take;
            return take;
        }

        // Some of them: moved, kept, into a stack of the kept item that has room, or a free slot.
        int moved = 0;
        while (take > 0)
        {
            StorageItem target = RoomFor(st, treated, index);
            if (target == null)
                break;
            bool empty = target.itemScriptableObject == null || target.currentStack <= 0;
            int room = empty ? Mathf.Max(1, treated.StackMax) : treated.StackMax - target.currentStack;
            var keptCodes = new List<int>();
            int got = HarvestPreservation.TakeTreatable(si.durabilities, t, m, Mathf.Min(take, room), keptCodes);
            if (got <= 0)
                break;
            si.currentStack -= got;
            if (empty)
            {
                target.itemScriptableObject = treated;
                target.currentStack = 0;
                target.durabilities = new List<int>();
                target.durability = 0f;
                target.loadedRounds = -1;
            }
            target.durabilities = target.durabilities ?? new List<int>();
            target.durabilities.AddRange(keptCodes);
            target.currentStack += got;
            moved += got;
            take -= got;
            earned -= got;
        }
        if (si.currentStack <= 0)
        {
            si.itemScriptableObject = null;
            si.currentStack = 0;
            si.durabilities = new List<int>();
            si.durability = 0f;
            si.loadedRounds = -1;
        }
        return moved;
    }

    /// <summary>A stored stack of <paramref name="item"/> with room, else an empty slot (only the slots the chest shows), else null.</summary>
    private static StorageItem RoomFor(Storage st, ItemSO item, int exceptIndex)
    {
        int shown = st.size > 0 ? Mathf.Min(st.size, st.items.Count) : st.items.Count;
        StorageItem free = null;
        for (int i = 0; i < shown; i++)
        {
            StorageItem s = st.items[i];
            if (s == null || i == exceptIndex)
                continue;
            if (s.itemScriptableObject == null || s.currentStack <= 0)
            {
                free = free ?? s;
                continue;
            }
            if (s.itemScriptableObject == item && s.currentStack < item.StackMax)
                return s;
        }
        return free;
    }
}
