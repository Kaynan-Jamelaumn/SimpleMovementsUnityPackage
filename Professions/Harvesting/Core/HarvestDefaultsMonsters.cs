using System.Collections.Generic;
using UnityEngine;
using static HarvestBuild;

/// <summary>
/// The bodies of the monsters in the creature collection (Characters/Mob/Creatures): the undead, the goblin, the golem, the
/// treeman, the mushroom folk, the lizardman and the mimic, and the beasts that came after them. The troll has the troll's.
///
/// What walks on two legs has arms and legs of its own to lose; what carries a shield is hit on the shield first; what was
/// never alive (bones, stone, wood, a chest) has no hide and no meat, but is taken apart all the same.
/// </summary>
public static partial class HarvestDefaults
{
    /// <summary>The anatomies of the collection's monsters (fresh copies; <see cref="Anatomies"/> has them too).</summary>
    public static List<HarvestAnatomyData> Monsters() => new List<HarvestAnatomyData>
    {
        Skeleton(), ArmedSkeleton(), TwinSkeleton(), Dullahan(), Goblin(), Golem(), Treeman(), MushroomFolk(), Lizardman(), Mimic(),
        TigerSeal(), Deinosuchus(), Argentavis(), Sabertooth(), Mammoth(), SaberToothedSquirrel(), CrowGoat(), BatRat(),
    };

    private static readonly Color Bone = new Color(0.87f, 0.82f, 0.68f), Rust = new Color(0.47f, 0.33f, 0.24f), Ghostfire = new Color(0.4f, 0.9f, 0.85f),
        Stone = new Color(0.52f, 0.51f, 0.48f), Bark = new Color(0.42f, 0.32f, 0.22f), Leaf = new Color(0.45f, 0.58f, 0.22f);

    /// <summary>A body on two legs that nobody can skin or butcher: bare bone, stone or wood under every part.</summary>
    private static List<HarvestRegion> LifelessBiped(float armor, float neckWeak = 1.5f)
    {
        List<HarvestRegion> l = BipedRegions();
        foreach (HarvestRegion r in l)
        {
            r.hide = 0f;
            r.meat = 0f;
            r.tendon = 0f;
            r.organs = 0f;
            r.bone = 1f;
            r.difficultSkin = false;
            r.armor = armor;
            if (r.id == "neck") r.Weak(neckWeak);
        }
        return l;
    }

    /// <summary>The shield on its left arm: it takes the blow and lets little through.</summary>
    private static void Shield(HarvestAnatomyData a, string name, float armor = 0.85f)
    {
        HarvestRegion r = Region("shield", 0f, 0f, 0f, 0f, 0f).Armor(armor).Band(0.3f, 0.78f).Side(BodySide.Left, 0.8f).Mult(0.15f).Named("Shield").Parts("Shield");
        r.drawShape = HarvestDrawShape.Outline;
        r.outline = new List<Vector2>
        {
            new Vector2(0.70f, 0.70f), new Vector2(0.86f, 0.72f), new Vector2(0.98f, 0.68f), new Vector2(0.97f, 0.48f), new Vector2(0.86f, 0.34f), new Vector2(0.73f, 0.46f),
        };
        a.regions.Add(r);
        a.materials.Add(Material("shield", name, HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("shield").Count().Hard(0.25f)
            .Worth(9f, 3.5f, 5f).Uses(HarvestUse.Trade | HarvestUse.Crafting).Tint(new Color(0.45f, 0.32f, 0.2f)).Describe("Prise the dead fingers off it. The boards are sound; the owner was not."));
    }

    // ================================================================== the undead
    private static HarvestAnatomyData Bones(string id, string name, string description, params string[] types)
    {
        HarvestAnatomyData a = New(id, name, HarvestBodyPlan.Biped, 14f, 1.75f, 12, 16, description, types);
        a.hideColor = Bone;
        a.hairColor = new Color(0.6f, 0.54f, 0.42f);
        a.meatColor = new Color(0.5f, 0.45f, 0.36f);
        a.toughness = 0.9f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Poison, resist = 1f });
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Dark, resist = 0.5f });
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Holy, resist = -0.5f });
        a.regions = LifelessBiped(0.05f);
        a.materials.Add(Material("skull", "Old skull", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("head").Count().Hard(0.35f)
            .Worth(6f, 0.9f, 6f).Tint(Bone).Describe("It has stopped grinning. Necromancers pay, priests pay more to have it back in the ground."));
        a.materials.Add(Material("ribs", "Weathered rib", HarvestMaterialKind.Bone, HarvestMethod.Bones, "jaw").From("chest", 6).Count().Hard(0.25f)
            .Worth(0.8f, 0.12f, 2f).Tint(Bone).Describe("Dry, light and hard: needles, combs, arrowheads."));
        a.materials.Add(Material("longbones", "Weathered long bone", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("arm_l").From("arm_r").From("leg_l", 2).From("leg_r", 2)
            .Count().Hard(0.3f).Worth(2f, 0.5f, 3f).Tint(Bone).Describe("Boiled clean by a hundred years of rain. Ground, it makes bone meal; carved, a flute."));
        a.materials.Add(Material("knucklebones", "Knucklebones", HarvestMaterialKind.Bone, HarvestMethod.Bones, "jaw").From("arm_l", 2).From("arm_r", 2).Count().Hard(0.2f)
            .Worth(1.5f, 0.02f, 2f).Uses(HarvestUse.Trade | HarvestUse.Crafting).Tint(Bone).Describe("Soldiers play dice with them and pretend they are sheep's."));
        a.materials.Add(Material("grave_dust", "Grave dust", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("chest", 2).Count().Rare(0.6f, 3).Hard(0.35f)
            .Worth(4f, 0.05f, 5f, 2).Uses(HarvestUse.Alchemy).Tint(new Color(0.45f, 0.43f, 0.4f)).Describe("What was left between the ribs. Do not breathe in."));
        return a;
    }

    private static void Ember(HarvestAnatomyData a, float value, string name = "Soul ember", string region = "head", float chance = 0.35f) =>
        a.materials.Add(Material("soul_ember", name, HarvestMaterialKind.Essence, HarvestMethod.Organs, "gland").From(region).Count().Rare(chance, 10).Hard(0.65f)
            .TakeWithin(20f).Worth(value, 0.02f, 14f, 3).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 1.2f, 0.6f).Tint(Ghostfire)
            .Describe("The light that looked out of its eyes. Catch it before it remembers where it was going."));

    /// <summary>A skeleton: bones that will not lie down. Nothing on it to skin or to eat.</summary>
    public static HarvestAnatomyData Skeleton()
    {
        HarvestAnatomyData a = Bones("skeleton", "Skeleton", "Bones that will not lie down. Blades slip between them; anything heavy does not. Take a leg and it comes on its hands.",
            "Skeleton", "Skeletal", "Skeleton Mage", "Skeleton Spearman", "Giant Skeleton", "Undead", "Bones");
        Ember(a, 24f);
        return a;
    }

    /// <summary>A skeleton that kept its arms: the shield is hit first, the iron is rusted and still iron.</summary>
    public static HarvestAnatomyData ArmedSkeleton()
    {
        HarvestAnatomyData a = Bones("armed_skeleton", "Armed skeleton", "It died in its harness and gets up in it. Go round the shield, or take the arm that holds it.",
            "Skeleton Swordsman", "Skeleton Tank", "Knight Skeleton", "Skeleton Warrior", "Skeleton Knight");
        a.toughness = 1.05f;
        Scaled(a, 0.3f, "chest", "pelvis", "head");
        Shield(a, "Dead man's shield");
        a.materials.Add(Material("scrap", "Grave iron", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("chest", 2).From("arm_r").From("leg_l").From("leg_r").Count().Hard(0.3f)
            .Worth(3.5f, 1.2f, 3f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Rust).Describe("Plate and mail gone brown. A smith melts it, looks at it, and does not ask."));
        Ember(a, 28f);
        return a;
    }

    /// <summary>Two skulls on one spine: each can be knocked off by itself, and the other fights on.</summary>
    public static HarvestAnatomyData TwinSkeleton()
    {
        HarvestAnatomyData a = Bones("twin_skeleton", "Double-headed skeleton", "Two skulls that never agreed on anything but you. Knock one off: the other keeps going.",
            "Double-headed Skeleton", "Two-headed Skeleton", "Ettin Skeleton");
        a.toughness = 1.05f;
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
        HarvestMaterial skull = a.Material("skull");
        skull.sources.Clear();
        skull.From("head_l").From("head_r");
        Ember(a, 28f, region: "head_r");
        a.materials.Add(Material("half_crown", "Half a crown", HarvestMaterialKind.Other, HarvestMethod.Trophies, "horn").From("head_l").Count().Hard(0.3f)
            .Worth(38f, 0.3f, 10f, 3).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(new Color(0.85f, 0.66f, 0.25f)).Describe("The left one was somebody. The right one never let him forget it was only half."));
        return a;
    }

    /// <summary>A dullahan: a suit of black plate with a cold fire in its collar, and the head it carries.</summary>
    public static HarvestAnatomyData Dullahan()
    {
        HarvestAnatomyData a = New("dullahan", "Dullahan", HarvestBodyPlan.Biped, 160f, 1.95f, 12, 16,
            "The head in its hand is what sees you: strike that. The armour has nobody in it worth hurting.", "Dullahan", "Headless Knight", "Headless Horseman");
        a.hideColor = new Color(0.2f, 0.22f, 0.24f);
        a.hairColor = new Color(0.1f, 0.12f, 0.12f);
        a.meatColor = new Color(0.4f, 0.44f, 0.4f);
        a.toughness = 1.3f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Dark, resist = 0.8f });
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Holy, resist = -0.5f });
        a.regions = LifelessBiped(0.55f, 1.2f);
        a.Region("head").Armor(0f).Weak(1.9f).Named("Head (in its hand)");
        a.Region("neck").Armor(0.1f).Named("Neck (the cold fire)");
        a.materials.Add(Material("head", "Dullahan's head", HarvestMaterialKind.Other, HarvestMethod.Trophies, "skull").From("head").Count().Hard(0.4f, 8)
            .Worth(120f, 4f, 26f, 4).Uses(HarvestUse.Trophy | HarvestUse.Trade).Rarity(HarvestRarity.Legendary).Tint(new Color(0.7f, 0.74f, 0.66f)).Describe("It goes on whispering names. Yours is not one of them. Yet."));
        a.materials.Add(Material("plate", "Black plate", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("chest", 2).From("arm_l").From("arm_r").From("leg_l").From("leg_r").Count()
            .Hard(0.45f, 5).Worth(18f, 3f, 8f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.24f, 0.26f, 0.29f)).Describe("No forge mark, no rivet, and cold on the hottest day."));
        a.materials.Add(Material("cold_fire", "Cold fire", HarvestMaterialKind.Essence, HarvestMethod.Organs, "gland").From("neck").Count().Hard(0.7f, 12).TakeWithin(15f)
            .Worth(85f, 0.05f, 24f, 4).Fragile().Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 3f, 0.7f).Tint(Ghostfire).Describe("It burns without heat and never asks for wood. Keep it in glass."));
        return a;
    }

    // ================================================================== folk
    /// <summary>A goblin: not much of it, and most of that is stolen.</summary>
    public static HarvestAnatomyData Goblin()
    {
        HarvestAnatomyData a = New("goblin", "Goblin", HarvestBodyPlan.Biped, 28f, 1.2f, 8, 10,
            "Mostly ears, nose and other people's property. The pouch is worth more than the goblin.", "Goblin", "Gremlin");
        a.hideColor = new Color(0.4f, 0.49f, 0.22f);
        a.hairColor = new Color(0.25f, 0.3f, 0.14f);
        a.meatColor = new Color(0.45f, 0.3f, 0.25f);
        a.toughness = 0.85f;
        a.regions = BipedRegions();
        a.materials.Add(Material("skin", "Goblin skin", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("chest").Yield(1f, 1f, "hide").Hard(0.4f).Spoils(80f)
            .Worth(4f, 1.2f, 6f).Tannery("deer").Tint(a.hideColor).Describe("Thin, warty and hard to sell. Tanned long enough, it makes a good drum."));
        a.materials.Add(Material("ears", "Goblin ear", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("head", 2).Count().Hard(0.2f)
            .Worth(5f, 0.03f, 4f).Uses(HarvestUse.Trade | HarvestUse.Trophy).Tint(new Color(0.42f, 0.5f, 0.24f)).Describe("The bounty is paid by the pair."));
        a.materials.Add(Material("teeth", "Goblin tooth", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).Count().Hard(0.35f)
            .Worth(0.8f, 0.01f, 2f).Tint(new Color(0.8f, 0.74f, 0.52f)));
        a.materials.Add(Material("sinew", "Goblin sinew", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon").From("arm_l").From("arm_r").From("leg_l").From("leg_r").Count()
            .Hard(0.4f).Needs(HarvestMethods.Hide).Spoils(70f).Worth(1.5f, 0.05f, 3f).Tint(Sinew));
        a.materials.Add(Material("skull", "Goblin skull", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("head").Count().Hard(0.45f).Needs(HarvestMethods.Hide)
            .Worth(3f, 0.9f, 5f).Tint(Ivory));
        a.materials.Add(Material("bile", "Goblin bile", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("belly").Count().Hard(0.5f).Spoils(40f)
            .Worth(6f, 0.05f, 5f, 2).Fragile().Uses(HarvestUse.Alchemy).Alchemy("bitter_resin", 1f, 0.7f).Tint(Bile).Describe("It can digest a boot. Alchemists want to know how."));
        a.materials.Add(Material("loot", "Stolen trinkets", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("pelvis", 2).Count().Rare(0.6f, 0).Hard(0.1f)
            .Worth(9f, 0.1f, 3f, 2).Uses(HarvestUse.Trade).Tint(new Color(0.82f, 0.66f, 0.3f)).Describe("A spoon, half a locket, somebody's good buttons."));
        return a;
    }

    /// <summary>A lizardman: scales, a tail as good as a fifth limb, and a turtle's back on its arm.</summary>
    public static HarvestAnatomyData Lizardman()
    {
        HarvestAnatomyData a = New("lizardman", "Lizardman", HarvestBodyPlan.Biped, 110f, 1.9f, 5, 18,
            "A hunter of the marshes. The scales turn a cut; the pale belly does not. Mind the tail.", "Lizardman", "Lizardfolk", "Saurian");
        a.hideColor = new Color(0.3f, 0.48f, 0.36f);
        a.hairColor = new Color(0.2f, 0.33f, 0.26f);
        a.meatColor = new Color(0.84f, 0.7f, 0.62f);
        a.toughness = 1.15f;
        a.regions = BipedRegions();
        Scaled(a, 0.35f, "arm_l", "arm_r", "leg_l", "leg_r", "head", "pelvis");
        a.Region("belly").Weak(1.4f).Named("Belly (soft scales)");
        HarvestRegion tail = Region("tail", 1f, 1.2f, 0.5f, 0.7f, 0f).Armor(0.3f).Band(0.1f, 0.5f, 0f, 0.2f).Mult(0.6f).React(HarvestRegionReaction.Slow).Named("Tail").Parts("Tail").Pelt(0.42f, 0.72f, 0.16f, 0.28f);
        tail.drawShape = HarvestDrawShape.Outline;
        tail.drawBehind = true;
        tail.outline = new List<Vector2> { new Vector2(0.45f, 0.44f), new Vector2(0.3f, 0.3f), new Vector2(0.16f, 0.12f), new Vector2(0.06f, 0.03f), new Vector2(0.2f, 0.08f), new Vector2(0.38f, 0.22f), new Vector2(0.52f, 0.38f) };
        a.regions.Add(tail);
        Shield(a, "Turtleback shield", 0.8f);
        a.materials.Add(Material("hide", "Lizardman hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("chest").Yield(1f, 1f, "hide").Hard(0.55f, 6).Spoils(150f)
            .Worth(34f, 4f, 14f, 2).Tannery("snake").Tint(a.hideColor).Describe("Green over the back, cream down the front (the tannery works it like snakeskin)."));
        a.materials.Add(Material("scales", "Marsh scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("arm_l", 3).From("arm_r", 3).From("leg_l", 3).From("leg_r", 3).From("tail", 5)
            .Count().Hard(0.4f).Worth(1.6f, 0.03f, 2f).Tint(new Color(0.28f, 0.46f, 0.34f)));
        a.materials.Add(Material("tail_meat", "Lizard tail", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("tail").Yield(2f, 4f).Hard(0.35f).Needs(HarvestMethods.Hide)
            .Spoils(40f).Worth(3.5f, 0.8f, 5f).Food(24f).Tint(a.meatColor).Describe("Its own people would call it a crime. The cook calls it stew."));
        a.materials.Add(Material("sinew", "Lizardman sinew", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon").From("arm_l").From("arm_r").From("leg_l").From("leg_r").Count()
            .Hard(0.5f).Needs(HarvestMethods.Hide).Spoils(80f).Worth(5f, 0.1f, 6f, 2).Tint(Sinew));
        a.materials.Add(Material("frill", "Frill spine", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("neck", 3).From("chest", 3).Count().Hard(0.35f)
            .Worth(3f, 0.05f, 4f, 2).Tint(new Color(0.75f, 0.34f, 0.18f)).Describe("The brighter, the higher in the tribe."));
        Claws2(a, "Lizardman claw", 3f);
        a.materials.Add(Material("teeth", "Lizardman tooth", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 8).Count().Hard(0.4f).Worth(1.5f, 0.01f, 3f).Tint(Ivory));
        a.materials.Add(Material("glass", "Obsidian blade", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("arm_r", 4).Count().Hard(0.3f)
            .Worth(4f, 0.1f, 4f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.09f, 0.1f, 0.12f)).Describe("Prised out of its club: sharper than steel, once."));
        a.materials.Add(Material("skull", "Lizardman skull", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("head").Count().Hard(0.5f).Needs(HarvestMethods.Hide).Worth(12f, 1.4f, 8f, 2).Tint(Ivory));
        Organs(a, "Lizardman", 1.4f, "chest", "belly");
        a.materials[a.MaterialIndex("suet")].sources.RemoveAll(s => s.region == "back"); // on two legs there is no back of its own
        return a;
    }

    /// <summary>Claws on the hands and feet of something that walks on two legs.</summary>
    private static void Claws2(HarvestAnatomyData a, string name, float value) =>
        a.materials.Add(Material("claws", name, HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").From("arm_l", 4).From("arm_r", 4).From("leg_l", 3).From("leg_r", 3).Count().Hard(0.4f)
            .Worth(value, 0.03f, 3f, 2).Tint(Horn));

    // ================================================================== what was never born
    /// <summary>A golem: boulders and the light that holds them together.</summary>
    public static HarvestAnatomyData Golem()
    {
        HarvestAnatomyData a = New("golem", "Golem", HarvestBodyPlan.Biped, 1400f, 2.7f, 12, 16,
            "Stone that took an order and never got another. Blades ring on it. Break what glows.", "Golem", "Stone Golem", "Earth Elemental");
        a.hideColor = Stone;
        a.hairColor = new Color(0.4f, 0.5f, 0.24f);
        a.meatColor = new Color(0.35f, 0.32f, 0.28f);
        a.toughness = 1.6f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Poison, resist = 1f });
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Earth, resist = 0.7f });
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Lightning, resist = 0.4f });
        a.regions = LifelessBiped(0.6f, 1.8f);
        a.Region("belly").Armor(0.2f).Weak(1.5f).Named("Belly (the light shows)");
        a.materials.Add(Material("stone", "Golem stone", HarvestMaterialKind.Other, HarvestMethod.Bones, "plate").From("chest", 3).From("arm_l", 2).From("arm_r", 2).From("leg_l", 2).From("leg_r", 2).Count()
            .Hard(0.5f).Worth(3f, 6f, 4f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Stone).Describe("Cut once, by somebody who knew how. Masons fight over it."));
        a.materials.Add(Material("runestone", "Rune stone", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("chest", 2).Count().Hard(0.55f, 6)
            .Worth(26f, 1.5f, 12f, 3).Uses(HarvestUse.Alchemy | HarvestUse.Trade | HarvestUse.Crafting).Tint(new Color(1f, 0.75f, 0.35f)).Describe("The sign is still warm. It says: stand."));
        a.materials.Add(Material("core", "Golem heart", HarvestMaterialKind.Essence, HarvestMethod.Organs, "heart").From("chest").Count().Hard(0.75f, 12)
            .Worth(140f, 5f, 28f, 4).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("ember_spirit", 3f, 0.6f).Tint(new Color(1f, 0.68f, 0.2f))
            .Describe("A fist of light in a nest of stone. Drop it and you will not find your boots."));
        a.materials.Add(Material("moss", "Golem moss", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("chest", 2).From("head").Count().Hard(0.15f)
            .Worth(2f, 0.1f, 3f).Uses(HarvestUse.Alchemy).Alchemy("serene_essence", 0.6f, 0.8f).Tint(new Color(0.45f, 0.54f, 0.24f)).Describe("It grew where the rain ran, for longer than there have been towns."));
        return a;
    }

    /// <summary>A treeman: heartwood, sap, and a grudge as old as the axe.</summary>
    public static HarvestAnatomyData Treeman()
    {
        HarvestAnatomyData a = New("treeman", "Treeman", HarvestBodyPlan.Biped, 1900f, 4.1f, 12, 18,
            "An oak that walks. Arrows it does not notice; axes it does. It has never forgiven fire.", "Treeman", "Treant", "Ent", "Dryad", "Tree Spirit");
        a.hideColor = Bark;
        a.hairColor = Leaf;
        a.meatColor = new Color(0.72f, 0.56f, 0.36f);
        a.toughness = 1.5f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Fire, resist = -0.6f });
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Water, resist = 0.6f });
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Earth, resist = 0.5f });
        a.regions = LifelessBiped(0.4f, 1.1f);
        a.Region("head").Armor(0.2f).Named("Crown");
        a.Region("neck").Armor(0.1f).Weak(1.4f).Named("Face").Parts("Neck", "Face", "Eyes", "Throat");
        a.materials.Add(Material("bark", "Living bark", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("chest").Yield(1f, 1f, "sheet").Hard(0.55f, 5).Spoils(400f)
            .Worth(24f, 9f, 12f, 2).PlainHide().Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Bark).Describe("It comes off in one great curl and goes on growing for a week."));
        a.Region("chest").hide = 1f;
        a.materials.Add(Material("wood", "Heartwood", HarvestMaterialKind.Other, HarvestMethod.Bones, "longbone").From("arm_l", 2).From("arm_r", 2).From("leg_l", 2).From("leg_r", 2).From("chest", 3).Count()
            .Hard(0.45f).Worth(7f, 5f, 5f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.55f, 0.38f, 0.22f)).Describe("Bows from it never warp. The fletcher will want to know it was dead when you took it."));
        a.materials.Add(Material("sap", "Treeman sap", HarvestMaterialKind.Blood, HarvestMethod.Organs, "gland").From("chest", 3).From("belly", 2).Count().Hard(0.35f).Container(Containers.Vial).TakeWithin(25f).Spoils(600f)
            .Worth(9f, 0.25f, 6f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("restorative_essence", 1f, 0.7f).Tint(new Color(0.85f, 0.6f, 0.22f)).Describe("Amber that has not made up its mind. Wounds close under it."));
        a.materials.Add(Material("acorns", "Walking acorn", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("head", 5).Count().Hard(0.2f)
            .Worth(6f, 0.05f, 4f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(new Color(0.6f, 0.45f, 0.2f)).Describe("Plant it and stand well back. In two hundred years."));
        a.materials.Add(Material("heart", "Green heart", HarvestMaterialKind.Essence, HarvestMethod.Organs, "heart").From("chest").Count().Hard(0.7f, 10)
            .Worth(110f, 2f, 24f, 4).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("vital_essence", 3f, 0.7f).Tint(new Color(0.7f, 1f, 0.4f)).Describe("A knot that glows and, if you listen, creaks."));
        return a;
    }

    /// <summary>Mushroom folk: caps, gills and spores. Some of it is supper, some of it is your last one.</summary>
    public static HarvestAnatomyData MushroomFolk()
    {
        HarvestAnatomyData a = New("mushroom_folk", "Mushroom folk", HarvestBodyPlan.Biped, 60f, 1.6f, 8, 10,
            "Something under the wood got up to see who was walking on it. Hold your breath when you cut the cap.",
            "Sporeling", "Mushroom Brute", "Morel Shaman", "Mushroom", "Myconid", "Shroom", "Fungus");
        a.hideColor = new Color(0.86f, 0.78f, 0.62f);
        a.hairColor = new Color(0.62f, 0.2f, 0.16f);
        a.meatColor = new Color(0.92f, 0.87f, 0.74f);
        a.toughness = 0.9f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Poison, resist = 0.9f });
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Fire, resist = -0.4f });
        a.regions = LifelessBiped(0f, 1.5f);
        foreach (HarvestRegion r in a.regions) r.meat = 1f;
        a.Region("head").Named("Cap");
        a.materials.Add(Material("cap", "Mushroom cap", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("head").Yield(2f, 4f, "slice").Hard(0.3f).Spoils(60f)
            .Worth(3f, 0.6f, 5f).Food(18f).Tint(new Color(0.8f, 0.5f, 0.34f)).Describe("Fried in butter, it tastes of rain. Cut away the red."));
        a.materials.Add(Material("flesh", "Mushroom flesh", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("chest").From("belly").From("leg_l", 1, 0.6f).From("leg_r", 1, 0.6f)
            .Yield(3f, 6f, "chunk").Hard(0.25f).Spoils(50f).Worth(1.5f, 0.8f, 3f).Food(12f).Tint(a.meatColor));
        a.materials.Add(Material("spores", "Sack of spores", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("head", 2).Count().Hard(0.6f, 4).Spoils(90f)
            .Worth(16f, 0.1f, 10f, 2).Fragile().Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("venom", 1.2f, 0.7f).Tint(new Color(0.72f, 0.8f, 0.36f)).Describe("Under the gills. Burst it indoors and you will need a new house."));
        a.materials.Add(Material("threads", "Mycelium thread", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon").From("arm_l").From("arm_r").From("leg_l").From("leg_r").Count().Hard(0.35f)
            .Worth(3f, 0.03f, 4f).Tint(new Color(0.95f, 0.92f, 0.84f)).Describe("Finer than silk, stronger than gut: surgeons sew with it."));
        a.materials.Add(Material("glowcap", "Glowcap", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("chest", 2).Count().Rare(0.5f, 5).Hard(0.3f)
            .Worth(12f, 0.05f, 7f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 0.8f, 0.7f).Tint(new Color(0.45f, 0.95f, 0.75f)).Describe("A lamp for people who live under things."));
        return a;
    }

    /// <summary>A mimic: a lid, a box and a tongue. What is in the chest is the chest.</summary>
    public static HarvestAnatomyData Mimic()
    {
        HarvestAnatomyData a = New("mimic", "Mimic", HarvestBodyPlan.Amorphous, 90f, 0.9f, 8, 8,
            "It looked like treasure and it still is, a little. Cut the tongue and it can not reach you.", "Mimic Chest", "Mimic", "Living Chest");
        a.hideColor = new Color(0.46f, 0.3f, 0.17f);
        a.hairColor = new Color(0.33f, 0.34f, 0.36f);
        a.meatColor = new Color(0.55f, 0.18f, 0.22f);
        a.toughness = 1.2f;
        HarvestRegion box = Region("chest", 1f, 1.2f, 0.6f, 0.2f, 1f).Armor(0.45f).Pelt(0.1f, 0.5f, 0.8f, 0.45f).Band(0f, 0.5f).Named("Chest").Parts("Chest", "Box", "Body", "Torso", "Belly", "LowerTorso");
        HarvestRegion lid = Region("lid", 1f, 0.6f, 0.6f, 0.2f, 0.3f).Armor(0.4f).Pelt(0.1f, 0.05f, 0.8f, 0.4f).Band(0.5f, 1f).React(HarvestRegionReaction.Stagger).Named("Lid").Parts("Lid", "Head", "Jaw", "Eyes", "UpperTorso");
        HarvestRegion tongue = Region("tongue", 0f, 0.8f, 0f, 0.6f, 0f).Band(0.2f, 0.6f, 0.85f, 1f).Weak(1.9f).React(HarvestRegionReaction.Stagger).Named("Tongue").Parts("Tongue", "Mouth");
        box.drawShape = lid.drawShape = tongue.drawShape = HarvestDrawShape.Outline;
        box.outline = new List<Vector2> { new Vector2(0.12f, 0.08f), new Vector2(0.88f, 0.08f), new Vector2(0.88f, 0.48f), new Vector2(0.12f, 0.48f) };
        lid.outline = new List<Vector2> { new Vector2(0.10f, 0.56f), new Vector2(0.86f, 0.74f), new Vector2(0.80f, 0.92f), new Vector2(0.55f, 0.97f), new Vector2(0.25f, 0.88f), new Vector2(0.08f, 0.70f) };
        tongue.outline = new List<Vector2> { new Vector2(0.45f, 0.50f), new Vector2(0.72f, 0.56f), new Vector2(0.96f, 0.44f), new Vector2(0.99f, 0.26f), new Vector2(0.88f, 0.36f), new Vector2(0.66f, 0.46f) };
        a.regions = new List<HarvestRegion> { box, lid, tongue };
        a.materials.Add(Material("planks", "Mimic plank", HarvestMaterialKind.Other, HarvestMethod.Bones, "longbone").From("chest", 4).From("lid", 3).Count().Hard(0.35f)
            .Worth(4f, 1.2f, 4f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.48f, 0.31f, 0.17f)).Describe("Good dry board. It bleeds a little when you saw it."));
        a.materials.Add(Material("fittings", "Mimic iron", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("chest", 3).From("lid", 2).Count().Hard(0.35f)
            .Worth(4f, 0.8f, 3f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.36f, 0.37f, 0.39f)));
        a.materials.Add(Material("fangs", "Mimic fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("chest", 6).From("lid", 6).Count().Hard(0.45f).Worth(4f, 0.05f, 4f, 2).Tint(Ivory));
        a.materials.Add(Material("tongue", "Mimic tongue", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("tongue").Yield(2f, 3f).Hard(0.4f).Spoils(40f)
            .Worth(8f, 0.8f, 8f, 2).Food(20f).Tint(new Color(0.78f, 0.36f, 0.42f)).Describe("A delicacy, among people who do not ask."));
        a.materials.Add(Material("glue", "Mimic glue", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("chest", 2).Count().Hard(0.6f, 6).Spoils(120f)
            .Worth(22f, 0.2f, 12f, 3).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Crafting | HarvestUse.Trade).Alchemy("kelp_gel", 2f, 0.8f).Tint(new Color(0.8f, 0.72f, 0.4f)).Describe("How it kept hold of the last one."));
        a.materials.Add(Material("hoard", "Swallowed gold", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("chest", 3).Count().Rare(0.7f, 0).Hard(0.2f)
            .Worth(30f, 0.3f, 6f, 3).Uses(HarvestUse.Trade).Tint(new Color(1f, 0.8f, 0.3f)).Describe("Bait. Now it is yours, along with the buckles of whoever came before you."));
        return a;
    }

    // ================================================================== beasts of another age, and mixtures
    /// <summary>A tiger seal: a stripe-coated seal with a tiger's jaws. Blubber, pelt, fangs.</summary>
    public static HarvestAnatomyData TigerSeal()
    {
        HarvestAnatomyData a = New("tiger_seal", "Tiger seal", HarvestBodyPlan.Quadruped, 320f, 1f, 12, 16,
            "On the ice it is a fat cat that can not walk. In the water you are the one that can not walk.", "Tiger Seal", "Leopard Seal", "Seal", "Sea Lion", "Walrus");
        a.hideColor = new Color(0.82f, 0.5f, 0.2f);
        a.hairColor = new Color(0.14f, 0.11f, 0.11f);
        a.meatColor = new Color(0.5f, 0.12f, 0.14f);
        a.toughness = 1.1f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Ice, resist = 0.6f });
        a.regions = QuadrupedRegions();
        a.Region("foreleg_l").Named("Left fore flipper");
        a.Region("foreleg_r").Named("Right fore flipper");
        a.Region("hindleg_l").Named("Left hind flipper");
        a.Region("hindleg_r").Named("Right hind flipper");
        a.materials.Add(Material("pelt", "Tiger seal pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.5f, 6).Spoils(150f)
            .Worth(68f, 7f, 17f, 3).Tannery("bear").Tint(new Color(0.8f, 0.48f, 0.2f)).Describe("Striped, waterproof, and warm as a stove: a captain's coat."));
        a.materials.Add(Material("blubber", "Seal blubber", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("belly").From("ribs").From("haunch", 1, 0.8f).Yield(5f, 9f, "slab").Hard(0.3f)
            .Needs(HarvestMethods.Hide).Spoils(120f).Worth(4f, 1.5f, 4f, 2).Tint(Fat).Alchemy("oil", 4f, 0.8f).Describe("Boiled down, it lights a house through the whole dark month."));
        QuadrupedMeat(a, "Seal", 12f, 1.6f);
        QuadrupedTendons(a, "Seal", 3.5f);
        QuadrupedBones(a, "Seal", 3f);
        Organs(a, "Seal", 1.8f);
        a.materials.Add(Material("fangs", "Tiger seal fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).Count().Hard(0.45f).Worth(8f, 0.05f, 6f, 2).Tint(Ivory));
        a.materials.Add(Material("whiskers", "Seal whisker", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("head", 6).Count().Hard(0.25f).Worth(1.5f, 0.005f, 2f)
            .Uses(HarvestUse.Trade | HarvestUse.Crafting).Tint(new Color(0.95f, 0.93f, 0.88f)).Describe("It feels a fish swim past in the dark. So does the rod you tie it to."));
        return a;
    }

    /// <summary>A deinosuchus: a crocodile as long as a barn, with armour to match.</summary>
    public static HarvestAnatomyData Deinosuchus()
    {
        HarvestAnatomyData a = New("deinosuchus", "Deinosuchus", HarvestBodyPlan.Quadruped, 3800f, 1.2f, 10, 14,
            "It ate the things that ate everything else. The armour on its back is as thick as your arm; under the chin there is none.", "Deinosuchus", "Giant Crocodile", "Sarcosuchus");
        a.hideColor = new Color(0.32f, 0.31f, 0.25f);
        a.hairColor = new Color(0.2f, 0.2f, 0.16f);
        a.meatColor = new Color(0.84f, 0.7f, 0.64f);
        a.toughness = 1.5f;
        a.regions = QuadrupedRegions();
        Scaled(a, 0.7f, "back", "neck");
        Scaled(a, 0.55f, "tail", "head", "shoulder", "haunch", "ribs");
        a.Region("belly").Weak(1.5f).Named("Belly (soft hide)");
        HarvestRegion tail = a.Region("tail").Mult(0.8f);
        tail.meat = 1.5f;
        tail.length = new Vector2(0f, 0.3f);
        a.materials.Add(Material("hide", "Deinosuchus hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "hide").Hard(0.7f, 14).Spoils(240f)
            .Worth(230f, 40f, 32f, 4).Tannery("drake").Tint(a.hideColor).Describe("Six men to carry it. It has covered a longship before now."));
        a.materials.Add(Material("osteoderms", "Bone cobble", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "plate").From("back", 12).From("neck", 5).From("tail", 7).Count()
            .Hard(0.55f).Worth(11f, 1.2f, 6f, 3).Tint(new Color(0.42f, 0.4f, 0.32f)).Describe("A fist of pitted bone from under the skin of its back. Shields have been made with fewer."));
        QuadrupedMeat(a, "Deinosuchus", 60f, 2f, 60f);
        a.materials.Add(Material("oil", "Deinosuchus fat", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("belly").From("tail", 1, 0.7f).Yield(10f, 18f, "slab").Hard(0.35f)
            .Needs(HarvestMethods.Hide).Spoils(120f).Worth(3.5f, 1.4f, 4f, 2).Tint(Fat).Alchemy("oil", 4f, 0.6f));
        QuadrupedTendons(a, "Deinosuchus", 14f);
        QuadrupedBones(a, "Deinosuchus", 14f);
        Organs(a, "Deinosuchus", 4f);
        a.materials.Add(Material("teeth", "Deinosuchus tooth", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "tusk").From("head", 18).Count().Hard(0.5f)
            .Worth(18f, 0.3f, 8f, 3).Tint(Ivory).Describe("As long as a hand and twice as thick: it did not cut, it broke."));
        a.materials.Add(Material("gastroliths", "Stomach stones", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("belly", 2).Count().Rare(0.5f, 10).Hard(0.4f)
            .Worth(34f, 2f, 10f, 3).Uses(HarvestUse.Trade | HarvestUse.Crafting).Tint(new Color(0.55f, 0.55f, 0.52f)).Describe("Boulders, worn to eggs. One of them was a helmet."));
        return a;
    }

    /// <summary>An argentavis: the largest bird there ever was.</summary>
    public static HarvestAnatomyData Argentavis()
    {
        HarvestAnatomyData a = New("argentavis", "Argentavis", HarvestBodyPlan.Avian, 72f, 1.7f, 10, 12,
            "Seven metres from wingtip to wingtip. It needs a hillside to take off: break a wing on flat ground and it is a very large chicken.", "Argentavis", "Condor", "Giant Eagle", "Teratorn");
        a.hideColor = new Color(0.3f, 0.24f, 0.2f);
        a.hairColor = new Color(0.13f, 0.12f, 0.13f);
        a.regions = AvianRegions();
        a.materials.Add(Material("skin", "Argentavis down", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("breast").Yield(1f, 1f, "pelt").Hard(0.5f, 5).Spoils(120f)
            .Worth(42f, 3f, 14f, 3).PlainHide().Tint(new Color(0.92f, 0.89f, 0.83f)).Describe("The white ruff and the down below it: a queen's collar."));
        a.materials.Add(Material("feathers", "Argentavis pinion", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("wing_l").From("wing_r").From("tail", 1, 0.6f)
            .Yield(18f, 30f, "feather").Hard(0.45f).Worth(7f, 0.06f, 6f, 2).Tint(new Color(0.14f, 0.13f, 0.14f)).Describe("As long as a man. One writes for a year; ten make a fan for a sultan."));
        a.materials.Add(Material("breast", "Argentavis breast", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("breast").Yield(6f, 10f).Hard(0.35f).Needs(HarvestMethods.Hide)
            .Spoils(40f).Worth(3f, 0.8f, 5f).Food(22f).Tint(Meat).Describe("Dark and tough. Hang it a week, or be hungrier."));
        a.materials.Add(Material("talons", "Argentavis talon", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "talon").From("leg_l", 4).From("leg_r", 4).Count().Hard(0.45f).Worth(12f, 0.1f, 6f, 2).Tint(new Color(0.12f, 0.1f, 0.1f)));
        a.materials.Add(Material("beak", "Argentavis beak", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "beak").From("head").Count().Hard(0.5f, 5).Worth(48f, 0.8f, 14f, 3)
            .Tint(new Color(0.87f, 0.8f, 0.64f)).Describe("It opens an ox like a letter."));
        a.materials.Add(Material("wingbones", "Hollow wing bone", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("wing_l", 2).From("wing_r", 2).Count().Hard(0.5f).Worth(9f, 0.3f, 6f, 2).Tint(Ivory)
            .Describe("Light as reed: the best flutes there are, and kites that carry a man."));
        a.materials.Add(Material("eyes", "Argentavis eye", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("head", 2).Count().Hard(0.7f, 8).Spoils(20f).Worth(24f, 0.04f, 12f, 3).Fragile()
            .Tint(new Color(0.78f, 0.24f, 0.14f)).Alchemy("zephyr_essence", 1.5f, 0.7f));
        a.materials.Add(Material("heart", "Argentavis heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("breast").Count().Hard(0.5f).Spoils(20f).Worth(14f, 0.4f, 8f, 2).Tint(Red));
        return a;
    }

    /// <summary>A sabertooth: two knives with a cat behind them.</summary>
    public static HarvestAnatomyData Sabertooth()
    {
        HarvestAnatomyData a = New("sabertooth", "Sabertooth", HarvestBodyPlan.Quadruped, 340f, 1.2f, 12, 16,
            "It pulls you down first and uses the teeth after. They break sideways: hit it in the jaw.", "Sabertooth", "Smilodon", "Saber-toothed Tiger", "Saber-toothed Cat", "Lion");
        a.hideColor = new Color(0.72f, 0.54f, 0.3f);
        a.hairColor = new Color(0.62f, 0.44f, 0.24f);
        a.toughness = 1.15f;
        a.regions = QuadrupedRegions();
        a.Region("head").Weak(1.65f);
        a.materials.Add(Material("pelt", "Sabertooth pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.5f, 7).Spoils(130f)
            .Worth(78f, 8f, 18f, 3).Tannery("bear").Tint(a.hairColor).Describe("Tawny, dappled, thick over the shoulders. Chiefs are buried in them."));
        a.materials.Add(Material("sabers", "Saber fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "tusk").From("head", 2).Count().Hard(0.6f, 8).Worth(65f, 0.4f, 16f, 4).Fragile()
            .Tint(Ivory).Describe("Longer than your hand, with an edge like a bread knife. Whole ones are rare."));
        QuadrupedMeat(a, "Sabertooth", 16f, 1.6f);
        QuadrupedTendons(a, "Sabertooth", 6f);
        QuadrupedBones(a, "Sabertooth", 5f);
        Organs(a, "Sabertooth", 2.2f);
        Claws(a, "claws", "Sabertooth claw", 5, 4, 7f, 0.45f);
        return a;
    }

    /// <summary>A mammoth: a village's winter on four legs.</summary>
    public static HarvestAnatomyData Mammoth()
    {
        HarvestAnatomyData a = New("mammoth", "Mammoth", HarvestBodyPlan.Quadruped, 6000f, 3.3f, 12, 16,
            "One of them is a village's winter: roof, lamp, supper and sledge. It knows this and remembers faces.", "Mammoth", "Elephant", "Mastodon");
        a.hideColor = new Color(0.42f, 0.27f, 0.16f);
        a.hairColor = new Color(0.36f, 0.22f, 0.13f);
        a.toughness = 1.35f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Ice, resist = 0.8f });
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Fire, resist = -0.25f });
        a.regions = QuadrupedRegions();
        Scaled(a, 0.25f, "back", "shoulder", "haunch", "ribs", "head");
        HarvestRegion trunk = Region("trunk", 0f, 0.5f, 0f, 0.8f, 0f).Band(0.1f, 0.7f, 0.92f, 1f).Weak(1.7f).React(HarvestRegionReaction.Stagger).Named("Trunk").Parts("Trunk", "Proboscis");
        trunk.drawShape = HarvestDrawShape.Outline;
        trunk.outline = new List<Vector2> { new Vector2(0.90f, 0.66f), new Vector2(0.96f, 0.62f), new Vector2(0.97f, 0.40f), new Vector2(0.99f, 0.22f), new Vector2(0.94f, 0.22f), new Vector2(0.92f, 0.42f) };
        a.regions.Add(trunk);
        a.materials.Add(Material("hide", "Woolly hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "hide").Hard(0.65f, 10).Spoils(260f)
            .Worth(180f, 60f, 32f, 4).Tannery("bear").Tint(a.hairColor).Describe("A tent, with the fur on. Four horses to move it."));
        a.materials.Add(Material("tusks", "Mammoth tusk", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "tusk").From("head", 2).Count().Hard(0.6f, 8)
            .Worth(260f, 40f, 34f, 5).Rarity(HarvestRarity.Legendary).Tint(Ivory).Describe("Four metres round the curve. Thrones, chess sets, and the arch over a chief's door."));
        QuadrupedMeat(a, "Mammoth", 130f, 1.8f, 70f);
        a.materials.Add(Material("fat", "Mammoth fat", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("belly").From("back", 1, 0.8f).Yield(18f, 30f, "slab").Hard(0.3f)
            .Needs(HarvestMethods.Hide).Spoils(140f).Worth(3f, 2f, 4f, 2).Tint(Fat).Alchemy("oil", 5f, 0.7f));
        a.materials.Add(Material("trunk", "Mammoth trunk", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("trunk").Yield(4f, 7f).Hard(0.45f).Spoils(50f).Worth(6f, 1.5f, 6f, 2)
            .Food(26f).Tint(new Color(0.6f, 0.45f, 0.4f)).Describe("Baked in the embers all night, for the hunter who stood in front."));
        QuadrupedTendons(a, "Mammoth", 18f);
        QuadrupedBones(a, "Mammoth", 26f);
        Organs(a, "Mammoth", 5f);
        a.materials.Add(Material("wool", "Mammoth wool", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("shoulder", 3).From("haunch", 3).From("belly", 2).Count().Hard(0.2f)
            .Worth(6f, 1f, 4f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.46f, 0.28f, 0.16f)).Describe("Rope that does not freeze, blankets that outlive their owners."));
        return a;
    }

    /// <summary>A saber-toothed squirrel: a good tail, a fair pelt, two teeth out of all proportion.</summary>
    public static HarvestAnatomyData SaberToothedSquirrel()
    {
        HarvestAnatomyData a = New("saber_squirrel", "Saber-toothed squirrel", HarvestBodyPlan.Quadruped, 9f, 0.5f, 3, 4,
            "Big eyes, a lovely tail, and two daggers. It uses all three on you, in that order.", "Saber-toothed Squirrel", "Squirrel", "Marten", "Weasel");
        a.hideColor = new Color(0.7f, 0.4f, 0.22f);
        a.hairColor = new Color(0.62f, 0.32f, 0.16f);
        a.toughness = 0.85f;
        a.regions = QuadrupedRegions();
        a.materials.Add(Material("pelt", "Squirrel pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.35f).Spoils(90f)
            .Worth(7f, 0.4f, 6f).Tannery("rabbit").Tint(a.hairColor).Describe("Red over cream with a stripe down each side. Forty make a cloak lining."));
        a.materials.Add(Material("brush", "Squirrel's brush", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("tail").Count().Hard(0.25f).Worth(9f, 0.15f, 5f, 2)
            .Uses(HarvestUse.Trade | HarvestUse.Crafting | HarvestUse.Trophy).Tint(new Color(0.72f, 0.4f, 0.2f)).Describe("Painters want the tip, hat makers the rest."));
        a.materials.Add(Material("sabers", "Little saber", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 2).Count().Hard(0.45f).Worth(8f, 0.03f, 6f, 2).Tint(Ivory).Describe("A dagger for a doll, or an awl for a saddler."));
        QuadrupedMeat(a, "Squirrel", 1.8f, 0.8f, 35f);
        QuadrupedTendons(a, "Squirrel", 0.7f);
        QuadrupedBones(a, "Squirrel", 0.6f);
        Organs(a, "Squirrel", 0.3f);
        return a;
    }

    /// <summary>A crow-goat: a goat's body, a crow's head and wings, and an opinion of you.</summary>
    public static HarvestAnatomyData CrowGoat()
    {
        HarvestAnatomyData a = New("crow_goat", "Crow-goat", HarvestBodyPlan.Quadruped, 75f, 1.2f, 8, 10,
            "It eats anything a goat eats and anything a crow eats, which is everything. It remembers who threw the stone.", "Crow-goat", "Crowgoat");
        a.hideColor = new Color(0.26f, 0.24f, 0.27f);
        a.hairColor = new Color(0.11f, 0.12f, 0.17f);
        a.regions = QuadrupedRegions(true);
        a.materials.Add(Material("pelt", "Crow-goat pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.45f, 4).Spoils(110f)
            .Worth(22f, 2.5f, 10f, 2).Tannery("deer").Tint(a.hideColor).Describe("Wool behind, feathers before. A witch's shawl, whether you say so or not."));
        a.materials.Add(Material("feathers", "Crow-goat feather", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("wing_l").From("wing_r").Yield(12f, 20f, "feather").Hard(0.4f)
            .Worth(2.2f, 0.02f, 4f).Tint(new Color(0.13f, 0.15f, 0.24f)).Describe("Black until it turns, then blue."));
        a.materials.Add(Material("horns", "Crow-goat horn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("head", 2).Count().Hard(0.45f).Worth(11f, 0.8f, 7f, 2).Tint(new Color(0.43f, 0.38f, 0.3f)));
        a.materials.Add(Material("beak", "Crow-goat beak", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "beak").From("head").Count().Hard(0.45f).Worth(16f, 0.2f, 8f, 2).Tint(new Color(0.14f, 0.13f, 0.16f)).Describe("The plague doctors wore copies."));
        QuadrupedMeat(a, "Crow-goat", 8f, 1.1f);
        QuadrupedTendons(a, "Crow-goat", 2f);
        QuadrupedBones(a, "Crow-goat", 1.6f);
        Organs(a, "Crow-goat", 0.8f);
        a.materials.Add(Material("shiny", "Something shiny", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("belly").Count().Rare(0.5f, 3).Hard(0.3f).Worth(18f, 0.05f, 6f, 2)
            .Uses(HarvestUse.Trade).Tint(new Color(0.9f, 0.86f, 0.6f)).Describe("A ring, a thimble, once a key. It liked the look of it and then it liked the taste."));
        return a;
    }

    /// <summary>A bat-rat: a sewer rat with wings. Nobody asked for this.</summary>
    public static HarvestAnatomyData BatRat()
    {
        HarvestAnatomyData a = New("bat_rat", "Bat-rat", HarvestBodyPlan.Quadruped, 14f, 0.55f, 3, 4,
            "It hunts by screaming at you. Tear a wing and it is only a rat again, and angrier.", "Bat-rat", "Bat", "Giant Bat", "Vampire Bat");
        a.hideColor = new Color(0.36f, 0.27f, 0.24f);
        a.hairColor = new Color(0.24f, 0.18f, 0.16f);
        a.toughness = 0.85f;
        a.regions = QuadrupedRegions(true);
        a.materials.Add(Material("pelt", "Bat-rat pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.35f).Spoils(90f).Worth(5f, 0.6f, 6f)
            .Tannery("rabbit").Tint(a.hairColor));
        a.materials.Add(Material("membrane", "Bat-rat wing", HarvestMaterialKind.Hide, HarvestMethod.Skinning, "membrane").From("wing_l").From("wing_r").Count().Hard(0.55f, 4).Spoils(110f)
            .Worth(12f, 0.2f, 8f, 2).Tint(new Color(0.44f, 0.26f, 0.25f)).Describe("Thin as a glove, tough as one too. Kites, purses, a small umbrella."));
        a.materials.Add(Material("fangs", "Bat-rat fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).Count().Hard(0.4f).Worth(3f, 0.01f, 4f).Tint(Ivory));
        a.materials.Add(Material("ears", "Bat-rat ear", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("head", 2).Count().Hard(0.25f).Worth(5f, 0.03f, 4f)
            .Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(new Color(0.76f, 0.54f, 0.49f)).Describe("Dried and powdered: for people who want to hear what is said about them."));
        a.materials.Add(Material("shriek_gland", "Shriek gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("neck").Count().Hard(0.6f, 5).Needs(HarvestMethods.Hide).Spoils(45f)
            .Worth(15f, 0.04f, 10f, 2).Fragile().Uses(HarvestUse.Alchemy).Alchemy("zephyr_essence", 0.8f, 0.7f).Tint(new Color(0.8f, 0.5f, 0.45f)).Describe("It goes on ringing after everything else has stopped."));
        QuadrupedMeat(a, "Bat-rat", 1.6f, 0.4f, 30f);
        QuadrupedTendons(a, "Bat-rat", 0.7f);
        QuadrupedBones(a, "Bat-rat", 0.6f);
        Organs(a, "Bat-rat", 0.3f);
        return a;
    }
}
