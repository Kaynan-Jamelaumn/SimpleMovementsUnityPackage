using UnityEngine;
using UnityEngine.InputSystem;

public class WalkingState : MovementState
{
    public WalkingState(MovementContext context, MovementStateMachine.EMovementState estate) : base(context, estate)
    {
        MovementContext Context = context;
    }
    public override void EnterState()
    {
        Context.MovementModel.CurrentSpeed = GetBaseSpeed();
    }
    public override void ExitState()

    {
    }
    public override void UpdateState()
    {
        // Every step: a slow, a root, a haste potion or tiredness that begins or ends on the way counts at once.
        Context.MovementModel.CurrentSpeed = GetBaseSpeed();
        MovePlayer();

    }
    public override
    MovementStateMachine.EMovementState GetNextState()
    {
        if (TriggeredJump()) return MovementStateMachine.EMovementState.Jumping;
        if (TriggeredDash()) return MovementStateMachine.EMovementState.Dashing;
        if (TriggeredRoll()) return MovementStateMachine.EMovementState.Rolling;
        if (!IsMoving()) return MovementStateMachine.EMovementState.Idle;
        if (TriggeredSprint()) return MovementStateMachine.EMovementState.Running;
        if (TriggeredCrouch()) return MovementStateMachine.EMovementState.Crouching;


        return StateKey;
    }

    public override void OnTriggerEnter(Collider other) { }
    public override void OnTriggerStay(Collider other) { }
    public override void OnTriggerExit(Collider other) { }
    public override void LateUpdateState() { }


}