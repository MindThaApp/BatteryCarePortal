namespace Portal.Core.Battery;

/// <summary>Thrown when a check run tries to create a provider that reads or writes real battery hardware.</summary>
public sealed class RealHardwareRefusedException(Type provider)
    : InvalidOperationException($"Check run: the real hardware provider {provider.FullName} is not allowed.")
{
    public Type Provider { get; } = provider;
}

/// <summary>
/// The fail-closed tripwire for check runs. Every provider that touches real hardware (WMI, the battery driver, vendor
/// backends and drivers, the elevated helper, the energy meters, the Store) calls <see cref="EnsureAllowed"/> from its
/// constructor. In a check run the call refuses, so no real provider can ever be created, whatever code path asks for one.
/// </summary>
public static class RealHardwareGuard
{
    private static volatile bool _processCheckRun;
    private static readonly AsyncLocal<bool?> Scoped = new();

    /// <summary>True for the whole process after <see cref="LockProcessToCheckRun"/>, or inside a <see cref="CheckRunScope"/>.</summary>
    public static bool IsCheckRun => Scoped.Value ?? _processCheckRun;

    /// <summary>Called on a refusal in a locked check-run process, before the exception is thrown (the app logs and exits).</summary>
    public static Action<Type>? ViolationHandler { get; set; }

    /// <summary>One way: a check-run process can never go back to real hardware.</summary>
    public static void LockProcessToCheckRun() => _processCheckRun = true;

    /// <summary>A check run for the current async flow only (tests), so parallel tests are not affected.</summary>
    public static IDisposable CheckRunScope()
    {
        bool? previous = Scoped.Value;
        Scoped.Value = true;
        return new Restore(previous);
    }

    /// <summary>Refuses (throws <see cref="RealHardwareRefusedException"/>) in a check run; does nothing otherwise.</summary>
    public static void EnsureAllowed(Type realProvider)
    {
        if (!IsCheckRun) return;
        if (Scoped.Value is null) ViolationHandler?.Invoke(realProvider);
        throw new RealHardwareRefusedException(realProvider);
    }

    private sealed class Restore(bool? previous) : IDisposable
    {
        public void Dispose() => Scoped.Value = previous;
    }
}
