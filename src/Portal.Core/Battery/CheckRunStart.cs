using System.Text.Json;
using System.Text.Json.Serialization;

namespace Portal.Core.Battery;

/// <summary>
/// Check runs only: the starting values of the simulated battery, read once from <see cref="FileName"/> in the check
/// run's own data root. It sets the simulated limit, whether the limit can be read, when a limit write answers, and whether Power Plan Manager manages
/// charging. A normal start never reads the file, the app never writes it, and nothing real is ever reached through it.
/// Anything unknown or invalid gives <see cref="Default"/>.
/// </summary>
public sealed record CheckRunStart
{
    public const string FileName = "check-run-start.json";

    /// <summary>Larger files are not read.</summary>
    public const int MaxBytes = 4096;

    public const string PowerPlanManagerName = "Power Plan Manager";

    public static CheckRunStart Default { get; } = new();

    /// <summary>The simulated limit to start with, or null to keep the default (100 %).</summary>
    public int? Limit { get; init; }

    /// <summary>False: the simulated firmware does not report its limit.</summary>
    public bool LimitReadable { get; init; } = true;

    public bool PowerPlanManagerManagesCharging { get; init; }

    /// <summary>
    /// The device check finds a laptop whose limit this version cannot change: "dell-helper-only", "hp-helper-only",
    /// "lenovo-helper-only", "lenovo-read-refused" or "asus-not-reported". Null: a laptop it can change. The two Lenovo ones
    /// stand for a driver that refused while the app ran, so a controller exists and "Check again" is offered.
    /// </summary>
    public (LimitChangeBlock Block, string BackendId)? CannotChange { get; init; }

    /// <summary>When the simulated laptop answers a limit write: "now" (default), "slow" (70 s), "never", "alternating", or "never-reads-hang" (never, and reads hang from the write on).</summary>
    public FakeWriteAnswer WriteAnswer { get; init; }

    /// <summary>
    /// For "never" and "never-reads-hang" only: the simulated laptop answers a hung limit write (and its reads) after this
    /// time, so a check run can see what happens once a hang ends. Null: it never answers.
    /// </summary>
    public TimeSpan? HangEndsAfter { get; init; }

    /// <summary>The values came from a valid start file.</summary>
    public bool FromFile { get; init; }

    /// <summary>
    /// Reads the start file only when <paramref name="checkRun"/> is true (a launch the launch guard accepted as a check run
    /// with its own data root). Read-only, and never throws: a missing, locked, oversized or invalid file gives the defaults.
    /// </summary>
    public static CheckRunStart Load(bool checkRun, string? dataRoot)
    {
        if (!checkRun || string.IsNullOrWhiteSpace(dataRoot)) return Default;
        try
        {
            string path = Path.Combine(dataRoot, FileName);
            if (!File.Exists(path)) return Default;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length > MaxBytes) return Default;
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Default;
        }
    }

    /// <summary>Strict: version 1, known fields of the right type only, a limit the simulated laptop offers (50 to 100).</summary>
    public static CheckRunStart Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxBytes) return Default;
        try
        {
            StartFile? file = JsonSerializer.Deserialize<StartFile>(json, Options);
            if (file is not { Version: 1 }) return Default;
            if (file.Limit is int limit && (limit < 50 || limit > 100)) return Default;
            FakeWriteAnswer? answer = file.WriteAnswer switch
            {
                null or "now" => FakeWriteAnswer.Now,
                "slow" => FakeWriteAnswer.Slow,
                "never" => FakeWriteAnswer.Never,
                "alternating" => FakeWriteAnswer.Alternating,
                "never-reads-hang" => FakeWriteAnswer.NeverReadsHang,
                _ => null,
            };
            if (answer is null) return Default;
            (LimitChangeBlock, string)? cannotChange = file.CannotChange switch
            {
                "dell-helper-only" => (LimitChangeBlock.HelperOnly, "dell-bios-custom-charge"),
                "hp-helper-only" => (LimitChangeBlock.HelperOnly, "hp-bios-battery-care"),
                "lenovo-helper-only" => (LimitChangeBlock.HelperOnly, "lenovo-conservation"),
                "lenovo-read-refused" => (LimitChangeBlock.ReadRefused, "lenovo-conservation"),
                "asus-not-reported" => (LimitChangeBlock.NotReported, "asus-atk-charge-limit"),
                _ => null,
            };
            if (file.CannotChange is not null && cannotChange is null) return Default;
            // A hang end only for the modes that hang, and only from 1 s to 1 h.
            if (file.HangEndsAfterSeconds is int hang &&
                (hang < 1 || hang > 3600 || answer is not (FakeWriteAnswer.Never or FakeWriteAnswer.NeverReadsHang))) return Default;
            return new CheckRunStart
            {
                Limit = file.Limit,
                LimitReadable = file.LimitReadable ?? true,
                PowerPlanManagerManagesCharging = file.PowerPlanManagerManagesCharging ?? false,
                CannotChange = cannotChange,
                WriteAnswer = answer.Value,
                HangEndsAfter = file.HangEndsAfterSeconds is int seconds ? TimeSpan.FromSeconds(seconds) : null,
                FromFile = true,
            };
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            return Default;
        }
    }

    /// <summary>Sets only what the file named on the simulated battery. Never touches a real provider.</summary>
    public void ApplyTo(FakeBattery battery)
    {
        ArgumentNullException.ThrowIfNull(battery);
        if (!FromFile) return;
        if (Limit is int limit) battery.Limit = limit;
        if (!LimitReadable) battery.LimitReadable = false;
        if (PowerPlanManagerManagesCharging) battery.Backend.SimulatedOtherOwner = new OtherOwnerClaim(PowerPlanManagerName, Confirmed: true);
        bool driverRefused = CannotChange is { BackendId: "lenovo-conservation" };
        battery.Backend.SimulatedBlock = driverRefused ? null : CannotChange;
        battery.Backend.SimulatedRefusal = driverRefused ? CannotChange : null;
        if (CannotChange is { Block: LimitChangeBlock.ReadRefused }) battery.LimitReadable = false;
        battery.Backend.SimulatedWriteAnswer = WriteAnswer;
        battery.Backend.SimulatedHangEndsAfter = HangEndsAfter;
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
    };

    internal sealed record StartFile
    {
        public int? Version { get; init; }
        public int? Limit { get; init; }
        public bool? LimitReadable { get; init; }
        public bool? PowerPlanManagerManagesCharging { get; init; }
        public string? CannotChange { get; init; }
        public string? WriteAnswer { get; init; }
        public int? HangEndsAfterSeconds { get; init; }
    }
}
