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

    // Важно: BaseDirectory должен инициализироваться ДО Current
    // (статические поля — в порядке объявления в файле).
    public static string BaseDirectory { get; } = ResolveBaseDirectory();

    public static AppEditionKind Current { get; } = Detect();

    public static string Label => Current == AppEditionKind.Installed ? "install" : "portable";

    private static string ResolveBaseDirectory()
    {
        var dir = AppContext.BaseDirectory;
        if (string.IsNullOrWhiteSpace(dir))
            dir = AppDomain.CurrentDomain.BaseDirectory;
        if (string.IsNullOrWhiteSpace(dir))
            dir = Path.GetDirectoryName(Environment.ProcessPath) ?? ".";
        return dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static AppEditionKind Detect()
    {
        var dir = BaseDirectory;
        if (File.Exists(Path.Combine(dir, PortableFlagName)))
            return AppEditionKind.Portable;
        if (File.Exists(Path.Combine(dir, InstalledFlagName)))
            return AppEditionKind.Installed;

        var localPrograms = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programs = string.IsNullOrEmpty(localPrograms)
            ? null
            : Path.Combine(localPrograms, "Programs", "Manta");
        var pfRoot = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf = string.IsNullOrEmpty(pfRoot) ? null : Path.Combine(pfRoot, "Manta");

        if ((programs is not null && dir.StartsWith(programs, StringComparison.OrdinalIgnoreCase)) ||
            (pf is not null && dir.StartsWith(pf, StringComparison.OrdinalIgnoreCase)))
            return AppEditionKind.Installed;

        return AppEditionKind.Portable;
    }
}
