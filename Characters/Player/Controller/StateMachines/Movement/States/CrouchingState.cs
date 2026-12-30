using UnityEngine;

public class CrouchingState : MovementState
{
    public CrouchingState(MovementContext context, MovementStateMachine.EMovementState estate) : base(context, estate)
    {
        MovementContext Context = context;
    }

    public override void EnterState()
    {
        Context.MovementModel.CurrentSpeed = GetCrouchingSpeed();

        BeginStaminaDrain(Context.MovementModel.AmountOfCrouchStaminaCost);
    }

    public override void ExitState()
    {
        EndStaminaDrain();
    }

    public override void UpdateState()
    {
        // Every step: a slow, a root, a haste potion or tiredness that begins or ends on the way counts at once.
        Context.MovementModel.CurrentSpeed = GetCrouchingSpeed();
        MovePlayer();
        TickStaminaDrain(Context.MovementModel.AmountOfCrouchStaminaCost);
    }

    public override MovementStateMachine.EMovementState GetNextState()
    {
        if (TriggeredJump()) return MovementStateMachine.EMovementState.Jumping;
        if (TriggeredDash()) return MovementStateMachine.EMovementState.Dashing;
        if (TriggeredRoll()) return MovementStateMachine.EMovementState.Rolling;
        if (TriggeredSprint()) return MovementStateMachine.EMovementState.Running;

        if (!HasMoveInput())
            return MovementStateMachine.EMovementState.Idle;

        if (!HasStaminaForAction(Context.MovementModel.AmountOfCrouchStaminaCost) ||
            !Context.Input.Crouch)
            return MovementStateMachine.EMovementState.Walking;

        return StateKey;
    }

    public override void OnTriggerEnter(Collider other) { }
    public override void OnTriggerStay(Collider other) { }
    public override void OnTriggerExit(Collider other) { }
    public override void LateUpdateState() { }
}
