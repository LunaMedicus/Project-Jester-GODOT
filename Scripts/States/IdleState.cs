using Godot;

/// <summary>
/// Grounded idle state. Transitions to Walk, Jump, Dash, or Air based on state/input.
/// </summary>
public partial class IdleState : GroundedState
{
    public override void Enter()
    {
        base.Enter();
        Player.DebugLog("[Idle] Enter");
        Player.Velocity = new Vector3(0f, Player.Velocity.Y, 0f);
    }

    public override void PhysicsUpdate(double delta)
    {
        if (CheckGroundedTransitions(delta))
            return;

        if (Player.GetMoveInput() != Vector2.Zero)
        {
            Player.ChangeMoveState(Player.StateWalk);
        }
    }
}
