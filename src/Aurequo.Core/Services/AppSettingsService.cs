using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aurequo.Core.Localization;
using Aurequo.Core.Models;
using Aurequo.Core.Skills;

namespace Aurequo.Core.Services;

/// <summary>
/// Service providing atomic JSON persistence for application settings at %LOCALAPPDATA%\Aurequo\settings.json.
/// </summary>
public class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsPath;
    private readonly object _lock = new();
    private AppSettings _current;

    public event EventHandler<AppSettings>? SettingsChanged;

    public AppSettingsService(string? customPath = null)
    {
        if (customPath is not null)
        {
            _settingsPath = Path.HasExtension(customPath) ? customPath : Path.Combine(customPath, "settings.json");
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var appDir = Path.Combine(localAppData, "Aurequo");
            Directory.CreateDirectory(appDir);
            _settingsPath = Path.Combine(appDir, "settings.json");
        }

        _current = LoadFromDisk();
    }

    /// <summary>
    /// Gets the current active settings snapshot.
    /// </summary>
    public AppSettings Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// Updates settings in memory and atomically persists them to disk.
    /// </summary>
    public void Update(Func<AppSettings, AppSettings> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);

        AppSettings updated;
        lock (_lock)
        {
            updated = NormalizeForSave(transform(_current));
            SaveToDisk(updated);
            _current = updated;
        }

        SettingsChanged?.Invoke(this, updated);
    }

    /// <summary>
    /// Replaces settings and atomically persists to disk.
    /// </summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        AppSettings normalized;
        lock (_lock)
        {
            normalized = NormalizeForSave(settings);
            SaveToDisk(normalized);
            _current = normalized;
        }

        SettingsChanged?.Invoke(this, normalized);
    }

    private AppSettings LoadFromDisk()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    var workspaceFolders = (loaded.WorkspaceFolders ?? [])
                        .Where(w => w is not null && !string.IsNullOrWhiteSpace(w.Path))
                        .ToArray();

                    return NormalizeForSave(loaded with
                    {
                        WorkspaceFolders = workspaceFolders
                    });
                }
            }
        }
        catch
        {
            // Fallback to default on corrupted file or read error
        }

        return AppSettings.Default;
    }

    private static AppSettings NormalizeForSave(AppSettings settings)
    {
        return settings with
        {
            Theme = string.IsNullOrWhiteSpace(settings.Theme) ? "System" : settings.Theme,
            Backdrop = string.IsNullOrWhiteSpace(settings.Backdrop) ? "Mica" : settings.Backdrop,
            WidgetBackdrop = string.IsNullOrWhiteSpace(settings.WidgetBackdrop) ? "Acrylic (Base)" : settings.WidgetBackdrop,
            Language = AppLanguage.NormalizeSetting(settings.Language),
            CustomAccentColor = NormalizeHexColor(settings.CustomAccentColor),
            SeasonalTheme = SeasonalThemeResolver.NormalizeSetting(settings.SeasonalTheme),
            WorkspaceFolders = (settings.WorkspaceFolders ?? [])
                .Where(w => w is not null && !string.IsNullOrWhiteSpace(w.Path))
                .ToArray(),
            DefaultSkillInstallTarget = Enum.IsDefined(settings.DefaultSkillInstallTarget)
                ? settings.DefaultSkillInstallTarget
                : SkillAgentTarget.UniversalAgentsGlobal
        };
    }

    /// <summary>
    /// Normalizes a hex color string to uppercase <c>#RRGGBB</c>, falling back to <c>#0078D4</c> when invalid.
    /// </summary>
    public static string NormalizeHexColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "#0078D4";
        }

        string trimmed = value.Trim();
        if (trimmed.StartsWith('#'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.Length == 8 && uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
        {
            return $"#{(argb >> 16) & 0xFF:X2}{(argb >> 8) & 0xFF:X2}{argb & 0xFF:X2}";
        }

        if (trimmed.Length == 6 && uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            return $"#{(rgb >> 16) & 0xFF:X2}{(rgb >> 8) & 0xFF:X2}{rgb & 0xFF:X2}";
        }

        return "#0078D4";
    }

    private void SaveToDisk(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = $"{_settingsPath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _settingsPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                }
            }
        }
    }
}
