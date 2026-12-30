using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What things of the world sound like. (Append only: they are saved as numbers.)</summary>
public enum ThingSound
{
    DoorOpen, DoorClose, IronDoorOpen, IronDoorClose, StoneDoorOpen, StoneDoorClose,
    GateOpen, GateClose, SecretDoor, Unlock,
    ChestOpen, Lever, Plate, BreakWood, BreakPot,
    Dart, Spikes, Blade, FireJet,
    Teleport, Portal, Blessing, Solved, Rest, NestBurst,
    Take, Herb, Coins,
    Jump, Land, Dash, Roll, Splash, WaterExit, Stroke, Gasp,
}

/// <summary>What the ground is made of, for steps. (Append only: it is saved as a number.)</summary>
public enum SoundGround
{
    Stone, Dirt, Grass, Sand, Snow, Wood, Water, Metal,
}

/// <summary>
/// The sounds that come with the package: a <see cref="Soundscape"/> for every kind of dungeon, room and landscape, the sounds of
/// doors, chests and traps, steps on every ground and the voices of creatures. Whatever has no sound of its own takes one from
/// here. The switches at the top say what makes a sound without being told to.
/// </summary>
public class SoundLibrary : ScriptableObject
{
    [Serializable]
    public class Thing
    {
        public ThingSound what;
        public SoundSet sound = new SoundSet();
    }

    [Serializable]
    public class Steps
    {
        public SoundGround ground;
        public SoundSet sound = new SoundSet();
    }

    private const string ResourcesPath = "SimpleMovements/Sound Library";

    [Header("What makes a sound by itself")]
    [Tooltip("Dungeons and caves without sounds of their own take the ones made for their kind.")]
    public bool dungeons = true;
    [Tooltip("The open world sounds like the biome the player is in, by day and by night.")]
    public bool world = true;
    [Tooltip("Mobs without a voice get a fitting one, by their name.")]
    public bool creatures = true;
    [Tooltip("The player's steps, jumps and splashes where no clips were given.")]
    public bool player = true;
    [Tooltip("Doors, chests, traps and other things without a sound of their own.")]
    public bool things = true;
    [Tooltip("Other music while mobs are after the player.")]
    public bool fightMusic = true;
    [Tooltip("Rooms and caves echo.")]
    public bool echo = true;

    [Header("The sounds")]
    [Tooltip("What places sound like, found by name: the kinds of dungeons, rooms, landscapes.")]
    public List<Soundscape> places = new List<Soundscape>();
    public List<CreatureVoice> voices = new List<CreatureVoice>();
    public List<Thing> thingSounds = new List<Thing>();
    public List<Steps> steps = new List<Steps>();

    private static SoundLibrary instance;
    private static bool looked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        looked = false;
    }

    /// <summary>The library of the project (null = it was taken out: then nothing makes a sound by itself).</summary>
    public static SoundLibrary Instance
    {
        get
        {
            if (instance == null && (!looked || !Application.isPlaying))
            {
                looked = true;
                instance = Resources.Load<SoundLibrary>(ResourcesPath);
                // (Also from a Resources folder that was put into another one.)
                if (instance == null)
                    instance = Resources.Load<SoundLibrary>("Resources/" + ResourcesPath);
            }
            return instance;
        }
        set
        {
            instance = value;
            looked = true;
        }
    }

    /// <summary>The soundscape of a name (null = there is none).</summary>
    public Soundscape Place(string name)
    {
        if (!string.IsNullOrEmpty(name))
            foreach (Soundscape s in places)
                if (s != null && string.Equals(s.name, name, StringComparison.OrdinalIgnoreCase))
                    return s;
        return null;
    }

    public SoundSet SoundOf(ThingSound what)
    {
        foreach (Thing t in thingSounds)
            if (t != null && t.what == what && t.sound.HasSound)
                return t.sound;
        return null;
    }

    public SoundSet StepOn(SoundGround ground)
    {
        SoundSet any = null;
        foreach (Steps s in steps)
        {
            if (s == null || !s.sound.HasSound)
                continue;
            if (s.ground == ground)
                return s.sound;
            any ??= s.sound;
        }
        return any;
    }

    /// <summary>The voice whose words are in a name: the longest word wins, so a "Bone Dragon" is a dragon. Null = none fits.</summary>
    public CreatureVoice VoiceNamed(string name)
    {
        CreatureVoice best = null;
        int length = 0;
        if (!string.IsNullOrEmpty(name))
            foreach (CreatureVoice v in voices)
                if (v != null && v.words != null)
                    foreach (string word in v.words)
                    {
                        // ("Giant" says how large it is: a Giant Rat is a rat, and sounds deeper by its size.)
                        int counts = string.IsNullOrEmpty(word) ? 0 : string.Equals(word, "giant", StringComparison.OrdinalIgnoreCase) ? 1 : word.Length;
                        if (counts > length && SoundWords.Has(name, word))
                        {
                            best = v;
                            length = counts;
                        }
                    }
        return best;
    }

    /// <summary>
    /// The voice for a mob: by its name, else by its size. A peaceful one that no voice fits stays silent (a growling deer would
    /// frighten people): null.
    /// </summary>
    public CreatureVoice VoiceFor(string name, float height, bool peaceful)
    {
        CreatureVoice named = VoiceNamed(name);
        if (named != null || peaceful)
            return named;
        string kind = height > 2.7f ? "Giant" : height > 0f && height < 0.8f ? "Small" : "Beast";
        foreach (CreatureVoice v in voices)
            if (v != null && v.name == kind)
                return v;
        return null;
    }

    /// <summary>Plays the sound of a thing at a place, when things sound by themselves.</summary>
    public static bool Play(ThingSound what, Vector3 at, float volumeScale = 1f)
    {
        if (!GameAudio.Enabled)
            return false;
        SoundLibrary library = Instance;
        return library != null && library.things && SoundSet.Play(library.SoundOf(what), at, volumeScale);
    }
}

/// <summary>Finds words in names like "Forest_Wolf(Clone)" or "DarkSpiderQueen".</summary>
public static class SoundWords
{
    /// <summary>Is the word in the name, at the beginning of a word of it? ("rat" is in "Giant Rat", not in "Pirate".)</summary>
    public static bool Has(string name, string word)
    {
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(word))
            return false;
        for (int i = name.IndexOf(word, StringComparison.OrdinalIgnoreCase); i >= 0; i = name.IndexOf(word, i + 1, StringComparison.OrdinalIgnoreCase))
        {
            bool begins = i == 0 || !char.IsLetter(name[i - 1]) || (char.IsUpper(name[i]) && char.IsLower(name[i - 1]));
            if (!begins)
                continue;
            // A short word has to be a whole one ("ant" is not in "Antelope"), apart from an s behind it.
            int end = i + word.Length;
            if (word.Length > 4 || end >= name.Length || !char.IsLower(name[end]) || (name[end] == 's' && (end + 1 >= name.Length || !char.IsLower(name[end + 1]))))
                return true;
        }
        return false;
    }

    public static bool HasAny(string name, params string[] words)
    {
        foreach (string word in words)
            if (Has(name, word))
                return true;
        return false;
    }
}
