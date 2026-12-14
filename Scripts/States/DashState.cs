using Godot;

/// <summary>
/// Horizontal ground dash with slide-hop transition to DiveRoll and floor-aware post-move exits.
/// </summary>
public partial class DashState : BaseState
{
    private double _timer;

    public override void Enter()
    {
        Player.DebugLog("[Dash] Enter");
        _timer = Player.DashDuration;
        Player.CanUseCoyoteTime = false;

        Vector2 inputDir = Player.GetMoveInput();
        Vector3 dashDir = GetCameraRelativeDirection(inputDir);
        if (dashDir == Vector3.Zero)
        {
            dashDir = GetCameraForwardXZ();
        }

        Player.Velocity = new Vector3(dashDir.X * Player.DashSpeed, 0f, dashDir.Z * Player.DashSpeed);
        RotateCharacter(dashDir, 1.0);
    }

    public override void PhysicsUpdate(double delta)
    {
        _timer -= delta;

        if (!Player.IsOnFloor())
        {
            ApplyGravity(delta);
        }

        ClampHorizontalSpeed();

        if (Player.IsOnFloor() && Player.ConsumeDashBuffer())
        {
            Player.DebugLog("[Dash] Slide hop -> DiveRoll");
            Player.ChangeMoveState(Player.StateDiveRoll);
        }
    }

    public override void PostMoveUpdate(double delta)
    {
        if (_timer > 0d) return;

        if (Player.IsOnFloor())
        {
            TransitionToGroundedState();
        }
        else
        {
            Player.CanUseCoyoteTime = true;
            Player.ChangeMoveState(Player.StateAir);
        }
    }

    public override void Exit()
    {
        Player.DashCooldownTimer = Player.DashCooldown;
    }
}
