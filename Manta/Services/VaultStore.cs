using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Manta.Models;

namespace Manta.Services;

/// <summary>
/// Хранилище учёток: в vault.json только Id/UpdatedAt.
/// Title, Username и Password — отдельные DPAPI-файлы (CurrentUser).
/// </summary>
public sealed class VaultStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private List<VaultCredential> _items = new();

    public IReadOnlyList<VaultCredential> All => _items;

    public VaultStore() => Reload();

    public void Reload()
    {
        AppPaths.EnsureCreated();
        Directory.CreateDirectory(AppPaths.VaultSecretsDir);

        if (!File.Exists(AppPaths.VaultFile))
        {
            _items = new List<VaultCredential>();
            return;
        }

        try
        {
            var json = File.ReadAllText(AppPaths.VaultFile);
            var rows = JsonSerializer.Deserialize<List<VaultIndexRow>>(json, JsonOpts) ?? [];
            _items = new List<VaultCredential>();
            var migrated = false;

            foreach (var row in rows)
            {
                if (row.Id == Guid.Empty)
                    continue;

                var item = new VaultCredential
                {
                    Id = row.Id,
                    UpdatedAt = row.UpdatedAt == default ? DateTimeOffset.UtcNow : row.UpdatedAt
                };

                // Миграция со старого plaintext vault.json
                if (!string.IsNullOrWhiteSpace(row.Title) || !string.IsNullOrWhiteSpace(row.Username))
                {
                    item.Title = row.Title ?? string.Empty;
                    item.Username = row.Username ?? string.Empty;
                    WriteMeta(item.Id, item.Title, item.Username);
                    migrated = true;
                }
                else
                {
                    var meta = ReadMeta(item.Id);
                    item.Title = meta?.Title ?? string.Empty;
                    item.Username = meta?.Username ?? string.Empty;
                }

                item.HasPassword = File.Exists(PasswordPath(item.Id));
                _items.Add(item);
            }

            if (migrated)
                PersistIndex();
        }
        catch
        {
            _items = new List<VaultCredential>();
        }
    }

    public VaultCredential Upsert(VaultCredential draft, string? password, bool clearPassword)
    {
        var existing = _items.FirstOrDefault(x => x.Id == draft.Id);
        if (existing is null)
        {
            existing = draft.Clone();
            if (existing.Id == Guid.Empty)
                existing.Id = Guid.NewGuid();
            _items.Add(existing);
        }
        else
        {
            existing.Title = draft.Title;
            existing.Username = draft.Username;
        }

        existing.UpdatedAt = DateTimeOffset.UtcNow;
        WriteMeta(existing.Id, existing.Title, existing.Username);

        if (clearPassword)
            DeleteFile(PasswordPath(existing.Id));
        else if (!string.IsNullOrEmpty(password))
            WriteProtected(PasswordPath(existing.Id), password);

        existing.HasPassword = File.Exists(PasswordPath(existing.Id));
        PersistIndex();
        return existing.Clone();
    }

    public void Delete(Guid id)
    {
        _items.RemoveAll(x => x.Id == id);
        DeleteFile(PasswordPath(id));
        DeleteFile(MetaPath(id));
        PersistIndex();
    }

    public string? GetPassword(Guid id) => ReadProtected(PasswordPath(id));

    private void PersistIndex()
    {
        AppPaths.EnsureCreated();
        var index = _items.Select(x => new VaultIndexRow
        {
            Id = x.Id,
            UpdatedAt = x.UpdatedAt
        }).ToList();
        File.WriteAllText(AppPaths.VaultFile, JsonSerializer.Serialize(index, JsonOpts));
    }

    private static string PasswordPath(Guid id) =>
        Path.Combine(AppPaths.VaultSecretsDir, $"{id:N}.password.bin");

    private static string MetaPath(Guid id) =>
        Path.Combine(AppPaths.VaultSecretsDir, $"{id:N}.meta.bin");

    private static void WriteMeta(Guid id, string title, string username)
    {
        var payload = JsonSerializer.Serialize(new VaultMeta(title, username));
        WriteProtected(MetaPath(id), payload);
    }

    private static VaultMeta? ReadMeta(Guid id)
    {
        var text = ReadProtected(MetaPath(id));
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try
        {
            return JsonSerializer.Deserialize<VaultMeta>(text);
        }
        catch
        {
            return null;
        }
    }

    private static void WriteProtected(string path, string plaintext)
    {
        Directory.CreateDirectory(AppPaths.VaultSecretsDir);
        var bytes = Encoding.UTF8.GetBytes(plaintext);
        var protectedBytes = ProtectedData.Protect(bytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(path, protectedBytes);
    }

    private static string? ReadProtected(string path)
    {
        if (!File.Exists(path))
            return null;
        var protectedBytes = File.ReadAllBytes(path);
        if (protectedBytes.Length == 0)
            return null;
        var bytes = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }

    private static void DeleteFile(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }

    private sealed class VaultIndexRow
    {
        public Guid Id { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }

        // Старые поля — только для миграции, в новый JSON не пишем.
        public string? Title { get; set; }
        public string? Username { get; set; }
    }

    private sealed record VaultMeta(string Title, string Username);
}
