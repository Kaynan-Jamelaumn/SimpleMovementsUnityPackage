using UnityEngine;

/// <summary>The colour families of the tree palette, one row of the palette texture each.</summary>
public enum TreeSwatch
{
    Bark,
    DarkBark,
    BirchBark,
    BirchMark,
    PalmBark,
    Leaf,
    PineNeedle,
    BirchLeaf,
    PalmLeaf,
    AutumnOrange,
    AutumnRed,
    AutumnYellow,
    Snow,
    Blossom,
    BlossomLight,
    Coconut,
    DeadWood,
    CutWood,
    JungleBark,
    CactusSkin,
    Moss,
    MapleRed,
    FirNeedle,
    CypressLeaf,
    WillowLeaf,
    AcaciaLeaf,
    JungleLeaf,
    BushLeaf,
    Flower,
    BambooCulm,
    BambooLeaf,
    MushroomStem,
    ToadstoolRed,
    MushroomSpot,
    BoleteCap,
    Gills,
    ParasolCap,
    RedwoodBark,
    RedwoodNeedle,
    WorldBark,
    WorldLeaf,
    GoldenFruit,
    // The glowing colours (TreeFoliage.Glowing): the only rows of the emission map that are not black.
    GlowCyan,
    GlowViolet,
    GlowGreen,
    GlowSpot,
    GlowStem,
    GlowLeaf,
    GlowAmber,
    // The colours added with the shaped-leaf trees, the new willow and the new mushrooms.
    GoldenWillowLeaf,
    MorelCap,
    InkCapWhite,
    InkBlack,
    Chanterelle,
    CoralPink,
    TieredCap,
    Amethyst,
    Aquamarine,
    LimeLeaf,
    JadeLeaf,
    // The colours added with the fruit trees and berry bushes.
    OrchardBark,
    CherryBark,
    CitrusLeaf,
    // The colours added with the herbs, flowers, wild plants, mushrooms, vegetables and fantasy fruit trees.
    Soil,
    PlantStem,
    DeadStalk,
    HerbLeaf,
    SageLeaf,
    RosemaryLeaf,
    GrassBlade,
    FernFrond,
    CabbageLeaf,
    LettuceLeaf,
    BeetStem,
    Straw,
    Cattail,
    LilyPad,
    Stake,
    PetalYellow,
    PetalViolet,
    PetalBlue,
    MoonBark,
    MoonLeaf,
    EmberLeaf,
    FrostLeaf,
    NightLeaf,
    StarLeaf,
    CharBark,
    // Glowing colours of the fantasy plants (lit rows of the emission map, like GlowCyan to GlowAmber).
    GlowEmber,
    GlowMoon,
    GlowFrost,
}

/// <summary>
/// The colours of every low poly tree, as a small palette texture (64 x 512): one row per <see cref="TreeSwatch"/>,
/// sixteen shades per row from dark to light, each shade a 4 x 4 pixel block. A triangle's three UVs all point at the
/// centre of one block, so it gets one flat colour with any lit shader (Standard, URP Lit, HDRP Lit) and all trees share
/// one material. The builder picks the shade from the face's height in the canopy, which way it faces and how much of
/// the sky it sees (baked ambient occlusion). The same colours go into the vertex colours for shaders that use them.
/// <para>A second texture of the same layout, the emission map (<see cref="EmissionPixels"/>), is black except for the
/// glowing colours (<see cref="Glows"/>): with it in the material's emission slot, glowing trees light up and every
/// other tree looks the same as without it.</para>
/// </summary>
public static class LowPolyTreePalette
{
    public const int Shades = 16;
    public const int Rows = 128;
    public const int SwatchPixels = 4;
    public const int Width = Shades * SwatchPixels;
    public const int Height = Rows * SwatchPixels;

    /// <summary>The number of colour families in use (rows past it are spare, filled with grey).</summary>
    public const int Swatches = (int)TreeSwatch.GlowFrost + 1;

    // The darkest and lightest shade of each row (sRGB), in TreeSwatch order; the shades between are blended.
    private static readonly Color32[] Dark =
    {
        new Color32(56, 37, 25, 255),    // Bark
        new Color32(32, 25, 20, 255),    // DarkBark
        new Color32(150, 146, 138, 255), // BirchBark
        new Color32(22, 20, 20, 255),    // BirchMark
        new Color32(80, 58, 38, 255),    // PalmBark
        new Color32(26, 74, 30, 255),    // Leaf
        new Color32(16, 50, 40, 255),    // PineNeedle
        new Color32(62, 106, 28, 255),   // BirchLeaf
        new Color32(24, 84, 34, 255),    // PalmLeaf
        new Color32(126, 42, 10, 255),   // AutumnOrange
        new Color32(88, 14, 16, 255),    // AutumnRed
        new Color32(146, 100, 14, 255),  // AutumnYellow
        new Color32(136, 158, 190, 255), // Snow
        new Color32(162, 62, 114, 255),  // Blossom
        new Color32(198, 138, 166, 255), // BlossomLight
        new Color32(46, 31, 21, 255),    // Coconut
        new Color32(60, 54, 50, 255),    // DeadWood
        new Color32(134, 90, 48, 255),   // CutWood
        new Color32(54, 58, 46, 255),    // JungleBark
        new Color32(26, 74, 42, 255),    // CactusSkin
        new Color32(42, 78, 24, 255),    // Moss
        new Color32(112, 12, 18, 255),   // MapleRed
        new Color32(12, 42, 40, 255),    // FirNeedle
        new Color32(18, 54, 34, 255),    // CypressLeaf
        new Color32(72, 106, 40, 255),   // WillowLeaf
        new Color32(52, 78, 26, 255),    // AcaciaLeaf
        new Color32(12, 70, 30, 255),    // JungleLeaf
        new Color32(22, 66, 30, 255),    // BushLeaf
        new Color32(168, 24, 72, 255),   // Flower
        new Color32(70, 96, 30, 255),    // BambooCulm
        new Color32(28, 78, 26, 255),    // BambooLeaf
        new Color32(128, 112, 92, 255),  // MushroomStem
        new Color32(104, 10, 10, 255),   // ToadstoolRed
        new Color32(168, 160, 148, 255), // MushroomSpot
        new Color32(66, 34, 16, 255),    // BoleteCap
        new Color32(112, 90, 66, 255),   // Gills
        new Color32(104, 82, 56, 255),   // ParasolCap
        new Color32(64, 24, 14, 255),    // RedwoodBark
        new Color32(14, 46, 26, 255),    // RedwoodNeedle
        new Color32(50, 40, 32, 255),    // WorldBark
        new Color32(12, 70, 38, 255),    // WorldLeaf
        new Color32(140, 84, 8, 255),    // GoldenFruit
        new Color32(6, 40, 72, 255),     // GlowCyan
        new Color32(40, 12, 72, 255),    // GlowViolet
        new Color32(22, 62, 16, 255),    // GlowGreen
        new Color32(150, 196, 210, 255), // GlowSpot
        new Color32(58, 66, 88, 255),    // GlowStem
        new Color32(8, 54, 60, 255),     // GlowLeaf
        new Color32(96, 42, 8, 255),     // GlowAmber
        new Color32(92, 96, 18, 255),    // GoldenWillowLeaf
        new Color32(62, 38, 18, 255),    // MorelCap
        new Color32(112, 106, 100, 255), // InkCapWhite
        new Color32(12, 11, 14, 255),    // InkBlack
        new Color32(136, 64, 6, 255),    // Chanterelle
        new Color32(122, 34, 48, 255),   // CoralPink
        new Color32(30, 28, 92, 255),    // TieredCap
        new Color32(52, 18, 84, 255),    // Amethyst
        new Color32(10, 66, 80, 255),    // Aquamarine
        new Color32(38, 92, 18, 255),    // LimeLeaf
        new Color32(12, 62, 48, 255),    // JadeLeaf
        new Color32(50, 44, 38, 255),    // OrchardBark
        new Color32(58, 24, 22, 255),    // CherryBark
        new Color32(8, 46, 22, 255),     // CitrusLeaf
        new Color32(40, 27, 18, 255),    // Soil
        new Color32(44, 90, 30, 255),    // PlantStem
        new Color32(68, 54, 36, 255),    // DeadStalk
        new Color32(32, 96, 32, 255),    // HerbLeaf
        new Color32(72, 100, 72, 255),   // SageLeaf
        new Color32(28, 72, 50, 255),    // RosemaryLeaf
        new Color32(50, 100, 26, 255),   // GrassBlade
        new Color32(30, 86, 30, 255),    // FernFrond
        new Color32(50, 102, 78, 255),   // CabbageLeaf
        new Color32(66, 116, 32, 255),   // LettuceLeaf
        new Color32(80, 10, 38, 255),    // BeetStem
        new Color32(116, 84, 34, 255),   // Straw
        new Color32(48, 28, 16, 255),    // Cattail
        new Color32(24, 82, 40, 255),    // LilyPad
        new Color32(86, 60, 38, 255),    // Stake
        new Color32(168, 116, 8, 255),   // PetalYellow
        new Color32(92, 50, 146, 255),   // PetalViolet
        new Color32(48, 78, 146, 255),   // PetalBlue
        new Color32(100, 104, 120, 255), // MoonBark
        new Color32(52, 90, 120, 255),   // MoonLeaf
        new Color32(104, 20, 10, 255),   // EmberLeaf
        new Color32(96, 128, 150, 255),  // FrostLeaf
        new Color32(52, 34, 80, 255),    // NightLeaf
        new Color32(12, 66, 66, 255),    // StarLeaf
        new Color32(22, 18, 18, 255),    // CharBark
        new Color32(116, 28, 6, 255),    // GlowEmber
        new Color32(56, 86, 126, 255),   // GlowMoon
        new Color32(56, 116, 146, 255),  // GlowFrost
    };

    private static readonly Color32[] Light =
    {
        new Color32(158, 114, 76, 255),  // Bark
        new Color32(112, 88, 68, 255),   // DarkBark
        new Color32(252, 250, 244, 255), // BirchBark
        new Color32(92, 88, 84, 255),    // BirchMark
        new Color32(196, 164, 116, 255), // PalmBark
        new Color32(164, 218, 92, 255),  // Leaf
        new Color32(98, 166, 104, 255),  // PineNeedle
        new Color32(210, 230, 104, 255), // BirchLeaf
        new Color32(156, 218, 90, 255),  // PalmLeaf
        new Color32(255, 176, 64, 255),  // AutumnOrange
        new Color32(236, 92, 56, 255),   // AutumnRed
        new Color32(255, 230, 104, 255), // AutumnYellow
        new Color32(252, 253, 255, 255), // Snow
        new Color32(255, 198, 224, 255), // Blossom
        new Color32(255, 244, 250, 255), // BlossomLight
        new Color32(146, 112, 72, 255),  // Coconut
        new Color32(190, 180, 164, 255), // DeadWood
        new Color32(248, 216, 158, 255), // CutWood
        new Color32(176, 178, 146, 255), // JungleBark
        new Color32(146, 202, 116, 255), // CactusSkin
        new Color32(160, 200, 76, 255),  // Moss
        new Color32(250, 84, 56, 255),   // MapleRed
        new Color32(86, 148, 118, 255),  // FirNeedle
        new Color32(108, 164, 90, 255),  // CypressLeaf
        new Color32(210, 226, 132, 255), // WillowLeaf
        new Color32(182, 198, 92, 255),  // AcaciaLeaf
        new Color32(104, 202, 78, 255),  // JungleLeaf
        new Color32(140, 202, 88, 255),  // BushLeaf
        new Color32(255, 158, 194, 255), // Flower
        new Color32(212, 218, 112, 255), // BambooCulm
        new Color32(172, 226, 98, 255),  // BambooLeaf
        new Color32(254, 248, 230, 255), // MushroomStem
        new Color32(255, 84, 58, 255),   // ToadstoolRed
        new Color32(255, 253, 246, 255), // MushroomSpot
        new Color32(200, 128, 64, 255),  // BoleteCap
        new Color32(244, 226, 192, 255), // Gills
        new Color32(236, 214, 174, 255), // ParasolCap
        new Color32(204, 108, 72, 255),  // RedwoodBark
        new Color32(104, 160, 84, 255),  // RedwoodNeedle
        new Color32(186, 158, 122, 255), // WorldBark
        new Color32(128, 226, 112, 255), // WorldLeaf
        new Color32(255, 222, 92, 255),  // GoldenFruit
        new Color32(124, 238, 255, 255), // GlowCyan
        new Color32(224, 146, 255, 255), // GlowViolet
        new Color32(196, 255, 116, 255), // GlowGreen
        new Color32(242, 255, 255, 255), // GlowSpot
        new Color32(200, 216, 238, 255), // GlowStem
        new Color32(116, 244, 214, 255), // GlowLeaf
        new Color32(255, 214, 112, 255), // GlowAmber
        new Color32(240, 238, 120, 255), // GoldenWillowLeaf
        new Color32(222, 182, 120, 255), // MorelCap
        new Color32(255, 253, 248, 255), // InkCapWhite
        new Color32(84, 80, 94, 255),    // InkBlack
        new Color32(255, 206, 82, 255),  // Chanterelle
        new Color32(255, 170, 162, 255), // CoralPink
        new Color32(150, 152, 255, 255), // TieredCap
        new Color32(220, 166, 255, 255), // Amethyst
        new Color32(156, 244, 236, 255), // Aquamarine
        new Color32(196, 242, 98, 255),  // LimeLeaf
        new Color32(126, 212, 158, 255), // JadeLeaf
        new Color32(168, 150, 128, 255), // OrchardBark
        new Color32(178, 102, 86, 255),  // CherryBark
        new Color32(104, 184, 76, 255),  // CitrusLeaf
        new Color32(134, 100, 68, 255),  // Soil
        new Color32(156, 214, 96, 255),  // PlantStem
        new Color32(200, 176, 128, 255), // DeadStalk
        new Color32(150, 228, 98, 255),  // HerbLeaf
        new Color32(178, 208, 162, 255), // SageLeaf
        new Color32(126, 192, 140, 255), // RosemaryLeaf
        new Color32(178, 222, 96, 255),  // GrassBlade
        new Color32(136, 216, 86, 255),  // FernFrond
        new Color32(190, 236, 196, 255), // CabbageLeaf
        new Color32(214, 244, 140, 255), // LettuceLeaf
        new Color32(214, 72, 120, 255),  // BeetStem
        new Color32(244, 218, 136, 255), // Straw
        new Color32(146, 96, 60, 255),   // Cattail
        new Color32(124, 210, 104, 255), // LilyPad
        new Color32(208, 174, 126, 255), // Stake
        new Color32(255, 238, 112, 255), // PetalYellow
        new Color32(216, 172, 255, 255), // PetalViolet
        new Color32(178, 208, 255, 255), // PetalBlue
        new Color32(236, 240, 250, 255), // MoonBark
        new Color32(192, 230, 248, 255), // MoonLeaf
        new Color32(255, 144, 72, 255),  // EmberLeaf
        new Color32(226, 242, 252, 255), // FrostLeaf
        new Color32(162, 126, 204, 255), // NightLeaf
        new Color32(102, 212, 192, 255), // StarLeaf
        new Color32(98, 86, 82, 255),    // CharBark
        new Color32(255, 176, 84, 255),  // GlowEmber
        new Color32(222, 242, 255, 255), // GlowMoon
        new Color32(212, 250, 255, 255), // GlowFrost
    };

    // The light each glowing colour gives off at its lightest shade (sRGB), GlowCyan onwards.
    private static readonly Color32[] Glow =
    {
        new Color32(40, 214, 255, 255),  // GlowCyan
        new Color32(186, 72, 255, 255),  // GlowViolet
        new Color32(128, 255, 60, 255),  // GlowGreen
        new Color32(196, 255, 255, 255), // GlowSpot
        new Color32(56, 80, 120, 255),   // GlowStem
        new Color32(40, 230, 176, 255),  // GlowLeaf
        new Color32(255, 168, 48, 255),  // GlowAmber
    };

    // The light of the fantasy plants' glowing colours, GlowEmber onwards.
    private static readonly Color32[] PlantGlow =
    {
        new Color32(255, 92, 20, 255),   // GlowEmber
        new Color32(140, 196, 255, 255), // GlowMoon
        new Color32(100, 226, 255, 255), // GlowFrost
    };

    private static readonly Color32 Spare = new Color32(128, 128, 128, 255);

    /// <summary>The grey of the spare rows (rows past <see cref="Swatches"/>, which a later version may give colours).</summary>
    public static Color32 SpareColour => Spare;

    /// <summary>Shade 0 (darkest) to <see cref="Shades"/> - 1 (lightest) of a swatch.</summary>
    public static Color32 Color(TreeSwatch swatch, int shade)
    {
        int row = (int)swatch;
        if (row < 0 || row >= Swatches)
            return Spare;
        float t = Mathf.Clamp(shade, 0, Shades - 1) / (float)(Shades - 1);
        Color32 a = Dark[row], b = Light[row];
        return new Color32(Blend(a.r, b.r, t), Blend(a.g, b.g, t), Blend(a.b, b.b, t), 255);
    }

    /// <summary>True for the colours that give off light (the glowing foliage's): their rows of the emission map are lit.</summary>
    public static bool Glows(TreeSwatch swatch) =>
        swatch >= TreeSwatch.GlowCyan && swatch <= TreeSwatch.GlowAmber || swatch >= TreeSwatch.GlowEmber && swatch <= TreeSwatch.GlowFrost;

    /// <summary>
    /// The light a shade of a swatch gives off: black unless the swatch <see cref="Glows"/>; then its glow colour, dimmer
    /// on darker shades (faces the rest of the tree hides glow less, so the facets still show), but never out: the glow
    /// comes from within, so it lights the shadows of the tree too.
    /// </summary>
    public static Color32 Emission(TreeSwatch swatch, int shade)
    {
        if (!Glows(swatch))
            return new Color32(0, 0, 0, 255);
        Color32 glow = swatch >= TreeSwatch.GlowEmber ? PlantGlow[swatch - TreeSwatch.GlowEmber] : Glow[swatch - TreeSwatch.GlowCyan];
        float t = Mathf.Lerp(0.3f, 1f, Mathf.Clamp(shade, 0, Shades - 1) / (float)(Shades - 1));
        return new Color32(Blend(0, glow.r, t), Blend(0, glow.g, t), Blend(0, glow.b, t), 255);
    }

    /// <summary>The shade (0 to <see cref="Shades"/> - 1) nearest to a tone from 0 (darkest) to 1 (lightest).</summary>
    public static int ShadeOf(float tone) => Mathf.Clamp(Mathf.RoundToInt(tone * (Shades - 1)), 0, Shades - 1);

    /// <summary>The UV of the centre of a shade's block in the palette texture.</summary>
    public static Vector2 Uv(TreeSwatch swatch, int shade)
    {
        int row = Mathf.Clamp((int)swatch, 0, Rows - 1);
        int column = Mathf.Clamp(shade, 0, Shades - 1);
        return new Vector2((column * SwatchPixels + SwatchPixels * 0.5f) / Width, (row * SwatchPixels + SwatchPixels * 0.5f) / Height);
    }

    /// <summary>
    /// The palette texture's pixels, Width x Height, in Texture2D.SetPixels32 order (left to right, bottom row first):
    /// row 0 (Bark) at the bottom.
    /// </summary>
    public static Color32[] Pixels()
    {
        var pixels = new Color32[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            var swatch = (TreeSwatch)(y / SwatchPixels);
            for (int x = 0; x < Width; x++)
                pixels[y * Width + x] = Color(swatch, x / SwatchPixels);
        }
        return pixels;
    }

    /// <summary>
    /// The emission map's pixels, in the palette's layout and order (<see cref="Pixels"/>): black except the rows of the
    /// glowing colours.
    /// </summary>
    public static Color32[] EmissionPixels()
    {
        var pixels = new Color32[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            var swatch = (TreeSwatch)(y / SwatchPixels);
            for (int x = 0; x < Width; x++)
                pixels[y * Width + x] = Emission(swatch, x / SwatchPixels);
        }
        return pixels;
    }

    private static byte Blend(byte a, byte b, float t) => (byte)Mathf.Clamp(Mathf.RoundToInt(a + (b - a) * t), 0, 255);
}
