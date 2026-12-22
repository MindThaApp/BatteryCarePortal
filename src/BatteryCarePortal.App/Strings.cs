using System.Globalization;
using Microsoft.Windows.ApplicationModel.Resources;
using Portal.Core.Localization;

namespace BatteryCarePortal;

internal static class Strings
{
    private static ResourceLoader? _loader;

    /// <summary>True when the UI language is right-to-left (Arabic).</summary>
    public static bool IsRightToLeft { get; private set; }

    /// <summary>Applies the saved language tag (empty = follow Windows display language) before any window is created.</summary>
    public static void Apply(string? tag)
    {
        string effective = string.IsNullOrWhiteSpace(tag) ? ResolveWindowsLanguage() : tag;
        IsRightToLeft = effective.StartsWith("ar", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(tag))
        {
            try
            {
                if (!string.IsNullOrEmpty(Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride))
                    Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = "";
            }
            catch (Exception) { }
            try
            {
                var culture = CultureInfo.GetCultureInfo(effective);
                CultureInfo.DefaultThreadCurrentUICulture = culture;
                CultureInfo.CurrentUICulture = culture;
            }
            catch (CultureNotFoundException) { }
            _loader = null;
            return;
        }
        try
        {
            var culture = CultureInfo.GetCultureInfo(tag);
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }
        catch (CultureNotFoundException) { return; }
        try { Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = tag; }
        catch (Exception) { }
        _loader = null;
    }

    public static string? TryGet(string key)
    {
        try
        {
            _loader ??= new ResourceLoader();
            string value = _loader.GetString(key);
            return string.IsNullOrEmpty(value) ? null : value;
        }
        catch (Exception) { return null; }
    }

    public static string Get(string key) => TryGet(key) ?? key;

    public static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);

    public static IReadOnlyList<string> WindowsLanguages()
    {
        try { return Windows.System.UserProfile.GlobalizationPreferences.Languages.ToList(); }
        catch (Exception) { return [CultureInfo.InstalledUICulture.Name]; }
    }

    public static string ResolveWindowsLanguage() =>
        LanguageList.ResolveStartupLanguage(WindowsLanguages(), SupportedLanguages.All);

    public static string WindowsRegion()
    {
        try { return new Windows.Globalization.GeographicRegion().CodeTwoLetter; }
        catch (Exception) { return ""; }
    }
}
