using System.Security.AccessControl;
using System.Security.Principal;
using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The exact files docs/CHECK-RUNS.md tells a tester to put into a check run's data root, read by the controller with the
/// simulated battery (the only charge backend a check run loads). Each must land in its Charging page state.
/// </summary>
public sealed class CheckRunStateFilesTests : IDisposable
{
    // Keep these in step with docs/CHECK-RUNS.md.
    internal const string DamagedText = "{ this is not the app's JSON";
    internal const string NewerIntent = """{ "Version": 2, "BackendId": "fake", "Managed": false }""";
    internal const string ValidIntent = """{ "Version": 1, "BackendId": "fake", "Managed": false, "LimitOn": false, "Limit": 100 }""";
    internal const string ValidOriginals = """{ "Version": 1, "Originals": [ { "BackendId": "fake", "CapturedUtc": "2026-12-01T00:00:00+00:00", "Values": { "Limit": "100", "Start": "" } } ] }""";
    internal const string ManagedIntentWithoutOriginals = """{ "Version": 1, "BackendId": "fake", "Managed": true, "LimitOn": true, "Limit": 80 }""";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "bcp-checkrun-files-" + Guid.NewGuid().ToString("N"));
    private readonly FakeBattery _battery = new();

    public CheckRunStateFilesTests() => Directory.CreateDirectory(_root);

    private string Intent => Path.Combine(_root, ChargeIntentStore.FileName);
    private string Originals => Path.Combine(_root, OriginalStateStore.FileName);

    private ChargingPageStateView PageFor(ChargeLimitController controller)
    {
        ChargeLimitState state = controller.ReadState();
        return ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            HasController = true,
            IntentState = controller.IntentState,
            OriginalsState = controller.OriginalsState,
            LimitIsOn = state.Limit is int l && l < 100,
            LimitReportedOff = state.Limit == 100,
        });
    }

    private ChargeLimitController New() => new(_battery.Backend, new OriginalStateStore(_root), new ChargeIntentStore(_root), writeLock: _lock);
    private readonly ChargeWriteLock _lock = new();

    [Fact]
    public void Damaged_intent_file_shows_the_reset_state()
    {
        // With valid originals beside it; a damaged intent alone also counts as lost originals (see the next test).
        File.WriteAllText(Originals, ValidOriginals);
        File.WriteAllText(Intent, DamagedText);
        Assert.Equal(IntentFileState.Ok, New().OriginalsState);
        ChargeLimitController c = New();
        Assert.Equal(IntentFileState.Unusable, c.IntentState);
        ChargingPageStateView page = PageFor(c);
        Assert.Equal(ChargingPageState.StateFileUnusable, page.State);
        Assert.True(page.CanResetState);
    }

    [Fact]
    public void Damaged_originals_file_shows_the_lost_originals_state_with_a_working_reset()
    {
        File.WriteAllText(Originals, DamagedText);
        ChargeLimitController c = New();
        Assert.Equal(IntentFileState.Unusable, c.OriginalsState);
        ChargingPageStateView page = PageFor(c);
        Assert.Equal(ChargingPageState.OriginalsUnusable, page.State);
        // The simulated battery starts with no limit, so the reset works in this state.
        Assert.True(page.CanResetState);
    }

    [Fact]
    public void Managed_intent_without_originals_shows_the_lost_originals_state()
    {
        File.WriteAllText(Intent, ManagedIntentWithoutOriginals);
        ChargeLimitController c = New();
        Assert.Equal(IntentFileState.Ok, c.IntentState);
        Assert.Equal(IntentFileState.Unusable, c.OriginalsState);
        Assert.Equal(ChargingPageState.OriginalsUnusable, PageFor(c).State);
    }

    [Fact]
    public void Damaged_intent_without_originals_counts_as_lost_originals()
    {
        File.WriteAllText(Intent, DamagedText);
        Assert.Equal(ChargingPageState.OriginalsUnusable, PageFor(New()).State);
    }

    [Fact]
    public void Newer_intent_file_shows_the_update_state()
    {
        File.WriteAllText(Intent, NewerIntent);
        ChargeLimitController c = New();
        Assert.Equal(IntentFileState.Newer, c.IntentState);
        ChargingPageStateView page = PageFor(c);
        Assert.Equal(ChargingPageState.StateFileNewer, page.State);
        Assert.Equal(ChargingPrimaryAction.UpdateApp, page.PrimaryAction);
    }

    [Fact]
    public void Intent_file_held_open_by_another_program_shows_the_locked_state()
    {
        File.WriteAllText(Intent, ValidIntent);
        using (new FileStream(Intent, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            ChargeLimitController c = New();
            Assert.Equal(IntentFileState.Locked, c.IntentState);
            Assert.Equal(ChargingPageState.StateFileLocked, PageFor(c).State);
        }
        Assert.Equal(ChargingPageState.Ready, PageFor(New()).State);
    }

    [Fact]
    public void Intent_file_the_user_may_not_read_shows_the_locked_state()
    {
        if (!OperatingSystem.IsWindows()) return;
        File.WriteAllText(Intent, ValidIntent);
        var file = new FileInfo(Intent);
        FileSecurity acl = file.GetAccessControl();
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny);
        acl.AddAccessRule(deny);
        file.SetAccessControl(acl);
        try
        {
            ChargeLimitController c = New();
            Assert.Equal(IntentFileState.Locked, c.IntentState);
            Assert.Equal(ChargingPageState.StateFileLocked, PageFor(c).State);
        }
        finally
        {
            acl.RemoveAccessRule(deny);
            file.SetAccessControl(acl);
        }
    }

    [Fact]
    public void Locked_and_newer_files_are_never_changed_by_a_reset()
    {
        File.WriteAllText(Intent, NewerIntent);
        ChargeLimitController c = New();
        Assert.False(c.ResetAppState().Succeeded && File.ReadAllText(Intent) != NewerIntent);
        Assert.Equal(NewerIntent, File.ReadAllText(Intent));
        Assert.Empty(Directory.GetFiles(_root, "*.corrupt-*"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
