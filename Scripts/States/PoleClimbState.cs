using Godot;

/// <summary>
/// Vertical pole climbing state.
/// Combines vertical climb and tangential orbit through the single MoveAndSlide() pass,
/// updates pole-facing in PostMoveUpdate, and applies an exit cooldown after every valid entry.
/// </summary>
public partial class PoleClimbState : BaseState
{
    private const float OrbitSpeed = 3.0f;
    private const float JumpOffMultiplier = 1.25f;
    private const float DefaultPlayerRadius = 0.5f;
    private const float MeshSurfaceGap = 0.05f;
    private const float FallbackOrbitRadius = 0.85f;
    private const float DegenerateRadiusThreshold = 0.05f;
    private const float RadialTolerance = 0.02f;
    private const float OrbitAlignmentThreshold = 0.1f;
    private const float PoleExitCooldown = 0.25f;

    private Vector3 _poleCenterXZ;
    private float _grabRadius = FallbackOrbitRadius;
    private bool _isOrbiting;
    private bool _enteredSuccessfully;
    private float _verticalInput;
    private float _orbitSign = 1f;
    private float _poleTopY;
    private bool _hasPoleTopY;
    private CollisionShape3D _boxShapeCol;
    private BoxShape3D _boxShape;
    private float _clearanceMargin;

    public override void Enter()
    {
        Player.DebugLog("[PoleClimb] Enter");
        _enteredSuccessfully = false;
        _isOrbiting = false;
        _verticalInput = 0f;
        _orbitSign = 1f;
        _hasPoleTopY = false;
        _poleTopY = 0f;
        _boxShapeCol = null;
        _boxShape = null;
        _clearanceMargin = DefaultPlayerRadius + MeshSurfaceGap;

        ShapeCast3D poleCheck = Player.PoleCheck;
        if (poleCheck == null)
        {
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        poleCheck.ForceShapecastUpdate();
        if (!poleCheck.IsColliding() || poleCheck.GetCollider(0) is not Node3D poleNode)
        {
            Player.ChangeMoveState(Player.StateAir);
            return;
        }

        _enteredSuccessfully = true;
        // A jump pressed before the grab must not fling the player straight back off.
        Player.ConsumeJumpBuffer();
        Player.CanUseCoyoteTime = false;
        Player.Velocity = Vector3.Zero;

        Node3D centerNode = ResolveShapeCenterNode(poleCheck, poleNode);
        float playerRadius = GetPlayerHorizontalRadius();
        _clearanceMargin = playerRadius + MeshSurfaceGap;
        float minOrbitRadius = FallbackOrbitRadius;
        _poleCenterXZ = new Vector3(centerNode.GlobalPosition.X, 0f, centerNode.GlobalPosition.Z);
        Vector3 playerXZ = new(Player.GlobalPosition.X, 0f, Player.GlobalPosition.Z);
        Vector3 initialOffsetXZ = playerXZ - _poleCenterXZ;
        float dist = initialOffsetXZ.Length();

        if (centerNode is CollisionShape3D colShape)
        {
            _hasPoleTopY = TryComputeShapeTopY(colShape, out _poleTopY);
            if (colShape.Shape is BoxShape3D boxShape)
            {
                _boxShapeCol = colShape;
                _boxShape = boxShape;
                Vector3 initialUnitXZ = dist > DirectionThreshold
                    ? initialOffsetXZ / dist
                    : Vector3.Back;
                minOrbitRadius = ComputeRoundedBoxRayRadiusXZ(colShape, boxShape, initialUnitXZ, _clearanceMargin);
            }
            else if (TryGetShapeHorizontalRadius(colShape, out float shapeRadius))
            {
                minOrbitRadius = shapeRadius + _clearanceMargin;
            }
        }

        _grabRadius = Mathf.Max(dist, minOrbitRadius);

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

        _verticalInput = Input.GetAxis(InputActions.MoveBack, InputActions.MoveForward);

        poleCheck.ForceShapecastUpdate();
        if (!poleCheck.IsColliding())
        {
            // Require pole-top clearance when shape bounds are known so mid-pole contact loss does not pop upward.
            bool reachedPoleTop = !_hasPoleTopY || Player.GlobalPosition.Y >= _poleTopY;
            if (_verticalInput > 0f && reachedPoleTop)
            {
                Player.DebugLog("[PoleClimb] Reached top of pole");
                Player.Velocity = new Vector3(0f, Player.JumpVelocity * 0.8f, 0f);
            }
            else
            {
                Player.DebugLog("[PoleClimb] Left pole without climbing over top");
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

        bool wasOrbiting = _isOrbiting;
        float orbitInput = Input.GetAxis(InputActions.MoveLeft, InputActions.MoveRight);
        _isOrbiting = !Mathf.IsZeroApprox(orbitInput);

        Vector3 offsetXZ = new(
            Player.GlobalPosition.X - _poleCenterXZ.X,
            0f,
            Player.GlobalPosition.Z - _poleCenterXZ.Z
        );
        float currentRadius = offsetXZ.Length();
        Vector3 radialDir = currentRadius >= DegenerateRadiusThreshold
            ? offsetXZ / currentRadius
            : GetFallbackRadialDir();

        bool hasBoxBounds = _boxShapeCol != null && GodotObject.IsInstanceValid(_boxShapeCol) && _boxShape != null;
        float currentDesiredRadius = ComputeDesiredRadius(radialDir);
        bool needsRadialClearance = hasBoxBounds
            ? Mathf.Abs(currentRadius - currentDesiredRadius) > RadialTolerance
            : currentRadius < currentDesiredRadius - RadialTolerance;

        Vector3 orbitVel = Vector3.Zero;
        if ((_isOrbiting || needsRadialClearance) && delta > 0d)
        {
            if (_isOrbiting && !wasOrbiting)
            {
                // Latch sign at orbit onset so held 360-deg circling passes smoothly through radial extremes;
                // inside the alignment deadzone, keep the prior valid _orbitSign rather than snapping to +1.
                Vector3 posAngleTangent = Vector3.Up.Cross(radialDir).Normalized();
                Vector3 camRight = Player.CameraRig?.MovementBasis.X ?? Player.GlobalTransform.Basis.X;
                camRight.Y = 0f;
                if (camRight.LengthSquared() > DirectionThreshold * DirectionThreshold)
                {
                    float alignment = camRight.Normalized().Dot(posAngleTangent);
                    if (Mathf.Abs(alignment) >= OrbitAlignmentThreshold)
                    {
                        _orbitSign = Mathf.Sign(alignment);
                    }
                }
            }

            float dt = (float)delta;
            float angle = _isOrbiting ? orbitInput * _orbitSign * OrbitSpeed * dt : 0f;
            Vector3 nextDir = radialDir.Rotated(Vector3.Up, angle).Normalized();
            float targetRadius = Mathf.MoveToward(currentRadius, ComputeDesiredRadius(nextDir), Player.RunSpeed * dt);
            Vector3 nextOffset = nextDir * targetRadius;
            Vector3 targetPos = new(
                _poleCenterXZ.X + nextOffset.X,
                Player.GlobalPosition.Y,
                _poleCenterXZ.Z + nextOffset.Z
            );
            orbitVel = ((targetPos - Player.GlobalPosition) / dt).LimitLength(Player.RunSpeed);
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
        _boxShapeCol = null;
        _boxShape = null;
        if (_enteredSuccessfully)
        {
            Player.PoleGrabCooldown = Mathf.Max(Player.PoleGrabCooldown, PoleExitCooldown);
        }
    }

    private Vector3 GetFallbackRadialDir()
    {
        Vector3 radialDir = Player.GlobalTransform.Basis.Z;
        radialDir.Y = 0f;
        return radialDir.LengthSquared() > DirectionThreshold * DirectionThreshold
            ? radialDir.Normalized()
            : Vector3.Back;
    }

    private float ComputeDesiredRadius(Vector3 unitWorldDirXZ)
    {
        if (_boxShapeCol != null && GodotObject.IsInstanceValid(_boxShapeCol) && _boxShape != null)
        {
            return ComputeRoundedBoxRayRadiusXZ(_boxShapeCol, _boxShape, unitWorldDirXZ, _clearanceMargin);
        }
        return _grabRadius;
    }

    /// <summary>
    /// Intersects a unit XZ ray with the 2D Minkowski rounded-box footprint (box ⊕ circle(margin)),
    /// maintaining perpendicular capsule clearance across faces, oblique angles, and corners.
    /// Assumes upright or yaw-rotated BoxShape3D orientation in XZ.
    /// </summary>
    private static float ComputeRoundedBoxRayRadiusXZ(
        CollisionShape3D colShape,
        BoxShape3D box,
        Vector3 unitWorldDirXZ,
        float margin)
    {
        Basis shapeBasis = colShape.GlobalTransform.Basis;
        float halfX = box.Size.X * 0.5f * shapeBasis.X.Length();
        float halfZ = box.Size.Z * 0.5f * shapeBasis.Z.Length();
        Vector3 localDir = shapeBasis.Orthonormalized().Inverse() * unitWorldDirXZ;
        Vector2 absDir = new(Mathf.Abs(localDir.X), Mathf.Abs(localDir.Z));
        if (absDir.LengthSquared() < DirectionThreshold * DirectionThreshold)
        {
            return FallbackOrbitRadius;
        }
        absDir = absDir.Normalized();

        if (absDir.X > DirectionThreshold)
        {
            float tx = (halfX + margin) / absDir.X;
            if (tx * absDir.Y <= halfZ)
            {
                return tx;
            }
        }

        if (absDir.Y > DirectionThreshold)
        {
            float tz = (halfZ + margin) / absDir.Y;
            if (tz * absDir.X <= halfX)
            {
                return tz;
            }
        }

        float proj = absDir.X * halfX + absDir.Y * halfZ;
        float disc = proj * proj - (halfX * halfX + halfZ * halfZ - margin * margin);
        return proj + Mathf.Sqrt(Mathf.Max(0f, disc));
    }

    private static Node3D ResolveShapeCenterNode(ShapeCast3D poleCheck, Node3D poleNode)
    {
        if (poleNode is CollisionObject3D poleCollider)
        {
            int shapeIdx = poleCheck.GetColliderShape(0);
            uint ownerId = poleCollider.ShapeFindOwner(shapeIdx);
            if (poleCollider.ShapeOwnerGetOwner(ownerId) is Node3D shapeNode)
            {
                return shapeNode;
            }
        }
        return poleNode;
    }

    private static bool TryComputeShapeTopY(CollisionShape3D colShape, out float topY)
    {
        topY = 0f;
        Basis shapeBasis = colShape.GlobalTransform.Basis;
        switch (colShape.Shape)
        {
            case CylinderShape3D cylinder:
                topY = colShape.GlobalPosition.Y
                    + Mathf.Abs(shapeBasis.Y.Y) * (cylinder.Height * 0.5f)
                    + new Vector2(shapeBasis.X.Y, shapeBasis.Z.Y).Length() * cylinder.Radius;
                return true;
            case CapsuleShape3D capsule:
                // Capsule Height includes both hemispherical caps; Minkowski support = segment half-len + sphere radius.
                topY = colShape.GlobalPosition.Y
                    + Mathf.Abs(shapeBasis.Y.Y) * Mathf.Max(0f, capsule.Height * 0.5f - capsule.Radius)
                    + new Vector3(shapeBasis.X.Y, shapeBasis.Y.Y, shapeBasis.Z.Y).Length() * capsule.Radius;
                return true;
            case BoxShape3D box:
                topY = colShape.GlobalPosition.Y
                    + Mathf.Abs(shapeBasis.X.Y) * (box.Size.X * 0.5f)
                    + Mathf.Abs(shapeBasis.Y.Y) * (box.Size.Y * 0.5f)
                    + Mathf.Abs(shapeBasis.Z.Y) * (box.Size.Z * 0.5f);
                return true;
            case SphereShape3D sphere:
                topY = colShape.GlobalPosition.Y
                    + new Vector3(shapeBasis.X.Y, shapeBasis.Y.Y, shapeBasis.Z.Y).Length() * sphere.Radius;
                return true;
            default:
                return false;
        }
    }

    private float GetPlayerHorizontalRadius()
    {
        if (Player.BodyCollider != null
            && TryGetShapeHorizontalRadius(Player.BodyCollider, out float radius))
        {
            return radius;
        }
        return DefaultPlayerRadius;
    }

    /// <summary>
    /// Computes a conservative horizontal clearance radius for CylinderShape3D, CapsuleShape3D,
    /// and SphereShape3D climbables, accounting for basis tilt and scale. Returns false for other shapes.
    /// </summary>
    private static bool TryGetShapeHorizontalRadius(CollisionShape3D colShape, out float radius)
    {
        radius = 0f;
        Basis shapeBasis = colShape.GlobalTransform.Basis;
        float maxRowXZ = Mathf.Max(
            new Vector3(shapeBasis.X.X, shapeBasis.Y.X, shapeBasis.Z.X).Length(),
            new Vector3(shapeBasis.X.Z, shapeBasis.Y.Z, shapeBasis.Z.Z).Length()
        );
        float axisTiltXZ = new Vector2(shapeBasis.Y.X, shapeBasis.Y.Z).Length();

        switch (colShape.Shape)
        {
            case CylinderShape3D cylinder:
                radius = cylinder.Radius * maxRowXZ + axisTiltXZ * (cylinder.Height * 0.5f);
                return true;
            case CapsuleShape3D capsule:
                radius = capsule.Radius * maxRowXZ + axisTiltXZ * Mathf.Max(0f, capsule.Height * 0.5f - capsule.Radius);
                return true;
            case SphereShape3D sphere:
                radius = sphere.Radius * maxRowXZ;
                return true;
            default:
                return false;
        }
    }
}
