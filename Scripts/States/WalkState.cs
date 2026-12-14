using Godot;

/// <summary>
/// Grounded locomotion state supporting analog stick scaling and walk/run toggle.
/// </summary>
public partial class WalkState : GroundedState
{
    private const float MaxStickStrength = 1.0f;

    public override void Enter()
    {
        base.Enter();
        Player.DebugLog("[Walk] Enter");
    }

    public override void PhysicsUpdate(double delta)
    {
        if (CheckGroundedTransitions(delta))
            return;

        Vector2 inputDir = Player.GetMoveInput();
        if (inputDir == Vector2.Zero)
        {
            Player.ChangeMoveState(Player.StateIdle);
            return;
        }

        Vector3 direction = GetCameraRelativeDirection(inputDir);
        float stickStrength = Mathf.Min(inputDir.Length(), MaxStickStrength);
        float targetBaseSpeed = Input.IsActionPressed(InputActions.Walk) ? Player.WalkSpeed : Player.RunSpeed;
        float targetSpeed = targetBaseSpeed * stickStrength;

        Player.Velocity = new Vector3(
            direction.X * targetSpeed,
            Player.Velocity.Y,
            direction.Z * targetSpeed
        );

        ClampHorizontalSpeed();
        RotateCharacter(direction, delta);
    }
}
