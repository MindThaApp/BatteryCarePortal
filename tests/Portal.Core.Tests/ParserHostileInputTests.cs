using System.Text;
using Portal.Core.Battery;
using Portal.Core.Localization;
using Portal.Core.Services;
using Portal.Core.Theming;
using Portal.Core.Tray;
using Xunit;

namespace Portal.Core.Tests;

public sealed class ParserHostileInputTests : IDisposable
{
    private readonly string _root;

    public ParserHostileInputTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "bcp-parser-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void WhatsNew_RejectsOversizedDeeplyNestedAndMalformedJson()
    {
        string oversized = "{\"version\":\"1.0\",\"cards\":[{\"title\":\"a\",\"text\":\""
            + new string('x', WhatsNewLogic.MaxJsonLength) + "\"}]}";
        string deeplyNested = new string('[', 200) + new string(']', 200);

        Assert.Null(WhatsNewLogic.Parse(null));
        Assert.Null(WhatsNewLogic.Parse(""));
        Assert.Null(WhatsNewLogic.Parse(oversized));
        Assert.Null(WhatsNewLogic.Parse(deeplyNested));
        Assert.Null(WhatsNewLogic.Parse("{\"version\":\"1.0\",\"cards\":[{\"title\":\"\0\u0007\",\"text\":\"x\"}"));
        Assert.Null(WhatsNewLogic.Parse("{\"version\":123,\"cards\":[]}"));
    }

    [Fact]
    public void CheckRunStart_RejectsOversizedNullDeeplyNestedAndOverflowInputs()
    {
        string oversized = "{\"Version\":1,\"WriteAnswer\":\"" + new string('a', CheckRunStart.MaxBytes) + "\"}";
        string deeplyNested = new string('{', 200) + new string('}', 200);

        Assert.False(CheckRunStart.Parse(null!).FromFile);
        Assert.False(CheckRunStart.Parse("").FromFile);
        Assert.False(CheckRunStart.Parse(oversized).FromFile);
        Assert.False(CheckRunStart.Parse(deeplyNested).FromFile);
        Assert.False(CheckRunStart.Parse("{\"Version\":1,\"Limit\":999999999999999999999}").FromFile);
        Assert.False(CheckRunStart.Parse("{\"Version\":1,\"HangEndsAfterSeconds\":2147483648,\"WriteAnswer\":\"never\"}").FromFile);
        Assert.False(CheckRunStart.Parse("{\"Version\":1,\"Limit\":80\0}").FromFile);
    }

    [Fact]
    public void WelcomeCapture_ClampsHostileValuesAndRejectsOversizedFiles()
    {
        string oversized = "{\"step\":2,\"theme\":\"Dark\",\"pad\":\"" + new string('x', WelcomeCapture.MaxJsonBytes) + "\"}";
        string deeplyNested = new string('{', 200) + new string('}', 200);

        Assert.Equal(new WelcomeCaptureOptions(1, null, 1.0), WelcomeCapture.Parse(oversized));
        Assert.Equal(new WelcomeCaptureOptions(1, null, 1.0), WelcomeCapture.Parse(deeplyNested));
        Assert.Equal(new WelcomeCaptureOptions(1, null, 1.0), WelcomeCapture.Parse("{\"step\":-2147483648,\"textScale\":1e309}"));
        Assert.Equal(new WelcomeCaptureOptions(3, null, 1.0), WelcomeCapture.Parse("{\"step\":2147483647,\"textScale\":-1e308}"));
        Assert.Equal(new WelcomeCaptureOptions(1, null, 1.0), WelcomeCapture.Parse("{\"step\":2,\"theme\":\"Dark\""));

        File.WriteAllText(Path.Combine(_root, WelcomeCapture.FlagFile), string.Empty);
        using (var stream = new FileStream(Path.Combine(_root, WelcomeCapture.JsonFile), FileMode.Create, FileAccess.Write))
        {
            stream.SetLength(WelcomeCapture.MaxJsonBytes + 1);
        }
        Assert.Equal(new WelcomeCaptureOptions(1, null, 1.0), WelcomeCapture.Read(_root, fakeMode: true));
    }

    [Fact]
    public void TrayTileLayout_HandlesHugeUnknownSpamAndControlChars()
    {
        var sb = new StringBuilder();
        sb.Append("limit,");
        for (int i = 0; i < 50_000; i++) sb.Append("unknown,");
        sb.Append("-heat,\0\r\n,---,battery,limit,topup,health");

        TrayTileLayout layout = TrayTileLayout.Parse(sb.ToString());
        Assert.Equal(TrayTileLayout.DefaultOrder.Length, layout.Items.Count);
        Assert.Equal("limit,-heat,battery,topup,health", layout.Serialize());

        TrayTileLayout dashes = TrayTileLayout.Parse(new string('-', 100_000));
        Assert.Equal("battery,limit,topup,heat,health", dashes.Serialize());
    }

    [Fact]
    public void LaunchGuard_RejectsNonFiniteExitAfterNullArgsAndHostilePaths()
    {
        LaunchOptions nonFinite = LaunchGuard.Parse(
            ["--exit-after=Infinity", "--data-root=C:\\checks\\run1"],
            _ => null);
        Assert.Null(nonFinite.ExitAfterSeconds);
        Assert.True(nonFinite.CheckRun);

        LaunchOptions overflow = LaunchGuard.Parse(
            ["--exit-after=1e999", "--data-root=C:\\checks\\run1"],
            _ => null);
        Assert.Null(overflow.ExitAfterSeconds);

        LaunchOptions nan = LaunchGuard.Parse(
            ["--exit-after=NaN", "--data-root=C:\\checks\\run1"],
            _ => null);
        Assert.Null(nan.ExitAfterSeconds);

        LaunchOptions withNull = LaunchGuard.Parse(
            [null!, "--offscreen", "--exit-after=5.5"],
            _ => null);
        Assert.True(withNull.OffScreen);
        Assert.Equal(5.5, withNull.ExitAfterSeconds);

        Assert.Null(LaunchGuard.DriveLetterPath("C:\\bad\0path"));
        Assert.Null(LaunchGuard.DriveLetterPath(@"\\?\GLOBALROOT\Device\HarddiskVolume1"));
        Assert.Null(LaunchGuard.DriveLetterPath(@"\\server\share\folder"));
        Assert.Null(LaunchGuard.DriveLetterPath("C:"));
    }

    [Fact]
    public void LanguageList_RejectsHugeMalformedAndControlCharTags()
    {
        string huge = new string('-', 50_000);
        Assert.Null(LanguageList.Match(huge, SupportedLanguages.All));
        Assert.Null(LanguageList.Match("en-" + new string('x', 500), SupportedLanguages.All));
        Assert.Null(LanguageList.Match("en\0US", SupportedLanguages.All));
        Assert.Null(LanguageList.Match("\u0001\u0002", SupportedLanguages.All));
    }

    [Fact]
    public void RgbAndProTrial_RejectHostileInputs()
    {
        Assert.False(Rgb.TryParse(null, out _));
        Assert.False(Rgb.TryParse("", out _));
        Assert.False(Rgb.TryParse(new string('#', 100_000), out _));
        Assert.False(Rgb.TryParse("#12345\0", out _));
        Assert.False(Rgb.TryParse("# 12345", out _));
        Assert.False(Rgb.TryParse("-11223", out _));
        Assert.False(Rgb.TryParse("GGGGGG", out _));

        Assert.Null(ProTrialRecord.Parse(null));
        Assert.Null(ProTrialRecord.Parse(""));
        Assert.Null(ProTrialRecord.Parse(new string('9', 10_000)));
        Assert.Null(ProTrialRecord.Parse("2026-13-45T99:99:99.0000000Z"));
        Assert.Null(ProTrialRecord.Parse("2026-01-01T00:00:00Z\0"));
    }

    [Fact]
    public void PowerPlanManagerProbe_TreatsOversizedAndDeeplyNestedBackupsAsUnreadable()
    {
        string oversized = Path.Combine(_root, "oversized.json");
        using (var stream = new FileStream(oversized, FileMode.Create, FileAccess.Write))
        {
            stream.SetLength(PowerPlanManagerProbe.MaxBackupBytes + 1);
        }
        Assert.Equal(PowerPlanManagerChargeControl.Unreadable, PowerPlanManagerProbe.ReadChargeControl(oversized));

        string nested = Path.Combine(_root, "nested.json");
        File.WriteAllText(nested, new string('{', 150) + new string('}', 150));
        Assert.Equal(PowerPlanManagerChargeControl.Unreadable, PowerPlanManagerProbe.ReadChargeControl(nested));

        string truncated = Path.Combine(_root, "truncated.json");
        File.WriteAllText(truncated, "{\"LocalSettings\":{\"BatterySettings\":\"{\\\"Enabled\\\":");
        Assert.Equal(PowerPlanManagerChargeControl.Unreadable, PowerPlanManagerProbe.ReadChargeControl(truncated));
    }

    [Fact]
    public void AtomicJsonFile_RejectsOversizedNonFiniteVersionAndDeeplyNestedFiles()
    {
        string oversized = Path.Combine(_root, "state-huge.json");
        using (var stream = new FileStream(oversized, FileMode.Create, FileAccess.Write))
        {
            stream.SetLength(AtomicJsonFile.MaxStateFileBytes + 1);
        }
        Assert.Equal(AtomicJsonFile.ReadStatus.Damaged, AtomicJsonFile.TryRead<ChargeIntent>(oversized, out _));

        string badVersion = Path.Combine(_root, "state-overflow-version.json");
        File.WriteAllText(badVersion, "{\"Version\":1e999}");
        Assert.Equal(AtomicJsonFile.ReadStatus.Damaged, AtomicJsonFile.TryRead<ChargeIntent>(badVersion, out _));

        string deeplyNested = Path.Combine(_root, "state-nested.json");
        File.WriteAllText(deeplyNested, "{\"Version\":1,\"X\":" + new string('[', 200) + new string(']', 200) + "}");
        Assert.Equal(AtomicJsonFile.ReadStatus.Damaged, AtomicJsonFile.TryRead<ChargeIntent>(deeplyNested, out _));

        string invalidUtf8 = Path.Combine(_root, "state-utf8.json");
        File.WriteAllBytes(invalidUtf8, [0x7B, 0xFF, 0xFE, 0x7D]);
        Assert.Equal(AtomicJsonFile.ReadStatus.Damaged, AtomicJsonFile.TryRead<ChargeIntent>(invalidUtf8, out _));
    }

    [Fact]
    public void BatteryHistoryLogger_SkipsOutOfRangeUnixSecondsAndRejectsOversizedHealthFile()
    {
        var logger = new BatteryHistoryLogger(_root);
        Directory.CreateDirectory(logger.Folder);

        var day = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        string dayFile = Path.Combine(logger.Folder, "2026-05-01.jsonl");
        File.WriteAllText(dayFile,
            "{\"t\":9999999999999999999,\"p\":50}\n"
            + "{\"t\":-9999999999999999999,\"p\":50}\n"
            + "not-json\0\n"
            + $"{{\"t\":{day.ToUnixTimeSeconds()},\"p\":77,\"c\":false,\"ac\":true}}\n");

        HistoryReading<BatteryHistoryEntry> reading = logger.ReadChecked(day.AddHours(-1), day.AddHours(1));
        Assert.False(reading.Unread);
        Assert.Single(reading.Items);
        Assert.Equal(77, reading.Items[0].Percent);

        string healthFile = Path.Combine(logger.Folder, "health-trend.json");
        using (var stream = new FileStream(healthFile, FileMode.Create, FileAccess.Write))
        {
            stream.SetLength(BatteryHistoryLogger.MaxHealthFileBytes + 1);
        }
        HistoryReading<BatteryHealthPoint> health = logger.ReadHealthTrendChecked();
        Assert.True(health.Unread);
        Assert.Empty(health.Items);
    }

    [Fact]
    public void CrashReportRedactor_HandlesHugeInputsWithoutHanging()
    {
        var redactor = new CrashReportRedactor(@"C:\Users\sample", "sample", "SAMPLE-PC");

        string emailLike = new string('a', 50_000) + "!";
        Assert.Equal(emailLike, CrashReportRedactor.RedactNetwork(emailLike));

        string quotedLike = "\"" + new string('a', 20_000) + ".docx";
        Assert.EndsWith(CrashReportRedactor.FileToken + ".docx", redactor.Redact(quotedLike));

        string nullAndControl = "err\0\u0007 at " + @"C:\Users\sample\notes.txt";
        string redacted = redactor.Redact(nullAndControl);
        Assert.DoesNotContain("sample", redacted, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnergyMeterReader_RejectsNullClampsLengthAndRoundsOddNameSizes()
    {
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var parseV1 = typeof(EnergyMeterReader).GetMethod("ParseV1Name", flags)!;
        var parseV2 = typeof(EnergyMeterReader).GetMethod("ParseV2Channels", flags)!;

        Assert.Equal("Meter", (string)parseV1.Invoke(null, [null!, 100])!);
        Assert.Empty((string[])parseV2.Invoke(null, [null!, 100])!);

        // length > data.Length must clamp safely instead of throwing ArgumentOutOfRangeException.
        var v1Data = new byte[75];
        BitConverter.GetBytes((ushort)3).CopyTo(v1Data, 70);
        v1Data[72] = (byte)'A';
        v1Data[73] = 0;
        v1Data[74] = 0xFF;
        Assert.Equal("A", (string)parseV1.Invoke(null, [v1Data, 500])!);

        var v2Data = new byte[77];
        BitConverter.GetBytes((ushort)1).CopyTo(v2Data, 66);
        BitConverter.GetBytes((ushort)3).CopyTo(v2Data, 72);
        v2Data[74] = (byte)'B';
        v2Data[75] = 0;
        v2Data[76] = 0xFF;
        Assert.Equal(["B"], (string[])parseV2.Invoke(null, [v2Data, 500])!);
    }

    [Fact]
    public void BatteryHistoryLogger_RecordLeavesOversizedHealthFileUntouchedAndReadStopsAtMaxDate()
    {
        var now = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var logger = new BatteryHistoryLogger(_root, new ManualTimeProvider(now));
        Directory.CreateDirectory(logger.Folder);

        string healthFile = Path.Combine(logger.Folder, "health-trend.json");
        using (var stream = new FileStream(healthFile, FileMode.Create, FileAccess.Write))
        {
            stream.SetLength(BatteryHistoryLogger.MaxHealthFileBytes + 1);
        }
        long sizeBefore = new FileInfo(healthFile).Length;

        logger.Record(Snap.At(60, onAc: true) with { HealthPercent = 90.0 });
        Assert.Equal(sizeBefore, new FileInfo(healthFile).Length);

        // DateOnly.MaxValue must terminate without throwing ArgumentOutOfRangeException on AddDays(1).
        HistoryReading<BatteryHistoryEntry> maxRange = logger.ReadChecked(DateTimeOffset.MaxValue.AddDays(-1), DateTimeOffset.MaxValue);
        Assert.Empty(maxRange.Items);
    }
}
