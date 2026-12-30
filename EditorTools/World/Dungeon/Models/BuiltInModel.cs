#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// One of the models the dungeons bring along: a prop (<see cref="PropModels"/>), one of the doors, gates and levers the
    /// builder makes to measure, or a piece of the architecture on the walls (<see cref="WallModel"/>). Its name, its versions, its
    /// picture and what it does, for the windows that show them and for the prefabs made of them (<see cref="PropPrefabs"/>).
    /// </summary>
    internal sealed class BuiltInModel
    {
        /// <summary>The group of what stands in doorways and is made to measure.</summary>
        public const string Doorways = "Doors and Gates";
        /// <summary>The group of what is on the walls. Every kind of dungeon has its own (<see cref="WallsOf"/>).</summary>
        public const string Architecture = "Architecture";

        /// <summary>The prop (None: it is a <see cref="Door"/> or on the <see cref="Wall"/>).</summary>
        public readonly DungeonPrimitive Kind;
        public readonly BuiltInDoor Door;
        /// <summary>What is on the walls (null for props and doors).</summary>
        public readonly WallModel Wall;
        public readonly string Name, Group;
        public readonly int Versions;
        /// <summary>The prop's model (null for a door, and for what is on the walls).</summary>
        public readonly PropModels.Model Model;

        private static List<BuiltInModel> all;
        private static readonly Dictionary<DungeonType, BuiltInModel[]> walls = new Dictionary<DungeonType, BuiltInModel[]>();
        private static Dictionary<DungeonPrimitive, BuiltInModel> props;
        private static Dictionary<BuiltInDoor, BuiltInModel> doors;

        private BuiltInModel(PropModels.Model model)
        {
            Model = model;
            Kind = model.Kind;
            Name = model.Name;
            Group = model.Group;
            Versions = model.Versions;
        }

        private BuiltInModel(BuiltInDoor door, string name, int versions, string group = Doorways)
        {
            Door = door;
            Name = name;
            Group = group;
            Versions = versions;
        }

        private BuiltInModel(WallModel wall)
        {
            Wall = wall;
            Name = wall.Name;
            Group = Architecture;
            Versions = wall.Versions;
        }

        /// <summary>All of them that are the same in every kind of dungeon: the doors first, then the props group by group.</summary>
        public static IReadOnlyList<BuiltInModel> All
        {
            get
            {
                if (all != null)
                    return all;
                all = new List<BuiltInModel>
                {
                    new BuiltInModel(BuiltInDoor.Door, "Door", PropModels.DoorVersions),
                    new BuiltInModel(BuiltInDoor.DoubleDoor, "Double Door", PropModels.DoorVersions),
                    new BuiltInModel(BuiltInDoor.Gate, "Gate", 3),
                    new BuiltInModel(BuiltInDoor.VaultDoor, "Vault Door", 3),
                    new BuiltInModel(BuiltInDoor.ShortcutDoor, "Shortcut Door", 3),
                    new BuiltInModel(BuiltInDoor.ShiftingWall, "Shifting Wall", 3),
                    new BuiltInModel(BuiltInDoor.ClimbingRoot, "Climbing Root", 3),
                };
                all.AddRange(PropModels.All.Select(m => new BuiltInModel(m)));
                if (PropModels.TryGet(DungeonPrimitive.Lever, out PropModels.Model lever))
                    all.Insert(all.FindIndex(m => m.Kind == DungeonPrimitive.Lever) + 1, new BuiltInModel(BuiltInDoor.StandingLever, "Lever on a Post", lever.Versions, lever.Group));
                props = all.Where(m => m.Model != null).ToDictionary(m => m.Kind);
                doors = all.Where(m => m.Model == null).ToDictionary(m => m.Door);
                return all;
            }
        }

        /// <summary>A prop (null = there is no model of that kind).</summary>
        public static BuiltInModel Of(DungeonPrimitive kind) => All != null && props.TryGetValue(kind, out BuiltInModel m) ? m : null;

        /// <summary>What is made to measure (null for None).</summary>
        public static BuiltInModel Of(BuiltInDoor door) => All != null && doors.TryGetValue(door, out BuiltInModel m) ? m : null;

        /// <summary>The architecture of a kind of dungeon.</summary>
        public static IReadOnlyList<BuiltInModel> WallsOf(DungeonType type) =>
            walls.TryGetValue(type, out BuiltInModel[] of) ? of : walls[type] = WallModel.AllOf(type).Select(w => new BuiltInModel(w)).ToArray();

        /// <summary>What a kind of dungeon has for a part of its walls (null = nothing).</summary>
        public static BuiltInModel Of(DungeonType type, WallPart part) => WallsOf(type).FirstOrDefault(m => m.Wall.Part == part);

        /// <summary>The piece with this <see cref="WallModel.Key"/> (null = there is none).</summary>
        public static BuiltInModel OfWall(string key) =>
            !string.IsNullOrEmpty(key) && Enum.TryParse(key.Split('/')[0], out DungeonType type) ? WallsOf(type).FirstOrDefault(m => m.Wall.Key == key) : null;

        /// <summary>Its picture in a look (null while it is still to be drawn).</summary>
        public Texture Picture(int version, PropLook look) =>
            Model != null ? PropPictures.Of(Kind, version, look) :
            Wall != null ? PropPictures.Of($"{Wall.Key}.{version}.{look.Key}", () => Wall.Shown(version, look), look) :
            PropPictures.Of(Door, look, version);

        /// <summary>Draws it large.</summary>
        public void Draw(PropTurntable turntable, Rect r, int version, PropLook look)
        {
            if (Model != null)
                turntable.Draw(r, Kind, version, look);
            else if (Wall != null)
                turntable.Draw(r, $"{Wall.Key}.{version}.{look.Key}", () => Wall.Shown(version, look), look);
            else
                turntable.Draw(r, $"{Door}.{version}.{look.Key}", () => PropPictures.Design(Door, look, version));
        }

        /// <summary>What it is called with its version: "Barrel 2" (one there is only one version of: "Altar").</summary>
        public string NameOf(int version) => Versions > 1 ? $"{Name} {version + 1}" : Name;

        /// <summary>Is it made as large as its place asks for: a door, a pillar, a lamp on its chain?</summary>
        public bool FitsItsPlace => Wall != null ? Wall.FitsItsPlace : Model == null ? Door != BuiltInDoor.StandingLever : Model.Sized && Kind != DungeonPrimitive.MovingPlatform;

        /// <summary>What it does in a game (null = it only stands there).</summary>
        public string Does
        {
            get
            {
                if (Wall != null)
                    return Wall.Does;
                switch (Door)
                {
                    case BuiltInDoor.Door:
                    case BuiltInDoor.DoubleDoor: return "Opens and closes, away from whoever opens it. Mobs open it too.";
                    case BuiltInDoor.Gate: return "Shuts a room while it is fought in.";
                    case BuiltInDoor.VaultDoor: return "Opens with the vault's key.";
                    case BuiltInDoor.ShortcutDoor: return "Opens from one side only; from then on it stays open.";
                    case BuiltInDoor.ShiftingWall: return "Rises out of a labyrinth's floor and sinks again.";
                    case BuiltInDoor.ClimbingRoot: return "Stands in climb shafts, from floor to floor.";
                    case BuiltInDoor.StandingLever: return "A lever for a place without a wall. Its pivot is at the lever, not at the foot of the post.";
                }
                switch (Kind)
                {
                    case DungeonPrimitive.Chest: return "Opens and gives what its drop table says (its Dungeon Chest).";
                    case DungeonPrimitive.Barrel:
                    case DungeonPrimitive.Crate:
                    case DungeonPrimitive.WineBarrel:
                    case DungeonPrimitive.Urn: return "Breaks when it is hit and gives what its drop table says (its Dungeon Breakable).";
                    case DungeonPrimitive.Altar: return "A shrine: whoever prays at it is blessed.";
                    case DungeonPrimitive.Fountain: return "Whoever rests at it is healed.";
                    case DungeonPrimitive.HerbPatch:
                    case DungeonPrimitive.RareHerb: return "Can be picked, and heals.";
                    case DungeonPrimitive.Pots: return "Can be eaten from, and heals a little.";
                    case DungeonPrimitive.MapTable: return "Shows the map of the floor.";
                    case DungeonPrimitive.BloodAltar: return "A gamble: blood for a gift.";
                    case DungeonPrimitive.CursedAltar: return "A gamble: a curse for a gift.";
                    case DungeonPrimitive.PressurePlate: return "Goes down under whoever steps on it (puzzles).";
                    case DungeonPrimitive.Key: return "The key of a vault: whoever finds it takes it.";
                    case DungeonPrimitive.Lever: return "Opens a hidden door or shuts gas off. On Pulled can do anything else.";
                    case DungeonPrimitive.Nest: return "Mobs come out of it until it is destroyed.";
                    case DungeonPrimitive.Teleporter: return "Takes whoever steps on it to its other end.";
                    case DungeonPrimitive.MagicPainting: return "Takes whoever walks into it to its other end.";
                    case DungeonPrimitive.EntrancePortal: return "The way back to the world.";
                    case DungeonPrimitive.ExitPortal: return "The way on, where a dungeon ends.";
                    case DungeonPrimitive.MovingPlatform: return "Carries players along its way.";
                    case DungeonPrimitive.Tripwire: return "Sets the arrow launchers off that belong to it.";
                    case DungeonPrimitive.DartTrap: return "A trap: shoots along the passage.";
                    case DungeonPrimitive.SpikeTrap: return "A trap: spikes come out of the floor, in turns.";
                    case DungeonPrimitive.FireTrap: return "A trap: flames, in turns.";
                    case DungeonPrimitive.SporeVent: return "A trap: a poisonous cloud, in turns.";
                    case DungeonPrimitive.LavaPool: return "Burns whoever stands in it.";
                    case DungeonPrimitive.PoisonPlant: return "Poisons whoever comes close.";
                    case DungeonPrimitive.BladeTrap: return "A trap: swings across the passage.";
                    case DungeonPrimitive.LogTrap: return "A trap: swings along the passage.";
                    case DungeonPrimitive.Spectators: return "They cheer while the arena is fought in.";
                    default: return null;
                }
            }
        }
    }
}
#endif
