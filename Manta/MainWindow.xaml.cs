using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Manta.Models;
using Manta.Services;
using Manta.Services.Update;
using Manta.Views;
using Manta.Views.Sessions;

namespace Manta;

public partial class MainWindow : Window
{
    private readonly CredentialStore _secrets = new();
    private readonly VaultStore _vault = new();
    private readonly ProfileRepository _profiles;
    private readonly SessionFactory _sessions;
    private readonly KnownHostsStore _knownHosts = new();
    private readonly OpenSessionsStore _openSessions = new();
    private readonly AppSettings _settings;
    private bool _restoring;
    private bool _persistReady;

    public MainWindow(AppSettings? settings = null)
    {
        InitializeComponent();
        _settings = settings ?? AppSettings.Load();
        _profiles = new ProfileRepository(_secrets);
        _sessions = new SessionFactory(_secrets, _vault);
        RefreshProfiles();
        Loaded += OnLoadedOnce;
        Closed += (_, _) =>
        {
            PersistOpenSessions();
            DisposeSessionTabs();
        };
    }

    private void OnLoadedOnce(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedOnce;
        RestoreOpenSessions();
        _persistReady = true;
    }

    private void RefreshProfiles()
    {
        ProfilesList.ItemsSource = null;
        ProfilesList.ItemsSource = _profiles.All;
        StatusText.Text = $"{AppEdition.Label} · профилей: {_profiles.All.Count} · {AppPaths.Root}";
    }

    private void AddProfile_Click(object sender, RoutedEventArgs e) => EditAndSave(null);

    private void EditProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesList.SelectedItem is ConnectionProfile selected)
            EditAndSave(selected);
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesList.SelectedItem is not ConnectionProfile selected)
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

    private void OpenProfile_Click(object sender, RoutedEventArgs e) => OpenSelectedProfile();

    private void ProfilesList_OnMouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelectedProfile();

    private void OpenSelectedProfile()
    {
        if (ProfilesList.SelectedItem is not ConnectionProfile selected)
            return;
        OpenProfileSession(selected, activate: true, persist: true);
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

            UserControl view = profile.Kind == ConnectionKind.Ssh
                ? new SshSessionView(profile, _sessions, _knownHosts, _settings)
                : new RdpSessionView(profile, _secrets, _vault);

            var tab = new TabItem
            {
                Header = $"{profile.KindLabel}: {profile.DisplayTitle}",
                Content = view,
                Tag = profile.Id
            };
            SessionsTabs.Items.Add(tab);
            if (activate)
                SessionsTabs.SelectedItem = tab;

            if (persist)
                PersistOpenSessions();

            return true;
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — сессия", $"Не удалось открыть «{profile.DisplayTitle}».", ex, this);
            return false;
        }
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

            // Убрать из файла профили, которых уже нет.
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
        if (_restoring || !_persistReady)
            return;
        PersistOpenSessions();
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
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(_settings, _vault, _profiles, _knownHosts, RefreshProfiles)
        {
            Owner = this
        };
        dlg.ShowDialog();
    }

    private void EditAndSave(ConnectionProfile? existing)
    {
        try
        {
            AppLog.Info(existing is null ? "Add profile clicked" : $"Edit profile {existing.Id}");
            var categories = _profiles.All
                .Select(p => p.Category)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c!)
                .ToList();

            var dlg = new ProfileEditWindow(existing, categories, _vault) { Owner = this };
            if (dlg.ShowDialog() != true)
                return;

            _profiles.Upsert(dlg.Profile, dlg.Password, dlg.Passphrase, dlg.ClearPassword, dlg.ClearPassphrase);
            RefreshProfiles();
            AppLog.Info($"Profile saved: {dlg.Profile.DisplayTitle}");
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta", "Не удалось сохранить профиль.", ex, this);
        }
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "Проверка обновлений…";
            var svc = new UpdateService();
            var info = await svc.CheckAsync();
            if (!string.IsNullOrEmpty(info.Error) && !info.Available)
            {
                MessageBox.Show(this,
                    $"Не удалось проверить обновления: {info.Error}\n\n" +
                    $"Проверьте %LocalAppData%\\Manta\\update-config.json (ApiBase/Token).",
                    "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!info.Available)
            {
                MessageBox.Show(this, $"У вас актуальная версия {info.Current}.", "Manta", MessageBoxButton.OK, MessageBoxImage.Information);
                StatusText.Text = $"Актуально: {info.Current}";
                return;
            }

            var label = info.SameVersion ? $"{info.Latest} (другая сборка)" : info.Latest;
            var ask = MessageBox.Show(this,
                $"Edition: {info.Edition}\nДоступна версия {label} (сейчас {info.Current}).\nПакет: {info.AssetName}\n\nОбновить сейчас?",
                "Manta — обновление",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes)
                return;

            var progress = new Progress<string>(s =>
            {
                void Set() => StatusText.Text = s;
                if (Dispatcher.CheckAccess())
                    Set();
                else
                    Dispatcher.Invoke(Set);
            });
            await svc.ApplyAsync(info, progress);
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — обновление", "Сбой обновления.", ex, this);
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
