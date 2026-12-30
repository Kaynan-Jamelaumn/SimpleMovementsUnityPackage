using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Which <see cref="Soundscape"/> is heard. Whoever knows where this machine's player is says so - the dungeon, its floor, the
/// room, a fight - and takes it back when it is over; nobody needs to know of the others. Each part (music, the air, sounds from
/// around, echo) comes from the most important one that has it.
/// <code>
/// Soundscapes.Set(this, scape, Soundscapes.Script);   // a cutscene, a shop, a boss of your own
/// Soundscapes.Clear(this);                            // back to what was
/// </code>
/// </summary>
public static class Soundscapes
{
    /// <summary>How important they are: a higher number is heard before a lower one.</summary>
    public const int World = 10, Realm = 15, Area = 20, Dungeon = 30, Floor = 40, Room = 50, Fight = 70, Boss = 80, Script = 100;

    internal struct Request
    {
        public object Owner;
        public Soundscape Scape;
        public int Importance;
    }

    private static readonly List<Request> requests = new List<Request>();
    private static SoundscapePlayer player;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        requests.Clear();
        player = null;
        Changed = null;
    }

    /// <summary>Raised when something was set or taken back.</summary>
    public static event Action Changed;

    /// <summary>Has <paramref name="owner"/>'s place sound like this until it says otherwise. Null takes it back.</summary>
    public static void Set(object owner, Soundscape scape, int importance)
    {
        if (owner == null || !GameAudio.Enabled)
            return;
        if (scape == null)
        {
            Clear(owner);
            return;
        }
        for (int i = 0; i < requests.Count; i++)
        {
            Request r = requests[i];
            if (!ReferenceEquals(r.Owner, owner))
                continue;
            if (r.Scape == scape && r.Importance == importance)
                return;
            requests.RemoveAt(i);
            break;
        }
        // The most important first; of two alike the one that came last.
        int at = 0;
        while (at < requests.Count && requests[at].Importance > importance)
            at++;
        requests.Insert(at, new Request { Owner = owner, Scape = scape, Importance = importance });
        Tell();
    }

    public static void Clear(object owner)
    {
        for (int i = requests.Count - 1; i >= 0; i--)
            if (ReferenceEquals(requests[i].Owner, owner))
            {
                requests.RemoveAt(i);
                Tell();
            }
    }

    /// <summary>What is heard now, part by part (null = nothing has said anything about it).</summary>
    public static Soundscape MusicFrom => First(s => s.silence || s.HasMusic);
    public static Soundscape AirFrom => First(s => s.HasAmbience);
    public static Soundscape ScatteredFrom => First(s => s.HasScattered);
    public static SoundEcho Echo
    {
        get
        {
            Soundscape s = First(x => x.echo != SoundEcho.AsAround);
            return s != null ? s.echo : SoundEcho.None;
        }
    }

    internal static IReadOnlyList<Request> Requests => requests;

    private static Soundscape First(Predicate<Soundscape> has)
    {
        foreach (Request r in requests)
            if (r.Scape != null && has(r.Scape))
                return r.Scape;
        return null;
    }

    private static void Tell()
    {
        if (player == null && Application.isPlaying)
        {
            var go = new GameObject("[Soundscapes]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            player = go.AddComponent<SoundscapePlayer>();
        }
        if (player != null)
            player.Look();
        Changed?.Invoke();
    }
}

/// <summary>Plays what <see cref="Soundscapes"/> says, through the <see cref="SoundManager"/> (one is made when there is none). Made by it.</summary>
internal sealed class SoundscapePlayer : MonoBehaviour
{
    private Soundscape music, air, around;
    private FadingTrack along;
    private AudioReverbZone zone;
    private SoundEcho echo = SoundEcho.None;
    private float[] next = new float[0];
    private float quietUntil;
    private bool waiting;
    private int lastPiece = -1;

    private static SoundManager Manager
    {
        get
        {
            if (SoundManager.Instance == null && FindAnyObjectByType<SoundManager>() == null)
                new GameObject("Sound Manager").AddComponent<SoundManager>();
            return SoundManager.Instance;
        }
    }

    /// <summary>Something was said or taken back: goes over to what is to be heard now.</summary>
    internal void Look()
    {
        SoundManager manager = Manager;
        if (manager == null)
            return;
        Soundscape was = music;
        music = Soundscapes.MusicFrom;
        if (music != was)
        {
            waiting = false;
            lastPiece = -1;
            if (music != null && !music.silence)
            {
                // (Coming back to what plays anyway - out of a room without music of its own - changes nothing.)
                AudioClip playing = manager.IsMusicPlaying() ? manager.GetCurrentMusicClip() : null;
                int known = playing != null ? Array.IndexOf(music.music, playing) : -1;
                Next(manager, known, music.fade);
            }
            else if (music != null || was != null)
                manager.StopMusic(true, (music != null ? music : was).fade);
        }
        Soundscape airWas = air;
        air = Soundscapes.AirFrom;
        if (air != airWas)
        {
            if (along == null)
            {
                var source = new GameObject("Along With The Ambience").AddComponent<AudioSource>();
                source.transform.SetParent(transform, false);
                along = new FadingTrack(AudioCategory.Ambient, source);
            }
            float fade = (air != null ? air : airWas).fade;
            if (air != null && air.ambience != null)
                manager.PlayAmbient(air.ambience, air.ambienceVolume, fade);
            else
                manager.StopAmbient(true, fade);
            along.Play(air != null ? air.alongWithIt : null, air != null ? air.alongVolume : 1f, fade);
        }
        Soundscape scattered = Soundscapes.ScatteredFrom;
        if (scattered != around)
        {
            around = scattered;
            next = new float[around != null ? around.scattered.Count : 0];
            for (int i = 0; i < next.Length; i++)
                next[i] = Time.time + Between(around.scattered[i].every) * UnityEngine.Random.value;
        }
        SetEcho(SoundLibrary.Instance == null || SoundLibrary.Instance.echo ? Soundscapes.Echo : SoundEcho.None);
    }

    private void Next(SoundManager manager, int piece, float fade)
    {
        int count = 0;
        foreach (AudioClip clip in music.music)
            if (clip != null)
                count++;
        if (piece < 0)
        {
            piece = UnityEngine.Random.Range(0, music.music.Length);
            for (int n = 0; n < music.music.Length && (music.music[piece] == null || (count > 1 && piece == lastPiece)); n++)
                piece = (piece + 1) % music.music.Length;
        }
        lastPiece = piece;
        waiting = false;
        manager.PlayMusic(music.music[piece], music.musicVolume, fade, count == 1 && music.quiet.y <= 0f);
    }

    private void Update()
    {
        float now = Time.unscaledTime;
        along?.Tick(Time.unscaledDeltaTime);
        SoundManager manager = SoundManager.Instance;
        if (manager == null)
            return;
        if (music != null && !music.silence && manager.HasMusicEnded)
        {
            if (!waiting)
            {
                waiting = true;
                quietUntil = now + Between(music.quiet);
            }
            if (now >= quietUntil)
                Next(manager, -1, 0f);
        }
        if (!GameAudio.TryGetListenerPosition(out Vector3 ears))
            return;
        if (zone != null)
            zone.transform.position = ears;
        if (around == null || Time.timeScale <= 0f)
            return;
        for (int i = 0; i < next.Length && i < around.scattered.Count; i++)
        {
            if (Time.time < next[i])
                continue;
            ScatteredSound s = around.scattered[i];
            next[i] = Time.time + Mathf.Max(0.3f, Between(s.every));
            float angle = UnityEngine.Random.value * Mathf.PI * 2f, far = Mathf.Max(0.5f, Between(s.distance));
            s.sound.Play(ears + new Vector3(Mathf.Cos(angle) * far, s.height, Mathf.Sin(angle) * far), 1f, 1f, AudioCategory.Ambient);
        }
    }

    private void SetEcho(SoundEcho to)
    {
        if (to == echo)
            return;
        echo = to;
        if (zone == null)
        {
            if (to == SoundEcho.None)
                return;
            zone = new GameObject("Echo").AddComponent<AudioReverbZone>();
            zone.transform.SetParent(transform, false);
            // (It goes with the ears, so its size does not matter as long as they are inside.)
            zone.minDistance = 400f;
            zone.maxDistance = 500f;
        }
        zone.reverbPreset = Soundscape.PresetOf(to);
        zone.enabled = to != SoundEcho.None;
    }

    private static float Between(Vector2 range) => UnityEngine.Random.Range(Mathf.Min(range.x, range.y), Mathf.Max(range.x, range.y));
}
