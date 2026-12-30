using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A container (chest, crate) whose items are shown in the storage window next to the inventory. One player uses it
/// at a time (<see cref="User"/>): two windows on the same contents would let both players take the same items. In a
/// network session the contents live on the server; a client sees them in the window the server opens for it.
/// </summary>
public class Storage : MonoBehaviour
{
    public new string name;
    public int size;
    public List<StorageItem> items = new List<StorageItem>();

    [SerializeField] RandomSpawningItems itemsToSpawn;
    [SerializeField] bool spawnItems;

    private bool itemsSpawned;

    /// <summary>The inventory that has this storage open right now, or null.</summary>
    public InventoryManager User { get; private set; }

    /// <summary>
    /// Asked before a storage opens for an inventory (where the rules run: the real check; on a client: its prompt) - a
    /// refusal ("Not your room.") or null when it may. Null hook: anyone may (one at a time). Housing installs it for the
    /// chests of rented rooms and houses.
    /// </summary>
    public static System.Func<Storage, InventoryManager, string> AccessCheck;

    /// <summary>Raised where the rules run when a user closed a storage (its contents are back in <see cref="items"/>).</summary>
    public static event System.Action<Storage> AnyReleased;

    /// <summary>
    /// Server, persistence on (EFFECT AFTER ACK for chests, see ChestFence): a window of a storage was OPENED by an inventory (its contents are what it held when it was opened). Housing uses it to remember the
    /// chest's opened image and the inventory as it was.
    /// </summary>
    public static System.Action<Storage, InventoryManager> WindowOpened;

    /// <summary>
    /// Server, persistence on: a window was closed (its slots are written back into <see cref="items"/>); asked BEFORE <see cref="AnyReleased"/>. The arguments are the storage, the inventory that used it and the
    /// action that completes the release. True = the gate took over: the release is DEFERRED and the gate calls the action itself (after the character's commit is acknowledged, or when the move is undone).
    /// False = release now, as always. Null = always release now (persistence off).
    /// </summary>
    public static System.Func<Storage, InventoryManager, System.Action, bool> CloseGate;

    /// <summary>The window was closed but the chest's contents wait for the character's commit: nobody can open the chest meanwhile.</summary>
    public bool Settling { get; set; }

    private static readonly List<Storage> all = new List<Storage>();

    /// <summary>
    /// Every storage that exists in a loaded scene and is switched on. For rules that act on what chests hold as time passes
    /// (food spoiling in a chest, a salting barrel). Read-only; do not keep it across frames while storages come and go.
    /// </summary>
    public static IReadOnlyList<Storage> All => all;

    private void OnEnable()
    {
        if (!all.Contains(this))
            all.Add(this);
    }

    private void OnDisable() => all.Remove(this);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        AccessCheck = null;
        AnyReleased = null;
        WindowOpened = null;
        CloseGate = null;
        all.Clear();
    }

    /// <summary>The access hook's refusal for <paramref name="inventory"/>, or null.</summary>
    public string Denied(InventoryManager inventory)
    {
        System.Func<Storage, InventoryManager, string> check = AccessCheck;
        if (check == null) return null;
        try
        {
            return check(this, inventory);
        }
        catch (System.Exception e)
        {
            Debug.LogException(e, this);
            return "You cannot open this now.";
        }
    }

    void Start()
    {
        int itemsToAdd = size - items.Count;
        for (int i = 0; i < itemsToAdd; i++)
        {
            items.Add(new StorageItem(0, null));
        }

        // Random contents are rolled where the rules run (offline, the server): a client never uses its own copy.
        if (spawnItems && !itemsSpawned && GameNet.NetSpawn.ShouldSpawnHere && itemsToSpawn != null && itemsToSpawn.itemsToSpawn.Count > 0)
        {
            itemsSpawned = true;
            int count = Mathf.Min(Random.Range(itemsToSpawn.minCount, itemsToSpawn.maxCount + 1), items.Count);

            for (int i = 0; i < count; i++)
            {
                ItemSO itemToSpawn = itemsToSpawn.itemsToSpawn[Random.Range(0, itemsToSpawn.itemsToSpawn.Count)];
                if (itemToSpawn == null)
                    continue;

                items[i].itemScriptableObject = itemToSpawn;

                if (items[i].itemScriptableObject.StackMax > 1)
                {
                    int countToSpawn = Random.Range(1, items[i].itemScriptableObject.StackMax + 1);
                    items[i].currentStack = countToSpawn;
                }
                else
                {
                    items[i].currentStack = 1;
                }
            }
        }
    }

    /// <summary>Is the storage open in another inventory than <paramref name="inventory"/>?</summary>
    public bool IsUsedByOther(InventoryManager inventory)
    {
        if (Settling)
            return true; // its last window was closed, the deposits wait for the character's commit
        if (User == null)
            return false;
        if (User == inventory)
            return false;
        if (!User.IsStorageOpened || User.OpenedStorage != this)
        {
            User = null; // that inventory closed it (or is gone) without telling
            return false;
        }
        return true;
    }

    /// <summary>The storage is opened by <paramref name="inventory"/>.</summary>
    public void Claim(InventoryManager inventory)
    {
        User = inventory;
        System.Action<Storage, InventoryManager> opened = WindowOpened;
        if (opened != null)
        {
            try { opened(this, inventory); }
            catch (System.Exception e) { Debug.LogException(e, this); }
        }
    }

    /// <summary><paramref name="inventory"/> closed the storage.</summary>
    public void Release(InventoryManager inventory)
    {
        if (User != inventory)
            return;
        System.Func<Storage, InventoryManager, System.Action, bool> gate = CloseGate;
        if (gate != null)
        {
            bool deferred;
            try { deferred = gate(this, inventory, () => Finish(inventory)); }
            catch (System.Exception e)
            {
                Debug.LogException(e, this);
                deferred = false;
            }
            if (deferred)
                return;
        }
        Finish(inventory);
    }

    private void Finish(InventoryManager inventory)
    {
        if (User != inventory)
            return;
        Settling = false;
        User = null;
        AnyReleased?.Invoke(this);
    }

    /// <summary>A copy of a list of stored stacks (what a chest held at some moment).</summary>
    public static List<StorageItem> Copy(List<StorageItem> items)
    {
        var copy = new List<StorageItem>(items != null ? items.Count : 0);
        if (items == null)
            return copy;
        foreach (StorageItem it in items)
            copy.Add(it == null ? new StorageItem(0, null) : new StorageItem(it.currentStack, it.itemScriptableObject)
            {
                durabilities = it.durabilities != null ? new List<int>(it.durabilities) : new List<int>(),
                durability = it.durability,
                loadedRounds = it.loadedRounds,
            });
        return copy;
    }
}
