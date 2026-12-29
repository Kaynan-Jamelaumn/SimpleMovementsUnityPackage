using System.Collections.Generic;

/// <summary>
/// The everyday things the game knows, and what the things standing about turn out to be. A project changes them, and adds its own, in
/// its <see cref="GoodsTable"/>.
/// </summary>
public static class GoodsDefaults
{
    /// <summary>The built-in things (fresh copies).</summary>
    public static List<Good> Goods() => new List<Good>
    {
        // ---- food
        new Good("bread", "Loaf of Bread", GoodKind.Food, 0.5f, 2f, "A round loaf, a little hard by now.", food: 14f),
        new Good("cheese_wheel", "Wheel of Cheese", GoodKind.Food, 2f, 12f, "A whole wheel, but for the slice somebody cut out of it.", 5, 30f, across: 2),
        new Good("cheese", "Piece of Cheese", GoodKind.Food, 0.25f, 2f, "A wedge of hard yellow cheese.", food: 8f),
        new Good("ham", "Smoked Ham", GoodKind.Food, 2.5f, 14f, "It has hung in the smoke for a winter.", 5, 36f, stamina: 5f, across: 2),
        new Good("roast_leg", "Roast Leg", GoodKind.Food, 0.4f, 3f, "A roasted leg of something. Best not to ask of what.", food: 16f, stamina: 5f),
        new Good("fish", "Smoked Fish", GoodKind.Food, 0.4f, 3f, "Salted, smoked, and good for months.", food: 14f),
        new Good("pear", "Pear", GoodKind.Food, 0.2f, 1.2f, "Soft and sweet.", 20, 6f, 2f),
        new Good("plum", "Plum", GoodKind.Food, 0.1f, 1f, "Dark, sweet and a little sour.", 20, 4f, 2f),
        new Good("berries", "Wild Berries", GoodKind.Food, 0.1f, 1f, "Small, red and sour.", 20, 5f, 3f),
        new Good("mushroom", "Brown Mushroom", GoodKind.Food, 0.1f, 1.2f, "Good in a soup, and not bad raw.", 20, 5f),
        new Good("truffle", "Cave Truffle", GoodKind.Food, 0.1f, 14f, "It grows where no light has ever been. Cooks pay well for it.", 20, 6f, stamina: 4f),
        new Good("great_egg", "Great Egg", GoodKind.Food, 1.6f, 9f, "As big as a head, from the nest of something that will look for it.", 5, 24f, across: 2, up: 2),
        new Good("dried_meat", "Dried Meat", GoodKind.Food, 0.15f, 2f, "Tough and salty, and it keeps for ever.", 20, 11f, -2f),
        new Good("nuts", "Handful of Nuts", GoodKind.Food, 0.2f, 1.5f, "They keep for a long journey.", 20, 7f, stamina: 3f),
        new Good("stew", "Bowl of Stew", GoodKind.Food, 0.7f, 4f, "Thick, brown and still warm.", 5, 22f, 6f, warmth: 5f, leaves: "bowl"),
        new Good("pickles", "Jar of Pickles", GoodKind.Food, 0.9f, 4f, "Cabbage, carrots and beans in vinegar.", 5, 16f, leaves: "jar"),
        new Good("jam", "Jar of Berry Jam", GoodKind.Food, 0.7f, 5f, "Berries and honey, boiled down to something thick and dark.", 5, 12f, stamina: 8f, leaves: "jar"),
        new Good("healing_herb", "Healing Herb", GoodKind.Food, 0.05f, 4f, "Chewed raw it closes small wounds.", 20, health: 10f),
        new Good("rare_herb", "Rare Herb", GoodKind.Food, 0.05f, 16f, "Its flower shines in the dark. Eaten, it mends more than a healer can.", 20, health: 45f),

        // ---- drink
        new Good("ale", "Tankard of Ale", GoodKind.Drink, 0.7f, 2.5f, "Brown ale, a little flat.", 5, 3f, 14f, leaves: "tankard"),
        new Good("wine", "Bottle of Wine", GoodKind.Drink, 1.2f, 9f, "Red wine from a warmer country.", 5, 0f, 20f, stamina: 6f, warmth: 3f, leaves: "empty_bottle", up: 2),
        new Good("water_jug", "Jug of Water", GoodKind.Drink, 1.8f, 2.5f, "Cool, clear water.", 5, 0f, 25f, leaves: "jug"),
        new Good("milk_jug", "Jug of Milk", GoodKind.Drink, 1.8f, 4f, "This morning's milk.", 5, 8f, 18f, leaves: "jug"),

        // ---- plates, pots and bottles
        new Good("tankard", "Tankard", GoodKind.Tableware, 0.3f, 1.5f, "Staves and a handle. It leaks a little."),
        new Good("wooden_plate", "Wooden Plate", GoodKind.Tableware, 0.25f, 0.8f, "Full of the cuts of old knives."),
        new Good("clay_plate", "Clay Plate", GoodKind.Tableware, 0.4f, 1f, "Plain, and chipped at the edge."),
        new Good("copper_plate", "Copper Plate", GoodKind.Tableware, 0.5f, 4f, "Beaten copper, gone brown."),
        new Good("silver_plate", "Silver Plate", GoodKind.Valuable, 0.5f, 14f, "A coat of arms is scratched into the back."),
        new Good("gold_plate", "Golden Plate", GoodKind.Valuable, 0.9f, 48f, "Too soft to eat from, and never meant for it."),
        new Good("knife", "Table Knife", GoodKind.Tableware, 0.1f, 1.5f, "Too blunt to be of any use in a fight."),
        new Good("spoon", "Spoon", GoodKind.Tableware, 0.05f, 0.8f, "It has been bent, and bent back again."),
        new Good("bowl", "Wooden Bowl", GoodKind.Tableware, 0.25f, 1f, "Turned from one piece of wood."),
        new Good("metal_bowl", "Brass Bowl", GoodKind.Tableware, 0.7f, 6f, "It rings when it is struck."),
        new Good("jug", "Clay Jug", GoodKind.Tableware, 0.8f, 2f, "For water, milk or ale."),
        new Good("jar", "Clay Jar", GoodKind.Tableware, 0.5f, 1.5f, "Whatever was in it, it smells of it still."),
        new Good("metal_jar", "Brass Jar", GoodKind.Tableware, 1.1f, 9f, "Heavy, with a narrow neck."),
        new Good("vase", "Vase", GoodKind.Tableware, 0.9f, 8f, "Glazed, with a ring of gold round its belly."),
        new Good("empty_bottle", "Empty Bottle", GoodKind.Tableware, 0.4f, 1f, "Green glass. A little of the wine is left in the bottom.", up: 2),
        new Good("empty_flask", "Empty Flask", GoodKind.Tableware, 0.15f, 3f, "Thin glass. Every alchemist breaks a dozen of them a year."),
        new Good("mortar", "Mortar and Pestle", GoodKind.Tool, 1.2f, 8f, "Stone, with green in its pores."),
        new Good("pan", "Frying Pan", GoodKind.Tableware, 1.2f, 5f, "Black from years of bacon.", 5, across: 2),
        new Good("cooking_pot", "Cooking Pot", GoodKind.Tableware, 2.4f, 10f, "Copper, and big enough for a family of four.", 5, across: 2, up: 2),
        new Good("basket", "Basket", GoodKind.Tableware, 0.5f, 2f, "Woven from willow.", 5, across: 2, up: 2),
        new Good("brass_goblet", "Brass Goblet", GoodKind.Tableware, 0.4f, 6f, "From a distance it looks like gold."),
        new Good("silver_goblet", "Silver Goblet", GoodKind.Valuable, 0.4f, 16f, "Lords drank from it. Now there is dust in it."),
        new Good("gold_goblet", "Golden Goblet", GoodKind.Valuable, 0.6f, 45f, "Heavier than it looks."),

        // ---- light
        new Good("candle", "Candle", GoodKind.Light, 0.1f, 0.6f, "Tallow and a wick.", 20),
        new Good("brass_candlestick", "Brass Candlestick", GoodKind.Light, 0.8f, 8f, "Wax has run down its side.", 5, up: 2),
        new Good("silver_candlestick", "Silver Candlestick", GoodKind.Valuable, 0.8f, 20f, "It stood on a better table once.", 5, up: 2),
        new Good("gold_candlestick", "Golden Candlestick", GoodKind.Valuable, 1.5f, 52f, "From an altar. Somebody will miss it.", 5, up: 2),
        new Good("oil_lamp", "Oil Lamp", GoodKind.Light, 0.7f, 8f, "Brass, with a little oil left in it.", 5),
        new Good("lantern", "Lantern", GoodKind.Light, 1.2f, 12f, "Iron and glass, with a handle that squeaks.", 5, up: 2),

        // ---- tools
        new Good("hammer", "Hammer", GoodKind.Tool, 1f, 6f, "The handle is worn to the shape of somebody's hand.", 5, up: 2),
        new Good("saw", "Hand Saw", GoodKind.Tool, 0.8f, 8f, "Its teeth want sharpening.", 5, up: 2),
        new Good("chisel", "Chisel", GoodKind.Tool, 0.3f, 3f, "Good steel in an ash handle."),
        new Good("plane", "Carpenter's Plane", GoodKind.Tool, 0.9f, 9f, "Curls of wood are still caught in its mouth.", 5, across: 2),
        new Good("tongs", "Smith's Tongs", GoodKind.Tool, 1.1f, 7f, "Black from the fire.", 5, up: 2),
        new Good("compasses", "Pair of Compasses", GoodKind.Tool, 0.15f, 9f, "For measuring the way across a map."),
        new Good("compass", "Compass", GoodKind.Tool, 0.2f, 14f, "Down here its needle turns and turns."),
        new Good("spectacles", "Spectacles", GoodKind.Tool, 0.05f, 12f, "One glass is cracked."),
        new Good("quill", "Ink and Quill", GoodKind.Tool, 0.15f, 4f, "The ink has not dried up yet."),
        new Good("seal", "Brass Seal", GoodKind.Tool, 0.1f, 7f, "Whoever has it can sign for someone else."),
        new Good("rope", "Coil of Rope", GoodKind.Tool, 1.5f, 5f, "Twenty paces of hemp.", 5, across: 2, up: 2),
        new Good("broom", "Broom", GoodKind.Tool, 0.8f, 1.5f, "Whoever swept here gave up long ago.", 5, up: 3),
        new Good("mop", "Mop", GoodKind.Tool, 0.9f, 1.5f, "There is not enough water in the world.", 5, up: 3),
        new Good("cog", "Cogwheel", GoodKind.Curio, 0.3f, 3f, "Some machine misses it."),

        // ---- worth something
        new Good("gold_ring", "Gold Ring", GoodKind.Valuable, 0.01f, 26f, "A name is engraved on the inside, worn away.", 20),
        new Good("pearls", "String of Pearls", GoodKind.Valuable, 0.05f, 40f, "Warm to the touch.", 5),
        new Good("pearl", "Pearl", GoodKind.Valuable, 0.01f, 28f, "It took a clam a hundred years.", 20),
        new Good("great_pearl", "Great Pearl", GoodKind.Valuable, 0.3f, 90f, "As big as a fist, and it glows by itself.", 5),
        new Good("ruby", "Cut Ruby", GoodKind.Valuable, 0.01f, 22f, "Red as a coal.", 20),
        new Good("sapphire", "Cut Sapphire", GoodKind.Valuable, 0.01f, 20f, "Blue as deep water.", 20),
        new Good("emerald", "Cut Emerald", GoodKind.Valuable, 0.01f, 20f, "Green as young leaves.", 20),
        new Good("amethyst", "Cut Amethyst", GoodKind.Valuable, 0.01f, 9f, "Violet. It is said to keep one sober.", 20),
        new Good("diamond", "Cut Diamond", GoodKind.Valuable, 0.01f, 38f, "A spark in every corner.", 20),
        new Good("great_gem", "Great Gem", GoodKind.Valuable, 0.4f, 140f, "All the light of a mountain in one stone.", 1),
        new Good("golden_mask", "Golden Mask", GoodKind.Valuable, 1.1f, 95f, "Nobody knows any more whose face it was.", 1, up: 2),
        new Good("circlet", "Golden Circlet", GoodKind.Valuable, 0.4f, 60f, "Some small kingdom misses it.", 1),
        new Good("golden_idol", "Golden Idol", GoodKind.Valuable, 1.4f, 55f, "It holds out its hands for something.", 1, up: 2),
        new Good("stone_figurine", "Stone Figurine", GoodKind.Curio, 1f, 6f, "A hooded figure with folded hands.", 5, up: 2),
        new Good("ivory_elephant", "Ivory Elephant", GoodKind.Valuable, 0.4f, 30f, "Nobody here has ever seen such a beast.", 5),
        new Good("copper_cat", "Copper Cat", GoodKind.Valuable, 0.7f, 18f, "Its green eyes seem to follow you.", 5),
        new Good("crystal_obelisk", "Crystal Obelisk", GoodKind.Valuable, 0.6f, 34f, "Something moves in its tip.", 5, up: 2),

        // ---- whatever else lies about
        new Good("skull", "Skull", GoodKind.Curio, 0.8f, 2f, "Somebody misses it.", 5),
        new Good("dice", "Pair of Dice", GoodKind.Curio, 0.02f, 1.5f, "Bone. One of them always falls on the six.", 20),
        new Good("cards", "Playing Cards", GoodKind.Curio, 0.05f, 3f, "The ace is marked."),
        new Good("horseshoe", "Horseshoe", GoodKind.Curio, 0.4f, 2f, "For luck, as long as its ends point up."),
        new Good("shell", "Sea Shell", GoodKind.Curio, 0.1f, 1.5f, "One can hear the sea in it.", 20),
        new Good("starfish", "Starfish", GoodKind.Curio, 0.1f, 2f, "Dry and rough.", 20),
        new Good("lute", "Lute", GoodKind.Curio, 1.4f, 26f, "Two strings are missing.", 1, up: 3),
        new Good("flute", "Flute", GoodKind.Curio, 0.2f, 7f, "Elder wood, smooth from use.", 5),
        new Good("horn", "Hunting Horn", GoodKind.Curio, 0.5f, 9f, "It can be heard a mile away.", 5, across: 2),
        new Good("feather", "Feather", GoodKind.Curio, 0.01f, 1f, "Long and grey.", 20),
    };

    // What is in the bottles of a room depends on nobody's plan but the cook's: mostly little of worth, now and then a surprise.
    /// <summary>The things that stand about in the built-in models, and what they turn out to be (fresh copies).</summary>
    public static List<LooseThing> Things() => new List<LooseThing>
    {
        new LooseThing("mug", "Empty Tankard", ("tankard", 1f)),
        new LooseThing("full_mug", "Full Tankard", ("ale", 1f)),
        new LooseThing("bottle", "Corked Bottle", ("wine", 46f), ("empty_bottle", 20f), ("potion:honey_mead#0", 10f), ("ingredient:vinegar", 8f), ("ingredient:lamp_oil", 8f), ("ingredient:grain_spirit", 8f)),
        new LooseThing("open_bottle", "Open Bottle", ("empty_bottle", 75f), ("wine", 25f)),
        new LooseThing("flask", "Alchemist's Flask", ("empty_flask", 34f), ("ingredient:spring_water", 24f), ("potion:healing_draught#0", 9f), ("potion:mana_potion#0", 7f), ("potion:vigor_draught#0", 6f),
            ("potion:calming_tonic#0", 4f), ("potion:antidote#0", 4f), ("potion:rime_draught#0", 2f), ("potion:salamander_draught#0", 2f), ("ingredient:turpentine", 4f), ("ingredient:holy_water", 4f)),
        new LooseThing("jar", "Jar", ("jar", 34f), ("pickles", 20f), ("jam", 12f), ("ingredient:honey", 9f), ("ingredient:rock_salt", 7f), ("ingredient:bear_tallow", 6f), ("ingredient:sage_leaves", 6f), ("ingredient:fire_pepper", 6f)),
        new LooseThing("open_jar", "Open Jar", ("jar", 1f)),
        new LooseThing("urn", "Burial Urn", ("craftstock:Supply:bone_ash", 60f), ("jar", 32f), ("gold_ring", 8f)),
        new LooseThing("jug", "Jug", ("water_jug", 42f), ("jug", 38f), ("milk_jug", 20f)),
        new LooseThing("paper", "Sheet of Paper", ("tome:Dispatch", 4f), ("tome:Stocktaking", 3f), ("tome:Prayer", 2f), ("tome:Decree", 2f)),
        new LooseThing("decree", "Notice on a Wall", ("tome:Decree", 3f), ("tome:Dispatch", 1f)),
        new LooseThing("map", "Map", ("tome:Chart", 1f)),
        new LooseThing("scroll", "Rolled Sheet", ("tome:Chart", 4f), ("tome:Dispatch", 3f), ("tome:Decree", 2f), ("tome:StarChart", 2f), ("tome:Prayer", 2f)),
        new LooseThing("apple", "Apple", ("agri:produce/apple", 1f)),
        new LooseThing("grapes", "Grapes", ("agri:produce/grape", 1f)),
        new LooseThing("carrot", "Carrot", ("agri:produce/carrot", 1f)),
        new LooseThing("cabbage", "Cabbage", ("agri:produce/cabbage", 1f)),
        new LooseThing("potato", "Potato", ("agri:produce/potato", 1f)),
        new LooseThing("tomato", "Tomato", ("agri:produce/tomato", 1f)),
        new LooseThing("cloth", "Roll of Cloth", ("craftstock:Hide:linen_cloth", 5f), ("craftstock:Hide:wool_cloth", 4f), ("craftstock:Hide:canvas", 3f), ("craftstock:Hide:cotton_cloth", 2f), ("craftstock:Hide:velvet", 0.5f), ("craftstock:Hide:silk_cloth", 0.5f)),
        new LooseThing("yarn", "Ball of Yarn", ("craftstock:Supply:wool_yarn", 3f), ("craftstock:Supply:coarse_wool_yarn", 3f), ("craftstock:Supply:coarse_linen_yarn", 1f)),
        new LooseThing("hide", "Stretched Hide", ("craftstock:Hide:deer", 4f), ("craftstock:Hide:cow", 3f), ("craftstock:Hide:boar", 2f), ("craftstock:Hide:wolf", 1f)),
        new LooseThing("bucket", "Bucket", ("agri:water/bucket", 1f)),
        new LooseThing("magnifier", "Magnifying Glass", ("agri:instr/magnifier", 1f)),
        new LooseThing("firewood", "Split Log", ("craftstock:Fuel:firewood", 1f)),
        new LooseThing("coal", "Lump of Coal", ("craftstock:Fuel:coal", 1f)),
        new LooseThing("iron_ore", "Iron Ore", ("craftstock:Ore:hematite", 3f), ("craftstock:Ore:magnetite", 2f), ("craftstock:Ore:bog_iron", 1f)),
        new LooseThing("copper_ore", "Copper Ore", ("craftstock:Ore:malachite", 3f), ("craftstock:Ore:chalcopyrite", 2f)),
        new LooseThing("silver_ore", "Silver Ore", ("craftstock:Ore:galena", 3f), ("craftstock:Ore:native_silver", 1f)),
        new LooseThing("gold_ore", "Gold Ore", ("craftstock:Ore:gold_quartz", 1f)),
        new LooseThing("crystal", "Crystal", ("craftstock:Gem:rock_crystal", 7f), ("craftstock:Gem:amethyst", 2f), ("craftstock:Gem:citrine", 1f), ("ingredient:moon_crystal", 1f)),
        new LooseThing("iron_bar", "Iron Bar", ("craftstock:Metal:Wrought iron", 1f)),
        new LooseThing("copper_bar", "Copper Bar", ("craftstock:Metal:Copper", 1f)),
        new LooseThing("bronze_bar", "Bronze Bar", ("craftstock:Metal:Bronze", 1f)),
        new LooseThing("silver_bar", "Silver Bar", ("craftstock:Metal:Sterling silver", 1f)),
        new LooseThing("gold_bar", "Gold Bar", false, ("craftstock:Metal:Gold", 1f)),
        new LooseThing("gold_coins", "Gold Coins", ("money:gold", 1f)),
        new LooseThing("silver_coins", "Silver Coins", ("money:silver", 1f)),
        new LooseThing("copper_coins", "Copper Coins", ("money:copper", 1f)),

        // What grows. The same flower may turn out to be one herb or another: what it is, is seen before it is picked.
        new LooseThing("red_flower", "Red Flower", ("ingredient:poppy_pod", 4f), ("ingredient:rose_petals", 3f), ("ingredient:dragontongue", 2f)),
        new LooseThing("yellow_flower", "Yellow Flower", ("ingredient:sunpetal", 4f), ("agri:produce/marigold", 3f), ("ingredient:dragontongue", 1f)),
        new LooseThing("white_flower", "White Flower", ("ingredient:chamomile", 6f), ("ingredient:moonbloom", 1f), ("ingredient:windchime_seeds", 1f)),
        new LooseThing("blue_flower", "Blue Flower", ("ingredient:lavender", 6f), ("ingredient:frostmint", 1f), ("ingredient:starlight_lotus", 0.5f)),
        new LooseThing("red_berries", "Red Berries", ("berries", 5f), ("ingredient:wakeberries", 2f)),
        new LooseThing("dark_berries", "Dark Berries", ("ingredient:dreamshade_berries", 3f), ("ingredient:nightshade", 2f), ("berries", 1f)),
        new LooseThing("wild_mushroom", "Brown Mushroom", ("mushroom", 1f)),
        new LooseThing("toadstool", "Spotted Toadstool", ("ingredient:embercap", 1f), ("mushroom", 2f)),
        new LooseThing("shelf_fungus", "Shelf Fungus", ("mushroom", 3f), ("ingredient:glowcap_mushroom", 1f)),
        new LooseThing("glowing_mushroom", "Glowing Mushroom", ("ingredient:glowcap_mushroom", 1f)),
        new LooseThing("moss", "Cushion of Moss", ("ingredient:troll_moss", 5f), ("ingredient:bloodmoss", 1f)),
        new LooseThing("poison_bloom", "Feeler with a Drop", ("ingredient:snakeweed_root", 1f), ("ingredient:nightshade", 2f)),
        new LooseThing("dried_herbs", "Bundle of Herbs", ("ingredient:sage_leaves", 3f), ("ingredient:chamomile", 2f), ("ingredient:lavender", 2f), ("ingredient:stinging_nettle", 2f), ("ingredient:wormwood", 1f), ("ingredient:frostmint", 1f)),
        new LooseThing("honeycomb", "Honeycomb", ("ingredient:honey", 3f), ("ingredient:beeswax", 1f)),
        new LooseThing("brood_eggs", "Brood Eggs", ("ingredient:brood_eggs", 1f)),

        // Arms on racks and walls are decoration until somebody says which weapons of the project they are.
        new LooseThing("pickaxe", "Pickaxe", false),
        new LooseThing("sword", "Sword", false),
        new LooseThing("axe", "Axe", false),
        new LooseThing("mace", "Mace", false),
        new LooseThing("spear", "Spear", false),
        new LooseThing("shield", "Shield", false),
        new LooseThing("helmet", "Helmet", false),
        new LooseThing("arrows", "Arrows", false),
    };

    /// <summary>What a coin of a kind is worth in the project's money: gold, silver, copper.</summary>
    public static float CoinValue(string metal) => metal == "silver" ? 0.25f : metal == "copper" ? 0.1f : 1f;
}
