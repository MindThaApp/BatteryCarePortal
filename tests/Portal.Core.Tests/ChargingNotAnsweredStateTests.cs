using System.Xml.Linq;
using Portal.Core.Battery;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// "Changing" always has a way out: when a write has not answered past the timeout, the page says so, labels the reading
/// it shows as the last one, keeps every write off with that reason, and offers only to read the laptop again.
/// </summary>
public sealed class ChargingNotAnsweredStateTests
{
    private static ChargingPageStateView Resolve(bool notAnswered, bool busy = false) => ChargingPageStateModel.Resolve(new ChargingPageStateInput
    {
        HasController = true,
        LimitIsOn = true,
        NotAnswered = notAnswered,
        Busy = busy,
        CanStartTopUp = true,
    });

    [Fact]
    public void Not_answered_has_its_own_line_one_read_only_action_and_no_write()
    {
        ChargingPageStateView view = Resolve(notAnswered: true);

        Assert.Equal(ChargingPageState.NotAnswered, view.State);
        Assert.Equal("ChargeStatusNotAnswered", view.StatusKey);
        Assert.Equal(ChargingPrimaryAction.CheckAgain, view.PrimaryAction);
        Assert.True(view.CanPrimaryAction);
        Assert.Equal("ChargeActionReadAgainTip", view.PrimaryActionTooltipKey);
        Assert.False(view.CanToggleLimit || view.CanEditValue || view.CanApplyValue || view.CanRestore
            || view.CanStartTopUp || view.CanStopTopUp || view.CanResetState || view.CanNoticePrimary || view.CanNoticeSecondary);
        Assert.Equal("ChargeDisabledNotAnswered", view.ControlsDisabledReasonKey);
        Assert.Equal("ChargeDisabledNotAnswered", view.ApplyDisabledReasonKey);
        Assert.True(view.ShowLimitCard);
    }

    [Fact]
    public void Not_answered_is_not_the_busy_state_and_never_reuses_its_line()
    {
        ChargingPageStateView busy = Resolve(notAnswered: false, busy: true);
        ChargingPageStateView waiting = Resolve(notAnswered: true);

        Assert.Equal(ChargingPageState.Busy, busy.State);
        Assert.NotEqual(busy.StatusKey, waiting.StatusKey);
        Assert.Equal(ChargingPrimaryAction.None, busy.PrimaryAction);
    }

    [Fact]
    public void Its_texts_exist_in_every_language_file()
    {
        string dir = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(dir, "src", "BatteryCarePortal.App"))) dir = Path.GetDirectoryName(dir)!;
        string strings = Path.Combine(dir, "src", "BatteryCarePortal.App", "Strings");
        string[] files = Directory.GetFiles(strings, "Resources.resw", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        foreach (string file in files)
        {
            var keys = XDocument.Load(file).Root!.Elements("data").Select(d => (string?)d.Attribute("name")).ToHashSet();
            foreach (string key in new[] { "ChargeStatusNotAnswered", "ChargeDisabledNotAnswered", "ChargeActionReadAgainTip", "ChargeResultSuperseded" })
                Assert.True(keys.Contains(key), $"{key} missing in {file}");
        }
    }
}
