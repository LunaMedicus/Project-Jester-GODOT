using Godot;

/// <summary>
/// Projectile thrown by the player during attacks.
/// Uses an anti-tunneling ray sweep and Hitbox overlap against World and IDamageable targets.
/// </summary>
public partial class CardProjectile : RigidBody3D
{
    private const uint WorldAndEnemyMask = (1u << 0) | (1u << 2);

    [Export] public float Damage = 10.0f;
    [Export] public float LaunchSpeed = 40.0f;
    [Export] public float Lifetime = 5.0f;

    private float _lifeTimer;
    private bool _consumed;
    private Vector3 _prevPosition;
    private PhysicsRayQueryParameters3D _sweepQuery;

    public override void _Ready()
    {
        TopLevel = true;

        _lifeTimer = Lifetime;
        _prevPosition = GlobalPosition;

        _sweepQuery = new PhysicsRayQueryParameters3D
        {
            CollisionMask = WorldAndEnemyMask,
            CollideWithAreas = false,
            CollideWithBodies = true,
            Exclude = new Godot.Collections.Array<Rid> { GetRid() }
        };

        var hitbox = GetNodeOrNull<Area3D>("Hitbox");
        if (hitbox != null)
        {
            hitbox.BodyEntered += OnHit;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_consumed) return;

        _lifeTimer -= (float)delta;
        if (_lifeTimer <= 0f)
        {
            ConsumeAndFree();
            return;
        }

        Vector3 currentPosition = GlobalPosition;
        if (currentPosition.DistanceSquaredTo(_prevPosition) > 0.0001f)
        {
            _sweepQuery.From = _prevPosition;
            _sweepQuery.To = currentPosition;

            var hit = GetWorld3D().DirectSpaceState.IntersectRay(_sweepQuery);
            if (hit.Count > 0 && hit["collider"].Obj is Node3D collider)
            {
                OnHit(collider);
            }
        }
        _prevPosition = currentPosition;
    }

    private void OnHit(Node3D body)
    {
        if (_consumed || !GodotObject.IsInstanceValid(body) || body == this) return;

        if (body is IDamageable damageable)
        {
            damageable.TakeDamage(Damage);
            PlayerHaptics.Play(damageable.IsDead ? PlayerHaptics.EnemyKill : PlayerHaptics.CardHit);
        }

        ConsumeAndFree();
    }

    private void ConsumeAndFree()
    {
        if (_consumed) return;
        _consumed = true;
        QueueFree();
    }
}
