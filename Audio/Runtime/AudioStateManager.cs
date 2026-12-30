using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using System.Linq;

public class AudioStateManager
{
    // Audio state management
    private Stack<AudioState> audioStateStack;
    private Dictionary<string, AudioSnapshot> audioSnapshots;

    // References to other managers
    private MusicManager musicManager;
    private AmbientManager ambientManager;


    public void Initialize(MusicManager music, AmbientManager ambient)
    {
        musicManager = music;
        ambientManager = ambient;

        audioStateStack = new Stack<AudioState>();
        audioSnapshots = new Dictionary<string, AudioSnapshot>();
    }

    // Audio state management
    public void PushAudioState(string stateName)
    {
        AudioState state = new AudioState
        {
            name = stateName,
            musicClip = musicManager.GetCurrentMusicClip(),
            ambientClip = ambientManager.GetCurrentAmbientClip(),
            musicVolume = GetMusicVolume(),
            ambientVolume = GetAmbientVolume(),
            musicPaused = musicManager.IsMusicPaused(),
            ambientPaused = ambientManager.IsAmbientPaused(),
            timestamp = Time.time
        };

        audioStateStack.Push(state);
    }

    public void PopAudioState()
    {
        if (audioStateStack.Count > 0)
        {
            AudioState state = audioStateStack.Pop();

            // Restore audio state
            if (state.musicClip != null)
                musicManager.PlayMusic(state.musicClip, false);
            if (state.ambientClip != null)
                ambientManager.PlayAmbient(state.ambientClip, false);

            SetMusicVolume(state.musicVolume);
            SetAmbientVolume(state.ambientVolume);

            if (state.musicPaused) musicManager.PauseMusic();
            if (state.ambientPaused) ambientManager.PauseAmbient();
        }
    }

    // Audio snapshot system
    public void RegisterAudioSnapshot(string name, AudioMixerSnapshot snapshot, float transitionTime = 1f)
    {
        audioSnapshots[name] = new AudioSnapshot
        {
            name = name,
            mixerSnapshot = snapshot,
            transitionTime = transitionTime
        };
    }

    public void TransitionToSnapshot(string snapshotName)
    {
        if (audioSnapshots.ContainsKey(snapshotName))
        {
            var snapshot = audioSnapshots[snapshotName];
            snapshot.mixerSnapshot.TransitionTo(snapshot.transitionTime);
        }
    }

    // Audio analytics
    public Dictionary<string, int> GetSoundPlayCounts()
    {
        // This would require tracking play counts - implement as needed
        return new Dictionary<string, int>();
    }

    private float GetMusicVolume() => musicManager.Volume;

    private float GetAmbientVolume() => ambientManager.Volume;

    private void SetMusicVolume(float volume) => musicManager.Volume = volume;

    private void SetAmbientVolume(float volume) => ambientManager.Volume = volume;
}
