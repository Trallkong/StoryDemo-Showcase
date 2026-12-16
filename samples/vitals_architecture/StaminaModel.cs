using System;

/// <summary>
/// 纯 C# 体力模型，支持持续冲刺消耗、单次消耗、恢复延迟及力竭锁定阈值。
/// </summary>
public sealed class StaminaModel
{
    public VitalStat Stat { get; }

    public float CurrentStamina => Stat.Current;
    public float MaxStamina => Stat.Max;
    public float NormalizedStamina => Stat.Normalized;
    public int DisplayStamina => Stat.DisplayCurrent;
    public int DisplayMaxStamina => Stat.DisplayMax;
    public bool IsEmpty => Stat.IsEmpty;
    public bool IsFull => Stat.IsFull;
    public bool IsExhausted { get; private set; }
    public bool CanSprint => !IsExhausted && CurrentStamina > 0f;
    public StaminaState State { get; private set; }

    public float DrainPerSecond { get; private set; }
    public float RegenPerSecond { get; private set; }
    public float RegenDelay { get; private set; }
    public float RegenDelayRemaining { get; private set; }
    public float ExhaustionRecoveryThreshold { get; private set; }
    public float LowThreshold { get; private set; }

    public event Action<float, float> StaminaChanged;
    public event Action<StaminaState, StaminaState> StateChanged;
    public event Action Exhausted;
    public event Action Recovered;

    public StaminaModel(
        float maxStamina = 100f,
        float? initialStamina = null,
        float drainPerSecond = 25f,
        float regenPerSecond = 18f,
        float regenDelay = 1.0f,
        float exhaustionRecoveryThreshold = 0.2f,
        float lowThreshold = 0.25f)
    {
        Stat = new VitalStat(maxStamina, initialStamina);
        ApplyParameters(drainPerSecond, regenPerSecond, regenDelay, exhaustionRecoveryThreshold, lowThreshold);
        IsExhausted = Stat.IsEmpty;
        State = EvaluateState();
    }

    public void ResetFromConfig(
        float maxStamina,
        float initialStamina,
        float drainPerSecond,
        float regenPerSecond,
        float regenDelay,
        float exhaustionRecoveryThreshold,
        float lowThreshold)
    {
        ApplyParameters(drainPerSecond, regenPerSecond, regenDelay, exhaustionRecoveryThreshold, lowThreshold);
        Stat.SetValues(initialStamina, maxStamina, silent: true);
        RegenDelayRemaining = 0f;
        IsExhausted = Stat.IsEmpty;
        State = EvaluateState();
    }

    public bool TryConsume(float amount)
    {
        if (!float.IsFinite(amount) || amount <= 0f || CurrentStamina < amount)
            return false;

        StaminaState previousState = State;
        bool wasExhausted = IsExhausted;
        float actual = Stat.Decrease(amount);
        if (actual <= 0f)
            return false;

        RegenDelayRemaining = RegenDelay;
        if (Stat.IsEmpty)
            IsExhausted = true;

        State = EvaluateState();

        StaminaChanged?.Invoke(Stat.Current, Stat.Max);
        if (State != previousState)
            StateChanged?.Invoke(previousState, State);

        if (!wasExhausted && IsExhausted)
            Exhausted?.Invoke();

        return true;
    }

    /// <summary>
    /// 推进一帧体力消耗或恢复；返回本帧是否实际处于可冲刺状态。
    /// </summary>
    public bool Tick(float delta, bool wantsSprint)
    {
        if (!float.IsFinite(delta) || delta <= 0f)
            return false;

        StaminaState previousState = State;
        bool wasExhausted = IsExhausted;

        if (wantsSprint && CanSprint)
        {
            float actualDrain = Stat.Decrease(DrainPerSecond * delta);
            RegenDelayRemaining = RegenDelay;

            if (Stat.IsEmpty)
                IsExhausted = true;

            State = EvaluateState();

            if (actualDrain > 0f)
                StaminaChanged?.Invoke(Stat.Current, Stat.Max);

            if (State != previousState)
                StateChanged?.Invoke(previousState, State);

            if (!wasExhausted && IsExhausted)
                Exhausted?.Invoke();

            return true;
        }

        if (RegenDelayRemaining > 0f)
        {
            RegenDelayRemaining = MathF.Max(0f, RegenDelayRemaining - delta);
            return false;
        }

        if (!IsFull && RegenPerSecond > 0f)
        {
            float actualGain = Stat.Increase(RegenPerSecond * delta);
            bool recovered = TryClearExhaustion();
            State = EvaluateState();

            if (actualGain > 0f)
                StaminaChanged?.Invoke(Stat.Current, Stat.Max);

            if (State != previousState)
                StateChanged?.Invoke(previousState, State);

            if (recovered)
                Recovered?.Invoke();
        }

        return false;
    }

    public float Restore(float amount)
    {
        if (!float.IsFinite(amount) || amount <= 0f || IsFull)
            return 0f;

        StaminaState previousState = State;
        float actual = Stat.Increase(amount);
        if (actual <= 0f)
            return 0f;

        bool recovered = TryClearExhaustion();
        State = EvaluateState();

        StaminaChanged?.Invoke(Stat.Current, Stat.Max);
        if (State != previousState)
            StateChanged?.Invoke(previousState, State);

        if (recovered)
            Recovered?.Invoke();

        return actual;
    }

    public StaminaSnapshot CreateSnapshot()
    {
        return new StaminaSnapshot
        {
            Version = 1,
            CurrentStamina = Stat.Current,
            MaxStamina = Stat.Max,
            IsExhausted = IsExhausted
        };
    }

    public bool Restore(StaminaSnapshot snapshot, float fallbackMax = 100f)
    {
        if (snapshot == null)
            return false;

        StaminaState previousState = State;
        float safeFallback = float.IsFinite(fallbackMax) && fallbackMax > 0f ? fallbackMax : 100f;
        float targetMax = float.IsFinite(snapshot.MaxStamina) && snapshot.MaxStamina > 0f
            ? snapshot.MaxStamina
            : safeFallback;

        float targetCurrent = float.IsFinite(snapshot.CurrentStamina)
            ? Math.Clamp(snapshot.CurrentStamina, 0f, targetMax)
            : targetMax;

        Stat.SetValues(targetCurrent, targetMax, silent: false);
        RegenDelayRemaining = 0f;
        IsExhausted = Stat.IsEmpty || (snapshot.IsExhausted && NormalizedStamina < ExhaustionRecoveryThreshold);
        State = EvaluateState();

        StaminaChanged?.Invoke(Stat.Current, Stat.Max);
        if (State != previousState)
            StateChanged?.Invoke(previousState, State);

        return true;
    }

    public StaminaState EvaluateState()
    {
        if (IsExhausted)
            return StaminaState.Exhausted;

        if (NormalizedStamina <= LowThreshold)
            return StaminaState.Low;

        return StaminaState.Normal;
    }

    private bool TryClearExhaustion()
    {
        if (!IsExhausted || NormalizedStamina < ExhaustionRecoveryThreshold)
            return false;

        IsExhausted = false;
        return true;
    }

    private void ApplyParameters(
        float drainPerSecond,
        float regenPerSecond,
        float regenDelay,
        float exhaustionRecoveryThreshold,
        float lowThreshold)
    {
        DrainPerSecond = float.IsFinite(drainPerSecond) && drainPerSecond >= 0f ? drainPerSecond : 25f;
        RegenPerSecond = float.IsFinite(regenPerSecond) && regenPerSecond >= 0f ? regenPerSecond : 18f;
        RegenDelay = float.IsFinite(regenDelay) && regenDelay >= 0f ? regenDelay : 1.0f;
        ExhaustionRecoveryThreshold = float.IsFinite(exhaustionRecoveryThreshold)
            ? Math.Clamp(exhaustionRecoveryThreshold, 0.01f, 1f)
            : 0.2f;
        LowThreshold = float.IsFinite(lowThreshold)
            ? Math.Clamp(lowThreshold, 0.01f, 0.99f)
            : 0.25f;
    }
}
