using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace CrashPrivacy.Tests;

/// <summary>Travels with <see cref="CrashReportRedactor"/>: copy both files together. Uses no other type of the app.</summary>
public sealed class CrashReportRedactorTests(ITestOutputHelper output)
{
    private static CrashReportRedactor Make() => new("OwnerUser", "TEST-PC", "CONTOSO", @"C:\Users\annas");

    private static void AssertGone(CrashReportRedactor redactor, string text, string fragments)
    {
        foreach (var cleaned in new[] { redactor.Redact(text), redactor.RedactLog(text) })
        {
            foreach (var fragment in fragments.Split('|'))
                Assert.False(cleaned.Contains(fragment, StringComparison.OrdinalIgnoreCase), $"'{fragment}' is left in: {cleaned}");
            Assert.Equal(cleaned, redactor.Redact(cleaned));
        }
    }

    // ---- nothing personal is left ----

    [Theory]
    // paths whose end cannot be told
    [InlineData(@"Access to the path 'C:\Users\J.R Smith' is denied.", "J.R|Smith")]
    [InlineData(@"Could not find file 'D:\Clients\Dr.No Bella Jones'.", "Clients|Dr.No|Bella|Jones")]
    [InlineData(@"Could not find a part of the path 'D:\The kids' trip Bella Jones'.", "kids|trip|Bella|Jones")]
    [InlineData(@"C:\Users\St.John Smith", "John|Smith")]
    [InlineData(@"Could not find file 'C:\Users\Anna\Bella Jones' file.pdf'.", "Anna|Bella|Jones|file.pdf")]
    [InlineData(@"C:\Users\Anna Smith is not accessible", "Anna|Smith")]
    [InlineData(@"D:\Anna Smith tax", "Anna|Smith|tax")]
    [InlineData(@"C:\Data\report v1.2 Anna Smith", "Anna|Smith")]
    [InlineData(@"C:\Data\Anna Smith.pdf Bella Jones", "Anna|Bella|Jones")]
    [InlineData(@"C:\Users\Anna Smith: access denied", "Anna|Smith")]
    [InlineData(@"C:\Users\Anna Smith - access denied", "Anna|Smith")]
    [InlineData(@"C:\Users\Anna Sm", @"Anna|\an")]
    [InlineData(@"Copy C:\Users\Anna\a b.pdf -> D:\Jones\c d.pdf", "Anna|Jones|a b|c d")]
    [InlineData(@"C:\Users\Anna* Smith\x", "Anna|Smith")]
    [InlineData("C:\\Users\\Anna\u00a0Smith\\x.pdf", "Anna|Smith")]
    [InlineData("C:\\Users\\Ann\u2019a Smith\\x.pdf", "Ann|Smith")]
    [InlineData("C:\\Users\\\u738b\u5c0f\u660e\\\u6587\u6863\\\u5de5\u8d44.pdf", "\u738b|\u5de5\u8d44")]
    [InlineData("C\uff1a\\Users\\Anna\\x", "Anna")]
    [InlineData("C:\uff3cUsers\uff3cAnna", "Anna")]
    [InlineData(@"_C:\Users\anna\x.pdf", "anna")]
    [InlineData(@"%C:\Users\anna\x.pdf", "anna")]
    [InlineData("log_C:/Users/anna/x", "anna")]
    [InlineData("openedC://Users/anna/x.pdf", "anna")]
    [InlineData(@"C:Users\anna\x.pdf", "anna")]
    [InlineData(@"at Foo() in D:\Anna Smith src\App.cs:line 12", "Anna|Smith")]
    // Windows and Program Files are kept only when the whole path is clean
    [InlineData(@"C:\Program Files\App\App.exe could not open Bella Jones\secret.pdf", "Bella|Jones|secret")]
    [InlineData(@"C:\Windows\..\Users\Anna Smith\x.pdf", "Anna|Smith")]
    [InlineData(@"C:\Windows\Temp\Anna Smith\x.pdf", "Anna|Smith")]
    [InlineData(@"C:\Windows\Temp\Anna Smith.dll", "Anna|Smith")]
    [InlineData(@"C:\Windows\CSC\v2.0.6\namespace\nas\share\Bella Jones\x.dll", "nas|Bella|Jones")]
    [InlineData(@"C:\Windows.old\Users\anna\x.dll", "anna")]
    [InlineData(@"C:\Windows;C:\Users\Anna Smith\bin", "Anna|Smith")]
    [InlineData(@"C:\Windows\System32 and \\nas\anna\x", "nas|anna")]
    [InlineData(@"C:\Windows\x.dll Users\anna\x.pdf", "anna")]
    [InlineData(@"C:\Windows\explorer.exe /select,""D:\Bella\x.pdf""", "Bella")]
    [InlineData(@"C:\Windows\explorer.exe /select,/home/anna/x", "anna")]
    [InlineData("C:\\Program Files\\App\\App.exe --open=C:\\Users\\Bella\\x.pdf", "Bella")]
    [InlineData("C:\\Program Files\\App\\App.exe --open Users/Bella/x.pdf", "Bella")]
    [InlineData(@"C:\Program Files\App\Anna Smith.pdf", "Anna|Smith")]
    [InlineData(@"C:\Program Files\Dr.No Bella Jones\x.dll", "No|Bella|Jones")]
    // UNC, device and Unix paths
    [InlineData(@"\\nas\Anna Smith folder", "nas|Anna|Smith")]
    [InlineData(@"\\nas", "nas")]
    [InlineData("//nas/anna", "nas|anna")]
    [InlineData(@"x\\nas\share\anna", "nas|anna")]
    [InlineData(@"\\?\UNC\nas\Anna Smith", "nas|Anna|Smith")]
    [InlineData(@"\\?\Volume{12345678-1234-1234-1234-123456789abc}\Users\Anna Smith\pay slip", "Anna|Smith|slip")]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\bella jones", "bella|jones")]
    [InlineData(@"\Device\HarddiskVolume3\Users\Anna Smith\x", "Anna|Smith")]
    [InlineData("/mnt/c/Users/anna/x", "anna")]
    [InlineData("/Users/Anna Smith", "Anna|Smith")]
    [InlineData("path:/home/anna/x", "anna")]
    [InlineData("opened/Users/anna/x", "anna")]
    [InlineData("~/Library/Anna", "Anna")]
    [InlineData("/Volumes/Anna Disk/x.pdf", "Anna|Disk")]
    [InlineData("/_u/OwnerUser/x.cs", "OwnerUser")]
    [InlineData("/_/Users/anna/x.cs", "anna")]
    // relative paths: the start cannot be told either
    [InlineData("Users/anna/Documents/x.pdf", "anna|Documents")]
    [InlineData("zip entry Users/Bella Jones/x.pdf", "Bella|Jones")]
    [InlineData(@"Anna Smith\secret plan.pdf", "Anna|Smith|secret")]
    [InlineData(@"..\Anna Smith\secret plan.pdf", "Anna|Smith|secret")]
    [InlineData("opened anna/secret", "anna|secret")]
    [InlineData(@"DOMAIN\anna.smith failed", "domain|anna|smith")]
    [InlineData(@"<file>Anna\secret.pdf</file>", "Anna|secret")]
    [InlineData(@"HKEY_USERS\S-1-5-21-111-222-333-1001\Software", "1001")]
    [InlineData("SID S-1-5-21-1111111111-2222222222-3333333333-1001 unknown", "1111111111|1001")]
    // file:, encoded and escaped paths, web addresses with something personal in them
    [InlineData("file:///C:/Users/Anna%20Smith/x.pdf", "Anna|Smith")]
    [InlineData(@"file:C:\Users\anna\x.pdf", "anna")]
    [InlineData("file:/Users/anna/x.pdf", "anna")]
    [InlineData("C%3A%5CUsers%5Canna", "anna")]
    [InlineData("C:%5CUsers%5Canna%5Cx.pdf", "anna")]
    [InlineData("C%253A%255CUsers%255Canna", "anna")]
    [InlineData("C&#58;&#92;Users&#92;anna", "anna")]
    [InlineData("""{"path":"C:\\Users\\Anna Smith\\Docs\\pay slip","k":1}""", "Anna|Smith|slip")]
    [InlineData("""{"path":"C:\/Users\/Anna Smith\/x.pdf"}""", "Anna|Smith")]
    [InlineData("""{"path":"\/Users\/anna\/x.pdf"}""", "anna")]
    [InlineData("""{"p":"C:\u005cUsers\u005canna\u005cx.pdf"}""", "anna")]
    [InlineData(@"https://localhost/open?file=C:\Users\anna\x.pdf", "anna")]
    [InlineData("https://localhost/open?name=Anna Smith", "Anna|Smith")]
    [InlineData("app://local/C:/Users/anna/x", "anna")]
    [InlineData("vscode://file/C:/Users/anna/x.pdf", "anna")]
    [InlineData("https://contoso-my.sharepoint.com/personal/anna_smith_contoso_com/Documents/x.pdf", "anna|smith|contoso")]
    [InlineData("https://anna:secret@example.com/x", "anna|secret")]
    [InlineData("https://anna.smith@example.com/x", "anna|smith")]
    [InlineData("http://nas01/anna", "nas01|anna")]
    [InlineData("http://192.168.1.20:5000/x", "192.168")]
    // OneDrive organisation names, also in lower case or starting with a digit
    [InlineData("OneDrive - contoso ltd", "contoso|ltd")]
    [InlineData("OneDrive - 3M Company", "3M|Company")]
    [InlineData("OneDrive - Bank of Anna Ltd", "Bank|Anna|Ltd")]
    [InlineData("OneDrive \u2013 Contoso", "contoso")]
    [InlineData("OneDrive-Contoso folder", "contoso")]
    [InlineData("OneDrive for Business - Contoso", "contoso")]
    // the account name, the profile folder when it differs, the PC and the domain
    [InlineData("profile annas missing", "annas")]
    [InlineData("hi%20OwnerUser", "OwnerUser")]
    [InlineData("<OwnerUser>", "OwnerUser")]
    [InlineData("%OwnerUser% user=OwnerUser_1 _OwnerUser", "OwnerUser")]
    [InlineData(@"line\nOwnerUser failed", "OwnerUser")]
    [InlineData("OWNERUSER on test-pc.contoso.local", "OwnerUser|TEST-PC|contoso")]
    // mail addresses, IP addresses, serial numbers
    [InlineData("from Anna <anna.smith@contoso.com> now", "Anna|smith|contoso")]
    [InlineData("to: \"Smith, Anna\" <anna@example.com>", "Anna|smith|example")]
    [InlineData("mail anna.smith@contoso.co.uk and bella@localhost", "anna|contoso|bella")]
    [InlineData("connect to 192.168.1.20 or Host=10.0.0.1:8080 failed", "192.168|10.0.0.1")]
    [InlineData("peer 2001:db8::ff00:42:8329 and fe80::1ff:fe23:4567:890a%12 reset", "2001|8329|fe80|890a")]
    [InlineData("adapter 0a:1b:2c:3d:4e:5f", "2c:3d")]
    [InlineData("Serial number: WD-WCC4N1234567", "WCC4N")]
    [InlineData("volume 1A2B-3C4D", "1A2B")]
    [InlineData("Authorization: Bearer abc.def-ghi", "abc|ghi")]
    // file names without a path
    [InlineData("Could not open Anna Smith plan.pdf", "Anna|Smith|plan")]
    [InlineData("Could not open 'Anna salary.pdf.locked'", "Anna|salary")]
    [InlineData("Could not open plan.dwg by Anna.rvt", "Anna")]
    [InlineData("""{"name":"Anna Smith plan.pdf"}""", "Anna|Smith|plan")]
    public void NothingPersonalIsLeft(string text, string fragments) => AssertGone(Make(), text, fragments);

    [Theory]
    [InlineData("O'Connor", @"Failed for O'Connor opening C:\Users\O'Connor\Documents\Client Brief.pdf", "Connor|Client|Brief")]
    [InlineData("j.md", "Failed for j.md today", "j.md")]
    [InlineData("Jos\u00e9", "Failed for Jos\u00e9 and Jose\u0301", "Jos")]
    [InlineData("\u0418\u0432\u0430\u043d", "\u041e\u0448\u0438\u0431\u043a\u0430 \u0418\u0432\u0430\u043d", "\u0418\u0432\u0430\u043d")]
    [InlineData("Anna Smith", "Failed for Anna Smith today", "Anna|Smith")]
    public void UnusualAccountNamesAreReplaced(string user, string text, string fragments) =>
        AssertGone(new CrashReportRedactor(user, "TEST-PC"), text, fragments);

    [Fact]
    public void RememberedLabelsAndSerialsAreReplaced()
    {
        CrashReportRedactor.RememberLabel("Annas Backup");
        CrashReportRedactor.RememberSerial("ZX81SPECTRUM");
        AssertGone(Make(), "Disk Annas Backup (ZX81SPECTRUM) is full", "Annas|ZX81");
    }

    // ---- what stays readable ----

    [Theory]
    [InlineData("Could not load file or assembly 'Newtonsoft.Json, Version=13.0.0.0, Culture=neutral, PublicKeyToken=30ad4fe6b2a6aeed'. The system cannot find the file specified.")]
    [InlineData("App version 1.4.2.0 installed, Newtonsoft.Json 13.0.3, SomeLib 3.0.0.0")]
    [InlineData("Method not found: 'Void Newtonsoft.Json.JsonConvert.Foo()'.")]
    [InlineData("System.Text.Json.JsonException: The JSON value could not be converted to System.Int32. Path: $.a | LineNumber: 0 | BytePositionInLine: 12.")]
    [InlineData("See https://example.com and http://example.org.")]
    [InlineData("He said \"Stop\" and 'Pause'; it doesn't work and/or crashes, 24/7, since 12/22/2026 at 12:30:45.")]
    [InlineData("HRESULT: 0x8007000E, code 80070005 (E_ACCESSDENIED), Error -2147024891 at line 42:17")]
    [InlineData("Connected over TCP/IP at 12 MB/s, true/false")]
    [InlineData("OneDrive is not signed in")]
    [InlineData("std::vector, Foo::Bar, List`1[[System.String]] and MainWindow+<>c__DisplayClass12_0.<Open>b__0()")]
    [InlineData("deskpal@1.3.6 started, serial port COM3 is open, the label is wrong")]
    [InlineData(@"Loaded C:\Windows\System32\ntdll.dll and ""C:\Program Files (x86)\Tool\Tool.exe"", then C:\Program Files\WindowsApps\App_1.0.0.0_x64__abc\App.dll.")]
    [InlineData("   at MyApp.Core.Store.Save[T](String path, T value) in /_/src/MyApp.Core/Store.cs:line 214")]
    [InlineData("at Foo() in /_/src/A/B.cs:line 12 --- at Bar() in /_/src/C.cs:line 9")]
    public void OrdinaryTextStays(string text)
    {
        Assert.Equal(text, Make().Redact(text));
        Assert.Equal(text, Make().RedactLog(text));
    }

    [Theory]
    [InlineData(@"Access to the path 'C:\Users\Anna Smith\x.pdf' is denied.", "Access to the path '<path>")]
    [InlineData("first\r\nC:\\Users\\Anna\\x is gone\nlast", "first\r\n<path>\nlast")]
    [InlineData(@"C:\Windows\notepad.exe opened D:\Anna\x.txt", @"C:\Windows\notepad.exe opened <path>")]
    [InlineData("GET https://example.com/users/anna?x=1#y returned 500", "GET https://example.com/<path>")]
    [InlineData("path:/home/anna/x", "path:<path>")]
    [InlineData("Syncing OneDrive - Contoso Corp failed", "Syncing OneDrive <path>")]
    [InlineData("Cannot read 'My holiday plan.pdf'", "<file>.pdf")]
    [InlineData("OwnerUser on TEST-PC", "<user> on <machine>")]
    [InlineData("connect to 192.168.1.42:8080 failed", "connect to <ip>:8080 failed")]
    public void OnlyAFixedTagIsLeft(string text, string expected) => Assert.Equal(expected, Make().Redact(text));

    [Theory]
    [InlineData("System.Text.Json.JsonException")]
    [InlineData("Newtonsoft.Json")]
    [InlineData("MyApp.Core.SettingsStore+<LoadAsync>d__4")]
    [InlineData("System.Collections.Generic.Dictionary`2[[System.String, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e],[System.Int32]]")]
    public void IdentifiersStay(string text)
    {
        Assert.Equal(text, Make().RedactIdentifier(text));
        // An account called "System" or "Json" must not change how reports are grouped.
        Assert.Equal(text, new CrashReportRedactor("System", "Json").RedactIdentifier(text));
    }

    [Theory]
    [InlineData(@"C:\Users\anna\app.dll", "anna")]
    [InlineData("OwnerUser", "OwnerUser")]
    public void IdentifiersLosePathsAndNames(string text, string fragment) =>
        Assert.DoesNotContain(fragment, Make().RedactIdentifier(text), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void NullAndEmptyStay()
    {
        Assert.Null(Make().Redact(null));
        Assert.Null(Make().RedactIdentifier(null));
        Assert.Null(Make().RedactLog(null));
        Assert.Equal("", Make().Redact(""));
    }

    // ---- length, time and failure ----

    [Fact]
    public void ALongTextIsCutAndTheRestIsNeverKept()
    {
        var text = string.Concat(Enumerable.Repeat("word ", CrashReportRedactor.MaxTextLength / 5)) + " tail Anna Smith";
        var cleaned = Make().Redact(text);
        Assert.EndsWith(CrashReportRedactor.CutToken, cleaned);
        Assert.DoesNotContain("Anna", cleaned);
        Assert.True(cleaned.Length <= CrashReportRedactor.MaxTextLength + 16);
        Assert.Equal(CrashReportRedactor.CutToken, Make().Redact(new string('x', CrashReportRedactor.MaxTextLength + 1)));
    }

    [Fact]
    public void TheCutNeverLeavesHalfAName()
    {
        var redactor = new CrashReportRedactor("Anna Smith", "TEST-PC");
        for (var shift = 0; shift < 14; shift++)
        {
            var text = new string('x', CrashReportRedactor.MaxTextLength - 12 + shift) + " Anna Smith and more text";
            Assert.DoesNotContain("Anna", redactor.Redact(text));
        }
    }

    [Fact]
    public void ALongLogKeepsItsEnd()
    {
        var log = string.Concat(Enumerable.Range(0, 20_000).Select(static i => $"line {i} ok\n")) + "last line at D:\\Anna\\x";
        var cleaned = Make().RedactLog(log);
        Assert.StartsWith(CrashReportRedactor.CutToken + "\n", cleaned);
        Assert.EndsWith("line 19999 ok\nlast line at <path>", cleaned);
        Assert.True(cleaned.Length <= CrashReportRedactor.MaxLogLength + 16);
    }

    [Fact]
    public void WhenItTakesTooLongNothingRawIsLeft()
    {
        var redactor = new CrashReportRedactor("OwnerUser", "TEST-PC") { TimeLimit = TimeSpan.Zero };
        Assert.Equal(CrashReportRedactor.RemovedToken, redactor.Redact("Anna Smith"));
        Assert.Equal(CrashReportRedactor.RemovedToken, redactor.RedactIdentifier("Anna Smith"));
        Assert.Equal(CrashReportRedactor.RemovedToken, redactor.RedactLog("Anna Smith"));
    }

    [Fact]
    public void WhenItFailsNothingRawIsLeft()
    {
        foreach (var error in new Exception[] { new InvalidOperationException(), new OutOfMemoryException() })
        {
            var redactor = new FailingRedactor(error);
            Assert.Equal(CrashReportRedactor.RemovedToken, redactor.Redact("Anna Smith"));
            Assert.Equal(CrashReportRedactor.RemovedToken, redactor.RedactIdentifier("Anna Smith"));
            Assert.Equal(CrashReportRedactor.RemovedToken, redactor.RedactLog("Anna Smith"));
        }
    }

    private sealed class FailingRedactor(Exception error) : CrashReportRedactor("OwnerUser", "TEST-PC")
    {
        protected override void CleanLine(string line, bool identifier, System.Text.StringBuilder result) => throw error;
    }

    public static TheoryData<string> SlowPatterns() =>
    [
        ".", "-", ")", "\\", "/", "\"", "'", " ", "a", "A", "1", "_", "\t", ":", "@", "%", "<", "[", "(", "&#", "\n",
        ")]", "a\\", "a/", "/a", " /a", " //a", " \\a", ",\\a", "a@", "a@a.a", "a.", "a-", "a:", "1.", "1.1.1.1", "f:", "::", "f::", "aa:bb:",
        "OneDrive", "OneDrive ", "OneDrive - ", "OneDrive - a ", "OneDrive for Business", "http://", "http://a.bc ", "http://a.bc/ ", "ab://a", "file:", "file: ",
        "C:", "C:\\", "C:/", "C:\\Windows\\", "C:\\Windows\\a.dll ", "C:\\Program Files\\a", "C:\\Windows\\a a", "/_/a ", "/_/a:", "and/or ", "1/2 ", "a/b/",
        ".pdf", "a.pdf ", "'a.pdf", "<file>.pdf", "System.Json", "System.Json ", "serial ", "serial number ", "volume label ", "Bearer ", "bearer a ",
        "OwnerUser", "OwnerUser ", "<OwnerUser>", "aOwnerUser", "Anna <a@b.cc>", "\" <a@b.cc>", "<a@", "version 1.2.3.4 ", "1A2B-3C4D ", "a%", "\u2018a", "\ud83d\ude00",
    ];

    [Theory]
    [MemberData(nameof(SlowPatterns))]
    public void EveryPatternIsLinear(string unit)
    {
        const int megabyte = 1024 * 1024;
        var capped = Make();
        // The same code without the length limit, so the scan itself is measured on a full megabyte.
        var open = new CrashReportRedactor("OwnerUser", "TEST-PC", "CONTOSO", @"C:\Users\annas", maxTextLength: int.MaxValue) { TimeLimit = TimeSpan.FromMinutes(5) };
        capped.Redact(@"warm C:\x");
        foreach (var lead in new[] { "", "C:\\", "aaaa@", "OneDrive - ", "x ", "a\\b" })
        {
            var text = lead + string.Concat(Enumerable.Repeat(unit, megabyte / unit.Length));
            var cap = Time(() => capped.Redact(text[..CrashReportRedactor.MaxTextLength]));
            var full = Time(() => capped.Redact(text));
            var scan = Time(() => open.Redact(text));
            var log = Time(() => capped.RedactLog(text));
            output.WriteLine($"TIME {scan} ms scan, {cap} ms at the cap, {full} ms capped, {log} ms log: {lead}+{unit.Trim()}");
            Assert.True(cap < 1000 && full < 1000 && log < 1000, $"{cap}/{full}/{log} ms");
            Assert.True(scan < 5000, $"{scan} ms for 1 MB");
        }
    }

    [Fact]
    public void Base64AndNormalLogsAreLinear()
    {
        var bytes = new byte[768 * 1024];
        new Random(1).NextBytes(bytes);
        var base64 = Convert.ToBase64String(bytes);
        var log = string.Concat(Enumerable.Repeat("2026-12-22 10:00:01 opened C:\\Users\\Anna Smith\\x.pdf (ok) in 12 ms, retry 1/2\n", 13_000));
        var open = new CrashReportRedactor("OwnerUser", "TEST-PC", maxTextLength: int.MaxValue) { TimeLimit = TimeSpan.FromMinutes(5) };
        foreach (var (name, text) in new[] { ("base64", base64), ("base64url", base64.Replace('+', '-').Replace('/', '_')), ("log", log) })
        {
            var scan = Time(() => open.Redact(text));
            output.WriteLine($"TIME {scan} ms scan: {name}");
            Assert.True(scan < 5000, $"{name}: {scan} ms");
        }
    }

    private static long Time(Func<string?> run)
    {
        var watch = Stopwatch.StartNew();
        run();
        return watch.ElapsedMilliseconds;
    }
}
