using BatteryCarePortal.Models;
using Portal.Core.Battery;

namespace Portal.Core.Services;

/// <summary>
/// Maps an exception to a localized, honest cause-and-action description using existing
/// <c>Error_*</c> resource keys so pages never show raw <c>Exception.Message</c> text.
/// </summary>
public static class ErrorWording
{
    public static PortalErrorCode? Classify(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        ex = Unwrap(ex);

        if (ex is StateFileProtectedException protectedFile && protectedFile.Status == AtomicJsonFile.ReadStatus.Locked)
            return PortalErrorCode.FileInUse;

        if (ex is UnauthorizedAccessException)
            return PortalErrorCode.AccessDenied;

        if (ex is FileNotFoundException or DirectoryNotFoundException)
            return PortalErrorCode.FileNotFound;

        int hr = ex.HResult;
        if (hr is unchecked((int)0x80070070) or unchecked((int)0x80070027) or 28)
            return PortalErrorCode.DiskFull;

        if (hr is unchecked((int)0x80070020) or unchecked((int)0x80070021))
            return PortalErrorCode.FileInUse;

        if (hr == unchecked((int)0x80070005))
            return PortalErrorCode.AccessDenied;

        if (hr is unchecked((int)0x80070002) or unchecked((int)0x80070003))
            return PortalErrorCode.FileNotFound;

        return null;
    }

    public static (string MessageKey, string RecoveryKey)? ResourceKeys(PortalErrorCode code) => code switch
    {
        PortalErrorCode.DiskFull => ("Error_DiskFull_Message", "Error_DiskFull_Recovery"),
        PortalErrorCode.FileInUse => ("Error_FileInUse_Message", "Error_FileInUse_Recovery"),
        PortalErrorCode.AccessDenied => ("Error_AccessDenied_Message", "Error_AccessDenied_Recovery"),
        PortalErrorCode.FileNotFound => ("Error_FileNotFound_Message", "Error_FileNotFound_Recovery"),
        _ => null,
    };

    public static string Describe(Exception ex, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(ex);
        ArgumentNullException.ThrowIfNull(localize);
        ex = Unwrap(ex);

        if (ex is StateFileProtectedException { Status: AtomicJsonFile.ReadStatus.Newer })
            return localize("CrashDisabledNewer");

        if (Classify(ex) is { } code && ResourceKeys(code) is { } keys)
            return $"{localize(keys.MessageKey)} {localize(keys.RecoveryKey)}";

        return $"({ex.GetType().Name} 0x{ex.HResult:X8})";
    }

    private static Exception Unwrap(Exception ex)
    {
        while (ex is AggregateException { InnerExceptions.Count: 1 } agg)
            ex = agg.InnerExceptions[0];
        return ex;
    }
}
