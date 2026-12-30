using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    public enum MainPathFilter : byte
    {
        Any,
        OnlyMainPath,
        OnlyOffMainPath,
    }

    /// <summary>What players can take from a prop.</summary>
    public enum PropTake : byte
    {
        [Tooltip("What lies on it: the built-in models know their mugs, bottles and herbs, and a prefab has a Loose Things component if anything can be taken from it.")]
        WhatLiesOnIt,
        [Tooltip("Nothing: it is decoration.")]
        Nothing,
        [Tooltip("The prop itself, as one of the items below.")]
        TheWholeProp,
    }

    /// <summary>What players get out of a prop, for one that is taken as a whole: a lute, a herb, a prefab of one's own.</summary>
    [Serializable]
    public class PropTaking
    {
        [Tooltip("What players can take from it: What Lies On It (the built-in models know their mugs, bottles and herbs; a prefab has a Loose Things component for that), Nothing, or The Whole Prop as one of the items below.")]
        public PropTake take = PropTake.WhatLiesOnIt;
        [Tooltip("The Whole Prop: what one gets - one of these, by chance (the same for every player).")]
        public List<Find> finds = new List<Find>();
        [Tooltip("The Whole Prop: how many.")]
        public IntRange count = new IntRange(1, 1);
        [Tooltip("The Whole Prop: it stays where it is afterwards (a bush whose berries were picked). Off = it is gone.")]
        public bool stays;
        [Tooltip("The Whole Prop: it grows there. The prompt says Gather, and it can come back (Loose Things > Grows Back Minutes).")]
        public bool grows;
    }

    /// <summary>One kind of interactable, point of interest, hazard, decoration or light.</summary>
    [Serializable]
    public class PropEntry
    {
        [Tooltip("Label (reports, spawned object names).")]
        public string name = "Prop";
        [Tooltip("What it is for other systems (Interactable, Point Of Interest, Hazard, Decoration, Light) - reported through DungeonInstance and DungeonSpawned.")]
        public PlacementKind kind = PlacementKind.Decoration;
        [Tooltip("The prop prefab. Empty = the Placeholder primitive. Built rooms are furnished by its real size (measured from its meshes): its pivot belongs at the middle of its base, its front facing +Z.")]
        public GameObject prefab;
        [Tooltip("OPTIONAL. More versions of the prefab (about the same size), so not every barrel is the same one. Each placed prop gets one of them or the prefab, the same on the server and every client.")]
        public List<GameObject> variants = new List<GameObject>();
        [Tooltip("Built-in stand-in used when Prefab is empty (torch, brazier, crystal, barrel, crate, altar, trap...).")]
        public DungeonPrimitive placeholder = DungeonPrimitive.Barrel;
        [Tooltip("With a Prefab: give it the mechanics of its Placeholder when it has none of its own (a Spike Trap prefab gets a " +
                 "DungeonHazard with a trigger fitted to it, a Blade Trap prefab a DungeonBladeTrap, a Dart Trap a DungeonDartTrap, a " +
                 "Barrel / Crate a DungeonBreakable, a Chest a DungeonChest, a Fountain a rest point...). Components already on the prefab are kept.")]
        public bool addMechanics = true;
        [Tooltip("Traps: damage, element, rhythm and who they hurt, for prefabs and placeholders alike (off = the trap's own values).")]
        public TrapSettings trap = new TrapSettings();
        [Tooltip("Breakables and chests (barrels, crates, urns): what they drop (an Item Drop Table). Empty = the Item Drop Manager's defaults.")]
        public ItemDropTable dropTable;
        [Tooltip("What players can take from it, or whether they can take it as a whole.")]
        public PropTaking taking = new PropTaking();
        [Tooltip("Where in an area it goes: Anywhere, Wall Adjacent (against a wall), Center, Corner, Corridor, Doorway, Dead End, Chokepoint, Transition (where zone styles meet), Back Wall (the middle of the wall you face when you come in), Off Path (away from the route through the floor), Rows (both sides of an aisle: sarcophagi, pews), Beside Tables (chairs, benches), Flanking (a pair beside the throne, altar... or the middle of the back wall), Corridor Wall (along the walls of corridors, one every Spacing cells: torches, shields, barrels), Niche (the niches of corridors), On Furniture (on the tables, sideboards and plinths of the room: candlesticks, plates, books) or Around (round each thing another entry placed, facing it: bedrolls round a campfire).")]
        public PropPlacement placement = PropPlacement.WallAdjacent;
        [Tooltip("With Around: what it goes round - the name of another entry, or of a built-in prop (Campfire, Bed, Sarcophagus); empty = the room's centrepiece (its altar, its throne...). With On Furniture: only on this furniture (Table, Sideboard, StonePlinth...); empty = on anything with a free top. Several names: separate them with commas. The numbers count for each of those things.")]
        public string around = "";
        [Tooltip("Furniture that small things may stand on (placement On Furniture): how high its free top is above its pivot (meters). 0 = nothing stands on it. (The built-in tables, sideboards and plinths know theirs; the prop table's inspector can measure a prefab's.)")]
        [Min(0f)] public float topHeight;
        [Tooltip("How several of them are arranged in a built room. Auto = what suits the Placeholder: shelves, racks and beds in a row, torches and banners evenly round the room, crates and barrels heaped in a corner, vines and mushrooms scattered. (Caves always scatter.)")]
        public PropPattern pattern = PropPattern.Auto;
        [Tooltip("Only in areas with these roles (empty = any).")]
        public List<AreaRole> roles = new List<AreaRole>();
        [Tooltip("Only in areas with this tag (empty = any): what an ordinary room is used for (Storeroom, Guardroom, Quarters, Dining, Study, Chapel, Burial, Workshop, Collapsed) or a part of a floor style (Street, Plaza, Ruin, Den, Hive, Brood, Platform, Island, Gallery). Several tags: separate them with commas, e.g. Study, Quarters. - means rooms without a tag (plain halls).")]
        public string areaTag = "";
        [Tooltip("With Roles and a tag: is one of the two enough (a library OR a room with the tag Study), or must an area have both?")]
        public bool roleOrTag;
        [Tooltip("Only in these kinds of dungeon (see the profile's Kind). Nothing ticked = in all of them.")]
        public DungeonTypeMask types = DungeonTypeMask.Any;
        [Tooltip("Only on floors laid out like this: Undercity = the streets of a city, Hive = a honeycomb of cells... Nothing ticked = on every floor.")]
        public FloorStyleMask layouts = FloorStyleMask.Any;
        [Tooltip("Placed last: in the room that is left when mobs, chests, keys, traps and all the other props have their places, and counted against the profile's Population > More For Theme Props instead of Max Placements Per Floor. For everything that only makes a place look lived in (all the built-in Theme Props have it on).")]
        public bool placeLast;
        [Tooltip("Zone styles it may appear in.")]
        public ZoneMask styles = ZoneMask.All;
        [Tooltip("Only on the entrance-to-exit route, only off it, or anywhere.")]
        public MainPathFilter mainPath = MainPathFilter.Any;
        [Tooltip("Only on floors with these modifiers (Normal = floors without one). Nothing ticked = every floor.")]
        public FloorModifierMask modifiers = FloorModifierMask.Any;
        [Tooltip("Chance per area to place any.")]
        [Range(0f, 1f)] public float chance = 1f;
        [Tooltip("How many per area (before the density term).")]
        public IntRange perArea = new IntRange(0, 1);
        [Tooltip("Extra count per 100 walkable cells of the area.")]
        [Min(0f)] public float perHundredCells;
        [Tooltip("Minimum distance to others of the same entry (cells).")]
        [Min(0f)] public float spacing = 3f;
        [Tooltip("Minimum distance to mobs (cells), 0 = no rule.")]
        [Min(0f)] public float awayFromMobs;
        [Tooltip("Where along the entrance-to-exit progression (0..1) it may appear.")]
        public FloatRange progress = new FloatRange(0f, 1f);
        [Tooltip("First floor it may appear on (0 = top floor).")]
        public int minFloor;
        [Tooltip("Last floor it may appear on (-1 = no limit).")]
        public int maxFloor = -1;
        [Tooltip("Lift above the floor (meters) - e.g. torches on walls.")]
        public float heightOffset;
        [Tooltip("Random uniform scale range.")]
        public FloatRange scale = new FloatRange(1f, 1f);
        [Tooltip("Primitive lights: colour and range (prefabs bring their own).")]
        public Color lightColor = new Color(1f, 0.62f, 0.3f);
        [Tooltip("Primitive lights: range (meters, 0 = no light).")]
        [Min(0f)] public float lightRange = 9f;
    }

    /// <summary>Interactables, points of interest, hazards, decorations and lights (see <see cref="PopulationSettings.props"/>).</summary>
    [CreateAssetMenu(menuName = "SimpleMovements/Dungeon/Prop Table", fileName = "DungeonProps")]
    public class DungeonPropTable : ScriptableObject
    {
        // Edited: generations kept for its profiles (Build > Keep Generated) are not reused.
        private void OnValidate() => DungeonProfile.MarkEdited();

        [Tooltip("The props. Create Default Setup fills a table with the built-in set to start from.")]
        public List<PropEntry> entries = new List<PropEntry>();
    }
}
