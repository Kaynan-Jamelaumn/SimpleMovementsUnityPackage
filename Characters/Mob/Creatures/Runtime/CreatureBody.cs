using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gives a creature the body it has instead of a human's: the injury system tracks one part for every region of its harvest
/// anatomy (a wing, a pincer, the left hind leg, the shell), under the names its hitboxes use. So a hit on the left wing breaks
/// the left wing, a leg can be cut off while the others walk on, and what was cut off is missing from the carcass.
/// <list type="bullet">
/// <item><b>Rules</b> - kinds of injuries, bleeding, healing, chances - stay those of the project's Injury Settings. Only the
/// parts are its own.</item>
/// <item><b>On or off</b>: with the injury system on it is injured even when Injury Settings ▸ Mobs is off (that switch spares
/// the other mobs the cost). Turn <see cref="alwaysInjured"/> off to follow the switch.</item>
/// <item><b>Losing a wing</b> brings a flyer down; losing legs slows it. What walks on two legs falls when it loses one, and
/// comes on crawling. Losing an arm loses what it held.</item>
/// </list>
/// </summary>
[DefaultExecutionOrder(-10)] // after Harvestable Creature has found the anatomy
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Mobs/Creature Body")]
public class CreatureBody : MonoBehaviour, IDamageDealtModifier
{
    /// <summary>A part that can be cut off, and what goes with it.</summary>
    [Serializable]
    public class Limb
    {
        [Tooltip("The body part, by the name its hitboxes use (LeftHindleg, Tail, RightWing).")]
        public string part = "";
        [Tooltip("Bones that vanish with it (everything they carry goes too).")]
        public List<string> bones = new List<string>();
        [Tooltip("What falls to the ground. Empty = the injury system's plain limb.")]
        public Mesh model;
    }

    [Tooltip("Injured whenever the injury system is on, even with Injury Settings ▸ Mobs off. Off = like every other mob.")]
    [SerializeField] private bool alwaysInjured = true;
    [Tooltip("The share of its health a leg, a wing or a tail takes before it is useless. The trunk takes about twice as much.")]
    [SerializeField, Range(0.05f, 1f)] private float limbToughness = 0.3f;
    [Tooltip("Parts that can be cut off.")]
    [SerializeField] private List<Limb> limbs = new List<Limb>();

    /// <summary>What the trunk of a creature is called when its own name (Body) already means the Whole Body.</summary>
    public const string Trunk = "Trunk";

    private static readonly Dictionary<string, InjurySettings> bodies = new Dictionary<string, InjurySettings>(StringComparer.Ordinal);
    private static readonly Dictionary<Mesh, GameObject> limbModels = new Dictionary<Mesh, GameObject>();
    private static GameObject limbRoot;

    private HarvestableCreature creature;
    private InjuryController injuries;
    private CombatEntity self;
    private MobMovementStateMachine machine;
    private readonly List<string> lost = new List<string>();
    private bool carcassDirty;
    private int wingsLost;
    private int legsLost;
    private bool lowering;
    private float fellAt, nextStay, nextWalk, slowedBy, loweredBy;
    private SpeedManager speed;
    private Animator animator;
    private float rallied, hurried, ralliedUntil;
    private static readonly string[] Idle = { "Wing", "Fin", "Tail", "Shield", "Ear", "Hood", "Shell", "Shroud" }; // parts no blow comes from
    private static readonly int CrawlingBool = Animator.StringToHash("Crawling");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        bodies.Clear();
        limbModels.Clear();
        limbRoot = null;
    }

    /// <summary>The parts that can be cut off.</summary>
    public IReadOnlyList<Limb> Limbs => limbs;

    /// <summary>Parts it has lost (their names).</summary>
    public IReadOnlyList<string> Lost => lost;

    /// <summary>It walked on two legs and has lost one: it crawls.</summary>
    public bool Crawling { get; private set; }

    /// <summary>A part was cut off (its name).</summary>
    public event Action<string> PartLost;

    /// <summary>A part it had lost is there again (its name).</summary>
    public event Action<string> PartRestored;

    private void Start()
    {
        creature = GetComponent<HarvestableCreature>();
        machine = GetComponent<MobMovementStateMachine>();
        speed = GetComponent<SpeedManager>();
        self = CombatEntity.Resolve(gameObject);
        if (self != null)
            self.AddDamageDealtModifier(this);
        InjurySettings rules = InjurySettings.Instance;
        HarvestAnatomyData anatomy = creature != null ? creature.Anatomy : null;
        if (anatomy == null)
            anatomy = HarvestableCreature.FindFor(CombatEntity.Resolve(gameObject));
        injuries = GetComponent<InjuryController>();
        if (!rules.enabled || anatomy == null || (injuries == null && !alwaysInjured))
            return;
        if (injuries == null)
            injuries = gameObject.AddComponent<InjuryController>();
        HealthManager health = GetComponent<HealthManager>();
        injuries.UseSettings(BodyFor(anatomy, rules, health != null ? health.MaxValue : 100f));
        injuries.LimbLost += OnLimbLost;
    }

    private void OnDestroy()
    {
        if (injuries != null)
            injuries.LimbLost -= OnLimbLost;
        if (self != null)
            self.RemoveDamageDealtModifier(this);
    }

    // ------------------------------------------------------------------ the body
    /// <summary>The project's injury rules with this creature's parts (shared by all of its kind).</summary>
    private InjurySettings BodyFor(HarvestAnatomyData anatomy, InjurySettings rules, float health)
    {
        string key = $"{anatomy.id}|{rules.Version}|{Mathf.RoundToInt(health)}|{limbToughness:0.00}|{limbs.Count}";
        if (bodies.TryGetValue(key, out InjurySettings body) && body != null)
            return body;
        body = Instantiate(rules);
        body.name = $"{anatomy.Name}'s body";
        body.hideFlags = HideFlags.DontSave;
        // The kinds of injuries are the project's own, not copies: a change while playing counts here too.
        body.injuryTypes = rules.injuryTypes;
        body.severityLevels = rules.severityLevels;
        body.bodyParts = Parts(anatomy, rules, health, limbToughness, limbs, Carried());
        InjuryBodyPart whole = rules.FindWholeBody();
        if (whole != null)
            body.bodyParts.Add(whole);
        int plain = anatomy.DefaultRegionIndex;
        body.defaultPart = plain >= 0 ? HarvestBodyParts.PartName(anatomy.regions[plain]) : body.bodyParts.Count > 0 ? body.bodyParts[0].id : "";
        // Hopping on one leg and crawling are for two legs: here every hurt or missing leg slows it by its share.
        body.locomotion = new LocomotionRules { enabled = false };
        body.InvalidateLookups();
        bodies[key] = body;
        return body;
    }

    /// <summary>Parts that hang on a limb with all they have - a shield, the sting of a tail, a head carried by its hair - and go with it (part, limb).</summary>
    private Dictionary<string, string> Carried()
    {
        var holders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var onTheBody = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var bones = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Limb limb in limbs)
            if (limb != null)
                foreach (string bone in limb.bones) bones[bone] = limb.part;
        foreach (BodyPartHitbox box in GetComponentsInChildren<BodyPartHitbox>(true))
        {
            string holder = null;
            for (Transform t = box.transform; t != null && t != transform && holder == null; t = t.parent)
                if (bones.TryGetValue(t.name, out string limb) && !string.Equals(limb, box.part, StringComparison.OrdinalIgnoreCase)) holder = limb;
            if (holder == null) onTheBody.Add(box.part);
            else holders[box.part] = holder;
        }
        foreach (string part in onTheBody) holders.Remove(part);
        return holders;
    }

    /// <summary>A tracked part for every region of <paramref name="anatomy"/>, scaled to a creature with <paramref name="health"/> health.</summary>
    public static List<InjuryBodyPart> Parts(HarvestAnatomyData anatomy, InjurySettings rules, float health, float limbToughness, IReadOnlyList<Limb> limbs,
        IReadOnlyDictionary<string, string> carried = null)
    {
        var parts = new List<InjuryBodyPart>();
        if (anatomy == null || anatomy.regions == null)
            return parts;
        float perDamage = rules != null ? Mathf.Max(0.01f, rules.conditionPerDamage) : 1f;
        InjuryBodyPart whole = rules != null ? rules.FindWholeBody() : null;
        foreach (HarvestRegion r in anatomy.regions)
        {
            if (r == null) continue;
            string hit = HarvestBodyParts.PartName(r);
            // A snake's trunk is called Body, and so is the part illnesses are kept on: here the trunk goes by another name.
            bool taken = whole != null && whole.Matches(hit);
            string id = taken ? Trunk : hit;
            BodyPartKind kind = KindOf(r);
            Limb limb = null;
            if (limbs != null)
                for (int i = 0; i < limbs.Count && limb == null; i++)
                    if (limbs[i] != null && string.Equals(limbs[i].part, id, StringComparison.OrdinalIgnoreCase)) limb = limbs[i];
            bool trunk = kind == BodyPartKind.Torso;
            float share = limbToughness * (trunk ? 2.2f : kind == BodyPartKind.Head || kind == BodyPartKind.Neck ? 1.5f : 1f);
            var part = new InjuryBodyPart
            {
                id = id,
                displayName = taken ? Trunk : r.Name,
                kind = kind,
                side = r.side == BodySide.Left ? BodyPartSide.Left : r.side == BodySide.Right ? BodyPartSide.Right : BodyPartSide.Center,
                maxCondition = 100f,
                hitParts = new List<string> { hit },
                heightRange = r.height,
                conditionDamageMultiplier = 100f / Mathf.Max(1f, health * share * perDamage),
                conditionRegenPerSecond = 0.15f,
                impaired = Hurt(r, kind, false),
                lost = Hurt(r, kind, true),
                limbLoss = new LimbLossRules(),
            };
            if (carried != null && carried.TryGetValue(id, out string holder))
                part.attachedTo = holder;
            if (r.bodyParts != null)
                foreach (string name in r.bodyParts)
                    if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name, id, StringComparison.OrdinalIgnoreCase) && (whole == null || !whole.Matches(name)))
                        part.aliases.Add(name);
            if (limb != null && limb.bones != null && limb.bones.Count > 0)
            {
                part.bones = new List<string>(limb.bones);
                part.limbLoss.canBeLost = true;
                part.limbLoss.chance = 0.6f;
                if (Application.isPlaying)
                    part.limbLoss.severedPrefab = LimbModel(limb.model, $"Severed {r.Name}");
            }
            parts.Add(part);
        }
        return parts;
    }

    /// <summary>What kind of part a region is, by its id.</summary>
    public static BodyPartKind KindOf(HarvestRegion r)
    {
        string id = r != null && r.id != null ? r.id.ToLowerInvariant() : "";
        if (id.StartsWith("head", StringComparison.Ordinal)) return BodyPartKind.Head;
        if (id.StartsWith("neck", StringComparison.Ordinal)) return BodyPartKind.Neck;
        if (id.Contains("leg")) return BodyPartKind.Leg;
        if (id.StartsWith("arm", StringComparison.Ordinal)) return BodyPartKind.Arm;
        foreach (string other in new[] { "wing", "tail", "fin", "horn", "antler", "hood", "pincer", "sting", "ear", "shield", "trunk", "tongue", "rider", "shroud", "scythe", "vine", "leaf", "tentacle", "stalk", "branch", "root" })
            if (id.StartsWith(other, StringComparison.Ordinal)) return BodyPartKind.Other;
        return BodyPartKind.Torso;
    }

    private static StatusConsequence Hurt(HarvestRegion r, BodyPartKind kind, bool lost)
    {
        // Only what it is called on the status icon. What it does to the creature is settled in Pace and Strength, below: the stats
        // a consequence can change (Move Speed, Weapon Damage) are the player's, and no mob ever looks at them.
        string id = r.id.ToLowerInvariant();
        if (kind == BodyPartKind.Leg)
            return new StatusConsequence(lost ? "Missing a leg" : "Limping");
        if (id.StartsWith("wing", StringComparison.Ordinal) || id.StartsWith("fin", StringComparison.Ordinal))
            return new StatusConsequence(lost ? "Missing a " + (id[0] == 'w' ? "wing" : "fin") : r.Name + " hurt");
        if (kind == BodyPartKind.Arm)
            return new StatusConsequence(lost ? "Missing an arm" : r.Name + " hurt");
        if (kind == BodyPartKind.Other)
            return new StatusConsequence(lost ? "Lost: " + r.Name : r.Name + " hurt");
        if (kind == BodyPartKind.Head)
            return new StatusConsequence(lost ? "Lost: " + r.Name : "Dazed");
        return new StatusConsequence("Wounded");
    }

    // ------------------------------------------------------------------ how fast it still is, and how hard it hits
    /// <summary>Its strength: 1 as ever; less with an arm hurt or gone, a broken horn, a blow to the head.</summary>
    public float Strength
    {
        get
        {
            float left = 1f;
            for (int i = 0; injuries != null && i < injuries.Parts.Count; i++)
            {
                InjuryPartState part = injuries.Parts[i];
                if (part != null && part.Def != null)
                    left *= 1f - WithoutIt(part.Def) * (part.Lost ? 1f : 0.5f * Mathf.Clamp01(part.Impairment));
            }
            return Mathf.Max(0.2f, left);
        }
    }

    /// <summary>
    /// How fast it still is (1 = as ever). Four legs: each lost one costs about a quarter of its speed, spiders lose less. Two
    /// legs: without one it can only crawl. A hurt leg costs up to two thirds of that.
    /// </summary>
    public float Pace
    {
        get
        {
            if (injuries == null)
                return 1f;
            IReadOnlyList<InjuryPartState> parts = injuries.Parts;
            int legs = 0, gone = 0;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] != null && parts[i].Def != null && parts[i].Def.kind == BodyPartKind.Leg) legs++;
            float left = 1f;
            for (int i = 0; i < parts.Count; i++)
            {
                InjuryPartState part = parts[i];
                if (part == null || part.Def == null)
                    continue;
                float hurt = part.Lost ? 1f : Mathf.Clamp01(part.Impairment);
                if (part.Def.kind == BodyPartKind.Leg)
                {
                    float share = legs <= 2 ? (gone > 0 ? 0.2f : 0.68f) : 1f / Mathf.Max(3f, legs + 0.5f);
                    if (part.Lost) gone++;
                    left *= 1f - share * (part.Lost ? 1f : (legs <= 2 ? 0.45f : 0.65f) * hurt);
                }
                else if (part.Def.id.EndsWith("Wing", StringComparison.OrdinalIgnoreCase) || part.Def.id.EndsWith("Fin", StringComparison.OrdinalIgnoreCase))
                    left *= 1f - (part.Lost ? 0.25f : 0.15f * hurt);
                else if (part.Def.kind == BodyPartKind.Torso)
                    left *= 1f - 0.1f * hurt;
            }
            return Mathf.Max(0.1f, left);
        }
    }

    /// <summary>Takes the speed its hurts cost it off the Speed Manager, and gives back what has healed. Slows and hastes stay on top.</summary>
    private void Walk()
    {
        if (Time.time < nextWalk)
            return;
        nextWalk = Time.time + 0.2f;
        if (injuries != null)
            Look();
        if (speed == null || speed.IsReplica)
            return;
        float cost = speed.BaseSpeed * (1f - Pace * (Rallied ? 1f + hurried : 1f));
        if (Mathf.Abs(cost - slowedBy) < 0.01f)
            return;
        speed.ModifySpeed(slowedBy - cost);
        slowedBy = cost;
    }

    /// <summary>The share of its strength that goes with a part.</summary>
    private static float WithoutIt(InjuryBodyPart part)
    {
        switch (part.kind)
        {
            case BodyPartKind.Arm: return part.side == BodyPartSide.Right ? 0.55f : 0.25f; // the right one strikes, the left one holds the shield
            case BodyPartKind.Head: return 0.4f;
            case BodyPartKind.Other:
                foreach (string idle in Idle)
                    if (part.id.EndsWith(idle, StringComparison.OrdinalIgnoreCase)) return 0f;
                return 0.25f;
            default: return 0f;
        }
    }

    float IDamageDealtModifier.ModifyDamageDealt(in DamageInfo info, float amount) => amount * Strength * (Rallied ? 1f + rallied : 1f);

    /// <summary>It has heard a war cry that has not worn off yet.</summary>
    public bool Rallied => Time.time < ralliedUntil;

    /// <summary>A war cry: for so many <paramref name="seconds"/> it hits harder and runs faster (0.25 = by a quarter). Two at once do not add up.</summary>
    public void Rally(float strength, float pace, float seconds)
    {
        rallied = Rallied ? Mathf.Max(rallied, strength) : strength;
        hurried = Rallied ? Mathf.Max(hurried, pace) : pace;
        ralliedUntil = Mathf.Max(ralliedUntil, Time.time + seconds);
        nextWalk = 0f;
    }

    // ------------------------------------------------------------------ limbs
    /// <summary>A template of a cut-off limb (inactive; what is dropped is made from it), in the style creatures are drawn in now.</summary>
    private static GameObject LimbModel(Mesh mesh, string title)
    {
        if (mesh == null)
            return null;
        if (limbModels.TryGetValue(mesh, out GameObject t) && t != null)
            return t;
        if (limbRoot == null)
        {
            limbRoot = new GameObject("[Creature Limb Templates]");
            limbRoot.SetActive(false);
            DontDestroyOnLoad(limbRoot);
        }
        t = new GameObject(title);
        t.transform.SetParent(limbRoot.transform, false);
        t.AddComponent<MeshFilter>().sharedMesh = mesh;
        t.AddComponent<MeshRenderer>().sharedMaterial = CreatureStyles.CurrentMaterial;
        var box = t.AddComponent<BoxCollider>();
        box.center = mesh.bounds.center;
        box.size = Vector3.Max(mesh.bounds.size, Vector3.one * 0.05f);
        box.isTrigger = true; // found and picked up like any item, but no wall: a giant's leg between two fighters stops no blow and no look
        limbModels[mesh] = t;
        return t;
    }

    private void OnLimbLost(InjuryPartState part, SeveredLimbRecord record)
    {
        if (part == null)
            return;
        Note(part.Id);
        foreach (InjuryPartState other in injuries.Parts) // and what it held
            if (other != null && other.Lost) Note(other.Id);
    }

    private void Note(string part)
    {
        if (string.IsNullOrEmpty(part) || lost.Contains(part))
            return;
        lost.Add(part);
        carcassDirty = true;
        if (Is(part, "Wing") && ++wingsLost == 1)
            Ground(true);
        if (part.EndsWith("Head", StringComparison.OrdinalIgnoreCase) && !HasAHead() && TryGetComponent(out MobStatusController status))
            status.Kill(); // the second of two, or the one it carried in its hand
        if (Is(part, "Leg") && ++legsLost == 1 && WalksUpright)
            Fall();
        PartLost?.Invoke(part);
    }

    /// <summary>
    /// What is missing by now - on another player's machine nobody says so, there the part is simply gone - and what has grown
    /// back: magic that restores limbs, a revival. It is there again with all it was good for.
    /// </summary>
    private void Look()
    {
        for (int i = 0; i < injuries.Parts.Count; i++)
            if (injuries.Parts[i] != null && injuries.Parts[i].Lost) Note(injuries.Parts[i].Id);
        for (int i = lost.Count - 1; i >= 0; i--)
        {
            string part = lost[i];
            InjuryPartState state = injuries.GetPart(part);
            if (state == null || state.Lost)
                continue;
            lost.RemoveAt(i);
            if (Is(part, "Wing") && --wingsLost == 0)
                Ground(false);
            if (Is(part, "Leg") && --legsLost == 0 && Crawling)
                Rise();
            PartRestored?.Invoke(part);
        }
    }

    private static bool Is(string part, string kind) => part.IndexOf(kind, StringComparison.OrdinalIgnoreCase) >= 0;

    private void Ground(bool on)
    {
        if (machine != null && machine.Context != null && machine.Context.Motor != null)
            machine.Context.Motor.Grounded = on;
    }

    private bool HasAHead()
    {
        foreach (Limb limb in limbs)
            if (limb != null && limb.part.EndsWith("Head", StringComparison.OrdinalIgnoreCase) && !lost.Contains(limb.part)) return true;
        return false;
    }

    /// <summary>Two legs, and an animator that can crawl.</summary>
    private bool WalksUpright
    {
        get
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (animator == null || animator.runtimeAnimatorController == null) return false;
            foreach (AnimatorControllerParameter p in animator.parameters)
                if (p.nameHash == CrawlingBool) return true;
            return false;
        }
    }

    private void Fall()
    {
        Crawling = lowering = true;
        fellAt = Time.time;
        animator.SetBool(CrawlingBool, true);
    }

    /// <summary>What stood there does not any more: its capsule sinks with it, and with that the height others aim and strike at.</summary>
    private void Lower()
    {
        lowering = false;
        if (self == null || !(self.MainCollider is CapsuleCollider capsule))
            return;
        float low = Mathf.Min(capsule.height, Mathf.Max(capsule.radius * 2f, capsule.height * 0.4f));
        loweredBy = capsule.height - low;
        capsule.center -= Vector3.up * (loweredBy * 0.5f);
        capsule.height = low;
        self.RemeasureBody();
    }

    private void Rise()
    {
        Crawling = lowering = false;
        animator.SetBool(CrawlingBool, false);
        if (loweredBy > 0f && self != null && self.MainCollider is CapsuleCollider capsule)
        {
            capsule.height += loweredBy;
            capsule.center += Vector3.up * (loweredBy * 0.5f);
            self.RemeasureBody();
        }
        loweredBy = 0f;
    }

    private void Update()
    {
        Walk();
        // Whoever crawls does not jump aside: as far as its brain knows, it has only just done so.
        if (!Crawling || Time.time < nextStay || machine == null || machine.Context == null || machine.Context.Brain == null)
            return;
        nextStay = Time.time + Mathf.Max(0.1f, machine.Context.Profile.dodgeCooldown * 0.8f);
        machine.Context.Brain.NotifyDodged();
    }

    private void LateUpdate()
    {
        // After every other answer to the hit: the body Harvestable Creature keeps is made with the first one.
        if (lowering && (creature == null || creature.Condition != null || Time.time > fellAt + 0.5f))
            Lower(); // not before that: the size of its harvest is measured by its height
        if (!carcassDirty || creature == null || creature.Condition == null)
            return;
        carcassDirty = false;
        if (creature.RulesHere)
            foreach (string part in lost)
                Remove(creature.Condition, creature.Anatomy, part);
    }

    /// <summary>Takes a cut-off part out of the body that is harvested: its meat, bones and tendons, its piece of the hide, its claws.</summary>
    public static void Remove(HarvestCondition body, HarvestAnatomyData anatomy, string part)
    {
        if (body == null || anatomy == null)
            return;
        int region = -1;
        for (int i = 0; i < anatomy.regions.Count && region < 0; i++)
            if (anatomy.regions[i] != null && string.Equals(HarvestBodyParts.PartName(anatomy.regions[i]), part, StringComparison.OrdinalIgnoreCase)) region = i;
        if (region < 0 || region >= body.regions.Count)
            return;
        HarvestRegionState state = body.regions[region];
        state.meat = state.bone = state.tendon = state.organs = 0f;
        foreach (HarvestPeltCell cell in body.pelt)
            if (cell != null && cell.region == region) cell.lost = true;
        foreach (HarvestPeltCell cell in state.cover)
            if (cell != null) cell.lost = true;
        foreach (HarvestUnit unit in body.units)
            if (unit != null && unit.region == region) unit.taken = true;
    }

#if UNITY_EDITOR
    /// <summary>For the editor's tools: a limb's model by part.</summary>
    public void SetLimbModel(string part, Mesh model)
    {
        foreach (Limb limb in limbs)
            if (limb != null && string.Equals(limb.part, part, StringComparison.OrdinalIgnoreCase)) limb.model = model;
    }
#endif
}
