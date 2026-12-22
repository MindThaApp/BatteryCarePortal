namespace Portal.Core.Theming;

/// <summary>One accent brush of the Fluent themes: its key, and the accent shade and opacity it uses in Dark and in Light.</summary>
public readonly record struct AccentBrush(string Key, AccentShade Dark, double DarkOpacity, AccentShade Light, double LightOpacity);

/// <summary>The accent and its lighter and darker shades, named as Windows names them.</summary>
public enum AccentShade { Accent, Light1, Light2, Light3, Dark1, Dark2, Dark3 }

/// <summary>
/// The names of every Fluent brush that shows the accent. The app defines all of them itself (see AppAccent), because a control reads names such as
/// AccentButtonBackground, and those keep the Windows accent when only the brush they stand for is replaced. The names are written out here, taken
/// from generic.xaml of the WinUI package, so nothing has to look through the framework's own dictionaries while the app runs: that stores the
/// colours of the Windows theme in them and makes an app theme that differs from Windows unreadable. AccentThemeResourcesTests compares the list with
/// generic.xaml of the Windows App SDK version the app is built with, so a WinUI update that adds or drops a name is noticed.
/// </summary>
public static class AccentBrushTable
{
    public const string OnAccent = "TextOnAccentFillColorPrimaryBrush";

    /// <summary>A gradient (accent line under a focused text box), built by the app next to the plain brushes.</summary>
    public const string FocusedTextBorder = "TextControlElevationBorderFocusedBrush";

    public static readonly IReadOnlyList<AccentBrush> Brushes =
    [
        new("AccentAAFillColorDefaultBrush", AccentShade.Light2, 1, AccentShade.Dark1, 1),
        new("AccentAAFillColorSecondaryBrush", AccentShade.Light3, 1, AccentShade.Dark2, 1),
        new("AccentAAFillColorTertiaryBrush", AccentShade.Light1, 1, AccentShade.Accent, 1),
        new("AccentFillColorDefaultBrush", AccentShade.Light2, 1, AccentShade.Dark1, 1),
        new("AccentFillColorSecondaryBrush", AccentShade.Light2, 0.9, AccentShade.Dark1, 0.9),
        new("AccentFillColorSelectedTextBackgroundBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("AccentFillColorTertiaryBrush", AccentShade.Light2, 0.8, AccentShade.Dark1, 0.8),
        new("AccentTextFillColorPrimaryBrush", AccentShade.Light3, 1, AccentShade.Dark2, 1),
        new("AccentTextFillColorSecondaryBrush", AccentShade.Light3, 1, AccentShade.Dark3, 1),
        new("AccentTextFillColorTertiaryBrush", AccentShade.Light2, 1, AccentShade.Dark1, 1),
        new("ContentDialogBorderThemeBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemControlBackgroundAccentBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemControlBackgroundAccentRevealBorderBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemControlDisabledAccentBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemControlForegroundAccentBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemControlHighlightAccent2RevealBackgroundBrush", AccentShade.Dark2, 1, AccentShade.Light2, 1),
        new("SystemControlHighlightAccent3RevealAccent2BackgroundBrush", AccentShade.Dark3, 1, AccentShade.Light3, 1),
        new("SystemControlHighlightAccent3RevealBackgroundBrush", AccentShade.Dark3, 1, AccentShade.Light3, 1),
        new("SystemControlHighlightAccentBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemControlHighlightAccentRevealBackgroundBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemControlHighlightAccentRevealBorderBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemControlHighlightAltAccentBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemControlHighlightAltListAccentHighBrush", AccentShade.Accent, 0.9, AccentShade.Accent, 0.7),
        new("SystemControlHighlightAltListAccentLowBrush", AccentShade.Accent, 0.6, AccentShade.Accent, 0.4),
        new("SystemControlHighlightAltListAccentMediumBrush", AccentShade.Accent, 0.8, AccentShade.Accent, 0.6),
        new("SystemControlHighlightListAccentHighBrush", AccentShade.Accent, 0.9, AccentShade.Accent, 0.7),
        new("SystemControlHighlightListAccentLowBrush", AccentShade.Accent, 0.6, AccentShade.Accent, 0.4),
        new("SystemControlHighlightListAccentMediumBrush", AccentShade.Accent, 0.8, AccentShade.Accent, 0.6),
        new("SystemControlHighlightListAccentMediumLowBrush", AccentShade.Accent, 0.75, AccentShade.Accent, 0.75),
        new("SystemControlHighlightListAccentVeryHighBrush", AccentShade.Accent, 0.9, AccentShade.Accent, 0.9),
        new("SystemControlHyperlinkTextBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemControlRevealFocusVisualBrush", AccentShade.Accent, 1, AccentShade.Accent, 1),
        new("SystemFillColorAttentionBrush", AccentShade.Light2, 1, AccentShade.Accent, 1),
    ];

    /// <summary>Other names for the same brush: a control that asks for one of these gets the brush of the key.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Aliases = new Dictionary<string, string[]>
    {
        ["AccentFillColorDefaultBrush"] =
        [
            "AccentButtonBackground", "AppBarToggleButtonBackgroundChecked", "CalendarViewSelectedBorderBrush", "CalendarViewTodayBackground",
            "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillIndeterminate", "CheckBoxCheckBackgroundStrokeChecked",
            "CheckBoxCheckBackgroundStrokeIndeterminate", "ComboBoxItemPillFillBrush", "CommandBarFlyoutAppBarButtonBackgroundChecked",
            "GridViewItemCheckBoxSelectedBrush", "GridViewItemSelectedBorderBrush", "InfoBadgeBackground", "ItemContainerSelectionVisualBackground",
            "ItemContainerSelectionVisualPointerOverBackground", "ItemContainerSelectionVisualPressedBackground", "ListViewItemCheckBoxSelectedBrush",
            "ListViewItemMultiArrangeOverlayTextBackground", "ListViewItemSelectionIndicatorBrush", "ListViewItemSelectionIndicatorPointerOverBrush",
            "ListViewItemSelectionIndicatorPressedBrush", "NavigationViewSelectionIndicatorForeground", "PagerControlSelectionIndicatorForeground",
            "PersonPictureEllipseBadgeFillThemeBrush", "PivotHeaderItemSelectedPipeFill", "ProgressBarForeground", "ProgressRingForegroundThemeBrush",
            "RadioButtonOuterEllipseCheckedFill", "RadioButtonOuterEllipseCheckedStroke", "RatingControlPointerOverSelectedForeground",
            "RatingControlSelectedForeground", "SelectorBarItemPillFill", "SliderThumbBackground", "SliderTrackValueFill", "SplitButtonBackgroundChecked",
            "SwipeItemPostThresholdExecuteBackground", "ToggleButtonBackgroundChecked", "ToggleSwitchFillOn", "ToggleSwitchStrokeOn",
            "TreeViewItemSelectionIndicatorForeground", "TreeViewItemSelectionIndicatorForegroundPointerOver", "TreeViewItemSelectionIndicatorForegroundPressed",
            "VerticalThumbBrush",
        ],
        ["AccentFillColorSecondaryBrush"] =
        [
            "AccentButtonBackgroundPointerOver", "AppBarToggleButtonBackgroundCheckedPointerOver", "CalendarViewSelectedHoverBorderBrush",
            "CalendarViewTodayHoverBackground", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillIndeterminatePointerOver",
            "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "CheckBoxCheckBackgroundStrokeIndeterminatePointerOver",
            "CommandBarFlyoutAppBarButtonBackgroundCheckedPointerOver", "GridViewItemCheckBoxSelectedPointerOverBrush", "GridViewItemSelectedPointerOverBorderBrush",
            "ListViewItemCheckBoxSelectedPointerOverBrush", "RadioButtonOuterEllipseCheckedFillPointerOver", "RadioButtonOuterEllipseCheckedStrokePointerOver",
            "SliderThumbBackgroundPointerOver", "SliderTrackValueFillPointerOver", "SplitButtonBackgroundCheckedPointerOver", "ToggleButtonBackgroundCheckedPointerOver",
            "ToggleSwitchFillOnPointerOver", "ToggleSwitchStrokeOnPointerOver",
        ],
        ["AccentFillColorTertiaryBrush"] =
        [
            "AccentButtonBackgroundPressed", "AppBarToggleButtonBackgroundCheckedPressed", "CalendarViewTodayBlackoutBackground", "CalendarViewTodayPressedBackground",
            "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundFillIndeterminatePressed", "CheckBoxCheckBackgroundStrokeCheckedPressed",
            "CheckBoxCheckBackgroundStrokeIndeterminatePressed", "CommandBarFlyoutAppBarButtonBackgroundCheckedPressed", "GridViewItemCheckBoxSelectedPressedBrush",
            "GridViewItemSelectedPressedBorderBrush", "ListViewItemCheckBoxSelectedPressedBrush", "RadioButtonOuterEllipseCheckedFillPressed",
            "RadioButtonOuterEllipseCheckedStrokePressed", "SliderThumbBackgroundPressed", "SliderTrackValueFillPressed", "SplitButtonBackgroundCheckedPressed",
            "ToggleButtonBackgroundCheckedPressed", "ToggleSwitchFillOnPressed", "ToggleSwitchStrokeOnPressed",
        ],
        ["AccentTextFillColorPrimaryBrush"] =
        [
            "CalendarViewSelectedForeground", "CalendarViewSelectedHoverForeground", "HyperlinkButtonForeground", "HyperlinkForeground",
            "InfoBarHyperlinkButtonForeground",
        ],
        ["AccentTextFillColorTertiaryBrush"] =
        [
            "CalendarViewSelectedPressedForeground", "HyperlinkButtonForegroundPressed", "HyperlinkForegroundPressed",
        ],
        ["SystemControlHighlightAccent3RevealBackgroundBrush"] =
        [
            "ComboBoxItemRevealBackgroundSelected", "ComboBoxItemRevealBackgroundSelectedUnfocused", "ListViewItemRevealBackgroundSelected",
        ],
        ["SystemControlHighlightAccent2RevealBackgroundBrush"] =
        [
            "ComboBoxItemRevealBackgroundSelectedPointerOver", "GridViewItemRevealBackgroundSelectedPointerOver", "ListViewItemRevealBackgroundSelectedPointerOver",
        ],
        ["SystemControlHighlightAccent3RevealAccent2BackgroundBrush"] =
        [
            "ComboBoxItemRevealBackgroundSelectedPressed", "GridViewItemRevealBackgroundSelectedPressed", "ListViewItemRevealBackgroundSelectedPressed",
        ],
        ["AccentAAFillColorDefaultBrush"] =
        [
            "DatePickerFlyoutPresenterHighlightFill", "TimePickerFlyoutPresenterHighlightFill",
        ],
        ["SystemControlHighlightAccentRevealBackgroundBrush"] =
        [
            "GridViewItemRevealBackgroundSelected", "MenuFlyoutSubItemRevealBackgroundPressed", "ToggleButtonRevealBackgroundChecked",
            "ToggleButtonRevealBackgroundCheckedPointerOver",
        ],
        ["SystemControlHyperlinkTextBrush"] =
        [
            "HubSectionHeaderButtonForeground",
        ],
        ["AccentTextFillColorSecondaryBrush"] =
        [
            "HyperlinkButtonForegroundPointerOver", "HyperlinkForegroundPointerOver",
        ],
        ["SystemFillColorAttentionBrush"] =
        [
            "InfoBarInformationalSeverityIconBackground",
        ],
        ["SystemControlBackgroundAccentBrush"] =
        [
            "JumpListDefaultEnabledBackground",
        ],
        ["SystemControlHighlightListAccentLowBrush"] =
        [
            "ListBoxItemBackgroundSelected", "ListBoxItemSelectedBackgroundThemeBrush",
        ],
        ["SystemControlHighlightListAccentMediumBrush"] =
        [
            "ListBoxItemBackgroundSelectedPointerOver",
        ],
        ["SystemControlHighlightListAccentHighBrush"] =
        [
            "ListBoxItemBackgroundSelectedPressed",
        ],
        ["SystemControlHighlightAltAccentBrush"] =
        [
            "PivotHeaderItemFocusPipeFill",
        ],
        ["TextControlElevationBorderFocusedBrush"] =
        [
            "TextControlBorderBrushFocused",
        ],
        ["AccentFillColorSelectedTextBackgroundBrush"] =
        [
            "TextControlSelectionHighlightColor",
        ],
        ["SystemControlHighlightAccentBrush"] =
        [
            "TopNavigationViewItemRevealBackgroundFocused",
        ],
        [OnAccent] =
        [
            "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AppBarToggleButtonCheckGlyphForegroundChecked",
            "AppBarToggleButtonCheckGlyphForegroundCheckedPointerOver", "AppBarToggleButtonForegroundChecked", "AppBarToggleButtonForegroundCheckedPointerOver",
            "CalendarViewTodayBlackoutForeground", "CalendarViewTodayForeground", "CalendarViewTodaySelectedInnerBorderBrush", "CheckBoxCheckGlyphForegroundChecked",
            "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundIndeterminate", "CheckBoxCheckGlyphForegroundIndeterminatePointerOver",
            "CheckBoxCheckGlyphForegroundUnchecked", "CheckBoxCheckGlyphForegroundUncheckedPointerOver", "CheckBoxCheckGlyphForegroundUncheckedPressed",
            "CommandBarFlyoutAppBarButtonForegroundChecked", "CommandBarFlyoutAppBarButtonForegroundCheckedPointerOver", "GridViewItemCheckBrush",
            "GridViewItemDragForeground", "InfoBadgeForeground", "ListViewItemCheckBrush", "ListViewItemDragForeground", "ListViewItemMultiArrangeOverlayTextBorder",
            "PersonPictureEllipseBadgeForegroundThemeBrush", "RadioButtonCheckGlyphFill", "RadioButtonCheckGlyphFillPointerOver",
            "RadioButtonCheckGlyphFillPressed", "SplitButtonForegroundChecked", "SplitButtonForegroundCheckedPointerOver", "SwipeItemPostThresholdExecuteForeground",
            "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPointerOver", "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver",
            "ToggleSwitchKnobFillOnPressed",
        ],
    };

    /// <summary>Accent names the app leaves alone: acrylic brushes and a calendar border, which no page uses, and a disabled glyph that is a plain colour.</summary>
    public static readonly IReadOnlyList<string> NotUsed =
    [
        "AccentAcrylicBackgroundFillColorBaseBrush", "AccentAcrylicBackgroundFillColorDefaultBrush", "AccentAcrylicInAppFillColorBaseBrush",
        "AccentAcrylicInAppFillColorDefaultBrush", "CalendarViewFocusBorderBrush", "RadioButtonCheckGlyphFillDisabled", "SystemControlAccentAcrylicElementAccentMediumHighBrush",
        "SystemControlAccentAcrylicWindowAccentMediumHighBrush", "SystemControlAccentDark1AcrylicElementAccentDark1Brush",
        "SystemControlAccentDark1AcrylicWindowAccentDark1Brush", "SystemControlAccentDark2AcrylicElementAccentDark2MediumHighBrush",
        "SystemControlAccentDark2AcrylicWindowAccentDark2MediumHighBrush",
    ];
}
