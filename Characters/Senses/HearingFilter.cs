using UnityEngine;

/// <summary>
/// What the local player's ears do to everything they hear, on the scene's Audio Listener (so it shapes the whole
/// mix): muffled hearing (high sounds lost first, as with real hearing loss), one ear deaf (that side's sounds reach the
/// other ear only, fainter - so it is hard to tell where they come from), and a ringing in the ears. The volume itself
/// is the game's listener volume (<see cref="GameAudio.SetListenerFactor"/>); this does what a volume cannot.
/// <para><see cref="DisabilityEffects"/> sets it through <see cref="Want"/>; it puts itself on the listener (and on
/// the next one when the camera changes) and turns off when the ears are fine.</para>
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class HearingFilter : MonoBehaviour
{
    private static HearingFilter current;
    private static float wantMuffle, wantRinging, wantLeft = 1f, wantRight = 1f;
    private static float nextSearch;

    // Set on the main thread, read on the audio thread.
    private volatile float cutoff = 22000f;
    private volatile float leftGain = 1f, rightGain = 1f;
    private volatile float ringing;
    private volatile int sampleRate = 48000;

    // Eased on the main thread.
    private float muffleShown, ringingShown, leftShown = 1f, rightShown = 1f;

    // Audio thread only.
    private float b0, b1, b2, a1, a2, appliedCutoff = -1f;
    private int appliedRate;
    private readonly float[] x1 = new float[8], x2 = new float[8], y1 = new float[8], y2 = new float[8];
    private readonly int[] sides = new int[32];
    private int sidesFor;
    private bool filtering;
    private float gainL = 1f, gainR = 1f;
    private double ringPhase;
    private double ringClock;
    private volatile bool restart = true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        current = null;
        wantMuffle = wantRinging = 0f;
        wantLeft = wantRight = 1f;
        nextSearch = 0f;
    }

    /// <summary>
    /// What the local player's ears do: <paramref name="muffle"/> 0-1 (1 = only low rumbles get through),
    /// <paramref name="ringing"/> 0-1, and how much each ear still hears (1 = all, 0 = deaf in that ear). Called every
    /// frame by its owner; all 0 / 1 turns it off.
    /// </summary>
    public static void Want(float muffle, float ringing, float leftEar, float rightEar)
    {
        wantMuffle = Mathf.Clamp01(muffle);
        wantRinging = Mathf.Clamp01(ringing);
        wantLeft = Mathf.Clamp01(leftEar);
        wantRight = Mathf.Clamp01(rightEar);
        bool needed = wantMuffle > 0.001f || wantRinging > 0.001f || wantLeft < 0.999f || wantRight < 0.999f;
        if (current == null || !current.isActiveAndEnabled)
        {
            if (!needed || !Application.isPlaying || GameNet.NetAuthority.IsHeadless)
                return;
            Attach();
        }
    }

    /// <summary>The ears are fine again (the filter eases back to nothing, then turns off).</summary>
    public static void Release() => Want(0f, 0f, 1f, 1f);

    private static void Attach()
    {
        if (Time.unscaledTime < nextSearch)
            return;
        nextSearch = Time.unscaledTime + 0.5f;
        AudioListener listener = Object.FindAnyObjectByType<AudioListener>();
        if (listener == null)
            return;
        HearingFilter filter = listener.GetComponent<HearingFilter>();
        if (filter == null)
            filter = listener.gameObject.AddComponent<HearingFilter>();
        filter.enabled = true;
        current = filter;
    }

    private void OnEnable()
    {
        sampleRate = AudioSettings.outputSampleRate;
        restart = true; // the filter starts again from what it hears, never from where it stopped
    }

    private void OnDestroy()
    {
        if (current == this)
            current = null;
    }

    private void Update()
    {
        if (current != this)
        {
            // Another listener took over (a new camera): this one bows out.
            enabled = false;
            return;
        }
        float dt = Time.unscaledDeltaTime;
        muffleShown = Mathf.MoveTowards(muffleShown, wantMuffle, dt * 0.8f);
        ringingShown = Mathf.MoveTowards(ringingShown, wantRinging, dt * 0.5f);
        leftShown = Mathf.MoveTowards(leftShown, wantLeft, dt * 1.2f);
        rightShown = Mathf.MoveTowards(rightShown, wantRight, dt * 1.2f);
        sampleRate = AudioSettings.outputSampleRate;
        cutoff = SenseMath.MuffleCutoff(muffleShown);
        ringing = ringingShown;
        leftGain = leftShown;
        rightGain = rightShown;
        bool idle = muffleShown <= 0.001f && ringingShown <= 0.001f && leftShown >= 0.999f && rightShown >= 0.999f;
        bool wanted = wantMuffle > 0.001f || wantRinging > 0.001f || wantLeft < 0.999f || wantRight < 0.999f;
        if (idle && !wanted)
            enabled = false; // a turned-off filter is skipped by the audio mixer
    }

    private void OnAudioFilterRead(float[] data, int channels)
    {
        if (data == null || channels <= 0)
            return;
        int rate = sampleRate;
        float c = cutoff, wantL = leftGain, wantR = rightGain, ring = ringing;
        int frames = data.Length / channels;
        if (frames <= 0)
            return;
        if (restart)
        {
            restart = false;
            filtering = false;
            gainL = wantL;
            gainR = wantR;
        }
        bool filter = c < 21000f;
        if (filter && (c != appliedCutoff || rate != appliedRate))
        {
            SenseMath.LowPass(c, rate, out b0, out b1, out b2, out a1, out a2);
            appliedCutoff = c;
            appliedRate = rate;
        }
        int filtered = channels < 8 ? channels : 8;
        if (filter && !filtering)
        {
            // Starts as if it had always been hearing this sound: no click as the muffling comes on.
            for (int ch = 0; ch < filtered; ch++)
                x1[ch] = x2[ch] = y1[ch] = y2[ch] = data[ch];
        }
        filtering = filter;
        if (sidesFor != channels)
        {
            sidesFor = channels;
            for (int ch = 0; ch < channels && ch < sides.Length; ch++)
                sides[ch] = SideOf(ch, channels);
        }
        // Gains glide across the buffer, so a change never clicks.
        float stepL = (wantL - gainL) / frames, stepR = (wantR - gainR) / frames;
        double ringStep = 2.0 * System.Math.PI * SenseMath.RingingHz / System.Math.Max(8000, rate);
        float ringLevel = ring > 0.001f ? SenseMath.RingingLevel(ring, (float)ringClock) : 0f;
        ringClock += (double)frames / System.Math.Max(8000, rate);
        for (int i = 0; i < frames; i++)
        {
            int o = i * channels;
            if (filter)
            {
                for (int ch = 0; ch < filtered; ch++)
                {
                    float x = data[o + ch];
                    float y = b0 * x + b1 * x1[ch] + b2 * x2[ch] - a1 * y1[ch] - a2 * y2[ch];
                    if (y > -1e-20f && y < 1e-20f)
                        y = 0f; // no denormals
                    x2[ch] = x1[ch];
                    x1[ch] = x;
                    y2[ch] = y1[ch];
                    y1[ch] = y;
                    data[o + ch] = y;
                }
            }
            gainL += stepL;
            gainR += stepR;
            if (channels >= 2)
            {
                float l = data[o], r = data[o + 1];
                // A deaf ear: what reaches it is heard by the other one, fainter (the head is in the way).
                data[o] = (l + r * (1f - gainR) * 0.5f) * gainL;
                data[o + 1] = (r + l * (1f - gainL) * 0.5f) * gainR;
                // Surround: the side and back speakers follow their ear; the centre and the subwoofer both.
                for (int ch = 2; ch < channels; ch++)
                {
                    int side = ch < sides.Length ? sides[ch] : 0;
                    data[o + ch] *= side < 0 ? gainL : side > 0 ? gainR : 0.5f * (gainL + gainR);
                }
            }
            else
            {
                data[o] *= 0.5f * (gainL + gainR);
            }
            if (ringLevel > 0f)
            {
                float tone = ringLevel * (float)System.Math.Sin(ringPhase);
                ringPhase += ringStep;
                for (int ch = 0; ch < channels; ch++)
                    data[o + ch] += tone;
            }
        }
        if (ringPhase > 2.0 * System.Math.PI * 1000.0)
            ringPhase %= 2.0 * System.Math.PI;
        gainL = wantL;
        gainR = wantR;
    }

    /// <summary>
    /// Which ear a speaker is on in Unity's channel order (-1 left, 1 right, 0 both): quad is front then rear pairs;
    /// surround (5) adds a centre at 2; 5.1 and 7.1 have the centre and the subwoofer at 2 and 3, then left-right pairs.
    /// </summary>
    private static int SideOf(int ch, int channels)
    {
        if (ch == 0)
            return -1;
        if (ch == 1)
            return 1;
        switch (channels)
        {
            case 4: return ch == 2 ? -1 : 1;
            case 5: return ch == 2 ? 0 : ch == 3 ? -1 : 1;
            default: return ch < 4 ? 0 : ch % 2 == 0 ? -1 : 1;
        }
    }
}
