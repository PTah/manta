using System.Text.Json;

namespace Manta.Services;

public sealed class AppSettings
{
    public double ExplorerWidth { get; set; } = 320;
    public bool ExplorerVisible { get; set; } = true;

    /// <summary>System | Light | Night | Custom — по умолчанию системная.</summary>
    public string ThemeMode { get; set; } = ThemeService.ModeSystem;

    /// <summary>Id файла в themes/ при ThemeMode=Custom.</summary>
    public string? CustomThemeId { get; set; }

    /// <summary>Устарело: Dark|Light. Читается только для миграции.</summary>
    public string? Theme { get; set; }

    /// <summary>Каталог OpenSSH (по умолчанию %USERPROFILE%\.ssh).</summary>
    public string SshDirectory { get; set; } = string.Empty;

    public static AppSettings Load()
    {
        AppPaths.EnsureCreated();
        if (!File.Exists(AppPaths.SettingsFile))
            return new AppSettings();

        try
        {
            var json = File.ReadAllText(AppPaths.SettingsFile);
            var s = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            s.ThemeMode = ThemeService.NormalizeMode(s.ThemeMode, s.Theme);
            return s;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        AppPaths.EnsureCreated();
        ThemeMode = ThemeService.NormalizeMode(ThemeMode, Theme);
        Theme = null; // больше не пишем legacy
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(AppPaths.SettingsFile, json);
    }
}
