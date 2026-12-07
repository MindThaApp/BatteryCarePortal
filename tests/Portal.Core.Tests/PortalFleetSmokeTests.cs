using BatteryCarePortal.Models;
using BatteryCarePortal.Services;
using Portal.Core.Battery;
using Portal.Core.Power;
using Xunit;

namespace Portal.Core.Tests;

public sealed class PortalFleetSmokeTests
{
    [Fact]
    public void PortalAppSettings_Defaults_AreValid()
    {
        var settings = new PortalAppSettings();

        Assert.False(settings.EnableChargeLimit);
        Assert.Equal(80, settings.DefaultChargeLimit);
        Assert.Equal(20, settings.LowBatteryLevel);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(20, 20)]
    [InlineData(75, 75)]
    [InlineData(100, 100)]
    [InlineData(150, 100)]
    public void PortalAppSettings_DefaultChargeLimit_ClampsToValidRange(int input, int expected)
    {
        var settings = new PortalAppSettings { DefaultChargeLimit = input };

        Assert.Equal(expected, settings.DefaultChargeLimit);
    }

    [Theory]
    [InlineData(-5, 5)]
    [InlineData(5, 5)]
    [InlineData(25, 25)]
    [InlineData(50, 50)]
    [InlineData(90, 50)]
    public void PortalAppSettings_LowBatteryLevel_ClampsToValidRange(int input, int expected)
    {
        var settings = new PortalAppSettings { LowBatteryLevel = input };

        Assert.Equal(expected, settings.LowBatteryLevel);
    }

    [Fact]
    public void PortalAppSettings_EnableChargeLimit_RoundTrips()
    {
        var settings = new PortalAppSettings { EnableChargeLimit = true };

        Assert.True(settings.EnableChargeLimit);
    }

    [Fact]
    public void BatterySettings_Defaults_AreValid()
    {
        var settings = new BatterySettings();

        Assert.False(settings.Enabled);
        Assert.Equal(80, settings.Limit);
        Assert.Equal(5, settings.SailingRange);
        Assert.Equal(75, settings.SailingLower);
        Assert.True(settings.RemindersEnabled);
        Assert.Equal(20, settings.LowReminderPercent);
        Assert.True(settings.SendCrashReports);
        Assert.Equal(0, settings.CalibrationReminderDays);
        Assert.False(settings.BetaOtherBrandsOptIn);
        Assert.Null(settings.BetaOptInConfirmedUtc);
        Assert.Equal(40, settings.HeatProtection.MaxTempC);
        Assert.Equal(3, settings.ScheduledTopUp.LeadHours);
    }

    [Fact]
    public void BatterySettings_Normalize_ClampsAllBoundsAndBetaInvariant()
    {
        var settings = new BatterySettings
        {
            Limit = 120,
            SailingRange = 99,
            LowReminderPercent = 99,
            CalibrationReminderDays = 3,
            BetaOtherBrandsOptIn = true,
            BetaOptInConfirmedUtc = null,
            HeatProtection = new HeatProtectionSettings { MaxTempC = 100 },
            ScheduledTopUp = new ScheduledTopUpSettings { LeadHours = 24 },
        }.Normalize();

        Assert.Equal(BatterySettings.MaxLimit, settings.Limit);
        Assert.Equal(BatterySettings.MaxSailingRange, settings.SailingRange);
        Assert.Equal(50, settings.LowReminderPercent);
        Assert.Equal(7, settings.CalibrationReminderDays);
        Assert.False(settings.BetaOtherBrandsOptIn);
        Assert.Null(settings.BetaOptInConfirmedUtc);
        Assert.Equal(60, settings.HeatProtection.MaxTempC);
        Assert.Equal(12, settings.ScheduledTopUp.LeadHours);

        var confirmedAt = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        settings.ConfirmBetaOptIn(confirmedAt);
        settings.Normalize();
        Assert.True(settings.BetaOtherBrandsOptIn);
        Assert.Equal(confirmedAt, settings.BetaOptInConfirmedUtc);

        settings.TurnOffBetaOptIn();
        Assert.False(settings.BetaOtherBrandsOptIn);
        Assert.Null(settings.BetaOptInConfirmedUtc);
    }

    [Fact]
    public void PowerModelSettings_Normalize_ClampsInvalidValues()
    {
        var settings = new PowerModelSettings
        {
            PsuRatedWatts = 50,
            PsuLevel = (EightyPlusLevel)999,
            Calibration = new PowerCalibration
            {
                Scale = double.NaN,
                BaselineOffsetW = 500,
                Samples = -3,
            },
        }.Normalize();

        Assert.Equal(PowerModelSettings.MinPsuWatts, settings.PsuRatedWatts);
        Assert.Equal(EightyPlusLevel.Gold, settings.PsuLevel);
        Assert.Equal(1.0, settings.Calibration.Scale);
        Assert.Equal(60, settings.Calibration.BaselineOffsetW);
        Assert.Equal(0, settings.Calibration.Samples);
        Assert.False(settings.Calibration.IsLearned);
    }

    [Fact]
    public void PortalErrorCode_ContainsExpectedUniqueValues()
    {
        PortalErrorCode[] values = Enum.GetValues<PortalErrorCode>();

        Assert.Equal(7, values.Length);
        Assert.Equal(values.Length, values.Distinct().Count());
        Assert.Contains(PortalErrorCode.FileNotFound, values);
        Assert.Contains(PortalErrorCode.FileInUse, values);
        Assert.Contains(PortalErrorCode.AccessDenied, values);
        Assert.Contains(PortalErrorCode.DiskFull, values);
        Assert.Contains(PortalErrorCode.SettingsCorrupted, values);
        Assert.Contains(PortalErrorCode.GpuFallback, values);
        Assert.Contains(PortalErrorCode.BcLimitUnsupported, values);
    }
}