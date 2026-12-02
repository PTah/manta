using Manta.Models;

namespace Manta.Services.Import;

public sealed class MobaImportResult
{
    public string SourcePath { get; init; } = "";
    public int Found { get; init; }
    public int Added { get; init; }
    public int SkippedDuplicate { get; init; }
    public int SkippedUnsupported { get; init; }
    public int GroupsAdded { get; init; }
}

public static class MobaSessionsImporter
{
    public static MobaImportResult Import(string path, ProfileRepository profiles, AppSettings settings)
    {
        var raw = MobaSessionsReader.ReadFile(path);
        var existing = profiles.All;
        var added = 0;
        var dup = 0;
        var skip = 0;
        var groupsAdded = 0;

        foreach (var s in raw)
        {
            if (s.SessionType is not (0 or 4))
            {
                skip++;
                continue;
            }

            var kind = s.SessionType == 4 ? ConnectionKind.Rdp : ConnectionKind.Ssh;
            var username = string.IsNullOrWhiteSpace(s.Username)
                ? Environment.UserName
                : s.Username;

            var duplicate = existing.Any(p =>
                p.Kind == kind &&
                string.Equals(p.Host, s.Host, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(p.Username, username, StringComparison.OrdinalIgnoreCase) &&
                p.Port == s.Port);

            if (duplicate)
            {
                dup++;
                continue;
            }

            var category = string.IsNullOrWhiteSpace(s.Category) ? null : s.Category.Trim();
            var hasKey = kind == ConnectionKind.Ssh && !string.IsNullOrWhiteSpace(s.PrivateKeyPath);

            var draft = new ConnectionProfile
            {
                Name = s.Name,
                Category = category,
                Kind = kind,
                Host = s.Host,
                Port = s.Port,
                Username = username,
                Auth = hasKey ? AuthKind.PrivateKey : AuthKind.Password,
                PrivateKeyPath = hasKey ? s.PrivateKeyPath : null
            };

            profiles.Upsert(draft, password: null, passphrase: null, clearPassword: false, clearPassphrase: false);
            added++;
            existing = profiles.All;

            if (category is not null &&
                !settings.SessionGroups.Any(g => string.Equals(g, category, StringComparison.OrdinalIgnoreCase)))
            {
                settings.SessionGroups.Add(category);
                groupsAdded++;
            }
        }

        if (groupsAdded > 0)
            settings.Save();

        return new MobaImportResult
        {
            SourcePath = path,
            Found = raw.Count,
            Added = added,
            SkippedDuplicate = dup,
            SkippedUnsupported = skip,
            GroupsAdded = groupsAdded
        };
    }
}
