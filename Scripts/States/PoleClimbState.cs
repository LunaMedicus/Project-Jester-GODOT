using Godot;

/// <summary>
/// Vertical pole climbing state.
/// Combines vertical climb and tangential orbit through the single MoveAndSlide() pass,
/// updates pole-facing in PostMoveUpdate, and applies an exit cooldown on all valid exits.
/// </summary>
public partial class PoleClimbState : BaseState
{
    private const float OrbitSpeed = 3.0f;
    private const float JumpOffMultiplier = 1.25f;
    private const float DefaultGrabRadius = 0.7f;
    private const float PoleExitCooldown = 0.25f;

    private Vector3 _poleCenterXZ;
    private float _grabRadius = DefaultGrabRadius;
    private bool _isOrbiting;
    private bool _enteredSuccessfully;
    private float _verticalInput;

    public override void Enter()
    {
        Player.DebugLog("[PoleClimb] Enter");
        _enteredSuccessfully = false;
        _isOrbiting = false;
        _verticalInput = 0f;

        ShapeCast3D poleCheck = Player.PoleCheck;
        poleCheck?.ForceShapecastUpdate();
        if (poleCheck == null || !poleCheck.IsColliding() || poleCheck.GetCollider(0) is not Node3D poleNode)
        {
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        _enteredSuccessfully = true;
        Player.CanUseCoyoteTime = false;
        Player.Velocity = Vector3.Zero;

        Node3D centerNode = poleNode;
        if (poleNode is CollisionObject3D poleCollider)
        {
            int shapeIdx = poleCheck.GetColliderShape(0);
            uint ownerId = poleCollider.ShapeFindOwner(shapeIdx);
            if (poleCollider.ShapeOwnerGetOwner(ownerId) is Node3D shapeNode)
            {
                centerNode = shapeNode;
            }
        }

        _poleCenterXZ = new Vector3(centerNode.GlobalPosition.X, 0f, centerNode.GlobalPosition.Z);
        Vector3 playerXZ = new(Player.GlobalPosition.X, 0f, Player.GlobalPosition.Z);
        float dist = playerXZ.DistanceTo(_poleCenterXZ);
        _grabRadius = dist > 0.25f ? dist : DefaultGrabRadius;

        Vector3 toPole = new(
            _poleCenterXZ.X - Player.GlobalPosition.X,
            0f,
            _poleCenterXZ.Z - Player.GlobalPosition.Z
        );
        if (toPole.LengthSquared() > DirectionThreshold * DirectionThreshold)
        {
            Vector3 rot = Player.Rotation;
            rot.Y = Mathf.Atan2(-toPole.X, -toPole.Z);
            Player.Rotation = rot;
        }
    }

    public override void PhysicsUpdate(double delta)
    {
        ShapeCast3D poleCheck = Player.PoleCheck;
        if (poleCheck == null)
        {
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        poleCheck.ForceShapecastUpdate();
        if (!poleCheck.IsColliding())
        {
            // Exit decision uses _verticalInput cached from the previous PhysicsUpdate tick
            // so world collisions deflecting Velocity.Y cannot suppress a valid top-out.
            if (_verticalInput > 0f)
            {
                Player.DebugLog("[PoleClimb] Reached top of pole");
                Player.Velocity = new Vector3(0f, Player.JumpVelocity * 0.8f, 0f);
            }
            else
            {
                Player.DebugLog("[PoleClimb] Left pole without upward climb");
                Player.Velocity = new Vector3(0f, Mathf.Min(Player.Velocity.Y, 0f), 0f);
            }
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        if (Player.ConsumeJumpBuffer())
        {
            Vector3 jumpDir = Player.GlobalTransform.Basis.Z + Vector3.Up;
            Player.Velocity = jumpDir.Normalized() * Player.JumpVelocity * JumpOffMultiplier;
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        _verticalInput = Input.GetAxis(InputActions.MoveBack, InputActions.MoveForward);
        float orbitInput = Input.GetAxis(InputActions.MoveLeft, InputActions.MoveRight);
        _isOrbiting = !Mathf.IsZeroApprox(orbitInput);

        Vector3 orbitVel = Vector3.Zero;
        if (_isOrbiting && delta > 0d)
        {
            Vector3 offsetXZ = new(
                Player.GlobalPosition.X - _poleCenterXZ.X,
                0f,
                Player.GlobalPosition.Z - _poleCenterXZ.Z
            );

            if (offsetXZ.LengthSquared() < 0.01f)
            {
                offsetXZ = Player.GlobalTransform.Basis.Z * _grabRadius;
            }

            Vector3 posAngleTangent = Vector3.Up.Cross(offsetXZ).Normalized();
            Vector3 camRight = Player.CameraRig?.MovementBasis.X ?? Player.GlobalTransform.Basis.X;
            camRight.Y = 0f;
            float camSign = 1f;
            if (camRight.LengthSquared() > DirectionThreshold * DirectionThreshold)
            {
                float alignment = camRight.Normalized().Dot(posAngleTangent);
                if (Mathf.Abs(alignment) >= 0.1f)
                {
                    camSign = Mathf.Sign(alignment);
                }
            }

            float angle = orbitInput * camSign * OrbitSpeed * (float)delta;
            Vector3 nextOffset = offsetXZ.Rotated(Vector3.Up, angle).Normalized() * _grabRadius;
            Vector3 targetPos = new(
                _poleCenterXZ.X + nextOffset.X,
                Player.GlobalPosition.Y,
                _poleCenterXZ.Z + nextOffset.Z
            );
            orbitVel = (targetPos - Player.GlobalPosition) / (float)delta;
        }

        // Route both vertical climb and tangential orbit through the single MoveAndSlide() pass.
        Player.Velocity = new Vector3(orbitVel.X, _verticalInput * Player.RunSpeed, orbitVel.Z);
    }

    public override void PostMoveUpdate(double delta)
    {
        if (_isOrbiting)
        {
            Vector3 toPole = new(
                _poleCenterXZ.X - Player.GlobalPosition.X,
                0f,
                _poleCenterXZ.Z - Player.GlobalPosition.Z
            );
            if (toPole.LengthSquared() > DirectionThreshold * DirectionThreshold)
            {
                Vector3 rot = Player.Rotation;
                rot.Y = Mathf.Atan2(-toPole.X, -toPole.Z);
                Player.Rotation = rot;
            }
        }

        if (Player.IsOnFloor() && _verticalInput < 0f)
        {
            TransitionToGroundedState();
        }
    }

    public override void Exit()
    {
        if (_enteredSuccessfully)
        {
            Player.PoleGrabCooldown = Mathf.Max(Player.PoleGrabCooldown, PoleExitCooldown);
        }
    }
}
