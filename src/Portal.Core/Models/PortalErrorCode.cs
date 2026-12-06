namespace BatteryCarePortal.Models;

public enum PortalErrorCode
{
    FileNotFound,
    FileInUse,
    AccessDenied,
    DiskFull,
    SettingsCorrupted,
    GpuFallback,
    BcLimitUnsupported,
}
