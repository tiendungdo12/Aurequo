using System.Globalization;

namespace Aurequo.Core.Localization;

/// <summary>
/// Thread-safe, extensible localization catalog for instant runtime language switching without app restarts.
/// </summary>
public static class LocalizationCatalog
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Catalogs =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            [AppLanguage.EnglishUsCode] = StringsEnUs.Entries,
            [AppLanguage.VietnameseCode] = StringsViVn.Entries
        };

    /// <summary>
    /// Gets the localized string for <paramref name="key"/> given the active <paramref name="languageSetting"/>.
    /// Falls back to English (US) and then the key name if missing.
    /// </summary>
    public static string Get(string? languageSetting, string key, CultureInfo? osCulture = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        string effectiveCode = AppLanguage.ResolveEffectiveCode(languageSetting, osCulture);

        if (Catalogs.TryGetValue(effectiveCode, out var dict) && dict.TryGetValue(key, out string? value))
        {
            return value;
        }

        if (Catalogs.TryGetValue(AppLanguage.EnglishUsCode, out var enDict) && enDict.TryGetValue(key, out string? fallback))
        {
            return fallback;
        }

        return key;
    }

    /// <summary>
    /// Formats a localized template string using culture-aware formatting for <paramref name="languageSetting"/>.
    /// </summary>
    public static string Format(string? languageSetting, string key, params object?[] args)
    {
        string effectiveCode = AppLanguage.ResolveEffectiveCode(languageSetting);
        string template = Get(effectiveCode, key);
        try
        {
            return string.Format(CultureInfo.GetCultureInfo(effectiveCode), template, args);
        }
        catch
        {
            return template;
        }
    }

    /// <summary>Returns all registered concrete language codes.</summary>
    public static IReadOnlyCollection<string> RegisteredLanguageCodes => Catalogs.Keys.ToArray();

    /// <summary>Returns the raw dictionary for a concrete language code (used for parity verification).</summary>
    public static IReadOnlyDictionary<string, string>? GetDictionary(string effectiveCode) =>
        Catalogs.TryGetValue(effectiveCode, out var dict) ? dict : null;
}
