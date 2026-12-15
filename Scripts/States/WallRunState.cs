using Godot;

/// <summary>
/// Wall-running state with directional tangent locking, corner continuity, upward momentum preservation,
/// null-safe sensors, dedicated camera tilt angle, and unified exit cooldown.
/// </summary>
public partial class WallRunState : BaseState
{
    private const float WallExitCooldown = 0.25f;
    private const float WallDiveCooldown = 0.30f;
    private const float WallEntryUpBoost = 0.5f;
    private const float WallDecel = 10.0f;

    private float _directionMultiplier = 1.0f;
    private Vector3 _lastRunDirection = Vector3.Forward;
    private bool _runningOnRightWall;
    private bool _enteredSuccessfully;

    public override void Enter()
    {
        Player.DebugLog("[WallRun] Enter");
        _enteredSuccessfully = false;

        Vector3 wallTangent = Player.WallNormal.Cross(Vector3.Up);
        if (wallTangent.LengthSquared() < DirectionThreshold * DirectionThreshold)
        {
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        _enteredSuccessfully = true;
        Player.CanUseCoyoteTime = false;
        _runningOnRightWall = TryGetValidWallNormal(Player.RightWall, out _);

        // Preserve rising jump momentum; arrest downward falls cleanly without unearned upward pop.
        float entryY = Player.Velocity.Y > 0f
            ? Mathf.Max(Player.Velocity.Y, WallEntryUpBoost)
            : 0f;
        Player.Velocity = new Vector3(Player.Velocity.X, entryY, Player.Velocity.Z);

        wallTangent = wallTangent.Normalized();
        Vector3 camForward = GetCameraForwardXZ();
        _directionMultiplier = wallTangent.Dot(camForward) >= 0f ? 1.0f : -1.0f;
        _lastRunDirection = wallTangent * _directionMultiplier;
    }

    public override void PhysicsUpdate(double delta)
    {
        bool rightColliding = TryGetValidWallNormal(Player.RightWall, out Vector3 rightNormal);
        bool leftColliding = TryGetValidWallNormal(Player.LeftWall, out Vector3 leftNormal);

        if (!rightColliding && !leftColliding)
        {
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        // Preserve active side in corners when both wall rays touch simultaneously.
        bool useRight = (rightColliding && leftColliding) ? _runningOnRightWall : rightColliding;
        _runningOnRightWall = useRight;
        Player.WallNormal = useRight ? rightNormal : leftNormal;

        if (Player.ConsumeJumpBuffer())
        {
            WallJump();
            return;
        }

        if (Player.ConsumeDashBuffer())
        {
            WallDive();
            return;
        }

        ApplyCameraTilt(useRight, !useRight);

        Vector3 velocity = Player.Velocity;
        velocity.Y -= Player.WallRunGravity * (float)delta;

        Vector3 wallTangent = Player.WallNormal.Cross(Vector3.Up);
        if (wallTangent.LengthSquared() > DirectionThreshold * DirectionThreshold
            && Input.IsActionPressed(InputActions.MoveForward))
        {
            Vector3 runDirection = wallTangent.Normalized() * _directionMultiplier;
            // Maintain continuous direction when rounding corners between wall faces.
            if (runDirection.Dot(_lastRunDirection) < 0f)
            {
                _directionMultiplier = -_directionMultiplier;
                runDirection = -runDirection;
            }
            _lastRunDirection = runDirection;

            velocity.X = runDirection.X * Player.WallRunSpeed;
            velocity.Z = runDirection.Z * Player.WallRunSpeed;
            RotateCharacter(runDirection, delta);
        }
        else
        {
            velocity.X = Mathf.MoveToward(velocity.X, 0f, WallDecel * (float)delta);
            velocity.Z = Mathf.MoveToward(velocity.Z, 0f, WallDecel * (float)delta);
        }

        Player.Velocity = velocity;
    }

    public override void PostMoveUpdate(double delta)
    {
        if (Player.IsOnFloor())
        {
            TransitionToGroundedState();
            return;
        }

        int collisionCount = Player.GetSlideCollisionCount();
        for (int i = 0; i < collisionCount; i++)
        {
            if (Player.GetSlideCollision(i).GetNormal().Y < -0.5f)
            {
                Player.ChangeMoveState(Player.StateAir);
                return;
            }
        }
    }

    private void WallJump()
    {
        Vector2 inputDir = Player.GetMoveInput();
        Vector3 inputDirection = GetCameraRelativeDirection(inputDir);

        // Preserve tangential wall-run momentum while pushing outward and upward off the wall.
        Vector3 wallTangent = Player.WallNormal.Cross(Vector3.Up);
        Vector3 tangentialVelocity = Vector3.Zero;
        if (wallTangent.LengthSquared() > DirectionThreshold * DirectionThreshold)
        {
            wallTangent = wallTangent.Normalized();
            Vector3 horizontalVel = new(Player.Velocity.X, 0f, Player.Velocity.Z);
            tangentialVelocity = wallTangent * horizontalVel.Dot(wallTangent);
        }

        Vector3 jumpVelocity = tangentialVelocity
            + (Player.WallNormal * Player.WallJumpForce)
            + (Vector3.Up * Player.JumpVelocity);

        if (inputDirection != Vector3.Zero)
        {
            jumpVelocity.X += inputDirection.X * Player.WallJumpForce * Player.WallJumpInputInfluence;
            jumpVelocity.Z += inputDirection.Z * Player.WallJumpForce * Player.WallJumpInputInfluence;
        }

        Player.Velocity = jumpVelocity;
        ClampHorizontalSpeed();
        PlayerHaptics.Play(PlayerHaptics.WallJump);
        Player.ChangeMoveState(Player.StateAir);
    }

    private void WallDive()
    {
        Player.WallRunCooldown = WallDiveCooldown;
        Vector3 camForward = GetCameraForwardXZ();
        // When looking into the wall, project forward onto the wall plane so the dive always pushes outward.
        if (camForward.Dot(Player.WallNormal) < 0f)
        {
            camForward -= Player.WallNormal * camForward.Dot(Player.WallNormal);
        }

        Vector3 awayDir = camForward + Player.WallNormal * 0.75f;
        awayDir.Y = 0f;
        awayDir = awayDir.LengthSquared() > DirectionThreshold * DirectionThreshold
            ? awayDir.Normalized()
            : Player.WallNormal;

        Player.PendingDiveVelocity = new Vector3(
            awayDir.X * Player.DiveForwardSpeed,
            -Player.DiveVerticalSpeed * 0.5f,
            awayDir.Z * Player.DiveForwardSpeed
        );

        Player.ChangeMoveState(Player.StateDive);
    }

    private void ApplyCameraTilt(bool rightWall, bool leftWall)
    {
        if (Player.CameraRig == null) return;

        float tiltRad = Mathf.DegToRad(Player.CameraRig.WallRunTiltAngle);
        if (rightWall)
            Player.CameraRig.TargetTilt = tiltRad;
        else if (leftWall)
            Player.CameraRig.TargetTilt = -tiltRad;
    }

    public override void Exit()
    {
        if (_enteredSuccessfully)
        {
            Player.WallRunCooldown = Mathf.Max(Player.WallRunCooldown, WallExitCooldown);
        }
        if (Player.CameraRig != null)
        {
            Player.CameraRig.TargetTilt = 0f;
        }
    }
}
