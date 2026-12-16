public interface IDamageable
{
    bool IsAlive { get; }
    DamageResult TryApplyDamage(in DamageInfo info);
}
