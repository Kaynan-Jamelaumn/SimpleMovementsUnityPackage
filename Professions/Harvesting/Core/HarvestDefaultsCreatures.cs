using System.Collections.Generic;
using UnityEngine;
using static HarvestBuild;

/// <summary>
/// The bodies of the creature collection (Characters/Mob/Creatures) that no other anatomy covers: the griffin and the
/// dragon, the giant rat, the monkey, the crocodile, the earthworm, the sand shark, and the crossbreeds. The bear, the
/// boar, the goat, the rabbit, the duck, the giant snake and the giant turtle use the anatomies of their kind; the giant
/// spider has the giant spider's, with each of its eight legs a part of its own.
///
/// Every part the creature can be hit on is a region of its own - antlers, a hood, pincers, a stinger too - so each is
/// wounded, lost and harvested by itself.
/// </summary>
public static partial class HarvestDefaults
{
    /// <summary>The creature collection's own anatomies (fresh copies; <see cref="Anatomies"/> has them too).</summary>
    public static List<HarvestAnatomyData> Creatures() => new List<HarvestAnatomyData>
    {
        Griffin(), Dragon(), GiantRat(), Monkey(), Crocodile(), Earthworm(), SandShark(),
        GoatDog(), CatMonkey(), CobraLizard(), DuckRabbit(), DragonMoose(), TurtleDuck(), Tigerdillo(), ScorpionLizard(),
        GreatSpider(),
    };

    private static readonly Color Chitin = new Color(0.3f, 0.22f, 0.16f);

    /// <summary>
    /// Two parts beside those of the body plan (antlers, horns, a hood, pincers), one on each side:
    /// <paramref name="id"/>_l and _r, hit as Left/Right<paramref name="part"/>. <paramref name="outline"/>: how the near one
    /// is drawn (x, y pairs in the plan's box, y up); the far one is drawn behind the body, a little shifted.
    /// </summary>
    private static void PairOf(HarvestAnatomyData a, string id, string part, string name, HarvestRegion like, Vector2 farShift, params float[] outline)
    {
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            HarvestRegion r = like.Clone();
            r.id = id + (left ? "_l" : "_r");
            r.displayName = (left ? "Left " : "Right ") + name;
            r.side = left ? BodySide.Left : BodySide.Right;
            r.bodyParts = new List<string> { (left ? "Left" : "Right") + part, part + "s" };
            r.drawShape = HarvestDrawShape.Outline;
            r.drawBehind = !left;
            r.outline = new List<Vector2>();
            for (int k = 0; k + 1 < outline.Length; k += 2)
                r.outline.Add(new Vector2(Mathf.Clamp01(outline[k] + (left ? 0f : farShift.x)), Mathf.Clamp01(outline[k + 1] + (left ? 0f : farShift.y))));
            a.regions.Add(r);
        }
    }

    private static void Scaled(HarvestAnatomyData a, float armor, params string[] regions)
    {
        foreach (string id in regions) a.Region(id).armor = armor;
    }

    // ================================================================== creatures of legend
    /// <summary>A griffin: an eagle before and a lion behind. Flight feathers, talons and lion's meat - and gold in its gizzard, sometimes.</summary>
    public static HarvestAnatomyData Griffin()
    {
        HarvestAnatomyData a = New("griffin", "Griffin", HarvestBodyPlan.Quadruped, 320f, 1.7f, 12, 16,
            "Eagle before, lion behind. Its wings carry the finest feathers there are; ground it before it takes them away.", "Griffin", "Gryphon");
        a.hideColor = new Color(0.72f, 0.55f, 0.34f);
        a.hairColor = new Color(0.66f, 0.46f, 0.24f);
        a.toughness = 1.15f;
        a.regions = QuadrupedRegions(true);
        a.materials.Add(Material("pelt", "Griffin pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.55f, 8).Spoils(140f)
            .Worth(85f, 9f, 20f, 3).Tannery("bear").Tint(a.hairColor).Describe("Lion's fur behind, down before: a cloak that kings quarrel over."));
        a.materials.Add(Material("feathers", "Griffin flight feather", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("wing_l").From("wing_r")
            .Yield(16f, 28f, "feather").Hard(0.45f).Worth(5f, 0.02f, 6f, 2).Tint(new Color(0.34f, 0.22f, 0.13f))
            .Describe("As long as a forearm. Arrows fletched with them hardly drop."));
        QuadrupedMeat(a, "Griffin", 22f, 2.8f);
        QuadrupedTendons(a, "Griffin", 8f);
        QuadrupedBones(a, "Griffin", 7f);
        Organs(a, "Griffin", 3f, gallValue: 25f);
        HarvestMaterial eyes = a.Material("eyes").Hard(0.7f, 8).Worth(26f, 0.03f, 10f, 3).Tint(new Color(0.95f, 0.7f, 0.15f))
            .Describe("It sees a hare from a mile up. Alchemists brew far sight from them - fresh, or not at all.");
        eyes.alchemy.Clear();
        eyes.Alchemy("zephyr_essence", 1.5f, 0.7f);
        a.materials.Add(Material("talons", "Griffin talon", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "talon").From("foreleg_l", 4).From("foreleg_r", 4).Count()
            .Hard(0.5f).Worth(14f, 0.06f, 7f, 3).Tint(new Color(0.16f, 0.14f, 0.13f)).Describe("Off the eagle's feet: hooks, knives, a warlord's necklace."));
        Claws(a, "claws", "Griffin claw", 0, 4, 6f, 0.5f);
        a.materials.Add(Material("beak", "Griffin beak", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "beak").From("head").Count().Hard(0.55f, 5)
            .Worth(45f, 0.7f, 12f, 3).Tint(new Color(0.2f, 0.2f, 0.22f)).Describe("It parts mail. Carved, it makes a helm's crest or a wicked pick."));
        a.materials.Add(Material("gizzard_gold", "Gizzard gold", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("belly").Count().Rare(0.22f, 12).Hard(0.5f)
            .Worth(120f, 0.3f, 18f, 4).Uses(HarvestUse.Trade).Tint(new Color(1f, 0.8f, 0.25f)).Describe("Nuggets it swallowed to grind its food, worn smooth. Griffins have always known where the gold is."));
        return a;
    }

    /// <summary>A dragon: winged, armoured, burning inside. Everything on it is worth a fortune - and hard to take whole.</summary>
    public static HarvestAnatomyData Dragon()
    {
        HarvestAnatomyData a = New("dragon", "Dragon", HarvestBodyPlan.Quadruped, 2600f, 3f, 10, 14,
            "The drake's great cousin. Scales turn blades; the belly does not. Cut the fire glands out before anything else, and slowly.",
            "Great Dragon", "Elder Dragon", "Red Dragon");
        a.hideColor = new Color(0.42f, 0.12f, 0.1f);
        a.hairColor = new Color(0.32f, 0.09f, 0.08f);
        a.meatColor = new Color(0.58f, 0.16f, 0.14f);
        a.toughness = 1.5f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Fire, resist = 0.95f });
        a.regions = QuadrupedRegions(true);
        Scaled(a, 0.65f, "back", "shoulder", "haunch", "tail", "neck", "head");
        Scaled(a, 0.45f, "ribs", "foreleg_l", "foreleg_r", "hindleg_l", "hindleg_r");
        a.Region("belly").armor = 0.1f;
        a.Region("belly").Weak(1.5f).Named("Belly (soft scales)");
        a.materials.Add(Material("hide", "Dragon hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "hide").Hard(0.75f, 20).Spoils(300f)
            .Worth(420f, 45f, 45f, 5).Tannery("drake").Tint(a.hideColor).Describe("Scaled, fire-proof, heavier than two men can lift. One hide, one legend."));
        a.materials.Add(Material("scales", "Dragon scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("back", 8).From("shoulder", 6).From("haunch", 6)
            .From("tail", 5).From("neck", 4).Count().Hard(0.55f).Worth(14f, 0.15f, 7f, 4).Tint(new Color(0.55f, 0.14f, 0.1f)).Describe("The size of a hand, light as bark, harder than steel."));
        a.materials.Add(Material("membrane", "Dragon wing membrane", HarvestMaterialKind.Hide, HarvestMethod.Skinning, "membrane").From("wing_l").From("wing_r").Count()
            .Hard(0.75f, 15).Spoils(220f).Worth(90f, 6f, 20f, 4).Tint(new Color(0.62f, 0.3f, 0.16f)).Describe("A sail from one wing. It does not burn and it does not tear."));
        QuadrupedMeat(a, "Dragon", 70f, 5f, 80f);
        QuadrupedTendons(a, "Dragon", 22f);
        QuadrupedBones(a, "Dragon", 24f);
        Organs(a, "Dragon", 7f, gallValue: 120f);
        HarvestMaterial heart = a.Material("heart").Hard(0.65f, 15).Spoils(60f).Worth(260f, 9f, 28f, 5).Describe("As big as a barrel, and warm for a day.");
        heart.alchemy.Clear();
        heart.Alchemy("draconic_ichor", 5f, 0.6f);
        HarvestMaterial eyes = a.Material("eyes").Hard(0.75f, 15).Worth(90f, 0.6f, 18f, 4).Tint(new Color(1f, 0.6f, 0.1f)).Describe("Slit-pupilled and still burning. Fire-seers sell their houses for one.");
        eyes.alchemy.Clear();
        eyes.Alchemy("salamander_essence", 2.5f, 0.6f);
        a.materials.Add(Material("fire_glands", "Dragon fire gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("belly", 2).Count().Hard(0.85f, 25)
            .Spoils(50f).Worth(160f, 2.5f, 26f, 5).Fragile().Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(new Color(1f, 0.42f, 0.1f)).Alchemy("ember_spirit", 5f, 0.8f)
            .Describe("Two sacs of living fire. Burst one and it burns whatever lies beside it."));
        a.materials.Add(Material("heartstone", "Dragon heartstone", HarvestMaterialKind.Essence, HarvestMethod.Organs, "gland").From("ribs").Count().Rare(0.4f, 20)
            .Hard(0.7f).Worth(480f, 0.8f, 40f, 5).Rarity(HarvestRarity.Legendary).Tint(new Color(1f, 0.25f, 0.2f)).Alchemy("wyrmblood_essence", 4f, 0.4f)
            .Describe("Grown layer on layer around an old heart. It glows when another dragon is near."));
        a.materials.Add(Material("horns", "Dragon horn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("head", 2).Count().Hard(0.6f, 10)
            .Worth(75f, 5f, 18f, 4).Tint(new Color(0.18f, 0.15f, 0.14f)).Describe("Blown, it empties a valley."));
        a.materials.Add(Material("spines", "Dragon spine", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("back", 5).From("neck", 4).From("tail", 5).Count()
            .Hard(0.45f).Worth(16f, 0.4f, 6f, 3).Tint(new Color(0.24f, 0.19f, 0.17f)).Describe("From the ridge down its back: spear heads that never dull."));
        Claws(a, "claws", "Dragon claw", 4, 4, 28f, 0.55f);
        a.materials.Add(Material("fangs", "Dragon fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 8).Count().Hard(0.6f)
            .Worth(32f, 0.4f, 10f, 4).Tint(Ivory).Describe("A dagger that only wants a hilt."));
        return a;
    }

    // ================================================================== beasts
    /// <summary>A rat the size of a hound: poor meat, a coarse pelt, a tail that earns its bounty.</summary>
    public static HarvestAnatomyData GiantRat()
    {
        HarvestAnatomyData a = New("giant_rat", "Giant rat", HarvestBodyPlan.Quadruped, 32f, 0.55f, 3, 4,
            "A sewer rat grown to the size of a hound. Little of it is worth much, but towns pay for the tail.", "Rat", "Mouse", "Rodent");
        a.hideColor = new Color(0.5f, 0.44f, 0.38f);
        a.hairColor = new Color(0.36f, 0.31f, 0.27f);
        a.regions = QuadrupedRegions();
        a.materials.Add(Material("pelt", "Rat pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.35f).Spoils(90f)
            .Worth(3f, 0.9f, 6f).Tannery("rabbit").Tint(a.hairColor).Describe("Coarse and greasy (the tannery works it like a rabbit's): cheap linings nobody asks about."));
        QuadrupedMeat(a, "Rat", 3.5f, 0.4f, 35f);
        QuadrupedTendons(a, "Rat", 0.8f);
        QuadrupedBones(a, "Rat", 0.7f);
        Organs(a, "Rat", 0.35f);
        a.materials.Add(Material("incisors", "Rat incisor", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "tooth").From("head", 4).Count().Hard(0.45f)
            .Worth(2.5f, 0.02f, 4f).Tint(new Color(0.9f, 0.68f, 0.3f)).Describe("Orange, chisel-edged, never stops growing: a carver's gouge."));
        a.materials.Add(Material("rat_tail", "Rat tail", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("tail").Count().Hard(0.25f)
            .Worth(4f, 0.2f, 4f).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(new Color(0.72f, 0.52f, 0.5f)).Describe("The ratcatcher's proof: the town pays by the tail."));
        a.materials.Add(Material("plague_gland", "Swollen gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("neck").Count().Rare(0.25f, 8).Hard(0.65f)
            .Needs(HarvestMethods.Hide).Spoils(40f).Worth(14f, 0.05f, 10f, 2).Fragile().Hazard().Uses(HarvestUse.Alchemy).Alchemy("venom", 1f, 0.6f).Tint(new Color(0.5f, 0.55f, 0.25f))
            .Describe("What it carried and never died of. Do not burst it."));
        return a;
    }

    /// <summary>A monkey: small, quick, clever hands.</summary>
    public static HarvestAnatomyData Monkey()
    {
        HarvestAnatomyData a = New("monkey", "Monkey", HarvestBodyPlan.Quadruped, 14f, 0.7f, 3, 4,
            "A quick climber with clever hands. Hedge-witches ask for the left one.", "Monkey", "Macaque", "Baboon", "Ape");
        a.hideColor = new Color(0.66f, 0.5f, 0.4f);
        a.hairColor = new Color(0.42f, 0.3f, 0.2f);
        a.regions = QuadrupedRegions();
        a.Region("foreleg_l").Named("Left arm");
        a.Region("foreleg_r").Named("Right arm");
        a.Region("hindleg_l").Named("Left leg");
        a.Region("hindleg_r").Named("Right leg");
        a.materials.Add(Material("pelt", "Monkey pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.4f).Spoils(100f)
            .Worth(7f, 0.6f, 7f).Tannery("rabbit").Tint(a.hairColor).Describe("Long, silky hair: collars, tassels, drum covers."));
        QuadrupedMeat(a, "Monkey", 2.5f, 0.6f);
        QuadrupedTendons(a, "Monkey", 1.2f);
        QuadrupedBones(a, "Monkey", 1.2f);
        Organs(a, "Monkey", 0.5f);
        a.materials.Add(Material("hands", "Monkey hand", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "paw").From("foreleg_l").From("foreleg_r").Count().Hard(0.4f)
            .Worth(9f, 0.08f, 6f, 2).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(new Color(0.45f, 0.33f, 0.28f)).Describe("Dried, it is said to grant wishes. It is not said how."));
        a.materials.Add(Material("canines", "Monkey canine", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).Count().Hard(0.5f)
            .Worth(2.5f, 0.01f, 4f).Tint(Ivory));
        a.materials.Add(Material("bezoar", "Monkey bezoar", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("belly").Count().Rare(0.1f, 14).Hard(0.5f)
            .Worth(70f, 0.05f, 15f, 3).Tint(new Color(0.42f, 0.4f, 0.24f)).Alchemy("antitoxin", 2f, 0.5f).Describe("Green-black and smooth. Physicians rate it above any other animal's."));
        return a;
    }

    /// <summary>A crocodile: a hide like armour, scutes, a jaw full of teeth, and the best meat in the tail.</summary>
    public static HarvestAnatomyData Crocodile()
    {
        HarvestAnatomyData a = New("crocodile", "Crocodile", HarvestBodyPlan.Quadruped, 420f, 0.75f, 5, 18,
            "Two rows of bone under the skin of its back, nothing at all under its belly. Turn it over.", "Crocodile", "Alligator", "Caiman", "Gharial");
        a.hideColor = new Color(0.38f, 0.42f, 0.28f);
        a.hairColor = new Color(0.26f, 0.3f, 0.2f);
        a.meatColor = new Color(0.86f, 0.72f, 0.66f);
        a.toughness = 1.25f;
        a.regions = QuadrupedRegions();
        Scaled(a, 0.6f, "back", "neck");
        Scaled(a, 0.45f, "tail", "head", "shoulder", "haunch");
        a.Region("belly").Weak(1.45f).Named("Belly (soft hide)");
        HarvestRegion tail = a.Region("tail").Mult(0.8f); // as long as the rest of it, and as thick
        tail.meat = 1.5f;
        tail.length = new Vector2(0f, 0.3f);
        a.materials.Add(Material("hide", "Crocodile hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "hide").Hard(0.6f, 8).Spoils(170f)
            .Worth(75f, 9f, 18f, 3).Tannery("snake").Tint(a.hideColor).Describe("The belly for boots and bags, the back for armour (the tannery works it like a great snakeskin)."));
        a.materials.Add(Material("scutes", "Crocodile scute", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("back", 10).From("neck", 4).From("tail", 6).Count()
            .Hard(0.45f).Worth(4f, 0.1f, 4f, 2).Tint(new Color(0.34f, 0.36f, 0.24f)).Describe("Keeled plates of bone from under the skin: sewn on leather, they turn a knife."));
        QuadrupedMeat(a, "Crocodile", 14f, 1.5f);
        a.materials.Add(Material("tail_steak", "Crocodile tail steak", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("tail").Yield(4f, 7f).Hard(0.4f)
            .Needs(HarvestMethods.Hide).Spoils(45f).Worth(4.5f, 1f, 6f, 2).Food(28f).Tint(a.meatColor).Describe("White, firm, between chicken and fish: the only cut most cooks want."));
        a.materials.Add(Material("oil", "Crocodile fat", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("belly").From("tail", 1, 0.7f).Yield(2f, 4f, "slab").Hard(0.3f)
            .Needs(HarvestMethods.Hide).Spoils(100f).Worth(3f, 0.8f, 4f).Tint(Fat).Alchemy("oil", 2.5f, 0.6f).Describe("Rubbed on aching joints, sworn by, never proven."));
        QuadrupedTendons(a, "Crocodile", 4f);
        QuadrupedBones(a, "Crocodile", 3.5f);
        Organs(a, "Crocodile", 1.6f);
        a.materials.Add(Material("teeth", "Crocodile tooth", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 16).Count().Hard(0.45f)
            .Worth(4f, 0.02f, 4f, 2).Tint(Ivory).Describe("It grows three thousand in a lifetime and misses none of them."));
        a.materials.Add(Material("musk_gland", "Crocodile musk gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("head", 2).Count().Rare(0.7f, 6).Hard(0.6f)
            .Spoils(45f).Worth(20f, 0.05f, 10f, 2).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("esters", 1.5f, 0.7f).Tint(new Color(0.6f, 0.5f, 0.22f))
            .Describe("Under the chin. Perfumers thin it a thousandfold and call it something else."));
        a.materials.Add(Material("gastroliths", "Stomach stones", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("belly").Count().Rare(0.4f, 8).Hard(0.4f)
            .Worth(16f, 0.6f, 8f, 2).Uses(HarvestUse.Trade | HarvestUse.Crafting).Tint(new Color(0.55f, 0.55f, 0.52f)).Describe("Swallowed to sink with, polished by years in the dark. Now and then one is a gem."));
        return a;
    }

    /// <summary>An earthworm as thick as a tree: no bones, five hearts, and the best soil a garden ever had.</summary>
    public static HarvestAnatomyData Earthworm()
    {
        HarvestAnatomyData a = New("giant_earthworm", "Giant earthworm", HarvestBodyPlan.Serpent, 70f, 0.35f, 5, 18,
            "No bones, no teeth, five pairs of hearts. The saddle behind its head is where to strike - and where the slime comes from.",
            "Earthworm", "Worm", "Nightcrawler");
        a.hideColor = new Color(0.8f, 0.5f, 0.46f);
        a.hairColor = new Color(0.66f, 0.38f, 0.36f);
        a.meatColor = new Color(0.78f, 0.46f, 0.42f);
        a.toughness = 0.85f;
        a.regions = SerpentRegions();
        foreach (HarvestRegion r in a.regions) r.bone = 0f;
        a.Region("head").Weak(1.4f);
        a.Region("neck").Weak(1.5f).Named("Saddle").Parts("Neck", "Saddle", "Clitellum", "Throat");
        a.materials.Add(Material("skin", "Worm skin", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("body").Yield(1f, 1f, "skin").Hard(0.45f).Spoils(70f)
            .Worth(7f, 1.2f, 8f).PlainHide().Uses(HarvestUse.Crafting).Tint(a.hideColor).Describe("Thin, stretchy and always a little damp: seals, bellows, bladders for pipes."));
        a.materials.Add(Material("meat", "Worm meat", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("body").From("tail", 1, 0.4f).Yield(4f, 7f).Hard(0.25f)
            .Needs(HarvestMethods.Hide).Spoils(25f).Worth(0.6f, 0.6f, 3f).Food(9f).Tint(a.meatColor).Describe("Food, if you are hungry enough. Better bait."));
        a.materials.Add(Material("castings", "Worm castings", HarvestMaterialKind.Other, HarvestMethod.Butchering, "fat").From("tail").From("body", 1, 0.5f).Yield(4f, 8f, "handful").Hard(0.2f)
            .Needs(HarvestMethods.Hide).Worth(1f, 0.4f, 2f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.24f, 0.17f, 0.12f)).Describe("The richest earth there is. Gardeners hoard it."));
        a.materials.Add(Material("hearts", "Worm heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("body", 5).Count().Hard(0.45f)
            .Spoils(20f).Worth(3f, 0.1f, 4f).Tint(Red).Alchemy("vital_essence", 0.6f, 0.5f).Describe("One of five that beat in turn. It goes on twitching for an hour."));
        a.materials.Add(Material("slime_gland", "Slime gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("neck", 2).Count().Hard(0.55f)
            .Spoils(60f).Worth(9f, 0.2f, 7f, 2).Fragile().Tint(new Color(0.85f, 0.75f, 0.5f)).Alchemy("kelp_gel", 2f, 0.9f).Describe("The slime that greases its tunnels: it heals grazes and stops hinges squealing."));
        a.materials.Add(Material("bristles", "Worm bristle", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").From("body", 10).Count().Hard(0.3f)
            .Worth(0.8f, 0.005f, 2f).Tint(new Color(0.55f, 0.35f, 0.2f)).Describe("The hooks it grips its tunnel with: needles and fish-hooks."));
        a.materials.Add(Material("cocoon", "Worm cocoon", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("neck").Count().Rare(0.18f, 8).Hard(0.55f)
            .Spoils(400f).Worth(35f, 0.3f, 12f, 3).Fragile().Uses(HarvestUse.Trade).Tint(new Color(0.78f, 0.66f, 0.32f)).Describe("Amber, lemon-shaped, something curled inside. Farmers bid against each other for one."));
        return a;
    }

    /// <summary>A shark that swims through sand: shagreen, teeth by the hundred, a liver full of oil.</summary>
    public static HarvestAnatomyData SandShark()
    {
        HarvestAnatomyData a = New("sand_shark", "Sand shark", HarvestBodyPlan.Fish, 380f, 1f, 5, 18,
            "It swims through dunes as if they were water and feels a footstep a mile away. The skin alone will sand a table smooth.",
            "Sand Shark", "Landshark", "Shark");
        a.hideColor = new Color(0.76f, 0.63f, 0.44f);
        a.hairColor = new Color(0.62f, 0.49f, 0.33f);
        a.meatColor = new Color(0.9f, 0.78f, 0.72f);
        a.toughness = 1.2f;
        a.regions = FishRegions();
        Scaled(a, 0.35f, "back", "tail");
        // The fin that cuts through the sand, and one on each side.
        HarvestRegion fin = a.Region("fins");
        fin.id = "fin_back";
        fin.displayName = "Back fin";
        fin.bodyParts = new List<string> { "DorsalFin", "Fins", "Fin" };
        fin.drawShape = HarvestDrawShape.Outline;
        fin.outline = new List<Vector2> { new Vector2(0.42f, 0.77f), new Vector2(0.5f, 0.96f), new Vector2(0.63f, 0.79f) };
        PairOf(a, "fin", "Fin", "side fin", Region("fin", 0f, 0f, 0.3f, 0.2f, 0f).Band(0.1f, 0.5f, 0.5f, 0.8f).Side(BodySide.Left, 0.5f).Mult(0.5f), new Vector2(-0.07f, 0.02f),
            0.74f, 0.45f, 0.62f, 0.24f, 0.67f, 0.43f);
        a.materials.Add(Material("skin", "Shagreen", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").From("belly", 1, 0.8f).Yield(1f, 1f, "skin").Hard(0.6f, 5).Spoils(200f)
            .Worth(55f, 7f, 16f, 3).Tannery("snake").Tint(a.hideColor).Describe("Skin like a rasp: sword grips that never slip, and the finest sandpaper."));
        a.materials.Add(Material("steak", "Sand shark steak", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("back").From("belly", 1, 0.5f).From("tail", 1, 0.4f).Yield(8f, 14f).Hard(0.45f)
            .Needs(HarvestMethods.Hide).Spoils(30f).Worth(2.2f, 0.9f, 5f).Food(22f).Tint(a.meatColor).Describe("Soak it, or it tastes of the desert."));
        a.materials.Add(Material("teeth", "Sand shark tooth", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "tooth").From("head", 20).Count().Hard(0.4f)
            .Worth(3f, 0.01f, 3f, 2).Tint(Ivory).Describe("Row behind row, sawed on both edges: arrowheads that need no sharpening."));
        a.materials.Add(Material("jaw", "Sand shark jaws", HarvestMaterialKind.Bone, HarvestMethod.Bones, "jaw").From("head").Count().Hard(0.6f)
            .Needs(HarvestMethods.Hide).Worth(38f, 2.5f, 12f, 3).Uses(HarvestUse.Trophy | HarvestUse.Trade).Tint(Ivory).Describe("Wide enough to stand in. Every desert inn has one over the door."));
        a.materials.Add(Material("fins", "Sand shark fin", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("fin_back", 1).From("fin_l", 1).From("fin_r", 1).From("tail").Count().Hard(0.45f)
            .Worth(18f, 1f, 7f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.58f, 0.46f, 0.32f)).Describe("The blade travellers see cutting across the dunes. Dried, it is stiff as a board."));
        a.materials.Add(Material("liver", "Sand shark liver", HarvestMaterialKind.Organ, HarvestMethod.Organs, "liver").From("belly").Count().Hard(0.5f)
            .Spoils(25f).Worth(22f, 6f, 9f, 2).Tint(Liver).Alchemy("oil", 4f, 0.8f).Describe("A quarter of its weight, and most of that lamp oil."));
        a.materials.Add(Material("heart", "Sand shark heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("belly").Count().Hard(0.5f)
            .Spoils(20f).Worth(8f, 0.6f, 6f).Tint(Red).Alchemy("sanguine_sap", 1.5f, 0.6f));
        a.materials.Add(Material("sand_sense", "Sand-sense organ", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("head", 2).Count().Rare(1f, 8).Hard(0.7f, 5)
            .Spoils(40f).Worth(32f, 0.05f, 12f, 3).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 1f, 0.6f).Tint(new Color(0.55f, 0.75f, 0.85f))
            .Describe("Jelly-filled pits in the snout that feel a heart beat through ten feet of sand."));
        a.materials.Add(Material("desert_glass", "Desert glass", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("belly").Count().Rare(0.15f, 12).Hard(0.4f)
            .Worth(65f, 0.2f, 14f, 3).Uses(HarvestUse.Trade).Tint(new Color(0.85f, 0.95f, 0.6f)).Describe("Yellow glass from where lightning struck the sand, swallowed and tumbled clear."));
        return a;
    }

    // ================================================================== crossbreeds
    /// <summary>A goat-dog: herds itself, barks at gates, eats the washing.</summary>
    public static HarvestAnatomyData GoatDog()
    {
        HarvestAnatomyData a = New("goat_dog", "Goat-dog", HarvestBodyPlan.Quadruped, 48f, 0.85f, 8, 10,
            "Horns of the one, jaws of the other. It guards the flock and is the flock.", "Goat-dog", "Goatdog");
        a.hideColor = new Color(0.72f, 0.62f, 0.5f);
        a.hairColor = new Color(0.58f, 0.44f, 0.3f);
        a.regions = QuadrupedRegions();
        PairOf(a, "horn", "Horn", "horn", Region("horn", 0f, 0f, 1f, 0f, 0f).Band(0.9f, 1f, 0.8f, 1f).Side(BodySide.Left, 0.2f).Mult(0.6f), new Vector2(-0.018f, 0.008f),
            0.875f, 0.945f, 0.855f, 0.985f, 0.81f, 0.99f, 0.77f, 0.955f, 0.805f, 0.965f, 0.845f, 0.94f);
        a.materials.Add(Material("pelt", "Goat-dog pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.4f).Spoils(115f)
            .Worth(13f, 2.5f, 10f).Tannery("deer").Tint(a.hairColor).Describe("Hair outside, down beneath (the tannery works it like a deer hide): it sheds rain and smells of both."));
        QuadrupedMeat(a, "Goat-dog", 6f, 0.9f);
        QuadrupedTendons(a, "Goat-dog", 2.2f);
        QuadrupedBones(a, "Goat-dog", 1.6f);
        Organs(a, "Goat-dog", 0.8f);
        a.Material("stomach").Worth(6f, 0.9f, 5f).Uses(HarvestUse.Food | HarvestUse.Trade).Describe("Its fourth chamber holds rennet: enough to turn a whole vat of milk to cheese.");
        a.materials.Add(Material("horns", "Goat-dog horn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("horn_l").From("horn_r").Count().Hard(0.4f)
            .Worth(7f, 0.35f, 6f).Tint(new Color(0.5f, 0.42f, 0.32f)).Describe("Ridged and curled: knife handles, and a horn to call it home with."));
        a.materials.Add(Material("fangs", "Goat-dog fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).Count().Hard(0.5f).Worth(3f, 0.02f, 4f).Tint(Ivory));
        return a;
    }

    /// <summary>A cat-monkey: nine lives and four hands.</summary>
    public static HarvestAnatomyData CatMonkey()
    {
        HarvestAnatomyData a = New("cat_monkey", "Cat-monkey", HarvestBodyPlan.Quadruped, 10f, 0.65f, 3, 4,
            "It climbs like the one, lands like the other and answers to neither.", "Cat-monkey", "Catmonkey");
        a.hideColor = new Color(0.86f, 0.76f, 0.64f);
        a.hairColor = new Color(0.88f, 0.8f, 0.68f);
        a.regions = QuadrupedRegions();
        a.Region("foreleg_l").Named("Left arm");
        a.Region("foreleg_r").Named("Right arm");
        a.Region("hindleg_l").Named("Left leg");
        a.Region("hindleg_r").Named("Right leg");
        a.materials.Add(Material("pelt", "Cat-monkey pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.45f).Spoils(100f)
            .Worth(16f, 0.5f, 9f, 2).Tannery("rabbit").Tint(a.hairColor).Describe("The softest fur in the market: collars and muffs for people who do not ask."));
        QuadrupedMeat(a, "Cat-monkey", 2f, 0.5f);
        QuadrupedTendons(a, "Cat-monkey", 1.2f);
        QuadrupedBones(a, "Cat-monkey", 1f);
        Organs(a, "Cat-monkey", 0.5f);
        a.Material("intestines").Worth(8f, 0.3f, 6f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Describe("True catgut. No fiddle sings on any other string.");
        Claws(a, "claws", "Cat-monkey claw", 5, 5, 1.5f, 0.4f);
        a.materials.Add(Material("whiskers", "Cat-monkey whisker", HarvestMaterialKind.Other, HarvestMethod.Trophies, "claw").From("head", 12).Count().Hard(0.3f)
            .Worth(1.2f, 0.001f, 2f).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("serene_essence", 0.15f, 0.8f).Tint(new Color(0.96f, 0.96f, 0.92f))
            .Describe("Stolen from a sleeping one they bring luck. These will have to do."));
        a.materials.Add(Material("purr_bone", "Purring bone", HarvestMaterialKind.Bone, HarvestMethod.Bones, "jaw").From("neck").Count().Rare(0.6f, 6).Hard(0.6f)
            .Needs(HarvestMethods.Hide).Worth(12f, 0.01f, 8f, 2).Uses(HarvestUse.Trade | HarvestUse.Crafting).Tint(Ivory).Describe("The little bone it purrs with. Hung over a bed, it brings sleep."));
        return a;
    }

    /// <summary>A cobra-lizard: a monitor's legs, a cobra's hood and spit.</summary>
    public static HarvestAnatomyData CobraLizard()
    {
        HarvestAnatomyData a = New("cobra_lizard", "Cobra-lizard", HarvestBodyPlan.Quadruped, 120f, 1f, 5, 18,
            "The hood goes up, then it spits - for the eyes. Its venom keeps, if the glands come out whole.", "Cobra-lizard", "Cobralizard");
        a.hideColor = new Color(0.52f, 0.48f, 0.26f);
        a.hairColor = new Color(0.36f, 0.34f, 0.18f);
        a.meatColor = new Color(0.84f, 0.72f, 0.66f);
        a.regions = QuadrupedRegions();
        Scaled(a, 0.3f, "back", "tail", "shoulder", "haunch");
        a.Region("belly").Weak(1.3f);
        PairOf(a, "hood", "Hood", "side of the hood", Region("hood", 0f, 0.1f, 0.2f, 0.4f, 0f).Band(0.62f, 1f, 0.74f, 0.9f).Side(BodySide.Left, 0.4f).Mult(0.8f).React(HarvestRegionReaction.Stagger), new Vector2(-0.02f, 0.006f),
            0.795f, 0.89f, 0.745f, 0.95f, 0.75f, 0.99f, 0.81f, 0.995f, 0.855f, 0.95f, 0.845f, 0.885f);
        a.materials.Add(Material("skin", "Cobra-lizard skin", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "skin").Hard(0.55f, 5).Spoils(150f)
            .Worth(34f, 4f, 14f, 2).Tannery("snake").Tint(a.hideColor).Describe("Fine-scaled and supple (the tannery works it like snakeskin): scabbards, gloves, light armour."));
        a.materials.Add(Material("hood_sail", "Hood sail", HarvestMaterialKind.Hide, HarvestMethod.Skinning, "membrane").From("hood_l").From("hood_r").Count().Hard(0.6f, 5).Spoils(150f)
            .Worth(26f, 0.4f, 12f, 3).Tint(new Color(0.7f, 0.42f, 0.2f)).Describe("Half of the eye-marked hood: fans, masks, banners that seem to watch."));
        a.materials.Add(Material("venom_gland", "Spitting gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("head", 2).Count().Hard(0.7f, 8)
            .Spoils(35f).Worth(34f, 0.08f, 13f, 3).Fragile().Hazard().Tint(Venom).Alchemy("venom", 3f, 0.8f).Describe("It hits an eye at four paces. Keep it corked."));
        a.materials.Add(Material("fangs", "Cobra-lizard fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 2).Count().Hard(0.55f)
            .Worth(12f, 0.03f, 6f, 2).Tint(Ivory).Describe("The hole points forward: it is a nozzle, not a needle."));
        QuadrupedMeat(a, "Cobra-lizard", 9f, 1.2f);
        QuadrupedTendons(a, "Cobra-lizard", 3f);
        QuadrupedBones(a, "Cobra-lizard", 2.4f);
        Organs(a, "Cobra-lizard", 1.2f);
        Claws(a, "claws", "Cobra-lizard claw", 5, 5, 2.5f, 0.45f);
        return a;
    }

    /// <summary>A duck-rabbit: which of the two it is depends on who is looking.</summary>
    public static HarvestAnatomyData DuckRabbit()
    {
        HarvestAnatomyData a = New("duck_rabbit", "Duck-rabbit", HarvestBodyPlan.Quadruped, 3.5f, 0.35f, 3, 4,
            "Look once and it is a rabbit, look again and it is a duck. It hops, it swims, and it quacks when it is afraid.", "Duck-rabbit", "Duckrabbit");
        a.hideColor = new Color(0.78f, 0.68f, 0.55f);
        a.hairColor = new Color(0.72f, 0.6f, 0.44f);
        a.regions = QuadrupedRegions(true);
        a.materials.Add(Material("pelt", "Duck-rabbit pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.4f).Spoils(100f)
            .Worth(6f, 0.25f, 6f).Tannery("rabbit").Tint(a.hairColor).Describe("Rabbit fur that water runs off: the warmest dry mittens there are."));
        a.materials.Add(Material("feathers", "Duck-rabbit feathers", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("wing_l").From("wing_r").Yield(4f, 8f, "feather")
            .Hard(0.35f).Worth(0.6f, 0.005f, 3f).Tint(new Color(0.55f, 0.4f, 0.25f)).Describe("Short, useless for flying, excellent for pillows."));
        a.materials.Add(Material("saddle", "Duck-rabbit saddle", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("back").From("ribs", 1, 0.5f).Yield(1f, 2f).Hard(0.3f)
            .Needs(HarvestMethods.Hide).Spoils(42f).Worth(2.4f, 0.4f, 4f).Food(16f).Tint(Meat).Describe("Tastes of one or the other. Cooks have come to blows."));
        a.materials.Add(Material("legs", "Duck-rabbit legs", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("haunch").From("hindleg_l", 1, 0.5f).From("hindleg_r", 1, 0.5f).Yield(1f, 2f).Hard(0.3f)
            .Needs(HarvestMethods.Hide).Spoils(42f).Worth(1.4f, 0.3f, 3f).Food(12f).Tint(Meat));
        a.materials.Add(Material("liver", "Duck-rabbit liver", HarvestMaterialKind.Organ, HarvestMethod.Organs, "liver").From("belly").Count().Hard(0.45f)
            .Spoils(15f).Worth(2f, 0.05f, 3f).Food(7f).Tint(Liver).Describe("Rich as a goose's."));
        a.materials.Add(Material("bill", "Duck-rabbit bill", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "beak").From("head").Count().Hard(0.4f)
            .Worth(4f, 0.03f, 4f).Tint(new Color(0.92f, 0.62f, 0.2f)).Describe("Proof, for the people at home."));
        a.materials.Add(Material("foot", "Duck-rabbit's foot", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "paw").From("hindleg_l").From("hindleg_r").Count().Hard(0.3f)
            .Worth(7f, 0.04f, 4f, 2).Tint(new Color(0.88f, 0.55f, 0.2f)).Describe("Webbed and furred: twice the luck, or none at all."));
        a.materials.Add(Material("egg", "Duck-rabbit egg", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("belly").Count().Rare(0.25f, 4).Hard(0.5f)
            .Spoils(200f).Worth(18f, 0.08f, 8f, 2).Fragile().Food(12f).Uses(HarvestUse.Food | HarvestUse.Trade).Tint(new Color(0.75f, 0.88f, 0.92f)).Describe("Painted ones turn up in gardens every spring. Nobody admits to painting them."));
        return a;
    }

    /// <summary>A dragon-moose: a bull moose in dragon's scales. Its antlers break off, one at a time.</summary>
    public static HarvestAnatomyData DragonMoose()
    {
        HarvestAnatomyData a = New("dragon_moose", "Dragon-moose", HarvestBodyPlan.Quadruped, 950f, 2.1f, 10, 14,
            "A bull moose under dragon's scales. The antlers are a wall when it charges; break them first, and take them after.", "Dragon-moose", "Dragonmoose");
        a.hideColor = new Color(0.3f, 0.26f, 0.2f);
        a.hairColor = new Color(0.24f, 0.18f, 0.14f);
        a.meatColor = new Color(0.56f, 0.18f, 0.15f);
        a.toughness = 1.3f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Fire, resist = 0.6f });
        a.regions = QuadrupedRegions();
        Scaled(a, 0.5f, "back", "neck", "shoulder", "haunch", "tail");
        PairOf(a, "antler", "Antler", "antler", Region("antler", 0f, 0f, 1f, 0f, 0f).Armor(0.3f).Band(0.94f, 1f, 0.76f, 1f).Side(BodySide.Left, 0.3f).Mult(0.5f).React(HarvestRegionReaction.Stagger), new Vector2(-0.03f, 0.004f),
            0.878f, 0.945f, 0.85f, 0.975f, 0.80f, 0.968f, 0.755f, 0.945f, 0.73f, 0.965f, 0.76f, 0.985f, 0.80f, 0.995f, 0.86f, 0.995f, 0.895f, 0.965f);
        a.materials.Add(Material("hide", "Dragon-moose hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "hide").Hard(0.65f, 12).Spoils(220f)
            .Worth(130f, 22f, 26f, 4).Tannery("drake").Tint(a.hideColor).Describe("Hair above, scales beneath (the tannery works it like a drake's): warm and nearly blade-proof."));
        a.materials.Add(Material("scales", "Dragon-moose scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("back", 5).From("neck", 4).From("shoulder", 4).Count().Hard(0.5f)
            .Worth(6f, 0.08f, 5f, 3).Tint(new Color(0.36f, 0.3f, 0.2f)).Describe("Small, dark, ridged down the middle."));
        a.materials.Add(Material("antlers", "Dragon-moose antler", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "antler").From("antler_l").From("antler_r").Count().Hard(0.5f)
            .Worth(80f, 11f, 16f, 4).Uses(HarvestUse.Crafting | HarvestUse.Trophy | HarvestUse.Trade).Tint(new Color(0.55f, 0.44f, 0.3f)).Describe("A palm as broad as a door, warm to the touch. Bows, thrones, chandeliers."));
        QuadrupedMeat(a, "Dragon-moose", 50f, 2.4f, 60f);
        QuadrupedTendons(a, "Dragon-moose", 9f);
        QuadrupedBones(a, "Dragon-moose", 7f);
        Organs(a, "Dragon-moose", 3.4f, gallValue: 45f);
        a.materials.Add(Hooves());
        a.materials.Add(Material("spines", "Dragon-moose spine", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("back", 5).From("tail", 3).Count().Hard(0.45f)
            .Worth(9f, 0.2f, 5f, 2).Tint(new Color(0.22f, 0.18f, 0.16f)));
        a.materials.Add(Material("ember_gland", "Ember gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("belly").Count().Rare(0.6f, 10).Hard(0.75f, 10)
            .Spoils(45f).Worth(60f, 0.6f, 16f, 4).Fragile().Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("ember_spirit", 2f, 0.8f).Tint(new Color(0.95f, 0.45f, 0.15f))
            .Describe("What makes its breath smoke in winter. Never enough for a flame - quite enough for a burn."));
        return a;
    }

    /// <summary>A turtle-duck: feathers in front, a shell behind.</summary>
    public static HarvestAnatomyData TurtleDuck()
    {
        HarvestAnatomyData a = New("turtle_duck", "Turtle-duck", HarvestBodyPlan.Shelled, 4.5f, 0.35f, 8, 8,
            "It sits out a fox in its shell and paddles off when the fox is bored.", "Turtle-duck", "Turtleduck");
        a.hideColor = new Color(0.86f, 0.76f, 0.6f);
        a.hairColor = new Color(0.36f, 0.42f, 0.28f);
        a.meatColor = new Color(0.66f, 0.3f, 0.26f);
        a.regions = ShelledRegions();
        a.materials.Add(Material("feathers", "Turtle-duck feathers", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("neck").From("head", 1, 0.5f).From("tail", 1, 0.5f)
            .Yield(6f, 11f, "feather").Hard(0.35f).Worth(0.5f, 0.004f, 2f).Tint(new Color(0.3f, 0.45f, 0.32f)).Describe("Off the neck and tail, green as pond weed."));
        a.materials.Add(Material("shell", "Turtle-duck shell", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From("shell").Count().Hard(0.5f)
            .Worth(18f, 0.6f, 9f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trophy | HarvestUse.Trade).Tint(new Color(0.42f, 0.36f, 0.22f)).Describe("A bowl, a helmet for a child, the sound-box of a lyre."));
        a.materials.Add(Material("scutes", "Turtle-duck scute", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("shell", 13).Count().Hard(0.35f)
            .Worth(0.8f, 0.005f, 2f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.5f, 0.4f, 0.22f)).Describe("Buttons and inlay."));
        a.materials.Add(Material("plastron", "Small plastron", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From("plastron").Count().Hard(0.45f)
            .Worth(4f, 0.2f, 4f).Uses(HarvestUse.Crafting).Tint(new Color(0.85f, 0.76f, 0.52f)).Describe("The belly shell. Off it comes before anything inside."));
        a.materials.Add(Material("meat", "Turtle-duck meat", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("plastron").From("hindleg_l", 1, 0.2f).From("hindleg_r", 1, 0.2f)
            .Yield(1f, 2f).Hard(0.35f).Needs("plastron").Spoils(40f).Worth(2.6f, 0.4f, 4f).Food(17f).Tint(a.meatColor).Describe("Soup, inevitably."));
        a.materials.Add(Material("fat", "Turtle-duck fat", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("plastron").Yield(1f, 1f, "portion").Hard(0.3f)
            .Needs("plastron").Spoils(90f).Worth(1.5f, 0.2f, 2f).Food(9f).Tint(Fat).Alchemy("oil", 0.8f, 0.6f));
        a.materials.Add(Material("heart", "Turtle-duck heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("plastron").Count().Hard(0.45f)
            .Needs("plastron").Spoils(22f).Worth(1.5f, 0.03f, 3f).Food(4f).Tint(Red));
        a.materials.Add(Material("liver", "Turtle-duck liver", HarvestMaterialKind.Organ, HarvestMethod.Organs, "liver").From("plastron").Count().Hard(0.45f)
            .Needs("plastron").Spoils(16f).Worth(2f, 0.05f, 3f).Food(7f).Tint(Liver));
        a.materials.Add(Material("eggs", "Turtle-duck egg", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("plastron", 3).Count().Rare(0.35f, 4).Hard(0.5f)
            .Needs("plastron").Spoils(160f).Worth(4f, 0.06f, 4f).Fragile().Food(9f).Uses(HarvestUse.Food | HarvestUse.Trade).Tint(new Color(0.9f, 0.95f, 0.86f)).Describe("Leathery outside, a duckling's down inside if you are late."));
        a.materials.Add(Material("bill", "Turtle-duck bill", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "beak").From("head").Count().Hard(0.4f)
            .Worth(2f, 0.02f, 3f).Tint(new Color(0.88f, 0.6f, 0.22f)));
        return a;
    }

    /// <summary>A tigerdillo: a tiger that shuts like a door.</summary>
    public static HarvestAnatomyData Tigerdillo()
    {
        HarvestAnatomyData a = New("tigerdillo", "Tigerdillo", HarvestBodyPlan.Quadruped, 190f, 1f, 8, 11,
            "A tiger under an armadillo's bands. Blades skate off the back; get under it - where the claws are.", "Tigerdillo");
        a.hideColor = new Color(0.82f, 0.52f, 0.22f);
        a.hairColor = new Color(0.8f, 0.46f, 0.16f);
        a.toughness = 1.3f;
        a.regions = QuadrupedRegions();
        Scaled(a, 0.8f, "back");
        Scaled(a, 0.65f, "shoulder", "haunch");
        Scaled(a, 0.4f, "tail", "head");
        a.Region("back").Defense(6f).Named("Back (banded armour)");
        a.Region("belly").Weak(1.5f);
        a.materials.Add(Material("pelt", "Tigerdillo pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.6f, 8).Spoils(130f)
            .Worth(60f, 6f, 18f, 3).Tannery("wolf").Tint(a.hairColor).Describe("Tiger's stripes up to where the plates begin (the tannery works it like a wolf's)."));
        a.materials.Add(Material("bands", "Tigerdillo band", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From("back", 7).From("shoulder", 2).From("haunch", 2).Count().Hard(0.55f)
            .Worth(16f, 0.9f, 7f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.5f, 0.34f, 0.2f)).Describe("Hinged plates that slide over each other: the best articulated armour was not made by a smith."));
        QuadrupedMeat(a, "Tigerdillo", 16f, 2f);
        QuadrupedTendons(a, "Tigerdillo", 5f);
        QuadrupedBones(a, "Tigerdillo", 4f);
        Organs(a, "Tigerdillo", 2f, gallValue: 22f);
        Claws(a, "claws", "Tigerdillo claw", 5, 5, 7f, 0.5f);
        a.materials.Add(Material("fangs", "Tigerdillo fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).Count().Hard(0.55f)
            .Worth(11f, 0.05f, 6f, 2).Tint(Ivory).Describe("As long as a finger."));
        return a;
    }

    /// <summary>
    /// The giant spider of the collection: everything the <see cref="GiantSpider"/> gives, but each of its eight legs is hit, cut
    /// off and harvested by itself. Only what names it by id uses it: other spiders keep the anatomy they have.
    /// </summary>
    public static HarvestAnatomyData GreatSpider()
    {
        HarvestAnatomyData a = GiantSpider();
        a.id = "great_spider";
        a.mobTypes.Clear();
        a.regions.RemoveAll(r => r.id.StartsWith("legs_", System.StringComparison.Ordinal));
        HarvestMaterial meat = a.Material("legs");
        meat.sources.Clear();
        string[] which = { "front", "second", "third", "hind" };
        float[] nose = { 1f, 0.78f, 0.62f, 0.46f }, tail = { 0.72f, 0.56f, 0.4f, 0.2f };
        for (int i = 0; i < 4; i++)
            foreach (BodySide side in new[] { BodySide.Left, BodySide.Right })
            {
                bool left = side == BodySide.Left;
                string s = left ? "Left" : "Right";
                HarvestRegion leg = Region($"leg{i + 1}_{(left ? "l" : "r")}", 0f, 0.2f, 0f, 0.6f, 0f).Armor(0.3f).Band(0f, 0.55f, tail[i], nose[i]).Side(side, 0.5f).Mult(0.6f)
                    .React(HarvestRegionReaction.Slow).Parts($"{s}Leg{i + 1}", s + "Legs", "Legs").Named($"{s} {which[i]} leg");
                // Drawn like the legs of every arthropod in the harvest window: out, up to the knee, down to the claw.
                float y = 0.73f - i * 0.045f, reach = i == 1 || i == 2 ? 0.35f : 0.3f, up = i < 2 ? 0.12f : -0.1f;
                Vector2 hip = new Vector2(0.6f, y), knee = new Vector2(0.6f + reach * 0.55f, y + 0.08f + up * 0.3f), claw = new Vector2(0.6f + reach, y - 0.16f + up);
                Vector2 wide = new Vector2(0f, 0.018f);
                leg.drawShape = HarvestDrawShape.Outline;
                leg.drawBehind = true;
                leg.outline = new List<Vector2> { hip + wide, knee + wide * 1.3f, claw, knee - wide * 1.3f, hip - wide };
                if (!left)
                    for (int k = 0; k < leg.outline.Count; k++) leg.outline[k] = new Vector2(1f - leg.outline[k].x, leg.outline[k].y);
                a.regions.Add(leg);
                meat.sources.Add(new HarvestSource(leg.id));
            }
        return a;
    }

    /// <summary>A scorpion-lizard: pincers before, a stinger over its back.</summary>
    public static HarvestAnatomyData ScorpionLizard()
    {
        HarvestAnatomyData a = New("scorpion_lizard", "Scorpion-lizard", HarvestBodyPlan.Quadruped, 280f, 1.1f, 5, 18,
            "Pincers to hold, a stinger to finish. Cut the sting off and it is only a very angry lizard.", "Scorpion-lizard", "Scorpionlizard");
        a.hideColor = new Color(0.4f, 0.24f, 0.16f);
        a.hairColor = new Color(0.28f, 0.17f, 0.12f);
        a.meatColor = new Color(0.84f, 0.7f, 0.62f);
        a.toughness = 1.25f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Poison, resist = 0.8f });
        a.regions = QuadrupedRegions();
        Scaled(a, 0.55f, "back", "shoulder", "haunch", "tail");
        a.Region("belly").Weak(1.4f);
        PairOf(a, "pincer", "Pincer", "pincer", Region("pincer", 0f, 0.7f, 0f, 0.6f, 0f).Armor(0.5f).Band(0.1f, 0.6f, 0.82f, 1f).Side(BodySide.Left, 0.4f).Mult(0.6f).React(HarvestRegionReaction.Stagger), new Vector2(-0.015f, 0.05f),
            0.80f, 0.55f, 0.88f, 0.60f, 0.95f, 0.66f, 1f, 0.60f, 0.94f, 0.56f, 0.99f, 0.50f, 0.92f, 0.46f, 0.82f, 0.48f);
        HarvestRegion sting = Region("stinger", 0f, 0f, 0f, 0.2f, 0.6f).Armor(0.3f).Band(0.85f, 1f, 0f, 0.35f).Weak(1.5f).React(HarvestRegionReaction.Stagger).Named("Stinger").Parts("Stinger", "Sting", "Telson");
        sting.drawShape = HarvestDrawShape.Outline;
        sting.outline = new List<Vector2> { new Vector2(0.03f, 0.79f), new Vector2(0.04f, 0.9f), new Vector2(0.1f, 0.98f), new Vector2(0.19f, 0.97f), new Vector2(0.12f, 0.93f), new Vector2(0.08f, 0.86f), new Vector2(0.07f, 0.79f) };
        a.regions.Add(sting);
        a.materials.Add(Material("hide", "Scorpion-lizard hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "hide").Hard(0.6f, 8).Spoils(180f)
            .Worth(58f, 8f, 17f, 3).Tannery("snake").Tint(a.hideColor).Describe("Pebbled hide from between the plates (the tannery works it like snakeskin)."));
        a.materials.Add(Material("plates", "Scorpion-lizard plate", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From("back", 6).From("shoulder", 2).From("tail", 5).Count().Hard(0.5f)
            .Worth(9f, 0.4f, 6f, 2).Tint(Chitin).Describe("Shell, not scale: it glows faintly under the moon."));
        a.materials.Add(Material("pincers", "Crushing pincer", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").From("pincer_l").From("pincer_r").Count().Hard(0.5f, 5)
            .Worth(34f, 3f, 12f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trophy | HarvestUse.Trade).Tint(new Color(0.36f, 0.2f, 0.12f)).Describe("It still closes when you press the cord inside. Shears, clamps, a gauntlet."));
        a.materials.Add(Material("pincer_meat", "Pincer meat", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("pincer_l").From("pincer_r").Yield(1f, 2f).Hard(0.4f)
            .Needs("pincers").Spoils(30f).Worth(9f, 0.6f, 6f, 2).Food(20f).Tint(new Color(0.95f, 0.8f, 0.72f)).Describe("Sweet as lobster, once the shell is off."));
        a.materials.Add(Material("sting", "Scorpion-lizard sting", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("stinger").Count().Hard(0.6f, 5)
            .Worth(42f, 0.4f, 12f, 3).Tint(new Color(0.14f, 0.1f, 0.09f)).Describe("Black, curved, hollow: a stiletto that loads itself."));
        a.materials.Add(Material("venom_sac", "Sting venom sac", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("stinger", 2).Count().Hard(0.75f, 10)
            .Spoils(35f).Worth(48f, 0.15f, 16f, 3).Fragile().Hazard().Tint(Venom).Alchemy("venom", 4f, 0.8f).Describe("Two sacs behind the sting. One mistake is one too many."));
        QuadrupedMeat(a, "Scorpion-lizard", 14f, 1.3f);
        QuadrupedTendons(a, "Scorpion-lizard", 4f);
        QuadrupedBones(a, "Scorpion-lizard", 3f);
        Organs(a, "Scorpion-lizard", 1.5f);
        return a;
    }
}
