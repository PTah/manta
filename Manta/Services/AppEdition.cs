namespace Manta.Services;

public enum AppEditionKind
{
    Portable,
    Installed
}

/// <summary>
/// Режим поставки: portable.flag рядом с exe → portable;
/// installed.flag или путь под Programs/Program Files → installed;
/// иначе (dev) считаем portable.
/// </summary>
public static class AppEdition
{
    public const string PortableFlagName = "portable.flag";
    public const string InstalledFlagName = "installed.flag";

    public static AppEditionKind Current { get; } = Detect();

    public static string Label => Current == AppEditionKind.Installed ? "install" : "portable";

    public static string BaseDirectory { get; } =
        AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static AppEditionKind Detect()
    {
        var dir = BaseDirectory;
        if (File.Exists(Path.Combine(dir, PortableFlagName)))
            return AppEditionKind.Portable;
        if (File.Exists(Path.Combine(dir, InstalledFlagName)))
            return AppEditionKind.Installed;

        var programs = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Manta");
        var pf = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Manta");

        if (dir.StartsWith(programs, StringComparison.OrdinalIgnoreCase) ||
            dir.StartsWith(pf, StringComparison.OrdinalIgnoreCase))
            return AppEditionKind.Installed;

        return AppEditionKind.Portable;
    }
}
