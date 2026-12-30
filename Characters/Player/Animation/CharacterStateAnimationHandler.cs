using UnityEngine;

/// <summary>
/// Drives the Animator parameters of the character's general state, which nothing set before:
/// <list type="bullet">
/// <item><c>IsGrounded</c>, <c>IsFalling</c> (in the air and going down), <c>AirTime</c> (seconds off the ground);</item>
/// <item><c>JumpTrigger</c> when a jump starts, <c>LandTrigger</c> when the character lands after being in the air;</item>
/// <item><c>IsStunned</c> (cannot move but alive), <c>IsDead</c>, <c>DeathTrigger</c> once on death, <c>HitTrigger</c> on
/// every hit that did damage.</item>
/// <item><c>IsSleeping</c> while asleep, <c>IsUnconscious</c> while knocked out (an Animator without IsUnconscious shows
/// the IsDead pose instead, without the DeathTrigger).</item>
/// <item><c>IsTreating</c> while the character applies a treatment to an injury (bandaging, splinting): a kneeling or
/// bandaging pose.</item>
/// </list>
/// Works on every machine that shows the character: the movement states run on every copy in a network session, and the
/// hits and deaths come from the presentation events (<see cref="CombatEntity.DamageFeedback"/>,
/// <see cref="CombatEntity.ReplicatedLifeChanged"/>). Parameters the Animator does not have are skipped.
/// </summary>
public class CharacterStateAnimationHandler
{
    private readonly PlayerAnimationModel model;
    private readonly PlayerMovementModel movementModel;
    private readonly MovementStateMachine machine;
    private readonly PlayerMovementController controller;
    private readonly AvailabilityStateMachine availability;
    private readonly CombatEntity entity;
    private InjuryController injuries;
    private bool injuriesSearched;

    private float airTime;
    private bool wasAirborne;
    private bool deadShown;

    /// <summary>Seconds in the air before a landing counts (small hops over steps do not play a landing).</summary>
    public float MinAirTimeForLanding = 0.25f;

    /// <summary>
    /// A jump clip shorter than the flight used to end in mid-air (the Animator went back to standing or walking before
    /// the character landed). Its last airborne frame is now held until the character touches the ground, then the
    /// rest of the clip (the landing) plays. Falling off a ledge holds the same pose. An Animator with an airborne
    /// state of its own on its first layer (named Fall, Falling, InAir, Air...) does this itself: nothing is held then.
    /// </summary>
    public bool HoldJumpPoseInAir = true;

    /// <summary>
    /// Where the jump clip is held (0-1 of its length): a frame that still looks airborne. A clip that contains its own
    /// landing touches down a little after its middle.
    /// </summary>
    public float JumpHoldAt = 0.45f;

    private int jumpState;        // the Animator state the jump plays in (found after the first jump)
    private int stateAtJump;      // the state before it
    private float sinceJump = -1f;
    private bool holding;
    private float holdTime;

    public CharacterStateAnimationHandler(PlayerAnimationModel model, PlayerMovementModel movementModel, MovementStateMachine machine)
    {
        this.model = model;
        this.movementModel = movementModel;
        this.machine = machine;
        Component anchor = movementModel != null ? (Component)movementModel : model;
        if (anchor != null)
        {
            controller = anchor.GetComponentInParent<PlayerMovementController>();
            if (controller == null) controller = anchor.GetComponentInChildren<PlayerMovementController>(true);
            availability = anchor.GetComponentInParent<AvailabilityStateMachine>();
            if (availability == null) availability = anchor.GetComponentInChildren<AvailabilityStateMachine>(true);
            entity = CombatEntity.Resolve(anchor.gameObject);
        }
    }

    /// <summary>Subscribes to the movement's state changes and the character's hits and deaths.</summary>
    public void Hook(bool on)
    {
        if (machine != null)
        {
            if (on) machine.StateChanged += OnStateChanged;
            else machine.StateChanged -= OnStateChanged;
        }
        if (entity != null)
        {
            if (on)
            {
                entity.DamageFeedback += OnHit;
                entity.Died += OnDied;
                entity.Revived += OnRevived;
                entity.ReplicatedLifeChanged += OnReplicatedLife;
            }
            else
            {
                entity.DamageFeedback -= OnHit;
                entity.Died -= OnDied;
                entity.Revived -= OnRevived;
                entity.ReplicatedLifeChanged -= OnReplicatedLife;
            }
        }
    }

    /// <summary>Every frame: the grounded / falling / stunned parameters.</summary>
    public void Tick(float dt)
    {
        if (model == null)
            return;
        bool swimming = machine != null && machine.CurrentState != null && machine.CurrentState.StateKey == MovementStateMachine.EMovementState.Swimming;
        float vertical = movementModel != null ? movementModel.VerticalVelocity : 0f;
        bool climbing = movementModel != null && movementModel.IsClimbing;
        // On its way up it has left the ground, whatever ledge it passes. Walking on air counts as standing.
        bool grounded = swimming || controller == null ||
                        (!climbing && vertical <= 0.1f && (MovementAnimationHandler.HeldUp(movementModel) || controller.IsGrounded()));
        bool airborne = !grounded;
        if (airborne)
            airTime += dt;
        else
        {
            if (wasAirborne && airTime >= MinAirTimeForLanding)
                model.SetParameterSafe("LandTrigger", true);
            airTime = 0f;
        }
        wasAirborne = airborne;
        HoldJump(airborne, dt);

        model.SetParameterSafe("IsGrounded", grounded);
        model.SetParameterSafe("IsFalling", airborne && vertical < -0.5f);
        model.SetParameterSafe("AirTime", airTime);

        bool dead = entity != null && entity.IsDead;
        bool unconscious = !dead && entity != null && entity.IsUnconscious;
        bool sleeping = !dead && !unconscious && entity != null && entity.IsSleeping;
        bool stunned = !dead && !unconscious && !sleeping && availability != null && !availability.CanMove();
        model.SetParameterSafe("IsStunned", stunned);
        model.SetParameterSafe("IsSleeping", sleeping);
        model.SetParameterSafe("IsTreating", !dead && !unconscious && Treating());
        // Unconscious: its own parameter when the Animator has one, else the death pose (lying down) without the death trigger.
        bool ownDownedPose = model.HasAnimationParameter("IsUnconscious");
        model.SetParameterSafe("IsUnconscious", unconscious);
        model.SetParameterSafe("IsDead", dead || (unconscious && !ownDownedPose));
        if (dead && !deadShown)
            ShowDeath();
        else if (!dead)
            deadShown = false;
    }

    /// <summary>Is the character seen treating an injury (also on the copies other players have of it)?</summary>
    private bool Treating()
    {
        if (!injuriesSearched)
        {
            injuriesSearched = true;
            injuries = entity != null ? InjuryController.For(entity) : null;
        }
        return injuries != null && injuries.ShowsTreating;
    }

    private void OnStateChanged(MovementStateMachine.EMovementState from, MovementStateMachine.EMovementState to)
    {
        if (model != null && to == MovementStateMachine.EMovementState.Jumping)
        {
            model.SetParameterSafe("JumpTrigger", true);
            Animator anim = model.Anim;
            stateAtJump = anim != null && anim.isActiveAndEnabled ? anim.GetCurrentAnimatorStateInfo(0).fullPathHash : 0;
            sinceJump = 0f;
        }
    }

    /// <summary>Keeps the jump's airborne pose while the character is in the air (see <see cref="HoldJumpPoseInAir"/>).</summary>
    private void HoldJump(bool airborne, float dt)
    {
        Animator anim = model.Anim;
        if (!HoldJumpPoseInAir || anim == null || !anim.isActiveAndEnabled || anim.runtimeAnimatorController == null || anim.layerCount == 0)
            return;
        if (HasAirState(anim))
        {
            holding = false;
            return;
        }
        bool dead = entity != null && entity.IsDead;
        AnimatorStateInfo cur = anim.GetCurrentAnimatorStateInfo(0);

        // Find the jump's state: the one the Animator goes to just after the jump started.
        if (sinceJump >= 0f)
        {
            sinceJump += dt;
            // A jump is a one-shot clip: a looping state reached first (idle, a run blend) is not it.
            if (anim.IsInTransition(0))
            {
                AnimatorStateInfo next = anim.GetNextAnimatorStateInfo(0);
                if (next.fullPathHash != stateAtJump && !next.loop) { jumpState = next.fullPathHash; sinceJump = -1f; }
            }
            else if (cur.fullPathHash != stateAtJump && !cur.loop) { jumpState = cur.fullPathHash; sinceJump = -1f; }
            if (sinceJump > 0.5f) sinceJump = -1f; // the jump has no state of its own
        }

        // Only a plain jump or fall: a dash, a roll, swimming or an attack in the air play their own animations.
        MovementStateMachine.EMovementState state = machine != null && machine.CurrentState != null ? machine.CurrentState.StateKey : MovementStateMachine.EMovementState.Jumping;
        bool ownAnimation = state == MovementStateMachine.EMovementState.Dashing || state == MovementStateMachine.EMovementState.Rolling ||
                            state == MovementStateMachine.EMovementState.Swimming || model.IsAttacking || model.IsDashing || model.IsRolling;
        bool climbing = movementModel != null && movementModel.IsClimbing;
        if (!airborne || dead || climbing || jumpState == 0 || ownAnimation)
        {
            holding = false;
            return;
        }
        if (holding)
        {
            anim.Play(jumpState, 0, holdTime);
            return;
        }
        if (cur.fullPathHash == jumpState)
        {
            if (cur.loop) return; // a looping air state needs no help
            bool leaving = anim.IsInTransition(0) && !IsAirState(anim.GetNextAnimatorStateInfo(0)) && anim.GetNextAnimatorStateInfo(0).fullPathHash != jumpState;
            if (leaving || cur.normalizedTime >= JumpHoldAt)
            {
                holding = true;
                holdTime = Mathf.Min(cur.normalizedTime, JumpHoldAt);
                anim.Play(jumpState, 0, holdTime);
            }
            return;
        }
        // Left the jump (or never entered it: walked off a ledge) while still in the air, into a ground state.
        if (IsAirState(cur) || (anim.IsInTransition(0) && IsAirState(anim.GetNextAnimatorStateInfo(0))))
            return;
        if (airTime > 0.3f)
        {
            holding = true;
            holdTime = JumpHoldAt;
            anim.CrossFade(jumpState, 0.15f, 0, holdTime);
        }
    }

    /// <summary>Names of a state that shows the character in the air.</summary>
    public static readonly string[] AirStateNames =
        { "Fall", "Falling", "InAir", "In Air", "Air", "Fall Loop", "Falling Loop", "FallLoop", "Airborne" };

    private RuntimeAnimatorController airStateSearched; // the controller the answer below is for
    private bool airStateFound;

    /// <summary>Does the Animator have an airborne state of its own (see <see cref="AirStateNames"/>)?</summary>
    private bool HasAirState(Animator anim)
    {
        RuntimeAnimatorController c = anim.runtimeAnimatorController;
        if (ReferenceEquals(c, airStateSearched))
            return airStateFound;
        airStateSearched = c;
        airStateFound = false;
        foreach (string state in AirStateNames)
            airStateFound |= anim.HasState(0, Animator.StringToHash(state));
        return airStateFound;
    }

    // An airborne state found by its tag (a blend inside a state machine, another name).
    private static bool IsAirState(AnimatorStateInfo s) => s.IsTag("Air") || s.IsTag("Fall") || s.IsTag("InAir");

    private void OnHit(DamageInfo info)
    {
        if (model == null || entity == null || entity.IsDead || info.amount <= 0f)
            return;
        model.SetParameterSafe("HitTrigger", true);
    }

    private void OnDied(CombatEntity killer) => ShowDeath();

    private void OnRevived() => deadShown = false;

    private void OnReplicatedLife(bool dead)
    {
        if (dead) ShowDeath();
        else deadShown = false;
    }

    private void ShowDeath()
    {
        if (deadShown || model == null)
            return;
        deadShown = true;
        model.SetParameterSafe("IsDead", true);
        model.SetParameterSafe("DeathTrigger", true);
    }
}
