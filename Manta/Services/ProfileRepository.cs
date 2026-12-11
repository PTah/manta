using System.Text.Json;
using System.Text.Json.Serialization;
using Manta.Models;

namespace Manta.Services;

public sealed class ProfileRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly CredentialStore _secrets;
    private readonly object _gate = new();
    private List<ConnectionProfile> _profiles = [];

    public ProfileRepository(CredentialStore secrets)
    {
        _secrets = secrets;
        AppPaths.EnsureCreated();
        Reload();
    }

    public IReadOnlyList<ConnectionProfile> All
    {
        get
        {
            lock (_gate)
                return _profiles.Select(p => p.Clone()).OrderBy(p => p.DisplayTitle).ToList();
        }
    }

    public void Reload()
    {
        lock (_gate)
        {
            if (!File.Exists(AppPaths.ProfilesFile))
            {
                _profiles = [];
                return;
            }

            var json = File.ReadAllText(AppPaths.ProfilesFile);
            _profiles = JsonSerializer.Deserialize<List<ConnectionProfile>>(json, JsonOptions) ?? [];
            foreach (var p in _profiles)
            {
                p.HasPasswordSecret = _secrets.GetPassword(p.Id) is not null;
                p.HasPassphraseSecret = _secrets.GetPassphrase(p.Id) is not null;
                p.HasProxyPasswordSecret = _secrets.GetProxyPassword(p.Id) is not null;
            }
        }
    }

    public ConnectionProfile Upsert(
        ConnectionProfile draft,
        string? password,
        string? passphrase,
        bool clearPassword,
        bool clearPassphrase,
        string? proxyPassword = null,
        bool clearProxyPassword = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Host);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Username);
        if (draft.Port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(draft.Port));

        lock (_gate)
        {
            var existing = _profiles.FirstOrDefault(p => p.Id == draft.Id);
            var profile = draft.Clone();
            profile.UpdatedAt = DateTimeOffset.UtcNow;

            if (existing is null)
            {
                if (profile.Id == Guid.Empty)
                    profile.Id = Guid.NewGuid();
                _profiles.Add(profile);
            }
            else
            {
                var index = _profiles.FindIndex(p => p.Id == profile.Id);
                _profiles[index] = profile;
            }

            if (clearPassword)
                _secrets.SetPassword(profile.Id, null);
            else if (!string.IsNullOrEmpty(password))
                _secrets.SetPassword(profile.Id, password);

            if (clearPassphrase)
                _secrets.SetPassphrase(profile.Id, null);
            else if (!string.IsNullOrEmpty(passphrase))
                _secrets.SetPassphrase(profile.Id, passphrase);

            if (clearProxyPassword)
                _secrets.SetProxyPassword(profile.Id, null);
            else if (!string.IsNullOrEmpty(proxyPassword))
                _secrets.SetProxyPassword(profile.Id, proxyPassword);

            profile.HasPasswordSecret = _secrets.GetPassword(profile.Id) is not null;
            profile.HasPassphraseSecret = _secrets.GetPassphrase(profile.Id) is not null;
            profile.HasProxyPasswordSecret = _secrets.GetProxyPassword(profile.Id) is not null;

            PersistUnlocked();
            return profile.Clone();
        }
    }

    public bool Delete(Guid id)
    {
        lock (_gate)
        {
            var removed = _profiles.RemoveAll(p => p.Id == id) > 0;
            if (!removed)
                return false;

            _secrets.DeleteAll(id);
            PersistUnlocked();
            return true;
        }
    }

    public ConnectionProfile? Find(Guid id)
    {
        lock (_gate)
            return _profiles.FirstOrDefault(p => p.Id == id)?.Clone();
    }

    /// <summary>Переименовать категорию у всех профилей (группировка).</summary>
    public int RenameCategory(string? oldName, string? newName)
    {
        oldName = NormalizeCategory(oldName);
        newName = NormalizeCategory(newName);
        if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
            return 0;

        lock (_gate)
        {
            var n = 0;
            foreach (var p in _profiles)
            {
                var cur = NormalizeCategory(p.Category);
                if (!string.Equals(cur, oldName, StringComparison.OrdinalIgnoreCase))
                    continue;
                p.Category = newName;
                p.UpdatedAt = DateTimeOffset.UtcNow;
                n++;
            }

            if (n > 0)
                PersistUnlocked();
            return n;
        }
    }

    /// <summary>Снять категорию у профилей группы.</summary>
    public int ClearCategory(string? category)
    {
        category = NormalizeCategory(category);
        lock (_gate)
        {
            var n = 0;
            foreach (var p in _profiles)
            {
                var cur = NormalizeCategory(p.Category);
                if (!string.Equals(cur, category, StringComparison.OrdinalIgnoreCase))
                    continue;
                p.Category = null;
                p.UpdatedAt = DateTimeOffset.UtcNow;
                n++;
            }

            if (n > 0)
                PersistUnlocked();
            return n;
        }
    }

    public static string? NormalizeCategory(string? category) =>
        string.IsNullOrWhiteSpace(category) ? null : category.Trim();

    private void PersistUnlocked()
    {
        AppPaths.EnsureCreated();
        // В JSON нет plaintext-паролей — только метаданные и флаги наличия секретов.
        var json = JsonSerializer.Serialize(_profiles, JsonOptions);
        var tmp = AppPaths.ProfilesFile + ".tmp";
        File.WriteAllText(tmp, json);
        File.Copy(tmp, AppPaths.ProfilesFile, overwrite: true);
        File.Delete(tmp);
    }
}
