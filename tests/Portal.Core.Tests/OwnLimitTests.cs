using System.Text.Json.Nodes;
using Portal.Core.Battery;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The user's own limit: only a value the user chose in this app. Turning the limit off keeps it, "on" uses it (or the
/// nearest value this laptop offers, named before the click), and without one the user chooses; 80 is only a suggestion.
/// </summary>
public sealed class OwnLimitTests : IDisposable
{
    private static readonly ChargeLimitCapabilities Range = new() { Kind = ChargeLimitKind.ContinuousRange, MinLimit = 50, MaxLimit = 100 };
    private static readonly ChargeLimitCapabilities Fixed = new() { Kind = ChargeLimitKind.FixedValues, FixedValues = new[] { 60, 80, 100 } };

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-own-test-" + Guid.NewGuid().ToString("N"));
    private readonly TestBackend _laptop = new(Range) { Limit = 100 };

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private ChargeLimitController Controller(TestBackend? backend = null) =>
        new(backend ?? _laptop, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), null, new ChargeWriteLock());

    private static Task<ChargeActionResult> Tray(ChargeLimitController c, bool on) => ChargeClicks.TraySwitch(c, c.IssueChange(), on);

    private async Task<ChargeLimitController> Chose(int limit)
    {
        ChargeLimitController c = Controller();
        Assert.True((await c.SetLimitAsync(true, limit)).Succeeded);
        return c;
    }

    [Theory]
    [InlineData("tray")]
    [InlineData("page")]
    [InlineData("restore")]
    [InlineData("no originals")]
    public async Task Turning_off_keeps_the_users_own_limit_and_on_uses_it(string off)
    {
        ChargeLimitController c = await Chose(75);
        if (off == "no originals") File.WriteAllText(Path.Combine(_folder, OriginalStateStore.FileName), "{ damaged");
        ChargeActionResult result = off switch
        {
            "tray" => await Tray(c, on: false),
            "page" => await c.SetLimitAsync(false, 75, change: c.IssueChange()),
            "restore" => await c.RestoreDefaultsAsync(change: c.IssueChange()),
            _ => await c.TurnOffWithoutOriginalsAsync(change: c.IssueChange()),
        };
        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(100, _laptop.Limit);
        if (off == "no originals") Assert.Equal(ChargeActionStatus.StateReset, c.ResetAppState(c.IssueChange()).Status);

        // Also after a restart of the app, and also several times.
        for (int i = 0; i < 2; i++)
        {
            c = Controller();
            Assert.True((await Tray(c, on: true)).Succeeded);
            Assert.Equal(75, _laptop.Limit);
            Assert.True((await Tray(c, on: false)).Succeeded);
        }
    }

    [Fact]
    public async Task The_nearest_value_is_used_when_this_laptop_does_not_offer_the_own_one_which_stays_saved()
    {
        await Tray(await Chose(75), on: false);
        var other = new TestBackend(Fixed) { Limit = 100 };
        ChargeLimitController c = Controller(other);
        Assert.True((await Tray(c, on: true)).Succeeded);
        Assert.Equal(80, other.Limit);
        await Tray(c, on: false);
        // Offered again: the user's own value, not the nearest one from before.
        Assert.True((await Tray(Controller(), on: true)).Succeeded);
        Assert.Equal(75, _laptop.Limit);
    }

    /// <summary>A limit another tool set, or one from a file that does not say who chose it, is never the user's own.</summary>
    [Fact]
    public async Task Only_a_value_chosen_in_this_app_counts()
    {
        _laptop.Limit = 60;
        ChargeLimitController c = Controller();
        Assert.True((await Tray(c, on: false)).Succeeded);
        _laptop.Applied.Clear();
        Assert.Equal(ChargeActionStatus.ValueNotKnown, (await Tray(c, on: true)).Status);
        Assert.Empty(_laptop.Applied);

        // "Keep the laptop's setting" takes over a value somebody else set: used while it is on, never the user's own.
        _laptop.Limit = 65;
        Assert.True(c.KeepFirmwareValue(c.IssueChange()).Succeeded);
        Assert.Equal(65, c.LoadIntent()!.Limit);
        Assert.Null(c.LoadIntent()!.OwnLimit);
        await Tray(c, on: false);
        _laptop.Applied.Clear();
        Assert.Equal(ChargeActionStatus.ValueNotKnown, (await Tray(c, on: true)).Status);
        Assert.Empty(_laptop.Applied);
    }

    /// <summary>Red before the fix: "Keep the laptop's setting" replaced the user's 75 with the other tool's 60.</summary>
    [Fact]
    public async Task Keeping_the_laptops_value_never_replaces_the_own_limit()
    {
        ChargeLimitController c = await Chose(75);
        _laptop.Limit = 60;
        Assert.True(c.KeepFirmwareValue(c.IssueChange()).Succeeded);
        Assert.Equal((60, 75), (c.LoadIntent()!.Limit, c.LoadIntent()!.OwnLimit));
        await Tray(c, on: false);
        Assert.True((await Tray(c, on: true)).Succeeded);
        Assert.Equal(75, _laptop.Limit);
    }

    /// <summary>Red before the fix: a named value this laptop does not offer was turned into the nearest one and written.</summary>
    [Fact]
    public async Task A_named_value_the_laptop_does_not_offer_is_not_written()
    {
        var other = new TestBackend(Fixed) { Limit = 100 };
        ChargeLimitController c = Controller(other);
        Assert.Equal(ChargeActionStatus.ValueNotKnown, (await c.TurnOnAtShownAsync(75, c.IssueChange())).Status);
        Assert.Empty(other.Applied);
        Assert.True((await c.TurnOnAtShownAsync(80, c.IssueChange())).Succeeded);
        Assert.Equal(80, other.Limit);
    }

    /// <summary>An older version keeps the unknown field while it saves another limit, so its save ends the own value.</summary>
    [Fact]
    public async Task After_an_older_version_saved_the_file_the_own_limit_no_longer_counts()
    {
        await Tray(await Chose(75), on: false);
        string path = Path.Combine(_folder, ChargeIntentStore.FileName);
        JsonNode file = JsonNode.Parse(File.ReadAllText(path))!;
        file["UpdatedUtc"] = DateTimeOffset.UtcNow.AddMinutes(5);
        File.WriteAllText(path, file.ToJsonString());
        _laptop.Applied.Clear();
        Assert.Equal(ChargeActionStatus.ValueNotKnown, (await Tray(Controller(), on: true)).Status);
        Assert.Empty(_laptop.Applied);
    }

    [Fact]
    public async Task A_top_up_and_a_click_that_changed_nothing_keep_the_own_limit()
    {
        ChargeLimitController c = await Chose(75);
        Assert.True((await c.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        Assert.True((await Tray(c, on: false)).Succeeded);
        long old = c.IssueChange();
        c.IssueChange();
        Assert.Equal(ChargeActionStatus.Superseded, (await c.SetLimitAsync(true, 60, change: old)).Status);
        Assert.True((await Tray(c, on: true)).Succeeded);
        Assert.Equal(75, _laptop.Limit);
    }

    // ---- the text before the click ----

    private static readonly ChargeLimitCapabilities OnOff = new() { Kind = ChargeLimitKind.OnOffConservation, ConservationPercent = 60 };
    private static readonly ChargeLimitState LaptopOff = new() { Limit = 100 };
    private static readonly BatterySnapshot Battery = new() { Present = true, Percent = 80, HealthPercent = 94 };
    private static readonly DeviceSupport Supported = new() { State = DeviceSupportState.Supported, Device = new DeviceIdentity("Dell", "X", "X", "X") };

    [Fact]
    public async Task What_is_named_is_the_own_value_or_the_nearest_or_that_a_choice_is_needed()
    {
        Assert.Equal(new ChargeTurnOn(null, true), ChargeLimitChoice.TurnOn(Range, LaptopOff, null));
        Assert.Equal(new ChargeTurnOn(null, true), ChargeLimitChoice.TurnOn(Range, new ChargeLimitState(), null));
        Assert.Equal(new ChargeTurnOn(60, false), ChargeLimitChoice.TurnOn(OnOff, LaptopOff, null));
        ChargeLimitController c = await Chose(75);
        await Tray(c, on: false);
        Assert.Equal(new ChargeTurnOn(75, false), ChargeLimitChoice.TurnOn(Range, LaptopOff, c.LoadIntent()));
        Assert.Equal(new ChargeTurnOn(80, false), ChargeLimitChoice.TurnOn(Fixed, LaptopOff, c.LoadIntent()));
        foreach (int damaged in new[] { 0, -5, 100, 500 })
            Assert.Null(ChargeLimitChoice.SavedValue(c.LoadIntent()! with { OwnLimit = damaged }));
    }

    /// <summary>A click writes the value its text named, also when the saved one changed since, and does not become the own one.</summary>
    [Fact]
    public async Task The_tray_writes_exactly_the_value_it_named()
    {
        ChargeLimitController c = await Chose(75);
        await Tray(c, on: false);
        Assert.True((await ChargeClicks.TraySwitch(c, c.IssueChange(), on: true, turnsOnAt: 80)).Succeeded);
        Assert.Equal(80, _laptop.Limit);
        Assert.True((await ChargeClicks.TrayMenu(c, c.IssueChange(), sawOn: true, turnsOnAt: 80)).Succeeded);
        Assert.Equal(100, _laptop.Limit);
        Assert.Equal(75, ChargeLimitChoice.SavedValue(c.LoadIntent()));
        Assert.True((await ChargeClicks.TrayMenu(c, c.IssueChange(), sawOn: false, turnsOnAt: 75)).Succeeded);
        Assert.Equal(75, _laptop.Limit);
    }

    private static TrayFlyoutStateModel Flyout(int? limit, ChargeTurnOn turnOn, bool gate = true, bool busy = false) =>
        TrayFlyoutStateModel.Build(Battery, Supported, true, limit, gate, false, false, false, isBusy: busy, turnOn: turnOn);

    [Fact]
    public void The_flyout_names_the_value_or_offers_to_choose_one()
    {
        TrayFlyoutStateModel off = Flyout(100, new(75, false));
        Assert.Equal(TrayFlyoutState.LimitOff, off.State);
        Assert.Equal(75, off.TurnsOnAt);
        Assert.True(off.CanToggleLimit && off.ShowLimitSwitch);
        Assert.False(off.ShowChooseLimit);

        TrayFlyoutStateModel choose = Flyout(100, new(null, true));
        Assert.Equal(TrayFlyoutState.LimitNotChosen, choose.State);
        Assert.Equal("TrayFlyoutStatusNotChosen", choose.StatusKey);
        Assert.Equal("TrayChooseLimit", choose.PrimaryActionLabelKey);
        Assert.True(choose.ShowChooseLimit);
        Assert.False(choose.CanToggleLimit || choose.ShowLimitSwitch || choose.ShowReadAgain);
        Assert.Equal("TrayFlyoutDisabledChooseLimit", choose.LimitDisabledReasonKey);

        // Another cause keeps its own state and reason; a limit that is on or not known names nothing.
        TrayFlyoutStateModel gated = Flyout(100, new(null, true), gate: false);
        Assert.Equal((TrayFlyoutState.WriteGated, false), (gated.State, gated.ShowChooseLimit));
        Assert.Equal("TrayFlyoutDisabledWriteGated", gated.LimitDisabledReasonKey);
        Assert.False(Flyout(100, new(null, true), busy: true).ShowLimitSwitch);
        Assert.Null(Flyout(75, new(75, false)).TurnsOnAt);
        Assert.Equal(TrayFlyoutState.LimitUnreadable, Flyout(null, new(null, true)).State);
    }

    [Fact]
    public void The_menu_item_names_the_value_or_opens_the_charging_page()
    {
        ChargeLimitController c = Controller();
        var item = new TrayLimitItemState();
        Assert.Equal((TrayLimitItemKind.Off, (int?)null), (item.Kind, item.TurnsOnAt));
        item.Capabilities(hasController: true, limitAvailable: true);
        item.StatusRead(c.BeginRead(), true, 100, new(null, true));
        Assert.Equal((TrayLimitItemKind.Choose, (int?)null), (item.Kind, item.TurnsOnAt));
        item.StatusRead(c.BeginRead(), true, 100, new(75, false));
        Assert.Equal((TrayLimitItemKind.Off, (int?)75), (item.Kind, item.TurnsOnAt));
        item.StatusRead(c.BeginRead(), true, 75, new(75, false));
        Assert.Equal((TrayLimitItemKind.On, (int?)null), (item.Kind, item.TurnsOnAt));
        item.StatusRead(c.BeginRead(), true, 100, new(null, true));
        item.Capabilities(hasController: false, limitAvailable: false);
        Assert.Equal(TrayLimitItemKind.Off, item.Kind);
        Assert.False(item.IsEnabled);
    }

    [Fact]
    public void The_pages_button_can_choose_the_suggestion_only_when_it_shows_it_for_a_limit_that_is_off()
    {
        var model = new ChargeValueEditModel();
        object controller = new();
        model.Refresh(controller, Range, 100, null);
        Assert.True(model.NeedsChoice);
        Assert.Null(model.ValueToApply);                // the control does not show it yet
        model.ChoicesBuilt();
        Assert.Equal(80, model.ValueToApply);
        Assert.Null(model.ValueToWrite);                // the switch still has nothing to turn on at
        model.Refresh(controller, Range, null, null);
        Assert.Null(model.ValueToApply);                // not read: a limit may be on
        model.UserChose(70);
        Assert.False(model.NeedsChoice);
        Assert.Equal((70, 70), (model.ValueToApply, model.ValueToWrite));
        model.Refresh(controller, OnOff, 100, null);
        Assert.False(model.NeedsChoice);
        Assert.Null(model.ValueToApply);
    }

    [Theory]
    [InlineData(false, true, true, false, true)]
    [InlineData(false, true, false, false, false)]
    [InlineData(false, false, true, true, true)]
    [InlineData(true, false, true, true, true)]
    public void The_page_offers_the_switch_and_the_button_only_with_a_value(bool on, bool needsChoice, bool hasValue, bool canToggle, bool canApply)
    {
        ChargingPageStateView view = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            SupportChecked = true, Support = DeviceSupportState.Supported, HasController = true, LimitIsOn = on, LimitReportedOff = !on,
            NeedsChoice = needsChoice, HasValueToApply = hasValue,
        });
        Assert.Equal((canToggle, canApply), (view.CanToggleLimit, view.CanApplyValue));
        Assert.Equal(canToggle ? null : "ChargeDisabledChooseFirst", view.ToggleDisabledReasonKey);
        Assert.Equal(canApply ? null : "ChargeDisabledChooseFirst", view.ApplyDisabledReasonKey);
        Assert.True(view.CanEditValue);
    }

    /// <summary>The page's order at a refresh: the model first, then the control (which may throw), then the texts with their values.</summary>
    private static void PageRefresh(ChargeValueEditModel model, object controller, ChargeLimitCapabilities caps, int? laptop, int? saved, bool rebuildThrows)
    {
        try
        {
            model.Refresh(controller, caps, laptop, saved);
            if (rebuildThrows) throw new System.Runtime.InteropServices.COMException("the list could not be filled");
            model.ChoicesBuilt();
            model.ShownOnButton();
            model.ShownOnSwitch();
        }
        catch (System.Runtime.InteropServices.COMException) { }
    }

    /// <summary>
    /// Red before the fix: the model had the new value as soon as the refresh began, so when the rebuild threw, the button
    /// still said "Turn on at 75%" and its click wrote another value.
    /// </summary>
    [Fact]
    public void After_a_rebuild_that_throws_a_click_writes_the_value_still_shown_or_nothing()
    {
        var model = new ChargeValueEditModel();
        object first = new(), second = new();
        PageRefresh(model, first, Range, 100, 75, rebuildThrows: false);
        Assert.Equal((75, 75), (model.ButtonValue, model.SwitchValue));

        PageRefresh(model, second, Range, 100, 60, rebuildThrows: true);
        Assert.Equal((60, 60), (model.ValueToApply, model.ValueToWrite));
        Assert.Equal((75, 75), (model.ButtonValue, model.SwitchValue));

        // The laptop does not offer the shown value any more: nothing is written, never the nearest one.
        PageRefresh(model, second, Fixed, 100, 60, rebuildThrows: true);
        Assert.Equal(((int?)null, (int?)null), (model.ButtonValue, model.SwitchValue));

        PageRefresh(model, second, Fixed, 100, 60, rebuildThrows: false);
        Assert.Equal((60, 60), (model.ButtonValue, model.SwitchValue));
        // The suggestion is only on the button.
        PageRefresh(model, second, Fixed, 100, null, rebuildThrows: false);
        Assert.Equal((80, (int?)null), (model.ButtonValue, model.SwitchValue));
    }

    /// <summary>
    /// Red before the fix: the page's switch made whatever it named the user's own limit, also the nearest value a laptop
    /// offers or one taken over from another tool. Only a value the user set there counts.
    /// </summary>
    [Fact]
    public async Task The_page_switch_replaces_the_own_limit_only_with_a_value_the_user_set()
    {
        ChargeLimitController own = await Chose(75);
        await Tray(own, on: false);
        var other = new TestBackend(Fixed) { Limit = 100 };
        ChargeLimitController c = Controller(other);
        var model = new ChargeValueEditModel();
        PageRefresh(model, c, Fixed, 100, ChargeLimitChoice.SavedValue(c.LoadIntent()), rebuildThrows: false);
        Assert.Equal((80, false), (model.SwitchValue, model.SwitchValueIsOwnChoice));
        Assert.True((await c.SetLimitAsync(true, model.SwitchValue, change: c.IssueChange(), chosen: model.SwitchValueIsOwnChoice)).Succeeded);
        Assert.Equal((80, 75), (c.LoadIntent()!.Limit, c.LoadIntent()!.OwnLimit));

        model.UserChose(60);
        model.ShownOnButton();
        model.ShownOnSwitch();
        Assert.Equal((60, true), (model.SwitchValue, model.SwitchValueIsOwnChoice));
        Assert.True((await c.SetLimitAsync(true, model.SwitchValue, change: c.IssueChange(), chosen: model.SwitchValueIsOwnChoice)).Succeeded);
        Assert.Equal((60, 60), (c.LoadIntent()!.Limit, c.LoadIntent()!.OwnLimit));
    }

    [Fact]
    public async Task Turning_on_without_a_named_value_writes_nothing_on_a_laptop_that_takes_one()
    {
        ChargeLimitController c = Controller();
        Assert.Equal(ChargeActionStatus.ValueNotKnown, (await c.TurnOnAtShownAsync(null, c.IssueChange())).Status);
        Assert.Empty(_laptop.Applied);
    }

    /// <summary>An own limit left by an earlier save (an older version saved the file since) is not offered, also when the file was not loaded by the controller.</summary>
    [Fact]
    public void An_own_limit_of_an_earlier_save_is_not_offered()
    {
        var saved = new ChargeIntent { Managed = true, LimitOn = false, Limit = 100, OwnLimit = 75, UpdatedUtc = DateTimeOffset.UnixEpoch, MarkedUtc = DateTimeOffset.UnixEpoch };
        Assert.Equal(75, ChargeLimitChoice.SavedValue(saved));
        Assert.Null(ChargeLimitChoice.SavedValue(saved with { UpdatedUtc = DateTimeOffset.UnixEpoch.AddMinutes(1) }));
    }

    [Fact]
    public void The_surfaces_write_what_they_name()
    {
        string App(params string[] parts) => File.ReadAllText(Path.Combine([ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", .. parts]));
        string page = App("Pages", "ChargingPage.xaml.cs"), panel = App("TrayFlyoutPanel.xaml.cs"), app = App("App.xaml.cs"), texts = App("Strings", "en-US", "Resources.resw");
        Assert.Contains("int? value = _valueEdit.ButtonValue;", page, StringComparison.Ordinal);
        // Each value is taken with its text, right after it was set.
        string names = AccentThemeResourcesTests.Method(page, "private void ShowTurnOnValue(");
        int button = names.IndexOf("ApplyValueButton.Content =", StringComparison.Ordinal), buttonTaken = names.IndexOf("_valueEdit.ShownOnButton();", StringComparison.Ordinal);
        int switchText = names.IndexOf("LimitSwitch.OffContent =", StringComparison.Ordinal), switchTaken = names.IndexOf("_valueEdit.ShownOnSwitch();", StringComparison.Ordinal);
        Assert.True(0 < button && button < buttonTaken && buttonTaken < switchText && switchText < switchTaken);
        Assert.Equal(1, page.Split("ShownOnButton()").Length - 1);
        Assert.Equal(1, page.Split("ShownOnSwitch()").Length - 1);
        Assert.Contains("int? apply = limitIsOn ? null : _valueEdit.ValueToApply;", page, StringComparison.Ordinal);
        Assert.Contains("ChargeLimitChoice.SavedValue(intent)", page, StringComparison.Ordinal);
        Assert.Contains("ChargeClicks.TraySwitch(controller, number, on, turnsOnAt)", panel, StringComparison.Ordinal);
        Assert.Contains("_chooseLimitButton.Click += (_, _) => ChooseLimitRequested?.Invoke();", panel, StringComparison.Ordinal);
        Assert.Contains("OnLimitItemClicked(sawOn, turnsOnAt)", app, StringComparison.Ordinal);
        foreach (string key in new[] { "ChargeDisabledChooseFirst", "ChargeTurnOnAt", "ChargeTurnOnAtTip", "ChargeTurnOnAtHelp", "ChargeSwitchTurnsOnAt",
                     "ChargeSwitchChooseFirst", "TrayChooseLimit", "TrayChooseLimitTip", "TrayFlyoutStatusNotChosen", "TrayFlyoutDisabledChooseLimit",
                     "TrayMenuChooseLimit", "TrayMenuLimitTurnsOnAt", "FlyoutLimitOffTurnsOnAt" })
            Assert.Contains($"<data name=\"{key}\"", texts, StringComparison.Ordinal);
    }
}