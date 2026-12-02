using System.Text;

namespace Manta.Services.Import;

public sealed class MobaRawSession
{
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public int SessionType { get; init; }
    public string Host { get; init; } = "";
    public int Port { get; init; }
    public string Username { get; init; } = "";
    public string? PrivateKeyPath { get; init; }
}

public static class MobaSessionsReader
{
    static MobaSessionsReader()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static IReadOnlyList<MobaRawSession> ReadFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return [];

        var bytes = File.ReadAllBytes(path);
        var text = Encoding.GetEncoding(1252).GetString(bytes);
        return Parse(text);
    }

    public static IReadOnlyList<MobaRawSession> Parse(string text)
    {
        var list = new List<MobaRawSession>();
        var inBookmarks = false;
        var currentCategory = "";
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            line = line.TrimEnd('\r');
            if (line.Length == 0)
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var section = line[1..^1];
                inBookmarks = section.StartsWith("Bookmarks", StringComparison.OrdinalIgnoreCase);
                currentCategory = "";
                continue;
            }

            if (!inBookmarks)
                continue;

            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..];

            if (key.Equals("SubRep", StringComparison.OrdinalIgnoreCase))
            {
                currentCategory = NormalizeCategory(value);
                continue;
            }

            if (key.Equals("ImgNum", StringComparison.OrdinalIgnoreCase))
                continue;

            var parsed = TryParseSession(key, value, currentCategory);
            if (parsed is not null)
                list.Add(parsed);
        }

        return list;
    }

    private static string NormalizeCategory(string raw)
    {
        raw = (raw ?? "").Trim();
        if (raw.Length == 0)
            return "";

        // Moba: Folder1\Folder2 → «Folder1 / Folder2»
        var parts = raw.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? "" : string.Join(" / ", parts);
    }

    private static MobaRawSession? TryParseSession(string name, string value, string category)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        // Name=#icon#type%host%port%user%...#terminal#...
        var hashParts = value.Split('#');
        if (hashParts.Length < 3)
            return null;

        // [0] optional "; logout" or empty, [1] icon, [2] session fields
        var fieldIndex = 0;
        if (hashParts.Length >= 3 && int.TryParse(hashParts[1], out _))
            fieldIndex = 2;
        else if (hashParts.Length >= 2)
            fieldIndex = 1;
        else
            return null;

        var fields = hashParts[fieldIndex].Split('%');
        if (fields.Length < 2 || !int.TryParse(fields[0], out var sessionType))
            return null;

        var host = fields.Length > 1 ? fields[1].Trim() : "";
        if (string.IsNullOrWhiteSpace(host))
            return null;

        var port = 0;
        if (fields.Length > 2)
            int.TryParse(fields[2], out port);

        var username = fields.Length > 3 ? DecodeUser(fields[3]) : "";
        string? keyPath = null;
        if (sessionType == 0 && fields.Length > 14)
            keyPath = DecodePath(fields[14]);

        if (port <= 0)
            port = sessionType == 4 ? 3389 : 22;

        return new MobaRawSession
        {
            Name = name.Trim(),
            Category = category,
            SessionType = sessionType,
            Host = host,
            Port = port,
            Username = username,
            PrivateKeyPath = string.IsNullOrWhiteSpace(keyPath) ? null : keyPath
        };
    }

    private static string DecodeUser(string raw)
    {
        raw = (raw ?? "").Trim();
        if (raw.Length == 0 || raw == " " || raw.Equals("<default>", StringComparison.OrdinalIgnoreCase))
            return "";
        return raw
            .Replace("__PTVIRG__", ";", StringComparison.Ordinal)
            .Replace("__DBLQUO__", "\"", StringComparison.Ordinal)
            .Replace("__PIPE__", "|", StringComparison.Ordinal);
    }

    private static string DecodePath(string raw)
    {
        raw = (raw ?? "").Trim();
        if (raw.Length == 0)
            return "";
        var drive = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\', '/') ?? "C:";
        if (drive.Length >= 1)
            raw = raw.Replace("_CurrentDrive_", drive[..1], StringComparison.OrdinalIgnoreCase);
        return Environment.ExpandEnvironmentVariables(raw);
    }
}
