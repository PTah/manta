using System.Net.Sockets;
using System.Text;

namespace Manta.Infrastructure.Terminal;

/// <summary>Простой Telnet: TCP-байты без полноценного IAC-стека (достаточно для консолей коммутаторов).</summary>
public sealed class TelnetSession : IStreamTerminal
{
    private readonly string _host;
    private readonly int _port;
    private TcpClient? _client;
    private NetworkStream? _stream;
    private CancellationTokenSource? _cts;
    private Task? _readLoop;
    private bool _disposed;

    public event Action<byte[]>? DataReceived;
    public event Action<string>? ErrorOccurred;
    public event Action? SessionEnded;

    public bool IsConnected => _client?.Connected == true;

    public TelnetSession(string host, int port)
    {
        _host = host;
        _port = port <= 0 ? 23 : port;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Disconnect();

        var client = new TcpClient();
        await client.ConnectAsync(_host, _port, cancellationToken).ConfigureAwait(false);
        _client = client;
        _stream = client.GetStream();
        _cts = new CancellationTokenSource();
        _readLoop = Task.Run(() => ReadLoopAsync(_cts.Token), CancellationToken.None);
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buf = new byte[4096];
        try
        {
            while (!ct.IsCancellationRequested && _stream is not null)
            {
                var n = await _stream.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false);
                if (n <= 0)
                    break;
                var chunk = new byte[n];
                Buffer.BlockCopy(buf, 0, chunk, 0, n);
                DataReceived?.Invoke(StripTelnetIac(chunk));
            }
        }
        catch (OperationCanceledException)
        {
            // normal
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke(ex.Message);
        }
        finally
        {
            SessionEnded?.Invoke();
        }
    }

    /// <summary>Минимальная фильтрация Telnet IAC, чтобы мусор не сыпался в xterm.</summary>
    private static byte[] StripTelnetIac(byte[] input)
    {
        const byte iac = 255;
        if (Array.IndexOf(input, iac) < 0)
            return input;

        var list = new List<byte>(input.Length);
        for (var i = 0; i < input.Length; i++)
        {
            if (input[i] != iac)
            {
                list.Add(input[i]);
                continue;
            }

            if (i + 1 >= input.Length)
                break;
            var cmd = input[++i];
            if (cmd == iac)
            {
                list.Add(iac);
                continue;
            }

            // WILL/WONT/DO/DONT + option
            if (cmd is 251 or 252 or 253 or 254)
            {
                if (i + 1 < input.Length)
                    i++;
                continue;
            }

            // SB … SE
            if (cmd == 250)
            {
                while (i + 1 < input.Length)
                {
                    i++;
                    if (input[i] == iac && i + 1 < input.Length && input[i + 1] == 240)
                    {
                        i++;
                        break;
                    }
                }
            }
        }

        return list.ToArray();
    }

    public void Send(byte[] data)
    {
        try
        {
            _stream?.Write(data, 0, data.Length);
            _stream?.Flush();
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke(ex.Message);
        }
    }

    public void Send(string text) => Send(Encoding.UTF8.GetBytes(text));

    public void Disconnect()
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        try { _readLoop?.Wait(500); } catch { /* ignore */ }
        _cts?.Dispose();
        _cts = null;
        _readLoop = null;
        try { _stream?.Dispose(); } catch { /* ignore */ }
        _stream = null;
        try { _client?.Dispose(); } catch { /* ignore */ }
        _client = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Disconnect();
    }
}
