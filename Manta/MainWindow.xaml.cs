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
    private readonly AppSettings _settings;

    public MainWindow(AppSettings? settings = null)
    {
        InitializeComponent();
        _settings = settings ?? AppSettings.Load();
        _profiles = new ProfileRepository(_secrets);
        _sessions = new SessionFactory(_secrets, _vault);
        DataPathHint.Text = $"Edition: {AppEdition.Label} · Данные: {AppPaths.Root}";
        RefreshProfiles();
        Closed += (_, _) => DisposeSessionTabs();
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

        _profiles.Delete(selected.Id);
        RefreshProfiles();
    }

    private void OpenProfile_Click(object sender, RoutedEventArgs e) => OpenSelectedProfile();

    private void ProfilesList_OnMouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelectedProfile();

    private void OpenSelectedProfile()
    {
        if (ProfilesList.SelectedItem is not ConnectionProfile selected)
            return;

        try
        {
            UserControl view = selected.Kind == ConnectionKind.Ssh
                ? new SshSessionView(selected, _sessions, _knownHosts, _settings)
                : new RdpSessionView(selected, _secrets, _vault);

            var tab = new TabItem
            {
                Header = $"{selected.KindLabel}: {selected.DisplayTitle}",
                Content = view,
                Tag = view
            };
            SessionsTabs.Items.Add(tab);
            SessionsTabs.SelectedItem = tab;
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — сессия", "Не удалось открыть профиль.", ex, this);
        }
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: TabItem tab })
            return;

        if (Equals(tab.Tag, "welcome"))
            return;

        if (tab.Tag is IDisposable disposable)
            disposable.Dispose();
        else if (tab.Content is IDisposable contentDisposable)
            contentDisposable.Dispose();

        var index = SessionsTabs.Items.IndexOf(tab);
        SessionsTabs.Items.Remove(tab);
        if (SessionsTabs.Items.Count > 0)
            SessionsTabs.SelectedIndex = Math.Max(0, index - 1);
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
            AppLog.Error("EditAndSave failed", ex);
            MessageBox.Show(this, $"{ex.Message}\n\nЛог: {AppLog.CurrentFile}", "Manta", MessageBoxButton.OK, MessageBoxImage.Error);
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
            AppLog.Error("Update failed", ex);
            MessageBox.Show(this, ex.Message, "Manta", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DisposeSessionTabs()
    {
        foreach (var item in SessionsTabs.Items.OfType<TabItem>())
        {
            if (item.Tag is IDisposable disposable)
                disposable.Dispose();
            else if (item.Content is IDisposable contentDisposable)
                contentDisposable.Dispose();
        }
    }
}
