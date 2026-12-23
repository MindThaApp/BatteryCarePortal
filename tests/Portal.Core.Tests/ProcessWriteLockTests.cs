using System.Text.RegularExpressions;
using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>The tests that use the process-wide write lock run alone: while they hold it, any other user of it is "Busy".</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessWriteLockCollection
{
    public const string Name = "Process write lock";
}

[Collection(ProcessWriteLockCollection.Name)]
public sealed class ProcessWriteLockTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "bcp-process-lock-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() { try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } }

    [Fact]
    public async Task Two_controllers_never_write_at_the_same_time()
    {
        var backend = new ChargeLimitControllerTests.BlockingBackend();
        // No lock passed: both use the process-wide one, as in the app when the device check swaps controllers.
        var first = new ChargeLimitController(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder));
        var second = new ChargeLimitController(new ChargeLimitControllerTests.BlockingBackend(), new OriginalStateStore(_folder), new ChargeIntentStore(_folder));
        Task<ChargeActionResult> running = first.SetLimitAsync(true, 80);
        Assert.True(second.IsBusy);
        Assert.True(ChargeWriteLock.Process.IsHeld);
        Assert.Equal(ChargeActionStatus.Busy, (await second.SetLimitAsync(true, 70)).Status);
        Assert.Equal(ChargeActionStatus.Busy, (await second.ReapplyAsync(ReapplyReason.Resume)).Status);
        backend.Release.SetResult();
        Assert.True((await running).Succeeded);
        Assert.False(ChargeWriteLock.Process.IsHeld);
    }

    /// <summary>Every other test passes its own lock, so none depends on what runs at the same moment.</summary>
    [Fact]
    public void No_other_test_uses_the_process_wide_lock()
    {
        string tests = Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "tests", "Portal.Core.Tests");
        List<string> shared = Directory.EnumerateFiles(tests, "*.cs")
            .Where(f => Path.GetFileName(f) != "ProcessWriteLockTests.cs")
            .Where(f => Regex.IsMatch(WithoutQuotedText(File.ReadAllText(f)), @"new ChargeIntentStore\([\w.]+\)\)\s*[;,)]|ChargeWriteLock\.Process\b"))
            .Select(f => Path.GetFileName(f)!).ToList();
        Assert.True(shared.Count == 0, string.Join(", ", shared));
    }

    /// <summary>A test that only looks for the lock's name in the app's source (in a quoted text) does not use the lock.</summary>
    private static string WithoutQuotedText(string code) => Regex.Replace(code, @"""(?:[^""\\\r\n]|\\.)*""", "\"\"");

    /// <summary>The damaged-originals turn-off works while something else holds the process-wide lock (it was "Busy" before).</summary>
    [Fact]
    public async Task The_damaged_originals_test_does_not_depend_on_the_process_wide_lock()
    {
        using var other = new ChargingGuardActionsTests();
        await ChargeWriteLock.Process.EnterAsync();
        try { await other.Turn_off_with_damaged_originals_keeps_the_damaged_file_and_then_offers_the_reset(); }
        finally { ChargeWriteLock.Process.Exit(); }
    }
}
