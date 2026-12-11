using System.IO.Ports;
using System.Text;

namespace Manta.Infrastructure.Terminal;

public sealed class SerialSession : IStreamTerminal
{
    private readonly string _portName;
    private readonly int _baudRate;
    private readonly int _dataBits;
    private readonly Parity _parity;
    private readonly StopBits _stopBits;
    private SerialPort? _port;
    private bool _disposed;

    public event Action<byte[]>? DataReceived;
    public event Action<string>? ErrorOccurred;
    public event Action? SessionEnded;

    public bool IsConnected => _port?.IsOpen == true;

    public SerialSession(string portName, int baudRate = 9600, int dataBits = 8, string parity = "None", string stopBits = "One")
    {
        _portName = portName;
        _baudRate = baudRate <= 0 ? 9600 : baudRate;
        _dataBits = dataBits is < 5 or > 8 ? 8 : dataBits;
        _parity = ParseParity(parity);
        _stopBits = ParseStopBits(stopBits);
    }

    public Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Disconnect();

        var port = new SerialPort(_portName, _baudRate, _parity, _dataBits, _stopBits)
        {
            Encoding = Encoding.UTF8,
            ReadTimeout = 500,
            WriteTimeout = 5000,
            DtrEnable = true,
            RtsEnable = true
        };
        port.DataReceived += OnDataReceived;
        port.ErrorReceived += (_, e) => ErrorOccurred?.Invoke(e.EventType.ToString());
        port.Open();
        _port = port;
        return Task.CompletedTask;
    }

    private void OnDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        try
        {
            var port = _port;
            if (port is null || !port.IsOpen)
                return;
            var n = port.BytesToRead;
            if (n <= 0)
                return;
            var buf = new byte[n];
            var read = port.Read(buf, 0, n);
            if (read <= 0)
                return;
            if (read != buf.Length)
                Array.Resize(ref buf, read);
            DataReceived?.Invoke(buf);
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke(ex.Message);
        }
    }

    public void Send(byte[] data)
    {
        try
        {
            if (_port is { IsOpen: true })
                _port.Write(data, 0, data.Length);
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke(ex.Message);
        }
    }

    public void Send(string text) => Send(Encoding.UTF8.GetBytes(text));

    public void Disconnect()
    {
        var port = _port;
        _port = null;
        if (port is null)
            return;
        try
        {
            port.DataReceived -= OnDataReceived;
            if (port.IsOpen)
                port.Close();
        }
        catch { /* ignore */ }
        try { port.Dispose(); } catch { /* ignore */ }
        SessionEnded?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Disconnect();
    }

    private static Parity ParseParity(string? s) => (s ?? "None").Trim().ToLowerInvariant() switch
    {
        "odd" => Parity.Odd,
        "even" => Parity.Even,
        "mark" => Parity.Mark,
        "space" => Parity.Space,
        _ => Parity.None
    };

    private static StopBits ParseStopBits(string? s) => (s ?? "One").Trim().ToLowerInvariant() switch
    {
        "two" => StopBits.Two,
        "onepointfive" or "1.5" => StopBits.OnePointFive,
        "none" => StopBits.None,
        _ => StopBits.One
    };
}
