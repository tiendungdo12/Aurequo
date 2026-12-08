using System.Globalization;
using Aurequo.Core.Localization;
using Aurequo.Core.Models;

namespace Aurequo.App.Localization;

/// <summary>
/// Presentation-layer localization facade wrapping <see cref="LocalizationCatalog"/>
/// so Reactor components re-evaluate immediately when <see cref="AppSettings.Language"/> changes.
/// </summary>
public static class AppStrings
{
    public static string ResolveLanguageCode(AppSettings? settings) =>
        AppLanguage.ResolveEffectiveCode(settings?.Language);

    public static string Get(string? languageSetting, string key) =>
        LocalizationCatalog.Get(languageSetting, key);

    public static string Format(string? languageSetting, string key, params object?[] args) =>
        LocalizationCatalog.Format(languageSetting, key, args);

    public static CultureInfo ResolveCulture(string? languageSetting) =>
        CultureInfo.GetCultureInfo(AppLanguage.ResolveEffectiveCode(languageSetting));
}
