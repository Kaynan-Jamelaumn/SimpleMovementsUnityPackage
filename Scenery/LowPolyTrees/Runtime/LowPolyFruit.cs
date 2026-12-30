using System;
using UnityEngine;

/// <summary>What a fruit spot of a tree shows (see <see cref="FruitLook"/>).</summary>
public enum FruitShow
{
    /// <summary>Nothing: no flower, no fruit (picked, fallen and gone, or never set).</summary>
    None,
    /// <summary>A flower: a closed bud opening, then open, then wilting (<see cref="FruitLook.Ripeness"/> says how far).</summary>
    Flower,
    /// <summary>A fruit on the tree, as big as <see cref="FruitLook.Growth"/> and as ripe as <see cref="FruitLook.Ripeness"/>.</summary>
    Fruit,
    /// <summary>A fruit that fell and lies on the ground at <see cref="FruitLook.Ground"/>.</summary>
    Fallen,
}

/// <summary>The part of a fruit (or flower) a triangle belongs to: each part takes its colour from its own ramp.</summary>
public enum FruitPart
{
    Skin,
    /// <summary>The side of the fruit turned to the sun (out from the tree): redder on an apple, a peach, a pear.</summary>
    Blush,
    Stem,
    Leaf,
    /// <summary>The dry crown of a berry, the button of an orange: dark.</summary>
    Calyx,
    Petal,
    /// <summary>A flower's middle.</summary>
    Heart,
}

/// <summary>
/// How one fruit spot of a tree looks right now: a flower, a fruit on the tree or a fruit on the ground, how big and how
/// ripe. A fruit tree's rules decide it (they know the season, the weather and how each fruit has grown); the tree's
/// <see cref="LowPolyTreeFruit"/> draws it.
/// </summary>
[Serializable]
public struct FruitLook
{
    public FruitShow Show;
    /// <summary>How big the fruit has grown, 0 to 1 (1 = full size). A flower: how far open (0 = a closed bud).</summary>
    public float Growth;
    /// <summary>
    /// How ripe, 0 to 1: green until about 0.55, colouring until 0.75, ripe until about 0.88, then overripe and rotting
    /// (see <see cref="LowPolyFruitPalette"/>). A flower: 0 a bud, 0.5 open, 1 wilted.
    /// </summary>
    public float Ripeness;
    /// <summary>A fallen fruit: where it lies (in the tree's space, on the ground's surface).</summary>
    public Vector3 Ground;

    public FruitLook(FruitShow show, float growth, float ripeness, Vector3 ground = default)
    {
        Show = show;
        Growth = growth;
        Ripeness = ripeness;
        Ground = ground;
    }

    public static FruitLook Nothing => new FruitLook(FruitShow.None, 0f, 0f);

    public bool Equals(FruitLook other) => Show == other.Show && Growth == other.Growth && Ripeness == other.Ripeness && Ground == other.Ground;
}

/// <summary>The colour ramps of the fruit palette: each runs from unripe (left) to rotten (right).</summary>
public enum FruitRamp
{
    AppleRed,
    AppleRedBlush,
    AppleGreen,
    AppleGolden,
    AppleGoldenBlush,
    Pear,
    PearBlush,
    Cherry,
    Plum,
    Peach,
    PeachBlush,
    Orange,
    Lemon,
    Coconut,
    Blueberry,
    Raspberry,
    Blackberry,
    Redcurrant,
    Stem,
    Leaf,
    Calyx,
    PetalWhite,
    PetalBlush,
    PetalPink,
    PetalCream,
    PetalGreen,
    FlowerHeart,
    // The produce of the herbs, flowers, mushrooms, vegetables and fantasy plants. A flower picked as produce runs on the
    // fruit's scale: a green bud until about 0.55, its colour showing, open from about 0.7 (ripe), fading, then dry.
    BloomWhite,
    BloomYellow,
    BloomRed,
    BloomPink,
    BloomOrange,
    BloomViolet,
    BloomBlue,
    BloomMagenta,
    BloomMoon,
    BloomTwilight,
    BloomFrost,
    HeartYellow,
    HeartDark,
    SeedPuff,
    SeedDisk,
    RoseHip,
    PoppyPod,
    HerbMint,
    HerbBasil,
    HerbSage,
    HerbRosemary,
    AgaricRed,
    MushroomWhite,
    PorciniBrown,
    ChanterelleGold,
    MorelHoney,
    ParasolTan,
    InkCapInk,
    GlowcapBlue,
    Carrot,
    Beetroot,
    Onion,
    Potato,
    Tomato,
    PepperRed,
    PepperYellow,
    Pumpkin,
    CornKernel,
    CornHusk,
    CornSilk,
    WheatEar,
    BeanPod,
    CabbageHead,
    Lettuce,
    Strawberry,
    Moonfruit,
    Emberfruit,
    Starfruit,
    GemAmethyst,
    GemRuby,
    GemEmerald,
    Frostberry,
    Glowberry,
    NightshadeBerry,
    MandrakeRoot,
    Emberroot,
    EmberFlame,
    // Flowers on the flower's scale (0 a bud, 0.5 open, 1 wilted), like PetalWhite to PetalGreen.
    PetalYellow,
    PetalPurple,
}

/// <summary>
/// The fruit palette: one small texture every fruit of every tree takes its colours from. Each ramp (a band of rows) runs
/// from a fruit's first green (left) through its colouring and ripe colour to overripe and rotten (right) in
/// <see cref="Columns"/> steps, in <see cref="Shades"/> shades from dark (the underside) to light (the top). A fruit's
/// ripeness picks the column, so a fruit ripens by moving its UVs along the ramp - no new texture, no new material.
/// Point filtered and without mipmaps, like the tree palette: the colours stay exact, facet by facet. A second texture
/// of the same layout, the emission map (<see cref="EmissionPixels"/>), is black except for the ramps of the fantasy
/// produce that glows (<see cref="Glows"/>): glowing flowers, mushrooms, fruit and roots, brightest when ripe.
/// <code>
/// Texture2D fruit = LowPolyTreeFactory.CreateFruitPaletteTexture();
/// Texture2D light = LowPolyTreeFactory.CreateFruitEmissionTexture();
/// Material material = LowPolyTreeFactory.CreateFruitMaterial(fruit, emission: light);   // the trees' lit material, a little glossy
/// </code>
/// </summary>
public static class LowPolyFruitPalette
{
    /// <summary>Ripeness steps along a ramp.</summary>
    public const int Columns = 32;
    /// <summary>Shades of each ramp, from the darkest (0) to the lightest.</summary>
    public const int Shades = 4;
    /// <summary>Pixels a step is wide and a shade is tall.</summary>
    public const int BlockPixels = 2;
    /// <summary>Ramps the texture has room for (<see cref="FruitRamp"/> uses fewer: the rest are spare).</summary>
    public const int Rows = 128;
    public const int Width = Columns * BlockPixels;
    public const int Height = Rows * Shades * BlockPixels;

    /// <summary>The ramps in use.</summary>
    public static int Ramps => (int)FruitRamp.PetalPurple + 1;

    // How much darker or lighter each shade is than the ramp's colour.
    private static readonly float[] ShadeFactor = { 0.66f, 0.8f, 0.92f, 1.05f };

    // Each ramp: (ripeness, colour) keys, from 0 (just set) to 1 (rotten).
    private static readonly (float, Color32)[][] Keys = BuildKeys();

    private static (float, Color32)[][] BuildKeys()
    {
        var keys = new (float, Color32)[Ramps][];
        Color32 Rgb(byte r, byte g, byte b) => new Color32(r, g, b, 255);
        // Most fruit start the same young green.
        Color32 young = Rgb(78, 128, 46), green = Rgb(122, 166, 62);
        keys[(int)FruitRamp.AppleRed] = new[] { (0f, young), (0.45f, green), (0.6f, Rgb(186, 172, 64)), (0.7f, Rgb(204, 74, 44)), (0.8f, Rgb(190, 36, 36)), (0.9f, Rgb(146, 30, 30)), (1f, Rgb(92, 48, 30)) };
        keys[(int)FruitRamp.AppleRedBlush] = new[] { (0f, young), (0.45f, Rgb(134, 160, 62)), (0.6f, Rgb(198, 112, 50)), (0.7f, Rgb(176, 30, 36)), (0.8f, Rgb(150, 20, 32)), (0.9f, Rgb(112, 20, 26)), (1f, Rgb(76, 36, 26)) };
        keys[(int)FruitRamp.AppleGreen] = new[] { (0f, young), (0.5f, Rgb(112, 172, 62)), (0.75f, Rgb(150, 204, 72)), (0.86f, Rgb(176, 208, 84)), (0.93f, Rgb(172, 168, 70)), (1f, Rgb(110, 92, 42)) };
        keys[(int)FruitRamp.AppleGolden] = new[] { (0f, young), (0.5f, Rgb(132, 172, 62)), (0.7f, Rgb(214, 202, 72)), (0.82f, Rgb(236, 196, 70)), (0.92f, Rgb(202, 150, 60)), (1f, Rgb(122, 82, 40)) };
        keys[(int)FruitRamp.AppleGoldenBlush] = new[] { (0f, young), (0.5f, Rgb(140, 170, 62)), (0.7f, Rgb(226, 170, 70)), (0.82f, Rgb(232, 140, 70)), (0.92f, Rgb(190, 110, 56)), (1f, Rgb(112, 72, 38)) };
        keys[(int)FruitRamp.Pear] = new[] { (0f, young), (0.5f, Rgb(140, 172, 70)), (0.72f, Rgb(190, 196, 86)), (0.84f, Rgb(216, 192, 92)), (0.93f, Rgb(172, 132, 62)), (1f, Rgb(110, 76, 40)) };
        keys[(int)FruitRamp.PearBlush] = new[] { (0f, young), (0.5f, Rgb(144, 170, 70)), (0.72f, Rgb(202, 172, 82)), (0.84f, Rgb(212, 142, 72)), (0.93f, Rgb(162, 102, 52)), (1f, Rgb(100, 66, 36)) };
        keys[(int)FruitRamp.Cherry] = new[] { (0f, Rgb(92, 142, 52)), (0.45f, Rgb(152, 178, 72)), (0.57f, Rgb(232, 192, 82)), (0.67f, Rgb(222, 84, 52)), (0.79f, Rgb(184, 16, 32)), (0.9f, Rgb(122, 10, 26)), (1f, Rgb(72, 16, 20)) };
        keys[(int)FruitRamp.Plum] = new[] { (0f, Rgb(86, 132, 50)), (0.5f, Rgb(132, 162, 72)), (0.62f, Rgb(172, 112, 82)), (0.74f, Rgb(122, 52, 102)), (0.84f, Rgb(86, 36, 96)), (0.93f, Rgb(66, 30, 66)), (1f, Rgb(50, 30, 36)) };
        keys[(int)FruitRamp.Peach] = new[] { (0f, Rgb(92, 132, 52)), (0.5f, Rgb(162, 176, 82)), (0.68f, Rgb(236, 196, 102)), (0.8f, Rgb(246, 176, 102)), (0.9f, Rgb(216, 142, 82)), (1f, Rgb(132, 86, 46)) };
        keys[(int)FruitRamp.PeachBlush] = new[] { (0f, Rgb(92, 132, 52)), (0.5f, Rgb(166, 166, 82)), (0.68f, Rgb(232, 132, 82)), (0.8f, Rgb(216, 76, 62)), (0.9f, Rgb(172, 62, 50)), (1f, Rgb(110, 56, 36)) };
        keys[(int)FruitRamp.Orange] = new[] { (0f, Rgb(50, 112, 36)), (0.5f, Rgb(80, 142, 46)), (0.62f, Rgb(172, 170, 50)), (0.74f, Rgb(242, 152, 32)), (0.86f, Rgb(246, 130, 22)), (0.94f, Rgb(202, 102, 30)), (1f, Rgb(122, 82, 40)) };
        keys[(int)FruitRamp.Lemon] = new[] { (0f, Rgb(56, 116, 36)), (0.5f, Rgb(102, 152, 50)), (0.65f, Rgb(192, 202, 62)), (0.78f, Rgb(246, 226, 62)), (0.88f, Rgb(242, 212, 56)), (0.95f, Rgb(202, 172, 62)), (1f, Rgb(132, 112, 50)) };
        keys[(int)FruitRamp.Coconut] = new[] { (0f, Rgb(72, 132, 46)), (0.5f, Rgb(112, 156, 60)), (0.7f, Rgb(152, 150, 70)), (0.8f, Rgb(142, 102, 56)), (0.9f, Rgb(112, 76, 46)), (1f, Rgb(82, 56, 36)) };
        keys[(int)FruitRamp.Blueberry] = new[] { (0f, Rgb(102, 152, 62)), (0.45f, Rgb(172, 182, 112)), (0.58f, Rgb(202, 102, 122)), (0.7f, Rgb(112, 72, 142)), (0.8f, Rgb(72, 82, 152)), (0.9f, Rgb(56, 56, 112)), (1f, Rgb(46, 40, 66)) };
        keys[(int)FruitRamp.Raspberry] = new[] { (0f, Rgb(112, 156, 62)), (0.45f, Rgb(192, 202, 152)), (0.58f, Rgb(236, 172, 162)), (0.7f, Rgb(226, 72, 96)), (0.82f, Rgb(202, 36, 72)), (0.92f, Rgb(142, 26, 52)), (1f, Rgb(92, 30, 36)) };
        keys[(int)FruitRamp.Blackberry] = new[] { (0f, Rgb(106, 152, 56)), (0.45f, Rgb(166, 176, 72)), (0.58f, Rgb(202, 62, 52)), (0.68f, Rgb(152, 26, 36)), (0.8f, Rgb(56, 26, 46)), (0.9f, Rgb(36, 22, 36)), (1f, Rgb(42, 32, 30)) };
        keys[(int)FruitRamp.Redcurrant] = new[] { (0f, Rgb(122, 162, 72)), (0.45f, Rgb(202, 206, 152)), (0.6f, Rgb(236, 152, 122)), (0.72f, Rgb(226, 42, 46)), (0.84f, Rgb(202, 22, 36)), (0.92f, Rgb(152, 16, 30)), (1f, Rgb(96, 26, 26)) };
        keys[(int)FruitRamp.Stem] = new[] { (0f, Rgb(92, 142, 52)), (0.6f, Rgb(102, 132, 56)), (0.85f, Rgb(112, 92, 52)), (1f, Rgb(92, 66, 40)) };
        keys[(int)FruitRamp.Leaf] = new[] { (0f, Rgb(72, 142, 52)), (0.7f, Rgb(70, 132, 48)), (0.88f, Rgb(112, 132, 46)), (1f, Rgb(122, 96, 40)) };
        keys[(int)FruitRamp.Calyx] = new[] { (0f, Rgb(72, 102, 42)), (0.6f, Rgb(76, 82, 42)), (1f, Rgb(56, 46, 30)) };
        // Flowers: 0 a closed bud, 0.5 open, 1 wilted.
        keys[(int)FruitRamp.PetalWhite] = new[] { (0f, Rgb(232, 236, 212)), (0.35f, Rgb(250, 248, 240)), (0.75f, Rgb(252, 250, 244)), (1f, Rgb(196, 176, 140)) };
        keys[(int)FruitRamp.PetalBlush] = new[] { (0f, Rgb(232, 142, 172)), (0.35f, Rgb(250, 222, 230)), (0.75f, Rgb(252, 240, 242)), (1f, Rgb(196, 162, 140)) };
        keys[(int)FruitRamp.PetalPink] = new[] { (0f, Rgb(212, 82, 132)), (0.35f, Rgb(242, 152, 186)), (0.75f, Rgb(248, 186, 206)), (1f, Rgb(186, 126, 122)) };
        keys[(int)FruitRamp.PetalCream] = new[] { (0f, Rgb(212, 202, 142)), (0.35f, Rgb(242, 232, 182)), (0.75f, Rgb(246, 236, 192)), (1f, Rgb(176, 152, 112)) };
        keys[(int)FruitRamp.PetalGreen] = new[] { (0f, Rgb(152, 176, 92)), (0.35f, Rgb(202, 212, 122)), (0.75f, Rgb(216, 216, 132)), (1f, Rgb(162, 142, 92)) };
        keys[(int)FruitRamp.FlowerHeart] = new[] { (0f, Rgb(182, 196, 92)), (0.35f, Rgb(236, 206, 72)), (0.75f, Rgb(242, 196, 62)), (1f, Rgb(152, 122, 56)) };

        // A flower picked as produce: a green bud, its colour showing as it swells, open (ripe), fading, dry.
        Color32 bud = Rgb(112, 160, 64);
        (float, Color32)[] Bloom(Color32 open, Color32 faded) => new[]
            { (0f, Rgb(96, 142, 56)), (0.42f, bud), (0.58f, Color32.Lerp(bud, open, 0.55f)), (0.7f, open), (0.86f, open), (0.93f, faded), (1f, Rgb(122, 98, 62)) };
        keys[(int)FruitRamp.BloomWhite] = Bloom(Rgb(250, 250, 244), Rgb(216, 206, 172));
        keys[(int)FruitRamp.BloomYellow] = Bloom(Rgb(255, 212, 36), Rgb(214, 170, 60));
        keys[(int)FruitRamp.BloomRed] = Bloom(Rgb(240, 42, 34), Rgb(156, 44, 40));
        keys[(int)FruitRamp.BloomPink] = Bloom(Rgb(246, 128, 176), Rgb(198, 122, 142));
        keys[(int)FruitRamp.BloomOrange] = Bloom(Rgb(252, 126, 28), Rgb(198, 112, 52));
        keys[(int)FruitRamp.BloomViolet] = Bloom(Rgb(150, 98, 222), Rgb(132, 106, 152));
        keys[(int)FruitRamp.BloomBlue] = Bloom(Rgb(82, 110, 234), Rgb(112, 112, 172));
        keys[(int)FruitRamp.BloomMagenta] = Bloom(Rgb(210, 70, 172), Rgb(172, 102, 142));
        keys[(int)FruitRamp.BloomMoon] = Bloom(Rgb(204, 228, 255), Rgb(150, 170, 200));
        keys[(int)FruitRamp.BloomTwilight] = Bloom(Rgb(132, 78, 242), Rgb(112, 82, 152));
        keys[(int)FruitRamp.BloomFrost] = Bloom(Rgb(198, 242, 255), Rgb(160, 200, 220));
        keys[(int)FruitRamp.HeartYellow] = new[] { (0f, Rgb(150, 182, 80)), (0.55f, Rgb(202, 202, 70)), (0.7f, Rgb(252, 200, 38)), (0.86f, Rgb(242, 180, 40)), (0.93f, Rgb(190, 140, 50)), (1f, Rgb(120, 90, 50)) };
        keys[(int)FruitRamp.HeartDark] = new[] { (0f, Rgb(92, 132, 60)), (0.6f, Rgb(62, 72, 42)), (0.72f, Rgb(32, 28, 30)), (1f, Rgb(42, 34, 28)) };
        // Shown once the flower has gone over (from about 0.86): a dandelion clock, a sunflower's seeds, a rose hip, a poppy's pod.
        keys[(int)FruitRamp.SeedPuff] = new[] { (0f, Rgb(236, 236, 228)), (0.9f, Rgb(250, 250, 246)), (1f, Rgb(192, 186, 172)) };
        keys[(int)FruitRamp.SeedDisk] = new[] { (0f, Rgb(110, 150, 60)), (0.45f, Rgb(122, 140, 60)), (0.7f, Rgb(176, 116, 50)), (0.86f, Rgb(136, 86, 38)), (0.93f, Rgb(96, 62, 32)), (1f, Rgb(66, 48, 34)) };
        keys[(int)FruitRamp.RoseHip] = new[] { (0f, Rgb(110, 150, 60)), (0.86f, Rgb(232, 98, 40)), (0.95f, Rgb(198, 34, 30)), (1f, Rgb(112, 42, 30)) };
        keys[(int)FruitRamp.PoppyPod] = new[] { (0f, Rgb(120, 160, 92)), (0.86f, Rgb(142, 172, 122)), (0.94f, Rgb(178, 170, 130)), (1f, Rgb(142, 122, 92)) };
        // Herbs picked for their leaves: pale new growth, a deep fresh green when ready, tough and yellowing, withered.
        keys[(int)FruitRamp.HerbMint] = new[] { (0f, Rgb(152, 212, 100)), (0.5f, Rgb(90, 190, 80)), (0.74f, Rgb(70, 176, 72)), (0.86f, Rgb(60, 150, 60)), (0.93f, Rgb(122, 140, 60)), (1f, Rgb(110, 90, 50)) };
        keys[(int)FruitRamp.HerbBasil] = new[] { (0f, Rgb(162, 222, 100)), (0.5f, Rgb(102, 202, 70)), (0.74f, Rgb(82, 192, 60)), (0.86f, Rgb(72, 162, 56)), (0.93f, Rgb(142, 152, 60)), (1f, Rgb(110, 90, 50)) };
        keys[(int)FruitRamp.HerbSage] = new[] { (0f, Rgb(178, 202, 162)), (0.5f, Rgb(152, 178, 142)), (0.74f, Rgb(140, 166, 132)), (0.86f, Rgb(130, 150, 120)), (0.93f, Rgb(152, 142, 110)), (1f, Rgb(110, 96, 70)) };
        keys[(int)FruitRamp.HerbRosemary] = new[] { (0f, Rgb(112, 172, 130)), (0.5f, Rgb(72, 132, 100)), (0.74f, Rgb(56, 116, 88)), (0.86f, Rgb(52, 104, 80)), (0.93f, Rgb(100, 110, 80)), (1f, Rgb(96, 84, 60)) };
        // Mushrooms: no green youth - a pale button, its colour as it opens, then old, collapsing and rotting.
        keys[(int)FruitRamp.AgaricRed] = new[] { (0f, Rgb(242, 172, 92)), (0.45f, Rgb(238, 96, 40)), (0.74f, Rgb(216, 32, 24)), (0.86f, Rgb(202, 40, 26)), (0.93f, Rgb(200, 112, 52)), (1f, Rgb(110, 70, 40)) };
        keys[(int)FruitRamp.MushroomWhite] = new[] { (0f, Rgb(250, 248, 240)), (0.74f, Rgb(246, 242, 228)), (0.86f, Rgb(236, 226, 200)), (0.93f, Rgb(202, 186, 152)), (1f, Rgb(130, 110, 80)) };
        keys[(int)FruitRamp.PorciniBrown] = new[] { (0f, Rgb(216, 188, 142)), (0.45f, Rgb(192, 142, 86)), (0.74f, Rgb(152, 96, 50)), (0.86f, Rgb(132, 82, 44)), (0.93f, Rgb(102, 70, 44)), (1f, Rgb(70, 52, 36)) };
        keys[(int)FruitRamp.ChanterelleGold] = new[] { (0f, Rgb(250, 226, 142)), (0.45f, Rgb(250, 202, 70)), (0.74f, Rgb(252, 192, 62)), (0.86f, Rgb(244, 174, 52)), (0.93f, Rgb(192, 130, 50)), (1f, Rgb(120, 86, 44)) };
        keys[(int)FruitRamp.MorelHoney] = new[] { (0f, Rgb(202, 182, 142)), (0.45f, Rgb(192, 152, 100)), (0.74f, Rgb(172, 122, 70)), (0.86f, Rgb(152, 104, 60)), (0.93f, Rgb(112, 80, 50)), (1f, Rgb(70, 54, 40)) };
        keys[(int)FruitRamp.ParasolTan] = new[] { (0f, Rgb(202, 172, 132)), (0.45f, Rgb(216, 192, 152)), (0.74f, Rgb(228, 208, 172)), (0.86f, Rgb(216, 196, 160)), (0.93f, Rgb(182, 158, 122)), (1f, Rgb(110, 90, 66)) };
        keys[(int)FruitRamp.InkCapInk] = new[] { (0f, Rgb(252, 250, 246)), (0.74f, Rgb(246, 244, 240)), (0.84f, Rgb(202, 198, 202)), (0.9f, Rgb(72, 68, 78)), (1f, Rgb(30, 28, 34)) };
        keys[(int)FruitRamp.GlowcapBlue] = new[] { (0f, Rgb(152, 222, 242)), (0.45f, Rgb(92, 202, 250)), (0.74f, Rgb(62, 192, 255)), (0.86f, Rgb(62, 172, 242)), (0.93f, Rgb(82, 122, 152)), (1f, Rgb(60, 70, 80)) };
        // Vegetables.
        keys[(int)FruitRamp.Carrot] = new[] { (0f, Rgb(222, 192, 122)), (0.45f, Rgb(242, 152, 50)), (0.74f, Rgb(246, 120, 24)), (0.86f, Rgb(232, 110, 26)), (0.93f, Rgb(192, 100, 40)), (1f, Rgb(110, 70, 40)) };
        keys[(int)FruitRamp.Beetroot] = new[] { (0f, Rgb(192, 82, 112)), (0.45f, Rgb(152, 30, 70)), (0.74f, Rgb(122, 16, 56)), (0.86f, Rgb(110, 16, 50)), (0.93f, Rgb(92, 30, 46)), (1f, Rgb(60, 36, 36)) };
        keys[(int)FruitRamp.Onion] = new[] { (0f, Rgb(236, 232, 200)), (0.45f, Rgb(228, 212, 150)), (0.74f, Rgb(216, 162, 80)), (0.86f, Rgb(202, 142, 70)), (0.93f, Rgb(162, 110, 60)), (1f, Rgb(100, 76, 50)) };
        keys[(int)FruitRamp.Potato] = new[] { (0f, Rgb(232, 214, 172)), (0.45f, Rgb(222, 192, 142)), (0.74f, Rgb(202, 162, 110)), (0.86f, Rgb(188, 148, 100)), (0.93f, Rgb(152, 132, 80)), (1f, Rgb(90, 80, 50)) };
        keys[(int)FruitRamp.Tomato] = new[] { (0f, Rgb(80, 140, 50)), (0.45f, Rgb(132, 186, 70)), (0.6f, Rgb(222, 172, 60)), (0.74f, Rgb(230, 46, 30)), (0.86f, Rgb(216, 36, 30)), (0.93f, Rgb(162, 30, 30)), (1f, Rgb(100, 52, 32)) };
        keys[(int)FruitRamp.PepperRed] = new[] { (0f, Rgb(60, 122, 40)), (0.45f, Rgb(70, 142, 46)), (0.6f, Rgb(122, 100, 40)), (0.74f, Rgb(212, 30, 26)), (0.86f, Rgb(202, 28, 26)), (0.93f, Rgb(152, 30, 30)), (1f, Rgb(90, 50, 30)) };
        keys[(int)FruitRamp.PepperYellow] = new[] { (0f, Rgb(60, 122, 40)), (0.45f, Rgb(70, 142, 46)), (0.6f, Rgb(172, 172, 40)), (0.74f, Rgb(252, 208, 30)), (0.86f, Rgb(246, 196, 30)), (0.93f, Rgb(202, 150, 40)), (1f, Rgb(110, 90, 40)) };
        keys[(int)FruitRamp.Pumpkin] = new[] { (0f, Rgb(80, 132, 50)), (0.45f, Rgb(112, 152, 60)), (0.6f, Rgb(222, 172, 60)), (0.74f, Rgb(242, 122, 24)), (0.86f, Rgb(232, 110, 24)), (0.93f, Rgb(192, 100, 40)), (1f, Rgb(110, 76, 40)) };
        keys[(int)FruitRamp.CornKernel] = new[] { (0f, Rgb(242, 242, 202)), (0.45f, Rgb(246, 238, 162)), (0.74f, Rgb(252, 212, 60)), (0.86f, Rgb(246, 196, 50)), (0.93f, Rgb(216, 172, 60)), (1f, Rgb(140, 110, 60)) };
        keys[(int)FruitRamp.CornHusk] = new[] { (0f, Rgb(112, 172, 70)), (0.6f, Rgb(132, 182, 80)), (0.8f, Rgb(192, 192, 112)), (0.9f, Rgb(216, 198, 132)), (1f, Rgb(152, 132, 92)) };
        keys[(int)FruitRamp.CornSilk] = new[] { (0f, Rgb(242, 242, 182)), (0.5f, Rgb(232, 202, 142)), (0.74f, Rgb(172, 112, 60)), (1f, Rgb(100, 70, 40)) };
        keys[(int)FruitRamp.WheatEar] = new[] { (0f, Rgb(122, 172, 70)), (0.45f, Rgb(152, 182, 80)), (0.65f, Rgb(216, 202, 112)), (0.74f, Rgb(238, 202, 100)), (0.86f, Rgb(228, 188, 96)), (0.93f, Rgb(172, 152, 96)), (1f, Rgb(110, 100, 76)) };
        keys[(int)FruitRamp.BeanPod] = new[] { (0f, Rgb(122, 182, 70)), (0.45f, Rgb(102, 172, 60)), (0.74f, Rgb(92, 162, 56)), (0.86f, Rgb(152, 172, 70)), (0.93f, Rgb(192, 172, 102)), (1f, Rgb(132, 112, 70)) };
        keys[(int)FruitRamp.CabbageHead] = new[] { (0f, Rgb(172, 222, 152)), (0.45f, Rgb(152, 208, 162)), (0.74f, Rgb(152, 202, 172)), (0.86f, Rgb(172, 202, 152)), (0.93f, Rgb(192, 192, 112)), (1f, Rgb(120, 110, 70)) };
        keys[(int)FruitRamp.Lettuce] = new[] { (0f, Rgb(202, 242, 142)), (0.45f, Rgb(172, 228, 110)), (0.74f, Rgb(152, 216, 90)), (0.86f, Rgb(162, 202, 80)), (0.93f, Rgb(182, 182, 80)), (1f, Rgb(120, 100, 60)) };
        keys[(int)FruitRamp.Strawberry] = new[] { (0f, Rgb(152, 192, 92)), (0.45f, Rgb(238, 238, 198)), (0.6f, Rgb(242, 182, 152)), (0.74f, Rgb(228, 30, 40)), (0.86f, Rgb(202, 20, 36)), (0.93f, Rgb(142, 20, 30)), (1f, Rgb(80, 30, 26)) };
        // The fantasy fruit and roots (most of them glow).
        keys[(int)FruitRamp.Moonfruit] = new[] { (0f, Rgb(152, 182, 202)), (0.45f, Rgb(172, 202, 228)), (0.74f, Rgb(218, 238, 255)), (0.86f, Rgb(228, 242, 255)), (0.93f, Rgb(172, 182, 202)), (1f, Rgb(100, 100, 120)) };
        keys[(int)FruitRamp.Emberfruit] = new[] { (0f, Rgb(122, 62, 40)), (0.45f, Rgb(182, 72, 30)), (0.74f, Rgb(255, 122, 30)), (0.86f, Rgb(255, 152, 40)), (0.93f, Rgb(172, 72, 30)), (1f, Rgb(70, 40, 30)) };
        keys[(int)FruitRamp.Starfruit] = new[] { (0f, Rgb(102, 162, 60)), (0.45f, Rgb(152, 192, 70)), (0.65f, Rgb(222, 216, 70)), (0.74f, Rgb(252, 212, 50)), (0.86f, Rgb(250, 192, 40)), (0.93f, Rgb(202, 142, 40)), (1f, Rgb(120, 90, 40)) };
        keys[(int)FruitRamp.GemAmethyst] = new[] { (0f, Rgb(152, 132, 172)), (0.45f, Rgb(172, 122, 222)), (0.74f, Rgb(182, 102, 252)), (0.86f, Rgb(172, 92, 242)), (0.93f, Rgb(112, 82, 142)), (1f, Rgb(70, 60, 80)) };
        keys[(int)FruitRamp.GemRuby] = new[] { (0f, Rgb(172, 132, 142)), (0.45f, Rgb(222, 92, 112)), (0.74f, Rgb(252, 42, 72)), (0.86f, Rgb(242, 32, 62)), (0.93f, Rgb(142, 52, 62)), (1f, Rgb(80, 50, 50)) };
        keys[(int)FruitRamp.GemEmerald] = new[] { (0f, Rgb(132, 172, 152)), (0.45f, Rgb(92, 212, 142)), (0.74f, Rgb(42, 242, 142)), (0.86f, Rgb(32, 232, 132)), (0.93f, Rgb(62, 132, 92)), (1f, Rgb(50, 70, 60)) };
        keys[(int)FruitRamp.Frostberry] = new[] { (0f, Rgb(152, 192, 172)), (0.45f, Rgb(192, 222, 228)), (0.74f, Rgb(202, 238, 255)), (0.86f, Rgb(212, 242, 255)), (0.93f, Rgb(152, 172, 192)), (1f, Rgb(100, 104, 120)) };
        keys[(int)FruitRamp.Glowberry] = new[] { (0f, Rgb(112, 162, 92)), (0.45f, Rgb(112, 202, 172)), (0.74f, Rgb(62, 242, 212)), (0.86f, Rgb(62, 252, 222)), (0.93f, Rgb(62, 142, 122)), (1f, Rgb(50, 70, 60)) };
        keys[(int)FruitRamp.NightshadeBerry] = new[] { (0f, Rgb(102, 152, 60)), (0.45f, Rgb(112, 142, 60)), (0.6f, Rgb(92, 62, 82)), (0.74f, Rgb(42, 24, 52)), (0.86f, Rgb(32, 20, 42)), (0.93f, Rgb(52, 36, 42)), (1f, Rgb(46, 40, 34)) };
        keys[(int)FruitRamp.MandrakeRoot] = new[] { (0f, Rgb(222, 202, 162)), (0.45f, Rgb(208, 172, 122)), (0.74f, Rgb(192, 148, 98)), (0.86f, Rgb(172, 132, 88)), (0.93f, Rgb(132, 102, 70)), (1f, Rgb(80, 64, 46)) };
        keys[(int)FruitRamp.Emberroot] = new[] { (0f, Rgb(202, 122, 82)), (0.45f, Rgb(222, 92, 40)), (0.74f, Rgb(255, 82, 22)), (0.86f, Rgb(252, 102, 30)), (0.93f, Rgb(152, 62, 30)), (1f, Rgb(70, 40, 30)) };
        keys[(int)FruitRamp.EmberFlame] = new[] { (0f, Rgb(212, 142, 62)), (0.5f, Rgb(236, 102, 32)), (0.8f, Rgb(228, 72, 28)), (1f, Rgb(122, 60, 40)) };
        keys[(int)FruitRamp.PetalYellow] = new[] { (0f, Rgb(212, 202, 92)), (0.35f, Rgb(252, 222, 62)), (0.75f, Rgb(250, 214, 52)), (1f, Rgb(182, 152, 82)) };
        keys[(int)FruitRamp.PetalPurple] = new[] { (0f, Rgb(152, 102, 182)), (0.35f, Rgb(176, 122, 232)), (0.75f, Rgb(190, 142, 240)), (1f, Rgb(142, 116, 132)) };
        return keys;
    }

    /// <summary>True for the ramps of produce that gives off light: their rows of the emission map are lit.</summary>
    public static bool Glows(FruitRamp ramp)
    {
        switch (ramp)
        {
            case FruitRamp.BloomMoon:
            case FruitRamp.BloomTwilight:
            case FruitRamp.BloomFrost:
            case FruitRamp.GlowcapBlue:
            case FruitRamp.Moonfruit:
            case FruitRamp.Emberfruit:
            case FruitRamp.GemAmethyst:
            case FruitRamp.GemRuby:
            case FruitRamp.GemEmerald:
            case FruitRamp.Frostberry:
            case FruitRamp.Glowberry:
            case FruitRamp.Emberroot:
            case FruitRamp.EmberFlame:
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The light a ramp gives off at a column and shade: black unless it <see cref="Glows"/>; then its own colour, faint
    /// while young, brightest when ripe, going out as it rots (and a little dimmer on the darker shades, so the facets show).
    /// </summary>
    public static Color32 Emission(FruitRamp ramp, int column, int shade)
    {
        if (!Glows(ramp))
            return new Color32(0, 0, 0, 255);
        float t = Mathf.Clamp(column, 0, Columns - 1) / (float)(Columns - 1);
        float glow = t < 0.74f ? Mathf.Lerp(0.25f, 1f, Mathf.Clamp01((t - 0.3f) / 0.44f)) : t <= 0.86f ? 1f : Mathf.Lerp(1f, 0.08f, (t - 0.86f) / 0.14f);
        glow *= Mathf.Lerp(0.6f, 1f, Mathf.Clamp(shade, 0, Shades - 1) / (float)(Shades - 1));
        Color32 c = Color(ramp, column, Shades - 1);
        return new Color32((byte)Mathf.RoundToInt(c.r * glow), (byte)Mathf.RoundToInt(c.g * glow), (byte)Mathf.RoundToInt(c.b * glow), 255);
    }

    /// <summary>The column of a ripeness (0 to 1).</summary>
    public static int Column(float ripeness) => Mathf.Clamp(Mathf.RoundToInt(ripeness * (Columns - 1)), 0, Columns - 1);

    /// <summary>The colour of a ramp at a column and shade.</summary>
    public static Color32 Color(FruitRamp ramp, int column, int shade)
    {
        (float, Color32)[] keys = Keys[Mathf.Clamp((int)ramp, 0, Ramps - 1)];
        float t = Mathf.Clamp(column, 0, Columns - 1) / (float)(Columns - 1);
        Color32 c = keys[keys.Length - 1].Item2;
        for (int k = 1; k < keys.Length; k++)
        {
            if (t > keys[k].Item1)
                continue;
            float span = keys[k].Item1 - keys[k - 1].Item1;
            c = Color32.Lerp(keys[k - 1].Item2, keys[k].Item2, span > 0f ? (t - keys[k - 1].Item1) / span : 1f);
            break;
        }
        float f = ShadeFactor[Mathf.Clamp(shade, 0, Shades - 1)];
        return new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(c.r * f), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * f), 0, 255),
            (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * f), 0, 255), 255);
    }

    /// <summary>
    /// The UV of a ramp's colour at a column and shade: the centre of its block of pixels (on a pixel corner, so with point
    /// filtering every pixel the UV could land on has the colour).
    /// </summary>
    public static Vector2 Uv(FruitRamp ramp, int column, int shade)
    {
        int x = Mathf.Clamp(column, 0, Columns - 1) * BlockPixels + BlockPixels / 2;
        int y = ((int)ramp * Shades + Mathf.Clamp(shade, 0, Shades - 1)) * BlockPixels + BlockPixels / 2;
        return new Vector2(x / (float)Width, y / (float)Height);
    }

    /// <summary>The ramp, column and shade under a UV (the inverse of <see cref="Uv"/>).</summary>
    public static void At(Vector2 uv, out FruitRamp ramp, out int column, out int shade)
    {
        int x = Mathf.Clamp((int)(uv.x * Width), 0, Width - 1), y = Mathf.Clamp((int)(uv.y * Height), 0, Height - 1);
        column = x / BlockPixels;
        int row = y / BlockPixels;
        ramp = (FruitRamp)(row / Shades);
        shade = row % Shades;
    }

    /// <summary>The emission map's pixels, in the palette's layout and order (<see cref="Pixels"/>): black except the glowing ramps.</summary>
    public static Color32[] EmissionPixels()
    {
        var pixels = new Color32[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            int row = y / BlockPixels;
            int ramp = row / Shades, shade = row % Shades;
            for (int x = 0; x < Width; x++)
                pixels[y * Width + x] = ramp < Ramps ? Emission((FruitRamp)ramp, x / BlockPixels, shade) : new Color32(0, 0, 0, 255);
        }
        return pixels;
    }

    /// <summary>The texture's pixels, row by row from the bottom (spare ramps are a neutral grey).</summary>
    public static Color32[] Pixels()
    {
        var pixels = new Color32[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            int row = y / BlockPixels;
            int ramp = row / Shades, shade = row % Shades;
            for (int x = 0; x < Width; x++)
                pixels[y * Width + x] = ramp < Ramps ? Color((FruitRamp)ramp, x / BlockPixels, shade) : new Color32(128, 128, 128, 255);
        }
        return pixels;
    }
}
