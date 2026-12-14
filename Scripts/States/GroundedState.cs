using Godot;

/// <summary>
/// Shared base for grounded states (Idle and Walk).
/// Centralizes floor checking, grounding gravity, coyote-time reset, jump, and dash transitions.
/// </summary>
public abstract partial class GroundedState : BaseState
{
    public override void Enter()
    {
        Player.CanUseCoyoteTime = false;
        if (Player.Velocity.Y > 0f)
        {
            Player.Velocity = new Vector3(Player.Velocity.X, 0f, Player.Velocity.Z);
        }
    }

    protected bool CheckGroundedTransitions(double delta)
    {
        if (Player.ConsumeJumpBuffer())
        {
            Player.ChangeMoveState(Player.StateJump);
            return true;
        }

        if (Player.DashCooldownTimer <= 0f && Player.ConsumeDashBuffer())
        {
            Player.ChangeMoveState(Player.StateDash);
            return true;
        }

        // Apply slight downward gravity so CharacterBody3D stays snapped to slopes.
        ApplyGravity(delta);
        return false;
    }

    public override void PostMoveUpdate(double delta)
    {
        if (!Player.IsOnFloor())
        {
            Player.CanUseCoyoteTime = true;
            Player.ChangeMoveState(Player.StateAir);
        }
    }
}
