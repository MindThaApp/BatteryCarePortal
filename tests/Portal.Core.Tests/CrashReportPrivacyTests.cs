using Portal.Core.Services;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>What leaves the PC in a crash report: names, addresses and account numbers never do, whatever stands around them.</summary>
public class CrashReportPrivacyTests
{
    private static readonly CrashReportRedactor Redactor = new(
        @"C:\Users\Anna Smith", "asmith", "ASMITH-LAPTOP", @"D:\Tools\App", [@"C:\Windows", @"C:\Program Files"]);

    [Theory]
    [InlineData(@"Could not open D:\Anna Smith tax", @"Could not open D:\<name>")]
    [InlineData(@"Could not open D:\Anna Smith tax and more", @"Could not open D:\<name>")]
    [InlineData(@"'D:\Work\Bob's review.docx' is in use", @"'D:\<folder>\<file>.docx' is in use")]
    [InlineData("Could not replace 'Bob's review.docx'.", "Could not replace '<file>.docx'.")]
    [InlineData(@"Could not find ""Bob's review""", @"Could not find ""Bob's review""")] // Not known to be a file: nothing to go by.
    [InlineData(@"\\nas01\family\Anna Smith", @"\\<server>\<share>\<name>")]
    [InlineData(@"C:\Users\Anna Smith\Desktop\Tax 2025.pdf", @"%USERPROFILE%\Desktop\<file>.pdf")]
    public void Names_with_spaces_and_apostrophes_go_whole(string text, string expected) => Check(text, expected);

    [Theory]
    [InlineData(@"open: Eva Berg\Tax 2025\return.pdf failed", @"open: <folder>\<folder>\<file>.pdf failed")]
    [InlineData(@"Could not open Eva Berg\Tax", @"<folder>\<name>")]
    [InlineData(@"Logon: CONTOSO\bob.jones", @"Logon: <folder>\<name>")]
    [InlineData(@"Logon: ASMITH-LAPTOP\asmith", @"Logon: <machine>\<user>")]
    [InlineData(@"\Device\HarddiskVolume3\Users\bob\x.txt", @"\<folder>\<folder>\Users\<folder>\<file>.txt")]
    [InlineData(@"\Users\bob\x.txt", @"\Users\<user>\<file>.txt")]
    [InlineData(@"\\?\C:\Users\bob\x.txt", @"\\?\C:\Users\<user>\<file>.txt")]
    [InlineData(@"see: my Anna Smith notes\x.pdf", @"see: <folder>\<file>.pdf")]
    [InlineData(@"in 'Eva Berg\' now", @"in '<folder>\' now")]
    public void Paths_without_a_drive_go_too(string text, string expected) => Check(text, expected);

    [Theory]
    [InlineData("IOException: could not open Eva Berg.pdf now", "IOException: <file>.pdf now")]
    [InlineData("IOException: could not open Eva's list.xlsx, sorry", "IOException: <file>.xlsx, sorry")]
    [InlineData("see: Eva Berg/Tax/return.pdf", "see: <file>.pdf")]
    [InlineData("see: Eva and Anna Smith list.pdf", "see: <file>.pdf")]
    [InlineData("Backup.tar.gz", "<file>.gz")]
    public void A_document_name_in_plain_text_goes_with_the_words_before_it(string text, string expected) => Check(text, expected);

    [Theory]
    [InlineData("Mail anna.smith@example.com now", "Mail <email> now")]
    [InlineData("Get https://example.com/u/anna?token=1 failed", "Get <url> failed")]
    [InlineData("No answer from 192.168.1.20:8080", "No answer from <ip>:8080")]
    [InlineData("No answer from fe80::1ff:fe23:4567:890a", "No answer from <ip>")]
    [InlineData("Owner S-1-5-21-1004336348-1177238915-682003330-1001 denied", "Owner <sid> denied")]
    [InlineData("Owner S-1-12-1-1004336348-1177238915-682003330-1001 denied", "Owner <sid> denied")]
    [InlineData("password=hunter2", "password=<secret>")]
    public void Addresses_accounts_and_secrets_go(string text, string expected) => Check(text, expected);

    [Theory]
    [InlineData("The account S-1-5-18 and the group S-1-5-32-544")]
    [InlineData("System.IO.FileNotFoundException: Newtonsoft.Json, Version=13.0.0")]
    [InlineData("Could not load type 'System.Text.Json' from System.Text.Json.")]
    [InlineData("HResult 0x80070005: Access is denied. (12/26/2026 10:30:45, read/write)")]
    [InlineData("Windows 10.0.26100.1, app 0.4.0.0")]
    [InlineData(@"HKLM\SYSTEM\CurrentControlSet\Control\Power not found")]
    [InlineData(@"root\WMI BatteryStatus")]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion not found")]
    [InlineData("Could not save settings.json (0x80070020)")]
    [InlineData("Unable to load DLL 'LibreHardwareMonitor.dll' or one of its parts")]
    [InlineData("LibreHardwareMonitorLib, Version=10.0.0.0, Culture=neutral")]
    [InlineData(@"C:\Windows\System32\config.xml")]
    [InlineData("at BatteryCarePortal.App.OnLaunched() in /_/src/BatteryCarePortal.App/App.xaml.cs:line 67")]
    public void What_helps_and_names_nobody_stays(string text) => Check(text, text);

    [Theory]
    [InlineData(@"Could not copy C:\Windows\Temp\a.tmp to \\nas01\Bob Jones\tax.pdf", @"Could not copy C:\Windows\Temp\a.tmp to \\<server>\<share>\<file>.pdf")]
    [InlineData(@"C:\Program Files\App\x.exe run by CONTOSO\bob", @"C:\Program Files\App\x.exe <folder>\<name>")]
    [InlineData(@"C:\Windows\Media\x and Eva Berg.pdf", @"C:\Windows\Media\x <file>.pdf")]
    [InlineData(@"C:\Windows\Temp to Bob Jones\x.pdf", @"C:\Windows\Temp <folder>\<file>.pdf")]
    [InlineData(@"C:\Program Files\App\..\..\Users\bob\x.pdf", @"C:\Program Files\<folder>\<folder>\<folder>\Users\<folder>\<file>.pdf")]
    [InlineData(@"D:\Tools\App\x.dll and Eva Berg.pdf", @"<app>\x.dll <file>.pdf")]
    [InlineData(@"D:\Tools\App\..\Eva\x.pdf", @"<app>\<folder>\<folder>\<file>.pdf")]
    [InlineData(@"C:\Program Files\Common Files\Vendor\x.dll missing", @"C:\Program Files\Common Files\Vendor\x.dll missing")]
    [InlineData(@"C:\Windows\System32\drivers\pawnio.sys Eva Berg\tax.pdf", @"C:\Windows\System32\drivers\pawnio.sys <folder>\<file>.pdf")]
    [InlineData(@"C:\Windows\Temp, Eva Berg\tax.pdf", @"C:\Windows\Temp, <folder>\<file>.pdf")]
    [InlineData(@"C:\Windows\System32\svchost CONTOSO\bob", @"C:\Windows\System32\svchost <folder>\<name>")]
    public void A_kept_folder_does_not_keep_what_follows_it(string text, string expected) => Check(text, expected);

    [Theory]
    [InlineData("see file://nas01/family/Bob Jones/x", "see <url>")]
    [InlineData("see //nas01/family/Bob Jones/x", "see <url>")]
    [InlineData("smb://nas01/family/Bob Jones/x", "<url>")]
    [InlineData("file://nas01/family/Bob's notes/Eva Berg", "<url>")]
    [InlineData("D://Eva Berg/tax", "D://<folder>/<name>")]
    [InlineData("open ANNASM~12 now", "open <name> now")]
    [InlineData("D:/Tools/App//runtimes/x.dll missing", "<app>//runtimes/x.dll missing")]
    [InlineData("rtsp://admin:pw@cam/x failed", "<url> failed")]
    [InlineData("No such host is known. (homeassistant:8123)", "No such host is known. (<host>:8123)")]
    [InlineData("No such host is known. (mqtt.bobjones.nl:8883)", "No such host is known. (<host>:8883)")]
    [InlineData("No answer from 2001:db8::1.", "No answer from <ip>.")]
    [InlineData("[::ffff:192.168.1.5]:443", "[<ip>]:443")]
    [InlineData("Logon bob@contoso denied", "Logon <email> denied")]
    [InlineData("Mail иван@пример.рф now", "Mail <email> now")]
    [InlineData("open ANNASM~1 now", "open <name> now")]
    [InlineData("see: Bob Jones.dat", "see: <file>.dat")]
    public void Servers_and_other_spellings_go(string text, string expected) => Check(text, expected);

    [Theory]
    [InlineData("When I load my fans it is too loud. Then I open gaming.pow and nothing happens", "<file>.pow and nothing happens")]
    [InlineData("Could not open Eva Berg tax return. Final.pdf", "<file>.pdf")]
    [InlineData("see: eva settings.json", "see: <file>.json")]
    [InlineData("see: Eva B. Jones.pdf", "see: <file>.pdf")]
    [InlineData("see: Eva settings.json", "see: <file>.json")]
    public void Where_a_file_name_starts_is_never_guessed(string text, string expected) => Check(text, expected);

    [Fact]
    public void Digits_of_another_script_are_no_error() => Check("\u0661.\u0662.\u0663.\u0664", "\u0661.\u0662.\u0663.\u0664");

    [Fact]
    public void The_profile_folders_name_goes_also_where_the_account_has_another_one()
    {
        Check("Hello Anna Smith (asmith) on ASMITH-LAPTOP", "Hello <user> (<user>) on <machine>");
    }

    [Fact]
    public void The_apps_own_folder_keeps_its_file_names()
    {
        Check(@"D:\Tools\App\runtimes\sqlite.dll missing", @"<app>\runtimes\sqlite.dll missing");
    }

    [Fact]
    public void A_long_text_takes_no_time()
    {
        string text = string.Concat(Enumerable.Repeat(@"Anna Smith\x y.pdf z ", 3000));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string result = Redactor.Redact(text)!;
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), clock.Elapsed.ToString());
        Assert.DoesNotContain("Anna", result);
    }

    [Theory]
    [InlineData("Authorization: Basic\nsecret1", "secret1")]
    [InlineData("Authorization: Bearer\nsecret2", "secret2")]
    [InlineData("x-api-key:\nAuthorization: Bearer\nsecret3", "secret3")]
    [InlineData("x-api-key:\nAuthorization: Basic\nsecret4", "secret4")]
    public void Split_multiline_auth_headers_are_redacted(string input, string secret)
    {
        string result = Redactor.Redact(input)!;
        Assert.DoesNotContain(secret, result, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Basic data partition", Redactor.Redact("Basic data partition"));
    }

    private static void Check(string text, string expected)
    {
        string once = Redactor.Redact(text)!;
        Assert.Equal(expected, once);
        Assert.Equal(once, Redactor.Redact(once));
    }
}
