using System.Diagnostics;
using System.Text;
using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The administrator helper asks once more, after its last read and right before its first write, whether it is still in
/// time. The script's own functions run here with a stubbed clock and stubbed WMI commands, not elevated: nothing of the
/// laptop is read or written.
/// </summary>
public sealed class HelperDeadlineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    /// <summary>A plan shaped like the real ones: a check, two writes on an instance and a read-back.</summary>
    private static BatteryWritePlan Plan() => new()
    {
        BackendId = "x",
        Checks = { new BatteryWriteCheck { Namespace = "stub", Query = "check", Property = "V", ExpectedValue = "0" } },
        Steps =
        {
            Write("one"), Write("two"),
            new BatteryWriteStep { Kind = BatteryWriteStepKind.VerifyWmiProperty, Label = "read back", Namespace = "stub", Query = "verify", Property = "V", ExpectedValue = "0" },
        },
    };

    private static BatteryWriteStep Write(string name) => new()
    {
        Kind = BatteryWriteStepKind.WmiMethod, Label = name, Namespace = "stub", ClassName = "Stub", MethodName = "Set", OnInstance = true,
        Arguments = { WmiArgument.String("Name", name) },
    };

    /// <summary>
    /// Runs the script's functions (everything before its main part) with stubs. <paramref name="clock"/> is PowerShell run at
    /// each read: it can move $global:now (UTC ms) and $global:ran (ms since the script's start).
    /// </summary>
    private static (int Code, string[] Writes, string Saved) Run(BatteryWritePlan plan, string clock)
    {
        string script = WithStepNames(plan, BatteryWritePlanScript.Build(plan, "unused"));
        int main = script.IndexOf("\n$code = 2", StringComparison.Ordinal);
        Assert.True(main > 0);
        string test = script[..main] + $$"""

            $global:now = {{Now.ToUnixTimeMilliseconds()}}
            $global:ran = 0
            $global:reads = 0
            function Get-UtcMs { $global:now }
            function Get-RunMs { $global:ran }
            function Get-CimInstance { $global:reads++; {{clock}}; [pscustomobject]@{ V = '0' } }
            function Invoke-CimMethod { param($InputObject, $MethodName, $Arguments, $Namespace, $ClassName) [Console]::Out.WriteLine('WRITE ' + $Arguments['Name']) }
            function Save($ok, $step, $msg) { [Console]::Out.WriteLine('SAVED ' + $ok + ' wrote=' + $script:wrote + ' ' + $msg) }
            try { $code = [int](@(Invoke-Plan) | Select-Object -Last 1) } catch { Save $false $script:n $_.Exception.Message; $code = Get-FailCode }
            exit $code
            """;
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(test)),
        };
        using Process p = Process.Start(start)!;
        p.StandardInput.Close();
        Task<string> error = p.StandardError.ReadToEndAsync();
        string[] lines = p.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        p.WaitForExit();
        _ = error.Result;
        return (p.ExitCode, lines.Where(l => l.StartsWith("WRITE ", StringComparison.Ordinal)).Select(l => l[6..]).ToArray(),
            lines.LastOrDefault(l => l.StartsWith("SAVED ", StringComparison.Ordinal)) ?? string.Empty);
    }

    /// <summary>
    /// The script tells the steps apart by name, but the plan is handed over with their numbers, so today it stops at the first
    /// step ("Unknown step kind") before any write. These tests are about the steps themselves and hand the names over.
    /// </summary>
    private static string WithStepNames(BatteryWritePlan plan, string script)
    {
        string json = System.Text.Json.JsonSerializer.Serialize(plan), named = json;
        foreach (BatteryWriteStepKind kind in Enum.GetValues<BatteryWriteStepKind>())
            named = named.Replace($"\"Kind\":{(int)kind},", $"\"Kind\":\"{kind}\",", StringComparison.Ordinal);
        string handedOver = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        Assert.Contains(handedOver, script, StringComparison.Ordinal);
        return script.Replace(handedOver, Convert.ToBase64String(Encoding.UTF8.GetBytes(named)), StringComparison.Ordinal);
    }

    [Fact]
    public void In_time_the_helper_writes_every_step()
    {
        var (code, writes, saved) = Run(Plan().WithDeadline(Now), "$global:now += 1000; $global:ran += 1000");
        Assert.True(code == 0, $"exit {code}: {saved}");
        Assert.Equal(new[] { "one", "two" }, writes);
        Assert.StartsWith("SAVED True", saved, StringComparison.Ordinal);
    }

    /// <summary>
    /// Red before the fix: a check (read 1) or the last read before the write (read 2) that hung after the approval ended in
    /// a write however late. By the clock, and by the helper's own running time (which no clock change affects).
    /// </summary>
    [Theory]
    [InlineData("if ($global:reads -eq 1) { $global:now += 3600000 }")]
    [InlineData("if ($global:reads -eq 2) { $global:now += 3600000 }")]
    [InlineData("if ($global:reads -eq 1) { $global:ran += 20001 }")]
    [InlineData("if ($global:reads -eq 2) { $global:ran += 20001 }")]
    public void Too_late_the_helper_writes_nothing_and_says_expired(string clock)
    {
        var (code, writes, saved) = Run(Plan().WithDeadline(Now), clock);
        Assert.Empty(writes);
        Assert.Equal(BatteryWritePlanScript.ExitExpired, code);
        Assert.StartsWith("SAVED False wrote=False", saved, StringComparison.Ordinal);
    }

    /// <summary>A plan of several values is never left half written: once the first write was in time, the rest follows.</summary>
    [Fact]
    public void After_the_first_write_the_rest_of_the_plan_follows()
    {
        var (code, writes, saved) = Run(Plan().WithDeadline(Now), "if ($global:reads -ge 3) { $global:now += 3600000; $global:ran += 3600000 }");
        Assert.True(code == 0, $"exit {code}: {saved}");
        Assert.Equal(new[] { "one", "two" }, writes);
    }

    [Fact]
    public void A_plan_without_a_deadline_is_never_written()
    {
        var (code, writes, _) = Run(Plan(), "");
        Assert.Empty(writes);
        Assert.Equal(BatteryWritePlanScript.ExitExpired, code);
    }

    [Fact]
    public void The_deadline_is_the_approval_time_the_checks_and_the_clock_allowance()
    {
        BatteryWritePlan plan = Plan().WithDeadline(Now);
        Assert.Equal((Now + TimeSpan.FromSeconds(145)).ToUnixTimeMilliseconds(), plan.DeadlineUnixMs);
        Assert.Equal(20_000, plan.MaxCheckMs);
    }

    /// <summary>Every write in the script goes through the one check, with no read or compile between it and the write.</summary>
    [Fact]
    public void Every_write_in_the_script_follows_the_check_directly()
    {
        string[] lines = BatteryWritePlanScript.Build(Plan(), "x").Split('\n').Select(l => l.Trim()).ToArray();
        int writes = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            bool write = lines[i].Contains("Invoke-CimMethod ", StringComparison.Ordinal) || lines[i].StartsWith("[void][PbcBatteryIoctl]::Send(", StringComparison.Ordinal);
            if (!write) continue;
            writes++;
            Assert.Equal("Start-Write", lines[i - 1]);
        }
        Assert.Equal(3, writes);
        Assert.Equal(1, lines.Count(l => l == "$script:wrote = $true"));
    }

    [Fact]
    public async Task The_service_reports_expired_as_nothing_written()
    {
        var service = new ElevationService((_, _, _) => Task.FromResult(new HelperRun(HelperOutcome.Exited, BatteryWritePlanScript.ExitExpired)));
        BatteryWritePlanResult result = await service.RunBatteryWritePlanAsync(Plan());
        Assert.True(result.Expired);
        Assert.False(result.Ok || result.WritesAttempted || result.Cancelled);

        var failed = new ElevationService((_, _, _) => Task.FromResult(new HelperRun(HelperOutcome.Exited, BatteryWritePlanScript.ExitFailedBeforeWrite)));
        Assert.False((await failed.RunBatteryWritePlanAsync(Plan())).Expired);
    }
}
