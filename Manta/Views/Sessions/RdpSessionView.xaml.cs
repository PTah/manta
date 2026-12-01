using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Manta.Infrastructure.Rdp;
using Manta.Models;
using Manta.Services;

namespace Manta.Views.Sessions;

public partial class RdpSessionView : UserControl, IDisposable
{
    private readonly ConnectionProfile _profile;
    private readonly CredentialStore _secrets;
    private readonly RdpControl _rdp = new();
    private bool _connectedOnce;
    private bool _disposed;

    public RdpSessionView(ConnectionProfile profile, CredentialStore secrets)
    {
        InitializeComponent();
        _profile = profile;
        _secrets = secrets;
        RdpHost.Child = _rdp;
        _rdp.Connected += () => Dispatcher.Invoke(() =>
        {
            _connectedOnce = true;
            SessionStatus.Text = $"RDP {_profile.Username}@{_profile.Host}:{_profile.Port} · online";
        });
        _rdp.Disconnected += (code, reason) => Dispatcher.Invoke(() =>
        {
            SessionStatus.Text = code is 1 or 2
                ? $"Сессия завершена: {reason}"
                : $"Отключено ({code}): {reason}";
        });
        Loaded += OnLoadedOnce;
    }

    private void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        // Небольшая отсрочка, чтобы ActiveX успел отрисоваться (иначе E_UNEXPECTED).
        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(200);
            TryConnect();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Connect_Click(object sender, RoutedEventArgs e) => TryConnect();

    private void Reconnect_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_rdp.IsSessionConnected)
                _rdp.Disconnect();
        }
        catch { /* ignore */ }

        Dispatcher.BeginInvoke(() =>
        {
            TryConnect();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        try { _rdp.Disconnect(); }
        catch (Exception ex) { SessionStatus.Text = ex.Message; }
    }

    private void TryConnect()
    {
        try
        {
            if (_rdp.IsSessionConnected)
                return;

            var password = _secrets.GetPassword(_profile.Id)
                           ?? throw new InvalidOperationException("Пароль RDP не сохранён. Отредактируйте профиль.");

            SessionStatus.Text = $"Подключение к {_profile.Host}…";
            _rdp.Connect(_profile.Host, _profile.Username, password, _profile.Port);
        }
        catch (Exception ex)
        {
            SessionStatus.Text = $"Ошибка RDP: {ex.Message}";
        }
    }

    private void RdpHost_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_rdp.IsSessionConnected && !_connectedOnce)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var w = (int)(e.NewSize.Width * dpi.DpiScaleX);
        var h = (int)(e.NewSize.Height * dpi.DpiScaleY);
        _rdp.UpdateResolution(w, h);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try { _rdp.Disconnect(); } catch { /* ignore */ }
        _rdp.Dispose();
    }
}
