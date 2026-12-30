#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    // FINAL VERIFY, LENS 3. A MODEL of World/Housing/Runtime/HousingDirector.Chests.cs (ChestClose.RevertAll / UndoInventory, lines 301-345), transcribed line by line, because that file needs UnityEngine and cannot run here.
    // The model uses the REAL pure rules (ChestFence, ChestSettlement) for the settlement, and re-implements only what touches Unity objects: the bag (a list of stacks) and UndoInventory's per-ITEM accounting.
    //
    // What it shows: UndoInventory decides what to take out of / give back to the bag by counting units PER ITEM TYPE (gained[item] += opened stack, -= live stack). A window that withdrew a stack X and put in a stack Y of the
    // SAME item type and count but a different state (durability, uses left, rounds loaded: KeyOf differs) nets to zero, so the undo touches nothing: the chest goes back to X, the bag keeps X (duplicated) and Y is gone.
    // FIXED (value fix): the model now mirrors the production RevertAll: the picture taken when the window opened is put back when ChestUndo (the real pure rule) proves the bag holds nothing but that picture plus what the
    // window moved; the per-item undo is only the fallback and gives a deposited stack back with all its state. The assertions below are the original ones.
    // The undo runs whenever the settlement is refused - and ValueMoves.DurableWriteBudget (4 burst, 1 a second) refuses a character that closes chest windows faster than that, which any client can do (HousingDirector.Chests.cs:139-143).

    public class Verify_L3ChestUndoModel
    {
        private struct Stack
        {
            public string Item;
            public int Count;
            public float Durability;      // StorageItem.durability: uses left of the unit in use
            public int Rounds;
            public List<int> Rest;        // StorageItem.durabilities: uses left of each unit after the first

            public bool IsEmpty => Item == null || Count <= 0;
        }

        // HousingDirector.KeyOf (Chests.cs:55-66), same text format
        private static string KeyOf(Stack it)
        {
            if (it.IsEmpty) return "";
            var sb = new StringBuilder(48);
            sb.Append(it.Item).Append('|').Append(it.Count.ToString(CultureInfo.InvariantCulture))
              .Append('|').Append(it.Durability.ToString("R", CultureInfo.InvariantCulture))
              .Append('|').Append(it.Rounds.ToString(CultureInfo.InvariantCulture));
            if (it.Rest != null)
                foreach (int d in it.Rest) sb.Append(',').Append(d.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        // the bag: what InventoryManager.RemoveItems / AddItem do to it, by item type (a unit's state is only kept when AddItem is given it)
        private sealed class Bag
        {
            public readonly List<Stack> Stacks = new List<Stack>();
            public int Count(string item) { int n = 0; foreach (Stack s in Stacks) if (s.Item == item) n += s.Count; return n; }
            public int Remove(string item, int count)
            {
                int removed = 0;
                for (int i = Stacks.Count - 1; i >= 0 && removed < count; i--)
                {
                    if (Stacks[i].Item != item) continue;
                    int take = Math.Min(count - removed, Stacks[i].Count);
                    Stack s = Stacks[i]; s.Count -= take; removed += take;
                    if (s.Count <= 0) Stacks.RemoveAt(i); else Stacks[i] = s;
                }
                return removed;
            }
            public Bag Clone()
            {
                var b = new Bag();
                foreach (Stack s in Stacks) b.Stacks.Add(new Stack { Item = s.Item, Count = s.Count, Durability = s.Durability, Rounds = s.Rounds, Rest = s.Rest != null ? new List<int>(s.Rest) : null });
                return b;
            }
            public Dictionary<string, int> Counts()
            {
                var d = new Dictionary<string, int>();
                foreach (Stack s in Stacks) d[s.Item] = (d.TryGetValue(s.Item, out int c) ? c : 0) + s.Count;
                return d;
            }
            public int AddKept(Stack kept)
            {
                Stacks.Add(new Stack { Item = kept.Item, Count = kept.Count, Durability = kept.Durability, Rounds = kept.Rounds, Rest = kept.Rest != null ? new List<int>(kept.Rest) : null });
                return 0;
            }
            public int Add(string item, int count, List<int> durabilities)
            {
                // a unit that is given no durability is a fresh one (full uses): modelled as Durability 0 = "fresh" like StorageItem
                Stacks.Add(new Stack { Item = item, Count = count, Durability = 0f, Rounds = -1, Rest = durabilities != null ? new List<int>(durabilities) : new List<int>() });
                return 0;
            }
        }

        private static List<KeyValuePair<string, int>> CountStacks(List<Stack> stacks)
        {
            var list = new List<KeyValuePair<string, int>>();
            foreach (Stack s in stacks) if (!s.IsEmpty) list.Add(new KeyValuePair<string, int>(s.Item, s.Count));
            return list;
        }

        // ChestClose.RevertAll's inventory side (Chests.cs): the picture of the opening when the real proof holds, else the per-item fallback
        private static void RevertInventory(Bag inv, Bag bagAtOpen, List<Stack> opened, List<Stack> afterWindow)
        {
            if (ChestUndo.BagIsWhatTheWindowMade(bagAtOpen.Counts(), inv.Counts(), CountStacks(opened), CountStacks(afterWindow)))
            {
                inv.Stacks.Clear();
                foreach (Stack s in bagAtOpen.Stacks) inv.AddKept(s);
                return;
            }
            UndoInventory(inv, opened, afterWindow);
        }

        // ChestClose.UndoInventory (the fallback) - per item, a deposited stack comes back with all its state
        private static bool UndoInventory(Bag inv, List<Stack> opened, List<Stack> afterWindow)
        {
            var gained = new Dictionary<string, int>();
            var entered = new List<Stack>();
            int n = Math.Max(opened.Count, afterWindow.Count);
            for (int i = 0; i < n; i++)
            {
                Stack o = i < opened.Count ? opened[i] : default, l = i < afterWindow.Count ? afterWindow[i] : default;
                if (string.Equals(KeyOf(o), KeyOf(l), StringComparison.Ordinal)) continue;
                if (!o.IsEmpty)
                    gained[o.Item] = (gained.TryGetValue(o.Item, out int g) ? g : 0) + o.Count;
                if (!l.IsEmpty)
                    gained[l.Item] = (gained.TryGetValue(l.Item, out int g2) ? g2 : 0) - l.Count;
                if (!l.IsEmpty) entered.Add(l);
            }
            foreach (KeyValuePair<string, int> kv in gained)
            {
                if (kv.Value > 0 && inv.Remove(kv.Key, kv.Value) < kv.Value) return false;
                if (kv.Value >= 0) continue;
                int toGive = -kv.Value;
                foreach (Stack e in entered)
                {
                    if (toGive <= 0) break;
                    if (e.Item != kv.Key) continue;
                    Stack part = e; part.Count = Math.Min(toGive, e.Count);
                    inv.AddKept(part);
                    toGive -= part.Count;
                }
                if (toGive > 0) inv.Add(kv.Key, toGive, null);
            }
            return true;
        }

        [Test]
        public void Verify_ARefusedChestClose_AfterAWithdrawalAndADepositOfTheSameItemWithAnotherState_DuplicatesTheWithdrawnStack()
        {
            // the chest holds a pristine sword (100 uses); the player's bag holds a worn one (3 uses) of the SAME item
            var chest = new List<Stack> { new Stack { Item = "sword", Count = 1, Durability = 100f, Rounds = -1, Rest = new List<int>() }, default };
            var bag = new Bag();
            bag.Stacks.Add(new Stack { Item = "sword", Count = 1, Durability = 3f, Rounds = -1, Rest = new List<int>() });
            Bag bagAtOpen = bag.Clone();                  // the picture taken when the window opened
            List<Stack> opened = new List<Stack>(chest);

            // the window: the player drags the pristine sword out (slot 0) and the worn one into slot 1
            Stack pristine = chest[0];
            chest[0] = default;
            bag.Remove("sword", 1);                       // the worn sword leaves the bag...
            bag.Stacks.Add(pristine);                     // ...the pristine one arrives
            chest[1] = new Stack { Item = "sword", Count = 1, Durability = 3f, Rounds = -1, Rest = new List<int>() };

            // the settlement is plain pure rules: a withdrawal and a deposit -> the character is committed first. The budget refuses the close instead (HousingDirector.Chests.cs:139):
            ChestFence.Delta delta = ChestFence.Compare(Keys(opened), Keys(chest));
            Assert.IsTrue(delta.Withdrawals && delta.Deposits, "the window withdrew one stack and deposited another");

            // RevertAll (Chests.cs:332): the chest goes back to what it held when the window opened, the bag is undone by UndoInventory
            List<Stack> afterWindow = new List<Stack>(chest);
            chest = new List<Stack>(opened);
            RevertInventory(bag, bagAtOpen, opened, afterWindow);

            int swordsInChest = 0;
            foreach (Stack s in chest) if (!s.IsEmpty && s.Item == "sword") swordsInChest += s.Count;
            int pristineInBag = 0;
            foreach (Stack s in bag.Stacks) if (s.Item == "sword" && s.Durability >= 100f) pristineInBag += s.Count;
            int pristineInChest = 0;
            foreach (Stack s in chest) if (!s.IsEmpty && s.Item == "sword" && s.Durability >= 100f) pristineInChest += s.Count;

            Assert.AreEqual(1, pristineInChest + pristineInBag,
                "DUPLICATION: the pristine sword is in the chest (" + pristineInChest + ") AND in the bag (" + pristineInBag + "); the worn sword that was deposited is gone (bag: " + DescribeBag(bag) + ")");
        }

        [Test]
        public void Verify_ARefusedChestClose_AfterDepositingAWornTool_GivesItBackFresh()
        {
            // a deposit only: the worn sword (3 uses left) goes into the chest; the close is refused; UndoInventory gives it back with putIn = the stack's `durabilities` list (units after the first) - the unit in use (Durability) is not part of it
            var bagAtOpen = new Bag();
            bagAtOpen.Stacks.Add(new Stack { Item = "sword", Count = 1, Durability = 3f, Rounds = -1, Rest = new List<int>() });
            var bag = new Bag();                          // the sword went into the chest: the bag is empty now
            var opened = new List<Stack> { default };
            var afterWindow = new List<Stack> { new Stack { Item = "sword", Count = 1, Durability = 3f, Rounds = -1, Rest = new List<int>() } };
            RevertInventory(bag, bagAtOpen, opened, afterWindow);
            Assert.AreEqual(1, bag.Count("sword"));
            Assert.AreEqual(3f, bag.Stacks[0].Durability,
                "the sword that came back from a refused deposit has lost the uses it had left (the in-use unit's durability is never handed to AddItem): a free repair");
        }

        [Test]
        public void Verify_TheFallbackUndo_GivesADepositedWornToolBackWithItsState()
        {
            // the bag changed by something else while the window was open (a potion was drunk): the picture would resurrect it, so the per-item undo runs, and the worn sword keeps its uses
            var bagAtOpen = new Bag();
            bagAtOpen.Stacks.Add(new Stack { Item = "sword", Count = 1, Durability = 3f, Rounds = -1, Rest = new List<int>() });
            bagAtOpen.Stacks.Add(new Stack { Item = "potion", Count = 2, Durability = 1f, Rounds = -1, Rest = new List<int>() });
            var bag = new Bag();
            bag.Stacks.Add(new Stack { Item = "potion", Count = 1, Durability = 1f, Rounds = -1, Rest = new List<int>() }); // one drunk
            var opened = new List<Stack> { default };
            var afterWindow = new List<Stack> { new Stack { Item = "sword", Count = 1, Durability = 3f, Rounds = -1, Rest = new List<int>() } };
            RevertInventory(bag, bagAtOpen, opened, afterWindow);
            Assert.AreEqual(1, bag.Count("potion"), "the drunk potion is not resurrected");
            Assert.AreEqual(1, bag.Count("sword"));
            Stack sword = bag.Stacks.Find(x => x.Item == "sword");
            Assert.AreEqual(3f, sword.Durability, "the worn sword comes back worn");
        }

        private static string[] Keys(List<Stack> items)
        {
            var keys = new string[items.Count];
            for (int i = 0; i < items.Count; i++) keys[i] = KeyOf(items[i]);
            return keys;
        }

        private static string DescribeBag(Bag bag)
        {
            var sb = new StringBuilder();
            foreach (Stack s in bag.Stacks) sb.Append(s.Item).Append(" x").Append(s.Count).Append(" (").Append(s.Durability).Append(") ");
            return sb.ToString();
        }
    }
}
#endif
