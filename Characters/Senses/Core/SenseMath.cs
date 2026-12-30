using System;

/// <summary>What colour vision a character's eyes have. Serialized as numbers: append only.</summary>
public enum ColourBlindness
{
    /// <summary>Normal colour vision.</summary>
    None,
    /// <summary>Red-blind (protanopia): reds look dark and brownish; red and green look alike.</summary>
    RedBlind,
    /// <summary>Green-blind (deuteranopia), the most common kind: red and green both look yellowish brown.</summary>
    GreenBlind,
    /// <summary>Blue-blind (tritanopia): blue looks green, yellow looks pink or grey.</summary>
    BlueBlind,
    /// <summary>No colour at all (achromatopsia): everything in shades of grey.</summary>
    NoColour,
}

/// <summary>Something a body does again and again during an episode. Serialized as numbers: append only.</summary>
public enum EpisodeTic
{
    None,
    /// <summary>A hiccup: the head bobs up, a "hic" is heard.</summary>
    Hiccup,
    /// <summary>A sneeze: the eyes narrow as it builds up, then slam shut while the head jerks forward.</summary>
    Sneeze,
    /// <summary>A cough: the head jerks forward, the eyes squeeze for an instant.</summary>
    Cough,
    /// <summary>A stumble: the view dips and tilts.</summary>
    Stumble,
    /// <summary>A retch: the eyes narrow, then the head lurches down with the eyes shut.</summary>
    Retch,
    /// <summary>A gasp for air: the head lifts sharply.</summary>
    Gasp,
}

/// <summary>
/// The arithmetic of what a character's eyes and ears do to the player's picture and sound, with no Unity types (so it
/// is tested outside Unity): how colour blindness mixes colours, how far the picture stays sharp, when twitching
/// eyelids shut, how the view shakes, spins and jolts, how floaters drift, how muffled a hearing loss sounds. The
/// sight screen and the hearing filter of the Senses folder draw and play it.
/// </summary>
public static class SenseMath
{
    /// <summary>Below this a blur is treated as none.</summary>
    public const float MinBlur = 0.02f;

    /// <summary>From this much distance blur on, everything past arm's length is blurred (not only far things).</summary>
    public const float HeavyBlur = 0.65f;

    // ================================================================== colour

    // Machado, Oliveira and Fernandes (2009), severity 1.0, for linear RGB with sRGB primaries; row major (output R, G, B).
    private static readonly float[] Protan = { 0.152286f, 1.052583f, -0.204868f, 0.114503f, 0.786281f, 0.099216f, -0.003882f, -0.048116f, 1.051998f };
    private static readonly float[] Deutan = { 0.367322f, 0.860646f, -0.227968f, 0.280085f, 0.672501f, 0.047413f, -0.011820f, 0.042940f, 0.968881f };
    private static readonly float[] Tritan = { 1.255528f, -0.076749f, -0.178779f, -0.078411f, 0.930809f, 0.147602f, 0.004733f, 0.691367f, 0.303900f };
    // Luminance only (Rec. 709 weights): every channel the same grey.
    private static readonly float[] Mono = { 0.2126f, 0.7152f, 0.0722f, 0.2126f, 0.7152f, 0.0722f, 0.2126f, 0.7152f, 0.0722f };

    /// <summary>
    /// The colour mixing of a kind of colour blindness (9 numbers, row major, for linear RGB): the identity at
    /// <paramref name="degree"/> 0, the full deficiency at 1, and in between a blend of the two (close to, though not
    /// exactly, the partial deficiencies of the same study). Every row sums to 1, so white stays white.
    /// </summary>
    public static void ColourMatrix(ColourBlindness kind, float degree, float[] into)
    {
        if (into == null || into.Length < 9)
            throw new ArgumentException("needs 9 numbers", nameof(into));
        float[] full = Full(kind);
        float d = Clamp01(degree);
        for (int i = 0; i < 9; i++)
        {
            float identity = i % 4 == 0 ? 1f : 0f; // 0, 4 and 8 are the diagonal
            into[i] = full == null ? identity : identity + (full[i] - identity) * d;
        }
    }

    private static float[] Full(ColourBlindness kind)
    {
        switch (kind)
        {
            case ColourBlindness.RedBlind: return Protan;
            case ColourBlindness.GreenBlind: return Deutan;
            case ColourBlindness.BlueBlind: return Tritan;
            case ColourBlindness.NoColour: return Mono;
            default: return null;
        }
    }

    /// <summary>
    /// A colour as eyes with this colour vision and colour loss see it. In and out are gamma-encoded sRGB 0-1 (the
    /// numbers of a UI colour); the mixing itself is done in linear light, as the eye does.
    /// </summary>
    public static void SeenColour(ref float r, ref float g, ref float b, ColourBlindness kind, float degree, float colourLoss)
    {
        float lr = ToLinear(r), lg = ToLinear(g), lb = ToLinear(b);
        float[] full = Full(kind);
        float d = Clamp01(degree);
        if (full != null && d > 0f)
        {
            float mr = full[0] * lr + full[1] * lg + full[2] * lb;
            float mg = full[3] * lr + full[4] * lg + full[5] * lb;
            float mb = full[6] * lr + full[7] * lg + full[8] * lb;
            lr += (mr - lr) * d;
            lg += (mg - lg) * d;
            lb += (mb - lb) * d;
        }
        float loss = Clamp01(colourLoss);
        if (loss > 0f)
        {
            float y = 0.2126f * lr + 0.7152f * lg + 0.0722f * lb;
            lr += (y - lr) * loss;
            lg += (y - lg) * loss;
            lb += (y - lb) * loss;
        }
        r = ToGamma(Clamp01(lr));
        g = ToGamma(Clamp01(lg));
        b = ToGamma(Clamp01(lb));
    }

    /// <summary>sRGB to linear light.</summary>
    public static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : (float)Math.Pow((c + 0.055) / 1.055, 2.4);

    /// <summary>Linear light to sRGB.</summary>
    public static float ToGamma(float c) => c <= 0.0031308f ? c * 12.92f : (float)(1.055 * Math.Pow(c, 1.0 / 2.4) - 0.055);

    // ================================================================== focus

    /// <summary>How the picture is blurred.</summary>
    public enum FocusMode
    {
        /// <summary>Sharp.</summary>
        Off,
        /// <summary>Far things blurred, more the farther (short sight): a depth of field that starts some way off.</summary>
        Distance,
        /// <summary>Everything past arm's length blurred (very poor sight): focused just in front of the eyes.</summary>
        Everything,
        /// <summary>Near things blurred (long sight): focused far away.</summary>
        Near,
    }

    /// <summary>The numbers of a depth-of-field blur (the names of URP's Depth Of Field).</summary>
    public struct Focus
    {
        public FocusMode mode;
        /// <summary>Distance: where the blur starts and where it is strongest (metres), and how strong (0.5-1.5).</summary>
        public float start, end, maxRadius;
        /// <summary>Everything and Near: where the eyes focus (metres), the f-number (1 = very blurred, 32 = sharp) and the focal length (mm).</summary>
        public float focusDistance, aperture, focalLength;
    }

    /// <summary>
    /// Which kind of blur fits what the eyes are settling at. Decided from the target amounts (not the ones on screen
    /// while they fade in or out), so a blur that grows or fades keeps one kind and never jumps from one to the other.
    /// </summary>
    public static FocusMode ModeFor(float farBlur, float nearBlur)
    {
        if (farBlur < MinBlur && nearBlur < MinBlur)
            return FocusMode.Off;
        if (nearBlur > farBlur)
            return FocusMode.Near;
        return farBlur >= HeavyBlur ? FocusMode.Everything : FocusMode.Distance;
    }

    /// <summary>
    /// The blur of <paramref name="mode"/> at the amounts shown now (<paramref name="farShown"/>, <paramref name="nearShown"/>, 0-1).
    /// <paramref name="nearTarget"/> is where long sight will settle: it sets how far away the eyes focus.
    /// </summary>
    public static Focus FocusFor(FocusMode mode, float farShown, float nearShown, float nearTarget)
    {
        var f = new Focus { mode = mode, focalLength = 50f, aperture = 32f, focusDistance = 10f, start = 10f, end = 30f, maxRadius = 1f };
        switch (mode)
        {
            case FocusMode.Distance:
            {
                float s = Clamp01(farShown);
                if (s < MinBlur)
                {
                    f.mode = FocusMode.Off;
                    break;
                }
                f.start = SharpUpTo(s);
                f.end = f.start * 2.5f + 2f;
                f.maxRadius = 0.5f + (float)Math.Sqrt(s); // 0.5-1.5
                break;
            }
            case FocusMode.Everything:
                if (farShown < MinBlur)
                {
                    f.mode = FocusMode.Off;
                    break;
                }
                f.focusDistance = 0.8f;
                f.aperture = FNumber(farShown);
                break;
            case FocusMode.Near:
                if (nearShown < MinBlur)
                {
                    f.mode = FocusMode.Off;
                    break;
                }
                f.focusDistance = 3f + 15f * Clamp01(nearTarget);
                f.aperture = FNumber(nearShown);
                break;
        }
        return f;
    }

    /// <summary>
    /// How far the picture stays sharp with this much distance blur (metres): about 100 m with next to none, 24 m at
    /// 0.3, 7 m at 0.5, 2 m at 0.65 and under half a metre at 1.
    /// </summary>
    public static float SharpUpTo(float farBlur)
    {
        float k = 1f - Clamp01(farBlur);
        return 0.4f + 100f * k * k * k * k;
    }

    /// <summary>The f-number for a blur strength: f/32 (sharp) at 0 down to f/1 (very blurred) at 1.</summary>
    public static float FNumber(float strength) => (float)Math.Pow(32.0, 1.0 - Clamp01(strength));

    /// <summary>
    /// How far names over people can still be read with this sight (metres; infinity when the sight does not limit
    /// it): a little past where the picture stops being sharp, less in a thick haze.
    /// </summary>
    public static float ReadableDistance(float farBlur, float haze)
    {
        float d = float.PositiveInfinity;
        if (farBlur >= MinBlur)
            d = SharpUpTo(farBlur) * 1.5f + 1f;
        float h = Clamp01(haze);
        if (h > 0.01f)
            d = Math.Min(d, 120f - 114f * h);
        return d;
    }

    // ================================================================== eyelids

    /// <summary>The state of twitching eyelids (see <see cref="Spasm"/>). Start from default.</summary>
    public struct Lids
    {
        /// <summary>When the next closing starts (seconds, the same clock as now); 0 = not planned yet.</summary>
        public float nextAt;
        /// <summary>When the current closing started.</summary>
        public float startedAt;
        /// <summary>How long the current closing lasts (0 = the eyes are open).</summary>
        public float length;
        /// <summary>Quick closings still to come in this flutter.</summary>
        public int burstLeft;
    }

    /// <summary>
    /// How closed twitching eyelids are at <paramref name="now"/> (0 open, 1 shut; blepharospasm). A spasm every few
    /// seconds at full strength, rarely when weak: a hard blink, a flutter of two to four, or a squeeze that holds the
    /// eyes shut for up to a second and a half. A flutter's closings start at least 0.36 s apart: fewer than three a
    /// second, so it never flashes like a strobe. <paramref name="random"/> returns 0-1.
    /// </summary>
    public static float Spasm(ref Lids lids, float now, float strength, Func<float> random)
    {
        if (strength <= 0.001f)
        {
            lids = default;
            return 0f;
        }
        if (lids.length > 0f)
        {
            float k = (now - lids.startedAt) / lids.length;
            if (k < 1f)
                return ClosedAt(k);
            lids.length = 0f;
            lids.nextAt = lids.burstLeft > 0 ? now + 0.2f + 0.15f * random() : now + SpasmGap(strength, random);
            return 0f;
        }
        if (lids.nextAt <= 0f)
        {
            lids.nextAt = now + SpasmGap(strength, random) * 0.5f;
            return 0f;
        }
        if (now < lids.nextAt)
            return 0f;
        lids.startedAt = now;
        if (lids.burstLeft > 0)
        {
            lids.burstLeft--;
            lids.length = 0.16f + 0.1f * random();
        }
        else if (random() < 0.2f + 0.25f * Clamp01(strength))
        {
            lids.length = 0.7f + 0.9f * random(); // a squeeze
        }
        else
        {
            lids.length = 0.2f + 0.15f * random();
            if (random() < 0.5f)
                lids.burstLeft = 1 + (int)(random() * 2.999f);
        }
        return 0f;
    }

    /// <summary>Seconds between two spasms: about 16 when weak, 3.5 at full strength, never regular.</summary>
    public static float SpasmGap(float strength, Func<float> random) => Lerp(16f, 3.5f, Clamp01(strength)) * (0.5f + random());

    /// <summary>How shut the eyes are <paramref name="k"/> (0-1) into a closing: shut quickly, stay shut, open more slowly.</summary>
    public static float ClosedAt(float k)
    {
        if (k <= 0f || k >= 1f)
            return 0f;
        if (k < 0.2f)
            return Smooth(k / 0.2f);
        if (k < 0.6f)
            return 1f;
        return Smooth(1f - (k - 0.6f) / 0.4f);
    }

    // ================================================================== the view moving

    /// <summary>
    /// The view of shaking eyes (nystagmus), in degrees: a slow drift one way and a quick jerk back, about three times
    /// a second and never quite regular, with a small tremble up and down.
    /// </summary>
    public static void Shake(float time, float strength, out float yaw, out float pitch)
    {
        if (strength <= 0f)
        {
            yaw = pitch = 0f;
            return;
        }
        double phase = time * 3.1 + 0.35 * Math.Sin(time * 0.41);
        double frac = phase - Math.Floor(phase);
        double saw = frac < 0.82 ? frac / 0.82 : 1.0 - (frac - 0.82) / 0.18;
        yaw = (float)((saw - 0.5) * 2.0 * 0.85 * strength);
        pitch = (float)(Math.Sin(time * 7.3 + 1.1) * 0.18 * strength);
    }

    /// <summary>
    /// The view of a spinning world (vertigo), in degrees: it keeps sliding one way and snapping back, and it rolls
    /// and bobs like the deck of a boat.
    /// </summary>
    public static void Spin(float time, float strength, out float yaw, out float pitch, out float roll)
    {
        if (strength <= 0f)
        {
            yaw = pitch = roll = 0f;
            return;
        }
        double phase = time * 0.9 + 0.2 * Math.Sin(time * 0.23);
        double frac = phase - Math.Floor(phase);
        double slide = frac < 0.86 ? frac / 0.86 : 1.0 - (frac - 0.86) / 0.14;
        yaw = (float)((slide - 0.5) * 2.0 * 3.5 * strength);
        roll = (float)((Math.Sin(time * 0.71) * 0.7 + Math.Sin(time * 1.37 + 0.6) * 0.3) * 4.0 * strength);
        pitch = (float)(Math.Sin(time * 0.53 + 2.1) * 1.6 * strength);
    }

    /// <summary>The slow lean of dizziness, in degrees: the horizon tilts one way, then the other, off beat.</summary>
    public static void Sway(float time, float strength, out float pitch, out float roll)
    {
        if (strength <= 0f)
        {
            pitch = roll = 0f;
            return;
        }
        roll = (float)(Math.Sin(time * 0.67) * Math.Sin(time * 0.29 + 1.0) * 2.4 * strength);
        pitch = (float)(Math.Sin(time * 0.51 + 2.0) * 0.9 * strength);
    }

    /// <summary>A springy jolt of the view (see <see cref="Step"/>): pushed by adding to its speed.</summary>
    public struct Spring
    {
        /// <summary>How far it is from rest (degrees).</summary>
        public float x;
        /// <summary>How fast it moves (degrees per second).</summary>
        public float v;
    }

    /// <summary>
    /// Moves a jolt on by <paramref name="dt"/> seconds: it swings back to rest in about a quarter of a second with a
    /// small bounce (a damped spring, in small steps so a long frame cannot make it explode).
    /// </summary>
    public static void Step(ref Spring s, float dt, float frequency = 5f, float damping = 0.5f)
    {
        if (dt <= 0f)
            return;
        float w = 2f * (float)Math.PI * Math.Max(0.1f, frequency);
        int n = Math.Max(1, (int)Math.Ceiling(Math.Min(dt, 0.25f) / 0.005f));
        float h = Math.Min(dt, 0.25f) / n;
        for (int i = 0; i < n; i++)
        {
            s.v += (-w * w * s.x - 2f * damping * w * s.v) * h;
            s.x += s.v * h;
        }
        if (Math.Abs(s.x) < 1e-4f && Math.Abs(s.v) < 1e-3f)
            s = default;
    }

    // ================================================================== tics (hiccups, sneezes...)

    /// <summary>What one tic does to the view.</summary>
    public struct TicShape
    {
        /// <summary>Seconds from the start of the tic to the jolt (a sneeze builds up first).</summary>
        public float delay;
        /// <summary>
        /// The jolt, pushed into the view as a speed in degrees per second (positive pitch looks down, positive roll
        /// tilts left). With <see cref="Step"/>'s spring the view swings about a sixtieth of it: 230 dips it about 4
        /// degrees and is back in a quarter of a second.
        /// </summary>
        public float pitch, yaw, roll;
        /// <summary>Seconds the eyes are shut from the jolt on.</summary>
        public float shutFor;
        /// <summary>How far the eyes narrow while it builds up (0-1).</summary>
        public float squint;
        /// <summary>Seconds the whole tic takes.</summary>
        public float length;
    }

    public static TicShape ShapeOf(EpisodeTic tic)
    {
        switch (tic)
        {
            // Peaks of about: a hiccup 2 degrees up, a sneeze 7 down (behind shut eyes), a cough 3.5, a stumble 4 down
            // and 5 of tilt, a retch 5 down, a gasp 3 up.
            case EpisodeTic.Hiccup: return new TicShape { pitch = -115f, roll = 35f, length = 0.35f };
            case EpisodeTic.Sneeze: return new TicShape { delay = 0.75f, pitch = 400f, roll = 60f, shutFor = 0.35f, squint = 0.55f, length = 1.4f };
            case EpisodeTic.Cough: return new TicShape { pitch = 200f, shutFor = 0.12f, squint = 0.2f, length = 0.6f };
            case EpisodeTic.Stumble: return new TicShape { pitch = 230f, roll = 290f, length = 0.8f };
            case EpisodeTic.Retch: return new TicShape { delay = 0.35f, pitch = 290f, shutFor = 0.25f, squint = 0.4f, length = 1.2f };
            case EpisodeTic.Gasp: return new TicShape { pitch = -175f, length = 0.5f };
            default: return default;
        }
    }

    /// <summary>How shut the eyes are <paramref name="t"/> seconds into a tic.</summary>
    public static float TicLids(in TicShape s, float t)
    {
        if (t < 0f || t > s.length)
            return 0f;
        if (t < s.delay)
            return s.squint * Smooth(t / Math.Max(0.01f, s.delay));
        float after = t - s.delay;
        if (after < s.shutFor)
            return 1f;
        float from = s.shutFor > 0f ? 1f : s.squint;
        return Math.Max(0f, from * (1f - (after - s.shutFor) / 0.25f));
    }

    /// <summary>Seconds to the next tic at <paramref name="perMinute"/> a minute (never exactly regular); infinity at 0.</summary>
    public static float NextTic(float perMinute, Func<float> random) =>
        perMinute <= 0f ? float.PositiveInfinity : 60f / perMinute * (0.6f + 0.8f * random());

    // ================================================================== spots in the eyes

    /// <summary>How far along a migraine aura is (0-1): the shimmering arc grows from near the middle out of the view, then a new one starts.</summary>
    public static float AuraProgress(float elapsed, float period = 30f) =>
        period <= 0f ? 0f : (float)((elapsed % period + period) % period) / period;

    /// <summary>How big the aura's arc is at <paramref name="progress"/> (a fraction of the screen height).</summary>
    public static float AuraScale(float progress) => 0.18f + 2.4f * Clamp01(progress);

    /// <summary>How strongly the aura shows at <paramref name="progress"/>: it fades in, holds, and fades as it leaves the view.</summary>
    public static float AuraFade(float progress)
    {
        float p = Clamp01(progress);
        if (p < 0.08f)
            return p / 0.08f;
        if (p > 0.85f)
            return (1f - p) / 0.15f;
        return 1f;
    }

    /// <summary>The aura's shimmer, 0.56-1, one and a half times a second (well under the 3 flashes a second that can trouble photosensitive players).</summary>
    public static float Shimmer(float time) => 0.78f + 0.22f * (float)Math.Sin(2.0 * Math.PI * 1.5 * time);

    /// <summary>A floater in the eye: where it is and how it moves, in fractions of the screen (0-1, up is +y).</summary>
    public struct Floater
    {
        public float x, y, vx, vy, restX, restY;
    }

    /// <summary>
    /// Moves a floater on: it lags behind the eye, so turning the view (<paramref name="lookX"/>, <paramref name="lookY"/>:
    /// how far it turned this frame, as fractions of the screen, right and up positive) sends it the other way; then it
    /// drifts back toward its place and sinks slowly.
    /// </summary>
    public static void Drift(ref Floater f, float lookX, float lookY, float dt)
    {
        if (dt <= 0f)
            return;
        dt = Math.Min(dt, 0.1f);
        f.vx -= lookX * 6f;
        f.vy -= lookY * 6f;
        f.vx += ((f.restX - f.x) * 2.2f - f.vx * 2.6f) * dt;
        f.vy += ((f.restY - f.y) * 2.2f - f.vy * 2.6f - 0.02f) * dt;
        f.x = Math.Max(-0.25f, Math.Min(1.25f, f.x + f.vx * dt));
        f.y = Math.Max(-0.25f, Math.Min(1.25f, f.y + f.vy * dt));
    }

    // ================================================================== hearing

    /// <summary>The highest frequency still heard with this much muffling (Hz): everything at 0, 900 Hz at 1 (log scale, as hearing works).</summary>
    public static float MuffleCutoff(float muffle)
    {
        float m = Clamp01(muffle);
        return m <= 0.001f ? 22000f : (float)(22000.0 * Math.Pow(900.0 / 22000.0, m));
    }

    /// <summary>A low-pass filter (a second-order Butterworth, the usual audio "biquad"): coefficients normalised so a0 = 1.</summary>
    public static void LowPass(float cutoff, int sampleRate, out float b0, out float b1, out float b2, out float a1, out float a2)
    {
        double sr = Math.Max(8000, sampleRate);
        double fc = Math.Max(20.0, Math.Min(cutoff, sr * 0.45));
        double w0 = 2.0 * Math.PI * fc / sr;
        double cos = Math.Cos(w0);
        double alpha = Math.Sin(w0) / (2.0 * 0.7071067811865476);
        double a0 = 1.0 + alpha;
        b0 = (float)((1.0 - cos) / 2.0 / a0);
        b1 = (float)((1.0 - cos) / a0);
        b2 = b0;
        a1 = (float)(-2.0 * cos / a0);
        a2 = (float)((1.0 - alpha) / a0);
    }

    /// <summary>The pitch of a ringing in the ears (Hz).</summary>
    public const float RingingHz = 4500f;

    /// <summary>The loudest the ringing gets (linear amplitude, about -29 dB: present, never painful).</summary>
    public const float MaxRinging = 0.035f;

    /// <summary>How loud the ringing is at <paramref name="time"/> for <paramref name="ringing"/> 0-1: it swells and fades a little.</summary>
    public static float RingingLevel(float ringing, float time) =>
        MaxRinging * Clamp01(ringing) * (0.85f + 0.15f * (float)Math.Sin(time * 0.9));

    /// <summary>
    /// Where a sound that comes from <paramref name="angle"/> (degrees clockwise from straight ahead: 90 = right,
    /// -90 = left) seems to come from, with ears that hear unevenly: <paramref name="balance"/> 0 = both alike, +1 = only
    /// the right ear hears, -1 = only the left. With one ear deaf there is no difference between the ears to tell the side
    /// by, so sounds seem to come from the side of the ear that hears: pulled most of the way there, and one from right
    /// beside the deaf ear lands in front of or behind the hearing ear. Balance 0 gives the true direction.
    /// </summary>
    public static float HeardFrom(float angle, float balance)
    {
        float b = Math.Max(-1f, Math.Min(1f, balance));
        if (b > -0.001f && b < 0.001f)
            return angle;
        float side = b > 0f ? 90f : -90f;
        // The shortest turn from the sound to the hearing side, -180 to 180.
        float turn = (side - angle) % 360f;
        if (turn < -180f) turn += 360f;
        else if (turn > 180f) turn -= 360f;
        float heard = (angle + turn * 0.6f * Math.Abs(b)) % 360f;
        if (heard <= -180f) heard += 360f;
        else if (heard > 180f) heard -= 360f;
        return heard;
    }

    // ================================================================== helpers

    public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

    /// <summary>Smoothstep from 0 to 1.</summary>
    public static float Smooth(float t)
    {
        t = Clamp01(t);
        return t * t * (3f - 2f * t);
    }
}
