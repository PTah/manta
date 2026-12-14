using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Manta.Views.Sessions;

public partial class LocalShellView : UserControl, IDisposable, ISessionLiveStatus, ISessionFocusTarget
{
    private Process? _process;
    private bool _disposed;
    private bool _live;
    private string _shellTag = "powershell";

    public bool IsLive => _live;
    public event Action<bool>? ConnectionStateChanged;

    public void FocusSession() => Terminal.FocusTerminal();

    public LocalShellView()
    {
        InitializeComponent();
        Terminal.InputReceived += OnInput;
        Terminal.TerminalSizeChanged += OnSize;
        Loaded += OnLoadedOnce;
    }

    private void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        StartShell();
    }

    private void ShellBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || ShellBox.SelectedItem is not ComboBoxItem { Tag: string tag })
            return;
        if (string.Equals(tag, _shellTag, StringComparison.OrdinalIgnoreCase))
            return;
        _shellTag = tag;
        StartShell();
    }

    private void Restart_Click(object sender, RoutedEventArgs e) => StartShell();

    private void StartShell()
    {
        StopShell();
        try
        {
            var (file, args) = ResolveShell(_shellTag);
            var psi = new ProcessStartInfo
            {
                FileName = file,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            psi.Environment["TERM"] = "xterm-256color";

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (_, ev) =>
            {
                if (ev.Data is null)
                    return;
                var line = ev.Data + "\r\n";
                Dispatcher.BeginInvoke(() => Terminal.WriteBytes(Encoding.UTF8.GetBytes(line)));
            };
            proc.ErrorDataReceived += (_, ev) =>
            {
                if (ev.Data is null)
                    return;
                var line = ev.Data + "\r\n";
                Dispatcher.BeginInvoke(() => Terminal.WriteBytes(Encoding.UTF8.GetBytes(line)));
            };
            proc.Exited += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                SetLive(false);
                SessionStatus.Text = "Оболочка завершена";
            });

            if (!proc.Start())
                throw new InvalidOperationException("Не удалось запустить процесс.");

            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            _process = proc;
            SetLive(true);
            SessionStatus.Text = $"Локально: {Path.GetFileName(file)}";
            Terminal.WriteBytes(Encoding.UTF8.GetBytes($"[manta] {file} {args}\r\n"));
        }
        catch (Exception ex)
        {
            SetLive(false);
            SessionStatus.Text = "Ошибка: " + ex.Message;
            Services.UiErrors.Show("Manta — локальная оболочка", "Не удалось запустить shell.", ex, Window.GetWindow(this));
        }
    }

    private static (string file, string args) ResolveShell(string tag) => tag switch
    {
        "cmd" => ("cmd.exe", "/Q /K"),
        "pwsh" => ("pwsh.exe", "-NoLogo -NoExit"),
        _ => ("powershell.exe", "-NoLogo -NoExit")
    };

    private void StopShell()
    {
        var p = _process;
        _process = null;
        if (p is null)
            return;
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(2000);
            }
        }
        catch { /* ignore */ }
        try { p.Dispose(); } catch { /* ignore */ }
        SetLive(false);
    }

    private void SetLive(bool live)
    {
        if (_live == live)
            return;
        _live = live;
        ConnectionStateChanged?.Invoke(live);
    }

    private void OnInput(string data)
    {
        try
        {
            if (_process is { HasExited: false })
                _process.StandardInput.Write(data);
        }
        catch (Exception ex)
        {
            SessionStatus.Text = "stdin: " + ex.Message;
        }
    }

    private void OnSize(int cols, int rows) => SizeStatus.Text = $"{cols}×{rows}";

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Terminal.InputReceived -= OnInput;
        Terminal.TerminalSizeChanged -= OnSize;
        StopShell();
    }
}
