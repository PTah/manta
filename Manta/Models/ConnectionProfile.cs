namespace Manta.Models;

public sealed class ConnectionProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string? Category { get; set; }
    public ConnectionKind Kind { get; set; } = ConnectionKind.Rdp;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 3389;
    public string Username { get; set; } = string.Empty;
    public AuthKind Auth { get; set; } = AuthKind.Password;
    public string? PrivateKeyPath { get; set; }

    /// <summary>Связь с учёткой из хранилища — пароль берётся оттуда при подключении.</summary>
    public Guid? VaultCredentialId { get; set; }

    /// <summary>
    /// Иконка: null = по типу (RDP/SSH); builtin:linux; custom:{guid}.
    /// </summary>
    public string? IconId { get; set; }

    /// <summary>RDP: буфер обмена (в т.ч. копирование файлов Ctrl+C/V).</summary>
    public bool RdpRedirectClipboard { get; set; } = true;

    /// <summary>RDP: локальные диски как \\tsclient\C в удалённом проводнике.</summary>
    public bool RdpRedirectDrives { get; set; } = true;

    /// <summary>SSH: SOCKS5/HTTP proxy (не через jump).</summary>
    public SshProxyKind ProxyKind { get; set; } = SshProxyKind.None;
    public string? ProxyHost { get; set; }
    public int ProxyPort { get; set; } = 1080;
    public string? ProxyUsername { get; set; }
    public bool HasProxyPasswordSecret { get; set; }

    /// <summary>SSH: профиль jump-хоста (другой SSH-профиль).</summary>
    public Guid? JumpProfileId { get; set; }

    public bool HasPasswordSecret { get; set; }
    public bool HasPassphraseSecret { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string DisplayTitle =>
        string.IsNullOrWhiteSpace(Name) ? $"{Username}@{Host}:{Port}" : Name;

    public string KindLabel => Kind == ConnectionKind.Rdp ? "RDP" : "SSH";

    public ConnectionProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Category = Category,
        Kind = Kind,
        Host = Host,
        Port = Port,
        Username = Username,
        Auth = Auth,
        PrivateKeyPath = PrivateKeyPath,
        VaultCredentialId = VaultCredentialId,
        IconId = IconId,
        RdpRedirectClipboard = RdpRedirectClipboard,
        RdpRedirectDrives = RdpRedirectDrives,
        ProxyKind = ProxyKind,
        ProxyHost = ProxyHost,
        ProxyPort = ProxyPort,
        ProxyUsername = ProxyUsername,
        HasProxyPasswordSecret = HasProxyPasswordSecret,
        JumpProfileId = JumpProfileId,
        HasPasswordSecret = HasPasswordSecret,
        HasPassphraseSecret = HasPassphraseSecret,
        UpdatedAt = UpdatedAt
    };
}
