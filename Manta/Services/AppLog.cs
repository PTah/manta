using System.Text;

namespace Manta.Services;

public static class AppLog
{
    private static readonly object Gate = new();
    private static string? _file;

    public static string? CurrentFile => _file;

    public static void Init()
    {
        AppPaths.EnsureCreated();
        _file = Path.Combine(AppPaths.LogsDir, $"manta-{RuDate.TodayFileStamp()}.log");
        Info($"=== Manta {typeof(AppLog).Assembly.GetName().Version} start edition={AppEdition.Label} ===");
        Info($"Data: {AppPaths.Root}");
        Info($"Exe: {Environment.ProcessPath}");
        Info($"BaseDir: {AppEdition.BaseDirectory}");
        Info($"Now: {RuDate.NowDateTimeMs()}");
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null)
    {
        Write("ERROR", message);
        if (ex is not null)
            Write("ERROR", ex.ToString());
    }

    private static void Write(string level, string message)
    {
        try
        {
            if (_file is null)
                Init();

            var line = $"{RuDate.NowDateTimeMs()} [{level}] {message}{Environment.NewLine}";
            lock (Gate)
                File.AppendAllText(_file!, line, Encoding.UTF8);
        }
        catch
        {
            // логирование не должно ронять приложение
        }
    }
}
