using System.Reflection;
using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Portal.Core.Services;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>Check runs: their own data root, simulated providers only, and a fail-closed refusal of anything real.</summary>
public sealed class CheckRunIsolationTests : IDisposable
{
    private const string LocalAppData = @"C:\Users\someone\AppData\Local";
    private const string PackageLocalFolder = @"C:\Users\someone\AppData\Local\Packages\MindtheApp.BatteryCarePortal_abc123\LocalState";
    private static readonly Func<string, string?> NoEnvironment = _ => null;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bcp-checkrun-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        // Only the folder this test class created under %TEMP%.
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static string? Refusal(string[] args, bool packaged = false, Func<string, string?>? env = null) =>
        LaunchGuard.Refusal(LaunchGuard.Parse(args, env ?? NoEnvironment), packaged, PackageLocalFolder, LocalAppData);

    // ---- LaunchGuard -------------------------------------------------------------------------------------------

    [Fact]
    public void Normal_packaged_start_without_switches_is_allowed_and_is_not_a_check_run()
    {
        LaunchOptions options = LaunchGuard.Parse(Array.Empty<string>(), NoEnvironment);
        Assert.False(options.CheckRun);
        Assert.Null(LaunchGuard.Refusal(options, packaged: true, PackageLocalFolder, LocalAppData));
    }

    [Fact]
    public void Unpackaged_start_without_a_data_root_is_refused()
    {
        Assert.NotNull(Refusal(Array.Empty<string>(), packaged: false));
    }

    [Theory]
    [InlineData("--check-run")]
    [InlineData("--offscreen")]
    [InlineData("--exit-after=25")]
    [InlineData("--exit-after=abc")]
    [InlineData("--data-root=")]
    [InlineData("--data-root")]
    [InlineData("--data-rootC:\\x")]
    public void Every_test_switch_without_a_usable_data_root_is_refused_even_packaged(string arg)
    {
        Assert.True(LaunchGuard.Parse([arg], NoEnvironment).CheckRun);
        Assert.NotNull(Refusal([arg], packaged: true));
    }

    [Fact]
    public void Every_listed_test_switch_is_seen_by_the_guard()
    {
        foreach (string s in LaunchGuard.TestSwitches)
        {
            Assert.True(LaunchGuard.IsTestSwitch(s));
            Assert.True(LaunchGuard.IsTestSwitch(s.ToUpperInvariant() + "=1"));
        }
        Assert.False(LaunchGuard.IsTestSwitch("--something-else"));
    }

    [Fact]
    public void The_data_root_variable_makes_a_check_run()
    {
        LaunchOptions options = LaunchGuard.Parse(Array.Empty<string>(), n => n == LaunchGuard.DataRootVariable ? @"C:\Temp\bcp-run" : null);
        Assert.True(options.CheckRun);
        Assert.Equal(@"C:\Temp\bcp-run", options.DataRoot);
    }

    [Fact]
    public void A_relative_data_root_is_refused()
    {
        Assert.NotNull(Refusal(["--offscreen", "--data-root=relative\\folder"]));
    }

    [Theory]
    [InlineData(PackageLocalFolder)]
    [InlineData(PackageLocalFolder + "\\")]
    [InlineData(PackageLocalFolder + "\\simulated")]
    [InlineData(@"C:\Users\someone\AppData\Local\Packages\MindtheApp.BatteryCarePortal_abc123")]
    [InlineData(@"C:\Users\someone\AppData\Local\Packages\Other.App_xyz\LocalState")]
    [InlineData(@"C:/Users/someone/AppData/Local/Packages/MindtheApp.BatteryCarePortal_abc123/LocalState/x")]
    [InlineData(LocalAppData)]
    [InlineData(LocalAppData + "\\")]
    [InlineData(@"C:\Users\someone\AppData")]
    [InlineData(@"C:\")]
    [InlineData(@"C:\Users\someone\AppData\Local\BatteryCarePortal")]
    [InlineData(@"C:\Users\someone\AppData\Local\BatteryCarePortal\run1")]
    [InlineData(@"c:\users\SOMEONE\appdata\local\packages\mindtheapp.batterycareportal_abc123\localstate")]
    public void A_data_root_at_or_inside_real_app_data_is_refused(string root)
    {
        Assert.NotNull(Refusal(["--check-run", "--offscreen", "--data-root=" + root]));
    }

    [Theory]
    [InlineData(@"C:\Users\someone\AppData\Local\Temp\bcp-run-1")]
    [InlineData(@"D:\checks\bcp")]
    public void A_separate_data_root_is_allowed(string root)
    {
        Assert.Null(Refusal(["--check-run", "--offscreen", "--exit-after=30", "--data-root=" + root]));
        Assert.Null(Refusal(["--offscreen", "--data-root=" + root], packaged: true));
    }

    [Fact]
    public void Parse_reads_offscreen_and_exit_after()
    {
        LaunchOptions o = LaunchGuard.Parse(["--offscreen", "--exit-after=30", "--data-root=C:\\Temp\\x"], NoEnvironment);
        Assert.True(o.OffScreen);
        Assert.Equal(30, o.ExitAfterSeconds);
        Assert.Equal(@"C:\Temp\x", o.DataRoot);
        Assert.Equal(3, o.Switches.Count);
    }

    // ---- AppDataPaths ------------------------------------------------------------------------------------------

    [Fact]
    public void Every_check_run_path_is_under_the_data_root()
    {
        AppDataPaths paths = AppDataPaths.ForCheckRun(_root);
        string root = Path.GetFullPath(_root);
        foreach (string p in new[]
                 {
                     paths.Root, paths.FlagFolder, paths.StateFolder(true), paths.StateFolder(false), paths.LogsFolder,
                     paths.ReportsFolder(true), paths.ReportsFolder(false), paths.LocalAppData,
                 })
            Assert.StartsWith(root, Path.GetFullPath(p), StringComparison.OrdinalIgnoreCase);
        Assert.True(paths.IsCheckRun);
    }

    [Fact]
    public void Normal_paths_are_unchanged()
    {
        AppDataPaths paths = AppDataPaths.ForPackage(PackageLocalFolder, @"C:\Users\someone\Documents", LocalAppData);
        Assert.Equal(PackageLocalFolder, paths.StateFolder(false));
        Assert.Equal(Path.Combine(PackageLocalFolder, AppStateFolder.SimulatedSubfolder), paths.StateFolder(true));
        Assert.Equal(@"C:\Users\someone\Documents", paths.ReportsFolder(false));
        Assert.Equal(Path.Combine(PackageLocalFolder, AppStateFolder.SimulatedSubfolder, "reports"), paths.ReportsFolder(true));
        Assert.Equal(PackageLocalFolder, paths.FlagFolder);
        Assert.Equal(LocalAppData, paths.LocalAppData);
        Assert.False(paths.IsCheckRun);
    }

    /// <summary>Only the path service may derive paths from the package's LocalFolder or the user's special folders.</summary>
    [Fact]
    public void No_source_file_derives_data_paths_outside_the_path_service()
    {
        string src = Path.Combine(RepoRoot(), "src");
        string[] patterns =
        [
            "ApplicationData.Current", "SpecialFolder.LocalApplicationData", "SpecialFolder.ApplicationData",
            "SpecialFolder.MyDocuments", "SpecialFolder.CommonApplicationData", "LOCALAPPDATA%\")",
        ];
        // AppDataPaths is the path service; CrashReportRedactor only uses folder names to blank them out of report text.
        string[] allowed = ["AppDataPaths.cs", "CrashReportRedactor.cs"];
        var hits = new List<string>();
        foreach (string file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(@"\obj\") || file.Contains(@"\bin\") || allowed.Contains(Path.GetFileName(file))) continue;
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string code = lines[i].TrimStart();
                if (code.StartsWith("//") || code.StartsWith("///")) continue;
                if (patterns.Any(p => lines[i].Contains(p, StringComparison.Ordinal)))
                    hits.Add($"{Path.GetRelativePath(src, file)}:{i + 1}: {code}");
            }
        }
        Assert.True(hits.Count == 0, "Paths derived outside AppDataPaths:\n" + string.Join("\n", hits));
    }

    // ---- Provider composition and the real-hardware tripwire ---------------------------------------------------

    [Fact]
    public void A_check_run_composes_only_the_existing_simulated_providers()
    {
        using IDisposable _ = RealHardwareGuard.CheckRunScope();
        BatteryProviders providers = BatteryProviders.Compose(checkRun: true, simulatedRequested: false, _root);

        Assert.True(providers.Simulated);
        Assert.Null(providers.PowerPlanManager);
        Assert.IsType<FakeBatterySnapshotSource>(providers.SnapshotSource);

        DeviceSupport support = providers.CheckDevice(providers.SnapshotSource.Read(), new WriteGateContext(), out IChargeLimitBackend? backend);
        Assert.IsType<FakeChargeLimitBackend>(backend);
        Assert.True(support.ChargeLimitAvailable);

        Assert.Empty(providers.RealProviderTypesLoaded);
        Assert.Equal([typeof(FakeBatterySnapshotSource), typeof(FakeChargeLimitBackend)], providers.LoadedProviderTypes);
    }

    [Fact]
    public void A_normal_start_keeps_the_real_providers()
    {
        BatteryProviders real = BatteryProviders.Compose(checkRun: false, simulatedRequested: false, _root);
        Assert.False(real.Simulated);
        Assert.IsType<WindowsBatterySnapshotSource>(real.SnapshotSource);
        Assert.NotNull(real.PowerPlanManager);
        Assert.Contains(typeof(WindowsBatterySnapshotSource), real.RealProviderTypesLoaded);

        BatteryProviders simulated = BatteryProviders.Compose(checkRun: false, simulatedRequested: true, _root);
        Assert.True(simulated.Simulated);
        Assert.Empty(simulated.RealProviderTypesLoaded);
    }

    /// <summary>Every real provider, built the way the app could build it. Each one must refuse in a check run.</summary>
    public static TheoryData<string, Func<object>> RealProviders => new()
    {
        { nameof(SystemManagementWmiReader), () => new SystemManagementWmiReader() },
        { nameof(BatteryDeviceReader), () => new BatteryDeviceReader() },
        { nameof(WindowsBatterySnapshotSource), () => new WindowsBatterySnapshotSource(new FakeWmiReader(), null, new NoUnits()) },
        { nameof(ElevatedBatteryWriteExecutor), () => new ElevatedBatteryWriteExecutor(new ElevationService((_, _, _) => Task.FromResult(new HelperRun(HelperOutcome.Exited)))) },
        { nameof(ElevationService), () => new ElevationService() },
        { nameof(LenovoEnergyDriver), () => new LenovoEnergyDriver() },
        { nameof(EnergyMeterReader), () => new EnergyMeterReader() },
        { nameof(PowerPlanManagerProbe), () => new PowerPlanManagerProbe(Path.GetTempPath(), () => false) },
        { nameof(LenovoConservationBackend), () => new LenovoConservationBackend(new FakeWmiReader(), new RecordingExecutor(), new FakeEnergyDriver()) },
        { nameof(LenovoThinkPadThresholdBackend), () => new LenovoThinkPadThresholdBackend(new FakeWmiReader(), new RecordingExecutor()) },
        { nameof(AsusChargeLimitBackend), () => new AsusChargeLimitBackend(new FakeWmiReader(), new RecordingExecutor()) },
        { nameof(DellChargeLimitBackend), () => new DellChargeLimitBackend(new FakeWmiReader(), new RecordingExecutor()) },
        { nameof(HpChargeLimitBackend), () => new HpChargeLimitBackend(new FakeWmiReader(), new RecordingExecutor()) },
        { nameof(LicensingService), () => new LicensingService(new NoLicenseSettings()) },
    };

    [Theory]
    [MemberData(nameof(RealProviders))]
    public void Every_real_provider_refuses_to_be_created_in_a_check_run(string name, Func<object> create)
    {
        using (RealHardwareGuard.CheckRunScope())
        {
            RealHardwareRefusedException ex = Assert.Throws<RealHardwareRefusedException>(() => create());
            Assert.Equal(name, ex.Provider.Name);
        }
    }

    [Fact]
    public void The_real_device_check_cannot_run_in_a_check_run_even_when_called_directly()
    {
        if (BatteryEnvironment.IsFakeBatteryEnabled) return; // the developer's own fake switch takes the simulated path
        using IDisposable scope = RealHardwareGuard.CheckRunScope();
        Assert.Throws<RealHardwareRefusedException>(() =>
            DeviceSupportService.Check(Snap.At(80, onAc: true), new WriteGateContext(), out _));
    }

    [Fact]
    public void The_check_run_scope_does_not_leak_into_normal_code()
    {
        using (RealHardwareGuard.CheckRunScope()) Assert.True(RealHardwareGuard.IsCheckRun);
        Assert.False(RealHardwareGuard.IsCheckRun);
        _ = new LenovoThinkPadThresholdBackend(new FakeWmiReader(), new RecordingExecutor());
    }

    /// <summary>
    /// A new hardware provider must be added to <see cref="RealProviders"/> (and guard its constructor) or be one of the
    /// simulated providers, so nothing real can be added without the check-run guard seeing it.
    /// </summary>
    [Fact]
    public void Every_hardware_provider_type_is_covered_by_the_guard_test()
    {
        Type[] contracts =
        [
            typeof(IWmiReader), typeof(IBatteryDeviceReader), typeof(IBatteryWriteExecutor), typeof(IChargeLimitBackend),
            typeof(IBatterySnapshotSource), typeof(ILenovoEnergyDriver), typeof(IStoreLicenseProvider),
        ];
        Type[] standalone = [typeof(EnergyMeterReader), typeof(PowerPlanManagerProbe), typeof(ElevationService), typeof(LicensingService)];
        var covered = new HashSet<string>(RealProviders.Select(row => (string)row[0]));
        covered.Add(nameof(StoreLicenseProvider)); // needs a real StoreContext to build; its guard runs in a field initializer

        IEnumerable<Type> providers = typeof(BatteryProviders).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && contracts.Any(c => c.IsAssignableFrom(t)))
            .Concat(standalone);
        string[] missing = providers.Where(t => !BatteryProviders.IsSimulatedProvider(t) && !covered.Contains(t.Name))
            .Select(t => t.FullName!).Distinct().ToArray();
        Assert.True(missing.Length == 0, "Not covered by the check-run guard: " + string.Join(", ", missing));
    }

    [Fact]
    public void The_store_licence_provider_guards_its_constructor()
    {
        FieldInfo? guard = typeof(StoreLicenseProvider).GetField("_allowed", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(guard);
    }

    // ---- Off-screen placement ----------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, 0, 1920, 1080)]
    [InlineData(-2560, -400, 3840, 2160)]
    public void The_off_screen_area_never_touches_any_display(int left, int top, int right, int bottom)
    {
        var desktop = new PxRect(left, top, right, bottom);
        PxRect area = QuietDisplay.OffScreenArea(desktop, 1400, 1000);
        bool intersects = area.Left < desktop.Right && desktop.Left < area.Right && area.Top < desktop.Bottom && desktop.Top < area.Bottom;
        Assert.False(intersects);
        Assert.True(area.Width >= 1400 && area.Height >= 1000);
    }

    private static string RepoRoot()
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "BatteryCarePortal.sln"))) return d.FullName;
        throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class NoUnits : IBatteryDeviceReader
    {
        public IReadOnlyList<BatteryUnitRaw> ReadAll() => Array.Empty<BatteryUnitRaw>();
    }

    private sealed class NoLicenseSettings : ILicenseSettings
    {
        public ProTrialTerms ProTrialTerms => new(null, TimeSpan.FromDays(7));
        public bool TryStartProTrial(DateTimeOffset nowUtc) => false;
    }
}
