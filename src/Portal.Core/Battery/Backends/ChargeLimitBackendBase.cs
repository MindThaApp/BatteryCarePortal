namespace Portal.Core.Battery.Backends;

/// <summary>Shared validation, write gating (<see cref="WriteGate"/>), plan execution and read-back for hardware backends.</summary>
public abstract class ChargeLimitBackendBase : IChargeLimitBackend
{
    private bool _interfaceFound;

    protected ChargeLimitBackendBase(IWmiReader wmi, IBatteryWriteExecutor executor, TimeProvider? time)
    {
        RealHardwareGuard.EnsureAllowed(GetType());
        Wmi = wmi;
        Executor = executor;
        Time = time ?? TimeProvider.System;
    }

    protected IWmiReader Wmi { get; }
    protected IBatteryWriteExecutor Executor { get; }
    protected TimeProvider Time { get; }

    /// <summary>Beta opt-in and other-owner inputs for the write gate. The default refuses beta.</summary>
    public WriteGateContext GateContext { get; init; } = WriteGateContext.Default;

    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract BackendConfidence Confidence { get; }
    public virtual bool RequiresElevation => true;

    /// <summary>A change can only be made through the administrator helper, as far as is known now.</summary>
    protected virtual bool NeedsHelper => RequiresElevation;

    /// <summary>The app cannot change this laptop's limit: only the helper could, and the helper of this version cannot.</summary>
    public bool HelperOnly => !GateContext.HelperCanChangeLimits && NeedsHelper;

    /// <summary>The driver refused read after read, so this is not a passing failure any more. Ends with the first read that works.</summary>
    public virtual bool ReadRefused => false;

    /// <summary>
    /// Why the last probe found no interface, as far as this backend can tell. A backend that cannot tell a missing driver
    /// from a failed query never says <see cref="OneStepCause.DriverMissing"/>.
    /// </summary>
    public virtual OneStepCause DriverCause => OneStepCause.CheckIncomplete;

    /// <summary>A new device check replaces <paramref name="previous"/>: takes over what is still true of the same laptop. Reads and writes nothing.</summary>
    public virtual void CarryOver(IChargeLimitBackend? previous) { }

    public ChargeLimitCapabilities Capabilities { get; protected set; } = ChargeLimitCapabilities.Unsupported;

    /// <summary>False when the firmware cannot report the current value; such a backend never writes.</summary>
    public virtual bool FirmwareReportsState => true;

    /// <summary>
    /// Read-only. True when the interface exists and the write gate would allow a change (verified model, or the
    /// user's beta opt-in on a backend whose writes can be read back). Another owner does not hide the backend.
    /// </summary>
    public bool Detect()
    {
        if (!ProbeInterface()) return false;
        return WriteGate.Evaluate(GateInput(planHasReadBack: true, includeOwner: false)).Allowed;
    }

    /// <summary>True when this device is on the verified-models list for this backend.</summary>
    public bool IsVerifiedDevice()
    {
        try { return VerifiedModels.IsVerified(Id, DeviceIdentity.Read(Wmi)); }
        catch (Exception) { return false; }
    }

    /// <summary>Read-only probe that ignores the write gate. For the device check and the diagnostics report.</summary>
    public bool ProbeForDiagnostics() => ProbeInterface();

    private bool ProbeInterface()
    {
        try { _interfaceFound = DetectCore(); }
        catch (Exception) { _interfaceFound = false; }
        return _interfaceFound;
    }

    /// <summary>The gate decision as it stands now, before a plan exists. For the UI.</summary>
    public WriteGateResult EvaluateGate() => WriteGate.Evaluate(GateInput(planHasReadBack: true, includeOwner: true));

    private WriteGateInput GateInput(bool planHasReadBack, bool includeOwner)
    {
        OtherOwnerClaim? owner = null;
        if (includeOwner)
        {
            try { owner = GateContext.OtherOwner(); }
            catch (Exception) { owner = new OtherOwnerClaim("Another app", Confirmed: false); }
        }
        bool beta;
        try { beta = GateContext.BetaOptIn(); }
        catch (Exception) { beta = false; }
        return new WriteGateInput(Confidence, Confidence != BackendConfidence.Simulated && IsVerifiedDevice(), beta,
            _interfaceFound, FirmwareReportsState, planHasReadBack, owner?.Name, owner?.Confirmed ?? true, HelperOnly, ReadRefused);
    }

    private static bool HasReadBackStep(BatteryWritePlan plan) => plan.EveryWriteIsVerified();

    /// <summary>Read-only probe; must also fill <see cref="Capabilities"/>.</summary>
    protected abstract bool DetectCore();

    public ChargeLimitState GetState()
    {
        try { return GetStateCore(); }
        catch (Exception ex) { return new ChargeLimitState { Message = $"Could not read the current state: {ex.Message}" }; }
    }

    protected abstract ChargeLimitState GetStateCore();

    public abstract BackendOriginalState CaptureOriginal();

    /// <summary>The state a restore of <paramref name="original"/> must read back, or null when the original is unusable.</summary>
    public ChargeLimitState? ExpectedStateAfterRestore(BackendOriginalState original)
    {
        if (original.BackendId != Id) return null;
        try { return ExpectedAfterRestoreCore(original) is { Limit: not null } expected ? expected : null; }
        catch (Exception) { return null; }
    }

    protected abstract ChargeLimitState? ExpectedAfterRestoreCore(BackendOriginalState original);

    public async Task<BackendWriteResult> ApplyAsync(ChargeLimitRequest request, CancellationToken cancellationToken = default)
    {
        WriteGateResult gate = WriteGate.Evaluate(GateInput(planHasReadBack: true, includeOwner: true));
        if (!gate.Allowed) return BackendWriteResult.Refused(gate);

        ChargeLimitState current = GetState();
        string? error = ChargeLimitRequestValidator.Validate(request, Capabilities, current.Limit);
        if (error is not null) return BackendWriteResult.FailBeforeWrite(error);
        if (current.Limit is null) return NotRead(current);

        BatteryWritePlan? plan;
        try { plan = BuildPlan(request, current, out error); }
        catch (Exception ex) { return BackendWriteResult.FailBeforeWrite(ex.Message); }
        if (plan is null)
        {
            return error is null
                ? BackendWriteResult.Ok("Already set.", current) with { ReadBackCheck = ReadBackVerifier.Compare(request, current) }
                : BackendWriteResult.FailBeforeWrite(error);
        }

        gate = WriteGate.Evaluate(GateInput(HasReadBackStep(plan), includeOwner: false));
        if (!gate.Allowed) return BackendWriteResult.Refused(gate);

        BackendWriteResult result = await RunPlanAsync(plan, request.AllowElevationPrompt, request.MayStartWrite, cancellationToken).ConfigureAwait(false);
        return VerifyAfterWrite(result, state => ReadBackVerifier.Compare(request, state));
    }

    public Task<BackendWriteResult> SetLimitAsync(int limit, CancellationToken cancellationToken = default) =>
        ApplyAsync(new ChargeLimitRequest { Limit = limit }, cancellationToken);

    public Task<BackendWriteResult> SetStartThresholdAsync(int? threshold, CancellationToken cancellationToken = default) =>
        ApplyAsync(threshold is int t ? new ChargeLimitRequest { StartThreshold = t } : new ChargeLimitRequest { ResetStartThreshold = true }, cancellationToken);

    public Task<BackendWriteResult> SetChargingPausedAsync(bool paused, CancellationToken cancellationToken = default) =>
        ApplyAsync(new ChargeLimitRequest { ChargingPaused = paused }, cancellationToken);

    public Task<BackendWriteResult> RestoreAsync(BackendOriginalState original, CancellationToken cancellationToken = default) =>
        RestoreAsync(original, mayStartWrite: null, cancellationToken);

    public async Task<BackendWriteResult> RestoreAsync(BackendOriginalState original, Func<bool>? mayStartWrite, CancellationToken cancellationToken = default)
    {
        if (original.BackendId != Id) return BackendWriteResult.FailBeforeWrite("The saved original values belong to a different backend.");
        WriteGateResult gate = WriteGate.Evaluate(GateInput(planHasReadBack: true, includeOwner: true));
        if (!gate.Allowed) return BackendWriteResult.Refused(gate);
        if (ExpectedStateAfterRestore(original) is not { } expected)
            return BackendWriteResult.FailBeforeWrite("The saved original values are incomplete, so nothing was changed.");

        BatteryWritePlan? plan;
        string? error;
        ChargeLimitState current = GetState();
        if (current.Limit is null) return NotRead(current);
        try { plan = BuildRestorePlan(original, current, out error); }
        catch (Exception ex) { return BackendWriteResult.FailBeforeWrite(ex.Message); }
        if (plan is null)
        {
            return error is null
                ? BackendWriteResult.Ok("Already at the original values.", current) with { ReadBackCheck = ReadBackVerifier.CompareRestore(expected, current) }
                : BackendWriteResult.FailBeforeWrite(error);
        }

        gate = WriteGate.Evaluate(GateInput(HasReadBackStep(plan), includeOwner: false));
        if (!gate.Allowed) return BackendWriteResult.Refused(gate);

        BackendWriteResult result = await RunPlanAsync(plan, allowPrompt: true, mayStartWrite, cancellationToken).ConfigureAwait(false);
        return VerifyAfterWrite(result, state => ReadBackVerifier.CompareRestore(expected, state));
    }

    /// <summary>After a successful plan run the app reads the state itself; a mismatch turns the result into a failure.</summary>
    private BackendWriteResult VerifyAfterWrite(BackendWriteResult result, Func<ChargeLimitState, ReadBackCheck> compare)
    {
        if (!result.Success) return result;
        ChargeLimitState after = GetState();
        ReadBackCheck check = compare(after);
        return check switch
        {
            ReadBackCheck.Mismatch => result with
            {
                Success = false,
                ReadBack = after,
                ReadBackCheck = check,
                Message = $"The firmware reports a different value after the change (read back {after.RawValue ?? after.Limit?.ToString() ?? "nothing"}).",
            },
            ReadBackCheck.Unreadable => result with { ReadBack = result.ReadBack ?? after, ReadBackCheck = check },
            _ => result with { ReadBack = after, ReadBackCheck = check },
        };
    }

    /// <summary>Nothing is ever written to a laptop whose current value could not be read first.</summary>
    private static BackendWriteResult NotRead(ChargeLimitState current) =>
        BackendWriteResult.FailBeforeWrite(current.Message ?? "The current value could not be read, so nothing was changed.");

    /// <summary>Returns null with a null error when nothing needs to change, or null with an error to refuse.</summary>
    protected abstract BatteryWritePlan? BuildPlan(ChargeLimitRequest request, ChargeLimitState current, out string? error);

    protected abstract BatteryWritePlan? BuildRestorePlan(BackendOriginalState original, ChargeLimitState current, out string? error);

    /// <summary>
    /// Runs the plan's writes. <paramref name="mayStartWrite"/> (<see cref="ChargeLimitRequest.MayStartWrite"/>) is asked
    /// here, after every read that built the plan, and right before each way to write.
    /// </summary>
    protected virtual async Task<BackendWriteResult> RunPlanAsync(BatteryWritePlan plan, bool allowPrompt, Func<bool>? mayStartWrite, CancellationToken cancellationToken)
    {
        if (!HasReadBackStep(plan))
            return BackendWriteResult.FailBeforeWrite("This change cannot be read back from the firmware, so it was not made.") with { Refusal = WriteRefusal.NoReadBack };
        // The last guard before the helper, whatever the gate said earlier (the driver may have refused the direct write since).
        if (!GateContext.HelperCanChangeLimits)
            return BackendWriteResult.Refused(WriteGate.Evaluate(GateInput(planHasReadBack: true, includeOwner: false) with { HelperOnly = true }));
        if (!allowPrompt) return BackendWriteResult.ElevationNeeded();
        if (mayStartWrite?.Invoke() == false) return BackendWriteResult.TooLate();
        // The helper's own checks can hang too, after the approval: it asks once more itself, right before its first write.
        BatteryWritePlanResult result = await Executor.ExecuteAsync(plan.WithDeadline(Time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        if (result.Cancelled) return BackendWriteResult.UserCancelled();
        if (result is { Expired: true, WritesAttempted: false }) return BackendWriteResult.TooLate();
        ChargeLimitState readBack = GetState();
        if (!result.Ok)
        {
            bool verifyFailed = result.FailedStep >= 0 && result.FailedStep < plan.Steps.Count &&
                plan.Steps[result.FailedStep].Kind is BatteryWriteStepKind.VerifyDeviceIoControlBit or BatteryWriteStepKind.VerifyWmiProperty;
            return new BackendWriteResult
            {
                Success = false,
                Message = result.Message ?? "The firmware rejected the change.",
                ReadBack = readBack,
                ReadBackCheck = verifyFailed ? ReadBackCheck.Mismatch : ReadBackCheck.NotChecked,
                NotAttempted = !result.WritesAttempted,
            };
        }
        return BackendWriteResult.Ok("Applied.", readBack);
    }

    protected BackendOriginalState NewOriginal(Dictionary<string, string> values) =>
        new() { BackendId = Id, CapturedUtc = Time.GetUtcNow(), Values = values };
}
