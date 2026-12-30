using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The props that give each kind of dungeon its look (Population > Theme Props): organs, stained glass and candelabra in a
    /// cathedral, coffins and skulls in a crypt, crystals, mine carts and camps in caves, washing lines and market goods in a city,
    /// and - in all of them - what people leave in the rooms they use: trunks and wardrobes, tools on the walls, plates,
    /// candlesticks and books on the tables, straw, shards and moss. They come on top of the profile's prop table, last of all, in
    /// the room that is left (see <see cref="PropEntry.placeLast"/>). An entry of the table with the same name takes the place of
    /// one of them.
    /// </summary>
    public static class DungeonThemeProps
    {
        /// <summary>All of them, for every kind of dungeon (<see cref="PropInfo.Types"/> says which). New objects each time.</summary>
        public static List<PropInfo> All()
        {
            var list = new Writer();
            RoomsByUse(list);
            OnTables(list);
            WearAndTear(list);
            NaturalCaves(list);
            Cathedral(list);
            Crypt(list);
            Fortress(list);
            Prison(list);
            Labyrinth(list);
            SunkenTemple(list);
            VolcanicForge(list);
            FrozenDepths(list);
            OvergrownRuins(list);
            Tower(list);
            Undercity(list);
            FungalHive(list);
            ChasmIslands(list);
            DragonsDen(list);
            AstralVoid(list);
            for (int i = 0; i < list.Props.Count; i++)
                list.Props[i].Index = i;
            return list.Props;
        }

        /// <summary>
        /// Adds those of one kind of dungeon to a profile's props, but for the names <paramref name="own"/> (its prop table) or
        /// <paramref name="props"/> has already. Any dungeon may have a floor that is laid out like another kind - a city below a
        /// prison, a hive in a classic dungeon: such floors get what belongs to that kind as well.
        /// </summary>
        public static void AddTo(List<PropInfo> props, DungeonPropTable own, DungeonType type)
        {
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PropInfo e in props)
                have.Add(e.Name ?? "");
            if (own != null)
                foreach (PropEntry e in own.entries)
                    if (e != null)
                        have.Add(e.name ?? "");
            foreach (PropInfo e in All())
            {
                if (!e.Types.Allows(type))
                    foreach (FloorStyle layout in Enum.GetValues(typeof(FloorStyle)))
                        if (LaidOutLike(layout, type, out DungeonType other) && e.Types.Allows(other))
                            e.Layouts |= 1 << (int)layout;
                if ((!e.Types.Allows(type) && e.Layouts == 0) || !have.Add(e.Name))
                    continue;
                e.Index = props.Count;
                props.Add(e);
            }
        }

        /// <summary>The kind of dungeon a layout is the home of, when that is not the dungeon's own kind and its own props don't suit such floors.</summary>
        private static bool LaidOutLike(FloorStyle layout, DungeonType type, out DungeonType other)
        {
            other = type;
            switch (layout)
            {
                case FloorStyle.Undercity: other = DungeonType.Undercity; break;
                case FloorStyle.Hive: other = DungeonType.FungalHive; break;
                case FloorStyle.Den: other = DungeonType.DragonsDen; break;
                case FloorStyle.Astral: other = DungeonType.AstralVoid; break;
                // (The void has its own islands.)
                case FloorStyle.Islands: other = type == DungeonType.AstralVoid ? type : DungeonType.ChasmIslands; break;
                // Classic dungeons are a bit of everything: there each layout brings its own look.
                case FloorStyle.Citadel: other = type == DungeonType.Classic ? DungeonType.Fortress : type; break;
                case FloorStyle.Catacombs: other = type == DungeonType.Classic ? DungeonType.Crypt : type; break;
                case FloorStyle.GridMaze: other = type == DungeonType.Classic ? DungeonType.Labyrinth : type; break;
                case FloorStyle.Tower: other = type == DungeonType.Classic ? DungeonType.Tower : type; break;
            }
            return other != type;
        }

        // ------------------------------------------------------------------ how the lists are written

        /// <summary>The rooms something belongs in: with one of these tags or one of these roles (neither: any of the zone styles).</summary>
        private readonly struct Rooms
        {
            public readonly ZoneMask Styles;
            public readonly string Tags;
            public readonly AreaRole[] Roles;

            public Rooms(ZoneMask styles, string tags = "", params AreaRole[] roles)
            {
                Styles = styles;
                Tags = tags;
                Roles = roles;
            }

            public Rooms(string tags, params AreaRole[] roles) : this(ZoneMask.All, tags, roles)
            {
            }
        }

        /// <summary>Writes entries down.</summary>
        private sealed class Writer
        {
            public readonly List<PropInfo> Props = new List<PropInfo>();
            /// <summary>The kinds of dungeon the next ones are for.</summary>
            public DungeonTypeMask For = DungeonTypeMask.Any;

            /// <param name="chance">That a room (a corridor, a table, a thing it goes round) has any.</param>
            /// <param name="least">At least so many then...</param>
            /// <param name="most">...at most so many...</param>
            /// <param name="more">...and so many more for every hundred cells of floor.</param>
            /// <param name="apart">Cells between two of them; along the walls of corridors: one every so many cells.</param>
            public PropInfo Add(string name, DungeonPrimitive what, PropPlacement where, Rooms rooms, float chance, int least = 1, int most = 1, float more = 0f, float apart = 2.2f,
                PropPattern how = PropPattern.Auto, string around = "", bool light = false, float height = 0f)
            {
                // (One or two pieces of furniture go anywhere along the walls, not all to the middle of the same one.)
                if (how == PropPattern.Auto && where == PropPlacement.WallAdjacent && most <= 2 && FloorPopulator.UsualPattern(what) == PropPattern.Spread)
                    how = PropPattern.Scattered;
                PropInfo e = DungeonDefaults.Prop(name, light ? PlacementKind.Light : PlacementKind.Decoration, what, where, rooms.Styles, new IntRange(least, most), more, apart, chance,
                    rooms.Roles, height, tag: rooms.Tags, pattern: how, around: around, types: For, scale: new FloatRange(0.93f, 1.07f));
                e.RoleOrTag = rooms.Tags != "-";   // (plain halls: without a role and without a tag)
                e.Dressing = true;
                Props.Add(e);
                return e;
            }

            /// <summary>On tables, sideboards and plinths (their numbers are for each of those).</summary>
            public PropInfo Top(string name, DungeonPrimitive what, Rooms rooms, float chance, int least = 1, int most = 1, PropPattern how = PropPattern.Auto, string on = "", bool light = false) =>
                Add(name, what, PropPlacement.OnFurniture, rooms, chance, least, most, how: how, around: on, light: light);
        }

        // Which rooms.
        private const ZoneMask Indoors = ZoneMask.Built | ZoneMask.Ruins;
        private static readonly Rooms
            Any = new Rooms(ZoneMask.All), Built = new Rooms(Indoors), Cave = new Rooms(ZoneMask.Cavern), Ruin = new Rooms(ZoneMask.Ruins),
            Bedroom = new Rooms("Quarters"), Sleeping = new Rooms("Quarters", AreaRole.Barracks), Dining = new Rooms("Dining"),
            Kitchen = new Rooms("", AreaRole.Kitchen), Eating = new Rooms("Dining", AreaRole.Kitchen), Living = new Rooms("Quarters, Dining, Study", AreaRole.Rest, AreaRole.Barracks),
            Study = new Rooms("Study", AreaRole.Library), Learned = new Rooms("Study", AreaRole.Library, AreaRole.MapRoom, AreaRole.Laboratory),
            Guards = new Rooms("Guardroom", AreaRole.Barracks), Armed = new Rooms("Guardroom", AreaRole.Barracks, AreaRole.Armory),
            Workshop = new Rooms("Workshop"), Store = new Rooms("Storeroom"), Cellar = new Rooms("Storeroom", AreaRole.WineCellar),
            Grave = new Rooms("Burial", AreaRole.Crypt), Chapel = new Rooms("Chapel", AreaRole.Shrine), Cells = new Rooms("", AreaRole.Prison),
            Laboratory = new Rooms("", AreaRole.Laboratory), Garden = new Rooms("", AreaRole.Garden, AreaRole.Greenhouse), Throne = new Rooms("", AreaRole.Throne),
            Treasury = new Rooms("", AreaRole.Treasure, AreaRole.Vault), Gallery = new Rooms("", AreaRole.Gallery), Rest = new Rooms("", AreaRole.Rest),
            Arena = new Rooms("", AreaRole.Arena, AreaRole.Colosseum), MapRoom = new Rooms("", AreaRole.MapRoom), Fallen = new Rooms("Collapsed"),
            Arrival = new Rooms("", AreaRole.Entrance, AreaRole.StairsUp, AreaRole.StairsDown), Halls = new Rooms(Indoors, "-", AreaRole.None);
        // Mosaics are as large as their hall allows.
        private static readonly FloatRange Large = new FloatRange(1f, 1.5f);

        // Which kinds of dungeon.
        private const DungeonTypeMask Everywhere = (DungeonTypeMask)((1 << ((int)DungeonType.AstralVoid + 1)) - 1), Earthly = Everywhere & ~DungeonTypeMask.AstralVoid,
            Dry = DungeonTypeMask.Fortress | DungeonTypeMask.Tower | DungeonTypeMask.VolcanicForge | DungeonTypeMask.DragonsDen,
            Damp = Earthly & ~Dry & ~DungeonTypeMask.FungalHive & ~DungeonTypeMask.FrozenDepths,
            WithCaves = Earthly & ~DungeonTypeMask.FungalHive & ~DungeonTypeMask.ChasmIslands,   // (those have their own kind of caves)
            Mines = DungeonTypeMask.Classic | DungeonTypeMask.DeepCaves | DungeonTypeMask.VolcanicForge | DungeonTypeMask.FrozenDepths | DungeonTypeMask.Fortress | DungeonTypeMask.Prison |
                    DungeonTypeMask.Undercity,
            Churches = DungeonTypeMask.Classic | DungeonTypeMask.Crypt | DungeonTypeMask.Fortress | DungeonTypeMask.Cathedral | DungeonTypeMask.Prison | DungeonTypeMask.Tower | DungeonTypeMask.Undercity;

        // Short names for where.
        private const PropPlacement Walls = PropPlacement.WallAdjacent, Floor = PropPlacement.Anywhere, Corners = PropPlacement.Corner, Pair = PropPlacement.Flanking,
            Round = PropPlacement.Around, Passage = PropPlacement.CorridorWall, Way = PropPlacement.Corridor, Back = PropPlacement.BackWall, Aisle = PropPlacement.Rows,
            Middle = PropPlacement.Center, DeadEnd = PropPlacement.DeadEnd;
        private const PropPattern InRow = PropPattern.Row, Evenly = PropPattern.Spread, Loose = PropPattern.Scattered, Heaped = PropPattern.Heap;

        // ------------------------------------------------------------------ what people have in their rooms

        private static void RoomsByUse(Writer w)
        {
            w.For = Everywhere;
            // Bedrooms, barracks
            w.Add("Wardrobe", DungeonPrimitive.Wardrobe, Walls, Bedroom, 0.7f);
            w.Add("Bedside Tables", DungeonPrimitive.SideTable, Round, Sleeping, 0.55f, how: InRow, around: "Bed");
            w.Add("Chest of Drawers", DungeonPrimitive.Sideboard, Walls, Bedroom, 0.5f);
            w.Add("Trunks", DungeonPrimitive.Trunk, Walls, Sleeping, 0.65f, 1, 2);
            w.Add("Bedroom Shelves", DungeonPrimitive.WallShelf, Walls, Bedroom, 0.6f, 1, 2);
            w.Add("Washtub", DungeonPrimitive.Washtub, Corners, Sleeping, 0.35f);
            w.Add("Folding Screen", DungeonPrimitive.FoldingScreen, Walls, Bedroom, 0.25f);
            w.Add("Spinning Wheel", DungeonPrimitive.SpinningWheel, Corners, Bedroom, 0.18f);
            w.Add("Bedrolls on the Floor", DungeonPrimitive.Bedroll, Walls, Guards, 0.35f, 1, 3);
            w.Add("Stools", DungeonPrimitive.Stool, Floor, new Rooms("Quarters, Guardroom, Workshop", AreaRole.Barracks), 0.45f, 1, 2);
            // Where people sit together
            w.Add("Instruments", DungeonPrimitive.Instruments, Corners, new Rooms("Quarters, Dining", AreaRole.Rest, AreaRole.Throne), 0.22f);
            w.Add("Cushions", DungeonPrimitive.Cushions, Floor, new Rooms("Quarters, Study", AreaRole.Rest), 0.35f, 1, 2);
            w.Add("Small Tables", DungeonPrimitive.SideTable, Walls, Living, 0.4f);
            w.Add("Hunting Trophies", DungeonPrimitive.HuntingTrophy, Walls, Dining, 0.45f, 1, 2);
            w.Add("Wall Candles", DungeonPrimitive.WallSconce, Walls, Living, 0.55f, 2, 3, how: Evenly, light: true);
            w.Add("Game Table", DungeonPrimitive.GameTable, Floor, new Rooms("Guardroom, Dining", AreaRole.Barracks, AreaRole.Gambling, AreaRole.Rest), 0.4f);
            w.Add("Stools at the Game", DungeonPrimitive.Stool, Round, Any, 0.95f, 2, 2, how: Evenly, around: "GameTable");
            // Kitchens and dining rooms
            w.Add("Cupboards", DungeonPrimitive.Cupboard, Walls, Eating, 0.75f, 1, 2);
            w.Add("Sideboards", DungeonPrimitive.Sideboard, Walls, Eating, 0.6f);
            w.Add("Kitchen Counters", DungeonPrimitive.Counter, Walls, Kitchen, 0.55f, 1, 2);
            w.Add("Firewood by the Fire", DungeonPrimitive.Firewood, Round, Any, 0.65f, how: InRow, around: "Hearth, Stove");
            w.Add("Kitchen Baskets", DungeonPrimitive.Baskets, Corners, Kitchen, 0.7f, 1, 3);
            w.Add("Fruit and Vegetables", DungeonPrimitive.FruitCrates, Walls, Kitchen, 0.55f);
            w.Add("Hooks over the Kitchen", DungeonPrimitive.HangingHooks, Floor, Kitchen, 0.5f, 1, 2);
            w.Add("Kitchen Wall Shelves", DungeonPrimitive.WallShelf, Walls, Kitchen, 0.7f, 1, 2);
            // Studies, libraries, laboratories, map rooms
            w.Add("Writing Desk", DungeonPrimitive.Desk, Walls, Study, 0.6f);
            w.Add("Globe", DungeonPrimitive.Globe, Corners, Learned, 0.45f);
            w.Add("Racks of Scrolls", DungeonPrimitive.ScrollRack, Walls, Learned, 0.55f, 1, 2);
            w.Add("Library Ladder", DungeonPrimitive.Ladder, Walls, Study, 0.45f);
            w.Add("Papers on the Floor", DungeonPrimitive.LoosePapers, Floor, Learned, 0.6f, 1, 3);
            w.Add("Reading Candles", DungeonPrimitive.Candelabrum, Corners, Learned, 0.4f, 1, 2, light: true);
            w.Add("Study Wall Shelves", DungeonPrimitive.WallShelf, Walls, new Rooms("Study"), 0.6f, 1, 2);
            w.Add("Charts of the Stars", DungeonPrimitive.StarChart, Walls, Learned, 0.4f, 1, 2);
            w.Add("Telescope", DungeonPrimitive.Telescope, Floor, new Rooms("Study", AreaRole.MapRoom), 0.25f);
            w.Add("Shelves of Potions", DungeonPrimitive.PotionShelf, Walls, Laboratory, 0.95f, 1, 3);
            w.Add("Crystal Ball", DungeonPrimitive.CrystalBall, Corners, Laboratory, 0.3f);
            w.Add("Laboratory Tables", DungeonPrimitive.StoneTable, Walls, Laboratory, 0.6f);
            w.Add("Laboratory Trunk", DungeonPrimitive.Trunk, Walls, Laboratory, 0.35f);
            // Guards and soldiers
            w.Add("Shields on the Wall", DungeonPrimitive.WallShield, Walls, Armed, 0.75f, 1, 3, how: Evenly);
            w.Add("Weapons on the Wall", DungeonPrimitive.WallWeapons, Walls, Armed, 0.6f, 1, 2);
            w.Add("Spear Racks", DungeonPrimitive.SpearRack, Walls, Armed, 0.5f);
            w.Add("Barrels of Weapons", DungeonPrimitive.WeaponBarrel, Corners, Armed, 0.45f, 1, 2);
            w.Add("Keys on the Wall", DungeonPrimitive.KeyBoard, Walls, new Rooms("Guardroom", AreaRole.Prison), 0.55f);
            w.Add("Notices", DungeonPrimitive.Posters, Walls, Guards, 0.5f, 1, 2);
            w.Add("Barracks Dummies", DungeonPrimitive.TrainingDummy, Floor, new Rooms("", AreaRole.Barracks), 0.35f, 1, 2);
            w.Add("Armory Grindstone", DungeonPrimitive.Grindstone, Walls, new Rooms("Workshop", AreaRole.Armory), 0.45f);
            // Workshops and stores
            w.Add("Tools on the Wall", DungeonPrimitive.ToolRack, Walls, Workshop, 0.95f, 1, 3);
            w.Add("Workshop Anvil", DungeonPrimitive.Anvil, Floor, Workshop, 0.45f);
            w.Add("Coils of Rope", DungeonPrimitive.RopeCoil, Floor, new Rooms("Workshop, Storeroom"), 0.5f, 1, 2);
            w.Add("Ladders", DungeonPrimitive.Ladder, Walls, new Rooms("Workshop, Storeroom"), 0.4f);
            w.Add("Spare Gears", DungeonPrimitive.Gears, Corners, Workshop, 0.35f);
            w.Add("Workshop Shelf", DungeonPrimitive.WallShelf, Walls, Workshop, 0.4f);
            w.Add("Stored Baskets", DungeonPrimitive.Baskets, Corners, Cellar, 0.55f, 1, 3);
            w.Add("Rolls of Cloth", DungeonPrimitive.ClothBales, Corners, Store, 0.35f, 1, 2);
            w.Add("Stored Hay", DungeonPrimitive.HayBale, Corners, Store, 0.3f, 1, 3);
            w.Add("Stored Trunks", DungeonPrimitive.Trunk, Walls, Store, 0.4f, 1, 2);
            w.Add("Stored Jars", DungeonPrimitive.Amphorae, Corners, Cellar, 0.45f, 1, 2);
            w.Add("Stored Firewood", DungeonPrimitive.Firewood, Walls, Store, 0.3f);
            w.Add("Stored Fruit", DungeonPrimitive.FruitCrates, Walls, Store, 0.3f, 1, 2);
            w.Add("Handcart in Store", DungeonPrimitive.Handcart, Walls, Store, 0.15f);
            w.Add("Cellar Counter", DungeonPrimitive.Counter, Walls, new Rooms("", AreaRole.WineCellar), 0.4f);
            w.Add("Buckets", DungeonPrimitive.Bucket, Walls, new Rooms("Quarters, Workshop, Storeroom", AreaRole.Kitchen, AreaRole.WineCellar, AreaRole.Garden, AreaRole.Greenhouse, AreaRole.Prison), 0.45f, 1, 2);
            w.Add("Brooms", DungeonPrimitive.Broom, Walls, new Rooms("Quarters, Workshop, Storeroom", AreaRole.Kitchen), 0.35f);
            w.Add("Straw on the Floor", DungeonPrimitive.StrewnStraw, Floor, new Rooms("Storeroom, Guardroom", AreaRole.Barracks), 0.45f, 1, 2);
            // The dead, and those who pray for them
            w.Add("Coffins", DungeonPrimitive.Coffin, Walls, Grave, 0.5f, 1, 2);
            w.Add("Leaning Coffins", DungeonPrimitive.UprightCoffin, Walls, Grave, 0.45f, 1, 2);
            w.Add("Grave Lights", DungeonPrimitive.GraveLantern, Round, Any, 0.35f, 1, 2, how: Loose, around: "Sarcophagus, Headstone, GraveMound, Coffin", light: true);
            w.Add("Wreaths", DungeonPrimitive.Wreath, Round, Any, 0.3f, how: Loose, around: "Sarcophagus, Headstone, MournerStatue");
            w.Add("Skulls in the Corner", DungeonPrimitive.SkullPile, Corners, Grave, 0.5f, 1, 2);
            w.Add("Mourners", DungeonPrimitive.MournerStatue, Corners, Grave, 0.4f, 1, 2);
            w.Add("Embalming Table", DungeonPrimitive.StoneTable, Walls, Grave, 0.25f);
            w.Add("Votive Candles", DungeonPrimitive.VotiveCandles, Walls, Chapel, 0.75f, 1, 2, light: true);
            w.Add("Altar Candelabra", DungeonPrimitive.Candelabrum, Pair, Chapel, 0.8f, 2, 2, light: true);
            w.Add("Prayer Desks", DungeonPrimitive.Kneeler, Round, Chapel, 0.6f, 1, 3, how: Evenly);
            w.Add("Offering Box", DungeonPrimitive.OfferingBox, Walls, Chapel, 0.55f);
            w.Add("Font", DungeonPrimitive.BaptismalFont, Floor, Chapel, 0.35f);
            w.Add("Chapel Tapestries", DungeonPrimitive.Tapestry, Walls, Chapel, 0.5f, 1, 2);
            // (Older gods have no staffs and pulpits.)
            w.For = Churches;
            w.Add("Processional Staffs", DungeonPrimitive.ProcessionalCross, Pair, Chapel, 0.5f, 2, 2);
            w.Add("Pulpit", DungeonPrimitive.Pulpit, Corners, Chapel, 0.35f);
            w.For = Everywhere;
            // Prisons
            w.Add("Straw Beds", DungeonPrimitive.StrawBed, Walls, Cells, 0.9f, 1, 3);
            w.Add("Balls and Chains", DungeonPrimitive.BallAndChain, Floor, Cells, 0.7f, 1, 2);
            w.Add("Shackles", DungeonPrimitive.WallShackles, Walls, Cells, 0.8f, 1, 3);
            w.Add("Prisoners of Old", DungeonPrimitive.ChainedSkeleton, Walls, Cells, 0.45f, 1, 2);
            w.Add("Hanging Cages", DungeonPrimitive.HangingCage, Floor, Cells, 0.45f, 1, 2);
            w.Add("Pillory", DungeonPrimitive.Stocks, Floor, Cells, 0.3f);
            w.Add("Rack", DungeonPrimitive.TortureRack, Floor, Cells, 0.25f);
            w.Add("Iron Maiden", DungeonPrimitive.IronMaiden, Walls, Cells, 0.25f);
            w.Add("Straw in the Cells", DungeonPrimitive.StrewnStraw, Floor, Cells, 0.8f, 1, 3);
            w.Add("Old Blood", DungeonPrimitive.BloodStain, Floor, Cells, 0.45f, 1, 2);
            // Gardens
            w.Add("Garden Ferns", DungeonPrimitive.Ferns, Floor, Garden, 0.9f, 2, 4, 1f, 1.2f);
            w.Add("Garden Flowers", DungeonPrimitive.WildFlowers, Floor, Garden, 0.95f, 2, 5, 1.5f, 1.2f);
            w.Add("Garden Grass", DungeonPrimitive.TallGrass, Floor, Garden, 0.7f, 2, 4, 1.5f, 1.2f);
            w.Add("Garden Bushes", DungeonPrimitive.Bush, Walls, Garden, 0.7f, 1, 3, 0.8f);
            w.Add("Garden Trees", DungeonPrimitive.YoungTree, Corners, Garden, 0.5f, 1, 2);
            w.Add("Garden Pump", DungeonPrimitive.WaterPump, Walls, Garden, 0.4f);
            w.Add("Garden Leaves", DungeonPrimitive.FallenLeaves, Floor, Garden, 0.6f, 1, 3);
            w.Add("Garden Moss", DungeonPrimitive.MossPatch, Floor, Garden, 0.6f, 1, 3);
            w.Add("Garden Baskets", DungeonPrimitive.Baskets, Corners, Garden, 0.35f, 1, 2);
            // Halls of state, treasuries, galleries
            w.Add("Throne Room Standards", DungeonPrimitive.Standard, Pair, Throne, 0.8f, 2, 2);
            w.Add("Throne Room Tapestries", DungeonPrimitive.Tapestry, Walls, Throne, 0.8f, 2, 4, how: Evenly);
            w.Add("Throne Room Candelabra", DungeonPrimitive.Candelabrum, Corners, Throne, 0.85f, 2, 4, light: true);
            w.Add("Throne Room Plinths", DungeonPrimitive.StonePlinth, Walls, Throne, 0.6f, 2, 4, how: Evenly);
            w.Add("Treasury Plinths", DungeonPrimitive.StonePlinth, Walls, Treasury, 0.65f, 1, 3, how: Evenly);
            w.Add("Treasury Trunks", DungeonPrimitive.Trunk, Corners, Treasury, 0.5f, 1, 2);
            w.Add("Heaped Treasure", DungeonPrimitive.TreasureHeap, Corners, Treasury, 0.4f);
            w.Add("Gallery Plinths", DungeonPrimitive.StonePlinth, Walls, Gallery, 0.9f, 2, 5, how: Evenly);
            w.Add("Gallery Candelabra", DungeonPrimitive.Candelabrum, Corners, Gallery, 0.5f, 2, 4, light: true);
            w.Add("Gallery Mirror", DungeonPrimitive.StandingMirror, Walls, Gallery, 0.3f);
            // Places to fight, to rest, to arrive
            w.Add("Practice Dummies", DungeonPrimitive.TrainingDummy, Walls, Arena, 0.5f, 1, 3);
            w.Add("Archery Targets", DungeonPrimitive.ArcheryTarget, Walls, Arena, 0.4f, 1, 2);
            w.Add("Arena Standards", DungeonPrimitive.Standard, Walls, Arena, 0.6f, 2, 4, how: Evenly);
            w.Add("Blood in the Arena", DungeonPrimitive.BloodStain, Floor, Arena, 0.85f, 1, 4);
            w.Add("Weapons on the Ground", DungeonPrimitive.DroppedWeapons, Floor, Arena, 0.6f, 1, 3);
            w.Add("Arena Drums", DungeonPrimitive.WarDrum, Corners, Arena, 0.35f, 1, 2);
            w.Add("Rest Lanterns", DungeonPrimitive.Lantern, Floor, Rest, 0.5f, 1, 2, light: true);
            w.Add("Bedrolls to Rest On", DungeonPrimitive.Bedroll, Walls, Rest, 0.45f, 1, 2);
            w.Add("Luggage", DungeonPrimitive.LostPack, Walls, new Rooms("", AreaRole.Rest, AreaRole.Entrance, AreaRole.StairsUp, AreaRole.StairsDown), 0.35f);
            w.Add("Left by the Stairs", DungeonPrimitive.RopeCoil, Walls, Arrival, 0.2f);
        }

        /// <summary>What stands on tables, sideboards, counters and plinths.</summary>
        private static void OnTables(Writer w)
        {
            w.For = Everywhere;
            var fine = "SideTable, Sideboard, StonePlinth";
            w.Top("Laid Places", DungeonPrimitive.PlaceSetting, new Rooms("Dining, Quarters, Guardroom", AreaRole.Barracks, AreaRole.Rest, AreaRole.Kitchen), 0.6f, 2, 4, InRow, "Table");
            w.Top("Bread and Cheese", DungeonPrimitive.BreadAndCheese, new Rooms("Dining, Quarters, Guardroom", AreaRole.Barracks, AreaRole.Rest, AreaRole.Kitchen, AreaRole.WineCellar), 0.4f);
            w.Top("Bowls of Fruit", DungeonPrimitive.FruitBowl, new Rooms("Dining, Quarters, Study", AreaRole.Rest, AreaRole.Kitchen, AreaRole.Throne), 0.35f);
            w.Top("Bottles and Mugs", DungeonPrimitive.BottlesAndMugs, new Rooms("Dining, Quarters, Guardroom, Storeroom", AreaRole.Barracks, AreaRole.Rest, AreaRole.Kitchen, AreaRole.WineCellar, AreaRole.Gambling), 0.45f);
            w.Top("Candlesticks", DungeonPrimitive.Candlestick, Any, 0.45f, light: true);
            w.Top("Ink and Papers", DungeonPrimitive.WritingThings, new Rooms("Study, Quarters, Guardroom", AreaRole.Library, AreaRole.MapRoom, AreaRole.Laboratory), 0.4f);
            w.Top("Books on Tables", DungeonPrimitive.TableBooks, new Rooms("Study, Quarters, Chapel", AreaRole.Library, AreaRole.MapRoom, AreaRole.Laboratory), 0.5f);
            w.Top("Maps on Tables", DungeonPrimitive.MapsAndRolls, new Rooms("Study, Guardroom", AreaRole.Library, AreaRole.MapRoom), 0.4f);
            w.Top("Flasks and Tubes", DungeonPrimitive.AlchemyGlass, Laboratory, 0.85f, 1, 2);
            w.Top("Potions on Tables", DungeonPrimitive.PotionBottles, new Rooms("", AreaRole.Laboratory, AreaRole.Library), 0.5f, 1, 2);
            w.Top("Skulls and Candles", DungeonPrimitive.SkullAndCandle, new Rooms("Burial, Study", AreaRole.Crypt, AreaRole.Laboratory, AreaRole.Library, AreaRole.Prison), 0.35f, light: true);
            w.Top("Tools on Tables", DungeonPrimitive.SmallTools, new Rooms("Workshop, Storeroom", AreaRole.Armory, AreaRole.Prison), 0.7f, 1, 2);
            w.Top("Dice and Cards", DungeonPrimitive.DiceAndCards, new Rooms("Guardroom", AreaRole.Barracks, AreaRole.Gambling, AreaRole.Rest), 0.55f);
            w.Top("Vases of Flowers", DungeonPrimitive.FlowerVase, new Rooms("Quarters, Dining, Study, Chapel", AreaRole.Rest, AreaRole.Gallery, AreaRole.Throne, AreaRole.Shrine), 0.35f, on: fine);
            w.Top("Boxes of Jewels", DungeonPrimitive.JewelBox, new Rooms("Quarters", AreaRole.Treasure, AreaRole.Vault, AreaRole.Gallery, AreaRole.Throne), 0.4f, on: fine);
            w.Top("Small Figures", DungeonPrimitive.Statuette, new Rooms("Study, Dining", AreaRole.Treasure, AreaRole.Vault, AreaRole.Gallery, AreaRole.Throne, AreaRole.Library), 0.6f, on: fine);
        }

        // ------------------------------------------------------------------ wear, weather and those who were here before

        private static void WearAndTear(Writer w)
        {
            w.For = Earthly;
            w.Add("Cobwebs in the Corners", DungeonPrimitive.Cobweb, Corners, Built, 0.4f, 1, 3, height: 2.1f);
            w.Add("Broken Crates", DungeonPrimitive.BrokenCrate, Floor, Built, 0.12f);
            w.Add("Broken Barrels", DungeonPrimitive.BrokenBarrel, Floor, Built, 0.08f);
            w.Add("Broken Pots", DungeonPrimitive.PotShards, Floor, Built, 0.2f, 1, 2);
            w.Add("Bare Bricks", DungeonPrimitive.BareBricks, Walls, Built, 0.35f, 1, 3, 0.5f);
            w.Add("Broken Pots in Corridors", DungeonPrimitive.PotShards, Way, Built, 0.15f);
            w.Add("Bare Bricks in Corridors", DungeonPrimitive.BareBricks, Passage, Built, 0.4f, apart: 11f);
            // Collapsed rooms
            w.Add("Broken Columns in the Rubble", DungeonPrimitive.BrokenColumn, Floor, Fallen, 0.5f, 1, 2);
            w.Add("Fallen Columns in the Rubble", DungeonPrimitive.FallenColumn, Floor, Fallen, 0.4f);
            w.Add("Crates in the Rubble", DungeonPrimitive.BrokenCrate, Floor, Fallen, 0.55f, 1, 2);
            w.Add("Barrels in the Rubble", DungeonPrimitive.BrokenBarrel, Floor, Fallen, 0.45f);
            w.Add("Shards in the Rubble", DungeonPrimitive.PotShards, Floor, Fallen, 0.6f, 1, 3);
            w.Add("Broken Arch in the Rubble", DungeonPrimitive.BrokenArch, Floor, Fallen, 0.3f);
            w.Add("Buried Adventurer", DungeonPrimitive.LostAdventurer, Walls, Fallen, 0.3f);

            w.For = Damp;
            w.Add("Damp Walls", DungeonPrimitive.WallMoss, Walls, Built, 0.35f, 1, 3, 0.4f);
            w.Add("Damp Corridor Walls", DungeonPrimitive.WallMoss, Passage, Built, 0.45f, apart: 9f);
            w.Add("Moss between the Stones", DungeonPrimitive.MossPatch, Floor, Built, 0.22f, 1, 2);
            w.Add("Puddles", DungeonPrimitive.Puddle, Floor, Built, 0.22f, 1, 2);
            w.Add("Puddles in Corridors", DungeonPrimitive.Puddle, Way, Built, 0.25f, 1, 2);

            // Adventurers who didn't make it, where a way ends or nobody passes.
            w.For = Earthly & ~DungeonTypeMask.Undercity;
            w.Add("Adventurer at the End of the Way", DungeonPrimitive.LostAdventurer, DeadEnd, Any, 0.14f);
            w.Add("Pack at the End of the Way", DungeonPrimitive.LostPack, DeadEnd, Any, 0.12f);
            w.Add("Dropped Weapons", DungeonPrimitive.DroppedWeapons, Floor, Built, 0.08f);

            // A bit of everything.
            w.For = DungeonTypeMask.Classic;
            w.Add("Hall Shields", DungeonPrimitive.WallShield, Walls, Built, 0.25f, 1, 3, how: Evenly);
            w.Add("Hall Tapestries", DungeonPrimitive.Tapestry, Walls, Built, 0.22f, 1, 2);
            w.Add("Hall Candles", DungeonPrimitive.WallSconce, Walls, Built, 0.22f, 2, 4, how: Evenly, light: true);
            w.Add("Hall Columns", DungeonPrimitive.BrokenColumn, Corners, Built, 0.15f, 1, 2);
            w.Add("Hall Beasts", DungeonPrimitive.BeastStatue, Pair, Built, 0.12f, 2, 2);
            w.Add("Hall Mirror", DungeonPrimitive.StandingMirror, Walls, Built, 0.06f);
            w.Add("Hall Jars", DungeonPrimitive.Amphorae, Corners, Built, 0.15f, 1, 2);
            w.Add("Shields along Corridors", DungeonPrimitive.WallShield, Passage, Built, 0.35f, apart: 13f);
            w.Add("Tapestries along Corridors", DungeonPrimitive.Tapestry, Passage, Built, 0.3f, apart: 16f);
            w.Add("Trunks along Corridors", DungeonPrimitive.Trunk, Passage, Built, 0.2f, apart: 22f);
            w.Add("Columns along Corridors", DungeonPrimitive.BrokenColumn, Passage, Built, 0.15f, apart: 24f);
            w.Add("Hall Mosaic", DungeonPrimitive.FloorMosaic, Middle, Built, 0.22f).Scale = Large;
        }

        // ------------------------------------------------------------------ caves

        private static void NaturalCaves(Writer w)
        {
            // Mines: timbers and rails along the tunnels, a cart left on them, heaps of ore.
            w.For = Mines;
            w.Add("Rails", DungeonPrimitive.RailTrack, Way, Cave, 0.4f, how: InRow);
            w.Add("Mine Timbers", DungeonPrimitive.MineSupport, Way, Cave, 0.45f, apart: 5f, how: Evenly);
            w.Top("Cart on the Rails", DungeonPrimitive.Minecart, new Rooms(ZoneMask.All), 0.2f, on: "RailTrack");
            w.Add("Mine Carts", DungeonPrimitive.Minecart, Walls, Cave, 0.2f);
            w.Add("Heaps of Ore", DungeonPrimitive.OrePile, Walls, Cave, 0.4f, 1, 2, 0.2f, 4f);
            w.Add("Ore along Tunnels", DungeonPrimitive.OrePile, Passage, Cave, 0.2f, apart: 18f);
            w.Add("Lanterns along Tunnels", DungeonPrimitive.Lantern, Passage, Cave, 0.4f, apart: 11f, light: true);
            w.Add("Rope in the Mine", DungeonPrimitive.RopeCoil, Walls, Cave, 0.15f);
            w.Add("Veins of Ore", DungeonPrimitive.OreVein, Walls, Cave, 0.45f, 1, 2, 0.3f, 4f);
            w.Add("Veins along Tunnels", DungeonPrimitive.OreVein, Passage, Cave, 0.3f, apart: 13f);
            w.Add("Miners' Scaffold", DungeonPrimitive.Scaffold, Walls, Cave, 0.22f);
            w.Add("Miners' Tools", DungeonPrimitive.ToolRack, Walls, Cave, 0.15f);
            w.Add("Miners' Bench", DungeonPrimitive.Workbench, Walls, Cave, 0.12f);
            w.Add("Ladders in the Mine", DungeonPrimitive.Ladder, Walls, Cave, 0.18f);
            w.Add("Supplies of the Miners", DungeonPrimitive.Crate, Corners, Cave, 0.2f, 1, 3, how: Heaped);

            w.For = WithCaves;
            w.Add("Crystal Clusters", DungeonPrimitive.CrystalCluster, Walls, Cave, 0.5f, 1, 2, 0.5f, 5f);
            w.Add("Glow Worms", DungeonPrimitive.GlowWorms, Floor, Cave, 0.45f, 1, 2, 0.6f, 4f, light: true);
            w.Add("Cave Paintings", DungeonPrimitive.CaveDrawing, Walls, Cave, 0.3f, 1, 2);
            w.Add("Cave Puddles", DungeonPrimitive.Puddle, Floor, Cave, 0.6f, 1, 3, 0.6f, 2.5f);
            w.Add("Cave Roots", DungeonPrimitive.HangingRoots, Floor, Cave, 0.3f, 1, 2, 0.4f, 4f);
            w.Add("Cave Ferns", DungeonPrimitive.Ferns, Floor, Cave, 0.3f, 1, 3, 0.8f, 1.5f);
            w.Add("Cave Mushrooms", DungeonPrimitive.Mushroom, Walls, Cave, 0.5f, 2, 4, 1f, 1.5f);
            w.Add("Mushrooms on the Rock", DungeonPrimitive.ShelfFungus, Walls, Cave, 0.35f, 1, 3, 0.4f);
            // (What only grows underground. A cave with a mining stage grows more of it, by depth.)
            w.Add("Glowcaps", DungeonPrimitive.Glowcaps, Floor, Cave, 0.35f, 1, 2, 0.5f, 4f);
            w.Add("Dripbells", DungeonPrimitive.Dripbells, Floor, Cave, 0.3f, 1, 2, 0.4f, 4f);
            w.Add("Gloomberries", DungeonPrimitive.Gloomberries, Floor, Cave, 0.25f, 1, 2, 0.3f, 4f);
            w.Add("Nightcaps", DungeonPrimitive.Nightcaps, Floor, Cave, 0.25f, 1, 2, 0.3f, 4f);
            w.Add("Stoneblooms", DungeonPrimitive.Stoneblooms, Floor, Cave, 0.18f, 1, 1, 0.2f, 5f);
            w.Add("Widow's Lace", DungeonPrimitive.WidowsLace, Floor, Cave, 0.15f, 1, 1, 0.2f, 5f);
            w.Add("Glimmer Moss", DungeonPrimitive.GlimmerMoss, Walls, Cave, 0.25f, 1, 2, 0.3f, 4f);
            w.Add("Echo Orchids", DungeonPrimitive.EchoOrchids, Walls, Cave, 0.12f);
            w.Add("Spun into a Corner", DungeonPrimitive.Cocoon, Walls, Cave, 0.08f, 1, 2);
            w.Add("Cave Cairn", DungeonPrimitive.Cairn, Floor, Cave, 0.12f);
            w.Add("Skulls in the Cave", DungeonPrimitive.SkullPile, Walls, Cave, 0.12f);
            w.Add("Fallen Star", DungeonPrimitive.Meteorite, Floor, Cave, 0.04f, light: true);
            w.Add("Dripstone Columns", DungeonPrimitive.DripstoneColumn, Floor, Cave, 0.5f, 1, 2, 0.5f, 5f);
            w.Add("Rimstone Pools", DungeonPrimitive.RimstonePools, Floor, Cave, 0.35f, 1, 1, 0.3f, 5f);
            w.Add("Geodes", DungeonPrimitive.Geode, Walls, Cave, 0.3f, 1, 2, 0.2f, 5f, light: true);
            w.Add("Fossils", DungeonPrimitive.Fossil, Walls, Cave, 0.3f, 1, 2, 0.2f);
            w.Add("Bats", DungeonPrimitive.SleepingBats, Floor, Cave, 0.45f, 1, 2, 0.5f, 4f);
            w.Add("Bats in Tunnels", DungeonPrimitive.SleepingBats, Way, Cave, 0.35f);
            w.Add("Moss in Caves", DungeonPrimitive.MossPatch, Floor, Cave, 0.45f, 1, 3, 0.6f);
            w.Add("Webs in Caves", DungeonPrimitive.Cobweb, Corners, Cave, 0.25f, 1, 2, height: 2f);
            w.Add("Crystals along Tunnels", DungeonPrimitive.CrystalCluster, Passage, Cave, 0.3f, apart: 13f);
            w.Add("Mushrooms along Tunnels", DungeonPrimitive.Mushroom, Passage, Cave, 0.5f, apart: 6f);
            w.Add("Shelf Fungus along Tunnels", DungeonPrimitive.ShelfFungus, Passage, Cave, 0.35f, apart: 9f);
            w.Add("Puddles in Tunnels", DungeonPrimitive.Puddle, Way, Cave, 0.4f, 1, 2, 2f);

            // Camps: everything lies round the fire.
            w.For = Mines | DungeonTypeMask.DragonsDen | DungeonTypeMask.OvergrownRuins | DungeonTypeMask.ChasmIslands;
            w.Add("Campfire", DungeonPrimitive.Campfire, Floor, Cave, 0.22f, light: true);
            w.Add("Bedrolls round the Fire", DungeonPrimitive.Bedroll, Round, Any, 0.9f, 1, 3, how: Evenly, around: "Campfire");
            w.Add("Tent by the Fire", DungeonPrimitive.Tent, Round, Any, 0.4f, how: Evenly, around: "Campfire");
            w.Add("Logs to Sit On", DungeonPrimitive.TreeStump, Round, Any, 0.5f, 1, 2, how: Evenly, around: "Campfire");
            w.Add("Packs by the Fire", DungeonPrimitive.LostPack, Round, Any, 0.6f, how: Loose, around: "Campfire");
            w.Add("Wood for the Fire", DungeonPrimitive.Firewood, Round, Any, 0.45f, how: Evenly, around: "Campfire");
            w.Add("Lantern by the Bedroll", DungeonPrimitive.Lantern, Round, Any, 0.25f, how: Loose, around: "Bedrolls round the Fire", light: true);
        }

        // ------------------------------------------------------------------ the kinds of dungeon

        private static void Cathedral(Writer w)
        {
            w.For = DungeonTypeMask.Cathedral;
            w.Add("Stained Glass", DungeonPrimitive.StainedGlass, Walls, Built, 0.6f, 2, 4, 1.5f, how: Evenly);
            w.Add("Pipe Organ", DungeonPrimitive.PipeOrgan, Walls, new Rooms("Chapel", AreaRole.Shrine, AreaRole.Throne), 0.55f);
            w.Add("Choir Stalls", DungeonPrimitive.ChoirStalls, Walls, new Rooms("Chapel", AreaRole.Shrine, AreaRole.Throne), 0.6f, 2, 4);
            w.Add("Confessionals", DungeonPrimitive.Confessional, Walls, Chapel, 0.5f);
            w.Add("Reliquaries", DungeonPrimitive.Reliquary, Walls, new Rooms("Chapel", AreaRole.Shrine, AreaRole.Treasure, AreaRole.Vault, AreaRole.Gallery, AreaRole.Crypt), 0.55f, 1, 2);
            w.Add("Angels at the Altar", DungeonPrimitive.AngelStatue, Pair, Chapel, 0.5f, 2, 2);
            w.Add("Hall Angels", DungeonPrimitive.AngelStatue, Corners, Built, 0.3f, 2, 4);
            w.Add("Hall Candelabra", DungeonPrimitive.Candelabrum, Walls, Built, 0.5f, 2, 4, how: Evenly, light: true);
            w.Add("Hall Votive Candles", DungeonPrimitive.VotiveCandles, Walls, Built, 0.25f, light: true);
            w.Add("Censers", DungeonPrimitive.HangingCenser, Floor, Built, 0.4f, 1, 3);
            w.Add("Hall Tapestries of the Saints", DungeonPrimitive.Tapestry, Walls, Built, 0.35f, 1, 3, how: Evenly);
            w.Add("Gargoyles", DungeonPrimitive.Gargoyle, Walls, Built, 0.25f, 2, 4, how: Evenly);
            w.Add("Hall Offering Box", DungeonPrimitive.OfferingBox, Walls, Built, 0.15f);
            w.Add("Fallen Bell", DungeonPrimitive.ChurchBell, Floor, new Rooms("Collapsed, Storeroom, Workshop"), 0.35f);
            w.Add("Hall Mourners", DungeonPrimitive.MournerStatue, Corners, Built, 0.12f, 1, 2);
            w.Add("Carpet along Corridors", DungeonPrimitive.Carpet, Way, Built, 0.6f, how: InRow);
            w.Add("Windows along Corridors", DungeonPrimitive.StainedGlass, Passage, Built, 0.6f, apart: 7f);
            w.Add("Tapestries along the Cloister", DungeonPrimitive.Tapestry, Passage, Built, 0.45f, apart: 12f);
            w.Add("Candelabra along Corridors", DungeonPrimitive.Candelabrum, Passage, Built, 0.5f, apart: 10f, light: true);
            w.Add("Angels along Corridors", DungeonPrimitive.AngelStatue, Passage, Built, 0.35f, apart: 17f);
            w.Add("Benches along Corridors", DungeonPrimitive.Bench, Passage, Built, 0.35f, apart: 15f);
            w.Add("Pages of a Hymn Book", DungeonPrimitive.LoosePapers, Floor, Built, 0.12f, 1, 2);
            w.Add("Hall Mosaics", DungeonPrimitive.FloorMosaic, Middle, Built, 0.55f).Scale = Large;
            w.Add("Hall Pews", DungeonPrimitive.Bench, Aisle, Halls, 0.4f, 4, 8, 3f);
            w.Add("Hall Font", DungeonPrimitive.BaptismalFont, Middle, Halls, 0.2f);
            w.Add("Hall Pulpit", DungeonPrimitive.Pulpit, Walls, Halls, 0.25f);
            w.Add("Hall Prayer Candles", DungeonPrimitive.Candles, Floor, Built, 0.25f, 1, 3, light: true);
        }

        private static void Crypt(Writer w)
        {
            w.For = DungeonTypeMask.Crypt;
            w.Add("Hall Coffins", DungeonPrimitive.Coffin, Walls, Built, 0.3f, 1, 2);
            w.Add("Hall Leaning Coffins", DungeonPrimitive.UprightCoffin, Walls, Built, 0.3f, 1, 2);
            w.Add("Gravestones", DungeonPrimitive.Headstone, Walls, Built, 0.35f, 2, 4);
            w.Add("Graves", DungeonPrimitive.GraveMound, Aisle, new Rooms(ZoneMask.All, "Burial, Collapsed", AreaRole.Crypt), 0.35f, 2, 4);
            w.Add("Hall Skulls", DungeonPrimitive.SkullPile, Corners, Built, 0.5f, 1, 3);
            w.Add("Hall Mourners of the Crypt", DungeonPrimitive.MournerStatue, Corners, Built, 0.3f, 1, 2);
            w.Add("Hall Skeletons in Chains", DungeonPrimitive.ChainedSkeleton, Walls, Built, 0.18f, 1, 2);
            w.Add("Crypt Candles", DungeonPrimitive.Candles, Floor, Built, 0.5f, 1, 3, light: true);
            w.Add("Crypt Cobwebs", DungeonPrimitive.Cobweb, Corners, Built, 0.5f, 1, 3, height: 1.7f);
            w.Add("Hall Obelisks", DungeonPrimitive.Obelisk, Pair, Built, 0.1f, 2, 2);
            w.Add("Coffins along Corridors", DungeonPrimitive.UprightCoffin, Passage, Built, 0.5f, apart: 11f);
            w.Add("Burial Shelves along Corridors", DungeonPrimitive.BurialShelf, Passage, Built, 0.35f, apart: 13f);
            w.Add("Skulls along Corridors", DungeonPrimitive.SkullPile, Passage, Built, 0.35f, apart: 13f);
            w.Add("Grave Lights along Corridors", DungeonPrimitive.GraveLantern, Passage, Built, 0.45f, apart: 9f, light: true);
            w.Add("Skeletons along Corridors", DungeonPrimitive.ChainedSkeleton, Passage, Built, 0.25f, apart: 20f);
            w.Add("Gravestones in Caves", DungeonPrimitive.Headstone, Floor, Cave, 0.6f, 2, 4, 1f);
            w.Add("Crypt Mosaic", DungeonPrimitive.FloorMosaic, Middle, Built, 0.2f).Scale = Large;
        }

        private static void Fortress(Writer w)
        {
            w.For = DungeonTypeMask.Fortress;
            w.Add("Hall Standards", DungeonPrimitive.Standard, Pair, Built, 0.35f, 2, 2);
            w.Add("Hall Shields of the Garrison", DungeonPrimitive.WallShield, Walls, Built, 0.45f, 2, 4, how: Evenly);
            w.Add("Hall Weapons", DungeonPrimitive.WallWeapons, Walls, Built, 0.35f, 1, 2);
            w.Add("Hall Spear Racks", DungeonPrimitive.SpearRack, Walls, Built, 0.2f);
            w.Add("Hall Weapon Barrels", DungeonPrimitive.WeaponBarrel, Corners, Built, 0.25f, 1, 2);
            w.Add("Hall Trophies", DungeonPrimitive.HuntingTrophy, Walls, new Rooms(Indoors, "Dining, Guardroom", AreaRole.Throne, AreaRole.Rest), 0.45f, 1, 3);
            w.Add("Ballista", DungeonPrimitive.Ballista, Floor, new Rooms(Indoors, "Storeroom, Workshop", AreaRole.None, AreaRole.Armory), 0.18f);
            w.Add("Shot for the Ballista", DungeonPrimitive.StoneShot, Round, Any, 0.85f, 1, 2, how: Loose, around: "Ballista");
            w.Add("Bolts for the Ballista", DungeonPrimitive.WeaponBarrel, Round, Any, 0.6f, how: InRow, around: "Ballista");
            w.Add("Stone Shot", DungeonPrimitive.StoneShot, Corners, Built, 0.2f, 1, 2);
            w.Add("Barricades", DungeonPrimitive.Barricade, Floor, new Rooms(Indoors, "Guardroom", AreaRole.None, AreaRole.StairsUp, AreaRole.StairsDown, AreaRole.Ambush), 0.2f, 1, 2);
            w.Add("Training Dummies", DungeonPrimitive.TrainingDummy, Walls, new Rooms(Indoors, "", AreaRole.None, AreaRole.Barracks), 0.15f, 1, 3);
            w.Add("Training Targets", DungeonPrimitive.ArcheryTarget, Back, new Rooms(Indoors, "", AreaRole.None, AreaRole.Barracks), 0.12f, 1, 2);
            w.Add("War Drums", DungeonPrimitive.WarDrum, Corners, new Rooms(Indoors, "Guardroom", AreaRole.None, AreaRole.Throne, AreaRole.Barracks, AreaRole.MiniBoss), 0.2f, 1, 2);
            w.Add("Garrison Tapestries", DungeonPrimitive.Tapestry, Walls, Built, 0.15f, 1, 2);
            w.Add("Shields along the Walls", DungeonPrimitive.WallShield, Passage, Built, 0.5f, apart: 10f);
            w.Add("Weapons along the Walls", DungeonPrimitive.WallWeapons, Passage, Built, 0.4f, apart: 14f);
            w.Add("Standards along Corridors", DungeonPrimitive.Standard, Passage, Built, 0.35f, apart: 15f);
            w.Add("Spear Racks along Corridors", DungeonPrimitive.SpearRack, Passage, Built, 0.35f, apart: 17f);
            w.Add("Stone Shot along Corridors", DungeonPrimitive.StoneShot, Passage, Built, 0.2f, apart: 22f);
            w.Add("Barricades in Corridors", DungeonPrimitive.Barricade, Passage, Built, 0.15f, apart: 26f);
            w.Add("Drains", DungeonPrimitive.DrainGrate, Way, Built, 0.2f);
            w.Add("Mosaic of the Garrison", DungeonPrimitive.FloorMosaic, Middle, new Rooms(Indoors, "", AreaRole.None, AreaRole.Throne, AreaRole.Entrance, AreaRole.Boss), 0.15f).Scale = Large;
        }

        private static void Prison(Writer w)
        {
            w.For = DungeonTypeMask.Prison;
            w.Add("Cages over the Hall", DungeonPrimitive.HangingCage, Floor, Built, 0.3f, 1, 2);
            w.Add("Shackles in the Hall", DungeonPrimitive.WallShackles, Walls, Built, 0.35f, 1, 3);
            w.Add("Skeletons in the Hall", DungeonPrimitive.ChainedSkeleton, Walls, Built, 0.18f, 1, 2);
            w.Add("Pillory in the Hall", DungeonPrimitive.Stocks, Floor, Built, 0.14f);
            w.Add("Chopping Block", DungeonPrimitive.ChoppingBlock, Floor, Built, 0.08f);
            w.Add("Straw in the Hall", DungeonPrimitive.StrewnStraw, Floor, Built, 0.45f, 1, 3);
            w.Add("Blood in the Hall", DungeonPrimitive.BloodStain, Floor, Built, 0.22f, 1, 2);
            w.Add("Chains in the Hall", DungeonPrimitive.BallAndChain, Floor, Built, 0.2f);
            w.Add("Drains in the Hall", DungeonPrimitive.DrainGrate, Floor, Built, 0.3f, 1, 2);
            w.Add("Notices in the Hall", DungeonPrimitive.Posters, Walls, Built, 0.2f);
            w.Add("Shackles along Corridors", DungeonPrimitive.WallShackles, Passage, Built, 0.5f, apart: 10f);
            w.Add("Notices along Corridors", DungeonPrimitive.Posters, Passage, Built, 0.4f, apart: 15f);
            w.Add("Prisoners along Corridors", DungeonPrimitive.ChainedSkeleton, Passage, Built, 0.3f, apart: 22f);
            w.Add("Buckets along Corridors", DungeonPrimitive.Bucket, Passage, Built, 0.35f, apart: 16f);
            w.Add("Straw in Corridors", DungeonPrimitive.StrewnStraw, Way, Built, 0.35f, 1, 2);
            w.Add("Drains in Corridors", DungeonPrimitive.DrainGrate, Way, Built, 0.35f, 1, 2);
        }

        private static void Labyrinth(Writer w)
        {
            w.For = DungeonTypeMask.Labyrinth;
            w.Add("Minotaurs", DungeonPrimitive.MinotaurStatue, Pair, Built, 0.35f, 2, 2);
            w.Add("Beasts of Stone", DungeonPrimitive.BeastStatue, Corners, Built, 0.3f, 1, 2);
            w.Add("Broken Columns", DungeonPrimitive.BrokenColumn, Floor, Built, 0.4f, 1, 3);
            w.Add("Fallen Columns", DungeonPrimitive.FallenColumn, Floor, Built, 0.25f);
            w.Add("Mirrors", DungeonPrimitive.StandingMirror, Walls, Built, 0.3f, 1, 2);
            w.Add("Sundial", DungeonPrimitive.Sundial, Middle, Built, 0.12f);
            w.Add("Hourglass of the Maze", DungeonPrimitive.Hourglass, Middle, new Rooms("", AreaRole.Puzzle, AreaRole.Vault, AreaRole.Treasure), 0.3f);
            w.Add("A Thread through the Maze", DungeonPrimitive.RopeCoil, Floor, Built, 0.15f);
            w.Add("Jars in the Maze", DungeonPrimitive.Amphorae, Corners, Built, 0.3f, 1, 2);
            w.Add("Vines in the Maze", DungeonPrimitive.Vines, Walls, Built, 0.35f, 1, 3);
            w.Add("Bones at the End of the Way", DungeonPrimitive.SkullPile, DeadEnd, Any, 0.35f);
            w.Add("Minotaurs along Corridors", DungeonPrimitive.MinotaurStatue, Passage, Built, 0.3f, apart: 26f);
            w.Add("Mirrors along Corridors", DungeonPrimitive.StandingMirror, Passage, Built, 0.3f, apart: 24f);
            w.Add("Broken Columns along Corridors", DungeonPrimitive.BrokenColumn, Passage, Built, 0.35f, apart: 16f);
            w.Add("Vines along Corridors", DungeonPrimitive.Vines, Passage, Built, 0.5f, apart: 9f);
            w.Add("Gargoyles along Corridors", DungeonPrimitive.Gargoyle, Passage, Built, 0.3f, apart: 19f);
            w.Add("Blood in Corridors", DungeonPrimitive.BloodStain, Way, Built, 0.15f);
            w.Add("Mosaics of the Maze", DungeonPrimitive.FloorMosaic, Middle, Built, 0.45f).Scale = Large;
            w.Add("Arches of the Maze", DungeonPrimitive.BrokenArch, Floor, Built, 0.15f);
        }

        private static void SunkenTemple(Writer w)
        {
            w.For = DungeonTypeMask.SunkenTemple;
            w.Add("Statues of the Fish", DungeonPrimitive.FishStatue, Pair, Built, 0.35f, 2, 2);
            w.Add("Serpent Idols", DungeonPrimitive.SerpentIdol, Corners, Built, 0.25f, 1, 2);
            w.Add("Idol of the Temple", DungeonPrimitive.SerpentIdol, Pair, Chapel, 0.6f, 2, 2);
            w.Add("Shells", DungeonPrimitive.SeaShells, Floor, Any, 0.7f, 2, 4, 1f, 1.5f);
            w.Add("Coral", DungeonPrimitive.CoralReef, Walls, Any, 0.65f, 1, 3, 0.8f);
            w.Add("Seaweed", DungeonPrimitive.Seaweed, Walls, Any, 0.75f, 2, 5, 1.2f, 1.2f);
            w.Add("Giant Clams", DungeonPrimitive.GiantClam, Walls, Any, 0.3f, 1, 2);
            w.Add("Sunken Jars", DungeonPrimitive.Amphorae, Corners, Built, 0.5f, 1, 3);
            w.Add("Anchor", DungeonPrimitive.Anchor, Walls, Any, 0.15f);
            w.Add("Rowing Boat", DungeonPrimitive.Rowboat, Floor, Any, 0.14f);
            w.Add("Wall Fountains", DungeonPrimitive.WallFountain, Walls, Built, 0.35f, 1, 2);
            w.Add("Fishing Nets", DungeonPrimitive.FishingNet, Walls, Built, 0.3f, 1, 2);
            w.Add("Sunken Columns", DungeonPrimitive.BrokenColumn, Floor, Built, 0.3f, 1, 2);
            w.Add("Column on the Sea Floor", DungeonPrimitive.FallenColumn, Floor, Any, 0.2f);
            w.Add("Pools left by the Tide", DungeonPrimitive.Puddle, Floor, Built, 0.7f, 1, 3, 0.6f);
            w.Add("Statues along Corridors", DungeonPrimitive.FishStatue, Passage, Built, 0.35f, apart: 19f);
            w.Add("Fountains along Corridors", DungeonPrimitive.WallFountain, Passage, Built, 0.35f, apart: 20f);
            w.Add("Jars along Corridors", DungeonPrimitive.Amphorae, Passage, Built, 0.4f, apart: 14f);
            w.Add("Nets along Corridors", DungeonPrimitive.FishingNet, Passage, Built, 0.35f, apart: 17f);
            w.Add("Seaweed along Corridors", DungeonPrimitive.Seaweed, Passage, Any, 0.5f, apart: 8f);
            w.Add("Coral along Corridors", DungeonPrimitive.CoralReef, Passage, Any, 0.35f, apart: 12f);
            w.Add("Shells in Corridors", DungeonPrimitive.SeaShells, Way, Any, 0.5f, 1, 2);
            w.Add("Mosaics of the Temple", DungeonPrimitive.FloorMosaic, Middle, Built, 0.5f).Scale = Large;
            w.Add("Sunken Arch", DungeonPrimitive.BrokenArch, Floor, Any, 0.2f);
        }

        private static void VolcanicForge(Writer w)
        {
            w.For = DungeonTypeMask.VolcanicForge;
            w.Add("Furnace", DungeonPrimitive.Furnace, Back, Workshop, 0.85f, light: true);
            w.Add("Hall Furnace", DungeonPrimitive.Furnace, Walls, new Rooms(ZoneMask.All, "Storeroom", AreaRole.None, AreaRole.Armory, AreaRole.Laboratory), 0.3f, light: true);
            w.Add("Bellows by the Furnace", DungeonPrimitive.Bellows, Round, Any, 0.85f, how: InRow, around: "Furnace");
            w.Add("Coal for the Furnace", DungeonPrimitive.CoalHeap, Round, Any, 0.7f, how: Loose, around: "Furnace");
            w.Add("Trough by the Furnace", DungeonPrimitive.QuenchTrough, Round, Any, 0.5f, how: Loose, around: "Furnace");
            w.Add("Ingots by the Furnace", DungeonPrimitive.IngotStack, Round, Any, 0.65f, 1, 2, how: Loose, around: "Furnace");
            w.Add("Anvil before the Furnace", DungeonPrimitive.Anvil, Round, Any, 0.7f, how: Evenly, around: "Furnace");
            w.Add("Crucibles", DungeonPrimitive.Crucible, Floor, Any, 0.22f, light: true);
            w.Add("Chains over the Forge", DungeonPrimitive.HangingHooks, Floor, Built, 0.4f, 1, 3);
            w.Add("Forge Tools", DungeonPrimitive.ToolRack, Walls, Built, 0.35f, 1, 2);
            w.Add("Gearwheels", DungeonPrimitive.Gears, Walls, Built, 0.35f, 1, 2);
            w.Add("Ingots", DungeonPrimitive.IngotStack, Corners, Built, 0.35f, 1, 3);
            w.Add("Coal", DungeonPrimitive.CoalHeap, Corners, Any, 0.35f, 1, 2);
            w.Add("Ash", DungeonPrimitive.AshHeap, Floor, Any, 0.5f, 1, 3);
            w.Add("Scorched Floor", DungeonPrimitive.ScorchMarks, Floor, Any, 0.5f, 1, 3);
            w.Add("Obsidian", DungeonPrimitive.Obsidian, Walls, Any, 0.45f, 1, 3, 0.6f, 3f);
            w.Add("Grindstones", DungeonPrimitive.Grindstone, Floor, Built, 0.12f);
            w.Add("Gearwheels along Corridors", DungeonPrimitive.Gears, Passage, Built, 0.4f, apart: 15f);
            w.Add("Tools along Corridors", DungeonPrimitive.ToolRack, Passage, Built, 0.35f, apart: 16f);
            w.Add("Obsidian along Tunnels", DungeonPrimitive.Obsidian, Passage, Any, 0.35f, apart: 12f);
            w.Add("Ash in Corridors", DungeonPrimitive.AshHeap, Way, Any, 0.35f, 1, 2);
            w.Add("Scorched Corridors", DungeonPrimitive.ScorchMarks, Way, Any, 0.3f, 1, 2);
        }

        private static void FrozenDepths(Writer w)
        {
            w.For = DungeonTypeMask.FrozenDepths;
            w.Add("Icicles", DungeonPrimitive.Icicles, Floor, Any, 0.8f, 2, 4, 1.2f, 2f);
            w.Add("Frozen in the Ice", DungeonPrimitive.FrozenFigure, Walls, Any, 0.35f, 1, 2);
            w.Add("Snow", DungeonPrimitive.SnowHeap, Walls, Any, 0.75f, 2, 4, 1f, 1.8f);
            w.Add("Blocks of Ice", DungeonPrimitive.IceBlocks, Corners, Any, 0.4f, 1, 2);
            w.Add("Sleds", DungeonPrimitive.Sled, Walls, Any, 0.22f);
            w.Add("Drying Racks", DungeonPrimitive.DryingRack, Walls, Any, 0.2f);
            w.Add("Trophies of the Hunt", DungeonPrimitive.HuntingTrophy, Walls, Built, 0.2f, 1, 2);
            w.Add("Frozen Puddles", DungeonPrimitive.Puddle, Floor, Any, 0.5f, 1, 3);
            w.Add("Firewood against the Cold", DungeonPrimitive.Firewood, Walls, Living, 0.5f);
            w.Add("Snow in Corridors", DungeonPrimitive.SnowHeap, Passage, Any, 0.5f, apart: 8f);
            w.Add("Icicles in Corridors", DungeonPrimitive.Icicles, Way, Any, 0.6f, 1, 3);
            w.Add("Ice along Corridors", DungeonPrimitive.IceBlocks, Passage, Any, 0.3f, apart: 16f);
            w.Add("Frozen on their Way", DungeonPrimitive.FrozenFigure, Passage, Any, 0.25f, apart: 24f);
            w.Add("Snow on the Floor", DungeonPrimitive.SnowHeap, Floor, Any, 0.45f, 1, 3, 0.8f, 2.5f);
            w.Add("Lost in the Snow", DungeonPrimitive.LostPack, Walls, Any, 0.12f);
            w.Add("Skulls in the Ice", DungeonPrimitive.SkullPile, Walls, Any, 0.15f);
        }

        private static void OvergrownRuins(Writer w)
        {
            w.For = DungeonTypeMask.OvergrownRuins;
            w.Add("Overgrown Statues", DungeonPrimitive.IvyStatue, Corners, Built, 0.4f, 1, 2);
            w.Add("Curtains of Vines", DungeonPrimitive.VineCurtain, Floor, Any, 0.4f, 1, 3);
            w.Add("Ivy on the Walls", DungeonPrimitive.Vines, Walls, Built, 0.7f, 1, 4, 0.8f);
            w.Add("Ferns", DungeonPrimitive.Ferns, Floor, Any, 0.8f, 2, 4, 1.5f, 1.3f);
            w.Add("Wild Flowers", DungeonPrimitive.WildFlowers, Floor, Any, 0.7f, 1, 4, 1.2f, 1.3f);
            w.Add("Tall Grass", DungeonPrimitive.TallGrass, Floor, Any, 0.8f, 2, 5, 2f, 1.2f);
            w.Add("Bushes", DungeonPrimitive.Bush, Walls, Any, 0.55f, 1, 3, 0.6f);
            w.Add("Young Trees", DungeonPrimitive.YoungTree, Floor, Any, 0.4f, 1, 2, 0.4f, 4f);
            w.Add("Fallen Logs", DungeonPrimitive.FallenLog, Floor, Any, 0.22f);
            w.Add("Tree Stumps", DungeonPrimitive.TreeStump, Floor, Any, 0.2f);
            w.Add("Columns in the Green", DungeonPrimitive.BrokenColumn, Floor, Built, 0.4f, 1, 3);
            w.Add("Fallen Columns in the Green", DungeonPrimitive.FallenColumn, Floor, Built, 0.25f);
            w.Add("Overgrown Sundial", DungeonPrimitive.Sundial, Middle, Built, 0.08f);
            w.Add("Roots through the Ceiling", DungeonPrimitive.HangingRoots, Floor, Built, 0.35f, 1, 2);
            w.Add("Moss on the Floor", DungeonPrimitive.MossPatch, Floor, Built, 0.7f, 1, 3, 1f);
            w.Add("Dry Leaves", DungeonPrimitive.FallenLeaves, Floor, Built, 0.7f, 1, 3, 1f);
            w.Add("Ivy along Corridors", DungeonPrimitive.Vines, Passage, Any, 0.65f, apart: 6f);
            w.Add("Bushes along Corridors", DungeonPrimitive.Bush, Passage, Any, 0.3f, apart: 14f);
            w.Add("Ferns in Corridors", DungeonPrimitive.Ferns, Way, Any, 0.6f, 1, 2, 2f);
            w.Add("Grass in Corridors", DungeonPrimitive.TallGrass, Way, Any, 0.6f, 1, 2, 3f);
            w.Add("Leaves in Corridors", DungeonPrimitive.FallenLeaves, Way, Built, 0.5f, 1, 2);
            w.Add("Vines across Corridors", DungeonPrimitive.VineCurtain, Way, Any, 0.3f);
            w.Add("Mosaics under the Leaves", DungeonPrimitive.FloorMosaic, Middle, Built, 0.35f).Scale = Large;
            w.Add("Arches in the Green", DungeonPrimitive.BrokenArch, Floor, Any, 0.35f, 1, 2, 0f, 5f);
        }

        private static void Tower(Writer w)
        {
            w.For = DungeonTypeMask.Tower;
            w.Add("Wizard's Desk", DungeonPrimitive.Desk, Walls, new Rooms(Indoors, "", AreaRole.None, AreaRole.Shrine), 0.35f);
            w.Add("Wizard's Trunks", DungeonPrimitive.Trunk, Walls, Built, 0.3f, 1, 2);
            w.Add("Wizard's Charts", DungeonPrimitive.StarChart, Walls, Built, 0.4f, 1, 2);
            w.Add("Wizard's Scrolls", DungeonPrimitive.ScrollRack, Walls, Built, 0.25f);
            w.Add("Wizard's Potions", DungeonPrimitive.PotionShelf, Walls, Built, 0.3f, 1, 2);
            w.Add("Wizard's Books", DungeonPrimitive.WallShelf, Walls, Built, 0.35f, 1, 2);
            w.Add("Wizard's Crystal Ball", DungeonPrimitive.CrystalBall, Floor, Built, 0.18f, light: true);
            w.Add("Wizard's Telescope", DungeonPrimitive.Telescope, Floor, Built, 0.18f);
            w.Add("Wizard's Orrery", DungeonPrimitive.Orrery, Floor, Built, 0.18f);
            w.Add("Wizard's Globe", DungeonPrimitive.Globe, Corners, Built, 0.2f);
            w.Add("Wizard's Owl", DungeonPrimitive.OwlPerch, Walls, Built, 0.25f);
            w.Add("Wizard's Broom", DungeonPrimitive.Broom, Walls, Built, 0.2f);
            w.Add("Wizard's Papers", DungeonPrimitive.LoosePapers, Floor, Built, 0.35f, 1, 2);
            w.Add("Wizard's Candelabra", DungeonPrimitive.Candelabrum, Corners, Built, 0.35f, 1, 2, light: true);
            w.Add("Tower Tapestries", DungeonPrimitive.Tapestry, Walls, Built, 0.3f, 1, 2);
            w.Add("Tower Wall Candles", DungeonPrimitive.WallSconce, Walls, Built, 0.35f, 2, 3, how: Evenly, light: true);
            w.Add("Tower Hourglass", DungeonPrimitive.Hourglass, Corners, Built, 0.08f);
            w.Add("Carpet in the Tower", DungeonPrimitive.Carpet, Way, Built, 0.4f, how: InRow);
            w.Add("Charts along Corridors", DungeonPrimitive.StarChart, Passage, Built, 0.3f, apart: 12f);
            w.Add("Tower Tapestries along Corridors", DungeonPrimitive.Tapestry, Passage, Built, 0.35f, apart: 11f);
            w.Add("Tower Mosaic", DungeonPrimitive.FloorMosaic, Middle, Built, 0.4f).Scale = Large;
        }

        private static void Undercity(Writer w)
        {
            w.For = DungeonTypeMask.Undercity;
            Rooms street = new Rooms("Street, Plaza"), alley = new Rooms("Street"), plaza = new Rooms("Plaza");
            w.Add("Signposts", DungeonPrimitive.Signpost, Floor, street, 0.6f, 1, 1, 0.2f, 8f);
            w.Add("Washing Lines", DungeonPrimitive.LaundryLine, Walls, street, 0.7f, 1, 2, 0.4f, 6f);
            w.Add("Notice Boards", DungeonPrimitive.NoticeBoard, Walls, street, 0.6f, 1, 1, 0.2f, 9f);
            w.Add("Water Pumps", DungeonPrimitive.WaterPump, Walls, street, 0.5f, 1, 1, 0.15f, 10f);
            w.Add("Troughs", DungeonPrimitive.Trough, Walls, street, 0.5f, 1, 1, 0.3f, 7f);
            w.Add("Goods for Sale", DungeonPrimitive.FruitCrates, Walls, street, 0.8f, 1, 3, 0.8f, 3f);
            w.Add("Cloth for Sale", DungeonPrimitive.ClothBales, Walls, street, 0.6f, 1, 2, 0.3f, 4f, Loose);
            w.Add("Baskets in the Street", DungeonPrimitive.Baskets, Walls, street, 0.7f, 1, 3, 0.5f, 3f, Loose);
            w.Add("Handcarts", DungeonPrimitive.Handcart, Walls, street, 0.6f, 1, 2, 0.2f, 6f);
            w.Add("Hay in the Street", DungeonPrimitive.HayBale, Walls, street, 0.5f, 1, 2, 0.3f, 4f, Loose);
            w.Add("Firewood in the Street", DungeonPrimitive.Firewood, Walls, street, 0.5f, 1, 2, 0.3f, 5f);
            w.Add("Ladders in the Street", DungeonPrimitive.Ladder, Walls, alley, 0.5f, 1, 2, 0.2f, 7f);
            w.Add("Buckets in the Street", DungeonPrimitive.Bucket, Walls, street, 0.6f, 1, 2, 0.3f, 4f);
            w.Add("Street Benches", DungeonPrimitive.Bench, Walls, street, 0.6f, 1, 2, 0.4f, 6f, Loose);
            w.Add("Plants before the Houses", DungeonPrimitive.Planter, Walls, street, 0.6f, 1, 3, 0.4f, 5f, Loose);
            w.Add("Street Stools", DungeonPrimitive.Stool, Walls, plaza, 0.6f, 1, 3, 0f, 2f);
            w.Add("Street Drains", DungeonPrimitive.DrainGrate, Floor, street, 0.9f, 1, 3, 0.7f, 6f);
            w.Add("Street Straw", DungeonPrimitive.StrewnStraw, Floor, street, 0.7f, 1, 3, 0.6f, 4f);
            w.Add("Street Puddles", DungeonPrimitive.Puddle, Floor, street, 0.8f, 1, 3, 0.8f, 4f);
            w.Add("Bills on the Walls", DungeonPrimitive.Posters, Walls, street, 0.8f, 1, 3, 0.7f, 5f);
            w.Add("Street Wall Lamps", DungeonPrimitive.WallSconce, Walls, street, 0.7f, 2, 4, 0.8f, 5f, Evenly, light: true);
            w.Add("Green on the Houses", DungeonPrimitive.Vines, Walls, street, 0.6f, 1, 3, 0.5f, 4f);
            w.Add("Drinking Fountains", DungeonPrimitive.WallFountain, Walls, street, 0.3f, 1, 1, 0f, 12f);
            w.Add("Shop Counters", DungeonPrimitive.Counter, Walls, new Rooms(Indoors, "", AreaRole.None), 0.3f);
            w.Add("Shop Shelves", DungeonPrimitive.WallShelf, Walls, new Rooms(Indoors, "", AreaRole.None), 0.3f, 1, 2);
            w.Add("Weeds in the Ruins", DungeonPrimitive.TallGrass, Floor, new Rooms("Ruin"), 0.8f, 2, 4, 2f, 1.4f);
            w.Add("Ferns in the Ruins", DungeonPrimitive.Ferns, Floor, new Rooms("Ruin"), 0.6f, 1, 3, 1f, 1.5f);
            w.Add("Crates in the Ruins", DungeonPrimitive.BrokenCrate, Floor, new Rooms("Ruin"), 0.5f, 1, 2);
            w.Add("Arch in the Ruins", DungeonPrimitive.BrokenArch, Floor, new Rooms("Ruin"), 0.5f);
            w.Add("Plaza Mosaic", DungeonPrimitive.FloorMosaic, Floor, plaza, 0.6f).Scale = Large;
        }

        private static void FungalHive(Writer w)
        {
            w.For = DungeonTypeMask.FungalHive;
            w.Add("Hive Shelf Fungus", DungeonPrimitive.ShelfFungus, Walls, Any, 0.7f, 1, 3, 1f);
            w.Add("Spore Pods", DungeonPrimitive.SporePod, Walls, Any, 0.6f, 1, 3, 0.8f, 2.5f);
            w.Add("Tendrils", DungeonPrimitive.Tendrils, Floor, Any, 0.65f, 1, 3, 1f, 2.5f);
            w.Add("Cocoons", DungeonPrimitive.Cocoon, Walls, Any, 0.45f, 1, 2, 0.6f, 2.5f);
            w.Add("Slime", DungeonPrimitive.SlimePool, Floor, Any, 0.55f, 1, 2, 0.8f, 3f);
            w.Add("Polyps", DungeonPrimitive.Polyps, Walls, Any, 0.6f, 1, 3, 1f, 2f);
            w.Add("Honeycombs", DungeonPrimitive.Honeycomb, Walls, Any, 0.45f, 1, 2, 0.4f);
            w.Add("Hive Mushrooms", DungeonPrimitive.Mushroom, Walls, Any, 0.7f, 2, 4, 1.5f, 1.3f);
            w.Add("Hive Glowcaps", DungeonPrimitive.Glowcaps, Floor, Any, 0.45f, 1, 3, 0.7f, 2.5f);
            w.Add("Hive Nightcaps", DungeonPrimitive.Nightcaps, Floor, Any, 0.35f, 1, 2, 0.5f, 3f);
            w.Add("Hive Giantcaps", DungeonPrimitive.Giantcaps, Floor, Any, 0.3f, 1, 2, 0.4f, 4f);
            w.Add("Widow's Lace in the Hive", DungeonPrimitive.WidowsLace, Floor, Any, 0.3f, 1, 2, 0.4f, 4f);
            w.Add("Glimmer Moss in the Hive", DungeonPrimitive.GlimmerMoss, Walls, Any, 0.3f, 1, 2, 0.4f);
            w.Add("Hive Webs", DungeonPrimitive.Cobweb, Corners, Any, 0.4f, 1, 3, height: 2f);
            w.Add("Those the Hive Took", DungeonPrimitive.LostAdventurer, Walls, Any, 0.12f);
            w.Add("Fungus along Tunnels", DungeonPrimitive.ShelfFungus, Passage, Any, 0.5f, apart: 7f);
            w.Add("Polyps along Tunnels", DungeonPrimitive.Polyps, Passage, Any, 0.45f, apart: 9f);
            w.Add("Hive Mushrooms along Tunnels", DungeonPrimitive.Mushroom, Passage, Any, 0.6f, apart: 5f);
            w.Add("Cocoons along Tunnels", DungeonPrimitive.Cocoon, Passage, Any, 0.3f, apart: 13f);
            w.Add("Honeycombs along Tunnels", DungeonPrimitive.Honeycomb, Passage, Any, 0.3f, apart: 13f);
            w.Add("Tendrils in Tunnels", DungeonPrimitive.Tendrils, Way, Any, 0.5f, 1, 2);
            w.Add("Slime in Tunnels", DungeonPrimitive.SlimePool, Way, Any, 0.4f, 1, 2);
            w.Add("Hive Moss", DungeonPrimitive.MossPatch, Floor, Any, 0.5f, 1, 3, 0.8f);
            w.Add("Skulls in the Hive", DungeonPrimitive.SkullPile, Walls, Any, 0.15f);
        }

        private static void ChasmIslands(Writer w)
        {
            w.For = DungeonTypeMask.ChasmIslands;
            w.Add("Posts and Ropes", DungeonPrimitive.RopePost, Floor, Any, 0.45f, 1, 2, 0.4f, 3f);
            w.Add("Wind Chimes", DungeonPrimitive.WindChimes, Floor, Any, 0.4f, 1, 1, 0.3f, 5f);
            w.Add("Flags in the Wind", DungeonPrimitive.PrayerFlags, Floor, Any, 0.45f, 1, 1, 0.5f, 4f);
            w.Add("Cairns", DungeonPrimitive.Cairn, Floor, Any, 0.55f, 1, 2, 0.4f, 3f);
            w.Add("Standing Stones", DungeonPrimitive.Menhir, Floor, Any, 0.45f, 1, 2, 0.5f, 3f);
            w.Add("Trees in the Wind", DungeonPrimitive.WindTree, Floor, Any, 0.45f, 1, 2, 0.6f, 4f);
            w.Add("Rocks in the Air", DungeonPrimitive.FloatingRocks, Floor, Any, 0.45f, 1, 2, 0.5f, 3f);
            w.Add("Island Grass", DungeonPrimitive.TallGrass, Floor, Any, 0.75f, 2, 4, 2f, 1.3f);
            w.Add("Island Flowers", DungeonPrimitive.WildFlowers, Floor, Any, 0.5f, 1, 3, 1f, 1.5f);
            w.Add("Island Ferns", DungeonPrimitive.Ferns, Floor, Any, 0.4f, 1, 3, 0.8f, 1.5f);
            w.Add("Island Mushrooms", DungeonPrimitive.Mushroom, Floor, Any, 0.4f, 1, 3, 0.8f, 1.5f);
            w.Add("Island Leaves", DungeonPrimitive.FallenLeaves, Floor, Any, 0.35f, 1, 2, 0.5f);
            w.Add("Island Lanterns", DungeonPrimitive.Lantern, Floor, Any, 0.35f, 1, 1, 0.4f, 5f, light: true);
            w.Add("Island Roots", DungeonPrimitive.TreeStump, Floor, Any, 0.15f);
            w.Add("Island Moss", DungeonPrimitive.MossPatch, Floor, Any, 0.6f, 1, 3, 1f, 1.8f);
            w.Add("Island Bushes", DungeonPrimitive.Bush, Floor, Any, 0.35f, 1, 2, 0.5f, 2.5f);
            w.Add("Island Arch", DungeonPrimitive.BrokenArch, Floor, Any, 0.2f);
            w.Add("Island Steps", DungeonPrimitive.FloatingSteps, Floor, Any, 0.12f, light: true);
        }

        private static void DragonsDen(Writer w)
        {
            w.For = DungeonTypeMask.DragonsDen;
            Rooms den = new Rooms("Den"), nest = new Rooms("Den", AreaRole.Nest, AreaRole.MiniBoss);
            w.Add("Stolen Treasure", DungeonPrimitive.TreasureHeap, Walls, Any, 0.3f, 1, 2, 0f, 4f);
            w.Add("Treasure of the Den", DungeonPrimitive.TreasureHeap, Walls, den, 1f, 3, 6, 0.6f, 4f);
            w.Add("Hills of Gold", DungeonPrimitive.TreasureHeap, Floor, den, 1f, 2, 4, 0.5f, 5f);
            w.Add("Gold on the Ground", DungeonPrimitive.GoldPile, Floor, Any, 0.25f, 1, 2);
            w.Add("Dragon Skulls", DungeonPrimitive.DragonSkull, Floor, Any, 0.16f);
            w.Add("Dragon Eggs", DungeonPrimitive.DragonEggs, Walls, nest, 0.85f, 1, 3, 0.2f, 5f);
            w.Add("Melted Armour", DungeonPrimitive.MeltedArmor, Floor, Any, 0.5f, 1, 2, 0.5f, 3f);
            w.Add("Scorched Ground", DungeonPrimitive.ScorchMarks, Floor, Any, 0.65f, 1, 3, 0.8f, 3f);
            w.Add("Claw Marks", DungeonPrimitive.ClawMarks, Walls, Any, 0.55f, 1, 3, 0.4f);
            w.Add("Ashes", DungeonPrimitive.AshHeap, Floor, Any, 0.55f, 1, 3, 0.6f, 2.5f);
            w.Add("Skulls of the Bold", DungeonPrimitive.SkullPile, Walls, Any, 0.35f, 1, 2);
            w.Add("Those who Came for the Gold", DungeonPrimitive.LostAdventurer, Walls, Any, 0.3f, 1, 2);
            w.Add("Weapons of the Bold", DungeonPrimitive.DroppedWeapons, Floor, Any, 0.35f, 1, 2);
            w.Add("Volcanic Glass", DungeonPrimitive.Obsidian, Walls, Any, 0.35f, 1, 2, 0.4f, 3f);
            w.Add("Claw Marks along Tunnels", DungeonPrimitive.ClawMarks, Passage, Any, 0.45f, apart: 9f);
            w.Add("Scorched Tunnels", DungeonPrimitive.ScorchMarks, Way, Any, 0.5f, 1, 2);
            w.Add("Ashes in Tunnels", DungeonPrimitive.AshHeap, Way, Any, 0.4f, 1, 2);
            w.Add("Skulls along Tunnels", DungeonPrimitive.SkullPile, Passage, Any, 0.3f, apart: 13f);
        }

        private static void AstralVoid(Writer w)
        {
            w.For = DungeonTypeMask.AstralVoid;
            w.Add("Star Crystals", DungeonPrimitive.StarCrystal, Floor, Any, 0.55f, 1, 2, 0.5f, 3f, light: true);
            w.Add("Rocks without Weight", DungeonPrimitive.FloatingRocks, Floor, Any, 0.55f, 1, 2, 0.8f, 3f);
            w.Add("Cubes without Weight", DungeonPrimitive.FloatingCube, Floor, Any, 0.45f, 1, 2, 0.4f, 3f);
            w.Add("Pillars of the Moon", DungeonPrimitive.MoonPillar, Floor, Any, 0.55f, 1, 3, 0.4f, 3f);
            w.Add("Great Hourglass", DungeonPrimitive.Hourglass, Floor, Any, 0.25f);
            w.Add("Rifts", DungeonPrimitive.Rift, Floor, Any, 0.25f, light: true);
            w.Add("Constellations", DungeonPrimitive.Constellation, Floor, Any, 0.6f, 1, 2, 0.4f, 4f);
            w.Add("Orrery", DungeonPrimitive.Orrery, Floor, Any, 0.15f);
            w.Add("Telescope to Nowhere", DungeonPrimitive.Telescope, Floor, Any, 0.15f);
            w.Add("Mirror to Elsewhere", DungeonPrimitive.StandingMirror, Floor, Any, 0.18f);
            w.Add("Globe of a Lost World", DungeonPrimitive.Globe, Floor, Any, 0.12f);
            w.Add("Fallen Stars", DungeonPrimitive.Meteorite, Floor, Any, 0.4f, 1, 1, 0.3f, 5f, light: true);
            w.Add("Steps to Nowhere", DungeonPrimitive.FloatingSteps, Floor, Any, 0.4f, 1, 1, 0.3f, 5f, light: true);
            w.Add("Arches to Nowhere", DungeonPrimitive.BrokenArch, Floor, Any, 0.35f, 1, 1, 0.3f, 5f);
            w.Add("Mosaics of the Stars", DungeonPrimitive.FloorMosaic, Middle, Any, 0.45f).Scale = Large;
            w.Add("Circles of Power", DungeonPrimitive.MagicCircle, Floor, Any, 0.25f, light: true);
            w.Add("Columns of a Lost Hall", DungeonPrimitive.BrokenColumn, Floor, Any, 0.5f, 1, 3, 0.5f, 3f);
            w.Add("Fallen Columns of a Lost Hall", DungeonPrimitive.FallenColumn, Floor, Any, 0.25f);
            w.Add("Runestones of the Void", DungeonPrimitive.Runestone, Floor, Any, 0.4f, 1, 2, 0.4f, 3f);
            w.Add("Crystals of the Void", DungeonPrimitive.CrystalCluster, Floor, Any, 0.55f, 1, 3, 0.8f, 3f);
            w.Add("Angels of the Void", DungeonPrimitive.AngelStatue, Floor, Any, 0.2f);
            w.Add("Chimes without Wind", DungeonPrimitive.WindChimes, Floor, Any, 0.25f);
            w.Add("Candles in the Void", DungeonPrimitive.Candles, Floor, Any, 0.4f, 1, 3, light: true);
            w.Add("Papers without Weight", DungeonPrimitive.LoosePapers, Floor, Any, 0.35f, 1, 2);
            w.Add("Book at the End of the World", DungeonPrimitive.FloatingBook, Floor, Any, 0.25f, light: true);
            w.Add("Plinths in the Void", DungeonPrimitive.StonePlinth, Floor, Any, 0.4f, 1, 2);
            w.Top("Figures of Another World", DungeonPrimitive.Statuette, Any, 0.45f, on: "StonePlinth");
            w.Top("Books of Another World", DungeonPrimitive.TableBooks, Any, 0.35f, on: "StonePlinth");
        }
    }
}
