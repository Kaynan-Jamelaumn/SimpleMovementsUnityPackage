using UnityEngine;

/// <summary>The sound of the air around the player: a loop that changes over to the next one (see <see cref="FadingTrack"/>).</summary>
public class AmbientManager
{
    private FadingTrack track;
    private float ambientFadeSpeed;

    public void Initialize(MonoBehaviour monoBehaviour, AudioSource ambientSource, float fadeSpeed)
    {
        track = new FadingTrack(AudioCategory.Ambient, ambientSource);
        ambientFadeSpeed = fadeSpeed;
    }

    /// <summary>The source it plays from now (it changes from one loop to the next).</summary>
    public AudioSource Source => track.Source;

    /// <summary>To be called every frame, with the seconds that really passed.</summary>
    public void Tick(float seconds) => track.Tick(seconds);

    public void PlayAmbient(AudioClip ambientClip, bool fadeIn = true, float fadeTime = -1f) =>
        PlayAmbient(ambientClip, 1f, fadeIn ? (fadeTime < 0f ? ambientFadeSpeed : fadeTime) : 0f);

    /// <param name="volume">How loud this loop is (0-1); the ambient slider comes on top.</param>
    public void PlayAmbient(AudioClip ambientClip, float volume, float fadeTime)
    {
        if (ambientClip != null)
            track.Play(ambientClip, volume, fadeTime);
    }

    public void StopAmbient(bool fadeOut = true, float fadeTime = -1f) => track.Stop(fadeOut ? (fadeTime < 0f ? ambientFadeSpeed : fadeTime) : 0f);

    public void PauseAmbient() => track.Pause();

    public void ResumeAmbient() => track.Resume();

    /// <summary>Turns it down for a reason (a voice, the pause menu); 1 = back to normal. See <see cref="FadingTrack.Turn"/>.</summary>
    public void Turn(object reason, float factor, float seconds) => track.Turn(reason, factor, seconds);

    /// <summary>Loudness of the ambience (0-1), under the slider.</summary>
    public float Volume
    {
        get => track.Volume;
        set => track.Volume = value;
    }

    // Pause system integration
    public void OnGamePaused() => track.Turn(this, 0.2f, 0.5f);

    public void OnGameResumed() => track.Turn(this, 1f, 0.5f);

    // Getters
    public bool IsAmbientPlaying() => track.IsPlaying;
    public bool IsAmbientPaused() => track.IsPaused;
    public AudioClip GetCurrentAmbientClip() => track.Clip;
}
