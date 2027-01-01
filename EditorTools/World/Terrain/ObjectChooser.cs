#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>What a prefab becomes in a biome.</summary>
public enum PlantForm
{
    /// <summary>Copies of the prefab.</summary>
    Object,
    /// <summary>Trees drawn by the Tree Painter's system.</summary>
    PaintedTree,
    /// <summary>Grass and small plants drawn by the Grass Painter's system.</summary>
    Cover,
}

/// <summary>What a prefab is taken for, and the rules it starts with (see <see cref="ObjectChooser"/>).</summary>
public sealed class PlantChoice
{
    public PlantForm Form;
    /// <summary>Name of the <see cref="ObjectPresets"/> or <see cref="CoverPresets"/> it starts from; null: only what its size says.</summary>
    public string Preset;
    /// <summary>Its Group Tag; null: the prefab's name.</summary>
    public string Tag;
    /// <summary>What it was taken for: "a tree".</summary>
    public string What;
    /// <summary>Why it is not drawn the cheap way, or null.</summary>
    public string Note;
}

/// <summary>
/// Looks at a prefab that is put into a biome - the words in its name, its size, whether it has scripts - and chooses what it
/// becomes: grass, painted trees or copies of the prefab, and which preset's rules it starts with. The words are read as in the
/// Tree Painter (<see cref="TreeWords"/>, <see cref="TreeConverter"/>); in "MushroomTree" or "TreeStump" the last one counts.
/// Everything it chooses can be changed afterwards.
/// </summary>
public static class ObjectChooser
{
    /// <summary>Taller plants are no ground cover, metres.</summary>
    public const float TallestCover = 2.5f;
    /// <summary>Wider rocks are boulders, metres.</summary>
    public const float BoulderWidth = 2.2f;
    /// <summary>Wider things of unknown names are treated like buildings, metres.</summary>
    public const float HouseWidth = 4.5f;

    private enum Noun { None, Tree, Bush, Cactus, Grass, Flower, Herb, Undergrowth, Reeds, Lily, WaterLily, Kelp, Seagrass, Mushroom, Rock, Scree, Log, Stump, Driftwood, Hilltop, Valley, Thing }

    private static readonly Dictionary<string, Noun> Words = Dictionary(
        (Noun.Bush, "bush bushes shrub shrubs hedge arbusto arbustos moita busch strauch buisson"),
        (Noun.Cactus, "cactus cacti cactuses saguaro cacto cactos kaktus"),
        (Noun.Grass, "grass grasses tuft tufts wheatgrass grama capim relva hierba gras herbe"),
        (Noun.Flower, "flower flowers daisy daisies tulip tulips poppy poppies rose roses bluebell bluebells dandelion foxglove sunflower sunflowers orchid violet violets " +
                      "lavender chamomile bloom blooms flor flores blume blumen fleur"),
        (Noun.Herb, "herb herbs basil mint sage rosemary thyme mandrake nightshade erva ervas vegetable vegetables bean beans beetroot cabbage carrot corn lettuce onion pepper " +
                    "potato pumpkin tomato wheat"),
        (Noun.Undergrowth, "fern ferns undergrowth nettle nettles clover ivy weed weeds plant plants sprout sprouts samambaia planta plantas"),
        (Noun.Reeds, "reed reeds cattail cattails bulrush bulrushes sedge papyrus junco juncos schilf"),
        (Noun.Lily, "lily lilies"),
        (Noun.WaterLily, "waterlily waterlilies lilypad lilypads lotus nenufar"),
        (Noun.Kelp, "kelp seaweed algae alga algas"),
        (Noun.Seagrass, "seagrass eelgrass"),
        (Noun.Mushroom, "mushroom mushrooms fungus fungi toadstool toadstools morel morels chanterelle agaric porcini puffball inkcap glowcap parasol cogumelo cogumelos seta pilz"),
        (Noun.Rock, "rock rocks stone stones boulder boulders pebble pebbles crag pedra pedras rocha rochas piedra roca stein fels rocher"),
        (Noun.Scree, "scree gravel rubble debris cascalho"),
        (Noun.Log, "log logs trunk trunks branch branches stick sticks twig twigs tronco troncos galho galhos"),
        (Noun.Stump, "stump stumps toco tocos"),
        (Noun.Driftwood, "driftwood"),
        (Noun.Tree, "bamboo mangrove juniper sequoias"),
        (Noun.Hilltop, "tower towers ruin ruins castle lighthouse temple monument obelisk beacon torre ruina ruinas castelo templo"),
        (Noun.Valley, "house houses hut huts cabin cabins camp camps tent tents shrine shrines well farm village cottage farmhouse townhouse longhouse barn manor inn tavern " +
                      "church chapel villa mill windmill shack shacks shop smithy blacksmith palace casa casas cabana acampamento igreja celeiro moinho"),
        (Noun.Thing, "lamp light sign icon decal stand guard grate pot fence bench table chest crate barrel cart bridge wall gate door torch campfire box statue bed urn planter balustrade pillar stairs arch path fountain"));

    private static readonly HashSet<string> Dead = Set("dead dry withered burnt burned rotten morto morta seco seca");
    private static readonly HashSet<string> Old = Set("ancient world elder ancestral anciao");
    private static readonly HashSet<string> Seaside = Set("palm palms coconut palmeira coqueiro");
    private static readonly HashSet<string> Riverside = Set("willow willows salgueiro mangrove alder");
    private static readonly HashSet<string> OfOpenLand = Set("acacia baobab lone solitary");

    private static readonly HashSet<string> DryLand = Set("desert savanna savannah dune dunes wasteland badlands arid dry outback deserto savana");
    private static readonly HashSet<string> HighLand = Set("mountain mountains alpine tundra peak peaks highland highlands snow ice glacier montanha montanhas neve");
    private static readonly HashSet<string> Wooded = Set("forest forests wood woods woodland woodlands jungle rainforest taiga swamp grove floresta selva mata bosque");
    private static readonly HashSet<string> OpenLand = Set("plain plains meadow meadows grassland grasslands steppe prairie field fields beach coast shore planicie campo campos praia");

    /// <summary>
    /// Chooses for a prefab. <paramref name="size"/>: width, height and depth in metres (zero: unknown).
    /// <paramref name="script"/>: a script or part of it that painted trees and grass cannot have, or null.
    /// <paramref name="triangles"/>: how many it has. <paramref name="biome"/>: the biome's name.
    /// </summary>
    public static PlantChoice Choose(string name, Vector3 size, string script = null, int triangles = 0, string biome = null)
    {
        List<string> words = TreeWords.In(name ?? "").ToList();
        float width = Mathf.Max(size.x, size.z), height = size.y;
        PlantChoice choice = ByName(words, width, height, biome);
        if (choice.Form == PlantForm.Object)
            return choice;

        // Drawn by one of the painters, unless it would lose something by that or is too large for it.
        if (choice.Form == PlantForm.Cover && (height > TallestCover || triangles > GrassTypeBuilder.MostTriangles))
        {
            string why = height > TallestCover ? "it is too tall for ground cover" : "it has too many triangles for ground cover";
            return InsteadOfCover(choice, why);
        }
        if (string.IsNullOrEmpty(script))
            return choice;
        string lost = "painted " + (choice.Form == PlantForm.Cover ? "grass" : "trees") + " cannot have its " + script;
        if (choice.Form == PlantForm.Cover)
            return InsteadOfCover(choice, lost);
        choice.Form = PlantForm.Object;
        choice.Note = lost;
        // Copies of a prefab cost more than painted trees: fewer of them.
        if (choice.Preset == "Forest Tree")
            choice.Preset = "Lone Tree";
        return choice;
    }

    /// <summary>The preset for something of this name that is to be ground cover in this biome, whatever it is.</summary>
    public static string CoverFor(string name, string biome)
    {
        PlantChoice choice = Choose(name, Vector3.zero, null, 0, biome);
        if (choice.Form == PlantForm.Cover)
            return choice.Preset;
        switch (choice.Preset)
        {
            case "Wild Herb": return CoverPresets.Flowers;
            case "Mushroom": case "Bush": case "Berry Bush": return CoverPresets.ForestFloor;
            case "Seaweed / Kelp": case "Water Lily": return CoverPresets.Seagrass;
            default: return GrassFor(biome);
        }
    }

    /// <summary>The choice for something of this name and height that is to be drawn as painted trees in this biome, whatever it is.</summary>
    public static PlantChoice TreeFor(string name, float height, string biome)
    {
        PlantChoice choice = Choose(name, new Vector3(height * 0.6f, height, height * 0.6f), null, 0, biome);
        if (choice.Form == PlantForm.Cover || choice.Preset == null)
            return height > 0f && height < 2f ? Bush() : Tree(WoodFor(biome));
        choice.Form = PlantForm.PaintedTree;
        return choice;
    }

    /// <summary>What a new object of this biome is called by others, with this preset; null: its prefab's name.</summary>
    public static string TagFor(string preset)
    {
        switch (preset)
        {
            case "Forest Tree": case "Lone Tree": case "Palm / Beach Tree": case "Riverside Tree": case "Dead Tree": return "Tree";
            case "Bush": case "Berry Bush": return "Bush";
            case "Small Rock": case "Boulder": case "Scree": return "Rock";
            case "Mushroom": return "Mushroom";
            case "Fallen Log": case "Stump": case "Driftwood Log": case "Beach Driftwood": return "Log";
            case "Sea Shells": return "Shell";
            case "Coral": return "Coral";
            default: return null;
        }
    }

    private static PlantChoice ByName(List<string> words, float width, float height, string biome)
    {
        Noun noun = NounOf(words);
        switch (noun)
        {
            case Noun.Tree:
                if (words.Exists(Dead.Contains)) return Tree("Dead Tree", "a dead tree");
                if (words.Exists(Old.Contains)) return Tree("Ancient Tree", "an ancient tree");
                if (words.Exists(Seaside.Contains)) return Tree("Palm / Beach Tree", "a palm");
                if (words.Exists(Riverside.Contains)) return Tree("Riverside Tree", "a tree of river banks");
                return Tree(words.Exists(OfOpenLand.Contains) ? "Lone Tree" : WoodFor(biome));
            case Noun.Bush: return words.Exists(IsBerry) ? Named(PlantForm.PaintedTree, "Berry Bush", "a berry bush") : Bush();
            case Noun.Cactus: return Named(PlantForm.PaintedTree, "Cactus", "a cactus");
            case Noun.Grass: return Named(PlantForm.Cover, GrassFor(biome), "grass");
            case Noun.Flower: case Noun.Lily: return Named(PlantForm.Cover, CoverPresets.Flowers, "a flower");
            case Noun.Undergrowth: return Named(PlantForm.Cover, CoverPresets.ForestFloor, "a small plant");
            case Noun.Reeds: return Named(PlantForm.Cover, CoverPresets.Reeds, "reeds");
            case Noun.Seagrass: return Named(PlantForm.Cover, CoverPresets.Seagrass, "seagrass");
            case Noun.Herb: return Named(PlantForm.Object, "Wild Herb", "a herb or vegetable");
            case Noun.WaterLily: return Named(PlantForm.Object, "Water Lily", "a water lily");
            case Noun.Kelp: return Named(PlantForm.Object, "Seaweed / Kelp", "seaweed");
            case Noun.Mushroom:
                // The giant ones stand like trees.
                return height < 1.5f ? Named(PlantForm.Object, "Mushroom", "a mushroom")
                    : new PlantChoice { Form = PlantForm.PaintedTree, Preset = height > 5f ? WoodFor(biome) : "Bush", Tag = "Mushroom", What = "a giant mushroom" };
            case Noun.Rock: return width > BoulderWidth ? Named(PlantForm.Object, "Boulder", "a boulder") : Named(PlantForm.Object, "Small Rock", "a rock");
            case Noun.Scree: return Named(PlantForm.Object, "Scree", "loose rock");
            case Noun.Log: return height > 0.7f * width && width > 0f ? Named(PlantForm.Object, "Stump", "a stump") : Named(PlantForm.Object, "Fallen Log", "a log");
            case Noun.Stump: return Named(PlantForm.Object, "Stump", "a stump");
            case Noun.Driftwood: return Named(PlantForm.Object, "Driftwood Log", "driftwood");
            case Noun.Hilltop: return Named(PlantForm.Object, "Hilltop Structure", "a building");
            case Noun.Valley: return Named(PlantForm.Object, "Valley Landmark", "a building");
            default:
                if (noun == Noun.None && words.Exists(IsBerry))
                    return height > 0.6f ? Named(PlantForm.PaintedTree, "Berry Bush", "a berry bush") : Named(PlantForm.Object, "Wild Herb", "a berry plant");
                return width > HouseWidth ? Named(PlantForm.Object, "Valley Landmark", "something as large as a house") : new PlantChoice { Form = PlantForm.Object, What = "an object" };
        }
    }

    /// <summary>The last word that names a thing; of a "tree house" or a "flower pot" the house and the pot, wherever they stand.</summary>
    private static Noun NounOf(List<string> words)
    {
        var last = Noun.None;
        for (int i = 0; i < words.Count; i++)
        {
            Noun noun = NounOf(words, i);
            if (noun >= Noun.Hilltop)
                return noun;
            if (noun != Noun.None)
                last = noun;
        }
        return last;
    }

    private static Noun NounOf(List<string> words, int i)
    {
        string word = words[i];
        if (Words.TryGetValue(word, out Noun noun))
        {
            if (noun == Noun.Lily && i > 0 && words[i - 1] == "water")
                return Noun.WaterLily;
            // "Lily pad" and "sea grass", written as two words.
            if (noun == Noun.Grass && i > 0 && (words[i - 1] == "sea" || words[i - 1] == "eel"))
                return Noun.Seagrass;
            return noun;
        }
        if ((word == "pad" || word == "pads") && i > 0 && words[i - 1] == "lily")
            return Noun.WaterLily;
        if (word == "cap" && i > 0 && (words[i - 1] == "ink" || words[i - 1] == "glow"))
            return Noun.Mushroom;
        if (TreeConverter.IsTreeWord(word) || Seaside.Contains(word) || Riverside.Contains(word))
            return Noun.Tree;
        // "Frostbloom", "Moonpetal", "Emberroot".
        if (word.EndsWith("bloom", StringComparison.Ordinal) || word.EndsWith("petal", StringComparison.Ordinal))
            return Noun.Flower;
        return word.EndsWith("root", StringComparison.Ordinal) && word.Length > 4 ? Noun.Herb : Noun.None;
    }

    private static bool IsBerry(string word) => word.EndsWith("berry", StringComparison.Ordinal) || word.EndsWith("berries", StringComparison.Ordinal);

    private static string WoodFor(string biome)
    {
        List<string> words = TreeWords.In(biome ?? "").ToList();
        return !words.Exists(Wooded.Contains) && words.Exists(w => DryLand.Contains(w) || OpenLand.Contains(w)) ? "Lone Tree" : "Forest Tree";
    }

    private static string GrassFor(string biome)
    {
        List<string> words = TreeWords.In(biome ?? "").ToList();
        if (words.Exists(Wooded.Contains)) return CoverPresets.Woodland;
        if (words.Exists(DryLand.Contains)) return CoverPresets.DryTufts;
        return words.Exists(HighLand.Contains) ? CoverPresets.Alpine : CoverPresets.Meadow;
    }

    private static PlantChoice InsteadOfCover(PlantChoice cover, string note)
    {
        string preset = cover.Preset == CoverPresets.Reeds ? "Reeds" : cover.Preset == CoverPresets.Seagrass ? "Seaweed / Kelp"
            : cover.Preset == CoverPresets.Flowers || cover.Preset == CoverPresets.ForestFloor ? "Wild Herb" : "Grass / Flowers";
        return new PlantChoice { Form = PlantForm.Object, Preset = preset, Tag = TagFor(preset), What = cover.What, Note = note };
    }

    private static PlantChoice Tree(string preset, string what = "a tree") => Named(PlantForm.PaintedTree, preset, what);

    private static PlantChoice Bush() => Named(PlantForm.PaintedTree, "Bush", "a bush");

    private static PlantChoice Named(PlantForm form, string preset, string what) =>
        new PlantChoice { Form = form, Preset = preset, Tag = form == PlantForm.Cover ? null : TagFor(preset), What = what };

    private static HashSet<string> Set(string words) => new HashSet<string>(words.Split(' '));

    private static Dictionary<string, Noun> Dictionary(params (Noun Noun, string Words)[] lists)
    {
        var all = new Dictionary<string, Noun>();
        foreach ((Noun noun, string words) in lists)
            foreach (string word in words.Split(' '))
                all[word] = noun;
        return all;
    }
}
#endif
