using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public sealed class ChargeStatusViewStateModelTests
{
    private static ChargeIntent ManagedLimit(
        int limit = 80,
        bool limitOn = true,
        bool topUpActive = false,
        bool needsReapply = false,
        bool reapplyFailed = false,
        DateTimeOffset? topUpUntil = null) => new()
    {
        BackendId = "test",
        Managed = true,
        LimitOn = limitOn,
        Limit = limit,
        TopUpActive = topUpActive,
        TopUpUntil = topUpUntil,
        NeedsReapply = needsReapply,
        ReapplyFailed = reapplyFailed,
    };

    [Fact]
    public void Evaluate_throws_when_input_is_null()
    {
        Assert.Throws<ArgumentNullException>(() => ChargeStatusViewStateModel.Evaluate(null!));
    }

    [Fact]
    public void Missing_support_resolves_to_unreadable_without_actions()
    {
        ChargeStatusViewState state = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = false,
            HasController = true,
            GateAllowed = true,
            FirmwareLimit = 80,
            BatteryPercent = 50,
            TopUpSupported = true,
            Intent = ManagedLimit(),
        });

        Assert.Equal(ChargeStatusKind.Unreadable, state.Kind);
        Assert.Null(state.Limit);
        Assert.Null(state.Intent);
        Assert.Equal("ChargeStatusUnreadable", state.ResourceKey);
        Assert.False(state.UsesTopUpFormat);
        Assert.Equal(0, state.DisplayLimit);
        Assert.False(state.CanStartTopUp);
        Assert.False(state.CanStopTopUp);
    }

    [Fact]
    public void No_controller_preserves_support_limit_and_disables_top_up()
    {
        ChargeStatusViewState state = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            SupportState = DeviceSupportState.OnTestList,
            BetaOptIn = false,
            SupportCurrentLimit = 80,
            HasController = false,
            GateAllowed = true,
            TopUpSupported = true,
            Intent = ManagedLimit(),
        });

        Assert.Equal(ChargeStatusKind.BetaOff, state.Kind);
        Assert.Equal(80, state.Limit);
        Assert.Null(state.Intent);
        Assert.Equal("ChargeStatusBetaOff", state.ResourceKey);
        Assert.Equal(80, state.DisplayLimit);
        Assert.False(state.CanStartTopUp);
        Assert.False(state.CanStopTopUp);
    }

    [Fact]
    public void No_controller_on_test_list_with_beta_opt_in_is_not_verified()
    {
        ChargeStatusViewState state = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            SupportState = DeviceSupportState.OnTestList,
            BetaOptIn = true,
            SupportCurrentLimit = null,
            HasController = false,
        });

        Assert.Equal(ChargeStatusKind.NotVerified, state.Kind);
        Assert.Null(state.Limit);
        Assert.Equal(0, state.DisplayLimit);
    }

    [Fact]
    public void Managed_limit_on_with_allowed_gate_enables_start_top_up()
    {
        ChargeIntent intent = ManagedLimit(limit: 80);
        ChargeStatusViewState state = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            SupportState = DeviceSupportState.Supported,
            HasController = true,
            GateAllowed = true,
            Intent = intent,
            FirmwareLimit = 80,
            BatteryPercent = 65,
            TopUpSupported = true,
        });

        Assert.Equal(ChargeStatusKind.On, state.Kind);
        Assert.Equal(80, state.Limit);
        Assert.Same(intent, state.Intent);
        Assert.Equal("ChargeStatusOn", state.ResourceKey);
        Assert.False(state.UsesTopUpFormat);
        Assert.Equal(80, state.DisplayLimit);
        Assert.True(state.CanStartTopUp);
        Assert.False(state.CanStopTopUp);
    }

    [Fact]
    public void Gate_refusal_blocks_start_top_up_and_surfaces_refusal_kind()
    {
        ChargeStatusViewState state = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            SupportState = DeviceSupportState.Supported,
            HasController = true,
            GateAllowed = false,
            GateRefusal = WriteRefusal.OtherOwner,
            Intent = ManagedLimit(limit: 80),
            FirmwareLimit = 80,
            BatteryPercent = 50,
            TopUpSupported = true,
        });

        Assert.Equal(ChargeStatusKind.PpmOwns, state.Kind);
        Assert.Equal("ChargeStatusPpmOwns", state.ResourceKey);
        Assert.False(state.CanStartTopUp);
        Assert.False(state.CanStopTopUp);
    }

    [Fact]
    public void Active_top_up_uses_top_up_format_and_allows_stop_even_when_gate_refuses()
    {
        ChargeIntent intent = ManagedLimit(
            limit: 80,
            topUpActive: true,
            topUpUntil: new DateTimeOffset(2026, 12, 17, 18, 0, 0, TimeSpan.Zero));

        ChargeStatusViewState state = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            SupportState = DeviceSupportState.Supported,
            HasController = true,
            GateAllowed = true,
            Intent = intent,
            FirmwareLimit = 100,
            BatteryPercent = 92,
            TopUpSupported = true,
        });

        Assert.Equal(ChargeStatusKind.TopUp, state.Kind);
        Assert.Equal(100, state.Limit);
        Assert.True(state.UsesTopUpFormat);
        Assert.Equal(80, state.DisplayLimit);
        Assert.False(state.CanStartTopUp);
        Assert.True(state.CanStopTopUp);

        ChargeStatusViewState refused = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            SupportState = DeviceSupportState.Supported,
            HasController = true,
            GateAllowed = false,
            GateRefusal = WriteRefusal.OtherOwner,
            Intent = intent,
            FirmwareLimit = 100,
            BatteryPercent = 92,
            TopUpSupported = true,
        });

        Assert.Equal(ChargeStatusKind.PpmOwns, refused.Kind);
        Assert.False(refused.UsesTopUpFormat);
        Assert.False(refused.CanStartTopUp);
        Assert.True(refused.CanStopTopUp);
    }

    [Fact]
    public void Full_battery_or_unsupported_top_up_disables_start_top_up()
    {
        ChargeIntent intent = ManagedLimit(limit: 80);

        ChargeStatusViewState fullBattery = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            HasController = true,
            GateAllowed = true,
            Intent = intent,
            FirmwareLimit = 80,
            BatteryPercent = 100,
            TopUpSupported = true,
        });
        Assert.False(fullBattery.CanStartTopUp);

        ChargeStatusViewState unsupported = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            HasController = true,
            GateAllowed = true,
            Intent = intent,
            FirmwareLimit = 80,
            BatteryPercent = 50,
            TopUpSupported = false,
        });
        Assert.False(unsupported.CanStartTopUp);
    }

    [Fact]
    public void Busy_and_state_file_unusable_resolve_to_expected_kinds()
    {
        ChargeStatusViewState busy = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            HasController = true,
            Busy = true,
            GateAllowed = true,
            FirmwareLimit = 80,
        });
        Assert.Equal(ChargeStatusKind.Writing, busy.Kind);

        ChargeStatusViewState unusable = ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput
        {
            HasSupport = true,
            HasController = true,
            IntentState = IntentFileState.Unusable,
            Busy = true,
            GateAllowed = true,
            FirmwareLimit = 80,
        });
        Assert.Equal(ChargeStatusKind.StateFileUnusable, unusable.Kind);
    }

    [Theory]
    [InlineData(WriteRefusal.OtherOwner, "ChargeStatusPpmOwns")]
    [InlineData(WriteRefusal.OtherOwnerUnconfirmed, "ChargeStatusPpmUnconfirmed")]
    [InlineData(WriteRefusal.BetaOff, "ChargeStatusBetaOff")]
    [InlineData(WriteRefusal.NoReadBack, "ChargeStatusNotReported")]
    [InlineData(WriteRefusal.HelperOnly, "ChargeStatusHelperOnly")]
    [InlineData(WriteRefusal.NotDetected, "ChargeStatusNotDetected")]
    [InlineData(WriteRefusal.None, null)]
    public void RefusalResourceKey_maps_each_refusal_honestly(WriteRefusal refusal, string? expectedKey)
    {
        Assert.Equal(expectedKey, ChargeStatusViewStateModel.RefusalResourceKey(refusal));
    }
}
