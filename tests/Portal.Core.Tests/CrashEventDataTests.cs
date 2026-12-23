using System.Runtime.InteropServices;
using System.Text.Json;
using BatteryCarePortal;
using Sentry;
using Sentry.Extensibility;
using Sentry.Protocol;
using Sentry.Protocol.Envelopes;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// Events are built by the library's own processing from real exceptions. A client of our own is used, so no SDK session
/// starts; its transport sends nothing, it writes no files, and the event is taken before it would be queued.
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
    public void The_app_scrub_step_strips_the_event_data()
    {
        string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "BatteryCarePortal.App", "CrashReporting.cs"));
        int start = source.IndexOf("private static void Redact(SentryEvent evt)", StringComparison.Ordinal);
        int end = source.IndexOf("private static void RedactFrames", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        string redact = source[start..end];

        int strip = redact.IndexOf("CrashEventData.Strip(evt);", StringComparison.Ordinal);
        Assert.True(strip >= 0, "Redact does not strip the event data.");
        // The placeholder address is set after the user is reset, so it stays.
        Assert.True(redact.IndexOf("evt.User.IpAddress = \"0.0.0.0\";", StringComparison.Ordinal) > strip);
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
        var options = new SentryOptions
        {
            Dsn = "https://00000000000000000000000000000000@localhost/1",
            AutoSessionTracking = false,
            SendClientReports = false,
            IsEnvironmentUser = false,
            DisableFileWrite = true,
            Transport = new NoTransport(),
        };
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

    private static void AssertPrivateTextGone(SentryEvent evt)
    {
        var texts = Texts(evt);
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
