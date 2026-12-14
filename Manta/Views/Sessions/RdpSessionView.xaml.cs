using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Manta.Infrastructure.Rdp;
using Manta.Models;
using Manta.Services;
using Manta.Views;

namespace Manta.Views.Sessions;

public partial class RdpSessionView : UserControl, IDisposable, ISessionLiveStatus, ISessionFocusTarget
{
    private readonly ConnectionProfile _profile;
    private readonly CredentialStore _secrets;
    private readonly CredentialResolver _credentials;
    private RdpControl? _rdp;
    private bool _connectedOnce;
    private bool _disposed;
    private bool _initFailed;
    private bool _live;

    public bool IsLive => _live;
    public event Action<bool>? ConnectionStateChanged;
    /// <summary>Первое подключение отменено (нет пароля) — закрыть вкладку.</summary>
    public event Action? CloseRequested;

    public void FocusSession()
    {
        try
        {
            RdpHost.Focus();
            _rdp?.Focus();
        }
        catch
        {
            /* ActiveX ещё не готов */
        }
    }

    public RdpSessionView(ConnectionProfile profile, CredentialStore secrets, VaultStore vault)
    {
        InitializeComponent();
        _profile = profile;
        _secrets = secrets;
        _credentials = new CredentialResolver(secrets, vault);
        Loaded += OnLoadedOnce;
    }

    private void SetLive(bool live)
    {
        if (_live == live)
            return;
        _live = live;
        ConnectionStateChanged?.Invoke(live);
    }

    private void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        if (!TryCreateControl())
            return;

        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(300);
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
                var extras = new List<string>();
                if (_profile.RdpRedirectClipboard)
                    extras.Add("буфер Ctrl+C/V");
                if (_profile.RdpRedirectDrives)
                    extras.Add(@"диски \\tsclient");
                var suffix = extras.Count > 0 ? " · файлы: " + string.Join(", ", extras) : "";
                SessionStatus.Text =
                    $"RDP {_profile.Username}@{_profile.Host}:{_profile.Port} · online{suffix}";
                SetLive(true);
            });
            rdp.Disconnected += (code, reason) => SafeUi(() =>
            {
                SessionStatus.Text = code is 1 or 2
                    ? $"Сессия завершена: {reason}"
                    : $"Отключено ({code}): {reason}";
                SetLive(false);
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
            FailInit(RdpControl.FormatInitError(ex), ex);
            return false;
        }
    }

    private void FailInit(string message, Exception? ex = null)
    {
        ConnectionErrorLog.Add(_profile.DisplayTitle, $"{_profile.Host}:{_profile.Port}", "RDP", message);
        _initFailed = true;
        SetLive(false);
        SessionStatus.Text = "RDP недоступен: " + message;
        RdpHost.Child = new System.Windows.Forms.Label
        {
            Text = message,
            Dock = System.Windows.Forms.DockStyle.Fill,
            TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
            BackColor = System.Drawing.Color.Black,
            ForeColor = System.Drawing.Color.Orange
        };
        UiErrors.Show("Manta — RDP", message, ex, Window.GetWindow(this));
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
            var msg = "RDP ActiveX недоступен — пересоздайте вкладку после установки mstscax.";
            SessionStatus.Text = msg;
            UiErrors.Show("Manta — RDP", msg, owner: Window.GetWindow(this));
            return;
        }

        try
        {
            if (_rdp.IsSessionConnected)
                _rdp.Disconnect();
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — RDP", "Не удалось отключить предыдущую сессию.", ex, Window.GetWindow(this));
        }

        Dispatcher.BeginInvoke(TryConnect, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        try { _rdp?.Disconnect(); }
        catch (Exception ex)
        {
            SessionStatus.Text = ex.Message;
            UiErrors.Show("Manta — RDP", "Ошибка отключения.", ex, Window.GetWindow(this));
        }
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

            var resolved = _credentials.ResolvePassword(_profile);
            var password = resolved.Password;

            if (string.IsNullOrEmpty(password))
            {
                if (resolved.FromVault || _profile.VaultCredentialId is Guid)
                {
                    var msg =
                        $"Не удалось взять пароль из хранилища ({resolved.Source}).\n" +
                        "Откройте Настройки → хранилище логинов и задайте пароль для этой учётки,\n" +
                        "либо пересохраните профиль с учёткой из списка.";
                    SessionStatus.Text = msg.Replace('\n', ' ');
                    UiErrors.Show("Manta — нет пароля", msg, owner: Window.GetWindow(this));
                    return;
                }

                SessionStatus.Text = "Пароль не сохранён — запрос…";
                var owner = Window.GetWindow(this);
                var dlg = new PasswordPromptWindow($"{_profile.Username}@{_profile.Host}:{_profile.Port}")
                {
                    Owner = owner
                };
                if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.Password))
                {
                    SessionStatus.Text = "Подключение отменено: нет пароля.";
                    // Зелёная «активная» вкладка без сессии — не оставляем после Отмены.
                    if (!_connectedOnce)
                        CloseRequested?.Invoke();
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
            else
            {
                AppLog.Info($"RDP credentials from {resolved.Source} for profile {_profile.Id:N}");
            }

            var user = _profile.Username;
            string? domain = null;
            var slash = user.IndexOf('\\');
            if (slash > 0)
            {
                domain = user[..slash];
                user = user[(slash + 1)..];
            }

            SessionStatus.Text = $"Подключение к {_profile.Host}:{_profile.Port}…";
            AppLog.Info(
                $"RDP Connect host={_profile.Host} port={_profile.Port} user={_profile.Username} " +
                $"clipboard={_profile.RdpRedirectClipboard} drives={_profile.RdpRedirectDrives}");
            _rdp.Connect(
                _profile.Host,
                user,
                password!,
                _profile.Port,
                domain,
                redirectClipboard: _profile.RdpRedirectClipboard,
                redirectDrives: _profile.RdpRedirectDrives);

            var rdp = _rdp;
            _ = Task.Run(async () =>
            {
                await Task.Delay(5000);
                SafeUi(() =>
                {
                    if (_disposed || rdp is null || rdp.IsSessionConnected || _connectedOnce)
                        return;
                    var tip =
                        $"Нет ответа от {_profile.Host}:{_profile.Port}. Проверьте сеть, порт, NLA и что RDP включён на сервере.";
                    SessionStatus.Text = tip;
                });
            });
        }
        catch (Exception ex)
        {
            var text = $"Ошибка RDP: {RdpControl.FormatInitError(ex)}";
            SessionStatus.Text = text;
            UiErrors.Show("Manta — RDP", text, ex, Window.GetWindow(this));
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
