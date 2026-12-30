using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What a character's disabilities do to the sight and the hearing of the player who controls it. Trait behaviours
/// (<see cref="VisionImpairmentTrait"/>, <see cref="HearingImpairmentTrait"/>, <see cref="EpisodicDisabilityTrait"/>)
/// register what they take away; this adds it up and, for the local player only, hands it on:
/// <list type="bullet">
/// <item><b>Sight</b>: to the <see cref="SightScreen"/>, which shows it in the camera's picture - a blind eye, blur,
/// colour blindness, glare, floaters, shaking eyes, a spinning world and the rest of <see cref="VisionEffect"/> - and
/// never over the interface: the HUD, the inventory, containers and dialogue stay readable.</item>
/// <item><b>Hearing</b>: the game's volume, down to silence; muffled sound (high sounds lost first), one ear deaf, a
/// ringing in the ears (<see cref="HearingFilter"/>).</item>
/// </list>
/// Purely what the player perceives: what a disability does to the character is its trait's modifiers and limits.
/// Added to the player by the traits that need it; it works with the injury system on or off (both feed the same sight).
/// </summary>
[DisallowMultipleComponent]
public class DisabilityEffects : MonoBehaviour
{
    private struct Sight
    {
        public BodyPartSide eye;
        public VisionEffect effect;
        public float strength;
    }

    private struct Ears
    {
        public float volume;
        public float muffle;
        public float ringing;
        public BodyPartSide ear;
    }

    [Tooltip("Scales what disabilities do to the sight (0 = nothing is shown; the traits' other effects stay).")]
    [SerializeField, Range(0f, 1f)] private float sightStrength = 1f;
    [Tooltip("Disabilities change what the local player hears: volume, muffling, a deaf ear, ringing (off = hearing traits only keep their other effects).")]
    [SerializeField] private bool changeVolume = true;

    private readonly Dictionary<object, Sight> sights = new Dictionary<object, Sight>();
    private readonly Dictionary<object, Ears> hearings = new Dictionary<object, Ears>();
    private InjuryVision vision;
    private float hearing = 1f, muffle, ringing, leftEar = 1f, rightEar = 1f;
    private bool dirty = true;
    private bool submitted;

    private CombatEntity entity;
    private bool local;
    private float nextLocalCheck;
    private float volumeShown = 1f;

    private static DisabilityEffects volumeOwner;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        volumeOwner = null;
    }

    /// <summary>The character's (added when <paramref name="create"/> and it has none).</summary>
    public static DisabilityEffects For(Component onPlayer, bool create = true)
    {
        if (onPlayer == null)
            return null;
        PlayerStatusController controller = onPlayer.GetComponentInParent<PlayerStatusController>();
        GameObject host = controller != null ? controller.gameObject : onPlayer.transform.root.gameObject;
        DisabilityEffects fx = host.GetComponentInChildren<DisabilityEffects>(true);
        if (fx == null && create && Application.isPlaying)
            fx = host.AddComponent<DisabilityEffects>();
        return fx;
    }

    /// <summary>What the disabilities take from the sight right now, every source together.</summary>
    public InjuryVision Vision
    {
        get
        {
            Refresh();
            return vision;
        }
    }

    /// <summary>How much of the sound is left (1 = all, 0 = deaf), every source together.</summary>
    public float Hearing
    {
        get
        {
            Refresh();
            return hearing;
        }
    }

    /// <summary>How muffled the sound is (0 = clear, 1 = only low rumbles get through), every source together.</summary>
    public float Muffle
    {
        get
        {
            Refresh();
            return muffle;
        }
    }

    /// <summary>How loud the ringing in the ears is (0-1), every source together.</summary>
    public float Ringing
    {
        get
        {
            Refresh();
            return ringing;
        }
    }

    /// <summary>
    /// How far the character's ears reach, as a share of normal (1 = as far as anyone's, 0 = they hear nothing): the
    /// sound its hearing disabilities leave, as a sound half as loud is heard from half as far. One deaf ear leaves the
    /// other one's reach. 1 with Change Volume off. <see cref="PlayerHearing"/> hears noises this much less far.
    /// </summary>
    public float HearingRange => changeVolume ? Hearing : 1f;

    /// <summary>
    /// Which ear hears more, for telling where a sound comes from: 0 = both alike, +1 = only the right ear hears,
    /// -1 = only the left. 0 with Change Volume off. See <see cref="SenseMath.HeardFrom"/>.
    /// </summary>
    public float EarBalance
    {
        get
        {
            Refresh();
            float better = Mathf.Max(leftEar, rightEar);
            return changeVolume && better > 0.0001f ? (rightEar - leftEar) / better : 0f;
        }
    }

    /// <summary>
    /// Sets what <paramref name="key"/> does to the sight: <paramref name="eye"/> Left or Right for one eye's darkness,
    /// Center for both; <paramref name="strength"/> scales it (0 removes it). The same key replaces its own.
    /// </summary>
    public void SetSight(object key, BodyPartSide eye, VisionEffect effect, float strength)
    {
        if (key == null)
            return;
        if (effect == null || !effect.HasAny || strength <= 0.001f)
        {
            ClearSight(key);
            return;
        }
        if (sights.TryGetValue(key, out Sight old) && old.eye == eye && ReferenceEquals(old.effect, effect) && Mathf.Abs(old.strength - strength) < 0.005f)
            return;
        sights[key] = new Sight { eye = eye, effect = effect, strength = Mathf.Clamp01(strength) };
        dirty = true;
    }

    public void ClearSight(object key)
    {
        if (key != null && sights.Remove(key))
            dirty = true;
    }

    /// <summary>Sets how much sound <paramref name="key"/> leaves (1 = all, 0 = none). Several multiply.</summary>
    public void SetHearing(object key, float volume) => SetHearing(key, volume, 0f, 0f, BodyPartSide.Center);

    /// <summary>
    /// Sets what <paramref name="key"/> does to the hearing: how much sound is left (<paramref name="volume"/>, 1 = all,
    /// 0 = none; several multiply), how muffled it is (<paramref name="muffled"/> 0-1) and how loud a ringing
    /// (<paramref name="ringing"/> 0-1), the strongest of each counting; <paramref name="ear"/> Left or Right for one
    /// ear's loss of volume, Center for both.
    /// </summary>
    public void SetHearing(object key, float volume, float muffled, float ringing, BodyPartSide ear)
    {
        if (key == null)
            return;
        volume = Mathf.Clamp01(volume);
        muffled = Mathf.Clamp01(muffled);
        ringing = Mathf.Clamp01(ringing);
        if (volume >= 0.999f && muffled <= 0.001f && ringing <= 0.001f)
        {
            ClearHearing(key);
            return;
        }
        if (hearings.TryGetValue(key, out Ears old) && old.ear == ear && Mathf.Abs(old.volume - volume) < 0.005f &&
            Mathf.Abs(old.muffle - muffled) < 0.005f && Mathf.Abs(old.ringing - ringing) < 0.005f)
            return;
        hearings[key] = new Ears { volume = volume, muffle = muffled, ringing = ringing, ear = ear };
        dirty = true;
    }

    public void ClearHearing(object key)
    {
        if (key != null && hearings.Remove(key))
            dirty = true;
    }

    private void Refresh()
    {
        if (!dirty)
            return;
        dirty = false;
        var v = new InjuryVision();
        foreach (Sight s in sights.Values)
            v.Include(s.effect, s.eye, s.strength);
        vision = v;
        float both = 1f, left = 1f, right = 1f, m = 0f, r = 0f;
        foreach (Ears e in hearings.Values)
        {
            if (e.ear == BodyPartSide.Left) left *= e.volume;
            else if (e.ear == BodyPartSide.Right) right *= e.volume;
            else both *= e.volume;
            m = Mathf.Max(m, e.muffle);
            r = Mathf.Max(r, e.ringing);
        }
        hearing = both * Mathf.Max(left, right);
        leftEar = left;
        rightEar = right;
        muffle = m;
        ringing = r;
    }

    private bool IsLocal()
    {
        if (Time.unscaledTime < nextLocalCheck)
            return local;
        nextLocalCheck = Time.unscaledTime + 1f;
        if (entity == null)
            entity = CombatEntity.Resolve(gameObject) ?? GetComponentInParent<CombatEntity>() ?? GetComponentInChildren<CombatEntity>();
        if (entity == null)
            return local = false;
        local = GameNet.NetAuthority.IsNetworkedObject(entity.gameObject)
            ? GameNet.NetAuthority.IsLocallyControlled(entity.gameObject)
            : GameNet.NetAuthority.HasLocalPlayer;
        return local;
    }

    private void Update()
    {
        bool mine = IsLocal();
        Refresh();
        bool dead = entity != null && entity.IsDead;
        // The sight: handed to the screen of the local player while it is alive (death has a screen of its own).
        if (mine && !dead && sightStrength > 0.001f && vision.Any)
        {
            SightScreen.SetSight(this, vision.Scaled(sightStrength));
            submitted = true;
        }
        else if (submitted)
        {
            SightScreen.ClearSight(this);
            submitted = false;
        }
        UpdateEars(mine && changeVolume, Time.unscaledDeltaTime);
    }

    /// <summary>What the local player hears follows the hearing, for the one local player whose hearing is impaired.</summary>
    private void UpdateEars(bool apply, float dt)
    {
        bool impaired = apply && (hearing < 0.999f || muffle > 0.001f || ringing > 0.001f || leftEar < 0.999f || rightEar < 0.999f);
        if (!impaired && volumeOwner != this)
            return;
        if (volumeOwner == null)
        {
            volumeOwner = this;
            volumeShown = 1f;
        }
        if (volumeOwner != this)
            return;
        // The overall volume is the listener's (one factor among its own: it multiplies with the master slider instead
        // of replacing it); which ear hears more, the muffling and the ringing are the hearing filter's.
        float target = impaired ? hearing : 1f;
        volumeShown = Mathf.MoveTowards(volumeShown, target, dt * 1.5f);
        GameAudio.SetListenerFactor(typeof(DisabilityEffects), volumeShown);
        if (impaired)
        {
            float better = Mathf.Max(0.0001f, Mathf.Max(leftEar, rightEar));
            HearingFilter.Want(muffle, ringing, leftEar / better, rightEar / better);
        }
        else
        {
            HearingFilter.Release();
            if (volumeShown >= 0.999f)
                ReleaseVolume();
        }
    }

    private void ReleaseVolume()
    {
        if (volumeOwner != this)
            return;
        GameAudio.ClearListenerFactor(typeof(DisabilityEffects));
        HearingFilter.Release();
        volumeOwner = null;
        volumeShown = 1f;
    }

    private void OnDisable()
    {
        ReleaseVolume();
        if (submitted)
        {
            SightScreen.ClearSight(this);
            submitted = false;
        }
    }

    private void OnDestroy()
    {
        ReleaseVolume();
        SightScreen.ClearSight(this);
    }
}
