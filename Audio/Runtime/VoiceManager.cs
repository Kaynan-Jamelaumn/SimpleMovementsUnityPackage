using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using System;

public class VoiceManager
{
    // Audio mixer groups
    private AudioMixerGroup voiceMixerGroup;

    // Dynamic audio adjustment
    private bool isDuckingEnabled = true;
    private float duckingAmount = 0.3f;
    private List<AudioSource> voiceSourcesForDucking;

    // Parent transform for voice sources
    private Transform parentTransform;

    // MonoBehaviour reference for coroutines
    private MonoBehaviour monoBehaviourRef;

    // References to other managers for ducking
    private MusicManager musicManager;
    private AmbientManager ambientManager;

    // How many voice lines are playing for which the music and the ambience are turned down.
    private int activeDucks;

    public void Initialize(MonoBehaviour monoBehaviour, Transform parent, AudioMixerGroup voiceGroup,
                          MusicManager music, AmbientManager ambient)
    {
        monoBehaviourRef = monoBehaviour;
        parentTransform = parent;
        voiceMixerGroup = voiceGroup;
        musicManager = music;
        ambientManager = ambient;

        voiceSourcesForDucking = new List<AudioSource>();
    }

    // Audio ducking system for voice/dialogue
    public void EnableDucking(bool enable, float duckAmount = 0.3f)
    {
        isDuckingEnabled = enable;
        duckingAmount = duckAmount;
    }

    public void PlayVoice(AudioClip voiceClip, float volume = 1f, System.Action onComplete = null)
    {
        if (voiceClip == null) return;

        // Create temporary voice source
        GameObject voiceObject = new GameObject("Voice_Temp");
        voiceObject.transform.SetParent(parentTransform);
        AudioSource voiceSource = voiceObject.AddComponent<AudioSource>();
        voiceSource.outputAudioMixerGroup = voiceMixerGroup;
        voiceSource.clip = voiceClip;
        GameAudio.SetLevel(voiceSource, volume, AudioCategory.Voice);
        voiceSource.Play();

        voiceSourcesForDucking.Add(voiceSource);

        // Duck other audio (it calls onComplete once the music is back up)
        bool ducks = isDuckingEnabled;
        if (ducks)
        {
            monoBehaviourRef.StartCoroutine(DuckAudioForVoice(voiceSource, onComplete));
        }

        // Cleanup when finished (and onComplete, when nothing was ducked)
        monoBehaviourRef.StartCoroutine(CleanupVoiceSource(voiceSource, ducks ? null : onComplete));
    }

    public void StopAllVoice()
    {
        foreach (var voiceSource in voiceSourcesForDucking)
        {
            if (voiceSource != null)
                voiceSource.Stop();
        }
    }

    private IEnumerator DuckAudioForVoice(AudioSource voiceSource, System.Action onComplete)
    {
        activeDucks++;
        Turn(duckingAmount);
        yield return new WaitWhile(() => voiceSource != null && voiceSource.isPlaying);

        // Back up, once the last line has ended.
        activeDucks = Mathf.Max(0, activeDucks - 1);
        if (activeDucks == 0)
        {
            Turn(1f);
            yield return new WaitForSecondsRealtime(0.5f);
        }

        onComplete?.Invoke();
    }

    private void Turn(float factor)
    {
        musicManager.Turn(this, factor, 0.5f);
        ambientManager.Turn(this, factor, 0.5f);
    }

    private IEnumerator CleanupVoiceSource(AudioSource voiceSource, System.Action onComplete)
    {
        yield return new WaitWhile(() => voiceSource != null && voiceSource.isPlaying);

        voiceSourcesForDucking.Remove(voiceSource);
        if (voiceSource != null)
        {
            GameAudio.Forget(voiceSource);
            UnityEngine.Object.Destroy(voiceSource.gameObject);
        }
        onComplete?.Invoke();
    }
}