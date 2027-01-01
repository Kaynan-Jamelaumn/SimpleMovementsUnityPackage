using System;
using System.Collections.Generic;
using UnityEngine;
using static HarvestBuild;

/// <summary>
/// The bodies of the great beasts of the creature collection (Characters/Mob/Creatures): hounds, horses and lions that are not
/// only that, mixes nobody asked for, and dragons. A beast is built from the blocks every four-legged animal has; what only one
/// of them has is written out.
/// </summary>
public static partial class HarvestDefaults
{
    /// <summary>The anatomies of the beasts (fresh copies; <see cref="Anatomies"/> has them too).</summary>
    public static List<HarvestAnatomyData> Beasts() => new List<HarvestAnatomyData>
    {
        Manticore(), Sphinx(), Pegasus(), HippogriffBody(), HeadlessMule(), Chupacabra(), DeerWolf(), HorseLizard(), CrabTurtle(), FrogSpider(), JackalScorpion(),
        GorillaMantis(), ThornBeast(), MountainTurtle(), Basilisk(), LandDrake(), EarthDragon(), BoneDragon(), UndeadDragon(),
        Roc(), Cockatrice(), Wyvern(), Naga(), Lamia(), Boitata(), ChickenSnake(),
    };

    // ================================================================== building blocks
    /// <summary>
    /// A beast on four legs with all such a beast has: a pelt, cuts of meat, sinews, bones, organs. How much follows from its
    /// weight; <paramref name="worth"/> is what it fetches beside a deer.
    /// </summary>
    private static HarvestAnatomyData Beast(string id, string name, float mass, float height, string hide, float worth, float tough, Color skin, Color hair, Color meat, bool wings, string text, params string[] types)
    {
        HarvestAnatomyData a = Body(HarvestBodyPlan.Quadruped, id, name, mass, height, hide, tough, skin, hair, meat, text, types);
        a.regions = QuadrupedRegions(wings);
        float size = Mathf.Sqrt(mass / 100f);
        a.Add(Material("pelt", name + " hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(Mathf.Clamp(0.35f + 0.12f * size, 0.35f, 0.75f), Mathf.RoundToInt(4f * worth)).Spoils(150f)
            .Worth(24f * worth * Mathf.Sqrt(size), 5f * size, 10f + 5f * worth, Mathf.Clamp(Mathf.RoundToInt(1f + worth), 1, 4)).Tannery(hide).Tint(skin));
        QuadrupedMeat(a, name, mass < 75f ? 9f * size : Mathf.Max(8.2f, 9f * size), worth);
        QuadrupedTendons(a, name, 2.5f * worth);
        QuadrupedBones(a, name, 2f * worth * Mathf.Sqrt(size));
        Organs(a, name, worth);
        return a;
    }

    /// <summary>Takes a region away, and everything that could only be taken from it.</summary>
    private static void Without(HarvestAnatomyData a, string region)
    {
        a.regions.RemoveAll(r => r.id == region);
        foreach (HarvestMaterial m in a.materials)
            m.sources.RemoveAll(s => s.region == region);
        var gone = new HashSet<string>();
        foreach (HarvestMaterial m in a.materials)
            if (m.sources.Count == 0) gone.Add(m.id);
        a.materials.RemoveAll(m => gone.Contains(m.id));
        foreach (HarvestMaterial m in a.materials)
            m.requires?.RemoveAll(gone.Contains);
    }

    private static void Plumes(HarvestAnatomyData a, string name, float low, float high, float value, Color tint, string text, int tier = 2) =>
        a.Add(Material("feathers", name, HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("wing_l").From("wing_r").Yield(low, high, "feather").Hard(0.4f).Worth(value, 0.03f, 4f + value * 0.4f, tier).Tint(tint).Describe(text));

    private static void WingSkin(HarvestAnatomyData a, string name, float value, Color tint, string text, int tier = 3) =>
        a.Add(Material("membrane", name, HarvestMaterialKind.Hide, HarvestMethod.Skinning, "membrane").From("wing_l").From("wing_r").Count().Hard(0.6f, 6).Spoils(180f).Worth(value, 1.5f, 6f + value * 0.2f, tier).Tint(tint).Describe(text));

    private static void HornsOf(HarvestAnatomyData a, string name, int count, float value, Color tint, string text, int tier = 2, string region = "head") =>
        a.Add(Material("horns", name, HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From(region, count).Count().Hard(0.45f).Worth(value, 0.8f, 5f + value * 0.2f, tier).Tint(tint).Describe(text));

    /// <summary>The bulb at the end of a tail that is carried over the back.</summary>
    private static void StingRegion(HarvestAnatomyData a)
    {
        HarvestRegion sting = Region("stinger", 0f, 0f, 0f, 0.2f, 0.6f).Armor(0.3f).Band(0.85f, 1f, 0f, 0.35f).Weak(1.5f).React(HarvestRegionReaction.Stagger).Named("Stinger").Parts("Stinger", "Sting", "Telson");
        sting.drawShape = HarvestDrawShape.Outline;
        sting.outline = new List<Vector2> { new Vector2(0.03f, 0.79f), new Vector2(0.04f, 0.9f), new Vector2(0.1f, 0.98f), new Vector2(0.19f, 0.97f), new Vector2(0.12f, 0.93f), new Vector2(0.08f, 0.86f), new Vector2(0.07f, 0.79f) };
        a.regions.Add(sting);
    }

    private static void VenomSac(HarvestAnatomyData a, string name, string region, int count, float value, float strength, string text) =>
        a.Add(Material("venom_sac", name, HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From(region, count).Count().Hard(0.7f, 8).Spoils(40f).Worth(value, 0.12f, 6f + value * 0.25f, 3).Fragile().Hazard().Tint(Venom).Alchemy("venom", strength, 0.8f).Describe(text));

    private static readonly Color DarkMeat = new Color(0.55f, 0.16f, 0.15f), RedMeat = new Color(0.66f, 0.2f, 0.18f), PaleMeat = new Color(0.86f, 0.72f, 0.62f);

    // ================================================================== hounds and lions
    public static HarvestAnatomyData Chupacabra()
    {
        HarvestAnatomyData a = Beast("chupacabra", "Chupacabra", 42f, 0.9f, "wolf", 1.3f, 0.95f, Tone(0.43f, 0.42f, 0.38f), Tone(0.12f, 0.11f, 0.1f), DarkMeat, false,
            "It opens a goat with two neat holes and leaves the rest. Keep your collar up, and its back in front of you.", "Chupacabra", "Goat Sucker");
        a.Add(Material("spines", "Chupacabra quill", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("back", 8).From("neck", 4).From("tail", 3).Count().Hard(0.35f).Worth(2.5f, 0.03f, 3f).Tint(Tone(0.12f, 0.11f, 0.1f)).Describe("They rattle when it is near. Shepherds hang one on the gate."));
        a.Add(Material("fangs", "Hollow fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 2).Count().Hard(0.45f).Worth(14f, 0.02f, 7f, 2).Tint(Ivory).Describe("Hollow from root to tip. Surgeons ask no questions and pay well."));
        Essence(a, "crop", "Full crop", "belly", 22f, "sanguine_sap", 2f, Tone(0.6f, 0.08f, 0.1f), "Somebody's goats, mostly.", 0.7f, 2);
        return a;
    }

    public static HarvestAnatomyData DeerWolf()
    {
        HarvestAnatomyData a = Beast("deer_wolf", "Deer-wolf", 78f, 1.1f, "wolf", 1.4f, 1f, Tone(0.54f, 0.5f, 0.47f), Tone(0.66f, 0.41f, 0.23f), RedMeat, false,
            "It grazes until you are close. The antlers are for show; the teeth are not.", "Deer-wolf", "Deerwolf", "Wolf-deer");
        PairOf(a, "antler", "Antler", "antler", Region("antler", 0f, 0f, 1f, 0f, 0f).Armor(0.45f).Band(0.9f, 1f, 0.8f, 1f).Mult(0.5f).React(HarvestRegionReaction.Stagger), new Vector2(-0.03f, 0.02f),
            0.88f, 0.86f, 0.9f, 0.98f, 0.95f, 1f, 0.97f, 0.94f, 0.92f, 0.92f, 0.91f, 0.86f);
        a.Add(Material("antlers", "Deer-wolf antler", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "antler").From("antler_l").From("antler_r").Count().Hard(0.45f).Worth(24f, 1.6f, 8f, 2).Tint(Tone(0.72f, 0.61f, 0.43f)).Describe("It sheds them on a full moon, they say, and grows them back by morning."));
        TeethOf(a, "Deer-wolf fang", 4, 3f, "fangs");
        Essence(a, "musk", "Musk of two minds", "belly", 20f, "zephyr_essence", 1f, Tone(0.7f, 0.5f, 0.3f), "Draws deer. Draws wolves. Choose where you stand.", 0.6f, 2);
        return a;
    }

    public static HarvestAnatomyData JackalScorpion()
    {
        HarvestAnatomyData a = Beast("jackal_scorpion", "Jackal-scorpion", 46f, 1f, "wolf", 1.5f, 1.1f, Tone(0.77f, 0.54f, 0.29f), Tone(0.24f, 0.16f, 0.13f), RedMeat, false,
            "It laughs from behind a dune and stings from behind you. Take the sting, and it has nothing left to laugh about.", "Jackal-scorpion", "Jackalscorpion", "Scorpion Jackal");
        a.Resist(ElementType.Poison, 0.8f);
        Scaled(a, 0.45f, "back", "tail");
        StingRegion(a);
        a.Add(Material("plates", "Jackal-scorpion plate", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From("back", 7).From("tail", 4).Count().Hard(0.4f).Worth(4f, 0.25f, 4f, 2).Tint(Chitin).Describe("They overlap like tiles. Somebody makes very good bracers of them."));
        a.Add(Material("sting", "Jackal-scorpion sting", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("stinger").Count().Hard(0.5f, 4).Worth(26f, 0.2f, 9f, 2).Tint(Tone(0.12f, 0.09f, 0.08f)));
        VenomSac(a, "Desert venom sac", "stinger", 2, 30f, 2.6f, "It burns cold. The antidote is made of the same stuff, by braver people.");
        a.Add(Material("ears", "Jackal ear", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("head", 2).Count().Hard(0.2f).Worth(4f, 0.03f, 3f).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(a.hideColor).Describe("There is a bounty on them in every town with a graveyard."));
        return a;
    }

    public static HarvestAnatomyData Manticore()
    {
        HarvestAnatomyData a = Beast("manticore", "Manticore", 320f, 1.4f, "bear", 2.6f, 1.3f, Tone(0.61f, 0.23f, 0.14f), Tone(0.23f, 0.09f, 0.07f), DarkMeat, true,
            "An old man's face, a lion's body and no mercy in either. It throws its spines; count them, and close in when it has none left.", "Manticore", "Mantichora");
        a.Resist(ElementType.Poison, 0.7f);
        Scaled(a, 0.35f, "tail");
        StingRegion(a);
        WingSkin(a, "Manticore wing", 34f, Tone(0.56f, 0.21f, 0.15f), "Dragon's work on a lion's back. Nobody can say who sewed it on.");
        a.Add(Material("quills", "Manticore spine", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("tail", 10).From("stinger", 6).Count().Hard(0.4f).Worth(5f, 0.05f, 5f, 2).Tint(Ivory).Describe("As long as a forearm, and it throws them. Fletchers hardly need to add anything."));
        a.Add(Material("mane", "Manticore mane", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("neck").From("shoulder").Count().Hard(0.35f).Worth(28f, 1.2f, 8f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade | HarvestUse.Trophy).Tint(a.hairColor).Describe("It was proud of it. Helmets look very well in it."));
        TeethOf(a, "Manticore tooth", 24, 1.4f);
        VenomSac(a, "Manticore venom sac", "stinger", 2, 58f, 4f, "Kills an ox between two breaths. Handle it with somebody else's gloves.");
        return a;
    }

    public static HarvestAnatomyData Sphinx()
    {
        HarvestAnatomyData a = Beast("sphinx", "Sphinx", 340f, 1.5f, "bear", 3f, 1.25f, Tone(0.79f, 0.6f, 0.33f), Tone(0.12f, 0.29f, 0.55f), RedMeat, true,
            "Answer, or fight. The ones who answered are not here to say which was easier.", "Sphinx", "Androsphinx");
        a.Resist(ElementType.Holy, 0.4f);
        a.Resist(ElementType.Lightning, 0.3f);
        Plumes(a, "Sphinx plume", 16f, 26f, 6f, Tone(0.18f, 0.44f, 0.66f), "Blue above, gold below. Scribes say it never blots.", 3);
        Gear(a, "nemes", "Striped headcloth", "head", 1, 70f, 0.6f, Tone(0.85f, 0.65f, 0.24f), "Cloth of gold and blue. It has not faded in four thousand years.", tier: 4).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        Gear(a, "collar", "Broad collar", "neck", 1, 120f, 1.8f, Tone(0.88f, 0.7f, 0.24f), "Nine rows of beads. The ninth spells a name you will not be able to say.", tier: 4).Uses(HarvestUse.Trade);
        Claws(a, "claws", "Sphinx claw", 4, 4, 9f, 0.5f);
        Essence(a, "riddle", "The riddle", "head", 130f, "mana_essence", 4f, Tone(1f, 0.85f, 0.4f), "It rolls about on the tongue. You nearly have it.", tier: 4);
        return a;
    }

    // ================================================================== horses, more or less
    public static HarvestAnatomyData Pegasus()
    {
        HarvestAnatomyData a = Beast("pegasus", "Pegasus", 430f, 1.75f, "cow", 2.4f, 1f, Tone(0.91f, 0.9f, 0.87f), Tone(0.95f, 0.89f, 0.71f), RedMeat, true,
            "There is no honour in this. There is a great deal of money.", "Pegasus", "Winged Horse");
        a.Resist(ElementType.Holy, 0.5f);
        Plumes(a, "Pegasus plume", 18f, 30f, 7f, Tone(0.96f, 0.96f, 0.94f), "Drop one and it takes the whole afternoon to land.", 3);
        a.Add(Material("mane", "Pegasus hair", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("neck", 2).From("tail", 2).Count().Hard(0.25f).Worth(20f, 0.2f, 7f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor).Describe("Bowstrings made of it do not know the word wet."));
        a.Add(Material("hooves", "Golden hoof", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("foreleg_l").From("foreleg_r").From("hindleg_l").From("hindleg_r").Count().Hard(0.45f).Worth(18f, 0.7f, 6f, 2).Tint(Tone(0.71f, 0.56f, 0.31f)).Describe("Where it struck the rock there is a spring now."));
        Essence(a, "updraft", "Caught updraft", "ribs", 74f, "zephyr_essence", 4f, Tone(0.86f, 0.95f, 1f), "The bottle wants to be on the top shelf. It will get there by itself.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData HippogriffBody()
    {
        HarvestAnatomyData a = Beast("hippogriff", "Hippogriff", 400f, 1.8f, "cow", 2f, 1.1f, Tone(0.61f, 0.6f, 0.59f), Tone(0.49f, 0.37f, 0.24f), RedMeat, true,
            "Bow first. If it does not bow back, you have about a second.", "Hippogriff", "Hippogryph");
        Plumes(a, "Hippogriff plume", 18f, 28f, 4f, Tone(0.43f, 0.32f, 0.22f), "Broad, brown and very quiet.");
        a.Add(Material("beak", "Hippogriff beak", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "beak").From("head").Count().Hard(0.5f).Worth(26f, 0.5f, 8f, 2).Tint(Tone(0.88f, 0.65f, 0.23f)).Describe("It opens tins. It opened a knight, once."));
        a.Add(Material("talons", "Hippogriff talon", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").From("foreleg_l", 4).From("foreleg_r", 4).Count().Hard(0.45f).Worth(8f, 0.08f, 5f, 2).Tint(Tone(0.13f, 0.1f, 0.09f)));
        return a;
    }

    /// <summary>A mare without a head: there is fire where it should be, and the fire is what has to be put out.</summary>
    public static HarvestAnatomyData HeadlessMule()
    {
        HarvestAnatomyData a = Beast("headless_mule", "Headless mule", 380f, 1.6f, "cow", 1.7f, 1.1f, Tone(0.17f, 0.13f, 0.11f), Tone(1f, 0.6f, 0.18f), DarkMeat, false,
            "She runs through seven parishes before the cock crows. Take the iron out of the fire, if you can reach it, and there is only a woman, weeping.", "Headless Mule", "Mula sem Cabeca");
        a.Resist(ElementType.Fire, 0.95f);
        a.Resist(ElementType.Water, -0.5f);
        a.Resist(ElementType.Holy, -0.3f);
        Without(a, "head");
        a.Material("haunch").id = "thigh"; // no head, no cheeks: it is cut up otherwise than the beasts of its weight
        foreach (HarvestMaterial m in a.materials)
            if (m.requires != null && m.requires.Remove("haunch")) m.requires.Add("thigh");
        HarvestRegion fire = Region("fire", 0f, 0f, 0f, 0f, 0.5f).Band(0.55f, 1f, 0.84f, 1f).Weak(1.7f).React(HarvestRegionReaction.Stagger).Named("The fire").Parts("Fire", "Head");
        fire.drawShape = HarvestDrawShape.Outline;
        fire.outline = new List<Vector2> { new Vector2(0.86f, 0.82f), new Vector2(0.85f, 0.92f), new Vector2(0.9f, 0.9f), new Vector2(0.92f, 1f), new Vector2(0.95f, 0.91f), new Vector2(0.99f, 0.95f), new Vector2(0.97f, 0.82f), new Vector2(0.92f, 0.78f) };
        a.regions.Add(fire);
        Gear(a, "bit", "The iron bit", "fire", 1, 46f, 0.6f, Rust, "Red hot, and there was nothing in there to hold it. The curse goes with whoever keeps it.", tier: 3).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        Gear(a, "bridle", "Brass-studded bridle", "neck", 1, 14f, 1.4f, Tone(0.35f, 0.23f, 0.13f), "Good leather. It does not burn.", tier: 2);
        Essence(a, "flame", "Flame of the seventh parish", "fire", 64f, "ember_spirit", 3.5f, Tone(1f, 0.6f, 0.2f), "It goes out on Friday mornings and comes back on Thursday nights.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData HorseLizard()
    {
        HarvestAnatomyData a = Beast("horse_lizard", "Horse-lizard", 410f, 1.7f, "drake", 1.9f, 1.25f, Tone(0.31f, 0.52f, 0.32f), Tone(0.85f, 0.4f, 0.18f), PaleMeat, false,
            "It can be ridden, by people who do not mind being looked at sideways. Cold mornings are your chance.", "Horse-lizard", "Horselizard", "Lizard Horse");
        a.Resist(ElementType.Ice, -0.3f);
        Scaled(a, 0.35f, "back", "shoulder", "haunch", "tail", "neck");
        a.Region("belly").Weak(1.3f);
        a.Add(Material("scales", "Horse-lizard scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("back", 5).From("shoulder", 3).From("haunch", 3).Count().Hard(0.4f).Worth(4f, 0.1f, 4f, 2).Tint(a.hideColor));
        a.Add(Material("crest", "Sunset crest", HarvestMaterialKind.Hide, HarvestMethod.Trophies, "membrane").From("neck").Count().Hard(0.45f).Worth(32f, 0.5f, 8f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade | HarvestUse.Trophy).Tint(a.hairColor).Describe("It fades when it dies, unless you cut it first. Banners are made of it, for short wars."));
        a.Add(Material("tail_cut", "Horse-lizard tail", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("tail").Yield(3f, 5f, "portion").Hard(0.35f).Needs(HarvestMethods.Hide).Spoils(45f).Worth(6f, 1f, 5f, 2).Food(24f).Tint(PaleMeat).Describe("Tastes of chicken. So does everything, out there."));
        return a;
    }

    // ================================================================== mixes nobody asked for
    /// <summary>A crab's legs and claws under a turtle's shell: every leg is a part of its own.</summary>
    public static HarvestAnatomyData CrabTurtle()
    {
        HarvestAnatomyData a = GreatSpider();
        a.id = "crab_turtle";
        a.displayName = "Crab-turtle";
        a.mass = 360f;
        a.referenceHeight = 1.2f;
        a.description = "Turn it over, or go round: the shell has never lost an argument. The joints of the legs have.";
        a.mobTypes = new List<string> { "Crab-turtle", "Crabturtle", "Turtle-crab" };
        a.hideColor = Tone(0.76f, 0.33f, 0.23f);
        a.hairColor = Tone(0.37f, 0.42f, 0.29f);
        a.meatColor = Tone(0.95f, 0.8f, 0.72f);
        a.toughness = 1.4f;
        a.resistances.Clear();
        a.Resist(ElementType.Water, 0.6f);
        a.Resist(ElementType.Lightning, -0.4f);
        HarvestRegion shell = a.Region("thorax") ?? a.regions.Find(r => r.bodyParts.Contains("Thorax"));
        HarvestRegion under = a.Region("abdomen") ?? a.regions.Find(r => r.bodyParts.Contains("Abdomen"));
        shell.Armor(0.9f).Named("Shell (the carapace)").Parts("Shell", "Carapace", "Back");
        under.Armor(0.25f).Weak(1.5f).Named("Underside").Parts("Plastron", "Belly");
        string top = shell.id, belly = under.id;
        HarvestMaterial legMeat = a.Material("legs");
        a.materials.RemoveAll(m => m != legMeat);
        legMeat.requires?.Clear();
        legMeat.Worth(7f, 0.7f, 5f, 2).Food(18f).Tint(a.meatColor).Describe("Sweet, white, and there are eight of them. Bring butter.");
        legMeat.displayName = "Crab-turtle leg";
        PairOf(a, "pincer", "Pincer", "claw", Region("pincer", 0f, 0.7f, 0f, 0.6f, 0f).Armor(0.5f).Band(0.1f, 0.6f, 0.82f, 1f).Side(BodySide.Left, 0.4f).Mult(0.6f).React(HarvestRegionReaction.Stagger), new Vector2(-0.36f, 0f),
            0.58f, 0.82f, 0.68f, 0.9f, 0.7f, 1f, 0.64f, 0.95f, 0.61f, 1f, 0.56f, 0.92f);
        a.Add(Material("shell", "Crab-turtle shell", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From(top).Count().Hard(0.65f, 8).Worth(95f, 26f, 16f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trophy | HarvestUse.Trade).Tint(a.hairColor).Describe("A roof, a boat, or a very good shield for a very strong man."));
        a.Add(Material("scutes", "Ringed scute", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From(top, 9).Count().Hard(0.4f).Worth(6f, 0.4f, 4f, 2).Tint(a.hairColor).Describe("One ring for every year. Count them, if you have a year."));
        a.Add(Material("claws", "Crushing claw", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").From("pincer_l").From("pincer_r").Count().Hard(0.5f, 5).Worth(36f, 3.5f, 11f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trophy | HarvestUse.Trade).Tint(a.hideColor).Describe("It shuts with the weight of a cart."));
        a.Add(Material("claw_meat", "Claw meat", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("pincer_l").From("pincer_r").Yield(2f, 3f).Hard(0.35f).Needs("claws").Spoils(30f).Worth(12f, 0.8f, 6f, 2).Food(22f).Tint(a.meatColor));
        a.Add(Material("roe", "Crab-turtle roe", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From(belly, 3).Count().Hard(0.45f).Spoils(30f).Worth(18f, 0.2f, 7f, 3).Food(12f).Uses(HarvestUse.Food | HarvestUse.Trade).Tint(Tone(1f, 0.55f, 0.2f)).Describe("A king once paid for it by the grain."));
        a.Add(Material("pearl", "Grey pearl", HarvestMaterialKind.Other, HarvestMethod.Organs, "venom").From(belly).Count().Rare(0.35f, 8).Hard(0.3f).Worth(90f, 0.02f, 12f, 4).Uses(HarvestUse.Trade | HarvestUse.Crafting).Tint(Tone(0.8f, 0.82f, 0.86f)).Describe("It started as something that itched."));
        return a;
    }

    public static HarvestAnatomyData FrogSpider()
    {
        HarvestAnatomyData a = GreatSpider();
        a.id = "frog_spider";
        a.displayName = "Frog-spider";
        a.mass = 120f;
        a.referenceHeight = 1.1f;
        a.description = "It waits like the one and jumps like the other. Cut enough legs, and all it can do is glare.";
        a.mobTypes = new List<string> { "Frog-spider", "Frogspider", "Spider Toad" };
        a.hideColor = Tone(0.43f, 0.48f, 0.23f);
        a.hairColor = Tone(0.35f, 0.29f, 0.17f);
        a.Resist(ElementType.Water, 0.4f);
        a.Resist(ElementType.Ice, -0.3f);
        a.Add(Material("tongue", "Frog-spider tongue", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("head").Count().Hard(0.35f).Spoils(25f).Worth(14f, 0.8f, 7f, 2).Food(14f).Uses(HarvestUse.Food | HarvestUse.Crafting).Tint(Tone(0.85f, 0.44f, 0.48f)).Describe("Two metres, and sticky at the far end. Some cook it. Some catch flies with it."));
        a.Add(Material("eyes", "Golden eye", HarvestMaterialKind.Organ, HarvestMethod.Trophies, "gland").From("head", 2).Count().Hard(0.5f).Spoils(40f).TakeWithin(20f).Worth(16f, 0.1f, 7f, 2).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("vital_essence", 0.5f, 0.6f).Tint(Tone(0.91f, 0.63f, 0.12f)).Describe("The other six only see whether it is light."));
        return a;
    }

    public static HarvestAnatomyData GorillaMantis()
    {
        HarvestAnatomyData a = Gorilla();
        a.id = "gorilla_mantis";
        a.displayName = "Gorilla-mantis";
        a.mass = 215f;
        a.referenceHeight = 1.75f;
        a.description = "It prays before it eats. Stay out of the reach of the prayer.";
        a.mobTypes = new List<string> { "Gorilla-mantis", "Gorillamantis", "Mantis Ape" };
        a.hideColor = Tone(0.14f, 0.17f, 0.13f);
        a.hairColor = Tone(0.43f, 0.6f, 0.2f);
        a.toughness = 1.25f;
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Silverback", "Gorilla-mantis").Replace("Gorilla ", "Gorilla-mantis ");
        PairOf(a, "scythe", "Scythe", "scythe arm", Region("scythe", 0f, 0.4f, 0f, 0.5f, 0f).Armor(0.5f).Band(0.5f, 1f, 0.84f, 1f).Side(BodySide.Left, 0.4f).Mult(0.6f).React(HarvestRegionReaction.Stagger), new Vector2(-0.03f, 0.04f),
            0.82f, 0.62f, 0.9f, 0.7f, 0.95f, 0.92f, 0.99f, 0.9f, 0.98f, 0.6f, 0.95f, 0.72f, 0.9f, 0.6f);
        a.Add(Material("scythes", "Mantis scythe", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").From("scythe_l").From("scythe_r").Count().Hard(0.5f, 6).Worth(58f, 2.4f, 13f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trophy | HarvestUse.Trade).Tint(Tone(0.56f, 0.72f, 0.24f)).Describe("Edged on the inside. A handle is all it lacks."));
        a.Add(Material("chitin", "Green chitin", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From("foreleg_l", 2).From("foreleg_r", 2).From("back", 2).Count().Hard(0.45f).Worth(12f, 0.9f, 6f, 2).Tint(a.hairColor).Describe("Light as bark, hard as a helmet, and it matches the curtains."));
        a.Add(Material("glass_wings", "Glass wing", HarvestMaterialKind.Other, HarvestMethod.Trophies, "membrane").From("back", 2).Count().Hard(0.5f).Worth(26f, 0.1f, 8f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.81f, 0.88f, 0.69f)).Describe("They never carried it. They were never asked to."));
        return a;
    }

    /// <summary>A hedge in the shape of a beast: wood, thorns, leaves and a green heart.</summary>
    public static HarvestAnatomyData ThornBeast()
    {
        HarvestAnatomyData a = New("thorn_beast", "Thorn beast", HarvestBodyPlan.Quadruped, 460f, 1.5f, 12, 16,
            "It grew round something, and the something is gone. Fire does it no good; bare hands do you none.", "Thorn Beast", "Bramble Beast", "Briar Beast");
        a.hideColor = Tone(0.35f, 0.27f, 0.19f);
        a.hairColor = Tone(0.37f, 0.54f, 0.2f);
        a.meatColor = Tone(0.45f, 0.55f, 0.25f);
        a.toughness = 1.25f;
        a.Resist(ElementType.Fire, -0.6f);
        a.Resist(ElementType.Poison, 0.9f);
        a.Resist(ElementType.Water, 0.5f);
        a.Resist(ElementType.Earth, 0.8f);
        a.regions = QuadrupedRegions();
        foreach (HarvestRegion r in a.regions)
        {
            r.hide = r.meat = r.tendon = r.organs = 0f;
            r.bone = 1f;
            r.armor = Mathf.Max(r.armor, 0.3f);
            r.difficultSkin = false;
        }
        a.Region("ribs").Weak(1.5f).Named("Ribs (the green heart)");
        a.Add(Material("thornwood", "Thornwood", HarvestMaterialKind.Other, HarvestMethod.Bones, "longbone").From("foreleg_l").From("foreleg_r").From("hindleg_l").From("hindleg_r").From("back", 2).Count().Hard(0.45f).Worth(10f, 3f, 5f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor).Describe("Twisted, heavy, and it takes an edge like iron."));
        a.Add(Material("thorns", "Finger-long thorn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("back", 10).From("shoulder", 4).From("haunch", 4).From("tail", 2).Count().Hard(0.35f).Worth(2f, 0.02f, 3f).Tint(Tone(0.79f, 0.71f, 0.54f)).Describe("Needles, nails, arrowheads. It has thousands. You have some of them already."));
        a.Add(Material("vines", "Living bramble", HarvestMaterialKind.Tendon, HarvestMethod.Trophies, "tendon").From("neck", 2).From("belly", 2).From("haunch", 2).Count().Hard(0.35f).Worth(5f, 0.6f, 4f, 2).Uses(HarvestUse.Crafting).Tint(a.hairColor).Describe("Rope that holds on by itself."));
        a.Add(Material("roses", "Briar rose", HarvestMaterialKind.Other, HarvestMethod.Trophies, "gland").From("back", 3).From("shoulder", 2).Count().Hard(0.25f).Worth(9f, 0.03f, 5f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("vital_essence", 0.5f, 0.6f).Tint(Tone(0.7f, 0.12f, 0.23f)).Describe("They smell of somebody's garden."));
        Essence(a, "greenheart", "Green heart", "ribs", 72f, "vital_essence", 3.5f, Tone(0.56f, 0.95f, 0.35f), "Plant it, and by spring you have a hedge. Do not lose anything inside it.", tier: 4);
        return a;
    }

    // ================================================================== what walks slowly
    public static HarvestAnatomyData MountainTurtle()
    {
        HarvestAnatomyData a = GiantTurtle();
        a.id = "mountain_turtle";
        a.displayName = "Mountain turtle";
        a.mass = 9000f;
        a.referenceHeight = 3.7f;
        a.description = "There are trees on it, and a gate. Ask yourself who is hunting whom, and whether you have brought enough salt.";
        a.mobTypes = new List<string> { "Mountain Turtle", "Island Turtle", "World Turtle" };
        a.hideColor = Tone(0.5f, 0.44f, 0.33f);
        a.toughness = 1.6f;
        a.Resist(ElementType.Earth, 0.8f);
        a.Resist(ElementType.Ice, 0.3f);
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Turtle", "Mountain turtle");
        a.Material("shell").Worth(320f, 120f, 22f, 4).Describe("You will need a team of oxen, and somewhere to put a mountain.");
        a.Add(Material("ore", "Ore from the mountain", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("shell", 8).Count().Hard(0.5f).Worth(18f, 4f, 7f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.62f, 0.58f, 0.5f)).Describe("Silver in the seams. It never noticed the miners."));
        a.Add(Material("pine", "Dwarf pine", HarvestMaterialKind.Other, HarvestMethod.Trophies, "longbone").From("shell", 4).Count().Hard(0.25f).Worth(14f, 2f, 5f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.18f, 0.35f, 0.21f)).Describe("A thousand years old and as tall as your knee. Gardeners weep."));
        a.Add(Material("gate", "Red shrine gate", HarvestMaterialKind.Other, HarvestMethod.Trophies, "antler").From("shell").Count().Hard(0.4f).Worth(85f, 30f, 10f, 4).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(Tone(0.71f, 0.19f, 0.12f)).Describe("Somebody still comes to sweep it. Or used to."));
        a.Add(Material("patience", "A thousand years' patience", HarvestMaterialKind.Essence, HarvestMethod.Organs, "venom").From("plastron").Count().Hard(0.6f).Needs("plastron").TakeWithin(60f).Worth(210f, 0.1f, 24f, 5).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("vital_essence", 6f, 0.7f).Tint(Tone(0.6f, 0.9f, 0.7f)).Describe("It does not mind waiting for you to decide what to do with it."));
        return a;
    }

    // ================================================================== kings and dragons
    public static HarvestAnatomyData Basilisk()
    {
        HarvestAnatomyData a = Beast("basilisk", "Basilisk", 520f, 1.3f, "drake", 2.8f, 1.35f, Tone(0.18f, 0.43f, 0.4f), Tone(0.78f, 0.2f, 0.18f), DarkMeat, false,
            "The king of serpents, on six legs. Fight it by its shadow, by its sound, by a mirror. Not by its eyes.", "Basilisk", "Basilisk King");
        a.Resist(ElementType.Poison, 0.9f);
        a.Resist(ElementType.Ice, -0.2f);
        Scaled(a, 0.5f, "back", "shoulder", "haunch", "tail", "neck");
        a.Region("belly").Weak(1.4f).Named("Belly (soft scales)");
        HarvestRegion mid = a.Region("hindleg_l").Clone();
        mid.hide = 0f;
        mid.pelt = default;
        PairOf(a, "midleg", "Midleg", "middle leg", mid, new Vector2(-0.02f, 0.03f), 0.44f, 0.45f, 0.53f, 0.45f, 0.54f, 0.22f, 0.5f, 0.02f, 0.56f, 0f, 0.46f, 0f, 0.45f, 0.2f);
        a.Add(Material("scales", "Basilisk scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("back", 7).From("shoulder", 4).From("haunch", 4).Count().Hard(0.5f).Worth(11f, 0.2f, 6f, 3).Tint(a.hideColor).Describe("A shield faced with them has never been turned to stone. It has been everything else."));
        a.Add(Material("crown", "Basilisk crown", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "antler").From("head").Count().Hard(0.5f, 8).Worth(140f, 1.8f, 16f, 4).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(a.hairColor).Describe("Nine points. Kings have asked for it. It did not suit them."));
        a.Add(Material("eyes_gaze", "Petrifying eye", HarvestMaterialKind.Organ, HarvestMethod.Trophies, "gland").From("head", 2).Count().Hard(0.75f, 15).TakeWithin(30f).Worth(120f, 0.1f, 18f, 4).Fragile().Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 3f, 0.7f).Tint(Tone(0.91f, 1f, 0.29f)).Describe("Wrap it first. Look at it never."));
        VenomSac(a, "Basilisk venom gland", "head", 2, 70f, 5f, "A drop on a lance kills the man who holds it.");
        return a;
    }

    public static HarvestAnatomyData LandDrake()
    {
        HarvestAnatomyData a = Beast("land_drake", "Drake", 560f, 2f, "drake", 2.6f, 1.25f, Tone(0.75f, 0.54f, 0.18f), Tone(0.12f, 0.6f, 0.57f), DarkMeat, false,
            "A dragon that never got its wings and has run everything down on foot ever since. Go for the throat: the blue is bare skin.", "Land Drake", "Wingless Drake", "Fire Drake");
        a.Resist(ElementType.Fire, 0.9f);
        a.Resist(ElementType.Ice, -0.2f);
        Scaled(a, 0.45f, "back", "shoulder", "haunch", "tail", "head");
        a.Region("neck").Weak(1.7f).Named("Throat (bare skin)");
        a.Add(Material("scales", "Golden drake scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("back", 6).From("shoulder", 4).From("haunch", 4).From("tail", 3).Count().Hard(0.5f).Worth(9f, 0.2f, 5f, 2).Tint(a.hideColor));
        a.Add(Material("fin", "Drake fin", HarvestMaterialKind.Hide, HarvestMethod.Trophies, "membrane").From("back").From("tail").Count().Hard(0.45f).Worth(22f, 0.8f, 7f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor).Describe("It shows how it feels with it. It mostly felt hungry."));
        HornsOf(a, "Drake horn", 2, 26f, Tone(0.29f, 0.24f, 0.17f), "Ringed like a tree. It was older than you are.");
        Claws(a, "claws", "Drake claw", 4, 4, 11f, 0.5f);
        TeethOf(a, "Drake fang", 10, 4f, "fangs");
        Essence(a, "fire_gland", "Drake fire gland", "neck", 66f, "ember_spirit", 3f, Tone(1f, 0.5f, 0.15f), "Warm for a week. Do not pack it beside the flour.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData EarthDragon()
    {
        HarvestAnatomyData a = Beast("earth_dragon", "Earth dragon", 3800f, 3.1f, "drake", 4f, 1.6f, Tone(0.48f, 0.38f, 0.28f), Tone(0.55f, 0.52f, 0.48f), DarkMeat, false,
            "It is not sleeping under the hill. It is the hill. The crystals break; the belly is earth; everything between is stone.", "Earth Dragon", "Stone Dragon", "Rock Dragon");
        a.Resist(ElementType.Earth, 0.9f);
        a.Resist(ElementType.Lightning, 0.6f);
        a.Resist(ElementType.Fire, 0.4f);
        a.Resist(ElementType.Water, -0.2f);
        Scaled(a, 0.65f, "back", "shoulder", "haunch", "tail", "neck", "head");
        a.Region("belly").Weak(1.4f).Named("Belly (bare earth)");
        a.Add(Material("slabs", "Dragonstone slab", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("back", 8).From("shoulder", 3).From("haunch", 3).From("tail", 2).Count().Hard(0.55f).Worth(26f, 9f, 8f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor).Describe("Masons fight over it, with hammers."));
        a.Add(Material("crystals", "Amber heart-crystal", HarvestMaterialKind.Other, HarvestMethod.Trophies, "horn").From("back", 6).From("tail", 4).Count().Hard(0.5f).Worth(38f, 0.6f, 9f, 4).Uses(HarvestUse.Alchemy | HarvestUse.Crafting | HarvestUse.Trade).Alchemy("mana_essence", 1f, 0.7f).Tint(Tone(1f, 0.69f, 0.23f)).Describe("Sunlight that got lost underground."));
        HornsOf(a, "Earth dragon horn", 2, 65f, Tone(0.35f, 0.31f, 0.28f), "It ploughs with them.", 3);
        Claws(a, "claws", "Earth dragon claw", 4, 4, 26f, 0.55f);
        TeethOf(a, "Earth dragon fang", 10, 11f, "fangs");
        Essence(a, "heartstone", "Living heartstone", "ribs", 260f, "vital_essence", 6f, Tone(1f, 0.69f, 0.23f), "Lay it in a field and the field will never fail. Lay it under a house and the house will move.", tier: 5);
        return a;
    }

    /// <summary>A dragon's bones, wired together by a word.</summary>
    public static HarvestAnatomyData BoneDragon()
    {
        HarvestAnatomyData a = New("bone_dragon", "Bone dragon", HarvestBodyPlan.Quadruped, 900f, 3.2f, 10, 14,
            "There is nothing to cut and nothing to bleed. Put out the fire behind its breastbone; the rest is a shelf of bones.", "Bone Dragon", "Skeletal Dragon", "Dracolich");
        a.hideColor = Bone;
        a.hairColor = Ghostfire;
        a.meatColor = Tone(0.5f, 0.45f, 0.36f);
        a.toughness = 1.3f;
        Undying(a);
        a.Resist(ElementType.Ice, 0.9f);
        a.regions = QuadrupedRegions(true);
        foreach (HarvestRegion r in a.regions)
        {
            r.hide = r.meat = r.tendon = r.organs = 0f;
            r.bone = 1f;
            r.difficultSkin = false;
        }
        a.regions.RemoveAll(r => r.id == "shoulder" || r.id == "belly");
        a.Region("ribs").Weak(1.7f).Named("Ribs (the cold fire)");
        a.Add(Material("skull", "Dragon's skull", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("head").Count().Hard(0.5f).Worth(180f, 22f, 18f, 4).Uses(HarvestUse.Trophy | HarvestUse.Trade).Tint(Bone).Describe("It looks very well over a fireplace, and a little amused."));
        a.Add(Material("bones", "Dragonbone", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("foreleg_l").From("foreleg_r").From("hindleg_l").From("hindleg_r").From("wing_l").From("wing_r").Count().Hard(0.45f).Worth(45f, 8f, 10f, 4).Tint(Bone).Describe("Swords carved from it do not chip, and hum a little in the cold."));
        a.Add(Material("ribs", "Dragon rib", HarvestMaterialKind.Bone, HarvestMethod.Bones, "jaw").From("ribs", 8).Count().Hard(0.4f).Worth(16f, 3f, 6f, 3).Tint(Bone).Describe("The roof beams of more than one hall."));
        a.Add(Material("vertebrae", "Dragon vertebra", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("neck", 4).From("back", 5).From("tail", 6).Count().Hard(0.35f).Worth(8f, 1.5f, 5f, 2).Tint(Bone).Describe("A stool for a child, or a throne for a cat."));
        HornsOf(a, "Dragon's horn, weathered", 2, 60f, Tone(0.43f, 0.38f, 0.31f), "It still sounds, if you have the breath.", 3);
        TeethOf(a, "Dragon fang, weathered", 10, 9f, "fangs");
        Essence(a, "cold_fire", "Cold fire", "ribs", 190f, "mana_essence", 6f, Tone(0.5f, 0.85f, 1f), "The word is still in it. Do not repeat anything you hear.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData UndeadDragon()
    {
        HarvestAnatomyData a = Beast("undead_dragon", "Undead dragon", 2300f, 3f, "drake", 2.2f, 1.45f, Tone(0.37f, 0.4f, 0.32f), Tone(0.16f, 0.16f, 0.14f), Tone(0.49f, 0.18f, 0.16f), true,
            "It died on its gold and was told that it may not. The flank is open: nothing in there beats, but something burns.", "Undead Dragon", "Zombie Dragon", "Plague Dragon");
        Undying(a);
        a.Resist(ElementType.Fire, -0.2f);
        Scaled(a, 0.35f, "back", "shoulder", "haunch", "tail", "neck", "head");
        a.Region("ribs").Weak(1.6f).Named("Ribs (the open flank)");
        foreach (HarvestMaterial m in a.materials)
            if (m.IsFood && m.method == HarvestMethod.Butchering) m.Hazard();
        WingSkin(a, "Rotted wing", 26f, Tone(0.35f, 0.34f, 0.28f), "More holes than wing. Witches prefer it that way.", 2);
        a.Add(Material("scales", "Dead dragon scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("back", 6).From("shoulder", 4).From("haunch", 4).Count().Hard(0.4f).Worth(12f, 0.3f, 5f, 3).Tint(a.hideColor).Describe("They come off in your hand. That is the easy part."));
        HornsOf(a, "Blackened dragon horn", 2, 70f, Tone(0.31f, 0.29f, 0.25f), "A bell that rings for the other side.", 3);
        TeethOf(a, "Blackened dragon fang", 8, 12f, "fangs");
        a.Add(Material("ooze", "Dragon rot", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("belly", 2).Count().Hard(0.55f).Worth(44f, 0.5f, 12f, 3).Fragile().Hazard().Uses(HarvestUse.Alchemy).Alchemy("venom", 5f, 0.7f).Tint(Tone(0.6f, 0.91f, 0.29f)).Describe("It eats the bottle. Use glass, and use it quickly."));
        Essence(a, "ember", "Unquiet ember", "ribs", 170f, "mana_essence", 5f, Tone(0.66f, 1f, 0.35f), "It is waiting for an order. Do not give it one.", tier: 5);
        return a;
    }

    // ================================================================== on two legs and two wings
    /// <summary>A body on two legs with two wings: what a bird gives, in its size.</summary>
    private static HarvestAnatomyData Winged(string id, string name, float mass, float height, float worth, float tough, Color skin, Color hair, string text, params string[] types)
    {
        HarvestAnatomyData a = New(id, name, HarvestBodyPlan.Avian, mass, height, 10, 12, text, types);
        a.hideColor = skin;
        a.hairColor = hair;
        a.meatColor = RedMeat;
        a.toughness = tough;
        a.regions = AvianRegions();
        float size = Mathf.Sqrt(mass / 70f);
        a.Add(Material("breast", name + " breast", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("breast").Yield(5f * size, 9f * size).Hard(0.35f).Needs(HarvestMethods.Hide).Spoils(40f).Worth(3f * worth, 0.8f, 5f).Food(22f).Tint(RedMeat));
        a.Add(Material("drumsticks", name + " leg", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("leg_l").From("leg_r").Count().Hard(0.3f).Needs(HarvestMethods.Hide).Spoils(40f).Worth(5f * worth * size, 1.2f * size, 5f).Food(26f).Tint(RedMeat).Describe("There are two. Bring a friend."));
        a.Add(Material("wingbones", "Hollow wing bone", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("wing_l", 2).From("wing_r", 2).Count().Hard(0.5f).Worth(7f * worth, 0.4f * size, 6f, 2).Tint(Ivory).Describe("Light as reed, and strong enough to carry what it carried."));
        a.Add(Material("heart", name + " heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("breast").Count().Hard(0.5f).Spoils(20f).Worth(12f * worth, 0.4f * size, 8f, 2).Tint(Red).Alchemy("sanguine_sap", 2f, 0.6f));
        return a;
    }

    public static HarvestAnatomyData Roc()
    {
        HarvestAnatomyData a = Winged("roc", "Roc", 620f, 3.6f, 3f, 1.3f, Tone(0.43f, 0.29f, 0.16f), Tone(0.85f, 0.67f, 0.33f),
            "It feeds its young on elephants. When the sun goes out, do not look up: run for the trees.", "Roc", "Rukh", "Thunderbird");
        a.materials.Insert(0, Material("skin", "Roc down", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("breast").Yield(1f, 1f, "pelt").Hard(0.55f, 8).Spoils(120f).Worth(150f, 9f, 18f, 4).PlainHide().Tint(Tone(0.92f, 0.83f, 0.6f)).Describe("One bed of it, and no winter."));
        a.Add(Material("feathers", "Roc pinion", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("wing_l").From("wing_r").From("tail", 1, 0.6f).Yield(16f, 26f, "feather").Hard(0.5f).Worth(16f, 0.4f, 8f, 3).Tint(Tone(0.56f, 0.37f, 0.18f)).Describe("As long as a boat. People have roofed houses with them."));
        a.Add(Material("crest", "Roc crest", HarvestMaterialKind.Feathers, HarvestMethod.Trophies, "antler").From("head").Count().Hard(0.4f).Worth(95f, 0.6f, 12f, 4).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(Tone(0.79f, 0.54f, 0.2f)).Describe("Thirteen feathers. A sultan went to war for twelve."));
        a.Add(Material("talons", "Roc talon", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "talon").From("leg_l", 4).From("leg_r", 4).Count().Hard(0.5f).Worth(34f, 1.2f, 9f, 3).Tint(Tone(0.12f, 0.1f, 0.08f)).Describe("The scar on the cliff fits it."));
        a.Add(Material("beak", "Roc beak", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "beak").From("head").Count().Hard(0.5f, 6).Worth(120f, 7f, 15f, 4).Tint(Tone(0.89f, 0.64f, 0.21f)).Describe("It will do for a cradle, or for the prow of a ship."));
        Essence(a, "storm", "Folded storm", "breast", 140f, "zephyr_essence", 7f, Tone(0.8f, 0.9f, 1f), "It was carrying it somewhere.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData Cockatrice()
    {
        HarvestAnatomyData a = Winged("cockatrice", "Cockatrice", 58f, 1.6f, 2f, 1.1f, Tone(0.56f, 0.23f, 0.12f), Tone(0.94f, 0.7f, 0.23f),
            "Hatched from a cock's egg by a toad. Keep a mirror, a weasel, or a great deal of distance.", "Cockatrice", "Cockatrix");
        a.Resist(ElementType.Poison, 0.8f);
        a.Resist(ElementType.Earth, 0.5f);
        a.Region("tail").armor = 0.3f;
        a.materials.Insert(0, Material("skin", "Cockatrice skin", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("breast").Yield(1f, 1f, "pelt").Hard(0.5f, 5).Spoils(120f).Worth(46f, 2.4f, 14f, 3).PlainHide().Tint(a.hideColor).Describe("Feathers in front, scales behind, and a seam nobody made."));
        a.Add(Material("membrane", "Cockatrice wing", HarvestMaterialKind.Hide, HarvestMethod.Skinning, "membrane").From("wing_l").From("wing_r").Count().Hard(0.5f).Spoils(150f).Worth(22f, 0.6f, 8f, 2).Tint(Tone(0.29f, 0.48f, 0.34f)));
        a.Add(Material("hackles", "Golden hackle", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("neck").From("breast", 1, 0.5f).Yield(8f, 16f, "feather").Hard(0.35f).Worth(3f, 0.01f, 4f, 2).Tint(a.hairColor).Describe("Anglers will not say where they get them."));
        a.Add(Material("comb", "Cockatrice comb", HarvestMaterialKind.Other, HarvestMethod.Trophies, "antler").From("head").Count().Hard(0.35f).Worth(40f, 0.2f, 9f, 3).Uses(HarvestUse.Alchemy | HarvestUse.Trade | HarvestUse.Trophy).Alchemy("vital_essence", 1f, 0.6f).Tint(Tone(0.84f, 0.14f, 0.17f)).Describe("It is said to turn stone back. Nobody has asked the stones."));
        a.Add(Material("spurs", "Cockatrice spur", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "talon").From("leg_l").From("leg_r").Count().Hard(0.4f).Worth(12f, 0.1f, 5f, 2).Tint(Tone(0.16f, 0.13f, 0.1f)));
        a.Add(Material("eyes", "Cockatrice eye", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("head", 2).Count().Hard(0.75f, 10).TakeWithin(30f).Worth(75f, 0.03f, 16f, 4).Fragile().Hazard().Tint(Tone(1f, 0.82f, 0.12f)).Alchemy("mana_essence", 2f, 0.7f).Describe("Blindfold the eye before you blindfold yourself."));
        return a;
    }

    public static HarvestAnatomyData Wyvern()
    {
        HarvestAnatomyData a = Winged("wyvern", "Wyvern", 1500f, 2.9f, 3.2f, 1.35f, Tone(0.29f, 0.33f, 0.44f), Tone(0.43f, 0.29f, 0.47f),
            "Two legs, two wings, and a sting for whoever gets past both ends. It nests where the lightning strikes, and it is not the one who minds.", "Wyvern", "Storm Wyvern", "Wyvern Lord");
        a.Resist(ElementType.Lightning, 0.9f);
        a.Resist(ElementType.Poison, 0.6f);
        a.Resist(ElementType.Ice, -0.2f);
        foreach (string id in new[] { "head", "neck", "breast", "tail" })
            a.Region(id).armor = 0.45f;
        a.Region("belly").Weak(1.4f).Named("Belly (soft scales)");
        HarvestRegion sting = Region("stinger", 0f, 0f, 0f, 0.2f, 0.6f).Armor(0.3f).Band(0.2f, 0.6f, 0f, 0.1f).Weak(1.4f).React(HarvestRegionReaction.Stagger).Named("Stinger").Parts("Stinger", "Sting");
        sting.drawShape = HarvestDrawShape.Outline;
        sting.outline = new List<Vector2> { new Vector2(0.48f, 0.06f), new Vector2(0.45f, 0.02f), new Vector2(0.5f, 0f), new Vector2(0.55f, 0.02f), new Vector2(0.52f, 0.06f) };
        a.regions.Add(sting);
        a.materials.Insert(0, Material("hide", "Wyvern hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("breast").Yield(1f, 1f, "hide").Hard(0.65f, 14).Spoils(240f).Worth(190f, 18f, 26f, 4).PlainHide().Tint(a.hideColor).Describe("It does not conduct. Ask the last man who owned one."));
        a.Add(Material("scales", "Storm scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("breast", 8).From("neck", 4).From("tail", 5).Count().Hard(0.5f).Worth(15f, 0.3f, 6f, 3).Tint(a.hideColor).Describe("They tick in thundery weather."));
        a.Add(Material("membrane", "Wyvern wing membrane", HarvestMaterialKind.Hide, HarvestMethod.Skinning, "membrane").From("wing_l").From("wing_r").Count().Hard(0.6f, 8).Spoils(240f).Worth(70f, 5f, 14f, 3).Tint(a.hairColor).Describe("Sails. Very fast sails."));
        a.Add(Material("horns", "Wyvern horn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("head", 2).Count().Hard(0.5f, 6).Worth(48f, 2.5f, 11f, 3).Tint(Tone(0.23f, 0.21f, 0.25f)));
        a.Add(Material("fangs", "Wyvern fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 8).Count().Hard(0.5f).Worth(13f, 0.1f, 6f, 3).Tint(Ivory));
        a.Add(Material("talons", "Wyvern talon", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "talon").From("leg_l", 3).From("leg_r", 3).Count().Hard(0.5f).Worth(17f, 0.3f, 7f, 3).Tint(Tone(0.09f, 0.08f, 0.1f)));
        VenomSac(a, "Wyvern venom sac", "stinger", 2, 62f, 5f, "Clear as water. That is the trouble with it.");
        Essence(a, "spark", "Caught lightning", "breast", 130f, "mana_essence", 5f, Tone(0.55f, 0.94f, 1f), "Keep it away from your knife, your buckle and your teeth.", tier: 5);
        return a;
    }

    // ================================================================== serpents, and who is one from the waist down
    /// <summary>The trunk and arms of a man on the body of a snake: no legs, and a great deal of tail.</summary>
    private static void SerpentTail(HarvestAnatomyData a, string name, Color tint)
    {
        Without(a, "leg_l");
        Without(a, "leg_r");
        a.materials.RemoveAll(m => m.id == "adrenals" || m.id == "sweetbread"); // a narrow body: there is room for less
        HarvestRegion coil = Region("tail", 1f, 1.6f, 0.8f, 0.5f, 0.3f).Pelt(0.1f, 0.55f, 0.8f, 0.45f).Armor(0.35f).Band(0f, 0.46f).Mult(0.7f).React(HarvestRegionReaction.Slow).Named("Serpent's body").Parts("Tail");
        coil.drawShape = HarvestDrawShape.Outline;
        coil.outline = new List<Vector2> { new Vector2(0.38f, 0.44f), new Vector2(0.62f, 0.44f), new Vector2(0.64f, 0.26f), new Vector2(0.84f, 0.16f), new Vector2(1f, 0.1f), new Vector2(0.98f, 0.03f), new Vector2(0.72f, 0.02f), new Vector2(0.42f, 0.05f), new Vector2(0.34f, 0.22f) };
        a.regions.Add(coil);
        a.Add(Material("snakeskin", name + " serpent skin", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("tail", 10).Count().Hard(0.45f).Worth(5f, 0.1f, 5f, 2).Tint(tint).Describe("Three paces of it in one piece, for a very patient knife."));
        a.Add(Material("tail_meat", name + " tail", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("tail").Yield(6f, 10f, "portion").Hard(0.35f).Spoils(40f).Worth(2f, 0.6f, 4f).Food(16f).Tint(PaleMeat).Describe("It is only snake. Keep saying that."));
    }

    public static HarvestAnatomyData Naga()
    {
        HarvestAnatomyData a = Folk("naga", "Naga", 210f, 2f, "snake", 2.2f, 1.25f, Tone(0.18f, 0.48f, 0.44f), Tone(0.85f, 0.54f, 0.18f), PaleMeat,
            "It keeps the river, the temple and its temper. Do not wade in to fight it.", "Naga", "Naga Warrior", "Nagaraja");
        a.Resist(ElementType.Water, 0.6f);
        a.Resist(ElementType.Poison, 0.7f);
        a.Resist(ElementType.Ice, -0.2f);
        SerpentTail(a, "Naga", a.hideColor);
        Scaled(a, 0.25f, "chest", "belly", "arm_l", "arm_r");
        a.Add(Material("hood", "Naga hood", HarvestMaterialKind.Hide, HarvestMethod.Trophies, "membrane").From("neck").Count().Hard(0.5f).Worth(36f, 0.8f, 9f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade | HarvestUse.Trophy).Tint(a.hairColor).Describe("The two eyes on the back of it follow you as well."));
        Gear(a, "armbands", "Temple gold", "arm_l", 2, 48f, 0.5f, Tone(0.89f, 0.7f, 0.23f), "Stamped with the name of a river that is not there any more.", tier: 3).From("arm_r", 2).Uses(HarvestUse.Trade);
        Gear(a, "trident", "Trident head", "arm_r", 1, 55f, 1.8f, Tone(0.89f, 0.7f, 0.23f), "Gilt, over very good steel.", tier: 3);
        VenomSac(a, "Naga venom gland", "head", 2, 34f, 3f, "They spit when they are angry. They are angry.");
        Essence(a, "jewel", "Naga jewel", "head", 120f, "mana_essence", 3f, Tone(0.85f, 0.14f, 0.17f), "It sits in the skull and shines under water. Rivers turn to look at it.", 0.4f, 4);
        return a;
    }

    public static HarvestAnatomyData Lamia()
    {
        HarvestAnatomyData a = Folk("lamia", "Lamia", 150f, 1.9f, "snake", 2.1f, 1.05f, Tone(0.56f, 0.18f, 0.31f), Tone(0.12f, 0.08f, 0.13f), PaleMeat,
            "She sings the children to sleep, and the fathers, and then there is nobody awake. Stop your ears.", "Lamia", "Serpent Queen");
        a.Resist(ElementType.Poison, 0.8f);
        a.Resist(ElementType.Dark, 0.4f);
        a.Resist(ElementType.Holy, -0.3f);
        SerpentTail(a, "Lamia", a.hideColor);
        Gear(a, "crown", "Queen's circlet", "head", 1, 90f, 0.4f, Tone(0.9f, 0.72f, 0.29f), "She was one, once.", tier: 4).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        a.Add(Material("hair", "Lamia's hair", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("head", 2).Count().Hard(0.25f).Worth(18f, 0.1f, 6f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor).Describe("Strings for an instrument that is never out of tune, and never quite yours."));
        VenomSac(a, "Lamia venom gland", "head", 2, 30f, 2.5f, "Sweet, at first.");
        Essence(a, "lullaby", "The lullaby", "neck", 84f, "mana_essence", 3f, Tone(0.84f, 0.35f, 0.62f), "Hum it, and somebody in the next room stops crying. Do not go and look.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData Boitata()
    {
        HarvestAnatomyData a = GiantSerpent();
        a.id = "boitata";
        a.displayName = "Boitata";
        a.mass = 190f;
        a.referenceHeight = 0.6f;
        a.description = "A serpent of fire that came out of the long night with its belly full of eyes. Shut yours, stand still, and it may take you for one of its own.";
        a.mobTypes = new List<string> { "Boitata", "Fire Serpent", "Mboi Tata" };
        a.hideColor = Tone(0.16f, 0.12f, 0.11f);
        a.hairColor = Tone(1f, 0.55f, 0.15f);
        a.meatColor = Tone(0.5f, 0.2f, 0.12f);
        a.toughness = 1.3f;
        a.Resist(ElementType.Fire, 1f);
        a.Resist(ElementType.Water, -0.5f);
        a.Resist(ElementType.Ice, -0.3f);
        a.materials.RemoveAll(m => m.id == "venom_gland" || m.id == "musk_gland");
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Snakeskin", "Charred snakeskin").Replace("Snake ", "Boitata ").Replace("Serpent ", "Boitata ");
        a.Add(Material("lights", "Shining eye", HarvestMaterialKind.Other, HarvestMethod.Trophies, "gland").From("body", 12).From("tail", 4).Count().Hard(0.35f).Worth(9f, 0.02f, 4f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("ember_spirit", 0.4f, 0.6f).Tint(Tone(1f, 0.91f, 0.63f)).Describe("It ate the eyes of everything that died in the flood. They still shine. One of them blinks."));
        Essence(a, "embers", "Serpent's fire", "body", 88f, "ember_spirit", 4.5f, Tone(1f, 0.6f, 0.2f), "Herdsmen keep it against those who set fields alight. It knows them.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData ChickenSnake()
    {
        HarvestAnatomyData a = GiantSerpent();
        a.id = "chicken_snake";
        a.displayName = "Chicken-snake";
        a.mass = 24f;
        a.referenceHeight = 0.35f;
        a.description = "Crows at dawn, and then there is one hen fewer. Nobody has established which half does the thinking.";
        a.mobTypes = new List<string> { "Chicken-snake", "Chickensnake", "Snake-chicken" };
        a.hideColor = Tone(0.73f, 0.54f, 0.23f);
        a.hairColor = Tone(0.94f, 0.75f, 0.29f);
        a.materials.RemoveAll(m => m.id == "fangs" || m.id == "venom_gland");
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Snakeskin", "Chicken-snake skin").Replace("Snake ", "Chicken-snake ").Replace("Serpent ", "Chicken-snake ");
        a.Material("meat").Describe("Tastes of chicken. This time it has an excuse.");
        a.Add(Material("hackles", "Chicken-snake feather", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("neck").From("head", 1, 0.5f).Yield(10f, 18f, "feather").Hard(0.3f).Worth(1.2f, 0.01f, 3f).Tint(a.hairColor));
        a.Add(Material("comb", "Red comb", HarvestMaterialKind.Other, HarvestMethod.Trophies, "antler").From("head").Count().Hard(0.25f).Worth(6f, 0.05f, 4f).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(Tone(0.85f, 0.14f, 0.17f)));
        a.Add(Material("beak", "Chicken-snake beak", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "beak").From("head").Count().Hard(0.35f).Worth(5f, 0.03f, 4f).Tint(Tone(0.89f, 0.7f, 0.24f)));
        a.Add(Material("egg", "Leathery egg", HarvestMaterialKind.Organ, HarvestMethod.Organs, "venom").From("body").Count().Rare(0.5f, 3).Hard(0.3f).Spoils(120f).Worth(14f, 0.1f, 6f, 2).Food(14f).Uses(HarvestUse.Food | HarvestUse.Trade).Tint(Ivory).Describe("Boil it for a long time. Then look at it once more before you open it."));
        return a;
    }
}
