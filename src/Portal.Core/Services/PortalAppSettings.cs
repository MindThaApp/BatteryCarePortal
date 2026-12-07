using System;
using System.Collections.Generic;

namespace BatteryCarePortal.Services;

/// <summary>Strongly-typed local settings model with defaults and validation.</summary>
public sealed class PortalAppSettings
{
    private readonly Dictionary<string, object?> _store = new(StringComparer.Ordinal);

    public bool EnableChargeLimit { get => GetValue(nameof(EnableChargeLimit), false); set => SetValue(nameof(EnableChargeLimit), value); }
    public int DefaultChargeLimit { get => GetValue(nameof(DefaultChargeLimit), 80); set => SetValue(nameof(DefaultChargeLimit), Math.Clamp(value, 20, 100)); }
    public int LowBatteryLevel { get => GetValue(nameof(LowBatteryLevel), 20); set => SetValue(nameof(LowBatteryLevel), Math.Clamp(value, 5, 50)); }

    private T GetValue<T>(string key, T defaultValue) => _store.TryGetValue(key, out var obj) && obj is T val ? val : defaultValue;
    private void SetValue<T>(string key, T value) => _store[key] = value;
}
