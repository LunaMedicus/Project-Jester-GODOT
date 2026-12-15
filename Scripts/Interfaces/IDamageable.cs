/// <summary>
/// Contract for entities that can receive damage from projectiles or attacks.
/// </summary>
public interface IDamageable
{
    void TakeDamage(float amount);
    bool IsDead { get; }
}
