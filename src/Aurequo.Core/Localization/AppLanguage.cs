using System.Globalization;

namespace Aurequo.Core.Localization;

/// <summary>
/// Metadata describing a registered UI display language.
/// </summary>
public sealed record LanguageOption(string Code, string NativeName);

/// <summary>
/// Extensible registry and resolution helpers for Aurequo UI languages.
/// To add a new language, register a <see cref="LanguageOption"/> here and add its dictionary in <see cref="LocalizationCatalog"/>.
/// </summary>
public static class AppLanguage
{
    public const string SystemCode = "system";
    public const string EnglishUsCode = "en-US";
    public const string VietnameseCode = "vi-VN";

    /// <summary>
    /// All explicit languages supported by Aurequo UI.
    /// </summary>
    public static IReadOnlyList<LanguageOption> Supported { get; } =
    [
        new(EnglishUsCode, "English (US)"),
        new(VietnameseCode, "Tiếng Việt")
    ];

    /// <summary>
    /// Normalizes a persisted language preference string into <c>"system"</c>, <c>"en-US"</c>, or <c>"vi-VN"</c>.
    /// </summary>
    public static string NormalizeSetting(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return SystemCode;
        }

        string normalized = value.Trim().Replace('_', '-').ToLowerInvariant();
        if (normalized == SystemCode)
        {
            return SystemCode;
        }

        if (normalized is "en" || normalized.StartsWith("en-", StringComparison.Ordinal))
        {
            return EnglishUsCode;
        }

        if (normalized is "vi" || normalized.StartsWith("vi-", StringComparison.Ordinal))
        {
            return VietnameseCode;
        }

        return SystemCode;
    }

    /// <summary>
    /// Resolves <see cref="AppSettings.Language"/> into a concrete dictionary code (<c>"en-US"</c> or <c>"vi-VN"</c>).
    /// When set to <c>"system"</c>, inspects <paramref name="osCulture"/> (defaulting to <see cref="CultureInfo.CurrentUICulture"/>).
    /// </summary>
    public static string ResolveEffectiveCode(string? languageSetting, CultureInfo? osCulture = null)
    {
        string normalized = NormalizeSetting(languageSetting);
        if (!string.Equals(normalized, SystemCode, StringComparison.Ordinal))
        {
            return normalized;
        }

        CultureInfo culture = osCulture ?? CultureInfo.CurrentUICulture;
        if (culture.Name.StartsWith("vi", StringComparison.OrdinalIgnoreCase)
            || string.Equals(culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase))
        {
            return VietnameseCode;
        }

        return EnglishUsCode;
    }
}
