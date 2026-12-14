using System.Windows;
using System.Windows.Controls;
using Manta.Models;
using Manta.Services;

namespace Manta.Views.Sessions;

public partial class VncSessionView : UserControl, IDisposable, ISessionLiveStatus, ISessionFocusTarget
{
    private readonly ConnectionProfile _profile;
    private readonly CredentialResolver _credentials;
    private bool _disposed;
    private bool _live;

    public bool IsLive => _live;
    public event Action<bool>? ConnectionStateChanged;

    public void FocusSession()
    {
        try { VncControl.Focus(); }
        catch { /* ignore */ }
    }

    public VncSessionView(ConnectionProfile profile, CredentialStore secrets, VaultStore vault)
    {
        InitializeComponent();
        _profile = profile;
        _credentials = new CredentialResolver(secrets, vault);
        Loaded += OnLoadedOnce;
        Unloaded += (_, _) => SafeDisconnect();
    }

    private void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        Connect();
    }

    private void Connect_Click(object sender, RoutedEventArgs e) => Connect();
    private void Reconnect_Click(object sender, RoutedEventArgs e) => Connect();
    private void Disconnect_Click(object sender, RoutedEventArgs e) => SafeDisconnect();

    private void Connect()
    {
        try
        {
            SafeDisconnect();
            var host = _profile.Host.Trim();
            if (string.IsNullOrWhiteSpace(host))
                throw new InvalidOperationException("Не указан хост VNC.");

            var port = _profile.Port <= 0 ? 5900 : _profile.Port;
            var password = _credentials.ResolvePassword(_profile).Password ?? string.Empty;

            SessionStatus.Text = $"Подключение к {host}:{port}…";
            VncControl.ServerAddress = host;
            VncControl.ServerPort = port;
            VncControl.ServerPassword = password;
            VncControl.Connect(host, port, password);
            SetLive(true);
            SessionStatus.Text = $"VNC {host}:{port} · online";
        }
        catch (Exception ex)
        {
            SetLive(false);
            SessionStatus.Text = "Ошибка: " + ex.Message;
            ConnectionErrorLog.Add(_profile.DisplayTitle, $"{_profile.Host}:{_profile.Port}", "VNC", ex.Message);
            UiErrors.Show("Manta — VNC", "Не удалось подключиться.", ex, Window.GetWindow(this));
        }
    }

    private void SafeDisconnect()
    {
        try { VncControl.Disconnect(); } catch { /* ignore */ }
        SetLive(false);
        if (!_disposed)
            SessionStatus.Text = "Отключено";
    }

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
        SafeDisconnect();
    }
}
