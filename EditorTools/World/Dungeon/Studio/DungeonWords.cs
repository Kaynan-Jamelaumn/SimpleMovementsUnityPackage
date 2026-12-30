#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>The dungeon's settings in words: where a prop goes, in which rooms, how many - for lists, menus and explanations.</summary>
    public static class DungeonWords
    {
        /// <summary>Every kind of dungeon.</summary>
        public static readonly DungeonType[] Types = (DungeonType[])Enum.GetValues(typeof(DungeonType));

        /// <summary>A kind of dungeon's name.</summary>
        public static string Of(DungeonType type) => type == DungeonType.DragonsDen ? "Dragon's Den" : ObjectNames.NicifyVariableName(type.ToString());

        // ------------------------------------------------------------------ floors

        /// <summary>Every way a floor is laid out.</summary>
        public static readonly FloorStyle[] Styles = (FloorStyle[])Enum.GetValues(typeof(FloorStyle));

        public static string Of(FloorStyle style) => style == FloorStyle.Bsp ? "Halls (BSP)" : ObjectNames.NicifyVariableName(style.ToString());

        public static string MeaningOf(FloorStyle style) => style switch
        {
            FloorStyle.Rooms => "Rooms of many shapes, joined by corridors.",
            FloorStyle.Bsp => "Room beside room in good order, as in a fortress.",
            FloorStyle.Caverns => "Natural caves, winding tunnels.",
            FloorStyle.Hybrid => "Built rooms, ruins and caves side by side.",
            FloorStyle.GridMaze => "Equal blocks on a grid.",
            FloorStyle.Citadel => "A keep in the middle, rings of rooms round it.",
            FloorStyle.Catacombs => "Small chambers, long galleries with burial niches.",
            FloorStyle.Tower => "A small round floor round a spiral stair.",
            FloorStyle.Undercity => "A town under a cavern sky: streets, houses.",
            FloorStyle.Hive => "Round cells, packed like a honeycomb.",
            FloorStyle.Islands => "Rocks over a chasm, joined by bridges.",
            FloorStyle.Den => "One huge cavern with a hoard, and side caves.",
            FloorStyle.Astral => "Platforms in the void, portals, gravity that flips.",
            _ => "",
        };

        public static string Of(FloorModifier twist) => twist == FloorModifier.Darkness ? "Dark" : twist.ToString();

        public static string MeaningOf(FloorModifier twist) => twist switch
        {
            FloorModifier.Flooded => "Water on the low ground, pools in the caves.",
            FloorModifier.Molten => "Lava in caves and ruins, a red glow.",
            FloorModifier.Overgrown => "Roots, vines, mushrooms, poisonous spores.",
            FloorModifier.Darkness => "Few lamps, thick fog, more mobs.",
            FloorModifier.Frozen => "Ice and frost, a cold blue light.",
            _ => "",
        };

        /// <summary>What a thing that is no prop, chest or mob is called.</summary>
        public static string Of(PlacementKind kind) => kind switch
        {
            PlacementKind.PlayerSpawn => "Players Arrive Here",
            PlacementKind.EntrancePortal => "Way In",
            PlacementKind.ExitPortal => "Way Out",
            PlacementKind.Key => "Vault Key",
            PlacementKind.LockedDoor => "Vault Door",
            PlacementKind.Switch => "Pressure Plate",
            PlacementKind.Shortcut => "Shortcut Door",
            PlacementKind.Teleporter => "Teleport Pad",
            PlacementKind.AreaEffect => "Poison Gas",
            PlacementKind.Resource => "To Mine or Gather",
            _ => ObjectNames.NicifyVariableName(kind.ToString()),
        };

        /// <summary>What a room of a finished dungeon is called.</summary>
        public static string Of(Area a) =>
            a.Role == AreaRole.Custom && !string.IsNullOrEmpty(a.Tag) ? ObjectNames.NicifyVariableName(a.Tag)
            : a.Role != AreaRole.None ? Of(a.Role)
            : !string.IsNullOrEmpty(a.Tag) ? OfTag(a.Tag)
            : a.Style == ZoneStyle.Cavern ? "Cave" : a.Kind == AreaKind.Hall ? "Hall" : a.Kind == AreaKind.Corridor ? "Corridor" : "Room";

        /// <summary>"Library, 9 × 7.5 m, 6.5 m high, 2 ways in, a dead end".</summary>
        public static string Sentence(Area a, float cellSize)
        {
            string size = $"{Of(a)}, {a.Bounds.width * cellSize:0.#} × {a.Bounds.height * cellSize:0.#} m";
            if (a.CeilingHeight > 0f)
                size += $", {a.CeilingHeight:0.#} m high";
            string where = a.OnMainPath ? "on the main way" : a.IsLeaf ? "a dead end" : a.IsHub ? "a crossing" : "off the main way";
            return $"{size}, {where}";
        }

        // ------------------------------------------------------------------ props

        /// <summary>One way to place a prop: its name in a menu, what a sentence says, and what it does.</summary>
        public readonly struct Place
        {
            public readonly PropPlacement Placement;
            public readonly string Name, Phrase, Meaning;

            public Place(PropPlacement placement, string name, string phrase, string meaning)
            {
                Placement = placement;
                Name = name;
                Phrase = phrase;
                Meaning = meaning;
            }
        }

        /// <summary>Every way to place a prop, the usual ones first.</summary>
        public static readonly Place[] Places =
        {
            new Place(PropPlacement.WallAdjacent, "Against The Walls", "against the walls", "Its back against a wall of the room, facing in: shelves, beds, torches."),
            new Place(PropPlacement.Corner, "In The Corners", "in the corners", "Barrels, crates, pillars, braziers."),
            new Place(PropPlacement.Center, "In The Middle", "in the middle", "The middle of the room: tables, altars, statues, a campfire."),
            new Place(PropPlacement.BackWall, "The Wall You Face", "in the middle of the back wall", "The middle of the wall you see when you come in: a throne, an altar, a great window."),
            new Place(PropPlacement.Anywhere, "Anywhere On The Floor", "anywhere on the floor", "Bones, rubble, mushrooms, rugs."),
            new Place(PropPlacement.OffPath, "Off The Beaten Path", "off the path", "Anywhere but on the way from the floor's entrance to its exit: hazards that should not block it."),
            new Place(PropPlacement.Rows, "In Rows", "in rows", "On both sides of an aisle from the door to the back wall: pews, sarcophagi, pillars."),
            new Place(PropPlacement.Flanking, "In Pairs Beside The Centrepiece", "on both sides of the centrepiece", "One on each side of the room's altar or throne, or of the middle of the back wall: braziers, statues, candelabra."),
            new Place(PropPlacement.BesideTables, "At The Tables", "at the tables", "Beside the room's tables, facing them: chairs, stools, benches."),
            new Place(PropPlacement.OnFurniture, "On The Furniture", "on the furniture", "On top of the room's tables, sideboards and plinths: candlesticks, plates, books, skulls."),
            new Place(PropPlacement.Around, "Around Another Thing", "around", "In a circle round something another entry placed, facing it: bedrolls round a campfire, mushrooms round a stump."),
            new Place(PropPlacement.CorridorWall, "Along Corridor Walls", "along the walls of corridors", "One every few cells, on alternating sides of corridors and tunnels: torches, shields, barrels, coffins."),
            new Place(PropPlacement.Corridor, "On Corridor Floors", "in corridors", "On the floor of corridors and tunnels: rubble, bones, traps."),
            new Place(PropPlacement.Niche, "In Corridor Niches", "in the niches of corridors", "The niches built into corridor walls: statues, urns, candles."),
            new Place(PropPlacement.Doorway, "At The Doors", "at the doors", "Just inside the room's ways in."),
            new Place(PropPlacement.DeadEnd, "At Dead Ends", "at dead ends", "Where a passage ends."),
            new Place(PropPlacement.Chokepoint, "In Narrow Places", "in narrow places", "Where everybody has to come through."),
            new Place(PropPlacement.Transition, "Where Walls Become Rock", "where walls become rock", "Where masonry breaks off into a natural cave: rubble, broken pillars."),
        };

        private static readonly string[] placeNames = Places.Select(p => p.Name).ToArray();
        /// <summary>The names of <see cref="Places"/>, for a popup.</summary>
        public static string[] PlaceNames => placeNames;

        public static int IndexOf(PropPlacement placement) => Array.FindIndex(Places, p => p.Placement == placement);

        public static Place Of(PropPlacement placement) => Places[Math.Max(0, IndexOf(placement))];

        public static string Of(PropPattern pattern, DungeonPrimitive kind) => pattern switch
        {
            PropPattern.Scattered => "At random places.",
            PropPattern.Spread => "Evenly round the room, the left side mirroring the right.",
            PropPattern.Row => "Side by side along a wall, or half on each of two facing walls.",
            PropPattern.Heap => "Close together in a corner.",
            _ => "What suits the thing: " + Of(DungeonDefaults.PatternOf(kind), kind).ToLowerInvariant(),
        };

        // ------------------------------------------------------------------ rooms

        /// <summary>The tag that stands for rooms without a role and without a tag.</summary>
        public const string PlainHall = "-";

        /// <summary>A group of rooms in the menus, with what they are.</summary>
        public static readonly (string group, AreaRole[] roles)[] Roles =
        {
            ("Special Rooms", new[]
            {
                AreaRole.Library, AreaRole.Armory, AreaRole.Prison, AreaRole.Crypt, AreaRole.Laboratory, AreaRole.Garden, AreaRole.Greenhouse, AreaRole.Kitchen,
                AreaRole.Barracks, AreaRole.WineCellar, AreaRole.Gallery, AreaRole.MapRoom, AreaRole.Shrine, AreaRole.Gambling, AreaRole.Rest, AreaRole.Secret, AreaRole.Custom,
            }),
            ("Fights And Treasure", new[]
            {
                AreaRole.Boss, AreaRole.MiniBoss, AreaRole.Throne, AreaRole.Arena, AreaRole.Colosseum, AreaRole.Ambush, AreaRole.Nest, AreaRole.Treasure, AreaRole.Vault,
                AreaRole.TrapRoom, AreaRole.Puzzle, AreaRole.GasChamber,
            }),
            ("Ways In And Out", new[] { AreaRole.Entrance, AreaRole.Exit, AreaRole.StairsUp, AreaRole.StairsDown, AreaRole.DropSource, AreaRole.DropLanding }),
        };

        /// <summary>The roles a rule or a template can give (the ways in and out have theirs from the layout).</summary>
        public static readonly (string group, AreaRole[] roles)[] RolesToGive = { Roles[0], Roles[1] };

        /// <summary>The tags rooms get by themselves: what an ordinary room is used for, and the parts of a floor's layout.</summary>
        public static readonly (string group, string[] tags)[] Tags =
        {
            ("Ordinary Rooms By Use", RoomPurposes.All),
            ("Parts Of A Layout", new[] { "Gallery", "Niche", "Street", "Plaza", "Ruin", RoomPurposes.Building, "Den", "Hive", "Brood", "Platform", "Island" }),
        };

        public static string Of(AreaRole role) => role switch
        {
            AreaRole.None => "Ordinary Room",
            AreaRole.MiniBoss => "Guardian",
            AreaRole.Gambling => "Cursed Altars",
            AreaRole.Colosseum => "Pit Fight",
            AreaRole.StairsUp => "Stairs Up",
            AreaRole.StairsDown => "Stairs Down",
            AreaRole.DropSource => "Pit (Above)",
            AreaRole.DropLanding => "Pit (Below)",
            _ => ObjectNames.NicifyVariableName(role.ToString()),
        };

        /// <summary>What a role's room is, for a tooltip.</summary>
        public static string Meaning(AreaRole role) => role switch
        {
            AreaRole.None => "A room without a special role.",
            AreaRole.Entrance => "Where the players come in.",
            AreaRole.Exit => "The exit portal, on the last floor.",
            AreaRole.StairsUp => "Where the stairs from the floor above arrive.",
            AreaRole.StairsDown => "Where the stairs to the floor below begin.",
            AreaRole.DropSource => "A pit in its floor leads to the floor below.",
            AreaRole.DropLanding => "Where those who jump into a pit land.",
            AreaRole.Boss => "The boss waits here: the gates stay shut until it has fallen. Chests for the winner.",
            AreaRole.Treasure => "Chests, and a few guards.",
            AreaRole.Rest => "A quiet room with a fountain: no mobs.",
            AreaRole.Arena => "A fight with many mobs, behind closed gates.",
            AreaRole.Shrine => "An altar that gives a blessing.",
            AreaRole.Secret => "Behind a secret door.",
            AreaRole.Custom => "Whatever you make of it: told apart by its tag.",
            AreaRole.MiniBoss => "An elite mob and its guards; the doors lock until they fall.",
            AreaRole.Vault => "A locked treasure room: its key lies elsewhere on the floor.",
            AreaRole.TrapRoom => "Spikes, fire, blades and darts, with a reward at the far end.",
            AreaRole.Puzzle => "Pressure plates to step on in the right order.",
            AreaRole.Ambush => "Looks empty; then the doors lock and mobs come in waves.",
            AreaRole.Library => "Shelves with real books, reading tables.",
            AreaRole.Armory => "Racks of weapons and armour.",
            AreaRole.Prison => "Cells and cages.",
            AreaRole.Crypt => "Sarcophagi and candles; sometimes the dead rise.",
            AreaRole.Laboratory => "Alchemy tables, bottles, dangerous fumes.",
            AreaRole.Garden => "Plants and trees under the ground.",
            AreaRole.Throne => "A throne hall guarded by an elite mob.",
            AreaRole.Nest => "A nest that keeps spawning mobs until it is destroyed.",
            AreaRole.Gambling => "Cursed and blood altars: trade health or take a curse for a reward.",
            AreaRole.Kitchen => "Long tables, stoves, food that heals a little.",
            AreaRole.Gallery => "Paintings; one of them leads into a hidden room.",
            AreaRole.Barracks => "Rows of beds and sleeping soldiers.",
            AreaRole.Colosseum => "Spectators, gates the waves come through, a champion.",
            AreaRole.Greenhouse => "Rare herbs and poisonous plants.",
            AreaRole.WineCellar => "Barrels to break and a hidden lever.",
            AreaRole.MapRoom => "Its carved table shows the floor's map.",
            AreaRole.GasChamber => "Fills with poison gas every few seconds.",
            _ => "",
        };

        /// <summary>The prop a room is known by: its picture in lists.</summary>
        public static DungeonPrimitive SignOf(DungeonType kind) => kind switch
        {
            DungeonType.Crypt => DungeonPrimitive.Sarcophagus,
            DungeonType.DeepCaves => DungeonPrimitive.CrystalCluster,
            DungeonType.Fortress => DungeonPrimitive.ArmorStand,
            DungeonType.Labyrinth => DungeonPrimitive.MinotaurStatue,
            DungeonType.SunkenTemple => DungeonPrimitive.FishStatue,
            DungeonType.VolcanicForge => DungeonPrimitive.Furnace,
            DungeonType.Cathedral => DungeonPrimitive.PipeOrgan,
            DungeonType.Prison => DungeonPrimitive.Cage,
            DungeonType.FrozenDepths => DungeonPrimitive.IceSpikes,
            DungeonType.OvergrownRuins => DungeonPrimitive.IvyStatue,
            DungeonType.Tower => DungeonPrimitive.Telescope,
            DungeonType.Undercity => DungeonPrimitive.MarketStall,
            DungeonType.FungalHive => DungeonPrimitive.Fungus,
            DungeonType.ChasmIslands => DungeonPrimitive.WindTree,
            DungeonType.DragonsDen => DungeonPrimitive.DragonSkull,
            DungeonType.AstralVoid => DungeonPrimitive.Rift,
            _ => DungeonPrimitive.Chest,
        };

        /// <summary>The model that stands for a role in lists.</summary>
        public static DungeonPrimitive SignOf(AreaRole role) => role switch
        {
            AreaRole.Entrance => DungeonPrimitive.EntrancePortal,
            AreaRole.Exit => DungeonPrimitive.ExitPortal,
            AreaRole.StairsUp => DungeonPrimitive.LampPost,
            AreaRole.StairsDown => DungeonPrimitive.LampPost,
            AreaRole.DropSource => DungeonPrimitive.Railing,
            AreaRole.DropLanding => DungeonPrimitive.Rubble,
            AreaRole.Boss => DungeonPrimitive.SkullPile,
            AreaRole.Treasure => DungeonPrimitive.Chest,
            AreaRole.Rest => DungeonPrimitive.Fountain,
            AreaRole.Arena => DungeonPrimitive.WallWeapons,
            AreaRole.Shrine => DungeonPrimitive.Altar,
            AreaRole.Secret => DungeonPrimitive.Lever,
            AreaRole.MiniBoss => DungeonPrimitive.MinotaurStatue,
            AreaRole.Vault => DungeonPrimitive.GoldPile,
            AreaRole.TrapRoom => DungeonPrimitive.BladeTrap,
            AreaRole.Puzzle => DungeonPrimitive.PressurePlate,
            AreaRole.Ambush => DungeonPrimitive.Barricade,
            AreaRole.Library => DungeonPrimitive.Bookshelf,
            AreaRole.Armory => DungeonPrimitive.ArmorStand,
            AreaRole.Prison => DungeonPrimitive.Cage,
            AreaRole.Crypt => DungeonPrimitive.Sarcophagus,
            AreaRole.Laboratory => DungeonPrimitive.AlchemyTable,
            AreaRole.Garden => DungeonPrimitive.YoungTree,
            AreaRole.Throne => DungeonPrimitive.Throne,
            AreaRole.Nest => DungeonPrimitive.Nest,
            AreaRole.Gambling => DungeonPrimitive.CursedAltar,
            AreaRole.Kitchen => DungeonPrimitive.Stove,
            AreaRole.Gallery => DungeonPrimitive.Painting,
            AreaRole.Barracks => DungeonPrimitive.Bed,
            AreaRole.Colosseum => DungeonPrimitive.Spectators,
            AreaRole.Greenhouse => DungeonPrimitive.Planter,
            AreaRole.WineCellar => DungeonPrimitive.WineRack,
            AreaRole.MapRoom => DungeonPrimitive.MapTable,
            AreaRole.GasChamber => DungeonPrimitive.GasVent,
            AreaRole.Custom => DungeonPrimitive.Pedestal,
            _ => DungeonPrimitive.Table,
        };

        /// <summary>The prop an ordinary room of this use is known by.</summary>
        public static DungeonPrimitive SignOf(string purpose) => purpose switch
        {
            RoomPurposes.Storeroom => DungeonPrimitive.StorageShelf,
            RoomPurposes.Guardroom => DungeonPrimitive.SpearRack,
            RoomPurposes.Quarters => DungeonPrimitive.Bed,
            RoomPurposes.Dining => DungeonPrimitive.LongTable,
            RoomPurposes.Study => DungeonPrimitive.Globe,
            RoomPurposes.Chapel => DungeonPrimitive.AngelStatue,
            RoomPurposes.Burial => DungeonPrimitive.Coffin,
            RoomPurposes.Workshop => DungeonPrimitive.Workbench,
            RoomPurposes.Collapsed => DungeonPrimitive.Debris,
            _ => DungeonPrimitive.Table,
        };

        /// <summary>What an ordinary room of this use is.</summary>
        public static string MeaningOf(string purpose) => purpose switch
        {
            RoomPurposes.Storeroom => "Shelves, crates, barrels, sacks. Mostly small rooms and dead ends.",
            RoomPurposes.Guardroom => "A table with stools, weapon racks, a banner. Mostly on the main path.",
            RoomPurposes.Quarters => "Beds, a rug, a small table.",
            RoomPurposes.Dining => "Long tables with benches, a hearth, a chandelier. Larger rooms.",
            RoomPurposes.Study => "Shelves with real books, a desk on a rug, candles.",
            RoomPurposes.Chapel => "Pews before a statue, candles, banners. Larger rooms.",
            RoomPurposes.Burial => "Sarcophagi in rows, urns, candles, cobwebs.",
            RoomPurposes.Workshop => "Workbenches, shelves, crates.",
            RoomPurposes.Collapsed => "Fallen stones, bones, cobwebs.",
            _ => "",
        };

        // ------------------------------------------------------------------ where a room goes

        /// <summary>One way to choose the place of a special room.</summary>
        public static readonly (RolePlacement placement, string name, string phrase, string meaning)[] RoomPlaces =
        {
            (RolePlacement.Any, "Anywhere", "anywhere", "Any room that has no role yet."),
            (RolePlacement.Leaf, "In A Dead End", "in dead ends", "A room with one way in: a reward for exploring."),
            (RolePlacement.OnMainPath, "On The Main Path", "on the main path", "On the way from the entrance to the exit: nobody can miss it."),
            (RolePlacement.OffMainPath, "Off The Main Path", "off the main path", "A side room: nobody has to go through it."),
            (RolePlacement.Hub, "At A Crossroads", "at crossroads", "A room with three or more ways out."),
            (RolePlacement.EndOfMainPath, "At The End Of The Main Path", "at the end of the main path", "One of the last rooms before the exit: the place for a boss."),
        };

        private static readonly string[] roomPlaceNames = RoomPlaces.Select(p => p.name).ToArray();
        /// <summary>The names of <see cref="RoomPlaces"/>, for a popup.</summary>
        public static string[] RoomPlaceNames => roomPlaceNames;

        public static int IndexOf(RolePlacement placement) => Math.Max(0, Array.FindIndex(RoomPlaces, p => p.placement == placement));

        /// <summary>What a rule for special rooms is called.</summary>
        public static string NameOf(RoleRule r) => string.IsNullOrWhiteSpace(r.name) ? Of(r.role) : r.name;

        /// <summary>"In dead ends · 0-2 on each floor · built rooms and ruins".</summary>
        public static string Sentence(RoleRule r)
        {
            line.Clear();
            string where = RoomPlaces[IndexOf(r.placement)].phrase;
            line.Append(char.ToUpperInvariant(where[0])).Append(where, 1, where.Length - 1).Append(" · ");
            int least = Math.Max(r.required ? 1 : 0, r.perFloor.min), most = Math.Max(least, r.perFloor.max);
            if (r.maxTotal == 1 || (r.lastFloorOnly && most == 1))
                line.Append("one in the dungeon");
            else
            {
                line.Append(least == most ? $"{most}" : least == 0 ? $"up to {most}" : $"{least}-{most}").Append(r.lastFloorOnly ? "" : " on each floor");
                if (r.maxTotal > 1)
                    line.Append($", at most {r.maxTotal}");
            }
            if (r.lastFloorOnly)
                line.Append(" · last floor");
            AddWhen(r.lastFloorOnly ? 0 : r.minFloor, r.lastFloorOnly ? -1 : r.maxFloor, r.styles, new FloatRange(0f, 1f));
            return line.ToString();
        }

        /// <summary>" · from floor 1 on · caves · the last half of the way": what is not everywhere.</summary>
        private static void AddWhen(int minFloor, int maxFloor, ZoneMask styles, FloatRange progress)
        {
            if (minFloor > 0 || maxFloor >= 0)
                line.Append(maxFloor < 0 ? $" · from floor {minFloor} on" : maxFloor == minFloor ? $" · floor {minFloor}" : $" · floors {minFloor}-{maxFloor}");
            if (styles != ZoneMask.All && styles != ZoneMask.None)
                line.Append(" · ").Append(Of(styles));
            if (progress.min > 0.01f || progress.max < 0.99f)
                line.Append(progress.max >= 0.99f ? $" · last {(1f - progress.min) * 100f:0} % of the way" : progress.min <= 0.01f ? $" · first {progress.max * 100f:0} % of the way" : $" · {progress.min * 100f:0}-{progress.max * 100f:0} % of the way");
        }

        /// <summary>"Library, Crypt and 2 more", or what no role in the list means.</summary>
        private static string Rooms(List<AreaRole> roles, string any, int most = 3)
        {
            int n = roles == null ? 0 : roles.Count;
            return n == 0 ? any : n <= most ? string.Join(", ", roles.Select(Of)) : $"{string.Join(", ", roles.Take(most - 1).Select(Of))} and {n - most + 1} more";
        }

        /// <summary>"Against the walls · Treasure, Vault · from floor 1 on".</summary>
        public static string Sentence(LootEntry e)
        {
            line.Clear();
            string where = Of(e.placement).Phrase;
            line.Append(char.ToUpperInvariant(where[0])).Append(where, 1, where.Length - 1).Append(" · ").Append(Rooms(e.roles, "any room"));
            AddWhen(e.minFloor, e.maxFloor, e.styles, e.progress);
            return line.ToString();
        }

        /// <summary>"2-4 together · Crypt · from floor 1 on".</summary>
        public static string Sentence(EncounterEntry e)
        {
            line.Clear();
            int least = Math.Max(1, Math.Min(e.packSize.min, e.packSize.max)), most = Math.Max(least, Math.Max(e.packSize.min, e.packSize.max));
            if (e.boss)
                line.Append("Waits in the boss room");
            else
                line.Append(most == 1 ? "Alone" : least == most ? $"{most} together" : $"{least}-{most} together").Append(" · ").Append(Rooms(e.roles, "any room"));
            AddWhen(e.minFloor, e.maxFloor, e.styles, e.progress);
            return line.ToString();
        }

        /// <summary>A tag in words ("-" = plain halls).</summary>
        public static string OfTag(string tag) => tag == PlainHall ? "Plain Halls" : tag == "Niche" ? "Burial Niche" : tag == "Gallery" ? "Gallery (Catacombs)" : ObjectNames.NicifyVariableName(tag);

        /// <summary>The single tags of an area tag field.</summary>
        public static List<string> Split(string tags)
        {
            var list = new List<string>();
            foreach (string t in (tags ?? "").Split(','))
                if (!string.IsNullOrWhiteSpace(t) && !list.Contains(t.Trim()))
                    list.Add(t.Trim());
            return list;
        }

        // ------------------------------------------------------------------ props in a sentence

        /// <summary>Something that goes along or into corridors, not into rooms.</summary>
        public static bool InCorridors(PropPlacement p) => p == PropPlacement.Corridor || p == PropPlacement.CorridorWall || p == PropPlacement.Niche || p == PropPlacement.DeadEnd;

        private static readonly StringBuilder line = new StringBuilder();

        /// <summary>"Against the walls · Library, Study · 2-4".</summary>
        public static string Sentence(PropEntry e)
        {
            line.Clear();
            Place place = Of(e.placement);
            line.Append(char.ToUpperInvariant(place.Phrase[0])).Append(place.Phrase, 1, place.Phrase.Length - 1);
            if (e.placement == PropPlacement.Around)
                line.Append(' ').Append(string.IsNullOrWhiteSpace(e.around) ? "the centrepiece" : Names(e.around));
            else if (e.placement == PropPlacement.OnFurniture && !string.IsNullOrWhiteSpace(e.around))
                line.Append(" (").Append(Names(e.around)).Append(')');
            string rooms = Rooms(e);
            if (rooms.Length > 0)
                line.Append(" · ").Append(rooms);
            line.Append(" · ").Append(HowMany(e));
            return line.ToString();
        }

        private static string Names(string list) => string.Join(", ", Split(list).Select(n => (n.IndexOf(' ') >= 0 ? n : ObjectNames.NicifyVariableName(n)).ToLowerInvariant()));

        /// <summary>The rooms it is for ("Library, Study"); a few words when it is for all of them.</summary>
        public static string Rooms(PropEntry e, int most = 3)
        {
            var names = new List<string>();
            if (e.roles != null)
                names.AddRange(e.roles.Select(Of));
            names.AddRange(Split(e.areaTag).Select(OfTag));
            string where = names.Count == 0 ? "" : names.Count <= most ? string.Join(", ", names) : $"{string.Join(", ", names.Take(most - 1))} and {names.Count - most + 1} more";
            ZoneMask styles = e.styles == ZoneMask.None ? ZoneMask.All : e.styles;
            if (styles != ZoneMask.All)
                where += (where.Length > 0 ? ", " : "") + (where.Length > 0 ? "only " : "") + Of(styles);
            return where;
        }

        public static string Of(ZoneMask styles) => styles switch
        {
            ZoneMask.Built => "built rooms",
            ZoneMask.Cavern => "caves",
            ZoneMask.Ruins => "ruins",
            ZoneMask.Built | ZoneMask.Ruins => "built rooms and ruins",
            ZoneMask.Cavern | ZoneMask.Ruins => "caves and ruins",
            ZoneMask.Built | ZoneMask.Cavern => "built rooms and caves",
            _ => "everywhere",
        };

        public static string HowMany(PropEntry e)
        {
            if (e.placement == PropPlacement.CorridorWall)
                return $"one every {Math.Max(1f, e.spacing):0.#} cells";
            string n = e.perArea.min >= e.perArea.max ? e.perArea.min.ToString() : $"{e.perArea.min}-{e.perArea.max}";
            if (e.placement == PropPlacement.OnFurniture || e.placement == PropPlacement.Around)
                n += " each";
            return e.perHundredCells > 0f ? n + ", more in large rooms" : n;
        }
    }
}
#endif
