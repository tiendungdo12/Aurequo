using Aurequo.Core.Models;
using FluentAssertions;

namespace Aurequo.Core.Tests;

[TestClass]
public class SeasonalThemeTests
{
    [TestMethod]
    [DataRow(2026, 12, 1, SeasonalThemeKind.None)]
    [DataRow(2026, 12, 25, SeasonalThemeKind.None)]
    [DataRow(2026, 12, 30, SeasonalThemeKind.None)]
    [DataRow(2026, 12, 31, SeasonalThemeKind.NewYear)]
    [DataRow(2027, 1, 1, SeasonalThemeKind.NewYear)]
    [DataRow(2027, 1, 3, SeasonalThemeKind.NewYear)]
    [DataRow(2027, 1, 4, SeasonalThemeKind.None)]
    [DataRow(2026, 2, 10, SeasonalThemeKind.LunarNewYear)] // 23 tháng Chạp (Bính Ngọ)
    [DataRow(2026, 2, 17, SeasonalThemeKind.LunarNewYear)] // Mùng 1 Tết Bính Ngọ 2026
    [DataRow(2026, 2, 23, SeasonalThemeKind.LunarNewYear)] // Mùng 7 Tết Bính Ngọ 2026
    [DataRow(2026, 2, 24, SeasonalThemeKind.None)]
    [DataRow(2027, 1, 30, SeasonalThemeKind.LunarNewYear)] // 23 tháng Chạp (Đinh Mùi)
    [DataRow(2027, 2, 6, SeasonalThemeKind.LunarNewYear)]  // Mùng 1 Tết Đinh Mùi 2027
    [DataRow(2027, 2, 12, SeasonalThemeKind.LunarNewYear)] // Mùng 7 Tết Đinh Mùi 2027
    [DataRow(2026, 7, 15, SeasonalThemeKind.None)]
    public void Resolve_AutoMode_MatchesNewYearAndLunarNewYearWindows(
        int year,
        int month,
        int day,
        SeasonalThemeKind expected)
    {
        var date = new DateOnly(year, month, day);
        SeasonalThemeResolver.Resolve(SeasonalThemeResolver.AutoMode, date).Should().Be(expected);
    }

    [TestMethod]
    public void Resolve_ManualOverrides_IgnoreCalendarDate_AndFallbackLegacyChristmasToAuto()
    {
        var midSummer = new DateOnly(2026, 7, 10);
        var newYearDay = new DateOnly(2027, 1, 1);

        SeasonalThemeResolver.Resolve(SeasonalThemeResolver.NoneMode, newYearDay).Should().Be(SeasonalThemeKind.None);
        SeasonalThemeResolver.Resolve(SeasonalThemeResolver.NewYearMode, midSummer).Should().Be(SeasonalThemeKind.NewYear);
        SeasonalThemeResolver.Resolve(SeasonalThemeResolver.LunarNewYearMode, midSummer).Should().Be(SeasonalThemeKind.LunarNewYear);

        // Legacy persisted "Christmas" from v1.0.2 falls back safely to Auto mode
        SeasonalThemeResolver.NormalizeSetting("Christmas").Should().Be(SeasonalThemeResolver.AutoMode);
        SeasonalThemeResolver.Resolve("Christmas", midSummer).Should().Be(SeasonalThemeKind.None);
        SeasonalThemeResolver.Resolve("Christmas", newYearDay).Should().Be(SeasonalThemeKind.NewYear);
    }

    [TestMethod]
    public void GetVietnameseLunarNewYearDate_AndCanChi_MatchExpectedVietnameseDates()
    {
        SeasonalThemeResolver.GetVietnameseLunarNewYearDate(2026).Should().Be(new DateOnly(2026, 2, 17));
        SeasonalThemeResolver.GetLunarYearCanChi(2026).Should().Be("Bính Ngọ");

        SeasonalThemeResolver.GetVietnameseLunarNewYearDate(2027).Should().Be(new DateOnly(2027, 2, 6));
        SeasonalThemeResolver.GetLunarYearCanChi(2027).Should().Be("Đinh Mùi");
    }
}
