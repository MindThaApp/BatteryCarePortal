using BatteryCarePortal.Models;
using Portal.Core.Battery;
using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

public sealed class ErrorWordingTests
{
    private static readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal)
    {
        ["Error_DiskFull_Message"] = "Not enough space.",
        ["Error_DiskFull_Recovery"] = "Free up disk space.",
        ["Error_FileInUse_Message"] = "File is in use.",
        ["Error_FileInUse_Recovery"] = "Close the other app and try again.",
        ["Error_AccessDenied_Message"] = "Access denied.",
        ["Error_AccessDenied_Recovery"] = "Check folder permissions.",
        ["Error_FileNotFound_Message"] = "File not found.",
        ["Error_FileNotFound_Recovery"] = "Check the location.",
        ["CrashDisabledNewer"] = "Saved by a newer version. Update the app.",
    };

    private static string Localize(string key) => Texts.TryGetValue(key, out string? value) ? value : key;

    [Theory]
    [InlineData(unchecked((int)0x80070070))]
    [InlineData(unchecked((int)0x80070027))]
    [InlineData(28)]
    public void Disk_full_hresult_maps_to_disk_full(int hresult)
    {
        var ex = new IOException("raw internal disk full path C:\\Users\\Secret") { HResult = hresult };
        Assert.Equal(PortalErrorCode.DiskFull, ErrorWording.Classify(ex));
        string text = ErrorWording.Describe(ex, Localize);
        Assert.Equal("Not enough space. Free up disk space.", text);
        Assert.DoesNotContain("Secret", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(unchecked((int)0x80070020))]
    [InlineData(unchecked((int)0x80070021))]
    public void Sharing_and_lock_violations_map_to_file_in_use(int hresult)
    {
        var ex = new IOException("raw lock text") { HResult = hresult };
        Assert.Equal(PortalErrorCode.FileInUse, ErrorWording.Classify(ex));
        Assert.Equal("File is in use. Close the other app and try again.", ErrorWording.Describe(ex, Localize));
    }

    [Fact]
    public void Access_denied_and_file_not_found_map_to_localized_cause_and_action()
    {
        var denied = new UnauthorizedAccessException("C:\\Users\\Alice\\file");
        Assert.Equal(PortalErrorCode.AccessDenied, ErrorWording.Classify(denied));
        Assert.Equal("Access denied. Check folder permissions.", ErrorWording.Describe(denied, Localize));

        var deniedHr = new IOException("denied") { HResult = unchecked((int)0x80070005) };
        Assert.Equal(PortalErrorCode.AccessDenied, ErrorWording.Classify(deniedHr));

        var missing = new FileNotFoundException("missing C:\\Users\\Bob\\file");
        Assert.Equal(PortalErrorCode.FileNotFound, ErrorWording.Classify(missing));
        Assert.Equal("File not found. Check the location.", ErrorWording.Describe(missing, Localize));

        var missingDir = new DirectoryNotFoundException("missing dir");
        Assert.Equal(PortalErrorCode.FileNotFound, ErrorWording.Classify(missingDir));
    }

    [Fact]
    public void Protected_state_files_use_localized_messages_and_unknown_exceptions_omit_raw_text()
    {
        var locked = new StateFileProtectedException(AtomicJsonFile.ReadStatus.Locked);
        Assert.Equal(PortalErrorCode.FileInUse, ErrorWording.Classify(locked));
        Assert.Equal("File is in use. Close the other app and try again.", ErrorWording.Describe(locked, Localize));

        var newer = new StateFileProtectedException(AtomicJsonFile.ReadStatus.Newer);
        Assert.Equal("Saved by a newer version. Update the app.", ErrorWording.Describe(newer, Localize));

        var wrapped = new AggregateException(new UnauthorizedAccessException("inner secret"));
        Assert.Equal(PortalErrorCode.AccessDenied, ErrorWording.Classify(wrapped));
        Assert.Equal("Access denied. Check folder permissions.", ErrorWording.Describe(wrapped, Localize));

        var unknown = new InvalidOperationException("raw secret path C:\\Users\\Private") { HResult = unchecked((int)0x80131509) };
        Assert.Null(ErrorWording.Classify(unknown));
        string described = ErrorWording.Describe(unknown, Localize);
        Assert.Equal("(InvalidOperationException 0x80131509)", described);
        Assert.DoesNotContain("Private", described, StringComparison.Ordinal);
    }

    [Fact]
    public void Target_pages_do_not_pass_raw_exception_message_to_ui()
    {
        string repoRoot = ChargingPageRecoveryActionsTests.RepoRoot();
        foreach (string relative in new[]
        {
            Path.Combine("src", "BatteryCarePortal.App", "Pages", "HeatProtectionPage.xaml.cs"),
            Path.Combine("src", "BatteryCarePortal.App", "Pages", "SettingsPage.xaml.cs"),
            Path.Combine("src", "BatteryCarePortal.App", "WelcomePanel.xaml.cs"),
        })
        {
            string source = File.ReadAllText(Path.Combine(repoRoot, relative));
            Assert.DoesNotContain("ex.Message", source, StringComparison.Ordinal);
        }
    }
}
