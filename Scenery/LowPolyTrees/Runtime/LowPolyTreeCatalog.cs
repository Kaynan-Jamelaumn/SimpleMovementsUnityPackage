using System;
using System.Collections.Generic;

/// <summary>The groups the species fall in: the generator window's sections, the showcase's rows, the small plants' folders.</summary>
public enum TreeGroup
{
    /// <summary>Broadleaf trees, conifers, palms, desert and dead trees, bushes, stumps and logs, bamboo, giants.</summary>
    Trees,
    /// <summary>Giant mushrooms, mushroom trees, the crystal tree and the world tree.</summary>
    Fantasy,
    /// <summary>Trees with shaped leaves: cubes, pyramids, columns, clouds.</summary>
    Stylized,
    /// <summary>Fruit trees and berry bushes, the fantasy ones too.</summary>
    FruitTrees,
    /// <summary>Herbs and fantasy herbs.</summary>
    Herbs,
    Flowers,
    /// <summary>Ferns, grass, reeds and water lilies: plants to fill the ground and the water's edge (no produce).</summary>
    WildPlants,
    /// <summary>The herb-sized mushrooms, in groups and single (and the mixed mushroom cluster).</summary>
    Mushrooms,
    Vegetables,
}

/// <summary>
/// What every <see cref="TreeSpecies"/> is: its name, a description with its size and where it grows, the foliages it
/// comes in and the set Generate Default Trees makes. Shared by the generator window, the showcase and the tests.
/// </summary>
public static class LowPolyTreeCatalog
{
    /// <summary>Every species, in menu order.</summary>
    public static readonly TreeSpecies[] Species = (TreeSpecies[])Enum.GetValues(typeof(TreeSpecies));

    /// <summary>Every foliage, in menu order.</summary>
    public static readonly TreeFoliage[] AllFoliages = (TreeFoliage[])Enum.GetValues(typeof(TreeFoliage));

    private static readonly TreeFoliage[] Seasons = { TreeFoliage.Green, TreeFoliage.Autumn, TreeFoliage.Snowy, TreeFoliage.Blossom };
    private static readonly TreeFoliage[] Evergreen = { TreeFoliage.Green, TreeFoliage.Snowy };
    private static readonly TreeFoliage[] Dry = { TreeFoliage.Green, TreeFoliage.Autumn };
    private static readonly TreeFoliage[] NoBlossom = { TreeFoliage.Green, TreeFoliage.Autumn, TreeFoliage.Snowy };
    private static readonly TreeFoliage[] Savanna = { TreeFoliage.Green, TreeFoliage.Autumn, TreeFoliage.Blossom };
    private static readonly TreeFoliage[] Flowering = { TreeFoliage.Green, TreeFoliage.Blossom };
    private static readonly TreeFoliage[] GreenOnly = { TreeFoliage.Green };
    private static readonly TreeFoliage[] Fungi = { TreeFoliage.Green, TreeFoliage.Snowy, TreeFoliage.Glowing };
    private static readonly TreeFoliage[] Fantasy = { TreeFoliage.Green, TreeFoliage.Autumn, TreeFoliage.Snowy, TreeFoliage.Blossom, TreeFoliage.Glowing };
    // The fruit trees that shed their leaves go through every season, bare in winter (with snow on the branches, or not).
    private static readonly TreeFoliage[] Orchard = { TreeFoliage.Green, TreeFoliage.Blossom, TreeFoliage.Autumn, TreeFoliage.Bare, TreeFoliage.Winter };
    // The berry bushes flower small (their flowers are drawn with the fruit), so they have no blossom foliage. The small
    // plants that die back in winter go the same way: green, yellowing, dead stalks (with snow on them, or not).
    private static readonly TreeFoliage[] Berries = { TreeFoliage.Green, TreeFoliage.Autumn, TreeFoliage.Bare, TreeFoliage.Winter };
    private static readonly TreeFoliage[] Pond = { TreeFoliage.Green, TreeFoliage.Autumn };

    /// <summary>One entry of the default set: a species in a foliage, in a number of variants.</summary>
    public struct Entry
    {
        public TreeSpecies Species;
        public TreeFoliage Foliage;
        public int Variants;

        public Entry(TreeSpecies species, TreeFoliage foliage, int variants)
        {
            Species = species;
            Foliage = foliage;
            Variants = variants;
        }
    }

    /// <summary>What Generate Default Trees makes: every species, with the most useful seasons (314 prefabs).</summary>
    public static readonly Entry[] Defaults =
    {
        new Entry(TreeSpecies.Oak, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Oak, TreeFoliage.Autumn, 2),
        new Entry(TreeSpecies.Oak, TreeFoliage.Snowy, 2),
        new Entry(TreeSpecies.Oak, TreeFoliage.Blossom, 2),
        new Entry(TreeSpecies.Pine, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Pine, TreeFoliage.Snowy, 2),
        new Entry(TreeSpecies.Birch, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Birch, TreeFoliage.Autumn, 2),
        new Entry(TreeSpecies.Palm, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.AncientOak, TreeFoliage.Green, 1),
        new Entry(TreeSpecies.AncientOak, TreeFoliage.Autumn, 1),
        new Entry(TreeSpecies.Maple, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Maple, TreeFoliage.Autumn, 2),
        new Entry(TreeSpecies.Fir, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Fir, TreeFoliage.Snowy, 2),
        new Entry(TreeSpecies.Cypress, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Willow, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Acacia, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.JungleTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.DeadTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.DeadTree, TreeFoliage.Snowy, 2),
        new Entry(TreeSpecies.Cactus, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Cactus, TreeFoliage.Blossom, 2),
        new Entry(TreeSpecies.Bush, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Bush, TreeFoliage.Autumn, 2),
        new Entry(TreeSpecies.Bush, TreeFoliage.Blossom, 2),
        new Entry(TreeSpecies.Stump, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Stump, TreeFoliage.Snowy, 1),
        new Entry(TreeSpecies.FallenLog, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.FallenLog, TreeFoliage.Snowy, 1),
        new Entry(TreeSpecies.Bamboo, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Bamboo, TreeFoliage.Snowy, 1),
        new Entry(TreeSpecies.MushroomCluster, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.MushroomCluster, TreeFoliage.Glowing, 2),
        new Entry(TreeSpecies.GiantMushroom, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.GiantMushroom, TreeFoliage.Glowing, 3),
        new Entry(TreeSpecies.GiantMushroom, TreeFoliage.Snowy, 1),
        new Entry(TreeSpecies.MushroomTree, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.MushroomTree, TreeFoliage.Glowing, 2),
        new Entry(TreeSpecies.Redwood, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Redwood, TreeFoliage.Snowy, 1),
        new Entry(TreeSpecies.WorldTree, TreeFoliage.Green, 1),
        new Entry(TreeSpecies.WorldTree, TreeFoliage.Blossom, 1),
        new Entry(TreeSpecies.WorldTree, TreeFoliage.Glowing, 1),
        new Entry(TreeSpecies.GoldenWillow, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.GoldenWillow, TreeFoliage.Autumn, 1),
        new Entry(TreeSpecies.GiantMorel, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.GiantMorel, TreeFoliage.Glowing, 1),
        new Entry(TreeSpecies.InkCap, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.InkCap, TreeFoliage.Glowing, 1),
        new Entry(TreeSpecies.FunnelMushroom, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.FunnelMushroom, TreeFoliage.Glowing, 1),
        new Entry(TreeSpecies.CoralFungus, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.CoralFungus, TreeFoliage.Glowing, 1),
        new Entry(TreeSpecies.TieredMushroom, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.TieredMushroom, TreeFoliage.Glowing, 2),
        new Entry(TreeSpecies.CubeTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.CubeTree, TreeFoliage.Autumn, 1),
        new Entry(TreeSpecies.CubeTree, TreeFoliage.Snowy, 1),
        new Entry(TreeSpecies.CubeTree, TreeFoliage.Blossom, 1),
        new Entry(TreeSpecies.PyramidTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.PyramidTree, TreeFoliage.Snowy, 1),
        new Entry(TreeSpecies.ColumnTree, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.ColumnTree, TreeFoliage.Autumn, 1),
        new Entry(TreeSpecies.CloudTree, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.CloudTree, TreeFoliage.Autumn, 1),
        new Entry(TreeSpecies.CloudTree, TreeFoliage.Blossom, 1),
        new Entry(TreeSpecies.CrystalTree, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.CrystalTree, TreeFoliage.Glowing, 2),
        // The fruit trees and berry bushes come green: each prefab also holds its tree in every season it goes through
        // (LowPolyTreeFruit), and its fruit.
        new Entry(TreeSpecies.AppleTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.PearTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.CherryTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.PlumTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.PeachTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.OrangeTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.LemonTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.CoconutPalm, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.BlueberryBush, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.RaspberryBush, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.BlackberryBush, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.RedcurrantBush, TreeFoliage.Green, 3),
        // The small plants: each prefab holds its plant in every season it goes through, and its produce (like the fruit trees).
        new Entry(TreeSpecies.Chamomile, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Lavender, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Mint, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Sage, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Rosemary, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Basil, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Mandrake, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Nightshade, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Moonpetal, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Emberroot, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Frostbloom, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.TwilightBloom, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Daisy, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Poppy, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Sunflower, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Tulip, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Bluebell, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Rose, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Lily, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Foxglove, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Dandelion, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Fern, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.Fern, TreeFoliage.Autumn, 1),
        new Entry(TreeSpecies.Fern, TreeFoliage.Snowy, 1),
        new Entry(TreeSpecies.GrassTuft, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.GrassTuft, TreeFoliage.Autumn, 2),
        new Entry(TreeSpecies.GrassTuft, TreeFoliage.Snowy, 1),
        new Entry(TreeSpecies.Reeds, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Reeds, TreeFoliage.Autumn, 1),
        new Entry(TreeSpecies.WaterLily, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.FlyAgaric, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Porcini, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Chanterelle, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Morel, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Puffball, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.ShaggyInkCap, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Parasol, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Glowcap, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.FlyAgaricSingle, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.PorciniSingle, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.ChanterelleSingle, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.MorelSingle, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.PuffballSingle, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.ShaggyInkCapSingle, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.ParasolSingle, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.GlowcapSingle, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Carrot, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Potato, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Tomato, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Cabbage, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Lettuce, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Pumpkin, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Corn, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Wheat, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Bean, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Onion, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Beetroot, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Pepper, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.Strawberry, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.MoonfruitTree, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.EmberfruitTree, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.StarfruitTree, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.GemfruitTree, TreeFoliage.Green, 3),
        new Entry(TreeSpecies.FrostberryBush, TreeFoliage.Green, 2),
        new Entry(TreeSpecies.GlowberryBush, TreeFoliage.Green, 2),
    };

    /// <summary>The number of prefabs in <see cref="Defaults"/>.</summary>
    public static int DefaultCount
    {
        get
        {
            int count = 0;
            foreach (Entry entry in Defaults)
                count += entry.Variants;
            return count;
        }
    }

    /// <summary>The foliages a species comes in (the others would look the same as Green, or make no sense).</summary>
    public static TreeFoliage[] Foliages(TreeSpecies species)
    {
        switch (species)
        {
            case TreeSpecies.Oak:
            case TreeSpecies.Birch:
            case TreeSpecies.AncientOak:
            case TreeSpecies.Maple:
            case TreeSpecies.Bush:
            case TreeSpecies.CubeTree:
            case TreeSpecies.CloudTree:
                return Seasons;
            case TreeSpecies.Pine:
            case TreeSpecies.Fir:
            case TreeSpecies.Cypress:
            case TreeSpecies.DeadTree:
            case TreeSpecies.Stump:
            case TreeSpecies.FallenLog:
            case TreeSpecies.Bamboo:
            case TreeSpecies.Redwood:
            case TreeSpecies.PyramidTree:
                return Evergreen;
            case TreeSpecies.MushroomCluster:
            case TreeSpecies.GiantMushroom:
            case TreeSpecies.MushroomTree:
            case TreeSpecies.GiantMorel:
            case TreeSpecies.InkCap:
            case TreeSpecies.FunnelMushroom:
            case TreeSpecies.CoralFungus:
            case TreeSpecies.TieredMushroom:
            case TreeSpecies.CrystalTree:
                return Fungi;
            case TreeSpecies.WorldTree:
                return Fantasy;
            case TreeSpecies.Palm:
            case TreeSpecies.CoconutPalm:
                return Dry;
            case TreeSpecies.AppleTree:
            case TreeSpecies.PearTree:
            case TreeSpecies.CherryTree:
            case TreeSpecies.PlumTree:
            case TreeSpecies.PeachTree:
                return Orchard;
            case TreeSpecies.OrangeTree:
            case TreeSpecies.LemonTree:
                return Evergreen;
            case TreeSpecies.BlueberryBush:
            case TreeSpecies.RaspberryBush:
            case TreeSpecies.BlackberryBush:
            case TreeSpecies.RedcurrantBush:
            case TreeSpecies.GlowberryBush:
            // The small plants that die back in winter to dead stalks.
            case TreeSpecies.Chamomile:
            case TreeSpecies.Mint:
            case TreeSpecies.Basil:
            case TreeSpecies.Nightshade:
            case TreeSpecies.TwilightBloom:
            case TreeSpecies.Daisy:
            case TreeSpecies.Poppy:
            case TreeSpecies.Sunflower:
            case TreeSpecies.Tulip:
            case TreeSpecies.Bluebell:
            case TreeSpecies.Rose:
            case TreeSpecies.Lily:
            case TreeSpecies.Foxglove:
            case TreeSpecies.Dandelion:
            case TreeSpecies.Potato:
            case TreeSpecies.Tomato:
            case TreeSpecies.Pumpkin:
            case TreeSpecies.Corn:
            case TreeSpecies.Wheat:
            case TreeSpecies.Bean:
            case TreeSpecies.Pepper:
            case TreeSpecies.Strawberry:
                return Berries;
            // The evergreen herbs and the plants whose produce is most of the plant (heads). (The herb-sized mushrooms
            // and the rows of carrots, onions and beetroot are Green only: their produce is all there is of them, so they
            // look the same in every season.)
            case TreeSpecies.Lavender:
            case TreeSpecies.Sage:
            case TreeSpecies.Rosemary:
            case TreeSpecies.Moonpetal:
            case TreeSpecies.Frostbloom:
            case TreeSpecies.Mandrake:
            case TreeSpecies.Emberroot:
            case TreeSpecies.Cabbage:
            case TreeSpecies.Lettuce:
            case TreeSpecies.MoonfruitTree:
            case TreeSpecies.EmberfruitTree:
            case TreeSpecies.GemfruitTree:
            case TreeSpecies.FrostberryBush:
                return Evergreen;
            case TreeSpecies.StarfruitTree:
                return Orchard;
            case TreeSpecies.Fern:
            case TreeSpecies.GrassTuft:
            case TreeSpecies.Reeds:
                return NoBlossom;
            case TreeSpecies.WaterLily:
                return Pond;
            case TreeSpecies.Willow:
            case TreeSpecies.GoldenWillow:
            case TreeSpecies.ColumnTree:
                return NoBlossom;
            case TreeSpecies.Acacia:
                return Savanna;
            case TreeSpecies.Cactus:
                return Flowering;
            default:
                return GreenOnly;
        }
    }

    public static bool Supports(TreeSpecies species, TreeFoliage foliage) => Array.IndexOf(Foliages(species), foliage) >= 0;

    /// <summary>Whether a tree in a foliage has leaves (not in the bare foliages: <see cref="TreeFoliage.Bare"/>, <see cref="TreeFoliage.Winter"/>).</summary>
    public static bool HasLeaves(TreeFoliage foliage) => foliage != TreeFoliage.Bare && foliage != TreeFoliage.Winter;

    /// <summary>The fruit a species bears, or the produce a small plant gives: None for the other trees and the wild plants.</summary>
    public static TreeFruit Fruit(TreeSpecies species)
    {
        switch (species)
        {
            case TreeSpecies.AppleTree: return TreeFruit.Apple;
            case TreeSpecies.PearTree: return TreeFruit.Pear;
            case TreeSpecies.CherryTree: return TreeFruit.Cherry;
            case TreeSpecies.PlumTree: return TreeFruit.Plum;
            case TreeSpecies.PeachTree: return TreeFruit.Peach;
            case TreeSpecies.OrangeTree: return TreeFruit.Orange;
            case TreeSpecies.LemonTree: return TreeFruit.Lemon;
            case TreeSpecies.CoconutPalm: return TreeFruit.Coconut;
            case TreeSpecies.BlueberryBush: return TreeFruit.Blueberry;
            case TreeSpecies.RaspberryBush: return TreeFruit.Raspberry;
            case TreeSpecies.BlackberryBush: return TreeFruit.Blackberry;
            case TreeSpecies.RedcurrantBush: return TreeFruit.Redcurrant;
            case TreeSpecies.Chamomile: return TreeFruit.Chamomile;
            case TreeSpecies.Lavender: return TreeFruit.Lavender;
            case TreeSpecies.Mint: return TreeFruit.Mint;
            case TreeSpecies.Sage: return TreeFruit.Sage;
            case TreeSpecies.Rosemary: return TreeFruit.Rosemary;
            case TreeSpecies.Basil: return TreeFruit.Basil;
            case TreeSpecies.Mandrake: return TreeFruit.Mandrake;
            case TreeSpecies.Nightshade: return TreeFruit.Nightshade;
            case TreeSpecies.Moonpetal: return TreeFruit.Moonpetal;
            case TreeSpecies.Emberroot: return TreeFruit.Emberroot;
            case TreeSpecies.Frostbloom: return TreeFruit.Frostbloom;
            case TreeSpecies.TwilightBloom: return TreeFruit.TwilightBloom;
            case TreeSpecies.Daisy: return TreeFruit.Daisy;
            case TreeSpecies.Poppy: return TreeFruit.Poppy;
            case TreeSpecies.Sunflower: return TreeFruit.Sunflower;
            case TreeSpecies.Tulip: return TreeFruit.Tulip;
            case TreeSpecies.Bluebell: return TreeFruit.Bluebell;
            case TreeSpecies.Rose: return TreeFruit.Rose;
            case TreeSpecies.Lily: return TreeFruit.Lily;
            case TreeSpecies.Foxglove: return TreeFruit.Foxglove;
            case TreeSpecies.Dandelion: return TreeFruit.Dandelion;
            case TreeSpecies.FlyAgaric:
            case TreeSpecies.FlyAgaricSingle: return TreeFruit.FlyAgaric;
            case TreeSpecies.Porcini:
            case TreeSpecies.PorciniSingle: return TreeFruit.Porcini;
            case TreeSpecies.Chanterelle:
            case TreeSpecies.ChanterelleSingle: return TreeFruit.Chanterelle;
            case TreeSpecies.Morel:
            case TreeSpecies.MorelSingle: return TreeFruit.Morel;
            case TreeSpecies.Puffball:
            case TreeSpecies.PuffballSingle: return TreeFruit.Puffball;
            case TreeSpecies.ShaggyInkCap:
            case TreeSpecies.ShaggyInkCapSingle: return TreeFruit.ShaggyInkCap;
            case TreeSpecies.Parasol:
            case TreeSpecies.ParasolSingle: return TreeFruit.Parasol;
            case TreeSpecies.Glowcap:
            case TreeSpecies.GlowcapSingle: return TreeFruit.Glowcap;
            case TreeSpecies.Carrot: return TreeFruit.Carrot;
            case TreeSpecies.Potato: return TreeFruit.Potato;
            case TreeSpecies.Tomato: return TreeFruit.Tomato;
            case TreeSpecies.Cabbage: return TreeFruit.Cabbage;
            case TreeSpecies.Lettuce: return TreeFruit.Lettuce;
            case TreeSpecies.Pumpkin: return TreeFruit.Pumpkin;
            case TreeSpecies.Corn: return TreeFruit.Corn;
            case TreeSpecies.Wheat: return TreeFruit.Wheat;
            case TreeSpecies.Bean: return TreeFruit.Bean;
            case TreeSpecies.Onion: return TreeFruit.Onion;
            case TreeSpecies.Beetroot: return TreeFruit.Beetroot;
            case TreeSpecies.Pepper: return TreeFruit.Pepper;
            case TreeSpecies.Strawberry: return TreeFruit.Strawberry;
            case TreeSpecies.MoonfruitTree: return TreeFruit.Moonfruit;
            case TreeSpecies.EmberfruitTree: return TreeFruit.Emberfruit;
            case TreeSpecies.StarfruitTree: return TreeFruit.Starfruit;
            case TreeSpecies.GemfruitTree: return TreeFruit.Gemfruit;
            case TreeSpecies.FrostberryBush: return TreeFruit.Frostberry;
            case TreeSpecies.GlowberryBush: return TreeFruit.Glowberry;
            default: return TreeFruit.None;
        }
    }

    /// <summary>
    /// True for the fruit trees and berry bushes and the small plants with produce: their fruit (flower heads, mushrooms,
    /// roots...) grows at <see cref="LowPolyTreeMeshData.FruitPoints"/>.
    /// </summary>
    public static bool BearsFruit(TreeSpecies species) => Fruit(species) != TreeFruit.None;

    /// <summary>
    /// The species that bears a fruit: the first that does (a mushroom's group, not the single one: the two bear the
    /// same mushrooms and grow by the same rules).
    /// </summary>
    public static TreeSpecies SpeciesOf(TreeFruit fruit)
    {
        foreach (TreeSpecies species in Species)
            if (Fruit(species) == fruit)
                return species;
        return TreeSpecies.Oak;
    }

    /// <summary>
    /// True for species whose "leaves" are solid things a character stands on, not foliage to walk through: mushroom
    /// caps (and crystals). Under <see cref="TreeLeavesCollision.SolidOnly"/>, the default, only these trees get a
    /// leaves collider.
    /// </summary>
    public static bool HasSolidLeaves(TreeSpecies species)
    {
        switch (species)
        {
            case TreeSpecies.MushroomCluster:
            case TreeSpecies.GiantMushroom:
            case TreeSpecies.MushroomTree:
            case TreeSpecies.GiantMorel:
            case TreeSpecies.InkCap:
            case TreeSpecies.FunnelMushroom:
            case TreeSpecies.CoralFungus:
            case TreeSpecies.TieredMushroom:
            case TreeSpecies.CrystalTree:
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// True for the magical plants with a glow of their own, in every foliage: a moonpetal's flowers, an emberroot's
    /// coals, the glowing hearts of the moonfruit and emberfruit trees. Every other tree glows only in Glowing foliage
    /// (a glowcap's and a glowberry's light is in their produce).
    /// </summary>
    public static bool GlowsByNature(TreeSpecies species) =>
        species == TreeSpecies.Moonpetal || species == TreeSpecies.Emberroot || species == TreeSpecies.MoonfruitTree || species == TreeSpecies.EmberfruitTree;

    /// <summary>
    /// Whether a tree of a species gets a leaves collider, next to its wood's, under a leaves collision setting (never a
    /// small plant: see <see cref="IsSmallPlant"/>).
    /// </summary>
    public static bool LeavesCollide(TreeSpecies species, TreeLeavesCollision collision) =>
        !IsSmallPlant(species) && (collision == TreeLeavesCollision.All || (collision == TreeLeavesCollision.SolidOnly && HasSolidLeaves(species)));

    /// <summary>The group a species belongs to.</summary>
    public static TreeGroup Group(TreeSpecies species)
    {
        switch (species)
        {
            case TreeSpecies.GiantMushroom:
            case TreeSpecies.MushroomTree:
            case TreeSpecies.WorldTree:
            case TreeSpecies.GiantMorel:
            case TreeSpecies.InkCap:
            case TreeSpecies.FunnelMushroom:
            case TreeSpecies.CoralFungus:
            case TreeSpecies.TieredMushroom:
            case TreeSpecies.CrystalTree:
                return TreeGroup.Fantasy;
            case TreeSpecies.CubeTree:
            case TreeSpecies.PyramidTree:
            case TreeSpecies.ColumnTree:
            case TreeSpecies.CloudTree:
                return TreeGroup.Stylized;
            case TreeSpecies.MushroomCluster:
            case TreeSpecies.FlyAgaric:
            case TreeSpecies.Porcini:
            case TreeSpecies.Chanterelle:
            case TreeSpecies.Morel:
            case TreeSpecies.Puffball:
            case TreeSpecies.ShaggyInkCap:
            case TreeSpecies.Parasol:
            case TreeSpecies.Glowcap:
            case TreeSpecies.FlyAgaricSingle:
            case TreeSpecies.PorciniSingle:
            case TreeSpecies.ChanterelleSingle:
            case TreeSpecies.MorelSingle:
            case TreeSpecies.PuffballSingle:
            case TreeSpecies.ShaggyInkCapSingle:
            case TreeSpecies.ParasolSingle:
            case TreeSpecies.GlowcapSingle:
                return TreeGroup.Mushrooms;
            case TreeSpecies.Chamomile:
            case TreeSpecies.Lavender:
            case TreeSpecies.Mint:
            case TreeSpecies.Sage:
            case TreeSpecies.Rosemary:
            case TreeSpecies.Basil:
            case TreeSpecies.Mandrake:
            case TreeSpecies.Nightshade:
            case TreeSpecies.Moonpetal:
            case TreeSpecies.Emberroot:
            case TreeSpecies.Frostbloom:
            case TreeSpecies.TwilightBloom:
                return TreeGroup.Herbs;
            case TreeSpecies.Daisy:
            case TreeSpecies.Poppy:
            case TreeSpecies.Sunflower:
            case TreeSpecies.Tulip:
            case TreeSpecies.Bluebell:
            case TreeSpecies.Rose:
            case TreeSpecies.Lily:
            case TreeSpecies.Foxglove:
            case TreeSpecies.Dandelion:
                return TreeGroup.Flowers;
            case TreeSpecies.Fern:
            case TreeSpecies.GrassTuft:
            case TreeSpecies.Reeds:
            case TreeSpecies.WaterLily:
                return TreeGroup.WildPlants;
            case TreeSpecies.Carrot:
            case TreeSpecies.Potato:
            case TreeSpecies.Tomato:
            case TreeSpecies.Cabbage:
            case TreeSpecies.Lettuce:
            case TreeSpecies.Pumpkin:
            case TreeSpecies.Corn:
            case TreeSpecies.Wheat:
            case TreeSpecies.Bean:
            case TreeSpecies.Onion:
            case TreeSpecies.Beetroot:
            case TreeSpecies.Pepper:
            case TreeSpecies.Strawberry:
                return TreeGroup.Vegetables;
            default:
                return BearsFruit(species) ? TreeGroup.FruitTrees : TreeGroup.Trees;
        }
    }

    /// <summary>"Trees", "Fruit Trees", "Wild Plants"...</summary>
    public static string GroupName(TreeGroup group)
    {
        switch (group)
        {
            case TreeGroup.FruitTrees: return "Fruit Trees";
            case TreeGroup.WildPlants: return "Wild Plants";
            default: return group.ToString();
        }
    }

    /// <summary>
    /// True for the small plants - herbs, flowers, wild plants, the herb-sized mushrooms and vegetables: characters walk
    /// through them, so instead of solid colliders they get one trigger box round the plant (it stops nobody, and the
    /// player can still aim at it to pick its produce).
    /// </summary>
    public static bool IsSmallPlant(TreeSpecies species)
    {
        switch (Group(species))
        {
            case TreeGroup.Herbs:
            case TreeGroup.Flowers:
            case TreeGroup.WildPlants:
            case TreeGroup.Vegetables:
                return true;
            case TreeGroup.Mushrooms:
                return species != TreeSpecies.MushroomCluster;
            default:
                return false;
        }
    }

    /// <summary>
    /// True for the small plants that are all produce, with nothing of their own to draw: the herb-sized mushrooms (each
    /// mushroom, in a group or alone, is what is picked) and the rows of carrots, onions and beetroot (each root is
    /// pulled up with its leafy top). Their own mesh is empty: their produce (the Fruit child's mesh) is all there is of them.
    /// </summary>
    public static bool IsAllProduce(TreeSpecies species)
    {
        switch (species)
        {
            case TreeSpecies.Carrot:
            case TreeSpecies.Onion:
            case TreeSpecies.Beetroot:
                return true;
            default:
                return IsSmallPlant(species) && Group(species) == TreeGroup.Mushrooms;
        }
    }

    /// <summary>
    /// The folder a species' prefabs go in, inside the trees' folder: the small plants each in their group's ("Herbs",
    /// "Flowers", "Wild Plants", "Mushrooms", "Vegetables"); every tree at the top (empty), where it always was.
    /// </summary>
    public static string Subfolder(TreeSpecies species) => IsSmallPlant(species) ? GroupName(Group(species)) : "";

    /// <summary>Every species and foliage pair the builder supports.</summary>
    public static IEnumerable<(TreeSpecies species, TreeFoliage foliage)> Pairs()
    {
        foreach (TreeSpecies species in Species)
            foreach (TreeFoliage foliage in Foliages(species))
                yield return (species, foliage);
    }

    /// <summary>"Ancient Oak", "Jungle Tree", "Fallen Log"...</summary>
    public static string DisplayName(TreeSpecies species)
    {
        switch (species)
        {
            case TreeSpecies.AncientOak: return "Ancient Oak";
            case TreeSpecies.JungleTree: return "Jungle Tree";
            case TreeSpecies.DeadTree: return "Dead Tree";
            case TreeSpecies.FallenLog: return "Fallen Log";
            case TreeSpecies.MushroomCluster: return "Mushroom Cluster";
            case TreeSpecies.GiantMushroom: return "Giant Mushroom";
            case TreeSpecies.MushroomTree: return "Mushroom Tree";
            case TreeSpecies.WorldTree: return "World Tree";
            case TreeSpecies.GoldenWillow: return "Golden Willow";
            case TreeSpecies.GiantMorel: return "Giant Morel";
            case TreeSpecies.InkCap: return "Ink Cap";
            case TreeSpecies.FunnelMushroom: return "Funnel Mushroom";
            case TreeSpecies.CoralFungus: return "Coral Fungus";
            case TreeSpecies.TieredMushroom: return "Tiered Mushroom";
            case TreeSpecies.CubeTree: return "Cube Tree";
            case TreeSpecies.PyramidTree: return "Pyramid Tree";
            case TreeSpecies.ColumnTree: return "Column Tree";
            case TreeSpecies.CloudTree: return "Cloud Tree";
            case TreeSpecies.CrystalTree: return "Crystal Tree";
            case TreeSpecies.AppleTree: return "Apple Tree";
            case TreeSpecies.PearTree: return "Pear Tree";
            case TreeSpecies.CherryTree: return "Cherry Tree";
            case TreeSpecies.PlumTree: return "Plum Tree";
            case TreeSpecies.PeachTree: return "Peach Tree";
            case TreeSpecies.OrangeTree: return "Orange Tree";
            case TreeSpecies.LemonTree: return "Lemon Tree";
            case TreeSpecies.CoconutPalm: return "Coconut Palm";
            case TreeSpecies.BlueberryBush: return "Blueberry Bush";
            case TreeSpecies.RaspberryBush: return "Raspberry Bush";
            case TreeSpecies.BlackberryBush: return "Blackberry Bush";
            case TreeSpecies.RedcurrantBush: return "Redcurrant Bush";
            case TreeSpecies.TwilightBloom: return "Twilight Bloom";
            case TreeSpecies.GrassTuft: return "Grass Tuft";
            case TreeSpecies.WaterLily: return "Water Lily";
            case TreeSpecies.FlyAgaric: return "Fly Agaric";
            case TreeSpecies.ShaggyInkCap: return "Shaggy Ink Cap";
            case TreeSpecies.MoonfruitTree: return "Moonfruit Tree";
            case TreeSpecies.EmberfruitTree: return "Emberfruit Tree";
            case TreeSpecies.StarfruitTree: return "Starfruit Tree";
            case TreeSpecies.GemfruitTree: return "Gemfruit Tree";
            case TreeSpecies.FrostberryBush: return "Frostberry Bush";
            case TreeSpecies.GlowberryBush: return "Glowberry Bush";
            case TreeSpecies.FlyAgaricSingle: return "Fly Agaric (Single)";
            case TreeSpecies.PorciniSingle: return "Porcini (Single)";
            case TreeSpecies.ChanterelleSingle: return "Chanterelle (Single)";
            case TreeSpecies.MorelSingle: return "Morel (Single)";
            case TreeSpecies.PuffballSingle: return "Puffball (Single)";
            case TreeSpecies.ShaggyInkCapSingle: return "Shaggy Ink Cap (Single)";
            case TreeSpecies.ParasolSingle: return "Parasol (Single)";
            case TreeSpecies.GlowcapSingle: return "Glowcap (Single)";
            default: return species.ToString();
        }
    }

    /// <summary>What the species looks like, its size and where it fits.</summary>
    public static string Description(TreeSpecies species)
    {
        switch (species)
        {
            case TreeSpecies.Oak: return "A broad oak: short thick trunk, forked branches, lumpy round leaf clusters. About 6.5 m tall, 6 m wide. Forests, grassland, lone trees.";
            case TreeSpecies.Pine: return "A broad conifer: straight trunk under jagged, drooping tiers of needles. About 9 m tall. Highland forests, mountains, tundra.";
            case TreeSpecies.Birch: return "A slender white birch with dark marks and small clusters in a loose oval crown. About 9 m tall. Forests, highlands.";
            case TreeSpecies.Palm: return "A curved, ringed palm with arching serrated fronds and coconuts. About 8 m tall. Beaches, coasts, oases, jungle.";
            case TreeSpecies.AncientOak: return "A huge old oak for landmarks: buttress roots, massive trunk, wide canopy. About 11 m tall and wide.";
            case TreeSpecies.Maple: return "A maple: central trunk under a tall, dense oval crown, bright red in autumn. About 8.5 m tall. Forests, parks.";
            case TreeSpecies.Fir: return "A slim fir: a narrow spire of many small drooping tiers. About 11.5 m tall, 4 m wide. Mountains, snowy forests.";
            case TreeSpecies.Cypress: return "A Mediterranean cypress: a tall, narrow flame of dark foliage. About 9.5 m tall, 2 m wide. Hills, villas, cemeteries.";
            case TreeSpecies.Willow: return "A weeping willow: leaning trunk, wide dome, curtains of hanging leaf strands. About 7 m tall, 8 m wide. Lakes, rivers, swamps.";
            case TreeSpecies.Acacia: return "A savanna acacia: forked, leaning trunk under flat, layered umbrella pads. About 6 m tall, 8 m wide. Savanna, dry grassland.";
            case TreeSpecies.JungleTree: return "A rainforest giant: buttress roots, tall straight trunk, wide layered crown, hanging vines. About 13 m tall. Jungle.";
            case TreeSpecies.DeadTree: return "A bare, dead tree: gnarled trunk, forked pointed branches, no leaves. About 7 m tall. Swamps, tundra, deserts, volcanic land.";
            case TreeSpecies.Cactus: return "A saguaro cactus: ribbed column, arms bending upwards, buds on top. About 4.5 m tall. Deserts.";
            case TreeSpecies.Bush: return "A round bush of lumpy leaf clusters hugging the ground. About 1.3 m tall, 2 m wide. Everywhere under and between trees.";
            case TreeSpecies.Stump: return "A cut tree stump: roots, rings on the cut face, moss. About 0.7 m tall. Forests, logging camps.";
            case TreeSpecies.FallenLog: return "A fallen log on the ground: cut ends with rings, broken branch stubs, moss. About 3.8 m long. Forests, rivers.";
            case TreeSpecies.Bamboo: return "A bamboo cluster: tall jointed culms arching out of one clump, sprays of narrow leaves. About 6.5 m tall, 4.5 m wide. Jungle, riverbanks, gardens.";
            case TreeSpecies.MushroomCluster: return "A cluster of small mushrooms of mixed kinds: spotted toadstools, fat boletes, bell caps, parasols. About 0.6 m tall. Forest floors, fantasy glades, caves.";
            case TreeSpecies.GiantMushroom: return "A fantasy giant mushroom: a thick stem with a skirt under a huge cap (spotted toadstool, bolete or parasol). About 7 m tall. Fantasy forests, swamps, caves.";
            case TreeSpecies.MushroomTree: return "A fantasy mushroom tree: a twisted trunk branching into stems that end in caps, shelf fungi on the trunk. About 8.5 m tall. Fantasy forests, swamps.";
            case TreeSpecies.Redwood: return "A giant redwood: a massive fluted, reddish trunk, bare below a narrow crown of drooping sprays. About 32 m tall. Coastal and old-growth forests.";
            case TreeSpecies.WorldTree: return "A fantasy world tree for landmarks: intertwined trunks on arching roots, huge limbs, a vast canopy, vines, golden fruit. About 22 m tall, 27 m wide.";
            case TreeSpecies.GoldenWillow: return "A golden weeping willow shaped like a fountain: tall straight trunk, long arching limbs, tiers of golden-green curtains almost to the ground. About 7.5 m tall, 6 m wide. Lakes, rivers, parks.";
            case TreeSpecies.GiantMorel: return "A fantasy giant morel: a tall honey-brown cone of honeycomb ridges and deep pits on a thick pale stem. About 5 m tall. Fantasy forests, burnt woods.";
            case TreeSpecies.InkCap: return "Fantasy giant shaggy ink caps: a clump of tall white bell caps with shaggy scales and inky black rims. About 5 m tall. Fantasy meadows, roadsides, caves.";
            case TreeSpecies.FunnelMushroom: return "A fantasy giant funnel mushroom: golden-orange trumpets with wavy rims and ridged undersides from one foot. About 4.5 m tall. Fantasy forests, mossy glades.";
            case TreeSpecies.CoralFungus: return "A fantasy giant coral fungus: a branching coral of pink fingers with rounded tips. About 3 m tall and wide. Fantasy forests, reefs on land, caves.";
            case TreeSpecies.TieredMushroom: return "A fantasy tiered mushroom: a curving stalk with flat blue-violet caps stacked up it like a pagoda. About 7 m tall. Fantasy forests, magic glades, caves.";
            case TreeSpecies.CubeTree: return "A stylized tree whose leaves are cubes: a forked trunk holding bevelled blocks of leaves. About 6.5 m tall, 5.5 m wide. Stylized and voxel-style worlds.";
            case TreeSpecies.PyramidTree: return "A stylized conifer of stacked square pyramids, each tier turned against the one below. About 7 m tall. Stylized forests, mountains, winter worlds.";
            case TreeSpecies.ColumnTree: return "A stylized poplar: a slim trunk under a bundle of upright hexagonal columns of leaves. About 9 m tall, 3 m wide. Stylized avenues, riverbanks, fields.";
            case TreeSpecies.CloudTree: return "A stylized cloud tree: a twisting trunk and branches holding flat, bevelled octagonal pads of leaves in layers. About 5 m tall, 5.5 m wide. Gardens, temples, cliffs.";
            case TreeSpecies.CrystalTree: return "A fantasy crystal tree: a twisted trunk whose branches end in clusters of pointed hexagonal crystals (amethyst or aquamarine). About 5.5 m tall. Caves, magic glades, alien worlds.";
            case TreeSpecies.AppleTree: return "An apple tree: a short grey trunk, scaffold limbs and a broad, rounded crown whose outer branches bow under the apples. About 4.5 m tall, 5 m wide. Orchards, farms, meadows, villages.";
            case TreeSpecies.PearTree: return "A pear tree: a straight trunk running up through a tall, narrow crown of branches swept upwards. About 6 m tall, 3.5 m wide. Orchards, farms, gardens.";
            case TreeSpecies.CherryTree: return "A cherry tree: glossy reddish bark banded with dark lenticels, long limbs spreading into a wide crown, pink in bloom. About 5.5 m tall, 6 m wide. Orchards, parks, temples, hills.";
            case TreeSpecies.PlumTree: return "A plum tree: a dark, crooked trunk and many limbs in a rounded, slightly ragged crown, white in bloom. About 4.8 m tall. Orchards, hedgerows, farms.";
            case TreeSpecies.PeachTree: return "A peach tree: a low, open vase of reddish limbs with long clusters of narrow leaves, deep pink in bloom. About 3.8 m tall, 5 m wide. Warm orchards, gardens.";
            case TreeSpecies.OrangeTree: return "An orange tree: an evergreen dome of dark, glossy leaves reaching almost to the ground, oranges all round its outside. About 4.2 m tall. Warm orchards, courtyards, coasts.";
            case TreeSpecies.LemonTree: return "A lemon tree: a smaller, looser evergreen crown of lighter leaves with shoots poking out, lemons all over. About 3.6 m tall. Warm gardens, terraces, coasts.";
            case TreeSpecies.CoconutPalm: return "A coconut palm: a tall curved, ringed trunk and arching fronds over bunches of coconuts that ripen and fall. About 8.5 m tall. Tropical beaches, islands, coasts.";
            case TreeSpecies.BlueberryBush: return "A blueberry bush: many thin reddish stems in a round, open bush of small blue-green leaves, crimson in autumn. About 1.1 m tall. Heaths, bogs, pine and birch woods, gardens.";
            case TreeSpecies.RaspberryBush: return "A raspberry bush: a thicket of upright canes, leafy along their tops, arching a little outwards. About 1.6 m tall. Woodland edges, clearings, gardens.";
            case TreeSpecies.BlackberryBush: return "A blackberry bramble: long purple canes arching up, out and back down towards the ground under dark leaves. About 1.2 m tall, 2.5 m wide. Hedgerows, woodland edges, wasteland.";
            case TreeSpecies.RedcurrantBush: return "A redcurrant bush: an upright vase of grey-brown stems with bright green clusters and strings of currants underneath. About 1.3 m tall. Gardens, cool woods, riverbanks.";
            case TreeSpecies.Chamomile: return "Chamomile: a soft mound of feathery leaves under a dome of slender, branching stems, with small white daisy heads to pick. About 0.3 m tall. Meadows, field edges, herb gardens.";
            case TreeSpecies.Lavender: return "Lavender: a dome of silver-green needle leaves on a woody base, fanning out stems of violet spikes to pick. About 0.4 m tall, 0.5 m wide. Dry hills, gardens, terraces.";
            case TreeSpecies.Mint: return "Mint: a lush, spreading clump of stems with pairs of broad, bright leaves and leafy tips to pick, again and again. About 0.3 m tall. Damp ground, stream banks, gardens.";
            case TreeSpecies.Sage: return "Sage: a low, soft mound of silver-green leaves in pairs, with leafy shoots to pick and a few violet spikes. About 0.35 m tall. Dry hills, gardens.";
            case TreeSpecies.Rosemary: return "Rosemary: upright stems, woody below and thick with narrow leaves, with pale blue flowers and sprigs to pick. About 0.5 m tall. Dry coasts, hills, gardens.";
            case TreeSpecies.Basil: return "Basil: a compact, bushy herb of big, glossy, cupped leaves in pairs, with leafy tops to pick. About 0.35 m tall. Warm gardens, pots, kitchen yards.";
            case TreeSpecies.Mandrake: return "Fantasy mandrakes: two or three rosettes of broad, crinkled leaves flat on the ground, each round purple bells over a man-shaped root to pull. About 0.6 m across. Dark woods, graveyards, witches' gardens.";
            case TreeSpecies.Nightshade: return "Nightshade: a bushy herb of purple-tinged stems and big dark leaves, with purple star flowers and glossy black berries (poisonous). About 0.55 m tall. Hedges, ruins, woodland edges.";
            case TreeSpecies.Moonpetal: return "Fantasy moonpetal: a fountain of silvery-blue leaves with arching stalks of pale flowers that glow, and drops of light. About 0.4 m tall. Moonlit glades, magic gardens, caves.";
            case TreeSpecies.Emberroot: return "Fantasy emberroot: rings of flame-red leaves curling up round glowing coal hearts, over glowing roots to pull. About 0.12 m tall. Volcanic land, deserts, fire temples.";
            case TreeSpecies.Frostbloom: return "Fantasy frostbloom: a fountain of icy, pointed leaves round shards of ice, with arching stalks of crystalline flowers that glow faintly, through the winter. About 0.35 m tall. Snowfields, mountains, frozen caves.";
            case TreeSpecies.TwilightBloom: return "Fantasy twilight bloom: arching stems over dark, purple-green leaves, with glowing indigo trumpets. About 0.6 m tall. Magic glades, swamps at dusk, fairy gardens.";
            case TreeSpecies.Daisy: return "Daisies: a dome of white, yellow-hearted daisies to pick on short stalks over rosettes of spoon-shaped leaves. About 0.18 m tall. Lawns, meadows, roadsides.";
            case TreeSpecies.Poppy: return "Poppies: a clump of toothed leaves and arching, wiry stalks with red cups round a black heart, then seed pods. About 0.4 m tall. Fields, meadows, roadsides.";
            case TreeSpecies.Sunflower: return "Sunflowers: one to three tall, thick stalks with big heart-shaped leaves and huge yellow heads facing the same way, that ripen to seed. About 1.7 m tall. Fields, farms, gardens.";
            case TreeSpecies.Tulip: return "Tulips: a clump of tulips on leaning stalks over broad leaves, with cup-shaped flowers - red, yellow or pink. About 0.4 m tall. Gardens, parks, flower fields.";
            case TreeSpecies.Bluebell: return "Bluebells: a rosette of strap leaves and arching stalks hung with blue bells along one side. About 0.3 m tall. Woodland floors in spring, shady banks.";
            case TreeSpecies.Rose: return "A rose bush: a dome of arching thorny canes with leaves in threes and roses - red, pink or white - that turn to hips in autumn. About 0.6 m tall, 0.75 m wide. Gardens, hedgerows, castle courtyards.";
            case TreeSpecies.Lily: return "Lilies: tall stems clothed in narrow leaves, topped by large trumpet flowers facing out - white or orange. About 0.8 m tall. Gardens, meadows, temple grounds.";
            case TreeSpecies.Foxglove: return "Foxgloves: a rosette of large soft leaves and tall spikes of purple-pink bells (poisonous). About 0.9 m tall. Woodland clearings, heaths, cottage gardens.";
            case TreeSpecies.Dandelion: return "Dandelions: a rosette of toothed leaves and hollow, arching stalks with yellow heads that turn to seed clocks. About 0.2 m tall. Lawns, meadows, waste ground, everywhere.";
            case TreeSpecies.Fern: return "A fern: a rosette of arching fronds lined with leaflets; bronze in autumn. About 0.5 m tall, 1.6 m wide. Forest floors, shady banks, jungle, caves.";
            case TreeSpecies.GrassTuft: return "A tuft of grass: a dense clump of thin blades arching out, with a few seed heads; straw in autumn. About 0.5 m tall. Meadows, savanna, everywhere.";
            case TreeSpecies.Reeds: return "Reeds: a clump of tall strap leaves and stalks with brown cattail heads. About 1.8 m tall. Lake shores, river banks, marshes, swamps.";
            case TreeSpecies.WaterLily: return "A water lily: round, notched pads and white-pink flowers floating on the water (its pivot on the water's surface). About 1.3 m across. Ponds, lakes, slow rivers.";
            case TreeSpecies.FlyAgaric: return "Fly agarics: a group of red, white-spotted toadstools, one big and smaller ones round it, that come up after autumn rain (poisonous). About 0.13 m tall. Birch and pine woods.";
            case TreeSpecies.Porcini: return "Porcini: a group of fat, brown-capped boletes on bulbous stems that come up after rain. About 0.1 m tall. Pine, oak and beech woods.";
            case TreeSpecies.Chanterelle: return "Chanterelles: tight clusters of golden funnels with wavy rims that come up after summer rain. About 0.06 m tall. Mossy woods.";
            case TreeSpecies.Morel: return "Morels: a group of honeycombed cones on pale stems that come up in spring. About 0.1 m tall. Woodland edges, old orchards, burnt ground.";
            case TreeSpecies.Puffball: return "Puffballs: a huddle of round white puffballs that turn brown and split open when old. About 0.07 m tall. Meadows, pastures, lawns.";
            case TreeSpecies.ShaggyInkCap: return "Shaggy ink caps: a clump of tall, white, shaggy bells that melt into black ink as they age. About 0.17 m tall. Grass verges, lawns, roadsides.";
            case TreeSpecies.Parasol: return "Parasols: two or three tall, slender stems that open into wide, scaly caps. About 0.22 m tall. Meadows, woodland clearings.";
            case TreeSpecies.Glowcap: return "Fantasy glowcaps: tufts of slender glowing blue bells, each tuft from one spot. About 0.08 m tall. Caves, dark forests, swamps at night.";
            case TreeSpecies.Carrot: return "Carrots: a row of feathery tops over orange roots to pull, and nothing else: the row is all produce. About 0.2 m tall, 1 m long. Farms, gardens, village plots.";
            case TreeSpecies.Potato: return "A potato plant: a low, bushy mound of leafy stems with white or purple flowers, and potatoes peeking out of the ground round its foot. About 0.4 m tall. Farms, gardens.";
            case TreeSpecies.Tomato: return "A tomato plant: a leafy stem tied to a cane, big jagged leaves, yellow flowers and trusses of tomatoes. About 1.3 m tall. Warm gardens, greenhouses, farms.";
            case TreeSpecies.Cabbage: return "Cabbages: two or three tight round heads in a row, wrapped in big blue-green outer leaves, to cut. About 0.2 m tall. Farms, gardens.";
            case TreeSpecies.Lettuce: return "Lettuces: three or four loose, frilly light-green heads in a row, to cut. About 0.1 m tall. Gardens, farms.";
            case TreeSpecies.Pumpkin: return "A pumpkin patch: vines snaking over the ground with big round leaves on stalks, curly tendrils, yellow flowers and ribbed pumpkins beside them. About 0.4 m tall, 2 m wide. Farms, gardens.";
            case TreeSpecies.Corn: return "Corn: a few tall stalks with long arching leaves, tassels on top and cobs in green husks. About 2.3 m tall. Fields, farms.";
            case TreeSpecies.Wheat: return "Wheat: a patch of stalks with thin leaves and ears that turn golden. About 1 m tall. Fields, farms, field edges.";
            case TreeSpecies.Bean: return "Climbing beans: two vines twining up a pole, leafy with leaves of three leaflets, white flowers and hanging pods. About 1.9 m tall. Gardens, farms.";
            case TreeSpecies.Onion: return "Onions: a row of bulbs half out of the ground under tubular blue-green leaves, all produce. About 0.25 m tall, 0.9 m long. Farms, gardens.";
            case TreeSpecies.Beetroot: return "Beetroot: a row of red-veined leaves on red stems over round red roots, all produce. About 0.15 m tall, 0.9 m long. Farms, gardens.";
            case TreeSpecies.Pepper: return "A pepper plant: a bushy plant of glossy leaves on a short stem, white flowers and bell peppers - red or yellow. About 0.65 m tall. Warm gardens, greenhouses.";
            case TreeSpecies.Strawberry: return "Strawberries: low clumps of toothed leaves in threes, white flowers, runners and berries near the ground. About 0.15 m tall. Gardens, woodland edges.";
            case TreeSpecies.MoonfruitTree: return "A fantasy moonfruit tree: a slender silver trunk under weeping silvery-blue leaves, with pale fruit that glows. About 5 m tall. Moonlit glades, elven gardens, magic forests.";
            case TreeSpecies.EmberfruitTree: return "A fantasy emberfruit tree: a charred trunk with glowing cracks under flame-red leaves, with glowing ember-shaped fruit. About 4 m tall. Volcanic land, deserts, fire temples.";
            case TreeSpecies.StarfruitTree: return "A fantasy starfruit tree: a smooth trunk under layered teal clusters, lilac in bloom, with golden star-shaped fruit. About 5.3 m tall. Magic orchards, sky islands, coasts.";
            case TreeSpecies.GemfruitTree: return "A fantasy gemfruit tree: a twisted dark trunk under deep green clusters, with faceted gem fruit that glows - amethyst, ruby or emerald. About 3.9 m tall. Caves, dwarven gardens, magic glades.";
            case TreeSpecies.FrostberryBush: return "A fantasy frostberry bush: a round bush of icy pale-blue leaves with clusters of frosted, glowing blue berries that ripen in winter. About 1.2 m tall. Snowfields, tundra, mountains.";
            case TreeSpecies.GlowberryBush: return "A fantasy glowberry bush: dark purple-green leaves with clusters of glowing cyan berries. About 1.1 m tall. Dark forests, caves, swamps.";
            case TreeSpecies.FlyAgaricSingle: return "A single fly agaric: one red, white-spotted toadstool (poisonous). About 0.13 m tall. Birch and pine woods.";
            case TreeSpecies.PorciniSingle: return "A single porcini: one fat, brown-capped bolete on a bulbous stem. About 0.1 m tall. Pine, oak and beech woods.";
            case TreeSpecies.ChanterelleSingle: return "A single chanterelle: one golden funnel with a wavy rim. About 0.06 m tall. Mossy woods.";
            case TreeSpecies.MorelSingle: return "A single morel: one honeycombed cone on a pale stem. About 0.1 m tall. Woodland edges, old orchards, burnt ground.";
            case TreeSpecies.PuffballSingle: return "A single puffball: one round white puffball that turns brown and splits open when old. About 0.07 m tall. Meadows, pastures, lawns.";
            case TreeSpecies.ShaggyInkCapSingle: return "A single shaggy ink cap: one tall, white, shaggy bell that melts into black ink as it ages. About 0.17 m tall. Grass verges, lawns, roadsides.";
            case TreeSpecies.ParasolSingle: return "A single parasol: one tall, slender stem under a wide, scaly cap. About 0.22 m tall. Meadows, woodland clearings.";
            case TreeSpecies.GlowcapSingle: return "A single fantasy glowcap: two or three glowing blue bells from one foot. About 0.08 m tall. Caves, dark forests, swamps at night.";
            default: return species.ToString();
        }
    }

    /// <summary>What a foliage changes.</summary>
    public static string Description(TreeFoliage foliage)
    {
        switch (foliage)
        {
            case TreeFoliage.Autumn: return "Orange, red and yellow leaves (birches and willows yellow, maples red; palms and acacias dry out).";
            case TreeFoliage.Snowy: return "Snow on every upward-facing leaf and branch that sees the sky.";
            case TreeFoliage.Blossom: return "Pink and white blossom (acacias flower yellow, cacti pink).";
            case TreeFoliage.Glowing: return "Fantasy colours that give off light: glowing mushroom caps, gills and spots, glowing crystals, a world tree's glowing leaves and fruit.";
            case TreeFoliage.Bare: return "No leaves: the bare branches and twigs of a tree that has shed them (fruit trees and berry bushes).";
            case TreeFoliage.Winter: return "Bare branches with snow on every upward-facing branch and twig that sees the sky (fruit trees and berry bushes).";
            default: return "Summer green (dead trees, stumps, logs and mushrooms: their usual look).";
        }
    }
}
