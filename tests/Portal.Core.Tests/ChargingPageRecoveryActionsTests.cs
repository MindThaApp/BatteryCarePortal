using System.Text.RegularExpressions;
using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Every control on the Charging page works in the state it is shown in: a write the gate refuses is never offered
/// (the cause's own action is), Restore stays where the controller can restore, and tooltips and help text follow the
/// current state at every refresh.
/// </summary>
public sealed class ChargingPageRecoveryActionsTests
{
    private static ChargingPageStateInput LostOriginals(bool limitOn, WriteRefusal refusal = WriteRefusal.None, bool busy = false) => new()
    {
        SupportChecked = true,
        Support = DeviceSupportState.Supported,
        HasController = true,
        IntentState = IntentFileState.Ok,
        OriginalsState = IntentFileState.Unusable,
        LimitIsOn = limitOn,
        LimitReportedOff = !limitOn,
        Refusal = refusal,
        Busy = busy,
    };

    private static ChargingPageStateInput NewerIntent(IntentFileState originals = IntentFileState.Ok, WriteRefusal refusal = WriteRefusal.None, bool busy = false) => new()
    {
        SupportChecked = true,
        Support = DeviceSupportState.Supported,
        HasController = true,
        IntentState = IntentFileState.Newer,
        OriginalsState = originals,
        LimitIsOn = true,
        Refusal = refusal,
        Busy = busy,
    };

    // ---- R1: a refused Turn off is never offered ------------------------------------------------------------------

    [Theory]
    [InlineData(WriteRefusal.OtherOwner, ChargingPrimaryAction.OpenPowerPlanManager, "ChargeStatusPpmOwns", "ChargeActionOpenPpm")]
    [InlineData(WriteRefusal.OtherOwnerUnconfirmed, ChargingPrimaryAction.OpenPowerPlanManager, "ChargeStatusPpmUnconfirmed", "ChargeActionOpenPpm")]
    [InlineData(WriteRefusal.BetaOff, ChargingPrimaryAction.OpenSettings, "ChargeStatusBetaOff", "ChargeActionOpenSettings")]
    [InlineData(WriteRefusal.NotDetected, ChargingPrimaryAction.CheckAgain, "ChargeStatusNotDetected", "ChargeActionCheckAgain")]
    // A change the laptop does not confirm still leaves one thing to do: read the laptop again.
    [InlineData(WriteRefusal.NoReadBack, ChargingPrimaryAction.ShowMakerSteps, "ChargeStatusNotReported", "ChargeActionMakerSteps")]
    [InlineData(WriteRefusal.HelperOnly, ChargingPrimaryAction.ShowMakerSteps, "ChargeStatusHelperOnly", "ChargeActionMakerSteps")]
    public void Lost_originals_with_the_limit_on_offer_the_refusal_cause_action_instead_of_turn_off(
        WriteRefusal refusal, ChargingPrimaryAction action, string statusKey, string? labelKey)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(LostOriginals(limitOn: true, refusal));

        Assert.Equal(ChargingPageState.OriginalsUnusable, page.State);
        Assert.True(page.SavedStateBlocked);
        Assert.NotEqual(ChargingPrimaryAction.TurnOffLimit, page.PrimaryAction);
        Assert.Equal(action, page.PrimaryAction);
        Assert.Equal(statusKey, page.StatusKey);
        Assert.Equal(labelKey, page.PrimaryActionLabelKey);
        Assert.False(page.ShowLimitCard);
        Assert.False(page.ShowRestoreCard);
        Assert.False(page.CanResetState);
    }

    [Fact]
    public void Open_power_plan_manager_works_while_a_change_runs()
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(LostOriginals(limitOn: true, WriteRefusal.OtherOwner, busy: true));
        Assert.Equal(ChargingPrimaryAction.OpenPowerPlanManager, page.PrimaryAction);
        Assert.True(page.CanPrimaryAction);
        Assert.Null(page.PrimaryActionDisabledReasonKey);
    }

    [Fact]
    public void Turn_off_stays_when_the_gate_allows_it()
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(LostOriginals(limitOn: true));
        Assert.Equal(ChargingPrimaryAction.TurnOffLimit, page.PrimaryAction);
        Assert.Equal("ChargeStatusOriginalsUnusableLimitOn", page.StatusKey);
    }

    [Theory]
    [InlineData(WriteRefusal.OtherOwner)]
    [InlineData(WriteRefusal.BetaOff)]
    public void Reset_needs_no_gate_and_stays_when_the_laptop_reports_no_limit(WriteRefusal refusal)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(LostOriginals(limitOn: false, refusal));
        Assert.Equal(ChargingPrimaryAction.ResetAppState, page.PrimaryAction);
        Assert.True(page.CanResetState);
    }

    [Fact]
    public async Task The_controller_refuses_turn_off_while_power_plan_manager_manages_charging()
    {
        string folder = Path.Combine(Path.GetTempPath(), "bcp-r1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var battery = new FakeBattery();
            await battery.Backend.SetLimitAsync(80);
            var intents = new ChargeIntentStore(folder);
            Assert.True(intents.TrySave(new ChargeIntent { BackendId = "fake", Managed = true, LimitOn = true, Limit = 80, UpdatedUtc = DateTimeOffset.UtcNow }));
            battery.Backend.SimulatedOtherOwner = new OtherOwnerClaim("Power Plan Manager");
            var controller = new ChargeLimitController(battery.Backend, new OriginalStateStore(folder), intents, writeLock: new ChargeWriteLock());
            Assert.Equal(IntentFileState.Unusable, controller.OriginalsState);
            // The page reads this gate: with it refused, the page never offers Turn off (test above).
            Assert.Equal(WriteRefusal.OtherOwner, controller.EvaluateGate().Refusal);
            ChargeActionResult result = await controller.TurnOffWithoutOriginalsAsync();
            Assert.Equal(ChargeActionStatus.Refused, result.Status);
            Assert.Equal(80, battery.Backend.GetState().Limit);
        }
        finally
        {
            // Only the folder this test created under %TEMP%.
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    // ---- R2: a newer intent file with good originals keeps Restore -------------------------------------------------

    [Fact]
    public void Newer_intent_with_good_originals_shows_a_working_restore_and_says_so()
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(NewerIntent());

        Assert.Equal(ChargingPageState.StateFileNewer, page.State);
        Assert.Equal(ChargingPrimaryAction.UpdateApp, page.PrimaryAction);
        Assert.Equal("ChargeStatusStateFileNewerRestore", page.StatusKey);
        Assert.True(page.ShowRestoreCard);
        Assert.True(page.CanRestore);
        Assert.False(page.ShowLimitCard);
        Assert.False(page.ShowTopUpCard);
        Assert.False(page.ShowResetPanel);
        Assert.False(page.CanResetState);
    }

    [Fact]
    public void Newer_intent_restore_is_disabled_with_a_reason_while_a_change_runs()
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(NewerIntent(busy: true));
        Assert.True(page.ShowRestoreCard);
        Assert.False(page.CanRestore);
        Assert.Equal("ChargeDisabledBusy", page.ControlsDisabledReasonKey);
        // Update app is not a write: it always works.
        Assert.True(page.CanPrimaryAction);
    }

    [Theory]
    [InlineData(WriteRefusal.OtherOwner)]
    [InlineData(WriteRefusal.BetaOff)]
    public void Newer_intent_hides_restore_when_the_gate_would_refuse_it(WriteRefusal refusal)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(NewerIntent(refusal: refusal));
        Assert.False(page.ShowRestoreCard);
        Assert.False(page.CanRestore);
        Assert.Equal("ChargeStatusStateFileNewer", page.StatusKey);
    }

    [Theory]
    [InlineData(IntentFileState.Newer)]
    [InlineData(IntentFileState.Locked)]
    [InlineData(IntentFileState.Unusable)]
    public void Restore_is_not_offered_when_the_originals_cannot_be_used(IntentFileState originals)
    {
        ChargingPageStateView page = ChargingPageStateModel.Resolve(NewerIntent(originals));
        Assert.False(page.ShowRestoreCard);
        Assert.False(page.CanRestore);
        Assert.Equal("ChargeStatusStateFileNewer", page.StatusKey);
    }

    [Fact]
    public void Restore_shown_by_the_page_matches_what_the_status_view_calls_usable()
    {
        foreach (IntentFileState intent in Enum.GetValues<IntentFileState>())
        foreach (IntentFileState originals in Enum.GetValues<IntentFileState>())
        {
            ChargingPageStateView page = ChargingPageStateModel.Resolve(new ChargingPageStateInput
            {
                HasController = true, IntentState = intent, OriginalsState = originals, LimitIsOn = true,
            });
            ChargeStatusViewState view = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
            {
                HasController = true, GateAllowed = true, IntentState = intent, OriginalsState = originals, FirmwareLimit = 80,
            });
            if (page.CanRestore) Assert.True(view.RestoreUsable, $"{intent}/{originals}: Restore shown but not usable");
        }
    }

    // ---- R3: tooltips and help text follow the state ---------------------------------------------------------------

    [Fact]
    public void A_disabled_control_says_why_in_its_tooltip_and_help_text()
    {
        ControlHint hint = ControlHints.For(enabled: false, disabledReason: "Busy now.", defaultToolTip: "Restore laptop defaults", defaultHelpText: "Puts back the original charge settings.");
        Assert.Equal("Busy now.", hint.ToolTip);
        Assert.Equal("Busy now.", hint.HelpText);
    }

    [Fact]
    public void An_enabled_control_gets_its_own_tooltip_and_help_text_back()
    {
        ControlHint disabled = ControlHints.For(false, "Busy now.", "Restore laptop defaults", "Puts back the original charge settings.");
        ControlHint enabled = ControlHints.For(true, "Busy now.", "Restore laptop defaults", "Puts back the original charge settings.");
        Assert.NotEqual(disabled, enabled);
        Assert.Equal("Restore laptop defaults", enabled.ToolTip);
        Assert.Equal("Puts back the original charge settings.", enabled.HelpText);
    }

    [Fact]
    public void A_control_without_its_own_text_is_left_with_none()
    {
        ControlHint enabled = ControlHints.For(true, "Busy now.", null, null);
        Assert.Null(enabled.ToolTip);
        Assert.Equal(string.Empty, enabled.HelpText);
        ControlHint disabledNoReason = ControlHints.For(false, null, "Apply", "Applies the limit.");
        Assert.Equal("Apply", disabledNoReason.ToolTip);
        Assert.Equal("Applies the limit.", disabledNoReason.HelpText);
    }

    [Fact]
    public void Charging_page_restores_each_control_tooltip_and_help_text_from_the_state()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "BatteryCarePortal.App", "Pages", "ChargingPage.xaml.cs"));
        string body = Body(source, "private void SetControlState(");
        Assert.Contains("ControlHints.For(", body, StringComparison.Ordinal);
        Assert.Contains("ToolTipService.SetToolTip(", body, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetHelpText(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("SetToolTip(control, null)", source, StringComparison.Ordinal);
        // The resource tooltips and help texts are read once, before the first refresh replaces anything.
        Assert.Matches(new Regex(@"InitializeComponent\(\);[\s\S]*?RememberHints\(\);"), source);
    }

    private static string Body(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing: {signature}");
        int end = source.IndexOf("\n    }", start, StringComparison.Ordinal);
        return source[start..end];
    }

    internal static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "BatteryCarePortal.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new FileNotFoundException("solution root");
    }
}
