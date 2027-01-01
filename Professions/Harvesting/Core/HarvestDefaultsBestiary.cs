using System.Collections.Generic;
using UnityEngine;
using static HarvestBuild;

/// <summary>
/// The bodies of the third part of the creature collection (Characters/Mob/Creatures): goblin folk, orcs, giants, rats that stand
/// up, water spirits. Most are built from the same few blocks (a hide, sinew, a skull, organs, in the size of the creature);
/// what only one of them has is written out.
/// </summary>
public static partial class HarvestDefaults
{
    /// <summary>The anatomies of the third collection (fresh copies; <see cref="Anatomies"/> has them too).</summary>
    public static List<HarvestAnatomyData> Bestiary()
    {
        var all = new List<HarvestAnatomyData>
        {
            Kobold(), Hobgoblin(), GoblinKing(), Orc(), Ogre(), Cyclops(), Ettin(), HillGiant(), FrostGiant(), FireGiant(),
            Yeti(), Bigfoot(), Ratman(), RatKing(), Frogman(), Kappa(), Curupira(), Vampire(), FleshGolem(), Gorilla(),
            Lich(), DeathKnight(), SkeletonHorse(), Wraith(), Banshee(), Shadow(), Zombie(), Jiangshi(), LivingArmour(), Statue(), StoneGiant(), Colossus(), Gargoyle(),
        };
        all.AddRange(Beasts());
        all.AddRange(Oddities());
        all.AddRange(Myths());
        all.AddRange(Newcomers());
        return all;
    }

    // ================================================================== building blocks
    /// <summary>The size of a pelt the tannery works as <paramref name="hide"/>.</summary>
    private static Vector2Int PeltOf(string hide)
    {
        switch (hide)
        {
            case "rabbit": return new Vector2Int(3, 4);
            case "deer": return new Vector2Int(8, 10);
            case "wolf": return new Vector2Int(8, 11);
            case "boar": return new Vector2Int(9, 12);
            case "drake": return new Vector2Int(10, 14);
            case "snake": return new Vector2Int(5, 18);
            case "cow": return new Vector2Int(13, 18);
            default: return new Vector2Int(12, 16); // bear, troll
        }
    }

    private static Color Tone(float r, float g, float b) => new Color(r, g, b);

    private static HarvestMaterial Add(this HarvestAnatomyData a, HarvestMaterial m)
    {
        a.materials.Add(m);
        return m;
    }

    private static void Resist(this HarvestAnatomyData a, ElementType element, float share) =>
        a.resistances.Add(new HarvestElementResistance { element = element, resist = share });

    /// <summary>A body with colours, a toughness and the pelt the tannery knows as <paramref name="hide"/>.</summary>
    private static HarvestAnatomyData Body(HarvestBodyPlan plan, string id, string name, float mass, float height, string hide, float tough, Color skin, Color hair, Color meat, string text, string[] types)
    {
        Vector2Int pelt = PeltOf(hide);
        HarvestAnatomyData a = New(id, name, plan, mass, height, pelt.x, pelt.y, text, types);
        a.hideColor = skin;
        a.hairColor = hair;
        a.meatColor = meat;
        a.toughness = tough;
        return a;
    }

    /// <summary>A body on two legs: a hide, sinew in every limb, a skull, organs. How much of it there is follows from its weight.</summary>
    private static HarvestAnatomyData Folk(string id, string name, float mass, float height, string hide, float worth, float tough, Color skin, Color hair, Color meat, string text, params string[] types)
    {
        HarvestAnatomyData a = Body(HarvestBodyPlan.Biped, id, name, mass, height, hide, tough, skin, hair, meat, text, types);
        float big = Mathf.Clamp(Mathf.Sqrt(mass / 90f), 0.5f, 6f);
        int tier = worth < 2f ? 1 : worth < 5f ? 2 : 3;
        a.regions = BipedRegions();
        a.Add(Material("hide", name + " hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("chest").Yield(1f, 1f, "hide").Hard(Mathf.Clamp(0.34f + 0.08f * big, 0.35f, 0.65f)).Spoils(140f)
            .Worth(worth * 5f, 2.2f * big * big, 6f + 3f * worth, tier).Tannery(hide).Tint(skin));
        a.Add(Material("sinew", name + " sinew", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon").From("arm_l").From("arm_r").From("leg_l").From("leg_r").Count().Hard(0.48f).Needs(HarvestMethods.Hide)
            .Spoils(80f).Worth(worth * 1.2f, 0.06f * big, 4f + worth, tier).Tint(Sinew));
        a.Add(Material("skull", name + " skull", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("head").Count().Hard(0.5f).Needs(HarvestMethods.Hide)
            .Worth(worth * 3f, 1f * big, 5f + worth, tier).Tint(Ivory));
        Organs(a, name, 0.5f * worth, "chest", "belly");
        a.materials[a.MaterialIndex("suet")].sources.RemoveAll(s => s.region == "back"); // on two legs there is no back of its own
        return a;
    }

    private static void TeethOf(HarvestAnatomyData a, string name, int count, float value, string id = "teeth") =>
        a.Add(Material(id, name, HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", count).Count().Hard(0.4f).Worth(value, 0.03f, 3f).Tint(Ivory));

    private static void TusksOf(HarvestAnatomyData a, string name, float value, string text) =>
        a.Add(Material("tusks", name, HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "tusk").From("head", 2).Count().Hard(0.5f).Worth(value, 0.25f, 6f, 2).Tint(Ivory).Describe(text));

    private static void EarsOf(HarvestAnatomyData a, string name, float value, string text) =>
        a.Add(Material("ears", name, HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("head", 2).Count().Hard(0.2f).Worth(value, 0.04f, 4f)
            .Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(a.hideColor).Describe(text));

    /// <summary>Something it wore or carried.</summary>
    private static HarvestMaterial Gear(HarvestAnatomyData a, string id, string name, string region, int count, float value, float weight, Color tint, string text, float chance = 1f, int tier = 1)
    {
        HarvestMaterial m = Material(id, name, HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From(region, count).Count().Hard(0.2f).Worth(value, weight, 3f, tier)
            .Uses(HarvestUse.Trade | HarvestUse.Crafting).Tint(tint).Describe(text);
        return a.Add(chance < 1f ? m.Rare(chance, 0) : m);
    }

    /// <summary>Something only an alchemist wants.</summary>
    private static HarvestMaterial Essence(HarvestAnatomyData a, string id, string name, string region, float value, string substance, float amount, Color tint, string text, float chance = 1f, int tier = 3)
    {
        HarvestMaterial m = Material(id, name, HarvestMaterialKind.Essence, HarvestMethod.Organs, "venom").From(region).Count().Hard(0.55f).TakeWithin(30f).Worth(value, 0.05f, 6f + value * 0.3f, tier).Fragile()
            .Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy(substance, amount, 0.6f).Tint(tint).Describe(text);
        return a.Add(chance < 1f ? m.Rare(chance, 8) : m);
    }

    /// <summary>Meat for the pot (or for those who ask no questions).</summary>
    private static void Cuts(HarvestAnatomyData a, string name, float low, float high, float value, float food, string text, params string[] regions)
    {
        HarvestMaterial m = Material("meat", name, HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut");
        foreach (string r in regions) m.From(r);
        a.Add(m.Yield(low, high).Hard(0.35f).Needs(HarvestMethods.Hide).Spoils(40f).Worth(value, 0.8f, 5f).Food(food).Tint(a.meatColor).Describe(text));
    }

    /// <summary>A tail behind a body on two legs.</summary>
    private static void TailBehind(HarvestAnatomyData a, float armor = 0.1f, string name = "Tail")
    {
        HarvestRegion tail = Region("tail", 1f, 1.2f, 0.5f, 0.7f, 0f).Armor(armor).Band(0.1f, 0.5f, 0f, 0.2f).Mult(0.6f).React(HarvestRegionReaction.Slow).Named(name).Parts("Tail").Pelt(0.42f, 0.72f, 0.16f, 0.28f);
        tail.drawShape = HarvestDrawShape.Outline;
        tail.drawBehind = true;
        tail.outline = new List<Vector2> { new Vector2(0.45f, 0.44f), new Vector2(0.3f, 0.3f), new Vector2(0.16f, 0.12f), new Vector2(0.06f, 0.03f), new Vector2(0.2f, 0.08f), new Vector2(0.38f, 0.22f), new Vector2(0.52f, 0.38f) };
        a.regions.Add(tail);
    }

    /// <summary>Two heads on one pair of shoulders: each can be lost by itself.</summary>
    private static void TwoHeads(HarvestAnatomyData a)
    {
        HarvestRegion right = a.Region("head");
        right.id = "head_r";
        right.slot = "head";
        right.displayName = "Right head";
        right.bodyParts = new List<string> { "RightHead", "Head", "Heads" };
        right.pelt = new Rect(0.30f, 0f, 0.19f, 0.12f);
        HarvestRegion left = right.Clone();
        left.id = "head_l";
        left.slot = "head#2";
        left.displayName = "Left head";
        left.bodyParts = new List<string> { "LeftHead", "Heads" };
        left.pelt = new Rect(0.51f, 0f, 0.19f, 0.12f);
        a.regions.Insert(1, left);
        foreach (HarvestMaterial m in a.materials)
            for (int i = m.sources.Count - 1; i >= 0; i--)
                if (m.sources[i].region == "head")
                {
                    int units = m.method == HarvestMethod.Organs ? Mathf.Max(1, m.sources[i].units / 2) : m.sources[i].units; // one eye worth taking from each: a cavity holds only so much
                    m.sources.RemoveAt(i);
                    m.From("head_l", units).From("head_r", units);
                }
    }

    // ================================================================== goblin folk, orcs
    public static HarvestAnatomyData Kobold()
    {
        HarvestAnatomyData a = Folk("kobold", "Kobold", 24f, 1.1f, "snake", 1.6f, 0.9f, Tone(0.65f, 0.29f, 0.17f), Tone(0.36f, 0.17f, 0.11f), Tone(0.66f, 0.36f, 0.3f),
            "A little rust-red digger that swears it is a dragon. Its pockets do most of the convincing.", "Kobold", "Kobold Miner", "Kobold Digger");
        Scaled(a, 0.15f, "arm_l", "arm_r", "leg_l", "leg_r");
        TailBehind(a, 0.15f);
        a.Resist(ElementType.Fire, 0.25f);
        a.Add(Material("horns", "Kobold horn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("head", 2).Count().Hard(0.3f).Worth(3f, 0.08f, 3f).Tint(Horn).Describe("It polishes them. It tells people they will grow."));
        a.Add(Material("scales", "Rust scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("tail", 5).From("leg_l", 2).From("leg_r", 2).Count().Hard(0.35f).Worth(0.8f, 0.01f, 2f).Tint(a.hideColor));
        Claws2(a, "Kobold claw", 0.8f);
        Gear(a, "lamp", "Miner's lamp", "pelvis", 1, 11f, 0.5f, Tone(0.95f, 0.72f, 0.3f), "Still burning. It was proud of that lamp.", 0.7f);
        Gear(a, "silver", "Borrowed silver", "pelvis", 3, 4f, 0.05f, Tone(0.75f, 0.76f, 0.78f), "Spoons, mostly. And one very small, very real nugget.", 0.6f);
        return a;
    }

    public static HarvestAnatomyData Hobgoblin()
    {
        HarvestAnatomyData a = Folk("hobgoblin", "Hobgoblin", 85f, 1.85f, "boar", 2.4f, 1.1f, Tone(0.64f, 0.33f, 0.18f), Tone(0.08f, 0.07f, 0.06f), Tone(0.52f, 0.28f, 0.22f),
            "A goblin that has been drilled. It keeps its line, its blade and its books in order.", "Hobgoblin", "Hobgoblin Soldier", "Hobgoblin Captain");
        Scaled(a, 0.4f, "chest", "pelvis");
        Scaled(a, 0.25f, "arm_l", "arm_r", "leg_l", "leg_r");
        EarsOf(a, "Hobgoblin ear", 9f, "Worth twice a goblin's: the office counts them separately.");
        TeethOf(a, "Hobgoblin tooth", 4, 1.2f);
        Gear(a, "lamellae", "Lacquered plate", "chest", 4, 4f, 0.5f, Tone(0.24f, 0.24f, 0.27f), "Laced with red cord, every knot the same. Somebody was very patient, or very afraid.");
        Gear(a, "banner", "Company banner", "chest", 1, 14f, 0.6f, Tone(0.6f, 0.17f, 0.13f), "Take it home and hang it up. Their captain will come and ask for it.", tier: 2).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        return a;
    }

    public static HarvestAnatomyData GoblinKing()
    {
        HarvestAnatomyData a = Folk("goblin_king", "Goblin king", 190f, 1.95f, "deer", 3.6f, 1.15f, Tone(0.44f, 0.5f, 0.21f), Tone(0.16f, 0.15f, 0.12f), Tone(0.5f, 0.34f, 0.26f),
            "The fattest of them, and therefore the king. What he wears is stolen; the belly is his own.", "Goblin King", "Goblin Chief", "Goblin Lord");
        a.Region("belly").Mult(0.75f).Named("Belly (a great deal of it)");
        a.Add(Material("lard", "Royal lard", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("belly", 2).Yield(5f, 9f, "slab").Hard(0.25f).Needs(HarvestMethods.Hide).Spoils(120f).Worth(2f, 1f, 3f).Tint(Fat).Alchemy("oil", 3f, 0.7f)
            .Describe("Lamp oil for a winter. The lamps smell of goblin."));
        EarsOf(a, "King's ear", 30f, "With the rings still in. The bounty office has a special drawer.");
        TeethOf(a, "Goblin king's tooth", 4, 2f);
        Gear(a, "crown", "Stolen crown", "head", 1, 140f, 0.8f, Tone(0.82f, 0.64f, 0.22f), "Somebody's king is missing this. He may be grateful, or he may ask how you came by it.", tier: 4).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        Gear(a, "ermine", "Moth-eaten ermine", "neck", 2, 12f, 0.4f, Tone(0.85f, 0.8f, 0.68f), "Real ermine. Real moths.", tier: 2);
        Gear(a, "gems", "Loose gemstone", "chest", 2, 26f, 0.02f, Tone(0.72f, 0.15f, 0.2f), "Prised out of something holier.", 0.7f, 3);
        return a;
    }

    public static HarvestAnatomyData Orc()
    {
        HarvestAnatomyData a = Folk("orc", "Orc", 145f, 2f, "boar", 2.8f, 1.2f, Tone(0.39f, 0.45f, 0.29f), Tone(0.11f, 0.1f, 0.09f), Tone(0.5f, 0.27f, 0.24f),
            "A wall with an axe. The iron shoulder turns blades; the knees under it are only knees.", "Orc", "Orc Warrior", "Orc Raider", "Orc Chief");
        a.Region("arm_l").armor = 0.3f;
        a.Region("leg_l").Weak(1.1f);
        a.Region("leg_r").Weak(1.1f);
        TusksOf(a, "Orc tusk", 9f, "Carved with a notch for every village. Read them before you sell them.");
        TeethOf(a, "Orc tooth", 4, 1f);
        Claws2(a, "Orc nail", 0.8f);
        Gear(a, "shoulder", "Orc pauldron", "arm_l", 1, 13f, 3.5f, Rust, "Three plates and a spike. Ugly, heavy, and it worked until today.");
        Gear(a, "trophy_skull", "Somebody's skull", "pelvis", 1, 4f, 0.8f, Bone, "It wore it on its belt. Give it a grave, or a shelf.", 0.8f);
        Essence(a, "battle_blood", "Battle-hot blood", "chest", 16f, "berserker_essence", 0.8f, Tone(0.45f, 0.1f, 0.1f), "It is still angry. Alchemists bottle the anger.", 0.8f, 2);
        return a;
    }

    public static HarvestAnatomyData Ogre()
    {
        HarvestAnatomyData a = Folk("ogre", "Ogre", 380f, 2.7f, "troll", 3.4f, 1.3f, Tone(0.71f, 0.51f, 0.37f), Tone(0.17f, 0.11f, 0.08f), Tone(0.58f, 0.3f, 0.26f),
            "It cooks. You are on the list. The belly soaks up blows that would fold a horse.", "Ogre Butcher", "Ogre Brute", "Ogre Cook");
        a.Region("belly").Mult(0.7f).Named("Belly");
        a.Add(Material("fat", "Ogre fat", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("belly", 2).Yield(6f, 12f, "slab").Hard(0.3f).Needs(HarvestMethods.Hide).Spoils(120f).Worth(2.5f, 1f, 4f).Tint(Fat).Alchemy("oil", 3f, 0.7f));
        TusksOf(a, "Ogre tusk", 12f, "Yellow, blunt, and it has never met a brush.");
        TeethOf(a, "Ogre tooth", 6, 2f);
        a.Add(Material("femur", "Ogre femur", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("leg_l").From("leg_r").Count().Hard(0.5f).Needs(HarvestMethods.Hide).Worth(14f, 3.5f, 9f, 2).Tint(Ivory).Describe("Makes a table leg, or an argument."));
        Gear(a, "cleaver", "Kitchen cleaver", "pelvis", 1, 18f, 2f, Tone(0.66f, 0.68f, 0.7f), "Sharpened every evening. It took its work seriously.", 0.8f, 2);
        Gear(a, "apron", "Butcher's apron", "belly", 1, 3f, 1.5f, Tone(0.62f, 0.58f, 0.48f), "Do not ask what the stains are. It did not wash them out on purpose.");
        return a;
    }

    // ================================================================== giants
    public static HarvestAnatomyData Cyclops()
    {
        HarvestAnatomyData a = Folk("cyclops", "Cyclops", 780f, 3.4f, "troll", 4.4f, 1.35f, Tone(0.73f, 0.55f, 0.4f), Tone(0.29f, 0.2f, 0.14f), Tone(0.6f, 0.3f, 0.27f),
            "One eye, and it can not judge how far away you are. Keep moving, and go for the eye.", "Cyclops", "Cyclops Shepherd");
        a.Region("head").Weak(2f).Named("Head (one eye)");
        a.Add(Material("eye", "Cyclops eye", HarvestMaterialKind.Organ, HarvestMethod.Organs, "organ").From("head").Count().Hard(0.6f, 8).Spoils(40f).Worth(95f, 1.5f, 20f, 4).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade)
            .Alchemy("mana_essence", 2.5f, 0.6f).Tint(Tone(0.42f, 0.6f, 0.3f)).Describe("As big as a melon and still looking at you. Seers pay by the hour to look back."));
        a.Add(Material("horn", "Cyclops horn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("head").Count().Hard(0.5f).Worth(42f, 1.8f, 12f, 3).Tint(Horn));
        TeethOf(a, "Cyclops tooth", 6, 3f);
        a.Add(Material("femur", "Giant's femur", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("leg_l").From("leg_r").Count().Hard(0.55f).Needs(HarvestMethods.Hide).Worth(22f, 8f, 12f, 2).Tint(Ivory));
        Gear(a, "fleece", "Giant sheep's fleece", "pelvis", 2, 16f, 5f, Tone(0.85f, 0.8f, 0.7f), "A whole flock went into this skirt. The wool is excellent.", tier: 2);
        return a;
    }

    public static HarvestAnatomyData Ettin()
    {
        HarvestAnatomyData a = Folk("ettin", "Ettin", 720f, 3.2f, "troll", 4f, 1.35f, Tone(0.54f, 0.48f, 0.36f), Tone(0.35f, 0.2f, 0.12f), Tone(0.55f, 0.3f, 0.26f),
            "Two heads, one of them always awake. Take one off and the other fights on - and has nobody left to blame.", "Ettin", "Two-headed Giant");
        TeethOf(a, "Ettin tooth", 4, 2.6f);
        TwoHeads(a);
        a.Add(Material("femur", "Giant's femur", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("leg_l").From("leg_r").Count().Hard(0.55f).Needs(HarvestMethods.Hide).Worth(20f, 7f, 12f, 2).Tint(Ivory));
        Claws2(a, "Ettin nail", 2f);
        Gear(a, "trophy_skull", "Belt skull", "pelvis", 3, 4f, 0.8f, Bone, "They disagreed about whose trophies these were.");
        Essence(a, "quarrel", "Distilled quarrel", "neck", 30f, "berserker_essence", 1.2f, Tone(0.6f, 0.25f, 0.2f), "From the knot of nerves where the two necks meet. It argues with the bottle.", 0.6f);
        a.materials.RemoveAll(m => m.id == "adrenals" || m.id == "sweetbread"); // two heads' worth of glands: there is no room for more
        a.Material("tongue").sources.RemoveAll(s => s.region == "head_r"); // one of them never stops talking; the other bit his off
        return a;
    }

    public static HarvestAnatomyData HillGiant()
    {
        HarvestAnatomyData a = Folk("hill_giant", "Hill giant", 1500f, 4.3f, "troll", 5f, 1.45f, Tone(0.75f, 0.55f, 0.42f), Tone(0.55f, 0.35f, 0.17f), Tone(0.62f, 0.3f, 0.27f),
            "Not clever, not cruel, merely very large and in a temper. Watch the feet.", "Giant", "Hill Giant", "Frost-bitten Giant");
        TeethOf(a, "Giant's tooth", 8, 3.5f);
        a.Add(Material("beard", "Giant's beard", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("head").Count().Hard(0.25f).Worth(28f, 1.5f, 8f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor)
            .Describe("Spun, it makes rope that holds a ship. There is a wren's nest in it."));
        a.Add(Material("femur", "Giant's femur", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("leg_l").From("leg_r").Count().Hard(0.55f).Needs(HarvestMethods.Hide).Worth(30f, 14f, 14f, 3).Tint(Ivory).Describe("A roof beam, as it is."));
        a.Add(Material("heart_big", "Giant's heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("chest").Count().Hard(0.6f, 10).Spoils(40f).Worth(110f, 6f, 22f, 4).Tint(Red).Alchemy("vital_essence", 2.5f, 0.6f)
            .Describe("It takes two to carry. Strength draughts begin here."));
        Gear(a, "sack", "Giant's sack", "pelvis", 1, 24f, 6f, Tone(0.61f, 0.49f, 0.32f), "Half a cheese, a bell, somebody's gate, a live goose.", 0.8f, 2);
        return a;
    }

    public static HarvestAnatomyData FrostGiant()
    {
        HarvestAnatomyData a = Folk("frost_giant", "Frost giant", 1300f, 4f, "troll", 6f, 1.45f, Tone(0.5f, 0.65f, 0.77f), Tone(0.9f, 0.93f, 0.95f), Tone(0.5f, 0.42f, 0.5f),
            "Winter, standing up. Steel rings on it; fire makes it flinch.", "Frost Giant", "Ice Giant", "Jotun");
        a.Resist(ElementType.Ice, 1f);
        a.Resist(ElementType.Water, 0.4f);
        a.Resist(ElementType.Fire, -0.5f);
        a.Add(Material("ice", "Everfrost shard", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("arm_l", 3).From("arm_r", 3).From("head", 3).Count().Hard(0.35f).Worth(12f, 0.5f, 6f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade | HarvestUse.Alchemy)
            .Alchemy("serene_essence", 0.6f, 0.7f).Tint(Tone(0.66f, 0.88f, 0.96f)).Describe("It does not melt in the hand. It does not melt in the forge either."));
        TeethOf(a, "Frost giant's tooth", 6, 4f);
        Essence(a, "heart_ice", "Heart of winter", "chest", 130f, "serene_essence", 3f, Tone(0.72f, 0.92f, 1f), "Where the heart should be: a cold that beats.", tier: 4);
        Gear(a, "mantle", "Snow-wolf mantle", "neck", 1, 60f, 7f, Tone(0.8f, 0.83f, 0.84f), "Nine wolves went into it. It remembers how to be warm.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData FireGiant()
    {
        HarvestAnatomyData a = Folk("fire_giant", "Fire giant", 1450f, 3.9f, "troll", 6.4f, 1.5f, Tone(0.23f, 0.19f, 0.18f), Tone(1f, 0.54f, 0.18f), Tone(0.5f, 0.2f, 0.12f),
            "A forge that walks. Under the plate the skin is split, and what shows in the cracks is not blood.", "Fire Giant", "Lava Giant", "Flame Giant");
        a.Resist(ElementType.Fire, 1f);
        a.Resist(ElementType.Ice, -0.5f);
        a.Resist(ElementType.Water, -0.35f);
        Scaled(a, 0.5f, "chest", "belly", "pelvis");
        Scaled(a, 0.35f, "arm_l", "arm_r", "leg_l", "leg_r");
        a.Add(Material("slag", "Living slag", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("arm_l", 2).From("arm_r", 2).From("leg_l", 2).From("leg_r", 2).Count().Hard(0.4f).Worth(11f, 1.2f, 6f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade)
            .Tint(Tone(0.9f, 0.4f, 0.12f)).Describe("Skin and stone at once. It keeps a kettle warm for a year."));
        Essence(a, "ember_beard", "Ember of its beard", "head", 70f, "ember_spirit", 2.5f, Tone(1f, 0.6f, 0.2f), "Keep it in iron. Feed it twigs.", tier: 4);
        Gear(a, "plate", "Fire-forged plate", "chest", 3, 34f, 9f, Tone(0.2f, 0.21f, 0.24f), "Forged for somebody four metres tall by somebody who knew how. A smith will weep, then reach for the saw.", tier: 3);
        return a;
    }

    // ================================================================== those with fur
    public static HarvestAnatomyData Yeti()
    {
        HarvestAnatomyData a = Folk("yeti", "Yeti", 340f, 2.5f, "bear", 5f, 1.25f, Tone(0.42f, 0.52f, 0.59f), Tone(0.89f, 0.92f, 0.93f), Tone(0.6f, 0.32f, 0.32f),
            "A snowdrift that stands up. The blue face is bare skin, and the only part of it that feels a slap.", "Yeti", "Abominable Snowman", "Snow Ape");
        a.Resist(ElementType.Ice, 0.8f);
        a.Resist(ElementType.Fire, -0.35f);
        HarvestMaterial pelt = a.Material("hide");
        pelt.displayName = "Yeti pelt";
        pelt.Worth(90f, 11f, 22f, 4).Describe("White, deep, and no snow sticks to it. Kings have slept under worse.");
        a.Add(Material("horns", "Yeti horn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("head", 2).Count().Hard(0.45f).Worth(24f, 1.6f, 9f, 3).Tint(Tone(0.43f, 0.38f, 0.32f)));
        TeethOf(a, "Yeti fang", 4, 4f);
        Claws2(a, "Yeti claw", 4f);
        Essence(a, "cold_gland", "Cold gland", "neck", 34f, "serene_essence", 1.4f, Tone(0.6f, 0.9f, 1f), "How it keeps its breath from smoking.", 0.8f);
        return a;
    }

    public static HarvestAnatomyData Bigfoot()
    {
        HarvestAnatomyData a = Folk("bigfoot", "Bigfoot", 290f, 2.4f, "bear", 4.4f, 1.2f, Tone(0.54f, 0.4f, 0.31f), Tone(0.43f, 0.29f, 0.18f), Tone(0.62f, 0.3f, 0.26f),
            "Shy, enormous and mostly harmless. You will feel bad about this, and nobody will believe you.", "Bigfoot", "Sasquatch", "Wood Ape");
        HarvestMaterial pelt = a.Material("hide");
        pelt.displayName = "Bigfoot pelt";
        pelt.Worth(70f, 10f, 20f, 4).Describe("Proof. Collectors pay for it; other people will call it two bears sewn together.");
        a.Add(Material("foot_cast", "Very large foot", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("leg_l").From("leg_r").Count().Hard(0.35f).Worth(30f, 4f, 10f, 3).Uses(HarvestUse.Trade | HarvestUse.Trophy)
            .Tint(a.hideColor).Describe("Press it in the mud by the neighbour's gate. Give it back to the forest after."));
        TeethOf(a, "Bigfoot tooth", 6, 2.5f);
        Essence(a, "musk", "Forest musk", "belly", 22f, "zephyr_essence", 1f, Tone(0.5f, 0.42f, 0.24f), "One drop and no beast minds you. Nobody else will sit near you either.", 0.8f, 2);
        return a;
    }

    public static HarvestAnatomyData Gorilla()
    {
        HarvestAnatomyData a = Body(HarvestBodyPlan.Quadruped, "gorilla", "Gorilla", 190f, 1.5f, "bear", 1.15f, Tone(0.16f, 0.16f, 0.16f), Tone(0.16f, 0.16f, 0.16f), Tone(0.62f, 0.24f, 0.22f),
            "A silverback. He asks once, with his chest. Nobody has ever been glad to have gone on.", new[] { "Gorilla", "Silverback", "Great Ape" });
        a.regions = QuadrupedRegions();
        foreach (HarvestRegion r in a.regions)
        {
            if (r.id == "foreleg_l") r.Named("Left arm");
            if (r.id == "foreleg_r") r.Named("Right arm");
            if (r.id == "hindleg_l") r.Named("Left leg");
            if (r.id == "hindleg_r") r.Named("Right leg");
        }
        a.regions.RemoveAll(r => r.id == "tail");
        a.Add(Material("pelt", "Silverback pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.5f, 6).Spoils(130f).Worth(48f, 8f, 16f, 3).Tannery("bear").Tint(Tone(0.45f, 0.46f, 0.48f)).Describe("Black, and silver over the back where he had earned it."));
        QuadrupedMeat(a, "Gorilla", 12f, 0.9f);
        QuadrupedTendons(a, "Gorilla", 4f);
        QuadrupedBones(a, "Gorilla", 3f);
        Organs(a, "Gorilla", 1.6f);
        a.Add(Material("fangs", "Silverback fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).Count().Hard(0.45f).Worth(7f, 0.05f, 5f, 2).Tint(Ivory));
        foreach (HarvestMaterial m in a.materials)
        {
            m.sources.RemoveAll(s => s.region == "tail");
            if (m.id == "haunch") m.id = "thigh"; // it has no tail, so it is cut up otherwise than the beasts of its weight
            if (m.requires != null)
                for (int i = 0; i < m.requires.Count; i++)
                    if (m.requires[i] == "haunch") m.requires[i] = "thigh";
        }
        a.materials.RemoveAll(m => m.sources.Count == 0);
        return a;
    }

    // ================================================================== under the town
    public static HarvestAnatomyData Ratman()
    {
        HarvestAnatomyData a = Folk("ratman", "Ratman", 58f, 1.5f, "rabbit", 1.7f, 0.95f, Tone(0.71f, 0.52f, 0.47f), Tone(0.42f, 0.38f, 0.35f), Tone(0.62f, 0.3f, 0.28f),
            "It lives under the town and knows everybody's cellar. Mind the knife: it has been left in something green.", "Ratman", "Ratfolk", "Wererat", "Skulker");
        a.Resist(ElementType.Poison, 0.5f);
        TailBehind(a, 0f);
        a.Add(Material("tail_skin", "Ratman tail", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("tail").Count().Hard(0.2f).Worth(7f, 0.4f, 4f).Uses(HarvestUse.Trade | HarvestUse.Crafting).Tint(a.hideColor).Describe("The ratcatchers' guild pays by the metre."));
        TeethOf(a, "Ratman incisor", 2, 3f);
        EarsOf(a, "Ratman ear", 4f, "With a hole in it where something was won, or lost.");
        Essence(a, "venom", "Gutter venom", "pelvis", 14f, "venom", 1.2f, Tone(0.6f, 0.88f, 0.3f), "From the little bottles on its belt. Do not sniff to find out which one.", 0.8f, 2);
        Gear(a, "trinkets", "Cellar finds", "pelvis", 2, 6f, 0.1f, Tone(0.7f, 0.58f, 0.3f), "Keys. So many keys.", 0.7f);
        return a;
    }

    public static HarvestAnatomyData RatKing()
    {
        HarvestAnatomyData a = Folk("rat_king", "Rat king", 210f, 1.95f, "wolf", 3.6f, 1.15f, Tone(0.71f, 0.52f, 0.47f), Tone(0.34f, 0.31f, 0.3f), Tone(0.56f, 0.3f, 0.28f),
            "Too fat to run: others run for him. Five tails tied in one knot, and every rat in the city on the other end of it.", "Rat King", "King of Rats", "Plague King");
        a.Resist(ElementType.Poison, 0.9f);
        a.Region("belly").Mult(0.8f);
        TailBehind(a, 0f, "Tails (knotted)");
        a.Add(Material("knot", "Royal knot", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("tail").Count().Hard(0.4f).Worth(65f, 2f, 14f, 4).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(a.hideColor)
            .Describe("Nobody tied it and nobody can untie it. Museums bid. So do worse people."));
        TeethOf(a, "Rat king's incisor", 2, 8f);
        EarsOf(a, "Rat king's ear", 12f, "It heard everything said above every cellar in the town.");
        Essence(a, "plague", "Plague censer", "arm_r", 46f, "venom", 3f, Tone(0.6f, 1f, 0.3f), "It still smokes. Stop it with wax and hold your breath.", tier: 3);
        Gear(a, "crown", "Drainpipe crown", "head", 1, 22f, 0.6f, Tone(0.6f, 0.48f, 0.2f), "Brass, cut with tin snips. He wore it as if it were gold.", tier: 2).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        return a;
    }

    // ================================================================== water and wood
    public static HarvestAnatomyData Frogman()
    {
        HarvestAnatomyData a = Folk("frogman", "Frogman", 74f, 1.5f, "snake", 2f, 0.95f, Tone(0.31f, 0.54f, 0.29f), Tone(0.19f, 0.42f, 0.27f), Tone(0.86f, 0.72f, 0.62f),
            "Marsh militia: a trident for eels and a lily pad that has stopped an arrow or two. Salt ruins its day.", "Frogman", "Frogfolk", "Bullywog Hunter");
        a.Resist(ElementType.Water, 0.5f);
        a.Resist(ElementType.Lightning, -0.3f);
        Shield(a, "Lily-pad shield", 0.6f);
        Cuts(a, "Frogman's leg", 1f, 2f, 5f, 26f, "As big as a ham. The cook asks no questions and uses a great deal of garlic.", "leg_l", "leg_r");
        a.materials.RemoveAll(m => m.id == "tongue");
        a.Add(Material("long_tongue", "Long tongue", HarvestMaterialKind.Organ, HarvestMethod.Organs, "tendon").From("head").Count().Hard(0.35f).Spoils(40f).Worth(12f, 0.8f, 6f, 2).Uses(HarvestUse.Crafting | HarvestUse.Alchemy).Alchemy("kelp_gel", 1f, 0.7f)
            .Tint(Tone(0.82f, 0.48f, 0.53f)).Describe("It stretches to four times its length and comes back. Bowyers have ideas about it."));
        Essence(a, "slime_skin", "Skin slime", "chest", 9f, "antitoxin", 0.8f, Tone(0.6f, 0.8f, 0.4f), "It keeps wounds clean. It also tastes exactly as you think.", tier: 2);
        return a;
    }

    public static HarvestAnatomyData Kappa()
    {
        HarvestAnatomyData a = Folk("kappa", "Kappa", 48f, 1.3f, "snake", 2.6f, 1.1f, Tone(0.37f, 0.6f, 0.42f), Tone(0.12f, 0.16f, 0.13f), Tone(0.82f, 0.68f, 0.6f),
            "Bow to it and it must bow back; then the water runs out of its head and the fight is over. Few try.", "Kappa", "River Child", "Water Imp");
        a.Resist(ElementType.Water, 0.8f);
        a.Region("head").Weak(1.9f).Named("Head (and the bowl on it)");
        HarvestRegion shell = Region("shell", 0.3f, 0.2f, 1f, 0f, 0.2f).Armor(0.75f).Band(0.45f, 0.82f, 0f, 0.35f).Mult(0.35f).Named("Shell").Parts("Shell", "Carapace").Pelt(0.3f, 0.2f, 0.4f, 0.22f);
        shell.drawShape = HarvestDrawShape.Outline;
        shell.drawBehind = true;
        shell.outline = new List<Vector2> { new Vector2(0.24f, 0.74f), new Vector2(0.36f, 0.82f), new Vector2(0.64f, 0.82f), new Vector2(0.76f, 0.74f), new Vector2(0.78f, 0.56f), new Vector2(0.64f, 0.44f), new Vector2(0.36f, 0.44f), new Vector2(0.22f, 0.56f) };
        a.regions.Add(shell);
        a.Add(Material("shell", "Kappa shell", HarvestMaterialKind.Bone, HarvestMethod.Bones, "plate").From("shell").Count().Hard(0.5f).Worth(36f, 5f, 13f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.43f, 0.35f, 0.2f)).Describe("A shield, a cradle, a very good soup pot."));
        Essence(a, "bowl_water", "Water from its bowl", "head", 48f, "restorative_essence", 2f, Tone(0.5f, 0.83f, 0.91f), "All of its strength was in this. Do not spill it. It did.", tier: 4);
        a.Add(Material("dish", "Kappa's bowl", HarvestMaterialKind.Bone, HarvestMethod.Trophies, "plate").From("head").Count().Hard(0.4f).Worth(18f, 0.3f, 7f, 2).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(Tone(0.79f, 0.75f, 0.63f)));
        Gear(a, "cucumbers", "Cucumber", "pelvis", 2, 2f, 0.3f, Tone(0.31f, 0.54f, 0.23f), "It would have let you go for one of these.");
        return a;
    }

    public static HarvestAnatomyData Curupira()
    {
        HarvestAnatomyData a = Folk("curupira", "Curupira", 42f, 1.3f, "deer", 3f, 1.05f, Tone(0.54f, 0.35f, 0.2f), Tone(0.85f, 0.35f, 0.1f), Tone(0.5f, 0.3f, 0.2f),
            "Keeper of the forest. Follow its tracks and you walk the wrong way: its feet are on backwards.", "Curupira", "Caipora", "Forest Keeper");
        a.Resist(ElementType.Earth, 0.4f);
        a.Add(Material("fire_hair", "Lock of burning hair", HarvestMaterialKind.Essence, HarvestMethod.Trophies, "tendon").From("head", 3).Count().Hard(0.35f).Worth(16f, 0.02f, 7f, 3).Uses(HarvestUse.Alchemy | HarvestUse.Crafting).Alchemy("ember_spirit", 0.8f, 0.7f)
            .Tint(Tone(1f, 0.5f, 0.12f)).Describe("It gives light and does not burn the one who means no harm. Try it. Go on."));
        TeethOf(a, "Green tooth", 6, 3f);
        Essence(a, "forest_heart", "Seed of the forest", "chest", 55f, "vital_essence", 2f, Tone(0.4f, 0.7f, 0.25f), "Plant it. The animals will stop watching you like that.", tier: 4);
        Gear(a, "feathers", "Macaw feather", "arm_r", 3, 4f, 0.01f, Tone(0.75f, 0.2f, 0.15f), "A gift from the birds. They will want to know where you got it.");
        return a;
    }

    // ================================================================== not quite dead
    public static HarvestAnatomyData Vampire()
    {
        HarvestAnatomyData a = Folk("vampire", "Vampire", 78f, 1.85f, "deer", 4f, 1.15f, Tone(0.79f, 0.76f, 0.72f), Tone(0.08f, 0.07f, 0.1f), Tone(0.45f, 0.24f, 0.27f),
            "Old money. It heals on what it takes from you; the heart is where it has always been.", "Vampire", "Vampire Lord", "Nosferatu");
        a.regeneration = 0.35f;
        a.Resist(ElementType.Dark, 0.7f);
        a.Resist(ElementType.Poison, 0.6f);
        a.Resist(ElementType.Holy, -0.6f);
        a.Resist(ElementType.Fire, -0.35f);
        a.Region("chest").Weak(1.5f).Named("Chest (the heart)");
        a.Add(Material("fangs", "Vampire fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 2).Count().Hard(0.45f).Worth(40f, 0.01f, 12f, 4).Tint(Ivory).Describe("Hollow, like a viper's, and worn smooth by three hundred years of supper."));
        Essence(a, "dust", "Vampire dust", "chest", 62f, "sanguine_sap", 3f, Tone(0.55f, 0.5f, 0.52f), "Sweep quickly: it is already trying to be somewhere else.", tier: 4);
        Claws2(a, "Vampire nail", 5f);
        Gear(a, "brooch", "Family brooch", "chest", 1, 75f, 0.05f, Tone(0.78f, 0.12f, 0.18f), "A coat of arms nobody living remembers.", tier: 4);
        Gear(a, "cape", "Silk-lined cape", "neck", 1, 38f, 2f, Tone(0.55f, 0.08f, 0.12f), "Cut for someone who never had to hurry.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData FleshGolem()
    {
        HarvestAnatomyData a = Folk("flesh_golem", "Flesh golem", 320f, 2.4f, "troll", 2.4f, 1.3f, Tone(0.6f, 0.63f, 0.52f), Tone(0.12f, 0.11f, 0.1f), Tone(0.45f, 0.34f, 0.33f),
            "Several people's mistakes in one skin. Cut where the thread is: that is where it comes apart.", "Flesh Golem", "Patchwork Man", "Stitched Golem");
        a.Resist(ElementType.Lightning, 1f);
        a.Resist(ElementType.Poison, 1f);
        a.Resist(ElementType.Fire, -0.4f);
        foreach (string limb in new[] { "arm_l", "arm_r", "leg_l", "leg_r" }) a.Region(limb).Weak(1.15f);
        a.Material("hide").Describe("Five hides, in fact, and somebody's needlework. A tanner will charge extra and wash his hands.");
        a.Add(Material("thread", "Surgeon's thread", HarvestMaterialKind.Other, HarvestMethod.Tendons, "tendon").From("arm_l", 2).From("arm_r", 2).From("leg_l").From("leg_r").From("chest", 3).Count().Hard(0.3f).Worth(3f, 0.02f, 3f, 2)
            .Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.14f, 0.12f, 0.11f)).Describe("It has held more than it was ever meant to."));
        Gear(a, "staples", "Iron staple", "neck", 4, 1.5f, 0.1f, Rust, "So that the head would stay on. It did, until today.");
        Essence(a, "spark", "Stolen spark", "chest", 72f, "mana_essence", 3f, Tone(0.7f, 0.85f, 1f), "What was put into it on a stormy night. Several inventors would like it back.", tier: 4);
        return a;
    }

    // ================================================================== the dead
    private static void Undying(HarvestAnatomyData a)
    {
        a.Resist(ElementType.Poison, 1f);
        a.Resist(ElementType.Dark, 0.6f);
        a.Resist(ElementType.Holy, -0.6f);
    }

    public static HarvestAnatomyData Lich()
    {
        HarvestAnatomyData a = Bones("lich", "Lich", "It read until there was nothing left of it but the reading. Break the staff arm, and mind what gets up behind you.",
            "Lich", "Lich King", "Archlich");
        a.toughness = 1.15f;
        a.Resist(ElementType.Ice, 0.5f);
        Scaled(a, 0.25f, "chest", "head");
        Ember(a, 120f, "Lich's soul ember", chance: 1f);
        Gear(a, "crown", "Crown grown to bone", "head", 1, 160f, 0.9f, Tone(0.66f, 0.53f, 0.23f), "It does not come off. You will have to sell the skull with it.", tier: 4).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        Gear(a, "book", "The book on its belt", "pelvis", 1, 90f, 1.4f, Tone(0.3f, 0.13f, 0.13f), "The last page is blank. It was blank yesterday, too.", tier: 4).Uses(HarvestUse.Trade | HarvestUse.Alchemy);
        Essence(a, "phylactery", "Cracked phylactery", "belly", 150f, "mana_essence", 4f, Tone(0.36f, 1f, 0.54f), "What it kept itself in. Warm, and very nearly empty.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData DeathKnight()
    {
        HarvestAnatomyData a = Bones("death_knight", "Death knight", "Plate all the way round; the joints are your only friends. It salutes first. Take the time it gives you.",
            "Death Knight", "Black Knight", "Oathbreaker");
        a.toughness = 1.3f;
        a.Resist(ElementType.Ice, 0.5f);
        Scaled(a, 0.55f, "head", "chest", "belly", "pelvis");
        Scaled(a, 0.4f, "arm_l", "arm_r", "leg_l", "leg_r");
        Ember(a, 90f, "Oath-bound ember", chance: 0.9f);
        Gear(a, "plate", "Black plate", "chest", 3, 26f, 4f, Tone(0.2f, 0.21f, 0.25f), "It does not rust and it does not warm. Smiths work it with the door open.", tier: 3);
        Gear(a, "horns", "Helm horn", "head", 2, 18f, 0.6f, Tone(0.23f, 0.2f, 0.19f), "Not ornament. They grew.", tier: 3);
        Gear(a, "runes", "Humming rune", "chest", 2, 34f, 0.05f, Tone(0.5f, 0.78f, 1f), "Chiselled off the blade. It hums when somebody lies.", 0.8f, 4).Uses(HarvestUse.Alchemy | HarvestUse.Trade);
        return a;
    }

    /// <summary>A horse of bones and the skeleton that rides it: the rider can be knocked off, and the horse goes on without him.</summary>
    public static HarvestAnatomyData SkeletonHorse()
    {
        HarvestAnatomyData a = New("skeleton_horse", "Skeleton horse and rider", HarvestBodyPlan.Quadruped, 95f, 1.6f, 12, 16,
            "They fell together and got up together. Unseat the rider and the lance goes with him; the horse does not need telling.", "Skeleton Rider", "Skeleton Horse", "Ghost Rider");
        a.hideColor = Bone;
        a.hairColor = Ghostfire;
        a.meatColor = new Color(0.5f, 0.45f, 0.36f);
        a.toughness = 1f;
        Undying(a);
        a.regions = QuadrupedRegions();
        a.regions.RemoveAll(r => r.id == "shoulder" || r.id == "belly");
        foreach (HarvestRegion r in a.regions)
        {
            r.hide = r.meat = r.tendon = r.organs = 0f;
            r.bone = 1f;
            r.difficultSkin = false;
        }
        HarvestRegion rider = Region("rider", 0f, 0f, 1f, 0f, 0f).Band(1f, 1.45f, 0.35f, 0.7f).Mult(1.1f).React(HarvestRegionReaction.Stagger).Named("Rider").Parts("Rider");
        rider.drawShape = HarvestDrawShape.Outline;
        rider.outline = new List<Vector2>
        {
            new Vector2(0.44f, 0.88f), new Vector2(0.42f, 0.98f), new Vector2(0.48f, 1f), new Vector2(0.56f, 1f), new Vector2(0.62f, 0.98f), new Vector2(0.6f, 0.88f), new Vector2(0.58f, 0.8f), new Vector2(0.46f, 0.8f),
        };
        a.regions.Add(rider);
        a.Add(Material("skull", "Horse's skull", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("head").Count().Hard(0.35f).Worth(12f, 3f, 7f, 2).Tint(Bone).Describe("Over a stable door it keeps the living ones calm."));
        a.Add(Material("rider_skull", "Rider's skull", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("rider").Count().Hard(0.35f).Worth(7f, 0.9f, 6f).Tint(Bone).Describe("The helmet has worn a groove in it."));
        a.Add(Material("ribs", "Weathered horse rib", HarvestMaterialKind.Bone, HarvestMethod.Bones, "jaw").From("ribs", 8).Count().Hard(0.25f).Worth(1f, 0.3f, 2f).Tint(Bone));
        a.Add(Material("longbones", "Horse cannon bone", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("foreleg_l").From("foreleg_r").From("hindleg_l").From("hindleg_r").Count().Hard(0.3f).Worth(4f, 0.9f, 4f).Tint(Bone).Describe("Skates, flutes, and very good dice."));
        a.Add(Material("hoof_fire", "Hoof fire", HarvestMaterialKind.Essence, HarvestMethod.Organs, "gland").From("foreleg_l").From("foreleg_r").From("hindleg_l").From("hindleg_r").Count().Hard(0.5f).TakeWithin(20f).Worth(14f, 0.02f, 7f, 3).Fragile()
            .Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 0.5f, 0.6f).Tint(Ghostfire).Describe("Blue and quite cold. It lights the way it has already gone."));
        Gear(a, "lance_head", "Lance head", "rider", 1, 16f, 1f, Rust, "Somebody kept it sharp for a hundred years.", tier: 2);
        Gear(a, "saddle", "Rotten saddle", "back", 1, 6f, 4f, Tone(0.24f, 0.15f, 0.09f), "The silver is good. The rest holds together out of habit.");
        return a;
    }

    /// <summary>A spirit: a shape in cloth or mist, without legs. Weapons find little of it; light and silver find it all.</summary>
    private static HarvestAnatomyData Spirit(string id, string name, float height, Color cloth, Color light, string text, params string[] types)
    {
        HarvestAnatomyData a = Body(HarvestBodyPlan.Biped, id, name, 6f, height, "bear", 0.9f, cloth, light, cloth, text, types);
        Undying(a);
        a.Resist(ElementType.Ice, 0.5f);
        a.Resist(ElementType.Fire, -0.2f);
        a.regions = LifelessBiped(0.3f);
        a.regions.RemoveAll(r => r.id == "leg_l" || r.id == "leg_r");
        HarvestRegion shroud = Region("shroud", 0f, 0f, 1f, 0f, 0f).Armor(0.4f).Band(0f, 0.44f).Mult(0.5f).Named("Shroud").Parts("Shroud", "LeftLeg", "RightLeg");
        shroud.drawShape = HarvestDrawShape.Outline;
        shroud.outline = new List<Vector2> { new Vector2(0.34f, 0.44f), new Vector2(0.66f, 0.44f), new Vector2(0.7f, 0.24f), new Vector2(0.6f, 0.06f), new Vector2(0.5f, 0.12f), new Vector2(0.4f, 0.02f), new Vector2(0.3f, 0.22f) };
        a.regions.Add(shroud);
        a.Region("head").Weak(1.7f);
        return a;
    }

    public static HarvestAnatomyData Wraith()
    {
        HarvestAnatomyData a = Spirit("wraith", "Wraith", 2.1f, Tone(0.17f, 0.19f, 0.22f), Tone(0.62f, 0.9f, 1f), "A cloak that remembers somebody. Steel passes through most of it; aim for the lights.", "Wraith", "Spectre", "Phantom");
        a.Add(Material("shroud", "Wraith cloth", HarvestMaterialKind.Other, HarvestMethod.Trophies, "hide").From("shroud", 2).From("chest").Count().Hard(0.35f).Worth(24f, 0.1f, 8f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor)
            .Describe("It weighs nothing and it is always a little further away than you reached."));
        a.Add(Material("claws", "Wraith finger", HarvestMaterialKind.Bone, HarvestMethod.Bones, "claw").From("arm_l", 4).From("arm_r", 4).Count().Hard(0.35f).Worth(3f, 0.02f, 4f, 2).Tint(Bone));
        Essence(a, "breath", "Last breath", "head", 46f, "mana_essence", 1.6f, Tone(0.62f, 0.9f, 1f), "Somebody's. It fogs the bottle from the inside.", tier: 3);
        Gear(a, "chain", "Grave chain", "chest", 2, 5f, 0.9f, Rust, "It forged this itself, one link for every promise.");
        return a;
    }

    public static HarvestAnatomyData Banshee()
    {
        HarvestAnatomyData a = Spirit("banshee", "Banshee", 1.9f, Tone(0.66f, 0.74f, 0.73f), Tone(0.85f, 1f, 0.96f), "You hear her first. Take her breath away, if you can, before she takes yours.", "Banshee", "Wailing Woman", "Keening Ghost");
        a.Region("neck").Weak(2f).Named("Throat (the scream)");
        a.Add(Material("veil", "Wedding veil", HarvestMaterialKind.Other, HarvestMethod.Trophies, "hide").From("shroud", 2).Count().Hard(0.3f).Worth(20f, 0.08f, 7f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor)
            .Describe("Lace, two hundred years old and still damp. Brides are told it is a copy."));
        a.Add(Material("hair", "Banshee hair", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("head", 3).Count().Hard(0.25f).Worth(9f, 0.01f, 5f, 2).Uses(HarvestUse.Crafting | HarvestUse.Alchemy).Alchemy("zephyr_essence", 0.5f, 0.7f)
            .Tint(a.hairColor).Describe("It floats in still air. Strung on a harp, it plays by itself before a funeral."));
        a.Add(Material("nails", "Banshee nail", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").From("arm_l", 4).From("arm_r", 4).Count().Hard(0.3f).Worth(2f, 0.01f, 3f, 2).Tint(a.hideColor).Describe("Long, clean and very cold. Scratch a name on glass with one and the glass remembers it."));
        Gear(a, "comb", "Silver comb", "chest", 1, 26f, 0.05f, Tone(0.8f, 0.84f, 0.86f), "She dropped it. Never pick one up by a river; this one you have paid for.", tier: 3);
        Essence(a, "scream", "Bottled scream", "neck", 60f, "zephyr_essence", 2.4f, Tone(0.85f, 1f, 0.96f), "Do not draw the cork indoors.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData Shadow()
    {
        HarvestAnatomyData a = Body(HarvestBodyPlan.Biped, "shadow", "Shadow", 9f, 2f, "bear", 0.95f, Tone(0.1f, 0.09f, 0.14f), Tone(0.3f, 0.24f, 0.45f), Tone(0.1f, 0.09f, 0.14f), "It has no weight and it hits very hard. The grin is the only part of it that holds still.",
            new[] { "Shadow", "Shade", "Living Shadow", "Shadow Stalker" });
        Undying(a);
        a.Resist(ElementType.Holy, -0.4f);
        a.regions = LifelessBiped(0.25f);
        a.Region("head").Weak(1.8f).Named("Head (the grin)");
        a.Add(Material("darkness", "Strip of darkness", HarvestMaterialKind.Other, HarvestMethod.Trophies, "hide").From("chest", 2).From("leg_l").From("leg_r").Count().Hard(0.4f).TakeWithin(30f).Worth(18f, 0.01f, 7f, 3).Uses(HarvestUse.Crafting | HarvestUse.Alchemy)
            .Alchemy("mana_essence", 0.6f, 0.6f).Tint(a.hideColor).Describe("Roll it up tightly and keep it out of the sun. Thieves line their cloaks with it."));
        a.Add(Material("claws", "Shadow claw", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").From("arm_l", 4).From("arm_r", 4).Count().Hard(0.4f).Worth(5f, 0.01f, 4f, 2).Tint(a.hideColor));
        Essence(a, "grin", "The grin", "head", 55f, "mana_essence", 2f, Tone(0.9f, 0.83f, 1f), "It stays when the rest has gone. Turn it to the wall at night.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData Zombie()
    {
        HarvestAnatomyData a = Folk("zombie", "Zombie", 68f, 1.7f, "deer", 0.8f, 1f, Tone(0.55f, 0.6f, 0.47f), Tone(0.23f, 0.2f, 0.16f), Tone(0.36f, 0.3f, 0.24f),
            "He was the miller. Slow, deaf to reason and very hard to discourage: take the head, or take the legs and walk away.", "Zombie", "Walking Dead", "Plague Dead");
        Undying(a);
        a.Region("head").Weak(2f);
        HarvestMaterial hide = a.Material("hide");
        hide.Worth(0.5f, 2f, 3f).Describe("It comes away by itself. You will wish that it had not.");
        foreach (HarvestMaterial m in a.materials)
            if (m.IsFood && m.method == HarvestMethod.Butchering) m.Hazard();
        a.Add(Material("rot", "Grave rot", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("belly", 2).Count().Hard(0.3f).Worth(6f, 0.2f, 5f).Hazard().Uses(HarvestUse.Alchemy).Alchemy("venom", 0.8f, 0.7f).Tint(Tone(0.4f, 0.45f, 0.2f)).Describe("Poisoners start here. So do physicians, if they are good ones."));
        Gear(a, "token", "Something from his pocket", "pelvis", 1, 5f, 0.05f, Tone(0.7f, 0.6f, 0.4f), "A ring. His wife still lives in the village.", 0.6f);
        a.materials.RemoveAll(m => m.id == "adrenals" || m.id == "sweetbread"); // long gone
        return a;
    }

    public static HarvestAnatomyData Jiangshi()
    {
        HarvestAnatomyData a = Folk("jiangshi", "Jiangshi", 70f, 1.8f, "deer", 2f, 1.15f, Tone(0.56f, 0.65f, 0.6f), Tone(0.08f, 0.07f, 0.1f), Tone(0.38f, 0.36f, 0.34f),
            "A magistrate who would not lie still. It hops, it can not see you, and it can hear you breathing. Do not tear the paper off.", "Jiangshi", "Gangshi", "Hopping Corpse");
        Undying(a);
        a.Resist(ElementType.Fire, -0.3f);
        a.Region("head").Weak(1.5f).Named("Head (and the talisman)");
        Claws2(a, "Corpse nail", 5f);
        Gear(a, "talisman", "Yellow talisman", "head", 1, 44f, 0.01f, Tone(0.9f, 0.78f, 0.3f), "Cinnabar on yellow paper. It was the only thing holding him. Keep it dry.", tier: 4).Uses(HarvestUse.Alchemy | HarvestUse.Trade);
        Gear(a, "silk", "Court silk", "chest", 2, 17f, 0.8f, Tone(0.13f, 0.18f, 0.33f), "Embroidered with a crane. The crane has its eyes shut.", tier: 2);
        Gear(a, "beads", "Court bead", "neck", 5, 4f, 0.02f, Tone(0.7f, 0.23f, 0.17f), "Coral. A hundred and eight of them, once.");
        return a;
    }

    // ================================================================== what was made
    /// <summary>A body that was built: nothing in it bleeds, and nothing in it tires.</summary>
    private static HarvestAnatomyData Made(string id, string name, float mass, float height, float tough, float armor, Color skin, Color light, string text, params string[] types)
    {
        HarvestAnatomyData a = Body(HarvestBodyPlan.Biped, id, name, mass, height, "bear", tough, skin, light, skin, text, types);
        a.Resist(ElementType.Poison, 1f);
        a.Resist(ElementType.Fire, 0.3f);
        a.regions = LifelessBiped(armor, 1.3f);
        return a;
    }

    public static HarvestAnatomyData LivingArmour()
    {
        HarvestAnatomyData a = Made("living_armour", "Living armour", 62f, 2f, 1.25f, 0.5f, Tone(0.55f, 0.58f, 0.61f), Tone(0.56f, 0.88f, 1f), "Nobody is in there. Somebody used to be. Strike the gaps, where the light shows.",
            "Living Armour", "Living Armor", "Animated Armour", "Haunted Armour");
        a.Resist(ElementType.Lightning, -0.4f);
        a.Region("neck").Weak(1.9f).Named("Gorget (the light shows)");
        Gear(a, "plates", "Haunted plate", "chest", 3, 15f, 2.6f, a.hideColor, "Good steel. At night it stands up in the corner.", tier: 2);
        Gear(a, "greaves", "Haunted greave", "leg_l", 1, 10f, 1.6f, a.hideColor, "It fits nobody, and it tries.", tier: 2).From("leg_r");
        Gear(a, "plume", "Red plume", "head", 1, 12f, 0.1f, Tone(0.56f, 0.12f, 0.13f), "Not one moth has touched it. Moths have sense.", tier: 2);
        Essence(a, "wick", "The light inside", "chest", 58f, "mana_essence", 2.2f, Tone(0.56f, 0.88f, 1f), "A duty nobody ever released it from.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData Statue()
    {
        HarvestAnatomyData a = Made("statue", "Animated statue", 900f, 2.3f, 1.35f, 0.45f, Tone(0.84f, 0.83f, 0.79f), Tone(1f, 0.88f, 0.54f), "A hero, in marble. Blades slide off him; a hammer finds the cracks.", "Animated Statue", "Living Statue", "Marble Guardian");
        Shield(a, "Marble shield", 0.9f);
        a.Add(Material("marble", "Warm marble", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("chest", 3).From("leg_l", 2).From("leg_r", 2).Count().Hard(0.5f).Worth(9f, 6f, 5f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor)
            .Describe("It keeps the warmth of a hand. Sculptors say that is normal. They do not sound sure."));
        Gear(a, "head_piece", "Hero's head", "head", 1, 85f, 22f, a.hideColor, "The nose is intact. Collectors will not believe their luck, nor ask about yours.", tier: 4).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        Essence(a, "will", "The sculptor's will", "chest", 64f, "mana_essence", 2.4f, Tone(1f, 0.88f, 0.54f), "He asked for it to come alive. Nobody thinks these things through.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData StoneGiant()
    {
        HarvestAnatomyData a = Made("stone_giant", "Stone giant", 7800f, 4.5f, 1.5f, 0.5f, Tone(0.53f, 0.52f, 0.49f), Tone(0.45f, 0.55f, 0.25f), "Older than the road you came by. It does not mind arrows. Picks, it minds.", "Stone Giant", "Rock Giant", "Mountain Giant");
        a.Resist(ElementType.Earth, 0.8f);
        a.Resist(ElementType.Water, -0.2f);
        a.Add(Material("slabs", "Living slab", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("chest", 3).From("arm_l", 2).From("arm_r", 2).Count().Hard(0.55f).Worth(13f, 14f, 6f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor)
            .Describe("Lay it in a wall and the wall mends itself."));
        a.Add(Material("ore", "Vein of ore", HarvestMaterialKind.Other, HarvestMethod.Bones, "scale").From("leg_l", 2).From("leg_r", 2).From("belly", 2).Count().Rare(0.7f, 6).Hard(0.6f).Worth(28f, 3f, 9f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.72f, 0.58f, 0.3f))
            .Describe("Its blood, if you like. Silver, mostly; sometimes better."));
        Gear(a, "birch", "Birch from its shoulder", "arm_l", 1, 26f, 9f, Tone(0.85f, 0.83f, 0.78f), "Plant it somewhere kind. It has seen more country than you have.", tier: 3);
        Essence(a, "heartstone", "Heartstone", "chest", 140f, "vital_essence", 3f, Tone(1f, 0.7f, 0.28f), "It beats once a day. Put your ear to it and wait.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData Colossus()
    {
        HarvestAnatomyData a = Made("colossus", "Colossus", 26000f, 7.5f, 1.7f, 0.6f, Tone(0.6f, 0.42f, 0.22f), Tone(0.31f, 0.6f, 0.52f), "Cast to guard a harbour. The furnace in its chest is the one soft thing about it, and it is not very soft.", "Colossus", "Bronze Colossus", "Bronze Giant", "Talos");
        a.Resist(ElementType.Fire, 0.9f);
        a.Resist(ElementType.Lightning, -0.4f);
        a.Resist(ElementType.Ice, -0.2f);
        a.Region("chest").Weak(1.4f).Named("Chest (the furnace)");
        a.Add(Material("bronze", "Harbour bronze", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("chest", 4).From("arm_l", 3).From("arm_r", 3).From("leg_l", 4).From("leg_r", 4).Count().Hard(0.55f).Worth(22f, 18f, 8f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor)
            .Describe("Nobody has the recipe any more. It rings for a full minute."));
        Gear(a, "rivets", "Bronze rivet", "chest", 6, 5f, 1.4f, Tone(0.66f, 0.48f, 0.24f), "As big as a fist. Children collect them.");
        Gear(a, "ichor_plug", "Heel plug", "leg_l", 1, 75f, 3f, Tone(0.31f, 0.6f, 0.52f), "Everything that ran in it ran out here, in the old story. In this one, too.", tier: 4);
        Essence(a, "furnace", "Furnace heart", "chest", 220f, "ember_spirit", 5f, Tone(1f, 0.69f, 0.29f), "Burning since before the city had a name. It would heat the city.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData Gargoyle()
    {
        HarvestAnatomyData a = Made("gargoyle", "Gargoyle", 240f, 1.7f, 1.3f, 0.4f, Tone(0.55f, 0.55f, 0.54f), Tone(0.42f, 0.49f, 0.26f), "A waterspout with opinions. When it goes grey and quiet it is mending: hit it before, not during.", "Gargoyle", "Grotesque", "Stone Imp");
        a.Resist(ElementType.Earth, 0.5f);
        TailBehind(a, 0.4f);
        foreach (string side in new[] { "l", "r" })
        {
            bool left = side == "l";
            HarvestRegion wing = Region("wing_" + side, 0f, 0f, 1f, 0f, 0f).Armor(0.25f).Band(0.55f, 1f, 0f, 0.4f).Side(left ? BodySide.Left : BodySide.Right, 0.9f).Mult(0.6f).Named(left ? "Left wing" : "Right wing").Parts(left ? "LeftWing" : "RightWing", "Wings");
            wing.drawShape = HarvestDrawShape.Outline;
            wing.drawBehind = true;
            float x0 = left ? 0.62f : 0.38f, d = left ? 1f : -1f;
            wing.outline = new List<Vector2> { new Vector2(x0, 0.78f), new Vector2(x0 + 0.12f * d, 0.95f), new Vector2(x0 + 0.34f * d, 0.9f), new Vector2(x0 + 0.36f * d, 0.6f), new Vector2(x0 + 0.24f * d, 0.66f), new Vector2(x0 + 0.14f * d, 0.5f) };
            a.regions.Add(wing);
        }
        a.Add(Material("chips", "Gargoyle stone", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("chest", 2).From("leg_l").From("leg_r").Count().Hard(0.45f).Worth(8f, 3f, 4f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor)
            .Describe("Masons mix a little into the mortar. Their cathedrals complain in the rain, but they stand."));
        a.Add(Material("wing_slate", "Wing slate", HarvestMaterialKind.Other, HarvestMethod.Trophies, "membrane").From("wing_l").From("wing_r").Count().Hard(0.4f).Worth(16f, 2f, 7f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.42f, 0.43f, 0.42f)).Describe("Stone, as thin as parchment, and it bends."));
        a.Add(Material("horns", "Gargoyle horn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("head", 2).Count().Hard(0.4f).Worth(11f, 0.7f, 5f, 2).Tint(a.hideColor));
        Essence(a, "ember_eye", "Ember eye", "head", 32f, "ember_spirit", 1.2f, Tone(1f, 0.42f, 0.23f), "It follows you round the room. Turn the jar.", tier: 3);
        return a;
    }
}
