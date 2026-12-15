using Godot;

/// <summary>
/// Basic enemy that floats and chases the player.
/// Implements IDamageable and emits signals for GDScript visual effects.
/// </summary>
public partial class FloatingMask : CharacterBody3D, IDamageable
{
    private const float MinLookDistanceSq = 0.0001f;
    private const float MaxUpCollinearity = 0.99f;
    private const float DeathLingerSeconds = 0.2f;
    private static readonly StringName PlayerGroup = "Player";

    [Signal]
    public delegate void DamagedEventHandler(float amount, float currentHealth, float maxHealth);

    [Signal]
    public delegate void DiedEventHandler();

    #region Health Settings
    [Export] public float MaxHealth = 30.0f;
    public float CurrentHealth { get; private set; }
    #endregion

    #region Movement Settings
    [Export] public float ChaseSpeed = 3.0f;
    [Export] public float StopDistance = 2.0f;
    [Export] public float AggroRange = 25.0f;
    #endregion

    private Node3D _playerTarget;
    private bool _isDead;
    public bool IsDead => _isDead;

    public override void _Ready()
    {
        CurrentHealth = MaxHealth;
        _playerTarget = GetTree().GetFirstNodeInGroup(PlayerGroup) as Node3D;
    }

    public void TakeDamage(float amount)
    {
        if (_isDead) return;

        CurrentHealth = Mathf.Max(0f, CurrentHealth - amount);
        EmitSignal(SignalName.Damaged, amount, CurrentHealth, MaxHealth);

        if (CurrentHealth <= 0f)
        {
            Die();
        }
    }

    private void Die()
    {
        if (_isDead) return;
        _isDead = true;
        EmitSignal(SignalName.Died);
        // Stay visible long enough for the hit flash, but stop blocking cards and the player.
        CollisionLayer = 0;
        CollisionMask = 0;
        GetTree().CreateTimer(DeathLingerSeconds).Timeout += QueueFree;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_isDead) return;

        if (!GodotObject.IsInstanceValid(_playerTarget))
        {
            _playerTarget = GetTree().GetFirstNodeInGroup(PlayerGroup) as Node3D;
            if (!GodotObject.IsInstanceValid(_playerTarget))
                return;
        }

        Vector3 offset = _playerTarget.GlobalPosition - GlobalPosition;
        float distanceSq = offset.LengthSquared();

        if (distanceSq > AggroRange * AggroRange)
        {
            Velocity = Vector3.Zero;
            return;
        }

        if (distanceSq > StopDistance * StopDistance)
        {
            Velocity = offset.Normalized() * ChaseSpeed;
        }
        else
        {
            Velocity = Vector3.Zero;
        }

        MoveAndSlide();

        // Guard LookAt against zero distance and steep vertical angles collinear with Vector3.Up.
        if (distanceSq > MinLookDistanceSq)
        {
            Vector3 dir = offset / Mathf.Sqrt(distanceSq);
            if (Mathf.Abs(dir.Dot(Vector3.Up)) < MaxUpCollinearity)
            {
                LookAt(_playerTarget.GlobalPosition, Vector3.Up);
            }
            else
            {
                Vector3 flatTarget = new(_playerTarget.GlobalPosition.X, GlobalPosition.Y, _playerTarget.GlobalPosition.Z);
                if (flatTarget.DistanceSquaredTo(GlobalPosition) > MinLookDistanceSq)
                {
                    LookAt(flatTarget, Vector3.Up);
                }
            }
        }
    }
}
