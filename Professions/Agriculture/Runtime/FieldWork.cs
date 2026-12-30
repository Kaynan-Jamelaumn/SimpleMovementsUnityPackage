using System.Collections.Generic;
using UnityEngine;

/// <summary>What the player has in hand, for working a field in the world (see <see cref="FieldHands"/>).</summary>
public enum HeldKind
{
    /// <summary>Empty hands, or something that does not work the soil (a sword, bread).</summary>
    Nothing,
    /// <summary>A farm tool: hoe, shovel, trowel, dibber, shears, sickle, brush, tweezers, stakes.</summary>
    Tool,
    /// <summary>Seeds of a species.</summary>
    Seeds,
    /// <summary>A soil material: compost, lime, a fertilizer, a treatment, helpers to let go.</summary>
    Material,
    /// <summary>A watering can or a bucket.</summary>
    Water,
    /// <summary>A measuring instrument.</summary>
    Instrument,
}

/// <summary>How a way of working is given: a press, or held down for a while (seconds dug or poured, portions spread).</summary>
public enum FieldHold
{
    None,
    /// <summary>Held: the seconds it was held are the amount (digging, pouring).</summary>
    Seconds,
    /// <summary>Held: one portion more every moment it is held (spreading a material).</summary>
    Portions,
}

/// <summary>Work done on this machine instead of asking the field's rules.</summary>
public enum FieldLocal
{
    None,
    /// <summary>The last reading goes in the notebook.</summary>
    WriteDown,
    /// <summary>A box to write the plant's label in (then a Label request).</summary>
    Mark,
    /// <summary>The notebook and skills (the field window's notebook page).</summary>
    Notebook,
}

/// <summary>The thing in the player's hand, as the field sees it.</summary>
public struct HeldThing
{
    public HeldKind kind;
    /// <summary>The tool (when <see cref="kind"/> is Tool).</summary>
    public FarmToolKind tool;
    /// <summary>Its id for the rules: the species (seeds), the material, the instrument, the container.</summary>
    public string id;
    /// <summary>Shown in hints ("Iron Hoe", "Tomato Seeds").</summary>
    public string name;
    /// <summary>The material (when <see cref="kind"/> is Material; may be null).</summary>
    public SoilAmendmentData material;
    /// <summary>Litres in the container (when Water).</summary>
    public float litres;
    /// <summary>How far poured water spreads, metres (when Water).</summary>
    public float spread;
    /// <summary>How many there are in the stack (seeds, materials, stakes).</summary>
    public int count;

    public static readonly HeldThing Nothing = new HeldThing { kind = HeldKind.Nothing, name = "" };

    public bool Is(FarmToolKind t) => kind == HeldKind.Tool && tool == t;

    /// <summary>The thing in hand from an inventory stack (Nothing for empty hands and things that do not work the soil).</summary>
    public static HeldThing Of(InventoryItem stack)
    {
        ItemSO item = stack != null ? stack.itemScriptableObject : null;
        if (item == null) return Nothing;
        int count = Mathf.Max(0, stack.stackCurrent);
        switch (item)
        {
            case FarmToolSO t:
                return new HeldThing { kind = HeldKind.Tool, tool = t.Kind, id = t.ToolId, name = t.Name, count = count };
            case SeedItemSO s:
                return new HeldThing { kind = HeldKind.Seeds, id = s.SpeciesId, name = s.Name, count = count };
            case SoilAmendmentSO a:
                return new HeldThing { kind = HeldKind.Material, id = a.data != null ? a.data.id : "", material = a.data, name = a.Name, count = count };
            case WaterContainerSO c:
            {
                WaterProfile w = c.Profile(stack);
                return new HeldThing { kind = HeldKind.Water, id = c.ContainerId, name = c.Name, litres = w.litres, spread = w.spread, count = count };
            }
            case SoilInstrumentSO i:
                return new HeldThing { kind = HeldKind.Instrument, id = i.InstrumentId, name = i.Name, count = count };
            default:
                return Nothing;
        }
    }
}

/// <summary>What the player aims at in a field: the spot, the cell, a plant, one of its pieces (fruit, flower, head).</summary>
public struct FieldAim
{
    /// <summary>The aim is on the field's soil (or on one of its plants).</summary>
    public bool onField;
    /// <summary>
    /// Aimed at the ground itself (a hoe, a trowel, seeds): the aim goes past plants to the soil, and <see cref="plant"/>
    /// is only what stands right at the spot. Otherwise plants are aimed at first (hands, shears, a can, an instrument).
    /// </summary>
    public bool ground;
    /// <summary>Field-local ground-plane point (X, Z): the plant's own place when a plant is aimed at (not on the ground).</summary>
    public Vector2 spot;
    /// <summary>The cell under the spot (-1 when none).</summary>
    public int cell;
    /// <summary>The plant aimed at (or the seed at the spot), else null.</summary>
    public PlantState plant;
    /// <summary>The piece of the plant aimed at (a fruit, a flower, a head), else null.</summary>
    public FruitState piece;
    /// <summary>How stony the cell looks (0-1).</summary>
    public float stones;
    /// <summary>The open hole in the cell, cm.</summary>
    public int hole;
    /// <summary>The player can reach the spot.</summary>
    public bool inReach;
    /// <summary>The player's brush carries pollen.</summary>
    public bool pollen;
    /// <summary>A reading waits to be written down.</summary>
    public bool reading;

    public static readonly FieldAim None = new FieldAim { cell = -1 };

    public bool HasPlant => plant != null;
    /// <summary>A plant above the ground (not a seed), alive.</summary>
    public bool Emerged => plant != null && plant.Emerged;
}

/// <summary>One way of working the spot aimed at: what it asks the rules for, and how it is shown.</summary>
public struct FieldChoice
{
    public FarmActionKind kind;
    public int option;
    public string item;
    /// <summary>The piece it is done to (Pick it, Save seeds from it); 0 = the whole plant.</summary>
    public int piece;
    /// <summary>What it is called in the hints ("Till", "Pick", "Pour").</summary>
    public string verb;
    public FieldHold hold;
    /// <summary>It is done to a plant: nothing happens over bare soil.</summary>
    public bool needsPlant;
    /// <summary>Held down, it is done again at each new spot the aim moves to (tilling a row, sowing a row).</summary>
    public bool repeat;
    /// <summary>Done on this machine (the notebook, a label box) instead of asking the rules.</summary>
    public FieldLocal local;
    /// <summary>The ground it works around the spot, metres (the marker's ring; 0 = the cell).</summary>
    public float radius;

    /// <summary>Two choices are the same way of working (to remember the one the player picked).</summary>
    public bool Same(FieldChoice o) => kind == o.kind && option == o.option && local == o.local;
}

/// <summary>
/// Working a field in the world, as rules of thumb a player would expect: what each thing in hand does to the spot aimed
/// at (a hoe tills, seeds are sown, a can pours, shears prune), what the hands do (pick what is aimed at, cover a seed,
/// pull up a dead plant, pick off pests, look), and why something cannot be done there - all from what can be seen, so
/// nothing the rules keep hidden is given away. The rules themselves (<see cref="FarmActions"/>) still decide, on the
/// machine they run on, what comes of it. Pure: no scene, no input (see <see cref="FieldHands"/>).
/// </summary>
public static class FieldWork
{
    /// <summary>Pests this heavy are seen on a plant (the view draws them from here).</summary>
    public const float VisiblePests = 0.12f;

    /// <summary>The ways the thing in hand works the spot (the first is used; Next goes through the others).</summary>
    public static void UseChoices(HeldThing held, FieldAim aim, List<FieldChoice> into)
    {
        into.Clear();
        switch (held.kind)
        {
            case HeldKind.Tool:
                ToolChoices(held, aim, into);
                break;
            case HeldKind.Seeds:
                into.Add(new FieldChoice { kind = FarmActionKind.Sow, item = held.id, verb = "Sow", repeat = true });
                break;
            case HeldKind.Material:
                MaterialChoices(held, aim, into);
                break;
            case HeldKind.Water:
                into.Add(new FieldChoice { kind = FarmActionKind.Water, verb = "Pour", hold = FieldHold.Seconds, radius = Mathf.Max(0.05f, held.spread) });
                break;
            case HeldKind.Instrument:
                into.Add(new FieldChoice { kind = FarmActionKind.Measure, item = held.id, verb = "Measure" });
                break;
        }
    }

    private static void ToolChoices(HeldThing held, FieldAim aim, List<FieldChoice> into)
    {
        var till = new FieldChoice { kind = FarmActionKind.Till, verb = "Till", repeat = true, radius = held.tool == FarmToolKind.Hoe ? 0.3f : 0.22f };
        var stones = new FieldChoice { kind = FarmActionKind.ClearStones, verb = "Clear stones", repeat = true, radius = 0.3f };
        var dig = new FieldChoice { kind = FarmActionKind.Dig, verb = "Dig", hold = FieldHold.Seconds };
        var lift = new FieldChoice { kind = FarmActionKind.HarvestPlant, verb = held.tool == FarmToolKind.Sickle ? "Cut it" : "Lift it", needsPlant = true };
        switch (held.tool)
        {
            case FarmToolKind.Hoe:
                into.Add(till);
                into.Add(stones);
                break;
            case FarmToolKind.Shovel:
                // On a plant the shovel lifts it (roots come up whole); on the soil it digs.
                if (aim.Emerged) into.Add(lift);
                into.Add(dig);
                into.Add(till);
                into.Add(stones);
                if (!aim.Emerged) into.Add(lift);
                break;
            case FarmToolKind.Trowel:
                into.Add(dig);
                into.Add(stones);
                break;
            case FarmToolKind.Dibber:
                into.Add(dig);
                break;
            case FarmToolKind.PruningShears:
                PruneChoices(aim, into);
                break;
            case FarmToolKind.Sickle:
                into.Add(lift);
                PruneChoices(aim, into);
                break;
            case FarmToolKind.PollinationBrush:
            {
                var take = new FieldChoice { kind = FarmActionKind.CollectPollen, verb = "Take pollen", needsPlant = true };
                var give = new FieldChoice { kind = FarmActionKind.Pollinate, verb = aim.pollen ? "Pollinate" : "Brush the flowers", needsPlant = true };
                if (aim.pollen)
                {
                    into.Add(give);
                    into.Add(take);
                }
                else
                {
                    into.Add(take);
                    into.Add(give);
                }
                break;
            }
            case FarmToolKind.Tweezers:
                into.Add(new FieldChoice { kind = FarmActionKind.RemovePests, option = -1, verb = "Pick off pests", needsPlant = true });
                break;
            case FarmToolKind.Stakes:
                into.Add(new FieldChoice { kind = FarmActionKind.Support, verb = "Stake it", needsPlant = true });
                break;
        }
    }

    /// <summary>The six cuts, the usual one for the plant's shape first (woody plants are thinned, soft ones pinched).</summary>
    private static void PruneChoices(FieldAim aim, List<FieldChoice> into)
    {
        PlantShape shape = aim.plant?.data != null ? aim.plant.data.Look.shape : PlantShape.Herb;
        bool woody = shape == PlantShape.Tree || shape == PlantShape.Bush || shape == PlantShape.Vine;
        PruneKind[] order = woody
            ? new[] { PruneKind.Thin, PruneKind.Shape, PruneKind.DeadWood, PruneKind.Diseased, PruneKind.CutBack, PruneKind.Pinch }
            : new[] { PruneKind.Pinch, PruneKind.Shape, PruneKind.Diseased, PruneKind.DeadWood, PruneKind.CutBack, PruneKind.Thin };
        foreach (PruneKind k in order)
            into.Add(new FieldChoice { kind = FarmActionKind.Prune, option = (int)k, verb = AgriText.Prune(k), needsPlant = true });
    }

    private static void MaterialChoices(HeldThing held, FieldAim aim, List<FieldChoice> into)
    {
        SoilAmendmentData a = held.material;
        string item = held.id;
        if (a != null && a.kind == AmendmentKind.Beneficial)
        {
            into.Add(new FieldChoice { kind = FarmActionKind.Amend, item = item, verb = "Let them go", radius = 2.5f });
            return;
        }
        bool soil = a == null || a.TouchesSoil || !a.IsTreatment;
        bool treat = a != null && a.IsTreatment;
        var treatment = new FieldChoice { kind = FarmActionKind.Treat, item = item, verb = "Treat it", radius = 0.45f };
        var wide = new FieldChoice { kind = FarmActionKind.Amend, item = item, option = 0, verb = a != null && a.liquid ? "Pour it out" : "Spread it", hold = FieldHold.Portions, radius = 0.5f };
        var ring = new FieldChoice { kind = FarmActionKind.Amend, item = item, option = 1, verb = "Put it around", hold = FieldHold.Portions, radius = 0.25f };
        var heap = new FieldChoice { kind = FarmActionKind.Amend, item = item, option = 2, verb = "Put it on one spot", hold = FieldHold.Portions, radius = 0.12f };
        if (treat && (aim.Emerged || !soil)) into.Add(treatment);
        if (soil)
        {
            if (aim.Emerged)
            {
                into.Add(ring);
                into.Add(wide);
            }
            else
            {
                into.Add(wide);
                into.Add(ring);
            }
            into.Add(heap);
        }
        if (treat && !aim.Emerged && soil) into.Add(treatment);
    }

    /// <summary>
    /// The ways the hands work the spot (Interact), what fits it best first: write down a reading, pick the piece aimed at,
    /// cover a seed or a hole, pull up a dead plant, harvest a ready plant, pick everything ripe, pick off pests, look -
    /// then the rest (save seeds, pull up, clear stones, mark it, the notebook).
    /// </summary>
    public static void HandChoices(FieldAim aim, List<FieldChoice> into)
    {
        into.Clear();
        PlantState p = aim.plant;
        if (aim.reading) into.Add(new FieldChoice { kind = FarmActionKind.Measure, local = FieldLocal.WriteDown, verb = "Write it down" });
        if (aim.onField)
        {
            if (aim.piece != null && p != null && p.Emerged && Pickable(p, aim.piece))
                into.Add(new FieldChoice { kind = FarmActionKind.Harvest, piece = aim.piece.id, verb = "Pick", needsPlant = true });
            bool openSeed = p != null && p.IsSeed && p.Alive && !p.covered;
            if (openSeed || aim.hole > 0)
                into.Add(new FieldChoice { kind = FarmActionKind.Cover, verb = openSeed ? "Cover the seed" : "Fill the hole" });
            if (p != null && !p.Alive)
                into.Add(new FieldChoice { kind = FarmActionKind.Uproot, verb = "Clear it away", needsPlant = true });
            if (p != null && p.Emerged && ReadyWhole(p))
                into.Add(new FieldChoice { kind = FarmActionKind.HarvestPlant, verb = HarvestVerb(p), needsPlant = true });
            if (p != null && p.Emerged && !OnePiece(p) && PickableCount(p) > 0)
                into.Add(new FieldChoice { kind = FarmActionKind.Harvest, piece = 0, verb = "Pick everything", needsPlant = true });
            if (p != null && p.Emerged && HasVisiblePests(p))
                into.Add(new FieldChoice { kind = FarmActionKind.RemovePests, option = -1, verb = "Pick off pests", needsPlant = true });
        }
        into.Add(new FieldChoice { kind = FarmActionKind.Inspect, verb = p != null && (p.Emerged || !p.Alive) ? "Look closely" : "Look" });
        if (!aim.onField) return;
        if (p != null && p.Emerged)
            into.Add(new FieldChoice { kind = FarmActionKind.CollectSeeds, piece = aim.piece != null ? aim.piece.id : 0, verb = "Save seeds", needsPlant = true });
        // Taken out for good, nothing gathered (a root crop's harvest is "Pull it up").
        if (p != null && p.Alive)
            into.Add(new FieldChoice { kind = FarmActionKind.Uproot, verb = p.IsSeed ? "Dig the seed out" : "Remove it", needsPlant = true });
        into.Add(new FieldChoice { kind = FarmActionKind.ClearStones, verb = "Pick out stones", radius = 0.3f });
        if (p != null)
            into.Add(new FieldChoice { kind = FarmActionKind.Label, local = FieldLocal.Mark, verb = string.IsNullOrEmpty(p.label) ? "Mark it" : "Change its label", needsPlant = true });
        into.Add(new FieldChoice { kind = FarmActionKind.Inspect, local = FieldLocal.Notebook, verb = "Notebook" });
        // The same way twice is listed once: the first, more fitting place wins.
        for (int i = into.Count - 1; i > 0; i--)
            for (int j = 0; j < i; j++)
                if (into[i].Same(into[j]))
                {
                    into.RemoveAt(i);
                    break;
                }
    }

    /// <summary>
    /// Why <paramref name="c"/> cannot be done at the spot aimed at (said in the hints; nothing is sent), else null. Only
    /// what anyone can see: the rules check everything again where they run.
    /// </summary>
    public static string Blocked(FieldChoice c, FieldAim aim, HeldThing held)
    {
        if (c.local == FieldLocal.WriteDown || c.local == FieldLocal.Notebook) return null;
        if (!aim.onField) return "Aim at the soil";
        if (!aim.inReach) return "Too far";
        PlantState p = aim.plant;
        if (c.needsPlant && p == null) return "Aim at a plant";
        switch (c.kind)
        {
            case FarmActionKind.Prune:
            case FarmActionKind.CollectPollen:
            case FarmActionKind.Pollinate:
            case FarmActionKind.RemovePests:
            case FarmActionKind.Support:
            case FarmActionKind.CollectSeeds:
                if (p == null || !p.Emerged) return p != null && !p.Alive ? "It is dead" : "Aim at a plant";
                if (c.kind == FarmActionKind.Support && p.supported) return "It has a stake";
                if (c.kind == FarmActionKind.Support && held.Is(FarmToolKind.Stakes) && held.count <= 0) return "No stakes left";
                return null;
            case FarmActionKind.Harvest:
            case FarmActionKind.HarvestPlant:
                if (p == null || !p.Emerged) return p != null && !p.Alive ? "It is dead" : "Aim at a plant";
                if (c.kind == FarmActionKind.Harvest && c.piece > 0 && aim.piece != null && !Pickable(p, aim.piece)) return "Not ready";
                if (c.kind == FarmActionKind.Harvest && c.piece == 0 && !OnePiece(p) && PickableCount(p) == 0) return "Nothing to pick yet";
                return null;
            case FarmActionKind.Sow:
                if (held.kind == HeldKind.Seeds && held.count <= 0) return "No seeds left";
                if (p != null && (p.position - aim.spot).sqrMagnitude < 0.03f * 0.03f) return "Already sown here";
                return null;
            case FarmActionKind.Dig:
                if (p != null && p.Alive && (p.position - aim.spot).sqrMagnitude < FarmActions.SpotRadius * FarmActions.SpotRadius) return "A plant is here";
                return null;
            case FarmActionKind.Water:
                return held.kind == HeldKind.Water && held.litres <= 0.01f ? "It is empty" : null;
            case FarmActionKind.Amend:
            case FarmActionKind.Treat:
                if (held.kind == HeldKind.Material && held.count <= 0) return "None left";
                if (c.kind == FarmActionKind.Treat && (p == null || !p.Emerged) && held.material != null && !held.material.TouchesSoil) return "Aim at a plant";
                return null;
            case FarmActionKind.Uproot:
            case FarmActionKind.Label:
                return p == null ? "Aim at a plant" : null;
            default:
                return null;
        }
    }

    /// <summary>The request a choice makes at the spot aimed at (<paramref name="amount"/>: seconds held, or portions).</summary>
    public static FarmRequest Request(FieldChoice c, FieldAim aim, float amount)
    {
        var r = new FarmRequest
        {
            kind = c.kind,
            option = c.option,
            item = c.item,
            piece = c.piece,
            spot = aim.spot,
            // Aimed at the ground, the rules find what stands at the spot themselves.
            plant = aim.plant != null && !aim.ground ? aim.plant.id : 0,
        };
        switch (c.hold)
        {
            case FieldHold.Seconds:
                r.amount = Mathf.Max(0.1f, amount);
                break;
            case FieldHold.Portions:
                r.amount = Mathf.Max(1f, Mathf.Round(amount));
                break;
        }
        return r;
    }

    /// <summary>
    /// The thing in hand works the ground itself, so the aim goes past plants to the soil: a hoe, a trowel, a dibber,
    /// seeds. Everything else (the hands too) aims at plants first.
    /// </summary>
    public static bool AimsAtGround(HeldThing held) =>
        held.kind == HeldKind.Seeds || held.Is(FarmToolKind.Hoe) || held.Is(FarmToolKind.Trowel) || held.Is(FarmToolKind.Dibber);

    /// <summary>How many portions a material held down for <paramref name="seconds"/> spreads (one more every 0.45 s).</summary>
    public static int Portions(float seconds, int have)
    {
        int n = 1 + Mathf.FloorToInt(Mathf.Max(0f, seconds) / 0.45f);
        return Mathf.Clamp(n, 1, Mathf.Max(1, Mathf.Min(20, have)));
    }

    // ------------------------------------------------------------------ what can be seen
    public static bool OnePiece(PlantState p) => p?.data != null && PlantSim.OnePiece(p.data.Produce);

    /// <summary>The piece can be picked now (ripe enough, not rotten).</summary>
    public static bool Pickable(PlantState p, FruitState f) =>
        p?.data != null && f != null && p.data.Produce.Pickable(f.stage) && f.stage != ProduceStage.Rotten;

    public static int PickableCount(PlantState p)
    {
        if (p?.data == null) return 0;
        int n = 0;
        foreach (FruitState f in p.fruits)
            if (Pickable(p, f)) n++;
        return n;
    }

    /// <summary>A plant harvested whole is ready (its one piece grown, or it stands ready) - grain asks for a sickle, not the hands.</summary>
    public static bool ReadyWhole(PlantState p)
    {
        if (p?.data == null || !p.Emerged) return false;
        ProduceSpec pr = p.data.Produce;
        if (pr.part == ProducePart.Grain) return false;
        if (!PlantSim.OnePiece(pr)) return false;
        if (p.stage == PlantStage.HarvestReady || p.stage == PlantStage.Overripe) return true;
        return p.fruits.Count > 0 && p.fruits[0].stage >= ProduceStage.Mature && p.fruits[0].stage != ProduceStage.Rotten;
    }

    private static string HarvestVerb(PlantState p) => p.data != null && p.data.Produce.part == ProducePart.Root ? "Pull it up" : "Harvest it";

    public static bool HasVisiblePests(PlantState p)
    {
        if (p?.pests == null) return false;
        for (int k = 0; k < p.pests.Length && k < 8; k++)
            if (k != (int)PestKind.RootParasites && p.pests[k] >= VisiblePests) return true;
        return false;
    }

    /// <summary>The choice the player picked last time when it is among <paramref name="list"/>, else the first.</summary>
    public static int IndexOf(List<FieldChoice> list, FieldChoice? preferred)
    {
        if (preferred.HasValue)
            for (int i = 0; i < list.Count; i++)
                if (list[i].Same(preferred.Value)) return i;
        return 0;
    }
}
