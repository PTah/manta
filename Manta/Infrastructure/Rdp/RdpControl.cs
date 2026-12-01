using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Manta.Infrastructure.Rdp;

/// <summary>
/// RDP через системный ActiveX (mstscax) без COMReference в csproj —
/// late binding, CLSID берётся из зарегистрированных ProgID.
/// </summary>
public sealed class RdpControl : AxHost
{
    private object? _ocx;
    private System.Windows.Forms.Timer? _pollTimer;
    private short _lastConnected = -1;

    public event Action? Connected;
    public event Action<int, string>? Disconnected;

    public RdpControl(string clsid) : base(clsid)
    {
    }

    /// <summary>
    /// Находит зарегистрированный CLSID mstscax (новые версии первыми).
    /// Раньше в коде была опечатка GUID (…cdcd вместо …FBCD) → REGDB_E_CLASSNOTREG.
    /// </summary>
    public static string? ResolveClsid()
    {
        string[] progIds =
        [
            "MsTscAx.MsTscAx.13",
            "MsTscAx.MsTscAx.12",
            "MsTscAx.MsTscAx.11",
            "MsTscAx.MsTscAx.10",
            "MsTscAx.MsTscAx.9",
            "MsRDP.MsRDP.12",
            "MsRDP.MsRDP.11",
            "MsRDP.MsRDP.10",
            "MsRDP.MsRDP.9",
            "MsTscAx.MsTscAx"
        ];

        foreach (var progId in progIds)
        {
            try
            {
                var t = Type.GetTypeFromProgID(progId, throwOnError: false);
                if (t is not null && t.GUID != Guid.Empty && IsClsidRegistered(t.GUID))
                    return t.GUID.ToString("D");
            }
            catch
            {
                /* try next */
            }

            var fromReg = ReadClsidFromProgId(progId);
            if (fromReg is not null && IsClsidRegistered(fromReg.Value))
                return fromReg.Value.ToString("D");
        }

        // Известный корректный CLSID MsTscAx.MsTscAx.10
        var fallback = Guid.Parse("8B918B82-7985-4C24-89DF-C33AD2BBFBCD");
        return IsClsidRegistered(fallback) ? fallback.ToString("D") : null;
    }

    public static bool IsAvailable() => ResolveClsid() is not null;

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

        dynamic adv = GetAdvancedSettings(rdp);
        TrySet(adv, "RDPPort", port);
        TrySet(adv, "ClearTextPassword", password);
        TrySet(adv, "SmartSizing", true);
        TrySet(adv, "EnableCredSspSupport", true);
        TrySet(adv, "RedirectClipboard", true);
        TrySet(adv, "RedirectDrives", false);

        TrySet(rdp, "ColorDepth", 32);
        TrySet(rdp, "DesktopWidth", Width > 0 ? Width : 1280);
        TrySet(rdp, "DesktopHeight", Height > 0 ? Height : 720);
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
            // Старые серверы / клиенты могут не поддерживать.
        }
    }

    public void Disconnect()
    {
        if (_ocx is null || GetConnectedState() != 1)
            return;

        dynamic rdp = _ocx;
        rdp.Disconnect();
    }

    private static object GetAdvancedSettings(dynamic rdp)
    {
        foreach (var name in new[] { "AdvancedSettings9", "AdvancedSettings8", "AdvancedSettings7", "AdvancedSettings2", "AdvancedSettings" })
        {
            try
            {
                var adv = rdp.GetType().InvokeMember(name, BindingFlags.GetProperty, null, (object)rdp, null);
                if (adv is not null)
                    return adv;
            }
            catch
            {
                /* try next */
            }
        }

        throw new InvalidOperationException("У RDP ActiveX нет AdvancedSettings.");
    }

    private static void TrySet(object target, string property, object value)
    {
        try
        {
            target.GetType().InvokeMember(
                property,
                BindingFlags.SetProperty,
                null,
                target,
                [value]);
        }
        catch
        {
            /* optional property */
        }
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

    private static Guid? ReadClsidFromProgId(string progId)
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey(progId + @"\CLSID");
            var s = key?.GetValue(null) as string;
            return Guid.TryParse(s, out var g) ? g : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsClsidRegistered(Guid clsid)
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey($@"CLSID\{{{clsid:D}}}\InprocServer32");
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    public static string FormatInitError(Exception ex)
    {
        if (ex is COMException { ErrorCode: unchecked((int)0x80040154) } ||
            ex.HResult == unchecked((int)0x80040154))
        {
            return "Компонент RDP (mstscax) не зарегистрирован в системе. " +
                   "Установите «Клиент удалённого рабочего стола» / Remote Desktop Connection, " +
                   "либо выполните: regsvr32 %SystemRoot%\\System32\\mstscax.dll";
        }

        return ex.Message;
    }
}
