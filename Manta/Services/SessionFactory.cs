using Manta.Infrastructure.Ssh;
using Manta.Models;

namespace Manta.Services;

public sealed class SessionFactory
{
    private readonly CredentialStore _secrets;
    private readonly CredentialResolver _credentials;

    public SessionFactory(CredentialStore secrets, VaultStore vault)
    {
        _secrets = secrets;
        _credentials = new CredentialResolver(secrets, vault);
    }

    public ServerSession CreateSshSession(ConnectionProfile profile)
    {
        if (profile.Kind != ConnectionKind.Ssh)
            throw new InvalidOperationException("Профиль не SSH.");

        if (profile.Auth == AuthKind.PrivateKey)
        {
            if (string.IsNullOrWhiteSpace(profile.PrivateKeyPath) || !File.Exists(profile.PrivateKeyPath))
                throw new FileNotFoundException("Приватный ключ не найден.", profile.PrivateKeyPath);

            var keyBytes = File.ReadAllBytes(profile.PrivateKeyPath);
            var passphrase = _secrets.GetPassphrase(profile.Id);
            return new ServerSession(profile.Host, profile.Port, profile.Username, keyBytes, passphrase);
        }

        var resolved = _credentials.ResolvePassword(profile);
        if (string.IsNullOrEmpty(resolved.Password))
        {
            throw new InvalidOperationException(
                $"Пароль не найден ({resolved.Source}). " +
                "Свяжите профиль с учёткой в хранилище или сохраните пароль в профиле.");
        }

        AppLog.Info($"SSH credentials from {resolved.Source} for profile {profile.Id:N}");
        return new ServerSession(profile.Host, profile.Port, profile.Username, resolved.Password);
    }
}
