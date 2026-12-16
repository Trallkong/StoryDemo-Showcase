using Godot;

public readonly record struct DamageInfo(
    float Amount,
    DamageType Type = DamageType.Generic,
    object Source = null,
    Vector3 HitPosition = default,
    Vector3 Knockback = default,
    bool BypassInvulnerability = false
);
