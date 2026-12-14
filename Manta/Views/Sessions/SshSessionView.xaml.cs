using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Manta.Infrastructure.Ssh;
using Manta.Models;
using Manta.Services;
using Manta.Services.Ai;

namespace Manta.Views.Sessions;

public partial class SshSessionView : UserControl, IDisposable, ISessionLiveStatus, IBroadcastTarget, ISessionFocusTarget
{
    private readonly ConnectionProfile _profile;
    private readonly SessionFactory _factory;
    private readonly KnownHostsStore _knownHosts;
    private readonly AppSettings _settings;
    private readonly MacroStore _macros;
    private readonly TerminalOutputBuffer _termBuffer = new();
    private bool _aiVisible;
    private ServerSession? _session;
    private string _remotePath = "/";
    private string _localPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private int _cols = 80;
    private int _rows = 24;
    private bool _disposed;
    private bool _explorerVisible = true;
    private bool _live;
    private bool _navigatingFromTerminal;
    private bool _reconnectScheduled;
    private int _reconnectAttempt;
    private bool _recording;
    private readonly StringBuilder _recordBuffer = new();
    private DispatcherTimer? _cwdDebounce;
    private bool _disconnectUiDone;

    public bool IsLive => _live;
    public bool CanBroadcast => _live && _session?.IsSshConnected == true;
    public event Action<bool>? ConnectionStateChanged;

    public void FocusSession() => Terminal.FocusTerminal();

    public SshSessionView(
        ConnectionProfile profile,
        SessionFactory factory,
        KnownHostsStore knownHosts,
        AppSettings settings,
        MacroStore? macros = null)
    {
        InitializeComponent();
        _profile = profile;
        _factory = factory;
        _knownHosts = knownHosts;
        _settings = settings;
        _macros = macros ?? new MacroStore();
        _explorerVisible = settings.ExplorerVisible;
        ApplyExplorerLayout(settings.ExplorerWidth);
        PathBox.Text = _remotePath;
        LocalPathBox.Text = _localPath;
        RefreshLocalFiles();
        Terminal.InputReceived += OnInput;
        Terminal.TerminalSizeChanged += OnSize;
        Terminal.CwdChanged += OnTerminalCwd;
        AiPanel.GetTerminalContext = () => _termBuffer.Snapshot();
        AiPanel.RunCommand = InjectRaw;
        var aiCfg = new AiConfigStore().Load();
        _termBuffer.SetMaxChars(aiCfg.MaxContextChars);
        Loaded += OnLoadedOnce;
        Unloaded += (_, _) => PersistExplorerWidth();
    }

    private async void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        await ConnectAsync();
    }

    public async Task ConnectAsync(bool fromAutoReconnect = false)
    {
        try
        {
            _reconnectScheduled = false;
            SetLive(false);
            SessionStatus.Text = fromAutoReconnect
                ? $"Переподключение к {_profile.Host}… (попытка {_reconnectAttempt})"
                : $"Подключение к {_profile.Host}…";
            TransferStatus.Text = string.Empty;
            DetachSession();
            _session = _factory.CreateSshSession(_profile);
            _session.HostKeyTrustHandler = TrustHostKey;
            _session.TerminalDataReceived += OnData;
            _session.TerminalError += OnError;
            _session.SessionEnded += OnSessionEnded;
            await _session.ConnectAsync(_cols, _rows);
            SessionStatus.Text = $"SSH {_profile.Username}@{_profile.Host}:{_profile.Port} · online";
            _disconnectUiDone = false;
            SetLive(true);
            _reconnectAttempt = 0;
            if (!fromAutoReconnect)
            {
                _remotePath = "/";
                PathBox.Text = _remotePath;
            }

            AiPanel.ResetConsent();
            _termBuffer.Clear();
            TryEnableOsc7Hint();
            RefreshLocalFiles();
            await RefreshFilesAsync();
        }
        catch (Exception ex)
        {
            SetLive(false);
            SessionStatus.Text = $"Ошибка: {ex.Message}";
            ConnectionErrorLog.Add(_profile.DisplayTitle, $"{_profile.Host}:{_profile.Port}", "SSH", ex.Message);
            if (!fromAutoReconnect)
                UiErrors.Show("Manta — SSH", "Не удалось подключиться.", ex, Window.GetWindow(this));
            else
                ScheduleAutoReconnect();
        }
    }

    private void InsertPassword_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !_session.IsSshConnected)
        {
            UiErrors.Show("Manta — SSH", "Нет активной SSH-сессии.", owner: Window.GetWindow(this));
            return;
        }

        var password = _factory.ResolveSessionPassword(_profile);
        if (string.IsNullOrEmpty(password))
        {
            UiErrors.Show(
                "Manta — SSH",
                "Пароль не найден в vault и в секретах профиля.",
                owner: Window.GetWindow(this));
            return;
        }

        InjectRaw(password);
        TransferStatus.Text = "Пароль отправлен в терминал";
    }

    public void BroadcastLine(string line)
    {
        if (!CanBroadcast)
            return;
        var text = line.EndsWith('\n') ? line : line + "\n";
        InjectRaw(text);
    }

    private void InjectRaw(string text)
    {
        if (_recording)
            _recordBuffer.Append(text);
        _session?.SendToTerminal(text);
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recording)
        {
            _recording = false;
            RecordButton.Content = "●";
            RecordButton.ClearValue(Control.ForegroundProperty);
            var body = _recordBuffer.ToString();
            _recordBuffer.Clear();
            if (string.IsNullOrWhiteSpace(body))
            {
                TransferStatus.Text = "Запись пуста";
                return;
            }

            var nameDlg = new TextPromptWindow("Сохранить макрос", "Имя макроса:", $"macro-{DateTime.Now:HHmmss}")
            {
                Owner = Window.GetWindow(this)
            };
            if (nameDlg.ShowDialog() != true)
            {
                TransferStatus.Text = "Запись отменена";
                return;
            }

            _macros.Upsert(new MacroEntry { Name = nameDlg.Value, Body = body });
            TransferStatus.Text = $"Макрос «{nameDlg.Value}» сохранён";
            return;
        }

        _recording = true;
        _recordBuffer.Clear();
        RecordButton.Content = "■";
        RecordButton.Foreground = System.Windows.Media.Brushes.OrangeRed;
        TransferStatus.Text = "Запись макроса…";
    }

    private void Tunnel_Click(object sender, RoutedEventArgs e)
    {
        if (_session?.IsSshConnected != true)
        {
            UiErrors.Show("Manta — tunnel", "SSH не подключён.", owner: Window.GetWindow(this));
            return;
        }

        var existing = _session.ListLocalForwards();
        var hint = existing.Count == 0
            ? "Формат: localPort:remoteHost:remotePort\nПример: 8080:127.0.0.1:80\nlocalPort=0 — любой свободный."
            : "Уже открыто:\n" + string.Join("\n", existing) + "\n\nНовый (local:host:port) или stop — закрыть все:";

        var dlg = new TextPromptWindow("Port-forward", hint, "0:127.0.0.1:80")
        {
            Owner = Window.GetWindow(this)
        };
        if (dlg.ShowDialog() != true)
            return;

        var value = dlg.Value.Trim();
        if (string.Equals(value, "stop", StringComparison.OrdinalIgnoreCase))
        {
            _session.StopAllLocalForwards();
            TransferStatus.Text = "Все forward закрыты";
            return;
        }

        var parts = value.Split(':');
        if (parts.Length < 3 ||
            !uint.TryParse(parts[0], out var localPort) ||
            !uint.TryParse(parts[^1], out var remotePort))
        {
            UiErrors.Show("Manta — tunnel", "Ожидается localPort:remoteHost:remotePort", owner: Window.GetWindow(this));
            return;
        }

        var remoteHost = string.Join(':', parts.Skip(1).Take(parts.Length - 2));
        try
        {
            var desc = _session.StartLocalForward(localPort, remoteHost, remotePort);
            TransferStatus.Text = "Tunnel: " + desc;
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — tunnel", "Не удалось открыть forward.", ex, Window.GetWindow(this));
        }
    }

    private void TryEnableOsc7Hint()
    {
        if (!_settings.SyncExplorerWithTerminal || _session is null)
            return;

        // Мягкая подсказка bash/zsh: печатать OSC 7 перед каждым prompt (если ещё нет shell-integration).
        const string snippet =
            "if [ -n \"$BASH_VERSION\" ] || [ -n \"$ZSH_VERSION\" ]; then " +
            "__manta_osc7(){ printf '\\033]7;file://%s%s\\033\\\\' \"${HOSTNAME:-localhost}\" \"$PWD\"; }; " +
            "case \":${PROMPT_COMMAND}:\" in *:*__manta_osc7:*) ;; *) " +
            "PROMPT_COMMAND=\"__manta_osc7${PROMPT_COMMAND:+;$PROMPT_COMMAND}\";; esac; fi\n";
        _session.SendToTerminal(snippet);
    }

    private void SetLive(bool live)
    {
        if (_live == live)
        {
            // Повторный offline (reconnect loop) — всё равно обновить хром вкладки (✗ / красный).
            if (!live)
                ConnectionStateChanged?.Invoke(false);
            return;
        }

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

    private async void Reconnect_Click(object sender, RoutedEventArgs e)
    {
        _reconnectAttempt = 0;
        await ConnectAsync();
    }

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
            TransferStatus.Text = $"SFTP: {mapped.Count}";
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"SFTP: {ex.Message}";
        }
    }

    private void RefreshLocalFiles()
    {
        try
        {
            var path = string.IsNullOrWhiteSpace(_localPath)
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : _localPath;
            if (!Directory.Exists(path))
                path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            _localPath = Path.GetFullPath(path);

            var items = new List<LocalFileItem>();
            foreach (var dir in Directory.EnumerateDirectories(_localPath))
            {
                items.Add(new LocalFileItem
                {
                    Name = Path.GetFileName(dir),
                    FullPath = dir,
                    IsDirectory = true,
                    Length = 0
                });
            }

            foreach (var file in Directory.EnumerateFiles(_localPath))
            {
                long len = 0;
                try { len = new FileInfo(file).Length; } catch { /* ignore */ }
                items.Add(new LocalFileItem
                {
                    Name = Path.GetFileName(file),
                    FullPath = file,
                    IsDirectory = false,
                    Length = len
                });
            }

            LocalFilesGrid.ItemsSource = items
                .OrderByDescending(i => i.IsDirectory)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            LocalPathBox.Text = _localPath;
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"Local: {ex.Message}";
        }
    }

    private async void RefreshFiles_Click(object sender, RoutedEventArgs e) => await RefreshFilesAsync();
    private void RefreshLocal_Click(object sender, RoutedEventArgs e) => RefreshLocalFiles();

    private async void UpDir_Click(object sender, RoutedEventArgs e)
    {
        if (_remotePath is "/" or "")
            return;

        var trimmed = _remotePath.TrimEnd('/');
        var idx = trimmed.LastIndexOf('/');
        await NavigateExplorerAsync(idx <= 0 ? "/" : trimmed[..idx], pushCd: true);
    }

    private void LocalUp_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var parent = Directory.GetParent(_localPath);
            if (parent is null)
                return;
            _localPath = parent.FullName;
            RefreshLocalFiles();
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"Local: {ex.Message}";
        }
    }

    private async void PathBox_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        await NavigateExplorerAsync(NormalizeRemote(PathBox.Text), pushCd: true);
    }

    private void LocalPathBox_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        _localPath = LocalPathBox.Text.Trim();
        RefreshLocalFiles();
    }

    private async void FilesGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FilesGrid.SelectedItem is not RemoteFileItem item)
            return;

        if (item.IsDirectory)
        {
            await NavigateExplorerAsync(item.FullPath, pushCd: true);
            return;
        }

        await DownloadToLocalFolderAsync(item);
    }

    private void LocalFilesGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LocalFilesGrid.SelectedItem is not LocalFileItem item)
            return;
        if (item.IsDirectory)
        {
            _localPath = item.FullPath;
            RefreshLocalFiles();
        }
    }

    private async void CopyLocalToRemote_Click(object sender, RoutedEventArgs e)
    {
        var files = LocalFilesGrid.SelectedItems.OfType<LocalFileItem>()
            .Where(i => !i.IsDirectory)
            .Select(i => i.FullPath)
            .ToList();
        if (files.Count == 0)
        {
            UiErrors.Show("Manta — SFTP", "Выберите локальные файлы (не папки).", owner: Window.GetWindow(this));
            return;
        }

        await UploadLocalFilesAsync(files);
    }

    private async void CopyRemoteToLocal_Click(object sender, RoutedEventArgs e)
    {
        var files = FilesGrid.SelectedItems.OfType<RemoteFileItem>()
            .Where(i => !i.IsDirectory)
            .ToList();
        if (files.Count == 0)
        {
            UiErrors.Show("Manta — SFTP", "Выберите файлы на SFTP.", owner: Window.GetWindow(this));
            return;
        }

        foreach (var item in files)
            await DownloadToLocalFolderAsync(item);
    }

    private async Task DownloadToLocalFolderAsync(RemoteFileItem item)
    {
        if (_session is null || item.IsDirectory)
            return;

        try
        {
            Directory.CreateDirectory(_localPath);
            var local = Path.Combine(_localPath, item.Name);
            var progress = new Progress<double>(p =>
                TransferStatus.Text = $"Скачивание {item.Name}… ({p:0}%)");
            await _session.DownloadFileAsync(item.FullPath, local, progress);
            TransferStatus.Text = $"Скачано → {_localPath}: {item.Name}";
            RefreshLocalFiles();
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"Download: {ex.Message}";
            UiErrors.Show("Manta — SFTP", "Не удалось скачать файл.", ex, Window.GetWindow(this));
        }
    }

    private async Task NavigateExplorerAsync(string path, bool pushCd)
    {
        _remotePath = NormalizeRemote(path);
        await RefreshFilesAsync();
        if (pushCd && _settings.SyncExplorerWithTerminal && !_navigatingFromTerminal)
            SendCdToTerminal(_remotePath);
    }

    private void SendCdToTerminal(string path)
    {
        if (_session is null || !_session.IsSshConnected)
            return;
        var escaped = path.Replace("'", "'\\''");
        _session.SendToTerminal($"cd '{escaped}'\n");
    }

    private void OnTerminalCwd(string path)
    {
        if (!_settings.SyncExplorerWithTerminal || _disposed)
            return;

        var normalized = NormalizeRemote(path);
        if (string.Equals(normalized, _remotePath, StringComparison.Ordinal))
            return;

        _cwdDebounce ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _cwdDebounce.Stop();
        _cwdDebounce.Tick -= CwdDebounce_Tick;
        _cwdDebounce.Tick += CwdDebounce_Tick;
        _cwdDebounce.Tag = normalized;
        _cwdDebounce.Start();
    }

    private async void CwdDebounce_Tick(object? sender, EventArgs e)
    {
        if (_cwdDebounce is null)
            return;
        _cwdDebounce.Stop();
        if (_cwdDebounce.Tag is not string path)
            return;

        _navigatingFromTerminal = true;
        try
        {
            await NavigateExplorerAsync(path, pushCd: false);
        }
        finally
        {
            _navigatingFromTerminal = false;
        }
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

    private async void Mkdir_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || !_session.IsSftpConnected)
            return;

        var dlg = new TextPromptWindow("Новый каталог", "Имя каталога:", "new-folder")
        {
            Owner = Window.GetWindow(this)
        };
        if (dlg.ShowDialog() != true)
            return;

        var name = dlg.Value.Replace('\\', '/').Trim('/');
        if (name.Contains('/'))
        {
            UiErrors.Show("Manta — SFTP", "Укажите имя без слэшей.", owner: Window.GetWindow(this));
            return;
        }

        try
        {
            var remote = CombineRemote(_remotePath, name);
            TransferStatus.Text = $"Создание {remote}…";
            await _session.CreateDirectoryAsync(remote);
            TransferStatus.Text = $"Создано: {name}";
            await RefreshFilesAsync();
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"mkdir: {ex.Message}";
            UiErrors.Show("Manta — SFTP", "Не удалось создать каталог.", ex, Window.GetWindow(this));
        }
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || FilesGrid.SelectedItem is not RemoteFileItem item)
            return;

        var dlg = new TextPromptWindow("Переименовать", "Новое имя:", item.Name)
        {
            Owner = Window.GetWindow(this)
        };
        if (dlg.ShowDialog() != true)
            return;

        var name = dlg.Value.Replace('\\', '/').Trim('/');
        if (string.IsNullOrWhiteSpace(name) || name.Contains('/'))
        {
            UiErrors.Show("Manta — SFTP", "Укажите имя без слэшей.", owner: Window.GetWindow(this));
            return;
        }

        var newPath = CombineRemote(_remotePath, name);
        if (string.Equals(newPath, item.FullPath, StringComparison.Ordinal))
            return;

        try
        {
            TransferStatus.Text = $"Переименование → {name}…";
            await _session.RenameAsync(item.FullPath, newPath);
            TransferStatus.Text = $"Переименовано: {name}";
            await RefreshFilesAsync();
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"rename: {ex.Message}";
            UiErrors.Show("Manta — SFTP", "Не удалось переименовать.", ex, Window.GetWindow(this));
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null || FilesGrid.SelectedItem is not RemoteFileItem item)
            return;

        var kind = item.IsDirectory ? "каталог" : "файл";
        var answer = MessageBox.Show(
            Window.GetWindow(this),
            $"Удалить {kind} «{item.Name}»?",
            "Manta — SFTP",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            TransferStatus.Text = $"Удаление {item.Name}…";
            await _session.DeleteAsync(item.FullPath, item.IsDirectory);
            TransferStatus.Text = $"Удалено: {item.Name}";
            await RefreshFilesAsync();
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"delete: {ex.Message}";
            UiErrors.Show("Manta — SFTP", "Не удалось удалить.", ex, Window.GetWindow(this));
        }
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
                var progress = new Progress<double>(p =>
                    TransferStatus.Text = $"Загрузка → {name} ({p:0}%)");
                await _session.UploadFileAsync(local, remote, progress);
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
            FileName = item.Name,
            InitialDirectory = Directory.Exists(_localPath) ? _localPath : null
        };
        if (dlg.ShowDialog() != true)
            return;

        try
        {
            var progress = new Progress<double>(p =>
                TransferStatus.Text = $"Скачивание {item.Name}… ({p:0}%)");
            await _session.DownloadFileAsync(item.FullPath, dlg.FileName, progress);
            TransferStatus.Text = $"Скачано: {item.Name}";
            var dir = Path.GetDirectoryName(dlg.FileName);
            if (!string.IsNullOrEmpty(dir))
            {
                _localPath = dir;
                RefreshLocalFiles();
            }
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"Download: {ex.Message}";
            UiErrors.Show("Manta — SFTP", "Не удалось скачать файл.", ex, Window.GetWindow(this));
        }
    }

    private void ToggleAi_Click(object sender, RoutedEventArgs e)
    {
        _aiVisible = !_aiVisible;
        if (_aiVisible)
        {
            AiRow.Height = new GridLength(200);
            AiPanel.Visibility = Visibility.Visible;
            AiToggleButton.Content = "ИИ ▾";
        }
        else
        {
            AiRow.Height = new GridLength(0);
            AiPanel.Visibility = Visibility.Collapsed;
            AiToggleButton.Content = "ИИ";
        }
    }

    private void OnData(byte[] data) => Dispatcher.Invoke(() =>
    {
        _termBuffer.AppendUtf8(data);
        Terminal.WriteBytes(data);
    });

    private void OnError(string message) =>
        Dispatcher.Invoke(() =>
        {
            if (_disposed)
                return;
            MarkDisconnected($"Ошибка потока: {message}", scheduleReconnect: false);
        });

    private void OnSessionEnded() =>
        Dispatcher.Invoke(() =>
        {
            if (_disposed)
                return;
            MarkDisconnected("SSH отключён (сервер или сеть)", scheduleReconnect: true);
        });

    private void MarkDisconnected(string reason, bool scheduleReconnect)
    {
        SetLive(false);
        AiPanel.ResetConsent();
        if (!_disconnectUiDone)
        {
            _disconnectUiDone = true;
            SessionStatus.Text = reason;
            // Явный разрыв в терминале — иначе после reboot MotD сливается с прошлой сессией.
            try
            {
                var line = "\r\n\u001b[91m*** " + reason + " ***\u001b[0m\r\n";
                Terminal.WriteBytes(Encoding.UTF8.GetBytes(line));
            }
            catch
            {
                /* WebView ещё не готов */
            }
        }
        else
        {
            SessionStatus.Text = reason;
        }

        if (scheduleReconnect || _settings.SshAutoReconnect)
            ScheduleAutoReconnect();
    }

    private void ScheduleAutoReconnect()
    {
        if (_disposed || !_settings.SshAutoReconnect || _reconnectScheduled)
            return;

        _reconnectScheduled = true;
        _reconnectAttempt++;
        var delaySec = Math.Min(30, 2 * _reconnectAttempt);
        SessionStatus.Text = $"SSH отключён · авто-reconnect через {delaySec} с…";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(delaySec) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            if (_disposed || _live)
                return;
            await ConnectAsync(fromAutoReconnect: true);
        };
        timer.Start();
    }

    private void OnInput(string data) => InjectRaw(data);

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
        if (_cwdDebounce is not null)
        {
            _cwdDebounce.Stop();
            _cwdDebounce.Tick -= CwdDebounce_Tick;
        }
        PersistExplorerWidth();
        Terminal.InputReceived -= OnInput;
        Terminal.TerminalSizeChanged -= OnSize;
        Terminal.CwdChanged -= OnTerminalCwd;
        DetachSession();
    }
}
