using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>Security invariants for the local named pipe used by the elevated battery helper.</summary>
public class IpcSecurityTests
{
    private static readonly BatteryWritePlan Plan = new() { BackendId = "x" };

    [Fact]
    public void Result_pipe_security_is_protected_denies_network_and_excludes_broad_groups()
    {
        if (!OperatingSystem.IsWindows()) return;
        PipeSecurity security = ElevationService.CreateResultPipeSecurity();
        Assert.True(security.AreAccessRulesProtected);

        AuthorizationRuleCollection rawRules = security.GetAccessRules(
            includeExplicit: true,
            includeInherited: false,
            typeof(SecurityIdentifier));
        PipeAccessRule[] rules = rawRules.Cast<PipeAccessRule>().ToArray();

        var networkSid = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        Assert.Contains(rules, r =>
            r.IdentityReference.Equals(networkSid) &&
            r.AccessControlType == AccessControlType.Deny &&
            (r.PipeAccessRights & PipeAccessRights.FullControl) == PipeAccessRights.FullControl);

        var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        Assert.Contains(rules, r =>
            r.IdentityReference.Equals(adminsSid) &&
            r.AccessControlType == AccessControlType.Allow);
        Assert.Contains(rules, r =>
            r.IdentityReference.Equals(systemSid) &&
            r.AccessControlType == AccessControlType.Allow);

        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
        {
            if (identity.User is { } currentUser)
            {
                Assert.Contains(rules, r =>
                    r.IdentityReference.Equals(currentUser) &&
                    r.AccessControlType == AccessControlType.Allow);
            }
        }

        SecurityIdentifier[] broadGroups =
        [
            new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            new SecurityIdentifier(WellKnownSidType.AnonymousSid, null),
        ];
        foreach (SecurityIdentifier group in broadGroups)
        {
            Assert.DoesNotContain(rules, r =>
                r.IdentityReference.Equals(group) &&
                r.AccessControlType == AccessControlType.Allow);
        }
    }

    [Fact]
    public async Task Each_elevation_call_uses_a_unique_random_pipe_name()
    {
        if (!OperatingSystem.IsWindows()) return;
        var seen = new List<string>();
        var service = new ElevationService((pipe, _, _) =>
        {
            seen.Add(pipe);
            return Task.FromResult(new HelperRun(HelperOutcome.Cancelled));
        });

        await service.RunBatteryWritePlanAsync(Plan);
        await service.RunBatteryWritePlanAsync(Plan);

        Assert.Equal(2, seen.Count);
        Assert.NotEqual(seen[0], seen[1]);
        foreach (string name in seen)
        {
            Assert.StartsWith("BatteryCarePortal-", name, StringComparison.Ordinal);
            string suffix = name["BatteryCarePortal-".Length..];
            Assert.Equal(32, suffix.Length);
            Assert.True(Guid.TryParseExact(suffix, "N", out _));
        }
    }

    [Fact]
    public async Task Result_pipe_ignores_oversized_payload_and_keeps_exit_code_authority()
    {
        if (!OperatingSystem.IsWindows()) return;
        var service = new ElevationService(async (pipe, _, _) =>
        {
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out);
            await client.ConnectAsync(5000);
            string oversized = "{\"Ok\":true,\"Message\":\"" + new string('a', 65 * 1024) + "\"}";
            byte[] bytes = Encoding.UTF8.GetBytes(oversized);
            await client.WriteAsync(bytes);
            return new HelperRun(HelperOutcome.Exited, 1);
        });

        BatteryWritePlanResult result = await service.RunBatteryWritePlanAsync(Plan);
        Assert.False(result.Ok);
        Assert.True(result.WritesAttempted);
        Assert.Contains("code 1", result.Message ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Helper_script_connects_locally_with_identification_impersonation_and_encoded_pipe_name()
    {
        const string pipeName = "BatteryCarePortal-0123456789abcdef0123456789abcdef";
        string script = BatteryWritePlanScript.Build(Plan, pipeName);

        Assert.Contains("NamedPipeClientStream('.', $pipeName,", script, StringComparison.Ordinal);
        Assert.Contains("TokenImpersonationLevel]::Identification", script, StringComparison.Ordinal);
        Assert.DoesNotContain(pipeName, script, StringComparison.Ordinal);
        Assert.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes(pipeName)), script, StringComparison.Ordinal);
    }
}
