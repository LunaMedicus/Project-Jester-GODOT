using Godot;

/// <summary>
/// Ground roll / slide state preserving landing or dash momentum and supporting slide-hop jumps.
/// </summary>
public partial class DiveRollState : BaseState
{
    private const float MomentumThreshold = 0.1f;
    private const float LandingSpeedRetention = 0.6f;

    private double _timer;
    private Vector3 _slideDirection;

    public override void Enter()
    {
        Player.DebugLog("[DiveRoll] Enter");
        Player.CanUseCoyoteTime = false;
        _timer = Player.DiveRollDuration;

        Vector2 inputDir = Player.GetMoveInput();
        _slideDirection = GetCameraRelativeDirection(inputDir);

        Vector3 horizontalVelocity = new(Player.Velocity.X, 0f, Player.Velocity.Z);
        float landingSpeed = horizontalVelocity.Length();

        if (_slideDirection == Vector3.Zero)
        {
            _slideDirection = landingSpeed > MomentumThreshold
                ? horizontalVelocity / landingSpeed
                : GetCameraForwardXZ();
        }

        float finalSpeed = Mathf.Clamp(
            Mathf.Max(Player.DiveRollSpeed, landingSpeed * LandingSpeedRetention),
            0f,
            Player.MaxSpeed
        );

        Player.Velocity = new Vector3(
            _slideDirection.X * finalSpeed,
            Player.Velocity.Y,
            _slideDirection.Z * finalSpeed
        );
        RotateCharacter(_slideDirection, 1.0);
    }

    public override void PhysicsUpdate(double delta)
    {
        _timer -= delta;

        if (Player.IsOnFloor() && Player.ConsumeJumpBuffer())
        {
            Player.ChangeMoveState(Player.StateJump);
            return;
        }

        float dt = (float)delta;
        Vector2 inputDir = Player.GetMoveInput();
        if (inputDir != Vector2.Zero)
        {
            Vector3 controlDir = GetCameraRelativeDirection(inputDir);
            Player.Velocity += new Vector3(
                controlDir.X * Player.RollControlStrength * dt,
                0f,
                controlDir.Z * Player.RollControlStrength * dt
            );
        }

        ClampHorizontalSpeed();

        Vector3 velocity = Player.Velocity;
        velocity.Y -= Player.Gravity * dt;
        velocity.X = Mathf.MoveToward(velocity.X, 0f, Player.RollFriction * dt);
        velocity.Z = Mathf.MoveToward(velocity.Z, 0f, Player.RollFriction * dt);
        Player.Velocity = velocity;
    }

    public override void PostMoveUpdate(double delta)
    {
        if (!Player.IsOnFloor())
        {
            Player.CanUseCoyoteTime = true;
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        if (_timer <= 0d)
        {
            TransitionToGroundedState();
        }
    }
}
