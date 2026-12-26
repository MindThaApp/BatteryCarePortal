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
    [InlineData(@"C:\Windows\System32\config.xml")]
    [InlineData("at BatteryCarePortal.App.OnLaunched() in /_/src/BatteryCarePortal.App/App.xaml.cs:line 67")]
    public void What_helps_and_names_nobody_stays(string text) => Check(text, text);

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

    private static void Check(string text, string expected)
    {
        string once = Redactor.Redact(text)!;
        Assert.Equal(expected, once);
        Assert.Equal(once, Redactor.Redact(once));
    }
}
