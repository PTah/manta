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
    /// Иконка: null = по типу (RDP/SSH/…); builtin:linux; custom:{guid}.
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

    /// <summary>Serial: COM-порт (например COM3).</summary>
    public string? ComPort { get; set; }
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    public string Parity { get; set; } = "None";
    public string StopBits { get; set; } = "One";

    /// <summary>SMB share или S3 bucket.</summary>
    public string? ShareOrBucket { get; set; }
    /// <summary>SMB: домен (опц.).</summary>
    public string? SmbDomain { get; set; }
    /// <summary>FTP: явный TLS (FTPS).</summary>
    public bool FtpUseSsl { get; set; }
    /// <summary>S3: регион (us-east-1…).</summary>
    public string? S3Region { get; set; }
    /// <summary>S3: кастомный endpoint (MinIO и т.п.).</summary>
    public string? S3ServiceUrl { get; set; }

    public bool HasPasswordSecret { get; set; }
    public bool HasPassphraseSecret { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string DisplayTitle =>
        string.IsNullOrWhiteSpace(Name)
            ? Kind switch
            {
                ConnectionKind.Serial => ComPort ?? Host,
                ConnectionKind.S3 => ShareOrBucket ?? Host,
                ConnectionKind.Smb => $"{Host}\\{ShareOrBucket}",
                _ => string.IsNullOrEmpty(Username) ? $"{Host}:{Port}" : $"{Username}@{Host}:{Port}"
            }
            : Name;

    public string KindLabel => Kind switch
    {
        ConnectionKind.Rdp => "RDP",
        ConnectionKind.Ssh => "SSH",
        ConnectionKind.Telnet => "Telnet",
        ConnectionKind.Serial => "Serial",
        ConnectionKind.Vnc => "VNC",
        ConnectionKind.Ftp => "FTP",
        ConnectionKind.Smb => "SMB",
        ConnectionKind.S3 => "S3",
        _ => Kind.ToString()
    };

    public static int DefaultPort(ConnectionKind kind) => kind switch
    {
        ConnectionKind.Rdp => 3389,
        ConnectionKind.Ssh => 22,
        ConnectionKind.Telnet => 23,
        ConnectionKind.Vnc => 5900,
        ConnectionKind.Ftp => 21,
        ConnectionKind.Smb => 445,
        ConnectionKind.S3 => 443,
        ConnectionKind.Serial => 0,
        _ => 22
    };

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
        ComPort = ComPort,
        BaudRate = BaudRate,
        DataBits = DataBits,
        Parity = Parity,
        StopBits = StopBits,
        ShareOrBucket = ShareOrBucket,
        SmbDomain = SmbDomain,
        FtpUseSsl = FtpUseSsl,
        S3Region = S3Region,
        S3ServiceUrl = S3ServiceUrl,
        HasPasswordSecret = HasPasswordSecret,
        HasPassphraseSecret = HasPassphraseSecret,
        UpdatedAt = UpdatedAt
    };
}
