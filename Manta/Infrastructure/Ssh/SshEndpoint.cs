using Manta.Models;

namespace Manta.Infrastructure.Ssh;

/// <summary>Параметры одной SSH-конечной точки (цель или jump).</summary>
public sealed class SshEndpoint
{
    public required string Host { get; init; }
    public required int Port { get; init; }
    public required string Username { get; init; }
    public string? Password { get; init; }
    public byte[]? PrivateKeyBytes { get; init; }
    public string? Passphrase { get; init; }
    public SshProxyKind ProxyKind { get; init; }
    public string? ProxyHost { get; init; }
    public int ProxyPort { get; init; } = 1080;
    public string? ProxyUsername { get; init; }
    public string? ProxyPassword { get; init; }
}
