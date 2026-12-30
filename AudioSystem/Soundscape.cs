using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>How a place throws sounds back.</summary>
public enum SoundEcho
{
    [Tooltip("As it is around: the floor's in a room, the dungeon's on a floor.")]
    AsAround,
    None,
    Room,
    StoneRoom,
    Corridor,
    Hall,
    Cathedral,
    Cave,
    Sewer,
    Forest,
    Mountains,
    Strange,
}

/// <summary>A sound that is heard now and then from somewhere around the player: a drop, a creak, an owl.</summary>
[Serializable]
public class ScatteredSound
{
    public string name = "";
    public SoundSet sound = new SoundSet();
    [Tooltip("Seconds between two of them: one between the two values is picked each time.")]
    public Vector2 every = new Vector2(8f, 22f);
    [Tooltip("How far from the player it comes from (metres): one between the two values is picked each time.")]
    public Vector2 distance = new Vector2(6f, 16f);
    [Tooltip("How far above the player's ears it comes from (metres, below 0 = beneath).")]
    public float height = 1f;
}

/// <summary>
/// What a place sounds like: music, the sound of the air, sounds that come from somewhere around now and then, and the echo.
/// Everything is optional. Several can apply at once - the dungeon's, its floor's, the room's - and each part is taken from the
/// nearest one that has it: a room with only an echo keeps the floor's music.
/// <para>Create ▸ SimpleMovements ▸ Audio ▸ Soundscape. Played by <see cref="Soundscapes"/>.</para>
/// </summary>
[CreateAssetMenu(menuName = "SimpleMovements/Audio/Soundscape", fileName = "Soundscape")]
public class Soundscape : ScriptableObject
{
    [Header("Music")]
    [Tooltip("One is picked at random; with several, another one follows when it ends. Empty = the music that plays around goes on.")]
    public AudioClip[] music = new AudioClip[0];
    [Range(0f, 1f)] public float musicVolume = 0.7f;
    [Tooltip("Seconds of quiet between two pieces: one between the two values is picked each time. 0 and 0 = the music never stops.")]
    public Vector2 quiet = Vector2.zero;
    [Tooltip("No music here, although there is some around: a silence that makes people careful.")]
    public bool silence;

    [Header("The air")]
    [Tooltip("A loop: wind, water, insects. Empty = the one from around goes on.")]
    public AudioClip ambience;
    [Range(0f, 1f)] public float ambienceVolume = 0.8f;
    [Tooltip("A second loop on top of the first, for example a fire. It goes on with the first one from around when both are empty.")]
    public AudioClip alongWithIt;
    [Range(0f, 1f)] public float alongVolume = 0.6f;

    [Header("From somewhere around")]
    [Tooltip("Sounds heard now and then from around the player. Empty = those from around go on.")]
    public List<ScatteredSound> scattered = new List<ScatteredSound>();

    [Header("How it sounds there")]
    public SoundEcho echo = SoundEcho.AsAround;
    [Tooltip("Seconds in which it takes over from what was heard before.")]
    [Range(0.1f, 10f)] public float fade = 3f;

    public bool HasMusic
    {
        get
        {
            if (music != null)
                foreach (AudioClip clip in music)
                    if (clip != null)
                        return true;
            return false;
        }
    }

    public bool HasAmbience => ambience != null || alongWithIt != null;

    public bool HasScattered
    {
        get
        {
            if (scattered != null)
                foreach (ScatteredSound s in scattered)
                    if (s != null && s.sound != null && s.sound.HasSound)
                        return true;
            return false;
        }
    }

    /// <summary>It says nothing at all.</summary>
    public bool IsEmpty => !silence && !HasMusic && !HasAmbience && !HasScattered && echo == SoundEcho.AsAround;

    /// <summary>One made of two loops, for code (it is not saved).</summary>
    public static Soundscape Of(AudioClip music, AudioClip ambience, float fade)
    {
        var made = CreateInstance<Soundscape>();
        made.hideFlags = HideFlags.DontSave;
        made.name = music != null ? music.name : ambience != null ? ambience.name : "Silence";
        made.music = music != null ? new[] { music } : new AudioClip[0];
        made.musicVolume = made.ambienceVolume = 1f;
        made.ambience = ambience;
        made.fade = Mathf.Max(0.1f, fade);
        return made;
    }

    /// <summary>The echo as Unity knows it.</summary>
    public static AudioReverbPreset PresetOf(SoundEcho echo)
    {
        switch (echo)
        {
            case SoundEcho.Room: return AudioReverbPreset.Room;
            case SoundEcho.StoneRoom: return AudioReverbPreset.Stoneroom;
            case SoundEcho.Corridor: return AudioReverbPreset.StoneCorridor;
            case SoundEcho.Hall: return AudioReverbPreset.Hallway;
            case SoundEcho.Cathedral: return AudioReverbPreset.Concerthall;
            case SoundEcho.Cave: return AudioReverbPreset.Cave;
            case SoundEcho.Sewer: return AudioReverbPreset.SewerPipe;
            case SoundEcho.Forest: return AudioReverbPreset.Forest;
            case SoundEcho.Mountains: return AudioReverbPreset.Mountains;
            case SoundEcho.Strange: return AudioReverbPreset.Dizzy;
            default: return AudioReverbPreset.Off;
        }
    }
}
