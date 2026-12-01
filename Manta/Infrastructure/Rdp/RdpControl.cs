using System.Reflection;
using System.Windows.Forms;

namespace Manta.Infrastructure.Rdp;

/// <summary>
/// RDP через системный ActiveX (mstscax) без COMReference в csproj —
/// late binding, чтобы <c>dotnet build</c> работал без tlbimp/VS ResolveComReference.
/// Connect() — только после отрисовки контрола.
/// </summary>
public sealed class RdpControl : AxHost
{
    // MsRdpClient9NotSafeForScripting
    private const string MsRdpClient9Clsid = "8b918b82-7985-4c24-89df-c33ad2bbcdcd";

    private object? _ocx;
    private System.Windows.Forms.Timer? _pollTimer;
    private short _lastConnected = -1;

    public event Action? Connected;
    public event Action<int, string>? Disconnected;

    public RdpControl() : base(MsRdpClient9Clsid)
    {
    }

    public bool IsSessionConnected => GetConnectedState() == 1;

    protected override void AttachInterfaces()
    {
        _ocx = GetOcx() ?? throw new InvalidOperationException("Не удалось получить RDP OCX.");
        StartConnectionPolling();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _pollTimer?.Stop();
            _pollTimer?.Dispose();
            _pollTimer = null;
        }

        base.Dispose(disposing);
    }

    public void Connect(string server, string username, string password, int port = 3389)
    {
        if (_ocx is null)
            throw new InvalidOperationException("RDP ActiveX ещё не инициализирован (дождитесь Loaded).");

        dynamic rdp = _ocx;
        rdp.Server = server;
        rdp.UserName = username;

        dynamic adv = rdp.AdvancedSettings9;
        adv.RDPPort = port;
        adv.ClearTextPassword = password;
        adv.SmartSizing = true;
        adv.EnableCredSspSupport = true;
        adv.RedirectClipboard = true;
        adv.RedirectDrives = false;

        rdp.ColorDepth = 32;
        rdp.DesktopWidth = Width > 0 ? Width : 1280;
        rdp.DesktopHeight = Height > 0 ? Height : 720;
        rdp.Connect();
    }

    public void UpdateResolution(int width, int height)
    {
        if (_ocx is null || GetConnectedState() != 1 || width < 100 || height < 100)
            return;

        try
        {
            dynamic rdp = _ocx;
            rdp.UpdateSessionDisplaySettings((uint)width, (uint)height, (uint)width, (uint)height, 0, 100, 100);
        }
        catch
        {
            // Старые серверы могут не поддерживать смену разрешения на лету.
        }
    }

    public void Disconnect()
    {
        if (_ocx is null || GetConnectedState() != 1)
            return;

        dynamic rdp = _ocx;
        rdp.Disconnect();
    }

    private void StartConnectionPolling()
    {
        _pollTimer = new System.Windows.Forms.Timer { Interval = 400 };
        _pollTimer.Tick += (_, _) => PollConnectionState();
        _pollTimer.Start();
    }

    private void PollConnectionState()
    {
        var state = GetConnectedState();
        if (state == _lastConnected)
            return;

        var prev = _lastConnected;
        _lastConnected = state;

        if (state == 1 && prev != 1)
        {
            Connected?.Invoke();
            return;
        }

        if (prev == 1 && state != 1)
        {
            // Точный discReason без IMsTscAxEvents недоступен — отдаём обобщённый код.
            var reason = state == 0
                ? "Сессия RDP отключена."
                : $"Состояние RDP изменилось (Connected={state}).";
            Disconnected?.Invoke(state, reason);
        }
    }

    private short GetConnectedState()
    {
        if (_ocx is null)
            return 0;

        try
        {
            var prop = _ocx.GetType().InvokeMember(
                "Connected",
                BindingFlags.GetProperty,
                binder: null,
                target: _ocx,
                args: null);
            return Convert.ToInt16(prop);
        }
        catch
        {
            return 0;
        }
    }
}
