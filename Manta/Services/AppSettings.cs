using System.Text.Json;

namespace Manta.Services;

public sealed class AppSettings
{
    public double ExplorerWidth { get; set; } = 320;
    public bool ExplorerVisible { get; set; } = true;

    /// <summary>Ширина левой панели сессий (px).</summary>
    public double SidebarWidth { get; set; } = 300;

    /// <summary>Размер и позиция главного окна (запоминаются при закрытии).</summary>
    public double WindowWidth { get; set; } = 1200;
    public double WindowHeight { get; set; } = 720;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>System | Light | Night | Custom — по умолчанию системная.</summary>
    public string ThemeMode { get; set; } = ThemeService.ModeSystem;

    /// <summary>Id файла в themes/ при ThemeMode=Custom.</summary>
    public string? CustomThemeId { get; set; }

    /// <summary>Устарело: Dark|Light. Читается только для миграции.</summary>
    public string? Theme { get; set; }

    /// <summary>Каталог OpenSSH (по умолчанию %USERPROFILE%\.ssh).</summary>
    public string SshDirectory { get; set; } = string.Empty;

    /// <summary>Явно созданные группы сессий (даже пустые).</summary>
    public List<string> SessionGroups { get; set; } = [];

    /// <summary>Развёрнутые группы в дереве (по имени Category).</summary>
    public List<string> ExpandedSessionGroups { get; set; } = [];

    /// <summary>Интервал SSH keepalive (секунды). 0 — выкл. По умолчанию 20.</summary>
    public int SshKeepAliveSeconds { get; set; } = 20;

    /// <summary>Автоматически переподключать SSH после обрыва.</summary>
    public bool SshAutoReconnect { get; set; } = true;

    /// <summary>Синхронизация cwd: SFTP ↔ терминал (OSC 7 и cd при навигации).</summary>
    public bool SyncExplorerWithTerminal { get; set; } = true;

    public TimeSpan GetSshKeepAlive() =>
        SshKeepAliveSeconds <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Clamp(SshKeepAliveSeconds, 1, 600));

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
            s.SessionGroups ??= [];
            s.ExpandedSessionGroups ??= [];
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
        SessionGroups ??= [];
        ExpandedSessionGroups ??= [];
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(AppPaths.SettingsFile, json);
    }
}
