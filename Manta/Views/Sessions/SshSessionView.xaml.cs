using System.Windows;
using System.Windows.Controls;
using Manta.Infrastructure.Ssh;
using Manta.Models;
using Manta.Services;

namespace Manta.Views.Sessions;

public partial class SshSessionView : UserControl, IDisposable
{
    private readonly ConnectionProfile _profile;
    private readonly SessionFactory _factory;
    private ServerSession? _session;
    private int _cols = 80;
    private int _rows = 24;
    private bool _disposed;

    public SshSessionView(ConnectionProfile profile, SessionFactory factory)
    {
        InitializeComponent();
        _profile = profile;
        _factory = factory;
        Terminal.InputReceived += OnInput;
        Terminal.TerminalSizeChanged += OnSize;
        Loaded += OnLoadedOnce;
    }

    private async void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        await ConnectAsync();
    }

    public async Task ConnectAsync()
    {
        try
        {
            SessionStatus.Text = $"Подключение к {_profile.Host}…";
            _session?.Dispose();
            _session = _factory.CreateSshSession(_profile);
            _session.TerminalDataReceived += OnData;
            _session.TerminalError += OnError;
            await _session.ConnectAsync(_cols, _rows);
            SessionStatus.Text = $"SSH {_profile.Username}@{_profile.Host}:{_profile.Port} · online";
        }
        catch (Exception ex)
        {
            SessionStatus.Text = $"Ошибка: {ex.Message}";
        }
    }

    public async Task ReconnectAsync()
    {
        SessionStatus.Text = "Переподключение…";
        await ConnectAsync();
    }

    private void OnData(byte[] data) =>
        Dispatcher.Invoke(() => Terminal.WriteBytes(data));

    private void OnError(string message) =>
        Dispatcher.Invoke(() => SessionStatus.Text = $"Ошибка потока: {message}");

    private void OnInput(string data) => _session?.SendToTerminal(data);

    private void OnSize(int cols, int rows)
    {
        _cols = cols;
        _rows = rows;
        SizeStatus.Text = $"{cols}×{rows}";
        _session?.ResizeTerminal(cols, rows, cols * 10, rows * 20);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Terminal.InputReceived -= OnInput;
        Terminal.TerminalSizeChanged -= OnSize;
        if (_session is not null)
        {
            _session.TerminalDataReceived -= OnData;
            _session.TerminalError -= OnError;
            _session.Dispose();
        }
    }
}
