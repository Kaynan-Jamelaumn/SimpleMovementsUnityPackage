using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The local player's character vision: characters that the player's character cannot see are not drawn on this
/// machine's screen. A character is seen when a straight line from the character's eyes reaches any of a few points
/// of its body (chest, head, middle, shoulders, knees) with nothing solid in between: walls, rock, closed doors,
/// terrain. Characters never block sight. It works like a fog of war that follows the character's eyes, not the
/// camera, so an enemy round a corner stays hidden even when a third-person camera could see over the wall.
/// <para>Who: enemies (anyone who can fight you here: mobs, players in PvP areas, duel opponents) by default;
/// neutral characters (a faction neutral to yours) too with <see cref="hideNeutral"/>. Never your own character, your
/// party, allies or your own summons. Characters within <see cref="senseRadius"/> are always seen (heard, felt), and one that was seen stays
/// drawn for <see cref="memory"/> seconds so it does not blink out behind a pillar.</para>
/// <para>What it hides: the character's renderers (its body, gear, held weapons, effects that are part of it, its
/// shadow) with <see cref="Renderer.forceRenderingOff"/>, which only stops drawing: colliders, scripts, sounds and
/// animation carry on (its Animators are kept animating as if seen, so animation events and root motion are not
/// affected). Nameplates of hidden players are not shown and hidden characters cannot be targeted. It restores only
/// what it switched off itself.</para>
/// <para>It is presentation only, on this machine: the server and the other players are not affected, and a modified
/// game client could still draw everyone (the server sends every nearby character's position). It does nothing on a
/// dedicated server. Created by itself with these settings when a game starts; put one in a scene that stays loaded
/// (Tools ▸ SimpleMovements ▸ Scene ▸ Create Character Vision) to change them, or set <see cref="AutoCreate"/> to false
/// before the first scene loads to go without it. Lines of sight use Combat Settings ▸ Obstacle Layers, the same rule
/// the mobs' own sight uses.</para>
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Character Vision")]
[DefaultExecutionOrder(9000)] // after movement and camera rigs, so it tests where everyone stands this frame
public sealed class CharacterVision : MonoBehaviour
{
    [Header("Who is hidden when out of sight")]
    [Tooltip("Enemies: anyone who can fight you here (mobs not of your team or of a friendly or neutral faction, players in PvP areas, your duel opponent): the red target ring.")]
    public bool hideEnemies = true;
    [Tooltip("Neutral characters too: neither friend nor foe (creatures of a faction neutral to yours): the grey target ring.")]
    public bool hideNeutral = false;

    [Header("Sight")]
    [Tooltip("Characters this close (metres, to their body) are always seen, even round a corner or through a thin wall: heard, felt.")]
    [Min(0f)] public float senseRadius = 2f;
    [Tooltip("Farthest your character can see (metres). 0 = no limit: only walls, rock and terrain hide characters.")]
    [Min(0f)] public float sightRange = 0f;
    [Tooltip("Seconds a character stays drawn after your character last saw it, so it does not blink out behind a pillar.")]
    [Range(0f, 5f)] public float memory = 0.5f;

    [Header("Cost")]
    [Tooltip("Seconds between two checks of a character right by you. Shorter = enemies coming round a corner appear sooner.")]
    [Range(0.02f, 1f)] public float nearInterval = 0.05f;
    [Tooltip("Seconds between two checks of a character at Far Distance or farther.")]
    [Range(0.05f, 3f)] public float farInterval = 0.5f;
    [Tooltip("From this distance (metres) characters are checked only every Far Interval; closer ones more often.")]
    [Min(1f)] public float farDistance = 60f;
    [Tooltip("Most lines of sight tested per frame. A character in plain sight costs one line, one out of sight up to six. " +
             "When there are more characters than this allows, their checks are spread over the next frames.")]
    [Range(1, 512)] public int linesPerFrame = 48;

    /// <summary>
    /// The eyes' height above the feet, as a fraction of the character's height: the same as a mob's eyes when its
    /// profile sets no Eye Height (90% of its body).
    /// </summary>
    public const float EyeHeightFraction = 0.9f;

    /// <summary>Seconds between two looks for renderers that a hidden character gained (new gear, a drawn weapon, an effect) or lost.</summary>
    private const float RescanSeconds = 0.25f;

    /// <summary>When true (the default), a Character Vision is created by itself when a game starts on a machine with graphics.</summary>
    public static bool AutoCreate = true;

    /// <summary>This machine's character vision (null on a dedicated server, or before one exists).</summary>
    public static CharacterVision Instance { get; private set; }

    /// <summary>A character was hidden (false) or shown again (true) by the vision.</summary>
    public static event Action<CombatEntity, bool> Changed;

    /// <summary>Is <paramref name="character"/> hidden by the local player's character vision right now?</summary>
    public static bool Hides(CombatEntity character) => character != null && Instance != null && Instance.IsHidden(character);

    /// <summary>Where <paramref name="character"/>'s eyes are: <see cref="EyeHeightFraction"/> of its height above its feet.</summary>
    public static Vector3 EyeOf(CombatEntity character) =>
        character.BasePosition + Vector3.up * (character.Height * EyeHeightFraction);

    private sealed class Watch
    {
        public CombatEntity Entity;
        public VisionMemory Memory;
        public double NextCheck;
        public double NextRescan;
        public int Frame;
        public bool Hidden;
        public bool Watched;
        public bool LastSeen;
        public Vector3 LastPoint;
        public readonly List<Renderer> Renderers = new List<Renderer>();
        public readonly List<Animator> Animators = new List<Animator>();
        public readonly List<AnimatorCullingMode> AnimatorModes = new List<AnimatorCullingMode>();
        public readonly List<Animation> Animations = new List<Animation>();
        public readonly List<AnimationCullingType> AnimationModes = new List<AnimationCullingType>();
    }

    private readonly List<Watch> watches = new List<Watch>();
    private readonly Dictionary<CombatEntity, Watch> byEntity = new Dictionary<CombatEntity, Watch>(ReferenceComparer<CombatEntity>.Instance);
    private readonly HashSet<Renderer> ours = new HashSet<Renderer>(ReferenceComparer<Renderer>.Instance);
    private readonly List<Renderer> rendererBuffer = new List<Renderer>();
    private readonly List<Animator> animatorBuffer = new List<Animator>();
    private readonly List<Animation> animationBuffer = new List<Animation>();
    private readonly VisionScheduler scheduler = new VisionScheduler();
    private Func<int, bool> dueFn;
    private Func<int, int> checkFn;
    private Func<int, bool> sampleFn;
    private CombatEntity viewer;
    private Transform viewerRoot;
    private Watch checking;
    private Vector3 eye;
    private double now;
    private int hiddenCount;
    private int linesLastFrame;
    private bool autoCreated;

    /// <summary>The character whose eyes are used (this machine's player), or null.</summary>
    public CombatEntity Viewer => viewer;

    /// <summary>Characters hidden right now.</summary>
    public int HiddenCount => hiddenCount;

    /// <summary>Characters looked after (every character but the viewer).</summary>
    public int WatchedCount => watches.Count;

    /// <summary>Lines of sight tested last frame.</summary>
    public int LinesLastFrame => linesLastFrame;

    /// <summary>Is <paramref name="character"/> hidden by this vision right now?</summary>
    public bool IsHidden(CombatEntity character) =>
        character != null && byEntity.TryGetValue(character, out Watch w) && w.Hidden;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        AutoCreate = true;
        Changed = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateIfMissing()
    {
        if (!AutoCreate || Instance != null || Headless)
            return;
        var go = new GameObject("Character Vision");
        DontDestroyOnLoad(go);
        go.AddComponent<CharacterVision>().autoCreated = true;
    }

    private static bool Headless =>
        Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null || GameNet.NetAuthority.IsHeadless;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            // A configured one (placed in a scene) replaces the automatic one.
            if (Instance.autoCreated)
                Destroy(Instance.gameObject);
            else
            {
                Destroy(gameObject);
                return;
            }
        }
        Instance = this;
        if (transform.parent == null)
            DontDestroyOnLoad(gameObject);
        dueFn = IsDue;
        checkFn = Check;
        sampleFn = SampleClear;
    }

    private void OnDisable()
    {
        RestoreAll();
    }

    private void OnDestroy()
    {
        RestoreAll();
        if (Instance == this)
            Instance = null;
    }

    private void OnValidate()
    {
        if (farInterval < nearInterval)
            farInterval = nearInterval;
    }

    // ------------------------------------------------------------------ every frame

    private void LateUpdate()
    {
        CombatEntity me = Headless ? null : PlayerLocator.Local;
        if (me != null && !me.isActiveAndEnabled)
            me = null;
        if (!ReferenceEquals(me, viewer))
        {
            // Another body (respawned, possessed, logged in again): start afresh from its eyes.
            RestoreAll();
            viewer = me;
        }
        if (me == null || (!hideEnemies && !hideNeutral))
        {
            if (watches.Count > 0)
                RestoreAll();
            linesLastFrame = 0;
            return;
        }

        Sync(me);
        now = Time.unscaledTimeAsDouble;
        eye = EyeOf(me);
        viewerRoot = BodyRoot(me);
        linesLastFrame = scheduler.Run(watches.Count, dueFn, checkFn, linesPerFrame);
    }

    /// <summary>Watches every character but the viewer; stops watching (and shows again) those that left.</summary>
    private void Sync(CombatEntity me)
    {
        int frame = Time.frameCount;
        IReadOnlyList<CombatEntity> all = CombatEntity.All;
        for (int i = 0; i < all.Count; i++)
        {
            CombatEntity e = all[i];
            if (e == null || ReferenceEquals(e, me))
                continue;
            if (!byEntity.TryGetValue(e, out Watch w))
            {
                w = new Watch { Entity = e, NextCheck = double.NegativeInfinity };
                byEntity.Add(e, w);
                watches.Add(w);
            }
            w.Frame = frame;
        }
        for (int i = watches.Count - 1; i >= 0; i--)
        {
            Watch w = watches[i];
            if (w.Frame == frame)
                continue;
            Show(w, w.Entity != null);
            byEntity.Remove(w.Entity);
            watches.RemoveAt(i);
        }
    }

    private bool IsDue(int index) => watches[index].NextCheck <= now;

    private int Check(int index)
    {
        Watch w = watches[index];
        CombatEntity e = w.Entity;
        if (e == null)
            return 0;
        float distance = DistanceTo(e, eye);
        VisionVerdict verdict;
        if (CombatRules.AreSeparated(viewer, e))
            verdict = VisionVerdict.AlwaysShown; // another realm or dungeon run: not this vision's business
        else if (e.transform.IsChildOf(viewerRoot) || viewerRoot.IsChildOf(e.transform))
            verdict = VisionVerdict.AlwaysShown; // part of your own character, or carrying it (a mount)
        else
            verdict = VisionRules.Classify(StandingOf(viewer, e), distance, hideEnemies, hideNeutral, senseRadius, sightRange);
        int lines = 0;
        bool seen;
        switch (verdict)
        {
            case VisionVerdict.AlwaysShown:
                w.Watched = false;
                w.Memory.Reset();
                if (w.Hidden)
                    Show(w, true);
                w.NextCheck = now + farInterval; // relations change now and then (a duel, a party, a zone)
                return 0;
            case VisionVerdict.Sensed:
                seen = true;
                w.LastPoint = e.Center;
                break;
            case VisionVerdict.TooFar:
                seen = false;
                w.LastPoint = e.Center;
                break;
            default:
                checking = w;
                seen = VisionSamples.AnyClear(sampleFn, ref w.Memory.PreferredSample, out lines);
                checking = null;
                break;
        }
        w.Watched = true;
        w.LastSeen = seen;
        w.Memory.Observe(now, seen, memory);
        if (!w.Memory.Shown)
        {
            if (!w.Hidden)
                Hide(w);
            else if (now >= w.NextRescan)
                Rescan(w);
        }
        else if (w.Hidden)
            Show(w, true);
        w.NextCheck = now + VisionScheduler.Interval(distance, nearInterval, farInterval, farDistance);
        return lines;
    }

    private bool SampleClear(int sample)
    {
        Vector3 point = SamplePoint(checking.Entity, sample, eye);
        checking.LastPoint = point;
        return CombatQuery.HasLineOfSight(eye, point);
    }

    /// <summary>Point <paramref name="sample"/> of <paramref name="e"/>'s body (<see cref="VisionSamples"/>), as seen from <paramref name="from"/>.</summary>
    private static Vector3 SamplePoint(CombatEntity e, int sample, Vector3 from)
    {
        if (sample == VisionSamples.AimPoint)
            return e.AimPosition;
        Vector3 p = e.BasePosition + Vector3.up * (e.Height * VisionSamples.Height(sample));
        float side = VisionSamples.Side(sample);
        if (side != 0f)
        {
            Vector3 to = p - from;
            to.y = 0f;
            if (to.sqrMagnitude > 1e-6f)
                p += Vector3.Cross(Vector3.up, to.normalized) * (side * e.Radius); // + = right as the eyes see it
        }
        return p;
    }

    /// <summary>Distance from <paramref name="from"/> to <paramref name="e"/>'s body (an upright cylinder from its feet to its height).</summary>
    private static float DistanceTo(CombatEntity e, Vector3 from)
    {
        Vector3 b = e.BasePosition;
        float top = b.y + e.Height;
        float dy = from.y < b.y ? b.y - from.y : from.y > top ? from.y - top : 0f;
        float dx = from.x - b.x, dz = from.z - b.z;
        float flat = Mathf.Max(0f, Mathf.Sqrt(dx * dx + dz * dz) - e.Radius);
        return Mathf.Sqrt(flat * flat + dy * dy);
    }

    private static VisionStanding StandingOf(CombatEntity me, CombatEntity e)
    {
        switch (CombatRelations.Get(me, e))
        {
            case CombatRelation.Self: return VisionStanding.Self;
            case CombatRelation.Enemy: return VisionStanding.Enemy;
            case CombatRelation.Neutral: return VisionStanding.Neutral;
            default: return VisionStanding.Friendly; // allies and party
        }
    }

    // ------------------------------------------------------------------ hiding and showing

    private void Hide(Watch w)
    {
        w.Hidden = true;
        hiddenCount++;
        Rescan(w);
        Notify(w.Entity, false);
    }

    /// <summary>Switches off what the hidden character has now (new gear, a drawn weapon) and gives back what left it.</summary>
    private void Rescan(Watch w)
    {
        w.NextRescan = now + RescanSeconds;
        CombatEntity e = w.Entity;
        if (e == null)
            return;
        Transform root = BodyRoot(e);

        // What no longer belongs to the character (dropped, picked up by someone else, destroyed) is shown again.
        for (int i = w.Renderers.Count - 1; i >= 0; i--)
        {
            Renderer r = w.Renderers[i];
            if (r != null && Belongs(r.transform, e, root))
                continue;
            if (ours.Remove(r) && r != null)
                r.forceRenderingOff = false;
            w.Renderers.RemoveAt(i);
        }

        rendererBuffer.Clear();
        root.GetComponentsInChildren(true, rendererBuffer);
        for (int i = 0; i < rendererBuffer.Count; i++)
        {
            Renderer r = rendererBuffer[i];
            if (r == null)
                continue;
            if (ours.Contains(r))
            {
                if (!r.forceRenderingOff)
                    r.forceRenderingOff = true; // something drew it again meanwhile
                continue;
            }
            if (r.forceRenderingOff || !Belongs(r.transform, e, root))
                continue; // switched off by something else (theirs to give back), or another character's
            r.forceRenderingOff = true;
            ours.Add(r);
            w.Renderers.Add(r);
        }
        rendererBuffer.Clear();

        // Animators decide from what is drawn whether to animate: kept animating as if seen, so a hidden character
        // still moves by its animation (root motion) and its animation events still fire.
        animatorBuffer.Clear();
        root.GetComponentsInChildren(true, animatorBuffer);
        for (int i = 0; i < animatorBuffer.Count; i++)
        {
            Animator a = animatorBuffer[i];
            if (a == null || a.cullingMode == AnimatorCullingMode.AlwaysAnimate || w.Animators.Contains(a) || !Belongs(a.transform, e, root))
                continue;
            w.Animators.Add(a);
            w.AnimatorModes.Add(a.cullingMode);
            a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }
        animatorBuffer.Clear();
        animationBuffer.Clear();
        root.GetComponentsInChildren(true, animationBuffer);
        for (int i = 0; i < animationBuffer.Count; i++)
        {
            Animation a = animationBuffer[i];
            if (a == null || a.cullingType == AnimationCullingType.AlwaysAnimate || w.Animations.Contains(a) || !Belongs(a.transform, e, root))
                continue;
            w.Animations.Add(a);
            w.AnimationModes.Add(a.cullingType);
            a.cullingType = AnimationCullingType.AlwaysAnimate;
        }
        animationBuffer.Clear();
    }

    /// <summary>Draws again what this vision switched off on the character and gives its animators their own culling back.</summary>
    private void Show(Watch w, bool notify)
    {
        for (int i = 0; i < w.Renderers.Count; i++)
        {
            Renderer r = w.Renderers[i];
            if (ours.Remove(r) && r != null)
                r.forceRenderingOff = false;
        }
        w.Renderers.Clear();
        for (int i = 0; i < w.Animators.Count; i++)
        {
            Animator a = w.Animators[i];
            // Only when still as this vision left it: a script that chose a mode meanwhile keeps its choice.
            if (a != null && a.cullingMode == AnimatorCullingMode.AlwaysAnimate)
                a.cullingMode = w.AnimatorModes[i];
        }
        w.Animators.Clear();
        w.AnimatorModes.Clear();
        for (int i = 0; i < w.Animations.Count; i++)
        {
            Animation a = w.Animations[i];
            if (a != null && a.cullingType == AnimationCullingType.AlwaysAnimate)
                a.cullingType = w.AnimationModes[i];
        }
        w.Animations.Clear();
        w.AnimationModes.Clear();
        if (!w.Hidden)
            return;
        w.Hidden = false;
        hiddenCount--;
        if (notify)
            Notify(w.Entity, true);
    }

    private void Notify(CombatEntity e, bool shown)
    {
        try { Changed?.Invoke(e, shown); }
        catch (Exception ex) { Debug.LogException(ex, this); }
    }

    /// <summary>Shows every character this vision hid and forgets them all.</summary>
    public void RestoreAll()
    {
        for (int i = 0; i < watches.Count; i++)
            Show(watches[i], watches[i].Entity != null);
        watches.Clear();
        byEntity.Clear();
        // Anything left (a renderer whose character went away unseen): drawn again.
        foreach (Renderer r in ours)
            if (r != null)
                r.forceRenderingOff = false;
        ours.Clear();
        hiddenCount = 0;
    }

    /// <summary>
    /// The top of <paramref name="e"/>'s own hierarchy: the entity's object, or the object above it that holds its
    /// status, its Mob component or its Character Controller (a model's meshes are often beside the entity, not under it).
    /// </summary>
    private static Transform BodyRoot(CombatEntity e)
    {
        Transform root = e.transform;
        if (e.Status != null && root.IsChildOf(e.Status.transform))
            root = e.Status.transform;
        if (e.Mob != null && root.IsChildOf(e.Mob.transform))
            root = e.Mob.transform;
        CharacterController cc = e.GetComponentInParent<CharacterController>();
        if (cc != null && root.IsChildOf(cc.transform))
            root = cc.transform;
        return root;
    }

    /// <summary>
    /// Is <paramref name="t"/> part of <paramref name="e"/>: under <paramref name="root"/> and not inside another
    /// character standing under it (a rider on a mount, a pet carried along)?
    /// </summary>
    private static bool Belongs(Transform t, CombatEntity e, Transform root)
    {
        for (Transform x = t; x != null; x = x.parent)
        {
            if (x.TryGetComponent(out CombatEntity owner))
                return ReferenceEquals(owner, e);
            if (x == root)
                return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ editor view

    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || viewer == null)
            return;
        Vector3 from = EyeOf(viewer);
        Gizmos.color = Color.white;
        Gizmos.DrawWireSphere(from, 0.1f);
        if (senseRadius > 0f)
        {
            Gizmos.color = new Color(1f, 1f, 1f, 0.35f);
            Gizmos.DrawWireSphere(from, senseRadius);
        }
        for (int i = 0; i < watches.Count; i++)
        {
            Watch w = watches[i];
            if (w.Entity == null || !w.Watched)
                continue;
            // Green: seen now. Yellow: out of sight, still drawn (memory). Red: hidden.
            Gizmos.color = w.LastSeen ? Color.green : w.Hidden ? Color.red : Color.yellow;
            Gizmos.DrawLine(from, w.LastPoint);
        }
    }
}
