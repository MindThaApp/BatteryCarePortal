using System.Collections;
using Portal.Core.Services;
using Sentry;
using Sentry.Protocol;

namespace BatteryCarePortal;

/// <summary>
/// Configures Sentry options and scrubs crash events and breadcrumbs via <see cref="CrashReportRedactor"/> before anything leaves the PC.
/// </summary>
internal static class CrashReportScrubber
{
    public const string AppBreadcrumbCategory = "app";

    // Contexts that carry no personal or machine-identifying metadata.
    private static readonly HashSet<string> KeptContexts = new(StringComparer.Ordinal)
    {
        "os",
        "runtime",
        "device",
        "app",
    };

    public static void Configure(
        SentryOptions options,
        string dsn,
        string release,
        string environment,
        Func<SentryEvent, SentryHint, SentryEvent?> beforeSend,
        Func<Breadcrumb, Breadcrumb?> beforeBreadcrumb)
    {
        options.Dsn = dsn;
        options.Debug = false;
        options.SendDefaultPii = false;
        options.IsEnvironmentUser = false;
        options.ServerName = string.Empty;
        options.IsGlobalModeEnabled = true;
        options.AutoSessionTracking = false;
        options.Release = release;
        options.Environment = environment;
        options.AttachStacktrace = false;
        options.SendClientReports = false;
        options.ReportAssembliesMode = ReportAssembliesMode.None;
        options.MaxBreadcrumbs = 30;
        options.TracesSampleRate = 0;
        options.ProfilesSampleRate = 0;
        options.CacheDirectoryPath = null;
        options.DisableFileWrite = true;
        options.ShutdownTimeout = TimeSpan.FromSeconds(2);
        // Unobserved task exceptions are captured by our own handler, as handled.
        options.DisableUnobservedTaskExceptionCapture();
        options.SetBeforeSend(beforeSend);
        options.SetBeforeBreadcrumb(beforeBreadcrumb);
        options.SetBeforeSendTransaction(static _ => null);
        options.SetBeforeSendFeedback(static _ => null);
    }

    public static SentryEvent? BeforeSend(SentryEvent evt, SentryHint hint, CrashReportRedactor redactor, bool enabled, bool blocked)
    {
        if (!enabled || blocked) return null;
        try
        {
            hint.Attachments.Clear();
            Redact(evt, redactor);
            return evt;
        }
        catch (Exception)
        {
            // Unsure what is in it: it does not go.
            return null;
        }
    }

    public static Breadcrumb? RedactBreadcrumb(Breadcrumb? crumb, CrashReportRedactor redactor, bool enabled, bool blocked)
    {
        if (!enabled || blocked || crumb is null) return null;
        if (!string.Equals(crumb.Category, AppBreadcrumbCategory, StringComparison.Ordinal)) return null;
        try
        {
            Dictionary<string, string>? data = null;
            if (crumb.Data is { Count: > 0 })
            {
                data = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach ((string key, string value) in crumb.Data)
                    data[redactor.Redact(key) ?? string.Empty] = redactor.Redact(value) ?? string.Empty;
            }
            return new Breadcrumb(
                redactor.Redact(crumb.Message) ?? string.Empty,
                string.IsNullOrWhiteSpace(crumb.Type) ? "default" : redactor.Redact(crumb.Type) ?? "default",
                data,
                AppBreadcrumbCategory,
                crumb.Level);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void Redact(SentryEvent evt, CrashReportRedactor r)
    {
        evt.ServerName = null;
        evt.User = new SentryUser
        {
            // An explicit placeholder stops the server inferring a location from the sending connection.
            IpAddress = "0.0.0.0",
        };
        evt.Modules.Clear();
        evt.DebugImages?.Clear();
        evt.Contexts.Device.Name = null;
        evt.Contexts.Device.Timezone = null;
        evt.Contexts.Device.BootTime = null;
        evt.Contexts.Device.DeviceUniqueIdentifier = null;
        evt.Contexts.OperatingSystem.RawDescription = r.Redact(evt.Contexts.OperatingSystem.RawDescription);
        if (evt.Contexts.App is { } app)
        {
            app.Identifier = null;
            app.StartTime = null;
            app.Hash = null;
            app.BuildType = null;
            app.Name = r.Redact(app.Name);
        }
        foreach (string key in evt.Contexts.Keys.Where(k => !KeptContexts.Contains(k)).ToList())
            evt.Contexts.Remove(key);

        evt.Request = new SentryRequest();
        if (evt.Fingerprint is { Count: > 0 } fingerprint)
            evt.SetFingerprint(fingerprint.Select(f => r.Redact(f) ?? string.Empty));

        if (evt.Breadcrumbs is ICollection<Breadcrumb> crumbs)
        {
            var kept = crumbs
                .Select(b => RedactBreadcrumb(b, r, enabled: true, blocked: false))
                .Where(static b => b is not null)
                .Cast<Breadcrumb>()
                .ToList();
            crumbs.Clear();
            foreach (Breadcrumb b in kept) crumbs.Add(b);
        }

        evt.TransactionName = r.Redact(evt.TransactionName);
        evt.Logger = r.Redact(evt.Logger);
        if (evt.Message is { } message)
        {
            message.Message = r.Redact(message.Message);
            message.Formatted = r.Redact(message.Formatted);
            message.Params = null;
        }

        foreach (SentryException exception in evt.SentryExceptions ?? [])
        {
            exception.Type = r.RedactPathsAndNames(exception.Type);
            exception.Value = r.Redact(exception.Value);
            exception.Module = r.RedactPathsAndNames(exception.Module);
            if (exception.Mechanism is { } mechanism)
            {
                mechanism.Description = r.Redact(mechanism.Description);
                RedactDictionary(mechanism.Data, r);
            }
            RedactFrames(r, exception.Stacktrace);
        }
        foreach (SentryThread thread in evt.SentryThreads ?? [])
        {
            thread.Name = r.Redact(thread.Name);
            RedactFrames(r, thread.Stacktrace);
        }
        foreach ((string key, object? value) in evt.Extra.ToList())
            evt.SetExtra(key, value?.ToString() is { } text ? r.Redact(text) : null);
        foreach ((string key, string value) in evt.Tags.ToList())
            evt.SetTag(key, r.Redact(value) ?? string.Empty);
    }

    private static void RedactDictionary(IDictionary<string, object>? data, CrashReportRedactor r)
    {
        if (data is null) return;
        foreach (string key in data.Keys.ToList())
        {
            switch (data[key])
            {
                case string text:
                    data[key] = r.Redact(text) ?? string.Empty;
                    break;
                case bool or int or long or uint or ulong or short or ushort or byte or sbyte or double or float or decimal:
                    break;
                case IDictionary<string, object> nested:
                    RedactDictionary(nested, r);
                    break;
                case IEnumerable list:
                    data[key] = list.Cast<object?>().Select(item => item is null ? null : r.Redact(item.ToString())).ToList();
                    break;
                default:
                    data[key] = r.Redact(data[key].ToString()) ?? string.Empty;
                    break;
            }
        }
    }

    private static void RedactFrames(CrashReportRedactor r, SentryStackTrace? stack)
    {
        foreach (SentryStackFrame frame in stack?.Frames ?? [])
        {
            frame.FileName = r.Redact(frame.FileName);
            frame.AbsolutePath = r.Redact(frame.AbsolutePath);
            frame.ContextLine = r.Redact(frame.ContextLine);
            frame.Package = r.RedactPathsAndNames(frame.Package);
            frame.PreContext.Clear();
            frame.PostContext.Clear();
            frame.Vars.Clear();
        }
    }
}
