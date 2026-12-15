using Godot;

/// <summary>
/// Aerial dive state. Lunges forward and downward; evaluates post-move collisions for immediate bonk or roll landing.
/// </summary>
public partial class DiveState : BaseState
{
    private const float MinMomentumThreshold = 0.1f;
    private const float BonkVelocityMultiplier = 0.2f;
    /// <summary>Dive bonk tolerates slightly steeper obstacle faces (0.5) than runnable walls (BaseState.MaxWallNormalY = 0.3).</summary>
    private const float MaxBonkSurfaceNormalY = 0.5f;

    private double _diveElapsedTime;

    public override void Enter()
    {
        Player.DebugLog("[Dive] Enter");
        Player.CanUseCoyoteTime = false;
        _diveElapsedTime = 0d;

        if (Player.PendingDiveVelocity.HasValue)
        {
            Vector3 pending = Player.PendingDiveVelocity.Value;
            Player.PendingDiveVelocity = null;
            Player.Velocity = pending;
            RotateCharacter(new Vector3(pending.X, 0f, pending.Z), 1.0);
            return;
        }

        Vector3 diveDirection = CalculateDiveDirection();
        Player.Velocity = new Vector3(
            diveDirection.X * Player.DiveForwardSpeed,
            -Player.DiveVerticalSpeed,
            diveDirection.Z * Player.DiveForwardSpeed
        );
        RotateCharacter(diveDirection, 1.0);
    }

    public override void PhysicsUpdate(double delta)
    {
        _diveElapsedTime += delta;

        ApplyGravity(delta);
        ApplyDiveAirControl(delta);
        ClampHorizontalSpeed();

        if (TryGrabLedge())
            return;

        TryStartWallRun();
    }

    public override void PostMoveUpdate(double delta)
    {
        if (TryBonk())
            return;

        TryLand();
    }

    private Vector3 CalculateDiveDirection()
    {
        Vector2 inputDir = Player.GetMoveInput();
        Vector3 diveDir = GetCameraRelativeDirection(inputDir);
        if (diveDir != Vector3.Zero)
            return diveDir;

        Vector3 horizontalVelocity = new(Player.Velocity.X, 0f, Player.Velocity.Z);
        if (horizontalVelocity.LengthSquared() > MinMomentumThreshold * MinMomentumThreshold)
            return horizontalVelocity.Normalized();

        return GetCameraForwardXZ();
    }

    private void ApplyDiveAirControl(double delta)
    {
        Vector2 inputDir = Player.GetMoveInput();
        if (inputDir == Vector2.Zero) return;

        Vector3 controlDir = GetCameraRelativeDirection(inputDir);
        Player.Velocity += new Vector3(
            controlDir.X * Player.DiveAirControlStrength * (float)delta,
            0f,
            controlDir.Z * Player.DiveAirControlStrength * (float)delta
        );
    }

    private bool TryBonk()
    {
        if (Player.IsOnFloor())
            return false;

        int collisionCount = Player.GetSlideCollisionCount();
        for (int i = 0; i < collisionCount; i++)
        {
            KinematicCollision3D collision = Player.GetSlideCollision(i);
            if (Mathf.Abs(collision.GetNormal().Y) < MaxBonkSurfaceNormalY)
            {
                Player.DebugLog("[Dive] Bonk");
                PlayerHaptics.Play(PlayerHaptics.DiveBonk);
                Player.Velocity = new Vector3(
                    Player.Velocity.X * BonkVelocityMultiplier,
                    0f,
                    Player.Velocity.Z * BonkVelocityMultiplier
                );
                Player.ChangeMoveState(Player.StateAir);
                return true;
            }
        }

        return false;
    }

    private void TryLand()
    {
        if (!Player.IsOnFloor())
            return;

        if (_diveElapsedTime < Player.MinDiveTimeForRoll)
        {
            TransitionToGroundedState();
            return;
        }

        // Always consume buffered dash once roll-eligible so holding dash never leaks a buffered press.
        bool bufferedDash = Player.ConsumeDashBuffer();
        bool wantRoll = Input.IsActionPressed(InputActions.Dash) || bufferedDash;

        if (wantRoll)
        {
            Player.DebugLog("[Dive] Roll");
            Player.ChangeMoveState(Player.StateDiveRoll);
            return;
        }

        TransitionToGroundedState();
    }
}
