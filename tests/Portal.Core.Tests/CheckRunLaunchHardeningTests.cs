using System.Diagnostics;
using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Check runs: the data-root check judges the real target of a path (no \\?\ prefix or folder link gets past it), a
/// link activation never starts a check run, and the check run's start file sets the simulated battery only in a check run.
/// </summary>
public sealed class CheckRunLaunchHardeningTests : IDisposable
{
    private const string LocalAppData = @"C:\Users\someone\AppData\Local";
    private const string PackageLocalFolder = @"C:\Users\someone\AppData\Local\Packages\MindtheApp.BatteryCarePortal_abc123\LocalState";
    private static readonly Func<string, string?> NoEnvironment = _ => null;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bcp-launch-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _links = new();

    public CheckRunLaunchHardeningTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        // Links first, one by one and never recursively: removing a junction removes only the link, never its target.
        foreach (string link in _links)
        {
            try
            {
                if (new DirectoryInfo(link).LinkTarget is not null) Directory.Delete(link);
            }
            catch (IOException) { }
        }
        // Then only the folder this test class created under %TEMP%, which no longer holds a link.
        try
        {
            if (Directory.Exists(_root) && !Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories)
                    .Any(p => new FileInfo(p).Attributes.HasFlag(FileAttributes.ReparsePoint)))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
    }

    private static string? Refusal(string root, string localAppData = LocalAppData, string? packageFolder = PackageLocalFolder) =>
        LaunchGuard.Refusal(LaunchGuard.Parse(["--check-run", "--offscreen", "--data-root=" + root], NoEnvironment), packaged: false, packageFolder, localAppData);

    private string Junction(string name, string target)
    {
        string link = Path.Combine(_root, name);
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using (Process p = Process.Start(psi)!)
        {
            p.WaitForExit(10_000);
        }
        _links.Add(link);
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
        return link;
    }

    // ---- data root: the real target is judged ----------------------------------------------------------------------

    [Theory]
    [InlineData(@"\\?\" + LocalAppData)]
    [InlineData(@"\\?\" + PackageLocalFolder)]
    [InlineData(@"\\?\C:\Users\someone\AppData\Local\BatteryCarePortal\run1")]
    [InlineData(@"\\.\" + PackageLocalFolder)]
    [InlineData(@"\\?\c:\users\SOMEONE\appdata\local\packages\x")]
    public void A_device_path_prefix_does_not_get_past_the_data_root_check(string root)
    {
        Assert.NotNull(Refusal(root));
    }

    // Only a drive-letter folder is accepted: device-namespace, volume and network forms can name the real data without
    // looking like it, so they are refused outright (fail closed), whatever folder they name.
    [Theory]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume3\Users\someone\AppData\Local\Packages\MindtheApp.BatteryCarePortal_abc123\LocalState")]
    [InlineData(@"\\.\GLOBALROOT\Device\HarddiskVolume3\checks\bcp")]
    [InlineData(@"\\?\Volume{01234567-89ab-cdef-0123-456789abcdef}\Users\someone\AppData\Local\Packages\x")]
    [InlineData(@"\\?\Volume{01234567-89ab-cdef-0123-456789abcdef}\checks\bcp")]
    [InlineData(@"\\localhost\C$\Users\someone\AppData\Local\Packages\x")]
    [InlineData(@"\\server\share\checks\bcp")]
    [InlineData(@"\\?\UNC\localhost\c$\Users\someone\AppData\Local\Packages\x")]
    [InlineData(@"\\.\UNC\server\share\checks")]
    [InlineData(@"\??\UNC\server\share\checks")]
    [InlineData(@"\\?\D:")]
    public void A_data_root_that_is_not_a_drive_letter_folder_is_refused(string root)
    {
        Assert.NotNull(Refusal(root));
        Assert.Null(LaunchGuard.DriveLetterPath(root));
    }

    [Theory]
    [InlineData(@"D:\checks\bcp", @"D:\checks\bcp")]
    [InlineData(@"\\?\D:\checks\bcp\", @"D:\checks\bcp")]
    [InlineData(@"\\.\d:\checks", @"d:\checks")]
    [InlineData(@"\??\D:\checks", @"D:\checks")]
    [InlineData(@"D:/checks/bcp", @"D:\checks\bcp")]
    public void A_drive_letter_folder_is_accepted_without_its_prefix(string root, string expected)
    {
        Assert.Equal(expected, LaunchGuard.DriveLetterPath(root));
    }

    [Fact]
    public void A_folder_link_to_a_volume_is_refused()
    {
        // A mount of the system volume inside a test folder: the path below it could reach the real data.
        string volume = VolumeOf(Path.GetPathRoot(Path.GetTempPath())!);
        string mount = Junction("mnt", volume);
        string real = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.NotNull(Refusal(Path.Combine(mount, real[3..], "Packages", "x"), real, packageFolder: null));
        Assert.NotNull(Refusal(Path.Combine(mount, "checks", "bcp"), real, packageFolder: null));
        Assert.Null(LaunchGuard.ResolveRealPathOrNull(Path.Combine(mount, "checks")));
    }

    [Fact]
    public void A_folder_link_loop_is_refused()
    {
        string a = Path.Combine(_root, "loop-a");
        string b = Path.Combine(_root, "loop-b");
        Directory.CreateDirectory(b);
        Junction("loop-a", b);
        Directory.Delete(b);
        Junction("loop-b", a);

        Assert.NotNull(Refusal(Path.Combine(a, "run"), LocalAppData, packageFolder: null));
        Assert.Null(LaunchGuard.ResolveRealPathOrNull(Path.Combine(a, "run")));
    }

    private static string VolumeOf(string driveRoot)
    {
        var buffer = new System.Text.StringBuilder(64);
        Assert.True(GetVolumeNameForVolumeMountPointW(driveRoot, buffer, (uint)buffer.Capacity));
        return buffer.ToString();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string mountPoint, System.Text.StringBuilder volumeName, uint bufferLength);

    [Fact]
    public void A_device_path_to_a_separate_folder_is_still_allowed()
    {
        Assert.Null(Refusal(@"\\?\D:\checks\bcp"));
    }

    [Fact]
    public void A_folder_link_to_the_real_local_app_data_is_refused()
    {
        string real = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string link = Junction("to-localappdata", real);

        Assert.NotNull(Refusal(link, real, packageFolder: null));
        // A folder below the link that does not exist yet is judged by the link's target too.
        Assert.NotNull(Refusal(Path.Combine(link, "Packages", "x"), real, packageFolder: null));
        Assert.NotNull(Refusal(Path.Combine(link, "BatteryCarePortal", "run"), real, packageFolder: null));
        Assert.NotNull(Refusal(@"\\?\" + link, real, packageFolder: null));
    }

    [Fact]
    public void A_folder_link_to_a_separate_folder_is_allowed()
    {
        string target = Path.Combine(_root, "target");
        Directory.CreateDirectory(target);
        string link = Junction("to-target", target);
        string real = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // The temp folder is below %LOCALAPPDATA% on most PCs; it is allowed as before.
        Assert.Null(Refusal(link, real, packageFolder: null));
    }

    [Fact]
    public void Resolve_real_path_strips_the_prefix_and_follows_links()
    {
        string target = Path.Combine(_root, "real");
        Directory.CreateDirectory(target);
        string link = Junction("link", target);

        Assert.Equal(@"C:\x\y", LaunchGuard.ResolveRealPath(@"\\?\C:\x\y"), ignoreCase: true);
        // Short names (a %TEMP% like C:\Users\ABCDEF~1) are expanded too, so the target is compared in its long form.
        Assert.Equal(Path.Combine(LaunchGuard.ResolveRealPath(target), "sub"), LaunchGuard.ResolveRealPath(Path.Combine(link, "sub")), ignoreCase: true);
        Assert.DoesNotContain("~", LaunchGuard.ResolveRealPath(Path.Combine(link, "sub")), StringComparison.Ordinal);
    }

    // ---- link activation -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("----ms-protocol:battery-care-portal:open", "--data-root=C:\\Temp\\x", "--check-run")]
    [InlineData("battery-care-portal:open", "--offscreen", "--data-root=C:\\Temp\\x")]
    [InlineData("BATTERY-CARE-PORTAL://x", "--exit-after=5", "--data-root=C:\\Temp\\x")]
    [InlineData("--data-root=C:\\Temp\\x", "--check-run", "----ms-protocol:battery-care-portal:--check-run")]
    public void A_link_activation_never_starts_a_check_run_or_sets_a_data_root(string a, string b, string c)
    {
        LaunchOptions options = LaunchGuard.Parse([a, b, c], NoEnvironment);

        Assert.True(LaunchGuard.IsLinkActivation([a, b, c]));
        Assert.False(options.CheckRun);
        Assert.Null(options.DataRoot);
        Assert.False(options.OffScreen);
        Assert.Null(options.ExitAfterSeconds);
        // Packaged, it is a normal start.
        Assert.Null(LaunchGuard.Refusal(options, packaged: true, PackageLocalFolder, LocalAppData));
    }

    [Fact]
    public void A_normal_check_run_is_not_a_link_activation()
    {
        string[] args = ["--check-run", "--data-root=C:\\Temp\\x"];
        Assert.False(LaunchGuard.IsLinkActivation(args));
        Assert.True(LaunchGuard.Parse(args, NoEnvironment).CheckRun);
    }

    // ---- the check run's start file -----------------------------------------------------------------------------

    // The exact contents documented in docs\CHECK-RUNS.md.
    public const string LimitOn80 = """{ "Version": 1, "Limit": 80 }""";
    public const string LimitUnreadable = """{ "Version": 1, "LimitReadable": false }""";
    public const string PpmManaging = """{ "Version": 1, "Limit": 80, "PowerPlanManagerManagesCharging": true }""";

    private string StartFile(string content)
    {
        string root = Path.Combine(_root, "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, CheckRunStart.FileName), content);
        return root;
    }

    [Fact]
    public void The_start_file_sets_the_simulated_limit_in_a_check_run()
    {
        CheckRunStart start = CheckRunStart.Load(checkRun: true, StartFile(LimitOn80));
        Assert.True(start.FromFile);
        Assert.Equal(80, start.Limit);

        var battery = new FakeBattery();
        start.ApplyTo(battery);
        Assert.Equal(80, battery.Backend.GetState().Limit);
        Assert.Null(battery.Backend.SimulatedOtherOwner);
    }

    [Fact]
    public void The_start_file_can_make_the_limit_unreadable()
    {
        CheckRunStart start = CheckRunStart.Load(true, StartFile(LimitUnreadable));
        var battery = new FakeBattery();
        start.ApplyTo(battery);
        Assert.Null(battery.Backend.GetState().Limit);
    }

    [Fact]
    public void The_start_file_can_make_power_plan_manager_manage_charging()
    {
        CheckRunStart start = CheckRunStart.Load(true, StartFile(PpmManaging));
        var battery = new FakeBattery();
        start.ApplyTo(battery);
        Assert.Equal(80, battery.Backend.GetState().Limit);
        Assert.NotNull(battery.Backend.SimulatedOtherOwner);

        var controller = new ChargeLimitController(battery.Backend, new OriginalStateStore(_root), new ChargeIntentStore(_root), writeLock: new ChargeWriteLock());
        WriteGateResult gate = controller.EvaluateGate();
        Assert.False(gate.Allowed);
        Assert.Equal(WriteRefusal.OtherOwner, gate.Refusal);
    }

    [Fact]
    public void A_normal_launch_never_reads_the_start_file()
    {
        string root = StartFile(PpmManaging);
        CheckRunStart start = CheckRunStart.Load(checkRun: false, root);
        Assert.False(start.FromFile);
        Assert.Equal(CheckRunStart.Default, start);

        // Composition outside a check run ignores it too, even with the simulated battery switched on.
        BatteryProviders providers = BatteryProviders.Compose(checkRun: false, simulatedRequested: true, LocalAppData, checkRunDataRoot: root);
        Assert.False(providers.Start.FromFile);
    }

    [Fact]
    public void A_normal_launch_cannot_read_it_even_when_the_file_is_held_open()
    {
        string root = StartFile(LimitOn80);
        // Held without sharing: any attempt to read it would fail; a normal launch never tries.
        using var held = new FileStream(Path.Combine(root, CheckRunStart.FileName), FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(CheckRunStart.Default, CheckRunStart.Load(false, root));
        // A check run that cannot read it falls back to the defaults without throwing.
        Assert.Equal(CheckRunStart.Default, CheckRunStart.Load(true, root));
    }

    [Theory]
    [InlineData("{ this is not JSON")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{ "Limit": 80 }""")]
    [InlineData("""{ "Version": 2, "Limit": 80 }""")]
    [InlineData("""{ "Version": 1, "Limit": 40 }""")]
    [InlineData("""{ "Version": 1, "Limit": 101 }""")]
    [InlineData("""{ "Version": 1, "Limit": "80" }""")]
    [InlineData("""{ "Version": 1, "Limit": 80.5 }""")]
    [InlineData("""{ "Version": 1, "Limit": 80, "Firmware": "write" }""")]
    [InlineData("""{ "Version": 1, "LimitReadable": "no" }""")]
    [InlineData("""{ "Version": 1, "PowerPlanManagerManagesCharging": 1 }""")]
    [InlineData("""{ "Version": 1, "Limit": 80 } trailing""")]
    public void Unknown_or_invalid_content_falls_back_to_the_defaults_and_never_throws(string content)
    {
        CheckRunStart start = CheckRunStart.Load(true, StartFile(content));
        Assert.Equal(CheckRunStart.Default, start);
        var battery = new FakeBattery();
        start.ApplyTo(battery);
        Assert.Equal(100, battery.Backend.GetState().Limit);
        Assert.Null(battery.Backend.SimulatedOtherOwner);
    }

    [Fact]
    public void A_missing_file_an_oversized_file_or_a_folder_in_its_place_gives_the_defaults()
    {
        Assert.Equal(CheckRunStart.Default, CheckRunStart.Load(true, Path.Combine(_root, "no-such-folder")));
        Assert.Equal(CheckRunStart.Default, CheckRunStart.Load(true, null));

        string big = StartFile("{ \"Version\": 1, \"Limit\": 80" + new string(' ', 70_000) + "}");
        Assert.Equal(CheckRunStart.Default, CheckRunStart.Load(true, big));

        string folderInPlace = Path.Combine(_root, "folder-in-place");
        Directory.CreateDirectory(Path.Combine(folderInPlace, CheckRunStart.FileName));
        Assert.Equal(CheckRunStart.Default, CheckRunStart.Load(true, folderInPlace));
    }

    [Fact]
    public void Reading_the_start_file_never_changes_it()
    {
        string root = StartFile(PpmManaging);
        string path = Path.Combine(root, CheckRunStart.FileName);
        DateTime written = File.GetLastWriteTimeUtc(path);
        byte[] before = File.ReadAllBytes(path);

        CheckRunStart.Load(true, root).ApplyTo(new FakeBattery());

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void Check_run_docs_list_the_exact_start_file_contents()
    {
        string doc = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "docs", "CHECK-RUNS.md"));
        Assert.Contains(CheckRunStart.FileName, doc, StringComparison.Ordinal);
        Assert.Contains(LimitOn80, doc, StringComparison.Ordinal);
        Assert.Contains(LimitUnreadable, doc, StringComparison.Ordinal);
        Assert.Contains(PpmManaging, doc, StringComparison.Ordinal);
    }
}
