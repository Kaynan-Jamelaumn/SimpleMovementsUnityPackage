using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The jeweller's bench: fixing a jewel from the bag onto a piece of gear from the bag, by hand (<see cref="CraftGearFixWork"/>).
/// <list type="bullet">
/// <item><b>The work</b>: the jewel is laid on a place of the gear (a sword's pommel or guard, a helmet's brow...) and riveted on
/// - two rivets through its foot, each struck with the hammer as on an assembly - or, on metal, soldered on: the joint fluxed,
/// then the torch brought to it until the solder flows. Each step is one request, bounded by the player's hands like any other
/// (<see cref="CraftRequestGuard"/>), and the work stays on the bench, one per player, until it is done or stopped.</item>
/// <item><b>The items</b>: the gear and the jewel stay in the bag while the work goes on. Done takes them both and gives the set
/// gear in their place (<see cref="CraftSetGearItems"/>) - the gear's own wear carried over - or gives nothing and takes nothing
/// when they are no longer there. Rivets, flux and solder are the bench's own (a jeweller keeps them by the dozen).</item>
/// <item><b>The screen</b>: what the work is like now (<see cref="CraftGearFixView"/>) goes to the player's screen after each step
/// (to a player on another machine through the station's network side).</item>
/// <item><b>Not kept</b>: work on the bench is not saved - after a restart the jewel and the gear are simply still in the bag,
/// as they were. A jewel once fixed is not taken off again.</item>
/// </list>
/// </summary>
public partial class CraftStation
{
    private readonly Dictionary<CombatEntity, CraftGearFixWork> fixing = new Dictionary<CombatEntity, CraftGearFixWork>();
    private string mirrorGearFix = "";

    /// <summary>What this machine's player's screen shows of the jewel they are fixing onto gear here changed.</summary>
    public event Action GearFixChanged;

    /// <summary>Where the rules run: the jewel <paramref name="player"/> is fixing onto gear here (null when none).</summary>
    public CraftGearFixWork FixingFor(CombatEntity player) =>
        !ReferenceEquals(player, null) && fixing.TryGetValue(player, out CraftGearFixWork w) ? w : null;

    /// <summary>What <paramref name="player"/>'s screen shows of their work here (null when nothing is on the bench); a client knows only its own player's.</summary>
    public CraftGearFixView GearFixView(CombatEntity player)
    {
        if (RulesHere)
            return FixingFor(player)?.View();
        return CraftGearFixView.TryDecode(mirrorGearFix, out CraftGearFixView v) ? v : null;
    }

    /// <summary>Client: the server's word on this machine's player's work here (empty: nothing on the bench).</summary>
    public void ShowGearFix(string state)
    {
        mirrorGearFix = state != null && state.Length <= CraftGearFixView.MaxChars ? state : "";
        GearFixChanged?.Invoke();
    }

    /// <summary>Where the rules run: the player's screen is told what their work is like now.</summary>
    private void SyncGearFix(CombatEntity player)
    {
        if (player == null)
            return;
        if (CardTable.IsLocalPlayer(player))
            GearFixChanged?.Invoke();
        else
            Net?.SendGearFix(player, FixingFor(player)?.View().Encode() ?? "");
    }

    private bool FixToGear(CombatEntity player, CraftRequest r, out string reason)
    {
        reason = "";
        if (player == null)
        {
            reason = "Nobody is working here.";
            return false;
        }
        if (!Has(CraftTools.JewelersBench))
        {
            reason = "There is no jeweller's bench here: jewels are fixed onto gear at one.";
            return false;
        }
        var step = (CraftGearWork)r.i0;
        if (step == CraftGearWork.Begin)
        {
            if (!BeginFixing(player, r, out reason))
                return false;
            SyncGearFix(player);
            return true;
        }
        CraftGearFixWork work = FixingFor(player);
        if (work == null)
        {
            reason = step == CraftGearWork.Cancel ? "Nothing of yours is on the bench." : "Lay a jewel and a piece of gear on the bench first.";
            return false;
        }
        switch (step)
        {
            case CraftGearWork.Strike:
                if (work.method != CraftGearMethod.Rivet)
                {
                    reason = "It is being soldered on: there are no rivets to strike.";
                    return false;
                }
                work.said = $"Rivet {Math.Max(0, Math.Min(CraftGearFixWork.Rivets - 1, r.i1)) + 1}: " + work.Strike(r.i1, r.a);
                break;
            case CraftGearWork.Flux:
                if (work.method != CraftGearMethod.Solder)
                {
                    reason = "It is being riveted on: it needs no flux.";
                    return false;
                }
                work.said = work.ApplyFlux(r.a);
                break;
            case CraftGearWork.Heat:
                if (work.method != CraftGearMethod.Solder)
                {
                    reason = "It is being riveted on: it needs no torch.";
                    return false;
                }
                work.said = work.Heat(r.a);
                break;
            case CraftGearWork.Done:
            {
                bool done = FinishFixing(player, work, out reason);
                SyncGearFix(player); // done or stopped: the screen follows (a refusal that leaves it as it was changes nothing)
                return done;
            }
            case CraftGearWork.Cancel:
                fixing.Remove(player);
                Tell(player, "You take the jewel and the gear off the bench as they were.");
                break;
            default:
                reason = "There is no such work.";
                return false;
        }
        SyncGearFix(player);
        return true;
    }

    /// <summary>The jewel and the gear laid on the bench: what the work will be, checked against the bag and the gear.</summary>
    private bool BeginFixing(CombatEntity player, in CraftRequest r, out string reason)
    {
        reason = "";
        if (fixing.ContainsKey(player))
        {
            reason = "A jewel of yours is on the bench already: finish it, or stop.";
            return false;
        }
        InventoryManager inv = InventoryManager.For(player);
        ItemSO gear = ItemDatabase.Item(r.itemId);
        ItemSO jewel = ItemDatabase.Item(r.id);
        if (gear == null || !CraftSetGearItems.IsGear(gear, out CraftGearKind kind))
        {
            reason = "Choose a weapon or a piece of armour to fix the jewel on (a ring, an amulet or a trinket is worn as it is).";
            return false;
        }
        if (jewel == null || !CraftSetGearItems.IsJewel(jewel))
        {
            reason = "Choose a jewel to fix on: a stone in a collet or a claw mount, a brooch, a charm.";
            return false;
        }
        if (inv == null || Carried(inv, gear) == null)
        {
            reason = $"{gear.Name} is not in your bag (take it off first if you wear it).";
            return false;
        }
        if (Carried(inv, jewel) == null)
        {
            reason = $"{jewel.Name} is not in your bag (take it off first if you wear it).";
            return false;
        }
        CraftSetGear def = CraftSetGearItems.DefinitionFor(gear);
        string jewelId = ItemDatabase.Id(jewel);
        if (def == null || string.IsNullOrEmpty(jewelId) || jewelId.Length > CraftSetGear.MaxIdLength)
        {
            reason = $"{(def == null ? gear.Name : jewel.Name)} is not in the Item Database: it cannot be set.";
            return false;
        }
        IReadOnlyList<string> sites = CraftGearSites.Of(kind);
        if (r.i1 < 0 || r.i1 >= sites.Count)
        {
            reason = "There is no such place on it.";
            return false;
        }
        string site = sites[r.i1];
        if (def.Taken(site))
        {
            reason = $"There is a jewel on its {site} already.";
            return false;
        }
        if (def.jewels.Count >= CraftSetGear.MaxJewels)
        {
            reason = "It carries as many jewels as it can.";
            return false;
        }
        CraftGearMaterial material = CraftSetGearItems.MaterialOf(gear);
        var method = r.i2 == (int)CraftGearMethod.Solder ? CraftGearMethod.Solder : CraftGearMethod.Rivet;
        if (!CraftGearFixWork.Takes(material, method))
        {
            reason = material == CraftGearMaterial.Leather ? "Solder does not take on leather or cloth: rivet it on." : "Solder does not take on wood: rivet it on.";
            return false;
        }
        var w = new CraftGearFixWork
        {
            gearId = ItemDatabase.Id(gear), jewelId = jewelId, site = site, kind = kind, material = material, method = method,
        };
        w.hasStone = CraftSetGearItems.StoneOf(jewel, out w.toughness, out w.heatSensitive);
        w.said = method == CraftGearMethod.Rivet
            ? $"{jewel.Name} is laid on the {site}: strike its two rivets."
            : $"{jewel.Name} is laid on the {site}: flux the joint, then bring the torch to it.";
        fixing[player] = w;
        return true;
    }

    /// <summary>Done: the gear and the jewel from the bag become the set gear, or nothing changes.</summary>
    private bool FinishFixing(CombatEntity player, CraftGearFixWork work, out string reason)
    {
        if (!work.Holds(out reason))
            return false;
        InventoryManager inv = InventoryManager.For(player);
        ItemSO gear = ItemDatabase.Item(work.gearId), jewel = ItemDatabase.Item(work.jewelId);
        InventoryItem gearStack = gear != null && inv != null ? Carried(inv, gear) : null;
        InventoryItem jewelStack = jewel != null && inv != null ? Carried(inv, jewel) : null;
        if (gearStack == null || jewelStack == null)
        {
            fixing.Remove(player);
            reason = $"{(gearStack == null ? "The gear" : "The jewel")} is no longer in your bag: the work is stopped.";
            return false;
        }
        CraftSetGear def = CraftSetGearItems.DefinitionFor(gear);
        if (def == null || def.Taken(work.site) || def.jewels.Count >= CraftSetGear.MaxJewels)
        {
            fixing.Remove(player);
            reason = "The gear has changed since the jewel was laid on it: the work is stopped.";
            return false;
        }
        def.jewels.Add(work.Result());
        ItemSO made = CraftSetGearItems.Make(def);
        if (made == null)
        {
            reason = "It cannot be made: the gear or the jewel is not known here.";
            return false;
        }
        // the units taken, in the order the bag gives them back: the gear's wear goes on with it
        List<int> gearValues = GameNet.TradeExchange.UnitDurabilities(gearStack, 1);
        List<int> jewelValues = GameNet.TradeExchange.UnitDurabilities(jewelStack, 1);
        if (inv.ConsumeItem(jewelStack, 1) != 1)
        {
            reason = "The jewel could not be taken from your bag.";
            return false;
        }
        if (inv.ConsumeItem(gearStack, 1) != 1)
        {
            GiveBack(player, inv, jewel, jewelValues);
            reason = "The gear could not be taken from your bag.";
            return false;
        }
        if (inv.AddItem(made, 1, gearValues) > 0)
        {
            GiveBack(player, inv, gear, gearValues);
            GiveBack(player, inv, jewel, jewelValues);
            reason = "There is no room in your bag for it.";
            return false;
        }
        fixing.Remove(player);
        Tell(player, $"{made.Name}: the jewel is {(work.method == CraftGearMethod.Solder ? "soldered" : "riveted")} on {CraftFixedJewel.FixWords(work.Fix)}.");
        return true;
    }

    /// <summary>A unit of the bag's that is not worn (a weapon held in the hand is worn).</summary>
    private static InventoryItem Carried(InventoryManager inv, ItemSO item)
    {
        foreach (InventoryItem s in inv.FindStacks(item))
            if (s != null && !s.isEquipped && s.stackCurrent > 0)
                return s;
        return null;
    }

    /// <summary>Puts an item taken back in the bag - on the ground at the player's feet when the bag is full.</summary>
    private void GiveBack(CombatEntity player, InventoryManager inv, ItemSO item, List<int> values)
    {
        if (item == null || inv.AddItem(item, 1, values) == 0)
            return;
        GameObject who = player != null ? player.gameObject : gameObject;
        Vector3 at = who.transform.position + who.transform.forward * 1.2f + Vector3.up * 0.5f;
        if (ItemHandler.SpawnWorldItem(item, 1, values, at, who) != null)
            inv.ShowMessage($"No room: {item.Name} was dropped.");
        else
            Debug.LogError($"[Crafting] {item.Name} could not be given back (no room and no prefab to drop).", this);
    }
}
