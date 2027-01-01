using System.Collections.Generic;
using UnityEngine;
using static HarvestBuild;

/// <summary>
/// The bodies of the newcomers to the creature collection: crowned bears, warlords, spell-casters and things nobody had a name for.
/// </summary>
public static partial class HarvestDefaults
{
    /// <summary>The anatomies of the newcomers (fresh copies; <see cref="Anatomies"/> has them too).</summary>
    public static List<HarvestAnatomyData> Newcomers() => new List<HarvestAnatomyData>
    {
        AntlerBear(), Owlbear(), GloomBat(), TuskWarlord(), CrocBrute(), Reaper(), OrcShaman(), SwampWitch(), SkullHermit(), AnglerFiend(),
        MothQueen(), BeetleKnight(), Candlekin(), DeepSeer(), WalkingTotem(), Jackalope(), CrystalStag(), MawWorm(), LanternSnail(), TomeMimic(),
    };

    public static HarvestAnatomyData AntlerBear()
    {
        HarvestAnatomyData a = Beast("antler_bear", "Antler bear", 420f, 1.55f, "bear", 3.4f, 1.2f, Tone(0.18f, 0.29f, 0.24f), Tone(0.11f, 0.18f, 0.16f), DarkMeat, false, "The forest gave him a crown, and he has been defending both ever since. Put the axe down where he can see it.", "Antler Bear", "Horned Bear", "Forest King");
        a.regeneration = 0.3f;
        a.Resist(ElementType.Earth, 0.5f);
        a.Resist(ElementType.Poison, 0.3f);
        a.Resist(ElementType.Fire, -0.3f);
        PairOf(a, "antler", "Antler", "antler", Region("antler", 0f, 0f, 1f, 0f, 0f).Armor(0.5f).Band(0.9f, 1f, 0.75f, 1f).Side(BodySide.Left, 0.3f).Mult(0.4f), new Vector2(0.06f, 0.02f),
            0.80f, 0.84f, 0.76f, 0.93f, 0.79f, 0.99f, 0.82f, 0.92f, 0.83f, 0.85f);
        Piece(a, "antlers", "Crown antler", HarvestMaterialKind.Horn, "antler", 0.5f, 95f, 3f, 4, Tone(0.85f, 0.71f, 0.47f), "It is still growing. Hang it over the door, and leave room.", "antler_l", "antler_r");
        Claws(a, "claws", "Antler bear claw", 5, 5, 11f, 0.5f);
        TeethOf(a, "Antler bear fang", 4, 14f, "fangs");
        a.Add(Material("moss", "King's moss", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("back", 4).From("shoulder", 2).Count().Hard(0.2f).Worth(9f, 0.1f, 4f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("restorative_essence", 1f, 0.7f).Tint(Tone(0.61f, 0.76f, 0.24f)).Describe("It closes wounds, and smells of rain."));
        Essence(a, "greenheart", "Green heartbeat", "ribs", 130f, "vital_essence", 6f, Tone(0.6f, 0.95f, 0.45f), "Plant it. Stand back.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData Owlbear()
    {
        HarvestAnatomyData a = Beast("owlbear", "Owlbear", 360f, 1.5f, "bear", 2.8f, 1.15f, Tone(0.48f, 0.29f, 0.16f), Tone(0.73f, 0.46f, 0.23f), DarkMeat, false, "Somebody made the first one on purpose, and nobody has admitted to it. It hears you blink.", "Owlbear", "Owl Bear");
        a.Add(Material("feathers", "Owlbear feather", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("shoulder").From("neck", 1, 0.6f).Yield(14f, 22f, "feather").Hard(0.35f).Worth(5f, 0.02f, 5f, 2).Tint(Tone(0.85f, 0.62f, 0.36f)).Describe("Makes no sound when it falls. Nor does he."));
        Claws(a, "claws", "Owlbear talon", 5, 5, 9f, 0.5f);
        Piece(a, "beak", "Owlbear beak", HarvestMaterialKind.Horn, "beak", 0.5f, 48f, 1.2f, 3, Tone(0.94f, 0.65f, 0.16f), "Cracks walnuts, coconuts and helmets.", "head");
        a.Add(Material("owl_eyes", "Owlbear eye", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("head", 2).Count().Hard(0.65f, 6).Spoils(30f).TakeWithin(20f).Worth(40f, 0.1f, 11f, 3).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(Tone(1f, 0.82f, 0.12f)).Describe("Held up at night, it is as good as a lamp. It follows you."));
        Essence(a, "hush", "A jar of hush", "neck", 58f, "zephyr_essence", 2.5f, Tone(0.9f, 0.85f, 0.7f), "Open it in a noisy tavern.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData GloomBat()
    {
        HarvestAnatomyData a = Winged("gloom_bat", "Gloom bat", 34f, 0.95f, 1.2f, 0.95f, Tone(0.36f, 0.23f, 0.71f), Tone(1f, 0.56f, 0.23f), "A mouth that learned to fly. Everything else is an afterthought. Keep your hands inside the cart.", "Gloom Bat", "Maw Bat", "Flying Maw");
        Without(a, "neck");
        Without(a, "tail");
        a.Region("head").Named("Brow and eyes");
        a.Region("breast").Named("Jaw");
        a.Region("belly").Named("Back of the ball");
        a.Resist(ElementType.Dark, 0.5f);
        a.Resist(ElementType.Holy, -0.3f);
        a.materials.Insert(0, Material("skin", "Gloom bat velvet", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("breast").Yield(1f, 1f, "pelt").Hard(0.4f).Spoils(110f).Worth(26f, 1.2f, 9f, 2).PlainHide().Tint(a.hideColor).Describe("Purple right through. Popular with people who write poems."));
        WingSkin(a, "Gloom bat wing", 22f, Tone(1f, 0.56f, 0.23f), "Lampshades made of it make every room look like evening.", 2);
        TeethOf(a, "Gloom bat tooth", 12, 4f, "fangs");
        Piece(a, "ears", "Gloom bat ear", HarvestMaterialKind.Other, "paw", 0.25f, 9f, 0.1f, 2, Tone(1f, 0.54f, 0.36f), "You can hear a purse open in the next village.", "head").From("head");
        Essence(a, "gloom", "Bottled dusk", "belly", 24f, "umbral_essence", 1.5f, Tone(0.55f, 0.35f, 0.95f), "Pour it out for a good night's sleep.", tier: 2);
        return a;
    }

    public static HarvestAnatomyData TuskWarlord()
    {
        HarvestAnatomyData a = Folk("tusk_warlord", "Tusk warlord", 360f, 2.25f, "boar", 3.2f, 1.35f, Tone(0.66f, 0.28f, 0.18f), Tone(0.14f, 0.13f, 0.17f), DarkMeat, "Three clans, one banner, no questions. The banner is a boar; so is he. He fights better when he is losing.", "Tusk Warlord", "Boarman", "Boar Warlord");
        TusksOf(a, "Warlord's tusk", 55f, "Carved with the names of the villages. There is no room left.");
        Cuts(a, "Warlord bacon", 6f, 10f, 2f, 28f, "You are not proud of it. It is very good.", "chest", "belly", "leg_l", "leg_r");
        Gear(a, "cleaver", "Door-long cleaver", "arm_r", 1, 120f, 14f, Tone(0.68f, 0.72f, 0.78f), "It was a gate once.", tier: 3);
        Gear(a, "shoulders", "Spiked shoulder", "arm_l", 1, 34f, 5f, Tone(0.29f, 0.31f, 0.37f), "For doors, and for disagreements.", tier: 2).From("arm_r");
        Gear(a, "buckle", "Golden buckle", "pelvis", 1, 60f, 0.6f, Tone(0.94f, 0.7f, 0.23f), "The size of a plate. He ate off it.", tier: 3);
        Gear(a, "ring", "Nose ring of command", "head", 1, 42f, 0.1f, Tone(0.94f, 0.7f, 0.23f), "Whoever holds it gives the orders. Briefly.", tier: 3);
        Essence(a, "rage", "Warlord's temper", "chest", 88f, "berserker_essence", 3f, Tone(1f, 0.35f, 0.15f), "It boils without a fire.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData CrocBrute()
    {
        HarvestAnatomyData a = Folk("croc_brute", "Croc brute", 320f, 2.1f, "drake", 2.8f, 1.35f, Tone(0.18f, 0.64f, 0.42f), Tone(0.06f, 0.35f, 0.31f), Tone(0.85f, 0.62f, 0.55f), "The ship went down with all hands. The anchor did not. He comes up where the water is brown and the mules are thirsty.", "Croc Brute", "Crocodile Man", "Crocfolk");
        TailBehind(a, 0.25f);
        a.Resist(ElementType.Water, 0.7f);
        a.Resist(ElementType.Ice, -0.3f);
        TeethOf(a, "Croc brute tooth", 8, 9f, "fangs");
        Cuts(a, "Tail steak", 5f, 8f, 2f, 26f, "Chicken, people say. People have not met this chicken.", "tail", "leg_l", "leg_r");
        a.Add(Material("keels", "Back keel", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("chest", 6).From("tail", 4).Count().Hard(0.5f).Worth(9f, 0.3f, 5f, 2).Tint(a.hairColor).Describe("Sewn on a coat they turn a knife, and every head in the street."));
        Gear(a, "anchor", "Ship's anchor", "arm_r", 1, 90f, 30f, Tone(0.25f, 0.27f, 0.34f), "The name of the ship is still on it. Do not read it out near the sea.", tier: 3);
        Gear(a, "buckle", "Captain's buckle", "pelvis", 1, 32f, 0.4f, Tone(0.94f, 0.7f, 0.23f), "He did not ask the captain.", tier: 2);
        Gear(a, "swallowed", "Swallowed watch", "belly", 1, 28f, 0.1f, Tone(0.85f, 0.75f, 0.45f), "It is still ticking. That is how you heard him coming.", 0.5f, 3);
        return a;
    }

    public static HarvestAnatomyData Reaper()
    {
        HarvestAnatomyData a = Spirit("reaper", "Reaper", 2.5f, Tone(0.29f, 0.13f, 0.31f), Tone(1f, 0.71f, 0.23f), "It keeps a list. It is very sorry, and it is never early. If it asks for your name, give it somebody's you dislike.", "Reaper", "Grim Reaper", "Collector of Souls");
        a.mass = 40f;
        a.toughness = 1.3f;
        a.Resist(ElementType.Dark, 0.9f);
        a.Resist(ElementType.Holy, -0.5f);
        a.Add(Material("shroud", "Reaper's cloth", HarvestMaterialKind.Other, HarvestMethod.Trophies, "hide").From("shroud", 3).From("chest", 2).Count().Hard(0.35f).Worth(44f, 0.2f, 9f, 4).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor).Describe("Nobody has ever seen who wears it. That is rather the point."));
        Gear(a, "scythe", "Collector's scythe", "arm_r", 1, 320f, 5f, Tone(0.78f, 0.82f, 0.88f), "The edge is so thin that it is only there on one side.", tier: 5);
        Gear(a, "clasp", "Ember clasp", "chest", 1, 85f, 0.2f, Tone(1f, 0.42f, 0.18f), "Warm. The only thing about it that is.", tier: 4);
        Gear(a, "list", "Page of the list", "belly", 1, 66f, 0.01f, Tone(0.9f, 0.85f, 0.7f), "Yours is not on it. It is on the next page.", 0.6f, 4);
        a.Add(Material("fingers", "Reaper's finger", HarvestMaterialKind.Bone, HarvestMethod.Bones, "claw").From("arm_l", 4).From("arm_r", 4).Count().Hard(0.4f).Worth(7f, 0.03f, 5f, 3).Tint(Ivory).Describe("Each one points at somebody."));
        Essence(a, "lanterns", "Two small lights", "head", 190f, "umbral_essence", 6f, a.hairColor, "They were somebody's. They were everybody's.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData OrcShaman()
    {
        HarvestAnatomyData a = Folk("orc_shaman", "Orc shaman", 105f, 1.9f, "bear", 1.8f, 1.05f, Tone(0.31f, 0.56f, 0.63f), Tone(0.91f, 0.89f, 0.82f), DarkMeat, "The crow on the staff is the one you should be listening to. Break up the chanting, and keep off the grass.", "Orc Shaman", "Orc Witch Doctor", "Storm Caller");
        a.Resist(ElementType.Lightning, 0.6f);
        a.Resist(ElementType.Earth, 0.3f);
        TusksOf(a, "Shaman's tusk", 16f, "There are weather signs scratched into it. Most of them say rain.");
        Gear(a, "staff", "Crow staff", "arm_r", 1, 95f, 2.2f, Tone(0.48f, 0.33f, 0.21f), "The crow does not like you. It never liked him either.", tier: 3);
        Gear(a, "mask", "Horned wolf skull", "head", 1, 44f, 1.1f, Ivory, "Wear it and wolves will explain themselves.", tier: 3);
        Gear(a, "cloak", "Feather cloak", "chest", 1, 38f, 1.4f, Tone(0.18f, 0.54f, 0.56f), "Forty birds, all of whom gave one willingly. So he says.", tier: 2);
        Gear(a, "skulls", "Little belt skull", "pelvis", 3, 5f, 0.2f, Ivory, "They rattle when somebody lies.");
        Gear(a, "herbs", "Herb pouch", "belly", 1, 14f, 0.2f, Tone(0.48f, 0.6f, 0.3f), "Half of it is medicine. He never said which half.", 0.8f, 2);
        Essence(a, "thunder", "Folded thunderstorm", "chest", 74f, "storm_essence", 3f, Tone(0.6f, 0.9f, 1f), "Do not shake.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData SwampWitch()
    {
        HarvestAnatomyData a = Fighter("swamp_witch", "Swamp witch", 58f, 1.85f, 1f, 0.02f, Tone(0.66f, 0.77f, 0.54f), Tone(0.34f, 0.19f, 0.49f), "She has your name in a jar. It is a small jar. Be polite, be quick, and do not eat the cake.", "Swamp Witch", "Witch", "Hag");
        a.Resist(ElementType.Poison, 0.7f);
        a.Resist(ElementType.Dark, 0.4f);
        a.Resist(ElementType.Fire, -0.3f);
        Gear(a, "staff", "Caged light", "arm_r", 1, 84f, 1.8f, Tone(0.72f, 1f, 0.35f), "It is not a lamp. Do not open the cage to check.", tier: 3);
        Gear(a, "hat", "Pointed hat", "head", 1, 40f, 0.4f, Tone(0.42f, 0.24f, 0.59f), "There is more room in it than there should be.", tier: 3);
        a.Add(Material("jars", "Jar of something", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("pelvis", 4).Count().Hard(0.25f).Worth(18f, 0.2f, 6f, 2).Fragile().Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("venom", 1.5f, 0.8f).Tint(Tone(0.35f, 0.88f, 0.63f)).Describe("The label says: no."));
        Gear(a, "dress", "Mud-proof dress", "chest", 1, 16f, 1.5f, Tone(0.34f, 0.19f, 0.49f), "Not one splash on it, in that swamp.", tier: 2);
        Gear(a, "book", "Book of small curses", "belly", 1, 78f, 0.7f, Tone(0.4f, 0.26f, 0.2f), "Itching, hiccups, rain on washing day. Chapter nine is missing.", 0.5f, 4);
        Gear(a, "boots", "Seven-puddle boots", "leg_l", 1, 9f, 0.5f, Tone(0.16f, 0.1f, 0.18f), "One step, seven puddles.").From("leg_r");
        Essence(a, "hex", "Unfinished hex", "head", 62f, "venom", 3f, Tone(0.72f, 1f, 0.35f), "It only needs a name at the end.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData SkullHermit()
    {
        HarvestAnatomyData a = CrabTurtle();
        a.id = "skull_hermit";
        a.displayName = "Skull hermit";
        a.mass = 420f;
        a.referenceHeight = 1.8f;
        a.description = "Everybody needs a house. This one used to have opinions. Strike at the crab below, never at the skull.";
        a.mobTypes = new List<string> { "Skull Hermit", "Giant Hermit Crab", "Hermit Crab" };
        a.hideColor = Tone(0.91f, 0.31f, 0.23f);
        a.hairColor = Tone(0.95f, 0.89f, 0.75f);
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Crab-turtle", "Skull hermit");
        HarvestRegion house = a.regions.Find(r => r.bodyParts.Contains("Shell"));
        house.Named("The skull it lives in");
        a.materials.RemoveAll(m => m.id == "shell" || m.id == "scutes");
        a.Add(Material("skull", "House of bone", HarvestMaterialKind.Bone, HarvestMethod.Trophies, "skull").From(house.id).Count().Hard(0.6f, 8).Worth(130f, 30f, 16f, 4).Uses(HarvestUse.Crafting | HarvestUse.Trophy | HarvestUse.Trade).Tint(Ivory).Describe("Three rooms, a good roof, a view through two windows. The last owner was a giant."));
        Piece(a, "horns", "Great curled horn", HarvestMaterialKind.Horn, "horn", 0.5f, 52f, 6f, 3, Tone(0.35f, 0.23f, 0.29f), "Blow into it. Everybody within a mile will come and look.", house.id).From(house.id);
        a.Add(Material("coral", "Rooftop coral", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From(house.id, 5).Count().Hard(0.3f).Worth(11f, 0.2f, 4f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade | HarvestUse.Alchemy).Alchemy("kelp_gel", 1f, 0.7f).Tint(Tone(1f, 0.48f, 0.66f)).Describe("It likes the height."));
        Essence(a, "tenant", "The other tenant", house.id, 72f, "umbral_essence", 2.5f, Tone(0.29f, 0.94f, 0.82f), "The lights in the sockets were not the crab's.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData AnglerFiend()
    {
        HarvestAnatomyData a = Folk("angler_fiend", "Angler fiend", 165f, 1.85f, "snake", 2.2f, 1.1f, Tone(0.16f, 0.44f, 0.66f), Tone(1f, 0.42f, 0.29f), Tone(0.9f, 0.72f, 0.62f), "If you see a little lantern in the mist by the water, somebody is carrying it. Sort of.", "Angler Fiend", "Deep One", "Anglerfish Man");
        TailBehind(a, 0f, "Tail fin");
        a.Resist(ElementType.Water, 1f);
        a.Resist(ElementType.Lightning, -0.5f);
        a.Resist(ElementType.Ice, 0.3f);
        a.regions.Add(Region("stalk_lure", 0f, 0f, 0f, 0f, 1f).Band(0.95f, 1f, 0.7f, 1f).Weak(1.4f).React(HarvestRegionReaction.Stagger).Named("The lantern").Parts("Lure").Drawn(0.54f, 0.95f, 0.62f, 1f, 0.72f, 0.97f, 0.74f, 0.88f, 0.69f, 0.9f, 0.64f, 0.96f));
        a.Add(Material("lantern", "Living lantern", HarvestMaterialKind.Organ, HarvestMethod.Trophies, "gland").From("stalk_lure").Count().Hard(0.5f, 6).Spoils(900f).Worth(110f, 0.3f, 15f, 4).Fragile().Uses(HarvestUse.Crafting | HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("gill_essence", 2f, 0.8f).Tint(Tone(0.55f, 1f, 0.88f)).Describe("It burns for years, under water, and things come to look at it."));
        TeethOf(a, "Angler tooth", 10, 6f, "fangs");
        a.Add(Material("fins", "Fire-coloured fin", HarvestMaterialKind.Hide, HarvestMethod.Trophies, "membrane").From("head", 2).From("arm_l").From("arm_r").From("tail").Count().Hard(0.35f).Worth(13f, 0.1f, 5f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor).Describe("Fans, in both senses."));
        Cuts(a, "Angler fillet", 3f, 5f, 2f, 24f, "White, firm, and it glows a little. That is normal.", "chest", "belly", "leg_l", "leg_r");
        return a;
    }

    public static HarvestAnatomyData MothQueen()
    {
        HarvestAnatomyData a = Fighter("moth_queen", "Moth queen", 42f, 1.9f, 0.95f, 0f, Tone(0.95f, 0.89f, 0.78f), Tone(0.76f, 0.23f, 0.42f), "She came to the light, and she is keeping it. Lose the wings and she walks; she hates walking.", "Moth Queen", "Moth Lady", "Mothwoman");
        TailBehind(a, 0f, "Abdomen");
        WingsBehind(a, 0f);
        a.Resist(ElementType.Wind, 0.5f);
        a.Resist(ElementType.Fire, -0.5f);
        Piece(a, "wings", "Queen's wing", HarvestMaterialKind.Hide, "membrane", 0.35f, 85f, 0.4f, 4, Tone(0.95f, 0.63f, 0.24f), "The eyes on it close at night. Hang it facing the wall.", "wing_l", "wing_r");
        a.Add(Material("dust", "Sleeping dust", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("wing_l", 2).From("wing_r", 2).Count().Hard(0.25f).Worth(16f, 0.05f, 6f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("somnine", 1.5f, 0.8f).Tint(Tone(1f, 0.88f, 0.6f)).Describe("A pinch for a nap. Two pinches for a hundred years."));
        Piece(a, "feelers", "Feathered feeler", HarvestMaterialKind.Other, "feathers", 0.25f, 22f, 0.05f, 3, Tone(0.91f, 0.54f, 0.23f), "It turns towards whoever is thinking about you.", "head").From("head");
        a.Add(Material("ruff", "Moth-queen fleece", HarvestMaterialKind.Other, HarvestMethod.Trophies, "hide").From("chest").From("neck").Count().Hard(0.3f).Worth(34f, 0.4f, 8f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(1f, 0.96f, 0.89f)).Describe("The softest collar there is, and it will eat your other coats."));
        a.Add(Material("silk", "Royal silk gland", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("tail").Count().Hard(0.55f, 6).Spoils(90f).TakeWithin(30f).Worth(58f, 0.3f, 11f, 4).Fragile().Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.93f, 0.9f, 0.8f)).Describe("Nine miles of thread, if you are patient and it is fresh."));
        Gear(a, "crown", "Little gold crown", "head", 1, 90f, 0.2f, Tone(0.95f, 0.75f, 0.23f), "Who crowned her? The others did. All eleven thousand.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData BeetleKnight()
    {
        HarvestAnatomyData a = Fighter("beetle_knight", "Beetle knight", 260f, 2.1f, 1.35f, 0.4f, Tone(0.05f, 0.5f, 0.45f), Tone(0.23f, 0.16f, 0.24f), "The armour does not come off. It never has. Aim for the soft yellow plates in front, and never for the back.", "Beetle Knight", "Stag Knight", "Scarab Knight");
        a.Region("belly").Armor(0.05f).Weak(1.5f).Named("Belly plates (the soft side)");
        a.Resist(ElementType.Poison, 0.5f);
        a.Resist(ElementType.Earth, 0.3f);
        a.Resist(ElementType.Ice, -0.3f);
        HarvestRegion shell = Region("shell", 0f, 0f, 1f, 0f, 0f).Armor(0.8f).Band(0.45f, 0.85f, 0f, 0.35f).Mult(0.3f).Named("Wing cases").Parts("Shell", "Carapace").Drawn(0.3f, 0.78f, 0.5f, 0.83f, 0.7f, 0.78f, 0.77f, 0.58f, 0.66f, 0.36f, 0.5f, 0.28f, 0.34f, 0.36f, 0.23f, 0.58f);
        shell.drawBehind = true;
        a.regions.Add(shell);
        a.regions.Add(Region("horn", 0f, 0f, 1f, 0f, 0f).Armor(0.6f).Band(0.92f, 1f, 0.6f, 1f).Mult(0.4f).Named("Horn").Parts("Horn").Drawn(0.47f, 0.92f, 0.53f, 0.92f, 0.56f, 0.97f, 0.62f, 1f, 0.5f, 0.98f, 0.38f, 1f, 0.44f, 0.97f));
        Piece(a, "horn", "Forked beetle horn", HarvestMaterialKind.Horn, "horn", 0.55f, 88f, 3f, 4, Tone(0.3f, 0.2f, 0.32f), "He lifted a cart with it once, for a bet.", "horn");
        Piece(a, "elytra", "Wing case", HarvestMaterialKind.Scales, "plate", 0.5f, 64f, 3.5f, 4, Tone(0.2f, 0.62f, 0.68f), "Green, blue, violet: it depends where you stand. It turns rain, arrows and heads.", "shell").From("shell");
        a.Add(Material("plates", "Jade chitin plate", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "plate").From("chest", 2).From("arm_l", 2).From("arm_r", 2).From("leg_l", 2).From("leg_r", 2).Count().Hard(0.5f).Worth(13f, 0.9f, 6f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.14f, 0.62f, 0.53f)).Describe("Half the weight of steel and twice the vanity."));
        Gear(a, "lance", "Horn lance", "arm_r", 1, 110f, 6f, Tone(0.3f, 0.2f, 0.32f), "His father's. Literally.", tier: 4);
        Gear(a, "knees", "Golden knee-cop", "leg_l", 1, 30f, 0.8f, Tone(0.95f, 0.75f, 0.23f), "He kneels to nobody. They are as new.", tier: 3).From("leg_r");
        Essence(a, "oath", "Resin of an oath", "chest", 82f, "tempered_essence", 3f, Tone(1f, 0.66f, 0.29f), "It set hard the day he swore it.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData Candlekin()
    {
        HarvestAnatomyData a = Fighter("candlekin", "Candlekin", 14f, 1.02f, 0.75f, 0f, Tone(0.97f, 0.89f, 0.74f), Tone(0.88f, 0.63f, 0.2f), "Somebody left one burning in a room full of spells. They mean no harm, apart from the fire. Water works.", "Candlekin", "Candle Imp", "Wax Man");
        a.Resist(ElementType.Fire, 1f);
        a.Resist(ElementType.Water, -0.6f);
        a.Resist(ElementType.Wind, -0.3f);
        a.Resist(ElementType.Dark, 0.3f);
        a.Region("head").Named("Head (and the flame on it)");
        a.Region("pelvis").Armor(0.4f).Named("Saucer");
        a.Add(Material("wax", "Waking wax", HarvestMaterialKind.Other, HarvestMethod.Trophies, "fat").From("chest", 2).From("belly", 2).From("arm_l").From("arm_r").From("leg_l").From("leg_r").Count().Hard(0.15f).Worth(4f, 0.4f, 3f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor).Describe("Candles made from it light themselves when you come home. Or when somebody else does."));
        Gear(a, "wick", "Undying wick", "head", 1, 24f, 0.02f, Tone(0.3f, 0.22f, 0.2f), "Pinch it as hard as you like.", tier: 3);
        Gear(a, "saucer", "Brass saucer", "pelvis", 1, 11f, 1.2f, Tone(0.88f, 0.63f, 0.2f), "It has a handle. Somebody used to carry him to bed.", tier: 2);
        Gear(a, "lighter", "Candle on a stick", "arm_r", 1, 15f, 0.5f, Tone(1f, 0.89f, 0.48f), "For lighting other candles. That is how there came to be forty.", tier: 2);
        Essence(a, "flame", "The first flame", "head", 30f, "ember_spirit", 1.5f, Tone(1f, 0.7f, 0.25f), "It remembers the spell, and hums it.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData DeepSeer()
    {
        HarvestAnatomyData a = Folk("deep_seer", "Deep seer", 130f, 2.15f, "snake", 3.4f, 1.15f, Tone(0.54f, 0.29f, 0.66f), Tone(0.07f, 0.23f, 0.37f), Tone(0.9f, 0.8f, 0.86f), "It knows how the tide ends, and would rather show you than tell you. Cut the beard and it loses its place.", "Deep Seer", "Tide Prophet", "Octopus Sorcerer");
        a.Resist(ElementType.Water, 0.9f);
        a.Resist(ElementType.Dark, 0.5f);
        a.Resist(ElementType.Lightning, -0.4f);
        a.Resist(ElementType.Fire, -0.2f);
        PairOf(a, "tentacle", "Tentacle", "beard tentacles", Region("tentacle", 0f, 0.5f, 0f, 0.5f, 0f).Band(0.55f, 0.88f, 0.55f, 1f).Side(BodySide.Left, 0.1f).Mult(0.8f).React(HarvestRegionReaction.Stagger), new Vector2(0f, 0f),
            0.49f, 0.88f, 0.42f, 0.86f, 0.37f, 0.74f, 0.39f, 0.6f, 0.44f, 0.7f, 0.49f, 0.62f);
        a.Add(Material("tentacles", "Prophet's tentacle", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("tentacle_l").From("tentacle_r").Yield(2f, 3f).Hard(0.35f).Spoils(40f).Worth(14f, 0.5f, 7f, 3).Food(18f).Tint(a.hideColor).Describe("Chew slowly. You will know what is for dinner tomorrow."));
        a.Add(Material("ink", "Seer's ink", HarvestMaterialKind.Gland, HarvestMethod.Trophies, "gland").From("head").Count().Hard(0.6f, 6).Spoils(200f).TakeWithin(30f).Worth(70f, 0.3f, 13f, 4).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Crafting | HarvestUse.Trade).Alchemy("umbral_essence", 2f, 0.8f).Tint(Tone(0.12f, 0.08f, 0.2f)).Describe("What you write with it comes true, in the sense that it was going to anyway."));
        Gear(a, "staff", "Pearl between corals", "arm_r", 1, 150f, 2.5f, Tone(0.94f, 0.44f, 0.35f), "The pearl shows the sea. Always a little nearer.", tier: 4);
        Gear(a, "robe", "Robe of the low tide", "chest", 1, 46f, 1.8f, Tone(0.12f, 0.35f, 0.52f), "Dry on the outside. Never on the inside.", tier: 3);
        Gear(a, "girdle", "Sea-stone girdle", "pelvis", 1, 62f, 0.8f, Tone(0.23f, 0.94f, 0.82f), "The stone is a door, for something the size of a shrimp.", tier: 4);
        Essence(a, "vision", "Bottled foresight", "chest", 120f, "gill_essence", 4f, Tone(0.35f, 0.94f, 0.88f), "You already drank it. You did not like it.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData WalkingTotem()
    {
        HarvestAnatomyData a = Fighter("walking_totem", "Walking totem", 620f, 2.8f, 1.5f, 0.45f, Tone(0.54f, 0.35f, 0.22f), Tone(0.82f, 0.27f, 0.18f), "Three ancestors, one pair of legs. They will agree about you if about nothing else. Axes help; so does fire.", "Walking Totem", "Totem Golem", "Totem Guardian");
        a.Resist(ElementType.Poison, 1f);
        a.Resist(ElementType.Earth, 0.5f);
        a.Resist(ElementType.Fire, -0.5f);
        Without(a, "neck");
        a.Region("head").Weak(1.4f).Named("Top head (the bird)");
        a.Region("chest").Named("Middle head (the worried one)");
        a.Region("pelvis").Named("Bottom head (the one that laughs)");
        a.Add(Material("timber", "Carved timber", HarvestMaterialKind.Other, HarvestMethod.Bones, "longbone").From("chest", 2).From("pelvis", 2).From("arm_l", 2).From("arm_r", 2).From("leg_l").From("leg_r").Count().Hard(0.5f).Worth(8f, 4f, 5f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor).Describe("Cedar, two hundred years dry. It still grumbles in the rafters when it rains."));
        Piece(a, "faces", "Ancestor's face", HarvestMaterialKind.Other, "plate", 0.45f, 60f, 5f, 4, Tone(0.96f, 0.9f, 0.78f), "Hang it by the door. It will have an opinion about everybody who comes in.", "chest", "pelvis");
        Piece(a, "beak", "Great carved beak", HarvestMaterialKind.Other, "beak", 0.45f, 48f, 3f, 3, Tone(0.94f, 0.65f, 0.16f), "It clacks at midnight, once.", "head");
        a.Add(Material("plumes", "Painted plume", HarvestMaterialKind.Feathers, HarvestMethod.Trophies, "feather").From("head", 8).Count().Hard(0.25f).Worth(6f, 0.05f, 4f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.88f, 0.31f, 0.23f)).Describe("From a bird as big as a boat. Ask the top head; it knew her."));
        Gear(a, "rope", "Blessed rope", "arm_l", 1, 9f, 0.6f, Tone(0.85f, 0.75f, 0.53f), "Knotted by seven grandmothers.", tier: 2).From("arm_r");
        Essence(a, "ancestors", "Three old voices", "chest", 105f, "vital_essence", 4f, Tone(1f, 0.88f, 0.29f), "All talking at once.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData Jackalope()
    {
        HarvestAnatomyData a = Rabbit();
        a.id = "jackalope";
        a.displayName = "Jackalope";
        a.mass = 9f;
        a.referenceHeight = 0.75f;
        a.toughness = 1f;
        a.description = "Nobody believes in it. It has stopped minding, and started charging. Mind the shins.";
        a.mobTypes = new List<string> { "Jackalope", "Horned Hare", "Antlered Rabbit" };
        a.hideColor = Tone(0.85f, 0.45f, 0.18f);
        a.hairColor = Tone(1f, 0.94f, 0.82f);
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Rabbit", "Jackalope");
        PairOf(a, "antler", "Antler", "antler", Region("antler", 0f, 0f, 1f, 0f, 0f).Armor(0.3f).Band(0.9f, 1f, 0.75f, 1f).Side(BodySide.Left, 0.3f).Mult(0.4f), new Vector2(0.06f, 0.02f),
            0.80f, 0.84f, 0.76f, 0.93f, 0.79f, 0.99f, 0.82f, 0.92f, 0.83f, 0.85f);
        Piece(a, "antlers", "Jackalope antler", HarvestMaterialKind.Horn, "antler", 0.4f, 34f, 0.2f, 3, Tone(0.95f, 0.81f, 0.53f), "Proof. Nobody will believe this either.", "antler_l", "antler_r");
        Essence(a, "doubt", "A drop of doubt", "ribs", 26f, "zephyr_essence", 1f, Tone(1f, 0.85f, 0.6f), "Whoever drinks it is hard to be sure about, for a while.", 0.7f, 3);
        return a;
    }

    public static HarvestAnatomyData CrystalStag()
    {
        HarvestAnatomyData a = Beast("crystal_stag", "Crystal stag", 380f, 2f, "deer", 3.4f, 1.2f, Tone(0.18f, 0.37f, 0.6f), Tone(0.6f, 0.91f, 0.96f), DarkMeat, false, "It drinks from the spring under the mountain, and the mountain has been coming back out. It rings when it runs.", "Crystal Stag", "Crystal Deer", "Gem Stag");
        a.Resist(ElementType.Ice, 0.7f);
        a.Resist(ElementType.Earth, 0.4f);
        a.Resist(ElementType.Lightning, -0.3f);
        a.Region("back").Armor(0.35f);
        PairOf(a, "antler", "Antler", "antler", Region("antler", 0f, 0f, 1f, 0f, 0f).Armor(0.5f).Band(0.9f, 1f, 0.75f, 1f).Side(BodySide.Left, 0.3f).Mult(0.4f), new Vector2(0.06f, 0.02f),
            0.80f, 0.84f, 0.76f, 0.93f, 0.79f, 0.99f, 0.82f, 0.92f, 0.83f, 0.85f);
        Piece(a, "antlers", "Crystal antler", HarvestMaterialKind.Horn, "antler", 0.55f, 120f, 2.5f, 5, Tone(0.72f, 0.96f, 0.96f), "Flick it, and every glass in the room answers.", "antler_l", "antler_r");
        a.Add(Material("crystals", "Living crystal", HarvestMaterialKind.Other, HarvestMethod.Trophies, "fang").From("back", 5).From("shoulder", 2).From("haunch", 2).Count().Hard(0.5f).Worth(24f, 0.3f, 7f, 3).Uses(HarvestUse.Crafting | HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 1f, 0.8f).Tint(Tone(0.48f, 0.94f, 0.94f)).Describe("Put it in water and it grows. Do not put it in a full bath."));
        Piece(a, "hooves", "Ringing hoof", HarvestMaterialKind.Horn, "horn", 0.45f, 18f, 0.5f, 3, Tone(0.54f, 0.94f, 0.94f), "Four of them make a chord.", "foreleg_l", "foreleg_r", "hindleg_l", "hindleg_r");
        Essence(a, "spring", "Water of the deep spring", "ribs", 115f, "rime_essence", 4f, Tone(0.75f, 0.96f, 1f), "Cold enough to hear.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData MawWorm()
    {
        HarvestAnatomyData a = Earthworm();
        a.id = "maw_worm";
        a.displayName = "Maw worm";
        a.mass = 900f;
        a.referenceHeight = 1.5f;
        a.toughness = 1.35f;
        a.description = "Teeth to the middle; nobody has measured further. It has no eyes, because it has never needed to be sure. Stand on stone, and stand still.";
        a.mobTypes = new List<string> { "Maw Worm", "Devourer", "Tunnel Horror" };
        a.hideColor = Tone(0.29f, 0.21f, 0.69f);
        a.hairColor = Tone(1f, 0.76f, 0.29f);
        a.meatColor = Tone(0.72f, 0.3f, 0.45f);
        a.Resist(ElementType.Earth, 0.6f);
        a.Resist(ElementType.Lightning, -0.3f);
        a.Region("head").Weak(1.5f).Named("The maw");
        a.Region("neck").Armor(0.25f).Named("Gullet");
        a.Region("body").Armor(0.3f);
        a.Region("tail").Armor(0.2f);
        a.materials.RemoveAll(m => m.id == "cocoon" || m.id == "bristles" || m.id == "castings");
        foreach (HarvestMaterial m in a.materials)
        {
            m.displayName = m.displayName.Replace("Worm ", "Maw worm ");
            m.value *= 5f;
        }
        TeethOf(a, "Maw worm tooth", 24, 8f, "fangs");
        a.Add(Material("plates", "Maw worm plate", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "plate").From("body", 8).From("tail", 3).Count().Hard(0.5f).Worth(15f, 1.2f, 6f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.54f, 0.42f, 0.94f)).Describe("It wore tunnels through granite with these."));
        Gear(a, "swallowed", "Something it swallowed", "body", 2, 32f, 0.6f, Tone(0.85f, 0.78f, 0.55f), "A boot, a bell, a crown. It did not taste the difference.", 0.6f, 3);
        Essence(a, "hunger", "Distilled hunger", "neck", 92f, "berserker_essence", 3f, Tone(1f, 0.35f, 0.66f), "You will want another.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData LanternSnail()
    {
        HarvestAnatomyData a = New("lantern_snail", "Lantern snail", HarvestBodyPlan.Amorphous, 340f, 1.45f, 8, 12, "It carries the light home, slowly, every night. The house is harder than your sword. The eyes are not, and it cannot aim without them.", "Lantern Snail", "House Snail", "Giant Snail");
        a.hideColor = Tone(0.95f, 0.6f, 0.29f);
        a.hairColor = Tone(0.18f, 0.48f, 0.56f);
        a.meatColor = Tone(0.93f, 0.76f, 0.55f);
        a.toughness = 1.1f;
        a.Resist(ElementType.Holy, 0.6f);
        a.Resist(ElementType.Water, 0.4f);
        a.Resist(ElementType.Fire, -0.2f);
        a.Resist(ElementType.Poison, -0.3f);
        a.regions = new List<HarvestRegion>
        {
            Region("body", 1f, 1.6f, 0f, 0.3f, 1f).Pelt(0.1f, 0.3f, 0.8f, 0.4f).Band(0f, 0.3f, 0.3f, 0.7f).Named("Foot").Parts("Body", "Torso", "Belly", "LowerTorso", "Chest").Drawn(0.28f, 0.04f, 0.72f, 0.04f, 0.74f, 0.2f, 0.5f, 0.24f, 0.28f, 0.18f),
            Region("neck", 1f, 1f, 0f, 0.3f, 0f).Pelt(0.3f, 0.12f, 0.4f, 0.16f).Band(0.1f, 0.4f, 0.7f, 0.9f).Weak(1.3f).Parts("Neck", "Throat").Drawn(0.73f, 0.05f, 0.84f, 0.08f, 0.9f, 0.3f, 0.82f, 0.36f, 0.73f, 0.2f),
            Region("head", 1f, 0.6f, 0f, 0.2f, 0.3f).Pelt(0.35f, 0f, 0.3f, 0.1f).Band(0.3f, 0.55f, 0.88f, 1f).Weak(1.5f).React(HarvestRegionReaction.Stagger).Parts("Head", "Face", "Jaw", "Eyes").Drawn(0.84f, 0.3f, 0.96f, 0.28f, 0.99f, 0.4f, 0.91f, 0.47f, 0.83f, 0.42f),
            Region("tail", 1f, 1f, 0f, 0.3f, 0f).Pelt(0.35f, 0.72f, 0.3f, 0.28f).Band(0f, 0.2f, 0f, 0.3f).Mult(0.6f).React(HarvestRegionReaction.Slow).Parts("Tail").Drawn(0.02f, 0.03f, 0.27f, 0.04f, 0.27f, 0.17f, 0.12f, 0.1f),
            Region("shell", 0f, 0f, 1f, 0f, 0f).Armor(0.8f).Band(0.25f, 1f, 0.1f, 0.65f).Mult(0.25f).Named("House").Parts("Shell", "Carapace", "Back").Drawn(0.24f, 0.24f, 0.5f, 0.26f, 0.7f, 0.34f, 0.74f, 0.58f, 0.62f, 0.8f, 0.42f, 0.86f, 0.22f, 0.74f, 0.15f, 0.5f),
            Region("lantern", 0f, 0f, 0f, 0f, 1f).Armor(0.1f).Band(0.55f, 0.85f, 0.7f, 0.9f).Weak(1.3f).React(HarvestRegionReaction.Stagger).Named("The lantern").Parts("Lantern").Drawn(0.77f, 0.56f, 0.85f, 0.56f, 0.86f, 0.72f, 0.81f, 0.78f, 0.76f, 0.72f),
            Region("stalk_l", 0f, 0.2f, 0f, 0.2f, 0f).Band(0.5f, 0.75f, 0.85f, 1f).Side(BodySide.Left, 0.2f).Weak(1.6f).React(HarvestRegionReaction.Stagger).Named("Left eye-stalk").Parts("LeftStalk", "LeftEye").Drawn(0.88f, 0.47f, 0.91f, 0.47f, 0.92f, 0.64f, 0.88f, 0.64f),
            Region("stalk_r", 0f, 0.2f, 0f, 0.2f, 0f).Band(0.5f, 0.75f, 0.85f, 1f).Side(BodySide.Right, 0.2f).Weak(1.6f).React(HarvestRegionReaction.Stagger).Named("Right eye-stalk").Parts("RightStalk", "RightEye").Drawn(0.93f, 0.47f, 0.96f, 0.46f, 0.99f, 0.62f, 0.95f, 0.64f),
        };
        a.Add(Material("skin", "Lantern snail skin", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("body").Yield(1f, 1f, "skin").Hard(0.4f).Spoils(80f).Worth(18f, 2.5f, 8f, 2).PlainHide().Tint(a.hideColor).Describe("Waterproof, stretchy, and never quite finished being wet."));
        a.Add(Material("meat", "Snail steak", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("body").From("neck", 1, 0.6f).From("tail", 1, 0.6f).Yield(6f, 10f).Hard(0.3f).Needs(HarvestMethods.Hide).Spoils(35f).Worth(3f, 0.8f, 4f).Food(20f).Tint(a.meatColor).Describe("Butter, garlic, courage."));
        a.Add(Material("house", "Snail house", HarvestMaterialKind.Bone, HarvestMethod.Trophies, "plate").From("shell").Count().Hard(0.6f, 8).Worth(140f, 28f, 16f, 4).Uses(HarvestUse.Crafting | HarvestUse.Trophy | HarvestUse.Trade).Tint(a.hairColor).Describe("One long room, wound up. The windows are real. So is the chimney; so is the smoke."));
        a.Add(Material("lantern", "Homing lantern", HarvestMaterialKind.Other, HarvestMethod.Trophies, "gland").From("lantern").Count().Hard(0.35f).Worth(75f, 0.8f, 12f, 4).Fragile().Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(1f, 0.82f, 0.29f)).Describe("It always points the way home. It does not say whose."));
        a.Add(Material("eyes", "Snail eye", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("stalk_l").From("stalk_r").Count().Hard(0.5f, 6).Spoils(30f).TakeWithin(25f).Worth(20f, 0.15f, 7f, 2).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(Tone(1f, 0.97f, 0.89f)).Describe("It looks surprised. It was."));
        a.Add(Material("slime", "Lamp-lit slime", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("body", 3).Count().Hard(0.35f).Spoils(120f).Worth(12f, 0.3f, 5f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("kelp_gel", 2f, 0.9f).Tint(Tone(1f, 0.9f, 0.6f)).Describe("For grazes, burns and squeaking doors."));
        Essence(a, "hearth", "Light of somebody's window", "lantern", 88f, "holy_essence", 3f, Tone(1f, 0.88f, 0.5f), "You feel expected.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData TomeMimic()
    {
        HarvestAnatomyData a = New("tome_mimic", "Tome mimic", HarvestBodyPlan.Amorphous, 38f, 1.3f, 6, 8, "The library is missing nine readers. Strike when it is open, and do not read aloud from it.", "Tome Mimic", "Biting Book", "Living Grimoire");
        a.hideColor = Tone(0.48f, 0.14f, 0.21f);
        a.hairColor = Tone(0.94f, 0.7f, 0.23f);
        a.meatColor = Tone(0.94f, 0.31f, 0.48f);
        a.toughness = 0.95f;
        a.Resist(ElementType.Dark, 0.6f);
        a.Resist(ElementType.Fire, -0.6f);
        a.Resist(ElementType.Water, -0.3f);
        a.regions = new List<HarvestRegion>
        {
            Region("cover", 1f, 0.2f, 0.4f, 0f, 0.3f).Armor(0.35f).Pelt(0.1f, 0.04f, 0.8f, 0.34f).Band(0.5f, 1f).React(HarvestRegionReaction.Stagger).Named("Front cover").Parts("Head", "Lid", "UpperTorso").Drawn(0.14f, 0.5f, 0.86f, 0.74f, 0.84f, 0.9f, 0.1f, 0.68f),
            Region("backcover", 1f, 0.2f, 0.4f, 0f, 0.3f).Armor(0.35f).Pelt(0.1f, 0.62f, 0.8f, 0.34f).Band(0f, 0.5f).Named("Back cover").Parts("Jaw", "LowerTorso", "Belly").Drawn(0.14f, 0.3f, 0.86f, 0.18f, 0.84f, 0.03f, 0.1f, 0.16f),
            Region("binding", 1f, 0.6f, 0.6f, 0.6f, 1f).Armor(0.2f).Pelt(0.2f, 0.4f, 0.6f, 0.2f).Band(0.2f, 0.8f, 0f, 0.3f).Weak(1.3f).Named("Spine").Parts("Body", "Torso", "Chest", "Back").Drawn(0.13f, 0.3f, 0.13f, 0.52f, 0.05f, 0.62f, 0.01f, 0.42f, 0.05f, 0.2f),
            Region("tongue", 0f, 0.8f, 0f, 0.6f, 0f).Band(0.2f, 0.7f, 0.7f, 1f).Weak(1.7f).React(HarvestRegionReaction.Stagger).Named("Tongue").Parts("Tongue", "Mouth").Drawn(0.3f, 0.36f, 0.6f, 0.46f, 0.88f, 0.44f, 0.99f, 0.26f, 0.9f, 0.34f, 0.6f, 0.38f),
            Region("eye", 0f, 0.1f, 0f, 0f, 1f).Band(0.8f, 1f, 0.3f, 0.7f).Weak(2f).React(HarvestRegionReaction.Stagger).Named("The eye on the cover").Parts("Eye", "Eyes").Drawn(0.4f, 0.78f, 0.46f, 0.9f, 0.56f, 0.94f, 0.6f, 0.84f),
        };
        a.Add(Material("leather", "Breathing leather", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("cover").From("backcover").Yield(1f, 2f, "skin").Hard(0.4f).Worth(26f, 1f, 9f, 3).PlainHide().Tint(a.hideColor).Describe("Best not to ask the book what it was before."));
        a.Add(Material("pages", "Page that turns itself", HarvestMaterialKind.Other, HarvestMethod.Trophies, "membrane").From("cover", 6).From("backcover", 6).Count().Hard(0.2f).Worth(7f, 0.02f, 4f, 2).Uses(HarvestUse.Crafting | HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 0.5f, 0.8f).Tint(Tone(1f, 0.95f, 0.82f)).Describe("The text changes when you look away. It gets better."));
        a.Add(Material("fangs", "Bookmark fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("cover", 8).From("backcover", 8).Count().Hard(0.4f).Worth(4f, 0.03f, 3f, 2).Tint(Ivory).Describe("It never lost its place."));
        a.Add(Material("corners", "Brass corner", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("cover", 4).From("backcover", 4).Count().Hard(0.3f).Worth(6f, 0.1f, 3f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor));
        a.Add(Material("tongue", "Silver tongue", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("tongue").Yield(1f, 2f).Hard(0.4f).Spoils(40f).Worth(20f, 0.6f, 8f, 3).Food(12f).Tint(a.meatColor).Describe("Eat it and you speak four languages until the morning. One of them is dead."));
        a.Add(Material("eye", "Reader's eye", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("eye").Count().Hard(0.6f, 6).Spoils(60f).TakeWithin(25f).Worth(54f, 0.2f, 11f, 3).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(Tone(0.48f, 0.94f, 0.35f)).Describe("It is still reading. Left to right."));
        Essence(a, "story", "The last chapter", "binding", 76f, "umbral_essence", 2.5f, Tone(0.55f, 0.3f, 0.85f), "You are in it.", tier: 4);
        return a;
    }
}
