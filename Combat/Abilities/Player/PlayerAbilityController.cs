using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The player's abilities. Each <see cref="AbilityStateMachine"/> on the player (one per input binding) registers a
/// slot here; pressing its key casts the slot's ability aimed with the camera crosshair (or the mouse when the cursor
/// is free), with optional auto-aim and click-to-confirm previews. Absorbed abilities arrive through
/// <see cref="IAbilityReceiver"/> and can be saved/restored with <see cref="GetAbsorbedAbilities"/> /
/// <see cref="RestoreAbsorbedAbilities"/>.
/// <para>While a click-to-confirm preview is open the mouse click belongs to it: item use and weapon attacks can ask
/// <see cref="IsPointerCapturedFor"/> and skip that click. An optional cancel input stops the wind-up of an ability.</para>
/// </summary>
[DisallowMultipleComponent]
public class PlayerAbilityController : AbilityCaster
{
    [Header("Player Aiming")]
    [Tooltip("Camera whose crosshair (screen centre, or the mouse when the cursor is free) aims the abilities. Empty = the camera tagged MainCamera.")]
    [SerializeField] private Camera aimCamera;

    [Tooltip("Layers the aim ray can hit (ground, walls, characters). Leave out the player's own layer and triggers so the ray does not stop on the player.")]
    [SerializeField] private LayerMask aimLayers = ~0;

    [Tooltip("Longest aim ray (metres). Beyond it the ability aims at the point this far along the crosshair.")]
    [SerializeField, Min(1f)] private float maxAimDistance = 150f;

    [Tooltip("Aim with the mouse position instead of the screen centre when the cursor is visible and unlocked.")]
    [SerializeField] private bool aimWithMouseWhenCursorFree = true;

    [Tooltip("Turn the character toward the aim when an ability starts.")]
    [SerializeField] private bool snapTurnToAim = true;

    [Header("Click-To-Confirm Preview")]
    [Tooltip("Colour of the area preview for abilities with 'Player Confirms Target'. Alpha 0 = Combat Settings' aim preview colour.")]
    [SerializeField] private Color previewColor = new Color(0f, 0f, 0f, 0f);

    [Header("Cancel")]
    [Tooltip("Optional input that cancels the ability being wound up (its Casting phase) and closes a click-to-confirm preview. A cancelled ability follows its own interrupt rules (cost refund, charge given back, cooldown on interrupt). Empty = no cancel key (right click / Escape still close previews).")]
    [SerializeField] private InputActionReference cancelCastInput;

    private readonly Dictionary<int, AbilityStateMachine> machineBySlot = new Dictionary<int, AbilityStateMachine>();
    private readonly List<AbilityTelegraph> previews = new List<AbilityTelegraph>(4);
    private readonly List<ResolvedShape> previewShapes = new List<ResolvedShape>(4);
    private readonly RaycastHit[] aimHits = new RaycastHit[16];
    private AbilityCastInstance previewCast;
    private int targetingSlot = -1;
    private float targetingStart;
    private int pointerClaimFrame = -1;

    private static readonly List<PlayerAbilityController> enabledControllers = new List<PlayerAbilityController>();

    /// <summary>Slot currently showing a click-to-confirm preview (-1 = none).</summary>
    public int TargetingSlot => targetingSlot;
    public bool IsTargeting => targetingSlot >= 0;

    /// <summary>A click-to-confirm preview started (slot index).</summary>
    public event Action<int> TargetingStarted;
    /// <summary>A click-to-confirm preview ended (slot index, confirmed).</summary>
    public event Action<int, bool> TargetingEnded;

    /// <summary>
    /// Does this copy read this machine's mouse, keyboard, cancel input and camera? True offline. In a network session
    /// only the player's own machine does (the network layer turns it off on every other copy, including the
    /// server's copies of remote players), so a copy never reacts to the local devices or follows the local crosshair.
    /// </summary>
    public bool LocalInputEnabled { get; set; } = true;

    /// <summary>
    /// Optional: asked with the slot index when the player's input wants to cast it (before anything else is checked). Return true
    /// to take the input (the cast does not start now: the owner of the hook starts it later with <see cref="TryCastFromInput"/>),
    /// false to let the cast go on as usual. Null = nothing between the input and the cast.
    /// </summary>
    [System.NonSerialized] public Func<int, bool> PreCast;

    /// <summary>Supplies the current aim of a cast from somewhere other than this machine's camera.</summary>
    public delegate bool AimProvider(AbilityCastInstance cast, out CastRequest request);

    /// <summary>
    /// Network (server): where a remote player's abilities that track the crosshair until release (Track Until Release)
    /// get their aim from - the aim its client streams. Null = this machine's camera (offline and the host's player).
    /// Returning false keeps the current aim.
    /// </summary>
    public AimProvider RemoteAim { get; set; }

    /// <summary>
    /// The camera the player is looking through: the assigned one while it is active, else the MainCamera while it is
    /// active, else whichever of the player's cameras is on (switching to first person turns another camera on - aiming
    /// from the one left behind the player would aim behind it).
    /// </summary>
    public Camera AimCamera
    {
        get
        {
            if (aimCamera != null && aimCamera.isActiveAndEnabled) return aimCamera;
            Camera main = Camera.main;
            if (main != null && main.isActiveAndEnabled) return main;
            if (cameraModel == null) cameraModel = GetComponentInParent<PlayerCameraModel>();
            if (cameraModel != null)
                foreach (GameObject go in cameraModel.CameraDictionary.Keys)
                {
                    Camera c = go != null ? go.GetComponentInChildren<Camera>() : null;
                    if (c != null && c.isActiveAndEnabled) return c;
                }
            return aimCamera != null ? aimCamera : main;
        }
    }

    private PlayerCameraModel cameraModel;

    /// <summary>In first person the camera turns the character: turning it toward the aim would turn the camera too.</summary>
    private bool InFirstPerson
    {
        get
        {
            if (cameraModel == null) cameraModel = GetComponentInParent<PlayerCameraModel>();
            return cameraModel != null && cameraModel.IsFirstPerson;
        }
    }

    protected override void FaceDirection(Vector3 direction, float dt)
    {
        if (LocalInputEnabled && InFirstPerson)
            return; // the camera already points the character where the player looks
        base.FaceDirection(direction, dt);
    }

    /// <summary>
    /// True while a click-to-confirm preview is open, and during the frame a click confirmed or cancelled it: that
    /// mouse click belongs to the ability and should not also use an item or swing a weapon.
    /// </summary>
    public bool IsPointerCaptured => targetingSlot >= 0 || Time.frameCount == pointerClaimFrame;

    /// <summary>
    /// True if the player owning <paramref name="anyOnPlayer"/> is using the mouse click for an ability preview (see
    /// <see cref="IsPointerCaptured"/>). Null = any player. Item use and weapon attack code call this to skip the click.
    /// </summary>
    public static bool IsPointerCapturedFor(GameObject anyOnPlayer)
    {
        if (PointerCapture.IsCapturedFor(anyOnPlayer))
            return true; // claimed by another component (a click on an NPC)
        Transform root = anyOnPlayer != null ? anyOnPlayer.transform.root : null;
        for (int i = 0; i < enabledControllers.Count; i++)
        {
            PlayerAbilityController c = enabledControllers[i];
            if (c != null && c.IsPointerCaptured && (root == null || c.transform.root == root))
                return true;
        }
        return false;
    }

    /// <summary>The optional cancel input (null = none).</summary>
    public InputActionReference CancelCastInput { get => cancelCastInput; set { cancelCastInput = value; EnableCancelInput(); } }

    /// <summary>The camera assigned in the inspector (null = Camera.main at runtime).</summary>
    public Camera AssignedAimCamera => aimCamera;

    /// <summary>Fills empty references: the Animator (from the PlayerAnimationModel) and the aim camera (Camera.main).</summary>
    public void AutoAssignReferences()
    {
        if (animator == null)
        {
            PlayerAnimationModel model = GetComponentInChildren<PlayerAnimationModel>();
            if (model != null && model.Anim != null)
                animator = model.Anim;
            if (animator == null)
                animator = GetComponentInChildren<Animator>();
        }
        if (aimCamera == null)
            aimCamera = Camera.main;
    }

    protected override void Awake()
    {
        base.Awake();
        AbilityReceived += RecordAbsorbedLevel;
        CastInterrupted += NotifyCastableInterrupted;
        if (animator == null)
        {
            PlayerAnimationModel model = GetComponentInChildren<PlayerAnimationModel>();
            if (model != null && model.Anim != null)
                animator = model.Anim;
        }
    }

    // ------------------------------------------------------------------ slots bound to input
    /// <summary>Called by each AbilityStateMachine: creates (once) the slot it drives and returns its index.</summary>
    public int RegisterStateMachine(AbilityStateMachine machine)
    {
        Initialize();
        foreach (KeyValuePair<int, AbilityStateMachine> kv in machineBySlot)
        {
            if (kv.Value == machine)
                return kv.Key;
        }
        PlayerAbilityHolder holder = machine.AbilityHolder;
        AbilityDefinition def = holder != null ? holder.ResolveAbility() : null;
        int index = AddSlot(def, holder != null ? holder.modifiers : null);
        machineBySlot[index] = machine;
        return index;
    }

    /// <summary>The ability state machine (input binding) that drives slot <paramref name="index"/>, or null.</summary>
    public AbilityStateMachine GetStateMachine(int index)
    {
        machineBySlot.TryGetValue(index, out AbilityStateMachine m);
        return m;
    }

    /// <summary>
    /// A slot for an ability without a key of its own (e.g. a trait's ability cast with its own input). Reuses an empty
    /// extra slot when there is one, so adding and removing such abilities never grows the slot list. Returns its index.
    /// </summary>
    public int AcquireExtraSlot(AbilityDefinition ability, AbilityModifierSet modifiers = null)
    {
        Initialize();
        if (IsReplica && ability != null)
        {
            // A network copy: the server decides the slots (their content arrives replicated). Use the slot the server
            // already put this ability in, so the trait's key casts the same index there.
            for (int i = 0; i < slots.Count; i++)
            {
                AbilitySlot s = slots[i];
                if (s != null && !machineBySlot.ContainsKey(i) && s.ability != null && s.ability.Id == ability.Id)
                    return i;
            }
        }
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i] != null && slots[i].IsEmpty && !machineBySlot.ContainsKey(i))
            {
                SetSlot(i, ability, modifiers);
                return i;
            }
        }
        return AddSlot(ability, modifiers);
    }

    /// <summary>Empties an extra slot from <see cref="AcquireExtraSlot"/> so it can be reused (key slots are left alone).</summary>
    public void ReleaseExtraSlot(int index)
    {
        if (IsReplica)
            return; // the server clears it; the change arrives replicated
        if (index >= 0 && index < slots.Count && !machineBySlot.ContainsKey(index))
            ClearSlot(index);
    }

    protected override bool CanAddSlots => false;

    protected override bool CanUseSlotForGrant(int index) => machineBySlot.ContainsKey(index);

    // ------------------------------------------------------------------ input
    /// <summary>Asks every system that took a pre-cast hook (<c>PreCast +=</c>), in the order they were added; true as soon as one takes the input.</summary>
    private bool RunPreCast(int slotIndex)
    {
        Func<int, bool> hooks = PreCast;
        if (hooks == null)
            return false;
        Delegate[] list = hooks.GetInvocationList();
        for (int i = 0; i < list.Length; i++)
            if (((Func<int, bool>)list[i])(slotIndex))
                return true;
        return false;
    }

    /// <summary>The input action of the key that casts slot <paramref name="slotIndex"/> (null when no key does: a slot cast from a button).</summary>
    public InputAction InputOfSlot(int slotIndex) =>
        machineBySlot.TryGetValue(slotIndex, out AbilityStateMachine m) && m != null ? m.InputAction : null;

    /// <summary>
    /// Casts slot <paramref name="slotIndex"/> from player input: aims with the camera, or starts/confirms the
    /// click-to-confirm preview. Returns true if something started.
    /// </summary>
    public bool TryCastFromInput(int slotIndex)
    {
        if (!LocalInputEnabled)
            return false; // a copy of a player controlled from another machine
        AbilitySlot s = GetSlot(slotIndex);
        if (s == null || s.ability == null)
            return false;
        // A system that has something to do before a cast (the Spelling System's key sequence) takes the input; it submits the
        // cast itself afterwards (and then returns false from here, so this goes on as usual).
        if (RunPreCast(slotIndex))
            return true;
        if (targetingSlot == slotIndex)
            return ConfirmTargeting();
        if (s.ability.targeting.playerConfirmsTarget)
        {
            // Open the preview only when the ability could start now. Aim problems (no target, out of range, no line
            // of sight) can still change while aiming and are checked on confirm; anything else (cooldown, not enough
            // mana, silenced, another ability busy) is reported right away instead of after the click.
            CastFailReason ready = CheckSlotReady(slotIndex);
            if (ready != CastFailReason.None)
            {
                RaiseCastFailed(slotIndex, ready);
                return false;
            }
            BeginTargeting(slotIndex);
            return true;
        }
        return SubmitCast(slotIndex, BuildAimRequest(s.ability, s.Stats));
    }

    /// <summary>
    /// Casts slot <paramref name="slot"/> with a request built from player input: offline and on the host it starts
    /// here; on a client it is sent to the server (see <see cref="AbilityCaster.IsReplica"/>), which decides.
    /// </summary>
    public bool SubmitCast(int slot, CastRequest request) => TryCast(slot, request);

    /// <summary>Builds a cast request from the crosshair: the point it is on, the character under it or auto-aim.</summary>
    public CastRequest BuildAimRequest(AbilityDefinition def, in AbilityStats stats)
    {
        Camera cam = AimCamera;
        Vector3 origin = Entity != null ? Entity.Position : transform.position;
        if (cam == null)
        {
            Vector3 f = CombatQuery.FlatDirection(Vector3.zero, transform.forward, Vector3.forward);
            return CastRequest.InDirection(f);
        }

        Ray ray = AimRay(cam);
        Vector3 point = ray.origin + ray.direction * maxAimDistance;
        CombatEntity hitEntity = null;
        int n = ScenePhysics.RaycastNonAlloc(ray, aimHits, maxAimDistance, aimLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = aimHits[i];
            if (h.collider == null || h.distance >= best || h.collider.transform.IsChildOf(transform))
                continue;
            CombatEntity e = CombatEntity.Resolve(h.collider);
            if (e != null && e == Entity)
                continue;
            if (e != null && CombatRules.AreSeparated(Entity, e))
                continue; // a character of another realm at the same coordinates: aim through it
            best = h.distance;
            point = h.point;
            hitEntity = e;
        }

        CombatEntity target = null;
        if (hitEntity != null && hitEntity.IsAlive && CombatRelations.Passes(def.targeting.targetFilter, Entity, hitEntity))
            target = hitEntity;
        if (target == null && def.targeting.autoAimAngle > 0f)
        {
            float camToPlayer = Vector3.Distance(cam.transform.position, origin);
            target = CombatQuery.BestInCone(cam.transform.position, ray.direction, def.targeting.autoAimAngle,
                def.Range(stats) + camToPlayer + 1f, Entity, def.targeting.targetFilter);
            if (target != null && CombatQuery.FlatDistance(origin, target.Position) > def.Range(stats) + target.Radius + 1f && def.targeting.mode != AbilityTargetingMode.Direction)
                target = null;
        }

        Vector3 aimAt = target != null && def.targeting.mode != AbilityTargetingMode.Point ? target.Position : point;
        Vector3 dir = CombatQuery.FlatDirection(origin, aimAt, ray.direction);
        return new CastRequest
        {
            target = target,
            point = target != null && def.targeting.mode == AbilityTargetingMode.Unit ? target.Position : point,
            hasPoint = true,
            direction = dir,
            hasDirection = true,
        };
    }

    private Ray AimRay(Camera cam)
    {
        bool cursorFree = Cursor.visible && Cursor.lockState == CursorLockMode.None;
        if (aimWithMouseWhenCursorFree && cursorFree && Mouse.current != null)
            return cam.ScreenPointToRay(Mouse.current.position.ReadValue());
        return cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
    }

    // ------------------------------------------------------------------ aim overrides
    protected override void InitializeAim(AbilityCastInstance c, in CastRequest r)
    {
        base.InitializeAim(c, r);
        c.HasAimTargetPoint = r.hasPoint;
        c.AimTargetPoint = r.point;
    }

    /// <summary>While casting, player abilities follow the crosshair (not a target) unless locked at cast start.</summary>
    protected override void UpdateAim(AbilityCastInstance c, float dt)
    {
        AbilityTargeting t = c.Definition.targeting;
        if (t.aimLock != AbilityAimLock.TrackUntilRelease)
        {
            base.UpdateAim(c, dt);
            return;
        }
        CastRequest r;
        if (RemoteAim != null)
        {
            // A remote player's cast on the server: follow the aim its client sends, never this machine's camera.
            if (!RemoteAim(c, out r))
                return;
            if (r.target != null && CombatRules.AreSeparated(Entity, r.target))
                r.target = null;
            if (!r.hasPoint)
            {
                if (!r.hasDirection)
                    return;
                r.point = Entity.Position + r.direction * Mathf.Max(1f, c.Definition.Range(c.Stats));
            }
            r.direction = r.hasDirection
                ? CombatQuery.FlatDirection(Vector3.zero, r.direction, c.AimDirection)
                : CombatQuery.FlatDirection(Entity.Position, r.point, c.AimDirection);
        }
        else
        {
            if (!LocalInputEnabled || AimCamera == null)
            {
                base.UpdateAim(c, dt);
                return;
            }
            r = BuildAimRequest(c.Definition, c.Stats);
        }
        if (r.target != null && t.mode == AbilityTargetingMode.Unit)
            c.Target = r.target;
        Vector3 from = Entity.Position;
        Vector3 point = ClampAimPoint(c.Definition, c.Stats, from, r.point);
        TurnAimToward(c, point, r.direction, dt);
        c.AimTargetPoint = r.point;
        c.HasAimTargetPoint = true;
    }

    /// <summary>
    /// A copy of the server's cast follows the crosshair only on the player's own machine (its telegraph moves with the
    /// aim the player sees); other machines wait for the server's aim updates.
    /// </summary>
    /// <summary>The player's own machine turns its character for the copies of its casts (its movement is predicted here).</summary>
    protected override bool CosmeticCastsTurnCaster => LocalInputEnabled;

    protected override bool MirrorTracksAim(AbilityCastInstance cast)
    {
        if (cast.Definition.targeting.aimLock != AbilityAimLock.TrackUntilRelease)
            return true;
        return LocalInputEnabled && AimCamera != null;
    }

    protected override void OnCastStarted(AbilityCastInstance cast)
    {
        // Another ability started while a preview was open: the player chose that one, close the preview.
        if (targetingSlot >= 0 && (cast.Slot == null || cast.Slot.Index != targetingSlot))
            CancelTargeting();
        if (cast.Cosmetic && !CosmeticCastsTurnCaster)
            return; // copies leave the rotation to the network (the server turns its copy)
        if (!snapTurnToAim || cast.Definition.targeting.mode == AbilityTargetingMode.Self && !cast.Definition.targeting.faceAim)
            return;
        if (LocalInputEnabled && InFirstPerson)
            return; // turning the body would turn the first-person camera with it (and spin the aim)
        Vector3 d = cast.AimDirection;
        if (d.sqrMagnitude > 1e-4f && cast.Definition.targeting.faceAim)
            transform.rotation = Quaternion.LookRotation(d, Vector3.up);
    }

    // ------------------------------------------------------------------ castables (spells with costs of their own)
    // A slot may hold an ICastable (a rune spell): what its casts need and do beyond the ability's own mana / stamina / health.
    // The hooks below are the only places the ability pipeline asks it; the cast itself is the ordinary one.
    protected override bool HasResources(AbilityDefinition def, in AbilityStats s)
    {
        if (!base.HasResources(def, s))
            return false;
        AbilitySlot slot = GetSlot(IndexOf(def));
        return slot == null || slot.Castable == null || slot.Castable.HasResources(this);
    }

    protected override CastFailReason CheckExtra(AbilitySlot slot, in CastRequest request)
    {
        CastFailReason extra = base.CheckExtra(slot, request);
        if (extra != CastFailReason.None)
            return extra;
        return slot != null && slot.Castable != null && !slot.Castable.CanStart(this) ? CastFailReason.NotEnoughResource : CastFailReason.None;
    }

    protected override void PayCost(AbilityCastInstance c)
    {
        base.PayCost(c);
        if (!c.Cosmetic && c.Slot != null && c.Slot.Castable != null)
            c.Slot.Castable.OnCastStarted(c);
    }

    protected override void OnCastReleased(AbilityCastInstance cast)
    {
        base.OnCastReleased(cast);
        if (!cast.Cosmetic && cast.Slot != null && cast.Slot.Castable != null)
            cast.Slot.Castable.OnCastReleased(cast);
    }

    private void NotifyCastableInterrupted(AbilityCastInstance cast, CastInterruptReason reason)
    {
        if (!cast.Cosmetic && cast.Slot != null && cast.Slot.Castable != null)
            cast.Slot.Castable.OnCastInterrupted(cast, reason);
    }

    // ------------------------------------------------------------------ click-to-confirm
    private void BeginTargeting(int slot)
    {
        CancelTargeting();
        AbilitySlot s = GetSlot(slot);
        targetingSlot = slot;
        targetingStart = Time.time;
        previewCast = new AbilityCastInstance(this, Entity, s, s.ability, s.modifiers);
        TargetingStarted?.Invoke(slot);
    }

    /// <summary>Casts the previewed ability at the current aim. Returns true if it started.</summary>
    public bool ConfirmTargeting()
    {
        if (targetingSlot < 0)
            return false;
        int slot = targetingSlot;
        AbilitySlot s = GetSlot(slot);
        EndTargeting(false);
        bool ok = s != null && s.ability != null && SubmitCast(slot, BuildAimRequest(s.ability, s.Stats));
        TargetingEnded?.Invoke(slot, ok);
        return ok;
    }

    /// <summary>Closes the preview without casting.</summary>
    public void CancelTargeting()
    {
        if (targetingSlot < 0)
            return;
        int slot = targetingSlot;
        EndTargeting(false);
        TargetingEnded?.Invoke(slot, false);
    }

    private void EndTargeting(bool unused)
    {
        targetingSlot = -1;
        previewCast = null;
        for (int i = 0; i < previews.Count; i++)
            previews[i]?.Release();
        previews.Clear();
    }

    protected override void Update()
    {
        base.Update();
        if (!LocalInputEnabled)
        {
            // A copy of a player controlled elsewhere: no previews, no cancel key.
            if (targetingSlot >= 0)
                CancelTargeting();
            return;
        }
        if (targetingSlot >= 0)
            UpdateTargeting();
        if (cancelCastInput != null && cancelCastInput.action != null && cancelCastInput.action.triggered)
            CancelCurrentCast();
    }

    /// <summary>
    /// Closes an open click-to-confirm preview, otherwise cancels the abilities still winding up (see
    /// <see cref="AbilityCaster.CancelCasting"/>). Returns true if anything was cancelled.
    /// </summary>
    public bool CancelCurrentCast()
    {
        if (targetingSlot >= 0)
        {
            CancelTargeting();
            return true;
        }
        return CancelCasting();
    }

    private void EnableCancelInput()
    {
        if (isActiveAndEnabled && cancelCastInput != null && cancelCastInput.action != null)
            cancelCastInput.action.Enable();
    }

    private void OnEnable()
    {
        if (!enabledControllers.Contains(this))
            enabledControllers.Add(this);
        EnableCancelInput();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => enabledControllers.Clear();

    private void UpdateTargeting()
    {
        AbilitySlot s = GetSlot(targetingSlot);
        if (s == null || s.ability == null || !s.IsReady || Entity == null || !Entity.CanCast)
        {
            CancelTargeting();
            return;
        }

        // Aim the preview like a real cast.
        CastRequest r = BuildAimRequest(s.ability, s.Stats);
        previewCast.Target = r.target;
        InitializeAim(previewCast, r);

        previewShapes.Clear();
        List<CastAction> actions = s.ability.actions;
        for (int i = 0; i < actions.Count; i++)
            actions[i]?.GetTelegraphShapes(previewCast, previewShapes);

        Color color = previewColor.a > 0.01f ? previewColor : CombatSettings.Instance.aimPreviewColor;
        while (previews.Count < previewShapes.Count)
            previews.Add(AbilityTelegraph.Show(previewShapes[previews.Count], color));
        for (int i = 0; i < previews.Count; i++)
        {
            if (i < previewShapes.Count)
                previews[i]?.SetShape(previewShapes[i]);
        }

        // Confirm with left click, cancel with right click / Escape.
        if (Time.time - targetingStart < 0.1f)
            return;
        Mouse mouse = Mouse.current;
        Keyboard keyboard = Keyboard.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame)
        {
            pointerClaimFrame = Time.frameCount;
            ConfirmTargeting();
        }
        else if ((mouse != null && mouse.rightButton.wasPressedThisFrame) || (keyboard != null && keyboard.escapeKey.wasPressedThisFrame))
        {
            if (mouse != null && mouse.rightButton.wasPressedThisFrame)
                pointerClaimFrame = Time.frameCount;
            CancelTargeting();
        }
    }

    protected override void OnDisable()
    {
        enabledControllers.Remove(this);
        EndTargeting(false);
        base.OnDisable();
    }

    // ------------------------------------------------------------------ absorption milestones
    /// <summary>
    /// Also refuses a new absorbed ability when the character's absorption milestones are full (one ability per milestone
    /// level reached, see <see cref="AbsorptionMilestones"/>). A stronger copy of an ability it already holds is still accepted.
    /// Characters an <see cref="AbsorptionGate"/> rule keeps out of absorption (e.g. Rune Magic users) refuse every grant.
    /// </summary>
    public override bool CanReceive(AbilityGrant grant)
    {
        if (!base.CanReceive(grant))
            return false;
        if (AbsorptionGate.Blocks(Entity, grant))
            return false;
        AbsorptionMilestones m = AbsorptionMilestones.For(this);
        if (m == null || !m.enabled || IndexOf(grant.ability) >= 0)
            return true;
        return AbsorbedCount < m.CapacityAt(AbsorptionMilestones.LevelOf(this));
    }

    /// <summary>How many absorbed abilities the player holds.</summary>
    public int AbsorbedCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i] != null && slots[i].Grant != null && slots[i].ability != null) n++;
            return n;
        }
    }

    private void RecordAbsorbedLevel(AbilityGrant grant, int index)
    {
        if (grant != null && grant.absorbedAtLevel <= 0)
            grant.absorbedAtLevel = AbsorptionMilestones.LevelOf(this);
    }

    /// <summary>
    /// Removes the <paramref name="count"/> most recently absorbed abilities (highest absorption level, then latest) and
    /// returns their names. Used by the Milestone Regression death penalty.
    /// </summary>
    public List<string> ForgetLatestAbsorbed(int count)
    {
        var lost = new List<string>();
        for (int n = 0; n < count; n++)
        {
            int best = -1;
            for (int i = 0; i < slots.Count; i++)
            {
                AbilitySlot s = slots[i];
                if (s == null || s.Grant == null || s.ability == null) continue;
                if (best < 0) { best = i; continue; }
                AbilityGrant b = slots[best].Grant;
                if (s.Grant.absorbedAtLevel > b.absorbedAtLevel ||
                    (s.Grant.absorbedAtLevel == b.absorbedAtLevel && s.Grant.receivedTime > b.receivedTime))
                    best = i;
            }
            if (best < 0) break;
            lost.Add(slots[best].Grant.Name);
            ClearSlot(best);
        }
        return lost;
    }

    // ------------------------------------------------------------------ saving absorbed abilities
    /// <summary>Save data for every absorbed ability the player holds (store it in your save file).</summary>
    public List<AbilityGrantSaveData> GetAbsorbedAbilities()
    {
        var list = new List<AbilityGrantSaveData>();
        for (int i = 0; i < slots.Count; i++)
        {
            AbilitySlot s = slots[i];
            if (s?.Grant == null || s.ability == null)
                continue;
            AbilityGrantSaveData d = s.Grant.ToSaveData();
            d.slot = i;
            list.Add(d);
        }
        return list;
    }

    /// <summary>Puts saved absorbed abilities back into their slots (abilities are found in the Ability Database).</summary>
    public void RestoreAbsorbedAbilities(IList<AbilityGrantSaveData> data)
    {
        if (data == null)
            return;
        Initialize();
        for (int i = 0; i < data.Count; i++)
        {
            AbilityGrant grant = AbilityGrant.FromSaveData(data[i]);
            if (grant == null || AbsorptionGate.Blocks(Entity, grant))
                continue; // unknown ability, or a character that may not hold absorbed abilities (e.g. a Rune Magic user)
            int slot = data[i].slot;
            if (slot >= 0 && slot < slots.Count && CanUseSlotForGrant(slot))
                GrantInto(slot, grant);
            else
                Receive(grant, out _);
        }
    }
}
