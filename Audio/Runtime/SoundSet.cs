using System;
using UnityEngine;

/// <summary>
/// A sound with its takes: one of the clips is played each time (never the same twice in a row), a little higher or lower.
/// For lists inside other assets; an <see cref="AudioCue"/> is the same as an asset of its own, with an effect.
/// </summary>
[Serializable]
public class SoundSet
{
    [Tooltip("One is picked each time, never the same twice in a row.")]
    public AudioClip[] clips = new AudioClip[0];
    [Range(0f, 1f)] public float volume = 1f;
    [Tooltip("Lowest and highest pitch: one between them is picked each time (1 and 1 = as recorded).")]
    public Vector2 pitch = new Vector2(0.95f, 1.05f);
    [Tooltip("Metres it is heard. 0 = it fades like any sound.")]
    [Min(0f)] public float maxDistance = 25f;

    [NonSerialized] private int last = -1;

    /// <summary>Has it something to play?</summary>
    public bool HasSound
    {
        get
        {
            if (clips != null)
                foreach (AudioClip clip in clips)
                    if (clip != null)
                        return true;
            return false;
        }
    }

    /// <summary>One of the clips (null = it has none).</summary>
    public AudioClip Pick()
    {
        if (!HasSound)
            return null;
        int i = UnityEngine.Random.Range(0, clips.Length);
        for (int n = 0; n < clips.Length; n++, i++)
        {
            int k = i % clips.Length;
            if (clips[k] == null || (k == last && Takes > 1))
                continue;
            last = k;
            return clips[k];
        }
        return null;
    }

    private int Takes
    {
        get
        {
            int n = 0;
            foreach (AudioClip clip in clips)
                if (clip != null)
                    n++;
            return n;
        }
    }

    /// <summary>Plays it at a place. False when nobody could hear it, or it has no clip.</summary>
    public bool Play(Vector3 at, float volumeScale = 1f, float pitchScale = 1f, AudioCategory category = AudioCategory.SFX, float spatialBlend = 1f)
    {
        if (!GameAudio.Enabled || (spatialBlend > 0.99f && !GameAudio.Audible(at, maxDistance)))
            return false;
        AudioClip clip = Pick();
        if (clip == null)
            return false;
        float high = Mathf.Lerp(Mathf.Min(pitch.x, pitch.y), Mathf.Max(pitch.x, pitch.y), UnityEngine.Random.value);
        GameAudio.Play(clip, at, volume * volumeScale, (high <= 0f ? 1f : high) * pitchScale, category, spatialBlend, maxDistance);
        return true;
    }

    /// <summary>Plays one that may be missing.</summary>
    public static bool Play(SoundSet sound, Vector3 at, float volumeScale = 1f) => sound != null && sound.Play(at, volumeScale);
}
