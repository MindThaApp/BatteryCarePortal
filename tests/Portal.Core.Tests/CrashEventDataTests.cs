using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using BatteryCarePortal;
using Portal.Core.Services;
using Sentry;
using Sentry.Extensibility;
using Sentry.Protocol;
using Sentry.Protocol.Envelopes;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Events are built by the library's own processing from real exceptions. A client of our own is used, so no SDK session
/// starts, nothing is sent and no file is written. The stripping is tested on its own, and what the app sends is tested
/// through the callbacks it registers.
/// </summary>
public sealed class CrashEventDataTests
{
    private const string PrivatePath = @"C:\Users\Nora Example\Pictures\garden.jpg";
    private const string PrivateName = "Teodor Sample";

    [Fact]
    public void Nothing_from_exception_data_leaves_with_the_event()
    {
        var evt = Capture(Failure());
        var first = evt.SentryExceptions!.First().Mechanism!;
        first.Description = PrivatePath;
        first.Meta["file"] = PrivatePath;
        AssertPrivateTextPresent(evt);
        var before = Counted(evt);

        CrashEventData.Strip(evt);

        AssertPrivateTextGone(evt);
        // What crash counting depends on is untouched.
        Assert.Equal(before, Counted(evt));
        var mechanisms = evt.SentryExceptions!.Select(e => e.Mechanism!).ToList();
        Assert.True(mechanisms.Count >= 4);
        Assert.Contains(mechanisms, m => m.Handled == false);
        Assert.All(mechanisms, m =>
        {
            Assert.Equal("HResult", Assert.Single(m.Data.Keys));
            Assert.Null(m.Description);
            Assert.Null(m.HelpLink);
            Assert.Empty(m.Meta);
        });
        Assert.Contains(mechanisms, m => Equals(m.Data["HResult"], "0x80004005"));
    }

    [Theory]
    [InlineData(@"C:\x")]
    [InlineData(0x1234)]
    [InlineData("0x1234")]
    [InlineData("0x80004005 Nora")]
    [InlineData("0x80004005\n")]
    public void Only_a_well_formed_HResult_stays(object hresult)
    {
        var exception = new InvalidOperationException("failed");
        exception.Data["HResult"] = hresult;
        var evt = Capture(exception);

        CrashEventData.Strip(evt);

        Assert.False(Assert.Single(evt.SentryExceptions!).Mechanism!.Data.ContainsKey("HResult"));
    }

    [Theory]
    [InlineData("InnerException", "InnerException")]
    [InlineData("InnerExceptions[1]", "InnerExceptions[1]")]
    [InlineData(@"C:\Users\Nora Example\garden.jpg", null)]
    [InlineData("Teodor Sample", null)]
    public void Source_stays_only_as_a_member_path(string source, string? expected)
    {
        var evt = Capture(new InvalidOperationException("failed"));
        Assert.Single(evt.SentryExceptions!).Mechanism!.Source = source;

        CrashEventData.Strip(evt);

        Assert.Equal(expected, Assert.Single(evt.SentryExceptions!).Mechanism!.Source);
    }

    [Fact]
    public void The_user_is_emptied()
    {
        var evt = Capture(new InvalidOperationException("failed"));
        evt.User.Id = PrivateName;
        evt.User.Username = PrivateName;
        evt.User.Email = "nora@example.invalid";
        evt.User.IpAddress = "203.0.113.7";
        evt.User.Other["folder"] = PrivatePath;

        CrashEventData.Strip(evt);

        Assert.Null(evt.User.Id);
        Assert.Null(evt.User.Username);
        Assert.Null(evt.User.Email);
        Assert.Null(evt.User.IpAddress);
        Assert.Empty(evt.User.Other);
        AssertPrivateTextGone(evt);
    }

    [Fact]
    public async Task What_the_app_sends_holds_no_exception_data_and_no_user()
    {
        var evt = new SentryEvent(Failure());
        evt.User.Id = PrivateName;
        evt.User.Username = PrivateName;
        evt.User.Email = "nora@example.invalid";

        var (lines, _, envelopes) = await Send(evt);

        Assert.Equal(1, envelopes);
        var texts = new List<string>();
        lines.ForEach(line => Collect(line, texts));
        AssertNoPrivateText(texts);
        var sent = Assert.Single(lines, line => line.TryGetProperty("exception", out _));
        var mechanisms = sent.GetProperty("exception").GetProperty("values").EnumerateArray()
            .Select(e => e.GetProperty("mechanism")).ToList();
        Assert.True(mechanisms.Count >= 4);
        Assert.All(mechanisms, m => Assert.StartsWith("0x", m.GetProperty("data").GetProperty("HResult").GetString()));
        Assert.Contains(mechanisms, m => m.GetProperty("data").GetProperty("HResult").GetString() == "0x80004005");
        Assert.Contains(mechanisms, m => m.TryGetProperty("handled", out var handled) && handled.ValueKind == JsonValueKind.False);
        var user = sent.GetProperty("user");
        Assert.False(user.TryGetProperty("id", out _));
        Assert.False(user.TryGetProperty("username", out _));
        Assert.False(user.TryGetProperty("email", out _));
        Assert.Equal("0.0.0.0", user.GetProperty("ip_address").GetString());
    }

    [Fact]
    public async Task Nothing_is_sent_when_the_scrub_step_throws()
    {
        var evt = new SentryEvent(Failure());
        evt.SetExtra("broken", new ThrowsOnText());

        var (_, log, envelopes) = await Send(evt);

        Assert.Equal(0, envelopes);
        // Dropped by the callback, not lost somewhere else on the way.
        Assert.Contains(log, m => m.Contains("dropped by BeforeSend", StringComparison.Ordinal));
    }

    // A small guard only: the tests above do not run the app's own setup.
    [Fact]
    public void The_app_registers_these_callbacks()
    {
        var lines = File.ReadAllLines(Path.Combine(RepoRoot(), "src", "BatteryCarePortal.App", "CrashReporting.cs"));

        Assert.Contains(lines, line => line.Trim() == "CrashCallbacks.Register(options, redactor, gate);");
    }

    private static SentryOptions Options(ITransport transport) => new()
    {
        Dsn = "https://00000000000000000000000000000000@localhost/1",
        AutoSessionTracking = false,
        SendClientReports = false,
        IsEnvironmentUser = false,
        DisableFileWrite = true,
        Transport = transport,
    };

    // Through the callbacks the app registers, to a transport that only records. No SDK session starts.
    private static async Task<(List<JsonElement> Lines, List<string> Log, int Envelopes)> Send(SentryEvent evt)
    {
        var transport = new RecordingTransport();
        var log = new RecordingLogger();
        var options = Options(transport);
        options.SendDefaultPii = false;
        options.Debug = true;
        options.DiagnosticLogger = log;
        CrashCallbacks.Register(options, CrashReportRedactor.ForThisPc(AppContext.BaseDirectory));
        using (var client = new SentryClient(options))
        {
            client.CaptureEvent(evt);
            await client.FlushAsync(TimeSpan.FromSeconds(10));
        }

        var lines = new List<JsonElement>();
        foreach (var line in transport.Envelopes.SelectMany(e => e.Split('\n', StringSplitOptions.RemoveEmptyEntries)))
        {
            using var document = JsonDocument.Parse(line);
            lines.Add(document.RootElement.Clone());
        }

        return (lines, log.Messages.ToList(), transport.Envelopes.Count);
    }

    private sealed class RecordingTransport : ITransport
    {
        public ConcurrentQueue<string> Envelopes { get; } = new();

        public async Task SendEnvelopeAsync(Envelope envelope, CancellationToken cancellationToken = default)
        {
            using var buffer = new MemoryStream();
            await envelope.SerializeAsync(buffer, null, cancellationToken);
            Envelopes.Enqueue(Encoding.UTF8.GetString(buffer.ToArray()));
        }
    }

    private sealed class RecordingLogger : IDiagnosticLogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public bool IsEnabled(SentryLevel level) => true;

        public void Log(SentryLevel logLevel, string message, Exception? exception = null, params object?[] args) =>
            Messages.Enqueue(message);
    }

    private sealed class ThrowsOnText
    {
        public override string ToString() => throw new InvalidOperationException("no text");
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "BatteryCarePortal.App"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static Exception Failure()
    {
        var inner = WithPrivateData(new InvalidOperationException("inner"));
        var outer = WithPrivateData(new COMException("outer", inner));
        var other = WithPrivateData(new ArgumentException("other"));
        var all = WithPrivateData(new AggregateException("many", outer, other));
        all.Data[Mechanism.HandledKey] = false;
        return all;
    }

    private static Exception WithPrivateData(Exception exception)
    {
        exception.Data["RestrictedDescription"] = PrivatePath;
        exception.Data["Note"] = PrivateName;
        exception.Data["Nested"] = new Dictionary<string, string> { ["file"] = PrivatePath };
        exception.HelpLink = PrivatePath;
        return exception;
    }

    private static SentryEvent Capture(Exception exception)
    {
        SentryEvent? captured = null;
        var options = Options(new NoTransport());
        options.SetBeforeSend((evt, _) =>
        {
            captured = evt;
            return null;
        });
        using var client = new SentryClient(options);
        client.CaptureEvent(new SentryEvent(exception));
        return captured ?? throw new InvalidOperationException("The event was not built.");
    }

    private static List<(bool? Handled, string Type, string? Source, bool Group, int? Id, int? Parent)> Counted(SentryEvent evt) =>
        evt.SentryExceptions!
            .Select(e => e.Mechanism!)
            .Select(m => (m.Handled, m.Type, m.Source, m.IsExceptionGroup, m.ExceptionId, m.ParentId))
            .ToList();

    private static void AssertPrivateTextPresent(SentryEvent evt)
    {
        var texts = Texts(evt);
        Assert.Contains(texts, t => t.Contains("garden", StringComparison.Ordinal));
    }

    private static void AssertPrivateTextGone(SentryEvent evt) => AssertNoPrivateText(Texts(evt));

    private static void AssertNoPrivateText(List<string> texts)
    {
        Assert.DoesNotContain(texts, t => t.Contains("Nora", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(texts, t => t.Contains("garden", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(texts, t => t.Contains(PrivateName, StringComparison.Ordinal));
    }

    // Every name and string value of the event as it would be written, unescaped.
    private static List<string> Texts(SentryEvent evt)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            evt.WriteTo(writer, null);
        }

        using var document = JsonDocument.Parse(buffer.ToArray());
        var texts = new List<string>();
        Collect(document.RootElement, texts);
        return texts;
    }

    private static void Collect(JsonElement element, List<string> texts)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    texts.Add(property.Name);
                    Collect(property.Value, texts);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item, texts);
                }

                break;
            case JsonValueKind.String:
                texts.Add(element.GetString()!);
                break;
        }
    }

    private sealed class NoTransport : ITransport
    {
        public Task SendEnvelopeAsync(Envelope envelope, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
