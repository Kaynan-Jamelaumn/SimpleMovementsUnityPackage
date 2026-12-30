using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using System.Linq;
using System;

public class MusicManager
{
    // Events
    public static event System.Action<string> OnMusicChanged;

    /// <summary>The music itself: two sources that change over (see <see cref="FadingTrack"/>).</summary>
    private FadingTrack track;

    // Music playlist system
    private Queue<AudioClip> musicPlaylist;
    private bool shufflePlaylist = false;
    private bool loopPlaylist = true;

    // Fade settings
    private float musicFadeSpeed;

    public void Initialize(MonoBehaviour monoBehaviour, AudioSource musicSource, float fadeSpeed)
    {
        track = new FadingTrack(AudioCategory.Music, musicSource);
        musicFadeSpeed = fadeSpeed;

        musicPlaylist = new Queue<AudioClip>();
    }

    /// <summary>The source the music plays from now (it changes from one piece to the next).</summary>
    public AudioSource Source => track.Source;

    /// <summary>To be called every frame, with the seconds that really passed.</summary>
    public void Tick(float seconds) => track.Tick(seconds);

    /// <summary>Goes over to a piece: the old one fades while the new one comes up.</summary>
    public void PlayMusic(AudioClip musicClip, bool fadeIn = true, float fadeTime = -1f) =>
        PlayMusic(musicClip, 1f, fadeIn ? (fadeTime < 0f ? musicFadeSpeed : fadeTime) : 0f, true);

    /// <param name="volume">How loud this piece is (0-1); the music slider comes on top.</param>
    /// <param name="loop">Off: it ends (<see cref="HasEnded"/>), for a piece that others follow.</param>
    public void PlayMusic(AudioClip musicClip, float volume, float fadeTime, bool loop)
    {
        if (musicClip == null) return;
        bool other = track.Clip != musicClip;
        track.Play(musicClip, volume, fadeTime, loop);
        if (other)
            OnMusicChanged?.Invoke(musicClip.name);
    }

    public void StopMusic(bool fadeOut = true, float fadeTime = -1f) => track.Stop(fadeOut ? (fadeTime < 0f ? musicFadeSpeed : fadeTime) : 0f);

    public void PauseMusic() => track.Pause();

    public void ResumeMusic() => track.Resume();

    public void SetMusicPitch(float pitch) => track.Source.pitch = pitch;

    /// <summary>Turns the music down for a reason (a voice, the pause menu); 1 = back to normal. See <see cref="FadingTrack.Turn"/>.</summary>
    public void Turn(object reason, float factor, float seconds) => track.Turn(reason, factor, seconds);

    /// <summary>Loudness of the music (0-1), under the slider.</summary>
    public float Volume
    {
        get => track.Volume;
        set => track.Volume = value;
    }

    /// <summary>The piece that was to play once is over.</summary>
    public bool HasEnded => track.IsOver;

    // Music playlist system
    public void AddToPlaylist(AudioClip clip)
    {
        if (clip != null)
            musicPlaylist.Enqueue(clip);
    }

    public void PlayNextInPlaylist()
    {
        if (musicPlaylist.Count > 0)
        {
            AudioClip nextClip = musicPlaylist.Dequeue();
            PlayMusic(nextClip);

            if (loopPlaylist)
                musicPlaylist.Enqueue(nextClip);
        }
    }

    public void ShufflePlaylist(bool enable)
    {
        shufflePlaylist = enable;
        if (enable && musicPlaylist.Count > 0)
        {
            // Convert to list, shuffle, convert back to queue
            var playlistList = musicPlaylist.ToList();
            for (int i = 0; i < playlistList.Count; i++)
            {
                var temp = playlistList[i];
                int randomIndex = UnityEngine.Random.Range(i, playlistList.Count);
                playlistList[i] = playlistList[randomIndex];
                playlistList[randomIndex] = temp;
            }

            musicPlaylist.Clear();
            foreach (var clip in playlistList)
                musicPlaylist.Enqueue(clip);
        }
    }

    // Additional playlist management methods
    public void ClearPlaylist()
    {
        musicPlaylist.Clear();
    }

    public int GetPlaylistCount()
    {
        return musicPlaylist.Count;
    }

    public bool IsPlaylistEmpty()
    {
        return musicPlaylist.Count == 0;
    }

    public void SetLoopPlaylist(bool loop)
    {
        loopPlaylist = loop;
    }

    public bool IsPlaylistLooping()
    {
        return loopPlaylist;
    }

    public bool IsPlaylistShuffled()
    {
        return shufflePlaylist;
    }

    // Pause system integration
    public void OnGamePaused() => track.Turn(this, 0.3f, 0.5f);

    public void OnGameResumed() => track.Turn(this, 1f, 0.5f);

    // Getters
    public bool IsMusicPlaying() => track.IsPlaying;
    public bool IsMusicPaused() => track.IsPaused;
    public AudioClip GetCurrentMusicClip() => track.Clip;
}
