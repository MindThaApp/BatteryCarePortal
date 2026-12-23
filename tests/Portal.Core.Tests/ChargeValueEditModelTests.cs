using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

public sealed class ChargeValueEditModelTests
{
    private static readonly ChargeLimitCapabilities Range = new() { Kind = ChargeLimitKind.ContinuousRange, MinLimit = 50, MaxLimit = 100 };
    private static readonly ChargeLimitCapabilities Fixed = new() { Kind = ChargeLimitKind.FixedValues, FixedValues = new[] { 60, 80, 100 } };
    private readonly object _controller = new();

    [Fact]
    public void First_refresh_builds_the_choices_and_shows_the_saved_value()
    {
        var model = new ChargeValueEditModel();
        ChargeValueEditView v = model.Refresh(_controller, Range, hardwareLimit: 80, savedLimit: 80);

        Assert.True(v.RebuildChoices);
        Assert.True(v.PushDisplayValue);
        Assert.Equal(80, v.DisplayValue);
        Assert.False(v.IsPending);
        Assert.Null(v.PendingKey);
    }

    [Fact]
    public void Pending_choice_survives_refresh_events()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 80, 80); model.ChoicesBuilt();
        ChargeValueEditView edited = model.UserChose(70);
        Assert.True(edited.IsPending);
        Assert.Equal("ChargeValueNotApplied", edited.PendingKey);

        // Charge-state, support and write events all end in another refresh with the same hardware state.
        for (int i = 0; i < 3; i++)
        {
            ChargeValueEditView v = model.Refresh(_controller, Range, 80, 80);
            Assert.Equal(70, v.DisplayValue);
            Assert.False(v.RebuildChoices);
            Assert.False(v.PushDisplayValue);
            Assert.True(v.IsPending);
            Assert.Equal("ChargeValueNotApplied", v.PendingKey);
        }
    }

    [Fact]
    public void Pending_choice_on_fixed_values_survives_refresh_without_repopulating()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Fixed, 80, 80); model.ChoicesBuilt();
        model.UserChose(60);

        // A new but equal capabilities record is not a change.
        ChargeValueEditView v = model.Refresh(_controller, Fixed with { FixedValues = new[] { 100, 80, 60 } }, 80, 80);
        Assert.False(v.RebuildChoices);
        Assert.Equal(60, v.DisplayValue);
        Assert.True(v.IsPending);
    }

    [Fact]
    public void Pending_choice_survives_a_failed_or_cancelled_apply_and_says_so()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 80, 80); model.ChoicesBuilt();
        model.UserChose(70);
        model.ApplyFailed();

        ChargeValueEditView v = model.Refresh(_controller, Range, 80, 80);
        Assert.Equal(70, v.DisplayValue);
        Assert.False(v.PushDisplayValue);
        Assert.True(v.IsPending);
        Assert.Equal("ChargeValueNotAppliedFailed", v.PendingKey);
        Assert.Equal(80, v.ActiveLimit);

        // A new edit after the failure is a fresh, not-yet-tried choice.
        ChargeValueEditView again = model.UserChose(75);
        Assert.Equal("ChargeValueNotApplied", again.PendingKey);
    }

    [Fact]
    public void Failed_turn_on_with_the_limit_off_still_says_not_applied()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 100, null); model.ChoicesBuilt();
        model.UserChose(70);
        Assert.False(model.Refresh(_controller, Range, 100, null).IsPending);

        model.ApplyFailed();
        ChargeValueEditView v = model.Refresh(_controller, Range, 100, null);
        Assert.True(v.IsPending);
        Assert.Equal("ChargeValueNotAppliedFailed", v.PendingKey);
        Assert.Equal(70, v.DisplayValue);
    }

    [Fact]
    public void Pending_choice_is_cleared_after_a_successful_apply()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 80, 80); model.ChoicesBuilt();
        model.UserChose(70);
        model.ApplySucceeded();

        Assert.Null(model.Choice);
        ChargeValueEditView v = model.Refresh(_controller, Range, 70, 70);
        Assert.True(v.PushDisplayValue);
        Assert.Equal(70, v.DisplayValue);
        Assert.False(v.IsPending);
    }

    [Fact]
    public void Without_a_pending_edit_the_control_follows_the_hardware()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 80, null);

        ChargeValueEditView v = model.Refresh(_controller, Range, 65, null);
        Assert.True(v.PushDisplayValue);
        Assert.Equal(65, v.DisplayValue);
        Assert.False(v.IsPending);
    }

    [Fact]
    public void Pending_choice_is_discarded_when_the_capabilities_change()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 80, 80); model.ChoicesBuilt();
        model.UserChose(70);

        ChargeValueEditView v = model.Refresh(_controller, Range with { MinLimit = 75 }, 80, 80);
        Assert.Null(model.Choice);
        Assert.True(v.RebuildChoices);
        Assert.True(v.PushDisplayValue);
        Assert.Equal(80, v.DisplayValue);
        Assert.False(v.IsPending);
        Assert.Equal(ChargeValueDiscardReason.CapabilitiesChanged, v.Discarded);
        Assert.Equal("ChargeValueDiscardedChanged", v.DiscardedKey);
    }

    [Fact]
    public void Pending_choice_is_discarded_when_the_controller_is_swapped()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 80, 80); model.ChoicesBuilt();
        model.UserChose(70);

        ChargeValueEditView v = model.Refresh(new object(), Range, 80, 80);
        Assert.Null(model.Choice);
        Assert.True(v.RebuildChoices);
        Assert.Equal(ChargeValueDiscardReason.CapabilitiesChanged, v.Discarded);
    }

    [Fact]
    public void Pending_choice_is_discarded_when_charge_control_is_lost()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 80, 80); model.ChoicesBuilt();
        model.UserChose(70);

        ChargeValueEditView v = model.Refresh(null, null, null, null);
        Assert.Null(model.Choice);
        Assert.False(v.IsPending);
        Assert.Equal(ChargeValueDiscardReason.ControllerLost, v.Discarded);
        Assert.Equal("ChargeValueDiscardedLost", v.DiscardedKey);

        // Coming back is a fresh start, not a second discard.
        ChargeValueEditView back = model.Refresh(_controller, Range, 80, 80);
        Assert.Equal(ChargeValueDiscardReason.None, back.Discarded);
        Assert.True(back.RebuildChoices);
    }

    [Fact]
    public void No_discard_message_when_nothing_was_pending()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 80, 80);
        ChargeValueEditView v = model.Refresh(_controller, Fixed, 80, 80);
        Assert.True(v.RebuildChoices);
        Assert.Equal(ChargeValueDiscardReason.None, v.Discarded);
        Assert.Null(v.DiscardedKey);
    }

    [Fact]
    public void Active_limit_is_always_the_hardware_value_never_the_pending_choice()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 80, 80); model.ChoicesBuilt();
        ChargeValueEditView edited = model.UserChose(60);
        Assert.Equal(80, edited.ActiveLimit);

        ChargeValueEditView v = model.Refresh(_controller, Range, 80, 80);
        Assert.Equal(80, v.ActiveLimit);
        Assert.Equal(60, v.DisplayValue);

        model.ApplyFailed();
        Assert.Equal(80, model.Refresh(_controller, Range, 80, 80).ActiveLimit);
        Assert.Null(model.Refresh(_controller, Range, null, 80).ActiveLimit);
    }

    [Fact]
    public void Choosing_the_active_value_is_not_pending()
    {
        var model = new ChargeValueEditModel();
        model.Refresh(_controller, Range, 80, 80); model.ChoicesBuilt();
        model.UserChose(70);
        ChargeValueEditView back = model.UserChose(80);
        Assert.False(back.IsPending);
        Assert.Null(back.PendingKey);
    }

    [Fact]
    public void Display_value_is_kept_inside_the_capabilities()
    {
        var model = new ChargeValueEditModel();
        Assert.Equal(50, model.Refresh(_controller, Range, 40, 40).DisplayValue);

        var fixedModel = new ChargeValueEditModel();
        Assert.Equal(80, fixedModel.Refresh(_controller, Fixed, 75, 75).DisplayValue);
    }
}
