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
    private RdpControl? _rdp;
    private bool _connectedOnce;
    private bool _disposed;
    private bool _initFailed;

    public RdpSessionView(ConnectionProfile profile, CredentialStore secrets)
    {
        InitializeComponent();
        _profile = profile;
        _secrets = secrets;
        Loaded += OnLoadedOnce;
    }

    private void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        if (!TryCreateControl())
            return;

        // Небольшая отсрочка, чтобы ActiveX успел отрисоваться.
        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(200);
            TryConnect();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private bool TryCreateControl()
    {
        try
        {
            var clsid = RdpControl.ResolveClsid();
            if (clsid is null)
            {
                FailInit("Компонент RDP (mstscax) не найден в реестре Windows.");
                return false;
            }

            AppLog.Info($"RDP ActiveX CLSID={clsid}");
            var rdp = new RdpControl(clsid);
            rdp.Connected += () => SafeUi(() =>
            {
                _connectedOnce = true;
                SessionStatus.Text = $"RDP {_profile.Username}@{_profile.Host}:{_profile.Port} · online";
            });
            rdp.Disconnected += (code, reason) => SafeUi(() =>
            {
                SessionStatus.Text = code is 1 or 2
                    ? $"Сессия завершена: {reason}"
                    : $"Отключено ({code}): {reason}";
            });

            // CreateHandle/CoCreate произойдёт при присвоении Child — ловим сразу.
            try
            {
                RdpHost.Child = rdp;
            }
            catch (Exception createEx)
            {
                try { rdp.Dispose(); } catch { /* ignore */ }
                throw new InvalidOperationException(RdpControl.FormatInitError(createEx), createEx);
            }

            _rdp = rdp;
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("RDP ActiveX init failed", ex);
            FailInit(RdpControl.FormatInitError(ex));
            return false;
        }
    }

    private void FailInit(string message)
    {
        _initFailed = true;
        SessionStatus.Text = "RDP недоступен: " + message;
        RdpHost.Child = new System.Windows.Forms.Label
        {
            Text = message,
            Dock = System.Windows.Forms.DockStyle.Fill,
            TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
            BackColor = System.Drawing.Color.Black,
            ForeColor = System.Drawing.Color.Orange
        };
    }

    private void SafeUi(Action action)
    {
        if (Dispatcher.CheckAccess())
            action();
        else
            Dispatcher.BeginInvoke(action);
    }

    private void Connect_Click(object sender, RoutedEventArgs e) => TryConnect();

    private void Reconnect_Click(object sender, RoutedEventArgs e)
    {
        if (_initFailed || _rdp is null)
        {
            SessionStatus.Text = "RDP ActiveX недоступен — пересоздайте вкладку после установки mstscax.";
            return;
        }

        try
        {
            if (_rdp.IsSessionConnected)
                _rdp.Disconnect();
        }
        catch { /* ignore */ }

        Dispatcher.BeginInvoke(TryConnect, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        try { _rdp?.Disconnect(); }
        catch (Exception ex) { SessionStatus.Text = ex.Message; }
    }

    private void TryConnect()
    {
        try
        {
            if (_rdp is null || _initFailed)
                return;
            if (_rdp.IsSessionConnected)
                return;

            var password = _secrets.GetPassword(_profile.Id)
                           ?? throw new InvalidOperationException("Пароль RDP не сохранён. Отредактируйте профиль.");

            SessionStatus.Text = $"Подключение к {_profile.Host}…";
            _rdp.Connect(_profile.Host, _profile.Username, password, _profile.Port);
        }
        catch (Exception ex)
        {
            AppLog.Error("RDP connect failed", ex);
            SessionStatus.Text = $"Ошибка RDP: {RdpControl.FormatInitError(ex)}";
        }
    }

    private void RdpHost_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_rdp is null || (!_rdp.IsSessionConnected && !_connectedOnce))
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
        try { _rdp?.Disconnect(); } catch { /* ignore */ }
        _rdp?.Dispose();
        _rdp = null;
    }
}
