using System;
using System.Collections.Generic;
using UnityEngine;

// Shared vocabulary of the injury system: what kind of body part something is, which actions an injury can stop, and
// the interface the rest of the game asks ("may this character sprint?", "which hands can hold something?").
// Every enum here is serialized as numbers in assets: only add new values at the END.

/// <summary>What kind of body part an <see cref="InjuryBodyPart"/> is (rules, filters and default effects use it).</summary>
public enum BodyPartKind
{
    Head,
    Torso,
    Arm,
    Hand,
    Leg,
    Foot,
    /// <summary>Anything else (a tail, wings): no built-in meaning.</summary>
    Other,
    Neck,
    Groin,
    /// <summary>
    /// The body as a whole: hits never land on it. Illnesses sit here (a cold, sepsis, food poisoning: injury types with
    /// Systemic on), whichever part caused them.
    /// </summary>
    WholeBody,
}

/// <summary>How loudly the HUD warns about an injury of a type (see <see cref="InjuryTypeDefinition.hudAlert"/>).</summary>
public enum InjuryAlertLevel
{
    /// <summary>Never on the HUD (a scratch, a bruise): the Health tab shows it.</summary>
    None,
    /// <summary>A quiet line (a cold, a sprain).</summary>
    Notice,
    /// <summary>A warning (a broken bone, an infection).</summary>
    Warning,
    /// <summary>Red and pulsing (sepsis, a wound about to kill).</summary>
    Critical,
}

/// <summary>When an injury may cause another one (see <see cref="InjuryComplication"/>).</summary>
public enum ComplicationWhen
{
    /// <summary>Once, when the injury appears (a dirty puncture: tetanus).</summary>
    Inflicted,
    /// <summary>Once, each time the injury gets worse.</summary>
    Worsened,
    /// <summary>A chance per minute while the injury is neither treated nor kept from getting worse.</summary>
    WhileUntreated,
}

/// <summary>What exposes a character to an illness (see <see cref="IllnessExposure"/>).</summary>
public enum ExposureSource
{
    /// <summary>The body is cold (Body Heat: Cold or Extremely Cold).</summary>
    Cold,
    /// <summary>The body is freezing (Body Heat: Extremely Cold).</summary>
    Freezing,
    /// <summary>The body is overheating (Body Heat: Extremely Hot).</summary>
    Overheated,
    /// <summary>Hunger is empty.</summary>
    Starving,
    /// <summary>Thirst is empty.</summary>
    Dehydrated,
    /// <summary>Rest is nearly empty (Extremely Sleepy).</summary>
    Exhausted,
    /// <summary>A wound is open: neither bandaged, treated nor healed.</summary>
    OpenWound,
    /// <summary>The character is bleeding.</summary>
    Bleeding,
}

/// <summary>The picture of an injury type that has no icon of its own (the Health tab and the HUD draw it).</summary>
public enum InjuryIconShape
{
    /// <summary>Chosen from the type's tags (bleeding: a drop, fracture: a bone...).</summary>
    Auto,
    Drop,
    Cut,
    Bone,
    Flame,
    Frost,
    Biohazard,
    Bruise,
    Eye,
    Germ,
    Stomach,
    Dizzy,
    Stump,
    Joint,
    Skull,
    Ear,
    Lungs,
    Fang,
    /// <summary>A plain dot.</summary>
    Dot,
}

/// <summary>
/// What something does to the sight of the character's player - an injury stage, a disability, an episode - each
/// 0-1. Purely what the player sees: it changes the camera's picture (and the names over people), never the HUD, the
/// inventory, dialogue or any other window, which stay readable. The stage's or trait's other parts do the gameplay.
/// <para>Blur, colours, glare and visual snow use URP post-processing (found at runtime, nothing to set up); without
/// it they fall back to a haze or tint drawn over the picture. Everything else works in any render pipeline.</para>
/// </summary>
[Serializable]
public class VisionEffect
{
    [Header("Dark and dim")]
    [Tooltip("How dark the hurt eye's half of the screen gets (a side: left or right; no side: the whole screen). " +
             "1 = that eye sees nothing.")]
    [Range(0f, 1f)] public float darkness = 0f;
    [Tooltip("A milky haze over everything: the picture loses its contrast (a swollen eye, a fever).")]
    [Range(0f, 1f)] public float haze = 0f;
    [Tooltip("The edges of the view close in (blood loss, a concussion, glaucoma, panic).")]
    [Range(0f, 1f)] public float tunnel = 0f;

    [Header("Focus")]
    [Tooltip("Far things are blurred, the farther the more (short sight): about 24 m stays sharp at 0.3, 7 m at 0.5. " +
             "From 0.65 on everything past arm's length is a blur. Names over people blur away with it.")]
    [Range(0f, 1f)] public float farBlur = 0f;
    [Tooltip("Near things are blurred while far ones stay sharp (long sight): your hands, a melee opponent.")]
    [Range(0f, 1f)] public float nearBlur = 0f;
    [Tooltip("A second, fainter picture beside the first, drifting apart and back together (double vision). The scene " +
             "is drawn a second time, at half resolution, while the two pictures are apart.")]
    [Range(0f, 1f)] public float doubleVision = 0f;

    [Header("Colour and light")]
    [Tooltip("Colours fade toward grey (sight in dim light, a faint coming on, a thick fever).")]
    [Range(0f, 1f)] public float colourLoss = 0f;
    [Tooltip("Colour blindness: which colours look alike. Names and bars over people change with it: a red-green " +
             "colour-blind player can mistake an enemy's red name for a friend's green one.")]
    public ColourBlindness colourBlindness = ColourBlindness.None;
    [Tooltip("How strong the colour blindness is (1 = full, less = a colour weakness).")]
    [Range(0f, 1f)] public float colourBlindDegree = 1f;
    [Tooltip("The picture yellows and dulls (an old, clouded lens: cataracts).")]
    [Range(0f, 1f)] public float yellowing = 0f;
    [Tooltip("A sickly green tinge (nausea).")]
    [Range(0f, 1f)] public float nausea = 0f;
    [Tooltip("Light dazzles: bright things bloom with halos and the picture washes out (light sensitivity, cataracts).")]
    [Range(0f, 1f)] public float glare = 0f;

    [Header("Spots")]
    [Tooltip("A dark smudge in the middle of the view, right where you look (macular degeneration).")]
    [Range(0f, 1f)] public float blindSpot = 0f;
    [Tooltip("Specks and threads drift across the view, lag behind when you look around and slowly sink.")]
    [Range(0f, 1f)] public float floaters = 0f;
    [Tooltip("Fine static over everything, like a badly tuned screen (visual snow).")]
    [Range(0f, 1f)] public float snow = 0f;
    [Tooltip("A shimmering zigzag arc grows from near the middle out of the view, over and over (the aura of a migraine).")]
    [Range(0f, 1f)] public float aura = 0f;

    [Header("Eyelids")]
    [Tooltip("The eyelids twitch shut at random: a hard blink, a flutter, a squeeze that holds them shut for a moment.")]
    [Range(0f, 1f)] public float blinks = 0f;
    [Tooltip("The eyelids narrow the view from above and below (squinting into the light, drooping eyelids).")]
    [Range(0f, 1f)] public float squint = 0f;

    [Header("Motion")]
    [Tooltip("The picture pulses and the horizon slowly leans (dizziness).")]
    [Range(0f, 1f)] public float sway = 0f;
    [Tooltip("The view jitters as the eyes shake (nystagmus): what you aim at keeps slipping under the crosshair.")]
    [Range(0f, 1f)] public float shake = 0f;
    [Tooltip("The world spins: it keeps sliding one way and rolls like the deck of a boat (vertigo).")]
    [Range(0f, 1f)] public float spin = 0f;

    public VisionEffect() { }

    public VisionEffect(float darkness, float haze = 0f, float tunnel = 0f, float sway = 0f)
    {
        this.darkness = darkness;
        this.haze = haze;
        this.tunnel = tunnel;
        this.sway = sway;
    }

    /// <summary>A copy (every field).</summary>
    public VisionEffect Clone() => (VisionEffect)MemberwiseClone();

    public bool HasAny => darkness > 0f || haze > 0f || tunnel > 0f || sway > 0f || HasExtras;

    /// <summary>Anything besides the first four (darkness, haze, tunnel, sway)?</summary>
    public bool HasExtras =>
        farBlur > 0f || nearBlur > 0f || doubleVision > 0f || colourLoss > 0f || (colourBlindness != ColourBlindness.None && colourBlindDegree > 0f) ||
        yellowing > 0f || nausea > 0f || glare > 0f || blindSpot > 0f || floaters > 0f || snow > 0f || aura > 0f ||
        blinks > 0f || squint > 0f || shake > 0f || spin > 0f;

    /// <summary>Same darkness, haze, tunnel and sway as <paramref name="other"/> (the four of older versions)?</summary>
    public bool SameBasics(VisionEffect other) =>
        other != null && Mathf.Approximately(darkness, other.darkness) && Mathf.Approximately(haze, other.haze) &&
        Mathf.Approximately(tunnel, other.tunnel) && Mathf.Approximately(sway, other.sway);

    /// <summary>Takes every field but the first four from <paramref name="other"/>.</summary>
    public void CopyExtrasFrom(VisionEffect other)
    {
        if (other == null)
            return;
        farBlur = other.farBlur; nearBlur = other.nearBlur; doubleVision = other.doubleVision;
        colourLoss = other.colourLoss; colourBlindness = other.colourBlindness; colourBlindDegree = other.colourBlindDegree;
        yellowing = other.yellowing; nausea = other.nausea; glare = other.glare;
        blindSpot = other.blindSpot; floaters = other.floaters; snow = other.snow; aura = other.aura;
        blinks = other.blinks; squint = other.squint; shake = other.shake; spin = other.spin;
    }

    public string Describe() => Describe(BodyPartSide.Center, false);

    /// <summary>
    /// In a few words. <paramref name="eye"/>: which eye the darkness is in; <paramref name="wholeView"/>: a Center
    /// darkness is both eyes (a disability) rather than "that side" (an injury).
    /// </summary>
    public string Describe(BodyPartSide eye, bool wholeView)
    {
        var bits = new List<string>();
        if (darkness > 0f)
        {
            string side = eye == BodyPartSide.Center ? "" : eye.ToString().ToLowerInvariant() + " ";
            if (darkness >= 0.95f)
                bits.Add(eye != BodyPartSide.Center ? $"blind in the {side}eye" : wholeView ? "blind" : "blind on that side");
            else
                bits.Add($"{side}sight {darkness * 100f:0}% darker");
        }
        if (farBlur >= SenseMath.HeavyBlur) bits.Add("everything past arm's length blurred");
        else if (farBlur > 0f) bits.Add($"blurred beyond {SenseMath.SharpUpTo(farBlur):0} m");
        if (nearBlur > 0f) bits.Add("near things blurred");
        if (doubleVision > 0f) bits.Add("double vision");
        if (haze > 0f) bits.Add("hazy sight");
        if (tunnel > 0f) bits.Add("tunnel vision");
        if (colourBlindness != ColourBlindness.None && colourBlindDegree > 0f) bits.Add(ColourText(colourBlindness, colourBlindDegree));
        if (colourLoss > 0f) bits.Add(colourLoss >= 0.95f ? "no colours" : "faded colours");
        if (yellowing > 0f) bits.Add("yellowed sight");
        if (nausea > 0f) bits.Add("queasy");
        if (glare > 0f) bits.Add("dazzled by light");
        if (blindSpot > 0f) bits.Add("a blind spot where you look");
        if (floaters > 0f) bits.Add("floaters");
        if (snow > 0f) bits.Add("visual snow");
        if (aura > 0f) bits.Add("a shimmering aura");
        if (blinks > 0f) bits.Add("twitching eyelids");
        if (squint > 0f) bits.Add("squinting");
        if (shake > 0f) bits.Add("shaking eyes");
        if (spin > 0f) bits.Add("the world spins");
        if (sway > 0f) bits.Add("dizziness");
        return string.Join(", ", bits);
    }

    private static string ColourText(ColourBlindness kind, float degree)
    {
        string weak = degree < 0.95f ? "weak" : "blind";
        switch (kind)
        {
            case ColourBlindness.RedBlind: return $"red-{weak} (red and green alike)";
            case ColourBlindness.GreenBlind: return $"green-{weak} (red and green alike)";
            case ColourBlindness.BlueBlind: return $"blue-{weak} (blue and yellow mixed up)";
            case ColourBlindness.NoColour: return degree < 0.95f ? "colours very faint" : "sees no colour";
            default: return "";
        }
    }
}

/// <summary>
/// What a character's sight is right now, every source together (see <see cref="VisionEffect"/>): its injuries (worked
/// out by the <see cref="InjuryController"/>), its disabilities (<see cref="DisabilityEffects"/>). Each field is the
/// strongest of its sources; the sight screen of the local player draws it.
/// </summary>
public struct InjuryVision
{
    /// <summary>Darkness of the left half of the screen, 0-1 (the left eye).</summary>
    public float left;
    /// <summary>Darkness of the right half of the screen, 0-1 (the right eye).</summary>
    public float right;
    /// <summary>Haze over everything, 0-1.</summary>
    public float haze;
    /// <summary>Edges closing in, 0-1.</summary>
    public float tunnel;
    /// <summary>Dizzy sway, 0-1.</summary>
    public float sway;

    /// <summary>The rest, as in <see cref="VisionEffect"/>.</summary>
    public float farBlur, nearBlur, doubleVision, colourLoss, colourBlindDegree, yellowing, nausea, glare;
    public float blindSpot, floaters, snow, aura, blinks, squint, shake, spin;
    public ColourBlindness colourBlindness;

    public bool Any =>
        left > 0.001f || right > 0.001f || haze > 0.001f || tunnel > 0.001f || sway > 0.001f || farBlur > 0.001f ||
        nearBlur > 0.001f || doubleVision > 0.001f || colourLoss > 0.001f || (colourBlindness != ColourBlindness.None && colourBlindDegree > 0.001f) ||
        yellowing > 0.001f || nausea > 0.001f || glare > 0.001f || blindSpot > 0.001f || floaters > 0.001f ||
        snow > 0.001f || aura > 0.001f || blinks > 0.001f || squint > 0.001f || shake > 0.001f || spin > 0.001f;

    /// <summary>Both eyes dark: the character is (nearly) blind.</summary>
    public bool Blind => left >= 0.95f && right >= 0.95f;

    /// <summary>
    /// Adds one source at <paramref name="strength"/> (0-1): its darkness goes to the eye on <paramref name="side"/>
    /// (Center: both), everything else to the whole view. Each field keeps the strongest.
    /// </summary>
    public void Include(VisionEffect v, BodyPartSide side, float strength = 1f)
    {
        if (v == null || strength <= 0f)
            return;
        float k = Mathf.Min(1f, strength);
        if (side != BodyPartSide.Right) left = Mathf.Max(left, v.darkness * k);
        if (side != BodyPartSide.Left) right = Mathf.Max(right, v.darkness * k);
        haze = Mathf.Max(haze, v.haze * k);
        tunnel = Mathf.Max(tunnel, v.tunnel * k);
        sway = Mathf.Max(sway, v.sway * k);
        farBlur = Mathf.Max(farBlur, v.farBlur * k);
        nearBlur = Mathf.Max(nearBlur, v.nearBlur * k);
        doubleVision = Mathf.Max(doubleVision, v.doubleVision * k);
        colourLoss = Mathf.Max(colourLoss, v.colourLoss * k);
        yellowing = Mathf.Max(yellowing, v.yellowing * k);
        nausea = Mathf.Max(nausea, v.nausea * k);
        glare = Mathf.Max(glare, v.glare * k);
        blindSpot = Mathf.Max(blindSpot, v.blindSpot * k);
        floaters = Mathf.Max(floaters, v.floaters * k);
        snow = Mathf.Max(snow, v.snow * k);
        aura = Mathf.Max(aura, v.aura * k);
        blinks = Mathf.Max(blinks, v.blinks * k);
        squint = Mathf.Max(squint, v.squint * k);
        shake = Mathf.Max(shake, v.shake * k);
        spin = Mathf.Max(spin, v.spin * k);
        if (v.colourBlindness != ColourBlindness.None && v.colourBlindDegree * k > colourBlindDegree)
        {
            colourBlindness = v.colourBlindness;
            colourBlindDegree = v.colourBlindDegree * k;
        }
    }

    /// <summary>Adds another combined sight (each field keeps the strongest).</summary>
    public void Include(in InjuryVision o)
    {
        left = Mathf.Max(left, o.left);
        right = Mathf.Max(right, o.right);
        haze = Mathf.Max(haze, o.haze);
        tunnel = Mathf.Max(tunnel, o.tunnel);
        sway = Mathf.Max(sway, o.sway);
        farBlur = Mathf.Max(farBlur, o.farBlur);
        nearBlur = Mathf.Max(nearBlur, o.nearBlur);
        doubleVision = Mathf.Max(doubleVision, o.doubleVision);
        colourLoss = Mathf.Max(colourLoss, o.colourLoss);
        yellowing = Mathf.Max(yellowing, o.yellowing);
        nausea = Mathf.Max(nausea, o.nausea);
        glare = Mathf.Max(glare, o.glare);
        blindSpot = Mathf.Max(blindSpot, o.blindSpot);
        floaters = Mathf.Max(floaters, o.floaters);
        snow = Mathf.Max(snow, o.snow);
        aura = Mathf.Max(aura, o.aura);
        blinks = Mathf.Max(blinks, o.blinks);
        squint = Mathf.Max(squint, o.squint);
        shake = Mathf.Max(shake, o.shake);
        spin = Mathf.Max(spin, o.spin);
        if (o.colourBlindness != ColourBlindness.None && o.colourBlindDegree > colourBlindDegree)
        {
            colourBlindness = o.colourBlindness;
            colourBlindDegree = o.colourBlindDegree;
        }
    }

    /// <summary>Every amount times <paramref name="k"/> (0-1).</summary>
    public InjuryVision Scaled(float k)
    {
        k = Mathf.Clamp01(k);
        InjuryVision v = this;
        v.left *= k; v.right *= k; v.haze *= k; v.tunnel *= k; v.sway *= k;
        v.farBlur *= k; v.nearBlur *= k; v.doubleVision *= k; v.colourLoss *= k; v.colourBlindDegree *= k;
        v.yellowing *= k; v.nausea *= k; v.glare *= k; v.blindSpot *= k; v.floaters *= k; v.snow *= k;
        v.aura *= k; v.blinks *= k; v.squint *= k; v.shake *= k; v.spin *= k;
        return v;
    }
}

/// <summary>The side of the body a part is on.</summary>
public enum BodyPartSide
{
    Center,
    Left,
    Right,
}

/// <summary>
/// Actions an injured or missing body part can stop. Body parts list which of them they stop from which impairment
/// (<see cref="BodyActionRule"/>), and injury stages can stop some directly. Serialized as numbers: append only.
/// </summary>
[Flags]
public enum BodyAction
{
    None = 0,
    Sprint = 1 << 0,
    Jump = 1 << 1,
    Dash = 1 << 2,
    Roll = 1 << 3,
    Crouch = 1 << 4,
    /// <summary>Every weapon attack (both hands).</summary>
    WeaponAttacks = 1 << 5,
    /// <summary>Holding a two-handed weapon (needs both hands as well).</summary>
    TwoHandedWeapons = 1 << 6,
    /// <summary>Holding or using anything in the main hand.</summary>
    MainHand = 1 << 7,
    /// <summary>Holding anything in the off hand (shields, a second weapon).</summary>
    OffHand = 1 << 8,
    /// <summary>
    /// The hand on the same side as the body part (an arm or a hand): read as Main Hand or Off Hand from
    /// <see cref="InjurySettings.mainHandSide"/>, so one rule works for both arms.
    /// </summary>
    HandOnThisSide = 1 << 9,
    /// <summary>Raising a shield or a weapon guard.</summary>
    Block = 1 << 10,
    /// <summary>Casting abilities.</summary>
    CastAbilities = 1 << 11,
    /// <summary>Using items (potions, food, medical items).</summary>
    UseItems = 1 << 12,
}

/// <summary>How a hit was resisted, as a filter (several may be chosen).</summary>
[Flags]
public enum InjuryDamageKinds
{
    None = 0,
    Physical = 1 << 0,
    Magical = 1 << 1,
    True = 1 << 2,
    All = Physical | Magical | True,
}

/// <summary>How a hit arrived, as a filter (several may be chosen).</summary>
[Flags]
public enum InjuryDeliveries
{
    None = 0,
    /// <summary>Hits that do not say how they arrived (older weapons, scripts).</summary>
    Unknown = 1 << 0,
    Melee = 1 << 1,
    Projectile = 1 << 2,
    Area = 1 << 3,
    All = Unknown | Melee | Projectile | Area,
}

/// <summary>What happens when a part's condition reaches 0.</summary>
public enum ZeroConditionRule
{
    /// <summary>Nothing more (the part simply works as badly as it can).</summary>
    Nothing,
    /// <summary>The part is lost (only parts that can be lost).</summary>
    LoseLimb,
    /// <summary>The character is stunned for a moment (a blow to the head).</summary>
    Stun,
    /// <summary>The character dies (true damage through the normal death rules: unconsciousness still applies).</summary>
    Kill,
}

/// <summary>Where a treatment came from.</summary>
public enum TreatmentSource
{
    /// <summary>A medical item from the inventory (bandage, splint, suture kit...).</summary>
    Item,
    /// <summary>An ability (a healing spell, a racial regeneration).</summary>
    Ability,
    /// <summary>Healing over time.</summary>
    Natural,
    /// <summary>A healer in a city (placeholder: see <see cref="CityInjuryTreatment"/>).</summary>
    City,
    /// <summary>Your own scripts.</summary>
    Script,
}

/// <summary>Which hands can hold and use things right now (see <see cref="IBodyActionLimits.Hands"/>).</summary>
public struct HandCapability
{
    public bool mainHand;
    public bool offHand;
    public bool twoHanded;
    /// <summary>Why the main hand cannot be used (empty when it can).</summary>
    public string mainReason;
    /// <summary>Why the off hand cannot be used.</summary>
    public string offReason;
    /// <summary>Why two-handed weapons cannot be held.</summary>
    public string twoHandedReason;

    /// <summary>Both hands free (no injury system, or no injuries).</summary>
    public static HandCapability Full => new HandCapability { mainHand = true, offHand = true, twoHanded = true };

    /// <summary>At least one hand can hold something.</summary>
    public bool AnyHand => mainHand || offHand;

    public bool IsFull => mainHand && offHand && twoHanded;
}

/// <summary>
/// What a character's body allows right now. The injury system implements it (<see cref="InjuryController"/>) and
/// registers it on the character's <see cref="CombatEntity.BodyLimits"/>; movement, weapons, hands, items and
/// abilities ask it through <see cref="CombatEntity.AllowsAction"/>. For a limit from elsewhere (a curse that stops
/// jumping) use <see cref="CombatEntity.SetActionBlock"/>, which adds to the injuries. Assign your own implementation
/// only to a character without the injury system: the injury controller sets itself there when it is enabled.
/// </summary>
public interface IBodyActionLimits
{
    /// <summary>May the character do <paramref name="action"/>? (several flags = all of them).</summary>
    bool Allows(BodyAction action);

    /// <summary>Why <paramref name="action"/> is not allowed ("Left leg broken"); empty when it is.</summary>
    string ReasonFor(BodyAction action);

    /// <summary>Which hands can hold things.</summary>
    HandCapability Hands { get; }
}

/// <summary>How the character gets around with the legs it has (see <see cref="BodyLocomotion"/>).</summary>
public enum LocomotionMode
{
    /// <summary>Walks and runs normally.</summary>
    Normal,
    /// <summary>A hurt leg or foot (or a missing foot): walks with a limp.</summary>
    Limping,
    /// <summary>One leg cannot carry weight (lost or useless): hops on the other, in bursts.</summary>
    Hopping,
    /// <summary>No leg can carry weight: drags itself along with the arms.</summary>
    Crawling,
}

/// <summary>
/// How the character's legs let it move right now: the mode (limp, hop, crawl), how fast compared to a healthy body,
/// and what the animator and the colliders need (limp amount and side, hop rhythm, body height). Made by the
/// <see cref="InjuryController"/> from the legs' state; movement reads it through <see cref="CombatEntity.Locomotion"/>.
/// </summary>
public struct BodyLocomotion
{
    public LocomotionMode mode;
    /// <summary>How badly it limps, 0-1 (Limping; 1 also while hopping or crawling).</summary>
    public float limp;
    /// <summary>The bad leg: -1 = left, +1 = right, 0 = none (or both).</summary>
    public float limpSide;
    /// <summary>Legs that cannot carry weight (lost, or too hurt).</summary>
    public int unusableLegs;
    /// <summary>Legs that are missing.</summary>
    public int missingLegs;
    /// <summary>Feet that are missing (the leg is still there: it walks on the stump).</summary>
    public int missingFeet;
    /// <summary>Arms that are missing (from the upper arm or the forearm), for one-armed animations.</summary>
    public int missingArms;
    /// <summary>Walking hurts (a bad limp, a stump): the strain consequence runs while moving.</summary>
    public bool painful;
    /// <summary>Speed on top of the character's stats (1 = unchanged). Hopping averages to it over a hop.</summary>
    public float speedMultiplier;
    /// <summary>Seconds of one hop (Hopping).</summary>
    public float hopPeriod;
    /// <summary>Share of a hop spent moving (the rest is the landing).</summary>
    public float hopMoveShare;
    /// <summary>Height of the body's collider compared to standing (1 = standing; ~0.5 with no legs).</summary>
    public float heightFactor;
    /// <summary>Why it moves like this ("Left leg is missing").</summary>
    public string reason;

    /// <summary>A healthy body.</summary>
    public static BodyLocomotion Normal => new BodyLocomotion { mode = LocomotionMode.Normal, speedMultiplier = 1f, heightFactor = 1f, hopPeriod = 0.6f, hopMoveShare = 1f, reason = "" };

    public bool IsNormal => mode == LocomotionMode.Normal;

    /// <summary>
    /// The speed multiplier at <paramref name="time"/> (the movement clock): steady, except hopping, which moves in a
    /// burst at the start of each hop and stands still on landing (the average is <see cref="speedMultiplier"/>).
    /// </summary>
    public float SpeedAt(float time)
    {
        float s = Mathf.Max(0f, speedMultiplier);
        if (mode != LocomotionMode.Hopping || hopPeriod <= 0.05f || hopMoveShare >= 0.999f || hopMoveShare <= 0.05f)
            return s;
        float phase = HopPhase(time);
        if (phase >= hopMoveShare)
            return 0f;
        // A half sine over the moving share: averages to s over the whole hop.
        return s / hopMoveShare * Mathf.Sin(phase / hopMoveShare * Mathf.PI) * (Mathf.PI * 0.5f);
    }

    /// <summary>Where in the current hop the body is, 0-1 (for the animator's Hop Cycle).</summary>
    public float HopPhase(float time) => hopPeriod > 0.05f ? Mathf.Repeat(time, hopPeriod) / hopPeriod : 0f;

    public string Describe()
    {
        switch (mode)
        {
            case LocomotionMode.Limping: return $"Limping ({limp * 100f:0}%)";
            case LocomotionMode.Hopping: return "Hopping on one leg";
            case LocomotionMode.Crawling: return "Crawling";
            default: return "Walking normally";
        }
    }
}

/// <summary>
/// Optional companion of <see cref="IBodyActionLimits"/>: how the body moves (limp, hop, crawl). The injury system
/// implements it; <see cref="CombatEntity.Locomotion"/> reads it.
/// </summary>
public interface IBodyLocomotion
{
    BodyLocomotion Locomotion { get; }
}

/// <summary>Names and descriptions of the <see cref="BodyAction"/> flags (inspectors, tooltips).</summary>
public static class BodyActions
{
    /// <summary>The single flags, in order.</summary>
    public static readonly BodyAction[] All =
    {
        BodyAction.Sprint, BodyAction.Jump, BodyAction.Dash, BodyAction.Roll, BodyAction.Crouch, BodyAction.WeaponAttacks,
        BodyAction.TwoHandedWeapons, BodyAction.MainHand, BodyAction.OffHand, BodyAction.HandOnThisSide, BodyAction.Block,
        BodyAction.CastAbilities, BodyAction.UseItems,
    };

    /// <summary>"Cannot sprint", "Cannot hold two-handed weapons"...</summary>
    public static string Describe(BodyAction a)
    {
        switch (a)
        {
            case BodyAction.Sprint: return "Cannot sprint";
            case BodyAction.Jump: return "Cannot jump";
            case BodyAction.Dash: return "Cannot dash";
            case BodyAction.Roll: return "Cannot roll";
            case BodyAction.Crouch: return "Cannot crouch";
            case BodyAction.WeaponAttacks: return "Cannot attack with weapons";
            case BodyAction.TwoHandedWeapons: return "Cannot hold two-handed weapons";
            case BodyAction.MainHand: return "Main hand unusable";
            case BodyAction.OffHand: return "Off hand unusable";
            case BodyAction.HandOnThisSide: return "This hand is unusable";
            case BodyAction.Block: return "Cannot block";
            case BodyAction.CastAbilities: return "Cannot cast abilities";
            case BodyAction.UseItems: return "Cannot use items";
            default: return a.ToString();
        }
    }

    /// <summary>Every flag set in <paramref name="actions"/>, described ("Cannot sprint, Cannot jump").</summary>
    public static string DescribeAll(BodyAction actions)
    {
        if (actions == BodyAction.None)
            return "nothing";
        var parts = new List<string>();
        foreach (BodyAction a in All)
            if ((actions & a) != 0)
                parts.Add(Describe(a));
        return string.Join(", ", parts);
    }

    /// <summary>
    /// <see cref="BodyAction.HandOnThisSide"/> read for a part on <paramref name="side"/>: Main Hand on the main-hand
    /// side, Off Hand on the other (a centre part keeps nothing of it).
    /// </summary>
    public static BodyAction ResolveSide(BodyAction actions, BodyPartSide side, BodyPartSide mainHandSide)
    {
        if ((actions & BodyAction.HandOnThisSide) == 0)
            return actions;
        actions &= ~BodyAction.HandOnThisSide;
        if (side == BodyPartSide.Center)
            return actions;
        return actions | (side == mainHandSide ? BodyAction.MainHand : BodyAction.OffHand);
    }

    /// <summary>The kinds of a hit as filter flags.</summary>
    public static InjuryDamageKinds KindOf(DamageType type)
    {
        switch (type)
        {
            case DamageType.Magical: return InjuryDamageKinds.Magical;
            case DamageType.True: return InjuryDamageKinds.True;
            default: return InjuryDamageKinds.Physical;
        }
    }

    /// <summary>The delivery of a hit as filter flags (periodic damage never matches).</summary>
    public static InjuryDeliveries DeliveryOf(DamageDelivery d)
    {
        switch (d)
        {
            case DamageDelivery.Melee: return InjuryDeliveries.Melee;
            case DamageDelivery.Projectile: return InjuryDeliveries.Projectile;
            case DamageDelivery.Area: return InjuryDeliveries.Area;
            case DamageDelivery.Periodic: return InjuryDeliveries.None;
            default: return InjuryDeliveries.Unknown;
        }
    }
}
