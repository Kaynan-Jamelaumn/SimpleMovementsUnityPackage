using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>What a creature can do besides its basic attack.</summary>
public enum CreatureSpecial
{
    None = 0,
    /// <summary>A cone of fire from the mouth that follows its target.</summary>
    FireBreath = 1,
    /// <summary>Two wingbeats that throw everything in front of it back.</summary>
    WingGust = 2,
    /// <summary>Lowers its head, scrapes the ground and runs its target down.</summary>
    Charge = 3,
    /// <summary>Spits venom at the eyes.</summary>
    VenomSpit = 4,
    /// <summary>The stinger comes down over its back.</summary>
    TailSting = 5,
    /// <summary>Rears up and comes down with all its weight.</summary>
    Stomp = 6,
    /// <summary>Throws a web that holds its target.</summary>
    Web = 7,
    /// <summary>Throws a loop of its body around everything near it and tightens it.</summary>
    Squeeze = 8,
    /// <summary>Dives into the ground and leaps out at its target.</summary>
    Breach = 9,
    /// <summary>Throws a ball of dark fire from its staff; it turns after its target.</summary>
    SoulBolt = 10,
    /// <summary>Bursts and fills the air around it with spores.</summary>
    Spores = 11,
    /// <summary>Throws a ball of spores that bursts where it lands.</summary>
    SporeBolt = 12,
    /// <summary>Spins round with everything it holds stretched out.</summary>
    Whirl = 13,
    /// <summary>Both fists, or the club, over its head and down in front of it.</summary>
    Slam = 14,
    /// <summary>Shield first.</summary>
    ShieldBash = 15,
    /// <summary>A long step and a long blade.</summary>
    Lunge = 16,
    /// <summary>Turns on its heel, and the tail follows.</summary>
    TailSweep = 17,
    /// <summary>Holds out its head and lets it scream: cold fire, and legs that will not run.</summary>
    SoulScream = 18,
    /// <summary>Throws what it has in its hand.</summary>
    Throw = 19,
    /// <summary>Gathers itself and springs, claws first.</summary>
    Pounce = 20,
    /// <summary>Shuts its jaws on something and rolls.</summary>
    DeathRoll = 21,
    /// <summary>A shriek that slows and silences.</summary>
    Screech = 22,
    /// <summary>The tongue shoots out and drags its target in.</summary>
    TongueLash = 23,
    /// <summary>Slides in on its belly and bowls over what is in the way.</summary>
    BellySlide = 24,
    /// <summary>Drives its hands into the ground; roots come up under its target and hold it.</summary>
    Roots = 25,
    /// <summary>Lobs a clay pot that bursts into flame.</summary>
    FirePot = 26,
    /// <summary>A cry that makes its own side fight harder, and gives the other side pause.</summary>
    WarCry = 27,
    /// <summary>Tears a boulder (or a lump of ice) out of the ground and throws it overarm.</summary>
    BoulderThrow = 28,
    /// <summary>A breath of winter: it chills and slows.</summary>
    FrostBreath = 29,
    /// <summary>A blow into the ground that sets everything before it alight.</summary>
    FireSlam = 30,
    /// <summary>A long step and something poisonous at the end of it.</summary>
    VenomStab = 31,
    /// <summary>Spits a ball of water that knocks its target back.</summary>
    WaterBolt = 32,
    /// <summary>Seizes its target and drinks: what the target loses it gains.</summary>
    BloodDrain = 33,
    /// <summary>Calls others of its kind (Summons).</summary>
    Summon = 34,
    /// <summary>Whoever meets its eyes stands like stone.</summary>
    PetrifyingGaze = 35,
    /// <summary>A line of spikes runs through the ground towards its target.</summary>
    SpikeSurge = 36,
    /// <summary>A fan of spines, quills or bolts.</summary>
    Volley = 37,
    /// <summary>Is gone, and is behind you.</summary>
    ShadowStep = 38,
    /// <summary>A ray from its eye that follows its target.</summary>
    EyeBeam = 39,
    /// <summary>A blow to the mind: it hurts, slows and silences where the target stands.</summary>
    MindBlast = 40,
    /// <summary>Draws in and hardens: for a moment nothing hurts it, and it mends.</summary>
    StoneSkin = 41,
    /// <summary>One bite after another, as fast as it has heads.</summary>
    Bites = 42,
    /// <summary>A charge that leaves its target burning.</summary>
    FlameCharge = 43,
    /// <summary>Throws itself over its target and holds it while it digests.</summary>
    Engulf = 44,
    /// <summary>A wave through the ground, all the way round.</summary>
    Quake = 45,
    /// <summary>A cloud of poison breathed out in front of it.</summary>
    VenomBreath = 46,
    /// <summary>A blast of sand and stones.</summary>
    SandBreath = 47,
    /// <summary>Lightning where its target stands.</summary>
    Lightning = 48,
    /// <summary>A cut that leaves the blade and flies on.</summary>
    SwordWave = 49,
    /// <summary>Draws, aims and lets fly.</summary>
    Shoot = 50,
}

/// <summary>One more attack of a creature that has several. They share its one special animation.</summary>
[Serializable]
public class CreatureExtraAttack
{
    public CreatureSpecial kind = CreatureSpecial.None;
    [Min(0f)] public float damage = 20f;
    [Min(0.5f)] public float reach = 6f;
    [Min(1f)] public float cooldown = 20f;
    public GameObject effect;
    public GameObject impact;
    [Tooltip("What a Summon calls.")]
    public GameObject summons;
    [Tooltip("Body parts it needs: with one of them cut off it can not do it any more.")]
    public List<string> needs = new List<string>();
    [Tooltip("What its magic is made of. None: as usual for this kind of attack.")]
    public ElementType element = ElementType.None;
}

/// <summary>A war cry: creatures that hear it hit harder and move faster for a while (<see cref="CreatureBody.Rally"/>).</summary>
[Serializable, AbilityMenu("Support/Rally Creatures", "The creatures it reaches hit harder and move faster for a while.", 9)]
public class RallyEffect : AbilityEffect
{
    [Tooltip("How much harder they hit (0.25 = by a quarter).")]
    [Min(0f)] public float strength = 0.25f;
    [Tooltip("How much faster they move.")]
    [Min(0f)] public float pace = 0.15f;
    [Min(0.5f)] public float duration = 8f;

    public RallyEffect() { onlyAffects = TargetFilter.Self | TargetFilter.Allies; }

    public override void Apply(ref EffectContext ctx)
    {
        if (ctx.target != null && ctx.target.TryGetComponent(out CreatureBody body))
            body.Rally(strength, pace, duration * ctx.stats.duration);
    }

    public override string Describe(in AbilityStats s) => $"its side hits {strength * 100f:0}% harder for {duration * s.duration:0.#} s";
}

/// <summary>
/// Gives a creature its special attack: an ability made for the animation it has (its trigger "Special"; the hit lands on the
/// frame the animation strikes), added to its Mob Ability Controller when it wakes. The AI uses it like any other ability.
/// Set <see cref="kind"/> to None and fill the controller's Ability Slots to give it abilities of your own; or make this one an
/// asset (the button in its inspector) and edit that.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MobAbilityController))]
[AddComponentMenu("SimpleMovements/Mobs/Creature Special Attack")]
public class CreatureSpecialAttack : MonoBehaviour
{
    public const string Trigger = "Special";

    [SerializeField] private CreatureSpecial kind = CreatureSpecial.None;
    [Tooltip("Damage of the whole attack (a breath deals it over its length).")]
    [SerializeField, Min(0f)] private float damage = 20f;
    [Tooltip("How far it reaches (metres).")]
    [SerializeField, Min(0.5f)] private float reach = 6f;
    [SerializeField, Min(1f)] private float cooldown = 12f;
    [Tooltip("Shown while it happens: the breath, the thing it throws, the dust it raises.")]
    [SerializeField] private GameObject effect;
    [Tooltip("Shown where it lands.")]
    [SerializeField] private GameObject impact;
    [Tooltip("Body parts it needs: with one of them cut off it can not do it any more.")]
    [SerializeField] private List<string> needs = new List<string>();
    [Tooltip("What a Summon calls: the prefab of another creature.")]
    [SerializeField] private GameObject summons;
    [Tooltip("What its magic is made of: a Soul Bolt of fire, a Sword Wave of wind. None: as usual for this kind of attack.")]
    [SerializeField] private ElementType element = ElementType.None;
    [Tooltip("More attacks, for creatures that have several. They share the one special animation.")]
    [SerializeField] private List<CreatureExtraAttack> more = new List<CreatureExtraAttack>();
    [Tooltip("The attack as an asset of its own (Make It An Asset, below): everything about it is edited there and the numbers above no longer count. Empty = made from them when the game starts.")]
    [SerializeField] private AbilityDefinition asset;

    private static readonly Dictionary<string, AbilityDefinition> made = new Dictionary<string, AbilityDefinition>(StringComparer.Ordinal);

    private MobAbilityController abilities;
    private CreatureBody body;
    private AbilityDefinition ability;
    private readonly List<Ready> all = new List<Ready>();

    /// <summary>An attack it has: what it needs for it, and whether it has that.</summary>
    private sealed class Ready
    {
        public AbilityDefinition ability;
        public CreatureSpecial kind;
        public List<string> needs;
        public bool able = true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => made.Clear();

    public CreatureSpecial Kind => kind;

    /// <summary>Its other attacks (most creatures have none).</summary>
    public IReadOnlyList<CreatureExtraAttack> More => more;

    /// <summary>The ability (null before it woke, or without a special attack).</summary>
    public AbilityDefinition Ability => ability;

    private void Start()
    {
        abilities = GetComponent<MobAbilityController>();
        body = GetComponent<CreatureBody>();
        if (abilities == null)
            return;
        ability = asset != null ? asset : Made(kind, damage, reach, cooldown, effect, impact, summons, element);
        Learn(ability, kind, needs);
        foreach (CreatureExtraAttack x in more)
            if (x != null)
                Learn(Made(x.kind, x.damage, x.reach, x.cooldown, x.effect, x.impact, x.summons, x.element), x.kind, x.needs);
        if (body != null && all.Count > 0)
        {
            body.PartLost += OnBodyChanged;
            body.PartRestored += OnBodyChanged;
        }
    }

    private void Learn(AbilityDefinition what, CreatureSpecial how, List<string> with)
    {
        if (what == null)
            return;
        abilities.AddSlot(what);
        all.Add(new Ready { ability = what, kind = how, needs = with });
    }

    /// <summary>The ability made from these numbers; creatures of one kind share it.</summary>
    private AbilityDefinition Made(CreatureSpecial how, float hurt, float far, float every, GameObject shown, GameObject lands, GameObject calls, ElementType of)
    {
        if (how == CreatureSpecial.None)
            return null;
        Mob mob = GetComponent<Mob>();
        string key = $"{(mob != null ? mob.type : name)}|{how}|{hurt:0.#}|{far:0.#}|{every:0.#}|{RunSpeed:0.#}";
        if (!made.TryGetValue(key, out AbilityDefinition d) || d == null)
        {
            d = AbilityPresets.AsRuntime(MadeOf(of, Create(how, hurt, far, every, RunSpeed, shown, lands, calls)), "creature/" + key);
            made[key] = d;
        }
        return d;
    }

    private void OnDestroy()
    {
        if (body != null)
        {
            body.PartLost -= OnBodyChanged;
            body.PartRestored -= OnBodyChanged;
        }
    }

    private float RunSpeed => TryGetComponent(out SpeedManager speed) ? speed.BaseSpeed : 6f;

    /// <summary>A new definition of its attack, made from the numbers here.</summary>
    public AbilityDefinition Make() => MadeOf(element, Create(kind, damage, reach, cooldown, RunSpeed, effect, impact, summons));

    /// <summary>It lost a part, or one has grown back: what can it still do?</summary>
    private void OnBodyChanged(string part)
    {
        foreach (Ready r in all)
        {
            bool can = !body.Crawling || FromTheGround(r.kind); // the others need its legs: it bites, claws or stabs from down there
            foreach (string need in r.needs)
                foreach (string missing in body.Lost)
                    can &= !string.Equals(need, missing, StringComparison.OrdinalIgnoreCase);
            if (can == r.able)
                continue;
            r.able = can;
            for (int i = 0; i < abilities.SlotCount; i++)
                if (abilities.GetSlot(i) != null && abilities.GetSlot(i).ability == r.ability)
                    abilities.GetSlot(i).enabled = can;
        }
    }

    /// <summary>Can a creature that has lost a leg and crawls still do it?</summary>
    private static bool FromTheGround(CreatureSpecial special)
    {
        switch (special)
        {
            case CreatureSpecial.SoulBolt: case CreatureSpecial.SporeBolt: case CreatureSpecial.Spores:
            case CreatureSpecial.SoulScream: case CreatureSpecial.Throw: case CreatureSpecial.Roots: case CreatureSpecial.Screech:
            case CreatureSpecial.FirePot: case CreatureSpecial.WarCry: case CreatureSpecial.FrostBreath: case CreatureSpecial.WaterBolt:
            case CreatureSpecial.Summon: case CreatureSpecial.PetrifyingGaze: case CreatureSpecial.EyeBeam: case CreatureSpecial.MindBlast:
            case CreatureSpecial.VenomBreath: case CreatureSpecial.Lightning: case CreatureSpecial.Shoot: return true;
            default: return false;
        }
    }

    // ------------------------------------------------------------------ the abilities
    private static HitSettings Hit(params AbilityEffect[] effects) => new HitSettings(TargetFilter.Enemies, effects);

    /// <summary>
    /// The ability of a special attack. Its wind-up is the time the animation takes to strike.
    /// <paramref name="run"/>: how fast the creature runs (a charge is a good deal faster).
    /// </summary>
    public static AbilityDefinition Create(CreatureSpecial kind, float damage, float reach, float cooldown, float run, GameObject effect = null, GameObject impact = null, GameObject summons = null)
    {
        AbilityDefinition d = ScriptableObject.CreateInstance<AbilityDefinition>();
        d.cooldown = cooldown;
        d.movementWhileCasting = CasterMovementRule.Stop;
        d.targeting.range = reach;
        d.targeting.aimLock = AbilityAimLock.TrackUntilRelease;
        d.targeting.aimTurnRate = 120f;
        d.presentation.castTrigger = Trigger;
        d.presentation.noiseRadius = 18f;
        d.absorption.canBeAbsorbed = false; // made while playing: nothing a save could keep
        d.ai.priority = 1.5f;
        switch (kind)
        {
            case CreatureSpecial.FireBreath:
                Named(d, "Fire Breath", AbilityTag.Ranged | AbilityTag.Area);
                d.castTime = 0.66f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                // What is seen comes from the mouth and follows its target; what burns is a cone in front of the body. (A beam
                // is measured from the middle of the body, and this mouth is far ahead of it.)
                d.actions.Add(new BeamAction
                {
                    length = reach * 0.72f, width = 2.4f, duration = 1.2f, tickInterval = 0.6f, turnRate = 30f, beamPrefab = effect, hit = Hit(),
                });
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach, angle = 34f, height = 7f, baseOffset = -4f }, hitCount = 6, hitInterval = 0.2f, followCaster = true,
                    hit = Hit(new DamageEffect { amount = damage / 6f, variance = 0f, element = ElementType.Fire, damageType = DamageType.Magical },
                        new DamageOverTimeEffect { damagePerTick = damage * 0.03f, duration = 3f, element = ElementType.Fire, damageType = DamageType.Magical }),
                });
                break;
            case CreatureSpecial.WingGust:
                Named(d, "Wing Gust", AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.38f;
                d.activeTime = 0.6f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach, angle = 110f, height = 4f, baseOffset = -1f }, hitCount = 2, hitInterval = 0.46f, vfx = effect,
                    hit = Hit(new DamageEffect { amount = damage * 0.5f, form = DamageForm.Blunt, element = ElementType.Wind }, new KnockbackEffect { distance = 3.2f, arcHeight = 0.7f, direction = DisplacementDirection.AwayFromOrigin }),
                });
                break;
            case CreatureSpecial.Charge:
                Named(d, "Charge", AbilityTag.GapCloser | AbilityTag.Mobility); // not Melee: it would fight from this far away
                d.castTime = 0.7f;
                d.activeTime = 0.45f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.targeting.minRange = 3f;
                d.targeting.leadTarget = 0.3f;
                d.ai.preferredMinDistance = 4f;
                d.actions.Add(new MovementAction
                {
                    mode = MovementActionMode.Charge, distance = reach, speed = Mathf.Max(12f, run * 2.1f), pathWidth = 1.8f, startVfx = effect,
                    pathHit = Hit(new DamageEffect { amount = damage, form = DamageForm.Blunt }, new KnockbackEffect { distance = 3.5f, arcHeight = 0.8f, direction = DisplacementDirection.AwayFromOrigin }),
                });
                break;
            case CreatureSpecial.VenomSpit:
                Named(d, "Venom Spit", AbilityTag.Ranged | AbilityTag.Projectile | AbilityTag.Debuff);
                d.castTime = 0.38f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 2.5f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 17f, maxDistance = reach + 3f, radius = 0.25f, gravity = 2f, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage * 0.4f, element = ElementType.Poison, damageType = DamageType.Magical },
                        new DamageOverTimeEffect { damagePerTick = damage * 0.075f, duration = 4f, element = ElementType.Poison, damageType = DamageType.Magical }, new SlowEffect { slowAmount = 0.3f, duration = 2.5f }),
                });
                break;
            case CreatureSpecial.TailSting:
                Named(d, "Tail Sting", AbilityTag.Melee | AbilityTag.Debuff);
                d.castTime = 0.45f;
                d.activeTime = 0.35f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.leadTarget = 0.2f;
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach + 0.5f, angle = 45f, height = 3.5f, baseOffset = -1f }, vfx = impact,
                    hit = new HitSettings(TargetFilter.Enemies, new DamageEffect { amount = damage * 0.6f, form = DamageForm.Pierce },
                        new DamageOverTimeEffect { damagePerTick = damage * 0.05f, duration = 4f, element = ElementType.Poison, damageType = DamageType.Magical }) { maxTargets = 1 },
                });
                break;
            case CreatureSpecial.Stomp:
                Named(d, "Stomp", AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.78f;
                d.activeTime = 0.5f;
                d.targeting.mode = AbilityTargetingMode.Self;
                d.actions.Add(new AreaHitAction
                {
                    shape = HitShape.CircleShape(reach), vfx = effect, scaleVfxWithArea = false,
                    hit = new HitSettings(TargetFilter.Enemies, new DamageEffect { amount = damage, form = DamageForm.Crush }, new KnockbackEffect { distance = 2.5f, arcHeight = 0.6f }, new SlowEffect { slowAmount = 0.4f, duration = 2f }) { edgeMultiplier = 0.5f },
                });
                break;
            case CreatureSpecial.Web:
                Named(d, "Web", AbilityTag.Ranged | AbilityTag.Projectile | AbilityTag.Control);
                d.castTime = 0.56f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 3f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 15f, maxDistance = reach + 3f, radius = 0.45f, gravity = 3f, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage * 0.3f }, new RootEffect { duration = 1.6f }, new SlowEffect { slowAmount = 0.5f, duration = 4f }),
                });
                break;
            case CreatureSpecial.Squeeze:
                Named(d, "Squeeze", AbilityTag.Melee | AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.38f;
                d.activeTime = 0.65f;
                d.targeting.mode = AbilityTargetingMode.Self;
                d.actions.Add(new AreaHitAction
                {
                    shape = HitShape.CircleShape(reach), hitCount = 3, hitInterval = 0.22f,
                    hit = Hit(new DamageEffect { amount = damage / 3f, form = DamageForm.Crush }, new RootEffect { duration = 0.6f }),
                });
                break;
            case CreatureSpecial.Breach:
                Named(d, "Breach", AbilityTag.Area | AbilityTag.GapCloser | AbilityTag.Mobility);
                d.castTime = 0.32f;
                d.activeTime = 0.3f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 3f;
                d.targeting.leadTarget = 0.6f;
                d.targeting.requireLineOfSight = false; // it goes by what it feels through the ground
                d.targeting.aimLock = AbilityAimLock.LockAtCastStart;
                d.ai.preferredMinDistance = 4f;
                d.actions.Add(new MovementAction
                {
                    mode = MovementActionMode.Leap, distance = reach, leapDuration = 0.72f, arcHeight = 0.6f, stopDistance = 0.4f, startVfx = effect, landVfx = effect,
                    landingShape = HitShape.CircleShape(2.4f),
                    landingHit = Hit(new DamageEffect { amount = damage, form = DamageForm.Bite }, new KnockbackEffect { distance = 2.5f, arcHeight = 1f }),
                });
                break;
            case CreatureSpecial.SoulBolt:
                Named(d, effect != null ? effect.name : "Soul Bolt", AbilityTag.Ranged | AbilityTag.Projectile); // a Fire Bolt, if that is what it throws
                d.castTime = 0.68f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 2f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 13f, maxDistance = reach + 4f, radius = 0.3f, homingTurnRate = 70f, homingDelay = 0.1f, explosionRadius = 1.6f, explodeAtEnd = true, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage, element = ElementType.Dark, damageType = DamageType.Magical }, new SlowEffect { slowAmount = 0.25f, duration = 1.5f }),
                });
                break;
            case CreatureSpecial.Spores:
                Named(d, "Spore Burst", AbilityTag.Ranged | AbilityTag.Area | AbilityTag.Debuff); // Ranged: it still fights with its fists
                d.castTime = 0.66f;
                d.activeTime = 0.5f;
                d.targeting.mode = AbilityTargetingMode.Self;
                d.actions.Add(new AreaHitAction
                {
                    shape = HitShape.CircleShape(reach), hitCount = 3, hitInterval = 0.4f, vfx = effect, scaleVfxWithArea = false,
                    hit = Hit(new DamageEffect { amount = damage * 0.15f, element = ElementType.Poison, damageType = DamageType.Magical },
                        new DamageOverTimeEffect { damagePerTick = damage * 0.06f, duration = 3f, element = ElementType.Poison, damageType = DamageType.Magical }, new SlowEffect { slowAmount = 0.3f, duration = 2f }),
                });
                break;
            case CreatureSpecial.SporeBolt:
                Named(d, "Spore Bolt", AbilityTag.Ranged | AbilityTag.Projectile | AbilityTag.Area | AbilityTag.Debuff);
                d.castTime = 0.68f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 3f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 11f, maxDistance = reach + 3f, radius = 0.35f, lob = true, arcHeight = 2f, explosionRadius = 2.4f, explodeAtEnd = true, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage * 0.45f, element = ElementType.Poison, damageType = DamageType.Magical },
                        new DamageOverTimeEffect { damagePerTick = damage * 0.09f, duration = 4f, element = ElementType.Poison, damageType = DamageType.Magical }, new SlowEffect { slowAmount = 0.3f, duration = 2.5f }),
                });
                break;
            case CreatureSpecial.Whirl:
                Named(d, "Whirl", AbilityTag.Melee | AbilityTag.Area);
                d.castTime = 0.42f;
                d.activeTime = 0.6f;
                d.targeting.mode = AbilityTargetingMode.Self;
                d.actions.Add(new AreaHitAction
                {
                    shape = HitShape.CircleShape(reach + 0.3f), hitCount = 2, hitInterval = 0.26f,
                    hit = Hit(new DamageEffect { amount = damage * 0.5f, form = DamageForm.Slash }, new KnockbackEffect { distance = 1.2f, arcHeight = 0.2f }),
                });
                break;
            case CreatureSpecial.Slam:
                Named(d, "Slam", AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.70f;
                d.activeTime = 0.5f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach, angle = 120f, height = 3f, baseOffset = -1f }, vfx = effect, scaleVfxWithArea = false,
                    hit = Hit(new DamageEffect { amount = damage, form = DamageForm.Crush }, new KnockbackEffect { distance = 2.5f, arcHeight = 0.7f }, new StunEffect { duration = 0.6f }),
                });
                break;
            case CreatureSpecial.ShieldBash:
                Named(d, "Shield Bash", AbilityTag.Melee | AbilityTag.Control);
                d.castTime = 0.36f;
                d.activeTime = 0.3f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach + 0.4f, angle = 80f, height = 3f, baseOffset = -1f }, vfx = effect,
                    hit = Hit(new DamageEffect { amount = damage, form = DamageForm.Blunt }, new KnockbackEffect { distance = 3f, arcHeight = 0.4f }, new StunEffect { duration = 1f }),
                });
                break;
            case CreatureSpecial.Lunge:
                Named(d, "Lunge", AbilityTag.GapCloser | AbilityTag.Mobility);
                d.castTime = 0.3f;
                d.activeTime = 0.35f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 2.4f;
                d.ai.preferredMinDistance = 2.6f;
                // In until the weapon is in reach, and the point goes in where the rush ends.
                d.actions.Add(new MovementAction
                {
                    mode = MovementActionMode.DashToTarget, distance = reach, speed = 15f, stopDistance = 1f,
                    landingShape = new HitShape { type = HitShapeType.Cone, radius = 2.9f, angle = 50f, height = 3f, baseOffset = -1f },
                    landingHit = new HitSettings(TargetFilter.Enemies, new DamageEffect { amount = damage, form = DamageForm.Pierce }) { maxTargets = 2 },
                });
                break;
            case CreatureSpecial.TailSweep:
                Named(d, "Tail Sweep", AbilityTag.Melee | AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.42f;
                d.activeTime = 0.4f;
                d.targeting.mode = AbilityTargetingMode.Self;
                d.actions.Add(new AreaHitAction
                {
                    shape = HitShape.CircleShape(reach + 0.3f),
                    hit = Hit(new DamageEffect { amount = damage, form = DamageForm.Blunt }, new KnockbackEffect { distance = 2f, arcHeight = 0.5f }, new StunEffect { duration = 0.4f }),
                });
                break;
            case CreatureSpecial.SoulScream:
                Named(d, "Soul Scream", AbilityTag.Ranged | AbilityTag.Area | AbilityTag.Debuff);
                d.castTime = 0.66f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.actions.Add(new BeamAction { length = reach * 0.7f, width = 2f, duration = 0.8f, tickInterval = 0.4f, turnRate = 25f, beamPrefab = effect, hit = Hit() });
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach, angle = 40f, height = 5f, baseOffset = -2f }, hitCount = 4, hitInterval = 0.2f, followCaster = true,
                    hit = Hit(new DamageEffect { amount = damage / 4f, variance = 0f, element = ElementType.Dark, damageType = DamageType.Magical }, new SlowEffect { slowAmount = 0.5f, duration = 2.5f }),
                });
                break;
            case CreatureSpecial.Throw:
                Named(d, "Throw", AbilityTag.Ranged | AbilityTag.Projectile);
                d.castTime = 0.52f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 3.5f;
                d.targeting.leadTarget = 0.35f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 19f, maxDistance = reach + 4f, radius = 0.12f, gravity = 3f, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage, form = DamageForm.Pierce }),
                });
                break;
            case CreatureSpecial.Pounce:
                Named(d, "Pounce", AbilityTag.Area | AbilityTag.GapCloser | AbilityTag.Mobility);
                d.castTime = 0.46f;
                d.activeTime = 0.25f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 3f;
                d.targeting.leadTarget = 0.4f;
                d.targeting.aimLock = AbilityAimLock.LockAtCastStart;
                d.ai.preferredMinDistance = 3.5f;
                d.actions.Add(new MovementAction
                {
                    mode = MovementActionMode.Leap, distance = reach, leapDuration = 0.36f, arcHeight = 1f, stopDistance = 0.5f, landVfx = effect,
                    landingShape = HitShape.CircleShape(1.8f),
                    landingHit = Hit(new DamageEffect { amount = damage, form = DamageForm.Claw }, new KnockbackEffect { distance = 1.2f, arcHeight = 0.2f }, new StunEffect { duration = 0.5f }),
                });
                break;
            case CreatureSpecial.DeathRoll:
                Named(d, "Death Roll", AbilityTag.Melee | AbilityTag.Control);
                d.castTime = 0.48f;
                d.activeTime = 1.0f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.leadTarget = 0.2f;
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach + 0.6f, angle = 50f, height = 3f, baseOffset = -1f }, hitCount = 4, hitInterval = 0.24f, vfx = effect,
                    hit = new HitSettings(TargetFilter.Enemies, new DamageEffect { amount = damage / 4f, form = DamageForm.Bite }, new RootEffect { duration = 0.45f }) { maxTargets = 1 },
                });
                break;
            case CreatureSpecial.Screech:
                Named(d, "Screech", AbilityTag.Ranged | AbilityTag.Area | AbilityTag.Debuff);
                d.castTime = 0.34f;
                d.activeTime = 0.5f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach, angle = 70f, height = 5f, baseOffset = -2f }, hitCount = 2, hitInterval = 0.24f, vfx = effect,
                    hit = Hit(new DamageEffect { amount = damage * 0.5f, element = ElementType.Wind, damageType = DamageType.Magical }, new SlowEffect { slowAmount = 0.35f, duration = 2f }, new SilenceEffect { duration = 1.2f }),
                });
                break;
            case CreatureSpecial.TongueLash:
                Named(d, "Tongue Lash", AbilityTag.Ranged | AbilityTag.Control);
                d.castTime = 0.38f;
                d.activeTime = 0.3f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 2f;
                d.targeting.leadTarget = 0.2f;
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach + 0.5f, angle = 24f, height = 3f, baseOffset = -1f }, vfx = impact,
                    hit = new HitSettings(TargetFilter.Enemies, new DamageEffect { amount = damage, form = DamageForm.Blunt }, new PullEffect { maxDistance = reach, stopDistance = 1.2f, duration = 0.32f }) { maxTargets = 1 },
                });
                break;
            case CreatureSpecial.BellySlide:
                Named(d, "Belly Slide", AbilityTag.GapCloser | AbilityTag.Mobility);
                d.castTime = 0.42f;
                d.activeTime = 0.35f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.targeting.minRange = 3f;
                d.targeting.leadTarget = 0.3f;
                d.ai.preferredMinDistance = 4f;
                d.actions.Add(new MovementAction
                {
                    mode = MovementActionMode.Charge, distance = reach, speed = 14f, pathWidth = 1.7f, startVfx = effect,
                    pathHit = Hit(new DamageEffect { amount = damage, form = DamageForm.Blunt }, new KnockbackEffect { distance = 1.5f, arcHeight = 0.6f }, new StunEffect { duration = 0.5f }),
                });
                break;
            case CreatureSpecial.Roots:
                Named(d, "Grasping Roots", AbilityTag.Ranged | AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.72f;
                d.activeTime = 0.5f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 2.5f;
                d.targeting.leadTarget = 0.25f;
                d.targeting.aimLock = AbilityAimLock.LockAtCastStart; // they come up where you stood: step aside
                d.targeting.requireLineOfSight = false;
                d.actions.Add(new AreaHitAction
                {
                    shape = HitShape.CircleShape(1.9f), anchor = ActionAnchor.AimPoint, followCaster = false, vfx = effect, scaleVfxWithArea = false,
                    hit = Hit(new DamageEffect { amount = damage, form = DamageForm.Pierce, element = ElementType.Earth }, new RootEffect { duration = 2f }),
                });
                break;
            case CreatureSpecial.FirePot:
                Named(d, "Fire Pot", AbilityTag.Ranged | AbilityTag.Projectile | AbilityTag.Area);
                d.castTime = 0.52f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 3.5f;
                d.targeting.leadTarget = 0.3f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 12f, maxDistance = reach + 3f, radius = 0.2f, lob = true, arcHeight = 1.8f, explosionRadius = 1.9f, explodeAtEnd = true, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage * 0.6f, element = ElementType.Fire, damageType = DamageType.Magical }, Burning(damage * 0.13f, 3f)),
                });
                break;
            case CreatureSpecial.WarCry:
                Named(d, "War Cry", AbilityTag.Buff | AbilityTag.Area);
                d.castTime = 0.5f;
                d.activeTime = 0.8f;
                d.targeting.mode = AbilityTargetingMode.Self;
                d.presentation.noiseRadius = 40f;
                d.ai.opener = true;
                d.actions.Add(new AreaHitAction
                {
                    shape = HitShape.CircleShape(reach), vfx = effect, scaleVfxWithArea = false,
                    hit = new HitSettings(TargetFilter.All, new RallyEffect(), new SlowEffect { slowAmount = 0.25f, duration = 1.5f, onlyAffects = TargetFilter.Enemies }),
                });
                break;
            case CreatureSpecial.BoulderThrow:
                Named(d, "Boulder", AbilityTag.Ranged | AbilityTag.Projectile | AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.9f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 5f;
                d.targeting.leadTarget = 0.4f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 15f, maxDistance = reach + 4f, radius = 0.45f, lob = true, arcHeight = 2.4f, explosionRadius = 2.1f, explodeAtEnd = true, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage, form = DamageForm.Crush }, new KnockbackEffect { distance = 2.2f, arcHeight = 0.5f, direction = DisplacementDirection.AwayFromOrigin }, new StunEffect { duration = 0.5f }),
                });
                break;
            case CreatureSpecial.FrostBreath:
                Breath(d, "Frost Breath", ElementType.Ice, damage, reach, 0.7f, effect, new SlowEffect { slowAmount = 0.45f, duration = 3f });
                break;
            case CreatureSpecial.VenomBreath:
                Breath(d, "Venom Breath", ElementType.Poison, damage * 0.7f, reach, 0.7f, effect,
                    new DamageOverTimeEffect { damagePerTick = damage * 0.05f, duration = 5f, element = ElementType.Poison, damageType = DamageType.Magical });
                break;
            case CreatureSpecial.SandBreath:
                Breath(d, "Sandblast", ElementType.Earth, damage, reach, 0.7f, effect, new SlowEffect { slowAmount = 0.35f, duration = 2f });
                break;
            case CreatureSpecial.FireSlam:
                Named(d, "Fire Slam", AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.70f;
                d.activeTime = 0.5f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach, angle = 130f, height = 3f, baseOffset = -1f }, vfx = effect, scaleVfxWithArea = false,
                    hit = Hit(new DamageEffect { amount = damage * 0.6f, form = DamageForm.Crush }, new DamageEffect { amount = damage * 0.3f, element = ElementType.Fire, damageType = DamageType.Magical },
                        Burning(damage * 0.05f, 4f), new KnockbackEffect { distance = 2.5f, arcHeight = 0.7f }),
                });
                break;
            case CreatureSpecial.VenomStab:
                Named(d, "Poisoned Blade", AbilityTag.GapCloser | AbilityTag.Mobility | AbilityTag.Debuff);
                d.castTime = 0.3f;
                d.activeTime = 0.35f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 2.2f;
                d.ai.preferredMinDistance = 2.4f;
                d.actions.Add(new MovementAction
                {
                    mode = MovementActionMode.DashToTarget, distance = reach, speed = 15f, stopDistance = 0.9f,
                    landingShape = new HitShape { type = HitShapeType.Cone, radius = 2.4f, angle = 55f, height = 3f, baseOffset = -1f },
                    landingHit = new HitSettings(TargetFilter.Enemies, new DamageEffect { amount = damage * 0.5f, form = DamageForm.Pierce },
                        new DamageOverTimeEffect { damagePerTick = damage * 0.1f, duration = 5f, element = ElementType.Poison, damageType = DamageType.Magical }) { maxTargets = 1 },
                });
                break;
            case CreatureSpecial.WaterBolt:
                Named(d, "Water Bolt", AbilityTag.Ranged | AbilityTag.Projectile | AbilityTag.Control);
                d.castTime = 0.68f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 2.5f;
                d.targeting.leadTarget = 0.25f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 15f, maxDistance = reach + 3f, radius = 0.35f, gravity = 2f, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage, element = ElementType.Water, damageType = DamageType.Magical }, new KnockbackEffect { distance = 2f, arcHeight = 0.3f, direction = DisplacementDirection.AlongAim },
                        new SlowEffect { slowAmount = 0.25f, duration = 1.5f }),
                });
                break;
            case CreatureSpecial.BloodDrain:
                Named(d, "Blood Drain", AbilityTag.GapCloser | AbilityTag.Mobility | AbilityTag.Control);
                d.castTime = 0.3f;
                d.activeTime = 1.0f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 1.2f;
                d.actions.Add(new MovementAction
                {
                    mode = MovementActionMode.DashToTarget, distance = reach, speed = 18f, stopDistance = 0.7f, startVfx = effect,
                    landingShape = new HitShape { type = HitShapeType.Cone, radius = 2f, angle = 70f, height = 3f, baseOffset = -1f },
                    landingHit = new HitSettings(TargetFilter.Enemies, new DamageEffect { amount = damage * 0.4f, form = DamageForm.Bite }, new RootEffect { duration = 0.9f },
                        new LeechEffect { duration = 1.2f, damagePerSecond = damage * 0.5f, healPercent = 120f, maxDistance = 5f }) { maxTargets = 1 },
                });
                break;
            case CreatureSpecial.Summon:
                Named(d, "Call", AbilityTag.Summon);
                d.castTime = 0.6f;
                d.activeTime = 0.4f;
                d.targeting.mode = AbilityTargetingMode.Self;
                d.presentation.noiseRadius = 30f;
                d.ai.opener = true;
                d.actions.Add(new SummonAction { prefab = summons, count = Mathf.Max(1, Mathf.RoundToInt(damage)), radius = reach, lifetime = 45f, maxAlive = Mathf.Max(1, Mathf.RoundToInt(damage)) + 1, spawnVfx = effect });
                break;
            case CreatureSpecial.PetrifyingGaze:
                Named(d, "Petrifying Gaze", AbilityTag.Ranged | AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.66f;
                d.activeTime = 0.5f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach, angle = 36f, height = 6f, baseOffset = -3f }, vfx = effect, scaleVfxWithArea = false,
                    hit = Hit(new DamageEffect { amount = damage, element = ElementType.Earth, damageType = DamageType.Magical }, new StunEffect { duration = 1.2f }, new SlowEffect { slowAmount = 0.5f, duration = 3.5f }),
                });
                break;
            case CreatureSpecial.SpikeSurge:
                Named(d, "Spikes", AbilityTag.Ranged | AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.70f;
                d.activeTime = 0.5f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.targeting.minRange = 2.5f;
                d.targeting.aimLock = AbilityAimLock.LockAtCastStart;
                d.actions.Add(new GroundSurgeAction
                {
                    pattern = SurgePattern.Line, distance = reach, speed = 13f, step = 1.5f, eruptionRadius = 1.15f, height = 2.5f, eruptionVfx = effect,
                    hit = Hit(new DamageEffect { amount = damage, form = DamageForm.Pierce }, new KnockbackEffect { direction = DisplacementDirection.Up, distance = 0.6f, arcHeight = 0.9f }, new SlowEffect { slowAmount = 0.3f, duration = 2f }),
                });
                break;
            case CreatureSpecial.Volley:
                Named(d, "Volley", AbilityTag.Ranged | AbilityTag.Projectile);
                d.castTime = 0.45f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 2.5f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 19f, maxDistance = reach + 2f, radius = 0.12f, count = 7, pattern = ProjectilePattern.Spread, spreadAngle = 42f, gravity = 1.5f, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage * 0.4f, form = DamageForm.Pierce }),
                });
                break;
            case CreatureSpecial.ShadowStep:
                Named(d, "Shadow Step", AbilityTag.GapCloser | AbilityTag.Mobility);
                d.castTime = 0.34f;
                d.activeTime = 0.4f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 3f;
                d.ai.preferredMinDistance = 3.5f;
                d.actions.Add(new MovementAction
                {
                    mode = MovementActionMode.Blink, distance = reach, startVfx = effect, landVfx = effect,
                    landingShape = HitShape.CircleShape(2.3f),
                    landingHit = Hit(new DamageEffect { amount = damage, element = ElementType.Dark, damageType = DamageType.Magical }, new SlowEffect { slowAmount = 0.4f, duration = 1.5f }),
                });
                break;
            case CreatureSpecial.EyeBeam:
                Named(d, "Eye Beam", AbilityTag.Ranged | AbilityTag.Area);
                d.castTime = 0.7f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.targeting.minRange = 2f;
                d.actions.Add(new BeamAction { length = reach, width = 0.8f, duration = 1.2f, tickInterval = 0.2f, turnRate = 32f, beamPrefab = effect, endVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage / 6f, variance = 0f, element = ElementType.Dark, damageType = DamageType.Magical }) });
                break;
            case CreatureSpecial.MindBlast:
                Named(d, "Mind Blast", AbilityTag.Ranged | AbilityTag.Area | AbilityTag.Control | AbilityTag.Debuff);
                d.castTime = 0.7f;
                d.activeTime = 0.3f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.requireLineOfSight = false;
                d.targeting.aimLock = AbilityAimLock.LockAtCastStart;
                d.actions.Add(new AreaHitAction
                {
                    shape = HitShape.CircleShape(2.3f), anchor = ActionAnchor.AimPoint, followCaster = false, vfx = effect, scaleVfxWithArea = false,
                    hit = Hit(new DamageEffect { amount = damage, element = ElementType.Dark, damageType = DamageType.Magical }, new SilenceEffect { duration = 1.6f }, new SlowEffect { slowAmount = 0.4f, duration = 2f }),
                });
                break;
            case CreatureSpecial.StoneSkin:
                Named(d, "Stone Skin", AbilityTag.Support | AbilityTag.Defensive);
                d.castTime = 0.4f;
                d.activeTime = 1.0f;
                d.targeting.mode = AbilityTargetingMode.Self;
                d.ai.useBelowOwnHealth = 0.6f;
                d.actions.Add(new AreaHitAction
                {
                    shape = HitShape.CircleShape(Mathf.Max(0.5f, reach)), vfx = effect, scaleVfxWithArea = false,
                    hit = new HitSettings(TargetFilter.Self, new InvulnerabilityEffect { duration = 2.5f }, new HealEffect { amount = damage, duration = 4f }),
                });
                break;
            case CreatureSpecial.Bites:
                Named(d, "Many Bites", AbilityTag.Melee);
                d.castTime = 0.4f;
                d.activeTime = 0.8f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.actions.Add(new AreaHitAction
                {
                    shape = new HitShape { type = HitShapeType.Cone, radius = reach + 0.5f, angle = 75f, height = 4f, baseOffset = -2f }, hitCount = 3, hitInterval = 0.24f, vfx = effect,
                    hit = Hit(new DamageEffect { amount = damage / 3f, form = DamageForm.Bite }),
                });
                break;
            case CreatureSpecial.FlameCharge:
                Named(d, "Flame Charge", AbilityTag.GapCloser | AbilityTag.Mobility);
                d.castTime = 0.7f;
                d.activeTime = 0.45f;
                d.targeting.mode = AbilityTargetingMode.Direction;
                d.targeting.minRange = 3f;
                d.targeting.leadTarget = 0.3f;
                d.ai.preferredMinDistance = 4f;
                d.actions.Add(new MovementAction
                {
                    mode = MovementActionMode.Charge, distance = reach, speed = Mathf.Max(12f, run * 2f), pathWidth = 1.8f, startVfx = effect, landVfx = impact,
                    pathHit = Hit(new DamageEffect { amount = damage * 0.6f, form = DamageForm.Blunt }, new DamageEffect { amount = damage * 0.25f, element = ElementType.Fire, damageType = DamageType.Magical },
                        Burning(damage * 0.06f, 4f), new KnockbackEffect { distance = 2.5f, arcHeight = 0.6f, direction = DisplacementDirection.AwayFromOrigin }),
                });
                break;
            case CreatureSpecial.Engulf:
                Named(d, "Engulf", AbilityTag.GapCloser | AbilityTag.Mobility | AbilityTag.Control);
                d.castTime = 0.46f;
                d.activeTime = 0.6f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 1.5f;
                d.targeting.aimLock = AbilityAimLock.LockAtCastStart;
                d.actions.Add(new MovementAction
                {
                    mode = MovementActionMode.Leap, distance = reach, leapDuration = 0.4f, arcHeight = 0.9f, stopDistance = 0.3f, landVfx = effect,
                    landingShape = HitShape.CircleShape(1.7f),
                    landingHit = new HitSettings(TargetFilter.Enemies, new DamageEffect { amount = damage * 0.3f, form = DamageForm.Blunt }, new RootEffect { duration = 1.4f },
                        new DamageOverTimeEffect { damagePerTick = damage * 0.14f, duration = 5f, element = ElementType.Poison, damageType = DamageType.Magical }) { maxTargets = 2 },
                });
                break;
            case CreatureSpecial.Quake:
                Named(d, "Quake", AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.78f;
                d.activeTime = 0.5f;
                d.targeting.mode = AbilityTargetingMode.Self;
                d.presentation.noiseRadius = 50f;
                d.actions.Add(new GroundSurgeAction
                {
                    pattern = SurgePattern.Ring, distance = reach, speed = 9f, step = 1.6f, eruptionRadius = 1.3f, height = 1.6f, eruptionVfx = effect,
                    hit = Hit(new DamageEffect { amount = damage, form = DamageForm.Crush, element = ElementType.Earth }, new KnockbackEffect { direction = DisplacementDirection.Up, distance = 0.8f, arcHeight = 1.1f }, new SlowEffect { slowAmount = 0.35f, duration = 2f }),
                });
                break;
            case CreatureSpecial.Lightning:
                Named(d, "Lightning", AbilityTag.Ranged | AbilityTag.Area | AbilityTag.Control);
                d.castTime = 0.72f;
                d.activeTime = 0.4f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.aimLock = AbilityAimLock.LockAtCastStart; // it strikes where you stood
                d.targeting.requireLineOfSight = false;
                d.actions.Add(new AreaHitAction
                {
                    shape = HitShape.CircleShape(2.1f), anchor = ActionAnchor.AimPoint, followCaster = false, vfx = effect, scaleVfxWithArea = false,
                    hit = Hit(new DamageEffect { amount = damage, element = ElementType.Lightning, damageType = DamageType.Magical }, new StunEffect { duration = 0.5f }),
                });
                break;
            case CreatureSpecial.SwordWave:
                Named(d, effect != null ? effect.name : "Flying Cut", AbilityTag.Ranged | AbilityTag.Projectile);
                d.castTime = 0.42f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 2.5f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 17f, maxDistance = reach + 2f, radius = 0.7f, pierce = 4, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage, form = DamageForm.Slash, element = ElementType.Dark }),
                });
                break;
            case CreatureSpecial.Shoot:
                Named(d, "Arrow", AbilityTag.Ranged | AbilityTag.Projectile);
                d.castTime = 0.75f;
                d.targeting.mode = AbilityTargetingMode.Unit;
                d.targeting.minRange = 2.5f;
                d.targeting.leadTarget = 0.3f;
                d.actions.Add(new ProjectileAction
                {
                    prefab = effect, speed = 30f, maxDistance = reach + 4f, radius = 0.1f, gravity = 2f, impactVfx = impact,
                    hit = Hit(new DamageEffect { amount = damage, form = DamageForm.Pierce }),
                });
                break;
            default:
                Named(d, "Nothing", AbilityTag.None);
                break;
        }
        if (d.targeting.minRange >= d.targeting.range)
            d.targeting.minRange = d.targeting.range * 0.5f; // a short reach set by hand still leaves room to use it
        return d;
    }

    private static DamageOverTimeEffect Burning(float perTick, float seconds) =>
        new DamageOverTimeEffect { damagePerTick = perTick, duration = seconds, element = ElementType.Fire, damageType = DamageType.Magical };

    /// <summary>
    /// A breath. What is seen comes from the mouth and follows its target; what hurts is a cone in front of the body: a beam is
    /// measured from the middle of the body, and the mouth can be far ahead of it.
    /// </summary>
    private static void Breath(AbilityDefinition d, string name, ElementType element, float damage, float reach, float wait, GameObject effect, AbilityEffect also)
    {
        Named(d, name, AbilityTag.Ranged | AbilityTag.Area);
        d.castTime = wait;
        d.targeting.mode = AbilityTargetingMode.Direction;
        d.actions.Add(new BeamAction { length = reach * 0.72f, width = 2.2f, duration = 1.1f, tickInterval = 0.55f, turnRate = 30f, beamPrefab = effect, hit = Hit() });
        d.actions.Add(new AreaHitAction
        {
            shape = new HitShape { type = HitShapeType.Cone, radius = reach, angle = 36f, height = 6f, baseOffset = -3f }, hitCount = 5, hitInterval = 0.22f, followCaster = true,
            hit = Hit(new DamageEffect { amount = damage / 5f, variance = 0f, element = element, damageType = DamageType.Magical }, also),
        });
    }

    /// <summary>The same attack made of something else: whatever in it had an element has this one now (None changes nothing).</summary>
    public static AbilityDefinition MadeOf(ElementType element, AbilityDefinition d)
    {
        if (element == ElementType.None || d == null)
            return d;
        foreach (CastAction action in d.actions)
            switch (action)
            {
                case ProjectileAction a: Turn(a.hit, element); break;
                case AreaHitAction a: Turn(a.hit, element); break;
                case BeamAction a: Turn(a.hit, element); break;
                case GroundSurgeAction a: Turn(a.hit, element); break;
                case MovementAction a: Turn(a.pathHit, element); Turn(a.landingHit, element); break;
            }
        return d;
    }

    private static void Turn(HitSettings hit, ElementType element)
    {
        if (hit == null)
            return;
        foreach (AbilityEffect effect in hit.effects)
        {
            if (effect is DamageEffect blow && blow.element != ElementType.None)
                blow.element = element;
            else if (effect is DamageOverTimeEffect slow && slow.element != ElementType.None)
                slow.element = element;
        }
    }

    private static void Named(AbilityDefinition d, string name, AbilityTag tags)
    {
        d.name = name;
        d.SetDisplayName(name);
        d.tags = tags;
    }
}
