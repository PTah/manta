using Manta.Infrastructure.Ssh;
using Manta.Models;

namespace Manta.Services;

public sealed class SessionFactory
{
    private readonly CredentialStore _secrets;

    public SessionFactory(CredentialStore secrets) => _secrets = secrets;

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

        var password = _secrets.GetPassword(profile.Id)
                       ?? throw new InvalidOperationException("Пароль не сохранён. Отредактируйте профиль.");
        return new ServerSession(profile.Host, profile.Port, profile.Username, password);
    }
}
