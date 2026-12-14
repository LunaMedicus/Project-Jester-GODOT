using Godot;

/// <summary>
/// Ascending jump state with variable jump height and seamless transition to air, wall run, pole climb, or dive.
/// </summary>
public partial class JumpState : BaseState
{
    private const float JumpCutMultiplier = 0.5f;

    private bool _jumpCutApplied;

    public override void Enter()
    {
        Player.DebugLog("[Jump] Enter");
        Player.CanUseCoyoteTime = false;
        // A buffered press already released gets a full jump, not a first-tick short hop.
        _jumpCutApplied = !Input.IsActionPressed(InputActions.Jump);

        Player.Velocity = new Vector3(Player.Velocity.X, Player.JumpVelocity, Player.Velocity.Z);
    }

    public override void PhysicsUpdate(double delta)
    {
        if (Player.ConsumeDashBuffer())
        {
            Player.ChangeMoveState(Player.StateDive);
            return;
        }

        if (!_jumpCutApplied && !Input.IsActionPressed(InputActions.Jump) && Player.Velocity.Y > 0f)
        {
            _jumpCutApplied = true;
            Player.Velocity = new Vector3(
                Player.Velocity.X,
                Player.Velocity.Y * JumpCutMultiplier,
                Player.Velocity.Z
            );
        }

        ApplyGravity(delta);

        Vector2 inputDir = Player.GetMoveInput();
        Vector3 direction = GetCameraRelativeDirection(inputDir);
        if (direction != Vector3.Zero)
        {
            RotateCharacter(direction, delta);
            ApplyAirMovement(direction, delta);
        }

        ClampHorizontalSpeed();

        if (TryClimbPole())
            return;

        if (Player.Velocity.Y < 0f)
        {
            Player.ChangeMoveState(Player.StateAir);
        }
    }

    public override void PostMoveUpdate(double delta)
    {
        if (TryStartWallRun())
            return;

        if (Player.Velocity.Y <= 0f && Player.IsOnFloor())
        {
            TransitionToGroundedState();
        }
    }
}
