using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Manta.Models;
using Manta.Services;
using Manta.Services.Update;
using Manta.Views;
using Manta.Views.Sessions;

namespace Manta;

public partial class MainWindow : Window
{
    public const string UngroupedKey = "";
    public const string UngroupedTitle = "Без группы";

    private static readonly Brush TabDeadBrush = CreateFrozenBrush(0xE8, 0x3B, 0x3B);
    private static readonly Brush TabLiveSelectedBg = CreateFrozenBrush(0x2E, 0x7D, 0x32);
    private static readonly Brush TabDeadSelectedBg = CreateFrozenBrush(0xC6, 0x28, 0x28);
    private static readonly Brush TabDeadIdleBg = CreateFrozenBrush(0x4A, 0x1C, 0x1C);

    private readonly CredentialStore _secrets = new();
    private readonly VaultStore _vault = new();
    private readonly ProfileRepository _profiles;
    private readonly SessionFactory _sessions;
    private readonly KnownHostsStore _knownHosts = new();
    private readonly OpenSessionsStore _openSessions = new();
    private readonly MacroStore _macros = new();
    private readonly AppSettings _settings;
    private bool _restoring;
    private bool _persistReady;
    private bool _boundsReady;
    private System.Windows.Point _dragStart;
    private ProfileTreeItem? _dragItem;
    private DispatcherTimer? _boundsSaveTimer;
    private const string ProfileDragFormat = "Manta.ProfileDrag";

    public MainWindow(AppSettings? settings = null)
    {
        InitializeComponent();
        Title = $"Manta — менеджер сессий RDP/SSH — {UpdateService.CurrentVersion}";
        _settings = settings ?? AppSettings.Load();
        _profiles = new ProfileRepository(_secrets);
        _sessions = new SessionFactory(_secrets, _vault, _settings, _profiles);
        ApplySidebarWidth(_settings.SidebarWidth);
        ApplyWindowBounds();
        RefreshProfiles();
        Loaded += OnLoadedOnce;
        SizeChanged += (_, _) => SchedulePersistWindowBounds();
        LocationChanged += (_, _) => SchedulePersistWindowBounds();
        StateChanged += (_, _) => SchedulePersistWindowBounds();
        Closing += (_, _) => PersistUiState();
        Closed += (_, _) =>
        {
            PersistUiState();
            PersistOpenSessions();
            PersistExpandedGroups();
            DisposeSessionTabs();
        };
    }

    private void ApplyWindowBounds()
    {
        var w = _settings.WindowWidth;
        var h = _settings.WindowHeight;
        if (w is >= 640 and <= 10000)
            Width = w;
        if (h is >= 480 and <= 10000)
            Height = h;

        var left = _settings.WindowLeft;
        var top = _settings.WindowTop;
        if (left is double l && top is double t && IsOnAnyScreen(l, t, Width, Height))
        {
            Left = l;
            Top = t;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (_settings.WindowMaximized)
            WindowState = WindowState.Maximized;

        // Не писать геометрию, пока окно само не стабилизируется после Show.
        Dispatcher.BeginInvoke(() => { _boundsReady = true; }, DispatcherPriority.ApplicationIdle);
    }

    private static bool IsOnAnyScreen(double left, double top, double width, double height)
    {
        // Хотя бы угол окна должен попадать в виртуальный рабочий стол.
        var vx = SystemParameters.VirtualScreenLeft;
        var vy = SystemParameters.VirtualScreenTop;
        var vw = SystemParameters.VirtualScreenWidth;
        var vh = SystemParameters.VirtualScreenHeight;
        var cx = left + Math.Min(40, width / 2);
        var cy = top + Math.Min(40, height / 2);
        return cx >= vx && cy >= vy && cx <= vx + vw && cy <= vy + vh;
    }

    private void SchedulePersistWindowBounds()
    {
        if (!_boundsReady || WindowState == WindowState.Minimized)
            return;

        _boundsSaveTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _boundsSaveTimer.Tick -= BoundsSaveTimer_OnTick;
        _boundsSaveTimer.Tick += BoundsSaveTimer_OnTick;
        _boundsSaveTimer.Stop();
        _boundsSaveTimer.Start();
    }

    private void BoundsSaveTimer_OnTick(object? sender, EventArgs e)
    {
        _boundsSaveTimer?.Stop();
        PersistWindowBounds();
    }

    /// <summary>Вызывается и перед Environment.Exit при обновлении — Closing может не успеть.</summary>
    public void PersistUiState()
    {
        try
        {
            _boundsSaveTimer?.Stop();
            PersistWindowBounds();
            PersistSidebarWidth();
        }
        catch (Exception ex)
        {
            AppLog.Warn("PersistUiState failed: " + ex.Message);
        }
    }

    private void PersistWindowBounds()
    {
        try
        {
            if (WindowState == WindowState.Minimized)
                return;

            double width, height, left, top;
            bool maximized;
            if (WindowState == WindowState.Maximized)
            {
                maximized = true;
                width = RestoreBounds.Width;
                height = RestoreBounds.Height;
                left = RestoreBounds.Left;
                top = RestoreBounds.Top;
            }
            else
            {
                maximized = false;
                width = ActualWidth > 1 ? ActualWidth : Width;
                height = ActualHeight > 1 ? ActualHeight : Height;
                left = Left;
                top = Top;
            }

            if (width is < 640 or > 10000 || height is < 480 or > 10000)
                return;

            var changed =
                Math.Abs(_settings.WindowWidth - width) > 0.5 ||
                Math.Abs(_settings.WindowHeight - height) > 0.5 ||
                _settings.WindowMaximized != maximized ||
                _settings.WindowLeft is null ||
                _settings.WindowTop is null ||
                Math.Abs((_settings.WindowLeft ?? 0) - left) > 0.5 ||
                Math.Abs((_settings.WindowTop ?? 0) - top) > 0.5;

            if (!changed)
                return;

            _settings.WindowMaximized = maximized;
            _settings.WindowWidth = width;
            _settings.WindowHeight = height;
            _settings.WindowLeft = left;
            _settings.WindowTop = top;
            _settings.Save();
            AppLog.Info($"Window bounds saved {width:0}x{height:0} @ {left:0},{top:0} maximized={maximized}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("PersistWindowBounds failed: " + ex.Message);
        }
    }

    private void ApplySidebarWidth(double width)
    {
        if (width is < 160 or > 640)
            width = 300;
        SidebarColumn.Width = new GridLength(width);
    }

    private void PersistSidebarWidth()
    {
        try
        {
            if (SidebarColumn.Width.IsAbsolute)
            {
                var w = SidebarColumn.Width.Value;
                if (Math.Abs(w - _settings.SidebarWidth) < 0.5)
                    return;
                _settings.SidebarWidth = w;
                _settings.Save();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("PersistSidebarWidth failed: " + ex.Message);
        }
    }

    private void SidebarSplitter_OnDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) =>
        PersistSidebarWidth();

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private Brush LiveTabBrush() =>
        TryFindResource("App.Fg") as Brush ?? CreateFrozenBrush(0xDD, 0xDD, 0xDD);

    private void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        RestoreOpenSessions();
        _persistReady = true;
    }

    private ProfileTreeItem? SelectedTreeItem => ProfilesTree.SelectedItem as ProfileTreeItem;

    private ConnectionProfile? SelectedProfile =>
        SelectedTreeItem is { IsGroup: false, Profile: { } p } ? p : null;

    private void SearchBox_OnTextChanged(object sender, TextChangedEventArgs e) => RefreshProfiles();

    private void ConnectionErrors_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ConnectionErrorsWindow { Owner = this };
        dlg.ShowDialog();
    }

    private void LocalShell_Click(object sender, RoutedEventArgs e)
    {
        var view = new LocalShellView();
        var id = Guid.NewGuid();
        var title = "Local shell";
        var header = new TextBlock
        {
            Text = title,
            Foreground = LiveTabBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };
        var tab = new TabItem { Header = header, Content = view, Tag = id };
        view.ConnectionStateChanged += isLive =>
            Dispatcher.BeginInvoke(() => ApplyTabLiveState(header, title, isLive));
        ApplyTabLiveState(header, title, view.IsLive);
        SessionsTabs.Items.Add(tab);
        SessionsTabs.SelectedItem = tab;
        RefreshStatusBar();
    }

    private void Broadcast_Click(object sender, RoutedEventArgs e)
    {
        var targets = SessionsTabs.Items.OfType<TabItem>()
            .Select(t => t.Content)
            .OfType<IBroadcastTarget>()
            .Where(t => t.CanBroadcast)
            .ToList();
        if (targets.Count == 0)
        {
            UiErrors.Show("Manta — broadcast", "Нет открытых живых SSH-сессий.", owner: this);
            return;
        }

        var dlg = new TextPromptWindow(
            "Broadcast",
            $"Команда для {targets.Count} SSH-вкладок:",
            "")
        {
            Owner = this
        };
        if (dlg.ShowDialog() != true)
            return;

        foreach (var t in targets)
            t.BroadcastLine(dlg.Value);
        StatusText.Text = $"Broadcast → {targets.Count} SSH";
    }

    private void Macros_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new MacrosWindow(_macros) { Owner = this };
        if (dlg.ShowDialog() != true || !dlg.RunRequested || dlg.Selected is null)
            return;

        var target = (SessionsTabs.SelectedItem as TabItem)?.Content as IBroadcastTarget;
        if (target is null || !target.CanBroadcast)
        {
            UiErrors.Show("Manta — макрос", "Выберите вкладку с живой SSH-сессией.", owner: this);
            return;
        }

        target.BroadcastLine(dlg.Selected.Body.TrimEnd('\n', '\r'));
        StatusText.Text = $"Макрос «{dlg.Selected.Name}» выполнен";
    }

    private void RefreshProfiles()
    {
        var filter = SearchBox?.Text?.Trim() ?? string.Empty;
        var all = _profiles.All
            .Where(p => ProfileMatchesFilter(p, filter))
            .ToList();
        var expanded = new HashSet<string>(_settings.ExpandedSessionGroups ?? [], StringComparer.OrdinalIgnoreCase);

        // Группы из настроек + из всех профилей (не только отфильтрованных).
        var groupNames = _settings.SessionGroups
            .Concat(_profiles.All.Select(p => ProfileRepository.NormalizeCategory(p.Category)).Where(c => c is not null).Select(c => c!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var name in groupNames)
        {
            if (!_settings.SessionGroups.Any(g => string.Equals(g, name, StringComparison.OrdinalIgnoreCase)))
                _settings.SessionGroups.Add(name);
        }

        if (!string.IsNullOrEmpty(filter))
        {
            groupNames = groupNames
                .Where(g => all.Any(p => string.Equals(ProfileRepository.NormalizeCategory(p.Category), g, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        var roots = new List<ProfileTreeItem>();
        foreach (var name in groupNames)
        {
            var children = all
                .Where(p => string.Equals(ProfileRepository.NormalizeCategory(p.Category), name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p.DisplayTitle, StringComparer.OrdinalIgnoreCase)
                .Select(ToProfileNode)
                .ToList();

            roots.Add(new ProfileTreeItem
            {
                Title = $"{name} ({children.Count})",
                IsGroup = true,
                GroupKey = name,
                IsExpanded = expanded.Count == 0 || expanded.Contains(name),
                Children = children
            });
        }

        var ungrouped = all
            .Where(p => ProfileRepository.NormalizeCategory(p.Category) is null)
            .OrderBy(p => p.DisplayTitle, StringComparer.OrdinalIgnoreCase)
            .Select(ToProfileNode)
            .ToList();

        if (ungrouped.Count > 0 || roots.Count == 0)
        {
            roots.Add(new ProfileTreeItem
            {
                Title = $"{UngroupedTitle} ({ungrouped.Count})",
                IsGroup = true,
                GroupKey = UngroupedKey,
                IsExpanded = expanded.Count == 0 || expanded.Contains(UngroupedKey) || expanded.Contains(UngroupedTitle),
                Children = ungrouped
            });
        }

        ProfilesTree.ItemsSource = null;
        ProfilesTree.ItemsSource = roots;
        RefreshStatusBar(all.Count, groupNames.Count);
    }

    private void RefreshStatusBar(int? profileCount = null, int? groupCount = null)
    {
        var profiles = profileCount ?? _profiles.All.Count;
        var groups = groupCount ?? _settings.SessionGroups.Count;
        var open = SessionsTabs.Items.Count;
        StatusText.Text = open > 0
            ? $"{AppEdition.Label} · открыто сессий: {open} · профилей: {profiles} · групп: {groups}"
            : $"{AppEdition.Label} · готово · профилей: {profiles} · групп: {groups}";
    }

    private static ProfileTreeItem ToProfileNode(ConnectionProfile p) => new()
    {
        Title = p.DisplayTitle,
        IsGroup = false,
        GroupKey = ProfileRepository.NormalizeCategory(p.Category) ?? UngroupedKey,
        Profile = p
    };

    private static bool ProfileMatchesFilter(ConnectionProfile p, string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return true;
        return Contains(p.Name, filter)
               || Contains(p.Host, filter)
               || Contains(p.Username, filter)
               || Contains(p.Category, filter)
               || Contains(p.DisplayTitle, filter);

        static bool Contains(string? hay, string needle) =>
            !string.IsNullOrEmpty(hay) &&
            hay.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    private void PersistExpandedGroups()
    {
        try
        {
            if (ProfilesTree.ItemsSource is not IEnumerable<ProfileTreeItem> roots)
                return;

            _settings.ExpandedSessionGroups = roots
                .Where(r => r.IsGroup && r.IsExpanded)
                .Select(r => r.GroupKey)
                .ToList();
            _settings.Save();
        }
        catch (Exception ex)
        {
            AppLog.Warn("PersistExpandedGroups failed: " + ex.Message);
        }
    }

    private void ProfilesTree_OnExpanded(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TreeViewItem { DataContext: ProfileTreeItem { IsGroup: true } })
            PersistExpandedGroups();
    }

    private void ProfilesTree_OnCollapsed(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TreeViewItem { DataContext: ProfileTreeItem { IsGroup: true } })
            PersistExpandedGroups();
    }

    private void ProfilesTree_OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var item = SelectedTreeItem;
        var isProfile = item is { IsGroup: false, Profile: not null };
        var isNamedGroup = item is { IsGroup: true } && !string.IsNullOrEmpty(item.GroupKey);

        CtxOpen.IsEnabled = isProfile;
        CtxEdit.IsEnabled = isProfile;
        CtxDelete.IsEnabled = isProfile;
        CtxAddInGroup.IsEnabled = item is { IsGroup: true };
        CtxRenameGroup.IsEnabled = isNamedGroup;
        CtxDeleteGroup.IsEnabled = isNamedGroup;
    }

    private void ProfilesTree_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OpenSelectedProfile();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete)
        {
            if (SelectedTreeItem is { IsGroup: true })
                DeleteGroup_Click(sender, e);
            else
                DeleteProfile_Click(sender, e);
            e.Handled = true;
        }
    }

    private void ProfilesTree_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SelectedProfile is not null)
            OpenSelectedProfile();
    }

    private void AddProfile_Click(object sender, RoutedEventArgs e) => EditAndSave(null, preferredCategory: null);

    private void AddProfileInGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = SelectedTreeItem is { IsGroup: true } item ? item.GroupKey : null;
        EditAndSave(null, preferredCategory: string.IsNullOrEmpty(group) ? null : group);
    }

    private void EditProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is ConnectionProfile selected)
            EditAndSave(selected, preferredCategory: null);
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not ConnectionProfile selected)
            return;

        var confirm = MessageBox.Show(
            this,
            $"Удалить профиль «{selected.DisplayTitle}» и его секреты?",
            "Manta",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        CloseTabsForProfile(selected.Id);
        _openSessions.Remove(selected.Id);
        _profiles.Delete(selected.Id);
        RefreshProfiles();
        PersistOpenSessions();
    }

    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new TextPromptWindow("Новая группа", "Имя группы (как папка в MobaXterm):") { Owner = this };
        if (dlg.ShowDialog() != true)
            return;

        var name = dlg.Value;
        if (_settings.SessionGroups.Any(g => string.Equals(g, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "Такая группа уже есть.", "Manta", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _settings.SessionGroups.Add(name);
        if (!_settings.ExpandedSessionGroups.Contains(name, StringComparer.OrdinalIgnoreCase))
            _settings.ExpandedSessionGroups.Add(name);
        _settings.Save();
        RefreshProfiles();
    }

    private void RenameGroup_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTreeItem is not { IsGroup: true } group || string.IsNullOrEmpty(group.GroupKey))
            return;

        var dlg = new TextPromptWindow("Переименовать группу", "Новое имя группы:", group.GroupKey) { Owner = this };
        if (dlg.ShowDialog() != true)
            return;

        var newName = dlg.Value;
        if (string.Equals(newName, group.GroupKey, StringComparison.OrdinalIgnoreCase))
            return;

        if (_settings.SessionGroups.Any(g => string.Equals(g, newName, StringComparison.OrdinalIgnoreCase)) ||
            _profiles.All.Any(p => string.Equals(ProfileRepository.NormalizeCategory(p.Category), newName, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "Группа с таким именем уже существует.", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _profiles.RenameCategory(group.GroupKey, newName);
        _settings.SessionGroups.RemoveAll(g => string.Equals(g, group.GroupKey, StringComparison.OrdinalIgnoreCase));
        _settings.SessionGroups.Add(newName);
        _settings.ExpandedSessionGroups = _settings.ExpandedSessionGroups
            .Select(g => string.Equals(g, group.GroupKey, StringComparison.OrdinalIgnoreCase) ? newName : g)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        _settings.Save();
        RefreshProfiles();
    }

    private void DeleteGroup_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTreeItem is not { IsGroup: true } group || string.IsNullOrEmpty(group.GroupKey))
            return;

        var count = group.Children.Count;
        var ask = MessageBox.Show(
            this,
            count > 0
                ? $"Удалить группу «{group.GroupKey}»?\nПрофили ({count}) останутся в «{UngroupedTitle}»."
                : $"Удалить пустую группу «{group.GroupKey}»?",
            "Manta",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes)
            return;

        _profiles.ClearCategory(group.GroupKey);
        _settings.SessionGroups.RemoveAll(g => string.Equals(g, group.GroupKey, StringComparison.OrdinalIgnoreCase));
        _settings.ExpandedSessionGroups.RemoveAll(g => string.Equals(g, group.GroupKey, StringComparison.OrdinalIgnoreCase));
        _settings.Save();
        RefreshProfiles();
    }

    private void OpenProfile_Click(object sender, RoutedEventArgs e) => OpenSelectedProfile();

    private void OpenSelectedProfile()
    {
        if (SelectedProfile is not ConnectionProfile selected)
            return;
        OpenProfileSession(selected, activate: true, persist: true);
    }

    private void ProfilesTree_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _dragItem = null;

        // Не начинать drag с кнопки раскрытия группы.
        if (e.OriginalSource is DependencyObject d && IsTreeExpander(d))
            return;

        var item = FindTreeItem(e.OriginalSource as DependencyObject);
        if (item is { IsGroup: false, Profile: not null })
            _dragItem = item;
    }

    private void ProfilesTree_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) =>
        _dragItem = null;

    private void ProfilesTree_OnPreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragItem is null || _dragItem.IsGroup || _dragItem.Profile is null)
            return;

        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var payload = _dragItem;
        _dragItem = null;
        var data = new System.Windows.DataObject();
        data.SetData(ProfileDragFormat, payload);
        DragDrop.DoDragDrop(ProfilesTree, data, System.Windows.DragDropEffects.Move);
    }

    private void ProfilesTree_OnDragOver(object sender, System.Windows.DragEventArgs e)
    {
        var ok = TryGetDragProfile(e, out _) && ResolveDropCategory(FindTreeItem(e.OriginalSource as DependencyObject), out _);
        if (ok)
        {
            var hit = FindTreeItem(e.OriginalSource as DependencyObject);
            if (hit is { IsGroup: true } && !hit.IsExpanded)
                hit.IsExpanded = true;
        }

        e.Effects = ok ? System.Windows.DragDropEffects.Move : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void ProfilesTree_OnDrop(object sender, System.Windows.DragEventArgs e)
    {
        e.Handled = true;
        if (!TryGetDragProfile(e, out var dragged) || dragged?.Profile is null)
            return;

        var target = FindTreeItem(e.OriginalSource as DependencyObject);
        if (!ResolveDropCategory(target, out var newCat))
            return;

        // Нельзя «перенести в себя» (тот же профиль как цель).
        if (target is { IsGroup: false, Profile: { } tp } && tp.Id == dragged.Profile.Id)
            return;

        var profile = dragged.Profile.Clone();
        var oldCat = ProfileRepository.NormalizeCategory(profile.Category);
        if (string.Equals(oldCat, newCat, StringComparison.OrdinalIgnoreCase))
            return;

        profile.Category = newCat;
        _profiles.Upsert(profile, password: null, passphrase: null, clearPassword: false, clearPassphrase: false);
        if (newCat is not null &&
            !_settings.SessionGroups.Any(g => string.Equals(g, newCat, StringComparison.OrdinalIgnoreCase)))
        {
            _settings.SessionGroups.Add(newCat);
            _settings.Save();
        }

        RefreshProfiles();
        StatusText.Text = newCat is null
            ? $"«{profile.DisplayTitle}» → {UngroupedTitle}"
            : $"«{profile.DisplayTitle}» → группа «{newCat}»";
    }

    private static bool TryGetDragProfile(System.Windows.DragEventArgs e, out ProfileTreeItem? item)
    {
        item = null;
        if (e.Data.GetDataPresent(ProfileDragFormat))
            item = e.Data.GetData(ProfileDragFormat) as ProfileTreeItem;
        else if (e.Data.GetDataPresent(typeof(ProfileTreeItem)))
            item = e.Data.GetData(typeof(ProfileTreeItem)) as ProfileTreeItem;
        return item is { IsGroup: false, Profile: not null };
    }

    /// <summary>Цель: заголовок группы или любой профиль внутри группы → Category этой группы.</summary>
    private static bool ResolveDropCategory(ProfileTreeItem? target, out string? category)
    {
        category = null;
        if (target is null)
            return false;

        category = string.IsNullOrEmpty(target.GroupKey) ? null : target.GroupKey;
        return true;
    }

    private static ProfileTreeItem? FindTreeItem(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is FrameworkElement { DataContext: ProfileTreeItem item })
                return item;
            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private static bool IsTreeExpander(DependencyObject source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.Primitives.ToggleButton)
                return true;
            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private TabItem? FindTabByProfileId(Guid profileId) =>
        SessionsTabs.Items.OfType<TabItem>()
            .FirstOrDefault(t => t.Tag is Guid id && id == profileId);

    private bool OpenProfileSession(ConnectionProfile profile, bool activate, bool persist)
    {
        try
        {
            var existing = FindTabByProfileId(profile.Id);
            if (existing is not null)
            {
                if (activate)
                    SessionsTabs.SelectedItem = existing;
                return true;
            }

            UserControl view = profile.Kind switch
            {
                ConnectionKind.Ssh => new SshSessionView(profile, _sessions, _knownHosts, _settings, _macros),
                ConnectionKind.Telnet or ConnectionKind.Serial => new TextSessionView(profile),
                ConnectionKind.Vnc => new VncSessionView(profile, _secrets, _vault),
                ConnectionKind.Ftp or ConnectionKind.Smb or ConnectionKind.S3
                    => new FileManagerSessionView(profile, _secrets, _vault),
                _ => new RdpSessionView(profile, _secrets, _vault)
            };

            var title = $"{profile.KindLabel}: {profile.DisplayTitle}";
            var header = new TextBlock
            {
                Text = title,
                Foreground = LiveTabBrush(),
                VerticalAlignment = VerticalAlignment.Center
            };

            var tab = new TabItem
            {
                Header = header,
                Content = view,
                Tag = profile.Id
            };

            if (view is ISessionLiveStatus live)
            {
                live.ConnectionStateChanged += isLive =>
                    Dispatcher.BeginInvoke(() => ApplyTabLiveState(header, title, isLive));
                ApplyTabLiveState(header, title, live.IsLive, markDead: false);
            }

            if (view is RdpSessionView rdpView)
            {
                rdpView.CloseRequested += () =>
                    Dispatcher.BeginInvoke(() =>
                    {
                        var doomed = SessionsTabs.Items.OfType<TabItem>()
                            .FirstOrDefault(t => ReferenceEquals(t.Content, rdpView));
                        if (doomed is not null)
                            CloseSessionTab(doomed, persist: true);
                    });
            }

            SessionsTabs.Items.Add(tab);
            if (activate)
                SessionsTabs.SelectedItem = tab;

            if (persist)
                PersistOpenSessions();
            RefreshStatusBar();

            return true;
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — сессия", $"Не удалось открыть «{profile.DisplayTitle}».", ex, this);
            return false;
        }
    }

    private void ApplyTabLiveState(TextBlock header, string baseTitle, bool isLive, bool markDead = true)
    {
        // markDead=false: вкладка только открыта, ещё не было Connected — без ✗.
        header.Text = isLive || !markDead ? baseTitle : "✗ " + baseTitle;
        var tab = FindTabByHeader(header);
        var selected = tab is not null && ReferenceEquals(SessionsTabs.SelectedItem, tab);
        var showDead = !isLive && markDead;

        if (tab is not null)
        {
            if (isLive && selected)
                tab.Background = TabLiveSelectedBg;
            else if (showDead && selected)
                tab.Background = TabDeadSelectedBg;
            else if (showDead)
                tab.Background = TabDeadIdleBg;
            else if (selected)
                tab.Background = TabLiveSelectedBg; // выбрана, ждём connect — зелёная
            else
                tab.Background = TryFindResource("App.BgElevated") as Brush
                                 ?? CreateFrozenBrush(0x2A, 0x2A, 0x2A);
        }

        if (selected)
            header.Foreground = Brushes.White;
        else
            header.Foreground = showDead ? TabDeadBrush : LiveTabBrush();
        header.FontWeight = showDead ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private TabItem? FindTabByHeader(TextBlock header)
    {
        foreach (var tab in SessionsTabs.Items.OfType<TabItem>())
        {
            if (ReferenceEquals(tab.Header, header))
                return tab;
        }
        return null;
    }

    private void RestoreOpenSessions()
    {
        _restoring = true;
        try
        {
            var ids = _openSessions.ProfileIds;
            if (ids.Count == 0)
                return;

            TabItem? selected = null;
            var opened = new List<Guid>();
            foreach (var id in ids)
            {
                var profile = _profiles.Find(id);
                if (profile is null)
                {
                    AppLog.Warn($"Open session skipped: profile {id:N} not found");
                    continue;
                }

                if (!OpenProfileSession(profile, activate: false, persist: false))
                    continue;

                opened.Add(id);
                var tab = FindTabByProfileId(id);
                if (tab is not null && id == _openSessions.SelectedProfileId)
                    selected = tab;
            }

            if (selected is not null)
                SessionsTabs.SelectedItem = selected;
            else if (SessionsTabs.Items.Count > 0)
                SessionsTabs.SelectedIndex = SessionsTabs.Items.Count - 1;

            PersistOpenSessions();
            AppLog.Info($"Restored {opened.Count} open session(s)");
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta", "Не удалось восстановить открытые сессии.", ex, this);
        }
        finally
        {
            _restoring = false;
        }
    }

    private void PersistOpenSessions()
    {
        if (!_persistReady && !_restoring)
            return;

        try
        {
            var ids = SessionsTabs.Items.OfType<TabItem>()
                .Select(t => t.Tag)
                .OfType<Guid>()
                .ToList();
            Guid? selected = SessionsTabs.SelectedItem is TabItem { Tag: Guid sid } ? sid : null;
            _openSessions.SetOpen(ids, selected);
        }
        catch (Exception ex)
        {
            AppLog.Warn("PersistOpenSessions failed: " + ex.Message);
        }
    }

    private void SessionsTabs_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshTabHeaderColors();
        FocusActiveSession();
        if (_restoring || !_persistReady)
            return;
        PersistOpenSessions();
    }

    private void FocusActiveSession()
    {
        // После смены вкладки фокус часто остаётся на TabItem/кнопке — вернуть в сессию.
        Dispatcher.BeginInvoke(() =>
        {
            if (SessionsTabs.SelectedItem is not TabItem { Content: ISessionFocusTarget focus })
                return;
            focus.FocusSession();
        }, DispatcherPriority.Input);
    }

    private void RefreshTabHeaderColors()
    {
        foreach (var tab in SessionsTabs.Items.OfType<TabItem>())
        {
            if (tab.Header is not TextBlock header)
                continue;
            var hadDeadMark = header.Text.StartsWith("✗ ", StringComparison.Ordinal);
            var baseTitle = hadDeadMark ? header.Text[2..] : header.Text;
            var isLive = tab.Content is ISessionLiveStatus live
                ? live.IsLive
                : !hadDeadMark;
            // ✗ после обрыва — красный стиль и при повторном выборе вкладки.
            ApplyTabLiveState(header, baseTitle, isLive, markDead: hadDeadMark);
        }
    }

    private void CloseTabsForProfile(Guid profileId)
    {
        foreach (var tab in SessionsTabs.Items.OfType<TabItem>().Where(t => t.Tag is Guid id && id == profileId).ToList())
            CloseSessionTab(tab, persist: false);
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: TabItem tab })
            return;
        CloseSessionTab(tab, persist: true);
    }

    private void CloseSessionTab(TabItem tab, bool persist)
    {
        if (tab.Content is IDisposable disposable)
            disposable.Dispose();

        var index = SessionsTabs.Items.IndexOf(tab);
        SessionsTabs.Items.Remove(tab);
        if (SessionsTabs.Items.Count > 0)
            SessionsTabs.SelectedIndex = Math.Max(0, index - 1);

        if (persist)
            PersistOpenSessions();
        RefreshStatusBar();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(_settings, _vault, _profiles, _knownHosts, RefreshProfiles)
        {
            Owner = this
        };
        dlg.ShowDialog();
    }

    private void EditAndSave(ConnectionProfile? existing, string? preferredCategory)
    {
        try
        {
            AppLog.Info(existing is null ? "Add profile clicked" : $"Edit profile {existing.Id}");
            var categories = _settings.SessionGroups
                .Concat(_profiles.All.Select(p => p.Category).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var draft = existing;
            if (draft is null && !string.IsNullOrWhiteSpace(preferredCategory))
            {
                draft = new ConnectionProfile { Category = preferredCategory };
            }

            var dlg = new ProfileEditWindow(draft, categories, _vault, _profiles.All) { Owner = this };
            if (dlg.ShowDialog() != true)
                return;

            _profiles.Upsert(
                dlg.Profile,
                dlg.Password,
                dlg.Passphrase,
                dlg.ClearPassword,
                dlg.ClearPassphrase,
                dlg.ProxyPassword,
                dlg.ClearProxyPassword);

            var cat = ProfileRepository.NormalizeCategory(dlg.Profile.Category);
            if (cat is not null &&
                !_settings.SessionGroups.Any(g => string.Equals(g, cat, StringComparison.OrdinalIgnoreCase)))
            {
                _settings.SessionGroups.Add(cat);
                _settings.Save();
            }

            RefreshProfiles();
            AppLog.Info($"Profile saved: {dlg.Profile.DisplayTitle}");
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta", "Не удалось сохранить профиль.", ex, this);
        }
    }

    private void DisposeSessionTabs()
    {
        foreach (var item in SessionsTabs.Items.OfType<TabItem>())
        {
            if (item.Content is IDisposable contentDisposable)
                contentDisposable.Dispose();
        }
    }
}
