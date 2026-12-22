using System.Diagnostics;
using Microsoft.Windows.AppLifecycle;

namespace BatteryCarePortal;

/// <summary>
/// Relaunches the app after a language change. The new copy waits for the exiting process to release the single-instance registration.
/// </summary>
internal static class AppRestart
{
    public const string LanguageSwitchedArg = "--language-switched";
    private const string WaitPidPrefix = "--wait-pid=";

    public static bool HasArg(string arg) =>
        Environment.GetCommandLineArgs().Skip(1).Any(a => string.Equals(a, arg, StringComparison.OrdinalIgnoreCase));

    private static int? PreviousPid()
    {
        string? arg = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault(a => a.StartsWith(WaitPidPrefix, StringComparison.OrdinalIgnoreCase));
        return arg is not null && int.TryParse(arg[WaitPidPrefix.Length..], out int pid) ? pid : null;
    }

    public static void WaitForPreviousInstance()
    {
        if (PreviousPid() is not { } pid) return;
        try
        {
            using Process previous = Process.GetProcessById(pid);
            previous.WaitForExit(10000);
        }
        catch (Exception) { /* already gone */ }
    }

    public static bool Launch(params string[] args)
    {
        string[] all = args.Append(WaitPidPrefix + Environment.ProcessId).ToArray();
        try
        {
            Windows.ApplicationModel.Core.AppRestartFailureReason reason = AppInstance.Restart(string.Join(' ', all));
            if (reason == Windows.ApplicationModel.Core.AppRestartFailureReason.RestartPending) return true;
        }
        catch (Exception) { }

        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return false;
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
            foreach (string a in all) info.ArgumentList.Add(a);
            Process.Start(info)?.Dispose();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
