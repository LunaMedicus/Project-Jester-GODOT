using Godot;

/// <summary>
/// Base class for all player states in the movement and action state machines.
/// Supports pre-move PhysicsUpdate (input/velocity) and post-move PostMoveUpdate (collision/floor checks).
/// </summary>
public abstract partial class BaseState : Node
{
    protected const float CharacterRotationSpeed = 10.0f;
    protected const float DirectionThreshold = 0.001f;
    protected const float MaxWallNormalY = 0.3f;
    // Above the stick deadzone so strafing past a pole with slight forward drift does not grab it.
    private const float PoleGrabStickThreshold = 0.35f;

    protected PlayerController Player { get; private set; }

    public virtual void Init(PlayerController player)
    {
        Player = player;
    }

    public virtual void Enter() { }

    /// <summary>Runs before MoveAndSlide(): read inputs, update timers, and set velocity.</summary>
    public virtual void PhysicsUpdate(double delta) { }

    /// <summary>Runs immediately after MoveAndSlide(): inspect current-tick floor and slide collisions.</summary>
    public virtual void PostMoveUpdate(double delta) { }

    public virtual void Exit() { }

    /// <summary>
    /// Returns the camera's horizontal forward unit vector derived from SpringArm's horizontal right axis,
    /// preserving yaw even at steep pitch angles.
    /// </summary>
    protected Vector3 GetCameraForwardXZ()
    {
        if (Player.CameraRig == null)
            return -Player.GlobalTransform.Basis.Z;

        Vector3 camRight = Player.CameraRig.MovementBasis.X;
        camRight.Y = 0f;
        if (camRight.LengthSquared() <= DirectionThreshold * DirectionThreshold)
            return Vector3.Forward;

        return Vector3.Up.Cross(camRight.Normalized());
    }

    /// <summary>
    /// Converts 2D movement input to a camera-relative direction on the XZ plane using the unrolled SpringArm basis.
    /// </summary>
    protected Vector3 GetCameraRelativeDirection(Vector2 inputDir)
    {
        if (inputDir == Vector2.Zero || Player.CameraRig == null)
            return Vector3.Zero;

        Vector3 camRight = Player.CameraRig.MovementBasis.X;
        camRight.Y = 0f;
        if (camRight.LengthSquared() <= DirectionThreshold * DirectionThreshold)
            return Vector3.Zero;

        camRight = camRight.Normalized();
        Vector3 camForward = Vector3.Up.Cross(camRight);

        Vector3 combined = (camForward * -inputDir.Y) + (camRight * inputDir.X);
        return combined.LengthSquared() > 0f ? combined.Normalized() : Vector3.Zero;
    }

    /// <summary>
    /// Acceleration-based air control that preserves excess momentum from dashes, dives, and wall jumps.
    /// </summary>
    protected void ApplyAirMovement(Vector3 direction, double delta)
    {
        if (direction == Vector3.Zero) return;

        float dt = (float)delta;
        float maxAirControlSpeed = Player.RunSpeed * Player.AirSpeedMultiplier;
        Vector2 currentHoriz = new(Player.Velocity.X, Player.Velocity.Z);
        float currentSpeed = currentHoriz.Length();

        if (currentSpeed > maxAirControlSpeed)
        {
            Vector2 desired = new Vector2(direction.X, direction.Z) * currentSpeed;
            Vector2 steered = currentHoriz.MoveToward(desired, Player.AirAcceleration * dt);
            if (steered.LengthSquared() > currentSpeed * currentSpeed)
            {
                steered = steered.Normalized() * currentSpeed;
            }
            Player.Velocity = new Vector3(steered.X, Player.Velocity.Y, steered.Y);
        }
        else
        {
            Vector2 target = new Vector2(direction.X, direction.Z) * maxAirControlSpeed;
            Vector2 next = currentHoriz.MoveToward(target, Player.AirAcceleration * dt);
            Player.Velocity = new Vector3(next.X, Player.Velocity.Y, next.Y);
        }
    }

    protected void ApplyGravity(double delta)
    {
        Player.Velocity = new Vector3(
            Player.Velocity.X,
            Player.Velocity.Y - Player.Gravity * (float)delta,
            Player.Velocity.Z
        );
    }

    protected void ClampHorizontalSpeed()
    {
        Vector2 horiz = new(Player.Velocity.X, Player.Velocity.Z);
        if (horiz.LengthSquared() > Player.MaxSpeed * Player.MaxSpeed)
        {
            horiz = horiz.Normalized() * Player.MaxSpeed;
            Player.Velocity = new Vector3(horiz.X, Player.Velocity.Y, horiz.Y);
        }
    }

    /// <summary>
    /// Smoothly rotates the player root (-Z forward convention) to face a world-space XZ direction.
    /// </summary>
    protected void RotateCharacter(Vector3 direction, double delta)
    {
        if (direction.LengthSquared() <= DirectionThreshold * DirectionThreshold)
            return;

        float targetAngle = Mathf.Atan2(-direction.X, -direction.Z);
        Vector3 rotation = Player.Rotation;
        rotation.Y = Mathf.LerpAngle(rotation.Y, targetAngle, Mathf.Min(1f, CharacterRotationSpeed * (float)delta));
        Player.Rotation = rotation;
    }

    protected bool TryClimbPole()
    {
        if (Player.PoleGrabCooldown > 0f)
            return false;

        ShapeCast3D poleCheck = Player.PoleCheck;
        if (poleCheck == null)
            return false;

        poleCheck.ForceShapecastUpdate();
        if (poleCheck.IsColliding() && Player.GetMoveInput().Y < -PoleGrabStickThreshold)
        {
            Player.DebugLog("[Base] Climb pole");
            Player.ChangeMoveState(Player.StatePoleClimb);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Checks whether both ledge sensors indicate a valid, near-vertical ledge in front of the player.
    /// </summary>
    protected bool TryCheckLedge(out Vector3 wallNormal)
    {
        wallNormal = Vector3.Zero;
        RayCast3D topRay = Player.LedgeTopRay;
        if (topRay == null)
            return false;

        if (!TryGetValidWallNormal(Player.LedgeWallRay, out wallNormal))
            return false;

        topRay.ForceRaycastUpdate();
        return !topRay.IsColliding();
    }

    protected bool TryGrabLedge()
    {
        if (Player.LedgeGrabCooldown > 0f || Player.Velocity.Y >= 0f)
            return false;

        if (!TryCheckLedge(out Vector3 wallNormal))
            return false;

        Player.WallNormal = wallNormal;
        Player.DebugLog("[Base] Grab ledge");
        Player.ChangeMoveState(Player.StateLedgeGrab);
        return true;
    }

    /// <summary>
    /// Force-updates a wall RayCast3D and outputs its hit normal if it hits a near-vertical wall.
    /// </summary>
    protected static bool TryGetValidWallNormal(RayCast3D ray, out Vector3 normal)
    {
        normal = Vector3.Zero;
        if (ray == null)
            return false;

        ray.ForceRaycastUpdate();
        if (!ray.IsColliding())
            return false;

        normal = ray.GetCollisionNormal();
        return Mathf.Abs(normal.Y) < MaxWallNormalY;
    }

    protected bool TryStartWallRun()
    {
        if (Player.WallRunCooldown > 0f || Player.IsOnFloor())
            return false;

        // A standing jump beside a wall must stay a jump; wall-running needs real horizontal speed.
        if (new Vector2(Player.Velocity.X, Player.Velocity.Z).LengthSquared() < Player.WalkSpeed * Player.WalkSpeed)
            return false;

        if (TryGetValidWallNormal(Player.RightWall, out Vector3 rightNormal))
        {
            Player.WallNormal = rightNormal;
            Player.ChangeMoveState(Player.StateWallRun);
            return true;
        }

        if (TryGetValidWallNormal(Player.LeftWall, out Vector3 leftNormal))
        {
            Player.WallNormal = leftNormal;
            Player.ChangeMoveState(Player.StateWallRun);
            return true;
        }

        return false;
    }

    protected void TransitionToGroundedState()
    {
        Player.CanUseCoyoteTime = false;
        if (Player.GetMoveInput() == Vector2.Zero)
            Player.ChangeMoveState(Player.StateIdle);
        else
            Player.ChangeMoveState(Player.StateWalk);
    }
}
