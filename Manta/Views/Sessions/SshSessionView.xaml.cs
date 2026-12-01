using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Manta.Infrastructure.Ssh;
using Manta.Models;
using Manta.Services;

namespace Manta.Views.Sessions;

public partial class SshSessionView : UserControl, IDisposable, ISessionLiveStatus
{
    private readonly ConnectionProfile _profile;
    private readonly SessionFactory _factory;
    private readonly KnownHostsStore _knownHosts;
    private readonly AppSettings _settings;
    private ServerSession? _session;
    private string _remotePath = "/";
    private int _cols = 80;
    private int _rows = 24;
    private bool _disposed;
    private bool _explorerVisible = true;
    private bool _live;

    public bool IsLive => _live;
    public event Action<bool>? ConnectionStateChanged;

    public SshSessionView(ConnectionProfile profile, SessionFactory factory, KnownHostsStore knownHosts, AppSettings settings)
    {
        InitializeComponent();
        _profile = profile;
        _factory = factory;
        _knownHosts = knownHosts;
        _settings = settings;
        _explorerVisible = settings.ExplorerVisible;
        ApplyExplorerLayout(settings.ExplorerWidth);
        PathBox.Text = _remotePath;
        Terminal.InputReceived += OnInput;
        Terminal.TerminalSizeChanged += OnSize;
        Loaded += OnLoadedOnce;
        Unloaded += (_, _) => PersistExplorerWidth();
    }

    private async void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        await ConnectAsync();
    }

    public async Task ConnectAsync()
    {
        try
        {
            SetLive(false);
            SessionStatus.Text = $"Подключение к {_profile.Host}…";
            TransferStatus.Text = string.Empty;
            DetachSession();
            _session = _factory.CreateSshSession(_profile);
            _session.HostKeyTrustHandler = TrustHostKey;
            _session.TerminalDataReceived += OnData;
            _session.TerminalError += OnError;
            _session.SessionEnded += OnSessionEnded;
            await _session.ConnectAsync(_cols, _rows);
            SessionStatus.Text = $"SSH {_profile.Username}@{_profile.Host}:{_profile.Port} · online";
            SetLive(true);
            _remotePath = "/";
            PathBox.Text = _remotePath;
            await RefreshFilesAsync();
        }
        catch (Exception ex)
        {
            SetLive(false);
            SessionStatus.Text = $"Ошибка: {ex.Message}";
            UiErrors.Show("Manta — SSH", "Не удалось подключиться.", ex, Window.GetWindow(this));
        }
    }

    private void SetLive(bool live)
    {
        if (_live == live)
            return;
        _live = live;
        ConnectionStateChanged?.Invoke(live);
    }

    private bool TrustHostKey(string host, byte[] hostKey)
    {
        var decision = _knownHosts.Evaluate(host, hostKey);
        return Dispatcher.Invoke(() =>
        {
            switch (decision.Status)
            {
                case TrustStatus.Trusted:
                    return true;
                case TrustStatus.Changed:
                {
                    var answer = MessageBox.Show(
                        Window.GetWindow(this),
                        $"ВНИМАНИЕ: ключ хоста {host} изменился!\n\n{decision.Fingerprint}\n\nПринять новый ключ?",
                        "Manta — known_hosts",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);
                    if (answer != MessageBoxResult.Yes)
                        return false;
                    _knownHosts.Remember(host, hostKey);
                    return true;
                }
                default:
                {
                    var answer = MessageBox.Show(
                        Window.GetWindow(this),
                        $"Неизвестный хост {host}.\n\nОтпечаток: {decision.Fingerprint}\n\nДоверять и сохранить?",
                        "Manta — known_hosts",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);
                    if (answer != MessageBoxResult.Yes)
                        return false;
                    _knownHosts.Remember(host, hostKey);
                    return true;
                }
            }
        });
    }

    private async void Reconnect_Click(object sender, RoutedEventArgs e) => await ConnectAsync();

    private void ToggleExplorer_Click(object sender, RoutedEventArgs e)
    {
        _explorerVisible = !_explorerVisible;
        ApplyExplorerLayout(_explorerVisible ? Math.Max(180, _settings.ExplorerWidth) : 0);
        _settings.ExplorerVisible = _explorerVisible;
        _settings.Save();
    }

    private void ApplyExplorerLayout(double width)
    {
        if (!_explorerVisible || width <= 0)
        {
            ExplorerColumn.Width = new GridLength(0);
            SplitterColumn.Width = new GridLength(0);
            ExplorerPanel.Visibility = Visibility.Collapsed;
            ExplorerSplitter.Visibility = Visibility.Collapsed;
            ToggleExplorerButton.Content = "SFTP ▸";
            return;
        }

        ExplorerColumn.Width = new GridLength(width);
        SplitterColumn.Width = new GridLength(4);
        ExplorerPanel.Visibility = Visibility.Visible;
        ExplorerSplitter.Visibility = Visibility.Visible;
        ToggleExplorerButton.Content = "SFTP ◂";
    }

    private void PersistExplorerWidth()
    {
        if (_explorerVisible && ExplorerColumn.Width.IsAbsolute)
        {
            _settings.ExplorerWidth = ExplorerColumn.Width.Value;
            _settings.ExplorerVisible = true;
            _settings.Save();
        }
    }

    private async Task RefreshFilesAsync()
    {
        if (_session is null || !_session.IsSftpConnected)
            return;

        try
        {
            var items = await _session.GetDirectoryItemsAsync(_remotePath);
            var mapped = items.Select(f => new RemoteFileItem
            {
                Name = f.Name,
                FullPath = f.FullName.Replace('\\', '/'),
                IsDirectory = f.IsDirectory,
                Length = f.Attributes.Size
            }).ToList();

            FilesGrid.ItemsSource = mapped;
            PathBox.Text = _remotePath;
            TransferStatus.Text = $"{mapped.Count} объектов";
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"SFTP: {ex.Message}";
        }
    }

    private async void RefreshFiles_Click(object sender, RoutedEventArgs e) => await RefreshFilesAsync();

    private async void UpDir_Click(object sender, RoutedEventArgs e)
    {
        if (_remotePath is "/" or "")
            return;

        var trimmed = _remotePath.TrimEnd('/');
        var idx = trimmed.LastIndexOf('/');
        _remotePath = idx <= 0 ? "/" : trimmed[..idx];
        await RefreshFilesAsync();
    }

    private async void PathBox_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        _remotePath = NormalizeRemote(PathBox.Text);
        await RefreshFilesAsync();
    }

    private async void FilesGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FilesGrid.SelectedItem is not RemoteFileItem item)
            return;

        if (item.IsDirectory)
        {
            _remotePath = item.FullPath;
            await RefreshFilesAsync();
            return;
        }

        await DownloadItemAsync(item);
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (FilesGrid.SelectedItem is RemoteFileItem { IsDirectory: false } item)
            await DownloadItemAsync(item);
    }

    private async void Upload_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null)
            return;

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Загрузить на сервер",
            Multiselect = true
        };
        if (dlg.ShowDialog() != true)
            return;

        await UploadLocalFilesAsync(dlg.FileNames);
    }

    private void Explorer_OnDragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) && _session?.IsSftpConnected == true)
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            e.Handled = true;
            return;
        }

        e.Effects = System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private async void Explorer_OnDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
            return;

        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is not string[] paths || paths.Length == 0)
            return;

        e.Handled = true;
        await UploadLocalFilesAsync(paths);
    }

    private async Task UploadLocalFilesAsync(IEnumerable<string> localPaths)
    {
        if (_session is null || !_session.IsSftpConnected)
        {
            UiErrors.Show("Manta — SFTP", "SFTP не подключён — загрузка невозможна.", owner: Window.GetWindow(this));
            return;
        }

        var files = localPaths.Where(File.Exists).ToList();
        var dirs = localPaths.Where(Directory.Exists).ToList();
        if (dirs.Count > 0)
        {
            UiErrors.Show(
                "Manta — SFTP",
                "Перетаскивание папок пока не поддерживается. Перетащите отдельные файлы.",
                owner: Window.GetWindow(this));
        }

        if (files.Count == 0)
            return;

        try
        {
            foreach (var local in files)
            {
                var name = Path.GetFileName(local);
                var remote = CombineRemote(_remotePath, name);
                TransferStatus.Text = $"Загрузка → {remote}";
                await _session.UploadFileAsync(local, remote);
            }

            TransferStatus.Text = files.Count == 1
                ? $"Загружено: {Path.GetFileName(files[0])}"
                : $"Загружено файлов: {files.Count}";
            await RefreshFilesAsync();
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"Upload: {ex.Message}";
            UiErrors.Show("Manta — SFTP", "Не удалось загрузить файл(ы).", ex, Window.GetWindow(this));
        }
    }

    private async Task DownloadItemAsync(RemoteFileItem item)
    {
        if (_session is null)
            return;

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Скачать файл",
            FileName = item.Name
        };
        if (dlg.ShowDialog() != true)
            return;

        try
        {
            TransferStatus.Text = $"Скачивание {item.Name}…";
            await _session.DownloadFileAsync(item.FullPath, dlg.FileName);
            TransferStatus.Text = $"Скачано: {item.Name}";
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"Download: {ex.Message}";
            UiErrors.Show("Manta — SFTP", "Не удалось скачать файл.", ex, Window.GetWindow(this));
        }
    }

    private void OnData(byte[] data) => Dispatcher.Invoke(() => Terminal.WriteBytes(data));

    private void OnError(string message) =>
        Dispatcher.Invoke(() =>
        {
            SessionStatus.Text = $"Ошибка потока: {message}";
            SetLive(false);
        });

    private void OnSessionEnded() =>
        Dispatcher.Invoke(() =>
        {
            if (_disposed)
                return;
            SessionStatus.Text = "SSH отключён";
            SetLive(false);
        });

    private void OnInput(string data) => _session?.SendToTerminal(data);

    private void OnSize(int cols, int rows)
    {
        _cols = cols;
        _rows = rows;
        SizeStatus.Text = $"{cols}×{rows}";
        _session?.ResizeTerminal(cols, rows, cols * 10, rows * 20);
    }

    private static string NormalizeRemote(string path)
    {
        path = path.Replace('\\', '/').Trim();
        if (string.IsNullOrEmpty(path))
            return "/";
        if (!path.StartsWith('/'))
            path = "/" + path;
        return path.Length > 1 ? path.TrimEnd('/') : path;
    }

    private static string CombineRemote(string dir, string name)
    {
        dir = NormalizeRemote(dir);
        return dir == "/" ? "/" + name : dir + "/" + name;
    }

    private void DetachSession()
    {
        if (_session is null)
            return;
        _session.TerminalDataReceived -= OnData;
        _session.TerminalError -= OnError;
        _session.SessionEnded -= OnSessionEnded;
        _session.Dispose();
        _session = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        PersistExplorerWidth();
        Terminal.InputReceived -= OnInput;
        Terminal.TerminalSizeChanged -= OnSize;
        DetachSession();
    }
}
