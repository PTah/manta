using Manta.Infrastructure.Ssh;
using Manta.Models;

namespace Manta.Services;

public sealed class SessionFactory
{
    private readonly CredentialStore _secrets;
    private readonly CredentialResolver _credentials;
    private readonly AppSettings _settings;
    private readonly ProfileRepository _profiles;

    public SessionFactory(CredentialStore secrets, VaultStore vault, AppSettings settings, ProfileRepository profiles)
    {
        _secrets = secrets;
        _credentials = new CredentialResolver(secrets, vault);
        _settings = settings;
        _profiles = profiles;
    }

    public string? ResolveSessionPassword(ConnectionProfile profile) =>
        _credentials.ResolvePassword(profile).Password;

    public ServerSession CreateSshSession(ConnectionProfile profile)
    {
        if (profile.Kind != ConnectionKind.Ssh)
            throw new InvalidOperationException("Профиль не SSH.");

        // При авто-reconnect держим keepalive ≤10 с, иначе reboot сервера «молчит» до минуты+.
        var keepAlive = _settings.GetSshKeepAlive();
        if (_settings.SshAutoReconnect)
        {
            if (keepAlive <= TimeSpan.Zero)
                keepAlive = TimeSpan.FromSeconds(5);
            else if (keepAlive > TimeSpan.FromSeconds(10))
                keepAlive = TimeSpan.FromSeconds(10);
        }
        var target = BuildEndpoint(profile);

        SshEndpoint? jump = null;
        if (profile.JumpProfileId is Guid jumpId && jumpId != Guid.Empty)
        {
            if (jumpId == profile.Id)
                throw new InvalidOperationException("Jump-хост не может быть самим профилем.");

            var jumpProfile = _profiles.All.FirstOrDefault(p => p.Id == jumpId);
            if (jumpProfile is null)
                throw new InvalidOperationException("Профиль Jump-хоста не найден.");
            if (jumpProfile.Kind != ConnectionKind.Ssh)
                throw new InvalidOperationException("Jump-хост должен быть SSH-профилем.");

            jump = BuildEndpoint(jumpProfile);
        }

        return new ServerSession(target, keepAlive, jump);
    }

    private SshEndpoint BuildEndpoint(ConnectionProfile profile)
    {
        byte[]? keyBytes = null;
        string? passphrase = null;
        string? password = null;

        if (profile.Auth == AuthKind.PrivateKey)
        {
            if (string.IsNullOrWhiteSpace(profile.PrivateKeyPath) || !File.Exists(profile.PrivateKeyPath))
                throw new FileNotFoundException("Приватный ключ не найден.", profile.PrivateKeyPath);

            keyBytes = File.ReadAllBytes(profile.PrivateKeyPath);
            passphrase = _secrets.GetPassphrase(profile.Id);
        }
        else
        {
            var resolved = _credentials.ResolvePassword(profile);
            if (string.IsNullOrEmpty(resolved.Password))
            {
                throw new InvalidOperationException(
                    $"Пароль не найден ({resolved.Source}). " +
                    "Свяжите профиль с учёткой в хранилище или сохраните пароль в профиле.");
            }

            AppLog.Info($"SSH credentials from {resolved.Source} for profile {profile.Id:N}");
            password = resolved.Password;
        }

        return new SshEndpoint
        {
            Host = profile.Host,
            Port = profile.Port <= 0 ? 22 : profile.Port,
            Username = profile.Username,
            Password = password,
            PrivateKeyBytes = keyBytes,
            Passphrase = passphrase,
            ProxyKind = profile.ProxyKind,
            ProxyHost = profile.ProxyHost,
            ProxyPort = profile.ProxyPort <= 0 ? 1080 : profile.ProxyPort,
            ProxyUsername = profile.ProxyUsername,
            ProxyPassword = _secrets.GetProxyPassword(profile.Id)
        };
    }
}
