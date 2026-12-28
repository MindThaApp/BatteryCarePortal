using System.Diagnostics;
using Portal.Core.Battery;
using Portal.Core.Localization;
using Portal.Core.Power.Dashboard;
using Portal.Core.Theming;
using Xunit;

namespace Portal.Core.Tests;

public sealed class PerformanceRegressionTests
{
    [Fact]
    public void BatterySettings_Clone_CopiesAllFieldsAndIsolatesNestedState()
    {
        var t0 = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);
        var t1 = t0.AddHours(2);
        var t2 = t0.AddDays(3);
        var t3 = t0.AddDays(4);
        var t4 = t0.AddDays(5);

        var source = new BatterySettings
        {
            Version = 2,
            Enabled = true,
            Limit = 85,
            SailingRange = 7,
            TopUpUntil = t1,
            HeatProtection = new HeatProtectionSettings { Enabled = true, MaxTempC = 44, EndTopUpWhenHot = false },
            RemindersEnabled = false,
            LowReminderPercent = 15,
            NotifyWhenLimitReached = false,
            NotifyPlugIn = false,
            NotifyTopUpFinished = false,
            FirstRunCompletedUtc = t0,
            WhatsNewSeenVersion = "1.2.3",
            SendCrashReports = false,
            Calibration = new CalibrationProgress { Step = CalibrationStep.DischargeToLow, StartedUtc = t0, LastCompletedUtc = t2 },
            Appearance = new AppearanceSettings
            {
                Theme = ThemeChoice.Dark,
                Accent = AccentChoice.Teal,
                Material = MaterialChoice.Acrylic,
                Corners = CornerChoice.Square,
                Density = DensityChoice.Compact,
                Motion = MotionChoice.Reduced,
                TextSize = TextSizeChoice.Larger,
            },
            ScheduledTopUp = new ScheduledTopUpSettings
            {
                Enabled = true,
                Days = [DayOfWeek.Monday, DayOfWeek.Friday],
                ReadyBy = new TimeSpan(8, 30, 0),
                LeadHours = 4,
                LastTriggeredUtc = t3,
            },
            TrayTiles = "level,rate",
            Language = "de-DE",
            PendingLanguageRevert = "en-US",
            PendingLanguageRevertAt = t4,
            PendingLanguageRevertText = new LanguagePromptText
            {
                Title = "Keep?",
                Body = "Switch back?",
                Countdown = "{0}s",
                Keep = "Keep",
                GoBack = "Back",
            },
            CalibrationReminderDays = 90,
            LastCalibrationReminderUtc = t2,
            BetaOtherBrandsOptIn = true,
            BetaOptInConfirmedUtc = t0,
            OriginalHardwareState = new BackendOriginalState
            {
                BackendId = "sample-backend",
                CapturedUtc = t0,
                Values = new Dictionary<string, string>(StringComparer.Ordinal) { ["mode"] = "off" },
            },
        };

        BatterySettings clone = source.Clone();

        Assert.NotSame(source, clone);
        Assert.NotSame(source.HeatProtection, clone.HeatProtection);
        Assert.NotSame(source.Calibration, clone.Calibration);
        Assert.NotSame(source.Appearance, clone.Appearance);
        Assert.NotSame(source.ScheduledTopUp, clone.ScheduledTopUp);
        Assert.NotSame(source.ScheduledTopUp.Days, clone.ScheduledTopUp.Days);
        Assert.NotSame(source.PendingLanguageRevertText, clone.PendingLanguageRevertText);
        Assert.NotSame(source.OriginalHardwareState, clone.OriginalHardwareState);
        Assert.NotSame(source.OriginalHardwareState!.Values, clone.OriginalHardwareState!.Values);

        Assert.Equal(source.Version, clone.Version);
        Assert.Equal(source.Enabled, clone.Enabled);
        Assert.Equal(source.Limit, clone.Limit);
        Assert.Equal(source.SailingRange, clone.SailingRange);
        Assert.Equal(source.SailingLower, clone.SailingLower);
        Assert.Equal(source.TopUpUntil, clone.TopUpUntil);
        Assert.Equal(source.HeatProtection.Enabled, clone.HeatProtection.Enabled);
        Assert.Equal(source.HeatProtection.MaxTempC, clone.HeatProtection.MaxTempC);
        Assert.Equal(source.HeatProtection.EndTopUpWhenHot, clone.HeatProtection.EndTopUpWhenHot);
        Assert.Equal(source.RemindersEnabled, clone.RemindersEnabled);
        Assert.Equal(source.LowReminderPercent, clone.LowReminderPercent);
        Assert.Equal(source.NotifyWhenLimitReached, clone.NotifyWhenLimitReached);
        Assert.Equal(source.NotifyPlugIn, clone.NotifyPlugIn);
        Assert.Equal(source.NotifyTopUpFinished, clone.NotifyTopUpFinished);
        Assert.Equal(source.FirstRunCompletedUtc, clone.FirstRunCompletedUtc);
        Assert.Equal(source.WhatsNewSeenVersion, clone.WhatsNewSeenVersion);
        Assert.Equal(source.SendCrashReports, clone.SendCrashReports);
        Assert.Equal(source.Calibration.Step, clone.Calibration.Step);
        Assert.Equal(source.Calibration.StartedUtc, clone.Calibration.StartedUtc);
        Assert.Equal(source.Calibration.LastCompletedUtc, clone.Calibration.LastCompletedUtc);
        Assert.Equal(source.Appearance.Theme, clone.Appearance.Theme);
        Assert.Equal(source.Appearance.Accent, clone.Appearance.Accent);
        Assert.Equal(source.Appearance.Material, clone.Appearance.Material);
        Assert.Equal(source.Appearance.Corners, clone.Appearance.Corners);
        Assert.Equal(source.Appearance.Density, clone.Appearance.Density);
        Assert.Equal(source.Appearance.Motion, clone.Appearance.Motion);
        Assert.Equal(source.Appearance.TextSize, clone.Appearance.TextSize);
        Assert.Equal(source.ScheduledTopUp.Enabled, clone.ScheduledTopUp.Enabled);
        Assert.Equal(source.ScheduledTopUp.Days, clone.ScheduledTopUp.Days);
        Assert.Equal(source.ScheduledTopUp.ReadyBy, clone.ScheduledTopUp.ReadyBy);
        Assert.Equal(source.ScheduledTopUp.LeadHours, clone.ScheduledTopUp.LeadHours);
        Assert.Equal(source.ScheduledTopUp.LastTriggeredUtc, clone.ScheduledTopUp.LastTriggeredUtc);
        Assert.Equal(source.TrayTiles, clone.TrayTiles);
        Assert.Equal(source.Language, clone.Language);
        Assert.Equal(source.PendingLanguageRevert, clone.PendingLanguageRevert);
        Assert.Equal(source.PendingLanguageRevertAt, clone.PendingLanguageRevertAt);
        Assert.Equal(source.PendingLanguageRevertText!.Title, clone.PendingLanguageRevertText.Title);
        Assert.Equal(source.PendingLanguageRevertText.Body, clone.PendingLanguageRevertText.Body);
        Assert.Equal(source.PendingLanguageRevertText.Countdown, clone.PendingLanguageRevertText.Countdown);
        Assert.Equal(source.PendingLanguageRevertText.Keep, clone.PendingLanguageRevertText.Keep);
        Assert.Equal(source.PendingLanguageRevertText.GoBack, clone.PendingLanguageRevertText.GoBack);
        Assert.Equal(source.CalibrationReminderDays, clone.CalibrationReminderDays);
        Assert.Equal(source.LastCalibrationReminderUtc, clone.LastCalibrationReminderUtc);
        Assert.Equal(source.BetaOtherBrandsOptIn, clone.BetaOtherBrandsOptIn);
        Assert.Equal(source.BetaOptInConfirmedUtc, clone.BetaOptInConfirmedUtc);
        Assert.Equal(source.OriginalHardwareState.BackendId, clone.OriginalHardwareState.BackendId);
        Assert.Equal(source.OriginalHardwareState.CapturedUtc, clone.OriginalHardwareState.CapturedUtc);
        Assert.Equal("off", clone.OriginalHardwareState.Values["mode"]);

        // Mutate every nested container on the clone and confirm the source is unchanged.
        clone.HeatProtection.MaxTempC = 55;
        clone.Calibration.Step = CalibrationStep.ChargeToFull;
        clone.Appearance.Theme = ThemeChoice.Light;
        clone.ScheduledTopUp.Days.Add(DayOfWeek.Sunday);
        clone.PendingLanguageRevertText.Title = "Changed";
        clone.OriginalHardwareState.Values["mode"] = "on";

        Assert.Equal(44, source.HeatProtection.MaxTempC);
        Assert.Equal(CalibrationStep.DischargeToLow, source.Calibration.Step);
        Assert.Equal(ThemeChoice.Dark, source.Appearance.Theme);
        Assert.Equal(2, source.ScheduledTopUp.Days.Count);
        Assert.Equal("Keep?", source.PendingLanguageRevertText.Title);
        Assert.Equal("off", source.OriginalHardwareState.Values["mode"]);
    }

    [Fact]
    public void BatterySettings_Clone_PreservesNullOptionalObjectsAndIsFast()
    {
        var source = new BatterySettings();
        Assert.Null(source.PendingLanguageRevertText);
        Assert.Null(source.OriginalHardwareState);

        var sw = Stopwatch.StartNew();
        BatterySettings last = source;
        for (int i = 0; i < 10_000; i++)
        {
            last = source.Clone();
        }
        sw.Stop();

        Assert.Null(last.PendingLanguageRevertText);
        Assert.Null(last.OriginalHardwareState);
        Assert.Equal(source.Limit, last.Limit);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"10,000 clones took {sw.Elapsed.TotalMilliseconds:F1} ms");
    }

    [Fact]
    public void PowerHistoryBuffer_Get_ComputesStatsInSinglePassForFineAndCoarseRanges()
    {
        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var buffer = new PowerHistoryBuffer();
        for (int s = 0; s < 3600; s++)
        {
            buffer.Add(start.AddSeconds(s), 10 + (s % 20));
        }
        DateTimeOffset now = start.AddSeconds(3599);

        PowerSeries fine = buffer.Get(TimeSpan.FromMinutes(10), 120, now);
        Assert.True(fine.Points.Count > 0 && fine.Points.Count <= 120);
        Assert.Equal(10, fine.Min);
        Assert.Equal(29, fine.Max);
        // Inclusive range [2999, 3599] has 601 samples (30 full cycles of 10..29 plus one extra 29).
        Assert.Equal(11729.0 / 601.0, fine.Average, precision: 6);

        PowerSeries coarse = buffer.Get(TimeSpan.FromHours(2), 120, now);
        Assert.True(coarse.Points.Count > 0);
        Assert.True(coarse.Min <= coarse.Average && coarse.Average <= coarse.Max);

        PowerSeries empty = buffer.Get(TimeSpan.FromMinutes(5), 60, start.AddMinutes(-10));
        Assert.Empty(empty.Points);

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 200; i++)
        {
            PowerSeries series = buffer.Get(PowerHistoryBuffer.FineSpan, 180, now);
            Assert.NotEmpty(series.Points);
        }
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"200 buffer queries took {sw.Elapsed.TotalMilliseconds:F1} ms");
    }

    [Theory]
    [InlineData("20210315", 2021, 3, 15)]
    [InlineData("2021-03-15", 2021, 3, 15)]
    [InlineData("2021/03/15", 2021, 3, 15)]
    [InlineData("20210315000000.000000+000", 2021, 3, 15)]
    public void BatteryMath_ParseManufactureDate_ParsesSupportedFormats(string input, int year, int month, int day)
    {
        DateOnly? parsed = BatteryMath.ParseManufactureDate(input);
        Assert.Equal(new DateOnly(year, month, day), parsed);
    }

    [Fact]
    public void BatteryMath_ParseManufactureDate_RejectsInvalidAndRunsFast()
    {
        Assert.Null(BatteryMath.ParseManufactureDate(null));
        Assert.Null(BatteryMath.ParseManufactureDate("   "));
        Assert.Null(BatteryMath.ParseManufactureDate("19800101"));
        Assert.Null(BatteryMath.ParseManufactureDate("not-a-date"));

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 20_000; i++)
        {
            _ = BatteryMath.ParseManufactureDate("20230412000000.000000+000");
        }
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"20,000 date parses took {sw.Elapsed.TotalMilliseconds:F1} ms");
    }

    [Fact]
    public void VerifiedModels_IsVerified_MatchesWithoutExtraAllocations()
    {
        var rules = new[]
        {
            new VerifiedModelRule("sample-backend", "CONTOSO", ["Alpha", "Beta"]),
        };

        Assert.True(VerifiedModels.IsVerified(rules, "sample-backend", new DeviceIdentity("Contoso Corp", "X1", "Alpha 5", "")));
        Assert.True(VerifiedModels.IsVerified(rules, "sample-backend", new DeviceIdentity("CONTOSO", "X1", "", "Lenovo Beta 7")));
        Assert.True(VerifiedModels.IsVerified(rules, "sample-backend", new DeviceIdentity("CONTOSO", "Alpha 9", "", "")));
        Assert.False(VerifiedModels.IsVerified(rules, "sample-backend", new DeviceIdentity("CONTOSO", "Gamma 1", "", "")));
        Assert.False(VerifiedModels.IsVerified(rules, "sample-backend", new DeviceIdentity("Other", "Alpha 1", "", "")));

        var sw = Stopwatch.StartNew();
        var device = new DeviceIdentity("CONTOSO", "Gamma 1", "Gamma", "Gamma");
        for (int i = 0; i < 50_000; i++)
        {
            _ = VerifiedModels.IsVerified(rules, "sample-backend", device);
        }
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"50,000 lookups took {sw.Elapsed.TotalMilliseconds:F1} ms");
    }
}
