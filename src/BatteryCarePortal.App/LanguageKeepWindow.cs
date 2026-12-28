using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Portal.Core.Battery;
using Portal.Core.Localization;
using Portal.Core.UI;
using Windows.Graphics;

namespace BatteryCarePortal;

/// <summary>
/// Shown after a language switch. The text is in the new language with the previous language under it, so someone who
/// cannot read the new one can still find the way back. Closing the window counts as going back.
/// </summary>
internal sealed class LanguageKeepWindow : Window
{
    private readonly BatterySettings _settings;
    private readonly LanguagePromptText? _previous;
    private readonly Action _keep;
    private readonly Action _goBack;
    private readonly Action _timedOut;
    private readonly TextBlock _newCountdown;
    private readonly TextBlock _oldCountdown;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _timer;
    private bool _done;

    public LanguageKeepWindow(BatterySettings settings, Action keep, Action goBack, Action timedOut)
    {
        _settings = settings;
        _previous = settings.PendingLanguageRevertText;
        _keep = keep;
        _goBack = goBack;
        _timedOut = timedOut;
        string? newTag = string.IsNullOrEmpty(settings.Language) ? null : settings.Language;
        string newName = SupportedLanguages.All.FirstOrDefault(l => l.Tag == newTag)?.NativeName ?? settings.Language ?? "";

        Title = Strings.Get("Language_Keep_Title");
        AppIcon.Apply(this);
        SystemBackdrop = new MicaBackdrop();

        var secondary = (Style)Application.Current.Resources["SecondaryTextStyle"];
        var panel = new StackPanel { Spacing = 6, Padding = new Thickness(28, 24, 28, 24) };
        panel.Children.Add(new TextBlock { Text = Strings.Get("Language_Keep_Title"), Style = (Style)Application.Current.Resources["TitleTextBlockStyle"], TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        panel.Children.Add(new TextBlock { Text = Strings.Format("Language_Keep_Body", newName), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        _newCountdown = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        Typography.SetNumeralAlignment(_newCountdown, FontNumeralAlignment.Tabular);
        panel.Children.Add(_newCountdown);

        if (_previous is not null)
        {
            panel.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 10, 0, 10), Style = (Style)Application.Current.Resources["DividerStyle"] });
            panel.Children.Add(new TextBlock { Text = _previous.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Style = secondary, IsTextSelectionEnabled = true });
            panel.Children.Add(new TextBlock { Text = _previous.Body, TextWrapping = TextWrapping.Wrap, Style = secondary, IsTextSelectionEnabled = true });
        }
        _oldCountdown = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = secondary, IsTextSelectionEnabled = true };
        Typography.SetNumeralAlignment(_oldCountdown, FontNumeralAlignment.Tabular);
        if (_previous is not null) panel.Children.Add(_oldCountdown);

        Button keepButton = Choice("Language_Keep_Button", _previous?.Keep);
        keepButton.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        keepButton.Click += (_, _) => Finish(_keep);
        AutomationProperties.SetName(keepButton, Strings.Get("Language_Keep_Button"));

        Button backButton = Choice("Language_GoBack_Button", _previous?.GoBack);
        backButton.Click += (_, _) => Finish(_goBack);
        AutomationProperties.SetName(backButton, Strings.Get("Language_GoBack_Button"));

        var buttons = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 18, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(backButton, 1);
        buttons.Children.Add(keepButton);
        buttons.Children.Add(backButton);
        panel.Children.Add(buttons);
        Content = panel;
        AppAppearance.AttachExtra(this, panel);

        var enter = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Enter };
        enter.Invoked += (_, e) => { e.Handled = true; Finish(_keep); };
        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, e) => { e.Handled = true; Finish(_goBack); };
        panel.KeyboardAccelerators.Add(enter);
        panel.KeyboardAccelerators.Add(escape);

        AppWindow.Resize(new SizeInt32(520, 470));
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsAlwaysOnTop = true;
            p.IsMaximizable = false;
            p.IsResizable = false;
        }
        AppWindow.Closing += (_, _) => Finish(_goBack);
        Closed += (_, _) => WindowTeardown.CloseOpenToolTips(Content?.XamlRoot);

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => Tick();
        UpdateText(LanguageRevert.Window);
    }

    private Button Choice(string key, string? old)
    {
        var secondary = (Style)Application.Current.Resources["SecondaryTextStyle"];
        var text = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        text.Children.Add(new TextBlock { Text = Strings.Get(key), FontSize = 18, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
        if (!string.IsNullOrEmpty(old) && old != Strings.Get(key))
            text.Children.Add(new TextBlock { Text = old, FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Style = secondary });
        return new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 64 };
    }

    public void ShowPrompt(TimeSpan remaining)
    {
        UpdateText(remaining);
        _timer.Start();
        TestMode.Present(this);
    }

    private void Tick()
    {
        RevertDecision decision = LanguageRevert.Evaluate(_settings, DateTimeOffset.Now);
        if (decision.Action == RevertAction.AskToKeep) UpdateText(decision.Remaining);
        else Finish(_timedOut);
    }

    private void UpdateText(TimeSpan remaining)
    {
        int seconds = (int)Math.Ceiling(remaining.TotalSeconds);
        _newCountdown.Text = Strings.Format("Language_Keep_Countdown", seconds);
        if (_previous is not null) _oldCountdown.Text = _previous.CountdownFor(seconds);
    }

    public void Quit()
    {
        _done = true;
        _timer.Stop();
        try { Close(); } catch (Exception) { }
    }

    private void Finish(Action action)
    {
        if (_done) return;
        _done = true;
        _timer.Stop();
        action();
    }
}
