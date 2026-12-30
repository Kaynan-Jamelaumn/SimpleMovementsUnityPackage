using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// What a dungeon sounds like: its theme song and air, other ones on certain floors and in natural caves, the mood of its
    /// special rooms, the music of fights and of the boss, and its doors, chests and traps. Give it to a profile (Dungeon Studio
    /// ▸ Sound). Whatever is left empty takes the sounds made for the kind of dungeon.
    /// </summary>
    [CreateAssetMenu(menuName = "SimpleMovements/Dungeon/Dungeon Sounds", fileName = "DungeonSounds")]
    public class DungeonSoundTable : ScriptableObject
    {
        [Serializable]
        public class FloorSound
        {
            [Tooltip("The first and the last floor it is for (1 = the top one). 0 and 0 = any.")]
            public Vector2Int floors = Vector2Int.zero;
            [Tooltip("Only on the last floor.")]
            public bool lastOnly;
            [Tooltip("Only on floors laid out like this. Any = all.")]
            public FloorStyleMask styles = FloorStyleMask.Any;
            [Tooltip("Only on floors with this twist (flooded, molten...). Any = all.")]
            public FloorModifierMask twists = FloorModifierMask.Any;
            public Soundscape sounds;

            public bool Fits(int floor, int floorCount, FloorStyle style, FloorModifier twist) =>
                sounds != null && (!lastOnly || floor == floorCount - 1) &&
                (floors.x <= 0 || floor + 1 >= floors.x) && (floors.y <= 0 || floor + 1 <= floors.y) &&
                (styles == FloorStyleMask.Any || (styles & (FloorStyleMask)(1 << (int)style)) != 0) &&
                (twists == FloorModifierMask.Any || (twists & (FloorModifierMask)(1 << (int)twist)) != 0);
        }

        [Serializable]
        public class RoomSound
        {
            public AreaRole role = AreaRole.Boss;
            [Tooltip("Or: rooms with this tag, or what an ordinary room was for (Chapel, Workshop...). With one the role does not matter.")]
            public string tag = "";
            public Soundscape sounds;

            public bool Fits(AreaRole of, string tagged) =>
                sounds != null && (string.IsNullOrEmpty(tag) ? role == of && of != AreaRole.None : string.Equals(tag, tagged, StringComparison.OrdinalIgnoreCase));
        }

        [Serializable]
        public class OwnThing
        {
            public ThingSound what;
            public SoundSet sound = new SoundSet();
        }

        [Tooltip("The dungeon's theme song and the sound of its air. Heard everywhere where nothing below fits.")]
        public Soundscape everywhere;
        [Tooltip("Heard in natural caves: cave floors, and the caves between built rooms.")]
        public Soundscape caves;
        [Tooltip("Floors that sound different. The first one that fits is heard.")]
        public List<FloorSound> floors = new List<FloorSound>();
        [Tooltip("Rooms with a mood of their own. The first one that fits is heard.")]
        public List<RoomSound> rooms = new List<RoomSound>();
        [Tooltip("While mobs are after the player.")]
        public Soundscape fight;
        [Tooltip("While a boss is after the player.")]
        public Soundscape boss;
        [Tooltip("Doors, chests, traps and other things with sounds of their own in this dungeon.")]
        public List<OwnThing> things = new List<OwnThing>();
        [Tooltip("What is left empty takes the sounds made for this kind of dungeon. Off = it is silent.")]
        public bool builtInForTheRest = true;

        public SoundSet SoundOf(ThingSound what)
        {
            foreach (OwnThing t in things)
                if (t != null && t.what == what && t.sound != null && t.sound.HasSound)
                    return t.sound;
            return null;
        }
    }

    /// <summary>Decides which soundscapes of a dungeon apply: a table's own, else the package's for the kind of dungeon.</summary>
    public static class DungeonSoundPlan
    {
        private static SoundLibrary Library(DungeonSoundTable table)
        {
            SoundLibrary library = SoundLibrary.Instance;
            return library != null && library.dungeons && (table == null || table.builtInForTheRest) ? library : null;
        }

        private static Soundscape BuiltIn(DungeonSoundTable table, string place)
        {
            SoundLibrary library = Library(table);
            return library != null ? library.Place(place) : null;
        }

        /// <summary>The name of the package's soundscape for a kind of dungeon ("Sunken Temple").</summary>
        public static string PlaceOf(DungeonType type)
        {
            string name = type.ToString();
            var spaced = new System.Text.StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsUpper(name[i]))
                    spaced.Append(' ');
                spaced.Append(name[i]);
            }
            return spaced.ToString();
        }

        public static Soundscape Everywhere(DungeonSoundTable table, DungeonType type) =>
            table != null && table.everywhere != null ? table.everywhere : BuiltIn(table, PlaceOf(type));

        /// <summary>What a floor sounds like when it differs from the rest of the dungeon (null = it does not).</summary>
        public static Soundscape Floor(DungeonSoundTable table, DungeonType type, int floor, int floorCount, FloorStyle style, FloorModifier twist)
        {
            if (table != null)
                foreach (DungeonSoundTable.FloorSound f in table.floors)
                    if (f != null && f.Fits(floor, floorCount, style, twist))
                        return f.sounds;
            if (twist != FloorModifier.None)
                return BuiltIn(table, twist + " Floor");
            return style == FloorStyle.Caverns ? Caves(table, type) : null;
        }

        /// <summary>What natural caves sound like in a dungeon that is not made of them anyway.</summary>
        public static Soundscape Caves(DungeonSoundTable table, DungeonType type)
        {
            if (table != null && table.caves != null)
                return table.caves;
            switch (type)
            {
                // (Their own sounds are those of caves.)
                case DungeonType.DeepCaves:
                case DungeonType.DragonsDen:
                case DungeonType.FungalHive:
                case DungeonType.FrozenDepths:
                case DungeonType.VolcanicForge:
                case DungeonType.ChasmIslands:
                case DungeonType.AstralVoid: return null;
                default: return BuiltIn(table, "Caves");
            }
        }

        /// <summary>The mood of a room (null = none of its own).</summary>
        public static Soundscape Room(DungeonSoundTable table, AreaRole role, string tag)
        {
            if (table != null)
                foreach (DungeonSoundTable.RoomSound r in table.rooms)
                    if (r != null && r.Fits(role, tag))
                        return r.sounds;
            string place = PlaceOf(role, tag);
            return place != null ? BuiltIn(table, place) : null;
        }

        /// <summary>The name of the package's soundscape for a room (null = there is none for it).</summary>
        public static string PlaceOf(AreaRole role, string tag)
        {
            switch (role)
            {
                case AreaRole.Boss:
                case AreaRole.MiniBoss:
                case AreaRole.Throne: return "Boss Room";
                case AreaRole.Treasure:
                case AreaRole.Vault:
                case AreaRole.Secret:
                case AreaRole.Gambling: return "Treasure Room";
                case AreaRole.Rest: return "Rest Room";
                case AreaRole.Shrine: return "Shrine";
                case AreaRole.Library:
                case AreaRole.Gallery: return "Library";
                case AreaRole.Prison: return "Prison Cells";
                case AreaRole.Crypt: return "Burial Room";
                case AreaRole.Laboratory: return "Laboratory";
                case AreaRole.Garden:
                case AreaRole.Greenhouse: return "Garden";
                case AreaRole.Kitchen: return "Kitchen";
                case AreaRole.Nest: return "Nest";
                case AreaRole.TrapRoom:
                case AreaRole.Puzzle: return "Trap Room";
            }
            if (string.IsNullOrEmpty(tag))
                return null;
            if (SoundWords.HasAny(tag, "chapel", "shrine", "altar"))
                return "Shrine";
            if (SoundWords.HasAny(tag, "study", "library", "scriptorium"))
                return "Library";
            if (SoundWords.HasAny(tag, "burial", "crypt", "tomb", "ossuary"))
                return "Burial Room";
            return SoundWords.HasAny(tag, "kitchen", "dining") ? "Kitchen" : SoundWords.HasAny(tag, "workshop", "forge", "smithy") ? "Workshop" : null;
        }

        /// <summary>The music of a fight.</summary>
        public static Soundscape Fight(DungeonSoundTable table, bool boss)
        {
            Soundscape own = table == null ? null : boss && table.boss != null ? table.boss : boss ? null : table.fight;
            if (own != null)
                return own;
            SoundLibrary library = Library(table);
            return library != null && library.fightMusic ? library.Place(boss ? "Boss Fight" : "Fight") : null;
        }

        /// <summary>A door sounds like what the doors of this kind of dungeon are made of.</summary>
        public static ThingSound MadeOf(ThingSound what, DungeonType type)
        {
            if (what != ThingSound.DoorOpen && what != ThingSound.DoorClose)
                return what;
            bool opens = what == ThingSound.DoorOpen;
            switch (type)
            {
                case DungeonType.Crypt:
                case DungeonType.SunkenTemple:
                case DungeonType.FrozenDepths:
                case DungeonType.AstralVoid: return opens ? ThingSound.StoneDoorOpen : ThingSound.StoneDoorClose;
                case DungeonType.Prison:
                case DungeonType.Fortress:
                case DungeonType.VolcanicForge: return opens ? ThingSound.IronDoorOpen : ThingSound.IronDoorClose;
                default: return what;
            }
        }
    }
}
