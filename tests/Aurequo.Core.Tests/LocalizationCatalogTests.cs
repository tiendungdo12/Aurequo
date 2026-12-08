using System.Globalization;
using Aurequo.Core.Localization;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class LocalizationCatalogTests
{
    [TestMethod]
    public void SupportedDictionaries_HaveExactKeyParityAndNonEmptyStrings()
    {
        var enDict = LocalizationCatalog.GetDictionary(AppLanguage.EnglishUsCode);
        var viDict = LocalizationCatalog.GetDictionary(AppLanguage.VietnameseCode);

        enDict.Should().NotBeNull();
        viDict.Should().NotBeNull();

        enDict!.Keys.Should().BeEquivalentTo(viDict!.Keys,
            "English and Vietnamese dictionaries must stay 100% synchronized.");

        foreach (var kv in enDict)
        {
            kv.Value.Should().NotBeNullOrWhiteSpace($"en-US key '{kv.Key}' must not be blank.");
        }

        foreach (var kv in viDict)
        {
            kv.Value.Should().NotBeNullOrWhiteSpace($"vi-VN key '{kv.Key}' must not be blank.");
        }
    }

    [TestMethod]
    public void FollowSystem_FollowsActiveCultureAndLocalizesItsOwnLabel()
    {
        AppLanguage.ResolveEffectiveCode("system", new CultureInfo("vi-VN")).Should().Be(AppLanguage.VietnameseCode);
        AppLanguage.ResolveEffectiveCode("system", new CultureInfo("en-US")).Should().Be(AppLanguage.EnglishUsCode);
        AppLanguage.ResolveEffectiveCode("system", new CultureInfo("fr-FR")).Should().Be(AppLanguage.EnglishUsCode);

        LocalizationCatalog.Get("system", "Settings.Language.FollowSystem", new CultureInfo("en-US"))
            .Should().Be("Use system setting");
        LocalizationCatalog.Get("system", "Settings.Language.FollowSystem", new CultureInfo("vi-VN"))
            .Should().Be("Mặc định hệ thống");

        LocalizationCatalog.Get("vi-VN", "Settings.Language.FollowSystem")
            .Should().Be("Mặc định hệ thống");
        LocalizationCatalog.Get("en-US", "Settings.Language.FollowSystem")
            .Should().Be("Use system setting");
    }

    [TestMethod]
    [DataRow(null, "system")]
    [DataRow("", "system")]
    [DataRow("system", "system")]
    [DataRow("SYSTEM", "system")]
    [DataRow("en", "en-US")]
    [DataRow("en-US", "en-US")]
    [DataRow("en_us", "en-US")]
    [DataRow("vi", "vi-VN")]
    [DataRow("vi-VN", "vi-VN")]
    [DataRow("vi_vn", "vi-VN")]
    [DataRow("unknown-lang", "system")]
    public void NormalizeSetting_HandlesAliasesAndFallbacks(string? input, string expected)
    {
        AppLanguage.NormalizeSetting(input).Should().Be(expected);
    }
}
