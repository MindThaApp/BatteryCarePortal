using System.Reflection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Portal.Core.Battery;

namespace BatteryCarePortal;

/// <summary>What's new: 3-4 highlight cards from the release's embedded JSON, each with a Show me link, one Close button, Esc closes.</summary>
internal sealed class WhatsNewWindow : Window
{
    private const int WidthDip = 520;
    private const int HeightDip = 600;

    private WhatsNewWindow(Window owner, WhatsNewWindowViewState state)
    {
        AppIcon.Apply(this);
        Title = Strings.Get("WhatsNewTitle");
        var cards = new StackPanel { Spacing = 8 };
        if (state.ShowCardsList)
        {
            foreach (WhatsNewCardState card in state.Cards) cards.Children.Add(BuildCard(card));
        }

        var close = new Button
        {
            Content = Strings.Get("WhatsNewClose"),
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = state.ShowCloseButton ? Visibility.Visible : Visibility.Collapsed,
            IsEnabled = state.CanClose,
        };
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(close, Strings.Get("WhatsNewCloseTip"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(close, Strings.Get("WhatsNewCloseHelp"));
        close.Click += (_, _) => Close();

        var layout = new Grid { Padding = new Thickness(24), RowSpacing = 12 };
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });
        layout.Children.Add(new TextBlock
        {
            Text = string.Format(Strings.Get("WhatsNewHeading"), state.DisplayVersion),
            Style = (Style)Application.Current.Resources["TitleTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            IsTabStop = false,
        });
        var scroll = new ScrollViewer { Content = cards };
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        Grid.SetRow(close, 2);
        layout.Children.Add(close);

        if (state.CanDismissWithEscape)
        {
            var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
            escape.Invoked += (_, args) => { args.Handled = true; Close(); };
            layout.KeyboardAccelerators.Add(escape);
        }

        Content = layout;
        AppAppearance.AttachExtra(this, layout);
        if (AppWindow.Presenter is OverlappedPresenter presenter) { presenter.IsMaximizable = false; presenter.IsMinimizable = false; }
        WindowPlacement.CenterOn(this, owner, WidthDip, HeightDip);
        // Registered last, so it is the last step of every close: an open tooltip left to the XAML shutdown crashes the process.
        Closed += (_, _) => Portal.Core.UI.WindowTeardown.CloseOpenToolTips(Content?.XamlRoot);
    }

    private static Border BuildCard(WhatsNewCardState card)
    {
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(new TextBlock { Text = card.Title, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, IsTabStop = false });
        body.Children.Add(new TextBlock { Text = card.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        if (card.ShowNavigateLink)
        {
            var show = new HyperlinkButton
            {
                Content = Strings.Get("WhatsNewShowMe"),
                Padding = new Thickness(0),
                IsEnabled = card.CanNavigate,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(show, string.Format(Strings.Get("WhatsNewShowMeNamed"), card.Title));
            var showTip = string.Format(Strings.Get("WhatsNewShowMeTip"), card.Title);
            Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(show, showTip);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(show, showTip);
            show.Click += (_, _) => App.Instance?.OpenPage(card.TargetPage);
            body.Children.Add(show);
        }
        var cardBorder = new Border
        {
            Padding = new Thickness(16, 12, 16, 12),
            CornerRadius = (CornerRadius)Application.Current.Resources["BcpCardRadius"],
            BorderThickness = new Thickness(1),
            Child = body,
        };
        Controls.ThemeResources.Bind(cardBorder, Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        Controls.ThemeResources.Bind(cardBorder, Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return cardBorder;
    }

    /// <summary>The release highlights for a version (major.minor.build), read from the embedded file; null when there is none.</summary>
    public static WhatsNewRelease? Load(string version)
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"WhatsNew.{version}.json");
            if (stream is null) return null;
            using var reader = new StreamReader(stream);
            return WhatsNewLogic.Parse(reader.ReadToEnd());
        }
        catch (Exception) { return null; }
    }

    /// <summary>Opens the window for this version. False when the release has no highlights file.</summary>
    public static bool TryShow(Window owner, string version)
    {
        WhatsNewWindowViewState state = StateFor(version);
        if (!state.CanShowWindow) return false;
        TestMode.Present(new WhatsNewWindow(owner, state));
        return true;
    }

    /// <summary>Whether this version has highlights to show.</summary>
    public static bool HasFor(string version) => StateFor(version).CanShowWindow;

    private static WhatsNewWindowViewState StateFor(string version) => WhatsNewWindowStateModel.Evaluate(new WhatsNewWindowInput(
            Release: Load(version),
            IsManualOpen: true,
            WelcomeThisLaunch: false,
            LastSeenVersion: null,
            CurrentVersion: version,
            CanNavigateToPages: App.Instance is not null));
}
