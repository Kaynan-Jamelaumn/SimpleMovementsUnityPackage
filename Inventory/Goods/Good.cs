using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What kind of everyday thing it is. Serialized as numbers in assets: only add new values at the END.</summary>
public enum GoodKind
{
    Food,
    Drink,
    /// <summary>Plates, tankards, jars, bottles.</summary>
    Tableware,
    /// <summary>Candles, candlesticks, lanterns.</summary>
    Light,
    Tool,
    /// <summary>Worth something to a merchant: goblets of silver, figures of gold, gems.</summary>
    Valuable,
    /// <summary>Anything else that lies about: skulls, dice, shells.</summary>
    Curio,
}

/// <summary>
/// An everyday thing that can be carried, eaten, sold: a loaf of bread, a tankard, a candlestick. The game makes the item of it
/// from its id ("goods:bread"), the same on every machine, with the model and the picture of the thing itself (see <see cref="Goods"/>).
/// </summary>
[Serializable]
public class Good
{
    [Tooltip("What it is called in lists and saves (letters, digits and _). Don't change it once it is in use.")]
    public string id = "";
    [Tooltip("The name players see.")]
    public string name = "";
    [Tooltip("Shown in the item panel.")]
    [TextArea(1, 3)] public string description = "";
    public GoodKind kind = GoodKind.Curio;
    [Tooltip("Weight of one (kg).")]
    [Min(0f)] public float weight = 0.5f;
    [Tooltip("What one is worth.")]
    [Min(0f)] public float price = 1f;
    [Tooltip("How many fit in one slot.")]
    [Min(1)] public int stack = 10;
    [Tooltip("Cells it takes in a grid inventory (width x height).")]
    public Vector2Int cells = Vector2Int.one;

    [Header("Eaten or Drunk")]
    [Tooltip("Hunger it stills.")]
    public float food;
    [Tooltip("Thirst it quenches.")]
    public float drink;
    [Tooltip("Health it restores.")]
    public float health;
    [Tooltip("Stamina it restores.")]
    public float stamina;
    [Tooltip("Warmth it gives (minus = it cools).")]
    public float warmth;
    [Tooltip("What is left in the hand afterwards: the id of another thing (an empty tankard). Empty = nothing.")]
    public string leaves = "";

    [Header("Look")]
    [Tooltip("OPTIONAL. Your own model (lies in the world, is held in the hand) and picture. Empty = the built-in ones of its id.")]
    public GameObject model;
    public Sprite icon;

    /// <summary>Can it be eaten or drunk?</summary>
    public bool IsMeal => food != 0f || drink != 0f || health != 0f || stamina != 0f || warmth != 0f;

    public Good()
    {
    }

    public Good(string id, string name, GoodKind kind, float weight, float price, string description, int stack = 10, float food = 0f, float drink = 0f,
        float health = 0f, float stamina = 0f, float warmth = 0f, string leaves = "", int across = 1, int up = 1)
    {
        this.id = id;
        this.name = name;
        this.kind = kind;
        this.weight = weight;
        this.price = price;
        this.description = description;
        this.stack = stack;
        this.food = food;
        this.drink = drink;
        this.health = health;
        this.stamina = stamina;
        this.warmth = warmth;
        this.leaves = leaves;
        cells = new Vector2Int(across, up);
    }

    public Good Clone() => (Good)MemberwiseClone();
}

/// <summary>One of the items a thing may turn out to be.</summary>
[Serializable]
public class Find
{
    [Tooltip("Your own item.")]
    public ItemSO item;
    [Tooltip("Or an item of the game by its id: an everyday thing (bread), an alchemy ingredient (ingredient:sage_leaves), a brew (potion:healing_draught#0 = its weakest), " +
             "produce (agri:produce/apple), a stock material (craftstock:Fuel:coal), a sheet the game writes itself (tome:Dispatch), money (money:gold, money:silver, money:copper).")]
    public string id = "";
    [Tooltip("How often it is this one, against the others.")]
    [Min(0f)] public float share = 1f;

    public Find()
    {
    }

    public Find(string id, float share = 1f)
    {
        this.id = id;
        this.share = share;
    }

    public Find Clone() => (Find)MemberwiseClone();
}

/// <summary>
/// A thing as it is seen standing about - a bottle, a jar, a flask - and what one has in the hand after taking it: a full jar may hold
/// honey or pickles. The models of the game name what lies on them by the ids of these (see <see cref="ProceduralDungeon.PropThing"/>).
/// </summary>
[Serializable]
public class LooseThing
{
    [Tooltip("What the models call it.")]
    public string id = "";
    [Tooltip("Its name in lists.")]
    public string name = "";
    [Tooltip("Players may take it. Off = it stays where it is, as decoration.")]
    public bool canBeTaken = true;
    [Tooltip("What it turns out to be. Nothing in the list = the everyday thing or item of the same id.")]
    public List<Find> finds = new List<Find>();

    public LooseThing()
    {
    }

    public LooseThing(string id, string name, params (string id, float share)[] finds) : this(id, name, true, finds)
    {
    }

    public LooseThing(string id, string name, bool canBeTaken, params (string id, float share)[] finds)
    {
        this.id = id;
        this.name = name;
        this.canBeTaken = canBeTaken;
        foreach ((string what, float share) in finds)
            this.finds.Add(new Find(what, share));
    }

    public LooseThing Clone()
    {
        var c = new LooseThing { id = id, name = name, canBeTaken = canBeTaken };
        foreach (Find f in finds)
            if (f != null)
                c.finds.Add(f.Clone());
        return c;
    }
}
