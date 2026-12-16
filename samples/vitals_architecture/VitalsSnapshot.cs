public sealed class HealthSnapshot
{
    public int Version { get; set; } = 1;
    public float CurrentHealth { get; set; }
    public float MaxHealth { get; set; }
}

public sealed class StaminaSnapshot
{
    public int Version { get; set; } = 1;
    public float CurrentStamina { get; set; }
    public float MaxStamina { get; set; }
    public bool IsExhausted { get; set; }
}

public sealed class VitalsSnapshot
{
    public int Version { get; set; } = 1;
    public HealthSnapshot Health { get; set; }
    public StaminaSnapshot Stamina { get; set; }
}
