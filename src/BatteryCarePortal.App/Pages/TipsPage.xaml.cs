using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Portal.Core.Battery;

namespace BatteryCarePortal.Pages;

public sealed partial class TipsPage : Page
{
    private bool _updating;

    public TipsPage()
    {
        InitializeComponent();
        LayoutHelper.AlignToStart(Column);
        Loaded += (_, _) => Show();
    }

    private void Show()
    {
        _updating = true;
        TipsState state = AppServices.Tips.Load();
        FullChargeSwitch.IsOn = !state.DisabledFamilies.Contains(TipFamily.FullCharge);
        HeatSwitch.IsOn = !state.DisabledFamilies.Contains(TipFamily.Heat);
        DeepSwitch.IsOn = !state.DisabledFamilies.Contains(TipFamily.DeepDischarge);
        _updating = false;

        List.Children.Clear();
        foreach (TipRecord r in Enumerable.Reverse(state.History))
        {
            var box = new StackPanel { Spacing = 4 };
            box.Children.Add(new TextBlock { Text = TipsView.Sentence(r), TextWrapping = TextWrapping.Wrap });
            box.Children.Add(new TextBlock
            {
                Text = r.ShownUtc.ToLocalTime().ToString("d"),
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
            box.Children.Add(new Expander
            {
                Header = Strings.Get("TipsWhyHeader"),
                Content = new TextBlock { Text = TipsView.Why(r), TextWrapping = TextWrapping.Wrap },
            });
            List.Children.Add(box);
        }
        EmptyText.Visibility = state.History.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = state.History.Count == 0 && state.DisabledFamilies.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnFamilyToggled(object sender, RoutedEventArgs e)
    {
        if (_updating) return;
        AppServices.Tips.Update(s =>
        {
            Set(s, TipFamily.FullCharge, FullChargeSwitch.IsOn);
            Set(s, TipFamily.Heat, HeatSwitch.IsOn);
            Set(s, TipFamily.DeepDischarge, DeepSwitch.IsOn);
        });
        Show();
    }

    private static void Set(TipsState s, TipFamily family, bool on)
    {
        s.DisabledFamilies.Remove(family);
        if (!on) s.DisabledFamilies.Add(family);
    }

    // Clears only the app's own tips.json history; settings and battery history are untouched.
    private void OnClear(object sender, RoutedEventArgs e)
    {
        AppServices.Tips.ClearHistory();
        Show();
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (Frame?.CanGoBack == true) Frame.GoBack();
    }
}
