namespace Manta.Services;

public static class AppPaths
{
    public static string Root { get; } = ResolveRoot();

    public static string ProfilesFile => Path.Combine(Root, "profiles.json");
    public static string SecretsDir => Path.Combine(Root, "secrets");
    public static string VaultFile => Path.Combine(Root, "vault.json");
    public static string VaultSecretsDir => Path.Combine(SecretsDir, "vault");
    public static string KnownHostsFile => Path.Combine(Root, "known_hosts");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string OpenSessionsFile => Path.Combine(Root, "open-sessions.json");
    public static string ConnectionErrorsFile => Path.Combine(Root, "connection-errors.json");
    public static string MacrosFile => Path.Combine(Root, "macros.json");
    public static string AiConfigFile => Path.Combine(Root, "ai-config.json");
    public static string AiApiKeyFile => Path.Combine(SecretsDir, "ai.apikey.bin");
    public static string ThemesDir => Path.Combine(Root, "themes");
    public static string IconsDir => Path.Combine(Root, "icons");
    public static string LogsDir => Path.Combine(Root, "logs");
    public static string UpdateConfigFile => Path.Combine(Root, "update-config.json");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(SecretsDir);
        Directory.CreateDirectory(VaultSecretsDir);
        Directory.CreateDirectory(ThemesDir);
        Directory.CreateDirectory(IconsDir);
        Directory.CreateDirectory(LogsDir);
    }

    private static string ResolveRoot()
    {
        if (AppEdition.Current == AppEditionKind.Portable)
            return Path.Combine(AppEdition.BaseDirectory, "data");

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Manta");
    }
}
