namespace Portal.Core.Services;

/// <summary>Lifecycle phase of a visual-first command.</summary>
public enum VisualCommandPhase
{
    Idle,
    Running,
    Succeeded,
    RolledBack,
}

/// <summary>Result of a visual-first command execution, including whether visual state was rolled back.</summary>
public sealed record VisualCommandOutcome<TState, TResult>(
    bool Succeeded,
    bool RolledBack,
    bool WasBusy,
    TState PreviousState,
    TState AttemptedState,
    TResult? Result = default,
    Exception? Error = null);

/// <summary>
/// Runs user commands using the visual-first pattern: applies immediate visual feedback
/// synchronously before awaiting asynchronous work, prevents concurrent re-entry, and
/// rolls back the visual state honestly if the work fails or throws.
/// </summary>
public sealed class VisualFirstRunner
{
    private bool _busy;

    public bool IsBusy => _busy;

    public VisualCommandPhase Phase { get; private set; } = VisualCommandPhase.Idle;

    public event Action<VisualCommandPhase>? PhaseChanged;

    /// <summary>
    /// Executes an asynchronous command with immediate visual feedback and rollback on failure.
    /// </summary>
    public async Task<VisualCommandOutcome<TState, TResult>> ExecuteAsync<TState, TResult>(
        TState previousState,
        TState optimisticState,
        Action<TState> applyVisual,
        Func<Task<TResult>> workAsync,
        Func<TResult, bool> isSuccess,
        Action<TState> rollbackVisual)
    {
        ArgumentNullException.ThrowIfNull(applyVisual);
        ArgumentNullException.ThrowIfNull(workAsync);
        ArgumentNullException.ThrowIfNull(isSuccess);
        ArgumentNullException.ThrowIfNull(rollbackVisual);

        if (_busy)
        {
            return new VisualCommandOutcome<TState, TResult>(
                Succeeded: false,
                RolledBack: false,
                WasBusy: true,
                PreviousState: previousState,
                AttemptedState: optimisticState);
        }

        _busy = true;
        SetPhase(VisualCommandPhase.Running);
        applyVisual(optimisticState);

        try
        {
            TResult result = await workAsync();
            if (isSuccess(result))
            {
                SetPhase(VisualCommandPhase.Succeeded);
                return new VisualCommandOutcome<TState, TResult>(
                    Succeeded: true,
                    RolledBack: false,
                    WasBusy: false,
                    PreviousState: previousState,
                    AttemptedState: optimisticState,
                    Result: result);
            }

            rollbackVisual(previousState);
            SetPhase(VisualCommandPhase.RolledBack);
            return new VisualCommandOutcome<TState, TResult>(
                Succeeded: false,
                RolledBack: true,
                WasBusy: false,
                PreviousState: previousState,
                AttemptedState: optimisticState,
                Result: result);
        }
        catch (Exception ex)
        {
            rollbackVisual(previousState);
            SetPhase(VisualCommandPhase.RolledBack);
            return new VisualCommandOutcome<TState, TResult>(
                Succeeded: false,
                RolledBack: true,
                WasBusy: false,
                PreviousState: previousState,
                AttemptedState: optimisticState,
                Error: ex);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>
    /// Executes a void-returning asynchronous command (such as saving a setting) with immediate
    /// visual feedback and rollback if an exception is thrown.
    /// </summary>
    public Task<VisualCommandOutcome<TState, bool>> ExecuteAsync<TState>(
        TState previousState,
        TState optimisticState,
        Action<TState> applyVisual,
        Func<Task> workAsync,
        Action<TState> rollbackVisual)
    {
        ArgumentNullException.ThrowIfNull(workAsync);
        return ExecuteAsync(
            previousState,
            optimisticState,
            applyVisual,
            async () =>
            {
                await workAsync();
                return true;
            },
            ok => ok,
            rollbackVisual);
    }

    private void SetPhase(VisualCommandPhase phase)
    {
        Phase = phase;
        PhaseChanged?.Invoke(phase);
    }
}
