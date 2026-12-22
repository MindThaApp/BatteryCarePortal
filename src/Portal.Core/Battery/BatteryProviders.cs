namespace Portal.Core.Battery;

/// <summary>
/// The single composition point for everything that reads or writes the battery. A check run gets the existing simulated
/// providers (<see cref="FakeBattery"/>) and nothing else: no WMI reader, battery driver, vendor backend, elevated helper or
/// Power Plan Manager probe is ever constructed. Every provider handed out is recorded in <see cref="LoadedProviderTypes"/>.
/// </summary>
public sealed class BatteryProviders
{
    private readonly object _gate = new();
    private readonly List<Type> _loaded = new();
    private readonly FakeBattery? _fake;

    private BatteryProviders(bool checkRun, FakeBattery? fake, IBatterySnapshotSource source, PowerPlanManagerProbe? powerPlanManager)
    {
        IsCheckRun = checkRun;
        _fake = fake;
        SnapshotSource = source;
        PowerPlanManager = powerPlanManager;
        Note(source.GetType());
        if (fake is not null) Note(fake.Backend.GetType());
        if (powerPlanManager is not null) Note(powerPlanManager.GetType());
    }

    public bool IsCheckRun { get; }

    /// <summary>The simulated battery and backend are in use.</summary>
    public bool Simulated => _fake is not null;

    public IBatterySnapshotSource SnapshotSource { get; }

    /// <summary>Null when simulated: Power Plan Manager is never probed then.</summary>
    public PowerPlanManagerProbe? PowerPlanManager { get; }

    /// <summary>The provider types handed out so far, in order, each once.</summary>
    public IReadOnlyList<Type> LoadedProviderTypes
    {
        get { lock (_gate) return _loaded.ToArray(); }
    }

    /// <summary>The existing simulated providers; nothing else is allowed in a check run.</summary>
    public static IReadOnlyList<Type> SimulatedProviderTypes { get; } = [typeof(FakeBatterySnapshotSource), typeof(FakeChargeLimitBackend)];

    public static bool IsSimulatedProvider(Type type) => SimulatedProviderTypes.Contains(type);

    /// <summary>Loaded provider types that are not simulated. Must be empty in a check run.</summary>
    public IReadOnlyList<Type> RealProviderTypesLoaded => LoadedProviderTypes.Where(t => !IsSimulatedProvider(t)).ToArray();

    /// <summary>
    /// Picks the providers. A check run always gets the simulated ones, whatever else is asked. A normal start keeps the
    /// earlier behaviour: simulated when the fake-battery switch is on, else the Windows battery reader and the Power Plan Manager probe.
    /// </summary>
    /// <param name="checkRunDataRoot">
    /// The check run's own data root (already accepted by the launch guard). Its <see cref="CheckRunStart.FileName"/> sets
    /// the simulated battery's starting values; it is read only when <paramref name="checkRun"/> is true.
    /// </param>
    public static BatteryProviders Compose(bool checkRun, bool simulatedRequested, string localAppData, string? checkRunDataRoot = null)
    {
        if (checkRun || simulatedRequested)
        {
            CheckRunStart start = CheckRunStart.Load(checkRun, checkRunDataRoot);
            if (checkRun) start.ApplyTo(FakeBattery.Shared);
            return new BatteryProviders(checkRun, FakeBattery.Shared, FakeBattery.Shared.SnapshotSource, null) { Start = start };
        }
        return new BatteryProviders(false, null, new WindowsBatterySnapshotSource(), new PowerPlanManagerProbe(localAppData));
    }

    /// <summary>The check run's starting values in use (<see cref="CheckRunStart.Default"/> outside a check run).</summary>
    public CheckRunStart Start { get; private init; } = CheckRunStart.Default;

    /// <summary>The device check. Simulated: the fake backend only. Otherwise the real check (read-only).</summary>
    public DeviceSupport CheckDevice(BatterySnapshot snapshot, WriteGateContext gate, out IChargeLimitBackend? backend)
    {
        DeviceSupport support = _fake is { } fake
            ? DeviceSupportService.CheckSimulated(snapshot, gate, fake.Backend, out backend)
            : DeviceSupportService.Check(snapshot, gate, out backend);
        if (backend is not null) Note(backend.GetType());
        return support;
    }

    private void Note(Type type)
    {
        lock (_gate)
            if (!_loaded.Contains(type)) _loaded.Add(type);
    }
}
