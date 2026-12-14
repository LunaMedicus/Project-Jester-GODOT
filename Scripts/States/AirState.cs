using Godot;

/// <summary>
/// Falling air state supporting coyote time, air control, dive, pole climb, wall run, and ledge grab.
/// </summary>
public partial class AirState : BaseState
{
    public override void Enter()
    {
        Player.DebugLog("[Air] Enter");
        Player.TimeSinceGrounded = 0f;
    }

    public override void PhysicsUpdate(double delta)
    {
        Player.TimeSinceGrounded += (float)delta;

        if (TryJumpWithCoyoteTime())
            return;

        if (Player.ConsumeDashBuffer())
        {
            Player.ChangeMoveState(Player.StateDive);
            return;
        }

        if (TryClimbPole())
            return;

        if (TryGrabLedge())
            return;

        if (TryStartWallRun())
            return;

        ApplyGravity(delta);

        Vector2 inputDir = Player.GetMoveInput();
        Vector3 direction = GetCameraRelativeDirection(inputDir);
        if (direction != Vector3.Zero)
        {
            RotateCharacter(direction, delta);
            ApplyAirMovement(direction, delta);
        }

        ClampHorizontalSpeed();
    }

    public override void PostMoveUpdate(double delta)
    {
        if (Player.IsOnFloor())
        {
            TransitionToGroundedState();
        }
    }

    private bool TryJumpWithCoyoteTime()
    {
        bool canCoyoteJump = Player.CanUseCoyoteTime
            && Player.TimeSinceGrounded <= Player.CoyoteTime
            && Player.ConsumeJumpBuffer();

        if (!canCoyoteJump)
            return false;

        Player.DebugLog("[Air] Coyote jump");
        Player.CanUseCoyoteTime = false;
        Player.ChangeMoveState(Player.StateJump);
        return true;
    }
}
