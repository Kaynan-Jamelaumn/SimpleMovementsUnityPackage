using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The kitchen: harvested meat, fat, organs, blood and bones, farm produce and grain cooked by hand over a wood fire - and sausages
/// made at the butcher's bench - with the heat worked out as it really goes (<see cref="CraftHearthWork"/>, <see cref="CraftSausageWork"/>).
/// <list type="bullet">
/// <item><b>The hearth</b>: each cook hangs a pan, a grill or a pot over the fire, lays wood, raises or lowers the vessel, lays food
/// from the bag on it (cut whole, thick, in slices, thin, diced), turns it, rests it, lids and stirs the pot, flicks water on the pan
/// to tell its heat, presses a piece to feel how done it is (as finely as their Cookery practice feels) or cuts it open to look - and
/// serves it when they judge it ready. What the dish is follows from what the heat did: the name, how much it sates, whether germs
/// or trichinae lived through it (<see cref="CraftKitchenServe"/>).</item>
/// <item><b>Seasoning and tasting</b>: salt (and dripping to grease the pan) from the kitchen's own jars when it keeps a larder; any
/// other seasoning - herbs, spices, honey, vinegar, milk - from the bag, a copy opened into the cook's spice box when it runs short
/// and measured as truly as their practice measures. The cook tastes a piece or a spoonful of the pot and is told what it wants; an
/// expert salts it to taste in one go. The pot is skimmed and drained (the whey strained off the curds for fresh cheese).</item>
/// <item><b>Eggs and milk</b> from the farm's animals: an egg boiled in its shell, cracked into the pan or the pot, or beaten
/// (scrambled when stirred as it sets, an omelette when left); milk poured into the pot - it skins, froths up, boils over and
/// catches on the bottom, and with a splash of something sour curdles into fresh cheese.</item>
/// <item><b>The butcher's bench</b>: meat and fat (or blood, fat and grain) laid out, chilled, ground, salted, kneaded, stuffed into
/// cleaned intestines and twisted into links - raw sausages to cook at the hearth.</item>
/// <item><b>The items</b>: food stays in the bag while it cooks - it is only spoken for. Serving takes its copies (their quality,
/// marks and freshness go into the dish) and gives the dish in the same frame (<see cref="CraftDishItems"/>); if it is no longer in
/// the bag (eaten, dropped, traded) it is taken off the fire. Stopping, walking away or leaving leaves the food raw in the bag, as it
/// was - nothing is lost or doubled by a crash. The fire's wood comes from the bag unless the station's fuel is free; salt is the
/// kitchen's own.</item>
/// <item><b>Time</b>: kitchen time runs <see cref="KitchenPace"/> times faster than real time (a pace for play). The fire burns and
/// the food cooks whether or not the cook is watching.</item>
/// <item><b>The screen</b>: what the cook can see and measure (<see cref="CraftKitchenView"/>) goes to their screen four times a
/// second while they cook (to a player on another machine through the station's network side). Only a station with a thermometer
/// shows temperatures.</item>
/// </list>
/// </summary>
public partial class CraftStation
{
    [Header("Kitchen")]
    [Tooltip("This station is a kitchen too: a hearth where each cook hangs a pan, a grill or a pot over a wood fire, and (with the " +
             "Butcher's Bench) a bench with a grinder, a cold box and a stuffer for sausages. A kitchen needs no Crafting tools of its own.")]
    [SerializeField] private bool kitchen;
    [Tooltip("The kitchen's butcher's bench: sausages are made there (grinding, salt, kneading, stuffing, links).")]
    [SerializeField] private bool butchersBench = true;
    [Tooltip("A cold box (a cellar, a box of snow) by the bench: the mix can be chilled back down between steps. Without one it only warms.")]
    [SerializeField] private bool coldBox = true;
    [Tooltip("The kitchen's own jars: salt, and dripping to grease a pan, at hand at the hearth for nothing. Off: salt and cooking " +
             "fat come from the cook's bag like any other seasoning.")]
    [SerializeField] private bool larder = true;
    [Tooltip("Kitchen seconds that go by in one real second: at 10 a steak's eight minutes take 48 real seconds and a three-hour " +
             "braise 18 minutes. A pace for play, not a measurement (1 = real time): the heat, browning, germs and tenderness all " +
             "follow kitchen time.")]
    [SerializeField, Range(1f, 60f)] private float kitchenPace = 10f;

    private const float KitchenSyncSeconds = 0.25f;
    private const int KitchenEventsKept = 12;

    private readonly Dictionary<CombatEntity, CraftHearthWork> hearths = new Dictionary<CombatEntity, CraftHearthWork>();
    private readonly Dictionary<CombatEntity, string> hearthSaid = new Dictionary<CombatEntity, string>();
    private readonly Dictionary<CombatEntity, CraftSausageWork> benches = new Dictionary<CombatEntity, CraftSausageWork>();
    private readonly Dictionary<CombatEntity, string[]> kitchenSent = new Dictionary<CombatEntity, string[]>();
    private readonly Dictionary<CombatEntity, SpiceBox> spiceBoxes = new Dictionary<CombatEntity, SpiceBox>();
    private readonly List<CombatEntity> cooksScratch = new List<CombatEntity>();
    private string mirrorHearth = "", mirrorBench = "";
    private float kitchenSyncTimer;

    /// <summary>What this machine's player's screen shows of their cooking here changed.</summary>
    public event Action KitchenChanged;

    /// <summary>Is this station a kitchen (a hearth)?</summary>
    public bool IsKitchen => kitchen;
    /// <summary>Has the kitchen a butcher's bench (sausages)?</summary>
    public bool HasButchersBench => kitchen && butchersBench;
    /// <summary>Has the butcher's bench a cold box to chill the mix?</summary>
    public bool HasColdBox => kitchen && butchersBench && coldBox;
    /// <summary>Does the kitchen keep its own salt and dripping (free at the hearth)?</summary>
    public bool HasLarder => kitchen && larder;
    /// <summary>Kitchen seconds in a real second.</summary>
    public float KitchenPace => kitchenPace;
    private double KitchenAmbient => workshop != null ? workshop.Ambient : 20.0;

    /// <summary>Where the rules run: <paramref name="player"/>'s vessel on the fire here (null when none).</summary>
    public CraftHearthWork HearthFor(CombatEntity player) =>
        !ReferenceEquals(player, null) && hearths.TryGetValue(player, out CraftHearthWork w) ? w : null;

    /// <summary>Where the rules run: <paramref name="player"/>'s batch on the butcher's bench here (null when none).</summary>
    public CraftSausageWork BenchFor(CombatEntity player) =>
        !ReferenceEquals(player, null) && benches.TryGetValue(player, out CraftSausageWork w) ? w : null;

    /// <summary>
    /// What <paramref name="player"/>'s screen shows of their work at the hearth (<paramref name="bench"/> 0) or the butcher's bench (1);
    /// null when there is none. A client knows only its own player's.
    /// </summary>
    public CraftKitchenView KitchenView(CombatEntity player, int bench)
    {
        if (RulesHere)
        {
            bool thermometer = HasInstrument(CraftInstruments.Thermometer);
            int scale = Mathf.Max(1, Mathf.RoundToInt(kitchenPace));
            if (bench == 1)
            {
                CraftSausageWork s = BenchFor(player);
                return s != null ? CraftKitchenView.Of(s, thermometer, scale) : null;
            }
            CraftHearthWork h = HearthFor(player);
            return h != null
                ? CraftKitchenView.Of(h, thermometer, hearthSaid.TryGetValue(player, out string said) ? said : "", scale, Mastery(player, CraftDiscipline.Cookery))
                : null;
        }
        string text = bench == 1 ? mirrorBench : mirrorHearth;
        return CraftKitchenView.TryDecode(text, out CraftKitchenView v) && v.bench == bench ? v : null;
    }

    /// <summary>Client: the server's word on this machine's player's cooking here ("-0"/"-1": nothing at the hearth/the bench).</summary>
    public void ShowKitchen(string state)
    {
        if (state == null || state.Length > CraftKitchenView.MaxChars)
            return;
        if (state == "-0")
            mirrorHearth = "";
        else if (state == "-1")
            mirrorBench = "";
        else if (CraftKitchenView.TryDecode(state, out CraftKitchenView v))
        {
            if (v.bench == 1) mirrorBench = state;
            else mirrorHearth = state;
        }
        else
            return;
        KitchenChanged?.Invoke();
    }

    // ------------------------------------------------------------------ time
    /// <summary>Where the rules run, every frame: the fires burn and the food cooks; the cooks' screens follow.</summary>
    private void TickKitchen(float dt)
    {
        if (!kitchen || hearths.Count == 0 && benches.Count == 0)
            return;
        // a long frame (a hitch, a pause in the editor) does not throw the food a long way ahead at once
        double seconds = Math.Min(dt, 0.25f) * kitchenPace;
        foreach (CraftHearthWork w in hearths.Values)
        {
            w.Advance(seconds);
            if (w.events.Count > KitchenEventsKept)
                w.events.RemoveRange(0, w.events.Count - KitchenEventsKept);
        }
        foreach (CraftSausageWork s in benches.Values)
            if (s.begun) s.Wait(seconds); // the mix warms while it sits out
        kitchenSyncTimer += dt;
        if (kitchenSyncTimer < KitchenSyncSeconds)
            return;
        kitchenSyncTimer = 0f;
        cooksScratch.Clear();
        foreach (CombatEntity p in hearths.Keys) cooksScratch.Add(p);
        foreach (CombatEntity p in benches.Keys)
            if (!hearths.ContainsKey(p)) cooksScratch.Add(p);
        foreach (CombatEntity p in cooksScratch)
        {
            if (p == null)
                ForgetCook(p); // the player's object is gone
            else
                SyncKitchen(p, false);
        }
    }

    /// <summary>Where the rules run: the cook's screen is told what their work is like now (<paramref name="force"/>: even when unchanged).</summary>
    private void SyncKitchen(CombatEntity player, bool force = true)
    {
        if (player == null || !kitchen)
            return;
        if (CardTable.IsLocalPlayer(player))
        {
            KitchenChanged?.Invoke();
            return;
        }
        if (Net == null)
            return;
        if (!kitchenSent.TryGetValue(player, out string[] sent))
            kitchenSent[player] = sent = new string[2];
        for (int bench = 0; bench < 2; bench++)
        {
            CraftKitchenView v = KitchenView(player, bench);
            string state = v != null ? v.Encode() : "-" + bench;
            if (state.Length > CraftKitchenView.MaxChars || !force && sent[bench] == state)
                continue;
            sent[bench] = state;
            Net.SendKitchen(player, state);
        }
    }

    /// <summary>The player left: their work goes. What was not served is still raw in their bag; food already taken from it (fat poured off its piece) is served onto the station.</summary>
    private void ForgetCook(CombatEntity player)
    {
        if (ReferenceEquals(player, null))
            return;
        if (hearths.TryGetValue(player, out CraftHearthWork w))
        {
            foreach (CraftCookPiece p in w.pieces)
                if (p.source != null && p.source.taken && p.food.kind != CraftFoodKind.Bone)
                    DropAtStation(CraftKitchenServe.ServePiece(p, w.vessel, InWater(w), Fried(w), w));
        }
        hearths.Remove(player);
        hearthSaid.Remove(player);
        benches.Remove(player);
        kitchenSent.Remove(player);
        spiceBoxes.Remove(player);
    }

    // ------------------------------------------------------------------ requests
    private bool Cook(CombatEntity player, CraftRequest r, out string reason)
    {
        reason = "";
        if (player == null)
        {
            reason = "Nobody is working here.";
            return false;
        }
        if (!kitchen)
        {
            reason = "This is no kitchen: food is cooked at a hearth.";
            return false;
        }
        var step = (CraftCookStep)r.i0;
        bool ok = CraftKitchenSteps.AtBench(step) ? AtBench(player, step, r, out reason) : AtHearth(player, step, r, out reason);
        SyncKitchen(player);
        return ok;
    }

    private bool AtHearth(CombatEntity player, CraftCookStep step, in CraftRequest r, out string reason)
    {
        reason = "";
        if (step == CraftCookStep.Begin)
        {
            if (hearths.ContainsKey(player))
            {
                reason = "Your vessel is on the fire already: take it off first to change it.";
                return false;
            }
            var vessel = (CraftCookVessel)Math.Max(0, Math.Min(2, r.i1));
            var w = new CraftHearthWork(vessel, KitchenAmbient);
            hearths[player] = w;
            OpenSpiceBox(player, w);
            hearthSaid[player] = $"The {VesselWord(vessel)} hangs over the hearth: lay wood and light the fire, then lay the food on.";
            return true;
        }
        CraftHearthWork work = HearthFor(player);
        if (work == null)
        {
            reason = step == CraftCookStep.Cancel ? "Nothing of yours is on the fire." : "Hang a pan, a grill or a pot over the hearth first.";
            return false;
        }
        bool needsPiece = step == CraftCookStep.Flip || step == CraftCookStep.Rest || step == CraftCookStep.Poke || step == CraftCookStep.CutOpen || step == CraftCookStep.ServePiece;
        if (needsPiece && (r.i1 < 0 || r.i1 >= work.pieces.Count))
        {
            reason = "There is no such piece.";
            return false;
        }
        bool pieceOrPot = step == CraftCookStep.Season || step == CraftCookStep.Taste || step == CraftCookStep.SeasonToTaste;
        if (pieceOrPot && r.i1 != CraftKitchenSteps.WholePot && (r.i1 < 0 || r.i1 >= work.pieces.Count))
        {
            reason = "There is no such piece.";
            return false;
        }
        string said;
        switch (step)
        {
            case CraftCookStep.Place:
                if (!PlaceFood(player, work, r, out said, out reason))
                    return false;
                break;
            case CraftCookStep.Wood:
                if (!LayWood(player, work, r.id, out said, out reason))
                    return false;
                break;
            case CraftCookStep.Hang:
                work.Hang(r.a);
                said = $"The {VesselWord(work.vessel)} hangs {work.height * 100:0} cm above the embers.";
                break;
            case CraftCookStep.Flip: said = work.Flip(r.i1); break;
            case CraftCookStep.Rest: said = work.Rest(r.i1); break;
            case CraftCookStep.Lid:
                if (work.vessel == CraftCookVessel.Grill)
                {
                    reason = "A grill has no lid.";
                    return false;
                }
                said = work.Lid(r.flag);
                break;
            case CraftCookStep.Water:
                if (work.vessel != CraftCookVessel.Pot)
                {
                    reason = work.vessel == CraftCookVessel.Pan ? "Water in a hot pan would only spit: that is for the pot." : "Not on the grill.";
                    return false;
                }
                if (!waterSource)
                {
                    reason = "There is no water here.";
                    return false;
                }
                said = work.AddWater(r.a);
                break;
            case CraftCookStep.Stir: said = work.Stir(); break;
            case CraftCookStep.Drop: said = work.WaterDrop(); break;
            case CraftCookStep.Poke: said = work.Poke(r.i1, Mastery(player, CraftDiscipline.Cookery)); break;
            case CraftCookStep.CutOpen: said = work.CutOpen(r.i1); break;
            case CraftCookStep.ServePiece:
                if (!ServeOne(player, work, r.i1, out said, out reason))
                    return false;
                break;
            case CraftCookStep.ServePot:
                if (!ServeWholePot(player, work, out said, out reason))
                    return false;
                break;
            case CraftCookStep.ServeFat:
                if (!PourOffFat(player, work, out said, out reason))
                    return false;
                break;
            case CraftCookStep.Season:
                if (!SeasonIt(player, work, r, out said, out reason))
                    return false;
                break;
            case CraftCookStep.Taste:
                if (!work.CanTaste(r.i1, out reason))
                    return false;
                said = work.Taste(r.i1, Mastery(player, CraftDiscipline.Cookery));
                break;
            case CraftCookStep.SeasonToTaste:
                if (!SaltToTaste(player, work, r.i1, out said, out reason))
                    return false;
                break;
            case CraftCookStep.Skim: said = work.Skim(); break;
            case CraftCookStep.Drain: said = work.Drain(); break;
            case CraftCookStep.Cancel:
            {
                InventoryManager inv = InventoryManager.For(player);
                int served = 0;
                foreach (CraftCookPiece p in work.pieces)
                    if (p.source != null && p.source.taken && p.food.kind != CraftFoodKind.Bone)
                    {
                        // already out of the bag (its fat poured off): it comes off the fire as it is (spent bones are thrown out)
                        GiveDish(player, inv, CraftKitchenServe.ServePiece(p, work.vessel, InWater(work), Fried(work), work), out _);
                        served++;
                    }
                KeepSpiceBox(player, work);
                hearths.Remove(player);
                hearthSaid.Remove(player);
                Tell(player, served > 0 ? "You take everything off the fire; what was already cooked out of your bag goes back in as it is." : "You take everything off the fire: the food is still raw in your bag.");
                return true;
            }
            default:
                reason = "There is no such work at the hearth.";
                return false;
        }
        hearthSaid[player] = said ?? "";
        return true;
    }

    private static string VesselWord(CraftCookVessel v) => v == CraftCookVessel.Grill ? "grill" : v == CraftCookVessel.Pot ? "pot" : "pan";
    private static bool InWater(CraftHearthWork w) => w.vessel == CraftCookVessel.Pot && w.water > 0.05;
    private static bool Fried(CraftHearthWork w) => w.vessel == CraftCookVessel.Pot && w.water <= 0.05 && w.fatPool > 0.05;

    /// <summary>Food from the bag laid in or on the vessel: spoken for, not yet taken.</summary>
    private bool PlaceFood(CombatEntity player, CraftHearthWork work, in CraftRequest r, out string said, out string reason)
    {
        said = "";
        InventoryManager inv = InventoryManager.For(player);
        ItemSO item = r.item != null ? r.item : ItemDatabase.Item(r.itemId);
        if (!KitchenIngredient(item, out CraftKitchenIngredient ing, out CraftFoodProfile profile, out reason))
            return false;
        int count = Math.Max(1, Math.Min(20, r.count));
        int free = inv != null ? CarriedCount(inv, item) - Claimed(player, ing.itemId) : 0;
        if (free < count)
        {
            reason = free <= 0 ? $"You have no {item.Name} in your bag that is not on the fire already." : $"You have only {free} {item.Name} in your bag that is not on the fire already.";
            return false;
        }
        var cut = (CraftCut)Math.Max(0, Math.Min((int)CraftCut.Beaten, r.i1));
        if (profile.kind == CraftFoodKind.Sausage)
            cut = CraftCut.Link;
        else if (cut == CraftCut.Link)
        {
            reason = "Only a sausage is cooked as a link.";
            return false;
        }
        // the copies on top of the bag's stacks tell whether it is soiled (a torn gut, a rotten piece): germs all through it
        if (Soiled(inv, item, count))
        {
            profile.germs += CraftKitchenServe.SoiledGerms;
            profile.throughout = true;
        }
        double quality = TopQuality(inv, item);
        CraftCookPiece piece = CraftCookPiece.Raw(ing.itemId, item.Name, count, profile, Math.Max(0.01, ing.weight) * count, cut, KitchenAmbient, quality);
        piece.source = ing;
        if (!work.CanPlace(piece, out reason))
            return false;
        work.Place(piece);
        said = work.vessel == CraftCookVessel.Pot
            ? $"{Count(count, item.Name)} into the pot."
            : $"{Count(count, item.Name)} laid on the {VesselWord(work.vessel)}.";
        return true;
    }

    private static string Count(int n, string name) => n == 1 ? name : $"{n} × {name}";

    /// <summary>An armful of wood on the fire: the station's own when its fuel is free, else a fuel from the bag (firewood, planks, logs).</summary>
    private bool LayWood(CombatEntity player, CraftHearthWork work, string fuelId, out string said, out string reason)
    {
        said = "";
        reason = "";
        if (work.fire.fuel >= CraftKitchenFire.MostWood - 0.01)
        {
            reason = "The hearth is stacked as full as it goes.";
            return false;
        }
        string id = null;
        if (!FreeFuel)
        {
            id = string.IsNullOrEmpty(fuelId) ? KitchenWood() : fuelId;
            if (id == null || Rules.Fuel(id) == null)
            {
                reason = "That does not burn here.";
                return false;
            }
            if (!HaveSupply(player, id, 1, out reason))
                return false;
        }
        said = work.AddWood();
        if (id != null)
            UseSupply(player, id, 1, out _);
        return true;
    }

    /// <summary>The fuel a hearth burns from the bag: firewood (any wood), else the first fuel of the rules.</summary>
    private string KitchenWood()
    {
        CraftRules rules = Rules;
        if (rules?.Fuels == null || rules.Fuels.Length == 0)
            return null;
        foreach (CraftFuel f in rules.Fuels)
            if (f.burnsAnyWood) return f.id;
        return rules.Fuels[0].id;
    }

    // ------------------------------------------------------------------ seasoning
    /// <summary>Copies opened into the spice box in one step at the most (a jug of milk is a litre; a pinch of salt one copy).</summary>
    private const int MostOpenedAtOnce = 20;
    /// <summary>Salt an expert opens into the box before salting to taste when the kitchen keeps none: enough for a big pot (a tuning value).</summary>
    private const double EnoughSalt = 30;

    /// <summary>
    /// A cook's spice box at this hearth while no vessel of theirs is on the fire: what was opened into it stays at hand when they
    /// change the vessel, and goes when they leave the game (<see cref="ForgetCook"/>).
    /// </summary>
    private sealed class SpiceBox
    {
        public readonly Dictionary<string, double> grams = new Dictionary<string, double>(StringComparer.Ordinal);
        public readonly Dictionary<string, CraftBoxSource> from = new Dictionary<string, CraftBoxSource>(StringComparer.Ordinal);
    }

    private void KeepSpiceBox(CombatEntity player, CraftHearthWork work)
    {
        if (ReferenceEquals(player, null) || work == null || work.box.Count == 0)
            return;
        var kept = new SpiceBox();
        foreach (KeyValuePair<string, double> kv in work.box) kept.grams[kv.Key] = kv.Value;
        foreach (KeyValuePair<string, CraftBoxSource> kv in work.boxFrom) kept.from[kv.Key] = kv.Value;
        spiceBoxes[player] = kept;
    }

    private void OpenSpiceBox(CombatEntity player, CraftHearthWork work)
    {
        if (ReferenceEquals(player, null) || work == null || !spiceBoxes.TryGetValue(player, out SpiceBox kept))
            return;
        spiceBoxes.Remove(player);
        foreach (KeyValuePair<string, double> kv in kept.grams)
            work.Fill(kv.Key, kv.Value, kept.from.TryGetValue(kv.Key, out CraftBoxSource f) ? f : null);
    }

    /// <summary>
    /// The seasoning <paramref name="item"/> is, by its name, its crop's or its animal product's (null for anything else).
    /// </summary>
    public static CraftSeasoning SeasoningOf(ItemSO item)
    {
        if (item == null)
            return null;
        string other = "";
        if (item is ProduceFoodSO produce)
            other = produce.SpeciesId ?? "";
        else if (item is IAnimalProductItem product)
            other = product.ProductId ?? "";
        return CraftSeasonings.Find(item.Name, other);
    }

    /// <summary>
    /// Seasoning on a piece or the pot (<see cref="CraftCookStep.Season"/>): from the bag - a copy opened into the cook's spice box
    /// when it runs short, and what is used taken out of the box - or, with no item, what is open in the box (by its seasoning's
    /// id) or the kitchen's own salt and dripping when it keeps a larder. Measured as truly as the cook's Cookery practice measures.
    /// </summary>
    private bool SeasonIt(CombatEntity player, CraftHearthWork work, in CraftRequest r, out string said, out string reason)
    {
        said = "";
        reason = "";
        double skill = Mastery(player, CraftDiscipline.Cookery);
        ItemSO item = r.item != null ? r.item : string.IsNullOrEmpty(r.itemId) ? null : ItemDatabase.Item(r.itemId);
        if (item == null)
        {
            if (!string.IsNullOrEmpty(r.itemId))
            {
                reason = "There is no such seasoning.";
                return false;
            }
            // what is open in the spice box (by its seasoning's id), else the kitchen's own salt or dripping
            CraftSeasoning open = CraftSeasonings.Get(string.IsNullOrEmpty(r.id) ? CraftSeasonings.Salt : r.id);
            if (open != null && work.InBox(open.id) > 0)
            {
                said = work.Season(open, Math.Min(Math.Max(0.05, r.a), work.InBox(open.id)), r.i1, skill, out double fromBox, work.InBox(open.id));
                work.Spend(open.id, fromBox);
                return true;
            }
            bool own = open != null && (open.id == CraftSeasonings.Salt || open.id == CraftSeasonings.Dripping);
            if (!own)
            {
                reason = open != null ? $"There is no {open.name} open in your spice box: choose it from your bag." : "There is no such seasoning.";
                return false;
            }
            if (!HasLarder)
            {
                reason = "This kitchen keeps no salt or fat of its own: season from your bag.";
                return false;
            }
            said = work.Season(open, r.a, r.i1, skill, out _);
            return true;
        }
        CraftSeasoning s = SeasoningOf(item);
        if (s == null)
        {
            reason = $"{item.Name} is not a seasoning.";
            return false;
        }
        if (s.poison)
        {
            reason = s.refusal;
            return false;
        }
        double want = Math.Max(0.05, r.a);
        if (!OpenInto(player, work, item, s, want, out reason))
            return false;
        said = work.Season(s, Math.Min(want, work.InBox(s.id)), r.i1, skill, out double used, work.InBox(s.id));
        work.Spend(s.id, used);
        return true;
    }

    /// <summary>An expert tastes and salts in one go (<see cref="CraftHearthWork.SeasonToTaste"/>): the kitchen's own salt, or salt from the cook's spice box.</summary>
    private bool SaltToTaste(CombatEntity player, CraftHearthWork work, int target, out string said, out string reason)
    {
        said = "";
        reason = "";
        double skill = Mastery(player, CraftDiscipline.Cookery);
        if (skill < CraftSenses.Expert)
        {
            reason = "Only an expert cook seasons by taste in one go: taste it, then salt it.";
            return false;
        }
        CraftSeasoning salt = CraftSeasonings.Get(CraftSeasonings.Salt);
        if (!HasLarder)
        {
            ItemSO item = SeasoningInBag(player, salt);
            if (item != null && work.InBox(salt.id) < EnoughSalt)
                OpenInto(player, work, item, salt, EnoughSalt, out _);
            if (work.InBox(salt.id) <= 0)
            {
                reason = "You have no salt, and this kitchen keeps none of its own.";
                return false;
            }
        }
        said = work.SeasonToTaste(target, skill, out double used, HasLarder ? double.PositiveInfinity : work.InBox(salt.id));
        if (!HasLarder)
            work.Spend(salt.id, used);
        return true;
    }

    /// <summary>An item in the bag that is the seasoning <paramref name="s"/> (null when there is none).</summary>
    private static ItemSO SeasoningInBag(CombatEntity player, CraftSeasoning s)
    {
        InventoryManager inv = InventoryManager.For(player);
        if (inv == null || s == null)
            return null;
        var bag = new List<InventoryItem>();
        inv.GetBagItems(bag);
        foreach (InventoryItem it in bag)
        {
            ItemSO item = it != null && !it.isEquipped && it.stackCurrent > 0 ? it.itemScriptableObject : null;
            if (item != null && SeasoningOf(item)?.id == s.id)
                return item;
        }
        return null;
    }

    /// <summary>
    /// Opens copies of <paramref name="item"/> from the bag into the cook's spice box, a copy at a time (a copy gives its weight:
    /// a jug of milk a litre), until it holds <paramref name="want"/> grams of <paramref name="s"/>, the jar is full or the bag has
    /// no more that is not on the fire. False only when there is none of it at all to season with.
    /// </summary>
    private bool OpenInto(CombatEntity player, CraftHearthWork work, ItemSO item, CraftSeasoning s, double want, out string reason)
    {
        reason = "";
        InventoryManager inv = InventoryManager.For(player);
        string id = ItemDatabase.Id(item);
        double perCopy = Math.Max(1.0, item.Weight * 1000.0);
        for (int opened = 0; opened < MostOpenedAtOnce && work.InBox(s.id) < want; opened++)
        {
            if (inv == null || string.IsNullOrEmpty(id) || CarriedCount(inv, item) - Claimed(player, id) <= 0)
                break;
            if (work.InBox(s.id) > 0 && work.InBox(s.id) + perCopy > CraftHearthWork.MostOfASpice)
                break; // the jar is as full as it goes
            if (!work.box.ContainsKey(s.id) && work.box.Count >= CraftHearthWork.MostSpices)
            {
                reason = "Your spice box holds a dozen kinds already: use one up first.";
                return false;
            }
            var ing = new CraftKitchenIngredient
            {
                itemId = id, name = item.Name, weight = Math.Max(0.01, item.Weight), value = Math.Max(0.01, item.Price),
                lifeMinutes = HarvestAging.Perishes(item) ? HarvestAging.LifeMinutes(item) : 0,
            };
            if (item is ConsumableSO c && c.Effects != null)
                foreach (ConsumableEffect e in c.Effects)
                    if (e != null && e.effectType == ConsumableEffectType.Food) ing.food += Math.Max(0, e.amount);
            if (!TakeCopies(inv, ing, 1))
                break;
            int code = ing.codes.Count > 0 ? ing.codes[0] : 0;
            work.Fill(s.id, perCopy, new CraftBoxSource
            {
                itemId = id, name = (item.Name ?? "").ToLowerInvariant(),
                foodPerKg = ing.food / ing.weight, valuePerKg = ing.value / ing.weight, lifeMinutes = ing.lifeMinutes,
                quality = code != 0 ? HarvestItemCode.QualityOf(code) : 0.6,
            });
        }
        if (work.InBox(s.id) <= 0)
        {
            reason = $"You have no {item.Name} in your bag to season with.";
            return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ serving
    private bool ServeOne(CombatEntity player, CraftHearthWork work, int index, out string said, out string reason)
    {
        said = "";
        CraftCookPiece p = work.pieces[index];
        if (!CraftKitchenServe.Ready(p, out reason))
            return false;
        InventoryManager inv = InventoryManager.For(player);
        if (inv == null)
        {
            reason = "You have no bag to put it in.";
            return false;
        }
        if (!TakeCopies(inv, p.source, p.count))
        {
            work.pieces.RemoveAt(index);
            reason = $"{p.name} is no longer in your bag: it is taken off the fire.";
            return false;
        }
        CraftDishServing s = CraftKitchenServe.ServePiece(p, work.vessel, InWater(work), Fried(work), work);
        if (!GiveDish(player, inv, s, out reason))
        {
            GiveRawBack(player, inv, p.source);
            return false;
        }
        work.pieces.RemoveAt(index);
        said = "You serve " + s.said;
        Tell(player, said);
        CraftKnowledge.For(player)?.Cooked(s);
        return true;
    }

    private bool ServeWholePot(CombatEntity player, CraftHearthWork work, out string said, out string reason)
    {
        said = "";
        if (!CraftKitchenServe.PotReady(work, out reason))
            return false;
        InventoryManager inv = InventoryManager.For(player);
        if (inv == null)
        {
            reason = "You have no bag to put it in.";
            return false;
        }
        var pieces = new List<CraftCookPiece>();
        foreach (CraftCookPiece p in work.pieces)
            if (!p.resting) pieces.Add(p);
        if (!TakeAll(player, inv, work, pieces, "the pot", out reason))
            return false;
        CraftDishServing s = CraftKitchenServe.ServePot(work);
        if (!GiveDish(player, inv, s, out reason))
        {
            foreach (CraftCookPiece p in pieces) GiveRawBack(player, inv, p.source);
            return false;
        }
        foreach (CraftCookPiece p in pieces)
            work.pieces.Remove(p);
        work.Emptied(); // the liquid, its salt and scents, its scum went out with the bowls
        said = "You ladle out " + s.said;
        Tell(player, said);
        CraftKnowledge.For(player)?.Cooked(s);
        return true;
    }

    private bool PourOffFat(CombatEntity player, CraftHearthWork work, out string said, out string reason)
    {
        said = "";
        if (!CraftKitchenServe.FatReady(work, out reason))
            return false;
        InventoryManager inv = InventoryManager.For(player);
        if (inv == null)
        {
            reason = "You have no bag to put it in.";
            return false;
        }
        // the fat is what the pieces gave: they are taken from the bag now (what is left of them is served later)
        var gave = new List<CraftCookPiece>();
        foreach (CraftCookPiece p in work.pieces)
            if ((p.RenderedShare - p.poured) * p.mass * p.food.fat > 1e-4) gave.Add(p);
        if (!TakeAll(player, inv, work, gave, "the fire", out reason))
            return false;
        CraftDishServing s = CraftKitchenServe.ServeFat(work);
        if (!GiveDish(player, inv, s, out reason))
            return false; // the pieces stay taken: they are served (or come off as they are) later
        CraftKitchenServe.PourOff(work);
        said = s.said;
        Tell(player, said);
        CraftKnowledge.For(player)?.Cooked(s);
        return true;
    }

    /// <summary>
    /// Takes the copies of every piece of <paramref name="pieces"/> not yet taken - all of them, or none: a piece whose food is no
    /// longer in the bag is taken off <paramref name="where"/> and nothing else changes.
    /// </summary>
    private bool TakeAll(CombatEntity player, InventoryManager inv, CraftHearthWork work, List<CraftCookPiece> pieces, string where, out string reason)
    {
        reason = "";
        var need = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (CraftCookPiece p in pieces)
            if (p.source != null && !p.source.taken)
                need[p.source.itemId] = (need.TryGetValue(p.source.itemId, out int n) ? n : 0) + p.count;
        foreach (KeyValuePair<string, int> kv in need)
        {
            ItemSO item = ItemDatabase.Item(kv.Key);
            if (item != null && CarriedCount(inv, item) >= kv.Value)
                continue;
            string name = item != null ? item.Name : "Some of the food";
            work.pieces.RemoveAll(p => p.source != null && !p.source.taken && p.source.itemId == kv.Key);
            reason = $"{name} is no longer in your bag: it is taken off {where}.";
            return false;
        }
        foreach (CraftCookPiece p in pieces)
            if (p.source != null && !p.source.taken && !TakeCopies(inv, p.source, p.count))
            {
                reason = "The food could not be taken from your bag.";
                return false;
            }
        return true;
    }

    /// <summary>The dish goes into the bag (on the ground at the cook's feet for what does not fit). False when it cannot be made.</summary>
    private bool GiveDish(CombatEntity player, InventoryManager inv, CraftDishServing s, out string reason)
    {
        reason = "";
        ItemSO dish = s != null ? CraftDishItems.Make(s.dish) : null;
        if (dish == null)
        {
            reason = "The dish could not be made (is the Item Database built?).";
            return false;
        }
        int n = s.codes.Count;
        if (n <= 0)
            return true;
        int left = inv != null ? inv.AddItem(dish, n, s.codes) : n;
        if (left > 0)
            DropNear(player, dish, left, s.codes.GetRange(0, Math.Min(left, s.codes.Count)));
        return true;
    }

    /// <summary>Copies taken for a dish that could not be made go back as they were.</summary>
    private void GiveRawBack(CombatEntity player, InventoryManager inv, CraftKitchenIngredient ing)
    {
        if (ing == null || !ing.taken)
            return;
        ItemSO item = ItemDatabase.Item(ing.itemId);
        List<int> bag = ing.bagCodes ?? new List<int>(ing.codes);
        int n = Math.Max(1, bag.Count);
        int left = item != null && inv != null ? inv.AddItem(item, n, bag) : n;
        if (left > 0 && item != null)
            DropNear(player, item, left, bag.GetRange(0, Math.Min(left, bag.Count)));
        ing.taken = false;
        ing.bagCodes = null;
        ing.codes.Clear();
    }

    private void DropNear(CombatEntity player, ItemSO item, int count, List<int> values)
    {
        GameObject who = player != null ? player.gameObject : gameObject;
        Vector3 at = who.transform.position + who.transform.forward * 1.2f + Vector3.up * 0.5f;
        if (ItemHandler.SpawnWorldItem(item, count, values, at, who) != null)
            InventoryManager.For(player)?.ShowMessage($"No room: {item.Name} ×{count} was set down.");
        else
            Debug.LogError($"[Kitchen] {item.Name} ×{count} could not be given (no room and no prefab to drop).", this);
    }

    /// <summary>A dish of a cook who left, set down at the station (its drop point).</summary>
    private void DropAtStation(CraftDishServing s)
    {
        ItemSO dish = s != null ? CraftDishItems.Make(s.dish) : null;
        if (dish == null || s.codes.Count == 0)
            return;
        Vector3 at = dropPoint != null ? dropPoint.position : transform.position + transform.forward * 1f + Vector3.up * 0.5f;
        if (ItemHandler.SpawnWorldItem(dish, s.codes.Count, s.codes, at, gameObject) == null)
            Debug.LogWarning($"[Kitchen] {dish.Name} left on the fire by a cook who left could not be set down (no prefab).", this);
    }

    // ------------------------------------------------------------------ the bag
    /// <summary>Copies of <paramref name="item"/> in the bag (not worn).</summary>
    private static int CarriedCount(InventoryManager inv, ItemSO item)
    {
        int n = 0;
        if (inv == null || item == null)
            return 0;
        foreach (InventoryItem s in inv.FindStacks(item))
            if (s != null && !s.isEquipped) n += Math.Max(0, s.stackCurrent);
        return n;
    }

    /// <summary>Copies of <paramref name="itemId"/> the player's cooking here speaks for (on the fire, not yet taken; laid out on the bench).</summary>
    private int Claimed(CombatEntity player, string itemId)
    {
        int n = 0;
        CraftHearthWork h = HearthFor(player);
        if (h != null)
            foreach (CraftCookPiece p in h.pieces)
                if (p.source != null && !p.source.taken && p.source.itemId == itemId) n += p.count;
        CraftSausageWork b = BenchFor(player);
        if (b != null)
        {
            foreach (CraftSausageInput i in b.parts)
                if (i.source != null && i.source.itemId == itemId) n += i.count;
            if (b.casing != null && b.casing.itemId == itemId) n += b.casings;
        }
        return n;
    }

    /// <summary>
    /// Takes <paramref name="count"/> copies of the ingredient's item from the bag - all, or none - and keeps their values (quality,
    /// marks, freshness) on it for the dish.
    /// </summary>
    private static bool TakeCopies(InventoryManager inv, CraftKitchenIngredient ing, int count)
    {
        if (ing == null)
            return false;
        if (ing.taken)
            return true;
        ItemSO item = ItemDatabase.Item(ing.itemId);
        if (item == null || CarriedCount(inv, item) < count)
            return false;
        var bag = new List<int>(count);
        int left = count;
        foreach (InventoryItem s in inv.FindStacks(item))
        {
            if (left <= 0)
                break;
            if (s == null || s.isEquipped || s.stackCurrent <= 0)
                continue;
            int n = Math.Min(left, s.stackCurrent);
            List<int> values = GameNet.TradeExchange.UnitDurabilities(s, n); // (read before the copies go)
            int took = inv.ConsumeItem(s, n);
            for (int i = 0; i < took && i < values.Count; i++)
                bag.Add(values[i]);
            for (int i = values.Count; i < took; i++)
                bag.Add(0);
            left -= took;
        }
        if (left > 0)
        {
            // could not take them all after all: what was taken goes back as it was
            if (count - left > 0)
                inv.AddItem(item, count - left, bag);
            return false;
        }
        ing.bagCodes = bag;
        ing.codes.Clear();
        foreach (int code in bag)
            ing.codes.Add(KitchenCode(item, code));
        ing.taken = true;
        return true;
    }

    /// <summary>Is any of the copies the bag would give first soiled (gut-shot, contaminated) or rotten?</summary>
    private static bool Soiled(InventoryManager inv, ItemSO item, int count)
    {
        if (inv == null)
            return false;
        int left = count;
        foreach (InventoryItem s in inv.FindStacks(item))
        {
            if (left <= 0)
                break;
            if (s == null || s.isEquipped || s.stackCurrent <= 0)
                continue;
            int n = Math.Min(left, s.stackCurrent);
            foreach (int bagCode in GameNet.TradeExchange.UnitDurabilities(s, n))
            {
                int code = KitchenCode(item, bagCode);
                if (HarvestItemCode.TryDecode(code, out _, out HarvestMarks m) && (m & (HarvestMarks.GutShot | HarvestMarks.Contaminated | HarvestMarks.Spoiled)) != 0)
                    return true;
                if (HarvestItemCode.IsAged(code) && HarvestItemCode.Rules.IsSpoiled(HarvestItemCode.FreshnessOf(code)))
                    return true;
            }
            left -= n;
        }
        return false;
    }

    private static double TopQuality(InventoryManager inv, ItemSO item)
    {
        if (inv != null)
            foreach (InventoryItem s in inv.FindStacks(item))
                if (s != null && !s.isEquipped && s.stackCurrent > 0)
                    return HarvestItemCode.QualityOf(KitchenCode(item, HarvestedItemInfo.CodeOf(s)));
        return HarvestItemCode.UnknownQuality;
    }

    /// <summary>
    /// A copy's value as the kitchen reads it (<see cref="HarvestItemCode"/>): a harvested piece's and a dish's as they are; a farm
    /// crop's quality from its own value (<see cref="AgriItemCode"/>), rotten read as spoiled and overripe as turning; an egg's or a
    /// jug of milk's quality from its product code (<see cref="AnimalItemCode"/>).
    /// </summary>
    public static int KitchenCode(ItemSO item, int code)
    {
        if (item is IAnimalProductItem)
            return AnimalItemCode.TryProduct(code, out float aq, out _) ? HarvestItemCode.Encode(aq, HarvestMarks.None) : 0;
        if (!(item is ProduceFoodSO))
            return code;
        if (!AgriItemCode.TryProduce(code, out float q, out _, out ProduceStage stage, out _))
            return 0; // a bought or looted crop: no value, as an unknown piece
        HarvestMarks marks = stage == ProduceStage.Rotten ? HarvestMarks.Spoiled : stage == ProduceStage.Overripe ? HarvestMarks.Spoiling : HarvestMarks.None;
        return HarvestItemCode.Encode(q, marks);
    }

    // ------------------------------------------------------------------ what can be cooked
    /// <summary>
    /// What <paramref name="item"/> is to the kitchen: an ingredient (what a copy is worth, the words its dish is named with) and the
    /// food it is to the heat. A harvested part the Harvest Database calls food (edible, or used as food: meat, fat, organs, blood),
    /// and bones for broth; farm produce and grain; eggs (milk is poured as a seasoning instead); a raw sausage; with
    /// <paramref name="casing"/>, cleaned intestines as casings
    /// (<see cref="IsCasing"/>) whether or not they are food. False (with the reason) for anything else.
    /// </summary>
    public static bool KitchenIngredient(ItemSO item, out CraftKitchenIngredient ing, out CraftFoodProfile profile, out string why, bool casing = false)
    {
        ing = null;
        profile = null;
        why = "";
        if (item == null)
        {
            why = "There is no such food.";
            return false;
        }
        string id = ItemDatabase.Id(item);
        if (string.IsNullOrEmpty(id) || id.Length > CraftDish.MaxIdLength)
        {
            why = $"{item.Name} is not in the Item Database: it cannot be cooked here.";
            return false;
        }
        ing = new CraftKitchenIngredient
        {
            itemId = id, name = item.Name, weight = Math.Max(0.01, item.Weight), value = Math.Max(0.01, item.Price),
            lifeMinutes = HarvestAging.Perishes(item) ? HarvestAging.LifeMinutes(item) : 0,
        };
        if (item is ConsumableSO c && c.Effects != null)
            foreach (ConsumableEffect e in c.Effects)
            {
                if (e == null) continue;
                if (e.effectType == ConsumableEffectType.Food) ing.food += Math.Max(0, e.amount);
                else if (e.effectType == ConsumableEffectType.Drink) ing.drink += Math.Max(0, e.amount);
            }
        if (item is CookedFoodSO cooked)
        {
            CraftDish d = cooked.Dish;
            bool sausage = d != null && d.method == CraftDishMethod.Fresh && (d.form == CraftDishForm.Sausage || d.form == CraftDishForm.BloodSausage);
            if (!sausage)
            {
                why = $"{item.Name} is cooked already.";
                return false;
            }
            bool blood = d.form == CraftDishForm.BloodSausage;
            ing.meat = d.meat;
            ing.part = "sausage";
            ing.fill = d.fill;
            ing.carrier = d.parasites;
            ing.icon = d.icon;
            // a raw sausage's fat is not written on it: a usual mix's (a quarter fat; a blood sausage a fifth)
            profile = CraftFoodProfiles.ForSausage(blood, blood ? 0.2 : 0.25, d.parasites);
            return true;
        }
        if (item is IHarvestedItem h)
        {
            HarvestMaterial m = HarvestedItemInfo.Material(h, out HarvestAnatomyData a);
            if (m == null)
            {
                why = $"{item.Name} is not known to the Harvest Database.";
                return false;
            }
            return CraftFoodProfiles.ForHarvest(m, a != null ? a.id : h.AnatomyId, a != null ? a.displayName : "", item.Name,
                HarvestItems.TreatmentOf(item).Length > 0, casing, ing, out profile, out why);
        }
        if (item is IAnimalProductItem product)
        {
            // the farm's animals: an egg is cooked as a real egg weighs (a hen's about 50 g); milk is poured, not laid in
            string pid = (product.ProductId ?? "").Trim().ToLowerInvariant();
            string words = ((item.Name ?? "") + " " + pid.Replace('_', ' ')).ToLowerInvariant();
            CraftSeasoning poured = CraftSeasonings.Find(item.Name, pid);
            if (poured != null && poured.pours)
            {
                why = $"{item.Name} is poured into a pot: season the pot with it.";
                return false;
            }
            if (words.Contains("egg"))
            {
                profile = CraftFoodProfiles.ForEgg(words);
                ing.part = words.Contains("duck") ? "duck egg" : words.Contains("goose") ? "goose egg" : "egg";
                ing.weight = CraftEggs.Mass(words);
                return true;
            }
            why = $"{item.Name} is not something to cook.";
            return false;
        }
        if (item is ProduceFoodSO produce)
        {
            PlantSpeciesData sp = AgriItemInfo.Species(produce.SpeciesId);
            ProducePart part = sp != null ? sp.Produce.part : ProducePart.Fruit;
            CraftFoodKind kind = part == ProducePart.Root ? CraftFoodKind.Root
                : part == ProducePart.Leaf || part == ProducePart.Flower ? CraftFoodKind.Leaf
                : part == ProducePart.Grain ? CraftFoodKind.Grain : CraftFoodKind.Fruit;
            profile = CraftFoodProfiles.ForProduce(kind, item.Name + " " + (sp != null ? sp.id : ""));
            ing.part = (item.Name ?? "").Trim().ToLowerInvariant();
            return true;
        }
        why = $"{item.Name} is not something to cook.";
        return false;
    }

    /// <summary>Cleaned intestines (<see cref="CraftFoodProfiles.IsCasing"/>), or an item named a casing: what sausages are stuffed into.</summary>
    public static bool IsCasing(ItemSO item)
    {
        if (item == null)
            return false;
        if ((item.Name ?? "").ToLowerInvariant().Contains("casing"))
            return true;
        return item is IHarvestedItem h && CraftFoodProfiles.IsCasing(HarvestedItemInfo.Material(h, out _));
    }

    // ------------------------------------------------------------------ the butcher's bench
    private bool AtBench(CombatEntity player, CraftCookStep step, in CraftRequest r, out string reason)
    {
        reason = "";
        if (!HasButchersBench)
        {
            reason = "There is no butcher's bench here.";
            return false;
        }
        CraftSausageWork work = BenchFor(player);
        if (step == CraftCookStep.BenchAdd)
            return LayOnBench(player, work, r, out reason);
        if (work == null)
        {
            reason = step == CraftCookStep.BenchCancel ? "Nothing of yours is on the bench." : "Lay meat and fat (or blood, fat and grain) and casings on the bench first.";
            return false;
        }
        if (step == CraftCookStep.BenchCancel)
        {
            benches.Remove(player);
            Tell(player, "You clear the bench: what you laid out is still in your bag.");
            return true;
        }
        if (step == CraftCookStep.BenchBegin)
        {
            if (work.begun)
            {
                reason = "The batch is under way already.";
                return false;
            }
            if (!work.CanBegin(out reason))
                return false;
            work.Begin();
            return true;
        }
        if (!work.begun)
        {
            reason = "Make it a batch first (everything laid out).";
            return false;
        }
        switch (step)
        {
            case CraftCookStep.Chill:
                if (!HasColdBox)
                {
                    reason = "There is no cold box here: work quickly.";
                    return false;
                }
                work.Chill(r.a);
                break;
            case CraftCookStep.Grind: work.Grind(r.i1 == (int)CraftGrindPlate.Fine ? CraftGrindPlate.Fine : CraftGrindPlate.Coarse, r.a); break;
            case CraftCookStep.Salt: work.Salt(r.a); break;
            case CraftCookStep.Mix: work.Mix(r.i1); break;
            case CraftCookStep.Stuff: work.Stuff(r.a); break;
            case CraftCookStep.Link: work.Link(r.a); break;
            case CraftCookStep.BenchFinish:
                return FinishSausages(player, work, out reason);
            default:
                reason = "There is no such work at the bench.";
                return false;
        }
        return true;
    }

    /// <summary>Food from the bag laid out on the bench (spoken for until the links are made).</summary>
    private bool LayOnBench(CombatEntity player, CraftSausageWork work, in CraftRequest r, out string reason)
    {
        reason = "";
        if (work != null && work.begun)
        {
            reason = "The batch is under way: nothing more goes into it.";
            return false;
        }
        InventoryManager inv = InventoryManager.For(player);
        ItemSO item = r.item != null ? r.item : ItemDatabase.Item(r.itemId);
        bool casing = r.i1 == CraftKitchenSteps.CasingPart;
        if (!KitchenIngredient(item, out CraftKitchenIngredient ing, out CraftFoodProfile profile, out reason, casing))
            return false;
        int count = Math.Max(1, Math.Min(20, r.count));
        int free = inv != null ? CarriedCount(inv, item) - Claimed(player, ing.itemId) : 0;
        if (free < count)
        {
            reason = free <= 0 ? $"You have no {item.Name} in your bag that is not laid out already." : $"You have only {free} {item.Name} in your bag that is not laid out already.";
            return false;
        }
        if (casing != IsCasing(item))
        {
            reason = casing ? $"{item.Name} is no casing: sausages go into cleaned intestines." : "Casings are laid out as casings.";
            return false;
        }
        var part = (CraftSausagePart)Math.Max(0, Math.Min((int)CraftSausagePart.Grain, r.i1));
        if (!casing)
        {
            bool fits = part == CraftSausagePart.Lean ? profile.kind == CraftFoodKind.Meat || profile.kind == CraftFoodKind.Organ
                : part == CraftSausagePart.Fat ? profile.kind == CraftFoodKind.Fat
                : part == CraftSausagePart.Blood ? profile.kind == CraftFoodKind.Blood
                : profile.kind == CraftFoodKind.Grain;
            if (!fits)
            {
                reason = part == CraftSausagePart.Lean ? $"{item.Name} is not lean meat." : part == CraftSausagePart.Fat ? $"{item.Name} is not fat."
                    : part == CraftSausagePart.Blood ? $"{item.Name} is not blood." : $"{item.Name} is not grain.";
                return false;
            }
        }
        if (work == null)
            benches[player] = work = new CraftSausageWork { ambient = KitchenAmbient, temperature = KitchenAmbient };
        if (casing)
        {
            if (work.casings > 0 && work.casing.itemId != ing.itemId)
            {
                reason = "Use one kind of casing for a batch.";
                return false;
            }
            work.casing = ing;
            work.casings += count;
            work.said = $"{Count(count, item.Name)} laid out as casings ({work.casings * CraftSausageWork.CasingKg:0.#} kg of filling).";
            return true;
        }
        foreach (CraftSausageInput i in work.parts)
            if (i.part == part && i.source.itemId == ing.itemId)
            {
                i.count += count;
                i.mass += ing.weight * count;
                work.said = $"{Count(count, item.Name)} more on the bench.";
                return true;
            }
        if (work.parts.Count >= CraftSausageWork.MostParts)
        {
            reason = "That is as much as goes into one batch.";
            return false;
        }
        work.parts.Add(new CraftSausageInput { source = ing, part = part, count = count, mass = ing.weight * count });
        work.said = $"{Count(count, item.Name)} laid on the bench.";
        return true;
    }

    /// <summary>Done: everything laid out is taken from the bag and the links go in - or nothing changes.</summary>
    private bool FinishSausages(CombatEntity player, CraftSausageWork work, out string reason)
    {
        if (!work.CanFinish(out reason))
            return false;
        InventoryManager inv = InventoryManager.For(player);
        if (inv == null)
        {
            reason = "You have no bag to put them in.";
            return false;
        }
        int casingsUsed = Math.Max(1, Math.Min(work.casings, (int)Math.Ceiling(work.stuffed / CraftSausageWork.CasingKg - 1e-9)));
        var need = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (CraftSausageInput i in work.parts)
            need[i.source.itemId] = (need.TryGetValue(i.source.itemId, out int n) ? n : 0) + i.count;
        need[work.casing.itemId] = (need.TryGetValue(work.casing.itemId, out int c) ? c : 0) + casingsUsed;
        foreach (KeyValuePair<string, int> kv in need)
        {
            ItemSO item = ItemDatabase.Item(kv.Key);
            if (item == null || CarriedCount(inv, item) < kv.Value)
            {
                reason = $"{(item != null ? item.Name : "Some of it")} is no longer in your bag: bring it back, or clear the bench.";
                return false;
            }
        }
        foreach (CraftSausageInput i in work.parts)
            if (!TakeCopies(inv, i.source, i.count))
            {
                reason = "The meat could not be taken from your bag.";
                return false;
            }
        TakeCopies(inv, work.casing, casingsUsed);
        CraftDishServing s = work.Finish();
        if (!GiveDish(player, inv, s, out reason))
        {
            foreach (CraftSausageInput i in work.parts) GiveRawBack(player, inv, i.source);
            GiveRawBack(player, inv, work.casing);
            return false;
        }
        benches.Remove(player);
        Tell(player, "You take the links off the bench: " + s.said);
        return true;
    }
}
