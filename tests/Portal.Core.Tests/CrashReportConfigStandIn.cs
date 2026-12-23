namespace BatteryCarePortal;

// The app generates this class at build time. The tests use an address that cannot be reached; their transport takes its place.
internal static class CrashReportConfig
{
    public const string Dsn = "https://00000000000000000000000000000000@localhost.invalid/1";
    public const string Channel = "dev";
}
