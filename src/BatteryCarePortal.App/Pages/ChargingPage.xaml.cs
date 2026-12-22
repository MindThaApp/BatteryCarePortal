using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Portal.Core.Battery;
using Portal.Core.Services;

namespace BatteryCarePortal.Pages;

public sealed partial class ChargingPage : Page
{
    private enum Notice { None, NeedsReapply, ChangedElsewhere }

    private readonly VisualFirstRunner _runner = new();
    private readonly ChargeValueEditModel _valueEdit = new();
    private readonly ChargingNoticeModel _notices = new();
    private bool _updating;
    private Notice _notice;
    private ChargeActionStatus? _lastAction;
    private ChargingPageStateInput _lastInput = new() { SupportChecked = false };
    private ChargingPageStateView _stateView = ChargingPageStateModel.Resolve(new ChargingPageStateInput { SupportChecked = false });

    public ChargingPage()
    {
        InitializeComponent();
        RememberHints();
        LayoutHelper.AlignToStart(Column);
        Loaded += (_, _) =>
        {
            AppServices.SupportChanged += Refresh;
            AppServices.ChargeStateChanged += Refresh;
            AppServices.ChargeWriteChanged += Refresh;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            AppServices.SupportChanged -= Refresh;
            AppServices.ChargeStateChanged -= Refresh;
            AppServices.ChargeWriteChanged -= Refresh;
        };
    }

    // Async void handlers on this page never let an exception out: it would end the app.
    private async void Refresh()
    {
        try { await RefreshAsync(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private void ShowError(Exception ex)
    {
        try { ShowStatus(InfoBarSeverity.Error, string.Format(Strings.Get("ChargeResultFailed"), ex.Message)); }
        catch (Exception) { }
    }

    private async Task RefreshAsync()
    {
        DeviceSupport? support = AppServices.Support;
        ChargeLimitController? controller = AppServices.Charge;
        if (support is null || controller is null)
        {
            var input = new ChargingPageStateInput
            {
                SupportChecked = support is not null,
                Support = support?.State ?? DeviceSupportState.Supported,
                HasController = false,
                BetaOptIn = support?.BetaOptIn ?? false,
                Busy = _runner.IsBusy,
            };
            _lastInput = input;
            string? sentence = support is null ? null : (await Task.Run(() => ChargeStatusView.Build(null, false))).Sentence;
            ApplyStateView(ChargingPageStateModel.Resolve(input), sentence);
            ShowValueEdit(_valueEdit.Refresh(null, null, null, null));
            _notice = Notice.None;
            _notices.Update(ChargingNoticeKind.None);
            NoticeInfo.IsOpen = false;
            return;
        }

        bool busy = _runner.IsBusy || controller.IsBusy;
        (ChargeLimitState state, WriteGateResult gate, ChargeIntent? intent, IntentFileState intentState, IntentFileState originalsState, ChargeStatusView view) =
            await Task.Run(() => (controller.ReadState(), controller.EvaluateGate(), controller.LoadIntent(), controller.IntentState,
                controller.OriginalsState, ChargeStatusView.Build(_lastAction, busy)));
        if (!ReferenceEquals(controller, AppServices.Charge)) return;

        bool limitIsOn = state.Limit is int l && l < 100;
        var stateInput = new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = support.State,
            HasController = true,
            BetaOptIn = support.BetaOptIn,
            Busy = busy,
            Refusal = gate.Allowed ? WriteRefusal.None : gate.Refusal,
            IntentState = intentState,
            OriginalsState = originalsState,
            LimitIsOn = limitIsOn,
            LimitReportedOff = state.Limit == 100,
            CanStartTopUp = view.CanStartTopUp,
            CanStopTopUp = view.CanStopTopUp,
        };
        _lastInput = stateInput;
        ChargingPageStateView sv = ChargingPageStateModel.Resolve(stateInput);

        BetaChip.Visibility = gate.Decision == WriteGateDecision.BetaOptIn ? Visibility.Visible : Visibility.Collapsed;
        // A saved-state guard drops an unapplied choice (with a note): it is never applied to a file the app cannot use.
        ConfigureCapabilities(controller, state, intent, savedStateUsable: !sv.SavedStateBlocked);
        ShowState(controller.Capabilities, state);
        ShowNotice(sv.SavedStateBlocked ? null : intent);
        ShowTopUp(view);
        ApplyStateView(sv, view.Sentence);
    }


    private void ShowTopUp(ChargeStatusView view)
    {
        TopUpButton.Visibility = view.CanStartTopUp ? Visibility.Visible : Visibility.Collapsed;
        StopTopUpButton.Visibility = view.CanStopTopUp ? Visibility.Visible : Visibility.Collapsed;
        TopUpText.Text = view.CanStopTopUp
            ? string.Format(Strings.Get("ChargeTopUpRunning"), ChargeStatusView.TopUpEndText(view.Intent?.TopUpUntil))
            : string.Format(Strings.Get("ChargeTopUpText"), (int)TopUpPolicy.MaxDuration.TotalHours);
    }

    private void ApplyStateView(ChargingPageStateView sv, string? sentenceOverride = null)
    {
        _stateView = sv;
        // In a saved-state guard the model's key names the exact cause and the one action shown (Turn off or reset).
        UnavailableText.Text = sv.SavedStateBlocked ? Strings.Get(sv.StatusKey) : sentenceOverride ?? Strings.Get(sv.StatusKey);
        UnavailableText.Visibility = Visibility.Visible;

        if (sv.PrimaryAction != ChargingPrimaryAction.None && sv.PrimaryActionLabelKey is { } labelKey)
        {
            PrimaryActionButton.Content = Strings.Get(labelKey);
            // A disabled action says why in its tooltip; an enabled one says what it does.
            string? tip = !sv.CanPrimaryAction && sv.PrimaryActionDisabledReasonKey is { } reasonKey ? Strings.Get(reasonKey)
                : sv.PrimaryActionTooltipKey is { } tipKey ? Strings.Get(tipKey) : null;
            ToolTipService.SetToolTip(PrimaryActionButton, tip);
            AutomationProperties.SetHelpText(PrimaryActionButton, tip ?? string.Empty);
            PrimaryActionButton.IsEnabled = sv.CanPrimaryAction && (sv.PrimaryAction != ChargingPrimaryAction.ResetAppState || sv.CanResetState);
            PrimaryActionButton.Visibility = Visibility.Visible;
        }
        else
        {
            PrimaryActionButton.Visibility = Visibility.Collapsed;
        }

        LimitCard.Visibility = sv.ShowLimitCard ? Visibility.Visible : Visibility.Collapsed;
        TopUpCard.Visibility = sv.ShowTopUpCard ? Visibility.Visible : Visibility.Collapsed;
        RestoreCard.Visibility = sv.ShowRestoreCard ? Visibility.Visible : Visibility.Collapsed;
        ResetPanel.Visibility = sv.ShowResetPanel ? Visibility.Visible : Visibility.Collapsed;

        UpdateEnabled();
    }

    // The value control appears only when the firmware takes a value; conservation mode is on/off at a fixed level.
    // An unapplied choice is never reset here: the edit model decides when the control is rebuilt or set.
    private void ConfigureCapabilities(ChargeLimitController controller, ChargeLimitState state, ChargeIntent? intent, bool savedStateUsable)
    {
        ChargeLimitCapabilities caps = controller.Capabilities;
        ChargeValueEditView edit = _valueEdit.Refresh(controller, caps, state.Limit, intent is { LimitOn: true } ? intent.Limit : null, savedStateUsable);
        ValueSlider.Visibility = ValueCombo.Visibility = Visibility.Collapsed;
        ValuePanel.Visibility = Visibility.Collapsed;
        _updating = true;
        try
        {
            switch (caps.Kind)
            {
                case ChargeLimitKind.OnOffConservation:
                    CapabilityText.Text = string.Format(Strings.Get("ChargeCapConservation"), caps.ConservationPercent);
                    break;
                case ChargeLimitKind.ContinuousRange:
                    CapabilityText.Text = string.Format(Strings.Get("ChargeCapRange"), caps.MinLimit, caps.MaxLimit);
                    if (edit.RebuildChoices)
                    {
                        ValueSlider.Minimum = caps.MinLimit;
                        ValueSlider.Maximum = caps.MaxLimit;
                    }
                    if (edit.PushDisplayValue && edit.DisplayValue is int sliderValue) ValueSlider.Value = sliderValue;
                    ValueSlider.Visibility = ValuePanel.Visibility = Visibility.Visible;
                    break;
                case ChargeLimitKind.FixedValues:
                    CapabilityText.Text = Strings.Get("ChargeCapFixed");
                    if (edit.RebuildChoices)
                    {
                        ValueCombo.Items.Clear();
                        foreach (int v in caps.DiscreteValues.Where(v => v < 100))
                            ValueCombo.Items.Add(new ComboBoxItem { Content = $"{v}%", Tag = v });
                    }
                    if (edit.PushDisplayValue)
                    {
                        ValueCombo.SelectedItem = ValueCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == edit.DisplayValue)
                            ?? ValueCombo.Items.OfType<ComboBoxItem>().LastOrDefault();
                    }
                    ValueCombo.Visibility = ValuePanel.Visibility = Visibility.Visible;
                    break;
                default:
                    CapabilityText.Text = Strings.Get("ChargeStatusNotDetected");
                    break;
            }
        }
        finally
        {
            _updating = false;
        }
        ShowValueEdit(edit);
    }

    private void ShowValueEdit(ChargeValueEditView edit)
    {
        PendingBadge.Visibility = edit.PendingKey is not null ? Visibility.Visible : Visibility.Collapsed;
        PendingText.Text = edit.PendingKey is { } key ? Strings.Get(key) : string.Empty;
        if (edit.DiscardedKey is { } discardedKey) ShowStatus(InfoBarSeverity.Informational, Strings.Get(discardedKey));
    }

    private void OnValueSliderChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_updating) return;
        ShowValueEdit(_valueEdit.UserChose((int)Math.Round(e.NewValue)));
    }

    private void OnValueComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || (ValueCombo.SelectedItem as ComboBoxItem)?.Tag is not int value) return;
        ShowValueEdit(_valueEdit.UserChose(value));
    }

    private void ShowState(ChargeLimitCapabilities caps, ChargeLimitState state)
    {
        _updating = true;
        LimitSwitch.IsOn = state.Limit is int l && l < 100;
        _updating = false;
        ReadBackText.Text = state.Limit switch
        {
            null => string.Format(Strings.Get("ChargeReadBackUnknown"), state.Message ?? string.Empty),
            >= 100 => Strings.Get("ChargeReadBackOff"),
            int limit when caps.Kind == ChargeLimitKind.OnOffConservation => string.Format(Strings.Get("ChargeReadBackConservationOn"), limit),
            int limit => string.Format(Strings.Get("ChargeReadBackOn"), limit),
        };
    }

    // A notice shows once per cause: after the user closes it, a refresh or a wake does not bring it back until the
    // cause changes (another failed re-apply, or another change made outside the app).
    private void ShowNotice(ChargeIntent? intent)
    {
        bool needsReapply = intent is { Managed: true, LimitOn: true } && (intent.NeedsReapply || intent.ReapplyFailed);
        bool changedElsewhere = !needsReapply && AppServices.LastReapply?.Status == ChargeActionStatus.ChangedElsewhere && intent is { Managed: true };
        ChargingNoticeView noticeView = needsReapply
            ? _notices.Update(intent!.ReapplyFailed ? ChargingNoticeKind.ReapplyFailed : ChargingNoticeKind.NeedsReapply, $"{intent!.UpdatedUtc:O}")
            : changedElsewhere
                ? _notices.Update(ChargingNoticeKind.ChangedElsewhere, AppServices.LastReapply?.Message)
                : _notices.Update(ChargingNoticeKind.None);
        _notice = !noticeView.IsOpen ? Notice.None : needsReapply ? Notice.NeedsReapply : Notice.ChangedElsewhere;
        switch (_notice)
        {
            case Notice.NeedsReapply:
                NoticeInfo.Title = Strings.Get("ChargeNoticeReapplyTitle");
                NoticeInfo.Message = Strings.Get(intent!.ReapplyFailed ? "ChargeNoticeReapplyFailedText" : "ChargeNoticeReapplyText");
                NoticePrimaryButton.Content = Strings.Get("ChargeNoticePutBack");
                SetOwnHint(NoticePrimaryButton, ChargingNoticeHints.Primary(reapply: true));
                NoticeSecondaryButton.Visibility = Visibility.Collapsed;
                break;
            case Notice.ChangedElsewhere:
                NoticeInfo.Title = Strings.Get("ChargeNoticeChangedTitle");
                NoticeInfo.Message = AppServices.LastReapply?.Message ?? string.Empty;
                NoticePrimaryButton.Content = Strings.Get("ChargeNoticeUseApp");
                NoticeSecondaryButton.Content = Strings.Get("ChargeNoticeKeepLaptop");
                SetOwnHint(NoticePrimaryButton, ChargingNoticeHints.Primary(reapply: false));
                SetOwnHint(NoticeSecondaryButton, ChargingNoticeHints.Secondary);
                NoticeSecondaryButton.Visibility = Visibility.Visible;
                break;
        }
        NoticeInfo.IsOpen = _notice != Notice.None;
    }

    private void OnNoticeClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton) _notices.Dismissed();
    }

    private int? CurrentValue() => AppServices.Charge?.Capabilities.Kind switch
    {
        ChargeLimitKind.ContinuousRange => (int)Math.Round(ValueSlider.Value),
        ChargeLimitKind.FixedValues => (ValueCombo.SelectedItem as ComboBoxItem)?.Tag as int?,
        _ => null,
    };

    private async Task Guarded(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private async void OnLimitToggled(object sender, RoutedEventArgs e) => await Guarded(async () =>
    {
        if (_updating || _runner.IsBusy) return;
        bool on = LimitSwitch.IsOn;
        int? value = CurrentValue();
        await RunAsync(
            c => c.SetLimitAsync(on, value),
            rollback: () =>
            {
                _updating = true;
                LimitSwitch.IsOn = !on;
                _updating = false;
            },
            writesValue: true);
    });

    private async void OnApplyValue(object sender, RoutedEventArgs e) => await Guarded(async () =>
    {
        int? value = CurrentValue();
        await RunAsync(c => c.SetLimitAsync(true, value), writesValue: true);
    });

    private async void OnRestore(object sender, RoutedEventArgs e) => await Guarded(async () =>
    {
        if (_runner.IsBusy) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Strings.Get("ChargeRestoreConfirmTitle"),
            Content = Strings.Get("ChargeRestoreConfirmText"),
            PrimaryButtonText = Strings.Get("ChargeRestoreConfirmYes"),
            CloseButtonText = Strings.Get("DialogCancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunAsync(c => c.RestoreDefaultsAsync());
    });

    private async void OnTopUp(object sender, RoutedEventArgs e) =>
        await Guarded(() => RunAsync(c => c.StartTopUpAsync(TopUpPolicy.MaxDuration)));

    private async void OnStopTopUp(object sender, RoutedEventArgs e) =>
        await Guarded(() => RunAsync(c => c.EndTopUpAsync()));

    private async void OnResetState(object sender, RoutedEventArgs e) =>
        await Guarded(() => RunAsync(c => Task.FromResult(c.ResetAppState())));

    private async void OnPrimaryAction(object sender, RoutedEventArgs e) => await Guarded(async () =>
    {
        switch (_stateView.PrimaryAction)
        {
            case ChargingPrimaryAction.CheckAgain:
                await AppServices.CheckDeviceAsync();
                break;
            case ChargingPrimaryAction.OpenSettings:
                App.Instance?.OpenPage("Settings");
                break;
            case ChargingPrimaryAction.OpenPowerPlanManager:
                PowerPlanManagerLaunch ppm = await Task.Run(AppServices.ResolvePowerPlanManager);
                bool launched = ppm.ProtocolUri is { } protocol && await Windows.System.Launcher.LaunchUriAsync(new Uri(protocol));
                if (!launched && ppm.AppsFolderTarget is { } target)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + target) { UseShellExecute = true });
                break;
            case ChargingPrimaryAction.ResetAppState:
                await RunAsync(c => Task.FromResult(c.ResetAppState()));
                break;
            case ChargingPrimaryAction.TurnOffLimit:
                // Only on this click: sets 100 %, never captures new originals and never writes a locked or newer file.
                await RunAsync(c => c.TurnOffWithoutOriginalsAsync());
                break;
            case ChargingPrimaryAction.ReadSavedStateAgain:
                // Every page, the flyout and the tray read the files again. Nothing is written.
                AppServices.NotifyChargeChanged();
                break;
            case ChargingPrimaryAction.UpdateApp:
                await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-windows-store://downloadsandupdates"));
                break;
        }
    });

    private async void OnNoticePrimary(object sender, RoutedEventArgs e) => await Guarded(async () =>
    {
        int? fallback = CurrentValue();
        await RunAsync(c =>
        {
            ChargeIntent? saved = c.LoadIntent();
            int? value = saved is { LimitOn: true } intent ? intent.Limit : fallback;
            return c.SetLimitAsync(true, value);
        });
    });

    private async void OnNoticeSecondary(object sender, RoutedEventArgs e) =>
        await Guarded(() => RunAsync(c => Task.FromResult(c.KeepFirmwareValue())));

    /// <summary>One change at a time: visual busy feedback appears before work starts, and failed toggles roll back immediately.</summary>
    private async Task RunAsync(Func<ChargeLimitController, Task<ChargeActionResult>> action, Action? rollback = null, bool writesValue = false)
    {
        if (_runner.IsBusy || AppServices.Charge is not { } controller) return;
        try
        {
            VisualCommandOutcome<bool, ChargeActionResult> outcome = await _runner.ExecuteAsync(
                previousState: false,
                optimisticState: true,
                applyVisual: _ =>
                {
                    StatusInfo.IsOpen = false;
                    SetBusyVisual(true);
                },
                workAsync: () => Task.Run(() => action(controller)),
                isSuccess: r => r.Succeeded,
                rollbackVisual: _ => rollback?.Invoke());

            if (outcome.WasBusy) return;

            if (outcome.Error is { } ex)
            {
                ShowStatus(InfoBarSeverity.Error, string.Format(Strings.Get("ChargeResultFailed"), ex.Message));
                if (writesValue) _valueEdit.ApplyFailed();
            }
            else if (outcome.Result is { } result)
            {
                ShowResult(result);
                _lastAction = result.Status;
                if (result.Succeeded) AppServices.ClearReapplyNotice();
                if (writesValue)
                {
                    if (result.Succeeded) _valueEdit.ApplySucceeded();
                    else _valueEdit.ApplyFailed();
                }
            }
        }
        finally
        {
            SetBusyVisual(false);
            // Refreshes this page (subscribed while loaded), the flyout, the Overview page and the tray.
            AppServices.NotifyChargeChanged();
        }
    }

    private void ShowResult(ChargeActionResult r)
    {
        // Tried again by itself: nothing to tell yet.
        if (!ChargeResultDisplay.Shows(r)) return;
        switch (r.Status)
        {
            case ChargeActionStatus.Applied:
            case ChargeActionStatus.AlreadySet:
                ShowStatus(InfoBarSeverity.Success, Strings.Get("ChargeResultApplied"));
                break;
            case ChargeActionStatus.AppliedNotConfirmed:
                ShowStatus(InfoBarSeverity.Warning, Strings.Get("ChargeResultNotConfirmed"));
                break;
            case ChargeActionStatus.NeedsElevation:
                ShowStatus(InfoBarSeverity.Warning, Strings.Get("ChargeResultNeedsElevation"));
                break;
            case ChargeActionStatus.Cancelled:
                ShowStatus(InfoBarSeverity.Informational, Strings.Get("ChargeResultCancelled"));
                break;
            case ChargeActionStatus.Refused:
                ShowStatus(InfoBarSeverity.Warning, ChargeStatusView.RefusalText(r.Refusal, r.Message));
                break;
            case ChargeActionStatus.ReadBackMismatch:
                ShowStatus(InfoBarSeverity.Error, string.Format(Strings.Get("ChargeResultMismatch"), r.Message));
                break;
            case ChargeActionStatus.Busy:
                ShowStatus(InfoBarSeverity.Informational, Strings.Get("ChargeResultBusy"));
                break;
            case ChargeActionStatus.NothingToRestore:
                ShowStatus(InfoBarSeverity.Informational, Strings.Get("ChargeResultNothingToRestore"));
                break;
            case ChargeActionStatus.StateReset:
                ShowStatus(InfoBarSeverity.Success, r.Message);
                break;
            case ChargeActionStatus.NothingToDo:
                ShowStatus(InfoBarSeverity.Informational, r.Message);
                break;
            default:
                ShowStatus(InfoBarSeverity.Error, string.Format(Strings.Get("ChargeResultFailed"), r.Message));
                break;
        }
    }

    private void ShowStatus(InfoBarSeverity severity, string message)
    {
        StatusInfo.Severity = severity;
        StatusInfo.Message = message;
        StatusInfo.IsOpen = true;
    }

    private void SetBusyVisual(bool busy)
    {
        BusyRing.IsActive = busy;
        _lastInput = _lastInput with { Busy = busy };
        ApplyStateView(ChargingPageStateModel.Resolve(_lastInput), busy ? ChargeStatusView.SentenceFor(ChargeStatusKind.Writing) : null);
    }

    /// <summary>Each control's own tooltip and help text from its resources, read once before any refresh replaces them.</summary>
    private readonly Dictionary<Control, (object? ToolTip, string? HelpText)> _ownHints = new();

    private void RememberHints()
    {
        foreach (Control control in new Control[] { LimitSwitch, ValueSlider, ValueCombo, ApplyValueButton, RestoreButton, ResetStateButton,
                     NoticePrimaryButton, NoticeSecondaryButton, TopUpButton, StopTopUpButton })
        {
            object? tip = ToolTipService.GetToolTip(control);
            string? help = AutomationProperties.GetHelpText(control);
            _ownHints[control] = (tip, string.IsNullOrEmpty(help) ? null : help);
        }
    }

    // The notice buttons change their action with the notice, so their own tooltip and help text change with it.
    private void SetOwnHint(Control control, (string ToolTipKey, string HelpKey) keys) =>
        _ownHints[control] = (Strings.Get(keys.ToolTipKey), Strings.Get(keys.HelpKey));

    // Every refresh sets both from the current state: a disabled control says why, an enabled one gets its own text back.
    private void SetControlState(Control control, bool enabled, string? disabledReasonKey)
    {
        control.IsEnabled = enabled;
        (object? ownTip, string? ownHelp) = _ownHints.TryGetValue(control, out var own) ? own : (null, null);
        ControlHint hint = ControlHints.For(enabled, disabledReasonKey is { } key ? Strings.Get(key) : null, ownTip, ownHelp);
        ToolTipService.SetToolTip(control, hint.ToolTip);
        AutomationProperties.SetHelpText(control, hint.HelpText);
    }

    private void UpdateEnabled()
    {
        ChargingPageStateView sv = _stateView;
        SetControlState(LimitSwitch, sv.CanToggleLimit, sv.ControlsDisabledReasonKey);
        SetControlState(ValueSlider, sv.CanEditValue, sv.ControlsDisabledReasonKey);
        SetControlState(ValueCombo, sv.CanEditValue, sv.ControlsDisabledReasonKey);
        SetControlState(ApplyValueButton, sv.CanApplyValue, sv.ApplyDisabledReasonKey ?? sv.ControlsDisabledReasonKey);
        SetControlState(RestoreButton, sv.CanRestore, sv.ControlsDisabledReasonKey);
        SetControlState(ResetStateButton, sv.CanResetState, sv.ControlsDisabledReasonKey);
        SetControlState(NoticePrimaryButton, sv.CanNoticePrimary, sv.ControlsDisabledReasonKey);
        SetControlState(NoticeSecondaryButton, sv.CanNoticeSecondary, sv.ControlsDisabledReasonKey);
        SetControlState(TopUpButton, sv.CanStartTopUp, sv.ControlsDisabledReasonKey);
        SetControlState(StopTopUpButton, sv.CanStopTopUp, sv.ControlsDisabledReasonKey);
    }
}
