using System.Collections.Generic;
using UnityEngine;

// The produce of the herbs, flowers, mushrooms, vegetables and fantasy plants (TreeFruit.Chamomile onwards): flower heads,
// herb sprigs, mushrooms, roots with their leaves, vegetables and the fantasy fruit. Each is built standing away from its
// spot up the y axis (a flower on its neck, a mushroom on its stem, a tomato hanging from its stalk) and then turned over
// into the fruit's frame (its body down the y axis from the spot), so the spots' rules hold for all of them: a standing
// mushroom's spot hangs up, a hanging berry's down. Flowers and mushrooms change shape as they ripen (see Stages): a bud or
// a button while young, open when ripe, gone over at the end (a seed head, a hip, a pod, an old flat cap).
public static partial class LowPolyFruitBuilder
{
    private const int FormYoung = 3, FormOld = 4;

    /// <summary>The ripeness at which a bud opens (a button mushroom spreads its cap), and the one at which a flower goes over.</summary>
    private const float OpensAt = 0.6f, GoesOverAt = 0.9f;

    /// <summary>True for the produce of the herbs, flowers, mushrooms, vegetables and fantasy plants (not the tree fruit).</summary>
    public static bool IsProduce(TreeFruit kind) => kind >= TreeFruit.Chamomile;

    /// <summary>
    /// The shapes a kind goes through as it ripens: 1, it only grows and colours (the tree fruit, herbs, vegetables, the
    /// fantasy fruit); 2, a bud, then open (bluebells and foxgloves); 3, a bud or a button, open, then gone over (the other
    /// flowers to a seed head, a hip or a pod; the mushrooms to an old flat cap).
    /// </summary>
    public static int Stages(TreeFruit kind)
    {
        switch (kind)
        {
            case TreeFruit.Chamomile:
            case TreeFruit.Moonpetal:
            case TreeFruit.Frostbloom:
            case TreeFruit.TwilightBloom:
            case TreeFruit.Daisy:
            case TreeFruit.Poppy:
            case TreeFruit.Sunflower:
            case TreeFruit.Tulip:
            case TreeFruit.Rose:
            case TreeFruit.Lily:
            case TreeFruit.Dandelion:
            case TreeFruit.FlyAgaric:
            case TreeFruit.Porcini:
            case TreeFruit.Chanterelle:
            case TreeFruit.ShaggyInkCap:
            case TreeFruit.Parasol:
            case TreeFruit.Glowcap:
                return 3;
            case TreeFruit.Bluebell:
            case TreeFruit.Foxglove:
                return 2;
            default:
                return 1;
        }
    }

    /// <summary>True when a kind's shape changes as it ripens (a bud opening, a mushroom spreading its cap), not only its size and colour.</summary>
    public static bool ChangesShape(TreeFruit kind) => Stages(kind) > 1;

    /// <summary>True for the produce that is a flower (its skin is petals): a daisy, a rose, a lavender spike, a bell.</summary>
    public static bool IsBloom(TreeFruit kind)
    {
        switch (kind)
        {
            case TreeFruit.Chamomile:
            case TreeFruit.Lavender:
            case TreeFruit.Moonpetal:
            case TreeFruit.Frostbloom:
            case TreeFruit.TwilightBloom:
            case TreeFruit.Daisy:
            case TreeFruit.Poppy:
            case TreeFruit.Sunflower:
            case TreeFruit.Tulip:
            case TreeFruit.Bluebell:
            case TreeFruit.Rose:
            case TreeFruit.Lily:
            case TreeFruit.Foxglove:
            case TreeFruit.Dandelion:
                return true;
            default:
                return false;
        }
    }

    /// <summary>The shape a fruit hanging (or standing) on its plant takes at a ripeness.</summary>
    private static int FormFor(TreeFruit kind, float ripeness, float pick)
    {
        int stages = Stages(kind);
        if (stages > 1 && ripeness < OpensAt)
            return FormYoung;
        if (stages > 2 && ripeness >= GoesOverAt)
            return FormOld;
        return pick < LeafChance(kind) ? FormFruitWithLeaf : FormFruit;
    }

    // ------------------------------------------------------------------ what each kind is like

    private static int PlantVarieties(TreeFruit kind)
    {
        switch (kind)
        {
            case TreeFruit.Tulip:
            case TreeFruit.Rose:
            case TreeFruit.Gemfruit:
                return 3;
            case TreeFruit.Lily:
            case TreeFruit.Pepper:
                return 2;
            default:
                return 1;
        }
    }

    private static string PlantVarietyName(TreeFruit kind, int variety)
    {
        switch (kind)
        {
            case TreeFruit.Tulip: return variety == 1 ? "Yellow" : variety == 2 ? "Pink" : "Red";
            case TreeFruit.Rose: return variety == 1 ? "Pink" : variety == 2 ? "White" : "Red";
            case TreeFruit.Gemfruit: return variety == 1 ? "Ruby" : variety == 2 ? "Emerald" : "Amethyst";
            case TreeFruit.Lily: return variety == 1 ? "Orange" : "White";
            case TreeFruit.Pepper: return variety == 1 ? "Yellow" : "Red";
            default: return "";
        }
    }

    // Parts of the produce: Skin is the main body (a flower's petals, a cap, a vegetable, a herb's leaves), so every kind
    // has it; Blush a second colour (a corn's husk, a mandrake's bells); Heart a flower's middle or a mushroom's gills;
    // Calyx a third (a flower's seed head once it has gone over, a fly agaric's warts, a parasol's scales, an ember's
    // flame); Stem the stalk or stipe; Leaf the green leaves, as on the trees.
    private static FruitRamp PlantRampOf(TreeFruit kind, int variety, FruitPart part)
    {
        switch (part)
        {
            case FruitPart.Leaf: return FruitRamp.Leaf;
            case FruitPart.Petal: return PetalOf(kind);
            case FruitPart.Skin: return PlantSkin(kind, variety);
            case FruitPart.Blush: return PlantBlush(kind, variety);
            case FruitPart.Heart: return PlantHeart(kind, variety);
            case FruitPart.Calyx: return PlantCalyx(kind, variety);
            default: return PlantStem(kind, variety);
        }
    }

    private static FruitRamp PlantSkin(TreeFruit kind, int variety)
    {
        switch (kind)
        {
            case TreeFruit.Chamomile:
            case TreeFruit.Daisy: return FruitRamp.BloomWhite;
            case TreeFruit.Lavender: return FruitRamp.BloomViolet;
            case TreeFruit.Mint: return FruitRamp.HerbMint;
            case TreeFruit.Sage: return FruitRamp.HerbSage;
            case TreeFruit.Rosemary: return FruitRamp.HerbRosemary;
            case TreeFruit.Basil: return FruitRamp.HerbBasil;
            case TreeFruit.Mandrake: return FruitRamp.MandrakeRoot;
            case TreeFruit.Nightshade: return FruitRamp.NightshadeBerry;
            case TreeFruit.Moonpetal: return FruitRamp.BloomMoon;
            case TreeFruit.Emberroot: return FruitRamp.Emberroot;
            case TreeFruit.Frostbloom: return FruitRamp.BloomFrost;
            case TreeFruit.TwilightBloom: return FruitRamp.BloomTwilight;
            case TreeFruit.Poppy: return FruitRamp.BloomRed;
            case TreeFruit.Sunflower:
            case TreeFruit.Dandelion: return FruitRamp.BloomYellow;
            case TreeFruit.Tulip: return variety == 1 ? FruitRamp.BloomYellow : variety == 2 ? FruitRamp.BloomPink : FruitRamp.BloomRed;
            case TreeFruit.Bluebell: return FruitRamp.BloomBlue;
            case TreeFruit.Rose: return variety == 1 ? FruitRamp.BloomPink : variety == 2 ? FruitRamp.BloomWhite : FruitRamp.BloomRed;
            case TreeFruit.Lily: return variety == 1 ? FruitRamp.BloomOrange : FruitRamp.BloomWhite;
            case TreeFruit.Foxglove: return FruitRamp.BloomMagenta;
            case TreeFruit.FlyAgaric: return FruitRamp.AgaricRed;
            case TreeFruit.Porcini: return FruitRamp.PorciniBrown;
            case TreeFruit.Chanterelle: return FruitRamp.ChanterelleGold;
            case TreeFruit.Morel: return FruitRamp.MorelHoney;
            case TreeFruit.Puffball: return FruitRamp.MushroomWhite;
            case TreeFruit.ShaggyInkCap: return FruitRamp.InkCapInk;
            case TreeFruit.Parasol: return FruitRamp.ParasolTan;
            case TreeFruit.Glowcap: return FruitRamp.GlowcapBlue;
            case TreeFruit.Carrot: return FruitRamp.Carrot;
            case TreeFruit.Potato: return FruitRamp.Potato;
            case TreeFruit.Tomato: return FruitRamp.Tomato;
            case TreeFruit.Cabbage: return FruitRamp.CabbageHead;
            case TreeFruit.Lettuce: return FruitRamp.Lettuce;
            case TreeFruit.Pumpkin: return FruitRamp.Pumpkin;
            case TreeFruit.Corn: return FruitRamp.CornKernel;
            case TreeFruit.Wheat: return FruitRamp.WheatEar;
            case TreeFruit.Bean: return FruitRamp.BeanPod;
            case TreeFruit.Onion: return FruitRamp.Onion;
            case TreeFruit.Beetroot: return FruitRamp.Beetroot;
            case TreeFruit.Pepper: return variety == 1 ? FruitRamp.PepperYellow : FruitRamp.PepperRed;
            case TreeFruit.Strawberry: return FruitRamp.Strawberry;
            case TreeFruit.Moonfruit: return FruitRamp.Moonfruit;
            case TreeFruit.Emberfruit: return FruitRamp.Emberfruit;
            case TreeFruit.Starfruit: return FruitRamp.Starfruit;
            case TreeFruit.Gemfruit: return variety == 1 ? FruitRamp.GemRuby : variety == 2 ? FruitRamp.GemEmerald : FruitRamp.GemAmethyst;
            case TreeFruit.Frostberry: return FruitRamp.Frostberry;
            case TreeFruit.Glowberry: return FruitRamp.Glowberry;
            default: return FruitRamp.BloomWhite;
        }
    }

    private static FruitRamp PlantBlush(TreeFruit kind, int variety)
    {
        switch (kind)
        {
            case TreeFruit.Mandrake: return FruitRamp.BloomViolet;
            case TreeFruit.Emberroot: return FruitRamp.EmberFlame;
            case TreeFruit.Corn: return FruitRamp.CornHusk;
            default: return PlantSkin(kind, variety);
        }
    }

    private static FruitRamp PlantHeart(TreeFruit kind, int variety)
    {
        switch (kind)
        {
            case TreeFruit.Chamomile:
            case TreeFruit.Daisy:
            case TreeFruit.Dandelion:
            case TreeFruit.Rose:
            case TreeFruit.Lily:
            case TreeFruit.Moonpetal:
            case TreeFruit.TwilightBloom:
            case TreeFruit.Mandrake: return FruitRamp.HeartYellow;
            case TreeFruit.Poppy:
            case TreeFruit.Sunflower:
            case TreeFruit.Tulip: return FruitRamp.HeartDark;
            case TreeFruit.Foxglove: return FruitRamp.BloomWhite;
            case TreeFruit.FlyAgaric:
            case TreeFruit.Parasol: return FruitRamp.MushroomWhite;
            case TreeFruit.Porcini: return FruitRamp.ParasolTan;
            case TreeFruit.Emberroot: return FruitRamp.EmberFlame;
            case TreeFruit.Lettuce: return FruitRamp.CabbageHead;
            default: return PlantSkin(kind, variety);
        }
    }

    private static FruitRamp PlantCalyx(TreeFruit kind, int variety)
    {
        switch (kind)
        {
            case TreeFruit.Chamomile:
            case TreeFruit.Daisy:
            case TreeFruit.Sunflower: return FruitRamp.SeedDisk;
            case TreeFruit.Dandelion:
            case TreeFruit.Moonpetal:
            case TreeFruit.TwilightBloom:
            case TreeFruit.Frostbloom: return FruitRamp.SeedPuff;
            case TreeFruit.Rose: return FruitRamp.RoseHip;
            case TreeFruit.Poppy:
            case TreeFruit.Tulip:
            case TreeFruit.Lily: return FruitRamp.PoppyPod;
            case TreeFruit.FlyAgaric: return FruitRamp.MushroomWhite;
            case TreeFruit.Parasol: return FruitRamp.PorciniBrown;
            case TreeFruit.ShaggyInkCap: return FruitRamp.ParasolTan;
            case TreeFruit.Emberroot:
            case TreeFruit.Emberfruit: return FruitRamp.EmberFlame;
            case TreeFruit.Corn: return FruitRamp.CornSilk;
            default: return FruitRamp.Calyx;
        }
    }

    private static FruitRamp PlantStem(TreeFruit kind, int variety)
    {
        switch (kind)
        {
            case TreeFruit.FlyAgaric:
            case TreeFruit.Porcini:
            case TreeFruit.Morel:
            case TreeFruit.Puffball:
            case TreeFruit.ShaggyInkCap:
            case TreeFruit.Glowcap: return FruitRamp.MushroomWhite;
            case TreeFruit.Parasol: return FruitRamp.ParasolTan;
            case TreeFruit.Chanterelle: return FruitRamp.ChanterelleGold;
            case TreeFruit.Mint: return FruitRamp.HerbMint;
            case TreeFruit.Basil: return FruitRamp.HerbBasil;
            case TreeFruit.Sage: return FruitRamp.HerbSage;
            case TreeFruit.Beetroot: return FruitRamp.Beetroot;
            case TreeFruit.Corn: return FruitRamp.CornHusk;
            case TreeFruit.Wheat: return FruitRamp.WheatEar;
            default: return FruitRamp.Stem;
        }
    }

    /// <summary>The colour of the flowers a plant opens before its produce sets (on the flower's scale, like the trees' blossom).</summary>
    private static FruitRamp PlantPetalOf(TreeFruit kind)
    {
        switch (kind)
        {
            case TreeFruit.Tomato:
            case TreeFruit.Pumpkin:
            case TreeFruit.Sunflower:
            case TreeFruit.Dandelion:
            case TreeFruit.Cabbage:
            case TreeFruit.Lettuce: return FruitRamp.PetalYellow;
            case TreeFruit.Nightshade:
            case TreeFruit.Starfruit:
            case TreeFruit.Lavender:
            case TreeFruit.Mint:
            case TreeFruit.Sage:
            case TreeFruit.Rosemary:
            case TreeFruit.Mandrake:
            case TreeFruit.TwilightBloom:
            case TreeFruit.Bluebell: return FruitRamp.PetalPurple;
            case TreeFruit.Rose:
            case TreeFruit.Tulip:
            case TreeFruit.Poppy:
            case TreeFruit.Foxglove:
            case TreeFruit.Gemfruit: return FruitRamp.PetalPink;
            case TreeFruit.Moonfruit: return FruitRamp.PetalBlush;
            case TreeFruit.Emberfruit:
            case TreeFruit.Emberroot:
            case TreeFruit.Corn:
            case TreeFruit.Wheat: return FruitRamp.PetalCream;
            case TreeFruit.Glowberry:
            case TreeFruit.Beetroot: return FruitRamp.PetalGreen;
            default: return FruitRamp.PetalWhite;
        }
    }

    private static float PlantLeafChance(TreeFruit kind) =>
        kind == TreeFruit.Moonfruit || kind == TreeFruit.Emberfruit || kind == TreeFruit.Starfruit || kind == TreeFruit.Gemfruit ? 0.3f : 0f;

    /// <summary>How much larger than life the produce is drawn: the small flowers most, the vegetables not at all.</summary>
    private static float PlantEnlargement(TreeFruit kind)
    {
        switch (kind)
        {
            case TreeFruit.Chamomile: return 1.8f;
            case TreeFruit.Bluebell:
            case TreeFruit.Dandelion:
            case TreeFruit.Nightshade: return 1.5f;
            case TreeFruit.Daisy:
            case TreeFruit.Foxglove:
            case TreeFruit.Lavender:
            case TreeFruit.Moonpetal:
            case TreeFruit.Frostbloom:
            case TreeFruit.TwilightBloom:
            case TreeFruit.Frostberry:
            case TreeFruit.Glowberry: return 1.4f;
            case TreeFruit.Poppy:
            case TreeFruit.Rose: return 1.35f;
            case TreeFruit.Tulip:
            case TreeFruit.Lily:
            case TreeFruit.Sunflower:
            case TreeFruit.Glowcap:
            case TreeFruit.Strawberry:
            case TreeFruit.Moonfruit:
            case TreeFruit.Emberfruit:
            case TreeFruit.Starfruit:
            case TreeFruit.Gemfruit: return 1.3f;
            case TreeFruit.Mandrake:
            case TreeFruit.Mint:
            case TreeFruit.Sage:
            case TreeFruit.Rosemary:
            case TreeFruit.Basil: return 1.25f;
            case TreeFruit.Chanterelle: return 1.2f;
            case TreeFruit.Morel:
            case TreeFruit.Wheat: return 1.15f;
            case TreeFruit.FlyAgaric:
            case TreeFruit.Porcini:
            case TreeFruit.Puffball:
            case TreeFruit.ShaggyInkCap:
            case TreeFruit.Tomato:
            case TreeFruit.Bean:
            case TreeFruit.Potato: return 1.1f;
            default: return 1f;
        }
    }

    private static readonly Dictionary<TreeFruit, float> PlantSizes = new Dictionary<TreeFruit, float>();

    /// <summary>How big a kind of produce is as drawn: the most it reaches along any axis, ripe and full size.</summary>
    private static float PlantSize(TreeFruit kind)
    {
        if (PlantSizes.TryGetValue(kind, out float size))
            return size;
        Template t = TemplateFor(kind, TreeDetail.High, FormFruit);
        Vector3 min = Vector3.one * float.MaxValue, max = Vector3.one * float.MinValue;
        foreach (Vector3 c in t.Corners)
        {
            min = Vector3.Min(min, c);
            max = Vector3.Max(max, c);
        }
        Vector3 d = max - min;
        PlantSizes[kind] = size = Mathf.Max(d.x, Mathf.Max(d.y, d.z));
        return size;
    }

    /// <summary>How long a petal of the flowers a plant opens before its produce is.</summary>
    private static float PlantPetal(TreeFruit kind)
    {
        switch (kind)
        {
            case TreeFruit.Pumpkin:
            case TreeFruit.Sunflower: return 0.03f;
            case TreeFruit.Lily: return 0.025f;
            case TreeFruit.Poppy: return 0.022f;
            case TreeFruit.Moonfruit:
            case TreeFruit.Emberfruit:
            case TreeFruit.Starfruit:
            case TreeFruit.Gemfruit:
            case TreeFruit.Rose:
            case TreeFruit.Tulip: return 0.02f;
            case TreeFruit.Tomato:
            case TreeFruit.Bean:
            case TreeFruit.Strawberry:
            case TreeFruit.Frostberry:
            case TreeFruit.Glowberry: return 0.012f;
            case TreeFruit.Pepper: return 0.01f;
            case TreeFruit.Nightshade: return 0.008f;
            default: return 0.012f;
        }
    }

    // ------------------------------------------------------------------ building the shapes

    private static void MakePlant(Template t, TreeFruit kind, TreeDetail detail, int form, TreeRandom rng)
    {
        int stage = form == FormYoung ? 0 : form == FormOld ? 2 : 1;
        bool leaf = form == FormFruitWithLeaf;
        switch (kind)
        {
            case TreeFruit.Chamomile:
                Head(t, rng, detail, stage, new HeadPlan { Neck = 0.006f, Disc = 0.0045f, Dome = 1.3f, Ray = 0.0085f, RayWidth = 0.0034f, Rays = 13, Layers = 1, Droop = 0.35f });
                break;
            case TreeFruit.Daisy:
                Head(t, rng, detail, stage, new HeadPlan { Neck = 0.008f, Disc = 0.0064f, Dome = 0.55f, Ray = 0.0158f, RayWidth = 0.0046f, Rays = 16, Layers = 1, Droop = 0.06f });
                break;
            case TreeFruit.Sunflower:
                Head(t, rng, detail, stage, new HeadPlan { Neck = 0.03f, Disc = 0.1f, Dome = 0.22f, Ray = 0.07f, RayWidth = 0.032f, Rays = 18, Layers = 2, Droop = 0.12f, Rise = 0.2f });
                break;
            case TreeFruit.Dandelion:
                Head(t, rng, detail, stage, new HeadPlan { Neck = 0.008f, Disc = 0.008f, Dome = 0.6f, Ray = 0.013f, RayWidth = 0.003f, Rays = 12, Layers = 2, Droop = -0.05f, Rise = 0.55f, Puff = true });
                break;
            case TreeFruit.Moonpetal:
                StarFlower(t, rng, detail, stage, new StarPlan { Petals = 6, Neck = 0.008f, Length = 0.026f, Width = 0.015f, Rise = 0.55f, Curl = 0.5f, Cup = 0.35f, Widest = 0.5f, Tip = 0.15f, Heart = 0.004f, Stamens = true });
                break;
            case TreeFruit.TwilightBloom:
                StarFlower(t, rng, detail, stage, new StarPlan { Petals = 5, Neck = 0.008f, Length = 0.028f, Width = 0.011f, Rise = 0.25f, Curl = -0.6f, Cup = 0.15f, Widest = 0.4f, Tip = 0f, Heart = 0.004f, Stamens = true });
                break;
            case TreeFruit.Frostbloom:
                StarFlower(t, rng, detail, stage, new StarPlan { Petals = 6, Neck = 0.007f, Length = 0.024f, Width = 0.014f, Rise = 0.6f, Curl = 0f, Cup = 0f, Widest = 0.6f, Tip = 0f, Heart = 0.0035f, Crystal = true });
                break;
            case TreeFruit.Poppy: Poppy(t, rng, detail, stage); break;
            case TreeFruit.Tulip: Tulip(t, rng, detail, stage); break;
            case TreeFruit.Rose: Rose(t, rng, detail, stage); break;
            case TreeFruit.Lily: Lily(t, rng, detail, stage); break;
            case TreeFruit.Bluebell: Bell(t, rng, detail, stage, 0.017f, 0.0052f, 0.0082f, 6, 0.004f); break;
            case TreeFruit.Foxglove: Bell(t, rng, detail, stage, 0.036f, 0.0085f, 0.0135f, 5, 0.006f); break;
            case TreeFruit.Lavender: Spike(t, rng, detail); break;
            case TreeFruit.Mint: Sprig(t, rng, detail, 0.065f, 0.03f, 0.62f, 0.25f, -0.45f, 3); break;
            case TreeFruit.Basil: Sprig(t, rng, detail, 0.06f, 0.036f, 0.62f, 0.55f, -0.35f, 3); break;
            case TreeFruit.Sage: Sprig(t, rng, detail, 0.07f, 0.036f, 0.4f, 0.12f, -0.25f, 3); break;
            case TreeFruit.Rosemary: Rosemary(t, rng, detail); break;
            case TreeFruit.Mandrake: Mandrake(t, rng, detail); break;
            case TreeFruit.Emberroot: Emberroot(t, rng, detail); break;
            case TreeFruit.Nightshade: Berries(t, rng, detail, Pick(detail, 3, 4, 5), 0.005f, 0.008f, 0.01f, false, true); break;
            case TreeFruit.Frostberry: Berries(t, rng, detail, Pick(detail, 3, 5, 6), 0.0075f, 0.009f, 0.008f, true, false); break;
            case TreeFruit.Glowberry: Berries(t, rng, detail, Pick(detail, 4, 6, 8), 0.0068f, 0.009f, 0.008f, false, false); break;
            case TreeFruit.FlyAgaric:
                Mushroom(t, rng, detail, stage, new MushroomPlan { Stem = 0.085f, StemRadius = 0.0085f, Foot = 0.016f, Cap = 0.048f, CapHeight = 0.034f, Shape = CapShape.Convex, Ring = 0.72f, Spots = 8 });
                break;
            case TreeFruit.Porcini:
                Mushroom(t, rng, detail, stage, new MushroomPlan { Stem = 0.055f, StemRadius = 0.013f, Foot = 0.022f, Cap = 0.048f, CapHeight = 0.036f, Shape = CapShape.Bun });
                break;
            case TreeFruit.Chanterelle:
                Mushroom(t, rng, detail, stage, new MushroomPlan { Stem = 0.022f, StemRadius = 0.0055f, Foot = 0.0045f, Cap = 0.028f, CapHeight = 0.028f, Shape = CapShape.Funnel });
                break;
            case TreeFruit.Morel:
                Mushroom(t, rng, detail, stage, new MushroomPlan { Stem = 0.032f, StemRadius = 0.0095f, Foot = 0.012f, Cap = 0.02f, CapHeight = 0.055f, Shape = CapShape.Cone });
                break;
            case TreeFruit.Puffball:
                Mushroom(t, rng, detail, stage, new MushroomPlan { Cap = 0.03f, CapHeight = 0.05f, Shape = CapShape.Ball });
                break;
            case TreeFruit.ShaggyInkCap:
                Mushroom(t, rng, detail, stage, new MushroomPlan { Stem = 0.075f, StemRadius = 0.006f, Foot = 0.008f, Cap = 0.022f, CapHeight = 0.07f, Shape = CapShape.Egg, Scales = 10 });
                break;
            case TreeFruit.Parasol:
                Mushroom(t, rng, detail, stage, new MushroomPlan { Stem = 0.15f, StemRadius = 0.0058f, Foot = 0.012f, Cap = 0.075f, CapHeight = 0.03f, Shape = CapShape.Parasol, Ring = 0.66f, Scales = 10 });
                break;
            case TreeFruit.Glowcap:
                Mushroom(t, rng, detail, stage, new MushroomPlan { Stem = 0.03f, StemRadius = 0.0026f, Foot = 0.0034f, Cap = 0.012f, CapHeight = 0.012f, Shape = CapShape.Bell });
                break;
            case TreeFruit.Carrot: Carrot(t, rng, detail); break;
            case TreeFruit.Beetroot: Beetroot(t, rng, detail); break;
            case TreeFruit.Onion: Onion(t, rng, detail); break;
            case TreeFruit.Potato: Potato(t, rng, detail); break;
            case TreeFruit.Tomato: Tomato(t, rng, detail); break;
            case TreeFruit.Pepper: Pepper(t, rng, detail); break;
            case TreeFruit.Strawberry: Strawberry(t, rng, detail); break;
            case TreeFruit.Bean: Bean(t, rng, detail); break;
            case TreeFruit.Pumpkin: Pumpkin(t, rng, detail); break;
            case TreeFruit.Corn: Corn(t, rng, detail); break;
            case TreeFruit.Wheat: Wheat(t, rng, detail); break;
            case TreeFruit.Cabbage: Cabbage(t, rng, detail); break;
            case TreeFruit.Lettuce: Lettuce(t, rng, detail); break;
            case TreeFruit.Moonfruit: Moonfruit(t, rng, detail, leaf); break;
            case TreeFruit.Emberfruit: Emberfruit(t, rng, detail, leaf); break;
            case TreeFruit.Starfruit: Starfruit(t, rng, detail, leaf); break;
            case TreeFruit.Gemfruit: Gemfruit(t, rng, detail, leaf); break;
            default:
                Spike(t, rng, detail);
                break;
        }
        FinishPlant(t);
    }

    /// <summary>
    /// Turns a shape built standing away from its spot (up the y axis) into the fruit's frame (down the y axis), and finds
    /// how high it lies on its side: its lowest point (but for its leaves, which stay on the plant) on the ground.
    /// </summary>
    private static void FinishPlant(Template t)
    {
        // Half a turn about z: the shape's facets still face out.
        for (int i = 0; i < t.Corners.Count; i++)
        {
            Vector3 c = t.Corners[i];
            t.Corners[i] = new Vector3(-c.x, -c.y, c.z);
        }
        for (int i = 0; i < t.Normals.Count; i++)
        {
            Vector3 n = t.Normals[i];
            t.Normals[i] = new Vector3(-n.x, -n.y, n.z);
        }
        t.Centre = -t.Centre;
        float low = float.MaxValue;
        for (int f = 0; f < t.Parts.Count; f++)
        {
            if (t.Parts[f] == FruitPart.Leaf)
                continue;
            for (int k = 0; k < 3; k++)
            {
                Vector3 c = t.Corners[f * 3 + k];
                low = Mathf.Min(low, t.RestsOnZ ? c.z : c.x);
            }
        }
        t.Rest = low == float.MaxValue ? 0.01f : Mathf.Max(0.003f, -low);
    }

    private static int Pick(TreeDetail detail, int low, int high, int ultra) => detail == TreeDetail.Low ? low : detail == TreeDetail.High ? high : ultra;

    /// <summary>A direction out from the middle at <paramref name="rise"/> radians above flat (towards +y).</summary>
    private static Vector3 Rising(Vector3 outward, float rise) => outward * Mathf.Cos(rise) + Vector3.up * Mathf.Sin(rise);

    /// <summary>The face of a petal rising at <paramref name="rise"/>: at right angles to it, towards the middle and up.</summary>
    private static Vector3 FaceOf(Vector3 outward, float rise) => -outward * Mathf.Sin(rise) + Vector3.up * Mathf.Cos(rise);

    private static Vector3 Around(float angle) => new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));

    /// <summary>A stalk from <paramref name="from"/> to <paramref name="to"/>, bowed by <paramref name="bow"/> at its middle.</summary>
    private static void Stick(Template t, TreeRandom rng, TreeDetail detail, Vector3 from, Vector3 to, float radius, Vector3 bow, FruitPart part = FruitPart.Stem, float taper = 0.8f)
    {
        int sides = Pick(detail, 3, 4, 5);
        if (bow == Vector3.zero)
            t.Add(TreeShapes.Tube(new[] { from, to }, new[] { radius, radius * taper }, sides, 0f, rng), part);
        else
            t.Add(TreeShapes.Tube(new[] { from, (from + to) * 0.5f + bow, to }, new[] { radius, radius * (1f + taper) * 0.5f, radius * taper }, sides, 0f, rng), part);
    }

    /// <summary>An egg from <paramref name="foot"/> along <paramref name="axis"/>: a bud, a pod, a hip.</summary>
    private static TreeShell Spindle(Vector3 foot, Vector3 axis, float radius, float length, int sides, TreeRandom rng, TreeDetail detail,
        float widest = 0.45f, float point = 0.3f, float jitter = 0f)
    {
        float shoulder = widest + (1f - widest) * 0.55f;
        Vector2[] profile = detail == TreeDetail.Low
            ? new[] { V(0f, 0f), V(radius, length * widest), V(radius * Mathf.Max(0.2f, point), length * 0.9f), V(0f, length) }
            : new[] { V(0f, 0f), V(radius * 0.6f, length * 0.07f), V(radius, length * widest), V(radius * 0.74f, length * shoulder), V(radius * point, length * 0.95f), V(0f, length) };
        return TreeShapes.Revolve(foot, axis.normalized, profile, sides, jitter, rng);
    }

    /// <summary>
    /// Pulls a turned body's points in towards its axis between <paramref name="count"/> ridges, by up to
    /// <paramref name="depth"/> (a share of their distance); the first ring's first point stands on a ridge.
    /// </summary>
    private static void Lobes(TreeShell shell, Vector3 origin, Vector3 axis, int count, float depth)
    {
        Vector3 u = TreeShapes.AnyPerpendicular(axis), w = Vector3.Cross(axis, u);
        float a0 = 0f;
        for (int i = 0; i < shell.Points.Count; i++)
        {
            Vector3 p = shell.Points[i] - origin;
            float along = Vector3.Dot(p, axis);
            Vector3 flat = p - axis * along;
            float r = flat.magnitude;
            if (r < 1e-6f)
                continue;
            float a = Mathf.Atan2(Vector3.Dot(flat, w), Vector3.Dot(flat, u));
            if (i == 1)
                a0 = a;
            float k = 0.5f + 0.5f * Mathf.Cos((a - a0) * count);
            shell.Points[i] = origin + axis * along + flat * (1f - depth * (1f - k));
        }
    }

    /// <summary>Turns a body's points round its axis, the more the further along it they are: a flame's twist.</summary>
    private static void Twist(TreeShell shell, Vector3 origin, Vector3 axis, float radiansPerMetre)
    {
        for (int i = 0; i < shell.Points.Count; i++)
        {
            Vector3 p = shell.Points[i] - origin;
            shell.Points[i] = origin + TreeShapes.Rotate(p, axis, Vector3.Dot(p, axis) * radiansPerMetre);
        }
    }

    /// <summary>Every other point of a turned body's rings pushed out and the rest in: drupelets, seeds, kernels, pits.</summary>
    private static void Bumps(TreeShell shell, Vector3 origin, Vector3 axis, int sides, int firstRing, int lastRing, float outward, float inward)
    {
        for (int i = firstRing; i <= lastRing; i++)
            for (int k = 0; k < sides; k++)
            {
                int index = 1 + i * sides + k;
                if (index >= shell.Points.Count - 1)
                    return;
                Vector3 p = shell.Points[index] - origin;
                float along = Vector3.Dot(p, axis);
                Vector3 flat = p - axis * along;
                shell.Points[index] = origin + axis * along + flat * ((i + k) % 2 == 0 ? outward : inward);
            }
    }

    /// <summary>Facets facing towards the axis (a bell's inside) are one part, the rest another.</summary>
    private static System.Func<Vector3, Vector3, Vector3, FruitPart> Inside(Vector3 origin, Vector3 axis, FruitPart inner, FruitPart outer) => (a, b, c) =>
    {
        Vector3 n = Vector3.Cross(b - a, c - a), m = (a + b + c) / 3f - origin;
        Vector3 radial = m - axis * Vector3.Dot(m, axis);
        return Vector3.Dot(n, radial) < 0f ? inner : outer;
    };

    /// <summary>Facets facing against <paramref name="up"/> by more than <paramref name="below"/> (a cap's gills) are one part, the rest another.</summary>
    private static System.Func<Vector3, Vector3, Vector3, FruitPart> Facing(Vector3 up, float below, FruitPart under, FruitPart over) => (a, b, c) =>
    {
        Vector3 n = Vector3.Cross(b - a, c - a);
        return Vector3.Dot(n, up) < -below * n.magnitude ? under : over;
    };

    /// <summary>
    /// A petal or a leaf: a thin closed blade from <paramref name="at"/> out along <paramref name="along"/>, its face
    /// towards <paramref name="up"/>, <paramref name="width"/> wide where it is widest (<paramref name="widest"/> of the way
    /// along), its tip <paramref name="tip"/> of that; its tip bent towards its face by <paramref name="curl"/> radians
    /// (away, when negative), its edges raised towards its face by <paramref name="cup"/> (a share of its width), in
    /// <paramref name="sections"/> sections (8 triangles a section less one).
    /// </summary>
    private static void Blade(Template t, Vector3 at, Vector3 along, Vector3 up, float length, float width, int sections, float curl, float cup,
        FruitPart part, float thickness = 0.0008f, float widest = 0.45f, float tip = 0.05f)
    {
        along = along.normalized;
        Vector3 side = Vector3.Cross(up, along);
        side = side.sqrMagnitude > 1e-8f ? side.normalized : TreeShapes.AnyPerpendicular(along);
        Vector3 face = Vector3.Cross(along, side).normalized;
        sections = Mathf.Max(2, sections);
        var shell = new TreeShell();
        int first = shell.Add(at);
        var ring = new int[4];
        var previous = new int[4];
        Vector3 p = at;
        float step = length / sections;
        for (int i = 1; i <= sections; i++)
        {
            float bend = curl * (i - 0.5f) / sections;
            p += (along * Mathf.Cos(bend) + face * Mathf.Sin(bend)) * step;
            if (i == sections)
                break;
            float u = i / (float)sections;
            float at_ = curl * u;
            Vector3 n = face * Mathf.Cos(at_) - along * Mathf.Sin(at_);
            float half = width * 0.5f * (u <= widest ? 0.15f + 0.85f * Mathf.Sin(0.5f * Mathf.PI * u / widest) : tip + (1f - tip) * Mathf.Cos(0.5f * Mathf.PI * (u - widest) / (1f - widest)));
            float lift = cup * half;
            ring[0] = shell.Add(p + side * half + n * lift);
            ring[1] = shell.Add(p + n * (thickness * 0.5f));
            ring[2] = shell.Add(p - side * half + n * lift);
            ring[3] = shell.Add(p - n * (thickness * 0.5f));
            for (int k = 0; k < 4; k++)
            {
                int k1 = (k + 1) % 4;
                if (i == 1)
                    shell.Face(first, ring[k], ring[k1]);
                else
                {
                    shell.Face(previous[k], ring[k], ring[k1]);
                    shell.Face(previous[k], ring[k1], previous[k1]);
                }
            }
            System.Array.Copy(ring, previous, 4);
        }
        int last = shell.Add(p);
        for (int k = 0; k < 4; k++)
            shell.Face(previous[k], last, previous[(k + 1) % 4]);
        shell.FaceOutwards();
        t.Add(shell, part);
    }

    // ------------------------------------------------------------------ flowers

    private struct HeadPlan
    {
        public float Neck, Disc, Dome, Ray, RayWidth, Droop, Rise;
        public int Rays, Layers;
        public bool Puff;
    }

    /// <summary>
    /// A flower head of many rays round a disc (a daisy, chamomile, a sunflower, a dandelion) on a short neck, in a green
    /// cup of bracts: a closed bud while young; gone over, its rays wilted round a swollen seed disc, or a clock of seeds.
    /// </summary>
    private static void Head(Template t, TreeRandom rng, TreeDetail detail, int stage, HeadPlan plan)
    {
        int sides = Pick(detail, 5, 8, 12);
        float r = plan.Disc, neck = plan.Neck;
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, neck + r * 0.2f, 0f), Mathf.Max(0.0017f, r * 0.15f), Vector3.zero);
        float cup = neck + r * 0.4f;
        t.Add(TreeShapes.Revolve(Vector3.zero, Vector3.up, new[] { V(0f, neck - r * 0.08f), V(r * 0.5f, neck + r * 0.02f), V(r * 0.98f, cup), V(0f, cup + r * 0.04f) },
            sides, 0.05f, rng), FruitPart.Leaf);
        if (stage == 0)
        {
            float h = r * 1.1f + plan.Ray * 0.3f;
            t.Add(TreeShapes.Revolve(new Vector3(0f, cup - r * 0.15f, 0f), Vector3.up, new[] { V(0f, 0f), V(r * 0.92f, h * 0.18f), V(r * 0.8f, h * 0.6f), V(r * 0.38f, h * 0.92f), V(0f, h) },
                sides, 0.04f, rng), FruitPart.Skin);
            t.Centre = cup + h * 0.3f;
            return;
        }
        bool old = stage == 2;
        if (old && plan.Puff)
        {
            // A clock of seeds on the bare receptacle.
            float puff = plan.Ray * 1.2f + r * 0.7f;
            var profile = new[] { V(0f, -puff), V(puff * 0.6f, -puff * 0.8f), V(puff * 0.95f, -puff * 0.3f), V(puff, puff * 0.15f), V(puff * 0.8f, puff * 0.6f), V(puff * 0.4f, puff * 0.92f), V(0f, puff) };
            t.Add(TreeShapes.Revolve(new Vector3(0f, cup + puff * 0.8f, 0f), Vector3.up, Rings(profile, detail), Pick(detail, 6, 9, 13), 0.07f, rng), FruitPart.Calyx);
            t.Centre = cup + puff * 0.8f;
            return;
        }
        float dome = plan.Dome * (old ? 1.3f : 1f), disc = r * (old ? 1.08f : 1f);
        t.Add(TreeShapes.Revolve(new Vector3(0f, cup - r * 0.06f, 0f), Vector3.up, new[]
            { V(0f, 0f), V(disc, r * 0.12f), V(disc * 0.9f, r * (0.12f + dome * 0.45f)), V(disc * 0.52f, r * (0.12f + dome * 0.86f)), V(0f, r * (0.12f + dome)) },
            sides, 0.02f, rng), old ? FruitPart.Calyx : FruitPart.Heart);
        // The rays: a ring or more, each ring inside the one under it shorter and more upright; gone over, fewer, wilted and hanging.
        int count = Mathf.Max(5, Mathf.RoundToInt(plan.Rays * (detail == TreeDetail.Low ? 0.65f : detail == TreeDetail.High ? 1f : 1.3f)));
        int layers = Mathf.Max(1, plan.Layers);
        // Above Low detail each ray is a rounded strap (three sections, four at Ultra), not a diamond.
        bool fine = detail != TreeDetail.Low;
        int raySections = detail == TreeDetail.Ultra ? 4 : 3;
        float twist = rng.Range(0f, Mathf.PI * 2f);
        for (int l = 0; l < layers; l++)
        {
            float lt = layers == 1 ? 0f : l / (float)(layers - 1);
            int n = old ? Mathf.Max(3, count * 3 / 5) : count;
            for (int k = 0; k < n; k++)
            {
                Vector3 out_ = Around(twist + (k + 0.5f * l) * Mathf.PI * 2f / n + rng.Range(-0.08f, 0.08f));
                float rise = old ? -rng.Range(0.9f, 1.35f) : -plan.Droop + lt * plan.Rise + rng.Range(-0.08f, 0.08f);
                float length = plan.Ray * (old ? 0.75f : 1f) * (1f - lt * 0.3f) * rng.Range(0.9f, 1.05f);
                Vector3 at = out_ * (disc * (0.8f - lt * 0.25f)) + Vector3.up * (cup + r * (0.1f + lt * dome * 0.3f));
                float width = plan.RayWidth * (old ? 0.6f : 1f);
                if (fine)
                    Blade(t, at, Rising(out_, rise), FaceOf(out_, rise), length, width, raySections, old ? -0.6f : -0.25f, 0.18f, FruitPart.Skin, 0.0006f, 0.55f, 0.5f);
                else
                    Leaf(t, at, Rising(out_, rise), FaceOf(out_, rise), length, width, FruitPart.Skin, 0.0006f);
            }
        }
        t.Centre = cup + r * dome * 0.35f;
    }

    private struct StarPlan
    {
        public int Petals;
        public float Neck, Length, Width, Rise, Curl, Cup, Widest, Tip, Heart;
        public bool Stamens, Crystal;
    }

    /// <summary>
    /// A flower of a few broad petals round a small middle (the fantasy herbs' flowers): a closed bud while young; gone
    /// over, its petals hang wilted round a seed pod.
    /// </summary>
    private static void StarFlower(Template t, TreeRandom rng, TreeDetail detail, int stage, StarPlan plan)
    {
        float neck = plan.Neck;
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, neck + 0.002f, 0f), 0.0018f, Vector3.zero);
        int sides = Pick(detail, 4, 6, 8);
        t.Add(TreeShapes.Revolve(new Vector3(0f, neck - 0.002f, 0f), Vector3.up, new[] { V(0f, 0f), V(plan.Heart * 0.9f, 0.002f), V(plan.Heart * 1.15f, 0.0045f), V(0f, 0.005f) },
            sides, 0f, rng), FruitPart.Leaf);
        float baseY = neck + 0.003f;
        if (stage == 0)
        {
            t.Add(Spindle(new Vector3(0f, baseY - 0.002f, 0f), Vector3.up, Mathf.Max(plan.Heart * 1.4f, plan.Width * 0.45f), plan.Length * 0.85f, sides, rng, detail, 0.42f, 0.2f), FruitPart.Skin);
            t.Centre = baseY + plan.Length * 0.35f;
            return;
        }
        bool old = stage == 2;
        int petals = old ? Mathf.Max(3, plan.Petals - 2) : plan.Petals;
        int sections = plan.Crystal ? 2 : Pick(detail, 2, 3, 4);
        float twist = rng.Range(0f, Mathf.PI * 2f);
        for (int p = 0; p < petals; p++)
        {
            Vector3 out_ = Around(twist + p * Mathf.PI * 2f / plan.Petals + rng.Range(-0.06f, 0.06f));
            float rise = old ? -rng.Range(0.6f, 1f) : plan.Rise;
            Blade(t, new Vector3(0f, baseY, 0f) + out_ * (plan.Heart * 0.6f), Rising(out_, rise), FaceOf(out_, rise), plan.Length * (old ? 0.8f : 1f), plan.Width * (old ? 0.7f : 1f),
                sections, old ? -0.8f : plan.Curl, old ? 0.1f : plan.Cup, FruitPart.Skin, 0.0008f, plan.Widest, plan.Tip);
        }
        if (old)
        {
            t.Add(Spindle(new Vector3(0f, baseY - 0.002f, 0f), Vector3.up, plan.Heart * 1.5f, plan.Length * 0.55f, sides, rng, detail, 0.5f, 0.5f, 0.05f), FruitPart.Calyx);
        }
        else if (plan.Crystal)
        {
            // An icy crystal in the middle.
            t.Add(TreeShapes.Revolve(new Vector3(0f, baseY - 0.001f, 0f), Vector3.up, new[] { V(0f, 0f), V(plan.Heart * 1.2f, plan.Length * 0.16f), V(0f, plan.Length * 0.5f) },
                Pick(detail, 4, 5, 6), 0f, rng), FruitPart.Heart);
        }
        else
        {
            t.Add(TreeShapes.Revolve(new Vector3(0f, baseY - 0.001f, 0f), Vector3.up, new[] { V(0f, 0f), V(plan.Heart, 0.001f), V(plan.Heart * 0.6f, 0.0035f), V(0f, 0.0045f) },
                sides, 0f, rng), FruitPart.Heart);
            if (plan.Stamens && detail != TreeDetail.Low)
            {
                int stamens = Pick(detail, 0, 3, 5);
                for (int s = 0; s < stamens; s++)
                {
                    Vector3 out_ = Around(twist + 0.4f + s * Mathf.PI * 2f / stamens);
                    Vector3 from = new Vector3(0f, baseY + 0.002f, 0f), to = from + out_ * (plan.Length * 0.3f) + Vector3.up * (plan.Length * 0.4f);
                    t.Add(TreeShapes.Tube(new[] { from, to }, new[] { 0.0006f, 0.0009f }, 3, 0f, rng), FruitPart.Heart);
                }
            }
        }
        t.Centre = baseY + plan.Length * 0.25f;
    }

    /// <summary>A poppy: a nodding bud while young; four broad crumpled petals round a dark blotch and the pod; gone over, the pod alone.</summary>
    private static void Poppy(Template t, TreeRandom rng, TreeDetail detail, int stage)
    {
        int sides = Pick(detail, 5, 6, 8);
        if (stage == 0)
        {
            // The neck bent over, the hairy bud hanging from it.
            var top = new Vector3(0.014f, 0.024f, 0f);
            Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), top, 0.0022f, new Vector3(-0.004f, 0.006f, 0f));
            t.Add(Spindle(top, new Vector3(0.5f, -1f, 0f), 0.0085f, 0.021f, sides, rng, detail, 0.45f, 0.3f, 0.04f), FruitPart.Skin);
            t.Centre = 0.017f;
            return;
        }
        const float neck = 0.012f;
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, neck + 0.001f, 0f), 0.0022f, Vector3.zero);
        bool old = stage == 2;
        float pod = old ? 0.0085f : 0.0055f;
        t.Add(TreeShapes.Revolve(new Vector3(0f, neck - 0.001f, 0f), Vector3.up, new[] { V(0f, 0f), V(pod * 0.7f, pod * 0.3f), V(pod, pod * 1.1f), V(pod * 0.88f, pod * 1.7f), V(pod * 1.05f, pod * 1.95f), V(0f, pod * 2.1f) },
            sides, 0.02f, rng), FruitPart.Calyx);
        if (old)
        {
            t.Centre = neck + pod;
            return;
        }
        t.Add(TreeShapes.Revolve(new Vector3(0f, neck, 0f), Vector3.up, new[] { V(0f, 0f), V(0.011f, 0.003f), V(0.0075f, 0.0048f), V(0f, 0.0042f) }, sides, 0f, rng), FruitPart.Heart);
        int sections = Pick(detail, 2, 3, 4);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int p = 0; p < 4; p++)
        {
            Vector3 out_ = Around(yaw + p * Mathf.PI * 0.5f + rng.Range(-0.08f, 0.08f));
            // An open cup: broad petals rising at about thirty degrees, their edges and tips curling up.
            float rise = 0.5f + (p % 2) * 0.14f;
            Blade(t, new Vector3(0f, neck + 0.001f, 0f) + out_ * 0.003f, Rising(out_, rise), FaceOf(out_, rise), 0.036f, 0.046f, sections, 0.6f, 0.4f, FruitPart.Skin, 0.0008f, 0.62f, 0.58f);
        }
        t.Centre = neck + 0.01f;
    }

    /// <summary>A tulip: a closed egg of a bud; six petals in a goblet round a dark pistil; gone over, opened wide and dropping petals round the pod.</summary>
    private static void Tulip(Template t, TreeRandom rng, TreeDetail detail, int stage)
    {
        const float neck = 0.008f;
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, neck + 0.002f, 0f), 0.003f, Vector3.zero);
        int sides = Pick(detail, 5, 6, 9);
        if (stage == 0)
        {
            TreeShell bud = Spindle(new Vector3(0f, neck - 0.001f, 0f), Vector3.up, 0.012f, 0.042f, sides, rng, detail, 0.42f, 0.25f);
            Lobes(bud, new Vector3(0f, neck, 0f), Vector3.up, 3, 0.08f);
            t.Add(bud, FruitPart.Skin);
            t.Centre = neck + 0.018f;
            return;
        }
        bool old = stage == 2;
        t.Add(Spindle(new Vector3(0f, neck - 0.001f, 0f), Vector3.up, old ? 0.0055f : 0.0035f, old ? 0.024f : 0.016f, Pick(detail, 4, 5, 6), rng, detail, 0.5f, 0.6f),
            old ? FruitPart.Calyx : FruitPart.Heart);
        int sections = Pick(detail, 3, 4, 5);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int p = 0; p < 6; p++)
        {
            if (old && (p == 1 || p == 4))
                continue;
            bool inner = p % 2 == 1;
            Vector3 out_ = Around(yaw + p * Mathf.PI / 3f + rng.Range(-0.05f, 0.05f));
            float rise = old ? 0.45f : inner ? 1.22f : 1.27f;
            Blade(t, new Vector3(0f, neck, 0f) + out_ * (inner ? 0.003f : 0.0045f), Rising(out_, rise), FaceOf(out_, rise), 0.047f * (inner ? 0.96f : 1f), 0.037f, sections,
                old ? -0.5f : 0.32f, 0.6f, FruitPart.Skin, 0.0009f, 0.6f, 0.58f);
        }
        t.Centre = neck + 0.02f;
    }

    /// <summary>A rose: a pointed bud in its sepals; rings of petals round a tight middle, each ring opener than the one inside; gone over, a hip.</summary>
    private static void Rose(Template t, TreeRandom rng, TreeDetail detail, int stage)
    {
        const float neck = 0.012f;
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, neck, 0f), 0.0026f, Vector3.zero);
        int sides = Pick(detail, 5, 6, 8);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        int sepals = Pick(detail, 3, 5, 5);
        if (stage == 2)
        {
            t.Add(TreeShapes.Revolve(new Vector3(0f, neck - 0.002f, 0f), Vector3.up, Rings(new[]
                { V(0f, 0f), V(0.006f, 0.002f), V(0.0105f, 0.009f), V(0.0108f, 0.015f), V(0.008f, 0.021f), V(0.004f, 0.024f), V(0f, 0.0245f) }, detail), sides, 0.03f, rng), FruitPart.Calyx);
            for (int s = 0; s < sepals; s++)
            {
                Vector3 out_ = Around(yaw + s * Mathf.PI * 2f / sepals);
                Leaf(t, new Vector3(0f, neck + 0.021f, 0f) + out_ * 0.002f, Rising(out_, 0.6f), FaceOf(out_, 0.6f), 0.01f, 0.003f, FruitPart.Leaf, 0.0006f);
            }
            t.Centre = neck + 0.011f;
            return;
        }
        t.Add(TreeShapes.Revolve(new Vector3(0f, neck - 0.002f, 0f), Vector3.up, new[] { V(0f, 0f), V(0.0045f, 0.002f), V(0.0055f, 0.006f), V(0f, 0.008f) }, sides, 0f, rng), FruitPart.Leaf);
        for (int s = 0; s < sepals; s++)
        {
            Vector3 out_ = Around(yaw + s * Mathf.PI * 2f / sepals);
            float rise = stage == 0 ? 1.25f : -0.5f;
            Leaf(t, new Vector3(0f, neck + 0.004f, 0f) + out_ * 0.004f, Rising(out_, rise), FaceOf(out_, rise), stage == 0 ? 0.024f : 0.018f, 0.0055f, FruitPart.Leaf, 0.0008f);
        }
        float baseY = neck + 0.005f;
        if (stage == 0)
        {
            t.Add(Spindle(new Vector3(0f, baseY - 0.002f, 0f), Vector3.up, 0.0085f, 0.03f, sides, rng, detail, 0.4f, 0.15f), FruitPart.Skin);
            t.Centre = baseY + 0.012f;
            return;
        }
        t.Add(Spindle(new Vector3(0f, baseY - 0.001f, 0f), Vector3.up, 0.0055f, 0.017f, sides, rng, detail, 0.5f, 0.6f), FruitPart.Skin);
        int sections = Pick(detail, 3, 3, 4);
        // Rings of petals from a tight, wrapped middle to an open outer ring curling back (the same four at every detail,
        // so the rose keeps its size; fewer petals in each at Low).
        for (int ring = 0; ring < 4; ring++)
        {
            int n = ring == 0 ? Pick(detail, 3, 3, 4) : Pick(detail, 4, 5, 5);
            float rise = ring == 0 ? 1.32f : ring == 1 ? 1.02f : ring == 2 ? 0.7f : 0.36f;
            float length = 0.019f + ring * 0.0042f;
            float curl = ring == 0 ? 0.9f : ring == 1 ? 0.45f : ring == 2 ? 0f : -0.4f;
            float cup = ring == 0 ? 0.7f : ring == 1 ? 0.6f : ring == 2 ? 0.45f : 0.3f;
            for (int p = 0; p < n; p++)
            {
                Vector3 out_ = Around(yaw + (p + ring * 0.5f) * Mathf.PI * 2f / n + rng.Range(-0.1f, 0.1f));
                Blade(t, new Vector3(0f, baseY + 0.001f, 0f) + out_ * (0.0025f + ring * 0.002f), Rising(out_, rise), FaceOf(out_, rise), length, length * 1.05f, sections, curl, cup,
                    FruitPart.Skin, 0.0008f, 0.62f, 0.6f);
            }
        }
        t.Centre = baseY + 0.008f;
    }

    /// <summary>A lily: a long closed bud; a trumpet of six tepals curling back, with stamens; gone over, drooping round the pod.</summary>
    private static void Lily(Template t, TreeRandom rng, TreeDetail detail, int stage)
    {
        const float neck = 0.012f;
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, neck + 0.002f, 0f), 0.003f, Vector3.zero);
        int sides = Pick(detail, 5, 6, 9);
        if (stage == 0)
        {
            TreeShell bud = Spindle(new Vector3(0f, neck - 0.001f, 0f), Vector3.up, 0.0095f, 0.062f, sides, rng, detail, 0.62f, 0.25f);
            Lobes(bud, new Vector3(0f, neck, 0f), Vector3.up, 3, 0.1f);
            t.Add(bud, FruitPart.Skin);
            t.Centre = neck + 0.03f;
            return;
        }
        bool old = stage == 2;
        int sections = Pick(detail, 3, 4, 5);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int p = 0; p < 6; p++)
        {
            if (old && (p == 2 || p == 5))
                continue;
            Vector3 out_ = Around(yaw + p * Mathf.PI / 3f + rng.Range(-0.05f, 0.05f));
            float rise = old ? 0.7f : 1.18f - (p % 2) * 0.05f;
            Blade(t, new Vector3(0f, neck, 0f) + out_ * 0.003f, Rising(out_, rise), FaceOf(out_, rise), old ? 0.06f : 0.07f, 0.027f, sections,
                old ? -2.3f : -1.5f, 0.35f, FruitPart.Skin, 0.0009f, 0.42f, 0.05f);
        }
        if (old)
            t.Add(Spindle(new Vector3(0f, neck - 0.001f, 0f), Vector3.up, 0.006f, 0.03f, Pick(detail, 4, 5, 6), rng, detail, 0.5f, 0.5f), FruitPart.Calyx);
        else
        {
            int stamens = Pick(detail, 3, 6, 6);
            for (int s = 0; s < stamens; s++)
            {
                Vector3 out_ = Around(yaw + 0.5f + s * Mathf.PI * 2f / stamens);
                Vector3 from = new Vector3(0f, neck + 0.002f, 0f), to = from + out_ * 0.014f + Vector3.up * 0.05f;
                t.Add(TreeShapes.Tube(new[] { from, to }, new[] { 0.0007f, 0.0007f }, 3, 0f, rng), FruitPart.Stem);
                if (detail != TreeDetail.Low)
                    t.Add(TreeShapes.Revolve(to, (out_ + Vector3.up).normalized, new[] { V(0f, -0.003f), V(0.0016f, 0f), V(0f, 0.003f) }, 3, 0f, rng), FruitPart.Heart);
            }
        }
        t.Centre = neck + 0.025f;
    }

    /// <summary>A bell (a bluebell, a foxglove) hanging from its pedicel, its mouth flared, petal tips curled back; a closed bud while young.</summary>
    private static void Bell(Template t, TreeRandom rng, TreeDetail detail, int stage, float length, float waist, float mouth, int tips, float pedicel)
    {
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, pedicel, 0f), Mathf.Max(0.0011f, waist * 0.2f), Vector3.zero);
        int sides = Pick(detail, 5, 6, 9);
        var at = new Vector3(0f, pedicel - 0.001f, 0f);
        if (stage == 0)
        {
            t.Add(Spindle(at, Vector3.up, waist * 0.8f, length * 0.6f, sides, rng, detail, 0.55f, 0.45f), FruitPart.Skin);
            t.Centre = pedicel + length * 0.3f;
            return;
        }
        float wall = Mathf.Max(0.0006f, waist * 0.12f);
        Vector2[] profile = detail == TreeDetail.Low
            ? new[] { V(0f, 0f), V(waist, length * 0.25f), V(mouth, length * 0.97f), V(mouth - wall, length), V(waist - wall, length * 0.27f), V(0f, length * 0.1f) }
            : new[]
            {
                V(0f, 0f), V(waist * 0.7f, length * 0.04f), V(waist, length * 0.25f), V(waist * 1.02f, length * 0.65f), V(mouth, length * 0.97f), V(mouth - wall, length),
                V(waist * 1.02f - wall, length * 0.66f), V(waist - wall, length * 0.27f), V(0f, length * 0.1f),
            };
        t.Add(TreeShapes.Revolve(at, Vector3.up, profile, sides, 0.02f, rng), Inside(at, Vector3.up, FruitPart.Heart, FruitPart.Skin));
        if (detail != TreeDetail.Low)
        {
            float yaw = rng.Range(0f, Mathf.PI * 2f);
            for (int k = 0; k < tips; k++)
            {
                Vector3 out_ = Around(yaw + k * Mathf.PI * 2f / tips);
                Leaf(t, at + Vector3.up * (length * 0.97f) + out_ * (mouth * 0.85f), Rising(out_, -0.45f), FaceOf(out_, -0.45f), mouth * 0.75f, mouth * 0.6f, FruitPart.Skin, 0.0006f);
            }
        }
        t.Centre = pedicel + length * 0.5f;
    }

    // ------------------------------------------------------------------ herbs

    /// <summary>A lavender spike: a bare stem with whorls of small buds round its top, smaller towards its tip.</summary>
    private static void Spike(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float stem = 0.03f, spike = 0.045f;
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, stem + spike, 0f), 0.0016f, Vector3.zero);
        int whorls = Pick(detail, 5, 7, 9), sides = Pick(detail, 4, 6, 8);
        for (int w = 0; w < whorls; w++)
        {
            float u = w / (float)(whorls - 1);
            float y = stem + spike * u * 0.92f;
            float r = Mathf.Lerp(0.0055f, 0.003f, u), h = Mathf.Lerp(0.0064f, 0.0045f, u);
            t.Add(TreeShapes.Revolve(new Vector3(0f, y, 0f), Vector3.up, new[] { V(0f, -h * 0.5f), V(r, -h * 0.15f), V(r * 0.85f, h * 0.25f), V(0f, h * 0.5f) }, sides, 0.16f, rng),
                FruitPart.Skin);
        }
        t.Centre = stem + spike * 0.5f;
    }

    /// <summary>A sprig of a soft herb (mint, basil, sage): a stem with pairs of leaves crossing at each node and a closed pair at its tip.</summary>
    private static void Sprig(Template t, TreeRandom rng, TreeDetail detail, float height, float leaf, float width, float cup, float curl, int pairs)
    {
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, height, 0f), 0.0019f, Vector3.zero);
        int nodes = Mathf.Max(1, pairs + Pick(detail, -1, 0, 1));
        int sections = Pick(detail, 2, 3, 4);
        float yaw = rng.Range(0f, Mathf.PI);
        for (int i = 0; i < nodes; i++)
        {
            float u = nodes == 1 ? 0.5f : i / (float)(nodes - 1);
            float y = height * Mathf.Lerp(0.25f, 0.82f, u);
            float length = leaf * Mathf.Lerp(1f, 0.62f, u) * rng.Range(0.92f, 1.05f);
            float rise = Mathf.Lerp(0.35f, 0.8f, u);
            for (int s = 0; s < 2; s++)
            {
                Vector3 out_ = Around(yaw + i * Mathf.PI * 0.5f + s * Mathf.PI);
                Blade(t, new Vector3(0f, y, 0f) + out_ * 0.0015f, Rising(out_, rise), FaceOf(out_, rise), length, length * width, sections, curl, cup, FruitPart.Skin, 0.0008f, 0.38f, 0.08f);
            }
        }
        for (int s = 0; s < 2; s++)
        {
            Vector3 out_ = Around(yaw + nodes * Mathf.PI * 0.5f + s * Mathf.PI);
            Blade(t, new Vector3(0f, height - 0.002f, 0f), Rising(out_, 1.2f), FaceOf(out_, 1.2f), leaf * 0.42f, leaf * 0.42f * width, 2, 0.4f, cup + 0.2f, FruitPart.Skin, 0.0008f, 0.45f, 0.1f);
        }
        t.Centre = height * 0.55f;
    }

    /// <summary>A sprig of rosemary: a woody stem set all round with needles, shorter and more upright towards its tip.</summary>
    private static void Rosemary(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float height = 0.08f;
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, height, 0f), 0.0021f, Vector3.zero);
        int needles = Pick(detail, 10, 16, 24);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < needles; i++)
        {
            float u = (i + 0.5f) / needles;
            Vector3 out_ = Around(yaw + i * 2.39996f);
            float rise = Mathf.Lerp(0.55f, 1.05f, u);
            Leaf(t, new Vector3(0f, height * Mathf.Lerp(0.15f, 0.96f, u), 0f) + out_ * 0.0015f, Rising(out_, rise), FaceOf(out_, rise), Mathf.Lerp(0.019f, 0.012f, u), 0.0027f,
                FruitPart.Skin, 0.0008f);
        }
        t.Centre = height * 0.5f;
    }

    /// <summary>A mandrake pulled up: its root like a little body with legs (and arms, finer), its rosette of broad leaves and a few purple bells.</summary>
    private static void Mandrake(Template t, TreeRandom rng, TreeDetail detail)
    {
        int sides = Pick(detail, 5, 6, 8);
        t.Add(TreeShapes.Revolve(new Vector3(0f, 0.006f, 0f), Vector3.down, Rings(new[]
            { V(0f, 0f), V(0.012f, 0.006f), V(0.019f, 0.022f), V(0.02f, 0.04f), V(0.016f, 0.058f), V(0.009f, 0.068f), V(0f, 0.072f) }, detail), sides, 0.06f, rng), FruitPart.Skin);
        for (int s = -1; s <= 1; s += 2)
        {
            var hip = new Vector3(0.008f * s, -0.055f, 0.002f * s);
            var knee = new Vector3(0.014f * s, -0.085f, 0.004f);
            var foot = new Vector3(0.02f * s, -0.115f, 0.002f);
            t.Add(TreeShapes.Tube(new[] { hip, knee, foot }, new[] { 0.008f, 0.005f }, Pick(detail, 3, 4, 5), 0.05f, rng, true), FruitPart.Skin);
            if (detail != TreeDetail.Low)
            {
                var shoulder = new Vector3(0.014f * s, -0.018f, 0f);
                var hand = new Vector3(0.034f * s, -0.045f, 0.006f * s);
                t.Add(TreeShapes.Tube(new[] { shoulder, Vector3.Lerp(shoulder, hand, 0.5f) + Vector3.down * 0.003f, hand }, new[] { 0.004f, 0.003f }, 3, 0.05f, rng, true), FruitPart.Skin);
            }
        }
        int leaves = Pick(detail, 5, 6, 8);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < leaves; i++)
        {
            Vector3 out_ = Around(yaw + i * Mathf.PI * 2f / leaves + rng.Range(-0.15f, 0.15f));
            float rise = rng.Range(0.35f, 0.6f);
            Blade(t, new Vector3(0f, 0.006f, 0f) + out_ * 0.004f, Rising(out_, rise), FaceOf(out_, rise), rng.Range(0.07f, 0.085f), 0.04f, Pick(detail, 2, 3, 4), -0.7f, 0.25f,
                FruitPart.Leaf, 0.0012f, 0.45f, 0.1f);
        }
        int bells = Pick(detail, 1, 3, 4);
        for (int b = 0; b < bells; b++)
        {
            Vector3 out_ = Around(yaw + 0.5f + b * Mathf.PI * 2f / bells);
            Vector3 top = out_ * 0.012f + Vector3.up * rng.Range(0.03f, 0.04f);
            Stick(t, rng, TreeDetail.Low, new Vector3(0f, 0.005f, 0f), top, 0.0013f, Vector3.zero);
            t.Add(TreeShapes.Revolve(top, (out_ * 0.6f - Vector3.up).normalized, new[] { V(0f, 0f), V(0.004f, 0.002f), V(0.0055f, 0.008f), V(0.0068f, 0.011f), V(0.0045f, 0.0105f), V(0f, 0.004f) },
                Pick(detail, 4, 5, 6), 0f, rng), FruitPart.Blush);
        }
        t.Centre = 0.02f;
    }

    /// <summary>An emberroot pulled up: a gnarled glowing root and its flame-shaped leaves curling like a fire's tongues.</summary>
    private static void Emberroot(Template t, TreeRandom rng, TreeDetail detail)
    {
        int points = Pick(detail, 4, 5, 6);
        var path = new Vector3[points];
        for (int i = 0; i < points; i++)
        {
            float u = i / (float)(points - 1);
            path[i] = new Vector3(Mathf.Sin(u * 7f) * 0.008f * u, 0.006f - u * 0.095f, Mathf.Cos(u * 5f) * 0.006f * u);
        }
        var radii = new float[points - 1];
        for (int i = 0; i < radii.Length; i++)
            radii[i] = Mathf.Lerp(0.014f, 0.003f, i / (float)Mathf.Max(1, radii.Length - 1));
        t.Add(TreeShapes.Tube(path, radii, Pick(detail, 4, 5, 7), 0.12f, rng, true), FruitPart.Skin);
        if (detail != TreeDetail.Low)
            for (int s = 0; s < 2; s++)
            {
                Vector3 from = path[1] + Vector3.down * 0.005f, dir = Around(rng.Range(0f, Mathf.PI * 2f)) * 0.03f + Vector3.down * 0.025f;
                t.Add(TreeShapes.Tube(new[] { from, from + dir * 0.5f + Vector3.down * 0.004f, from + dir }, new[] { 0.004f, 0.0025f }, 3, 0.1f, rng, true), FruitPart.Skin);
            }
        int leaves = Pick(detail, 3, 5, 6);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < leaves; i++)
        {
            Vector3 out_ = Around(yaw + i * Mathf.PI * 2f / leaves + rng.Range(-0.2f, 0.2f));
            float rise = rng.Range(1.05f, 1.3f);
            // Turned on edge, so the leaf curls sideways round the others like a flame.
            Vector3 side = Vector3.Cross(Vector3.up, out_);
            Blade(t, new Vector3(0f, 0.006f, 0f) + out_ * 0.004f, Rising(out_, rise), side, rng.Range(0.06f, 0.075f), 0.024f, Pick(detail, 2, 3, 4), 0.8f, 0.3f, FruitPart.Calyx, 0.001f, 0.3f, 0f);
        }
        t.Centre = 0.025f;
    }

    /// <summary>A bunch of berries on a stalk (nightshade, frostberries, glowberries): round, or faceted like ice; wide at the top, narrowing.</summary>
    private static void Berries(Template t, TreeRandom rng, TreeDetail detail, int count, float radius, float spread, float stalk, bool crystal, bool pedicels)
    {
        Stick(t, rng, detail, new Vector3(0f, -0.004f, 0f), new Vector3(0f, stalk, 0f), 0.0017f, Vector3.zero);
        int sides = crystal ? Pick(detail, 4, 5, 6) : Pick(detail, 4, 5, 7);
        Vector2[] round = Rings(new[] { V(0f, -0.95f), V(0.6f, -0.82f), V(1f, -0.3f), V(1f, 0.3f), V(0.6f, 0.82f), V(0.2f, 0.95f), V(0f, 0.96f) },
            detail == TreeDetail.Ultra ? TreeDetail.High : detail, true);
        Vector2[] facets = { V(0f, -1f), V(1f, -0.15f), V(0.78f, 0.5f), V(0f, 1f) };
        float yaw = rng.Range(0f, Mathf.PI * 2f), centre = 0f;
        for (int i = 0; i < count; i++)
        {
            float u = count == 1 ? 0f : i / (float)(count - 1);
            float ring = i == 0 ? spread * 0.35f : spread * Mathf.Lerp(1f, 0.45f, u);
            float r = radius * rng.Range(0.88f, 1.06f) * Mathf.Lerp(1f, 0.88f, u);
            Vector3 c = Around(yaw + i * 2.39996f) * ring + Vector3.up * (stalk + radius * 0.85f + u * radius * 1.7f);
            Vector3 axis = (c - new Vector3(0f, stalk, 0f)).normalized;
            t.Add(TreeShapes.Revolve(c, axis, Scale(crystal ? facets : round, r), sides, crystal ? 0.08f : 0.03f, rng), FruitPart.Skin);
            if (pedicels && detail != TreeDetail.Low)
                t.Add(TreeShapes.Tube(new[] { new Vector3(0f, stalk - 0.001f, 0f), c - axis * (r * 0.8f) }, new[] { 0.0009f, 0.0008f }, 3, 0f, rng), FruitPart.Stem);
            centre += c.y / count;
        }
        t.Centre = centre;
    }

    // ------------------------------------------------------------------ mushrooms

    private enum CapShape { Convex, Bun, Funnel, Cone, Bell, Egg, Parasol, Ball }

    private struct MushroomPlan
    {
        public float Stem, StemRadius, Foot, Cap, CapHeight, Ring;
        public CapShape Shape;
        public int Spots, Scales;
    }

    /// <summary>
    /// A mushroom standing on the ground: its stem (a bulb at its foot, a ring), its cap (gills under it, warts or scales
    /// on it); a button while young, the cap closed round the stem's top; old, the cap flattened or turned up.
    /// </summary>
    private static void Mushroom(Template t, TreeRandom rng, TreeDetail detail, int stage, MushroomPlan plan)
    {
        int sides = Pick(detail, 6, 8, 12);
        bool young = stage == 0, old = stage == 2;
        float R = plan.Cap, H = plan.CapHeight;
        if (plan.Shape == CapShape.Ball)
        {
            // A puffball: no stem, a pear of a ball, warty; old, slumped and split open at the top.
            float h = old ? H * 0.8f : H;
            var ball = new[] { V(0f, -0.004f), V(R * 0.6f, h * 0.06f), V(R * 0.95f, h * 0.33f), V(R, h * 0.55f), V(R * 0.78f, h * 0.86f), V(R * 0.38f, h * 0.98f), V(0f, h) };
            TreeShell shell = TreeShapes.Revolve(Vector3.zero, Vector3.up, Rings(ball, detail), sides, 0.03f, rng);
            if (detail != TreeDetail.Low)
                Bumps(shell, Vector3.zero, Vector3.up, sides, 1, 4, 1.05f, 0.97f);
            t.Add(shell, FruitPart.Skin);
            t.Centre = h * 0.5f;
            return;
        }
        float stem = plan.Stem * (young ? 0.38f : old ? 1.06f : 1f);
        float rs = plan.StemRadius * (young ? 1.15f : 1f), foot = plan.Foot * (young ? 1.1f : 1f);
        Vector2[] stemProfile = detail == TreeDetail.Low
            ? new[] { V(0f, -0.006f), V(foot, 0.002f), V(rs * 1.05f, stem * 0.5f), V(rs, stem), V(0f, stem + 0.004f) }
            : new[] { V(0f, -0.006f), V(foot * 0.9f, -0.002f), V(foot, stem * 0.12f), V(Mathf.Lerp(foot, rs, 0.6f), stem * 0.35f), V(rs * 1.04f, stem * 0.7f), V(rs, stem), V(0f, stem + 0.004f) };
        t.Add(TreeShapes.Revolve(Vector3.zero, Vector3.up, stemProfile, Pick(detail, 5, 6, 8), 0.04f, rng), FruitPart.Stem);
        if (plan.Ring > 0f && !young && detail != TreeDetail.Low)
        {
            // The ring: a little skirt hanging round the stem.
            float y = stem * plan.Ring;
            t.Add(TreeShapes.Revolve(new Vector3(0f, y, 0f), Vector3.up, new[]
                { V(0f, 0.0015f), V(rs * 1.02f, 0.0015f), V(rs * 1.9f, -0.0055f), V(rs * 1.75f, -0.0068f), V(rs * 0.98f, -0.0015f), V(0f, -0.0015f) }, sides, 0.06f, rng), FruitPart.Stem);
        }
        Vector2[] cap = CapProfile(plan.Shape, stage, R, H, out int rim);
        var origin = new Vector3(0f, stem - H * 0.12f, 0f);
        TreeShell capShell = TreeShapes.Revolve(origin, Vector3.up, cap, sides, plan.Shape == CapShape.Funnel ? 0.08f : 0.025f, rng);
        if (plan.Shape == CapShape.Funnel)
            Lobes(capShell, origin, Vector3.up, 5, 0.12f);
        if (plan.Shape == CapShape.Cone)
            Bumps(capShell, origin, Vector3.up, sides, 0, rim - 1, 1.12f, 0.86f);
        if (plan.Shape == CapShape.Parasol)
        {
            float umbo = R * 0.2f;
            t.Add(capShell, (a, b, c) =>
            {
                Vector3 m = (a + b + c) / 3f - origin, n = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(n, Vector3.up) < -0.35f * n.magnitude)
                    return FruitPart.Heart;
                return new Vector2(m.x, m.z).magnitude < umbo ? FruitPart.Calyx : FruitPart.Skin;
            });
        }
        else
            t.Add(capShell, Facing(Vector3.up, 0.35f, FruitPart.Heart, FruitPart.Skin));
        // Warts and scales on the cap.
        int warts = plan.Spots > 0 ? Mathf.RoundToInt(plan.Spots * (detail == TreeDetail.Low ? 0.5f : detail == TreeDetail.High ? 1f : 1.5f) * (young ? 1.2f : 1f)) : 0;
        for (int k = 0; k < warts; k++)
        {
            OnCap(cap, rim, rng.Range(0.04f, 0.82f), rng.Range(0f, Mathf.PI * 2f), origin, out Vector3 p, out Vector3 n);
            float w = R * rng.Range(0.07f, 0.11f) * (young ? 0.75f : 1f);
            t.Add(TreeShapes.Revolve(p - n * 0.0008f, n, new[] { V(0f, 0f), V(w, 0.0012f), V(w * 0.5f, 0.0028f), V(0f, 0.0032f) }, Pick(detail, 3, 4, 5), 0.1f, rng), FruitPart.Calyx);
        }
        int scales = plan.Scales > 0 && !young ? Mathf.RoundToInt(plan.Scales * (detail == TreeDetail.Low ? 0.5f : detail == TreeDetail.High ? 1f : 1.6f)) : 0;
        for (int k = 0; k < scales; k++)
        {
            float s = rng.Range(0.15f, 0.85f);
            OnCap(cap, rim, s, rng.Range(0f, Mathf.PI * 2f), origin, out Vector3 p, out Vector3 n);
            Vector3 flat = p - origin;
            flat.y = 0f;
            Vector3 down = (flat.sqrMagnitude > 1e-10f ? flat.normalized * 0.4f : Vector3.zero) + Vector3.down;
            down = (down - n * Vector3.Dot(down, n)).normalized;
            Leaf(t, p + n * 0.0006f, down, n, R * 0.28f, R * 0.18f, FruitPart.Calyx, 0.0006f);
        }
        t.Centre = origin.y + H * 0.4f;
    }

    /// <summary>A point on the outside of a cap (<paramref name="s"/> from its top, 0, to its rim, 1) at an angle round it, and the cap's outward normal there.</summary>
    private static void OnCap(Vector2[] profile, int rim, float s, float angle, Vector3 origin, out Vector3 point, out Vector3 normal)
    {
        float f = Mathf.Clamp01(s) * rim;
        int j = Mathf.Min(rim - 1, (int)f);
        Vector2 a = profile[j], b = profile[j + 1];
        float u = f - j;
        float pr = a.x + (b.x - a.x) * u, ph = a.y + (b.y - a.y) * u;
        // Outward: the outline runs from the top down round the rim, so its normal is the way along it turned outwards.
        float nr = -(b.y - a.y), nh = b.x - a.x;
        if (nr < 0f && nh < 0f)
        {
            nr = -nr;
            nh = -nh;
        }
        Vector3 around = Around(angle);
        point = origin + around * pr + Vector3.up * ph;
        normal = around * nr + Vector3.up * nh;
        // Divided out: Unity's normalized gives zero for a vector under 1e-5 long (a tiny cap's outline steps).
        float length = normal.magnitude;
        normal = length > 1e-9f ? normal / length : Vector3.up;
    }

    /// <summary>A cap's outline from its top round its rim (index <paramref name="rim"/>) and back under it to the stem.</summary>
    private static Vector2[] CapProfile(CapShape shape, int stage, float R, float H, out int rim)
    {
        bool young = stage == 0, old = stage == 2;
        switch (shape)
        {
            case CapShape.Convex:
                if (young)
                {
                    float r = R * 0.6f, h = H * 1.05f;
                    rim = 4;
                    return new[] { V(0f, h), V(r * 0.6f, h * 0.93f), V(r * 0.96f, h * 0.55f), V(r * 0.9f, h * 0.12f), V(r * 0.58f, -h * 0.05f), V(r * 0.32f, h * 0.04f), V(0f, h * 0.1f) };
                }
                if (old)
                {
                    rim = 4;
                    return new[] { V(0f, H * 0.55f), V(R * 0.55f, H * 0.6f), V(R * 0.95f, H * 0.5f), V(R * 1.1f, H * 0.46f), V(R * 1.06f, H * 0.38f), V(R * 0.6f, H * 0.2f), V(R * 0.28f, H * 0.16f), V(0f, H * 0.16f) };
                }
                rim = 4;
                return new[] { V(0f, H), V(R * 0.5f, H * 0.94f), V(R * 0.85f, H * 0.68f), V(R, H * 0.3f), V(R * 0.98f, H * 0.08f), V(R * 0.7f, H * 0.12f), V(R * 0.35f, H * 0.2f), V(0f, H * 0.22f) };
            case CapShape.Bun:
                if (young)
                {
                    float r = R * 0.62f, h = H * 1.1f;
                    rim = 3;
                    return new[] { V(0f, h), V(r * 0.62f, h * 0.95f), V(r, h * 0.55f), V(r * 0.9f, h * 0.1f), V(r * 0.5f, h * 0.04f), V(0f, h * 0.1f) };
                }
                if (old)
                {
                    rim = 4;
                    return new[] { V(0f, H * 0.78f), V(R * 0.6f, H * 0.76f), V(R * 1.0f, H * 0.56f), V(R * 1.1f, H * 0.3f), V(R * 1.04f, H * 0.1f), V(R * 0.62f, H * 0.05f), V(R * 0.3f, H * 0.08f), V(0f, H * 0.12f) };
                }
                rim = 4;
                return new[] { V(0f, H), V(R * 0.56f, H * 0.96f), V(R * 0.9f, H * 0.72f), V(R, H * 0.38f), V(R * 0.94f, H * 0.08f), V(R * 0.6f, H * 0.02f), V(R * 0.3f, H * 0.06f), V(0f, H * 0.1f) };
            case CapShape.Funnel:
                if (young)
                {
                    float r = R * 0.55f, h = H * 0.7f;
                    rim = 3;
                    return new[] { V(0f, h), V(r * 0.6f, h * 0.95f), V(r, h * 0.62f), V(r * 0.85f, h * 0.25f), V(r * 0.4f, h * 0.12f), V(0f, h * 0.08f) };
                }
                {
                    float k = old ? 1.12f : 1f, dip = old ? 0.45f : 0.6f;
                    rim = 3;
                    return new[] { V(0f, H * dip), V(R * k * 0.45f, H * (dip + 0.16f)), V(R * k * 0.85f, H * 0.95f), V(R * k, H), V(R * k * 0.96f, H * 0.86f), V(R * k * 0.68f, H * 0.56f), V(R * 0.38f, H * 0.26f), V(0f, H * 0.06f) };
                }
            case CapShape.Cone:
                rim = 4;
                return new[] { V(0f, H), V(R * 0.4f, H * 0.82f), V(R * 0.78f, H * 0.55f), V(R, H * 0.25f), V(R * 0.92f, H * 0.03f), V(R * 0.6f, H * 0.02f), V(0f, H * 0.05f) };
            case CapShape.Bell:
                if (young)
                {
                    float r = R * 0.62f, h = H * 0.95f;
                    rim = 3;
                    return new[] { V(0f, h), V(r * 0.5f, h * 0.9f), V(r * 0.95f, h * 0.42f), V(r * 0.86f, h * 0.03f), V(r * 0.42f, h * 0.2f), V(0f, h * 0.3f) };
                }
                if (old)
                {
                    rim = 3;
                    return new[] { V(0f, H * 0.68f), V(R * 0.55f, H * 0.62f), V(R * 1.12f, H * 0.32f), V(R * 1.15f, H * 0.2f), V(R * 0.5f, H * 0.28f), V(0f, H * 0.36f) };
                }
                rim = 4;
                return new[] { V(0f, H), V(R * 0.45f, H * 0.92f), V(R * 0.8f, H * 0.65f), V(R, H * 0.2f), V(R * 0.95f, H * 0.05f), V(R * 0.5f, H * 0.3f), V(0f, H * 0.4f) };
            case CapShape.Egg:
                if (young)
                {
                    float r = R * 0.8f, h = H * 0.85f;
                    rim = 4;
                    return new[] { V(0f, h), V(r * 0.55f, h * 0.95f), V(r * 0.95f, h * 0.7f), V(r, h * 0.3f), V(r * 0.86f, h * 0.02f), V(r * 0.5f, h * 0.2f), V(0f, h * 0.4f) };
                }
                if (old)
                {
                    rim = 4;
                    return new[] { V(0f, H * 0.9f), V(R * 0.6f, H * 0.85f), V(R, H * 0.55f), V(R * 1.25f, H * 0.15f), V(R * 1.2f, H * 0.08f), V(R * 0.6f, H * 0.3f), V(0f, H * 0.5f) };
                }
                rim = 4;
                return new[] { V(0f, H), V(R * 0.55f, H * 0.96f), V(R * 0.92f, H * 0.78f), V(R, H * 0.4f), V(R * 0.95f, H * 0.01f), V(R * 0.7f, H * 0.06f), V(R * 0.45f, H * 0.35f), V(0f, H * 0.5f) };
            default:
                // A parasol: a broad, flat cap with a knob in its middle (a drumstick while young).
                if (young)
                {
                    float r = R * 0.42f, h = H * 1.6f;
                    rim = 3;
                    return new[] { V(0f, h), V(r * 0.6f, h * 0.9f), V(r, h * 0.5f), V(r * 0.9f, h * 0.05f), V(r * 0.4f, h * 0.1f), V(0f, h * 0.2f) };
                }
                if (old)
                {
                    rim = 4;
                    return new[] { V(0f, H * 0.62f), V(R * 0.16f, H * 0.62f), V(R * 0.55f, H * 0.4f), V(R * 1.08f, H * 0.32f), V(R * 1.05f, H * 0.26f), V(R * 0.5f, H * 0.18f), V(0f, H * 0.25f) };
                }
                rim = 5;
                return new[] { V(0f, H), V(R * 0.15f, H * 0.98f), V(R * 0.28f, H * 0.82f), V(R * 0.6f, H * 0.55f), V(R, H * 0.15f), V(R * 0.97f, H * 0.05f), V(R * 0.5f, H * 0.12f), V(0f, H * 0.25f) };
        }
    }

    // ------------------------------------------------------------------ roots

    /// <summary>A carrot pulled up: the long orange root and its feathery tops.</summary>
    private static void Carrot(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float R = 0.016f, L = 0.15f;
        TreeShell root = TreeShapes.Revolve(Vector3.zero, Vector3.up, Rings(new[]
            { V(0f, 0.01f), V(R * 0.7f, 0.009f), V(R, -0.006f), V(R * 0.88f, -L * 0.3f), V(R * 0.58f, -L * 0.6f), V(R * 0.26f, -L * 0.87f), V(0f, -L) }, detail), Pick(detail, 5, 7, 9), 0.04f, rng);
        t.Add(root, FruitPart.Skin);
        Tops(t, rng, detail, new Vector3(0f, 0.009f, 0f), Pick(detail, 4, 5, 7), 0.12f, 0.1f, 0.045f, 1.15f, FruitPart.Leaf);
        t.Centre = 0.03f;
    }

    /// <summary>A beetroot pulled up: the round dark root, its tail, and broad leaves on red stalks.</summary>
    private static void Beetroot(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float R = 0.034f;
        t.Add(TreeShapes.Revolve(Vector3.zero, Vector3.up, Rings(new[]
            { V(0f, -0.11f), V(R * 0.12f, -0.072f), V(R * 0.45f, -0.05f), V(R * 0.88f, -0.028f), V(R, 0.002f), V(R * 0.62f, 0.026f), V(0f, 0.03f) }, detail), Pick(detail, 6, 8, 11), 0.03f, rng),
            FruitPart.Skin);
        Tops(t, rng, detail, new Vector3(0f, 0.028f, 0f), Pick(detail, 3, 5, 6), 0.08f, 0.1f, 0.055f, 1.05f, FruitPart.Stem);
        t.Centre = 0.05f;
    }

    /// <summary>An onion pulled up: the bulb, sitting high, and its hollow leaves arching over.</summary>
    private static void Onion(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float R = 0.034f;
        t.Add(TreeShapes.Revolve(Vector3.zero, Vector3.up, Rings(new[]
            { V(0f, -0.012f), V(R * 0.5f, -0.009f), V(R * 0.9f, 0.006f), V(R, 0.022f), V(R * 0.78f, 0.044f), V(R * 0.3f, 0.06f), V(0f, 0.07f) }, detail), Pick(detail, 6, 8, 11), 0.03f, rng),
            FruitPart.Skin);
        int leaves = Pick(detail, 2, 3, 4);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < leaves; i++)
        {
            Vector3 out_ = Around(yaw + i * Mathf.PI * 2f / leaves + rng.Range(-0.3f, 0.3f));
            float h = rng.Range(0.16f, 0.22f);
            var foot = new Vector3(0f, 0.062f, 0f);
            var path = new[] { foot, foot + out_ * (h * 0.06f) + Vector3.up * (h * 0.5f), foot + out_ * (h * 0.3f) + Vector3.up * (h * 0.85f), foot + out_ * (h * 0.6f) + Vector3.up * (h * 0.7f) };
            t.Add(TreeShapes.Tube(path, new[] { 0.0045f, 0.004f, 0.003f }, Pick(detail, 3, 4, 5), 0f, rng, true), FruitPart.Leaf);
        }
        t.Centre = 0.03f;
    }

    /// <summary>The leafy tops of a root: stalks rising from its crown, each ending in a leaf.</summary>
    private static void Tops(Template t, TreeRandom rng, TreeDetail detail, Vector3 crown, int count, float stalk, float leaf, float width, float rise, FruitPart stalkPart)
    {
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            Vector3 out_ = Around(yaw + i * Mathf.PI * 2f / count + rng.Range(-0.2f, 0.2f));
            float a = rise + rng.Range(-0.12f, 0.12f);
            Vector3 end = crown + Rising(out_, a) * (stalk * rng.Range(0.85f, 1.15f));
            Stick(t, rng, TreeDetail.Low, crown, end, 0.0018f, Vector3.zero, stalkPart);
            float lr = a - 0.45f;
            Blade(t, end, Rising(out_, lr), FaceOf(out_, lr), leaf * rng.Range(0.9f, 1.1f), width, Pick(detail, 2, 3, 3), -0.5f, 0.2f, FruitPart.Leaf, 0.001f, 0.42f, 0.12f);
            if (detail == TreeDetail.Ultra)
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 side = Vector3.Cross(Vector3.up, out_) * s;
                    Vector3 from = Vector3.Lerp(crown, end, 0.7f), dir = (Rising(out_, lr) + side).normalized;
                    Leaf(t, from, dir, Vector3.up, leaf * 0.45f, width * 0.5f, FruitPart.Leaf, 0.0008f);
                }
        }
    }

    // ------------------------------------------------------------------ vegetables

    /// <summary>A potato: a lumpy tuber lying on its side.</summary>
    private static void Potato(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float r = 0.026f, L = 0.075f;
        var c = new Vector3(0f, r * 0.85f, 0f);
        TreeShell tuber = TreeShapes.Revolve(c - Vector3.forward * (L * 0.5f), Vector3.forward, Rings(new[]
            { V(0f, 0f), V(r * 0.62f, L * 0.08f), V(r * 0.95f, L * 0.3f), V(r, L * 0.55f), V(r * 0.85f, L * 0.8f), V(r * 0.5f, L * 0.95f), V(0f, L) }, detail), Pick(detail, 6, 8, 11), 0.1f, rng);
        for (int i = 0; i < tuber.Points.Count; i++)
        {
            Vector3 p = tuber.Points[i] - c;
            tuber.Points[i] = c + new Vector3(p.x * 1.06f, p.y * 0.85f, p.z);
        }
        t.Add(tuber, FruitPart.Skin);
        t.Centre = c.y;
    }

    /// <summary>A tomato hanging from its stalk: round and gently ribbed, under a green star of sepals.</summary>
    private static void Tomato(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float R = 0.03f;
        Stick(t, rng, detail, new Vector3(0f, -0.004f, 0f), new Vector3(0f, 0.012f, 0f), 0.0024f, new Vector3(0.002f, 0f, 0f));
        var c = new Vector3(0f, 0.012f + R * 0.8f, 0f);
        TreeShell body = TreeShapes.Revolve(c, Vector3.up, Rings(new[]
            { V(0f, -R * 0.72f), V(R * 0.45f, -R * 0.84f), V(R * 0.86f, -R * 0.58f), V(R, -R * 0.08f), V(R * 0.9f, R * 0.45f), V(R * 0.52f, R * 0.78f), V(0f, R * 0.84f) }, detail),
            Pick(detail, 5, 10, 15), 0.01f, rng);
        Lobes(body, c, Vector3.up, 5, 0.07f);
        t.Add(body, FruitPart.Skin);
        Sepals(t, rng, detail, new Vector3(0f, 0.012f, 0f), 5, 0.02f, 0.0065f, 0.3f, 0.8f);
        t.Centre = c.y;
    }

    /// <summary>A star of sepals round a stalk's end, lying over the fruit's shoulder (along +y).</summary>
    private static void Sepals(Template t, TreeRandom rng, TreeDetail detail, Vector3 at, int count, float length, float width, float rise, float curl)
    {
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int s = 0; s < count; s++)
        {
            Vector3 out_ = Around(yaw + s * Mathf.PI * 2f / count + rng.Range(-0.1f, 0.1f));
            Blade(t, at + out_ * 0.002f, Rising(out_, rise), FaceOf(out_, rise), length, width, Pick(detail, 2, 2, 3), curl, 0f, FruitPart.Leaf, 0.0008f, 0.35f, 0f);
        }
    }

    /// <summary>A bell pepper hanging from its thick curved stalk: blocky, four-lobed, a little narrower at its foot.</summary>
    private static void Pepper(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float R = 0.036f;
        Stick(t, rng, detail, new Vector3(0f, -0.004f, 0f), new Vector3(0f, 0.02f, 0f), 0.0045f, new Vector3(0.004f, 0f, 0f), FruitPart.Stem, 0.9f);
        t.Add(TreeShapes.Revolve(new Vector3(0f, 0.016f, 0f), Vector3.up, new[] { V(0f, 0f), V(0.009f, 0.001f), V(0.011f, 0.004f), V(0f, 0.005f) }, Pick(detail, 5, 6, 8), 0f, rng), FruitPart.Leaf);
        var c = new Vector3(0f, 0.016f, 0f);
        TreeShell body = TreeShapes.Revolve(c, Vector3.up, Rings(new[]
            { V(0f, 0.004f), V(R * 0.55f, 0f), V(R * 0.95f, 0.012f), V(R, 0.04f), V(R * 0.9f, 0.07f), V(R * 0.6f, 0.086f), V(0f, 0.08f) }, detail), Pick(detail, 8, 12, 16), 0.02f, rng);
        Lobes(body, c, Vector3.up, 4, 0.16f);
        t.Add(body, FruitPart.Skin);
        t.Centre = 0.016f + 0.045f;
    }

    /// <summary>A strawberry hanging from its stalk: a seedy cone under a ruff of sepals.</summary>
    private static void Strawberry(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float R = 0.014f;
        Stick(t, rng, detail, new Vector3(0f, -0.004f, 0f), new Vector3(0f, 0.008f, 0f), 0.0014f, new Vector3(0.0015f, 0f, 0f));
        int sides = Pick(detail, 6, 8, 11);
        var c = new Vector3(0f, 0.0075f, 0f);
        Vector2[] profile = Rings(new[] { V(0f, 0f), V(R * 0.7f, 0.0005f), V(R, 0.007f), V(R * 0.9f, 0.017f), V(R * 0.62f, 0.027f), V(R * 0.28f, 0.034f), V(0f, 0.037f) }, detail);
        TreeShell body = TreeShapes.Revolve(c, Vector3.up, profile, sides, 0.02f, rng);
        if (detail != TreeDetail.Low)
            Bumps(body, c, Vector3.up, sides, 0, profile.Length - 3, 1.05f, 0.97f);
        t.Add(body, FruitPart.Skin);
        Sepals(t, rng, detail, new Vector3(0f, 0.008f, 0f), Pick(detail, 5, 6, 7), 0.012f, 0.0045f, -0.15f, 0.3f);
        t.Centre = 0.0075f + 0.016f;
    }

    /// <summary>A bean pod hanging from its stalk: long, flat, curving, bulging over each bean, pointed at its tip.</summary>
    private static void Bean(Template t, TreeRandom rng, TreeDetail detail)
    {
        int count = Pick(detail, 5, 7, 9);
        var path = new Vector3[count];
        var radii = new float[count - 1];
        for (int i = 0; i < count; i++)
        {
            float u = i / (float)(count - 1);
            // A gentle S, its middle on the axis.
            path[i] = new Vector3(0.03f * u * (u - 0.5f), -0.001f + u * 0.12f, 0.008f * u * (u - 0.45f));
            if (i < count - 1)
                radii[i] = (i == 0 ? 0.0035f : i % 2 == 1 ? 0.0062f : 0.0052f) * (1f - 0.35f * u);
        }
        int sides = Pick(detail, 4, 6, 8);
        var profile = new float[sides];
        for (int k = 0; k < sides; k++)
        {
            float a = k * Mathf.PI * 2f / sides;
            profile[k] = 1f / Mathf.Sqrt(Mathf.Cos(a) * Mathf.Cos(a) + Mathf.Sin(a) * Mathf.Sin(a) / (0.55f * 0.55f));
        }
        t.Add(TreeShapes.Tube(path, radii, sides, 0f, rng, true, profile), FruitPart.Skin);
        Stick(t, rng, detail, new Vector3(0f, -0.004f, 0f), new Vector3(0f, 0.004f, 0f), 0.0016f, Vector3.zero);
        t.Centre = 0.055f;
    }

    /// <summary>A pumpkin sitting on the ground: broad, deeply ribbed, with a woody stalk.</summary>
    private static void Pumpkin(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float R = 0.17f, H = 0.24f;
        var c = new Vector3(0f, H * 0.5f, 0f);
        int sides = Pick(detail, 8, 16, 24);
        TreeShell body = TreeShapes.Revolve(c, Vector3.up, Rings(new[]
            { V(0f, -H * 0.45f), V(R * 0.55f, -H * 0.5f), V(R * 0.92f, -H * 0.3f), V(R, 0f), V(R * 0.9f, H * 0.3f), V(R * 0.5f, H * 0.5f), V(0f, H * 0.42f) }, detail), sides, 0.01f, rng);
        Lobes(body, c, Vector3.up, 8, 0.1f);
        t.Add(body, FruitPart.Skin);
        var top = new Vector3(0f, H * 0.92f - 0.005f, 0f);
        t.Add(TreeShapes.Tube(new[] { top, top + new Vector3(0.008f, 0.035f, 0f), top + new Vector3(0.024f, 0.058f, 0.004f) }, new[] { 0.013f, 0.011f, 0.009f }, Pick(detail, 5, 6, 7), 0.05f, rng),
            FruitPart.Stem);
        t.Centre = H * 0.5f;
    }

    /// <summary>An ear of corn on its shank: the kernels showing at the top of its husk, a tuft of silk at its tip.</summary>
    private static void Corn(Template t, TreeRandom rng, TreeDetail detail)
    {
        Stick(t, rng, detail, new Vector3(0f, -0.004f, 0f), new Vector3(0f, 0.022f, 0f), 0.009f, Vector3.zero);
        int sides = Pick(detail, 6, 10, 14);
        Vector2[] profile = detail == TreeDetail.Low
            ? new[] { V(0f, 0.018f), V(0.022f, 0.035f), V(0.022f, 0.13f), V(0.012f, 0.185f), V(0f, 0.198f) }
            : new[] { V(0f, 0.018f), V(0.02f, 0.026f), V(0.023f, 0.05f), V(0.024f, 0.075f), V(0.023f, 0.1f), V(0.021f, 0.125f), V(0.018f, 0.15f), V(0.012f, 0.178f), V(0f, 0.198f) };
        TreeShell ear = TreeShapes.Revolve(Vector3.zero, Vector3.up, profile, sides, 0f, rng);
        if (detail != TreeDetail.Low)
            Bumps(ear, Vector3.zero, Vector3.up, sides, 0, profile.Length - 3, 1.06f, 0.95f);
        t.Add(ear, FruitPart.Skin);
        int husks = Pick(detail, 3, 4, 5);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int h = 0; h < husks; h++)
        {
            Vector3 out_ = Around(yaw + h * Mathf.PI * 2f / husks);
            Blade(t, new Vector3(0f, 0.02f, 0f) + out_ * 0.018f, Rising(out_, 1.38f), -out_, rng.Range(0.14f, 0.16f), 0.036f, Pick(detail, 2, 3, 4), -0.35f, 0.45f, FruitPart.Blush, 0.001f, 0.4f, 0.1f);
        }
        TreeShell silk = TreeShapes.Revolve(new Vector3(0f, 0.19f, 0f), Vector3.up, new[] { V(0f, 0f), V(0.007f, 0.008f), V(0.012f, 0.026f), V(0f, 0.034f) }, Pick(detail, 5, 6, 8), 0.2f, rng);
        t.Add(silk, FruitPart.Calyx);
        t.Centre = 0.1f;
    }

    /// <summary>An ear of wheat: two rows of plump spikelets up its stalk's end, awned at higher detail.</summary>
    private static void Wheat(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float ear = 0.085f;
        Stick(t, rng, detail, new Vector3(0f, -0.003f, 0f), new Vector3(0f, ear + 0.004f, 0f), 0.0016f, Vector3.zero);
        int levels = Pick(detail, 6, 9, 10), sides = Pick(detail, 3, 4, 4);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        Vector3 across = Around(yaw);
        Vector2[] grain = detail == TreeDetail.Ultra ? new[] { V(0f, 0f), V(1f, 0.3f), V(0.7f, 0.75f), V(0f, 1f) } : new[] { V(0f, 0f), V(1f, 0.4f), V(0f, 1f) };
        for (int i = 0; i < levels; i++)
        {
            float u = i / (float)(levels - 1);
            float y = ear * Mathf.Lerp(0.18f, 0.92f, u);
            float r = Mathf.Lerp(0.0038f, 0.0028f, u), length = Mathf.Lerp(0.012f, 0.009f, u);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 axis = (Vector3.up * 0.85f + across * (0.5f * s)).normalized;
                var foot = new Vector3(0f, y, 0f) + across * (0.001f * s);
                var scaled = new Vector2[grain.Length];
                for (int g = 0; g < grain.Length; g++)
                    scaled[g] = new Vector2(grain[g].x * r, grain[g].y * length);
                t.Add(TreeShapes.Revolve(foot, axis, scaled, sides, 0.05f, rng), FruitPart.Skin);
                if (detail == TreeDetail.Ultra && (i + (s > 0 ? 1 : 0)) % 2 == 0)
                {
                    Vector3 tip = foot + axis * length;
                    t.Add(TreeShapes.Tube(new[] { tip, tip + (axis + Vector3.up).normalized * 0.03f }, new[] { 0.0005f }, 3, 0f, rng, true), FruitPart.Blush);
                }
            }
            across = -across;
        }
        t.Centre = ear * 0.55f;
    }

    /// <summary>A cabbage: a firm round head with a few big outer leaves wrapped round it.</summary>
    private static void Cabbage(Template t, TreeRandom rng, TreeDetail detail)
    {
        const float R = 0.085f, H = 0.15f;
        t.Add(TreeShapes.Revolve(Vector3.zero, Vector3.up, Rings(new[]
            { V(0f, 0.002f), V(R * 0.5f, 0.012f), V(R * 0.92f, H * 0.3f), V(R, H * 0.55f), V(R * 0.85f, H * 0.84f), V(R * 0.45f, H * 0.98f), V(0f, H) }, detail), Pick(detail, 7, 10, 14), 0.03f, rng),
            FruitPart.Skin);
        int leaves = Pick(detail, 3, 4, 6);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < leaves; i++)
        {
            Vector3 out_ = Around(yaw + i * Mathf.PI * 2f / leaves + rng.Range(-0.2f, 0.2f));
            Blade(t, out_ * 0.03f + Vector3.up * 0.004f, Rising(out_, 0.75f), -out_, rng.Range(0.16f, 0.19f), 0.13f, Pick(detail, 2, 3, 4), 1.5f, 0.35f, FruitPart.Leaf, 0.0015f, 0.5f, 0.4f);
        }
        t.Centre = H * 0.5f;
    }

    /// <summary>A lettuce: a loose rosette of wide, frilled leaves, the inner ones closing over its heart.</summary>
    private static void Lettuce(Template t, TreeRandom rng, TreeDetail detail)
    {
        // A loose round heart, wrapped by upright inner leaves, in a ring of broad outer leaves curling out at their edges.
        int sides = Pick(detail, 6, 8, 10);
        t.Add(TreeShapes.Revolve(new Vector3(0f, 0.002f, 0f), Vector3.up, Rings(new[]
            { V(0f, 0f), V(0.022f, 0.004f), V(0.031f, 0.018f), V(0.032f, 0.032f), V(0.026f, 0.046f), V(0.014f, 0.054f), V(0f, 0.056f) }, detail), sides, 0.12f, rng), FruitPart.Heart);
        int sections = Pick(detail, 2, 3, 4);
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        int[] counts = { Pick(detail, 5, 6, 7), Pick(detail, 3, 5, 6) };
        float[] lengths = { 0.1f, 0.068f }, rises = { 0.55f, 1.2f }, curls = { -0.45f, 0.55f }, cups = { 0.35f, 0.75f }, from = { 0.014f, 0.022f };
        for (int w = 0; w < 2; w++)
            for (int i = 0; i < counts[w]; i++)
            {
                Vector3 out_ = Around(yaw + (i + w * 0.5f) * Mathf.PI * 2f / counts[w] + rng.Range(-0.15f, 0.15f));
                float rise = rises[w] + rng.Range(-0.1f, 0.1f), length = lengths[w] * rng.Range(0.9f, 1.1f);
                Blade(t, out_ * from[w] + Vector3.up * (0.004f + w * 0.006f), Rising(out_, rise), FaceOf(out_, rise), length, length * 0.95f, sections,
                    curls[w], cups[w], FruitPart.Skin, 0.0012f, 0.62f, 0.62f);
            }
        t.Centre = 0.035f;
    }

    // ------------------------------------------------------------------ fantasy fruit

    /// <summary>A leaf at a hanging fruit's stalk (on the twig's side), for the fruit that come with one.</summary>
    private static void StalkLeaf(Template t, float length)
    {
        Leaf(t, new Vector3(0f, 0.004f, 0f), new Vector3(1f, -0.35f, 0.2f).normalized, Vector3.down, length, length * 0.42f);
    }

    /// <summary>A moonfruit: a pale, softly lobed orb that glows, hanging under a small calyx.</summary>
    private static void Moonfruit(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.038f;
        Stick(t, rng, detail, new Vector3(0f, -0.004f, 0f), new Vector3(0f, 0.012f, 0f), 0.0022f, new Vector3(0.002f, 0f, 0f));
        t.Add(TreeShapes.Revolve(new Vector3(0f, 0.008f, 0f), Vector3.up, new[] { V(0f, 0f), V(0.008f, 0.002f), V(0.006f, 0.006f), V(0f, 0.007f) }, Pick(detail, 5, 6, 6), 0f, rng), FruitPart.Calyx);
        var c = new Vector3(0f, 0.012f + R * 1.05f, 0f);
        TreeShell body = TreeShapes.Revolve(c, Vector3.up, Rings(new[]
            { V(0f, -R * 1.05f), V(R * 0.55f, -R * 0.98f), V(R * 0.95f, -R * 0.35f), V(R, R * 0.25f), V(R * 0.82f, R * 0.78f), V(R * 0.42f, R * 1.08f), V(0f, R * 1.15f) }, detail),
            Pick(detail, 6, 12, 18), 0f, rng);
        Lobes(body, c, Vector3.up, 6, 0.06f);
        t.Add(body, FruitPart.Skin);
        if (leaf)
            StalkLeaf(t, 0.06f);
        t.Centre = c.y;
    }

    /// <summary>An emberfruit: a twisted, ribbed teardrop like a flame, its tip burning brightest.</summary>
    private static void Emberfruit(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.034f, L = 0.1f;
        Stick(t, rng, detail, new Vector3(0f, -0.004f, 0f), new Vector3(0f, 0.008f, 0f), 0.0022f, Vector3.zero);
        var foot = new Vector3(0f, 0.006f, 0f);
        TreeShell body = TreeShapes.Revolve(foot, Vector3.up, Rings(new[]
            { V(0f, 0f), V(R * 0.6f, L * 0.06f), V(R, L * 0.3f), V(R * 0.9f, L * 0.55f), V(R * 0.55f, L * 0.75f), V(R * 0.2f, L * 0.9f), V(0f, L) }, detail), Pick(detail, 5, 10, 15), 0f, rng);
        Lobes(body, foot, Vector3.up, 5, 0.2f);
        Twist(body, foot, Vector3.up, 14f);
        float flame = foot.y + L * 0.68f;
        t.Add(body, (a, b, c) => (a.y + b.y + c.y) / 3f > flame ? FruitPart.Calyx : FruitPart.Skin);
        if (leaf)
            StalkLeaf(t, 0.055f);
        t.Centre = foot.y + L * 0.36f;
    }

    /// <summary>A starfruit: long, with five sharp ridges, star-shaped across.</summary>
    private static void Starfruit(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.035f, L = 0.118f;
        Stick(t, rng, detail, new Vector3(0f, -0.004f, 0f), new Vector3(0f, 0.008f, 0f), 0.0022f, new Vector3(0.0015f, 0f, 0f));
        var foot = new Vector3(0f, 0.006f, 0f);
        TreeShell body = TreeShapes.Revolve(foot, Vector3.up, Rings(new[]
            { V(0f, 0f), V(R * 0.35f, L * 0.07f), V(R * 0.8f, L * 0.25f), V(R, L * 0.5f), V(R * 0.85f, L * 0.76f), V(R * 0.4f, L * 0.93f), V(0f, L) }, detail), Pick(detail, 10, 10, 15), 0f, rng);
        Lobes(body, foot, Vector3.up, 5, 0.5f);
        t.Add(body, FruitPart.Skin);
        if (leaf)
            StalkLeaf(t, 0.06f);
        t.Centre = foot.y + L * 0.5f;
    }

    /// <summary>A gemfruit: a faceted crystal hanging from a small dark cap.</summary>
    private static void Gemfruit(Template t, TreeRandom rng, TreeDetail detail, bool leaf)
    {
        const float R = 0.03f, L = 0.1f;
        Stick(t, rng, detail, new Vector3(0f, -0.004f, 0f), new Vector3(0f, 0.006f, 0f), 0.002f, Vector3.zero);
        t.Add(TreeShapes.Revolve(new Vector3(0f, 0.002f, 0f), Vector3.up, new[] { V(0f, 0f), V(0.011f, 0.007f), V(0.009f, 0.012f), V(0f, 0.013f) }, Pick(detail, 5, 6, 8), 0f, rng), FruitPart.Calyx);
        Vector2[] profile = detail == TreeDetail.Ultra
            ? new[] { V(0f, 0.008f), V(R * 0.55f, 0.012f), V(R * 0.9f, 0.025f), V(R, 0.045f), V(R * 0.94f, 0.065f), V(R * 0.55f, 0.088f), V(0f, L) }
            : new[] { V(0f, 0.008f), V(R * 0.8f, 0.02f), V(R, 0.045f), V(R * 0.92f, 0.068f), V(0f, L) };
        t.Add(TreeShapes.Revolve(Vector3.zero, Vector3.up, profile, Pick(detail, 5, 6, 8), 0f, rng), FruitPart.Skin);
        if (leaf)
            StalkLeaf(t, 0.055f);
        t.Centre = 0.05f;
    }
}
