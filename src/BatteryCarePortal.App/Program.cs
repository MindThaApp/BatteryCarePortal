using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Portal.Core.Battery;
using Portal.Core.Services;

namespace BatteryCarePortal;

public static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
#if DEBUG
        if (args.Contains("--crash-test")) return CrashReporting.RunCrashTest();
#endif
        // The launch guard runs first: before any hardware access, before any settings are read.
        LaunchOptions options = LaunchGuard.Parse(args, Environment.GetEnvironmentVariable);
        string? packageFolder = AppDataPaths.TryPackageLocalFolder();
        if (LaunchGuard.Refusal(options, packaged: packageFolder is not null, packageFolder, AppDataPaths.RealLocalAppData()) is { } refusal)
        {
            System.Diagnostics.Debug.WriteLine(refusal);
            try { Console.Error.WriteLine(refusal); } catch (Exception) { }
            return LaunchGuard.RefusedExitCode;
        }

        if (options.CheckRun && AppComposition.BeginCheckRun(options) is int failed) return failed;

        WinRT.ComWrappersSupport.InitializeComWrappers();
        AppRestart.WaitForPreviousInstance();
        if (RedirectToRunningInstance()) return 0;

        if (AppComposition.ComposeProviders() is int refused) return refused;

        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        AppComposition.Log("clean exit, code 0");
        return 0;
    }

    private static bool RedirectToRunningInstance()
    {
        // A check run never joins (or answers for) the real app's instance.
        AppInstance mainInstance = AppInstance.FindOrRegisterForKey(AppComposition.InstanceKey);
        if (mainInstance.IsCurrent)
        {
            mainInstance.Activated += (_, e) => App.Instance?.OnRedirectedActivation(e);
            ShowSignal.Listen(AppComposition.InstanceKey, () => App.Instance?.ShowFromSignal());
            return false;
        }

        if (!TestMode.Quiet) AllowSetForegroundWindow(mainInstance.ProcessId);
        // A notification click or another COM start: this short-lived copy never registers for notifications (the running
        // copy keeps the clicks and its registration) and never reads its activation arguments, which would end it. It only
        // asks the running copy to show its window.
        if (!LaunchActivation.MayReadActivation(Environment.GetCommandLineArgs().Skip(1)))
        {
            bool signalled = ShowSignal.Raise(AppComposition.InstanceKey);
            AppComposition.Log($"notification or COM start: asked running instance {mainInstance.ProcessId} to show its window ({(signalled ? "sent" : "no listener")}); activation not read");
            return true;
        }

        AppActivationArguments activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        AppComposition.Log($"redirected to running instance {mainInstance.ProcessId}");
        // Redirect off the STA thread; awaiting it here would block without pumping COM.
        Task.Run(() => mainInstance.RedirectActivationToAsync(activation).AsTask()).Wait();
        return true;
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint processId);
}

/// <summary>
/// "Show your window", from a second copy that may not read its activation arguments to the running copy with the same
/// instance key. A named event in this session; it carries nothing else.
/// </summary>
internal static class ShowSignal
{
    private static EventWaitHandle? _event;
    private static RegisteredWaitHandle? _wait;

    private static string Name(string instanceKey) => @"Local\BatteryCarePortal-show-" + instanceKey;

    /// <summary>First instance: calls <paramref name="show"/> (on a pool thread) each time a second copy raises the signal.</summary>
    public static void Listen(string instanceKey, Action show)
    {
        try
        {
            _event = new EventWaitHandle(false, EventResetMode.AutoReset, Name(instanceKey));
            _wait = ThreadPool.RegisterWaitForSingleObject(_event, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false);
        }
        catch (Exception) { }
    }

    /// <summary>Second copy: true when a running copy listens and was signalled.</summary>
    public static bool Raise(string instanceKey)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(Name(instanceKey), out EventWaitHandle? handle)) return false;
            using (handle) return handle.Set();
        }
        catch (Exception) { return false; }
    }
}

/// <summary>
/// What this process runs with: the launch options, the data paths and the battery providers. Set once in
/// <see cref="Program"/> before the app starts; everything else reads it from here.
/// </summary>
internal static class AppComposition
{
    private static BatteryProviders? _providers;

    public static LaunchOptions Options { get; private set; } = new();

    public static bool IsCheckRun => Options.CheckRun;

    public static string InstanceKey { get; private set; } = "main";

    public static BatteryProviders Providers =>
        _providers ?? throw new InvalidOperationException("The battery providers are composed in Program.Main.");

    /// <summary>Locks the process to the check run: simulated battery, own data root, real hardware refused. Returns an exit code on failure.</summary>
    public static int? BeginCheckRun(LaunchOptions options)
    {
        Options = options;
        RealHardwareGuard.LockProcessToCheckRun();
        RealHardwareGuard.ViolationHandler = type =>
        {
            Log($"REFUSED: real hardware provider {type.FullName} in a check run; exiting with code {LaunchGuard.RealProviderExitCode}");
            Environment.Exit(LaunchGuard.RealProviderExitCode);
        };
        BatteryEnvironment.ForceSimulated();
        try
        {
            AppDataPaths paths = AppDataPaths.ForCheckRun(options.DataRoot!);
            Directory.CreateDirectory(paths.Root);
            AppDataPaths.Current = paths;
            CheckRunLog.Configure(paths.LogsFolder);
            InstanceKey = "check-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(paths.Root.ToUpperInvariant())))[..16];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            try { Console.Error.WriteLine($"Battery Care Portal check run: the data root cannot be used ({ex.Message})."); } catch (Exception) { }
            return LaunchGuard.RefusedExitCode;
        }
        Log($"check run start: pid {Environment.ProcessId}, switches [{string.Join(' ', options.Switches)}], data root {AppDataPaths.Current.Root}, " +
            $"packaged {AppDataPaths.TryPackageLocalFolder() is not null}, off-screen {TestMode.OffScreen}, exit after {options.ExitAfterSeconds?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} s");
        return null;
    }

    /// <summary>The single composition point. A check run that would load any real provider is refused here, before the app starts.</summary>
    public static int? ComposeProviders()
    {
        // A normal start reads the fake-battery flag file from its own data folder first, as before.
        if (!IsCheckRun) BatteryEnvironment.ConfigureFlagFile(AppDataPaths.Current.FlagFolder);
        // Only a check run reads its start file, from the data root the launch guard accepted.
        _providers = BatteryProviders.Compose(IsCheckRun, BatteryEnvironment.IsFakeBatteryEnabled, AppDataPaths.Current.LocalAppData,
            IsCheckRun ? AppDataPaths.Current.Root : null);
        if (IsCheckRun) Log("start file: " + (_providers.Start.FromFile
            ? $"limit {_providers.Start.Limit?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "default"}, readable {_providers.Start.LimitReadable}, Power Plan Manager {_providers.Start.PowerPlanManagerManagesCharging}, write answer {_providers.Start.WriteAnswer}, hang ends after {(_providers.Start.HangEndsAfter is TimeSpan hang ? hang.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " s" : "never")}"
            : "none or not used, defaults"));
        // Counted in the log so a check can see that a step wrote nothing (for example Check again while not answered).
        // With the time from the newest click to the write's start (the reads under the lock included), the time a click
        // is good for (ChargeWriteLock.ClickValidFor) is checked against.
        if (IsCheckRun) FakeBattery.Shared.Backend.LimitWriteStarted += n => Log($"simulated limit write {n} started, " +
            (ChargeWriteLock.Process.SinceNewestClick is TimeSpan since ? $"{since.TotalMilliseconds:0} ms after the newest click" : "no click yet"));
        return VerifyProviders("start");
    }

    /// <summary>In a check run, logs the loaded provider types and refuses when any is real. Null when fine.</summary>
    public static int? VerifyProviders(string when)
    {
        if (!IsCheckRun || _providers is not { } providers) return null;
        Log($"providers loaded ({when}): {string.Join(", ", providers.LoadedProviderTypes.Select(t => t.FullName))}");
        IReadOnlyList<Type> real = providers.RealProviderTypesLoaded;
        if (real.Count == 0) return null;
        Log($"REFUSED: real providers in a check run: {string.Join(", ", real.Select(t => t.FullName))}; exiting with code {LaunchGuard.RealProviderExitCode}");
        return LaunchGuard.RealProviderExitCode;
    }

    /// <summary>Check runs only: one line in &lt;data-root&gt;\logs\check-run.log.</summary>
    public static void Log(string line)
    {
        if (IsCheckRun) CheckRunLog.Write(line);
    }
}
