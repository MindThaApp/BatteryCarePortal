using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Portal.Core.Localization;

namespace Portal.Core.UI;

/// <summary>
/// Text lookup for the shared controls. The host app can set <see cref="Resolver"/> to answer from its own (translated)
/// resources; anything it returns null for looks up the embedded PowerFlow resource for the active UI language and falls back to English.
/// </summary>
public static class Localization
{
    private static readonly ConcurrentDictionary<string, Dictionary<string, string>> Maps = new(StringComparer.OrdinalIgnoreCase);

    public static Func<string, string?>? Resolver { get; set; }

    public static string? TryGet(string key)
    {
        if (Resolver?.Invoke(key) is { Length: > 0 } resolved) return resolved;
        string tag = ActiveTag();
        if (!string.Equals(tag, SupportedLanguages.Fallback, StringComparison.OrdinalIgnoreCase)
            && ForLanguage(tag).TryGetValue(key, out string? localized) && localized.Length > 0)
            return localized;
        return ForLanguage(SupportedLanguages.Fallback).GetValueOrDefault(key);
    }

    public static string Get(string key) => TryGet(key) ?? string.Empty;

    public static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, Get(key), args);

    private static string ActiveTag() =>
        LanguageList.Match(CultureInfo.CurrentUICulture.Name, SupportedLanguages.All)?.Tag ?? SupportedLanguages.Fallback;

    private static Dictionary<string, string> ForLanguage(string tag) =>
        Maps.GetOrAdd(tag, LoadLanguage);

    private static Dictionary<string, string> LoadLanguage(string tag)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        Assembly assembly = typeof(Localization).Assembly;
        using Stream? stream = assembly.GetManifestResourceStream($"Portal.Core.UI.PowerFlow.{tag}.resw");
        if (stream is null) return map;
        foreach (XElement data in XDocument.Load(stream).Root!.Elements("data"))
            map[(string)data.Attribute("name")!] = data.Element("value")?.Value ?? string.Empty;
        return map;
    }
}

/// <summary>The user's motion choice. Windows leaves it to the system animation switch; Reduced keeps fades only; Off runs no optional animation.</summary>
public enum UiMotionMode { FollowWindows, Reduced, Off }

public static class UiMotion
{
    public static UiMotionMode Mode { get; set; }
}

/// <summary>Lets the host app tell the shared controls to skip animation (for example after a crash loop).</summary>
public static class UiSafeMode
{
    public static bool Enabled { get; set; }
}
