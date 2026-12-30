using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Sounds for the weather when no clips are assigned: rain, wind, hail, a sandstorm, a tornado's roar and thunder, worked out once when
/// they are first needed (beside the game, on another thread) and kept while the weather runs. The loops join their ends without a click.
/// </summary>
internal static class WeatherSounds
{
    internal enum Kind { Rain, Wind, Hail, Sand, Tornado, ThunderNear, ThunderNear2, ThunderFar, ThunderFar2, Crackle }

    internal const int Rate = 22050;

    private static readonly Dictionary<Kind, AudioClip> clips = new Dictionary<Kind, AudioClip>();
    private static readonly Dictionary<Kind, Task<float[]>> making = new Dictionary<Kind, Task<float[]>>();

    /// <summary>The sound, or null while it is still being worked out.</summary>
    public static AudioClip Get(Kind kind)
    {
        if (clips.TryGetValue(kind, out AudioClip clip) && clip != null)
            return clip;
        if (!making.TryGetValue(kind, out Task<float[]> work))
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            work = Task.FromResult(Make(kind)); // no threads there
#else
            work = Task.Run(() => Make(kind));
#endif
            making[kind] = work;
        }
        if (!work.IsCompleted)
            return null;
        making.Remove(kind);
        if (work.IsFaulted)
        {
            Debug.LogException(work.Exception);
            return null;
        }
        float[] wave = work.Result;
        clip = AudioClip.Create("Weather " + kind, wave.Length, 1, Rate, false);
        clip.hideFlags = HideFlags.HideAndDontSave;
        clip.SetData(wave, 0);
        clips[kind] = clip;
        return clip;
    }

    public static void Delete()
    {
        foreach (AudioClip clip in clips.Values)
            WeatherView.Destroy(clip);
        clips.Clear();
        making.Clear();
    }

    // Touches nothing of Unity but plain numbers: it runs on another thread.
    internal static float[] Make(Kind kind)
    {
        var random = new System.Random(100 + (int)kind);
        switch (kind)
        {
            case Kind.Rain: return Loop(Rain, 6f, random, 0.16f);
            case Kind.Wind: return Loop(Wind, 11f, random, 0.17f);
            case Kind.Hail: return Loop(Hail, 5f, random, 0.13f);
            case Kind.Sand: return Loop(Sand, 9f, random, 0.16f);
            case Kind.Tornado: return Loop(Roar, 8f, random, 0.24f);
            case Kind.ThunderNear: return Level(Thunder(random, 5.5f, 1f), 0.95f);
            case Kind.ThunderNear2: return Level(Thunder(random, 6.5f, 0.8f), 0.95f);
            case Kind.ThunderFar: return Level(Thunder(random, 8f, 0.12f), 0.8f);
            case Kind.ThunderFar2: return Level(Thunder(random, 9.5f, 0f), 0.75f);
            default: return Level(Crackle(random), 0.7f);
        }
    }

    private static float White(System.Random r) => (float)r.NextDouble() * 2f - 1f;

    // A filter that lets low sounds through up to a frequency.
    private struct Low
    {
        private float a, b;
        public float Pass(float x, float hertz)
        {
            float k = 1f - Mathf.Exp(-2f * Mathf.PI * hertz / Rate);
            a += k * (x - a);
            b += k * (a - b);
            return b;
        }
    }

    // A filter that rings at a frequency: what makes wind howl.
    private struct Ring
    {
        private float low, band;
        public float Pass(float x, float hertz, float narrow)
        {
            float f = 2f * Mathf.Sin(Mathf.PI * Mathf.Min(hertz, Rate * 0.16f) / Rate);
            low += f * band;
            float high = x - low - narrow * band;
            band += f * high;
            return band;
        }
    }

    // ------------------------------------------------------------------ loops: the second number counts from 0 to 1 over the whole loop

    private static void Rain(float[] on, float loop, System.Random r)
    {
        var body = new Low();
        var hiss = new Low();
        var rumble = new Low();
        for (int i = 0; i < on.Length; i++)
        {
            float t = i / (float)Rate / loop, w = White(r);
            float mid = body.Pass(w, 5200f), low = rumble.Pass(w, 420f);
            float swell = 1f + 0.12f * Mathf.Sin(2f * Mathf.PI * 2f * t) + 0.08f * Mathf.Sin(2f * Mathf.PI * 5f * t + 1f);
            on[i] = ((mid - low) * 0.85f + low * 0.7f + hiss.Pass(White(r), 9000f) * 0.12f) * swell;
        }
        // Single drops, close by.
        for (int n = (int)(on.Length / (float)Rate * 150f); n > 0; n--)
            Drop(on, r, Mathf.Lerp(1300f, 4600f, (float)r.NextDouble()), Mathf.Lerp(0.0016f, 0.005f, (float)r.NextDouble()), 0.16f * (float)(r.NextDouble() * r.NextDouble()) + 0.02f);
    }

    private static void Hail(float[] on, float loop, System.Random r)
    {
        var soft = new Low();
        for (int i = 0; i < on.Length; i++)
            on[i] = soft.Pass(White(r), 1800f) * 0.05f;
        for (int n = (int)(on.Length / (float)Rate * 85f); n > 0; n--)
        {
            float hard = (float)(r.NextDouble() * r.NextDouble());
            int at = Drop(on, r, Mathf.Lerp(900f, 3400f, (float)r.NextDouble()), Mathf.Lerp(0.003f, 0.009f, (float)r.NextDouble()), 0.1f + 0.7f * hard);
            Tick(on, at, Mathf.Lerp(190f, 420f, (float)r.NextDouble()), 0.012f, 0.35f * hard, 0f);
        }
    }

    private static void Wind(float[] on, float loop, System.Random r)
    {
        var low = new Low();
        var howl = new Ring();
        var whistle = new Ring();
        for (int i = 0; i < on.Length; i++)
        {
            float t = 2f * Mathf.PI * i / Rate / loop;
            float a = 0.5f + 0.5f * Mathf.Sin(t * 2f + 0.8f * Mathf.Sin(t)), b = 0.5f + 0.5f * Mathf.Sin(t * 3f + 2f + 0.9f * Mathf.Sin(2f * t));
            float w = White(r);
            float deep = low.Pass(w, 260f + 240f * a) * 1.9f;
            float tone = howl.Pass(w, 210f + 260f * a + 60f * b, 0.32f) * 0.17f;
            float high = whistle.Pass(w, 620f + 420f * b, 0.2f) * 0.035f * b;
            on[i] = (deep + tone + high) * (0.55f + 0.45f * a);
        }
    }

    private static void Sand(float[] on, float loop, System.Random r)
    {
        var body = new Low();
        var top = new Low();
        var floor = new Low();
        var howl = new Ring();
        for (int i = 0; i < on.Length; i++)
        {
            float t = 2f * Mathf.PI * i / Rate / loop;
            float a = 0.5f + 0.5f * Mathf.Sin(t * 3f + Mathf.Sin(t * 2f)), w = White(r);
            float hiss = top.Pass(w, 5200f) - floor.Pass(w, 1300f);
            on[i] = (hiss * (0.35f + 0.3f * a) + body.Pass(w, 330f) * 1.5f + howl.Pass(w, 260f + 170f * a, 0.3f) * 0.12f) * (0.65f + 0.35f * a);
        }
    }

    private static void Roar(float[] on, float loop, System.Random r)
    {
        var deep = new Low();
        var body = new Low();
        var howl = new Ring();
        for (int i = 0; i < on.Length; i++)
        {
            float t = 2f * Mathf.PI * i / Rate / loop, w = White(r);
            // A goods train that never passes: it beats about three times a second.
            float beat = 0.78f + 0.22f * Mathf.Sin(t * Mathf.Round(3.1f * loop)) * (0.6f + 0.4f * Mathf.Sin(t * 5f));
            on[i] = (deep.Pass(w, 120f) * 4.2f + body.Pass(w, 620f) * 1.1f + howl.Pass(w, 150f + 50f * Mathf.Sin(t * 4f), 0.25f) * 0.2f) * beat;
        }
    }

    // ------------------------------------------------------------------ single sounds

    // Near: the crack comes first, then it rolls. Far: only the rolling, in several swells.
    private static float[] Thunder(System.Random r, float seconds, float near)
    {
        var on = new float[(int)(seconds * Rate)];
        var deep = new Low();
        var body = new Low();
        var floor = new Low();
        int swells = 5 + r.Next(3);
        var at = new float[swells];
        var strong = new float[swells];
        var long1 = new float[swells];
        for (int s = 0; s < swells; s++)
        {
            at[s] = s == 0 ? 0f : (float)Math.Pow(r.NextDouble(), 1.4) * seconds * 0.62f;
            strong[s] = s == 0 ? Mathf.Lerp(0.55f, 1f, near) : 0.25f + 0.75f * (float)r.NextDouble();
            long1[s] = 0.35f + 0.75f * (float)r.NextDouble();
        }
        for (int i = 0; i < on.Length; i++)
        {
            float t = i / (float)Rate, w = White(r), rolls = 0f;
            for (int s = 0; s < swells; s++)
                if (t >= at[s])
                {
                    float since = t - at[s];
                    rolls += strong[s] * Mathf.Clamp01(since * Mathf.Lerp(6f, 70f, near)) * Mathf.Exp(-since / long1[s]);
                }
            // Small speakers do not play the lowest sounds: a good part of it lies higher.
            float dies = 1f - t / seconds, bright = Mathf.Lerp(260f, 1300f, near) * Mathf.Exp(-t * 0.7f) + 210f;
            on[i] = (deep.Pass(w, 105f) * 2.6f + body.Pass(w, bright) * 2.2f - floor.Pass(w, 38f) * 1.8f) * rolls * dies * Mathf.Clamp01(dies * 3f);
        }
        if (near > 0.3f)
        {
            var crack = new Low();
            for (int hit = 0; hit < 5; hit++)
            {
                int from = (int)((hit == 0 ? 0f : 0.03f + 0.35f * (float)r.NextDouble()) * Rate);
                float loud = near * (hit == 0 ? 1.5f : 0.35f + 0.6f * (float)r.NextDouble()), dies = Mathf.Lerp(0.012f, 0.05f, (float)r.NextDouble());
                for (int i = from; i < on.Length && i < from + Rate / 3; i++)
                    on[i] += crack.Pass(White(r), 7000f) * loud * Mathf.Exp(-(i - from) / (dies * Rate));
            }
        }
        return on;
    }

    // The air before a strike: a hum that rises, and sparks that come faster and faster.
    private static float[] Crackle(System.Random r)
    {
        const float Seconds = 1.6f;
        var on = new float[(int)(Seconds * Rate)];
        double turn = 0.0;
        for (int i = 0; i < on.Length; i++)
        {
            float t = i / (float)on.Length;
            turn += 2.0 * Math.PI * Mathf.Lerp(90f, 240f, t * t) / Rate;
            on[i] = ((float)Math.Sin(turn) + 0.5f * (float)Math.Sin(turn * 3.0)) * 0.14f * t * Mathf.Clamp01((1f - t) * 14f);
        }
        for (float t = 0.05f; t < Seconds - 0.02f; t += Mathf.Lerp(0.09f, 0.012f, t / Seconds) * (0.4f + 1.2f * (float)r.NextDouble()))
            Tick(on, (int)(t * Rate), Mathf.Lerp(2200f, 6800f, (float)r.NextDouble()), 0.0035f, (0.25f + 0.6f * t / Seconds) * (0.4f + 0.6f * (float)r.NextDouble()), (float)r.NextDouble() * 6f);
        return on;
    }

    private static int Drop(float[] on, System.Random r, float hertz, float seconds, float loud)
    {
        int at = r.Next(on.Length);
        Tick(on, at, hertz, seconds, loud, (float)r.NextDouble() * 6.28f);
        return at;
    }

    // One small knock that dies away.
    private static void Tick(float[] on, int at, float hertz, float seconds, float loud, float phase)
    {
        int n = Mathf.Min(on.Length - at, (int)(seconds * 7f * Rate));
        float turn = 2f * Mathf.PI * hertz / Rate, dies = Mathf.Exp(-1f / (seconds * Rate)), now = loud;
        for (int i = 0; i < n; i++, now *= dies)
            on[at + i] += now * Mathf.Sin(phase + turn * i);
    }

    // ------------------------------------------------------------------ finishing

    private static float[] Loop(Action<float[], float, System.Random> fill, float seconds, System.Random random, float loud)
    {
        // A little longer than needed: the end is faded into the beginning.
        int n = (int)(seconds * Rate), fade = Rate / 3;
        var all = new float[n + fade];
        fill(all, seconds, random);
        var on = new float[n];
        Array.Copy(all, on, n);
        for (int i = 0; i < fade; i++)
        {
            float t = i / (float)fade;
            on[i] = all[i] * Mathf.Sqrt(t) + all[n + i] * Mathf.Sqrt(1f - t);
        }
        double sum = 0.0;
        for (int i = 0; i < n; i++)
            sum += on[i] * on[i];
        float gain = loud / Mathf.Max(1e-5f, (float)Math.Sqrt(sum / n));
        for (int i = 0; i < n; i++)
            on[i] = Bend(on[i] * gain);
        return on;
    }

    private static float[] Level(float[] on, float peak)
    {
        float most = 1e-5f;
        foreach (float v in on)
            most = Mathf.Max(most, Mathf.Abs(v));
        // A little more than fits: the loudest peaks are bent, which makes it fuller.
        float gain = 1.7f * peak / most;
        for (int i = 0; i < on.Length; i++)
            on[i] = peak * Bend(on[i] * gain / peak);
        return on;
    }

    // Nothing gets louder than 1, and the loudest parts bend instead of being cut.
    private static float Bend(float v) => v / Mathf.Pow(1f + Mathf.Abs(v * v * v), 1f / 3f);
}
