using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Makes harvested pieces spoil once they are off the carcass: in the bag, in a chest - open or closed - and on the ground.
/// Made by itself when the game starts (nothing to place); it only does anything where the rules run (offline, the server), and
/// only while <see cref="HarvestSettings.spoilInInventory"/> is on.
/// <para>Every <see cref="HarvestSettings.agingPassSeconds"/> it ages each stack of harvested pieces by the real time that
/// went by, scaled by the weather where the stack is (twice as fast for every Doubling Degrees above 20 °C, not at all below
/// freezing) and by the place it is kept (a Preserving Storage can slow it or stop it), and by what the piece is (its material's
/// Spoil Minutes, the settings' shelf-life scale, the treatment that kept it: <see cref="HarvestFreshness.LifeMinutes"/>).
/// A stack is a list of one value per piece and each piece ages by itself; the values are changed in place, so everything that
/// already shows or reads them - tooltips, prices, what eating does - sees the piece turn. The owner of a bag is sent the new
/// values by the inventory's own slow poll; nothing new goes over the network.</para>
/// <para>What it does not do: it does not age what is not in play (a character that is logged out is caught up when it comes
/// back: <see cref="IItemTimeAging"/>), and it never removes a spoiled piece - it stays, worth next to nothing and bad to eat,
/// until the player throws it away.</para>
/// </summary>
public class HarvestFreshnessService : MonoBehaviour
{
    /// <summary>Longest stretch (real seconds) one pass accounts for: a debugger stopped on a breakpoint or a frozen window does not rot everything.</summary>
    public const double MaxPassSeconds = 600.0;

    private static HarvestFreshnessService instance;

    private double nextPassAt, lastPassAt = -1.0;
    private readonly List<InventoryItem> scratch = new List<InventoryItem>();
    private readonly HashSet<Storage> inWindows = new HashSet<Storage>();

    /// <summary>What the last pass did (pieces looked at and changed, newly turning, newly spoiled).</summary>
    public static HarvestAgeResult Last { get; private set; }

    /// <summary>Raised after a pass that changed something.</summary>
    public static event Action<HarvestAgeResult> Passed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        Passed = null;
        Last = default;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap() => Ensure();

    /// <summary>Makes sure the service exists (it does by itself; a script that needs it sooner may call this).</summary>
    public static void Ensure()
    {
        if (instance != null || !Application.isPlaying)
            return;
        var go = new GameObject("[Harvest Freshness]");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<HarvestFreshnessService>();
    }

    /// <summary>Where the rules run (offline, or the server).</summary>
    public static bool RulesHere => !GameNet.NetAuthority.IsNetworked || GameNet.NetAuthority.IsServer;

    /// <summary>
    /// Ages everything in play by <paramref name="minutes"/> of real time at once, as if that time had passed: for a system that
    /// skips time (sleeping through the night, a long journey). Where the rules run only; returns what it did.
    /// </summary>
    public static HarvestAgeResult Advance(double minutes)
    {
        HarvestSettings s = HarvestDatabase.Instance.Settings;
        if (!RulesHere || !s.spoilInInventory || minutes <= 0.0 || double.IsNaN(minutes) || !Application.isPlaying)
            return default;
        Ensure();
        return instance != null ? instance.RunPass(s, Math.Min(minutes * 60.0, 30.0 * 24.0 * 3600.0)) : default;
    }

    private void Update()
    {
        HarvestSettings s = HarvestDatabase.Instance.Settings;
        double now = Time.unscaledTimeAsDouble;
        if (lastPassAt < 0.0)
        {
            lastPassAt = now;
            nextPassAt = now + s.agingPassSeconds;
            return;
        }
        if (now < nextPassAt)
            return;
        double elapsed = Math.Min(now - lastPassAt, MaxPassSeconds);
        lastPassAt = now;
        nextPassAt = now + Math.Max(5.0, s.agingPassSeconds);
        if (!s.spoilInInventory || !RulesHere)
            return;
        RunPass(s, elapsed);
    }

    // ------------------------------------------------------------------ one pass
    private HarvestAgeResult RunPass(HarvestSettings s, double elapsedSeconds)
    {
        long pass = HarvestFreshness.PassIndex(HarvestAging.UnixSeconds(), s.agingPassSeconds);
        double minutes = elapsedSeconds / 60.0;
        var total = new HarvestAgeResult();
        inWindows.Clear();

        // Bags (and the window of the chest a player has open: its contents are those items until it closes).
        IReadOnlyList<InventoryManager> inventories = InventoryManager.All;
        for (int i = 0; i < inventories.Count; i++)
        {
            InventoryManager inv = inventories[i];
            if (inv == null || !inv.IsAuthoritative)
                continue;
            scratch.Clear();
            inv.CollectHeldStacks(scratch);
            total.Add(AgeStacks(s, scratch, minutes, HarvestAging.TemperatureAt(inv.HolderPosition), 1.0, pass));
            scratch.Clear();
            if (inv.CollectOpenStorageStacks(scratch, out Storage open) && open != null)
            {
                inWindows.Add(open);
                total.Add(AgeStacks(s, scratch, minutes, HarvestAging.TemperatureAt(open.transform.position), SpoilFactorOf(open), pass));
            }
        }
        scratch.Clear();

        // Chests nobody has open: the list of stored stacks is the truth. A Preserving Storage then does its work.
        IReadOnlyList<Storage> storages = Storage.All;
        for (int i = 0; i < storages.Count; i++)
        {
            Storage st = storages[i];
            if (st == null || st.items == null || st.User != null || st.Settling || inWindows.Contains(st))
                continue;
            PreservingStorage keeper = st.GetComponent<PreservingStorage>();
            double effective = HarvestFreshness.EffectiveMinutes(s, minutes, HarvestAging.TemperatureAt(st.transform.position), keeper != null ? keeper.SpoilFactor : 1.0);
            if (effective > 0.0)
                for (int k = 0; k < st.items.Count; k++)
                {
                    StorageItem si = st.items[k];
                    if (si == null || si.currentStack <= 0 || !HarvestAging.Perishes(si.itemScriptableObject))
                        continue;
                    si.durabilities = si.durabilities ?? new List<int>();
                    total.Add(HarvestAging.Age(si.itemScriptableObject, si.durabilities, si.currentStack, effective, pass));
                }
            if (keeper != null)
                keeper.Process(s, minutes);
        }
        inWindows.Clear();

        // Pieces lying on the ground.
        ItemPickable[] lying = UnityVersionCompat.FindObjectsByType<ItemPickable>(FindObjectsInactive.Exclude);
        for (int i = 0; i < lying.Length; i++)
        {
            ItemPickable p = lying[i];
            if (p == null || p.Taken || !HarvestAging.Perishes(p.itemScriptableObject))
                continue;
            double effective = HarvestFreshness.EffectiveMinutes(s, minutes, HarvestAging.TemperatureAt(p.transform.position), 1.0);
            if (effective <= 0.0)
                continue;
            if (p.DurabilityList == null)
                p.DurabilityList = new List<int>();
            total.Add(HarvestAging.Age(p.itemScriptableObject, p.DurabilityList, Mathf.Max(1, p.quantity), effective, pass));
        }

        Last = total;
        if (total.changed > 0 || total.upgraded > 0)
            Passed?.Invoke(total);
        return total;
    }

    private static HarvestAgeResult AgeStacks(HarvestSettings s, List<InventoryItem> stacks, double minutes, float temperature, double container, long pass)
    {
        var total = new HarvestAgeResult();
        double effective = HarvestFreshness.EffectiveMinutes(s, minutes, temperature, container);
        if (effective <= 0.0)
            return total;
        for (int i = 0; i < stacks.Count; i++)
        {
            InventoryItem it = stacks[i];
            if (it == null || !HarvestAging.Perishes(it.itemScriptableObject))
                continue;
            if (it.DurabilityList == null)
                it.DurabilityList = new List<int>();
            total.Add(HarvestAging.Age(it.itemScriptableObject, it.DurabilityList, it.stackCurrent, effective, pass));
        }
        return total;
    }

    private static double SpoilFactorOf(Storage storage)
    {
        PreservingStorage keeper = storage != null ? storage.GetComponent<PreservingStorage>() : null;
        return keeper != null ? keeper.SpoilFactor : 1.0;
    }
}
