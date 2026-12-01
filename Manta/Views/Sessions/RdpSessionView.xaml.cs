using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Manta.Infrastructure.Rdp;
using Manta.Models;
using Manta.Services;
using Manta.Views;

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

        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(300);
            // Ждём, пока AxHost отдаст OCX (AttachInterfaces).
            for (var i = 0; i < 20 && _rdp is not null && !_rdp.IsOcxReady; i++)
                await Task.Delay(100);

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
            SessionStatus.Text = $"RDP ActiveX готов ({clsid[..8]}…)";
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

            if (!_rdp.IsOcxReady)
            {
                SessionStatus.Text = "RDP ActiveX ещё инициализируется… нажмите «Подключить» через секунду.";
                return;
            }

            var password = _secrets.GetPassword(_profile.Id);
            if (string.IsNullOrEmpty(password))
            {
                SessionStatus.Text = "Пароль не сохранён — запрос…";
                var owner = Window.GetWindow(this);
                var dlg = new PasswordPromptWindow($"{_profile.Username}@{_profile.Host}:{_profile.Port}")
                {
                    Owner = owner
                };
                if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.Password))
                {
                    SessionStatus.Text = "Подключение отменено: нет пароля.";
                    return;
                }

                password = dlg.Password;
                if (dlg.SavePassword)
                {
                    _secrets.SetPassword(_profile.Id, password);
                    _profile.HasPasswordSecret = true;
                    AppLog.Info($"RDP password saved for profile {_profile.Id:N}");
                }
            }

            // Domain\user: ActiveX часто ждёт Domain + UserName отдельно.
            var user = _profile.Username;
            string? domain = null;
            var slash = user.IndexOf('\\');
            if (slash > 0)
            {
                domain = user[..slash];
                user = user[(slash + 1)..];
            }

            SessionStatus.Text = $"Подключение к {_profile.Host}:{_profile.Port}…";
            AppLog.Info($"RDP Connect host={_profile.Host} port={_profile.Port} user={_profile.Username}");
            _rdp.Connect(_profile.Host, user, password!, _profile.Port, domain);

            // Если через 5 с всё ещё не online — подсказать.
            var rdp = _rdp;
            _ = Task.Run(async () =>
            {
                await Task.Delay(5000);
                SafeUi(() =>
                {
                    if (_disposed || rdp is null || rdp.IsSessionConnected || _connectedOnce)
                        return;
                    SessionStatus.Text =
                        $"Нет ответа от {_profile.Host}:{_profile.Port}. Проверьте сеть, порт, NLA и что RDP включён на сервере.";
                });
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("RDP connect failed", ex);
            SessionStatus.Text = $"Ошибка RDP: {RdpControl.FormatInitError(ex)}";
            MessageBox.Show(
                Window.GetWindow(this),
                SessionStatus.Text,
                "Manta — RDP",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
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
