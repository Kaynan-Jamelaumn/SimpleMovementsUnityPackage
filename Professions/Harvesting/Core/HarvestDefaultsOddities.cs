using System.Collections.Generic;
using UnityEngine;
using static HarvestBuild;

/// <summary>
/// The bodies of everything in the creature collection that is neither beast nor folk: eyes, brains, plants that walk, pumpkins
/// that burn, and the people of the mushroom king. Most are built from a body that is already there; what is theirs alone is written out.
/// </summary>
public static partial class HarvestDefaults
{
    /// <summary>The anatomies of slimes' neighbours and of the garden (fresh copies; <see cref="Anatomies"/> has them too).</summary>
    public static List<HarvestAnatomyData> Oddities() => new List<HarvestAnatomyData>
    {
        GiantEye(), BrainCreature(), ManEater(), Mandrake(), CactusMan(), PumpkinMan(), JackOLantern(), WorldTree(),
        Puffball(), MushroomKing(), MushroomKnight(), Sporebound(), TruffleHog(),
    };

    // ================================================================== building blocks
    private static readonly Color Green = new Color(0.36f, 0.58f, 0.3f), Pulp = new Color(0.78f, 0.86f, 0.52f), Rind = new Color(0.91f, 0.5f, 0.12f);

    /// <summary>A region drawn with an outline of its own, from pairs of x and y.</summary>
    private static HarvestRegion Drawn(this HarvestRegion r, params float[] xy)
    {
        r.drawShape = HarvestDrawShape.Outline;
        r.outline = new List<Vector2>();
        for (int i = 0; i + 1 < xy.Length; i += 2) r.outline.Add(new Vector2(xy[i], xy[i + 1]));
        return r;
    }

    /// <summary>A plant on two legs: no blood to speak of, no bones; afraid of fire, fond of water.</summary>
    private static HarvestAnatomyData Plant(string id, string name, float mass, float height, float tough, float armor, Color skin, Color hair, Color flesh, string text, params string[] types)
    {
        HarvestAnatomyData a = New(id, name, HarvestBodyPlan.Biped, mass, height, 10, 14, text, types);
        a.hideColor = skin;
        a.hairColor = hair;
        a.meatColor = flesh;
        a.toughness = tough;
        a.Resist(ElementType.Fire, -0.5f);
        a.Resist(ElementType.Water, 0.5f);
        a.Resist(ElementType.Poison, 0.5f);
        a.regions = LifelessBiped(armor, 1.4f);
        foreach (HarvestRegion r in a.regions)
        {
            r.bone = 0f;
            r.meat = 1f;
        }
        return a;
    }

    /// <summary>A vine on each side, with a name for the one that is cut off.</summary>
    private static void Vines(HarvestAnatomyData a, float tough, params float[] left)
    {
        var right = (float[])left.Clone();
        for (int i = 0; i < right.Length; i += 2) right[i] = 1f - right[i];
        a.regions.Add(Region("vine_l", 0f, 0.3f, 0f, 0f, 0f).Armor(tough).Band(0.3f, 0.7f).Side(BodySide.Left, 0.5f).Mult(0.6f).React(HarvestRegionReaction.Slow).Named("Left vine").Parts("LeftVine", "LeftArm").Drawn(left));
        a.regions.Add(Region("vine_r", 0f, 0.3f, 0f, 0f, 0f).Armor(tough).Band(0.3f, 0.7f).Side(BodySide.Right, 0.5f).Mult(0.6f).React(HarvestRegionReaction.Slow).Named("Right vine").Parts("RightVine", "RightArm").Drawn(right));
    }

    private static HarvestMaterial Fruit(HarvestAnatomyData a, string id, string name, string region, float low, float high, float value, float food, Color tint, string text, string unit = "chunk") =>
        a.Add(Material(id, name, HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From(region).Yield(low, high, unit).Hard(0.25f).Spoils(120f).Worth(value, 0.7f, 3f + value).Food(food).Tint(tint).Describe(text));

    // ================================================================== what looks, and what thinks
    public static HarvestAnatomyData GiantEye()
    {
        HarvestAnatomyData a = New("giant_eye", "Giant eye", HarvestBodyPlan.Amorphous, 210f, 1.9f, 8, 8, "It does not blink first. It has eight more that take turns. Arrows, at the big one, and do not let it aim.", "Giant Eye", "Evil Eye", "Floating Eye");
        a.hideColor = Tone(0.66f, 0.28f, 0.31f);
        a.hairColor = Tone(0.43f, 0.16f, 0.23f);
        a.meatColor = Tone(0.78f, 0.42f, 0.4f);
        a.toughness = 1.15f;
        a.Resist(ElementType.Dark, 0.5f);
        a.Resist(ElementType.Holy, -0.4f);
        a.regions = new List<HarvestRegion>
        {
            Region("body", 1f, 1.5f, 0f, 0f, 1f).Armor(0.3f).Pelt(0.1f, 0.1f, 0.8f, 0.8f).Band(0f, 1f).Named("Leathery back").Parts("Body", "Torso", "Chest", "Back", "Belly").Drawn(0.3f, 0.2f, 0.55f, 0.16f, 0.72f, 0.28f, 0.8f, 0.5f, 0.74f, 0.7f, 0.56f, 0.84f, 0.34f, 0.82f, 0.18f, 0.68f, 0.13f, 0.46f, 0.18f, 0.3f),
            Region("eye", 0f, 0.1f, 0f, 0f, 1f).Band(0.3f, 0.7f, 0.6f, 1f).Weak(2.1f).React(HarvestRegionReaction.Stagger).Named("The eye").Parts("Eye", "Head", "Eyes").Drawn(0.62f, 0.34f, 0.76f, 0.36f, 0.86f, 0.5f, 0.76f, 0.64f, 0.62f, 0.66f, 0.55f, 0.5f),
            Region("tail", 0f, 0.5f, 0f, 0.4f, 0f).Band(0f, 0.3f, 0f, 0.5f).Mult(0.7f).Named("Nerve").Parts("Tail", "LeftLeg", "RightLeg").Drawn(0.3f, 0.19f, 0.2f, 0.1f, 0.12f, 0.02f, 0.3f, 0.05f, 0.46f, 0.15f),
        };
        string[] which = { "Crown", "Upper", "Side", "Lower" };
        float[] foot = { 0.34f, 0.24f, 0.17f, 0.16f }, top = { 0.84f, 0.77f, 0.66f, 0.5f };
        for (int i = 0; i < 4; i++)
            foreach (BodySide side in new[] { BodySide.Left, BodySide.Right })
            {
                bool left = side == BodySide.Left;
                string l = left ? "l" : "r", name = left ? "Left" : "Right";
                float x = foot[i], y = top[i], dx = 0.03f - 0.05f * i, dy = 0.15f - 0.04f * i; // it leans further out the lower it sits
                float X(float v) => left ? v : 0.92f - v;
                a.regions.Add(Region($"stalk{i + 1}_{l}", 0f, 0.1f, 0f, 0f, 0.4f).Band(0.55f, 1f).Side(side, 0.4f).Mult(0.5f).React(HarvestRegionReaction.Stagger).Named($"{which[i]} stalk ({name.ToLowerInvariant()})")
                    .Parts($"{name}Stalk{i + 1}").Drawn(X(x - 0.02f), y - 0.03f, X(x + dx * 0.6f - 0.03f), y + dy * 0.7f, X(x + dx - 0.01f), y + dy, X(x + dx + 0.03f), y + dy * 0.9f, X(x + 0.03f), y));
            }
        a.Add(Material("hide", "Eyelid leather", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("body").Yield(1f, 1f, "sheet").Hard(0.5f, 6).Spoils(200f).Worth(64f, 4f, 15f, 3).PlainHide().Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor).Describe("It closes by itself when the light is bright. Tentmakers pay double."));
        a.Add(Material("lens", "Great lens", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("eye").Count().Hard(0.75f, 12).Worth(170f, 1.6f, 24f, 4).Fragile().Uses(HarvestUse.Crafting | HarvestUse.Trade | HarvestUse.Trophy).Tint(Tone(0.95f, 0.75f, 0.3f)).Describe("As wide as a shield and clear as a spring. An astronomer will weep."));
        a.Add(Material("jelly", "Bright jelly", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("eye", 2).Count().Hard(0.5f, 4).Container(Containers.Vial).Spoils(90f).TakeWithin(30f).Worth(28f, 0.4f, 9f, 3).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 1.2f, 0.7f).Tint(Tone(0.95f, 0.92f, 0.85f)).Describe("A drop in each eye, and you see in the dark. And what is in it."));
        a.Add(Material("small_eyes", "Lesser eye", HarvestMaterialKind.Organ, HarvestMethod.Trophies, "gland").From("stalk1_l").From("stalk1_r").From("stalk2_l").From("stalk2_r").From("stalk3_l").From("stalk3_r").From("stalk4_l").From("stalk4_r").Count().Hard(0.45f).Spoils(60f).Worth(14f, 0.1f, 6f, 2).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(Tone(0.94f, 0.69f, 0.18f)).Describe("Each was good at something. This one could tell when you were lying."));
        a.Add(Material("nerve", "Optic nerve", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon").From("tail").Count().Hard(0.5f).Worth(16f, 0.2f, 7f, 2).Tint(Tone(0.85f, 0.55f, 0.5f)).Describe("A bowstring of it always points at what you meant."));
        Essence(a, "look", "The look", "body", 92f, "mana_essence", 3.5f, Tone(1f, 0.72f, 0.2f), "Kept in a closed box. Something in the box looks back.", 1f, 4);
        return a;
    }

    public static HarvestAnatomyData BrainCreature()
    {
        HarvestAnatomyData a = GreatSpider();
        a.id = "brain_creature";
        a.displayName = "Brain creature";
        a.mass = 130f;
        a.referenceHeight = 1.2f;
        a.description = "Somebody thought so hard that it got up and left. It knows what you are about to do. Do something stupid.";
        a.mobTypes = new List<string> { "Brain Creature", "Walking Brain", "Mind Crawler" };
        a.hideColor = Tone(0.85f, 0.56f, 0.58f);
        a.hairColor = Tone(0.62f, 0.29f, 0.37f);
        a.meatColor = Tone(0.84f, 0.6f, 0.6f);
        a.materials.RemoveAll(m => m.id == "plates" || m.id == "fangs" || m.id == "venom_gland" || m.id == "silk_gland" || m.id == "egg_sac" || m.id == "book_lungs");
        a.Resist(ElementType.Dark, 0.4f);
        a.Resist(ElementType.Lightning, -0.4f);
        a.Region("thorax").Weak(1.7f).React(HarvestRegionReaction.Stagger).Named("Brain").Parts("Brain", "Thorax", "Chest", "Torso", "Back");
        a.Region("thorax").armor = 0f;
        a.Region("abdomen").Named("Underside").Parts("Body", "Abdomen", "Belly");
        a.Region("abdomen").armor = 0.1f;
        a.regions.Add(Region("tail", 0f, 0.4f, 0f, 0.5f, 0f).Band(0f, 0.5f, 0f, 0.3f).Mult(0.6f).React(HarvestRegionReaction.Slow).Named("Brain stem").Parts("Tail").Drawn(0.14f, 0.4f, 0.06f, 0.28f, 0.0f, 0.3f, 0.02f, 0.46f, 0.06f, 0.38f, 0.14f, 0.48f));
        a.Region("head").Named("Eyes and feelers").Parts("Head", "Eyes", "Jaw");
        foreach (HarvestRegion r in a.regions)
            if (r.displayName != null) r.displayName = r.displayName.Replace(" leg", " limb");
        HarvestMaterial heart = a.Material("heart");
        heart.displayName = "Small grey heart";
        heart.Describe("It has one. It was surprised too.");
        a.Material("legs").displayName = "Pale leg meat";
        a.Material("legs").Describe("Boneless. It twitches in the pan when somebody lies.");
        a.Add(Material("lobes", "Brain lobe", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("thorax", 2).Count().Hard(0.65f, 8).Spoils(50f).TakeWithin(35f).Worth(70f, 1.2f, 16f, 4).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 2.5f, 0.7f).Tint(a.hideColor).Describe("Warm. If you hold it you remember a street you never walked down."));
        a.Add(Material("spinal", "Spinal cord", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon").From("tail").Count().Hard(0.5f).Worth(18f, 0.3f, 7f, 2).Tint(Ivory).Describe("It finishes your knots for you."));
        Essence(a, "idea", "A finished thought", "head", 78f, "mana_essence", 3f, Tone(0.6f, 0.95f, 1f), "Nobody has understood it yet. Everyone agrees that it is brilliant.", 0.7f, 4);
        return a;
    }

    // ================================================================== the garden
    public static HarvestAnatomyData ManEater()
    {
        HarvestAnatomyData a = GreatSpider();
        a.id = "maneater";
        a.displayName = "Man-eating plant";
        a.mass = 340f;
        a.referenceHeight = 2.3f;
        a.description = "Somebody fed it once. Stay out of reach of the vines, or cut them; burn it if you can.";
        a.mobTypes = new List<string> { "Man-eating Plant", "Maneater", "Carnivorous Plant" };
        a.hideColor = Tone(0.44f, 0.6f, 0.24f);
        a.hairColor = Tone(0.76f, 0.16f, 0.42f);
        a.meatColor = Pulp;
        a.materials.Clear();
        a.Resist(ElementType.Fire, -0.6f);
        a.Resist(ElementType.Water, 0.5f);
        a.Resist(ElementType.Poison, 0.8f);
        a.Region("head").Weak(1.5f).React(HarvestRegionReaction.Stagger).Named("The mouth").Parts("Head", "Jaw", "Eyes");
        a.Region("head").armor = 0f;
        a.Region("thorax").Weak(1.3f).Named("Stem").Parts("Neck", "Thorax", "Chest", "Torso", "Throat");
        a.Region("thorax").armor = 0.1f;
        a.Region("abdomen").Named("Bulb").Parts("Body", "Abdomen", "Belly");
        a.Region("abdomen").armor = 0.2f;
        foreach (HarvestRegion r in a.regions)
            if (r.displayName != null) r.displayName = r.displayName.Replace(" leg", " root");
        Vines(a, 0.1f, 0.42f, 0.62f, 0.3f, 0.86f, 0.12f, 0.98f, 0.08f, 0.92f, 0.24f, 0.78f, 0.34f, 0.58f);
        a.Add(Material("fangs", "Trap tooth", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 14).Count().Hard(0.45f).Worth(6f, 0.1f, 4f, 2).Tint(Ivory).Describe("It is a thorn, really. It does not matter much, from the inside."));
        a.Add(Material("petals", "Red lobe", HarvestMaterialKind.Hide, HarvestMethod.Trophies, "membrane").From("head", 2).Count().Hard(0.5f).Spoils(200f).Worth(38f, 2.5f, 11f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor).Describe("Waterproof, soft, and it still closes if you tickle it. Do not make a hat of it."));
        Fruit(a, "bulb", "Bulb flesh", "abdomen", 6f, 11f, 2f, 16f, Tone(0.86f, 0.8f, 0.7f), "Like onion, and like whoever it ate last.");
        a.Add(Material("nectar", "Sweet nectar", HarvestMaterialKind.Blood, HarvestMethod.Organs, "gland").From("thorax", 2).Count().Hard(0.35f).Container(Containers.Vial).TakeWithin(40f).Spoils(400f).Worth(17f, 0.3f, 6f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("restorative_essence", 1.2f, 0.7f).Tint(Tone(0.85f, 0.94f, 0.63f)).Describe("It smells of whatever you want most."));
        a.Add(Material("rope", "Living vine", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon").From("vine_l").From("vine_r").Count().Hard(0.4f).Worth(13f, 0.6f, 6f, 2).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Green).Describe("Rope that holds on by itself."));
        a.Add(Material("acid", "Digestive juice", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("abdomen", 2).Count().Hard(0.6f, 6).Container(Containers.Vial).Spoils(200f).Worth(32f, 0.4f, 11f, 3).Fragile().Hazard().Tint(Venom).Alchemy("venom", 3f, 0.8f).Describe("It takes the boots last."));
        a.Add(Material("seed", "Hungry seed", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("abdomen", 2).Count().Rare(0.6f, 4).Hard(0.3f).Worth(44f, 0.1f, 9f, 3).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(Tone(0.4f, 0.16f, 0.24f)).Describe("It bit the last owner. Plant it a long way from the house."));
        return a;
    }

    public static HarvestAnatomyData Mandrake()
    {
        HarvestAnatomyData a = Plant("mandrake", "Mandrake", 9f, 0.8f, 0.9f, 0f, Tone(0.78f, 0.6f, 0.39f), Green, Tone(0.94f, 0.88f, 0.74f), "A root with a face. Pull it up and it tells everybody. Stuff your ears first, and have a dog do it.", "Mandrake", "Mandragora");
        a.Region("head").Weak(1.5f);
        a.regions.Add(Region("leaves", 0f, 0.3f, 0f, 0f, 0f).Band(0.95f, 1f).Mult(0.3f).Named("Leaves").Parts("Leaves").Drawn(0.44f, 0.97f, 0.3f, 0.99f, 0.24f, 0.93f, 0.4f, 0.96f, 0.5f, 0.92f, 0.6f, 0.96f, 0.76f, 0.93f, 0.7f, 0.99f, 0.56f, 0.97f));
        Fruit(a, "root", "Mandrake root", "chest", 1f, 2f, 24f, 4f, a.meatColor, "Sliced thin it is a cure, sliced thick it is a funeral. The apothecary will weigh it twice.", "slice").Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mandragorin", 2f, 0.8f);
        a.Add(Material("leaves", "Mandrake leaf", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("leaves", 7).Count().Hard(0.15f).Spoils(200f).Worth(4f, 0.03f, 3f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("somnine", 0.6f, 0.7f).Tint(Green).Describe("Under the pillow, for deep sleep. One leaf."));
        a.Add(Material("flower", "Purple bell", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("leaves", 3).Count().Hard(0.2f).Spoils(100f).Worth(11f, 0.02f, 4f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(Tone(0.48f, 0.29f, 0.75f)).Describe("It rings, if you are the one it was meant for."));
        a.Add(Material("berries", "Love apple", HarvestMaterialKind.Other, HarvestMethod.Trophies, "gland").From("leaves", 3).Count().Hard(0.2f).Spoils(120f).Worth(9f, 0.05f, 4f, 2).Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(Tone(0.94f, 0.52f, 0.16f)).Describe("One makes you dream, two make you dance, three make you a cautionary tale."));
        Essence(a, "scream", "Bottled scream", "head", 36f, "mana_essence", 1.5f, Tone(0.95f, 0.9f, 0.7f), "Do not take the cork out to see whether it is still in there.", 0.6f, 3);
        return a;
    }

    public static HarvestAnatomyData CactusMan()
    {
        HarvestAnatomyData a = Plant("cactus_man", "Cactus man", 260f, 2f, 1.1f, 0.15f, Tone(0.31f, 0.54f, 0.29f), Tone(0.91f, 0.25f, 0.54f), Pulp, "It stood by the road for two hundred years and then it had had enough of the road. Gloves.", "Cactus Man", "Cactus", "Saguaro");
        a.Resist(ElementType.Fire, 0.3f);
        a.Resist(ElementType.Ice, -0.6f);
        a.Add(Material("skin", "Cactus skin", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("chest").Yield(1f, 1f, "sheet").Hard(0.55f, 4).Spoils(400f).Worth(16f, 5f, 9f, 2).PlainHide().Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hideColor).Describe("Keeps water in and everything else out. Take the spines off first. No, all of them."));
        a.Region("chest").hide = 1f;
        Fruit(a, "pulp", "Cactus heart", "belly", 7f, 12f, 1.6f, 12f, Pulp, "More water than a well, in a country without wells.");
        a.Add(Material("water", "Cactus water", HarvestMaterialKind.Blood, HarvestMethod.Organs, "gland").From("chest", 3).From("pelvis").Count().Hard(0.25f).Container(Containers.Vial).TakeWithin(40f).Spoils(300f).Worth(5f, 0.3f, 3f).Food(6f).Uses(HarvestUse.Alchemy | HarvestUse.Food | HarvestUse.Trade).Alchemy("restorative_essence", 0.5f, 0.7f).Tint(Tone(0.8f, 0.95f, 0.8f)).Describe("Cool at noon. People have been born because of it."));
        a.Add(Material("spines", "Cactus spine", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "quill").From("arm_l", 6).From("arm_r", 6).From("chest", 8).Count().Hard(0.3f).Worth(1.5f, 0.01f, 2f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Ivory).Describe("Needles, for people who sew leather and for people who sew people."));
        a.Add(Material("flower", "Night flower", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("head", 3).Count().Hard(0.2f).Spoils(60f).Worth(18f, 0.04f, 6f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Tint(a.hairColor).Describe("It opens once. It was waiting for somebody."));
        a.Add(Material("figs", "Red fig", HarvestMaterialKind.Meat, HarvestMethod.Trophies, "gland").From("head", 4).Count().Hard(0.2f).Spoils(80f).Worth(3f, 0.1f, 3f).Food(7f).Tint(Tone(0.78f, 0.16f, 0.23f)).Describe("Sweet, and full of small hard opinions."));
        return a;
    }

    public static HarvestAnatomyData PumpkinMan()
    {
        HarvestAnatomyData a = Plant("pumpkin_man", "Pumpkin man", 48f, 2f, 0.95f, 0f, Rind, Tone(0.29f, 0.25f, 0.32f), Tone(0.96f, 0.72f, 0.3f), "A scarecrow that changed sides. Break the head: the rest of him is straw and bad intentions.", "Pumpkin Man", "Pumpkinman", "Scarecrow");
        a.Region("head").Weak(1.9f).React(HarvestRegionReaction.Stagger).Named("Pumpkin");
        Fruit(a, "pumpkin", "Pumpkin flesh", "head", 2f, 4f, 2f, 14f, a.meatColor, "It makes a very good soup. The soup smiles.", "slice");
        a.Add(Material("seeds", "Grinning seed", HarvestMaterialKind.Other, HarvestMethod.Organs, "venom").From("head", 6).Count().Hard(0.2f).Worth(3f, 0.02f, 3f).Food(2f).Uses(HarvestUse.Food | HarvestUse.Alchemy | HarvestUse.Trade).Tint(Tone(0.95f, 0.9f, 0.72f)).Describe("Every one has a small face. Sow them in rows and sleep with the door shut."));
        a.Add(Material("straw", "Bundle of straw", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("chest", 3).From("leg_l").From("leg_r").Count().Hard(0.1f).Worth(0.6f, 0.4f, 1f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(Tone(0.85f, 0.72f, 0.38f)).Describe("It rustles when nobody moves it."));
        Gear(a, "scythe", "Scarecrow's scythe", "arm_r", 1, 34f, 2.4f, Tone(0.66f, 0.68f, 0.7f), "It has cut wheat, and then it got ideas.", tier: 2);
        Gear(a, "coat", "Somebody's best coat", "chest", 1, 9f, 1.5f, a.hairColor, "In the pocket: a list of names, and yours is last.");
        Essence(a, "candle", "Autumn light", "head", 46f, "ember_spirit", 2f, Tone(1f, 0.82f, 0.3f), "It burns without wax until the first of November.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData JackOLantern()
    {
        HarvestAnatomyData a = New("jack_o_lantern", "Jack-o'-lantern", HarvestBodyPlan.Amorphous, 30f, 1.3f, 6, 6, "Refused at both doors, and given one coal to see by. Do not follow the light. Break the pumpkin and it goes out.", "Jack-o-lantern", "Jack-o'-lantern", "Jack O'Lantern", "Will-o'-the-wisp");
        a.hideColor = Rind;
        a.hairColor = Tone(0.36f, 0.48f, 0.21f);
        a.meatColor = Tone(0.97f, 0.74f, 0.34f);
        a.toughness = 0.9f;
        a.Resist(ElementType.Fire, 0.9f);
        a.Resist(ElementType.Dark, 0.5f);
        a.Resist(ElementType.Holy, -0.5f);
        a.Resist(ElementType.Water, -0.4f);
        a.regions = new List<HarvestRegion>
        {
            Region("pumpkin", 0f, 1.5f, 0f, 0f, 1f).Armor(0.1f).Pelt(0.1f, 0.1f, 0.8f, 0.8f).Band(0f, 1f).Weak(1.3f).React(HarvestRegionReaction.Stagger).Named("Pumpkin").Parts("Head", "Body", "Torso", "Chest", "Belly", "Eyes").Drawn(0.3f, 0.26f, 0.5f, 0.2f, 0.7f, 0.26f, 0.82f, 0.45f, 0.78f, 0.68f, 0.62f, 0.8f, 0.38f, 0.8f, 0.22f, 0.68f, 0.18f, 0.45f),
        };
        Vines(a, 0f, 0.2f, 0.42f, 0.1f, 0.34f, 0.02f, 0.44f, 0.05f, 0.5f, 0.12f, 0.42f, 0.19f, 0.5f);
        Fruit(a, "pumpkin", "Scorched pumpkin", "pumpkin", 2f, 4f, 2f, 14f, a.meatColor, "Roasted from the inside. All it needs is salt, and somebody braver than you to try it first.", "slice");
        a.Add(Material("seeds", "Grinning seed", HarvestMaterialKind.Other, HarvestMethod.Organs, "venom").From("pumpkin", 5).Count().Hard(0.2f).Worth(3f, 0.02f, 3f).Food(2f).Uses(HarvestUse.Food | HarvestUse.Alchemy | HarvestUse.Trade).Tint(Tone(0.95f, 0.9f, 0.72f)));
        a.Add(Material("tendril", "Marsh tendril", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon").From("vine_l").From("vine_r").Count().Hard(0.3f).Worth(4f, 0.2f, 3f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(a.hairColor));
        Essence(a, "coal", "Jack's coal", "pumpkin", 54f, "umbral_essence", 2f, Tone(0.55f, 1f, 0.69f), "It will light you home. Not your home.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData WorldTree()
    {
        HarvestAnatomyData a = Treeman();
        a.id = "world_tree";
        a.displayName = "World tree";
        a.mass = 26000f;
        a.referenceHeight = 10.5f;
        a.description = "A seedling of the one that holds up the sky. Axes tickle. There is a light in the hollow of its chest: if you must, aim there, and be sorry.";
        a.mobTypes = new List<string> { "World Tree", "Yggdrasil", "Elder Tree" };
        a.hideColor = Tone(0.66f, 0.59f, 0.47f);
        a.hairColor = Tone(0.24f, 0.6f, 0.48f);
        a.toughness = 1.9f;
        a.Resist(ElementType.Holy, 0.8f);
        a.Resist(ElementType.Dark, -0.3f);
        a.regions.Add(Region("heartlight", 0f, 0f, 0f, 0f, 1f).Band(0.42f, 0.56f, 0.5f, 1f).Weak(2.2f).React(HarvestRegionReaction.Stagger).Named("The light in the hollow").Parts("Heart", "Core").Drawn(0.47f, 0.6f, 0.53f, 0.6f, 0.55f, 0.65f, 0.5f, 0.7f, 0.45f, 0.65f));
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Treeman ", "World tree ").Replace("Heartwood", "Worldwood");
        a.Material("bark").Worth(160f, 60f, 24f, 4).Describe("There is writing in the furrows. It is older than writing.");
        a.Material("wood").Worth(48f, 30f, 12f, 4).Describe("A ship of it cannot sink and a door of it cannot be forced. There is only so much.");
        a.Material("sap").Worth(60f, 0.6f, 12f, 4).Alchemy("restorative_essence", 3f, 0.8f);
        HarvestMaterial acorns = a.Material("acorns");
        acorns.displayName = "Lantern fruit";
        acorns.Worth(55f, 0.3f, 12f, 4).Food(40f).Uses(HarvestUse.Food | HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("vital_essence", 2f, 0.8f).Tint(Tone(1f, 0.78f, 0.29f)).Describe("Eat one and you are not hungry for a week, nor old for a day.");
        HarvestMaterial heart = a.Material("heart");
        heart.displayName = "Heart of the world";
        heart.sources.Clear();
        heart.From("heartlight").Worth(1400f, 4f, 60f, 5).Alchemy("vital_essence", 9f, 0.8f).Tint(Tone(1f, 0.89f, 0.48f)).Describe("It beats once an hour. Put it in the ground. Please.");
        return a;
    }

    // ================================================================== the people of the mushroom king
    /// <summary>One of the mushroom folk under a name of its own.</summary>
    private static HarvestAnatomyData Cap(string id, string name, float mass, float height, float worth, Color hat, string text, params string[] types)
    {
        HarvestAnatomyData a = MushroomFolk();
        a.id = id;
        a.displayName = name;
        a.mass = mass;
        a.referenceHeight = height;
        a.description = text;
        a.mobTypes = new List<string>(types);
        a.hairColor = hat;
        foreach (HarvestMaterial m in a.materials) m.value *= worth;
        return a;
    }

    public static HarvestAnatomyData Puffball()
    {
        HarvestAnatomyData a = Cap("puffball", "Puffball", 14f, 0.9f, 1f, Tone(0.66f, 0.41f, 0.23f), "A mouthful of spores with feet. Kill it from a distance, or upwind, or not at all.", "Puffball", "Earthstar");
        a.hideColor = Tone(0.9f, 0.84f, 0.7f);
        a.toughness = 0.8f;
        a.Region("head").Named("Spout");
        a.Region("neck").Weak(1.4f).Named("Face");
        a.Region("chest").Weak(1.3f).Named("Belly full of spores");
        a.Material("cap").displayName = "Puffball slice";
        a.Material("cap").Describe("White all through: supper. Yellow inside: somebody else's supper.");
        a.Material("glowcap").sources.Clear();
        a.Material("glowcap").From("pelvis", 2);
        a.Material("glowcap").displayName = "Earthstar petal";
        a.Material("glowcap").Tint(Tone(0.85f, 0.63f, 0.39f)).Describe("It curls up when rain is coming. Cheaper than a barometer.");
        return a;
    }

    public static HarvestAnatomyData MushroomKing()
    {
        HarvestAnatomyData a = Cap("mushroom_king", "Mushroom king", 420f, 2.6f, 4f, Tone(0.64f, 0.1f, 0.18f), "Nobody crowned him. He grew it. The whole wood is listening through its feet, so make it quick.", "Mushroom King", "Myconid King", "Lord of the Spores");
        a.toughness = 1.35f;
        a.Region("neck").Weak(1.5f);
        a.Material("cap").Worth(18f, 1.2f, 9f, 3).Food(36f).Describe("The best thing you will ever fry. The wood goes quiet while you do.");
        Gear(a, "crown", "Golden chanterelle", "head", 9, 32f, 0.1f, Tone(0.9f, 0.7f, 0.24f), "Solid gold, and it smells of apricots.", tier: 4).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        Gear(a, "gem", "Dew of the first morning", "head", 1, 140f, 0.1f, Tone(0.22f, 0.85f, 0.69f), "A drop that never fell. It sat in the middle of the crown.", tier: 4).Uses(HarvestUse.Trade | HarvestUse.Trophy);
        Gear(a, "sceptre", "Toadstool sceptre", "arm_r", 1, 90f, 3f, Tone(0.64f, 0.1f, 0.18f), "It rules, and if it does not rule it is still a mace.", tier: 3);
        Essence(a, "memory", "The wood's memory", "belly", 120f, "vital_essence", 4f, Tone(0.86f, 0.95f, 0.7f), "One thread of it runs under every tree for a day's walk. It remembers your boots.", tier: 4);
        return a;
    }

    public static HarvestAnatomyData MushroomKnight()
    {
        HarvestAnatomyData a = Cap("mushroom_knight", "Mushroom knight", 85f, 1.7f, 1.6f, Tone(0.31f, 0.42f, 0.53f), "Sworn to the king under the hill, and to the hill. The hat is steel; the face under it is not.", "Mushroom Knight", "Myconid Knight", "Spore Guard");
        a.toughness = 1.15f;
        a.Region("head").armor = 0.6f;
        a.Region("chest").armor = 0.35f;
        a.Region("belly").armor = 0.3f;
        a.Region("neck").Weak(1.7f);
        Shield(a, "Bracket shield", 0.75f);
        Gear(a, "helm", "Banded cap", "head", 1, 42f, 2f, a.hairColor, "Half of it was forged. The other half agreed.", tier: 3);
        Gear(a, "bark", "Bark cuirass", "chest", 1, 26f, 4f, Tone(0.48f, 0.34f, 0.23f), "Lighter than it looks. It wants watering.", tier: 2);
        Gear(a, "briar", "Briar sword", "arm_r", 1, 48f, 1.2f, Tone(0.42f, 0.24f, 0.32f), "A single thorn. You would not like to meet the rose.", tier: 3);
        return a;
    }

    public static HarvestAnatomyData Sporebound()
    {
        HarvestAnatomyData a = Zombie();
        a.id = "sporebound";
        a.displayName = "Sporebound";
        a.mass = 72f;
        a.referenceHeight = 1.72f;
        a.description = "It asked him the way up, and he has been climbing ever since. Burn what is left. Do not breathe in while you do.";
        a.mobTypes = new List<string> { "Sporebound", "Fungal Zombie", "Cordyceps Host" };
        a.hideColor = Tone(0.55f, 0.59f, 0.53f);
        a.hairColor = Tone(0.35f, 0.88f, 0.78f);
        a.Resist(ElementType.Fire, -0.5f);
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Zombie ", "Sporebound ").Replace("Grave rot", "Spore rot");
        a.Add(Material("glowcap", "Corpse light", HarvestMaterialKind.Other, HarvestMethod.Trophies, "scale").From("head", 4).From("chest", 3).Count().Hard(0.3f).Worth(13f, 0.04f, 6f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 0.8f, 0.7f).Tint(a.hairColor).Describe("It grew out of a thought he had. The light leans towards other people."));
        a.Add(Material("brackets", "Ear fungus", HarvestMaterialKind.Meat, HarvestMethod.Trophies, "paw").From("head", 3).From("arm_l", 2).Count().Hard(0.25f).Spoils(90f).Worth(3f, 0.2f, 3f).Food(9f).Hazard().Tint(Tone(0.72f, 0.45f, 0.24f)).Describe("It is what it says. It was listening."));
        return a;
    }

    public static HarvestAnatomyData TruffleHog()
    {
        HarvestAnatomyData a = Boar();
        a.id = "truffle_hog";
        a.displayName = "Truffle hog";
        a.mass = 96f;
        a.referenceHeight = 1f;
        a.description = "Pigs looked for truffles for so long that in the end one of them was one. Cooks have died smiling.";
        a.mobTypes = new List<string> { "Truffle Hog", "Trufflehog", "Mushroom Boar" };
        a.hideColor = Tone(0.24f, 0.19f, 0.16f);
        a.hairColor = Tone(0.14f, 0.1f, 0.09f);
        a.Resist(ElementType.Poison, 0.5f);
        foreach (HarvestMaterial m in a.materials)
            m.displayName = m.displayName.Replace("Boar ", "Truffle hog ").Replace("Pork ", "Truffled pork ");
        HarvestMaterial hide = a.Material("hide");
        hide.displayName = "Truffle hide";
        hide.Worth(95f, 5f, 16f, 3).Tint(a.hideColor).Describe("Warty, black, and worth its weight. Shave it over eggs.");
        a.Add(Material("truffles", "Black truffle", HarvestMaterialKind.Other, HarvestMethod.Trophies, "gland").From("back", 4).From("haunch", 2).Count().Hard(0.3f).Spoils(150f).Worth(26f, 0.15f, 7f, 3).Food(10f).Uses(HarvestUse.Food | HarvestUse.Trade).Tint(a.hairColor).Describe("The size of an apple. Dukes have been poisoned for less, and with these."));
        a.Add(Material("caps", "Back mushroom", HarvestMaterialKind.Meat, HarvestMethod.Trophies, "paw").From("back", 6).Count().Hard(0.15f).Spoils(70f).Worth(2.5f, 0.1f, 3f).Food(8f).Tint(Tone(0.8f, 0.36f, 0.14f)).Describe("The yellow ones are good. The red ones are interesting."));
        return a;
    }
}
