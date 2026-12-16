using System;

/// <summary>
/// 通用的有界数值池，供生命值、体力及未来扩展属性（如理智、饥饿、护盾）复用。
/// </summary>
public sealed class VitalStat
{
    private const float DefaultMax = 100f;

    public float Current { get; private set; }
    public float Max { get; private set; }

    public float Normalized => Max > 0f ? Current / Max : 0f;
    public int DisplayCurrent => Current > 0f ? Math.Max(1, (int)MathF.Ceiling(Current)) : 0;
    public int DisplayMax => (int)MathF.Ceiling(Max);
    public bool IsEmpty => Current <= 0f;
    public bool IsFull => Current >= Max;

    public event Action<float, float> Changed;
    public event Action Depleted;
    public event Action Filled;

    public VitalStat(float max = DefaultMax, float? initial = null)
    {
        Max = SanitizeMax(max, DefaultMax);
        float target = initial.HasValue && float.IsFinite(initial.Value) ? initial.Value : Max;
        Current = Math.Clamp(target, 0f, Max);
    }

    public float Decrease(float amount)
    {
        if (!float.IsFinite(amount) || amount <= 0f || IsEmpty)
            return 0f;

        float previous = Current;
        Current = MathF.Max(0f, previous - amount);
        float actual = previous - Current;
        if (actual <= 0f)
            return 0f;

        Changed?.Invoke(Current, Max);
        if (IsEmpty)
            Depleted?.Invoke();

        return actual;
    }

    public float Increase(float amount)
    {
        if (!float.IsFinite(amount) || amount <= 0f || IsFull)
            return 0f;

        float previous = Current;
        Current = MathF.Min(Max, previous + amount);
        float actual = Current - previous;
        if (actual <= 0f)
            return 0f;

        Changed?.Invoke(Current, Max);
        if (IsFull)
            Filled?.Invoke();

        return actual;
    }

    public bool SetMax(float newMax, bool keepRatio = false)
    {
        if (!float.IsFinite(newMax) || newMax <= 0f)
            return false;

        float previousCurrent = Current;
        float previousMax = Max;
        float ratio = previousMax > 0f ? previousCurrent / previousMax : 0f;

        Max = newMax;
        Current = keepRatio
            ? Math.Clamp(ratio * Max, 0f, Max)
            : MathF.Min(previousCurrent, Max);

        if (Current == previousCurrent && Max == previousMax)
            return false;

        Changed?.Invoke(Current, Max);
        if (previousCurrent > 0f && IsEmpty)
            Depleted?.Invoke();
        else if (previousCurrent < previousMax && IsFull)
            Filled?.Invoke();

        return true;
    }

    public void SetValues(float current, float max, bool silent = false)
    {
        bool wasFull = IsFull;
        bool wasEmpty = IsEmpty;

        Max = SanitizeMax(max, DefaultMax);
        float target = float.IsFinite(current) ? current : Max;
        Current = Math.Clamp(target, 0f, Max);

        if (silent)
            return;

        Changed?.Invoke(Current, Max);
        if (!wasEmpty && IsEmpty)
            Depleted?.Invoke();
        else if (!wasFull && IsFull)
            Filled?.Invoke();
    }

    public void ResetFull(bool silent = false)
    {
        bool wasFull = IsFull;
        Current = Max;
        if (silent)
            return;

        Changed?.Invoke(Current, Max);
        if (!wasFull && IsFull)
            Filled?.Invoke();
    }

    private static float SanitizeMax(float max, float fallback)
    {
        return float.IsFinite(max) && max > 0f ? max : fallback;
    }
}
