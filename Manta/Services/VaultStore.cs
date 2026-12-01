using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Manta.Models;

namespace Manta.Services;

/// <summary>Общее хранилище логинов: метаданные в vault.json, пароли через DPAPI.</summary>
public sealed class VaultStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private List<VaultCredential> _items = new();

    public IReadOnlyList<VaultCredential> All => _items;

    public VaultStore() => Reload();

    public void Reload()
    {
        AppPaths.EnsureCreated();
        if (!File.Exists(AppPaths.VaultFile))
        {
            _items = new List<VaultCredential>();
            return;
        }

        try
        {
            var json = File.ReadAllText(AppPaths.VaultFile);
            _items = JsonSerializer.Deserialize<List<VaultCredential>>(json) ?? new List<VaultCredential>();
            foreach (var item in _items)
                item.HasPassword = File.Exists(PasswordPath(item.Id));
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

        if (clearPassword)
            DeletePassword(existing.Id);
        else if (!string.IsNullOrEmpty(password))
            WritePassword(existing.Id, password);

        existing.HasPassword = File.Exists(PasswordPath(existing.Id));
        PersistMeta();
        return existing.Clone();
    }

    public void Delete(Guid id)
    {
        _items.RemoveAll(x => x.Id == id);
        DeletePassword(id);
        PersistMeta();
    }

    public string? GetPassword(Guid id) => ReadPassword(id);

    private void PersistMeta()
    {
        AppPaths.EnsureCreated();
        var meta = _items.Select(x => new VaultCredential
        {
            Id = x.Id,
            Title = x.Title,
            Username = x.Username,
            UpdatedAt = x.UpdatedAt
        }).ToList();
        File.WriteAllText(AppPaths.VaultFile, JsonSerializer.Serialize(meta, JsonOpts));
    }

    private static string PasswordPath(Guid id) =>
        Path.Combine(AppPaths.VaultSecretsDir, $"{id:N}.password.bin");

    private static void WritePassword(Guid id, string password)
    {
        Directory.CreateDirectory(AppPaths.VaultSecretsDir);
        var bytes = Encoding.UTF8.GetBytes(password);
        var protectedBytes = ProtectedData.Protect(bytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(PasswordPath(id), protectedBytes);
    }

    private static string? ReadPassword(Guid id)
    {
        var path = PasswordPath(id);
        if (!File.Exists(path))
            return null;
        var protectedBytes = File.ReadAllBytes(path);
        if (protectedBytes.Length == 0)
            return null;
        var bytes = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }

    private static void DeletePassword(Guid id)
    {
        var path = PasswordPath(id);
        if (File.Exists(path))
            File.Delete(path);
    }
}
