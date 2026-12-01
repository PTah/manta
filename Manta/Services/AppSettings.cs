using System.Text.Json;

namespace Manta.Services;

public sealed class AppSettings
{
    public double ExplorerWidth { get; set; } = 320;
    public bool ExplorerVisible { get; set; } = true;

    /// <summary>Dark | Light</summary>
    public string Theme { get; set; } = ThemeService.Dark;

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
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        AppPaths.EnsureCreated();
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(AppPaths.SettingsFile, json);
    }
}
