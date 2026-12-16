/// <summary>
/// 伤害管线可扩展拦截/修正器（供未来护甲、载具防护、减伤 Buff 等系统接入）。
/// 返回 false 表示本次伤害被拦截，并给出拒绝原因。
/// </summary>
public interface IDamageModifier
{
    int Priority => 0;
    bool ModifyDamage(ref DamageInfo info, out DamageRejectReason rejectReason);
}
