using System.Globalization;

namespace Aurequo.Core.Models;

/// <summary>
/// Supported seasonal celebration themes across Aurequo.
/// </summary>
public enum SeasonalThemeKind
{
    None = 0,
    Christmas = 1,
    NewYear = 2,
    LunarNewYear = 3
}

/// <summary>
/// Schedule snapshot describing the active and upcoming seasonal dates for UI display.
/// </summary>
public sealed record SeasonalHolidaySchedule(
    SeasonalThemeKind ActiveKind,
    DateOnly ChristmasStart,
    DateOnly NewYearDate,
    DateOnly LunarNewYearDate,
    string LunarCanChiYear);

/// <summary>
/// Resolves seasonal theme settings and exact Vietnam UTC+7 holiday windows
/// for Christmas (December), Gregorian New Year (Jan 1), and Vietnamese Lunar New Year (Tết Âm Lịch).
/// </summary>
public static class SeasonalThemeResolver
{
    public const string AutoMode = "Auto";
    public const string NoneMode = "None";
    public const string ChristmasMode = "Christmas";
    public const string NewYearMode = "NewYear";
    public const string LunarNewYearMode = "LunarNewYear";

    public static readonly string[] SettingModes =
    [
        AutoMode,
        NoneMode,
        ChristmasMode,
        NewYearMode,
        LunarNewYearMode
    ];

    private static readonly IReadOnlyDictionary<int, DateOnly> ExactVietnamLunarNewYearDates =
        new Dictionary<int, DateOnly>
        {
            [2024] = new DateOnly(2024, 2, 10),
            [2025] = new DateOnly(2025, 1, 29),
            [2026] = new DateOnly(2026, 2, 17),
            [2027] = new DateOnly(2027, 2, 6),
            [2028] = new DateOnly(2028, 1, 26),
            [2029] = new DateOnly(2029, 2, 13),
            [2030] = new DateOnly(2030, 2, 3),
            [2031] = new DateOnly(2031, 1, 23),
            [2032] = new DateOnly(2032, 2, 11),
            [2033] = new DateOnly(2033, 1, 31),
            [2034] = new DateOnly(2034, 2, 19),
            [2035] = new DateOnly(2035, 2, 8)
        };

    private static readonly string[] ThienCan =
        ["Canh", "Tân", "Nhâm", "Quý", "Giáp", "Ất", "Bính", "Đinh", "Mậu", "Kỷ"];

    private static readonly string[] DiaChi =
        ["Thân", "Dậu", "Tuất", "Hợi", "Tý", "Sửu", "Dần", "Mão", "Thìn", "Tỵ", "Ngọ", "Mùi"];

    /// <summary>
    /// Normalizes a persisted seasonal theme setting value to one of the canonical mode strings.
    /// </summary>
    public static string NormalizeSetting(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return AutoMode;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "auto" => AutoMode,
            "none" or "off" or "disabled" => NoneMode,
            "christmas" or "xmas" or "giangsinh" => ChristmasMode,
            "newyear" or "new-year" or "new_year" or "jan1" or "tetduonglich" => NewYearMode,
            "lunarnewyear" or "lunar-new-year" or "lunar_new_year" or "tet" or "tetamlich" => LunarNewYearMode,
            _ => AutoMode
        };
    }

    /// <summary>
    /// Resolves the effective <see cref="SeasonalThemeKind"/> from a setting string and local calendar date.
    /// </summary>
    public static SeasonalThemeKind Resolve(string? setting, DateOnly? localDate = null)
    {
        string normalized = NormalizeSetting(setting);
        switch (normalized)
        {
            case NoneMode:
                return SeasonalThemeKind.None;
            case ChristmasMode:
                return SeasonalThemeKind.Christmas;
            case NewYearMode:
                return SeasonalThemeKind.NewYear;
            case LunarNewYearMode:
                return SeasonalThemeKind.LunarNewYear;
            default:
                return ResolveForDate(localDate ?? DateOnly.FromDateTime(DateTime.Now));
        }
    }

    /// <summary>
    /// Resolves the automatic seasonal celebration for <paramref name="date"/>:
    /// Christmas (Dec 1 – Dec 30), New Year (Dec 31 – Jan 3), and Lunar New Year (23 tháng Chạp through Mùng 7 Tết).
    /// </summary>
    public static SeasonalThemeKind ResolveForDate(DateOnly date)
    {
        if (date.Month == 12 && date.Day >= 1 && date.Day <= 30)
        {
            return SeasonalThemeKind.Christmas;
        }

        if ((date.Month == 12 && date.Day == 31) || (date.Month == 1 && date.Day <= 3))
        {
            return SeasonalThemeKind.NewYear;
        }

        if (IsInLunarNewYearWindow(date, date.Year) || IsInLunarNewYearWindow(date, date.Year + 1))
        {
            return SeasonalThemeKind.LunarNewYear;
        }

        return SeasonalThemeKind.None;
    }

    /// <summary>
    /// Returns the Gregorian date of Mùng 1 Tết Âm Lịch (Vietnam UTC+7) for <paramref name="gregorianYear"/>.
    /// </summary>
    public static DateOnly GetVietnameseLunarNewYearDate(int gregorianYear)
    {
        if (ExactVietnamLunarNewYearDates.TryGetValue(gregorianYear, out DateOnly exact))
        {
            return exact;
        }

        var cal = new ChineseLunisolarCalendar();
        int clampedYear = Math.Clamp(gregorianYear, cal.MinSupportedDateTime.Year + 1, cal.MaxSupportedDateTime.Year - 1);
        DateTime approx = new(clampedYear, 2, 1);
        int lunarYear = cal.GetYear(approx);
        if (cal.GetMonth(approx) >= 11)
        {
            lunarYear++;
        }

        DateTime dt = cal.ToDateTime(lunarYear, 1, 1, 0, 0, 0, 0);
        return DateOnly.FromDateTime(dt);
    }

    /// <summary>
    /// Returns the Vietnamese Can-Chi zodiac name for the given lunar year (e.g. "Bính Ngọ", "Đinh Mùi").
    /// </summary>
    public static string GetLunarYearCanChi(int year)
    {
        int canIndex = ((year % 10) + 10) % 10;
        int chiIndex = ((year % 12) + 12) % 12;
        return $"{ThienCan[canIndex]} {DiaChi[chiIndex]}";
    }

    /// <summary>
    /// Computes the active theme and the next upcoming holiday dates for Settings display.
    /// </summary>
    public static SeasonalHolidaySchedule GetSchedule(string? setting, DateOnly? localDate = null)
    {
        DateOnly today = localDate ?? DateOnly.FromDateTime(DateTime.Now);
        SeasonalThemeKind active = Resolve(setting, today);

        DateOnly christmasStart = today.Month == 12 && today.Day <= 30
            ? new DateOnly(today.Year, 12, 1)
            : (today.Month < 12 ? new DateOnly(today.Year, 12, 1) : new DateOnly(today.Year + 1, 12, 1));

        DateOnly newYearDate = today.Month == 1 && today.Day <= 3
            ? new DateOnly(today.Year, 1, 1)
            : new DateOnly(today.Year + 1, 1, 1);

        DateOnly thisYearLunar = GetVietnameseLunarNewYearDate(today.Year);
        int lunarTargetYear = today <= thisYearLunar.AddDays(6) ? today.Year : today.Year + 1;
        DateOnly lunarDate = GetVietnameseLunarNewYearDate(lunarTargetYear);

        return new SeasonalHolidaySchedule(
            ActiveKind: active,
            ChristmasStart: christmasStart,
            NewYearDate: newYearDate,
            LunarNewYearDate: lunarDate,
            LunarCanChiYear: GetLunarYearCanChi(lunarTargetYear));
    }

    private static bool IsInLunarNewYearWindow(DateOnly date, int gregorianYear)
    {
        DateOnly tet = GetVietnameseLunarNewYearDate(gregorianYear);
        return date >= tet.AddDays(-7) && date <= tet.AddDays(6);
    }
}
