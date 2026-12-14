using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;

namespace Manta.Views.Terminal;

public partial class XtermHost : UserControl
{
    private bool _ready;
    private readonly Queue<byte[]> _pending = new();
    private readonly System.Windows.Threading.DispatcherTimer _fitTimer;

    public event Action<string>? InputReceived;
    public event Action<int, int>? TerminalSizeChanged;
    public event Action<string>? CwdChanged;

    public XtermHost()
    {
        InitializeComponent();
        _fitTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(80)
        };
        _fitTimer.Tick += (_, _) =>
        {
            _fitTimer.Stop();
            Fit();
        };
        Loaded += OnLoaded;
        SizeChanged += (_, _) => ScheduleFit();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        var userData = Path.Combine(Services.AppPaths.Root, "webview2");
        Directory.CreateDirectory(userData);
        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userData);
        await WebView.EnsureCoreWebView2Async(env);

        var assets = Path.Combine(AppContext.BaseDirectory, "Assets", "terminal");
        WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
            "manta.assets",
            assets,
            CoreWebView2HostResourceAccessKind.Allow);

        WebView.CoreWebView2.WebMessageReceived += OnWebMessage;
        WebView.CoreWebView2.Navigate("https://manta.assets/index.html");
        WebView.SizeChanged += (_, _) => ScheduleFit();
    }

    private void ScheduleFit()
    {
        if (!_ready)
            return;
        _fitTimer.Stop();
        _fitTimer.Start();
    }

    public void WriteBytes(byte[] data)
    {
        if (!_ready)
        {
            _pending.Enqueue(data);
            return;
        }

        PostWrite(data);
    }

    public void Fit()
    {
        if (_ready)
            WebView.CoreWebView2.PostWebMessageAsJson("""{"type":"fit"}""");
    }

    public void FocusTerminal()
    {
        try
        {
            WebView.Focus();
            Keyboard.Focus(WebView);
            if (_ready && WebView.CoreWebView2 is not null)
                WebView.CoreWebView2.PostWebMessageAsJson("""{"type":"focus"}""");
        }
        catch
        {
            /* WebView ещё не готов */
        }
    }

    private void PostWrite(byte[] data)
    {
        var b64 = Convert.ToBase64String(data);
        var json = JsonSerializer.Serialize(new { type = "write", data = b64 });
        WebView.CoreWebView2.PostWebMessageAsJson(json);
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
        var root = doc.RootElement;
        if (!root.TryGetProperty("type", out var typeProp))
            return;

        var type = typeProp.GetString();
        switch (type)
        {
            case "ready":
                _ready = true;
                while (_pending.Count > 0)
                    PostWrite(_pending.Dequeue());
                Fit();
                break;
            case "input":
                if (root.TryGetProperty("data", out var data))
                    InputReceived?.Invoke(data.GetString() ?? string.Empty);
                break;
            case "resize":
                if (root.TryGetProperty("cols", out var cols) && root.TryGetProperty("rows", out var rows))
                    TerminalSizeChanged?.Invoke(cols.GetInt32(), rows.GetInt32());
                break;
            case "cwd":
                if (root.TryGetProperty("path", out var path))
                {
                    var p = path.GetString();
                    if (!string.IsNullOrWhiteSpace(p))
                        CwdChanged?.Invoke(p);
                }
                break;
        }
    }
}
