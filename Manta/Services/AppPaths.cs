namespace Manta.Services;

public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Manta");

    public static string ProfilesFile => Path.Combine(Root, "profiles.json");
    public static string SecretsDir => Path.Combine(Root, "secrets");
    public static string KnownHostsFile => Path.Combine(Root, "known_hosts");
    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string LogsDir => Path.Combine(Root, "logs");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(SecretsDir);
        Directory.CreateDirectory(LogsDir);
    }
}
