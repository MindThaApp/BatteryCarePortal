using Portal.Core.Services;
using Sentry;
using Sentry.Protocol;

namespace BatteryCarePortal;

/// <summary>
/// The callbacks that decide what leaves the PC with a crash report, and their registration. Only the library and the core
/// project are used, so the tests run these same callbacks.
/// </summary>
internal sealed class CrashCallbacks
{
    private readonly CrashReportRedactor _redactor;

    private readonly CrashSendGate? _gate;

    private CrashCallbacks(CrashReportRedactor redactor, CrashSendGate? gate) => (_redactor, _gate) = (redactor, gate);

    public static void Register(SentryOptions options, CrashReportRedactor redactor, CrashSendGate? gate = null)
    {
        var callbacks = new CrashCallbacks(redactor, gate);
        options.SetBeforeSend(callbacks.BeforeSend);
        options.SetBeforeBreadcrumb(callbacks.RedactBreadcrumb);
        options.SetBeforeSendTransaction(static _ => null);
        options.SetBeforeSendFeedback(static _ => null);
    }

    private SentryEvent? BeforeSend(SentryEvent evt, SentryHint hint)
    {
        if (_gate is { IsOpen: false }) return null;
        try
        {
            hint.Attachments.Clear();
            Redact(evt);
            return evt;
        }
        catch (Exception)
        {
            // Unsure what is in it: it does not go.
            return null;
        }
    }

    private Breadcrumb? RedactBreadcrumb(Breadcrumb crumb)
    {
        try
        {
            CrashReportRedactor redactor = _redactor;
            var data = crumb.Data?.ToDictionary(static p => p.Key, p => redactor.Redact(p.Value) ?? string.Empty);
            return new Breadcrumb(redactor.Redact(crumb.Message) ?? string.Empty, crumb.Type ?? "default", data, crumb.Category, crumb.Level);
        }
        catch (Exception) { return null; }
    }

    private void Redact(SentryEvent evt)
    {
        CrashReportRedactor r = _redactor;
        evt.ServerName = null;
        CrashEventData.Strip(evt);
        // A placeholder address, sent with every report. Its effect on the service is not checked yet.
        evt.User.IpAddress = "0.0.0.0";
        evt.Contexts.Device.Name = null;
        evt.Contexts.Device.Timezone = null;
        evt.Contexts.Device.BootTime = null;
        evt.Request = new SentryRequest();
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
            exception.Value = r.Redact(exception.Value);
            RedactFrames(r, exception.Stacktrace);
        }
        foreach (SentryThread thread in evt.SentryThreads ?? [])
        {
            thread.Name = r.Redact(thread.Name);
            RedactFrames(r, thread.Stacktrace);
        }
        foreach (DebugImage image in evt.DebugImages ?? [])
        {
            image.CodeFile = r.Redact(image.CodeFile);
            image.DebugFile = r.Redact(image.DebugFile);
        }
        foreach ((string key, object? value) in evt.Extra.ToList())
            evt.SetExtra(key, value?.ToString() is { } text ? r.Redact(text) : null);
        foreach ((string key, string value) in evt.Tags.ToList())
            evt.SetTag(key, r.Redact(value) ?? string.Empty);
    }

    private static void RedactFrames(CrashReportRedactor r, SentryStackTrace? stack)
    {
        foreach (SentryStackFrame frame in stack?.Frames ?? [])
        {
            frame.FileName = r.Redact(frame.FileName);
            frame.AbsolutePath = r.Redact(frame.AbsolutePath);
            frame.ContextLine = r.Redact(frame.ContextLine);
            frame.Package = r.Redact(frame.Package);
            frame.Vars.Clear();
        }
    }
}
