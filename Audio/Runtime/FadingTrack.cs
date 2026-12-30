using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One line of sound that changes over from one clip to the next: two sources, the new one comes up while the old one goes down.
/// The music, the ambience. Changing again in the middle of a change is fine, and a clip that comes back within a while goes on
/// where it was. Other things can turn it down for a time without knowing of each other (<see cref="Turn"/>).
/// </summary>
public sealed class FadingTrack
{
    private sealed class Side
    {
        public AudioSource Source;
        /// <summary>0..1, where it is and where it goes, and how fast (per second).</summary>
        public float At, To, Speed;
        public float Volume = 1f;
    }

    private struct Turned
    {
        public float At, To, Speed;
    }

    private struct Left
    {
        public float Time, When;
    }

    /// <summary>Seconds after which a clip that comes back starts from its beginning.</summary>
    private const float Remembers = 120f;

    private readonly AudioCategory category;
    private readonly Side[] sides = { new Side(), new Side() };
    private readonly Dictionary<object, Turned> turned = new Dictionary<object, Turned>();
    private readonly List<object> scratch = new List<object>();
    private readonly Dictionary<AudioClip, Left> places = new Dictionary<AudioClip, Left>();
    private int now;
    private float clock, volume = 1f;

    public FadingTrack(AudioCategory category, AudioSource first)
    {
        this.category = category;
        sides[0].Source = first;
        Prepare(first);
    }

    /// <summary>What plays, or comes up (null = nothing).</summary>
    public AudioClip Clip { get; private set; }
    /// <summary>The source it plays from.</summary>
    public AudioSource Source => sides[now].Source;
    public bool IsPaused { get; private set; }
    public bool IsPlaying => sides[now].Source != null && sides[now].Source.isPlaying;
    /// <summary>Loudness of the whole line (0-1), on top of what each clip is played with.</summary>
    public float Volume
    {
        get => volume;
        set
        {
            volume = Mathf.Clamp01(value);
            Apply();
        }
    }
    /// <summary>The piece ended by itself, or never began.</summary>
    public bool IsOver => Clip != null && !IsPaused && !IsPlaying && !AudioListener.pause;

    private void Prepare(AudioSource source)
    {
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.bypassReverbZones = true;
        source.priority = 0;
    }

    /// <summary>Goes over to a clip within <paramref name="fade"/> seconds (0 = at once). A clip that already plays goes on.</summary>
    public void Play(AudioClip clip, float loudness = 1f, float fade = 0f, bool loop = true, bool goOn = true)
    {
        if (clip == null)
        {
            Stop(fade);
            return;
        }
        Side side = sides[now];
        IsPaused = false;
        if (Clip == clip && side.Source != null && side.Source.isPlaying)
        {
            side.Volume = loudness;
            side.Source.loop = loop;
            Send(side, 1f, fade);
            Apply();
            return;
        }
        if (side.Source != null && side.Source.isPlaying)
        {
            Remember(side);
            if (fade > 0f)
            {
                Send(side, 0f, fade);
                now = 1 - now;
                side = Other(side);
                if (side.Source.isPlaying)
                    Remember(side);
            }
        }
        side.Source.Stop();
        side.Source.clip = clip;
        side.Source.loop = loop;
        side.Source.time = goOn && places.TryGetValue(clip, out Left left) && clock - left.When < Remembers && left.Time < clip.length - 1f ? left.Time : 0f;
        side.Volume = loudness;
        side.At = fade > 0f ? 0f : 1f;
        Send(side, 1f, fade);
        Clip = clip;
        Apply();
        side.Source.Play();
    }

    public void Stop(float fade = 0f)
    {
        Clip = null;
        IsPaused = false;
        foreach (Side side in sides)
        {
            if (side.Source == null || !side.Source.isPlaying)
                continue;
            Remember(side);
            Send(side, 0f, fade);
            if (fade <= 0f)
                side.Source.Stop();
        }
        Apply();
    }

    public void Pause()
    {
        if (!IsPlaying)
            return;
        IsPaused = true;
        foreach (Side side in sides)
            if (side.Source != null)
                side.Source.Pause();
    }

    public void Resume()
    {
        if (!IsPaused)
            return;
        IsPaused = false;
        foreach (Side side in sides)
            if (side.Source != null)
                side.Source.UnPause();
    }

    /// <summary>
    /// Turns the line down to <paramref name="factor"/> for a reason, within some seconds: somebody speaks, the game is paused.
    /// Several reasons multiply. 1 takes the reason away again.
    /// </summary>
    public void Turn(object reason, float factor, float seconds)
    {
        if (reason == null)
            return;
        factor = Mathf.Clamp01(factor);
        if (!turned.TryGetValue(reason, out Turned t))
        {
            if (factor >= 1f)
                return;
            t.At = 1f;
        }
        t.To = factor;
        t.Speed = seconds > 0f ? Mathf.Abs(factor - t.At) / seconds : float.PositiveInfinity;
        turned[reason] = t;
        if (seconds <= 0f)
            Tick(0f);
    }

    /// <summary>To be called every frame, with the seconds that really passed.</summary>
    public void Tick(float seconds)
    {
        if (!IsPaused)
        {
            clock += seconds;
            foreach (Side side in sides)
            {
                if (side.Source == null || side.At == side.To)
                    continue;
                side.At = Towards(side.At, side.To, side.Speed, seconds);
                if (side.At <= 0f && side.To <= 0f)
                    side.Source.Stop();
            }
        }
        if (turned.Count > 0)
        {
            scratch.Clear();
            scratch.AddRange(turned.Keys);
            foreach (object reason in scratch)
            {
                Turned t = turned[reason];
                t.At = Towards(t.At, t.To, t.Speed, seconds);
                if (t.At >= 1f && t.To >= 1f)
                    turned.Remove(reason);
                else
                    turned[reason] = t;
            }
        }
        Apply();
    }

    private static float Towards(float at, float to, float speed, float seconds) =>
        float.IsInfinity(speed) ? to : Mathf.MoveTowards(at, to, speed * seconds);

    private static void Send(Side side, float to, float fade)
    {
        side.To = to;
        side.Speed = fade > 0f ? 1f / fade : float.PositiveInfinity;
        if (fade <= 0f)
            side.At = to;
    }

    private Side Other(Side side)
    {
        Side other = side == sides[0] ? sides[1] : sides[0];
        if (other.Source == null)
        {
            var go = new GameObject(side.Source.gameObject.name + " 2");
            go.transform.SetParent(side.Source.transform.parent, false);
            other.Source = go.AddComponent<AudioSource>();
            other.Source.outputAudioMixerGroup = side.Source.outputAudioMixerGroup;
            Prepare(other.Source);
        }
        other.Source.pitch = side.Source.pitch;
        return other;
    }

    private void Remember(Side side)
    {
        if (side.Source.clip == null)
            return;
        if (places.Count > 40)
            places.Clear();
        places[side.Source.clip] = new Left { Time = side.Source.time, When = clock };
    }

    private void Apply()
    {
        float all = volume;
        foreach (Turned t in turned.Values)
            all *= t.At;
        foreach (Side side in sides)
            if (side.Source != null)
                // (Along a quarter of a circle: in the middle of a change both together are as loud as one.)
                GameAudio.SetLevel(side.Source, Mathf.Sin(side.At * Mathf.PI * 0.5f) * side.Volume * all, category);
    }
}
