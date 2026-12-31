using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pictures for the rows of the player market. A forged piece that lies there is known only to the server; asking it for each would send thousands of numbers.
/// So such a piece is drawn from three words that come with its row: design, metal, colour (<see cref="PlayerMarketLot.look"/>).
/// </summary>
public static class PlayerMarketPictures
{
    /// <summary>So many pictures of forged pieces are kept from one visit to the next.</summary>
    private const int Most = 200;

    private static readonly Dictionary<string, Sprite> drawn = new Dictionary<string, Sprite>();
    private static readonly List<Sprite> own = new List<Sprite>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    internal static void Forget()
    {
        drawn.Clear();
        own.Clear();
    }

    /// <summary>A window opens, and shows none of them yet: when there are too many, those drawn here are thrown away.</summary>
    internal static void Trim()
    {
        if (own.Count <= Most)
            return;
        foreach (Sprite s in own)
        {
            if (s == null)
                continue;
            UnityEngine.Object.Destroy(s.texture);
            UnityEngine.Object.Destroy(s);
        }
        Forget();
    }

    private static string KeyOf(string kind, string look) => string.IsNullOrEmpty(look) ? kind ?? "" : look;

    /// <summary>Is the picture of such a thing drawn already (also when it is known that there is none)?</summary>
    public static bool Has(string kind, string look, out Sprite sprite) => drawn.TryGetValue(KeyOf(kind, look), out sprite) && (sprite != null || ReferenceEquals(sprite, null));

    /// <summary>The picture of a kind of thing, or of a piece of it that looks like this (null = there is none).</summary>
    public static Sprite Of(string kind, string look)
    {
        string key = KeyOf(kind, look);
        if (Has(kind, look, out Sprite known))
            return known;
        Sprite s = null;
        try
        {
            CraftDesign design = PlayerMarketGoods.DesignOf(kind);
            if (design != null)
                s = Drawn(design, look ?? "");
            else
            {
                ItemSO item = string.IsNullOrEmpty(look) ? PlayerMarketGoods.ItemOf(kind) : ItemDatabase.Item(look);
                if (item == null)
                    return null;   // (perhaps it is only not known here yet)
                s = item.Icon;
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
        return drawn[key] = s;
    }

    /// <summary>A piece of a design as its icon shows it: its main part, in the shape the design gives it, of the metal it is made of.</summary>
    private static Sprite Drawn(CraftDesign design, string look)
    {
        string[] words = look.Split('|');
        string material = words.Length > 1 ? words[1] : "";
        if (words.Length < 3 || !ColorUtility.TryParseHtmlString("#" + words[2], out Color color))
            color = new Color(0.62f, 0.63f, 0.66f);
        CraftRules rules = CraftDatabase.Instance.Rules;
        ItemSO template = look.Length == 0 ? rules.TemplateOf(design) : null;
        if (template != null && template.Icon != null)
            return template.Icon;
        CraftComponentSpec main = design.MainComponent;
        CraftPiece piece = null;
        if (design.IsWeaponLike && main?.shape?.profile != null && main.shape.profile.Count > 1)
        {
            double length = (main.shape.lengthMin + main.shape.lengthMax) * 0.5;
            (string element, double fraction)[] metal = material.Length > 0 ? CraftDefaults.StockMetals().Find(m => m.name.IndexOf(material, StringComparison.OrdinalIgnoreCase) >= 0).composition : null;
            piece = main.kind == CraftPieceKind.Wood ? CraftDefaults.WoodBlank(rules, "ash", length) : CraftDefaults.Bar(rules, length, 30, 6, metal ?? new[] { (CraftDefaults.Iron, 1.0) });
            for (int i = 0; piece != null && i < piece.segments.Count; i++)
            {
                main.shape.At((i + 0.5f) / piece.segments.Count, out float width, out float thickness);
                piece.segments[i].width = width;
                piece.segments[i].thickness = thickness;
            }
        }
        Sprite made = CraftArt.ItemIcon(rules, design, piece, color);
        own.Add(made);
        return made;
    }
}
