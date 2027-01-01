using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What a fruit is as an item: its name, what it weighs and costs, what eating it does.</summary>
public sealed class FruitItemData
{
    public TreeFruit fruit;
    public int variety;
    /// <summary>"apple_red": its id is "fruit:apple_red".</summary>
    public string key;
    public string name, description;
    /// <summary>The plant of the farm it counts as ("apple"); its own key for the others.</summary>
    public string species;
    public float price, weight, food, drink, health, stamina, mana, warmth, calm;
    /// <summary>Its size in the hand, against its size in the world.</summary>
    public float inHand = 0.62f;
    public int cells = 1;
}

/// <summary>
/// The fruit of the trees and bushes as items. A fruit's item is the one its entry in the <see cref="FruitTreeSettings"/>
/// names (the package comes with an asset for each, with its model and picture); a fruit without one is made by the game, with
/// a model and a picture drawn from the same shapes the trees bear. Either way its id - "fruit:pear", "fruit:apple_red" -
/// finds it on every machine: in saves, chests, trades, on the ground and in a network session.
/// </summary>
public static class FruitItems
{
    public const string Prefix = "fruit:";

    private static readonly Dictionary<string, FruitItemData> byKey = new Dictionary<string, FruitItemData>(StringComparer.OrdinalIgnoreCase);
    private static readonly List<FruitItemData> all = Build();
    private static readonly Dictionary<string, ItemSO> made = new Dictionary<string, ItemSO>(StringComparer.OrdinalIgnoreCase);
    private static readonly Source source = new Source();
    private static GameObject root;
    private static Material[] materials;

    // Registered when anything first uses them (tools and Edit Mode too) and again before each play session.
    static FruitItems() => ItemDatabase.AddSource(source);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        made.Clear();
        root = null;
        materials = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterSource() => ItemDatabase.AddSource(source);

    private sealed class Source : IRuntimeItemSource
    {
        public bool Owns(string id) => id != null && id.StartsWith(Prefix, StringComparison.Ordinal);
        public ItemSO Find(string id) => Resolve(id);
        // Every machine makes the item of the id alone.
        public string Export(string id) => null;
        public ItemSO Import(string id, string definition) => Resolve(id);
    }

    /// <summary>Every fruit of the trees and bushes.</summary>
    public static IReadOnlyList<FruitItemData> All => all;

    /// <summary>What a fruit is as an item (null: it is none of a tree's or a bush's).</summary>
    public static FruitItemData Data(TreeFruit fruit, int variety)
    {
        FruitItemData first = null;
        foreach (FruitItemData d in all)
        {
            if (d.fruit != fruit)
                continue;
            if (d.variety == variety)
                return d;
            first ??= d;
        }
        return first;
    }

    /// <summary>"fruit:apple_red" (null: the fruit is none of a tree's or a bush's).</summary>
    public static string IdOf(TreeFruit fruit, int variety)
    {
        FruitItemData d = Data(fruit, variety);
        return d != null ? Prefix + d.key : null;
    }

    /// <summary>The item of a fruit: the project's own (Fruit Tree Settings), else one the game makes. Null: no such fruit.</summary>
    public static ItemSO Item(TreeFruit fruit, int variety)
    {
        ItemSO own = FruitTreeSettings.Instance.ItemOf(fruit, variety);
        if (own != null)
            return own;
        FruitItemData d = Data(fruit, variety);
        return d != null ? Made(d) : null;
    }

    /// <summary>The item of an id ("fruit:pear"); null for an unknown one.</summary>
    public static ItemSO Resolve(string id)
    {
        if (string.IsNullOrEmpty(id) || !id.StartsWith(Prefix, StringComparison.Ordinal) || !byKey.TryGetValue(id.Substring(Prefix.Length), out FruitItemData d))
            return null;
        // (Only a Fruit item carries the id: another item a project gives for this fruit has an id of its own.)
        return FruitTreeSettings.Instance.ItemOf(d.fruit, d.variety) is FruitItemSO own && own.Fruit == d.fruit && own.Variety == d.variety ? own : Made(d);
    }

    /// <summary>The name of a fruit ("Red Apple"), without making its item.</summary>
    public static string NameOf(TreeFruit fruit, int variety)
    {
        ItemSO own = FruitTreeSettings.Instance.ItemOf(fruit, variety);
        if (own != null)
            return string.IsNullOrWhiteSpace(own.Name) ? ((UnityEngine.Object)own).name : own.Name;
        return Data(fruit, variety)?.name ?? "";
    }

    // ------------------------------------------------------------------ made by the game

    private static ItemSO Made(FruitItemData d)
    {
        if (made.TryGetValue(d.key, out ItemSO known) && known != null)
            return known;
        var item = ScriptableObject.CreateInstance<FruitItemSO>();
        item.Setup(d, Picture(d), Model(d));
        item.hideFlags = HideFlags.DontSave;
        ((UnityEngine.Object)item).name = d.key;
        return made[d.key] = item;
    }

    private static Sprite Picture(FruitItemData d)
    {
        if (GameNet.NetAuthority.IsHeadless)
            return null;
        const int side = 128;
        var texture = new Texture2D(side, side, TextureFormat.RGBA32, false) { name = "Icon " + d.key, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        texture.SetPixels32(FruitIcon.Paint(d.fruit, d.variety, side));
        texture.Apply(false, true);
        Sprite icon = Sprite.Create(texture, new Rect(0f, 0f, side, side), new Vector2(0.5f, 0.5f), 100f);
        icon.name = texture.name;
        icon.hideFlags = HideFlags.DontSave;
        return icon;
    }

    /// <summary>What a fruit is drawn with: like a comic, with its line - or plainly lit, where the project has no such shader.</summary>
    private static Material[] Materials()
    {
        Material fruit = LowPolyTreeLooks.FruitMaterial(LowPolyTreeLooks.CreateFruitPalette(), LowPolyTreeFactory.CreateFruitEmissionTexture()), ink = LowPolyTreeLooks.FruitInkMaterial();
        if (fruit == null)
            fruit = LowPolyTreeFactory.CreateFruitMaterial(LowPolyTreeFactory.CreateFruitPaletteTexture(), emission: LowPolyTreeFactory.CreateFruitEmissionTexture());
        fruit.hideFlags = HideFlags.DontSave;
        if (ink == null)
            return new[] { fruit };
        ink.hideFlags = HideFlags.DontSave;
        return new[] { fruit, ink };
    }

    /// <summary>A template that is switched off (the item system makes copies of it): the fruit, a collider, an Item Pickable.</summary>
    private static GameObject Model(FruitItemData d)
    {
        if (root == null)
        {
            root = new GameObject("[Fruit]") { hideFlags = Application.isPlaying ? HideFlags.DontSave : HideFlags.HideAndDontSave };
            root.SetActive(false);
            if (Application.isPlaying)
                UnityEngine.Object.DontDestroyOnLoad(root);
        }
        if (materials == null || materials[0] == null)
            materials = Materials();
        var shape = new LowPolyFruitMesh();
        LowPolyFruitBuilder.BuildItem(shape, d.fruit, d.variety);
        var mesh = new Mesh { name = d.name, hideFlags = HideFlags.DontSave };
        LowPolyTreeFactory.FillFruitMesh(mesh, shape);
        var go = new GameObject(d.name);
        go.transform.SetParent(root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = materials;
        var box = go.AddComponent<BoxCollider>();
        box.center = mesh.bounds.center;
        box.size = Vector3.Max(mesh.bounds.size, Vector3.one * 0.05f);
        var pick = go.AddComponent<ItemPickable>();
        pick.quantity = 1;
        pick.spinInWorld = false;
        return go;
    }

    // ------------------------------------------------------------------ what they are

    private static List<FruitItemData> Build()
    {
        var list = new List<FruitItemData>
        {
            F(TreeFruit.Apple, 0, "apple_red", "Red Apple", "Crisp and sweet, and red where the sun reached it.", 1.4f, 0.18f, 7f, 2f, species: "apple"),
            F(TreeFruit.Apple, 1, "apple_green", "Green Apple", "Firm, juicy, and sharp enough to make the eyes water.", 1.3f, 0.18f, 6f, 3f, species: "apple"),
            F(TreeFruit.Apple, 2, "apple_golden", "Golden Apple", "Not of gold, only the colour of it. It tastes of honey.", 1.6f, 0.18f, 7f, 2f, species: "apple"),
            F(TreeFruit.Pear, 0, "pear", "Pear", "Soft, sweet, and running with juice.", 1.5f, 0.2f, 7f, 3f),
            F(TreeFruit.Cherry, 0, "cherries", "Cherries", "Two on one stalk. Mind the stones.", 0.9f, 0.04f, 3f, 1.5f),
            F(TreeFruit.Plum, 0, "plum", "Plum", "Dark and sweet under its pale bloom.", 1f, 0.1f, 4.5f, 2f),
            F(TreeFruit.Peach, 0, "peach", "Peach", "Its skin is as soft as felt, and its juice runs down the chin.", 1.9f, 0.18f, 7f, 4f),
            F(TreeFruit.Orange, 0, "orange", "Orange", "It smells of warmer countries.", 1.9f, 0.22f, 6f, 7f),
            F(TreeFruit.Lemon, 0, "lemon", "Lemon", "Sour enough to wake the dead. Sailors swear by it.", 1.3f, 0.12f, 2f, 5f, stamina: 3f),
            F(TreeFruit.Coconut, 0, "coconut", "Coconut", "Hard to open, and worth it: white flesh and sweet water.", 3.6f, 1.2f, 12f, 16f, inHand: 0.8f),
            F(TreeFruit.Blueberry, 0, "blueberries", "Blueberries", "A bunch of them, still dusty with their bloom.", 1f, 0.06f, 4f, 2f),
            F(TreeFruit.Raspberry, 0, "raspberries", "Raspberries", "They come off the stalk at a touch, and never last long.", 1.2f, 0.05f, 4f, 2f),
            F(TreeFruit.Blackberry, 0, "blackberries", "Blackberries", "They cost a few scratches. They are worth every one.", 1.1f, 0.05f, 4f, 2f),
            F(TreeFruit.Redcurrant, 0, "redcurrants", "Redcurrants", "Clear as glass, and very sour.", 0.9f, 0.04f, 3f, 3f),
            F(TreeFruit.Moonfruit, 0, "moonfruit", "Moonfruit", "It shines the brighter the darker the night. Cool and sweet, and it clears the head.", 14f, 0.16f, 6f, 6f, mana: 15f, calm: 4f),
            F(TreeFruit.Emberfruit, 0, "emberfruit", "Emberfruit", "Warm to the touch. It burns, pleasantly, all the way down.", 14f, 0.15f, 6f, 0f, stamina: 10f, warmth: 14f),
            F(TreeFruit.Starfruit, 0, "starfruit", "Starfruit", "Cut across, it is a star. It puts a spring into tired legs.", 8f, 0.14f, 6f, 6f, stamina: 12f),
            F(TreeFruit.Gemfruit, 0, "gemfruit_amethyst", "Amethyst Gemfruit", "Crystal outside, violet honey inside. Mages dry the peel.", 24f, 0.2f, 5f, 3f, mana: 22f),
            F(TreeFruit.Gemfruit, 1, "gemfruit_ruby", "Ruby Gemfruit", "Crystal outside, red honey inside. Wounds close sooner for it.", 24f, 0.2f, 5f, 3f, health: 18f),
            F(TreeFruit.Gemfruit, 2, "gemfruit_emerald", "Emerald Gemfruit", "Crystal outside, green honey inside. One runs a mile on it.", 24f, 0.2f, 5f, 3f, stamina: 24f),
            F(TreeFruit.Frostberry, 0, "frostberries", "Frostberries", "They crack between the teeth like ice, and cool the blood.", 6f, 0.05f, 3f, 6f, warmth: -10f),
            F(TreeFruit.Glowberry, 0, "glowberries", "Glowberries", "Children keep them in a jar by the bed. They taste of mint and rain.", 7f, 0.05f, 4f, 3f, calm: 7f),
        };
        foreach (FruitItemData d in list)
            byKey[d.key] = d;
        return list;
    }

    private static FruitItemData F(TreeFruit fruit, int variety, string key, string name, string description, float price, float weight, float food, float drink,
        float health = 0f, float stamina = 0f, float mana = 0f, float warmth = 0f, float calm = 0f, string species = null, float inHand = 0.62f) => new FruitItemData
    {
        fruit = fruit, variety = variety, key = key, name = name, description = description, price = price, weight = weight, food = food, drink = drink, health = health,
        stamina = stamina, mana = mana, warmth = warmth, calm = calm, species = species ?? key, inHand = inHand,
    };
}
