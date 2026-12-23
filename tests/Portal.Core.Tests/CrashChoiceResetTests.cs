using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>A reset never changes a stored crash report choice.</summary>
public sealed class CrashChoiceResetTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-reset-" + Guid.NewGuid().ToString("N"));
    private readonly BatterySettingsStore _store;

    public CrashChoiceResetTests()
    {
        Directory.CreateDirectory(_folder);
        _store = new BatterySettingsStore(_folder);
        _store.Update(s =>
        {
            s.SendCrashReports = false;
            s.Appearance.Theme = ThemeChoice.Dark;
        });
    }

    // Only the folder this test made.
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Resetting_the_appearance_keeps_crash_reports_off()
    {
        BatterySettings settings = _store.Load();
        settings.Appearance.Reset();
        _store.Save(settings);

        BatterySettings after = new BatterySettingsStore(_folder).Load();
        Assert.True(after.Appearance.IsDefault);
        Assert.False(after.SendCrashReports);
        Assert.Equal(StoredCrashChoice.Off, _store.ReadCrashChoice());
    }

    // A made-up damaged file and a made-up driver: no hardware is touched.
    [Fact]
    public void Resetting_the_app_state_keeps_crash_reports_off()
    {
        File.WriteAllText(Path.Combine(_folder, ChargeIntentStore.FileName), "nope");
        byte[] before = File.ReadAllBytes(_store.Path);
        var wmi = new FakeWmiReader();
        wmi.Add("Win32_ComputerSystem", new() { ["Manufacturer"] = "LENOVO", ["SystemFamily"] = "IdeaPad 5", ["Model"] = "82FG" });
        var backend = new LenovoConservationBackend(wmi, new RecordingExecutor(), new FakeEnergyDriver()) { GateContext = WriteGateContext.Default };
        Assert.True(backend.Detect());
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 16, 9, 0, 0, TimeSpan.Zero));
        var controller = new ChargeLimitController(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), time, new ChargeWriteLock());

        Assert.Equal(ChargeActionStatus.StateReset, controller.ResetAppState().Status);

        Assert.Equal(before, File.ReadAllBytes(_store.Path));
        Assert.False(new BatterySettingsStore(_folder).Load().SendCrashReports);
    }
}
