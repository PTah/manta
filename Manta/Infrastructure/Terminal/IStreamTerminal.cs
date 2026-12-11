namespace Manta.Infrastructure.Terminal;

public interface IStreamTerminal : IDisposable
{
    event Action<byte[]>? DataReceived;
    event Action<string>? ErrorOccurred;
    event Action? SessionEnded;

    bool IsConnected { get; }
    Task ConnectAsync(CancellationToken cancellationToken = default);
    void Send(byte[] data);
    void Send(string text);
    void Disconnect();
}
