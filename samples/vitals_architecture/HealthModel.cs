using System;

/// <summary>
/// 纯 C# 生命值模型，不依赖场景树或 Godot Node，可用于单元测试。
/// </summary>
public sealed class HealthModel
{
    public VitalStat Stat { get; }

    public float CurrentHealth => Stat.Current;
    public float MaxHealth => Stat.Max;
    public float NormalizedHealth => Stat.Normalized;
    public int DisplayHealth => Stat.DisplayCurrent;
    public int DisplayMaxHealth => Stat.DisplayMax;
    public bool IsAlive => !Stat.IsEmpty;
    public bool IsFull => Stat.IsFull;
    public HealthState State { get; private set; }
    public float InjuredThreshold { get; private set; }
    public float CriticalThreshold { get; private set; }

    public event Action<float, float> HealthChanged;
    public event Action<DamageInfo, float> Damaged;
    public event Action<float> Healed;
    public event Action<HealthState, HealthState> StateChanged;
    public event Action<DamageInfo> Died;
    public event Action Revived;

    public HealthModel(
        float maxHealth = 100f,
        float? initialHealth = null,
        float injuredThreshold = 0.6f,
        float criticalThreshold = 0.3f)
    {
        Stat = new VitalStat(maxHealth, initialHealth);
        ApplyThresholds(injuredThreshold, criticalThreshold);
        State = EvaluateState(Stat.Current, Stat.Max);
    }

    /// <summary>
    /// 供组件在初始化阶段应用配置，不触发事件，保留已有外部订阅。
    /// </summary>
    public void ResetFromConfig(
        float maxHealth,
        float initialHealth,
        float injuredThreshold,
        float criticalThreshold)
    {
        ApplyThresholds(injuredThreshold, criticalThreshold);
        Stat.SetValues(initialHealth, maxHealth, silent: true);
        State = EvaluateState(Stat.Current, Stat.Max);
    }

    public DamageResult ApplyDamage(in DamageInfo info)
    {
        if (!float.IsFinite(info.Amount) || info.Amount <= 0f)
            return DamageResult.Rejected(DamageRejectReason.InvalidAmount);

        if (!IsAlive)
            return DamageResult.Rejected(DamageRejectReason.Dead);

        HealthState previousState = State;
        float actualDamage = Stat.Decrease(info.Amount);
        if (actualDamage <= 0f)
            return DamageResult.Rejected(DamageRejectReason.InvalidAmount);

        State = EvaluateState(Stat.Current, Stat.Max);

        Damaged?.Invoke(info, actualDamage);
        HealthChanged?.Invoke(Stat.Current, Stat.Max);

        if (State != previousState)
            StateChanged?.Invoke(previousState, State);

        if (!IsAlive)
            Died?.Invoke(info);

        return DamageResult.Accepted(actualDamage, !IsAlive);
    }

    public float Heal(float amount)
    {
        if (!IsAlive || !float.IsFinite(amount) || amount <= 0f || IsFull)
            return 0f;

        HealthState previousState = State;
        float actualHeal = Stat.Increase(amount);
        if (actualHeal <= 0f)
            return 0f;

        State = EvaluateState(Stat.Current, Stat.Max);

        Healed?.Invoke(actualHeal);
        HealthChanged?.Invoke(Stat.Current, Stat.Max);

        if (State != previousState)
            StateChanged?.Invoke(previousState, State);

        return actualHeal;
    }

    public bool SetMaxHealth(float newMax, bool keepRatio = false)
    {
        HealthState previousState = State;
        if (!Stat.SetMax(newMax, keepRatio))
            return false;

        State = EvaluateState(Stat.Current, Stat.Max);
        HealthChanged?.Invoke(Stat.Current, Stat.Max);

        if (State != previousState)
            StateChanged?.Invoke(previousState, State);

        return true;
    }

    public void Revive(float? health = null)
    {
        HealthState previousState = State;
        float minAlive = MathF.Min(1f, Stat.Max);
        float target = health.HasValue && float.IsFinite(health.Value)
            ? Math.Clamp(health.Value, minAlive, Stat.Max)
            : Stat.Max;

        Stat.SetValues(target, Stat.Max, silent: true);
        State = EvaluateState(Stat.Current, Stat.Max);

        Revived?.Invoke();
        HealthChanged?.Invoke(Stat.Current, Stat.Max);

        if (State != previousState)
            StateChanged?.Invoke(previousState, State);
    }

    public HealthSnapshot CreateSnapshot()
    {
        return new HealthSnapshot
        {
            Version = 1,
            CurrentHealth = Stat.Current,
            MaxHealth = Stat.Max
        };
    }

    public bool Restore(HealthSnapshot snapshot, float fallbackMax = 100f)
    {
        if (snapshot == null)
            return false;

        HealthState previousState = State;
        float safeFallback = float.IsFinite(fallbackMax) && fallbackMax > 0f ? fallbackMax : 100f;
        float targetMax = float.IsFinite(snapshot.MaxHealth) && snapshot.MaxHealth > 0f
            ? snapshot.MaxHealth
            : safeFallback;

        float targetCurrent;
        if (!float.IsFinite(snapshot.CurrentHealth))
            targetCurrent = targetMax;
        else if (snapshot.CurrentHealth <= 0f)
            targetCurrent = MathF.Min(1f, targetMax);
        else
            targetCurrent = Math.Clamp(snapshot.CurrentHealth, 0f, targetMax);

        Stat.SetValues(targetCurrent, targetMax, silent: false);
        State = EvaluateState(Stat.Current, Stat.Max);

        HealthChanged?.Invoke(Stat.Current, Stat.Max);
        if (State != previousState)
            StateChanged?.Invoke(previousState, State);

        return true;
    }

    public HealthState EvaluateState(float current, float max)
    {
        if (current <= 0f || max <= 0f)
            return HealthState.Dead;

        float ratio = current / max;
        if (ratio <= CriticalThreshold)
            return HealthState.Critical;

        if (ratio <= InjuredThreshold)
            return HealthState.Injured;

        return HealthState.Healthy;
    }

    private void ApplyThresholds(float injuredThreshold, float criticalThreshold)
    {
        CriticalThreshold = float.IsFinite(criticalThreshold)
            ? Math.Clamp(criticalThreshold, 0.01f, 0.94f)
            : 0.3f;

        float minInjured = CriticalThreshold + 0.01f;
        InjuredThreshold = float.IsFinite(injuredThreshold)
            ? Math.Clamp(injuredThreshold, minInjured, 0.99f)
            : MathF.Max(minInjured, 0.6f);
    }
}
