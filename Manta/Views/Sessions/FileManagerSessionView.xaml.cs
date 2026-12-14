using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Manta.Infrastructure.Files;
using Manta.Models;
using Manta.Services;

namespace Manta.Views.Sessions;

public partial class FileManagerSessionView : UserControl, IDisposable, ISessionLiveStatus, ISessionFocusTarget
{
    private readonly ConnectionProfile _profile;
    private readonly CredentialStore _secrets;
    private readonly VaultStore _vault;
    private IRemoteFileSystem? _fs;
    private string _localPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private string _remotePath = "/";
    private bool _disposed;
    private bool _live;

    public bool IsLive => _live;
    public event Action<bool>? ConnectionStateChanged;

    public void FocusSession()
    {
        try { RemoteFilesGrid.Focus(); }
        catch { /* ignore */ }
    }

    public FileManagerSessionView(ConnectionProfile profile, CredentialStore secrets, VaultStore vault)
    {
        InitializeComponent();
        _profile = profile;
        _secrets = secrets;
        _vault = vault;
        RemoteLabel.Text = profile.KindLabel;
        LocalPathBox.Text = _localPath;
        RemotePathBox.Text = _remotePath;
        RefreshLocalFiles();
        Loaded += OnLoadedOnce;
    }

    private async void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        await ConnectAsync();
    }

    private async void Reconnect_Click(object sender, RoutedEventArgs e) => await ConnectAsync();

    public async Task ConnectAsync()
    {
        try
        {
            SetLive(false);
            Detach();
            SessionStatus.Text = $"Подключение {_profile.KindLabel}…";
            _fs = RemoteFileSystemFactory.Create(_profile, _secrets, _vault);
            await _fs.ConnectAsync();
            SetLive(true);
            SessionStatus.Text = $"{_fs.ProtocolLabel} · online";
            _remotePath = "/";
            await RefreshRemoteAsync();
        }
        catch (Exception ex)
        {
            SetLive(false);
            SessionStatus.Text = "Ошибка: " + ex.Message;
            ConnectionErrorLog.Add(_profile.DisplayTitle, _profile.Host, _profile.KindLabel, ex.Message);
            UiErrors.Show($"Manta — {_profile.KindLabel}", "Не удалось подключиться.", ex, Window.GetWindow(this));
        }
    }

    private void Detach()
    {
        try { _fs?.Dispose(); } catch { /* ignore */ }
        _fs = null;
    }

    private void RefreshLocalFiles()
    {
        try
        {
            if (!Directory.Exists(_localPath))
                _localPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            _localPath = Path.GetFullPath(_localPath);
            var items = new List<LocalFileItem>();
            foreach (var dir in Directory.EnumerateDirectories(_localPath))
                items.Add(new LocalFileItem { Name = Path.GetFileName(dir), FullPath = dir, IsDirectory = true, Length = 0 });
            foreach (var file in Directory.EnumerateFiles(_localPath))
            {
                long len = 0;
                try { len = new FileInfo(file).Length; } catch { /* ignore */ }
                items.Add(new LocalFileItem { Name = Path.GetFileName(file), FullPath = file, IsDirectory = false, Length = len });
            }
            LocalFilesGrid.ItemsSource = items.OrderByDescending(i => i.IsDirectory)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
            LocalPathBox.Text = _localPath;
        }
        catch (Exception ex)
        {
            TransferStatus.Text = "Local: " + ex.Message;
        }
    }

    private async Task RefreshRemoteAsync()
    {
        if (_fs is null || !_fs.IsConnected)
            return;
        try
        {
            var entries = await _fs.ListAsync(_remotePath);
            RemoteFilesGrid.ItemsSource = entries.Select(e => new RemoteFileItem
            {
                Name = e.Name,
                FullPath = e.FullPath,
                IsDirectory = e.IsDirectory,
                Length = e.Length
            }).ToList();
            RemotePathBox.Text = _remotePath;
            TransferStatus.Text = $"{_fs.ProtocolLabel}: {entries.Count}";
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"{_profile.KindLabel}: {ex.Message}";
        }
    }

    private void RefreshLocal_Click(object sender, RoutedEventArgs e) => RefreshLocalFiles();
    private async void RefreshRemote_Click(object sender, RoutedEventArgs e) => await RefreshRemoteAsync();

    private void LocalUp_Click(object sender, RoutedEventArgs e)
    {
        var parent = Directory.GetParent(_localPath);
        if (parent is null) return;
        _localPath = parent.FullName;
        RefreshLocalFiles();
    }

    private async void RemoteUp_Click(object sender, RoutedEventArgs e)
    {
        if (_remotePath is "/" or "")
            return;
        var trimmed = _remotePath.TrimEnd('/');
        var idx = trimmed.LastIndexOf('/');
        _remotePath = idx <= 0 ? "/" : trimmed[..idx];
        await RefreshRemoteAsync();
    }

    private void LocalPathBox_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _localPath = LocalPathBox.Text.Trim();
        RefreshLocalFiles();
    }

    private async void RemotePathBox_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _remotePath = NormalizeRemote(RemotePathBox.Text);
        await RefreshRemoteAsync();
    }

    private void LocalFilesGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LocalFilesGrid.SelectedItem is not LocalFileItem item) return;
        if (!item.IsDirectory) return;
        _localPath = item.FullPath;
        RefreshLocalFiles();
    }

    private async void RemoteFilesGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RemoteFilesGrid.SelectedItem is not RemoteFileItem item) return;
        if (item.IsDirectory)
        {
            _remotePath = NormalizeRemote(item.FullPath);
            await RefreshRemoteAsync();
            return;
        }
        await DownloadOneAsync(item);
    }

    private async void CopyLocalToRemote_Click(object sender, RoutedEventArgs e)
    {
        if (_fs is null) return;
        var files = LocalFilesGrid.SelectedItems.OfType<LocalFileItem>().Where(i => !i.IsDirectory).ToList();
        if (files.Count == 0)
        {
            UiErrors.Show("Manta — FM", "Выберите локальные файлы.", owner: Window.GetWindow(this));
            return;
        }

        try
        {
            foreach (var f in files)
            {
                var remote = CombineRemote(_remotePath, f.Name);
                TransferStatus.Text = $"↑ {f.Name}";
                await _fs.UploadAsync(f.FullPath, remote);
            }
            TransferStatus.Text = $"Загружено: {files.Count}";
            await RefreshRemoteAsync();
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — FM", "Ошибка загрузки.", ex, Window.GetWindow(this));
        }
    }

    private async void CopyRemoteToLocal_Click(object sender, RoutedEventArgs e)
    {
        var files = RemoteFilesGrid.SelectedItems.OfType<RemoteFileItem>().Where(i => !i.IsDirectory).ToList();
        if (files.Count == 0)
        {
            UiErrors.Show("Manta — FM", "Выберите удалённые файлы.", owner: Window.GetWindow(this));
            return;
        }
        foreach (var f in files)
            await DownloadOneAsync(f);
    }

    private async Task DownloadOneAsync(RemoteFileItem item)
    {
        if (_fs is null) return;
        try
        {
            Directory.CreateDirectory(_localPath);
            var local = Path.Combine(_localPath, item.Name);
            TransferStatus.Text = $"↓ {item.Name}";
            await _fs.DownloadAsync(item.FullPath, local);
            TransferStatus.Text = $"Скачано: {item.Name}";
            RefreshLocalFiles();
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — FM", "Ошибка скачивания.", ex, Window.GetWindow(this));
        }
    }

    private async void Mkdir_Click(object sender, RoutedEventArgs e)
    {
        if (_fs is null) return;
        var dlg = new TextPromptWindow("Новый каталог", "Имя:", "new-folder") { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true) return;
        var name = dlg.Value.Replace('\\', '/').Trim('/');
        if (string.IsNullOrWhiteSpace(name) || name.Contains('/'))
        {
            UiErrors.Show("Manta — FM", "Имя без слэшей.", owner: Window.GetWindow(this));
            return;
        }
        try
        {
            await _fs.CreateDirectoryAsync(CombineRemote(_remotePath, name));
            await RefreshRemoteAsync();
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — FM", "Не удалось создать каталог.", ex, Window.GetWindow(this));
        }
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_fs is null || RemoteFilesGrid.SelectedItem is not RemoteFileItem item) return;
        var dlg = new TextPromptWindow("Переименовать", "Новое имя:", item.Name) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true) return;
        var name = dlg.Value.Replace('\\', '/').Trim('/');
        if (string.IsNullOrWhiteSpace(name) || name.Contains('/')) return;
        try
        {
            await _fs.RenameAsync(item.FullPath, CombineRemote(_remotePath, name));
            await RefreshRemoteAsync();
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — FM", "Не удалось переименовать.", ex, Window.GetWindow(this));
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_fs is null || RemoteFilesGrid.SelectedItem is not RemoteFileItem item) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Удалить «{item.Name}»?", "Manta — FM",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        try
        {
            await _fs.DeleteAsync(item.FullPath, item.IsDirectory);
            await RefreshRemoteAsync();
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — FM", "Не удалось удалить.", ex, Window.GetWindow(this));
        }
    }

    private static string NormalizeRemote(string path)
    {
        path = (path ?? "/").Replace('\\', '/').Trim();
        if (string.IsNullOrEmpty(path)) return "/";
        if (!path.StartsWith('/')) path = "/" + path;
        return path.TrimEnd('/') is "" or "/" ? "/" : path.TrimEnd('/');
    }

    private static string CombineRemote(string dir, string name)
    {
        dir = NormalizeRemote(dir);
        return dir == "/" ? "/" + name : dir + "/" + name;
    }

    private void SetLive(bool live)
    {
        if (_live == live) return;
        _live = live;
        ConnectionStateChanged?.Invoke(live);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Detach();
    }
}
