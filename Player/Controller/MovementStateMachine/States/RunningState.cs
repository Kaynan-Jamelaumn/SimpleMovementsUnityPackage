using UnityEngine;

public class RunningState : MovementState
{
    public RunningState(MovementContext context, MovementStateMachine.EMovementState estate) : base(context, estate)
    {
        MovementContext Context = context;
    }
    public override void EnterState()
    {
        Context.MovementModel.CurrentSpeed = GetRunningSpeed();

        BeginStaminaDrain(Context.MovementModel.AmountOfSprintStaminaCost);
    }
    public override void ExitState()
    {
        EndStaminaDrain();
    }
    public override void UpdateState()
    {
        // Every step: a slow, a root, a haste potion or tiredness that begins or ends on the way counts at once.
        Context.MovementModel.CurrentSpeed = GetRunningSpeed();
        MovePlayer();
        TickStaminaDrain(Context.MovementModel.AmountOfSprintStaminaCost);
    }
    public override
    MovementStateMachine.EMovementState GetNextState()
    {
        if (TriggeredJump()) return MovementStateMachine.EMovementState.Jumping;
        if (TriggeredDash()) return MovementStateMachine.EMovementState.Dashing;
        if (TriggeredRoll()) return MovementStateMachine.EMovementState.Rolling;
        if (TriggeredCrouch()) return MovementStateMachine.EMovementState.Crouching;

        if (!HasMoveInput())
            return MovementStateMachine.EMovementState.Idle;
        if (!HasStaminaForAction(Context.MovementModel.AmountOfSprintStaminaCost) || !Context.Input.Sprint ||
            !Context.BodyAllows(BodyAction.Sprint))
           return MovementStateMachine.EMovementState.Walking;


        return StateKey;
    }
    public override void OnTriggerEnter(Collider other) { }
    public override void OnTriggerStay(Collider other) { }
    public override void OnTriggerExit(Collider other) { }
    public override void LateUpdateState() { }


}
