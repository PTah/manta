using Manta.Models;

namespace Manta.Services;

/// <summary>
/// Пароль профиля: связанная учётка vault → уникальное совпадение логина в vault → секрет профиля.
/// </summary>
public sealed class CredentialResolver
{
    private readonly CredentialStore _secrets;
    private readonly VaultStore _vault;

    public CredentialResolver(CredentialStore secrets, VaultStore vault)
    {
        _secrets = secrets;
        _vault = vault;
    }

    public sealed record ResolvedSecret(string? Password, string Source, bool FromVault);

    public ResolvedSecret ResolvePassword(ConnectionProfile profile)
    {
        _vault.Reload();

        if (profile.VaultCredentialId is Guid vaultId && vaultId != Guid.Empty)
        {
            var entry = _vault.All.FirstOrDefault(v => v.Id == vaultId);
            if (entry is null)
            {
                return new ResolvedSecret(null,
                    $"учётка vault {vaultId:N} не найдена в хранилище",
                    FromVault: true);
            }

            var fromVault = _vault.GetPassword(vaultId);
            if (!string.IsNullOrEmpty(fromVault))
                return new ResolvedSecret(fromVault, $"хранилище «{entry.DisplayTitle}»", FromVault: true);

            return new ResolvedSecret(null,
                $"в хранилище «{entry.DisplayTitle}» нет сохранённого пароля",
                FromVault: true);
        }

        // Совместимость со старыми профилями без VaultCredentialId:
        // если логин совпадает ровно с одной учёткой vault — берём её пароль.
        if (!string.IsNullOrWhiteSpace(profile.Username))
        {
            var matches = _vault.All
                .Where(v => string.Equals(v.Username, profile.Username, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (matches.Count == 1)
            {
                var entry = matches[0];
                var pwd = _vault.GetPassword(entry.Id);
                if (!string.IsNullOrEmpty(pwd))
                {
                    return new ResolvedSecret(
                        pwd,
                        $"хранилище «{entry.DisplayTitle}» (совпадение логина)",
                        FromVault: true);
                }
            }
        }

        var fromProfile = _secrets.GetPassword(profile.Id);
        if (!string.IsNullOrEmpty(fromProfile))
            return new ResolvedSecret(fromProfile, "секрет профиля (DPAPI)", FromVault: false);

        return new ResolvedSecret(null, "пароль не найден ни в vault, ни в секретах профиля", FromVault: false);
    }
}
