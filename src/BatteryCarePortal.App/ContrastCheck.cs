using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Portal.Core.Services;
using Portal.Core.Theming;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.UI;

namespace BatteryCarePortal;

/// <summary>
/// Check runs only (--check-run --contrast-check, simulated battery, own data root): draws every page and the welcome
/// steps, takes the real pixels of each visible text and icon and writes contrast.txt into the data root. It repeats this
/// after live switches of accent and theme. The run ends with one line, "CONTRAST PASS" or "CONTRAST FAIL".
/// </summary>
internal sealed class ContrastCheck
{
    private const double Scale = 2;
    private static readonly string[] AllPages = { "Overview", "Charging", "HeatProtection", "PowerFlow", "History", "Settings" };
    private static readonly string[] AccentPages = { "Charging", "Settings" };

    private readonly MainWindow _window;
    private readonly FrameworkElement _root;
    private readonly List<string> _failures = new();
    private readonly List<string> _notes = new();
    private readonly HashSet<string> _seen = new();
    private AppearanceSettings _settings;
    private string _pictures = "";
    private int _pictureCount;
    private int _checked;
    private int _disabled;
    private int _clipped;
    private string _stage = "";
    private bool _dark;
    private double _worstMargin = double.MaxValue;
    private readonly List<(string Page, int Items)> _items = new();
    private string _worst = "";

    public ContrastCheck(MainWindow window, AppearanceSettings start)
    {
        _window = window;
        _root = (FrameworkElement)window.Content;
        _settings = Copy(start);
    }

    private uint Base => _dark ? 0x202020u : 0xF3F3F3u;

    public async Task RunAsync(string folder)
    {
        string report = Path.Combine(folder, "contrast.txt");
        _pictures = Directory.CreateDirectory(Path.Combine(folder, "contrast-pictures")).FullName;
        try
        {
            ThemeChoice startTheme = _settings.Theme;
            ThemeChoice other = startTheme == ThemeChoice.Dark ? ThemeChoice.Light : ThemeChoice.Dark;
            AccentChoice startAccent = _settings.Accent;
            AccentChoice custom = startAccent == AccentChoice.Purple ? AccentChoice.Teal : AccentChoice.Purple;

            await StageAsync("start");
            Update(s => s.Accent = custom);
            await StageAsync("live accent");
            Update(s => s.Theme = other);
            await StageAsync("live theme");
            Update(s => s.Accent = AccentChoice.Windows);
            await StageAsync("live Windows accent");
            Update(s => { s.Theme = startTheme; s.Accent = startAccent; });
            await StageAsync("live back");

            // Every preset once per theme, on the pages with the most accent-coloured controls.
            foreach (ThemeChoice theme in new[] { ThemeChoice.Dark, ThemeChoice.Light })
            {
                Update(s => s.Theme = theme);
                foreach (AccentChoice accent in Enum.GetValues<AccentChoice>())
                {
                    Update(s => s.Accent = accent);
                    await StageAsync("preset", AccentPages, welcome: false);
                }
            }
        }
        catch (Exception ex)
        {
            _failures.Add("CHECK STOPPED: " + ex);
        }

        var lines = new List<string> { "windows=" + Application.Current.RequestedTheme };
        lines.AddRange(_failures);
        lines.AddRange(_notes);
        lines.Add("worst=" + _worst);
        lines.Add("items " + string.Join(" ", _items.Select(i => $"{i.Page}={i.Items}")));
        lines.Add(string.Create(CultureInfo.InvariantCulture, $"checked={_checked} failed={_failures.Count} disabled={_disabled} outOfView={_clipped}"));
        lines.Add(_failures.Count == 0 && _checked > 0 ? "CONTRAST PASS" : "CONTRAST FAIL");
        string part = report + ".part";
        await File.WriteAllLinesAsync(part, lines);
        File.Move(part, report);
    }

    private static AppearanceSettings Copy(AppearanceSettings s) => new()
    {
        Theme = s.Theme, Accent = s.Accent, Material = s.Material, Corners = s.Corners, Density = s.Density, Motion = s.Motion, TextSize = s.TextSize,
    };

    private void Update(Action<AppearanceSettings> change)
    {
        AppearanceSettings next = Copy(_settings);
        change(next);
        _settings = next;
        AppAppearance.Apply(next);
    }

    private async Task StageAsync(string name, IReadOnlyList<string>? pages = null, bool welcome = true)
    {
        _dark = _settings.Theme == ThemeChoice.Dark;
        _stage = $"{name}/{_settings.Theme}/{_settings.Accent}";
        CheckWindowButtons();
        foreach (string tag in pages ?? AllPages)
        {
            _window.ShowPage(tag);
            await CheckPageAsync(tag, _root);
            if (name == "start") CountItems(tag, _window.PageForCheck, expectedType: tag + "Page");
        }
        if (welcome) await CheckWelcomeAsync();
    }

    private async Task CheckWelcomeAsync()
    {
        if (_window.WelcomeForCheck is null) _window.ShowWelcome();
        for (int i = 0; i < 20 && _window.WelcomeForCheck is null; i++) await Task.Delay(250);
        if (_window.WelcomeForCheck is not { } welcome)
        {
            _failures.Add($"FAIL {_stage} welcome: did not open");
            return;
        }
        for (int step = 0; step < 3; step++)
        {
            welcome.PanelForCheck.ShowStepForCheck(step);
            await CheckPageAsync("welcome-" + (step + 1), welcome.PanelForCheck);
            if (_stage.StartsWith("start/", StringComparison.Ordinal)) CountItems("welcome-" + (step + 1), welcome.PanelForCheck, expectedType: null);
        }
    }

    /// <summary>
    /// Counts the visible texts, icons and controls of a page. A page that opens empty while the process is alive must
    /// fail: a main page with fewer than a quarter of the median of the main pages (or under 5 items) fails, a welcome
    /// step needs at least 3. The page shown must also be the page asked for. A Charging page that has only
    /// one sentence and one working button in its state is measured by the minimum alone (<see cref="PageItemRule"/>).
    /// </summary>
    private void CountItems(string page, FrameworkElement? content, string? expectedType)
    {
        int count = content is null ? 0 : CountVisible(content);
        _items.Add((page, count));
        if (content is Pages.ChargingPage { ShowsOneSentenceAndButtonForCheck: true }) _oneSentencePages.Add(page);
        if (expectedType is not null && content?.GetType().Name != expectedType)
            _failures.Add($"FAIL {_stage} {page}: shows {content?.GetType().Name ?? "nothing"}");
        if (expectedType is null && count < 3) _failures.Add($"FAIL {_stage} {page}: only {count} items");
        if (expectedType is null || _items.Count(i => !i.Page.StartsWith("welcome", StringComparison.Ordinal)) < AllPages.Length) return;

        int[] main = _items.Where(i => !i.Page.StartsWith("welcome", StringComparison.Ordinal)).Select(i => i.Items).Order().ToArray();
        double median = main[main.Length / 2];
        foreach ((string name, int items) in _items.Where(i => !i.Page.StartsWith("welcome", StringComparison.Ordinal)))
            if (PageItemRule.TooFew(items, median, _oneSentencePages.Contains(name)))
                _failures.Add(string.Create(CultureInfo.InvariantCulture, $"FAIL {_stage} {name}: only {items} items (median of the main pages {median})"));
    }

    private readonly HashSet<string> _oneSentencePages = [];

    private static int CountVisible(DependencyObject node)
    {
        if (node is UIElement ui && (ui.Visibility != Visibility.Visible || ui.Opacity < 0.05)) return 0;
        int own = node is TextBlock { Text.Length: > 0 } or IconElement or Control ? 1 : 0;
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++) own += CountVisible(VisualTreeHelper.GetChild(node, i));
        return own;
    }

    private void CheckWindowButtons()    {
        _checked++;
        if (_window.AppWindow.TitleBar.ButtonForegroundColor is not { } ink)
        {
            _failures.Add($"FAIL {_stage} window buttons: no colour set");
            return;
        }
        // The glyphs sit on the system title bar, which follows the Windows theme, not on the app's page colour.
        uint bar = TitleBarTheme.BarBackground(AppAppearance.WindowsIsDark);
        double ratio = PixelContrast.Ratio((uint)(ink.R << 16 | ink.G << 8 | ink.B), bar);
        if (ratio < PixelContrast.TextMinimum)
            _failures.Add(string.Create(CultureInfo.InvariantCulture, $"FAIL {_stage} window buttons #{ink.R:X2}{ink.G:X2}{ink.B:X2} on bar {PixelReading.Hex(bar)} {ratio:F2}"));
    }

    private async Task CheckPageAsync(string page, FrameworkElement top)
    {
        await Task.Delay(900); // page entrance and accent transitions end first
        top.UpdateLayout();
        await CheckTreeAsync(page, top);
    }

    private sealed record Spot(FrameworkElement Element, FrameworkElement Surface, Rect Box, string Name, double Minimum, bool Enabled, bool JudgeSurface);

    private async Task CheckTreeAsync(string page, FrameworkElement top)
    {
        var spots = new List<Spot>();
        if (top is not Panel && FirstPanel(top) is { } inner) top = inner;
        Collect(top, top, new Rect(0, 0, top.ActualWidth, top.ActualHeight), enabled: true, ownScroll: false, judge: true, spots);
        foreach (IGrouping<FrameworkElement, Spot> group in spots.GroupBy(s => s.Surface))
        {
            FrameworkElement surface = group.Key;
            // A picture covers only what is drawn, so a panel without a background would come out cropped. The page colour behind it keeps the full size.
            var panel = surface as Panel;
            Brush? background = panel?.Background;
            if (panel is not null && background is not SolidColorBrush { Color.A: 255, Opacity: 1 })
                panel.Background = new SolidColorBrush(Color.FromArgb(255, (byte)(Base >> 16), (byte)(Base >> 8), (byte)Base));
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(surface, (int)Math.Ceiling(surface.ActualWidth * Scale), (int)Math.Ceiling(surface.ActualHeight * Scale));
            Windows.Storage.Streams.IBuffer buffer = await bitmap.GetPixelsAsync();
            byte[] pixels = new byte[buffer.Length];
            using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(buffer)) reader.ReadBytes(pixels);
            if (panel is not null && !ReferenceEquals(panel.Background, background)) panel.Background = background;
            if (bitmap.PixelWidth == 0 || bitmap.PixelHeight == 0) continue;
            double sx = bitmap.PixelWidth / surface.ActualWidth;
            double sy = bitmap.PixelHeight / surface.ActualHeight;
            int before = _failures.Count;
            foreach (Spot spot in group) Judge(page, spot, pixels, bitmap, sx, sy);
            if (_failures.Count > before && _pictureCount < 12) await SavePictureAsync($"{++_pictureCount:00}-{page}-{_stage}", pixels, bitmap);
        }
    }

    private static uint? WantedInk(FrameworkElement element)
    {
        Brush? brush = element switch { TextBlock block => block.Foreground, IconElement icon => icon.Foreground, Control control => control.Foreground, _ => null };
        if (brush is not SolidColorBrush { Color: var colour } solid) return null;
        double opacity = solid.Opacity;
        for (DependencyObject? node = element; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is UIElement ui) opacity *= ui.Opacity;
        return (uint)Math.Round(colour.A * opacity) << 24 | (uint)colour.R << 16 | (uint)colour.G << 8 | colour.B;
    }

    /// <summary>Keeps a picture of a surface with a failure, in the check run's own data root.</summary>
    private async Task SavePictureAsync(string name, byte[] pixels, RenderTargetBitmap bitmap)
    {
        using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
        await encoder.FlushAsync();
        string file = Path.Combine(_pictures, string.Concat(name.Split(Path.GetInvalidFileNameChars())).Replace(' ', '-') + ".png");
        await using var output = new FileStream(file, FileMode.CreateNew);
        await stream.AsStreamForRead().CopyToAsync(output);
    }

    private void Judge(string page, Spot spot, byte[] pixels, RenderTargetBitmap bitmap, double sx, double sy)
    {
        PixelReading? reading = PixelContrast.Read(pixels, bitmap.PixelWidth, bitmap.PixelHeight,
            (int)Math.Floor(spot.Box.X * sx), (int)Math.Floor(spot.Box.Y * sy), (int)Math.Ceiling(spot.Box.Width * sx), (int)Math.Ceiling(spot.Box.Height * sy), Base);
        if (reading is not { } found) return;
        if (WantedInk(spot.Element) is { } wanted) found = PixelContrast.WithFullInk(found, wanted);
        string text = string.Create(CultureInfo.InvariantCulture, $"{page} {spot.Name} at {spot.Box.X:F0},{spot.Box.Y:F0} {PixelReading.Hex(found.Ink)} on {PixelReading.Hex(found.Background)} {found.Ratio:F2}");
        if (!spot.Enabled)
        {
            _disabled++;
            if (_seen.Add(page + spot.Name + _stage)) _notes.Add($"disabled {_stage} {text}");
            return;
        }

        _checked++;
        // The lowest ratio against what the spot needs, for the report.
        if (found.Ratio / spot.Minimum < _worstMargin)
        {
            _worstMargin = found.Ratio / spot.Minimum;
            _worst = string.Create(CultureInfo.InvariantCulture, $"{_stage} {text} (needs {spot.Minimum:F1})");
        }
        if (found.Ratio < spot.Minimum)
        {
            if (_seen.Add(_stage + text)) _failures.Add(string.Create(CultureInfo.InvariantCulture, $"FAIL {_stage} {text} (needs {spot.Minimum:F1})"));
        }
        else if (spot.JudgeSurface && PixelContrast.IsOtherThemeSurface(found.Background, _dark))
        {
            if (_seen.Add(_stage + text)) _failures.Add($"FAIL {_stage} {text} (surface of the other theme)");
        }
    }

    // Content of a page's own scroll viewer is drawn whole, so what is below the fold is checked too. Lists and text boxes are read as shown.
    private void Collect(DependencyObject node, FrameworkElement surface, Rect clip, bool enabled, bool ownScroll, bool judge, List<Spot> spots)
    {
        if (node is UIElement ui && (ui.Visibility != Visibility.Visible || ui.Opacity < 0.05)) return;
        if (node is Control control)
        {
            enabled &= control.IsEnabled;
            if (control is ItemsControl or TextBox or PasswordBox) ownScroll = true;
        }

        if (node is FrameworkElement element)
        {
            if (Describe(element) is { } what)
            {
                Add(element, surface, clip, what.Name, what.Minimum, enabled, judge, spots);
                if (element is not (TextBox or PasswordBox)) return;
            }

            if (element is ScrollViewer scroller)
            {
                // Only a panel can take the page colour for its picture; other content (a menu list) is read where it is shown.
                if (!ownScroll && scroller.Content is Panel { ActualWidth: > 0, ActualHeight: > 0 } content)
                {
                    CollectWhole(content, enabled, judge, spots);
                    return;
                }
                clip.Intersect(BoxOf(element, surface));
                if (clip.IsEmpty) return;
            }
        }

        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++) Collect(VisualTreeHelper.GetChild(node, i), surface, clip, enabled, ownScroll, judge, spots);
    }

    // A picture is at most 4096 pixels high; a longer page is drawn part by part to keep its text sharp.
    private void CollectWhole(FrameworkElement content, bool enabled, bool judge, List<Spot> spots)
    {
        if (content is Panel panel && content.ActualHeight * Scale > 4000)
        {
            foreach (UIElement child in panel.Children)
                if (child is FrameworkElement { Visibility: Visibility.Visible, ActualWidth: > 0, ActualHeight: > 0 } part) CollectWhole(part, enabled, judge, spots);
            return;
        }
        Collect(content, content, new Rect(0, 0, content.ActualWidth, content.ActualHeight), enabled, true, judge, spots);
    }

    private static Panel? FirstPanel(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(node, i);
            if (child is Panel { ActualWidth: > 0, ActualHeight: > 0 } panel) return panel;
            if (FirstPanel(child) is { } found) return found;
        }
        return null;
    }

    private static (string Name, double Minimum)? Describe(FrameworkElement element)
    {
        switch (element)
        {
            case TextBlock { Text.Length: > 0 } block when !string.IsNullOrWhiteSpace(block.Text):
                if (block.Text.All(c => c is >= '\uE000' and <= '\uF8FF')) return ($"icon U+{(int)block.Text[0]:X4}{NameOf(block)}", PixelContrast.LargeMinimum);
                bool large = block.FontSize >= 24 || (block.FontSize >= 18.66 && block.FontWeight.Weight >= FontWeights.SemiBold.Weight);
                return ($"\"{Short(block.Text)}\"{NameOf(block)}", large ? PixelContrast.LargeMinimum : PixelContrast.TextMinimum);
            case TextBox { Text.Length: > 0 } box:
                return ($"typed \"{Short(box.Text)}\"{NameOf(box)}", PixelContrast.TextMinimum);
            case FontIcon icon:
                return ($"icon U+{(icon.Glyph.Length > 0 ? icon.Glyph[0] : 0):X4}{NameOf(icon)}", PixelContrast.LargeMinimum);
            case IconElement icon:
                return (icon.GetType().Name + NameOf(icon), PixelContrast.LargeMinimum);
            default:
                return null;
        }
    }

    private void Add(FrameworkElement element, FrameworkElement surface, Rect clip, string name, double minimum, bool enabled, bool judge, List<Spot> spots)
    {
        FrameworkElement part = element is TextBox ? FindPart(element, "ContentElement") ?? element : element;
        if (part.ActualWidth < 1 || part.ActualHeight < 1) return;
        Rect box = BoxOf(part, surface);
        // A text with a fixed width can draw its letters beyond the width it reports (right or centre aligned in a canvas).
        if (part is TextBlock && !double.IsNaN(part.Width) && part.Width > part.ActualWidth)
            box = part.TransformToVisual(surface).TransformBounds(new Rect(0, 0, part.Width, part.ActualHeight));
        Rect shown = box;
        shown.Intersect(clip);
        if (shown.IsEmpty || shown.Width * shown.Height < box.Width * box.Height / 2)
        {
            _clipped++;
            return;
        }
        // A filled icon can cover most of its box, so only text tells the colour of the surface.
        spots.Add(new Spot(element, surface, shown, name, minimum, enabled, judge && element is not IconElement && !name.StartsWith("icon", StringComparison.Ordinal)));
    }

    private static Rect BoxOf(FrameworkElement element, FrameworkElement surface) =>
        ReferenceEquals(element, surface)
            ? new Rect(0, 0, element.ActualWidth, element.ActualHeight)
            : element.TransformToVisual(surface).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static FrameworkElement? FindPart(DependencyObject node, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(node, i);
            if (child is FrameworkElement element && element.Name == name) return element;
            if (FindPart(child, name) is { } found) return found;
        }
        return null;
    }

    private static string NameOf(FrameworkElement element)
    {
        for (DependencyObject? node = element; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is FrameworkElement { Name.Length: > 0 } named) return " in " + named.Name;
        return "";
    }

    private static string Short(string text)
    {
        string line = text.ReplaceLineEndings(" ");
        return line.Length <= 32 ? line : line[..32] + "...";
    }
}
