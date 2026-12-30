using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What your open world sounds like, biome by biome, by day and by night. Optional: without it (and for every biome you leave
/// out) the package's own sounds are used, chosen by the biome's name and climate. Put one in the scene, on the terrain.
/// </summary>
[DisallowMultipleComponent]
public class WorldSounds : MonoBehaviour
{
    [Serializable]
    public class BiomeSound
    {
        public Biome biome;
        public Soundscape day;
        [Tooltip("Empty = the same as by day.")]
        public Soundscape night;
    }

    [Tooltip("Biomes with sounds of their own.")]
    public List<BiomeSound> biomes = new List<BiomeSound>();
    [Tooltip("Heard near the sea, on top of the biome's.")]
    public Soundscape coast;
    [Tooltip("The music while mobs are after the player in the open world.")]
    public Soundscape fight;
    [Tooltip("Biomes and moments that are left out above take the package's own sounds. Off = they are silent.")]
    public bool builtInForTheRest = true;

    /// <summary>The one of the scene (null = there is none).</summary>
    public static WorldSounds Active { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Active = null;

    private void OnEnable() => Active = this;

    private void OnDisable()
    {
        if (Active == this)
            Active = null;
    }

    /// <summary>What a biome sounds like here (null = nothing).</summary>
    public Soundscape Of(Biome biome, bool night)
    {
        foreach (BiomeSound s in biomes)
            if (s != null && s.biome == biome && biome != null && (s.day != null || s.night != null))
                return night && s.night != null ? s.night : s.day;
        return builtInForTheRest ? BuiltIn(biome, night) : null;
    }

    private static readonly (string place, string[] words)[] Words =
    {
        ("Coast", new[] { "beach", "coast", "ocean", "sea", "shore", "reef", "island" }),
        ("Swamp", new[] { "swamp", "marsh", "bog", "mire", "wetland", "mangrove", "bayou" }),
        ("Desert", new[] { "desert", "dune", "dunes", "badlands", "mesa", "canyon", "wasteland", "savanna", "savannah" }),
        ("Snow", new[] { "snow", "snowy", "ice", "icy", "frozen", "arctic", "tundra", "glacier", "polar", "winter", "taiga" }),
        ("Mountains", new[] { "mountain", "mountains", "highland", "highlands", "peak", "peaks", "alpine", "cliff", "cliffs", "volcano", "volcanic", "rocky" }),
        ("Forest", new[] { "forest", "woods", "woodland", "jungle", "grove", "rainforest" }),
        ("Meadow", new[] { "meadow", "grass", "grassland", "plains", "prairie", "field", "hills", "steppe" }),
    };

    /// <summary>The name of the package's soundscape that fits a biome: by its name, else by its climate.</summary>
    public static string PlaceFor(Biome biome)
    {
        if (biome == null)
            return "Meadow";
        foreach ((string place, string[] words) in Words)
            if (SoundWords.HasAny(biome.name, words) || SoundWords.HasAny(((UnityEngine.Object)biome).name, words))
                return place;
        if (biome.idealTemperature < 0.2f)
            return "Snow";
        if (biome.idealMoisture < 0.2f)
            return "Desert";
        return biome.idealMoisture > 0.6f ? "Forest" : "Meadow";
    }

    /// <summary>What the package has for a biome (null = its library was taken out, or is told not to).</summary>
    public static Soundscape BuiltIn(Biome biome, bool night)
    {
        SoundLibrary library = SoundLibrary.Instance;
        if (library == null || !library.world)
            return null;
        string place = PlaceFor(biome);
        return (night ? library.Place(place + " Night") : null) ?? library.Place(place);
    }
}
