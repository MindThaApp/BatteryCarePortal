using System.Text.RegularExpressions;
using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Laptops whose limit this version could change only through the administrator helper, which cannot do it yet: nothing
/// is offered, nothing is asked for, nothing reaches the helper. And no laptop is written to on a failed read.
/// </summary>
public sealed class HelperOnlyLaptopTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-helper-only-" + Guid.NewGuid().ToString("N"));
    private readonly RecordingExecutor _helper = new();

    public void Dispose() { try { Directory.Delete(_folder, recursive: true); } catch { } }

    private static readonly WriteGateContext BetaOn = new() { BetaOptIn = () => true };

    private static FakeWmiReader Wmi(string manufacturer, string model = "Test 14", string family = "")
    {
        var wmi = new FakeWmiReader();
        wmi.Add("Win32_ComputerSystem", new() { ["Manufacturer"] = manufacturer, ["Model"] = model, ["SystemFamily"] = family });
        return wmi;
    }

    private static FakeWmiReader DellWmi()
    {
        FakeWmiReader dell = Wmi("Dell Inc.");
        dell.Add("AttributeName='PrimaryBattChargeCfg'", new() { ["CurrentValue"] = new[] { "Standard" }, ["PossibleValue"] = new[] { "Standard", "Express", "Custom" } });
        dell.Add("AttributeName='CustomChargeStart'", new() { ["CurrentValue"] = 50u, ["LowerBound"] = 50u, ["UpperBound"] = 95u });
        dell.Add("AttributeName='CustomChargeStop'", new() { ["CurrentValue"] = 100u, ["LowerBound"] = 55u, ["UpperBound"] = 100u });
        return dell;
    }

    private static FakeWmiReader HpWmi()
    {
        FakeWmiReader hp = Wmi("HP");
        hp.Add("Name='Battery Care Function'", new() { ["CurrentValue"] = "100% (off)", ["PossibleValues"] = new[] { "80%", "100% (off)" } });
        return hp;
    }

    private static FakeWmiReader LenovoWmi() => Wmi("LENOVO", family: "IdeaPad 5");

    private ChargeLimitBackendBase Backend(string maker, FakeEnergyDriver? driver = null) => maker switch
    {
        "dell" => new DellChargeLimitBackend(DellWmi(), _helper) { GateContext = BetaOn },
        "hp" => new HpChargeLimitBackend(HpWmi(), _helper) { GateContext = BetaOn },
        _ => new LenovoConservationBackend(LenovoWmi(), _helper, driver ?? new FakeEnergyDriver()) { GateContext = BetaOn },
    };

    private ChargeLimitController Controller(IChargeLimitBackend backend)
    {
        Directory.CreateDirectory(_folder);
        return new(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), null, new ChargeWriteLock(TimeProvider.System));
    }

    /// <summary>Red before the fix: with beta testing on the app offered a switch whose click asked for an administrator approval that could not help.</summary>
    [Theory]
    [InlineData("dell", 80)]
    [InlineData("hp", 80)]
    public async Task A_laptop_only_the_helper_could_change_is_never_offered_and_never_reaches_the_helper(string maker, int limit)
    {
        ChargeLimitBackendBase backend = Backend(maker);
        Assert.False(backend.Detect());
        ChargeLimitController controller = Controller(backend);
        foreach (ChargeActionResult result in new[]
        {
            await controller.SetLimitAsync(true, limit),
            await controller.SetLimitAsync(false),
            await controller.TurnOffWithoutOriginalsAsync(),
            await controller.RestoreDefaultsAsync(),
        })
        {
            Assert.False(result.Succeeded);
            Assert.True(result.NotAttempted);
        }
        Assert.Empty(_helper.Plans);
        Assert.Null(controller.LoadIntent());
        Assert.False(controller.HasSavedOriginals);
    }

    /// <summary>Red before the fix: a direct write the driver refused went to the helper.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Lenovo_never_falls_back_to_the_helper(bool on)
    {
        var driver = new FakeEnergyDriver { FailWritesWith = DeviceIoResult.ErrorAccessDenied, ModeWord = on ? 0 : 1u << LenovoConservationBackend.ConservationBit };
        ChargeLimitBackendBase backend = Backend("lenovo", driver);
        Assert.True(backend.Detect());
        ChargeLimitController controller = Controller(backend);
        ChargeActionResult result = await controller.SetLimitAsync(on);
        Assert.Equal(ChargeActionStatus.Refused, result.Status);
        Assert.True(result.NotAttempted);
        Assert.Empty(_helper.Plans);
        Assert.False(controller.LoadIntent() is { Managed: true });
        // Known from now on: the next click does not even ask the driver.
        Assert.False(controller.EvaluateGate().Allowed);
        int sent = driver.Sent.Count(c => c != LenovoConservationBackend.QueryCode);
        Assert.Equal(ChargeActionStatus.Refused, (await controller.SetLimitAsync(on)).Status);
        Assert.Equal(sent, driver.Sent.Count(c => c != LenovoConservationBackend.QueryCode));
    }

    /// <summary>Red before the fix: a laptop that refused even the read was written to through the helper.</summary>
    [Fact]
    public async Task Lenovo_that_refuses_the_read_is_not_written_to()
    {
        var driver = new FakeEnergyDriver { FailAllWith = DeviceIoResult.ErrorAccessDenied };
        ChargeLimitBackendBase backend = Backend("lenovo", driver);
        // Refused reads can pass, so the laptop is still one the app can change: it is only not readable now.
        Assert.True(backend.Detect());
        ChargeActionResult result = await Controller(backend).SetLimitAsync(true);
        Assert.True(result.NotAttempted);
        Assert.Empty(_helper.Plans);
        Assert.All(driver.Sent, code => Assert.Equal(LenovoConservationBackend.QueryCode, code));
    }

    /// <summary>Red before the fix: Restore wrote the saved original values although the laptop could not be read.</summary>
    [Theory]
    [InlineData(DeviceIoResult.ErrorAccessDenied)]
    [InlineData(31)]
    public async Task Nothing_is_written_on_a_failed_read(int error)
    {
        var driver = new ReadFailsDriver();
        ChargeLimitBackendBase backend = new LenovoConservationBackend(LenovoWmi(), _helper, driver);
        Assert.True(backend.Detect());
        ChargeLimitController controller = Controller(backend);
        Assert.True((await controller.SetLimitAsync(true)).Succeeded);
        driver.ReadError = error;
        driver.Writes = 0;
        foreach (Func<Task<ChargeActionResult>> click in new Func<Task<ChargeActionResult>>[]
                 { () => controller.SetLimitAsync(true), () => controller.SetLimitAsync(false), () => controller.RestoreDefaultsAsync() })
        {
            ChargeActionResult result = await click();
            Assert.False(result.Succeeded);
            Assert.True(result.NotAttempted);
        }
        Assert.Equal(0, driver.Writes);
        Assert.Empty(_helper.Plans);
        Assert.True(controller.LoadIntent()!.LimitOn);
        // It reads again: the click works again, without a restart.
        driver.ReadError = null;
        Assert.True((await controller.SetLimitAsync(false)).Succeeded);
        Assert.Equal(1, driver.Writes);
    }

    private sealed class ReadFailsDriver : ILenovoEnergyDriver
    {
        private readonly FakeEnergyDriver _inner = new();
        public int? ReadError { get; set; }
        public int Writes { get; set; }
        public DeviceIoResult Send(uint input)
        {
            if (input != LenovoConservationBackend.QueryCode) Writes++;
            else if (ReadError is int error) return new DeviceIoResult(false, 0, error);
            return _inner.Send(input);
        }
    }

    /// <summary>The simulated laptop keeps the same rule, so a check run shows what a real one does.</summary>
    [Fact]
    public async Task The_simulated_laptop_does_not_write_on_a_failed_read_either()
    {
        var battery = new FakeBattery();
        ChargeLimitController controller = Controller(battery.Backend);
        Assert.True((await controller.SetLimitAsync(true, 75)).Succeeded);
        int writes = battery.Backend.WriteCount;
        CheckRunStart.Parse("""{ "Version": 1, "LimitReadable": false }""").ApplyTo(battery);
        Assert.True((await controller.SetLimitAsync(true, 60)).NotAttempted);
        Assert.True((await controller.SetLimitAsync(false)).NotAttempted);
        Assert.True((await controller.RestoreDefaultsAsync()).NotAttempted);
        Assert.Equal(writes, battery.Backend.WriteCount);
        Assert.Equal(75, controller.LoadIntent()!.Limit);
    }

    // ---- What every surface shows ----

    private static readonly BatterySnapshot Battery = Snap.At(60, onAc: true);

    private static ChargeLimitBackendBase Asus() => new AsusChargeLimitBackend(new AsusWmiStub(), new RecordingExecutor()) { GateContext = BetaOn };

    private sealed class AsusWmiStub : IWmiReader
    {
        public IReadOnlyList<IReadOnlyDictionary<string, object?>> Query(string wmiNamespace, string wql) =>
            [];
        public IReadOnlyDictionary<string, object?>? InvokeGetter(string wmiNamespace, string className, string methodName, IReadOnlyDictionary<string, object> arguments) =>
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["device_status"] = 0x00010000L };
    }

    private static DeviceSupport Check(ChargeLimitBackendBase backend, string maker)
    {
        var device = new DeviceIdentity(maker, "Test 14", maker == "LENOVO" ? "IdeaPad 5" : "", "");
        return DeviceSupportService.Classify(new(true, device, DeviceSupportService.Gather([backend], device)), betaOptIn: true);
    }

    /// <summary>One sentence with the real cause, one action (the maker's steps), and nothing that could change the limit, on every surface.</summary>
    private static void AssertEverySurface(DeviceSupport support, WriteRefusal refusal, bool hasController, LimitChangeBlock block, int? limit)
    {
        string cause = LimitChangeBlocks.StatusKey(block);
        Assert.Equal(block, LimitChangeBlocks.Of(support.State, refusal));

        ChargeStatusViewState status = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            SupportState = support.State, BetaOptIn = true, HasController = hasController, GateAllowed = false, GateRefusal = refusal, FirmwareLimit = limit,
            TopUpSupported = true, BatteryPercent = 60, Intent = new ChargeIntent { Managed = true, LimitOn = true, Limit = 60 },
        });
        Assert.Equal(cause, status.ResourceKey);
        Assert.False(status.CanStartTopUp);

        ChargingPageStateView page = ChargingPageStateModel.Resolve(new ChargingPageStateInput
        {
            Support = support.State, HasController = hasController, BetaOptIn = true, Refusal = refusal, LimitIsOn = limit < 100, LimitReadable = limit is not null,
            CanStartTopUp = true, CanStopTopUp = true, HasValueToApply = true,
        });
        Assert.Equal((cause, ChargingPrimaryAction.ShowMakerSteps, LimitChangeBlocks.ActionLabelKey), (page.StatusKey, page.PrimaryAction, page.PrimaryActionLabelKey));
        Assert.True(page.CanPrimaryAction);
        Assert.False(page.ShowLimitCard || page.ShowTopUpCard || page.ShowRestoreCard || page.ShowResetPanel);
        Assert.False(page.CanToggleLimit || page.CanApplyValue || page.CanEditValue || page.CanRestore || page.CanStartTopUp || page.CanStopTopUp || page.CanNoticePrimary);
        Assert.False(ChargingPageStateModel.ShowsNotice(page));

        foreach ((bool editing, bool busy) in new[] { (false, false), (true, false), (false, true) })
        {
            TrayFlyoutStateModel flyout = TrayFlyoutStateModel.Build(Battery, support, hasController, limit, gateAllowed: false, canStartTopUp: true, canStopTopUp: true,
                heatSwitchOffered: false, isEditing: editing, isBusy: busy, turnOn: new(60, NeedsChoice: false), block: block);
            Assert.True(flyout.ShowLimitTile);
            Assert.False(flyout.ShowLimitSwitch || flyout.CanToggleLimit || flyout.ShowTopUpButton || flyout.ShowStopTopUpButton || flyout.CanStartTopUp || flyout.CanStopTopUp);
            Assert.Null(flyout.TurnsOnAt);
            if (editing || busy) continue;
            Assert.Equal((TrayFlyoutState.CannotChange, cause, TrayFlyoutPrimaryAction.ShowMakerSteps), (flyout.State, flyout.StatusKey, flyout.PrimaryAction));
            Assert.True(flyout.ShowMakerSteps);
        }

        FirstRunPlan plan = FirstRunLogic.For(support.State, PowerPlanManagerStatus.None);
        WelcomeLimitSectionState welcome = WelcomePanelStateModel.Evaluate(new WelcomePanelInput(plan, 1, false, false, 60, WelcomeStartupState.Disabled, hasController, Block: block)).LimitSection;
        Assert.Equal(WelcomeLimitMode.CannotChange, welcome.Mode);
        Assert.True(welcome.ShowUnavailablePanel && welcome.ShowMakerSteps);
        Assert.False(welcome.ShowActionButton || welcome.ShowLimitPanel || welcome.ActionButtonEnabled);
        Assert.Null(welcome.PreferredLimit);
    }

    [Theory]
    [InlineData("dell", "Dell Inc.", "MakerStepsDell")]
    [InlineData("hp", "HP", "MakerStepsHp")]
    public void Dell_and_Hp_say_so_on_every_surface_beta_on_or_off(string maker, string manufacturer, string steps)
    {
        DeviceSupport support = Check(Backend(maker), manufacturer);
        Assert.Equal(DeviceSupportState.HelperOnly, support.State);
        Assert.False(support.ChargeLimitAvailable);
        Assert.Equal(steps, LimitChangeBlocks.StepsKey(support.BlockedBy!.BackendId));
        AssertEverySurface(support, WriteRefusal.None, hasController: false, LimitChangeBlock.HelperOnly, null);

        // Beta off: turning it on would not help, so the app does not ask for it.
        ChargeLimitBackendBase off = maker == "dell" ? new DellChargeLimitBackend(DellWmi(), _helper) : new HpChargeLimitBackend(HpWmi(), _helper);
        Assert.Equal(DeviceSupportState.HelperOnly, Check(off, manufacturer).State);
        Assert.Equal(WriteRefusal.HelperOnly, off.EvaluateGate().Refusal);
    }

    [Fact]
    public async Task Lenovo_says_so_on_every_surface_once_the_driver_refused_a_direct_write()
    {
        var driver = new FakeEnergyDriver { FailWritesWith = DeviceIoResult.ErrorAccessDenied };
        ChargeLimitBackendBase backend = Backend("lenovo", driver);
        DeviceSupport support = Check(backend, "LENOVO");
        Assert.Equal(DeviceSupportState.Supported, support.State);
        ChargeLimitController controller = Controller(backend);
        Assert.True(controller.EvaluateGate().Allowed);
        Assert.Equal(LimitChangeBlock.None, LimitChangeBlocks.Of(support.State, controller.EvaluateGate().Refusal));

        ChargeActionResult refused = await controller.SetLimitAsync(true);
        Assert.Equal(WriteRefusal.HelperOnly, refused.Refusal);
        AssertEverySurface(support, controller.EvaluateGate().Refusal, hasController: true, LimitChangeBlock.HelperOnly, controller.ReadState().Limit);
        Assert.Equal("MakerStepsLenovo", LimitChangeBlocks.StepsKey(backend.Id));

        // The next device check asks the driver afresh.
        Assert.True(Controller(Backend("lenovo", new FakeEnergyDriver())) is var again && again.Backend.Detect() && again.EvaluateGate().Allowed);
    }

    /// <summary>ASUS never gets as far as the helper: its limit cannot be read back. Its own cause, its own sentence.</summary>
    [Fact]
    public void Asus_has_its_own_cause_on_every_surface()
    {
        ChargeLimitBackendBase backend = Asus();
        DeviceSupport support = Check(backend, "ASUSTeK COMPUTER INC.");
        Assert.Equal(DeviceSupportState.NotReported, support.State);
        Assert.Equal(WriteRefusal.NoReadBack, backend.EvaluateGate().Refusal);
        Assert.Equal("MakerStepsAsus", LimitChangeBlocks.StepsKey(support.BlockedBy!.BackendId));
        AssertEverySurface(support, WriteRefusal.None, hasController: false, LimitChangeBlock.NotReported, null);
        Assert.NotEqual(LimitChangeBlocks.StatusKey(LimitChangeBlock.HelperOnly), LimitChangeBlocks.StatusKey(LimitChangeBlock.NotReported));
    }

    [Fact]
    public void The_tray_menu_offers_the_steps_and_never_the_limit()
    {
        var item = new Portal.Core.Tray.TrayLimitItemState();
        var readLock = new ChargeWriteLock(TimeProvider.System);
        item.Capabilities(hasController: false, limitAvailable: false, LimitChangeBlock.HelperOnly);
        Assert.Equal(TrayLimitItemKind.MakerSteps, item.Kind);
        Assert.False(item.IsEnabled);
        Assert.Null(item.TurnsOnAt);

        // Found out by a refused write: also while the limit is on, and gone with the controller that found it out.
        item.Capabilities(hasController: true, limitAvailable: true);
        Assert.True(item.StatusRead(readLock.BeginRead(), true, 60));
        Assert.Equal(TrayLimitItemKind.On, item.Kind);
        Assert.False(item.StatusRead(readLock.BeginRead(), true, 60, block: LimitChangeBlock.HelperOnly));
        Assert.Equal(TrayLimitItemKind.MakerSteps, item.Kind);
        item.Capabilities(hasController: false, limitAvailable: false);
        Assert.NotEqual(TrayLimitItemKind.MakerSteps, item.Kind);
    }

    [Fact]
    public void Overview_and_settings_do_not_send_the_user_to_beta_testing()
    {
        foreach (DeviceSupportState state in new[] { DeviceSupportState.HelperOnly, DeviceSupportState.NotReported })
        {
            OverviewPageStateModel overview = OverviewPageStateModel.Build(Battery, new DeviceSupport { State = state }, null, false);
            Assert.Equal((OverviewPageState.CannotChange, OverviewPrimaryAction.ShowMakerSteps), (overview.State, overview.PrimaryAction));
            LimitChangeBlock block = LimitChangeBlocks.Of(state);
            Assert.Equal(LimitChangeBlocks.StatusKey(block), overview.SentenceKey);
            SettingsPageStateModel off = SettingsPageStateModel.Build(block, false, true, betaOptIn: false, false, false, null, null);
            Assert.Equal((false, LimitChangeBlocks.StatusKey(block)), (off.CanToggleBeta, off.BetaDisabledReasonKey));
            Assert.True(SettingsPageStateModel.Build(block, false, true, betaOptIn: true, false, false, null, null).CanToggleBeta);
        }
        Assert.True(SettingsPageStateModel.Build(LimitChangeBlock.None, false, true, false, false, false, null, null).CanToggleBeta);
    }

    /// <summary>Red before the fix: the page had a working switch, a Turn on button and Restore while the limit could not be read.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_page_offers_only_Try_again_while_the_limit_cannot_be_read(bool needsChoice)
    {
        var input = new ChargingPageStateInput { HasController = true, LimitReadable = false, HasValueToApply = true, NeedsChoice = needsChoice, CanStopTopUp = true };
        ChargingPageStateView page = ChargingPageStateModel.Resolve(input);
        Assert.Equal((ChargingPageState.LimitUnreadable, "ChargeStatusUnreadable", ChargingPrimaryAction.ReadLimitAgain, "TrayReadAgain"),
            (page.State, page.StatusKey, page.PrimaryAction, page.PrimaryActionLabelKey));
        Assert.True(page.CanPrimaryAction);
        Assert.False(page.ShowLimitCard || page.ShowTopUpCard || page.ShowRestoreCard);
        Assert.False(page.CanToggleLimit || page.CanApplyValue || page.CanEditValue || page.CanRestore || page.CanStopTopUp || page.CanNoticePrimary);
        Assert.False(ChargingPageStateModel.ShowsNotice(page));
        Assert.True(ChargingPageStateModel.ShowsStatusKey(page, busy: false, hasSentence: true));
        Assert.Equal(ChargingPageState.Ready, ChargingPageStateModel.Resolve(input with { LimitReadable = true }).State);
        Assert.Equal(ChargingPageState.Busy, ChargingPageStateModel.Resolve(input with { Busy = true }).State);
    }

    [Theory]
    [InlineData("dell-helper-only", LimitChangeBlock.HelperOnly, DeviceSupportState.HelperOnly, "MakerStepsDell")]
    [InlineData("hp-helper-only", LimitChangeBlock.HelperOnly, DeviceSupportState.HelperOnly, "MakerStepsHp")]
    [InlineData("asus-not-reported", LimitChangeBlock.NotReported, DeviceSupportState.NotReported, "MakerStepsAsus")]
    public void A_check_run_can_show_each_of_these_laptops(string value, LimitChangeBlock block, DeviceSupportState state, string steps)
    {
        var battery = new FakeBattery();
        CheckRunStart start = CheckRunStart.Parse($$"""{ "Version": 1, "CannotChange": "{{value}}" }""");
        Assert.True(start.FromFile);
        start.ApplyTo(battery);
        DeviceSupport support = DeviceSupportService.CheckSimulated(Battery, WriteGateContext.Default, battery.Backend, out IChargeLimitBackend? backend);
        Assert.Null(backend);
        Assert.Equal((state, steps), (support.State, LimitChangeBlocks.StepsKey(support.BlockedBy!.BackendId)));
        AssertEverySurface(support, WriteRefusal.None, false, block, null);
        Assert.False(CheckRunStart.Parse("""{ "Version": 1, "CannotChange": "acer" }""").FromFile);
    }

    /// <summary>These two stand for a driver that refused while the app ran: a controller exists, and Check again is offered.</summary>
    [Theory]
    [InlineData("lenovo-helper-only", WriteRefusal.HelperOnly, LimitChangeBlock.HelperOnly)]
    [InlineData("lenovo-read-refused", WriteRefusal.ReadRefused, LimitChangeBlock.ReadRefused)]
    public void A_check_run_can_show_a_laptop_whose_driver_refused(string value, WriteRefusal refusal, LimitChangeBlock block)
    {
        var battery = new FakeBattery();
        CheckRunStart.Parse($$"""{ "Version": 1, "CannotChange": "{{value}}" }""").ApplyTo(battery);
        DeviceSupport support = DeviceSupportService.CheckSimulated(Battery, WriteGateContext.Default, battery.Backend, out IChargeLimitBackend? backend);
        Assert.NotNull(backend);
        string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "bcp-refused-start-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var controller = new ChargeLimitController(backend, new OriginalStateStore(folder), new ChargeIntentStore(folder), writeLock: new ChargeWriteLock());
            WriteGateResult gate = controller.EvaluateGate();
            Assert.Equal((false, refusal, block), (gate.Allowed, gate.Refusal, LimitChangeBlocks.Of(support.State, gate.Refusal)));
            Assert.Equal("MakerStepsLenovo", LimitChangeBlocks.StepsKey(LimitChangeBlocks.StepsBackendId(backend)));
            Assert.True(LimitChangeBlocks.CanCheckAgain(block, hasController: true));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>The app itself never says that the helper works, and each surface is wired to the one action.</summary>
    [Fact]
    public void The_app_is_wired_to_the_steps_and_never_enables_the_helper()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "BatteryCarePortal.sln"))) root = Path.GetDirectoryName(root)!;
        string app = Path.Combine(root, "src", "BatteryCarePortal.App");
        string Read(params string[] path) => File.ReadAllText(Path.Combine([app, .. path]));
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
            // Before the helper is switched on for limits: first add a test that runs the unmodified Build() script.
            Assert.False(Regex.IsMatch(File.ReadAllText(file), @"HelperCanChangeLimits\s*="),
                $"{Path.GetFileName(file)} sets HelperCanChangeLimits: first add a test that runs the unmodified Build() script.");
        Assert.False(new WriteGateContext().HelperCanChangeLimits);
        Assert.Contains("case ChargingPrimaryAction.ShowMakerSteps:\n                await MakerStepsDialog.ShowAsync(XamlRoot);", Read("Pages", "ChargingPage.xaml.cs").ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("_makerStepsButton.Click += (_, _) => MakerStepsRequested?.Invoke();", Read("TrayFlyoutPanel.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("TrayLimitItemKind.MakerSteps => _limitItemSteps", Read("App.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("Command = MenuCommand(ShowMakerSteps)", Read("App.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("x:Name=\"MakerStepsButton\"", Read("WelcomePanel.xaml"), StringComparison.Ordinal);
        // The steps open nothing: no browser, Store or other program.
        Assert.DoesNotMatch("Launch|Process|Uri", Read("MakerStepsDialog.cs"));
        string page = Read("Pages", "ChargingPage.xaml.cs");
        Assert.Contains("c.SetLimitAsync(on, value, change: n, chosen: chosen)", page, StringComparison.Ordinal);
        Assert.Contains("c.SetLimitAsync(true, value, change: n, chosen: false)", page, StringComparison.Ordinal);
        Assert.Contains("LimitReadable = state.Limit is not null,", page, StringComparison.Ordinal);
    }
}