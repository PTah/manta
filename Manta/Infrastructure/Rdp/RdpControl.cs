using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Manta.Infrastructure.Rdp;

/// <summary>
/// RDP через системный ActiveX (mstscax) без COMReference в csproj —
/// late binding. CLSID выбирается через CoCreateInstance (новые версии вроде .13
/// могут быть в реестре, но возвращать CLASS_E_CLASSNOTAVAILABLE).
/// </summary>
public sealed class RdpControl : AxHost
{
    private static readonly Guid IidIUnknown = new("00000000-0000-0000-C000-000000000046");

    private object? _ocx;
    private System.Windows.Forms.Timer? _pollTimer;
    private short _lastConnected = -1;
    private bool _clipboardRedirect;

    public event Action? Connected;
    public event Action<int, string>? Disconnected;

    public RdpControl(string clsid) : base(clsid)
    {
        // AllowDrop на AxHost ломает инициализацию OCX:
        // «Событие DragEnter не определено для этого элемента управления ActiveX».
        // Файлы — через RedirectClipboard (Ctrl+C/V) и \\tsclient, не OLE-drop на ActiveX.
        AllowDrop = false;
    }

    /// <summary>CLSID, который реально создаётся CoCreateInstance.</summary>
    public static string? ResolveClsid()
    {
        string[] progIds =
        [
            // Сначала рабочие «классические» версии, потом новые (часть новых — CLASSNOTAVAILABLE).
            "MsTscAx.MsTscAx.12",
            "MsTscAx.MsTscAx.11",
            "MsTscAx.MsTscAx.10",
            "MsRDP.MsRDP.11",
            "MsRDP.MsRDP.10",
            "MsTscAx.MsTscAx.9",
            "MsRDP.MsRDP.9",
            "MsRDP.MsRDP.8",
            "MsRDP.MsRDP.7",
            "MsTscAx.MsTscAx.8",
            "MsTscAx.MsTscAx",
            // Новые — только если CoCreate проходит.
            "MsTscAx.MsTscAx.13",
            "MsRDP.MsRDP.12"
        ];

        foreach (var progId in progIds)
        {
            Guid? guid = null;
            try
            {
                var t = Type.GetTypeFromProgID(progId, throwOnError: false);
                if (t is not null && t.GUID != Guid.Empty)
                    guid = t.GUID;
            }
            catch { /* ignore */ }

            guid ??= ReadClsidFromProgId(progId);
            if (guid is null)
                continue;

            if (CanCoCreate(guid.Value))
                return guid.Value.ToString("D");
        }

        var fallback = Guid.Parse("8B918B82-7985-4C24-89DF-C33AD2BBFBCD"); // MsTscAx.10
        return CanCoCreate(fallback) ? fallback.ToString("D") : null;
    }

    public static bool IsAvailable() => ResolveClsid() is not null;

    public bool IsOcxReady => _ocx is not null;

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

    public void Connect(
        string server,
        string username,
        string password,
        int port = 3389,
        string? domain = null,
        bool redirectClipboard = true,
        bool redirectDrives = true)
    {
        if (_ocx is null)
            throw new InvalidOperationException("RDP ActiveX ещё не инициализирован (дождитесь Loaded).");

        // Размер контрола до Connect — иначе часто «белый экран» без реального connect.
        if (Width < 100) Width = 1280;
        if (Height < 100) Height = 720;

        dynamic rdp = _ocx;
        rdp.Server = server;
        rdp.UserName = username;
        if (!string.IsNullOrWhiteSpace(domain))
            TrySet(rdp, "Domain", domain);

        dynamic adv = GetAdvancedSettings(rdp);
        TrySet(adv, "RDPPort", port);
        TrySet(adv, "ClearTextPassword", password);
        TrySet(adv, "SmartSizing", true);
        TrySet(adv, "EnableCredSspSupport", true);
        TrySet(adv, "NegotiateSecurityLayer", true);
        TrySet(adv, "AuthenticationLevel", 2); // connect even if auth fails warning

        // Файлы между ПК и сессией:
        // - Clipboard: Ctrl+C / Ctrl+V (OLE-drop на AxHost нельзя — ActiveX без DragEnter).
        // - Drives: локальные диски в удалённом проводнике как \\tsclient\C.
        _clipboardRedirect = redirectClipboard;
        TrySet(adv, "RedirectClipboard", redirectClipboard);
        TrySet(adv, "RedirectDrives", redirectDrives);
        TrySet(adv, "RedirectPrinters", false);
        TrySet(adv, "RedirectPorts", false);
        TrySet(adv, "RedirectSmartCards", false);
        TrySet(adv, "RedirectPOSDevices", false);
        TrySet(adv, "allowBackgroundInput", true);
        TrySet(adv, "AllowBackgroundInput", true);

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
            /* optional */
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
            /* optional */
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

    /// <summary>Проверка, что ClassFactory реально отдаёт экземпляр (не только запись в реестре).</summary>
    private static bool CanCoCreate(Guid clsid)
    {
        var iid = IidIUnknown;
        var hr = CoCreateInstance(ref clsid, IntPtr.Zero, 1 /*CLSCTX_INPROC_SERVER*/, ref iid, out var punk);
        if (hr == 0 && punk != IntPtr.Zero)
        {
            Marshal.Release(punk);
            return true;
        }

        return false;
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        ref Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        ref Guid riid,
        out IntPtr ppv);

    public static string FormatInitError(Exception ex)
    {
        var hr = ex.HResult;
        if (ex is COMException com)
            hr = com.ErrorCode;

        if (hr == unchecked((int)0x80040154))
        {
            return "Компонент RDP (mstscax) не зарегистрирован. " +
                   "Установите клиент удалённого рабочего стола или: regsvr32 %SystemRoot%\\System32\\mstscax.dll";
        }

        if (hr == unchecked((int)0x80040111))
        {
            return "Компонент RDP зарегистрирован, но эту версию ActiveX нельзя создать (CLASSNOTAVAILABLE). " +
                   "Manta попробует другую версию; если видите это снова — обновите Remote Desktop.";
        }

        return ex.Message;
    }
}
