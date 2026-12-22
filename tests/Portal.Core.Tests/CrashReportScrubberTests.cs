using BatteryCarePortal;
using Portal.Core.Services;
using Sentry;
using Sentry.Protocol;
using Xunit;

namespace Portal.Core.Tests;

public class CrashReportScrubberTests
{
    private static readonly CrashReportRedactor Redactor = new(
        @"C:\Users\jdoe", "jdoe", "JDOE-LAPTOP", @"C:\Users\jdoe\AppData\Local\Packages\App\LocalState",
        [@"C:\Windows", @"C:\Program Files"]);

    [Fact]
    public void Configure_DisablesPiiAssembliesClientReportsAndDiskCache()
    {
        var options = new SentryOptions();
        CrashReportScrubber.Configure(
            options,
            "https://key@example.invalid/1",
            "1.0.0.0",
            "store",
            static (e, _) => e,
            static b => b);

        Assert.False(options.SendDefaultPii);
        Assert.False(options.IsEnvironmentUser);
        Assert.False(options.AutoSessionTracking);
        Assert.False(options.AttachStacktrace);
        Assert.False(options.SendClientReports);
        Assert.Equal(ReportAssembliesMode.None, options.ReportAssembliesMode);
        Assert.Equal(string.Empty, options.ServerName);
        Assert.Null(options.CacheDirectoryPath);
        Assert.True(options.DisableFileWrite);
        Assert.Equal(0, options.TracesSampleRate);
        Assert.Equal(0, options.ProfilesSampleRate);
    }

    [Fact]
    public void Redact_ClearsModulesDebugImagesUserDeviceAndUnknownContexts()
    {
        var evt = new SentryEvent
        {
            ServerName = "JDOE-LAPTOP",
            User = new SentryUser
            {
                Id = "user-1234",
                Username = "jdoe",
                Email = "jdoe@example.com",
                IpAddress = "192.168.1.42",
                Other = new Dictionary<string, string> { ["role"] = "admin" },
            },
            DebugImages =
            [
                new DebugImage { CodeFile = @"C:\Users\jdoe\App.dll", DebugFile = @"C:\Users\jdoe\App.pdb" },
            ],
        };
        evt.Modules["BatteryCarePortal.App"] = "1.0.0";
        evt.Contexts.Device.Name = "JDOE-LAPTOP";
        evt.Contexts.Device.Timezone = TimeZoneInfo.Local;
        evt.Contexts.Device.BootTime = DateTimeOffset.UtcNow;
        evt.Contexts.Device.DeviceUniqueIdentifier = "HWID-SECRET-123";
        evt.Contexts.App.Identifier = "App.Secret.Id";
        evt.Contexts.App.StartTime = DateTimeOffset.UtcNow;
        evt.Contexts.App.Hash = "deadbeef";
        evt.Contexts["culture"] = new Dictionary<string, object> { ["locale"] = "en-US" };
        evt.Contexts["custom_secret"] = "jdoe";

        CrashReportScrubber.Redact(evt, Redactor);

        Assert.Null(evt.ServerName);
        Assert.Empty(evt.Modules);
        Assert.True(evt.DebugImages is null or { Count: 0 });
        Assert.Null(evt.User.Id);
        Assert.Null(evt.User.Username);
        Assert.Null(evt.User.Email);
        Assert.Empty(evt.User.Other);
        Assert.Equal("0.0.0.0", evt.User.IpAddress);
        Assert.Null(evt.Contexts.Device.Name);
        Assert.Null(evt.Contexts.Device.Timezone);
        Assert.Null(evt.Contexts.Device.BootTime);
        Assert.Null(evt.Contexts.Device.DeviceUniqueIdentifier);
        Assert.Null(evt.Contexts.App.Identifier);
        Assert.Null(evt.Contexts.App.StartTime);
        Assert.Null(evt.Contexts.App.Hash);
        Assert.False(evt.Contexts.ContainsKey("culture"));
        Assert.False(evt.Contexts.ContainsKey("custom_secret"));
    }

    [Fact]
    public void BeforeSend_DropsWhenDisabledOrBlocked_AndClearsAttachments()
    {
        var evt = new SentryEvent { Message = new SentryMessage { Message = "safe" } };
        var hint = new SentryHint();
        hint.AddAttachment([1, 2, 3], "secret.txt");

        Assert.Null(CrashReportScrubber.BeforeSend(evt, hint, Redactor, enabled: false, blocked: false));
        Assert.Null(CrashReportScrubber.BeforeSend(evt, hint, Redactor, enabled: true, blocked: true));

        var kept = CrashReportScrubber.BeforeSend(evt, hint, Redactor, enabled: true, blocked: false);
        Assert.NotNull(kept);
        Assert.Empty(hint.Attachments);
    }

    [Fact]
    public void RedactBreadcrumb_DropsNonAppAndDisabled_AndStripsPathsAndBareFiles()
    {
        var nonApp = new Breadcrumb("clicked C:\\Users\\jdoe\\tax.pdf", "ui", category: "ui.click");
        Assert.Null(CrashReportScrubber.RedactBreadcrumb(nonApp, Redactor, enabled: true, blocked: false));

        var appCrumb = new Breadcrumb(
            "opened Photo (1).jpg in C:\\Users\\jdoe\\Docs\\return.pdf",
            "default",
            new Dictionary<string, string> { ["file"] = "secret.docx", ["path"] = @"D:\Private\budget.xlsx" },
            CrashReportScrubber.AppBreadcrumbCategory,
            BreadcrumbLevel.Info);

        Assert.Null(CrashReportScrubber.RedactBreadcrumb(appCrumb, Redactor, enabled: false, blocked: false));

        var scrubbed = CrashReportScrubber.RedactBreadcrumb(appCrumb, Redactor, enabled: true, blocked: false);
        Assert.NotNull(scrubbed);
        Assert.DoesNotContain("jdoe", scrubbed!.Message);
        Assert.DoesNotContain("Photo", scrubbed.Message);
        Assert.DoesNotContain("return", scrubbed.Message);
        Assert.Contains("<file>.jpg", scrubbed.Message);
        Assert.DoesNotContain("secret", scrubbed.Data!["file"]);
        Assert.DoesNotContain("Private", scrubbed.Data["path"]);
        Assert.DoesNotContain("budget", scrubbed.Data["path"]);
    }

    [Fact]
    public void Redact_DropsNonAppBreadcrumbsAndScrubsAppBreadcrumbsOnEvent()
    {
        var evt = new SentryEvent();
        evt.AddBreadcrumb("auto http", category: "http");
        evt.AddBreadcrumb(
            "failed on Tax (2).pdf at C:\\Users\\jdoe\\Documents\\a.txt",
            category: CrashReportScrubber.AppBreadcrumbCategory,
            data: new Dictionary<string, string> { ["target"] = "notes.md" });

        CrashReportScrubber.Redact(evt, Redactor);

        Assert.Single(evt.Breadcrumbs);
        var crumb = evt.Breadcrumbs.Single();
        Assert.Equal(CrashReportScrubber.AppBreadcrumbCategory, crumb.Category);
        Assert.DoesNotContain("Tax", crumb.Message);
        Assert.DoesNotContain("jdoe", crumb.Message);
        Assert.DoesNotContain("notes", crumb.Data!["target"]);
    }

    [Fact]
    public void Redact_ScrubsExceptionsThreadsFramesFingerprintExtraAndTags()
    {
        var evt = new SentryEvent
        {
            TransactionName = @"C:\Users\jdoe\tax.pdf",
            Logger = "JDOE-LAPTOP.Logger",
            Message = new SentryMessage
            {
                Message = "Failed opening Photo (1).jpg",
                Formatted = @"Failed opening C:\Users\jdoe\Photo (1).jpg",
                Params = ["jdoe", "secret"],
            },
            SentryExceptions =
            [
                new SentryException
                {
                    Value = @"Missing D:\Private\budget.xlsx for jdoe",
                    Module = @"C:\Users\jdoe\App.dll",
                    Mechanism = new Mechanism
                    {
                        Description = @"At \\nas01\share\doc.pdf",
                        Data = { ["path"] = @"C:\Users\jdoe\secret.txt", ["handled"] = true },
                    },
                    Stacktrace = new SentryStackTrace
                    {
                        Frames =
                        [
                            new SentryStackFrame
                            {
                                FileName = @"C:\Users\jdoe\src\Foo.cs",
                                AbsolutePath = @"C:\Users\jdoe\src\Foo.cs",
                                ContextLine = "var p = \"C:\\Users\\jdoe\\a.pdf\";",
                                Package = @"C:\Users\jdoe\App.dll",
                                PreContext = { "line1" },
                                PostContext = { "line2" },
                                Vars = { ["user"] = "jdoe" },
                            },
                        ],
                    },
                },
            ],
            SentryThreads =
            [
                new SentryThread
                {
                    Name = "jdoe-worker",
                    Stacktrace = new SentryStackTrace
                    {
                        Frames =
                        [
                            new SentryStackFrame { FileName = @"D:\Work\secret.pdf", Vars = { ["k"] = "v" } },
                        ],
                    },
                },
            ],
        };
        evt.SetFingerprint(["jdoe", "Tax (2).pdf"]);
        evt.SetExtra("file", "holiday.jpg");
        evt.SetTag("pc", "JDOE-LAPTOP");
        evt.Contexts.OperatingSystem.RawDescription = "Windows on JDOE-LAPTOP";

        CrashReportScrubber.Redact(evt, Redactor);

        Assert.DoesNotContain("jdoe", evt.TransactionName);
        Assert.DoesNotContain("JDOE-LAPTOP", evt.Logger);
        Assert.DoesNotContain("Photo", evt.Message!.Message);
        Assert.DoesNotContain("jdoe", evt.Message.Formatted);
        Assert.Null(evt.Message.Params);

        var ex = evt.SentryExceptions!.Single();
        Assert.DoesNotContain("Private", ex.Value);
        Assert.DoesNotContain("budget", ex.Value);
        Assert.DoesNotContain("jdoe", ex.Module);
        Assert.DoesNotContain("nas01", ex.Mechanism!.Description);
        Assert.DoesNotContain("jdoe", ex.Mechanism.Data["path"]?.ToString());
        Assert.Equal(true, ex.Mechanism.Data["handled"]);

        var frame = ex.Stacktrace!.Frames[0];
        Assert.DoesNotContain("jdoe", frame.FileName);
        Assert.DoesNotContain("jdoe", frame.AbsolutePath);
        Assert.DoesNotContain("jdoe", frame.ContextLine);
        Assert.DoesNotContain("jdoe", frame.Package);
        Assert.Empty(frame.PreContext);
        Assert.Empty(frame.PostContext);
        Assert.Empty(frame.Vars);

        var thread = evt.SentryThreads!.Single();
        Assert.DoesNotContain("jdoe", thread.Name);
        Assert.DoesNotContain("secret", thread.Stacktrace!.Frames[0].FileName);
        Assert.Empty(thread.Stacktrace.Frames[0].Vars);

        Assert.All(evt.Fingerprint, f =>
        {
            Assert.DoesNotContain("jdoe", f);
            Assert.DoesNotContain("Tax", f);
        });
        Assert.DoesNotContain("holiday", evt.Extra["file"]?.ToString());
        Assert.DoesNotContain("JDOE-LAPTOP", evt.Tags["pc"]);
        Assert.DoesNotContain("JDOE-LAPTOP", evt.Contexts.OperatingSystem.RawDescription);
    }

    [Fact]
    public void Redact_PreservesTypeModulePackageFingerprintAndAutoSessionTracking()
    {
        var options = new SentryOptions();
        CrashReportScrubber.Configure(
            options,
            "https://key@example.invalid/1",
            "1.0.0.0",
            "store",
            static (e, _) => e,
            static b => b);
        Assert.False(options.AutoSessionTracking);

        var evt = new SentryEvent
        {
            SentryExceptions =
            [
                new SentryException
                {
                    Type = "System.Text.Json.JsonException",
                    Value = "Bad JSON",
                    Module = "System.Text.Json",
                    Stacktrace = new SentryStackTrace
                    {
                        Frames =
                        [
                            new SentryStackFrame { Package = "Newtonsoft.Json" },
                            new SentryStackFrame { Package = "Custom.Package.Log" },
                            new SentryStackFrame { Package = @"C:\Users\jdoe\App.dll" },
                        ],
                    },
                },
            ],
        };
        evt.SetFingerprint(["{{ default }}", "custom-group"]);

        CrashReportScrubber.Redact(evt, Redactor);

        var ex = Assert.Single(evt.SentryExceptions!);
        Assert.Equal("System.Text.Json.JsonException", ex.Type);
        Assert.Equal("System.Text.Json", ex.Module);
        Assert.Equal("Newtonsoft.Json", ex.Stacktrace!.Frames[0].Package);
        Assert.Equal("Custom.Package.Log", ex.Stacktrace.Frames[1].Package);
        Assert.DoesNotContain("jdoe", ex.Stacktrace.Frames[2].Package ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["{{ default }}", "custom-group"], evt.Fingerprint);
    }
}
