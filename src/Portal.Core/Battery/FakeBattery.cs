namespace Portal.Core.Battery;

public static class BatteryEnvironment
{
    /// <summary>PBC_FAKE_BATTERY=1 (or the older PPM_FAKE_BATTERY=1) turns on the simulated battery and backend (development and UI testing only).</summary>
    public const string FlagFileName = "fake-battery.flag";

    private static volatile bool _flagFilePresent;
    private static volatile bool _forced;

    /// <summary>
    /// The environment variables, or a <see cref="FlagFileName"/> file in the app's local folder (checked once by
    /// <see cref="ConfigureFlagFile"/>; a packaged start does not inherit environment variables). The file is only ever read.
    /// Always true in a check run (<see cref="ForceSimulated"/>).
    /// </summary>
    public static bool IsFakeBatteryEnabled =>
        _forced || _flagFilePresent || IsSet("PBC_FAKE_BATTERY") || IsSet("BCP_FAKE_BATTERY") || IsSet("PPM_FAKE_BATTERY");

    /// <summary>One way, for check runs: the simulated battery for the rest of the process.</summary>
    public static void ForceSimulated() => _forced = true;

    /// <summary>Call once at startup, before anything reads <see cref="IsFakeBatteryEnabled"/>.</summary>
    public static void ConfigureFlagFile(string localFolder) => _flagFilePresent = HasFlagFile(localFolder);

    public static bool HasFlagFile(string localFolder)
    {
        try { return !string.IsNullOrEmpty(localFolder) && File.Exists(Path.Combine(localFolder, FlagFileName)); }
        catch (Exception) { return false; }
    }

    private static bool IsSet(string name) =>
        Environment.GetEnvironmentVariable(name) is "1" or "true" or "TRUE" or "True";
}

/// <summary>
/// A simulated laptop battery whose charging responds to the fake backend's limit, start threshold and pause,
/// so every battery screen can be exercised on a desktop.
/// </summary>
public sealed class FakeBattery
{
    private static readonly Lazy<FakeBattery> SharedInstance = new(() => new FakeBattery());
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private DateTimeOffset _last;
    private double _percent;
    private bool _charging;

    public FakeBattery(TimeProvider? time = null, double percent = 64)
    {
        _time = time ?? TimeProvider.System;
        _last = _time.GetUtcNow();
        _percent = percent;
        SnapshotSource = new FakeBatterySnapshotSource(this);
        Backend = new FakeChargeLimitBackend(this);
    }

    public static FakeBattery Shared => SharedInstance.Value;

    public IBatterySnapshotSource SnapshotSource { get; }
    public FakeChargeLimitBackend Backend { get; }

    public bool IsOnAc { get; set; } = true;
    public double TemperatureC { get; set; } = 33.5;
    public int Limit { get; internal set; } = 100;
    /// <summary>False: the simulated firmware does not report its limit (check runs, see <see cref="CheckRunStart"/>).</summary>
    public bool LimitReadable { get; internal set; } = true;
    public int? StartThreshold { get; internal set; }
    public bool ChargingPaused { get; internal set; }
    public double PercentPerMinuteCharging { get; set; } = 10;
    public double PercentPerMinuteDischarging { get; set; } = 3;

    public const int DesignCapacityMwh = 57000;
    public const int FullChargeCapacityMwh = 51870;

    public double Percent
    {
        get { lock (_gate) { Advance(); return _percent; } }
        set { lock (_gate) { Advance(); _percent = Math.Clamp(value, 0, 100); } }
    }

    internal BatterySnapshot Read()
    {
        lock (_gate)
        {
            Advance();
            int remaining = (int)Math.Round(FullChargeCapacityMwh * _percent / 100);
            int chargeRate = _charging ? 24500 : 0;
            int dischargeRate = IsOnAc ? 0 : 9800;
            return new BatterySnapshot
            {
                Timestamp = _time.GetUtcNow(),
                Present = true,
                Percent = (int)Math.Floor(_percent),
                IsOnAc = IsOnAc,
                IsCharging = _charging,
                ChargeRateMw = _charging ? chargeRate : null,
                DischargeRateMw = IsOnAc ? null : dischargeRate,
                VoltageMv = 12400 + (int)(_percent * 6),
                RemainingCapacityMwh = remaining,
                DesignCapacityMwh = DesignCapacityMwh,
                FullChargeCapacityMwh = FullChargeCapacityMwh,
                HealthPercent = Math.Round(FullChargeCapacityMwh * 100.0 / DesignCapacityMwh, 1),
                CycleCount = 214,
                TemperatureC = TemperatureC,
                TimeRemaining = IsOnAc ? null : TimeSpan.FromHours(remaining / (double)dischargeRate),
                TimeToFull = _charging ? TimeSpan.FromHours((FullChargeCapacityMwh * Limit / 100.0 - remaining) / chargeRate) : null,
                Manufacturer = "Simulated",
                Chemistry = "LiP",
                DeviceName = "SIM-BAT-1",
                SerialNumber = "SIM00012345",
                ManufactureDate = new DateOnly(2023, 5, 17),
                Batteries = new BatteryUnitList(new[]
                {
                    new BatteryUnit
                    {
                        Name = "Simulated battery",
                        Manufacturer = "Simulated",
                        DeviceName = "SIM-BAT-1",
                        SerialNumber = "SIM00012345",
                        ManufactureDate = new DateOnly(2023, 5, 17),
                        Chemistry = "LiP",
                        DesignCapacityMwh = DesignCapacityMwh,
                        FullChargeCapacityMwh = FullChargeCapacityMwh,
                        RemainingCapacityMwh = remaining,
                        VoltageMv = 12400 + (int)(_percent * 6),
                        CycleCount = 214,
                        TemperatureC = TemperatureC,
                        ChargeRateMw = _charging ? chargeRate : null,
                        DischargeRateMw = IsOnAc ? null : dischargeRate,
                    },
                }),
                IsSimulated = true,
            };
        }
    }

    private void Advance()
    {
        DateTimeOffset now = _time.GetUtcNow();
        double minutes = Math.Max(0, (now - _last).TotalMinutes);
        _last = now;

        // Firmware-like hysteresis: stop at the limit, resume only below the start threshold (or the limit).
        int resumeBelow = StartThreshold ?? Limit;
        if (!IsOnAc || ChargingPaused || _percent >= Limit) _charging = false;
        else if (!_charging && _percent < resumeBelow) _charging = true;

        if (_charging) _percent = Math.Min(Limit, _percent + minutes * PercentPerMinuteCharging);
        else if (!IsOnAc) _percent = Math.Max(0, _percent - minutes * PercentPerMinuteDischarging);
        if (_charging && _percent >= Limit) _charging = false;
    }
}

public sealed class FakeBatterySnapshotSource : IBatterySnapshotSource
{
    private readonly FakeBattery _battery;
    internal FakeBatterySnapshotSource(FakeBattery battery) => _battery = battery;
    public bool UsesSystemPowerEvents => false;
    public BatterySnapshot Read() => _battery.Read();
}

/// <summary>Check runs and tests only: when the simulated laptop answers a limit write.</summary>
public enum FakeWriteAnswer
{
    /// <summary>At once.</summary>
    Now,
    /// <summary>After <see cref="FakeChargeLimitBackend.SlowWrite"/> (70 s).</summary>
    Slow,
    /// <summary>Never: the write waits until it is cancelled (for example when the app quits).</summary>
    Never,
    /// <summary>The 1st, 3rd, 5th… limit write after 70 s, the others at once: late answers mixed with prompt ones.</summary>
    Alternating,
    /// <summary>A limit write never answers, and from its start every read of the limit hangs too (a laptop that stopped answering).</summary>
    NeverReadsHang,
}

/// <summary>Simulated backend with a continuous 50–100 % limit, a start threshold and pause. Writes need no elevation.</summary>
public sealed class FakeChargeLimitBackend : IChargeLimitBackend
{
    private readonly FakeBattery _battery;

    internal FakeChargeLimitBackend(FakeBattery battery) => _battery = battery;

    public string Id => "fake";
    public string Name => "Simulated battery";
    public BackendConfidence Confidence => BackendConfidence.Simulated;
    public bool RequiresElevation => false;
    public bool Detect() => true;
    public int WriteCount { get; private set; }

    /// <summary>
    /// Check runs and tests only: another app that manages charging on the simulated laptop, so the write gate refuses
    /// every change. Null (no other owner) by default.
    /// </summary>
    public OtherOwnerClaim? SimulatedOtherOwner { get; set; }

    /// <summary>
    /// Check runs and tests only: the device check finds a laptop whose limit this version cannot change, and why; the id
    /// is the backend whose maker's steps are shown. Null by default.
    /// </summary>
    public (LimitChangeBlock Block, string BackendId)? SimulatedBlock { get; set; }

    /// <summary>
    /// Check runs and tests only: a laptop whose driver refused (a controller exists, the write gate refuses every change),
    /// and the backend whose maker's steps are shown. Null by default.
    /// </summary>
    public (LimitChangeBlock Block, string BackendId)? SimulatedRefusal { get; set; }

    /// <summary>Check runs and tests only: when a limit write answers (see <see cref="FakeWriteAnswer"/>). At once by default.</summary>
    public FakeWriteAnswer SimulatedWriteAnswer { get; set; }

    /// <summary>Check runs and tests only: for <see cref="FakeWriteAnswer.Never"/> and <see cref="FakeWriteAnswer.NeverReadsHang"/>, when a hung write answers; null for never.</summary>
    public TimeSpan? SimulatedHangEndsAfter { get; set; }

    /// <summary>How long a slow write takes: longer than the page's 60 s wait, so its "not answered" state and the late answer both show.</summary>
    public static readonly TimeSpan SlowWrite = TimeSpan.FromSeconds(70);

    private int _limitWrites;

    public ChargeLimitCapabilities Capabilities { get; } = new()
    {
        Kind = ChargeLimitKind.ContinuousRange,
        MinLimit = 50,
        MaxLimit = 100,
        SupportsStartThreshold = true,
        MinStartThreshold = 40,
        MaxStartThreshold = 95,
        MinStartStopGap = 5,
        CanPauseCharging = true,
    };

    // Set while reads answer; NeverReadsHang resets it when a limit write starts, until that write is cancelled.
    private readonly ManualResetEventSlim _readsAnswer = new(true);

    /// <summary>Check runs and tests only: raised with the write's number when a limit write starts, after the last read before it (the check-run log counts them).</summary>
    public event Action<int>? LimitWriteStarted;

    /// <summary>Tests only: raised when a read of the limit starts (before it may hang).</summary>
    public event Action? StateReadStarted;

    // Cancelled by AnswerHungWrites: every limit write waiting at that moment answers.
    private CancellationTokenSource _answerNow = new();

    /// <summary>
    /// Check runs and tests only: the laptop answers every limit write that waits now (the hang ends), and its reads answer
    /// again. A later write waits as the mode says.
    /// </summary>
    public void AnswerHungWrites()
    {
        CancellationTokenSource answered = Interlocked.Exchange(ref _answerNow, new CancellationTokenSource());
        answered.Cancel();
    }

    public ChargeLimitState GetState()
    {
        try { StateReadStarted?.Invoke(); } catch (Exception) { }
        if (SimulatedWriteAnswer == FakeWriteAnswer.NeverReadsHang) _readsAnswer.Wait();
        return ReadNow();
    }

    private ChargeLimitState ReadNow() => new()
    {
        Limit = _battery.LimitReadable ? _battery.Limit : null,
        StartThreshold = _battery.StartThreshold,
        ChargingPaused = _battery.ChargingPaused,
        RawValue = _battery.LimitReadable
            ? $"limit {_battery.Limit}; start {_battery.StartThreshold?.ToString() ?? "-"}; paused {_battery.ChargingPaused}"
            : "limit not reported",
    };

    public BackendOriginalState CaptureOriginal() => new()
    {
        BackendId = Id,
        CapturedUtc = DateTimeOffset.UtcNow,
        Values = new Dictionary<string, string>
        {
            ["Limit"] = _battery.LimitReadable ? _battery.Limit.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty,
            ["Start"] = _battery.StartThreshold?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
        },
    };

    public async Task<BackendWriteResult> ApplyAsync(ChargeLimitRequest request, CancellationToken cancellationToken = default)
    {
        // As the real backends: one more read of the laptop (it can hang too), then the question whether the write may still start.
        ChargeLimitState current = GetState();
        if (current.Limit is null) return NotRead();
        string? error = ChargeLimitRequestValidator.Validate(request, Capabilities, current.Limit);
        if (error is not null) return BackendWriteResult.Fail(error);
        if (request.MayStartWrite?.Invoke() == false) return BackendWriteResult.TooLate();
        if (request.Limit is not null)
        {
            int number = Interlocked.Increment(ref _limitWrites);
            try { LimitWriteStarted?.Invoke(number); } catch (Exception) { }
            if (WriteDelay(number) is TimeSpan delay)
            {
                bool readsHang = SimulatedWriteAnswer == FakeWriteAnswer.NeverReadsHang;
                if (readsHang) _readsAnswer.Reset();
                CancellationToken answerNow = Volatile.Read(ref _answerNow).Token;
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, answerNow);
                try { await Task.Delay(delay, wait.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
                finally { if (readsHang) _readsAnswer.Set(); }
            }
        }
        return Apply(request);
    }

    // As the real backends: never a write on a failed read.
    private static BackendWriteResult NotRead() => BackendWriteResult.FailBeforeWrite("The current value could not be read, so nothing was changed.");

    /// <summary>When the <paramref name="number"/>th limit write answers, or null for at once.</summary>
    private TimeSpan? WriteDelay(int number) => SimulatedWriteAnswer switch
    {
        FakeWriteAnswer.Slow => SlowWrite,
        FakeWriteAnswer.Never or FakeWriteAnswer.NeverReadsHang => SimulatedHangEndsAfter ?? Timeout.InfiniteTimeSpan,
        FakeWriteAnswer.Alternating when number % 2 == 1 => SlowWrite,
        _ => null,
    };

    private BackendWriteResult Apply(ChargeLimitRequest request)
    {
        WriteCount++;
        if (request.Limit is int limit) _battery.Limit = limit;
        if (request.ResetStartThreshold) _battery.StartThreshold = null;
        else if (request.StartThreshold is int start) _battery.StartThreshold = start;
        if (_battery.StartThreshold is int s && s > _battery.Limit - Capabilities.MinStartStopGap) _battery.StartThreshold = null;
        if (request.ChargingPaused is bool paused) _battery.ChargingPaused = paused;
        return BackendWriteResult.Ok("Applied (simulated).", GetState());
    }

    public Task<BackendWriteResult> SetLimitAsync(int limit, CancellationToken cancellationToken = default) =>
        ApplyAsync(new ChargeLimitRequest { Limit = limit }, cancellationToken);

    public Task<BackendWriteResult> SetStartThresholdAsync(int? threshold, CancellationToken cancellationToken = default) =>
        ApplyAsync(threshold is int t ? new ChargeLimitRequest { StartThreshold = t } : new ChargeLimitRequest { ResetStartThreshold = true }, cancellationToken);

    public Task<BackendWriteResult> SetChargingPausedAsync(bool paused, CancellationToken cancellationToken = default) =>
        ApplyAsync(new ChargeLimitRequest { ChargingPaused = paused }, cancellationToken);

    public Task<BackendWriteResult> RestoreAsync(BackendOriginalState original, CancellationToken cancellationToken = default) =>
        RestoreAsync(original, null, cancellationToken);

    public Task<BackendWriteResult> RestoreAsync(BackendOriginalState original, Func<bool>? mayStartWrite, CancellationToken cancellationToken = default)
    {
        if (GetState().Limit is null) return Task.FromResult(NotRead());
        if (mayStartWrite?.Invoke() == false) return Task.FromResult(BackendWriteResult.TooLate());
        _ = int.TryParse(original.Values.GetValueOrDefault("Limit"), out int limit);
        int? start = int.TryParse(original.Values.GetValueOrDefault("Start"), out int s) ? s : null;
        _battery.Limit = limit is >= 50 and <= 100 ? limit : 100;
        _battery.StartThreshold = start;
        _battery.ChargingPaused = false;
        WriteCount++;
        return Task.FromResult(BackendWriteResult.Ok("Restored (simulated).", GetState()));
    }
}

/// <summary>Picks the backend for this device. Returns null when only software reminders are possible.</summary>
public static class ChargeLimitBackendRegistry
{
    public static IReadOnlyList<IChargeLimitBackend> CreateCandidates(IWmiReader? wmi = null, IBatteryWriteExecutor? executor = null,
        WriteGateContext? gate = null)
    {
        wmi ??= new SystemManagementWmiReader();
        executor ??= new ElevatedBatteryWriteExecutor();
        gate ??= WriteGateContext.Default;
        return new IChargeLimitBackend[]
        {
            new Backends.LenovoConservationBackend(wmi, executor) { GateContext = gate },
            new Backends.LenovoThinkPadThresholdBackend(wmi, executor) { GateContext = gate },
            new Backends.AsusChargeLimitBackend(wmi, executor) { GateContext = gate },
            new Backends.DellChargeLimitBackend(wmi, executor) { GateContext = gate },
            new Backends.HpChargeLimitBackend(wmi, executor) { GateContext = gate },
        };
    }

    /// <summary>Read-only. The fake backend wins when PBC_FAKE_BATTERY=1 or PPM_FAKE_BATTERY=1.</summary>
    public static IChargeLimitBackend? Detect(IWmiReader? wmi = null, IBatteryWriteExecutor? executor = null, WriteGateContext? gate = null)
    {
        if (BatteryEnvironment.IsFakeBatteryEnabled) return FakeBattery.Shared.Backend;
        foreach (IChargeLimitBackend backend in CreateCandidates(wmi, executor, gate))
        {
            try { if (backend.Detect()) return backend; }
            catch (Exception) { }
        }
        return null;
    }
}
