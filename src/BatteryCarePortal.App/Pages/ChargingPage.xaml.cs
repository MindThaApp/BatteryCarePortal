using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Portal.Core.Battery;
using Portal.Core.Services;

namespace BatteryCarePortal.Pages;

public sealed partial class ChargingPage : Page
{
    // The page's own change: one at a time; busy ends on success, failure, an exception and the timeout, and only the
    // newest refresh is applied, with the busy state read when it is applied. The step order lives in ChargeChangeSequence.
    private readonly ChargeChangeTracker _change = new();
    private readonly ChargeChangeSequence _sequence;
    private DispatcherQueueTimer? _changeTimer;
    // An error from a failed refresh stays open while a change runs (only a change's own start closes it).
    private bool _refreshErrorOpen;
    private int _presentedChange = -1;
    private ChargeChangeOutcome _presentedOutcome;
    private readonly ChargeValueEditModel _valueEdit = new();
    private readonly ChargingNoticeModel _notices = new();
    private bool _updating;
    private ChargeActionStatus? _lastAction;
    private ChargingPageStateInput _lastInput = new() { SupportChecked = false };
    private ChargingPageStateView _stateView = ChargingPageStateModel.Resolve(new ChargingPageStateInput { SupportChecked = false });

    public ChargingPage()
    {
        // Every refresh (a write started anywhere, the lock's release, the recheck timer, Check again, opening the page)
        // shows "Changing" or "not answered" before its reads while the lock is held: the reads may hang too.
        _sequence = new ChargeChangeSequence(_change, () => AppServices.Charge?.WriteLockHeldFor,
            () => AppServices.Charge?.WriteLockChanges ?? ChargeWriteLock.Process.Changes, ShowChangeBeforeReads, LogRefreshError);
        InitializeComponent();
        // An error in the result bar can be copied whole (the bar's own text cannot be selected).
        Controls.ErrorCopy.Attach(StatusInfo);
        Controls.ErrorCopy.Attach(NoticeInfo);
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

    /// <summary>
    /// Called by the sequence before the reads of every refresh while a write holds the lock (or "not answered" waits for a
    /// read): shows "Changing" or "not answered" (timed from when the write took the lock) from what is known without
    /// reading the laptop. A page opened during the write has no reading yet; it starts from the device check.
    /// </summary>
    private void ShowChangeBeforeReads(ChargeChangeView now)
    {
        try
        {
            if (!_lastInput.SupportChecked && AppServices.Support is { } support)
            {
                _lastInput = new ChargingPageStateInput
                {
                    SupportChecked = true,
                    Support = support.State,
                    HasController = AppServices.Charge is not null,
                    BetaOptIn = support.BetaOptIn,
                    DriverCause = support.DriverCause,
                };
            }
            ShowChange(now);
        }
        catch (Exception ex) { ShowError(ex); }
    }

    // Kept for the diagnostics report (also in a normal start) and the check-run log; each cause once.
    private static void LogRefreshError(Exception ex)
    {
        string note = $"charging page: showing a reading failed: {StartNotes.Describe(ex)}";
        if (StartNotes.All.Contains(note)) return;
        StartNotes.Add(note);
        AppComposition.Log(note);
    }

    // Async void handlers on this page never let an exception out: it would end the app.
    private async void Refresh()
    {
        try { await RefreshAsync(); }
        catch (Exception ex)
        {
            LogRefreshError(ex);
            ShowError(ex);
            _refreshErrorOpen = true;
            // A refresh that failed never leaves the page busy after the change ended; its error stays open.
            try { ShowBusyState(); } catch (Exception) { }
        }
    }

    private void ShowError(Exception ex)
    {
        try { ShowStatus(InfoBarSeverity.Error, string.Format(Strings.Get("ChargeResultFailed"), ex.Message)); }
        catch (Exception) { }
    }

    private sealed record Reads(ChargeLimitState State, WriteGateResult Gate, ChargeIntent? Intent, IntentFileState IntentState,
        IntentFileState OriginalsState, ChargeStatusView View);

    private async Task RefreshAsync()
    {
        // Shown before any read: a laptop that does not answer the check may not answer these reads either.
        if (AppServices.CheckNotAnswered && !_lastInput.CheckNotAnswered) ShowBusyState();
        DeviceSupport? support = AppServices.Support;
        ChargeLimitController? controller = AppServices.Charge;
        if (support is null || controller is null)
        {
            await _sequence.RefreshAsync(
                () => Task.Run(() => (Sentence: support is null ? null : ChargeStatusView.Build(null, false).Sentence, Pending: AppServices.PendingStart())),
                (read, change) => ApplyWithoutController(support, read.Sentence, read.Pending, change));
            return;
        }

        // Everything below is read back from the laptop; the sentence is built for the read-back state and the busy
        // state is read only when the result is applied, never when the reads started. A refresh that started earlier
        // (for example on the write lock's release, before this page had its result) is never applied over a newer one.
        ChargeActionStatus? lastAction = _lastAction;
        await _sequence.RefreshAsync(
            () => Task.Run(() => new Reads(controller.ReadState(), controller.EvaluateGate(), controller.LoadIntent(), controller.IntentState,
                controller.OriginalsState, ChargeStatusView.Build(lastAction, false))),
            (reads, change) =>
            {
                if (ReferenceEquals(controller, AppServices.Charge)) ApplyReads(support, controller, reads, change);
            });
    }

    private void ApplyWithoutController(DeviceSupport? support, string? sentence, PendingStart pending, ChargeChangeView change)
    {
        var input = new ChargingPageStateInput
        {
            SupportChecked = support is not null,
            Support = support?.State ?? DeviceSupportState.Supported,
            HasController = false,
            LimitNotBack = pending.LimitNotBack(ChargeWriteLock.Process.TopUpStarted),
            DriverCause = support?.DriverCause ?? OneStepCause.DriverMissing,
            CheckNotAnswered = AppServices.CheckNotAnswered,
            IntentState = pending.Saved,
            BetaOptIn = support?.BetaOptIn ?? false,
            Busy = change.Busy,
            NotAnswered = change.NotAnswered,
        };
        _lastInput = input;
        ApplyStateView(ChargingPageStateModel.Resolve(input), StatusSentence(change, sentence));
        PresentChange(change);
        ShowValueEdit(_valueEdit.Refresh(null, null, null, null));
        _notices.Update(ChargingNoticeKind.None);
        NoticeInfo.IsOpen = false;
    }

    private void ApplyReads(DeviceSupport support, ChargeLimitController controller, Reads reads, ChargeChangeView change)
    {
        (ChargeLimitState state, WriteGateResult gate, ChargeIntent? intent, IntentFileState intentState, IntentFileState originalsState, ChargeStatusView view) =
            (reads.State, reads.Gate, reads.Intent, reads.IntentState, reads.OriginalsState, reads.View);
        bool limitIsOn = state.Limit is int l && l < 100;
        var stateInput = new ChargingPageStateInput
        {
            SupportChecked = true,
            Support = support.State,
            HasController = true,
            BetaOptIn = support.BetaOptIn,
            Busy = change.Busy,
            NotAnswered = change.NotAnswered,
            Refusal = gate.Allowed ? WriteRefusal.None : gate.Refusal,
            IntentState = intentState,
            OriginalsState = originalsState,
            LimitReadable = state.Limit is not null,
            LimitIsOn = limitIsOn,
            LimitReportedOff = state.Limit == 100,
            TopUpUnfinished = LimitChangeBlocks.TopUpIsUnfinished(intent, state.Limit),
            CheckNotAnswered = AppServices.CheckNotAnswered,
            CanStartTopUp = view.CanStartTopUp,
            CanStopTopUp = view.CanStopTopUp,
        };
        ChargingPageStateView sv = ChargingPageStateModel.Resolve(stateInput);

        BetaChip.Visibility = gate.Decision == WriteGateDecision.BetaOptIn ? Visibility.Visible : Visibility.Collapsed;
        // A saved-state guard drops an unapplied choice (with a note): it is never applied to a file the app cannot use.
        ConfigureCapabilities(controller, state, intent, savedStateUsable: !sv.SavedStateBlocked);
        // Apply works only for a value other than the limit the laptop reports now.
        stateInput = WithValue(stateInput);
        _lastInput = stateInput;
        sv = ChargingPageStateModel.Resolve(stateInput);
        ShowState(controller.Capabilities, state);
        ShowNotice(ChargingPageStateModel.ShowsNotice(sv) ? intent : null, state.Limit, change.Busy || change.NotAnswered);
        ShowTopUp(view);
        ApplyStateView(sv, StatusSentence(change, view.Sentence));
        PresentChange(change);
    }

    /// <summary>
    /// The status line: "Changing" while busy; the not-answered line from the state model (it names the reading below as
    /// the last one, not a result); otherwise the sentence for what the laptop reports.
    /// </summary>
    private static string? StatusSentence(ChargeChangeView change, string? readBack) =>
        change.Busy ? ChargeStatusView.SentenceFor(ChargeStatusKind.Writing) : change.NotAnswered ? null : readBack;

    /// <summary>
    /// The busy ring and the result bar from the change state: while anything writes, or a write has not answered, the
    /// result bar is closed (a result and "Changing" never show together); after the change, its outcome shows once.
    /// </summary>
    private void PresentChange(ChargeChangeView change)
    {
        BusyRing.IsActive = change.Busy;
        ScheduleRecheck(change.RecheckIn);
        if (change.Busy || change.NotAnswered)
        {
            if (!_refreshErrorOpen) StatusInfo.IsOpen = false;
            return;
        }
        if (change.Outcome == ChargeChangeOutcome.None || (change.Change == _presentedChange && change.Outcome == _presentedOutcome)) return;
        _presentedChange = change.Change;
        _presentedOutcome = change.Outcome;
        switch (change.Outcome)
        {
            case ChargeChangeOutcome.Result when change.Result is { } result:
                ShowResult(result);
                break;
            case ChargeChangeOutcome.Error:
                ShowStatus(InfoBarSeverity.Error, string.Format(Strings.Get("ChargeResultFailed"), change.Error ?? string.Empty));
                break;
            case ChargeChangeOutcome.TimedOut:
                ShowStatus(InfoBarSeverity.Warning, Strings.Get("ChargeResultTimedOut"));
                break;
        }
    }

    /// <summary>Applies only the change state to the last state, without reading the laptop (the change started or ended, or a refresh failed).</summary>
    private void ShowBusyState() => ShowChange(_sequence.Evaluate());

    private void ShowChange(ChargeChangeView change)
    {
        _lastInput = _lastInput with { Busy = change.Busy, NotAnswered = change.NotAnswered, CheckNotAnswered = AppServices.CheckNotAnswered };
        ApplyStateView(ChargingPageStateModel.Resolve(_lastInput), StatusSentence(change, null));
        PresentChange(change);
    }

    // While something writes, the page looks again when the wait would turn into "not answered"; nothing else ends a wait.
    private void ScheduleRecheck(TimeSpan? due)
    {
        if (due is not TimeSpan wait)
        {
            _changeTimer?.Stop();
            return;
        }
        _changeTimer ??= DispatcherQueue.CreateTimer();
        _changeTimer.Stop();
        _changeTimer.Interval = wait + TimeSpan.FromMilliseconds(500);
        _changeTimer.IsRepeating = false;
        _changeTimer.Tick -= OnRecheck;
        _changeTimer.Tick += OnRecheck;
        _changeTimer.Start();
    }

    // The wait turns into "not answered" at once, before any read: reads of a laptop that does not answer may hang too.
    private void OnRecheck(DispatcherQueueTimer sender, object args) => Refresh();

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
        // In a saved-state guard the model's key names the exact cause and the one action shown (Turn off or reset), and
        // "not answered" always shows its own line; a running write says "Changing" (rules in ShowsStatusKey).
        UnavailableText.Text = sentenceOverride is { } sentence && !ChargingPageStateModel.ShowsStatusKey(sv, _lastInput.Busy, hasSentence: true)
            ? sentence
            : Strings.Get(sv.StatusKey);
        UnavailableText.Visibility = Visibility.Visible;

        if (sv.PrimaryAction != ChargingPrimaryAction.None && sv.PrimaryActionLabelKey is { } labelKey)
        {
            PrimaryActionButton.Content = Strings.Get(labelKey);
            // A disabled action says why in its tooltip; an enabled one says what it does.
            string? tip = !sv.CanPrimaryAction && sv.PrimaryActionDisabledReasonKey is { } reasonKey ? Strings.Get(reasonKey)
                : sv.PrimaryActionTooltipKey is { } tipKey ? Strings.Get(tipKey) : null;
            Controls.HostedButton.Apply(PrimaryActionButtonHost, PrimaryActionButton, visible: true,
                enabled: sv.CanPrimaryAction && (sv.PrimaryAction != ChargingPrimaryAction.ResetAppState || sv.CanResetState), tip ?? string.Empty);
        }
        else
        {
            Controls.HostedButton.Apply(PrimaryActionButtonHost, PrimaryActionButton, visible: false, enabled: false, string.Empty);
        }
        if (sv.SecondaryAction != ChargingPrimaryAction.None && sv.SecondaryActionLabelKey is { } secondKey)
        {
            SecondaryActionButton.Content = Strings.Get(secondKey);
            string? tip = (sv.CanSecondaryAction ? sv.SecondaryActionTooltipKey : sv.SecondaryActionDisabledReasonKey) is { } key ? Strings.Get(key) : null;
            ToolTipService.SetToolTip(SecondaryActionHost, tip);
            AutomationProperties.SetHelpText(SecondaryActionButton, tip ?? string.Empty);
            SecondaryActionButton.IsEnabled = sv.CanSecondaryAction;
            SecondaryActionHost.Visibility = Visibility.Visible;
        }
        else
        {
            SecondaryActionHost.Visibility = Visibility.Collapsed;
        }

        LimitCard.Visibility = sv.ShowLimitCard ? Visibility.Visible : Visibility.Collapsed;
        TopUpCard.Visibility = sv.ShowTopUpCard ? Visibility.Visible : Visibility.Collapsed;
        RestoreCard.Visibility = sv.ShowRestoreCard ? Visibility.Visible : Visibility.Collapsed;
        ResetPanel.Visibility = sv.ShowResetPanel ? Visibility.Visible : Visibility.Collapsed;

        UpdateEnabled();
    }

    // The value control appears only when the firmware takes a value; conservation mode is on/off at a fixed level.
    // An unapplied choice is never reset here: the edit model decides when the control is rebuilt or set. A rebuild that
    // fails half-way is asked for again at the next refresh, because only the complete one is reported to the model.
    private void ConfigureCapabilities(ChargeLimitController controller, ChargeLimitState state, ChargeIntent? intent, bool savedStateUsable)
    {
        ChargeLimitCapabilities caps = controller.Capabilities;
        ChargeValueEditView edit = _valueEdit.Refresh(controller, caps, state.Limit, ChargeLimitChoice.SavedValue(intent), savedStateUsable);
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
                        ValueCombo.SelectedItem = ValueCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == edit.DisplayValue);
                    }
                    ValueCombo.Visibility = ValuePanel.Visibility = Visibility.Visible;
                    break;
                default:
                    CapabilityText.Text = Strings.Get("ChargeStatusNotDetected");
                    break;
            }
            if (edit.RebuildChoices) _valueEdit.ChoicesBuilt();
        }
        finally
        {
            _updating = false;
        }
        ShowValueEdit(edit);
    }

    private bool _valueIsActive;

    private void ShowValueEdit(ChargeValueEditView edit)
    {
        _valueIsActive = edit.DisplayValue is int shown && edit.ActiveLimit == shown;
        ChargingPageStateInput input = WithValue(_lastInput);
        ShowTurnOnValue(limitIsOn: edit.ActiveLimit is int active && active < 100);
        if (input != _lastInput)
        {
            // A slider move changes only this: the switch, Apply and their reasons follow at once, without reading the laptop.
            _lastInput = input;
            if (_lastInput.HasController) ApplyStateView(ChargingPageStateModel.Resolve(_lastInput), _lastInput.Busy ? ChargeStatusView.SentenceFor(ChargeStatusKind.Writing) : UnavailableText.Text);
        }
        PendingBadge.Visibility = edit.PendingKey is not null ? Visibility.Visible : Visibility.Collapsed;
        PendingText.Text = edit.PendingKey is { } key ? Strings.Get(key) : string.Empty;
        if (edit.DiscardedKey is { } discardedKey) ShowStatus(InfoBarSeverity.Informational, Strings.Get(discardedKey));
    }

    // The Apply button's own hint from its resources, while the button turns the limit on it has another one.
    private (object? ToolTip, string? HelpText)? _applyHint;

    private ChargingPageStateInput WithValue(ChargingPageStateInput input) =>
        input with { ValueIsActive = _valueIsActive, NeedsChoice = _valueEdit.NeedsChoice, HasValueToApply = _valueEdit.ValueToApply is not null };

    // While the limit is not on, the switch and the button say at which value they turn it on, before the click.
    private void ShowTurnOnValue(bool limitIsOn)
    {
        int? apply = limitIsOn ? null : _valueEdit.ValueToApply;
        ApplyValueButton.Content = apply is int at ? string.Format(Strings.Get("ChargeTurnOnAt"), at) : Strings.Get("ChargeApplyValue/Content");
        // The value belongs to the text just shown: a later refresh that fails half-way changes neither.
        _valueEdit.ShownOnButton();
        _applyHint ??= _ownHints.TryGetValue(ApplyValueButton, out var own) ? own : (null, null);
        if (apply is null) _ownHints[ApplyValueButton] = _applyHint.Value;
        else SetOwnHint(ApplyValueButton, ("ChargeTurnOnAtTip", "ChargeTurnOnAtHelp"));
        LimitSwitch.OffContent = _valueEdit.NeedsChoice ? Strings.Get("ChargeSwitchChooseFirst")
            : _valueEdit.ValueToWrite is int on ? string.Format(Strings.Get("ChargeSwitchTurnsOnAt"), on) : Strings.Get("ChargeLimitSwitch/OffContent");
        _valueEdit.ShownOnSwitch();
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

    // The cause the notice's buttons act on, as it is shown.
    private ChargingNoticeKind _noticeKind;

    // A notice shows once per cause: after the user closes it, a refresh or a wake does not bring it back until the
    // cause changes (another failed re-apply, or another change made outside the app).
    private void ShowNotice(ChargeIntent? intent, int? limit, bool changing)
    {
        ChargingNoticeKind kind = ChargingNoticeModel.KindOf(intent, limit, AppServices.LastReapply?.Status);
        ChargingNoticeView noticeView = _notices.Update(kind, kind switch
        {
            ChargingNoticeKind.None => null,
            ChargingNoticeKind.ChangedElsewhere => AppServices.LastReapply?.Message,
            _ => $"{intent!.UpdatedUtc:O}",
        }, changing);
        _noticeKind = noticeView.IsOpen ? kind : ChargingNoticeKind.None;
        switch (noticeView.IsOpen ? kind : ChargingNoticeKind.None)
        {
            case ChargingNoticeKind.OffNotConfirmed:
                NoticeInfo.Title = Strings.Get("ChargeNoticeOffNotConfirmedTitle");
                NoticeInfo.Message = Strings.Get("ChargeNoticeOffNotConfirmedText");
                NoticePrimaryButton.Content = Strings.Get("ChargeNoticeTurnOffNow");
                NoticeSecondaryButton.Content = Strings.Get("ChargeNoticeKeepLaptop");
                SetOwnHint(NoticePrimaryButton, ChargingNoticeHints.TurnOffNow);
                SetOwnHint(NoticeSecondaryButton, ChargingNoticeHints.Secondary);
                NoticeSecondaryButton.Visibility = Visibility.Visible;
                break;
            case ChargingNoticeKind.WrittenNotKnown:
                NoticeInfo.Title = Strings.Get("ChargeNoticeNotKnownTitle");
                NoticeInfo.Message = Strings.Get("ChargeNoticeNotKnownText");
                NoticePrimaryButton.Content = Strings.Get("ChargeNoticeTurnOnAgain");
                SetOwnHint(NoticePrimaryButton, ChargingNoticeHints.TurnOnAgain);
                NoticeSecondaryButton.Visibility = Visibility.Collapsed;
                break;
            case ChargingNoticeKind.NeedsReapply:
            case ChargingNoticeKind.ReapplyFailed:
                NoticeInfo.Title = Strings.Get("ChargeNoticeReapplyTitle");
                NoticeInfo.Message = Strings.Get(kind == ChargingNoticeKind.ReapplyFailed ? "ChargeNoticeReapplyFailedText" : "ChargeNoticeReapplyText");
                NoticePrimaryButton.Content = Strings.Get("ChargeNoticePutBack");
                SetOwnHint(NoticePrimaryButton, ChargingNoticeHints.Primary(reapply: true));
                NoticeSecondaryButton.Visibility = Visibility.Collapsed;
                break;
            case ChargingNoticeKind.ChangedElsewhere:
                NoticeInfo.Title = Strings.Get("ChargeNoticeChangedTitle");
                NoticeInfo.Message = AppServices.LastReapply?.Message ?? string.Empty;
                NoticePrimaryButton.Content = Strings.Get("ChargeNoticeUseApp");
                NoticeSecondaryButton.Content = Strings.Get("ChargeNoticeKeepLaptop");
                SetOwnHint(NoticePrimaryButton, ChargingNoticeHints.Primary(reapply: false));
                SetOwnHint(NoticeSecondaryButton, ChargingNoticeHints.Secondary);
                NoticeSecondaryButton.Visibility = Visibility.Visible;
                break;
        }
        NoticeInfo.IsOpen = noticeView.IsOpen;
    }

    private void OnNoticeClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton) _notices.Dismissed();
    }

    // The value the switch named. Never read back from the control: after a rebuild that failed it is empty or has an old range.
    private int? CurrentValue() => _valueEdit.SwitchValue;

    private async Task Guarded(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { ShowError(ex); }
    }

    private async void OnLimitToggled(object sender, RoutedEventArgs e) => await Guarded(async () =>
    {
        if (_updating || _change.IsChanging) return;
        bool on = LimitSwitch.IsOn;
        int? value = CurrentValue();
        bool chosen = _valueEdit.SwitchValueIsOwnChoice;
        await RunAsync(
            (c, n) => c.SetLimitAsync(on, value, change: n, chosen: chosen),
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
        // Exactly the value the button names while the limit is off.
        int? value = _valueEdit.ButtonValue;
        // The nearest value to the user's own limit, or one another tool set, is written but never becomes their own limit.
        bool chosen = _valueEdit.ButtonValueIsOwnChoice;
        await RunAsync((c, n) => c.SetLimitAsync(true, value, change: n, chosen: chosen), writesValue: true);
    });

    private async void OnRestore(object sender, RoutedEventArgs e) => await Guarded(async () =>
    {
        if (_change.IsChanging) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Strings.Get("ChargeRestoreConfirmTitle"),
            Content = new TextBlock { Text = Strings.Get("ChargeRestoreConfirmText"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            PrimaryButtonText = Strings.Get("ChargeRestoreConfirmYes"),
            CloseButtonText = Strings.Get("DialogCancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunAsync((c, n) => c.RestoreDefaultsAsync(change: n));
    });

    private async void OnTopUp(object sender, RoutedEventArgs e) =>
        await Guarded(() => RunAsync((c, n) => c.StartTopUpAsync(TopUpPolicy.MaxDuration, change: n)));

    private async void OnStopTopUp(object sender, RoutedEventArgs e) =>
        await Guarded(() => RunAsync((c, n) => c.EndTopUpAsync(change: n)));

    private async void OnResetState(object sender, RoutedEventArgs e) =>
        await Guarded(() => RunAsync((c, n) => Task.FromResult(c.ResetAppState(n))));

    private async void OnPrimaryAction(object sender, RoutedEventArgs e) => await Guarded(async () =>
    {
        switch (_stateView.PrimaryAction)
        {
            case ChargingPrimaryAction.CheckAgain when _stateView.State == ChargingPageState.NotAnswered:
                // Shows the state as it is now first (the reads may hang too), then reads the laptop again on every
                // surface; never a second write while the first one has not answered.
                ShowBusyState();
                AppServices.NotifyChargeChanged();
                break;
            case ChargingPrimaryAction.CheckAgain:
                await AppServices.CheckDeviceAsync();
                break;
            case ChargingPrimaryAction.OpenSettings:
                App.Instance?.OpenPage("Settings");
                break;
            case ChargingPrimaryAction.OpenPowerPlanManager:
                PowerPlanManagerLaunch ppm = await Task.Run(AppServices.ResolvePowerPlanManager);
                bool launched = ppm.ProtocolUri is { } protocol && await Windows.System.Launcher.LaunchUriAsync(new Uri(protocol));
                if (launched) break;
                if (ppm.AppsFolderTarget is not { } target) ShowStatus(InfoBarSeverity.Warning, PageErrors.WithoutDetail("PpmOpenFailed"));
                else
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + target) { UseShellExecute = true });
                break;
            case ChargingPrimaryAction.ResetAppState:
                await RunAsync((c, n) => Task.FromResult(c.ResetAppState(n)));
                break;
            case ChargingPrimaryAction.TurnOffLimit:
                // Only on this click: sets 100 %, never captures new originals and never writes a locked or newer file.
                await RunAsync((c, n) => c.TurnOffWithoutOriginalsAsync(change: n));
                break;
            case ChargingPrimaryAction.ReadSavedStateAgain:
                // Every page, the flyout and the tray read the files again. While the start could not finish because of the
                // locked file, a new device check does that and lets it finish.
                if (AppServices.StartReapplied) AppServices.NotifyChargeChanged();
                else await AppServices.CheckDeviceAsync();
                break;
            case ChargingPrimaryAction.ReadLimitAgain:
                // Every surface reads the laptop again. Nothing is written.
                AppServices.NotifyChargeChanged();
                break;
            case ChargingPrimaryAction.ShowMakerSteps:
                await MakerStepsDialog.ShowAsync(XamlRoot);
                break;
            case ChargingPrimaryAction.UpdateApp:
                if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-windows-store://downloadsandupdates")))
                    ShowStatus(InfoBarSeverity.Warning, PageErrors.WithoutDetail("SettingsAboutFailed"));
                break;
        }
    });

    // "Check again" next to the maker's steps: a device check. It reads; the start's own re-apply, while still open, may follow it.
    private async void OnSecondaryAction(object sender, RoutedEventArgs e) => await Guarded(async () =>
    {
        if (_stateView is { SecondaryAction: ChargingPrimaryAction.CheckAgain, CanSecondaryAction: true })
            await AppServices.CheckDeviceAsync();
    });

    /// <summary>For the item count of the contrast check: the page really shows its one sentence and a button that works.</summary>
    internal bool ShowsOneSentenceAndButtonForCheck => ChargingPageStateModel.IsOneSentence(_stateView)
        && UnavailableText is { Visibility: Visibility.Visible, Text.Length: > 0 }
        && PrimaryActionButton is { Visibility: Visibility.Visible, IsEnabled: true };

    private async void OnNoticePrimary(object sender, RoutedEventArgs e) => await Guarded(async () =>
    {
        switch (ChargingNoticeModel.ClickFor(_noticeKind))
        {
            case ChargingNoticeClick.Nothing: return;
            case ChargingNoticeClick.TurnOff:
                await RunAsync((c, n) => c.SetLimitAsync(false, change: n));
                return;
        }
        int? fallback = CurrentValue();
        await RunAsync((c, n) =>
        {
            ChargeIntent? saved = c.LoadIntent();
            int? value = saved is { LimitOn: true } intent ? intent.Limit : fallback;
            // A value the app or the laptop already had: it never replaces the user's own limit.
            return c.SetLimitAsync(true, value, change: n, chosen: false);
        });
    });

    private async void OnNoticeSecondary(object sender, RoutedEventArgs e) =>
        await Guarded(() => RunAsync((c, n) => Task.FromResult(c.KeepFirmwareValue(n))));

    /// <summary>
    /// One change at a time (order in <see cref="ChargeChangeSequence"/>): busy feedback appears before the work starts
    /// and ends on success, failure or an exception; a write that holds the lock past the timeout is shown as not answered.
    /// The change is numbered on the click, so the controller never writes it after a newer one. The outcome comes from
    /// the controller, which reads the laptop back after every write; the page then reads the laptop again and shows what
    /// it reports, never what was asked for.
    /// </summary>
    private async Task RunAsync(Func<ChargeLimitController, long, Task<ChargeActionResult>> action, Action? rollback = null, bool writesValue = false)
    {
        if (AppServices.Charge is not { } controller) return;
        await _sequence.RunAsync(() =>
        {
            StatusInfo.IsOpen = false;
            _refreshErrorOpen = false;
            long number = controller.IssueChange();
            return Task.Run(() => action(controller, number));
        }, new ChangeHost(this, rollback, writesValue));
    }

    /// <summary>The page's part of one change; <see cref="Completed"/> runs only while that change is still the newest.</summary>
    private sealed class ChangeHost(ChargingPage page, Action? rollback, bool writesValue) : IChargeChangeHost
    {
        public void Present() => page.ShowBusyState();

        public void Completed(ChargeActionResult? result)
        {
            if (result is not { Succeeded: true }) rollback?.Invoke();
            if (result is not null)
            {
                page._lastAction = result.Status;
                if (result.Succeeded) AppServices.ClearReapplyNotice();
            }
            if (writesValue)
            {
                if (result is { Succeeded: true }) page._valueEdit.ApplySucceeded();
                else page._valueEdit.ApplyFailed();
            }
        }

        // Reads the laptop back: this page (subscribed while loaded), the flyout, the Overview page and the tray.
        public void NotifyChanged() => AppServices.NotifyChargeChanged();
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
            case ChargeActionStatus.Superseded:
                ShowStatus(InfoBarSeverity.Informational, Strings.Get("ChargeResultSuperseded"));
                break;
            case ChargeActionStatus.ClickExpired:
                ShowStatus(InfoBarSeverity.Informational, string.Format(Strings.Get("ChargeResultClickExpired"), ChargeWriteLock.ClickValidFor.TotalSeconds));
                break;
            case ChargeActionStatus.HelperExpired:
                ShowStatus(InfoBarSeverity.Informational, Strings.Get("ChargeResultHelperExpired"));
                break;
            case ChargeActionStatus.ValueNotKnown:
                ShowStatus(InfoBarSeverity.Informational, Strings.Get("ChargeResultValueNotKnown"));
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
        _refreshErrorOpen = false;
        StatusInfo.Severity = severity;
        StatusInfo.Message = message;
        StatusInfo.IsOpen = true;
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
            // From now on the host shows the tooltip, also while the control is off.
            ToolTipService.SetToolTip(control, null);
            Controls.HostedButton.FollowVisibility(control);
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
        ToolTipService.SetToolTip(control.Parent as Border ?? (DependencyObject)control, hint.ToolTip);
        AutomationProperties.SetHelpText(control, hint.HelpText);
    }

    private void UpdateEnabled()
    {
        ChargingPageStateView sv = _stateView;
        SetControlState(LimitSwitch, sv.CanToggleLimit, sv.ToggleDisabledReasonKey ?? sv.ControlsDisabledReasonKey);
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
