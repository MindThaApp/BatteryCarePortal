using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// A state file with a broken place, in a name or in a value: either a byte that is no text (it reads as a replacement
/// character, and the rest of the file counts) or the escape "\uD800" (the file is damaged). With and without a byte order
/// mark. Each file is followed down to putting the limit back, Restore laptop defaults and top-up. Simulated laptops only.
/// </summary>
public sealed class StateFileBrokenTextTests : IDisposable
{
    public enum Mark { None, Utf8, Utf16 }

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "bcp-broken-text-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero));
    private readonly ChargeWriteLock _lock = new();
    private readonly TestBackend _backend = new(new ChargeLimitCapabilities { Kind = ChargeLimitKind.ContinuousRange, MinLimit = 50, MaxLimit = 100 }) { Limit = 90 };

    public StateFileBrokenTextTests() => Directory.CreateDirectory(_folder);

    // Only the folder this test made.
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Originals => Path.Combine(_folder, OriginalStateStore.FileName);
    private string Intents => Path.Combine(_folder, ChargeIntentStore.FileName);
    private string Settings => Path.Combine(_folder, BatterySettingsStore.FileName);

    private ChargeLimitController New() => new(_backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), _time, _lock);

    private string[] Copies(string path) => Directory.GetFiles(_folder, Path.GetFileName(path) + ".corrupt-*");

    /// <summary>The laptop had a limit of 90 %; the app's own is on at 80 %.</summary>
    private async Task<ChargeLimitController> LimitOnAsync()
    {
        ChargeLimitController controller = New();
        Assert.True((await controller.SetLimitAsync(true, 80)).Succeeded);
        return controller;
    }

    private async Task TopUpOnAsync()
    {
        Assert.True((await (await LimitOnAsync()).StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        Assert.Equal(100, _backend.Limit);
        _time.Advance(TimeSpan.FromHours(2));
    }

    /// <summary>Adds what a later version or another laptop maker may have put into the file.</summary>
    private static void Add(string path, Action<JsonObject> change)
    {
        JsonObject root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        change(root);
        File.WriteAllText(path, root.ToJsonString());
    }

    /// <summary>Puts the broken place right behind <paramref name="after"/>.</summary>
    private static void Break(string path, string after, bool escaped, Mark mark)
    {
        string text = File.ReadAllText(path);
        int at = text.IndexOf(after, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{after}' is not in {text}");
        at += after.Length;
        Encoding encoding = mark switch { Mark.Utf16 => new UnicodeEncoding(false, true), Mark.Utf8 => new UTF8Encoding(true), _ => new UTF8Encoding(false) };
        byte[] broken = escaped ? encoding.GetBytes("""\uD800""") : mark == Mark.Utf16 ? new byte[] { 0x00, 0xD8 } : new byte[] { 0xFF };
        File.WriteAllBytes(path, [.. encoding.GetPreamble(), .. encoding.GetBytes(text[..at]), .. broken, .. encoding.GetBytes(text[at..])]);
    }

    /// <summary>Each place with every byte order mark, once with a raw byte and once with the escape. The last value: what a raw byte there still allows.</summary>
    private static TheoryData<string, bool, Mark, T> Everywhere<T>(params (string After, T Raw)[] places)
    {
        var data = new TheoryData<string, bool, Mark, T>();
        foreach ((string after, T raw) in places)
            foreach (Mark mark in Enum.GetValues<Mark>())
            {
                data.Add(after, false, mark, raw);
                data.Add(after, true, mark, raw);
            }
        return data;
    }

    // The saved intent. A raw byte: "applied" (the limit comes back), "not ours" (the entry no longer names this app's own
    // limit) or "damaged" (a value that must be a date).
    public static TheoryData<string, bool, Mark, string> IntentPlaces => Everywhere(
        ("\"Later", "applied"),
        ("\"Later\":\"x", "applied"),
        ("\"UpdatedUtc", "applied"),
        ("\"TopUpUntil", "applied"),
        ("\"UpdatedUtc\":\"", "damaged"),
        ("\"Managed", "not ours"),
        ("\"BackendId\":\"test", "not ours"));

    [Theory]
    [MemberData(nameof(IntentPlaces))]
    public async Task Intent_putting_the_limit_back(string after, bool escaped, Mark mark, string raw)
    {
        await TopUpOnAsync();
        Add(Intents, r => r["Later"] = "x");
        Break(Intents, after, escaped, mark);

        ChargeActionResult result = await New().ReapplyAsync(ReapplyReason.Startup);

        string outcome = escaped ? "damaged" : raw;
        Assert.Equal(outcome switch
        {
            "applied" => ChargeActionStatus.Applied,
            "not ours" => ChargeActionStatus.NothingToDo,
            _ => ChargeActionStatus.StateFileUnavailable,
        }, result.Status);
        Assert.Equal(outcome == "applied" ? 80 : 100, _backend.Limit);
    }

    [Theory]
    [MemberData(nameof(IntentPlaces))]
    public async Task Intent_restore_works_and_keeps_only_a_damaged_file_aside(string after, bool escaped, Mark mark, string raw)
    {
        await TopUpOnAsync();
        Add(Intents, r => r["Later"] = "x");
        Break(Intents, after, escaped, mark);

        Assert.True((await New().RestoreDefaultsAsync()).Succeeded);

        Assert.Equal(90, _backend.Limit);
        Assert.Equal(escaped || raw == "damaged" ? 1 : 0, Copies(Intents).Length);
    }

    [Theory]
    [MemberData(nameof(IntentPlacesWithoutTopUp))]
    public async Task Intent_starting_a_top_up(string after, bool escaped, Mark mark, bool raw)
    {
        await LimitOnAsync();
        Add(Intents, r => r["Later"] = "x");
        Break(Intents, after, escaped, mark);

        ChargeActionResult result = await New().StartTopUpAsync(TimeSpan.FromHours(1));

        Assert.Equal(!escaped && raw, result.Succeeded);
        Assert.Equal(!escaped && raw ? 100 : 80, _backend.Limit);
        if (escaped) Assert.Equal(ChargeActionStatus.StateFileUnavailable, result.Status);
    }

    public static TheoryData<string, bool, Mark, bool> IntentPlacesWithoutTopUp => Everywhere(
        ("\"Later", true),
        ("\"Later\":\"x", true),
        ("\"UpdatedUtc", true),
        ("\"Managed", false),
        ("\"BackendId\":\"test", false));

    // The saved originals. True: this laptop's own values can still be used with a raw byte there.
    public static TheoryData<string, bool, Mark, bool> OriginalsPlaces => Everywhere(
        ("\"Later", true),
        ("\"Later\":\"x", true),
        ("\"Mode", true),
        ("\"Mode\":\"Adaptive", true),
        ("\"BackendId\":\"other", true),
        ("\"Limit", false),
        ("\"Limit\":\"90", false),
        ("\"BackendId\":\"test", false));

    private void AddToOriginals() => Add(Originals, r =>
    {
        r["Later"] = "x";
        r["Originals"]!.AsArray().Add(new JsonObject { ["BackendId"] = "other", ["Values"] = new JsonObject { ["Mode"] = "Adaptive" } });
    });

    [Theory]
    [MemberData(nameof(OriginalsPlaces))]
    public async Task Originals_putting_the_limit_back(string after, bool escaped, Mark mark, bool raw)
    {
        await TopUpOnAsync();
        AddToOriginals();
        Break(Originals, after, escaped, mark);

        ChargeActionResult result = await New().ReapplyAsync(ReapplyReason.Startup);

        bool works = !escaped && raw;
        Assert.Equal(works ? ChargeActionStatus.Applied : ChargeActionStatus.OriginalsUnavailable, result.Status);
        Assert.Equal(works ? 80 : 100, _backend.Limit);
    }

    [Theory]
    [MemberData(nameof(OriginalsPlaces))]
    public async Task Originals_restore_and_reset(string after, bool escaped, Mark mark, bool raw)
    {
        await LimitOnAsync();
        AddToOriginals();
        Break(Originals, after, escaped, mark);
        byte[] before = File.ReadAllBytes(Originals);

        // A reset has nothing to do while the file can be used, so no entry is dropped; otherwise it is refused while the limit is on.
        ChargeActionStatus reset = New().ResetAppState().Status;
        ChargeActionResult restore = await New().RestoreDefaultsAsync();

        bool works = !escaped && raw;
        Assert.Equal(works ? ChargeActionStatus.NothingToDo : ChargeActionStatus.OriginalsUnavailable, reset);
        Assert.Equal(works, restore.Succeeded);
        Assert.Equal(works ? 90 : 80, _backend.Limit);
        Assert.Equal(before, File.ReadAllBytes(Originals));
        Assert.Empty(Copies(Originals));
    }

    [Theory]
    [MemberData(nameof(OriginalsPlaces))]
    public async Task Originals_starting_a_top_up(string after, bool escaped, Mark mark, bool raw)
    {
        await LimitOnAsync();
        AddToOriginals();
        Break(Originals, after, escaped, mark);

        ChargeActionResult result = await New().StartTopUpAsync(TimeSpan.FromHours(1));

        bool works = !escaped && raw;
        Assert.Equal(works ? ChargeActionStatus.Applied : ChargeActionStatus.OriginalsUnavailable, result.Status);
        Assert.Equal(works ? 100 : 80, _backend.Limit);
    }

    // The settings. The value is not used: a raw byte there never touches the beta opt-in.
    public static TheoryData<string, bool, Mark, bool> SettingsPlaces => Everywhere(
        ("\"Later", true),
        ("\"Later\":\"x", true),
        ("\"SendCrashReports", true),
        ("\"TrayTiles", true),
        ("\"TrayTiles\":\"a", true),
        ("\"Curve", true));

    private BatterySettingsStore NewSettings() => new(_folder, _time, _ => { });

    private void SaveSettings()
    {
        NewSettings().Update(s =>
        {
            s.ConfirmBetaOptIn(_time.GetUtcNow());
            s.NotifyPlugIn = false;
            s.Limit = 70;
            s.TrayTiles = "a";
            s.SendCrashReports = true;
        });
        Add(Settings, r =>
        {
            r["Later"] = "x";
            r["HeatProtection"]!["Curve"] = 3;
        });
    }

    // As a file is read without the look at its bytes: a replacement character for a raw byte, nothing for a damaged file.
    private BatterySettings? ReadTolerantly()
    {
        try { return JsonNode.Parse(File.ReadAllText(Settings)).Deserialize<BatterySettings>()?.Normalize(); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    private static string Text(BatterySettings settings) => JsonSerializer.Serialize(settings);

    [Theory]
    [MemberData(nameof(SettingsPlaces))]
    public void Settings_only_the_crash_report_choice_is_off(string after, bool escaped, Mark mark, bool raw)
    {
        SaveSettings();
        Break(Settings, after, escaped, mark);
        byte[] before = File.ReadAllBytes(Settings);
        BatterySettings? tolerant = ReadTolerantly();
        Assert.Equal(!escaped && raw, tolerant is not null);
        BatterySettings expected = tolerant ?? new BatterySettings().Normalize();
        expected.SendCrashReports = false;

        Assert.Equal(Text(expected), Text(NewSettings().Load()));
        Assert.Equal(!escaped, NewSettings().Load().BetaOtherBrandsOptIn);
        Assert.False(NewSettings().LoadLastGood().SendCrashReports);
        Assert.False(NewSettings().LoadLastGood().NotifyPlugIn);
        Assert.Equal(StoredCrashChoice.Unreadable, NewSettings().ReadCrashChoice());

        NewSettings().Update(s => s.LowReminderPercent = 30);

        expected.LowReminderPercent = 30;
        Assert.Equal(Text(expected), Text(NewSettings().Load()));
        Assert.Equal(StoredCrashChoice.Off, NewSettings().ReadCrashChoice());
        // Only a damaged file is replaced, and then kept as it was beside the new one.
        if (escaped) Assert.Equal(before, File.ReadAllBytes(Assert.Single(Copies(Settings))));
        else Assert.Empty(Copies(Settings));
    }

    // Two places only: each write to the made-up driver waits a moment before it is read back.
    public static TheoryData<string, bool, Mark, bool> BetaPlaces => Everywhere(
        ("\"SendCrashReports", true),
        ("\"TrayTiles\":\"a", true));

    // A made-up laptop that only the beta opt-in lets the app change.
    [Theory]
    [MemberData(nameof(BetaPlaces))]
    public async Task Settings_on_a_beta_laptop_put_back_restore_and_top_up(string after, bool escaped, Mark mark, bool raw)
    {
        SaveSettings();
        // The laptop's own limit was on before the app came, so Restore has to turn it on.
        var driver = new FakeEnergyDriver { ModeWord = 1u << LenovoConservationBackend.ConservationBit };
        ChargeLimitController Laptop()
        {
            var wmi = new FakeWmiReader();
            wmi.Add("Win32_ComputerSystem", new() { ["Manufacturer"] = "LENOVO", ["SystemFamily"] = "ThinkPad T14", ["Model"] = "00XX" });
            var backend = new LenovoConservationBackend(wmi, new RecordingExecutor(), driver)
            {
                GateContext = new WriteGateContext { BetaOptIn = () => NewSettings().Load().BetaOtherBrandsOptIn },
            };
            // Found only while the opt-in can be read; a laptop that is not found is still asked below, and must refuse.
            Assert.Equal(NewSettings().Load().BetaOtherBrandsOptIn, backend.Detect());
            return new ChargeLimitController(backend, new OriginalStateStore(_folder), new ChargeIntentStore(_folder), _time, _lock);
        }
        bool LimitIsOn() => LenovoConservationBackend.IsConservationOn(driver.ModeWord);
        Assert.True((await Laptop().SetLimitAsync(true)).Succeeded);
        Assert.True((await Laptop().StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        Assert.False(LimitIsOn());
        _time.Advance(TimeSpan.FromHours(2));
        Break(Settings, after, escaped, mark);
        bool works = !escaped && raw;

        ChargeActionResult back = await Laptop().ReapplyAsync(ReapplyReason.Startup);
        Assert.Equal(works ? ChargeActionStatus.Applied : ChargeActionStatus.Refused, back.Status);
        Assert.Equal(works, LimitIsOn());

        Assert.Equal(works, (await Laptop().StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        Assert.False(LimitIsOn());

        ChargeActionResult restore = await Laptop().RestoreDefaultsAsync();
        Assert.Equal(works, restore.Succeeded);
        Assert.Equal(works, LimitIsOn());
        if (!works) Assert.Equal(WriteRefusal.BetaOff, restore.Refusal);
    }

    [Theory]
    [InlineData(Mark.None)]
    [InlineData(Mark.Utf8)]
    [InlineData(Mark.Utf16)]
    public void Settings_that_are_text_keep_the_stored_crash_report_choice(Mark mark)
    {
        Encoding encoding = mark switch { Mark.Utf16 => Encoding.Unicode, Mark.Utf8 => Encoding.UTF8, _ => new UTF8Encoding(false) };
        foreach ((string stored, StoredCrashChoice expected) in new[] { ("true", StoredCrashChoice.On), ("false", StoredCrashChoice.Off) })
        {
            // Text beyond ASCII, and a replacement character that was really written, are text.
            File.WriteAllText(Settings, "{\"SendCrashReports\":" + stored + ",\"Later\":\"\u00e9 \u96fb \U0001F600 \uFFFD\"}", encoding);

            Assert.Equal(expected, NewSettings().ReadCrashChoice());
            Assert.Equal(expected == StoredCrashChoice.On, NewSettings().Load().SendCrashReports);
        }
    }
}
