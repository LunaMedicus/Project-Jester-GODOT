using Godot;

/// <summary>
/// Ledge hang state using Godot's -Z forward convention.
/// Aligns player facing into the wall on enter and applies exit cooldown after every valid entry.
/// </summary>
public partial class LedgeGrabState : BaseState
{
    private const float ClimbUpForce = 1.5f;
    private const float MinClimbUpSpeed = 8.0f;
    private const float LedgeExitCooldown = 0.25f;
    // Half tilt, so stick drift or snap-back cannot climb or drop by accident.
    private const float StickThreshold = 0.5f;

    private bool _enteredSuccessfully;

    public override void Enter()
    {
        Player.DebugLog("[LedgeGrab] Enter");
        _enteredSuccessfully = false;

        if (!TryCheckLedge(out Vector3 wallNormal))
        {
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        _enteredSuccessfully = true;
        // A jump pressed before the grab must not fling the player straight back off.
        Player.ConsumeJumpBuffer();
        Player.WallNormal = wallNormal;
        Player.CanUseCoyoteTime = false;
        Player.Velocity = Vector3.Zero;

        Vector3 intoWall = new(-wallNormal.X, 0f, -wallNormal.Z);
        if (intoWall.LengthSquared() > DirectionThreshold * DirectionThreshold)
        {
            Vector3 rot = Player.Rotation;
            rot.Y = Mathf.Atan2(-intoWall.X, -intoWall.Z);
            Player.Rotation = rot;
        }
    }

    public override void PhysicsUpdate(double delta)
    {
        if (!TryCheckLedge(out _))
        {
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        Player.Velocity = Vector3.Zero;

        // 1. Climb Up (-Z is forward onto the ledge)
        float stickY = Player.GetMoveInput().Y;
        if (stickY < -StickThreshold)
        {
            Player.ConsumeJumpBuffer();
            Vector3 climbDir = -Player.GlobalTransform.Basis.Z + (Vector3.Up * ClimbUpForce);
            Player.Velocity = climbDir.Normalized() * Mathf.Max(Player.JumpVelocity, MinClimbUpSpeed);
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        // 2. Drop Down
        if (stickY > StickThreshold)
        {
            Player.ConsumeJumpBuffer();
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        // 3. Jump Back (+Z is backward away from the wall)
        if (Player.ConsumeJumpBuffer())
        {
            Vector3 jumpDir = Player.GlobalTransform.Basis.Z + Vector3.Up;
            Player.Velocity = jumpDir.Normalized() * Player.JumpVelocity;
            Player.ChangeMoveState(Player.StateAir);
        }
    }

    public override void Exit()
    {
        if (_enteredSuccessfully)
        {
            Player.LedgeGrabCooldown = Mathf.Max(Player.LedgeGrabCooldown, LedgeExitCooldown);
        }
    }
}
