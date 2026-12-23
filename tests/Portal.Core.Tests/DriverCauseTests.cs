using System.Text.RegularExpressions;
using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// "The driver is not installed" is said only when the driver itself reported that in the last probe. A driver that did not
/// answer, and a check that could not be completed although the driver answered, each have their own cause. Fake driver only.
/// </summary>
public class DriverCauseTests
{
    private const int NotFound = 2, NotReady = 21;
    private static readonly DeviceIdentity Yoga = new("LENOVO", "82FG", "Yoga Slim 7 14ITL05", "");

    private static FakeWmiReader YogaWmi()
    {
        var wmi = new FakeWmiReader();
        wmi.Add("Win32_ComputerSystem", new() { ["Manufacturer"] = Yoga.Manufacturer, ["SystemFamily"] = Yoga.Family, ["Model"] = Yoga.Model });
        return wmi;
    }

    /// <summary>The model cannot be read: the query for it comes back empty, everything else works.</summary>
    private sealed class NoModelWmi(IWmiReader inner) : IWmiReader
    {
        public IReadOnlyList<IReadOnlyDictionary<string, object?>> Query(string wmiNamespace, string wql) =>
            wql.Contains("SystemFamily", StringComparison.Ordinal) ? [] : inner.Query(wmiNamespace, wql);

        public IReadOnlyDictionary<string, object?>? InvokeGetter(string wmiNamespace, string className, string methodName,
            IReadOnlyDictionary<string, object> arguments) => inner.InvokeGetter(wmiNamespace, className, methodName, arguments);
    }

    private static DeviceSupport Check(FakeEnergyDriver driver, IWmiReader? wmi = null)
    {
        var backend = new LenovoConservationBackend(wmi ?? YogaWmi(), new RecordingExecutor(), driver);
        return DeviceSupportService.Classify(new(true, Yoga, DeviceSupportService.Gather([backend], Yoga)));
    }

    private static string Resw(string key)
    {
        string resw = File.ReadAllText(Path.Combine(ChargingPageRecoveryActionsTests.RepoRoot(), "src", "BatteryCarePortal.App", "Strings", "en-US", "Resources.resw"));
        Match m = Regex.Match(resw, $"<data name=\"{Regex.Escape(key)}\"[^>]*><value>(.*?)</value>", RegexOptions.Singleline);
        Assert.True(m.Success, "Missing resource " + key);
        return m.Groups[1].Value;
    }

    /// <summary>Every surface that names the cause of the missing step, without and with a limit that waits.</summary>
    private static string[] Texts(DeviceSupport support, bool waiting) =>
    [
        Resw(support.TitleKey),
        Resw(OverviewPageStateModel.Build(Snap.At(60, onAc: true), support, null).SentenceKey),
        Resw(ChargingPageStateModel.Resolve(new ChargingPageStateInput { Support = support.State, DriverCause = support.DriverCause, LimitNotBack = waiting }).StatusKey),
        Resw(ChargeStatusViewStateModel.Evaluate(new ChargeStatusViewInput { SupportState = support.State, DriverCause = support.DriverCause, LimitNotBack = waiting }).ResourceKey),
        Resw("FirstRunAction" + FirstRunLogic.For(support.State, PowerPlanManagerStatus.None, support.DriverCause).Action),
    ];

    private static void AssertCheckIncomplete(DeviceSupport support)
    {
        Assert.Equal((DeviceSupportState.OneStepMissing, OneStepCause.CheckIncomplete), (support.State, support.DriverCause));
        foreach (bool waiting in new[] { false, true })
            Assert.All(Texts(support, waiting), t => Assert.DoesNotContain("nstall", t, StringComparison.Ordinal));
        Assert.All(Texts(support, false)[1..4], t => Assert.Contains("could not be completed", t, StringComparison.Ordinal));
        Assert.Contains("still has to be put back", Texts(support, true)[2], StringComparison.Ordinal);
        Assert.DoesNotContain("did not answer", Texts(support, false)[2], StringComparison.Ordinal);
    }

    [Fact]
    public void A_first_probe_that_fails_before_a_second_that_works_is_not_a_missing_driver() =>
        AssertCheckIncomplete(Check(new FakeEnergyDriver { FailNextReads = 1 }));

    [Fact]
    public void A_model_that_cannot_be_read_again_is_not_a_missing_driver() =>
        AssertCheckIncomplete(Check(new FakeEnergyDriver(), new NoModelWmi(YogaWmi())));

    [Theory]
    [InlineData(NotFound, OneStepCause.DriverMissing)]
    [InlineData(NotReady, OneStepCause.DriverNotAnswering)]
    public void The_driver_itself_says_which_cause_it_is(int error, OneStepCause cause)
    {
        DeviceSupport support = Check(new FakeEnergyDriver { FailAllWith = error });
        Assert.Equal(cause, support.DriverCause);
        Assert.Equal(cause == OneStepCause.DriverMissing, Texts(support, false)[2].Contains("not installed", StringComparison.Ordinal));
    }
}
