using Godot;

/// <summary>
/// Upper-body attack state that throws a card projectile toward the camera's aimed point,
/// pulling the spawn point clear of flush front walls.
/// </summary>
public partial class AttackState : BaseState
{
    private const float AttackDuration = 0.2f;
    private const float RaycastDistance = 1000.0f;
    private const float CardSpinMagnitude = 20.0f;
    private const float SpawnWallClearance = 0.08f;
    private const float ChestHeightOffset = 0.45f;
    private const float AimRayEyeOffset = 0.25f;
    private const uint AimCollisionMask = (1u << 0) | (1u << 2); // World + Enemies
    private static readonly StringName ProjectileContainerGroup = "ProjectileContainer";

    private double _attackTimer;
    private bool _queuedFollowup;
    private PhysicsRayQueryParameters3D _aimQuery;
    private PhysicsRayQueryParameters3D _spawnClearanceQuery;

    public override void Init(PlayerController player)
    {
        base.Init(player);
        var exclude = new Godot.Collections.Array<Rid> { player.GetRid() };
        _aimQuery = new PhysicsRayQueryParameters3D
        {
            CollisionMask = AimCollisionMask,
            CollideWithAreas = false,
            CollideWithBodies = true,
            Exclude = exclude
        };
        _spawnClearanceQuery = new PhysicsRayQueryParameters3D
        {
            CollisionMask = AimCollisionMask,
            CollideWithAreas = false,
            CollideWithBodies = true,
            Exclude = exclude
        };
    }

    public override void Enter()
    {
        Player.DebugLog("[Attack] Enter");
        if (Player.CardScene == null || !TrySpawnAndLaunchCard())
        {
            Player.ChangeActionState(Player.StateActionIdle);
            return;
        }

        _attackTimer = AttackDuration;
    }

    public override void PhysicsUpdate(double delta)
    {
        if (Player.ConsumeAttackBuffer())
        {
            _queuedFollowup = true;
        }

        _attackTimer -= delta;
        if (_attackTimer <= 0d)
        {
            if (_queuedFollowup)
            {
                Player.RestartActionState();
                return;
            }
            Player.ChangeActionState(Player.StateActionIdle);
        }
    }

    public override void Exit()
    {
        _queuedFollowup = false;
    }

    private bool TrySpawnAndLaunchCard()
    {
        Node3D handMarker = SelectHandSpawnPoint();
        if (handMarker == null) return false;

        Vector3 spawnPos = ResolveSafeSpawnPosition(handMarker.GlobalPosition);
        Vector3 aimDirection = CalculateAimDirection(spawnPos);
        Vector3 up = Mathf.Abs(aimDirection.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;

        CardProjectile card = Player.CardScene.Instantiate<CardProjectile>();
        card.TopLevel = true;
        card.Transform = new Transform3D(Basis.LookingAt(aimDirection, up), spawnPos);
        card.LinearVelocity = aimDirection * card.LaunchSpeed;
        card.AngularVelocity = new Vector3(GD.Randf(), GD.Randf(), 0f) * CardSpinMagnitude;

        Node parent = Player.GetTree().GetFirstNodeInGroup(ProjectileContainerGroup)
            ?? Player.GetTree().CurrentScene
            ?? Player.GetTree().Root;
        parent.CallDeferred(Node.MethodName.AddChild, card);

        Player.NotifyCardThrown();
        return true;
    }

    private Vector3 ResolveSafeSpawnPosition(Vector3 desiredPos)
    {
        Vector3 chestOrigin = Player.GlobalPosition + new Vector3(0f, ChestHeightOffset, 0f);
        Vector3 toHand = desiredPos - chestOrigin;
        float distSq = toHand.LengthSquared();
        if (distSq < 0.0001f) return desiredPos;

        _spawnClearanceQuery.From = chestOrigin;
        _spawnClearanceQuery.To = desiredPos;
        var hit = Player.GetWorld3D().DirectSpaceState.IntersectRay(_spawnClearanceQuery);
        if (hit.Count > 0)
        {
            Vector3 hitPoint = (Vector3)hit["position"];
            Vector3 dir = toHand / Mathf.Sqrt(distSq);
            return hitPoint - dir * SpawnWallClearance;
        }

        return desiredPos;
    }

    private Node3D SelectHandSpawnPoint()
    {
        // Intentional reuse of RightWall ray to keep right-hand spawns clear of right-side walls.
        if (TryGetValidWallNormal(Player.RightWall, out _) && Player.LeftHandPos != null)
        {
            return Player.LeftHandPos;
        }

        return Player.RightHandPos ?? Player.LeftHandPos;
    }

    private Vector3 CalculateAimDirection(Vector3 spawnPos)
    {
        Camera3D cam = Player.CameraRig?.GameplayCamera;
        if (cam == null)
            return -Player.GlobalTransform.Basis.Z;

        Vector2 screenCenter = Player.GetViewport().GetVisibleRect().Size * 0.5f;
        Vector3 rayOrigin = cam.ProjectRayOrigin(screenCenter);
        Vector3 rayDirection = cam.ProjectRayNormal(screenCenter);

        // Start aim ray at the camera pivot's forward plane (independent of pitch) so behind-player enemies never occlude aiming.
        Vector3 pivotOrigin = Player.CameraRig != null ? Player.CameraRig.GlobalPosition : Player.GlobalPosition;
        float distToPivotPlane = Mathf.Max(AimRayEyeOffset, (pivotOrigin - rayOrigin).Dot(rayDirection));
        _aimQuery.From = rayOrigin + rayDirection * distToPivotPlane;
        _aimQuery.To = rayOrigin + rayDirection * RaycastDistance;

        var result = Player.GetWorld3D().DirectSpaceState.IntersectRay(_aimQuery);
        if (result.Count > 0)
        {
            Vector3 hitPoint = (Vector3)result["position"];
            Vector3 toHit = hitPoint - spawnPos;
            if (toHit.Dot(rayDirection) > 0.1f && toHit.LengthSquared() > 0.01f)
            {
                return toHit.Normalized();
            }
        }

        return rayDirection;
    }
}
