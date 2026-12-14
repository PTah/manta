using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Manta.Models;
using Manta.Services;
using Manta.Services.Ai;
using Manta.Services.Import;
using Manta.Services.Ssh;
using Manta.Services.Update;

namespace Manta.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly VaultStore _vault;
    private readonly ProfileRepository _profiles;
    private readonly KnownHostsStore _knownHosts;
    private readonly Action? _onProfilesChanged;
    private bool _ready;

    public SettingsWindow(
        AppSettings settings,
        VaultStore vault,
        ProfileRepository profiles,
        KnownHostsStore knownHosts,
        Action? onProfilesChanged = null)
    {
        InitializeComponent();
        _settings = settings;
        _vault = vault;
        _profiles = profiles;
        _knownHosts = knownHosts;
        _onProfilesChanged = onProfilesChanged;

        SelectMode(_settings.ThemeMode);
        RefreshCustomThemes();
        SelectCustomTheme(_settings.CustomThemeId);
        UpdateCustomPanelVisibility();

        SshDirBox.Text = string.IsNullOrWhiteSpace(_settings.SshDirectory)
            ? SshDotSshReader.DefaultDirectory
            : _settings.SshDirectory;

        KeepAliveBox.Text = _settings.SshKeepAliveSeconds.ToString();
        AutoReconnectBox.IsChecked = _settings.SshAutoReconnect;
        SyncCwdBox.IsChecked = _settings.SyncExplorerWithTerminal;

        var ai = new AiConfigStore().Load();
        AiEnabledBox.IsChecked = ai.EnabledGlobally;
        AiAutoBox.IsChecked = ai.AutoExecuteCommands;
        AiEndpointBox.Text = ai.Endpoint;
        AiModelBox.Text = ai.Model;
        AiContextBox.Text = ai.MaxContextChars.ToString();
        if (ai.HasApiKey)
            AiKeyBox.Password = string.Empty; // не показываем

        RefreshVault();
        _ready = true;
    }

    private void SelectMode(string mode)
    {
        mode = ThemeService.NormalizeMode(mode, null);
        foreach (ComboBoxItem item in ThemeModeBox.Items)
        {
            if (item.Tag is string tag && tag.Equals(mode, StringComparison.OrdinalIgnoreCase))
            {
                ThemeModeBox.SelectedItem = item;
                return;
            }
        }
        ThemeModeBox.SelectedIndex = 0;
    }

    private string SelectedMode()
    {
        if (ThemeModeBox.SelectedItem is ComboBoxItem { Tag: string tag })
            return ThemeService.NormalizeMode(tag, null);
        return ThemeService.ModeSystem;
    }

    private void RefreshCustomThemes()
    {
        var list = ThemeCatalog.ListCustom().ToList();
        CustomThemeBox.ItemsSource = null;
        CustomThemeBox.ItemsSource = list;
    }

    private void SelectCustomTheme(string? id)
    {
        if (CustomThemeBox.ItemsSource is not IEnumerable<ThemeDefinition> items)
            return;
        var match = items.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
        CustomThemeBox.SelectedItem = match ?? items.FirstOrDefault();
    }

    private void UpdateCustomPanelVisibility()
    {
        CustomThemePanel.Visibility = SelectedMode() == ThemeService.ModeCustom
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ApplyThemeSelection()
    {
        if (!_ready)
            return;

        _settings.ThemeMode = SelectedMode();
        if (CustomThemeBox.SelectedItem is ThemeDefinition t)
            _settings.CustomThemeId = t.Id;
        _settings.Save();
        ThemeService.ApplyFromSettings(_settings);
        UpdateCustomPanelVisibility();
    }

    private void ThemeModeBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyThemeSelection();

    private void CustomThemeBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedMode() == ThemeService.ModeCustom)
            ApplyThemeSelection();
    }

    private void CreateTheme_Click(object sender, RoutedEventArgs e)
    {
        var baseTheme = SelectedMode() switch
        {
            ThemeService.ModeNight => ThemeDefinition.CreateNight(),
            ThemeService.ModeCustom when CustomThemeBox.SelectedItem is ThemeDefinition cur => cur,
            _ => ThemeService.IsSystemLight() || SelectedMode() == ThemeService.ModeLight
                ? ThemeDefinition.CreateLight()
                : ThemeDefinition.CreateNight()
        };

        var dlg = new ThemeEditorWindow(baseTheme) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result is null)
        {
            ThemeService.ApplyFromSettings(_settings);
            return;
        }

        ThemeCatalog.SaveCustom(dlg.Result);
        _settings.ThemeMode = ThemeService.ModeCustom;
        _settings.CustomThemeId = dlg.Result.Id;
        _settings.Save();
        RefreshCustomThemes();
        SelectMode(ThemeService.ModeCustom);
        SelectCustomTheme(dlg.Result.Id);
        ThemeService.ApplyFromSettings(_settings);
        UpdateCustomPanelVisibility();
    }

    private void EditTheme_Click(object sender, RoutedEventArgs e)
    {
        ThemeDefinition source;
        if (SelectedMode() == ThemeService.ModeCustom && CustomThemeBox.SelectedItem is ThemeDefinition custom)
            source = custom;
        else if (SelectedMode() == ThemeService.ModeNight)
            source = ThemeDefinition.CreateNight();
        else
            source = ThemeDefinition.CreateLight();

        var dlg = new ThemeEditorWindow(source) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result is null)
        {
            ThemeService.ApplyFromSettings(_settings);
            return;
        }

        ThemeCatalog.SaveCustom(dlg.Result);
        _settings.ThemeMode = ThemeService.ModeCustom;
        _settings.CustomThemeId = dlg.Result.Id;
        _settings.Save();
        RefreshCustomThemes();
        SelectMode(ThemeService.ModeCustom);
        SelectCustomTheme(dlg.Result.Id);
        ThemeService.ApplyFromSettings(_settings);
        UpdateCustomPanelVisibility();
    }

    private void DeleteTheme_Click(object sender, RoutedEventArgs e)
    {
        if (CustomThemeBox.SelectedItem is not ThemeDefinition t)
        {
            MessageBox.Show(this, "Выберите свою тему для удаления.", "Manta",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var ask = MessageBox.Show(this, $"Удалить тему «{t.Name}»?", "Manta",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes)
            return;

        ThemeCatalog.DeleteCustom(t.Id);
        if (string.Equals(_settings.CustomThemeId, t.Id, StringComparison.OrdinalIgnoreCase))
        {
            _settings.CustomThemeId = null;
            _settings.ThemeMode = ThemeService.ModeSystem;
            _settings.Save();
            SelectMode(ThemeService.ModeSystem);
        }

        RefreshCustomThemes();
        ThemeService.ApplyFromSettings(_settings);
        UpdateCustomPanelVisibility();
    }

    private void BrowseSshDir_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Каталог OpenSSH (.ssh)",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(SshDirBox.Text) ? SshDirBox.Text : SshDotSshReader.DefaultDirectory
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            SshDirBox.Text = dlg.SelectedPath;
    }

    private void ImportSsh_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = SshDirBox.Text.Trim();
            if (!Directory.Exists(dir))
            {
                MessageBox.Show(this, $"Каталог не найден:\n{dir}", "Manta", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _settings.SshDirectory = dir;
            _settings.Save();

            var result = SshDotSshImporter.Import(
                dir,
                _profiles,
                _knownHosts,
                importConfig: ImportConfigBox.IsChecked == true,
                importKnownHosts: ImportKnownHostsBox.IsChecked == true);

            _onProfilesChanged?.Invoke();

            SshImportStatus.Text =
                $"config: найдено {result.ConfigHostsFound}, добавлено {result.ProfilesAdded}, пропущено {result.ProfilesSkipped}; " +
                $"known_hosts: {result.KnownHostsImported}";

            MessageBox.Show(
                this,
                $"Импорт из:\n{result.SshDirectory}\n\n" +
                $"Host в config: {result.ConfigHostsFound}\n" +
                $"Профилей добавлено: {result.ProfilesAdded}\n" +
                $"Пропущено: {result.ProfilesSkipped}\n" +
                $"Записей known_hosts: {result.KnownHostsImported}",
                "Manta — импорт .ssh",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppLog.Error("SSH import failed", ex);
            MessageBox.Show(this, ex.Message, "Manta", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BrowseMobaFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "MobaXterm — сессии",
            Filter = "MobaXterm sessions|*.mxtsessions;*.ini|Все файлы|*.*",
            CheckFileExists = true
        };
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var mobaDir = Path.Combine(appData, "MobaXterm");
        if (Directory.Exists(mobaDir))
            dlg.InitialDirectory = mobaDir;

        if (dlg.ShowDialog(this) == true)
            MobaFileBox.Text = dlg.FileName;
    }

    private void ImportMoba_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = MobaFileBox.Text.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                MessageBox.Show(this, "Укажите существующий файл .mxtsessions или MobaXterm.ini.", "Manta",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = MobaSessionsImporter.Import(path, _profiles, _settings);
            _onProfilesChanged?.Invoke();

            MobaImportStatus.Text =
                $"найдено {result.Found}, добавлено {result.Added}, дубликаты {result.SkippedDuplicate}, прочие типы {result.SkippedUnsupported}";

            MessageBox.Show(
                this,
                $"Импорт из:\n{result.SourcePath}\n\n" +
                $"Сессий в файле: {result.Found}\n" +
                $"Добавлено профилей: {result.Added}\n" +
                $"Пропущено (уже есть): {result.SkippedDuplicate}\n" +
                $"Пропущено (не SSH/RDP): {result.SkippedUnsupported}\n" +
                $"Новых групп: {result.GroupsAdded}\n\n" +
                "Пароли MobaXterm не импортируются — введите при первом подключении.",
                "Manta — импорт MobaXterm",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppLog.Error("MobaXterm import failed", ex);
            MessageBox.Show(this, ex.Message, "Manta", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportRdp_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Импорт .rdp",
                Filter = "Remote Desktop (*.rdp)|*.rdp|Все файлы|*.*"
            };
            if (dlg.ShowDialog(this) != true)
                return;

            var profile = RdpFileReader.TryParse(dlg.FileName);
            if (profile is null)
            {
                MessageBox.Show(this, "Не удалось разобрать файл (нужен full address).", "Manta",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var dup = _profiles.All.Any(p =>
                p.Kind == ConnectionKind.Rdp &&
                string.Equals(p.Host, profile.Host, StringComparison.OrdinalIgnoreCase) &&
                p.Port == profile.Port &&
                string.Equals(p.Username, profile.Username, StringComparison.OrdinalIgnoreCase));
            if (dup)
            {
                RdpImportStatus.Text = "уже есть такой профиль";
                MessageBox.Show(this, "Профиль с таким хостом/пользователем уже есть.", "Manta",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _profiles.Upsert(profile, password: null, passphrase: null, clearPassword: false, clearPassphrase: false);
            _onProfilesChanged?.Invoke();
            RdpImportStatus.Text = $"добавлен: {profile.DisplayTitle}";
            MessageBox.Show(this, $"Импортирован RDP:\n{profile.DisplayTitle}\n{profile.Host}:{profile.Port}",
                "Manta — .rdp", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppLog.Error("RDP import failed", ex);
            MessageBox.Show(this, ex.Message, "Manta", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshVault()
    {
        _vault.Reload();
        VaultList.ItemsSource = null;
        VaultList.ItemsSource = _vault.All.ToList();
    }

    private void AddVault_Click(object sender, RoutedEventArgs e) => EditVault(null);

    private void EditVault_Click(object sender, RoutedEventArgs e)
    {
        if (VaultList.SelectedItem is VaultCredential selected)
            EditVault(selected);
    }

    private void VaultList_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (VaultList.SelectedItem is VaultCredential selected)
            EditVault(selected);
    }

    private void DeleteVault_Click(object sender, RoutedEventArgs e)
    {
        if (VaultList.SelectedItem is not VaultCredential selected)
            return;

        var ask = MessageBox.Show(
            this,
            $"Удалить «{selected.DisplayTitle}» и пароль?",
            "Manta",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes)
            return;

        _vault.Delete(selected.Id);
        RefreshVault();
    }

    private void EditVault(VaultCredential? existing)
    {
        var dlg = new VaultEntryWindow(existing) { Owner = this };
        if (dlg.ShowDialog() != true)
            return;

        _vault.Upsert(dlg.Entry, dlg.Password, dlg.ClearPassword);
        RefreshVault();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var btn = sender as Button;
            if (btn is not null)
                btn.IsEnabled = false;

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
                var cur = info.Current;
                var latest = info.Latest;
                if (!string.IsNullOrEmpty(latest) &&
                    !string.Equals(
                        UpdateService.NormalizeVersion(latest),
                        UpdateService.NormalizeVersion(cur),
                        StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this,
                        $"Сейчас {cur}, на канале latest — {latest}.\n" +
                        "Автообновление не предложило смену (старый клиент до сброса 0.4.x).\n\n" +
                        "Скачайте пакет вручную со страницы релиза и установите один раз — дальше обновления снова работают.",
                        "Manta", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show(this, $"У вас актуальная версия {cur}.", "Manta", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return;
            }

            var label = info.SameVersion ? $"{info.Latest} (другая сборка)" : info.Latest;
            var cmp = UpdateService.CompareVersions(info.Latest!, info.Current);
            var channelNote = cmp < 0
                ? "\n(канал сброшен: число версии ниже, но это актуальная линия 0.4.x)\n"
                : "\n";
            var ask = MessageBox.Show(this,
                $"Edition: {info.Edition}\nДоступна версия {label} (сейчас {info.Current}).{channelNote}Пакет: {info.AssetName}\n\nОбновить сейчас?",
                "Manta — обновление",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (ask != MessageBoxResult.Yes)
                return;

            var progress = new Progress<string>(_ => { });
            await svc.ApplyAsync(info, progress);
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — обновление", "Сбой обновления.", ex, this);
        }
        finally
        {
            if (sender is Button b)
                b.IsEnabled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _settings.SshDirectory = SshDirBox.Text.Trim();
        _settings.ThemeMode = SelectedMode();
        if (CustomThemeBox.SelectedItem is ThemeDefinition t)
            _settings.CustomThemeId = t.Id;

        if (int.TryParse(KeepAliveBox.Text.Trim(), out var ka) && ka >= 0)
            _settings.SshKeepAliveSeconds = Math.Clamp(ka, 0, 600);
        _settings.SshAutoReconnect = AutoReconnectBox.IsChecked == true;
        _settings.SyncExplorerWithTerminal = SyncCwdBox.IsChecked == true;

        var aiStore = new AiConfigStore();
        var ai = aiStore.Load();
        ai.EnabledGlobally = AiEnabledBox.IsChecked == true;
        ai.AutoExecuteCommands = AiAutoBox.IsChecked == true;
        ai.Endpoint = AiEndpointBox.Text.Trim();
        ai.Model = AiModelBox.Text.Trim();
        if (int.TryParse(AiContextBox.Text.Trim(), out var ctx))
            ai.MaxContextChars = ctx;
        aiStore.Save(ai, string.IsNullOrEmpty(AiKeyBox.Password) ? null : AiKeyBox.Password, AiClearKeyBox.IsChecked == true);

        _settings.Save();
        Close();
    }
}
