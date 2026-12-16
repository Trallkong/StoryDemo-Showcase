using System;
using System.Collections.Generic;

/// <summary>
/// 统一的状态/维生纯 C# 聚合模型：默认包含生命值与体力，并支持按键值注册扩展属性。
/// </summary>
public sealed class VitalsModel
{
    private readonly Dictionary<string, VitalStat> _customStats = new();

    public HealthModel Health { get; }
    public StaminaModel Stamina { get; }

    public VitalsModel(HealthModel health = null, StaminaModel stamina = null)
    {
        Health = health ?? new HealthModel();
        Stamina = stamina ?? new StaminaModel();
    }

    public void RegisterStat(string key, VitalStat stat)
    {
        if (string.IsNullOrWhiteSpace(key) || stat == null)
            return;

        _customStats[key] = stat;
    }

    public bool TryGetStat(string key, out VitalStat stat)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            stat = null;
            return false;
        }

        return _customStats.TryGetValue(key, out stat);
    }

    public bool RemoveStat(string key)
    {
        return !string.IsNullOrWhiteSpace(key) && _customStats.Remove(key);
    }

    public VitalsSnapshot CreateSnapshot()
    {
        return new VitalsSnapshot
        {
            Version = 1,
            Health = Health.CreateSnapshot(),
            Stamina = Stamina.CreateSnapshot()
        };
    }

    public bool Restore(
        VitalsSnapshot snapshot,
        float fallbackMaxHealth = 100f,
        float fallbackMaxStamina = 100f)
    {
        if (snapshot == null)
            return false;

        bool healthRestored = snapshot.Health != null && Health.Restore(snapshot.Health, fallbackMaxHealth);
        bool staminaRestored = snapshot.Stamina != null && Stamina.Restore(snapshot.Stamina, fallbackMaxStamina);
        return healthRestored || staminaRestored;
    }
}
