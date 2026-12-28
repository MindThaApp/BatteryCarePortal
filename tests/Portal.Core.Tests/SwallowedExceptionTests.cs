using Portal.Core.Power;
using Xunit;

namespace Portal.Core.Tests;

public sealed class SwallowedExceptionTests
{
    [Fact]
    public void DelegatePowerModelSettingsStore_Save_propagates_failure()
    {
        var store = new DelegatePowerModelSettingsStore(
            load: () => new PowerModelSettings(),
            save: _ => throw new IOException("disk full"));

        var ex = Assert.Throws<IOException>(() => store.Save(new PowerModelSettings()));
        Assert.Equal("disk full", ex.Message);
    }

    [Fact]
    public void DelegatePowerModelSettingsStore_Load_returns_normalized_defaults_on_failure()
    {
        var store = new DelegatePowerModelSettingsStore(
            load: () => throw new IOException("file locked"),
            save: _ => { });

        PowerModelSettings loaded = store.Load();
        Assert.NotNull(loaded);
    }

    [Fact]
    public void Repaired_catch_blocks_log_failures()
    {
        string root = RepoRoot();

        AssertDoesNotContain(
            Path.Combine(root, "src", "BatteryCarePortal.App", "AppServices.cs"),
            "try { await CareTickAsync(); } catch (Exception) { }");
        AssertDoesNotContain(
            Path.Combine(root, "src", "BatteryCarePortal.App", "AppServices.cs"),
            "try { History.Record(snapshot); } catch (Exception) { }");
        AssertDoesNotContain(
            Path.Combine(root, "src", "BatteryCarePortal.App", "TrayFlyoutPanel.xaml.cs"),
            "try { AppServices.Settings.Update(s => s.TrayTiles = text); }\n            catch (Exception) { }");
        string flyout = File.ReadAllText(Path.Combine(root, "src", "BatteryCarePortal.App", "TrayFlyoutPanel.xaml.cs"));
        Assert.Contains("flyout: tile layout save failed:", flyout);
        Assert.Contains("flyout: refresh failed:", flyout);
        AssertDoesNotContain(
            Path.Combine(root, "src", "Portal.Core", "Battery", "DeviceCheckFlow.cs"),
            "catch (Exception) { }\n        return Reapply.Done;");

        string app = File.ReadAllText(Path.Combine(root, "src", "BatteryCarePortal.App", "App.xaml.cs"));
        Assert.Contains("tray: limit toggle failed:", app);
        Assert.Contains("language prompt timestamp save failed:", app);
        Assert.Contains("language revert save failed:", app);
        Assert.Contains("language timeout revert save failed:", app);
        Assert.Contains("language confirm save failed:", app);

        string history = File.ReadAllText(Path.Combine(root, "src", "Portal.Core", "Battery", "BatteryHistoryLogger.cs"));
        Assert.Contains("history clear failed:", history);
        Assert.Contains("health trend read failed:", history);
        Assert.Contains("damaged health trend rename failed:", history);
    }

    private static void AssertDoesNotContain(string path, string forbidden)
    {
        string content = File.ReadAllText(path).Replace("\r\n", "\n");
        Assert.DoesNotContain(forbidden, content);
    }

    private static string RepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "BatteryCarePortal.sln")))
        {
            string? parent = Directory.GetParent(dir)?.FullName;
            if (parent is null) throw new DirectoryNotFoundException("Could not locate repository root.");
            dir = parent;
        }
        return dir;
    }
}
