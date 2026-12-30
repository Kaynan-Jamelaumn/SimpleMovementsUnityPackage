using System;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>What a grid cell is. Walls are solid cells: two rooms are always separated by at least one of them.</summary>
    public enum CellType : byte
    {
        /// <summary>Rock / wall.</summary>
        Solid = 0,
        /// <summary>Walkable floor (rooms, halls, caverns, corridors, tunnels, landings).</summary>
        Floor = 1,
        /// <summary>Walkable doorway between a room and a corridor (gets a door frame).</summary>
        Door = 2,
        /// <summary>Part of a vertical link (stair well or drop shaft): built by the link builder, not walkable at floor level.</summary>
        Link = 3,
    }

    /// <summary>Extra information per cell.</summary>
    [Flags]
    public enum CellFlags : uint
    {
        None = 0,
        /// <summary>Natural surface: irregular walls, uneven floor, organic meshing.</summary>
        Organic = 1 << 0,
        /// <summary>Must never be carved (outside the floor footprint, around shafts).</summary>
        Reserved = 1 << 1,
        /// <summary>Open to the floor above (under a drop shaft): no ceiling is built.</summary>
        NoCeiling = 1 << 2,
        /// <summary>Carved by a connection (corridor, tunnel, breach).</summary>
        Corridor = 1 << 3,
        /// <summary>Geometry comes from a room prefab: the mesher leaves it alone.</summary>
        Prefab = 1 << 4,
        /// <summary>A secret door.</summary>
        Secret = 1 << 5,
        /// <summary>A narrow point on the way between areas.</summary>
        Chokepoint = 1 << 6,
        /// <summary>On the shortest walk from this floor's arrival to its departure.</summary>
        MainPath = 1 << 7,
        /// <summary>In front of a stair well or drop shaft.</summary>
        Landing = 1 << 8,
        /// <summary>A solid pillar inside a room.</summary>
        Pillar = 1 << 9,
        /// <summary>Where built structure breaks into natural rock (rubble decoration goes here).</summary>
        Rubble = 1 << 10,
        /// <summary>Taken by a placement (portal, spawn, loot...).</summary>
        Occupied = 1 << 11,
        /// <summary>A drop shaft's opening on the upper floor: no floor, but the room's ceiling still covers it.</summary>
        Pit = 1 << 12,
        /// <summary>A gate, locked door or shortcut door stands here (kept free of props and mobs).</summary>
        Locked = 1 << 13,
        /// <summary>
        /// Open air over a drop into darkness (islands over a chasm, the astral void). On a solid cell: the chasm itself -
        /// no floor, cliffs down to its bottom, the ceiling still above. On a walkable cell: a bridge across it.
        /// </summary>
        Chasm = 1 << 14,
        /// <summary>Part of a building in an open cavern (undercity): its walls stop at a roof, open air above.</summary>
        Roofed = 1 << 15,
        /// <summary>Under the open cavern sky (undercity streets and plazas): rock ceiling, no doors.</summary>
        Outdoor = 1 << 16,
        /// <summary>A climbing shaft between floors (vines down a giant root): like a drop's pit, but climbable both ways.</summary>
        Climb = 1 << 17,
        /// <summary>
        /// A natural rock formation stands on this cell (a stalagmite, a column, a boulder, a crystal cluster): it blocks the
        /// way, so nothing else is placed here. Decided by a custom stage (caves); its shape is built from the floor's build
        /// seed, the same on the server and every client.
        /// </summary>
        Formation = 1 << 18,
        /// <summary>A niche in a corridor's wall, one cell deep (statues, urns, lights stand in it).</summary>
        Niche = 1 << 19,
    }

    public enum AreaKind : byte
    {
        Room,
        Hall,
        Cavern,
        Landing,
        Corridor,
    }

    /// <summary>
    /// What an area is for. Built-in roles cover the common cases; <see cref="Custom"/> plus
    /// <see cref="Area.Tag"/> covers game-specific ones (library, armory, prison...).
    /// </summary>
    public enum AreaRole : byte
    {
        None,
        Entrance,
        Exit,
        /// <summary>Arrival from the floor above.</summary>
        StairsUp,
        /// <summary>Departure to the floor below.</summary>
        StairsDown,
        /// <summary>Holds a pit dropping to the floor below (one way).</summary>
        DropSource,
        /// <summary>Where a drop from the floor above lands.</summary>
        DropLanding,
        Boss,
        Treasure,
        Rest,
        Arena,
        Shrine,
        Secret,
        Custom,
        // ---- Added later (append only: roles are saved as numbers) ----
        /// <summary>A guardian room: an elite mob (bigger, higher tier) and its guards; the doors lock until they fall.</summary>
        MiniBoss,
        /// <summary>A locked treasure room: its key lies elsewhere on the same floor.</summary>
        Vault,
        /// <summary>A trap gauntlet: spikes, fire jets, blades and darts, with a reward at the far end.</summary>
        TrapRoom,
        /// <summary>Pressure plates: step on them in the order they light up to reveal the reward.</summary>
        Puzzle,
        /// <summary>Looks empty: the doors lock behind the players and mobs appear in waves.</summary>
        Ambush,
        Library,
        Armory,
        Prison,
        /// <summary>Sarcophagi and candles; sometimes the dead rise when the players come in.</summary>
        Crypt,
        Laboratory,
        Garden,
        /// <summary>A throne hall guarded by an elite, like a guardian room.</summary>
        Throne,
        /// <summary>A nest that keeps spawning mobs until it is destroyed.</summary>
        Nest,
        /// <summary>Cursed and blood altars: trade health or take a curse for a reward.</summary>
        Gambling,
        /// <summary>A kitchen / mess hall: long tables, stoves, food that heals a little.</summary>
        Kitchen,
        /// <summary>A gallery of paintings; one of them is a way into a hidden pocket room.</summary>
        Gallery,
        /// <summary>Barracks: rows of beds and sleeping soldiers you can sneak past.</summary>
        Barracks,
        /// <summary>A pit fight: spectators, gates the waves come through, and a champion.</summary>
        Colosseum,
        /// <summary>A greenhouse / herbarium: rare herbs and poisonous plants.</summary>
        Greenhouse,
        /// <summary>A wine cellar: barrels to break and a hidden lever that opens a secret room.</summary>
        WineCellar,
        /// <summary>A map room: its carved table reveals the floor's map.</summary>
        MapRoom,
        /// <summary>A room that fills with poison gas every few seconds (a valve shuts it off).</summary>
        GasChamber,
    }

    /// <summary>How an area was made.</summary>
    public enum ZoneStyle : byte
    {
        Built,
        Cavern,
        Ruins,
    }

    [Flags]
    public enum ZoneMask : byte
    {
        None = 0,
        Built = 1,
        Cavern = 2,
        Ruins = 4,
        All = Built | Cavern | Ruins,
    }

    public enum ConnectionKind : byte
    {
        /// <summary>Rooms one wall apart: a door straight through it.</summary>
        Door,
        /// <summary>A constructed corridor with doors at its ends.</summary>
        Corridor,
        /// <summary>A winding natural tunnel.</summary>
        Tunnel,
        /// <summary>Two caverns already open to each other (nothing to carve).</summary>
        Opening,
        /// <summary>A rough passage between built and natural areas.</summary>
        Breach,
        /// <summary>A corridor behind a secret door.</summary>
        Secret,
        // ---- Added later (append only) ----
        /// <summary>A walkway carved across a chasm (no doors at its ends).</summary>
        Bridge,
        /// <summary>A pair of teleport pads (or a magic painting): nothing is carved, the pads join the two areas.</summary>
        Portal,
        /// <summary>A moving platform carrying players across a chasm along its track (nothing is carved).</summary>
        Platform,
    }

    public enum LinkKind : byte
    {
        /// <summary>Two-way stair well.</summary>
        Stairs,
        /// <summary>One-way pit to the floor below.</summary>
        Drop,
        // ---- Added later (append only) ----
        /// <summary>A spiral staircase in a round shaft; consecutive spirals share the shaft (a tower's stair core).</summary>
        Spiral,
        /// <summary>A shaft with vines (down a giant root): climbed in both directions.</summary>
        Climb,
    }

    /// <summary>The generation strategy of a floor.</summary>
    public enum FloorStyle : byte
    {
        /// <summary>Rooms of varied size and shape scattered with spacing, joined by corridors.</summary>
        Rooms,
        /// <summary>Binary space partition: orderly, fortress-like rooms.</summary>
        Bsp,
        /// <summary>Natural caves (noise + cellular automata), chambers and tunnels.</summary>
        Caverns,
        /// <summary>Zones of built rooms, caverns and ruins stitched together.</summary>
        Hybrid,
        /// <summary>The original grid maze (optionally with the old RoomBehaviour prefabs), with corridors and loops.</summary>
        GridMaze,
        /// <summary>A fortress around a central keep: rings of rooms, gates into the keep, corner towers.</summary>
        Citadel,
        /// <summary>A lattice of ossuary chambers joined by long galleries lined with burial niches.</summary>
        Catacombs,
        /// <summary>A small round floor around a spiral stair core: a ring hall and chambers (tower dungeons stack them).</summary>
        Tower,
        /// <summary>A city in a huge cavern: streets and plazas under an open rock sky, buildings you can enter.</summary>
        Undercity,
        /// <summary>An organic hive: round cells packed like a honeycomb, joined by fleshy tunnels.</summary>
        Hive,
        /// <summary>Islands over a chasm: rock platforms joined by bridges and moving platforms; fall and you drop.</summary>
        Islands,
        /// <summary>A dragon's den: one huge cavern with a hoard, side tunnels and side caves.</summary>
        Den,
        /// <summary>The astral void: floating platforms joined by portals, moving platforms and a few bridges; gravity flips.</summary>
        Astral,
    }

    /// <summary>Grid directions. +y in the grid is +z (north) in the world.</summary>
    public enum Dir4 : byte
    {
        North = 0,
        East = 1,
        South = 2,
        West = 3,
    }

    /// <summary>Where on the walls a <see cref="DungeonTheme.WallFeature"/> goes.</summary>
    public enum WallSpot : byte
    {
        /// <summary>In the middle of each bay of a room's walls, above the furniture (one kind in the whole room).</summary>
        Bays = 0,
        /// <summary>On the wall above a doorway, on both sides of it.</summary>
        OverDoors = 1,
        /// <summary>High up in the middle of an end wall, where a vault leaves room for it. The pivot is its middle; it grows as far as it fits.</summary>
        Gables = 2,
        /// <summary>Here and there on any wall: cracks, stains, moss. (Flat things: furniture may stand in front of them.)</summary>
        Anywhere = 3,
    }

    /// <summary>When the walls are dressed with the built-in architecture of the kind of dungeon.</summary>
    public enum BuiltInWalls : byte
    {
        /// <summary>When the theme has no wall pieces of its own.</summary>
        [Tooltip("The dungeon's walls get the built-in pieces of its kind, unless its theme has any wall piece of its own: then they look exactly as the theme says.")]
        WhenTheThemeHasNone = 0,
        /// <summary>Wherever the theme leaves a place empty.</summary>
        [Tooltip("Built-in pieces also go beside the theme's own, in every place it leaves empty.")]
        InEveryGap = 1,
        /// <summary>Never: plain walls, or only the theme's own pieces.</summary>
        [Tooltip("Plain walls, or only the theme's own pieces.")]
        Never = 2,
    }

    public enum PlacementKind : byte
    {
        PlayerSpawn,
        EntrancePortal,
        ExitPortal,
        Mob,
        Boss,
        Loot,
        Interactable,
        PointOfInterest,
        Hazard,
        Decoration,
        Light,
        // ---- Added later (append only) ----
        /// <summary>A key that opens a Locked Door with the same Link id.</summary>
        Key,
        /// <summary>A door that opens for a player carrying the key with the same Link id (vaults).</summary>
        LockedDoor,
        /// <summary>A gate that closes while its room's encounter is fought (boss, arena, guardian, ambush rooms).</summary>
        Gate,
        /// <summary>A pressure plate of a puzzle room (Link = its place in the order).</summary>
        Switch,
        /// <summary>Runs a room's event: locking, waves, puzzles (no visible object).</summary>
        RoomController,
        /// <summary>A door that only opens from one side - a shortcut back once it is reached from the far side.</summary>
        Shortcut,
        /// <summary>A teleport pad or magic painting; pads with the same Link are a pair.</summary>
        Teleporter,
        /// <summary>A moving platform; Link = the Platform connection whose track it follows.</summary>
        MovingPlatform,
        /// <summary>A tripwire across a corridor; it fires the Arrow Launchers with the same Link.</summary>
        Tripwire,
        /// <summary>An arrow launcher in a corridor wall, fired by its tripwire (same Link).</summary>
        ArrowLauncher,
        /// <summary>A wall that rises and sinks as the floor reshuffles its routes (Link = its connection).</summary>
        ShiftingWall,
        /// <summary>A lever or valve: opens the secret door / shuts the gas (Link = the cell or area it works).</summary>
        Lever,
        /// <summary>A nest that spawns mobs until destroyed (Entry = the encounter it spawns).</summary>
        Nest,
        /// <summary>A room-wide effect run by the builder (Link = <see cref="AreaEffectKind"/>), e.g. poison gas.</summary>
        AreaEffect,
        /// <summary>
        /// Something to mine or gather (an ore seam, coal, stone, a crystal cluster, a cave's herbs), placed by a custom stage and built by
        /// that stage's build extension (see <see cref="IDungeonBuildExtension"/>). Entry, Link, Tier and Wave are the stage's own.
        /// </summary>
        Resource,
    }

    /// <summary>What an <see cref="PlacementKind.AreaEffect"/> placement does.</summary>
    public enum AreaEffectKind
    {
        PoisonGas = 0,
    }

    /// <summary>Special behaviour of a placed mob.</summary>
    public enum MobOrder : byte
    {
        None,
        /// <summary>Asleep until a player comes close, makes noise or hurts it (barracks).</summary>
        Sleep,
        /// <summary>Roams between rooms of its floor (roaming mini-bosses).</summary>
        Roam,
        /// <summary>The champion of a pit fight: the last wave, an elite.</summary>
        Champion,
    }

    public enum SizeClass : byte
    {
        Small,
        Medium,
        Large,
        Huge,
    }

    /// <summary>Where in the dungeon's structure a role goes.</summary>
    public enum RolePlacement : byte
    {
        Any,
        /// <summary>A dead end.</summary>
        Leaf,
        OnMainPath,
        OffMainPath,
        /// <summary>An area with three or more ways out.</summary>
        Hub,
        /// <summary>The last main-path area before the floor's exit / departure.</summary>
        EndOfMainPath,
    }

    public enum SizePreference : byte
    {
        Any,
        Small,
        Medium,
        Large,
    }

    /// <summary>Where inside an area a prop goes.</summary>
    public enum PropPlacement : byte
    {
        Anywhere,
        WallAdjacent,
        Center,
        Corner,
        Corridor,
        Doorway,
        DeadEnd,
        Chokepoint,
        /// <summary>Where built structure breaks into natural rock.</summary>
        Transition,
        /// <summary>Against the wall farthest from the room's ways in, facing the room (thrones, altars).</summary>
        BackWall,
        /// <summary>Anywhere off the walking route between the floor's way in and way out (hazards that shouldn't block it).</summary>
        OffPath,
        /// <summary>In rows on both sides of an aisle from the way in to the focal wall (sarcophagi, pews).</summary>
        Rows,
        /// <summary>Beside the room's tables, facing them (chairs, benches).</summary>
        BesideTables,
        /// <summary>In pairs on both sides of the room's centrepiece - its throne, altar... - or of the middle of the focal wall.</summary>
        Flanking,
        /// <summary>
        /// Along the walls of corridors and tunnels, one every Spacing cells, on alternating sides: torches and shields hang
        /// there, barrels and coffins stand there (what would make the passage narrow is left out).
        /// </summary>
        CorridorWall,
        /// <summary>In the niches of corridors (statues, urns, candles).</summary>
        Niche,
        /// <summary>On top of the room's tables, sideboards, plinths... (candlesticks, plates, books) - see <see cref="PropEntry.topHeight"/>.</summary>
        OnFurniture,
        /// <summary>Round each thing another entry placed, facing it (bedrolls round a campfire) - see <see cref="PropEntry.around"/>.</summary>
        Around,
    }

    /// <summary>How several of one prop are arranged in a built room.</summary>
    public enum PropPattern : byte
    {
        /// <summary>What suits the thing (by its Placeholder): shelves and beds in rows, torches and banners evenly spread, crates heaped in a corner, vines scattered.</summary>
        Auto,
        /// <summary>At random places.</summary>
        Scattered,
        /// <summary>Evenly round the room, the left side mirroring the right.</summary>
        Spread,
        /// <summary>Side by side along a wall, or half on each of two facing walls.</summary>
        Row,
        /// <summary>Close together in a corner.</summary>
        Heap,
    }

    /// <summary>Built-in stand-ins used when a table entry or theme slot has no prefab.</summary>
    public enum DungeonPrimitive : ushort
    {
        None,
        Chest,
        Barrel,
        Crate,
        Torch,
        Brazier,
        Crystal,
        Altar,
        Pillar,
        Rubble,
        SpikeTrap,
        Fountain,
        Bookshelf,
        Bones,
        Mushroom,
        PlaceholderMob,
        PlaceholderBoss,
        EntrancePortal,
        ExitPortal,
        // ---- Added later (append only) ----
        Sarcophagus,
        WeaponRack,
        ArmorStand,
        Cage,
        AlchemyTable,
        Cauldron,
        Throne,
        Banner,
        Statue,
        Table,
        Candles,
        Vines,
        PressurePlate,
        Key,
        Gate,
        LockedDoor,
        LavaPool,
        IceSpikes,
        SporeVent,
        DartTrap,
        FireTrap,
        BladeTrap,
        Pedestal,
        HerbPatch,
        Cobweb,
        LampPost,
        MarketStall,
        Cart,
        Well,
        Bed,
        LongTable,
        Bench,
        Stove,
        Pots,
        Painting,
        Planter,
        RareHerb,
        PoisonPlant,
        WineRack,
        WineBarrel,
        MapTable,
        BloodAltar,
        CursedAltar,
        Nest,
        Spectators,
        GoldPile,
        EggSac,
        Fungus,
        GiantRoot,
        Tripwire,
        LogTrap,
        GasVent,
        Lever,
        Teleporter,
        MovingPlatform,
        Railing,
        Stalactite,
        StarMote,
        DragonBones,
        Debris,
        Rug,
        Chandelier,
        Chair,
        StorageShelf,
        Sacks,
        Urn,
        Workbench,
        Hearth,
        BurialShelf,
        Carpet,
        /// <summary>A tapering pillar with glowing runes and a crystal floating above it.</summary>
        Obelisk,
        /// <summary>A standing stone with glowing runes.</summary>
        Runestone,
        /// <summary>A magic circle drawn on the floor in light; walked over.</summary>
        MagicCircle,
        /// <summary>A glowing orb above a stand.</summary>
        ArcaneOrb,
        /// <summary>An open book floating above a lectern.</summary>
        FloatingBook,
        /// <summary>Rocks lying in a cave.</summary>
        Boulder,
        /// <summary>Stalagmites grown from a cave's floor.</summary>
        Stalagmite,
        /// <summary>An angel with stone wings.</summary>
        AngelStatue,
        /// <summary>A veiled figure that weeps or holds out a light: burial places.</summary>
        MournerStatue,
        /// <summary>A lion or griffin sitting on a plinth.</summary>
        BeastStatue,
        /// <summary>The master of the labyrinth with his axe.</summary>
        MinotaurStatue,
        /// <summary>A stone fish leaping from the waves.</summary>
        FishStatue,
        /// <summary>A coiled serpent with glowing eyes.</summary>
        SerpentIdol,
        /// <summary>A statue the ivy has climbed.</summary>
        IvyStatue,
        /// <summary>A winged devil crouching on a bracket high on the wall.</summary>
        Gargoyle,
        /// <summary>A church organ; it stands against a wall.</summary>
        PipeOrgan,
        /// <summary>A pulpit with a few steps.</summary>
        Pulpit,
        /// <summary>A confessional with curtains.</summary>
        Confessional,
        /// <summary>A font with holy water.</summary>
        BaptismalFont,
        /// <summary>A candlestick as tall as a man.</summary>
        Candelabrum,
        /// <summary>A censer or a brass lamp on a long chain.</summary>
        HangingCenser,
        /// <summary>A coloured church window with light behind it.</summary>
        StainedGlass,
        /// <summary>Carved seats for the choir.</summary>
        ChoirStalls,
        /// <summary>A golden shrine on a stand.</summary>
        Reliquary,
        /// <summary>A kneeling desk with a real prayer book.</summary>
        Kneeler,
        /// <summary>A box for coins.</summary>
        OfferingBox,
        /// <summary>A cross or a sun on a tall staff.</summary>
        ProcessionalCross,
        /// <summary>A stand full of small burning candles.</summary>
        VotiveCandles,
        /// <summary>A wide woven picture on the wall.</summary>
        Tapestry,
        /// <summary>A bronze bell on its frame.</summary>
        ChurchBell,
        /// <summary>A wooden coffin: closed, or open with somebody in it.</summary>
        Coffin,
        /// <summary>A coffin or a stone coffin leaning against the wall.</summary>
        UprightCoffin,
        /// <summary>A gravestone.</summary>
        Headstone,
        /// <summary>A heap of skulls.</summary>
        SkullPile,
        /// <summary>A small light for the dead.</summary>
        GraveLantern,
        /// <summary>A grave with fresh earth.</summary>
        GraveMound,
        /// <summary>Somebody who was never let off the wall.</summary>
        ChainedSkeleton,
        /// <summary>A wreath of flowers.</summary>
        Wreath,
        /// <summary>A crossbow on wheels.</summary>
        Ballista,
        /// <summary>A shield with weapons behind it, on the wall.</summary>
        WallShield,
        /// <summary>Crossed weapons on the wall.</summary>
        WallWeapons,
        /// <summary>A rack with spears and halberds.</summary>
        SpearRack,
        /// <summary>A straw man to practise on.</summary>
        TrainingDummy,
        /// <summary>A straw target with arrows in it.</summary>
        ArcheryTarget,
        /// <summary>Beams with spikes, tables and sacks: a hasty defence.</summary>
        Barricade,
        /// <summary>A big drum on a stand.</summary>
        WarDrum,
        /// <summary>An anvil on a block of wood.</summary>
        Anvil,
        /// <summary>A barrel with swords and spears in it.</summary>
        WeaponBarrel,
        /// <summary>A turning grindstone.</summary>
        Grindstone,
        /// <summary>A flag on a pole that stands on the floor.</summary>
        Standard,
        /// <summary>A heap of balls for a catapult.</summary>
        StoneShot,
        /// <summary>A pillory.</summary>
        Stocks,
        /// <summary>Chains on the wall.</summary>
        WallShackles,
        /// <summary>An iron coffin with spikes.</summary>
        IronMaiden,
        /// <summary>A rack with rollers and ropes.</summary>
        TortureRack,
        /// <summary>Straw and a blanket on the floor.</summary>
        StrawBed,
        /// <summary>An iron ball and its chain.</summary>
        BallAndChain,
        /// <summary>A cage hanging from the ceiling, somebody still in it.</summary>
        HangingCage,
        /// <summary>A board with keys on hooks.</summary>
        KeyBoard,
        /// <summary>Sheets nailed to the wall: wanted, forbidden, for sale.</summary>
        Posters,
        /// <summary>A block with an axe in it.</summary>
        ChoppingBlock,
        /// <summary>A cluster of large glowing crystals.</summary>
        CrystalCluster,
        /// <summary>Roots that grew through the ceiling.</summary>
        HangingRoots,
        /// <summary>Glowing threads that hang from the ceiling.</summary>
        GlowWorms,
        /// <summary>A mine cart with ore, crystals or nothing in it.</summary>
        Minecart,
        /// <summary>A piece of rail on sleepers.</summary>
        RailTrack,
        /// <summary>A timber frame that holds up the rock.</summary>
        MineSupport,
        /// <summary>A heap of ore with a pickaxe.</summary>
        OrePile,
        /// <summary>A fire with a ring of stones.</summary>
        Campfire,
        /// <summary>A sleeping place on the ground.</summary>
        Bedroll,
        /// <summary>A small tent.</summary>
        Tent,
        /// <summary>Hunters and beasts painted on the rock.</summary>
        CaveDrawing,
        /// <summary>A puddle; walked through.</summary>
        Puddle,
        /// <summary>A tall mirror in a frame.</summary>
        StandingMirror,
        /// <summary>A sundial that has not seen the sun for long.</summary>
        Sundial,
        /// <summary>A lantern somebody left on the floor.</summary>
        Lantern,
        /// <summary>An adventurer's backpack and what fell out of it.</summary>
        LostPack,
        /// <summary>Somebody who came here before.</summary>
        LostAdventurer,
        /// <summary>What is left of a column.</summary>
        BrokenColumn,
        /// <summary>A column that fell over.</summary>
        FallenColumn,
        /// <summary>Shells, sand and starfish.</summary>
        SeaShells,
        /// <summary>Coral.</summary>
        CoralReef,
        /// <summary>Weed that stands as if the water were still there.</summary>
        Seaweed,
        /// <summary>A giant clam with a pearl.</summary>
        GiantClam,
        /// <summary>Tall jars, some broken.</summary>
        Amphorae,
        /// <summary>A ship's anchor.</summary>
        Anchor,
        /// <summary>A face on the wall that spits water into a basin.</summary>
        WallFountain,
        /// <summary>A small boat with oars.</summary>
        Rowboat,
        /// <summary>A net with floats on the wall.</summary>
        FishingNet,
        /// <summary>The bellows of a forge.</summary>
        Bellows,
        /// <summary>A trough of water to cool hot iron.</summary>
        QuenchTrough,
        /// <summary>Bars of metal in a stack.</summary>
        IngotStack,
        /// <summary>Coal, some of it glowing.</summary>
        CoalHeap,
        /// <summary>A crucible with molten metal.</summary>
        Crucible,
        /// <summary>Chains and hooks from the ceiling.</summary>
        HangingHooks,
        /// <summary>Hammers, tongs and saws on the wall.</summary>
        ToolRack,
        /// <summary>Black glass from a volcano.</summary>
        Obsidian,
        /// <summary>Gearwheels, whole and broken.</summary>
        Gears,
        /// <summary>A furnace with a chimney.</summary>
        Furnace,
        /// <summary>Icicles hanging from the ceiling.</summary>
        Icicles,
        /// <summary>Somebody in a block of ice.</summary>
        FrozenFigure,
        /// <summary>A drift of snow.</summary>
        SnowHeap,
        /// <summary>A sled with a load.</summary>
        Sled,
        /// <summary>Fish and hides hung up to dry.</summary>
        DryingRack,
        /// <summary>Blocks cut from the ice.</summary>
        IceBlocks,
        /// <summary>Ferns.</summary>
        Ferns,
        /// <summary>Flowers growing through the floor.</summary>
        WildFlowers,
        /// <summary>Vines hanging from the ceiling.</summary>
        VineCurtain,
        /// <summary>A mossy trunk with mushrooms.</summary>
        FallenLog,
        /// <summary>A tree stump.</summary>
        TreeStump,
        /// <summary>Tufts of grass.</summary>
        TallGrass,
        /// <summary>A small tree that found some light.</summary>
        YoungTree,
        /// <summary>A bush.</summary>
        Bush,
        /// <summary>A telescope on a stand.</summary>
        Telescope,
        /// <summary>The planets on brass arms.</summary>
        Orrery,
        /// <summary>A globe, or the rings of heaven.</summary>
        Globe,
        /// <summary>A perch with an owl.</summary>
        OwlPerch,
        /// <summary>A travelling trunk.</summary>
        Trunk,
        /// <summary>A chart of the stars on the wall.</summary>
        StarChart,
        /// <summary>A rack with real scrolls.</summary>
        ScrollRack,
        /// <summary>A shelf with bottles that glow.</summary>
        PotionShelf,
        /// <summary>A writing desk with an open book.</summary>
        Desk,
        /// <summary>A crystal ball on a small table.</summary>
        CrystalBall,
        /// <summary>A signpost.</summary>
        Signpost,
        /// <summary>Washing on a line.</summary>
        LaundryLine,
        /// <summary>A board with notices.</summary>
        NoticeBoard,
        /// <summary>A handcart.</summary>
        Handcart,
        /// <summary>An iron water pump.</summary>
        WaterPump,
        /// <summary>A trough for animals.</summary>
        Trough,
        /// <summary>Open crates with fruit, fish and vegetables.</summary>
        FruitCrates,
        /// <summary>A grate over a drain.</summary>
        DrainGrate,
        /// <summary>Rolls of cloth.</summary>
        ClothBales,
        /// <summary>A stool.</summary>
        Stool,
        /// <summary>A pod that swells with glowing spores.</summary>
        SporePod,
        /// <summary>Fungus growing on the wall.</summary>
        ShelfFungus,
        /// <summary>Something alive that hangs from the ceiling.</summary>
        Tendrils,
        /// <summary>Somebody wrapped up for later.</summary>
        Cocoon,
        /// <summary>A pool of glowing slime.</summary>
        SlimePool,
        /// <summary>Soft things that breathe.</summary>
        Polyps,
        /// <summary>A wall of cells with something in them.</summary>
        Honeycomb,
        /// <summary>Posts with ropes along a drop.</summary>
        RopePost,
        /// <summary>Chimes that ring in the wind.</summary>
        WindChimes,
        /// <summary>Small flags on a line.</summary>
        PrayerFlags,
        /// <summary>Stones piled up by travellers.</summary>
        Cairn,
        /// <summary>A tall stone nobody remembers putting there.</summary>
        Menhir,
        /// <summary>A tree bent by the wind.</summary>
        WindTree,
        /// <summary>Armour a dragon breathed on.</summary>
        MeltedArmor,
        /// <summary>Burnt ground.</summary>
        ScorchMarks,
        /// <summary>The marks of claws on the wall.</summary>
        ClawMarks,
        /// <summary>Large eggs in a nest of ash.</summary>
        DragonEggs,
        /// <summary>The skull of an older dragon.</summary>
        DragonSkull,
        /// <summary>Ash and embers.</summary>
        AshHeap,
        /// <summary>Gold with chests, crowns and swords in it.</summary>
        TreasureHeap,
        /// <summary>Rocks that forgot to fall.</summary>
        FloatingRocks,
        /// <summary>A crystal that floats and turns light into stars.</summary>
        StarCrystal,
        /// <summary>A tear in the world.</summary>
        Rift,
        /// <summary>A large hourglass.</summary>
        Hourglass,
        /// <summary>A pillar with the moon on it.</summary>
        MoonPillar,
        /// <summary>A cube that floats above its stone.</summary>
        FloatingCube,
        /// <summary>Stars and lines on the floor; walked over.</summary>
        Constellation,
        /// <summary>A broom leaning on the wall.</summary>
        Broom,
        /// <summary>A bucket.</summary>
        Bucket,
        /// <summary>A coil of rope.</summary>
        RopeCoil,
        /// <summary>A ladder leaning on the wall.</summary>
        Ladder,
        /// <summary>What is left of a crate.</summary>
        BrokenCrate,
        /// <summary>What is left of a barrel.</summary>
        BrokenBarrel,
        /// <summary>A broken pot.</summary>
        PotShards,
        /// <summary>Papers on the floor.</summary>
        LoosePapers,
        /// <summary>A small shelf on the wall with pots and bottles.</summary>
        WallShelf,
        /// <summary>A candle on the wall.</summary>
        WallSconce,
        /// <summary>Antlers, or a head, on a board.</summary>
        HuntingTrophy,
        /// <summary>Split logs in a stack.</summary>
        Firewood,
        /// <summary>Bales of hay.</summary>
        HayBale,
        /// <summary>Baskets.</summary>
        Baskets,
        /// <summary>A wardrobe.</summary>
        Wardrobe,
        /// <summary>A cupboard with plates and mugs.</summary>
        Cupboard,
        /// <summary>A folding screen.</summary>
        FoldingScreen,
        /// <summary>A spinning wheel.</summary>
        SpinningWheel,
        /// <summary>A tub with washing in it.</summary>
        Washtub,
        /// <summary>Weapons left on the floor.</summary>
        DroppedWeapons,
        /// <summary>A stain on the floor; walked over.</summary>
        BloodStain,
        /// <summary>Cushions to sit on.</summary>
        Cushions,
        /// <summary>A small table with a board game.</summary>
        GameTable,
        /// <summary>A harp, a drum, a lute.</summary>
        Instruments,
        /// <summary>A plate, a mug and a spoon: on a table.</summary>
        PlaceSetting,
        /// <summary>Ink, a quill and papers: on a table.</summary>
        WritingThings,
        /// <summary>A candlestick: on a table.</summary>
        Candlestick,
        /// <summary>Bottles and mugs: on a table.</summary>
        BottlesAndMugs,
        /// <summary>A bowl of fruit: on a table.</summary>
        FruitBowl,
        /// <summary>A skull with a candle on it: on a table.</summary>
        SkullAndCandle,
        /// <summary>Flasks and tubes: on a table.</summary>
        AlchemyGlass,
        /// <summary>Tools: on a table.</summary>
        SmallTools,
        /// <summary>Maps and rolled sheets: on a table.</summary>
        MapsAndRolls,
        /// <summary>Dice, cards and coins: on a table.</summary>
        DiceAndCards,
        /// <summary>Real books in a pile, one of them open: on a table.</summary>
        TableBooks,
        /// <summary>Bread, cheese and a knife: on a table.</summary>
        BreadAndCheese,
        /// <summary>A vase of flowers: on a table.</summary>
        FlowerVase,
        /// <summary>A box with jewels: on a table.</summary>
        JewelBox,
        /// <summary>Small bottles of potion: on a table.</summary>
        PotionBottles,
        /// <summary>A small figure: on a table.</summary>
        Statuette,
        /// <summary>A painting to step into: the teleporter of a gallery.</summary>
        MagicPainting,
        /// <summary>A small table with a free top.</summary>
        SideTable,
        /// <summary>A low cupboard or a chest of drawers with a free top.</summary>
        Sideboard,
        /// <summary>A plinth, a short column or a stand: a figure or a vase goes on it.</summary>
        StonePlinth,
        /// <summary>A slab on two blocks: a table where there is no wood.</summary>
        StoneTable,
        /// <summary>The counter of a shop or an inn, with a free top.</summary>
        Counter,
        /// <summary>Moss on the floor; walked over.</summary>
        MossPatch,
        /// <summary>Straw on the floor; walked over.</summary>
        StrewnStraw,
        /// <summary>Dry leaves on the floor; walked over.</summary>
        FallenLeaves,
        /// <summary>Moss and damp on a wall.</summary>
        WallMoss,
        /// <summary>A place where the plaster came off the wall.</summary>
        BareBricks,
        /// <summary>A picture of coloured stones in the floor of a hall; walked over.</summary>
        FloorMosaic,
        /// <summary>What is left of an arch.</summary>
        BrokenArch,
        /// <summary>A stone that fell from the sky, still glowing.</summary>
        Meteorite,
        /// <summary>Steps that float and lead nowhere.</summary>
        FloatingSteps,
        /// <summary>A stalagmite and a stalactite that met, from floor to ceiling.</summary>
        DripstoneColumn,
        /// <summary>Basins of water one above the other, built by what drips from a cave's ceiling.</summary>
        RimstonePools,
        /// <summary>A round stone that broke open, full of crystals.</summary>
        Geode,
        /// <summary>A shell, a fish or a fern that turned to stone, in the wall of a cave.</summary>
        Fossil,
        /// <summary>Bats that hang from the ceiling, asleep.</summary>
        SleepingBats,
        /// <summary>A seam of ore in the wall of a cave.</summary>
        OreVein,
        /// <summary>Boards on poles with a ladder, for miners who work high up.</summary>
        Scaffold,

        // ---- what only grows in caves (each plant can be gathered by itself)
        /// <summary>Pale mushrooms that glow.</summary>
        Glowcaps,
        /// <summary>Black mushrooms.</summary>
        Nightcaps,
        /// <summary>Mushrooms that glow like coals.</summary>
        Embercaps,
        /// <summary>Mushrooms as big as shields.</summary>
        Giantcaps,
        /// <summary>Pale bells that drip, near water.</summary>
        Dripbells,
        /// <summary>Flowers with petals like chips of slate.</summary>
        Stoneblooms,
        /// <summary>Pale fungi under a veil of threads.</summary>
        WidowsLace,
        /// <summary>Dark red roots that smoulder, in the hot deep.</summary>
        Wyrmroots,
        /// <summary>A black flower round a violet spark, in the deepest halls.</summary>
        VoidLilies,
        /// <summary>A low shrub with berries that glow blue.</summary>
        Gloomberries,
        /// <summary>Truffles, half in the ground.</summary>
        Truffles,
        /// <summary>Grey-green moss.</summary>
        TrollMoss,
        /// <summary>Dark red moss.</summary>
        BloodMoss,
        /// <summary>Moss on a wall, full of small lights.</summary>
        GlimmerMoss,
        /// <summary>Violet orchids that grow out of a wall.</summary>
        EchoOrchids,
        /// <summary>Pale lichen on the walls of cold caves.</summary>
        GlacierLichen,
        /// <summary>A yellow crust of brimstone on a wall.</summary>
        SulphurCrust,
        /// <summary>White needles of saltpetre on a wall.</summary>
        SaltpetreCrust,
    }

    /// <summary>A floor-wide twist rolled per floor: changes the light, the props and the hazards of the whole floor.</summary>
    public enum FloorModifier : byte
    {
        None,
        /// <summary>Water covers the low ground (rooms and corridors wade in it, caves get pools).</summary>
        Flooded,
        /// <summary>Lava pools in the caves and ruins, a red glow.</summary>
        Molten,
        /// <summary>Roots, vines, mushrooms and poisonous spore vents.</summary>
        Overgrown,
        /// <summary>Few lights, thick fog, more mobs.</summary>
        Darkness,
        /// <summary>Ice crystals and frost, a cold blue light.</summary>
        Frozen,
    }

    /// <summary>Floors a prop may appear on, by how they are laid out (Any = every floor); see <see cref="FloorStyle"/>.</summary>
    [Flags]
    public enum FloorStyleMask
    {
        Any = 0,
        Rooms = 1 << FloorStyle.Rooms,
        Bsp = 1 << FloorStyle.Bsp,
        Caverns = 1 << FloorStyle.Caverns,
        Hybrid = 1 << FloorStyle.Hybrid,
        GridMaze = 1 << FloorStyle.GridMaze,
        Citadel = 1 << FloorStyle.Citadel,
        Catacombs = 1 << FloorStyle.Catacombs,
        Tower = 1 << FloorStyle.Tower,
        Undercity = 1 << FloorStyle.Undercity,
        Hive = 1 << FloorStyle.Hive,
        Islands = 1 << FloorStyle.Islands,
        Den = 1 << FloorStyle.Den,
        Astral = 1 << FloorStyle.Astral,
    }

    /// <summary>Floors a prop may appear on, by their modifier (Any = every floor).</summary>
    [Flags]
    public enum FloorModifierMask : byte
    {
        Any = 0,
        Normal = 1,
        Flooded = 2,
        Molten = 4,
        Overgrown = 8,
        Darkness = 16,
        Frozen = 32,
    }

    public enum AnchorKind : byte
    {
        Entrance,
        Exit,
        /// <summary>Landing at the bottom of a stair well (arrival on the lower floor).</summary>
        StairsUpLanding,
        /// <summary>Landing at the top of a stair well (departure on the upper floor).</summary>
        StairsDownLanding,
        /// <summary>Room holding a pit on the upper floor.</summary>
        DropSource,
        /// <summary>Room under a pit on the lower floor.</summary>
        DropLanding,
        /// <summary>Room around the top of a climbing shaft (upper floor).</summary>
        ClimbTop,
        /// <summary>Room under a climbing shaft (lower floor).</summary>
        ClimbBottom,
    }

    /// <summary>Questions about the kinds above.</summary>
    public static class DungeonKinds
    {
        /// <summary>Connections crossed without walking a carved path: teleport pads and moving platforms.</summary>
        public static bool IsJump(this ConnectionKind kind) => kind == ConnectionKind.Portal || kind == ConnectionKind.Platform;

        /// <summary>Floor styles built over a chasm (platforms, bridges, falls).</summary>
        public static bool HasChasm(this FloorStyle style) => style == FloorStyle.Islands || style == FloorStyle.Astral;

        /// <summary>Links that can't be taken back up.</summary>
        public static bool IsOneWay(this LinkKind kind) => kind == LinkKind.Drop;
    }

    public static class Dir4Util
    {
        public static readonly int[] DX = { 0, 1, 0, -1 };
        public static readonly int[] DY = { 1, 0, -1, 0 };

        public static Dir4 Opposite(this Dir4 d) => (Dir4)(((int)d + 2) & 3);

        public static Dir4 Left(this Dir4 d) => (Dir4)(((int)d + 3) & 3);

        public static Dir4 Right(this Dir4 d) => (Dir4)(((int)d + 1) & 3);

        public static Vector2Int Delta(this Dir4 d) => new Vector2Int(DX[(int)d], DY[(int)d]);

        /// <summary>Yaw in degrees for an object facing this direction (0 = +z / north).</summary>
        public static float Yaw(this Dir4 d) => (int)d * 90f;

        /// <summary>The direction nearest to a yaw in degrees.</summary>
        public static Dir4 FromYaw(float yaw) => (Dir4)(Mathf.RoundToInt(yaw / 90f) & 3);

        public static bool IsVertical(this Dir4 d) => d == Dir4.North || d == Dir4.South;

        /// <summary>The direction of a unit step (dx, dy); North when the step is zero or diagonal-major in y.</summary>
        public static Dir4 FromDelta(int dx, int dy)
        {
            if (Math.Abs(dx) >= Math.Abs(dy) && dx != 0)
                return dx > 0 ? Dir4.East : Dir4.West;
            return dy >= 0 ? Dir4.North : Dir4.South;
        }

        public static bool Contains(this ZoneMask mask, ZoneStyle style)
        {
            return (mask & (ZoneMask)(1 << (int)style)) != 0;
        }

        /// <summary>Does a prop with this mask belong on a floor with <paramref name="modifier"/>? (Any = yes.)</summary>
        public static bool Allows(this FloorModifierMask mask, FloorModifier modifier)
        {
            if (mask == FloorModifierMask.Any)
                return true;
            FloorModifierMask bit = modifier == FloorModifier.None ? FloorModifierMask.Normal : (FloorModifierMask)(1 << (int)modifier);
            return (mask & bit) != 0;
        }
    }
}
