namespace Manta.Services.Ssh;

public sealed class SshConfigHost
{
    public string Alias { get; init; } = string.Empty;
    public string HostName { get; init; } = string.Empty;
    public string? User { get; init; }
    public int Port { get; init; } = 22;
    public string? IdentityFile { get; init; }
}
