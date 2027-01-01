using System.Collections.Generic;
using UnityEngine;
using static HarvestBuild;

/// <summary>
/// The bodies of the myths of the creature collection: what waits in labyrinths, what is summoned, the keepers of the four
/// quarters, and people who have trained too long. From people nothing is taken but what they carried.
/// </summary>
public static partial class HarvestDefaults
{
    /// <summary>The anatomies of the myths (fresh copies; <see cref="Anatomies"/> has them too).</summary>
    public static List<HarvestAnatomyData> Myths() => new List<HarvestAnatomyData>
    {
        Minotaur(), Werewolf(), Harpy(), Demon(), Imp(), Medusa(), FireElemental(), IceElemental(), Unicorn(), Centaur(), Phoenix(), AntSoldier(),
        NineTailedFox(), Haetae(), WhiteTiger(), PoisonToad(), BlackTortoise(), Imugi(), AzureDragon(), GiantCentipede(),
        Dokkaebi(), BloodCultist(), SwordMaster(), NightAssassin(), GoldenMonk(),
    };

    // ================================================================== building blocks
    /// <summary>Two wings on the back of somebody who walks on two legs.</summary>
    private static void WingsBehind(HarvestAnatomyData a, float armor = 0.05f)
    {
        foreach (string side in new[] { "l", "r" })
        {
            bool left = side == "l";
            float x0 = left ? 0.62f : 0.38f, d = left ? 1f : -1f;
            HarvestRegion wing = Region("wing_" + side, 0f, 0.2f, 1f, 0.6f, 0f).Armor(armor).Band(0.55f, 1f, 0f, 0.4f).Side(left ? BodySide.Left : BodySide.Right, 0.9f).Mult(0.6f).React(HarvestRegionReaction.Slow)
                .Named(left ? "Left wing" : "Right wing").Parts(left ? "LeftWing" : "RightWing", "Wings").Drawn(x0, 0.78f, x0 + 0.12f * d, 0.95f, x0 + 0.34f * d, 0.9f, x0 + 0.36f * d, 0.6f, x0 + 0.24f * d, 0.66f, x0 + 0.14f * d, 0.5f);
            wing.drawBehind = true;
            a.regions.Add(wing);
        }
    }

    /// <summary>A person. Nobody skins a person here: you may take what they carried.</summary>
    private static HarvestAnatomyData Fighter(string id, string name, float mass, float height, float tough, float armor, Color skin, Color cloth, string text, params string[] types)
    {
        HarvestAnatomyData a = Body(HarvestBodyPlan.Biped, id, name, mass, height, "bear", tough, skin, cloth, skin, text, types);
        a.regions = LifelessBiped(armor, 1.6f);
        a.Region("head").Weak(1.5f);
        return a;
    }

    /// <summary>Something that grows or hangs in one piece: a horn, a claw, a strip of skin.</summary>
    private static HarvestMaterial Piece(HarvestAnatomyData a, string id, string name, HarvestMaterialKind kind, string shape, float hard, float value, float weight, int tier, Color tint, string text, params string[] from)
    {
        HarvestMaterial m = Material(id, name, kind, HarvestMethod.Trophies, shape);
        foreach (string r in from) m.From(r);
        return a.Add(m.Count().Hard(hard).Worth(value, weight, 4f + value * 0.2f, tier).Tint(tint).Describe(text));
    }

    // ================================================================== labyrinths, moors and contracts
    public static HarvestAnatomyData Minotaur()
    {
        HarvestAnatomyData a = Folk("minotaur", "Minotaur", 420f, 2.4f, "cow", 2.6f, 1.25f, Tone(0.44f, 0.29f, 0.2f), Tone(0.24f, 0.15f, 0.1f), RedMeat, "The maze was built for it. Let it charge; stand beside a wall, and then do not.", "Minotaur", "Labyrinth Keeper");
        TailBehind(a);
        HornsOf(a, "Minotaur horn", 2, 46f, Tone(0.85f, 0.78f, 0.63f), "Blow it and every door in the house opens.", 3);
        Cuts(a, "Minotaur beef", 9f, 15f, 2.2f, 30f, "It tastes of beef. Do not think about it.", "chest", "belly", "leg_l", "leg_r");
        Piece(a, "hooves", "Minotaur hoof", HarvestMaterialKind.Horn, "horn", 0.45f, 9f, 1.2f, 2, Tone(0.17f, 0.13f, 0.11f), "Worn down on one side. Always the same corner.", "leg_l", "leg_r");
        Gear(a, "ring", "Golden nose ring", "head", 1, 38f, 0.1f, Tone(0.79f, 0.6f, 0.23f), "Somebody was brave enough to put it in.", tier: 2);
        Gear(a, "axe", "Labrys", "arm_r", 1, 85f, 9f, Tone(0.6f, 0.63f, 0.65f), "Two edges: one for each way out.", tier: 3);
        Gear(a, "thread", "End of a red thread", "belly", 1, 22f, 0.05f, Tone(0.75f, 0.15f, 0.15f), "It leads somewhere. He never followed it.", 0.5f, 3);
        return a;
    }

    public static HarvestAnatomyData Werewolf()
    {
        HarvestAnatomyData a = Folk("werewolf", "Werewolf", 165f, 2.1f, "wolf", 3f, 1.15f, Tone(0.29f, 0.27f, 0.26f), Tone(0.56f, 0.52f, 0.48f), DarkMeat, "The blacksmith is a kind man, three weeks out of four. Silver. And do not look at the face while you do it.", "Werewolf", "Lycanthrope", "Loup-garou");
        a.regeneration = 0.3f;
        a.Resist(ElementType.Holy, -0.4f);
        a.Resist(ElementType.Ice, 0.3f);
        TailBehind(a);
        TeethOf(a, "Werewolf fang", 4, 16f);
        Piece(a, "claws", "Werewolf claw", HarvestMaterialKind.Claw, "claw", 0.4f, 11f, 0.05f, 3, Tone(0.1f, 0.08f, 0.08f), "It is a fingernail again by morning.", "arm_l", "arm_r", "leg_l", "leg_r");
        Essence(a, "moonblood", "Moon in the blood", "chest", 78f, "berserker_essence", 2.5f, Tone(0.85f, 0.9f, 1f), "It rises and sinks in the vial. On one night of the month, lock the cupboard.", tier: 4);
        Gear(a, "hammer", "Smith's ring", "arm_l", 1, 7f, 0.05f, Rust, "His wife would like it back. She will not ask how you came by it.", 0.5f);
        return a;
    }

    public static HarvestAnatomyData Harpy()
    {
        HarvestAnatomyData a = Folk("harpy", "Harpy", 44f, 1.6f, "deer", 1.6f, 0.9f, Tone(0.72f, 0.6f, 0.52f), Tone(0.43f, 0.35f, 0.3f), DarkMeat, "Hunger with a face. Cover the food, and mind the dive: they come out of the sun.", "Harpy", "Harpie");
        TailBehind(a, 0f);
        WingsBehind(a);
        Plumes(a, "Harpy pinion", 12f, 20f, 3.5f, Tone(0.29f, 0.23f, 0.22f), "An arrow fletched with it steals. Small things, mostly.");
        Piece(a, "talons", "Harpy talon", HarvestMaterialKind.Claw, "talon", 0.4f, 9f, 0.08f, 2, Tone(0.12f, 0.1f, 0.11f), "There is always something under it. Do not ask whose.", "leg_l", "leg_r");
        Gear(a, "loot", "Stolen spoon", "belly", 2, 6f, 0.05f, Tone(0.75f, 0.76f, 0.78f), "Silver, and still warm from the soup.", 0.8f);
        Essence(a, "shriek", "Shriek in a jar", "neck", 30f, "zephyr_essence", 1.5f, Tone(0.95f, 0.85f, 0.6f), "Glassmakers will not have it in the house.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData Demon()
    {
        HarvestAnatomyData a = Folk("demon", "Demon", 620f, 2.8f, "bear", 7f, 1.55f, Tone(0.56f, 0.12f, 0.12f), Tone(0.23f, 0.19f, 0.2f), DarkMeat, "It was summoned once, politely. Read what you sign, bring holy water, and keep the sword arm busy.", "Demon", "Pit Fiend", "Arch Demon");
        a.Resist(ElementType.Fire, 1f);
        a.Resist(ElementType.Dark, 0.7f);
        a.Resist(ElementType.Holy, -0.6f);
        a.Resist(ElementType.Ice, -0.3f);
        TailBehind(a, 0.3f);
        WingsBehind(a, 0.1f);
        WingSkin(a, "Demon wing", 88f, Tone(0.48f, 0.13f, 0.12f), "It does not burn. Neither does whatever you wrap in it.");
        HornsOf(a, "Demon horn", 2, 90f, Tone(0.28f, 0.24f, 0.25f), "Hollow, and there is a voice in the hollow. It makes good offers.", 4);
        TeethOf(a, "Demon fang", 4, 22f);
        Gear(a, "blade", "Sword that will not go out", "arm_r", 1, 260f, 6f, Tone(0.95f, 0.45f, 0.15f), "No scabbard has survived it.", tier: 4);
        Gear(a, "contract", "Unsigned contract", "belly", 1, 60f, 0.05f, Tone(0.85f, 0.75f, 0.55f), "Your name is already filled in. Spelled correctly, too.", 0.7f, 4);
        Essence(a, "heartfire", "Heart of the pit", "chest", 320f, "ember_spirit", 9f, Tone(1f, 0.55f, 0.15f), "It beats against the glass. Nine times out of ten the glass holds.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData Imp()
    {
        HarvestAnatomyData a = Folk("imp", "Imp", 17f, 0.95f, "rabbit", 1.4f, 0.85f, Tone(0.82f, 0.34f, 0.16f), Tone(0.56f, 0.17f, 0.12f), DarkMeat, "The smallest thing that can be summoned by accident. It throws fire, steals ink and blames the cat.", "Imp", "Quasit", "Lesser Demon");
        a.Resist(ElementType.Fire, 0.9f);
        a.Resist(ElementType.Holy, -0.5f);
        TailBehind(a, 0f);
        WingsBehind(a, 0f);
        Piece(a, "wings", "Imp wing", HarvestMaterialKind.Hide, "membrane", 0.35f, 9f, 0.1f, 2, Tone(0.66f, 0.24f, 0.15f), "Fans. They fan flames, whatever you point them at.", "wing_l", "wing_r");
        HornsOf(a, "Imp horn", 2, 6f, Tone(0.26f, 0.18f, 0.17f), "Ground up, it makes ink that will not dry until the promise is kept.");
        Gear(a, "pouch", "Pouch of stolen quills", "pelvis", 1, 8f, 0.1f, Tone(0.42f, 0.29f, 0.18f), "Half of them still have ink in them. It was going to write something.", 0.7f);
        Essence(a, "spark", "Spark of spite", "head", 18f, "ember_dust", 2f, Tone(1f, 0.6f, 0.2f), "It lights pipes, candles and arguments.", 0.8f, 2);
        return a;
    }

    public static HarvestAnatomyData Medusa()
    {
        HarvestAnatomyData a = Lamia();
        a.id = "medusa";
        a.displayName = "Medusa";
        a.mass = 160f;
        a.referenceHeight = 1.95f;
        a.description = "She used to like being looked at. Use a mirror, use a shield, use somebody else. The hair bites on its own account.";
        a.mobTypes = new List<string> { "Medusa", "Gorgon" };
        a.hideColor = Tone(0.36f, 0.5f, 0.3f);
        a.hairColor = Tone(0.31f, 0.48f, 0.23f);
        a.Resist(ElementType.Earth, 0.6f);
        a.materials.RemoveAll(m => m.id == "hair" || m.id == "lullaby" || m.id == "crown" || m.id == "eyes");
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Lamia", "Medusa");
        a.Region("head").Weak(1.6f).React(HarvestRegionReaction.Stagger).Named("Head (and its snakes)");
        a.Add(Material("snakes", "Head-snake", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tongue").From("head", 7).Count().Hard(0.35f).Spoils(60f).Worth(15f, 0.2f, 6f, 3).Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("venom", 0.6f, 0.8f).Tint(a.hairColor).Describe("They go on for an hour without her. Count your fingers."));
        a.Add(Material("eyes", "Stone-making eye", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("head", 2).Count().Hard(0.8f, 12).TakeWithin(30f).Spoils(40f).Worth(190f, 0.04f, 25f, 5).Fragile().Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(Tone(1f, 0.82f, 0.23f)).Describe("Keep them in a bag, and the bag in a box, and do not say which box."));
        Gear(a, "crown", "Gorgon's diadem", "head", 1, 110f, 0.4f, Tone(0.9f, 0.72f, 0.29f), "It was a gift from somebody who stood very still while she put it on.", tier: 4).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        return a;
    }

    public static HarvestAnatomyData FireElemental()
    {
        HarvestAnatomyData a = Spirit("fire_elemental", "Fire elemental", 2.4f, Tone(0.16f, 0.11f, 0.1f), Tone(1f, 0.54f, 0.12f), "A house that burned down and did not stop. Water, sand, or a great deal of running.", "Fire Elemental", "Flame Elemental", "Ifrit");
        a.resistances.Clear();
        a.Resist(ElementType.Fire, 1f);
        a.Resist(ElementType.Water, -0.7f);
        a.Resist(ElementType.Ice, -0.5f);
        a.Resist(ElementType.Poison, 1f);
        a.mass = 180f;
        a.toughness = 1.2f;
        a.Region("shroud").Named("Pillar of fire");
        a.Region("chest").armor = 0.45f;
        a.Region("head").Named("Burning brow");
        a.Add(Material("slag", "Living slag", HarvestMaterialKind.Other, HarvestMethod.Trophies, "plate").From("chest", 3).From("arm_l", 2).From("arm_r", 2).Count().Hard(0.45f).Worth(14f, 2f, 5f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor).Describe("Steel quenched on it never rusts and never quite cools."));
        a.Add(Material("ashes", "Bright ash", HarvestMaterialKind.Other, HarvestMethod.Organs, "venom").From("shroud", 3).Count().Hard(0.25f).Container(Containers.Vial).Worth(12f, 0.1f, 4f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("fire_ash", 2f, 0.8f).Tint(Tone(0.8f, 0.55f, 0.4f)).Describe("Fields like it. Curtains do not."));
        Piece(a, "coals", "Coal that will not go out", HarvestMaterialKind.Other, "venom", 0.35f, 24f, 0.4f, 3, Tone(1f, 0.45f, 0.12f), "Put it in the forge once. Then never buy coal again, and never touch that forge.", "head", "arm_l", "arm_r");
        Essence(a, "flame", "First flame", "chest", 84f, "ember_spirit", 4.5f, a.hairColor, "It remembers every hearth it ever was.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData IceElemental()
    {
        HarvestAnatomyData a = Spirit("ice_elemental", "Ice elemental", 2.55f, Tone(0.5f, 0.7f, 0.84f), Tone(0.78f, 0.98f, 1f), "The winter that stayed behind in the valley, and stood up. Hammers and torches.", "Ice Elemental", "Frost Elemental");
        a.resistances.Clear();
        a.Resist(ElementType.Ice, 1f);
        a.Resist(ElementType.Fire, -0.7f);
        a.Resist(ElementType.Poison, 1f);
        a.Resist(ElementType.Lightning, 0.3f);
        a.mass = 320f;
        a.toughness = 1.35f;
        a.Region("shroud").Named("Falling splinters");
        a.Region("chest").armor = 0.5f;
        a.Region("arm_l").armor = a.Region("arm_r").armor = 0.45f;
        a.Add(Material("shards", "Unmelting shard", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("chest", 4).From("arm_l", 3).From("arm_r", 3).Count().Hard(0.4f).Worth(13f, 0.8f, 5f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.7f, 0.88f, 0.96f)).Describe("In a drink, for as many summers as you have."));
        a.Add(Material("rime", "Old rime", HarvestMaterialKind.Other, HarvestMethod.Organs, "venom").From("shroud", 3).Count().Hard(0.3f).Container(Containers.Vial).TakeWithin(20f).Spoils(90f).Worth(11f, 0.1f, 4f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("frost_oil", 1.5f, 0.8f).Tint(Tone(0.9f, 0.97f, 1f)));
        Piece(a, "crown", "Crown of icicles", HarvestMaterialKind.Other, "antler", 0.4f, 52f, 0.9f, 4, Tone(0.8f, 0.94f, 1f), "Whoever wears it is never warm again, and looks magnificent.", "head");
        Gear(a, "relic", "Something frozen in the ice", "belly", 1, 36f, 1.2f, Tone(0.62f, 0.7f, 0.74f), "Nine winters old, and as good as new. Its owner was less lucky.", tier: 3);
        Essence(a, "midwinter", "Heart of midwinter", "chest", 86f, "rime_essence", 4.5f, a.hairColor, "Breathe on the bottle and your breath stays there.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData Unicorn()
    {
        HarvestAnatomyData a = Beast("unicorn", "Unicorn", 400f, 1.75f, "cow", 3.2f, 1.05f, Tone(0.95f, 0.94f, 0.95f), Tone(0.84f, 0.78f, 0.95f), RedMeat, false, "White as a page nobody has dared to write on. If you are reading this with a knife in your hand, think again.", "Unicorn", "Licorne");
        a.regeneration = 0.3f;
        a.Resist(ElementType.Holy, 0.8f);
        a.Resist(ElementType.Poison, 0.9f);
        a.Resist(ElementType.Dark, -0.2f);
        a.regions.Add(Region("horn", 0f, 0f, 1f, 0f, 0f).Armor(0.6f).Band(0.92f, 1f, 0.9f, 1f).Mult(0.4f).Named("Horn").Parts("Horn").Drawn(0.92f, 0.86f, 0.95f, 0.85f, 0.995f, 0.99f));
        a.Add(Material("alicorn", "Alicorn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("horn").Count().Hard(0.6f, 8).Worth(420f, 0.7f, 34f, 5).Uses(HarvestUse.Alchemy | HarvestUse.Trade | HarvestUse.Trophy).Alchemy("antitoxin", 6f, 0.9f).Tint(Tone(0.95f, 0.87f, 0.6f)).Describe("Dip it in any cup and the cup is safe. You, from now on, are not."));
        a.Add(Material("mane", "Unicorn hair", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("neck", 3).From("tail", 3).Count().Hard(0.2f).Worth(36f, 0.05f, 9f, 4).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor).Describe("A wand core, a bowstring, or a bracelet for somebody you would like to keep."));
        Essence(a, "grace", "Silver blood", "ribs", 160f, "holy_essence", 6f, Tone(0.9f, 0.95f, 1f), "It heals whoever drinks it, and they are sorry ever after.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData Centaur()
    {
        HarvestAnatomyData a = Beast("centaur", "Centaur", 480f, 2.4f, "cow", 1.8f, 1.1f, Tone(0.43f, 0.27f, 0.16f), Tone(0.16f, 0.1f, 0.07f), RedMeat, false, "He has read more than you, he can outrun you, and he was having a bad day before you came.", "Centaur", "Kentaur");
        a.regions.Add(Region("torso", 0f, 0.4f, 1f, 0.4f, 0.4f).Armor(0.1f).Band(0.62f, 0.9f, 0.6f, 1f).Named("Chest and shoulders").Parts("Bust").Drawn(0.66f, 0.64f, 0.84f, 0.64f, 0.88f, 0.88f, 0.62f, 0.88f));
        foreach (string side in new[] { "l", "r" })
        {
            bool left = side == "l";
            float d = left ? 0f : 0.16f;
            a.Region("foreleg_" + side).Parts(left ? "LeftForeleg" : "RightForeleg"); // on other four-legged bodies the forelegs answer to "arm" as well
            a.regions.Add(Region("arm_" + side, 0f, 0.2f, 1f, 0.5f, 0f).Band(0.55f, 0.88f, 0.55f, 1f).Side(left ? BodySide.Left : BodySide.Right, 0.6f).Mult(0.7f).Named(left ? "Left arm" : "Right arm").Parts(left ? "LeftArm" : "RightArm", "Arms")
                .Drawn(0.62f + d, 0.86f, 0.66f + d, 0.87f, 0.68f + d, 0.62f, 0.63f + d, 0.6f));
        }
        Piece(a, "hooves", "Centaur hoof", HarvestMaterialKind.Horn, "horn", 0.45f, 7f, 0.8f, 2, Tone(0.17f, 0.13f, 0.11f), "Shod by himself, with opinions about the blacksmith.", "foreleg_l", "foreleg_r", "hindleg_l", "hindleg_r");
        Gear(a, "spear", "Boar spear", "arm_r", 1, 34f, 2.5f, Tone(0.6f, 0.64f, 0.66f), "There is a line of verse burned into the shaft. It is rather good.", tier: 2);
        Gear(a, "circlet", "Star-reader's circlet", "head", 1, 40f, 0.1f, Tone(0.82f, 0.63f, 0.24f), "Engraved with tonight's sky. He knew.", tier: 3);
        Gear(a, "book", "Waterproof book", "torso", 1, 26f, 0.6f, Tone(0.4f, 0.26f, 0.16f), "A herbal, with notes in the margins. Most of them say: wrong.", 0.6f, 2);
        return a;
    }

    public static HarvestAnatomyData Phoenix()
    {
        HarvestAnatomyData a = Winged("phoenix", "Phoenix", 46f, 1.5f, 4f, 1.05f, Tone(0.86f, 0.33f, 0.1f), Tone(1f, 0.76f, 0.23f), "It has died more often than you have slept. It is not angry. It is only very, very warm.", "Phoenix", "Firebird", "Vermilion Bird");
        a.regeneration = 0.8f;
        a.Resist(ElementType.Fire, 1f);
        a.Resist(ElementType.Holy, 0.6f);
        a.Resist(ElementType.Water, -0.4f);
        a.materials.Insert(0, Material("skin", "Phoenix down", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("breast").Yield(1f, 1f, "pelt").Hard(0.55f, 8).Spoils(600f).Worth(190f, 0.8f, 20f, 4).PlainHide().Tint(Tone(0.95f, 0.5f, 0.15f)).Describe("A child wrapped in it has never been cold, nor ill, nor quiet."));
        a.Add(Material("feathers", "Flame pinion", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("wing_l").From("wing_r").Yield(10f, 18f, "feather").Hard(0.45f).Worth(22f, 0.03f, 8f, 4).Tint(Tone(0.76f, 0.16f, 0.07f)).Describe("It writes in embers. Good for contracts that should not last."));
        a.Add(Material("train", "Tail of the seven suns", HarvestMaterialKind.Feathers, HarvestMethod.Trophies, "antler").From("tail", 7).Count().Hard(0.4f).Worth(75f, 0.1f, 14f, 5).Uses(HarvestUse.Crafting | HarvestUse.Trade | HarvestUse.Trophy).Tint(Tone(1f, 0.82f, 0.29f)).Describe("There is an eye at the end of each, and it is open."));
        a.Add(Material("ash", "Warm ashes", HarvestMaterialKind.Other, HarvestMethod.Organs, "venom").From("belly", 2).Count().Hard(0.3f).Container(Containers.Vial).Worth(95f, 0.1f, 14f, 4).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("phoenix_ash", 3f, 0.9f).Tint(Tone(0.75f, 0.6f, 0.5f)).Describe("Leave them alone in a quiet place for a while. Go on."));
        Essence(a, "rebirth", "Not the last breath", "breast", 260f, "phoenix_essence", 6f, Tone(1f, 0.9f, 0.55f), "Whoever drinks it gets up once more than they fell.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData AntSoldier()
    {
        HarvestAnatomyData a = Body(HarvestBodyPlan.Biped, "ant_soldier", "Ant soldier", 120f, 2.05f, "bear", 1.2f, Tone(0.2f, 0.1f, 0.1f), Tone(0.56f, 0.23f, 0.16f), Tone(0.75f, 0.78f, 0.6f), "One of eleven thousand. It does not know that it is losing, because it is not. Aim for the joints.", new[] { "Ant Soldier", "Ant Warrior", "Formian" });
        a.regions = LifelessBiped(0.4f, 1.7f);
        a.Resist(ElementType.Poison, 0.5f);
        a.Resist(ElementType.Fire, -0.3f);
        TailBehind(a, 0.25f, "Abdomen");
        a.Add(Material("plates", "Soldier's chitin", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From("chest", 4).From("belly").From("leg_l").From("leg_r").Count().Hard(0.45f).Worth(12f, 0.6f, 6f, 2).Tint(a.hideColor).Describe("Light, hard, and numbered on the inside. Nobody knows who does the numbering."));
        Piece(a, "mandibles", "Ant mandible", HarvestMaterialKind.Horn, "fang", 0.45f, 18f, 0.3f, 3, Tone(0.12f, 0.07f, 0.07f), "Sews up a wound in one bite, if you can persuade it.", "head").From("head");
        Piece(a, "blades", "Arm blade", HarvestMaterialKind.Claw, "claw", 0.4f, 16f, 0.4f, 3, Tone(0.16f, 0.08f, 0.08f), "The handle is your problem.", "arm_l", "arm_r");
        a.Add(Material("acid", "Formic acid", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("tail", 2).Count().Hard(0.55f, 4).Container(Containers.Vial).Spoils(300f).Worth(20f, 0.2f, 8f, 3).Fragile().Hazard().Tint(Venom).Alchemy("venom", 2f, 0.8f).Describe("It opens locks, and then doors, and then hinges."));
        Essence(a, "order", "The last order", "head", 34f, "mana_essence", 1.5f, Tone(0.95f, 0.65f, 0.25f), "Smell it and you know exactly where to stand.", 0.7f, 3);
        return a;
    }

    // ================================================================== keepers, shape-changers and things that want to be dragons
    public static HarvestAnatomyData NineTailedFox()
    {
        HarvestAnatomyData a = Beast("nine_tailed_fox", "Nine-tailed fox", 76f, 1.2f, "wolf", 4f, 1f, Tone(0.95f, 0.9f, 0.83f), Tone(0.23f, 0.45f, 0.92f), DarkMeat, false, "A hundred years for each tail. Cut one and she is only older and angrier. Do not go in for tea.", "Nine-tailed Fox", "Gumiho", "Kumiho", "Kitsune");
        a.Resist(ElementType.Fire, 0.6f);
        a.Resist(ElementType.Dark, 0.4f);
        a.Resist(ElementType.Holy, -0.2f);
        a.Region("tail").Named("First tail");
        string[] which = { "Second", "Third", "Fourth", "Fifth" };
        for (int i = 0; i < 4; i++)
            foreach (BodySide side in new[] { BodySide.Left, BodySide.Right })
            {
                bool left = side == BodySide.Left;
                float x = 0.1f - 0.022f * i + (left ? 0f : 0.045f), y = 0.97f - 0.085f * i;
                a.regions.Add(Region($"tail{i + 2}_{(left ? "l" : "r")}", 0f, 0.05f, 0f, 0.1f, 0f).Band(0.45f, 1f, 0f, 0.3f).Side(side, 0.5f).Mult(0.4f).Named($"{which[i]} tail ({(left ? "left" : "right")})").Parts($"{(left ? "Left" : "Right")}Tail{i + 2}")
                    .Drawn(0.18f, 0.6f, x - 0.02f, y - 0.06f, x, y, x + 0.03f, y - 0.03f, 0.21f, 0.61f));
            }
        HarvestMaterial brush = Material("brushes", "Tail of a hundred years", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("tail");
        for (int i = 2; i < 6; i++) brush.From($"tail{i}_l").From($"tail{i}_r");
        a.Add(brush.Count().Hard(0.35f).Worth(58f, 0.4f, 11f, 4).Uses(HarvestUse.Crafting | HarvestUse.Trade | HarvestUse.Trophy).Tint(a.hideColor).Describe("It wraps itself round your neck. That is not affection."));
        Essence(a, "bead", "Fox bead", "head", 240f, "mana_essence", 8f, Tone(0.45f, 0.75f, 1f), "Hold it under your tongue and look at the sky, and you understand the sky. Everybody forgets to look at the earth.", tier: 5);
        Gear(a, "ribbon", "Bride's ribbon", "neck", 1, 15f, 0.02f, Tone(0.78f, 0.22f, 0.18f), "The wedding was on Thursday. The groom has not been found.", 0.5f, 2);
        return a;
    }

    public static HarvestAnatomyData Haetae()
    {
        HarvestAnatomyData a = Beast("haetae", "Haetae", 340f, 1.55f, "drake", 3.4f, 1.35f, Tone(0.18f, 0.54f, 0.5f), Tone(0.94f, 0.92f, 0.86f), RedMeat, false, "It knows who is lying, and it eats fire so that the palace does not burn. If it growls at you, it has a reason.", "Haetae", "Haechi", "Xiezhi");
        a.Resist(ElementType.Fire, 1f);
        a.Resist(ElementType.Holy, 0.7f);
        a.Resist(ElementType.Dark, -0.2f);
        foreach (string id in new[] { "shoulder", "ribs", "back", "haunch" })
            a.Region(id).armor = 0.4f;
        HornsOf(a, "Horn of judgement", 1, 150f, Tone(0.94f, 0.87f, 0.66f), "Lay it on the table and see who stops talking.", 4);
        a.Add(Material("scales", "Jade scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("back", 6).From("shoulder", 4).From("haunch", 4).Count().Hard(0.5f).Worth(13f, 0.2f, 6f, 3).Tint(a.hideColor).Describe("Set one over the stove and the kitchen never burns."));
        a.Add(Material("curls", "Mane curl", HarvestMaterialKind.Other, HarvestMethod.Trophies, "paw").From("neck", 6).Count().Hard(0.3f).Worth(17f, 0.2f, 6f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor).Describe("Like carved stone, and warm."));
        Gear(a, "bell", "Bell of a clear conscience", "neck", 1, 130f, 0.8f, Tone(0.91f, 0.7f, 0.23f), "Silent, on most people.", tier: 4);
        Essence(a, "swallowed", "Swallowed fire", "belly", 120f, "salamander_essence", 5f, Tone(1f, 0.55f, 0.2f), "Every fire it ever put out. They have not forgotten.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData WhiteTiger()
    {
        HarvestAnatomyData a = Beast("white_tiger", "White tiger", 420f, 1.55f, "bear", 4.5f, 1.3f, Tone(0.95f, 0.96f, 0.97f), Tone(0.08f, 0.09f, 0.12f), DarkMeat, false, "Keeper of the west. The wind drops when it breathes in. That is all the warning there is.", "White Tiger", "Baekho", "Byakko");
        a.Resist(ElementType.Wind, 0.9f);
        a.Resist(ElementType.Ice, 0.4f);
        TeethOf(a, "White tiger fang", 4, 48f);
        Piece(a, "claws", "White tiger claw", HarvestMaterialKind.Claw, "claw", 0.45f, 32f, 0.1f, 4, Tone(0.23f, 0.25f, 0.29f), "It cuts wind. Hang it in the window and the house stops rattling.", "foreleg_l", "foreleg_r", "hindleg_l", "hindleg_r");
        a.Add(Material("whiskers", "White tiger whisker", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("head", 6).Count().Hard(0.25f).Worth(28f, 0.01f, 7f, 4).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(1f, 1f, 1f)).Describe("They point at whatever is about to happen."));
        Essence(a, "westwind", "West wind", "ribs", 230f, "zephyr_essence", 8f, Tone(0.75f, 0.92f, 1f), "It wants out, and west is where it wants to go.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData PoisonToad()
    {
        HarvestAnatomyData a = Beast("poison_toad", "Poison toad", 210f, 1.15f, "drake", 1.8f, 1.05f, Tone(0.22f, 0.19f, 0.28f), Tone(0.72f, 0.94f, 0.23f), Tone(0.75f, 0.68f, 0.55f), false, "Ten thousand poisons went into it. It liked them. Do not burst the yellow ones.", "Poison Toad", "Giant Toad", "Ten Thousand Poison Toad");
        Without(a, "tail");
        a.Material("haunch").id = "thigh"; // it has no tail, so it is cut up otherwise than the beasts of its weight
        foreach (HarvestMaterial m in a.materials)
            if (m.requires != null && m.requires.Remove("haunch")) m.requires.Add("thigh");
        a.Resist(ElementType.Poison, 1f);
        a.Resist(ElementType.Water, 0.4f);
        a.Resist(ElementType.Ice, -0.4f);
        foreach (HarvestMaterial m in a.materials)
            if (m.IsFood && m.method == HarvestMethod.Butchering) m.Hazard();
        a.Region("back").Weak(1.3f).Named("Back (full of boils)");
        a.Add(Material("boils", "Ripe boil", HarvestMaterialKind.Gland, HarvestMethod.Trophies, "gland").From("back", 5).From("shoulder", 3).Count().Hard(0.5f, 4).Spoils(120f).Worth(19f, 0.1f, 7f, 3).Fragile().Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("venom", 1.5f, 0.8f).Tint(a.hairColor).Describe("Hold it up to the light. Hold it away from your face."));
        a.materials.RemoveAll(m => m.id == "tongue");
        a.Add(Material("long_tongue", "Toad's tongue", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("head").Count().Hard(0.35f).Spoils(40f).Worth(16f, 2f, 6f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.76f, 0.23f, 0.42f)).Describe("Seven metres, and it still flinches at flies."));
        a.Add(Material("stone", "Toadstone", HarvestMaterialKind.Other, HarvestMethod.Organs, "venom").From("head").Count().Rare(0.5f, 6).Hard(0.6f, 6).Worth(140f, 0.05f, 16f, 4).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("bound_toxin", 2f, 0.9f).Tint(Tone(0.45f, 0.35f, 0.2f)).Describe("Worn as a ring it turns warm beside poison. Worn by a poisoner it is always warm."));
        Essence(a, "core", "Core of ten thousand poisons", "belly", 110f, "venom", 9f, Tone(0.72f, 0.94f, 0.23f), "Masters have swallowed it to become immune. Some of them did.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData BlackTortoise()
    {
        HarvestAnatomyData a = GiantTurtle();
        a.id = "black_tortoise";
        a.displayName = "Black tortoise";
        a.mass = 3200f;
        a.referenceHeight = 2.6f;
        a.description = "Keeper of the north: one of them is the tortoise and one is the snake. It is the snake that breathes ice. Cut that, and talk to the other.";
        a.mobTypes = new List<string> { "Black Tortoise", "Hyeonmu", "Genbu" };
        a.hideColor = Tone(0.23f, 0.27f, 0.32f);
        a.hairColor = Tone(0.54f, 0.88f, 0.96f);
        a.toughness = 1.6f;
        a.Resist(ElementType.Ice, 1f);
        a.Resist(ElementType.Water, 0.9f);
        a.Resist(ElementType.Fire, -0.2f);
        a.regions.Add(Region("serpent", 0f, 0.6f, 0.5f, 0.3f, 0.2f).Armor(0.25f).Band(0.7f, 1f, 0f, 0.7f).Mult(0.7f).Named("Serpent's body").Parts("Neck2").Drawn(0.08f, 0.45f, 0.02f, 0.62f, 0.05f, 0.82f, 0.2f, 0.92f, 0.42f, 0.92f, 0.42f, 0.86f, 0.22f, 0.85f, 0.11f, 0.77f, 0.09f, 0.62f, 0.13f, 0.5f));
        a.regions.Add(Region("serpent_head", 0f, 0.2f, 0.5f, 0.1f, 0.4f).Band(0.85f, 1f, 0.35f, 0.8f).Weak(1.5f).React(HarvestRegionReaction.Stagger).Named("Serpent's head").Parts("Head2").Drawn(0.42f, 0.85f, 0.48f, 0.84f, 0.58f, 0.87f, 0.57f, 0.92f, 0.48f, 0.95f, 0.42f, 0.93f));
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Turtle", "Black tortoise");
        a.Add(Material("fangs", "Fang of the north", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("serpent_head", 2).Count().Hard(0.5f).Worth(85f, 0.1f, 13f, 4).Tint(Ivory).Describe("What it bites goes to sleep until spring."));
        a.Add(Material("serpent_scales", "Serpent scale of the north", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("serpent", 8).Count().Hard(0.45f).Worth(18f, 0.1f, 7f, 3).Tint(Tone(0.24f, 0.35f, 0.45f)));
        a.Add(Material("black_ice", "Black ice", HarvestMaterialKind.Other, HarvestMethod.Trophies, "antler").From("shell", 6).Count().Hard(0.45f).Worth(44f, 0.7f, 10f, 4).Uses(HarvestUse.Crafting | HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("starfrost_essence", 0.8f, 0.8f).Tint(a.hairColor).Describe("From the bottom of the north. It has never seen the sun and would rather not."));
        Essence(a, "deep", "Silence of the deep water", "serpent", 250f, "starfrost_essence", 6f, Tone(0.45f, 0.8f, 0.95f), "Hold it to your ear. Nothing. Beautiful, isn't it?", tier: 5);
        return a;
    }

    public static HarvestAnatomyData Imugi()
    {
        HarvestAnatomyData a = GiantSerpent();
        a.id = "imugi";
        a.displayName = "Imugi";
        a.mass = 540f;
        a.referenceHeight = 0.75f;
        a.description = "Nine hundred and ninety-nine years in the cold water. One more, and a witness, and it will be a dragon. You could simply say so.";
        a.mobTypes = new List<string> { "Imugi", "Lesser Dragon", "River Serpent" };
        a.hideColor = Tone(0.16f, 0.42f, 0.47f);
        a.hairColor = Tone(0.23f, 0.75f, 0.7f);
        a.toughness = 1.35f;
        a.Resist(ElementType.Water, 1f);
        a.Resist(ElementType.Lightning, -0.4f);
        a.materials.RemoveAll(m => m.id == "musk_gland");
        foreach (HarvestMaterial m in a.materials)
        {
            m.displayName = m.displayName.Replace("Snakeskin", "Imugi skin").Replace("Snake ", "Imugi ").Replace("Serpent ", "Imugi ");
            m.value *= 4f;
        }
        a.Add(Material("barbels", "Golden whisker", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("head", 2).Count().Hard(0.3f).Worth(64f, 0.1f, 10f, 4).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.91f, 0.78f, 0.38f)).Describe("It feels rain two days before the rain does."));
        a.Add(Material("nubs", "Horn that never came", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("head", 2).Count().Hard(0.4f).Worth(52f, 0.3f, 9f, 4).Tint(Tone(0.91f, 0.86f, 0.69f)).Describe("A year short."));
        a.Add(Material("fins", "River silk", HarvestMaterialKind.Hide, HarvestMethod.Trophies, "membrane").From("body", 4).From("neck", 2).Count().Hard(0.4f).Worth(30f, 0.3f, 8f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor).Describe("Never wet, and always cool."));
        Essence(a, "wish", "Nine hundred years of wanting", "neck", 210f, "draconic_ichor", 5f, Tone(0.6f, 1f, 0.9f), "It is nearly a dragon. So, if you drink it, are you.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData AzureDragon()
    {
        HarvestAnatomyData a = Imugi();
        a.id = "azure_dragon";
        a.displayName = "Azure dragon";
        a.mass = 1900f;
        a.referenceHeight = 2.3f;
        a.description = "Keeper of the east, lord of rain. It has no wings; nobody has told it that it needs any. Bring rubber boots and an apology.";
        a.mobTypes = new List<string> { "Azure Dragon", "Cheongryong", "Eastern Dragon" };
        a.hideColor = Tone(0.12f, 0.44f, 0.69f);
        a.hairColor = Tone(0.18f, 0.75f, 0.69f);
        a.toughness = 1.7f;
        a.resistances.Clear();
        a.Resist(ElementType.Water, 1f);
        a.Resist(ElementType.Lightning, 1f);
        a.Resist(ElementType.Poison, 0.5f);
        a.materials.RemoveAll(m => m.id == "nubs" || m.id == "wish" || m.id == "venom_gland");
        foreach (HarvestMaterial m in a.materials)
        {
            m.displayName = m.displayName.Replace("Imugi", "Azure dragon").Replace("River silk", "Cloud silk");
            m.value *= 2.2f;
        }
        foreach (string id in new[] { "body", "neck", "tail" })
            a.Region(id).armor = 0.45f;
        foreach (string pair in new[] { "foreleg", "hindleg" })
            foreach (string side in new[] { "l", "r" })
            {
                bool left = side == "l", fore = pair == "foreleg";
                float x = (fore ? 0.66f : 0.4f) + (left ? 0f : 0.05f);
                a.regions.Add(Region($"{pair}_{side}", 0f, 0.1f, 0.4f, 0.3f, 0f).Armor(0.3f).Band(0f, 0.45f, fore ? 0.5f : 0.1f, fore ? 1f : 0.5f).Side(left ? BodySide.Left : BodySide.Right, 0.4f).Mult(0.5f).Named($"{(left ? "Left" : "Right")} {(fore ? "foreleg" : "hindleg")}")
                    .Parts($"{(left ? "Left" : "Right")}{(fore ? "Foreleg" : "Hindleg")}").Drawn(x, 0.4f, x + 0.04f, 0.4f, x + 0.07f, 0.24f, x + 0.03f, 0.2f, x + 0.01f, 0.28f));
            }
        a.Add(Material("claws", "Azure claw", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").From("foreleg_l", 3).From("foreleg_r", 3).From("hindleg_l", 3).From("hindleg_r", 3).Count().Hard(0.5f).Worth(40f, 0.2f, 9f, 4).Tint(Tone(0.96f, 0.89f, 0.7f)).Describe("It never stood on them."));
        a.Add(Material("antlers", "Dragon's antler", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "antler").From("head", 2).Count().Hard(0.5f, 8).Worth(260f, 1.5f, 24f, 5).Uses(HarvestUse.Alchemy | HarvestUse.Trade | HarvestUse.Trophy).Alchemy("wyrmblood_essence", 1.5f, 0.8f).Tint(Tone(0.91f, 0.72f, 0.28f)).Describe("Emperors have had it ground into soup. They died of other things."));
        Gear(a, "pearl", "Pearl of rain", "foreleg_r", 1, 900f, 0.5f, Tone(1f, 0.94f, 0.85f), "Wish for rain and it rains. Wish for anything else and it also rains.", tier: 5).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        Essence(a, "storm", "Monsoon", "body", 420f, "storm_essence", 12f, Tone(0.55f, 0.85f, 1f), "A whole season, folded small. Open it in a dry country.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData GiantCentipede()
    {
        HarvestAnatomyData a = GreatSpider();
        a.id = "giant_centipede";
        a.displayName = "Giant centipede";
        a.mass = 150f;
        a.referenceHeight = 0.55f;
        a.description = "It knows forty-two ways to walk and uses them all at the same time. Cut it in two and mind both ends.";
        a.mobTypes = new List<string> { "Giant Centipede", "Centipede", "Thousand-legged Worm" };
        a.hideColor = Tone(0.23f, 0.13f, 0.19f);
        a.hairColor = Tone(0.88f, 0.48f, 0.12f);
        a.toughness = 1.15f;
        a.Resist(ElementType.Poison, 0.8f);
        a.Resist(ElementType.Ice, -0.3f);
        a.materials.RemoveAll(m => m.id == "silk_gland" || m.id == "book_lungs" || m.id == "egg_sac");
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Spider", "Centipede").Replace("spider", "centipede");
        a.Region("thorax").Named("Front half").Parts("Body", "Neck", "Thorax", "Chest", "Torso", "Back");
        a.Region("abdomen").Named("Rear half").Parts("Tail", "Abdomen");
        string[] which = { "First", "Second", "Third", "Last" };
        for (int i = 0; i < 4; i++)
            foreach (string side in new[] { "l", "r" })
                a.Region($"leg{i + 1}_{side}").Named($"{which[i]} five {(side == "l" ? "left" : "right")} legs");
        a.Material("plates").Describe("Red at the edges. Armour made of it is light, and turns when you do.");
        a.Add(Material("antennae", "Centipede antenna", HarvestMaterialKind.Other, HarvestMethod.Trophies, "tendon").From("head", 2).Count().Hard(0.3f).Worth(14f, 0.1f, 5f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor).Describe("It twitches towards anything that is warm and has stopped running."));
        Essence(a, "core", "Thousand-year core", "thorax", 72f, "vigorine", 3f, Tone(1f, 0.6f, 0.25f), "Young heroes fall into a cave, eat one and come out invincible. It is usually the cave that gets them.", 0.6f, 4);
        return a;
    }

    public static HarvestAnatomyData Dokkaebi()
    {
        HarvestAnatomyData a = Folk("dokkaebi", "Dokkaebi", 230f, 2.05f, "bear", 2.4f, 1.2f, Tone(0.24f, 0.49f, 0.56f), Tone(0.78f, 0.25f, 0.12f), DarkMeat, "It will wrestle you for your life, your wallet or a bowl of buckwheat jelly. Push it to the right: it always falls to the right.", "Dokkaebi", "Tokkaebi");
        a.Resist(ElementType.Dark, 0.5f);
        a.Resist(ElementType.Holy, -0.3f);
        HornsOf(a, "Dokkaebi horn", 1, 52f, Tone(0.91f, 0.82f, 0.54f), "Rub it and somewhere a pot boils over.", 3);
        TeethOf(a, "Dokkaebi fang", 2, 14f);
        Gear(a, "club", "Wishing club", "arm_r", 1, 190f, 6f, Tone(0.88f, 0.68f, 0.24f), "Strike the ground and ask for gold. It comes from your neighbour's house.", tier: 4);
        Gear(a, "purse", "Silk purse", "pelvis", 1, 30f, 0.2f, Tone(0.72f, 0.2f, 0.23f), "Full of other people's luck.", tier: 2);
        Gear(a, "loincloth", "Tiger loincloth", "belly", 1, 24f, 1f, Tone(0.91f, 0.58f, 0.18f), "The tiger lost. To the right.", tier: 2);
        Essence(a, "foxlight", "Blue goblin fire", "chest", 66f, "umbral_essence", 2.5f, Tone(0.4f, 0.75f, 1f), "It was a broom once. They are all something, once.", tier: 3);
        return a;
    }

    // ================================================================== people
    public static HarvestAnatomyData BloodCultist()
    {
        HarvestAnatomyData a = Fighter("blood_cultist", "Blood cultist", 74f, 1.9f, 1.05f, 0.05f, Tone(0.79f, 0.66f, 0.58f), Tone(0.48f, 0.05f, 0.1f), "The sect teaches nine ways to use a pint of blood. Do not let him start on yours.", "Blood Cultist", "Blood Sect Disciple");
        Gear(a, "mask", "Weeping mask", "head", 1, 34f, 0.3f, Tone(0.94f, 0.92f, 0.86f), "Nobody in the sect has seen another's face. That is how they sleep.", tier: 3);
        Gear(a, "sabres", "Crescent sabre", "arm_r", 1, 42f, 1.3f, Tone(0.7f, 0.72f, 0.75f), "It is never quite dry.", tier: 3).From("arm_l");
        Gear(a, "robe", "Crimson robe", "chest", 1, 18f, 1.6f, Tone(0.48f, 0.05f, 0.1f), "It was white, when he joined.", tier: 2);
        Gear(a, "manual", "Blood art manual, volume three", "belly", 1, 95f, 0.4f, Tone(0.35f, 0.08f, 0.1f), "Volumes one and two are not for sale. Neither was this.", 0.35f, 4);
        Gear(a, "boots", "Silent boots", "leg_l", 1, 7f, 0.5f, Tone(0.1f, 0.08f, 0.1f), "Cloth soles.").From("leg_r");
        Essence(a, "bloodqi", "Blood qi", "chest", 52f, "sanguine_essence", 2.5f, Tone(0.88f, 0.1f, 0.16f), "It circles in the vial, always the same way round.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData SwordMaster()
    {
        HarvestAnatomyData a = Fighter("sword_master", "Sword master", 70f, 1.85f, 1.35f, 0f, Tone(0.82f, 0.66f, 0.53f), Tone(0.93f, 0.95f, 0.95f), "He came down from the mountain to ask one question. Bow. Put the sword down. Listen to the question.", "Sword Master", "Sword Saint", "Wandering Swordsman");
        Gear(a, "sword", "Sword without a name", "arm_r", 1, 380f, 1.1f, Tone(0.86f, 0.89f, 0.92f), "He never told anybody what it was called. It answers anyway.", tier: 5).Uses(HarvestUse.Crafting | HarvestUse.Trade | HarvestUse.Trophy);
        Gear(a, "hat", "Bamboo hat", "head", 1, 6f, 0.3f, Tone(0.8f, 0.69f, 0.43f), "It has kept off forty years of rain, and several arrows.");
        Gear(a, "jade", "Jade ring of the clear stream", "pelvis", 1, 90f, 0.1f, Tone(0.29f, 0.75f, 0.54f), "Show it at a certain gate. Do not say where you found it.", tier: 4);
        Gear(a, "robe", "White robe", "chest", 1, 22f, 1.4f, Tone(0.93f, 0.95f, 0.95f), "Not one stain. That was not luck.", tier: 2);
        Gear(a, "manual", "A page on breathing", "belly", 1, 160f, 0.02f, Tone(0.92f, 0.88f, 0.75f), "It says: in, and then out. He studied it for eleven years.", 0.5f, 5);
        Essence(a, "qi", "Sixty years of practice", "chest", 220f, "tempered_essence", 7f, Tone(0.75f, 0.93f, 1f), "It is clear, it is heavy, and it does not belong to you.", tier: 5);
        return a;
    }

    public static HarvestAnatomyData NightAssassin()
    {
        HarvestAnatomyData a = Fighter("night_assassin", "Night assassin", 64f, 1.75f, 1f, 0.05f, Tone(0.76f, 0.6f, 0.49f), Tone(0.14f, 0.15f, 0.19f), "You are reading this, so it was not you. This time.", "Night Assassin", "Assassin", "Shadow Killer");
        Gear(a, "daggers", "Night dagger", "arm_r", 1, 36f, 0.6f, Tone(0.68f, 0.71f, 0.75f), "Blackened, except for the edge.", tier: 3).From("arm_l");
        a.Add(Material("darts", "Throwing knife", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("chest", 5).Count().Hard(0.15f).Worth(5f, 0.1f, 3f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.37f, 0.39f, 0.43f)).Describe("Balanced for somebody left-handed. That is worth knowing."));
        Gear(a, "scarf", "Red scarf", "neck", 1, 12f, 0.2f, Tone(0.62f, 0.1f, 0.14f), "The only thing anybody has ever seen.", tier: 2);
        Gear(a, "order", "Sealed order", "belly", 1, 44f, 0.02f, Tone(0.85f, 0.78f, 0.62f), "A name, a date and a price. The price is insulting.", 0.6f, 3);
        a.Add(Material("vial", "Little blue vial", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("pelvis", 2).Count().Hard(0.25f).Worth(26f, 0.05f, 7f, 3).Fragile().Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("somnine", 2f, 0.9f).Tint(Tone(0.35f, 0.6f, 0.9f)).Describe("One drop on the sleeve. They look asleep. They are not asleep."));
        Gear(a, "wraps", "Climbing wraps", "leg_l", 1, 4f, 0.2f, Tone(0.24f, 0.26f, 0.31f), "No wall has complained.").From("leg_r");
        return a;
    }

    public static HarvestAnatomyData GoldenMonk()
    {
        HarvestAnatomyData a = Fighter("golden_monk", "Golden monk", 190f, 2.15f, 1.7f, 0.5f, Tone(0.85f, 0.64f, 0.29f), Tone(0.78f, 0.32f, 0.12f), "A hundred and eight beads, one meal a day, and nobody has ever moved him. Wait until the gold fades, and then apologise.", "Golden Monk", "Iron Body Monk", "Vajra Monk");
        a.Resist(ElementType.Holy, 0.8f);
        a.Resist(ElementType.Dark, 0.4f);
        a.Resist(ElementType.Poison, 0.5f);
        a.Region("neck").armor = 0.2f;
        a.Add(Material("beads", "Prayer bead", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("neck", 9).Count().Hard(0.15f).Worth(8f, 0.3f, 3f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.35f, 0.16f, 0.1f)).Describe("Each one is worn smooth by a different worry."));
        Gear(a, "robe", "Saffron robe", "chest", 1, 14f, 1.8f, Tone(0.78f, 0.32f, 0.12f), "Patched. Every patch has a name embroidered on the back.", tier: 2);
        Gear(a, "bands", "Training band", "arm_l", 1, 20f, 8f, Tone(0.94f, 0.75f, 0.29f), "He wore them to slow himself down.", tier: 3).From("arm_r");
        Gear(a, "sandals", "Straw sandal", "leg_l", 1, 1f, 0.2f, Tone(0.8f, 0.7f, 0.45f), "He was not wearing them. He was carrying them, for somebody.").From("leg_r");
        Essence(a, "vajra", "Diamond breath", "belly", 180f, "tempered_essence", 6f, Tone(1f, 0.86f, 0.45f), "Strike the bottle with a hammer. Go on.", tier: 5);
        return a;
    }
}
