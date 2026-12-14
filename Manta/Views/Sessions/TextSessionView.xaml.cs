using System.Text;
using System.Windows;
using System.Windows.Controls;
using Manta.Infrastructure.Terminal;
using Manta.Models;
using Manta.Services;

namespace Manta.Views.Sessions;

public partial class TextSessionView : UserControl, IDisposable, ISessionLiveStatus, ISessionFocusTarget
{
    private readonly ConnectionProfile _profile;
    private IStreamTerminal? _session;
    private bool _disposed;
    private bool _live;

    public bool IsLive => _live;
    public event Action<bool>? ConnectionStateChanged;

    public void FocusSession() => Terminal.FocusTerminal();

    public TextSessionView(ConnectionProfile profile)
    {
        InitializeComponent();
        _profile = profile;
        Terminal.InputReceived += OnInput;
        Terminal.TerminalSizeChanged += OnSize;
        Loaded += OnLoadedOnce;
    }

    private async void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        await ConnectAsync();
    }

    private async void Reconnect_Click(object sender, RoutedEventArgs e) => await ConnectAsync();

    public async Task ConnectAsync()
    {
        try
        {
            SetLive(false);
            Detach();
            SessionStatus.Text = _profile.Kind == ConnectionKind.Serial
                ? $"Открытие {_profile.ComPort ?? _profile.Host}…"
                : $"Подключение к {_profile.Host}:{(_profile.Port <= 0 ? ConnectionProfile.DefaultPort(_profile.Kind) : _profile.Port)}…";

            _session = CreateSession();
            _session.DataReceived += OnData;
            _session.ErrorOccurred += OnError;
            _session.SessionEnded += OnEnded;
            await _session.ConnectAsync();
            SetLive(true);
            SessionStatus.Text = _profile.Kind == ConnectionKind.Serial
                ? $"Serial {_profile.ComPort ?? _profile.Host} · {_profile.BaudRate} · online"
                : $"{_profile.KindLabel} {_profile.Host}:{(_profile.Port <= 0 ? ConnectionProfile.DefaultPort(_profile.Kind) : _profile.Port)} · online";
        }
        catch (Exception ex)
        {
            SetLive(false);
            SessionStatus.Text = "Ошибка: " + ex.Message;
            ConnectionErrorLog.Add(_profile.DisplayTitle, _profile.Host, _profile.KindLabel, ex.Message);
            UiErrors.Show($"Manta — {_profile.KindLabel}", "Не удалось подключиться.", ex, Window.GetWindow(this));
        }
    }

    private IStreamTerminal CreateSession()
    {
        if (_profile.Kind == ConnectionKind.Serial)
        {
            var port = string.IsNullOrWhiteSpace(_profile.ComPort) ? _profile.Host : _profile.ComPort!;
            if (string.IsNullOrWhiteSpace(port))
                throw new InvalidOperationException("Не указан COM-порт.");
            return new SerialSession(port.Trim(), _profile.BaudRate, _profile.DataBits, _profile.Parity, _profile.StopBits);
        }

        if (_profile.Kind != ConnectionKind.Telnet)
            throw new InvalidOperationException("TextSessionView только для Telnet/Serial.");

        if (string.IsNullOrWhiteSpace(_profile.Host))
            throw new InvalidOperationException("Не указан хост.");
        return new TelnetSession(_profile.Host.Trim(), _profile.Port <= 0 ? 23 : _profile.Port);
    }

    private void Detach()
    {
        if (_session is null)
            return;
        _session.DataReceived -= OnData;
        _session.ErrorOccurred -= OnError;
        _session.SessionEnded -= OnEnded;
        try { _session.Dispose(); } catch { /* ignore */ }
        _session = null;
    }

    private void OnData(byte[] data) => Dispatcher.BeginInvoke(() => Terminal.WriteBytes(data));

    private void OnError(string message) => Dispatcher.BeginInvoke(() =>
    {
        SessionStatus.Text = "Ошибка: " + message;
        SetLive(false);
    });

    private void OnEnded() => Dispatcher.BeginInvoke(() =>
    {
        SessionStatus.Text = "Сессия завершена";
        SetLive(false);
    });

    private void OnInput(string data)
    {
        try { _session?.Send(Encoding.UTF8.GetBytes(data)); }
        catch (Exception ex) { SessionStatus.Text = "send: " + ex.Message; }
    }

    private void OnSize(int cols, int rows) => SizeStatus.Text = $"{cols}×{rows}";

    private void SetLive(bool live)
    {
        if (_live == live)
            return;
        _live = live;
        ConnectionStateChanged?.Invoke(live);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Terminal.InputReceived -= OnInput;
        Terminal.TerminalSizeChanged -= OnSize;
        Detach();
    }
}
