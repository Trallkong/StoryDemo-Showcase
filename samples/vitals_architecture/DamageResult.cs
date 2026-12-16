public readonly record struct DamageResult(
    bool Applied,
    float ActualDamage,
    bool IsFatal,
    DamageRejectReason RejectReason = DamageRejectReason.None
)
{
    public static DamageResult Accepted(float actualDamage, bool isFatal) =>
        new(true, actualDamage, isFatal, DamageRejectReason.None);

    public static DamageResult Rejected(DamageRejectReason reason) =>
        new(false, 0f, false, reason);
}
