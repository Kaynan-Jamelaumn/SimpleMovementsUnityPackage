using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameNet;
using GameNet.Persistence;
using UnityEngine;

/// <summary>
/// The order in which a chest and a character become durable (EFFECT AFTER ACK for chests; the rules and their tests are in <see cref="ChestFence"/> and <see cref="ChestSettlement"/>). Only with persistence
/// (<see cref="ValueMoves.Active"/>); without it nothing here runs and the chest behaves as it always did.
/// <code>
/// WITHDRAWAL  chest -> character : the CHEST is written first (the stack is gone from the chest durably), then the character.   crash between = the stack is in NEITHER store (lost, never duplicated)
/// DEPOSIT     character -> chest : the CHARACTER is committed first (the stack is gone from the character), then the chest.   crash between = the stack is in NEITHER store (lost, never duplicated)
/// </code>
/// While a window is open NOTHING is written for it: the books keep recording the chest as it was when the window opened, and the character's inventory section is not written either (a fence on the capture, and
/// value moves are refused with "Close the chest first."), so on disk the chest and the character are both exactly what they were. The CLOSE of the window runs the steps of <see cref="ChestSettlement"/>: the fenced
/// image first (withdrawals leave the chest), then ONE commit of the character, then the final image (deposits enter the chest). A commit that is not stored undoes the window (chest and inventory go back to what they
/// were when it opened); an unknown one waits (the chest cannot be opened meanwhile); one that can never be known gives the deposits up.
/// Not ordered (documented, deferred): the director's own closes (a tenancy that ended, the world closing: they record the chest themselves, quiet), and chests that are not housing chests (no durable contents).
/// </summary>
public partial class HousingDirector
{
    private sealed class ChestWindow
    {
        public List<StorageItem> Opened;
        public object Snapshot;
        public CombatEntity Who;
        /// <summary>How many units of each item the bag held when the window opened (see <see cref="ChestUndo"/>): proves the picture is still an exact undo.</summary>
        public Dictionary<string, int> BagAtOpen;
    }

    private static readonly Dictionary<Storage, ChestWindow> windows = new Dictionary<Storage, ChestWindow>();
    private static readonly Dictionary<Storage, List<StorageItem>> settling = new Dictionary<Storage, List<StorageItem>>();

    /// <summary>How many directors are enabled (a second scene may bring a second one: the ordering is hooked once and unhooked with the last).</summary>
    private static int chestOrderingUsers;

    private static void HookChestOrdering()
    {
        if (chestOrderingUsers++ > 0) return;
        Storage.WindowOpened += OnWindowOpened;
        Storage.CloseGate = OnWindowClosing;
        PersistenceHooks.AddCaptureFence(ChestWindowOpen);
    }

    private static void UnhookChestOrdering()
    {
        if (chestOrderingUsers <= 0 || --chestOrderingUsers > 0) return;
        Storage.WindowOpened -= OnWindowOpened;
        Storage.CloseGate = null;
        PersistenceHooks.RemoveCaptureFence(ChestWindowOpen);
        windows.Clear();
        settling.Clear();
    }

    // ---------------------------------------------------------------- slot keys
    private static string KeyOf(StorageItem it)
    {
        if (it == null || it.itemScriptableObject == null || it.currentStack <= 0) return "";
        string id = ItemDatabase.Id(it.itemScriptableObject);
        var sb = new StringBuilder(48);
        sb.Append(string.IsNullOrEmpty(id) ? "#" + it.itemScriptableObject.GetInstanceID().ToString(CultureInfo.InvariantCulture) : id)
          .Append('|').Append(it.currentStack.ToString(CultureInfo.InvariantCulture))
          .Append('|').Append(it.durability.ToString("R", CultureInfo.InvariantCulture))
          .Append('|').Append(it.loadedRounds.ToString(CultureInfo.InvariantCulture));
        if (it.durabilities != null)
            foreach (int d in it.durabilities) sb.Append(',').Append(d.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    private static string ItemKey(ItemSO item)
    {
        if (item == null) return "";
        string id = ItemDatabase.Id(item);
        return string.IsNullOrEmpty(id) ? "#" + item.GetInstanceID().ToString(CultureInfo.InvariantCulture) : id;
    }

    /// <summary>Units per item of the stacks of a chest.</summary>
    private static List<KeyValuePair<string, int>> CountStacks(List<StorageItem> items)
    {
        var list = new List<KeyValuePair<string, int>>();
        if (items == null) return list;
        foreach (StorageItem it in items)
            if (it != null && it.itemScriptableObject != null && it.currentStack > 0)
                list.Add(new KeyValuePair<string, int>(ItemKey(it.itemScriptableObject), it.currentStack));
        return list;
    }

    /// <summary>Units per item in the character's inventory and hotbar.</summary>
    private static Dictionary<string, int> CountBag(InventoryManager inv)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        GameObject[] slots = inv != null ? inv.StorageSlots : null;
        if (slots == null) return counts;
        foreach (GameObject go in slots)
        {
            if (go == null || !go.TryGetComponent(out InventorySlot slot) || slot.heldItem == null) continue;
            InventoryItem it = slot.heldItem.GetComponent<InventoryItem>();
            if (it == null || it.itemScriptableObject == null || it.stackCurrent <= 0) continue;
            string key = ItemKey(it.itemScriptableObject);
            counts.TryGetValue(key, out int have);
            counts[key] = have + it.stackCurrent;
        }
        return counts;
    }

    private static string[] Keys(List<StorageItem> items, int n)
    {
        var keys = new string[n];
        for (int i = 0; i < n; i++) keys[i] = items != null && i < items.Count ? KeyOf(items[i]) : "";
        return keys;
    }

    /// <summary>The chest's durable image while a window shows <paramref name="live"/>: the stacks of <paramref name="opened"/> that the window still shows unchanged in their slot (see <see cref="ChestFence.Fenced"/>).</summary>
    private static List<StorageItem> FencedItems(List<StorageItem> opened, List<StorageItem> live, int n)
    {
        string[] image = ChestFence.Fenced(Keys(opened, n), Keys(live, n));
        var list = new List<StorageItem>(n);
        for (int i = 0; i < n; i++)
            list.Add(image[i].Length > 0 && opened != null && i < opened.Count && opened[i] != null ? opened[i] : new StorageItem(0, null));
        return list;
    }

    // ---------------------------------------------------------------- the window opens
    private static void OnWindowOpened(Storage s, InventoryManager inv)
    {
        if (s == null) return;
        windows.Remove(s);
        if (!ValueMoves.Active || book == null || !HousingGate.PlaceOf(s, out _)) return;
        CombatEntity who = inv != null ? inv.PlayerEntity : null;
        object snapshot = who != null ? PersistenceHooks.TakeValueMoveSnapshot(who, false) : null;
        if (snapshot == null) return; // not a character of the database: nothing to order
        windows[s] = new ChestWindow { Opened = Storage.Copy(s.items), Snapshot = snapshot, Who = who, BagAtOpen = CountBag(inv) };
    }

    // ---------------------------------------------------------------- while the window is open
    /// <summary>
    /// A fence on the inventory capture (see <see cref="PersistenceHooks.AddCaptureFence"/>): while a player has a housing chest open, its inventory is not written and no value move of it begins. The chest's own
    /// durable image is not touched either, so both stay what they were when the window opened.
    /// </summary>
    private static string ChestWindowOpen(CombatEntity who)
    {
        if (windows.Count == 0 || who == null) return null;
        foreach (KeyValuePair<Storage, ChestWindow> kv in windows)
            if (ReferenceEquals(kv.Value.Who, who) && IsShown(kv.Key))
                return "Close the chest first.";
        return null;
    }

    private static bool RecordChestDurably(Storage s)
    {
        if (!HousingGate.PlaceOf(s, out HousingPlace place)) return false;
        CaptureChests(place);
        return WorldStore.CommitNow();
    }

    // ---------------------------------------------------------------- the window closes
    private static bool OnWindowClosing(Storage s, InventoryManager inv, Action release)
    {
        if (s == null || !windows.TryGetValue(s, out ChestWindow w)) return false;
        windows.Remove(s);
        if (quiet > 0 || !ValueMoves.Active || book == null || !HousingGate.PlaceOf(s, out _)) return false;
        int n = Mathf.Max(s.size, Mathf.Max(w.Opened.Count, s.items.Count));
        var plan = new ChestSettlement(Keys(w.Opened, n), Keys(s.items, n));
        ChestAction first = plan.Begin();
        if (first == ChestAction.Nothing) return false; // the window changed nothing
        var close = new ChestClose
        {
            Chest = s, Window = w, Plan = plan, Release = release, Fenced = FencedItems(w.Opened, s.items, n),
            Escrowed = Math.Max(1, CountDeposited(Keys(w.Opened, n), Keys(s.items, n))),
        };
        s.Settling = true;
        settling[s] = close.Fenced; // from here the books hold the fenced image until the settlement ends
        // A settlement writes the whole world file up to twice on this thread: a character that closes chests faster than the budget allows has the window UNDONE (nothing was stored yet: the chest and the
        // inventory go back to what they were when it opened) and is told so. An honest player never reaches the budget.
        string tooFast = w.Who != null ? ValueMoves.DurableWriteBudget(w.Who.gameObject) : null;
        if (tooFast != null)
        {
            if (w.Who != null && InventoryManager.For(w.Who) is InventoryManager user) user.ShowMessage(tooFast);
            close.Refuse();
            return true;
        }
        close.Run(first); // never throws: a failure undoes the window (before the commit) or gives the deposits up (after it) and always ends the settlement
        return true;
    }

    private static int CountDeposited(string[] opened, string[] after)
    {
        int count = 0;
        for (int i = 0; i < after.Length; i++)
            if (after[i].Length > 0 && !string.Equals(after[i], opened[i], StringComparison.Ordinal)) count++;
        return count;
    }

    /// <summary>One close of a chest window being settled: drives the pure <see cref="ChestSettlement"/> with the real writes and the real commit.</summary>
    private sealed class ChestClose
    {
        public Storage Chest;
        public ChestWindow Window;
        public ChestSettlement Plan;
        public Action Release;
        public List<StorageItem> Fenced;
        public int Escrowed;

        /// <summary>The character's commit has begun: from here the outcome may be unknown, and an exception must never put the chest back (it could duplicate).</summary>
        private bool commitBegun;

        /// <summary>The window may not be settled now (the budget): nothing was stored, so it is undone.</summary>
        public void Refuse()
        {
            try
            {
                RevertAll();
            }
            catch (Exception e)
            {
                Debug.LogException(e, Chest);
                Abort();
            }
        }

        /// <summary>One step of the settlement. No exception leaves it, and none can leave the chest in a stale half-settled state (see <see cref="Abort"/>).</summary>
        public void Run(ChestAction action)
        {
            try
            {
                RunCore(action);
            }
            catch (Exception e)
            {
                Debug.LogException(e, Chest);
                Abort();
            }
        }

        /// <summary>
        /// A step threw. Before the character's commit nothing was stored: the window is undone (chest and inventory back). After it the outcome is not known, so the deposits are given up (lost, never duplicated: the chest
        /// is released as it was before them). Either way the books stop holding a stale fenced image and the chest can be opened again.
        /// </summary>
        private void Abort()
        {
            try
            {
                if (!commitBegun)
                    RevertAll();
                else
                {
                    Debug.LogError($"[Housing] A chest settlement failed after the character's commit began: the deposits into '{Chest.name}' are given up (lost, never duplicated). Compensate if the audit log names them.", Chest);
                    Chest.items = Storage.Copy(Fenced);
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e, Chest);
            }
            finally
            {
                settling.Remove(Chest);
                Chest.Settling = false;
                try { Release(); }
                catch (Exception e) { Debug.LogException(e, Chest); }
            }
        }

        private void RunCore(ChestAction action)
        {
            for (int step = 0; step < 8; step++) // the machine has at most four steps: the bound is a guard against a bug, not a limit
            {
                switch (action)
                {
                    case ChestAction.WriteFenced:
                    {
                        settling[Chest] = Fenced;
                        bool ok = RecordChestDurably(Chest);
                        action = Plan.WriteDone(ok);
                        continue;
                    }
                    case ChestAction.CommitCharacter:
                        CommitCharacter();
                        return; // the value move's own actions continue the settlement (at once, or later from the session layer's Pump)
                    case ChestAction.WriteFinal:
                    {
                        settling.Remove(Chest);
                        Release();                                   // the books record what the window left in the chest
                        bool ok = WorldStore.CommitNow();
                        if (!ok)
                            Debug.LogWarning($"[Housing] The deposits into '{Chest.name}' could not be written durably: they are in memory and are written by the next save (a crash before that loses them, never duplicates them).", Chest);
                        action = Plan.WriteDone(ok);
                        continue;
                    }
                    case ChestAction.RevertAll:
                        RevertAll();
                        return;
                    case ChestAction.Wait:
                        return;
                    case ChestAction.DoneDepositsLost:
                        Debug.LogError($"[Housing] A deposit into the chest '{Chest.name}' could not be settled (the character's state can never be known): the deposited stacks are lost, never duplicated. Compensate if the audit log names them.", Chest);
                        Chest.items = Storage.Copy(Fenced);
                        settling.Remove(Chest);
                        Release();
                        return;
                    default: // Done, Nothing
                        settling.Remove(Chest);
                        Release();
                        return;
                }
            }
            Debug.LogError("[Housing] A chest settlement did not end (a bug): the chest is released as it is.", Chest);
            settling.Remove(Chest);
            Release();
        }

        private void CommitCharacter()
        {
            CombatEntity who = Window.Who;
            ValueMoves.Move move = who != null
                ? ValueMoves.BeginWithSnapshot(who.gameObject, "chest:" + Chest.GetInstanceID(), Window.Snapshot, out string refusal)
                : null;
            if (move == null)
            {
                // the character is not settled (or is gone): nothing can be stored now, so the window's changes are undone
                Run(Plan.CommitDone(ValueMoveStatus.NotCommitted));
                return;
            }
            commitBegun = true;
            ValueMoveStatus status = ValueMoves.Commit(move, Escrowed,
                release: () => Run(Plan.Decided(ValueMoveEnd.Stored)),
                revert: () => Run(Plan.Decided(ValueMoveEnd.NotStored)),
                unknowable: () => Run(Plan.Decided(ValueMoveEnd.Unknowable)));
            if (status == ValueMoveStatus.Unknown)
                Run(Plan.CommitDone(ValueMoveStatus.Unknown)); // waits; the actions above go on when the session layer decides
        }

        /// <summary>
        /// The exact undo of the inventory side: the picture taken when the window opened, but only when the bag is PROVEN to hold nothing but that picture plus what the window moved (<see cref="ChestUndo"/>). Counting
        /// units per item type cannot undo a window that swapped two stacks of the same item with another state (the counts net to zero: the withdrawn stack would stay in the bag while the chest gets it back, and
        /// the deposited one would be gone). False when the proof does not hold or the picture cannot be put back.
        /// </summary>
        private bool RestoreThePictureOfTheOpening(List<StorageItem> opened, List<StorageItem> afterWindow)
        {
            CombatEntity who = Window.Who;
            InventoryManager inv = who != null ? InventoryManager.For(who) : null;
            if (inv == null || Window.BagAtOpen == null)
                return false;
            if (!ChestUndo.BagIsWhatTheWindowMade(Window.BagAtOpen, CountBag(inv), CountStacks(opened), CountStacks(afterWindow)))
                return false;
            return PersistenceHooks.TryRestoreVerifiedSnapshot(who, Window.Snapshot);
        }

        /// <summary>
        /// The fallback when the picture cannot be used (the bag changed since the window opened by something else): per item, what the window gained from the chest leaves and what it put in comes back, each deposited
        /// stack with ALL its state (the unit in use, its rounds and every unit's uses left: a worn tool never comes back as a new one). A stack that only moved inside the chest changes nothing. False when that could not
        /// be done.
        /// </summary>
        private bool UndoInventory(List<StorageItem> opened, List<StorageItem> afterWindow)
        {
            CombatEntity who = Window.Who;
            InventoryManager inv = who != null ? InventoryManager.For(who) : null;
            if (inv == null)
                return true; // the character left: its record is as last stored and still holds what it held
            var gained = new Dictionary<ItemSO, int>();
            var entered = new List<StorageItem>(); // the stacks that went into the chest, with their state
            int n = Mathf.Max(opened.Count, afterWindow.Count);
            for (int i = 0; i < n; i++)
            {
                StorageItem o = i < opened.Count ? opened[i] : null, l = i < afterWindow.Count ? afterWindow[i] : null;
                if (string.Equals(KeyOf(o), KeyOf(l), StringComparison.Ordinal)) continue;
                if (o != null && o.itemScriptableObject != null && o.currentStack > 0)
                    gained[o.itemScriptableObject] = (gained.TryGetValue(o.itemScriptableObject, out int g) ? g : 0) + o.currentStack;     // it left the chest: the inventory has it now
                if (l != null && l.itemScriptableObject != null && l.currentStack > 0)
                {
                    gained[l.itemScriptableObject] = (gained.TryGetValue(l.itemScriptableObject, out int g2) ? g2 : 0) - l.currentStack; // it went into the chest: the inventory lost it
                    entered.Add(l);
                }
            }
            foreach (KeyValuePair<ItemSO, int> kv in gained)
            {
                if (kv.Value > 0 && inv.RemoveItems(kv.Key, kv.Value) < kv.Value) return false;
                if (kv.Value >= 0) continue;
                int toGive = -kv.Value;
                foreach (StorageItem e in entered)
                {
                    if (toGive <= 0) break;
                    if (e.itemScriptableObject != kv.Key) continue;
                    int part = Mathf.Min(toGive, e.currentStack);
                    if (inv.AddKeptStack(kv.Key, part, e.durabilities, e.durability, e.loadedRounds, out List<int> _, out bool _) > 0) return false;
                    toGive -= part;
                }
                if (toGive > 0 && inv.AddItem(kv.Key, toGive) > 0) return false;
            }
            return true;
        }

        private void RevertAll()
        {
            // the chest goes back to what it held when the window was opened and the inventory goes back to what it held then too (the picture taken when the window opened, after proving the bag holds nothing else
            // since); nothing the character stored can be wrong now
            List<StorageItem> afterWindow = Chest.items;
            Chest.items = Storage.Copy(Window.Opened);
            if (!RestoreThePictureOfTheOpening(Window.Opened, afterWindow) && !UndoInventory(Window.Opened, afterWindow))
                Debug.LogError($"[Housing] A chest window that was not stored could not be undone on the inventory side (the inventory changed since): the character may hold stacks that the chest also holds. Compensate if needed.", Chest);
            settling.Remove(Chest);
            Release();
            if (Plan.DurableIsFenced && !WorldStore.CommitNow())
                Debug.LogWarning($"[Housing] The chest '{Chest.name}' could not be written back after an undone window: the stacks taken out of it are missing on disk until the next save (lost, never duplicated).", Chest);
        }
    }
}
