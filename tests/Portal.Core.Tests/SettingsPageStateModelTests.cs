using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

public class SettingsPageStateModelTests
{
    [Theory]
    [InlineData(CrashChoiceProblem.Locked, CrashChoiceProblem.None, true)]
    [InlineData(CrashChoiceProblem.Locked, CrashChoiceProblem.Damaged, true)]
    [InlineData(CrashChoiceProblem.Locked, CrashChoiceProblem.Newer, true)]
    [InlineData(CrashChoiceProblem.Locked, CrashChoiceProblem.Locked, false)]
    [InlineData(CrashChoiceProblem.None, CrashChoiceProblem.None, false)]
    [InlineData(CrashChoiceProblem.None, CrashChoiceProblem.Locked, false)]
    [InlineData(CrashChoiceProblem.Damaged, CrashChoiceProblem.None, false)]
    public void Every_value_is_shown_again_when_a_lock_ends(CrashChoiceProblem shown, CrashChoiceProblem now, bool again) =>
        Assert.Equal(again, SettingsPageStateModel.LockEnded(shown, now));

    [Fact]
    public void Build_DefaultInputs_ReturnsReadyState()
    {
        SettingsPageStateModel model = SettingsPageStateModel.Build();

        Assert.Equal(SettingsPageState.Ready, model.State);
        Assert.Equal("SettingsStateReady", model.StatusKey);
        Assert.Null(model.ErrorDetail);
        Assert.False(model.ShowStatusBanner);
        Assert.Equal(SettingsStatusSeverity.Informational, model.StatusSeverity);
        Assert.Equal(SettingsPrimaryAction.None, model.PrimaryAction);
        Assert.Null(model.PrimaryActionLabelKey);
        Assert.Null(model.PrimaryActionHelpKey);
        Assert.False(model.CanRunPrimaryAction);
        Assert.Null(model.PrimaryActionDisabledReasonKey);
        Assert.True(model.CanEditAppearance);
        Assert.Null(model.AppearanceDisabledReasonKey);
        Assert.False(model.CanResetAppearance);
        Assert.Equal("SettingsDisabledAlreadyDefault", model.ResetAppearanceDisabledReasonKey);
        Assert.True(model.CanEditNotifications);
        Assert.Null(model.NotificationsDisabledReasonKey);
        Assert.True(model.CanToggleBeta);
        Assert.Null(model.BetaDisabledReasonKey);
        Assert.True(model.CanEditCrashReporting);
        Assert.Null(model.CrashReportingDisabledReasonKey);
        Assert.True(model.CanUseAboutActions);
    }

    [Fact]
    public void Build_CustomizedAppearance_ReturnsCustomizedStateWithResetPrimaryAction()
    {
        SettingsPageStateModel model = SettingsPageStateModel.Build(isDefaultAppearance: false);

        Assert.Equal(SettingsPageState.Customized, model.State);
        Assert.Equal("SettingsStateCustomized", model.StatusKey);
        Assert.False(model.ShowStatusBanner);
        Assert.Equal(SettingsPrimaryAction.ResetAppearance, model.PrimaryAction);
        Assert.Equal("SettingsActionResetAppearance", model.PrimaryActionLabelKey);
        Assert.Equal("SettingsActionResetAppearanceHelp", model.PrimaryActionHelpKey);
        Assert.True(model.CanRunPrimaryAction);
        Assert.Null(model.PrimaryActionDisabledReasonKey);
        Assert.True(model.CanResetAppearance);
        Assert.Null(model.ResetAppearanceDisabledReasonKey);
    }

    [Fact]
    public void Build_BetaOptInWithoutSavedOriginals_ReturnsBetaActiveState()
    {
        SettingsPageStateModel model = SettingsPageStateModel.Build(betaOptIn: true, isDefaultAppearance: false);

        Assert.Equal(SettingsPageState.BetaActive, model.State);
        Assert.Equal("SettingsStateBetaActive", model.StatusKey);
        Assert.False(model.ShowStatusBanner);
        Assert.Equal(SettingsPrimaryAction.None, model.PrimaryAction);
        Assert.True(model.CanToggleBeta);
        Assert.True(model.CanResetAppearance);
    }

    [Fact]
    public void Build_BetaActiveWithSavedOriginals_ReturnsBetaActiveWithChangesWarning()
    {
        SettingsPageStateModel model = SettingsPageStateModel.Build(
            betaOptIn: true,
            betaActive: true,
            hasSavedOriginals: true);

        Assert.Equal(SettingsPageState.BetaActiveWithChanges, model.State);
        Assert.Equal("SettingsStateBetaActiveWithChanges", model.StatusKey);
        Assert.True(model.ShowStatusBanner);
        Assert.Equal(SettingsStatusSeverity.Warning, model.StatusSeverity);
        Assert.Equal(SettingsPrimaryAction.None, model.PrimaryAction);
        Assert.True(model.CanToggleBeta);
        Assert.False(model.CanResetAppearance);
        Assert.Equal("SettingsDisabledAlreadyDefault", model.ResetAppearanceDisabledReasonKey);
    }

    [Fact]
    public void Build_SaveFailed_ReturnsErrorWithReloadPrimaryActionAndEditableControls()
    {
        SettingsPageStateModel model = SettingsPageStateModel.Build(
            isDefaultAppearance: false,
            saveError: "Access denied");

        Assert.Equal(SettingsPageState.SaveFailed, model.State);
        Assert.Equal("SettingsStateSaveFailed", model.StatusKey);
        Assert.Equal("Access denied", model.ErrorDetail);
        Assert.True(model.ShowStatusBanner);
        Assert.Equal(SettingsStatusSeverity.Error, model.StatusSeverity);
        Assert.Equal(SettingsPrimaryAction.ReloadSettings, model.PrimaryAction);
        Assert.Equal("SettingsActionReload", model.PrimaryActionLabelKey);
        Assert.Equal("SettingsActionReloadHelp", model.PrimaryActionHelpKey);
        Assert.True(model.CanRunPrimaryAction);
        Assert.True(model.CanEditAppearance);
        Assert.True(model.CanResetAppearance);
        Assert.True(model.CanEditNotifications);
        Assert.True(model.CanToggleBeta);
        Assert.True(model.CanEditCrashReporting);
        Assert.True(model.CanUseAboutActions);
    }

    [Fact]
    public void Build_CheckingDevice_DisablesAllEditingControlsWithBusyReason()
    {
        SettingsPageStateModel model = SettingsPageStateModel.Build(
            isBusy: true,
            isDefaultAppearance: false,
            saveError: "ignored while busy");

        Assert.Equal(SettingsPageState.CheckingDevice, model.State);
        Assert.Equal("SettingsStateCheckingDevice", model.StatusKey);
        Assert.True(model.ShowStatusBanner);
        Assert.Equal(SettingsStatusSeverity.Informational, model.StatusSeverity);
        Assert.Equal(SettingsPrimaryAction.None, model.PrimaryAction);
        Assert.False(model.CanRunPrimaryAction);
        Assert.False(model.CanEditAppearance);
        Assert.Equal("SettingsDisabledBusy", model.AppearanceDisabledReasonKey);
        Assert.False(model.CanResetAppearance);
        Assert.Equal("SettingsDisabledBusy", model.ResetAppearanceDisabledReasonKey);
        Assert.False(model.CanEditNotifications);
        Assert.Equal("SettingsDisabledBusy", model.NotificationsDisabledReasonKey);
        Assert.False(model.CanToggleBeta);
        Assert.Equal("SettingsDisabledBusy", model.BetaDisabledReasonKey);
        Assert.False(model.CanEditCrashReporting);
        Assert.Equal("SettingsDisabledBusy", model.CrashReportingDisabledReasonKey);
        Assert.True(model.CanUseAboutActions);
    }

    [Fact]
    public void Build_LoadFailed_TakesPrecedenceAndDisablesAllEditingControls()
    {
        SettingsPageStateModel model = SettingsPageStateModel.Build(
            isBusy: false,
            isDefaultAppearance: false,
            betaOptIn: true,
            betaActive: true,
            hasSavedOriginals: true,
            loadError: "Corrupt JSON",
            saveError: "Write error");

        Assert.Equal(SettingsPageState.LoadFailed, model.State);
        Assert.Equal("SettingsStateLoadFailed", model.StatusKey);
        Assert.Equal("Corrupt JSON", model.ErrorDetail);
        Assert.True(model.ShowStatusBanner);
        Assert.Equal(SettingsStatusSeverity.Error, model.StatusSeverity);
        Assert.Equal(SettingsPrimaryAction.ReloadSettings, model.PrimaryAction);
        Assert.True(model.CanRunPrimaryAction);
        Assert.Null(model.PrimaryActionDisabledReasonKey);
        Assert.False(model.CanEditAppearance);
        Assert.Equal("SettingsDisabledLoadFailed", model.AppearanceDisabledReasonKey);
        Assert.False(model.CanResetAppearance);
        Assert.Equal("SettingsDisabledLoadFailed", model.ResetAppearanceDisabledReasonKey);
        Assert.False(model.CanEditNotifications);
        Assert.Equal("SettingsDisabledLoadFailed", model.NotificationsDisabledReasonKey);
        Assert.False(model.CanToggleBeta);
        Assert.Equal("SettingsDisabledLoadFailed", model.BetaDisabledReasonKey);
        Assert.False(model.CanEditCrashReporting);
        Assert.Equal("SettingsDisabledLoadFailed", model.CrashReportingDisabledReasonKey);
        Assert.True(model.CanUseAboutActions);
    }

    [Fact]
    public void Build_LoadFailedWhileBusy_DisablesPrimaryActionWithBusyReason()
    {
        SettingsPageStateModel model = SettingsPageStateModel.Build(
            isBusy: true,
            loadError: "Disk unavailable");

        Assert.Equal(SettingsPageState.LoadFailed, model.State);
        Assert.Equal(SettingsPrimaryAction.ReloadSettings, model.PrimaryAction);
        Assert.False(model.CanRunPrimaryAction);
        Assert.Equal("SettingsDisabledBusy", model.PrimaryActionDisabledReasonKey);
    }

    [Fact]
    public void Build_AllStates_HaveDistinctStatusKeysAndConsistentDisabledReasons()
    {
        SettingsPageStateModel[] models =
        [
            SettingsPageStateModel.Build(loadError: "Load error"),
            SettingsPageStateModel.Build(isBusy: true),
            SettingsPageStateModel.Build(saveError: "Save error"),
            .. CrashNoticeTests.EveryView.Select(view => SettingsPageStateModel.Build(crash: CrashChoiceNotice.For(view))),
            SettingsPageStateModel.Build(betaActive: true, hasSavedOriginals: true),
            SettingsPageStateModel.Build(betaOptIn: true),
            SettingsPageStateModel.Build(isDefaultAppearance: false),
            SettingsPageStateModel.Build(),
        ];

        Assert.Equal(Enum.GetValues<SettingsPageState>().Length, models.Length);
        Assert.Equal(models.Length, models.Select(m => m.State).Distinct().Count());
        Assert.Equal(models.Length, models.Select(m => m.StatusKey).Distinct().Count());

        foreach (SettingsPageStateModel m in models)
        {
            Assert.False(string.IsNullOrWhiteSpace(m.StatusKey));
            Assert.Equal(!m.CanEditAppearance, m.AppearanceDisabledReasonKey is not null);
            Assert.Equal(!m.CanResetAppearance, m.ResetAppearanceDisabledReasonKey is not null);
            Assert.Equal(!m.CanEditNotifications, m.NotificationsDisabledReasonKey is not null);
            Assert.Equal(!m.CanToggleBeta, m.BetaDisabledReasonKey is not null);
            Assert.Equal(!m.CanEditCrashReporting, m.CrashReportingDisabledReasonKey is not null);
            Assert.True(m.CanUseAboutActions);

            if (m.PrimaryAction == SettingsPrimaryAction.None)
            {
                Assert.Null(m.PrimaryActionLabelKey);
                Assert.Null(m.PrimaryActionHelpKey);
                Assert.False(m.CanRunPrimaryAction);
                Assert.Null(m.PrimaryActionDisabledReasonKey);
            }
            else
            {
                Assert.False(string.IsNullOrWhiteSpace(m.PrimaryActionLabelKey));
                Assert.False(string.IsNullOrWhiteSpace(m.PrimaryActionHelpKey));
            }
        }
    }
}
