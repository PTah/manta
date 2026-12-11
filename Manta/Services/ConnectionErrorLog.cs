using System.Text.Json;

namespace Manta.Services;

public sealed class ConnectionErrorEntry
{
    public DateTimeOffset At { get; set; } = DateTimeOffset.Now;
    public string Profile { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

/// <summary>Журнал ошибок подключений (без паролей), JSON, до 200 записей.</summary>
public static class ConnectionErrorLog
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private const int MaxEntries = 200;

    public static void Add(string profile, string host, string kind, string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        lock (Gate)
        {
            var list = LoadUnlocked();
            list.Insert(0, new ConnectionErrorEntry
            {
                At = DateTimeOffset.Now,
                Profile = profile.Trim(),
                Host = host.Trim(),
                Kind = kind.Trim(),
                Message = Truncate(message.Trim(), 2000)
            });
            if (list.Count > MaxEntries)
                list.RemoveRange(MaxEntries, list.Count - MaxEntries);
            SaveUnlocked(list);
        }
    }

    public static IReadOnlyList<ConnectionErrorEntry> All()
    {
        lock (Gate)
            return LoadUnlocked();
    }

    public static void Clear()
    {
        lock (Gate)
            SaveUnlocked([]);
    }

    private static List<ConnectionErrorEntry> LoadUnlocked()
    {
        AppPaths.EnsureCreated();
        if (!File.Exists(AppPaths.ConnectionErrorsFile))
            return [];

        try
        {
            var json = File.ReadAllText(AppPaths.ConnectionErrorsFile);
            return JsonSerializer.Deserialize<List<ConnectionErrorEntry>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static void SaveUnlocked(List<ConnectionErrorEntry> list)
    {
        AppPaths.EnsureCreated();
        File.WriteAllText(AppPaths.ConnectionErrorsFile, JsonSerializer.Serialize(list, JsonOpts));
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";
}
